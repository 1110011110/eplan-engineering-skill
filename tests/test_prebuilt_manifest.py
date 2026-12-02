"""Check the published runtime independently of privacy_audit and bootstrap."""

import hashlib
from pathlib import Path
import re
import unittest


PREBUILT = Path(__file__).resolve().parents[1] / "runtime" / "prebuilt" / "eplan2027"
EXPECTED = {
    "BackupActionOperations.dll", "EplanApiLauncher.exe", "EplanApiLauncher.exe.config",
    "EplanApiRuntime.dll", "EplanEngineering.DataPortalBridge.dll", "MergeOperations.dll",
    "NativeLauncher.exe", "NativeLauncher.exe.config", "ProductionMergeWorker.dll",
}


class PrebuiltManifestTests(unittest.TestCase):
    def test_exact_assets_and_sha256(self):
        manifest = PREBUILT / "checksums.sha256"
        self.assertFalse(manifest.is_symlink())
        rows = {}
        for line in manifest.read_text(encoding="ascii").splitlines():
            parsed = re.fullmatch(r"([0-9a-f]{64})  ([a-zA-Z0-9_.-]+)", line)
            self.assertIsNotNone(parsed, line)
            digest, name = parsed.groups()
            self.assertNotIn(name, rows)
            rows[name] = digest
        self.assertEqual(set(rows), EXPECTED)
        self.assertEqual({path.name for path in PREBUILT.iterdir()},
                         EXPECTED | {"checksums.sha256", "BUILD_PROVENANCE.md"})
        for name, digest in rows.items():
            with self.subTest(name=name):
                asset = PREBUILT / name
                self.assertFalse(asset.is_symlink())
                contents = asset.read_bytes()
                if asset.suffix in {".dll", ".exe"}:
                    self.assertTrue(contents.startswith(b"MZ"))
                self.assertEqual(hashlib.sha256(contents).hexdigest(), digest)
