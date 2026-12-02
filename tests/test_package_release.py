"""Reproducibility, staged verification and safe artifact handling."""

import argparse
import json
import os
from pathlib import Path
import stat
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch
import zipfile

from scripts.inspect_release import inspect
from scripts.package_release import package, portable_name


class PackageReleaseTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name) / "deliverables"
        self.root.mkdir()
        self.archive = self.root / "bundle.zip"
        self.artifact = self.root / "evidence.txt"
        self.artifact.write_bytes(b"Test evidence\n")

    def test_repeatable_and_preserves_native_storage_descriptors(self):
        descriptors = ("functions.FLK", "symbols.slK", "settings.xlk")
        for item in descriptors:
            (self.root / item).touch()
        with patch.object(os, "environ", {**os.environ, "SOURCE_DATE_EPOCH": "1704067200"}):
            first = package(self.root, self.archive, "release.json", "test")
            os.utime(self.artifact, (1_700_000_000, 1_700_000_000))
            second = package(self.root, self.archive, "release.json", "test")
        self.assertEqual(first["sha256"], second["sha256"])
        self.assertEqual(first["excludedLocks"], [])
        with zipfile.ZipFile(self.archive) as archive:
            self.assertEqual(archive.namelist(), sorted(["evidence.txt", "release.json", *descriptors]))
            manifest = json.loads(archive.read("release.json"))
            self.assertEqual(manifest["date"], "2024-01-01")
            self.assertEqual(manifest["files"][0]["bytes"], self.artifact.stat().st_size)

    def test_activity_lock_blocks_packaging_and_preserves_existing_package(self):
        package(self.root, self.archive)
        previous = self.archive.read_bytes()
        (self.root / "project.LcK").touch()
        with self.assertRaisesRegex(ValueError, "Activity locks: project.LcK"):
            package(self.root, self.archive)
        self.assertEqual(self.archive.read_bytes(), previous)

    def test_independent_release_inspection(self):
        result = package(self.root, self.archive)
        check = inspect(argparse.Namespace(release_dir=self.root, manifest=None, archive=self.archive, eplan_bin=None))
        self.assertTrue(check["staticReleasePassed"], check["errors"])
        self.assertEqual(check["archive"]["sha256"], result["sha256"])

    def test_rejects_sensitive_binaries_before_publishing(self):
        for name in ("EPLAN.api.dll", "symbols.PDB", "Newtonsoft.Json.dll", ".pdb"):
            with self.subTest(name=name):
                candidate = self.root / name
                candidate.touch()
                with self.assertRaisesRegex(ValueError, "Blocked release artifact"):
                    package(self.root, self.archive)
                self.assertFalse(self.archive.exists())
                self.assertFalse((self.root / "manifest.json").exists())
                candidate.unlink()

    def test_nonportable_names_and_symbolic_link(self):
        for bad in ("../slip", "dir\\alias", "dir/COM1.txt", "unknown:stream", "dir/name. "):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                portable_name(bad)
        alias = self.root / "alias.lck"
        try:
            alias.symlink_to(self.artifact)
        except OSError:
            alias.touch()
            real_lstat = Path.lstat

            def synthetic_lstat(path):
                return (SimpleNamespace(st_mode=stat.S_IFLNK)
                        if path == alias else real_lstat(path))

            with patch.object(Path, "lstat", synthetic_lstat), self.assertRaisesRegex(ValueError, "Symbolic link"):
                package(self.root, self.archive)
        else:
            with self.assertRaisesRegex(ValueError, "Symbolic link"):
                package(self.root, self.archive)

    def test_existing_release_survives_failed_selfcheck(self):
        package(self.root, self.archive)
        before = self.archive.read_bytes()
        manifest = (self.root / "manifest.json").read_bytes()
        self.artifact.write_bytes(b"Changes")
        with patch("scripts.package_release.inspect", return_value={"staticReleasePassed": False, "errors": ["failed"]}):
            with self.assertRaisesRegex(ValueError, "self-check failed"):
                package(self.root, self.archive)
        self.assertEqual(self.archive.read_bytes(), before)
        self.assertEqual((self.root / "manifest.json").read_bytes(), manifest)
