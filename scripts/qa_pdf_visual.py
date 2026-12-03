"""Measure EPLAN PDF geometry, design text and interactive cross-references."""

from __future__ import annotations

import argparse
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
import json
import math
import os
from pathlib import Path
import re
import sys

if __package__:
    from ._common import SKILL_ROOT, configure_stdio
else:
    from _common import SKILL_ROOT, configure_stdio


POINTS_PER_MM = 72 / 25.4
FRAME_TOLERANCE_PT = .7
DEFAULT_MIN_CONTENT_COVERAGE = .035
NATIVE_SCHEMATIC_TYPES = {"Circuit", "CircuitSingleLine", "CircuitFluid"}


def pages_argument(value):
    if not value:
        return None
    numbers = set()
    for part in value.split(","):
        match = re.fullmatch(r"([1-9]\d*)(?:-([1-9]\d*))?", part.strip())
        if not match:
            raise argparse.ArgumentTypeError("Use one-based PDF page numbers, e.g. 2,4-7")
        first, last = int(match[1]), int(match[2] or match[1])
        if last < first or last - first > 10000:
            raise argparse.ArgumentTypeError("Invalid page range")
        numbers.update(range(first, last + 1))
    return numbers


def settings(defaults: Path, overrides: Path | None) -> dict:
    def read(path: Path):
        value = json.loads(path.read_text(encoding="utf-8-sig"))
        if not isinstance(value, dict):
            raise ValueError(f"Expected a JSON object: {path}")
        return value

    def merge(baseline, override):
        for key, value in override.items():
            if isinstance(value, dict) and isinstance(baseline.get(key), dict):
                merge(baseline[key], value)
            elif value is not None:
                baseline[key] = value

    data = read(defaults)
    if overrides:
        override = read(overrides)
        # Retain compatibility with the previously documented pdfExport margin fields.
        margins = data.setdefault("qa", {}).setdefault("visual", {}).setdefault("minimumMarginMm", {})
        old = override.get("pdfExport", {})
        for name, field in (("normal", "minimumNormalMarginMm"), ("dense", "minimumDenseMarginMm")):
            if old.get(field) is not None:
                margins[name] = old[field]
        merge(data, override)
    return data


def frame_box(pdf, paper, drawings, spec):
    if all(spec.get(key) is not None for key in ("width", "height")):
        w, h = (float(spec[key]) * POINTS_PER_MM for key in ("width", "height"))
        x = (paper.width - w) / 2 if spec.get("x") is None else float(spec["x"]) * POINTS_PER_MM
        y = (paper.height - h) / 2 if spec.get("y") is None else float(spec["y"]) * POINTS_PER_MM
        frame = pdf.Rect(x, y, x + w, y + h)
        if frame.is_empty or not paper.contains(frame):
            raise ValueError("drawingFrame.innerBoxMm must describe a rectangle within the PDF page")
        return frame, "configuration"
    candidates = []
    horizontal, vertical = [], []
    for path in drawings:
        for item in path["items"]:
            if item[0] == "re":
                candidates.append(item[1])
            if item[0] != "l":
                continue
            a, b = item[1:3]
            if abs(a.y - b.y) < 1 and abs(b.x-a.x) > paper.width * .72:
                horizontal.append((a.y, min(a.x,b.x), max(a.x,b.x)))
            if abs(a.x - b.x) < 1 and abs(b.y-a.y) > paper.height * .72:
                vertical.append((a.x, min(a.y,b.y), max(a.y,b.y)))
    for x0, y0, y1 in vertical:
        for x1, right_start, right_end in vertical:
            if x1-x0 < paper.width*.72 or max(abs(y0-right_start),abs(y1-right_end)) > 4:
                continue
            # Plot-frame verticals may stop one grid band short of the title-block separator.
            top = [(t,l,r) for t,l,r in horizontal if abs(t-y0) < 4]
            grid_band = max(6 * POINTS_PER_MM, .03 * paper.height)
            bottom = [(t,l,r) for t,l,r in horizontal if abs(t-y1) < grid_band]
            for t, left, right in top:
                for b, bottom_left, bottom_right in bottom:
                    if max(abs(x0-left), abs(x1-right), abs(x0-bottom_left), abs(x1-bottom_right)) < 4:
                        # A gap below both rails is reserved for native footer navigation.
                        candidates.append(pdf.Rect(x0, t, x1, min(b, max(y1, right_end))))
    candidates = [r for r in candidates if r.width > .72 * paper.width and r.height > .72 * paper.height
                  and paper.contains(r)]
    if not candidates:
        return paper, "paper"
    frame = min(candidates, key=lambda r: r.get_area())
    rules = [frame.y0]
    for y, left, right in sorted(horizontal):
        # A rule that spans both measured rails can bound a template header or title block.
        if abs(left - frame.x0) < 4 and abs(right - frame.x1) < 4 and rules[-1] + 1 < y < frame.y1 - 1:
            rules.append(y)
    rules.append(frame.y1)
    bands = [(top, bottom) for top, bottom in zip(rules, rules[1:]) if bottom - top > .55 * frame.height]
    if len(bands) == 1:
        top, bottom = bands[0]
        frame = pdf.Rect(frame.x0, top, frame.x1, bottom)
    return frame, "vector"


def spans(pdf, page):
    result = []
    lines = []
    for block in page.get_text("dict", clip=pdf.INFINITE_RECT(), flags=pdf.TEXTFLAGS_DICT & ~pdf.TEXT_PRESERVE_IMAGES)["blocks"]:
        for line in block.get("lines", []):
            lines.append("".join(span["text"] for span in line["spans"]))
            for span in line["spans"]:
                if text := span["text"].strip():
                    bbox = pdf.Rect(span["bbox"])
                    if not bbox.is_empty:
                        result.append((text, bbox))
    return result, lines


