"""Match full model numbers against the public EPLAN Data Portal catalog.

Workbook mode reads formal procurement rows from an R01 input file. The report
separates unresolved identities from unique matches and optional 2D metadata.
"""

from __future__ import annotations

import argparse
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
from http.client import HTTPException
import json
import math
import os
from pathlib import Path
import re
import ssl
import sys
from tempfile import NamedTemporaryFile
import time
from urllib.error import HTTPError, URLError
from urllib.parse import quote, urlencode, urlsplit
from urllib.request import HTTPSHandler, HTTPRedirectHandler, Request, build_opener
from zipfile import BadZipFile

if __package__:
    from ._common import DEFAULT_PORTAL_REGION, SKILL_ROOT, configure_stdio, load_config
    from .inspect_intake import GENERIC_CABLE, cell_text, read_aliases, require_openpyxl, sha256
else:
    from _common import DEFAULT_PORTAL_REGION, SKILL_ROOT, configure_stdio, load_config
    from inspect_intake import GENERIC_CABLE, cell_text, read_aliases, require_openpyxl, sha256


PORTALS = {
    "cn": "https://dataportal.eplan.com.cn/api",
    "global": "https://dataportal.eplan.com/api",
}
BRAND_CODES = {
    # Major PLC / switchgear / industrial automation brands (40+ canonical codes)
    "SIE": "SIE", "SIEMENS": "SIE", "西门子": "SIE",
    "SE": "SE", "SCHNEIDER": "SE", "SCHNEIDER ELECTRIC": "SE", "TELEMECANIQUE": "SE",
    "施耐德": "SE", "施耐德电气": "SE",
    "PXC": "PXC", "PHOENIX": "PXC", "PHOENIX CONTACT": "PXC", "菲尼克斯": "PXC", "菲尼克斯电气": "PXC",
    "ABB": "ABB", "ABB STOTZ-KONTAKT": "ABB", "爱必比": "ABB",
    "OMRON": "OMRON", "OMR": "OMRON", "欧姆龙": "OMRON",
    "PILZ": "PILZ", "皮尔兹": "PILZ",
    "MW": "MW", "MWP": "MW", "MEAN WELL": "MW", "MEANWELL": "MW", "明纬": "MW",
    "RIT": "RIT", "RITTAL": "RIT", "威图": "RIT",
    "INO": "INO", "INOVANCE": "INO", "汇川": "INO", "汇川技术": "INO",
    "WAGO": "WAGO", "万可": "WAGO",
    "AB": "AB", "RA": "AB", "ROCKWELL": "AB", "ROCKWELL AUTOMATION": "AB",
    "ALLEN-BRADLEY": "AB", "ALLEN BRADLEY": "AB", "罗克韦尔": "AB", "艾伦布拉德利": "AB",
    "MIT": "MIT", "MEL": "MIT", "MITSUBISHI": "MIT", "MITSUBISHI ELECTRIC": "MIT",
    "三菱": "MIT", "三菱电机": "MIT",
    "KEY": "KEY", "KEYENCE": "KEY", "基恩士": "KEY",
    "SMC": "SMC", "速睦喜": "SMC",
    "FESTO": "FESTO", "FES": "FESTO", "费斯托": "FESTO",
    "BEC": "BEC", "BECKHOFF": "BEC", "倍福": "BEC",
    "WEI": "WEI", "WEIDMULLER": "WEI", "WEIDMUELLER": "WEI", "WEIDMÜLLER": "WEI", "魏德米勒": "WEI",
    "EAT": "EAT", "EATON": "EAT", "MOELLER": "EAT", "EATON MOELLER": "EAT", "伊顿": "EAT", "穆勒": "EAT",
    "CHINT": "CHINT", "正泰": "CHINT", "正泰电器": "CHINT",
    "DLX": "DLX", "DELIXI": "DLX", "DELIXI ELECTRIC": "DLX", "德力西": "DLX", "德力西电气": "DLX",
    "DEL": "DEL", "DELTA": "DEL", "DELTA ELECTRONICS": "DEL", "台达": "DEL", "台达电子": "DEL",
    "YAS": "YAS", "YASKAWA": "YAS", "YASKAWA ELECTRIC": "YAS", "安川": "YAS", "安川电机": "YAS",
    "SICK": "SICK", "西克": "SICK", "施克": "SICK",
    "IFM": "IFM", "IFM ELECTRONIC": "IFM", "易福门": "IFM",
    "TURCK": "TURCK", "图尔克": "TURCK",
    "PF": "PF", "P+F": "PF", "PEPPERL+FUCHS": "PF", "PEPPERL & FUCHS": "PF",
    "PEPPERL FUCHS": "PF", "倍加福": "PF",
    "WIE": "WIE", "WIELAND": "WIE", "WIELAND ELECTRIC": "WIE", "威琅": "WIE", "威琅电气": "WIE",
    "HAR": "HAR", "HARTING": "HAR", "浩亭": "HAR",
    "MOXA": "MOXA", "摩莎": "MOXA",
    "SEW": "SEW", "SEW-EURODRIVE": "SEW", "SEW EURODRIVE": "SEW", "赛威": "SEW",
    "DAN": "DAN", "DANFOSS": "DAN", "丹佛斯": "DAN",
    "BR": "BR", "B&R": "BR", "B&R AUTOMATION": "BR", "B&R INDUSTRIAL AUTOMATION": "BR",
    "BERNECKER+RAINER": "BR", "贝加莱": "BR",
    "PAN": "PAN", "PANASONIC": "PAN", "松下": "PAN", "松下电器": "PAN",
    "FUJI": "FUJI", "FUJI ELECTRIC": "FUJI", "富士": "FUJI", "富士电机": "FUJI",
    "FIN": "FIN", "FINDER": "FIN", "芬德": "FIN",
    "IDEC": "IDEC", "和泉": "IDEC", "和泉电气": "IDEC",
    "LEG": "LEG", "LEGRAND": "LEG", "罗格朗": "LEG",
    "AUT": "AUT", "AUTONICS": "AUT", "奥托尼克斯": "AUT",
    "LS": "LS", "LSIS": "LS", "LS ELECTRIC": "LS", "LS INDUSTRIAL SYSTEMS": "LS", "LS产电": "LS", "产电": "LS",
    "BALLUFF": "BALLUFF", "BAL": "BALLUFF", "巴鲁夫": "BALLUFF",
    "LAPP": "LAPP", "LAPP KABEL": "LAPP", "缆普": "LAPP",
    "MURR": "MURR", "MURRELEKTRONIK": "MURR", "穆尔": "MURR", "穆尔电子": "MURR",
    "BANNER": "BANNER", "BANNER ENGINEERING": "BANNER", "邦纳": "BANNER",
    "LENZE": "LENZE", "伦茨": "LENZE",
    "KUKA": "KUKA", "库卡": "KUKA",
    "FANUC": "FANUC", "发那科": "FANUC",
    "SCHMERSAL": "SCHMERSAL", "SCHM": "SCHMERSAL", "施迈赛": "SCHMERSAL",
    "PULS": "PULS", "普尔世": "PULS",
    "HIRSCHMANN": "HIRSCHMANN", "HIR": "HIRSCHMANN", "赫斯曼": "HIRSCHMANN",
    "PROFACE": "PROFACE", "PRO-FACE": "PROFACE", "普洛菲斯": "PROFACE",
    "WEINTEK": "WEINTEK", "WEINVIEW": "WEINTEK", "威纶通": "WEINTEK",
    "AIRTAC": "AIRTAC", "亚德客": "AIRTAC",
    "NADER": "NADER", "良信": "NADER", "良信电器": "NADER",
    "TE": "TE", "TE CONNECTIVITY": "TE", "TYCO": "TE", "泰科": "TE",
    "EMERSON": "EMERSON", "艾默生": "EMERSON",
    "ENDRESS": "ENDRESS", "E+H": "ENDRESS", "ENDRESS+HAUSER": "ENDRESS", "恩德斯豪斯": "ENDRESS",
    "HONEYWELL": "HONEYWELL", "霍尼韦尔": "HONEYWELL",
}
_CORP_PARENS = re.compile(r"[\(（][^()（）]{1,24}[\)）]\s*$")
_CORP_SUFFIX = re.compile(
    r"(?:[\s,./&-]+(?:"
    r"co\.?\s*,?\s*ltd\.?|gmbh\s*&?\s*co\.?\s*kg|se\s*&?\s*co\.?\s*kg|co\.?\s*kg|"
    r"gmbh|ag|kg|se|a/s|inc\.?|ltd\.?|llc|corp\.?|corporation|"
    r"s\.?a\.?s?\.?|n\.?v\.?|b\.?v\.?|k\.?k\.?|pte\.?\s*ltd\.?|plc|group|enterprises?|"
    r"electric(?:al)?|electronics?|automation|controls?|industrial|industries|technolog(?:y|ies)|systems?|"
    r"china|holding(?:s)?"
    r")|(?:"
    r"股份有限公司|有限责任公司|有限公司|电气|电器|电子|自动化|控制|工业|科技|技术|集团|中国"
    r"))\s*$",
    re.IGNORECASE,
)


