"""Check a project specification before opening EPLAN, using only the standard library."""

from __future__ import annotations

import argparse
from collections import defaultdict
import ipaddress
import json
import math
from pathlib import Path
import re
import sys

if __package__:
    from ._common import SKILL_ROOT, configure_stdio
    from .check_source_coverage import read_object
    from .partscheck_match import write_report
    from .query_catalog import merge_record
else:
    from _common import SKILL_ROOT, configure_stdio
    from check_source_coverage import read_object
    from partscheck_match import write_report
    from query_catalog import merge_record


DEFAULT_RULES = SKILL_ROOT / "rules" / "default-drawing-rules.json"
DIMENSIONS = ("powerTree", "interruptionPoints", "addressesAndNaming", "panelSpaceMath", "pageBands")
# The public rules and translated override template have the same ordered
# categories. Boundaries come from their start/end fields, including continuations.
BAND_KINDS = (
    ("overviewPages",), ("acPowerPages", "powerPages"), ("motorPages", "servoPages"),
    ("networkPages",), ("plcModulePages",), ("fieldPages",), ("safetyPages",),
    ("operatorPages",), (), ("panelPages", "doorPages"), ("reportPages",),
)


def objects(value):
    return [row for row in value if isinstance(row, dict)] if isinstance(value, list) else []


def iter_pages(spec):
    for kind, rows in spec.items():
        if kind.endswith("Pages") or kind == "pages":
            for page in objects(rows):
                yield kind, page


def page_name(page):
    for key in ("page", "pageName", "pageNumber", "name"):
        value = page.get(key)
        if isinstance(value, (str, int)) and not isinstance(value, bool) and str(value).strip():
            return str(value).strip()
    return ""


def page_counter(page):
    suffix = page_name(page).rsplit("/", 1)[-1]
    if re.fullmatch(r"[0-9]+(?:\.[0-9]+)?", suffix):
        return tuple(map(int, suffix.split(".")))
    return ()


def local_number(page):
    counter = page_counter(page)
    return counter[0] if counter else None


def resolve_page_names(spec):
    """Resolve separate structure fields as the native reader does, without mutating the input."""
    cabinets = {str(c.get("id") or c.get("cabinet") or c.get("location") or "").casefold(): c
                for c in objects(spec.get("cabinets"))}
    project = spec.get("project") or {}
    def resolve(page):
        name = page_name(page)
        if re.fullmatch(r"[0-9]+(?:\.[0-9]+)?", name):
            cabinet = str(page.get("cabinet") or page.get("location") or page.get("cabinetId") or "").lstrip("+")
            record = cabinets.get(cabinet.casefold(), {})
            function = str(page.get("function") or page.get("functionId") or record.get("function") or
                           record.get("functionId") or project.get("function") or project.get("functionId") or "").lstrip("=")
            if function and cabinet:
                return dict(page, page=f"={function}+{cabinet}/{name}", cabinet=cabinet)
        return page

    return {key: [resolve(page) for page in objects(rows)] if key.endswith("Pages") or key == "pages" else rows
            for key, rows in spec.items()}


class Report:
    def __init__(self):
        self.findings = []

    def add(self, dimension, code, severity, message, repairHint, *, page="", cabinet="", device=""):
        if not cabinet and "+" in page and "/" in page:
            cabinet = page.rsplit("/", 1)[0].rsplit("+", 1)[-1]
        self.findings.append(dict(dimension=dimension, code=code, severity=severity, page=page,
                                  cabinet=cabinet, device=device, message=message, repairHint=repairHint))

    def result(self, page_count):
        counts = {dim: {"errors": 0, "warnings": 0} for dim in DIMENSIONS}
        for finding in self.findings:
            counts.setdefault(finding["dimension"], {"errors": 0, "warnings": 0})[finding["severity"] + "s"] += 1
        errors = sum(row["errors"] for row in counts.values())
        return {"passed": errors == 0, "summary": {"pages": page_count, "errors": errors,
                "warnings": len(self.findings) - errors, "byDimension": counts}, "findings": self.findings}


def apply_bands(rows, limits, purposes):
    if not isinstance(rows, list) or not rows:
        raise ValueError("pageBands must be a nonempty list of page ranges.")
    for index, row in enumerate(rows):
        if not isinstance(row, dict):
            raise ValueError("Each pageBands entry needs start and end fields.")
        purpose = str(row.get("purpose", "")).strip().casefold()
        kinds = row.get("pageKinds")
        if kinds is None:
            kinds = purposes.get(purpose)
        if kinds is None and len(rows) == len(BAND_KINDS):
            kinds = BAND_KINDS[index]
        if not isinstance(kinds, (list, tuple)) or any(
                not isinstance(k, str) or not k.endswith("Pages") for k in kinds):
            raise ValueError("A partial pageBands override needs a matching purpose or a pageKinds list.")
        start, end = row.get("start"), row.get("end")
        if type(start) is not int or start < 1 or (end is not None and (type(end) is not int or end < start)):
            raise ValueError(f"Invalid page range in pageBands entry {index + 1}.")
        if purpose:
            purposes[purpose] = kinds
        limits.update((kind, (start, end)) for kind in kinds)


