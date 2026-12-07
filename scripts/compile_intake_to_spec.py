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
POINT_TYPES = {
    "DI": "DI", "DO": "DO", "DQ": "DO",
    "AI": "AI", "AO": "AO", "AQ": "AO",
    "F-DI": "DI", "FDI": "DI",
    "F-DO": "DO", "F-DQ": "DO", "FDO": "DO", "FDQ": "DO",
    "RTD": "AI", "TC": "AI", "HSC": "DI",
}
NETWORK_PURPOSES = {"PROFINET", "ETHERNET", "ETHERCAT", "MODBUS TCP", "ETHERNET/IP", "工业以太网", "网络通信"}
PAGE_BANDS = {
    "overviewPages": (1, 2), "acPowerPages": (10, 19), "powerPages": (20, 49),
    "motorPages": (50, 99), "servoPages": (50, 99), "networkPages": (105, 149),
    "plcModulePages": (150, 199), "fieldPages": (200, 599), "safetyPages": (600, 699),
    "operatorPages": (700, 749), "panelPages": (800, 804), "doorPages": (805, 809),
}
RULE_BAND_KINDS = (
    ("overviewPages",), ("acPowerPages", "powerPages"), ("motorPages", "servoPages"),
    ("networkPages",), ("plcModulePages",), ("fieldPages",), ("safetyPages",),
    ("operatorPages",), (), ("panelPages", "doorPages"), ("reportPages",),
)
PAGE_KINDS = tuple(PAGE_BANDS)
PSU_PIN_PAIRS = (("+V", "-V"), ("L+", "M"), ("+", "-"), ("+24V", "0V"), ("V+", "V-"), ("DC+", "DC-"))


def _is_psu_category(value):
    return bool(re.search(r"电源|\bpsu\b|power", value or "", re.I))


def _is_switch_category(value):
    return bool(re.search(r"交换机|\bswitch\b", value or "", re.I))


def _is_door_face(value):
    return bool(re.search(r"柜门|门板|\bdoor\b", value or "", re.I))


def _is_field_face(value):
    return bool(re.search(r"设备现场|现场|\bfield\b|\bmachine\b|\bexternal\b", value or "", re.I))


def _is_cabinet_face(value):
    if _is_door_face(value) or _is_field_face(value):
        return False
    return bool(re.search(r"柜内|安装板|\bcabinet\b|\bpanel\b|\benclosure\b|\binternal\b", value or "", re.I))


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


def confirmed_auto_power(page):
    """Recognize topology supplied by an engineer before the native pin and fit gates."""
    placements, branches = page.get("placements"), page.get("branches")
    topology = page.get("powerTopology")
    if (not page.get("group") or not page.get("supplyId") or not placements or not branches
            or not isinstance(topology, dict) or any(page.get(key) for key in ("wireRoutes", "distribution", "valveCables"))):
        return False
    if not isinstance(placements, list) or not isinstance(branches, list):
        return False
    if not all(isinstance(row, dict) and isinstance(row.get("id"), str) and row["id"]
               and not {"x", "y", "box"} & row.keys()
               for row in placements):
        return False
    placed = {row["id"] for row in placements}
    protector = topology.get("positiveProtection")
    if not isinstance(protector, dict):
        return False
    endpoints = (topology.get("sourceReturn"), topology.get("sourcePositive"), protector.get("input"),
                 protector.get("output"))
    if not all(isinstance(endpoint, dict) and isinstance(endpoint.get("id"), str)
               and endpoint["id"] in placed and endpoint.get("pin") for endpoint in endpoints):
        return False
    return all(isinstance(branch, dict) and all(isinstance(branch.get(role), str)
               and branch[role] in placed and branch.get(f"{role}Pin") for role in ("positive", "return"))
               for branch in branches)


