"""Run the native, PDF, procurement and package release checks on a disposable project copy."""

from __future__ import annotations

import argparse
from collections import Counter
from contextlib import ExitStack
import json
import math
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import zipfile

if __package__:
    from ._common import SKILL_ROOT, configure_stdio
    from .check_source_coverage import check as check_source_coverage, read_object
    from .inspect_release import inspect
    from .package_release import package
else:
    from _common import SKILL_ROOT, configure_stdio
    from check_source_coverage import check as check_source_coverage, read_object
    from inspect_release import inspect
    from package_release import package


class GateFailure(RuntimeError):
    pass


def closed_database_marker(path):
    """Confirm exclusive access to each native database file and its four-byte sentinel."""
    files = (path, path.with_suffix(".eod"), path.with_suffix(".eox"))
    if os.name != "nt" or any(p.is_symlink() or not p.is_file() for p in files):
        return False
    import ctypes
    from ctypes import wintypes
    import msvcrt

    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    open_file = kernel.CreateFileW
    open_file.argtypes = (wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p,
                         wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE)
    open_file.restype = wintypes.HANDLE
    kernel.CloseHandle.argtypes = (wintypes.HANDLE,)
    kernel.CloseHandle.restype = wintypes.BOOL
    streams = []
    with ExitStack() as handles:
        for database_file in files:
            handle = open_file(str(database_file), 0x80000000, 0, None, 3, 0x80, None)
            if handle == ctypes.c_void_p(-1).value:
                return False
            try:
                descriptor = msvcrt.open_osfhandle(handle, os.O_RDONLY | os.O_BINARY)
            except OSError:
                kernel.CloseHandle(handle)
                raise
            streams.append(handles.enter_context(os.fdopen(descriptor, "rb")))
        # EPLAN changes the counter as the database is regenerated. Its value does not
        # establish exclusivity, which must be checked on the marker and both data files.
        marker = streams[0].read(5)
        return len(marker) == 4 and int.from_bytes(marker, "big") > 0


def copy_closed_database(source, destination):
    idle = []

    def omit_idle(folder, names):
        excluded = []
        for name in names:
            path = Path(folder) / name
            if path.is_symlink() or path.resolve() != path:
                raise GateFailure(f"Redirected native asset in isolated copy: {name}")
            if not name.casefold().endswith(".lck"):
                continue
            if not path.is_file() or not closed_database_marker(path):
                raise GateFailure(f"Active or unrecognized EPLAN lock in isolated copy: {name}")
            idle.append(path.relative_to(source).as_posix())
            excluded.append(name)
        return excluded

    shutil.copytree(source, destination, ignore=omit_idle)
    return sorted(idle)


