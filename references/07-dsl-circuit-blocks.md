# 原生回路积木与 A4 布局助手

在 C# 5 工程构建器中引用 `EplanEngineering.Runtime.EplanSchematicDsl`。六个方法都接受已有多线页 `Page` 和对应的强类型配置，返回 `CircuitBlockResult`。从 `Functions`、`Terminals`、`Cables`、`Interruptions` 取本次创建的原生对象，从 `Ports` 取关键端点的绝对页坐标。端子排编号沿用项目端子账；可在端子排定义页用 `AddTerminalStrip` 建一次主定义。

先以 `probe-geometry` 核实图框有效范围、原生符号及引脚方向。为每个块预留独立区域，传入完整设备标识、真实回路对端和已核准的针表。跨页中断点需要在供电页、PLC 通道页或驱动页画同名对端。调用在项目构建器的一次事务内完成，遇到缺针、方向不合或图框不足时，让事务回滚，修正数据后重试。[原生构建与回读](04-native-workflow-and-qa.md)

## 六种回路

| 方法与配置 | 调用前决定什么 | 调用后从图上追到哪里 |
| --- | --- | --- |
| `AddPower24VComb` / `Power24VCombConfig` | 有效区左下与右上、组号、2/3 根交流馈线与电源输入针一一对应、PE 接点或已核实的 II 类电源、正负输出针、两个保护器件。每个 `PowerCombBranch` 给号、两只端子及去向，区分实接与备用。 | 交流中断点 → 2P/3P 断路器 → 电源。PE 绕过断路器。左梳回 0 V，右梳经正极保护，CDPNG 标注各线号，活跃端子继续到跨页中断点，备用端子留接线位置。右栏放项目注记。 |
| `AddSensor3WireLoop` / `Sensor3WireLoopConfig` | 确认 PNP 或 NPN、DI 的公共端极性、传感器针序、柜底端子和三根线的真实去向。现场电缆可配 `FieldCableConfig`。 | 分别从供电、OUT、0 V 引脚追到柜底端子和同名跨页端点。 |
| `AddButtonDiLoop` / `ButtonDiLoopConfig` | 选择按钮、选择开关、门开关或急停普通辅助触点，核对 NO/NC、供电端与 DI 针。 | 公共 +24 V → 供电侧端子 → 真实触点 → 信号侧端子 → DI 中断点。急停的安全功能另用双通道块。 |
| `AddValveDoLoop` / `ValveDoLoopConfig` | 按实际 DO 选择高侧／低侧，给出两芯电缆、芯号与回线。`Relay` 有值时分别给控制线圈的公共端、电磁阀的电源和同位号辅助触点。 | 直驱路径经两只端子和同一电缆主副定义接到 Y1；中继路径分开追 PLC→线圈和独立触点→阀。 |
| `AddSafetyDualChannelBlock` / `SafetyDualChannelConfig` | 指定安全继电器、供电、双通道触点或 OSSD 接收器／发射器针表、经批准的复位或 EDM 触点链、两个独立安全输出、辅助监控触点和去向。 | 干接点的测试输出及各自返回，或 OSSD1/OSSD2 到对应安全输入；从 EDM／复位出线沿各触点回到反馈端。分别追两个安全输出到驱动 STO，另核监控与说明框。 |
| `AddMotorStarterColumn` / `MotorStarterColumnConfig` | 依 L1、L2、L3、PE 顺序给进线、端子、芯号，逐相给断路器与接触器主触点的进出针；指定电机、线圈控制与回线、保护功能和电缆规格。 | FA3 → 三极 IEC 接触器主触点 → 端子 → 四芯主 CABDL → M3_1。第 4 芯从 PE 经保护接地端子直达电机，线圈与主触点共用完整位号。 |

供电模块及复杂安全器件的模块框以实际设备身份和边界引脚表达。按钮、触点、断路器、传感器、线圈、电磁阀及电机使用对应的原生 IEC 功能符号。设备型号或线长待核时保留已知实连；安全针表、触点类别或电源制式决定接法，必须有相应依据再调用。[完整回路原则](00-engineering-mindset.md)