def check_page_bands(spec, limits, report):
    seen = set()
    last_report = {}
    for kind, page in iter_pages(spec):
        name = page_name(page)
        context = {"page": name, "cabinet": str(page.get("cabinet") or "")}
        counter = page_counter(page)
        if not name or not counter:
            report.add("pageBands", "invalidPageName", "error", f"{kind} has no numeric local page in {name!r}.",
                       "Enter a page name with an integer counter and optional numeric continuation.", **context)
        if name and name.casefold() in seen:
            report.add("pageBands", "duplicatePageName", "error", f"Page {name} is declared more than once.",
                       "Allocate a unique full page name and update the page references.", **context)
        seen.add(name.casefold())
        if not isinstance(page.get("title"), str) or not page["title"].strip():
            report.add("pageBands", "missingPageTitle", "error", f"{kind} has an empty title.",
                       "Describe the function shown on this sheet in its title.", **context)
        if counter and kind in limits:
            lo, hi = limits[kind]
            if counter[0] < lo or (hi is not None and counter[0] > hi):
                expected = f"{lo}–{hi}" if hi is not None else f"{lo} and above"
                report.add("pageBands", "pageNumberOutOfBand", "error",
                           f"{kind} page {name} falls outside its configured range ({expected}).",
                           "Renumber this page or supply the approved project pageBands override.", **context)
        if counter and kind == "reportPages":
            structure = name.rpartition("/")[0].casefold()
            if structure in last_report and counter < last_report[structure]:
                report.add("pageBands", "reportPageOrder", "error", f"Report page {name} is listed out of order.",
                           "List the report sheets in ascending local page and continuation order within this structure.",
                           **context)
            last_report[structure] = counter


def _power_id(row):
    return str(row.get("id") or "").strip() if isinstance(row, dict) else str(row or "").strip()


def _known_placeholder(row):
    return any(re.search(r"SUPACC|SUPPLC|DUMMY_PWR", str(row.get(key, "")), re.I)
               for key in ("id", "deviceId", "tag", "deviceTag", "name"))


def _physical_source(row):
    for key in ("partNumber", "partNr", "orderNumber", "model", "partType", "deviceType", "type", "category"):
        value = str(row.get(key) or "").strip().casefold()
        if value and value not in {"unknown", "placeholder", "dummy", "generic", "pending", "blackbox", "待定", "占位"}:
            return True
    return False


def _is_supply_type(row):
    kind = " ".join(str(row.get(key) or "") for key in ("type", "partType", "deviceType", "category"))
    return bool(re.search(r"power[-_ ]?supply|24\s*v(?:dc)?\s*supply|电源", kind, re.I))


def _is_protector(row, device):
    if re.fullmatch(r"F[ABU]\d*|QF\d*", str(row.get("symbol", "")), re.I):
        return True
    description = " ".join(str(item.get(key) or "") for item in (row, device)
                           for key in ("type", "partType", "deviceType", "category", "role", "tag", "name"))
    return bool(re.search(r"breaker|fuse|protect|断路器|熔断器|保护|(?:^|\s|\d)(?:QF|FU)\d", description, re.I))


def _power_pin(ref, placements):
    """Resolve one native electrical endpoint, preserving independent pins on a device."""
    if not isinstance(ref, dict):
        ref = {"id": ref}
    ident = _power_id(ref)
    if not ident or ident not in placements:
        return None
    row = placements[ident]
    pins = [str(pin) for pin in row.get("pins", [])] if isinstance(row.get("pins"), list) else []
    pin = str(ref.get("pin") or "").strip()
    index = ref.get("pinIndex")
    if index is not None:
        if type(index) is not int or index < 0 or (pins and index >= len(pins)):
            return None
        if pins and pin and pins[index] != pin:
            return None
        pin = pins[index] if pins else (pin or f"#{index}")
    if pin and pins and pin not in pins:
        return None
    # Two sides of one feed-through terminal conduct, unlike two pins of a breaker.
    if row.get("role") == "terminal":
        return ident, ""
    if not pin and len(pins) > 1:
        return None
    return ident, pin or (pins[0] if pins else "")


def _connected_pins(graph, start):
    reached = set(start)
    todo = list(reached)
    while todo:
        for other in graph.get(todo.pop(), ()):
            if other not in reached:
                reached.add(other)
                todo.append(other)
    return reached


