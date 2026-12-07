"""Check a project specification before opening EPLAN, using only the standard library."""

from __future__ import annotations

import argparse
from collections import defaultdict
import difflib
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
ALLOWED_DC_VOLTAGES = {12.0, 24.0, 48.0, 110.0}
# Synchronized with EplanSchematicDsl.ProjectOrchestrator.cs (AllowedTopLevelKeys)
ALLOWED_TOP_LEVEL_KEYS = (
    "schemaVersion",
    "project",
    "metadata",
    "notes",
    "unresolvedItems",
    "hydrate",
    "overview",
    "routingOverview",
    "acInlets",
    "acFeeders",
    "interCabinetFeeders",
    "dcPowerTree",
    "cabinetUtilities",
    "drives",
    "harnesses",
    "plcRacks",
    "network",
    "plcStations",
    "fieldMechanisms",
    "fieldLoops",
    "safety",
    "operatorDoors",
    "plcIpOverview",
    "panels",
    "autoPanels",
    "finish",
    "reports",
)
_ALLOWED_TOP_LEVEL_KEYS_FOLDED = {k.casefold(): k for k in ALLOWED_TOP_LEVEL_KEYS}
_TOP_LEVEL_KEY_HINTS = {
    "standardreports": "reports",
    "report": "reports",
    "heatingzones": "fieldMechanisms (with kind 'HeaterZone')",
    "heatingzone": "fieldMechanisms (with kind 'HeaterZone')",
    "panel": "panels",
    "drive": "drives",
    "operatordoor": "operatorDoors",
    "door": "operatorDoors",
    "doors": "operatorDoors",
    "plcstation": "plcStations",
    "plcrack": "plcRacks",
    "acinlet": "acInlets",
    "acfeeder": "acFeeders",
    "dcpower": "dcPowerTree",
    "dcpowertrees": "dcPowerTree",
    "fieldmechanism": "fieldMechanisms",
    "fieldloop": "fieldLoops",
    "cabinetutility": "cabinetUtilities",
    "harness": "harnesses",
    "intercabinetfeeder": "interCabinetFeeders",
}
# Synchronized with runtime/eplan-api-kit/EplanSchematicDsl.*.cs enum definitions
DECLARATIVE_ENUMS = {
    "AcInletSystem": ("SinglePhaseThreeWire", "ThreePhaseFourWire", "ThreePhaseFiveWire"),
    "AcInletLayoutStyle": ("R05BottomUp", "TopDown"),
    "PowerCombLayoutStyle": ("R05Industrial", "ClassicMirror"),
    "DriveKind": ("DirectOnLine", "Reversing", "StarDelta", "Vfd", "Servo"),
    "DrivePowerSupplyKind": ("SinglePhase", "ThreePhase", "DcBus"),
    "PinEdgeSide": ("Top", "Bottom"),
    "RackBaseUnitKind": ("None", "LightNewPotentialGroup", "DarkBridgedPotential"),
    "BackboneMedium": ("CopperEthernet", "SingleModeWdmFiber", "MultiModeFiber"),
    "SwitchPortDistribution": ("Empty", "Bilateral", "RightOnly", "LeftOnly"),
    "PlcChannelRole": ("DigitalInput", "DigitalOutput", "AnalogInput", "AnalogOutput"),
    "PlcFieldDeviceKind": (
        "CrossPageOnly", "PushButtonNO", "PushButtonNC",
        "Sensor3WirePnp", "Sensor3WireNpn", "RelayCoil",
        "SolenoidValve", "PilotLamp", "AnalogTransmitter",
    ),
    "AnalogSignalKind": (
        "TwoWire4To20mA", "FourWire4To20mA", "Voltage0To10V",
        "RtdPt100ThreeWire", "AnalogOutput4To20mA",
    ),
    "FieldMechanismKind": ("DoubleCoilCylinder", "SingleCoilValve", "SensorCluster", "HeaterZone"),
    "FieldLoopKind": (
        "SingleSolenoidValve", "DualCoilCylinder", "Sensor3Wire",
        "ButtonOrLimit", "RelayCoil", "AlarmOrIndicator",
    ),
    "FieldOutputSide": ("HighSide", "LowSide"),
    "SensorOutput": ("Pnp", "Npn"),
    "ButtonDiContact": ("PushButton", "Selector", "DoorSwitch", "EmergencyStop", "EmergencyStopAuxiliary"),
    "SafetyControllerKind": ("SafetyRelay", "SafetyPlcModule"),
    "OperatorDeviceKind": (
        "HmiPanel", "StackLight", "PushButtonNO", "PushButtonNC",
        "IlluminatedButton", "SelectorSwitch", "EmergencyStop",
        "PilotLamp", "PanelMeter",
    ),
    "DoorCutoutShape": ("Circular", "Rectangular", "None"),
    "InterCabinetFeedKind": ("Power", "Control", "Network"),
    "RoutingPathKind": ("Power", "ControlOrFiber"),
    "RoutingLegendLineKind": ("None", "PowerLine", "ControlDashedLine", "CabinetBox", "FieldBox", "EquipmentBox"),
}
DECLARATIVE_SECTIONS = (
    "overview",
    "routingOverview",
    "acInlets",
    "acFeeders",
    "interCabinetFeeders",
    "dcPowerTree",
    "cabinetUtilities",
    "drives",
    "harnesses",
    "plcRacks",
    "network",
    "plcStations",
    "fieldMechanisms",
    "fieldLoops",
    "safety",
    "operatorDoors",
    "plcIpOverview",
    "panels",
    "autoPanels",
    "finish",
    "reports",
    "hydrate",
)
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
    return bool(re.search(r"power[-_ ]?supply|(?:12|24|48|110)\s*v(?:dc)?\s*supply|dc\s*supply|\bpsu\b|电源", kind, re.I))


def _is_protector(row, device):
    if re.fullmatch(r"F[ABCU]\d*|QF\d*|QA\d*|CB\d*", str(row.get("symbol", "")), re.I):
        return True
    description = " ".join(str(item.get(key) or "") for item in (row, device)
                           for key in ("type", "partType", "deviceType", "category", "role", "tag", "name"))
    return bool(re.search(r"breaker|fuse|protect|断路器|熔断器|保护|(?:^|[\s\-+=\d])(?:QF|FU|FA|FB|FC|QA|CB)\d", description, re.I))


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
        expected_v_raw = next((page[key] for key in ("nominalVoltageV", "dcVoltageV", "voltageV")
                               if page.get(key) is not None), None)
        expected_match = (re.fullmatch(r"\s*(\d+(?:\.\d+)?)\s*(?:V(?:DC)?|V\s+DC)?\s*", str(expected_v_raw), re.I)
                          if expected_v_raw is not None else None)
        if volts:
            rated_v = float(volts[1])
            if expected_match and rated_v != float(expected_match[1]):
                issue("invalidPowerSupplyVoltage",
                      f"Source {source_device} specifies {volts[1]} V output on a {expected_match[1]} V DC page.",
                      "Align the power supply rated output voltage with the page nominal DC voltage.", source_device)
            elif not expected_match and rated_v not in ALLOWED_DC_VOLTAGES:
                issue("invalidPowerSupplyVoltage",
                      f"Source {source_device} specifies {volts[1]} V output; supported DC control voltages are 12/24/48/110 V.",
                      "Use a standard DC control supply (12/24/48/110 V DC) and verify its rated output.", source_device)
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
    for key, result, aliases in (("sourcePositive", plus_pins, {"+", "+V", "V+", "+12V", "12V", "+24V", "24V", "+48V", "48V", "+110V", "110V", "L+", "DC+", "OUT+"}),
                                 ("sourceReturn", return_pins, {"-", "-V", "V-", "0V", "L-", "M", "COM", "DC-", "OUT-", "GND"})):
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


def _index_devices(spec, report=None):
    """Build device index by ID without silently overwriting duplicates."""
    devices = {}
    reported = set()
    for device in objects(spec.get("devices")):
        ident = _power_id(device)
        if not ident:
            continue
        norm = ident.casefold()
        if ident in devices or norm in {k.casefold() for k in devices}:
            if report is not None and norm not in reported:
                reported.add(norm)
                report.add(
                    "addressesAndNaming",
                    "duplicateDeviceId",
                    "error",
                    f"Device id {ident!r} is declared more than once in devices[].",
                    "Assign a unique id to each physical device record in devices[].",
                    cabinet=_label(device, "cabinet"),
                    device=ident,
                )
            continue
        devices[ident] = device
    return devices


