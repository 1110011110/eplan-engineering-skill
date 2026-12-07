"""Offline pre-parser for legacy electrical schematic PDFs (Mode A redraw/migration).

Extracts per-page text blocks, geometry, bookmarks, candidate device tags, IPv4
addresses, wire numbers, and cable specifications; infers functional page bands;
renders review PNGs; and writes both `legacy-inventory.json` and a draft
`source-manifest.draft.json` compatible with `scripts/check_source_coverage.py`.
"""

from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import ipaddress
import json
import math
from pathlib import Path
import re
import sys

if __package__:
    from ._common import configure_stdio
    from .partscheck_match import write_report
else:
    from _common import configure_stdio
    from partscheck_match import write_report


POINTS_PER_MM = 72.0 / 25.4
ISO_PAPER_SIZES_MM = (
    ("A0", 841.0, 1189.0),
    ("A1", 594.0, 841.0),
    ("A2", 420.0, 594.0),
    ("A3", 297.0, 420.0),
    ("A4", 210.0, 297.0),
    ("A5", 148.0, 210.0),
    ("Letter", 215.9, 279.4),
    ("Tabloid", 279.4, 431.8),
)

CANDIDATE_CATEGORIES = (
    "breaker",
    "contactor_relay",
    "motor_drive",
    "plc_io",
    "valve_sensor",
    "terminal",
    "power",
    "ip",
)

# Multi-letter class codes are checked before single-letter codes so QF/KM/YV/XT/PS
# always take precedence over Q/K/Y/X/P.
STRUCT_PREFIX = r"(?:=[A-Za-z0-9_.]+)?(?:\+[A-Za-z0-9_.]+)?"
DEVICE_PATTERNS: tuple[tuple[str, re.Pattern[str]], ...] = (
    ("breaker", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?(?:QF|QM|QS|QA|FU)\d{{1,3}}[A-Za-z]?)(?![A-Za-z0-9_])"
    )),
    ("breaker", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?(?:Q|F)\d{{1,2}})(?![A-Za-z0-9_.]|\s*[kKmMgG]?[Hh][Zz])"
    )),
    ("contactor_relay", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?(?:KAS|KM|KA|KT|KF|SSR)\d{{1,3}}[A-Za-z]?)(?![A-Za-z0-9_])"
    )),
    ("contactor_relay", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?K\d{{1,2}})(?![A-Za-z0-9_.])"
    )),
    ("motor_drive", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?(?:VFD|UF|SD|YB|ENC)\d{{1,3}}[A-Za-z]?)(?![A-Za-z0-9_])"
    )),
    ("motor_drive", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?(?:M|U)\d{{1,2}})(?![A-Za-z0-9_.])"
    )),
    ("plc_io", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?(?:PLC|CPU|IM|IO|FDI|FDO|DI|DO|DQ|AI|AO|AQ|HMI|GW)\d{{1,3}}[A-Za-z]?)(?![A-Za-z0-9_])"
    )),
    ("plc_io", re.compile(
        r"(?<![A-Za-z0-9_/])(?P<tag>"
        r"%?(?:[IQEA][XBWD]?|DI|DO|DQ)\d{1,3}\.\d{1,2}"
        r"|%?[IQEA][BWD]\d{1,4}"
        r"|[XY]0[0-9A-Fa-f]{1,3}|[XY]\d{3,4}"
        r"|CIO\s*\d{1,4}(?:\.\d{1,2})?"
        r"|Local:\d+:[IOC](?:\.[A-Za-z0-9_]+)*"
        r")(?![A-Za-z0-9_.])"
    )),
    ("valve_sensor", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?(?:YV|SQ|SB|SA|HL|HA|BG|PF)\d{{1,3}}[A-Za-z]?)(?![A-Za-z0-9_])"
    )),
    ("valve_sensor", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?(?:Y|H)\d{{1,2}})(?![A-Za-z0-9_.])"
    )),
    ("terminal", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?(?:XT|XE)\d{{1,3}}[A-Za-z]?)(?![A-Za-z0-9_])"
    )),
    ("terminal", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?X\d{{1,2}})(?![A-Za-z0-9_.]|\s*P\d)"
    )),
    ("power", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?(?:PS|TC)\d{{1,3}}[A-Za-z]?)(?![A-Za-z0-9_])"
    )),
    ("power", re.compile(
        rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?(?:V|T)\d{{1,2}})(?![A-Za-z0-9_.])"
    )),
)

SWITCH_TAG_RE = re.compile(
    rf"(?<![A-Za-z0-9_/])(?P<tag>{STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?SW\d{{1,3}}[A-Za-z]?)(?![A-Za-z0-9_])"
)
IPV4_RE = re.compile(r"(?<![0-9.])((?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?:\.(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)){3})(?![0-9.])")

