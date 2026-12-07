"""Targeted offline unit tests for scripts/compile_r01_to_blueprint.py (v2.7.0 upgrades)."""

from __future__ import annotations

from pathlib import Path
import tempfile
import unittest

import openpyxl

from scripts import check_blueprint, compile_r01_to_blueprint as r01_bp
from scripts import generate_intake_template


ROOT = Path(__file__).resolve().parents[1]
RULES_PATH = ROOT / "rules" / "default-drawing-rules.json"


def _put(book, sheet: str, row: int, values: dict[int, object]) -> None:
    for col, val in values.items():
        book[sheet].cell(row, col + 1, val)


class CompileR01ToBlueprintUpgradesTests(unittest.TestCase):
    def test_multi_inlet_non_collision_and_multi_cabinet_panels_and_feeders(self):
        with tempfile.TemporaryDirectory() as tmp:
            wb = Path(tmp) / "multi-cab.xlsx"
            generate_intake_template.generate(wb, include_examples=False)
            book = openpyxl.load_workbook(wb)

            _put(book, "设备工位", 7, {0: "正式", 1: "ST01", 2: "LINE02", 3: "Main Station", 4: "Drive", 5: "LINE02", 6: "Bay 1"})
            _put(book, "箱柜", 7, {0: "正式", 1: "c01", 2: "Main Cabinet", 3: "主电柜", 4: "ST01", 6: "Floor", 7: "无", 9: 800, 10: 600, 11: 300})
            _put(book, "箱柜", 8, {0: "正式", 1: "c02", 2: "Remote Cabinet", 3: "远程柜", 4: "ST01", 6: "Floor", 7: "有", 9: 600, 10: 500, 11: 250})

            # Both cabinets share shortTag 10QF1 with distinct descriptions
            _put(book, "器件", 7, {0: "正式", 1: "C1_IN1", 2: "ST01", 3: "c01", 4: "cabinet", 6: "Breaker", 7: "主柜主进线开关", 8: "已确定", 9: "A9F74316", 10: "SE", 13: "10QF1"})
            _put(book, "器件", 8, {0: "正式", 1: "C1_IN2", 2: "ST01", 3: "c01", 4: "panel", 6: "Breaker", 7: "主柜辅进线开关", 8: "已确定", 9: "A9F74216", 10: "SE", 13: "11QF1"})
            _put(book, "器件", 9, {0: "正式", 1: "C1_F1", 2: "ST01", 3: "c01", 4: "柜内", 6: "Breaker", 7: "主柜馈线1", 8: "已确定", 9: "A9F74206", 10: "SE", 13: "12QF1"})
            _put(book, "器件", 10, {0: "正式", 1: "C2_IN1", 2: "ST01", 3: "c02", 4: "cabinet", 6: "Breaker", 7: "远程柜总进线开关", 8: "已确定", 9: "A9F74316", 10: "SE", 13: "10QF1"})
            _put(book, "器件", 11, {0: "正式", 1: "C2_F1", 2: "ST01", 3: "c02", 4: "cabinet", 6: "Breaker", 7: "远程柜馈线1", 8: "已确定", 9: "A9F74206", 10: "SE", 13: "11QF1"})

            # Two AC inlets on c01 (/10, /11) + one feeder on c01 (must start at /12, NEVER /11!)
            _put(book, "电源分支", 7, {0: "正式", 1: "AC_C1_A", 2: "主电源进线", 5: "X1:L1", 6: "c01", 7: "主进线A", 8: 400, 9: "3P+N+PE", 11: "C1_IN1", 16: "DOC1"})
            _put(book, "电源分支", 8, {0: "正式", 1: "AC_C1_B", 2: "主电源进线", 5: "X2:L1", 6: "c01", 7: "备用进线B", 8: 230, 9: "1P+N+PE", 11: "C1_IN2", 16: "DOC2"})
            _put(book, "电源分支", 9, {0: "正式", 1: "FEED_C1", 2: "AC馈线", 3: "AC_C1_A", 5: "10QF1:2", 6: "c01", 7: "控制变压器馈线", 8: 230, 9: "1P+N", 11: "C1_F1"})
            # One AC inlet on c02 (/10) + one feeder on c02 (/11)
            _put(book, "电源分支", 10, {0: "正式", 1: "AC_C2_A", 2: "主电源进线", 5: "X3:L1", 6: "c02", 7: "远程柜进线", 8: 400, 9: "3P+N+PE", 11: "C2_IN1", 16: "DOC3"})
            _put(book, "电源分支", 11, {0: "正式", 1: "FEED_C2", 2: "AC馈线", 3: "AC_C2_A", 5: "10QF1:2", 6: "c02", 7: "远程柜支路", 8: 230, 9: "1P+N", 11: "C2_F1"})

            book.save(wb)
            book.close()

            bp = r01_bp.compile_blueprint(wb, plant="LINE02")

            # Verify c01 AC inlets took /10 and /11, so c01 acFeeders starts at /12 (zero /11 collision!)
            c01_inlets = [item["pageNumber"] for item in bp["acInlets"] if item["location"] == "c01"]
            self.assertEqual(c01_inlets, [10, 11])
            self.assertIsInstance(bp["acFeeders"], list)
            feeders_by_cab = {item["location"]: item for item in bp["acFeeders"]}
            self.assertEqual(set(feeders_by_cab), {"c01", "c02"})
            self.assertGreater(feeders_by_cab["c01"]["startPageCounter"], max(c01_inlets))
            self.assertEqual(feeders_by_cab["c01"]["startPageCounter"], 12)
            self.assertEqual(feeders_by_cab["c02"]["startPageCounter"], 11)

            # Verify per-cabinet panels preserve distinct dimensions and non-colliding 10QF1 descriptions
            self.assertIsInstance(bp["panels"], list)
            panels_by_cab = {p["location"]: p for p in bp["panels"]}
            self.assertEqual(set(panels_by_cab), {"c01", "c02"})
            self.assertEqual(panels_by_cab["c01"]["cabinetPrefix"], "=LINE02+c01")
            self.assertEqual(panels_by_cab["c01"]["shellWidthMm"], 800.0)
            self.assertEqual(panels_by_cab["c01"]["shellHeightMm"], 600.0)
            self.assertEqual(panels_by_cab["c01"]["descriptions"]["10QF1"], "主柜主进线开关")
            self.assertEqual(panels_by_cab["c02"]["cabinetPrefix"], "=LINE02+c02")
            self.assertEqual(panels_by_cab["c02"]["shellWidthMm"], 600.0)
            self.assertEqual(panels_by_cab["c02"]["shellHeightMm"], 500.0)
            self.assertEqual(panels_by_cab["c02"]["descriptions"]["10QF1"], "远程柜总进线开关")

            # Verify check_blueprint confirms zero page collisions
            bp["project"]["allowProceduralFallback"] = True
            report = check_blueprint.evaluate(bp, check_blueprint.read_object(RULES_PATH))
            self.assertTrue(report["passed"], report)

    def test_overview_blocks_wrap_cleanly_inside_bounds_for_large_plants(self):
        with tempfile.TemporaryDirectory() as tmp:
            wb = Path(tmp) / "large-plant.xlsx"
            generate_intake_template.generate(wb, include_examples=False)
            book = openpyxl.load_workbook(wb)

            for i in range(1, 11):
                _put(book, "设备工位", 6 + i, {
                    0: "正式", 1: f"ST{i:02d}", 2: "PLANT1", 3: f"Station {i}",
                    4: "Process", 5: "PLANT1", 6: f"Zone {i}",
                })
            for i in range(1, 9):
                _put(book, "箱柜", 6 + i, {
                    0: "正式", 1: f"c{i:02d}", 2: f"Cabinet {i}", 3: "控制柜",
                    4: "ST01", 6: "Floor", 7: "无", 9: 800, 10: 2000, 11: 600,
                })
            book.save(wb)
            book.close()

            bp = r01_bp.compile_blueprint(wb, plant="PLANT1")
            blocks = bp["overview"]["blocks"]
            self.assertEqual(len(blocks), 18)

            bl_x, bl_y = bp["project"]["bottomLeft"]
            tr_x, tr_y = bp["project"]["topRight"]
            for blk in blocks:
                x0, y0 = blk["gridX"], blk["gridY"]
                x1, y1 = x0 + blk["widthMm"], y0 + blk["heightMm"]
                self.assertGreaterEqual(x0, bl_x, blk)
                self.assertLessEqual(x1, tr_x, blk)
                self.assertGreaterEqual(y0, bl_y, blk)
                self.assertLessEqual(y1, tr_y, blk)

            # Verify zero pairwise overlaps across all 18 wrapped blocks
            for i in range(len(blocks)):
                a = blocks[i]
                for j in range(i + 1, len(blocks)):
                    b = blocks[j]
                    ox = a["gridX"] < b["gridX"] + b["widthMm"] and b["gridX"] < a["gridX"] + a["widthMm"]
                    oy = a["gridY"] < b["gridY"] + b["heightMm"] and b["gridY"] < a["gridY"] + a["heightMm"]
                    self.assertFalse(ox and oy, f"Overlap between {a['id']} and {b['id']}")

    def test_no_silent_engineering_fabrication_emits_unresolved_items(self):
        with tempfile.TemporaryDirectory() as tmp:
            wb = Path(tmp) / "no-fabricate.xlsx"
            generate_intake_template.generate(wb, include_examples=False)
            book = openpyxl.load_workbook(wb)

            _put(book, "设备工位", 7, {0: "正式", 1: "ST01", 2: "L01", 3: "Cell", 4: "Op", 5: "L01", 6: "Area"})
            _put(book, "箱柜", 7, {0: "正式", 1: "c01", 2: "Cab 1", 3: "主电柜", 4: "ST01", 6: "Floor", 7: "无"})
            _put(book, "箱柜", 8, {0: "正式", 1: "c02", 2: "Cab 2", 3: "远程柜", 4: "ST01", 6: "Floor", 7: "有"})
            _put(book, "器件", 7, {0: "正式", 1: "SW1", 2: "ST01", 3: "c01", 4: "cabinet", 6: "Switch", 7: "Switch 1", 8: "已确定", 9: "6GK5008-0BA10-1AB2", 10: "SIE"})
            _put(book, "器件", 8, {0: "正式", 1: "SW2", 2: "ST01", 3: "c02", 4: "cabinet", 6: "Switch", 7: "Switch 2", 8: "已确定", 9: "6GK5008-0BA10-1AB2", 10: "SIE"})
            _put(book, "器件", 9, {0: "正式", 1: "PLC1", 2: "ST01", 3: "c01", 4: "cabinet", 6: "PLC", 7: "Main PLC", 8: "已确定", 9: "6ES7288-1ST40-0AA1", 10: "SIE"})
            _put(book, "器件", 10, {0: "正式", 1: "KS1", 2: "ST01", 3: "c01", 4: "cabinet", 6: "Safety Relay", 7: "E-Stop Relay", 8: "已确定", 9: "750104", 10: "PILZ"})
            _put(book, "器件", 11, {0: "正式", 1: "ES1", 2: "ST01", 3: "c01", 4: "field", 5: "Door", 6: "E-Stop", 7: "E-Stop", 8: "已确定", 9: "XB2BS542C", 10: "SE"})

            # Trunk cable missing ports, cableType, length
            _put(book, "电缆网络", 7, {0: "正式", 1: "W_TRUNK", 2: "PROFINET", 3: "SW1", 5: "SW2"})
            # Safety function missing column 13 (PLr/SIL)
            _put(book, "安全功能", 7, {0: "正式", 1: "SF1", 2: "E-Stop Cut", 3: "ES1", 4: "急停", 5: "CH1", 6: "CH2", 7: "KS1", 8: "PLC1", 10: "Manual"})
            # PLC signal missing column 8 (plug/module)
            _put(book, "信号点位", 7, {0: "正式", 1: "SIG1", 3: "Pump Run", 4: "DQ", 7: "PLC1", 9: "4", 10: "Q0.0", 11: "实际使用"})

            book.save(wb)
            book.close()

            bp = r01_bp.compile_blueprint(wb, plant="L01")
            trunk = bp["network"]["trunks"][0]
            self.assertNotIn("sourcePort", trunk)
            self.assertNotIn("targetPort", trunk)
            self.assertNotIn("cableType", trunk)
            self.assertNotIn("cableLength", trunk)
            self.assertNotIn("safetyCategoryNote", bp["safety"])
            ch = bp["plcStations"][0]["channels"][0]
            self.assertEqual(ch["role"], "DigitalOutput")
            self.assertNotIn("plug", ch)

            codes = {item["code"] for item in bp["unresolvedItems"]}
            self.assertTrue({
                "network_trunk_port_missing",
                "network_cable_type_missing",
                "network_cable_length_missing",
                "safety_category_missing",
                "plc_channel_plug_missing",
            }.issubset(codes), codes)

    def test_bilingual_faces_multivoltage_dc_extended_points_switchless_and_presets(self):
        with tempfile.TemporaryDirectory() as tmp:
            wb = Path(tmp) / "universal.xlsx"
            generate_intake_template.generate(wb, include_examples=False)
            book = openpyxl.load_workbook(wb)

            _put(book, "设备工位", 7, {0: "正式", 1: "ST01", 2: "U01", 3: "Unit 1", 4: "Test", 5: "U01", 6: "Cell"})
            _put(book, "箱柜", 7, {0: "正式", 1: "c01", 2: "Control Panel", 3: "Control Cabinet", 4: "ST01", 6: "Floor", 7: "无", 9: 800, 10: 800, 11: 300})

            _put(book, "器件", 7, {0: "正式", 1: "PS24", 2: "ST01", 3: "c01", 4: "cabinet", 6: "DC Power Supply", 7: "24V PSU", 8: "已确定", 9: "NDR-240-24", 10: "MW"})
            _put(book, "器件", 8, {0: "正式", 1: "PS48", 2: "ST01", 3: "c01", 4: "panel", 6: "48V PSU", 7: "48V Auxiliary PSU", 8: "已确定", 9: "PSU-48V-5A", 10: "GEN"})
            _put(book, "器件", 9, {0: "正式", 1: "PS110", 2: "ST01", 3: "c01", 4: "cabinet", 6: "110V DC PSU", 7: "110V DC Control PSU", 8: "已确定", 9: "PSU-110VDC", 10: "GEN"})
            _put(book, "器件", 10, {0: "正式", 1: "PLC1", 2: "ST01", 3: "c01", 4: "cabinet", 6: "PLC", 7: "Main PLC", 8: "已确定", 9: "6ES7288-1ST40-0AA1", 10: "SIE", 11: "192.0.2.10"})
            _put(book, "器件", 11, {0: "正式", 1: "HMI1", 2: "ST01", 3: "c01", 4: "door", 6: "HMI", 7: "Operator HMI", 8: "已确定", 9: "6AV2123-2GB03-0AX0", 10: "SIE", 11: "192.0.2.30"})

            # Multi-voltage DC (24V preset NDR-240-24, 48V DC, 110V DC — NOT misclassified as AC!)
            _put(book, "电源分支", 7, {0: "正式", 1: "DC24", 2: "24V DC Supply", 5: "PS24:+V", 6: "c01", 7: "24V Bus", 8: 24, 9: "+/0V"})
            _put(book, "电源分支", 8, {0: "正式", 1: "DC48", 2: "48V DC Supply", 5: "PS48:+V", 6: "c01", 7: "48V Bus", 8: 48, 9: "DC +/0V"})
            _put(book, "电源分支", 9, {0: "正式", 1: "DC110", 2: "110V DC Supply", 5: "PS110:+V", 6: "c01", 7: "110V DC Bus", 8: 110, 9: "DC +/-"})

            # Switchless direct peer link PLC1 <-> HMI1
            _put(book, "电缆网络", 7, {0: "正式", 1: "W_DIRECT", 2: "PROFINET", 3: "PLC1", 4: "X1 P1", 5: "HMI1", 6: "X1 P1", 7: 2, 8: "柜内", 9: "CAT6A"})

            # Extended PLC point types: DQ, AQ, RTD, TC, HSC
            for idx, (sid, ptype, pin, addr) in enumerate([
                ("S_DQ", "DQ", "1", "Q0.0"),
                ("S_AQ", "AQ", "2", "AQW0"),
                ("S_RTD", "RTD", "3", "AIW0"),
                ("S_TC", "TC", "4", "AIW2"),
                ("S_HSC", "HSC", "5", "I0.0"),
            ], start=7):
                _put(book, "信号点位", idx, {0: "正式", 1: sid, 3: f"Signal {ptype}", 4: ptype, 7: "PLC1", 8: "PLC1", 9: pin, 10: addr, 11: "实际使用"})

            book.save(wb)
            book.close()

            bp = r01_bp.compile_blueprint(wb, plant="U01")

            # Zero AC inlets (110V DC must NOT become AC inlet!)
            self.assertNotIn("acInlets", bp)

            # All 3 DC supplies compiled with distinct nominal voltages and NDR-240-24 preset pinout
            supplies = bp["dcPowerTree"]["supplies"]
            self.assertEqual([s["nominalVoltageV"] for s in supplies], [24, 48, 110])
            comb24 = supplies[0]["comb"]
            self.assertEqual(comb24["earthPin"], "FG")
            self.assertEqual(comb24["acSupplyPins"], ["L", "N"])
            self.assertEqual(comb24["positivePin"], "+V")
            self.assertEqual(comb24["returnPin"], "-V")
            self.assertIn("NDR-240-24", comb24["pinEvidence"])
            self.assertEqual(supplies[1]["comb"]["note"], "左 0 V / 右 +48 V")
            self.assertEqual(supplies[2]["comb"]["note"], "左 0 V / 右 +110 V")

            # Preset dimensions populated for NDR-240-24 article
            by_part = {a["partNumber"]: a for a in bp["project"]["articles"]}
            self.assertEqual(by_part["NDR-240-24"]["widthMm"], 63)

            # Bilingual door face recognized in operatorDoors
            self.assertEqual(len(bp["operatorDoors"]), 1)
            self.assertEqual(bp["operatorDoors"][0]["devices"][0]["kind"], "HmiPanel")

            # Switchless direct peer link preserved in network section without false switch power feed error
            self.assertIn("network", bp)
            self.assertEqual(bp["network"]["topologyMode"], "DirectPeerToPeer")
            self.assertEqual(len(bp["network"]["peerLinks"]), 1)
            self.assertNotIn("switch_power_feeds_needed", {u["code"] for u in bp["unresolvedItems"]})

            # Extended point types mapped cleanly
            channels = bp["plcStations"][0]["channels"]
            by_pt = {c["pointType"]: c for c in channels}
            self.assertEqual(by_pt["DQ"]["role"], "DigitalOutput")
            self.assertEqual(by_pt["AQ"]["role"], "AnalogOutput")
            self.assertEqual(by_pt["RTD"]["role"], "AnalogInput")
            self.assertEqual(by_pt["RTD"]["analogKind"], "RtdPt100ThreeWire")
            self.assertEqual(by_pt["TC"]["role"], "AnalogInput")
            self.assertEqual(by_pt["HSC"]["role"], "DigitalInput")


if __name__ == "__main__":
    unittest.main()