配电块用 `BottomLeft/TopRight` 界定有效区。`AcBreakerPins`、`DcBreakerPins` 可按从左到右每极“进、出”提供实际针号，缺省依次为 1/2、3/4、5/6。现场回路的 `Origin` 是器件插入点，安全块的 `Origin` 是继电器框左上角，直启块的 `Origin` 是顶部第一相进线锚点。各块间要为现场端子、反馈链和标注分别留出实测空间。

## 最小 C# 示例

下例在调用方给定的两个独立页面上分别画配电和阀回路。示例中的编号展示参数顺序，现场使用时替换为项目的设备、针表和对端。阀的 DO 由实际 PLC 模块页引出，`0V0101` 来自该配电页；`24V0101` 的实际对端是阀组 DO 的负载供电页。示例保留芯号映射供连接重生成后复核。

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

另一个构建器可以复用下列调用。传感器的 `DevicePins`、`TerminalNumbers` 和 `NativePinIndices` 均按“正极、OUT、0 V”排列，最后一组是原生变体的零基脚序。选择开关和门开关用 `ActuatedContact` 给出已核 IEC 符号、变体、接点状态及原生功能定义名。急停普通监测触点用 `EmergencyStopAuxiliary`，共用本体位号。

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

- **安全针表**　`RelaySupplyPins`、`FeedbackLoopPins` 和 `MonitorContactPins` 各给一对实针。`Channels` 的两行分别给输入、测试输出／OSSD、输出触点针对、`OutputFeed` 与 `StoNet`。`StoTargets` 是该通道的实际接收端数（默认 2），一个对端用点对点，两个及以上用该通道独立的星源。经批准的多站急停填 `AdditionalStops`，每站含两组 NC 接点针对；按站数和实测内框预留 `ClearanceAbove`。光栅选择 `LightCurtain` 并分别提供收发器供电针。用 `FeedbackContacts` 列出复位按钮或外部执行器的反馈触点。
- **直启针表**　`BreakerPins`、`MainContactPins` 各有六项，按第一相进／出、第二相进／出、第三相进／出填写。`Incoming`、`Terminals`、`Cores` 各有四项，末位为 PE。电机第 4 针明确标 PE；端子和电缆芯可沿用真实数字编号。`CoilCommand` 与 `CoilReturn` 指向控制回路的真实两端，按工程保护方案核定 `ProtectionDescription`。
- **现场电缆**　多根电缆可共用一个 `EplanApiToolkit.CableCoreMap`。连接重生成后用 `Reapply(project)` 恢复芯号，再核对电缆及两端设备。现场散线端子与原厂直插线按物理边界处理。[原生电缆与束线](05-eplan-api-playbook.md)

## 三个布局助手

| 调用 | 输入与返回值 |
| --- | --- |
| `AutoColumns(left, right, count, gridMm, minPitchMm, maxPitchMm, marginMm)` | 输入同一页坐标系的水平边界，返回以 X=0 为栅格原点、等距递增且居中的 `double[]`。默认栅格 4 mm，列距 20–48 mm，两侧至少 8 mm。单列也要落栅格；最小列距装不下时抛出 `ArgumentException`，按功能拆页。 |
| `ShouldRotateLabel90(pitchMm, labelChars, thresholdMm)` | 列距小于阈值（默认 28 mm），或按每字 2 mm 加 4 mm 留空后宽于列距时，`Rotate90` 为真。`OffsetXMm/YMm` 是相对标注锚点的纸面偏移；写入模型坐标时乘页比例分母。原生文本的 `Rotation` 用弧度。 |
| `SelectOptimalPanelScale(plateWidthMm, plateHeightMm, frameWidthMm, frameHeightMm, legendPaperWidthMm, leftLabelPaperMm, marginPaperMm)` | 板宽高用真实毫米，图框及预留宽度用纸面毫米。依次试分母 1、2、4、5、6、8、10、12、15、20，取第一个宽高均可容纳的比例。默认清单 110 mm、左侧标签 24 mm、外围留白 8 mm。`Scale` 写入页比例。板左下 `OriginX/Y`、清单左上 `LegendX/Y` 均已换算成模型毫米，只加实测图框左下模型坐标一次。 |