def _check_distribution(page, devices, report, owners):
    placements = {_power_id(p): p for p in objects(page.get("placements")) if _power_id(p)}
    name = page_name(page)
    cabinet = str(page.get("cabinet") or "")

    def issue(code, message, hint, device=""):
        report.add("powerTree", code, "error", message, hint, page=name, cabinet=cabinet, device=device)

    def physical_id(ident):
        return str(placements.get(ident, {}).get("deviceId") or ident)

    sources = [i for i, p in placements.items() if p.get("role") == "supply"]
    primary = str(page.get("supplyId") or (sources[0] if len(sources) == 1 else ""))
    source_device = physical_id(primary)
    source_devices = {physical_id(i) for i, row in placements.items()
                      if i == primary or row.get("role") == "supply"
                      or _is_supply_type(devices.get(physical_id(i), row))}
    if primary not in placements or len(sources) > 1 or len(source_devices) != 1:
        issue("invalidPowerSupplyCount", f"Expected one independent 24 V source; found {sorted(source_devices)}.",
              "Set supplyId to the power supply placement and keep both DC poles on that physical device.", primary)
    if primary in placements:
        if source_device in owners:
            issue("sharedPowerSupply", f"Power source {source_device} is also assigned to {owners[source_device]}.",
                  "Combine the branches of the same physical source on its own distribution page.", source_device)
        owners[source_device] = name
        source_record = devices.get(source_device, placements[primary])
        voltage = next((source_record[key] for key in ("outputVoltageV", "outputVoltage", "dcOutputVoltage")
                        if source_record.get(key) is not None), None)
        volts = re.fullmatch(r"\s*(\d+(?:\.\d+)?)\s*(?:V(?:DC)?|V\s+DC)?\s*", str(voltage), re.I)
        if volts and float(volts[1]) != 24:
            issue("invalidPowerSupplyVoltage", f"Source {source_device} specifies {volts[1]} V output on a 24 V page.",
                  "Use the independent 24 V DC source and verify its rated output.", source_device)
        if not _physical_source(source_record) and not _known_placeholder(source_record):
            issue("placeholderPowerSource", f"Power source {source_device} has no identifiable part or device type.",
                  "Identify the real supply or reference its upstream interruption point.", source_device)

    graph = defaultdict(set)

    def connect(a, b):
        if a is not None and b is not None:
            graph[a].add(b)
            graph[b].add(a)

    def pin(ref):
        return _power_pin(ref, placements)

    for route in objects(page.get("wireRoutes")):
        connect(pin(route.get("from")), pin(route.get("to")))

    topology = page.get("powerTopology") if isinstance(page.get("powerTopology"), dict) else {}
    distribution = page.get("distribution") if isinstance(page.get("distribution"), dict) else {}
    auto = str(page.get("layoutMode", "explicit")).lower() == "auto"
    branches = objects(page.get("branches"))
    return_pins, plus_pins = set(), set()
    for key, result, aliases in (("sourcePositive", plus_pins, {"+", "+V", "V+", "+24V", "24V", "L+"}),
                                 ("sourceReturn", return_pins, {"-", "-V", "V-", "0V", "L-", "M", "COM"})):
        specified = pin(topology.get(key))
        if specified and physical_id(specified[0]) == source_device:
            result.add(specified)
        elif not auto:
            for ident, row in placements.items():
                if physical_id(ident) != source_device:
                    continue
                labels = set(map(str, row["pins"])) if isinstance(row.get("pins"), list) else set()
                labels.update(label for owner, label in graph if owner == ident)
                result.update((ident, label) for label in labels if label.upper().replace(" ", "") in aliases)
    if not plus_pins or not return_pins or plus_pins & return_pins:
        issue("invalidPowerSourcePoles", "The two DC output poles do not resolve to distinct pins of the designated supply.",
              "Identify +24 V and 0 V on the same device with verified pin names.", source_device)

    protection = topology.get("positiveProtection") if isinstance(topology.get("positiveProtection"), dict) else {}
    inlet = pin(protection.get("input"))
    outlet = pin(protection.get("output"))
    declared_protector = (inlet and outlet and inlet[0] == outlet[0] and inlet != outlet
                          and physical_id(inlet[0]) != source_device)
    if auto and declared_protector:
        for source in plus_pins:
            connect(source, inlet)

    if distribution or auto:
        feed = {"positive": outlet if auto and declared_protector else pin(distribution.get("positiveFeed")),
                "return": next(iter(return_pins), None) if auto else pin(distribution.get("returnFeed"))}
    else:
        feed = {}
    active_branches = []
    for branch in branches:
        poles = {}
        for side in ("positive", "return"):
            endpoint = pin({"id": branch.get(side), "pin": branch.get(side + "Pin"),
                            "pinIndex": branch.get(side + "PinIndex")})
            poles[side] = endpoint
            connect(feed.get(side), endpoint)
        if branch.get("spare") is not True:
            active_branches.append((branch, poles))
    if not branches:
        issue("incompletePowerBranch", "The source has no documented distribution branches.",
              "Declare physical paired branch endpoints or identify the physical spare terminals.", source_device)

    positive_net = _connected_pins(graph, plus_pins)
    return_net = _connected_pins(graph, return_pins)
    protected_outputs = set()
    for ident, row in placements.items():
        if physical_id(ident) == source_device or not _is_protector(row, devices.get(physical_id(ident), {})):
            continue
        inputs = {node for node in positive_net if node[0] == ident}
        if auto:
            if declared_protector and inlet in inputs and outlet not in positive_net:
                protected_outputs.add(outlet)
        elif inputs:
            protected_outputs.update(node for node in graph if node[0] == ident and node not in positive_net)
    if not protected_outputs:
        issue("missingPositiveProtection", "No series protection between the positive source and branch distribution.",
              "Route +24 V through distinct input and output pins of a fuse or breaker before branching.", source_device)
    if primary in placements and not any(n in graph for n in plus_pins | return_pins):
        issue("isolatedPowerSource", f"Power source {source_device} has no connected supply path.",
              "Connect the physical source to its upstream feed and protected branch circuits.", source_device)

    protected_net = _connected_pins(graph, protected_outputs)
    for branch, poles in active_branches:
        pos, ret = poles["positive"], poles["return"]
        # Keep branch diagnostics meaningful even when the whole page is missing a protector.
        reachable_plus = protected_net if protected_outputs else positive_net
        if (pos not in reachable_plus or ret not in return_net or pos == ret or pos in return_net
                or ret in positive_net or (protected_outputs and pos in positive_net)):
            label = str(branch.get("number", branch.get("id", "?")))
            issue("incompletePowerBranch", f"Branch {label} lacks independent source-to-load positive and return paths.",
                  "Trace the protected output and the same source's 0 V rail to the two declared branch pins.", label)


def _source_contacts(page, device):
    """Collect actual incoming connections separately from downstream DC output wires."""
    rows = {_power_id(row): row for row in objects(page.get("placements")) if _power_id(row)}
    inputs = set()
    for ident, row in rows.items():
        if str(row.get("deviceId") or ident) == device:
            for pin in row.get("pins", []) if isinstance(row.get("pins"), list) else []:
                if re.fullmatch(r"L[123]?|N|AC[12]?|VIN[+-]?|IN[+-]?", str(pin).strip(), re.I):
                    inputs.add((ident, str(pin)))
    wired = set()
    for route in objects(page.get("wireRoutes")):
        start, end = (_power_pin(route.get(key), rows) for key in ("from", "to"))
        if start and end and start[0] != end[0]:
            wired.update((start, end))
    return inputs & wired


