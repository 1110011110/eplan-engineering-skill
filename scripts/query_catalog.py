"""Query EPLAN parts, public starter selections, or native symbol pin evidence."""

from __future__ import annotations

import argparse
from copy import deepcopy
import json
import math
from pathlib import Path
import re
import sys

if __package__:
    from ._common import SKILL_ROOT, configure_stdio
    from .partscheck_match import BRAND_CODES, normalize_brand, write_report
else:
    from _common import SKILL_ROOT, configure_stdio
    from partscheck_match import BRAND_CODES, normalize_brand, write_report


DEFAULT_CATALOG = SKILL_ROOT / "catalog/verified-parts.json"
STARTER_BOM = DEFAULT_CATALOG.with_name("starter-bom.json")
SYMBOL_CHEATSHEET = DEFAULT_CATALOG.with_name("symbol-pin-cheatsheet.json")
BRAND_PRESETS = DEFAULT_CATALOG.with_name("brand-pinout-presets.json")
LOCAL_CATALOG = "project-parts.local.json"

_DECIMAL_COMMA = re.compile(r"(?<=\d),(?=\d)")
_TOKEN_SEPARATORS = re.compile(r"[,\s/_-]+")
_CATEGORY_ALIASES = {
    "psu": {"psu", "power-supply", "powersupply"},
    "power-supply": {"psu", "power-supply", "powersupply"},
    "servo": {"servo", "servo-drive", "servodrive"},
    "servo-drive": {"servo", "servo-drive", "servodrive"},
    "io": {"io", "io-module", "remote-io"},
    "io-module": {"io", "io-module", "remote-io"},
    "remote-io": {"io", "io-module", "remote-io"},
    "safety": {"safety", "safety-relay"},
    "safety-relay": {"safety", "safety-relay"},
    "valve": {"valve", "solenoid", "valve-terminal"},
    "solenoid": {"valve", "solenoid", "valve-terminal"},
    "valve-terminal": {"valve", "solenoid", "valve-terminal"},
    "switch": {"switch", "network", "ethernet-switch"},
    "network": {"switch", "network", "ethernet-switch"},
}


def brand_key(value):
    name = value.strip().upper()
    return normalize_brand(name, BRAND_CODES) or name


def _normalize_token(value):
    text = _DECIMAL_COMMA.sub(".", str(value or "").casefold())
    return _TOKEN_SEPARATORS.sub("", text)


def _category_matches(actual: str, requested: str) -> bool:
    if not requested:
        return True
    req = requested.strip().casefold()
    act = (actual or "").strip().casefold()
    if act == req:
        return True
    return act in _CATEGORY_ALIASES.get(req, set())


def macro_category(row):
    profile = row.get("macroProfile")
    return str(profile.get("category", "")).casefold() if isinstance(profile, dict) else ""


def part_key(row):
    order = row.get("orderNumber")
    brand = row.get("brand")
    if not isinstance(order, str) or not order.strip() or not isinstance(brand, str) or not brand.strip():
        raise ValueError("Catalog rows need orderNumber and brand")
    return brand_key(brand), order.strip().upper()


def read_collections(path, *names):
    value = json.loads(path.read_text(encoding="utf-8-sig"))
    if not isinstance(value, dict) or value.get("schemaVersion") != 1:
        raise ValueError(f"Expected catalog schema version 1 in {path}")
    for name in names:
        rows = value.get(name)
        if not isinstance(rows, list) or not all(isinstance(row, dict) for row in rows):
            raise ValueError(f"Expected {name} to contain an array of objects in {path}")
    return value


def read_catalog(path):
    return read_collections(path, "parts")["parts"]


def merge_record(base, overrides):
    merged = deepcopy(base)
    for key, value in overrides.items():
        if isinstance(value, dict) and isinstance(merged.get(key), dict):
            merged[key] = merge_record(merged[key], value)
        else:
            merged[key] = deepcopy(value)
    return merged


def validated_row(row):
    brand, order = part_key(row)
    dims = row.get("dimensionsMm")
    if dims is not None and (not isinstance(dims, dict) or any(
            key not in {"width", "height", "depth"} or
            (value is not None and (type(value) not in (float, int) or not math.isfinite(value) or value <= 0))
            for key, value in dims.items())):
        raise ValueError(f"Invalid millimeter dimensions for {brand} {order}")
    if not isinstance(row.get("pins", {}), dict) or not isinstance(row.get("wireMap", {}), dict):
        raise ValueError(f"Invalid pins or wireMap for {brand} {order}")
    if "exact" in row and type(row["exact"]) is not bool:
        raise ValueError(f"exact must be a boolean for {brand} {order}")
    if row.get("verified2d") is not None and type(row["verified2d"]) is not bool:
        raise ValueError(f"verified2d must be boolean or null for {brand} {order}")
    return {**row, "brand": brand}


