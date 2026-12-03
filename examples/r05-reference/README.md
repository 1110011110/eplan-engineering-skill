# LINE01 工业 R05 参考工程

LINE01 示范模组压装工作站是虚构工程。柜内使用 `=LINE01+c01`，现场设备分布在示例位置，地址统一取自文档网段 `192.0.2.0/24`。九张 PNG 取自同一份 EPLAN 原生工程 PDF。图框标题栏、器件标识、跨页箭头和安装板清单均由 EPLAN 输出。

[17 页工程规格](../../templates/project-spec.r05-reference.json) · [8 张源页的 16 个功能块](../../templates/source-manifest.example.json) · [公开选型目录](../../catalog/verified-parts.json) · [复杂阀岛构建器](../r05-builder-example.cs)

## 按接线顺序读图

| 页 | 高清图与核查对象 |
| --- | --- |
| /2 | [设备走线总览](page-002.png)　完整产线平面走线图（双轨拖链、200 mm 共用线槽、深红动力与蓝色 PROFINET 干线、路径节点）、走线图例与缆长核算，以及右下角标准两列设备表。/1 提供同一虚构工站的机械布局。 |
| /10 | [三相总进线](page-010.png)　左侧高压警示框、结构化五线接口 `+e01-10XS1`、真实三极 `IEC_symbol:Q_3LI` 塑壳断路器、独立 N/PE 及右侧厚黑框进线说明。/11 的四极分配块和接地排为 /12、/20、/30、/50 等页提供接线位置。 |
| /20 | [控制电源与 24 V 双梳](page-020.png)　紧凑型 `20PS1` 配合左肘 0 V 梳与右侧受保护 +24 V 梳，12 路有效支路均带 `BU / 1.5mm²` 斜杠线规标注与竖排去向说明，另留一对备用端子。 |
| /50 | [伺服动力、抱闸和编码器](page-050.png)　分区驱动器 `50SD1`（POWER / CN1 / PROFINET / STO / MOTOR / Encoder）、独立抱闸电源与 IEC 触点、双束原生电缆、青色虚线现场区（含内置抱闸与编码器图示）及成品航插核对框。/60 为输送变频器与三相电机。 |
| /105 | [八口工业网络](page-105.png)　默认优先调用客户部件库原厂 `SCALANCE XB008` `RT=1` 实物面板宏居中（无库裸机自动回退程序化 2D 宏），八张工业粗框对端卡片分列两侧，零交叉嵌套走线并逐路标注 `-105W1..8`、`ETH` 与成品跳线说明。/100 提供地址表与 PLC 供电。 |
| /150 | [集中 PLC I/O](page-150.png)　S7-200 SMART 与配套 EM DT16。查模块电源和公共端，下方青色虚线分别框出柜门按钮与三线 PNP 传感器现场区，直落接线零交叉并附右侧接线说明框。 |
| /200 | [四路电磁阀与双芯电缆](page-200.png)　继电器线圈、常开触点、原生 `CABDL` 双芯电缆、原生绿框 `+f02` 位置盒包围现场四路电磁阀、底部 `200XT1` 公共 0 V 母线及右侧阀岛说明框。 |
| /600 | [双通道急停与两路 STO](page-600.png)　紧凑型 `PILZ PNOZ X2.8P`（含内部 24 V 线圈图示）、双常闭急停与手动复位，右侧三组真实 IEC 常开触点（`13–14`、`33–34` 双路 STO 及 `23–24` PLC 急停反馈）及安全说明框。 |
| /800 | [安装板及原生四列清单](page-800.png)　默认优先加载客户部件库原厂 `RT=6` 2D 宏（缺失时自动回退 14 类增强程序化细节宏），配蓝色分区标题、层间 40×60 线槽、`I/O 扩展预留区` 及逐项对应的 30 行原生四列嵌入式清单。/805 给出 HMI 与三个操作件开孔。 |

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