def check_power_tree(spec, report):
    devices = {_power_id(d): d for d in objects(spec.get("devices")) if _power_id(d)}
    for ident, device in devices.items():
        if _known_placeholder(device):
            report.add("powerTree", "placeholderPowerSource", "error", f"{ident} declares a fictitious supply identifier.",
                       "Replace the placeholder with the real source device or its paired cross-page interruption.",
                       cabinet=str(device.get("cabinet") or ""), device=ident)
    owners = {}
    dedicated_sources = set()
    for page in objects(spec.get("powerPages")):
        for row in objects(page.get("placements")):
            if row.get("role") == "supply" or _power_id(row) == page.get("supplyId"):
                dedicated_sources.add(str(row.get("deviceId") or _power_id(row)))
    for kind, page in iter_pages(spec):
        if kind in ("panelPages", "doorPages", "overviewPages", "reportPages"):
            continue
        extras = {}
        for row in objects(page.get("placements")):
            ident = str(row.get("deviceId") or "")
            if ident and ident not in devices:
                report.add("powerTree", "undeclaredDeviceId", "error", f"Placement {_power_id(row)} references undeclared device {ident}.",
                           "Declare that physical device in devices or correct the placement deviceId.",
                           page=page_name(page), cabinet=str(page.get("cabinet") or ""), device=ident)
            if _known_placeholder(row) and not _known_placeholder(devices.get(ident, {})):
                report.add("powerTree", "placeholderPowerSource", "error", f"Placement {_power_id(row)} uses a fictitious power source.",
                           "Trace the real upstream supply and link its interruption point at this load.",
                           page=page_name(page), cabinet=str(page.get("cabinet") or ""), device=ident or _power_id(row))
            elif kind != "powerPages" and not _known_placeholder(devices.get(ident, {})):
                key = ident or _power_id(row)
                source_record = devices.get(ident, row)
                if (key not in dedicated_sources and (str(row.get("role", "")).lower() in {"supply", "powersource"}
                                                      or _is_supply_type(source_record))):
                    extras[key] = source_record
        for key, source_record in extras.items():
            connected_inputs = _source_contacts(page, key)
            if not _physical_source(source_record) or not connected_inputs:
                report.add("powerTree", "placeholderPowerSource", "error",
                           f"Local source {key} has no identifiable physical part/type or no upstream input path.",
                           "Show the identified supply and its real input connection or link the upstream distribution page.",
                           page=page_name(page), cabinet=str(page.get("cabinet") or ""), device=key)
        if kind == "powerPages":
            _check_distribution(page, devices, report, owners)


def check_interruptions(spec, report):
    groups = defaultdict(list)
    total = 0
    circuit_pages = set()
    devices = {_power_id(d): d for d in objects(spec.get("devices"))}

    def scan(value, page, prefix, generated_tags):
        nonlocal total
        if isinstance(value, list):
            for child in value:
                scan(child, page, prefix, generated_tags)
        elif isinstance(value, dict):
            if (str(value.get("role", "")).lower() == "interruption"
                    or str(value.get("symbol", "")).upper() in {"BP", "BPIN"}):
                total += 1
                device = devices.get(str(value.get("deviceId") or ""), {})
                tag = str(value.get("tag") or value.get("deviceTag") or value.get("name") or device.get("tag") or device.get("deviceTag")
                          or generated_tags.get(_power_id(value)) or "").strip()
                if tag:
                    full_tag = tag if tag.startswith("=") else prefix + tag.lstrip("-")
                    star = value.get("starSource") is True or value.get("isStarSource") is True
                    groups[full_tag].append((page, star))
                else:
                    report.add("interruptionPoints", "missingInterruptionTag", "error", "An interruption has no group name.",
                               "Give both ends of the same circuit the same full interruption tag.",
                               page=page_name(page), cabinet=str(page.get("cabinet") or ""), device=_power_id(value))
            for child in value.values():
                if isinstance(child, (list, dict)):
                    scan(child, page, prefix, generated_tags)

    for kind, page in iter_pages(spec):
        number = local_number(page)
        name = page_name(page)
        prefix = name.rpartition("/")[0]
        if not prefix and page.get("cabinet"):
            prefix = f"={page.get('function', '')}+{page['cabinet']}"
        if kind not in {"overviewPages", "panelPages", "doorPages", "reportPages"} and number is not None and 10 <= number <= 749:
            circuit_pages.add((prefix, name.rsplit("/", 1)[-1]))
        generated_tags = {}
        if kind == "powerPages" and page.get("layoutMode") == "auto":
            for branch in objects(page.get("branches")):
                group, num, segment = (page.get("group"), branch.get("number"), branch.get("segment", 0))
                if all(type(n) is int and 0 <= n <= 99 for n in (group, num, segment)) and group and num:
                    suffix = f"{group:02d}{num:02d}" + (f"{segment:02d}" if segment else "")
                    for side, potential in (("positive", "24V"), ("return", "0V")):
                        generated_tags[str(branch.get(side) or "")] = potential + suffix
        scan(page, page, prefix + "-", generated_tags)
    for key, value in spec.items():
        if key not in {"pages", "devices"} and not key.endswith("Pages") and isinstance(value, (list, dict)):
            scan(value, {}, "", {})

    if len(circuit_pages) >= 3 and not total:
        report.add("interruptionPoints", "zeroInterruptionPointsInMultiPageProject", "error",
                   f"{len(circuit_pages)} circuit pages contain no cross-page interruption endpoints.",
                   "Declare the real cross-page power and signal endpoints and match their structured tags.")
    for tag, ends in sorted(groups.items()):
        count, stars = len(ends), sum(star for _, star in ends)
        if count == 1:
            code, hint = "orphanInterruptionPoint", "Add the remote endpoint with the same full tag or correct its structure."
        elif count == 2 and stars:
            code, hint = "unexpectedPairStarSource", "Clear the star-source flag on both ends of a point-to-point connection."
        elif count >= 3 and stars != 1:
            code, hint = "invalidInterruptionStarSourceCount", "Choose exactly one physical feed as the star source."
        else:
            continue
        location = ends[0][0]
        report.add("interruptionPoints", code, "error", f"{tag} has {count} endpoints and {stars} star sources.",
                   hint, page=page_name(location), cabinet=str(location.get("cabinet") or ""), device=tag)


def _label(record, *keys):
    for key in keys:
        value = record.get(key)
        if isinstance(value, (str, int)) and str(value).strip():
            return str(value).strip()
    return ""


def _check_structure(record, keys, page, device, report):
    for key in keys:
        value = _label(record, key)
        if "+-" in value:
            report.add("addressesAndNaming", "malformedStructureIdentifier", "error",
                       f"{key} {value!r} contains an empty location identifier.",
                       "Insert the installation location between '+' and '-'.",
                       page=page, cabinet=_label(record, "cabinet"), device=device)


