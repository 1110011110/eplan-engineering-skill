"""Prepare an auditable reconciliation of verified portal data with an existing library.

This entry point never uses UI automation. Plan-only is available independently
of the native apply/recovery implementation; production apply remains gated.
"""
from __future__ import annotations

import argparse
from collections import Counter
from contextlib import contextmanager
from copy import deepcopy
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import uuid
import xml.etree.ElementTree as ET
from urllib.parse import urlsplit

import import_online as importer
import version_policy as policy


ROOT = Path(__file__).resolve().parent
RUNTIME = ROOT.parents[1]
sys.path.insert(0, str(RUNTIME.parent / 'scripts'))
from _common import load_config
import partscheck_match as matcher

DEFAULT_NATIVE = RUNTIME / 'local-bin' / 'NativeLauncher.exe'
NATIVE = DEFAULT_NATIVE
NATIVE_ENV = None
SUPPORTED = {'part', 'terminal', 'accessorylist', 'address'}
NAME_PROPERTIES = {'terminal': 'P_PART_TERMINAL_NAME', 'accessorylist': 'P_PART_ACCESSORYLIST_NAME'}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def now():
    return datetime.now(timezone.utc).isoformat()


def read_json(path):
    return json.loads(Path(path).read_text(encoding='utf-8-sig'))


def sha(path):
    h = hashlib.sha256()
    with Path(path).open('rb') as handle:
        for block in iter(lambda: handle.read(1024 * 1024), b''):
            h.update(block)
    return h.hexdigest()


def save_json(path, value):
    path = Path(path)
    temporary = path.with_name(path.name + '.' + uuid.uuid4().hex + '.tmp')
    with temporary.open('x', encoding='utf-8') as handle:
        json.dump(value, handle, ensure_ascii=False, indent=2)
        handle.flush()
        os.fsync(handle.fileno())
    os.replace(temporary, path)


def same_path(first, second):
    return os.path.normcase(str(Path(first).resolve())) == os.path.normcase(str(Path(second).resolve()))


def check_native_paths(paths):
    for value in paths:
        path = Path(value).resolve()
        require(len(str(path)) < 260 and len(str(path.parent)) < 248,
                'Native Windows path length limit exceeded before writing library: ' + str(path))


@contextmanager
def managed_lock(root):
    root.mkdir(parents=True, exist_ok=True)
    with (root / 'merge.lock').open('a+b') as handle:
        handle.seek(0, os.SEEK_END)
        if handle.tell() == 0:
            handle.write(b'0')
            handle.flush()
        handle.seek(0)
        if os.name == 'nt':
            import msvcrt
            msvcrt.locking(handle.fileno(), msvcrt.LK_NBLCK, 1)
        else:
            import fcntl
            fcntl.flock(handle.fileno(), fcntl.LOCK_EX | fcntl.LOCK_NB)
        try:
            yield
        finally:
            handle.seek(0)
            if os.name == 'nt':
                msvcrt.locking(handle.fileno(), msvcrt.LK_UNLCK, 1)
            else:
                fcntl.flock(handle.fileno(), fcntl.LOCK_UN)


def native_job(folder, operation, database, files=(), timeout=240):
    """Run only snapshot/stage while preparing; apply is a separate gated step."""
    require(operation in ('snapshot', 'stage', 'snapshot-and-stage'), 'Unexpected planning native operation')
    check_native_paths([database, folder / 'native-plan.xml', folder / 'snapshot.xml',
                        Path(database).with_suffix('.adb') / 'ArticleLibrary.eod', *files])
    if operation == 'snapshot-and-stage':
        check_native_paths([folder / 'candidate' / 'Candidate.adb' / 'ArticleLibrary.eod'])
    folder.mkdir(parents=True, exist_ok=False)
    plan = ET.Element('nativePlan', operation=operation, database=str(database))
    for path in files:
        ET.SubElement(plan, 'file', path=str(path), sha256=sha(path))
    ET.ElementTree(plan).write(folder / 'native-plan.xml', encoding='utf-8', xml_declaration=True)
    options = {}
    if os.name == 'nt':
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = subprocess.SW_HIDE
        options.update(startupinfo=startup, creationflags=subprocess.CREATE_NO_WINDOW)
    with (folder / 'stdout.txt').open('wb') as stdout, (folder / 'stderr.txt').open('wb') as stderr:
        process = subprocess.Popen([str(NATIVE), 'merge', str(folder / 'native-plan.xml')], stdin=subprocess.DEVNULL,
                                   stdout=stdout, stderr=stderr, env=NATIVE_ENV, **options)
        save_json(folder / 'process.json', {'pid': process.pid, 'operation': operation})
        try:
            code = process.wait(timeout=timeout)
        except subprocess.TimeoutExpired:
            process.terminate()  # This is our isolated read/stage host, never the user's LPM.
            process.wait(timeout=15)
            raise RuntimeError('Native planning host exceeded its deadline')
    result = ET.parse(folder / 'native-result.xml').getroot()
    require(code == 0 and result.get('success') == 'true' and result.get('ownHostExited') == 'true',
            'Native planning operation failed; inspect native-result.xml')
    require(result.findtext('selectedDatabaseAtStart') == result.findtext('selectedDatabaseAtEnd'),
            'Native operation changed selected database')
    snapshot = policy.read_snapshot(folder / 'snapshot.xml')
    require(same_path(snapshot['database'], database), 'Snapshot uses a different database')
    if operation != 'snapshot-and-stage':
        return snapshot
    staged = policy.read_snapshot(folder / 'staged-snapshot.xml')
    require(same_path(staged['database'], folder / 'candidate' / 'Candidate.alk'),
            'Candidate snapshot uses a different database')
    return snapshot, staged


