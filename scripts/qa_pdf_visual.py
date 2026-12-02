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
        for x1, a, b in vertical:
            if x1-x0 < paper.width*.72 or max(abs(y0-a),abs(y1-b)) > 4:
                continue
            # Plot-frame verticals may stop one grid band short of the title-block separator.
            top = [(t,l,r) for t,l,r in horizontal if abs(t-y0) < 4]
            bottom = [(t,l,r) for t,l,r in horizontal if abs(t-y1) < 6 * POINTS_PER_MM]
            for t, left, right in top:
                for b, bottom_left, bottom_right in bottom:
                    if max(abs(x0-left), abs(x1-right), abs(x0-bottom_left), abs(x1-bottom_right)) < 4:
                        candidates.append(pdf.Rect(x0,t,x1,b))
    candidates = [r for r in candidates if r.width > .72 * paper.width and r.height > .72 * paper.height
                  and paper.contains(r)]
    return (min(candidates, key=lambda r: r.get_area()), "vector") if candidates else (paper, "paper")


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
                result.append({"texts": [label, next_label], "fraction": round(shared / smaller, 4)})
    return result


def jumps(pdf, page, page_xrefs, names):
    document = page.parent
    link_count = sum(link["kind"] in (pdf.LINK_GOTO, pdf.LINK_NAMED) and
                     (0 <= link.get("page", -1) < len(document) or link.get("name") in names)
                     for link in page.get_links())

    def has_destination(kind, action):
        if kind == "xref":
            action = document.xref_object(int(action.split()[0]))
        if not re.search(r"/S\s*/GoTo\b", action):
            return False
        target = re.search(r"/D\s*\[\s*(\d+)\s+\d+\s+R\b", action)
        if target:
            return int(target[1]) in page_xrefs
        named = re.search(r"/D\s*(?:/([^\s<>\[\]()]+)|\(([^()]*)\))", action)
        return bool(named and (named[1] or named[2]) in names)

    widgets = 0
    for widget in page.widgets():
        kind, action = document.xref_get_key(widget.xref, "A")
        trigger_kind, trigger = document.xref_get_key(widget.xref, "AA/U")
        widgets += has_destination(kind, action) or has_destination(trigger_kind, trigger)
    return widgets, link_count


def page_metrics(pdf, page, thresholds, frame_spec, page_xrefs, names, *, dense, panel):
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
    tolerance = .7
    text, text_lines = spans(pdf, page)
    inspected = []
    clipped = []
    for label, rect in text:
        if rect.y1 <= area.y0 + tolerance or rect.y0 >= area.y1 - tolerance:
            continue
        if rect.x0 < area.x0 - tolerance and (rect.x1 > area.x0 + tolerance
                                               or rect.x0 < paper.x0 - tolerance):
            clipped.append(label)
        if rect.x1 > area.x0 + tolerance and rect.x0 < area.x1 - tolerance:
            inspected.append((label, rect))

    content = [rect for _, rect in inspected]
    strokes = standard_strokes = 0
    for path in drawings:
        bbox = path["rect"]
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
    draft = []
    for phrase in thresholds["draftPhrases"]:
        for line in text_lines:
            draft.extend([phrase] * line.casefold().count(phrase.casefold()))
    widget, link = jumps(pdf, page, page_xrefs, names)
    issues = []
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
    if not bounds:
        issues.append("noDrawingContent")
    return {
        "page": page.number + 1, "frameSource": frame_source, "contentAreaPt": list(area),
        "leftClip": len(clipped), "leftClipTexts": clipped, "overlaps": len(collision),
        "overlapExamples": collision[:30], "draftHits": len(draft), "draftPhrases": draft,
        "marginsMm": margins, "centerOffsetMm": center, "dense": dense, "panel": panel,
        "strokeThresholdPt": thresholds["maximumPanelStrokePt"], "pathsOverStrokeThreshold": strokes,
        "paths_width_gt_0.8pt": standard_strokes,
        "widgetGoTo": widget, "linkGoTo": link, "issues": issues,
    }


