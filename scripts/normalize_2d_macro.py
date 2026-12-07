"""Check or normalize an EPLAN RT=6 window macro without starting EPLAN."""

from __future__ import annotations

import argparse
import json
import math
import ntpath
import os
from pathlib import Path
import re
import tempfile
import xml.etree.ElementTree as ET

if __package__:
    from ._common import configure_stdio
else:
    from _common import configure_stdio

PEN = {"A414": "0", "A415": "L", "A416": "0"}
POINT_FIELDS = {
    "O31": ("A531", "A532"),             # Line endpoints
    "O89": ("A1651", "A1652"),           # Rectangle corners
    "O91": ("A1651", "A1652"),           # Image corners
    "O30": ("A501",),                    # Text anchor
}
IMAGE_SUFFIX = re.compile(r"\.(?:bmp|gif|jpe?g|png|svg|tiff?|wmf|emf|ico)$", re.IGNORECASE)
PATH_MACRO = re.compile(r"^\$\(([^)]+)\)[/\\]+")
GEOMETRY = {*POINT_FIELDS, "O32", "O34"}


def tag(node: ET.Element) -> str:
    return node.tag.rsplit("}", 1)[-1]


def load(path: Path) -> ET.ElementTree:
    data = path.read_bytes()
    if re.search(rb"<!\s*(?:DOCTYPE|ENTITY)\b", data.replace(b"\0", b""), re.IGNORECASE):
        raise ValueError("Document type or entity declarations are unsupported in EPLAN macro XML")
    root = ET.fromstring(data)
    if tag(root) != "EplanPxfRoot" or root.get("Type", "WindowMacro") != "WindowMacro":
        raise ValueError("Expected an EPLAN PXF window macro")
    return ET.ElementTree(root)


def variants(tree: ET.ElementTree) -> list[ET.Element]:
    return [node for node in tree.getroot() if tag(node) == "MacroVariant" and node.get("MacroFuncType") == "6"]


def macro_box(node: ET.Element) -> bool:
    # A native O37 can be an ordinary device box. A702 is serialized for macro boxes.
    return (tag(node).casefold() == "macrobox" or
            any(node.get(key, "").casefold() == "macrobox" for key in ("Class", "Type", "ObjectType")) or
            (tag(node) == "O37" and "A702" in node.attrib))


def image_reference(node: ET.Element) -> str | None:
    if tag(node) == "O91":
        return node.get("A1671")
    if tag(node).casefold() in {"image", "graphicimage"}:
        return next((value for key, value in node.attrib.items()
                     if key.casefold() in {"src", "filename", "path"} or IMAGE_SUFFIX.search(value)), None)
    return None


def image_exists(value: str, folder: Path, image_root: Path | None) -> bool:
    match = PATH_MACRO.match(value)
    if match:
        key = match[1].upper()
        if key in {"TMP", "TEMP"}:
            folder = Path(tempfile.gettempdir())
        elif key in {"MD_IMG", "MD_IMAGES", "IMG", "IMAGES"} and image_root is not None:
            folder = image_root
        else:
            return False
        value = value[match.end():]
    if value.startswith(("\\\\", "//")) or value.lower().startswith("file:"):
        return False
    local = Path(value.replace("\\", "/"))
    if ntpath.isabs(value) and not local.is_absolute():
        return False
    return (folder / local).is_file() or (not local.is_absolute() and image_root is not None and
                                          (image_root / local).is_file())


def graphic(node: ET.Element) -> bool:
    return "A414" in node.attrib or tag(node) in GEOMETRY


def source_path(value: str) -> bool:
    return ntpath.isabs(value) or Path(value).is_absolute() or value.strip().lower().startswith("file:")


