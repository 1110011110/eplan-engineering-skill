"""Resolve requested parts from read-only local data, the public portal and vector macros."""

from __future__ import annotations

import argparse
from contextlib import closing
from dataclasses import replace
import hashlib
import json
import math
import os
from pathlib import Path
import re
import sqlite3
import sys
import xml.etree.ElementTree as ET
from zipfile import BadZipFile

if __package__:
    from . import init_local_config, normalize_2d_macro, partscheck_match, preflight_env, query_catalog
    from ._common import SKILL_ROOT, configure_stdio, load_config, resolve_setting
else:
    import init_local_config
    import normalize_2d_macro
    import partscheck_match
    import preflight_env
    import query_catalog
    from _common import SKILL_ROOT, configure_stdio, load_config, resolve_setting


_SQLITE_HEADER = b"SQLite format 3\x00"
_DB_SUFFIXES = {".alk", ".adb", ".sqlite", ".sqlite3", ".db", ".db3", ".sl3"}
_DECIMAL_COMMA = re.compile(r"(?<=\d),(?=\d)")
_SEPARATORS = re.compile(r"[,\s/_-]+")
# Strip only an alphabetic/underscore brand prefix (2-16 chars) when remainder >= 3 chars
# and contains an alphanumeric pair; never corrupt decimal models such as ST 2.5, PNOZ X2.8P, V2.0.
_PREFIX = re.compile(r"^(?:[a-z][a-z_]{1,15})[.:]((?=.{3,}).*[a-z0-9]{2}.*)$", re.I)
_PARTS_DIR_NAMES = ("Parts", "部件", "Artikel", "零件", "部品", "Articles")
_MACROS_DIR_NAMES = ("Macros", "宏", "Makros", "巨集", "マクロ")
_IMAGES_DIR_NAMES = ("Images", "图片", "图像", "Bilder", "圖片", "画像")
_SYMBOLS_DIR_NAMES = ("Symbols", "符号", "Symbole", "符號", "シンボル", "Symboles")
_PARTS_DIR_NAMES_FOLDED = {name.casefold() for name in _PARTS_DIR_NAMES}
_EXCLUDED_AUTO_DIR = re.compile(r"backup|demo|sample|备份|示例|演示", re.IGNORECASE)
_SKIP_WALK_SUFFIXES = {".adb", ".edb", ".sdb"}
_FUZZY_STOP_TOKENS = frozenset({
    "type", "series", "model", "part", "module", "unit", "device", "standard",
    "24vdc", "24vac", "220vac", "230vac", "380vac", "400vac", "50hz", "60hz",
})
_RT1_ONLY_NOTE = "Local macro provides RT=1 only (missing RT=6 panel layout); verify panel macro before /800 placement"


class NativeLibraryRequired(ValueError):
    """A non-SQLite EPLAN library needs a fresh official export."""

    def __init__(self, path, reason):
        self.path = path
        super().__init__(reason)


class MultipleLibraries(ValueError):
    """Each distinct eligible library must be examined before selecting a match."""

    def __init__(self, paths):
        self.paths = sorted(set(paths))
        super().__init__("Multiple local part libraries were found.")


def _sqlite_file(path):
    if not path.is_file():
        return False
    with _shared_native_reader(path) as stream:
        return stream.read(16) == _SQLITE_HEADER


def _one_path(paths):
    choices = sorted(set(paths))
    if len(choices) > 1:
        raise MultipleLibraries(choices)
    return choices[0] if choices else None


def _database_path(path):
    if not path.exists():
        raise ValueError("Configured parts database was not found.")
    if path.suffix.casefold() == ".xml" and path.is_file():
        return path
    if _sqlite_file(path):
        return path
    companion = path.with_suffix(".adb") if path.suffix.casefold() == ".alk" else path
    if companion != path and _sqlite_file(companion):
        return companion
    if companion.is_dir():
        storage = [p for p in companion.iterdir()
                   if p.suffix.casefold() in _DB_SUFFIXES | {".eod", ".eox"} and _sqlite_file(p)]
        selected = _one_path(storage)
        if selected:
            return selected
    if path.suffix.casefold() in {".alk", ".adb"}:
        locator = path.with_suffix(".alk")
        if locator.is_file() and companion.is_dir():
            raise NativeLibraryRequired(locator, "The native parts library requires an official partsmanagement XML export.")
    raise ValueError("Unsupported native parts database. Select a SQLite mirror or a partsmanagement XML export.")


def _walk_subdirectories(folder: Path, *, max_depth: int = 2, exclude_auto: bool = True) -> list[Path]:
    """Walk folder up to max_depth subdirectories, allowing dotted company names and excluding backup/demo/sample."""
    if not folder.is_dir():
        return []
    found = [folder]
    frontier = [folder]
    for _ in range(max_depth):
        next_frontier = []
        for current in frontier:
            try:
                entries = sorted(current.iterdir())
            except OSError:
                continue
            for entry in entries:
                if not entry.is_dir():
                    continue
                if entry.name in {".git", "__pycache__"} or entry.suffix.casefold() in _SKIP_WALK_SUFFIXES:
                    continue
                if exclude_auto and _EXCLUDED_AUTO_DIR.search(entry.name):
                    continue
                found.append(entry)
                next_frontier.append(entry)
        frontier = next_frontier
        if not frontier:
            break
    return found


def _default_data_roots() -> list[Path]:
    raw = [Path(os.environ[k]) / "EPLAN" / "Data" for k in ("PUBLIC", "ProgramData") if os.environ.get(k)]
    raw.extend(drive / "Users" / "Public" / "EPLAN" / "Data" for drive in preflight_env.fixed_drive_roots())
    unique = list(dict.fromkeys(raw))
    return sorted(unique, key=preflight_env.score_data_root, reverse=True)


def discover_database(config, explicit: Path | None = None) -> Path | None:
    """Resolve a single declared library. Never select another company's or a backup's export."""
    selected = config.path_for("partsDatabase", cli=explicit, env="EPLAN_PARTS_DB")
    if selected:
        return _database_path(selected)

    root = config.path_for("eplanDataRoot", env="EPLAN_DATA_ROOT")
    overrides = config.values.get("masterDataDirs") or {}
    if not isinstance(overrides, dict):
        raise ValueError("masterDataDirs must be an object.")
    parts = resolve_setting(overrides.get("parts"), root or config.project_root, "masterDataDirs.parts")
    if parts:
        folders = [parts]
    else:
        roots = [root] if root else _default_data_roots()
        folders = [base / name for base in roots for name in _PARTS_DIR_NAMES if (base / name).is_dir()]
    company = config.values.get("companySubdir")
    candidates = set()
    for folder in folders:
        if not folder.is_dir():
            continue
        if company:
            if not isinstance(company, str) or Path(company).anchor or ".." in Path(company).parts:
                raise ValueError("companySubdir must stay within the parts directory.")
            locations = _walk_subdirectories(folder / company, max_depth=1, exclude_auto=True)
        else:
            locations = _walk_subdirectories(folder, max_depth=2, exclude_auto=True)
        for location in locations:
            if location.is_dir():
                try:
                    entries = list(location.iterdir())
                except OSError:
                    continue
                candidates.update(p for p in entries
                                  if p.suffix.casefold() in _DB_SUFFIXES
                                  and (p.is_file() or (p.suffix.casefold() == ".adb" and p.is_dir())))
    # The .alk file and its companion are one identity.
    candidates = {p for p in candidates if p.suffix.casefold() != ".adb" or p.with_suffix(".alk") not in candidates}
    selected = _one_path(candidates)
    return _database_path(selected) if selected else None


# Map both compact SQLite export columns and EPLAN's native XML property names.
_FIELD_NAMES = {
    "partNumber": ("partnr", "partnumber", "partno"),
    "orderNumber": ("ordernr", "ordernumber", "orderno"),
    "typeNumber": ("typenr", "typenumber", "typeno", "model"),
    "brand": ("manufacturer", "brand", "manufacturercode"),
    "description": ("descr1", "description", "name", "designation"),
    "description2": ("descr2", "description2"),
    "description3": ("descr3", "description3"),
    "width": ("width", "widthmm"),
    "height": ("height", "heightmm"),
    "depth": ("depth", "depthmm"),
    "variant": ("variant", "variantnr", "variantnumber"),
    "groupMacro": ("groupsymbolmacro",),
    "macro": ("macro", "macropath", "symbolmacro"),
    "category": ("macrocategory", "category"),
    "productGroup": ("productgroup",),
}


def _field_map(names):
    indexed = {}
    for name in names:
        simple = name.lower().removeprefix("p_article_").removeprefix("article_").replace("_", "")
        indexed.setdefault(simple, name)
    fields = {}
    for field, aliases in _FIELD_NAMES.items():
        for alias in aliases:
            if alias in indexed:
                fields[field] = indexed[alias]
                break
    for standard in ("iec", "gost", "gbccc", "nfpainch", "nfpamm"):
        for base in ("groupsymbolmacro", "macro"):
            column = indexed.get(base + standard)
            if column:
                fields["macro_" + base + standard] = column
    return fields


def _sql_name(value):
    return '"' + value.replace('"', '""') + '"'


def _db_generation(path):
    if any(side.is_file() and side.stat().st_size for side in
           (path.with_name(path.name + "-wal"), path.with_name(path.name + "-journal"))):
        raise ValueError("Local SQLite has a transaction journal. Select a checkpointed read-only snapshot.")
    st = path.stat()
    return st.st_size, st.st_mtime_ns, st.st_ino


