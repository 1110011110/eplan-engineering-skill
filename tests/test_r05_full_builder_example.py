"""Offline contracts for the six-page run-builder example. Native readback is a separate check."""

import ipaddress
import json
import os
from collections import Counter
from pathlib import Path
import re
import unittest
from urllib.parse import unquote, urlsplit

from scripts import privacy_audit


ROOT = Path(__file__).resolve().parents[1]
BUILDER = ROOT / "examples/r05-full-reference-builder.cs"
GUIDE = ROOT / "examples/r05-reference/README.md"
PAGE_METHODS = {10: "Incoming", 20: "Power", 50: "Motor", 105: "Network", 150: "InputsOutputs", 800: "Panel"}


@unittest.skipUnless(os.environ.get("EPLAN_R05_SMOKE_DIR"), "Requires the six-page native smoke outputs")
class NativeSixPageReadback(unittest.TestCase):
    def report(self, name):
        path = Path(os.environ["EPLAN_R05_SMOKE_DIR"], name + ".json")
        return json.loads(path.read_text(encoding="utf-8-sig"))

    def test_saved_cables_and_power_distribution(self):
        wires = self.report("inspect")["result"]["connections"]
        cabinet = "=LINE01+c01-"
        expected = {"L1": "BN", "L2": "BK", "L3": "GY", "N": "BU", "PE": "GNYE"}
        cable = [w for w in wires if w["cable"] == cabinet + "10W1"]
        self.assertEqual(len(cable), len(expected))
        for designation, core in expected.items():
            ends = {cabinet + "10XT1:" + designation, "=LINE01+f01-10X1:" + designation}
            self.assertTrue(any({w["source"]["name"], w["target"]["name"]} == ends and w["core"] == core
                                for w in cable), (designation, core))
        for rail, first in (("0V01", 1), ("24V01", 5)):
            terminals = {cabinet + "20XT1:" + str(first + i) for i in range(4)}
            actual = Counter()
            for wire in wires:
                ends = (wire["source"], wire["target"])
                if any(end and end["name"] in terminals for end in ends):
                    actual[wire["designation"]] += 1
            self.assertEqual(actual, Counter({rail: 4, rail + "01": 1, rail + "02": 1, rail + "03": 1}))

    def test_panel_geometry_and_native_acceptance(self):
        page, = self.report("probe-panel")["result"]["pages"]
        self.assertEqual(page["page"], "=LINE01+c01/800")
        placements = page["articlePlacements"]
        evidence = page["panelOutlineEvidence"]
        self.assertEqual(len(placements), 32)
        self.assertEqual(Counter(p["device"]["name"] for p in placements), Counter(e["deviceTag"] for e in evidence))
        self.assertTrue(all(e["reason"] is None and e["interiorGraphics"] > 0 for e in evidence))
        self.assertTrue(self.report("verify-all")["result"]["passed"])
        self.assertEqual(self.report("eplan-check")["result"]["countsBySeverity"].get("Error", 0), 0)
        self.assertTrue(self.report("qa-visual")["passed"])

    def test_switch_ports_and_button_labels_clear_native_lines(self):
        import pymupdf

        path = Path(os.environ["EPLAN_R05_SMOKE_DIR"], "LINE01-six.pdf")
        with pymupdf.open(path) as pdf:
            for page_no, labels in ((3, {"P1", "P5", "M"}), (4, {f"+f01-150SB{i}" for i in range(1, 5)})):
                page = pdf[page_no]
                segments = [(item[1], item[2]) for drawing in page.get_drawings()
                            if drawing["color"] in ((1, 0, 0), (0, 0, 1))
                            for item in drawing["items"] if item[0] == "l"]
                found = set()
                for block in page.get_text("dict")["blocks"]:
                    for line in block.get("lines", []):
                        for span in line["spans"]:
                            label = span["text"].strip()
                            if label not in labels:
                                continue
                            found.add(label)
                            # Exclude the font's side bearings when checking the printed glyph area.
                            box = pymupdf.Rect(span["bbox"]) + (.32, .45, -.32, -.45)
                            for a, b in segments:
                                horizontal = abs(a.y - b.y) < .04 and box.y0 < a.y < box.y1 and (
                                    max(box.x0, min(a.x, b.x)) < min(box.x1, max(a.x, b.x)))
                                vertical = abs(a.x - b.x) < .04 and box.x0 < a.x < box.x1 and (
                                    max(box.y0, min(a.y, b.y)) < min(box.y1, max(a.y, b.y)))
                                self.assertFalse(horizontal or vertical, (label, a, b))
                self.assertEqual(found, labels)

