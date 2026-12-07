import argparse
from contextlib import redirect_stderr
from io import StringIO
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from scripts import bootstrap_runtime as bootstrap


class BootstrapTests(unittest.TestCase):
    def test_dry_run_never_installs_or_writes_config(self):
        plan = {"ready": True, "method": "prebuilt"}
        with patch.object(bootstrap, "plan_install", return_value=plan), \
                patch.object(bootstrap, "install") as install, patch("builtins.print") as print_result:
            self.assertEqual(bootstrap.main(["--dry-run", "--write-config", "--install-python-deps"]), 0)
        install.assert_not_called()
        self.assertIn('"method": "prebuilt"', print_result.call_args.args[0])

    def test_verified_2027_prebuilt_needs_no_compiler(self):
        inventory = {
            "detectedVersionDirectory": "2027.0.3", "platformBin": "test/platform",
            "variantBin": "test/variant", "platformFiles": {"starter": True},
            "variantLauncherFiles": {"product": True}, "blockers": [],
        }
        with tempfile.TemporaryDirectory() as name, \
                patch.object(bootstrap.preflight_env, "inspect", return_value=inventory), \
                patch.object(bootstrap, "verified_prebuilt", return_value={}) as verify, \
                patch.object(bootstrap.importlib.util, "find_spec", return_value=True), \
                patch.object(bootstrap.shutil, "which", return_value=None), \
                patch.object(bootstrap, "IS_WINDOWS", True):
            plan = bootstrap.plan_install(bootstrap.options([]), Path(name))
        verify.assert_called_once()
        self.assertTrue(plan["ready"])
        self.assertEqual(plan["method"], "prebuilt")
        self.assertIn(bootstrap.BRIDGE, plan["assets"])
        self.assertIn("build-project-dsl", plan["projectCommands"])

    def test_failed_manifest_cannot_fall_through_to_an_install(self):
        inventory = {
            "detectedVersionDirectory": "2027.0.3", "platformBin": "test/platform",
            "variantBin": "test/variant", "platformFiles": {"starter": True},
            "variantLauncherFiles": {"product": True}, "blockers": [],
        }
        opts = argparse.Namespace(config=None, variant_bin=None, platform_bin=None, eplan_version=None,
                                  rebuild=False, dry_run=True, write_config=False, install_python_deps=False)
        with patch.object(bootstrap.preflight_env, "inspect", return_value=inventory), \
                patch.object(bootstrap, "verified_prebuilt", side_effect=ValueError("SHA256 mismatch")), \
                patch.object(bootstrap.importlib.util, "find_spec", return_value=True):
            plan = bootstrap.plan_install(opts)
        self.assertFalse(plan["ready"])
        self.assertTrue(any("SHA256 mismatch" in message for message in plan["blockers"]))

    def test_accepts_fitz_or_pymupdf_for_pymupdf_package(self):
        inventory = {
            "detectedVersionDirectory": "2027.0.3", "platformBin": "test/platform",
            "variantBin": "test/variant", "platformFiles": {"starter": True},
            "variantLauncherFiles": {"product": True}, "blockers": [],
        }
        for installed_mod in ("pymupdf", "fitz"):
            with self.subTest(module=installed_mod), tempfile.TemporaryDirectory() as name, \
                    patch.object(bootstrap.preflight_env, "inspect", return_value=inventory), \
                    patch.object(bootstrap, "verified_prebuilt", return_value={}), \
                    patch.object(bootstrap.importlib.util, "find_spec",
                                 side_effect=lambda mod, ok=installed_mod: True if mod in ("openpyxl", ok) else None), \
                    patch.object(bootstrap, "IS_WINDOWS", True):
                plan = bootstrap.plan_install(bootstrap.options([]), Path(name))
                self.assertEqual(plan["missingPythonPackages"], [])
                self.assertTrue(plan["ready"], plan)

    def test_roslyn_csc_dll_discovered_on_eplan_2025_and_2026(self):
        for version in ("2025.0.3", "2026.0.4"):
            with self.subTest(version=version), tempfile.TemporaryDirectory() as name:
                root = Path(name)
                dotnet_exe = root / "dotnet-root" / "dotnet.exe"
                roslyn_dll = root / "dotnet-root" / "sdk" / "8.0.400" / "Roslyn" / "bincore" / "csc.dll"
                dotnet_exe.parent.mkdir(parents=True)
                dotnet_exe.write_bytes(b"stub")
                roslyn_dll.parent.mkdir(parents=True)
                roslyn_dll.write_bytes(b"stub")
                inventory = {
                    "detectedVersionDirectory": version, "platformBin": "test/platform",
                    "variantBin": "test/variant", "platformFiles": {"starter": True},
                    "variantLauncherFiles": {"product": True}, "blockers": [],
                }
                def fake_which(cmd):
                    if cmd == "powershell":
                        return "powershell.exe"
                    if cmd == "dotnet":
                        return str(dotnet_exe)
                    return None
                with patch.object(bootstrap.preflight_env, "inspect", return_value=inventory), \
                        patch.object(bootstrap.importlib.util, "find_spec", return_value=True), \
                        patch.object(bootstrap.shutil, "which", side_effect=fake_which), \
                        patch.object(bootstrap, "IS_WINDOWS", True):
                    plan = bootstrap.plan_install(bootstrap.options([]), root)
                self.assertTrue(plan["ready"], plan)
                self.assertEqual(plan["method"], "build")
                self.assertEqual(Path(plan["compiler"]), roslyn_dll)

    def test_offline_pip_install_failure_warns_and_still_deploys_launcher(self):
        with tempfile.TemporaryDirectory() as name:
            root = Path(name)
            platform_bin = root / "platform"
            platform_bin.mkdir()
            (platform_bin / bootstrap.STARTER).write_bytes(b"starter")
            prebuilt = root / "runtime" / "prebuilt" / "eplan2027"
            prebuilt.mkdir(parents=True)
            fake_assets = {}
            for asset_name in ("EplanApiLauncher.exe", "EplanApiRuntime.dll"):
                asset_path = prebuilt / asset_name
                asset_path.write_bytes(b"MZfixture")
                fake_assets[asset_name] = asset_path
            destination = root / "runtime" / "local-bin"
            plan = {
                "ready": True,
                "version": "2027.0.3",
                "platformBin": str(platform_bin),
                "variantBin": str(root / "variant"),
                "method": "prebuilt",
                "prebuiltDir": str(prebuilt),
                "destination": str(destination),
                "assets": sorted(fake_assets),
                "missingPythonPackages": ["openpyxl", "PyMuPDF"],
                "installPythonDeps": True,
                "configOutput": None,
                "registerScript": None,
                "warnings": [],
                "blockers": [],
            }
            stderr_buf = StringIO()
            with redirect_stderr(stderr_buf), \
                    patch.object(bootstrap, "run", side_effect=RuntimeError("pip exited with code 1")), \
                    patch.object(bootstrap, "verified_prebuilt", return_value=fake_assets):
                bootstrap.install(plan, root=root)
            self.assertTrue((destination / "EplanApiLauncher.exe").is_file())
            self.assertTrue((destination / bootstrap.STARTER).is_file())
            self.assertFalse(plan["pythonDepsInstalled"])
            self.assertIn("WARNING:", stderr_buf.getvalue())
            self.assertTrue(any("pip exited with code 1" in w and "EplanApiLauncher.exe" in w for w in plan["warnings"]),
                            plan["warnings"])