def selected_sources(plan, *, batch_partscheck=False, ca_bundle=None, confirm_online=True):
    require(plan.get('operation') == 'catalog_match_only', 'Unexpected match plan')
    require(not [w for w in plan.get('warnings', []) if w.get('reason') != 'sheet_missing'], 'Unresolved input warnings')
    formal = [r for r in plan['items'] if r.get('sourceKind') == 'formal']
    require(bool(formal), 'No formal parts')
    require(plan.get('region') == 'cn' and plan.get('portalBase') == matcher.PORTALS['cn'],
            'Download receipt reconciliation requires the China catalog match plan')
    fresh_results = {}
    if confirm_online:
        catalog = matcher.Catalog('cn', 25, ca_bundle=ca_bundle)
        models = list(dict.fromkeys(item['requestedModel'] for item in formal))
        fresh_results = (catalog.match_batch(models) if batch_partscheck else
                         {model: catalog.match_single(model) for model in models})
    selected = {}
    for item in formal:
        require(item.get('matchStatus') == 'matched' and item.get('eligibleForProject') is True, 'Unresolved formal part')
        candidates = [c for c in item['query']['candidates'] if c['portalId'] == item['portalId']]
        require(len(candidates) == 1 and candidates[0]['partNumber'] == item['partNumber'], 'Selected candidate ambiguous')
        candidate = candidates[0]
        metadata = {'partNumber': item['partNumber'], 'portalId': item['portalId'],
                    'portalVersion': candidate.get('partVersion'), 'manufacturer': candidate['manufacturerCode'],
                    'portalRegion': 'cn' if '.com.cn/' in plan['portalBase'] + '/' else 'global'}
        if item['partNumber'] in selected:
            require(metadata == selected[item['partNumber']]['identity'], 'Conflicting source identities for one part')
            continue
        require(metadata['portalVersion'] is not None, 'Source plan lacks portal revision token')
        if not confirm_online:
            selected[item['partNumber']] = {'identity': metadata}
            continue
        fresh = fresh_results[item['requestedModel']]
        exact = [c for c in fresh.get('candidates', []) if c['portalId'] == item['portalId']]
        require(not fresh.get('error') and len(exact) == 1, 'Post-download exact source check failed')
        require(all(exact[0].get(k) == candidate.get(k) for k in ('portalId', 'partNumber', 'partVersion', 'manufacturerCode')),
                'Portal identity/revision changed during download; get a new plan and download')
        selected[item['partNumber']] = {'identity': metadata, 'freshPortalConfirmed': True,
                                        'confirmationMode': 'post-download-public-partscheck',
                                        'confirmationMethod': fresh.get('queryMethod', 'GET')}
    require({r['portalId'] for r in plan['items'] if r.get('sourceKind') == 'formal'} == set(plan['summary']['eligibleUniquePortalIds']),
            'Match plan summary disagrees with formal identities')
    return selected


def package_metadata(result_paths, selected, evidence):
    prepared = {(r['type'], r['locator'].replace('\\', '/').casefold()): r for r in evidence['files']}
    output = {}
    for result_path in result_paths:
        report = read_json(result_path)
        downloaded = {r['locator']: r for r in report['downloadedFiles']}
        for package in report['packages']:
            if str(package.get('mainPart')) != '1':
                continue
            number = package['partNumber']
            require(number in selected, 'Downloaded main package absent from exact match plan')
            resources = []
            for item in package['items']:
                row = downloaded[item['locator']]
                stored = prepared[(item['type'], item['locator'].replace('\\', '/').casefold())]
                resources.append({'type': item['type'], 'locator': item['locator'], 'sha256': row['sha256'],
                                  'bytes': row['bytes'], 'path': stored['path'], 'origin': 'data-portal'})
            graph = policy.resource_graph_manifest(resources)
            parts = [part for resource in resources if resource['type'] == 'partxml'
                     for part in ET.parse(resource['path']).getroot().findall('part')
                     if part.get('P_ARTICLE_PARTNR') == number]
            require(len(parts) == 1, 'One native source part XML is required for each main package')
            source = parts[0]
            identity = dict(selected[number]['identity'])
            require(source.get('P_ARTICLE_MANUFACTURER') == identity['manufacturer'], 'Portal source manufacturer differs from matched identity')
            identity['uniqueId'] = source.get('P_ARTICLE_UNIQUEID', '')
            row = {'sourceFingerprint': graph['sha256'], 'sourceUtc': source.get('P_PART_LASTCHANGE_DATE_UTC'),
                   'resources': resources, 'sourceOrderNumber': source.get('P_ARTICLE_ORDERNR', ''),
                   'variantKeys': policy.part_variant_keys(source), **selected[number], 'identity': identity}
            require(number not in output or output[number]['sourceFingerprint'] == row['sourceFingerprint'], 'Conflicting package revisions across batches')
            output[number] = row
    require(set(output) == set(selected), 'Download packages do not exactly cover the match plan')
    return output


def load_state(managed_root, database):
    path = managed_root / 'state.json'
    if not path.exists():
        return {'schemaVersion': 1, 'libraryId': str(uuid.uuid4()), 'database': str(database), 'entities': {}}
    state = read_json(path)
    require(state.get('schemaVersion') == 1 and same_path(state['database'], database), 'Managed state belongs to another database/schema')
    require(isinstance(state.get('entities'), dict), 'Invalid managed state entities')
    return state


def current_resource_graph(state):
    if state.get('baselineResourceGraphHash') is None:
        return None
    rows = []
    for resource in state.get('resources', []):
        path = Path(resource['path'])
        if not path.is_file():
            return None
        rows.append(dict(resource, sha256=sha(path), bytes=path.stat().st_size))
    return policy.resource_graph_manifest(rows)['sha256']


