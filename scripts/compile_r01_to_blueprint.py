"""Compile formal R01 intake records into a schemaVersion=1 EPLAN DSL project blueprint JSON."""

from __future__ import annotations

import argparse
from collections import defaultdict
import json
import math
import os
from pathlib import Path
import re
import sys
from zipfile import BadZipFile

if __package__:
    from ._common import SKILL_ROOT, configure_stdio
    from . import compile_intake_to_spec as spec_compiler
    from . import inspect_intake as intake
    from .partscheck_match import write_report
else:
    from _common import SKILL_ROOT, configure_stdio
    import compile_intake_to_spec as spec_compiler
    import inspect_intake as intake
    from partscheck_match import write_report


DEFAULT_FRAME = "STANDARD_IEC_A4_LANDSCAPE"
DEFAULT_BOTTOM_LEFT = [40, 56]
DEFAULT_TOP_RIGHT = [402, 268]
DEFAULT_GRID_MM = 4
BRAND_PINOUT_PRESETS_PATH = SKILL_ROOT / "catalog" / "brand-pinout-presets.json"
IP_PATTERN = re.compile(r"\b(?:\d{1,3}\.){3}\d{1,3}\b")
COUNTER_PATTERN = re.compile(r"(\d+)")
EXTENDED_POINT_TYPES = {
    "DI": "DI", "DO": "DO", "DQ": "DO",
    "AI": "AI", "AO": "AO", "AQ": "AO",
    "F-DI": "DI", "FDI": "DI",
    "F-DO": "DO", "F-DQ": "DO", "FDO": "DO", "FDQ": "DO",
    "RTD": "AI", "TC": "AI", "HSC": "DI",
}
ALLOWED_DC_VOLTAGES = (12.0, 24.0, 48.0, 110.0)


def _norm_key(value: str | None) -> str:
    if not value:
        return ""
    return re.sub(r"[\s_\-./]+", "", value.strip()).casefold()


def _clean_ident(value: str | None) -> str:
    if not value:
        return ""
    return value.strip().lstrip("=+-")


def _qualify_tag(plant: str, location: str, raw_tag: str) -> str:
    tag = (raw_tag or "").strip()
    if not tag:
        return ""
    if tag.startswith("="):
        return tag
    if tag.startswith("+"):
        return f"={plant}{tag}" if plant else tag
    body = tag.lstrip("-")
    loc = _clean_ident(location)
    if plant and loc:
        return f"={plant}+{loc}-{body}"
    return body


def _load_resolved_parts(path: Path | None) -> tuple[list[dict], dict[str, dict]]:
    """Load resolved-parts.json in items/results/parts or bare-list format."""
    if path is None:
        return [], {}
    raw = json.loads(path.read_text(encoding="utf-8-sig"))
    if isinstance(raw, list):
        rows = raw
    elif isinstance(raw, dict):
        rows = None
        for key in ("items", "results", "parts"):
            if key in raw and isinstance(raw[key], list):
                rows = raw[key]
                break
        if rows is None:
            raise ValueError(f"Expected 'items', 'results', or 'parts' array in {path}")
    else:
        raise ValueError(f"Expected a JSON object or array in {path}")

    articles: list[dict] = []
    index: dict[str, dict] = {}
    seen: set[tuple[str, str]] = set()
    failed_statuses = {
        "failed", "error", "unresolved", "unmatched", "not_found", "notfound", "skipped", "excluded"
    }

    for row in rows:
        if not isinstance(row, dict):
            continue
        status = str(row.get("status") or "").strip().casefold()
        if status in failed_statuses:
            continue
        if row.get("resolved") is False or row.get("success") is False or row.get("ok") is False:
            continue

        part_nr = (
            row.get("partNumber")
            or row.get("partNr")
            or row.get("matchedPartNumber")
            or row.get("articleNumber")
        )
        identity_source = str(row.get("identitySource") or "").strip().casefold()
        if not part_nr and identity_source == "unresolved":
            continue
        part_nr = str(part_nr or row.get("query") or row.get("requestedModel") or "").strip()
        if not part_nr:
            continue

        variant = str(row.get("variant") or row.get("articleVariant") or row.get("variantNr") or "1").strip() or "1"
        portal = row.get("portal") if isinstance(row.get("portal"), dict) else {}
        dims = row.get("dimensionsMm") if isinstance(row.get("dimensionsMm"), dict) else (
            row.get("dimensions") if isinstance(row.get("dimensions"), dict) else {}
        )
        portal_dims = portal.get("dimensionsMm") if isinstance(portal.get("dimensionsMm"), dict) else {}

        def _dim(name: str) -> float:
            for source in (dims, row, portal_dims):
                for candidate in (name, f"{name}Mm"):
                    val = spec_compiler.number(source.get(candidate)) if isinstance(source, dict) else None
                    if val is not None:
                        return val
            return 0.0

        needs_user_decision = (
            row.get("requiresUserDecision") is True
            or str(row.get("source") or "").strip().casefold() == "needs_user_decision"
        )
        article = {
            "partNumber": part_nr,
            "variant": variant,
            "orderNumber": str(row.get("orderNumber") or row.get("orderNr") or portal.get("orderNumber") or "").strip() or None,
            "typeNumber": str(row.get("typeNumber") or row.get("typeNr") or row.get("model") or portal.get("typeNumber") or "").strip() or None,
            "description": str(row.get("description") or row.get("descr1") or row.get("name") or "").strip() or None,
            "source": "needs_user_decision" if needs_user_decision else str(row.get("source") or row.get("tier") or row.get("identitySource") or "resolved-parts").strip(),
            "widthMm": _dim("width"),
            "heightMm": _dim("height"),
            "depthMm": _dim("depth"),
            "macroPath": str(row.get("macroPath") or row.get("macro2dPath") or row.get("selectedMacro") or "").strip() or None,
            "groupSymbolMacroPath": str(row.get("groupSymbolMacroPath") or row.get("panelMacroPath") or "").strip() or None,
        }
        if needs_user_decision:
            article["requiresUserDecision"] = True
        article = {k: v for k, v in article.items() if v not in (None, "", 0.0) or k in ("partNumber", "variant", "requiresUserDecision")}

        key = (part_nr.casefold(), variant.casefold())
        if key not in seen:
            seen.add(key)
            articles.append(article)

        for alias in (
            part_nr,
            row.get("query"),
            row.get("requestedModel"),
            article.get("orderNumber"),
            article.get("typeNumber"),
        ):
            nk = _norm_key(str(alias) if alias else None)
            if nk and nk not in index:
                index[nk] = article

    return articles, index


def _deep_merge(base: dict, patch: dict) -> dict:
    merged = dict(base)
    for key, val in patch.items():
        if isinstance(merged.get(key), dict) and isinstance(val, dict):
            merged[key] = _deep_merge(merged[key], val)
        else:
            merged[key] = val
    return merged


def _classify_drive_kind(drive_scheme: str, category: str) -> str:
    text = f"{drive_scheme} {category}"
    if re.search(r"伺服|servo", text, re.I):
        return "Servo"
    if re.search(r"变频|vfd|inverter|变频器", text, re.I):
        return "Vfd"
    if re.search(r"星三角|star[\s\-_]*delta|y[\-/]Δ", text, re.I):
        return "StarDelta"
    if re.search(r"正反转|reversing|可逆", text, re.I):
        return "Reversing"
    return "DirectOnLine"


def _classify_operator_kind(category: str, text: str) -> str:
    combined = f"{category} {text}"
    if re.search(r"hmi|触摸屏|人机界面|面板", combined, re.I):
        return "HmiPanel"
    if re.search(r"三色灯|警示灯|信号灯柱|塔灯|stack\s*light", combined, re.I):
        return "StackLight"
    if re.search(r"急停|e[\-]?stop|emergency", combined, re.I):
        return "EmergencyStop"
    if re.search(r"旋钮|选择开关|手自动|selector", combined, re.I):
        return "SelectorSwitch"
    if re.search(r"带灯按钮|发光按钮|illuminated", combined, re.I):
        return "IlluminatedButton"
    if re.search(r"仪表|表头|电压表|电流表|温控表|meter", combined, re.I):
        return "PanelMeter"
    if re.search(r"指示灯|信号灯|pilot\s*lamp", combined, re.I):
        return "PilotLamp"
    if re.search(r"停止|常闭|\bnc\b", combined, re.I):
        return "PushButtonNC"
    return "PushButtonNO"


def _classify_plc_field_kind(role: str, category: str, text: str, normal_state: str) -> str:
    combined = f"{category} {text}"
    if role in ("AnalogInput", "AnalogOutput"):
        return "AnalogTransmitter"
    if role == "DigitalOutput":
        if re.search(r"阀|电磁阀|valve", combined, re.I):
            return "SolenoidValve"
        if re.search(r"指示灯|信号灯|lamp", combined, re.I):
            return "PilotLamp"
        if re.search(r"继电器|接触器|relay|coil", combined, re.I):
            return "RelayCoil"
        return "CrossPageOnly"
    if re.search(r"接近|光电|磁性|传感器|sensor|switch", combined, re.I):
        if re.search(r"\bnpn\b", combined, re.I):
            return "Sensor3WireNpn"
        return "Sensor3WirePnp"
    if re.search(r"按钮|button|急停", combined, re.I):
        if re.search(r"常闭|\bnc\b|停止", f"{normal_state} {combined}", re.I):
            return "PushButtonNC"
        return "PushButtonNO"
    return "CrossPageOnly"


def _extract_ip(value: str) -> str | None:
    match = IP_PATTERN.search(value or "")
    return match.group(0) if match else None


def _parse_slot_number(raw: str, fallback: int) -> int:
    match = COUNTER_PATTERN.search(raw or "")
    return int(match.group(1)) if match else fallback


def _is_spare_text(value: str) -> bool:
    return bool(re.search(r"备用|未接线|预留|spare", value or "", re.I))


def _is_door_face(face: str | None) -> bool:
    return bool(re.search(r"柜门|门板|\bdoor\b", face or "", re.I))


def _is_field_face(face: str | None) -> bool:
    return bool(re.search(r"设备现场|现场|\bfield\b|\bmachine\b|\bexternal\b", face or "", re.I))


def _is_cabinet_face(face: str | None) -> bool:
    if _is_door_face(face) or _is_field_face(face):
        return False
    return bool(re.search(r"柜内|安装板|\bcabinet\b|\bpanel\b|\benclosure\b|\binternal\b", face or "", re.I))