def load_catalog(path=DEFAULT_CATALOG, project=None):
    rows = {}
    for is_local, filename in [(False, path), (True, project)]:
        if filename is None:
            continue
        seen = set()
        for row in read_catalog(filename):
            key = part_key(row)
            if key in seen:
                raise ValueError(f"Duplicate catalog identity in {filename}: {' '.join(key)}")
            seen.add(key)
            merged = merge_record(rows.get(key, {}), row)
            merged["catalogScope"] = "project" if is_local else "shared"
            rows[key] = validated_row(merged)
    return rows


def find_part(rows, order_number, brand=""):
    number = order_number.strip().upper()
    if brand:
        candidates = [rows.get((brand_key(brand), number))]
    else:
        candidates = [row for key, row in rows.items() if key[1] == number]
    exact = [row for row in candidates if row and row.get("exact") is True]
    return deepcopy(exact[0]) if len(exact) == 1 else None


def matches(value, requested):
    return requested is None or value.casefold() == requested.strip().casefold()


def starter_bom(role):
    guide = read_collections(STARTER_BOM, "items", "cableReferences")
    public = load_catalog(DEFAULT_CATALOG)
    items = []
    for item in guide["items"]:
        if not matches(item["role"], role):
            continue
        part = find_part(public, item["orderNumber"], item["brand"])
        if (not part or (item["brand"], item["orderNumber"]) != (part["brand"], part["orderNumber"])
                or item["catalogKey"] != f"{part['brand']}.{part['orderNumber']}"):
            raise ValueError(f"Unverified starter catalog identity: {item['catalogKey']}")
        dimensions = part.get("dimensionsMm") or {}
        if any(dimensions.get(axis) is None for axis in ("width", "height", "depth")):
            raise ValueError(f"Incomplete starter dimensions: {item['catalogKey']}")
        del part["catalogScope"]
        items.append({**item, "verifiedPart": part})
    cables = [row for row in guide["cableReferences"] if matches(row["role"], role)]
    return {**guide, "items": items, "cableReferences": cables}


def symbol_cheatsheet(symbol, library):
    guide = read_collections(SYMBOL_CHEATSHEET, "symbols", "unresolvedMentions")
    symbols = [row for row in guide["symbols"]
               if matches(row["symbol"], symbol) and matches(row["library"], library)]
    mentions = []
    for row in guide["unresolvedMentions"]:
        names = [name for name in row["symbols"] if matches(name, symbol)]
        if names and matches(row.get("library") or "", library):
            mentions.append({**row, "symbols": names})
    return {**guide, "symbols": symbols, "unresolvedMentions": mentions}


def load_presets(path=BRAND_PRESETS):
    """Load public brand pinout presets from catalog/brand-pinout-presets.json."""
    return read_collections(path, "presets")["presets"]


def find_preset(order_number="", brand="", family="", presets=None):
    """Find a unique pinout preset by exact orderNumber (preferred) or family."""
    rows = load_presets() if presets is None else presets
    wanted_brand = brand_key(brand) if brand else ""
    order_token = _normalize_token(order_number)
    if order_token:
        exact = [
            row for row in rows
            if row.get("orderNumber") and _normalize_token(row["orderNumber"]) == order_token
            and (not wanted_brand or brand_key(row["brand"]) == wanted_brand)
        ]
        if len(exact) == 1:
            return deepcopy(exact[0])
    family_token = _normalize_token(family)
    if family_token:
        fam_matches = [
            row for row in rows
            if _normalize_token(row.get("family", "")) == family_token
            and (not wanted_brand or brand_key(row["brand"]) == wanted_brand)
        ]
        if len(fam_matches) == 1:
            return deepcopy(fam_matches[0])
    return None


def filter_presets(presets, *, order_numbers=(), brand=None, category=None, family=None,
                   preset_id=None, exact_only=False, compact=False):
    order_tokens = {_normalize_token(value) for value in order_numbers if _normalize_token(value)}
    wanted_brand = brand_key(brand) if brand else ""
    family_raw = family.strip().casefold() if family else ""
    family_token = _normalize_token(family) if family else ""
    wanted_id = preset_id.strip().casefold() if preset_id else ""
    matched = []
    for row in presets:
        if exact_only and row.get("exact") is not True:
            continue
        if wanted_id and str(row.get("id", "")).casefold() != wanted_id:
            continue
        if wanted_brand and brand_key(str(row.get("brand", ""))) != wanted_brand:
            continue
        if category and not _category_matches(str(row.get("category", "")), category):
            continue
        if family_raw:
            haystack = " ".join(str(row.get(k) or "") for k in ("family", "name", "id"))
            if family_raw not in haystack.casefold() and family_token not in _normalize_token(haystack):
                continue
        if order_tokens:
            candidates = {
                _normalize_token(row.get("orderNumber") or ""),
                _normalize_token(row.get("id") or ""),
                _normalize_token(row.get("family") or ""),
            } - {""}
            if not (order_tokens & candidates):
                continue
        matched.append(deepcopy(row))
    if compact:
        fields = ("id", "brand", "brandName", "family", "name", "orderNumber", "category", "exact")
        matched = [{key: row[key] for key in fields if key in row} for row in matched]
    return matched


