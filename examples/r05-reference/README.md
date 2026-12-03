# LINE01 工业 R05 参考标杆

本目录的九张 180 DPI 高清标杆 PNG 直接导出自脱敏后的工业 R05 自动模压示范工作站 EPLAN 2027 原生工程（`=EQ01+c01`，统一采用公开标准图框 `STANDARD_IEC_A4_LANDSCAPE.fn1`、脱敏项目名与 RFC 5737 文档网段 `192.0.2.0/24`），用于定义真实工业级出图密度、原厂 2D 宏、双梳配电、伺服束线、16 口工业交换机拓扑、集中 I/O、气缸阀岛、双通道急停 STO 与 57 件主控柜安装板（四列原生设备清单）的视觉标杆；同时保留可从空白种子离线复现的精简 17 页示范规格供自动化回归验证。

[17 页离线复现规格](../../templates/project-spec.r05-reference.json) · [8 张源页的 16 个功能块](../../templates/source-manifest.example.json) · [公开选型目录](../../catalog/verified-parts.json) · [复杂阀岛构建器](../r05-builder-example.cs)

## 按接线顺序读图（九张 R05 视觉标杆）

| 页 | 高清图与核查对象 |
| --- | --- |
| /2 | [设备走线总览](page-002.png)　完整多工位主模压产线平面走线图（18.07 m 转运地轨、200 mm 共用线槽、深红动力与蓝色光纤/以太网干线、路径节点）、缆长核算图例及右下角标准两列设备表。 |
| /10 | [三相总进线](page-010.png)　左侧高压警示框、总控柜 3P 塑壳断路器 `+c01-10QF1`、主进线端子 `+c01-10XT1` 与三相+N+PE 母线引出。 |
| /20 | [控制电源与 24 V 双梳](page-020.png)　`+c01-20QF1` 分相进线、紧凑型明纬 `20PS1` 配合左肘 `0V01` 梳与右 `24V01` 梳，7 路有效支路 + 1 路备用，均带 `BU / 1.5mm²` 斜杠线规与竖排去向说明。 |
| /50 | [伺服动力、抱闸和编码器](page-050.png)　全高分区汇川 `50SD1`（POWER / Servo Bus / Pulse IN / PROFINET / RS-232 / MOTOR / Encoder / Digital Out / STO）、抱闸继电器 `50KA1`、双束原生电缆 `-50W1/-50W2`、青色虚线现场区及航插线束核对框。 |
| /105 | [工业网络拓扑](page-105.png)　原厂西门子 16 口 `SCALANCE XCB016 SMART` 2D 面板宏居中 + 光纤收发器 `105FC1`，16 张工业粗框对端卡片分列两侧，零交叉嵌套走线并逐路标注跳线型号与长度。 |
| /150 | [集中 PLC I/O](page-150.png)　西门子 `6ES7288-2DT16-0AA0` 8 入 8 出集中接线，上方青色虚线框出柜门按钮/钥匙开关区，下方框出柜顶四色警报灯与带灯按钮区，逻辑与公共端一目了然。 |
| /200 | [气缸电磁阀与电缆](page-200.png)　接口继电器触点、柜内端子 `200XT1`、原生屏蔽电缆 `-200W1`、原生绿框 `+MC01` 位置盒包围现场定位气缸电磁阀及右侧配电说明框。 |
| /600 | [双通道急停与双路 STO](page-600.png)　紧凑型 `PILZ PNOZ X2.8P`（含内部 24 V 线圈图示）、双急停串联回路、右侧三组常开触点（`13–14`/`33–34` 双路 STO 及 `23–24` PLC 状态反馈）及安全说明框。 |
| /800 | [主控柜安装板及原生四列清单](page-800.png)　700×1650 mm 安装板（1:8 比例）7 层分区布局（总配电/PLC与网口扩展区/1-5轴伺服/6-10轴伺服/空开电源安全插座/继电器/端子排），57 件原厂 `RT=6` 2D 部件放置与右侧完整 57 行原生四列嵌入式设备清单逐项对应。 |

## 从空白基础工程复现

在已安装 EPLAN 2027 的授权工作站，从技能根运行下列 PowerShell 命令。将 `$case` 指向新的隔离目录。安装目录的 `runtime/local-bin/EplanApiLauncher.exe` 也可作为入口。程序将生成项目专用部件记录、详细外形、工程图框与嵌入式表单。

```powershell
$case = Join-Path $env:TEMP ("LINE01-" + [guid]::NewGuid().ToString('N'))
$exe = (Resolve-Path 'runtime/prebuilt/eplan2027/EplanApiLauncher.exe').Path
& $exe create-seed auto "$case/project" --from-eplan-base --empty-pages --project-name LINE01 --frame templates/frames/STANDARD_IEC_A4_LANDSCAPE.fn1 --apply-frame --forms templates/forms/STANDARD_PANEL_4COL.f18
$project = "$case/project/LINE01.elk"
python -B examples/r05-reference/prepare_reference.py $case --seed $project --launcher $exe
$plan = "$case/project-spec.r05-reference.json"
& $exe generate-pages $project $plan "$case/generation.json" --catalog catalog/verified-parts.json --macro-dir "$case/reference-assets"
& $exe verify-all $project "$case/verify" --plan $plan --delivery-mode design-review --expected-frame STANDARD_IEC_A4_LANDSCAPE
python -B scripts/check_source_coverage.py --source-manifest templates/source-manifest.example.json --inspect "$case/verify/inspect.json"
python -B examples/r05-reference/export_reference_previews.py "$case/verify" $plan "$case/previews" --dpi 180 --public-pdf "$case/LINE01-public.pdf"
```

