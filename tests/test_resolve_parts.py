"""Offline resolution through disposable parts libraries, portal metadata and real PXF files."""

from contextlib import closing, redirect_stderr, redirect_stdout
from hashlib import sha256
from importlib.util import find_spec
from io import StringIO
import json
import os
from pathlib import Path
import sqlite3
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import Mock, patch
from xml.etree import ElementTree as ET


from scripts import normalize_2d_macro, partscheck_match, resolve_parts


ROOT = Path(__file__).resolve().parents[1]
COLUMNS = ("PartNr", "OrderNr", "TypeNr", "Description", "Manufacturer", "Width", "Height", "Depth",
           "ARTICLE_GROUPSYMBOLMACRO", "ARTICLE_MACRO", "Variant")
DIMENSIONS = {"width": 31, "height": 79, "depth": 55}
MODEL = "QA-4082"
LOCAL_PART = "SIE.QA-4082"


class ResolvePartsTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.db = self.root / "sample.alk"
        with closing(sqlite3.connect(self.db)) as db:
            db.execute("CREATE TABLE tblPart (" + ", ".join(COLUMNS) + ")")
            db.commit()
        self.macros = self.root / "master-macros"
        self.macros.mkdir()
        self.generated = self.root / "generated"
        self.report = self.root / "result.json"
        self.config = self.root / "config.json"
        self.config.write_text(json.dumps({"masterDataDirs": {"macros": str(self.macros)}}), encoding="utf-8")
        env = patch.dict(os.environ, {"EPLAN_SKILL_CONFIG": str(self.config)})
        env.start()
        self.addCleanup(env.stop)
        bridge = patch.object(resolve_parts, "fetch_official_asset",
                              return_value=(None, {}, "Fixture: licensed package unavailable"))
        self.fetch_asset = bridge.start()
        self.addCleanup(bridge.stop)

    def part(self, macro="", secondary="", **changes):
        fields = dict(PartNr=LOCAL_PART, OrderNr=MODEL, TypeNr="TQ-1834", Description="测试高速脉冲控制器",
                      Manufacturer="SIE", Width=31, Height=79, Depth=55, Variant="1",
                      ARTICLE_GROUPSYMBOLMACRO=str(macro), ARTICLE_MACRO=str(secondary))
        fields.update(changes)
        with closing(sqlite3.connect(self.db)) as db:
            db.execute("INSERT INTO tblPart VALUES (" + ",".join("?" for _ in COLUMNS) + ")",
                       [fields[column] for column in COLUMNS])
            db.commit()

    def macro(self, name, *, representation=6, encoding="utf-8", missing_picture=False):
        path = self.macros / name
        tree = ET.Element("EplanPxfRoot", Type="WindowMacro")
        directory = ET.SubElement(tree, "EplPxfDir")
        ET.SubElement(directory, "EplPxfDirEntry", MacroFuncType=str(representation), VariantId="0")
        view = ET.SubElement(tree, "MacroVariant", MacroFuncType=str(representation), VariantId="0",
                             ReferencePoint="0/0/0", SelectionArea="0/79/31/0")
        graphics = ET.SubElement(view, "O4")
        ET.SubElement(graphics, "O89", A1651="0/0", A1652="31/79", **normalize_2d_macro.PEN)
        ET.SubElement(graphics, "O31", A531="2/4", A532="29/4", **normalize_2d_macro.PEN)
        if missing_picture:
            ET.SubElement(graphics, "O91", A1651="1/1", A1652="30/78",
                          A1671="absent-product-photo.JPG", **normalize_2d_macro.PEN)
        ET.ElementTree(tree).write(path, encoding=encoding, xml_declaration=True)
        return path

    def args(self, *query, workbook=None, online=False, allow_procedural=False, legacy_fallback_flag=False):
        selection = ["--workbook", str(workbook)] if workbook else ["--query", *query]
        extra = []
        if not online:
            extra.append("--no-online")
        if allow_procedural:
            extra.append("--fallback-procedural" if legacy_fallback_flag else "--user-approved-procedural")
        return [*selection, "--parts-db", str(self.db), "--macro-out-dir", str(self.generated),
                "--region", "cn", "--output", str(self.report), *extra]

    def resolve(self, *query, workbook=None, portal=None, allow_procedural=False, expected_code=0):
        self.report.unlink(missing_ok=True)
        stdout, stderr = StringIO(), StringIO()
        online = portal is not None
        with patch.object(resolve_parts, "lookup_portal", return_value=portal) as lookup:
            with redirect_stdout(stdout), redirect_stderr(stderr):
                code = resolve_parts.main(self.args(*query, workbook=workbook, online=online,
                                                    allow_procedural=allow_procedural))
            self.assertEqual(code, expected_code, stdout.getvalue() + stderr.getvalue())
            if not online:
                lookup.assert_not_called()
                self.fetch_asset.assert_not_called()
        data = json.loads(self.report.read_text(encoding="utf-8-sig"))
        self.assertEqual(data["schemaVersion"], 1)
        self.assertIs(data["online"], online)
        for item in data["items"]:
            self.assertLessEqual({"query", "source", "partNumber", "orderNumber", "brand", "dimensionsMm",
                                 "macroPath", "macroHealth", "referenceDimensions", "requiresUserDecision", "notes"},
                                 item.keys())
        counts = data["summary"]
        self.assertEqual(counts["total"], len(data["items"]))
        for counter, source in (("localDb", "local_db"), ("dataportal", "dataportal"),
                                ("procedural2d", "procedural_2d"), ("needsUserDecision", "needs_user_decision")):
            self.assertEqual(counts[counter], sum(item["source"] == source for item in data["items"]))
        self.assertIs(data["requiresUserDecision"], counts["needsUserDecision"] > 0)
        self.assertEqual(len(data["missingPartsForUserDecision"]), counts["needsUserDecision"])
        return data

    def assert_vector_macro(self, item):
        self.assertEqual(item["source"], "procedural_2d")
        path = Path(item["macroPath"])
        self.assertEqual(path.resolve().parent, self.generated.resolve())
        tree = ET.parse(path)
        self.assertFalse(any(normalize_2d_macro.image_reference(node) for node in tree.iter()))
        view, = normalize_2d_macro.variants(tree)
        left, top, right, bottom = map(float, view.attrib["SelectionArea"].split("/"))
        self.assertAlmostEqual(right - left, item["dimensionsMm"]["width"], places=4)
        self.assertAlmostEqual(top - bottom, item["dimensionsMm"]["height"], places=4)
        output = StringIO()
        with redirect_stdout(output):
            self.assertEqual(normalize_2d_macro.main(["--check", str(path)]), 0, output.getvalue())
        health = json.loads(output.getvalue())
        self.assertTrue(health["passed"])
        self.assertGreater(health["graphics"], 1)
        return tree

    def test_local_aliases_description_and_precedence_never_modify_inputs(self):
        good = self.macro("panel.ema", encoding="utf-16")
        self.part(r"$(MD_MACROS)\panel.ema")
        before = (self.db.read_bytes(), good.read_bytes())
        queries = (LOCAL_PART.lower(), "qa 4082", "TQ1834", "高速脉冲控制器")
        with patch.object(resolve_parts, "lookup_portal", side_effect=AssertionError("healthy local macro wins")):
            with redirect_stdout(StringIO()):
                code = resolve_parts.main(self.args(*queries, online=True))
        self.assertEqual(code, 0)
        data = json.loads(self.report.read_text(encoding="utf-8-sig"))
        self.assertEqual([item["query"] for item in data["items"]], list(queries))
        self.assertEqual(data["summary"]["localDb"], len(queries))
        for item in data["items"]:
            self.assertEqual(item["partNumber"], LOCAL_PART)
            self.assertEqual(item["orderNumber"], MODEL)
            self.assertEqual(item["source"], "local_db")
            self.assertEqual((item["macroHealth"], item["resolvedMacroHealth"]), ("ok", "ok"))
            self.assertEqual(item["representations"], [6])
            self.assertEqual(item["dimensionsMm"], DIMENSIONS)
            self.assertEqual(Path(item["macroPath"]).resolve(), good.resolve())
        self.assertEqual((self.db.read_bytes(), good.read_bytes()), before)
        self.fetch_asset.assert_not_called()

    def test_local_alternative_binding_accepts_rt1_after_missing_picture(self):
        stale = self.macro("broken.ema", missing_picture=True)
        healthy = self.macro("schematic.ema", representation=1)
        self.part(stale, healthy)
        macro_before = stale.read_bytes()
        data = self.resolve(MODEL)
        item, = data["items"]
        self.assertEqual(item["source"], "local_db")
        self.assertEqual(Path(item["macroPath"]).resolve(), healthy.resolve())
        self.assertEqual(item["representations"], [1])
        self.assertEqual(stale.read_bytes(), macro_before)

    def test_missing_picture_in_another_representation_taints_the_file(self):
        path = self.macro("mixed.ema")
        tree = ET.parse(path)
        view = ET.SubElement(tree.getroot(), "MacroVariant", MacroFuncType="1", VariantId="0")
        ET.SubElement(ET.SubElement(view, "O4"), "O91", A1671="absent.png")
        tree.write(path, encoding="utf-8", xml_declaration=True)
        self.part(path)
        info = self.resolve(MODEL, allow_procedural=True)
        self.assertEqual(info["summary"]["brokenLocalMacros"], 1)
        item, = info["items"]
        self.assertEqual((item["macroHealth"], item["resolvedMacroHealth"]), ("broken_image", "ok"))
        self.assert_vector_macro(item)

    def test_per_representation_macro_health_ignores_broken_aux_rt4_but_refuses_broken_rt6(self):
        # (a) Healthy vector RT=1 + RT=6 with broken-image RT=4 overview (like official Siemens XB008)
        #     must resolve cleanly as "ok" and record brokenAuxVariants == ["4"].
        siemens_like = self.macro("xb008-like.ema", representation=6)
        tree = ET.parse(siemens_like)
        root = tree.getroot()
        rt1 = ET.SubElement(root, "MacroVariant", MacroFuncType="1", VariantId="0")
        rt1_page = ET.SubElement(rt1, "O4")
        ET.SubElement(rt1_page, "O89", A1651="0/0", A1652="45/100", **normalize_2d_macro.PEN)
        rt4 = ET.SubElement(root, "MacroVariant", MacroFuncType="4", VariantId="0")
        rt4_page = ET.SubElement(rt4, "O4")
        ET.SubElement(rt4_page, "O91", A1671="$(IMG)\\sie-logo-petrol-rgb.png")
        ET.SubElement(rt4_page, "O75", A1671="absent-overview-bitmap.bmp")
        tree.write(siemens_like, encoding="utf-8", xml_declaration=True)
        self.part(siemens_like, PartNr="SIE.6GK5008-0BA10-1AB2", OrderNr="6GK5008-0BA10-1AB2", TypeNr="SCALANCE XB008")

        ok_data = self.resolve("6GK5008-0BA10-1AB2", expected_code=0)
        self.assertEqual(ok_data["summary"]["localDb"], 1)
        self.assertEqual(ok_data["summary"]["brokenLocalMacros"], 0)
        ok_item, = ok_data["items"]
        self.assertEqual(ok_item["source"], "local_db")
        self.assertEqual((ok_item["macroHealth"], ok_item["resolvedMacroHealth"]), ("ok", "ok"))
        self.assertEqual(ok_item["representations"], [1, 6])
        self.assertTrue(ok_item["hasRt1"] and ok_item["hasRt6"])
        self.assertEqual(ok_item["brokenAuxVariants"], ["4"])
        self.assertEqual(Path(ok_item["macroPath"]).resolve(), siemens_like.resolve())
        self.assertEqual(Path(ok_item["schematicMacroPath"]).resolve(), siemens_like.resolve())

        # (b) Broken-image RT=6 (both O91 and O75) MUST STILL be rejected as broken_image
        for tag_name, order in (("O91", "BROKEN-RT6-O91"), ("O75", "BROKEN-RT6-O75")):
            with self.subTest(tag=tag_name):
                bad_rt6 = self.macro(f"{order.lower()}.ema", representation=6)
                bad_tree = ET.parse(bad_rt6)
                rt6_page = bad_tree.getroot().find(".//MacroVariant[@MacroFuncType='6']/O4")
                ET.SubElement(rt6_page, tag_name, A1671="missing-panel-photo.png")
                bad_tree.write(bad_rt6, encoding="utf-8", xml_declaration=True)
                self.part(bad_rt6, PartNr=f"SIE.{order}", OrderNr=order, TypeNr=order)
                refused = self.resolve(order, expected_code=3)
                self.assertEqual(refused["summary"]["brokenLocalMacros"], 1)
                self.assertEqual(refused["summary"]["needsUserDecision"], 1)
                bad_item, = refused["items"]
                self.assertEqual(bad_item["source"], "needs_user_decision")
                self.assertEqual(bad_item["macroHealth"], "broken_image")
                self.assertEqual(bad_item["localMacroHealth"], "broken_image")
                self.assertIsNone(bad_item["macroPath"])

        # (c) File with ONLY broken RT=4 (no healthy RT=1/RT=6) MUST STILL report broken_image
        aux_only = self.macros / "rt4-only-broken.ema"
        aux_only.write_text(
            '<EplanPxfRoot Type="WindowMacro"><MacroVariant MacroFuncType="4" VariantId="0">'
            '<O4><O75 A1671="missing-overview.bmp"/></O4></MacroVariant></EplanPxfRoot>',
            encoding="utf-8",
        )
        self.assertEqual(
            resolve_parts.macro_health_detail(aux_only, {"MD_IMG": [], "MD_MACROS": [self.macros]}),
            ("broken_image", [], ["4"]),
        )

    def test_missing_bound_file_keeps_local_diagnosis_and_delivers_usable_macro(self):
        self.part(self.macros / "absent.ema")
        item, = self.resolve(MODEL, allow_procedural=True)["items"]
        self.assertEqual(item["partNumber"], LOCAL_PART)
        self.assertEqual((item["macroHealth"], item["resolvedMacroHealth"]), ("missing", "ok"))
        self.assert_vector_macro(item)

    def test_directory_representation_declaration_without_variant_is_unusable(self):
        path = self.macros / "directory-only.ema"
        path.write_text('<EplanPxfRoot Type="WindowMacro"><EplPxfDir>'
                        '<EplPxfDirEntry MacroFuncType="6"/></EplPxfDir></EplanPxfRoot>', encoding="utf-8")
        self.part(path)
        data = self.resolve(MODEL, allow_procedural=True)
        self.assertEqual(data["summary"]["brokenLocalMacros"], 1)
        self.assert_vector_macro(data["items"][0])

    def test_sqlite_companion_selected_with_alk_entry(self):
        good = self.macro("part.ema")
        self.part(good)
        self.db.rename(self.db.with_suffix(".adb"))
        self.db.write_bytes(b"non-SQLite test catalog entry")
        before = self.db.with_suffix(".adb").read_bytes()
        item, = self.resolve(MODEL)["items"]
        self.assertEqual((item["source"], item["partNumber"]), ("local_db", LOCAL_PART))
        self.assertEqual(self.db.with_suffix(".adb").read_bytes(), before)

    def test_official_xml_export_joins_base_part_and_variant(self):
        macro = self.macro("xml-panel.ema")
        self.db = self.root / "parts.xml"
        root = ET.Element("partsmanagement")
        part = ET.SubElement(root, "part", P_ARTICLE_PARTNR=LOCAL_PART, P_ARTICLE_ORDERNR=MODEL,
                             P_ARTICLE_MANUFACTURER="SIE", P_ARTICLE_WIDTH="31", P_ARTICLE_HEIGHT="79")
        ET.SubElement(part, "variant", P_ARTICLE_VARIANT="1", P_ARTICLE_DEPTH="55",
                      P_ARTICLE_GROUPSYMBOLMACRO=str(macro))
        ET.ElementTree(root).write(self.db, encoding="utf-16", xml_declaration=True)
        before = self.db.read_bytes()
        item, = self.resolve(MODEL)["items"]
        self.assertEqual((item["source"], item["partNumber"]), ("local_db", LOCAL_PART))
        self.assertEqual(item["dimensionsMm"], DIMENSIONS)
        self.assertEqual(self.db.read_bytes(), before)

    def test_database_autodiscovery_uses_configured_company(self):
        self.part(self.macro("local.ema"))
        folders = self.root / "parts"
        internal = folders / "fixture-company"
        internal.mkdir(parents=True)
        self.db.rename(internal / self.db.name)
        other = folders / "unrelated"
        other.mkdir()
        (other / "old.alk").write_bytes(b"other company library")
        self.config.write_text(json.dumps({"companySubdir": internal.name,
                                           "masterDataDirs": {"parts": str(folders), "macros": str(self.macros)}}),
                               encoding="utf-8")
        args = ["--no-online", "--query", MODEL, "--output", str(self.report), "--macro-out-dir", str(self.generated)]
        with patch.dict(os.environ, {"EPLAN_PARTS_DB": ""}), redirect_stdout(StringIO()):
            self.assertEqual(resolve_parts.main(args), 0)
        item, = json.loads(self.report.read_text(encoding="utf-8-sig"))["items"]
        self.assertEqual((item["source"], item["partNumber"]), ("local_db", LOCAL_PART))

    def test_bad_local_macro_is_replaced_without_losing_local_identity(self):
        stale = self.macro("stale.ema", missing_picture=True)
        downloaded = self.macro("official.ema", encoding="utf-16")
        self.part(stale, PartNr="SHOP.CUSTOM-4082")
        portal = {"partNumber": LOCAL_PART, "orderNumber": MODEL, "brand": "SIE", "portalId": 402,
                  "has2d": True, "dimensionsMm": DIMENSIONS, "macroPath": str(downloaded)}
        data = self.resolve(MODEL, portal=portal)
        item, = data["items"]
        self.assertEqual(item["source"], "dataportal")
        self.assertEqual(item["partNumber"], "SHOP.CUSTOM-4082")
        self.assertEqual(item["identitySource"], "local_db")
        self.assertEqual(Path(item["macroPath"]).resolve(), downloaded.resolve())
        self.assertEqual(data["summary"]["brokenLocalMacros"], 1)

    def test_portal_availability_without_a_usable_file_uses_vector_fallback(self):
        stale = self.macro("stale.ema", missing_picture=True)
        self.part(stale, PartNr="SHOP.CUSTOM-4082")
        base = {"partNumber": LOCAL_PART, "orderNumber": MODEL, "brand": "SIE", "portalId": 402,
                "has2d": True, "dimensionsMm": DIMENSIONS}
        for macro in (None, self.root / "not-downloaded.ema", stale):
            with self.subTest(macro=macro):
                portal = {**base, **({"macroPath": str(macro)} if macro else {})}
                data = self.resolve(MODEL, portal=portal, allow_procedural=True)
                item, = data["items"]
                self.assertEqual((item["identitySource"], item["partNumber"]), ("local_db", "SHOP.CUSTOM-4082"))
                self.assertEqual(item["dimensionsMm"], DIMENSIONS)
                self.assertEqual(data["summary"]["brokenLocalMacros"], 1)
                self.assert_vector_macro(item)

    def test_licensed_package_fills_official_macro_and_dimensions_after_local_failure(self):
        self.part(self.macro("old.ema", missing_picture=True), PartNr="SHOP.CUSTOM-4082", Height=None, Depth=None)
        package_macro = self.macro("licensed-panel.ema")
        portal = {"status": "matched", "partNumber": LOCAL_PART, "orderNumber": MODEL, "brand": "SIE",
                  "portalId": 402, "has2d": True, "dimensionsMm": {}}
        self.fetch_asset.return_value = (package_macro, DIMENSIONS, "Fixture: downloaded exact package")
        data = self.resolve(MODEL, portal=portal)
        self.fetch_asset.assert_called_once()
        requested, region, _ = self.fetch_asset.call_args.args
        self.assertEqual((requested["portalId"], region), (402, "cn"))
        item, = data["items"]
        self.assertEqual((item["source"], item["partNumber"], item["portalId"]), ("dataportal", "SHOP.CUSTOM-4082", 402))
        self.assertEqual(item["representations"], [6])
        self.assertEqual(Path(item["macroPath"]).resolve(), package_macro.resolve())
        self.assertFalse(item["referenceDimensions"])
        self.assertEqual(item["dimensionsMm"], DIMENSIONS)
        self.assertEqual(data["summary"]["brokenLocalMacros"], 1)

    def test_bad_macro_in_licensed_package_remains_a_procedural_fallback(self):
        broken = self.macro("licensed-broken.ema", missing_picture=True)
        self.fetch_asset.return_value = (broken, DIMENSIONS, "Fixture: extracted macro")
        item, = self.resolve(MODEL, portal={"status": "matched", "partNumber": LOCAL_PART, "orderNumber": MODEL,
                                             "brand": "SIE", "portalId": 402, "has2d": True},
                             allow_procedural=True)["items"]
        self.fetch_asset.assert_called_once()
        self.assertEqual((item["identitySource"], item["partNumber"]), ("dataportal", LOCAL_PART))
        self.assert_vector_macro(item)

    def test_unknowns_generate_distinct_valid_macros_without_online_access(self):
        models = ["QA-MISSING-01", "QA-MISSING-02"]
        data = self.resolve(*models, allow_procedural=True)
        self.assertEqual([i["query"] for i in data["items"]], models)
        self.assertEqual(len({i["macroPath"] for i in data["items"]}), 2)
        for item in data["items"]:
            with self.subTest(model=item["query"]):
                self.assertTrue(item["referenceDimensions"])
                tree = self.assert_vector_macro(item)
                self.assertIn(item["query"], ET.tostring(tree.getroot(), encoding="unicode"))

    def test_same_order_across_brands_needs_context_and_prefixed_query_disambiguates(self):
        good = self.macro("a.ema")
        self.part(good)
        self.part(good, PartNr="ABB.QA-4082", Manufacturer="ABB")
        data = self.resolve(MODEL, LOCAL_PART, allow_procedural=True)
        ambiguous, qualified = data["items"]
        self.assertNotEqual(ambiguous["source"], "local_db")
        self.assertNotIn(ambiguous["partNumber"], (LOCAL_PART, "ABB.QA-4082"))
        self.assertEqual((qualified["source"], qualified["partNumber"]), ("local_db", LOCAL_PART))

    def test_repeated_identity_uses_healthy_copy_only_if_dimensions_agree(self):
        healthy = self.macro("complete.ema")
        self.part(self.macro("obsolete.ema", missing_picture=True), Depth=None)
        self.part(healthy, Width=None)
        item, = self.resolve(LOCAL_PART)["items"]
        self.assertEqual(item["source"], "local_db")
        self.assertEqual(Path(item["macroPath"]).resolve(), healthy.resolve())
        self.assertEqual(item["dimensionsMm"], DIMENSIONS)
        self.assertEqual(item["localCandidates"], [])

        self.part(healthy, Width=DIMENSIONS["width"] + 5)
        conflicting, = self.resolve(LOCAL_PART, allow_procedural=True)["items"]
        self.assertEqual(len(conflicting["localCandidates"]), 3)
        self.assertNotEqual(conflicting["identitySource"], "local_db")
        self.assert_vector_macro(conflicting)

    def test_ambiguous_local_variants_do_not_select_one_by_row_order(self):
        self.part(self.macro("variant-1.ema"))
        self.part(self.macro("variant-2.ema"), Variant="2")
        item, = self.resolve(LOCAL_PART, allow_procedural=True)["items"]
        self.assertNotEqual(item["source"], "local_db")
        self.assert_vector_macro(item)

    @unittest.skipUnless(find_spec("openpyxl"), "Workbook fixture needs openpyxl")
    def test_workbook_reads_formal_rows_preserving_workbook(self):
        import openpyxl

        self.part(self.macro("part.ema"))
        book = openpyxl.Workbook()
        sheet = book.active
        sheet.title = "器件"
        for _ in range(5):
            sheet.append([None])
        sheet.append(["记录状态*", "器件ID*", "型号/母版部件键", "品牌", "型号状态*"])
        sheet.append(["正式", "Q1", MODEL, "Siemens", "已确定"])
        sheet.append(["示例", "EX_Q2", "IGNORE-ME", "Siemens", "已确定"])
        path = self.root / "intake.xlsx"
        book.save(path)
        book.close()
        before = path.read_bytes()
        item, = self.resolve(workbook=path)["items"]
        self.assertEqual((item["query"], item["partNumber"], item["source"]), (MODEL, LOCAL_PART, "local_db"))
        self.assertEqual(path.read_bytes(), before)

    def test_exact_public_metadata_uses_existing_catalog_client(self):
        client = Mock(spec=partscheck_match.Catalog)
        client.match_single.return_value = partscheck_match.normalize_matches(MODEL, [
            {"partid": 402, "partnr": LOCAL_PART, "ordernr": MODEL, "data_supplier": "SIE"},
            {"partid": 403, "partnr": "ABB.QA-4082", "ordernr": MODEL, "data_supplier": "ABB"},
        ], "GET", 200)
        client.inspect_2d.return_value = {"status": "available", "has2d": True, "dataTypes": ["2d_graphical_data"]}
        result = resolve_parts.lookup_portal(MODEL, "Siemens", client, partscheck_match.BRAND_CODES)
        self.assertEqual((result["partNumber"], result["portalId"], result["has2d"]), (LOCAL_PART, 402, True))
        self.assertFalse(result.get("macroPath"))
        client.inspect_2d.assert_called_once_with(402)

    def test_portal_details_are_read_from_the_matching_public_record(self):
        client = resolve_parts.PortalCatalog("cn", 1, opener=Mock())
        match = {"data": [{"partid": "402", "partnr": LOCAL_PART, "ordernr": MODEL, "data_supplier": "SIE"}]}
        detail = {"data": {"id": "402", "attributes": {
            "22013": "31", "22012": "79", "P_ARTICLE_DEPTH": 55, "data_types": ["2d_graphical_data"],
            "group_symbol_macro_path": "qa/schematic.ema", "graphic_macro_path": "https://example.invalid/panel.ema",
        }}}
        for record_id in ("402", "999"):
            with self.subTest(record_id=record_id):
                detail["data"]["id"] = record_id
                with patch.object(partscheck_match.Catalog, "fetch", side_effect=[(200, match), (200, detail)]):
                    result = resolve_parts.lookup_portal(MODEL, "SIE", client, partscheck_match.BRAND_CODES)
                if record_id == "402":
                    self.assertTrue(result["has2d"])
                    self.assertEqual(result["dimensionsMm"], DIMENSIONS)
                    self.assertEqual(result["macroRefs"], ["$(MD_MACROS)/qa/schematic.ema"])
                else:
                    self.assertFalse(result["dimensionsMm"] or result["macroRefs"])
                    self.assertIsNone(result["has2d"])
                self.assertFalse(result.get("macroPath"))

    def test_exact_catalog_and_axis_by_axis_dimensions(self):
        order = "NDR-120-24"
        part_number = "MW." + order
        item, = self.resolve(order, allow_procedural=True)["items"]
        self.assertEqual(item["identitySource"], "verified_catalog")
        self.assertEqual(item["dimensionsMm"], {"width": 40, "height": 125.2, "depth": 113.5})
        self.assertFalse(item["referenceDimensions"])
        self.assertEqual(set(item["dimensionSources"].values()), {"verified_catalog"})
        self.part("", PartNr=part_number, OrderNr=order, Manufacturer="MW", Width=41, Height=None, Depth=None)
        portal = {"partNumber": part_number, "brand": "MWP", "orderNumber": order, "portalId": 42,
                  "has2d": False, "dimensionsMm": {"width": 999, "height": 128, "depth": 0}}
        item, = self.resolve(order, portal=portal, allow_procedural=True)["items"]
        self.assertEqual(item["dimensionsMm"], {"width": 41, "height": 128, "depth": 113.5})
        self.assertEqual(item["dimensionSources"], {"width": "local_db", "height": "dataportal",
                                                   "depth": "verified_catalog"})
        self.assertFalse(item["referenceDimensions"])
        self.assert_vector_macro(item)

    def test_partial_dimensions_mark_only_missing_axes_as_reference(self):
        self.part("", Height=None, Depth=-1)
        item, = self.resolve(MODEL, allow_procedural=True)["items"]
        self.assertTrue(item["referenceDimensions"])
        self.assertEqual(item["dimensionSources"], {"width": "local_db", "height": "reference", "depth": "reference"})
        self.assertEqual(item["dimensionsMm"]["width"], 31)
        self.assert_vector_macro(item)

    def test_default_mode_halts_with_exit_3_and_writes_zero_procedural_macros(self):
        # 1) Unknown part with no --user-approved-procedural must halt with exit code 3 and zero .ema outputs.
        data = self.resolve("QA-MISSING-STRICT", expected_code=3)
        self.assertTrue(data["requiresUserDecision"])
        self.assertEqual(data["summary"]["needsUserDecision"], 1)
        self.assertEqual(data["summary"]["procedural2d"], 0)
        self.assertEqual(len(data["missingPartsForUserDecision"]), 1)
        self.assertEqual(data["missingPartsForUserDecision"][0]["query"], "QA-MISSING-STRICT")
        item, = data["items"]
        self.assertEqual(item["source"], "needs_user_decision")
        self.assertIsNone(item["macroPath"])
        self.assertEqual(item["resolvedMacroHealth"], "missing")
        self.assertEqual(item["representations"], [])
        self.assertTrue(item["requiresUserDecision"])
        option_ids = [opt["id"] for opt in item["userDecisionOptions"]]
        self.assertEqual(option_ids, [
            "provide_official_macro_or_swap",
            "authorize_ai_datasheet_hand_draw",
            "defer_or_custom",
        ])
        self.assertFalse(self.generated.exists() and any(self.generated.rglob("*.ema")),
                         "Default mode must never write procedural .ema files.")

        # 2) Broken local macro + healthy local part in one batch: exit code 3, only broken item flagged.
        broken = self.macro("broken-default.ema", missing_picture=True)
        healthy = self.macro("healthy-default.ema")
        self.part(broken)
        self.part(healthy, PartNr="SIE.QA-HEALTHY", OrderNr="QA-HEALTHY", TypeNr="TH-01")
        mixed = self.resolve(MODEL, "QA-HEALTHY", expected_code=3)
        self.assertTrue(mixed["requiresUserDecision"])
        self.assertEqual(mixed["summary"]["localDb"], 1)
        self.assertEqual(mixed["summary"]["needsUserDecision"], 1)
        self.assertEqual(mixed["summary"]["brokenLocalMacros"], 1)
        self.assertEqual(len(mixed["missingPartsForUserDecision"]), 1)
        self.assertEqual(mixed["missingPartsForUserDecision"][0]["partNumber"], LOCAL_PART)
        self.assertEqual(mixed["missingPartsForUserDecision"][0]["localMacroHealth"], "broken_image")
        broken_item, healthy_item = mixed["items"]
        self.assertEqual(broken_item["source"], "needs_user_decision")
        self.assertIsNone(broken_item["macroPath"])
        self.assertEqual(broken_item["resolvedMacroHealth"], "missing")
        self.assertTrue(broken_item["requiresUserDecision"])
        self.assertEqual(healthy_item["source"], "local_db")
        self.assertFalse(healthy_item["requiresUserDecision"])
        self.assertEqual(Path(healthy_item["macroPath"]).resolve(), healthy.resolve())
        self.assertFalse(self.generated.exists() and any(self.generated.rglob("*.ema")))

    def test_cli_from_unrelated_cwd_enforces_user_decision_by_default_and_accepts_explicit_flags(self):
        # Default CLI without opt-in flag returns exit code 3 and writes zero .ema files.
        proc_default = subprocess.run([sys.executable, "-B", str(ROOT / "scripts" / "resolve_parts.py"),
                                       *self.args("QA-EXPLICIT")],
                                      cwd=self.root, capture_output=True, encoding="utf-8", timeout=30)
        self.assertEqual(proc_default.returncode, 3, proc_default.stderr)
        default_data = json.loads(self.report.read_text(encoding="utf-8-sig"))
        self.assertTrue(default_data["requiresUserDecision"])
        self.assertEqual(default_data["items"][0]["source"], "needs_user_decision")
        self.assertIsNone(default_data["items"][0]["macroPath"])
        self.assertFalse(self.generated.exists() and any(self.generated.rglob("*.ema")))

        # Explicit --user-approved-procedural, --allow-procedural-fallback, and --fallback-procedural all return 0.
        for flag in ("--user-approved-procedural", "--allow-procedural-fallback", "--fallback-procedural"):
            with self.subTest(flag=flag):
                proc = subprocess.run([sys.executable, "-B", str(ROOT / "scripts" / "resolve_parts.py"),
                                       *self.args("QA-EXPLICIT"), flag],
                                      cwd=self.root, capture_output=True, encoding="utf-8", timeout=30)
                self.assertEqual(proc.returncode, 0, proc.stderr)
                report_data = json.loads(self.report.read_text(encoding="utf-8-sig"))
                self.assertFalse(report_data["requiresUserDecision"])
                item, = report_data["items"]
                self.assertFalse(item["requiresUserDecision"])
                self.assert_vector_macro(item)

    def test_decimal_models_never_corrupt_prefix_and_normalize_decimal_comma(self):
        terminal_macro = self.macro("st25.ema")
        safety_macro = self.macro("pnoz.ema")
        other_macro = self.macro("other.ema")
        self.part(terminal_macro, PartNr="PXC.3031212", OrderNr="3031212", TypeNr="ST 2,5", Manufacturer="PXC")
        self.part(safety_macro, PartNr="PILZ.777301", OrderNr="777301", TypeNr="PNOZ X2.8P", Manufacturer="PILZ")
        self.part(other_macro, PartNr="SIE.5", OrderNr="5", TypeNr="8P", Manufacturer="SIE")
        self.part(other_macro, PartNr="SIE.0", OrderNr="0", TypeNr="0", Manufacturer="SIE")

        # ST 2.5 matches ST 2,5 (exact), PNOZ X2,8P matches PNOZ X2.8P (exact), and V2.0 must NOT match "0"!
        data = self.resolve("ST 2.5", "PXC.ST 2.5", "PNOZ X2,8P", "V2.0", expected_code=3)
        st_dot, st_prefixed, pnoz, ver = data["items"]
        self.assertEqual((st_dot["source"], st_dot["partNumber"], st_dot["matchKind"]),
                         ("local_db", "PXC.3031212", "exact"))
        self.assertEqual((st_prefixed["source"], st_prefixed["partNumber"], st_prefixed["matchKind"]),
                         ("local_db", "PXC.3031212", "manufacturer-prefix"))
        self.assertEqual((pnoz["source"], pnoz["partNumber"], pnoz["matchKind"]),
                         ("local_db", "PILZ.777301", "exact"))
        self.assertEqual(ver["source"], "needs_user_decision")
        self.assertIsNone(ver["partNumber"])

    def test_tier3_bare_substring_and_tier4_fuzzy_candidates_never_auto_select(self):
        panel_a = self.macro("a9f74416.ema")
        panel_b = self.macro("a9f74316.ema")
        panel_gv = self.macro("gv2me08.ema")
        panel_lc = self.macro("lc1d12bd.ema")
        panel_plc = self.macro("cpu1515.ema")
        panel_sv = self.macro("sv660.ema")
        panel_nxm = self.macro("nxm125s.ema")
        self.part(panel_a, PartNr="SE.A9F74416", OrderNr="A9F74416", TypeNr="iC65N-4P-C16", Manufacturer="SE")
        self.part(panel_b, PartNr="SE.A9F74316", OrderNr="A9F74316", TypeNr="iC65N-3P-C16", Manufacturer="SE")
        self.part(panel_gv, PartNr="SE.GV2ME08", OrderNr="GV2ME08", TypeNr="GV2ME08", Manufacturer="SE")
        self.part(panel_lc, PartNr="SE.LC1D12BD", OrderNr="LC1D12BD", TypeNr="LC1D12BD", Manufacturer="SE")
        self.part(panel_plc, PartNr="SIE.6ES7515-2AM01-0AB0", OrderNr="6ES7515-2AM01-0AB0", TypeNr="CPU 1515-2 PN", Manufacturer="SIE")
        self.part(panel_sv, PartNr="INO.SV660FS5R5I", OrderNr="SV660FS5R5I", TypeNr="SV660F", Manufacturer="INO")
        self.part(panel_nxm, PartNr="CHINT.NXM-125S/3300-125A", OrderNr="NXM-125S/3300 125A", TypeNr="NXM-125S", Manufacturer="CHINT")

        # Tier 3 bare substring: SE.LC1D12 matches SE.LC1D12BD via bare="lc1d12" (len >= 4).
        tier3 = self.resolve("SE.LC1D12")
        self.assertEqual((tier3["items"][0]["source"], tier3["items"][0]["partNumber"], tier3["items"][0]["matchKind"]),
                         ("local_db", "SE.LC1D12BD", "substring"))

        # Tier 4 series-fuzzy queries: MUST halt with exit code 3, never auto-select, and return scored fuzzy neighbors.
        fuzzy_queries = [
            ("A9F74410", "SE.A9F74416"),
            ("GV2ME07", "SE.GV2ME08"),
            ("LC1D09BD", "SE.LC1D12BD"),
            ("6ES7515-2AM02-0AB0", "SIE.6ES7515-2AM01-0AB0"),
            ("SV660FS5R5I-FS", "INO.SV660FS5R5I"),
            ("NXM-125S/3300 100A", "CHINT.NXM-125S/3300-125A"),
        ]
        data = self.resolve(*(q for q, _ in fuzzy_queries), expected_code=3)
        self.assertTrue(data["fuzzySearchPerformed"])
        self.assertTrue(data["requiresUserDecision"])
        self.assertEqual(data["summary"]["needsUserDecision"], len(fuzzy_queries))
        self.assertEqual(data["summary"]["localDb"], 0)
        self.assertFalse(self.generated.exists() and any(self.generated.rglob("*.ema")))

        for item, missing_row, (query, expected_neighbor) in zip(
                data["items"], data["missingPartsForUserDecision"], fuzzy_queries):
            with self.subTest(query=query):
                self.assertEqual(item["source"], "needs_user_decision")
                self.assertIsNone(item["macroPath"])
                neighbors = item["localFuzzyCandidates"]
                self.assertTrue(1 <= len(neighbors) <= 5)
                self.assertEqual(neighbors, missing_row["localFuzzyCandidates"])
                top = neighbors[0]
                self.assertEqual(top["partNumber"], expected_neighbor)
                self.assertTrue(40 <= top["fuzzyScore"] <= 90)
                self.assertTrue(top["matchedStem"])
                self.assertEqual(top["macroHealth"], "ok")
                self.assertEqual(top["representations"], [6])
                self.assertLessEqual(
                    {"partNumber", "orderNumber", "typeNumber", "brand", "dimensionsMm",
                     "macroRefs", "macroHealth", "representations", "fuzzyScore", "matchedStem"},
                    top.keys(),
                )

    def test_dual_rt1_and_rt6_macro_reporting_and_rt1_only_diagnostic(self):
        panel = self.macro("dual-panel.ema", representation=6)
        schematic = self.macro("dual-schem.ema", representation=1)
        rt1_only = self.macro("only-schem.ema", representation=1)
        self.part(panel, schematic, PartNr="SIE.DUAL-01", OrderNr="DUAL-01")
        self.part(rt1_only, PartNr="SIE.RT1-ONLY", OrderNr="RT1-ONLY")

        data = self.resolve("DUAL-01", "RT1-ONLY")
        dual_item, rt1_item = data["items"]
        self.assertEqual(dual_item["source"], "local_db")
        self.assertEqual(Path(dual_item["macroPath"]).resolve(), panel.resolve())
        self.assertEqual(Path(dual_item["schematicMacroPath"]).resolve(), schematic.resolve())
        self.assertTrue(dual_item["hasRt1"])
        self.assertTrue(dual_item["hasRt6"])
        self.assertEqual(dual_item["representations"], [1, 6])

        self.assertEqual(rt1_item["source"], "local_db")
        self.assertEqual(Path(rt1_item["macroPath"]).resolve(), rt1_only.resolve())
        self.assertEqual(Path(rt1_item["schematicMacroPath"]).resolve(), rt1_only.resolve())
        self.assertTrue(rt1_item["hasRt1"])
        self.assertFalse(rt1_item["hasRt6"])
        self.assertEqual(rt1_item["representations"], [1])
        self.assertIn(
            "Local macro provides RT=1 only (missing RT=6 panel layout); verify panel macro before /800 placement",
            rt1_item["notes"],
        )

    def test_config_option_repeatable_parts_db_and_multidrive_dotted_discovery(self):
        # 1) Repeatable --parts-db + explicit --config option.
        db2 = self.root / "second.alk"
        with closing(sqlite3.connect(db2)) as conn:
            conn.execute("CREATE TABLE tblPart (" + ", ".join(COLUMNS) + ")")
            conn.execute("INSERT INTO tblPart VALUES (" + ",".join("?" for _ in COLUMNS) + ")",
                         ["ABB.DB2-100", "DB2-100", "T2", "Second DB Part", "ABB", 45, 80, 60,
                          str(self.macro("db2.ema")), "", "1"])
            conn.commit()
        self.part(self.macro("db1.ema"))
        explicit_cfg = self.root / "explicit-cli-config.json"
        explicit_cfg.write_text(json.dumps({"masterDataDirs": {"macros": str(self.macros)}}), encoding="utf-8")
        with redirect_stdout(StringIO()):
            rc = resolve_parts.main([
                "--no-online", "--config", str(explicit_cfg),
                "--parts-db", str(self.db), "--parts-db", str(db2),
                "--query", MODEL, "DB2-100",
                "--macro-out-dir", str(self.generated), "--output", str(self.report),
            ])
        self.assertEqual(rc, 0)
        items = json.loads(self.report.read_text(encoding="utf-8-sig"))["items"]
        self.assertEqual([i["partNumber"] for i in items], [LOCAL_PART, "ABB.DB2-100"])
        self.assertTrue(all(i["source"] == "local_db" for i in items))

        # 2) Auto-discovery via fixed_drive_roots(), depth-2 dotted company dir, backup/demo exclusion,
        #    and $(EPLAN_DATA) / $(MD_SYMBOLS) variables.
        alt_drive = self.root / "alt-drive"
        data_root = alt_drive / "Users" / "Public" / "EPLAN" / "Data"
        parts_dir = data_root / "Parts" / "ACME.Co" / "Prod"
        parts_dir.mkdir(parents=True)
        discovered_db = parts_dir / "master.alk"
        # Excluded backup & demo dirs must be ignored during auto-discovery.
        for skip in ("backup", "demo-data", "sample"):
            bad_dir = data_root / "Parts" / skip
            bad_dir.mkdir(parents=True)
            (bad_dir / "ignore.alk").write_bytes(b"not-selected")
        macro_file = data_root / "Macros" / "ACME.Co" / "Vendor" / "panel-v.ema"
        macro_file.parent.mkdir(parents=True)
        img_file = data_root / "Images" / "ACME.Co" / "Vendor" / "face.png"
        img_file.parent.mkdir(parents=True)
        img_file.write_bytes(b"png")
        sym_file = data_root / "Symbols" / "ACME.Co" / "sym.ema"
        sym_file.parent.mkdir(parents=True)
        sym_file.write_text(
            '<EplanPxfRoot Type="WindowMacro"><MacroVariant MacroFuncType="1" VariantId="0">'
            '<O4><O89 A1651="0/0" A1652="10/10"/></O4></MacroVariant></EplanPxfRoot>',
            encoding="utf-8",
        )
        macro_file.write_text(
            '<EplanPxfRoot Type="WindowMacro"><MacroVariant MacroFuncType="6" VariantId="0">'
            '<O4><O89 A1651="0/0" A1652="20/40"/><O91 A1671="$(MD_IMG)/Vendor/face.png"/></O4>'
            '</MacroVariant></EplanPxfRoot>',
            encoding="utf-8",
        )
        with closing(sqlite3.connect(discovered_db)) as conn:
            conn.execute("CREATE TABLE tblPart (" + ", ".join(COLUMNS) + ")")
            conn.execute(
                "INSERT INTO tblPart VALUES (" + ",".join("?" for _ in COLUMNS) + ")",
                ["ACME.AUTO-01", "AUTO-01", "A01", "Auto discovered", "SIE", 20, 40, 50,
                 "$(EPLAN_DATA)/Macros/ACME.Co/Vendor/panel-v.ema", "$(MD_SYMBOLS)/sym.ema", "1"],
            )
            conn.commit()

        empty_cfg = self.root / "empty-cfg.json"
        empty_cfg.write_text("{}", encoding="utf-8")
        clean_env = {"EPLAN_SKILL_CONFIG": str(empty_cfg), "EPLAN_PARTS_DB": "", "EPLAN_DATA_ROOT": "",
                     "PUBLIC": "", "ProgramData": ""}
        with patch.dict(os.environ, clean_env), \
                patch.object(resolve_parts.preflight_env, "fixed_drive_roots", return_value=[alt_drive]), \
                patch.object(resolve_parts.init_local_config, "detect_installation", return_value={}), \
                redirect_stdout(StringIO()):
            rc = resolve_parts.main([
                "--no-online", "--query", "AUTO-01",
                "--macro-out-dir", str(self.generated), "--output", str(self.report),
            ])
        self.assertEqual(rc, 0)
        auto_item, = json.loads(self.report.read_text(encoding="utf-8-sig"))["items"]
        self.assertEqual((auto_item["source"], auto_item["partNumber"]), ("local_db", "ACME.AUTO-01"))
        self.assertEqual(Path(auto_item["macroPath"]).resolve(), macro_file.resolve())
        self.assertEqual(Path(auto_item["schematicMacroPath"]).resolve(), sym_file.resolve())
        self.assertTrue(auto_item["hasRt6"] and auto_item["hasRt1"])


