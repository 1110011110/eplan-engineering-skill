# EPLAN 原生工程生成、验收与发布

先明确交付档位（设计审图 `design-review`、局部修订或正式发布 `full-release`）。工程接口、连接与选型以项目资料为准；连接回读、原厂检查、PDF 视觉与跳转、重开与归档恢复分别留存同版实跑证据。

## 建立工作基线

- 明确目标 EPLAN 构建、许可、图框、配置版本、授权源工程与写入范围。在线操作定向约定实例，离线操作使用独立副本（`.elk` 与同名 `.edb` 成对处理），严禁直接编辑二进制库。手工复制工程须在同目录写 `eplan-working-copy.json`（`create-seed` 自动写入）。
- 冷启动建种子后重开核对封面与标题栏，清理旧模板示例信息；用 `project.titleBlock` 写入本工程字段（随包图框绑定 `10015` 公司、`10011` 描述、`10013` 图号、`10162` 校对、`10300` 总页数；基础模板 `IEC_bas001`/`IEC_bas003`/`GB_bas001` 封面表格 `F26_001` 含 `10000`–`10901[1]` 共 19 个可写字段，`editor`/`checkedBy` 分开维护）。文件名仍为 `IEC_bas003.elk` 时用 `create-seed IEC_bas003.elk <新目录> --project-name <实际项目名>` 修正身份。
- 首次适配新构建先 `OpenMode.ReadOnly`、`upgradeIfNeeded=false` 核对读图与导出。预检命令：

```powershell
python scripts/preflight_env.py --config "<本地配置.json>"
python scripts/inspect_intake.py --workbook "<项目输入.xlsx>" --strict
```

详见[制图标准](01-drawing-standards.md)、[输入表规范](02-excel-intake-schema.md)和[部件解析与同步](03-dataportal-sync.md)。

## 模式分流与源图清单

- **模式 A｜旧图重绘**：先用 `scripts/extract_legacy_pdf.py` 提取并核定 `source-manifest.json`，逐页登记源页、设备、回路、端点、目标页映射及拆合改号关系（缺证据项登记为阻塞项仍计入分母）。出图后运行：
  ```powershell
  python scripts/check_source_coverage.py --source-manifest source-manifest.json --inspect verify/inspect.json --output coverage.json
  ```
- **模式 B｜全新设计**：无正式 R01 且未定节奏时先请用户二选一（支持交互组件优先弹窗，纯文本给 1/2）：① **先核对 R01 再出图**；② **先出设计审图版图纸再核对**（未定电气参数、线长、订货号注 `待核`，正式 `full-release` 时闭合 R01 与采购对账）。

## 无旧工程冷启动、交付档位与硬性回执

### 无旧工程时从基础模板冷启动

先运行 `install-skill.ps1 -Clients all -RunSetup` 准备匹配 EPLAN 的 CLI。[安装与配置](06-config-and-sync.md)

1. `create-seed --from-eplan-base`（或可用 `.zw9`，旧版自动经临时副本升级并记 `baseUpgraded: true`）建空目录隔离工程，传 `--frame templates/frames/STANDARD_IEC_A4_LANDSCAPE.fn1 --apply-frame`、`--forms templates/forms/STANDARD_PANEL_4COL.f18` 及 `--author`/`--company`，重开核对图框、表单与标题栏。
2. 运行 `scripts/resolve_parts.py`：只读多级模糊查本机 `.alk`/`.adb`（多库传 `--parts-db`，未命中核对 `localFuzzyCandidates` 与 `warnings`，查断链 JPG）→ 查官方 Data Portal（`--check-2d`）。**若两处均无干净官方宏**，`resolve_parts.py` 返回退出码 `3`（`needs_user_decision`）、构造器抛出 `MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED`，**AI 必须停下询问用户**（供官方 `.ema`/换型号、明确授权查手册后纯矢量手绘并在 `resolve_parts.py` 传 `--user-approved-procedural` / 别名 `--allow-procedural-fallback`、在 `build-project-dsl` 传 `--allow-procedural-fallback`、或暂缓），**严禁静默降级手绘**。100% 闭合 `resolved-parts.json` 后用 `sync-articles` 或 `generate-pages` 绑定部件并核对 `/800` 第 4 列“类型号”。[部件解析](03-dataportal-sync.md)
3. 缺原厂交换机原理图宏且**经用户明确授权离线手绘**时，运行 `create-2d-macro --representation schematic --category switch` 生成 `RT=1` 面板宏并将 `switchPortAnchors` 填入 `AutoNetwork`。[宏与锚点](05-eplan-api-playbook.md)
4. 代表页原生回读与视觉验收均通过后扩展全套规划页。