def _is_psu_category(text: str | None) -> bool:
    return bool(re.search(r"电源|\bpsu\b|power[\s_-]*supply|开关电源|直流电源", text or "", re.I))


def _is_switch_category(text: str | None) -> bool:
    return bool(re.search(r"交换机|\bswitch\b", text or "", re.I))


def _load_brand_pinout_presets(path: Path | None = None) -> dict[str, dict]:
    """Load exact orderNumber presets from catalog/brand-pinout-presets.json."""
    target = path or BRAND_PINOUT_PRESETS_PATH
    if not target.is_file():
        return {}
    try:
        raw = json.loads(target.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        return {}
    presets = raw.get("presets") if isinstance(raw, dict) else None
    if not isinstance(presets, list):
        return {}
    index: dict[str, dict] = {}
    for entry in presets:
        if not isinstance(entry, dict) or not entry.get("exact"):
            continue
        order_nr = str(entry.get("orderNumber") or "").strip()
        if order_nr:
            nk = _norm_key(order_nr)
            if nk and nk not in index:
                index[nk] = entry
    return index


def _find_pinout_preset(presets_index: dict[str, dict], *candidates: str | None) -> dict | None:
    if not presets_index:
        return None
    for raw in candidates:
        if not raw:
            continue
        text = str(raw).strip()
        for variant in (text, text.split(".", 1)[-1] if "." in text else ""):
            nk = _norm_key(variant)
            if nk and nk in presets_index:
                return presets_index[nk]
    return None


def _preset_evidence_text(preset: dict | None) -> str | None:
    if not isinstance(preset, dict):
        return None
    ev = preset.get("evidence")
    if not isinstance(ev, dict) or not ev.get("manual"):
        return None
    ident = preset.get("orderNumber") or preset.get("id") or "preset"
    section = f" ({ev['section']})" if ev.get("section") else ""
    return f"Preset {ident}: {ev['manual']}{section}"


def _extract_psu_pins_from_preset(preset: dict | None) -> dict | None:
    if not isinstance(preset, dict) or preset.get("category") != "power-supply":
        return None
    power_pins = (preset.get("pinGroups") or {}).get("power")
    if not isinstance(power_pins, list) or not power_pins:
        return None
    ac_pins: list[str] = []
    earth_pin: str | None = None
    pos_pin: str | None = None
    ret_pin: str | None = None
    for row in power_pins:
        if not isinstance(row, dict):
            continue
        pin = str(row.get("pin") or "").strip()
        label = str(row.get("label") or "").strip().casefold()
        up = pin.upper().replace(" ", "")
        if not pin:
            continue
        if up in {"FG", "PE", "FE", "GND"} or "earth" in label or "ground" in label:
            earth_pin = earth_pin or pin
        elif up in {"+V", "V+", "L+", "+", "+24V", "+12V", "+48V", "+110V", "DC+"} or (
            "dc" in label and ("positive" in label or "+" in pin)
        ):
            pos_pin = pos_pin or pin
        elif up in {"-V", "V-", "M", "-", "0V", "L-", "DC-"} or (
            "dc" in label and ("return" in label or "0 v" in label or "common" in label or "-" in pin)
        ):
            ret_pin = ret_pin or pin
        elif up in {"L", "L1", "L2", "L3", "N", "AC1", "AC2"} or "ac" in label or "mains" in label:
            ac_pins.append(pin)
    return {
        "acSupplyPins": ac_pins or None,
        "earthPin": earth_pin,
        "positivePin": pos_pin,
        "returnPin": ret_pin,
        "pinEvidence": _preset_evidence_text(preset),
    }


def _layout_overview_blocks(
    cabinet_list: list[tuple[str, spec_compiler.Record]],
    stations: dict[str, spec_compiler.Record],
    bottom_left: list[float] | tuple[float, float] = DEFAULT_BOTTOM_LEFT,
    top_right: list[float] | tuple[float, float] = DEFAULT_TOP_RIGHT,
) -> list[dict]:
    """Place cabinet and station overview blocks cleanly inside [bottomLeft..topRight], wrapping rows when needed."""
    bl_x, bl_y = float(bottom_left[0]), float(bottom_left[1])
    tr_x, tr_y = float(top_right[0]), float(top_right[1])
    min_x, max_x = bl_x + 8.0, tr_x - 8.0
    min_y, max_y = bl_y + 8.0, tr_y - 8.0
    usable_w = max(40.0, max_x - min_x)
    usable_h = max(40.0, max_y - min_y)

    cab_count = len(cabinet_list)
    st_count = len(stations)
    cab_max_cols = 5
    st_max_cols = 6
    cab_rows = math.ceil(cab_count / cab_max_cols) if cab_count else 0
    st_rows = math.ceil(st_count / st_max_cols) if st_count else 0

    blocks: list[dict] = []

    def place_group(
        items: list[tuple[str, spec_compiler.Record]],
        *,
        is_cabinet: bool,
        rows: int,
        y_top: float,
        y_bottom: float,
        max_w: float,
        pref_h: float,
        fixed_single_y: float | None,
    ) -> None:
        if not items or rows <= 0:
            return
        count = len(items)
        cols = math.ceil(count / rows)
        gap_x = 12.0 if cols <= 4 else (10.0 if cols == 5 else 8.0)
        if cols > 1 and usable_w - gap_x * (cols - 1) < cols * 24.0:
            gap_x = max(4.0, (usable_w - cols * 24.0) / max(1, cols - 1))
        block_w = min(max_w, (usable_w - gap_x * (cols - 1)) / cols)
        block_w = max(16.0, block_w)
        step_x = block_w + gap_x

        band_h = max(12.0, y_top - y_bottom)
        row_gap = 8.0 if rows > 1 else 0.0
        if rows > 1 and band_h - row_gap * (rows - 1) < rows * 16.0:
            row_gap = max(3.0, (band_h - rows * 16.0) / max(1, rows - 1))
        block_h = min(pref_h, (band_h - row_gap * (rows - 1)) / rows)
        block_h = max(10.0, block_h)

        for idx, (ident, rec) in enumerate(items):
            r_idx = idx // cols
            c_idx = idx % cols
            gx = min_x + c_idx * step_x
            if gx + block_w > max_x:
                gx = max(min_x, max_x - block_w)
            if fixed_single_y is not None and rows == 1:
                gy = min(max(fixed_single_y, min_y), max_y - block_h)
            else:
                gy = y_top - (r_idx + 1) * block_h - r_idx * row_gap
                gy = max(min_y, min(gy, max_y - block_h))
            blocks.append({
                "id": ident,
                "label": (rec.at(2) if is_cabinet else rec.at(3)) or ident,
                "category": "Cabinet" if is_cabinet else "Machine",
                "shapeKind": "Cabinet" if is_cabinet else "Equipment",
                "gridX": round(gx, 1),
                "gridY": round(gy, 1),
                "widthMm": round(block_w, 1),
                "heightMm": round(block_h, 1),
                "note": rec.at(6) or None,
            })

    if cab_rows <= 1 and st_rows <= 1:
        place_group(
            cabinet_list,
            is_cabinet=True,
            rows=cab_rows,
            y_top=max_y,
            y_bottom=max(min_y, 160.0),
            max_w=72.0,
            pref_h=40.0,
            fixed_single_y=188.0,
        )
        place_group(
            list(stations.items()),
            is_cabinet=False,
            rows=st_rows,
            y_top=min(max_y, 152.0),
            y_bottom=min_y,
            max_w=68.0,
            pref_h=36.0,
            fixed_single_y=96.0,
        )
    else:
        total_rows = max(1, cab_rows + st_rows)
        band_gap = 12.0 if (cab_rows > 0 and st_rows > 0) else 0.0
        avail_h = max(24.0, usable_h - band_gap)
        cab_band_h = avail_h * (cab_rows / total_rows) if cab_rows else 0.0
        st_band_h = avail_h * (st_rows / total_rows) if st_rows else 0.0
        if cab_rows:
            place_group(
                cabinet_list,
                is_cabinet=True,
                rows=cab_rows,
                y_top=max_y,
                y_bottom=max_y - cab_band_h,
                max_w=72.0,
                pref_h=40.0,
                fixed_single_y=None,
            )
        if st_rows:
            st_top = (max_y - cab_band_h - band_gap) if cab_rows else max_y
            place_group(
                list(stations.items()),
                is_cabinet=False,
                rows=st_rows,
                y_top=st_top,
                y_bottom=min_y,
                max_w=68.0,
                pref_h=36.0,
                fixed_single_y=None,
            )
    return blocks


def _collect_note_lines(*values: str | None) -> list[str]:
    lines: list[str] = []
    seen: set[str] = set()
    for raw in values:
        if not raw:
            continue
        for part in re.split(r"[\r\n]+", str(raw)):
            cleaned = part.strip()
            if not cleaned or cleaned in intake.NON_REFERENCES:
                continue
            key = cleaned.casefold()
            if key not in seen:
                seen.add(key)
                lines.append(cleaned)
    return lines


def _format_wire_cross_section(raw: str | None) -> str | None:
    if not raw:
        return None
    text = str(raw).strip()
    if not text or text in intake.NON_REFERENCES:
        return None
    num = spec_compiler.number(text)
    if num is not None and num > 0:
        formatted = f"{num:g}"
        return f"{formatted}mm²"
    match = re.search(r"(\d+(?:\.\d+)?)\s*(?:mm2|mm²|平方)", text, re.I)
    if match:
        return f"{match.group(1)}mm²"
    return None


def _relative_ref(target: Path | None, base_dir: Path | None) -> str | None:
    if target is None:
        return None
    if base_dir is not None:
        try:
            rel = os.path.relpath(str(target.resolve()), str(base_dir.resolve()))
            return rel.replace("\\", "/")
        except ValueError:
            pass
    return target.name


def compile_blueprint(
    workbook_path: Path,
    *,
    resolved_parts_path: Path | None = None,
    plant: str | None = None,
    frame: str | None = None,
    overrides: dict | None = None,
    output_path: Path | None = None,
) -> dict:
    """Compile formal R01 records into a schemaVersion=1 project blueprint dictionary."""
    checked = intake.inspect(workbook_path)
    if not checked["workbookUnchanged"]:
        raise ValueError("The workbook changed during inspection.")

    tables = spec_compiler.read_records(workbook_path)
    if intake.sha256(workbook_path) != checked["workbookSha256"]:
        raise ValueError("The workbook changed while compiling the blueprint.")

    overrides = overrides or {}
    unresolved: list[dict] = []
    for raw_issue in checked["issues"]:
        unresolved.append({
            "code": f"intake_{raw_issue.get('reason', 'issue')}",
            "subject": raw_issue.get("field") or raw_issue.get("sheet") or "workbook",
            "detail": f"Intake {raw_issue.get('severity', 'warning')} on {raw_issue.get('sheet', '')}: {raw_issue.get('reason', '')}",
            **({"sheet": raw_issue["sheet"]} if raw_issue.get("sheet") else {}),
            **({"row": raw_issue["row"]} if raw_issue.get("row") is not None else {}),
        })
    for missing_sheet in checked["missingBusinessSheets"]:
        unresolved.append({
            "code": "intake_missing_business_sheet",
            "subject": missing_sheet,
            "sheet": missing_sheet,
            "detail": f"Business sheet '{missing_sheet}' is missing from the intake workbook.",
        })

    def add_unresolved(sheet: str | None, row_number: int | None, subject: str, code: str, detail: str) -> None:
        entry = {"code": code, "subject": subject, "detail": detail}
        if sheet:
            entry["sheet"] = sheet
        if row_number is not None:
            entry["row"] = row_number
        unresolved.append(entry)

    resolved_articles, resolved_index = _load_resolved_parts(resolved_parts_path)
    pinout_presets = _load_brand_pinout_presets()
    for art in resolved_articles:
        if art.get("requiresUserDecision") or str(art.get("source") or "").casefold() == "needs_user_decision":
            add_unresolved(
                None, None, art["partNumber"], "resolved_part_needs_user_decision",
                f"Resolved part '{art['partNumber']}' has no verified official 2D macro (needs_user_decision); "
                "confirm official macro, swap model, or explicitly authorize procedural fallback with user approval."
            )

    # 1. Plant, cabinet locations, and drawing defaults
    stations = tables["设备工位"]
    cabinets = tables["箱柜"]
    devices_table = tables["器件"]
    power_table = tables["电源分支"]
    plc_modules = tables["PLC与模块"]
    signals_table = tables["信号点位"]
    drives_table = tables["驱动电机"]
    cylinders_table = tables["气缸阀组"]
    safety_table = tables["安全功能"]
    cables_table = tables["电缆网络"]
    interfaces_table = tables["特殊接口"]
    attachments_table = tables["布局附件"]

    chosen_plant = _clean_ident(plant or overrides.get("plant"))
    if not chosen_plant:
        for rec in stations.values():
            candidate = _clean_ident(rec.at(5) or rec.at(2) or rec.at(1))
            if candidate and candidate.upper() != "COMMON":
                chosen_plant = candidate
                break
    if not chosen_plant or chosen_plant.upper() == "COMMON":
        chosen_plant = "LINE01"
        add_unresolved(
            "设备工位", None, "project.plant", "missing_plant_designation",
            "No valid plant designation found in R01 or --plant; placeholder LINE01 emitted for review."
        )

    primary_location = _clean_ident(overrides.get("location"))
    cabinet_list: list[tuple[str, spec_compiler.Record]] = list(cabinets.items())
    if not primary_location and cabinet_list:
        preferred = [
            cid for cid, rec in cabinet_list
            if re.search(r"主控|总控|控制柜|main", rec.at(3) + " " + rec.at(2), re.I)
        ]
        primary_location = _clean_ident(preferred[0] if preferred else cabinet_list[0][0])
    if not primary_location:
        primary_location = "c01"
        add_unresolved(
            "箱柜", None, "project.location", "missing_primary_cabinet",
            "No cabinet record found in R01; defaulting primary location to c01."
        )

    field_location = _clean_ident(overrides.get("fieldLocation")) or "f01"
    chosen_frame = (frame or overrides.get("frame") or DEFAULT_FRAME).strip()

    # 2. Index devices & resolve parts without inventing unknown models
    device_info: dict[str, dict] = {}
    articles_by_key: dict[tuple[str, str], dict] = {
        (a["partNumber"].casefold(), str(a.get("variant", "1")).casefold()): a
        for a in resolved_articles
    }

    for dev_id, rec in devices_table.items():
        cab = _clean_ident(rec.at(3)) or primary_location
        face = rec.at(4)
        category = rec.at(6)
        func_text = rec.at(7) or dev_id
        model_status = rec.at(8)
        raw_model = rec.at(9)
        brand = rec.at(10)
        net_field = rec.at(11)
        rating_ref = rec.at(12)
        reserved_tag = rec.at(13)

        resolved_art = resolved_index.get(_norm_key(raw_model))
        preset = _find_pinout_preset(pinout_presets, raw_model, (resolved_art or {}).get("partNumber"))
        part_number = None
        if resolved_art is not None:
            part_number = resolved_art["partNumber"]
        elif model_status in ("已确定", "引用母版") and raw_model and not intake.UNCONFIRMED_MODEL.match(raw_model):
            part_number = raw_model
            art_key = (part_number.casefold(), "1")
            if art_key not in articles_by_key:
                preset_dims = (preset or {}).get("dimensionsMm") if isinstance((preset or {}).get("dimensionsMm"), dict) else {}
                art_entry = {
                    "partNumber": part_number,
                    "variant": "1",
                    "typeNumber": raw_model,
                    "description": func_text,
                    "source": "r01",
                }
                for dim_k, out_k in (("width", "widthMm"), ("height", "heightMm"), ("depth", "depthMm")):
                    dval = spec_compiler.number(preset_dims.get(dim_k)) if preset_dims else None
                    if dval is not None:
                        art_entry[out_k] = dval
                articles_by_key[art_key] = art_entry
        else:
            add_unresolved(
                rec.sheet, rec.number, dev_id, "unconfirmed_part_model",
                f"Device '{dev_id}' has model status '{model_status or 'blank'}' / model '{raw_model or 'blank'}'; confirm part before release."
            )

        loc_for_tag = field_location if _is_field_face(face) else cab
        tag_core = reserved_tag or dev_id
        device_info[dev_id] = {
            "id": dev_id,
            "station": rec.at(2),
            "cabinet": cab,
            "face": face,
            "category": category,
            "description": func_text,
            "partNumber": part_number,
            "model": raw_model,
            "brand": brand,
            "ipAddress": _extract_ip(net_field),
            "networkRaw": net_field,
            "ratingRef": rating_ref,
            "fullTag": _qualify_tag(chosen_plant, loc_for_tag, tag_core),
            "shortTag": _clean_ident(tag_core),
            "preset": preset,
            "record": rec,
        }

    # Index interfaces by cable ID
    interfaces_by_cable: dict[str, list[spec_compiler.Record]] = defaultdict(list)
    for rec in interfaces_table.values():
        interfaces_by_cable[rec.at(2)].append(rec)

    # Index cables by ID and endpoints
    cables_by_id = dict(cables_table)

    # 3. Overview (/1, /2) — place blocks in A4 page mm coordinates inside [bottomLeft..topRight]
    overview_section = None
    overview_blocks = _layout_overview_blocks(cabinet_list, stations, DEFAULT_BOTTOM_LEFT, DEFAULT_TOP_RIGHT)

    overview_routes = []
    block_ids = {b["id"] for b in overview_blocks}
    for cable_id, rec in cables_by_id.items():
        src_dev = device_info.get(rec.at(3))
        dst_dev = device_info.get(rec.at(5))
        from_blk = src_dev["cabinet"] if src_dev and src_dev["cabinet"] in block_ids else (rec.at(3) if rec.at(3) in block_ids else None)
        to_blk = dst_dev["station"] if dst_dev and _is_field_face(dst_dev["face"]) and dst_dev["station"] in block_ids else (
            dst_dev["cabinet"] if dst_dev and dst_dev["cabinet"] in block_ids else (rec.at(5) if rec.at(5) in block_ids else None)
        )
        if from_blk and to_blk and from_blk != to_blk:
            purpose = rec.at(2).upper()
            kind = "Power" if (purpose not in spec_compiler.NETWORK_PURPOSES and
                               re.search(r"动力|电源|主电源|电机|power", rec.at(2), re.I)) else "Control"
            overview_routes.append({
                "fromBlockId": from_blk,
                "toBlockId": to_blk,
                "kind": kind,
                "label": rec.at(2) or cable_id,
                "cableTag": _qualify_tag(chosen_plant, primary_location, cable_id),
            })

    mech_dxf = None
    mech_evidence = None
    for att_id, rec in attachments_table.items():
        if re.search(r"\.dxf$", rec.at(5), re.I) or re.search(r"总图|机械", rec.at(2) + " " + rec.at(4), re.I):
            if rec.at(5) and rec.at(5).lower().endswith(".dxf"):
                mech_dxf = rec.at(5)
                mech_evidence = f"{att_id}: {rec.at(4)} ({rec.at(6)})"
                break

    if overview_blocks or mech_dxf:
        overview_summary_notes = _collect_note_lines(
            *(rec.at(9) for rec in stations.values()),
            *(f"进出线方向：{rec.at(13)}" if rec.at(13) and rec.at(13) not in intake.NON_REFERENCES else None for _, rec in cabinet_list),
            *(f"防护与环境：{rec.at(14)}" if rec.at(14) and rec.at(14) not in intake.NON_REFERENCES else None for _, rec in cabinet_list),
            *(f"散热/分区：{rec.at(15)}" if rec.at(15) and rec.at(15) not in intake.NON_REFERENCES else None for _, rec in cabinet_list),
            *(rec.at(16) for _, rec in cabinet_list),
        )
        zone_areas = _collect_note_lines(*(rec.at(6) for rec in stations.values()))
        overview_section = {
            "plant": chosen_plant,
            "location": primary_location,
            "frame": chosen_frame,
            "blocks": [{k: v for k, v in b.items() if v is not None} for b in overview_blocks],
            "routes": overview_routes,
            "includeLegend": True,
        }
        if zone_areas:
            overview_section["zoneTitle"] = zone_areas[0]
        if overview_summary_notes:
            overview_section["summaryNotes"] = overview_summary_notes
        if mech_dxf:
            overview_section["mechanicalDxfPath"] = mech_dxf
            overview_section["dxfEvidence"] = mech_evidence

    # 4. AC Inlets, AC Feeders, and DC Power Tree (12V/24V/48V/110V) from 电源分支
    ac_inlets = []
    ac_feeder_branches_by_cab: dict[str, list[dict]] = defaultdict(list)
    dc_units: dict[tuple[str, str], dict] = {}
    dc_children_by_parent: dict[str, list[spec_compiler.Record]] = defaultdict(list)

    for pwr_id, rec in power_table.items():
        parent_id = rec.at(3)
        if parent_id:
            dc_children_by_parent[parent_id].append(rec)

    ac_inlet_page_by_cab: dict[str, int] = defaultdict(lambda: 10)
    ac_inlet_max_page_by_cab: dict[str, int] = {}
    for pwr_id, rec in power_table.items():
        nature = rec.at(2)
        parent_id = rec.at(3)
        target_cab = _clean_ident(rec.at(6)) or primary_location
        voltage = spec_compiler.number(rec.at(8))
        phase_text = rec.at(9)
        protector = rec.at(11)
        cable_id = rec.at(14)

        config_text = f"{nature} {phase_text} {rec.at(8)}"
        explicit_dc = bool(re.search(r"\bdc\b|直流|\+/0v|\+/-|\+v|-v", config_text, re.I))
        explicit_ac = bool(re.search(r"\bac\b|交流|三相|单相|3p|1p|l1|l2|l3", config_text, re.I))
        is_dc = (
            (explicit_dc and not explicit_ac)
            or (voltage is not None and (voltage in (12.0, 24.0, 48.0) or 5.0 <= voltage <= 60.0) and not explicit_ac)
            or (voltage is not None and voltage == 110.0 and explicit_dc)
        )
        is_ac_inlet = (not parent_id) and (not is_dc) and (
            (voltage is not None and voltage >= 100.0) or bool(re.search(r"进线|总电源|主电源|\bac\b", nature, re.I))
        )

        if is_ac_inlet:
            inlet_page = ac_inlet_page_by_cab[target_cab]
            is_single = bool(re.search(r"单相|1p|220|230", f"{phase_text} {rec.at(8)}", re.I)) and not re.search(r"三相|3p|380|400", f"{phase_text} {rec.at(8)}", re.I)
            prot_dev = device_info.get(protector)
            cable_rec = cables_by_id.get(cable_id)
            supply_caption_parts = []
            if rec.at(8):
                v_str = f"{voltage:g}V" if voltage is not None else rec.at(8)
                supply_caption_parts.append(f"AC {v_str}")
            if phase_text:
                supply_caption_parts.append(phase_text)
            if rec.at(10) and rec.at(10) not in intake.NON_REFERENCES:
                supply_caption_parts.append(f"{rec.at(10)}A")
            supply_caption = " ".join(supply_caption_parts).strip() or None
            inlet_item = {
                "pageNumber": inlet_page,
                "location": target_cab,
                "title": rec.at(7) or ("单相交流进线" if is_single else "三相五线进线与总开关"),
                "system": "SinglePhaseThreeWire" if is_single else "ThreePhaseFiveWire",
                "layoutStyle": "R05BottomUp",
                "supplyCaption": supply_caption,
                "upstreamTag": _qualify_tag(chosen_plant, field_location, rec.at(5).split(":")[0] or f"{inlet_page}X1"),
                "upstreamPins": ["L", "N", "PE"] if is_single else ["L1", "L2", "L3", "N", "PE"],
                "stripTag": _qualify_tag(chosen_plant, target_cab, f"{inlet_page}XT1"),
                "terminals": ["L", "N", "PE"] if is_single else ["L1", "L2", "L3", "N", "PE"],
                "breakerTag": prot_dev["fullTag"] if prot_dev else _qualify_tag(chosen_plant, target_cab, protector or f"{inlet_page}QF1"),
                "breakerPart": prot_dev["partNumber"] if prot_dev else None,
                "outgoingNets": ["1L1", "N", "PE"] if is_single else ["1L1", "1L2", "1L3", "N", "PE"],
                "pinEvidence": rec.at(16) or None,
            }
            if cable_rec:
                inlet_item["cableTag"] = _qualify_tag(chosen_plant, target_cab, cable_id)
                inlet_item["cableType"] = cable_rec.at(9) or None
                inlet_item["cableLength"] = cable_rec.at(7) or None
            if not prot_dev or not prot_dev["partNumber"] or not rec.at(16):
                add_unresolved(
                    rec.sheet, rec.number, pwr_id, "ac_inlet_missing_evidence",
                    f"AC inlet '{pwr_id}' requires confirmed breaker part, cable cores, and terminal pinEvidence before generation."
                )
            ac_inlets.append({k: v for k, v in inlet_item.items() if v is not None})
            ac_inlet_max_page_by_cab[target_cab] = max(ac_inlet_max_page_by_cab.get(target_cab, 9), inlet_page)
            ac_inlet_page_by_cab[target_cab] = inlet_page + 1
        elif (not is_dc) and parent_id and ((voltage is not None and voltage >= 100.0) or re.search(r"\bac\b|馈线|支路|动力", nature, re.I)):
            prot_dev = device_info.get(protector)
            is_3p = bool(re.search(r"三相|3p|380|400", f"{phase_text} {rec.at(8)}", re.I))
            poles = 3 if is_3p else 2
            branch = {
                "breakerTag": prot_dev["fullTag"] if prot_dev else _qualify_tag(chosen_plant, target_cab, protector or pwr_id),
                "poles": poles,
                "breakerPart": prot_dev["partNumber"] if prot_dev else None,
                "description": rec.at(7) or pwr_id,
                "sourceNets": ["1L1", "1L2", "1L3"] if poles == 3 else ["1L1", "N"],
                "outgoingNets": [f"{pwr_id}_L1", f"{pwr_id}_L2", f"{pwr_id}_L3"] if poles == 3 else [f"{pwr_id}_L", f"{pwr_id}_N"],
                "spare": _is_spare_text(rec.at(7)),
            }
            if not prot_dev or not prot_dev["partNumber"]:
                add_unresolved(
                    rec.sheet, rec.number, pwr_id, "ac_feeder_missing_breaker",
                    f"AC feeder '{pwr_id}' lacks a confirmed breaker device/part in R01."
                )
            ac_feeder_branches_by_cab[target_cab].append({k: v for k, v in branch.items() if v is not None})
        elif is_dc:
            src_dev_id = rec.at(5).split(":")[0].strip()
            src_dev = device_info.get(src_dev_id)
            nom_v = voltage if voltage in ALLOWED_DC_VOLTAGES else (voltage or 24.0)
            if not parent_id or (src_dev and _is_psu_category(src_dev["category"])):
                unit_key = (target_cab, src_dev_id or pwr_id)
                unit = dc_units.setdefault(unit_key, {
                    "location": target_cab,
                    "sourceKey": src_dev_id or pwr_id,
                    "sourceDev": src_dev,
                    "rootRec": rec,
                    "nominalVoltageV": nom_v,
                    "branches": [],
                })
                if parent_id:
                    unit["branches"].append(rec)
            else:
                parent_rec = power_table.get(parent_id)
                parent_src = parent_rec.at(5).split(":")[0].strip() if parent_rec else parent_id
                parent_cab = _clean_ident(parent_rec.at(6)) if parent_rec else target_cab
                parent_cab = parent_cab or target_cab
                unit_key = (parent_cab, parent_src)
                unit = dc_units.setdefault(unit_key, {
                    "location": parent_cab,
                    "sourceKey": parent_src,
                    "sourceDev": device_info.get(parent_src),
                    "rootRec": parent_rec or rec,
                    "nominalVoltageV": spec_compiler.number(parent_rec.at(8)) if parent_rec else nom_v,
                    "branches": [],
                })
                unit["branches"].append(rec)

    dc_power_tree = None
    if dc_units:
        supplies_out = []
        dc_group_by_cab: dict[str, int] = defaultdict(int)
        dc_page_by_cab: dict[str, int] = defaultdict(lambda: 20)
        for (_, _), info in dc_units.items():
            src_key = info["sourceKey"]
            src_dev = info["sourceDev"]
            loc = info["location"]
            root_rec = info["rootRec"]
            nom_v = info.get("nominalVoltageV") or 24.0
            v_str = f"{nom_v:g}"
            dc_group_by_cab[loc] += 1
            grp_idx = dc_group_by_cab[loc]
            page_num = dc_page_by_cab[loc]
            dc_page_by_cab[loc] = page_num + 1

            psu_preset = _extract_psu_pins_from_preset(src_dev.get("preset") if src_dev else None)
            ac_supply_pins = (psu_preset or {}).get("acSupplyPins") or ["L", "N"]
            earth_pin = (psu_preset or {}).get("earthPin") or "PE"
            return_pin = (psu_preset or {}).get("returnPin") or "-V"
            positive_pin = (psu_preset or {}).get("positivePin") or "+V"
            preset_pin_evidence = (psu_preset or {}).get("pinEvidence")

            branches_out = []
            for b_idx, b_rec in enumerate(info["branches"], start=1):
                branches_out.append({
                    "number": b_idx,
                    "returnTerminal": str(b_idx),
                    "positiveTerminal": str(b_idx + max(len(info["branches"]) + 1, 4)),
                    "destination": b_rec.at(7) or b_rec.at(1),
                    "spare": _is_spare_text(b_rec.at(7)),
                })
            if not any(b["spare"] for b in branches_out):
                spare_num = len(branches_out) + 1
                branches_out.append({
                    "number": spare_num,
                    "returnTerminal": str(spare_num),
                    "positiveTerminal": str(spare_num + max(spare_num, 4)),
                    "destination": "备用",
                    "spare": True,
                })
            if (not root_rec.at(16) and not preset_pin_evidence) or not src_dev or not src_dev["partNumber"]:
                add_unresolved(
                    root_rec.sheet, root_rec.number, src_key, "dc_supply_missing_pin_evidence",
                    f"{v_str}V DC supply '{src_key}' requires verified AC/DC breaker tags, terminal numbers, and pinEvidence."
                )
            dc_cable_rec = cables_by_id.get(root_rec.at(14))
            dc_wire_cs = (
                _format_wire_cross_section(dc_cable_rec.at(11) if dc_cable_rec else None)
                or _format_wire_cross_section(root_rec.at(17))
            )
            dc_note_lines = _collect_note_lines(
                root_rec.at(12),
                root_rec.at(13),
                root_rec.at(15),
                root_rec.at(17),
                *(b_rec.at(17) for b_rec in info["branches"]),
            )
            supply_entry = {
                "pageNumber": page_num,
                "location": loc,
                "title": (src_dev["description"] if src_dev else src_key) + " 直流分配",
                "group": grp_idx,
                "nominalVoltageV": int(nom_v) if float(nom_v).is_integer() else nom_v,
                "comb": {
                    "group": grp_idx,
                    "layoutStyle": "R05Industrial",
                    "acBreakerTag": _qualify_tag(chosen_plant, loc, f"{page_num}QF1"),
                    "supplyTag": src_dev["fullTag"] if src_dev else _qualify_tag(chosen_plant, loc, src_key),
                    "supplyPart": src_dev["partNumber"] if src_dev else None,
                    "dcBreakerTag": _qualify_tag(chosen_plant, loc, f"{page_num}QF2"),
                    "stripTag": _qualify_tag(chosen_plant, loc, f"{page_num}XT1"),
                    "acNetworks": ["1L1", "N"],
                    "acSupplyPins": ac_supply_pins,
                    "earthNetwork": "PE",
                    "earthPin": earth_pin,
                    "returnPin": return_pin,
                    "positivePin": positive_pin,
                    "wireCrossSection": dc_wire_cs,
                    "noteLines": dc_note_lines or None,
                    "pinEvidence": root_rec.at(16) or preset_pin_evidence or f"R01:{root_rec.at(1)}",
                    "note": f"左 0 V / 右 +{v_str} V",
                    "branches": branches_out,
                },
            }
            supplies_out.append(supply_entry)
        for sup in supplies_out:
            sup["comb"] = {k: v for k, v in sup["comb"].items() if v is not None}
        dc_power_tree = {
            "plant": chosen_plant,
            "frame": chosen_frame,
            "startPageNumber": 20,
            "supplies": supplies_out,
        }

    # 5. Drives (/50+)
    drive_entries = []
    for axis_id, rec in drives_table.items():
        drv_id = rec.at(2)
        mot_id = rec.at(3)
        drv = device_info.get(drv_id)
        mot = device_info.get(mot_id)
        if not drv or not mot:
            add_unresolved(
                rec.sheet, rec.number, axis_id, "drive_endpoint_missing",
                f"Drive axis '{axis_id}' references unknown drive '{drv_id}' or motor '{mot_id}'."
            )
            continue
        kind = _classify_drive_kind(rec.at(4), drv["category"])
        matched_cables = [
            (cid, crec) for cid, crec in cables_by_id.items()
            if {drv_id, mot_id} == {crec.at(3), crec.at(5)}
        ]
        power_cable = matched_cables[0] if matched_cables else None
        entry: dict = {"kind": kind, "label": drv["description"] or axis_id}
        drive_note_lines = _collect_note_lines(rec.at(15), rec.at(17))
        motor_field_spot = mot["record"].at(5) if mot and mot.get("record") else ""
        if motor_field_spot in intake.NON_REFERENCES:
            motor_field_spot = ""
        if kind == "DirectOnLine":
            drv_preset = drv.get("preset")
            preset_ev = _preset_evidence_text(drv_preset)
            entry["directOnLine"] = {
                "contactorTag": drv["fullTag"],
                "contactorPart": drv["partNumber"],
                "motorTag": mot["fullTag"],
                "motorPart": mot["partNumber"],
                "motorDescription": mot["description"],
                "cableTag": _qualify_tag(chosen_plant, drv["cabinet"], power_cable[0]) if power_cable else None,
                "cableType": power_cable[1].at(9) if power_cable else None,
                "cableLength": (power_cable[1].at(7) or rec.at(14)) if power_cable else (rec.at(14) or None),
                "incoming": ["1L1", "1L2", "1L3", "PE"],
                "fieldLocationCaption": motor_field_spot or None,
                "noteLines": drive_note_lines or None,
                "pinEvidence": rec.at(12) or preset_ev or None,
            }
            entry["directOnLine"] = {k: v for k, v in entry["directOnLine"].items() if v is not None}
            add_unresolved(
                rec.sheet, rec.number, axis_id, "drive_circuit_evidence_needed",
                f"DirectOnLine drive '{axis_id}' needs confirmed breakerTag, stripTag, coilCommand/coilReturn nets, terminals, cores, and pinEvidence."
            )
        elif kind == "Vfd":
            drv_preset = drv.get("preset")
            preset_ev = _preset_evidence_text(drv_preset)
            entry["vfd"] = {
                "driveTag": drv["fullTag"],
                "drivePart": drv["partNumber"],
                "driveDescription": drv["description"],
                "motorTag": mot["fullTag"],
                "motorPart": mot["partNumber"],
                "motorDescription": mot["description"],
                "cableTag": _qualify_tag(chosen_plant, drv["cabinet"], power_cable[0]) if power_cable else None,
                "cableType": power_cable[1].at(9) if power_cable else None,
                "cableLength": (power_cable[1].at(7) or rec.at(14)) if power_cable else (rec.at(14) or None),
                "noteLines": drive_note_lines or None,
                "pinEvidence": rec.at(12) or preset_ev or None,
            }
            entry["vfd"] = {k: v for k, v in entry["vfd"].items() if v is not None}
            add_unresolved(
                rec.sheet, rec.number, axis_id, "vfd_pinout_evidence_needed",
                f"VFD axis '{axis_id}' requires verified powerInputPins, breakerTag, and controlPins from manufacturer manual."
            )
        elif kind == "Servo":
            drv_preset = drv.get("preset")
            preset_ev = _preset_evidence_text(drv_preset)
            kit_parts = _collect_note_lines(rec.at(11), rec.at(12))
            entry["servo"] = {
                "driveTag": drv["fullTag"],
                "drivePart": drv["partNumber"],
                "driveDescription": drv["description"],
                "motorTag": mot["fullTag"],
                "motorPart": mot["partNumber"],
                "motorDescription": mot["description"],
                "powerCableTag": _qualify_tag(chosen_plant, drv["cabinet"], power_cable[0]) if power_cable else None,
                "powerCableType": power_cable[1].at(9) if power_cable else None,
                "powerCableLength": (power_cable[1].at(7) or rec.at(14)) if power_cable else (rec.at(14) or None),
                "kitNote": " / ".join(kit_parts) if kit_parts else None,
                "fieldLocationCaption": motor_field_spot or None,
                "harnessCheckNotes": drive_note_lines or None,
                "pinEvidence": rec.at(12) or preset_ev or None,
            }
            entry["servo"] = {k: v for k, v in entry["servo"].items() if v is not None}
            add_unresolved(
                rec.sheet, rec.number, axis_id, "servo_pinout_and_sto_evidence_needed",
                f"Servo axis '{axis_id}' requires verified powerInputPins, encoder/brake strands, and dual-channel STO pins."
            )
        else:
            entry[kind[0].lower() + kind[1:]] = {
                "motorTag": mot["fullTag"],
                "motorPart": mot["partNumber"],
                "motorDescription": mot["description"],
                "pinEvidence": rec.at(12) or None,
            }
            add_unresolved(
                rec.sheet, rec.number, axis_id, "starter_contactor_evidence_needed",
                f"{kind} axis '{axis_id}' requires verified contactor tags, interlock pins, and pinEvidence."
            )
        drive_entries.append(entry)

    drives_section = None
    if drive_entries:
        drives_section = {
            "plant": chosen_plant,
            "location": primary_location,
            "frame": chosen_frame,
            "startPageCounter": 50,
            "entries": drive_entries,
        }

    # 6. Harnesses (/90+) from 特殊接口
    harness_pages = []
    for h_idx, (cable_id, rows) in enumerate(sorted(interfaces_by_cable.items())):
        cable_rec = cables_by_id.get(cable_id)
        first = rows[0]
        src_dev = device_info.get(first.at(3))
        dst_dev = device_info.get(first.at(6))
        loc = src_dev["cabinet"] if src_dev else primary_location
        strands = []
        for r in rows:
            shield_text = r.at(12)
            core_raw = r.at(10)
            strands.append({
                "sourcePin": r.at(5),
                "targetPin": r.at(8),
                "signalName": r.at(9),
                "coreId": core_raw or r.at(5),
                "isShield": bool(re.search(r"屏蔽|sh\b|shield", shield_text, re.I)),
                "isProtectiveEarth": bool(re.search(r"\bpe\b|接地", shield_text, re.I)),
            })
        harness_item = {
            "pageNumber": 90 + h_idx,
            "location": loc,
            "title": (cable_rec.at(2) if cable_rec else cable_id) + " 多芯线束",
            "sourceDeviceTag": src_dev["fullTag"] if src_dev else _qualify_tag(chosen_plant, loc, first.at(3)),
            "sourceDevicePart": src_dev["partNumber"] if src_dev else None,
            "sourceConnectorTag": _qualify_tag(chosen_plant, loc, first.at(4)),
            "targetDeviceTag": dst_dev["fullTag"] if dst_dev else _qualify_tag(chosen_plant, field_location, first.at(6)),
            "targetDevicePart": dst_dev["partNumber"] if dst_dev else None,
            "targetConnectorTag": _qualify_tag(chosen_plant, field_location, first.at(7)),
            "cableTag": _qualify_tag(chosen_plant, loc, cable_id),
            "cableType": cable_rec.at(9) if cable_rec else None,
            "cableLength": cable_rec.at(7) if cable_rec else None,
            "wireCount": max(len(strands), int(spec_compiler.number(cable_rec.at(10)) or len(strands)) if cable_rec else len(strands)),
            "pinEvidence": first.at(13) or None,
            "strands": strands,
        }
        harness_pages.append({k: v for k, v in harness_item.items() if v is not None})

    harnesses_section = None
    if harness_pages:
        harnesses_section = {
            "plant": chosen_plant,
            "frame": chosen_frame,
            "startPageNumber": 90,
            "pages": harness_pages,
        }

    # 7. PLC Racks (/100+) from PLC与模块
    rack_groups: dict[str, list[spec_compiler.Record]] = defaultdict(list)
    for mod_id, rec in plc_modules.items():
        owner = rec.at(3) or mod_id
        rack_groups[owner].append(rec)

    plc_racks_section = None
    if rack_groups:
        rack_stations = []
        for owner_id, mod_rows in sorted(rack_groups.items()):
            owner_dev = device_info.get(owner_id)
            loc = owner_dev["cabinet"] if owner_dev else primary_location
            slots = []
            ordered = sorted(mod_rows, key=lambda r: _parse_slot_number(r.at(4), 999))
            for idx, r in enumerate(ordered, start=1):
                m_dev = device_info.get(r.at(1))
                bu_text = r.at(8)
                bu_kind = "None"
                if re.search(r"浅|light|新电位", bu_text, re.I):
                    bu_kind = "LightNewPotentialGroup"
                elif re.search(r"深|dark|桥接", bu_text, re.I):
                    bu_kind = "DarkBridgedPotential"
                slot_obj = {
                    "slotNumber": _parse_slot_number(r.at(4), idx),
                    "moduleTag": m_dev["fullTag"] if m_dev else _qualify_tag(chosen_plant, loc, r.at(1)),
                    "moduleType": r.at(5) or r.at(2),
                    "partNumber": m_dev["partNumber"] if m_dev else None,
                    "description": m_dev["description"] if m_dev else r.at(2),
                    "addressRange": r.at(10) or None,
                    "baseUnitKind": bu_kind,
                    "supplyNet": r.at(7) or None,
                    "isSpare": _is_spare_text(r.at(2) + " " + r.at(5)),
                }
                slots.append({k: v for k, v in slot_obj.items() if v is not None})
            st_obj = {
                "stationName": owner_id,
                "location": loc,
                "ipAddress": owner_dev["ipAddress"] if owner_dev else None,
                "rackTitle": (owner_dev["description"] if owner_dev else owner_id) + " 机架硬件总览",
                "slots": slots,
                "includeExpansionReserveSlot": True,
            }
            rack_stations.append({k: v for k, v in st_obj.items() if v is not None})
        plc_racks_section = {
            "plant": chosen_plant,
            "frame": chosen_frame,
            "startPageNumber": 100,
            "stations": rack_stations,
        }

    # 8. Network (/105+) from 电缆网络 (switch topologies + cross-cabinet trunks + switchless peer links)
    network_links_by_switch: dict[str, list[dict]] = defaultdict(list)
    direct_peer_links_by_cab: dict[str, list[dict]] = defaultdict(list)
    trunks: list[dict] = []
    switch_ids = {
        did for did, d in device_info.items()
        if _is_switch_category(d["category"] + " " + d["description"])
    }
    for cable_id, rec in cables_by_id.items():
        if rec.at(2).upper() not in spec_compiler.NETWORK_PURPOSES and not re.search(r"profinet|ethernet|ethercat|modbus|以太网|网络|光纤", rec.at(2), re.I):
            continue
        src_id, src_port = rec.at(3), rec.at(4)
        dst_id, dst_port = rec.at(5), rec.at(6)
        src_dev = device_info.get(src_id)
        dst_dev = device_info.get(dst_id)
        raw_cable_type = rec.at(9)
        raw_cable_len = rec.at(7)
        if not raw_cable_type:
            add_unresolved(
                rec.sheet, rec.number, cable_id, "network_cable_type_missing",
                f"Network cable '{cable_id}' has no cableType in R01; confirm actual Ethernet/fiber cable specification before generation."
            )
        if not raw_cable_len:
            add_unresolved(
                rec.sheet, rec.number, cable_id, "network_cable_length_missing",
                f"Network cable '{cable_id}' has no length in R01; measure or confirm actual cable length before generation."
            )
        if src_id in switch_ids and dst_id in switch_ids and src_dev and dst_dev and src_dev["cabinet"] != dst_dev["cabinet"]:
            if not src_port or not dst_port:
                add_unresolved(
                    rec.sheet, rec.number, cable_id, "network_trunk_port_missing",
                    f"Cross-cabinet trunk '{cable_id}' is missing sourcePort ('{src_port or 'blank'}') or targetPort ('{dst_port or 'blank'}') in R01."
                )
            medium = "SingleModeWdmFiber" if re.search(r"单模|wdm|光纤|fiber", raw_cable_type + " " + rec.at(2), re.I) else "CopperEthernet"
            trunk_item = {
                "trunkNetName": f"NET_{src_dev['cabinet'].upper()}_{dst_dev['cabinet'].upper()}",
                "sourceCabinet": src_dev["cabinet"],
                "sourceSwitchTag": src_dev["fullTag"],
                "sourcePort": src_port or None,
                "targetCabinet": dst_dev["cabinet"],
                "targetSwitchTag": dst_dev["fullTag"],
                "targetPort": dst_port or None,
                "medium": medium,
                "cableTag": _qualify_tag(chosen_plant, src_dev["cabinet"], cable_id),
                "cableType": raw_cable_type or None,
                "cableLength": raw_cable_len or None,
            }
            trunks.append({k: v for k, v in trunk_item.items() if v is not None})
        elif src_id in switch_ids or dst_id in switch_ids:
            sw_id, sw_port, peer_id, peer_port = (
                (src_id, src_port, dst_id, dst_port) if src_id in switch_ids else (dst_id, dst_port, src_id, src_port)
            )
            if not sw_port or not peer_port:
                add_unresolved(
                    rec.sheet, rec.number, cable_id, "network_link_port_missing",
                    f"Network link '{cable_id}' is missing switchPort ('{sw_port or 'blank'}') or peerPort ('{peer_port or 'blank'}') in R01."
                )
            sw_dev = device_info[sw_id]
            peer_dev = device_info.get(peer_id)
            link = {
                "switchPort": sw_port or None,
                "peerTag": peer_dev["fullTag"] if peer_dev else _qualify_tag(chosen_plant, primary_location, peer_id),
                "peerDescription": peer_dev["description"] if peer_dev else peer_id,
                "peerPartNumber": peer_dev["partNumber"] if peer_dev else None,
                "peerPort": peer_port or None,
                "ipAddress": peer_dev["ipAddress"] if peer_dev else None,
                "cableTag": _qualify_tag(chosen_plant, sw_dev["cabinet"], cable_id),
                "cableType": raw_cable_type or None,
                "cableLength": raw_cable_len or None,
            }
            network_links_by_switch[sw_id].append({k: v for k, v in link.items() if v is not None})
        else:
            if not src_port or not dst_port:
                add_unresolved(
                    rec.sheet, rec.number, cable_id, "network_link_port_missing",
                    f"Direct peer link '{cable_id}' is missing sourcePort ('{src_port or 'blank'}') or targetPort ('{dst_port or 'blank'}') in R01."
                )
            link_cab = (src_dev["cabinet"] if src_dev else (dst_dev["cabinet"] if dst_dev else primary_location)) or primary_location
            peer_link = {
                "sourceTag": src_dev["fullTag"] if src_dev else _qualify_tag(chosen_plant, link_cab, src_id),
                "sourceDescription": src_dev["description"] if src_dev else src_id,
                "sourcePartNumber": src_dev["partNumber"] if src_dev else None,
                "sourcePort": src_port or None,
                "sourceIpAddress": src_dev["ipAddress"] if src_dev else None,
                "peerTag": dst_dev["fullTag"] if dst_dev else _qualify_tag(chosen_plant, link_cab, dst_id),
                "peerDescription": dst_dev["description"] if dst_dev else dst_id,
                "peerPartNumber": dst_dev["partNumber"] if dst_dev else None,
                "peerPort": dst_port or None,
                "ipAddress": dst_dev["ipAddress"] if dst_dev else None,
                "cableTag": _qualify_tag(chosen_plant, link_cab, cable_id),
                "cableType": raw_cable_type or None,
                "cableLength": raw_cable_len or None,
                "directPeer": True,
            }
            direct_peer_links_by_cab[link_cab].append({k: v for k, v in peer_link.items() if v is not None})

    network_section = None
    if trunks or len(network_links_by_switch) > 1:
        cab_specs = []
        net_page_by_cab: dict[str, int] = defaultdict(lambda: 105)
        for sw_id in sorted(switch_ids):
            sw_dev = device_info[sw_id]
            sw_cab = sw_dev["cabinet"]
            pnum = net_page_by_cab[sw_cab]
            net_page_by_cab[sw_cab] = pnum + 1
            cab_spec: dict = {
                "location": sw_cab,
                "pageNumber": pnum,
                "title": f"{sw_dev['description']} 网络拓扑",
                "switchConfig": {
                    "switchTag": sw_dev["fullTag"],
                    "switchDescription": sw_dev["description"],
                    "switchPartNumber": sw_dev["partNumber"],
                    "links": network_links_by_switch.get(sw_id, []),
                    "powerFeeds": [],
                },
            }
            if direct_peer_links_by_cab.get(sw_cab):
                cab_spec["directLinks"] = direct_peer_links_by_cab.pop(sw_cab)
            cab_specs.append(cab_spec)
            add_unresolved(
                sw_dev["record"].sheet, sw_dev["record"].number, sw_id, "switch_power_feeds_needed",
                f"Ethernet switch '{sw_id}' requires verified powerFeeds (L+/M/PE pin names and nets)."
            )
        network_section = {
            "plant": chosen_plant,
            "frame": chosen_frame,
            "startPageNumber": 105,
            "cabinets": cab_specs,
            "trunks": trunks,
        }
        remaining_direct = [lk for links in direct_peer_links_by_cab.values() for lk in links]
        if remaining_direct:
            network_section["directLinks"] = remaining_direct
    elif len(network_links_by_switch) == 1:
        sw_id, links = next(iter(network_links_by_switch.items()))
        sw_dev = device_info[sw_id]
        network_section = {
            "pageNumber": 105,
            "location": sw_dev["cabinet"],
            "title": "控制网络与现场站接口",
            "switchTag": sw_dev["fullTag"],
            "switchDescription": sw_dev["description"],
            "switchPartNumber": sw_dev["partNumber"],
            "powerFeeds": [],
            "links": links,
        }
        remaining_direct = [lk for direct_list in direct_peer_links_by_cab.values() for lk in direct_list]
        if remaining_direct:
            network_section["directLinks"] = remaining_direct
        add_unresolved(
            sw_dev["record"].sheet, sw_dev["record"].number, sw_id, "switch_power_feeds_needed",
            f"Ethernet switch '{sw_id}' requires verified powerFeeds (L+/M/PE pin names and nets)."
        )
    elif direct_peer_links_by_cab:
        direct_pages = []
        for cab_id, peer_links in sorted(direct_peer_links_by_cab.items()):
            direct_pages.append({
                "pageNumber": 105,
                "location": cab_id,
                "title": "控制网络直连拓扑",
                "topologyMode": "DirectPeerToPeer",
                "peerLinks": peer_links,
                "links": peer_links,
            })
        network_section = direct_pages[0] if len(direct_pages) == 1 else direct_pages

    # 9. PLC Stations (/150+) from 信号点位 + PLC与模块
    signals_by_station: dict[str, list[spec_compiler.Record]] = defaultdict(list)
    for sig_id, rec in signals_table.items():
        station_key = rec.at(7) or rec.at(8) or "PLC1"
        signals_by_station[station_key].append(rec)

    plc_stations = []
    plc_page_by_cab: dict[str, int] = defaultdict(lambda: 150)
    for st_key, sig_rows in sorted(signals_by_station.items()):
        st_dev = device_info.get(st_key)
        loc = st_dev["cabinet"] if st_dev else primary_location
        channels = []
        for s_idx, r in enumerate(sig_rows, start=1):
            raw_ptype = r.at(4).strip().upper()
            ptype = EXTENDED_POINT_TYPES.get(raw_ptype)
            if not ptype:
                continue
            role = {
                "DI": "DigitalInput",
                "DO": "DigitalOutput",
                "AI": "AnalogInput",
                "AO": "AnalogOutput",
            }[ptype]
            fdev = device_info.get(r.at(2))
            fkind = _classify_plc_field_kind(role, fdev["category"] if fdev else "", r.at(3), r.at(6))
            plug = r.at(8)
            pin = r.at(9)
            addr = r.at(10)
            if not plug:
                add_unresolved(
                    r.sheet, r.number, r.at(1), "plc_channel_plug_missing",
                    f"Signal '{r.at(1)}' has no target module/plug in R01; confirm actual PLC connector plug before generation."
                )
            if not pin or (not addr and not _is_spare_text(r.at(11))):
                add_unresolved(
                    r.sheet, r.number, r.at(1), "plc_channel_pin_or_address_missing",
                    f"Signal '{r.at(1)}' requires verified PLC pin ('{pin or 'missing'}') and address ('{addr or 'missing'}')."
                )
            ch = {
                "role": role,
                "pointType": raw_ptype,
                "plug": plug or None,
                "pin": pin or None,
                "address": addr or None,
                "description": r.at(3),
                "fieldKind": fkind,
                "fieldDeviceTag": fdev["fullTag"] if fdev else None,
                "fieldPartNumber": fdev["partNumber"] if fdev else None,
                "commonNet": r.at(12) or None,
                "terminalNumber": str(s_idx),
            }
            if raw_ptype == "RTD":
                ch["analogKind"] = "RtdPt100ThreeWire"
            channels.append({k: v for k, v in ch.items() if v is not None})

        if channels:
            st_start_page = plc_page_by_cab[loc]
            plc_page_by_cab[loc] = st_start_page + 10
            add_unresolved(
                st_dev["record"].sheet if st_dev else "PLC与模块",
                st_dev["record"].number if st_dev else None,
                st_key, "plc_station_power_pins_needed",
                f"PLC station '{st_key}' requires verified PowerPins (L+/M/FE plug+pin+net) from manufacturer wiring manual."
            )
            station_obj = {
                "plant": chosen_plant,
                "location": loc,
                "fieldLocation": field_location,
                "frame": chosen_frame,
                "startPageNumber": st_start_page,
                "pageTitlePrefix": (st_dev["description"] if st_dev else st_key) + " I/O",
                "plcTag": st_dev["fullTag"] if st_dev else _qualify_tag(chosen_plant, loc, st_key),
                "plcDescription": st_dev["description"] if st_dev else st_key,
                "plcPartNumber": st_dev["partNumber"] if st_dev else None,
                "stripTag": _qualify_tag(chosen_plant, loc, f"{st_start_page}XT1"),
                "powerPins": [],
                "channels": channels,
            }
            plc_stations.append({k: v for k, v in station_obj.items() if v is not None})

    # 10. Field Mechanisms (/200+) from 气缸阀组
    mech_entries = []
    for mech_id, rec in cylinders_table.items():
        valve_dev = device_info.get(rec.at(4))
        coil_scheme = rec.at(5)
        is_double = bool(re.search(r"双|double|5/3|5/2双", coil_scheme, re.I))
        ext_sig = signals_table.get(rec.at(7))
        ret_sig = signals_table.get(rec.at(8))
        ext_fb = signals_table.get(rec.at(10))
        ret_fb = signals_table.get(rec.at(11))
        if is_double:
            ext_sen = device_info.get(ext_fb.at(2)) if ext_fb else None
            ret_sen = device_info.get(ret_fb.at(2)) if ret_fb else None
            cyl = {
                "stationName": rec.at(3) or mech_id,
                "valveTag": valve_dev["fullTag"] if valve_dev else _qualify_tag(chosen_plant, field_location, rec.at(4)),
                "valvePartNumber": valve_dev["partNumber"] if valve_dev else None,
                "valveDescription": rec.at(3),
                "extendDoNet": ext_sig.at(10) or rec.at(7) if ext_sig else (rec.at(7) or None),
                "retractDoNet": ret_sig.at(10) or rec.at(8) if ret_sig else (rec.at(8) or None),
                "extendSensorTag": ext_sen["fullTag"] if ext_sen else None,
                "extendSensorPart": ext_sen["partNumber"] if ext_sen else None,
                "extendSensorDiNet": ext_fb.at(10) or rec.at(10) if ext_fb else None,
                "retractSensorTag": ret_sen["fullTag"] if ret_sen else None,
                "retractSensorPart": ret_sen["partNumber"] if ret_sen else None,
                "retractSensorDiNet": ret_fb.at(10) or rec.at(11) if ret_fb else None,
            }
            mech_entries.append({
                "kind": "DoubleCoilCylinder",
                "label": rec.at(3) or mech_id,
                "doubleCoilCylinder": {k: v for k, v in cyl.items() if v is not None},
            })
        else:
            valve_cfg = {
                "deviceTag": valve_dev["fullTag"] if valve_dev else _qualify_tag(chosen_plant, field_location, rec.at(4)),
                "description": rec.at(3) or mech_id,
                "partNumber": valve_dev["partNumber"] if valve_dev else None,
                "doNet": ext_sig.at(10) or rec.at(7) if ext_sig else (rec.at(7) or None),
            }
            mech_entries.append({
                "kind": "SingleCoilValve",
                "label": rec.at(3) or mech_id,
                "singleCoilValve": {
                    "stationName": rec.at(3) or mech_id,
                    "valve": {k: v for k, v in valve_cfg.items() if v is not None},
                },
            })
        add_unresolved(
            rec.sheet, rec.number, mech_id, "field_mechanism_wiring_evidence_needed",
            f"Mechanism '{mech_id}' needs confirmed commonNet, terminal numbers, cable cores, and pinEvidence."
        )

    field_mechanisms_section = None
    if mech_entries:
        mech_note_lines = _collect_note_lines(
            *(rec.at(14) for rec in cylinders_table.values()),
            *(rec.at(15) for rec in cylinders_table.values()),
        )
        field_mechanisms_section = {
            "plant": chosen_plant,
            "location": primary_location,
            "fieldLocation": field_location,
            "frame": chosen_frame,
            "startPageNumber": 200,
            "entries": mech_entries,
        }
        if mech_note_lines:
            field_mechanisms_section["noteLines"] = mech_note_lines

    # 11. Safety (/600+) from 安全功能
    safety_sections = []
    for sf_idx, (sf_id, rec) in enumerate(sorted(safety_table.items())):
        ctrl = device_info.get(rec.at(7))
        if not ctrl:
            add_unresolved(
                rec.sheet, rec.number, sf_id, "safety_controller_missing",
                f"Safety function '{sf_id}' references unknown controller '{rec.at(7)}'."
            )
            continue
        is_fplc = bool(re.search(r"plc|f[\-]?cpu|f[\-]?di|安全plc", ctrl["category"] + " " + ctrl["description"], re.I))
        estops = []
        doors = []
        curtains = []
        for trig_id in spec_compiler.split_ids(rec.at(3)):
            tdev = device_info.get(trig_id)
            tcat = (tdev["category"] + " " + tdev["description"]) if tdev else trig_id
            if re.search(r"光栅|光幕|curtain|ossd", tcat, re.I):
                curtains.append({
                    "emitterTag": _qualify_tag(chosen_plant, field_location, trig_id + "_TX"),
                    "receiverTag": tdev["fullTag"] if tdev else _qualify_tag(chosen_plant, field_location, trig_id),
                    "description": tdev["description"] if tdev else trig_id,
                    "receiverPartNumber": tdev["partNumber"] if tdev else None,
                    "pinEvidence": rec.at(15) or None,
                })
            elif re.search(r"安全门|门锁|门开关|door", tcat, re.I):
                doors.append({
                    "deviceTag": tdev["fullTag"] if tdev else _qualify_tag(chosen_plant, field_location, trig_id),
                    "description": tdev["description"] if tdev else trig_id,
                    "partNumber": tdev["partNumber"] if tdev else None,
                    "hasGuardLock": bool(rec.at(12) and rec.at(12) not in intake.NON_REFERENCES),
                })
            else:
                estops.append({
                    "deviceTag": tdev["fullTag"] if tdev else _qualify_tag(chosen_plant, field_location, trig_id),
                    "description": tdev["description"] if tdev else trig_id,
                    "partNumber": tdev["partNumber"] if tdev else None,
                })

        controlled = spec_compiler.split_ids(rec.at(8))
        safety_note_lines = _collect_note_lines(rec.at(10), rec.at(14), rec.at(16))
        safety_cat_note = rec.at(13) or None
        if not safety_cat_note:
            add_unresolved(
                rec.sheet, rec.number, sf_id, "safety_category_missing",
                f"Safety function '{sf_id}' has no target PLr/SIL/category in R01; confirm risk-assessment rating instead of defaulting."
            )
        ctrl_preset_ev = _preset_evidence_text(ctrl.get("preset"))
        sf_obj = {
            "plant": chosen_plant,
            "location": ctrl["cabinet"],
            "fieldLocation": field_location,
            "frame": chosen_frame,
            "startPageNumber": 600 + sf_idx * 10,
            "pageTitlePrefix": rec.at(2) or "安全回路与安全矩阵",
            "controllerKind": "SafetyPlcModule" if is_fplc else "SafetyRelay",
            "controllerTag": ctrl["fullTag"],
            "controllerPartNumber": ctrl["partNumber"],
            "controllerDescription": ctrl["description"],
            "safetyCategoryNote": safety_cat_note,
            "useR05CompactLayout": True,
            "noteLines": safety_note_lines or None,
            "pinEvidence": rec.at(15) or ctrl_preset_ev or None,
            "emergencyStops": [{k: v for k, v in item.items() if v is not None} for item in estops] or None,
            "safetyDoors": [{k: v for k, v in item.items() if v is not None} for item in doors] or None,
            "lightCurtains": [{k: v for k, v in item.items() if v is not None} for item in curtains] or None,
            "outputZones": [{
                "zoneName": rec.at(2) or sf_id,
                "sto1Net": f"{sf_id}_STO1",
                "sto2Net": f"{sf_id}_STO2",
                "targetCount": max(1, len(controlled)),
                "targetDescriptions": controlled,
            }],
        }
        add_unresolved(
            rec.sheet, rec.number, sf_id, "safety_supply_and_output_nets_needed",
            f"Safety function '{sf_id}' requires verified supplyNet/zeroNet, outputFeed nets, reset button tag, and pin evidence."
        )
        safety_sections.append({k: v for k, v in sf_obj.items() if v is not None})

    # 12. Operator & Door (/700+ and /805) from 器件 where 实际安装面* is door (柜门 / door)
    door_devices_by_cab: dict[str, list[dict]] = defaultdict(list)
    for dev_id, d in device_info.items():
        if not _is_door_face(d["face"]):
            continue
        op_kind = _classify_operator_kind(d["category"], d["description"])
        op_spec = {
            "deviceTag": d["fullTag"],
            "kind": op_kind,
            "description": d["description"],
            "partNumber": d["partNumber"],
            "ipAddress": d["ipAddress"],
        }
        door_devices_by_cab[d["cabinet"]].append({k: v for k, v in op_spec.items() if v is not None})
        add_unresolved(
            d["record"].sheet, d["record"].number, dev_id, "door_device_wiring_and_cutout_needed",
            f"Door device '{dev_id}' requires verified electrical nets (positiveNet/diNet/lampDoNet) and cutout dimensions."
        )

    operator_doors = []
    for cab_id, dev_list in sorted(door_devices_by_cab.items()):
        cab_rec = cabinets.get(cab_id)
        door_w = spec_compiler.number(cab_rec.at(9)) if cab_rec else None
        door_h = spec_compiler.number(cab_rec.at(10)) if cab_rec else None
        cab_door_devs = [d for d in device_info.values() if _is_door_face(d["face"]) and d["cabinet"] == cab_id]
        hmi_notes = _collect_note_lines(
            *(d["record"].at(12) for d in cab_door_devs if _classify_operator_kind(d["category"], d["description"]) == "HmiPanel"),
            *(d["record"].at(15) for d in cab_door_devs if _classify_operator_kind(d["category"], d["description"]) == "HmiPanel"),
        )
        door_notes = _collect_note_lines(*(d["record"].at(15) for d in cab_door_devs))
        op_cfg = {
            "plant": chosen_plant,
            "cabinetLocation": cab_id,
            "doorLocation": cab_id,
            "frame": chosen_frame,
            "schematicStartPage": 700,
            "doorLayoutPage": 805,
            "stripTag": _qualify_tag(chosen_plant, cab_id, "700XT1"),
            "devices": dev_list,
        }
        if hmi_notes:
            op_cfg["hmiNoteLines"] = hmi_notes
        if door_notes:
            op_cfg["doorNoteLines"] = door_notes
        if door_w:
            op_cfg["doorWidthMm"] = door_w
        if door_h:
            op_cfg["doorHeightMm"] = door_h
        operator_doors.append(op_cfg)

    # 13. Panels (/800+) from 箱柜 + in-cabinet 器件 — per-cabinet entries preserving dimensions & tags without collision
    ordered_panel_cabs: list[str] = []
    seen_panel_cabs: set[str] = set()
    for cid, _ in cabinet_list:
        clean_cid = _clean_ident(cid)
        if clean_cid and clean_cid not in seen_panel_cabs:
            seen_panel_cabs.add(clean_cid)
            ordered_panel_cabs.append(clean_cid)
    for d in device_info.values():
        if _is_cabinet_face(d["face"]) and d["cabinet"] and d["cabinet"] not in seen_panel_cabs:
            seen_panel_cabs.add(d["cabinet"])
            ordered_panel_cabs.append(d["cabinet"])

    panel_entries = []
    for cid in ordered_panel_cabs:
        cab_descs = {
            d["shortTag"]: d["description"]
            for d in device_info.values()
            if _is_cabinet_face(d["face"]) and d["cabinet"] == cid and d["shortTag"] and d["description"]
        }
        cab_rec = cabinets.get(cid)
        panel_entry: dict = {
            "cabinetPrefix": f"={chosen_plant}+{cid}",
            "location": cid,
            "frame": chosen_frame,
            "startPageNumber": 800,
            "descriptions": cab_descs,
        }
        if cab_rec is not None:
            shell_w = spec_compiler.number(cab_rec.at(9))
            shell_h = spec_compiler.number(cab_rec.at(10))
            if shell_w:
                panel_entry["shellWidthMm"] = shell_w
            if shell_h:
                panel_entry["shellHeightMm"] = shell_h
        panel_entries.append(panel_entry)
    panels_section = None
    if panel_entries:
        panels_section = panel_entries[0] if len(panel_entries) == 1 else panel_entries

    # Assemble clean schemaVersion=1 blueprint
    output_dir = output_path.parent if output_path else None
    project_block: dict = {
        "plant": chosen_plant,
        "location": primary_location,
        "fieldLocation": field_location,
        "frame": chosen_frame,
        "bottomLeft": DEFAULT_BOTTOM_LEFT,
        "topRight": DEFAULT_TOP_RIGHT,
        "gridMm": DEFAULT_GRID_MM,
        "allowProceduralFallback": False,
    }
    if resolved_parts_path is not None:
        project_block["resolvedPartsPath"] = _relative_ref(resolved_parts_path, output_dir)
    if articles_by_key:
        project_block["articles"] = list(articles_by_key.values())

    blueprint: dict = {
        "schemaVersion": 1,
        "project": project_block,
        "metadata": {
            "sourceWorkbook": workbook_path.name,
            "intakeSha256": checked["workbookSha256"],
        },
    }

    if overview_section:
        blueprint["overview"] = overview_section
    if ac_inlets:
        blueprint["acInlets"] = ac_inlets
    if ac_feeder_branches_by_cab:
        ac_feeder_entries = []
        for cab_id, branches in ac_feeder_branches_by_cab.items():
            max_inlet_page = ac_inlet_max_page_by_cab.get(cab_id, 10)
            feeder_start = max(11, max_inlet_page + 1)
            ac_feeder_entries.append({
                "plant": chosen_plant,
                "location": cab_id,
                "frame": chosen_frame,
                "startPageCounter": feeder_start,
                "busNets": ["1L1", "1L2", "1L3", "N", "PE"],
                "branches": branches,
            })
        blueprint["acFeeders"] = ac_feeder_entries[0] if len(ac_feeder_entries) == 1 else ac_feeder_entries
    if dc_power_tree:
        blueprint["dcPowerTree"] = dc_power_tree
    if drives_section:
        blueprint["drives"] = drives_section
    if harnesses_section:
        blueprint["harnesses"] = harnesses_section
    if plc_racks_section:
        blueprint["plcRacks"] = plc_racks_section
    if network_section:
        blueprint["network"] = network_section
    if plc_stations:
        blueprint["plcStations"] = plc_stations
    if field_mechanisms_section:
        blueprint["fieldMechanisms"] = field_mechanisms_section
    if safety_sections:
        blueprint["safety"] = safety_sections[0] if len(safety_sections) == 1 else safety_sections
    if operator_doors:
        blueprint["operatorDoors"] = operator_doors
    if panels_section:
        blueprint["panels"] = panels_section

    blueprint["finish"] = {
        "autoBalanceInterruptions": True,
        "throwOnUnpairedInterruptions": False,
    }
    blueprint["unresolvedItems"] = unresolved

    # Apply optional user-approved blueprint overrides cleanly
    blueprint_overrides = overrides.get("blueprint") if isinstance(overrides.get("blueprint"), dict) else None
    if blueprint_overrides:
        blueprint = _deep_merge(blueprint, blueprint_overrides)

    return blueprint


def main(argv=None) -> int:
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workbook", type=Path, required=True, help="Formal R01 intake workbook (.xlsx).")
    parser.add_argument("--output", type=Path, required=True, help="Destination project-blueprint.json path.")
    parser.add_argument("--resolved-parts", type=Path, help="Optional resolved-parts.json from resolve_parts.py.")
    parser.add_argument("--plant", help="Explicit high-level plant designation (e.g. LINE01).")
    parser.add_argument("--frame", default=DEFAULT_FRAME, help="Plot frame name (default: STANDARD_IEC_A4_LANDSCAPE).")
    parser.add_argument("--overrides", type=Path, help="Optional project-standard-overrides.json.")
    args = parser.parse_args(argv)

    try:
        overrides_path = args.overrides or (
            Path(spec_compiler.STANDARD_OVERRIDES) if Path(spec_compiler.STANDARD_OVERRIDES).is_file() else None
        )
        inputs = [p for p in (args.workbook, args.resolved_parts, overrides_path) if p is not None]
        if any(args.output.resolve() == inp.resolve() for inp in inputs):
            raise ValueError("Output path must be distinct from all input files.")
        overrides = spec_compiler.read_object(overrides_path) if overrides_path else {}
        blueprint = compile_blueprint(
            args.workbook,
            resolved_parts_path=args.resolved_parts,
            plant=args.plant,
            frame=args.frame,
            overrides=overrides,
            output_path=args.output,
        )
        write_report(args.output, json.dumps(blueprint, ensure_ascii=False, indent=2) + "\n")
        sections = [
            key for key in (
                "overview", "acInlets", "acFeeders", "dcPowerTree", "cabinetUtilities",
                "drives", "harnesses", "plcRacks", "network", "plcStations",
                "fieldMechanisms", "safety", "operatorDoors", "panels", "finish", "reports"
            ) if key in blueprint
        ]
        print(json.dumps({
            "output": str(args.output),
            "plant": blueprint["project"]["plant"],
            "sections": sections,
            "articles": len(blueprint["project"].get("articles", [])),
            "unresolved": len(blueprint.get("unresolvedItems", [])),
        }, ensure_ascii=False))
        return 0
    except (BadZipFile, OSError, ValueError, TypeError, KeyError, RuntimeError) as exc:
        print(f"ERROR: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