WIRE_POTENTIAL_RE = re.compile(r"(?<![A-Za-z0-9_])(?:24V\d{2,6}|0V\d{2,6}|[1-9]\d?L[123])(?![A-Za-z0-9_])")
WIRE_CONTROL_RE = re.compile(r"(?<![A-Za-z0-9_.-])(\d{1,3}-\d{2,3})(?![A-Za-z0-9_.-])")
CABLE_SPEC_RE = re.compile(
    r"(?<![A-Za-z0-9_])("
    r"(?:(?:ZR|ZA|ZB|ZC)[-－]?)?(?:TRVVP?|RVVP?|RVS|YJV|KVVP?|BVR|LIYCY|OLFLEX|NYM(?:-[JO])?|VCTF?)\s*"
    r"\d+(?:\s*[×x*G]\s*\d+(?:\.\d+)?(?:\s*\+\s*\d+\s*[×x*]\s*\d+(?:\.\d+)?)?)?(?:\s*mm[²2]?)?"
    r"|(?:CAT[\s-]?5E|CAT[\s-]?6A?|PROFINET(?:\s+TYPE\s+[ABC])?)"
    r"|(?:\d+\s*[×x*C/]\s*)?\d+\s*AWG|AWG\s*\d+"
    r"|\d+\s*[×x*]\s*\d+(?:\.\d+)?\s*mm[²2]"
    r")(?![A-Za-z0-9_])",
    re.IGNORECASE,
)
CABLE_TAG_RE = re.compile(
    rf"(?<![A-Za-z0-9_/])({STRUCT_PREFIX}(?:-(?:\d{{1,3}})?|\d{{1,3}})?W\d{{1,3}}(?:_[A-Za-z0-9_]+)?)(?![A-Za-z0-9_])"
)

# Avoid mistaking common part families, connectors, or mechanical fasteners for bare single-letter tags.
EXCLUDED_BARE_TAGS = {
    "V20", "V90", "M12", "M10", "M8", "M6", "M5", "M4", "M3",
    "T1", "T2", "T3", "X80", "X150", "F4", "F5",
}
FASTENER_FOLLOW_RE = re.compile(r"^\s*(?:screw|bolt|thread|connector|plug|pin|螺钉|螺栓|螺纹|插头|接头|针)", re.IGNORECASE)
PART_NUMBER_HYPHEN_RE = re.compile(r"[A-Za-z0-9]{2,}-[A-Za-z0-9]{2,}")

