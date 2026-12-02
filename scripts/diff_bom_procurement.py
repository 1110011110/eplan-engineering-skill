"""Reconcile a native EPLAN inspection report with the formal R01 procurement rows."""

from __future__ import annotations

import argparse
from collections import Counter, defaultdict
from decimal import Decimal
import json
from pathlib import Path
import re
import sys
from xml.etree.ElementTree import ParseError
from zipfile import BadZipFile

if __package__:
    from ._common import configure_stdio
    from .inspect_intake import UNCONFIRMED_MODEL, cell_text, sha256
    from .partscheck_match import BRAND_CODES, SHEETS, read_workbook, validate_model, write_report
    from .query_catalog import DEFAULT_CATALOG, brand_key, load_catalog
else:
    from _common import configure_stdio
    from inspect_intake import UNCONFIRMED_MODEL, cell_text, sha256
    from partscheck_match import BRAND_CODES, SHEETS, read_workbook, validate_model, write_report
    from query_catalog import DEFAULT_CATALOG, brand_key, load_catalog


LENGTH = re.compile(r"(\d+(?:[.,]\d+)?|[.,]\d+)\s*(mm|cm|m|km)?", re.IGNORECASE)
LENGTH_METERS = {"mm": Decimal(".001"), "cm": Decimal(".01"), "m": Decimal(1), "km": Decimal(1000)}
STRUCTURED_TAG = re.compile(r"^(?:=[^+]+)?\+[^-]+-(.+)$")


def part_key(value):
    return cell_text(value).upper()


def cable_type_key(value):
    compact = re.sub(r"\s+", "", part_key(value))
    return re.sub(r"(?<=\d)[×*](?=\d)", "X", compact)


def meters(value):
    match = LENGTH.fullmatch(cell_text(value))
    if not match:
        return None
    amount, unit = match.groups()
    return Decimal(amount.replace(",", ".")) * LENGTH_METERS[(unit or "m").lower()]


def count(value):
    text = cell_text(value)
    if not re.fullmatch(r"\d{1,9}(?:[.,]0+)?", text):
        return None
    number = int(re.split("[.,]", text, maxsplit=1)[0])
    return number if number > 0 else None


def workbook_rows(workbook):
    if workbook.suffix.lower() != ".xlsx":
        raise ValueError("Supply an R01 .xlsx workbook.")
    before = sha256(workbook)
    rows, _, warnings = read_workbook(workbook, tuple(SHEETS), include_cable_specs=True)
    if sha256(workbook) != before:
        raise ValueError("The workbook changed while reading the procurement rows.")
    return rows, warnings, before


def inspect_rows(path):
    before = sha256(path)
    wrapped = json.loads(path.read_text(encoding="utf-8-sig"))
    if sha256(path) != before:
        raise ValueError("The native inspection report changed while being read.")
    if (not isinstance(wrapped, dict) or wrapped.get("command", "inspect") != "inspect" or
            wrapped.get("schemaVersion", 1) != 1):
        raise ValueError("Supply the JSON produced by the EPLAN inspect command.")
    payload = wrapped.get("result", wrapped)
    if not isinstance(payload, dict) or not isinstance(payload.get("pages"), list):
        raise ValueError("The native inspection report must contain a pages array.")
    devices, seen = [], set()
    for page in payload["pages"]:
        if not isinstance(page, dict) or not isinstance(page.get("devices"), list):
            raise ValueError("Each inspected page must contain a devices array.")
        for device in page["devices"]:
            if not isinstance(device, dict) or type(device.get("main")) is not bool:
                raise ValueError("Each inspected device must identify whether it is a main function.")
            if not device["main"] or part_key(device.get("symbol")) == "PANP":
                continue
            object_id = cell_text(device.get("objectId"))
            if object_id and object_id in seen:
                continue
            if object_id:
                seen.add(object_id)
            devices.append({"page": page.get("page"), **device})
    articles = payload.get("articles", [])
    if not isinstance(articles, list) or any(not isinstance(row, dict) for row in articles):
        raise ValueError("The inspected articles must be an array of article objects.")
    return devices, articles, before


def source(item):
    return {key: item[key] for key in ("sheet", "row", "objectId", "requestedModel", "resolvedFrom")
            if key in item}


def placement(device):
    return {key: device.get(key) for key in ("page", "name", "objectId")}


def is_cable(device):
    return part_key(device.get("symbol")) == "CABDL" or part_key(device.get("category")) == "CABLE"


