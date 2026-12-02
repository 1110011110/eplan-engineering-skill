"""Validate an EPLAN R01 intake workbook locally without modifying it."""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
from collections import Counter
from pathlib import Path
from xml.etree.ElementTree import ParseError
from zipfile import BadZipFile

if __package__:
    from ._common import configure_stdio
else:
    from _common import configure_stdio


HEADER_ROW = 6
FIRST_ROW = HEADER_ROW + 1
STATUS_HEADER = "记录状态*"
STATUSES = ("正式", "示例", "停用")
MODEL_STATUSES = ("已确定", "引用母版", "待选型")
REFERENCE_KEY = re.compile(r"[A-Z][A-Z0-9_]*_REF")
ACCESSORY_HEADER = "配套附件型号/附件ID"
REFERENCE_SEPARATOR = re.compile(r"[,，;；、\r\n]+")
PLC_ADDRESS = re.compile(r"([IEQAM][BDW]?)(\d+)(?:\.(\d+))?")

BUSINESS_HEADERS = {
    "设备工位": (
        "记录状态*", "设备ID*", "产线ID*",
        "设备或工位名称*", "主要功能*", "指定高层代号",
        "机械安装区域*", "机械总图附件ID", "既有编号限制",
        "补充说明", "基础检查（自动）",
    ),
    "箱柜": (
        "记录状态*", "箱号/位置号*", "箱柜名称*",
        "箱柜类别*", "主归属设备ID*", "其他服务设备ID",
        "实际安装地点*", "是否有远程IO站*", "柜体型号",
        "外形宽 mm", "外形高 mm", "外形深 mm",
        "安装板净空间/附件", "进出线方向", "防护与环境",
        "散热/电磁分区限制", "补充说明", "基础检查（自动）",
    ),
    "器件": (
        "记录状态*", "器件ID*", "功能归属设备ID*",
        "安装箱/接线服务箱*", "实际安装面*", "现场安装点",
        "器件类别*", "功能文字*", "型号状态*",
        "型号/母版部件键", "品牌", "指定PN名/IP/子网",
        "额定参数/手册附件", "指定保留器件号", "配套附件型号/附件ID",
        "补充说明", "基础检查（自动）",
    ),
    "电源分支": (
        "记录状态*", "回路ID*", "回路性质*",
        "父回路ID", "源箱号", "源器件及端口*",
        "目标箱号*", "负载器件ID/用途*", "额定电压 V*",
        "相制/导体配置*", "计算负载电流 A", "保护器件ID/规格",
        "0V真实共接/隔离关系", "PE/N/0V连接方案", "供电电缆ID",
        "分配实现方式", "保留编号/方案附件", "补充说明",
        "基础检查（自动）",
    ),
    "PLC与模块": (
        "记录状态*", "器件ID*", "硬件角色*",
        "所属站/控制器ID", "槽位/顺序", "模块点类型",
        "真实通道数", "电源回路ID", "基座/电位组/配套端子",
        "地址分配方式", "指定起始地址", "输入输出/公共端兼容性",
        "厂家接线手册附件ID", "实际所在箱（自动）", "补充说明",
        "基础检查（自动）",
    ),
    "信号点位": (
        "记录状态*", "信号ID*", "现场器件ID",
        "功能文字*", "点类型*", "电气信号形式",
        "正常状态/触点形式", "接入站/CPU ID", "指定模块ID",
        "指定通道", "指定PLC地址", "使用情况*",
        "供电/公共端回路ID", "安全测试端/配对信号ID", "模拟量范围/线制/单位",
        "负载电流 A", "现场端子/插头针脚", "柜外电缆/线束ID",
        "硬接线安全器件ID", "硬接线安全目标端口", "信号转换/隔离器ID",
        "补充说明", "基础检查（自动）",
    ),
    "驱动电机": (
        "记录状态*", "轴/电机组ID*", "驱动/接触器ID*",
        "电机ID*", "驱动方案*", "控制方式*",
        "电机额定功率 kW", "电机额定电压 V", "电机额定电流 A",
        "供电回路ID*", "抱闸配置*", "编码器/反馈配置",
        "驱动配套清单附件ID", "安全功能ID/停机关系", "驱动至电机长度 m",
        "运行与敷设工况", "限位/原点信号ID", "补充说明",
        "基础检查（自动）",
    ),
    "气缸阀组": (
        "记录状态*", "机构ID*", "设备ID*",
        "机构名称*", "阀/阀岛器件ID*", "线圈方案*",
        "阀岛站位/阀片号", "动点电磁阀信号ID", "原点电磁阀信号ID",
        "到位开关配置*", "动点到位信号ID", "原点到位信号ID",
        "线圈电压 V", "每线圈功率 W", "失电/失气状态要求",
        "补充说明", "基础检查（自动）",
    ),
    "安全功能": (
        "记录状态*", "安全功能ID*", "安全功能说明*",
        "触发器件ID*", "功能类别*", "CH1信号ID*",
        "CH2信号ID*", "安全控制器/继电器ID*", "受控轴/负载ID*",
        "安全输出/双STO连接", "复位方式与信号*", "反馈监控/EDM信号",
        "门锁控制与解锁条件", "目标PLr/SIL/停机方式", "测试脉冲/供电/公共端",
        "安全方案附件ID*", "补充说明", "基础检查（自动）",
    ),
    "电缆网络": (
        "记录状态*", "电缆/链路ID*", "用途*",
        "起点对象ID*", "起点端口/接口*", "终点对象ID*",
        "终点端口/接口*", "实际路径长度 m", "敷设环境*",
        "线型/完整预制型号", "总芯数", "每芯截面 mm2",
        "额定耐压/等级", "屏蔽端接要求", "两端插接件/接口附件ID",
        "走线路径/距离来源", "备用芯/网络要求", "补充说明",
        "基础检查（自动）",
    ),
    "特殊接口": (
        "记录状态*", "接口行ID*", "电缆ID*",
        "起点器件ID*", "起点接口名称*", "起点针号*",
        "终点器件ID*", "终点接口名称*", "终点针号*",
        "信号/电源回路ID*", "实际芯号/芯色", "允许电流 A",
        "屏蔽/外壳/PE处理", "针脚来源附件ID*", "补充说明",
        "基础检查（自动）",
    ),
    "布局附件": (
        "记录状态*", "资料/约束ID*", "记录类型*",
        "关联对象ID*", "文件名/要求名称*", "相对路径/位置要求*",
        "资料版本*", "资料状态*", "安装面/区域",
        "指定X mm", "指定Y mm", "孔位/间隙/净空要求",
        "保留/变更要求", "补充说明", "基础检查（自动）",
    ),
}
BUSINESS = tuple(BUSINESS_HEADERS)
SOURCE_FIELDS = {
    "器件": ("器件ID*", "型号/母版部件键", "型号状态*", "品牌"),
    "箱柜": ("箱号/位置号*", "柜体型号"),
    "电缆网络": ("电缆/链路ID*", "线型/完整预制型号"),
}

