import argparse
import json
import os
from pathlib import Path
from subprocess import CompletedProcess
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

from scripts.release_gate import GateFailure, closed_database_marker, copy_closed_database, gate


class ReleaseGateTests(unittest.TestCase):
    def setUp(self):
        temporary = TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.calls = []
        self.args = argparse.Namespace(project=self.root / "example.elk", launcher=self.root / "launcher.exe",
                                       plan=self.root / "spec.json", workbook=self.root / "intake.xlsx",
                                       output_dir=self.root / "output", delivery_mode="full-release",
                                       expected_frame=None, overrides=None, scheme=None, forms=None, release_name=None)
        for path in (self.args.project, self.args.launcher, self.args.plan, self.args.workbook):
            path.touch()
        self.args.plan.write_text('{"schemaVersion":1,"unresolvedItems":[]}', encoding="utf-8")
        self.args.project.with_suffix(".edb").mkdir()

    def native(self, command, **_):
        self.calls.append(command)
        program = Path(command[0]).name
        argument = command[1]
        data = {"passed": True}
        if program == "launcher.exe":
            target = Path(command[3])
            if argument == "verify-panel-form":
                target.write_text(json.dumps({"result": data}), encoding="utf-8")
                return CompletedProcess(command, 0, "", "")
            target.mkdir()
            if argument == "create-seed":
                (target / "seed-report.json").write_text("{}", encoding="utf-8")
                (target / "example.elk").touch()
                (target / "example.edb").mkdir()
                (target / "example.edb" / "IEC_symbol.slk").touch()
            elif argument == "verify-all":
                data["reportQuality"] = {"passed": True, "issues": [], "quantities": [{"page": "/910", "objectId": "18", "quantity": 2}]}
                for name in ("verify-all.json", "inspect.json"):
                    (target / name).write_text(json.dumps({"result": data}), encoding="utf-8")
                audit = {**data, "deliverables": {"planChecked": True, "designReviewReady": True,
                    "fullReleaseReady": True, "panelPdfPageIndexes": [3], "designPdfPageIndexes": [1, 2, 3],
                    "schematicPdfPageIndexes": [2]}}
                (target / "audit.json").write_text(json.dumps({"result": audit}), encoding="utf-8")
                (target / "project.pdf").touch()
            elif argument == "build-reports":
                for name in ("project.zw1", "project.zw9"):
                    (target / name).touch()
                data.update(restoreVerified=True, baseVerified=True)
                (target / "build-reports.json").write_text(json.dumps({"result": data}), encoding="utf-8")
        else:
            if Path(command[2]).name == "qa_pdf_visual.py":
                data.update(jumpCheckSkipped=False, jumpCoverage={"enabled": True, "passed": True, "covered": 1})
            target = Path(command[command.index("--output") + 1])
            target.write_text(json.dumps(data), encoding="utf-8")
        return CompletedProcess(command, 0, "", "")

    def test_full_release_runs_both_native_modes_and_final_static_check(self):
        with patch("scripts.release_gate.subprocess.run", side_effect=self.native):
            report = gate(self.args)
        self.assertTrue(report["passed"], report)
        self.assertEqual([row["step"] for row in report["steps"] if row["step"].startswith("verify-")],
                         ["verify-design-review", "verify-panel-form", "verify-full-release", "verify-panel-form"])
        flags = next(args for args in self.calls if "qa_pdf_visual.py" in " ".join(args))
        self.assertNotIn("--no-jump-check", flags)
        self.assertEqual(flags[flags.index("--jump-pages") + 1], "2")
        self.assertEqual(flags[flags.index("--reference-pages") + 1], "1")
        self.assertEqual(Path(flags[flags.index("--redline-dir") + 1]).name, "redlines")
        self.assertTrue((self.args.output_dir / "release.zip").exists())

    def test_release_copy_receives_explicit_author_and_editor(self):
        self.args.plan.write_text(json.dumps({"schemaVersion": 1, "project": {
            "titleBlock": {"author": "Project engineering", "editor": "Drawing office"}}}), encoding="utf-8")
        with patch("scripts.release_gate.subprocess.run", side_effect=self.native):
            self.assertTrue(gate(self.args)["passed"])
        creation = next(command for command in self.calls if "create-seed" in command)
        self.assertEqual(creation[creation.index("--author") + 1], "Project engineering")
        self.assertEqual(creation[creation.index("--editor") + 1], "Drawing office")

    def test_a_failed_native_gate_does_not_publish_any_archive(self):
        with patch("scripts.release_gate.subprocess.run", return_value=CompletedProcess([], 2, "", "Native failure")):
            report = gate(self.args)
        self.assertFalse(report["passed"])
        self.assertEqual(report["steps"][0]["exitCode"], 2)
        self.assertFalse((self.args.output_dir / "release.zip").exists())
        self.assertTrue((self.args.output_dir / "release-gate.json").is_file())

    def test_closed_pair_excludes_only_confirmed_idle_markers(self):
        source = self.args.project.with_suffix(".edb")
        (source / "Function.lck").write_bytes(bytes.fromhex("00000008"))
        (source / "IEC_symbol.slk").write_bytes(b"Native descriptor")
        with patch("scripts.release_gate.closed_database_marker", return_value=True):
            copy = self.root / "closed.edb"
            self.assertEqual(copy_closed_database(source, copy), ["Function.lck"])
            self.assertTrue((copy / "IEC_symbol.slk").is_file())
        with patch("scripts.release_gate.closed_database_marker", return_value=False):
            with self.assertRaisesRegex(GateFailure, "Active or unrecognized EPLAN lock"):
                copy_closed_database(source, self.root / "blocked.edb")

    @unittest.skipUnless(os.name == "nt", "EPLAN database locks use Windows sharing modes")
    def test_database_sentinel_cannot_pass_while_opened(self):
        marker = self.args.project.with_suffix(".edb") / "Function.lck"
        for suffix in (".eod", ".eox"):
            marker.with_suffix(suffix).touch()
        marker.write_bytes(bytes.fromhex("00000008"))
        self.assertTrue(closed_database_marker(marker))
        marker.write_bytes(bytes.fromhex("000000cd"))
        self.assertTrue(closed_database_marker(marker))
        with marker.with_suffix(".eod").open("rb"):
            self.assertFalse(closed_database_marker(marker))
        with marker.open("rb"):
            self.assertFalse(closed_database_marker(marker))
        marker.write_bytes(b"unknown")
        self.assertFalse(closed_database_marker(marker))

    def test_failed_diagnostics_are_preserved_when_visual_gate_fails(self):
        def failing_visual(command, **kwargs):
            if Path(command[0]).name != "launcher.exe" and Path(command[2]).name == "qa_pdf_visual.py":
                output = Path(command[command.index("--output") + 1])
                redline_dir = Path(command[command.index("--redline-dir") + 1])
                render_dir = Path(command[command.index("--render-dir") + 1])
                redline_dir.mkdir(parents=True, exist_ok=True)
                render_dir.mkdir(parents=True, exist_ok=True)
                (redline_dir / "page-001-redline.png").write_bytes(b"png-redline")
                (render_dir / "page-0001.png").write_bytes(b"png-review")
                output.write_text(json.dumps({"passed": False, "issues": {"overlaps": 1}}), encoding="utf-8")
                return CompletedProcess(command, 2, "", "Visual QA failed")
            return self.native(command, **kwargs)

        with patch("scripts.release_gate.subprocess.run", side_effect=failing_visual):
            report = gate(self.args)
        self.assertFalse(report["passed"])
        diag = self.args.output_dir / "failed-diagnostics"
        self.assertTrue(diag.is_dir())
        self.assertEqual(Path(report["failedDiagnosticsDir"]), diag)
        for name in ("project.pdf", "visual.json", "audit.json", "inspect.json"):
            self.assertTrue((diag / name).is_file(), name)
        self.assertTrue((diag / "redlines" / "page-001-redline.png").is_file())
        self.assertTrue((diag / "png-review" / "page-0001.png").is_file())

    def test_duplicate_tag_with_conflicting_parts_blocks_release(self):
        def conflicting_inspect(command, **kwargs):
            res = self.native(command, **kwargs)
            if Path(command[0]).name == "launcher.exe" and command[1] == "verify-all":
                target = Path(command[3])
                inspect_payload = {
                    "result": {
                        "passed": True,
                        "reportQuality": {"passed": True, "issues": [], "quantities": [{"page": "/910", "objectId": "18", "quantity": 2}]},
                        "pages": [
                            {"page": "=EQ01+c01/24", "devices": [
                                {"objectId": "10", "name": "=EQ01+c01-25QF1", "symbol": "FA1", "placed": True, "articlePartNr": "SE.A9F74106"},
                                {"objectId": "11", "name": "=EQ01+c01-50KA1", "symbol": "K", "placed": True, "articlePartNr": "SE.RXG12BD"},
                            ]},
                            {"page": "=EQ01+c01/25", "devices": [
                                {"objectId": "20", "name": "=EQ01+c01-25qf1", "symbol": "FA1", "placed": True, "articlePartNr": "SE.A9F74216"},
                                {"objectId": "21", "name": "=EQ01+c01-50KA1", "symbol": "S", "placed": True, "articlePartNr": ""},
                            ]},
                        ],
                    }
                }
                (target / "inspect.json").write_text(json.dumps(inspect_payload), encoding="utf-8")
            return res

        with patch("scripts.release_gate.subprocess.run", side_effect=conflicting_inspect):
            report = gate(self.args)
        self.assertFalse(report["passed"])
        self.assertIn("Duplicate device tag with conflicting part numbers", report["error"])
        step = next(row for row in report["steps"] if row["step"] == "duplicate-tag-conflicting-part")
        self.assertEqual(len(step["evidence"]["conflicts"]), 1)
        conflict = step["evidence"]["conflicts"][0]
        self.assertEqual(conflict["code"], "duplicateTagConflictingPart")
        self.assertEqual(conflict["deviceTag"], "=EQ01+C01-25QF1")
        self.assertEqual(conflict["partNumbers"], ["SE.A9F74106", "SE.A9F74216"])

    def test_full_release_requires_workbook_unless_json_bom_or_allow_no_workbook_is_explicit(self):
        # Default without workbook still fails
        self.args.workbook = None
        with patch("scripts.release_gate.subprocess.run", side_effect=self.native):
            rejected = gate(self.args)
        self.assertFalse(rejected["passed"])
        self.assertIn("R01 workbook", rejected["error"])

        # Explicit --bom-json succeeds when reconciled against inspect.json
        bom_json = self.root / "bom.json"
        bom_json.write_text(json.dumps({"bom": [{"partNumber": "SE.A9F74106", "quantity": 2}]}), encoding="utf-8")

        def matching_inspect(command, **kwargs):
            res = self.native(command, **kwargs)
            if Path(command[0]).name == "launcher.exe" and command[1] == "verify-all":
                target = Path(command[3])
                payload = {
                    "result": {
                        "passed": True,
                        "reportQuality": {"passed": True, "issues": [], "quantities": [{"page": "/910", "objectId": "18", "quantity": 2}]},
                        "pages": [{"page": "=EQ01+c01/20", "devices": [
                            {"objectId": "1", "name": "=EQ01+c01-20QF1", "symbol": "FA1", "main": True, "placed": True, "articlePartNr": "SE.A9F74106"},
                            {"objectId": "2", "name": "=EQ01+c01-20QF2", "symbol": "FA1", "main": True, "placed": True, "articlePartNr": "SE.A9F74106"},
                        ]}],
                        "articles": [],
                    }
                }
                (target / "inspect.json").write_text(json.dumps(payload), encoding="utf-8")
            return res

        args_bom = argparse.Namespace(**vars(self.args), bom_json=bom_json, allow_no_workbook=False)
        args_bom.output_dir = self.root / "out-bom-json"
        with patch("scripts.release_gate.subprocess.run", side_effect=matching_inspect):
            passed_bom = gate(args_bom)
        self.assertTrue(passed_bom["passed"], passed_bom)
        self.assertTrue((args_bom.output_dir / "deliverables" / "bom-diff.json").is_file())

        # Explicit --allow-no-workbook falls back to --plan
        args_plan = argparse.Namespace(**vars(self.args), bom_json=None, allow_no_workbook=True)
        args_plan.output_dir = self.root / "out-plan-fallback"
        with patch("scripts.release_gate.subprocess.run", side_effect=self.native):
            passed_plan = gate(args_plan)
        self.assertTrue(passed_plan["passed"], passed_plan)
        self.assertTrue((args_plan.output_dir / "deliverables" / "bom-diff.json").is_file())
