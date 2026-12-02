from contextlib import closing, redirect_stdout
import hashlib
from io import StringIO
import json
from pathlib import Path
import tempfile
from types import SimpleNamespace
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
            auto = spec.read_object(spec.SKILL_ROOT / "templates/project-spec.example-auto-power.json")["powerPages"][0]
            auto.pop("page")
            reviewed = spec.compile_spec(path, policy, catalog, project_overrides={"generation": {"pages": {
                "panel:c01": {"page": "=DEMO+c01/800", "widthMm": 600, "heightMm": 450, "scale": 4,
                              "placements": [{"deviceId": "IO1", "x": 40, "y": 100}]},
                "power:c01:PS1": auto,
            }}})
            self.assertEqual(original, hashlib.sha256(path.read_bytes()).hexdigest())
        present = {"powerPages", "networkPages", "servoPages", "plcModulePages", "panelPages", "doorPages", "operatorPages"}
        self.assertEqual({key for key in spec.PAGE_KINDS if project[key]}, present)
        self.assertEqual(project["powerPages"][0]["branches"][1]["proposedDesignations"]["positive"], "24V010101")
        self.assertFalse(project["servoPages"][0]["stoChannels"])
        self.assertNotIn("pin", project["plcModulePages"][0]["points"][0])
        self.assertFalse(project["panelPages"][0]["placements"])
        self.assertTrue(project["unresolvedItems"])
        self.assertIn("switch_cable_requires_explicit_purpose", {item["reason"] for item in project["unresolvedItems"]})
        self.assertEqual([link["id"] for link in project["networkPages"][0]["links"]], ["W1"])
        self.assertEqual(len(project["devices"]), 6)
        self.assertNotIn("HMI1", project["panelPages"][0]["deviceIds"])
        self.assertEqual(reviewed["panelPages"][0]["page"], "=DEMO+c01/800")
        self.assertEqual(project["doorPages"][0]["page"], "=DEMO+c01/805")
        panel_gaps = {item.get("item") for item in reviewed["unresolvedItems"]
                      if item["reason"] == "panel_needs_exact_usable_area_and_rail_coordinates"}
        self.assertEqual(panel_gaps, {"door:c01"})
        power = reviewed["powerPages"][0]
        self.assertEqual(power["layoutMode"], "auto")
        self.assertEqual(power["powerTopology"], auto["powerTopology"])
        self.assertNotIn("wireRoutes", power)
        self.assertNotIn("power_group_and_terminal_paths_require_confirmation",
                         {item["reason"] for item in reviewed["unresolvedItems"]})
        self.assertNotIn("power_auto_topology_requires_verified_pins",
                         {item["reason"] for item in reviewed["unresolvedItems"]})

    def test_auto_power_requires_checked_pin_references_without_manual_geometry(self):
        example = spec.read_object(spec.SKILL_ROOT / "templates/project-spec.example-auto-power.json")["powerPages"][0]
        self.assertTrue(spec.confirmed_auto_power(example))
        self.assertFalse(spec.confirmed_auto_power({**example, "wireRoutes": [{"from": {"id": "other"}}]}))
        self.assertFalse(spec.confirmed_auto_power({**example, "powerTopology": {}}))
        self.assertFalse(spec.confirmed_auto_power({**example, "placements": [
            {**example["placements"][0], "x": 20}, *example["placements"][1:]]}))

    def test_cli_compiles_formal_24v_topology_without_coordinates(self):
        with tempfile.TemporaryDirectory() as dirname:
            root = Path(dirname)
            workbook = root / "intake.xlsx"
            catalog = root / "approved-parts.json"
            output = root / "spec.json"
            generate_intake_template.generate(workbook, include_examples=False)
            with closing(openpyxl.load_workbook(workbook)) as book:
                def put(sheet, row, fields):
                    for index, value in fields.items():
                        book[sheet].cell(row, index + 1, value)

                put("设备工位", 7, {0: "正式", 1: "DEMO", 2: "LINE", 3: "DC field box", 4: "Test", 6: "Workshop"})
                put("箱柜", 7, {0: "正式", 1: "b01", 2: "Field box", 3: "现场接线盒", 4: "DEMO", 6: "Floor", 7: "无",
                                 8: "BOX-24V-01"})
                for row, ident, role, model, brand, tag in (
                    (7, "PS1", "电源", "NDR-120-24", "MW", "20PS1"),
                    (8, "QF1", "保护器件", "A9F74106", "SE", "20QF1"),
                    (9, "K1", "继电器", "RXG12BD", "SE", "20K1"),
                ):
                    put("器件", row, {0: "正式", 1: ident, 2: "DEMO", 3: "b01", 4: "柜内", 6: role,
                                     7: ident, 8: "已确定", 9: model, 10: brand, 13: tag})
                common = {0: "正式", 4: "b01", 6: "b01", 8: 24, 9: "DC +/0V", 12: "PS1:-V", 15: "箱内配线"}
                put("电源分支", 7, {**common, 1: "ROOT24", 2: "24V电源输出", 5: "PS1:+V", 7: "QF1", 11: "QF1"})
                put("电源分支", 8, {**common, 1: "BR01", 2: "24V供电支路", 3: "ROOT24", 5: "QF1:2", 7: "K1", 11: "QF1"})
                book.save(workbook)
            before = hashlib.sha256(workbook.read_bytes()).hexdigest()
            parts = [
                {"brand": "MW", "orderNumber": "NDR-120-24", "eplanPartNumber": "MWP.NDR-120-24", "variant": "1"},
                {"brand": "SE", "orderNumber": "A9F74106", "eplanPartNumber": "SE.A9F74106", "variant": "1", "exact": True,
                 "autoPower": {"role": "protector", "input": "1", "output": "2", "pinEvidence": "Approved DC breaker marking"}},
                {"brand": "SE", "orderNumber": "RXG12BD", "eplanPartNumber": "SE.RXG12BD", "variant": "1",
                 "autoPower": {"role": "load", "positive": "A1", "return": "A2", "pinEvidence": "Approved socket and diode orientation"}},
            ]
            catalog.write_text(json.dumps({"schemaVersion": 1, "parts": parts}), encoding="utf-8")
            overrides = root / "reviewed-overrides.json"
            overrides.write_text(json.dumps({"generation": {"pages": {
                "panel:b01": {"widthMm": 400, "heightMm": 300, "scale": 2, "placements": [
                    {"deviceId": ident, "macroFromArticle": True} for ident in ("PS1", "QF1", "K1")],
                    "rails": [{"id": "verified-rail", "deviceIds": ["PS1", "QF1", "K1"]}]}
            }}}), encoding="utf-8")
            with redirect_stdout(StringIO()):
                self.assertEqual(spec.main(["--workbook", str(workbook), "--output", str(output),
                                            "--parts-overrides", str(catalog), "--overrides", str(overrides),
                                            "--layout-mode", "auto"]), 0)
            compiled = json.loads(output.read_text(encoding="utf-8"))
            self.assertEqual(compiled["unresolvedItems"], [])
            self.assertEqual(len(compiled["powerPages"]), 1)
            power = compiled["powerPages"][0]
            self.assertEqual(power["layoutMode"], "auto")
            self.assertEqual(power["page"], "=DEMO+b01/20")
            self.assertEqual(power["deviceIds"], ["PS1", "QF1", "K1"])
            self.assertEqual(power["group"], 1)
            self.assertEqual(power["powerTopology"], {
                "sourceReturn": {"id": "PS1:-V", "pin": "-V"}, "sourcePositive": {"id": "PS1:+V", "pin": "+V"},
                "positiveProtection": {"input": {"id": "QF1", "pin": "1"}, "output": {"id": "QF1", "pin": "2"}},
            })
            self.assertEqual(len(power["placements"]), 5)
            self.assertEqual(len(power["branches"]), 1)
            self.assertEqual(power["branches"][0]["positive"], "K1:A1")
            self.assertEqual(power["branches"][0]["return"], "K1:A2")
            self.assertNotIn("wireRoutes", power)
            self.assertTrue(all(not {"x", "y", "box"} & row.keys() for row in power["placements"]))
            self.assertEqual(before, hashlib.sha256(workbook.read_bytes()).hexdigest())

            policy = spec.read_object(spec.DEFAULT_RULES)
            without_verified_parts = spec.compile_spec(workbook, policy, query_catalog.load_catalog(), layout_mode="auto")
            self.assertIn("24v_auto_requires_verified_protector_pinout",
                          {issue["reason"] for issue in without_verified_parts["unresolvedItems"]})
            self.assertNotIn("placements", without_verified_parts["powerPages"][0])
            explicit = spec.compile_spec(workbook, policy, query_catalog.load_catalog(project=catalog), layout_mode="explicit")
            self.assertEqual(explicit["powerPages"][0]["layoutMode"], "explicit")
            self.assertNotIn("powerTopology", explicit["powerPages"][0])

            cross_cabinet = root / "cross-cabinet.xlsx"
            with closing(openpyxl.load_workbook(workbook)) as book:
                cabinet = book["箱柜"]
                for column in range(1, 10):
                    cabinet.cell(8, column, cabinet.cell(7, column).value)
                cabinet.cell(8, 2, "b02")
                book["电源分支"].cell(8, 7, "b02")
                book.save(cross_cabinet)
            rejected = spec.compile_spec(cross_cabinet, policy, query_catalog.load_catalog(project=catalog),
                                         layout_mode="auto")
            self.assertIn("24v_auto_requires_same_cabinet_direct_branches",
                          {issue["reason"] for issue in rejected["unresolvedItems"]})
            self.assertNotIn("powerTopology", rejected["powerPages"][0])

    def test_example_has_all_five_page_types_and_unique_device_ids(self):
        example = spec.read_object(spec.SKILL_ROOT / "templates/project-spec.example.json")
        self.assertEqual(example["schemaVersion"], 1)
        self.assertEqual({key for key in spec.PAGE_KINDS if example.get(key)}, {
            "powerPages", "networkPages", "servoPages", "plcModulePages", "panelPages"})
        self.assertEqual(len({dev["id"] for dev in example["devices"]}), len(example["devices"]))

    def test_formal_ac_motor_safety_field_and_multi_switch_pages_are_retained(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "intake.xlsx"
            generate_intake_template.generate(path, include_examples=False)
            with closing(openpyxl.load_workbook(path)) as book:
                def put(sheet, row, values):
                    for column, value in values.items():
                        book[sheet].cell(row, column + 1, value)

                put("设备工位", 7, {0: "正式", 1: "DEMO", 2: "LINE", 3: "Assembly", 4: "Test", 6: "Floor"})
                put("箱柜", 7, {0: "正式", 1: "CA1", 2: "Main cabinet", 3: "主电柜", 4: "DEMO", 6: "Floor", 7: "无"})
                devices = [("SW1", "交换机", "柜内"), ("SW2", "交换机", "柜内"),
                           ("DRV", "变频器", "柜内"), ("MOTOR", "电机", "设备现场"),
                           ("SENSOR", "传感器", "设备现场"), ("HMI", "HMI", "柜门"),
                           ("SAFE", "安全继电器", "柜内")]
                for index, (ident, category, face) in enumerate(devices, 7):
                    put("器件", index, {0: "正式", 1: ident, 2: "DEMO", 3: "CA1", 4: face, 5: "Station",
                                       6: category, 7: ident, 8: "待确认", 13: ident})
                put("电源分支", 7, {0: "正式", 1: "AC1", 2: "交流进线", 4: "CA1", 5: "MAINS:L1/L2/L3",
                                    6: "CA1", 7: "DRV", 8: 380, 9: "3P+PE", 13: "PE terminal"})
                put("驱动电机", 7, {0: "正式", 1: "AX1", 2: "DRV", 3: "MOTOR", 4: "变频", 9: "AC1"})
                put("安全功能", 7, {0: "正式", 1: "SF1", 2: "Emergency stop", 3: "HMI",
                                    5: "CH1", 6: "CH2", 7: "SAFE", 8: "AX1", 15: "Checked source"})
                for index, (source, target, port) in enumerate((("SW1", "DRV", "P1"), ("SW2", "HMI", "P1"),
                                                               ("DRV", "HMI", "P2")), 7):
                    put("电缆网络", index, {0: "正式", 1: f"W{index}", 2: "PROFINET", 3: source, 4: port,
                                           5: target, 6: port, 9: "CAT6", 14: "Reviewed interface"})
                book.save(path)
            result = spec.compile_spec(path, spec.read_object(spec.DEFAULT_RULES), query_catalog.load_catalog(),
                                       layout_mode="auto")
            for family, page in {"acPowerPages": 10, "motorPages": 50, "fieldPages": 200, "safetyPages": 600,
                                 "operatorPages": 700, "panelPages": 800, "doorPages": 805}.items():
                self.assertEqual(result[family][0]["page"], f"=DEMO+CA1/{page}")
                self.assertEqual(result[family][0]["layoutMode"], "auto")
            self.assertEqual({row["switchId"] for row in result["networkPages"]}, {None, "SW1", "SW2"})
            self.assertEqual(result["acPowerPages"][0]["branches"][0]["voltage"], 380)
            self.assertFalse(result["servoPages"])
            self.assertFalse(result["fieldPages"][0].get("circuitTopology"))
            self.assertTrue(result["unresolvedItems"])

    def test_two_formal_harnesses_resolve_reviewed_native_pins(self):
        placements = [{"id": f"{device}-{pin}", "deviceId": device, "pins": [pin], "pinEvidence": "Reviewed"}
                      for device in ("DRIVE", "MOTOR") for pin in ("1", "2", "3", "4")]
        def interfaces(pins):
            return [{"sourceDeviceId": "MOTOR", "sourcePort": "P", "sourcePin": pin,
                     "targetDeviceId": "DRIVE", "targetPort": "P", "targetPin": pin,
                     "core": pin, "signal": f"signal-{pin}", "pinEvidence": "Approved pin list"} for pin in pins]

        page = {"page": "=DEMO+CA1/50", "placements": placements, "harnesses": [
            {"id": "POWER", "interfaces": interfaces(("1", "2"))},
            {"id": "ENCODER", "interfaces": interfaces(("3", "4"))}]}
        record = SimpleNamespace(at=lambda index: {9: "CABLE", 10: "2"}.get(index, ""))
        catalog = {("EXACT", "CABLE"): {"exact": True, "eplanPartNumber": "EXACT.CABLE", "variant": "1"}}
        spec.fill_servo_strands(page, {"POWER": record, "ENCODER": record}, "DRIVE", "MOTOR", catalog)
        self.assertEqual([harness["tag"] for harness in page["harnesses"]], ["50W1", "50W2"])
        self.assertEqual(page["harnesses"][1]["strands"][0]["from"], {"id": "DRIVE-3", "pin": "3"})
        self.assertEqual(page["harnesses"][1]["strands"][0]["to"], {"id": "MOTOR-3", "pin": "3"})
