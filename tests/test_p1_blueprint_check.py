"""CLI regression tests for the offline blueprint gate."""
from collections import Counter
from copy import deepcopy
import json
from pathlib import Path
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


if __name__ == "__main__":
    unittest.main()