例如 `AutoColumns(0, 160, 3)` 返回 32、80、128 mm。600 × 400 mm 的板放入 260 × 180 mm 的有效纸面范围，按上述预留得到 1:6，板左下相对有效框原点为模型坐标 (222, 340) mm。生成后回读板、引脚和连接，再在最终 A4 图上核对文字边界及实际清单行数。[安装板及验收规则](01-drawing-standards.md)

## v2.4.0 品牌无关通用工程构造器

在原有六种局部电路积木之上，`EplanSchematicDsl` 新增四大页面级与工程级通用构造器，面向“换品牌、换外形、换端子定义、换页数但不改构造器”的声明式建图场景。六页端到端示例见 [通用构造器六页标杆](../examples/r05-constructor-builder.cs)（184 行纯业务配置，无手工坐标与安装板样板代码）。

### 1. 交流进线、馈线与多类型驱动构造器

| 方法与配置 | 覆盖拓扑与品牌无关机制 |
| --- | --- |
| `AddMainAcInlet` / `MainAcInletConfig` | 支持 `AcInletSystem`：`SinglePhaseThreeWire`（1P+N+PE）与 `ThreePhaseFiveWire`（3P+N+PE）；自动布置上游接口、进线电缆（自动登记跨页重贴芯号）、主端子排、总断路器、可选浪涌保护 `MainAcSpdConfig`、错层母线引出与高压警示框。 |
| `AddAcFeederComb` / `BuildAcFeederPages` / `AcFeederCombConfig` | 生成交流支路配电梳并按容量自动分页（`PlanAcFeederPagination`），支持多路断路器与下级跨页中断点。 |
| `AddVfdDrivePage` / `VfdDriveConfig` | 品牌无关变频器页面：按供电类型（三相/单相）、输入 `R/S/T`（或 `L1/L2/L3`）、输出 `U/V/W/PE`、可选制动电阻 `VfdBrakeResistorConfig`、多路控制针 `VfdControlPin`（DI/DO/AI/AO）和工业以太网口 `DriveNetworkPort` 动态计算箱体尺寸并实连，自动生成输出端子排与屏蔽电机电缆。 |
| `AddServoDrivePage` / `ServoDriveConfig` | 品牌无关伺服驱动页面：动态分区布置主电源、控制电源、电机动力、抱闸继电器（`ServoBrakeConfig`）、编码器（`ServoEncoderConfig`）、双通道 STO（`ServoStoConfig`）与总线口。 |
| `AddReversingStarterColumn` / `AddStarDeltaStarter` | 可逆正反转接触器互锁启停列与星-三角降压启动页，自动配置电气/机械互锁与 PE 连续接地。 |
| `BuildDrivePages` / `PlanDrivePagination` / `DriveBatchConfig` | 按页面容量自动将直启、正反转、星-三角、变频、伺服混合编排并分页输出，无需手工分配单页 X 坐标。 |

### 2. PLC 自动分页与模拟量回路构造器

| 方法与配置 | 覆盖拓扑与品牌无关机制 |
| --- | --- |
| `BuildPlcPages` / `PlanPlcPagination` / `PlcStationConfig` | 自动按单页通道上限对任意数量 DI/DO 通道分页（如 10 路 DI 自动拆为 `/150` 与 `/151` 续页），在每页绘制原生 `PLCC` 模块框与 `PLCCP` 通道点；上排对接按钮/传感器与 `+f01` 现场位置盒、下排对接中继线圈及自动错位排列的辅助触点输出；单侧续页自动垂直居中并绑定原厂/自定义 PLC 电源针表。 |
| `AddAnalogChannelLoop` / `AnalogChannelConfig` | 支持 `AnalogSignalKind` 全部五种模拟量回路：`TwoWire4To20mA`、`FourWire4To20mA`、`Voltage0To10V`、`RtdPt100ThreeWire`、`AnalogOutput4To20mA`；自动生成 `+f01` 现场框、带 `LIYCY` 屏蔽层的两芯/三芯电缆、单端屏蔽接地端子（原生设置 `PinPotentialType.SH`，符合 IEC 61000-5-2 单端接地规则）及带 `PLCC` 续框的 PLC 模拟量通道（自动填充默认 `INT` 数据类型）。 |

