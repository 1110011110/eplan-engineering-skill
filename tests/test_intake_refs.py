import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

import openpyxl

from scripts import generate_intake_template, inspect_intake


def add_rows(book, sheet_name, rows):
    sheet = book[sheet_name]
    columns = {cell.value: cell.column for cell in sheet[inspect_intake.HEADER_ROW] if cell.value}
    for number, fields in enumerate(rows, start=inspect_intake.FIRST_ROW):
        sheet.cell(number, 1, fields.get("记录状态*", "正式"))
        for key, value in fields.items():
            sheet.cell(number, columns[key], value)


class ReferenceChecks(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.file = Path(temporary.name) / "intake.xlsx"
        generate_intake_template.generate(self.file, include_examples=False)

    def populate(self, *, broken=False):
        with self.file.open("rb") as stream:
            book = openpyxl.load_workbook(stream)
        rows = {
            "设备工位": [{"设备ID*": "EQ-A", "机械总图附件ID": "ATT-A"},
                    {"设备ID*": "EQ-B"}, {"设备ID*": "EQ-X", "记录状态*": "停用"}],
            "箱柜": [{"箱号/位置号*": "c01", "主归属设备ID*": "EQ-A", "柜体型号": "BOX-01",
                    "其他服务设备ID": "EQ-B，EQ-X, EQ-Y" if broken else "EQ-B"}],
            "器件": [
                {"器件ID*": ident, "功能归属设备ID*": "EQ-A", "安装箱/接线服务箱*": "c01",
                 "型号状态*": "已确定", "型号/母版部件键": "DEMO-100", "品牌": "Demo"}
                for ident in ("CPU-A", "CPU-B", "REM-A", "MOD-A", "SW-A", "D-A", "M-A", "V-A")
            ],
            "电源分支": [
                {"回路ID*": "PWR-A", "源箱号": "EXTERNAL", "目标箱号*": "c01",
                 "保护器件ID/规格": "C6", "父回路ID": "PWR-B" if broken else None},
                {"回路ID*": "PWR-B", "源箱号": "c01", "目标箱号*": "EXTERNAL", "父回路ID": "PWR-A",
                 "供电电缆ID": "CB-A"},
                {"回路ID*": "PWR-C", "目标箱号*": "c01", "父回路ID": "PWR-MISSING" if broken else "PWR-B"},
            ],
            "PLC与模块": [
                {"器件ID*": "CPU-A", "厂家接线手册附件ID": "ATT-A"},
                {"器件ID*": "CPU-B"}, {"器件ID*": "REM-A", "所属站/控制器ID": "CPU-A",
                                       "电源回路ID": "PWR-A"},
                {"器件ID*": "MOD-A", "所属站/控制器ID": "REM-A"},
            ],
            "信号点位": [
                {"信号ID*": "SIG-A", "现场器件ID": "SW-A", "指定模块ID": "MOD-A", "指定PLC地址": "%E00.00",
                 "供电/公共端回路ID": "PWR-A", "柜外电缆/线束ID": "CB-A"},
                {"信号ID*": "SIG-B", "接入站/CPU ID": "CPU-B", "指定PLC地址": "I0.0"},
                {"信号ID*": "SIG-C", "接入站/CPU ID": "CPU-A", "指定PLC地址": "I0.0" if broken else "I0.1"},
            ],
            "驱动电机": [{"轴/电机组ID*": "AX-A", "驱动/接触器ID*": "D-A", "电机ID*": "M-A", "供电回路ID*": "PWR-B",
                      "驱动配套清单附件ID": "ATT-A", "安全功能ID/停机关系": "SAFE-A", "限位/原点信号ID": "无"}],
            "气缸阀组": [{"机构ID*": "CY-A", "设备ID*": "EQ-A", "阀/阀岛器件ID*": "V-A", "动点电磁阀信号ID": "SIG-B"}],
            "安全功能": [{"安全功能ID*": "SAFE-A", "触发器件ID*": "SW-A", "安全控制器/继电器ID*": "CPU-A",
                       "CH1信号ID*": "SIG-A", "CH2信号ID*": "SIG-C", "受控轴/负载ID*": "AX-A, V-A",
                       "安全方案附件ID*": "ATT-A"}],
            "电缆网络": [{"电缆/链路ID*": "CB-A", "起点对象ID*": "EXTERNAL", "终点对象ID*": "SW-A",
                       "线型/完整预制型号": "RVVP 3×0.5", "两端插接件/接口附件ID": "ATT-A"}],
            "特殊接口": [{"接口行ID*": "PIN-A", "电缆ID*": "CB-A", "起点器件ID*": "EXTERNAL", "终点器件ID*": "SW-A",
                       "信号/电源回路ID*": "PE", "针脚来源附件ID*": "ATT-MISSING" if broken else "ATT-A"}],
            "布局附件": [{"资料/约束ID*": "ATT-A", "关联对象ID*": "PROJECT"}],
        }
        for sheet, records in rows.items():
            add_rows(book, sheet, records)
        book.save(self.file)
        book.close()

    def test_positive_closure_keeps_independent_cpu_addresses(self):
        self.populate()
        before = hashlib.sha256(self.file.read_bytes()).hexdigest()
        report = inspect_intake.inspect(self.file, strict=True, check_refs=True)
        self.assertTrue(report["passed"], report)
        self.assertTrue(report["crossReferencePassed"])
        self.assertEqual(report["crossReferenceIssues"], [])
        self.assertEqual(hashlib.sha256(self.file.read_bytes()).hexdigest(), before)

    def test_reports_cycles_and_address_duplicates_on_the_two_rows_affected(self):
        self.populate(broken=True)
        legacy = inspect_intake.inspect(self.file, strict=True)
        self.assertTrue(legacy["passed"])
        self.assertNotIn("crossReferenceIssues", legacy)
        report = inspect_intake.inspect(self.file, strict=True, check_refs=True)
        self.assertFalse(report["passed"])
        self.assertTrue(report["strictIntakePassed"])
        self.assertFalse(report["crossReferencePassed"])
        findings = report["crossReferenceIssues"]
        self.assertEqual({row["row"] for row in findings if row["reason"] == "parent_circuit_cycle"}, {7, 8})
        self.assertEqual({row["row"] for row in findings if row["reason"] == "duplicate_plc_address"}, {7, 9})
        self.assertIn({"sheet": "特殊接口", "row": 7, "field": "针脚来源附件ID*",
                       "value": "ATT-MISSING", "targetSheet": "布局附件",
                       "reason": "reference_not_in_formal_records"}, findings)
        missing = {row["value"] for row in findings if row["reason"] == "reference_not_in_formal_records"}
        self.assertEqual(missing, {"PWR-MISSING", "ATT-MISSING", "EQ-X", "EQ-Y"})

    def test_cli_refs_alone_returns_two_and_leaves_a_structured_report(self):
        self.populate(broken=True)
        path = Path(__file__).resolve().parents[1] / "scripts" / "inspect_intake.py"
        process = subprocess.run([sys.executable, "-B", str(path), "--workbook", str(self.file), "--check-refs"],
                                 capture_output=True, encoding="utf-8", check=False)
        self.assertEqual(process.returncode, 2, process.stderr)
        self.assertFalse(json.loads(process.stdout)["crossReferencePassed"])

    def test_each_business_table_rejects_a_dangling_formal_reference(self):
        self.populate()
        targets = {
            "设备工位": "机械总图附件ID",
            "箱柜": "主归属设备ID*",
            "器件": "安装箱/接线服务箱*",
            "电源分支": "源箱号",
            "PLC与模块": "厂家接线手册附件ID",
            "信号点位": "现场器件ID",
            "驱动电机": "电机ID*",
            "气缸阀组": "阀/阀岛器件ID*",
            "安全功能": "CH1信号ID*",
            "电缆网络": "终点对象ID*",
            "特殊接口": "电缆ID*",
            "布局附件": "关联对象ID*",
        }
        book = openpyxl.load_workbook(self.file)
        for name, field in targets.items():
            column = inspect_intake.BUSINESS_HEADERS[name].index(field) + 1
            book[name].cell(inspect_intake.FIRST_ROW, column, "MISSING-REF")
        book.save(self.file)
        book.close()
        report = inspect_intake.inspect(self.file, check_refs=True)
        actual = {item["sheet"]: item["field"] for item in report["crossReferenceIssues"]
                  if item["value"] == "MISSING-REF" and item["reason"] == "reference_not_in_formal_records"}
        self.assertEqual(actual, targets)
