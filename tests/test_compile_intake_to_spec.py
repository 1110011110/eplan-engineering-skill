"""Targeted offline unit tests for scripts/compile_intake_to_spec.py (v2.7.0 upgrades)."""

from __future__ import annotations

from copy import deepcopy
from pathlib import Path
import tempfile
import unittest

import openpyxl

from scripts import compile_intake_to_spec as spec_mod
from scripts import generate_intake_template, query_catalog


def _put(book, sheet: str, row: int, values: dict[int, object]) -> None:
    for col, val in values.items():
        book[sheet].cell(row, col + 1, val)


class CompileIntakeToSpecUpgradesTests(unittest.TestCase):
    def test_panel_and_door_multi_page_ranges_and_unclamped_custom_page_bands(self):
        self.assertEqual(spec_mod.PAGE_BANDS["panelPages"], (800, 804))
        self.assertEqual(spec_mod.PAGE_BANDS["doorPages"], (805, 809))

        with tempfile.TemporaryDirectory() as tmp:
            wb = Path(tmp) / "custom-bands.xlsx"
            generate_intake_template.generate(wb, include_examples=False)
            book = openpyxl.load_workbook(wb)

            _put(book, "设备工位", 7, {0: "正式", 1: "DEMO", 2: "L1", 3: "Demo", 4: "Op", 6: "Area"})
            _put(book, "箱柜", 7, {0: "正式", 1: "c01", 2: "Cab 1", 3: "Main", 4: "DEMO", 6: "Floor", 7: "无"})
            _put(book, "器件", 7, {0: "正式", 1: "KS1", 2: "DEMO", 3: "c01", 4: "cabinet", 6: "Safety", 7: "Safety Relay", 8: "待选型"})
            _put(book, "器件", 8, {0: "正式", 1: "HMI1", 2: "DEMO", 3: "c01", 4: "door", 6: "HMI", 7: "Door HMI", 8: "待选型"})
            _put(book, "安全功能", 7, {0: "正式", 1: "SF1", 2: "E-Stop", 3: "HMI1", 5: "CH1", 6: "CH2", 7: "KS1", 8: "KS1", 15: "DOC"})
            book.save(wb)
            book.close()

            rules = spec_mod.read_object(spec_mod.DEFAULT_RULES)
            catalog = query_catalog.load_catalog()

            # Multi-page panel/door overrides inside 800..804 and 805..809 succeed cleanly
            result = spec_mod.compile_spec(
                wb, rules, catalog,
                project_overrides={"generation": {"pages": {
                    "panel:c01": {"page": "=DEMO+c01/802"},
                    "door:c01": {"page": "=DEMO+c01/807"},
                }}},
            )
            self.assertEqual(result["panelPages"][0]["page"], "=DEMO+c01/802")
            self.assertEqual(result["doorPages"][0]["page"], "=DEMO+c01/807")
            self.assertNotIn("page_outside_standard_family_band", {u["reason"] for u in result["unresolvedItems"]})

            # Custom pageBands override (safetyPages moved to 30..39) is honored WITHOUT clamping
            custom_rules = deepcopy(rules)
            custom_rules["pageBands"].append({"pageKinds": ["safetyPages"], "start": 30, "end": 39})
            custom_res = spec_mod.compile_spec(wb, custom_rules, catalog)
            self.assertEqual(custom_res["safetyPages"][0]["page"], "=DEMO+c01/30")
            self.assertNotIn("page_outside_standard_family_band", {u["reason"] for u in custom_res["unresolvedItems"]})

            # Full ordered pageBands shift (safetyPages expanded to 575..720) honored without clamping
            shifted_rules = deepcopy(rules)
            shifted_rules["pageBands"][5]["end"] = 574
            shifted_rules["pageBands"][6].update(start=575, end=720)
            shifted_res = spec_mod.compile_spec(
                wb, shifted_rules, catalog,
                project_overrides={"generation": {"pages": {"safety:SF1": {"page": "=DEMO+c01/715"}}}},
            )
            self.assertEqual(shifted_res["safetyPages"][0]["page"], "=DEMO+c01/715")
            self.assertNotIn("page_outside_standard_family_band", {u["reason"] for u in shifted_res["unresolvedItems"]})

    def test_bilingual_categories_extended_point_types_and_psu_lplus_m_and_plus_minus(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            wb = root / "bilingual-psu.xlsx"
            generate_intake_template.generate(wb, include_examples=False)
            book = openpyxl.load_workbook(wb)

            _put(book, "设备工位", 7, {0: "正式", 1: "DEMO", 2: "L1", 3: "Station", 4: "Test", 6: "Area"})
            _put(book, "箱柜", 7, {0: "正式", 1: "c01", 2: "Main Panel", 3: "Main", 4: "DEMO", 6: "Floor", 7: "无"})

            for row, ident, cat, model, brand, face, tag in [
                (7, "PSU_SITOP", "24V Power Supply", "6EP1333-2BA20", "SIE", "cabinet", "20PS1"),
                (8, "PSU_QUINT", "DC PSU", "QUINT-PS-24", "PXC", "cabinet", "21PS1"),
                (9, "QF1", "Breaker", "A9F74106", "SE", "cabinet", "20QF1"),
                (10, "QF2", "Breaker", "A9F74106", "SE", "cabinet", "21QF1"),
                (11, "K1", "Relay", "RXG12BD", "SE", "cabinet", "20K1"),
                (12, "K2", "Relay", "RXG12BD", "SE", "cabinet", "21K1"),
                (13, "SW1", "Industrial Switch", "6GK5008-0BA10-1AB2", "SIE", "cabinet", "105SW1"),
                (14, "IO1", "PLC Module", "6ES7288-2DT16-0AA0", "SIE", "cabinet", "150IO1"),
            ]:
                _put(book, "器件", row, {
                    0: "正式", 1: ident, 2: "DEMO", 3: "c01", 4: face, 6: cat,
                    7: ident, 8: "已确定", 9: model, 10: brand, 13: tag,
                })

            # PSU 1 uses L+ / M pins
            _put(book, "电源分支", 7, {0: "正式", 1: "R1", 2: "24V PSU Output", 4: "c01", 5: "PSU_SITOP:L+", 6: "c01", 7: "QF1", 8: 24, 9: "DC", 11: "QF1", 12: "PSU_SITOP:M", 15: "Internal"})
            _put(book, "电源分支", 8, {0: "正式", 1: "B1", 2: "24V Branch", 3: "R1", 4: "c01", 5: "QF1:2", 6: "c01", 7: "K1", 8: 24, 9: "DC", 11: "QF1", 12: "PSU_SITOP:M", 15: "Internal"})

            # PSU 2 uses + / - pins
            _put(book, "电源分支", 9, {0: "正式", 1: "R2", 2: "24V Power Supply", 4: "c01", 5: "PSU_QUINT:+", 6: "c01", 7: "QF2", 8: 24, 9: "DC", 11: "QF2", 12: "PSU_QUINT:-", 15: "Internal"})
            _put(book, "电源分支", 10, {0: "正式", 1: "B2", 2: "24V Branch", 3: "R2", 4: "c01", 5: "QF2:2", 6: "c01", 7: "K2", 8: 24, 9: "DC", 11: "QF2", 12: "PSU_QUINT:-", 15: "Internal"})

            # Bilingual switch category recognized for networkPages
            _put(book, "电缆网络", 7, {0: "正式", 1: "W1", 2: "PROFINET", 3: "SW1", 4: "P1", 5: "IO1", 6: "X1", 9: "CAT6", 14: "DOC"})

            # Extended point types: DQ, AQ, F-DQ, RTD, TC, HSC
            _put(book, "PLC与模块", 7, {0: "正式", 1: "IO1", 2: "模块"})
            for idx, (sid, ptype, addr) in enumerate([
                ("P_DQ", "DQ", "Q0.0"),
                ("P_AQ", "AQ", "AQW0"),
                ("P_FDQ", "F-DQ", "Q4.0"),
                ("P_RTD", "RTD", "AIW0"),
                ("P_TC", "TC", "AIW2"),
                ("P_HSC", "HSC", "I0.0"),
            ], start=7):
                _put(book, "信号点位", idx, {0: "正式", 1: sid, 3: f"Sig {ptype}", 4: ptype, 7: "IO1", 8: "IO1", 10: addr, 11: "实际使用"})

            book.save(wb)
            book.close()

            local_parts = root / "parts.json"
            local_parts.write_text(
                '{"schemaVersion": 1, "parts": ['
                '{"brand": "SIE", "orderNumber": "6EP1333-2BA20", "eplanPartNumber": "SIE.6EP1333-2BA20", "variant": "1", "exact": true, '
                '"category": "power-supply", "pins": {"L+": "+24V", "M": "0V"}, '
                '"source": {"url": "https://example.invalid/sitop", "section": "Terminals"}},'
                '{"brand": "PXC", "orderNumber": "QUINT-PS-24", "eplanPartNumber": "PXC.QUINT-PS-24", "variant": "1", "exact": true, '
                '"category": "power-supply", "pins": {"+": "+24V", "-": "0V"}, '
                '"source": {"url": "https://example.invalid/quint", "section": "Terminals"}},'
                '{"brand": "SE", "orderNumber": "A9F74106", "eplanPartNumber": "SE.A9F74106", "variant": "1", "exact": true, '
                '"autoPower": {"role": "protector", "input": "1", "output": "2", "pinEvidence": "Breaker spec"}},'
                '{"brand": "SE", "orderNumber": "RXG12BD", "eplanPartNumber": "SE.RXG12BD", "variant": "1", '
                '"autoPower": {"role": "load", "positive": "A1", "return": "A2", "pinEvidence": "Relay spec"}}'
                ']}',
                encoding="utf-8",
            )

            rules = spec_mod.read_object(spec_mod.DEFAULT_RULES)
            catalog = query_catalog.load_catalog(project=local_parts)
            compiled = spec_mod.compile_spec(wb, rules, catalog, layout_mode="auto")

            # Both L+/M and +/- PSUs compiled auto power topologies cleanly
            by_supply = {p["supplyId"].split(":")[0]: p for p in compiled["powerPages"]}
            self.assertEqual(set(by_supply), {"PSU_SITOP", "PSU_QUINT"})
            self.assertEqual(by_supply["PSU_SITOP"]["powerTopology"]["sourcePositive"], {"id": "PSU_SITOP:L+", "pin": "L+"})
            self.assertEqual(by_supply["PSU_SITOP"]["powerTopology"]["sourceReturn"], {"id": "PSU_SITOP:M", "pin": "M"})
            self.assertEqual(by_supply["PSU_QUINT"]["powerTopology"]["sourcePositive"], {"id": "PSU_QUINT:+", "pin": "+"})
            self.assertEqual(by_supply["PSU_QUINT"]["powerTopology"]["sourceReturn"], {"id": "PSU_QUINT:-", "pin": "-"})

            # Bilingual switch recognized
            self.assertEqual(compiled["networkPages"][0]["switchId"], "SW1")

            # Extended point types mapped cleanly
            points = {p["id"]: p["direction"] for p in compiled["plcModulePages"][0]["points"]}
            self.assertEqual(points, {
                "P_DQ": "DO",
                "P_AQ": "AO",
                "P_FDQ": "DO",
                "P_RTD": "AI",
                "P_TC": "AI",
                "P_HSC": "DI",
            })


if __name__ == "__main__":
    unittest.main()
