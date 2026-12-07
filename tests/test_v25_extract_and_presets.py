"""Offline tests for legacy PDF pre-extraction (extract_legacy_pdf.py) and brand pinout presets."""

from __future__ import annotations

from contextlib import redirect_stdout
import hashlib
import importlib.util
from io import StringIO
import json
import math
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest import mock
from urllib.parse import urlsplit

from scripts import (
    check_source_coverage,
    extract_legacy_pdf,
    privacy_audit,
)

ROOT = Path(__file__).resolve().parents[1]
PRESETS_PATH = ROOT / "catalog" / "brand-pinout-presets.json"
HAS_PYMUPDF = bool(importlib.util.find_spec("pymupdf") or importlib.util.find_spec("fitz"))


def _build_synthetic_legacy_pdf(pdf_path: Path) -> None:
    pymupdf = extract_legacy_pdf.require_pymupdf()
    a3_w, a3_h = 420 * 72 / 25.4, 297 * 72 / 25.4
    a4_w, a4_h = 297 * 72 / 25.4, 210 * 72 / 25.4

    pages_content = [
        (a3_w, a3_h, "1. Main AC Infeed 380V", [
            "MAIN INFEED 3AC 380V 3P+N+PE",
            "Device: =LINE01+c01-10QF1  10QM1  10XT1",
            "Wires: 1L1  1L2  1L3  Cable: RVV 5x6 mm2",
        ]),
        (a4_w, a4_h, "2. 24VDC Power Distribution", [
            "24V DC POWER SUPPLY & DC DISTRIBUTION",
            "PSU: 20PS1 (NDR-240-24)  Protector: 20QF2  Strip: 20XT1",
            "Potentials: +V  -V  24V0101  0V0101",
        ]),
        (a4_w, a4_h, "3. Press Servo Axis", [
            "SERVO DRIVE & MOTOR AXIS 1",
            "Drive: =LINE01+c01-50SD1 (SV660FS5R5I-FS)  Motor: 50M1",
            "Brake Relay: 50KA1  Connectors: CN1 CN2  Harness: 50W1  TRVV 4x1.5 mm2",
        ]),
        (a4_w, a4_h, "4. PROFINET Network Topology", [
            "PROFINET ETHERNET NETWORK TOPOLOGY",
            "Switch: 105SW1 (SCALANCE XB008) RJ45 CAT6  Cable: -105W1",
            "IP Table: 192.0.2.10  192.0.2.11  192.0.2.21",
        ]),
        (a4_w, a4_h, "5. PLC & I/O Station", [
            "PLC CPU 1515-2 PN & REMOTE I/O MODULE",
            "Station: 150PLC1  IM1  Addresses: I0.0  I0.1  Q0.0  %Q0.1",
            "Control Wire: 150-01",
        ]),
        (a4_w, a4_h, "6. Valve Group & Field Sensors", [
            "PNEUMATIC SOLENOID VALVE GROUP & FIELD SENSORS",
            "Valves: 200YV1  200YV2 (SY3000)  Sensors: 200SQ1 (D-M9P)  200SB1  200HL1",
            "Field Cable: RVVP 3x0.5 mm2",
        ]),
        (a4_w, a4_h, "7. Safety Circuit E-Stop", [
            "EMERGENCY STOP SAFETY RELAY CIRCUIT (SIL3 / PLR)",
            "Safety Relay: 600KAS1 (PNOZ s4)  Contactor: 600KM1  E-Stop: 600SB1",
            "Channels: STO1  STO2  EDM Feedback",
        ]),
        (a3_w, a3_h, "8. Panel Layout & Door Cutout", [
            "MOUNTING PLATE PANEL LAYOUT & DOOR CUTOUT",
            "Enclosure 800x600 mm  DIN RAIL  40x60 duct",
            "Cutout: HMI MTP1000 & E-Stop Operator",
        ]),
    ]

    toc = []
    with pymupdf.open() as doc:
        for index, (w, h, bookmark, lines) in enumerate(pages_content, 1):
            page = doc.new_page(width=w, height=h)
            y = 48
            for line in lines:
                page.insert_text((36, y), line, fontsize=11)
                y += 22
            toc.append([1, bookmark, index])
        doc.set_toc(toc)
        doc.save(pdf_path)


