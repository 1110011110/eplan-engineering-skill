"""Offline unit tests for scripts/init_local_config.py data-root scoring and .alk inventory."""

from __future__ import annotations

from contextlib import redirect_stdout
from io import StringIO
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from scripts import init_local_config, preflight_env


class InitLocalConfigTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.env = patch.object(os, "environ", {"HOME": str(self.root), "USERPROFILE": str(self.root)})
        self.env.start()
        self.addCleanup(self.env.stop)

    def _create_installation(self, drive_root: Path, version: str = "2027.0.3") -> None:
        platform = drive_root / "EPLAN" / "Platform" / version / "Bin"
        variant = drive_root / "EPLAN" / "Electric P8" / version / "Bin"
        platform.mkdir(parents=True)
        variant.mkdir(parents=True)
        for name in preflight_env.PLATFORM_FILES:
            (platform / name).write_bytes(b"fixture")
        (variant / "W3u.exe").write_bytes(b"fixture")

    def _run(self, *args: str) -> dict:
        out = StringIO()
        with redirect_stdout(out):
            rc = init_local_config.main(list(args))
        self.assertEqual(rc, 0)
        return json.loads(out.getvalue())

    def test_detect_installation_prefers_populated_data_root_and_selects_single_alk(self):
        primary = self.root / "drive-primary"
        secondary = self.root / "drive-secondary"
        self._create_installation(primary, "2027.0.3")
        # Empty primary data root vs populated secondary data root.
        (primary / "Users" / "Public" / "EPLAN" / "Data" / "Parts").mkdir(parents=True)
        pop_data = secondary / "Users" / "Public" / "EPLAN" / "Data"
        alk = pop_data / "Parts" / "Corp.A" / "standard.alk"
        alk.parent.mkdir(parents=True)
        alk.write_bytes(b"fixture-alk")
        alk.with_suffix(".adb").mkdir()
        (pop_data / "Macros" / "Corp.A").mkdir(parents=True)
        (pop_data / "Macros" / "Corp.A" / "sample.ema").write_bytes(b"ema")

        out_file = self.root / "config" / "local.json"
        with patch.object(preflight_env, "registry_paths", return_value=preflight_env.RegistryPaths()), \
                patch.object(preflight_env, "fixed_drive_roots", return_value=[primary, secondary]):
            receipt = self._run("--auto", "--dry-run", "--output", str(out_file))

        self.assertEqual(receipt["config"]["eplanDataRoot"], str(pop_data.resolve()))
        self.assertEqual(receipt["config"]["partsDatabase"], str(alk.resolve()))
        self.assertEqual(len(receipt["discoveredPartsDatabases"]), 1)
        self.assertFalse(any("Multiple .alk" in msg for msg in receipt["advisories"]))

    def test_multiple_alk_libraries_emit_advisory_and_leave_parts_database_unset(self):
        drive = self.root / "drive-multi"
        self._create_installation(drive, "2027.0.3")
        data = drive / "Users" / "Public" / "EPLAN" / "Data"
        for sub, name in (("Corp.A", "first.alk"), ("Corp.B", "second.alk"), ("backup", "ignored.alk")):
            alk = data / "Parts" / sub / name
            alk.parent.mkdir(parents=True)
            alk.write_bytes(b"fixture-alk")
            alk.with_suffix(".adb").mkdir()

        out_file = self.root / "config" / "multi.json"
        with patch.object(preflight_env, "registry_paths", return_value=preflight_env.RegistryPaths()), \
                patch.object(preflight_env, "fixed_drive_roots", return_value=[drive]):
            receipt = self._run("--auto", "--dry-run", "--output", str(out_file))

        self.assertIsNone(receipt["config"]["partsDatabase"])
        self.assertEqual(len(receipt["discoveredPartsDatabases"]), 2)
        self.assertTrue(any("Multiple .alk parts databases" in msg for msg in receipt["advisories"]))


if __name__ == "__main__":
    unittest.main()