def _sqlite_rows(path):
    generation = _db_generation(path)
    with closing(sqlite3.connect(path.resolve().as_uri() + "?mode=ro&immutable=1", uri=True)) as db:
        db.execute("PRAGMA query_only = ON")
        db.execute("PRAGMA trusted_schema = OFF")
        tables = db.execute("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' "
                            "AND upper(sql) NOT LIKE 'CREATE VIRTUAL TABLE%'").fetchall()
        usable = []
        for (table,) in tables:
            fields = _field_map(row[1] for row in db.execute("PRAGMA table_info(" + _sql_name(table) + ")"))
            if "partNumber" in fields and ("orderNumber" in fields or "typeNumber" in fields or
                                           "brand" in fields or "description" in fields):
                usable.append((table, fields))
        # Prefer the declared article master over similarly shaped import/archive tables.
        masters = [entry for entry in usable if entry[0].casefold() in ("tblpart", "parts", "articles", "part", "article")]
        chosen = masters or usable
        if len(chosen) != 1:
            raise ValueError("Expected one identifiable article master table in the local SQLite database.")
        table, fields = chosen[0]
        columns = ", ".join(_sql_name(column) for column in fields.values())
        for row in db.execute("SELECT " + columns + " FROM " + _sql_name(table)):
            yield dict(zip(fields, row))
    if _db_generation(path) != generation:
        raise ValueError("The local SQLite file changed during lookup. Use a stable snapshot.")


def _xml_rows(path):
    """Read the official partsmanagement export, keeping parent and variant identities together."""
    with path.open("rb") as stream:
        parser = ET.XMLPullParser(events=("start", "end"))
        tail = b""
        root = None
        depth = 0
        for block in iter(lambda: stream.read(131072), b""):
            check = tail + block.replace(b"\0", b"").upper()
            if b"<!DOCTYPE" in check or b"<!ENTITY" in check:
                raise ValueError("Unsupported declaration in local parts XML.")
            tail = check[-10:]
            parser.feed(block)
            for event, node in parser.read_events():
                tag = node.tag.rsplit("}", 1)[-1]
                if event == "start":
                    depth += 1
                    if root is None:
                        if tag != "partsmanagement":
                            raise ValueError("Expected an official partsmanagement XML export.")
                        root = node
                else:
                    if depth == 2 and tag == "part":
                        base = {k: node.get(v) for k, v in _field_map(node.attrib).items()}
                        variants = [v for v in node if v.tag.rsplit("}", 1)[-1] == "variant"]
                        if not variants:
                            yield base
                        for variant in variants:
                            fields = {k: variant.get(v) for k, v in _field_map(variant.attrib).items()}
                            yield {**base, **fields}
                    if depth == 2:
                        root.remove(node)
                    depth -= 1
        parser.close()


def _identifier(value):
    text = _DECIMAL_COMMA.sub(".", str(value or "").casefold())
    return _SEPARATORS.sub("", text)


def _strip_prefix(code: str) -> str:
    match = _PREFIX.fullmatch(code)
    return match[1] if match else code


_RATING_TOKEN = re.compile(r"^\d+(?:\.\d+)?(?:vdc|vac|ma|mv|kw|va|hz|mm2?|dc|ac|a|v|w|p|m)$", re.I)
_GENERIC_TAIL_TOKEN = re.compile(r"^0[a-z]{2}\d$", re.I)


def _meaningful_tokens(text: str) -> set[str]:
    normalized = _DECIMAL_COMMA.sub(".", str(text or "").casefold())
    tokens: set[str] = set()
    for piece in re.split(r"[\s/\\,;()\-_+]+", normalized):
        piece = piece.strip(".")
        if len(piece) < 4 or piece in _FUZZY_STOP_TOKENS:
            continue
        if _RATING_TOKEN.fullmatch(piece) or _GENERIC_TAIL_TOKEN.fullmatch(piece):
            continue
        has_alpha = any("a" <= ch <= "z" for ch in piece)
        if has_alpha:
            tokens.add(piece)
        elif piece.isdigit() and len(piece) >= 6:
            tokens.add(piece)
    return tokens


def _derive_fuzzy_keys(query: str, bare: str) -> tuple[list[str], set[str]]:
    """Derive series stems and meaningful alphanumeric tokens (>= 4 chars) for Tier 4 fuzzy search."""
    stems: list[str] = []

    def add_stem(value: str) -> None:
        cleaned = _identifier(value).strip(".")
        if len(cleaned) < 4 or cleaned == bare or cleaned in _FUZZY_STOP_TOKENS:
            return
        if not re.search(r"[a-z0-9]{2}", cleaned):
            return
        if cleaned not in stems:
            stems.append(cleaned)

    raw = _DECIMAL_COMMA.sub(".", str(query or "").strip().casefold())
    raw_prefix = re.match(r"^(?:[a-z][a-z_]{1,15})[.:](.+)$", raw)
    if raw_prefix and len(_identifier(raw_prefix[1])) >= 3:
        raw = raw_prefix[1]

    major_parts = [p for p in re.split(r"[\s/\\,;()]+", raw) if p]
    if len(major_parts) > 1:
        add_stem(major_parts[0])
        if len(major_parts) > 2:
            add_stem(major_parts[0] + major_parts[1])

    hyphen_parts = [p for p in re.split(r"[\s/\\,;()\-_]+", raw) if p]
    if len(hyphen_parts) > 1:
        for count in range(len(hyphen_parts) - 1, 0, -1):
            joined = "".join(hyphen_parts[:count])
            add_stem(joined)
            trimmed_digits = re.sub(r"\d+$", "", joined)
            if trimmed_digits != joined:
                add_stem(trimmed_digits)

    bases = [bare]
    if major_parts:
        first_id = _identifier(major_parts[0])
        if first_id and first_id not in bases:
            bases.append(first_id)
    for base in bases:
        cur = base
        no_unit = re.sub(r"(?:\d+(?:\.\d+)?(?:vdc|vac|ma|mv|kw|va|hz|mm2?|dc|ac|a|v|w|p|m))$", "", cur)
        if no_unit != cur:
            add_stem(no_unit)
            cur = no_unit
        no_tail_letters = re.sub(r"[a-z]{1,3}$", "", cur)
        if no_tail_letters != cur and re.search(r"\d$", no_tail_letters):
            add_stem(no_tail_letters)
            add_stem(re.sub(r"\d+$", "", no_tail_letters))
        no_digits = re.sub(r"\d+$", "", cur)
        if no_digits != cur:
            add_stem(no_digits)
        if re.search(r"\d{4,}$", cur):
            for trim in (2, 3):
                if len(cur) - trim >= 4:
                    add_stem(cur[:-trim])
        for pattern in (
            r"^([a-z]{2,}\d{2,}[a-z]?)",
            r"^([a-z]+\d+[a-z]+)",
            r"^([a-z0-9]{2,}?[a-z]+)\d+[a-z]*$",
        ):
            match = re.match(pattern, cur)
            if match:
                add_stem(match[1])
                if match[1][-1:].isalpha() and len(match[1]) >= 5 and match[1][-2:-1].isdigit():
                    add_stem(match[1][:-1])

    stems.sort(key=len, reverse=True)
    return stems, _meaningful_tokens(raw)


def _score_fuzzy_row(bare: str, stems: list[str], query_tokens: set[str],
                     unprefixed: set[str], row_tokens: set[str]) -> tuple[int, str] | None:
    best_score = 0
    best_stem = ""
    bare_len = max(len(bare), 1)
    for stem in stems:
        stem_len = len(stem)
        for value in unprefixed:
            if value.startswith(stem):
                shared = 0
                for a, b in zip(bare, value):
                    if a != b:
                        break
                    shared += 1
                ratio = max(stem_len, shared) / max(bare_len, len(value), 1)
                score = min(90, max(55, int(round(52 + 38 * ratio))))
                if score > best_score:
                    best_score, best_stem = score, stem
            elif stem_len >= 5 and stem in value:
                ratio = stem_len / max(bare_len, len(value), 1)
                score = min(75, max(48, int(round(44 + 31 * ratio))))
                if score > best_score:
                    best_score, best_stem = score, stem
    if query_tokens and row_tokens:
        overlap = query_tokens & row_tokens
        if overlap:
            longest = max(overlap, key=len)
            score = min(70, max(40, 40 + 8 * len(overlap) + min(14, len(longest))))
            if score > best_score:
                best_score, best_stem = score, longest
    if best_score >= 40:
        return min(90, best_score), best_stem
    return None


def _dimension(value):
    try:
        number = float(value)
    except (ValueError, TypeError):
        return None
    return number if math.isfinite(number) and number > 0 else None


def _row_record(row, score: int, kind: str, matched_stem: str | None = None) -> dict:
    dims = {k: val for k in ("width", "height", "depth") if (val := _dimension(row.get(k))) is not None}
    bindings = ["groupMacro", "macro", *(k for k in row if k.startswith("macro_"))]
    refs = list(dict.fromkeys(str(row[k]).strip() for k in bindings
                              if row.get(k) and str(row[k]).strip()))
    record = {
        "partNumber": str(row["partNumber"]).strip(), "orderNumber": str(row.get("orderNumber") or "").strip(),
        "brand": str(row.get("brand") or "").strip(), "variant": str(row.get("variant") or "").strip(),
        "typeNumber": str(row.get("typeNumber") or "").strip(), "dimensionsMm": dims, "macroRefs": refs,
        "category": str(row.get("category") or "").strip(), "productGroup": row.get("productGroup"),
        "score": score, "matchKind": kind,
    }
    if matched_stem is not None:
        record["matchedStem"] = matched_stem
    return record