def article_references(device):
    details = device.get("articleReferenceDetails")
    if not details:
        references = device.get("articleReferences") or [device.get("articlePartNr")]
        if not isinstance(references, list):
            raise ValueError("The inspected article references must be an array.")
        return [{"partNr": part, "quantity": 1} for part in references if cell_text(part)]
    if not isinstance(details, list) or any(not isinstance(row, dict) for row in details):
        raise ValueError("The inspected article reference details must be an array of objects.")
    return details


def order_mapping(catalog, articles):
    mappings = defaultdict(set)
    for row in catalog.values():
        part = part_key(row.get("eplanPartNumber"))
        if row.get("exact") is True and part:
            mappings[part, part_key(row.get("variant"))].add(part_key(row["orderNumber"]))
    for row in articles:
        part, order = part_key(row.get("partNr")), part_key(row.get("orderNumber"))
        if part and order:
            mappings[part, part_key(row.get("variant"))].add(order)
    return mappings


def compare_bom(rows, devices, articles, catalog):
    expected, actual = Counter(), Counter()
    expected_source, actual_source = defaultdict(list), defaultdict(list)
    manufacturers = defaultdict(set)
    unresolved_procurement, unresolved_project = [], []
    for item in rows:
        if item["sheet"] == "电缆网络":
            continue
        problem = validate_model(item)
        # The portal search heuristic requires a digit. A confirmed R01 model
        # can be a literal all-letter order number in a local article catalog.
        if problem and not (problem == "model_requires_review" and
                            item["modelStatus"] in {"已确定", "引用母版"}):
            unresolved_procurement.append({**source(item), "reason": problem})
            continue
        number = part_key(item["requestedModel"])
        expected[number] += 1
        expected_source[number].append(source(item))
        manufacturers[number].add(brand_key(item["manufacturer"]))

    mappings = order_mapping(catalog, articles)
    for device in devices:
        if is_cable(device):
            continue
        for reference in article_references(device):
            part = part_key(reference.get("partNr"))
            variant = part_key(reference.get("variant"))
            amount = count(reference.get("quantity"))
            origin = {**placement(device), "partNumber": cell_text(reference.get("partNr")), "variant": variant}
            if not part or amount is None:
                unresolved_project.append({**origin, "reason": "invalid_native_article_reference"})
                continue
            mapped = mappings[part, variant] | mappings[part, ""]
            if len(mapped) > 1:
                unresolved_project.append({**origin, "reason": "ambiguous_order_number", "candidates": sorted(mapped)})
                continue
            order = next(iter(mapped), part)
            if order == part and part not in expected:
                # A vendor-qualified native part can match a documented identical
                # order number when the prefix agrees with the R01 manufacturer.
                supplier, dot, suffix = part.partition(".")
                brand = BRAND_CODES.get(supplier)
                if dot and brand and brand in manufacturers.get(suffix, ()):
                    order = suffix
            actual[order] += amount
            actual_source[order].append({**origin, "quantity": amount})

    report = {key: [] for key in ("matched", "missingInProject", "extraInProject", "quantityMismatch")}
    for number in sorted(expected.keys() | actual.keys()):
        needed, found = expected[number], actual[number]
        if not found:
            kind = "missingInProject"
        elif not needed:
            kind = "extraInProject"
        else:
            kind = "matched" if needed == found else "quantityMismatch"
        report[kind].append({"orderNumber": number, "expectedQuantity": needed, "projectQuantity": found,
                             "procurementRows": expected_source[number], "projectReferences": actual_source[number]})
    return {**report, "unresolvedProcurement": unresolved_procurement, "unresolvedProject": unresolved_project}


def cable_tags(device):
    for value in (device.get("name"), device.get("visibleName")):
        tag = part_key(value)
        if tag:
            yield tag
        qualified = STRUCTURED_TAG.fullmatch(tag)
        if qualified:
            yield qualified[1]


def format_decimal(value):
    return format(value.normalize(), "f") if value is not None else None


def cable_record(device):
    return {**placement(device), "cableType": cell_text(device.get("cableType")),
            "lengthMeters": format_decimal(meters(device.get("cableLength"))),
            "wireCount": count(device.get("cableWireCount"))}