### 设计审图与生产发布

两档均核对 `project-spec.json` 全部规划页（模式 A 追加 `--source-manifest source-manifest.json`）：

- `design-review`：交付原生封面（`TitlePage`）、目录（`TableOfContents`）、部件汇总（`PartsSumList`/BOM）、全部设计页、实装柜 `/800`（`PAN`、`PANP`、四列嵌入式清单，每柜覆盖率 `≥ 90%`）及可点击 PDF。`待核` 仅限未定电气参数、线长或订货号备注；严禁借“审图草稿”或“位置预留”跳过 `resolve_parts.py`、漏交报表、交空安装板或以 `G.Rectangle` 白框代实物。
- `full-release`：另按实有端子、电缆、PLC 生成配套报表，完成 `.zw1` 备份恢复、`.zw9` 新建重刷、BOM 与 R01 采购数量对账及静态发布核验。

~~~powershell
python scripts/release_gate.py --project project.elk --plan project-spec.json --launcher runtime/local-bin/EplanApiLauncher.exe --output-dir review --delivery-mode design-review --eplan-check eplan-check.json
python scripts/release_gate.py --project project.elk --plan project-spec.json --launcher runtime/local-bin/EplanApiLauncher.exe --output-dir delivery --delivery-mode full-release --workbook intake.xlsx --eplan-check eplan-check.json
~~~

- **如何提供 `--eplan-check eplan-check.json`（必填）**：在授权 EPLAN 宿主对同版工程执行原厂“检查项目（Check Project）”并导出消息报告（或由原厂 `Check` API / 消息管理 `XMsgActionExport` 导出后汇总），生成包含显式非负整数 `countsBySeverity.Error` 的 JSON（顶层或 `result` 内含 `{"countsBySeverity": {"Error": 0, "Warning": ...}, "messages": [...]}`）。`release_gate.py` 强制校验 `countsBySeverity.Error == 0` 且同步纳入交付归档证据；无 R01 工作簿时 `full-release` 可配合 `--bom-json` 或 `--allow-no-workbook` 完成 JSON BOM 对账。
- **安装板与标准符号红线**：安装板器件必用原生 `PANP` 与四列嵌入式 `ReportBlock`；严禁 `G.Rectangle`、`G.Line`、`G.Text` 假表或以“其余 XX 件详见汇总表”截断（`fakeGraphicPanelOrLegend` 拦截），超板按柜分板或建原生续页。断路器、接触器、继电器、电机、阀、按钮、灯、传感器必用原生 IEC 符号，空白 `Blackbox` 替代触发 `blackboxStandardDeviceAbuse`（电源/驱动/PLC/网络及在 `blackboxInterfaces` 声明至少 4 实连针的 `encoder-interface`/`multi-pin-interface` 除外）。
- **反早停闭环与硬性交付回执契约**：除显式决策门（缺宏询问、模式 B 二选一或关键需求缺失）外，回答用户追问、解决单步报错或完成代表页后必须立即续跑至 `release_gate.py` 退出码 `0` 与逐页 PNG 实查完成，严禁答完追问就中途收尾。最终回复必列 `release_gate.py` 与 `release-gate.json` 退出码（须为 `0`）、原生设计页数与连接数、各柜 `/800` `PANP` 数量与覆盖率、原厂 `Error` 计数、高密几何门禁、实查高清 PNG 页数及逐页复核结论/签核（纯文本环境附 `--redline-dir` JSON 坐标与原厂明细证据）。报错须回源修复重跑，严禁改名“审图草稿”或降档交差。

### 双引擎的输入和验收