def overlaps(items, fraction):
    result = []
    ordered = sorted(items, key=lambda item: item[1].x0)
    for index, (label, bbox) in enumerate(ordered):
        for next_label, next_box in ordered[index+1:]:
            if next_box.x0 >= bbox.x1:
                break
            shared = (bbox & next_box).get_area()
            smaller = min(bbox.get_area(), next_box.get_area())
            if shared > 0 and shared / smaller > fraction:
                result.append({
                    "texts": [label, next_label], "fraction": round(shared / smaller, 4),
                    "textBoundsMm": [bounds_mm(bbox), bounds_mm(next_box)],
                    "intersectionBoundsMm": bounds_mm(bbox & next_box),
                })
    return result


def axis_edges(path):
    """Read visible orthogonal strokes, including rectangles exported as one PDF item."""
    if path.get("type") not in {"s", "fs"} or not path.get("stroke_opacity", 1):
        return []
    edges = []
    for item in path["items"]:
        if item[0] == "re":
            box = item[1]
            edges.extend([(True, box.y0, box.x0, box.x1), (True, box.y1, box.x0, box.x1),
                          (False, box.x0, box.y0, box.y1), (False, box.x1, box.y0, box.y1)])
        elif item[0] == "l":
            a, b = item[1:3]
            if abs(a.y - b.y) < .1:
                edges.append((True, (a.y + b.y) / 2, min(a.x, b.x), max(a.x, b.x)))
            elif abs(a.x - b.x) < .1:
                edges.append((False, (a.x + b.x) / 2, min(a.y, b.y), max(a.y, b.y)))
    return edges


def rectangle_edges(edges):
    if len(edges) != 4:
        return False
    horizontal = sorted((pos, start, end) for h, pos, start, end in edges if h)
    vertical = sorted((pos, start, end) for h, pos, start, end in edges if not h)
    if len(horizontal) != 2 or len(vertical) != 2:
        return False
    left, right = (item[0] for item in vertical)
    top, bottom = (item[0] for item in horizontal)
    return (right - left > 2 and bottom - top > 2 and
            all(abs(start-left) < .2 and abs(end-right) < .2 for _, start, end in horizontal) and
            all(abs(start-top) < .2 and abs(end-bottom) < .2 for _, start, end in vertical))


def crosses_text(horizontal, position, start, end, box):
    if horizontal:
        lower, upper, first, last = box.y0, box.y1, box.x0, box.x1
    else:
        lower, upper, first, last = box.x0, box.x1, box.y0, box.y1
    # Text boxes include font ascenders/descenders. Tangencies, underlines and
    # labels outside the ends of a rule do not obscure the printed text.
    pad = max(.6, (upper-lower) * .23) if horizontal else .65
    penetration = min(end, last) - max(start, first)
    return lower + pad < position < upper - pad and penetration >= min(.75 * (last-first), .65 * box.height)


def title_and_label_collisions(text, paper, work_bottom, drawings, panel, *, title_only=False):
    """Audit the reserved footer separately, and physical outlines against body labels."""
    paths = [axis_edges(path) for path in drawings]
    # Some custom sheets put the title grid inside the drawing frame, with a
    # partial-width top border. Locate it by printed captions and adjacent dividers.
    caption = re.compile(r"(?:A[0-4]\s*(?:横向|纵向|landscape|portrait)|页次|页号|校对|"
                         r"Sheet|Page|Checked(?: by)?|Drawn by)[.:：]?", re.IGNORECASE)
    captions = [(label, box) for label, box in text if caption.fullmatch(label)
                and paper.y1-.25*paper.height < box.y0 < work_bottom]
    embedded = []
    if len({label.casefold() for label, _ in captions}) >= 2:
        strokes = [edge for path in paths for edge in path]
        for _, box in captions:
            y = (box.y0 + box.y1) / 2
            dividers = [(x, start, end) for h, x, start, end in strokes if not h
                        and paper.y1 - .25*paper.height < start <= y <= end]
            left = max((line for line in dividers if line[0] <= box.x0), default=None)
            right = min((line for line in dividers if line[0] >= box.x1), default=None)
            if left and right:
                top = max(left[1], right[1])
                # A partial-width band shares the page with valid circuit content
                # to its left. Only extend it as far as its measured top border.
                border = [(start, end) for h, pos, start, end in strokes if h and
                          abs(pos-top) < FRAME_TOLERANCE_PT and start <= left[0]+.7 and end >= right[0]-.7]
                x0 = min((start for start, _ in border), default=left[0])
                x1 = max((end for _, end in border), default=right[0])
                embedded.append((x0, top, x1, max(left[2], right[2])))
    footer, body = [], []
    for label, box in text:
        y = (box.y0 + box.y1) / 2
        if y >= work_bottom or any(top <= y <= bottom and box.x0 < x1 and box.x1 > x0
                                   for x0, top, x1, bottom in embedded):
            footer.append((label, box))
        elif not title_only:
            body.append((label, box))
    if embedded:
        work_bottom = min(work_bottom, min(region[1] for region in embedded))
    hints = [{"code": "titleBlockTextOverlap", "severity": "error", **pair,
              "action": "Shorten or reflow the project or page property inside its title-block cell."}
             for pair in overlaps(footer, .15)]
    # A visible word trimmed at the sheet edge may extend beyond the final divider.
    for label, box in footer:
        if (box.x0 < paper.x0 - FRAME_TOLERANCE_PT or box.x1 > paper.x1 + FRAME_TOLERANCE_PT
                or box.y1 > paper.y1 + FRAME_TOLERANCE_PT):
            hints.append({"code": "titleBlockCellOverflow", "severity": "error", "text": label,
                          "bboxMm": bounds_mm(box), "paperBoundsMm": bounds_mm(paper),
                          "action": "Fit the complete title-block value within its printed cell."})
    rectangles = {i for i, edges in enumerate(paths) if rectangle_edges(edges)}
    # Native EPLAN exports a hand-drawn rectangle as four consecutive line paths.
    # Matching arbitrary remote edges would turn parallel wires into fictitious boxes.
    for end in range(3, len(paths)):
        group = paths[end-3:end+1]
        if all(len(edges) == 1 for edges in group) and rectangle_edges([edges[0] for edges in group]):
            rectangles.update(range(end-3, end+1))
    seen = set()
    for i, edges in enumerate(paths):
        width = drawings[i].get("width")
        outline = drawings[i]["rect"]
        if (len(edges) == 4 and rectangle_edges(edges) and outline.width > .72 * paper.width
                and outline.height > .72 * paper.height):
            continue  # The measured plot-frame rectangle can extend through a reserved band.
        # Detailed macro etching can be far thinner than a plotted outline or DIN rail.
        if width is not None and 0 < width < .10:
            continue
        for horizontal, position, start, end in edges:
            for is_footer, labels in ((True, footer), (False, body)):
                if is_footer:
                    if (position if horizontal else end) < work_bottom:
                        continue
                # In circuit diagrams native pin designations and cross-references
                # are conventionally centered on vertical symbol boundaries.
                elif not (panel or horizontal and i in rectangles) or end-start < 5 * POINTS_PER_MM:
                    continue
                for label, box in labels:
                    if not crosses_text(horizontal, position, start, end, box):
                        continue
                    key = (is_footer, label, tuple(box), horizontal, round(position, 1))
                    if key in seen:
                        continue
                    seen.add(key)
                    coords = (start, position, end, position) if horizontal else (position, start, position, end)
                    hints.append({
                        "code": "titleBlockCellOverflow" if is_footer else "outlineThroughLabel",
                        "severity": "error", "text": label, "bboxMm": bounds_mm(box),
                        "drawingIndex": i + 1, "lineBoundsMm": bounds_mm(coords),
                        "action": ("Shorten or wrap the property within its measured title-block cell."
                                   if is_footer else "Move the source label clear of the rail or rectangle edge."),
                    })
    return hints


