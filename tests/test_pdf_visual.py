import importlib.util
from pathlib import Path
import tempfile
import unittest

from scripts import qa_pdf_visual as qa


@unittest.skipUnless(importlib.util.find_spec("pymupdf"), "PyMuPDF is optional")
class PdfVisualTests(unittest.TestCase):
    def setUp(self):
        import pymupdf

        self.pdf = pymupdf
        self.doc = pymupdf.open()
        self.addCleanup(self.doc.close)
        self.policy = qa.settings(qa.SKILL_ROOT / "rules/default-drawing-rules.json", None)

    def page(self):
        page = self.doc.new_page(width=842, height=595)
        page.draw_rect(self.pdf.Rect(20, 20, 822, 575), width=.5)
        return page

    def test_geometry_and_widget_goto_pass(self):
        target = self.page().xref
        page = self.page()
        page.insert_text((394, 297), "DEVICE", fontsize=12)
        page.draw_line((390, 307), (447, 307), width=.5)
        widget = self.pdf.Widget()
        widget.field_name = "CrossReference"
        widget.field_type = self.pdf.PDF_WIDGET_TYPE_BUTTON
        widget.rect = self.pdf.Rect(390, 320, 450, 350)
        page.add_widget(widget)
        reference = next(page.widgets()).xref
        self.doc.xref_set_key(reference, "A", f"<< /S /GoTo /D [{target} 0 R /Fit] >>")
        report = qa.evaluate(self.pdf, self.doc, self.policy, pages={2})
        self.assertTrue(report["passed"], report)
        self.assertEqual(report["pages"][0]["widgetGoTo"], 1)
        self.assertEqual(report["pages"][0]["frameSource"], "vector")

    def test_auto_frame_excludes_native_title_and_header_bands(self):
        page = self.page()
        page.draw_line((20, 65), (822, 65), width=.5)
        page.draw_line((20, 510), (822, 510), width=.5)
        page.insert_text((395, 550), "TITLE BLOCK", fontsize=12)
        page.insert_text((395, 39), "HEADER", fontsize=12)
        page.insert_text((395, 287), "DEVICE", fontsize=12)
        page.draw_line((390, 300), (453, 300), width=.5)
        report = qa.evaluate(self.pdf, self.doc, self.policy, jump_check=False)
        self.assertTrue(report["passed"], report)
        self.assertEqual(report["pages"][0]["contentAreaPt"], [20, 65, 822, 510])
        self.assertEqual(report["outOfFrameItems"], 0)

    def test_native_frame_rails_exclude_footer_navigation_band(self):
        page = self.doc.new_page(width=842, height=595)
        for x in (20, 822):
            page.draw_line((x, 20), (x, 550), width=.5)
        for y in (20, 564):
            page.draw_line((20, y), (822, y), width=.5)
        page.insert_text((395, 276), "DEVICE", fontsize=12)
        page.draw_line((390, 300), (453, 300), width=.5)
        page.insert_text((22, 562), "7", fontsize=5)
        page.insert_text((815, 562), "9", fontsize=5)

        report = qa.evaluate(self.pdf, self.doc, self.policy, jump_check=False)
        self.assertTrue(report["passed"], report)
        self.assertEqual(report["pages"][0]["contentAreaPt"], [20, 20, 822, 550])
        self.assertEqual(report["outOfFrameItems"], 0)

    def test_detects_clip_overlap_stroke_draft_and_missing_jump(self):
        page = self.page()
        page.insert_text((14, 100), "left overflow")
        draft = self.policy["qa"]["visual"]["draftPhrases"][-1]
        page.insert_text((49, 120), draft)
        page.insert_text((50, 121), "overlapping label")
        page.draw_line((30, 31), (90, 31), width=1.1)
        report = qa.evaluate(self.pdf, self.doc, self.policy, panels={1})
        self.assertFalse(report["passed"])
        self.assertFalse(report["jumpCoverage"]["passed"])
        for issue in ("leftClip", "overlaps", "draftHits", "paths_width_gt_0.8pt", "margin", "center"):
            self.assertIn(issue, report["issues"], report)
        overlap = next(hint for hint in report["repairHints"] if hint["code"] == "textOverlap")
        self.assertEqual(overlap["texts"], [draft, "overlapping label"])
        self.assertEqual(len(overlap["textBoundsMm"]), 2)
        self.assertEqual(len(overlap["intersectionBoundsMm"]), 4)
        center = next(hint for hint in report["repairHints"] if hint["code"] == "offCenter")
        self.assertEqual(center["offsetMm"], report["pages"][0]["centerOffsetMm"])
        self.assertGreater(center["suggestedShiftMm"]["x"], 0)
        self.assertGreater(center["suggestedShiftMm"]["y"], 0)

    def test_detects_detached_right_geometry_and_crossing_top_coordinates(self):
        page = self.page()
        page.insert_text((390, 290), "PS1")
        page.draw_circle((833, 300), 5, width=.5)
        page.draw_line((410, 10), (410, 35), width=.5)
        report = qa.evaluate(self.pdf, self.doc, self.policy, jump_check=False)

        self.assertFalse(report["passed"])
        self.assertEqual(report["issues"]["outOfFramePlacements"], 1)
        self.assertEqual(report["repairHintCoordinates"]["origin"], "unrotated-pdf-top-left")
        hints = [hint for hint in report["repairHints"] if hint["code"] == "outOfFrame"]
        self.assertEqual(len(hints), 2)
        right = next(hint for hint in hints if "right" in hint["overflowMm"])
        self.assertEqual(right["page"], 1)
        self.assertEqual(right["objectKind"], "vector")
        self.assertEqual(right["drawingIndex"], 2)
        self.assertEqual(right["overflowMm"]["right"], 5.644)
        self.assertEqual(right["suggestedShiftMm"], {"x": -5.644, "y": 0.0})
        self.assertGreater(right["bboxMm"][0], right["frameBoundsMm"][2])
        top = next(hint for hint in hints if "top" in hint["overflowMm"])
        self.assertEqual(top["overflowMm"]["top"], 3.528)
        self.assertEqual(top["suggestedShiftMm"], {"x": 0.0, "y": 3.528})

    def test_reports_empty_and_near_empty_design_with_counts(self):
        self.page()
        sparse = self.page()
        sparse.insert_text((390, 295), "DEVICE")
        sparse.draw_circle((430, 300), 8, width=.5)
        report = qa.evaluate(self.pdf, self.doc, self.policy, jump_check=False)
        hints = {(hint["page"], hint["code"]): hint for hint in report["repairHints"]}

        self.assertFalse(report["passed"])
        self.assertEqual(report["issues"]["noDrawingContent"], 1)
        self.assertEqual(hints[1, "emptyPage"]["severity"], "error")
        self.assertEqual(hints[1, "emptyPage"]["contentCounts"],
                         {"vectorPaths": 0, "textSpans": 0, "connectionLineCandidates": 0})
        self.assertEqual(hints[2, "nearEmptyPage"]["contentCounts"],
                         {"vectorPaths": 1, "textSpans": 1, "connectionLineCandidates": 0})
        self.assertEqual(hints[2, "nearEmptyPage"]["severity"], "error")
        self.assertEqual(report["issues"]["nearEmptySchematic"], 2)
        self.assertNotIn("missingClickableJump", {hint["code"] for hint in report["repairHints"]})

    def test_frame_outline_and_reserved_title_band_do_not_look_like_overflow(self):
        page = self.page()
        page.draw_rect(self.pdf.Rect(10, 10, 832, 585), width=.5)
        page.draw_line((10, 20), (832, 20), width=.5)
        page.draw_rect(self.pdf.Rect(310, 565, 650, 585), width=.5)
        page.insert_text((320, 578), "Title block")
        page.draw_rect(self.pdf.Rect(390, 245, 450, 315), width=.5)
        page.draw_line((420, 230), (420, 245), width=.5)
        points_per_mm = qa.POINTS_PER_MM
        self.policy["drawingFrame"]["innerBoxMm"] = {
            "x": 20 / points_per_mm, "y": 20 / points_per_mm,
            "width": 802 / points_per_mm, "height": 555 / points_per_mm,
            "contentInsetsMm": {"bottom": 20 / points_per_mm},
        }
        report = qa.evaluate(self.pdf, self.doc, self.policy, jump_check=False)
        self.assertTrue(report["passed"], report)
        self.assertEqual(report["repairHints"], [])

    def zoned_frame_page(self):
        page = self.page()
        page.draw_rect(self.pdf.Rect(4, 3, 838, 592), width=.5)
        for y in (126, 228, 330, 432):
            page.draw_line((4, y), (20.95, y), width=.6)
            page.draw_line((821.05, y), (838, y), width=.6)
        for label, y in zip("ABCDE", (80, 178, 279, 380, 485)):
            page.insert_text((8, y), label, fontsize=9)
            page.insert_text((826, y), label, fontsize=9)
        page.draw_line((20, 586), (822, 586), width=.5)
        page.insert_text((350, 584), "Title block", fontsize=7)
        page.draw_rect(self.pdf.Rect(391, 242, 450, 291), width=.5)
        page.draw_line((420, 225), (420, 242), width=.5)
        page.draw_line((420, 291), (420, 324), width=.5)
        return page

    def test_measured_bilateral_grid_is_excluded_with_or_without_override(self):
        self.zoned_frame_page()
        for use_override in (False, True):
            with self.subTest(use_override=use_override):
                if use_override:
                    self.policy["drawingFrame"]["innerBoxMm"] = {"x": 30, "y": 15, "width": 247, "height": 153}
                report = qa.evaluate(self.pdf, self.doc, self.policy, jump_check=False)
                self.assertTrue(report["passed"], report)
                self.assertEqual(report["outOfFrameItems"], 0)
                self.assertEqual(report["pages"][0]["outOfFrameItems"], 0)
                self.assertEqual(report["outOfFrameItemDetails"], [])
                self.assertEqual(report["repairHints"], [])

    def test_real_wire_and_symbol_at_zoned_edge_are_still_audited(self):
        page = self.zoned_frame_page()
        page.draw_line((821.05, 270), (838, 270), width=.6)
        page.draw_circle((832, 301), 4, width=.5)
        report = qa.evaluate(self.pdf, self.doc, self.policy, jump_check=False)

        self.assertFalse(report["passed"], report)
        self.assertEqual(report["issues"]["outOfFramePlacements"], 1)
        self.assertEqual(report["outOfFrameItems"], 2)
        self.assertEqual(report["pages"][0]["outOfFrameItems"], 2)
        details = report["outOfFrameItemDetails"]
        self.assertEqual([item["objectKind"] for item in details], ["vector", "vector"])
        self.assertEqual([item["overflowMm"] for item in details], [{"right": 5.644}, {"right": 4.939}])


    def test_reports_detached_vertical_shape_with_template_review(self):
        page = self.page()
        page.insert_text((390, 295), "DEVICE")
        page.draw_circle((420, 585), 4, width=.5)
        report = qa.evaluate(self.pdf, self.doc, self.policy, jump_check=False, allow_empty=True)
        hints = [hint for hint in report["repairHints"] if hint["code"] == "outOfFrame"]

        self.assertTrue(report["passed"], report)
        self.assertEqual(len(hints), 1)
        self.assertEqual(hints[0]["severity"], "review")
        self.assertEqual(hints[0]["overflowMm"], {"bottom": 4.939})

    def test_report_reference_precedes_panel_words_and_self_jump_fails(self):
        self.assertEqual(qa.classify_page("Table of Contents\n/800 安装板"), "reference")
        self.assertEqual(qa.classify_page("页号\n900\n安装板"), "reference")
        self.assertEqual(qa.classify_page("=AREA+CA1/810\nCabinet Layout"), "panel")
        self.assertEqual(qa.classify_page("LINE01 设备分布与动力弱电走线总览\n+c01 主控制柜"), "reference")
        self.assertEqual(qa.classify_page("设备机械布置总图\n比例约 1:20"), "reference")
        self.assertEqual(qa.classify_page("柜门正面布置与开孔图\n箱柜设备清单"), "panel")
        page = self.page()
        page.insert_text((394, 297), "DEVICE", fontsize=12)
        page.draw_line((390, 309), (447, 309), width=.5)
        widget = self.pdf.Widget()
        widget.field_name = "SelfLink"
        widget.field_type = self.pdf.PDF_WIDGET_TYPE_BUTTON
        widget.rect = self.pdf.Rect(390, 320, 450, 350)
        page.add_widget(widget)
        reference = next(page.widgets()).xref
        self.doc.xref_set_key(reference, "A", f"<< /S /GoTo /D [{page.xref} 0 R /Fit] >>")
        checked = qa.evaluate(self.pdf, self.doc, self.policy)
        self.assertFalse(checked["passed"])
        self.assertFalse(checked["jumpCheckSkipped"])
        self.assertEqual(checked["issues"]["invalidClickableJump"], 1)
        self.assertTrue(qa.evaluate(self.pdf, self.doc, self.policy, jump_check=False)["jumpCheckSkipped"])


    def test_eplan_same_page_object_highlight_is_neutral(self):
        page = self.page()
        widget = self.pdf.Widget()
        widget.field_name = "EplanObject"
        widget.field_type = self.pdf.PDF_WIDGET_TYPE_BUTTON
        widget.rect = self.pdf.Rect(390, 320, 450, 350)
        page.add_widget(widget)
        reference = next(page.widgets()).xref
        highlight = self.doc.get_new_xref()
        self.doc.update_object(highlight, "<< /S /JavaScript /JS (highlight\\(this.pageNum, [390, 280, 450, 300]\\);) >>")
        self.doc.xref_set_key(reference, "A", f"<< /S /GoTo /Next {highlight} 0 R /D [{page.xref} 0 R /Fit] >>")
        self.assertEqual(qa.jumps(self.pdf, page, {page.xref: page.number}, {}), (0, 0, 0))

    def test_identifies_each_page_missing_a_jump_when_it_is_required(self):
        self.page().insert_text((395, 295), "Page one")
        self.page().insert_text((395, 295), "Page two")
        self.doc[0].insert_link({
            "kind": self.pdf.LINK_GOTO, "from": self.pdf.Rect(390, 320, 450, 350),
            "page": 1, "to": self.pdf.Point(0, 0),
        })
        self.doc.reload_page(self.doc[0])
        self.policy["qa"]["visual"]["jumpMode"] = "widget-or-link"
        report = qa.evaluate(self.pdf, self.doc, self.policy)
        missing = [hint for hint in report["repairHints"] if hint["code"] == "missingClickableJump"]

        self.assertFalse(report["jumpCoverage"]["passed"])
        self.assertEqual([hint["page"] for hint in missing], [2])
        self.assertEqual(missing[0]["mode"], "widget-or-link")
        self.assertEqual(missing[0]["severity"], "error")
        self.assertEqual(missing[0]["linkGoTo"], 0)


    def test_cli_writes_report_on_failure(self):
        self.page()
        with tempfile.TemporaryDirectory() as name:
            source, output = Path(name) / "source.pdf", Path(name) / "report.json"
            self.doc.save(source)
            self.assertEqual(qa.main([str(source), "--output", str(output)]), 2)
            self.assertTrue(output.is_file())

    def test_process_pool_matches_serial_report_and_render_order(self):
        for idx in range(4):
            page = self.page()
            page.insert_text((395, 295), f"Device {idx}")
        with tempfile.TemporaryDirectory() as name:
            source, renders = Path(name) / "source.pdf", Path(name) / "renders"
            self.doc.save(source)
            with self.pdf.open(source) as document:
                serial = qa.evaluate(self.pdf, document, self.policy, jump_check=False)
                parallel = qa.evaluate(self.pdf, document, self.policy, jump_check=False, workers=2,
                                       source=source, render_dir=renders)
            self.assertEqual(parallel, serial)
            self.assertEqual([row["page"] for row in parallel["pages"]], [1, 2, 3, 4])
            self.assertEqual(sorted(path.name for path in renders.iterdir()),
                             [f"page-{number:04d}.png" for number in range(1, 5)])