对照[九张参考标杆图](../examples/r05-reference/README.md)，`v2.6.0` 起全链路通用构造器默认直接输出 R05 工业标杆视觉（`/2` 防重叠走线+汇总框、`/10` 下进线+警示框、`/20` 左 AC 空开+PSU+双序梳斜杠线规+右说明、`/50` 分区驱动+双束线+现场盒+线束核对、`/105` 原厂 `RT=1`+粗框卡、`/150` 双区 I/O+右电源针、`/200` 现场回路+右说明、`/600` 左中安全继电器+顶 24V+右竖 STO+说明、`/800` 原厂 `RT=6`+40×60 斜叉线槽+导轨+交错项号、`/805` 门板 DXF+装配说明）。出图前均可用 `scripts/check_blueprint.py` 做离线预检（同时支持 `project-blueprint.json` 与 `project-spec.json`），按需三选一：

1. **免 C# 蓝图总编排（`build-project-dsl`，通用/轻量及纯文本模型首选）**：[compile_r01_to_blueprint.py](../scripts/compile_r01_to_blueprint.py) 或[项目蓝图模板](../templates/project-blueprint.example.json)生成纯 JSON，运行 `EplanApiLauncher.exe build-project-dsl project-blueprint.json working.elk blueprint-report.json --resolved-parts resolved-parts.json --macro-dir macros_2d`（缺原厂宏且获用户明确授权时才允许追加 `--allow-procedural-fallback`），零 C# 5 样板一键调度全套构造器、自动星源平衡与标准报表。
2. **标准页规格批量生成（`generate-pages`）**：`compile_intake_to_spec.py --layout-mode auto` 编译 `project-spec.json`，运行 `generate-pages working.elk project-spec.json generation.json`（用 `--pages` 先验单页，替换已有页需 `replaceExisting`；默认生成前备份，`--macro-cache` 可复用偏移）。[工程规格示例](../templates/project-spec.example.json)
3. **定制 C# 5 构建器（`run-builder`）**：优先基于[通用构造器六页标杆](../examples/r05-constructor-builder.cs)调用 `EplanSchematicDsl`（见[构造器与积木](07-dsl-circuit-blocks.md)），底层微调对照[完整六页构建器](../examples/r05-full-reference-builder.cs) `R05FullReferenceBuilder`，运行 `run-builder BUILDER.cs working.elk report.json`。

### 原生几何与声明式自动布局

在种子页用 `probe-geometry` 实测有效绘图区 `drawingBounds`、栅格与符号引脚偏移：

~~~powershell
EplanApiLauncher.exe probe-geometry seed.elk geometry.json --page '=DEMO+c09/20' --library IEC_symbol --symbol FA2 --variant 0
python scripts/compile_intake_to_spec.py --workbook intake.xlsx --layout-mode auto --parts-overrides parts.local.json --output project-spec.json
~~~

各页设 `layoutMode: "auto"` 并填写真实设备、符号变体、完整引脚与拓扑（省略坐标和 `wireRoutes`），由生成器在实测区内布图并回读验通；图框装不下时按报告拆页。

| 页型 | 自动模式核心输入 |
| --- | --- |
| `powerPages` | `powerTopology`、`branches`（`returnTerminal`/`positiveTerminal` 或 `segment`），单页单源。[自动 24 V 示例](../templates/project-spec.example-auto-power.json) |
| `servoPages` | `harnesses`（每芯 `from`/`to`/芯号/端子）、`driveId`/`motorId`、双独立 `stoChannels`、`brakeFeeds`/`powerFeed`/`networkPorts`。 |
| `plcModulePages` | `points`（端子/方向/定义）、`plcTopology.routes`、`spare`/`spareEvidence`、`plcTopology.commonRails`。 |
| `networkPages` | 最多 16 链路、`macroPorts`、`switchPortAnchors`、跨柜统一 `trunkTag`（允许直连）。 |
| `panelPages` | 实测底板尺寸/比例、`RT=6` 实体尺寸、`rails`/`deviceGapMm`/`wireDucts`/`drawRails`/`reserves` 与四列清单。 |
| `acPowerPages`/`motorPages`/`fieldPages`/`safetyPages`/`operatorPages` | 实连端子、相线/N/PE、阀缆、`safetyEvidence` 与 `circuitTopology.routes`。 |
| `overviewPages`/`doorPages` | `/1` 机械 DXF、`/2` 走线、`/805` 柜门开孔 DXF 配准、`RT=6` 器件与四列清单。 |

