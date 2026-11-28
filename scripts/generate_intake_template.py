"""Generate a standard 15-sheet EPLAN R01 intake workbook."""

from __future__ import annotations

import argparse
import sys
from pathlib import Path

if __package__:
    from ._common import configure_stdio
    from .inspect_intake import (
        BUSINESS_HEADERS,
        FIRST_ROW,
        HEADER_ROW,
        MODEL_STATUSES,
        SOURCE_FIELDS,
        STATUSES,
        STATUS_HEADER,
        require_openpyxl,
    )
else:
    from _common import configure_stdio
    from inspect_intake import (
        BUSINESS_HEADERS,
        FIRST_ROW,
        HEADER_ROW,
        MODEL_STATUSES,
        SOURCE_FIELDS,
        STATUSES,
        STATUS_HEADER,
        require_openpyxl,
    )


LAST_PREPARED_ROW = 106
INPUT_COLOR = "FFF7DD"
AUTOMATIC_COLOR = "E8EFF3"
TITLE_COLOR = "154956"
HEADER_COLOR = "1F6374"
OK_TEXT = "基础项已填，仍需工程校核"

FIELD_HINTS = {
    "设备工位": (
        "例如 EQ01；用于所有表关联，不是最终器件号",
        "例如 LINE01；同一产线统一填写",
        "例如 上料单元、1号机械手",
        "简述动作和工艺",
        "留空时按设备ID分配；不填 = 前缀",
        "实际位置，例如上料区东侧",
        "引用布局附件表；可标出设备区域",
        "新建留空；改造时给原高层代号或附件",
        "缺少的条件或特殊要求写清楚",
    ),
    "箱柜": (
        "c01、c02…或 b01、b02…，小写",
        "例如 主电柜、上料远程箱",
        "远程箱可含驱动器和接触器",
        "选一个主归属设备；其余服务关系见备注",
        "仅共享时填，多个ID以英文逗号分隔",
        "箱体装在哪里，不能只写服务设备",
        "远程箱有IO时必须且只能一个站头",
        "型号或引用柜体附件；无型号写定制",
        "数字；也可在带尺寸附件中提供",
        "数字",
        "数字",
        "可填宽×高×可用深，或带尺寸附件ID",
        "底部、顶部、侧面或按附件",
        "IP、环境温度、粉尘、油污、振动、海拔",
        "风扇、空调、风道或按热计算；未知写待定",
        "缺少的条件或特殊要求写清楚",
    ),
    "器件": (
        "稳定业务ID，如 SEN001；一行一件",
        "决定高层代号",
        "柜内填实际箱；现场填接线服务箱，不等于安装位置",
        "现场器件的具体地点另填安装点",
        "现场器件实际位置取本列和安装面，不取服务箱",
        "器件代号按项目采用的分类规则分配。",
        "写具体对象，勿只写传感器",
        "引用母版需填写已收录部件键",
        "完整订货号优先；母版键见默认规则",
        "填写明确品牌；引用母版也保留该器件的品牌。",
        "网络器件固定组态时填；留空按项目网段分配",
        "供电、功耗、接线图、端子定义等",
        "自动生成则留空；旧项目改造才填",
        "接插件、基座、辅助触点、底座等",
        "缺少的条件或特殊要求写清楚",
    ),
    "电源分支": (
        "例如 PWR001；不是最终线号",
        "每个远程箱的交流进线独立一行",
        "仅项目进线可空；电源转换也指向供电父回路",
        "项目进线可写 EXTERNAL，其他引用箱号",
        "如 PSU01:+V/-V，或车间供电端",
        "目标实体箱号",
        "同组多负载用英文逗号分隔，或引用附件",
        "数字，单独记录相制/极性",
        "如3P+N+PE、3P+PE、L/N/PE、+/0V",
        "数值；汇总组填计算电流，未知留空待核定",
        "既定型号引用器件ID，或写选型条件",
        "DC必填；共接对象ID、独立隔离域等",
        "如PE排，N与PE分开；0V接地仅按实际设计",
        "跨箱必填，引用电缆网络表",
        "端子桥接/分配块/器件分配端；型号/额定值",
        "通常留空；已有线路需保留时填写",
        "缺少的条件或特殊要求写清楚",
    ),
    "PLC与模块": (
        "与器件表同一ID；型号只在器件表填",
        "安全模块必须填写真实型号，不套普通DI/DO",
        "模块填站头或本地CPU；站头填上级CPU",
        "保留现有时必填；按真实组态，不猜槽号",
        "复合模块按手册附通道类型表",
        "只填可用信号通道，不将测试端算作DI",
        "引用电源分支；模块公共端按手册",
        "精确基座型号、新开电位组/延续组等",
        "自动时不必手写每个点地址",
        "指定保留时填；如 I0.0、Q0.0或字地址",
        "源型/漏型、PNP/NPN适配、测试输出方式",
        "未收录型号或安全模块必须提供",
        "从器件表读取，不手填",
        "缺少的条件或特殊要求写清楚",
    ),
    "信号点位": (
        "例如 SIG001；双通道安全输入分别两行",
        "实际使用/预留已接线时必填；备用未接线可空",
        "如夹紧气缸原点到位、动点电磁阀",
        "安全继电器接点可选硬接线安全输入/输出",
        "已接线时必填；备用可空；逐点写PNP/NPN",
        "未动作时NO/NC；电子输出按型号，实际使用时需明确",
        "PLC点必填；硬接线安全通道留空",
        "留空自动匹配；指定时须属于该站",
        "自动时留空；实际针号见手册/接口表",
        "自动时留空；保留现有地址需完整填写",
        "备用未接线不建虚拟器件，可不填现场器件/电气形式",
        "真实回路；安全测试供电另填测试端",
        "安全双通道、OSSD、脉冲测试按手册",
        "AI/AO填，如0-10bar、4-20mA、两线制",
        "DO、F-DO负载电流或引用型号手册",
        "已知标准接口可引用电缆或厂家图",
        "柜外接线按需关联；芯号可自动，锁定线序用接口表",
        "硬接线安全通道必填，填实际安全继电器或控制器",
        "硬接线安全通道必填，如厂家CH1/CH2端子对",
        "如NPN转PNP，禁止直接假设兼容",
        "缺少的条件或特殊要求写清楚",
    ),
    "驱动电机": (
        "例如 AX01",
        "器件表中的驱动器、变频器或接触器",
        "器件表中现场电机",
        "填写实际驱动类型和项目适用的选型方案。",
        "填写实际 PROFINET、硬接线或其他控制方式。",
        "数值或配套型号可完整推导",
        "实际铭牌参数",
        "实际铭牌参数",
        "动力回路；不要用24V控制回路代替",
        "有抱闸时补电源、制动模块、动作关系",
        "型号、反馈电缆或厂家完整配套清单",
        "CU/PM、滤波器、电抗器、电阻、插头等",
        "引用安全功能；无安全控制需写明适用方案",
        "柜内外完整路径长度；与电缆表保持一致",
        "拖链、机器人、制动工况、过载周期等",
        "多个ID用英文逗号分隔，缺少时写无",
        "缺少的条件或特殊要求写清楚",
    ),
    "气缸阀组": (
        "例如 CY01",
        "功能归属设备",
        "例如夹紧气缸",
        "一只双线圈阀作为一个实物，两个信号",
        "据实记录单线圈、双线圈或其他配置。",
        "独立阀写独立；网络阀岛需补PN连接",
        "双线圈时必须引用DO信号",
        "双线圈时必须引用DO信号",
        "不因双线圈就假定有两个到位开关",
        "有实际开关时才填",
        "有实际开关时才填",
        "通常24，但以实际型号为准",
        "线圈电流由实际规格核定",
        "中位、保持、泄压等按工艺/安全方案",
        "缺少的条件或特殊要求写清楚",
    ),
    "安全功能": (
        "如 SF01；每个触发器关联用唯一ID",
        "明确在哪种触发条件下停止哪些危险动作",
        "急停/安全门/光栅等实物",
        "安全要求以确认的安全方案为准",
        "引用F-DI或硬接线安全输入信号",
        "独立通道，不与CH1合并",
        "真实型号登记在器件表",
        "停止范围，不能只写“全线”而无对象清单",
        "关联F-DO、接触器或STO实际端口",
        "手动/自动、按钮ID、位置和允许条件",
        "无时需说明设计依据，不默认取消监控",
        "适用门锁时填写控制输出、反馈和条件",
        "由已确认安全需求给定，未知写待评估",
        "逐通道对应厂家端子，或引用安全接线附件",
        "实际安全功能说明及厂家接线图",
        "缺少的条件或特殊要求写清楚",
    ),
    "电缆网络": (
        "例如 CB01；稳定ID，最终电缆号可另分配",
        "PROFINET逐条物理链路，勿只给设备清单",
        "箱号或器件ID，外部端填EXTERNAL并说明",
        "如X1P1、端子组件、电机驱动输出",
        "箱号或器件ID",
        "网络用真实端口；特殊针脚见接口表",
        "数值；未知留空，不能由直线距离猜",
        "影响型号、压降与机械寿命",
        "普通RVV/模拟RVVP；PN/驱动/M12用真实型号",
        "实物芯数，含PE，预制线以型号定义为准",
        "同截面才填；混合规格写补充说明",
        "如300/500V；通信线按厂家规格",
        "按现场接地与厂家 EMC 要求确认屏蔽端接。",
        "M12针数、编码、公母及针脚定义",
        "跨哪些设备、线槽/拖链；长度来源附件",
        "备用芯处置；PN线型、距离/交换机限制",
        "缺少的条件或特殊要求写清楚",
    ),
    "特殊接口": (
        "每行唯一，如 PIN001",
        "同一根线束的多个针脚共用电缆ID",
        "接口所属实物",
        "插头编码、型号、公母",
        "按手册保存文本，包括01等前导零",
        "接口所属实物",
        "与配对插接件一致",
        "真实针号",
        "引用信号点位或电源分支。PE、屏蔽或 NC 按原厂针脚表登记。",
        "预制线不自行改成统一蓝色",
        "按接口厂家额定值及降额条件",
        "接外壳、专用屏蔽夹或绝缘等",
        "手册版本、页码或接线确认文件",
        "缺少的条件或特殊要求写清楚",
    ),
    "布局附件": (
        "如 ATT01、LAY01；其他表引用此ID",
        "文件或安装位置要求",
        "项目、设备ID、箱号或器件ID",
        "写清版本，不只写“见图纸”",
        "文件例附件/柜体.pdf；约束例门左上部",
        "版本、日期、页码；无版本写取得日期",
        "已提供表示同包能找到文件",
        "布局约束填柜内、柜门、现场及区域",
        "可空则允许自动排布；基准在备注写明",
        "可空；方向和基准要明确",
        "厂家开孔图、散热净距、维护空间",
        "既有器件号、地址、线号、页码的保留范围",
        "缺少的条件或特殊要求写清楚",
    ),
}

