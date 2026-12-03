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