先走单页闭环 `setup.ps1` → `compile_intake_to_spec.py` → `generate-pages --pages` → `verify-all` → `qa_pdf_visual.py`，确认连线数 `> 0` 且端点实通后再扩全套。关闭重开后以 `DMObjectsFinder.GetConnections` 独立回读连接、部件与报表。[API 实战手册](05-eplan-api-playbook.md)

### 五类标准页示范

复制[示例规格](../templates/project-spec.example.json)至隔离零页工作副本，设实际 A4 横向图框，优先经 `resolve_parts.py` 取得原厂 `.ema` 备妥 `local-macros/xb008-schematic.ema`（`RT=1` F 变体）及 RXG12BD/EM DT16/XB008 `RT=6` A 变体宏（仅在 `resolve_parts.py` 返回 `needs_user_decision` 且获用户明确授权后，方可离线生成自绘宏替代），依次执行并全部返回 `0`：

~~~powershell
EplanApiLauncher.exe generate-pages working.elk demo-spec.json generation.json
EplanApiLauncher.exe verify-all working.elk verification
python scripts/qa_pdf_visual.py verification/project.pdf --overrides demo-visual.json --workers auto --output visual.json
~~~

更换图框需按 PDF 左上角坐标重测内框更新[示范视觉配置](../templates/project-spec.example-visual.json)。

## 原生回读、五项反退化与独立视觉审图

`verify-all <project.elk> <out-dir>` 单次只读产出 `inspect.json`、`audit.json`、`probe-panel.json`、`project.pdf`、`verify-all.json`；`verify-panel-form` 回读嵌入式表单与 `20450`/`20011` 绑定。跨机复核原始安装板宏可用 `EPLAN_PANEL_MACRO_ROOTS`（分号分隔）重跑 `probe-panel`。

| 门禁 | 通过条件与核对点 |
| --- | --- |
| 主电缆与导线 | `zeroConn=0`、`dupMainCables=0`、`openBrkPins=0`、`singleSideTerms=0`、`missingPlannedCables=0`；`terminalRoleFailures` 核 `35003`（N）与 `35004`（PE/PEN）。 |
| 中断点、安全与网络 | `unpairedIP=0`、`topologyFailures=0`、`safetyCircuitFailures=0`、`malformedDeviceTags=0`（无 `+-`）；`20301` 双向成对、双路 STO 独立实连。 |
| 部件、布置与代表页 | 图面实显 `FUNC_ARTICLE_PARTNR[1]`（`20100[1]`），`MacroBox=0`、`openDevicePins=0`、`floatingFunctions=0`、`outOfFramePlacements=0`、`missingPageTitles=0`、`multiplePowerSuppliesPerPage=0`；核对 I/O 扩展区与四列清单；原厂检查 JSON 含 `countsBySeverity.Error = 0`。 |

**五项反退化硬门禁**（对应[默认规则](../rules/default-drawing-rules.json) `antiDegradationGates`）：① `/10–/799` 禁 `PageType=Graphics` 与 `render-dxf` 死图；② 禁 3 元件样页顶替真实规划/源图回路；③ 零连线悬空端子为 `0`，各实装柜 `/800` `PAN/PANP` 覆盖率 `≥ 90%`（禁 2–3 件空壳板）；④ 代表页通过后扩展至 100% 规划与源图页；⑤ 原厂 `Error=0`、高密几何门禁、交互 `/Widget` `GoTo` 双向跳转与高清 PNG 逐页复核同版留存。

### 独立视觉审图闭环

1. 重开最终工程，以 `Export.DegreeOfColor.Color`、`SimplifiedJump=true`、`GenerateDevicePages=false`、`LinkToEvaluationDescription=true`、`LinkToFuncDescription=true`（`finally` 恢复宿主方案）导出正式 PDF。运行 `qa_pdf_visual.py --render-dir <png目录> --redline-dir <红框目录> --workers auto --output visual.json`（按实际 PDF 页序传 `--schematic-pages`/`--reference-pages`/`--panel-pages`/`--jump-pages`/`--dense-pages`），检查 `|dX| ≤ 8 mm`、`|dY| ≤ 10 mm`、边距 `≥ 8/6 mm`、`leftClip=0`、`overlaps=0`、`paths_width_gt_0.8pt=0`。
2. 切换独立审图视角，逐页核验高清 PNG 与独立回读（含封面、目录与 BOM，对照[逐页八问](00-engineering-mindset.md)）。重点查三相/多相跨页参考叠字、继电器触点映像堆叠、端子排偏位、空框断图；安装板逐件读取图上项号 `20450` 对齐四列清单行号并反查设备位号。纯文本环境必须用 `--redline-dir`，按 `visual.json` `redlineArtifacts.issues[].boundsMm` 毫米坐标、`repairHints` 和同版原厂审图明细逐页定位原生对象并记录审阅方式。
3. 缺陷一律改回规格或构建器源码，重生成关联页与报表、重开重导同版图纸并重跑门禁，直至原厂 Error、门禁错误与可见缺陷全部归零后再交付。