# Example records are never formal and do not represent complete engineering.
EXAMPLES = {
    "设备工位": (
        {"设备ID*": "EX_EQ01", "产线ID*": "EX_LINE01", "设备或工位名称*": "示例工位",
         "主要功能*": "输送与检测", "机械安装区域*": "演示区域"},
    ),
    "箱柜": (
        {"箱号/位置号*": "EX_CAB01", "箱柜名称*": "示例主电柜", "箱柜类别*": "主控制柜",
         "主归属设备ID*": "EX_EQ01", "实际安装地点*": "工位东侧", "是否有远程IO站*": "否",
         "柜体型号": "定制", "外形宽 mm": 600, "外形高 mm": 800, "外形深 mm": 300},
    ),
    "器件": (
        {"器件ID*": "EX_CPU01", "功能归属设备ID*": "EX_EQ01", "安装箱/接线服务箱*": "EX_CAB01",
         "实际安装面*": "柜内", "器件类别*": "PLC", "功能文字*": "示例控制器",
         "型号状态*": "引用母版", "型号/母版部件键": "CPU1511_REF", "品牌": "Siemens"},
        {"器件ID*": "EX_TERM01", "功能归属设备ID*": "EX_EQ01", "安装箱/接线服务箱*": "EX_CAB01",
         "实际安装面*": "柜内", "器件类别*": "端子组件", "功能文字*": "示例接线端子",
         "型号状态*": "引用母版", "型号/母版部件键": "TERMINAL_REF", "品牌": "Phoenix Contact"},
    ),
    "电源分支": (
        {"回路ID*": "EX_PWR01", "回路性质*": "项目进线", "源箱号": "EXTERNAL", "源器件及端口*": "厂区配电端",
         "目标箱号*": "EX_CAB01", "负载器件ID/用途*": "控制柜总进线", "额定电压 V*": 230,
         "相制/导体配置*": "L/N/PE"},
    ),
    "PLC与模块": (
        {"器件ID*": "EX_CPU01", "硬件角色*": "本地CPU", "地址分配方式": "按组态"},
    ),
    "信号点位": (
        {"信号ID*": "EX_SIG01", "功能文字*": "备用数字量输入", "点类型*": "DI",
         "接入站/CPU ID": "EX_CPU01", "使用情况*": "备用未接线"},
    ),
    "驱动电机": (
        {"轴/电机组ID*": "EX_AXIS01", "驱动/接触器ID*": "EX_DRIVE01", "电机ID*": "EX_MOTOR01",
         "驱动方案*": "变频驱动", "控制方式*": "按实际组态", "抱闸配置*": "按铭牌与接线手册",
         "补充说明": "演示轴与器件关联字段，项目记录须补录独立器件和动力回路。"},
    ),
    "气缸阀组": (
        {"机构ID*": "EX_CYL01", "设备ID*": "EX_EQ01", "机构名称*": "示例夹持",
         "阀/阀岛器件ID*": "EX_VALVE01", "线圈方案*": "双线圈", "到位开关配置*": "按实际机械配置",
         "补充说明": "按工艺与安全要求补动作信号和失电状态。"},
    ),
    "安全功能": (
        {"安全功能ID*": "EX_SAFE01", "安全功能说明*": "工位危险动作停止",
         "功能类别*": "急停", "目标PLr/SIL/停机方式": "由风险评估确认",
         "补充说明": "通道、端口及复位关系由批准的安全方案提供。"},
    ),
    "电缆网络": (
        {"电缆/链路ID*": "EX_CABLE01", "用途*": "柜外控制线",
         "起点对象ID*": "EX_TERM01", "终点对象ID*": "EXTERNAL",
         "敷设环境*": "固定线槽", "线型/完整预制型号": "RVVP 3×0.5",
         "总芯数": 3, "每芯截面 mm2": 0.5, "补充说明": "通用线型示例，端口以工程资料为准。"},
    ),
    "特殊接口": (
        {"接口行ID*": "EX_PIN01", "电缆ID*": "EX_CABLE01", "起点器件ID*": "EX_TERM01",
         "补充说明": "示例保留针号空白。正式行须填原厂可追溯的双端针号。"},
    ),
    "布局附件": (
        {"资料/约束ID*": "EX_ATT01", "记录类型*": "柜体尺寸图", "关联对象ID*": "EX_CAB01",
         "文件名/要求名称*": "柜体尺寸图.pdf", "相对路径/位置要求*": "attachments/柜体尺寸图.pdf",
         "资料版本*": "待确认", "资料状态*": "待提供"},
    ),
}