UNCONFIRMED_MODEL = re.compile(
    r"^(?:待定|待选型|未知|不详|定制(?:件)?|见附件|按图定制|N/?A|TBD|UNKNOWN)(?:$|[，,、:：\s（(])",
    re.IGNORECASE,
)
GENERIC_CABLE = re.compile(
    r"^(?:(?:ZR[ABC]?|Z[ABC])[-－]?)?(?:TRVVP?|RVVP?|RVS?|PROFINET|CAT[\s-]*6A?|M12)"
    r"(?:\s*$|[\s\-－_/]*(?:"
    r"\d+(?:[.,]\d+)?\s*(?:[×x*]|芯|针|[-\s]?pin\b|P\b|AWG\b|mm[²2]?\b)"
    r"|(?:U/UTP|F/UTP|S/FTP|SF/UTP|U/FTP|FTP|UTP|STP)\b"
    r"|TYPE\s+[ABC]\b|[ABCDX](?:[-\s]*cod(?:e|ed)|编码)?\b))",
    re.IGNORECASE,
)

# Fields containing a description, model, or a bare ID have no safe lexical test
# for their free-text alternative. Treat only homogeneous bare ID lists as IDs.
MIXED_REFERENCE = re.compile(r"[A-Za-z][A-Za-z0-9_.-]*[\d_-][A-Za-z0-9_.-]*")
BREAKER_CURVE = re.compile(r"[BCD]\d{1,3}", re.IGNORECASE)
NON_REFERENCES = {"", "-", "/", "无", "不适用", "N/A", "NA", "NONE"}
ID_REFERENCES = {
    "设备工位": {"机械总图附件ID": ("布局附件",)},
    "箱柜": {"主归属设备ID*": ("设备工位",), "其他服务设备ID": ("设备工位",)},
    "器件": {"功能归属设备ID*": ("设备工位",), "安装箱/接线服务箱*": ("箱柜",)},
    "电源分支": {"父回路ID": ("电源分支",), "源箱号": ("箱柜",), "目标箱号*": ("箱柜",),
               "供电电缆ID": ("电缆网络",)},
    "PLC与模块": {"器件ID*": ("器件",), "所属站/控制器ID": ("器件",), "电源回路ID": ("电源分支",),
                "厂家接线手册附件ID": ("布局附件",)},
    "信号点位": {"现场器件ID": ("器件",), "接入站/CPU ID": ("器件",), "指定模块ID": ("器件",),
               "硬接线安全器件ID": ("器件",), "供电/公共端回路ID": ("电源分支",),
               "柜外电缆/线束ID": ("电缆网络",), "安全测试端/配对信号ID": ("信号点位", "电源分支"),
               "信号转换/隔离器ID": ("器件",)},
    "驱动电机": {"驱动/接触器ID*": ("器件",), "电机ID*": ("器件",), "供电回路ID*": ("电源分支",),
               "驱动配套清单附件ID": ("布局附件",), "限位/原点信号ID": ("信号点位",)},
    "气缸阀组": {"设备ID*": ("设备工位",), "阀/阀岛器件ID*": ("器件",),
               "动点电磁阀信号ID": ("信号点位",), "原点电磁阀信号ID": ("信号点位",),
               "动点到位开关信号ID": ("信号点位",), "原点到位开关信号ID": ("信号点位",)},
    "安全功能": {"触发器件ID*": ("器件",), "安全控制器/继电器ID*": ("器件",),
               "CH1信号ID*": ("信号点位",), "CH2信号ID*": ("信号点位",),
               "受控轴/负载ID*": ("驱动电机", "器件"), "安全方案附件ID*": ("布局附件",)},
    "电缆网络": {"起点对象ID*": ("器件", "箱柜"), "终点对象ID*": ("器件", "箱柜"),
               "两端插接件/接口附件ID": ("器件", "布局附件")},
    "特殊接口": {"电缆ID*": ("电缆网络",), "起点器件ID*": ("器件",), "终点器件ID*": ("器件",),
               "信号/电源回路ID*": ("信号点位", "电源分支"), "针脚来源附件ID*": ("布局附件",)},
    "布局附件": {"关联对象ID*": ("设备工位", "箱柜", "器件")},
}
REFERENCE_LITERALS = {
    ("电源分支", "源箱号"): {"EXTERNAL"},
    ("电源分支", "目标箱号*"): {"EXTERNAL"},
    ("电缆网络", "起点对象ID*"): {"EXTERNAL"},
    ("电缆网络", "终点对象ID*"): {"EXTERNAL"},
    ("特殊接口", "起点器件ID*"): {"EXTERNAL"},
    ("特殊接口", "终点器件ID*"): {"EXTERNAL"},
    ("特殊接口", "信号/电源回路ID*"): {"PE", "N", "SH", "SHIELD", "NC", "N/C", "屏蔽", "外壳", "空脚"},
    ("布局附件", "关联对象ID*"): {"PROJECT", "项目"},
}
MIXED_ID_REFERENCES = {
    "电源分支": {"负载器件ID/用途*": ("器件", "布局附件"), "保护器件ID/规格": ("器件",)},
    "驱动电机": {"安全功能ID/停机关系": ("安全功能",)},
    "安全功能": {"安全输出/双STO连接": ("信号点位", "器件"),
               "反馈监控/EDM信号": ("信号点位",)},
}