### 3. 工业交换机拓扑与项目收尾构造器

| 方法与配置 | 覆盖拓扑与品牌无关机制 |
| --- | --- |
| `AddEthernetSwitchTopology` / `PlanSwitchTopologyLayout` / `SwitchTopologyConfig` | 自动探针测量已加载交换机 `RT=1` 宏的真实边界与物理网口锚点，自动识别 `SwitchPortDistribution` 双侧出线（`Bilateral`，如西门子 8/16 口）与单侧窄高出线（`LeftOnly` / `RightOnly`，如菲尼克斯 22.5×140 mm 单列端口）以及底/顶/侧供电方向（`Down` / `Up` / `Left` / `Right`）；自动居中对称摆放对端站点卡片、零交叉走线与原生跳线电缆并回写跨页 `20301` 交叉引用。 |
| `AddCableWithCores` / `ApplyPendingCableCrossings` | 统一绘制电缆主定义、屏蔽/芯线交叉定义点并按工程链接路径登记延迟重贴，在 `Connections.Generate` 后一键恢复全部电缆归属与芯号，避免跨封装句柄丢失。 |
| `FinalizeTerminalStrip` / `AddFieldLocationBox` | 复用同页已有主端子排定义并按端子表锁定 `PE` / `N` / `SH` 电位角色；按子对象包络自动绘制青色虚线现场位置盒。 |
| `FinishProject` / `FinishProjectOptions` | 统一执行全工程位置前缀规范化（自动跳过安装板页）、连接重生成、待处理电缆芯号重贴与导线线号/线色规范化。 |

### 4. 控制柜安装板自动流式构造器

| 方法与配置 | 覆盖拓扑与品牌无关机制 |
| --- | --- |
| `BuildCabinetPanels` / `BuildCabinetPanelPage` / `PlanPanelFlowRows` / `CabinetPanelOptions` | 自动扫描工程各控制柜（按位置标识分组）内全部主功能与逐颗物理端子；按“客户库/原厂 `ARTICLE_MACRO` → 项目本地 `RT=6` 宏 → 纯矢量自动生成 `RT=6` `.ema`（绝对路径绑定）”三级链路解析器件真实毫米外形；按功能自动分排（进线保护 / 电源与动力含 `VF`/`INV` 变频 / PLC 与通信含 I/O 扩展预留区 / 继电器 / 现场端子排），**在流式排布与实际落板双阶段动态抬高行距以匹配高大变频器与窄高交换机**，确保 0 裸框与 0 线槽碰撞；单板装不下时自动创建 `/801` 等原生续页；自动选最优比例、编号 `20450` 项号、同步原理图功能文本并嵌入 `STANDARD_PANEL_4COL` 四列设备清单。 |

### 跨品牌换件不改构造器指南

更换品牌或改型时，调用方只需更新业务配置（订货号、外形宽高、端口名称与针号），无需手改任何页面坐标或安装板排布代码：

- **交换机换窄高单侧型**：将西门子双侧 8 口换成菲尼克斯风格 22.5×140 mm 单列 `X1..X8` + 顶供电 `US1/GND/FE` 宏，`AddEthernetSwitchTopology` 自动识别 `RightOnly` 与 `Up` 方向并居中排布对端卡片；`BuildCabinetPanels` 自动按 140 mm 实际高度撑开 PLC/通信行净空。
- **电机直启换品牌无关变频器**：将 `DriveBatchEntry` 切换为 `VfdDriveConfig`（如 `R/S/T/PE1` + `U/V/W/PE2` + `DI1/DI2/AI1`），`AddVfdDrivePage` 自动绘制动力与控制接口；`BuildCabinetPanels` 自动将大体积变频器归入动力行并按实测高度撑开行距，超板自动续页。
- **I/O 扩容与模拟量接入**：增加 DI 列表超过单页容量时，`BuildPlcPages` 自动拆页并保持跨页中断点一致；模拟量变送器直接追加 `AddAnalogChannelLoop`，原生生成 `SH` 屏蔽接地端子并通过反作弊与原厂检查门禁。

