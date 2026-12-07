import json
from pathlib import Path
import unittest


ROOT = Path(__file__).resolve().parents[1]


class DefaultDrawingRulesTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        paths = (
            ROOT / "rules" / "default-drawing-rules.json",
            ROOT / "templates" / "project-standard-overrides.example.json",
        )
        cls.rules, cls.example = [
            json.loads(path.read_text(encoding="utf-8")) for path in paths
        ]

    def test_page_bands_cover_every_page_number_and_match_example(self):
        self.assertEqual(self.rules["schemaVersion"], 1)
        self.assertEqual(self.rules["drawingFrame"]["paperSizeMm"], {"width": 297, "height": 210})
        bands = self.rules["pageBands"]
        expected_start = 1
        for band in bands[:-1]:
            self.assertEqual(band["start"], expected_start)
            self.assertGreaterEqual(band["end"], band["start"])
            expected_start = band["end"] + 1
        self.assertEqual(bands[-1]["start"], expected_start)
        self.assertIsNone(bands[-1]["end"])
        self.assertEqual(
            [(band["start"], band["end"]) for band in bands],
            [(band["start"], band["end"]) for band in self.example["pageBands"]],
        )

    def test_power_branch_keeps_its_parent_and_star_fits_each_topology(self):
        power = self.rules["powerNumbering"]
        group = power["groupSupply"].format(group=2)
        branch = power["branch"].format(groupDesignation=group, branch=1)
        segment = power["transferGroup"].format(branchDesignation=branch, segment=7)
        self.assertEqual((group, branch, segment), ("24V02", "24V0201", "24V020107"))
        self.assertTrue(self.rules["drawing"]["dcPowerPageLayout"]["one_psu_per_page"])
        points = self.rules["interruptions"]
        self.assertEqual(points["pointToPoint"]["pointCount"], 2)
        self.assertFalse(points["pointToPoint"]["isStarSource"])
        self.assertEqual(points["centralizedStar"]["minimumPointCount"], 3)
        self.assertTrue(points["centralizedStar"]["isStarSource"])
        self.assertEqual(points["centralizedStar"]["sourceCount"], 1)

    def test_layout_example_preserves_expansion_and_same_row_network_placement(self):
        panel = self.rules["panelLayout"]
        self.assertEqual(panel["mountingPanelPage"], 800)
        self.assertEqual(panel["articleMacroRepresentationType"], 6)
        expansion = panel["plcIoExpansion"]
        self.assertEqual(expansion["side"], "right")
        for flag in (
            "reserveWhenRailSpaceAvailable",
            "continuousRail",
            "markWithDashedFrame",
            "preferNetworkDevicesSameRow",
        ):
            self.assertIs(expansion[flag], True, flag)
        for key, value in self.example["panelLayout"]["plcIoExpansion"].items():
            self.assertEqual(expansion[key], value, key)
        self.assertEqual(self.rules["embeddedPanelReport"]["descriptionPropertyId"], 20011)
        self.assertEqual(len(self.rules["embeddedPanelReport"]["columns"]), 4)

    def test_visual_default_thresholds_have_compatible_override_types(self):
        visual = self.rules["qa"]["visual"]
        for key, value in self.example["qa"]["visual"].items():
            self.assertEqual(visual[key], value, key)
        self.assertEqual(visual["maximumPanelStrokePt"], 0.8)
        self.assertEqual(visual["maxCenterOffsetMm"], {"x": 8, "y": 10})
        self.assertEqual(visual["minimumMarginMm"], {"normal": 8, "dense": 6})
        self.assertEqual(visual["minimumJumpCoverage"], 1.0)
        self.assertTrue(visual["draftPhrases"])
        self.assertEqual(
            visual["minimumMarginMm"]["normal"],
            self.rules["pdfExport"]["minimumNormalMarginMm"],
        )

    def test_native_gate_matches_required_part_and_cable_properties(self):
        parts = self.rules["drawing"]["visiblePartNumbers"]
        self.assertEqual((parts["propertyId"], parts["propertyIndex"]), (20100, 1))
        self.assertEqual(parts["property"], "FUNC_ARTICLE_PARTNR[1]")
        self.assertEqual(self.rules["cableDefaults"]["properties"]["type"], "FUNC_CABLETYPE")
        native = self.rules["qa"]["native"]
        for name in ("zeroConn", "dupMainCables", "openBrkPins", "singleSideTerms", "unpairedIP"):
            self.assertEqual(native[name], 0)

    def test_missing_part_policy_and_r05_visual_defaults(self):
        graphics = self.rules["partGraphics"]
        self.assertEqual(graphics["missingPartPolicy"], "ask_user_before_procedural")
        self.assertIs(graphics["allowSilentProceduralFallback"], False)
        self.assertEqual(graphics["missingPartExitCode"], 3)
        self.assertEqual(graphics["missingPartStatus"], "needs_user_decision")
        self.assertEqual(graphics["missingPartConstructorError"], "MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED")
        self.assertEqual(
            graphics["userApprovedProceduralFlags"],
            ["--user-approved-procedural", "--allow-procedural-fallback"],
        )
        self.assertEqual(len(graphics["missingPartUserOptions"]), 3)
        gates = self.rules["antiDegradationGates"]
        self.assertEqual(gates["missingPartPolicy"], "ask_user_before_procedural")
        self.assertIs(gates["allowSilentProceduralFallback"], False)

        self.assertEqual(self.rules["acNumbering"]["inletDirection"], "bottom_up")
        self.assertIs(self.rules["acNumbering"]["lightningWarningBox"], True)
        self.assertIs(self.rules["drawing"]["dcPowerPageLayout"]["slashWireGaugeMarkers"], True)
        self.assertIs(self.rules["panelLayout"]["ductCrossLine"], True)
        self.assertEqual(self.rules["panelLayout"]["defaultWireDuctSizeMm"], {"width": 40, "height": 60})
        self.assertIs(self.rules["panelLayout"]["alternatingDenseItemNumbers"], True)
        defaults = self.rules["drawing"]["r05VisualDefaults"]
        self.assertEqual(defaults["inletDirection"], "bottom_up")
        self.assertIs(defaults["ductCrossLine"], True)
        self.assertIs(defaults["safetyCompactLeftMiddleTop24VRail"], True)

    def test_universal_device_codes_and_dc_voltages_documented(self):
        codes = self.rules["drawing"]["deviceTag"]["codes"]
        for code in ("QA", "FA", "FB", "FC", "CB", "KF", "BG", "PF", "GW", "DQ", "AQ"):
            self.assertIn(code, codes, code)
        self.assertEqual(self.rules["powerNumbering"]["supportedDcVoltagesV"], [12, 24, 48, 110])
        self.assertEqual(self.rules["structure"]["fieldLocationPattern"], "f[0-9]{2}")
        self.assertIs(self.rules["structure"]["customLocationNamesAllowed"], True)


if __name__ == "__main__":
    unittest.main()