def split_references(value: str) -> list[str]:
    return [token for part in REFERENCE_SEPARATOR.split(value) if (token := part.strip())]


def canonical_plc_address(value: str) -> str:
    address = re.sub(r"\s+", "", value.upper()).lstrip("%")
    match = PLC_ADDRESS.fullmatch(address)
    if not match:
        return address
    bank, offset, bit = match.groups()
    # E/A are Siemens German aliases for the I/Q address spaces.
    bank = {"E": "I", "A": "Q"}.get(bank[0], bank[0]) + bank[1:]
    return bank + (offset.lstrip("0") or "0") + ("." + (bit.lstrip("0") or "0") if bit is not None else "")


def _cross_references(records, existing_sheets):
    """Check references only against formal rows, with exact ID matching."""
    ids = {
        sheet: Counter(fields.get(headers[1]) for _, fields in records.get(sheet, ())
                       if fields.get(headers[1]) and not fields[headers[1]].startswith("="))
        for sheet, headers in BUSINESS_HEADERS.items()
    }
    findings = []

    def add(sheet, row, field, value, targets, reason):
        findings.append({"sheet": sheet, "row": row, "field": field, "value": value,
                         "targetSheet": " / ".join(targets), "reason": reason})

    def validate(sheet, row, field, tokens, targets, *, required=False):
        if not tokens and required:
            add(sheet, row, field, "", targets, "required_reference_missing")
        for token in dict.fromkeys(tokens):
            if token.upper() in REFERENCE_LITERALS.get((sheet, field), ()):
                continue
            matches = [ids[target][token] for target in targets if token in ids[target]]
            if not matches:
                reason = ("target_sheet_missing" if all(target not in existing_sheets for target in targets)
                          else "reference_not_in_formal_records")
                add(sheet, row, field, token, targets, reason)
            elif any(count > 1 for count in matches):
                add(sheet, row, field, token, targets, "duplicate_target_id")

    for sheet in BUSINESS:
        for row, fields in records.get(sheet, ()):
            for field, targets in ID_REFERENCES[sheet].items():
                if field in fields:
                    tokens = [token for token in split_references(fields[field])
                              if token.upper() not in NON_REFERENCES]
                    validate(sheet, row, field, tokens, targets, required=field.endswith("*"))
            for field, targets in MIXED_ID_REFERENCES.get(sheet, {}).items():
                tokens = [token for token in split_references(fields.get(field, ""))
                          if token.upper() not in NON_REFERENCES]
                if tokens and all(any(token in ids[target] for target in targets) or
                                  (MIXED_REFERENCE.fullmatch(token) and
                                   not (field == "保护器件ID/规格" and BREAKER_CURVE.fullmatch(token)))
                                  for token in tokens):
                    validate(sheet, row, field, tokens, targets)

    power = {}
    for row, fields in records.get("电源分支", ()):
        ident = fields.get("回路ID*", "")
        parents = split_references(fields.get("父回路ID", ""))
        if len(parents) > 1:
            add("电源分支", row, "父回路ID", fields["父回路ID"], ("电源分支",), "multiple_parent_circuits")
        if ids["电源分支"][ident] == 1 and len(parents) == 1:
            power[ident] = (row, parents[0])
    done = set()
    for start in power:
        chain = {}
        node = start
        while node in power and node not in done and node not in chain:
            chain[node] = len(chain)
            node = power[node][1]
        if node in chain:
            for child in list(chain)[chain[node]:]:
                row, parent = power[child]
                add("电源分支", row, "父回路ID", parent, ("电源分支",), "parent_circuit_cycle")
        done.update(chain)

    controllers = {fields["器件ID*"]: fields.get("所属站/控制器ID", "")
                   for _, fields in records.get("PLC与模块", ())
                   if ids["PLC与模块"][fields.get("器件ID*")] == 1}

    def address_scope(ident):
        visited = set()
        while ident and ident not in visited:
            visited.add(ident)
            parent = controllers.get(ident, "")
            if not parent:
                return ident if ids["器件"][ident] == 1 else None
            ident = parent
        return None

    addresses = {}
    for row, fields in records.get("信号点位", ()):
        value = fields.get("指定PLC地址", "")
        if not value or value.upper() in NON_REFERENCES:
            continue
        station = fields.get("接入站/CPU ID", "")
        module = fields.get("指定模块ID", "")
        scope = address_scope(station or module)
        if scope is None:
            add("信号点位", row, "指定PLC地址", value, ("器件",), "plc_address_scope_unknown")
            continue
        addresses.setdefault((scope, canonical_plc_address(value)), []).append((row, value))
    for entries in addresses.values():
        if len(entries) > 1:
            for row, value in entries:
                add("信号点位", row, "指定PLC地址", value, ("信号点位",), "duplicate_plc_address")
    return findings

