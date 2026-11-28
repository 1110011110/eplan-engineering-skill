from __future__ import annotations

import hashlib
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from scripts._common import SKILL_ROOT
from scripts.preflight_env import PLATFORM_FILES


class PortabilitySmokeTests(unittest.TestCase):
    def test_all_entry_points_from_a_project_directory_with_cp936(self):
        with tempfile.TemporaryDirectory() as temporary:
            project = Path(temporary) / "项目µ≥"
            project.mkdir()
            environment = {key: value for key, value in os.environ.items() if not key.startswith("EPLAN_")}
            environment.update(PYTHONIOENCODING="cp936", PYTHONUTF8="0")

            def run(script, *args, expect=0):
                process = subprocess.run(
                    [sys.executable, "-B", str(SKILL_ROOT / "scripts" / script), *map(str, args)],
                    cwd=project,
                    env=environment,
                    capture_output=True,
                    check=False,
                    timeout=20,
                )
                stdout = process.stdout.decode("utf-8")
                stderr = process.stderr.decode("utf-8")
                self.assertEqual(process.returncode, expect, stdout + stderr)
                self.assertNotIn("UnicodeEncodeError", stdout + stderr)
                return stdout, stderr

            entrypoints = [
                "generate_intake_template.py", "inspect_intake.py", "partscheck_match.py",
                "preflight_env.py", "inspect_release.py", "privacy_audit.py",
            ]
            for script in entrypoints:
                with self.subTest(script=script):
                    self.assertIn("usage:", run(script, "--help")[0])

            workbook = project / "输入−表.xlsx"
            if importlib.util.find_spec("openpyxl") is not None:
                run("generate_intake_template.py", "--output", workbook.name, "--no-examples")
                before = hashlib.sha256(workbook.read_bytes()).hexdigest()
                intake = json.loads(run("inspect_intake.py", "--workbook", workbook.name)[0])
                self.assertTrue(intake["basicIntakePassed"])
                self.assertEqual(intake["workbookSha256"], before)
                self.assertEqual(intake["workbookSha256After"], before)
                self.assertEqual(hashlib.sha256(workbook.read_bytes()).hexdigest(), before)
            else:
                self.assertIn("pip install openpyxl",
                              run("generate_intake_template.py", "--output", workbook.name, expect=1)[1])
                workbook.touch()
                self.assertIn("pip install openpyxl",
                              run("inspect_intake.py", "--workbook", workbook.name, expect=1)[1])

            platform = project / "alternate" / "Platform" / "2028.1.2" / "Bin"
            platform.mkdir(parents=True)
            for name in PLATFORM_FILES:
                (platform / name).write_bytes(b"synthetic static preflight fixture")
            config = project / ".eplan-skill.local.json"
            config.write_text(json.dumps({"eplanPlatformBin": str(platform)}), encoding="utf-8")
            preflight = json.loads(run("preflight_env.py", "--eplan-version", "2028.1")[0])
            self.assertEqual(preflight["versionSupportLevel"], "untested_advisory")
            self.assertEqual(Path(preflight["configSource"]), config)
            self.assertFalse(preflight["runtimeVerified"])

            match = json.loads(run("partscheck_match.py", "--model", "RVVP 3×0.5")[0])
            self.assertEqual(match["summary"]["queriedModels"], 0)
            self.assertEqual(match["items"][0]["rawModel"], "RVVP 3×0.5")

            drawing = project / "交付−证据.txt"
            drawing.write_bytes(b"review")
            manifest = {"files": [{"path": drawing.name, "bytes": len(b"review"),
                                   "sha256": hashlib.sha256(b"review").hexdigest()}]}
            (project / "manifest.json").write_text(json.dumps(manifest), encoding="utf-8")
            release = json.loads(run("inspect_release.py", "--release-dir", ".")[0])
            self.assertEqual(release["files"][0]["path"], drawing.name)
            self.assertTrue(release["staticReleasePassed"])

            audit = json.loads(run("privacy_audit.py", "--root", SKILL_ROOT)[0])
            self.assertTrue(audit["passed"])