def verified_managed_skips(selected, state, snapshot, path_map):
    """Only skip exact, unchanged catalog identities with verified native and file baselines."""
    variants = {}
    for item in snapshot['entities'].values():
        if item['kind'] == 'part':
            variants.setdefault(item['number'], []).append(item)

    def matches(item, identity):
        saved = state['entities'].get(item['key'], {})
        enrolled = saved.get('identity', {})
        version = identity['portalVersion']
        if (type(version) not in (str, int) or version == '' or
                type(saved.get('portalVersion')) is not type(version) or saved.get('portalVersion') != version or
                not saved.get('lastSuccessfulRun') or not saved.get('sourceFingerprint') or
                item['nativeHash'] != saved.get('baselineNativeHash') or
                item.get('hashAlgorithm') != saved.get('hashAlgorithm') or
                item.get('manufacturer') != identity['manufacturer'] or
                enrolled.get('manufacturer') != identity['manufacturer'] or
                enrolled.get('portalRegion') != identity['portalRegion'] or
                type(enrolled.get('portalId')) is not int or enrolled['portalId'] != identity['portalId'] or
                (enrolled.get('uniqueId') and enrolled['uniqueId'] != item.get('uniqueId'))):
            return False
        expected_graph = saved.get('baselineResourceGraphHash')
        if not expected_graph or not isinstance(saved.get('resources'), list):
            return False
        try:
            current = actual_resource_files(item, path_map)
            recorded = saved['resources']
            if (policy.resource_graph_manifest(recorded)['sha256'] != expected_graph or
                    policy.resource_graph_manifest(current)['sha256'] != expected_graph):
                return False
            recorded_paths = {row['locator']: row['path'] for row in recorded}
            return all(row['locator'] in recorded_paths and
                       same_path(row['path'], recorded_paths[row['locator']]) for row in current)
        except (OSError, ValueError, KeyError, TypeError, ET.ParseError):
            return False

    skipped = {}
    for number, chosen in selected.items():
        identity = chosen['identity']
        if identity['partNumber'] != number:
            continue
        distribution = variants.get(number, [])
        if distribution and all(matches(item, identity) for item in distribution):
            # A missing managed variant must never silently disappear from the review.
            try:
                stored_keys = {key for key in state['entities'] if json.loads(key)[:2] == ['part', number]}
            except (ValueError, TypeError):
                continue
            if stored_keys == {item['key'] for item in distribution}:
                skipped[number] = chosen
    return skipped


def migration_entries(path, database):
    if not path.exists():
        return {}
    data = read_json(path)
    require(data.get('schemaVersion') == 1 and same_path(data['database'], database), 'Migration policy database mismatch')
    entries = {row['key']: row for row in data['entries']}
    require(len(entries) == len(data['entries']), 'Duplicate reviewed migration keys')
    return entries


def apply_overlays(prepared_files, before, state, packages, migrations, persistent):
    """Modify only copies in this new persistent run, never downloaded/legacy originals."""
    active, approvals, attributes = {}, {}, {}
    for path in prepared_files:
        tree = ET.parse(path)
        for part in tree.getroot().findall('part'):
            for key in policy.part_variant_keys(part):
                package = packages[part.get('P_ARTICLE_PARTNR')]
                previous = state['entities'].get(key)
                approval = migrations.get(key)
                old = before['entities'].get(key)
                overlays, saved_attributes = [], {}
                if previous:
                    overlays = previous.get('overlays', [])
                    saved_attributes = previous.get('preservedAttributes', {})
                elif approval:
                    require(old is not None and old['nativeHash'] == approval['expectedBeforeNativeHash'], 'Reviewed migration native hash no longer matches')
                    require(package['sourceFingerprint'] == approval['sourceFingerprint'], 'Reviewed migration source fingerprint differs')
                    require(package['identity']['manufacturer'] == approval['manufacturer'] and package['sourceOrderNumber'] == approval['orderNumber'], 'Reviewed migration source identity differs')
                    require(str(package['sourceUtc']) == str(approval['sourceUtc']), 'Reviewed migration source date differs')
                    original = ET.fromstring(old['dataXml'])
                    for overlay in approval.get('preserveLegacyProperties', []):
                        require(original.get(overlay['property']) == overlay['expectedValue'], 'Reviewed legacy property changed')
                    overlays = approval.get('preserveLegacyProperties', [])
                    saved_attributes = approval.get('preserveAttributes', {})
                    require(all(original.get(k) == v for k, v in saved_attributes.items()), 'Reviewed preserved attribute changed')
                    approvals[key] = {'expectedBeforeNativeHash': old['nativeHash'], 'sourceFingerprint': package['sourceFingerprint'],
                                      'reason': approval.get('reason'), 'reviewedAt': approval.get('reviewedAt')}
                active[key] = []
                attributes[key] = {}
                for attribute, value in saved_attributes.items():
                    if not part.get(attribute):
                        part.set(attribute, value)
                        attributes[key][attribute] = value
                for overlay in overlays:
                    if part.get(overlay['property']):
                        continue  # Current portal property takes priority over a legacy overlay.
                    source = Path(overlay.get('path', overlay.get('sourcePath', ''))).resolve(strict=True)
                    require(source.stat().st_size == overlay['bytes'] and sha(source) == overlay['sha256'], 'Legacy-preserved resource changed or missing')
                    target = persistent / 'legacy' / overlay['sha256'][:16] / source.name
                    check_native_paths([target])
                    target.parent.mkdir(parents=True, exist_ok=True)
                    if not target.exists():
                        shutil.copyfile(source, target)
                    require(sha(target) == overlay['sha256'], 'Legacy resource copy mismatch')
                    part.set(overlay['property'], str(target))
                    active[key].append({'property': overlay['property'], 'path': str(target), 'type': overlay.get('kind', overlay.get('type', 'macro')),
                        'locator': 'legacy/' + overlay['sha256'] + '/' + source.name, 'sha256': overlay['sha256'], 'bytes': overlay['bytes'],
                        'origin': 'existing-library', 'status': 'legacy-preserved'})
        tree.write(path, encoding='utf-8', xml_declaration=True)
    return active, approvals, attributes


def namespace_dependencies(prepared_files, before, staged):
    renames = {}
    for key, record in staged['entities'].items():
        old = before['entities'].get(key)
        if record['kind'] in NAME_PROPERTIES and old and record['nativeHash'] != old['nativeHash']:
            renames[(record['kind'], record['name'])] = record['name'] + '__DP_' + record['nativeHash'][:8]
    if not renames:
        return {}
    for path in prepared_files:
        tree = ET.parse(path)
        for node in tree.iter():
            if node.tag in NAME_PROPERTIES:
                attribute = NAME_PROPERTIES[node.tag]
                name = node.get(attribute)
                if (node.tag, name) in renames:
                    node.set(attribute, renames[(node.tag, name)])
            terminal = node.get('P_ARTICLE_REF_TERMINAL_NAME')
            if ('terminal', terminal) in renames:
                node.set('P_ARTICLE_REF_TERMINAL_NAME', renames[('terminal', terminal)])
            if node.tag == 'accessoryposition' and node.get('parttype') == '13' and ('accessorylist', node.get('partnr')) in renames:
                node.set('partnr', renames[('accessorylist', node.get('partnr'))])
        tree.write(path, encoding='utf-8', xml_declaration=True)
    return {kind + ':' + name: replacement for (kind, name), replacement in renames.items()}