def check(tree: ET.ElementTree, directory: Path, image_root: Path | None = None) -> dict:
    views = variants(tree)
    nodes = [node for view in views for node in view.iter()]
    pen_nodes = [node for node in nodes if graphic(node)]
    inherited = sum(node.get("A414") == "L" for node in pen_nodes)
    non_normalized = sum(any(node.get(key) != value for key, value in PEN.items()) for node in pen_nodes)
    boxes = sum(macro_box(node) for node in nodes)
    paths = sum(source_path(node.get("SourceProject", "")) for node in tree.iter())
    missing = [Path(reference.replace("\\", "/")).name for node in nodes
               if (reference := image_reference(node)) and not image_exists(reference, directory, image_root)]
    issues = []
    for count, issue in (
            (not views, "missing-rt6"),
            (not any(tag(node) in GEOMETRY and not macro_box(node)
                     for node in nodes), "missing-geometry"),
            (inherited, "inherited-line-width"),
            (non_normalized, "non-normalized-pen"),
            (boxes, "macro-box"),
            (paths, "absolute-source-project"),
            (bool(missing), "missing-local-image")):
        if count:
            issues.append(issue)
    return {"passed": not issues, "rt6Variants": len(views), "graphics": len(pen_nodes),
            "inheritedStrokeCount": inherited, "nonNormalizedPens": non_normalized,
            "macroBoxes": boxes, "absoluteSourceProjects": paths, "missingLocalImages": missing, "issues": issues}


def normalize(tree: ET.ElementTree, directory: Path, image_root: Path | None) -> dict:
    changes = {"pens": 0, "sourceProjects": 0, "macroBoxes": 0, "missingImagesRemoved": 0}
    for node in tree.iter():
        if "SourceProject" in node.attrib and node.get("SourceProject"):
            node.set("SourceProject", "")
            changes["sourceProjects"] += 1
    for view in variants(tree):
        for parent in list(view.iter()):
            for node in list(parent):
                if macro_box(node):
                    parent.remove(node)
                    changes["macroBoxes"] += 1
                elif ((reference := image_reference(node)) and not image_exists(reference, directory, image_root)):
                    parent.remove(node)
                    changes["missingImagesRemoved"] += 1
        for node in view.iter():
            if graphic(node) and any(node.get(key) != value for key, value in PEN.items()):
                node.attrib.update(PEN)
                changes["pens"] += 1
    return changes


def numbers(value: str, length: int | None = None) -> tuple[float, ...]:
    parsed = tuple(float(part) for part in value.split("/"))
    if (length is not None and len(parsed) != length) or not all(map(math.isfinite, parsed)):
        raise ValueError("Invalid coordinates in the RT=6 template")
    return parsed


def encode(*values: float) -> str:
    return "/".join(format(0 if abs(value) < 1e-12 else value, ".15g") for value in values)


def arc_parameters(node: ET.Element) -> tuple[tuple[float, float], tuple[float, float], float, float, float]:
    center = numbers(node.get("A555", ""), 2)
    major = numbers(node.get("A556", ""), 2)
    factor = float(node.get("A557", "1"))
    start, end = (float(node.get(key, default)) for key, default in (("A553", "0"), ("A554", str(math.tau))))
    if not all(map(math.isfinite, (factor, start, end))) or factor <= 0 or math.hypot(*major) <= 0:
        raise ValueError("Invalid arc or circle in the RT=6 template")
    return center, major, factor, start, end


def arc_bounds(node: ET.Element) -> list[tuple[float, float]]:
    (cx, cy), (ax, ay), factor, start, end = arc_parameters(node)
    bx, by = -ay * factor, ax * factor
    sweep = (end - start) % math.tau if abs(end - start) < math.tau - 1e-9 else math.tau
    extrema = [math.atan2(bx, ax), math.atan2(by, ay)]
    extrema.extend(angle + math.pi for angle in extrema[:])
    return [(cx + ax * math.cos(a) + bx * math.sin(a), cy + ay * math.cos(a) + by * math.sin(a))
            for a in [start, end, *(angle for angle in extrema if (angle - start) % math.tau <= sweep)]]


