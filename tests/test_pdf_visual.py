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
        page = self.page()
        page.insert_text((394, 297), "DEVICE", fontsize=12)
        widget = self.pdf.Widget()
        widget.field_name = "CrossReference"
        widget.field_type = self.pdf.PDF_WIDGET_TYPE_BUTTON
        widget.rect = self.pdf.Rect(390, 320, 450, 350)
        page.add_widget(widget)
        reference = next(page.widgets()).xref
        self.doc.xref_set_key(reference, "A", f"<< /S /GoTo /D [{page.xref} 0 R /Fit] >>")
        report = qa.evaluate(self.pdf, self.doc, self.policy)
        self.assertTrue(report["passed"], report)
        self.assertEqual(report["pages"][0]["widgetGoTo"], 1)
        self.assertEqual(report["pages"][0]["frameSource"], "vector")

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