def shared_part_fingerprint(record):
    """Compare shared payload only; never sort ordered native child records."""
    audit = {'P_PART_CREATE', 'P_PART_LASTCHANGE', 'P_PART_CREATE_DATE_UTC', 'P_PART_LASTCHANGE_DATE_UTC'}
    root = ET.fromstring(record['dataXml'])
    for variant in list(root.findall('variant')):
        root.remove(variant)
    def shape(node):
        return [node.tag, sorted((k, v) for k, v in node.attrib.items() if k not in audit),
                node.text if node.text and node.text.strip() else '', [shape(child) for child in node]]
    return hashlib.sha256(json.dumps(shape(root), ensure_ascii=False, separators=(',', ':')).encode('utf-8')).hexdigest()


def preflight_managed_dependencies(before, state):
    for key, baseline in state['entities'].items():
        if json.loads(key)[0] == 'part':
            continue
        current = before['entities'].get(key)
        require(current is not None and current['nativeHash'] == baseline['baselineNativeHash'],
                'Managed dependency locally changed or deleted; namespace must not bypass baseline: ' + key)
        if baseline.get('baselineResourceGraphHash') is not None:
            require(current_resource_graph(baseline) == baseline['baselineResourceGraphHash'],
                    'Managed dependency resource changed or disappeared: ' + key)


def reusable_property_definition(existing, incoming):
    """Keep an existing definition when only its audit and extra translations differ."""
    existing_xml = ET.fromstring(existing['dataXml'])
    incoming_xml = ET.fromstring(incoming['dataXml'])
    if (existing_xml.tag != 'propertydefinition' or incoming_xml.tag != 'propertydefinition' or
            len(existing_xml) or len(incoming_xml) or
            (existing_xml.text or '').strip() != (incoming_xml.text or '').strip()):
        return False

    existing_fields = dict(existing_xml.attrib)
    incoming_fields = dict(incoming_xml.attrib)
    for fields in (existing_fields, incoming_fields):
        fields.pop('lastchange', None)
    for field in ('P_DMUSERPROPDEFTABLEENTRY_DESCRIPTION', 'P_DMUSERPROPDEFTABLEENTRY_DISPLAYNAME'):
        existing_text = existing_fields.pop(field, '')
        incoming_text = incoming_fields.pop(field, '')
        if existing_text == incoming_text:
            continue
        translations = []
        for value in (existing_text, incoming_text):
            entries = {}
            for entry in value.rstrip(';').split(';'):
                language, separator, label = entry.partition('@')
                if not separator or not re.fullmatch(r'[a-z]{2}_[A-Z]{2}', language) or language in entries:
                    return False
                entries[language] = label
            translations.append(entries)
        if not translations[1].items() <= translations[0].items():
            return False
    return existing_fields == incoming_fields


def make_decisions(before, staged, state, packages, active_overlays, approvals, *, allow_construction=False):
    decisions, candidates = [], {}
    for key, record in staged['entities'].items():
        candidate = dict(record)
        old = deepcopy(before['entities'].get(key))
        previous = state['entities'].get(key)
        if previous and old:
            old['resourceGraphHash'] = current_resource_graph(previous)
        if record['kind'] == 'part':
            package = packages.get(record['number'])
            require(package is not None and key in package['variantKeys'], 'Staged part/variant absent from downloaded source')
            resources = package['resources'] + active_overlays.get(key, [])
            candidate.update(package['identity'], sourceFingerprint=package['sourceFingerprint'], sourceUtc=package['sourceUtc'],
                             resourceGraphHash=policy.resource_graph_manifest(resources)['sha256'], resources=resources)
            if previous is not None and old is None:
                decision = {'key': key, 'action': 'conflict', 'canWrite': False,
                            'requiresBackup': False, 'reason': 'managed_part_deleted_locally'}
            else:
                decision = policy.decide_entity(local=old, incoming=candidate, managed=previous,
                                                fresh_portal_confirmed=package['freshPortalConfirmed'])
            if decision['action'] == 'unmanaged_conflict' and key in approvals:
                decision.update(action='reviewed_migration', canWrite=True, requiresBackup=True,
                                reason='exact_native_and_source_fingerprint_reviewed', migration=approvals[key])
        elif record['kind'] == 'address' and old:
            decision = {'key': key, 'action': 'skip', 'canWrite': False, 'requiresBackup': False, 'reason': 'existing_address_always_reused'}
        elif old and old['nativeHash'] == candidate['nativeHash']:
            decision = {'key': key, 'action': 'skip', 'canWrite': False, 'requiresBackup': False, 'reason': 'equal_shared_entity_reused'}
        elif record['kind'] == 'propertydefinition' and old and reusable_property_definition(old, candidate):
            decision = {'key': key, 'action': 'skip', 'canWrite': False,
                        'requiresBackup': False, 'reason': 'existing_property_definition_covers_source_translations'}
        elif record['kind'] not in SUPPORTED and not (allow_construction and record['kind'] == 'construction'):
            decision = {'key': key, 'action': 'conflict', 'canWrite': False, 'requiresBackup': False, 'reason': 'unsupported_shared_entity'}
        elif old:
            decision = {'key': key, 'action': 'conflict', 'canWrite': False, 'requiresBackup': False, 'reason': 'shared_name_collision_after_namespace'}
        else:
            decision = {'key': key, 'action': 'insert', 'canWrite': True, 'requiresBackup': True, 'reason': 'new_shared_entity'}
        candidate['overlays'] = active_overlays.get(key, [])
        candidates[key] = candidate
        decisions.append(dict(decision, kind=record['kind']))
    # A per-variant import may mutate shared parent fields of omitted siblings.
    involved_numbers = {r['number'] for r in candidates.values() if r['kind'] == 'part'}
    for number in involved_numbers:
        siblings = [key for key, r in before['entities'].items() if r['kind'] == 'part' and r['number'] == number]
        writing = [candidates[d['key']] for d in decisions if d['canWrite'] and candidates[d['key']].get('number') == number]
        shared_changes = any(shared_part_fingerprint(row) != shared_part_fingerprint(before['entities'][sibling])
                             for row in writing for sibling in siblings)
        if shared_changes and (len(siblings) > 1 or any(key not in candidates for key in siblings)):
            decisions.append({'key': policy.entity_key('part-family', name=number), 'kind': 'part-family',
                              'action': 'conflict', 'canWrite': False, 'requiresBackup': False, 'reason': 'multi_variant_shared_update_requires_review'})
    return decisions, candidates