def local_matches(db: Path, queries: list[str]) -> dict[str, list[dict]]:
    """Scan the chosen master once for a batch; return scored exact/prefix/substring and Tier 4 fuzzy candidates."""
    result = {q: [] for q in queries}
    fuzzy_buckets = {q: [] for q in queries}
    search = {}
    for query in result:
        code = _identifier(query)
        if not code:
            raise ValueError("Local part lookup requires a nonempty model or description.")
        bare = _strip_prefix(code)
        stems, tokens = _derive_fuzzy_keys(query, bare)
        search[query] = (code, bare, stems, tokens)

    rows = _xml_rows(db) if db.suffix.casefold() == ".xml" else _sqlite_rows(db)
    try:
        for row in rows:
            if not row.get("partNumber"):
                continue
            numbers = {_identifier(row.get(k)) for k in ("partNumber", "orderNumber", "typeNumber")} - {""}
            unprefixed = {_strip_prefix(code) for code in numbers}
            descriptions = [_identifier(row.get(k)) for k in ("description", "description2", "description3")]
            fields = [*numbers, *descriptions]
            bare_fields = (*unprefixed, *descriptions)
            row_tokens = None
            for query, (code, bare, stems, q_tokens) in search.items():
                if code in numbers:
                    result[query].append(_row_record(row, 300, "exact"))
                elif bare in unprefixed:
                    result[query].append(_row_record(row, 200, "manufacturer-prefix"))
                elif any(code in value for value in fields) or (len(bare) >= 4 and any(bare in value for value in bare_fields)):
                    result[query].append(_row_record(row, 100, "substring"))
                elif stems or q_tokens:
                    if row_tokens is None:
                        row_tokens = _meaningful_tokens(" ".join(
                            str(row.get(k) or "") for k in ("partNumber", "orderNumber", "typeNumber", "description", "description2")
                        ))
                    fuzzy_hit = _score_fuzzy_row(bare, stems, q_tokens, unprefixed, row_tokens)
                    if fuzzy_hit is not None:
                        f_score, f_stem = fuzzy_hit
                        bucket = fuzzy_buckets[query]
                        bucket.append(_row_record(row, f_score, "series-fuzzy", f_stem))
                        if len(bucket) > 60:
                            bucket.sort(key=lambda r: (-r["score"], r["partNumber"], r["brand"], r["variant"]))
                            del bucket[25:]
    except (sqlite3.Error, ET.ParseError) as exc:
        raise ValueError("Unreadable local part database or XML export.") from exc
    for query, matches in result.items():
        exact_keys = {(r["partNumber"].casefold(), r["variant"]) for r in matches}
        fuzzy_rows = [
            r for r in fuzzy_buckets[query]
            if (r["partNumber"].casefold(), r["variant"]) not in exact_keys
        ]
        fuzzy_rows.sort(key=lambda r: (-r["score"], r["partNumber"], r["brand"], r["variant"]))
        matches.extend(fuzzy_rows[:25])
        matches.sort(key=lambda r: (-r["score"], r["partNumber"], r["brand"], r["variant"]))
    return result


def resource_roots(config, db):
    """Resolve EPLAN master-data variables without launching the native host."""
    from_config = config.values.get("masterDataDirs") or {}
    if not isinstance(from_config, dict):
        raise ValueError("masterDataDirs must be an object")
    base = config.path_for("eplanDataRoot", env="EPLAN_DATA_ROOT")
    # Installed libraries often live under Data/Parts/<company>/<database>.alk.
    company = config.values.get("companySubdir")
    if db:
        for parent in db.parents:
            if parent.name.casefold() in _PARTS_DIR_NAMES_FOLDED:
                base = base or parent.parent
                if not company:
                    rel = db.parent.relative_to(parent)
                    if rel.parts and len(rel.parts) <= 2:
                        company = rel.parts[0]
                break
    if base is None:
        base = next((candidate for candidate in _default_data_roots() if candidate.is_dir()), None)
    if company and (Path(company).name != company or company in {".", ".."}):
        raise ValueError("companySubdir must be a directory name")
    roots = {}
    for variable, key, aliases in (
        ("MD_MACROS", "macros", _MACROS_DIR_NAMES),
        ("MD_IMG", "images", _IMAGES_DIR_NAMES),
        ("MD_SYMBOLS", "symbols", _SYMBOLS_DIR_NAMES),
    ):
        dirs = []
        override = os.environ.get(variable) or os.environ.get("EPLAN_" + variable)
        if override:
            dirs.append(Path(override).expanduser())
        if from_config.get(key):
            dirs.append(resolve_setting(from_config[key], base or config.project_root, key))
        if base:
            dirs.extend(base / name for name in aliases)
        found = []
        for directory in dirs:
            if not directory.is_dir():
                continue
            if company:
                comp_dir = directory / company
                if comp_dir.is_dir():
                    found.extend(_walk_subdirectories(comp_dir, max_depth=1, exclude_auto=True))
                found.append(directory)
            else:
                found.extend(_walk_subdirectories(directory, max_depth=2, exclude_auto=True))
        roots[variable] = list(dict.fromkeys(path.resolve() for path in found if path.is_dir()))
    data_dirs = []
    if env_data := os.environ.get("EPLAN_DATA"):
        data_dirs.append(Path(env_data).expanduser())
    if base:
        data_dirs.append(base)
    roots["EPLAN_DATA"] = list(dict.fromkeys(path.resolve() for path in data_dirs if path.is_dir()))
    return roots


def asset_paths(value, relative_dirs, roots):
    value = str(value or "").strip().strip('"').replace("\\", "/")
    if not value or "://" in value:
        return []
    var = re.match(r"^\$\(([^)]+)\)(?:/|$)", value)
    if var:
        name = var[1].upper()
        if name in {"MD_IMAGES", "IMG", "IMAGES"}:
            name = "MD_IMG"
        elif name in {"EPLAN_DATA_ROOT", "DATA_ROOT"}:
            name = "EPLAN_DATA"
        if name not in roots:
            return []
        relative_dirs = roots[name]
        value = value[var.end():]
    path = Path(value)
    if not value:
        return []
    if path.is_absolute():
        return [path]
    return list(dict.fromkeys(folder / path for folder in relative_dirs))


_ENGINEERING_REP_TYPES = frozenset({"1", "6"})


def _node_image_refs(node):
    refs = []
    img_ref = normalize_2d_macro.image_reference(node)
    if img_ref:
        refs.append(img_ref)
    node_tag = normalize_2d_macro.tag(node)
    for k, v in node.attrib.items():
        val = v.strip()
        if not val or not normalize_2d_macro.IMAGE_SUFFIX.search(val):
            continue
        if (k.casefold() in {"filename", "file", "path", "src", "href", "a1671"}
                or val.startswith("$(")
                or node_tag in {"O75", "O91"}):
            refs.append(val)
    if node.text and normalize_2d_macro.IMAGE_SUFFIX.search(node.text.strip()):
        refs.append(node.text.strip())
    return list(dict.fromkeys(refs))


def _has_broken_image_refs(nodes, path, roots):
    search_dirs = [path.parent, *roots.get("MD_IMG", [])]
    for node in nodes:
        for ref in _node_image_refs(node):
            paths = asset_paths(ref, search_dirs, roots)
            if not any(candidate.is_file() for candidate in paths):
                return True
    return False


def macro_health_detail(path, roots):
    """Evaluate macro health per MacroFuncType so broken auxiliary variants (e.g. RT=4) do not taint healthy RT=1/RT=6."""
    if path.suffix.lower() != ".ema" or not path.is_file():
        return "missing", [], []
    try:
        tree = normalize_2d_macro.load(path)
        root = tree.getroot()
        views = [node for node in root if normalize_2d_macro.tag(node) == "MacroVariant"]
        engineering_reps: set[int] = set()
        broken_eng_reps: set[str] = set()
        broken_aux_reps: set[str] = set()
        for view in views:
            rep = (view.get("MacroFuncType") or "").strip()
            has_primitives = any(
                re.fullmatch(r"O\d+", normalize_2d_macro.tag(n)) and normalize_2d_macro.tag(n) != "O4"
                for n in view.iter()
            )
            has_broken = _has_broken_image_refs(view.iter(), path, roots)
            if rep in _ENGINEERING_REP_TYPES:
                if has_primitives:
                    engineering_reps.add(int(rep))
                if has_broken:
                    broken_eng_reps.add(rep)
            elif has_broken:
                broken_aux_reps.add(rep or "unknown")
        non_variant_nodes = [root]
        for child in root:
            if normalize_2d_macro.tag(child) != "MacroVariant":
                non_variant_nodes.extend(child.iter())
        root_broken = _has_broken_image_refs(non_variant_nodes, path, roots)
        representations = sorted(engineering_reps)
        broken_aux = sorted(broken_aux_reps)
        if broken_eng_reps or root_broken:
            return "broken_image", representations, broken_aux
        if representations:
            return "ok", representations, broken_aux
        if broken_aux:
            return "broken_image", [], broken_aux
        return "unsupported_representation", [], []
    except (OSError, ValueError, ET.ParseError, LookupError):
        return "invalid_xml", [], []


def macro_health(path, roots):
    state, representations, _ = macro_health_detail(path, roots)
    return state, representations


def _inspect_bindings_full(refs, directories, roots):
    """Inspect macro bindings, preserving RT=6 panel path, RT=1 schematic path, and broken auxiliary variants."""
    failure = "missing"
    rt6_path = None
    rt1_path = None
    seen_reps: set[int] = set()
    broken_aux: set[str] = set()
    for ref in refs:
        for path in asset_paths(ref, directories, roots):
            state, representations, aux = macro_health_detail(path, roots)
            if state == "ok":
                resolved = path.resolve()
                seen_reps.update(representations)
                broken_aux.update(aux)
                if 6 in representations and rt6_path is None:
                    rt6_path = resolved
                if 1 in representations and rt1_path is None:
                    rt1_path = resolved
                if rt6_path is not None and rt1_path is not None:
                    return rt6_path, rt1_path, "ok", sorted(seen_reps), sorted(broken_aux)
            elif state == "broken_image" or failure == "missing":
                failure = state
    primary = rt6_path or rt1_path
    if primary is not None:
        return primary, rt1_path, "ok", sorted(seen_reps), sorted(broken_aux)
    return None, None, failure, [], []