CATEGORY_SPECS = {
    "ac_infeed": {
        "label": "主进线与交流配电",
        "band": {"start": 10, "end": 19, "specSection": "acPowerPages", "label": "/10-/19 主进线与交流配电"},
        "kind": None,
        "keywords": (
            "总进线", "主进线", "三相进线", "交流进线", "主电源", "动力电源", "电源引入",
            "AC INCOMING", "MAIN INFEED", "MAINS SUPPLY", "3AC", "380V", "400V", "3P+N+PE", "3P+PE",
            "L1", "L2", "L3", "总开关", "断路器进线", "配电块", "远程箱馈电",
        ),
    },
    "dc24v_power": {
        "label": "24V 直流电源与分配",
        "band": {"start": 20, "end": 49, "specSection": "powerPages", "label": "/20-/49 24V 电源与控制配电"},
        "kind": None,
        "keywords": (
            "开关电源", "24V电源", "24V 电源", "24VDC", "24 V DC", "直流电源", "控制电源",
            "电源分配", "24V分配", "DC DISTRIBUTION", "POWER SUPPLY", "NDR-", "SITOP",
            "+V", "-V", "0V01", "24V01", "双梳", "梳状",
        ),
    },
    "drive_motor": {
        "label": "驱控与电机回路",
        "band": {"start": 50, "end": 99, "specSection": "motorPages/servoPages", "label": "/50-/99 直启/变频/伺服驱动"},
        "kind": "driveAxis",
        "keywords": (
            "伺服", "变频", "电机", "驱动器", "抱闸", "编码器", "异步电机", "伺服电机",
            "SERVO", "VFD", "INVERTER", "MOTOR", "DRIVE", "BRAKE", "ENCODER",
            "SV660", "MD500", "GA700", "V1000", "MS300", "G120", "V20", "V90", "ATV320",
            "CN1", "CN2", "U/T1", "V/T2", "W/T3",
        ),
    },
    "network_topology": {
        "label": "工业网络拓扑与 IP 分配",
        "band": {"start": 100, "end": 149, "specSection": "networkPages", "label": "/100-/149 网络拓扑与通信"},
        "kind": None,
        "keywords": (
            "网络拓扑", "网络", "拓扑", "交换机", "以太网", "IP表", "IP 表", "IP地址", "子网",
            "PROFINET", "ETHERNET", "ETHERCAT", "MODBUS TCP", "SCALANCE", "SWITCH", "RJ45",
            "TOPOLOGY", "NETWORK", "VLAN", "GATEWAY", "网关", "光纤",
        ),
    },
    "plc_io": {
        "label": "PLC 主站与 I/O 模块",
        "band": {"start": 150, "end": 199, "specSection": "plcModulePages", "label": "/150-/199 PLC 与 I/O 模块通道"},
        "kind": "ioStation",
        "keywords": (
            "PLC", "CPU", "远程站", "远程IO", "远程I/O", "扩展模块", "数字量输入", "数字量输出",
            "模拟量", "I/O", "IO模块", "模块通道", "S7-200", "S7-1200", "S7-1500", "ET 200SP",
            "ET200SP", "FX5U", "H5U", "IM155", "DT16", "AM06", "DI模块", "DO模块",
        ),
    },
    "valve_field": {
        "label": "阀组气缸与现场回路",
        "band": {"start": 200, "end": 599, "specSection": "fieldPages", "label": "/200-/599 阀组/气缸/现场传感器"},
        "kind": "valveGroup",
        "keywords": (
            "阀岛", "电磁阀", "阀组", "气缸", "传感器", "接近开关", "光电开关", "磁性开关",
            "执行机构", "现场回路", "SOLENOID", "VALVE", "CYLINDER", "SENSOR", "PNEUMATIC",
            "SY3000", "VTUG", "D-M9P", "E2B", "动点", "原点", "到位开关",
        ),
    },
    "safety": {
        "label": "安全回路与急停",
        "band": {"start": 600, "end": 699, "specSection": "safetyPages", "label": "/600-/699 安全功能与急停接口"},
        "kind": None,
        "keywords": (
            "急停", "安全继电器", "安全回路", "安全门", "光栅", "安全光幕", "双通道", "安全复位",
            "E-STOP", "ESTOP", "EMERGENCY STOP", "SAFETY RELAY", "SAFETY CIRCUIT",
            "PNOZ", "SNO 4063", "PILZ", "WIELAND", "EDM", "SIL", "PLR", "STO1", "STO2",
        ),
    },
    "operator_hmi": {
        "label": "操作站与 HMI 人机界面",
        "band": {"start": 700, "end": 749, "specSection": "operatorPages", "label": "/700-/749 操作/HMI/指示"},
        "kind": None,
        "keywords": (
            "操作站", "人机界面", "触摸屏", "按钮盒", "指示灯", "蜂鸣器", "三色灯",
            "HMI", "OPERATOR", "MTP1000", "TOUCH PANEL", "PUSHBUTTON", "SIGNAL TOWER",
        ),
    },
    "panel_door": {
        "label": "安装板布局与柜门开孔",
        "band": {"start": 800, "end": 899, "specSection": "panelPages/doorPages", "label": "/800-/899 安装板与柜门布置"},
        "kind": "mechanicalDrawing",
        "keywords": (
            "安装板", "柜内布局", "布局图", "布置图", "柜门", "门板", "开孔", "开孔图",
            "线槽", "导轨", "外形尺寸", "箱柜布局", "柜体",
            "MOUNTING PLATE", "PANEL LAYOUT", "DOOR CUTOUT", "CUTOUT", "ENCLOSURE", "DIN RAIL",
        ),
    },
    "overview": {
        "label": "总览/封面/机械布置",
        "band": {"start": 1, "end": 9, "specSection": "overviewPages", "label": "/1-/9 机械总览与说明"},
        "kind": "mechanicalDrawing",
        "keywords": (
            "封面", "目录", "总览", "机械布局", "设备布置", "走线总览", "图例说明", "图纸目录",
            "COVER", "TABLE OF CONTENTS", "OVERVIEW", "MECHANICAL LAYOUT", "ROUTING",
        ),
    },
    "unknown": {
        "label": "未自动归类（待人工核准）",
        "band": None,
        "kind": None,
        "keywords": (),
    },
}


def require_pymupdf():
    """Import PyMuPDF without triggering deprecation warnings, or explain installation."""
    try:
        import pymupdf
        return pymupdf
    except ImportError:
        try:
            import fitz  # type: ignore[import-not-found]
            return fitz
        except ImportError as exc:
            raise RuntimeError(
                "PyMuPDF is required for legacy PDF extraction. "
                "Install it with: python -m pip install pymupdf"
            ) from exc


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def classify_paper(width_mm: float, height_mm: float) -> tuple[str, str]:
    orientation = "landscape" if width_mm > height_mm + 1.0 else (
        "portrait" if height_mm > width_mm + 1.0 else "square"
    )
    short_side, long_side = sorted((width_mm, height_mm))
    for name, iso_short, iso_long in ISO_PAPER_SIZES_MM:
        if abs(short_side - iso_short) <= 12.0 and abs(long_side - iso_long) <= 12.0:
            return name, orientation
    return "Custom", orientation