def snapshot_hashes(snapshot):
    return {key: row['nativeHash'] for key, row in snapshot['entities'].items()}


def native_path_map(job):
    root = ET.parse(job / 'native-result.xml').getroot()
    return {p.get('variable'): p.get('value') for p in root.findall('./pathMap/path')}


def actual_resource_files(record, path_map):
    """Track actual native property paths, never substitute an unused incoming copy."""
    files = []
    root = ET.fromstring(record['dataXml'])
    def walk(node, location):
        for attribute, value in node.attrib.items():
            kind = ('macro' if attribute in ('P_ARTICLE_MACRO', 'P_ARTICLE_GROUPSYMBOLMACRO', 'symbolmacro')
                    or (attribute.startswith('P_ARTICLE_GROUPSYMBOLMACRO_') and
                        not re.fullmatch(r'P_ARTICLE_GROUPSYMBOLMACRO_CUSTOM_VARIANT-[0-9]+', attribute)) else
                    'picture' if attribute == 'P_ARTICLE_PICTUREFILE' else
                    'document' if attribute == 'P_ARTICLE_EXTERNAL_DOCUMENT_URL'
                    or re.fullmatch(r'P_ARTICLE_EXTERNAL_DOCUMENT_[0-9]+', attribute) else None)
            if kind is None or not value.strip():
                continue
            first = value.split('\n', 1)[0].rstrip('\r')
            if urlsplit(first).scheme.lower() in ('http', 'https'):
                require(kind == 'document', 'Non-document external resource URL')
                continue
            variable = {'macro': 'MD_MACROS', 'picture': 'MD_IMG', 'document': 'MD_DOCUMENTS'}[kind]
            if first.startswith('$('):
                prefix = '$(' + variable + ')'
                require(first.startswith(prefix) and variable in path_map, 'Unsupported native resource variable')
                path = Path(path_map[variable]) / first[len(prefix):].lstrip('\\/')
            else:
                path = Path(first)
                if not path.is_absolute():
                    require(variable in path_map, 'Relative resource path lacks a native path map')
                    path = Path(path_map[variable]) / path
            require(not str(path).startswith(('\\\\', '//')), 'UNC resource requires explicit support')
            path = path.resolve(strict=True)
            require(path.is_file(), 'Native referenced resource is missing')
            slot = location + '/@' + attribute
            files.append({'type': kind, 'locator': 'native-reference/' + hashlib.sha256(slot.encode()).hexdigest(),
                          'path': str(path), 'sha256': sha(path), 'bytes': path.stat().st_size,
                          'property': attribute, 'nativeLocation': location})
        for index, child in enumerate(node):
            walk(child, location + '/' + child.tag + '[' + str(index) + ']')
    walk(root, root.tag)
    return files


def next_managed_state(state, before, candidates, decisions, preserved, path_map, run_id):
    next_state = deepcopy(state)
    next_state.update(updatedAt=now(), lastSuccessfulRun=run_id)
    checked = []
    for decision in decisions:
        key = decision['key']
        old_state = state['entities'].get(key)
        if decision['action'] == 'skip':
            if old_state and decision['kind'] == 'part':
                checked.append(key)
            continue
        require(decision['canWrite'] or decision['action'] == 'adopt', 'Cannot make state for unresolved entity')
        record = candidates[key] if decision['canWrite'] else before['entities'][key]
        incoming = dict(candidates[key])
        incoming.setdefault('sourceFingerprint', incoming['nativeHash'])
        resources = actual_resource_files(record, path_map)
        verified = dict(record, resourceGraphHash=policy.resource_graph_manifest(resources)['sha256'])
        item = policy.make_managed_state(incoming=incoming, verified_local=verified, previous=old_state,
                                         run_id=run_id, observed_at=now())
        item.update(resources=resources, overlays=deepcopy(incoming.get('overlays', [])),
                    preservedAttributes=preserved.get(key, {}))
        if old_state:
            item['overlayHistory'] = deepcopy(old_state.get('overlayHistory', [])) + deepcopy(old_state.get('overlays', []))
        if decision.get('migration'):
            item['reviewedMigration'] = decision['migration']
        next_state['entities'][key] = item
        checked.append(key)
    return next_state, checked


def verify_state_readback(snapshot, next_state, checked):
    for key in checked:
        baseline = next_state['entities'][key]
        require(key in snapshot['entities'] and snapshot['entities'][key]['nativeHash'] == baseline['baselineNativeHash'],
                'Native readback differs from pending managed baseline')
        require(current_resource_graph(baseline) == baseline.get('baselineResourceGraphHash'),
                'Actual managed resource bytes changed or disappeared')


def process_alive(pid):
    if os.name != 'nt':
        try:
            os.kill(pid, 0)
            return True
        except ProcessLookupError:
            return False
    import ctypes
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.OpenProcess.argtypes = [ctypes.c_ulong, ctypes.c_int, ctypes.c_ulong]
    kernel.OpenProcess.restype = ctypes.c_void_p
    kernel.WaitForSingleObject.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
    kernel.CloseHandle.argtypes = [ctypes.c_void_p]
    handle = kernel.OpenProcess(0x00100000, False, int(pid))
    if not handle:
        require(ctypes.get_last_error() == 87, 'Cannot determine previous process state; keep pending')
        return False
    try:
        status = kernel.WaitForSingleObject(handle, 0)
        require(status in (0, 258), 'Cannot determine previous process exit; keep pending')
        return status == 258
    finally:
        kernel.CloseHandle(handle)