def check_power_tree(spec, report, devices=None):
    devices = devices if devices is not None else _index_devices(spec)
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
_DI_ONLY_PART_RE = re.compile(r"(?<![A-Za-z0-9])(?:6ES7\s*131|6ES7\s*221|6ES7\s*321|6ES7\s*521|6ES7\s*288-2DE)", re.I)
_DO_ONLY_PART_RE = re.compile(r"(?<![A-Za-z0-9])(?:6ES7\s*132|6ES7\s*222|6ES7\s*322|6ES7\s*522|6ES7\s*288-2DR|6ES7\s*288-2QT)", re.I)
_DI_TEXT_RE = re.compile(r"(?:(?<![A-Za-z])(?:F-)?DI\s*\d+|数字量输入|digital\s+inputs?\b)", re.I)
_DO_TEXT_RE = re.compile(r"(?:(?<![A-Za-z])(?:F-)?D[OQ]\s*\d+|数字量输出|digital\s+outputs?\b)", re.I)
_MIXED_IO_HINT_RE = re.compile(r"(?:(?<![A-Za-z])(?:CPU|DT\d+|DI\s*/\s*D[OQ]|DI\d+\s*/\s*D[OQ]\d+|AI\s*/\s*A[OQ])(?![A-Za-z]))", re.I)
_INPUT_ADDR_RE = re.compile(r"^%?(?:[IE][XBWD]?|DI)\d+(?:\.\d+)?$", re.I)
_OUTPUT_ADDR_RE = re.compile(r"^%?(?:[QA][XBWD]?|DO|DQ)\d+(?:\.\d+)?$", re.I)


def _normalize_channel_io_role(raw_role):
    token = re.sub(r"[\s_\-]+", "", str(raw_role or "")).upper()
    if token in {"DI", "FDI", "DIGITALINPUT", "SAFETYINPUT", "HSC"}:
        return "DI"
    if token in {"DO", "DQ", "FDO", "FDQ", "DIGITALOUTPUT", "SAFETYOUTPUT"}:
        return "DO"
    return None


def _address_io_direction(address):
    cleaned = re.sub(r"\s+", "", str(address or ""))
    if not cleaned:
        return None
    if _INPUT_ADDR_RE.fullmatch(cleaned):
        return "DI"
    if _OUTPUT_ADDR_RE.fullmatch(cleaned):
        return "DO"
    return None


def _module_io_capability(*texts):
    combined = " ".join(str(t).strip() for t in texts if t)
    if not combined:
        return None
    has_di_part = bool(_DI_ONLY_PART_RE.search(combined))
    has_do_part = bool(_DO_ONLY_PART_RE.search(combined))
    if has_di_part and not has_do_part:
        return "DI"
    if has_do_part and not has_di_part:
        return "DO"
    if _MIXED_IO_HINT_RE.search(combined):
        return None
    has_di = bool(_DI_TEXT_RE.search(combined))
    has_do = bool(_DO_TEXT_RE.search(combined))
    if has_di and not has_do:
        return "DI"
    if has_do and not has_di:
        return "DO"
    return None


def _check_channel_role_mismatch(role_raw, address, module_cap, *, page, cabinet, device, channel, report):
    role_dir = _normalize_channel_io_role(role_raw)
    if not role_dir:
        return
    reasons = []
    addr_dir = _address_io_direction(address)
    if addr_dir and addr_dir != role_dir:
        reasons.append(f"address {address!r} belongs to {addr_dir} space")
    if module_cap and module_cap != role_dir:
        reasons.append(f"module is {module_cap}-only")
    if reasons:
        report.add(
            "addressesAndNaming",
            "plcIoRoleMismatch",
            "error",
            f"Channel {channel} declares role {role_raw!r} ({role_dir}), which conflicts because {' and '.join(reasons)}.",
            "Fix the channel role, I/O address, or target PLC module (or set allowRoleMismatch: true if intentionally overridden).",
            page=page,
            cabinet=cabinet,
            device=device,
        )


def _extract_page_structure(page_str):
    """Extract (plant, location) from '=PLANT+LOC/page' if present."""
    head = str(page_str or "").rpartition("/")[0]
    if not head:
        return "", ""
    plant, loc = "", ""
    if "+" in head:
        left, loc = head.split("+", 1)
        plant = left.lstrip("=")
    elif head.startswith("="):
        plant = head.lstrip("=")
    return plant.strip(), loc.strip()


def _canonical_device_tag(raw_tag, plant="", location=""):
    tag = str(raw_tag or "").strip()
    if not tag:
        return ""
    clean_plant = str(plant or "").strip().lstrip("=")
    clean_loc = str(location or "").strip().lstrip("+")
    if tag.startswith("="):
        return tag.upper()
    if tag.startswith("+"):
        return f"={clean_plant}{tag}".upper() if clean_plant else tag.upper()
    body = tag.lstrip("-")
    if clean_plant and clean_loc:
        return f"={clean_plant}+{clean_loc}-{body}".upper()
    if clean_loc:
        return f"+{clean_loc}-{body}".upper()
    return body.upper()


def _record_tag_part(bindings, conflicts_seen, raw_tag, raw_part, *, plant="", location="", page="", report=None):
    tag = str(raw_tag or "").strip()
    part = str(raw_part or "").strip()
    if not tag or not part:
        return
    canon = _canonical_device_tag(tag, plant=plant, location=location)
    if not canon:
        return
    part_norm = part.casefold()
    existing = bindings.get(canon)
    if existing is None:
        bindings[canon] = (part, page, tag)
        return
    prior_part, prior_page, prior_tag = existing
    if prior_part.casefold() != part_norm:
        conflict_key = (canon, prior_part.casefold(), part_norm)
        if conflict_key not in conflicts_seen:
            conflicts_seen.add(conflict_key)
            if report is not None:
                where_a = prior_page or "devices[]"
                where_b = page or "blueprint"
                report.add(
                    "addressesAndNaming",
                    "duplicateTagConflictingPart",
                    "error",
                    f"Device tag {tag} ({canon}) is bound to conflicting part numbers: {prior_part!r} ({where_a}) vs {part!r} ({where_b}).",
                    "Use one unique device tag per distinct physical component, or unify the part number across representations of the same device.",
                    page=page,
                    cabinet=location,
                    device=tag,
                )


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
            if not (row.get("allowRoleMismatch") is True or row.get("allowIoRoleMismatch") is True
                    or page.get("allowRoleMismatch") is True or page.get("allowIoRoleMismatch") is True):
                mod_rec = devices.get(module, {})
                mod_cap = _module_io_capability(
                    _label(mod_rec, "partNumber", "partNr", "orderNumber", "model", "type", "moduleType", "description", "name"),
                    _label(row, "modulePartNumber", "moduleType"),
                    _label(page, "title", "moduleType", "partNumber"),
                )
                role_raw = _label(row, "role", "direction")
                if role_raw:
                    _check_channel_role_mismatch(
                        role_raw,
                        address,
                        mod_cap,
                        page=name,
                        cabinet=cabinet,
                        device=module or device,
                        channel=channel,
                        report=report,
                    )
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
        ip_keys = ("ipAddress", "ip", "address") if table == "ipTable" else ("ipAddress", "ip")
        for index, row in enumerate(objects(page.get(table))):
            value = _label(row, *ip_keys)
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


def check_addresses(spec, report, devices=None):
    devices = devices if devices is not None else _index_devices(spec)
    project = spec.get("project") if isinstance(spec.get("project"), dict) else {}
    default_plant = _label(project, "plant", "function", "functionId")
    if not default_plant:
        page_plants = {p for _, pg in iter_pages(spec) if (p := _extract_page_structure(page_name(pg))[0])}
        if len(page_plants) == 1:
            default_plant = next(iter(page_plants))
    tag_bindings = {}
    tag_conflicts = set()
    for device in objects(spec.get("devices")):
        _check_structure(device, ("tag", "deviceTag"), "", _label(device, "id"), report)
        dev_tag = _label(device, "tag", "deviceTag")
        dev_part = _label(device, "partNumber", "partNr", "orderNumber")
        dev_plant = _label(device, "function", "functionId", "plant") or default_plant
        dev_loc = _label(device, "cabinet", "location")
        _record_tag_part(tag_bindings, tag_conflicts, dev_tag, dev_part,
                         plant=dev_plant, location=dev_loc, page="devices[]", report=report)
    used_addresses = {}
    for kind, page in iter_pages(spec):
        name = page_name(page)
        page_plant, page_loc = _extract_page_structure(name)
        eff_plant = page_plant or _label(page, "function", "functionId", "plant") or default_plant
        eff_loc = page_loc or _label(page, "cabinet", "location")
        _check_structure(page, ("page", "pageName", "name"), name, "", report)
        for placement in objects(page.get("placements")):
            _check_structure(placement, ("tag", "deviceTag"), name, _label(placement, "deviceId", "id"), report)
            dev_ref = devices.get(_label(placement, "deviceId"), {})
            p_tag = _label(placement, "tag", "deviceTag") or _label(dev_ref, "tag", "deviceTag")
            p_part = _label(placement, "partNumber", "partNr", "orderNumber")
            _record_tag_part(tag_bindings, tag_conflicts, p_tag, p_part,
                             plant=eff_plant, location=eff_loc, page=name, report=report)
        if kind in ("plcModulePages", "fieldPages"):
            _check_channels(page, devices, used_addresses, report)
    _check_network(spec, report)