def _follow_brand_alias(code: str, brands: dict[str, str]) -> str:
    seen: set[str] = set()
    current = code
    while current in brands and brands[current] != current and current not in seen:
        seen.add(current)
        current = brands[current]
    return current


def normalize_brand(name: str, brands: dict[str, str] = BRAND_CODES, known_codes: set[str] | None = None) -> str | None:
    """Resolve a manufacturer name or supplier code after stripping corporate suffixes."""
    raw = re.sub(r"\s+", " ", str(name or "").strip()).upper()
    if not raw:
        return None
    if raw in brands:
        return _follow_brand_alias(brands[raw], brands)
    known = {code.upper() for code in known_codes} if known_codes else set()
    if raw in known:
        return raw
    candidate = raw
    for _ in range(6):
        stripped = _CORP_PARENS.sub("", candidate).strip(" ,./-&")
        if stripped and stripped != candidate:
            candidate = stripped
        else:
            stripped = _CORP_SUFFIX.sub("", candidate).strip(" ,./-&")
            if not stripped or stripped == candidate:
                break
            candidate = stripped
        if candidate in brands:
            return _follow_brand_alias(brands[candidate], brands)
        if candidate in known:
            return candidate
    return None
SHEETS = {
    "器件": ("器件ID*", "型号/母版部件键", "品牌", "型号状态*"),
    "箱柜": ("箱号/位置号*", "柜体型号"),
    "电缆网络": ("电缆/链路ID*", "线型/完整预制型号"),
}
PARTSCHECK_QUERY = "?exact=1&allow_multiple_results=true"
BATCH_SIZE = 50
REQUEST_HEADERS = {"Accept": "application/json", "User-Agent": "EPLAN-Engineering-Skill/1.0"}
PLACEHOLDERS = ("待定", "待选", "定制", "系列", "按附件", "见附件", "专用线", "TBD")
TWO_D_MARKER = "2d_graphical_data"
RETRY_HTTP_CODES = {429, 502, 503, 504}
RETRY_DELAYS = (1, 2)