def sanitize_slug(value: str, fallback: str = "legacy") -> str:
    cleaned = re.sub(r"[^A-Za-z0-9_-]+", "-", value.strip()).strip("-_").lower()
    return cleaned or fallback


def _dedupe(items: list[str]) -> list[str]:
    return list(dict.fromkeys(items))


def _is_bare_token(tag: str) -> bool:
    return not any(ch in tag for ch in ("=", "+", "-"))


def extract_page_candidates(text: str) -> dict:
    """Extract categorized candidate device tags, IPs, wires, and cable specs from page text."""
    candidates: dict[str, list[str]] = {key: [] for key in CANDIDATE_CATEGORIES}
    claimed_spans: list[tuple[int, int]] = []

    def overlaps(start: int, end: int) -> bool:
        return any(not (end <= s or start >= e) for s, e in claimed_spans)

    for category, pattern in DEVICE_PATTERNS:
        for match in pattern.finditer(text):
            start, end = match.span("tag")
            if overlaps(start, end):
                continue
            tag = match.group("tag")
            bare_upper = tag.lstrip("-").upper()
            # Filter false-positive single-letter bare tokens (models, threads, VFD pin suffixes).
            if _is_bare_token(tag):
                if bare_upper in EXCLUDED_BARE_TAGS:
                    continue
                if re.fullmatch(r"M\d{1,2}", bare_upper) and FASTENER_FOLLOW_RE.match(text[end:end + 16]):
                    continue
                # Avoid matching trailing suffix inside hyphenated model codes like NDR-120-24 or A9F-xx.
                if start > 0 and text[start - 1] == "-" and start >= 2 and text[start - 2].isalnum():
                    if not (text[start - 2] in "+=" or re.search(r"(?:=[A-Za-z0-9_.]+|\+[A-Za-z0-9_.]+)-$", text[:start])):
                        continue
            candidates[category].append(tag)
            claimed_spans.append((start, end))

    # Also capture explicit industrial Ethernet switch tags (e.g. SW1, 105SW1) for network scoring.
    switch_tags = _dedupe([match.group("tag") for match in SWITCH_TAG_RE.finditer(text)])

    # Extract valid IPv4 addresses (skip 0.x.x.x placeholder zeros).
    ips = []
    for match in IPV4_RE.finditer(text):
        raw_ip = match.group(1)
        try:
            addr = ipaddress.IPv4Address(raw_ip)
        except ValueError:
            continue
        if int(str(addr).split(".", 1)[0]) >= 1:
            ips.append(str(addr))
    candidates["ip"] = _dedupe(ips)

    for key in CANDIDATE_CATEGORIES:
        if key != "ip":
            candidates[key] = _dedupe(candidates[key])

    wire_numbers = _dedupe(
        [m.group(0) for m in WIRE_POTENTIAL_RE.finditer(text)]
        + [
            m.group(1)
            for m in WIRE_CONTROL_RE.finditer(text)
            if not re.match(r"^(?:19|20)\d{2}-\d{2}", text[max(0, m.start() - 2):m.end() + 3])
            and not (m.start() > 0 and text[m.start() - 1] == "-")
        ]
    )
    cable_specs = _dedupe([re.sub(r"\s+", " ", m.group(1)).strip() for m in CABLE_SPEC_RE.finditer(text)])
    cable_tags = _dedupe([m.group(1) for m in CABLE_TAG_RE.finditer(text)])

    return {
        "candidates": candidates,
        "switchTags": switch_tags,
        "wireNumbers": wire_numbers,
        "cableSpecs": cable_specs,
        "cableTags": cable_tags,
    }


