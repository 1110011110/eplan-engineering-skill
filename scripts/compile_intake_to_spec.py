"""Compile formal R01 records into a reviewable EPLAN project specification."""

from __future__ import annotations

import argparse
from collections import defaultdict
from dataclasses import dataclass
import json
import math
from pathlib import Path
import re
import sys
from zipfile import BadZipFile

if __package__:
    from ._common import SKILL_ROOT, configure_stdio
    from . import inspect_intake as intake
    from .partscheck_match import write_report
    from .query_catalog import DEFAULT_CATALOG, LOCAL_CATALOG, find_part, load_catalog, merge_record
else:
    from _common import SKILL_ROOT, configure_stdio
    import inspect_intake as intake
    from partscheck_match import write_report
    from query_catalog import DEFAULT_CATALOG, LOCAL_CATALOG, find_part, load_catalog, merge_record


DEFAULT_RULES = SKILL_ROOT / "rules/default-drawing-rules.json"
STANDARD_OVERRIDES = "project-standard-overrides.json"
IDENTITY = re.compile(r"[A-Za-z0-9_][-A-Za-z0-9_.]*")
PAGE_NAME = re.compile(r"=[A-Za-z0-9_][-A-Za-z0-9_.]*\+[A-Za-z0-9_][-A-Za-z0-9_.]*/[1-9]\d*(?:\.\d+)?")
POINT_TYPES = {"DI": "DI", "DO": "DO", "AI": "AI", "AO": "AO", "F-DI": "DI", "F-DO": "DO"}
NETWORK_PURPOSES = {"PROFINET", "ETHERNET", "MODBUS TCP", "ETHERNET/IP", "工业以太网", "网络通信"}
PAGE_KINDS = ("powerPages", "networkPages", "servoPages", "plcModulePages", "panelPages")


@dataclass
class Record:
    sheet: str
    number: int
    fields: dict

    def at(self, index):
        field = intake.BUSINESS_HEADERS[self.sheet][index]
        return self.fields.get(field, "")


def read_records(path):
    book = intake.require_openpyxl().load_workbook(path, read_only=True, data_only=False, keep_links=False)
    tables = {}
    try:
        for sheet, expected in intake.BUSINESS_HEADERS.items():
            records = {}
            tables[sheet] = records
            if sheet not in book.sheetnames:
                continue
            data = book[sheet].iter_rows(min_row=intake.HEADER_ROW)
            headers = [intake.cell_text(cell.value) for cell in next(data, ())]
            for number, row in enumerate(data, intake.FIRST_ROW):
                fields = {name: intake.cell_text(cell.value) for name, cell in zip(headers, row)
                          if name in expected and not name.endswith("（自动）") and cell.data_type != "f"}
                if fields.get(intake.STATUS_HEADER) != "正式":
                    continue
                ident = fields.get(expected[1], "")
                if not ident or ident in records or ident.startswith("="):
                    continue
                records[ident] = Record(sheet, number, fields)
    finally:
        book.close()
    return tables


def split_ids(value):
    return [word.strip() for word in re.split(r"[,，;；]", value) if word.strip()]


def number(value):
    try:
        parsed = float(value)
        return parsed if math.isfinite(parsed) and parsed > 0 else None
    except (ValueError, TypeError):
        return None


def read_object(path):
    result = json.loads(path.read_text(encoding="utf-8-sig"))
    if not isinstance(result, dict):
        raise ValueError(f"Expected a JSON object in {path}")
    return result