def resize_arc(node: ET.Element, point, sx: float, sy: float) -> None:
    center, (vx, vy), factor, start, end = arc_parameters(node)
    ax, ay = vx * sx, vy * sy
    bx, by = -vy * factor * sx, vx * factor * sy
    xx, xy, yy = ax * ax + bx * bx, ax * ay + bx * by, ay * ay + by * by
    angle = math.atan2(2 * xy, xx - yy) / 2
    ux, uy = math.cos(angle), math.sin(angle)
    major = math.sqrt((xx + yy + math.hypot(xx - yy, 2 * xy)) / 2)
    minor = abs(ax * by - ay * bx) / major

    def remap(a: float) -> float:
        x, y = ax * math.cos(a) + bx * math.sin(a), ay * math.cos(a) + by * math.sin(a)
        return math.atan2((-uy * x + ux * y) / minor, (ux * x + uy * y) / major) % math.tau

    start, end = ((0.0, math.tau) if abs(end - start) >= math.tau - 1e-9 else (remap(start), remap(end)))
    node.attrib.update(A555=encode(*point(*center)), A556=encode(major * ux, major * uy),
                       A557=encode(minor / major), A553=encode(start), A554=encode(end))


def set_label(view: ET.Element, label: str, anchor: tuple[float, float], height: float) -> None:
    existing = next((node for node in view.iter() if tag(node) == "O30" and node.get("A511")), None)
    if existing is None:
        container = next((node for node in view if tag(node) == "O4"), view)
        existing = ET.SubElement(container, "O30", {
            "Build": container.get("Build", "0"), "A1": "30/" + str(next_id(view)),
            "A3": "0", "A13": "0", "A14": "0", "A404": container.get("A404", "1"),
            "A405": "64", "A406": "0", "A407": "0", "A411": "108", "A412": "L", "A413": "L",
            **PEN, "A501": encode(*anchor), "A503": "0", "A506": "0",
        })
        ET.SubElement(existing, "S54x505", {"A961": encode(height), "A962": "L", "A963": "0",
                                          "A964": "L", "A965": "0", "A966": "0"})
    existing.set("A511", "??_??@" + label + ";")


def next_id(view: ET.Element) -> int:
    ids = (node.get("A1", "").rsplit("/", 1)[-1] for node in view.iter())
    return max((int(value) for value in ids if value.isdecimal()), default=0) + 1


def polyline_points(node: ET.Element) -> list[tuple[float, float]]:
    raw = node.get("A621", "")
    points = [numbers(vertex, 2) for vertex in raw.split(";") if vertex]
    if len(points) < 2:
        raise ValueError("Invalid polyline in the RT=6 template")
    return points