def require_openpyxl():
    """Load the optional dependency after CLI argument parsing."""
    try:
        import openpyxl
    except ImportError as exc:
        raise RuntimeError("Excel support requires openpyxl. Install it with: python -m pip install openpyxl") from exc
    return openpyxl


def cell_text(value: object) -> str:
    """Normalize cell text while preserving case for IDs and order numbers."""
    return "" if value is None else str(value).strip()


def sha256(path: Path) -> str:
    """Hash the original bytes without loading the entire file into memory."""
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def add_issue(
    issues: list[dict],
    sheet: str,
    row: int | None,
    field: str,
    reason: str,
    severity: str = "error",
) -> None:
    issues.append({"sheet": sheet, "row": row, "field": field, "reason": reason, "severity": severity})


def read_aliases(workbook, issues: list[dict] | None = None) -> dict[str, dict[str, str]]:
    """Read unique, literal reference models from default-rule columns A and C."""
    sheet_name = "默认规则"
    if sheet_name not in workbook.sheetnames:
        return {}
    occurrences: dict[str, list[tuple[int, str]]] = {}
    for row, cells in enumerate(
        workbook[sheet_name].iter_rows(min_col=1, max_col=3, values_only=True), 1
    ):
        key, _, model = map(cell_text, cells)
        if REFERENCE_KEY.fullmatch(key):
            occurrences.setdefault(key, []).append((row, model))

    aliases = {}
    for key, entries in occurrences.items():
        if len(entries) > 1:
            if issues is not None:
                for row, _ in entries:
                    add_issue(issues, sheet_name, row, "A", "duplicate_reference_key")
            continue
        row, model = entries[0]
        if (
            not model
            or model.startswith("=")
            or REFERENCE_KEY.fullmatch(model)
            or UNCONFIRMED_MODEL.match(model)
        ):
            if issues is not None:
                add_issue(issues, sheet_name, row, "C", "invalid_reference_model")
            continue
        aliases[key] = {"model": model, "cell": f"C{row}"}
    return aliases