class OfficialPackageTests(unittest.TestCase):
    """Validate real manifest and XML handling with a synthetic licensed-download receipt."""

    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.output = Path(temporary.name) / "assets"
        pipeline = ROOT / "runtime" / "dataportal-bridge" / "pipeline"
        with patch.object(sys, "path", [str(pipeline), *sys.path]):
            import import_online
        self.verifier = import_online
        self.portal = {"status": "matched", "region": "cn", "partNumber": LOCAL_PART, "orderNumber": MODEL,
                       "brand": "SIE", "variant": "1", "portalId": 402, "has2d": True}
        self.picture = bytes.fromhex("424D3A000000000000003600000028000000010000000100000001001800"
                                     "00000000040000000000000000000000000000000000000012345600")

    def fetch(self, *, failure=None, variant="1"):
        bridge = Mock()
        bridge.discover_bridge.return_value = {"pid": 14}
        bridge.download.side_effect = lambda pid, ids, result, job: self.download(pid, ids, result, job, failure)
        # Exercise the Windows bridge contract without importing or contacting a live host.
        platform = Mock(wraps=os)
        platform.name = "nt"
        with patch.object(resolve_parts, "os", platform), patch.object(
                resolve_parts, "_portal_bridge_modules", return_value=(bridge, self.verifier)):
            result = resolve_parts.fetch_official_asset({**self.portal, "variant": variant}, "cn", self.output)
        bridge.download.assert_called_once()
        return result

    def download(self, pid, expected, result, job, failure):
        self.assertEqual((pid, expected), (14, {402: LOCAL_PART}))
        if failure == "bridge":
            raise RuntimeError("mock uncertain download")
        base = job.parent / "payload"
        base.mkdir()
        document = ET.Element("partsmanagement")
        part = ET.SubElement(document, "part", P_ARTICLE_PARTNR=LOCAL_PART,
                             P_ARTICLE_ORDERNR="DIFFERENT-ORDER" if failure == "order" else MODEL,
                             P_ARTICLE_MANUFACTURER="SIE", P_ARTICLE_WIDTH="31",
                             P_ARTICLE_HEIGHT="79", P_ARTICLE_DEPTH="55")
        for number in ("1", "2"):
            ET.SubElement(part, "variant", P_ARTICLE_VARIANT=number,
                          P_ARTICLE_GROUPSYMBOLMACRO_IEC="$(MD_MACROS)/panel.ema")
        ET.ElementTree(document).write(base / "part.xml", encoding="utf-8")
        (base / "panel.ema").write_text(
            '<EplanPxfRoot Type="WindowMacro"><MacroVariant MacroFuncType="6" VariantId="0"><O4>'
            '<O89 A1651="0/0" A1652="31/79"/><O91 A1671="$(MD_IMG)/face.bmp"/>'
            '</O4></MacroVariant></EplanPxfRoot>', encoding="utf-16")
        (base / "face.bmp").write_bytes(self.picture)
        manifest, files = [], []
        for kind, name in (("partxml", "part.xml"), ("macro", "panel.ema"), ("picture", "face.bmp")):
            if failure == "missing-picture" and kind == "picture":
                continue
            content = (base / name).read_bytes()
            digest = sha256(content).hexdigest()
            manifest.append({"type": kind, "locator": name, "filesize": len(content), "checksum": digest})
            files.append({"locator": name, "relativeFile": name, "bytes": len(content),
                          "sha256": "0" * 64 if failure == "checksum" and kind == "macro" else digest,
                          "manifestChecksumVerified": True})
        report = {"success": True, "completeFilesDownloaded": True, "manifestHttpStatus": 200,
                  "licenseHttpStatus": 200, "downloadDirectory": str(base), "downloadedFiles": files,
                  "packages": [{"partNumber": LOCAL_PART, "mainPart": 1, "items": manifest}]}
        job.write_text(json.dumps(report), encoding="utf-8")
        result["downloadResults"].append(str(job))

    def test_exact_variant_publishes_checked_picture_with_relocatable_macro(self):
        path, dimensions, _ = self.fetch()
        self.assertEqual(dimensions, DIMENSIONS)
        self.assertIsNotNone(path)
        self.assertTrue(path.resolve().is_relative_to(self.output.resolve()))
        picture = ET.parse(path).find(".//O91").get("A1671")
        self.assertEqual(picture, sha256(self.picture).hexdigest() + ".bmp")
        self.assertEqual((path.parent / picture).read_bytes(), self.picture)
        self.assertEqual(resolve_parts.macro_health(path, {"MD_IMG": [], "MD_MACROS": []}), ("ok", [6]))

    def test_ambiguous_variant_wrong_order_or_unverified_package_cannot_publish(self):
        cases = [(None, None), (None, "99"), ("order", "1"), ("checksum", "1"),
                 ("missing-picture", "1"), ("bridge", "1")]
        for fault, variant in cases:
            with self.subTest(fault=fault, variant=variant):
                asset, _, note = self.fetch(failure=fault, variant=variant)
                self.assertIsNone(asset)
                self.assertTrue(note)
                self.assertFalse(any(self.output.rglob("*.ema")))