def jumps(pdf, page, page_xrefs, names):
    document = page.parent
    def valid(destination):
        return type(destination) is int and 0 <= destination < len(document) and destination != page.number

    def named_target(name):
        entry = names.get(name, {})
        return entry.get("page", -1) if isinstance(entry, dict) else -1

    link_count = invalid_links = 0
    for link in page.get_links():
        if link["kind"] not in (pdf.LINK_GOTO, pdf.LINK_NAMED):
            continue
        target = link.get("page", -1)
        if target == -1:
            target = named_target(link.get("name") or link.get("nameddest"))
        if valid(target):
            link_count += 1
        else:
            invalid_links += 1

    def native_object_highlight(action):
        # EPLAN buttons can focus an object on the current page using a chained highlight.
        # These controls do not provide evidence of navigation to another page.
        if not re.search(r"/D\s*\[\s*\d+\s+\d+\s+R\s*/Fit\s*\]", action):
            return False
        chain = re.search(r"/Next\s+(\d+)\s+\d+\s+R\b", action)
        if not chain:
            return False
        xref = int(chain[1])
        if not 0 < xref < document.xref_length() or document.xref_get_key(xref, "S") != ("name", "/JavaScript"):
            return False
        kind, script = document.xref_get_key(xref, "JS")
        if kind != "string" or not (highlight := re.fullmatch(
                r"\s*highlight\(this\.pageNum, *\[([\d., ]+)\]\);\s*", script)):
            return False
        try:
            left, bottom, right, top = map(float, highlight[1].split(","))
        except ValueError:
            return False
        return 0 <= left < right <= page.rect.width and 0 <= bottom < top <= page.rect.height

    def has_destination(kind, action):
        if kind == "xref":
            action = document.xref_object(int(action.split()[0]))
        if not re.search(r"/S\s*/GoTo\b", action):
            return None
        target = re.search(r"/D\s*\[\s*(\d+)\s+\d+\s+R\b", action)
        if target:
            destination = page_xrefs.get(int(target[1]), -1)
            if destination == page.number and native_object_highlight(action):
                return None
            return valid(destination)
        named = re.search(r"/D\s*(?:/([^\s<>\[\]()]+)|\(([^()]*)\))", action)
        return bool(named and valid(named_target(named[1] or named[2])))

    widgets = 0
    for widget in page.widgets():
        kind, action = document.xref_get_key(widget.xref, "A")
        trigger_kind, trigger = document.xref_get_key(widget.xref, "AA/U")
        actions = (has_destination(kind, action), has_destination(trigger_kind, trigger))
        widgets += any(result is True for result in actions)
        invalid_links += sum(result is False for result in actions)
    return widgets, link_count, invalid_links


REPORT_TITLE = re.compile(
    r"(?im)^\s*(?:Table of Contents|Title Page|Cover Sheet|System Overview|Device Overview|"
    r"Parts (?:List|Summary)|Terminal (?:Diagram|Overview)|Cable Overview|PLC Overview|"
    r"目录|总目录|封面|机械布置|走线总览|设备总览|端子排总览|端子连接图|电缆总览|部件汇总表)\s*$")
FULL_PAGE = re.compile(r"(?m)^\s*[=+][^\n]{1,100}?/\s*(\d{1,4})(?:\.\d+)?\s*$")
PAGE_COUNTER = re.compile(r"(?im)^\s*(?:页号|Page (?:no\.?|number))\s*[:：]?\s*(\d{1,4})(?:\.\d+)?\s*$")


def classify_page(text):
    if REPORT_TITLE.search(text):
        return "reference"
    number = PAGE_COUNTER.search(text) or FULL_PAGE.search(text)
    if number:
        counter = int(number[1])
        if counter <= 9 or counter >= 900:
            return "reference"
        if 800 <= counter <= 899:
            return "panel"
    if re.search(r"(?im)^\s*(?:(?:Mounting Panel|Panel Layout|Cabinet Layout)\b[^\n]*|"
                 r"[^\n]{0,30}(?:安装板|底板布局|箱柜布局|柜门布置)[^\n]{0,30})\s*$", text):
        return "panel"
    return "schematic"


