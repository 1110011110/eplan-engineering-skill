"""Check visual QA against independently measured A4 fixtures and the exported PNGs."""

import importlib.util
import json
from pathlib import Path
import re
import tempfile
import unittest

from scripts import qa_pdf_visual as qa


MM = 72 / 25.4


def pt(*millimetres):
    return tuple(value * MM for value in millimetres)


def draw_frame(doc):
    page = doc.new_page(width=297 * MM, height=210 * MM)
    page.draw_rect(pt(10, 10, 287, 200), width=.5)
    page.draw_line(pt(10, 185), pt(287, 185), width=.5)
    page.draw_line(pt(246, 185), pt(246, 200), width=.5)
    page.insert_text(pt(248, 194), "Sheet", fontsize=8)
    return page


def draw_balanced(page):
    page.draw_rect(pt(60, 42.5, 72, 55), width=.5)
    page.draw_line(pt(72, 50), pt(94, 50), width=.5)
    page.draw_rect(pt(225, 140, 237, 152.5), width=.5)
    page.draw_line(pt(200, 147), pt(225, 147), width=.5)


def draw_sparse(page, x, y):
    page.draw_rect(pt(x, y, x + 4, y + 4), width=.5)
    page.draw_line(pt(x + 4, y + 2), pt(x + 10, y + 2), width=.5)
    page.draw_line(pt(x + 10, y + 2), pt(x + 10, y + 6), width=.5)