class NativeSnapshotTests(unittest.TestCase):
    """Exercise the worker receipt and copy boundary without launching a native process."""

    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.db = self.root / "example.alk"
        self.db.write_text("example.adb\n4.0\n", encoding="utf-16")
        self.storage = self.db.with_suffix(".adb")
        self.storage.mkdir()
        self.table = self.storage / "ArticleLibrary.eod"
        self.table.write_bytes(b"fixture article table")
        runtime = self.root / "runtime"
        platform = self.root / "Platform" / "2027.0.3" / "Bin"
        variant = self.root / "Electric P8" / "2027.0.3" / "Bin"
        for directory in (platform, variant, runtime):
            directory.mkdir(parents=True)
        for name in ("NativeLauncher.exe", "ProductionMergeWorker.dll", "Eplan.EplApi.Starteru.dll"):
            (runtime / name).touch()
        (platform / "Eplan.EplApi.Starteru.dll").touch()
        (runtime / "eplan-runtime.paths").write_text(f"2027.0.3\n{platform}\n{variant}\n", encoding="utf-8")
        config = self.root / "config.json"
        config.write_text(json.dumps({"bridgeRoot": str(runtime)}), encoding="utf-8")
        self.settings = resolve_parts.load_config(explicit=config)
        env = patch.dict(os.environ, {"EPLAN_VERSION": "", "EPLAN_PLATFORM_BIN": "", "EPLAN_VARIANT_BIN": ""})
        env.start()
        self.addCleanup(env.stop)

    def snapshot(self, fault=None):
        jobs = []

        def simulated_worker(argv, *, cwd, **unused):
            job = Path(cwd)
            jobs.append(job)
            self.assertEqual(Path(argv[0]).name, "NativeLauncher.exe")
            self.assertEqual(argv[1], "merge")
            plan = ET.parse(argv[2]).getroot()
            self.assertEqual(plan.get("operation"), "snapshot")
            clone = Path(plan.attrib["database"])
            self.assertEqual(clone, job / self.db.name)
            self.assertNotEqual(clone.resolve(), self.db.resolve())
            self.assertEqual(clone.read_bytes(), self.db.read_bytes())
            cloned_storage = clone.with_suffix(".adb")
            self.assertEqual((cloned_storage / self.table.name).read_bytes(), self.table.read_bytes())
            self.assertFalse((cloned_storage / "ArticleLibrary.lck").exists())
            if self.table.with_suffix(".eox").exists():
                self.assertEqual((cloned_storage / "ArticleLibrary.eox").read_bytes(),
                                 self.table.with_suffix(".eox").read_bytes())

            export = job / "all-items.xml"
            parts = ET.Element("partsmanagement")
            ET.SubElement(parts, "part", P_ARTICLE_PARTNR=LOCAL_PART, P_ARTICLE_ORDERNR=MODEL)
            ET.ElementTree(parts).write(export, encoding="utf-8")
            digest = sha256(export.read_bytes()).hexdigest()
            ET.ElementTree(ET.Element("snapshot", database=str(clone),
                                      exportSha256="0" * 64 if fault == "checksum" else digest)).write(job / "snapshot.xml")
            receipt = ET.Element("nativeMergeResult", success="true", ownHostExited="true", operation="snapshot")
            ET.SubElement(receipt, "database").text = str(clone)
            if fault != "missing-selection":
                ET.SubElement(receipt, "selectedDatabaseAtStart").text = "fixture-selection"
                ET.SubElement(receipt, "selectedDatabaseAtEnd").text = "fixture-selection"
            ET.SubElement(ET.SubElement(receipt, "pathMap"), "path", variable="MD_MACROS", value="fixture-macros")
            ET.ElementTree(receipt).write(job / "native-result.xml")
            if fault == "source-changed":
                self.table.write_bytes(b"simulated concurrent edit")
            return subprocess.CompletedProcess(argv, 0, stderr=b"")

        try:
            with patch.object(subprocess, "run", side_effect=simulated_worker):
                return resolve_parts.snapshot_native_matches(self.db, [MODEL], self.settings)
        finally:
            self.assertTrue(all(not job.exists() for job in jobs), "Snapshot directories must be cleaned up")

    def test_receipt_returns_data_from_copy_and_preserves_original(self):
        before = (self.db.read_bytes(), self.table.read_bytes())
        rows, roots = self.snapshot()
        self.assertEqual([r["partNumber"] for r in rows[MODEL]], [LOCAL_PART])
        self.assertEqual(roots, {"MD_MACROS": "fixture-macros"})
        self.assertEqual(before, (self.db.read_bytes(), self.table.read_bytes()))

    def test_stable_lock_for_paired_data_and_index_stays_only_in_source(self):
        index = self.table.with_suffix(".eox")
        marker = self.table.with_suffix(".lck")
        index.write_bytes(b"fixture index")
        marker.write_bytes(b"\x00\x00\x00\x08")
        originals = {p: (p.read_bytes(), p.stat().st_mtime_ns) for p in (marker, self.table, index, self.db)}
        rows, _ = self.snapshot()
        self.assertEqual([r["partNumber"] for r in rows[MODEL]], [LOCAL_PART])
        for path, expected in originals.items():
            self.assertEqual((path.read_bytes(), path.stat().st_mtime_ns), expected)

    def test_missing_receipt_fields_checksum_mismatch_and_changed_source_are_rejected(self):
        for fault in ("missing-selection", "checksum", "source-changed"):
            with self.subTest(fault=fault), self.assertRaises(ValueError):
                self.snapshot(fault)

    def test_locked_library_and_redirected_descriptor_are_rejected_before_worker(self):
        marker = self.storage / "ArticleLibrary.lck"
        marker.write_bytes(b"fixture active lock")
        with patch.object(subprocess, "run", side_effect=AssertionError("unhealthy source must not start a host")):
            with self.assertRaises(ValueError):
                resolve_parts.snapshot_native_matches(self.db, [MODEL], self.settings)
            marker.unlink()
            self.db.write_text("../other.adb\n4.0\n", encoding="utf-16")
            with self.assertRaises(ValueError):
                resolve_parts.snapshot_native_matches(self.db, [MODEL], self.settings)

    def test_snapshot_accepts_installed_2026_runtime_from_paths_file(self):
        runtime = self.root / "runtime2026"
        platform = self.root / "Platform" / "2026.0.4" / "Bin"
        variant = self.root / "Electric P8" / "2026.0.4" / "Bin"
        for directory in (platform, variant, runtime):
            directory.mkdir(parents=True)
        for name in ("NativeLauncher.exe", "ProductionMergeWorker.dll", "Eplan.EplApi.Starteru.dll"):
            (runtime / name).touch()
        (platform / "Eplan.EplApi.Starteru.dll").touch()
        (runtime / "eplan-runtime.paths").write_text(f"2026.0.4\n{platform}\n{variant}\n", encoding="utf-8")
        config = self.root / "config2026.json"
        config.write_text(json.dumps({"bridgeRoot": str(runtime)}), encoding="utf-8")
        self.settings = resolve_parts.load_config(explicit=config)
        rows, roots = self.snapshot()
        self.assertEqual([r["partNumber"] for r in rows[MODEL]], [LOCAL_PART])
        self.assertEqual(roots, {"MD_MACROS": "fixture-macros"})

    def test_snapshot_surfaces_xml_export_guidance_for_2025_or_2026_without_worker(self):
        for ver in ("2025.0.3", "2026.0.4"):
            with self.subTest(version=ver):
                platform = self.root / "Platform" / ver / "Bin"
                variant = self.root / "Electric P8" / ver / "Bin"
                platform.mkdir(parents=True, exist_ok=True)
                variant.mkdir(parents=True, exist_ok=True)
                (platform / "Eplan.EplApi.Starteru.dll").touch()
                cfg = self.root / f"cfg-{ver}.json"
                cfg.write_text(json.dumps({
                    "eplanPlatformBin": str(platform),
                    "eplanVariantBin": str(variant),
                }), encoding="utf-8")
                settings = resolve_parts.load_config(explicit=cfg)
                with patch.object(resolve_parts, "SKILL_ROOT", self.root / "no-local-bin"):
                    with self.assertRaisesRegex(ValueError, r"Export -> XML.*--parts-db"):
                        resolve_parts.snapshot_native_matches(self.db, [MODEL], settings)


if __name__ == "__main__":
    unittest.main()