def _required_headers(sheet_name: str) -> tuple[str, ...]:
    starred = (header for header in BUSINESS_HEADERS[sheet_name] if header.endswith("*"))
    return tuple(dict.fromkeys((*starred, *SOURCE_FIELDS.get(sheet_name, ()))))


def _inspect_source_row(
    sheet: str,
    row: int,
    fields: dict[str, str],
    aliases: dict[str, dict[str, str]],
    report: dict,
) -> None:
    issues = report["issues"]
    id_header, model_header, *other_headers = SOURCE_FIELDS[sheet]
    model = fields.get(model_header, "")
    if not model or model.startswith("="):
        add_issue(issues, sheet, row, model_header, "missing_or_formula_model")

    if sheet == "器件":
        status_header, brand_header = other_headers
        brand = fields.get(brand_header, "")
        if not brand or brand.startswith("="):
            add_issue(issues, sheet, row, brand_header, "missing_or_formula_brand")
        model_status = fields.get(status_header, "")
        if model_status == "引用母版":
            alias = aliases.get(model)
            if alias is None:
                add_issue(issues, sheet, row, model_header, "unresolved_or_formula_reference")
            else:
                report["referenceResolutions"].append(
                    {"sheet": sheet, "row": row, "objectId": fields.get(id_header, ""), "key": model, **alias}
                )
        elif model_status != "已确定":
            add_issue(issues, sheet, row, status_header, "unconfirmed_model_status")
        elif REFERENCE_KEY.fullmatch(model):
            add_issue(issues, sheet, row, model_header, "reference_requires_explicit_selection")
        if fields.get(ACCESSORY_HEADER):
            add_issue(issues, sheet, row, ACCESSORY_HEADER, "mixed_accessory_field_requires_review", "warning")
    elif REFERENCE_KEY.fullmatch(model):
        add_issue(issues, sheet, row, model_header, "reference_requires_explicit_selection")

    if UNCONFIRMED_MODEL.match(model) or (sheet == "电缆网络" and GENERIC_CABLE.match(model)):
        add_issue(issues, sheet, row, model_header, "model_requires_exact_order_number_review", "warning")