def bounds_mm(rect):
    return [round(coordinate / POINTS_PER_MM, 3) for coordinate in rect]


def frame_outline(path, frame, tolerance):
    """Recognize an enclosing frame outline or full-length rails outside the frame."""
    items = path["items"]
    if not items:
        return False
    for item in items:
        if item[0] == "re":
            box = item[1]
            if (box.x0 > frame.x0 + tolerance or box.x1 < frame.x1 - tolerance
                    or box.y0 > frame.y0 + tolerance or box.y1 < frame.y1 - tolerance):
                return False
        elif item[0] == "l":
            a, b = item[1:3]
            horizontal = (
                abs(a.y - b.y) <= tolerance
                and min(a.x, b.x) <= frame.x0 + tolerance and max(a.x, b.x) >= frame.x1 - tolerance
                and (a.y <= frame.y0 + tolerance or a.y >= frame.y1 - tolerance)
            )
            vertical = (
                abs(a.x - b.x) <= tolerance
                and min(a.y, b.y) <= frame.y0 + tolerance and max(a.y, b.y) >= frame.y1 - tolerance
                and (a.x <= frame.x0 + tolerance or a.x >= frame.x1 - tolerance)
            )
            if not (horizontal or vertical):
                return False
        else:
            return False
    return True


def side_grid(drawings, text, frame, tolerance):
    """Recognize bilateral zone ticks and labels by their measured plot-frame rails.

    A single stroke near the edge can be a wire. Grid evidence requires matching
    marks at several heights on both exterior rails. Their zone labels also need
    paired short tokens in the two measured margin bands.
    """
    left_rails, right_rails, horizontals = [], [], []

    def add_vertical(x, y0, y1):
        if min(frame.y1, y1) - max(frame.y0, y0) < .8 * frame.height:
            return
        maximum_gap = .05 * frame.width
        if tolerance < frame.x0 - x <= maximum_gap:
            left_rails.append(x)
        elif tolerance < x - frame.x1 <= maximum_gap:
            right_rails.append(x)

    for index, path in enumerate(drawings, 1):
        for item in path["items"]:
            if item[0] == "re":
                box = item[1]
                add_vertical(box.x0, box.y0, box.y1)
                add_vertical(box.x1, box.y0, box.y1)
            elif item[0] == "l":
                a, b = item[1:3]
                if abs(a.x - b.x) <= tolerance:
                    add_vertical((a.x + b.x) / 2, min(a.y, b.y), max(a.y, b.y))
                elif len(path["items"]) == 1 and abs(a.y - b.y) <= tolerance:
                    horizontals.append((index, (a.y + b.y) / 2, min(a.x, b.x), max(a.x, b.x)))

    if not left_rails or not right_rails:
        return set(), set()
    outer_left, outer_right = max(left_rails), min(right_rails)
    inner_tolerance = max(tolerance, .5 * POINTS_PER_MM)
    left_ticks, right_ticks = [], []
    for index, y, x0, x1 in horizontals:
        if not frame.y0 < y < frame.y1:
            continue
        if abs(x0 - outer_left) <= tolerance and abs(x1 - frame.x0) <= inner_tolerance:
            left_ticks.append((index, y))
        if abs(x1 - outer_right) <= tolerance and abs(x0 - frame.x1) <= inner_tolerance:
            right_ticks.append((index, y))
    pairs = []
    for left, y in left_ticks:
        matching_right = [(right, ry) for right, ry in right_ticks if abs(y - ry) <= tolerance]
        if len(matching_right) != 1:
            continue
        right, ry = matching_right[0]
        if sum(abs(ly - ry) <= tolerance for _, ly in left_ticks) == 1:
            pairs.append((left, right, y))
    heights = [y for _, _, y in pairs]
    if len(heights) < 3 or max(heights) - min(heights) < .1 * frame.height:
        return set(), set()
    marks = {index for left, right, _ in pairs for index in (left, right)}

    left_labels, right_labels = [], []
    for index, (label, box) in enumerate(text):
        if not re.fullmatch(r"[A-Z]|\d{1,2}", label) or not frame.y0 <= box.y0 <= box.y1 <= frame.y1:
            continue
        y = (box.y0 + box.y1) / 2
        if outer_left - tolerance <= box.x0 and box.x1 <= frame.x0 + tolerance:
            left_labels.append((index, label, y))
        if frame.x1 - tolerance <= box.x0 and box.x1 <= outer_right + tolerance:
            right_labels.append((index, label, y))
    matching = [
        (left, right, label) for left, label, y in left_labels for right, other, ry in right_labels
        if label == other and abs(y - ry) <= tolerance
    ]
    if len({label for _, _, label in matching}) < 3:
        return set(), set()
    return marks, {index for left, right, _ in matching for index in (left, right)}