DEFAULT_RULES = (
    ("A4_DRAWING", "制图参考", "A4 横向，按项目规则设置图框与编号", "项目可覆盖", "确认项目图纸标准后采用。"),
    ("SUPPLY_LABELS", "供电编号", "区分电源组、柜内支路与过柜/过门支路", "项目可覆盖", "按电气隔离和物理供电分区复核。"),
    ("CPU1511_REF", "Siemens SIMATIC S7-1500 CPU", "6ES7511-1AK02-0AB0", "参考型号", "核对硬件和固件版本。"),
    ("ET200SP_HEAD_REF", "Siemens ET 200SP 站头", "6ES7155-6AA01-0BN0", "参考型号", "确认型号与目标配置、配套基座。"),
    ("SWITCH_REF", "Siemens SCALANCE XB008", "6GK5008-0BA10-1AB2", "参考型号", "确认端口、速率和供电要求。"),
    ("PROTECTION_REF", "Schneider Electric Acti9 iC60N", "A9F74206", "参考型号", "按负载、相制和保护计算确认。"),
    ("TERMINAL_REF", "Phoenix Contact ST 2,5", "3031238", "参考型号", "核对截面、颜色和配套附件。"),
)


def _structure_sheet(sheet, openpyxl, widths: list[int]) -> None:
    letter = openpyxl.utils.get_column_letter
    for index, width in enumerate(widths, 1):
        sheet.column_dimensions[letter(index)].width = width
    sheet.sheet_view.showGridLines = False


