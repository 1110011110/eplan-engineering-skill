# 符号针脚与无型号器件初选

## 从回路功能找到符号

画回路时先按动作选符号，再按导线从哪一侧接入选变体。以下命令可在技能根目录离线运行。过滤值忽略大小写，库名与符号名可组合使用。[符号针脚速查表](../catalog/symbol-pin-cheatsheet.json)

~~~powershell
python -B scripts/query_catalog.py --symbol-cheatsheet --symbol FA2 --library IEC_symbol
python -B scripts/query_catalog.py --symbol-cheatsheet --symbol BPIN
~~~

在 `symbols` 中读取已有变体。若结果只出现在 `unresolvedMentions`（如插座 `XU`），查看记录所引证据及待测项，在目标库确认变体后再放置。

| 绘图决策 | 怎样使用查询结果 |
| --- | --- |
| 选标准器件与接点 | 看 `dslHelper`、`defaultPins` 和 `pinCount`。例如三线传感器的 DSL 默认针序是 `1, 4, 3`，对应的供电、信号和回线需与项目器件针表逐一核对。空数组表示没有列出固定针名，针数未知时看 `pinCount` 的空值。 |
| 选进线方向 | 逐项读 `recommendedVariants`。例如 `BPIN` 变体 1 的箭头向上，导线从下方接入。`pinDirections` 以变体号为键。`directionOrder=nativeIndex` 按原生接点排序，`openSides` 只列拐角、三通等符号的开放侧。 |
| 接保护地、放端子 | `X2_PE` 用于 PE，普通直通端子用 `X2_NB`。中性端子按已核准的 N 端子功能定义放置。端子排代号、端子编号与符号上的接点序号分别记录。 |
| 放定义线或设备框 | `CABDL` 的起终点定义电缆穿线位置，`DC` 的两个角定义框范围。设备接点取自所接器件的针表。 |

看到 `pinOffsetsMm: null` 或 `probeRequired: true` 时，可以先选符号和布局。精确布线使用目标工程、库和变体的探针结果，换库或变体后重测。在获准使用 EPLAN 的隔离工程副本上，运行该变体的 `probeCommand`。下例测量双极断路器的变体 0。[几何探针与原生验收](04-native-workflow-and-qa.md)

~~~powershell
EplanApiLauncher.exe probe-geometry seed.elk fa2-v0.json --library IEC_symbol --symbol FA2 --variant 0
~~~

在报告 `result.symbolVariant` 核对库、符号和变体，读取 `pinOffsets` 中各原生 `index`、`direction` 与 `offset.x/y`。用插入点及实际放置变换计算页内端点，生成代表页后回读连接两端的设备与接点号。标签偏移、实例的绝对位置和断路器极距各有自己的用途，不能补成一组针脚坐标。

## 从负载条件选公版初选件

只有功能需求时，先查 `--starter-bom`，按 `selectionCondition` 对照项目已知条件。每条 `items` 都关联一条 `verifiedPart`，含精确订货号、宽高深（mm）、宏类别、针脚和资料出处。`pins` 为空或只列少量端点时，从原厂资料补核实际接点。[Starter BOM](../catalog/starter-bom.json) · [公版器件目录](../catalog/verified-parts.json)

~~~powershell
python -B scripts/query_catalog.py --starter-bom --role power-supply-24v
python -B scripts/query_catalog.py --starter-bom --role ethernet-switch
python -B scripts/query_catalog.py --starter-bom --role cable-control-shielded
~~~

1. **原理图。** 例如项目核算后选用 120 W 档 24 V 电源，可在审图版绑定 `MW.NDR-120-24`，按公版针表绘出 `L`、`N`、`FG`、`+V`、`-V` 的实际去向。在功能说明、R01 与待核清单标记 **待核（公版初选）**，记录负载、待确认参数和受影响位号。安全继电器还须按批准的安全功能和该变体的原厂针表核定通道、复位与反馈。
2. **安装板。** 将 `catalogKey` 作为初选部件号，尺寸取 `verifiedPart.dimensionsMm`。以交换机 `SIE.6GK5008-0BA10-1AB2` 为例，外形为 45 × 100 × 87 mm，目录对安装板表示 6 有单独证据。先经 `resolve_parts.py` 按所选部件和变体检索本机库与官方 Data Portal 详细 `.ema`，检查其中的 `MacroFuncType="6"`。`macroProfile.category` 供选择宏类别，`verified2d` 的具体证据见原记录。**仅在 `resolve_parts.py` 返回 `needs_user_decision` 且获用户明确授权后执行**离线自绘：按已核实的外形和端口特征生成详细宏，重开验证比例、包围盒和锚点。[详细宏制作与核查](05-eplan-api-playbook.md)
3. **工程回读。** 在授权工程副本规格中写入实际设备、`partNumber` 和 `orderNumber`，在放置项指定核验后的 `panelMacroPath`，或用 `macroFromArticle` 引用部件宏。执行下列同步并检查 `changes`、`unresolved`、`readbackErrors`。生成安装板后，在 `/800` 回读该器件的原生 `PANP`、所用 RT=6 变体和四列清单。宏尚未核准时继续已知回路，将安装板缺口与位号一并记录。
4. **电缆与发版。** `cableReferences` 提供屏蔽控制缆、动力缆等参考规格。按载流量、压降、敷设、屏蔽和端接核定截面及长度，在原生 `CABDL` 上填型号、芯数与长度。进入 `full-release` 前，按每项 `replaceNote` 将初选件替换为客户实采料号或确认同号，复核变体、针表、附件、宏和安装空间，再对账 R01、图纸与 BOM。[输入资料与采购对账](02-excel-intake-schema.md)

~~~powershell
EplanApiLauncher.exe sync-articles working.elk article-report.json --spec project-spec.json --catalog catalog/verified-parts.json --macro-dir local-macros
~~~