## 全套原生报表、打包与恢复发布

在授权独占副本运行 `build-reports`（或在 `build-project-dsl`/C# 构建器调用 `EplanSchematicDsl.EnsureStandardReports`，自动择优表格、归入 `/900+` 并将 `TitlePage` 置第 1 页、压轴刷新 `TableOfContents`）：

~~~powershell
EplanApiLauncher.exe build-reports working.elk release --plan project-spec.json --forms F10_001.f10,F14_001.f14,F18_001.f18 --export-pdf --backup-zw1 --base-zw9 --verify-restore --verify-base
python scripts/package_release.py --release-dir release --output-zip release.zip
python scripts/inspect_release.py --release-dir release --manifest "<清单.json>" --archive release.zip --delivery-mode full-release
~~~

- **14 类原生发布基线**：`TitlePage`（封面）、`TableOfContents`（目录）、`PartsSumList`（部件汇总）、`TerminalLineupDiagram`（端子排接线图）、`TerminalConnectiondiagram`（端子连接图）、`TerminalStripOverview`（端子排总览）、`InterconnectDiagram`（电缆连接图）、`CableOverview`（电缆总览）、`PlugConnectionDiagram`（插头连接图）、`PLCDiagram`（PLC 点位图表）、`PLCCardOverview`（PLC 卡总览）、`StructIdentifierOverview`（结构标识总览）、`ConnectionList`（连接清单）、`PanelLayoutCaption`（独立器件布局清单 `F18_001`）。
- **打包与恢复**：`package_release.py` 遇 `.lck` 阻断，保留 `.flk`/`.slk`/`.xlk` 并支持 `SOURCE_DATE_EPOCH` 确定性归档；发布前须在不同新目录分别恢复 `.zw1`、由 `.zw9` 新建重刷报表并重开回读比对快照，用 `inspect_release.py` 核对 SHA256 清单与 QA 证据。[打包脚本](../scripts/package_release.py) · [发布核验](../scripts/inspect_release.py)

## 评估 asckye/eplan-mcp

针对 v0.6.0 与 main `038aba3755ddffe68e5d3ea40761b2cf7afea38e`：[适配器源码](https://github.com/asckye/eplan-mcp/tree/038aba3755ddffe68e5d3ea40761b2cf7afea38e/src/EplanMcp.Bridge.Eplan/Adapters) 中 `EplanDrawingReader`、`EplanMacroInserter`、`EplanDeviceSymbolPlacement.Plc`、`EplanConnectionCreator`、`EplanReportCreator`/`EplanReportUpdater` 可按需复用。但 `eplan_api_try` 存在 `major != 2026` 门槛（[版本代码](https://github.com/asckye/eplan-mcp/blob/038aba3755ddffe68e5d3ea40761b2cf7afea38e/src/EplanMcp.Host/Bridge/EplanVersions.cs) · [API 门槛](https://github.com/asckye/eplan-mcp/blob/v0.6.0/src/EplanMcp.Bridge.Core/Operations/ApiTryPlanOperation.cs) · [v0.6.0](https://github.com/asckye/eplan-mcp/releases/tag/v0.6.0)），其部件 XML 导入不涵盖精确变体/试还原/全库回读（[导入实现](https://github.com/asckye/eplan-mcp/blob/038aba3755ddffe68e5d3ea40761b2cf7afea38e/src/EplanMcp.Bridge.Core/Operations/PartImportExecuteOperation.cs)），须沿用[部件库同步流程](03-dataportal-sync.md)并在目标 2027 副本实测后引入。