准备脚本生成两份原创 DXF、各柜内部件的 RT=6 外形和 XB008 的 RT=1 窗宏。端子排按单端子节距及实际位数生成多个组合变体；交换机每个绘制端口均与原生回读锚点核对。导图脚本根据原生 PDF 书签定位页号，并用已保存的 PANP 边界、尺寸和项号逐项核对安装板。高清导图需要 PyMuPDF 和 Pillow。[原生 QA 与发布门禁](../../references/04-native-workflow-and-qa.md)

对外分享整本示例时使用 `LINE01-public.pdf`。EPLAN 会把本机工程目录写入原始 PDF 的 Info 和 XMP 两处 `ProjectId`。导图命令检查公开作者，并为分享副本改写这两处路径。原厂导出文件保留在 `verify` 目录，供本机复验。

## 本版实机验收

EPLAN 2027.0.3.27481 从零页种子生成全部 17 页（`usePlannedPanelMacros: false` + `macroFromArticle: true`，默认优先读取客户本机部件库 / Data Portal 原厂宏，缺失件自动回退增强程序化 2D 宏），关闭重开后读回 166 条原理图连接、15 根原生主电缆，`verify-all --delivery-mode design-review` 退出码 `0`（0 审计项、0 必需门禁失败）。/105 调用原厂 SCALANCE XB008 面板宏并验证 13/13 原理图页可点击跨页跳转（`jumpCoverage = 1.0`），/800 的 30 个详细安装件（含原厂 Block 宏与整排端子排 `8/1/1` 规范化）全部位于板内并与原生四列清单逐项相符，/805 的 HMI 与其清单相符。

源图功能覆盖 16/16（`coverageRatio = 1.0`），整本 PDF 视觉门禁 `qa_pdf_visual.py` 退出码 `0`（0 叠字、0 边距超限、0 居中偏移、0 轮廓穿字）。九张 180 DPI PNG 均经逐页目检并与原生工程导出一致。

## 原厂选型与复核

库存型号、尺寸见[验证目录](../../catalog/verified-parts.json)。二维轮廓按公开尺寸和功能特征独立绘制。实际装配需复核接插件与散热空间。编码器线束订货号须与所选电机配套。

- /50 的 SV660FS5R5I-FS 采用单相输入与 2P C16 保护。垂直轴投运前需核算短路保护和抱闸保持能力，依实物设计报警切断接触器、线圈浪涌抑制并试验。[汇川选型手册 A02，第 4 章](https://portal-file.inovance.com/owfile/ProdDoc/SC/PS00004276_PDF_EN/A02/SV660F%E7%B3%BB%E5%88%97%E4%BC%BA%E6%9C%8D%E9%80%89%E5%9E%8B%E6%89%8B%E5%86%8C-EN-A02.PDF#page=84) · [汇川硬件手册 B01，第 5 章](https://portal-file.inovance.com/owfile/ProdDoc/SC/PS00004388_PDF_CN/B01/SV660F%E7%B3%BB%E5%88%97%E4%BC%BA%E6%9C%8D%E7%A1%AC%E4%BB%B6%E6%89%8B%E5%86%8C-CN-B01.PDF)
- /600 的 S12–S34 用于手动复位，S11–S52 按原厂输入配置接桥。CN6:2 引出的 24VSTO 为两组干接点供电。STO01、STO02 各自返回同一驱动器的独立输入。整机需验证复位互锁和停止时间。[Pilz PNOZ X2.8P 操作手册，第 13–14 页](https://www.pilz.com/download/open/PNOZ_X2_8P_Operat_Manual_1004082-EN-17.pdf#page=13)

### 尺寸来源

- EA9XN5210 的外壳尺寸来自该订货号的产品规格。[施耐德电气 Pro-face 产品规格](https://www.proface.com/en/product/spec/EA9XN5210)
- SV660FS5R5I-FS 的示例外壳采用本系列 Size B 的安装尺寸，实际装配另核接插件净空。[汇川 SV660F 安装手册 A00，图 3-6](https://portal-file.inovance.com/owfile/ProdDoc/SC/PS00005065_PDF_EN/A00/SV660F%E7%B3%BB%E5%88%97%E4%BC%BA%E6%9C%8D%E5%AE%89%E8%A3%85%E6%89%8B%E5%86%8C-EN-A00.PDF#page=20)
- LGY410028 的四极独立接线位置与 LVS04202 的铜排尺寸来自 Linergy 原厂资料。铜排外形用于图面参考，安装时另计端子和导线弯曲余量。[四极配电块](https://www.se.com/uk/en/product/LGY410028/linergy-ds-screw-distribution-block-4p-100a-28-holes/) · [保护接地排](https://www.se.com/ie/en/product/LVS04202/bar-linergy-tb-with-20-jumpers-and-a-terminal-16-to-35mm%C2%B2-l200mm/)