def compare_cables(rows, devices):
    report = {key: [] for key in (
        "matched", "missingInProject", "extraInProject", "missingCableType", "specificationMismatch",
        "ambiguousMatches", "duplicateMainCables", "unresolvedProcurement",
    )}
    cables = [device for device in devices if is_cable(device)]
    full_names, aliases = defaultdict(list), defaultdict(list)
    for index, cable in enumerate(cables):
        full_names[part_key(cable.get("name"))].append(index)
        for tag in dict.fromkeys(cable_tags(cable)):
            aliases[tag].append(index)
        if not cell_text(cable.get("cableType")):
            report["missingCableType"].append(cable_record(cable))
    for name, indexes in full_names.items():
        if len(indexes) > 1:
            report["duplicateMainCables"].append({"name": name, "placements": [placement(cables[i]) for i in indexes]})

    used = set()
    for item in rows:
        if item["sheet"] != "电缆网络":
            continue
        src = source(item)
        if item["inputIssue"]:
            report["unresolvedProcurement"].append({**src, "reason": item["inputIssue"]})
            continue
        tag = part_key(item["objectId"])
        expected_length = meters(item["length"])
        expected_cores = count(item["wireCount"])
        expected_type = item["requestedModel"]
        complete = (bool(expected_type) and not UNCONFIRMED_MODEL.match(expected_type) and (not item["length"] or
                    (expected_length is not None and expected_length > 0)) and
                    (not item["wireCount"] or expected_cores is not None))
        if not complete:
            report["unresolvedProcurement"].append({**src, "reason": "invalid_or_missing_cable_specification"})
        indexes = full_names.get(tag) or aliases.get(tag, [])
        if not indexes:
            report["missingInProject"].append(src)
            continue
        if len(indexes) != 1 or indexes[0] in used:
            report["ambiguousMatches"].append({**src, "candidates": [placement(cables[i]) for i in indexes]})
            used.update(indexes)
            continue
        index, = indexes
        used.add(index)
        cable = cables[index]
        fields = []
        native_type = cell_text(cable.get("cableType"))
        if expected_type and native_type and cable_type_key(expected_type) != cable_type_key(native_type):
            fields.append("cableType")
        if expected_length is not None and expected_length > 0 and meters(cable.get("cableLength")) != expected_length:
            fields.append("lengthMeters")
        if expected_cores is not None and count(cable.get("cableWireCount")) != expected_cores:
            fields.append("wireCount")
        entry = {**src, "project": cable_record(cable),
                 "expected": {"cableType": expected_type, "lengthMeters": format_decimal(expected_length),
                              "wireCount": expected_cores}}
        if fields:
            report["specificationMismatch"].append({**entry, "fields": fields})
        elif native_type and complete:
            report["matched"].append(entry)
    report["extraInProject"] = [cable_record(cable) for index, cable in enumerate(cables) if index not in used]
    return report


def reconcile(inspect_path, workbook, catalog_path=DEFAULT_CATALOG):
    rows, warnings, intake_hash = workbook_rows(workbook)
    devices, articles, inspect_hash = inspect_rows(inspect_path)
    bom = compare_bom(rows, devices, articles, load_catalog(catalog_path))
    cables = compare_cables(rows, devices)
    missing_sheets = [item["sheet"] for item in warnings if item["reason"] == "sheet_missing"]
    passed = not missing_sheets and not any(result for section in (bom, cables)
                                           for key, result in section.items() if key != "matched")
    return {
        "schemaVersion": 1, "passed": passed, "workbookSha256": intake_hash,
        "inspectSha256": inspect_hash, "missingProcurementSheets": missing_sheets,
        "inputWarnings": warnings, "bom": bom, "cables": cables,
        "counts": {"bom": {key: len(rows) for key, rows in bom.items()},
                   "cables": {key: len(rows) for key, rows in cables.items()}},
    }


def main(argv=None):
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--inspect", type=Path, required=True)
    parser.add_argument("--workbook", type=Path, required=True)
    parser.add_argument("--catalog", type=Path, default=DEFAULT_CATALOG)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--fail-on-diff", action="store_true", help="return 2 if reconciliation finds differences")
    args = parser.parse_args(argv)
    try:
        if args.output and any(args.output.resolve() == path.resolve() or (
                args.output.exists() and path.exists() and args.output.samefile(path))
                for path in (args.inspect, args.workbook, args.catalog)):
            raise ValueError("The output must differ from all input files.")
        report = reconcile(args.inspect, args.workbook, args.catalog)
        payload = json.dumps(report, ensure_ascii=False, indent=2) + "\n"
        if args.output:
            write_report(args.output, payload)
        else:
            sys.stdout.write(payload)
    except (OSError, ValueError, RuntimeError, ParseError, BadZipFile) as exc:
        print(f"Procurement reconciliation failed: {exc}", file=sys.stderr)
        return 1
    return 2 if args.fail_on_diff and not report["passed"] else 0


if __name__ == "__main__":
    raise SystemExit(main())