def compile_spec(path, rules, catalog, *, project_overrides=None):
    checked = intake.inspect(path)
    if not checked["workbookUnchanged"]:
        raise ValueError("The workbook changed during inspection.")
    tables = read_records(path)
    if intake.sha256(path) != checked["workbookSha256"]:
        raise ValueError("The workbook changed while compiling the specification.")
    issues = [*checked["issues"]]
    for missing in checked["missingBusinessSheets"]:
        issues.append({"sheet": missing, "reason": "missing_business_sheet"})
    if not any(tables.values()):
        issues.append({"reason": "no_formal_records"})
    overrides = (project_overrides or {}).get("generation", {})
    if not isinstance(overrides, dict):
        raise ValueError("generation must be an object")
    page_overrides = overrides.get("pages", {})
    if not isinstance(page_overrides, dict):
        raise ValueError("generation.pages must be an object keyed by the stable page ID")
    locations, equipment = tables["箱柜"], tables["设备工位"]
    aliases = {row["key"]: row["model"] for row in checked["aliases"]}

    def issue(record, field, reason, item=None):
        result = {"reason": reason, "field": field}
        if record is not None:
            result.update(sheet=record.sheet, row=record.number)
        if item:
            result["item"] = item
        issues.append(result)

    def function(ident):
        obj = equipment.get(ident)
        value = ((obj.at(5) or ident) if obj else ident).lstrip("=")
        return value if IDENTITY.fullmatch(value) else ""

    devices = {}
    for ident, row in tables["器件"].items():
        model = aliases.get(row.at(9), row.at(9)) if row.at(8) == "引用母版" else (
            row.at(9) if row.at(8) == "已确定" else "")
        match = find_part(catalog, model, row.at(10)) if model else None
        if row.at(3) not in locations:
            issue(row, "cabinet", "unknown_cabinet", ident)
        if row.at(2) not in equipment:
            issue(row, "function", "unknown_function", ident)
        if row.at(4) == "设备现场" and not row.at(5):
            issue(row, "actualLocation", "field_location_required", ident)
        devices[ident] = {"id": ident, "tag": row.at(13) or None, "cabinet": row.at(3),
                          "function": function(row.at(2)), "name": row.at(7), "category": row.at(6),
                          "mountingFace": row.at(4),
                          "actualLocation": row.at(5) if row.at(4) == "设备现场" else row.at(3),
                          "manufacturer": row.at(10), "orderNumber": model or None,
                          # An order number is not an EPLAN article ID and must not be used as one.
                          "partNumber": (match or {}).get("eplanPartNumber"),
                          "variant": (match or {}).get("variant"), "macroPath": (match or {}).get("macroPath"),
                          "dimensionsMm": (match or {}).get("dimensionsMm"),
                          "verified2d": (match or {}).get("verified2d"), "catalog": match,
                          "networkIdentity": row.at(11), "manualReference": row.at(12)}

    cabinets = []
    for ident, row in locations.items():
        func = function(row.at(4))
        if not IDENTITY.fullmatch(ident) or row.at(4) not in equipment or not func:
            issue(row, "function", "invalid_cabinet_structure", ident)
        cabinets.append({"id": ident, "function": func, "name": row.at(2), "category": row.at(3),
                         "panelEnvelope": row.at(12) or None, "installation": row.at(6),
                         "outerDimensionsMm": {key: number(row.at(i)) for key, i in
                                               (("width", 9), ("height", 10), ("depth", 11))}})

    pages = {kind: [] for kind in PAGE_KINDS}
    occupied = {}
    reserved = {entry["page"] for entry in page_overrides.values() if isinstance(entry, dict)
                and isinstance(entry.get("page"), str)}
    indices = defaultdict(int)
    initial_bands = {"powerPages": (20, 49), "servoPages": (50, 99), "networkPages": (105, 149),
                     "plcModulePages": (150, 199), "panelPages": (800, 899)}
    bands = rules.get("pageBands", [])
    numbering = rules.get("powerNumbering", {})

    def band(first, last):
        for entry in bands:
            start, limit = entry.get("start"), entry.get("end")
            if isinstance(start, int) and start <= first <= (limit if limit is not None else first):
                return first, min(last, limit) if limit is not None else last
        return None

    def proposed_numbers(group, branch, segment=0):
        result = {}
        for polarity, key in (("positive", "groupSupply"), ("return", "groupReturn")):
            fmt = numbering.get(key, "24V{group:02d}" if polarity == "positive" else "0V{group:02d}")
            source = fmt.format(group=group)
            value = numbering.get("branch", "{groupDesignation}{branch:02d}").format(
                groupDesignation=source, branch=branch)
            if segment:
                value = numbering.get("transferGroup", "{branchDesignation}{segment:02d}").format(
                    branchDesignation=value, segment=segment)
            result[polarity] = value
        return result

    def add_page(kind, ident, cabinet, title, data):
        row = locations.get(cabinet)
        if not row:
            issue(None, "cabinet", "page_has_no_cabinet", ident)
            return
        func = function(row.at(4))
        if not func or not IDENTITY.fullmatch(cabinet):
            issue(row, "page", "invalid_page_structure", ident)
            return
        preset = page_overrides.get(ident, {})
        if not isinstance(preset, dict):
            raise ValueError(f"Invalid override for {ident}")
        first, last = band(*initial_bands[kind]) or (None, None)
        if "page" in preset:
            name = preset["page"]
        elif first is not None:
            page_id = (kind, func, cabinet)
            while True:
                value = first + indices[page_id]
                if value > last:
                    issue(row, "page", "page_band_exhausted", ident)
                    return
                name = f"={func}+{cabinet}/{value}"
                indices[page_id] += 1
                if name not in reserved and name not in occupied:
                    break
        else:
            issue(row, "page", "explicit_page_required_for_custom_bands", ident)
            return
        if not isinstance(name, str) or not PAGE_NAME.fullmatch(name) or not name.startswith(f"={func}+{cabinet}/"):
            issue(row, "page", "invalid_or_mismatched_page_name", ident)
            return
        if name in occupied:
            issue(row, "page", "duplicate_page_name", f"{occupied[name]}, {ident}")
            return
        occupied[name] = ident
        page = merge_record({"id": ident, "page": name, "cabinet": cabinet, "function": func,
                             "title": title, **data}, preset)
        page.update(id=ident, page=name, cabinet=cabinet, function=func)
        pages[kind].append(page)
        return page

    # Preserve formal routes and signal IDs. A prose connection or catalog candidate is not a native pin route.
    power = tables["电源分支"]
    groups = defaultdict(list)
    for ident, row in power.items():
        if number(row.at(8)) == 24 and ("电源" in row.at(2) or "供电" in row.at(2)) and row.at(5):
            supply = row.at(5).split(":", 1)[0].strip()
            if supply in devices and devices[supply]["category"] == "电源":
                groups[(row.at(6), supply)].append((ident, row))
            else:
                issue(row, "supplyId", "24v_source_requires_exact_device", ident)
    by_parent = defaultdict(list)
    for key, row in power.items():
        by_parent[row.at(3)].append((key, row))
    supply_counts = defaultdict(int)
    for (cabinet, supply), roots in sorted(groups.items()):
        supply_counts[cabinet] += 1
        group = supply_counts[cabinet]
        root_ids = {key for key, _ in roots}
        branches = [(key, row) for root, _ in roots for key, row in by_parent[root]
                    if key not in root_ids and row.at(6) == cabinet and number(row.at(8)) == 24] or roots
        branch_map = {key: position for position, (key, _) in enumerate(branches, 1)}
        segments = [(key, row, index, segment) for key_parent, index in branch_map.items()
                    for segment, (key, row) in enumerate(by_parent[key_parent], 1)
                    if key not in root_ids and key not in branch_map and number(row.at(8)) == 24]
        data = []
        records = [(key, row, branch_map[key], 0) for key, row in branches] + segments
        for key, row, branch, segment in records:
            data.append({"id": key, "parentId": row.at(3), "targets": split_ids(row.at(7)),
                         "sourceEndpoint": row.at(5), "distribution": row.at(15), "preservedNumber": row.at(16),
                         "protection": row.at(11), "returnDomain": row.at(12), "number": branch, "segment": segment,
                         "proposedDesignations": proposed_numbers(group, branch, segment) if
                         group <= 99 and branch <= 99 and segment <= 99 else None})
            if not row.at(12) or not row.at(15):
                issue(row, "returnDomain/distribution", "24v_branch_needs_explicit_physical_distribution", key)
        planned = add_page("powerPages", f"power:{cabinet}:{supply}", cabinet, "24 VDC distribution",
                           {"supplyId": supply, "deviceIds": [supply], "proposedGroup": group, "branches": data})
        if planned and not (planned.get("group") and planned.get("placements") and planned.get("wireRoutes")):
            issue(locations.get(cabinet), "group/wireRoutes", "power_group_and_terminal_paths_require_confirmation", supply)

    cables = tables["电缆网络"]
    interface_rows = defaultdict(list)
    for key, row in tables["特殊接口"].items():
        detail = {"id": key, "sourceDeviceId": row.at(3), "sourcePort": row.at(4), "sourcePin": row.at(5),
                  "targetDeviceId": row.at(6), "targetPort": row.at(7), "targetPin": row.at(8),
                  "signal": row.at(9), "core": row.at(10), "pinEvidence": row.at(13)}
        if all(detail[field] for field in detail if field != "core"):
            interface_rows[row.at(2)].append(detail)
        else:
            issue(row, "interfaces", "incomplete_pin_or_evidence", key)
    by_cab = defaultdict(list)
    seen_ports = {}
    for key, row in cables.items():
        endpoints = (row.at(3), row.at(5))
        if any(endpoint not in devices and endpoint not in locations for endpoint in endpoints):
            issue(row, "endpoints", "unknown_cable_endpoint", key)
        switch = next((devices[e] for e in endpoints if e in devices and devices[e]["category"] == "交换机"), None)
        purpose = row.at(2).upper()
        if purpose not in NETWORK_PURPOSES:
            if switch is not None and purpose in {"", "其他"}:
                issue(row, "用途", "switch_cable_requires_explicit_purpose", key)
            continue
        cabinet = switch["cabinet"] if switch is not None else ""
        if not cabinet:
            issue(row, "switchId", "network_requires_explicit_switch_device", key)
            continue
        if not row.at(4) or not row.at(6):
            issue(row, "port", "network_ports_required_on_both_ends", key)
        ends = sorted(((endpoints[0], row.at(4)), (endpoints[1], row.at(6))))
        for endpoint in ends:
            if endpoint[1]:
                if endpoint in seen_ports and seen_ports[endpoint] != key:
                    issue(row, "port", "reused_physical_network_port", key)
                seen_ports[endpoint] = key
        by_cab[cabinet].append({"id": key, "sourceDeviceId": endpoints[0], "sourcePort": row.at(4),
                                "targetDeviceId": endpoints[1], "targetPort": row.at(6), "cableType": row.at(9),
                                "lengthMeters": number(row.at(7)), "portEvidence": row.at(14) or None,
                                "interfaces": interface_rows[key], "physicalLinkKey": [list(endpoint) for endpoint in ends]})
    for cabinet, links in sorted(by_cab.items()):
        refs = list(dict.fromkeys(endpoint for link in links for endpoint in (link["sourceDeviceId"], link["targetDeviceId"])))
        switches = [ref for ref in refs if devices.get(ref, {}).get("category") == "交换机"]
        planned = add_page("networkPages", f"network:{cabinet}", cabinet, "Industrial network", {
            "deviceIds": refs, "switchId": switches[0] if len(switches) == 1 else None, "links": links,
        })
        fields = {"sourceX", "sourceY", "targetX", "targetY", "sourceVariant", "targetVariant"}
        if planned and not (planned.get("links") and all(
                fields <= link.keys() and link.get("portEvidence") for link in planned["links"])):
            issue(locations.get(cabinet), "portCoordinates", "native_port_positions_need_actual_graphics", cabinet)

    for ident, row in sorted(tables["驱动电机"].items()):
        drive, motor = row.at(2), row.at(3)
        if drive not in devices or motor not in devices:
            issue(row, "drive/motor", "unknown_servo_endpoint", ident)
            continue
        cabinet = devices[drive]["cabinet"]
        harnesses = []
        for key, cable in cables.items():
            if {drive, motor} == {cable.at(3), cable.at(5)}:
                harnesses.append({"id": key, "purpose": cable.at(2), "sourceDeviceId": cable.at(3),
                                  "sourcePort": cable.at(4), "targetDeviceId": cable.at(5), "targetPort": cable.at(6),
                                  "cableType": cable.at(9), "lengthMeters": number(cable.at(7)),
                                  "interfaces": interface_rows[key]})
        safety_rows = [{"id": key, "controllerId": safety.at(7), "outputDescription": safety.at(9),
                        "evidence": safety.at(15)}
                       for key, safety in tables["安全功能"].items() if ident in split_ids(safety.at(8))]
        planned = add_page("servoPages", f"servo:{ident}", cabinet, devices[drive]["name"] or ident,
                           {"driveId": drive, "motorId": motor, "deviceIds": [drive, motor], "supplyId": row.at(9),
                            "brake": row.at(10), "harnesses": harnesses, "safetyEvidence": safety_rows, "stoChannels": []})
        if planned and (row.at(13) or safety_rows) and not (planned.get("stoEvidence") and (
                len(planned.get("stoChannels", [])) == 2 or planned.get("stoApplicable") is False)):
            issue(row, "stoChannels", "verify_two_explicit_independent_native_sto_routes", ident)
        if planned and not (planned.get("harnesses") and all(
                cable.get("interfaces") or (cable.get("pinEvidence") and cable.get("strands"))
                for cable in planned["harnesses"])):
            issue(row, "harnesses", "verified_harness_pin_routes_required", ident)

    by_module = defaultdict(list)
    used_addresses = {}
    for ident, row in tables["信号点位"].items():
        module = row.at(8)
        direction = POINT_TYPES.get(row.at(4).upper())
        if not direction:
            continue
        if module not in tables["PLC与模块"]:
            issue(row, "module", "point_requires_an_explicit_module", ident)
            continue
        by_module[module].append({"id": ident, "address": row.at(10), "channel": row.at(9),
                                  "direction": direction, "functionText": row.at(3), "polarity": row.at(5),
                                  "fieldDeviceId": row.at(2), "fieldPin": row.at(16), "usage": row.at(11)})
        if not row.at(10):
            issue(row, "address", "point_address_requires_project_assignment", ident)
        else:
            address_key = (row.at(7), row.at(10).upper())
            if address_key in used_addresses:
                issue(row, "address", "duplicate_address_in_station", ident)
            used_addresses[address_key] = ident
    for module, row in sorted(tables["PLC与模块"].items()):
        if module not in devices:
            issue(row, "module", "unknown_module", module)
            continue
        if by_module[module] or "模块" in row.at(2):
            planned = add_page("plcModulePages", f"plc:{module}", devices[module]["cabinet"],
                               devices[module]["name"] or module,
                               {"moduleId": module, "deviceIds": [module], "points": by_module[module],
                                "terminalEvidence": row.at(12), "electricalCompatibility": row.at(11)})
            if planned and any(not (point.get("pin") and point.get("pinEvidence") and
                                    {"definitionGroup", "definitionId"} <= point.keys()) for point in planned["points"]):
                issue(row, "points", "native_module_pin_definitions_require_terminal_evidence", module)

    for cabinet in cabinets:
        ident = cabinet["id"]
        panel_devices = [dev["id"] for dev in devices.values()
                         if dev["cabinet"] == ident and dev["mountingFace"] == "柜内"]
        if not ident.lower().startswith("c") or not panel_devices:
            continue
        expansion = rules.get("panelLayout", {}).get("plcIoExpansion", {})
        planned = add_page("panelPages", f"panel:{ident}", ident, "Mounting panel",
                           {"deviceIds": panel_devices, "placements": [], "expansionZones": [],
                            "preferNetworkDevicesSameRow": bool(expansion.get("preferNetworkDevicesSameRow")),
                            "plcIoExpansion": expansion})
        if planned and not (planned.get("placements") and
                            all(number(planned.get(key)) for key in ("widthMm", "heightMm", "scale"))):
            issue(locations[ident], "placements", "panel_needs_exact_usable_area_and_rail_coordinates", ident)

    unused_overrides = set(page_overrides) - set(occupied.values())
    for ident in sorted(unused_overrides):
        issue(None, "generation.pages", "unused_page_override", ident)
    return {"schemaVersion": 1, "project": {"name": overrides.get("projectName", "EPLAN project"),
            "intakeSha256": checked["workbookSha256"], "ruleSchemaVersion": rules.get("schemaVersion")},
            "cabinets": cabinets, "devices": list(devices.values()), **pages, "unresolvedItems": issues}


