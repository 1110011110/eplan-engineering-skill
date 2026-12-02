"""Run the release pipeline through its actual CLIs in an isolated directory."""

import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


SCRIPTS = Path(__file__).resolve().parents[1] / "scripts"


class OfflineReleaseSmokeTests(unittest.TestCase):
    def test_intake_to_verified_archive(self):
        with tempfile.TemporaryDirectory(prefix="eplan-offline-smoke-") as temporary:
            root = Path(temporary)
            payload = root / "deliverables"
            payload.mkdir()
            workbook = payload / "intake.xlsx"
            native_report = payload / "inspect.json"
            native_report.write_text(json.dumps({
                "schemaVersion": 1, "command": "inspect", "result": {"pages": [], "articles": []},
            }), encoding="utf-8")

            def run(script, *args):
                result = subprocess.run([sys.executable, "-B", str(SCRIPTS / script), *map(str, args)],
                                        cwd=root, capture_output=True, timeout=60, encoding="utf-8")
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                return result.stdout

            run("generate_intake_template.py", "--output", workbook, "--no-examples")
            intake_check = json.loads(run("inspect_intake.py", "--workbook", workbook, "--check-refs"))
            self.assertTrue(intake_check["crossReferencePassed"])
            spec = payload / "project-spec.json"
            run("compile_intake_to_spec.py", "--workbook", workbook, "--output", spec)
            self.assertEqual(json.loads(spec.read_text(encoding="utf-8"))["schemaVersion"], 1)
            run("diff_bom_procurement.py", "--inspect", native_report, "--workbook", workbook,
                "--output", payload / "procurement.json", "--fail-on-diff")
            archive = root / "demo.zip"
            package = json.loads(run("package_release.py", "--release-dir", payload, "--output-zip", archive))
            self.assertTrue(package["staticReleasePassed"])
            report = json.loads(run("inspect_release.py", "--release-dir", payload, "--archive", archive))
            self.assertTrue(report["staticReleasePassed"])
            self.assertEqual(report["matchingFiles"], 4)
            self.assertEqual(package["sha256"], report["archive"]["sha256"])