## v2.5.0 全链路工程级通用构造器与免 C# 蓝图总编排

在 `v2.4.0` 四大构造器基础上，`v2.5.0` 补齐工业自动化工程从 `/1` 到 `/999` 全部页段的 7 个品牌无关通用构造器家族，并新增免 C# 5 声明式蓝图总编排命令 `build-project-dsl`，让通用或纯文本大模型无需手写 C# 5 样板、无需手数星源表、无需手写部件回填逻辑，即可一次驱动全套原生构造器。

### 1. 自动星源平衡与一键物料回填

| 方法与配置 | 覆盖能力与反偷懒/反作弊硬不变量 |
| --- | --- |
| `AutoBalanceInterruptionStars` / `PlanInterruptionStarSelection` / `MarkPreferredStarSource` / `ClearPreferredStarSources` / `InterruptionBalanceOptions` / `InterruptionBalanceReport` | **内置于 `FinishProject` 自动执行，彻底消灭手工统计星源表**：全工程扫描有效中断点，按同名分组强制收敛——`Count == 1` 记入未配对列表（开启 `InterruptionBalanceOptions.ThrowOnUnpaired` 时直接阻断）；`Count == 2` 强制两端点对点（`IsStarSource = false`）；`Count >= 3` 按确定性规则选出**唯一**星形源（优先显式 `MarkPreferredStarSource`，其次按页段优先级：配电 `10..49` > 安全 `600..699` > PLC/网络 `100..199`）并清除同组其余点的星源标志。 |
| `HydrateFromResolvedParts` / `HydrateFromRecords` / `ParseResolvedPartsJson` / `HydrateOptions` / `HydrateReport` | **一行对接 `scripts/resolve_parts.py`，彻底消灭手写部件回填**：直接解析 `resolved-parts.json`，将已核实订货号、类型号、中文描述、真实毫米宽高深及经过校验的 `RT=6`/`RT=1` 宏批量写入项目本地部件库，记录来源统计与缺失宏明细，杜绝猜料号前缀撞库。 |

### 2. 现场机构、双通道安全与柜门一表双出