_SPARE_CHANNEL = re.compile(r"^(?:备用|预留|未接线|spare\b|reserve[d]?\b|unused\b)", re.I)


def _field_point_ids(page):
    topology = page.get("plcTopology")
    routes = objects(topology.get("routes")) if isinstance(topology, dict) else []
    return {_label(route["field"], "id"): _label(route, "pointId") for route in routes
            if isinstance(route.get("field"), dict)}


def _check_channels(page, devices, used_addresses, report):
    name = page_name(page)
    cabinet = _label(page, "cabinet")
    default_module = _label(page, "moduleId")
    station_keys = ("stationId", "plcId", "remoteStationId", "controllerId", "station")
    field_points = _field_point_ids(page)
    text_groups = defaultdict(set)
    for key in ("points", "channels", "placements"):
        for index, row in enumerate(objects(page.get(key))):
            device = _label(row, "deviceId")
            module = _label(row, "moduleId") or default_module
            address = _label(row, "address", "ioAddress", "plcAddress")
            reference = _label(row, "pointId", "plcPointId")
            if key == "placements":
                reference = reference or field_points.get(_label(row, "id"), "")
                if not (reference or address or _label(row, "channel")):
                    continue
            point = reference or _label(row, "id", "pin", "channel") or f"{key}[{index}]"
            channel = _label(row, "channel", "pin") or point
            if address:
                canonical = re.sub(r"\s+", "", address).upper().removeprefix("%")
                # If the intake omitted the station, distinct modules alone cannot establish a shared address space.
                scope = (_label(row, *station_keys) or _label(page, *station_keys)
                         or _label(devices.get(module, {}), *station_keys) or module or name)
                address_key = (scope, canonical)
                prior = used_addresses.get(address_key)
                pin = _label(row, "pin")
                save_claim = prior is None
                if prior:
                    prior_module, prior_point, prior_page, prior_table, prior_pin, was_reference = prior
                    same_point = (module, point) == (prior_module, prior_point)
                    another_view = (name, key) != (prior_page, prior_table)
                    compatible_pin = not pin or not prior_pin or prior_pin == pin
                    repeated_view = reference or was_reference or (module and another_view and compatible_pin)
                    if not (same_point and repeated_view):
                        report.add("addressesAndNaming", "duplicateIoAddress", "error",
                                   f"{scope}: {address} is assigned to {prior_page} {prior_point} and {name} {channel}.",
                                   "Assign a unique I/O address to each channel in this station.",
                                   page=name, cabinet=cabinet, device=module or device)
                    save_claim = same_point and was_reference and not reference
                if save_claim:
                    used_addresses[address_key] = (module, point, name, key, pin, bool(reference))
            if key == "placements":
                label = _label(row, "description", "functionText")
                if not label and row.get("inheritDescription", True):
                    label = _label(devices.get(device, {}), "description", "functionText", "name")
            else:
                label = _label(row, "functionText", "description")
            if (label and row.get("spare") is not True and row.get("isSpare") is not True
                    and not _SPARE_CHANNEL.match(label) and not _SPARE_CHANNEL.match(_label(row, "usage"))):
                text_groups[label].add((module, point))

    for label, channels in text_groups.items():
        if len(channels) >= 4:
            labels = ", ".join(point for _, point in sorted(channels))
            report.add("addressesAndNaming", "repeatedChannelFunctionText", "error",
                       f"{len(channels)} distinct channels repeat {label!r}: {labels}.",
                       "Name each channel by its field device, action or measured signal so EPLAN can distinguish the report rows.",
                       page=name, cabinet=cabinet, device=default_module)


def _network_records(page):
    for table in ("ipTable", "nodes", "endpointCards", "placements"):
        for index, row in enumerate(objects(page.get(table))):
            value = _label(row, "ipAddress", "ip", "address")
            if value:
                owner = _label(row, "deviceId", "id", "tag") or f"{table}[{index}]"
                interface = _label(row, "interface", "port")
                yield table, owner, interface, value, row
    for index, link in enumerate(objects(page.get("links"))):
        for end in ("source", "target"):
            value = _label(link, end + "Ip", end + "IpAddress")
            if value:
                owner = _label(link, end + "DeviceId") or f"links[{index}].{end}"
                yield "links", owner, _label(link, end + "Port"), value, {}


def _check_network(spec, report):
    owners = {}
    table_interfaces = {}
    subnets = defaultdict(set)
    for page in [spec, *objects(spec.get("networkPages"))]:
        name = page_name(page) if page is not spec else ""
        cabinet = _label(page, "cabinet")
        local_table = set()
        for table, owner, interface, value, row in _network_records(page):
            context = dict(page=name, cabinet=cabinet, device=owner)
            prefix = _label(row, "prefixLength", "subnetMask") or _label(page, "prefixLength", "subnetMask")
            try:
                parsed = ipaddress.ip_interface(value)
                if prefix:
                    from_mask = ipaddress.ip_interface(f"{parsed.ip}/{prefix}")
                    if "/" in value and from_mask.network != parsed.network:
                        raise ValueError("CIDR disagrees with prefixLength/subnetMask")
                    parsed = from_mask
            except ValueError as exc:
                report.add("addressesAndNaming", "invalidIpAddress", "error", f"Invalid IP entry {value!r}: {exc}.",
                           "Specify one valid host address and a matching IPv4/IPv6 subnet prefix.", **context)
                continue
            address, network = parsed.ip, parsed.network
            # The link may cite a physical switch port while the table names a logical interface.
            # A repeated link annotation for the same device is not a second assignment.
            previous = owners.setdefault(address, owner)
            prior_interface = table_interfaces.get((address, owner))
            assignment = (address, owner, interface)
            if (previous != owner or (table == "ipTable" and (
                    assignment in local_table or (interface and prior_interface and prior_interface != interface)))):
                report.add("addressesAndNaming", "duplicateIpAddress", "error",
                           f"IP {address} occurs more than once ({previous}, {owner}{' ' + interface if interface else ''}).",
                           "Assign a unique IP to each addressed interface and update its link annotations.", **context)
            if table == "ipTable":
                local_table.add(assignment)
                if interface:
                    table_interfaces.setdefault((address, owner), interface)
            if not prefix and "/" not in value:
                continue
            if table == "ipTable":
                group = _label(row, "networkId", "vlanId") or _label(page, "networkId", "vlanId") or name or "ipTable"
                subnets[(group, address.version)].add((network, name, cabinet))
            if address.version == 4 and network.prefixlen < 31 and address in (network.network_address, network.broadcast_address):
                report.add("addressesAndNaming", "reservedSubnetAddress", "warning",
                           f"{address} is the network or broadcast address of {network}.",
                           "Check the mask and choose a usable interface address.", **context)
    for (group, _), declarations in subnets.items():
        networks = sorted({str(net) for net, _, _ in declarations})
        if len(networks) > 1:
            _, name, cabinet = min(declarations, key=lambda item: (item[1], item[2], str(item[0])))
            report.add("addressesAndNaming", "inconsistentIpSubnet", "warning",
                       f"{group} lists multiple subnets: {', '.join(networks)}.",
                       "Verify the prefixes or identify the separate routed networks/VLANs.", page=name, cabinet=cabinet)


