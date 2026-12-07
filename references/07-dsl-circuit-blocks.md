# 原生回路积木、通用构造器与 A4 布局助手

在 C# 5 构建器中引用 `EplanEngineering.Runtime.EplanSchematicDsl`。先用 `probe-geometry` 核实图框、符号与引脚偏移；在单事务内调用，遇缺针、方向不合或空间不足时回滚修正。[原生构建与回读](04-native-workflow-and-qa.md)

## 六种局部回路积木与三个布局助手

六个积木接受多线 `Page` 与强类型配置并返回 `CircuitBlockResult`（`Functions`/`Terminals`/`Cables`/`Interruptions`/`Ports`），常规器件均用原生 IEC 符号（[完整回路原则](00-engineering-mindset.md)）：

| 方法与配置 | 核心输入 | 回路追踪与硬规则 |
| --- | --- | --- |
| `AddPower24VComb` / `Power24VCombConfig` | `BottomLeft`/`TopRight`、交流馈线与保护（默认 `AcBreakerPins`/`DcBreakerPins` 1/2, 3/4, 5/6）、`PowerCombBranch`（含备用） | AC 中断点→断路器→电源（PE 旁路）→左 0 V 梳 + 右经保护 24 V 梳，CDPNG 标注线号与斜杠线规，右栏工程说明。 |
| `AddSensor3WireLoop` / `Sensor3WireLoopConfig` | PNP/NPN、`DevicePins`/`TerminalNumbers`/`NativePinIndices`（正/OUT/0V）、可选 `FieldCableConfig` | 供电、OUT、0 V 经柜底端子直达同名跨页端点。 |
| `AddButtonDiLoop` / `ButtonDiLoopConfig` | NO/NC、`ActuatedContact`（选择/门开关）或 `EmergencyStopAuxiliary` | 公共 +24 V → 供电端子 → 触点 → 信号端子 → DI 中断点。 |
| `AddValveDoLoop` / `ValveDoLoopConfig` | 高侧/低侧、两芯电缆、可选 `Relay` 中继与同位号触点 | 直驱过双端子与主副 `CABDL` 到 Y1；中继分开追 PLC→线圈与触点→阀。 |
| `AddSafetyDualChannelBlock` / `SafetyDualChannelConfig` | 继电器电源、双通道触点/OSSD（`LightCurtain`）、`AdditionalStops`、`FeedbackContacts`、`StoTargets`（默认 2） | 双路测试输出/OSSD、EDM/复位链、右侧双独立安全输出到 STO 与说明框。 |
| `AddMotorStarterColumn` / `MotorStarterColumnConfig` | `Incoming`/`Terminals`/`Cores`（4 项末位 PE）、6 针 `BreakerPins`/`MainContactPins`、`CoilCommand`/`CoilReturn` | FA3→三极接触器→端子→四芯 `CABDL`→M3_1，第 4 芯 PE 直达电机，线圈与主触点同位号。 |

- **布局助手**：`AutoColumns(left, right, count, gridMm, minPitchMm, maxPitchMm, marginMm)`（默认栅格 4 mm、列距 20–48 mm、边距 8 mm，超限抛 `ArgumentException`）；`ShouldRotateLabel90(pitchMm, labelChars, thresholdMm)`（默认阈值 28 mm，返回 `Rotate90` 与相对偏移）；`SelectOptimalPanelScale(plateWidthMm, plateHeightMm, frameWidthMm, frameHeightMm, legendPaperWidthMm, leftLabelPaperMm, marginPaperMm)`（依 1/2/4/5/6/8/10/12/15/20 择优并返回模型坐标原点与清单位置）。
- **多缆芯号恢复**：多根现场缆可共用 `EplanApiToolkit.CableCoreMap`，连接重生成后调 `Reapply(project)` 恢复芯号。[原生电缆与束线](05-eplan-api-playbook.md) · [安装板规则](01-drawing-standards.md)

## 最小可编译 C# 5 示例