def frame_repair(box, frame, area, tolerance, *, text=None, drawing_index=None):
    """Report geometry across a frame edge and visible objects detached to either side."""
    in_x_band = box.x1 > area.x0 + tolerance and box.x0 < area.x1 - tolerance
    in_y_band = box.y1 > area.y0 + tolerance and box.y0 < area.y1 - tolerance
    crossed_x = box.x1 > frame.x0 + tolerance and box.x0 < frame.x1 - tolerance
    vector_box = drawing_index is not None and box.width > tolerance and box.height > tolerance
    # Detached vector shapes in unreserved upper/lower bands need template review.
    detached_y = vector_box and (
        (box.y1 <= frame.y0 + tolerance and area.y0 <= frame.y0 + tolerance)
        or (box.y0 >= frame.y1 - tolerance and area.y1 >= frame.y1 - tolerance)
    )
    overflowing = {}
    if in_y_band:
        overflowing.update(left=frame.x0 - box.x0, right=box.x1 - frame.x1)
    if in_x_band and (in_y_band or detached_y):
        overflowing.update(top=frame.y0 - box.y0, bottom=box.y1 - frame.y1)
    overflowing = {side: delta for side, delta in overflowing.items() if delta > tolerance}
    if not overflowing:
        return None
    if not crossed_x and not (box.width > tolerance and box.height > tolerance):
        return None  # Exterior ticks and rail extensions are commonly frame decorations.
    blocking = in_y_band and (crossed_x or drawing_index is not None)
    result = {
        "code": "outOfFrame", "severity": "error" if blocking else "review",
        "objectKind": "text" if text is not None else "vector",
        "bboxMm": bounds_mm(box), "frameBoundsMm": bounds_mm(frame),
        "overflowMm": {side: round(delta / POINTS_PER_MM, 3) for side, delta in overflowing.items()},
        "action": (
            "Reflow this item or split the source drawing page, then re-export and verify the required margins."
            if blocking else
            "Confirm whether this item belongs to the plot frame. Reflow schematic content into the source work area."
        ),
    }
    if text is not None:
        result["text"] = text
    else:
        result["drawingIndex"] = drawing_index
    if box.width <= frame.width and box.height <= frame.height:
        dx = max(0, frame.x0 - box.x0) - max(0, box.x1 - frame.x1)
        dy = max(0, frame.y0 - box.y0) - max(0, box.y1 - frame.y1)
        result["suggestedShiftMm"] = {"x": round(dx / POINTS_PER_MM, 3), "y": round(dy / POINTS_PER_MM, 3)}
    return result


def connection_line_count(path, tolerance):
    # PDF lines can be graphical strokes. Native pin/connection readback is authoritative.
    if path.get("type") not in {"s", "fs"}:
        return 0
    minimum_length = 4 * POINTS_PER_MM
    count = 0
    for item in path["items"]:
        if item[0] == "l":
            a, b = item[1:3]
            dx, dy = abs(a.x - b.x), abs(a.y - b.y)
            count += min(dx, dy) <= tolerance and max(dx, dy) >= minimum_length
    return count


def occupied_content_ratio(content, area):
    """Measure occupied frame cells so separated strokes cannot fill intervening whitespace."""
    columns, rows = 16, 12
    width, height = area.width / columns, area.height / rows
    occupied = set()
    for box in content:
        left = max(0, math.floor((box.x0 - area.x0) / width))
        right = min(columns - 1, math.floor((box.x1 - area.x0) / width))
        top = max(0, math.floor((box.y0 - area.y0) / height))
        bottom = min(rows - 1, math.floor((box.y1 - area.y0) / height))
        occupied.update((x, y) for x in range(left, right + 1) for y in range(top, bottom + 1))
    return len(occupied) / (columns * rows)