| 方法与配置 | 页段与反偷懒/反作弊硬不变量 |
| --- | --- |
| `BuildFieldMechanismPages` / `PlanFieldMechanismPagination` / `FieldMechanismBatchConfig` / `FieldMechanismEntry` / `FieldMechanismKind`（`DoubleCoilCylinder`、`SingleCoilValve`、`SensorCluster`、`HeaterZone`） / `DoubleCoilCylinderConfig` / `SingleCoilValveMechanismConfig` / `SensorFeedbackEntry` / `SensorClusterConfig` / `HeaterZoneConfig` | 覆盖 `/200–/599` 现场气动、检测与温控回路，按列宽自动分页并生成 `+f01` 现场位置盒与柜底端子排。**双线圈单 BOM 硬不变量**：`DoubleCoilCylinder` 的伸出线圈为主功能并绑定阀部件，缩回线圈以 `IsMainFunction = false`、空部件挂载同一 `DoubleCoilCylinderConfig.ValveTag`，绝不在 BOM 重复计数，同时共穿一根 4 芯阀缆并可选配伸出/缩回到位三线传感器；`HeaterZone` 实连断路器、SSR、加热器及可选 TC/PT100 温感，温感屏蔽线通过单端 `PinPotentialType.SH` 端子可靠接地。 |
| `BuildSafetyPages` / `PlanSafetyPagination` / `SafetySystemConfig` / `SafetyControllerKind`（`SafetyRelay`、`SafetyPlcModule`） / `SafetyEmergencyStopSpec` / `SafetyDoorSpec` / `SafetyLightCurtainSpec` / `SafetyEdmContactSpec` / `SafetyOutputZoneSpec` / `SafetyPlcChannelSpec` | 覆盖 `/600–/699` 安全继电器与安全 PLC 双通道架构。**严格双通道 `CH1 != CH2` 硬不变量**：强制校验两路测试脉冲、输入针、安全端子、地址、光栅 OSSD（`Ossd1Net != Ossd2Net`）与驱动 STO 输出（`Sto1Net != Sto2Net`）互不相同；禁止供电/回线借用 PE，阻止安全模块针脚冲突；支持多站急停、带电磁锁及锁反馈的安全门、收发器分开供电的光栅、EDM 反馈与复位链以及多安全区独立双通道 STO/安全接触器输出。 |
| `BuildOperatorAndDoorPages` / `PlanDoorFrontLayout` / `OperatorDoorConfig` / `OperatorDoorDeviceSpec` / `OperatorDeviceKind`（`HmiPanel`、`StackLight`、`PushButtonNO`、`PushButtonNC`、`IlluminatedButton`、`SelectorSwitch`、`EmergencyStop`、`PilotLamp`、`PanelMeter`） / `DoorCutoutShape`（`Circular`、`Rectangular`、`None`） | 覆盖 `/700–/749` 与 `/805`。**一表双出硬不变量**：同一份 `OperatorDoorDeviceSpec` 清单同步生成 `/700+` 多线 IEC 柜门操作原理图（含柜体→柜门过桥端子排与门缆）与 `/805` 原生 `DocumentType.PanelLayout` 柜门正面布置与开孔图（自动选最优比例、按人机高度分排对齐、零碰撞与边距校核、标注圆/方开孔尺寸、支持可选 DXF 底图叠加、写入 `PAN`/`PANP` 与 `20450` 项号并嵌入 `STANDARD_PANEL_4COL` 四列清单），杜绝原理图与柜门开孔图脱节。 |

### 3. 多电源 24V 配电树、柜内辅助电源与通用多芯束线

| 方法与配置 | 页段与反偷懒/反作弊硬不变量 |
| --- | --- |
| `BuildPower24VPages` / `ValidatePower24VTreeConfig` / `FormatThreeLevelDcNet` / `Power24VTreeConfig` / `Power24VSupplyUnitConfig` / `Power24VSubDistributionSpec` / `Power24VSubBranchSpec` | 覆盖 `/20–/49` 多开关电源与跨柜二级分配树。严格执行**一页一 24V 电源**红线，通过 `FormatThreeLevelDcNet` 自动分配不冲突的三级编号（`24V0101` / `0V0101` 及下级分支编号），并在父电源页与子分配页成对布置断路器保护、双侧端子与跨页中断点。 |
| `AddCabinetUtilityPage` / `BuildCabinetUtilityPages` / `ValidateCabinetUtilityConfig` / `CabinetUtilityConfig` / `CabinetUtilityBatchConfig` | 覆盖 `/15` 等柜内 220V/230V 辅助维护电源页，按需组合控制变压器、门控柜内照明灯、维护插座、温控散热风扇与防凝露加热器。**PE 旁路硬不变量**：校验阶段强制禁止相线/中性线携带 PE，绘制阶段强制 PE 直接绕过全部断路器与变压器接至保护接地端子及设备地端。 |
| `AddMultiPinHarness` / `BuildMultiPinHarnessPages` / `ValidateMultiPinHarnessConfig` / `FormatHarnessStrandDesignation` / `MultiPinHarnessConfig` / `MultiPinHarnessBatchConfig` / `HarnessStrandSpec` | 覆盖 `/220+` 伺服编码器/动力预制线、机器人管线包、相机/阀岛多芯航插等通用成品束线。基于原生 `StrandConnector (19072)` 束线融合画法（至少 2 芯），强制源/目标针号、芯号与束线代号两两唯一，支持可选屏蔽层单端接 PE（`MultiPinHarnessConfig.ShieldEarthNet`），并自动登记 `EplanApiToolkit.CableCoreMap`。 |