```csharp
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using EplanEngineering.Runtime;
using D = EplanEngineering.Runtime.EplanSchematicDsl;

public static class CircuitExample
{
    public static EplanApiToolkit.CableCoreMap Draw(Page powerPage, Page valvePage)
    {
        const string cabinet = "=DEMO+C1-";
        D.AddPower24VComb(powerPage, new D.Power24VCombConfig {
            BottomLeft = new PointD(16, 24), TopRight = new PointD(360, 240),
            SupplyTag = cabinet + "20PS1", AcBreakerTag = cabinet + "20QF1",
            DcBreakerTag = cabinet + "20QF2", StripTag = cabinet + "20XT1",
            AcNetworks = new[] { "1L1", "N" }, AcSupplyPins = new[] { "L", "N" },
            EarthNetwork = "PE", EarthPin = "PE", ReturnPin = "-V", PositivePin = "+V",
            PinEvidence = "示例针表 L/N/PE/-V/+V", Note = "阀组分配",
            Branches = new[] {
                new D.PowerCombBranch { Number = 1, ReturnTerminal = "1", PositiveTerminal = "2", Destination = "阀组" },
                new D.PowerCombBranch { Number = 2, ReturnTerminal = "3", PositiveTerminal = "4", Spare = true }
            }
        });
        var cable = new D.FieldCableConfig { Tag = cabinet + "200W1", Type = "2 x 0.5 mm²",
            WireCount = 2, CoreIds = new[] { "1", "2" } };
        D.AddValveDoLoop(valvePage, new D.ValveDoLoopConfig {
            Origin = new PointD(144, 136), DeviceTag = "=DEMO+F1-200YV1", Description = "夹具夹紧阀",
            DevicePins = new[] { "1", "2" }, StripTag = cabinet + "200XT1",
            TerminalNumbers = new[] { "11", "12" }, Cable = cable,
            OutputSide = D.FieldOutputSide.HighSide, DoNet = "Clamp_DO", CommonNet = "0V0101"
        });
        return cable.CoreMap;
    }
}
```

```csharp
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using D = EplanEngineering.Runtime.EplanSchematicDsl;

public static class FieldAndDriveExample
{
    public static void Draw(Page sensor, Page button, Page safety, Page motor,
        D.SafetyDualChannelConfig reviewedSafety, D.MotorStarterColumnConfig reviewedStarter)
    {
        D.AddSensor3WireLoop(sensor, new D.Sensor3WireLoopConfig {
            Origin = new PointD(132, 128), DeviceTag = "=DEMO+F1-210B1", Description = "夹具松开到位",
            StripTag = "=DEMO+C1-210XT1", Output = D.SensorOutput.Npn,
            DevicePins = new[] { "1", "4", "3" }, NativePinIndices = new[] { 0, 1, 2 },
            TerminalNumbers = new[] { "1", "2", "3" }, PinEvidence = "示例针表及符号探测记录",
            PositiveNet = "24V0201", DiNet = "ClampOpen_DI", ZeroNet = "0V0201"
        });
        D.AddButtonDiLoop(button, new D.ButtonDiLoopConfig {
            Origin = new PointD(168, 124), DeviceTag = "=DEMO+D1-700SB1", Description = "循环启动",
            StripTag = "=DEMO+C1-700XT1", DevicePins = new[] { "13", "14" },
            TerminalNumbers = new[] { "1", "2" }, Contact = D.ButtonDiContact.PushButton,
            PositiveNet = "24V0202", DiNet = "Start_DI"
        });
        D.AddSafetyDualChannelBlock(safety, reviewedSafety);
        D.AddMotorStarterColumn(motor, reviewedStarter);
    }
}
```

## v2.4.0 品牌无关通用工程构造器

面向上层“换品牌、换外形、换针脚与页数不改构造器”的声明式建图；六页端到端示例见[通用构造器六页标杆](../examples/r05-constructor-builder.cs)（184 行无手工坐标样板）。

