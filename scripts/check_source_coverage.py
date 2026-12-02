"""Verify native readback against an approved redraw or migration inventory.

A version-1 manifest contains sourcePages (unique source page IDs) and blocks.
Each block has id, sourcePage, and targetPages (full native page names).
Use kind driveAxis, ioStation, or valveGroup and requiredDeviceTags (full DTs)
for named functional units. Blocks sharing a target need distinct device
evidence. Mark intentional omissions with skipped: true and skipReason.
Use kind mechanicalDrawing for source drawings mapped to native overview
graphics (/1–/9) or a populated native door panel (/805).
Pending articles and properties may be listed in pendingArticles and
pendingProperties. They never waive evidence of a mapped function.
"""

from __future__ import annotations

import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path
import re

if __package__:
    from ._common import configure_stdio
else:
    from _common import configure_stdio


CIRCUIT_TYPES = {"Circuit", "CircuitSingleLine", "CircuitFluid", "Overview"}
TARGET_TYPES = CIRCUIT_TYPES | {"PanelLayout"}
IDENTIFIED_KINDS = {"driveaxis", "iostation", "valvegroup"}


def read_object(path):
    document = json.loads(path.read_text(encoding="utf-8-sig"))
    if not isinstance(document, dict):
        raise ValueError(f"Expected a JSON object in {path.name}")
    return document


def text_key(value):
    return value.strip().casefold() if isinstance(value, str) else ""


def string_array(value, label, *, empty=False):
    if (not isinstance(value, list) or (not value and not empty)
            or any(not text_key(item) for item in value)
            or len({text_key(item) for item in value}) != len(value)):
        raise ValueError(f"{label} must be an array of unique, nonempty strings")
    return value


def actual_device(device):
    return (text_key(device.get("name")) and device.get("placed") is not False
            and not device.get("template") and device.get("symbol") not in {"PAN", "PANP"}
            and text_key(device.get("category")) not in {"connectiondefinitionpoint", "terminalstrip", "plugstrip"})


def read_native_pages(inspect):
    native = inspect.get("result")
    if not isinstance(native, dict) or not isinstance(native.get("pages"), list) or not isinstance(native.get("connections"), list):
        raise ValueError("inspect.json must contain native result.pages and result.connections arrays")
    pages = {}
    for row in native["pages"]:
        if not isinstance(row, dict) or not isinstance(row.get("devices"), list):
            raise ValueError("Native page readback must include its devices array")
        key = text_key(row.get("page"))
        if not key or key in pages:
            raise ValueError("Native page readback contains a blank or repeated page name")
        if any(not isinstance(device, dict) for device in row["devices"]):
            raise ValueError(f"Invalid device readback on {row['page']}")
        devices = row["devices"]
        panel_devices = []
        if row.get("type") == "PanelLayout":
            if any(item.get("symbol") == "PAN" and item.get("placed") is not False for item in devices):
                panel_devices = [item for item in devices if item.get("symbol") == "PANP" and
                                 item.get("placed") is not False and not item.get("template") and
                                 text_key(item.get("name")) and
                                 (item.get("articlePartNr") or item.get("articleReferences"))]
            devices = panel_devices
        else:
            devices = [item for item in devices if actual_device(item)]
        pages[key] = {
            "page": row["page"], "type": row.get("type"), "nativeDeviceCount": len(devices),
            "drawingPlacementCount": row.get("drawingPlacementCount"),
            "nativeConnectionCount": 0, "deviceTags": {text_key(item["name"]) for item in devices},
            "connectedDeviceTags": set(),
        }

    connected_tags = defaultdict(set)
    for index, wire in enumerate(native["connections"]):
        if not isinstance(wire, dict):
            raise ValueError("Native connection readback must contain objects")
        source, target = wire.get("source"), wire.get("target")
        if not isinstance(source, dict) or not isinstance(target, dict):
            continue  # A saved connection with an open endpoint cannot prove a completed circuit.
        endpoints = {text_key(endpoint.get("page")) for endpoint in (source, target)}
        if not all(page in pages and pages[page]["type"] in CIRCUIT_TYPES for page in endpoints):
            continue
        for page in endpoints:
            pages[page]["nativeConnectionCount"] += 1
        for endpoint in (source, target):
            tag = text_key(endpoint.get("name"))
            page = pages[text_key(endpoint["page"])]
            # EPLAN connection endpoints may append the native connection-point
            # designation to the device DT. Accept the parent only if it is placed
            # on this same page and independently present in native readback.
            for device_tag in {tag, tag.partition(":")[0]} & page["deviceTags"]:
                connected_tags[device_tag].add(index)
                page["connectedDeviceTags"].add(device_tag)

    for page in pages.values():
        if page["type"] == "PanelLayout":
            # A native PANP represents the same full DT as the circuit. Wires are saved on the circuit sheets.
            page["connectedDeviceTags"] = {tag for tag in page["deviceTags"] if connected_tags[tag]}
            page["nativeConnectionCount"] = len(set().union(*(connected_tags[tag] for tag in page["connectedDeviceTags"])))
            page["connectionEvidence"] = "schematicConnectionsOfPlacedDevices"
        else:
            page["connectionEvidence"] = "nativePageEndpoints"
    return pages