_PANEL_SCALES = (1, 2, 3, 4, 5, 6, 8, 10, 12, 15, 20)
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


def _parse_logical_size(raw):
    if isinstance(raw, dict):
        w = raw.get("width", raw.get("widthMm"))
        h = raw.get("height", raw.get("heightMm"))
        if w is not None and h is not None:
            return _panel_number(w, "logicalSizeMm.width", positive=True), _panel_number(h, "logicalSizeMm.height", positive=True)
    elif isinstance(raw, (list, tuple)) and len(raw) == 2:
        return _panel_number(raw[0], "logicalSizeMm[0]", positive=True), _panel_number(raw[1], "logicalSizeMm[1]", positive=True)
    return None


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
    logical_raw = next(
        (candidate for candidate in (
            page.get("logicalSizeMm"), page.get("frameLogicalSizeMm"),
            frame.get("logicalSizeMm"), frame.get("frameLogicalSizeMm"),
            project.get("logicalSizeMm"), project.get("frameLogicalSizeMm"),
        ) if candidate is not None),
        None,
    )
    logical_size = _parse_logical_size(logical_raw)
    # The distributed IEC plot frame has 420 x 297 logical units. Its drawing
    # band is x=5..415, y=25..292 (the title block is below y=25).
    public_frame = Path(str(name)).stem.upper() == "STANDARD_IEC_A4_LANDSCAPE"
    if logical_size is not None:
        factor = min(pw / logical_size[0], ph / logical_size[1])
    elif public_frame:
        factor = min(pw / 420, ph / 297)
    else:
        factor = 1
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
        scale_list = ", ".join(f"1:{s}" for s in _PANEL_SCALES)
        hint = (f"Use standard scale 1:{best} and verify the measured form and frame." if best else
                f"Split the layout or reposition the form. Scales {scale_list} cannot fit this footprint.")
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


_DOOR_GEOMETRY_KEYS = {
    "widthMm", "heightMm", "doorWidthMm", "doorHeightMm", "scale",
    "placements", "rails", "wireDucts", "expansionZones", "layoutMode",
}


def check_panel_space(spec, rules, report, devices=None):
    devices = devices if devices is not None else _index_devices(spec)
    known_form_widths = {}
    for kind in ("panelPages", "doorPages"):
        for page in objects(spec.get(kind)):
            form = str(page.get("embeddedForm") or "").strip().casefold()
            if form and page.get("legendWidthMm") and form not in known_form_widths:
                known_form_widths[form] = page["legendWidthMm"]
    for kind in ("panelPages", "doorPages"):
        for page in objects(spec.get(kind)):
            if kind == "doorPages" and not (_DOOR_GEOMETRY_KEYS & set(page.keys())):
                continue
            check_page = page
            if kind == "doorPages":
                check_page = dict(page)
                if "widthMm" not in check_page and "doorWidthMm" in check_page:
                    check_page["widthMm"] = check_page["doorWidthMm"]
                if "heightMm" not in check_page and "doorHeightMm" in check_page:
                    check_page["heightMm"] = check_page["doorHeightMm"]
                form = str(check_page.get("embeddedForm") or "").strip().casefold()
                if form and not check_page.get("legendWidthMm") and form in known_form_widths:
                    check_page["legendWidthMm"] = known_form_widths[form]

            def emit(code, severity, message, hint, device="", _page=page):
                report.add("panelSpaceMath", code, severity, message, hint,
                           page=page_name(_page), cabinet=str(_page.get("cabinet", "")), device=device)
            try:
                _check_panel_page(check_page, devices, _panel_frame(spec, rules, check_page), emit)
            except ValueError as exc:
                emit("panelInvalidGeometry", "error", str(exc), "Supply finite measured dimensions, coordinates and a positive scale.")


def _as_dict_list(value):
    if isinstance(value, dict):
        return [value] if value.get("enabled", True) is not False else []
    if isinstance(value, list):
        return [item for item in value if isinstance(item, dict) and item.get("enabled", True) is not False]
    return []


def _is_declarative_blueprint(spec):
    if any(k == "pages" or k.endswith("Pages") for k in spec):
        return False
    if any(spec.get(k) is not None for k in DECLARATIVE_SECTIONS):
        return True
    project = spec.get("project")
    return isinstance(project, dict) and bool(str(project.get("plant") or "").strip())


def _count_needs_user_decision_rows(payload):
    if isinstance(payload, list):
        rows = payload
        summary_count = 0
    elif isinstance(payload, dict):
        summary = payload.get("summary") if isinstance(payload.get("summary"), dict) else {}
        summary_count = 0
        for container in (summary, payload):
            for key in ("needsUserDecision", "needsUserDecisionCount"):
                val = container.get(key)
                if isinstance(val, int) and not isinstance(val, bool) and val > summary_count:
                    summary_count = val
        rows = None
        for key in ("items", "results", "parts"):
            if isinstance(payload.get(key), list):
                rows = payload[key]
                break
        rows = rows or []
    else:
        return 0, []

    flagged = []
    for row in rows:
        if not isinstance(row, dict):
            continue
        src = str(row.get("source") or "").strip().casefold()
        status = str(row.get("status") or "").strip().casefold()
        if row.get("requiresUserDecision") is True or src == "needs_user_decision" or status == "needs_user_decision":
            part = _label(row, "partNumber", "partNr", "orderNumber", "query", "requestedModel") or "unknown"
            flagged.append(part)
    return max(summary_count, len(flagged)), flagged


def check_part_readiness(spec, overrides, report, *, base_dir=None):
    project = spec.get("project") if isinstance(spec.get("project"), dict) else {}
    hydrate = spec.get("hydrate") if isinstance(spec.get("hydrate"), dict) else {}
    allow_procedural = bool(
        project.get("allowProceduralFallback") is True
        or spec.get("allowProceduralFallback") is True
        or (overrides or {}).get("allowProceduralFallback") is True
    )
    if allow_procedural:
        return

    unresolved = spec.get("unresolvedItems")
    if isinstance(unresolved, list) and len(unresolved) > 0:
        sample = []
        for item in unresolved[:5]:
            if isinstance(item, dict):
                sample.append(_label(item, "subject", "item", "code", "reason") or "item")
            else:
                sample.append(str(item))
        report.add(
            "partReadiness",
            "unresolvedUserDecisionParts",
            "error",
            f"Blueprint contains {len(unresolved)} unresolved item(s) ({', '.join(sample)}) while allowProceduralFallback is false.",
            "Resolve all unresolvedItems (confirm part models, macros, and pin evidence) or explicitly authorize procedural fallback with user approval.",
        )

    inline_needs = []
    for container in (project, hydrate):
        for art in objects(container.get("articles")):
            src = str(art.get("source") or "").strip().casefold()
            status = str(art.get("status") or "").strip().casefold()
            if art.get("requiresUserDecision") is True or src == "needs_user_decision" or status == "needs_user_decision":
                inline_needs.append(_label(art, "partNumber", "partNr", "orderNumber") or "unknown")
    if inline_needs:
        report.add(
            "partReadiness",
            "unresolvedUserDecisionParts",
            "error",
            f"{len(inline_needs)} inline article(s) require user decision ({', '.join(inline_needs[:5])}) while allowProceduralFallback is false.",
            "Provide verified official macros, swap to in-stock models, or get explicit user authorization before enabling procedural fallback.",
            device=inline_needs[0],
        )

    seen_paths = set()
    for raw_ref in (project.get("resolvedPartsPath"), hydrate.get("resolvedPartsPath"), spec.get("resolvedPartsPath")):
        ref = str(raw_ref or "").strip()
        if not ref:
            continue
        candidate = Path(ref)
        if not candidate.is_absolute() and base_dir is not None:
            candidate = Path(base_dir) / candidate
        norm_key = str(candidate.resolve()) if candidate.exists() else str(candidate)
        if norm_key in seen_paths:
            continue
        seen_paths.add(norm_key)
        if not candidate.is_file():
            continue
        try:
            payload = json.loads(candidate.read_text(encoding="utf-8-sig"))
        except (OSError, ValueError):
            continue
        count, parts = _count_needs_user_decision_rows(payload)
        if count > 0:
            detail = f" ({', '.join(parts[:5])})" if parts else ""
            report.add(
                "partReadiness",
                "unresolvedUserDecisionParts",
                "error",
                f"Referenced resolvedPartsPath '{ref}' has {count} part(s) with needsUserDecision > 0{detail} while allowProceduralFallback is false.",
                "Resolve every needs_user_decision part with the user (official macro, model swap, or explicit authorization) before generating.",
                device=parts[0] if parts else "",
            )