| 构造器族 | 方法与配置 | 核心能力与品牌无关自适应 |
| --- | --- | --- |
| 交流进线与驱动 | `AddMainAcInlet` / `MainAcInletConfig` / `MainAcSpdConfig`（`AcInletSystem`：`SinglePhaseThreeWire`、`ThreePhaseFiveWire`）；`AddAcFeederComb` / `BuildAcFeederPages` / `PlanAcFeederPagination` / `AcFeederCombConfig`；`AddVfdDrivePage` / `VfdDriveConfig` / `VfdBrakeResistorConfig` / `VfdControlPin` / `DriveNetworkPort`；`AddServoDrivePage` / `ServoDriveConfig` / `ServoBrakeConfig` / `ServoEncoderConfig` / `ServoStoConfig`；`AddReversingStarterColumn`、`AddStarDeltaStarter`；`BuildDrivePages` / `PlanDrivePagination` / `DriveBatchConfig` / `DriveBatchEntry` | 下进线+高压警示框、可选浪涌保护、分路馈电梳自动分页；变频（`R/S/T`→`U/V/W/PE`、制动、DI/DO/AI/AO、网口）、分区伺服（主/控电、抱闸、编码器、双路 STO、双束线）、正反转、星-三角混合自动分页。 |
| PLC 自动分页与模拟量 | `BuildPlcPages` / `PlanPlcPagination` / `PlcStationConfig`；`AddAnalogChannelLoop` / `AnalogChannelConfig`（`AnalogSignalKind`：`TwoWire4To20mA`、`FourWire4To20mA`、`Voltage0To10V`、`RtdPt100ThreeWire`、`AnalogOutput4To20mA`） | 任意 DI/DO 自动分页、原生 `PLCC`/`PLCCP` 上下双区虚线盒与右侧电源针；五种模拟量带 `LIYCY` 屏蔽缆、框外单端 `PinPotentialType.SH` 屏蔽端子与默认 `INT` 类型。 |
| 交换机拓扑与收尾 | `AddEthernetSwitchTopology` / `PlanSwitchTopologyLayout` / `SwitchTopologyConfig`（`SwitchPortDistribution`：`Bilateral`、`LeftOnly`、`RightOnly`；供电方向 `Down`/`Up`/`Left`/`Right`）；`AddCableWithCores` / `ApplyPendingCableCrossings`；`FinalizeTerminalStrip`、`AddFieldLocationBox`、`FinishProject` / `FinishProjectOptions` | 实测 `RT=1` 宏端口自动适配双侧（如 8/16 口）与单侧窄高交换机、粗框对端卡片与 `20301` 双向引用；按工程链接路径延迟重贴电缆芯号、锁 `PE`/`N`/`SH` 端子、一键完成星源平衡与线号规范化。 |
| 流式安装板 | `BuildCabinetPanels` / `BuildCabinetPanelPage` / `PlanPanelFlowRows` / `CabinetPanelOptions` | 自动扫描各柜主功能与端子，按功能分排（含 `VF`/`INV` 动力行、PLC/通信+扩展预留区），**流式与落板双阶段动态抬高行距**避让 40×60 斜叉线槽与高大变频/窄高交换机，超板自动续页 `/801`+，高密交错编 `20450` 项号并嵌入四列清单。 |

## v2.5.0 全链路通用构造器与免 C# 蓝图总编排

补齐 `/1`–`/999` 全部页段并新增免 C# 声明式蓝图命令 `build-project-dsl`：