def inspect_bindings_detail(refs, directories, roots):
    """Inspect macro bindings, preserving both RT=6 panel macro and RT=1 schematic macro paths."""
    primary, rt1_path, state, representations, _ = _inspect_bindings_full(refs, directories, roots)
    return primary, rt1_path, state, representations


def inspect_bindings(refs, directories, roots):
    primary, _, state, representations = inspect_bindings_detail(refs, directories, roots)
    return primary, state, representations


def procedural_macro(directory, label, dims, category, reference):
    """Draw a measured envelope and schematic front-face details, never electrical pins."""
    width, height = dims["width"], dims["height"]
    encode = normalize_2d_macro.encode
    # PXF window-macro and panel-page headers from an RT=6 native library file.
    format_info = {"Version": "2.5.9600", "PxfVersion": "1.23", "SchemaVersion": "1.7.9600",
                   "ConfigurationFlags": "0", "Source": "", "SourceProject": ""}
    root = ET.Element("EplanPxfRoot", Type="WindowMacro", **format_info)
    variant = {"MacroFuncType": "6", "VariantId": "0"}
    ET.SubElement(ET.SubElement(root, "EplPxfDir"), "EplPxfDirEntry", variant)
    view = ET.SubElement(root, "MacroVariant", **variant, **format_info, DocumentType="8", ReferencePoint="0/0/0",
                         SelectionArea=encode(0, height, width, 0))
    base = {"Build": "9600", "A3": "0", "A13": "0", "A14": "0",
            "A404": "1", "A405": "64", "A406": "0", "A407": "0"}
    page = ET.SubElement(view, "O4", **base, A1="4/1", A47="8", A50="1", A59="1", A431="1")

    def graphic(kind, **points):
        ET.SubElement(page, kind, {**base, "A1": kind[1:] + "/" + str(len(page) + 2),
                                  "A411": "108", "A412": "L", "A413": "L",
                                  **normalize_2d_macro.PEN, **points})

    def rect(left, bottom, right, top):
        graphic("O89", A1651=encode(left * width, bottom * height),
                A1652=encode(right * width, top * height))

    def line(x1, y1, x2, y2):
        graphic("O31", A531=encode(x1 * width, y1 * height), A532=encode(x2 * width, y2 * height))

    rect(0, 0, 1, 1)
    if category == "hmi":
        rect(.07, .20, .93, .93)
    elif category in {"breaker", "contactor", "relay"}:
        rect(.32, .42, .68, .67)
        line(.36, .51, .64, .51)
    elif category in {"switch", "plc", "gateway"}:
        rect(.09, .47, .91, .72)
        line(.15, .64, .85, .64)
    else:
        for y in (.48, .53, .58):
            line(.15, y, .85, y)
    # The unnumbered seats depict the connection area, never a product pinout or a drilling pattern.
    if category != "hmi":
        rect(.10, .77, .90, .90)
        radius = min(width * .052, height * .04)
        for position in (.30, .70):
            x, y = position * width, .835 * height
            graphic("O32", A555=encode(x, y), A556=encode(radius, 0), A557="1", A553="0", A554=encode(math.tau))
            graphic("O31", A531=encode(x - .6 * radius, y), A532=encode(x + .6 * radius, y))
    safe_label = re.sub(r"[\x00-\x1f;@]", " ", label).strip()[:60]
    caption = ("REF " if reference else "") + safe_label
    normalize_2d_macro.set_label(view, caption, (width * .08, height * .15),
                                 min(2., height * .08, width / max(2, len(caption))))
    tree = ET.ElementTree(root)
    if not normalize_2d_macro.check(tree, directory)["passed"]:
        raise ValueError("Generated vector macro failed the RT=6 checks")
    geometry = ET.tostring(root, encoding="utf-8")
    digest = hashlib.sha256(geometry).hexdigest()[:20]
    target = directory / ("procedural-" + digest + ".ema")
    # A content-addressed output can be reused across rows and repeated runs.
    if target.exists():
        if target.is_symlink() or ET.tostring(normalize_2d_macro.load(target).getroot(), encoding="utf-8") != geometry:
            raise ValueError("An unrelated file already occupies the procedural macro path")
    else:
        normalize_2d_macro.write_clean(tree, target)
    return target.resolve()


class PortalCatalog(partscheck_match.Catalog):
    """Keep the detail already fetched by inspect_2d, including installation dimensions and bindings."""

    detail = None

    def fetch(self, path, **kwargs):
        status, payload = super().fetch(path, **kwargs)
        if path.startswith("/parts/"):
            self.detail = payload
        return status, payload


def brand_code(name, aliases):
    raw = str(name or "").strip().upper()
    if not raw:
        return ""
    resolved = partscheck_match.normalize_brand(raw, aliases)
    return resolved or raw


def portal_dimensions(fields):
    sizes = fields.get("dimensionsMm")
    result = {}
    for axis, property_id in (("width", "22013"), ("height", "22012"), ("depth", "22014")):
        value = sizes.get(axis) if isinstance(sizes, dict) else None
        if value is None:
            for key in (axis + "_mm", axis + "Mm", "P_ARTICLE_" + axis.upper(), property_id):
                if fields.get(key) is not None:
                    value = fields[key]
                    break
        if value is None and str(fields.get("dimension_unit", fields.get("unit", ""))).lower() == "mm":
            value = fields.get(axis)
        if (mm := _dimension(value)) is not None:
            result[axis] = mm
    return result


def lookup_portal(query, brand, catalog, brands):
    item = {"requestedModel": query, "manufacturer": brand, "sourceKind": "direct_query"}
    issue = partscheck_match.validate_model(item)
    if issue:
        return {"status": issue}
    matches = catalog.match_single(query)
    partscheck_match.apply_match(item, matches, brands)
    if item["matchStatus"] != "matched":
        return {"status": item["matchStatus"]}
    chosen = next(c for c in matches["candidates"] if c["portalId"] == item["portalId"])
    if isinstance(catalog, PortalCatalog):
        catalog.detail = None
    info = catalog.inspect_2d(chosen["portalId"])
    result = {"status": "matched", "portalId": chosen["portalId"], "partNumber": chosen["partNumber"],
              "orderNumber": chosen["orderNumber"], "brand": chosen["manufacturerCode"],
              "typeNumber": chosen["typeNumber"], "partVersion": chosen.get("partVersion"), "has2d": info.get("has2d"),
              "twoDStatus": info.get("status"), "dimensionsMm": {}, "macroRefs": []}
    detail = getattr(catalog, "detail", None)
    part = detail.get("data", {}) if isinstance(detail, dict) else {}
    if not isinstance(part, dict) or str(part.get("id")) != str(chosen["portalId"]):
        if isinstance(detail, dict):
            result.update(has2d=None, twoDStatus="detail_identity_mismatch")
        return result
    fields = partscheck_match.attributes(part)
    result["dimensionsMm"] = portal_dimensions(fields)
    for prop in ("group_symbol_macro_path", "graphic_macro_path"):
        ref = fields.get(prop)
        if not isinstance(ref, str):
            continue
        # Public paths designate files relative to the installed macro library.
        # A preview or a third-party URL is never a verified PXF payload.
        clean = re.sub(r"^\$\(MD_MACROS\)[\\/]*", "", ref, flags=re.I).replace("\\", "/")
        if (clean.lower().endswith(".ema") and not clean.startswith(("/", "$"))
                and ":" not in clean and ".." not in Path(clean).parts):
            result["macroRefs"].append("$(MD_MACROS)/" + clean)
    return result


def public_index():
    records = list(query_catalog.load_catalog().values())
    exact = [r for r in records if r.get("exact")]
    # Starter BOM's dimensions live in verified-parts, not in the recommendations.
    guide = query_catalog.read_collections(query_catalog.STARTER_BOM, "items")
    public = {r["brand"] + "." + r["orderNumber"]: r for r in exact}
    by_role = {}
    for row in guide["items"]:
        by_role.setdefault(row["role"], public[row["catalogKey"]])
    return exact, by_role


def exact_public(query, local, portal, brand, records, brands):
    keys = [v for data in (local, portal) for v in (data.get("orderNumber"), data.get("partNumber")) if v]
    keys.append(query)
    for key in keys:
        identifier = _identifier(key)
        matches = [p for p in records if (not brand or brand_code(brand, brands) == brand_code(p["brand"], brands))
                   and identifier in {_identifier(p["orderNumber"]), _identifier(p["brand"] + "." + p["orderNumber"])}]
        if len(matches) == 1:
            return matches[0]
    return {}


# Each prototype is an existing public part in the corresponding category, not an estimate for an exact SKU.
REFERENCE_ROLES = (
    (r"contactor|接触器|\b(?:NXC|CJX|LC1D)", "contactor", None),
    (r"mccb|塑壳|\b(?:NXM|NM1|NSXM|NSX|CM3)", "breaker", "main-breaker-3p"),
    (r"breaker|断路器|\b(?:NXB|DZ47|IC65|A9F)", "breaker", "branch-breaker-1p"),
    (r"servo|伺服|\bSV66", "servo", "servo-drive"),
    (r"vfd|inverter|变频|\bATV", "vfd", "vfd"),
    (r"power.supply|psu|开关电源|\bNDR", "psu", "power-supply-24v"),
    (r"hmi|触摸屏|人机界面|\bMTP", "hmi", "hmi"),
    (r"switch|交换机|\bSCALANCE", "switch", "ethernet-switch"),
    (r"plc|控制器|\b6ES7", "plc", "plc-cpu"),
    (r"terminal|端子", "terminal", "feed-through-terminal"),
    (r"relay|继电器", "relay", "interface-relay"),
    (r"gateway|网关", "gateway", "protocol-gateway"),
)