# Preserve positions when skipping C# comments, string literals and character literals.
TOKENS = re.compile(r'''//[^\n]*|/\*.*?\*/|@"(?:[^"]|"")*"|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*' ''', re.S | re.X)
METHOD = re.compile(r"\bstatic\s+[\w.<>\[\], ]+?\s+(\w+)\s*\([^;{}]*\)\s*\{")
CALL = re.compile(r"\b(\w+)\s*\(")


def example_methods(source):
    comments_removed = TOKENS.sub(lambda m: " " * len(m[0]) if m[0].startswith("/") else m[0], source)
    masked = TOKENS.sub(lambda m: " " * len(m[0]), source)
    methods = {}
    for header in METHOD.finditer(masked):
        depth = 1
        for pos in range(header.end(), len(masked)):
            depth += (masked[pos] == "{") - (masked[pos] == "}")
            if not depth:
                methods.setdefault(header[1], []).append(comments_removed[header.end():pos])
                break
        else:
            raise AssertionError(f"Unclosed C# method {header[1]}")
    return methods


def reachable(methods, entry):
    seen, bodies, pending = set(), [], [entry]
    while pending:
        name = pending.pop()
        if name in seen:
            continue
        seen.add(name)
        body = "\n".join(methods[name])
        bodies.append(body)
        executable = TOKENS.sub(" ", body)
        pending.extend(set(CALL.findall(executable)).intersection(methods).difference(seen))
    return seen, "\n".join(bodies)