def page_metrics(pdf, page, thresholds, frame_spec, page_xrefs, names, *, dense, page_kind, allow_empty,
                 native_schematic=False):
    panel = page_kind == "panel"
    drawings = page.get_drawings()
    paper = page.rect * page.derotation_matrix
    frame, frame_source = frame_box(pdf, paper, drawings, frame_spec)
    # An explicit work area can exclude title block and reserved bands of a custom frame.
    insets = frame_spec.get("contentInsetsMm", {})
    area = pdf.Rect(frame.x0 + POINTS_PER_MM * insets.get("left", 0),
                    frame.y0 + POINTS_PER_MM * insets.get("top", 0),
                    frame.x1 - POINTS_PER_MM * insets.get("right", 0),
                    frame.y1 - POINTS_PER_MM * insets.get("bottom", 0))
    if area.is_empty or not frame.contains(area):
        raise ValueError("contentInsetsMm must keep a nonempty area inside the frame")
    tolerance = FRAME_TOLERANCE_PT
    text, text_lines = spans(pdf, page)
    plot_frame, plot_source = (frame, frame_source)
    if frame_source == "configuration":
        plot_frame, plot_source = frame_box(pdf, paper, drawings, {})
    grid_paths, grid_labels = side_grid(drawings, text, plot_frame, tolerance) if plot_source == "vector" else (set(), set())
    inspected = []
    clipped = []
    work_bottom = min(area.y1, plot_frame.y1)
    hints = title_and_label_collisions(text, paper, work_bottom, drawings, panel)
    collision_codes = sorted({hint["code"] for hint in hints})
    for index, (label, rect) in enumerate(text):
        if index in grid_labels:
            continue
        if hint := frame_repair(rect, frame, area, tolerance, text=label):
            hints.append(hint)
        if rect.y1 <= area.y0 + tolerance or rect.y0 >= area.y1 - tolerance:
            continue
        if rect.x0 < area.x0 - tolerance and (rect.x1 > area.x0 + tolerance
                                               or rect.x0 < paper.x0 - tolerance):
            clipped.append(label)
        if rect.x1 > area.x0 + tolerance and rect.x0 < area.x1 - tolerance:
            inspected.append((label, rect))

    content = [rect for _, rect in inspected]
    strokes = standard_strokes = vector_paths = connection_lines = 0
    for drawing_index, path in enumerate(drawings, 1):
        bbox = path["rect"]
        if drawing_index in grid_paths or frame_outline(path, frame, tolerance):
            continue
        if hint := frame_repair(bbox, frame, area, tolerance, drawing_index=drawing_index):
            hints.append(hint)
        # Frame edges, trim marks and title-block paths are outside the configured work area.
        outside = (bbox.x1 <= area.x0 + tolerance or bbox.x0 >= area.x1 - tolerance
                   or bbox.y1 <= area.y0 + tolerance or bbox.y0 >= area.y1 - tolerance)
        frame_sized = (bbox.width >= area.width - 2 * tolerance and
                       (bbox.x0 <= area.x0 + tolerance or bbox.x1 >= area.x1 - tolerance))
        frame_sized |= (bbox.height >= area.height - 2 * tolerance and
                        (bbox.y0 <= area.y0 + tolerance or bbox.y1 >= area.y1 - tolerance))
        if outside or frame_sized:
            continue
        if bbox.width or bbox.height:
            content.append(bbox)
            vector_paths += 1
            connection_lines += connection_line_count(path, tolerance)
            if panel:
                width = path.get("width") or 0
                strokes += width > thresholds["maximumPanelStrokePt"]
                standard_strokes += width > .8
    bounds = None
    margins = center = None
    for box in content:
        if bounds is None:
            bounds = list(box)
        else:
            bounds = [min(bounds[0], box.x0), min(bounds[1], box.y0),
                      max(bounds[2], box.x1), max(bounds[3], box.y1)]
    if bounds:
        margins = {key: round(value / POINTS_PER_MM, 3) for key, value in zip(
            ("left", "top", "right", "bottom"),
            (bounds[0]-area.x0, bounds[1]-area.y0, area.x1-bounds[2], area.y1-bounds[3]))}
        center = {
            "x": round((bounds[0] + bounds[2] - area.x0 - area.x1) / (2 * POINTS_PER_MM), 3),
            "y": round((bounds[1] + bounds[3] - area.y0 - area.y1) / (2 * POINTS_PER_MM), 3),
        }
    collision = overlaps(inspected, thresholds.get("textOverlapFraction", .05))
    overlap_severity = "error" if len(collision) > thresholds["maximumTextOverlapCount"] else "review"
    for pair in collision:
        hints.append({
            "code": "textOverlap", "severity": overlap_severity, **pair,
            "action": "Move one source text placement or rotate it where horizontal space is limited. Re-export and recheck the two bounds.",
        })
    counts = {"vectorPaths": vector_paths, "textSpans": len(inspected), "connectionLineCandidates": connection_lines}
    if not bounds:
        hints.append({
            "code": "emptyPage", "severity": "error", "contentCounts": counts,
            "action": "Check that the selected design page has a generated circuit or panel inside the work area and export that page again.",
        })
    elif page_kind == "schematic" and (not connection_lines or (vector_paths < 2 and connection_lines < 2)):
        hints.append({
            "code": "nearEmptyPage", "severity": "error" if not connection_lines and not allow_empty else "review",
            "contentCounts": counts,
            "action": "Confirm that this page should contain a schematic. In the source project, regenerate the circuit and run the native pin and connection audit.",
        })
    draft = []
    for phrase in thresholds["draftPhrases"]:
        for line in text_lines:
            draft.extend([phrase] * line.casefold().count(phrase.casefold()))
    widget, link, invalid_links = jumps(pdf, page, page_xrefs, names)
    issues = list(collision_codes)
    ratio = None
    if page_kind == "schematic" and (native_schematic or "minContentCoverageRatio" in thresholds):
        minimum = thresholds.get("minContentCoverageRatio", DEFAULT_MIN_CONTENT_COVERAGE)
        ratio = occupied_content_ratio(content, area)
        reasons = []
        if ratio < minimum:
            reasons.append("lowContentCoverage")
        if not vector_paths or not connection_lines or (not inspected and vector_paths < 4):
            reasons.append("insufficientVectorOrTextEvidence")
        if invalid_links and not (widget or link):
            reasons.append("onlyInvalidJumps")
        if reasons:
            issues.append("hollowSchematicPages")
            hints.append({
                "code": "hollowSchematicPages", "severity": "error", "reasons": reasons,
                "contentCoverageRatio": ratio, "minContentCoverageRatio": minimum, "contentCounts": counts,
                "action": "Restore the full native circuit and its cross-references, then re-export and check PDF coverage.",
            })
    if len(clipped) > thresholds["maximumLeftClipCount"]:
        issues.append("leftClip")
    if len(collision) > thresholds["maximumTextOverlapCount"]:
        issues.append("overlaps")
    if len(draft) > thresholds["maximumDraftHitCount"]:
        issues.append("draftHits")
    if strokes:
        issues.append("paths_width_gt_0.8pt")
    if margins and min(margins.values()) < thresholds["minimumMarginMm"]["dense" if dense else "normal"]:
        issues.append("margin")
    if center and any(abs(value) > thresholds["maxCenterOffsetMm"][axis] for axis, value in center.items()):
        issues.append("center")
        hints.append({
            "code": "offCenter", "severity": "error", "offsetMm": center,
            "suggestedShiftMm": {axis: -value for axis, value in center.items()},
            "action": "Recenter the complete source layout by the indicated shift. Keep relative pin and wire positions, regenerate, and verify again.",
        })
    if not bounds:
        issues.append("noDrawingContent")
    if page_kind == "schematic" and not connection_lines and not allow_empty:
        issues.append("nearEmptySchematic")
    out_of_frame = [hint for hint in hints if hint["code"] == "outOfFrame"]
    if any(hint["severity"] == "error" for hint in out_of_frame):
        issues.append("outOfFramePlacements")
    return {
        "page": page.number + 1, "frameSource": frame_source, "contentAreaPt": list(area),
        "leftClip": len(clipped), "leftClipTexts": clipped, "overlaps": len(collision),
        "overlapExamples": [{"texts": pair["texts"], "fraction": pair["fraction"]} for pair in collision[:30]],
        "draftHits": len(draft), "draftPhrases": draft,
        "marginsMm": margins, "centerOffsetMm": center, "dense": dense, "panel": panel,
        "strokeThresholdPt": thresholds["maximumPanelStrokePt"], "pathsOverStrokeThreshold": strokes,
        "paths_width_gt_0.8pt": standard_strokes,
        "widgetGoTo": widget, "linkGoTo": link, "invalidGoTo": invalid_links,
        "pageKind": page_kind, "issues": issues, "contentCoverageRatio": ratio,
        "outOfFrameItems": len(out_of_frame), "outOfFrameItemDetails": out_of_frame,
        "_repairHints": hints,
    }


