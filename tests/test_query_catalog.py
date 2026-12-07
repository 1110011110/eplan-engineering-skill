"""Offline unit tests for scripts/query_catalog.py including brand-pinout-presets.json integration."""

from __future__ import annotations

from contextlib import redirect_stderr, redirect_stdout
from io import StringIO
import json
from pathlib import Path
import tempfile
import unittest

from scripts import query_catalog


class QueryCatalogPresetsTests(unittest.TestCase):
    def _run(self, *args: str, expected_code: int = 0) -> dict | None:
        stdout, stderr = StringIO(), StringIO()
        with redirect_stdout(stdout), redirect_stderr(stderr):
            try:
                rc = query_catalog.main(list(args))
            except SystemExit as exc:
                rc = exc.code if isinstance(exc.code, int) else 2
        self.assertEqual(rc, expected_code, stdout.getvalue() + stderr.getvalue())
        if expected_code == 0 and stdout.getvalue().strip():
            return json.loads(stdout.getvalue())
        return None

    def test_presets_mode_loads_and_filters_by_brand_family_category_and_exact(self):
        all_presets = self._run("--presets")
        self.assertEqual(all_presets["schemaVersion"], 1)
        self.assertGreaterEqual(len(all_presets["presets"]), 30)

        # Corporate suffix & brand alias normalization works in --presets.
        siemens = self._run("--presets", "--brand", "Siemens AG")
        self.assertTrue(siemens["presets"])
        self.assertTrue(all(row["brand"] == "SIE" for row in siemens["presets"]))

        mw = self._run("--presets", "--brand", "MWP", "--category", "psu")
        self.assertGreaterEqual(len(mw["presets"]), 3)
        self.assertTrue(all(row["brand"] == "MW" for row in mw["presets"]))

        chint = self._run("--presets", "--brand", "正泰电器股份有限公司")
        self.assertTrue(chint["presets"])
        self.assertTrue(all(row["brand"] == "CHINT" for row in chint["presets"]))

        sv660 = self._run("--presets", "--family", "SV660F")
        self.assertEqual([row["id"] for row in sv660["presets"]], ["ino-sv660f-s5r5i-fs"])

        st25 = self._run("--presets", "--model", "ST 2.5")
        self.assertEqual([row["id"] for row in st25["presets"]], ["pxc-st-2-5-3031212"])

        exact_only = self._run("--presets", "--exact-only", "--list")
        self.assertTrue(exact_only["presets"])
        self.assertTrue(all(row["exact"] is True and "pinGroups" not in row for row in exact_only["presets"]))

        by_id = self._run("--presets", "--preset-id", "pilz-pnoz-s4-750104")
        self.assertEqual(len(by_id["presets"]), 1)
        self.assertEqual(by_id["presets"][0]["orderNumber"], "750104")

    def test_default_query_enriches_verified_parts_and_exposes_preset_only_models(self):
        enriched = self._run("--model", "NDR-240-24", "--brand", "Mean Well")
        self.assertEqual(len(enriched["parts"]), 1)
        part = enriched["parts"][0]
        self.assertIn("pinoutPreset", part)
        self.assertEqual(part["pinoutPreset"]["id"], "mw-ndr-240-24")
        self.assertTrue(part["pinoutPreset"]["pinGroups"]["power"])
        self.assertEqual([p["id"] for p in enriched["presets"]], ["mw-ndr-240-24"])

        # Model present only in brand-pinout-presets.json still returns matching preset!
        fx5u = self._run("--model", "FX5U-32MT/ES")
        self.assertEqual(fx5u["parts"], [])
        self.assertEqual([p["id"] for p in fx5u["presets"]], ["mit-fx5u-32mt-es"])

    def test_find_preset_and_output_protection_and_cli_validation(self):
        preset = query_catalog.find_preset("6ES7515-2AM02-0AB0", brand="Siemens AG")
        self.assertIsNotNone(preset)
        self.assertEqual(preset["id"], "sie-s7-1500-1515-2pn")

        # Cannot overwrite brand-pinout-presets.json via --output.
        self._run("--presets", "--output", str(query_catalog.BRAND_PRESETS), expected_code=2)

        # Valid --output writes JSON file cleanly.
        with tempfile.TemporaryDirectory() as tmp:
            out_file = Path(tmp) / "presets.json"
            self._run("--presets", "--brand", "SMC", "--output", str(out_file), expected_code=0)
            written = json.loads(out_file.read_text(encoding="utf-8"))
            self.assertTrue(written["presets"])

        # Invalid option combinations fail with exit code 2.
        for bad_args in (
            ("--family", "S7-1500"),
            ("--preset-id", "sie-s7-1500-1515-2pn"),
            ("--exact-only",),
            ("--presets", "--starter-bom"),
            ("--presets", "--catalog", "foo.json"),
        ):
            with self.subTest(bad_args=bad_args):
                self._run(*bad_args, expected_code=2)


if __name__ == "__main__":
    unittest.main()