def select_dimensions(query, local, portal, public, records, roles):
    hint = " ".join([local.get("category", ""), public.get("category", ""), public.get("name", ""), query])
    category = query_catalog.macro_category(public)
    prototype = None
    for pattern, shape, role in REFERENCE_ROLES:
        if re.search(pattern, hint, re.I):
            category = shape
            prototype = roles[role] if role else next(r for r in records if r["orderNumber"] == "LC1D09BD")
            break
    if not prototype and category:
        prototype = next((r for r in records if query_catalog.macro_category(r) == category and
                          all((r.get("dimensionsMm") or {}).get(axis) for axis in ("width","height","depth"))), None)
    # Unknown categories get a labelled space reservation, with no claim about actual fit.
    prototype = prototype or roles["branch-breaker-1p"]
    dims, sources = {}, {}
    for axis in ("width", "height", "depth"):
        for source, record in (("local_db", local), ("dataportal", portal),
                               ("verified_catalog", public), ("reference", prototype)):
            mm = _dimension((record.get("dimensionsMm") or {}).get(axis))
            if mm is not None:
                dims[axis], sources[axis] = mm, source
                break
    return dims, sources, category or "unclassified", prototype["brand"] + "." + prototype["orderNumber"]


def select_local(rows, brand, brands):
    # CRITICAL SAFETY RULE: only promote Tier 1-3 matches (score >= 100); never auto-select series-fuzzy rows.
    candidates = [r for r in rows if r.get("score", 0) >= 100 and (
        not brand or brand_code(r["brand"] or r["partNumber"].partition(".")[0], brands) == brand_code(brand, brands)
    )]
    if not candidates:
        return [], []
    highest = max(r["score"] for r in candidates)
    best = [r for r in candidates if r["score"] == highest]
    identities = {(r["partNumber"].casefold(), brand_code(r["brand"], brands), r["variant"]) for r in best}
    if len(identities) == 1:
        fields_agree = all(len({_identifier(r[field]) for r in best if r[field]}) <= 1
                           for field in ("orderNumber", "typeNumber"))
        sizes_agree = all(len({r["dimensionsMm"][axis] for r in best if axis in r["dimensionsMm"]}) <= 1
                          for axis in ("width", "height", "depth"))
        if fields_agree and sizes_agree:
            return best, []
    return [], [{k: r[k] for k in ("partNumber", "orderNumber", "brand", "variant", "matchKind")} for r in best]


def build_fuzzy_candidates(rows, brand, brands, exclude_part_number: str | None = None, limit: int = 5) -> list[dict]:
    """Build top scored Tier 4 same-series / token-overlap neighbors with macro health diagnostics."""
    fuzzy_rows = [r for r in rows if r.get("matchKind") == "series-fuzzy" and r.get("score", 0) < 100]
    if not fuzzy_rows:
        return []
    wanted_brand = brand_code(brand, brands) if brand else ""
    excluded = exclude_part_number.casefold() if exclude_part_number else None
    deduped: dict[tuple[str, str], dict] = {}
    for entry in fuzzy_rows:
        if excluded and entry["partNumber"].casefold() == excluded:
            continue
        key = (entry["partNumber"].casefold(), entry.get("variant", ""))
        prev = deduped.get(key)
        if prev is None or entry["score"] > prev["score"]:
            deduped[key] = entry
    ranked = sorted(
        deduped.values(),
        key=lambda r: (
            0 if (wanted_brand and brand_code(r["brand"] or r["partNumber"].partition(".")[0], brands) == wanted_brand) else 1,
            -r["score"],
            r["partNumber"],
            r["brand"],
            r["variant"],
        ),
    )
    output = []
    for entry in ranked[:limit]:
        local_roots = entry.get("_roots") or {"MD_MACROS": [], "MD_IMG": []}
        db_dir = [Path(entry["_db"]).parent] if entry.get("_db") else []
        _, _, state, kinds, aux_broken = _inspect_bindings_full(
            entry["macroRefs"], [*local_roots.get("MD_MACROS", []), *db_dir], local_roots
        )
        output.append({
            "partNumber": entry["partNumber"],
            "orderNumber": entry["orderNumber"],
            "typeNumber": entry["typeNumber"],
            "brand": entry["brand"],
            "dimensionsMm": entry["dimensionsMm"],
            "macroRefs": entry["macroRefs"],
            "macroHealth": state,
            "representations": kinds,
            "brokenAuxVariants": aux_broken,
            "fuzzyScore": entry["score"],
            "matchedStem": entry.get("matchedStem") or "",
        })
    return output


USER_DECISION_OPTIONS = (
    {"id": "provide_official_macro_or_swap", "label": "提供本机部件库/Data Portal 原厂 .ema 宏，或更换为库内已有型号"},
    {"id": "authorize_ai_datasheet_hand_draw", "label": "授权 AI 查官方手册尺寸后纯矢量手绘 .ema 宏（确认后加 --user-approved-procedural 重新运行）"},
    {"id": "defer_or_custom", "label": "暂缓该部件或按用户指定方式处理"},
)


def resolve_item(row, candidates, catalog, brands, records, roles, roots, directory, portal_cache, asset_cache, region,
                 allow_procedural: bool = False):
    query, brand = row["requestedModel"], row["manufacturer"]
    notes = []
    copies, ties = select_local(candidates, brand, brands)
    if ties:
        notes.append("Top-ranked local records conflict. Confirm the part identity, variant and envelope.")
    local = dict(copies[0]) if copies else {}
    fuzzy_candidates = build_fuzzy_candidates(candidates, brand, brands, exclude_part_number=local.get("partNumber"))
    macro, schematic_macro, local_health, representations = None, None, "missing", []
    broken_aux_variants: list[str] = []
    if copies:
        # The same part and variant can be catalogued in more than one configured library.
        local["dimensionsMm"] = {k: v for entry in copies for k, v in entry["dimensionsMm"].items()}
        for field in ("typeNumber", "orderNumber"):
            local[field] = next((entry[field] for entry in copies if entry[field]), "")
        combined_reps: set[int] = set()
        combined_aux: set[str] = set()
        rt6_macro = None
        rt1_macro = None
        for entry in copies:
            local_roots = entry["_roots"]
            cand_primary, cand_rt1, state, kinds, aux = _inspect_bindings_full(
                entry["macroRefs"], [*local_roots["MD_MACROS"], Path(entry["_db"]).parent], local_roots
            )
            if cand_primary:
                combined_reps.update(kinds)
                combined_aux.update(aux)
                if 6 in kinds and rt6_macro is None:
                    rt6_macro = cand_primary
                if cand_rt1 is not None and rt1_macro is None:
                    rt1_macro = cand_rt1
                local_health = "ok"
                if rt6_macro is not None and rt1_macro is not None:
                    break
            elif rt6_macro is None and rt1_macro is None and (state == "broken_image" or local_health == "missing"):
                local_health = state
        macro = rt6_macro or rt1_macro
        schematic_macro = rt1_macro
        representations = sorted(combined_reps)
        broken_aux_variants = sorted(combined_aux)
    portal = {}
    source = "local_db" if macro else None
    if source == "local_db" and 1 in representations and 6 not in representations:
        notes.append(_RT1_ONLY_NOTE)
    if local and local["matchKind"] != "exact":
        notes.append("Local match used " + local["matchKind"] + ". Verify the full part number before ordering.")
    if catalog and not macro:
        number = local.get("orderNumber") or local.get("typeNumber") or query
        manufacturer = local.get("brand") or brand
        key = (number, manufacturer)
        if key not in portal_cache:
            portal_cache[key] = lookup_portal(number, manufacturer, catalog, brands) or {}
        portal = dict(portal_cache[key])
        if portal.get("partNumber"):
            refs = [portal["macroPath"]] if portal.get("macroPath") else []
            refs.extend(portal.get("macroRefs", []))
            macro, schematic_macro, _, representations, broken_aux_variants = _inspect_bindings_full(
                refs, roots["MD_MACROS"], roots
            )
            if not macro and portal.get("has2d") is True and portal.get("portalId") and region == "cn":
                # Only the registered Chinese client supplies the licensed download bridge.
                # Cache unsuccessful requests too: an unknown job must never be re-submitted.
                variant = local.get("variant") or portal.get("variant")
                asset_key = (region, portal["portalId"], portal["partNumber"], variant)
                if asset_key not in asset_cache:
                    asset_cache[asset_key] = fetch_official_asset({**portal, "variant": variant}, region, directory)
                downloaded, sizes, diagnostic = asset_cache[asset_key]
                portal["dimensionsMm"] = {**(portal.get("dimensionsMm") or {}), **sizes}
                if diagnostic:
                    notes.append(diagnostic)
                if downloaded:
                    macro, schematic_macro, _, representations, broken_aux_variants = _inspect_bindings_full(
                        [str(downloaded)], [directory], roots
                    )
            if not macro:
                notes.append("No healthy official macro file was verified on disk. Portal 2D metadata is retained.")
            else:
                source = "dataportal"
        elif portal.get("status"):
            notes.append("Portal lookup: " + portal["status"])
    if macro and broken_aux_variants:
        notes.append(
            f"Auxiliary macro variant(s) RT={','.join(broken_aux_variants)} reference missing image(s); "
            f"ignored because required engineering variant(s) RT={','.join(map(str, representations))} are healthy."
        )
    identity = local or (portal if portal.get("partNumber") else {})
    manufacturer = identity.get("brand") or brand
    public = exact_public(query, local, portal, manufacturer, records, brands)
    dims, dimension_sources, category, prototype = select_dimensions(query, local, portal, public, records, roles)
    reference = "reference" in dimension_sources.values()
    if reference:
        notes.append("Provisional layout dimensions from " + prototype + ". Confirm the actual envelope before installation.")
    requires_user_decision = False
    if not macro:
        if allow_procedural:
            macro = procedural_macro(directory, identity.get("partNumber") or query, dims, category, reference)
            schematic_macro = None
            source, representations = "procedural_2d", [6]
            notes.append("Vector panel outline. Front features are illustrative and do not locate wiring or mounting holes.")
        else:
            source = "needs_user_decision"
            macro = None
            schematic_macro = None
            representations = []
            requires_user_decision = True
            notes.append(
                "No healthy official 2D macro was found. Halted pending explicit user decision; "
                "pass --user-approved-procedural ONLY after the user authorizes AI datasheet-based vector drawing."
            )
    item_report = {
        "query": query, "source": source, "identitySource": "local_db" if local else "dataportal" if portal.get("partNumber")
        else "verified_catalog" if public else "unresolved",
        "partNumber": identity.get("partNumber") or (public["brand"] + "." + public["orderNumber"] if public else None),
        "orderNumber": identity.get("orderNumber") or public.get("orderNumber") or None, "brand": manufacturer or public.get("brand"),
        "variant": local.get("variant") or None, "matchKind": local.get("matchKind"),
        "dimensionsMm": dims, "dimensionSources": dimension_sources, "referenceDimensions": reference,
        "dimensionReferencePart": prototype if reference else None, "macroCategory": category,
        # Keep the local binding diagnosis visible even if a later tier repaired the deliverable.
        "macroPath": str(macro) if macro else None,
        "schematicMacroPath": str(schematic_macro) if schematic_macro else None,
        "hasRt1": 1 in representations,
        "hasRt6": 6 in representations,
        "macroHealth": local_health if local else ("ok" if macro else "missing"),
        "resolvedMacroHealth": "ok" if macro else "missing",
        "representations": representations,
        "brokenAuxVariants": broken_aux_variants,
        "requiresUserDecision": requires_user_decision,
        "localMacroHealth": local_health if local else None, "localCandidates": ties,
        "localFuzzyCandidates": fuzzy_candidates,
        "portalId": portal.get("portalId"), "portalHas2d": portal.get("has2d"), "portal": portal or None,
        "notes": notes,
        **{k: row[k] for k in ("sheet", "row", "objectId", "cell") if k in row},
    }
    if requires_user_decision:
        item_report["userDecisionOptions"] = [dict(option) for option in USER_DECISION_OPTIONS]
    return item_report