def compile_auto_power(page, source_id, roots, records, power_records, devices):
    """Build a native topology for the reviewed 24 VDC source/protector/load pattern."""
    if len(roots) != 1 or not records:
        return "24v_auto_requires_one_source_and_direct_branches"
    root_id, root = roots[0]
    branch_ids = {ident for ident, _, _, _ in records}
    if (root_id in branch_ids or any(segment for _, _, _, segment in records)
            or any(row.at(3) == root_id and ident not in branch_ids for ident, row in power_records.items())):
        return "24v_auto_requires_same_cabinet_direct_branches"
    if any(row.at(3) in branch_ids for row in power_records.values()):
        return "24v_auto_requires_same_cabinet_direct_branches"

    source = devices[source_id]
    catalog = source.get("catalog") or {}
    cabinet = page["cabinet"]
    pins_map = catalog.get("pins") if isinstance(catalog.get("pins"), dict) else {}
    matched_pins = next(
        ((pos, ret) for pos, ret in PSU_PIN_PAIRS
         if {pos, ret} <= pins_map.keys()
         and root.at(5) == f"{source_id}:{pos}"
         and root.at(12) == f"{source_id}:{ret}"),
        None,
    )
    evidence = catalog.get("source")
    if (catalog.get("category") != "power-supply" or matched_pins is None
            or not isinstance(evidence, dict) or not evidence.get("url") or not evidence.get("section")
            or source["cabinet"] != cabinet or root.at(4) not in ("", cabinet)):
        return "24v_auto_requires_exact_supply_and_return_pin_evidence"
    pos_pin, ret_pin = matched_pins
    return_endpoint = f"{source_id}:{ret_pin}"

    protectors = {row.at(11) for _, row, _, _ in records}
    if len(protectors) != 1 or (protector_id := next(iter(protectors))) not in devices or protector_id == source_id:
        return "24v_auto_requires_one_explicit_protector"
    if root.at(11) not in ("", protector_id) or split_ids(root.at(7)) != [protector_id]:
        return "24v_auto_requires_explicit_supply_to_protector_topology"
    protector = devices[protector_id]
    protector_pins = checked_auto_pinout(protector, "protector", ("input", "output"))
    if protector["cabinet"] != cabinet or protector_pins is None:
        return "24v_auto_requires_verified_protector_pinout"

    load_pins = {}
    for ident, row, _, _ in records:
        targets = split_ids(row.at(7))
        if (len(targets) != 1 or targets[0] in {source_id, protector_id} or targets[0] in load_pins
                or row.at(4) not in ("", cabinet) or row.at(5) != f"{protector_id}:{protector_pins['output']}"
                or row.at(12) != return_endpoint or not row.at(15)):
            return "24v_auto_requires_explicit_protected_load_and_return_topology"
        load = devices.get(targets[0]) or {}
        pins = checked_auto_pinout(load, "load", ("positive", "return"))
        if load.get("cabinet") != cabinet or pins is None:
            return "24v_auto_requires_verified_load_pinout"
        load_pins[targets[0]] = pins
    selected_ids = [source_id, protector_id, *load_pins]
    tags = [devices[ident].get("tag") for ident in selected_ids]
    if (not all(tag for tag in tags) or len({tag.casefold() for tag in tags}) != len(tags)
            or any(not devices[ident].get("partNumber") or not devices[ident].get("variant") for ident in selected_ids)):
        return "24v_auto_requires_unique_device_tags_and_exact_eplan_article_variants"
    if not root.at(15) or not 1 <= page["proposedGroup"] <= 99 or len(records) > 99:
        return "24v_auto_requires_verified_distribution_and_valid_numbering"

    def dcp(device_id, role, pin, caption, direction):
        return {"id": f"{device_id}:{pin}", "deviceId": device_id, "role": role,
                "library": "SPECIAL", "symbol": "DCP", "variant": direction, "pins": [pin],
                "pinEvidence": caption, "inheritDescription": role != "auxiliary"}

    source_caption = f"{catalog['orderNumber']}: {evidence['section']} ({evidence['url']})"
    negative = dcp(source_id, "supply", ret_pin, source_caption, 2)
    positive = dcp(source_id, "auxiliary", pos_pin, source_caption, 2)
    placements = [negative, positive, {"id": protector_id, "deviceId": protector_id, "role": "main",
                   "library": "IEC_symbol", "symbol": "FA1", "variant": 0,
                   "pins": [protector_pins["input"], protector_pins["output"]],
                   "pinEvidence": protector_pins["pinEvidence"]}]
    by_id = {row["id"]: row for row in page["branches"]}
    for branch_id, row, _, _ in records:
        load = split_ids(row.at(7))[0]
        pins = load_pins[load]
        return_row = dcp(load, "main", pins["return"], pins["pinEvidence"], 0)
        positive_row = dcp(load, "auxiliary", pins["positive"], pins["pinEvidence"], 0)
        placements.extend((return_row, positive_row))
        by_id[branch_id].update({"return": return_row["id"], "returnPin": pins["return"],
                                 "positive": positive_row["id"], "positivePin": pins["positive"]})
    page.update({"group": page["proposedGroup"], "supplyId": negative["id"], "deviceIds": selected_ids,
                 "placements": placements, "powerTopology": {
                     "sourceReturn": {"id": negative["id"], "pin": ret_pin},
                     "sourcePositive": {"id": positive["id"], "pin": pos_pin},
                     "positiveProtection": {"input": {"id": protector_id, "pin": protector_pins["input"]},
                                            "output": {"id": protector_id, "pin": protector_pins["output"]}}}})
    return None


