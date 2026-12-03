from contextlib import redirect_stdout
from io import StringIO
import importlib.util
import json
from pathlib import Path
import runpy
import struct
from tempfile import TemporaryDirectory
import unittest
from urllib.parse import urlsplit

from scripts import compile_intake_to_spec, privacy_audit, query_catalog


ROOT = Path(__file__).resolve().parents[1]
PAGE_NUMBERS = {
    "overviewPages": {1, 2}, "acPowerPages": {10, 11, 12, 30}, "powerPages": {20},
    "servoPages": {50}, "motorPages": {60}, "networkPages": {100, 105},
    "plcModulePages": {150}, "fieldPages": {200}, "safetyPages": {600},
    "operatorPages": {700}, "panelPages": {800}, "doorPages": {805},
}


def read_example(name):
    return json.loads((ROOT / "templates" / name).read_text(encoding="utf-8"))


def page_number(page):
    return int(page["page"].rsplit("/", 1)[1])


class R05CatalogAndReferenceTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.parts = query_catalog.load_catalog()
        cls.spec = read_example("project-spec.r05-reference.json")
        cls.devices = {row["id"]: row for row in cls.spec["devices"]}
        cls.pages = {
            page["page"]: (section, page)
            for section in PAGE_NUMBERS
            for page in cls.spec[section]
        }

    def test_catalog_part_keys_and_evidence(self):
        self.assertTrue(len(self.parts) >= 80)
        self.assertGreaterEqual(sum(row["exact"] for row in self.parts.values()), 60)
        for key, row in self.parts.items():
            with self.subTest(key=key):
                self.assertTrue(row["name"] and row["category"] and row["macroProfile"]["category"])
                self.assertIn("dimensionsMm", row)
                self.assertIn("verified2d", row)
                source = row["source"]
                self.assertTrue(source["section"])
                if row["exact"]:
                    self.assertEqual(urlsplit(source["url"]).scheme, "https")
                dimensions = row["dimensionsMm"]
                if dimensions is not None:
                    self.assertEqual(set(dimensions), {"width", "height", "depth"})
                    for value in dimensions.values():
                        if value is not None:
                            self.assertTrue(0.1 <= value <= 2000, (key, dimensions))
                self.assertEqual(bool(row["pins"]), source["pinout"] is not None)
                self.assertTrue(all(pin.strip() and label.strip() for pin, label in row["pins"].items()))

    def run_catalog(self, *args):
        with redirect_stdout(StringIO()) as output:
            self.assertEqual(query_catalog.main(args), 0)
        return json.loads(output.getvalue())["parts"]

    def test_catalog_compact_listing_and_legacy_lookup(self):
        compact = self.run_catalog("--list", "--brand", "Mean Well", "--category", "PSU")
        self.assertEqual({r["orderNumber"] for r in compact}, {
            "NDR-75-24", "NDR-120-24", "NDR-240-24", "NDR-480-24",
        })
        self.assertTrue(all(r["exact"] and "dimensionsMm" not in r for r in compact))
        detail, = self.run_catalog("--model", "NDR-240-24", "--brand", "MW")
        self.assertEqual(detail["dimensionsMm"]["width"], 63)
        self.assertEqual(detail["macroProfile"]["category"], "psu")

    def test_reference_sections_and_routes(self):
        self.assertEqual(self.spec["schemaVersion"], 1)
        self.assertEqual(set(PAGE_NUMBERS), set(compile_intake_to_spec.PAGE_KINDS))
        self.assertEqual(len(self.devices), len(self.spec["devices"]))
        self.assertEqual(len(self.pages), 17)
        cabinets = {row["id"]: row["function"] for row in self.spec["cabinets"]}
        for section, numbers in PAGE_NUMBERS.items():
            pages = self.spec[section]
            self.assertEqual({page_number(page) for page in pages}, numbers)
            for page in pages:
                with self.subTest(page=page["page"]):
                    prefix = f'={cabinets[page["cabinet"]]}+{page["cabinet"]}/'
                    self.assertTrue(page["page"].startswith(prefix) and page["title"])
                    self.assertIn(page["layoutMode"], {"auto", "explicit"})
                    self.assert_page_endpoints(page)
        self.assertTrue(self.spec["overviewPages"][0]["dxfPath"].endswith(".dxf"))
        self.assertEqual(len(self.spec["acPowerPages"][2]["feeders"]), 2)

    def assert_page_endpoints(self, page):
        placements = page.get("placements", [])
        points = page.get("points", [])
        by_id = {row["id"]: row for row in placements + points if "id" in row}
        self.assertEqual(len(by_id), sum("id" in row for row in placements + points))
        for row in placements:
            if "deviceId" in row:
                self.assertIn(row["deviceId"], self.devices)
            if "pins" in row:
                self.assertTrue(row["pinEvidence"])
            for port in row.get("macroPorts", ()):
                self.assertTrue(row.get("schematicMacroPath") or row.get("macroFromArticle"))
                self.assertTrue(port["pin"])
                self.assertTrue(port["symbol"])
                self.assertNotIn(port["id"], by_id)
                by_id[port["id"]] = port
        if "moduleId" in page:
            self.assertIn(page["moduleId"], self.devices)
        routes = list(page.get("wireRoutes", [])) + page.get("stoChannels", [])
        routes.extend(strand for cable in page.get("harnesses", []) for strand in cable["strands"])
        routes.extend(cable[leg] for cable in page.get("valveCables", []) for leg in ("upper", "lower"))
        for route in routes:
            for side in ("from", "to"):
                endpoint = route[side]
                row = by_id[endpoint["id"]]
                if "pin" in endpoint:
                    names = row.get("pins", [row["pin"].rsplit(":", 1)[-1]] if "pin" in row else [])
                    self.assertIn(endpoint["pin"], names)
        for link in page.get("links", []):
            self.assertTrue(link["portEvidence"])
            for side in ("source", "target"):
                self.assertIn(link[side + "DeviceId"], self.devices)
                self.assertTrue(link[side + "Port"])

    def test_required_reference_density_and_panel_alignment(self):
        dc, = self.spec["powerPages"]
        self.assertEqual(sum(row["role"] == "supply" for row in dc["placements"]), 1)
        self.assertGreaterEqual(sum(not branch["spare"] for branch in dc["branches"]), 6)
        self.assertTrue(any(branch["spare"] for branch in dc["branches"]))
        dc_rows = {row["id"]: row for row in dc["placements"]}
        self.assertLess(max(dc_rows[b["return"]]["x"] for b in dc["branches"]),
                        min(dc_rows[b["positive"]]["x"] for b in dc["branches"]))
        servo, = self.spec["servoPages"]
        self.assertEqual(len(servo["harnesses"]), 2)
        self.assertEqual(len(servo["stoChannels"]), 2)
        for cable in servo["harnesses"]:
            strand_x = [strand["x"] for strand in cable["strands"]]
            self.assertLess(min(strand_x), cable["trunkX"])
            self.assertLess(cable["trunkX"], max(strand_x))
            self.assertNotIn(cable["trunkX"], strand_x)
        overview, topology = self.spec["networkPages"]
        self.assertGreaterEqual(len(overview["ipTable"]), 4)
        self.assertEqual({link["sourcePort"] for link in topology["links"]}, {f"P{i}" for i in range(1, 9)})
        self.assertEqual(len(topology["links"]), 8)
        self.assertCountEqual([link["sourceVariant"] for link in topology["links"]], [1] * 4 + [3] * 4)
        self.assertEqual(len({link["targetDeviceId"] for link in topology["links"]}), 8)
        for link in topology["links"]:
            self.assertTrue(link["targetIp"].startswith("192.0.2."))
            self.assertTrue(link["targetCard"]["detailPage"].startswith("/"))
            self.assertEqual((link["wireCount"], link["lengthMeters"]), (8, 3))
        self.assertGreaterEqual(len(self.spec["plcModulePages"][0]["points"]), 8)
        self.assertEqual(len(self.spec["fieldPages"][0]["valveCables"]), 4)
        self.assertEqual({cutout["deviceId"] for cutout in self.spec["doorPages"][0]["cutouts"]},
                         {"hmi", "stop", "reset", "safety-reset"})

        panel, = self.spec["panelPages"]
        self.assertGreaterEqual(len(panel["placements"]), 18)
        self.assertEqual(len(panel["legendColumns"]), 4)
        board_ids = {row["deviceId"] for row in panel["placements"]}
        self.assertEqual(board_ids, {ident for ident, row in self.devices.items() if row["mounting"] == "panel"})
        self.assertEqual(len(board_ids), len(panel["placements"]))
        rail_ids = [ident for rail in panel["rails"] for ident in rail["deviceIds"]]
        self.assertCountEqual(rail_ids, board_ids)
        self.assertGreaterEqual(len(panel["wireDucts"]), 3)
        self.assertTrue(all(duct["label"] == "40×60" for duct in panel["wireDucts"]))
        self.assertFalse(self.spec["project"]["allowLegacyReferenceInterfaces"])
        self.assertEqual(panel["embeddedForm"], "STANDARD_PANEL_4COL")
        self.assertTrue(any(rail.get("reserves") for rail in panel["rails"]))

        schematic_ids = {
            placement["deviceId"]
            for section, page in self.pages.values()
            if section not in {"panelPages", "doorPages", "overviewPages"}
            for placement in page.get("placements", []) if "deviceId" in placement
        }
        schematic_ids.update(page["moduleId"] for _, page in self.pages.values() if "moduleId" in page)
        schematic_ids.update(
            link[side + "DeviceId"]
            for _, page in self.pages.values() for link in page.get("links", [])
            for side in ("source", "target")
        )
        self.assertLessEqual(board_ids, schematic_ids)
        for placement in panel["placements"]:
            device = self.devices[placement["deviceId"]]
            part = query_catalog.find_part(self.parts, device["orderNumber"], device["brand"])
            self.assertIsNotNone(part, device["id"])
            dimensions = part["dimensionsMm"]
            self.assertAlmostEqual(placement["heightMm"], dimensions["height"])
            self.assertAlmostEqual(placement["widthMm"], dimensions["width"] * placement.get("positions", 1))
            self.assertTrue(placement["macroFromArticle"])

    def test_drive_and_safety_interfaces(self):
        drive, = self.spec["servoPages"]
        safety, = self.spec["safetyPages"]
        iec = {(p.get("deviceId"), p["symbol"], tuple(p.get("pins", ())))
               for p in drive["placements"] if p.get("library") == "IEC_symbol"}
        self.assertTrue({("brake", "S", ("11", "14")), ("brake", "K", ("A1", "A2")),
                         ("servo-breaker", "FA2", ("1", "2", "3", "4")),
                         ("brake-breaker", "FA2", ("1", "2", "3", "4"))}.issubset(iec))
        self.assertCountEqual([len(bundle["strands"]) for bundle in drive["harnesses"]], [6, 4])
        relay_pins = {pin for row in safety["placements"] if row.get("deviceId") == "safety"
                      for pin in row.get("pins", [])}
        self.assertTrue({"A1", "A2", "S11", "S12", "S21", "S22", "S34", "S52",
                         "13", "14", "23", "24", "33", "34"}.issubset(relay_pins))
        for name in ("STO01", "STO02"):
            for page in (drive, safety):
                point, = [p for p in page["placements"] if p.get("tag") == name]
                self.assertEqual(point["symbol"], "BPIN")
        contacts = {row.get("deviceId"): row for row in safety["placements"]
                    if row.get("deviceId") in {"stop", "stop-nc", "safety-reset"}}
        self.assertEqual({row["library"] for row in contacts.values()}, {"IEC_symbol"})
        self.assertEqual({contacts[id]["symbol"] for id in ("stop", "stop-nc")}, {"SONOT2", "O"})
        self.assertEqual(contacts["safety-reset"]["symbol"], "SSD")

    def test_named_preview_set_and_panel_containment(self):
        directory = ROOT / "examples/r05-reference"
        tooling = runpy.run_path(str(directory / "export_reference_previews.py"))
        expected = {f"page-{number:03}.png" for number in tooling["PREVIEWS"]}
        self.assertEqual(expected, {file.name for file in directory.glob("page-*.png")})
        for file in sorted(directory.glob("page-*.png")):
            privacy_audit.validate_reference_preview(file)
            width, height = struct.unpack(">II", file.read_bytes()[16:24])
            self.assertGreaterEqual(width, 1670)
            self.assertGreaterEqual(height, 1180)
        spec = {"devices": [{"id": "earth", "tag": "11XE1"}],
                "panelPages": [{"page": "=LINE01+c01/800", "placements": [
                    {"deviceId": "earth", "widthMm": 200, "heightMm": 12}]}]}
        article = {"device": {"name": "=LINE01+c01-11XE1"}, "legend": "9",
                   "bounds": [{"x": 600, "y": 750}, {"x": 800, "y": 762}]}
        native = {"pages": [{"page": "=LINE01+c01/800",
                            "panels": [{"bounds": [{"x": 0, "y": 0}, {"x": 800, "y": 900}]}],
                            "articlePlacements": [article]}]}
        self.assertEqual(tooling["panel_check"](native, spec), 1)
        for corner in article["bounds"]:
            corner["x"] += 1
        with self.assertRaisesRegex(ValueError, "outside the plate"):
            tooling["panel_check"](native, spec)

    @unittest.skipUnless(importlib.util.find_spec("pymupdf") and importlib.util.find_spec("PIL"),
                         "Reference previews require PyMuPDF and Pillow")
    def test_preview_export_rejects_unexpected_pdf_author(self):
        import pymupdf

        tooling = runpy.run_path(str(ROOT / "examples/r05-reference/export_reference_previews.py"))
        with TemporaryDirectory() as tmp:
            path = Path(tmp) / "drawing.pdf"
            with pymupdf.open() as doc:
                doc.new_page()
                doc.set_metadata({"author": "fixture editor"})
                doc.save(path)
            output = Path(tmp) / "previews"
            with self.assertRaisesRegex(ValueError, "PDF author"):
                tooling["render"](path, output, 180, expected_author="R05 DEMO")
            self.assertFalse(list(output.glob("*.png")))

    def test_source_manifest_schema_coverage_and_privacy(self):
        manifest = read_example("source-manifest.example.json")
        self.assertEqual(manifest["schemaVersion"], 1)
        source = manifest["sourceDocument"]
        self.assertTrue(all(source[field] for field in ("id", "fileName", "revision", "description")))
        pages = manifest["sourcePages"]
        self.assertEqual(pages, [f"S{index:02d}" for index in range(1, source["pageCount"] + 1)])
        self.assertEqual(set(manifest["sourcePageTitles"]), set(pages))

        mapped = []
        visited_pages = set()
        groups = set()
        for block in manifest["blocks"]:
            self.assertIn(block["sourcePage"], pages)
            visited_pages.add(block["sourcePage"])
            self.assertNotIn(block["id"], groups)
            groups.add(block["id"])
            self.assertTrue(block["title"])
            self.assertTrue(block["targetPages"])
            pending = block.get("pendingProperties", [])
            self.assertTrue(all(isinstance(item, str) and item.strip() for item in pending))
            for target in block["targetPages"]:
                self.assertIn(target, self.pages)
                mapped.append(target)
        self.assertCountEqual(mapped, self.pages.keys())
        self.assertEqual(len(visited_pages), len(pages))
        report = privacy_audit.audit(ROOT)
        self.assertTrue(report["passed"], report["findings"])


if __name__ == "__main__":
    unittest.main()