def check_addresses(spec, report):
    devices = {_label(device, "id"): device for device in objects(spec.get("devices"))}
    for device in objects(spec.get("devices")):
        _check_structure(device, ("tag", "deviceTag"), "", _label(device, "id"), report)
    used_addresses = {}
    for kind, page in iter_pages(spec):
        name = page_name(page)
        _check_structure(page, ("page", "pageName", "name"), name, "", report)
        for placement in objects(page.get("placements")):
            _check_structure(placement, ("tag", "deviceTag"), name, _label(placement, "deviceId", "id"), report)
        if kind in ("plcModulePages", "fieldPages"):
            _check_channels(page, devices, used_addresses, report)
    _check_network(spec, report)


_PANEL_SCALES = (2, 4, 5, 6, 8, 10)
_PANEL_TOL = 0.001  # Physical millimetres, matching the native rail fitter.


def _panel_number(value, field, *, positive=False, signed=False):
    try:
        number = float(value)
    except (TypeError, ValueError, OverflowError):
        number = math.nan
    if (isinstance(value, bool) or not math.isfinite(number) or
            (positive and number <= 0) or (not signed and number < 0)):
        raise ValueError(f"{field} has an invalid millimetre value or scale ({value!r}).")
    return number


def _panel_frame(spec, rules, page):
    """Return the physical print bounds (bottom-left origin) and native-to-paper factor."""
    frame = merge_record(rules.get("drawingFrame") or {}, spec.get("drawingFrame") or {})
    paper = frame.get("paperSizeMm") or {}
    pw = _panel_number(paper.get("width", 297), "paper width", positive=True)
    ph = _panel_number(paper.get("height", 210), "paper height", positive=True)
    box = frame.get("innerBoxMm") or {}
    measured = box.get("width") is not None and box.get("height") is not None
    project = spec.get("project") or {}
    name = (page.get("frame") or page.get("plotFrame") or frame.get("name")
            or project.get("frame") or project.get("plotFrame", ""))
    # The distributed IEC plot frame has 420 x 297 logical units. Its drawing
    # band is x=5..415, y=25..292 (the title block is below y=25).
    public_frame = Path(str(name)).stem.upper() == "STANDARD_IEC_A4_LANDSCAPE"
    factor = min(pw / 420, ph / 297) if public_frame else 1
    if measured:
        w = _panel_number(box["width"], "innerBoxMm.width", positive=True)
        h = _panel_number(box["height"], "innerBoxMm.height", positive=True)
        positioned = box.get("x") is not None and box.get("y") is not None
        left = _panel_number(box.get("x") or 0, "innerBoxMm.x")
        top = ph - _panel_number(box.get("y") or 0, "innerBoxMm.y")
        right, bottom = left + w, top - h
    elif public_frame:
        left, right, bottom, top = (n * factor for n in (5, 415, 25, 292))
        positioned = True
    else:
        left, right, bottom, top = 0, pw, 0, ph
        positioned = True
    insets = box.get("contentInsetsMm") or {}
    left += _panel_number(insets.get("left", 0), "left inset")
    right -= _panel_number(insets.get("right", 0), "right inset")
    bottom += _panel_number(insets.get("bottom", 0), "bottom inset")
    top -= _panel_number(insets.get("top", 0), "top inset")
    if right <= left or top <= bottom or right > pw + _PANEL_TOL or bottom < -_PANEL_TOL:
        raise ValueError("The configured drawing band does not fit inside the paper.")
    return (left, bottom, right, top), positioned, factor, measured or public_frame