def checked_auto_pinout(device, role, pins):
    catalog = device.get("catalog") or {}
    verified = catalog.get("autoPower")
    if not isinstance(verified, dict) or verified.get("role") != role:
        return None
    if any(not isinstance(verified.get(key), str) or not verified[key].strip() for key in (*pins, "pinEvidence")):
        return None
    if verified[pins[0]] == verified[pins[1]]:
        return None
    return verified


def fill_servo_strands(page, records, drive, motor, catalog):
    """Resolve R01 interface rows through already-reviewed native symbols."""
    if not page.get("placements"):
        return
    verified = defaultdict(list)
    for row in page["placements"]:
        if row.get("pinEvidence") and row.get("id") and row.get("deviceId"):
            for pin in row.get("pins", ()):
                verified[row["deviceId"], pin].append(row["id"])

    def endpoint(device, port, pin):
        qualified = f"{port}:{pin}" if port and not pin.startswith(port + ":") else pin
        for designation in dict.fromkeys((qualified, pin)):
            ids = verified.get((device, designation), ())
            if ids:
                return {"id": ids[0], "pin": designation} if len(ids) == 1 else None
        return None

    for index, harness in enumerate(page.get("harnesses", ()), 1):
        if harness.get("strands"):
            continue
        record = records.get(harness.get("id"))
        if record is None:
            continue
        interfaces = harness.get("interfaces", ())
        strands = []
        for interface in interfaces:
            source = interface["sourceDeviceId"]
            target = interface["targetDeviceId"]
            if {source, target} != {drive, motor} or not interface.get("core") or not interface.get("pinEvidence"):
                break
            start = endpoint(source, interface["sourcePort"], interface["sourcePin"])
            end = endpoint(target, interface["targetPort"], interface["targetPin"])
            if not start or not end:
                break
            if source != drive:
                start, end = end, start
            strands.append({"from": start, "to": end, "core": interface["core"], "designation": interface["signal"]})
        wire_count = number(record.at(10))
        article = find_part(catalog, record.at(9)) or {}
        part = harness.get("partNumber") or article.get("eplanPartNumber")
        if len(strands) != len(interfaces) or len(strands) < 2 or not part or (
                wire_count is None or int(wire_count) != wire_count or wire_count < len(strands) or
                wire_count != len(strands) and not harness.get("unusedCoresVerified")):
            continue
        if any(len({strand[field] for strand in strands}) != len(strands) for field in ("core", "designation")):
            continue
        counter = page["page"].rsplit("/", 1)[1].split(".", 1)[0]
        harness.update(tag=harness.get("tag") or f"{counter}W{index}", partNumber=part, strands=strands,
                       wireCount=int(wire_count),
                       pinEvidence=harness.get("pinEvidence") or ", ".join(dict.fromkeys(
                           item["pinEvidence"] for item in interfaces)))
        if not harness.get("variant") and article.get("variant"):
            harness["variant"] = article["variant"]