@unittest.skipUnless(importlib.util.find_spec("pymupdf"), "PyMuPDF is optional")
class RedlineTests(unittest.TestCase):
    def setUp(self):
        import pymupdf

        self.pdf = pymupdf
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.source = self.root / "drawing.pdf"
        with pymupdf.open() as doc:
            draw_balanced(draw_frame(doc))
            page = draw_frame(doc)
            draw_balanced(page)
            page.insert_text(pt(122, 97.5), "压力传感", fontname="china-s", fontsize=1.6 * MM)
            page.insert_text(pt(122.6, 97.6), "液位检测", fontname="china-s", fontsize=1.6 * MM)
            page.draw_line(pt(131, 97), pt(145, 97), width=.5)
            page.insert_text(pt(133, 97.6), "X123", fontsize=1.6 * MM)
            page.insert_text(pt(242, 194), "Assembly", fontsize=3 * MM)
            draw_sparse(draw_frame(doc), 210, 40)
            draw_sparse(draw_frame(doc), 143.5, 94.5)
            doc.save(self.source)

    def check_pdf(self, name, workers, pages, panel=None, scale=None):
        output = self.root / (name + ".json")
        directory = self.root / name
        args = [str(self.source), "--workers", str(workers), "--schematic-pages", pages,
                "--redline-dir", str(directory), "--no-jump-check", "--output", str(output)]
        if panel:
            args.extend(["--panel-pages", panel])
        if scale is not None:
            args.extend(["--redline-scale", str(scale)])
        status = qa.main(args)
        self.assertIn(status, (0, 2))
        return status, json.loads(output.read_text("utf-8")), directory

    def test_centered_content_fills_measured_frame_and_generates_no_images(self):
        status, report, folder = self.check_pdf("balanced", 1, "1")
        row, = report["pages"]
        self.assertEqual(status, 0, report["issues"])
        self.assertAlmostEqual(row["contentFillRatio"], 177 * 110 / (277 * 175), delta=.0001)
        self.assertEqual(row["contentFillGrade"], "balanced")
        self.assertGreaterEqual(row["balanceScore"], 90)
        self.assertTrue(all(abs(value) < .01 for value in row["contentCenterOffsetMm"]))
        artifacts = row["redlineArtifacts"]
        self.assertIsNone(artifacts["pageImage"])
        self.assertEqual(artifacts["issues"], [])
        self.assertEqual(artifacts["crops"], [])
        self.assertEqual(list(folder.glob("*.png")), [])

    def assert_red_near(self, image, canvas, bounds):
        # The fixture's ink is entirely black. Sample only near the conflict, so an
        # unrelated red badge elsewhere cannot masquerade as the requested markup.
        left, top, right, bottom = canvas
        sx, sy = image.width / (right - left), image.height / (bottom - top)
        x0, y0, x1, y1 = bounds
        xs = range(max(0, int((x0 - left - 2) * sx)), min(image.width, int((x1 - left + 2) * sx)))
        ys = range(max(0, int((y0 - top - 2) * sy)), min(image.height, int((y1 - top + 2) * sy)))
        pixels = image.samples_mv
        for y in ys:
            for x in xs:
                i = y * image.stride + x * image.n
                r, g, b = pixels[i:i + 3]
                if r > 150 and g < 110 and b < 110:
                    return
        self.fail(f"No red annotation near {bounds} in {canvas}")

    def test_conflicts_have_numbered_red_boxes_and_clustered_three_times_crops(self):
        status, report, folder = self.check_pdf("conflicts", 1, "2", panel="2")
        self.assertEqual(status, 2)
        artifacts = report["pages"][0]["redlineArtifacts"]
        issues = artifacts["issues"]
        self.assertEqual([issue["id"] for issue in issues], list(range(1, len(issues) + 1)))
        by_type = {issue["type"]: issue for issue in issues}
        expected = {"overlap": (124, 97), "rail-text": (134, 97), "title-clip": (246, 193)}
        page_image = self.pdf.Pixmap(str(folder / artifacts["pageImage"]))
        self.assertAlmostEqual(page_image.width / page_image.height, 297 / 210, delta=.005)
        for kind, (x, y) in expected.items():
            with self.subTest(kind=kind):
                issue = by_type[kind]
                bounds = self.pdf.Rect(issue["boundsMm"])
                self.assertTrue(bounds.contains((x, y)), (kind, bounds))
                self.assertTrue(issue["objectBoundsMm"])
                self.assert_red_near(page_image, (0, 0, 297, 210), bounds)
        crops = artifacts["crops"]
        ids = {issue["id"] for issue in issues}
        self.assertCountEqual([i for crop in crops for i in crop["issueIds"]], ids)
        body = next(crop for crop in crops if by_type["overlap"]["id"] in crop["issueIds"])
        self.assertIn(by_type["rail-text"]["id"], body["issueIds"])
        self.assertNotIn(by_type["title-clip"]["id"], body["issueIds"])
        for crop in crops:
            clip = self.pdf.Rect(crop["boundsMm"])
            self.assertFalse(Path(crop["path"]).is_absolute())
            self.assertEqual(crop["scale"], 3)
            image = self.pdf.Pixmap(str(folder / crop["path"]))
            self.assertAlmostEqual(image.width, clip.width * MM * 3, delta=2)
            self.assertAlmostEqual(image.height, clip.height * MM * 3, delta=2)
            self.assertLess(clip.get_area(), .25 * 297 * 210)
            for issue in issues:
                if issue["id"] in crop["issueIds"]:
                    bounds = self.pdf.Rect(issue["boundsMm"])
                    self.assertTrue(clip.contains(bounds))
                    self.assertGreaterEqual(clip.width - bounds.width, 15)
                    self.assert_red_near(image, clip, bounds)
        self.assertCountEqual([p.name for p in folder.glob("*.png")],
                              [artifacts["pageImage"], *(crop["path"] for crop in crops)])

    def test_sparse_score_and_signed_shift_preserve_hard_gate(self):
        status, report, _ = self.check_pdf("sparse", 1, "3-4")
        offset, centered = report["pages"]
        self.assertEqual(status, 2)
        self.assertEqual(offset["issues"], ["center"])
        self.assertEqual(centered["issues"], [])
        self.assertEqual(report["issues"], {"center": 1})
        for row in (offset, centered):
            self.assertEqual(row["contentFillGrade"], "sparse")
            self.assertAlmostEqual(row["contentFillRatio"], 10 * 6 / (277 * 175), delta=.0001)
            self.assertIn("sparse", {issue["type"] for issue in row["redlineArtifacts"]["issues"]})
        self.assertLess(offset["balanceScore"], centered["balanceScore"])
        dx, dy = offset["contentCenterOffsetMm"]
        self.assertAlmostEqual(dx, 66.5, places=1)
        self.assertAlmostEqual(dy, -54.5, places=1)
        self.assertIn("off-center", {issue["type"] for issue in offset["redlineArtifacts"]["issues"]})
        hints = " ".join(offset["layoutAdjustmentHints"]).lower()
        for direction, distance in (("left", dx), ("down", -dy)):
            match = re.search(rf"\b{direction}\s+~?(\d+(?:\.\d+)?)\s*mm", hints)
            self.assertIsNotNone(match, hints)
            self.assertAlmostEqual(float(match[1]), distance, delta=1)

    def test_worker_counts_produce_identical_json_and_png_at_custom_scale(self):
        original = self.source.read_bytes()
        status, serial, first = self.check_pdf("serial", 1, "1-4", panel="2", scale=2)
        for workers in (2, "auto"):
            with self.subTest(workers=workers):
                second_status, parallel, second = self.check_pdf(
                    f"workers-{workers}", workers, "1-4", panel="2", scale=2)
                self.assertEqual(second_status, status)
                self.assertEqual(parallel, serial)
                self.assertEqual(sorted(p.name for p in first.glob("*.png")),
                                 sorted(p.name for p in second.glob("*.png")))
                for image in first.glob("*.png"):
                    self.assertEqual(image.read_bytes(), (second / image.name).read_bytes())
        for page in serial["pages"]:
            for crop in page["redlineArtifacts"]["crops"]:
                clip = self.pdf.Rect(crop["boundsMm"])
                image = self.pdf.Pixmap(str(first / crop["path"]))
                self.assertEqual(crop["scale"], 2)
                self.assertAlmostEqual(image.width, clip.width * MM * 2, delta=2)
        self.assertEqual(self.source.read_bytes(), original)

    def test_four_edge_clips_are_located_and_rechecking_a_fixed_page_removes_its_images(self):
        boxes = {"left": (8, 45, 14, 48), "right": (283, 70, 290, 73),
                 "top": (105, 7, 110, 12), "bottom": (175, 182, 179, 189)}

        def make_pdf(defects):
            with self.pdf.open() as doc:
                page = draw_frame(doc)
                draw_balanced(page)
                for box in defects:
                    page.draw_rect(pt(*box), width=.5)
                draw_sparse(draw_frame(doc), 210, 40)
                doc.save(self.source)

        make_pdf(boxes.values())
        status, first, folder = self.check_pdf("edges", 1, "1-2")
        self.assertEqual(status, 2)
        artifacts, other = (row["redlineArtifacts"] for row in first["pages"])
        clips = {issue["sides"][0]: issue for issue in artifacts["issues"] if issue["type"] == "frame-clip"}
        self.assertEqual(clips.keys(), boxes.keys())
        for side, expected in boxes.items():
            with self.subTest(side=side):
                self.assertEqual(clips[side]["boundsMm"], list(expected))
                crop, = (crop for crop in artifacts["crops"] if clips[side]["id"] in crop["issueIds"])
                self.assert_red_near(self.pdf.Pixmap(str(folder / crop["path"])), crop["boundsMm"], expected)
        sidecar = folder / "page-001-notes.png"
        sidecar.write_bytes(b"independent QA notes")
        keep = {name: (folder / name).read_bytes() for name in
                [sidecar.name, other["pageImage"], *(crop["path"] for crop in other["crops"])]}
        make_pdf([])
        status, fixed, _ = self.check_pdf("edges", 1, "1")
        self.assertEqual(status, 0)
        self.assertIsNone(fixed["pages"][0]["redlineArtifacts"]["pageImage"])
        self.assertEqual({p.name: p.read_bytes() for p in folder.iterdir()}, keep)

    def test_native_audit_renders_title_findings_on_unselected_report_page(self):
        native = self.root / "native.json"
        native.write_text(json.dumps({"designPages": [{"pdfPageIndex": 1, "type": "Circuit"}]}))
        folder, output = self.root / "titles", self.root / "titles.json"
        status = qa.main([str(self.source), "--native-audit", str(native), "--no-jump-check",
                          "--workers", "1", "--redline-dir", str(folder), "--output", str(output)])
        self.assertEqual(status, 2)
        report = json.loads(output.read_text("utf-8"))
        self.assertEqual([row["page"] for row in report["pages"]], [1])
        extras = {row["page"]: row["redlineArtifacts"] for row in report["titleBlockOnlyRedlines"]}
        self.assertEqual(extras.keys(), {2, 3, 4})
        artifacts = extras[2]
        self.assertEqual({issue["type"] for issue in artifacts["issues"]}, {"title-clip", "title-overlap"})
        self.assertTrue((folder / artifacts["pageImage"]).is_file())
        crop, = artifacts["crops"]
        self.assertCountEqual(crop["issueIds"], [issue["id"] for issue in artifacts["issues"]])
        self.assert_red_near(self.pdf.Pixmap(str(folder / crop["path"])), crop["boundsMm"], (245, 192, 247, 194))
        self.assertTrue(all(extras[n]["pageImage"] is None and not extras[n]["crops"] for n in (3, 4)))