def load_local(config, explicit, queries):
    rows = {q: [] for q in queries}
    notes = []
    search_dirs = {"MD_MACROS": [], "MD_IMG": [], "MD_SYMBOLS": [], "EPLAN_DATA": []}
    if isinstance(explicit, (list, tuple)):
        explicit_paths = [p for p in explicit if p is not None]
    elif explicit is not None:
        explicit_paths = [explicit]
    else:
        explicit_paths = []
    for path in explicit_paths:
        if not path.exists():
            raise ValueError("The explicit --parts-db path does not exist")
    declared = []
    if explicit_paths:
        for path in explicit_paths:
            try:
                declared.append(discover_database(config, path))
            except NativeLibraryRequired as native:
                declared.append(native.path)
            except (OSError, ValueError) as exc:
                notes.append("Local library discovery: " + str(exc))
    else:
        try:
            declared = [discover_database(config, None)]
        except MultipleLibraries as options:
            declared = options.paths
        except NativeLibraryRequired as native:
            declared = [native.path]
        except (OSError, ValueError) as exc:
            declared = [None]
            notes.append("Local library discovery: " + str(exc))
    if not declared:
        declared = [None]
    for entry in declared:
        roots = resource_roots(config, entry)
        for key in search_dirs:
            search_dirs[key].extend(roots.get(key, []))
        if not entry or not queries:
            continue
        try:
            database = _database_path(entry)
            found = local_matches(database, queries)
        except NativeLibraryRequired as native:
            try:
                found, native_roots = snapshot_native_matches(native.path, queries, config)
            except (OSError, ValueError, RuntimeError) as exc:
                notes.append("Native library: " + str(exc))
                continue
            for key in search_dirs:
                if native_roots.get(key):
                    roots.setdefault(key, []).insert(0, Path(native_roots[key]))
                    search_dirs[key].insert(0, Path(native_roots[key]))
        except (ValueError, OSError, sqlite3.Error) as exc:
            notes.append("Local library: " + str(exc))
            continue
        for query, matches in found.items():
            rows[query].extend({**m, "_db": str(entry), "_roots": roots} for m in matches)
    return rows, {k: list(dict.fromkeys(v)) for k, v in search_dirs.items()}, notes


def main(argv=None):
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--query", nargs="+", help="Part, type, order number or local description")
    source.add_argument("--workbook", type=Path, help="Read formal procurement rows from an R01 workbook")
    parser.add_argument("--output", type=Path, required=True, help="JSON resolution report")
    parser.add_argument("--config", type=Path, help="Local JSON settings file")
    parser.add_argument("--region", choices=partscheck_match.PORTALS)
    parser.add_argument("--parts-db", type=Path, action="append", default=[],
                        help="Local .alk/.adb library, SQLite mirror or official XML export (repeatable)")
    parser.add_argument("--macro-out-dir", type=Path, help="Default: macros_2d next to the report")
    parser.add_argument("--no-online", action="store_true", help="Skip public Data Portal queries")
    parser.add_argument("--user-approved-procedural", "--allow-procedural-fallback", "--fallback-procedural",
                        dest="user_approved_procedural", action="store_true",
                        help="ONLY pass after the user explicitly authorizes AI datasheet-based procedural vector drawing")
    args = parser.parse_args(argv)
    try:
        config = load_config(args.config)
        if os.name == "nt" and (not args.parts_db or not config.values.get("eplanPlatformBin")):
            detected = init_local_config.detect_installation(config.values.get("eplanVersion") or "auto")
            config = replace(config, values={**detected, **{k: v for k, v in config.values.items() if v is not None}})
        region, brands = partscheck_match.settings(config.values, args.region)
        report_file = args.output.resolve()
        directory = (args.macro_out_dir or report_file.parent / "macros_2d").resolve()
        protected = [args.workbook, *args.parts_db, config.path, query_catalog.DEFAULT_CATALOG, query_catalog.STARTER_BOM]
        if (report_file.suffix.lower() != ".json" or args.output.is_symlink() or report_file == directory or
                any(p is not None and report_file == p.resolve() for p in protected)):
            raise ValueError("Choose a distinct .json output file")
        # Generated assets and reports must never be placed inside a native parts library.
        if any(p.suffix.lower() == ".adb" for target in (report_file, directory) for p in (target, *target.parents)):
            raise ValueError("Output directories must be outside the .adb database")
        excluded, warnings = [], []
        if args.workbook:
            checksum = partscheck_match.sha256(args.workbook)
            inputs, excluded, warnings = partscheck_match.read_workbook(args.workbook, list(partscheck_match.SHEETS))
            if partscheck_match.sha256(args.workbook) != checksum:
                raise ValueError("The workbook changed while it was being read")
            rows = []
            for row in inputs:
                if row.get("inputIssue") or not row["requestedModel"].strip():
                    excluded.append({"sheet": row["sheet"], "row": row["row"], "objectId": row["objectId"],
                                     "reason": row.get("inputIssue") or "missing_model"})
                else:
                    rows.append(row)
        else:
            rows = [{"requestedModel": q.strip(), "manufacturer": ""} for q in args.query]
            if any(not _identifier(row["requestedModel"]) for row in rows):
                raise ValueError("Empty query")
        local, roots, diagnostics = load_local(config, args.parts_db or None, [r["requestedModel"] for r in rows])
        warnings.extend(diagnostics)
        records, roles = public_index()
        catalog = None if args.no_online else PortalCatalog(region, 12, ca_bundle=config.path_for("caBundle"))
        portal_cache, asset_cache = {}, {}
        items = [resolve_item(row, local[row["requestedModel"]], catalog, brands, records, roles, roots,
                              directory, portal_cache, asset_cache, region,
                              allow_procedural=args.user_approved_procedural) for row in rows]
        summary = {"total": len(items),
                   **{key: sum(item["source"] == value for item in items) for key, value in
                      (("localDb", "local_db"), ("dataportal", "dataportal"),
                       ("procedural2d", "procedural_2d"), ("needsUserDecision", "needs_user_decision"))},
                   "brokenLocalMacros": sum(i["localMacroHealth"] not in (None, "ok") for i in items)}
        missing_for_user = [
            {
                "query": i["query"],
                "partNumber": i["partNumber"],
                "brand": i["brand"],
                "localMacroHealth": i["localMacroHealth"],
                "localFuzzyCandidates": i["localFuzzyCandidates"],
                "notes": i["notes"],
            }
            for i in items if i["source"] == "needs_user_decision"
        ]
        report = {"schemaVersion": 1, "summary": summary,
                  "fuzzySearchPerformed": True,
                  "requiresUserDecision": summary["needsUserDecision"] > 0,
                  "missingPartsForUserDecision": missing_for_user,
                  "items": items, "region": region,
                  "online": not args.no_online, "warnings": warnings, "excluded": excluded}
        partscheck_match.write_report(report_file, json.dumps(report, indent=2, ensure_ascii=False) + "\n")
        print(json.dumps(summary, ensure_ascii=False))
    except (OSError, ValueError, RuntimeError, ET.ParseError, sqlite3.Error, BadZipFile) as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 2
    return 3 if summary["needsUserDecision"] > 0 else 0