def scan_pages(pdf, document, config, frame_spec, selected, dense, panels, references, native_schematics,
               allow_empty, render_dir):
    page_xrefs = {document.page_xref(index): index for index in range(len(document))}
    names = document.resolve_names()
    rows = []
    for number in selected:
        page = document[number-1]
        native = native_schematics is not None
        kind = ("schematic" if number in native_schematics else "reference") if native else classify_page(page.get_text())
        if number in references:
            kind = "reference"
        elif panels is not None and number in panels:
            kind = "panel"
        rows.append(page_metrics(pdf, page, config, frame_spec, page_xrefs, names,
                                dense=number in dense, page_kind=kind, allow_empty=allow_empty, native_schematic=native))
        if render_dir:
            page.get_pixmap(dpi=180).save(render_dir / f"page-{number:04d}.png")
    return rows


def scan_from_file(args):
    import pymupdf

    path, *options = args
    with pymupdf.open(path) as document:
        return scan_pages(pymupdf, document, *options)


def worker_count(value):
    if value == "auto":
        return None
    if not re.fullmatch(r"[1-9]\d*", value):
        raise argparse.ArgumentTypeError("Use auto or a positive integer.")
    return int(value)


def evaluate(pdf, document, policy, pages=None, dense=None, panels=None, *, jump_check=True, render_dir=None,
             workers=1, source=None, jump_pages=None, allow_empty=False, reference_pages=None, native_schematics=None,
             all_title_blocks=False):
    count = len(document)
    selected = set(range(1, count+1)) if pages is None else pages
    references = reference_pages or set()
    if not selected or any(n < 1 or n > count for n in selected | (dense or set()) | (panels or set()) | references):
        raise ValueError("Page selection is empty or outside the document")
    if native_schematics is not None and (not native_schematics <= selected
                                         or native_schematics & (references | (panels or set()))):
        raise ValueError("Native schematic indexes must identify selected pages outside the reference and panel sets")
    if jump_pages is not None and (not jump_pages or not jump_pages <= selected):
        raise ValueError("Select jump pages from the pages included in visual QA")
    config = policy["qa"]["visual"]
    for value in (config["minimumJumpCoverage"], config.get("textOverlapFraction", .05),
                  config.get("minContentCoverageRatio", DEFAULT_MIN_CONTENT_COVERAGE)):
        if type(value) not in (int, float) or not math.isfinite(value) or not 0 <= value <= 1:
            raise ValueError("Coverage and overlap fractions must be between 0 and 1")
    frame_spec = policy.get("drawingFrame", {}).get("innerBoxMm", {})
    ordered = sorted(selected)
    if render_dir:
        render_dir.mkdir(parents=True, exist_ok=True)
    automatic = min(8, os.cpu_count() or 1)
    # Keep shards large on big documents and use at most two workers for short documents.
    automatic = min(automatic, max(2, math.ceil(len(ordered) / 4)))
    maximum = min(len(ordered), workers if workers is not None else automatic)
    if source is None or maximum <= 1:
        rows = scan_pages(pdf, document, config, frame_spec, ordered, dense or set(), panels, references,
                          native_schematics, allow_empty, render_dir)
    else:
        # PyMuPDF documents are process-local and pages are read in contiguous shards.
        jobs = []
        for index in range(maximum):
            start, end = index * len(ordered) // maximum, (index + 1) * len(ordered) // maximum
            jobs.append((source, config, frame_spec, ordered[start:end], dense or set(), panels, references,
                         native_schematics, allow_empty, render_dir))
        with ProcessPoolExecutor(max_workers=min(maximum, 61) if os.name == "nt" else maximum) as pool:
            rows = [row for shard in pool.map(scan_from_file, jobs) for row in shard]
    scheme = config.get("jumpMode", "widget")
    if scheme not in {"widget", "widget-or-link"}:
        raise ValueError("jumpMode must be widget or widget-or-link")
    schematics = {row["page"] for row in rows if row["pageKind"] == "schematic"}
    eligible = schematics if native_schematics is not None or jump_pages is None else jump_pages
    jump_present = {row["page"]: bool(row["widgetGoTo"] or (scheme == "widget-or-link" and row["linkGoTo"]))
                    for row in rows if row["page"] in eligible}
    covered = sum(jump_present.values())
    rate = covered / len(eligible) if eligible else 0.0
    failures = Counter(issue for row in rows for issue in row["issues"])
    coverage_passed = not jump_check or bool(eligible) and rate >= config["minimumJumpCoverage"]
    repair_hints = []
    for row in rows:
        repair_hints.extend({"page": row["page"], **hint} for hint in row.pop("_repairHints"))
        if jump_check and row["page"] in eligible and row["invalidGoTo"]:
            failures["invalidClickableJump"] += 1
            repair_hints.append({"page": row["page"], "code": "invalidClickableJump", "severity": "error",
                                 "count": row["invalidGoTo"],
                                 "action": "Repair self-targeting or out-of-range GoTo actions and export the PDF again."})
        if jump_check and jump_present.get(row["page"]) is False:
            repair_hints.append({
                "page": row["page"], "code": "missingClickableJump",
                "severity": "review" if coverage_passed else "error", "mode": scheme,
                "widgetGoTo": row["widgetGoTo"], "linkGoTo": row["linkGoTo"],
                "action": "Regenerate this page's native cross-references, export interactive PDF with SimplifiedJump enabled, and test the destination.",
            })
    additional = sorted(set(range(1, count + 1)) - selected) if all_title_blocks else []
    for number in additional:
        page = document[number - 1]
        paper = page.rect * page.derotation_matrix
        drawings = page.get_drawings()
        # A native report may use a different plot frame and paper size from the designs.
        frame, _ = frame_box(pdf, paper, drawings, {})
        text, _ = spans(pdf, page)
        findings = title_and_label_collisions(text, paper, frame.y1, drawings, False, title_only=True)
        failures.update({hint["code"] for hint in findings})
        repair_hints.extend({"page": number, **hint} for hint in findings)
    return {
        "passed": not failures and coverage_passed, "pageCount": count, "pagesChecked": len(rows),
        "titleBlockPagesChecked": len(rows) + len(additional), "titleBlockOnlyPages": additional,
        "issues": dict(failures), "jumpCheckSkipped": not jump_check, "jumpCoverage": {
            "enabled": jump_check, "mode": scheme, "covered": covered, "eligible": len(eligible),
            "eligiblePages": sorted(eligible),
            "fraction": rate, "minimum": config["minimumJumpCoverage"], "passed": coverage_passed,
        }, "pages": rows, "repairHints": repair_hints,
        "hollowSchematicPages": [hint for hint in repair_hints if hint["code"] == "hollowSchematicPages"],
        "outOfFrameItems": sum(row["outOfFrameItems"] for row in rows),
        "outOfFrameItemDetails": [hint for hint in repair_hints if hint["code"] == "outOfFrame"],
        "repairHintCoordinates": {"unit": "mm", "origin": "unrotated-pdf-top-left", "boundsOrder": ["x0", "y0", "x1", "y1"]},
    }