def infer_page_category(text: str, bookmarks: list[str], extracted: dict) -> dict:
    """Score functional page categories using text keywords, bookmarks, and device tags."""
    candidates = extracted["candidates"]
    switch_tags = extracted["switchTags"]
    combined = "\n".join((*bookmarks, text))
    upper_text = combined.upper()
    scores: dict[str, int] = {cat: 0 for cat in CATEGORY_SPECS if cat != "unknown"}

    for category, spec in CATEGORY_SPECS.items():
        if category == "unknown":
            continue
        for keyword in spec["keywords"]:
            if keyword.upper() in upper_text:
                # Longer/more specific keywords carry higher weight; bookmark match adds extra confidence.
                weight = 3 if len(keyword) >= 3 else 1
                scores[category] += weight
                if any(keyword.upper() in bm.upper() for bm in bookmarks):
                    scores[category] += 3

    # Device-tag structural signals.
    if candidates["breaker"]:
        scores["ac_infeed"] += min(4, len(candidates["breaker"]))
    if candidates["power"]:
        scores["dc24v_power"] += min(5, len(candidates["power"]) * 2)
    if any(w.startswith(("24V", "0V")) for w in extracted["wireNumbers"]):
        scores["dc24v_power"] += 4
    if any(re.fullmatch(r"[1-9]\d?L[123]", w) for w in extracted["wireNumbers"]):
        scores["ac_infeed"] += 4
    if candidates["motor_drive"]:
        scores["drive_motor"] += min(8, len(candidates["motor_drive"]) * 3)
    if candidates["ip"]:
        scores["network_topology"] += min(10, len(candidates["ip"]) * 4)
    if switch_tags:
        scores["network_topology"] += min(6, len(switch_tags) * 3)
    if candidates["plc_io"]:
        scores["plc_io"] += min(9, len(candidates["plc_io"]) * 2)
    if candidates["valve_sensor"]:
        scores["valve_field"] += min(8, len(candidates["valve_sensor"]) * 2)
    if any("KAS" in tag.upper() for tag in candidates["contactor_relay"]):
        scores["safety"] += 6

    # Strong layout/panel disambiguation: explicit mounting-plate / door-cutout titles beat device legend tags.
    if any(k in upper_text for k in ("安装板", "开孔", "柜门布置", "门板布置", "PANEL LAYOUT", "MOUNTING PLATE", "DOOR CUTOUT")):
        scores["panel_door"] += 10
    if any(k in upper_text for k in ("急停", "安全继电器", "安全回路", "SAFETY RELAY", "EMERGENCY STOP", "PNOZ", "SNO 4063")):
        scores["safety"] += 8

    ranked = sorted(scores.items(), key=lambda item: (-item[1], item[0]))
    best_category, best_score = ranked[0]
    if best_score < 2:
        best_category = "unknown"
        confidence = "low"
    elif best_score >= 8:
        confidence = "high"
    elif best_score >= 4:
        confidence = "medium"
    else:
        confidence = "low"

    secondary = [cat for cat, score in ranked[1:3] if score >= 4 and best_category != "unknown"]
    spec = CATEGORY_SPECS[best_category]

    # Refine manifest kind: valve_field uses valveGroup only when valves/cylinders appear;
    # panel_door uses mechanicalDrawing when door/cutout/mechanical keywords appear.
    kind = spec["kind"]
    if best_category == "valve_field":
        has_valve = any(
            re.search(r"YV|阀|气缸|VALVE|SOLENOID|CYLINDER", token, re.IGNORECASE)
            for token in (*candidates["valve_sensor"], combined)
        )
        if not has_valve:
            kind = None
    elif best_category == "panel_door":
        is_door_or_mech = any(
            kw in upper_text for kw in ("柜门", "门板", "开孔", "DOOR", "CUTOUT")
        )
        if not is_door_or_mech:
            kind = None
    elif best_category == "overview":
        is_mech = any(
            kw in upper_text for kw in ("机械", "布置", "布局", "走线", "MECHANICAL", "LAYOUT", "ROUTING")
        )
        if not is_mech:
            kind = None

    return {
        "category": best_category,
        "label": spec["label"],
        "confidence": confidence,
        "recommendedPageBand": spec["band"],
        "manifestKind": kind,
        "secondaryCategories": secondary,
        "scores": {cat: score for cat, score in ranked if score > 0},
    }


def infer_page_title(page_number: int, bookmarks: list[str], text_blocks: list[dict], category_label: str) -> str:
    if bookmarks:
        return " / ".join(bookmarks[:2])
    for block in text_blocks:
        first_line = block["text"].splitlines()[0].strip()
        if 3 <= len(first_line) <= 64 and not re.fullmatch(r"[\d./\-: ]+", first_line):
            return first_line
    return f"Page {page_number}: {category_label}"