### 4. PLC 机架总览、跨柜光纤骨干、机械/走线总览与标准报表

| 方法与配置 | 页段与反偷懒/反作弊硬不变量 |
| --- | --- |
| `BuildPlcRackHardwarePages` / `PlanPlcRackPages` / `PlcRackHardwareConfig` / `PlcRackStationSpec` / `RackSlotSpec` / `RackBaseUnitKind`（`None`、`LightNewPotentialGroup`、`DarkBridgedPotential`） | 覆盖 `/100–/104` PLC 与远程 I/O 机架硬件总览（原生 `DocumentType.Overview` 页），自动按槽位数分页，直观绘制浅/深底座（BaseUnit）独立电位组与桥接电位条、站名/IP、槽位地址区间，并默认保留 I/O 扩展预留槽（`PlcRackStationSpec.IncludeExpansionReserveSlot`）。 |
| `BuildMultiCabinetNetworkPages` / `MultiCabinetNetworkConfig` / `CabinetSwitchPageSpec` / `CrossCabinetTrunkSpec` / `FiberConverterSpec` / `BackboneMedium`（`CopperEthernet`、`SingleModeWdmFiber`、`MultiModeFiber`） | 覆盖 `/105–/149` 多柜工业网络与跨柜主干，为各控制柜分别生成交换机拓扑页并成对建立跨柜铜缆或光纤干线；选用 `SingleModeWdmFiber` 时自动配对放置两端单模单纤波分收发器（RJ45↔SC 及 24V 供电）、成对主干中断点与原生干线电缆。 |
| `BuildOverviewAndRoutingPages` / `OverviewAndRoutingConfig` / `OverviewBlockSpec` / `RoutingSegmentSpec` | 覆盖 `/1` 设备机械布置总图（读取已核实的 `OverviewAndRoutingConfig.MechanicalDxfPath` 与 `OverviewAndRoutingConfig.DxfEvidence` 自动适配比例渲染）与 `/2` 简化设备分布与正交动力/弱电走线总览（自动附带图例）。 |
| `EnsureStandardReports` / `PlanRequiredReports` / `PlanReportFormSpecs` / `ResolveBestFormFile` / `GetReportFormExtension` / `StandardReportsConfig` / `ReportFormSpec` / `StandardReportsResult` | 覆盖封面、目录、BOM 及 `/900+` 全套原生报表。按 `design-review`（封面 + 部件汇总 + 目录）或 `full-release`（按工程实有端子、电缆、PLC 自动补齐配套报表）规划页序；按“显式覆盖 → 工程已嵌入表格 → 扩展表格目录 → 本机 `$(MD_FORMS)`”自动择优表格；**强制最后生成/刷新 `DocumentType.TableOfContents`**（`StandardReportsConfig.RefreshTableOfContentsLast = true`），确保目录页码完整覆盖全部报表页，缺失必填报表时快速失败。 |

### 5. 专项批量扩展构造器与多语种表格自动发现

在核心构造器之外，`v2.5.0` 还提供四组独立扩展构造器与多语种表单发现助手，适用于多温区加热、混排现场回路、跨柜成对馈电、全机 IP 汇总表及中/英/德 EPLAN 安装目录自动适配：

