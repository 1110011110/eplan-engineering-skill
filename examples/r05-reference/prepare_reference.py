"""Build the LINE01 reference's original DXF and native RT=6 assets in a case directory."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
import shutil
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]


def panel_recipes(spec, catalog):
    devices = {device["id"]: device for device in spec["devices"]}
    profiles = {part["orderNumber"]: part["macroProfile"] for part in catalog["parts"]}
    recipes = {}
    for page in spec["panelPages"] + spec["doorPages"]:
        for placement in page["placements"]:
            device = devices[placement["deviceId"]]
            order = device["orderNumber"]
            profile = profiles[order]
            geometry = dict(profile, style="detailed", label=order, widthMm=placement["widthMm"],
                            heightMm=placement["heightMm"], variant=placement.get("macroVariant", 0))
            geometry.update(placement.get("outlineProfile", {}))
            if placement.get("positions"):
                geometry.update(category="terminal-strip", portCount=placement["positions"])
            part = device["partNumber"]
            suffix = "" if device["variant"] == "1" else "-" + device["variant"]
            name = part + suffix
            if name != Path(name).name:
                raise ValueError(f"Invalid article filename: {name}")
            variants = recipes.setdefault(name, {})
            variant = geometry["variant"]
            if variant in variants and variants[variant] != geometry:
                raise ValueError(f"Inconsistent dimensions or profile for {name}, variant {variant}")
            variants[variant] = geometry
    return recipes


def join_variants(files, destination):
    """Preserve each native variant's complete page and add its explicit directory entry."""
    tree = ET.parse(files[0])
    root = tree.getroot()
    directory = root.find("EplPxfDir")
    for file in files[1:]:
        other = ET.parse(file).getroot()
        directory.append(other.find("EplPxfDir/EplPxfDirEntry"))
        root.append(other.find("MacroVariant"))
    root.set("Name", destination.stem)
    tree.write(destination, encoding="utf-8", xml_declaration=True)


def verify_switch_anchors(spec, report):
    topology = next(page for page in spec["networkPages"] if page["page"].endswith("/105"))
    switch = next(item for item in topology["placements"] if item.get("id") == "switch")
    anchors = {item["port"]: item for item in report["switchPortAnchors"]}
    if set(anchors) != {link["sourcePort"] for link in topology["links"]} or len(anchors) != 8:
        raise ValueError("The switch macro and topology must describe the same eight Ethernet ports")
    for link in topology["links"]:
        anchor = anchors[link["sourcePort"]]
        if link["sourceVariant"] != {"left": 1, "right": 3}[anchor["side"]]:
            raise ValueError(f"Physical port {anchor['port']} faces the wrong connection point")
        for axis in ("x", "y"):
            if abs(switch[axis] + anchor[axis] - link["source" + axis.upper()]) > .001:
                raise ValueError(f"Physical port {anchor['port']} does not match its planned {axis} coordinate")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, help="Isolated directory containing the project specification")
    parser.add_argument("--seed", required=True, type=Path, help="Clean native seed .elk")
    parser.add_argument("--launcher", required=True, type=Path)
    parser.add_argument("--spec", type=Path, default=ROOT / "templates/project-spec.r05-reference.json")
    args = parser.parse_args()
    spec = json.loads(args.spec.read_text(encoding="utf-8-sig"))
    catalog = json.loads((ROOT / "catalog/verified-parts.json").read_text(encoding="utf-8-sig"))
    assets = args.directory.resolve() / "reference-assets"
    assets.mkdir(parents=True, exist_ok=True)
    local_spec = assets.parent / "project-spec.r05-reference.json"
    if args.spec.resolve() != local_spec:
        shutil.copyfile(args.spec, local_spec)
    subprocess.run([sys.executable, "-B", Path(__file__).with_name("generate_reference_assets.py"), assets], check=True)
    recipes = panel_recipes(spec, catalog)
    with TemporaryDirectory(dir=assets) as stage:
        stage = Path(stage)
        for name, variants in recipes.items():
            generated = []
            for variant, recipe in sorted(variants.items()):
                stem = f"{name}-{variant}"
                description = stage / (stem + ".json")
                description.write_text(json.dumps(recipe, ensure_ascii=False), encoding="utf-8")
                output = stage / (stem + ".ema")
                report = stage / (stem + "-report.json")
                subprocess.run([args.launcher.resolve(), "create-2d-macro", args.seed.resolve(),
                                description, output, report], check=True)
                if not json.loads(report.read_text(encoding="utf-8-sig"))["result"]["nativeReopenPassed"]:
                    raise RuntimeError(f"Macro reopen failed for {stem}")
                generated.append(output)
            destination = assets / (name + ".ema")
            if len(generated) == 1:
                generated[0].replace(destination)
            else:
                join_variants(generated, destination)
    recipe = Path(__file__).with_name("xb008-schematic.json")
    report = assets / "xb008-anchors.json"
    subprocess.run([args.launcher.resolve(), "create-2d-macro", args.seed.resolve(), recipe,
                    assets / "xb008-schematic.ema", report], check=True)
    verify_switch_anchors(spec, json.loads(report.read_text(encoding="utf-8-sig"))["result"])
    print(f"Generated {len(recipes)} panel and door article macros in {assets}")


if __name__ == "__main__":
    main()
