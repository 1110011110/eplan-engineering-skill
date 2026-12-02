"""Synchronize exact R01 Excel parts through the signed-in EPLAN 2027 bridge."""
from __future__ import annotations

import argparse
from datetime import datetime
import json
import os
from pathlib import Path
import subprocess
import sys
import uuid


ROOT = Path(__file__).resolve().parent
SCRIPTS = ROOT.parents[2] / 'scripts'
MATCHER = SCRIPTS / 'partscheck_match.py'
NATIVE = ROOT.parents[1] / 'local-bin' / 'NativeLauncher.exe'
PORTAL = 'https://dataportal.eplan.com.cn/api'

sys.path.insert(0, str(SCRIPTS))
from _common import load_config
import inspect_intake
import merge_into_existing as merge


from win32_pipe import eplan_processes, exchange as pipe_exchange


def discover_bridge():
    available = []
    for pid in eplan_processes():
        try:
            status = pipe_exchange(pid, {'operation': 'status'}, timeout=4)
        except (OSError, RuntimeError, ValueError):
            continue
        if status.get('success') is True and status.get('pid') == pid and status.get('bridgeVersion'):
            available.append(status)
    merge.require(len(available) == 1, 'Open exactly one EPLAN 2027 instance with the registered Data Portal bridge')
    return available[0]


def check_intake(workbook, output):
    digest = merge.sha(workbook)
    report = inspect_intake.inspect(workbook, strict=True)
    merge.save_json(output / 'workbook-preflight.json', report)
    merge.require(not report['issues'], 'Unresolved Excel input fields; see workbook-preflight.json')
    merge.require(report['formalSourceRows'] > 0, 'The workbook contains no formal parts')
    merge.require(merge.sha(workbook) == digest, 'The workbook changed during preflight')
    return digest


def match(workbook, output, original_hash, *, batch_partscheck=False, config=None, ca_bundle=None):
    target = output / 'excel-parts-plan.json'
    with (output / 'matcher.stdout.txt').open('wb') as stdout, (output / 'matcher.stderr.txt').open('wb') as stderr:
        command = [sys.executable, '-B', '-X', 'utf8', str(MATCHER), '--workbook', str(workbook),
                   '--output', str(target), '--region', 'cn']
        if config is not None:
            command.extend(['--config', str(config)])
        if ca_bundle is not None:
            command.extend(['--ca-bundle', str(ca_bundle)])
        if batch_partscheck:
            command.append('--batch-partscheck')
        completed = subprocess.run(command, stdin=subprocess.DEVNULL, stdout=stdout, stderr=stderr,
                                   creationflags=subprocess.CREATE_NO_WINDOW)
    merge.require(completed.returncode == 0, 'Exact matching failed; see the matcher report')
    plan = merge.read_json(target)
    merge.require(plan.get('operation') == 'catalog_match_only' and plan.get('portalBase') == PORTAL and
                  plan.get('workbookUnchanged') is True and plan.get('workbookSha256') == original_hash,
                  'The workbook or portal identity changed during matching')
    merge.require(not [row for row in plan['warnings'] if row.get('reason') != 'sheet_missing'],
                  'Unresolved input warnings; see excel-parts-plan.json')
    parts = {}
    for row in plan['items']:
        merge.require(row.get('sourceKind') == 'formal' and row.get('recordStatus') == '正式' and
                      row.get('eligibleForProject') is True and row.get('matchStatus') == 'matched',
                      'An Excel row lacks a unique confirmed match; see excel-parts-plan.json')
        portal_id, number = row['portalId'], row['partNumber']
        merge.require(type(portal_id) is int and portal_id > 0 and isinstance(number, str) and bool(number),
                      'Invalid catalog identity')
        merge.require(parts.setdefault(portal_id, number) == number, 'One portal ID returned multiple part numbers')
    merge.require(parts and set(parts) == set(plan['summary']['eligibleUniquePortalIds']) and
                  len(set(parts.values())) == len(parts), 'Exact catalog identities are empty, conflicting or duplicated')
    return target, parts