| 构造器族 | 方法与配置 | 页段与硬不变量 |
| --- | --- | --- |
| 星源平衡与回填 | `AutoBalanceInterruptionStars` / `PlanInterruptionStarSelection` / `MarkPreferredStarSource` / `ClearPreferredStarSources` / `InterruptionBalanceOptions` / `InterruptionBalanceReport`；`HydrateFromResolvedParts` / `HydrateFromRecords` / `ParseResolvedPartsJson` / `HydrateOptions` / `HydrateReport` | `FinishProject` 自动扫描中断点：1 端报未配对（`InterruptionBalanceOptions.ThrowOnUnpaired` 阻断）、2 端强制点对点、≥ 3 端按页段优先级（`10..49` > `600..699` > `100..199`）选唯一星源；一行回填 `resolved-parts.json` 型号、毫米尺寸与干净宏。 |
| 现场机构、安全与柜门 | `BuildFieldMechanismPages` / `PlanFieldMechanismPagination` / `FieldMechanismBatchConfig` / `FieldMechanismEntry` / `FieldMechanismKind`（`DoubleCoilCylinder`、`SingleCoilValve`、`SensorCluster`、`HeaterZone`） / `DoubleCoilCylinderConfig` / `SingleCoilValveMechanismConfig` / `SensorFeedbackEntry` / `SensorClusterConfig` / `HeaterZoneConfig`；`BuildSafetyPages` / `PlanSafetyPagination` / `SafetySystemConfig` / `SafetyControllerKind`（`SafetyRelay`、`SafetyPlcModule`） / `SafetyEmergencyStopSpec` / `SafetyDoorSpec` / `SafetyLightCurtainSpec` / `SafetyEdmContactSpec` / `SafetyOutputZoneSpec` / `SafetyPlcChannelSpec`；`BuildOperatorAndDoorPages` / `PlanDoorFrontLayout` / `OperatorDoorConfig` / `OperatorDoorDeviceSpec` / `OperatorDeviceKind`（`HmiPanel`、`StackLight`、`PushButtonNO`、`PushButtonNC`、`IlluminatedButton`、`SelectorSwitch`、`EmergencyStop`、`PilotLamp`、`PanelMeter`） / `DoorCutoutShape`（`Circular`、`Rectangular`、`None`） | `/200–/599` 双线圈气缸缩回设 `IsMainFunction = false` 严格单 BOM 计数；`/600–/699` 严格双通道 `CH1 != CH2`（独立针/OSSD/STO、禁 PE 借道）；`/700–/749` 与 `/805` 一表双出（原理图+原生 `DocumentType.PanelLayout` 门板开孔与装配说明）。 |
| 多 24V、辅电与束线 | `BuildPower24VPages` / `ValidatePower24VTreeConfig` / `FormatThreeLevelDcNet` / `Power24VTreeConfig` / `Power24VSupplyUnitConfig` / `Power24VSubDistributionSpec` / `Power24VSubBranchSpec`；`AddCabinetUtilityPage` / `BuildCabinetUtilityPages` / `ValidateCabinetUtilityConfig` / `CabinetUtilityConfig` / `CabinetUtilityBatchConfig`；`AddMultiPinHarness` / `BuildMultiPinHarnessPages` / `ValidateMultiPinHarnessConfig` / `FormatHarnessStrandDesignation` / `MultiPinHarnessConfig` / `MultiPinHarnessBatchConfig` / `HarnessStrandSpec` | `/20–/49` 一页一 24V 电源与三级编号；`/15` 辅助电源强制 PE 旁路全部断路器/变压器；`/220+` 多芯预制束线用原生 `StrandConnector (19072)` 与可选 `MultiPinHarnessConfig.ShieldEarthNet`。 |
| 机架、骨干、总览与报表 | `BuildPlcRackHardwarePages` / `PlanPlcRackPages` / `PlcRackHardwareConfig` / `PlcRackStationSpec` / `RackSlotSpec` / `RackBaseUnitKind`（`None`、`LightNewPotentialGroup`、`DarkBridgedPotential`）；`BuildMultiCabinetNetworkPages` / `MultiCabinetNetworkConfig` / `CabinetSwitchPageSpec` / `CrossCabinetTrunkSpec` / `FiberConverterSpec` / `BackboneMedium`（`CopperEthernet`、`SingleModeWdmFiber`、`MultiModeFiber`）；`BuildOverviewAndRoutingPages` / `OverviewAndRoutingConfig` / `OverviewBlockSpec` / `RoutingSegmentSpec`；`EnsureStandardReports` / `PlanRequiredReports` / `PlanReportFormSpecs` / `ResolveBestFormFile` / `GetReportFormExtension` / `StandardReportsConfig` / `ReportFormSpec` / `StandardReportsResult` | `/100–/104` `DocumentType.Overview` 机架与浅/深底座电位组及扩展位（`PlcRackStationSpec.IncludeExpansionReserveSlot`）；`/105–/149` 铜缆/单模波分光骨干；`/1` DXF（`OverviewAndRoutingConfig.MechanicalDxfPath`）与 `/2` 走线总览；`/900+` 按交付档位出表并强制压轴刷新 `DocumentType.TableOfContents`（`StandardReportsConfig.RefreshTableOfContentsLast = true`）。 |
| 专项扩展与自动表格 | `BuildFieldLoopPages` / `PlanFieldLoopPagination` / `FieldLoopBatchConfig`；`BuildHeatingZonePages` / `PlanHeatingZonePagination` / `HeatingZoneBatchConfig`；`BuildInterCabinetFeederPairs`、`BuildPlcOverviewAndIpTablePage`、`BuildSystemRoutingOverviewPage`；`EplanProjectCli.DiscoverBestReportForms` / `EplanProjectCli.SelectBestFormCandidates` / `EplanProjectCli.RankFormCandidates` / `EplanProjectCli.ApplyAutoReportForms` | 6 类混排现场回路自动分页；1–24+ 温区加热（1P/2P/3P、SSR/接触器/调功、FU/TA、PT100/热电偶）；跨柜成对馈电与 `/100` 数值 IPv4 排序总表；中/英/德主数据目录自动择优表格（`.f18` 优先 `STANDARD_PANEL_4COL.f18`）。 |

