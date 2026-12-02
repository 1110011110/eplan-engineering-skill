"""Validate reports from isolated EPLAN upgrade fixtures when supplied."""

import json
import os
from pathlib import Path
import unittest


EVIDENCE = os.environ.get("EPLAN_NATIVE_RELEASE_GENERATOR_QA")


@unittest.skipUnless(EVIDENCE, "Requires isolated EPLAN 2027 generator evidence")
class NativeGenerationUpgradeTests(unittest.TestCase):
    def result(self, case):
        report = Path(EVIDENCE) / case
        path = report / "generate.json"
        generation = json.loads(path.read_text(encoding="utf-8-sig"))["result"]["generation"]
        self.assertTrue(generation["passed"], generation)
        self.assertEqual(len(generation["pages"]), 1)
        visual = json.loads((report / "visual.json").read_text(encoding="utf-8-sig"))
        self.assertTrue(visual["passed"], visual["issues"])
        self.assertEqual(visual["outOfFrameItems"], 0)
        return generation["pages"][0]

    def test_panel_packs_narrow_native_placements_at_actual_gap(self):
        panel = self.result("panel")
        self.assertEqual(panel["kind"], "panelPages")
        self.assertEqual(panel["nativeFunctions"], 3)
        self.assertEqual(panel["layoutEvidence"]["placed"], 2)
        self.assertEqual(panel["layoutEvidence"]["deviceGapMm"], 0)
        self.assertEqual(panel["layoutEvidence"]["wireDucts"], 1)
        self.assertEqual(panel["layoutEvidence"]["terminalStrips"], 1)

    def test_dual_servo_harness_associations(self):
        servo = self.result("servo")
        self.assertEqual(servo["layoutEvidence"]["harnesses"], 2)
        self.assertEqual(servo["layoutEvidence"]["strands"], 6)
        self.assertEqual(servo["layoutEvidence"]["safetyChannels"], 2)
        self.assertEqual(servo["nativeConnections"], 9)

    def test_macro_network_accepts_its_spare_and_power_points(self):
        network = self.result("network")
        self.assertEqual(network["layoutEvidence"]["expectedConnections"], 2)
        self.assertEqual(network["layoutEvidence"]["unusedNativeMacroPins"], 2)
        self.assertEqual(network["nativeConnections"], 2)

    def test_new_circuit_families_create_connected_native_pages(self):
        for section, expected in (("acPowerPages", 3), ("safetyPages", 2), ("fieldPages", 2)):
            with self.subTest(section=section):
                page = self.result(section)
                self.assertEqual(page["kind"], section)
                self.assertEqual(page["nativeConnections"], expected)
                self.assertEqual(page["layoutEvidence"]["family"], section)
        field = self.result("fieldPages")
        self.assertEqual(field["layoutEvidence"]["valveCables"], 1)