def download(pid, parts, result, report_path):
    jobs = Path(os.environ['LOCALAPPDATA']) / 'EplanEngineering' / 'DataPortal2027' / 'jobs'
    pending = [list(parts)] if parts else []
    while pending:
        batch = pending.pop()
        numbers = [parts[portal_id] for portal_id in batch]
        job_id = uuid.uuid4().hex
        folder = jobs / job_id
        report = folder / 'portal-result.json'
        result['jobs'].append({'jobId': job_id, 'report': str(report), 'partNumbers': numbers})
        merge.save_json(report_path, result)
        response = pipe_exchange(pid, {'operation': 'download', 'jobId': job_id,
                                       'partIds': batch, 'expectedPartNumbers': numbers})
        if (len(batch) > 1 and response.get('success') is False and response.get('finished') is True and
                response.get('operation') == 'download' and response.get('jobId') == job_id and
                response.get('error') == 'manifestRequestFailed' and response.get('manifestHttpStatus') == 413):
            middle = len(batch) // 2
            pending.extend([batch[middle:], batch[:middle]])
            continue
        merge.require(response.get('success') is True, f'Data Portal job {job_id} failed; inspect its result before retrying')
        del response  # The persisted report is authoritative and can include a large manifest.
        source = merge.read_json(report)
        merge.require(source.get('jobId') == job_id and source.get('operation') == 'download' and
                      source.get('finished') is True and source.get('success') is True and
                      source.get('completeFilesDownloaded') is True and
                      source.get('protectedRequestHttpStatus') == 200 and
                      source.get('licenseHttpStatus') == 200 and
                      source.get('manifestHttpStatus') == 200 and
                      str(source.get('portalLicenseResult')) not in ('None', '', '0', '1') and
                      merge.same_path(source['downloadDirectory'], folder / 'downloads'),
                      'Portal result is incomplete or not from this job')
        packages = [row['partNumber'] for row in source['packages'] if str(row.get('mainPart')) == '1']
        merge.require(len(packages) == len(numbers) and set(packages) == set(numbers),
                      'Downloaded packages differ from this Excel batch')
        result['downloadResults'].append(str(report))
        merge.save_json(report_path, result)


def unchanged_managed(match_path, database, managed_root, output, config, launcher):
    if not (managed_root / 'state.json').is_file():
        return {}
    plan = merge.read_json(match_path)
    selected = merge.selected_sources(plan, confirm_online=False)
    merge.configure_native(config, launcher)
    with merge.managed_lock(managed_root):
        if (managed_root / 'pending.json').exists():
            return {}  # Reconciliation must handle pending state through the existing recovery path.
        state = merge.load_state(managed_root, database)
        if not state['entities']:
            return {}
        baseline = merge.native_job(output / 'before-download', 'snapshot', database)
        merge.preflight_managed_dependencies(baseline, state)
        return merge.verified_managed_skips(selected, state, baseline,
                                            merge.native_path_map(output / 'before-download'))