def _title(sheet, openpyxl, title: str, subtitle: str, width: int) -> None:
    for row, text, fill, font_size in (
        (1, title, TITLE_COLOR, 16),
        (2, subtitle, HEADER_COLOR, 10),
    ):
        sheet.merge_cells(start_row=row, end_row=row, start_column=1, end_column=width)
        cell = sheet.cell(row, 1, text)
        cell.fill = openpyxl.styles.PatternFill("solid", fgColor=fill)
        cell.font = openpyxl.styles.Font(name="Calibri", size=font_size, bold=row == 1, color="FFFFFF")
        cell.alignment = openpyxl.styles.Alignment(vertical="center", wrap_text=True, indent=1)
        sheet.row_dimensions[row].height = 30


def _write_row(sheet, openpyxl, row: int, values, *, fill: str | None = None, header: bool = False) -> None:
    font = openpyxl.styles.Font(name="Calibri", size=10, color="FFFFFF" if header else "18374A", bold=header)
    alignment = openpyxl.styles.Alignment(vertical="center", wrap_text=True)
    pattern = openpyxl.styles.PatternFill("solid", fgColor=fill) if fill else None
    for index, value in enumerate(values, 1):
        cell = sheet.cell(row, index, value)
        cell.font = font
        cell.alignment = alignment
        if pattern:
            cell.fill = pattern


