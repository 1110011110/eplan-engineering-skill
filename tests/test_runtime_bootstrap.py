import argparse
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
