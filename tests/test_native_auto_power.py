"""Opt-in native 24 VDC auto layout on a disposable copy of an authorized seed.

Set EPLAN_NATIVE_GEOMETRY_LAUNCHER, EPLAN_NATIVE_GEOMETRY_SEED, and
EPLAN_NATIVE_AUTO_LAYOUT_FRAME. To run visual checks, also provide
EPLAN_NATIVE_AUTO_LAYOUT_PDF_OVERRIDES for the fitted frame in the exported PDF.
"""

from copy import deepcopy
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
LAUNCHER = os.environ.get("EPLAN_NATIVE_GEOMETRY_LAUNCHER")
SEED = os.environ.get("EPLAN_NATIVE_GEOMETRY_SEED")
FRAME = os.environ.get("EPLAN_NATIVE_AUTO_LAYOUT_FRAME")
PDF_OVERRIDES = os.environ.get("EPLAN_NATIVE_AUTO_LAYOUT_PDF_OVERRIDES")


def persistent_hashes(project):
    path = Path(project)
    database = path.with_suffix(".edb")
    return {file: hashlib.sha256(file.read_bytes()).hexdigest()
            for file in (path, *database.rglob("*"))
            if file.is_file() and file.suffix.casefold() != ".lck"}


@unittest.skipUnless(LAUNCHER and SEED and FRAME, "Requires an authorized native launcher, seed, and fitted frame")
class NativeAutoPowerTests(unittest.TestCase):
    def run_tool(self, exit_code, executable, *args):
        completed = subprocess.run([executable, *map(str, args)], capture_output=True, encoding="utf-8",
                                   errors="replace", timeout=120, check=False)
        self.assertEqual(completed.returncode, exit_code, completed.stdout + completed.stderr)

    def native(self, exit_code, *args):
        self.run_tool(exit_code, LAUNCHER, *args)

    def test_geometry_free_power_on_copy_and_rejected_pin_keeps_page(self):
        hashes_before = persistent_hashes(SEED)
        template = ROOT / "templates" / "project-spec.example-auto-power.json"
        spec = json.loads(template.read_text(encoding="utf-8"))
        spec["project"]["frame"] = FRAME
        page, = spec["powerPages"]
        page["replaceExisting"] = True
        self.assertEqual(page["layoutMode"], "auto")
        self.assertNotIn("wireRoutes", page)
        self.assertTrue(all(not {"x", "y", "box"} & row.keys() for row in page["placements"]))

        with tempfile.TemporaryDirectory(prefix="eplan-native-auto-power-") as folder:
            output = Path(folder)
            self.native(0, "create-seed", SEED, output / "working")
            working, = (output / "working").glob("*.elk")
            positive_spec = output / "positive-spec.json"
            positive_spec.write_text(json.dumps(spec, ensure_ascii=False), encoding="utf-8")
            generated = output / "generation.json"
            self.native(0, "generate-pages", working, positive_spec, generated,
                        "--pages", page["page"], "--no-backup")
            generation = json.loads(generated.read_text(encoding="utf-8"))["result"]["generation"]
            self.assertTrue(generation["passed"])
            drawn, = generation["pages"]
            self.assertEqual(drawn["state"], "generated")
            self.assertEqual(drawn["layoutEvidence"]["expectedConnections"], 3)
            self.assertEqual(drawn["nativeConnections"], 3)

            page_only = output / "page-only"
            self.native(0, "create-seed", working, page_only, "--keep-pages", page["page"])
            working, = page_only.glob("*.elk")
            verified = output / "verified"
            self.native(0, "verify-all", working, verified, "--tasks", "inspect,audit")
            audit = json.loads((verified / "audit.json").read_text(encoding="utf-8"))["result"]
            self.assertTrue(audit["passed"])
            for key in ("openDevicePins", "floatingFunctions", "outOfFramePlacements", "nearMissPins",
                        "missingPageTitles", "multiplePowerSuppliesPerPage"):
                self.assertFalse(audit[key], f"{key}: {audit[key]}")

            bad = deepcopy(spec)
            bad_page = bad["powerPages"][0]
            bad_page["branches"][0]["positivePin"] = "not-a-native-pin"
            negative_spec = output / "negative-spec.json"
            negative_spec.write_text(json.dumps(bad, ensure_ascii=False), encoding="utf-8")
            failure_report = output / "rejected.json"
            self.native(2, "generate-pages", working, negative_spec, failure_report,
                        "--pages", page["page"], "--no-backup")
            rejected = json.loads(failure_report.read_text(encoding="utf-8"))["result"]["generation"]["pages"][0]
            self.assertEqual(rejected["state"], "failed")
            self.assertTrue(rejected["unresolvedItems"])
            retained_path = output / "retained.json"
            self.native(0, "inspect", working, retained_path)
            baseline = json.loads((verified / "inspect.json").read_text(encoding="utf-8"))["result"]
            retained = json.loads(retained_path.read_text(encoding="utf-8"))["result"]
            self.assertEqual(retained, baseline)

            if PDF_OVERRIDES:
                pdf = output / "page.pdf"
                self.native(0, "export-pdf", working, pdf, "--pages", page["page"])
                self.run_tool(0, sys.executable, "-B", ROOT / "scripts" / "qa_pdf_visual.py", pdf,
                              "--overrides", PDF_OVERRIDES, "--schematic-pages", "1", "--no-jump-check")
        self.assertEqual(hashes_before, persistent_hashes(SEED))


if __name__ == "__main__":
    unittest.main()
