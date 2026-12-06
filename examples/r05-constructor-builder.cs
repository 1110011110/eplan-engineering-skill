using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using EplanEngineering.Runtime;
using D = EplanEngineering.Runtime.EplanSchematicDsl;
using K = EplanEngineering.Runtime.EplanApiToolkit;

// Six-page LINE01 benchmark built purely with v2.4.0 brand-agnostic constructors.
public static class R05ConstructorBuilder
{
    const string Plant = "LINE01", Cab = "c01", Fld = "f01", Frame = "STANDARD_IEC_A4_LANDSCAPE";
    const string C = "=LINE01+c01-", F = "=LINE01+f01-";
    const string Feed = "PXC.3031212", Neutral = "PXC.3031225", Earth = "PXC.3031238";
    const string Patch = "SIE.6XV1870-4BH30", SwitchPart = "SIE.6GK5008-0BA10-1AB2";

    static PointD P(double x, double y) { return new PointD(x, y); }

    public static void Build(Project project, string args)
    {
        if (String.IsNullOrWhiteSpace(args)) throw new ArgumentException("Pass the prepared reference-assets directory.", "args");
        string assets = Path.GetFullPath(args);
        if (project.Pages.Length != 0) throw new InvalidOperationException("Choose a fresh empty-page seed for the six-page drawing.");

        HydrateCatalog(project, assets);
        var cores = new K.CableCoreMap();

        // /10 Three-phase 5-wire main AC inlet
        var inlet = D.CreatePage(project, Plant, Cab, "10", "三相五线进线与总开关", frame: Frame);
        D.AddMainAcInlet(inlet, new D.MainAcInletConfig
        {
            BottomLeft = P(40, 56), TopRight = P(402, 268), System = D.AcInletSystem.ThreePhaseFiveWire,
            UpstreamTag = F + "10X1", UpstreamPart = "R05.INTERFACE-3P-N-PE", UpstreamPins = new[] { "L1", "L2", "L3", "N", "PE" },
            CableTag = C + "10W1", CableType = "5G2.5", CableLength = "4", CablePart = "R05.CABLE-5G2.5-4M",
            CableCores = new[] { "BN", "BK", "GY", "BU", "GNYE" }, CoreMap = cores,
            StripTag = C + "10XT1", StripDescription = "总进线五线端子排", Terminals = new[] { "L1", "L2", "L3", "N", "PE" },
            FeedTerminalPart = Feed, NeutralTerminalPart = Neutral, EarthTerminalPart = Earth,
            BreakerTag = C + "10QF1", BreakerPart = "SE.A9F74316", BreakerDescription = "总进线 3P / C16",
            OutgoingNets = new[] { "1L1", "1L2", "1L3", "N", "PE" }, StarSourceNets = new[] { "1L1", "PE" },
            WarningText = "进线侧带电\n\n检修前隔离上游电源并验电", PinEvidence = "SE.A9F74316: 1/2, 3/4, 5/6; ST 2,5 L1/L2/L3/N/PE"
        });

        // /20 24 V DC control power supply and mirror distribution comb
        var power = D.CreatePage(project, Plant, Cab, "20", "控制电源与直流分配", frame: Frame);
        var comb = D.AddPower24VComb(power, new D.Power24VCombConfig
        {
            BottomLeft = P(40, 56), TopRight = P(402, 268),
            AcBreakerTag = C + "20QF1", SupplyTag = C + "20PS1", DcBreakerTag = C + "20QF2", StripTag = C + "20XT1",
            AcBreakerPart = "SE.A9F74206", SupplyPart = "MWP.NDR-120-24", DcBreakerPart = "SE.A9F74106",
            AcNetworks = new[] { "1L1", "N" }, AcSupplyPins = new[] { "L", "N" }, EarthNetwork = "PE", EarthPin = "PE",
            ReturnPin = "-V", PositivePin = "+V", PinEvidence = "NDR-120-24: L/N/PE, -V/+V", Note = "左 0 V / 右 +24 V",
            Branches = new[]
            {
                new D.PowerCombBranch { Number = 1, ReturnTerminal = "1", PositiveTerminal = "5", Destination = "集中 I/O", PositiveTargets = 2 },
                new D.PowerCombBranch { Number = 2, ReturnTerminal = "2", PositiveTerminal = "6", Destination = "交换机" },
                new D.PowerCombBranch { Number = 3, ReturnTerminal = "3", PositiveTerminal = "7", Destination = "接触器线圈" },
                new D.PowerCombBranch { Number = 4, ReturnTerminal = "4", PositiveTerminal = "8", Destination = "备用", Spare = true }
            }
        });
        D.FinalizeTerminalStrip(power, C + "20XT1", comb.Terminals, Feed);

        // /50 Direct-on-line conveyor motor starter via batch drive builder
        var drives = D.BuildDrivePages(project, new D.DriveBatchConfig
        {
            Plant = Plant, Location = Cab, Frame = Frame, StartPageCounter = 50, BottomLeft = P(40, 56), TopRight = P(402, 268),
            Entries = new[] { new D.DriveBatchEntry { Kind = D.DriveKind.DirectOnLine, Label = "输送电机", DirectOnLine = new D.MotorStarterColumnConfig
            {
                BreakerTag = C + "50QF1", ContactorTag = C + "50KM1", StripTag = C + "50XT1", CableTag = C + "50W1", MotorTag = F + "50M1",
                Incoming = new[] { "1L1", "1L2", "1L3", "PE" }, CoilCommand = "MOTOR_RUN", CoilReturn = "0V0103",
                BreakerPart = "SE.GV2ME07", ContactorPart = "SE.LC1D09BD", MotorPart = "SIE.1LE1043-0DB33-4AA4", CablePart = "R05.CABLE-4G1.5-8M",
                BreakerPins = new[] { "1/L1", "2/T1", "3/L2", "4/T2", "5/L3", "6/T3" },
                MainContactPins = new[] { "1/L1", "2/T1", "3/L2", "4/T2", "5/L3", "6/T3" },
                Terminals = new[] { "1", "2", "3", "PE" }, Cores = new[] { "1", "2", "3", "GNYE" },
                CableType = "4G1.5", CableLength = "8", CoreMap = cores, MotorDescription = "输送电机 / 0.75 kW / 400 V Δ",
                ProtectionDescription = "GV2ME07 / 1.6–2.5 A，按铭牌整定", PinEvidence = "GV2ME07 / LC1D09BD / M3_1"
            } } }
        });
        D.FinalizeTerminalStrip(drives.Pages[0], C + "50XT1", drives.Blocks[0].Terminals, Feed, null, Earth);

        // /150 Centralized PLC I/O (4 DI push buttons + 2 DO relay coils with series MOTOR_RUN contacts)
        D.BuildPlcPages(project, new D.PlcStationConfig
        {
            Plant = Plant, Location = Cab, FieldLocation = Fld, Frame = Frame, StartPageNumber = 150, PageTitlePrefix = "操作输入与中间继电器输出",
            PlcTag = C + "150PLC1", PlcDescription = "工位顺控 CPU", PlcPartNumber = "SIE.6ES7288-1ST40-0AA1",
            StripTag = C + "150XT1", TerminalPartNumber = Feed, CableTagPrefix = C + "150W", CableType = "7 × 0.75 mm²",
            CableLength = "3 m", CablePartNumber = "LAPP.1119807", CoreMap = cores,
            PowerPins = new[]
            {
                Pwr("X11", "18", "CPU L+", "24V0101", true, 5), Pwr("X12", "1", "2L+", "24V0101", true, 5),
                Pwr("X11", "19", "CPU M", "0V0101", false, 6), Pwr("X10", "1", "1M", "0V0101", false, 6),
                Pwr("X12", "2", "2M", "0V0101", false, 6), Pwr("X11", "20", "FE", "PE", false, 4)
            },
            Channels = new[]
            {
                Di("2", "I0.0", "输送启动请求", D.PlcFieldDeviceKind.PushButtonNO, F + "150SB1", "SE.XB2BA31C", "1", "15011"),
                Di("3", "I0.1", "输送停止回路正常", D.PlcFieldDeviceKind.PushButtonNC, F + "150SB2", "SE.XB2BA42C", "2", "15012"),
                Di("4", "I0.2", "故障复位请求", D.PlcFieldDeviceKind.PushButtonNO, F + "150SB3", "SE.XB2BA31C", "3", "15013"),
                Di("5", "I0.3", "输送点动请求", D.PlcFieldDeviceKind.PushButtonNO, F + "150SB4", "SE.XB2BA31C", "4", "15014"),
                Do("3", "Q0.0", "输送运行命令", C + "150KA1", "15021"),
                Do("4", "Q0.1", "输送工艺准许", C + "150KA2", "15022")
            }
        });
        var ioPage = project.Pages.Single(p => p.Name.EndsWith("/150", StringComparison.Ordinal));

        // /105 Industrial Ethernet switch topology with paired overview ports on /150
        var network = D.CreatePage(project, Plant, Cab, "105", "控制网络与现场站接口", frame: Frame);
        D.AddEthernetSwitchTopology(network, new D.SwitchTopologyConfig
        {
            SwitchTag = C + "105SW1", SwitchDescription = "工业以太网交换机", SwitchModelCaption = "SCALANCE XB008",
            SwitchPartNumber = SwitchPart, PreferredMacroVariant = 5, CoreMap = cores,
            // Offline zero-library benchmark explicitly opts into pre-generated reference macros; production code keeps default false so missing vendor macros prompt the user
            AllowProceduralFallback = true,
            FallbackMacroPath = Path.Combine(assets, "xb008-schematic.ema"),
            FallbackAnchorsJsonPath = Path.Combine(assets, "xb008-anchors.json"),
            PowerFeeds = new[]
            {
                new D.SwitchPowerFeedSpec { PinName = "1", RoleLabel = "PE", NetName = "PE" },
                new D.SwitchPowerFeedSpec { PinName = "2", RoleLabel = "M", NetName = "0V0102" },
                new D.SwitchPowerFeedSpec { PinName = "3", RoleLabel = "L+", NetName = "24V0102" }
            },
            Links = new[]
            {
                new D.SwitchStationLinkSpec
                {
                    SwitchPort = "P1", PeerTag = C + "150PLC1", PeerDescription = "工位顺控 CPU", PeerPort = "PROFINET",
                    IpAddress = "192.0.2.10", CableTag = C + "105W1", CablePartNumber = Patch, OverviewPage = ioPage, IsPeerMainFunction = false
                },
                new D.SwitchStationLinkSpec
                {
                    SwitchPort = "P5", PeerTag = F + "105IO1", PeerDescription = "ET 200SP IM155-6 PN ST",
                    PeerPartNumber = "SIE.6ES7155-6AA01-0BN0", PeerPort = "X1 P1 R", IpAddress = "192.0.2.20",
                    PeerNote = "+f01 现场配电供给站电源", CableTag = C + "105W2", CablePartNumber = Patch,
                    OverviewPage = ioPage, OverviewPoint = P(352, 148), IsPeerMainFunction = true
                }
            }
        });

        // /800 Adaptive flow-based cabinet mounting plate + embedded four-column legend
        D.BuildCabinetPanels(project, new D.CabinetPanelOptions
        {
            Frame = Frame, MacroDirectory = assets,
            // Offline zero-library benchmark explicitly opts into pre-generated reference macros; production code keeps default false so missing vendor macros prompt the user
            AllowProceduralFallback = true,
            Descriptions = new Dictionary<string, string>
            {
                { "20QF1", "交流进线保护" }, { "20QF2", "直流支路保护" }, { "20PS1", "24 V 控制电源" },
                { "10XT1", "总进线五线端子排" }, { "20XT1", "直流控制电源分配端子排" },
                { "50XT1", "输送电机出线端子排" }, { "150XT1", "操作按钮输入端子排" }
            }
        });

        // Unified finish: generate connections, bind native cable crossings, normalize labels & wire colors
        D.FinishProject(project, new D.FinishProjectOptions { CableCores = cores });
    }