def _declarative_page_label(plant, location, number):
    p = str(plant or "").strip().lstrip("=")
    loc = str(location or "").strip().lstrip("+")
    if p and loc:
        return f"={p}+{loc}/{number}"
    if loc:
        return f"+{loc}/{number}"
    return f"/{number}"


def _normalize_enum_token(value):
    return re.sub(r"[\s_\-]+", "", str(value).strip()).casefold()


def _suggest_enum_member(raw_value, valid_values):
    token = _normalize_enum_token(raw_value)
    if not token:
        return None
    by_norm = {_normalize_enum_token(v): v for v in valid_values}
    contained = [v for norm, v in by_norm.items() if norm in token or token in norm]
    if len(contained) == 1:
        return contained[0]
    close = difflib.get_close_matches(token, list(by_norm), n=1, cutoff=0.5)
    return by_norm[close[0]] if close else None


def _check_enum(raw_value, enum_name, field_path, report, *, required=False, page="", cabinet="", device=""):
    if raw_value is None:
        if not required:
            return True
    valid_values = DECLARATIVE_ENUMS[enum_name]
    valid_norms = {_normalize_enum_token(v) for v in valid_values}
    if isinstance(raw_value, str) and raw_value.strip() and _normalize_enum_token(raw_value) in valid_norms:
        return True
    suggestion = _suggest_enum_member(raw_value, valid_values) if isinstance(raw_value, str) else None
    hint_suffix = f" Did you mean {suggestion!r}?" if suggestion else ""
    report.add(
        "input",
        "invalidEnumValue",
        "error",
        f"{field_path} has invalid {enum_name} value {raw_value!r}.{hint_suffix}",
        f"Use one of the valid {enum_name} values: {', '.join(valid_values)}.",
        page=page,
        cabinet=cabinet,
        device=device,
    )
    return False


def _check_declarative_top_level_keys(spec, report):
    valid_list = ", ".join(ALLOWED_TOP_LEVEL_KEYS)
    for key in spec:
        folded = str(key).casefold()
        if folded in _ALLOWED_TOP_LEVEL_KEYS_FOLDED:
            continue
        suggestion = _TOP_LEVEL_KEY_HINTS.get(folded)
        if suggestion is None:
            close = difflib.get_close_matches(folded, list(_ALLOWED_TOP_LEVEL_KEYS_FOLDED), n=1, cutoff=0.6)
            if close:
                suggestion = _ALLOWED_TOP_LEVEL_KEYS_FOLDED[close[0]]
        if suggestion:
            did_you_mean = (
                f" Did you mean {suggestion}?" if "(" in suggestion else f" Did you mean {suggestion!r}?"
            )
            repair = f"Replace {key!r} with {suggestion if '(' in suggestion else repr(suggestion)}. Valid top-level keys: {valid_list}."
        else:
            did_you_mean = ""
            repair = f"Remove {key!r} or use a supported top-level key: {valid_list}."
        report.add(
            "input",
            "unknownTopLevelKey",
            "error",
            f"Unknown top-level blueprint section {key!r}.{did_you_mean}",
            repair,
        )