def invoke_apply_job(job, timeout=240):
    options = {}
    if os.name == 'nt':
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = subprocess.SW_HIDE
        options.update(startupinfo=startup, creationflags=subprocess.CREATE_NO_WINDOW)
    attempt = uuid.uuid4().hex[:12]
    if (job / 'native-result.xml').exists():
        (job / 'native-result.xml').rename(job / ('native-result-before-' + attempt + '.xml'))
    save_json(job / 'apply-process.json', {'pid': None, 'phase': 'launching', 'attempt': attempt, 'startedAt': now()})
    with (job / 'apply-stdout.txt').open('ab') as stdout, (job / 'apply-stderr.txt').open('ab') as stderr:
        process = subprocess.Popen([str(NATIVE), 'merge', str(job / 'native-plan.xml')], stdin=subprocess.DEVNULL,
                                   stdout=stdout, stderr=stderr, env=NATIVE_ENV, **options)
        save_json(job / 'apply-process.json', {'pid': process.pid, 'phase': 'running', 'attempt': attempt, 'startedAt': now()})
        try:
            code = process.wait(timeout=timeout)
        except subprocess.TimeoutExpired:
            # A database writer is never killed merely for a client timeout.
            raise RuntimeError('Native apply/recovery still running; pending state retained, do not resubmit')
    result = ET.parse(job / 'native-result.xml').getroot()
    return code, result


def verify_backup_evidence(job, before_hashes):
    native = ET.parse(job / 'native-result.xml').getroot()
    archive, restored = native.find('archive'), native.find('restore')
    require(archive is not None and sha(archive.get('path')) == archive.get('sha256')
            and restored is not None and restored.get('entityHashesMatched') == 'true', 'Formal backup/restore evidence missing')
    require(snapshot_hashes(policy.read_snapshot(job / 'restored-snapshot.xml')) == before_hashes,
            'Formal backup restored entity keys/content differ')
    return archive.get('path')


def pending_done(managed_root, pending, resolution):
    history = managed_root / 'history'
    history.mkdir(exist_ok=True)
    save_json(history / (pending['runId'] + '.json'), dict(pending, resolution=resolution, resolvedAt=now()))
    (managed_root / 'pending.json').unlink()


def recover_pending(managed_root, database, output, plan_only):
    path = managed_root / 'pending.json'
    if not path.exists():
        return
    pending = read_json(path)
    require(same_path(pending['database'], database), 'Pending job belongs to another database')
    job = Path(pending['applyJob'])
    process_path = job / 'apply-process.json'
    process = read_json(process_path) if process_path.exists() else {}
    if process.get('pid') is None:
        native_path = job / 'native-result.xml'
        require(native_path.exists() and ET.parse(native_path).getroot().get('ownHostExited') == 'true',
                'launch_uncertain: no reliable PID or native exit evidence; pending retained')
    else:
        require(not process_alive(process['pid']), 'Previous native writer still running; no parallel recovery')
    current = native_job(output / ('recovery-check-' + uuid.uuid4().hex[:8]), 'snapshot', database)
    current_hashes = snapshot_hashes(current)
    journal = ET.parse(job / 'journal.xml').getroot() if (job / 'journal.xml').exists() else None
    if journal is not None and journal.get('state') == 'verified':
        require(current_hashes == pending['expectedAfterHashes'], 'Verified pending apply no longer matches current full library')
        verify_backup_evidence(job, pending['beforeHashes'])
        verify_state_readback(current, pending['nextState'], pending['checkedStateKeys'])
        save_json(managed_root / 'state.json', pending['nextState'])
        pending_done(managed_root, pending, 'verified_state_committed')
        return
    if journal is None or journal.get('state') == 'rolledBack':
        require(current_hashes == pending['beforeHashes'], 'No-journal/rolled-back pending job differs from original full library')
        pending_done(managed_root, pending, 'no_mutation_or_rollback_verified')
        return
    require(not plan_only, 'Incomplete prior native apply needs recovery; plan-only does not change a library')
    tree = ET.parse(job / 'native-plan.xml')
    tree.getroot().set('operation', 'recover')
    tree.write(job / 'native-plan.xml', encoding='utf-8', xml_declaration=True)
    code, result = invoke_apply_job(job)
    require(code == 0 and result.get('success') == 'true' and result.get('rollbackConfirmed') == 'true'
            and result.get('ownHostExited') == 'true', 'Native recovery is not confirmed; pending retained')
    restored = policy.read_snapshot(job / 'after-snapshot.xml')
    require(snapshot_hashes(restored) == pending['beforeHashes'], 'Recovery did not restore complete previous snapshot')
    pending_done(managed_root, pending, 'native_recovery_verified')


