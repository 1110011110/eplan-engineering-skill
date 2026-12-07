"""Exercise representative native PXF tags using synthetic geometric fixtures."""

import json
import tempfile
from pathlib import Path
import unittest
from xml.etree import ElementTree as ET

from scripts.normalize_2d_macro import arc_bounds, check, load, main, normalize, resize


FIXTURE = """<EplanPxfRoot Type="WindowMacro" SourceProject="X:/fixture/project.elk">
  <EplPxfDir><EplPxfDirEntry MacroFuncType="6" VariantId="0"/></EplPxfDir>
  <MacroVariant MacroFuncType="6" VariantId="0" ReferencePoint="0/0/0" SelectionArea="-2/42/22/-2">
    <O4>
      <O89 A1651="0/0" A1652="20/40" A414="L" A415="1" A416="0"/>
      <O31 A531="0/40" A532="20/0" A414="0.35" A415="1" A416="0"/>
      <O32 A555="10/20" A556="3/0" A557="1" A553="0" A554="6.28318530717959" A414="0"/>
      <O37 A702="0" />
      <O91 A1651="2/2" A1652="8/8" A1671="missing.png" A414="L" />
      <S54x505 A961="L" />
    </O4>
  </MacroVariant>
</EplanPxfRoot>"""


class NormalizeMacroTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.source = self.root / "source.ema"
        self.source.write_text(FIXTURE, encoding="utf-8")

    def test_check_and_fix_pxf(self):
        tree = load(self.source)
        findings = check(tree, self.root)
        self.assertEqual(findings["inheritedStrokeCount"], 2)
        self.assertEqual(findings["macroBoxes"], 1)
        self.assertEqual(findings["absoluteSourceProjects"], 1)
        self.assertEqual(findings["missingLocalImages"], ["missing.png"])
        changes = normalize(tree, self.root, None)
        self.assertEqual(changes["macroBoxes"], 1)
        self.assertEqual(changes["missingImagesRemoved"], 1)
        self.assertTrue(check(tree, self.root)["passed"])
        self.assertEqual(self.source.read_text(encoding="utf-8"), FIXTURE)

    def test_resizes_outline_and_circle_without_stretching_stroke(self):
        tree = load(self.source)
        normalize(tree, self.root, None)
        result = resize(tree, 60, 80, "New product")
        self.assertEqual(result[0]["sourceWidthMm"], 20)
        self.assertEqual(result[0]["sourceHeightMm"], 40)
        outline = tree.find(".//O89")
        self.assertEqual(outline.get("A1652"), "60/80")
        self.assertEqual(tree.find(".//MacroVariant").get("SelectionArea"), "0/80/60/0")
        self.assertEqual(tree.find(".//O4/S54x505").get("A961"), "L")
        self.assertEqual(outline.get("A414"), "0")
        self.assertIn("New product", tree.find(".//O30").get("A511"))
        bounds = arc_bounds(tree.find(".//O32"))
        self.assertAlmostEqual(max(x for x, _ in bounds) - min(x for x, _ in bounds), 18.0)
        self.assertAlmostEqual(max(y for _, y in bounds) - min(y for _, y in bounds), 12.0)
        self.assertTrue(check(tree, self.root)["passed"])

    def test_directory_entry_by_itself_is_not_native_geometry(self):
        tree = ET.ElementTree(ET.fromstring('<EplanPxfRoot><EplPxfDir><EplPxfDirEntry MacroFuncType="6"/>'
                                            '</EplPxfDir></EplanPxfRoot>'))
        self.assertIn("missing-rt6", check(tree, self.root)["issues"])

    def test_derives_straight_polyline_and_refuses_unknown_curves(self):
        tree = load(self.source)
        normalize(tree, self.root, None)
        wrapper = tree.find(".//O4")
        polyline = ET.SubElement(wrapper, "O34", A621="0/0;10/20;20/40", A622="0;0", A414="0")
        resize(tree, 60, 80, "Polyline")
        self.assertEqual(polyline.get("A621"), "0/0;30/40;60/80")
        polyline.set("A622", "0;0.25")
        with self.assertRaisesRegex(ValueError, "Curved native polylines"):
            resize(tree, 100, 100, "Curved")

    def test_rescales_native_article_frame_and_its_box_cache(self):
        tree = load(self.source)
        normalize(tree, self.root, None)
        wrapper = tree.find(".//O4")
        article = ET.SubElement(wrapper, "O17", A1="17/10", A190="0/-40", A191="20/0")
        ET.SubElement(article, "S89x5", A1651="0/-40", A1652="20/0")
        frame = ET.SubElement(wrapper, "O37", A683="17/10", A685="0/40", A689="6",
                              A1631="0/-50", A1632="30/0")
        ET.SubElement(frame, "S89x5", A1651="0/-50", A1652="30/0")
        resize(tree, 60, 80, "Article")
        self.assertEqual(frame.get("A1632"), "60/0")
        self.assertEqual(frame.find("S89x5").get("A1651"), "0/-80")
        self.assertEqual(article.get("A191"), "60/0")

    def test_cli_writes_checked_output_and_rejects_entities(self):
        output = self.root / "clean.ema"
        with tempfile.TemporaryFile(mode="w+", encoding="utf-8") as stream:
            from contextlib import redirect_stdout
            with redirect_stdout(stream):
                self.assertEqual(main(["--fix", str(self.source), "--output", str(output)]), 0)
            stream.seek(0)
            self.assertTrue(json.load(stream)["passed"])
        self.assertTrue(check(load(output), self.root)["passed"])
        self.source.write_text('<!DOCTYPE x [<!ENTITY xx "demo">]><EplanPxfRoot/>', encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "entity declarations"):
            load(self.source)

    def test_canonical_md_img_variable_is_resolved_and_preserved(self):
        img_root = self.root / "master-images"
        (img_root / "vendor").mkdir(parents=True)
        (img_root / "vendor" / "face.png").write_bytes(b"png-bytes")
        macro_file = self.root / "md-img.ema"
        macro_file.write_text(
            '<EplanPxfRoot Type="WindowMacro">'
            '<EplPxfDir><EplPxfDirEntry MacroFuncType="6" VariantId="0"/></EplPxfDir>'
            '<MacroVariant MacroFuncType="6" VariantId="0" ReferencePoint="0/0/0" SelectionArea="0/40/20/0">'
            '<O4>'
            '<O89 A1651="0/0" A1652="20/40" A414="0" A415="L" A416="0"/>'
            '<O91 A1651="1/1" A1652="19/39" A1671="$(MD_IMG)/vendor/face.png" A414="0" A415="L" A416="0"/>'
            r'<O91 A1651="2/2" A1652="18/38" A1671="$(MD_IMG)\vendor\face.png" A414="0" A415="L" A416="0"/>'
            '</O4></MacroVariant></EplanPxfRoot>',
            encoding="utf-8",
        )
        tree = load(macro_file)
        findings = check(tree, self.root, img_root)
        self.assertTrue(findings["passed"], findings)
        self.assertEqual(findings["missingLocalImages"], [])
        changes = normalize(tree, self.root, img_root)
        self.assertEqual(changes["missingImagesRemoved"], 0)
        self.assertEqual(len(tree.findall(".//O91")), 2)

        # Without image_root or when the file is absent, $(MD_IMG) is still caught as missing.
        missing_findings = check(tree, self.root, None)
        self.assertFalse(missing_findings["passed"])
        self.assertIn("missing-local-image", missing_findings["issues"])
