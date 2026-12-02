import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

import openpyxl

from scripts import diff_bom_procurement, generate_intake_template, inspect_intake


class ProcurementReconciliation(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        root = Path(temporary.name)
        self.workbook = root / "intake.xlsx"
        self.inspect = root / "inspect.json"
        self.catalog = root / "parts.json"
        self.report = root / "diff.json"
        self.catalog.write_text(json.dumps({"schemaVersion": 1, "parts": [
            {"orderNumber": "BOX-100", "brand": "Demo", "exact": True, "eplanPartNumber": "DEM.CABINET"},
        ]}), encoding="utf-8")

    def set_workbook(self, *, cable_ids=("CB-01",), extra_device=False):
        generate_intake_template.generate(self.workbook, include_examples=False)
        book = openpyxl.load_workbook(self.workbook)

        def add(sheet, number, **values):
            headers = inspect_intake.BUSINESS_HEADERS[sheet]
            values.setdefault("记录状态*", "正式")
            for field, value in values.items():
                book[sheet].cell(number, headers.index(field) + 1, value)

        for row, tag in ((7, "CPU-A"), (8, "CPU-B")):
            add("器件", row, **{"器件ID*": tag, "型号状态*": "引用母版",
                             "型号/母版部件键": "CPU1511_REF", "品牌": "Siemens"})
        add("器件", 9, **{"记录状态*": "停用", "器件ID*": "OLD-A", "型号状态*": "已确定",
                         "型号/母版部件键": "IGNORED-100", "品牌": "Demo"})
        if extra_device:
            add("器件", 10, **{"器件ID*": "DEV-A", "型号状态*": "已确定",
                              "型号/母版部件键": "NEEDED-100", "品牌": "Demo"})
        add("箱柜", 7, **{"箱号/位置号*": "c01", "柜体型号": "BOX-100"})
        for number, ident in enumerate(cable_ids, start=7):
            add("电缆网络", number, **{"电缆/链路ID*": ident, "线型/完整预制型号": "RVVP 3×0.5",
                                  "实际路径长度 m": 3, "总芯数": 3})
        book.save(self.workbook)
        book.close()

    def set_inspect(self, cables, *, cpu_quantity=2, extra_device=False):
        devices = [
            {"objectId": "1", "name": "=DEMO+c01-CPU1", "main": True, "symbol": "PLCC",
             "articleReferenceDetails": [{"partNr": "SIE.6ES7511-1AK02-0AB0", "quantity": cpu_quantity, "variant": "1"}]},
            {"objectId": "2", "name": "=DEMO+c01-CPU1", "main": False, "symbol": "PANP",
             "articleReferences": ["SIE.6ES7511-1AK02-0AB0"]},
            {"objectId": "3", "name": "=DEMO+c01-CAB1", "main": True, "symbol": "PAN",
             "articleReferences": ["DEM.CABINET"]},
        ]
        if extra_device:
            devices.append({"objectId": "4", "name": "=DEMO+c01-X1", "main": True, "symbol": "X",
                            "articleReferences": ["DEM.EXTRA"]})
        for index, (name, cable_type, length, cores) in enumerate(cables, start=10):
            devices.append({"objectId": str(index), "name": name, "main": True, "symbol": "CABDL",
                            "articleReferences": ["CABLE-ARTICLE"], "cableType": cable_type,
                            "cableLength": length, "cableWireCount": cores})
            devices.append({"objectId": str(index + 100), "name": name, "main": False, "symbol": "CABDL"})
        self.inspect.write_text(json.dumps({"schemaVersion": 1, "command": "inspect", "result": {
            "pages": [{"page": "=DEMO+c01/20", "devices": devices}], "articles": [],
        }}), encoding="utf-8")

    def reconcile(self):
        return diff_bom_procurement.reconcile(self.inspect, self.workbook, self.catalog)

    def test_uses_native_part_counts_and_formal_aliases_without_counting_layout(self):
        self.set_workbook()
        self.set_inspect([("=DEMO+c01-CB-01", "rvvp 3x0.5", "3000 mm", "3")])
        report = self.reconcile()
        self.assertTrue(report["passed"], report)
        matched = {entry["orderNumber"]: entry for entry in report["bom"]["matched"]}
        self.assertEqual(set(matched), {"6ES7511-1AK02-0AB0", "BOX-100"})
        self.assertEqual(matched["6ES7511-1AK02-0AB0"]["projectQuantity"], 2)
        self.assertEqual(matched["6ES7511-1AK02-0AB0"]["procurementRows"][0]["resolvedFrom"]["key"], "CPU1511_REF")
        self.assertEqual(report["cables"]["matched"][0]["project"]["lengthMeters"], "3")

    def test_explicit_bom_and_cable_differences(self):
        self.set_workbook(cable_ids=("CB-01", "CB-02", "CB-03"), extra_device=True)
        self.set_inspect([("=DEMO+c01-CB-01", "RVVP 4x0.5", "4,5 m", "4"),
                          ("=DEMO+c01-CB-02", "", "3 m", 3),
                          ("=DEMO+c02-OLD-CB", "RVVP 2x0.5", "1 m", 2)], cpu_quantity=1, extra_device=True)
        report = self.reconcile()
        self.assertFalse(report["passed"])
        self.assertEqual(report["bom"]["quantityMismatch"][0]["expectedQuantity"], 2)
        self.assertEqual(report["bom"]["missingInProject"][0]["orderNumber"], "NEEDED-100")
        self.assertEqual(report["bom"]["extraInProject"][0]["orderNumber"], "DEM.EXTRA")
        cables = report["cables"]
        self.assertEqual(cables["missingInProject"][0]["objectId"], "CB-03")
        self.assertEqual(cables["extraInProject"][0]["name"], "=DEMO+c02-OLD-CB")
        self.assertEqual(cables["missingCableType"][0]["name"], "=DEMO+c01-CB-02")
        self.assertEqual(cables["specificationMismatch"][0]["fields"], ["cableType", "lengthMeters", "wireCount"])

    def test_same_short_tag_in_two_cabinets_is_ambiguous(self):
        self.set_workbook()
        self.set_inspect([("=DEMO+c01-CB-01", "RVVP 3x0.5", "3 m", 3),
                          ("=DEMO+c02-CB-01", "RVVP 3x0.5", "3 m", 3)])
        report = self.reconcile()
        self.assertFalse(report["passed"])
        self.assertEqual(len(report["cables"]["ambiguousMatches"][0]["candidates"]), 2)
        self.assertEqual(report["cables"]["matched"], [])

    def test_cli_diff_is_opt_in_as_an_error(self):
        self.set_workbook()
        self.set_inspect([])
        command = [sys.executable, "-B", str(Path(diff_bom_procurement.__file__)), "--inspect", str(self.inspect),
                   "--workbook", str(self.workbook), "--catalog", str(self.catalog), "--output", str(self.report)]
        process = subprocess.run(command, capture_output=True, encoding="utf-8", check=False)
        self.assertEqual(process.returncode, 0, process.stderr)
        self.assertFalse(json.loads(self.report.read_text(encoding="utf-8"))["passed"])
        process = subprocess.run([*command, "--fail-on-diff"], capture_output=True, encoding="utf-8", check=False)
        self.assertEqual(process.returncode, 2, process.stderr)