def _start_sheet(sheet, openpyxl) -> None:
    _structure_sheet(sheet, openpyxl, [20, 25, 32, 38, 43])
    _title(sheet, openpyxl, "EPLAN 工程资料输入表 · R01", "从设备、箱柜与实物开始登记，随后补齐电气关系与资料。", 5)
    sheet.merge_cells("B4:E4")
    _write_row(sheet, openpyxl, 4, ("填写步骤", "操作说明"), fill=HEADER_COLOR, header=True)
    for row, (label, detail) in enumerate(
        (
            ("登记实际对象", "第 5 行为提示，第 6 行为表头，第 7 行起逐行填写；带 * 的字段为基础必填。"),
            ("设置记录状态", "只有“正式”行参与工程处理。示例以 EX_ 开头，转正式时要替换 ID 和所有引用。"),
            ("保留可追溯证据", "型号写完整订货号，保留大小写与前导零。手册、照片和 CAD 使用相对路径与版本。"),
            ("复核电气关系", "分别确认功能归属、接线服务箱与实际安装地点，核对供电、端口和安全条件。"),
            ("检查输入质量", "查看“资料检查”，再运行只读预检。汇总状态仅涵盖基础校验。"),
            ("扩展准备范围", "超过第 106 行后复制公式，扩展公式中的引用、去重范围和表筛选范围，再复核汇总。"),
        ),
        5,
    ):
        sheet.merge_cells(start_row=row, end_row=row, start_column=2, end_column=5)
        _write_row(sheet, openpyxl, row, (label, detail), fill=AUTOMATIC_COLOR if row % 2 else None)
        sheet.row_dimensions[row].height = 30
    sheet.freeze_panes = "A5"


def _status_validation(sheet, openpyxl, column: str, values: tuple[str, ...]) -> None:
    rule = openpyxl.worksheet.datavalidation.DataValidation(
        type="list",
        formula1='"' + ",".join(values) + '"',
        allow_blank=True,
        showErrorMessage=True,
    )
    rule.errorTitle = "请选择列表值"
    rule.error = "请从下拉列表选择状态。"
    sheet.add_data_validation(rule)
    rule.add(f"{column}{FIRST_ROW}:{column}1048576")