class LegacyPdfExtractorTests(unittest.TestCase):
    @unittest.skipUnless(HAS_PYMUPDF, "PyMuPDF is required for PDF extraction tests")
    def test_extract_multipage_synthetic_pdf_and_coverage_compatibility(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            pdf_path = root / "legacy-sample.pdf"
            out_dir = root / "extracted"
            _build_synthetic_legacy_pdf(pdf_path)
            before_sha = hashlib.sha256(pdf_path.read_bytes()).hexdigest()

            stdout = StringIO()
            with redirect_stdout(stdout):
                rc = extract_legacy_pdf.main([
                    str(pdf_path),
                    "--output-dir", str(out_dir),
                    "--dpi", "96",
                    "--source-id", "LINE01-OLD",
                ])
            self.assertEqual(rc, 0)
            self.assertEqual(hashlib.sha256(pdf_path.read_bytes()).hexdigest(), before_sha)

            cli_summary = json.loads(stdout.getvalue())
            self.assertEqual(cli_summary["sourceId"], "LINE01-OLD")
            self.assertEqual(cli_summary["sha256"], before_sha)
            self.assertEqual(cli_summary["pageCount"], 8)
            self.assertEqual(cli_summary["renderedPages"], 8)

            inventory = json.loads((out_dir / "legacy-inventory.json").read_text(encoding="utf-8"))
            self.assertEqual(inventory["schemaVersion"], 1)
            self.assertEqual(inventory["sourceDocument"]["sha256"], before_sha)
            self.assertEqual(inventory["sourceDocument"]["fileName"], "legacy-sample.pdf")
            self.assertEqual(len(inventory["bookmarks"]), 8)
            self.assertEqual(len(inventory["pages"]), 8)

            for idx in range(1, 9):
                png = out_dir / "pages" / f"page-{idx:03d}.png"
                self.assertTrue(png.is_file(), png)
                self.assertTrue(png.read_bytes().startswith(b"\x89PNG\r\n\x1a\n"))

            pages = inventory["pages"]
            self.assertEqual((pages[0]["paperFormat"], pages[0]["orientation"]), ("A3", "landscape"))
            self.assertEqual((pages[1]["paperFormat"], pages[1]["orientation"]), ("A4", "landscape"))
            self.assertEqual((pages[7]["paperFormat"], pages[7]["orientation"]), ("A3", "landscape"))

            expected_categories = [
                "ac_infeed", "dc24v_power", "drive_motor", "network_topology",
                "plc_io", "valve_field", "safety", "panel_door",
            ]
            self.assertEqual([p["inferredCategory"] for p in pages], expected_categories)

            uniq = inventory["summary"]["uniqueCandidatesByCategory"]
            self.assertIn("=LINE01+c01-10QF1", uniq["breaker"])
            self.assertIn("10QM1", uniq["breaker"])
            self.assertIn("20QF2", uniq["breaker"])
            self.assertIn("50KA1", uniq["contactor_relay"])
            self.assertIn("600KAS1", uniq["contactor_relay"])
            self.assertIn("600KM1", uniq["contactor_relay"])
            self.assertIn("=LINE01+c01-50SD1", uniq["motor_drive"])
            self.assertIn("50M1", uniq["motor_drive"])
            self.assertIn("150PLC1", uniq["plc_io"])
            self.assertIn("IM1", uniq["plc_io"])
            self.assertIn("I0.0", uniq["plc_io"])
            self.assertIn("Q0.0", uniq["plc_io"])
            self.assertIn("%Q0.1", uniq["plc_io"])
            self.assertIn("200YV1", uniq["valve_sensor"])
            self.assertIn("200SQ1", uniq["valve_sensor"])
            self.assertIn("200SB1", uniq["valve_sensor"])
            self.assertIn("200HL1", uniq["valve_sensor"])
            self.assertIn("10XT1", uniq["terminal"])
            self.assertIn("20XT1", uniq["terminal"])
            self.assertIn("20PS1", uniq["power"])
            self.assertEqual(uniq["ip"], ["192.0.2.10", "192.0.2.11", "192.0.2.21"])
            self.assertIn("1L1", pages[0]["wireNumbers"])
            self.assertIn("24V0101", pages[1]["wireNumbers"])
            self.assertIn("150-01", pages[4]["wireNumbers"])
            self.assertTrue(any("RVV" in s.upper() for s in inventory["summary"]["uniqueCableSpecs"]))
            self.assertTrue(any("CAT6" in s.upper() for s in inventory["summary"]["uniqueCableSpecs"]))

            draft_path = out_dir / "source-manifest.draft.json"
            draft = json.loads(draft_path.read_text(encoding="utf-8"))
            self.assertEqual(draft["schemaVersion"], 1)
            self.assertEqual(draft["reviewStatus"], "draft")
            self.assertEqual(draft["sourcePages"], [f"S{i:02d}" for i in range(1, 9)])
            self.assertEqual(len(draft["blocks"]), 8)

            empty_inspect = {"result": {"pages": [], "connections": []}}
            inspect_path = root / "inspect-empty.json"
            inspect_path.write_text(json.dumps(empty_inspect), encoding="utf-8")
            draft_report = check_source_coverage.check(draft_path, inspect_path)
            hint_codes = {h["code"] for h in draft_report["repairHints"]}
            self.assertNotIn("invalidCoverageEvidence", hint_codes)
            self.assertEqual(draft_report["sourcePageCount"], 8)
            self.assertEqual(draft_report["requiredBlocks"], 8)
            self.assertIn("unmappedFunctionBlock", hint_codes)

            target_specs = [
                ("=LINE01+c01/10", "Circuit", ["=LINE01+c01-10QF1"]),
                ("=LINE01+c01/20", "Circuit", ["=LINE01+c01-20PS1"]),
                ("=LINE01+c01/50", "Circuit", ["=LINE01+c01-50SD1"]),
                ("=LINE01+c01/105", "Circuit", ["=LINE01+c01-105SW1"]),
                ("=LINE01+c01/150", "Circuit", ["=LINE01+c01-150PLC1"]),
                ("=LINE01+c01/200", "Circuit", ["=LINE01+c01-200YV1"]),
                ("=LINE01+c01/600", "Circuit", ["=LINE01+c01-600KAS1"]),
                ("=LINE01+c01/805", "PanelLayout", []),
            ]
            native_pages = []
            native_connections = []
            for block, (page_name, page_type, tags) in zip(draft["blocks"], target_specs):
                block["reviewStatus"] = "approved"
                block["targetPages"] = [page_name]
                block["requiredDeviceTags"] = tags
                if page_type == "PanelLayout":
                    native_pages.append({
                        "page": page_name,
                        "type": "PanelLayout",
                        "drawingPlacementCount": 5,
                        "devices": [
                            {"name": "=LINE01+c01-DOOR", "symbol": "PAN", "placed": True},
                            {"name": "=LINE01+c01-805HMI1", "symbol": "PANP", "placed": True, "articlePartNr": "SIE.6AV2128-3KB06-0AX0"},
                        ],
                    })
                else:
                    native_pages.append({
                        "page": page_name,
                        "type": page_type,
                        "devices": [
                            {"name": tags[0], "symbol": "DC", "placed": True},
                            {"name": tags[0] + "_LOAD", "symbol": "DC", "placed": True},
                        ],
                    })
                    native_connections.append({
                        "source": {"page": page_name, "name": tags[0] + ":1"},
                        "target": {"page": page_name, "name": tags[0] + "_LOAD:1"},
                    })
            approved_report = check_source_coverage.evaluate(
                draft, {"result": {"pages": native_pages, "connections": native_connections}}
            )
            self.assertTrue(approved_report["passed"], approved_report["repairHints"])
            self.assertEqual(approved_report["coverageRatio"], 1.0)

    @unittest.skipUnless(HAS_PYMUPDF, "PyMuPDF is required for PDF extraction tests")
    def test_no_render_flag_and_chinese_category_inference(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            pdf_path = root / "single.pdf"
            out_dir = root / "out"
            pymupdf = extract_legacy_pdf.require_pymupdf()
            with pymupdf.open() as doc:
                p = doc.new_page(width=842, height=595)
                p.insert_text((36, 48), "24V DC POWER SUPPLY 20PS1 20QF1 24V0101 0V0101")
                doc.save(pdf_path)
            result = extract_legacy_pdf.extract_legacy_pdf(pdf_path, out_dir, render=False)
            self.assertEqual(result["inventory"]["summary"]["renderedPages"], 0)
            self.assertIsNone(result["pagesDir"])
            self.assertFalse((out_dir / "pages").exists())

        zh_samples = {
            "ac_infeed": "三相380V总进线与主电源断路器 10QF1 L1 L2 L3",
            "dc24v_power": "24V开关电源 NDR-240-24 与24V01双梳电源分配 20PS1",
            "drive_motor": "压装伺服驱动器 SV660 与伺服电机 50SD1 50M1 抱闸编码器",
            "network_topology": "PROFINET工业网络拓扑图 交换机 105SW1 192.0.2.5",
            "plc_io": "PLC扩展模块 数字量输入输出 I0.0 Q0.0 150PLC1",
            "valve_field": "夹紧气缸电磁阀岛 SY3000 200YV1 接近开关 200SQ1",
            "safety": "双通道急停安全继电器 PNOZ s4 安全回路 600KAS1",
            "panel_door": "主控制柜安装板布局及柜门开孔图 导轨 线槽",
        }
        for expected_cat, sample in zh_samples.items():
            with self.subTest(expected=expected_cat):
                extracted = extract_legacy_pdf.extract_page_candidates(sample)
                inferred = extract_legacy_pdf.infer_page_category(sample, [], extracted)
                self.assertEqual(inferred["category"], expected_cat)

    def test_missing_pymupdf_gives_clear_error(self):
        with mock.patch.dict(sys.modules, {"pymupdf": None, "fitz": None}):
            with self.assertRaisesRegex(RuntimeError, "pip install pymupdf"):
                extract_legacy_pdf.require_pymupdf()

    def test_single_letter_tags_and_standalone_cli_help(self):
        sample = "Q1 F1 K1 U1 Y1 H1 X1 V1 -T1 CPU1 UF1 VFD1"
        cand = extract_legacy_pdf.extract_page_candidates(sample)["candidates"]
        self.assertTrue({"Q1", "F1"}.issubset(cand["breaker"]))
        self.assertIn("K1", cand["contactor_relay"])
        self.assertTrue({"U1", "UF1", "VFD1"}.issubset(cand["motor_drive"]))
        self.assertIn("CPU1", cand["plc_io"])
        self.assertTrue({"Y1", "H1"}.issubset(cand["valve_sensor"]))
        self.assertIn("X1", cand["terminal"])
        self.assertTrue({"V1", "-T1"}.issubset(cand["power"]))

        env = {**os.environ, "PYTHONIOENCODING": "cp936", "PYTHONUTF8": "0"}
        proc = subprocess.run(
            [sys.executable, "-B", str(ROOT / "scripts" / "extract_legacy_pdf.py"), "--help"],
            env=env,
            capture_output=True,
            check=False,
            timeout=15,
        )
        self.assertEqual(proc.returncode, 0, proc.stderr.decode("utf-8", errors="replace"))
        self.assertIn("usage:", proc.stdout.decode("utf-8", errors="replace"))

    @unittest.skipUnless(HAS_PYMUPDF, "PyMuPDF is required for scanned PDF detection test")
    def test_scanned_raster_only_pdf_emits_ocr_warning(self):
        pymupdf = extract_legacy_pdf.require_pymupdf()
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            pdf_path = root / "scanned-legacy.pdf"
            out_dir = root / "out"
            # Build a 1-page PDF containing only a large raster image and zero text blocks
            pix = pymupdf.Pixmap(pymupdf.csRGB, pymupdf.IRect(0, 0, 200, 140), False)
            pix.clear_with(245)
            png_bytes = pix.tobytes("png")
            with pymupdf.open() as doc:
                p = doc.new_page(width=842, height=595)
                p.insert_image(pymupdf.Rect(10, 10, 832, 585), stream=png_bytes)
                doc.save(pdf_path)

            result = extract_legacy_pdf.extract_legacy_pdf(pdf_path, out_dir, render=False)
            inv = result["inventory"]
            self.assertEqual(inv["pages"][0]["textBlockCount"], 0)
            self.assertTrue(inv["pages"][0]["isScannedRasterOnly"])
            self.assertGreaterEqual(inv["pages"][0]["rasterCoverageRatio"], 0.8)
            self.assertIn("scannedPdfNeedsOcr", inv["pages"][0]["warnings"])
            warning_codes = {w["code"] for w in inv["warnings"]}
            self.assertIn("scannedPdfNeedsOcr", warning_codes)
            self.assertEqual(inv["summary"]["scannedRasterOnlyPages"], [1])
            self.assertTrue(
                any("scannedPdfNeedsOcr" in note for note in result["manifestDraft"]["blocks"][0]["pendingProperties"])
            )

    def test_broadened_tags_plc_addresses_and_cable_specs(self):
        sample = (
            "Devices: =LINE01+c01-10QA1  600KF1  700PF1  200BG1  50ENC1  105GW1  700HMI1  30SSR1\n"
            "PLC Addrs: X000  Y000  X017  CIO0.01  CIO 100.15  Local:1:I.Data.0  Local:2:O.Data.3\n"
            "Cables: NYM-J 5x2.5 mm2  VCTF 4x0.75  18 AWG  4x16AWG"
        )
        extracted = extract_legacy_pdf.extract_page_candidates(sample)
        cand = extracted["candidates"]
        self.assertIn("=LINE01+c01-10QA1", cand["breaker"])
        self.assertTrue({"600KF1", "30SSR1"}.issubset(cand["contactor_relay"]))
        self.assertIn("50ENC1", cand["motor_drive"])
        self.assertTrue({"200BG1", "700PF1"}.issubset(cand["valve_sensor"]))
        self.assertTrue(
            {"105GW1", "700HMI1", "X000", "Y000", "X017", "CIO0.01", "CIO 100.15",
             "Local:1:I.Data.0", "Local:2:O.Data.3"}.issubset(cand["plc_io"]),
            cand["plc_io"],
        )
        cables_upper = [c.upper() for c in extracted["cableSpecs"]]
        self.assertTrue(any("NYM-J" in c for c in cables_upper), cables_upper)
        self.assertTrue(any("VCTF" in c for c in cables_upper), cables_upper)
        self.assertTrue(any("18 AWG" in c for c in cables_upper), cables_upper)
        self.assertTrue(any("4X16AWG" in c for c in cables_upper), cables_upper)


class BrandPinoutPresetsTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.raw_text = PRESETS_PATH.read_text(encoding="utf-8")
        cls.document = json.loads(cls.raw_text)
        cls.presets = cls.document["presets"]

    def test_count_uniqueness_and_schema_integrity(self):
        self.assertEqual(self.document["schemaVersion"], 1)
        self.assertGreaterEqual(len(self.presets), 30)

        seen_ids: set[str] = set()
        seen_exact_orders: set[tuple[str, str]] = set()
        required_keys = {
            "id", "brand", "family", "exact", "orderNumber",
            "category", "dimensionsMm", "pinGroups", "evidence",
        }
        pin_group_keys = {"power", "input", "output", "safety", "communication"}

        for entry in self.presets:
            with self.subTest(id=entry.get("id")):
                self.assertTrue(required_keys.issubset(entry.keys()))
                ident = entry["id"]
                self.assertIsInstance(ident, str)
                self.assertTrue(ident.strip())
                self.assertNotIn(ident, seen_ids)
                seen_ids.add(ident)

                self.assertIsInstance(entry["brand"], str)
                self.assertTrue(entry["brand"].strip())
                self.assertIsInstance(entry["family"], str)
                self.assertTrue(entry["family"].strip())
                self.assertIsInstance(entry["category"], str)
                self.assertTrue(entry["category"].strip())
                self.assertIs(type(entry["exact"]), bool)

                if entry["exact"]:
                    self.assertIsInstance(entry["orderNumber"], str)
                    self.assertTrue(entry["orderNumber"].strip())
                    order_key = (entry["brand"].upper(), entry["orderNumber"].strip().upper())
                    self.assertNotIn(order_key, seen_exact_orders)
                    seen_exact_orders.add(order_key)
                else:
                    self.assertIsNone(entry["orderNumber"])

                dims = entry["dimensionsMm"]
                if dims is not None:
                    self.assertIsInstance(dims, dict)
                    self.assertEqual(set(dims.keys()), {"width", "height", "depth"})
                    for axis, value in dims.items():
                        if value is not None:
                            self.assertIn(type(value), (int, float), (ident, axis))
                            self.assertTrue(math.isfinite(value) and 0.1 <= value <= 2000, (ident, axis, value))

                groups = entry["pinGroups"]
                self.assertIsInstance(groups, dict)
                self.assertEqual(set(groups.keys()), pin_group_keys)
                total_pins = 0
                for g_name, pin_list in groups.items():
                    self.assertIsInstance(pin_list, list, (ident, g_name))
                    for pin_row in pin_list:
                        self.assertIsInstance(pin_row, dict)
                        self.assertIsInstance(pin_row.get("pin"), str)
                        self.assertTrue(pin_row["pin"].strip())
                        self.assertIsInstance(pin_row.get("label"), str)
                        self.assertTrue(pin_row["label"].strip())
                        total_pins += 1
                self.assertGreater(total_pins, 0, f"Preset {ident} has zero documented pins")

                evidence = entry["evidence"]
                self.assertIsInstance(evidence, dict)
                self.assertTrue(str(evidence.get("manual", "")).strip())
                self.assertTrue(str(evidence.get("section", "")).strip())
                self.assertEqual(urlsplit(str(evidence.get("url", ""))).scheme, "https")

    def test_required_industrial_brands_and_series_covered(self):
        haystack = " ".join(
            f"{p['id']} {p['brand']} {p['family']} {p.get('orderNumber') or ''} {p.get('name', '')}"
            for p in self.presets
        ).upper()
        required_tokens = (
            "ST40", "SR40", "DT16", "AM06", "1214C", "1515-2 PN", "IM 155-6 PN", "FX5U-32MT/ES", "H5U-1614MTD",
            "SV660F", "MD500", "GA700", "V1000", "MS300", "G120", "V20", "ATV320",
            "IC65", "NSX", "LC1D", "RXG", "XB2", "NXB-63", "NXC", "DZ47S", "PNOZ S4", "SNO 4063K",
            "NDR-120-24", "NDR-240-24", "NDR-480-24", "E2B", "E6C2", "SY3000", "D-M9P", "VTUG",
            "ST 2,5", "ST 4", "ST 6",
        )
        for token in required_tokens:
            with self.subTest(token=token):
                self.assertIn(token, haystack)

    def test_no_privacy_leaks_or_fabricated_placeholders(self):
        for kind, pattern in privacy_audit.SENSITIVE.items():
            self.assertIsNone(pattern.search(self.raw_text), f"Sensitive pattern {kind} matched in presets")
        for forbidden in ("TODO", "FIXME", "TBD", "DUMMY", "PLACEHOLDER"):
            self.assertNotIn(forbidden, self.raw_text.upper())


if __name__ == "__main__":
    unittest.main()