def _inspect_sheet(sheet, openpyxl, aliases: dict, report: dict, formal_records=None) -> None:
    issues = report["issues"]
    rows = iter(sheet.iter_rows(min_row=HEADER_ROW, values_only=True))
    heads = [cell_text(value) for value in next(rows, ())]
    entry = {
        "name": sheet.title,
        "headersRow6": [
            {"column": openpyxl.utils.get_column_letter(index), "name": header}
            for index, header in enumerate(heads, 1)
            if header
        ],
    }
    report["sheets"].append(entry)
    if sheet.title not in BUSINESS_HEADERS:
        return

    duplicates = [header for header, count in Counter(head for head in heads if head).items() if count > 1]
    for header in duplicates:
        add_issue(issues, sheet.title, HEADER_ROW, header, "duplicate_header")
    lookup = {}
    for index, header in enumerate(heads):
        if header:
            lookup.setdefault(header, index)
    missing = [header for header in _required_headers(sheet.title) if header not in lookup]
    for header in missing:
        add_issue(issues, sheet.title, HEADER_ROW, header, "required_header_missing")
    automatic = {index for index, header in enumerate(heads) if header.endswith("（自动）")}

    states: Counter[str] = Counter()
    ids: set[str] = set()
    id_header = BUSINESS_HEADERS[sheet.title][1]
    for row, cells in enumerate(rows, FIRST_ROW):
        fields = {header: cell_text(cells[index]) for header, index in lookup.items() if index < len(cells)}
        status = fields.get(STATUS_HEADER, "")
        if not status:
            if any(cell_text(value) for index, value in enumerate(cells) if index not in automatic):
                add_issue(issues, sheet.title, row, STATUS_HEADER, "populated_record_has_no_status")
            continue
        states[status] += 1
        if status not in STATUSES:
            add_issue(issues, sheet.title, row, STATUS_HEADER, "unknown_or_formula_status")
            continue
        if status != "正式":
            continue
        if formal_records is not None:
            formal_records.setdefault(sheet.title, []).append((row, fields))

        ident = fields.get(id_header, "")
        if not ident or ident.startswith("="):
            add_issue(issues, sheet.title, row, id_header, "missing_or_formula_id")
        else:
            if ident in ids:
                add_issue(issues, sheet.title, row, id_header, "duplicate_formal_id")
            if ident.upper().startswith("EX_"):
                add_issue(issues, sheet.title, row, id_header, "example_id_used_as_formal")
            ids.add(ident)
        source = SOURCE_FIELDS.get(sheet.title)
        if source and not any(header in missing or header in duplicates for header in source):
            _inspect_source_row(sheet.title, row, fields, aliases, report)
    entry["recordStates"] = dict(states)


