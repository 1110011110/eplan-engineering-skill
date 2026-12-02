import json
import unittest
from pathlib import Path

from scripts import qa_pdf_visual


ROOT = Path(__file__).resolve().parents[1]


class GoldenExampleTests(unittest.TestCase):
    def setUp(self):
        self.spec = json.loads((ROOT / "templates/project-spec.example.json").read_text(encoding="utf-8"))

    def test_servo_has_all_six_native_strands_and_two_distinct_sto_paths(self):
        servo = self.spec["servoPages"][0]
        harness = servo["harnesses"][0]
        endpoints = {placement["id"]: placement for placement in servo["placements"]}
        motor_pins = {
            strand["core"]: endpoints[strand["to"]["id"]]["pins"][0] for strand in harness["strands"]
        }
        self.assertEqual(motor_pins, {"U": "4", "V": "3", "W": "2", "PE": "1", "5": "5", "6": "6"})
        self.assertEqual(harness["wireCount"], len(motor_pins))
        self.assertEqual({row["from"]["pin"] for row in servo["stoChannels"]}, {"14", "34"})
        self.assertEqual({row["to"]["pin"] for row in servo["stoChannels"]}, {"CN6:3", "CN6:4"})
        self.assertTrue(all(
            endpoints[strand["from"]["id"]]["x"] == strand["x"] == endpoints[strand["to"]["id"]]["x"]
            for strand in harness["strands"]
        ))

    def test_visual_example_changes_geometry_without_changing_gate_thresholds(self):
        standards = ROOT / "rules/default-drawing-rules.json"
        profile = ROOT / "templates/project-spec.example-visual.json"
        default = qa_pdf_visual.settings(standards, None)
        example = qa_pdf_visual.settings(standards, profile)
        self.assertEqual(example["qa"], default["qa"])
        self.assertEqual(
            example["drawingFrame"]["innerBoxMm"],
            {"x": 30, "y": 15, "width": 247, "height": 153},
        )
        network = self.spec["networkPages"][0]
        self.assertFalse(Path(network["placements"][0]["schematicMacroPath"]).is_absolute())
        self.assertEqual(network["links"][0]["wireCount"], 8)
        self.assertTrue(all(row["macroFromArticle"] for row in self.spec["panelPages"][0]["placements"]))

    def test_negative_native_fixture_preserves_the_expected_route_and_reverses_its_pin(self):
        fixture = json.loads((ROOT / "tests/fixtures/native-open-pin.json").read_text(encoding="utf-8"))
        branch = next(row for row in self.spec["powerPages"] if row["page"] == fixture["page"])
        endpoint = next(row for row in branch["placements"] if row["id"] == fixture["placementId"])
        self.assertTrue(any(route["to"]["id"] == endpoint["id"] for route in branch["wireRoutes"]))
        self.assertEqual(endpoint["variant"], 0)
        self.assertEqual(fixture["properties"], {"variant": 2})
        self.assertEqual(fixture["expectedExitCode"], 2)
