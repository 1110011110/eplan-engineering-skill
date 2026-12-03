# LINE01 工业 R05 参考工程

LINE01 示范模组压装工作站是虚构工程。柜内使用 `=LINE01+c01`，现场设备分布在示例位置，地址统一取自文档网段 `192.0.2.0/24`。九张 PNG 取自同一份 EPLAN 原生工程 PDF。图框标题栏、器件标识、跨页箭头和安装板清单均由 EPLAN 输出。

[17 页工程规格](../../templates/project-spec.r05-reference.json) · [8 张源页的 16 个功能块](../../templates/source-manifest.example.json) · [公开选型目录](../../catalog/verified-parts.json) · [复杂阀岛构建器](../r05-builder-example.cs)

## 按接线顺序读图

| 页 | 高清图与核查对象 |
| --- | --- |
| /2 | [设备走线总览](page-002.png)　上排从进线到控制器和交换机，下排定位维护、执行与远程节点。依据走线路径和卡片页号翻到实接回路。/1 提供同一虚构工站的机械布局。 |
| /10 | [三相总进线](page-010.png)　五线接口之后三相通过总断路器，N 与 PE 保持独立。/11 的四极分配块和接地排为 /12、/20、/30、/50 等页提供接线位置。 |
| /20 | [控制电源与 24 V 双梳](page-020.png)　交流 L、N 经两极保护，PE 直达电源。左侧 0 V、右侧受保护的 +24 V 分别送六个有效支路，另留一对备用端子。竖排去向与蓝线 1.5 mm² 可对照原生导线数据。 |
| /50 | [伺服动力、抱闸和编码器](page-050.png)　单相驱动和抱闸电源各自有进线保护，抱闸回路使用实际 IEC 触点。动力与抱闸、编码器分别成束；STO01 与 STO02 可回到 /600。/60 为输送变频器与三相电机。 |
| /105 | [八口工业网络](page-105.png)　SCALANCE XB008 居中，每侧四个节点。逐路对照物理 RJ45 端口、对端型号与地址、详页及原生八芯 3 m 成品电缆。/100 提供地址表、PLC 供电和独立设备接口。 |
| /150 | [集中 PLC I/O](page-150.png)　S7-200 SMART 与配套 EM DT16。查模块电源和公共端，再从 DI/DO 编号追到柜端子、按钮或具备供电、回线及信号线的三线传感器。 |
| /200 | [四路电磁阀与双芯电缆](page-200.png)　每路都有继电器线圈、常开触点、两个柜内出线端子和现场阀线圈。主、副电缆定义标出两芯；负端回到 0 V 母线。 |
| /600 | [双通道急停与两路 STO](page-600.png)　分别核对双常闭急停、原厂安全继电器输入与复位条件、13–14 和 33–34 安全输出。23–24 是第三组安全常开触点，在本例仅用于 PLC 状态反馈。 |
| /800 | [安装板及原生四列清单](page-800.png)　逐项核对柜内保护器件、驱动、电源、计算与通讯模块、继电器、端子和接地排。项号标在外形旁，层间使用 40×60 线槽，控制层右侧保留 I/O 扩展区。/805 给出 HMI 与三个操作件开孔。 |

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

EPLAN 2027.0.3.27481 从零页种子生成全部 17 页，关闭重开后读回 166 条原理图连接、15 根原生主电缆。/105 八张卡片均能在 PDF 中跳到所标详页，八根网线都接到预期的实物端口。/800 的 30 个详细安装件全部位于板内，与原生四列清单逐项相符，/805 的 HMI 与其清单相符。标杆关闭了旧版蓝框接口豁免。

原厂检查记录 0 Error、59 Warning、31 Hint。源图功能覆盖 16/16，整本 PDF 视觉检查通过。九张 180 DPI PNG 经逐页目检，与设计审查发布包内的 PDF 重新渲染结果逐字节一致。

## 原厂选型与复核

库存型号、尺寸见[验证目录](../../catalog/verified-parts.json)。二维轮廓按公开尺寸和功能特征独立绘制。实际装配需复核接插件与散热空间。编码器线束订货号须与所选电机配套。

- /50 的 SV660FS5R5I-FS 采用单相输入与 2P C16 保护。垂直轴投运前需核算短路保护和抱闸保持能力，依实物设计报警切断接触器、线圈浪涌抑制并试验。[汇川选型手册 A02，第 4 章](https://portal-file.inovance.com/owfile/ProdDoc/SC/PS00004276_PDF_EN/A02/SV660F%E7%B3%BB%E5%88%97%E4%BC%BA%E6%9C%8D%E9%80%89%E5%9E%8B%E6%89%8B%E5%86%8C-EN-A02.PDF#page=84) · [汇川硬件手册 B01，第 5 章](https://portal-file.inovance.com/owfile/ProdDoc/SC/PS00004388_PDF_CN/B01/SV660F%E7%B3%BB%E5%88%97%E4%BC%BA%E6%9C%8D%E7%A1%AC%E4%BB%B6%E6%89%8B%E5%86%8C-CN-B01.PDF)
- /600 的 S12–S34 用于手动复位，S11–S52 按原厂输入配置接桥。CN6:2 引出的 24VSTO 为两组干接点供电。STO01、STO02 各自返回同一驱动器的独立输入。整机需验证复位互锁和停止时间。[Pilz PNOZ X2.8P 操作手册，第 13–14 页](https://www.pilz.com/download/open/PNOZ_X2_8P_Operat_Manual_1004082-EN-17.pdf#page=13)

### 尺寸来源

- EA9XN5210 的外壳尺寸来自该订货号的产品规格。[施耐德电气 Pro-face 产品规格](https://www.proface.com/en/product/spec/EA9XN5210)
- SV660FS5R5I-FS 的示例外壳采用本系列 Size B 的安装尺寸，实际装配另核接插件净空。[汇川 SV660F 安装手册 A00，图 3-6](https://portal-file.inovance.com/owfile/ProdDoc/SC/PS00005065_PDF_EN/A00/SV660F%E7%B3%BB%E5%88%97%E4%BC%BA%E6%9C%8D%E5%AE%89%E8%A3%85%E6%89%8B%E5%86%8C-EN-A00.PDF#page=20)
- LGY410028 的四极独立接线位置与 LVS04202 的铜排尺寸来自 Linergy 原厂资料。铜排外形用于图面参考，安装时另计端子和导线弯曲余量。[四极配电块](https://www.se.com/uk/en/product/LGY410028/linergy-ds-screw-distribution-block-4p-100a-28-holes/) · [保护接地排](https://www.se.com/ie/en/product/LVS04202/bar-linergy-tb-with-20-jumpers-and-a-terminal-16-to-35mm%C2%B2-l200mm/)