def execute_merge(output, database, managed_root, state, before, candidates, decisions, preserved, *, bulk_inserts=False):
    run_id = output.name + '-' + uuid.uuid4().hex[:12]
    path_map = native_path_map(output / 'before')
    next_state, checked = next_managed_state(state, before, candidates, decisions, preserved, path_map, run_id)
    writing = [row for row in decisions if row['canWrite']]
    if not writing:
        fresh = native_job(output / 'no-write-readback', 'snapshot', database)
        require(snapshot_hashes(fresh) == snapshot_hashes(before), 'Library changed during no-write reconciliation')
        verify_state_readback(fresh, next_state, checked)
        save_json(managed_root / 'state.json', next_state)
        return {'databaseModified': False, 'added': 0, 'updated': 0, 'state': str(managed_root / 'state.json')}
    job = output / 'apply'
    job.mkdir()
    plan = ET.Element('nativePlan', operation='apply', database=str(database),
                      expectedSnapshot=str(output / 'before' / 'snapshot.xml'),
                      expectedSnapshotHash=sha(output / 'before' / 'snapshot.xml'),
                      backupXml=str(output / 'before' / 'all-items.xml'))
    use_bulk = bulk_inserts and len(writing) > 1 and all(
        row['action'] == 'insert' and row['key'] not in before['entities'] for row in writing)
    if use_bulk:
        plan.set('bulkInsert', 'true')
    changes = ET.SubElement(plan, 'changes')
    expected = snapshot_hashes(before)
    container_template = ET.parse(output / 'before' / 'all-items.xml').getroot()
    import_order = {'address': 0, 'terminal': 1, 'accessorylist': 2, 'construction': 3, 'part': 4}
    ordered = sorted(writing, key=lambda r: (import_order[r['kind']], r['key']))
    old_resource_backup = []
    frozen_old_resources = {}
    for decision in ordered:
        key = decision['key']
        if key in before['entities']:
            frozen = actual_resource_files(before['entities'][key], path_map)
            prior = state['entities'].get(key)
            if prior and prior.get('baselineResourceGraphHash') is not None:
                require(policy.resource_graph_manifest(frozen)['sha256'] == prior['baselineResourceGraphHash'],
                        'Old resource bytes changed after reconciliation decision')
            frozen_old_resources[key] = frozen
    for index, decision in enumerate(ordered, 1):
        key, candidate = decision['key'], candidates[decision['key']]
        source = ET.Element(container_template.tag, container_template.attrib)
        source.append(ET.fromstring(candidate['dataXml']))
        file = job / ('change-%04d.xml' % index)
        ET.ElementTree(source).write(file, encoding='utf-8', xml_declaration=True)
        attributes = {name: str(candidate[name]) for name in ('kind', 'number', 'variant', 'name', 'class') if name in candidate}
        attributes.update(before=before['entities'][key]['nativeHash'] if key in before['entities'] else 'ABSENT',
                          after=candidate['nativeHash'], file=str(file), sha256=sha(file),
                          mode='update' if key in before['entities'] else 'insert')
        ET.SubElement(changes, 'change', **attributes)
        expected[key] = candidate['nativeHash']
        if key in before['entities']:
            for resource in frozen_old_resources[key]:
                require(sha(resource['path']) == resource['sha256'], 'Old resource changed before backup copy')
                target = job / 'old-resources' / resource['sha256'][:16] / Path(resource['path']).name
                target.parent.mkdir(parents=True, exist_ok=True)
                if not target.exists():
                    shutil.copyfile(resource['path'], target)
                require(sha(target) == resource['sha256'], 'Old referenced resource backup checksum mismatch')
                require(sha(resource['path']) == resource['sha256'], 'Old resource changed while backup was copied')
                old_resource_backup.append(dict(resource, backupPath=str(target)))
    save_json(job / 'old-resource-backup.json', old_resource_backup)
    resources = ET.SubElement(plan, 'resources')
    paths = {}
    for rows in frozen_old_resources.values():
        for resource in rows:
            paths[resource['path']] = resource['sha256']
    for key in checked:
        for resource in next_state['entities'][key].get('resources', []):
            require(resource['path'] not in paths or paths[resource['path']] == resource['sha256'], 'Resource path has conflicting expected bytes')
            paths[resource['path']] = resource['sha256']
    for path, checksum in sorted(paths.items()):
        ET.SubElement(resources, 'file', path=path, sha256=checksum)
    check_native_paths([*paths, job / 'backup' / 'parts-backup.zw6',
                        job / 'restored' / database.name,
                        (job / 'restored' / database.name).with_suffix('.adb') / 'ArticleLibrary.eod',
                        *[Path(row.get('file')) for row in changes]])
    ET.ElementTree(plan).write(job / 'native-plan.xml', encoding='utf-8', xml_declaration=True)
    pending = {'schemaVersion': 1, 'runId': run_id, 'database': str(database), 'applyJob': str(job),
               'beforeHashes': snapshot_hashes(before), 'expectedAfterHashes': expected, 'nextState': next_state,
               'checkedStateKeys': checked, 'createdAt': now()}
    save_json(managed_root / 'pending.json', pending)
    code, native = invoke_apply_job(job)
    if code != 0 or native.get('success') != 'true':
        if native.get('rollbackConfirmed') == 'true':
            recover_pending(managed_root, database, output, False)
        raise RuntimeError('Native apply failed; inspect native result and pending recovery status')
    require(native.get('dataVerified') == 'true' and native.get('ownHostExited') == 'true', 'Native apply did not confirm readback/exit')
    if use_bulk:
        require(native.get('writeMode') == 'bulkInsert', 'Native apply did not confirm bulk insertion')
    archive = verify_backup_evidence(job, snapshot_hashes(before))
    after = policy.read_snapshot(job / 'after-snapshot.xml')
    require(snapshot_hashes(after) == expected, 'Full native after snapshot differs from planned changes')
    verify_state_readback(after, next_state, checked)
    save_json(managed_root / 'state.json', next_state)
    pending_done(managed_root, pending, 'applied_verified_state_committed')
    return {'databaseModified': True, 'writeMode': 'bulkInsert' if use_bulk else 'serial',
            'added': sum(r['kind'] == 'part' and r['action'] == 'insert' for r in writing),
            'updated': sum(r['kind'] == 'part' and r['action'] != 'insert' for r in writing),
            'nativeResult': str(job / 'native-result.xml'), 'formalBackup': archive,
            'state': str(managed_root / 'state.json')}


def configure_native(config, launcher):
    global NATIVE, NATIVE_ENV
    NATIVE_ENV = dict(os.environ)
    for key, env in (('eplanPlatformBin', 'EPLAN_PLATFORM_BIN'), ('eplanVariantBin', 'EPLAN_VARIANT_BIN')):
        if path := config.path_for(key, env=env):
            NATIVE_ENV[env] = str(path)
    NATIVE = launcher.resolve(strict=True)


