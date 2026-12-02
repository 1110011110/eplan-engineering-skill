"""Opt-in EPLAN checks on an authorized seed and a saved negative geometry fixture.

Set EPLAN_NATIVE_GEOMETRY_LAUNCHER and EPLAN_NATIVE_GEOMETRY_SEED for the probe.
Also set EPLAN_NATIVE_GEOMETRY_BAD_PROJECT to verify a saved floating supply and
an out-of-frame motor. EPLAN_NATIVE_GEOMETRY_EXPECT_DRAWING_BOUNDS can hold
the expected logical left,bottom,right,top for a known frame fixture. Host
installation overrides can use the launcher environment.
EPLAN_NATIVE_GEOMETRY_R05_COPY can name an isolated, byte-verified copy of the
72-page project containing connected native multiline macros.

For the independent no-license checks, set EPLAN_NATIVE_GEOMETRY_RULES_SMOKE
to the compiled fixture executable and EPLAN_PLATFORM_BIN to the API Bin.
The fixture defaults to EplanApiRuntime.dll beside the executable; override
that with EPLAN_NATIVE_GEOMETRY_RULES_RUNTIME if the layout differs.
"""

import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


LAUNCHER = os.environ.get("EPLAN_NATIVE_GEOMETRY_LAUNCHER")
SEED = os.environ.get("EPLAN_NATIVE_GEOMETRY_SEED")
BAD_PROJECT = os.environ.get("EPLAN_NATIVE_GEOMETRY_BAD_PROJECT")
EXPECTED_DRAWING_BOUNDS = os.environ.get("EPLAN_NATIVE_GEOMETRY_EXPECT_DRAWING_BOUNDS")
RULES_SMOKE = os.environ.get("EPLAN_NATIVE_GEOMETRY_RULES_SMOKE")
R05_COPY = os.environ.get("EPLAN_NATIVE_GEOMETRY_R05_COPY")


def source_hashes(project, *, all_persistent_files=True):
    source = Path(project)
    database = source.with_suffix(".edb")
    # EPLAN refreshes the root user view index even when the design model is opened read-only.
    user_state = set() if all_persistent_files else {database / "User.eod", database / "User.eox"}
    files = [source, *(p for p in database.rglob("*") if p.is_file() and p not in user_state
                       and p.suffix.casefold() != ".lck")]
    return {str(path): hashlib.sha256(path.read_bytes()).hexdigest() for path in files}


@unittest.skipUnless(RULES_SMOKE, "Set EPLAN_NATIVE_GEOMETRY_RULES_SMOKE for the compiled offline fixture")
class GeometryRulesSmokeTests(unittest.TestCase):
    def test_compiled_geometry_rules_without_native_host(self):
        platform = os.environ.get("EPLAN_PLATFORM_BIN")
        self.assertTrue(platform, "Set EPLAN_PLATFORM_BIN to the directory supplying the API assemblies")
        runtime = os.environ.get("EPLAN_NATIVE_GEOMETRY_RULES_RUNTIME") or Path(RULES_SMOKE).with_name(
            "EplanApiRuntime.dll"
        )
        completed = subprocess.run(
            [RULES_SMOKE, str(runtime), platform], capture_output=True, encoding="utf-8",
            errors="replace", timeout=30, check=False,
        )
        self.assertEqual(completed.returncode, 0, completed.stdout + completed.stderr)


