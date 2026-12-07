"""CLI regression tests for the offline blueprint gate."""
from collections import Counter
from copy import deepcopy
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
CHECKER = ROOT / "scripts" / "check_blueprint.py"
RULES = ROOT / "rules" / "default-drawing-rules.json"
TEMPLATES = ROOT / "templates"


def load_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def page(number, title, **fields):
    return {"page": f"=DEMO+c09/{number}", "cabinet": "c09", "title": title, **fields}


def interruption(tag, placement_id, *, star=False):
    row = {"id": placement_id, "tag": tag, "symbol": "BPIN", "library": "SPECIAL",
           "role": "interruption"}
    if star:
        row["isStarSource"] = True
    return row


def complete_spec():
    spec = load_json(TEMPLATES / "project-spec.example-auto-power.json")
    spec["drawingFrame"] = {"innerBoxMm": {"x": 6, "y": 6, "width": 285, "height": 185}}
    spec["devices"].extend([
        {"id": "plc", "tag": "100A1", "partNumber": "PLC-01"},
        {"id": "remote", "tag": "100A2", "partNumber": "REMOTE-01"},
        {"id": "di-module", "tag": "150A1", "partNumber": "DI-01"},
    ])
    power = spec["powerPages"][0]
    power["placements"].extend([interruption("P2P", "out"), interruption("FAN", "source", star=True)])
    # Native BP symbols can identify an endpoint even when it has no role.
    pair_end = interruption("P2P", "in")
    del pair_end["role"]
    pair_end["symbol"] = "BP"
    spec["networkPages"] = [page(100, "Network", ipTable=[
        {"deviceId": "plc", "interface": "X1", "address": "192.0.2.10", "prefixLength": 24},
        {"deviceId": "remote", "interface": "P1", "address": "192.0.2.11", "prefixLength": 24},
    ])]
    spec["plcModulePages"] = [page(150, "Panel inputs", stationId="plc", moduleId="di-module",
        placements=[pair_end, interruption("FAN", "tap")],
        points=[{"id": f"di{i}", "pin": str(i + 1), "direction": "DI", "address": f"I4.{i}",
                 "functionText": f"Feedback from station {i + 1}"} for i in range(4)])]
    spec["fieldPages"] = [page(200, "Field junction", placements=[interruption("FAN", "sink")])]
    spec["panelPages"] = [page(800, "Mounting plate", layoutMode="auto", widthMm=480,
        heightMm=360, scale=4, deviceGapMm=10, railGapMm=20, embeddedForm="FOUR_COLUMNS",
        legendWidthMm=80, legendHeightMm=60, rails=[
            {"id": "upper", "deviceIds": ["supply-device", "plc"],
             "reserves": [{"afterDeviceId": "plc", "widthMm": 80}]},
            {"id": "lower", "deviceIds": ["di-module"]},
        ], wireDucts=[{"afterRailId": "upper", "heightMm": 25}], placements=[
            {"deviceId": "supply-device", "widthMm": 65, "heightMm": 100},
            {"deviceId": "plc", "widthMm": 90, "heightMm": 95},
            {"deviceId": "di-module", "widthMm": 40, "heightMm": 80},
        ])]
    return spec