def main(argv=None, *, require_selected_database=False,
         allow_construction=False, batch_partscheck=False, bulk_inserts=False, skipped_before_download=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--database', type=Path, required=True)
    parser.add_argument('--managed-dir', '--managed-root', dest='managed_dir', type=Path)
    parser.add_argument('--native-launcher', type=Path, default=DEFAULT_NATIVE)
    parser.add_argument('--config', type=Path)
    parser.add_argument('--ca-bundle', type=Path)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--match-plan', type=Path, required=True)
    parser.add_argument('--result', type=Path, action='append', required=True)
    parser.add_argument('--migration-policy', type=Path)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--plan-only', action='store_true', help='Prepare and stage only (default).')
    mode.add_argument('--apply', action='store_true', help='Apply the verified plan to the chosen library.')
    args = parser.parse_args(argv)
    config = load_config(args.config)
    ca_bundle = config.path_for('caBundle', cli=args.ca_bundle)
    configure_native(config, args.native_launcher)
    database, output = args.database.resolve(strict=True), args.output.resolve()
    require(database.is_file() and database.suffix.lower() == '.alk', 'Choose an existing file-based EPLAN library')
    managed_root = config.path_for('managedDir', cli=args.managed_dir) or database.parent / 'EplanEngineeringDataPortal'
    plan_only = not args.apply
    output.mkdir(parents=True, exist_ok=False)
    report_path = output / 'merge-result.json'
    report = {'schemaVersion': 1, 'startedAt': now(), 'finished': False, 'success': False, 'database': str(database),
              'planOnly': plan_only, 'report': str(report_path),
              'added': 0, 'updated': 0, 'skipped': 0, 'databaseModified': False}
    try:
        with managed_lock(managed_root):
            recover_pending(managed_root, database, output, plan_only)
            state = load_state(managed_root, database)
            report['stage'] = 'preparing_sources'
            save_json(report_path, report)
            selected = selected_sources(read_json(args.match_plan), batch_partscheck=batch_partscheck,
                                        ca_bundle=ca_bundle)
            persistent = managed_root / 'runs' / ('r-' + uuid.uuid4().hex[:16])
            persistent.parent.mkdir(parents=True, exist_ok=True)
            evidence = importer.prepare([p.resolve(strict=True) for p in args.result], persistent)
            report['persistentResources'] = str(persistent)
            packages = package_metadata(args.result, selected, evidence)
            migrations = migration_entries(args.migration_policy.resolve(), database) if args.migration_policy else {}
            files = [Path(row['path']) for row in evidence['preparedFiles']]
            report['stage'] = 'stage_candidate'
            save_json(report_path, report)
            if migrations:
                before = native_job(output / 'before', 'snapshot', database)
                overlays, approvals, preserved = apply_overlays(files, before, state, packages, migrations, persistent)
                staged = native_job(output / 'stage-1', 'stage', output / 'stage-1' / 'Candidate.alk', files)
                report['planningHost'] = 'separate-for-reviewed-migrations'
            else:
                # Without a reviewed migration, overlays are sourced from managed state alone.
                overlays, approvals, preserved = apply_overlays(files, {'entities': {}}, state, packages, {}, persistent)
                before, staged = native_job(output / 'before', 'snapshot-and-stage', database, files)
                report['planningHost'] = 'snapshot-and-stage'
            if require_selected_database:
                selection = ET.parse(output / 'before' / 'native-result.xml').getroot()
                actual = selection.findtext('selectedDatabaseResolved') or selection.findtext('selectedDatabaseAtStart')
                require(bool(actual) and same_path(actual, database),
                        'EPLAN selected database differs from the configured production library')
            preflight_managed_dependencies(before, state)
            if skipped_before_download:
                require(verified_managed_skips(skipped_before_download, state, before,
                                               native_path_map(output / 'before')) == skipped_before_download,
                        'Previously skipped managed entries changed during download; rerun with fresh state')
            renames = namespace_dependencies(files, before, staged)
            if renames:
                staged = native_job(output / 'stage-2', 'stage', output / 'stage-2' / 'Candidate.alk', files)
            decisions, candidates = make_decisions(before, staged, state, packages, overlays, approvals,
                                                   allow_construction=allow_construction)
            conflicts = [row for row in decisions if row['action'] in ('conflict', 'unmanaged_conflict', 'reject_downgrade')]
            review = {'schemaVersion': 1, 'database': str(database), 'beforeSnapshot': str(output / 'before' / 'snapshot.xml'),
                      'beforeSnapshotSha256': sha(output / 'before' / 'snapshot.xml'), 'decisions': decisions,
                      'renamedDependencies': renames, 'conflicts': conflicts,
                      'sourcePackages': {number: {k: row[k] for k in ('sourceFingerprint', 'sourceUtc', 'identity',
                                                                     'confirmationMode', 'confirmationMethod') if k in row}
                                         for number, row in packages.items()},
                      'preservedAttributes': preserved, 'overlays': overlays,
                      'persistentResources': str(persistent), 'appliesExistingDatabase': False}
            save_json(output / 'merge-plan.json', review)
            # Internal prepared material is local-only and contains no authentication data.
            save_json(output / 'candidate-records.json', candidates)
            report.update(plan=str(output / 'merge-plan.json'), conflicts=len(conflicts),
                plannedAdded=sum(r['kind'] == 'part' and r['action'] == 'insert' for r in decisions),
                plannedUpdated=sum(r['kind'] == 'part' and r['canWrite'] and r['action'] != 'insert' for r in decisions),
                skipped=sum(r['kind'] == 'part' and r['action'] == 'skip' for r in decisions))
            require(not conflicts, 'Reconciliation conflicts; existing library was not changed')
            if not plan_only:
                report.update(stage='applying')
                save_json(report_path, report)
                report.update(execute_merge(output, database, managed_root, state, before, candidates, decisions, preserved,
                                            bulk_inserts=bulk_inserts))
            report.update(success=True, stage='planned' if plan_only else 'complete')
        return 0
    except Exception as error:
        report.update(errorType=type(error).__name__, error=str(error))
        pending_path = managed_root / 'pending.json'
        if pending_path.exists():
            report.update(databaseModified=None, databaseState='recovery_required_or_unverified', pending=str(pending_path))
            try:
                job = Path(read_json(pending_path)['applyJob'])
                native_path = job / 'native-result.xml'
                if native_path.exists() and ET.parse(native_path).getroot().get('dataVerified') == 'true':
                    report.update(databaseModified=True, databaseState='native_verified_after_state_commit_pending')
            except (OSError, ValueError, ET.ParseError):
                pass
        elif (output / 'apply' / 'apply-process.json').exists():
            resolved = [p for p in (managed_root / 'history').glob('*.json')
                        if same_path(read_json(p).get('applyJob', ''), output / 'apply')]
            if resolved:
                report.update(databaseModified=False, databaseState='before_snapshot_verified_after_failure')
            else:
                report.update(databaseModified=None, databaseState='recovery_required_or_unverified')
        return 1
    finally:
        report.update(finished=True, finishedAt=now())
        save_json(report_path, report)
        print(json.dumps(report, ensure_ascii=False), flush=True)


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    raise SystemExit(main())