def mechanical_drawing_failure(page):
    page_number = re.search(r"/([0-9]+)$", page["page"])
    number = int(page_number.group(1)) if page_number else 0
    if not ((1 <= number <= 9 and page["type"] == "Graphics")
            or (number == 805 and page["type"] == "PanelLayout" and page["nativeDeviceCount"])):
        return "Map the mechanical drawing to a native overview Graphics page or a populated /805 PanelLayout."
    count = page["drawingPlacementCount"]
    if type(count) is not int or count < 3:
        return "Generate the actual native drawing geometry and rerun inspect."
    return None


def evaluate(manifest, inspect):
    if type(manifest.get("schemaVersion")) is not int or manifest["schemaVersion"] != 1:
        raise ValueError("source-manifest.json requires schemaVersion 1")
    inventory = string_array(manifest.get("sourcePages"), "sourcePages")
    entries = manifest.get("blocks")
    if not isinstance(entries, list) or not entries or any(not isinstance(block, dict) for block in entries):
        raise ValueError("source-manifest.json requires a nonempty blocks array of objects")
    page_names = {text_key(page): page for page in inventory}
    pages = read_native_pages(inspect)
    identifiers = set()
    seen_sources = set()
    repair_hints = []
    checked = []
    page_use = Counter()
    tag_use = Counter()
    for block in entries:
        ident, source = text_key(block.get("id")), text_key(block.get("sourcePage"))
        if not ident or ident in identifiers or source not in page_names:
            raise ValueError("Each block needs a unique id and a sourcePage from the sourcePages inventory")
        identifiers.add(ident)
        seen_sources.add(source)
        skipped = block.get("skipped", False)
        if type(skipped) is not bool:
            raise ValueError(f"Block {block['id']} has an invalid skipped flag")
        if skipped:
            if not text_key(block.get("skipReason")):
                raise ValueError(f"Skipped block {block['id']} needs an approved skipReason")
            checked.append((block, [], [], True))
            continue
        targets = string_array(block.get("targetPages", []), f"{block['id']}.targetPages", empty=True)
        tags = string_array(block.get("requiredDeviceTags", []), f"{block['id']}.requiredDeviceTags", empty=True)
        targets, tags = [text_key(page) for page in targets], [text_key(tag) for tag in tags]
        page_use.update(targets)
        tag_use.update((page, tag) for page in targets for tag in tags)
        checked.append((block, targets, tags, False))

    def hint(code, action, **details):
        repair_hints.append({"code": code, "severity": "error", "action": action, **details})

    for page in inventory:
        if text_key(page) not in seen_sources:
            hint("unmappedSourcePage", "Inventory all functional blocks from this source page.", sourcePage=page)
    if manifest.get("unresolvedItems"):
        hint("unresolvedMigrationScope", "Close structural gaps. List attribute-only gaps in pendingArticles or pendingProperties.")

    mappings = []
    for block, targets, tags, skipped in checked:
        identity = {"blockId": block["id"], "sourcePage": block["sourcePage"], "kind": block.get("kind")}
        if skipped:
            mappings.append({**identity, "status": "skipped", "skipReason": block["skipReason"], "pages": []})
            continue
        before = len(repair_hints)
        evidence = []
        if block.get("unresolvedItems"):
            hint("unresolvedBlock", "Complete this functional block and record property-only gaps separately.", **identity)
        if not targets:
            hint("unmappedFunctionBlock", "Map this block to its actual native design pages.", **identity)
        if text_key(block.get("kind")) in IDENTIFIED_KINDS and not tags:
            hint("missingBlockIdentity", "List the full native device tags that identify this functional block.", **identity)
        found_tags = set()
        wired_tags = set()
        for target, original in zip(targets, block.get("targetPages", [])):
            row = pages.get(target)
            if row is None:
                hint("missingNativePage", "Generate this native design page or correct the full target page name.",
                     **identity, targetPage=original)
                continue
            evidence.append({key: value for key, value in row.items() if key not in {"deviceTags", "connectedDeviceTags"}})
            if text_key(block.get("kind")) == "mechanicaldrawing":
                failure = mechanical_drawing_failure(row)
                if failure:
                    hint("missingNativeMechanicalDrawing", failure, **identity, targetPage=row["page"])
                else:
                    evidence[-1]["connectionEvidence"] = "nativeDrawingGeometry"
                found_tags.update(row["deviceTags"])
                wired_tags.update(row["connectedDeviceTags"])
                continue
            if row["type"] not in TARGET_TYPES:
                hint("invalidNativePageType", "Recreate this target as a native Circuit, Overview or PanelLayout page.",
                     **identity, targetPage=row["page"], actualType=row["type"])
                continue
            if not row["nativeDeviceCount"] or not row["nativeConnectionCount"]:
                hint("emptyNativeFunctionBlock", "Populate the native page with the actual devices and saved connections.",
                     **identity, targetPage=row["page"], nativeDeviceCount=row["nativeDeviceCount"],
                     nativeConnectionCount=row["nativeConnectionCount"])
            found_tags.update(row["deviceTags"])
            wired_tags.update(row["connectedDeviceTags"])
            if page_use[target] > 1 and not any(tag in row["deviceTags"] and tag_use[target, tag] == 1 for tag in tags):
                hint("sharedPageWithoutBlockEvidence", "Identify a distinct native device for this block on the shared page.",
                     **identity, targetPage=row["page"])
        for tag, original in zip(tags, block.get("requiredDeviceTags", [])):
            if tag not in found_tags:
                hint("missingNativeBlockDevice", "Place the source function's device on one of this block's native pages.",
                     **identity, deviceTag=original)
        if tags and set(tags) <= found_tags and not wired_tags.intersection(tags):
            hint("disconnectedNativeBlock", "Wire the identified block devices to actual endpoints on the mapped pages.", **identity)
        mappings.append({**identity, "status": "covered" if len(repair_hints) == before else "failed", "pages": evidence})

    counts = Counter(row["status"] for row in mappings)
    active = counts["covered"] + counts["failed"]
    if not active:
        hint("emptyMigrationScope", "Inventory at least one non-skipped functional block for the redraw.")
    return {
        "passed": not repair_hints,
        "sourcePageCount": len(inventory),
        "requiredBlocks": active,
        "coveredBlocks": counts["covered"],
        "skippedBlocks": counts["skipped"],
        "coverageRatio": counts["covered"] / active if active else 0,
        "blocks": mappings,
        "repairHints": repair_hints,
    }


def check(source_manifest, inspect):
    try:
        return evaluate(read_object(source_manifest), read_object(inspect))
    except (OSError, ValueError) as exc:
        return {"passed": False, "coverageRatio": 0, "repairHints": [{
            "code": "invalidCoverageEvidence", "severity": "error", "detail": str(exc),
            "action": "Supply a valid version-1 source inventory and the native verify-all inspect.json.",
        }]}


def main(argv=None):
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-manifest", type=Path, required=True)
    parser.add_argument("--inspect", type=Path, required=True)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args(argv)
    if args.output and args.output.resolve() in {args.source_manifest.resolve(), args.inspect.resolve()}:
        parser.error("--output must differ from the source manifest and native readback")
    report = check(args.source_manifest, args.inspect)
    document = json.dumps(report, indent=2, ensure_ascii=False)
    if args.output:
        args.output.write_text(document + "\n", encoding="utf-8")
    else:
        print(document)
    return 0 if report["passed"] else 2


if __name__ == "__main__":
    raise SystemExit(main())