def _page_raster_coverage(page) -> tuple[int, float, float]:
    """Return (image_count, max_image_ratio, total_image_ratio) clipped to the page rectangle."""
    rect = page.rect
    page_area = max(1.0, float(rect.width) * float(rect.height))
    bboxes: list[tuple[float, float, float, float]] = []
    if hasattr(page, "get_image_info"):
        try:
            for info in page.get_image_info():
                bbox = info.get("bbox")
                if bbox and len(bbox) == 4:
                    bboxes.append((float(bbox[0]), float(bbox[1]), float(bbox[2]), float(bbox[3])))
        except Exception:
            bboxes = []
    if not bboxes and hasattr(page, "get_images"):
        try:
            for img in page.get_images(full=True):
                xref = img[0]
                if hasattr(page, "get_image_rects"):
                    for r in page.get_image_rects(xref):
                        bboxes.append((float(r.x0), float(r.y0), float(r.x1), float(r.y1)))
        except Exception:
            bboxes = []

    max_ratio = 0.0
    total_area = 0.0
    for x0, y0, x1, y1 in bboxes:
        cx0 = max(float(rect.x0), min(float(rect.x1), x0))
        cx1 = max(float(rect.x0), min(float(rect.x1), x1))
        cy0 = max(float(rect.y0), min(float(rect.y1), y0))
        cy1 = max(float(rect.y0), min(float(rect.y1), y1))
        area = max(0.0, cx1 - cx0) * max(0.0, cy1 - cy0)
        ratio = area / page_area
        if ratio > max_ratio:
            max_ratio = ratio
        total_area += area
    total_ratio = min(1.0, total_area / page_area)
    return len(bboxes), max_ratio, total_ratio