def _shared_native_reader(path):
    """Open for read while allowing every existing or future reader, writer and deleter."""
    if os.name != "nt":
        return path.open("rb")
    import ctypes
    from ctypes import wintypes
    import msvcrt
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    create = kernel.CreateFileW
    create.argtypes = (wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, wintypes.LPVOID,
                       wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE)
    create.restype = wintypes.HANDLE
    share_read_write_delete = 1 | 2 | 4
    sequential_no_reparse = 0x08000000 | 0x00200000
    handle = create(str(path), 0x80000000, share_read_write_delete, None, 3, sequential_no_reparse, None)
    if handle == ctypes.c_void_p(-1).value:
        raise OSError("Native source is in use or unreadable: " + path.name)
    try:
        fd = msvcrt.open_osfhandle(handle, os.O_RDONLY | os.O_BINARY)
    except OSError:
        kernel.CloseHandle(wintypes.HANDLE(handle))
        raise
    return os.fdopen(fd, "rb")


def snapshot_native_matches(db, queries, config):
    """Read an EPLAN file library via the 2027 snapshot worker on a private copy."""
    import codecs
    import shutil
    import stat
    import subprocess
    import tempfile

    db = Path(db).absolute()
    storage = db.with_suffix(".adb")
    if db.suffix.lower() != ".alk" or db.resolve() != db or storage.resolve() != storage:
        raise ValueError("Expected a physical .alk with an adjacent same-name .adb directory.")
    if not storage.is_dir() or not (storage / "ArticleLibrary.eod").is_file():
        raise ValueError("Native parts library is missing its ArticleLibrary.eod data table.")

    def inventory():
        # Walk physical entries directly. A native storage link could reopen another database.
        files = {}
        pending = [storage, db]
        while pending:
            path = pending.pop()
            info = path.lstat()
            if (stat.S_ISLNK(info.st_mode) or
                    getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT):
                raise ValueError("Native library contains a redirected storage entry: " + path.name)
            if stat.S_ISDIR(info.st_mode):
                pending.extend(path.iterdir())
            elif not stat.S_ISREG(info.st_mode):
                raise ValueError("Native library contains an unsupported storage entry: " + path.name)
            elif path.suffix.lower() == ".lck":
                if (info.st_size != 4 or not path.with_suffix(".eod").is_file() or
                        not path.with_suffix(".eox").is_file()):
                    raise ValueError("Unrecognized native library lock marker: " + path.name)
            elif path != db and path.suffix.lower().endswith("lk"):
                raise ValueError("Embedded storage descriptor needs an independently verified target: " + path.name)
            files[path] = (info.st_mode, info.st_size, info.st_mtime_ns, info.st_ino)
        return files

    configured_runtime = config.path_for("bridgeRoot")
    runtime = configured_runtime or SKILL_ROOT / "runtime" / "local-bin"
    launcher = runtime / "NativeLauncher.exe"
    required = (launcher, runtime / "ProductionMergeWorker.dll", runtime / "Eplan.EplApi.Starteru.dll")
    has_local_runtime = all(path.is_file() for path in required)

    bins = [config.path_for("eplanPlatformBin", env="EPLAN_PLATFORM_BIN"),
            config.path_for("eplanVariantBin", env="EPLAN_VARIANT_BIN")]
    paths_file = runtime / "eplan-runtime.paths"
    runtime_version = None
    if has_local_runtime and paths_file.is_file():
        paths = paths_file.read_text(encoding="utf-8-sig").splitlines()
        if len(paths) != 3 or not preflight_env.VERSION_PATTERN.fullmatch(paths[0]):
            raise ValueError("The installed native snapshot runtime does not identify a valid EPLAN version.")
        runtime_version = paths[0]
        for index in range(2):
            if bins[index] is None:
                bins[index] = Path(paths[index + 1])

    requested = os.environ.get("EPLAN_VERSION") or config.values.get("eplanVersion", "auto")
    detected_build = bins[0].parent.name if bins[0] and bins[0].parent else None
    version_hint = (
        detected_build
        if (detected_build and preflight_env.VERSION_PATTERN.fullmatch(detected_build))
        else (runtime_version or (str(requested) if requested != "auto" else None))
    )
    version_family = (
        version_hint.split(".")[0]
        if version_hint and preflight_env.VERSION_PATTERN.fullmatch(version_hint)
        else None
    )
    xml_guidance = (
        "Export the parts library from EPLAN (Master data -> Parts -> Management -> Extras -> Export -> XML) "
        "and pass --parts-db <exported-parts.xml>, or compile a local runtime with "
        "scripts/bootstrap_runtime.py --rebuild."
    )

    stage_assets = {}
    if not has_local_runtime:
        if configured_runtime is not None:
            raise ValueError(
                f"The configured bridgeRoot lacks NativeLauncher, snapshot worker or Starter assembly "
                f"for EPLAN {version_hint or 'unknown'}. {xml_guidance}"
            )
        if version_family and version_family != "2027":
            raise ValueError(
                f"No native snapshot worker is installed for EPLAN {version_hint} "
                f"(shipped prebuilt binaries target EPLAN 2027 only). {xml_guidance}"
            )
        if __package__:
            from .privacy_audit import verified_prebuilt
        else:
            from privacy_audit import verified_prebuilt
        verified = verified_prebuilt(SKILL_ROOT / "runtime" / "prebuilt" / "eplan2027", require_complete=True)
        for name in ("NativeLauncher.exe", "NativeLauncher.exe.config", "ProductionMergeWorker.dll"):
            stage_assets[name] = verified[name]
    if not all(path and path.is_absolute() and path.is_dir() for path in bins):
        label = f"EPLAN {version_hint}" if version_hint else "EPLAN"
        raise ValueError(f"The {label} Platform and Electric P8 Bin pair is missing. Check the runtime setup.")
    platform, variant = bins
    build = platform.parent.name
    if (not preflight_env.VERSION_PATTERN.fullmatch(build) or build != variant.parent.name or
            (runtime_version and build != runtime_version and not build.startswith(runtime_version + ".")) or
            (stage_assets and not build.startswith("2027")) or
            (requested != "auto" and not (build == requested or build.startswith(str(requested) + ".")))):
        if stage_assets and preflight_env.VERSION_PATTERN.fullmatch(build) and not build.startswith("2027"):
            raise ValueError(
                f"No native snapshot worker is installed for EPLAN {build} "
                f"(shipped prebuilt binaries target EPLAN 2027 only). {xml_guidance}"
            )
        raise ValueError(f"The snapshot worker requires matching EPLAN Platform and Electric P8 versions (found {build}).")
    starter = platform / "Eplan.EplApi.Starteru.dll"
    if not starter.is_file():
        raise ValueError("The selected Platform Bin is missing the EPLAN Starter assembly.")

    def check_descriptor(raw):
        codec = "utf-16" if raw.startswith((codecs.BOM_UTF16_LE, codecs.BOM_UTF16_BE)) else "utf-8-sig"
        try:
            lines = raw.decode(codec).splitlines()
        except UnicodeError as error:
            raise ValueError("Unrecognized native .alk descriptor encoding.") from error
        if (len(lines) != 2 or lines[0].casefold() != storage.name.casefold() or
                not re.fullmatch(r"[0-9]+(?:\.[0-9]+)*", lines[1])):
            raise ValueError("The .alk descriptor must name only its adjacent .adb and a numeric schema version.")

    def hash_stream(stream, output=None):
        digest = hashlib.sha256()
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
            if output is not None:
                output.write(block)
        return digest.hexdigest()

    before = inventory()
    if db not in before or before[db][1] > 16384:
        raise ValueError("Unsupported native .alk descriptor size.")
    with _shared_native_reader(db) as descriptor:
        check_descriptor(descriptor.read(16385))
    if Path(tempfile.gettempdir()).resolve().is_relative_to(storage):
        raise ValueError("The snapshot temporary directory cannot be inside the source library.")
    with tempfile.TemporaryDirectory(prefix="parts-snapshot-") as temp:
        job = Path(temp).resolve()
        if stage_assets:
            host = job / "host"
            host.mkdir()
            stage_assets[starter.name] = starter
            for name, source_file in stage_assets.items():
                shutil.copyfile(source_file, host / name)
            launcher = host / "NativeLauncher.exe"
        copied = job / db.name
        digests = {}
        for path, stamp in before.items():
            target = job / path.relative_to(db.parent)
            if stat.S_ISDIR(stamp[0]):
                target.mkdir(parents=True, exist_ok=True)
                continue
            with _shared_native_reader(path) as source:
                live = os.fstat(source.fileno())
                if (live.st_mode, live.st_size, live.st_mtime_ns, live.st_ino) != stamp:
                    raise ValueError("Native parts library changed before its file could be copied.")
                if path.suffix.lower() == ".lck":
                    # A stable marker records on-disk state; it does not prove the live DB is closed.
                    marker = source.read(5)
                    if len(marker) != 4 or int.from_bytes(marker, "big") == 0:
                        raise ValueError("Unrecognized native library lock marker: " + path.name)
                    digests[path] = hashlib.sha256(marker).hexdigest()
                else:
                    with target.open("xb") as output:
                        digests[path] = hash_stream(source, output)
        # Recheck contents independently, including same-size changes with a restored timestamp.
        if inventory() != before:
            raise ValueError("Native parts library changed while taking its snapshot.")
        for path, expected in digests.items():
            with _shared_native_reader(path) as source:
                if hash_stream(source) != expected:
                    raise ValueError("Native parts library file changed during capture: " + path.name)
        check_descriptor(copied.read_bytes())
        if inventory() != before:
            raise ValueError("Native parts library changed during copy verification.")

        plan = job / "native-plan.xml"
        ET.ElementTree(ET.Element("nativePlan", operation="snapshot", database=str(copied))).write(
            plan, encoding="utf-8", xml_declaration=True)
        try:
            process = subprocess.run([str(launcher), "merge", str(plan), "--platform-bin", str(platform),
                                      "--variant-bin", str(variant)], cwd=job, stdin=subprocess.DEVNULL,
                                     stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, timeout=240, check=False,
                                     creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        except (OSError, subprocess.TimeoutExpired) as error:
            raise ValueError(f"Could not complete the EPLAN {build} snapshot host: " + str(error)) from error
        report_path = job / "native-result.xml"
        if not report_path.is_file():
            diagnostic = (process.stderr or b"").decode("utf-8", errors="replace").strip()[:400]
            raise ValueError(f"EPLAN {build} snapshot host returned no report (exit {process.returncode}): {diagnostic}")
        try:
            report = ET.parse(report_path).getroot()
        except ET.ParseError as error:
            raise ValueError("Invalid native parts snapshot result XML.") from error
        if (process.returncode or report.tag != "nativeMergeResult" or report.get("operation") != "snapshot" or
                report.get("success") != "true" or report.get("ownHostExited") != "true" or
                report.findtext("database") != str(copied) or report.find("selectedDatabaseAtStart") is None or
                report.find("selectedDatabaseAtEnd") is None or
                report.findtext("selectedDatabaseAtStart") != report.findtext("selectedDatabaseAtEnd")):
            stage = report.find("error")
            reason = (stage.get("stage", "") + ": " + stage.get("diagnostic", "")) if stage is not None else "invalid snapshot receipt"
            raise ValueError(f"EPLAN {build} did not verify the private parts snapshot: " + reason)
        export = job / "all-items.xml"
        # Only the snapshot header is needed, even for very large libraries.
        try:
            with (job / "snapshot.xml").open("rb") as header:
                _, snapshot = next(ET.iterparse(header, events=("start",)))
        except (ET.ParseError, StopIteration) as error:
            raise ValueError("Invalid native parts snapshot identity XML.") from error
        with export.open("rb") as stream:
            export_hash = hash_stream(stream)
        if (snapshot.tag != "snapshot" or snapshot.get("database") != str(copied) or
                snapshot.get("exportSha256", "").lower() != export_hash):
            raise ValueError("The native snapshot identity or export checksum did not match.")
        matches = local_matches(export, queries)
        if inventory() != before:
            raise ValueError("The source library changed before its snapshot was read back.")
        path_map = {p.get("variable"): p.get("value") for p in report.findall("./pathMap/path")
                    if p.get("variable") in {"MD_MACROS", "MD_IMG", "MD_DOCUMENTS", "MD_PARTS"} and p.get("value")}
        return matches, path_map


def _portal_bridge_modules():
    """Import only the shipped download and manifest verification helpers on demand."""
    from importlib import import_module

    pipeline = SKILL_ROOT / "runtime" / "dataportal-bridge" / "pipeline"
    original = sys.path[:]
    try:
        sys.path.insert(0, str(pipeline))
        bridge = import_module("run_excel_to_library")
        verifier = import_module("import_online")
    finally:
        sys.path[:] = original
    if any(Path(module.__file__).resolve().parent != pipeline.resolve() for module in (bridge, verifier)):
        raise ValueError("Unexpected download bridge location.")
    return bridge, verifier


def _publish_official_macro(source, package_files, resources, verifier, directory, portal_id):
    """Publish the verified drawing and only its bound pictures as a self-contained asset."""
    import shutil
    import tempfile

    tree = normalize_2d_macro.load(source)
    pictures = {}
    for node in tree.iter():
        image_ref = normalize_2d_macro.image_reference(node)
        references = [(key, value) for key, value in node.attrib.items()
                      if value == image_ref or ((key.casefold() in {"filename", "file", "path", "src", "href", "a1671"}
                          or value.lstrip().startswith("$(")) and normalize_2d_macro.IMAGE_SUFFIX.search(value.strip()))]
        if node.text and normalize_2d_macro.IMAGE_SUFFIX.search(node.text.strip()):
            references.append((None, node.text.strip()))
        for key, value in references:
            if not value:
                continue
            # Only this package's checked picture manifest can satisfy an image reference.
            ref = verifier.resolve_resource("P_ARTICLE_PICTUREFILE", value, resources, package_files)
            if not ref or "path" not in ref:
                raise ValueError("The official macro picture is absent from its package.")
            path = Path(ref["path"])
            filename = ref["sha256"] + path.suffix.lower()
            pictures[filename] = path
            if key is None:
                node.text = filename
            else:
                node.set(key, filename)

    with tempfile.TemporaryDirectory(dir=directory) as tmp:
        staged = Path(tmp) / "asset"
        staged.mkdir()
        macro = staged / "device.ema"
        if pictures:
            tree.write(macro, encoding="utf-8", xml_declaration=True)
            for name, path in pictures.items():
                shutil.copyfile(path, staged / name)
                if verifier.digest(staged / name) != name.split(".")[0]:
                    raise ValueError("The official picture changed while publishing.")
        else:
            shutil.copyfile(source, macro)
        state, representations = macro_health(macro, {"MD_IMG": [staged], "MD_MACROS": [staged]})
        if state != "ok":
            raise ValueError("The official macro lacks a usable representation or picture.")
        # Picture hashes are in the rewritten PXF, so this name also identifies its dependencies.
        final = directory / ("official-" + str(portal_id) + "-" + verifier.digest(macro)[:24])
        if not final.exists():
            try:
                staged.rename(final)
            except OSError:
                if not final.is_dir():
                    raise
        if staged.exists():  # Existing content-addressed asset from a previous/concurrent run.
            if final.is_symlink() or not final.is_dir():
                raise ValueError("Occupied official asset path.")
            for entry in staged.iterdir():
                existing = final / entry.name
                if existing.is_symlink() or not existing.is_file() or verifier.digest(entry) != verifier.digest(existing):
                    raise ValueError("Conflicting published official asset.")
        return final / macro.name, representations


def fetch_official_asset(portal, region, directory):
    """Download one exact CN main package using an existing licensed bridge. Never import into a library."""
    import tempfile

    number = portal.get("partNumber")
    portal_id = portal.get("portalId")
    if (region != "cn" or portal.get("status") != "matched" or portal.get("has2d") is not True
            or type(portal_id) is not int or portal_id <= 0 or not isinstance(number, str) or not number.strip()):
        return None, {}, "No eligible exact CN portal package."
    if os.name != "nt":
        return None, {}, "The signed-in EPLAN download bridge requires Windows."
    try:
        bridge, verifier = _portal_bridge_modules()
        status = bridge.discover_bridge()
    except (ImportError, OSError, RuntimeError, ValueError):
        return None, {}, "A unique registered EPLAN download bridge was unavailable."

    dims = {}
    try:
        directory = Path(directory).resolve()
        with tempfile.TemporaryDirectory(prefix="eplan-portal-") as tmp:
            scratch = Path(tmp)
            result = {"jobs": [], "downloadResults": []}
            # With exactly one ID this helper never splits/retries the download. It also
            # verifies the persisted job, portal license, HTTP status and expected main ID.
            bridge.download(status["pid"], {portal_id: number}, result, scratch / "job.json")
            report, = result["downloadResults"]
            stage = scratch / "verified"
            evidence = verifier.prepare([Path(report)], stage)
            files = evidence["files"]
            parts = []
            for entry in files:
                if entry["type"] == "partxml":
                    parts.extend(row for row in _xml_rows(Path(entry["path"]))
                                 if row.get("partNumber") == number)
            if portal.get("variant"):
                parts = [r for r in parts if str(r.get("variant", "")) == str(portal["variant"])]
            if len(parts) != 1:
                return None, {}, "The portal package lacks one unambiguous matching article variant."
            row = parts[0]
            for field in ("orderNumber", "brand"):
                if row.get(field) and portal.get(field) and _identifier(row[field]) != _identifier(portal[field]):
                    return None, {}, "The downloaded article identity differs from the exact portal match."
            dims = {axis: mm for axis in ("width", "height", "depth")
                    if (mm := _dimension(row.get(axis))) is not None}
            bindings = [row.get(k) for k in ("groupMacro", "macro", *(k for k in row if k.startswith("macro_")))]
            usable = []
            resources = stage / "resources"
            directory.mkdir(parents=True, exist_ok=True)
            for value in dict.fromkeys(filter(None, bindings)):
                try:
                    ref = verifier.resolve_resource("P_ARTICLE_MACRO", value, resources, files)
                    if not ref or "path" not in ref or Path(ref["path"]).suffix.casefold() != ".ema":
                        continue
                    source = Path(ref["path"])
                    # Prefer a validated RT=6 to an RT=1 if both were bound on this article.
                    views = normalize_2d_macro.load(source).getroot()
                    rank = 0 if any(v.get("MacroFuncType") == "6" for v in views) else 1
                    usable.append((rank, source))
                except (OSError, ValueError, LookupError, ET.ParseError):
                    continue
            for _, source in sorted(usable, key=lambda item: item[0]):
                try:
                    macro, _ = _publish_official_macro(source, files, resources, verifier, directory, portal_id)
                    return macro, dims, "Verified the licensed portal package and its bound macro and pictures."
                except (OSError, ValueError, LookupError, ET.ParseError):
                    continue
            return None, dims, "The exact licensed package has no usable bound 2D macro."
    except (OSError, ValueError, KeyError, TypeError, RuntimeError, ET.ParseError) as error:
        # The bridge owns the persisted download job, including its license result. Do not
        # resubmit an ambiguous timeout or expose local job directories in diagnostics.
        return None, dims, "Official package download or validation did not close (" + type(error).__name__ + ")."


if __name__ == "__main__":
    raise SystemExit(main())

