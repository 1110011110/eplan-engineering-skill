"""Offline release lock, archive, and console checks."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import zipfile

from scripts.inspect_release import check_archive, inspect


SCRIPT = Path(__file__).resolve().parents[1] / "scripts" / "inspect_release.py"


def manifest_record(name, data):
    return {"path": name, "bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()}


class InspectReleaseTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.workdir = Path(temporary.name)
        self.root = self.workdir / "release"
        self.root.mkdir()
        self.path = self.root / "交付验证.json"
        self.artifact = "证据🧰.txt"
        self.data = b"example release evidence"
        (self.root / self.artifact).write_bytes(self.data)
        self.document = {"files": [manifest_record(self.artifact, self.data)]}
        self.path.write_text(json.dumps(self.document, ensure_ascii=False), encoding="utf-8")
        self.archive = self.workdir / "release.zip"

    def inspect(self, archive=None):
        return inspect(argparse.Namespace(release_dir=self.root, manifest=None, archive=archive, eplan_bin=None))

    def write_zip(self, document, files):
        with zipfile.ZipFile(self.archive, "w") as archive:
            archive.writestr(f"release/{self.path.name}", json.dumps(document, ensure_ascii=False))
            for name, data in files.items():
                archive.writestr(f"release/{name}", data)

    def test_detects_unmanifested_nested_disk_lock(self):
        nested = self.root / "nested"
        nested.mkdir()
        (nested / "active.LcK").touch()
        report = self.inspect()
        self.assertFalse(report["staticReleasePassed"])
        self.assertFalse(report["runtimeVerified"])
        self.assertEqual(report["matchingFiles"], 1)
        self.assertEqual(report["activityLocks"], ["nested/active.LcK"])

    def test_detects_manifested_zip_lock(self):
        lock = "nested/active.LCK"
        files = {self.artifact: self.data, lock: b"lock"}
        records = [manifest_record(name, data) for name, data in files.items()]
        document = {"files": records}
        self.write_zip(document, files)
        errors = []
        report = check_archive(self.archive, self.path, document, records, errors)
        self.assertEqual(report["activityLocks"], [f"release/{lock}"])
        self.assertEqual(report["unmanifestedFiles"], [])
        self.assertTrue(report["embeddedManifestMatchesDisk"])
        self.assertEqual(errors, ["Archive contains EPLAN activity locks (*.lck)"])

    def test_reports_zip_lock_in_failed_release_audit(self):
        self.write_zip(self.document, {self.artifact: self.data, "raw.LcK": b"lock"})
        report = self.inspect(self.archive)
        self.assertFalse(report["staticReleasePassed"])
        self.assertEqual(report["activityLocks"], [])
        self.assertEqual(report["archive"]["activityLocks"], ["release/raw.LcK"])

    def test_temp_file_notice_does_not_fail_valid_release(self):
        temp = "notes.TMP"
        temp_data = b"example evidence"
        (self.root / temp).write_bytes(temp_data)
        self.document["files"].append(manifest_record(temp, temp_data))
        self.path.write_text(json.dumps(self.document), encoding="utf-8")
        self.write_zip(self.document, {self.artifact: self.data, temp: temp_data})
        report = self.inspect(self.archive)
        self.assertTrue(report["staticReleasePassed"], report["errors"])
        self.assertEqual(report["temporaryFiles"], [temp])
        self.assertEqual(report["archive"]["temporaryFiles"], [f"release/{temp}"])

    def test_cli_from_other_directory_with_legacy_console_encoding(self):
        result = subprocess.run(
            [sys.executable, "-B", str(SCRIPT), "--release-dir", str(self.root)],
            cwd=self.workdir, env={**os.environ, "PYTHONIOENCODING": "cp936"},
            capture_output=True, check=True,
        )
        report = json.loads(result.stdout)
        self.assertEqual(report["files"][0]["path"], self.artifact)

    def test_root_and_nested_qa_fail_on_explicit_failure_or_skipped_jump(self):
        (self.root / "logs" / "nested").mkdir(parents=True)
        (self.root / "audit.json").write_text('{"result":{"passed":false}}', encoding="utf-8")
        (self.root / "logs" / "nested" / "visual.json").write_text(
            '{"passed":true,"jumpCheckSkipped":true}', encoding="utf-8")
        report = self.inspect()
        self.assertFalse(report["staticReleasePassed"])
        self.assertTrue(any("audit.json: $.result.passed" in error for error in report["errors"]))
        self.assertTrue(any("logs/nested/visual.json: $.jumpCheckSkipped" in error for error in report["errors"]))

    def test_full_release_rejects_a_manifest_without_archives_or_recovery(self):
        report = inspect(argparse.Namespace(release_dir=self.root, manifest=None, archive=None, eplan_bin=None,
                                           delivery_mode="full-release"))
        self.assertFalse(report["staticReleasePassed"])
        self.assertTrue(any(".zw9" in error for error in report["errors"]))
        self.assertTrue(any("restore and base rebuild" in error for error in report["errors"]))


if __name__ == "__main__":
    unittest.main()