class BlueprintPreflightTests(unittest.TestCase):
    def setUp(self):
        self.scratch = tempfile.TemporaryDirectory(dir=ROOT)
        self.addCleanup(self.scratch.cleanup)
        self.work = Path(self.scratch.name)

    def cli(self, spec, *, overrides=None, use_output=False):
        spec_file = self.work / "input.json"
        spec_file.write_text(json.dumps(spec, ensure_ascii=False), encoding="utf-8")
        args = [sys.executable, "-B", str(CHECKER), "--spec", str(spec_file), "--rules", str(RULES)]
        if overrides is not None:
            override_file = self.work / "overrides.json"
            override_file.write_text(json.dumps(overrides), encoding="utf-8")
            args.extend(["--overrides", str(override_file)])
        output = self.work / "report.json"
        if use_output:
            output.unlink(missing_ok=True)
            args.extend(["--output", str(output)])
        run = subprocess.run(args, cwd=self.work, capture_output=True, encoding="utf-8", timeout=10)
        self.assertIn(run.returncode, (0, 2), run.stderr)
        report = json.loads(run.stdout)
        if use_output:
            self.assertEqual(load_json(output), report)
        counts = Counter(f["severity"] for f in report["findings"])
        self.assertEqual(report["passed"], not counts["error"])
        self.assertEqual(run.returncode, 2 if counts["error"] else 0)
        self.assertEqual(report["summary"]["errors"], counts["error"])
        self.assertEqual(report["summary"]["warnings"], counts["warning"])
        return report

    def assert_fails_with(self, spec, code, **options):
        report = self.cli(spec, **options)
        errors = [f for f in report["findings"] if f["severity"] == "error"]
        self.assertIn(code, {f["code"] for f in errors}, report)
        match = next(f for f in errors if f["code"] == code)
        for field in ("page", "cabinet", "device", "message", "repairHint"):
            self.assertIn(field, match)
        self.assertTrue(match["message"].strip())
        self.assertTrue(match["repairHint"].strip())
        return match

    def test_complete_blueprint_outputs_the_same_json_to_stdout_and_file(self):
        spec = complete_spec()
        report = self.cli(spec)
        self.assertTrue(report["passed"], report)
        self.assertEqual(set(report["summary"]["byDimension"]), {
            "powerTree", "interruptionPoints", "addressesAndNaming", "panelSpaceMath", "pageBands"})
        self.assertEqual(self.cli(spec, use_output=True), report)

    def test_pair_and_star_topologies(self):
        spec = complete_spec()
        spec["plcModulePages"][0]["placements"].pop(0)
        self.assert_fails_with(spec, "orphanInterruptionPoint")
        spec = complete_spec()
        spec["plcModulePages"][0]["placements"][0]["isStarSource"] = True
        self.assert_fails_with(spec, "unexpectedPairStarSource")
        for count in (0, 2):
            with self.subTest(star_sources=count):
                spec = complete_spec()
                spec["powerPages"][0]["placements"][-1]["isStarSource"] = bool(count)
                spec["fieldPages"][0]["placements"][0]["isStarSource"] = bool(count)
                self.assert_fails_with(spec, "invalidInterruptionStarSourceCount")

    def test_zero_endpoints_count_only_circuit_pages(self):
        spec = complete_spec()
        for section in ("powerPages", "plcModulePages", "fieldPages"):
            p = spec[section][0]
            p["placements"] = [r for r in p["placements"] if r.get("symbol") not in ("BP", "BPIN")]
        self.assert_fails_with(spec, "zeroInterruptionPointsInMultiPageProject")
        del spec["fieldPages"], spec["plcModulePages"]
        self.assertTrue(self.cli(spec)["passed"])

    def test_synthetic_source_names_and_undeclared_placement_devices(self):
        for alias in ("SUPACC", "SUPPLC", "DUMMY_PWR"):
            with self.subTest(alias=alias):
                spec = complete_spec()
                spec["devices"][0]["name"] = f"24 V {alias} placeholder"
                self.assert_fails_with(spec, "placeholderPowerSource")
        spec = complete_spec()
        spec["powerPages"][0]["placements"][2]["deviceId"] = "undeclared"
        self.assert_fails_with(spec, "undeclaredDeviceId")

    def test_power_source_count_protection_and_branch_paths(self):
        spec = complete_spec()
        spec["powerPages"][0]["placements"].append(
            {"id": "other-source", "role": "supply", "deviceId": "remote"})
        self.assert_fails_with(spec, "invalidPowerSupplyCount")
        spec = complete_spec()
        del spec["powerPages"][0]["powerTopology"]["positiveProtection"]
        self.assert_fails_with(spec, "missingPositiveProtection")
        for pole in ("positive", "return"):
            with self.subTest(pole=pole):
                spec = complete_spec()
                del spec["powerPages"][0]["branches"][0][pole]
                self.assert_fails_with(spec, "incompletePowerBranch")

    def test_shared_and_unidentified_power_supplies(self):
        spec = load_json(TEMPLATES / "project-spec.example-auto-power.json")
        duplicate = deepcopy(spec["powerPages"][0])
        duplicate.update(page="=DEMO+c09/21", id="second-distribution")
        spec["powerPages"].append(duplicate)
        self.assert_fails_with(spec, "sharedPowerSupply")
        spec = complete_spec()
        del spec["devices"][0]["partNumber"]
        self.assert_fails_with(spec, "placeholderPowerSource")

    def test_address_ownership_and_repeated_channel_text(self):
        spec = complete_spec()
        points = spec["plcModulePages"][0]["points"]
        points[1]["address"] = points[0]["address"]
        self.assert_fails_with(spec, "duplicateIoAddress")
        spec = complete_spec()
        spec["networkPages"][0]["ipTable"][1]["address"] = "192.0.2.10"
        self.assert_fails_with(spec, "duplicateIpAddress")
        spec = complete_spec()
        for point in spec["plcModulePages"][0]["points"]:
            point["functionText"] = "Clamp feedback"
        self.assert_fails_with(spec, "repeatedChannelFunctionText")

    def test_distinct_stations_can_reuse_io_address(self):
        spec = complete_spec()
        second = deepcopy(spec["plcModulePages"][0])
        second.update(page="=DEMO+c09/151", stationId="remote", moduleId="remote", placements=[])
        spec["plcModulePages"].append(second)
        report = self.cli(spec)
        self.assertTrue(report["passed"], report)
        second["stationId"] = "plc"
        self.assert_fails_with(spec, "duplicateIoAddress")

    def test_network_link_annotations_and_prefix_warnings(self):
        spec = complete_spec()
        net = spec["networkPages"][0]
        net["links"] = [{"sourceDeviceId": "plc", "targetDeviceId": "remote",
                         "sourceIp": "192.0.2.10", "targetIp": "192.0.2.11"}]
        self.assertTrue(self.cli(spec)["passed"])
        net["links"][0]["targetIp"] = "192.0.2.10"
        self.assert_fails_with(spec, "duplicateIpAddress")
        del net["links"]
        net["ipTable"][1]["address"] = "198.51.100.0"
        report = self.cli(spec)
        self.assertTrue(report["passed"], report)
        self.assertTrue({"reservedSubnetAddress", "inconsistentIpSubnet"} <= {
            f["code"] for f in report["findings"] if f["severity"] == "warning"})

    def test_spare_text_and_duplicate_field_channel_text(self):
        spec = complete_spec()
        field = spec["fieldPages"][0]
        field["channels"] = [{"id": f"signal-{i}", "channel": str(i), "functionText": "Spare"} for i in range(4)]
        self.assertTrue(self.cli(spec)["passed"])
        for channel in field["channels"]:
            channel["functionText"] = "Motion feedback"
        self.assert_fails_with(spec, "repeatedChannelFunctionText")

    def test_structure_identifiers_on_devices_and_pages(self):
        for source in ("device", "page"):
            with self.subTest(source=source):
                spec = complete_spec()
                if source == "device":
                    spec["devices"][0]["tag"] = "=UP+-A8"
                else:
                    spec["fieldPages"][0]["page"] = "=UP+-A8/200"
                self.assert_fails_with(spec, "malformedStructureIdentifier")

    def test_auto_panel_accounts_for_devices_gaps_reserves_and_duct_height(self):
        for width, expected in ((275, True), (274.9, False)):
            with self.subTest(plate_width=width):
                spec = complete_spec()
                spec["panelPages"][0]["widthMm"] = width
                # 65 + 90 + 80 + 10 inter-device + 10 before reserve + 20 edges.
                if expected:
                    report = self.cli(spec)
                    self.assertTrue(report["passed"], report)
                else:
                    self.assert_fails_with(spec, "panelRailWidthExceeded")
        spec = complete_spec()
        spec["panelPages"][0]["heightMm"] = 185
        self.assert_fails_with(spec, "panelHeightExceeded")
        spec = complete_spec()
        spec["panelPages"][0]["legendWidthMm"] = 200
        match = self.assert_fails_with(spec, "panelPaperOverflow")
        self.assertRegex(match["repairHint"], r"1:(?:2|4|5|6|8|10)\b")

    def test_explicit_right_edge_and_vertical_center(self):
        spec = complete_spec()
        panel = spec["panelPages"][0]
        panel.update(layoutMode="explicit", x=40, y=100, placements=[
            {"deviceId": "supply-device", "x": 415, "y": 50, "widthMm": 65, "heightMm": 100}])
        for key in ("rails", "wireDucts", "embeddedForm", "legendWidthMm", "legendHeightMm"):
            del panel[key]
        report = self.cli(spec)
        self.assertTrue(report["passed"], report)
        panel["placements"][0]["x"] += 1
        self.assert_fails_with(spec, "panelPlacementOutOfBounds")
        panel["placements"][0].update(x=0, y=49)
        self.assert_fails_with(spec, "panelPlacementOutOfBounds")

    def test_families_cannot_borrow_other_page_bands(self):
        for section, number in (("safetyPages", 30), ("servoPages", 150), ("operatorPages", 220)):
            with self.subTest(section=section):
                self.assert_fails_with({section: [page(number, "Misfiled")]}, "pageNumberOutOfBand")
        for section, number in (("overviewPages", 1), ("acPowerPages", 10), ("motorPages", 75),
                                ("servoPages", 50), ("fieldPages", 202), ("safetyPages", 600),
                                ("operatorPages", 700), ("doorPages", 805)):
            with self.subTest(section=section):
                report = self.cli({section: [page(number, "Correct band")]})
                self.assertTrue(report["passed"], report)

    def test_override_unique_names_nonempty_titles_and_report_order(self):
        spec = {"safetyPages": [page(30, "Safety interface")]}
        self.assert_fails_with(spec, "pageNumberOutOfBand")
        override = {"pageBands": [{"pageKinds": ["safetyPages"], "start": 30, "end": 39}]}
        report = self.cli(spec, overrides=override)
        self.assertTrue(report["passed"], report)
        self.assert_fails_with({"fieldPages": [page(201, "A"), page(201, "B")]}, "duplicatePageName")
        self.assert_fails_with({"safetyPages": [page(600, "   ")]}, "missingPageTitle")
        self.assert_fails_with({"reportPages": [page(802, "Parts report")]}, "pageNumberOutOfBand")
        self.assert_fails_with({"reportPages": [page(912, "Terminals"), page(901, "Parts")]}, "reportPageOrder")

    def test_translated_project_bands_and_equivalent_page_names(self):
        overrides = load_json(TEMPLATES / "project-standard-overrides.example.json")
        overrides["pageBands"][6].update(start=575, end=699)
        overrides["pageBands"][5]["end"] = 574
        spec = {"project": {"function": "DEMO"}, "safetyPages": [
            {"pageNumber": 580, "cabinet": "c09", "title": "First safety circuit"},
            {"pageNumber": 580, "cabinet": "c10", "title": "Second safety circuit"}]}
        self.assertTrue(self.cli(spec, overrides=overrides)["passed"])
        spec["safetyPages"][1] = page(580, "Same absolute name")
        self.assert_fails_with(spec, "duplicatePageName", overrides=overrides)

    def test_explicit_power_comb_needs_protected_feed_and_connected_return(self):
        spec = load_json(TEMPLATES / "project-spec.r05-reference.json")
        distribution = spec["powerPages"][0]["distribution"]
        distribution["returnFeed"] = {"id": "nonexistent", "pin": "-V"}
        self.assert_fails_with(spec, "incompletePowerBranch")
        distribution["returnFeed"] = {"id": "supply-return", "pin": "-V"}
        distribution["positiveFeed"] = {"id": "supply-positive", "pin": "+V"}
        self.assert_fails_with(spec, "missingPositiveProtection")

    def test_r05_reference_recognizes_measured_terminal_strips_and_earth_bar(self):
        spec = load_json(TEMPLATES / "project-spec.r05-reference.json")
        report = self.cli(spec)
        self.assertTrue(report["passed"], report)
        self.assertEqual(report["summary"]["byDimension"]["panelSpaceMath"], {"errors": 0, "warnings": 0})
        earth_rail = next(r for r in spec["panelPages"][0]["rails"] if "earth-bar" in r["deviceIds"])
        self.assertEqual(earth_rail["id"], "INTERFACE")
        earth = next(r for r in spec["panelPages"][0]["placements"] if r["deviceId"] == "earth-bar")
        earth["widthMm"] += 250
        self.assert_fails_with(spec, "panelRailWidthExceeded")

    def test_declarative_blueprint_validates_example_and_extended_sections(self):
        bp = load_json(TEMPLATES / "project-blueprint.example.json")
        report = self.cli(bp)
        self.assertTrue(report["passed"], report)
        self.assertGreaterEqual(report["summary"]["pages"], 10)
        # Extended v2.5/v2.7 declarative sections are accepted and validated
        bp["fieldMechanisms"]["entries"].append({
            "kind": "HeaterZone",
            "label": "Zone 1 Heater",
            "heaterZone": {"ssrTag": "=LINE01+c01-200SSR1", "ssrPart": "GEN.SSR-40A"},
        })
        bp["interCabinetFeeders"] = {"location": "c01", "pageNumber": 15, "feeds": [
            {"kind": "Power", "sourceBreakerTag": "=LINE01+c01-15QF1", "sourceBreakerPart": "SE.A9F74316"}
        ]}
        bp["plcIpOverview"] = {"location": "c01", "pageNumber": 104, "entries": [
            {"deviceTag": "=LINE01+c01-150PLC1", "address": "192.0.2.10"}
        ]}
        bp["fieldLoops"] = {"location": "c01", "startPageCounter": 210, "entries": [
            {"kind": "Sensor3Wire", "deviceTag": "=LINE01+f01-210B1", "partNumber": "IFM.PT5404"}
        ]}
        bp["routingOverview"] = {"location": "c01", "pageNumber": 3}
        bp["reports"] = {"enabled": True}
        report2 = self.cli(bp)
        self.assertTrue(report2["passed"], report2)

        # Page collision between acInlets and acFeeders is caught
        bp["acInlets"].append({**deepcopy(bp["acInlets"][0]), "pageNumber": 11,
                               "breakerTag": "=LINE01+c01-11QF1"})
        bp["acFeeders"] = {"location": "c01", "startPageCounter": 11, "branches": [
            {"breakerTag": "=LINE01+c01-11QF2", "breakerPart": "SE.A9F74206", "poles": 2}
        ]}
        self.assert_fails_with(bp, "duplicatePageName")

    def test_duplicate_tag_conflicting_part_and_duplicate_device_id(self):
        # Declarative blueprint: same tag +c01-25QF1 with two different part numbers
        bp = load_json(TEMPLATES / "project-blueprint.example.json")
        bp["acFeeders"] = [
            {"location": "c01", "startPageCounter": 11, "branches": [
                {"breakerTag": "+c01-25QF1", "breakerPart": "SE.A9F74110", "poles": 1},
            ]},
            {"location": "c01", "startPageCounter": 12, "branches": [
                {"breakerTag": "=LINE01+c01-25QF1", "breakerPart": "SE.A9F74206", "poles": 2},
            ]},
        ]
        self.assert_fails_with(bp, "duplicateTagConflictingPart")

        # Same tag with SAME part across pages is allowed (distributed representation)
        bp["acFeeders"][1]["branches"][0]["breakerPart"] = "SE.A9F74110"
        self.assertTrue(self.cli(bp)["passed"])

        # *Pages spec: duplicate device.id is caught instead of silently overwritten
        spec = complete_spec()
        spec["devices"].append({"id": "plc", "tag": "100A9", "partNumber": "PLC-02"})
        self.assert_fails_with(spec, "duplicateDeviceId")

        # *Pages spec: duplicate canonical device tag with conflicting part numbers
        spec = complete_spec()
        spec["devices"].append({"id": "breaker-a", "tag": "+c09-25QF1", "partNumber": "SE.A9F74110"})
        spec["fieldPages"][0]["placements"].append(
            {"id": "p-b", "tag": "=DEMO+c09-25QF1", "partNumber": "SE.A9F74206"}
        )
        self.assert_fails_with(spec, "duplicateTagConflictingPart")

    def test_plc_di_do_role_mismatch_in_both_schemas(self):
        # Declarative: DigitalOutput on DI-only module 6ES7131
        bp = load_json(TEMPLATES / "project-blueprint.example.json")
        bp["plcStations"].append({
            "plant": "LINE01", "location": "c01", "startPageNumber": 160,
            "pageTitlePrefix": "DI 16x24VDC",
            "plcTag": "=LINE01+c01-160DI1",
            "plcPartNumber": "SIE.6ES7131-6BH01-0BA0",
            "channels": [
                {"role": "DigitalOutput", "plug": "X1", "pin": "1", "address": "Q4.0", "description": "Bad DO on DI"}
            ],
        })
        self.assert_fails_with(bp, "plcIoRoleMismatch")

        # Declarative: DigitalOutput mapped to %I input address
        bp2 = load_json(TEMPLATES / "project-blueprint.example.json")
        bp2["plcStations"][0]["channels"].append(
            {"role": "DigitalOutput", "plug": "X12", "pin": "9", "address": "%I9.0", "description": "Output on %I"}
        )
        self.assert_fails_with(bp2, "plcIoRoleMismatch")

        # Declarative: DigitalInput mapped to %Q output address / DO-only module 6ES7222
        bp3 = load_json(TEMPLATES / "project-blueprint.example.json")
        bp3["plcStations"].append({
            "plant": "LINE01", "location": "c01", "startPageNumber": 160,
            "pageTitlePrefix": "DQ 16x24VDC",
            "plcTag": "=LINE01+c01-160DO1",
            "plcPartNumber": "SIE.6ES7222-1BH32-0XB0",
            "channels": [
                {"role": "DigitalInput", "plug": "X1", "pin": "1", "address": "%Q8.0", "description": "Bad DI on DO"}
            ],
        })
        self.assert_fails_with(bp3, "plcIoRoleMismatch")

        # Explicit escape hatch suppresses mismatch
        bp3["plcStations"][-1]["channels"][0]["allowRoleMismatch"] = True
        self.assertTrue(self.cli(bp3)["passed"])

        # *Pages spec: DI mapped to %Q and DO on 6ES7221 DI module
        spec = complete_spec()
        spec["plcModulePages"][0]["points"][0]["address"] = "%Q4.0"
        self.assert_fails_with(spec, "plcIoRoleMismatch")
        spec2 = complete_spec()
        spec2["devices"].append({"id": "di-only", "tag": "151A1", "partNumber": "6ES7221-1BH32-0XB0"})
        spec2["plcModulePages"].append(page(151, "DI 16x", stationId="remote", moduleId="di-only", points=[
            {"id": "bad-do", "pin": "1", "direction": "DO", "address": "Q10.0", "functionText": "Wrong DO"}
        ]))
        self.assert_fails_with(spec2, "plcIoRoleMismatch")

    def test_unresolved_needs_user_decision_gating(self):
        # Non-empty unresolvedItems fails when allowProceduralFallback is false
        bp = load_json(TEMPLATES / "project-blueprint.example.json")
        bp["unresolvedItems"] = [{"code": "unconfirmed_part_model", "subject": "200YV1", "detail": "Pending"}]
        self.assert_fails_with(bp, "unresolvedUserDecisionParts")

        # Referenced resolvedPartsPath with needsUserDecision > 0 fails when allowProceduralFallback is false
        bp2 = load_json(TEMPLATES / "project-blueprint.example.json")
        resolved_file = self.work / "resolved-parts.json"
        resolved_file.write_text(json.dumps({
            "summary": {"needsUserDecision": 1},
            "items": [{"partNumber": "GEN.CUSTOM", "source": "needs_user_decision", "requiresUserDecision": True}],
        }), encoding="utf-8")
        bp2["project"]["resolvedPartsPath"] = "resolved-parts.json"
        self.assert_fails_with(bp2, "unresolvedUserDecisionParts")

        # Authorized procedural fallback allows proceeding
        bp2["project"]["allowProceduralFallback"] = True
        self.assertTrue(self.cli(bp2)["passed"])

    def test_hardcoded_assumptions_fixed(self):
        # 1. Non-24V DC power pages (12V, 48V, 110V) and FA/FB/FC/QA/CB protectors
        for volts in (12, 48, 110):
            with self.subTest(dc_volts=volts):
                spec = complete_spec()
                spec["devices"][0]["outputVoltageV"] = volts
                self.assertTrue(self.cli(spec)["passed"])
        spec_bad_v = complete_spec()
        spec_bad_v["devices"][0]["outputVoltageV"] = 400
        self.assert_fails_with(spec_bad_v, "invalidPowerSupplyVoltage")

        for prefix in ("FA1", "FB1", "FC1", "QA1", "CB1"):
            with self.subTest(protector=prefix):
                spec = complete_spec()
                prot_row = next(p for p in spec["powerPages"][0]["placements"] if p["id"] == "protector")
                prot_row["symbol"] = "GENERIC"
                prot_dev = next(d for d in spec["devices"] if d["id"] == prot_row["deviceId"])
                prot_dev.pop("type", None)
                prot_dev.pop("category", None)
                prot_dev["tag"] = f"=DEMO+c09-20{prefix}"
                prot_dev["name"] = f"Device {prefix}"
                self.assertTrue(self.cli(spec)["passed"])

        # 2. Integer PROFIBUS/Modbus address on network nodes/placements is NOT treated as IP
        spec = complete_spec()
        spec["networkPages"][0]["nodes"] = [{"id": "mb-slave", "address": 5}]
        spec["networkPages"][0]["placements"] = [{"id": "pb-node", "address": 12}]
        self.assertTrue(self.cli(spec)["passed"])

        # 3. Expanded _PANEL_SCALES (1, 3, 12, 15, 20) & custom frame logicalSizeMm
        spec = complete_spec()
        spec["drawingFrame"] = {
            "name": "CUSTOM_CORP_A4",
            "logicalSizeMm": {"width": 420, "height": 297},
            "innerBoxMm": {"x": 6, "y": 6, "width": 285, "height": 185},
        }
        spec["panelPages"][0]["scale"] = 3
        spec["panelPages"][0]["widthMm"] = 300
        spec["panelPages"][0]["heightMm"] = 250
        spec["panelPages"][0]["legendWidthMm"] = 60
        report = self.cli(spec)
        self.assertTrue(report["passed"], report)
        self.assertNotIn("panelScaleReview", {f["code"] for f in report["findings"]})

        # 4. doorPages included in check_panel_space
        spec = complete_spec()
        spec["doorPages"] = [page(805, "Door layout", layoutMode="explicit", widthMm=500, heightMm=500,
                                  scale=4, x=40, y=40, placements=[
                                      {"deviceId": "plc", "x": 450, "y": 250, "widthMm": 100, "heightMm": 80}
                                  ])]
        self.assert_fails_with(spec, "panelPlacementOutOfBounds")

    def test_declarative_schema_rejects_unknown_top_level_keys_and_invalid_enums(self):
        # 1) Unknown top-level key "standardReports" fails with helpful 'reports' hint
        bp = load_json(TEMPLATES / "project-blueprint.example.json")
        bp["standardReports"] = {"enabled": True}
        match = self.assert_fails_with(bp, "unknownTopLevelKey")
        self.assertIn("standardReports", match["message"])
        self.assertIn("reports", match["message"])

        # 2) Unknown top-level key "heatingZones" is rejected (heaters belong in fieldMechanisms)
        bp_hz = load_json(TEMPLATES / "project-blueprint.example.json")
        bp_hz["heatingZones"] = {"location": "c01", "zones": []}
        hz_match = self.assert_fails_with(bp_hz, "unknownTopLevelKey")
        self.assertIn("fieldMechanisms", hz_match["message"])

        # 3) Invalid drives.entries[0].kind = "ServoDrive" fails with Servo hint
        bp_drv = load_json(TEMPLATES / "project-blueprint.example.json")
        bp_drv["drives"]["entries"][0]["kind"] = "ServoDrive"
        drv_match = self.assert_fails_with(bp_drv, "invalidEnumValue")
        self.assertIn("DriveKind", drv_match["message"])
        self.assertIn("Servo", drv_match["message"])

        # 4) Invalid operatorDoors[0].devices[0].kind = "HmiTouchPanel" fails with HmiPanel hint
        bp_hmi = load_json(TEMPLATES / "project-blueprint.example.json")
        bp_hmi["operatorDoors"][0]["devices"][0]["kind"] = "HmiTouchPanel"
        hmi_match = self.assert_fails_with(bp_hmi, "invalidEnumValue")
        self.assertIn("OperatorDeviceKind", hmi_match["message"])
        self.assertIn("HmiPanel", hmi_match["message"])

        # 5) Invalid FieldLoopKind, FieldMechanismKind, SafetyControllerKind, AnalogSignalKind,
        #    AcInletLayoutStyle, PowerCombLayoutStyle are all caught
        enum_mutations = [
            ("FieldLoopKind", lambda b: b.__setitem__("fieldLoops", {
                "location": "c01", "startPageCounter": 210, "entries": [{"kind": "PneumaticValve"}],
            })),
            ("FieldMechanismKind", lambda b: b["fieldMechanisms"]["entries"][0].__setitem__("kind", "PneumaticCylinder")),
            ("SafetyControllerKind", lambda b: b["safety"].__setitem__("controllerKind", "SafetyModule")),
            ("AnalogSignalKind", lambda b: b["plcStations"][0].__setitem__("analogChannels", [
                {"signalKind": "Current4To20mA"},
            ])),
            ("AcInletLayoutStyle", lambda b: b["acInlets"][0].__setitem__("layoutStyle", "BottomToTop")),
            ("PowerCombLayoutStyle", lambda b: b["dcPowerTree"]["supplies"][0]["comb"].__setitem__("layoutStyle", "SideBySide")),
        ]
        for enum_name, mutate in enum_mutations:
            with self.subTest(enum_name=enum_name):
                candidate = load_json(TEMPLATES / "project-blueprint.example.json")
                mutate(candidate)
                err = self.assert_fails_with(candidate, "invalidEnumValue")
                self.assertIn(enum_name, err["message"])

        # 6) Case-insensitive and separator-tolerant valid enums pass (matching C# TryParseEnum)
        bp_ci = load_json(TEMPLATES / "project-blueprint.example.json")
        bp_ci["drives"]["entries"][0]["kind"] = "direct_on_line"
        bp_ci["operatorDoors"][0]["devices"][0]["kind"] = "hmi-panel"
        bp_ci["safety"]["controllerKind"] = "safety_relay"
        bp_ci["acInlets"][0]["layoutStyle"] = "r05-bottom-up"
        bp_ci["dcPowerTree"]["supplies"][0]["comb"]["layoutStyle"] = "r05_industrial"
        self.assertTrue(self.cli(bp_ci)["passed"])

    def test_declarative_schema_constants_stay_in_sync_with_csharp_sources(self):
        from scripts import check_blueprint

        api_kit = ROOT / "runtime" / "eplan-api-kit"
        orch_text = (api_kit / "EplanSchematicDsl.ProjectOrchestrator.cs").read_text(encoding="utf-8-sig")
        keys_match = re.search(r"AllowedTopLevelKeys\s*=.*?\{([^}]*)\}", orch_text, re.S)
        self.assertIsNotNone(keys_match)
        cs_top_keys = set(re.findall(r'"([^"]+)"', keys_match.group(1)))
        self.assertEqual(set(check_blueprint.ALLOWED_TOP_LEVEL_KEYS), cs_top_keys)

        cs_enums = {}
        for cs_path in sorted(api_kit.glob("EplanSchematicDsl*.cs")):
            text = cs_path.read_text(encoding="utf-8-sig")
            for m in re.finditer(r"public\s+enum\s+(\w+)\s*\{([^}]*)\}", text, re.S):
                body = re.sub(r"//.*", "", m.group(2))
                body = re.sub(r"/\*.*?\*/", "", body, flags=re.S)
                members = tuple(tok.strip().split("=")[0].strip() for tok in body.split(",") if tok.strip())
                cs_enums[m.group(1)] = members

        for enum_name, py_members in check_blueprint.DECLARATIVE_ENUMS.items():
            with self.subTest(enum_name=enum_name):
                self.assertIn(enum_name, cs_enums, f"Enum {enum_name} missing from C# sources")
                self.assertEqual(py_members, cs_enums[enum_name])


if __name__ == "__main__":
    unittest.main()