def compile_spec(path, rules, catalog, *, project_overrides=None, layout_mode=None):
    if layout_mode not in (None, "auto", "explicit"):
        raise ValueError("layout_mode must be auto or explicit")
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
        if _is_field_face(row.at(4)) and not row.at(5):
            issue(row, "actualLocation", "field_location_required", ident)
        devices[ident] = {"id": ident, "tag": row.at(13) or None, "cabinet": row.at(3),
                          "function": function(row.at(2)), "name": row.at(7), "category": row.at(6),
                          "mountingFace": row.at(4),
                          "actualLocation": row.at(5) if _is_field_face(row.at(4)) else row.at(3),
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
    bands = rules.get("pageBands", [])
    numbering = rules.get("powerNumbering", {})

    def band_for_kind(kind):
        """Return (alloc_start, alloc_end, valid_start, valid_end) honoring custom pageBands without clamping."""
        def_first, def_last = PAGE_BANDS[kind]
        # 1. Explicit pageKinds override always wins without clamping.
        for entry in bands:
            if not isinstance(entry, dict):
                continue
            kinds = entry.get("pageKinds")
            start, limit = entry.get("start"), entry.get("end")
            if isinstance(kinds, list) and kind in kinds and isinstance(start, int):
                return start, limit, start, limit
        # 2. Full ordered pageBands list (matching RULE_BAND_KINDS).
        if len(bands) == len(RULE_BAND_KINDS):
            for idx, entry in enumerate(bands):
                if not isinstance(entry, dict) or kind not in RULE_BAND_KINDS[idx]:
                    continue
                start, limit = entry.get("start"), entry.get("end")
                if not isinstance(start, int):
                    return None
                shared = len(RULE_BAND_KINDS[idx]) > 1
                in_band = start <= def_first and (limit is None or def_first <= limit)
                if shared and in_band:
                    alloc_start = def_first
                    if kind in ("acPowerPages", "panelPages") and (limit is None or limit > def_last):
                        alloc_end = def_last
                    else:
                        alloc_end = limit
                elif kind in ("overviewPages", "networkPages") and in_band and start == (1 if kind == "overviewPages" else 100):
                    alloc_start = def_first
                    alloc_end = limit
                else:
                    alloc_start = start
                    alloc_end = limit
                return alloc_start, alloc_end, start, limit
        # 3. Partial custom pageBands without explicit pageKinds: honor configured start/end without clamping.
        for entry in bands:
            if not isinstance(entry, dict):
                continue
            start, limit = entry.get("start"), entry.get("end")
            if isinstance(start, int) and start <= def_first <= (limit if limit is not None else def_first):
                return def_first, limit, start, limit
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
        resolved_band = band_for_kind(kind)
        alloc_first, alloc_last, valid_first, valid_last = resolved_band or (None, None, None, None)
        if "page" in preset:
            name = preset["page"]
        elif alloc_first is not None:
            page_id = (kind, func, cabinet)
            while True:
                value = alloc_first + indices[page_id]
                if alloc_last is not None and value > alloc_last:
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
        counter = int(name.rsplit("/", 1)[1].split(".", 1)[0])
        if valid_first is not None and (counter < valid_first or (valid_last is not None and counter > valid_last)):
            issue(row, "page", "page_outside_standard_family_band", ident)
            return
        if name in occupied:
            issue(row, "page", "duplicate_page_name", f"{occupied[name]}, {ident}")
            return
        occupied[name] = ident
        defaults = {"layoutMode": layout_mode} if layout_mode is not None else {}
        page = merge_record({"id": ident, "page": name, "cabinet": cabinet, "function": func,
                             "title": title, **defaults, **data}, preset)
        page.update(id=ident, page=name, cabinet=cabinet, function=func)
        pages[kind].append(page)
        return page

    def require_circuit(page, row, ident):
        if page is None:
            return
        topology = page.get("circuitTopology", {})
        native_routes = (topology.get("routes") or topology.get("valveCables")
                         if page.get("layoutMode") == "auto"
                         else page.get("wireRoutes") or page.get("valveCables"))
        if not (page.get("placements") and native_routes):
            issue(row, "placements/routes", "verified_native_circuit_topology_required", ident)

    # Preserve formal routes and signal IDs. A prose connection or catalog candidate is not a native pin route.
    power = tables["电源分支"]
    def alternating(row):
        voltage = number(row.at(8))
        configuration = " ".join((row.at(2), row.at(8), row.at(9)))
        return bool(re.search(r"(?i)\bAC\b|交流", configuration) or
                    voltage in (110, 120, 208, 220, 230, 240, 380, 400, 415, 440, 460, 480) and
                    not re.search(r"(?i)\bDC\b|直流", configuration))

    def control_supply(row):
        voltage = number(row.at(8))
        if alternating(row):
            return False
        if voltage in (12, 24, 48):
            return True
        if voltage == 110 and re.search(r"(?i)\bDC\b|直流", " ".join((row.at(2), row.at(8), row.at(9)))):
            return True
        return False

    ac_rows = defaultdict(list)
    for ident, row in power.items():
        voltage = number(row.at(8))
        if voltage and alternating(row):
            ac_rows[row.at(6)].append({"id": ident, "parentId": row.at(3), "voltage": voltage,
                "supplyEndpoint": row.at(5), "phaseConfiguration": row.at(9), "targets": split_ids(row.at(7)),
                "protection": row.at(11), "conductorScheme": row.at(13), "cableId": row.at(14)})
    for cabinet, branches in sorted(ac_rows.items()):
        ident = f"ac:{cabinet}"
        page = add_page("acPowerPages", ident, cabinet, "AC incoming and distribution", {"branches": branches})
        require_circuit(page, locations.get(cabinet), ident)
    groups = defaultdict(list)
    for ident, row in power.items():
        if control_supply(row) and re.search(r"电源|供电|\bpsu\b|power|supply|\bdc\b", row.at(2), re.I) and row.at(5):
            supply = row.at(5).split(":", 1)[0].strip()
            is_supply = supply in devices and _is_psu_category(devices[supply]["category"])
            parent = power.get(row.at(3))
            if parent and control_supply(parent):
                parent_supply = parent.at(5).split(":", 1)[0].strip()
                if not is_supply or supply == parent_supply:
                    continue
            if is_supply:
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
                    if key not in root_ids and row.at(6) == cabinet and control_supply(row)] or roots
        branch_map = {key: position for position, (key, _) in enumerate(branches, 1)}
        segments = [(key, row, index, segment) for key_parent, index in branch_map.items()
                    for segment, (key, row) in enumerate(by_parent[key_parent], 1)
                    if key not in root_ids and key not in branch_map and control_supply(row)]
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
        ident = f"power:{cabinet}:{supply}"
        definition = {"supplyId": supply, "deviceIds": [supply], "proposedGroup": group, "branches": data}
        if layout_mode is not None:
            definition["layoutMode"] = layout_mode
        planned = add_page("powerPages", ident, cabinet, "24 VDC distribution", definition)
        if planned:
            if planned.get("layoutMode") == "auto":
                if not any(key in page_overrides.get(ident, {}) for key in ("placements", "powerTopology", "branches",
                                                                           "wireRoutes", "distribution")):
                    auto_issue = compile_auto_power(planned, supply, roots, records, power, devices)
                    if auto_issue:
                        issue(roots[0][1], "powerTopology", auto_issue, supply)
                if not confirmed_auto_power(planned):
                    issue(locations.get(cabinet), "powerTopology", "power_auto_topology_requires_verified_pins", supply)
            elif not (planned.get("group") and planned.get("placements") and planned.get("wireRoutes")):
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
    by_network = defaultdict(list)
    seen_ports = {}
    for key, row in cables.items():
        endpoints = (row.at(3), row.at(5))
        if any(endpoint not in devices and endpoint not in locations for endpoint in endpoints):
            issue(row, "endpoints", "unknown_cable_endpoint", key)
        switches = [e for e in endpoints if e in devices and _is_switch_category(devices[e]["category"])]
        purpose = row.at(2).upper()
        if purpose not in NETWORK_PURPOSES:
            if switches and purpose in {"", "其他"}:
                issue(row, "用途", "switch_cable_requires_explicit_purpose", key)
            continue
        switch = switches[0] if switches else None
        origin = switch or endpoints[0]
        cabinet = devices[origin]["cabinet"] if origin in devices else origin if origin in locations else ""
        if not cabinet:
            issue(row, "endpoints", "network_requires_explicit_endpoint_location", key)
            continue
        if not row.at(4) or not row.at(6):
            issue(row, "port", "network_ports_required_on_both_ends", key)
        ends = sorted(((endpoints[0], row.at(4)), (endpoints[1], row.at(6))))
        for endpoint in ends:
            if endpoint[1]:
                if endpoint in seen_ports and seen_ports[endpoint] != key:
                    issue(row, "port", "reused_physical_network_port", key)
                seen_ports[endpoint] = key
        by_network[(cabinet, switch)].append({"id": key, "sourceDeviceId": endpoints[0], "sourcePort": row.at(4),
                                "targetDeviceId": endpoints[1], "targetPort": row.at(6), "cableType": row.at(9),
                                "lengthMeters": number(row.at(7)), "portEvidence": row.at(14) or None,
                                "interfaces": interface_rows[key], "physicalLinkKey": [list(endpoint) for endpoint in ends],
                                "switchBackbone": len(switches) == 2})
    for (cabinet, switch), links in sorted(by_network.items(), key=lambda item: (item[0][0], item[0][1] or "")):
        refs = list(dict.fromkeys(endpoint for link in links for endpoint in (link["sourceDeviceId"], link["targetDeviceId"])))
        distinct_groups = sum(key[0] == cabinet for key in by_network)
        ident = f"network:{cabinet}" if distinct_groups == 1 else f"network:{cabinet}:{switch or 'direct'}"
        planned = add_page("networkPages", ident, cabinet, "Industrial network", {
            "deviceIds": refs, "switchId": switch, "links": links,
        })
        fields = {"sourceX", "sourceY", "targetX", "targetY", "sourceVariant", "targetVariant"}
        if planned and not (planned.get("links") and all(link.get("portEvidence") and link.get("cableType") and
                (planned.get("layoutMode") == "auto" or fields <= link.keys()) for link in planned["links"]) and (
                planned.get("layoutMode") != "auto" or not planned.get("switchId") or planned.get("placements"))):
            issue(locations.get(cabinet), "portCoordinates", "native_port_positions_need_actual_graphics", cabinet)

    for ident, row in sorted(tables["驱动电机"].items()):
        drive, motor = row.at(2), row.at(3)
        if drive not in devices or motor not in devices:
            issue(row, "drive/motor", "unknown_drive_endpoint", ident)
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
        drive_type = row.at(4)
        servo = "伺服" in drive_type or (not re.search(r"直启|变频|软启动|(?i:\bvfd\b|direct)", drive_type)
                                        and "伺服" in devices[drive]["category"])
        kind, prefix = ("servoPages", "servo") if servo else ("motorPages", "motor")
        planned = add_page(kind, f"{prefix}:{ident}", cabinet, devices[drive]["name"] or ident,
                           {"driveId": drive, "motorId": motor, "deviceIds": [drive, motor], "supplyId": row.at(9),
                            "driveType": drive_type, "brake": row.at(10), "harnesses": harnesses,
                            "safetyEvidence": safety_rows, "stoChannels": []})
        if not servo:
            require_circuit(planned, row, ident)
            continue
        if planned and planned.get("layoutMode") == "auto":
            formal = {harness["id"]: harness for harness in harnesses}
            planned["harnesses"] = [merge_record(formal.get(item.get("id"), {}), item)
                                    for item in planned.get("harnesses", ())]
            fill_servo_strands(planned, cables, drive, motor, catalog)
        if planned and (row.at(13) or safety_rows or planned.get("layoutMode") == "auto") and not (planned.get("stoEvidence") and (
                len(planned.get("stoChannels", [])) == 2 or planned.get("stoApplicable") is False)):
            issue(row, "stoChannels", "verify_two_explicit_independent_native_sto_routes", ident)
        if planned and not (planned.get("placements") and planned.get("harnesses") and all(
                cable.get("pinEvidence") and cable.get("strands") and cable.get("tag") and cable.get("partNumber")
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
        if re.search(r"备用|未接线|spare", row.at(11), re.I):
            by_module[module][-1].update(spare=True, spareEvidence=f"R01 {ident} {row.at(11)}")
        elif not row.at(10):
            issue(row, "address", "point_address_requires_project_assignment", ident)
        elif row.at(10):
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

    for ident, row in sorted(tables["安全功能"].items()):
        controller = devices.get(row.at(7))
        if controller is None:
            issue(row, "safetyController", "safety_page_requires_explicit_controller", ident)
            continue
        page = add_page("safetyPages", f"safety:{ident}", controller["cabinet"], row.at(2) or ident,
                        {"triggerIds": split_ids(row.at(3)), "controllerId": row.at(7),
                         "channels": [row.at(5), row.at(6)], "controlledIds": split_ids(row.at(8)),
                         "reset": row.at(10), "feedback": row.at(11), "outputDescription": row.at(9),
                         "safetyEvidence": row.at(15)})
        require_circuit(page, row, ident)

    for cabinet in cabinets:
        ident = cabinet["id"]
        panel_devices = [dev["id"] for dev in devices.values()
                         if dev["cabinet"] == ident and _is_cabinet_face(dev["mountingFace"])]
        door_devices = [dev["id"] for dev in devices.values() if dev["cabinet"] == ident and _is_door_face(dev["mountingFace"])]
        field_devices = [dev["id"] for dev in devices.values() if dev["cabinet"] == ident and
                         _is_field_face(dev["mountingFace"]) and re.search(r"阀|传感器|检测|开关|valve|sensor|switch|actuator", dev["category"], re.I)]
        for kind, prefix, title, ids in (
            ("fieldPages", "field", "Field actuators and sensors", field_devices),
            ("operatorPages", "operator", "Operator and door devices", door_devices),
        ):
            if ids:
                page = add_page(kind, f"{prefix}:{ident}", ident, title, {"deviceIds": ids})
                require_circuit(page, locations[ident], ident)
        expansion = rules.get("panelLayout", {}).get("plcIoExpansion", {})
        for kind, prefix, title, ids in (("panelPages", "panel", "Mounting panel", panel_devices),
                                          ("doorPages", "door", "Cabinet door", door_devices)):
            if not ids:
                continue
            planned = add_page(kind, f"{prefix}:{ident}", ident, title,
                               {"deviceIds": ids, "placements": [],
                                "preferNetworkDevicesSameRow": bool(expansion.get("preferNetworkDevicesSameRow")),
                                "plcIoExpansion": expansion})
            if planned and not (planned.get("placements") and
                    all(number(planned.get(key)) for key in ("widthMm", "heightMm", "scale")) and
                    (planned.get("layoutMode") != "auto" or planned.get("rails"))):
                issue(locations[ident], "placements", "panel_needs_exact_usable_area_and_rail_coordinates", f"{prefix}:{ident}")
            if kind == "doorPages" and planned and not all(planned.get(key) for key in
                    ("dxfPath", "dxfRegistration", "dxfEvidence", "embeddedForm")):
                issue(locations[ident], "dxfRegistration", "door_needs_reviewed_dxf_registration_and_legend", ident)

    for ident, preset in sorted(page_overrides.items()):
        if ident.startswith("overview:") and isinstance(preset, dict):
            page = add_page("overviewPages", ident, preset.get("cabinet"), preset.get("title", "Equipment overview"), {})
            if page and not (page.get("dxfPath") and page.get("dxfEvidence") or page.get("overviewTopology")):
                issue(None, "overview", "overview_requires_verified_geometry", ident)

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
    parser.add_argument("--layout-mode", choices=("auto", "explicit"),
                        help="Select the default layout mode for pages with reviewed topology and assets.")
    args = parser.parse_args(argv)
    try:
        project = args.overrides or (Path(STANDARD_OVERRIDES) if Path(STANDARD_OVERRIDES).is_file() else None)
        local_parts = args.parts_overrides or (Path(LOCAL_CATALOG) if Path(LOCAL_CATALOG).is_file() else None)
        if any(args.output.resolve() == f.resolve() for f in (args.workbook, args.rules, args.catalog, project, local_parts) if f):
            raise ValueError("Output must be distinct from inputs.")
        overrides = read_object(project) if project else {}
        rules = merge_record(read_object(args.rules), {k: v for k, v in overrides.items() if k != "generation"})
        spec = compile_spec(args.workbook, rules, load_catalog(args.catalog, local_parts),
                            project_overrides=overrides, layout_mode=args.layout_mode)
        write_report(args.output, json.dumps(spec, ensure_ascii=False, indent=2) + "\n")
        print(json.dumps({"output": str(args.output), "unresolved": len(spec["unresolvedItems"])}, ensure_ascii=False))
        return 0
    except (BadZipFile, OSError, ValueError, TypeError, KeyError, RuntimeError) as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
