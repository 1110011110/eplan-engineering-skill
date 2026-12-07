"""Exercise native-style split frame strokes, dynamic title values and panel labels."""

import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

from scripts import qa_pdf_visual as qa


@unittest.skipUnless(importlib.util.find_spec("pymupdf"), "PyMuPDF is optional")
class TitleAndPanelTests(unittest.TestCase):
    def setUp(self):
        import pymupdf

        self.pdf = pymupdf
        self.doc = pymupdf.open()
        self.addCleanup(self.doc.close)
        self.rules = qa.settings(qa.SKILL_ROOT / "rules/default-drawing-rules.json", None)

    def page(self):
        page = self.doc.new_page(width=842, height=595)
        page.draw_rect((10, 10, 832, 585), width=.5)
        page.draw_line((10, 532), (832, 532), width=.5)
        for start, end in [((405, 545), (832, 545)), ((832, 545), (832, 585)),
                           ((832, 585), (405, 585)), ((405, 585), (405, 545))]:
            page.draw_line(start, end, width=.5)
        page.draw_line((611, 545), (611, 585), width=.5)
        page.draw_line((790, 545), (790, 585), width=.5)
        page.insert_text((408, 559), "Circuit", fontsize=9)
        page.insert_text((615, 574), "A4 landscape", fontsize=8)
        page.insert_text((793, 574), "Sheet", fontsize=8)
        page.draw_line((380, 240), (380, 280), width=.5)
        page.draw_line((380, 280), (460, 280), width=.5)
        return page

    def check(self, **kwargs):
        return qa.evaluate(self.pdf, self.doc, self.rules, jump_check=False, **kwargs)

    def test_r05_style_title_cells_and_clear_rail_numbers(self):
        page = self.page()
        page.insert_text((615, 559), "Assembly cell", fontsize=8)
        page.draw_line((390, 262), (450, 262), width=.5)
        page.insert_text((415, 259), "4", fontsize=9)
        page.insert_text((415, 275), "5", fontsize=9)
        report = self.check(panels={1})
        self.assertTrue(report["passed"], report)
        self.assertEqual(report["repairHints"], [])

    def test_project_description_masks_footer_captions_on_66_pages(self):
        for _ in range(66):
            page = self.page()
            page.insert_text((570, 574), "Basic template description for the project and installation " * 2,
                             fontsize=9)
        report = self.check()
        self.assertFalse(report["passed"])
        self.assertEqual(report["issues"]["titleBlockTextOverlap"], 66)
        self.assertEqual(report["issues"]["titleBlockCellOverflow"], 66)
        self.assertTrue(any("A4 landscape" in hint.get("texts", []) for hint in report["repairHints"]))
        self.assertTrue(any("Sheet" in hint.get("texts", []) for hint in report["repairHints"]))

    def test_author_crosses_cell_divider_without_needing_another_text(self):
        page = self.page()
        page.insert_text((586, 558), "ADMINISTRATOR", fontsize=8)
        report = self.check()
        self.assertEqual(report["issues"], {"titleBlockCellOverflow": 1})
        hint = report["repairHints"][0]
        self.assertEqual((hint["page"], hint["text"]), (1, "ADMINISTRATOR"))
        self.assertEqual(hint["lineBoundsMm"][0], hint["lineBoundsMm"][2])

    def test_partial_width_title_grid_inside_native_frame(self):
        page = self.doc.new_page(width=842, height=595)
        page.draw_rect((10, 10, 832, 585), width=.5)
        page.draw_rect((580, 545, 832, 585), width=.5)
        page.draw_line((720, 545), (720, 585), width=.5)
        page.insert_text((584, 558), "A4 landscape", fontsize=8)
        page.insert_text((724, 558), "Sheet", fontsize=8)
        page.insert_text((700, 578), "ADMINISTRATOR", fontsize=8)
        page.insert_text((206, 560), "P1", fontsize=8)
        page.draw_line((200, 557), (221, 557), width=.5)
        report = self.check()
        hits = [hint for hint in report["repairHints"] if hint["code"] == "titleBlockCellOverflow"]
        self.assertEqual([hint["text"] for hint in hits], ["ADMINISTRATOR"])

    def test_native_release_scans_report_footer_but_manual_page_selection_stays_local(self):
        self.page()
        report_page = self.page()
        report_page.insert_text((586, 558), "ADMINISTRATOR", fontsize=8)
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            pdf, native, output = root / "review.pdf", root / "native.json", root / "qa.json"
            self.doc.save(pdf)
            native.write_text(json.dumps({"designPages": [{"pdfPageIndex": 1, "type": "Circuit"}]}),
                              encoding="utf-8")
            args = [str(pdf), "--schematic-pages", "1", "--no-jump-check", "--output", str(output)]
            self.assertEqual(qa.main(args), 0)
            self.assertEqual(json.loads(output.read_text("utf-8"))["titleBlockPagesChecked"], 1)
            self.assertEqual(qa.main(args + ["--native-audit", str(native)]), 2)
            report = json.loads(output.read_text("utf-8"))
        self.assertEqual(report["pagesChecked"], 1)
        self.assertEqual(report["jumpCoverage"]["eligiblePages"], [1])
        self.assertEqual(report["titleBlockPagesChecked"], 2)
        self.assertEqual(report["titleBlockOnlyPages"], [2])
        self.assertEqual(report["issues"]["titleBlockCellOverflow"], 1)
        self.assertEqual(report["repairHints"][-1]["page"], 2)

    def test_chinese_frame_and_navigation_band_at_three_print_sizes(self):
        for scale in (.707, 1, 1.414):
            with self.subTest(scale=scale):
                page = self.doc.new_page(width=842*scale, height=595*scale)
                for x in (10, 832):
                    page.draw_line((x*scale, 10*scale), (x*scale, 531*scale), width=.5)
                for y in (10, 545):
                    page.draw_line((10*scale, y*scale), (832*scale, y*scale), width=.5)
                page.draw_rect((611*scale, 545*scale, 832*scale, 585*scale), width=.5)
                page.draw_line((790*scale, 545*scale), (790*scale, 585*scale), width=.5)
                for x, label in ((615, "A4 横向"), (793, "页次")):
                    page.insert_text((x*scale, 574*scale), label, fontname="china-s", fontsize=8*scale)
                drawings = page.get_drawings()
                frame, kind = qa.frame_box(self.pdf, page.rect, drawings, {})
                self.assertEqual(kind, "vector")
                self.assertAlmostEqual(frame.y1, 531*scale, places=2)

                def findings():
                    values, _ = qa.spans(self.pdf, page)
                    return qa.title_and_label_collisions(values, page.rect, frame.y1, drawings, False, title_only=True)

                self.assertEqual(findings(), [])
                page.insert_text((610*scale, 574*scale), "控制柜项目说明" * 5,
                                 fontname="china-s", fontsize=8*scale)
                self.assertEqual({hint["code"] for hint in findings()},
                                 {"titleBlockTextOverlap", "titleBlockCellOverflow"})

    def test_rail_through_item_numbers_and_rectangle_through_body_label(self):
        panel = self.page()
        panel.draw_line((345, 267), (485, 267), width=.5)
        for number in (4, 5, 6):
            panel.insert_text((350 + 35 * (number - 4), 270), str(number), fontsize=9)
        schematic = self.page()
        # EPLAN exports four individual segments for this hand-drawn device box.
        for start, end in [((385, 260), (455, 260)), ((455, 260), (455, 276)),
                           ((455, 276), (385, 276)), ((385, 276), (385, 260))]:
            schematic.draw_line(start, end, width=.5)
        schematic.insert_text((405, 263), "valve", fontsize=9)
        report = self.check(panels={1})
        self.assertEqual(report["issues"], {"outlineThroughLabel": 2})
        self.assertEqual({hint["text"] for hint in report["repairHints"]}, {"4", "5", "6", "valve"})

    def test_schematic_vertical_wire_and_card_border_crossings_catch_body_labels_without_short_token_false_positives(self):
        # Page 1: clean schematic with short pin/wire/cross-ref tokens centered on long vertical wire
        clean = self.page()
        clean.draw_line((420, 120), (420, 420), width=.5)  # ~106 mm vertical wire
        for idx, token in enumerate(("13", "A1", "PE", "1L1", "/20.1:A", "10.9:A", "24V0101", "150-01", "ST001", "1:+5V")):
            clean.insert_text((412, 145 + idx * 24), token, fontsize=8)
        # Adjacent body label clear of the vertical wire (to the right of x=420)
        clean.insert_text((425, 220), "主控柜进线开关", fontname="china-s", fontsize=8)
        # Page 2: long Chinese description overflowing a station card right border
        overflow = self.page()
        overflow.draw_rect((280, 180, 440, 260), width=.5)  # 80 pt (~28 mm) tall station card
        overflow.insert_text((390, 220), "总控柜交换机上联端口描述", fontname="china-s", fontsize=8)
        # Page 3: multi-char Latin body label cut through by a long vertical red wire
        wire_cut = self.page()
        wire_cut.draw_line((420, 140), (420, 360), width=.5, color=(1, 0, 0))
        wire_cut.insert_text((392, 250), "SCALANCE XCB016", fontsize=8)

        report = self.check()
        hits = [h for h in report["repairHints"] if h["code"] == "outlineThroughLabel"]
        self.assertEqual([(h["page"], h["text"]) for h in hits], [
            (2, "总控柜交换机上联端口描述"),
            (3, "SCALANCE XCB016"),
        ])