def resize(tree: ET.ElementTree, width: float, height: float, label: str) -> list[dict]:
    if not all(math.isfinite(value) and value > 0 for value in (width, height)):
        raise ValueError("Width and height must be positive finite millimeters")
    if not label.strip() or any(char in label for char in ";\r\n"):
        raise ValueError("Supply a nonempty single-line label without EPLAN language delimiters")
    output = []
    for view in variants(tree):
        points = []
        for node in view.iter():
            kind = tag(node)
            if kind == "O32":
                points.extend(arc_bounds(node))
            elif kind == "O34":
                if any(float(value) != 0 for value in node.get("A622", "").split(";") if value):
                    raise ValueError("Curved native polylines need to be converted to line and arc primitives before deriving")
                points.extend(polyline_points(node))
            elif kind in {"O31", "O89", "O91"}:
                points.extend(numbers(node.get(key, ""), 2) for key in POINT_FIELDS[kind])
            elif kind.startswith("O") and graphic(node) and kind not in POINT_FIELDS:
                raise ValueError(f"Cannot safely derive dimensions for native graphic class {kind}")
        if not points:
            raise ValueError("Template needs measurable 2D geometry in every RT=6 variant")
        left = min(x for x, _ in points)
        bottom = min(y for _, y in points)
        old_width = max(x for x, _ in points) - left
        old_height = max(y for _, y in points) - bottom
        if min(old_width, old_height) < 1e-9:
            raise ValueError("Template outline must have a nonzero width and height")
        sx, sy = width / old_width, height / old_height

        def point(x, y):
            return left + (x - left) * sx, bottom + (y - bottom) * sy

        article_frames = {node.get("A1"): (node.get("A190"), node.get("A191"))
                          for node in view.iter() if tag(node) == "O17"}
        for node in view.iter():
            kind = tag(node)
            for key in POINT_FIELDS.get(kind, ()):
                node.set(key, encode(*point(*numbers(node.get(key, ""), 2))))
            if kind == "O32":
                resize_arc(node, point, sx, sy)
            elif kind == "O34":
                node.set("A621", ";".join(encode(*point(*vertex)) for vertex in polyline_points(node)))
            elif kind in {"O17", "O37"}:
                # Keep article-placement offsets and cached device bounds in the new units.
                keys = ("A190", "A191") if kind == "O17" else ("A1631", "A1632")
                source = article_frames.get(node.get("A683")) if kind == "O37" and node.get("A689") == "6" else None
                if source is None or any(value is None for value in source):
                    source = tuple(node.get(key) for key in keys)
                for key, cached, value in zip(keys, ("A1651", "A1652"), source):
                    if value is None:
                        continue
                    x, y = numbers(value, 2)
                    if max(abs(x), abs(y)) < 1e100:
                        scaled = encode(x * sx, y * sy)
                        node.set(key, scaled)
                        for child in node:
                            if tag(child) == "S89x5" and cached in child.attrib:
                                child.set(cached, scaled)
                if "A685" in node.attrib:
                    node.set("A685", encode(*point(*numbers(node.attrib["A685"], 2))))
            elif kind == "S54x505" and node.get("A961") not in {None, "L", ""}:
                node.set("A961", encode(float(node.attrib["A961"]) * min(sx, sy)))
        if "ReferencePoint" in view.attrib:
            x, y, z = numbers(view.attrib["ReferencePoint"], 3)
            view.set("ReferencePoint", encode(*point(x, y), z))
        if "SelectionArea" in view.attrib:
            # EPLAN reports the selection rectangle as the macro size when present.
            # Regenerate it from the resized geometry instead of carrying over template padding.
            view.set("SelectionArea", encode(left, bottom + height, left + width, bottom))
        set_label(view, label, point(left + old_width * 0.1, bottom + old_height * 0.1),
                  min(2.0, width / 12, height / 12))
        output.append({"variant": view.get("VariantId"), "sourceWidthMm": old_width,
                       "sourceHeightMm": old_height, "widthMm": width, "heightMm": height})
    return output


def write_clean(tree: ET.ElementTree, output: Path) -> None:
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".eplan-macro-", dir=output.parent) as temporary:
        candidate = Path(temporary) / output.name
        tree.write(candidate, encoding="utf-8", xml_declaration=True)
        os.replace(candidate, output)


def main(argv=None) -> int:
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--check", type=Path)
    mode.add_argument("--fix", type=Path)
    mode.add_argument("--from-template", type=Path)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--width", type=float)
    parser.add_argument("--height", type=float)
    parser.add_argument("--label")
    parser.add_argument("--image-root", type=Path, help="Resolve image references relative to this folder")
    args = parser.parse_args(argv)
    source = args.check or args.fix or args.from_template
    try:
        if not args.check and (args.output is None or args.output.suffix.lower() != ".ema" or
                               args.output.resolve() == source.resolve() or args.output.is_symlink()):
            raise ValueError("Supply a separate .ema output path")
        dimensions = (args.width, args.height, args.label)
        if args.from_template and any(value is None for value in dimensions):
            raise ValueError("--from-template requires --width, --height, and --label")
        if not args.from_template and any(value is not None for value in dimensions):
            raise ValueError("Dimensions and label apply to --from-template")
        tree = load(source)
        if args.check:
            result = check(tree, source.parent, args.image_root)
        else:
            changes = normalize(tree, source.parent, args.image_root)
            changes["dimensions"] = resize(tree, *dimensions) if args.from_template else []
            result = check(tree, args.output.parent, args.image_root)
            result["changes"] = changes
            if result["passed"]:
                write_clean(tree, args.output)
    except (OSError, ValueError, OverflowError, ET.ParseError) as error:
        result = {"passed": False, "issues": ["invalid-macro"], "errors": [str(error)]}
    print(json.dumps(result, ensure_ascii=False, indent=2))
    return 0 if result["passed"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