def _row_formula(row: int, required_columns: list[str]) -> str:
    status, ident = f"$A{row}", f"$B{row}"
    empty = ",".join(f'LEN(TRIM(${column}{row}&""))=0' for column in required_columns)
    duplicate = (
        f'SUMPRODUCT(--EXACT($A${FIRST_ROW}:$A${LAST_PREPARED_ROW},"正式"),'
        f'--EXACT($B${FIRST_ROW}:$B${LAST_PREPARED_ROW},{ident}))>1'
    )
    return (
        f'=IF({status}<>"正式","",IF(LEN(TRIM({ident}&""))=0,"缺少 ID",'
        f'IF(LEFT(UPPER(TRIM({ident}&"")),3)="EX_","示例 ID",'
        f'IF({duplicate},"ID 重复",IF(OR({empty}),"缺少必填项","{OK_TEXT}")))))'
    )


def _text_column(header: str) -> bool:
    units = (" mm", " mm2", " V", " A", " W", " kW", " m")
    return not header.rstrip("*").endswith(units) and header not in ("真实通道数", "总芯数")


def _business_sheet(sheet, openpyxl, headers: tuple[str, ...], include_examples: bool) -> None:
    letter = openpyxl.utils.get_column_letter
    sheet_name = sheet.title
    widths = [max(17, min(32, len(header) * 2 + 3)) for header in headers]
    widths[-1] = 36
    _structure_sheet(sheet, openpyxl, widths)
    _title(sheet, openpyxl, sheet_name, "浅色区域为输入，灰色为自动列。每行登记一个对象或关系。", min(6, len(headers)))
    hints = ("正式记录参与工程处理。", *FIELD_HINTS[sheet_name], "自动检查基础必填与 ID。")
    _write_row(sheet, openpyxl, HEADER_ROW - 1, hints, fill=AUTOMATIC_COLOR)
    _write_row(sheet, openpyxl, HEADER_ROW, headers, fill=HEADER_COLOR, header=True)
    sheet.row_dimensions[HEADER_ROW - 1].height = 64
    sheet.row_dimensions[HEADER_ROW].height = 32

    input_fill = openpyxl.styles.PatternFill("solid", fgColor=INPUT_COLOR)
    auto_fill = openpyxl.styles.PatternFill("solid", fgColor=AUTOMATIC_COLOR)
    input_alignment = openpyxl.styles.Alignment(vertical="center", wrap_text=True)
    required_columns = [letter(index) for index, header in enumerate(headers, 1) if index > 2 and header.endswith("*")]
    examples = EXAMPLES[sheet_name] if include_examples else ()
    for row in range(FIRST_ROW, LAST_PREPARED_ROW + 1):
        example = examples[row - FIRST_ROW] if row - FIRST_ROW < len(examples) else {}
        if example:
            sheet.row_dimensions[row].height = 34
        for index, header in enumerate(headers[:-1], 1):
            if header.endswith("（自动）"):
                sheet.cell(row, index).fill = auto_fill
                continue
            value = "示例" if example and header == STATUS_HEADER else example.get(header)
            cell = sheet.cell(row, index, value)
            cell.fill = input_fill
            cell.alignment = input_alignment
            if _text_column(header):
                cell.number_format = "@"
        formula_cell = sheet.cell(row, len(headers), _row_formula(row, required_columns))
        formula_cell.fill = auto_fill
        formula_cell.alignment = input_alignment

    if sheet_name == "PLC与模块":
        # This optional convenience field follows the first matching formal device.
        destination = headers.index("实际所在箱（自动）") + 1
        device_box = BUSINESS_HEADERS["器件"].index("安装箱/接线服务箱*") + 1
        box_col = letter(device_box)
        states = f"'器件'!$A${FIRST_ROW}:$A${LAST_PREPARED_ROW}"
        ids = f"'器件'!$B${FIRST_ROW}:$B${LAST_PREPARED_ROW}"
        boxes = f"'器件'!${box_col}${FIRST_ROW}:${box_col}${LAST_PREPARED_ROW}"
        for row in range(FIRST_ROW, LAST_PREPARED_ROW + 1):
            sheet.cell(
                row,
                destination,
                f'=IF(OR(A{row}<>"正式",B{row}=""),"",'
                f'IFERROR(INDEX({boxes},MATCH(1,INDEX(({states}="正式")*EXACT({ids},B{row}),0),0))&"",""))',
            )

    sheet.freeze_panes = "C7"
    sheet.auto_filter.ref = f"A{HEADER_ROW}:{letter(len(headers))}{LAST_PREPARED_ROW}"
    _status_validation(sheet, openpyxl, "A", STATUSES)
    if sheet_name == "器件":
        status_index = headers.index(SOURCE_FIELDS[sheet_name][2]) + 1
        _status_validation(sheet, openpyxl, letter(status_index), MODEL_STATUSES)