def native_pdf_selection(path):
    document = json.loads(path.read_text(encoding="utf-8-sig"))
    result = document.get("result", document)
    deliverables = result.get("deliverables", result)
    rows = deliverables.get("designPages", [])
    types = {}
    for row in rows:
        number = row["pdfPageIndex"]
        if type(number) is not int or number < 1 or number in types:
            raise ValueError("Native designPages must have unique positive PDF page indexes")
        types[number] = row["type"]
    declared = deliverables.get("schematicPdfPageIndexes")
    if declared is None and not types:
        raise ValueError("Native PDF evidence must contain designPages or schematicPdfPageIndexes")
    if declared is not None and (not isinstance(declared, list)
                                 or any(type(number) is not int or number < 1 for number in declared)):
        raise ValueError("Invalid native schematic PDF indexes")
    if types:
        schematics = {number for number, kind in types.items() if kind in NATIVE_SCHEMATIC_TYPES}
        panels = {number for number, kind in types.items() if kind == "PanelLayout"}
        if declared is not None and schematics != set(declared):
            raise ValueError("schematicPdfPageIndexes disagrees with native design page types")
        return set(types), schematics, panels
    return None, set(declared), None


def main(argv=None):
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pdf", type=Path)
    parser.add_argument("--rules", type=Path, default=SKILL_ROOT / "rules/default-drawing-rules.json")
    parser.add_argument("--overrides", type=Path)
    parser.add_argument("--schematic-pages", type=pages_argument, help="One-based design pages to audit")
    native_input = parser.add_mutually_exclusive_group()
    native_input.add_argument("--native-audit", type=Path,
                              help="Native design page evidence. Title blocks are checked throughout the PDF.")
    native_input.add_argument("--native-schematic-pages", type=pages_argument, help="One-based PDF indexes of native schematic pages")
    parser.add_argument("--dense-pages", type=pages_argument)
    parser.add_argument("--panel-pages", type=pages_argument)
    parser.add_argument("--render-dir", type=Path)
    parser.add_argument("--workers", type=worker_count, default=None, metavar="auto|N")
    parser.add_argument("--no-jump-check", action="store_true")
    parser.add_argument("--jump-pages", type=pages_argument, help="One-based design pages expected to have cross-page jumps")
    parser.add_argument("--reference-pages", type=pages_argument, help="Cover, overview and report pages excluded from the schematic wire gate")
    parser.add_argument("--allow-empty-pages", action="store_true", help="Permit zero line candidates on schematic review pages")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args(argv)
    try:
        import pymupdf
    except ImportError:
        print("Install PyMuPDF with python -m pip install pymupdf", file=sys.stderr)
        return 1
    try:
        sources = {path.resolve() for path in (args.pdf, args.native_audit) if path is not None}
        if args.output and args.output.resolve() in sources:
            raise ValueError("The JSON output cannot replace the source PDF or native audit")
        overrides = args.overrides
        if overrides is None and Path("project-standard-overrides.json").is_file():
            overrides = Path("project-standard-overrides.json")
        selected, native_schematics, panels = args.schematic_pages, args.native_schematic_pages, args.panel_pages
        if args.native_audit:
            design, native_schematics, native_panels = native_pdf_selection(args.native_audit)
            if selected is None:
                selected = design
            elif design is not None and not selected <= design:
                raise ValueError("Select only pages in the native design list")
            if selected is not None:
                native_schematics &= selected
            if panels is None and native_panels is not None:
                panels = native_panels & selected
        source = args.pdf.resolve(strict=True)
        before = source.stat()
        with pymupdf.open(source) as document:
            report = evaluate(pymupdf, document, settings(args.rules, overrides), selected,
                              args.dense_pages, panels, jump_check=not args.no_jump_check,
                              render_dir=args.render_dir, workers=args.workers, source=source,
                              jump_pages=args.jump_pages, allow_empty=args.allow_empty_pages, reference_pages=args.reference_pages,
                              native_schematics=native_schematics, all_title_blocks=args.native_audit is not None)
        after = source.stat()
        if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns):
            raise ValueError("Source PDF changed during inspection. Use a stable copy.")
        result = json.dumps(report, ensure_ascii=False, indent=2) + "\n"
        if args.output:
            args.output.write_text(result, encoding="utf-8")
        else:
            print(result, end="")
    except (OSError, ValueError, TypeError, AttributeError, KeyError, RuntimeError) as error:
        print(str(error), file=sys.stderr)
        return 1
    return 0 if report["passed"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