def inspect(path: Path, *, strict: bool = False, check_refs: bool = False) -> dict:
    """Return read-only intake diagnostics and optional cross-reference findings."""
    path = Path(path).resolve(strict=True)
    if path.suffix.lower() != ".xlsx":
        raise ValueError("The intake workbook must be an .xlsx file.")
    openpyxl = require_openpyxl()
    before = sha256(path)
    report = {
        "operation": "local_read_only_intake",
        "workbook": str(path),
        "workbookSha256": before,
        "sheets": [],
        "issues": [],
        "referenceResolutions": [],
        "networkUsed": False,
        "databaseOpened": False,
        "workbookSaved": False,
    }
    book = openpyxl.load_workbook(path, read_only=True, data_only=False, keep_links=False)
    try:
        formal_records = {} if check_refs else None
        aliases = read_aliases(book, report["issues"])
        report["aliases"] = [{"key": key, **value} for key, value in aliases.items()]
        report["missingBusinessSheets"] = [name for name in BUSINESS if name not in book.sheetnames]
        for sheet in book:
            _inspect_sheet(sheet, openpyxl, aliases, report, formal_records)
        if check_refs:
            report["crossReferenceIssues"] = _cross_references(formal_records, set(book.sheetnames))
            report["crossReferencePassed"] = not report["crossReferenceIssues"]
    finally:
        book.close()

    after = sha256(path)
    report["workbookSha256After"] = after
    report["workbookUnchanged"] = after == before
    if not report["workbookUnchanged"]:
        add_issue(report["issues"], "", None, "workbook", "workbook_changed_during_inspection")
    report["formalSourceRows"] = sum(
        entry["recordStates"].get("正式", 0) for entry in report["sheets"] if entry["name"] in SOURCE_FIELDS
    )
    report["basicIntakePassed"] = not any(issue["severity"] == "error" for issue in report["issues"])
    report["strictIntakePassed"] = (
        report["basicIntakePassed"] and not report["missingBusinessSheets"] and report["formalSourceRows"] > 0
    )
    if strict:
        for sheet in report["missingBusinessSheets"]:
            add_issue(report["issues"], sheet, None, "sheet", "required_business_sheet_missing")
        if not report["formalSourceRows"]:
            add_issue(report["issues"], "", None, "formalSourceRows", "no_formal_source_rows")
    report["passed"] = report["strictIntakePassed"] if strict else report["basicIntakePassed"]
    if check_refs:
        report["passed"] = report["passed"] and report["crossReferencePassed"]
    report["limitations"] = [
        "The basic check permits missing business sheets. The strict check requires all business sheets and a formal source row.",
        ("Cross-reference checks use formal rows and explicit IDs. Electrical design, safety, attachment contents, "
         "and portal availability require separate verification." if check_refs else
         "No complete cross-sheet, electrical, safety, attachment, or portal verification is performed."),
    ]
    return report


def main() -> int:
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workbook", type=Path, required=True, help="R01 .xlsx workbook to inspect")
    parser.add_argument("--output", type=Path, help="write the JSON report to this file instead of stdout")
    parser.add_argument("--strict", action="store_true", help="require all 12 business sheets and at least one formal source row")
    parser.add_argument("--check-refs", action="store_true", help="validate formal cross-sheet references and station PLC addresses")
    args = parser.parse_args()
    try:
        if args.output:
            if args.output.suffix.lower() != ".json":
                raise ValueError("The report path must have a .json extension.")
            if args.output.exists() and args.output.samefile(args.workbook):
                raise ValueError("The report path cannot refer to the input workbook.")
        report = inspect(args.workbook, strict=args.strict, check_refs=args.check_refs)
        payload = json.dumps(report, ensure_ascii=False, indent=2) + "\n"
        if args.output:
            args.output.write_text(payload, encoding="utf-8")
        else:
            sys.stdout.write(payload)
    except (OSError, RuntimeError, ValueError, KeyError, ParseError, BadZipFile) as exc:
        print(f"Intake inspection failed: {exc}", file=sys.stderr)
        return 1
    return 0 if report["passed"] else 2


if __name__ == "__main__":
    raise SystemExit(main())