def parse_args(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--workbook", type=Path, help="Read formal rows from an R01 .xlsx workbook.")
    source.add_argument("--model", nargs="+", help="Query one or more exact catalog model numbers.")
    parser.add_argument("--brand", help="Manufacturer name or supplier code for --model.")
    parser.add_argument("--output", type=Path, help="Write a JSON match plan, or use stdout if omitted.")
    parser.add_argument("--region", choices=PORTALS, help="Catalog region, default cn unless configured.")
    parser.add_argument("--sheet", choices=SHEETS, action="append", help="Limit workbook input to these sheets.")
    parser.add_argument("--batch-partscheck", action="store_true", help="Query in groups of 50 with GET fallback.")
    parser.add_argument("--check-2d", action="store_true", help="Check catalog 2D applicability for exact candidates.")
    parser.add_argument("--concurrency", type=int, default=6, help="Concurrent 2D requests, 1 to 16 (default 6).")
    parser.add_argument("--cache-file", type=Path, help="Optional local 2D metadata cache outside this repository.")
    parser.add_argument("--cache-ttl-hours", type=float, default=24, help="Lifetime of cached 2D results (default 24 h).")
    parser.add_argument("--config", type=Path, help="Use this JSON file instead of discovering a local configuration.")
    parser.add_argument("--ca-bundle", type=Path, help="Add trusted PEM certificates for HTTPS without replacing system roots.")
    parser.add_argument("--timeout", type=float, default=25.0, help="HTTP request timeout, in seconds.")
    args = parser.parse_args(argv)
    if args.sheet and not args.workbook:
        parser.error("--sheet is only available with --workbook")
    if args.brand is not None and not args.model:
        parser.error("--brand is only available with --model")
    if args.timeout <= 0 or not math.isfinite(args.timeout):
        parser.error("--timeout must be a finite positive number")
    if not 1 <= args.concurrency <= 16:
        parser.error("--concurrency must be between 1 and 16")
    if not math.isfinite(args.cache_ttl_hours) or args.cache_ttl_hours < 0:
        parser.error("--cache-ttl-hours must be finite and nonnegative")
    if args.cache_file and not args.check_2d:
        parser.error("--cache-file requires --check-2d")
    return args


def settings(config, region_arg):
    region = region_arg or os.environ.get("EPLAN_PORTAL_REGION", "").strip() or config.get("portalRegion", DEFAULT_PORTAL_REGION)
    if not isinstance(region, str) or region not in PORTALS:
        raise ValueError("Portal region must be cn or global (check --region, EPLAN_PORTAL_REGION, and portalRegion).")
    overrides = config.get("brandAliases", {})
    if not isinstance(overrides, dict):
        raise ValueError("brandAliases must map manufacturer names to supplier codes.")
    brands = BRAND_CODES.copy()
    for alias, code in overrides.items():
        if not alias.strip() or not isinstance(code, str) or not re.fullmatch(r"[A-Za-z0-9_-]+", code):
            raise ValueError("Each brand alias must have a name and a valid supplier code.")
        brands[alias.strip().upper()] = code.upper()
    return region, brands


def formula(value):
    return isinstance(value, str) and value.startswith("=")


def read_workbook(path, selected_sheets, *, include_cable_specs=False):
    openpyxl = require_openpyxl()
    try:
        workbook = openpyxl.load_workbook(path, read_only=True, data_only=False, keep_links=False)
    except openpyxl.utils.exceptions.InvalidFileException as error:
        raise ValueError(str(error)) from error
    items, excluded, warnings = [], [], []
    try:
        aliases = read_aliases(workbook, warnings)
        for name in selected_sheets:
            if name not in workbook.sheetnames:
                warnings.append({"sheet": name, "reason": "sheet_missing"})
                continue
            sheet = workbook[name]
            columns = SHEETS[name]
            header = [cell_text(value) for value in next(sheet.iter_rows(min_row=6, max_row=6, values_only=True), ())]
            counts = Counter(filter(None, header))
            if any(count > 1 for count in counts.values()):
                raise ValueError(f"{name}: duplicate R01 header at row 6.")
            required = ("记录状态*", *columns)
            if missing := [key for key in required if key not in counts]:
                raise ValueError(f"{name}: missing R01 headers: {', '.join(missing)}")
            offsets = {label: index for index, label in enumerate(header) if label}
            automatic = {index for index, label in enumerate(header) if label.endswith("（自动）")}
            start = len(items)
            object_ids = Counter()
            for number, cells in enumerate(sheet.iter_rows(min_row=7, values_only=True), start=7):
                if not any(cell_text(value) for index, value in enumerate(cells) if index not in automatic):
                    continue
                state = cell_text(cells[offsets["记录状态*"]])
                origin = {"sheet": name, "row": number, "recordStatus": state}
                if state != "正式":
                    excluded.append({**origin, "reason": "not_formal"})
                    continue
                raw_id, raw_model = (cells[offsets[column]] for column in columns[:2])
                object_id, model = cell_text(raw_id), cell_text(raw_model)
                origin.update({"objectId": object_id, "sourceKind": "formal"})
                item = {
                    **origin,
                    "cell": f"{openpyxl.utils.get_column_letter(offsets[columns[1]] + 1)}{number}",
                    "manufacturer": "", "modelStatus": "", "rawModel": model, "requestedModel": model,
                }
                if include_cable_specs and name == "电缆网络":
                    for key, column in (("length", "实际路径长度 m"), ("wireCount", "总芯数")):
                        index = offsets.get(column)
                        item[key] = cell_text(cells[index]) if index is not None else ""
                issue = None
                if not object_id or object_id.upper().startswith("EX_") or formula(raw_id):
                    issue = "invalid_formal_id"
                elif formula(raw_model):
                    issue = "formula_input_requires_review"
                object_ids[object_id] += 1
                if name == "器件":
                    brand, status = (cells[offsets[column]] for column in columns[2:])
                    item.update(manufacturer=cell_text(brand), modelStatus=cell_text(status))
                    if not issue:
                        issue = resolve_device_model(item, brand, status, aliases)
                    accessory = offsets.get("配套附件型号/附件ID")
                    if accessory is not None and cell_text(cells[accessory]):
                        warnings.append({**origin, "field": "配套附件型号/附件ID",
                                         "reason": "mixed_accessory_or_attachment_requires_review"})
                elif model.endswith("_REF") and not issue:
                    issue = "reference_requires_explicit_selection"
                item["inputIssue"] = issue
                items.append(item)
            for item in items[start:]:
                if item["objectId"] and object_ids[item["objectId"]] > 1:
                    item["inputIssue"] = "duplicate_formal_id"
    finally:
        workbook.close()
    return items, excluded, warnings


def resolve_device_model(item, brand, status, aliases):
    if formula(brand) or formula(status):
        return "formula_input_requires_review"
    if item["modelStatus"] == "待选型":
        return "selection_pending"
    if item["modelStatus"] == "引用母版":
        key = item["rawModel"]
        alias = aliases.get(key)
        if not alias:
            return "invalid_or_unknown_reference"
        item["requestedModel"] = alias["model"]
        item["resolvedFrom"] = {"sheet": "默认规则", "key": key, "cell": alias["cell"]}
    elif item["modelStatus"] != "已确定":
        return "model_status_requires_review"
    elif item["rawModel"].endswith("_REF"):
        return "reference_requires_explicit_selection"
    return None


def validate_model(item):
    model = item["requestedModel"]
    if item.get("inputIssue"):
        return item["inputIssue"]
    if not model:
        return "missing_model"
    if formula(model) or any(character in model for character in "\n\r\t;；|、"):
        return "multiple_or_invalid_models"
    if GENERIC_CABLE.match(model) or any(word in model.upper() for word in PLACEHOLDERS):
        return "incomplete_model"
    if not any(character.isdigit() for character in model):
        return "model_requires_review"
    return None


def attributes(entry):
    result = entry.get("attributes", entry) if isinstance(entry, dict) else None
    if not isinstance(result, dict):
        raise ValueError("Unexpected catalog record.")
    return result


def result_rows(payload):
    rows = payload.get("data") if isinstance(payload, dict) else payload
    if not isinstance(rows, list):
        raise ValueError("Unexpected partscheck response shape.")
    return rows


def normalize_matches(model, rows, method, status):
    exact = {}
    rejected = 0
    model_key = cell_text(model).casefold()
    for entry in rows:
        fields = attributes(entry)
        identity = tuple(cell_text(fields.get(key)) for key in ("partnr", "typenr", "ordernr"))
        if not any(identity):
            raise ValueError("Catalog response contains a record without model fields.")
        if model_key not in {value.casefold() for value in identity}:
            rejected += 1
            continue
        raw_id = fields.get("partid")
        if type(raw_id) not in (int, str) or not re.fullmatch(r"[0-9]+", str(raw_id)):
            raise ValueError("Invalid catalog ID on an exact match.")
        part_id = int(raw_id)
        if not identity[0] or part_id <= 0:
            raise ValueError("Incomplete catalog identity on an exact match.")
        candidate = {
            "portalId": part_id, "partNumber": identity[0], "typeNumber": identity[1], "orderNumber": identity[2],
            "manufacturerCode": cell_text(fields.get("data_supplier")), "partVersion": fields.get("part_version"),
        }
        if part_id in exact and exact[part_id] != candidate:
            raise ValueError("Conflicting records share one catalog ID.")
        exact[part_id] = candidate
    return {"queryMethod": method, "httpStatus": status, "rawResultCount": len(rows),
            "rejectedNonExactCount": rejected, "candidates": list(exact.values())}


class CatalogRedirects(HTTPRedirectHandler):
    """Keep directory queries on the selected HTTPS origin."""

    def redirect_request(self, req, fp, code, msg, headers, newurl):
        original, target = urlsplit(req.full_url), urlsplit(newurl)
        if target.scheme != "https" or target.netloc != original.netloc:
            raise HTTPError(req.full_url, code, "Redirect outside the selected portal origin", headers, fp)
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def error_kind(error):
    if isinstance(error, HTTPError):
        return "proxy" if error.code == 407 else "http"
    reason = error.reason if isinstance(error, URLError) else error
    if isinstance(reason, ssl.SSLError):
        return "ssl"
    text = str(reason).casefold()
    if any(hint in text for hint in ("tunnel connection failed", "proxy authentication required", "proxy connection failed")):
        return "proxy"
    if isinstance(reason, TimeoutError) or text in {"timed out", "timeout"}:
        return "timeout"
    if isinstance(reason, ConnectionResetError):
        return "connection_reset"
    if isinstance(error, OSError):
        return "network"
    return "response"


def can_retry(error):
    if isinstance(error, HTTPError):
        return error.code in RETRY_HTTP_CODES
    kind = error_kind(error)
    return kind in {"timeout", "connection_reset"} or (isinstance(error, URLError) and kind == "network")


def catalog_opener(ca_bundle):
    if ca_bundle is None:
        return build_opener(CatalogRedirects())
    context = ssl.create_default_context()
    try:
        context.load_verify_locations(cafile=os.fspath(ca_bundle))
    except (OSError, ValueError) as error:
        raise ValueError(f"Unable to load the CA bundle at {ca_bundle}. Provide a readable PEM file.") from error
    return build_opener(HTTPSHandler(context=context), CatalogRedirects())


class Catalog:
    """Client for the public partscheck and part metadata endpoints."""

    def __init__(self, region, timeout, opener=None, *, ca_bundle=None):
        self.portal = PORTALS[region]
        self.timeout = timeout
        self.opener = opener if opener is not None else catalog_opener(ca_bundle)

    def fetch(self, path, *, body=None):
        headers = REQUEST_HEADERS.copy()
        if body is not None:
            headers["Content-Type"] = "text/plain; charset=UTF-8"
        request = Request(self.portal + path, data=body, headers=headers)
        try:
            with self.opener.open(request, timeout=self.timeout) as response:
                return response.status, json.load(response)
        except HTTPError as error:
            error.close()
            raise

    def _get_with_retry(self, path):
        for delay in RETRY_DELAYS:
            try:
                return self.fetch(path)
            except (OSError, HTTPException) as error:
                if not can_retry(error):
                    raise
                time.sleep(delay)
        return self.fetch(path)

    def match_single(self, model):
        path = "/partscheck/" + quote(model, safe="") + PARTSCHECK_QUERY
        try:
            status, payload = self._get_with_retry(path)
            return normalize_matches(model, result_rows(payload), "GET", status)
        except (OSError, ValueError, HTTPException) as error:
            if isinstance(error, HTTPError) and error.code == 404:
                return normalize_matches(model, [], "GET", 404)
            return self.query_error(error, "GET")

    @staticmethod
    def query_error(error, method):
        status = error.code if isinstance(error, HTTPError) else None
        detail = f"http_{status}" if status is not None else type(error).__name__
        return {"queryMethod": method, "httpStatus": status, "error": detail,
                "errorKind": error_kind(error), "candidates": []}

    def match_batch(self, models):
        results = {}
        for offset in range(0, len(models), BATCH_SIZE):
            batch = models[offset:offset + BATCH_SIZE]
            try:
                status, payload = self.fetch("/partscheck" + PARTSCHECK_QUERY, body="\n".join(batch).encode("utf-8"))
                if status != 200:
                    raise ValueError("Unexpected batch response status.")
                by_model = {model: [] for model in batch}
                for row in result_rows(payload):
                    search = attributes(row).get("search")
                    if not isinstance(search, str) or search not in by_model:
                        raise ValueError("Unexpected batch search key.")
                    by_model[search].append(row)
            except (OSError, ValueError, HTTPException):
                results.update((model, self.match_single(model)) for model in batch)
                continue
            for model in batch:
                try:
                    candidate = normalize_matches(model, by_model[model], "POST", status)
                    accepted = candidate["candidates"] and not candidate["rejectedNonExactCount"]
                except (KeyError, ValueError):
                    accepted = False
                results[model] = candidate if accepted else self.match_single(model)
        return results

    def inspect_2d(self, part_id):
        query = urlencode({"include": "data_types,graphic_macro,group_symbol_macro"}, safe=",")
        try:
            status, payload = self._get_with_retry(f"/parts/{part_id}?{query}")
            data_types = parse_data_types(payload)
        except (OSError, ValueError, HTTPException) as error:
            query = self.query_error(error, "GET")
            return {"status": "query_failed", "httpStatus": query["httpStatus"], "has2d": None,
                    "error": query["error"], "errorKind": query["errorKind"]}
        has_2d = None if data_types is None else TWO_D_MARKER in data_types
        return {"status": "available" if has_2d else "not_listed" if has_2d is False else "unknown",
                "httpStatus": status, "has2d": has_2d, "dataTypes": sorted(data_types or ())}


def parse_data_types(payload):
    """Read explicitly named datatype records, without interpreting graphic filenames."""
    if not isinstance(payload, dict):
        return None
    part = payload.get("data", payload)
    if not isinstance(part, dict):
        return None
    fields = attributes(part)
    relationships = part.get("relationships")
    datatype_fields = [fields["data_types"]] if "data_types" in fields else []
    if isinstance(relationships, dict) and "data_types" in relationships:
        datatype_fields.append(relationships["data_types"])
    if not datatype_fields:
        return None
    included_rows = payload.get("included", [])
    included = {}
    if isinstance(included_rows, list):
        for entry in included_rows:
            if isinstance(entry, dict) and isinstance(entry.get("type"), str) and isinstance(entry.get("id"), (int, str)):
                included[(entry["type"], str(entry["id"]))] = entry
    observed = set()
    understood = True
    for field in datatype_fields:
        entries = field.get("data", field) if isinstance(field, dict) else field
        if isinstance(entries, dict) and all(type(value) in (bool, int) and value >= 0 for value in entries.values()):
            observed.update(key for key, enabled in entries.items() if enabled)
            continue
        if not isinstance(entries, list):
            entries = [entries]
        for entry in entries:
            name = datatype_name(entry, included)
            if name:
                observed.add(name)
            else:
                understood = False
    return observed if understood or TWO_D_MARKER in observed else None


def datatype_name(entry, included):
    if isinstance(entry, str):
        return entry if re.fullmatch(r"[a-z][a-z0-9_]*|[0-9]+d_[a-z0-9_]+", entry) else None
    if not isinstance(entry, dict):
        return None
    kind, identifier = entry.get("type"), entry.get("id")
    if kind == TWO_D_MARKER:
        return kind
    if isinstance(kind, str) and isinstance(identifier, (str, int)):
        entry = included.get((kind, str(identifier)), entry)
    fields = attributes(entry)
    for key in ("code", "key", "data_type", "name", "id"):
        value = fields.get(key, identifier if key == "id" else None)
        if isinstance(value, str) and re.fullmatch(r"[a-z][a-z0-9_]*|[0-9]+d_[a-z0-9_]+", value):
            return value
    return None


def apply_match(item, result, brands, metadata=None):
    item.update({"query": result, "portalId": None, "partNumber": None, "matchStatus": "unmatched",
                 "eligibleForProject": False})
    if result.get("error"):
        item["matchStatus"] = "query_failed"
        return
    candidates = result["candidates"]
    if metadata is not None:
        item["candidate2d"] = {str(candidate["portalId"]): metadata(candidate["portalId"]) for candidate in candidates}
    brand = item["manufacturer"]
    if brand and candidates:
        known_codes = {candidate["manufacturerCode"].upper() for candidate in candidates}
        canonical_known = {
            normalize_brand(candidate["manufacturerCode"], brands) or candidate["manufacturerCode"].upper()
            for candidate in candidates
        }
        code = normalize_brand(brand, brands, known_codes | canonical_known)
        if code is None:
            item["matchStatus"] = "manufacturer_requires_review"
            return
        candidates = [
            candidate for candidate in candidates
            if (normalize_brand(candidate["manufacturerCode"], brands) or candidate["manufacturerCode"].upper()) == code
        ]
        if not candidates:
            item["matchStatus"] = "manufacturer_mismatch"
            return
    if len(candidates) > 1:
        item["matchStatus"] = "multiple_matches"
    elif len(candidates) == 1:
        chosen = candidates[0]
        item.update({"matchStatus": "matched", "portalId": chosen["portalId"], "partNumber": chosen["partNumber"],
                     "portalManufacturerCode": chosen["manufacturerCode"],
                     "eligibleForProject": item["sourceKind"] == "formal" and bool(chosen["manufacturerCode"])})


class MetadataCache:
    def __init__(self, path, region, hours, *, clock=time.time):
        self.path, self.region, self.ttl, self.clock = path, region, hours * 3600, clock
        self.entries = {}
        if path and path.is_file():
            try:
                data = json.loads(path.read_text(encoding="utf-8-sig"))
                if data["schemaVersion"] == 1 and isinstance(data["entries"], dict):
                    self.entries = data["entries"]
            except (ValueError, TypeError, KeyError):
                # A stale or damaged optional cache is equivalent to a cache miss.
                pass

    def get(self, part_id):
        row = self.entries.get(f"{self.region}:{part_id}", {})
        if isinstance(row, dict):
            value, timestamp = row.get("metadata"), row.get("timestamp")
            if (type(timestamp) in (int, float) and 0 <= self.clock() - timestamp < self.ttl
                    and isinstance(value, dict) and self.reusable(value)):
                return value
        return None

    @staticmethod
    def reusable(value):
        status, available = value.get("status"), value.get("has2d")
        return (status == "available" and available is True) or (status == "not_listed" and available is False)

    def remember(self, values):
        if not self.path:
            return
        good = {f"{self.region}:{part_id}": {"timestamp": self.clock(), "metadata": value}
                for part_id, value in values.items() if self.reusable(value)}
        if good:
            # Re-read before replacing to preserve entries written by other completed processes.
            self.entries = MetadataCache(self.path, self.region, self.ttl / 3600).entries | good
            write_report(self.path, json.dumps({"schemaVersion": 1, "entries": self.entries},
                                               ensure_ascii=False, sort_keys=True) + "\n")


def match_items(items, catalog, brands, *, use_batch=False, check_2d=False, concurrency=6, cache=None):
    valid = []
    for item in items:
        issue = validate_model(item)
        if issue:
            item.update({"matchStatus": issue, "portalId": None, "partNumber": None,
                         "eligibleForProject": False})
        else:
            valid.append(item)
    models = list(dict.fromkeys(item["requestedModel"] for item in valid))
    matches = catalog.match_batch(models) if use_batch else {model: catalog.match_single(model) for model in models}
    ids = list(dict.fromkeys(candidate["portalId"] for model in models
                            for candidate in matches[model].get("candidates", ()))) if check_2d else []
    metadata = {part_id: cache.get(part_id) if cache else None for part_id in ids}
    missing = [part_id for part_id, value in metadata.items() if value is None]
    if len(missing) > 1 and concurrency > 1:
        with ThreadPoolExecutor(max_workers=min(concurrency, len(missing))) as pool:
            fetched = dict(zip(missing, pool.map(catalog.inspect_2d, missing)))
    else:
        fetched = {part_id: catalog.inspect_2d(part_id) for part_id in missing}
    metadata.update(fetched)
    if cache:
        cache.remember(fetched)

    for item in valid:
        apply_match(item, matches[item["requestedModel"]], brands, metadata.__getitem__ if check_2d else None)
    return len(models), metadata


def write_report(path, serialized):
    path.parent.mkdir(parents=True, exist_ok=True)
    staged_path = None
    try:
        with NamedTemporaryFile(mode="w", encoding="utf-8", dir=path.parent, delete=False) as stream:
            staged_path = Path(stream.name)
            stream.write(serialized)
        staged_path.replace(path)
    finally:
        if staged_path is not None:
            staged_path.unlink(missing_ok=True)


def main(argv=None):
    args = parse_args(argv)
    config = load_config(args.config)
    region, brands = settings(config.values, args.region)
    ca_bundle = config.path_for("caBundle", cli=args.ca_bundle)
    inputs = (args.workbook, config.path, ca_bundle)
    if args.output and any(args.output.resolve() == path.resolve() for path in inputs if path):
        raise ValueError("Output must differ from all input file paths.")
    cache_path = args.cache_file.resolve() if args.cache_file else None
    if cache_path and (cache_path.is_relative_to(SKILL_ROOT) or
                       any(cache_path == path.resolve() for path in (*inputs, args.output) if path)):
        raise ValueError("The cache must be outside the skill repository and distinct from inputs and output.")
    excluded, warnings, source_details = [], [], {}
    if args.workbook:
        before = sha256(args.workbook)
        items, excluded, warnings = read_workbook(args.workbook, list(dict.fromkeys(args.sheet or SHEETS)))
        if before != sha256(args.workbook):
            raise ValueError("The workbook changed during the read. Use a stable copy.")
        source_details = {"workbook": str(args.workbook), "workbookSha256": before, "workbookUnchanged": True}
    else:
        items = [{"requestedModel": model.strip(), "rawModel": model, "manufacturer": (args.brand or "").strip(),
                  "sourceKind": "direct_query"} for model in args.model]
    catalog = Catalog(region, args.timeout, ca_bundle=ca_bundle)
    queried_models, metadata = match_items(items, catalog, brands,
                                           use_batch=args.batch_partscheck, check_2d=args.check_2d,
                                           concurrency=args.concurrency,
                                           cache=MetadataCache(cache_path, region, args.cache_ttl_hours) if cache_path else None)
    if args.workbook and before != sha256(args.workbook):
        raise ValueError("The workbook changed while matching. Use a stable copy.")
    statuses = Counter(item["matchStatus"] for item in items)
    report = {
        "schemaVersion": 1, "createdAtUtc": datetime.now(timezone.utc).isoformat(),
        "operation": "catalog_match_only", "region": region, "portalBase": catalog.portal,
        "configSource": str(config.path) if config.path is not None else None,
        "configSourceKind": config.source,
        "authenticationUsed": False, **source_details,
        "summary": {"rows": len(items), "excludedRows": len(excluded), "queriedModels": queried_models,
                    "byStatus": dict(statuses), "by2dStatus": dict(Counter(value["status"] for value in metadata.values())),
                    "eligibleUniquePortalIds": sorted({item["portalId"] for item in items if item["eligibleForProject"]})},
        "items": items, "excluded": excluded, "warnings": warnings,
    }
    serialized = json.dumps(report, ensure_ascii=False, indent=2) + "\n"
    if args.output:
        write_report(args.output, serialized)
        print(json.dumps(report["summary"], ensure_ascii=False))
    else:
        print(serialized, end="")
    return 2 if statuses["query_failed"] or any(value["status"] == "query_failed" for value in metadata.values()) else 0


if __name__ == "__main__":
    configure_stdio()
    try:
        raise SystemExit(main())
    except (BadZipFile, OSError, RuntimeError, ValueError) as error:
        print(f"ERROR: {error}", file=sys.stderr)
        raise SystemExit(2)