def query_presets(args):
    doc = read_collections(BRAND_PRESETS, "presets")
    matched = filter_presets(
        doc["presets"],
        order_numbers=args.order_number,
        brand=args.brand,
        category=args.category,
        family=args.family,
        preset_id=args.preset_id,
        exact_only=args.exact_only,
        compact=args.list,
    )
    return {"schemaVersion": 1, "notes": doc.get("notes", ""), "presets": matched}


def query_parts(args, project):
    rows = load_catalog(args.catalog or DEFAULT_CATALOG, project)
    orders = {value.strip().upper() for value in args.order_number}
    category = args.category.strip().casefold() if args.category else ""
    parts = [deepcopy(row) for (brand, order), row in sorted(rows.items())
             if (not orders or order in orders)
             and (not args.brand or brand == brand_key(args.brand))
             and (not category or category in {row.get("category", "").casefold(), macro_category(row)})]
    presets_all = load_presets() if BRAND_PRESETS.is_file() else []
    if presets_all and not args.list:
        preset_by_key = {
            (brand_key(row["brand"]), _normalize_token(row["orderNumber"])): row
            for row in presets_all if row.get("orderNumber")
        }
        for part in parts:
            preset = preset_by_key.get((brand_key(part["brand"]), _normalize_token(part["orderNumber"])))
            if preset:
                part["pinoutPreset"] = {
                    "id": preset["id"],
                    "family": preset["family"],
                    "pinGroups": deepcopy(preset["pinGroups"]),
                    "evidence": deepcopy(preset["evidence"]),
                }
    if args.list:
        fields = ("orderNumber", "brand", "category", "name", "exact", "catalogScope")
        parts = [{key: row[key] for key in fields if key in row} for row in parts]
    matched_presets = filter_presets(
        presets_all,
        order_numbers=args.order_number,
        brand=args.brand,
        category=args.category,
        compact=args.list,
    ) if presets_all else []
    return {"schemaVersion": 1, "parts": parts, "presets": matched_presets}


def main(argv=None):
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    modes = parser.add_mutually_exclusive_group()
    modes.add_argument("--starter-bom", action="store_true", help="Show public candidates with verified part records")
    modes.add_argument("--symbol-cheatsheet", action="store_true", help="Show native symbol variants and pin evidence")
    modes.add_argument("--presets", "--pinout-presets", action="store_true",
                       help="Show verified brand pinout presets from brand-pinout-presets.json")
    parser.add_argument("--role", help="Filter starter parts and cable references by role")
    parser.add_argument("--symbol", help="Filter the cheatsheet by exact symbol name")
    parser.add_argument("--library", help="Filter the cheatsheet by library")
    parser.add_argument("--family", help="Filter brand pinout presets by product family or series")
    parser.add_argument("--preset-id", help="Filter brand pinout presets by exact preset id")
    parser.add_argument("--exact-only", action="store_true", help="Return only exact-SKU brand pinout presets")
    parser.add_argument("--order-number", "--model", action="append", default=[])
    parser.add_argument("--brand")
    parser.add_argument("--category", help="Catalog category or macro profile category")
    # Keep the original --list abbreviations after introducing --library.
    parser.add_argument("--list", "--li", "--l", action="store_true", help="Print a compact JSON list of matching identities")
    parser.add_argument("--catalog", type=Path)
    parser.add_argument("--overrides", type=Path)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args(argv)
    if args.role is not None and not args.starter_bom:
        parser.error("--role requires --starter-bom")
    if (args.symbol is not None or args.library is not None) and not args.symbol_cheatsheet:
        parser.error("--symbol and --library require --symbol-cheatsheet")
    if (args.family is not None or args.preset_id is not None or args.exact_only) and not args.presets:
        parser.error("--family, --preset-id, and --exact-only require --presets")
    if (args.starter_bom or args.symbol_cheatsheet) and any((
            args.order_number, args.brand, args.category, args.list, args.catalog, args.overrides)):
        parser.error("Part lookup options apply only to the default catalog query")
    if args.presets and any((args.catalog, args.overrides)):
        parser.error("--catalog and --overrides apply only to the default catalog query")
    try:
        project = args.overrides or (Path(LOCAL_CATALOG) if Path(LOCAL_CATALOG).is_file() else None)
        inputs = (args.catalog, project, DEFAULT_CATALOG, STARTER_BOM, SYMBOL_CHEATSHEET, BRAND_PRESETS)
        if args.output and any(args.output.resolve() == p.resolve() for p in inputs if p):
            raise ValueError("Output must be distinct from catalog inputs.")
        if args.starter_bom:
            data = starter_bom(args.role)
        elif args.symbol_cheatsheet:
            data = symbol_cheatsheet(args.symbol, args.library)
        elif args.presets:
            data = query_presets(args)
        else:
            data = query_parts(args, project)
        result = json.dumps(data, ensure_ascii=False, indent=2) + "\n"
        if args.output:
            write_report(args.output, result)
        else:
            print(result, end="")
    except (OSError, ValueError, TypeError, KeyError) as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
