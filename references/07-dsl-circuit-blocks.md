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