def _check_panel_paper(page, width, height, scale, frame, emit):
    (left, bottom, right, top), positioned, factor, frame_known = frame
    auto = page.get("layoutMode") == "auto"
    has_legend = bool(page.get("embeddedForm") or page.get("legendWidthMm"))
    if has_legend and not page.get("legendWidthMm"):
        emit("panelLegendWidthMissing", "error", "The four-column form has no measured width.",
             "Set legendWidthMm to the measured form width in page units at 1:1.")
    legend_w = _panel_number(page.get("legendWidthMm", 0), "legendWidthMm") if has_legend else 0
    legend_h = _panel_number(page.get("legendHeightMm", 0), "legendHeightMm") if has_legend else 0
    margin = _panel_number(page.get("cabinetMarginMm", 0), "cabinetMarginMm")
    captions = [str(z.get("label", "")) for z in objects(page.get("zoneLabels"))]
    label_space = (4 + (max(map(len, captions)) + 2) * 1.6) if captions else 0

    def footprint(s):
        w, h, m = width / s, height / s, margin / s
        if auto:
            needed_w = w + m + label_space + max(m, legend_w + 4 if has_legend else 0)
            needed_h = h + max(m, legend_h - h) + max(m, 10 if legend_h else 0)
            # ReadPowerArea keeps at least 8 model units clear on each edge.
            frame_margin = 8 / s
            return (0, 0, (needed_w + 2 * frame_margin) * factor, (needed_h + 2 * frame_margin) * factor)
        x = _panel_number(page.get("x", 10 * s), "panel x", signed=True) / s
        y = _panel_number(page.get("y", 12 * s), "panel y", signed=True) / s
        x0, y0, x1, y1 = x, y, x + w, y + h
        if has_legend:
            # Insertion point is in frame units, measured to the legend's top-left.
            lx = _panel_number(page.get("legendX", x1 + 4), "legendX", signed=True)
            ly = _panel_number(page.get("legendY", y1), "legendY", signed=True)
            x0, x1 = min(x0, lx), max(x1, lx + legend_w)
            y0, y1 = min(y0, ly - legend_h), max(y1, ly)
        return tuple(n * factor for n in (x0, y0, x1, y1))

    def clearance(s):
        x0, y0, x1, y1 = footprint(s)
        if auto or not positioned:
            return min(right - left - (x1 - x0), top - bottom - (y1 - y0))
        return min(x0 - left, y0 - bottom, right - x1, top - y1)

    slack = clearance(scale)
    if not frame_known:
        emit("panelFrameUnmeasured", "warning",
             "Paper fit uses the A4 sheet as an upper bound because the inner drawing frame is unknown.",
             "Enter drawingFrame.innerBoxMm and title-block contentInsetsMm for the approved frame.")
    if slack < 4 or scale not in _PANEL_SCALES:
        best = next((s for s in _PANEL_SCALES if clearance(s) >= 4), None)
        if best is None:
            best = next((s for s in _PANEL_SCALES if clearance(s) >= -_PANEL_TOL), None)
        hint = (f"Use standard scale 1:{best} and verify the measured form and frame." if best else
                "Split the layout or reposition the form. Scales 1:2, 1:4, 1:5, 1:6, 1:8 and 1:10 cannot fit this footprint.")
        x0, y0, x1, y1 = footprint(scale)
        message = (f"At 1:{scale:g}, the board and legend occupy {x1-x0:g} x {y1-y0:g} mm "
                   f"in a {right-left:g} x {top-bottom:g} mm drawing band (clearance {slack:g} mm).")
        if slack < -_PANEL_TOL:
            emit("panelPaperOverflow", "error", message, hint)
        else:
            emit("panelScaleReview", "warning", message, hint)


def _check_panel_page(page, device_defs, frame, emit):
    width, height, scale = (_panel_number(page.get(k), k, positive=True) for k in ("widthMm", "heightMm", "scale"))
    auto = page.get("layoutMode") == "auto"
    gap = _panel_number(page.get("deviceGapMm", 4 if auto else 0), "deviceGapMm")
    row_gap = _panel_number(page.get("railGapMm", 24 if auto else 0), "railGapMm")
    sizes = {}
    for part in objects(page.get("placements")):
        device = str(part.get("deviceId", ""))
        dims = device_defs.get(device, {}).get("dimensionsMm") or {}
        try:
            w, h = (_panel_number(part.get(k + "Mm", dims.get(k)), f"{device}.{k}", positive=True)
                    for k in ("width", "height"))
        except ValueError as exc:
            emit("panelDimensionsMissing", "error", str(exc), "Supply the measured RT=6 outline width and height.", device)
            continue
        sizes[device] = w, h
        if not auto or "x" in part or "y" in part:
            x = _panel_number(part.get("x"), "placement x", signed=True)
            y = _panel_number(part.get("y"), "placement y", signed=True)
            if min(x, y - h/2) < -_PANEL_TOL or x + w > width + _PANEL_TOL or y + h/2 > height + _PANEL_TOL:
                emit("panelPlacementOutOfBounds", "error",
                     f"Placement spans x={x:g}..{x+w:g}, y={y-h/2:g}..{y+h/2:g} mm on a {width:g} x {height:g} mm plate.",
                     "Move the device inside the plate using the left edge for x and vertical center for y.", device)
    for zone in objects(page.get("expansionZones")):
        x, y = (_panel_number(zone.get(k), k, signed=True) for k in ("x", "y"))
        w, h = (_panel_number(zone.get(k), k, positive=True) for k in ("width", "height"))
        if min(x, y) < -_PANEL_TOL or x + w > width + _PANEL_TOL or y + h > height + _PANEL_TOL:
            emit("panelReserveOutOfBounds", "error", "The expansion rectangle extends beyond the plate.",
                 "Move the rectangle to free space on the host module's rail.", str(zone.get("deviceId", "")))

    rails = objects(page.get("rails"))
    assigned = set()
    before, after = {}, {}
    rail_keys = {str(rail.get("id", "")) for rail in rails}
    for duct in objects(page.get("wireDucts")):
        preceding, following = str(duct.get("beforeRailId", "")), str(duct.get("afterRailId", ""))
        group, key = (before, preceding) if preceding else (after, following)
        if bool(preceding) == bool(following) or key not in rail_keys or key in group:
            emit("panelWireDuctRail", "error", "A wire duct has an invalid or duplicate rail attachment.",
                 "Give the duct one beforeRailId or afterRailId on the plate.")
        group[key] = _panel_number(duct.get("heightMm", 60), "duct height", positive=True)
        if auto and group[key] < 2 * scale:
            emit("panelDuctLabelDoesNotFit", "error", f"The {group[key]:g} mm wire duct cannot fit its label at 1:{scale:g}.",
                 f"Provide at least {2 * scale:g} mm of duct height or revise the drawing scale.")
    # Follow native vertical packing. The inter-row gap and the duct occupy
    # shared space; the larger clearance wins. Native grid snapping can add height.
    caption_space = max(gap, 3 * scale) if auto else 0
    used_height = caption_space
    for index, rail in enumerate(rails):
        key = str(rail.get("id", ""))
        ids = [str(i) for i in rail.get("deviceIds", [])]
        if not ids or set(ids) - sizes.keys() or assigned.intersection(ids) or len(set(ids)) != len(ids):
            emit("panelRailAssignment", "error", f"Rail {key} has an empty, unknown or repeated placement.",
                 "Assign each measured placement ID to one physical rail.")
        assigned.update(ids)
        row_width = sum(sizes[i][0] for i in ids if i in sizes) + max(0, len(ids)-1) * gap
        for reserve in objects(rail.get("reserves")):
            if reserve.get("afterDeviceId") not in ids:
                emit("panelReserveAnchor", "error", f"Rail {key} has a reserve without a matching device.",
                     "Set afterDeviceId to a device on the same rail.")
            row_width += gap + _panel_number(reserve.get("widthMm"), "reserve width", positive=True)
        needed = row_width + (2 * gap if auto else 0)
        if needed > width + _PANEL_TOL:
            emit("panelRailWidthExceeded", "error", f"Rail {key} needs {needed:g} mm including gaps and reserves; plate width is {width:g} mm.",
                 "Move devices to a separately specified rail, or increase the measured plate width.")
        elif width - needed <= max(1, width * .02):
            emit("panelRailWidthTight", "warning", f"Rail {key} leaves {width-needed:g} mm after devices, reserves and specified gaps.",
                 "Check the measured end stops, earth bar and assembly tolerance before freezing this rail.")
        if key in before:
            used_height += before[key] + caption_space
        used_height += max((sizes[i][1] for i in ids if i in sizes), default=0)
        next_gap = row_gap if index < len(rails)-1 else 0
        if key in after:
            duct_clearance = max(gap, 4 * scale if page.get("alternateLegendSide") and auto else 0)
            next_gap = max(next_gap, duct_clearance + after[key] + (caption_space if index < len(rails)-1 else 0))
        used_height += next_gap
    if auto and assigned != set(sizes):
        emit("panelRailAssignment", "error", "Some measured placements have no rail assignment.",
             "List every placement in rails[].deviceIds exactly once.")
    if rails:
        used_height += gap if auto and str(rails[-1].get("id", "")) not in after else 0
        if used_height > height + _PANEL_TOL:
            emit("panelHeightExceeded", "error",
                 f"Rail heights, wire ducts and clearances require at least {used_height:g} mm on a {height:g} mm plate.",
                 "Split equipment across plates or revise the physical rail and wire-duct arrangement.")
    _check_panel_paper(page, width, height, scale, frame, emit)


