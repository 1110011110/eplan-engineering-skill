"""Check native board extents and render nine named EPLAN bookmarks from a verified project PDF."""
import argparse
import json
from pathlib import Path, PureWindowsPath
import re
from tempfile import TemporaryDirectory
from xml.dom import minidom

PREVIEWS = (2, 10, 20, 50, 105, 150, 200, 600, 800)
PDFX = "http://ns.adobe.com/pdfx/1.3/"
DC = "http://purl.org/dc/elements/1.1/"
RDF = "http://www.w3.org/1999/02/22-rdf-syntax-ns#"


def public_project_id(value, project_name):
    path = PureWindowsPath(value)
    if path.stem.casefold() != project_name.casefold() or path.suffix.lower() not in {".edb", ".elk"}:
        raise ValueError("The EPLAN PDF project ID must identify the published reference project")
    return project_name + path.suffix.lower()


def public_pdf(source, destination, project_name, expected_author):
    """Redact the EPLAN project database path while preserving the native interactive PDF."""
    import pymupdf

    if source.resolve() == destination.resolve() or (destination.exists() and source.samefile(destination)):
        raise ValueError("Choose a public PDF path separate from the native source PDF")
    if destination.suffix.lower() != ".pdf":
        raise ValueError("The public PDF output requires a .pdf extension")
    destination.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=destination.parent) as stage:
        staged = Path(stage) / "public.pdf"
        with pymupdf.open(source) as doc:
            if doc.metadata.get("author") != expected_author:
                raise ValueError("The native PDF author differs from the public editor")
            kind, location = doc.xref_get_key(-1, "Info")
            if kind != "xref":
                raise ValueError("Missing native EPLAN PDF information dictionary")
            info = int(location.split()[0])
            kind, native_id = doc.xref_get_key(info, "ProjectId")
            if kind != "string":
                raise ValueError("Missing EPLAN project ID in PDF information")
            public_id = public_project_id(native_id, project_name)
            xmp = minidom.parseString(doc.get_xml_metadata())
            ids = xmp.getElementsByTagNameNS(PDFX, "ProjectId")
            if len(ids) != 1 or len(ids[0].childNodes) != 1 or ids[0].firstChild.nodeType != ids[0].TEXT_NODE:
                raise ValueError("Missing or ambiguous EPLAN project ID in the XMP packet")
            xmp_id = ids[0].firstChild
            if public_project_id(xmp_id.data, project_name) != public_id:
                raise ValueError("Inconsistent native project identifiers")
            authors = [item.firstChild.data for node in xmp.getElementsByTagNameNS(DC, "creator")
                       for item in node.getElementsByTagNameNS(RDF, "li") if item.firstChild]
            if authors != [expected_author]:
                raise ValueError("The XMP creator differs from the public editor")
            doc.xref_set_key(info, "ProjectId", pymupdf.get_pdf_str(public_id))
            xmp_id.data = public_id
            doc.set_xml_metadata("".join(node.toxml() for node in xmp.childNodes))
            # A full rewrite drops earlier revisions and unreachable metadata streams.
            doc.save(staged, garbage=1, no_new_id=True)
        staged.replace(destination)


def panel_check(result, spec):
    plan = spec["panelPages"][0]
    page = next(page for page in result["pages"] if page["page"] == plan["page"])
    panel, = page["panels"]
    low, high = panel["bounds"]
    devices = {device["id"]: device for device in spec["devices"]}
    prefix = plan["page"].split("/")[0] + "-"
    expected = {}
    for row in plan["placements"]:
        device = devices[row["deviceId"]]
        tag = device["tag"]
        expected[tag if tag.startswith("=") else prefix + tag] = row
    numbers = set()
    articles = page["articlePlacements"]
    if len(articles) != len(expected):
        raise ValueError("Native PANP count differs from the mounting schedule")
    for item in articles:
        tag = item["device"]["name"]
        placement = expected.pop(tag)
        a, b = item["bounds"]
        for axis, dimension in (("x", "widthMm"), ("y", "heightMm")):
            start, end = sorted((a[axis], b[axis]))
            if start < min(low[axis], high[axis]) - .01 or end > max(low[axis], high[axis]) + .01:
                raise ValueError(f"Native outline of {tag} extends outside the plate on {axis}")
            span = end - start
            expected_dim = placement[dimension]
            if axis == "x" and abs(span - expected_dim) > 1:
                raise ValueError(f"Native {dimension} of {tag} differs from the physical envelope")
            if axis == "y" and (span < expected_dim * .90 - 1 or span > expected_dim + 22):
                raise ValueError(f"Native {dimension} of {tag} differs from the physical envelope")
        number = int(item["legend"])
        if number < 1 or number in numbers:
            raise ValueError(f"Missing or repeated legend number for {tag}")
        numbers.add(number)
    return len(articles)


def render(pdf, output, dpi, *, expected_author=None):
    import pymupdf
    from PIL import Image

    output.mkdir(parents=True, exist_ok=True)
    with pymupdf.open(pdf) as document:
        if expected_author and document.metadata.get("author") != expected_author:
            raise ValueError("The PDF author differs from the reference project's public editor")
        toc = document.get_toc()
        pages = {}
        for level, title, target in toc:
            match = re.match(r"^(\d+)\s", title)
            if level != 4 or not match:
                continue
            number = int(match.group(1))
            if number in pages and pages[number] != target:
                raise ValueError(f"Ambiguous native bookmark /{number}")
            pages[number] = target
        for number in PREVIEWS:
            page = document[pages[number] - 1]
            pix = page.get_pixmap(dpi=dpi, colorspace=pymupdf.csRGB, alpha=False)
            image = Image.frombytes("RGB", (pix.width, pix.height), pix.samples)
            # Write a fresh RGB PNG with resolution only. Never transfer PDF or workstation metadata.
            image.save(output / f"page-{number:03d}.png", optimize=True, dpi=(dpi, dpi))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("verify_dir", type=Path)
    parser.add_argument("spec", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--dpi", type=int, default=180, choices=range(144, 181), metavar="144..180")
    parser.add_argument("--public-pdf", type=Path,
                        help="Write a separate shareable PDF with the local project database path removed")
    args = parser.parse_args()
    spec = json.loads(args.spec.read_text("utf-8-sig"))
    probe = json.loads((args.verify_dir / "probe-panel.json").read_text("utf-8-sig"))
    count = panel_check(probe["result"], spec)
    native_pdf = args.verify_dir / "project.pdf"
    editor = spec["project"]["titleBlock"]["editor"]
    render(native_pdf, args.output, args.dpi, expected_author=editor)
    if args.public_pdf is not None:
        reference_project = spec["panelPages"][0]["function"]
        public_pdf(native_pdf, args.public_pdf, reference_project, editor)
    print(f"Verified {count} native footprints inside the board; exported {len(PREVIEWS)} named PDF pages")


if __name__ == "__main__":
    main()