def extract_legacy_pdf(
    pdf_path: Path,
    output_dir: Path,
    *,
    dpi: float = 150.0,
    render: bool = True,
    source_id: str | None = None,
) -> dict:
    """Parse a legacy PDF into structured inventory, draft source-manifest, and optional PNGs."""
    source = Path(pdf_path).resolve(strict=True)
    if not source.is_file():
        raise ValueError(f"Legacy PDF does not exist: {pdf_path}")
    if source.suffix.lower() != ".pdf":
        raise ValueError("Input file must have a .pdf extension.")
    if isinstance(dpi, bool) or not math.isfinite(dpi) or not (36.0 <= dpi <= 600.0):
        raise ValueError("--dpi must be a finite number between 36 and 600.")

    out_dir = Path(output_dir).resolve()
    if out_dir == source:
        raise ValueError("--output-dir must be a directory distinct from the input PDF.")

    pymupdf = require_pymupdf()
    before_sha = sha256_file(source)
    file_size = source.stat().st_size
    resolved_source_id = (source_id or sanitize_slug(source.stem, "LEGACY")).upper()

    out_dir.mkdir(parents=True, exist_ok=True)
    pages_dir = out_dir / "pages"
    if render:
        pages_dir.mkdir(parents=True, exist_ok=True)

    bookmarks_raw: list[dict] = []
    bookmarks_by_page: dict[int, list[str]] = {}
    pages_data: list[dict] = []
    category_counts: Counter[str] = Counter()
    paper_counts: Counter[str] = Counter()
    all_by_category: dict[str, list[str]] = {key: [] for key in CANDIDATE_CATEGORIES}
    all_cable_specs: list[str] = []
    rendered_count = 0
    scanned_raster_pages: list[int] = []

    with pymupdf.open(source) as doc:
        page_count = len(doc)
        if page_count == 0:
            raise ValueError("The input PDF has 0 pages.")
        pdf_meta = {
            k: v for k, v in (doc.metadata or {}).items()
            if k in {"title", "subject", "creator", "producer", "creationDate", "modDate"} and v
        }
        for level, title, page_no in doc.get_toc(simple=True):
            cleaned_title = str(title).strip()
            if not cleaned_title:
                continue
            bookmarks_raw.append({"level": int(level), "title": cleaned_title, "page": int(page_no)})
            bookmarks_by_page.setdefault(int(page_no), []).append(cleaned_title)

        id_width = max(2, len(str(page_count)))
        render_matrix = pymupdf.Matrix(dpi / 72.0, dpi / 72.0)

        for index in range(page_count):
            page_no = index + 1
            source_page_id = f"S{page_no:0{id_width}d}"
            page = doc[index]
            rect = page.rect
            width_mm = round(rect.width / POINTS_PER_MM, 1)
            height_mm = round(rect.height / POINTS_PER_MM, 1)
            paper_format, orientation = classify_paper(width_mm, height_mm)
            paper_counts[f"{paper_format}-{orientation}"] += 1

            raw_blocks = page.get_text("blocks")
            text_blocks = []
            for block in sorted(raw_blocks, key=lambda b: (round(b[1], 1), round(b[0], 1))):
                block_text = str(block[4]).strip()
                if not block_text:
                    continue
                text_blocks.append({
                    "bboxMm": [
                        round(block[0] / POINTS_PER_MM, 1),
                        round(block[1] / POINTS_PER_MM, 1),
                        round(block[2] / POINTS_PER_MM, 1),
                        round(block[3] / POINTS_PER_MM, 1),
                    ],
                    "text": block_text,
                })

            page_text = "\n".join(b["text"] for b in text_blocks)
            page_bookmarks = bookmarks_by_page.get(page_no, [])
            extracted = extract_page_candidates(page_text)
            classification = infer_page_category(page_text, page_bookmarks, extracted)
            category_counts[classification["category"]] += 1

            for cat_key in CANDIDATE_CATEGORIES:
                all_by_category[cat_key].extend(extracted["candidates"][cat_key])
            all_cable_specs.extend(extracted["cableSpecs"])

            rendered_rel: str | None = None
            if render:
                image_name = f"page-{page_no:03d}.png"
                pix = page.get_pixmap(matrix=render_matrix, alpha=False)
                pix.save(str(pages_dir / image_name))
                rendered_rel = f"pages/{image_name}"
                rendered_count += 1

            inferred_title = infer_page_title(page_no, page_bookmarks, text_blocks, classification["label"])
            image_count, max_img_ratio, total_img_ratio = _page_raster_coverage(page)
            is_scanned_raster_only = (len(text_blocks) == 0) and (
                max_img_ratio >= 0.40 or total_img_ratio >= 0.50
            )
            page_warnings: list[str] = []
            if is_scanned_raster_only:
                scanned_raster_pages.append(page_no)
                page_warnings.append("scannedPdfNeedsOcr")

            pages_data.append({
                "pageNumber": page_no,
                "sourcePageId": source_page_id,
                "paperFormat": paper_format,
                "orientation": orientation,
                "widthMm": width_mm,
                "heightMm": height_mm,
                "rotation": int(page.rotation),
                "bookmarks": page_bookmarks,
                "inferredTitle": inferred_title,
                "inferredCategory": classification["category"],
                "inferredCategoryLabel": classification["label"],
                "confidence": classification["confidence"],
                "recommendedPageBand": classification["recommendedPageBand"],
                "manifestKind": classification["manifestKind"],
                "secondaryCategories": classification["secondaryCategories"],
                "categoryScores": classification["scores"],
                "renderedImage": rendered_rel,
                "candidates": extracted["candidates"],
                "switchTags": extracted["switchTags"],
                "wireNumbers": extracted["wireNumbers"],
                "cableSpecs": extracted["cableSpecs"],
                "cableTags": extracted["cableTags"],
                "textBlockCount": len(text_blocks),
                "imageCount": image_count,
                "rasterCoverageRatio": round(total_img_ratio, 3),
                "isScannedRasterOnly": is_scanned_raster_only,
                "warnings": page_warnings,
                "textBlocks": text_blocks,
                "rawTextPreview": page_text[:400],
            })

    after_sha = sha256_file(source)
    if after_sha != before_sha:
        raise ValueError("The input PDF changed during extraction. Use a stable copy.")

    unique_by_category = {key: _dedupe(values) for key, values in all_by_category.items()}
    device_categories = [k for k in CANDIDATE_CATEGORIES if k != "ip"]
    total_unique_devices = len(_dedupe([tag for k in device_categories for tag in unique_by_category[k]]))

    warnings: list[dict] = []
    if scanned_raster_pages:
        warnings.append({
            "code": "scannedPdfNeedsOcr",
            "severity": "warning",
            "pages": scanned_raster_pages,
            "scannedPageCount": len(scanned_raster_pages),
            "totalPages": page_count,
            "message": (
                f"{len(scanned_raster_pages)} of {page_count} page(s) have 0 extractable text blocks with large raster image coverage "
                f"(pages: {', '.join(str(p) for p in scanned_raster_pages)}). "
                "This PDF appears to be scanned/raster-only and needs OCR or visual review of the rendered PNGs."
            ),
        })

    inventory = {
        "schemaVersion": 1,
        "tool": "extract_legacy_pdf",
        "sourceDocument": {
            "id": resolved_source_id,
            "fileName": source.name,
            "sha256": before_sha,
            "bytes": file_size,
            "pageCount": page_count,
            "unchanged": True,
            "pdfMetadata": pdf_meta,
        },
        "bookmarks": bookmarks_raw,
        "warnings": warnings,
        "summary": {
            "pageCount": page_count,
            "renderedPages": rendered_count,
            "renderDpi": dpi if render else None,
            "paperFormats": dict(paper_counts),
            "categoryCounts": dict(category_counts),
            "totalUniqueCandidateDevices": total_unique_devices,
            "uniqueCandidatesByCategory": unique_by_category,
            "uniqueCableSpecs": _dedupe(all_cable_specs),
            "scannedRasterOnlyPages": scanned_raster_pages,
            "warnings": warnings,
        },
        "pages": pages_data,
    }

    # Build a check_source_coverage.py-compatible draft source-manifest skeleton.
    source_pages = [p["sourcePageId"] for p in pages_data]
    source_page_titles = {p["sourcePageId"]: p["inferredTitle"] for p in pages_data}
    draft_blocks = []
    for p in pages_data:
        all_page_tags = _dedupe(
            [tag for k in device_categories for tag in p["candidates"][k]]
            + p["switchTags"]
        )
        block_id = f"{p['sourcePageId'].lower()}-{sanitize_slug(p['inferredCategory'], 'block')}"
        block = {
            "id": block_id,
            "sourcePage": p["sourcePageId"],
            "title": p["inferredTitle"],
            "reviewStatus": "draft",
            "inferredCategory": p["inferredCategory"],
            "confidence": p["confidence"],
            "recommendedPageBand": p["recommendedPageBand"],
            "targetPages": [],
            "requiredDeviceTags": [],
            "candidateDeviceTags": all_page_tags,
            "candidateIps": p["candidates"]["ip"],
            "candidateCableSpecs": p["cableSpecs"],
            "pendingProperties": [
                "草稿骨架：请工程师逐页核准功能分块、填入实际原生目标页码 targetPages 及关键器件完整位号 requiredDeviceTags 后转正。",
                *(
                    ["scannedPdfNeedsOcr: 该页为无文字层的纯栅格扫描图，需先做 OCR 或对照审图 PNG 人工录入器件与接线。"]
                    if p.get("isScannedRasterOnly") else []
                ),
            ],
        }
        if p["manifestKind"]:
            block["kind"] = p["manifestKind"]
        if p["renderedImage"]:
            block["previewImage"] = p["renderedImage"]
        draft_blocks.append(block)

    manifest_draft = {
        "schemaVersion": 1,
        "reviewStatus": "draft",
        "reviewNotice": (
            "由 extract_legacy_pdf.py 自动生成的旧图覆盖清单草稿。结构直接兼容 scripts/check_source_coverage.py，"
            "请按每页审图 PNG 逐页核对拆分块、填入最终 targetPages 与 requiredDeviceTags，并将 reviewStatus 改为 approved 后另存为 source-manifest.json。"
        ),
        "sourceDocument": {
            "id": resolved_source_id,
            "fileName": source.name,
            "revision": "DRAFT",
            "sha256": before_sha,
            "pageCount": page_count,
            "description": f"Auto-extracted draft inventory from {source.name} ({page_count} pages).",
        },
        "sourcePages": source_pages,
        "sourcePageTitles": source_page_titles,
        "blocks": draft_blocks,
    }

    inventory_path = out_dir / "legacy-inventory.json"
    manifest_path = out_dir / "source-manifest.draft.json"
    write_report(inventory_path, json.dumps(inventory, ensure_ascii=False, indent=2) + "\n")
    write_report(manifest_path, json.dumps(manifest_draft, ensure_ascii=False, indent=2) + "\n")

    return {
        "inventory": inventory,
        "manifestDraft": manifest_draft,
        "inventoryPath": str(inventory_path),
        "manifestDraftPath": str(manifest_path),
        "pagesDir": str(pages_dir) if render else None,
    }