def main(argv=None):
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workbook", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--rules", type=Path, default=DEFAULT_RULES)
    parser.add_argument("--overrides", type=Path)
    parser.add_argument("--catalog", type=Path, default=DEFAULT_CATALOG)
    parser.add_argument("--parts-overrides", type=Path)
    args = parser.parse_args(argv)
    try:
        project = args.overrides or (Path(STANDARD_OVERRIDES) if Path(STANDARD_OVERRIDES).is_file() else None)
        local_parts = args.parts_overrides or (Path(LOCAL_CATALOG) if Path(LOCAL_CATALOG).is_file() else None)
        if any(args.output.resolve() == f.resolve() for f in (args.workbook, args.rules, args.catalog, project, local_parts) if f):
            raise ValueError("Output must be distinct from inputs.")
        overrides = read_object(project) if project else {}
        rules = merge_record(read_object(args.rules), {k: v for k, v in overrides.items() if k != "generation"})
        spec = compile_spec(args.workbook, rules, load_catalog(args.catalog, local_parts), project_overrides=overrides)
        write_report(args.output, json.dumps(spec, ensure_ascii=False, indent=2) + "\n")
        print(json.dumps({"output": str(args.output), "unresolved": len(spec["unresolvedItems"])}, ensure_ascii=False))
        return 0
    except (BadZipFile, OSError, ValueError, TypeError, KeyError, RuntimeError) as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