def check_panel_space(spec, rules, report):
    devices = {str(d.get("id", "")): d for d in objects(spec.get("devices"))}
    for page in objects(spec.get("panelPages")):
        def emit(code, severity, message, hint, device=""):
            report.add("panelSpaceMath", code, severity, message, hint,
                       page=page_name(page), cabinet=str(page.get("cabinet", "")), device=device)
        try:
            _check_panel_page(page, devices, _panel_frame(spec, rules, page), emit)
        except ValueError as exc:
            emit("panelInvalidGeometry", "error", str(exc), "Supply finite measured dimensions, coordinates and a positive scale.")


def evaluate(spec, rules, overrides=None):
    report = Report()
    page_count = sum(1 for _ in iter_pages(spec))
    for key, rows in spec.items():
        if key in {"devices", "pages"} or key.endswith("Pages"):
            if not isinstance(rows, list) or len(objects(rows)) != len(rows):
                report.add("input", "invalidBlueprintCollection", "error", f"{key} must be an array of objects.",
                           "Use one JSON object per device or sheet in its respective array.")
    if not page_count:
        report.add("pageBands", "missingBlueprintPages", "error", "The specification contains no pages.",
                   "Add the planned drawing pages to the appropriate page collections.")
    spec = resolve_page_names(spec)
    limits, purposes = {}, {}
    apply_bands(rules["pageBands"], limits, purposes)
    if overrides and "pageBands" in overrides:
        apply_bands(overrides["pageBands"], limits, purposes)
    check_page_bands(spec, limits, report)
    check_power_tree(spec, report)
    check_interruptions(spec, report)
    check_addresses(spec, report)
    check_panel_space(spec, merge_record(rules, overrides or {}), report)
    return report.result(page_count)


def main(argv=None):
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--spec", required=True, type=Path, help="Project specification JSON")
    parser.add_argument("--rules", type=Path, default=DEFAULT_RULES, help="Drawing rules JSON")
    parser.add_argument("--overrides", type=Path, help="Project overrides (default: beside the spec, if present)")
    parser.add_argument("--output", type=Path, help="Also save the JSON report to this path")
    args = parser.parse_args(argv)
    overrides = args.overrides
    if overrides is None:
        candidate = args.spec.with_name("project-standard-overrides.json")
        overrides = candidate if candidate.is_file() else None
    if args.output and any(args.output.resolve() == path.resolve() for path in (args.spec, args.rules, overrides) if path):
        parser.error("--output must differ from the spec, rules and overrides paths")
    try:
        result = evaluate(read_object(args.spec), read_object(args.rules), read_object(overrides) if overrides else {})
    except (OSError, ValueError, TypeError, AttributeError, KeyError) as exc:
        report = Report()
        report.add("input", "invalidBlueprintInput", "error", f"Unable to read the blueprint or its rules: {exc}",
                   "Check the JSON file, field types and page band definitions.")
        result = report.result(0)
    serialized = json.dumps(result, ensure_ascii=False, indent=2)
    if args.output:
        try:
            write_report(args.output, serialized + "\n")
        except OSError as exc:
            print(f"Cannot save the blueprint report: {exc}", file=sys.stderr)
            print(serialized)
            return 2
    print(serialized)
    return 0 if result["passed"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