**免 C# 蓝图总编排命令**（[蓝图模板](../templates/project-blueprint.example.json) · [R01 蓝图编译器](../scripts/compile_r01_to_blueprint.py)）：

```powershell
python scripts/compile_r01_to_blueprint.py --workbook intake.xlsx --output project-blueprint.json
python scripts/check_blueprint.py --spec project-blueprint.json
EplanApiLauncher.exe build-project-dsl project-blueprint.json working.elk blueprint-report.json --resolved-parts resolved-parts.json --macro-dir macros_2d
EplanApiLauncher.exe verify-all working.elk verification
python scripts/qa_pdf_visual.py verification/project.pdf --workers auto --redline-dir verification/redlines --output verification/visual.json
```

- **蓝图预检与 `RT=1`/`RT=6` 宏接线字段**：`scripts/check_blueprint.py` 同时支持 `project-blueprint.json` 与 `project-spec.json`。编排器优先采用 CLI `--resolved-parts` / `--macro-dir`（缺省回退蓝图 `project.resolvedPartsPath` / `hydrate.resolvedPartsPath` 与 `project.macroDirectory` / `hydrate.macroDirectory`）自动绑定已解析部件与 `RT=6`/`RT=1` 宏；原理图 `RT=1` 实物宏也可在分节显式指定：`dcPowerTree.supplies[].comb.supplyMacroPath`（电源 `RT=1` 宏）、`drives.entries[].vfd.driveMacroPath` / `drives.entries[].servo.driveMacroPath`（变频/伺服 `RT=1` 宏）、`network.fallbackMacroPath` / `network.fallbackAnchorsJsonPath`（交换机 `RT=1` 面板宏与端口锚点 JSON，单柜或多柜 `network.cabinets[]` 均支持）。

单事务固定调度：`HydrateFromResolvedParts` → `/1–/2` → `/10–/19` → `/20–/49` → `/50–/99` → `/100–/104` → `/105–/149` → `/150–/199` → `/200–/599` → `/600–/699` → `/700–/749` & `/805` → `BuildCabinetPanels` → `FinishProject`（自动星源平衡）→ `EnsureStandardReports`。

## v2.6.0 默认 R05 工业标杆视觉对齐与缺宏硬阻断

1. **严禁静默程序化降级**：`HydrateFromResolvedParts`、`BuildCabinetPanels`、`AddEthernetSwitchTopology` 等构造器默认禁用静默手绘回退。当本机库与官方 Data Portal 均无干净官方 `RT=6`/`RT=1` 宏时，直接抛出 `MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED`（上游 `resolve_parts.py` 退出码 `3` / `needs_user_decision`）。AI 必须停下询问用户：提供官方 `.ema` 或更换库内型号、明确授权查手册后纯矢量手绘（同意后分别在 `resolve_parts.py` 传 `--user-approved-procedural` / 兼容别名 `--allow-procedural-fallback`，在 `build-project-dsl` 传 `--allow-procedural-fallback`）、或暂缓处理。
2. **默认 R05 工业标杆出力**（对照[九张参考标杆图](../examples/r05-reference/README.md)）：
   - `/2`：防重叠正交动力/弱电走线总览 + 图例与汇总表框；
   - `/10`：自下而上总进线 + 左侧高压警示框；
   - `/20`：左侧 AC 断路器 + 紧凑 PSU + 右侧工程配电说明框 + 双序梳状分配带斜杠线规标记；
   - `/50`：分区伺服/驱动 + 双束原生合股线 + 青色现场盒 + 航插/线束核对说明框；
   - `/105`：原厂 `RT=1` 交换机面板宏 + 工业粗框对端卡片 + 零交叉嵌套扇出；
   - `/150`：集中 I/O 上下双区虚线盒 + 右侧独立电源针；
   - `/200`：现场电磁阀/传感器回路 + 现场位置盒 + 右侧配电说明框；
   - `/600`：左中紧凑安全继电器 + 顶部 24V 母线 + 右侧竖排双路 STO 输出 + 安全说明框；
   - `/800`：原厂 `RT=6` 部件放置 + 40×60 mm 带斜叉线槽 + DIN 导轨 + 高密交错防挤 `20450` 项号 + 四列清单；
   - `/805`：柜门开孔 DXF 配准 + 装配说明框 + 四列清单。
