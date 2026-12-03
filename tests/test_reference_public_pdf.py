from pathlib import Path
import runpy
from tempfile import TemporaryDirectory
import unittest

try:
    import pymupdf
except ImportError:
    pymupdf = None


ROOT = Path(__file__).resolve().parents[1]
EXPORT = runpy.run_path(str(ROOT / "examples/r05-reference/export_reference_previews.py"))
EDITOR = "R05 DEMO"


@unittest.skipIf(pymupdf is None, "Requires PyMuPDF for native PDF metadata and navigation")
class ReferencePublicPdfTests(unittest.TestCase):
    def setUp(self):
        scratch = TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.root = Path(scratch.name)
        self.native = self.root / "native.pdf"
        self.public = self.root / "reference.pdf"
        self.project_id = str(self.root / "private-folder-canary" / "LINE01.edb")
        xmp = (f'<rdf:RDF xmlns:rdf="{EXPORT["RDF"]}" xmlns:pdfx="{EXPORT["PDFX"]}" '
               f'xmlns:dc="{EXPORT["DC"]}"><rdf:Description><pdfx:ProjectId>'
               f'{self.project_id}</pdfx:ProjectId><dc:creator><rdf:Seq><rdf:li>{EDITOR}</rdf:li>'
               '</rdf:Seq></dc:creator></rdf:Description></rdf:RDF>')
        with pymupdf.open() as doc:
            doc.new_page()
            doc.new_page()
            doc.set_metadata({"author": EDITOR, "title": "LINE01"})
            doc.set_xml_metadata(xmp)
            info = int(doc.xref_get_key(-1, "Info")[1].split()[0])
            for key, value in (("ProjectId", self.project_id), ("ProjectId2", "unchanged"),
                               ("Pages0", "4/16,4/18")):
                doc.xref_set_key(info, key, pymupdf.get_pdf_str(value))
            doc.set_toc([[1, "100 Network", 1], [1, "105 Switch", 2]])
            widget = pymupdf.Widget()
            widget.field_type = pymupdf.PDF_WIDGET_TYPE_BUTTON
            widget.field_name = "P1"
            widget.rect = pymupdf.Rect(30, 50, 60, 80)
            page = doc[1]
            page.add_widget(widget)
            widget = next(page.widgets())
            doc.xref_set_key(widget.xref, "A", f"<< /S /GoTo /D [{doc[0].xref} 0 R /Fit] >>")
            doc.save(self.native)

    def test_full_rewrite_preserves_navigation_and_leaves_original_unchanged(self):
        original = self.native.read_bytes()
        EXPORT["public_pdf"](self.native, self.public, "LINE01", EDITOR)
        self.assertEqual(self.native.read_bytes(), original)
        self.assertIn(b"private-folder-canary", original)
        self.assertNotIn(b"private-folder-canary", self.public.read_bytes())
        with pymupdf.open(self.public) as doc:
            info = int(doc.xref_get_key(-1, "Info")[1].split()[0])
            self.assertEqual(doc.xref_get_key(info, "ProjectId"), ("string", "LINE01.edb"))
            self.assertEqual(doc.xref_get_key(info, "ProjectId2"), ("string", "unchanged"))
            self.assertEqual(doc.xref_get_key(info, "Pages0"), ("string", "4/16,4/18"))
            self.assertEqual(doc.metadata["author"], EDITOR)
            self.assertIn("LINE01.edb", doc.get_xml_metadata())
            self.assertIn(EDITOR, doc.get_xml_metadata())
            self.assertEqual(doc.get_toc(), [[1, "100 Network", 1], [1, "105 Switch", 2]])
            button, = doc[1].widgets()
            self.assertEqual(doc.xref_get_key(button.xref, "A/S"), ("name", "/GoTo"))
            self.assertIn(f"{doc[0].xref} 0 R", doc.xref_get_key(button.xref, "A/D")[1])

    def test_reject_wrong_project_or_author_and_separate_the_output(self):
        for destination, name, author in ((self.public, "AnotherProject", EDITOR),
                                          (self.public, "LINE01", "Another Editor"),
                                          (self.native, "LINE01", EDITOR)):
            with self.subTest(name=name, author=author, destination=destination.name), self.assertRaises(ValueError):
                EXPORT["public_pdf"](self.native, destination, name, author)
        self.assertFalse(self.public.exists())