| 方法与配置 | 适用场景与核心能力 |
| --- | --- |
| `BuildFieldLoopPages` / `PlanFieldLoopPagination` / `FieldLoopBatchConfig` | 覆盖 6 类混排现场回路（`SingleSolenoidValve`、`DualCoilCylinder` 双线圈单 BOM、`Sensor3Wire`、`ButtonOrLimit`、`RelayCoil` 中继线圈排、`AlarmOrIndicator` 声光指示）自动分页、上下 `CABDL` 电缆与现场位置盒。 |
| `BuildHeatingZonePages` / `PlanHeatingZonePagination` / `HeatingZoneBatchConfig` | 面向 1–24+ 温区工业加热系统：支持 `SinglePhase1P` / `SinglePhase2P` / `ThreePhase3P`、`SolidStateRelay` / `Contactor` / `ThyristorController`、可选快熔 `FU`、可选电流互感器 `TA`、`Pt100ThreeWire` / `Thermocouple` 测温独立端子与高温耐热电缆，按 `AutoColumns` 自动 4–6 列分页。 |
| `BuildInterCabinetFeederPairs` / `BuildPlcOverviewAndIpTablePage` / `BuildSystemRoutingOverviewPage` | `BuildInterCabinetFeederPairs` 原子化同步绘制源柜馈出页与目标柜进线页并保证跨柜中断点 100% 配对；`BuildPlcOverviewAndIpTablePage` 自动扫描全工程 `FUNC_PLC_BUS_ADDRESS` 并按数值 IPv4 排序生成 `/100` 及续页全机 IP 总表；`BuildSystemRoutingOverviewPage` 绘制正交动力/光纤走线总览与图例。 |
| `EplanProjectCli.DiscoverBestReportForms` / `EplanProjectCli.SelectBestFormCandidates` / `EplanProjectCli.RankFormCandidates` / `EplanProjectCli.ApplyAutoReportForms` | 自动扫描中文 `表格/`、英文 `Forms/`、德文 `Formulare/` 主数据目录与随包模板，按语言匹配与 IEC 编号确定性打分，`.f18` 始终优先选用随包验证过的 `STANDARD_PANEL_4COL.f18`。 |

### 6. 免 C# 声明式蓝图总编排（`build-project-dsl`）

对于通用大模型、轻量模型或纯文本环境，推荐使用免 C# JSON 蓝图直接驱动上述全部 `v2.5.0` 通用构造器，无需手写 C# 5 构建器、无需维护坐标、无需手数星源、无需手写物料回填代码：

```powershell
python scripts/compile_r01_to_blueprint.py --workbook intake.xlsx --output project-blueprint.json
EplanApiLauncher.exe build-project-dsl project-blueprint.json working.elk blueprint-report.json
EplanApiLauncher.exe verify-all working.elk verification
python scripts/qa_pdf_visual.py verification/project.pdf --workers auto --redline-dir verification/redlines --output verification/visual.json
```

完整 JSON 字段结构见[项目蓝图模板](../templates/project-blueprint.example.json)，R01 编译脚本见 [compile_r01_to_blueprint.py](../scripts/compile_r01_to_blueprint.py)。`build-project-dsl` 在单一原生事务内按固定工程顺序调度全链路构造器：

1. `HydrateFromResolvedParts` 一次性回填 `resolved-parts.json` 的型号、毫米外形与 2D 宏；
2. 依次构建 `/1`–`/2`（`BuildOverviewAndRoutingPages`）→ `/10`–`/19`（`AddMainAcInlet`、`BuildAcFeederPages`、`BuildCabinetUtilityPages`）→ `/20`–`/49`（`BuildPower24VPages`）→ `/50`–`/99`（`BuildDrivePages`）→ `/100`–`/104`（`BuildPlcRackHardwarePages`）→ `/105`–`/149`（`BuildMultiCabinetNetworkPages` / `AddEthernetSwitchTopology`）→ `/150`–`/199`（`BuildPlcPages`、`AddAnalogChannelLoop`）→ `/200`–`/599`（`BuildFieldMechanismPages`、`BuildMultiPinHarnessPages`）→ `/600`–`/699`（`BuildSafetyPages`）→ `/700`–`/749` 与 `/805`（`BuildOperatorAndDoorPages`）；
3. 调用 `BuildCabinetPanels` 自动流式生成各柜 `/800+` 安装板与四列嵌入式清单；
4. 调用 `FinishProject`（自动执行 `AutoBalanceInterruptionStars` 星源平衡、连接重生成、待贴电缆芯号与线色规范化），最后由 `EnsureStandardReports` 生成封面、BOM、配套报表并压轴刷新目录。