def main(argv=None) -> int:
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pdf", type=Path, help="Path to the legacy schematic PDF file")
    parser.add_argument("--output-dir", type=Path, required=True, help="Directory for JSON outputs and page PNGs")
    parser.add_argument("--dpi", type=float, default=150.0, help="PNG render resolution in DPI (default: 150)")
    parser.add_argument("--no-render", action="store_true", help="Skip rendering per-page PNG images")
    parser.add_argument("--source-id", help="Short source document identifier (default: derived from PDF filename)")
    args = parser.parse_args(argv)
    try:
        result = extract_legacy_pdf(
            args.pdf,
            args.output_dir,
            dpi=args.dpi,
            render=not args.no_render,
            source_id=args.source_id,
        )
        summary = {
            "sourceId": result["inventory"]["sourceDocument"]["id"],
            "sha256": result["inventory"]["sourceDocument"]["sha256"],
            "pageCount": result["inventory"]["summary"]["pageCount"],
            "renderedPages": result["inventory"]["summary"]["renderedPages"],
            "categoryCounts": result["inventory"]["summary"]["categoryCounts"],
            "totalUniqueCandidateDevices": result["inventory"]["summary"]["totalUniqueCandidateDevices"],
            "warnings": result["inventory"]["warnings"],
            "inventoryPath": result["inventoryPath"],
            "manifestDraftPath": result["manifestDraftPath"],
        }
        print(json.dumps(summary, ensure_ascii=False, indent=2))
        return 0
    except (OSError, ValueError, RuntimeError) as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