    static D.PlcPowerPinSpec Pwr(string plug, string pin, string label, string net, bool upper, short kind)
    { return new D.PlcPowerPinSpec { Plug = plug, Pin = pin, Label = label, NetName = net, UpperSide = upper, Group = 2, Kind = kind }; }

    static D.PlcChannelSpec Di(string pin, string addr, string desc, D.PlcFieldDeviceKind kind, string tag, string part, string term, string wire)
    { return new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalInput, Plug = "X10", Pin = pin, Address = addr, Description = desc, FieldKind = kind, FieldDeviceTag = tag, FieldPartNumber = part, TerminalNumber = term, WireNumber = wire, CommonNet = "24V0101", CableGroup = "操作站四路输入", FieldBoxCaption = "操作站按钮" }; }

    static D.PlcChannelSpec Do(string pin, string addr, string desc, string tag, string wire)
    { return new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalOutput, Plug = "X12", Pin = pin, Address = addr, Description = desc, FieldKind = D.PlcFieldDeviceKind.RelayCoil, FieldDeviceTag = tag, FieldPartNumber = "SE.RXG12BD", WireNumber = wire, CommonNet = "0V0101", OutputContactPageNet = "24V0103", RelayContactTargetNet = "MOTOR_RUN" }; }

    static void HydrateCatalog(Project project, string assets)
    {
        string spec = Path.Combine(Directory.GetParent(assets).FullName, "project-spec.r05-reference.json");
        var json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
        var catalogue = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(spec));
        string tmp = Path.GetTempFileName();
        try { File.WriteAllText(tmp, json.Serialize(new { devices = catalogue["devices"] })); EplanProjectCli.HydrateProjectArticles(project, tmp, macroDirectory: assets); }
        finally { File.Delete(tmp); }
        Action<string, double, double, double, string> stock = (part, w, h, d, type) =>
        {
            var a = EplanProjectCli.GetOrCreateProjectArticle(project, part, "1");
            if (w > 0) { a.Properties.ARTICLE_WIDTH = w; a.Properties.ARTICLE_HEIGHT = h; a.Properties.ARTICLE_DEPTH = d; }
            if (a.Properties.ARTICLE_ORDERNR.IsEmpty) a.Properties.ARTICLE_ORDERNR = part.Substring(part.IndexOf('.') + 1);
            if (a.Properties.ARTICLE_TYPENR.IsEmpty) a.Properties.ARTICLE_TYPENR = type;
        };
        stock(Feed, 5.2, 48.5, 36.5, "ST 2,5"); stock(Neutral, 5.2, 48.5, 36.5, "ST 2,5 BU"); stock(Earth, 5.2, 48.5, 36.5, "ST 2,5-PE");
        stock("SE.LC1D09BD", 45, 77, 93, "LC1D09BD"); stock("SE.GV2ME07", 45, 89, 78.2, "GV2ME07"); stock(Patch, 0, 0, 0, "6XV1870-4BH30");
        stock("SE.XB2BA42C", 0, 0, 0, "XB2BA42C"); stock("SIE.1LE1043-0DB33-4AA4", 0, 0, 0, "1LE1043-0DB33-4AA4"); stock("LAPP.1119807", 0, 0, 0, "1119807");
        stock("R05.INTERFACE-3P-N-PE", 0, 0, 0, "上游五极配电接口 L1/L2/L3/N/PE"); stock("R05.CABLE-5G2.5-4M", 0, 0, 0, "5G2.5 / 4 m"); stock("R05.CABLE-4G1.5-8M", 0, 0, 0, "4G1.5 / 8 m");
    }
}