def _evaluate_declarative_blueprint(spec, rules, overrides, limits, report, *, base_dir=None):
    _check_declarative_top_level_keys(spec, report)
    project = spec.get("project") if isinstance(spec.get("project"), dict) else {}
    schema_version = spec.get("schemaVersion")
    if schema_version is not None and schema_version != 1:
        report.add("input", "invalidSchemaVersion", "error",
                   f"Unsupported blueprint schemaVersion {schema_version!r}; expected 1.",
                   "Set schemaVersion to 1.")
    plant = str(project.get("plant") or "").strip().lstrip("=")
    default_loc = str(project.get("location") or "c01").strip().lstrip("+")
    field_loc = str(project.get("fieldLocation") or "f01").strip().lstrip("+")
    if not plant or plant.upper() == "COMMON":
        report.add("addressesAndNaming", "invalidProjectPlant", "error",
                   f"project.plant {project.get('plant')!r} is missing or uses the disallowed COMMON placeholder.",
                   "Set project.plant to a real project/line designation (e.g. LINE01).")

    # Validate project geometry hints if present
    grid_mm = project.get("gridMm")
    if grid_mm is not None:
        try:
            _panel_number(grid_mm, "project.gridMm", positive=True)
        except ValueError as exc:
            report.add("input", "invalidProjectGeometry", "error", str(exc), "Set project.gridMm to a positive finite number.")

    seen_pages = {}
    planned_pages = []

    def register_page(band_kind, page_plant, page_loc, page_num, title_label):
        p = str(page_plant or plant).strip().lstrip("=")
        loc = str(page_loc or default_loc).strip().lstrip("+")
        label = _declarative_page_label(p, loc, page_num)
        planned_pages.append((band_kind, label, loc))
        if isinstance(page_num, bool) or not isinstance(page_num, int) or page_num < 1:
            report.add("pageBands", "invalidPageName", "error",
                       f"{title_label} has invalid page number {page_num!r}.",
                       "Provide a positive integer page number.", page=label, cabinet=loc)
            return label
        norm = label.casefold()
        if norm in seen_pages:
            report.add("pageBands", "duplicatePageName", "error",
                       f"Page {label} is allocated by both {seen_pages[norm]} and {title_label}.",
                       "Allocate unique non-colliding page numbers per cabinet and band.", page=label, cabinet=loc)
        else:
            seen_pages[norm] = title_label
        if band_kind and band_kind in limits:
            lo, hi = limits[band_kind]
            if page_num < lo or (hi is not None and page_num > hi):
                expected = f"{lo}–{hi}" if hi is not None else f"{lo} and above"
                report.add("pageBands", "pageNumberOutOfBand", "error",
                           f"{title_label} page {label} falls outside its configured range ({expected}).",
                           "Renumber this stage or supply the approved project pageBands override.", page=label, cabinet=loc)
        elif band_kind is None and not (1 <= page_num <= 999):
            report.add("pageBands", "pageNumberOutOfBand", "error",
                       f"{title_label} page {label} falls outside valid page numbers (1–999).",
                       "Set a valid page number within the project drawing bands.", page=label, cabinet=loc)
        return label

    tag_bindings = {}
    tag_conflicts = set()
    ip_owners = {}
    rack_slot_info = {}  # canonical/short tag -> (part, moduleType, desc)

    def bind(raw_tag, raw_part, *, loc="", page=""):
        if not raw_tag:
            return
        if "+-" in str(raw_tag):
            report.add("addressesAndNaming", "malformedStructureIdentifier", "error",
                       f"Tag {raw_tag!r} contains an empty location identifier.",
                       "Insert the installation location between '+' and '-'.", page=page, cabinet=loc, device=str(raw_tag))
        _record_tag_part(tag_bindings, tag_conflicts, raw_tag, raw_part,
                         plant=plant, location=loc or default_loc, page=page, report=report)

    def check_ip(raw_ip, owner_tag, *, loc="", page=""):
        val = str(raw_ip or "").strip()
        if not val:
            return
        owner = _canonical_device_tag(owner_tag, plant=plant, location=loc or default_loc) or str(owner_tag or page)
        try:
            parsed = ipaddress.ip_interface(val)
        except ValueError as exc:
            report.add("addressesAndNaming", "invalidIpAddress", "error",
                       f"Invalid IP entry {val!r} on {owner_tag or page}: {exc}.",
                       "Specify a valid IPv4/IPv6 host address.", page=page, cabinet=loc, device=str(owner_tag or ""))
            return
        addr = parsed.ip
        prior = ip_owners.get(addr)
        if prior is None:
            ip_owners[addr] = (owner, page)
        elif prior[0] != owner:
            report.add("addressesAndNaming", "duplicateIpAddress", "error",
                       f"IP {addr} is assigned to both {prior[0]} ({prior[1]}) and {owner} ({page}).",
                       "Assign a unique IP address to each networked device.", page=page, cabinet=loc, device=str(owner_tag or ""))

    # 1. overview / routingOverview
    for key in ("overview", "routingOverview"):
        for ov_idx, ov in enumerate(_as_dict_list(spec.get(key))):
            ov_plant = ov.get("plant") or plant
            ov_loc = ov.get("location") or default_loc
            if key == "overview":
                if ov.get("mechanicalDxfPath"):
                    register_page("overviewPages", ov_plant, ov_loc, int(ov.get("mechanicalPageNumber", 1)), "overview(mechanical)")
                register_page("overviewPages", ov_plant, ov_loc, int(ov.get("routingPageNumber", 2)), "overview(routing)")
            else:
                ov_label = register_page("overviewPages", ov_plant, ov_loc, int(ov.get("pageNumber", ov.get("startPageNumber", 2))), "routingOverview")
                for r_idx, rt in enumerate(objects(ov.get("routes"))):
                    _check_enum(rt.get("kind"), "RoutingPathKind", f"routingOverview[{ov_idx}].routes[{r_idx}].kind",
                                report, page=ov_label, cabinet=ov_loc)
                for lr_idx, lr in enumerate(objects(ov.get("legendRows"))):
                    _check_enum(lr.get("lineKind"), "RoutingLegendLineKind",
                                f"routingOverview[{ov_idx}].legendRows[{lr_idx}].lineKind",
                                report, page=ov_label, cabinet=ov_loc)

    # 2. acInlets
    for idx, item in enumerate(_as_dict_list(spec.get("acInlets"))):
        cfg = item.get("config") if isinstance(item.get("config"), dict) else item
        loc = item.get("location") or default_loc
        pnum = item.get("pageNumber", 10 + idx)
        p_label = register_page("acPowerPages", item.get("plant") or plant, loc, pnum, f"acInlets[{idx}]")
        _check_enum(cfg.get("system"), "AcInletSystem", f"acInlets[{idx}].system", report, page=p_label, cabinet=loc)
        _check_enum(cfg.get("layoutStyle"), "AcInletLayoutStyle", f"acInlets[{idx}].layoutStyle",
                    report, page=p_label, cabinet=loc)
        bind(cfg.get("upstreamTag"), cfg.get("upstreamPart"), loc=field_loc, page=p_label)
        bind(cfg.get("breakerTag"), cfg.get("breakerPart"), loc=loc, page=p_label)
        bind(cfg.get("cableTag"), cfg.get("cablePart"), loc=loc, page=p_label)
        if isinstance(cfg.get("spd"), dict):
            spd = cfg["spd"]
            bind(spd.get("tag"), spd.get("partNumber"), loc=loc, page=p_label)
            bind(spd.get("backupBreakerTag"), spd.get("backupBreakerPart"), loc=loc, page=p_label)

    # 3. acFeeders
    for idx, item in enumerate(_as_dict_list(spec.get("acFeeders"))):
        loc = item.get("location") or default_loc
        pnum = item.get("startPageCounter", item.get("startPageNumber", 11))
        p_label = register_page("acPowerPages", item.get("plant") or plant, loc, pnum, f"acFeeders[{idx}]")
        branches = objects(item.get("branches"))
        if not branches:
            report.add("powerTree", "incompletePowerBranch", "error",
                       f"acFeeders[{idx}] declares no feeder branches.",
                       "Add at least one AC feeder branch.", page=p_label, cabinet=loc)
        for br in branches:
            bind(br.get("breakerTag"), br.get("breakerPart"), loc=loc, page=p_label)

    # 3b. interCabinetFeeders
    for idx, item in enumerate(_as_dict_list(spec.get("interCabinetFeeders"))):
        loc = item.get("location") or item.get("defaultSourceCabinet") or item.get("sourceCabinet") or default_loc
        pnum = item.get("pageNumber", item.get("startPageNumber", item.get("startPageCounter", 15 + idx)))
        p_label = register_page("acPowerPages", item.get("plant") or item.get("defaultPlant") or plant, loc, pnum, f"interCabinetFeeders[{idx}]")
        feed_list = objects(item.get("feeds")) or objects(item.get("feeders")) or [item]
        for f_idx, fdr in enumerate(feed_list):
            _check_enum(fdr.get("kind"), "InterCabinetFeedKind",
                        f"interCabinetFeeders[{idx}].feeds[{f_idx}].kind",
                        report, page=p_label, cabinet=loc)
            src_loc = fdr.get("sourceCabinet") or loc
            dst_loc = fdr.get("targetCabinet") or loc
            bind(fdr.get("sourceBreakerTag") or fdr.get("breakerTag"),
                 fdr.get("sourceBreakerPart") or fdr.get("breakerPart"), loc=src_loc, page=p_label)
            bind(fdr.get("cableTag"), fdr.get("cablePart"), loc=src_loc, page=p_label)
            bind(fdr.get("targetBreakerTag") or fdr.get("downstreamBreakerTag"),
                 fdr.get("targetBreakerPart") or fdr.get("downstreamBreakerPart"),
                 loc=dst_loc, page=p_label)

    # 4. dcPowerTree
    dc_supply_owners = {}
    for dc_tree in _as_dict_list(spec.get("dcPowerTree")):
        dc_plant = dc_tree.get("plant") or plant
        start_p = dc_tree.get("startPageNumber", 20)
        for idx, sup in enumerate(objects(dc_tree.get("supplies"))):
            loc = sup.get("location") or default_loc
            pnum = sup.get("pageNumber") or (start_p + idx)
            p_label = register_page("powerPages", dc_plant, loc, pnum, f"dcPowerTree.supplies[{idx}]")
            comb = sup.get("comb") if isinstance(sup.get("comb"), dict) else sup
            _check_enum(comb.get("layoutStyle"), "PowerCombLayoutStyle",
                        f"dcPowerTree.supplies[{idx}].comb.layoutStyle",
                        report, page=p_label, cabinet=loc)
            sup_tag = _label(comb, "supplyTag")
            if sup_tag:
                if _known_placeholder({"tag": sup_tag}):
                    report.add("powerTree", "placeholderPowerSource", "error",
                               f"Supply {sup_tag} uses a fictitious placeholder identifier.",
                               "Use the real physical DC power supply device tag.", page=p_label, cabinet=loc, device=sup_tag)
                canon_sup = _canonical_device_tag(sup_tag, plant=dc_plant, location=loc)
                if canon_sup in dc_supply_owners:
                    report.add("powerTree", "sharedPowerSupply", "error",
                               f"Power supply {sup_tag} is duplicated on {dc_supply_owners[canon_sup]} and {p_label}.",
                               "Keep each physical DC power supply on one dedicated distribution page.",
                               page=p_label, cabinet=loc, device=sup_tag)
                dc_supply_owners[canon_sup] = p_label
            volt_raw = sup.get("nominalVoltageV", comb.get("nominalVoltageV", comb.get("outputVoltageV")))
            if volt_raw is not None:
                vm = re.fullmatch(r"\s*(\d+(?:\.\d+)?)\s*(?:V(?:DC)?|V\s+DC)?\s*", str(volt_raw), re.I)
                if vm and float(vm[1]) not in ALLOWED_DC_VOLTAGES:
                    report.add("powerTree", "invalidPowerSupplyVoltage", "error",
                               f"DC supply {sup_tag or idx} specifies {vm[1]} V; expected 12/24/48/110 V DC.",
                               "Verify the DC power supply nominal output voltage.", page=p_label, cabinet=loc, device=sup_tag)
            pos_pin, ret_pin = _label(comb, "positivePin"), _label(comb, "returnPin")
            if pos_pin and ret_pin and pos_pin == ret_pin:
                report.add("powerTree", "invalidPowerSourcePoles", "error",
                           f"DC supply {sup_tag or idx} uses identical positivePin and returnPin ({pos_pin!r}).",
                           "Assign distinct +V and 0V output pins.", page=p_label, cabinet=loc, device=sup_tag)
            if not objects(comb.get("branches")):
                report.add("powerTree", "incompletePowerBranch", "error",
                           f"DC supply {sup_tag or idx} declares no distribution branches.",
                           "Add paired positive/return distribution branches.", page=p_label, cabinet=loc, device=sup_tag)
            bind(comb.get("acBreakerTag"), comb.get("acBreakerPart"), loc=loc, page=p_label)
            bind(comb.get("supplyTag"), comb.get("supplyPart"), loc=loc, page=p_label)
            bind(comb.get("dcBreakerTag"), comb.get("dcBreakerPart"), loc=loc, page=p_label)
            for sub_idx, sub in enumerate(objects(sup.get("subDistributions"))):
                if sub.get("pageNumber"):
                    register_page("powerPages", dc_plant, sub.get("targetLocation") or loc,
                                  sub["pageNumber"], f"dcPowerTree.supplies[{idx}].subDistributions[{sub_idx}]")

    # 5. cabinetUtilities
    for util_sec in _as_dict_list(spec.get("cabinetUtilities")):
        u_plant = util_sec.get("plant") or plant
        for idx, up in enumerate(objects(util_sec.get("pages"))):
            loc = up.get("location") or default_loc
            pnum = up.get("pageNumber", util_sec.get("startPageNumber", 30) + idx)
            p_label = register_page("powerPages", u_plant, loc, pnum, f"cabinetUtilities.pages[{idx}]")
            u = up.get("utility") if isinstance(up.get("utility"), dict) else up
            for tk, pk in (("mainBreakerTag", "mainBreakerPart"), ("transformerTag", "transformerPart"),
                           ("lightBreakerTag", "lightBreakerPart"), ("socketBreakerTag", "socketBreakerPart"),
                           ("fanBreakerTag", "fanBreakerPart"), ("heaterBreakerTag", "heaterBreakerPart")):
                bind(u.get(tk), u.get(pk), loc=loc, page=p_label)

    # 6. drives
    for b_idx, batch in enumerate(_as_dict_list(spec.get("drives"))):
        loc = batch.get("location") or default_loc
        pnum = batch.get("startPageCounter", batch.get("startPageNumber", 50 + b_idx * 5))
        p_label = register_page("motorPages", batch.get("plant") or plant, loc, pnum, f"drives[{b_idx}]")
        for e_idx, entry in enumerate(objects(batch.get("entries"))):
            _check_enum(entry.get("kind"), "DriveKind", f"drives[{b_idx}].entries[{e_idx}].kind",
                        report, required=True, page=p_label, cabinet=loc, device=_label(entry, "label"))
            for subkey in ("directOnLine", "reversing", "starDelta", "vfd", "servo"):
                sub = entry.get(subkey)
                if not isinstance(sub, dict):
                    continue
                if subkey in ("vfd", "servo"):
                    _check_enum(sub.get("powerSupply"), "DrivePowerSupplyKind",
                                f"drives[{b_idx}].entries[{e_idx}].{subkey}.powerSupply",
                                report, page=p_label, cabinet=loc, device=_label(sub, "driveTag", "motorTag"))
                for tk, pk, tloc in (
                    ("breakerTag", "breakerPart", loc),
                    ("controlBreakerTag", "controlBreakerPart", loc),
                    ("contactorTag", "contactorPart", loc),
                    ("forwardContactorTag", "forwardContactorPart", loc),
                    ("reverseContactorTag", "reverseContactorPart", loc),
                    ("mainContactorTag", "mainContactorPart", loc),
                    ("deltaContactorTag", "deltaContactorPart", loc),
                    ("starContactorTag", "starContactorPart", loc),
                    ("timerTag", "timerPart", loc),
                    ("driveTag", "drivePart", loc),
                    ("motorTag", "motorPart", field_loc),
                    ("cableTag", "cablePart", loc),
                    ("powerCableTag", "powerCablePart", loc),
                    ("encoderCableTag", "encoderCablePart", loc),
                ):
                    bind(sub.get(tk), sub.get(pk), loc=tloc, page=p_label)
                if isinstance(sub.get("brakeResistor"), dict):
                    bind(sub["brakeResistor"].get("tag"), sub["brakeResistor"].get("partNumber"), loc=loc, page=p_label)
                if isinstance(sub.get("brake"), dict):
                    bind(sub["brake"].get("relayTag"), sub["brake"].get("relayPart"), loc=loc, page=p_label)

    # 7. harnesses
    for h_sec in _as_dict_list(spec.get("harnesses")):
        h_plant = h_sec.get("plant") or plant
        start_p = h_sec.get("startPageNumber", 90)
        for idx, hp in enumerate(objects(h_sec.get("pages"))):
            loc = hp.get("location") or default_loc
            pnum = hp.get("pageNumber", start_p + idx)
            p_label = register_page("motorPages", h_plant, loc, pnum, f"harnesses.pages[{idx}]")
            bind(hp.get("sourceDeviceTag"), hp.get("sourceDevicePart"), loc=loc, page=p_label)
            bind(hp.get("targetDeviceTag"), hp.get("targetDevicePart"), loc=field_loc, page=p_label)
            bind(hp.get("cableTag"), hp.get("cablePart"), loc=loc, page=p_label)

    # 8. plcRacks
    for r_sec in _as_dict_list(spec.get("plcRacks")):
        r_plant = r_sec.get("plant") or plant
        start_p = r_sec.get("startPageNumber", 100)
        for idx, st in enumerate(objects(r_sec.get("stations"))):
            loc = st.get("location") or default_loc
            pnum = st.get("pageNumber", start_p + idx)
            p_label = register_page("networkPages", r_plant, loc, pnum, f"plcRacks.stations[{idx}]")
            st_owner = st.get("stationTag") or st.get("plcTag") or st.get("stationName") or f"plcRack[{idx}]"
            if st.get("ipAddress"):
                check_ip(st["ipAddress"], st_owner, loc=loc, page=p_label)
            for s_idx, slot in enumerate(objects(st.get("slots"))):
                _check_enum(slot.get("baseUnitKind"), "RackBaseUnitKind",
                            f"plcRacks.stations[{idx}].slots[{s_idx}].baseUnitKind",
                            report, page=p_label, cabinet=loc, device=_label(slot, "moduleTag"))
                m_tag = _label(slot, "moduleTag")
                m_part = _label(slot, "partNumber")
                bind(m_tag, m_part, loc=loc, page=p_label)
                if m_tag:
                    info = (m_part, _label(slot, "moduleType"), _label(slot, "description"))
                    rack_slot_info[_canonical_device_tag(m_tag, plant=r_plant, location=loc)] = info
                    short = m_tag.rsplit("-", 1)[-1].upper()
                    rack_slot_info[short] = info

    # 9. network & plcIpOverview
    for n_idx, net in enumerate(_as_dict_list(spec.get("network"))):
        n_plant = net.get("plant") or plant
        if "cabinets" in net or "trunks" in net:
            start_p = net.get("startPageNumber", 105)
            for c_idx, cab in enumerate(objects(net.get("cabinets"))):
                loc = cab.get("location") or default_loc
                pnum = cab.get("pageNumber", start_p + c_idx)
                p_label = register_page("networkPages", n_plant, loc, pnum, f"network.cabinets[{c_idx}]")
                sw = cab.get("switchConfig") if isinstance(cab.get("switchConfig"), dict) else cab
                bind(sw.get("switchTag"), sw.get("switchPartNumber"), loc=loc, page=p_label)
                for lk in objects(sw.get("links")):
                    bind(lk.get("peerTag"), lk.get("peerPartNumber"), loc=loc, page=p_label)
                    bind(lk.get("cableTag"), lk.get("cablePartNumber"), loc=loc, page=p_label)
                    check_ip(lk.get("ipAddress"), lk.get("peerTag") or lk.get("switchPort"), loc=loc, page=p_label)
            for tr_idx, tr in enumerate(objects(net.get("trunks"))):
                _check_enum(tr.get("medium"), "BackboneMedium", f"network[{n_idx}].trunks[{tr_idx}].medium",
                            report, page="network.trunks", cabinet=tr.get("sourceCabinet") or default_loc)
                src_loc = tr.get("sourceCabinet") or default_loc
                dst_loc = tr.get("targetCabinet") or default_loc
                bind(tr.get("cableTag"), tr.get("cablePartNumber"), loc=src_loc, page="network.trunks")
                for c_key, c_loc in (("sourceConverter", src_loc), ("targetConverter", dst_loc)):
                    if isinstance(tr.get(c_key), dict):
                        bind(tr[c_key].get("deviceTag"), tr[c_key].get("partNumber"), loc=c_loc, page="network.trunks")
        elif "switches" in net:
            start_p = net.get("startPageNumber", 105)
            for s_idx, sw_item in enumerate(objects(net.get("switches"))):
                loc = sw_item.get("location") or default_loc
                pnum = sw_item.get("pageNumber", start_p + s_idx)
                p_label = register_page("networkPages", sw_item.get("plant") or n_plant, loc, pnum, f"network.switches[{s_idx}]")
                sw = sw_item.get("switchConfig") if isinstance(sw_item.get("switchConfig"), dict) else sw_item
                bind(sw.get("switchTag"), sw.get("switchPartNumber"), loc=loc, page=p_label)
                for lk in objects(sw.get("links")):
                    bind(lk.get("peerTag"), lk.get("peerPartNumber"), loc=loc, page=p_label)
                    bind(lk.get("cableTag"), lk.get("cablePartNumber"), loc=loc, page=p_label)
                    check_ip(lk.get("ipAddress"), lk.get("peerTag") or lk.get("switchPort"), loc=loc, page=p_label)
        else:
            loc = net.get("location") or default_loc
            pnum = net.get("pageNumber", 105 + n_idx)
            p_label = register_page("networkPages", n_plant, loc, pnum, f"network[{n_idx}]")
            sw = net.get("switchConfig") if isinstance(net.get("switchConfig"), dict) else net
            bind(sw.get("switchTag"), sw.get("switchPartNumber"), loc=loc, page=p_label)
            for lk in objects(sw.get("links")) + objects(sw.get("directLinks")) + objects(sw.get("peerLinks")):
                bind(lk.get("peerTag") or lk.get("targetTag"), lk.get("peerPartNumber") or lk.get("targetPartNumber"),
                     loc=loc, page=p_label)
                bind(lk.get("sourceTag"), lk.get("sourcePartNumber"), loc=loc, page=p_label)
                bind(lk.get("cableTag"), lk.get("cablePartNumber"), loc=loc, page=p_label)
                check_ip(lk.get("ipAddress"), lk.get("peerTag") or lk.get("targetTag") or lk.get("switchPort"),
                         loc=loc, page=p_label)

    for idx, ip_ov in enumerate(_as_dict_list(spec.get("plcIpOverview"))):
        loc = ip_ov.get("location") or default_loc
        pnum = ip_ov.get("pageNumber", ip_ov.get("startPageNumber", 104 + idx))
        p_label = register_page("networkPages", ip_ov.get("plant") or plant, loc, pnum, f"plcIpOverview[{idx}]")
        for row in objects(ip_ov.get("entries")) + objects(ip_ov.get("rows")) + objects(ip_ov.get("ipTable")):
            check_ip(_label(row, "ipAddress", "ip", "address"), _label(row, "deviceTag", "tag", "deviceId", "name"),
                     loc=loc, page=p_label)

    # 10. plcStations (I/O address uniqueness, repeated text, DI/DO role mismatch)
    for st_idx, st in enumerate(_as_dict_list(spec.get("plcStations"))):
        st_plant = st.get("plant") or plant
        loc = st.get("location") or default_loc
        pnum = st.get("startPageNumber", 150 + st_idx * 10)
        p_label = register_page("plcModulePages", st_plant, loc, pnum, f"plcStations[{st_idx}]")
        plc_tag = _label(st, "plcTag", "moduleTag")
        plc_part = _label(st, "plcPartNumber", "partNumber")
        bind(plc_tag, plc_part, loc=loc, page=p_label)

        station_cap = _module_io_capability(
            plc_part,
            _label(st, "moduleType", "plcDescription", "pageTitlePrefix", "title"),
        )
        used_io = {}
        text_groups = defaultdict(set)
        station_allow = st.get("allowRoleMismatch") is True or st.get("allowIoRoleMismatch") is True
        allowed_roles = st.get("allowedRoles")
        if isinstance(allowed_roles, list):
            for r_idx, raw_role in enumerate(allowed_roles):
                _check_enum(raw_role, "PlcChannelRole", f"plcStations[{st_idx}].allowedRoles[{r_idx}]",
                            report, required=True, page=p_label, cabinet=loc, device=plc_tag)
        for ch_idx, ch in enumerate(objects(st.get("channels"))):
            _check_enum(ch.get("role"), "PlcChannelRole", f"plcStations[{st_idx}].channels[{ch_idx}].role",
                        report, page=p_label, cabinet=loc, device=plc_tag)
            _check_enum(ch.get("fieldKind"), "PlcFieldDeviceKind", f"plcStations[{st_idx}].channels[{ch_idx}].fieldKind",
                        report, page=p_label, cabinet=loc, device=plc_tag)
            _check_enum(ch.get("analogKind"), "AnalogSignalKind", f"plcStations[{st_idx}].channels[{ch_idx}].analogKind",
                        report, page=p_label, cabinet=loc, device=plc_tag)
            bind(ch.get("fieldDeviceTag"), ch.get("fieldPartNumber"), loc=st.get("fieldLocation") or field_loc, page=p_label)
            addr = _label(ch, "address", "ioAddress", "plcAddress")
            ch_id = _label(ch, "pin", "channel") or f"ch[{ch_idx}]"
            if addr and not addr.upper().startswith("UNASSIGNED"):
                canon_addr = re.sub(r"\s+", "", addr).upper().removeprefix("%")
                if canon_addr in used_io:
                    report.add("addressesAndNaming", "duplicateIoAddress", "error",
                               f"{plc_tag or p_label}: {addr} is assigned to both {used_io[canon_addr]} and {ch_id}.",
                               "Assign a unique I/O address to each channel in this station.",
                               page=p_label, cabinet=loc, device=plc_tag)
                else:
                    used_io[canon_addr] = ch_id
            desc = _label(ch, "description", "functionText")
            if desc and ch.get("spare") is not True and not _SPARE_CHANNEL.match(desc):
                text_groups[desc].add(ch_id)
            if not (station_allow or ch.get("allowRoleMismatch") is True or ch.get("allowIoRoleMismatch") is True):
                plug_key = _label(ch, "moduleTag", "plug")
                slot_meta = (
                    rack_slot_info.get(_canonical_device_tag(plug_key, plant=st_plant, location=loc))
                    or rack_slot_info.get(plug_key.rsplit("-", 1)[-1].upper())
                    or ()
                )
                ch_mod_cap = (
                    _module_io_capability(_label(ch, "modulePartNumber", "moduleType"), *slot_meta)
                    or station_cap
                )
                _check_channel_role_mismatch(
                    _label(ch, "role", "direction"),
                    addr,
                    ch_mod_cap,
                    page=p_label,
                    cabinet=loc,
                    device=plc_tag or plug_key,
                    channel=ch_id,
                    report=report,
                )
        for label, channels in text_groups.items():
            if len(channels) >= 4:
                report.add("addressesAndNaming", "repeatedChannelFunctionText", "error",
                           f"{len(channels)} distinct channels repeat {label!r}: {', '.join(sorted(channels))}.",
                           "Give each channel a distinct engineering signal description.",
                           page=p_label, cabinet=loc, device=plc_tag)
        if objects(st.get("analogChannels")):
            apnum = st.get("analogPageNumber", pnum + 5)
            ap_label = register_page("plcModulePages", st_plant, loc, apnum, f"plcStations[{st_idx}].analogChannels")
            for a_idx, ach in enumerate(objects(st.get("analogChannels"))):
                _check_enum(ach.get("signalKind"), "AnalogSignalKind",
                            f"plcStations[{st_idx}].analogChannels[{a_idx}].signalKind",
                            report, page=ap_label, cabinet=loc, device=plc_tag)
                bind(ach.get("fieldDeviceTag") or ach.get("sensorTag"),
                     ach.get("fieldPartNumber") or ach.get("sensorPartNumber"),
                     loc=st.get("fieldLocation") or field_loc, page=ap_label)

    # 11. fieldMechanisms & fieldLoops
    for idx, batch in enumerate(_as_dict_list(spec.get("fieldMechanisms"))):
        loc = batch.get("location") or default_loc
        floc = batch.get("fieldLocation") or field_loc
        pnum = batch.get("startPageNumber", batch.get("startPageCounter", 200 + idx * 5))
        p_label = register_page("fieldPages", batch.get("plant") or plant, loc, pnum, f"fieldMechanisms[{idx}]")
        for e_idx, entry in enumerate(objects(batch.get("entries"))):
            _check_enum(entry.get("kind"), "FieldMechanismKind",
                        f"fieldMechanisms[{idx}].entries[{e_idx}].kind",
                        report, required=True, page=p_label, cabinet=loc, device=_label(entry, "label"))
            if isinstance(entry.get("doubleCoilCylinder"), dict):
                cyl = entry["doubleCoilCylinder"]
                bind(cyl.get("valveTag"), cyl.get("valvePartNumber"), loc=floc, page=p_label)
                bind(cyl.get("extendSensorTag"), cyl.get("extendSensorPart"), loc=floc, page=p_label)
                bind(cyl.get("retractSensorTag"), cyl.get("retractSensorPart"), loc=floc, page=p_label)
                bind(cyl.get("cableTag"), cyl.get("cablePartNumber"), loc=loc, page=p_label)
                bind(cyl.get("sensorCableTag"), cyl.get("sensorCablePartNumber"), loc=loc, page=p_label)
            if isinstance(entry.get("singleCoilValve"), dict):
                scv = entry["singleCoilValve"]
                valve = scv.get("valve") if isinstance(scv.get("valve"), dict) else scv
                bind(valve.get("deviceTag") or valve.get("valveTag"),
                     valve.get("partNumber") or valve.get("valvePartNumber"), loc=floc, page=p_label)
                bind(scv.get("cableTag"), scv.get("cablePartNumber"), loc=loc, page=p_label)
            if isinstance(entry.get("heaterZone"), dict):
                hz = entry["heaterZone"]
                bind(hz.get("breakerTag"), hz.get("breakerPart"), loc=loc, page=p_label)
                bind(hz.get("ssrTag"), hz.get("ssrPart"), loc=loc, page=p_label)
                bind(hz.get("heaterTag"), hz.get("heaterPart"), loc=floc, page=p_label)
                bind(hz.get("tempSensorTag"), hz.get("tempSensorPart"), loc=floc, page=p_label)
                bind(hz.get("cableTag"), hz.get("cablePartNumber"), loc=loc, page=p_label)

    for idx, fl in enumerate(_as_dict_list(spec.get("fieldLoops"))):
        loc = fl.get("location") or default_loc
        floc = fl.get("fieldLocation") or field_loc
        pnum = fl.get("startPageCounter", fl.get("startPageNumber", fl.get("pageNumber", 200 + idx * 5)))
        p_label = register_page("fieldPages", fl.get("plant") or plant, loc, pnum, f"fieldLoops[{idx}]")
        for e_idx, lp in enumerate(objects(fl.get("entries"))):
            entry_path = f"fieldLoops[{idx}].entries[{e_idx}]"
            _check_enum(lp.get("kind"), "FieldLoopKind", f"{entry_path}.kind",
                        report, required=True, page=p_label, cabinet=loc, device=_label(lp, "deviceTag", "label"))
            _check_enum(lp.get("outputSide"), "FieldOutputSide", f"{entry_path}.outputSide",
                        report, page=p_label, cabinet=loc)
            _check_enum(lp.get("sensorOutput"), "SensorOutput", f"{entry_path}.sensorOutput",
                        report, page=p_label, cabinet=loc)
            _check_enum(lp.get("buttonContact"), "ButtonDiContact", f"{entry_path}.buttonContact",
                        report, page=p_label, cabinet=loc)
        for lp in (objects(fl.get("loops")) + objects(fl.get("entries")) + objects(fl.get("channels"))):
            bind(lp.get("deviceTag") or lp.get("sensorTag") or lp.get("valveTag"),
                 lp.get("partNumber") or lp.get("sensorPartNumber") or lp.get("valvePartNumber"),
                 loc=floc, page=p_label)
            bind(lp.get("cableTag"), lp.get("cablePartNumber"), loc=loc, page=p_label)

    # 12. safety
    for idx, sf in enumerate(_as_dict_list(spec.get("safety"))):
        loc = sf.get("location") or default_loc
        floc = sf.get("fieldLocation") or field_loc
        pnum = sf.get("startPageNumber", 600 + idx * 10)
        p_label = register_page("safetyPages", sf.get("plant") or plant, loc, pnum, f"safety[{idx}]")
        _check_enum(sf.get("controllerKind"), "SafetyControllerKind", f"safety[{idx}].controllerKind",
                    report, page=p_label, cabinet=loc, device=_label(sf, "controllerTag"))
        bind(sf.get("controllerTag"), sf.get("controllerPartNumber"), loc=loc, page=p_label)
        bind(sf.get("resetButtonTag"), sf.get("resetButtonPart") or sf.get("resetButtonPartNumber"), loc=floc, page=p_label)
        for es in objects(sf.get("emergencyStops")) + objects(sf.get("safetyDoors")):
            bind(es.get("deviceTag"), es.get("partNumber"), loc=floc, page=p_label)
        for lc in objects(sf.get("lightCurtains")):
            bind(lc.get("emitterTag"), lc.get("emitterPartNumber"), loc=floc, page=p_label)
            bind(lc.get("receiverTag"), lc.get("receiverPartNumber"), loc=floc, page=p_label)

    # 13. operatorDoors
    for idx, od in enumerate(_as_dict_list(spec.get("operatorDoors"))):
        cab_loc = od.get("cabinetLocation") or od.get("location") or default_loc
        door_loc = od.get("doorLocation") or cab_loc
        sp = od.get("schematicStartPage", 700 + idx * 5)
        sp_label = register_page("operatorPages", od.get("plant") or plant, cab_loc, sp, f"operatorDoors[{idx}](schematic)")
        if od.get("generateDoorLayout", True) is not False:
            dp = od.get("doorLayoutPage", 805 + idx)
            dp_label = register_page("doorPages", od.get("plant") or plant, door_loc, dp, f"operatorDoors[{idx}](door)")
            for dk in ("doorWidthMm", "doorHeightMm"):
                if od.get(dk) is not None:
                    try:
                        _panel_number(od[dk], f"operatorDoors[{idx}].{dk}", positive=True)
                    except ValueError as exc:
                        report.add("panelSpaceMath", "panelInvalidGeometry", "error", str(exc),
                                   "Supply positive finite door dimensions in millimetres.", page=dp_label, cabinet=door_loc)
        bind(od.get("doorCableTag"), od.get("doorCablePartNumber"), loc=cab_loc, page=sp_label)
        for d_idx, dev in enumerate(objects(od.get("devices"))):
            _check_enum(dev.get("kind"), "OperatorDeviceKind", f"operatorDoors[{idx}].devices[{d_idx}].kind",
                        report, page=sp_label, cabinet=door_loc, device=_label(dev, "deviceTag"))
            _check_enum(dev.get("cutoutShape"), "DoorCutoutShape", f"operatorDoors[{idx}].devices[{d_idx}].cutoutShape",
                        report, page=sp_label, cabinet=door_loc, device=_label(dev, "deviceTag"))
            bind(dev.get("deviceTag"), dev.get("partNumber"), loc=door_loc, page=sp_label)
            check_ip(dev.get("ipAddress"), dev.get("deviceTag"), loc=door_loc, page=sp_label)

    # 14. panels
    merged_rules = merge_record(rules, overrides or {})
    for idx, panel in enumerate(_as_dict_list(spec.get("panels"))):
        p_prefix = str(panel.get("cabinetPrefix") or "")
        p_plant, p_loc = _extract_page_structure(p_prefix + "/0") if p_prefix else (plant, "")
        p_loc = p_loc or str(panel.get("location") or default_loc).lstrip("+")
        pnum = panel.get("startPageNumber", 800)
        p_label = register_page("panelPages", p_plant or plant, p_loc, pnum, f"panels[{idx}]")
        try:
            sw = _panel_number(panel["shellWidthMm"], "shellWidthMm", positive=True) if panel.get("shellWidthMm") is not None else None
            sh = _panel_number(panel["shellHeightMm"], "shellHeightMm", positive=True) if panel.get("shellHeightMm") is not None else None
            pw = _panel_number(panel["plateWidthMm"], "plateWidthMm", positive=True) if panel.get("plateWidthMm") is not None else None
            ph = _panel_number(panel["plateHeightMm"], "plateHeightMm", positive=True) if panel.get("plateHeightMm") is not None else None
            if sw is not None and pw is not None and pw > sw + _PANEL_TOL:
                report.add("panelSpaceMath", "panelPlacementOutOfBounds", "error",
                           f"plateWidthMm ({pw:g}) exceeds shellWidthMm ({sw:g}).",
                           "Ensure mounting plate width does not exceed enclosure shell width.", page=p_label, cabinet=p_loc)
            if sh is not None and ph is not None and ph > sh + _PANEL_TOL:
                report.add("panelSpaceMath", "panelPlacementOutOfBounds", "error",
                           f"plateHeightMm ({ph:g}) exceeds shellHeightMm ({sh:g}).",
                           "Ensure mounting plate height does not exceed enclosure shell height.", page=p_label, cabinet=p_loc)
            if panel.get("placements") and panel.get("scale") and (panel.get("widthMm") or panel.get("plateWidthMm")):
                p_check = dict(panel)
                p_check.setdefault("widthMm", panel.get("plateWidthMm"))
                p_check.setdefault("heightMm", panel.get("plateHeightMm"))
                def emit_panel(code, severity, message, hint, device="", _pl=p_label, _loc=p_loc):
                    report.add("panelSpaceMath", code, severity, message, hint, page=_pl, cabinet=_loc, device=device)
                _check_panel_page(p_check, {}, _panel_frame(spec, merged_rules, p_check), emit_panel)
        except ValueError as exc:
            report.add("panelSpaceMath", "panelInvalidGeometry", "error", str(exc),
                       "Supply finite positive panel and shell dimensions.", page=p_label, cabinet=p_loc)

    check_part_readiness(spec, overrides, report, base_dir=base_dir)
    return len(planned_pages)


def evaluate(spec, rules, overrides=None, *, base_dir=None):
    report = Report()
    limits, purposes = {}, {}
    apply_bands(rules["pageBands"], limits, purposes)
    if overrides and "pageBands" in overrides:
        apply_bands(overrides["pageBands"], limits, purposes)

    if _is_declarative_blueprint(spec):
        page_count = _evaluate_declarative_blueprint(spec, rules, overrides, limits, report, base_dir=base_dir)
        return report.result(page_count)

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
    devices = _index_devices(spec, report)
    check_page_bands(spec, limits, report)
    check_power_tree(spec, report, devices=devices)
    check_interruptions(spec, report)
    check_addresses(spec, report, devices=devices)
    check_panel_space(spec, merge_record(rules, overrides or {}), report, devices=devices)
    check_part_readiness(spec, overrides, report, base_dir=base_dir)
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
        result = evaluate(
            read_object(args.spec),
            read_object(args.rules),
            read_object(overrides) if overrides else {},
            base_dir=args.spec.parent,
        )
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
