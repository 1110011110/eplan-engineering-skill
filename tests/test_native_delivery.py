"""Opt-in production gate checks against an isolated EPLAN circuit seed.

Supply EPLAN_NATIVE_DELIVERY_LAUNCHER and EPLAN_NATIVE_DELIVERY_SOURCE.
The fixture must contain circuit terminals and in-cabinet devices, with neither
the /800 panel nor the terminal report pages. Tests operate on newly copied seeds.
The optional EPLAN_NATIVE_DELIVERY_FRAME is an installed .fn1 filename.
The optional EPLAN_NATIVE_DELIVERY_FORMS lists approved installed report forms.
"""

import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


LAUNCHER = os.environ.get("EPLAN_NATIVE_DELIVERY_LAUNCHER")
SOURCE = os.environ.get("EPLAN_NATIVE_DELIVERY_SOURCE")
FRAME = os.environ.get("EPLAN_NATIVE_DELIVERY_FRAME")
FORMS = os.environ.get("EPLAN_NATIVE_DELIVERY_FORMS")


@unittest.skipUnless(LAUNCHER and SOURCE, "Requires a licensed launcher and isolated circuit fixture")
class NativeDeliveryTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(prefix="eplan-delivery-native-")
        self.addCleanup(temp.cleanup)
        self.output = Path(temp.name)

    def native(self, expected, *args):
        result = subprocess.run(
            [LAUNCHER, *map(str, args)], timeout=180, capture_output=True,
            encoding="utf-8", errors="replace", check=False,
        )
        self.assertEqual(result.returncode, expected, result.stdout + result.stderr)

    def read(self, path):
        return json.loads(path.read_text(encoding="utf-8"))["result"]

    def working_seed(self, *args):
        destination = self.output / "working"
        self.native(0, "create-seed", SOURCE, destination, *args)
        return Path(self.read(destination / "seed-report.json")["project"])

    def test_delivery_and_build_reports_block_missing_panels_and_terminal_reports(self):
        working = self.working_seed()
        audit = self.output / "audit.json"
        self.native(2, "audit", working, audit, "--delivery-mode", "full-release")
        result = self.read(audit)["deliverables"]
        self.assertFalse(result["designReviewReady"])
        self.assertFalse(result["fullReleaseReady"])
        self.assertTrue(result["cabinetsWithoutPanelLayout"])
        self.assertIn("TerminalConnectiondiagram", result["missingRequiredReports"])
        self.assertTrue(result["repairActions"])

        verification = self.output / "verification"
        self.native(2, "verify-all", working, verification, "--delivery-mode", "design-review", "--tasks", "inspect")
        self.assertEqual(self.read(verification / "audit.json")["deliverables"]["mode"], "design-review")
        self.assertTrue(any(item["task"] == "audit" and item["exitCode"] == 2
                            for item in self.read(verification / "verify-all.json")["tasks"]))

        report = self.output / "reports"
        self.native(2, "build-reports", working, report, "--backup-zw1")
        result = self.read(report / "build-reports.json")
        self.assertFalse(result["passed"])
        self.assertTrue(result["deliverables"]["cabinetsWithoutPanelLayout"])
        self.assertTrue(any("TerminalConnectiondiagram" in result["deliverables"][field]
                            for field in ("missingRequiredReports", "presentReportTypes")))
        self.assertFalse((report / "project.zw1").exists())

    def test_named_plan_page_is_included_in_strict_audit(self):
        working = self.working_seed()
        plan = self.output / "approved-plan.json"
        missing_page = "=QA+c01/99"
        plan.write_text(json.dumps({"schemaVersion": 1, "motorPages": [{"page": missing_page}],
                                    "powerPages": [{"page": "=QA+c01/20"}]}), encoding="utf-8")
        audit = self.output / "plan-audit.json"
        self.native(2, "audit", working, audit, "--delivery-mode", "design-review", "--plan", plan)
        summary = self.read(audit)["deliverables"]
        self.assertTrue(summary["planChecked"])
        self.assertIn(missing_page, summary["missingPlannedPages"])

    @unittest.skipUnless(FORMS and FRAME, "Requires approved installed .fNN forms and .fn1 frame")
    def test_form_import_frame_and_dual_archive_rebuild(self):
        working = self.working_seed("--forms", FORMS, "--frame", FRAME, "--apply-frame")
        seed = self.read(working.parent / "seed-report.json")
        self.assertTrue(seed["defaultFrameVerified"])
        self.assertEqual(seed["plotFrame"], Path(FRAME).name)
        self.assertEqual(set(seed["embeddedForms"]), set(FORMS.split(",")))
        report = self.output / "release"
        self.native(0, "build-reports", working, report, "--allow-incomplete", "--forms", FORMS,
                    "--backup-zw1", "--base-zw9", "--verify-restore")
        built = self.read(report / "build-reports.json")
        self.assertTrue(built["restoreVerified"])
        self.assertTrue(built["baseVerified"])
        for identity in ("pageIdentities", "reportIdentities"):
            self.assertEqual(built["projectSnapshot"][identity], built["restoredSnapshot"][identity])
            self.assertEqual(built["projectSnapshot"][identity], built["baseRestoredSnapshot"][identity])
        self.assertTrue((report / "project.zw1").is_file())
        self.assertTrue((report / "project.zw9").is_file())
