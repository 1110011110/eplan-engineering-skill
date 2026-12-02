import hashlib
import json
from pathlib import Path
import tempfile
import unittest

import openpyxl

from scripts import compile_intake_to_spec as spec
from scripts import generate_intake_template, query_catalog


class ProjectSpecTests(unittest.TestCase):
    def test_shared_catalog_lookup_and_local_override(self):
        original = query_catalog.load_catalog()
        supply = query_catalog.find_part(original, "ndr-120-24", "Mean Well")
        self.assertEqual(supply["dimensionsMm"]["width"], 40)
        self.assertIsNone(query_catalog.find_part(original, "S6-L-P124", "INO"))
        with tempfile.TemporaryDirectory() as dirname:
            path = Path(dirname) / query_catalog.LOCAL_CATALOG
            path.write_text(json.dumps({"schemaVersion": 1, "parts": [
                {"brand": "MEAN WELL", "orderNumber": "NDR-120-24",
                 "eplanPartNumber": "LOCAL.NDR-120-24", "dimensionsMm": {"depth": 114}}
            ]}), encoding="utf-8")
            result = query_catalog.find_part(query_catalog.load_catalog(project=path), "NDR-120-24", "MW")
        self.assertEqual(result["dimensionsMm"], {"width": 40, "height": 125.2, "depth": 114})
        self.assertEqual(result["catalogScope"], "project")

    def test_formal_input_and_missing_evidence_across_all_page_types(self):
        with tempfile.TemporaryDirectory() as dirname:
            path = Path(dirname) / "intake.xlsx"
            generate_intake_template.generate(path, include_examples=False)
            book = openpyxl.load_workbook(path)

            def put(sheet, row, values):
                for column, value in values.items():
                    book[sheet].cell(row, column + 1, value)

            put("设备工位", 7, {0: "正式", 1: "DEMO", 2: "LINE", 3: "Demo", 4: "Test", 6: "Workshop"})
            put("箱柜", 7, {0: "正式", 1: "c01", 2: "Cabinet", 3: "主电柜", 4: "DEMO", 6: "Floor", 7: "无"})
            for row, ident, category, model, brand, face in [
                (7, "PS1", "电源", "NDR-120-24", "MW", "柜内"),
                (8, "SW1", "交换机", "6GK5008-0BA10-1AB2", "SIE", "柜内"),
                (9, "DRV1", "伺服驱动器", "SV660FS5R5I-FS", "INO", "柜内"),
                (10, "M1", "电机", "MS1H4-75B30CB-V334R", "INO", "设备现场"),
                (11, "IO1", "IO模块", "6ES7288-2DT16-0AA0", "SIE", "柜内"),
                (12, "HMI1", "HMI", "6AV2128-3KB06-0AX0", "SIE", "柜门"),
            ]:
                put("器件", row, {0: "正式", 1: ident, 2: "DEMO", 3: "c01", 4: face, 6: category,
                                 7: ident, 8: "已确定", 9: model, 10: brand})
            for row, ident, kind, parent, endpoint in [
                (7, "SUPPLY", "24V电源输出", "", "PS1:+V"),
                (8, "BRANCH", "24V支路", "SUPPLY", "XT1:1"),
                (9, "FIELD", "24V支路", "BRANCH", "XT2:2"),
            ]:
                put("电源分支", row, {0: "正式", 1: ident, 2: kind, 3: parent, 5: endpoint,
                                      6: "c01", 7: "IO1", 8: 24, 9: "+/0V"})
            put("电缆网络", 7, {0: "正式", 1: "W1", 2: "PROFINET", 3: "SW1", 4: "P1", 5: "DRV1", 6: "CN3"})
            put("电缆网络", 8, {0: "正式", 1: "W2", 2: "其他", 3: "SW1", 4: "P2", 5: "IO1", 6: "P1"})
            put("驱动电机", 7, {0: "正式", 1: "AX1", 2: "DRV1", 3: "M1", 4: "其他", 5: "PROFINET",
                                  9: "AC1", 10: "有，见配套资料", 13: "Safety evidence missing"})
            put("PLC与模块", 7, {0: "正式", 1: "IO1", 2: "普通模块"})
            put("信号点位", 7, {0: "正式", 1: "P1", 3: "Input", 4: "DI", 8: "IO1", 10: "I0.0", 11: "实际使用"})
            put("器件", 13, {0: "示例", 1: "EX_SKIP", 9: "IGNORED"})
            book.save(path)
            book.close()
            original = hashlib.sha256(path.read_bytes()).hexdigest()
            policy = spec.read_object(spec.DEFAULT_RULES)
            catalog = query_catalog.load_catalog()
            project = spec.compile_spec(path, policy, catalog)
            reviewed = spec.compile_spec(path, policy, catalog, project_overrides={"generation": {"pages": {
                "panel:c01": {"page": "=DEMO+c01/805", "widthMm": 600, "heightMm": 450, "scale": 4,
                              "placements": [{"deviceId": "IO1", "x": 40, "y": 100}]}
            }}})
            self.assertEqual(original, hashlib.sha256(path.read_bytes()).hexdigest())
        self.assertEqual([len(project[key]) for key in spec.PAGE_KINDS], [1, 1, 1, 1, 1])
        self.assertEqual(project["powerPages"][0]["branches"][1]["proposedDesignations"]["positive"], "24V010101")
        self.assertFalse(project["servoPages"][0]["stoChannels"])
        self.assertNotIn("pin", project["plcModulePages"][0]["points"][0])
        self.assertFalse(project["panelPages"][0]["placements"])
        self.assertTrue(project["unresolvedItems"])
        self.assertIn("switch_cable_requires_explicit_purpose", {item["reason"] for item in project["unresolvedItems"]})
        self.assertEqual([link["id"] for link in project["networkPages"][0]["links"]], ["W1"])
        self.assertEqual(len(project["devices"]), 6)
        self.assertNotIn("HMI1", project["panelPages"][0]["deviceIds"])
        self.assertEqual(reviewed["panelPages"][0]["page"], "=DEMO+c01/805")
        self.assertNotIn("panel_needs_exact_usable_area_and_rail_coordinates",
                         {item["reason"] for item in reviewed["unresolvedItems"]})

    def test_example_has_all_five_page_types_and_unique_device_ids(self):
        example = spec.read_object(spec.SKILL_ROOT / "templates/project-spec.example.json")
        self.assertEqual(example["schemaVersion"], 1)
        self.assertEqual([len(example[key]) for key in spec.PAGE_KINDS], [1, 1, 1, 1, 1])
        self.assertEqual(len({dev["id"] for dev in example["devices"]}), len(example["devices"]))