def plan_without_skipped(match_path, remaining, output):
    plan = merge.read_json(match_path)
    plan['items'] = [item for item in plan['items'] if item['portalId'] in remaining]
    summary = plan['summary']
    summary.update(rows=len(plan['items']), queriedModels=len({item['requestedModel'] for item in plan['items']}),
                   byStatus={'matched': len(plan['items'])}, eligibleUniquePortalIds=sorted(remaining))
    filtered = output / 'download-parts-plan.json'
    merge.save_json(filtered, plan)
    return filtered


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    action = parser.add_mutually_exclusive_group(required=True)
    action.add_argument('--status', action='store_true')
    action.add_argument('--workbook', type=Path)
    parser.add_argument('--database', type=Path, help='Explicit existing file-based EPLAN library')
    parser.add_argument('--managed-dir', type=Path)
    parser.add_argument('--native-launcher', type=Path, default=NATIVE)
    parser.add_argument('--config', type=Path)
    parser.add_argument('--ca-bundle', type=Path)
    parser.add_argument('--output', type=Path)
    parser.add_argument('--skip-unchanged-managed', action='store_true',
                        help='Skip a download only after verifying the exact revision and the managed local baseline.')
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--plan-only', action='store_true', help='Download and prepare a merge plan (default).')
    mode.add_argument('--apply', action='store_true', help='Apply the verified plan to the selected library.')
    args = parser.parse_args(argv)
    if os.name != 'nt':
        parser.error('This bridge operates through EPLAN 2027 on Windows.')
    if args.status:
        print(json.dumps(discover_bridge(), ensure_ascii=False))
        return 0
    if args.database is None:
        parser.error('--workbook requires an explicit --database.')
    database = args.database.resolve(strict=True)
    merge.require(database.is_file() and database.suffix.lower() == '.alk', 'Expected an existing EPLAN library')
    launcher = args.native_launcher.resolve(strict=True)
    config = load_config(args.config)
    managed_root = config.path_for('managedDir', cli=args.managed_dir) or database.parent / 'EplanEngineeringDataPortal'
    plan_only = not args.apply
    workbook = args.workbook.resolve(strict=True)
    output = (args.output or managed_root / 'runs' / ('2027-' + datetime.now().strftime('%Y%m%d-%H%M%S-') +
                                                       uuid.uuid4().hex[:8])).resolve()
    output.mkdir(parents=True, exist_ok=False)
    report_path = output / 'pipeline-result.json'
    result = {'schemaVersion': 1, 'startedAt': merge.now(), 'workbook': str(workbook), 'database': str(database),
              'planOnly': plan_only, 'jobs': [], 'downloadResults': [], 'skippedBeforeDownload': 0,
              'success': False, 'finished': False}
    try:
        result['stage'] = 'excel_preflight'
        original_hash = check_intake(workbook, output)
        result.update(stage='matching', inputSha256=original_hash)
        merge.save_json(report_path, result)
        match_path, parts = match(workbook, output, original_hash, batch_partscheck=True,
                                  config=config.path, ca_bundle=args.ca_bundle)
        result['uniquePortalParts'] = len(parts)
        skipped = {}
        if args.skip_unchanged_managed:
            result['stage'] = 'verify_managed_baselines'
            skipped = unchanged_managed(match_path, database, managed_root, output, config, launcher)
            if skipped:
                result.update(skippedBeforeDownload=len(skipped), skippedBeforeDownloadParts=sorted(skipped))
                parts = {portal_id: number for portal_id, number in parts.items() if number not in skipped}
                if not parts:
                    merge.require(merge.sha(workbook) == original_hash, 'The workbook changed after matching')
                    result.update(success=True, stage='managed_unchanged', databaseModified=False)
                    return 0
                match_path = plan_without_skipped(match_path, parts, output)
        status = discover_bridge()
        result.update(stage='downloading', bridgePid=status['pid'], bridgeVersion=status['bridgeVersion'])
        download(status['pid'], parts, result, report_path)
        merge.require(merge.sha(workbook) == original_hash, 'The workbook changed after matching')
        result['stage'] = 'reconciling'
        merge.save_json(report_path, result)
        merge_output = output / 'merge'
        arguments = ['--database', str(database), '--managed-dir', str(managed_root), '--native-launcher', str(launcher),
                     '--output', str(merge_output), '--match-plan', str(match_path)]
        for report in result['downloadResults']:
            arguments.extend(['--result', report])
        if config.path is not None:
            arguments.extend(['--config', str(config.path)])
        if args.ca_bundle is not None:
            arguments.extend(['--ca-bundle', str(args.ca_bundle)])
        if args.apply:
            arguments.append('--apply')
        code = merge.main(arguments, require_selected_database=args.apply,
                          allow_construction=True, batch_partscheck=True, bulk_inserts=True,
                          skipped_before_download=skipped)
        result['merge'] = merge.read_json(merge_output / 'merge-result.json')
        merge.require(code == 0 and result['merge']['success'] is True, 'Library reconciliation stopped; see the merge report')
        result.update(success=True, stage='planned' if plan_only else 'complete')
        return 0
    except Exception as error:
        result.update(errorType=type(error).__name__, error=str(error))
        return 1
    finally:
        result.update(finished=True, finishedAt=merge.now())
        merge.save_json(report_path, result)
        print(json.dumps({'success': result['success'], 'stage': result['stage'], 'report': str(report_path)},
                         ensure_ascii=False), flush=True)


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    try:
        raise SystemExit(main())
    except (OSError, RuntimeError, ValueError, subprocess.TimeoutExpired) as error:
        print(json.dumps({'success': False, 'error': str(error)}, ensure_ascii=False), file=sys.stderr)
        raise SystemExit(1)