def write_json(path, document):
    path.write_text(json.dumps(document, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def native_result(path):
    result = read_object(path).get("result")
    if not isinstance(result, dict):
        raise GateFailure(f"Missing native result in {path.name}")
    return result


def numbers(items, label):
    if not isinstance(items, list) or any(type(item) is not int or item < 1 for item in items):
        raise GateFailure(f"Invalid native PDF page indexes for {label}")
    return ",".join(str(item) for item in sorted(set(items)))


NATIVE_SUBSTANCE_GATES = (
    "graphicsPagesInCircuitRange", "zeroConnectionTerminals", "panelCoverageFailures",
    "fakeGraphicPanelOrLegend", "blackboxStandardDeviceAbuse",
    "topologyFailures", "safetyCircuitFailures", "malformedDeviceTags",
    "missingPlannedCables", "terminalRoleFailures",
)

DIAGNOSTIC_FILES = (
    "project.pdf", "visual.json", "audit.json", "inspect.json",
    "verify-all.json", "bom-diff.json", "source-coverage.json",
    "eplan-check.json", "duplicate-tag-conflicts.json",
)
DIAGNOSTIC_DIRS = ("redlines", "png-review")


def preserve_failed_diagnostics(scratch, target):
    """Copy key diagnostic artifacts out of scratch before TemporaryDirectory cleanup."""
    source = next((candidate for candidate in (scratch / "full", scratch / "review") if candidate.is_dir()), None)
    dest = target / "failed-diagnostics"
    copied = []
    if source is not None:
        for name in DIAGNOSTIC_FILES:
            item = source / name
            if item.is_file():
                dest.mkdir(parents=True, exist_ok=True)
                shutil.copy2(item, dest / name)
                copied.append(name)
        for name in DIAGNOSTIC_DIRS:
            folder = source / name
            if folder.is_dir():
                dest.mkdir(parents=True, exist_ok=True)
                shutil.copytree(folder, dest / name, dirs_exist_ok=True)
                copied.append(name + "/")
    reports_receipt = scratch / "reports" / "build-reports.json"
    if reports_receipt.is_file():
        dest.mkdir(parents=True, exist_ok=True)
        shutil.copy2(reports_receipt, dest / "build-reports.json")
        copied.append("build-reports.json")
    return dest if copied else None


def duplicate_tag_conflicting_parts(inspect_path):
    """Detect placed functions sharing a normalized full device tag with conflicting part numbers."""
    payload = native_result(inspect_path)
    pages = payload.get("pages")
    if not isinstance(pages, list):
        return {"passed": True, "conflicts": []}
    by_tag = {}
    seen_ids = set()
    for page in pages:
        if not isinstance(page, dict):
            continue
        page_name = page.get("page")
        devices = page.get("devices")
        if not isinstance(devices, list):
            continue
        for device in devices:
            if not isinstance(device, dict):
                continue
            if device.get("placed") is False or device.get("template") is True:
                continue
            symbol = str(device.get("symbol") or "").strip().upper()
            if symbol == "PAN":
                continue
            raw_name = str(device.get("name") or "").strip()
            part = str(device.get("articlePartNr") or "").strip()
            if not raw_name or not part:
                continue
            tag = " ".join(raw_name.split()).upper()
            category = str(device.get("category") or "").strip().upper()
            if category == "TERMINAL" and ":" not in tag:
                continue
            object_id = str(device.get("objectId") or "").strip()
            if object_id:
                if object_id in seen_ids:
                    continue
                seen_ids.add(object_id)
            by_tag.setdefault(tag, []).append({
                "page": device.get("page") or page_name,
                "name": raw_name,
                "objectId": object_id or None,
                "symbol": device.get("symbol"),
                "articlePartNr": part,
                "_partKey": part.upper(),
            })
    conflicts = []
    for tag, entries in sorted(by_tag.items()):
        distinct_parts = sorted({entry["_partKey"] for entry in entries})
        if len(distinct_parts) > 1:
            conflicts.append({
                "code": "duplicateTagConflictingPart",
                "severity": "error",
                "deviceTag": tag,
                "partNumbers": sorted({entry["articlePartNr"] for entry in entries}),
                "placements": [{k: v for k, v in entry.items() if k != "_partKey"} for entry in entries],
                "action": "Assign distinct device tags to distinct physical parts or unify the article assignment on one device.",
            })
    return {"passed": not conflicts, "conflicts": conflicts}


def reconcile_json_bom(inspect_path, source_path, source_label):
    """Reconcile native inspect.json article quantities against a JSON BOM or project-spec plan."""
    document = json.loads(source_path.read_text(encoding="utf-8-sig"))
    rows = None
    if isinstance(document, list):
        rows = document
    elif isinstance(document, dict):
        for key in ("bom", "items", "articles", "devices"):
            candidate = document.get(key)
            if isinstance(candidate, list):
                rows = candidate
                break
    if rows is None:
        if source_label == "bom-json":
            raise GateFailure("JSON BOM source must be a list or an object with a bom/items/articles/devices array")
        rows = []

    expected = Counter()
    unresolved = []
    for index, row in enumerate(rows, 1):
        if not isinstance(row, dict):
            unresolved.append({"row": index, "reason": "invalid_bom_entry"})
            continue
        part = ""
        for field in ("partNumber", "partNr", "eplanPartNumber", "orderNumber", "model", "requestedModel"):
            value = row.get(field)
            if isinstance(value, str) and value.strip():
                part = value.strip().upper()
                break
        if not part:
            if source_label == "bom-json":
                unresolved.append({"row": index, "reason": "missing_part_number"})
            continue
        qty_raw = next((row[k] for k in ("quantity", "qty", "count") if k in row and row[k] is not None), 1)
        if type(qty_raw) not in (int, float) or qty_raw <= 0 or (type(qty_raw) is float and not math.isfinite(qty_raw)):
            unresolved.append({"row": index, "partNumber": part, "reason": "invalid_quantity", "value": qty_raw})
            continue
        expected[part] += qty_raw

    payload = native_result(inspect_path)
    articles = payload.get("articles") if isinstance(payload.get("articles"), list) else []
    part_to_orders = {}
    for article in articles:
        if not isinstance(article, dict):
            continue
        part_nr = str(article.get("partNr") or "").strip().upper()
        order_nr = str(article.get("orderNumber") or "").strip().upper()
        if part_nr and order_nr:
            part_to_orders.setdefault(part_nr, set()).add(order_nr)

    actual = Counter()
    seen_ids = set()
    pages = payload.get("pages") if isinstance(payload.get("pages"), list) else []
    for page in pages:
        if not isinstance(page, dict) or not isinstance(page.get("devices"), list):
            continue
        for device in page["devices"]:
            if not isinstance(device, dict):
                continue
            if device.get("main") is False or device.get("placed") is False or device.get("template") is True:
                continue
            if str(device.get("symbol") or "").strip().upper() == "PANP":
                continue
            object_id = str(device.get("objectId") or "").strip()
            if object_id:
                if object_id in seen_ids:
                    continue
                seen_ids.add(object_id)
            details = device.get("articleReferenceDetails")
            if isinstance(details, list) and details:
                refs = details
            else:
                raw_refs = device.get("articleReferences") or [device.get("articlePartNr")]
                refs = [{"partNr": ref, "quantity": 1} for ref in raw_refs if isinstance(ref, str) and ref.strip()]
            for ref in refs:
                if not isinstance(ref, dict):
                    continue
                part_nr = str(ref.get("partNr") or "").strip().upper()
                if not part_nr:
                    continue
                qty = ref.get("quantity", 1)
                if type(qty) not in (int, float) or qty <= 0 or (type(qty) is float and not math.isfinite(qty)):
                    continue
                key = part_nr
                if key not in expected:
                    mapped = [order for order in part_to_orders.get(part_nr, ()) if order in expected]
                    if len(mapped) == 1:
                        key = mapped[0]
                    elif "." in part_nr and part_nr.partition(".")[2] in expected:
                        key = part_nr.partition(".")[2]
                actual[key] += qty

    if source_label == "plan" and not expected and not unresolved:
        return {
            "schemaVersion": 1, "source": source_label, "mode": "plan-fallback-no-bom-rows",
            "passed": True,
            "bom": {"matched": [], "missingInProject": [], "extraInProject": [],
                    "quantityMismatch": [], "unresolvedProcurement": []},
            "counts": {"matched": 0, "missingInProject": 0, "extraInProject": 0,
                       "quantityMismatch": 0, "unresolvedProcurement": 0},
        }

    bom = {key: [] for key in ("matched", "missingInProject", "extraInProject", "quantityMismatch")}
    for key in sorted(expected.keys() | actual.keys()):
        needed, found = expected[key], actual[key]
        if not found:
            bucket = "missingInProject"
        elif not needed:
            bucket = "extraInProject"
        else:
            bucket = "matched" if needed == found else "quantityMismatch"
        bom[bucket].append({"partNumber": key, "expectedQuantity": needed, "projectQuantity": found})
    bom["unresolvedProcurement"] = unresolved
    passed = not (bom["missingInProject"] or bom["extraInProject"] or bom["quantityMismatch"] or unresolved)
    return {
        "schemaVersion": 1, "source": source_label, "passed": passed, "bom": bom,
        "counts": {key: len(value) for key, value in bom.items()},
    }


def valid_report_quantities(quality):
    """Independently validate the evaluated native cells, even if the receipt claims success."""
    if not isinstance(quality, dict) or quality.get("passed") is not True or quality.get("issues") != []:
        return False
    rows = quality.get("quantities")
    if not isinstance(rows, list) or not rows:
        return False
    identities = set()
    for row in rows:
        if not isinstance(row, dict):
            return False
        for field in ("page", "objectId"):
            if not isinstance(row.get(field), str) or not row[field].strip():
                return False
        identity = (row["page"], row["objectId"])
        number = row.get("quantity")
        if (identity in identities or type(number) not in (int, float) or number <= 0
                or (type(number) is float and not math.isfinite(number))):
            return False
        identities.add(identity)
    return True


def native_check_error_gate(path):
    """Validate the original EPLAN check receipt before either release can pass."""
    try:
        document = read_object(path)
        result = document.get("result", document)
        counts = result.get("countsBySeverity") if isinstance(result, dict) else None
        if (not isinstance(counts, dict) or type(counts.get("Error")) is not int
                or any(type(count) is not int or count < 0 for count in counts.values())):
            raise ValueError("countsBySeverity must contain an explicit nonnegative integer Error count")
        error_count = counts["Error"]
        report = {"passed": error_count == 0, "countsBySeverity": counts, "repairHints": []}
        if isinstance(result.get("messages"), list):
            report["messages"] = result["messages"]
        if error_count:
            report["repairHints"].append({
                "code": "nativeProjectCheckErrors", "severity": "error", "count": error_count,
                "action": "Resolve every EPLAN project check Error, rerun the approved check scheme and export its receipt.",
            })
        return report
    except (OSError, ValueError) as exc:
        return {"passed": False, "repairHints": [{
            "code": "invalidEplanCheckEvidence", "severity": "error", "detail": str(exc),
            "action": "Export the EPLAN project check result as JSON with countsBySeverity.Error.",
        }]}


def gate(args):
    project = args.project.resolve(strict=True)
    launcher = args.launcher.resolve(strict=True)
    plan = args.plan.resolve(strict=True)
    workbook = args.workbook.resolve(strict=True) if args.workbook else None
    bom_json_arg = getattr(args, "bom_json", None)
    bom_json = bom_json_arg.resolve(strict=True) if bom_json_arg else None
    allow_no_workbook = bool(getattr(args, "allow_no_workbook", False))
    full = args.delivery_mode == "full-release"
    target = args.output_dir.absolute()
    if target.exists() and (not target.is_dir() or any(target.iterdir())):
        raise ValueError("Release Gate requires a new or empty output directory")
    if target.resolve().is_relative_to(project.with_suffix(".edb")):
        raise ValueError("Place release output outside the source project database")
    target.mkdir(parents=True, exist_ok=True)
    report = {"passed": False, "deliveryMode": args.delivery_mode, "steps": []}
    check_path = getattr(args, "eplan_check", None)
    source_manifest = getattr(args, "source_manifest", None)
    check_receipt = native_check_error_gate(check_path) if check_path is not None else None

    def evidence(step, receipt, *, mode=None):
        row = {"step": step, "exitCode": 0 if receipt["passed"] else 2, "evidence": receipt}
        if mode:
            row["deliveryMode"] = mode
        report["steps"].append(row)

    def record(*command, step, expected=None, collect_domain_failure=False):
        completed = subprocess.run([str(part) for part in command], check=False, capture_output=True,
                                   encoding="utf-8", errors="replace")
        row = {"step": step, "exitCode": completed.returncode}
        report["steps"].append(row)
        if completed.returncode or expected is not None and not expected.is_file():
            if completed.stderr.strip():
                row["error"] = completed.stderr.strip()[-4000:]
            if expected is not None and expected.is_file():
                receipt = read_object(expected)
                row["evidence"] = receipt.get("result", receipt)
            if not (collect_domain_failure and completed.returncode == 2 and expected.is_file()):
                raise GateFailure(f"{step} failed with exit code {completed.returncode}")
        return row

    def python(script):
        return [sys.executable, "-B", SKILL_ROOT / "scripts" / script]

    def native(*command):
        return [launcher, *command]

    def verify(working, to, mode):
        flags = [launcher, "verify-all", working, to, "--delivery-mode", mode, "--plan", plan,
                 "--tasks", "inspect,audit,export-pdf"]
        if args.expected_frame:
            flags += ["--expected-frame", args.expected_frame]
        if args.scheme:
            flags += ["--scheme", args.scheme]
        native_step = record(*flags, step=f"verify-{mode}", expected=to / "verify-all.json",
                             collect_domain_failure=True)
        audit = native_result(to / "audit.json")
        deliverables = audit["deliverables"]
        failures = []
        if native_step["exitCode"] or audit.get("passed") is not True:
            failures.append("Native audit failed")
        missing = [gate_name for gate_name in NATIVE_SUBSTANCE_GATES
                   if not isinstance(deliverables.get(gate_name), list)]
        if missing and check_receipt is not None:
            failures.append("Native audit lacks R05 gate evidence. Rebuild the API kit from source.")
        findings = {gate_name: deliverables[gate_name] for gate_name in NATIVE_SUBSTANCE_GATES
                    if deliverables.get(gate_name)}
        if findings:
            native_step["evidence"] = {"audit": audit, **findings}
            failures.append("Native substance gates failed")
        if mode == "full-release":
            quality = native_result(to / "inspect.json").get("reportQuality")
            if not valid_report_quantities(quality):
                native_step["exitCode"] = 2
                native_step.setdefault("evidence", {})["reportQuality"] = quality
                failures.append("Report quality failed: verify native page titles, report order and positive BOM row quantities")
        inspect_json = to / "inspect.json"
        if inspect_json.is_file():
            tag_conflicts = duplicate_tag_conflicting_parts(inspect_json)
            if not tag_conflicts["passed"]:
                evidence("duplicate-tag-conflicting-part", tag_conflicts, mode=mode)
                write_json(to / "duplicate-tag-conflicts.json", tag_conflicts)
                native_step["exitCode"] = 2
                native_step.setdefault("evidence", {})["duplicateTagConflictingPart"] = tag_conflicts["conflicts"]
                failures.append("Duplicate device tag with conflicting part numbers detected")
        if source_manifest is not None:
            coverage = check_source_coverage(source_manifest, to / "inspect.json")
            evidence("source-coverage", coverage, mode=mode)
            write_json(to / "source-coverage.json", coverage)
            if not coverage["passed"]:
                failures.append("Source coverage failed")
        if check_receipt is not None:
            evidence("native-project-check", check_receipt, mode=mode)
            write_json(to / "eplan-check.json", check_receipt)
            if not check_receipt["passed"]:
                failures.append("EPLAN project check failed")
        if failures:
            native_step["exitCode"] = 2 if findings or (missing and check_receipt is not None) else native_step["exitCode"]
            raise GateFailure(" | ".join(failures))
        if deliverables.get("planChecked") is not True:
            raise GateFailure("Native audit did not check the supplied page plan")
        panel_pages = deliverables.get("panelPdfPageIndexes", [])
        if panel_pages:
            record(*native("verify-panel-form", working, to / "verify-panel-form.json"), step="verify-panel-form",
                   expected=to / "verify-panel-form.json")
        else:
            if deliverables.get("cabinetsWithoutPanelLayout"):
                raise GateFailure("No validated panel pages for a cabinet with installed devices")
            write_json(to / "verify-panel-form.json", {"passed": True, "applicable": False})
        design_pages = numbers(deliverables["designPdfPageIndexes"], "design")
        jump_pages = numbers(deliverables["schematicPdfPageIndexes"], "schematics")
        if not design_pages or not jump_pages:
            raise GateFailure("Release requires design pages and an eligible cross-page schematic")
        pdf = to / "project.pdf"
        visual = to / "visual.json"
        flags = [*python("qa_pdf_visual.py"), pdf, "--schematic-pages", design_pages,
                 "--native-audit", to / "audit.json", "--jump-pages", jump_pages, "--output", visual,
                 "--render-dir", to / "png-review", "--redline-dir", to / "redlines"]
        if panel_pages:
            flags += ["--panel-pages", numbers(panel_pages, "panel")]
        references = sorted(set(deliverables["designPdfPageIndexes"]) -
                            set(deliverables["schematicPdfPageIndexes"]) - set(panel_pages))
        if references:
            flags += ["--reference-pages", numbers(references, "reference")]
        if args.overrides:
            flags += ["--overrides", args.overrides.resolve(strict=True)]
        record(*flags, step="pdf-visual", expected=visual)
        if workbook:
            bom = to / "bom-diff.json"
            record(*python("diff_bom_procurement.py"), "--inspect", to / "inspect.json", "--workbook",
                   workbook, "--fail-on-diff", "--output", bom, step="bom-reconciliation", expected=bom)
        elif bom_json is not None or (mode == "full-release" and allow_no_workbook):
            bom = to / "bom-diff.json"
            source_path = bom_json if bom_json is not None else plan
            source_label = "bom-json" if bom_json is not None else "plan"
            bom_receipt = reconcile_json_bom(to / "inspect.json", source_path, source_label)
            write_json(bom, bom_receipt)
            evidence("bom-reconciliation", bom_receipt, mode=mode)
            if not bom_receipt["passed"]:
                raise GateFailure("JSON BOM reconciliation failed")

    try:
        if full and workbook is None and bom_json is None and not allow_no_workbook:
            raise GateFailure("Full release requires the R01 workbook for BOM reconciliation")
        specification = json.loads(plan.read_text(encoding="utf-8-sig"))
        if not isinstance(specification, dict) or specification.get("schemaVersion") != 1 or specification.get("unresolvedItems"):
            raise GateFailure("Use a resolved version-1 project specification for release")
        if not project.with_suffix(".edb").is_dir():
            raise GateFailure("Source project has no companion EDB")
        with tempfile.TemporaryDirectory(prefix="eplan-release-", dir=target.parent) as scratch_dir:
            scratch = Path(scratch_dir)
            try:
                working = scratch / "working"
                project_options = specification.get("project")
                title = project_options.get("titleBlock") if isinstance(project_options, dict) else None
                identity = []
                for key in ("author", "editor"):
                    if isinstance(title, dict) and isinstance(title.get(key), str) and title[key].strip():
                        identity.extend(["--" + key, title[key]])
                record(*native("create-seed", project, working, *identity), step="working-copy",
                       expected=working / "seed-report.json")
                projects = list(working.glob("*.elk"))
                if len(projects) != 1:
                    raise GateFailure("Expected one isolated native project")
                work = projects[0]
                verify(work, scratch / "review", "design-review")
                final = scratch / "review"
                if full:
                    builds = scratch / "reports"
                    flags = [*native("build-reports", work, builds), "--plan", plan, "--export-pdf", "--backup-zw1", "--base-zw9",
                             "--verify-restore", "--verify-base"]
                    if args.forms:
                        flags += ["--forms", args.forms]
                    if args.scheme:
                        flags += ["--scheme", args.scheme]
                    record(*flags, step="build-and-restore-reports", expected=builds / "build-reports.json")
                    final = scratch / "full"
                    verify(work, final, "full-release")
                    for name in ("project.zw1", "project.zw9", "build-reports.json"):
                        shutil.copyfile(builds / name, final / name)
                # Publish the checked pair and receipts, without copying the temporary seed authorization.
                native_dir = final / "native"
                native_dir.mkdir()
                shutil.copyfile(work, native_dir / work.name)
                idle = copy_closed_database(work.with_suffix(".edb"), native_dir / work.with_suffix(".edb").name)
                report["steps"].append({"step": "copy-closed-native-database", "exitCode": 0,
                                        "idleMarkersExcluded": len(idle)})
                bundle = scratch / "release.zip"
                packaged = package(final, bundle, release_name=args.release_name or project.stem)
                report["steps"].append({"step": "package-release", "exitCode": 0, "sha256": packaged["sha256"]})
                inspection = inspect(argparse.Namespace(release_dir=final, manifest=None, archive=bundle,
                                                        eplan_bin=None, delivery_mode=args.delivery_mode))
                report["steps"].append({"step": "inspect-release", "exitCode": 0 if inspection["staticReleasePassed"] else 2})
                if not inspection["staticReleasePassed"]:
                    raise GateFailure("Static release verification failed: " + ", ".join(inspection["errors"]))
                final.rename(target / "deliverables")
                try:
                    bundle.rename(target / "release.zip")
                except OSError:
                    (target / "deliverables").rename(final)
                    raise
                report["passed"] = True
            except Exception:
                diag_dir = preserve_failed_diagnostics(scratch, target)
                if diag_dir is not None:
                    report["failedDiagnosticsDir"] = str(diag_dir)
                raise
    except (GateFailure, OSError, ValueError, KeyError, TypeError, zipfile.BadZipFile) as exc:
        report["error"] = str(exc)
    report["exitCode"] = 0 if report["passed"] else 2
    write_json(target / "release-gate.json", report)
    return report


def main(argv=None):
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", type=Path, required=True)
    parser.add_argument("--plan", type=Path, required=True, help="Compiled and reviewed project specification")
    parser.add_argument("--launcher", type=Path, required=True)
    parser.add_argument("--output-dir", type=Path, required=True)
    parser.add_argument("--delivery-mode", choices=("design-review", "full-release"), required=True)
    parser.add_argument("--workbook", type=Path)
    parser.add_argument("--bom-json", type=Path,
                        help="Non-R01 JSON BOM source for procurement reconciliation when no R01 workbook exists")
    parser.add_argument("--allow-no-workbook", action="store_true",
                        help="Allow full-release BOM reconciliation from --bom-json or --plan when no R01 workbook exists")
    parser.add_argument("--source-manifest", type=Path, help="Approved source inventory for a redraw or migration")
    parser.add_argument("--eplan-check", type=Path, required=True,
                        help="EPLAN project check JSON with an explicit countsBySeverity.Error count")
    parser.add_argument("--overrides", type=Path)
    parser.add_argument("--expected-frame")
    parser.add_argument("--scheme")
    parser.add_argument("--forms")
    parser.add_argument("--release-name")
    args = parser.parse_args(argv)
    try:
        report = gate(args)
    except (OSError, ValueError) as exc:
        report = {"passed": False, "steps": [], "error": str(exc)}
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 0 if report["passed"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