class R05FullBuilderExample(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.source = BUILDER.read_text(encoding="utf-8-sig")
        cls.methods = example_methods(cls.source)
        cls.readme = GUIDE.read_text(encoding="utf-8-sig")

    def test_entry_point_reaches_all_six_pages(self):
        self.assertTrue(re.search(r"\bpublic\s+static\s+void\s+Build\s*\(\s*Project\b[^,]*,\s*string\b", self.source),
                        "The launcher requires public static void Build(Project, string)")
        called, body = reachable(self.methods, "Build")
        self.assertFalse(set(PAGE_METHODS.values()) - called, "Build must draw every reference page")
        self.assertRegex(body, r"\bCreatePage\s*\(")
        self.assertNotRegex(body, r"\bDocumentType\s*\.\s*Graphics\b")
        self.assertRegex(body, r"\bGenerate\b")
        self.assertRegex(body, r"\b(?:Reapply|NormalizeWireLabelsAndColors)\s*\(")
        # Link the actual page variable to the page drawing it is passed to, regardless of call order.
        entry = "\n".join(self.methods["Build"])
        drawings = {}
        factories = {"CreatePage", *re.findall(r"\bstatic\s+Page\s+(\w+)\s*\(", self.source)}
        bindings = r"\b(?:var|Page)\s+(\w+)\s*=\s*([\w.]+)\s*\(([^;{}]+?)\)\s*;"
        for variable, function, args in re.findall(bindings, entry):
            if function.split(".")[-1] not in factories:
                continue
            counter = re.search(r'"(?:/)?(\d+)"', args)
            if counter:
                page = int(counter[1])
                self.assertNotIn(page, drawings, f"Duplicate page {page}")
                drawings[page] = variable
        self.assertEqual(set(drawings), set(PAGE_METHODS))
        for counter, method in PAGE_METHODS.items():
            with self.subTest(counter=counter, method=method):
                self.assertTrue(re.search(rf"\b{method}\s*\(\s*{drawings[counter]}\s*[,)]", entry))

    def test_panel_belongs_to_line01_c01(self):
        self.assertNotRegex(self.source, r'(?i)=\s*COMMON\b|"\s*COMMON\s*"')
        _, body = reachable(self.methods, "Build")
        native_page = re.search(r'\bCreatePage\s*\(\s*[^,]+,\s*"LINE01"\s*,\s*"c01"\s*,\s*"0*800"\s*,([^;]+)\)', body)
        self.assertIsNotNone(native_page, "Create /800 with function LINE01 and location c01")
        self.assertRegex(native_page[1], r"\bDocumentType\s*\.\s*PanelLayout\b")

    def test_each_page_uses_reachable_native_objects(self):
        # Inspect each page separately. A good example on another page cannot mask a missing circuit.
        primitives = {
            "Incoming": (r"AddBreaker|PlaceDevice", r"AddTerminal", r"AddCableDefinition", r"AddInterruption\w*"),
            "Power": (r"AddPower24VComb",),
            "Motor": (r"AddMotorStarterColumn",),
            "InputsOutputs": (r"AddPushButton|AddButtonDiLoop", r"AddCoil", r"AddContactNO", r"AddTerminal"),
            "Network": (r"WindowMacro", r"AddCableDefinition|CreateCableDefinitionWithCrossing"),
            "Panel": (r"AddPanelPlate|PanelLayout", r"EmbedPanelLegend|CreateEmbeddedReport"),
        }
        for page, alternatives in primitives.items():
            with self.subTest(page=page):
                self.assertIn(page, set(self.methods))
                _, body = reachable(self.methods, page)
                code = TOKENS.sub(" ", body)
                for names in alternatives:
                    self.assertTrue(re.search(rf"\b(?:{names})\s*\(", code), f"{page} needs {names}")
                rectangle = r"\bnew\s+(?:[\w.]+\.)?Rectangle\s*\("
                if page != "Panel":
                    self.assertNotRegex(code, rectangle, "Use native device placements")
                if page == "Network":
                    self.assertIn('"NWB1CPPO"', body)
                    self.assertIn("20301", body)
                    self.assertIn("FUNC_PLC_BUS_ADDRESS", code)
                    self.assertRegex(code, r"\bDocumentType\s*\.\s*Overview\b")
                    self.assertRegex(code, r"\bDocumentType\s*\.\s*Circuit\b")
                    self.assertRegex(code, r"\bMultiLine\b")
                if page == "InputsOutputs":
                    self.assertIn('"PLCC"', body)
                    self.assertIn('"PLCCP"', body)
                    self.assertIn("FUNC_PLCADDRESS", code)
                if page == "Panel":
                    self.assertRegex(code, r"\b(?:PlaceAlignedArticle|CreateArticlePlacement|CreatePartPlacement)\s*\(")
                    self.assertIn("STANDARD_PANEL_4COL", body)
                    self.assertLessEqual(len(re.findall(rectangle, code)), 1, "Only the outer cabinet may be drawn as a rectangle")
                    if re.search(rectangle, code):
                        shell = re.search(r"(\w+)\s*=\s*" + rectangle, code)
                        dimensions = re.search(r"SelectOptimalPanelScale\s*\(\s*(\w+)\s*,\s*(\w+)\s*,", code)
                        self.assertTrue(shell and dimensions, "The cabinet outline must use the actual enclosure dimensions")
                        extent = re.search(rf"\b{shell[1]}\s*\.\s*SetArea\s*\(([^;]+)\);", code)
                        self.assertIsNotNone(extent)
                        for dimension in dimensions.groups():
                            self.assertRegex(extent[1], rf"\b{dimension}\b")

    def test_public_addresses_and_paths(self):
        addresses = set(re.findall(r"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])", self.source))
        self.assertGreaterEqual(len(addresses), 2, "Document the two actual network peers")
        for value in addresses:
            self.assertIn(ipaddress.IPv4Address(value), ipaddress.ip_network("192.0.2.0/24"))
        for path, text in ((BUILDER, self.source), (GUIDE, self.readme)):
            for name, pattern in privacy_audit.SENSITIVE.items():
                with self.subTest(path=path.name, pattern=name):
                    self.assertIsNone(pattern.search(text))
            self.assertNotRegex(text, r"(?i)(?<![a-z])(?:[a-z]:[\\/]|file:[/\\]{2})")

    def test_guide_links_to_the_builder_and_local_targets_exist(self):
        targets = set()
        for line, value in privacy_audit.markdown_targets(self.readme):
            url = urlsplit(value)
            if url.scheme or url.netloc or not url.path:
                continue
            path = (GUIDE.parent / unquote(url.path)).resolve()
            with self.subTest(line=line, target=value):
                self.assertTrue(path.is_relative_to(ROOT) and path.exists())
            targets.add(path)
        self.assertIn(BUILDER.resolve(), targets)

    def test_readme_page_numbers_match_the_png_files(self):
        # The archive labels each row by page; the six-page walkthrough links the page number itself.
        first_cell = r"(?m)^\s*\|\s*(?:\[/([0-9]+)\]\(([^)]+)\)|/([0-9]+)\s*\|\s*\[[^\]]+\]\(([^)]+)\))"
        walkthrough = set()
        for linked_page, linked_file, row_page, row_file in re.findall(first_cell, self.readme):
            counter = int(linked_page or row_page)
            if linked_page:
                walkthrough.add(counter)
            target = (GUIDE.parent / unquote(urlsplit(linked_file or row_file).path)).resolve()
            with self.subTest(page=counter, target=target.name):
                self.assertEqual(target, GUIDE.parent / f"page-{counter:03d}.png")
                with target.open("rb") as image:
                    self.assertEqual(image.read(8), b"\x89PNG\r\n\x1a\n")
        self.assertEqual(walkthrough, set(PAGE_METHODS))