@unittest.skipUnless(LAUNCHER and SEED, "Requires an authorized EPLAN launcher and native fixture")
class NativeGeometryAuditTests(unittest.TestCase):
    def setUp(self):
        output = tempfile.TemporaryDirectory()
        self.addCleanup(output.cleanup)
        self.output = Path(output.name)

    def run_native(self, expected, *args):
        completed = subprocess.run(
            [LAUNCHER, *map(str, args)], capture_output=True, encoding="utf-8",
            errors="replace", timeout=120, check=False,
        )
        allowed = (expected,) if isinstance(expected, int) else expected
        self.assertIn(completed.returncode, allowed, completed.stdout + completed.stderr)

    def load_result(self, path):
        report = json.loads(path.read_text(encoding="utf-8"))
        self.assertTrue(report["readOnly"])
        return report["result"]

    @unittest.skipUnless(R05_COPY, "Requires the isolated 72-page multiline macro project")
    def test_connected_multiline_macro_auxiliaries_and_terminal_bridge(self):
        output = self.output / "r05.json"
        initial = source_hashes(R05_COPY, all_persistent_files=False)
        self.run_native((0, 2), "audit", R05_COPY, output)
        audit = self.load_result(output)
        self.assertEqual(audit["counts"]["pages"], 72)
        self.assertEqual(audit["counts"]["floatingFunctions"], 0)
        self.assertFalse(audit["floatingFunctions"])
        unused = audit["unusedAuxiliaryPins"]
        self.assertTrue(unused)
        self.assertEqual(audit["counts"]["unusedAuxiliaryPins"], len(unused))
        self.assertTrue(all(row["symbol"] in {"DCP", "DCPP3", "PLCCP", "NWB1CPPO"} for row in unused))
        self.assertTrue(all(row["kind"] == "unusedAuxiliaryPin" for row in unused))
        open_pins = audit["openDevicePins"]
        self.assertFalse({(row["objectId"], row["index"]) for row in open_pins}
                         & {(row["objectId"], row["index"]) for row in unused})
        self.assertFalse(any(row["symbol"] == "X2_NB" and row["index"] in {2, 3} for row in open_pins))
        self.assertEqual(initial, source_hashes(R05_COPY, all_persistent_files=False))

    def test_expected_frame_mismatch_fails_with_page_evidence(self):
        output = self.output / "unexpected-frame.json"
        self.run_native(2, "audit", SEED, output, "--expected-frame", "ExpectedSyntheticFrame.fn1")
        audit = self.load_result(output)
        self.assertFalse(audit["passed"])
        self.assertTrue(audit["inconsistentPlotFrames"])
        self.assertTrue(all(row["expectedFrame"] == "ExpectedSyntheticFrame" and row["reason"] == "unexpectedFrame"
                            for row in audit["inconsistentPlotFrames"]))

    def test_probe_reads_native_frame_and_variant(self):
        output = self.output / "probe.json"
        initial = source_hashes(SEED)
        self.run_native(0, "probe-geometry", SEED, output, "--library", "IEC_symbol",
                        "--symbol", "M3", "--variant", "0")
        report = self.load_result(output)
        self.assertEqual(initial, source_hashes(SEED))
        self.assertTrue(report["passed"])
        self.assertTrue(report["sourceProjectReadOnly"])
        self.assertFalse(report["sourceProjectOpened"])
        self.assertTrue(report["inspectedSnapshot"])
        self.assertEqual(report["previewIsolation"], "temporaryProjectCopy")
        self.assertTrue(any(row["gridSize"] > 0 and row["bounds"]["right"] > row["bounds"]["left"]
                            for row in report["pages"] if row["bounds"]))
        for row in report["pages"]:
            drawing = row["drawingBounds"]
            if drawing is None:
                self.assertIsNone(row["drawingBoundsSource"])
                continue
            outer = row["bounds"]
            self.assertNotEqual(drawing, outer)
            self.assertGreaterEqual(drawing["left"], outer["left"] - .25)
            self.assertGreaterEqual(drawing["bottom"], outer["bottom"] - .25)
            self.assertLessEqual(drawing["right"], outer["right"] + .25)
            self.assertLessEqual(drawing["top"], outer["top"] + .25)
            self.assertEqual(row["drawingBoundsSource"], "nativePlotFrameBoundaryRules")
            self.assertEqual(row["drawingBoundsUnits"], "logicalPageCoordinates")
        if EXPECTED_DRAWING_BOUNDS:
            expected = [float(value) for value in EXPECTED_DRAWING_BOUNDS.split(",")]
            self.assertEqual(len(expected), 4)
            measured = [[row["drawingBounds"][edge] for edge in ("left", "bottom", "right", "top")]
                        for row in report["pages"] if row["drawingBounds"] is not None]
            self.assertTrue(any(all(abs(a - b) <= .02 for a, b in zip(
                actual, expected, strict=True
            )) for actual in measured), measured)
        variant = report["symbolVariant"]
        self.assertEqual(variant["symbol"], "M3")
        self.assertGreater(variant["bounds"]["right"], variant["bounds"]["left"])
        self.assertTrue(variant["pinOffsets"])
        for pin in variant["pinOffsets"]:
            self.assertIsNotNone(pin["direction"])
            self.assertEqual(set(pin["offset"]), {"x", "y"})

        special_output = self.output / "special.json"
        self.run_native(0, "probe-geometry", SEED, special_output, "--library", "SPECIAL",
                        "--symbol", "DCP", "--variant", "2")
        special = self.load_result(special_output)["symbolVariant"]
        self.assertEqual((special["library"], special["symbol"], special["variant"]), ("SPECIAL", "DCP", 2))
        self.assertEqual(special["pinOffsets"][0]["direction"], "Down")
        self.assertEqual(initial, source_hashes(SEED))

    @unittest.skipUnless(BAD_PROJECT, "Requires the saved floating supply/out-of-frame motor fixture")
    def test_bad_geometry_failures_propagate_to_verify_all(self):
        output = self.output / "audit.json"
        initial = source_hashes(BAD_PROJECT, all_persistent_files=False)
        self.run_native(2, "audit", BAD_PROJECT, output)
        audit = self.load_result(output)
        self.assertFalse(audit["passed"])
        self.assertTrue(any(row["symbol"] == "DCP" for row in audit["openDevicePins"]))
        self.assertTrue(any(row["device"]["symbol"] == "DCP" for row in audit["floatingFunctions"]))
        motor = next(row for row in audit["outOfFramePlacements"] if row["symbol"] == "M3")
        self.assertGreater(max(motor["overhangMm"].values()), 0)
        self.assertTrue(any(row["symbol"] == "M3" and row["pinLabel"] and
                            isinstance(row["nativeIndex"], int) for row in audit["openDevicePins"]))
        self.assertTrue(any(0 < row["distanceMm"] <= 8 for row in audit["nearMissPins"]))
        self.assertTrue(all(row["source"]["objectId"] != row["target"]["objectId"]
                            for row in audit["nearMissPins"]))
        supplies = audit["multiplePowerSuppliesPerPage"]
        self.assertTrue(any(row["independentSupplyCount"] >= 2 and
                            all(item["bipolarOutputs"] for item in row["supplies"]) for row in supplies))
        self.assertEqual(audit["counts"]["openDevicePins"], len(audit["openDevicePins"]))
        self.run_native(2, "verify-all", BAD_PROJECT, self.output / "verify", "--tasks", "audit")
        verify = self.load_result(self.output / "verify" / "verify-all.json")
        self.assertFalse(verify["passed"])
        self.assertEqual(verify["tasks"][0]["exitCode"], 2)
        self.assertEqual(initial, source_hashes(BAD_PROJECT, all_persistent_files=False))


if __name__ == "__main__":
    unittest.main()