def scan_pages(pdf, document, config, frame_spec, selected, dense, panels, render_dir):
    page_xrefs = {document.page_xref(index) for index in range(len(document))}
    names = document.resolve_names()
    rows = []
    for number in selected:
        page = document[number-1]
        panel = number in panels if panels is not None else bool(re.search(
            r"/(?:800|805)\b|安装板|柜门布置|mounting panel|cabinet door", page.get_text(), re.I))
        rows.append(page_metrics(pdf, page, config, frame_spec, page_xrefs, names,
                                dense=number in dense, panel=panel))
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
             workers=1, source=None):
    count = len(document)
    selected = set(range(1, count+1)) if pages is None else pages
    if not selected or any(n < 1 or n > count for n in selected | (dense or set()) | (panels or set())):
        raise ValueError("Page selection is empty or outside the document")
    config = policy["qa"]["visual"]
    for value in (config["minimumJumpCoverage"], config.get("textOverlapFraction", .05)):
        if not math.isfinite(value) or not 0 <= value <= 1:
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
        rows = scan_pages(pdf, document, config, frame_spec, ordered, dense or set(), panels, render_dir)
    else:
        # PyMuPDF documents are process-local and pages are read in contiguous shards.
        jobs = []
        for index in range(maximum):
            start, end = index * len(ordered) // maximum, (index + 1) * len(ordered) // maximum
            jobs.append((source, config, frame_spec, ordered[start:end], dense or set(), panels, render_dir))
        with ProcessPoolExecutor(max_workers=min(maximum, 61) if os.name == "nt" else maximum) as pool:
            rows = [row for shard in pool.map(scan_from_file, jobs) for row in shard]
    scheme = config.get("jumpMode", "widget")
    if scheme not in {"widget", "widget-or-link"}:
        raise ValueError("jumpMode must be widget or widget-or-link")
    covered = sum(bool(row["widgetGoTo"] or (scheme == "widget-or-link" and row["linkGoTo"]))
                  for row in rows)
    rate = covered / len(rows)
    failures = Counter(issue for row in rows for issue in row["issues"])
    coverage_passed = not jump_check or rate >= config["minimumJumpCoverage"]
    return {
        "passed": not failures and coverage_passed, "pageCount": count, "pagesChecked": len(rows),
        "issues": dict(failures), "jumpCoverage": {
            "enabled": jump_check, "mode": scheme, "covered": covered, "eligible": len(rows),
            "fraction": rate, "minimum": config["minimumJumpCoverage"], "passed": coverage_passed,
        }, "pages": rows,
    }


def main(argv=None):
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pdf", type=Path)
    parser.add_argument("--rules", type=Path, default=SKILL_ROOT / "rules/default-drawing-rules.json")
    parser.add_argument("--overrides", type=Path)
    parser.add_argument("--schematic-pages", type=pages_argument, help="One-based design pages to audit")
    parser.add_argument("--dense-pages", type=pages_argument)
    parser.add_argument("--panel-pages", type=pages_argument)
    parser.add_argument("--render-dir", type=Path)
    parser.add_argument("--workers", type=worker_count, default=None, metavar="auto|N")
    parser.add_argument("--no-jump-check", action="store_true")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args(argv)
    try:
        import pymupdf
    except ImportError:
        print("Install PyMuPDF with python -m pip install pymupdf", file=sys.stderr)
        return 1
    try:
        if args.output and args.output.resolve() == args.pdf.resolve():
            raise ValueError("The JSON output cannot replace the source PDF")
        overrides = args.overrides
        if overrides is None and Path("project-standard-overrides.json").is_file():
            overrides = Path("project-standard-overrides.json")
        source = args.pdf.resolve(strict=True)
        before = source.stat()
        with pymupdf.open(source) as document:
            report = evaluate(pymupdf, document, settings(args.rules, overrides), args.schematic_pages,
                              args.dense_pages, args.panel_pages, jump_check=not args.no_jump_check,
                              render_dir=args.render_dir, workers=args.workers, source=source)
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