def _check_sheet(sheet, openpyxl) -> None:
    _structure_sheet(sheet, openpyxl, [25, 16, 24, 23, 58])
    _title(sheet, openpyxl, "资料检查", "正式行数与基础校验汇总。工程关联、选型和安全条件逐项复核。", 5)
    _write_row(sheet, openpyxl, 4, ("业务表", "正式行数", "正式行待处理数", "状态", "复核范围"),
               fill=HEADER_COLOR, header=True)
    letter = openpyxl.utils.get_column_letter
    for row, (name, headers) in enumerate(BUSINESS_HEADERS.items(), 5):
        status = f"'{name}'!$A:$A"
        check = f"'{name}'!${letter(len(headers))}:${letter(len(headers))}"
        _write_row(
            sheet,
            openpyxl,
            row,
            (
                name,
                f'=COUNTIF({status},"正式")',
                f'=B{row}-COUNTIFS({status},"正式",{check},"{OK_TEXT}")',
                f'=IF(B{row}=0,"未填写",IF(C{row}>0,"有待处理项","基础项已填"))',
                "见该表自动检查列。第 106 行以后补齐行内检查公式。",
            ),
            fill=AUTOMATIC_COLOR if row % 2 else None,
        )
        sheet.row_dimensions[row].height = 23
    sheet.freeze_panes = "B5"


def _rules_sheet(sheet, openpyxl) -> None:
    _structure_sheet(sheet, openpyxl, [27, 35, 49, 18, 52])
    _title(sheet, openpyxl, "默认规则与母版型号", "参考规则按项目覆盖。正式行引用母版时，将 A 列键填入器件型号字段。", 5)
    _write_row(sheet, openpyxl, 4, ("规则或键", "条目", "参考值/完整型号", "使用方式", "核对事项"),
               fill=HEADER_COLOR, header=True)
    for row, values in enumerate(DEFAULT_RULES, 5):
        _write_row(sheet, openpyxl, row, values, fill=INPUT_COLOR if row % 2 else None)
        sheet.cell(row, 1).number_format = "@"
        sheet.cell(row, 3).number_format = "@"
        sheet.row_dimensions[row].height = 25
    sheet.freeze_panes = "B5"


def generate(output: Path, *, include_examples: bool = True) -> None:
    """Create a workbook at a new path and refuse to replace existing files."""
    output = Path(output)
    if output.suffix.lower() != ".xlsx":
        raise ValueError("The output path must have an .xlsx extension.")
    openpyxl = require_openpyxl()
    book = openpyxl.Workbook()
    book.calculation.calcMode = "auto"
    try:
        start = book.active
        start.title = "开始填写"
        _start_sheet(start, openpyxl)
        for name, headers in BUSINESS_HEADERS.items():
            _business_sheet(book.create_sheet(name), openpyxl, headers, include_examples)
        _check_sheet(book.create_sheet("资料检查"), openpyxl)
        _rules_sheet(book.create_sheet("默认规则"), openpyxl)

        output.parent.mkdir(parents=True, exist_ok=True)
        destination = output.open("xb")
        try:
            with destination:
                book.save(destination)
        except BaseException:
            output.unlink(missing_ok=True)
            raise
    finally:
        book.close()


def main() -> int:
    configure_stdio()
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True, help="new .xlsx path for the intake workbook")
    parser.add_argument("--no-examples", action="store_true", help="leave all 12 business sheets empty")
    args = parser.parse_args()
    try:
        generate(args.output, include_examples=not args.no_examples)
    except (OSError, RuntimeError, ValueError) as exc:
        print(f"Intake template generation failed: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

