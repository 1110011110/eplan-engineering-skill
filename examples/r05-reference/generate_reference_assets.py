"""Generate the two synthetic DXF assets referenced by the R05 project specification."""

import argparse
from pathlib import Path


def rectangle(left, bottom, right, top):
    points = ((left, bottom), (right, bottom), (right, top), (left, top))
    return [
        ("LINE", ((10, x1), (20, y1), (11, x2), (21, y2)))
        for (x1, y1), (x2, y2) in zip(points, points[1:] + points[:1])
    ]


def circle(x, y, radius):
    return "CIRCLE", ((10, x), (20, y), (40, radius))


def write_dxf(path, entities):
    rows = [(0, "SECTION"), (2, "ENTITIES")]
    for kind, fields in entities:
        rows.extend(((0, kind), (8, 0), *fields))
    rows.extend(((0, "ENDSEC"), (0, "EOF")))
    content = "".join(f"{code}\n{value}\n" for code, value in rows).encode("ascii")
    try:
        with path.open("xb") as handle:
            handle.write(content)
    except FileExistsError:
        if path.read_bytes() != content:
            raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    output = parser.parse_args().directory
    output.mkdir(parents=True, exist_ok=True)
    layout = [
        *rectangle(0, 0, 3000, 1750),
        *rectangle(540, 240, 1580, 1480),
        *rectangle(110, 700, 2650, 1020),
        *rectangle(1810, 230, 2220, 610),
        *rectangle(2300, 230, 2550, 500),
        *rectangle(2300, 1210, 2550, 1460),
        circle(1080, 860, 210),
    ]
    door = [
        *rectangle(160, 311.5, 424, 500.5),
        circle(238, 205, 11.25),
        circle(348, 205, 11.25),
    ]
    write_dxf(output / "mechanical-layout.dxf", layout)
    write_dxf(output / "door-cutouts.dxf", door)


if __name__ == "__main__":
    main()
