using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        public enum AcInletSystem
        {
            SinglePhaseThreeWire = 3,
            ThreePhaseFiveWire = 5
        }

        public enum DrivePowerSupplyKind
        {
            SinglePhase = 2,
            ThreePhase = 3
        }

        public enum PinEdgeSide
        {
            Top,
            Bottom
        }

        public enum DriveKind
        {
            DirectOnLine,
            Reversing,
            StarDelta,
            Vfd,
            Servo
        }

        public sealed class MainAcSpdConfig
        {
            public string Tag;
            public string PartNumber;
            public string Description = "浪涌保护器 SPD";
            // Live/neutral terminal names on the SPD matching leading outgoing nets (never PE).
            public string[] InputPins;
            public string EarthPin;
            public string BackupBreakerTag;
            public string BackupBreakerPart;
            public string BackupBreakerDescription = "SPD 后备保护";
            // 0 = auto (min(3, InputPins.Length)); when set explicitly must be 1..3 and <= InputPins.Length.
            public int BackupBreakerPoles;
            public string[] BackupBreakerPins;
        }

        public sealed class MainAcInletConfig
        {
            public PointD BottomLeft;
            public PointD TopRight;
            public double GridMm = 4;
            public AcInletSystem System = AcInletSystem.ThreePhaseFiveWire;
            // 0 = auto (3 for 3P+N+PE, 2 for 1P+N+PE); 3P+N+PE requires 3, 1P+N+PE accepts 1 or 2.
            public int BreakerPoles;
            public string UpstreamTag;
            public string UpstreamDescription = "上游配电接口";
            public string UpstreamPart;
            // Conductor order: [L1, L2, L3, N, PE] for 5-wire or [L, N, PE] for 3-wire.
            public string[] UpstreamPins;
            public string CableTag;
            public string CableType;
            public string CableLength;
            public string CablePart;
            public string[] CableCores;
            public EplanApiToolkit.CableCoreMap CoreMap = new EplanApiToolkit.CableCoreMap();
            public string StripTag;
            public string StripDescription = "总进线端子排";
            public string[] Terminals;
            public string FeedTerminalPart;
            public string NeutralTerminalPart;
            public string EarthTerminalPart;
            public FunctionDefinition NeutralFunctionDefinition;
            public FunctionDefinition EarthFunctionDefinition;
            public string BreakerTag;
            public string BreakerPart;
            public string BreakerDescription = "总进线断路器";
            public string[] BreakerPins;
            public string[] OutgoingNets;
            public string[] WireColors;
            public string[] StarSourceNets;
            public MainAcSpdConfig Spd;
            public bool IncludeWarningBox = true;
            public string WarningText = "进线侧带电\n检修前隔离上游电源并验电";
            public string PinEvidence;
        }

        public sealed class AcFeederBranch
        {
            public string BreakerTag;
            public int Poles;
            public string BreakerPart;
            public string Description;
            public string[] BreakerPins;
            // Length == Poles. Each source net must exist in AcFeederCombConfig.BusNets and never be PE.
            public string[] SourceNets;
            // Length == Poles when not Spare.
            public string[] OutgoingNets;
            public string[] OutgoingColors;
            public string[] StarSourceNets;
            public bool IncludeNeutralBypass;
            public string NeutralSourceNet;
            public string NeutralOutgoingNet;
            public bool IncludePe;
            public string PeSourceNet;
            public string PeOutgoingNet;
            public bool Spare;
        }

        public sealed class AcFeederCombConfig
        {
            public PointD BottomLeft;
            public PointD TopRight;
            public double GridMm = 4;
            // Top-to-bottom horizontal bus nets, e.g. ["1L1", "1L2", "1L3", "N", "PE"] or ["1L1", "N", "PE"].
            public string[] BusNets;
            public string[] BusColors;
            public AcFeederBranch[] Branches;
            public bool ContinueBusRight;
            public double MinBranchPitchMm;
            public double MaxBranchPitchMm = 80;
            public int MaxBranchesPerPage;
            public string Plant;
            public string Location;
            public string Frame;
            public int StartPageCounter = 12;
            public int PageStep = 1;
            public string TitlePrefix = "交流馈线分配";
            public string PinEvidence;
        }

        public sealed class PlannedAcFeederPage
        {
            public int PageIndex;
            public int PageCounter;
            public string CounterText;
            public string Title;
            public int[] BranchIndices;
            public AcFeederBranch[] Branches;
            public double[] ColumnXs;
            public double MinPitchMm;
        }

        public sealed class AcFeederPagesResult
        {
            public readonly List<PlannedAcFeederPage> Plan = new List<PlannedAcFeederPage>();
            public readonly List<Page> Pages = new List<Page>();
            public readonly List<CircuitBlockResult> Blocks = new List<CircuitBlockResult>();
        }

        public sealed class DriveNetworkPort
        {
            public string PortPin;
            public string PeerNet;
            public string CableTag;
            public string CableType;
            public string Description;
            public PinEdgeSide Side = PinEdgeSide.Bottom;
            public bool IsStarSource;
        }

        public sealed class VfdBrakeResistorConfig
        {
            public string Tag;
            public string PartNumber;
            public string Description = "制动电阻";
            // Brand-agnostic drive brake terminal designations (2 or 3 pins, supplied by caller).
            public string[] DrivePins;
            public string[] ResistorPins;
        }

        public sealed class VfdControlPin
        {
            public string Pin;
            public string SignalNet;
            public string Description;
            public PinEdgeSide Side = PinEdgeSide.Top;
            public string WireColor;
            public bool IsStarSource;
        }

        public sealed class VfdDriveConfig
        {
            public PointD BottomLeft;
            public PointD TopRight;
            public double GridMm = 4;
            public DrivePowerSupplyKind PowerSupply = DrivePowerSupplyKind.ThreePhase;
            public string DriveTag;
            public string DrivePart;
            public string DriveDescription = "变频器";
            public string BreakerTag;
            public string BreakerPart;
            public string BreakerDescription = "变频器主开关";
            public string[] BreakerPins;
            public string ContactorTag;
            public string ContactorPart;
            public string[] ContactorMainPins;
            public string[] ContactorCoilPins = { "A1", "A2" };
            public string ContactorCoilCommandNet;
            public string ContactorCoilReturnNet;
            // Length 3 for ThreePhase or 2 for SinglePhase; EarthIncomingNet carries PE separately.
            public string[] PowerIncomingNets;
            public string EarthIncomingNet = "PE";
            // Brand-agnostic drive power input terminal names (e.g. R/S/T, L1/L2/L3, or L/N).
            public string[] PowerInputPins;
            public string InputEarthPin;
            // Output terminals in [U, V, W, PE] order.
            public string[] PowerOutputPins = { "U", "V", "W", "PE" };
            public VfdBrakeResistorConfig BrakeResistor;
            public VfdControlPin[] ControlPins = new VfdControlPin[0];
            public DriveNetworkPort[] NetworkPorts = new DriveNetworkPort[0];
            // Optional field terminal strip between VFD output and motor cable.
            public string StripTag;
            public string[] Terminals;
            public string FeedTerminalPart;
            public string EarthTerminalPart;
            public string CableTag;
            public string CableType;
            public string CableLength;
            public string CablePart;
            public string[] CableCores;
            public bool ShieldedMotorCable = true;
            public EplanApiToolkit.CableCoreMap CoreMap = new EplanApiToolkit.CableCoreMap();
            public string MotorTag;
            public string MotorPart;
            public string MotorDescription = "三相异步电机";
            public string[] MotorPins = { "U", "V", "W", "PE" };
            public double PowerPinPitchMm = 8;
            public double ControlPinPitchMm = 12;
            public double SectionGapMm = 16;
            public double SidePaddingMm = 8;
            public double MinBoxWidthMm = 40;
            public double BoxHeightMm = 24;
            public string PinEvidence;
        }

        public sealed class DriveBoxGeometry
        {
            public double BoxLeft;
            public double BoxRight;
            public double BoxBottom;
            public double BoxTop;
            public double BoxWidth;
            public double BoxHeight;
            public int TopPinCount;
            public int BottomPinCount;
            public double[] TopPowerPinXs;
            public double[] TopControlPowerPinXs;
            public double[] TopBrakePinXs;
            public double[] TopStoPinXs;
            public double[] TopControlPinXs;
            public double[] TopNetworkPinXs;
            public double[] BottomBrakeCommandPinXs;
            public double[] BottomPowerPinXs;
            public double[] BottomEncoderPinXs;
            public double[] BottomStoPinXs;
            public double[] BottomControlPinXs;
            public double[] BottomNetworkPinXs;
        }

        public sealed class ServoBrakeConfig
        {
            public string RelayTag;
            public string RelayPart;
            public string RelayDescription = "抱闸中间继电器";
            // Optional drive-side brake command pins (2 pins). When omitted, CoilCommandNet feeds relay A1.
            public string[] DriveBrakeCommandPins;
            public string CoilCommandNet;
            public string CoilReturnNet;
            public string[] RelayCoilPins = { "A1", "A2" };
            public string[] RelayContactPins = { "13", "14" };
            public string BrakeSupplyNet;
            public string BrakeReturnNet;
            public string BrakeCoilTag;
            public string BrakeDescription = "伺服抱闸";
            public string[] MotorBrakePins;
            // True = integrated into composite 6-core power cable; False = optional separate brake cable.
            public bool CompositePowerCable;
            public string BrakeCableTag;
            public string BrakeCableType;
            public string BrakeCableLength;
            public string BrakeCablePart;
            public string[] BrakeCableCores;
        }

        public sealed class ServoEncoderConfig
        {
            public string CableTag;
            public string CableType;
            public string CableLength;
            public string CablePart;
            public int WireCount;
            public string[] DrivePins;
            public string[] MotorEncoderPins;
            public string[] CoreIds;
            public string EncoderTag;
            public string EncoderPart;
            public string EncoderDescription = "伺服编码器";
            public bool UseStrandHarness = true;
        }

        public sealed class ServoStoConfig
        {
            public string Channel1Pin;
            public string Channel1Net;
            public string Channel2Pin;
            public string Channel2Net;
            public string[] CommonPins = new string[0];
            public string[] CommonNets = new string[0];
            public PinEdgeSide Side = PinEdgeSide.Top;
        }

        public sealed class ServoDriveConfig
        {
            public PointD BottomLeft;
            public PointD TopRight;
            public double GridMm = 4;
            public DrivePowerSupplyKind PowerSupply = DrivePowerSupplyKind.ThreePhase;
            public string DriveTag;
            public string DrivePart;
            public string DriveDescription = "伺服驱动器";
            public string BreakerTag;
            public string BreakerPart;
            public string BreakerDescription = "伺服动力断路器";
            public string[] BreakerPins;
            public string[] PowerIncomingNets;
            public string EarthIncomingNet = "PE";
            public string[] PowerInputPins;
            public string InputEarthPin;
            // Optional control supply (e.g. 24V/0V or L1C/L2C).
            public string[] ControlPowerNets;
            public string[] ControlPowerPins;
            public string ControlBreakerTag;
            public string ControlBreakerPart;
            public string[] ControlBreakerPins;
            public string[] MotorOutputPins = { "U", "V", "W", "PE" };
            public string MotorTag;
            public string MotorPart;
            public string MotorDescription = "伺服电机";
            public string[] MotorPins = { "U", "V", "W", "PE" };
            public string PowerCableTag;
            public string PowerCableType;
            public string PowerCableLength;
            public string PowerCablePart;
            public string[] PowerCableCores;
            public EplanApiToolkit.CableCoreMap CoreMap = new EplanApiToolkit.CableCoreMap();
            public ServoBrakeConfig Brake;
            public ServoEncoderConfig Encoder;
            public ServoStoConfig Sto;
            public DriveNetworkPort[] NetworkPorts = new DriveNetworkPort[0];
            public VfdControlPin[] AuxControlPins = new VfdControlPin[0];
            public double PowerPinPitchMm = 8;
            public double ControlPinPitchMm = 12;
            public double SectionGapMm = 16;
            public double SidePaddingMm = 8;
            public double MinBoxWidthMm = 48;
            public double BoxHeightMm = 24;
            public string PinEvidence;
        }

        public sealed class ReversingStarterConfig
        {
            public PointD Origin;
            public double GridMm = 4;
            public string BreakerTag;
            public string BreakerPart;
            public string ProtectionDescription = "正反转电机保护";
            public string ForwardContactorTag;
            public string ForwardContactorPart;
            public string ReverseContactorTag;
            public string ReverseContactorPart;
            public string StripTag;
            public string CableTag;
            public string CablePart;
            public string CableType;
            public string CableLength;
            public string MotorTag;
            public string MotorPart;
            public string MotorDescription;
            // L1, L2, L3, PE
            public string[] Incoming;
            public string[] BreakerPins;
            public string[] ForwardMainPins;
            public string[] ReverseMainPins;
            public string[] ForwardCoilPins = { "A1", "A2" };
            public string[] ReverseCoilPins = { "A1", "A2" };
            public string[] ForwardInterlockPins = { "21", "22" };
            public string[] ReverseInterlockPins = { "21", "22" };
            public string ForwardCommandNet;
            public string ReverseCommandNet;
            public string CoilReturnNet;
            public string[] Terminals;
            public string[] Cores;
            public string[] MotorPins = { "U", "V", "W", "PE" };
            public EplanApiToolkit.CableCoreMap CoreMap = new EplanApiToolkit.CableCoreMap();
            public string PinEvidence;
        }

        public sealed class StarDeltaStarterConfig
        {
            public PointD BottomLeft;
            public PointD TopRight;
            public double GridMm = 4;
            public string BreakerTag;
            public string BreakerPart;
            public string ProtectionDescription = "星三角降压启动保护";
            public string MainContactorTag;
            public string MainContactorPart;
            public string DeltaContactorTag;
            public string DeltaContactorPart;
            public string StarContactorTag;
            public string StarContactorPart;
            public string TimerTag;
            public string TimerPart;
            public string TimerDescription = "星三角时间继电器";
            public string StripTag;
            public string CableTag;
            public string CablePart;
            public string CableType;
            public string CableLength;
            public string MotorTag;
            public string MotorPart;
            public string MotorDescription;
            // L1, L2, L3, PE
            public string[] Incoming;
            public string[] BreakerPins;
            public string[] MainContactorPins;
            public string[] DeltaContactorPins;
            public string[] StarContactorPins;
            public string[] MainCoilPins = { "A1", "A2" };
            public string[] DeltaCoilPins = { "A1", "A2" };
            public string[] StarCoilPins = { "A1", "A2" };
            public string[] TimerCoilPins = { "A1", "A2" };
            public string[] TimerStarPins = { "15", "16" };
            public string[] TimerDeltaPins = { "25", "28" };
            public string[] StarInterlockPins = { "21", "22" };
            public string[] DeltaInterlockPins = { "21", "22" };
            public string StartCommandNet;
            public string CoilReturnNet;
            // 7 terminals / cores: 3 primary winding leads, 3 secondary winding leads, 1 PE.
            public string[] Terminals;
            public string[] Cores;
            public string[] MotorPrimaryPins = { "U1", "V1", "W1" };
            public string[] MotorSecondaryPins = { "W2", "U2", "V2" };
            public string MotorEarthPin = "PE";
            public EplanApiToolkit.CableCoreMap CoreMap = new EplanApiToolkit.CableCoreMap();
            public string PinEvidence;
        }

        public sealed class DriveBatchEntry
        {
            public DriveKind Kind;
            public string Label;
            public MotorStarterColumnConfig DirectOnLine;
            public ReversingStarterConfig Reversing;
            public StarDeltaStarterConfig StarDelta;
            public VfdDriveConfig Vfd;
            public ServoDriveConfig Servo;
        }

        public sealed class DriveBatchConfig
        {
            public string Plant;
            public string Location;
            public string Frame;
            public int StartPageCounter = 50;
            public int PageStep = 1;
            public PointD BottomLeft;
            public PointD TopRight;
            public double GridMm = 4;
            public int MaxDirectOnLinePerPage = 3;
            public int MaxReversingPerPage = 2;
            public double DirectOnLineMinPitchMm = 80;
            public double DirectOnLineMaxPitchMm = 124;
            public double ReversingMinPitchMm = 120;
            public double ReversingMaxPitchMm = 180;
            public bool GroupByKind = true;
            public DriveBatchEntry[] Entries;
        }

        public sealed class PlannedDriveSlot
        {
            public int EntryIndex;
            public DriveBatchEntry Entry;
            public double ColumnX;
            public double OriginY;
        }

        public sealed class PlannedDrivePage
        {
            public int PageCounter;
            public string CounterText;
            public DriveKind Kind;
            public string Title;
            public PlannedDriveSlot[] Slots;
            public double[] ColumnXs;
        }

        public sealed class DriveBatchBuildResult
        {
            public readonly List<PlannedDrivePage> Plan = new List<PlannedDrivePage>();
            public readonly List<Page> Pages = new List<Page>();
            public readonly List<CircuitBlockResult> Blocks = new List<CircuitBlockResult>();
        }

        public static void ValidateMainAcInletConfig(MainAcInletConfig config)
        {
            DrivePowerCore.ValidateMainAcInlet(config);
        }

        public static CircuitBlockResult AddMainAcInlet(Page page, MainAcInletConfig config)
        {
            return DrivePowerCore.BuildMainAcInlet(page, config);
        }

        public static void ValidateAcFeederCombConfig(AcFeederCombConfig config)
        {
            DrivePowerCore.ValidateAcFeederComb(config);
        }

        public static PlannedAcFeederPage[] PlanAcFeederPagination(AcFeederCombConfig config)
        {
            return DrivePowerCore.PlanAcFeederPages(config);
        }

        public static CircuitBlockResult AddAcFeederComb(Page page, AcFeederCombConfig config)
        {
            return DrivePowerCore.BuildAcFeederComb(page, config);
        }

        public static AcFeederPagesResult BuildAcFeederPages(Project project, AcFeederCombConfig config)
        {
            if (config == null) throw new ArgumentNullException("config");
            return DrivePowerCore.BuildAcFeederPageSet(project, config, config.Plant, config.Location,
                config.StartPageCounter, config.TitlePrefix, config.Frame, config.PageStep);
        }

        public static AcFeederPagesResult BuildAcFeederPages(Project project, AcFeederCombConfig config,
            string plant, string location, int startPageCounter, string titlePrefix = "交流馈线分配",
            string frame = null, int pageStep = 1)
        {
            return DrivePowerCore.BuildAcFeederPageSet(project, config, plant, location,
                startPageCounter, titlePrefix, frame, pageStep);
        }

        public static DriveBoxGeometry ComputeVfdBoxLayout(VfdDriveConfig config)
        {
            return DrivePowerCore.PlanVfdBoxGeometry(config);
        }

        public static CircuitBlockResult AddVfdDrivePage(Page page, VfdDriveConfig config)
        {
            return DrivePowerCore.BuildVfdDrive(page, config);
        }

        public static DriveBoxGeometry ComputeServoBoxLayout(ServoDriveConfig config)
        {
            return DrivePowerCore.PlanServoBoxGeometry(config);
        }

        public static CircuitBlockResult AddServoDrivePage(Page page, ServoDriveConfig config)
        {
            return DrivePowerCore.BuildServoDrive(page, config);
        }

        public static void ValidateReversingStarterConfig(ReversingStarterConfig config)
        {
            DrivePowerCore.ValidateReversingStarter(config);
        }

        public static CircuitBlockResult AddReversingStarterColumn(Page page, ReversingStarterConfig config)
        {
            return DrivePowerCore.BuildReversingStarter(page, config);
        }

        public static void ValidateStarDeltaStarterConfig(StarDeltaStarterConfig config)
        {
            DrivePowerCore.ValidateStarDeltaStarter(config);
        }

        public static CircuitBlockResult AddStarDeltaStarter(Page page, StarDeltaStarterConfig config)
        {
            return DrivePowerCore.BuildStarDeltaStarter(page, config);
        }

        public static PlannedDrivePage[] PlanDrivePagination(DriveBatchConfig config)
        {
            return DrivePowerCore.PlanDrives(config);
        }

        public static DriveBatchBuildResult BuildDrivePages(Project project, DriveBatchConfig config)
        {
            return DrivePowerCore.BuildDrives(project, config);
        }

        private static class DrivePowerCore
        {
            private const double Tolerance = 0.001;

            private static bool IsFinite(double value)
            {
                return !Double.IsNaN(value) && !Double.IsInfinity(value);
            }

            private static void RequireFinitePoint(PointD point, string paramName)
            {
                if (!IsFinite(point.X) || !IsFinite(point.Y))
                    throw new ArgumentException("Supply finite model coordinates.", paramName);
            }

            private static void RequirePositive(double value, string paramName)
            {
                if (!IsFinite(value) || value <= 0)
                    throw new ArgumentOutOfRangeException(paramName, "Supply a finite positive dimension.");
            }

            private static void RequireNonNegative(double value, string paramName)
            {
                if (!IsFinite(value) || value < 0)
                    throw new ArgumentOutOfRangeException(paramName, "Supply a finite non-negative dimension.");
            }

            private static void RequireValidArea(PointD bottomLeft, PointD topRight)
            {
                if (!IsFinite(bottomLeft.X) || !IsFinite(bottomLeft.Y) ||
                    !IsFinite(topRight.X) || !IsFinite(topRight.Y) ||
                    !(topRight.X > bottomLeft.X && topRight.Y > bottomLeft.Y))
                    throw new ArgumentException("Supply a finite positive drawing area (BottomLeft < TopRight).");
            }

            private static void RequireNames(params string[] values)
            {
                if (values == null || values.Length == 0 || values.Any(String.IsNullOrWhiteSpace))
                    throw new ArgumentException("Supply a non-empty identifier for each required field.");
            }

            private static void RequireDistinct(params string[] values)
            {
                RequireNames(values);
                if (values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Length)
                    throw new ArgumentException("Independent identifiers, pins, or nets must be distinct.");
            }

            private static void RequireList(string[] values, int expectedCount, string purpose, bool distinct = true)
            {
                if (values == null || values.Length != expectedCount)
                    throw new ArgumentException("Expected " + expectedCount + " entries for " + purpose + ".");
                if (distinct) RequireDistinct(values); else RequireNames(values);
            }

            private static bool IsProtective(string value)
            {
                if (String.IsNullOrWhiteSpace(value)) return false;
                return Regex.IsMatch(value,
                    @"(?:^|[^A-Z])(?:PEN|PE|GN[ /-]?YE|YE[ /-]?GN)(?:$|[^A-Z])|黄绿|绿黄|⏚|保护接地",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }

            private static bool IsPhaseOrNeutral(string value)
            {
                if (String.IsNullOrWhiteSpace(value)) return false;
                return Regex.IsMatch(value, @"^(?:L[1-3]|[UVW][12]?|T[1-3]|N|PEN)$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }

            private static double SnapDown(double value, double grid)
            {
                return Math.Floor(value / grid + 1e-9) * grid;
            }

            private static double SnapUp(double value, double grid)
            {
                return Math.Ceiling(value / grid - 1e-9) * grid;
            }

            private static double SnapNearest(double value, double grid)
            {
                return Math.Round(value / grid, MidpointRounding.AwayFromZero) * grid;
            }

            private static void CheckBreakerPins(string[] pins, int poles)
            {
                if (pins == null) return;
                if (pins.Length != 2 * poles)
                    throw new ArgumentException("Supply one input and one output pin designation for each breaker pole.");
                RequireDistinct(pins);
                if (pins.Any(pin => pin != pin.Trim() || IsProtective(pin)))
                    throw new ArgumentException("Breaker pins must be trimmed, distinct, and never carry PE.");
            }

            private static void CheckTerminalNumbers(string[] terminals, int count)
            {
                RequireList(terminals, count, "terminal designations");
                if (terminals.Any(t => t.IndexOfAny(new[] { ':', '+', '=', '/', '\\' }) >= 0))
                    throw new ArgumentException("Supply local terminal numbers without structure separators.");
            }

            private static PointD PinPoint(SymbolReference symbol, int index)
            {
                var function = symbol as Function;
                if (function == null && symbol is InterruptionPoint && index == 0) return symbol.Location;
                if (function == null || index < 0 || index >= function.Pins.Length)
                    throw new ArgumentException("Requested native symbol pin is unavailable.");
                var offset = function.Pins[index].Location;
                return new PointD(function.Location.X + offset.X, function.Location.Y + offset.Y);
            }

            private static int[] DirectionPins(Function function, PinBase.Directions direction, int conductorPinCount)
            {
                if (function.Pins.Length < conductorPinCount)
                    throw new InvalidOperationException("Native symbol lacks the required physical pins.");
                return Enumerable.Range(0, conductorPinCount)
                    .Where(i => function.Pins[i].Direction == direction)
                    .OrderBy(i => PinPoint(function, i).X)
                    .ToArray();
            }

            private static void AlignPin(Function function, int index, PointD target)
            {
                var actual = PinPoint(function, index);
                var origin = function.Location;
                function.Location = new PointD(origin.X + target.X - actual.X, origin.Y + target.Y - actual.Y);
            }

            private static void StripDuplicatePinLabels(Function device)
            {
                if (device == null) return;
                foreach (var label in device.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray())
                    label.Remove();
            }

            private static void ConfigurePoleDevice(Function device, int poles, PointD firstUpperPin, string[] pinNames,
                out int[] upper, out int[] lower)
            {
                int count = 2 * poles;
                upper = DirectionPins(device, PinBase.Directions.Up, count);
                lower = DirectionPins(device, PinBase.Directions.Down, count);
                if (device.Pins.Length != count || upper.Length != poles || lower.Length != poles)
                    throw new InvalidOperationException("Multi-pole power symbol requires matching upward and downward pins.");
                AlignPin(device, upper[0], firstUpperPin);
                for (int i = 0; i < poles; i++)
                {
                    var topPin = PinPoint(device, upper[i]);
                    var botPin = PinPoint(device, lower[i]);
                    if (Math.Abs(topPin.X - botPin.X) > Tolerance || topPin.Y <= botPin.Y ||
                        (i > 0 && topPin.X <= PinPoint(device, upper[i - 1]).X + Tolerance))
                        throw new InvalidOperationException("Multi-pole power device requires separated vertical pole lanes.");
                    device.Properties.FUNC_CONNECTIONDESIGNATION[upper[i] + 1] = pinNames == null
                        ? (2 * i + 1).ToString(CultureInfo.InvariantCulture) : pinNames[2 * i];
                    device.Properties.FUNC_CONNECTIONDESIGNATION[lower[i] + 1] = pinNames == null
                        ? (2 * i + 2).ToString(CultureInfo.InvariantCulture) : pinNames[2 * i + 1];
                }
                StripDuplicatePinLabels(device);
            }

            private static void ConfigureVerticalTwoPin(Function device, string[] pins, PointD upperPinTarget)
            {
                int top = DirectionPins(device, PinBase.Directions.Up, 2).Single();
                int bottom = DirectionPins(device, PinBase.Directions.Down, 2).Single();
                device.Properties.FUNC_CONNECTIONDESIGNATION[top + 1] = pins[0];
                device.Properties.FUNC_CONNECTIONDESIGNATION[bottom + 1] = pins[1];
                AlignPin(device, top, upperPinTarget);
                if (Math.Abs(PinPoint(device, bottom).X - upperPinTarget.X) > Tolerance)
                    throw new InvalidOperationException("Selected two-pin symbol requires a vertical native pin pair.");
                StripDuplicatePinLabels(device);
            }

            private static void PlaceCornerBetween(Page page, PointD previous, PointD corner, PointD next)
            {
                bool firstVertical = Math.Abs(previous.X - corner.X) < Tolerance;
                bool firstHorizontal = Math.Abs(previous.Y - corner.Y) < Tolerance;
                bool secondVertical = Math.Abs(next.X - corner.X) < Tolerance;
                bool secondHorizontal = Math.Abs(next.Y - corner.Y) < Tolerance;
                if (firstVertical == firstHorizontal || secondVertical == secondHorizontal || firstVertical == secondVertical)
                    throw new ArgumentException("A native corner requires two non-zero perpendicular segments.");
                AddCorner(page, corner,
                    previous.X > corner.X + Tolerance || next.X > corner.X + Tolerance,
                    previous.Y > corner.Y + Tolerance || next.Y > corner.Y + Tolerance);
            }

            private static void FanLanes(Page page, PointD[] from, PointD[] to)
            {
                if (from.Length != to.Length || from.Length == 0)
                    throw new ArgumentException("Lane fan-out requires equal non-empty endpoint arrays.");
                int count = from.Length;
                double ceiling = from.Min(p => p.Y);
                double floor = to.Max(p => p.Y);
                if (ceiling <= floor + Tolerance)
                    throw new InvalidOperationException("Insufficient vertical clearance between connected rows.");
                for (int i = 1; i < count; i++)
                {
                    if (from[i].X <= from[i - 1].X + Tolerance || to[i].X <= to[i - 1].X + Tolerance)
                        throw new InvalidOperationException("Conductor lanes must stay strictly ordered left-to-right.");
                }
                for (int i = 0; i < count; i++)
                {
                    if (Math.Abs(from[i].X - to[i].X) <= Tolerance) continue;
                    int level = to[i].X > from[i].X ? i + 1 : count - i;
                    double y = floor + (ceiling - floor) * level / (count + 1);
                    var a = new PointD(from[i].X, y);
                    var b = new PointD(to[i].X, y);
                    PlaceCornerBetween(page, from[i], a, b);
                    PlaceCornerBetween(page, a, b, to[i]);
                }
            }

            private static void AttachOptionalPart(Function function, string partNumber, string articleVariant = "1")
            {
                if (function == null || String.IsNullOrWhiteSpace(partNumber)) return;
                string variant = String.IsNullOrWhiteSpace(articleVariant) ? "1" : articleVariant;
                try { function.AddArticleReference(partNumber, variant, 1); }
                catch (CannotAddArticleException)
                {
                    function.Properties.FUNC_ARTICLE_PARTNR[1] = partNumber;
                    function.Properties.FUNC_ARTICLE_VARIANT[1] = variant;
                    function.Properties.FUNC_ARTICLE_COUNT[1] = 1;
                }
            }

            private static void SetShortVisibleNameSafe(Function function, string fullTag)
            {
                if (function == null || String.IsNullOrWhiteSpace(fullTag)) return;
                int plus = fullTag.IndexOf('+');
                string visible = plus >= 0 ? fullTag.Substring(plus) : fullTag;
                var prop = function.GetType().GetProperty("VisibleName");
                if (prop != null && prop.CanWrite)
                {
                    prop.SetValue(function, visible, null);
                    if (!String.Equals(function.Name, fullTag, StringComparison.Ordinal))
                        function.Name = fullTag;
                }
            }

            private static Function PlaceBoxPin(Page page, CircuitBlockResult result, string deviceTag, string pinName,
                PointD boundaryPoint, bool facesUp, string portKey)
            {
                var pin = PlaceDevice(page, deviceTag, "SPECIAL", "DCP", facesUp ? 0 : 2, boundaryPoint,
                    pins: new[] { pinName }, main: false);
                if (pin.Pins[0].Direction != (facesUp ? PinBase.Directions.Up : PinBase.Directions.Down))
                    throw new InvalidOperationException("Native DCP pin variant does not face the expected lane.");
                AlignPin(pin, 0, boundaryPoint);
                pin.SwitchLocalPropertyPlacements(true);
                foreach (var label in pin.PropertyPlacements.ToArray())
                    label.Remove();
                PointD pinOffset = pin.Pins[0].Location;
                var pinProp = new AnyPropertyId { AsInt = 20022, Index = 1 };
                EplanApiToolkit.AppendProperty(pin, pinProp,
                    new PointD(pinOffset.X, pinOffset.Y + (facesUp ? -4.2 : 6.2)), 1.5,
                    facesUp ? G.TextBase.JustificationType.TopCenter : G.TextBase.JustificationType.BottomCenter);
                result.Functions.Add(pin);
                if (!String.IsNullOrWhiteSpace(portKey))
                    result.Ports[portKey] = PinPoint(pin, 0);
                return pin;
            }

            private static Function PlaceNetworkPortPin(Page page, CircuitBlockResult result, string deviceTag,
                DriveNetworkPort port, PointD boundaryPoint, double leadLength, string portKey)
            {
                bool top = port.Side == PinEdgeSide.Top;
                var socket = PlaceDevice(page, deviceTag, "SPECIAL", "NWB1CPPO", top ? 0 : 2, boundaryPoint,
                    description: port.Description, pins: new[] { port.PortPin }, main: false);
                if (socket.Pins[0].Direction != (top ? PinBase.Directions.Up : PinBase.Directions.Down))
                    throw new InvalidOperationException("Native NWB1CPPO variant does not face the expected lane.");
                AlignPin(socket, 0, boundaryPoint);
                socket.SwitchLocalPropertyPlacements(true);
                foreach (var label in socket.PropertyPlacements)
                    label.IsVisible = label.DisplayedProperty.AsInt == 20022;
                result.Functions.Add(socket);
                var pinPos = PinPoint(socket, 0);
                result.Ports[portKey] = pinPos;
                var refPos = new PointD(pinPos.X, top ? pinPos.Y + leadLength : pinPos.Y - leadLength);
                var ip = top
                    ? AddInterruptionUp(page, port.PeerNet, refPos, port.IsStarSource)
                    : AddInterruptionDown(page, port.PeerNet, refPos, port.IsStarSource);
                result.Interruptions.Add(ip);
                result.Ports[portKey + ".ref"] = ip.Location;
                if (!String.IsNullOrWhiteSpace(port.CableTag))
                {
                    double midY = (pinPos.Y + refPos.Y) / 2.0;
                    string cableType = String.IsNullOrWhiteSpace(port.CableType) ? "ETH" : port.CableType;
                    var cable = AddCableDefinition(page, port.CableTag, new PointD(pinPos.X - 2, midY),
                        new PointD(pinPos.X + 2, midY), true, cableType, null, 1, port.Description);
                    result.Cables.Add(cable);
                }
                return socket;
            }

            private static Terminal PlaceAlignedTerminal(Page page, CircuitBlockResult result, string stripTag,
                string designation, PointD topPinTarget, TerminalKind kind, string description,
                FunctionDefinition functionDefinition, string partNumber, bool neutralFallback)
            {
                TerminalKind effectiveKind = kind == TerminalKind.Neutral && functionDefinition == null && neutralFallback
                    ? TerminalKind.FeedThrough : kind;
                var terminal = AddTerminal(page, stripTag, designation, topPinTarget, effectiveKind,
                    description: description, functionDefinition: functionDefinition);
                int up = DirectionPins(terminal, PinBase.Directions.Up, 2).Single();
                int down = DirectionPins(terminal, PinBase.Directions.Down, 2).Single();
                AlignPin(terminal, up, topPinTarget);
                if (Math.Abs(PinPoint(terminal, down).X - topPinTarget.X) > Tolerance)
                    throw new InvalidOperationException("Terminal symbol requires vertically aligned through-pins.");
                if (kind == TerminalKind.Neutral && functionDefinition == null && neutralFallback)
                {
                    terminal.Pins[up].PinPotential = Eplan.EplApi.Base.Enums.PinPotentialType.N;
                    terminal.Pins[down].PinPotential = Eplan.EplApi.Base.Enums.PinPotentialType.N;
                }
                AttachOptionalPart(terminal, partNumber);
                result.Terminals.Add(terminal);
                return terminal;
            }

            private static InterruptionPoint PlaceReference(Page page, CircuitBlockResult result, string portKey,
                string net, PointD pos, PinBase.Directions arrowDirection, bool isStarSource = false)
            {
                InterruptionPoint point;
                switch (arrowDirection)
                {
                    case PinBase.Directions.Up: point = AddInterruptionUp(page, net, pos, isStarSource); break;
                    case PinBase.Directions.Down: point = AddInterruptionDown(page, net, pos, isStarSource); break;
                    case PinBase.Directions.Left: point = AddInterruptionLeft(page, net, pos, isStarSource); break;
                    case PinBase.Directions.Right: point = AddInterruptionRight(page, net, pos, isStarSource); break;
                    default: throw new ArgumentOutOfRangeException("arrowDirection");
                }
                result.Interruptions.Add(point);
                if (!String.IsNullOrWhiteSpace(portKey))
                    result.Ports[portKey] = point.Location;
                return point;
            }

            private static void PlaceHorizontalWireLabel(Page page, string designation, PointD at, string color)
            {
                var cdp = AddWireNumber(page, designation, at, color);
                foreach (var placement in cdp.PropertyPlacements.Where(p => p.IsVisible && p.DisplayedProperty.AsInt == 31011))
                {
                    placement.Location = new PointD(0, 1);
                    placement.Justification = G.TextBase.JustificationType.BottomCenter;
                }
            }

            private static void PlaceCableCoreMarkers(Page page, Cable cable, double[] xs, double markerY,
                string[] cores, EplanApiToolkit.CableCoreMap coreMap)
            {
                for (int i = 0; i < xs.Length; i++)
                {
                    var marker = (ConnectionDefinitionPoint)PlaceSymbol(page, "CDPNG", 0, new PointD(xs[i], markerY));
                    marker.Name = cable.Name;
                    marker.IsMainFunction = false;
                    if (coreMap != null) coreMap.Add(marker, cores[i]);
                    marker.SwitchLocalPropertyPlacements(true);
                    foreach (var prop in marker.PropertyPlacements.ToArray()) prop.Remove();
                }
            }

            private static void FormatNewStrandCores(Page page, HashSet<string> priorIds,
                EplanApiToolkit.Strand[] strands, double topY)
            {
                var coreLookup = strands.ToDictionary(s => s.Designation, s => s.Core, StringComparer.Ordinal);
                var created = page.AllPlacements.OfType<StrandConnector>()
                    .Where(s => !priorIds.Contains(s.ObjectIdentifier.ToString()) &&
                                (s.SymbolVariant.SymbolName == "COST" || s.SymbolVariant.SymbolName == "TST"))
                    .ToArray();
                foreach (var connector in created)
                {
                    string designation = connector.Properties.STRANDCONNECTOR_DESIGNATION;
                    string core;
                    if (!coreLookup.TryGetValue(designation, out core)) continue;
                    if (!connector.UseLocalPropertyPlacements) connector.SwitchLocalPropertyPlacements(true);
                    foreach (var label in connector.PropertyPlacements.ToArray()) label.Remove();
                    if (Math.Abs(connector.Location.Y - topY) > Tolerance) continue;
                    connector.Properties.STRANDCONNECTOR_DESCRIPTION = core;
                    EplanApiToolkit.AppendProperty(connector, Properties.StrandConnector.STRANDCONNECTOR_DESCRIPTION,
                        new PointD(1.2, 1.3), 1.45, G.TextBase.JustificationType.BottomLeft);
                }
            }

            private static Cable PlaceTrackedStrandCable(Page page, CircuitBlockResult result, string cableTag,
                double topY, double bottomY, EplanApiToolkit.Strand[] strands, string cableType, int wireCount,
                EplanApiToolkit.CableCoreMap coreMap, string partNumber, string length, string description,
                double labelRightX)
            {
                var orderedXs = strands.Select(s => s.X).OrderBy(v => v).ToArray();
                int mid = orderedXs.Length / 2;
                double trunkX = (orderedXs[mid - 1] + orderedXs[mid]) / 2.0;
                if (orderedXs.Any(v => Math.Abs(v - trunkX) < Tolerance))
                    trunkX = (orderedXs[0] + orderedXs[1]) / 2.0;
                var existing = new HashSet<string>(page.AllPlacements.OfType<StrandConnector>()
                    .Select(s => s.ObjectIdentifier.ToString()), StringComparer.Ordinal);
                var cable = AddStrandCable(page, cableTag, topY, bottomY, trunkX, strands, cableType,
                    wireCount, coreMap, partNumber, length: length, description: description);
                result.Cables.Add(cable);
                bool trunkHandled = false;
                DriveRegisterCableCrossingHook(page, cable, new PointD(trunkX, cable.Location.Y), null, coreMap, ref trunkHandled);
                cable.SwitchLocalPropertyPlacements(true);
                foreach (var old in cable.PropertyPlacements.ToArray()) old.Remove();
                ArrangeLeftLabels(cable, labelRightX - cable.Location.X, (topY + bottomY) / 2.0 - cable.Location.Y);
                FormatNewStrandCores(page, existing, strands, topY);
                return cable;
            }

            private static PointD[] PlaceMotorWithPe(Page page, CircuitBlockResult result, string motorTag,
                string description, string partNumber, string[] motorPins, PointD uPinTarget, double[] upperLanes,
                double peLaneX, double lowerStrandY, double labelRightX)
            {
                var motor = AddMotor3Phase(page, motorTag, uPinTarget, description, partNumber);
                if (String.IsNullOrWhiteSpace(partNumber))
                    MarkPending(motor, description, new PointD(6, -4));
                result.Functions.Add(motor);
                for (int i = 0; i < 4; i++)
                    motor.Properties.FUNC_CONNECTIONDESIGNATION[i + 1] = motorPins[i];
                StripDuplicatePinLabels(motor);
                AlignPin(motor, 0, uPinTarget);
                if (motor.Pins.Take(3).Any(p => p.Direction != PinBase.Directions.Up))
                    throw new InvalidOperationException("Use an M3_1 variant with upward U/V/W pins.");
                var ends = Enumerable.Range(0, 4).Select(i => PinPoint(motor, i)).ToArray();
                ArrangeLeftLabels(motor, labelRightX - motor.Location.X, 4);
                var upperPts = upperLanes.Take(3).Select(x => new PointD(x, lowerStrandY)).ToArray();
                FanLanes(page, upperPts, ends.Take(3).ToArray());

                var pe = ends[3];
                var peDir = motor.Pins[3].Direction;
                var onPe = new PointD(peLaneX, lowerStrandY);
                if (peDir == PinBase.Directions.Left || peDir == PinBase.Directions.Right)
                {
                    if (Math.Abs(pe.X - peLaneX) > Tolerance)
                        PlaceCornerBetween(page, onPe, new PointD(peLaneX, pe.Y), pe);
                }
                else if (peDir == PinBase.Directions.Up || peDir == PinBase.Directions.Down)
                {
                    if (Math.Abs(pe.X - peLaneX) > Tolerance)
                    {
                        double bendY = peDir == PinBase.Directions.Up
                            ? Math.Min(lowerStrandY - 2, pe.Y + 6) : pe.Y - 8;
                        var a = new PointD(peLaneX, bendY);
                        var b = new PointD(pe.X, bendY);
                        PlaceCornerBetween(page, onPe, a, b);
                        PlaceCornerBetween(page, a, b, pe);
                    }
                }
                else
                    throw new InvalidOperationException("Unsupported native PE pin direction on motor symbol.");
                result.Ports["motor.PE"] = pe;
                return ends;
            }

            // =========================================================================
            // 1. Main AC Inlet (3P+N+PE / 1P+N+PE)
            // =========================================================================

            internal static int ValidateMainAcInlet(MainAcInletConfig c)
            {
                if (c == null) throw new ArgumentNullException("config");
                RequireValidArea(c.BottomLeft, c.TopRight);
                RequirePositive(c.GridMm, "GridMm");
                if (!Enum.IsDefined(typeof(AcInletSystem), c.System))
                    throw new ArgumentOutOfRangeException("System", "Select ThreePhaseFiveWire or SinglePhaseThreeWire.");

                int count = (int)c.System;
                int poles = c.BreakerPoles == 0 ? (count == 5 ? 3 : 2) : c.BreakerPoles;
                if (count == 5 && poles != 3)
                    throw new ArgumentException("ThreePhaseFiveWire inlet requires a 3-pole main breaker (FA3).");
                if (count == 3 && (poles < 1 || poles > 2))
                    throw new ArgumentException("SinglePhaseThreeWire inlet requires a 2-pole (FA2) or 1-pole (FA1) main breaker.");

                var tags = new List<string> { c.UpstreamTag, c.CableTag, c.StripTag, c.BreakerTag };
                if (c.Spd != null)
                {
                    tags.Add(c.Spd.Tag);
                    if (!String.IsNullOrWhiteSpace(c.Spd.BackupBreakerTag))
                        tags.Add(c.Spd.BackupBreakerTag);
                }
                RequireDistinct(tags.ToArray());
                RequireNames(c.UpstreamDescription, c.CableType, c.StripDescription, c.BreakerDescription);
                if (c.IncludeWarningBox && String.IsNullOrWhiteSpace(c.WarningText))
                    throw new ArgumentException("Supply warning box text when IncludeWarningBox is enabled.");

                RequireList(c.UpstreamPins, count, "UpstreamPins");
                RequireList(c.CableCores, count, "CableCores");
                CheckTerminalNumbers(c.Terminals, count);
                RequireList(c.OutgoingNets, count, "OutgoingNets");
                CheckBreakerPins(c.BreakerPins, poles);

                if (c.WireColors != null)
                    RequireList(c.WireColors, count, "WireColors", distinct: false);

                // Validate PE isolation: last index only.
                int peIdx = count - 1;
                if (!IsProtective(c.OutgoingNets[peIdx]))
                    throw new ArgumentException("The final outgoing net of a main AC inlet must be PE.");
                if (IsPhaseOrNeutral(c.Terminals[peIdx]) || IsPhaseOrNeutral(c.CableCores[peIdx]))
                    throw new ArgumentException("Assign a dedicated PE terminal and core to the protective earth conductor.");
                for (int i = 0; i < peIdx; i++)
                {
                    if (IsProtective(c.OutgoingNets[i]) || IsProtective(c.UpstreamPins[i]) ||
                        IsProtective(c.CableCores[i]) || IsProtective(c.Terminals[i]))
                        throw new ArgumentException("Keep protective earth strictly on the final conductor path only.");
                }

                if (c.StarSourceNets != null && c.StarSourceNets.Length > 0)
                {
                    RequireDistinct(c.StarSourceNets);
                    foreach (var star in c.StarSourceNets)
                    {
                        if (!c.OutgoingNets.Contains(star, StringComparer.OrdinalIgnoreCase))
                            throw new ArgumentException("StarSourceNet '" + star + "' does not match any OutgoingNet.");
                    }
                }

                if (c.Spd != null)
                {
                    var spd = c.Spd;
                    RequireNames(spd.Tag, spd.Description, spd.EarthPin);
                    if (spd.InputPins == null || spd.InputPins.Length < 1 || spd.InputPins.Length > peIdx)
                        throw new ArgumentException("SPD InputPins must cover 1.." + peIdx + " live/neutral conductors.");
                    RequireDistinct(spd.InputPins.Concat(new[] { spd.EarthPin }).ToArray());
                    if (spd.InputPins.Any(IsProtective))
                        throw new ArgumentException("SPD InputPins must not include PE; use EarthPin instead.");
                    if (!String.IsNullOrWhiteSpace(spd.BackupBreakerTag))
                    {
                        int backupPoles = spd.BackupBreakerPoles == 0
                            ? Math.Min(3, spd.InputPins.Length) : spd.BackupBreakerPoles;
                        if (backupPoles < 1 || backupPoles > 3 || backupPoles > spd.InputPins.Length)
                            throw new ArgumentException("SPD backup breaker poles must be 1..3 and not exceed SPD InputPins.");
                        CheckBreakerPins(spd.BackupBreakerPins, backupPoles);
                    }
                }

                if (c.CoreMap == null)
                    throw new ArgumentNullException("config.CoreMap");

                return poles;
            }

            internal static CircuitBlockResult BuildMainAcInlet(Page page, MainAcInletConfig config)
            {
                if (page == null) throw new ArgumentNullException("page");
                int poles = ValidateMainAcInlet(config);
                int count = (int)config.System;
                int peIdx = count - 1;
                int neutralIdx = count - 2;

                double grid = config.GridMm;
                double left = SnapUp(config.BottomLeft.X, grid);
                double right = SnapDown(config.TopRight.X, grid);
                double bottom = SnapUp(config.BottomLeft.Y, grid);
                double top = SnapDown(config.TopRight.Y, grid);
                if (top - bottom < 38 * grid || right - left < 44 * grid)
                    throw new ArgumentException("Main AC inlet needs more frame area; enlarge the frame or adjust margins.");

                double boxTop = top - grid;
                double boxBottom = top - 6 * grid;
                double cableY = top - 10 * grid;
                double terminalY = top - 14 * grid;
                double breakerY = top - 20 * grid;
                double busStep = (top - bottom >= 48 * grid) ? 3 * grid : 2 * grid;
                double busBaseY = bottom + 2 * grid;
                var busYs = Enumerable.Range(0, count).Select(i => busBaseY + i * busStep).ToArray();

                double mainStartX = SnapNearest(left + (right - left) * (config.Spd != null ? 0.28 : 0.34), grid);
                if (mainStartX < left + 16 * grid) mainStartX = left + 16 * grid;

                var result = new CircuitBlockResult();

                // Main breaker (FA3 / FA2 / FA1)
                var breaker = AddBreaker(page, config.BreakerTag, new PointD(mainStartX, breakerY), poles,
                    config.BreakerPart, config.BreakerDescription, config.BreakerPins,
                    pendingArticle: String.IsNullOrWhiteSpace(config.BreakerPart));
                int[] brkUp, brkDown;
                ConfigurePoleDevice(breaker, poles, new PointD(mainStartX, breakerY), config.BreakerPins, out brkUp, out brkDown);
                result.Functions.Add(breaker);

                // Derive exact conductor X lanes from placed breaker pole pins + bypassed N/PE lanes
                var xs = new double[count];
                for (int i = 0; i < poles; i++)
                    xs[i] = PinPoint(breaker, brkUp[i]).X;
                double bypassPitch = poles > 1
                    ? Math.Max(3 * grid, SnapUp(xs[poles - 1] - xs[poles - 2], grid))
                    : 3 * grid;
                for (int i = poles; i < count; i++)
                    xs[i] = xs[poles - 1] + (i - poles + 1) * bypassPitch;

                if (PinPoint(breaker, brkDown[0]).Y <= busYs[peIdx] + 2 * grid)
                    throw new ArgumentException("Insufficient vertical clearance between main breaker and horizontal bus lanes.");

                ArrangeLeftLabels(breaker, xs[0] - breaker.Location.X - 10, 4);

                // Upstream distribution interface box
                var upstreamBox = AddDeviceBox(page, config.UpstreamTag,
                    new PointD(xs[0] - 2 * grid, boxBottom), new PointD(xs[peIdx] + 2 * grid, boxTop),
                    config.UpstreamDescription, config.UpstreamPart);
                SetShortVisibleNameSafe(upstreamBox, config.UpstreamTag);
                if (String.IsNullOrWhiteSpace(config.UpstreamPart))
                    MarkPending(upstreamBox, config.UpstreamDescription, new PointD(2, -3));
                else
                {
                    upstreamBox.SwitchLocalPropertyPlacements(true);
                    foreach (var old in upstreamBox.PropertyPlacements.ToArray()) old.Remove();
                    double boxRelLeft = xs[0] - 2 * grid - upstreamBox.Location.X;
                    double boxRelTop = boxTop - upstreamBox.Location.Y;
                    EplanApiToolkit.AppendProperty(upstreamBox, new AnyPropertyId { AsInt = 20010 },
                        new PointD(boxRelLeft + 2.5, boxRelTop - 1.5), 1.65, G.TextBase.JustificationType.TopLeft);
                    EplanApiToolkit.AppendProperty(upstreamBox, Properties.Function.FUNC_TEXT,
                        new PointD(boxRelLeft + 2.5, boxRelTop - 5.2), 1.55, G.TextBase.JustificationType.TopLeft);
                    AnyPropertyId upPart = Properties.Function.FUNC_ARTICLE_PARTNR;
                    upPart.Index = 1;
                    EplanApiToolkit.AppendProperty(upstreamBox, upPart,
                        new PointD(xs[peIdx] + 2 * grid - upstreamBox.Location.X - 2.5, boxRelTop - 1.5), 1.45,
                        G.TextBase.JustificationType.TopRight);
                }
                result.Functions.Add(upstreamBox);

                // Terminal strip definition (populated after terminals when FinalizeTerminalStripHook is linked)
                TerminalStrip earlyStrip = null;

                // Per-conductor upstream pin, terminal, corner
                for (int i = 0; i < count; i++)
                {
                    PlaceBoxPin(page, result, config.UpstreamTag, config.UpstreamPins[i],
                        new PointD(xs[i], boxBottom), false, "upstream:" + config.UpstreamPins[i]);

                    TerminalKind kind = i == peIdx ? TerminalKind.ProtectiveEarth
                        : (i == neutralIdx ? TerminalKind.Neutral : TerminalKind.FeedThrough);
                    string tPart = i == peIdx ? config.EarthTerminalPart
                        : (i == neutralIdx ? config.NeutralTerminalPart : config.FeedTerminalPart);
                    FunctionDefinition tDef = i == peIdx ? config.EarthFunctionDefinition
                        : (i == neutralIdx ? config.NeutralFunctionDefinition : null);
                    var term = PlaceAlignedTerminal(page, result, config.StripTag, config.Terminals[i],
                        new PointD(xs[i], terminalY), kind, null, tDef, tPart, true);
                    result.Ports["terminal:" + config.Terminals[i]] = PinPoint(term, 0);

                    AddCorner(page, new PointD(xs[i], busYs[i]), true, true);
                }

                bool stripHandled = false;
                DriveFinalizeTerminalStripHook(page, config.StripTag, result.Terminals,
                    config.FeedTerminalPart, config.NeutralTerminalPart, config.EarthTerminalPart,
                    config.StripDescription, ref earlyStrip, ref stripHandled);
                if (!stripHandled)
                    earlyStrip = AddTerminalStrip(page, config.StripTag, new PointD(xs[0] - 2 * grid, terminalY), config.StripDescription);
                if (earlyStrip != null) result.Functions.Add(earlyStrip);

                // Incoming main cable + native CABDL crossing bindings
                string cableDesc = String.IsNullOrWhiteSpace(config.CableLength)
                    ? config.CableType : config.CableType + " / " + config.CableLength + " m";
                var cable = AddCableDefinition(page, config.CableTag,
                    new PointD(xs[0] - grid, cableY), new PointD(xs[peIdx] + grid, cableY),
                    true, config.CableType, config.CableLength, count, cableDesc, config.CablePart);
                SetShortVisibleNameSafe(cable, config.CableTag);
                cable.SwitchLocalPropertyPlacements(true);
                foreach (var old in cable.PropertyPlacements.ToArray()) old.Remove();
                EplanApiToolkit.AppendProperty(cable, new AnyPropertyId { AsInt = 20010 },
                    new PointD(-3.5, 3.2), 1.65, G.TextBase.JustificationType.MiddleRight);
                EplanApiToolkit.AppendProperty(cable, Properties.Function.FUNC_TEXT,
                    new PointD(-3.5, -0.4), 1.55, G.TextBase.JustificationType.TopRight);
                result.Cables.Add(cable);
                bool cableHookHandled = false;
                for (int i = 0; i < xs.Length; i++)
                {
                    bool oneHandled = false;
                    DriveRegisterCableCrossingHook(page, cable, new PointD(xs[i], cableY),
                        config.CableCores[i], config.CoreMap, ref oneHandled);
                    if (oneHandled) cableHookHandled = true;
                }
                if (!cableHookHandled)
                    PlaceCableCoreMarkers(page, cable, xs, cableY - grid * 0.5, config.CableCores, config.CoreMap);

                double exitX = config.Spd != null ? right - 4 * grid : Math.Max(xs[peIdx] + 24 * grid, right - 14 * grid);
                double wireX = exitX - 6 * grid;

                // Optional Surge Protection Device (SPD) tapping UP from horizontal bus lanes
                if (config.Spd != null)
                {
                    var spd = config.Spd;
                    int spdInputs = spd.InputPins.Length;
                    double spdStartX = SnapUp(xs[peIdx] + 6 * grid, grid);
                    var spdXs = new double[spdInputs + 1];
                    double spdBoxBottom;

                    if (!String.IsNullOrWhiteSpace(spd.BackupBreakerTag))
                    {
                        int backupPoles = spd.BackupBreakerPoles == 0
                            ? Math.Min(3, spdInputs) : spd.BackupBreakerPoles;
                        double backupY = busYs[peIdx] + 6 * grid;
                        var spdBrk = AddBreaker(page, spd.BackupBreakerTag, new PointD(spdStartX, backupY),
                            backupPoles, spd.BackupBreakerPart, spd.BackupBreakerDescription, spd.BackupBreakerPins,
                            pendingArticle: String.IsNullOrWhiteSpace(spd.BackupBreakerPart));
                        int[] bUp, bDown;
                        ConfigurePoleDevice(spdBrk, backupPoles, new PointD(spdStartX, backupY),
                            spd.BackupBreakerPins, out bUp, out bDown);
                        result.Functions.Add(spdBrk);
                        if (PinPoint(spdBrk, bDown[0]).Y <= busYs[peIdx] + Tolerance)
                            throw new ArgumentException("Insufficient vertical clearance between SPD backup breaker and bus lanes.");
                        for (int k = 0; k < backupPoles; k++)
                            spdXs[k] = PinPoint(spdBrk, bUp[k]).X;
                        double step = backupPoles > 1
                            ? Math.Max(2 * grid, SnapUp(spdXs[backupPoles - 1] - spdXs[backupPoles - 2], grid))
                            : 2 * grid;
                        for (int k = backupPoles; k < spdInputs + 1; k++)
                            spdXs[k] = spdXs[backupPoles - 1] + (k - backupPoles + 1) * step;
                        ArrangeLeftLabels(spdBrk, spdXs[0] - spdBrk.Location.X - 5, 4);
                        spdBoxBottom = backupY + 5 * grid;
                    }
                    else
                    {
                        for (int k = 0; k < spdInputs + 1; k++)
                            spdXs[k] = spdStartX + k * 2 * grid;
                        spdBoxBottom = busYs[peIdx] + 4 * grid;
                    }

                    double spdBoxRight = spdXs[spdInputs] + 2 * grid;
                    double spdBoxTop = spdBoxBottom + 5 * grid;
                    if (spdBoxRight >= wireX - 2 * grid || spdBoxTop >= top)
                        throw new ArgumentException("Insufficient frame area for optional SPD; enlarge frame.");

                    var spdBox = AddDeviceBox(page, spd.Tag,
                        new PointD(spdXs[0] - 2 * grid, spdBoxBottom), new PointD(spdBoxRight, spdBoxTop),
                        spd.Description, spd.PartNumber);
                    if (String.IsNullOrWhiteSpace(spd.PartNumber))
                        MarkPending(spdBox, spd.Description, new PointD(2, -3));
                    result.Functions.Add(spdBox);

                    for (int k = 0; k < spdInputs; k++)
                    {
                        PlaceBoxPin(page, result, spd.Tag, spd.InputPins[k],
                            new PointD(spdXs[k], spdBoxBottom), false, "spd:" + spd.InputPins[k]);
                        AddTee(page, new PointD(spdXs[k], busYs[k]), TeeStem.Up);
                    }
                    PlaceBoxPin(page, result, spd.Tag, spd.EarthPin,
                        new PointD(spdXs[spdInputs], spdBoxBottom), false, "spd:" + spd.EarthPin);
                    AddTee(page, new PointD(spdXs[spdInputs], busYs[peIdx]), TeeStem.Up);
                }

                // Wire numbers + right-facing outgoing interruption points
                for (int i = 0; i < count; i++)
                {
                    string net = config.OutgoingNets[i];
                    string color = config.WireColors != null ? config.WireColors[i] : StandardWireColor(net);
                    bool isStar = config.StarSourceNets != null &&
                        config.StarSourceNets.Contains(net, StringComparer.OrdinalIgnoreCase);
                    PlaceHorizontalWireLabel(page, net, new PointD(wireX, busYs[i]), color);
                    PlaceReference(page, result, "out:" + net, net, new PointD(exitX, busYs[i]),
                        PinBase.Directions.Right, isStar);
                }

                // Live incoming side warning box
                if (config.IncludeWarningBox)
                {
                    double warnLeft = left + grid;
                    double warnRight = Math.Min(xs[0] - 4 * grid, warnLeft + 16 * grid);
                    double warnBottom = busBaseY;
                    double warnTop = Math.Min(breakerY - 3 * grid, warnBottom + 9 * grid);
                    if (warnRight > warnLeft + 6 * grid && warnTop > warnBottom + 4 * grid)
                        AddWarningBox(page, new PointD(warnLeft, warnBottom), new PointD(warnRight, warnTop),
                            config.WarningText, 2.0);
                }

                return result;
            }

            // =========================================================================
            // 2. AC Feeder Comb (Mixed 3P / 2P / 1P with AutoColumns + Auto Pagination)
            // =========================================================================

            internal static void ValidateAcFeederComb(AcFeederCombConfig c)
            {
                if (c == null) throw new ArgumentNullException("config");
                RequireValidArea(c.BottomLeft, c.TopRight);
                RequirePositive(c.GridMm, "GridMm");
                RequireNonNegative(c.MinBranchPitchMm, "MinBranchPitchMm");
                RequirePositive(c.MaxBranchPitchMm, "MaxBranchPitchMm");
                if (c.MinBranchPitchMm > 0 && c.MaxBranchPitchMm < c.MinBranchPitchMm)
                    throw new ArgumentOutOfRangeException("MaxBranchPitchMm");
                if (c.MaxBranchesPerPage < 0)
                    throw new ArgumentOutOfRangeException("MaxBranchesPerPage");
                if (c.PageStep < 1)
                    throw new ArgumentOutOfRangeException("PageStep");

                if (c.BusNets == null || c.BusNets.Length < 2)
                    throw new ArgumentException("Supply at least two distinct horizontal bus nets.");
                RequireDistinct(c.BusNets);
                if (c.BusColors != null)
                    RequireList(c.BusColors, c.BusNets.Length, "BusColors", distinct: false);

                if (c.Branches == null || c.Branches.Length == 0 || c.Branches.Any(b => b == null))
                    throw new ArgumentException("Supply at least one AC feeder branch.");

                RequireDistinct(c.Branches.Select(b => b.BreakerTag).ToArray());

                foreach (var branch in c.Branches)
                {
                    if (branch.Poles < 1 || branch.Poles > 3)
                        throw new ArgumentOutOfRangeException("Poles", "Each AC feeder branch breaker must have 1, 2, or 3 poles.");
                    CheckBreakerPins(branch.BreakerPins, branch.Poles);
                    RequireList(branch.SourceNets, branch.Poles, "Branch.SourceNets");
                    foreach (var src in branch.SourceNets)
                    {
                        if (IsProtective(src))
                            throw new ArgumentException("Protective earth must never pass through a feeder breaker: " + branch.BreakerTag);
                        if (!c.BusNets.Contains(src, StringComparer.OrdinalIgnoreCase))
                            throw new ArgumentException("Source net '" + src + "' is not present in BusNets.");
                    }

                    if (!branch.Spare)
                    {
                        RequireNames(branch.Description);
                        RequireList(branch.OutgoingNets, branch.Poles, "Branch.OutgoingNets");
                        if (branch.OutgoingNets.Any(IsProtective))
                            throw new ArgumentException("Breaker outgoing poles must not carry protective earth.");
                        if (branch.OutgoingColors != null)
                            RequireList(branch.OutgoingColors, branch.Poles, "Branch.OutgoingColors", distinct: false);
                        if (branch.StarSourceNets != null && branch.StarSourceNets.Length > 0)
                        {
                            RequireDistinct(branch.StarSourceNets);
                            var allOut = new List<string>(branch.OutgoingNets);
                            if (branch.IncludeNeutralBypass && !String.IsNullOrWhiteSpace(branch.NeutralOutgoingNet))
                                allOut.Add(branch.NeutralOutgoingNet);
                            if (branch.IncludePe && !String.IsNullOrWhiteSpace(branch.PeOutgoingNet))
                                allOut.Add(branch.PeOutgoingNet);
                            foreach (var s in branch.StarSourceNets)
                                if (!allOut.Contains(s, StringComparer.OrdinalIgnoreCase))
                                    throw new ArgumentException("StarSourceNet '" + s + "' not found on branch " + branch.BreakerTag);
                        }
                    }

                    if (branch.IncludeNeutralBypass)
                    {
                        RequireNames(branch.NeutralSourceNet, branch.NeutralOutgoingNet);
                        if (IsProtective(branch.NeutralSourceNet) || IsProtective(branch.NeutralOutgoingNet))
                            throw new ArgumentException("Neutral bypass must not carry PE.");
                        if (!c.BusNets.Contains(branch.NeutralSourceNet, StringComparer.OrdinalIgnoreCase))
                            throw new ArgumentException("NeutralSourceNet '" + branch.NeutralSourceNet + "' is not present in BusNets.");
                        if (branch.SourceNets.Contains(branch.NeutralSourceNet, StringComparer.OrdinalIgnoreCase))
                            throw new ArgumentException("Neutral bypass net duplicates a switched breaker pole on " + branch.BreakerTag);
                    }

                    if (branch.IncludePe)
                    {
                        RequireNames(branch.PeSourceNet, branch.PeOutgoingNet);
                        if (!IsProtective(branch.PeSourceNet) || !IsProtective(branch.PeOutgoingNet))
                            throw new ArgumentException("PE bypass requires protective earth net designations.");
                        if (!c.BusNets.Contains(branch.PeSourceNet, StringComparer.OrdinalIgnoreCase))
                            throw new ArgumentException("PeSourceNet '" + branch.PeSourceNet + "' is not present in BusNets.");
                    }
                }
            }

            private static double ComputeRequiredBranchPitch(IEnumerable<AcFeederBranch> branches, AcFeederCombConfig config)
            {
                double grid = config.GridMm;
                double maxWidth = 0;
                foreach (var b in branches)
                {
                    int extraLanes = (b.IncludeNeutralBypass ? 1 : 0) + (b.IncludePe ? 1 : 0);
                    double poleSpan = (b.Poles == 1 ? 0 : (b.Poles == 2 ? 4 * grid : 4 * grid)) + extraLanes * 2 * grid;
                    double width = poleSpan + 8 * grid; // left label + right breathing clearance
                    if (width > maxWidth) maxWidth = width;
                }
                double floorPitch = Math.Max(maxWidth, config.MinBranchPitchMm);
                return SnapUp(floorPitch, grid);
            }

            internal static PlannedAcFeederPage[] PlanAcFeederPages(AcFeederCombConfig config)
            {
                ValidateAcFeederComb(config);
                double grid = config.GridMm;
                double left = SnapUp(config.BottomLeft.X, grid);
                double right = SnapDown(config.TopRight.X, grid);
                double busAreaLeft = left + 8 * grid;
                double busAreaRight = right - (config.ContinueBusRight ? 8 * grid : 6 * grid);
                if (busAreaRight <= busAreaLeft)
                    throw new ArgumentException("AC feeder comb frame is too narrow for horizontal bus rails.");

                var pages = new List<PlannedAcFeederPage>();
                int startIdx = 0;
                int pageNum = 0;
                while (startIdx < config.Branches.Length)
                {
                    int bestCount = 0;
                    double[] bestCols = null;
                    double bestPitch = 0;
                    int upperLimit = config.Branches.Length - startIdx;
                    if (config.MaxBranchesPerPage > 0)
                        upperLimit = Math.Min(upperLimit, config.MaxBranchesPerPage);

                    for (int count = 1; count <= upperLimit; count++)
                    {
                        var slice = config.Branches.Skip(startIdx).Take(count).ToArray();
                        double minPitch = ComputeRequiredBranchPitch(slice, config);
                        double maxPitch = Math.Max(minPitch, SnapUp(config.MaxBranchPitchMm, grid));
                        try
                        {
                            var cols = AutoColumns(busAreaLeft, busAreaRight, count, grid, minPitch, maxPitch, 2 * grid);
                            bestCount = count;
                            bestCols = cols;
                            bestPitch = minPitch;
                        }
                        catch (ArgumentException)
                        {
                            break;
                        }
                    }

                    if (bestCount == 0)
                        throw new ArgumentException("Not even a single AC feeder branch fits inside the specified frame width.");

                    var chosenBranches = config.Branches.Skip(startIdx).Take(bestCount).ToArray();
                    var indices = Enumerable.Range(startIdx, bestCount).ToArray();
                    int counter = config.StartPageCounter + pageNum * config.PageStep;
                    string prefix = String.IsNullOrWhiteSpace(config.TitlePrefix) ? "交流馈线分配" : config.TitlePrefix;
                    pages.Add(new PlannedAcFeederPage
                    {
                        PageIndex = pageNum,
                        PageCounter = counter,
                        CounterText = counter.ToString(CultureInfo.InvariantCulture),
                        Title = prefix,
                        BranchIndices = indices,
                        Branches = chosenBranches,
                        ColumnXs = bestCols,
                        MinPitchMm = bestPitch
                    });
                    startIdx += bestCount;
                    pageNum++;
                }

                if (pages.Count > 1)
                {
                    for (int i = 0; i < pages.Count; i++)
                        pages[i].Title = pages[i].Title + " (" + (i + 1).ToString(CultureInfo.InvariantCulture) + "/" +
                            pages.Count.ToString(CultureInfo.InvariantCulture) + ")";
                }
                return pages.ToArray();
            }

            internal static CircuitBlockResult BuildAcFeederComb(Page page, AcFeederCombConfig config)
            {
                if (page == null) throw new ArgumentNullException("page");
                ValidateAcFeederComb(config);
                double grid = config.GridMm;
                double left = SnapUp(config.BottomLeft.X, grid);
                double right = SnapDown(config.TopRight.X, grid);
                double bottom = SnapUp(config.BottomLeft.Y, grid);
                double top = SnapDown(config.TopRight.Y, grid);

                int busCount = config.BusNets.Length;
                double busStep = 2 * grid;
                if (top - bottom < (busCount * 2 + 24) * grid)
                    throw new ArgumentException("Insufficient vertical height for AC feeder comb.");

                double busAreaLeft = left + 8 * grid;
                double busAreaRight = right - (config.ContinueBusRight ? 8 * grid : 6 * grid);
                double minPitch = ComputeRequiredBranchPitch(config.Branches, config);
                double maxPitch = Math.Max(minPitch, SnapUp(config.MaxBranchPitchMm, grid));
                var columns = AutoColumns(busAreaLeft, busAreaRight, config.Branches.Length, grid, minPitch, maxPitch, 2 * grid);

                double topBusY = top - 3 * grid;
                var busYs = Enumerable.Range(0, busCount).Select(i => topBusY - i * busStep).ToArray();
                double lowestBusY = busYs[busCount - 1];
                double breakerY = lowestBusY - 8 * grid;
                double wireY = breakerY - 9 * grid;
                double exitBaseY = bottom + 8 * grid;
                if (wireY <= exitBaseY + 2 * grid)
                    throw new ArgumentException("Insufficient vertical lane space below feeder breakers.");

                var result = new CircuitBlockResult();
                var tapRecords = new List<Tuple<int, double>>();
                var branchPoleXs = new double[config.Branches.Length][];
                var branchNeutralXs = new double?[config.Branches.Length];
                var branchPeXs = new double?[config.Branches.Length];
                var breakers = new Function[config.Branches.Length];
                var brkDownPins = new int[config.Branches.Length][];

                // First pass: place all branch breakers and gather exact native pole X positions
                for (int b = 0; b < config.Branches.Length; b++)
                {
                    var branch = config.Branches[b];
                    string desc = branch.Spare ? "备用" : branch.Description;
                    var brk = AddBreaker(page, branch.BreakerTag, new PointD(columns[b], breakerY), branch.Poles,
                        branch.BreakerPart, desc, branch.BreakerPins,
                        pendingArticle: String.IsNullOrWhiteSpace(branch.BreakerPart));
                    int[] up, down;
                    ConfigurePoleDevice(brk, branch.Poles, new PointD(columns[b], breakerY), branch.BreakerPins, out up, out down);
                    result.Functions.Add(brk);
                    breakers[b] = brk;
                    brkDownPins[b] = down;

                    var poleXs = new double[branch.Poles];
                    for (int p = 0; p < branch.Poles; p++)
                    {
                        poleXs[p] = PinPoint(brk, up[p]).X;
                        int busIdx = FindNetIndex(config.BusNets, branch.SourceNets[p]);
                        tapRecords.Add(Tuple.Create(busIdx, poleXs[p]));
                    }
                    branchPoleXs[b] = poleXs;
                    ArrangeLeftLabels(brk, poleXs[0] - brk.Location.X - 5, 4);

                    double nextAuxX = poleXs[branch.Poles - 1] + 2 * grid;
                    if (branch.IncludeNeutralBypass)
                    {
                        branchNeutralXs[b] = nextAuxX;
                        tapRecords.Add(Tuple.Create(FindNetIndex(config.BusNets, branch.NeutralSourceNet), nextAuxX));
                        nextAuxX += 2 * grid;
                    }
                    if (branch.IncludePe)
                    {
                        branchPeXs[b] = nextAuxX;
                        tapRecords.Add(Tuple.Create(FindNetIndex(config.BusNets, branch.PeSourceNet), nextAuxX));
                    }
                }

                // Determine rightmost tap on each horizontal bus bar
                var maxTapByBus = new Dictionary<int, double>();
                foreach (var tap in tapRecords)
                {
                    double current;
                    if (!maxTapByBus.TryGetValue(tap.Item1, out current) || tap.Item2 > current)
                        maxTapByBus[tap.Item1] = tap.Item2;
                }

                // Place left (and optional right continuation) bus interruption points
                double leftBusX = left + 2 * grid;
                double rightBusX = right - 2 * grid;
                for (int i = 0; i < busCount; i++)
                {
                    bool used = maxTapByBus.ContainsKey(i);
                    if (!used && !config.ContinueBusRight) continue;
                    string busNet = config.BusNets[i];
                    PlaceReference(page, result, "bus.in:" + busNet, busNet, new PointD(leftBusX, busYs[i]),
                        PinBase.Directions.Left);
                    string busColor = config.BusColors != null ? config.BusColors[i] : StandardWireColor(busNet);
                    PlaceHorizontalWireLabel(page, busNet, new PointD(leftBusX + 4 * grid, busYs[i]), busColor);
                    if (config.ContinueBusRight)
                    {
                        PlaceReference(page, result, "bus.out:" + busNet, busNet, new PointD(rightBusX, busYs[i]),
                            PinBase.Directions.Right);
                    }
                }

                // Place tees/corners on horizontal bus + bottom wire numbers & outgoing interruptions
                double colPitch = columns.Length > 1 ? columns[1] - columns[0] : (busAreaRight - busAreaLeft);
                for (int b = 0; b < config.Branches.Length; b++)
                {
                    var branch = config.Branches[b];
                    var poleXs = branchPoleXs[b];
                    for (int p = 0; p < branch.Poles; p++)
                    {
                        int busIdx = FindNetIndex(config.BusNets, branch.SourceNets[p]);
                        PlaceBusTap(page, poleXs[p], busYs[busIdx], !config.ContinueBusRight &&
                            Math.Abs(poleXs[p] - maxTapByBus[busIdx]) < Tolerance);

                        if (!branch.Spare)
                        {
                            string outNet = branch.OutgoingNets[p];
                            string color = branch.OutgoingColors != null ? branch.OutgoingColors[p] : StandardWireColor(outNet);
                            bool isStar = branch.StarSourceNets != null &&
                                branch.StarSourceNets.Contains(outNet, StringComparer.OrdinalIgnoreCase);
                            double refY = exitBaseY - p * grid;
                            AddWireNumber(page, outNet, new PointD(poleXs[p], wireY), color);
                            PlaceReference(page, result, "branch:" + outNet, outNet, new PointD(poleXs[p], refY),
                                PinBase.Directions.Down, isStar);
                        }
                        else
                        {
                            result.Ports["spare:" + branch.BreakerTag + ":" + (p + 1)] = PinPoint(breakers[b], brkDownPins[b][p]);
                        }
                    }

                    if (branch.IncludeNeutralBypass && branchNeutralXs[b].HasValue)
                    {
                        double nx = branchNeutralXs[b].Value;
                        int nBus = FindNetIndex(config.BusNets, branch.NeutralSourceNet);
                        PlaceBusTap(page, nx, busYs[nBus], !config.ContinueBusRight &&
                            Math.Abs(nx - maxTapByBus[nBus]) < Tolerance);
                        bool isStar = branch.StarSourceNets != null &&
                            branch.StarSourceNets.Contains(branch.NeutralOutgoingNet, StringComparer.OrdinalIgnoreCase);
                        AddWireNumber(page, branch.NeutralOutgoingNet, new PointD(nx, wireY), "LBU");
                        PlaceReference(page, result, "branch:" + branch.NeutralOutgoingNet, branch.NeutralOutgoingNet,
                            new PointD(nx, exitBaseY - branch.Poles * grid), PinBase.Directions.Down, isStar);
                    }

                    if (branch.IncludePe && branchPeXs[b].HasValue)
                    {
                        double px = branchPeXs[b].Value;
                        int pBus = FindNetIndex(config.BusNets, branch.PeSourceNet);
                        PlaceBusTap(page, px, busYs[pBus], !config.ContinueBusRight &&
                            Math.Abs(px - maxTapByBus[pBus]) < Tolerance);
                        bool isStar = branch.StarSourceNets != null &&
                            branch.StarSourceNets.Contains(branch.PeOutgoingNet, StringComparer.OrdinalIgnoreCase);
                        AddWireNumber(page, branch.PeOutgoingNet, new PointD(px, wireY), "GNYE");
                        PlaceReference(page, result, "branch:" + branch.PeOutgoingNet, branch.PeOutgoingNet,
                            new PointD(px, exitBaseY - (branch.Poles + (branch.IncludeNeutralBypass ? 1 : 0)) * grid),
                            PinBase.Directions.Down, isStar);
                    }

                    string caption = branch.Spare ? "备用" : branch.Description;
                    if (!String.IsNullOrWhiteSpace(caption))
                    {
                        var rotation = ShouldRotateLabel90(colPitch, caption.Length);
                        var text = AddZoneLabel(page, caption, new PointD(poleXs[0] + 1.5, bottom + grid));
                        if (rotation.Rotate90) text.Rotation = Math.PI / 2.0;
                    }
                }

                return result;
            }

            private static void PlaceBusTap(Page page, double x, double busY, bool terminateRightmost)
            {
                var pt = new PointD(x, busY);
                if (terminateRightmost) AddCorner(page, pt, false, false);
                else AddTee(page, pt, TeeStem.Down);
            }

            private static int FindNetIndex(string[] busNets, string target)
            {
                for (int i = 0; i < busNets.Length; i++)
                    if (String.Equals(busNets[i], target, StringComparison.OrdinalIgnoreCase))
                        return i;
                throw new ArgumentException("Bus net not found: " + target);
            }

            internal static AcFeederPagesResult BuildAcFeederPageSet(Project project, AcFeederCombConfig config,
                string plant, string location, int startPageCounter, string titlePrefix, string frame, int pageStep)
            {
                if (project == null) throw new ArgumentNullException("project");
                if (config == null) throw new ArgumentNullException("config");
                var planConfig = CloneAcFeederConfig(config, config.Branches, config.ContinueBusRight);
                planConfig.StartPageCounter = startPageCounter;
                planConfig.PageStep = pageStep;
                planConfig.TitlePrefix = String.IsNullOrWhiteSpace(titlePrefix) ? config.TitlePrefix : titlePrefix;
                var planned = PlanAcFeederPages(planConfig);

                var output = new AcFeederPagesResult();
                for (int i = 0; i < planned.Length; i++)
                {
                    var item = planned[i];
                    var page = CreatePage(project, plant, location, item.CounterText, item.Title, frame: frame);
                    bool continueRight = config.ContinueBusRight || i < planned.Length - 1;
                    var sliceConfig = CloneAcFeederConfig(planConfig, item.Branches, continueRight);
                    var block = BuildAcFeederComb(page, sliceConfig);
                    output.Plan.Add(item);
                    output.Pages.Add(page);
                    output.Blocks.Add(block);
                }
                return output;
            }

            private static AcFeederCombConfig CloneAcFeederConfig(AcFeederCombConfig source,
                AcFeederBranch[] branches, bool continueRight)
            {
                return new AcFeederCombConfig
                {
                    BottomLeft = source.BottomLeft,
                    TopRight = source.TopRight,
                    GridMm = source.GridMm,
                    BusNets = source.BusNets,
                    BusColors = source.BusColors,
                    Branches = branches,
                    ContinueBusRight = continueRight,
                    MinBranchPitchMm = source.MinBranchPitchMm,
                    MaxBranchPitchMm = source.MaxBranchPitchMm,
                    MaxBranchesPerPage = source.MaxBranchesPerPage,
                    Plant = source.Plant,
                    Location = source.Location,
                    Frame = source.Frame,
                    StartPageCounter = source.StartPageCounter,
                    PageStep = source.PageStep,
                    TitlePrefix = source.TitlePrefix,
                    PinEvidence = source.PinEvidence
                };
            }

            // =========================================================================
            // 3. Brand-Agnostic VFD Single-Page Builder (Dynamic Elastic Box Sizing)
            // =========================================================================

            private static void ValidateVfdConfig(VfdDriveConfig c)
            {
                if (c == null) throw new ArgumentNullException("config");
                RequireValidArea(c.BottomLeft, c.TopRight);
                RequirePositive(c.GridMm, "GridMm");
                RequirePositive(c.PowerPinPitchMm, "PowerPinPitchMm");
                RequirePositive(c.ControlPinPitchMm, "ControlPinPitchMm");
                RequirePositive(c.SectionGapMm, "SectionGapMm");
                RequirePositive(c.SidePaddingMm, "SidePaddingMm");
                RequirePositive(c.MinBoxWidthMm, "MinBoxWidthMm");
                RequirePositive(c.BoxHeightMm, "BoxHeightMm");
                if (!Enum.IsDefined(typeof(DrivePowerSupplyKind), c.PowerSupply))
                    throw new ArgumentOutOfRangeException("PowerSupply");

                int powerCount = (int)c.PowerSupply;
                var deviceTags = new List<string> { c.BreakerTag, c.DriveTag, c.CableTag, c.MotorTag };
                if (!String.IsNullOrWhiteSpace(c.ContactorTag)) deviceTags.Add(c.ContactorTag);
                if (!String.IsNullOrWhiteSpace(c.StripTag)) deviceTags.Add(c.StripTag);
                if (c.BrakeResistor != null) deviceTags.Add(c.BrakeResistor.Tag);
                RequireDistinct(deviceTags.ToArray());

                RequireNames(c.DriveDescription, c.BreakerDescription, c.CableType, c.MotorDescription,
                    c.EarthIncomingNet, c.InputEarthPin);
                if (!IsProtective(c.EarthIncomingNet))
                    throw new ArgumentException("EarthIncomingNet must carry a protective earth designation.");

                RequireList(c.PowerIncomingNets, powerCount, "PowerIncomingNets");
                RequireList(c.PowerInputPins, powerCount, "PowerInputPins");
                if (c.PowerIncomingNets.Any(IsProtective) || c.PowerInputPins.Any(IsProtective))
                    throw new ArgumentException("PowerIncomingNets and PowerInputPins must not carry PE; use EarthIncomingNet / InputEarthPin.");
                CheckBreakerPins(c.BreakerPins, powerCount);

                if (!String.IsNullOrWhiteSpace(c.ContactorTag))
                {
                    if (c.ContactorMainPins != null) CheckBreakerPins(c.ContactorMainPins, powerCount);
                    RequireList(c.ContactorCoilPins, 2, "ContactorCoilPins");
                    RequireDistinct(c.ContactorCoilCommandNet, c.ContactorCoilReturnNet);
                    if (c.ContactorMainPins != null)
                        RequireDistinct(c.ContactorMainPins.Concat(c.ContactorCoilPins).ToArray());
                }

                RequireList(c.PowerOutputPins, 4, "PowerOutputPins");
                RequireList(c.MotorPins, 4, "MotorPins");
                RequireList(c.CableCores, 4, "CableCores");
                if (c.PowerOutputPins.Take(3).Any(IsProtective) || c.MotorPins.Take(3).Any(IsProtective) ||
                    c.CableCores.Take(3).Any(IsProtective) || !IsProtective(c.MotorPins[3]) ||
                    IsPhaseOrNeutral(c.CableCores[3]))
                    throw new ArgumentException("Keep PE strictly on the 4th output/motor/cable conductor.");

                if (!String.IsNullOrWhiteSpace(c.StripTag))
                {
                    CheckTerminalNumbers(c.Terminals, 4);
                    if (c.Terminals.Take(3).Any(IsProtective) || IsPhaseOrNeutral(c.Terminals[3]))
                        throw new ArgumentException("Keep PE strictly on the 4th field terminal.");
                }

                var topPins = new List<string>(c.PowerInputPins);
                topPins.Add(c.InputEarthPin);
                var bottomPins = new List<string>(c.PowerOutputPins);

                if (c.BrakeResistor != null)
                {
                    var br = c.BrakeResistor;
                    RequireNames(br.Tag, br.Description);
                    if (br.DrivePins == null || br.DrivePins.Length < 2 || br.DrivePins.Length > 3)
                        throw new ArgumentException("BrakeResistor.DrivePins requires 2 or 3 distinct pins.");
                    RequireDistinct(br.DrivePins);
                    if (br.ResistorPins != null)
                        RequireList(br.ResistorPins, br.DrivePins.Length, "BrakeResistor.ResistorPins");
                    topPins.AddRange(br.DrivePins);
                }

                var controls = c.ControlPins ?? new VfdControlPin[0];
                foreach (var ctrl in controls)
                {
                    if (ctrl == null) throw new ArgumentException("VfdControlPin entries must not be null.");
                    if (!Enum.IsDefined(typeof(PinEdgeSide), ctrl.Side))
                        throw new ArgumentOutOfRangeException("Side");
                    RequireNames(ctrl.Pin, ctrl.SignalNet);
                    if (ctrl.Side == PinEdgeSide.Top) topPins.Add(ctrl.Pin);
                    else bottomPins.Add(ctrl.Pin);
                }

                var networks = c.NetworkPorts ?? new DriveNetworkPort[0];
                foreach (var net in networks)
                {
                    if (net == null) throw new ArgumentException("DriveNetworkPort entries must not be null.");
                    if (!Enum.IsDefined(typeof(PinEdgeSide), net.Side))
                        throw new ArgumentOutOfRangeException("Side");
                    RequireNames(net.PortPin, net.PeerNet);
                    if (net.Side == PinEdgeSide.Top) topPins.Add(net.PortPin);
                    else bottomPins.Add(net.PortPin);
                }

                RequireDistinct(topPins.ToArray());
                RequireDistinct(bottomPins.ToArray());
                if (c.CoreMap == null) throw new ArgumentNullException("config.CoreMap");
            }

            internal static DriveBoxGeometry PlanVfdBoxGeometry(VfdDriveConfig config)
            {
                ValidateVfdConfig(config);
                double grid = config.GridMm;
                double powerPitch = SnapUp(config.PowerPinPitchMm, grid);
                double controlPitch = SnapUp(config.ControlPinPitchMm, grid);
                double sectionGap = SnapUp(config.SectionGapMm, grid);
                double sidePad = SnapUp(config.SidePaddingMm, grid);
                double boxHeight = SnapUp(config.BoxHeightMm, grid);

                int powerCount = (int)config.PowerSupply;
                var controls = config.ControlPins ?? new VfdControlPin[0];
                var networks = config.NetworkPorts ?? new DriveNetworkPort[0];
                var topControls = controls.Where(p => p.Side == PinEdgeSide.Top).ToArray();
                var bottomControls = controls.Where(p => p.Side == PinEdgeSide.Bottom).ToArray();
                var topNetworks = networks.Where(p => p.Side == PinEdgeSide.Top).ToArray();
                var bottomNetworks = networks.Where(p => p.Side == PinEdgeSide.Bottom).ToArray();

                // Relative X layout on TOP edge
                double cursor = sidePad;
                var topPowerRel = new double[powerCount + 1];
                for (int i = 0; i < powerCount; i++)
                    topPowerRel[i] = cursor + i * powerPitch;
                topPowerRel[powerCount] = topPowerRel[powerCount - 1] + powerPitch + grid;
                cursor = topPowerRel[powerCount];

                double[] topBrakeRel = new double[0];
                if (config.BrakeResistor != null)
                {
                    int bCount = config.BrakeResistor.DrivePins.Length;
                    cursor += sectionGap;
                    topBrakeRel = new double[bCount];
                    for (int i = 0; i < bCount; i++)
                        topBrakeRel[i] = cursor + i * powerPitch;
                    cursor = topBrakeRel[bCount - 1];
                }

                double[] topCtrlRel = new double[0];
                if (topControls.Length > 0)
                {
                    cursor += sectionGap;
                    topCtrlRel = new double[topControls.Length];
                    for (int i = 0; i < topControls.Length; i++)
                        topCtrlRel[i] = cursor + i * controlPitch;
                    cursor = topCtrlRel[topControls.Length - 1];
                }

                double[] topNetRel = new double[0];
                if (topNetworks.Length > 0)
                {
                    cursor += sectionGap;
                    topNetRel = new double[topNetworks.Length];
                    for (int i = 0; i < topNetworks.Length; i++)
                        topNetRel[i] = cursor + i * controlPitch;
                    cursor = topNetRel[topNetworks.Length - 1];
                }
                double topWidth = cursor + sidePad;

                // Relative X layout on BOTTOM edge
                cursor = sidePad;
                var bottomPowerRel = new double[4];
                for (int i = 0; i < 3; i++)
                    bottomPowerRel[i] = cursor + i * powerPitch;
                bottomPowerRel[3] = bottomPowerRel[2] + powerPitch + grid;
                cursor = bottomPowerRel[3];

                double[] bottomCtrlRel = new double[0];
                if (bottomControls.Length > 0)
                {
                    cursor += sectionGap;
                    bottomCtrlRel = new double[bottomControls.Length];
                    for (int i = 0; i < bottomControls.Length; i++)
                        bottomCtrlRel[i] = cursor + i * controlPitch;
                    cursor = bottomCtrlRel[bottomControls.Length - 1];
                }

                double[] bottomNetRel = new double[0];
                if (bottomNetworks.Length > 0)
                {
                    cursor += sectionGap;
                    bottomNetRel = new double[bottomNetworks.Length];
                    for (int i = 0; i < bottomNetworks.Length; i++)
                        bottomNetRel[i] = cursor + i * controlPitch;
                    cursor = bottomNetRel[bottomNetworks.Length - 1];
                }
                double bottomWidth = cursor + sidePad;

                double boxWidth = SnapUp(Math.Max(config.MinBoxWidthMm, Math.Max(topWidth, bottomWidth)), grid);
                bool hasContactor = !String.IsNullOrWhiteSpace(config.ContactorTag);
                double leftMargin = 6 * grid;
                double rightMargin = hasContactor ? 10 * grid : 3 * grid;
                double usableLeft = SnapUp(config.BottomLeft.X + leftMargin, grid);
                double usableRight = SnapDown(config.TopRight.X - rightMargin, grid);
                if (boxWidth > usableRight - usableLeft + Tolerance)
                    throw new ArgumentException("Computed VFD box width (" + boxWidth.ToString(CultureInfo.InvariantCulture) +
                        " mm) exceeds usable page width (" + (usableRight - usableLeft).ToString(CultureInfo.InvariantCulture) + " mm).");

                double boxLeft = SnapNearest(usableLeft + (usableRight - usableLeft - boxWidth) / 2.0, grid);
                boxLeft = Math.Max(usableLeft, Math.Min(usableRight - boxWidth, boxLeft));
                double bottom = SnapUp(config.BottomLeft.Y, grid);
                double top = SnapDown(config.TopRight.Y, grid);
                bool hasStrip = !String.IsNullOrWhiteSpace(config.StripTag);
                double needAbove = hasContactor ? 17 * grid : 12 * grid;
                double needBelow = hasStrip ? 17 * grid : 13 * grid;
                if (top - bottom < boxHeight + needAbove + needBelow)
                    throw new ArgumentException("Insufficient vertical frame height for VFD drive page.");
                double minBottom = bottom + needBelow;
                double maxBottom = top - boxHeight - needAbove;
                double boxBottom = SnapNearest((minBottom + maxBottom) / 2.0, grid);
                boxBottom = Math.Max(minBottom, Math.Min(maxBottom, boxBottom));
                double boxTop = boxBottom + boxHeight;

                return new DriveBoxGeometry
                {
                    BoxLeft = boxLeft,
                    BoxRight = boxLeft + boxWidth,
                    BoxBottom = boxBottom,
                    BoxTop = boxTop,
                    BoxWidth = boxWidth,
                    BoxHeight = boxHeight,
                    TopPinCount = topPowerRel.Length + topBrakeRel.Length + topCtrlRel.Length + topNetRel.Length,
                    BottomPinCount = bottomPowerRel.Length + bottomCtrlRel.Length + bottomNetRel.Length,
                    TopPowerPinXs = ShiftXs(topPowerRel, boxLeft),
                    TopControlPowerPinXs = new double[0],
                    TopBrakePinXs = ShiftXs(topBrakeRel, boxLeft),
                    TopStoPinXs = new double[0],
                    TopControlPinXs = ShiftXs(topCtrlRel, boxLeft),
                    TopNetworkPinXs = ShiftXs(topNetRel, boxLeft),
                    BottomBrakeCommandPinXs = new double[0],
                    BottomPowerPinXs = ShiftXs(bottomPowerRel, boxLeft),
                    BottomEncoderPinXs = new double[0],
                    BottomStoPinXs = new double[0],
                    BottomControlPinXs = ShiftXs(bottomCtrlRel, boxLeft),
                    BottomNetworkPinXs = ShiftXs(bottomNetRel, boxLeft)
                };
            }

            private static double[] ShiftXs(double[] relativeXs, double offset)
            {
                var shifted = new double[relativeXs.Length];
                for (int i = 0; i < relativeXs.Length; i++) shifted[i] = relativeXs[i] + offset;
                return shifted;
            }

            internal static CircuitBlockResult BuildVfdDrive(Page page, VfdDriveConfig config)
            {
                if (page == null) throw new ArgumentNullException("page");
                var geo = PlanVfdBoxGeometry(config);
                double grid = config.GridMm;
                int powerCount = (int)config.PowerSupply;
                bool hasContactor = !String.IsNullOrWhiteSpace(config.ContactorTag);
                var result = new CircuitBlockResult();

                // Main VFD BoxedDevice with dynamic elastic width
                var vfdBox = AddDeviceBox(page, config.DriveTag,
                    new PointD(geo.BoxLeft, geo.BoxBottom), new PointD(geo.BoxRight, geo.BoxTop),
                    config.DriveDescription, config.DrivePart);
                if (String.IsNullOrWhiteSpace(config.DrivePart))
                    MarkPending(vfdBox, config.DriveDescription, new PointD(2, -3));
                ArrangeLeftLabels(vfdBox, geo.BoxLeft - vfdBox.Location.X - 5,
                    (geo.BoxTop + geo.BoxBottom) / 2.0 - vfdBox.Location.Y + 3);
                result.Functions.Add(vfdBox);
                result.Ports["drive.box.left"] = new PointD(geo.BoxLeft, geo.BoxBottom);
                result.Ports["drive.box.right"] = new PointD(geo.BoxRight, geo.BoxTop);

                // Top power input pins on VFD box
                var vfdTopInPts = new PointD[powerCount];
                for (int i = 0; i < powerCount; i++)
                {
                    var p = PlaceBoxPin(page, result, config.DriveTag, config.PowerInputPins[i],
                        new PointD(geo.TopPowerPinXs[i], geo.BoxTop), true, "vfd.in:" + config.PowerInputPins[i]);
                    vfdTopInPts[i] = PinPoint(p, 0);
                }
                double peInX = geo.TopPowerPinXs[powerCount];
                PlaceBoxPin(page, result, config.DriveTag, config.InputEarthPin,
                    new PointD(peInX, geo.BoxTop), true, "vfd.in:" + config.InputEarthPin);

                // Upstream breaker (+ optional contactor)
                double breakerY = geo.BoxTop + (hasContactor ? 11 : 6) * grid;
                var breaker = AddBreaker(page, config.BreakerTag, new PointD(geo.TopPowerPinXs[0], breakerY),
                    powerCount, config.BreakerPart, config.BreakerDescription, config.BreakerPins,
                    pendingArticle: String.IsNullOrWhiteSpace(config.BreakerPart));
                int[] brkUp, brkDown;
                ConfigurePoleDevice(breaker, powerCount, new PointD(geo.TopPowerPinXs[0], breakerY),
                    config.BreakerPins, out brkUp, out brkDown);
                ArrangeLeftLabels(breaker, geo.BoxLeft - breaker.Location.X - 5, 4);
                result.Functions.Add(breaker);

                // Incoming phase & PE interruption references above breaker
                double refTopY = breakerY + 6 * grid;
                for (int i = 0; i < powerCount; i++)
                {
                    var upPt = PinPoint(breaker, brkUp[i]);
                    double ry = refTopY - i * 2 * grid;
                    if (ry <= upPt.Y + grid) ry = upPt.Y + 2 * grid + (powerCount - 1 - i) * grid;
                    PlaceReference(page, result, "in.phase." + (i + 1), config.PowerIncomingNets[i],
                        new PointD(upPt.X, ry), PinBase.Directions.Up);
                    AddWireNumber(page, config.PowerIncomingNets[i], new PointD(upPt.X, (upPt.Y + ry) / 2.0));
                }
                PlaceReference(page, result, "in.PE", config.EarthIncomingNet,
                    new PointD(peInX, refTopY), PinBase.Directions.Up);
                AddWireNumber(page, config.EarthIncomingNet, new PointD(peInX, breakerY), "GNYE");

                var brkOutPts = brkDown.Select(idx => PinPoint(breaker, idx)).ToArray();
                if (hasContactor)
                {
                    double kmY = geo.BoxTop + 5 * grid;
                    PointD[] kmInPts, kmOutPts;
                    PlacePowerContactor(page, result, config.ContactorTag, config.ContactorMainPins, powerCount,
                        new PointD(geo.TopPowerPinXs[0], kmY), geo.BoxLeft - 5, out kmInPts, out kmOutPts);
                    FanLanes(page, brkOutPts, kmInPts);
                    FanLanes(page, kmOutPts, vfdTopInPts);

                    // Contactor coil to the right of VFD box
                    double coilX = geo.BoxRight + 6 * grid;
                    double coilY = geo.BoxTop + 6 * grid;
                    var coil = AddCoil(page, config.ContactorTag, new PointD(coilX, coilY),
                        "变频器进线接触器线圈", config.ContactorPart);
                    if (String.IsNullOrWhiteSpace(config.ContactorPart))
                        MarkPending(coil, "变频器进线接触器线圈", new PointD(6, -4));
                    ConfigureVerticalTwoPin(coil, config.ContactorCoilPins, new PointD(coilX, coilY));
                    ArrangeLeftLabels(coil, -6, 4);
                    result.Functions.Add(coil);
                    PlaceReference(page, result, "km.coil.cmd", config.ContactorCoilCommandNet,
                        new PointD(coilX, coilY + 6 * grid), PinBase.Directions.Up);
                    PlaceReference(page, result, "km.coil.ret", config.ContactorCoilReturnNet,
                        new PointD(coilX, coilY - 6 * grid), PinBase.Directions.Down);
                }
                else
                {
                    FanLanes(page, brkOutPts, vfdTopInPts);
                }

                // Optional braking resistor
                if (config.BrakeResistor != null)
                {
                    var br = config.BrakeResistor;
                    int bCount = br.DrivePins.Length;
                    double resBottom = geo.BoxTop + 6 * grid;
                    double resTop = resBottom + 5 * grid;
                    var resBox = AddDeviceBox(page, br.Tag,
                        new PointD(geo.TopBrakePinXs[0] - grid, resBottom),
                        new PointD(geo.TopBrakePinXs[bCount - 1] + grid, resTop),
                        br.Description, br.PartNumber);
                    if (String.IsNullOrWhiteSpace(br.PartNumber))
                        MarkPending(resBox, br.Description, new PointD(2, -3));
                    result.Functions.Add(resBox);
                    for (int k = 0; k < bCount; k++)
                    {
                        string resPin = br.ResistorPins != null ? br.ResistorPins[k]
                            : (k + 1).ToString(CultureInfo.InvariantCulture);
                        PlaceBoxPin(page, result, config.DriveTag, br.DrivePins[k],
                            new PointD(geo.TopBrakePinXs[k], geo.BoxTop), true, "vfd.brake:" + br.DrivePins[k]);
                        PlaceBoxPin(page, result, br.Tag, resPin,
                            new PointD(geo.TopBrakePinXs[k], resBottom), false, "brake.res:" + resPin);
                    }
                }

                // Elastic control terminals (Top & Bottom)
                var controls = config.ControlPins ?? new VfdControlPin[0];
                PlaceControlPinGroup(page, result, config.DriveTag, controls.Where(p => p.Side == PinEdgeSide.Top).ToArray(),
                    geo.TopControlPinXs, geo.BoxTop, true, 6 * grid, config.ControlPinPitchMm);
                PlaceControlPinGroup(page, result, config.DriveTag, controls.Where(p => p.Side == PinEdgeSide.Bottom).ToArray(),
                    geo.BottomControlPinXs, geo.BoxBottom, false, 6 * grid, config.ControlPinPitchMm);

                // Optional bus network ports (Top & Bottom)
                var networks = config.NetworkPorts ?? new DriveNetworkPort[0];
                var topNets = networks.Where(n => n.Side == PinEdgeSide.Top).ToArray();
                for (int i = 0; i < topNets.Length; i++)
                    PlaceNetworkPortPin(page, result, config.DriveTag, topNets[i],
                        new PointD(geo.TopNetworkPinXs[i], geo.BoxTop), 6 * grid, "vfd.net.top:" + topNets[i].PortPin);
                var botNets = networks.Where(n => n.Side == PinEdgeSide.Bottom).ToArray();
                for (int i = 0; i < botNets.Length; i++)
                    PlaceNetworkPortPin(page, result, config.DriveTag, botNets[i],
                        new PointD(geo.BottomNetworkPinXs[i], geo.BoxBottom), 6 * grid, "vfd.net.bot:" + botNets[i].PortPin);

                // Bottom motor power output pins (U, V, W, PE)
                for (int i = 0; i < 4; i++)
                {
                    PlaceBoxPin(page, result, config.DriveTag, config.PowerOutputPins[i],
                        new PointD(geo.BottomPowerPinXs[i], geo.BoxBottom), false, "vfd.out:" + config.PowerOutputPins[i]);
                }

                bool hasStrip = !String.IsNullOrWhiteSpace(config.StripTag);
                if (hasStrip)
                {
                    double termY = geo.BoxBottom - 5 * grid;
                    var stripTerms = new List<Terminal>();
                    for (int i = 0; i < 4; i++)
                    {
                        var term = PlaceAlignedTerminal(page, result, config.StripTag, config.Terminals[i],
                            new PointD(geo.BottomPowerPinXs[i], termY),
                            i == 3 ? TerminalKind.ProtectiveEarth : TerminalKind.FeedThrough,
                            null, null, i == 3 ? config.EarthTerminalPart : config.FeedTerminalPart, false);
                        stripTerms.Add(term);
                        result.Ports["terminal:" + config.Terminals[i]] = PinPoint(term, 0);
                    }
                    AddWireNumber(page, "PE", new PointD(geo.BottomPowerPinXs[3], (geo.BoxBottom + termY) / 2.0), "GNYE");
                    TerminalStrip vfdStrip = null;
                    bool vfdStripHandled = false;
                    DriveFinalizeTerminalStripHook(page, config.StripTag, stripTerms,
                        config.FeedTerminalPart, null, config.EarthTerminalPart, "变频器出线端子排",
                        ref vfdStrip, ref vfdStripHandled);
                    if (!vfdStripHandled)
                        vfdStrip = AddTerminalStrip(page, config.StripTag,
                            new PointD(geo.BottomPowerPinXs[0] - 2 * grid, termY), "变频器出线端子排");
                    if (vfdStrip != null) result.Functions.Add(vfdStrip);
                }

                // 4-core shielded motor power cable + 3-phase motor M3_1
                double strandTop = hasStrip ? geo.BoxBottom - 9 * grid : geo.BoxBottom - 5 * grid;
                double strandBottom = strandTop - 4 * grid;
                double motorY = strandBottom - 5 * grid;
                var strands = Enumerable.Range(0, 4).Select(i => new EplanApiToolkit.Strand(
                    geo.BottomPowerPinXs[i],
                    config.PowerOutputPins[i] + ":" + config.MotorPins[i],
                    config.CableCores[i])).ToArray();
                string cableDesc = config.ShieldedMotorCable
                    ? (config.MotorDescription + " (屏蔽动力缆)") : config.MotorDescription;
                PlaceTrackedStrandCable(page, result, config.CableTag, strandTop, strandBottom, strands,
                    config.CableType, 4, config.CoreMap, config.CablePart, config.CableLength, cableDesc,
                    geo.BoxLeft - 5);

                PlaceMotorWithPe(page, result, config.MotorTag, config.MotorDescription, config.MotorPart,
                    config.MotorPins, new PointD(geo.BottomPowerPinXs[0], motorY), geo.BottomPowerPinXs,
                    geo.BottomPowerPinXs[3], strandBottom, geo.BoxLeft - 5);

                return result;
            }

            private static void PlacePowerContactor(Page page, CircuitBlockResult result, string tag, string[] pins,
                int poles, PointD firstUpperPin, double labelRightX, out PointD[] inPts, out PointD[] outPts)
            {
                if (poles == 3)
                {
                    var main = PlaceDevice(page, tag, "IEC_symbol", "SL3", 0, firstUpperPin,
                        "主接触器三极触点", pins: pins ?? new[] { "1", "2", "3", "4", "5", "6" }, main: false);
                    int[] up, down;
                    ConfigurePoleDevice(main, 3, firstUpperPin, pins, out up, out down);
                    ArrangeLeftLabels(main, labelRightX - main.Location.X, 4);
                    result.Functions.Add(main);
                    inPts = up.Select(i => PinPoint(main, i)).ToArray();
                    outPts = down.Select(i => PinPoint(main, i)).ToArray();
                }
                else
                {
                    inPts = new PointD[poles];
                    outPts = new PointD[poles];
                    for (int i = 0; i < poles; i++)
                    {
                        string[] pair = pins != null
                            ? new[] { pins[2 * i], pins[2 * i + 1] }
                            : new[] { (2 * i + 1).ToString(CultureInfo.InvariantCulture), (2 * i + 2).ToString(CultureInfo.InvariantCulture) };
                        var pos = new PointD(firstUpperPin.X + i * 8, firstUpperPin.Y);
                        var contact = AddContactNO(page, tag, pos, i == 0 ? "主接触器触点" : null, pair);
                        ConfigureVerticalTwoPin(contact, pair, pos);
                        if (i == 0) ArrangeLeftLabels(contact, labelRightX - contact.Location.X, 4);
                        result.Functions.Add(contact);
                        inPts[i] = PinPoint(contact, DirectionPins(contact, PinBase.Directions.Up, 2).Single());
                        outPts[i] = PinPoint(contact, DirectionPins(contact, PinBase.Directions.Down, 2).Single());
                    }
                }
            }

            private static void PlaceControlPinGroup(Page page, CircuitBlockResult result, string driveTag,
                VfdControlPin[] pins, double[] xs, double edgeY, bool isTop, double leadLength, double pitchMm)
            {
                for (int i = 0; i < pins.Length; i++)
                {
                    var ctrl = pins[i];
                    var placed = PlaceBoxPin(page, result, driveTag, ctrl.Pin,
                        new PointD(xs[i], edgeY), isTop, "ctrl:" + ctrl.Pin);
                    var pinPos = PinPoint(placed, 0);
                    double refY = isTop ? pinPos.Y + leadLength : pinPos.Y - leadLength;
                    string color = !String.IsNullOrWhiteSpace(ctrl.WireColor)
                        ? ctrl.WireColor : StandardWireColor(ctrl.SignalNet);
                    AddWireNumber(page, ctrl.SignalNet, new PointD(pinPos.X, (pinPos.Y + refY) / 2.0), color);
                    PlaceReference(page, result, "ctrl.ref:" + ctrl.Pin, ctrl.SignalNet, new PointD(pinPos.X, refY),
                        isTop ? PinBase.Directions.Up : PinBase.Directions.Down, ctrl.IsStarSource);
                    if (!String.IsNullOrWhiteSpace(ctrl.Description))
                    {
                        var rot = ShouldRotateLabel90(pitchMm, ctrl.Description.Length);
                        var text = AddZoneLabel(page, ctrl.Description,
                            new PointD(pinPos.X + 1.5, isTop ? pinPos.Y + 2 : pinPos.Y - 2));
                        if (rot.Rotate90) text.Rotation = Math.PI / 2.0;
                    }
                }
            }

            // =========================================================================
            // 4. Brand-Agnostic Servo Drive Single-Axis Page Builder
            // =========================================================================

            private static void ValidateServoConfig(ServoDriveConfig c)
            {
                if (c == null) throw new ArgumentNullException("config");
                RequireValidArea(c.BottomLeft, c.TopRight);
                RequirePositive(c.GridMm, "GridMm");
                RequirePositive(c.PowerPinPitchMm, "PowerPinPitchMm");
                RequirePositive(c.ControlPinPitchMm, "ControlPinPitchMm");
                RequirePositive(c.SectionGapMm, "SectionGapMm");
                RequirePositive(c.SidePaddingMm, "SidePaddingMm");
                RequirePositive(c.MinBoxWidthMm, "MinBoxWidthMm");
                RequirePositive(c.BoxHeightMm, "BoxHeightMm");
                if (!Enum.IsDefined(typeof(DrivePowerSupplyKind), c.PowerSupply))
                    throw new ArgumentOutOfRangeException("PowerSupply");

                int powerCount = (int)c.PowerSupply;
                var tags = new List<string> { c.BreakerTag, c.DriveTag, c.PowerCableTag, c.MotorTag };
                if (!String.IsNullOrWhiteSpace(c.ControlBreakerTag)) tags.Add(c.ControlBreakerTag);
                if (c.Brake != null)
                {
                    tags.Add(c.Brake.RelayTag);
                    if (!String.IsNullOrWhiteSpace(c.Brake.BrakeCoilTag)) tags.Add(c.Brake.BrakeCoilTag);
                    if (!c.Brake.CompositePowerCable && !String.IsNullOrWhiteSpace(c.Brake.BrakeCableTag))
                        tags.Add(c.Brake.BrakeCableTag);
                }
                if (c.Encoder != null)
                {
                    tags.Add(c.Encoder.CableTag);
                    if (!String.IsNullOrWhiteSpace(c.Encoder.EncoderTag)) tags.Add(c.Encoder.EncoderTag);
                }
                RequireDistinct(tags.ToArray());

                RequireNames(c.DriveDescription, c.BreakerDescription, c.PowerCableType, c.MotorDescription,
                    c.EarthIncomingNet, c.InputEarthPin);
                if (!IsProtective(c.EarthIncomingNet))
                    throw new ArgumentException("Servo EarthIncomingNet must carry protective earth.");

                RequireList(c.PowerIncomingNets, powerCount, "PowerIncomingNets");
                RequireList(c.PowerInputPins, powerCount, "PowerInputPins");
                if (c.PowerIncomingNets.Any(IsProtective) || c.PowerInputPins.Any(IsProtective))
                    throw new ArgumentException("Servo power input poles must not carry PE.");
                CheckBreakerPins(c.BreakerPins, powerCount);

                var topPins = new List<string>(c.PowerInputPins);
                topPins.Add(c.InputEarthPin);
                var bottomPins = new List<string>();

                bool hasCtrlPower = (c.ControlPowerNets != null && c.ControlPowerNets.Length > 0) ||
                    (c.ControlPowerPins != null && c.ControlPowerPins.Length > 0);
                if (hasCtrlPower)
                {
                    RequireList(c.ControlPowerNets, 2, "ControlPowerNets");
                    RequireList(c.ControlPowerPins, 2, "ControlPowerPins");
                    if (c.ControlPowerNets.Any(IsProtective) || c.ControlPowerPins.Any(IsProtective))
                        throw new ArgumentException("Servo control supply pins must not carry PE.");
                    if (!String.IsNullOrWhiteSpace(c.ControlBreakerTag) && c.ControlBreakerPins != null)
                        CheckBreakerPins(c.ControlBreakerPins, 2);
                    topPins.AddRange(c.ControlPowerPins);
                }

                RequireList(c.MotorOutputPins, 4, "MotorOutputPins");
                RequireList(c.MotorPins, 4, "MotorPins");
                if (c.MotorOutputPins.Take(3).Any(IsProtective) || c.MotorPins.Take(3).Any(IsProtective) ||
                    !IsProtective(c.MotorPins[3]))
                    throw new ArgumentException("Keep PE strictly on the 4th motor output conductor.");

                int expectedPowerCores = (c.Brake != null && c.Brake.CompositePowerCable) ? 6 : 4;
                RequireList(c.PowerCableCores, expectedPowerCores, "PowerCableCores");
                if (c.PowerCableCores.Take(expectedPowerCores - 1).Any(IsProtective) ||
                    IsPhaseOrNeutral(c.PowerCableCores[expectedPowerCores - 1]))
                    throw new ArgumentException("Reserve the final power cable core for PE only.");

                if (c.Brake != null)
                {
                    var brk = c.Brake;
                    RequireNames(brk.RelayTag, brk.RelayDescription, brk.BrakeSupplyNet, brk.BrakeReturnNet);
                    RequireDistinct(brk.BrakeSupplyNet, brk.BrakeReturnNet);
                    RequireList(brk.RelayCoilPins, 2, "Brake.RelayCoilPins");
                    RequireList(brk.RelayContactPins, 2, "Brake.RelayContactPins");
                    RequireDistinct(brk.RelayCoilPins.Concat(brk.RelayContactPins).ToArray());
                    RequireList(brk.MotorBrakePins, 2, "Brake.MotorBrakePins");
                    if (brk.DriveBrakeCommandPins != null && brk.DriveBrakeCommandPins.Length > 0)
                    {
                        RequireList(brk.DriveBrakeCommandPins, 2, "Brake.DriveBrakeCommandPins");
                        bottomPins.AddRange(brk.DriveBrakeCommandPins);
                    }
                    else
                    {
                        RequireDistinct(brk.CoilCommandNet, brk.CoilReturnNet);
                    }
                    if (!brk.CompositePowerCable && !String.IsNullOrWhiteSpace(brk.BrakeCableTag))
                    {
                        RequireNames(brk.BrakeCableType);
                        RequireList(brk.BrakeCableCores, 2, "Brake.BrakeCableCores");
                    }
                }

                bottomPins.AddRange(c.MotorOutputPins);

                if (c.Encoder != null)
                {
                    var enc = c.Encoder;
                    RequireNames(enc.CableTag, enc.CableType);
                    if (enc.DrivePins == null || enc.DrivePins.Length < 2)
                        throw new ArgumentException("Servo encoder requires at least 2 drive pins.");
                    RequireDistinct(enc.DrivePins);
                    RequireList(enc.MotorEncoderPins, enc.DrivePins.Length, "Encoder.MotorEncoderPins");
                    RequireList(enc.CoreIds, enc.DrivePins.Length, "Encoder.CoreIds");
                    if (enc.WireCount > 0 && enc.WireCount < enc.DrivePins.Length)
                        throw new ArgumentException("Encoder.WireCount cannot be smaller than DrivePins count.");
                    bottomPins.AddRange(enc.DrivePins);
                }

                if (c.Sto != null)
                {
                    var sto = c.Sto;
                    if (!Enum.IsDefined(typeof(PinEdgeSide), sto.Side))
                        throw new ArgumentOutOfRangeException("Sto.Side");
                    RequireDistinct(sto.Channel1Pin, sto.Channel2Pin);
                    RequireDistinct(sto.Channel1Net, sto.Channel2Net);
                    var commons = sto.CommonPins ?? new string[0];
                    var commonNets = sto.CommonNets ?? new string[0];
                    if (commons.Length != commonNets.Length)
                        throw new ArgumentException("Sto.CommonPins and Sto.CommonNets must have equal length.");
                    if (commons.Length > 0)
                    {
                        RequireDistinct(commons);
                        RequireNames(commonNets);
                    }
                    var stoAllPins = new[] { sto.Channel1Pin, sto.Channel2Pin }.Concat(commons).ToArray();
                    RequireDistinct(stoAllPins);
                    if (sto.Side == PinEdgeSide.Top) topPins.AddRange(stoAllPins);
                    else bottomPins.AddRange(stoAllPins);
                }

                var auxPins = c.AuxControlPins ?? new VfdControlPin[0];
                foreach (var aux in auxPins)
                {
                    if (aux == null) throw new ArgumentException("AuxControlPins entries must not be null.");
                    if (!Enum.IsDefined(typeof(PinEdgeSide), aux.Side))
                        throw new ArgumentOutOfRangeException("Side");
                    RequireNames(aux.Pin, aux.SignalNet);
                    if (aux.Side == PinEdgeSide.Top) topPins.Add(aux.Pin);
                    else bottomPins.Add(aux.Pin);
                }

                var netPorts = c.NetworkPorts ?? new DriveNetworkPort[0];
                foreach (var net in netPorts)
                {
                    if (net == null) throw new ArgumentException("NetworkPorts entries must not be null.");
                    if (!Enum.IsDefined(typeof(PinEdgeSide), net.Side))
                        throw new ArgumentOutOfRangeException("Side");
                    RequireNames(net.PortPin, net.PeerNet);
                    if (net.Side == PinEdgeSide.Top) topPins.Add(net.PortPin);
                    else bottomPins.Add(net.PortPin);
                }

                RequireDistinct(topPins.ToArray());
                RequireDistinct(bottomPins.ToArray());
                if (c.CoreMap == null) throw new ArgumentNullException("config.CoreMap");
            }

            internal static DriveBoxGeometry PlanServoBoxGeometry(ServoDriveConfig config)
            {
                ValidateServoConfig(config);
                double grid = config.GridMm;
                double powerPitch = SnapUp(config.PowerPinPitchMm, grid);
                double controlPitch = SnapUp(config.ControlPinPitchMm, grid);
                double sectionGap = SnapUp(config.SectionGapMm, grid);
                double sidePad = SnapUp(config.SidePaddingMm, grid);
                double boxHeight = SnapUp(config.BoxHeightMm, grid);
                int powerCount = (int)config.PowerSupply;

                bool hasCtrlPower = config.ControlPowerPins != null && config.ControlPowerPins.Length == 2;
                bool hasBrakeCmd = config.Brake != null && config.Brake.DriveBrakeCommandPins != null &&
                    config.Brake.DriveBrakeCommandPins.Length == 2;
                var aux = config.AuxControlPins ?? new VfdControlPin[0];
                var topAux = aux.Where(p => p.Side == PinEdgeSide.Top).ToArray();
                var botAux = aux.Where(p => p.Side == PinEdgeSide.Bottom).ToArray();
                var nets = config.NetworkPorts ?? new DriveNetworkPort[0];
                var topNets = nets.Where(p => p.Side == PinEdgeSide.Top).ToArray();
                var botNets = nets.Where(p => p.Side == PinEdgeSide.Bottom).ToArray();
                int stoCount = config.Sto == null ? 0 : 2 + (config.Sto.CommonPins == null ? 0 : config.Sto.CommonPins.Length);

                // TOP edge relative X layout
                double cursor = sidePad;
                var topPowerRel = new double[powerCount + 1];
                for (int i = 0; i < powerCount; i++) topPowerRel[i] = cursor + i * powerPitch;
                topPowerRel[powerCount] = topPowerRel[powerCount - 1] + powerPitch + grid;
                cursor = topPowerRel[powerCount];

                double[] topCtrlPowRel = new double[0];
                if (hasCtrlPower)
                {
                    cursor += sectionGap;
                    topCtrlPowRel = new[] { cursor, cursor + controlPitch };
                    cursor = topCtrlPowRel[1];
                }

                double[] topStoRel = new double[0];
                if (config.Sto != null && config.Sto.Side == PinEdgeSide.Top)
                {
                    cursor += sectionGap;
                    topStoRel = new double[stoCount];
                    for (int i = 0; i < stoCount; i++) topStoRel[i] = cursor + i * controlPitch;
                    cursor = topStoRel[stoCount - 1];
                }

                double[] topAuxRel = new double[0];
                if (topAux.Length > 0)
                {
                    cursor += sectionGap;
                    topAuxRel = new double[topAux.Length];
                    for (int i = 0; i < topAux.Length; i++) topAuxRel[i] = cursor + i * controlPitch;
                    cursor = topAuxRel[topAux.Length - 1];
                }

                double[] topNetRel = new double[0];
                if (topNets.Length > 0)
                {
                    cursor += sectionGap;
                    topNetRel = new double[topNets.Length];
                    for (int i = 0; i < topNets.Length; i++) topNetRel[i] = cursor + i * controlPitch;
                    cursor = topNetRel[topNets.Length - 1];
                }
                double topWidth = cursor + sidePad;

                // BOTTOM edge relative X layout (brake cmd on far left, then motor U/V/W/PE, encoder, STO, aux, net)
                cursor = sidePad;
                double[] botBrakeCmdRel = new double[0];
                if (hasBrakeCmd)
                {
                    botBrakeCmdRel = new[] { cursor, cursor + powerPitch };
                    cursor = botBrakeCmdRel[1] + sectionGap;
                }

                var botPowerRel = new double[4];
                for (int i = 0; i < 3; i++) botPowerRel[i] = cursor + i * powerPitch;
                botPowerRel[3] = botPowerRel[2] + powerPitch + grid;
                cursor = botPowerRel[3];

                double[] botEncRel = new double[0];
                if (config.Encoder != null)
                {
                    int encCount = config.Encoder.DrivePins.Length;
                    cursor += sectionGap;
                    botEncRel = new double[encCount];
                    for (int i = 0; i < encCount; i++) botEncRel[i] = cursor + i * powerPitch;
                    cursor = botEncRel[encCount - 1];
                }

                double[] botStoRel = new double[0];
                if (config.Sto != null && config.Sto.Side == PinEdgeSide.Bottom)
                {
                    cursor += sectionGap;
                    botStoRel = new double[stoCount];
                    for (int i = 0; i < stoCount; i++) botStoRel[i] = cursor + i * controlPitch;
                    cursor = botStoRel[stoCount - 1];
                }

                double[] botAuxRel = new double[0];
                if (botAux.Length > 0)
                {
                    cursor += sectionGap;
                    botAuxRel = new double[botAux.Length];
                    for (int i = 0; i < botAux.Length; i++) botAuxRel[i] = cursor + i * controlPitch;
                    cursor = botAuxRel[botAux.Length - 1];
                }

                double[] botNetRel = new double[0];
                if (botNets.Length > 0)
                {
                    cursor += sectionGap;
                    botNetRel = new double[botNets.Length];
                    for (int i = 0; i < botNets.Length; i++) botNetRel[i] = cursor + i * controlPitch;
                    cursor = botNetRel[botNets.Length - 1];
                }
                double bottomWidth = cursor + sidePad;

                double boxWidth = SnapUp(Math.Max(config.MinBoxWidthMm, Math.Max(topWidth, bottomWidth)), grid);
                double leftMargin = config.Brake != null ? 16 * grid : 6 * grid;
                double rightMargin = 3 * grid;
                double usableLeft = SnapUp(config.BottomLeft.X + leftMargin, grid);
                double usableRight = SnapDown(config.TopRight.X - rightMargin, grid);
                if (boxWidth > usableRight - usableLeft + Tolerance)
                    throw new ArgumentException("Computed servo box width (" + boxWidth.ToString(CultureInfo.InvariantCulture) +
                        " mm) exceeds usable page width (" + (usableRight - usableLeft).ToString(CultureInfo.InvariantCulture) + " mm).");

                double boxLeft = SnapNearest(usableLeft + (usableRight - usableLeft - boxWidth) / 2.0, grid);
                boxLeft = Math.Max(usableLeft, Math.Min(usableRight - boxWidth, boxLeft));
                double bottom = SnapUp(config.BottomLeft.Y, grid);
                double top = SnapDown(config.TopRight.Y, grid);
                if (top - bottom < 38 * grid)
                    throw new ArgumentException("Insufficient vertical frame height for servo drive page.");
                double boxBottom = SnapNearest(bottom + (top - bottom) * 0.48, grid);
                double boxTop = boxBottom + boxHeight;

                return new DriveBoxGeometry
                {
                    BoxLeft = boxLeft,
                    BoxRight = boxLeft + boxWidth,
                    BoxBottom = boxBottom,
                    BoxTop = boxTop,
                    BoxWidth = boxWidth,
                    BoxHeight = boxHeight,
                    TopPinCount = topPowerRel.Length + topCtrlPowRel.Length + topStoRel.Length + topAuxRel.Length + topNetRel.Length,
                    BottomPinCount = botBrakeCmdRel.Length + botPowerRel.Length + botEncRel.Length + botStoRel.Length + botAuxRel.Length + botNetRel.Length,
                    TopPowerPinXs = ShiftXs(topPowerRel, boxLeft),
                    TopControlPowerPinXs = ShiftXs(topCtrlPowRel, boxLeft),
                    TopBrakePinXs = new double[0],
                    TopStoPinXs = ShiftXs(topStoRel, boxLeft),
                    TopControlPinXs = ShiftXs(topAuxRel, boxLeft),
                    TopNetworkPinXs = ShiftXs(topNetRel, boxLeft),
                    BottomBrakeCommandPinXs = ShiftXs(botBrakeCmdRel, boxLeft),
                    BottomPowerPinXs = ShiftXs(botPowerRel, boxLeft),
                    BottomEncoderPinXs = ShiftXs(botEncRel, boxLeft),
                    BottomStoPinXs = ShiftXs(botStoRel, boxLeft),
                    BottomControlPinXs = ShiftXs(botAuxRel, boxLeft),
                    BottomNetworkPinXs = ShiftXs(botNetRel, boxLeft)
                };
            }

            internal static CircuitBlockResult BuildServoDrive(Page page, ServoDriveConfig config)
            {
                if (page == null) throw new ArgumentNullException("page");
                var geo = PlanServoBoxGeometry(config);
                double grid = config.GridMm;
                int powerCount = (int)config.PowerSupply;
                var result = new CircuitBlockResult();

                // Servo drive BoxedDevice
                var driveBox = AddDeviceBox(page, config.DriveTag,
                    new PointD(geo.BoxLeft, geo.BoxBottom), new PointD(geo.BoxRight, geo.BoxTop),
                    config.DriveDescription, config.DrivePart);
                if (String.IsNullOrWhiteSpace(config.DrivePart))
                    MarkPending(driveBox, config.DriveDescription, new PointD(2, -3));
                if (config.Brake == null)
                {
                    ArrangeLeftLabels(driveBox, geo.BoxLeft - driveBox.Location.X - 5,
                        (geo.BoxTop + geo.BoxBottom) / 2.0 - driveBox.Location.Y + 3);
                }
                else
                {
                    // Keep drive labels inside the box body so they never cross the left-side brake relay lanes.
                    driveBox.SwitchLocalPropertyPlacements(true);
                    foreach (var old in driveBox.PropertyPlacements.ToArray())
                        old.Remove();
                    double lx = geo.BoxLeft + 2 - driveBox.Location.X;
                    double ly = (geo.BoxTop + geo.BoxBottom) / 2.0 + 3 - driveBox.Location.Y;
                    var tagId = new AnyPropertyId();
                    tagId.AsInt = 20010;
                    EplanApiToolkit.AppendProperty(driveBox, tagId, new PointD(lx, ly), 1.6, G.TextBase.JustificationType.TopLeft);
                    EplanApiToolkit.AppendProperty(driveBox, Properties.Function.FUNC_TEXT, new PointD(lx, ly - 2.8), 1.6, G.TextBase.JustificationType.TopLeft);
                    if (!String.IsNullOrWhiteSpace(config.DrivePart))
                        ShowArticlePartNr(driveBox, new PointD(lx, ly - 5.6), 1.6, G.TextBase.JustificationType.TopLeft);
                }
                result.Functions.Add(driveBox);
                result.Ports["drive.box.left"] = new PointD(geo.BoxLeft, geo.BoxBottom);
                result.Ports["drive.box.right"] = new PointD(geo.BoxRight, geo.BoxTop);

                // Main power input pins + breaker + incoming references
                var drivePowerPts = new PointD[powerCount];
                for (int i = 0; i < powerCount; i++)
                {
                    var p = PlaceBoxPin(page, result, config.DriveTag, config.PowerInputPins[i],
                        new PointD(geo.TopPowerPinXs[i], geo.BoxTop), true, "servo.in:" + config.PowerInputPins[i]);
                    drivePowerPts[i] = PinPoint(p, 0);
                }
                double peInX = geo.TopPowerPinXs[powerCount];
                PlaceBoxPin(page, result, config.DriveTag, config.InputEarthPin,
                    new PointD(peInX, geo.BoxTop), true, "servo.in:" + config.InputEarthPin);

                double breakerY = geo.BoxTop + 6 * grid;
                var breaker = AddBreaker(page, config.BreakerTag, new PointD(geo.TopPowerPinXs[0], breakerY),
                    powerCount, config.BreakerPart, config.BreakerDescription, config.BreakerPins,
                    pendingArticle: String.IsNullOrWhiteSpace(config.BreakerPart));
                int[] brkUp, brkDown;
                ConfigurePoleDevice(breaker, powerCount, new PointD(geo.TopPowerPinXs[0], breakerY),
                    config.BreakerPins, out brkUp, out brkDown);
                ArrangeLeftLabels(breaker, geo.BoxLeft - breaker.Location.X - 5, 4);
                result.Functions.Add(breaker);
                FanLanes(page, brkDown.Select(i => PinPoint(breaker, i)).ToArray(), drivePowerPts);

                double refTopY = breakerY + 6 * grid;
                for (int i = 0; i < powerCount; i++)
                {
                    var upPt = PinPoint(breaker, brkUp[i]);
                    double ry = refTopY - i * 2 * grid;
                    if (ry <= upPt.Y + grid) ry = upPt.Y + 2 * grid + (powerCount - 1 - i) * grid;
                    PlaceReference(page, result, "servo.in." + (i + 1), config.PowerIncomingNets[i],
                        new PointD(upPt.X, ry), PinBase.Directions.Up);
                    AddWireNumber(page, config.PowerIncomingNets[i], new PointD(upPt.X, (upPt.Y + ry) / 2.0));
                }
                PlaceReference(page, result, "servo.in.PE", config.EarthIncomingNet,
                    new PointD(peInX, refTopY), PinBase.Directions.Up);
                AddWireNumber(page, config.EarthIncomingNet, new PointD(peInX, breakerY), "GNYE");

                // Optional control power (24V / 0V)
                if (geo.TopControlPowerPinXs.Length == 2)
                {
                    var ctrlPts = new PointD[2];
                    for (int i = 0; i < 2; i++)
                    {
                        var p = PlaceBoxPin(page, result, config.DriveTag, config.ControlPowerPins[i],
                            new PointD(geo.TopControlPowerPinXs[i], geo.BoxTop), true,
                            "servo.ctrlpow:" + config.ControlPowerPins[i]);
                        ctrlPts[i] = PinPoint(p, 0);
                    }
                    if (!String.IsNullOrWhiteSpace(config.ControlBreakerTag))
                    {
                        var cBrk = AddBreaker(page, config.ControlBreakerTag, new PointD(ctrlPts[0].X, breakerY), 2,
                            config.ControlBreakerPart, "伺服控制电源开关", config.ControlBreakerPins,
                            pendingArticle: String.IsNullOrWhiteSpace(config.ControlBreakerPart));
                        int[] cUp, cDown;
                        ConfigurePoleDevice(cBrk, 2, new PointD(ctrlPts[0].X, breakerY), config.ControlBreakerPins, out cUp, out cDown);
                        result.Functions.Add(cBrk);
                        FanLanes(page, cDown.Select(i => PinPoint(cBrk, i)).ToArray(), ctrlPts);
                        for (int i = 0; i < 2; i++)
                        {
                            var u = PinPoint(cBrk, cUp[i]);
                            PlaceReference(page, result, "servo.ctrlpow.ref." + i, config.ControlPowerNets[i],
                                new PointD(u.X, refTopY - i * 2 * grid), PinBase.Directions.Up);
                            AddWireNumber(page, config.ControlPowerNets[i], new PointD(u.X, (u.Y + refTopY - i * 2 * grid) / 2.0));
                        }
                    }
                    else
                    {
                        for (int i = 0; i < 2; i++)
                        {
                            double ry = geo.BoxTop + 6 * grid;
                            AddWireNumber(page, config.ControlPowerNets[i], new PointD(ctrlPts[i].X, (geo.BoxTop + ry) / 2.0));
                            PlaceReference(page, result, "servo.ctrlpow.ref." + i, config.ControlPowerNets[i],
                                new PointD(ctrlPts[i].X, ry), PinBase.Directions.Up);
                        }
                    }
                }

                // Dual-channel STO (independent channels, never merged)
                if (config.Sto != null)
                {
                    var sto = config.Sto;
                    bool topSto = sto.Side == PinEdgeSide.Top;
                    var stoXs = topSto ? geo.TopStoPinXs : geo.BottomStoPinXs;
                    double stoEdgeY = topSto ? geo.BoxTop : geo.BoxBottom;
                    var stoPins = new[] { sto.Channel1Pin, sto.Channel2Pin }.Concat(sto.CommonPins ?? new string[0]).ToArray();
                    var stoNets = new[] { sto.Channel1Net, sto.Channel2Net }.Concat(sto.CommonNets ?? new string[0]).ToArray();
                    for (int i = 0; i < stoPins.Length; i++)
                    {
                        PlaceBoxPin(page, result, config.DriveTag, stoPins[i],
                            new PointD(stoXs[i], stoEdgeY), topSto, "servo.sto:" + stoPins[i]);
                        double ry = topSto ? stoEdgeY + 6 * grid : stoEdgeY - 6 * grid;
                        AddWireNumber(page, stoNets[i], new PointD(stoXs[i], (stoEdgeY + ry) / 2.0));
                        PlaceReference(page, result, "servo.sto.ref:" + stoPins[i], stoNets[i], new PointD(stoXs[i], ry),
                            topSto ? PinBase.Directions.Up : PinBase.Directions.Down);
                    }
                }

                // Aux control pins & Network ports
                var aux = config.AuxControlPins ?? new VfdControlPin[0];
                PlaceControlPinGroup(page, result, config.DriveTag, aux.Where(p => p.Side == PinEdgeSide.Top).ToArray(),
                    geo.TopControlPinXs, geo.BoxTop, true, 6 * grid, config.ControlPinPitchMm);
                PlaceControlPinGroup(page, result, config.DriveTag, aux.Where(p => p.Side == PinEdgeSide.Bottom).ToArray(),
                    geo.BottomControlPinXs, geo.BoxBottom, false, 6 * grid, config.ControlPinPitchMm);

                var nets = config.NetworkPorts ?? new DriveNetworkPort[0];
                var topNets = nets.Where(p => p.Side == PinEdgeSide.Top).ToArray();
                for (int i = 0; i < topNets.Length; i++)
                    PlaceNetworkPortPin(page, result, config.DriveTag, topNets[i],
                        new PointD(geo.TopNetworkPinXs[i], geo.BoxTop), 6 * grid, "servo.net.top:" + topNets[i].PortPin);
                var botNets = nets.Where(p => p.Side == PinEdgeSide.Bottom).ToArray();
                for (int i = 0; i < botNets.Length; i++)
                    PlaceNetworkPortPin(page, result, config.DriveTag, botNets[i],
                        new PointD(geo.BottomNetworkPinXs[i], geo.BoxBottom), 6 * grid, "servo.net.bot:" + botNets[i].PortPin);

                // Bottom motor output pins (U/V/W/PE)
                for (int i = 0; i < 4; i++)
                {
                    PlaceBoxPin(page, result, config.DriveTag, config.MotorOutputPins[i],
                        new PointD(geo.BottomPowerPinXs[i], geo.BoxBottom), false, "servo.out:" + config.MotorOutputPins[i]);
                }

                double strandTop = geo.BoxBottom - 5 * grid;
                double strandBottom = strandTop - 4 * grid;
                double motorY = strandBottom - 5 * grid;

                // Optional 24V holding brake relay circuit placed strictly on the LEFT (zero cross-drive crossings)
                var powerStrands = new List<EplanApiToolkit.Strand>();
                if (config.Brake != null)
                {
                    var brk = config.Brake;
                    double brakePosX = geo.BoxLeft - 6 * grid;
                    double brakeNegX = geo.BoxLeft - 3 * grid;
                    double coilX = geo.BoxLeft - 11 * grid;
                    double relayRowY = geo.BoxBottom + 3 * grid;

                    // Holding brake relay coil
                    var coil = AddCoil(page, brk.RelayTag, new PointD(coilX, relayRowY),
                        brk.RelayDescription, brk.RelayPart);
                    if (String.IsNullOrWhiteSpace(brk.RelayPart))
                        MarkPending(coil, brk.RelayDescription, new PointD(6, -4));
                    ConfigureVerticalTwoPin(coil, brk.RelayCoilPins, new PointD(coilX, relayRowY));
                    ArrangeLeftLabels(coil, -6, 4);
                    result.Functions.Add(coil);

                    if (geo.BottomBrakeCommandPinXs.Length == 2)
                    {
                        var cmdA = PlaceBoxPin(page, result, config.DriveTag, brk.DriveBrakeCommandPins[0],
                            new PointD(geo.BottomBrakeCommandPinXs[0], geo.BoxBottom), false, "servo.brkcmd:0");
                        var cmdB = PlaceBoxPin(page, result, config.DriveTag, brk.DriveBrakeCommandPins[1],
                            new PointD(geo.BottomBrakeCommandPinXs[1], geo.BoxBottom), false, "servo.brkcmd:1");
                        string netA = config.DriveTag + "_BRK+";
                        string netB = config.DriveTag + "_BRK-";
                        PlaceReference(page, result, "servo.brkcmd.out0", netA,
                            new PointD(PinPoint(cmdA, 0).X, geo.BoxBottom - 3 * grid), PinBase.Directions.Down);
                        PlaceReference(page, result, "servo.brkcmd.out1", netB,
                            new PointD(PinPoint(cmdB, 0).X, geo.BoxBottom - 3 * grid), PinBase.Directions.Down);
                        PlaceReference(page, result, "brake.coil.cmd", netA,
                            new PointD(coilX, relayRowY + 5 * grid), PinBase.Directions.Up);
                        PlaceReference(page, result, "brake.coil.ret", netB,
                            new PointD(coilX, relayRowY - 5 * grid), PinBase.Directions.Down);
                    }
                    else
                    {
                        PlaceReference(page, result, "brake.coil.cmd", brk.CoilCommandNet,
                            new PointD(coilX, relayRowY + 5 * grid), PinBase.Directions.Up);
                        PlaceReference(page, result, "brake.coil.ret", brk.CoilReturnNet,
                            new PointD(coilX, relayRowY - 5 * grid), PinBase.Directions.Down);
                    }

                    // Brake relay NO contact drops straight down on the left of motor U/V/W
                    var contact = AddContactNO(page, brk.RelayTag, new PointD(brakePosX, relayRowY),
                        "抱闸控制触点", brk.RelayContactPins);
                    ConfigureVerticalTwoPin(contact, brk.RelayContactPins, new PointD(brakePosX, relayRowY));
                    result.Functions.Add(contact);
                    PlaceReference(page, result, "brake.supply", brk.BrakeSupplyNet,
                        new PointD(brakePosX, relayRowY + 5 * grid), PinBase.Directions.Up);
                    PlaceReference(page, result, "brake.return", brk.BrakeReturnNet,
                        new PointD(brakeNegX, relayRowY + 5 * grid), PinBase.Directions.Up);

                    // Motor holding brake actuator box at motor level
                    string brakeTag = String.IsNullOrWhiteSpace(brk.BrakeCoilTag) ? config.MotorTag : brk.BrakeCoilTag;
                    var brakeBox = AddDeviceBox(page, brakeTag,
                        new PointD(brakePosX - grid, motorY - 4 * grid), new PointD(brakeNegX + grid, motorY),
                        brk.BrakeDescription);
                    result.Functions.Add(brakeBox);
                    PlaceBoxPin(page, result, brakeTag, brk.MotorBrakePins[0],
                        new PointD(brakePosX, motorY), true, "motor.brake:0");
                    PlaceBoxPin(page, result, brakeTag, brk.MotorBrakePins[1],
                        new PointD(brakeNegX, motorY), true, "motor.brake:1");

                    if (brk.CompositePowerCable)
                    {
                        powerStrands.Add(new EplanApiToolkit.Strand(brakePosX, "BR:" + brk.MotorBrakePins[0], config.PowerCableCores[0]));
                        powerStrands.Add(new EplanApiToolkit.Strand(brakeNegX, "BR:" + brk.MotorBrakePins[1], config.PowerCableCores[1]));
                    }
                    else if (!String.IsNullOrWhiteSpace(brk.BrakeCableTag))
                    {
                        var brakeStrands = new[]
                        {
                            new EplanApiToolkit.Strand(brakePosX, "BR:" + brk.MotorBrakePins[0], brk.BrakeCableCores[0]),
                            new EplanApiToolkit.Strand(brakeNegX, "BR:" + brk.MotorBrakePins[1], brk.BrakeCableCores[1])
                        };
                        PlaceTrackedStrandCable(page, result, brk.BrakeCableTag, strandTop, strandBottom,
                            brakeStrands, brk.BrakeCableType, 2, config.CoreMap, brk.BrakeCablePart,
                            brk.BrakeCableLength, brk.BrakeDescription, brakePosX - 3 * grid);
                    }
                }

                int coreOffset = (config.Brake != null && config.Brake.CompositePowerCable) ? 2 : 0;
                for (int i = 0; i < 4; i++)
                {
                    powerStrands.Add(new EplanApiToolkit.Strand(
                        geo.BottomPowerPinXs[i],
                        config.MotorOutputPins[i] + ":" + config.MotorPins[i],
                        config.PowerCableCores[coreOffset + i]));
                }
                PlaceTrackedStrandCable(page, result, config.PowerCableTag, strandTop, strandBottom,
                    powerStrands.ToArray(), config.PowerCableType, powerStrands.Count, config.CoreMap,
                    config.PowerCablePart, config.PowerCableLength, config.MotorDescription + " 动力缆",
                    geo.BoxLeft - 5);

                PlaceMotorWithPe(page, result, config.MotorTag, config.MotorDescription, config.MotorPart,
                    config.MotorPins, new PointD(geo.BottomPowerPinXs[0], motorY), geo.BottomPowerPinXs,
                    geo.BottomPowerPinXs[3], strandBottom, geo.BoxLeft - 5);

                // Encoder harness (StrandConnector bundle OR dedicated CABDL cable)
                if (config.Encoder != null)
                {
                    var enc = config.Encoder;
                    int encCount = enc.DrivePins.Length;
                    string encTag = String.IsNullOrWhiteSpace(enc.EncoderTag) ? config.MotorTag : enc.EncoderTag;
                    var encBox = AddDeviceBox(page, encTag,
                        new PointD(geo.BottomEncoderPinXs[0] - grid, motorY - 4 * grid),
                        new PointD(geo.BottomEncoderPinXs[encCount - 1] + grid, motorY),
                        enc.EncoderDescription, enc.EncoderPart);
                    if (String.IsNullOrWhiteSpace(enc.EncoderPart) && !String.IsNullOrWhiteSpace(enc.EncoderTag))
                        MarkPending(encBox, enc.EncoderDescription, new PointD(2, -3));
                    result.Functions.Add(encBox);

                    for (int i = 0; i < encCount; i++)
                    {
                        PlaceBoxPin(page, result, config.DriveTag, enc.DrivePins[i],
                            new PointD(geo.BottomEncoderPinXs[i], geo.BoxBottom), false, "servo.enc.drv:" + enc.DrivePins[i]);
                        PlaceBoxPin(page, result, encTag, enc.MotorEncoderPins[i],
                            new PointD(geo.BottomEncoderPinXs[i], motorY), true, "servo.enc.mot:" + enc.MotorEncoderPins[i]);
                    }

                    int encWireCount = enc.WireCount > 0 ? enc.WireCount : encCount;
                    if (enc.UseStrandHarness)
                    {
                        var encStrands = Enumerable.Range(0, encCount).Select(i => new EplanApiToolkit.Strand(
                            geo.BottomEncoderPinXs[i],
                            enc.DrivePins[i] + ":" + enc.MotorEncoderPins[i],
                            enc.CoreIds[i])).ToArray();
                        PlaceTrackedStrandCable(page, result, enc.CableTag, strandTop, strandBottom,
                            encStrands, enc.CableType, encWireCount, config.CoreMap, enc.CablePart,
                            enc.CableLength, enc.EncoderDescription + " 线束", geo.BottomEncoderPinXs[0] - 2 * grid);
                    }
                    else
                    {
                        double encCableY = (strandTop + strandBottom) / 2.0;
                        var encCable = AddCableDefinition(page, enc.CableTag,
                            new PointD(geo.BottomEncoderPinXs[0] - grid, encCableY),
                            new PointD(geo.BottomEncoderPinXs[encCount - 1] + grid, encCableY),
                            true, enc.CableType, enc.CableLength, encWireCount, enc.EncoderDescription, enc.CablePart);
                        result.Cables.Add(encCable);
                        PlaceCableCoreMarkers(page, encCable, geo.BottomEncoderPinXs, encCableY - grid * 0.5,
                            enc.CoreIds, config.CoreMap);
                    }
                }

                return result;
            }

            // =========================================================================
            // 5a. Reversing Interlocked Motor Starter Column
            // =========================================================================

            internal static void ValidateReversingStarter(ReversingStarterConfig c)
            {
                if (c == null) throw new ArgumentNullException("config");
                RequireFinitePoint(c.Origin, "Origin");
                RequirePositive(c.GridMm, "GridMm");
                RequireDistinct(c.BreakerTag, c.ForwardContactorTag, c.ReverseContactorTag,
                    c.StripTag, c.CableTag, c.MotorTag);
                RequireNames(c.ProtectionDescription, c.MotorDescription, c.CableType);
                RequireList(c.Incoming, 4, "Incoming");
                CheckBreakerPins(c.BreakerPins, 3);
                RequireList(c.ForwardMainPins, 6, "ForwardMainPins");
                RequireList(c.ReverseMainPins, 6, "ReverseMainPins");
                RequireList(c.ForwardCoilPins, 2, "ForwardCoilPins");
                RequireList(c.ReverseCoilPins, 2, "ReverseCoilPins");
                RequireList(c.ForwardInterlockPins, 2, "ForwardInterlockPins");
                RequireList(c.ReverseInterlockPins, 2, "ReverseInterlockPins");
                RequireDistinct(c.ForwardMainPins.Concat(c.ForwardCoilPins).Concat(c.ForwardInterlockPins).ToArray());
                RequireDistinct(c.ReverseMainPins.Concat(c.ReverseCoilPins).Concat(c.ReverseInterlockPins).ToArray());
                RequireDistinct(c.ForwardCommandNet, c.ReverseCommandNet, c.CoilReturnNet);
                CheckTerminalNumbers(c.Terminals, 4);
                RequireList(c.Cores, 4, "Cores");
                RequireList(c.MotorPins, 4, "MotorPins");

                var live = c.Incoming.Take(3).Concat(c.MotorPins.Take(3)).Concat(c.Terminals.Take(3))
                    .Concat(c.Cores.Take(3)).Concat(c.ForwardMainPins).Concat(c.ReverseMainPins)
                    .Concat(new[] { c.ForwardCommandNet, c.ReverseCommandNet, c.CoilReturnNet });
                if (live.Any(IsProtective) || !IsProtective(c.Incoming[3]) || !IsProtective(c.MotorPins[3]) ||
                    IsPhaseOrNeutral(c.Terminals[3]) || IsPhaseOrNeutral(c.Cores[3]))
                    throw new ArgumentException("Keep PE strictly on the 4th motor path for reversing starter.");
                if (c.CoreMap == null) throw new ArgumentNullException("config.CoreMap");
            }

            internal static CircuitBlockResult BuildReversingStarter(Page page, ReversingStarterConfig c)
            {
                if (page == null) throw new ArgumentNullException("page");
                ValidateReversingStarter(c);
                double grid = c.GridMm;
                double x = c.Origin.X, y = c.Origin.Y;
                var result = new CircuitBlockResult();

                // Main 3-pole breaker
                var breaker = AddBreaker(page, c.BreakerTag, new PointD(x, y - 28), 3, c.BreakerPart,
                    c.ProtectionDescription, c.BreakerPins, pendingArticle: String.IsNullOrWhiteSpace(c.BreakerPart));
                int[] brkUp, brkDown;
                ConfigurePoleDevice(breaker, 3, new PointD(x, y - 28), c.BreakerPins, out brkUp, out brkDown);
                result.Functions.Add(breaker);

                // Forward contactor SL3 directly beneath breaker
                var fwd = PlaceDevice(page, c.ForwardContactorTag, "IEC_symbol", "SL3", 0, new PointD(x, y - 60),
                    "正转接触器主触点", pins: c.ForwardMainPins, main: false);
                int[] fwdUp, fwdDown;
                ConfigurePoleDevice(fwd, 3, new PointD(x, y - 60), c.ForwardMainPins, out fwdUp, out fwdDown);
                result.Functions.Add(fwd);

                var brkOutPts = brkDown.Select(i => PinPoint(breaker, i)).ToArray();
                var fwdInPts = fwdUp.Select(i => PinPoint(fwd, i)).ToArray();
                var fwdOutPts = fwdDown.Select(i => PinPoint(fwd, i)).ToArray();
                FanLanes(page, brkOutPts, fwdInPts);

                // Reverse contactor SL3 placed to the right of forward contactor
                double revStartX = SnapUp(fwdInPts[2].X + 4 * grid, grid);
                var rev = PlaceDevice(page, c.ReverseContactorTag, "IEC_symbol", "SL3", 0, new PointD(revStartX, y - 60),
                    "反转接触器主触点", pins: c.ReverseMainPins, main: false);
                int[] revUp, revDown;
                ConfigurePoleDevice(rev, 3, new PointD(revStartX, y - 60), c.ReverseMainPins, out revUp, out revDown);
                result.Functions.Add(rev);

                var revInPts = revUp.Select(i => PinPoint(rev, i)).ToArray();
                var revOutPts = revDown.Select(i => PinPoint(rev, i)).ToArray();

                // Top horizontal feed taps (L1->1, L2->3, L3->5) on 3 distinct Y tiers
                double topTapBase = y - 40;
                for (int i = 0; i < 3; i++)
                {
                    double ty = topTapBase - i * grid;
                    AddTee(page, new PointD(fwdInPts[i].X, ty), TeeStem.Right);
                    AddCorner(page, new PointD(revInPts[i].X, ty), false, false);
                }

                // Bottom phase-reversal taps (T1<->T3 swapped, T2 straight) on 3 distinct Y tiers
                double botTapBase = y - 72;
                int[] swapTarget = { 2, 1, 0 };
                for (int i = 0; i < 3; i++)
                {
                    double by = botTapBase - i * grid;
                    AddTee(page, new PointD(fwdOutPts[swapTarget[i]].X, by), TeeStem.Right);
                    AddCorner(page, new PointD(revOutPts[i].X, by), false, true);
                }

                // Incoming references + PE lane to the right of reverse contactor
                double peX = SnapUp(revOutPts[2].X + 3 * grid, grid);
                double labelRight = x - 7;
                ArrangeLeftLabels(breaker, labelRight - breaker.Location.X, 4);
                ArrangeLeftLabels(fwd, labelRight - fwd.Location.X, 4);

                for (int i = 0; i < 3; i++)
                {
                    var upPt = PinPoint(breaker, brkUp[i]);
                    PlaceReference(page, result, "L" + (i + 1), c.Incoming[i],
                        new PointD(upPt.X, y - i * 8), PinBase.Directions.Up);
                }
                PlaceReference(page, result, "PE", c.Incoming[3], new PointD(peX, y - 8), PinBase.Directions.Up);

                // Field terminals + 4-core strand cable + M3_1 motor
                double termY = y - 92;
                var lanes = new[] { fwdOutPts[0].X, fwdOutPts[1].X, fwdOutPts[2].X, peX };
                result.Functions.Add(AddTerminalStrip(page, c.StripTag, new PointD(lanes[0] - 2 * grid, termY), "正反转电机端子排"));
                for (int i = 0; i < 4; i++)
                {
                    var t = PlaceAlignedTerminal(page, result, c.StripTag, c.Terminals[i],
                        new PointD(lanes[i], termY), i == 3 ? TerminalKind.ProtectiveEarth : TerminalKind.FeedThrough,
                        null, null, null, false);
                    result.Ports["terminal." + c.Terminals[i]] = PinPoint(t, 0);
                }

                double strandTop = y - 104, strandBottom = y - 120, motorY = y - 138;
                var strands = Enumerable.Range(0, 4).Select(i => new EplanApiToolkit.Strand(
                    lanes[i], c.Terminals[i] + ":" + c.MotorPins[i], c.Cores[i])).ToArray();
                PlaceTrackedStrandCable(page, result, c.CableTag, strandTop, strandBottom, strands,
                    c.CableType, 4, c.CoreMap, c.CablePart, c.CableLength, c.MotorDescription, labelRight);

                PlaceMotorWithPe(page, result, c.MotorTag, c.MotorDescription, c.MotorPart, c.MotorPins,
                    new PointD(lanes[0], motorY), lanes, peX, strandBottom, labelRight);

                // Cross-interlocked forward & reverse control branches
                double fwdCoilX = peX + 6 * grid;
                double revCoilX = fwdCoilX + 6 * grid;
                double interlockY = y - 40;
                double coilY = y - 64;

                // Forward coil with Reverse NC interlock
                var revNc = AddContactNC(page, c.ReverseContactorTag, new PointD(fwdCoilX, interlockY),
                    "反转互锁", c.ReverseInterlockPins);
                ConfigureVerticalTwoPin(revNc, c.ReverseInterlockPins, new PointD(fwdCoilX, interlockY));
                result.Functions.Add(revNc);
                var fwdCoil = AddCoil(page, c.ForwardContactorTag, new PointD(fwdCoilX, coilY),
                    "正转接触器线圈", c.ForwardContactorPart);
                if (String.IsNullOrWhiteSpace(c.ForwardContactorPart))
                    MarkPending(fwdCoil, "正转接触器线圈", new PointD(6, -4));
                ConfigureVerticalTwoPin(fwdCoil, c.ForwardCoilPins, new PointD(fwdCoilX, coilY));
                ArrangeLeftLabels(fwdCoil, -5, 4);
                result.Functions.Add(fwdCoil);
                PlaceReference(page, result, "coil.fwd.cmd", c.ForwardCommandNet, new PointD(fwdCoilX, y - 18), PinBase.Directions.Up);
                PlaceReference(page, result, "coil.fwd.ret", c.CoilReturnNet, new PointD(fwdCoilX, y - 82), PinBase.Directions.Down);

                // Reverse coil with Forward NC interlock
                var fwdNc = AddContactNC(page, c.ForwardContactorTag, new PointD(revCoilX, interlockY),
                    "正转互锁", c.ForwardInterlockPins);
                ConfigureVerticalTwoPin(fwdNc, c.ForwardInterlockPins, new PointD(revCoilX, interlockY));
                result.Functions.Add(fwdNc);
                var revCoil = AddCoil(page, c.ReverseContactorTag, new PointD(revCoilX, coilY),
                    "反转接触器线圈", c.ReverseContactorPart);
                if (String.IsNullOrWhiteSpace(c.ReverseContactorPart))
                    MarkPending(revCoil, "反转接触器线圈", new PointD(6, -4));
                ConfigureVerticalTwoPin(revCoil, c.ReverseCoilPins, new PointD(revCoilX, coilY));
                ArrangeLeftLabels(revCoil, -5, 4);
                result.Functions.Add(revCoil);
                PlaceReference(page, result, "coil.rev.cmd", c.ReverseCommandNet, new PointD(revCoilX, y - 18), PinBase.Directions.Up);
                PlaceReference(page, result, "coil.rev.ret", c.CoilReturnNet, new PointD(revCoilX, y - 82), PinBase.Directions.Down);

                return result;
            }

            // =========================================================================
            // 5b. Star-Delta (Y-Δ) Reduced-Voltage Motor Starter (Full Page)
            // =========================================================================

            internal static void ValidateStarDeltaStarter(StarDeltaStarterConfig c)
            {
                if (c == null) throw new ArgumentNullException("config");
                RequireValidArea(c.BottomLeft, c.TopRight);
                RequirePositive(c.GridMm, "GridMm");
                RequireDistinct(c.BreakerTag, c.MainContactorTag, c.DeltaContactorTag, c.StarContactorTag,
                    c.TimerTag, c.StripTag, c.CableTag, c.MotorTag);
                RequireNames(c.ProtectionDescription, c.MotorDescription, c.CableType, c.TimerDescription,
                    c.MotorEarthPin);
                RequireList(c.Incoming, 4, "Incoming");
                CheckBreakerPins(c.BreakerPins, 3);
                RequireList(c.MainContactorPins, 6, "MainContactorPins");
                RequireList(c.DeltaContactorPins, 6, "DeltaContactorPins");
                RequireList(c.StarContactorPins, 6, "StarContactorPins");
                RequireList(c.MainCoilPins, 2, "MainCoilPins");
                RequireList(c.DeltaCoilPins, 2, "DeltaCoilPins");
                RequireList(c.StarCoilPins, 2, "StarCoilPins");
                RequireList(c.TimerCoilPins, 2, "TimerCoilPins");
                RequireList(c.TimerStarPins, 2, "TimerStarPins");
                RequireList(c.TimerDeltaPins, 2, "TimerDeltaPins");
                RequireList(c.StarInterlockPins, 2, "StarInterlockPins");
                RequireList(c.DeltaInterlockPins, 2, "DeltaInterlockPins");
                RequireDistinct(c.MainContactorPins.Concat(c.MainCoilPins).ToArray());
                RequireDistinct(c.DeltaContactorPins.Concat(c.DeltaCoilPins).Concat(c.DeltaInterlockPins).ToArray());
                RequireDistinct(c.StarContactorPins.Concat(c.StarCoilPins).Concat(c.StarInterlockPins).ToArray());
                RequireDistinct(c.TimerCoilPins.Concat(c.TimerStarPins).Concat(c.TimerDeltaPins).ToArray());
                RequireDistinct(c.StartCommandNet, c.CoilReturnNet);
                CheckTerminalNumbers(c.Terminals, 7);
                RequireList(c.Cores, 7, "Cores");
                RequireList(c.MotorPrimaryPins, 3, "MotorPrimaryPins");
                RequireList(c.MotorSecondaryPins, 3, "MotorSecondaryPins");
                RequireDistinct(c.MotorPrimaryPins.Concat(c.MotorSecondaryPins).Concat(new[] { c.MotorEarthPin }).ToArray());

                var live = c.Incoming.Take(3).Concat(c.Terminals.Take(6)).Concat(c.Cores.Take(6))
                    .Concat(c.MotorPrimaryPins).Concat(c.MotorSecondaryPins)
                    .Concat(new[] { c.StartCommandNet, c.CoilReturnNet });
                if (live.Any(IsProtective) || !IsProtective(c.Incoming[3]) || !IsProtective(c.MotorEarthPin) ||
                    IsPhaseOrNeutral(c.Terminals[6]) || IsPhaseOrNeutral(c.Cores[6]))
                    throw new ArgumentException("Keep PE strictly on the 7th path of the Star-Delta starter.");
                if (c.CoreMap == null) throw new ArgumentNullException("config.CoreMap");
            }

            internal static CircuitBlockResult BuildStarDeltaStarter(Page page, StarDeltaStarterConfig c)
            {
                if (page == null) throw new ArgumentNullException("page");
                ValidateStarDeltaStarter(c);
                double grid = c.GridMm;
                double left = SnapUp(c.BottomLeft.X, grid);
                double right = SnapDown(c.TopRight.X, grid);
                double bottom = SnapUp(c.BottomLeft.Y, grid);
                double top = SnapDown(c.TopRight.Y, grid);
                if (top - bottom < 40 * grid || right - left < 56 * grid)
                    throw new ArgumentException("Star-Delta starter page requires a wider or taller usable frame.");

                var result = new CircuitBlockResult();
                double mainX = left + 8 * grid;
                double brkY = top - 8 * grid;
                double kmY = top - 17 * grid;
                double termY = top - 25 * grid;
                double strandTop = termY - 3 * grid;
                double strandBottom = strandTop - 4 * grid;
                double motorTop = strandBottom - 3 * grid;
                double motorBottom = motorTop - 4 * grid;
                if (motorBottom < bottom)
                    throw new ArgumentException("Insufficient vertical clearance for Star-Delta starter motor section.");

                // Main 3-pole breaker
                var breaker = AddBreaker(page, c.BreakerTag, new PointD(mainX, brkY), 3, c.BreakerPart,
                    c.ProtectionDescription, c.BreakerPins, pendingArticle: String.IsNullOrWhiteSpace(c.BreakerPart));
                int[] brkUp, brkDown;
                ConfigurePoleDevice(breaker, 3, new PointD(mainX, brkY), c.BreakerPins, out brkUp, out brkDown);
                ArrangeLeftLabels(breaker, mainX - breaker.Location.X - 6, 4);
                result.Functions.Add(breaker);

                // Main contactor KM_M
                var kmMain = PlaceDevice(page, c.MainContactorTag, "IEC_symbol", "SL3", 0, new PointD(mainX, kmY),
                    "主接触器主触点", pins: c.MainContactorPins, main: false);
                int[] mainUp, mainDown;
                ConfigurePoleDevice(kmMain, 3, new PointD(mainX, kmY), c.MainContactorPins, out mainUp, out mainDown);
                ArrangeLeftLabels(kmMain, mainX - kmMain.Location.X - 6, 4);
                result.Functions.Add(kmMain);
                var brkOutPts = brkDown.Select(i => PinPoint(breaker, i)).ToArray();
                var mainInPts = mainUp.Select(i => PinPoint(kmMain, i)).ToArray();
                var mainOutPts = mainDown.Select(i => PinPoint(kmMain, i)).ToArray();
                FanLanes(page, brkOutPts, mainInPts);

                // Delta contactor KM_D to the right of KM_M
                double deltaX = SnapUp(mainInPts[2].X + 4 * grid, grid);
                var kmDelta = PlaceDevice(page, c.DeltaContactorTag, "IEC_symbol", "SL3", 0, new PointD(deltaX, kmY),
                    "角形接触器主触点", pins: c.DeltaContactorPins, main: false);
                int[] deltaUp, deltaDown;
                ConfigurePoleDevice(kmDelta, 3, new PointD(deltaX, kmY), c.DeltaContactorPins, out deltaUp, out deltaDown);
                result.Functions.Add(kmDelta);
                var deltaInPts = deltaUp.Select(i => PinPoint(kmDelta, i)).ToArray();
                var deltaOutPts = deltaDown.Select(i => PinPoint(kmDelta, i)).ToArray();

                // Feed taps from breaker output to KM_D top on 3 distinct horizontal tiers
                for (int i = 0; i < 3; i++)
                {
                    double ty = brkY - 4 * grid - i * grid;
                    AddTee(page, new PointD(mainInPts[i].X, ty), TeeStem.Right);
                    AddCorner(page, new PointD(deltaInPts[i].X, ty), false, false);
                }

                // Star contactor KM_Y to the right of KM_D
                double starX = SnapUp(deltaInPts[2].X + 4 * grid, grid);
                var kmStar = PlaceDevice(page, c.StarContactorTag, "IEC_symbol", "SL3", 0, new PointD(starX, kmY),
                    "星形接触器主触点", pins: c.StarContactorPins, main: false);
                int[] starUp, starDown;
                ConfigurePoleDevice(kmStar, 3, new PointD(starX, kmY), c.StarContactorPins, out starUp, out starDown);
                result.Functions.Add(kmStar);
                var starInPts = starUp.Select(i => PinPoint(kmStar, i)).ToArray();
                var starOutPts = starDown.Select(i => PinPoint(kmStar, i)).ToArray();

                // Star point shorting bridge across top of KM_Y
                double starBridgeY = kmY + 3 * grid;
                AddCorner(page, new PointD(starInPts[0].X, starBridgeY), true, false);
                AddTee(page, new PointD(starInPts[1].X, starBridgeY), TeeStem.Down);
                AddCorner(page, new PointD(starInPts[2].X, starBridgeY), false, false);

                // Join KM_Y bottom pins onto KM_D bottom output lanes on 3 distinct tiers
                for (int i = 0; i < 3; i++)
                {
                    double by = kmY - 4 * grid - i * grid;
                    AddTee(page, new PointD(deltaOutPts[i].X, by), TeeStem.Right);
                    AddCorner(page, new PointD(starOutPts[i].X, by), false, true);
                }

                // Incoming 3 phases + PE lane
                double peX = SnapUp(starOutPts[2].X + 3 * grid, grid);
                for (int i = 0; i < 3; i++)
                {
                    var u = PinPoint(breaker, brkUp[i]);
                    PlaceReference(page, result, "L" + (i + 1), c.Incoming[i],
                        new PointD(u.X, top - grid - i * 2 * grid), PinBase.Directions.Up);
                }
                PlaceReference(page, result, "PE", c.Incoming[3], new PointD(peX, top - 3 * grid), PinBase.Directions.Up);

                // 7 terminals (U1/V1/W1 + W2/U2/V2 + PE)
                var lanes = new[]
                {
                    mainOutPts[0].X, mainOutPts[1].X, mainOutPts[2].X,
                    deltaOutPts[0].X, deltaOutPts[1].X, deltaOutPts[2].X,
                    peX
                };
                result.Functions.Add(AddTerminalStrip(page, c.StripTag, new PointD(lanes[0] - 2 * grid, termY), "星三角电机端子排"));
                for (int i = 0; i < 7; i++)
                {
                    var t = PlaceAlignedTerminal(page, result, c.StripTag, c.Terminals[i],
                        new PointD(lanes[i], termY), i == 6 ? TerminalKind.ProtectiveEarth : TerminalKind.FeedThrough,
                        null, null, null, false);
                    result.Ports["terminal." + c.Terminals[i]] = PinPoint(t, 0);
                }

                // 7-core motor strand cable + 6-lead motor terminal box (U1/V1/W1/W2/U2/V2/PE)
                var motorAllPins = c.MotorPrimaryPins.Concat(c.MotorSecondaryPins).Concat(new[] { c.MotorEarthPin }).ToArray();
                var strands = Enumerable.Range(0, 7).Select(i => new EplanApiToolkit.Strand(
                    lanes[i], c.Terminals[i] + ":" + motorAllPins[i], c.Cores[i])).ToArray();
                PlaceTrackedStrandCable(page, result, c.CableTag, strandTop, strandBottom, strands,
                    c.CableType, 7, c.CoreMap, c.CablePart, c.CableLength, c.MotorDescription, mainX - 6);

                var motorBox = AddDeviceBox(page, c.MotorTag,
                    new PointD(lanes[0] - grid, motorBottom), new PointD(lanes[6] + grid, motorTop),
                    c.MotorDescription, c.MotorPart);
                if (String.IsNullOrWhiteSpace(c.MotorPart))
                    MarkPending(motorBox, c.MotorDescription, new PointD(2, -3));
                result.Functions.Add(motorBox);
                for (int i = 0; i < 7; i++)
                {
                    PlaceBoxPin(page, result, c.MotorTag, motorAllPins[i],
                        new PointD(lanes[i], motorTop), true, "motor:" + motorAllPins[i]);
                }

                // Right-side control & timer/interlock circuit (4 lanes: KM_M, KT, KM_Y, KM_D)
                double ctrlLeft = SnapUp(peX + 8 * grid, grid);
                double ctrlRight = right - 2 * grid;
                if (ctrlRight - ctrlLeft < 18 * grid)
                    throw new ArgumentException("Insufficient horizontal room for Star-Delta control interlock circuit.");
                var ctrlCols = AutoColumns(ctrlLeft, ctrlRight, 4, grid, 5 * grid, 8 * grid, 0);
                double ctrlTopY = top - 5 * grid;
                double ctrlBotY = bottom + 6 * grid;
                double timerContactY = ctrlTopY - 6 * grid;
                double interlockY = ctrlTopY - 13 * grid;
                double coilY = ctrlBotY + 8 * grid;

                // Shared start command rail (top) and return rail (bottom)
                PlaceReference(page, result, "ctrl.start", c.StartCommandNet, new PointD(ctrlCols[0], top - grid), PinBase.Directions.Up);
                PlaceReference(page, result, "ctrl.return", c.CoilReturnNet, new PointD(ctrlCols[0], bottom + 2 * grid), PinBase.Directions.Down);
                for (int i = 0; i < 4; i++)
                {
                    if (i == 0)
                    {
                        AddTee(page, new PointD(ctrlCols[i], ctrlTopY), TeeStem.Right);
                        AddTee(page, new PointD(ctrlCols[i], ctrlBotY), TeeStem.Right);
                    }
                    else if (i == 3)
                    {
                        AddCorner(page, new PointD(ctrlCols[i], ctrlTopY), false, false);
                        AddCorner(page, new PointD(ctrlCols[i], ctrlBotY), false, true);
                    }
                    else
                    {
                        AddTee(page, new PointD(ctrlCols[i], ctrlTopY), TeeStem.Down);
                        AddTee(page, new PointD(ctrlCols[i], ctrlBotY), TeeStem.Up);
                    }
                }

                // Lane 0: KM_M coil
                var mainCoil = AddCoil(page, c.MainContactorTag, new PointD(ctrlCols[0], coilY), "主接触器线圈", c.MainContactorPart);
                if (String.IsNullOrWhiteSpace(c.MainContactorPart)) MarkPending(mainCoil, "主接触器线圈", new PointD(4, -3));
                ConfigureVerticalTwoPin(mainCoil, c.MainCoilPins, new PointD(ctrlCols[0], coilY));
                result.Functions.Add(mainCoil);

                // Lane 1: KT timer coil
                var timerCoil = AddCoil(page, c.TimerTag, new PointD(ctrlCols[1], coilY), c.TimerDescription, c.TimerPart);
                if (String.IsNullOrWhiteSpace(c.TimerPart)) MarkPending(timerCoil, c.TimerDescription, new PointD(4, -3));
                ConfigureVerticalTwoPin(timerCoil, c.TimerCoilPins, new PointD(ctrlCols[1], coilY));
                result.Functions.Add(timerCoil);

                // Lane 2: KT NC -> KM_D NC interlock -> KM_Y coil
                var ktStar = AddContactNC(page, c.TimerTag, new PointD(ctrlCols[2], timerContactY), "星形延时断开", c.TimerStarPins);
                ConfigureVerticalTwoPin(ktStar, c.TimerStarPins, new PointD(ctrlCols[2], timerContactY));
                result.Functions.Add(ktStar);
                var deltaNc = AddContactNC(page, c.DeltaContactorTag, new PointD(ctrlCols[2], interlockY), "角形互锁", c.DeltaInterlockPins);
                ConfigureVerticalTwoPin(deltaNc, c.DeltaInterlockPins, new PointD(ctrlCols[2], interlockY));
                result.Functions.Add(deltaNc);
                var starCoil = AddCoil(page, c.StarContactorTag, new PointD(ctrlCols[2], coilY), "星形接触器线圈", c.StarContactorPart);
                if (String.IsNullOrWhiteSpace(c.StarContactorPart)) MarkPending(starCoil, "星形接触器线圈", new PointD(4, -3));
                ConfigureVerticalTwoPin(starCoil, c.StarCoilPins, new PointD(ctrlCols[2], coilY));
                result.Functions.Add(starCoil);

                // Lane 3: KT NO -> KM_Y NC interlock -> KM_D coil
                var ktDelta = AddContactNO(page, c.TimerTag, new PointD(ctrlCols[3], timerContactY), "角形延时闭合", c.TimerDeltaPins);
                ConfigureVerticalTwoPin(ktDelta, c.TimerDeltaPins, new PointD(ctrlCols[3], timerContactY));
                result.Functions.Add(ktDelta);
                var starNc = AddContactNC(page, c.StarContactorTag, new PointD(ctrlCols[3], interlockY), "星形互锁", c.StarInterlockPins);
                ConfigureVerticalTwoPin(starNc, c.StarInterlockPins, new PointD(ctrlCols[3], interlockY));
                result.Functions.Add(starNc);
                var deltaCoil = AddCoil(page, c.DeltaContactorTag, new PointD(ctrlCols[3], coilY), "角形接触器线圈", c.DeltaContactorPart);
                if (String.IsNullOrWhiteSpace(c.DeltaContactorPart)) MarkPending(deltaCoil, "角形接触器线圈", new PointD(4, -3));
                ConfigureVerticalTwoPin(deltaCoil, c.DeltaCoilPins, new PointD(ctrlCols[3], coilY));
                result.Functions.Add(deltaCoil);

                return result;
            }

            // =========================================================================
            // 6. Batch Drive Auto-Pagination Planner & Builder
            // =========================================================================

            private sealed class IndexedDrive
            {
                public int Index;
                public DriveBatchEntry Entry;
            }

            private static void ValidateDriveBatch(DriveBatchConfig c)
            {
                if (c == null) throw new ArgumentNullException("config");
                RequireValidArea(c.BottomLeft, c.TopRight);
                RequirePositive(c.GridMm, "GridMm");
                if (c.StartPageCounter < 1)
                    throw new ArgumentOutOfRangeException("StartPageCounter");
                if (c.PageStep < 1)
                    throw new ArgumentOutOfRangeException("PageStep");
                if (c.MaxDirectOnLinePerPage < 1 || c.MaxDirectOnLinePerPage > 3)
                    throw new ArgumentOutOfRangeException("MaxDirectOnLinePerPage", "Direct-on-line supports 1..3 columns per page.");
                if (c.MaxReversingPerPage < 1 || c.MaxReversingPerPage > 2)
                    throw new ArgumentOutOfRangeException("MaxReversingPerPage", "Reversing starter supports 1..2 columns per page.");
                RequirePositive(c.DirectOnLineMinPitchMm, "DirectOnLineMinPitchMm");
                RequirePositive(c.DirectOnLineMaxPitchMm, "DirectOnLineMaxPitchMm");
                RequirePositive(c.ReversingMinPitchMm, "ReversingMinPitchMm");
                RequirePositive(c.ReversingMaxPitchMm, "ReversingMaxPitchMm");
                if (c.DirectOnLineMaxPitchMm < c.DirectOnLineMinPitchMm)
                    throw new ArgumentOutOfRangeException("DirectOnLineMaxPitchMm");
                if (c.ReversingMaxPitchMm < c.ReversingMinPitchMm)
                    throw new ArgumentOutOfRangeException("ReversingMaxPitchMm");
                if (c.Entries == null || c.Entries.Length == 0 || c.Entries.Any(e => e == null))
                    throw new ArgumentException("Supply at least one drive entry.");

                foreach (var entry in c.Entries)
                {
                    if (!Enum.IsDefined(typeof(DriveKind), entry.Kind))
                        throw new ArgumentOutOfRangeException("Kind");
                    int assigned = (entry.DirectOnLine != null ? 1 : 0) + (entry.Reversing != null ? 1 : 0) +
                        (entry.StarDelta != null ? 1 : 0) + (entry.Vfd != null ? 1 : 0) + (entry.Servo != null ? 1 : 0);
                    if (assigned > 1)
                        throw new ArgumentException("Each DriveBatchEntry must populate at most one drive config matching Kind.");
                    bool hasMatch =
                        (entry.Kind == DriveKind.DirectOnLine && entry.DirectOnLine != null) ||
                        (entry.Kind == DriveKind.Reversing && entry.Reversing != null) ||
                        (entry.Kind == DriveKind.StarDelta && entry.StarDelta != null) ||
                        (entry.Kind == DriveKind.Vfd && entry.Vfd != null) ||
                        (entry.Kind == DriveKind.Servo && entry.Servo != null);
                    if (assigned == 1 && !hasMatch)
                        throw new ArgumentException("Populated drive configuration does not match DriveBatchEntry.Kind.");
                }
            }

            internal static PlannedDrivePage[] PlanDrives(DriveBatchConfig config)
            {
                ValidateDriveBatch(config);
                double grid = config.GridMm;
                double originY = SnapDown(config.TopRight.Y - 4 * grid, grid);

                var orderedGroups = new List<List<IndexedDrive>>();
                if (config.GroupByKind)
                {
                    var byKind = new Dictionary<DriveKind, List<IndexedDrive>>();
                    var kindOrder = new List<DriveKind>();
                    for (int i = 0; i < config.Entries.Length; i++)
                    {
                        var kind = config.Entries[i].Kind;
                        List<IndexedDrive> bucket;
                        if (!byKind.TryGetValue(kind, out bucket))
                        {
                            bucket = new List<IndexedDrive>();
                            byKind.Add(kind, bucket);
                            kindOrder.Add(kind);
                        }
                        bucket.Add(new IndexedDrive { Index = i, Entry = config.Entries[i] });
                    }
                    foreach (var kind in kindOrder)
                        orderedGroups.Add(byKind[kind]);
                }
                else
                {
                    for (int i = 0; i < config.Entries.Length; i++)
                    {
                        var item = new IndexedDrive { Index = i, Entry = config.Entries[i] };
                        if (orderedGroups.Count > 0 && orderedGroups[orderedGroups.Count - 1][0].Entry.Kind == item.Entry.Kind)
                            orderedGroups[orderedGroups.Count - 1].Add(item);
                        else
                            orderedGroups.Add(new List<IndexedDrive> { item });
                    }
                }

                var plannedPages = new List<PlannedDrivePage>();
                int pageCounter = config.StartPageCounter;

                foreach (var group in orderedGroups)
                {
                    DriveKind kind = group[0].Entry.Kind;
                    if (kind == DriveKind.DirectOnLine || kind == DriveKind.Reversing)
                    {
                        int maxPerPage = kind == DriveKind.DirectOnLine
                            ? config.MaxDirectOnLinePerPage : config.MaxReversingPerPage;
                        double minPitch = kind == DriveKind.DirectOnLine
                            ? config.DirectOnLineMinPitchMm : config.ReversingMinPitchMm;
                        double maxPitch = kind == DriveKind.DirectOnLine
                            ? config.DirectOnLineMaxPitchMm : config.ReversingMaxPitchMm;
                        double leftInset = 6 * grid;
                        double rightInset = kind == DriveKind.DirectOnLine ? 18 * grid : 28 * grid;
                        double colLeft = SnapUp(config.BottomLeft.X + leftInset, grid);
                        double colRight = SnapDown(config.TopRight.X - rightInset, grid);
                        if (colRight < colLeft)
                            throw new ArgumentException("Frame width is too small to place even one " + kind + " drive column.");

                        int offset = 0;
                        while (offset < group.Count)
                        {
                            int fit = 0;
                            double[] cols = null;
                            int cap = Math.Min(maxPerPage, group.Count - offset);
                            for (int count = cap; count >= 1; count--)
                            {
                                try
                                {
                                    cols = AutoColumns(colLeft, colRight, count, grid, minPitch, maxPitch, 0);
                                    fit = count;
                                    break;
                                }
                                catch (ArgumentException)
                                {
                                }
                            }
                            if (fit == 0)
                                throw new ArgumentException("Cannot fit a " + kind + " column inside the specified frame.");

                            if (kind == DriveKind.DirectOnLine && fit == 1)
                                cols[0] = Math.Max(colLeft, SnapDown(cols[0] - 3 * grid, grid));

                            var slice = group.Skip(offset).Take(fit).ToArray();
                            var slots = new PlannedDriveSlot[fit];
                            for (int s = 0; s < fit; s++)
                            {
                                slots[s] = new PlannedDriveSlot
                                {
                                    EntryIndex = slice[s].Index,
                                    Entry = slice[s].Entry,
                                    ColumnX = cols[s],
                                    OriginY = originY
                                };
                            }
                            plannedPages.Add(new PlannedDrivePage
                            {
                                PageCounter = pageCounter,
                                CounterText = pageCounter.ToString(CultureInfo.InvariantCulture),
                                Kind = kind,
                                Title = BuildDrivePageTitle(kind, slots),
                                Slots = slots,
                                ColumnXs = cols
                            });
                            pageCounter += config.PageStep;
                            offset += fit;
                        }
                    }
                    else
                    {
                        // Single machine per page: StarDelta, Vfd, Servo
                        var centerCol = AutoColumns(config.BottomLeft.X, config.TopRight.X, 1, grid, 20, 48, 2 * grid);
                        foreach (var item in group)
                        {
                            var slot = new PlannedDriveSlot
                            {
                                EntryIndex = item.Index,
                                Entry = item.Entry,
                                ColumnX = centerCol[0],
                                OriginY = originY
                            };
                            plannedPages.Add(new PlannedDrivePage
                            {
                                PageCounter = pageCounter,
                                CounterText = pageCounter.ToString(CultureInfo.InvariantCulture),
                                Kind = kind,
                                Title = BuildDrivePageTitle(kind, new[] { slot }),
                                Slots = new[] { slot },
                                ColumnXs = new[] { centerCol[0] }
                            });
                            pageCounter += config.PageStep;
                        }
                    }
                }

                return plannedPages.ToArray();
            }

            private static string BuildDrivePageTitle(DriveKind kind, PlannedDriveSlot[] slots)
            {
                string prefix;
                switch (kind)
                {
                    case DriveKind.DirectOnLine: prefix = "电机直接启动"; break;
                    case DriveKind.Reversing: prefix = "电机正反转启动"; break;
                    case DriveKind.StarDelta: prefix = "星三角降压启动"; break;
                    case DriveKind.Vfd: prefix = "变频驱动"; break;
                    case DriveKind.Servo: prefix = "伺服驱动"; break;
                    default: prefix = "动力驱动"; break;
                }
                var labels = slots.Select(s => EntryDisplayLabel(s.Entry))
                    .Where(text => !String.IsNullOrWhiteSpace(text)).ToArray();
                if (labels.Length == 0) return prefix;
                if (labels.Length == 1) return prefix + " - " + labels[0];
                return prefix + " (" + String.Join(" / ", labels) + ")";
            }

            private static string EntryDisplayLabel(DriveBatchEntry entry)
            {
                if (!String.IsNullOrWhiteSpace(entry.Label)) return entry.Label.Trim();
                if (entry.DirectOnLine != null && !String.IsNullOrWhiteSpace(entry.DirectOnLine.MotorTag))
                    return entry.DirectOnLine.MotorTag;
                if (entry.Reversing != null && !String.IsNullOrWhiteSpace(entry.Reversing.MotorTag))
                    return entry.Reversing.MotorTag;
                if (entry.StarDelta != null && !String.IsNullOrWhiteSpace(entry.StarDelta.MotorTag))
                    return entry.StarDelta.MotorTag;
                if (entry.Vfd != null && !String.IsNullOrWhiteSpace(entry.Vfd.DriveTag))
                    return entry.Vfd.DriveTag;
                if (entry.Servo != null && !String.IsNullOrWhiteSpace(entry.Servo.DriveTag))
                    return entry.Servo.DriveTag;
                return null;
            }

            internal static DriveBatchBuildResult BuildDrives(Project project, DriveBatchConfig config)
            {
                if (project == null) throw new ArgumentNullException("project");
                var plan = PlanDrives(config);
                var output = new DriveBatchBuildResult();

                foreach (var planned in plan)
                {
                    var page = CreatePage(project, config.Plant, config.Location, planned.CounterText,
                        planned.Title, frame: config.Frame);
                    output.Plan.Add(planned);
                    output.Pages.Add(page);

                    foreach (var slot in planned.Slots)
                    {
                        var entry = slot.Entry;
                        CircuitBlockResult block;
                        switch (entry.Kind)
                        {
                            case DriveKind.DirectOnLine:
                                if (entry.DirectOnLine == null)
                                    throw new ArgumentException("DirectOnLine config is required to build entry " + slot.EntryIndex + ".");
                                block = AddMotorStarterColumn(page, CloneMotorStarter(entry.DirectOnLine, new PointD(slot.ColumnX, slot.OriginY)));
                                if (block.Cables.Count > 0 && block.Terminals.Count >= 4)
                                {
                                    var orderedX = block.Terminals.Select(t => t.Location.X).OrderBy(v => v).ToArray();
                                    double trunkX = (orderedX[1] + orderedX[2]) / 2.0;
                                    bool dolTrunkHandled = false;
                                    DriveRegisterCableCrossingHook(page, block.Cables[0],
                                        new PointD(trunkX, block.Cables[0].Location.Y), null, entry.DirectOnLine.CoreMap, ref dolTrunkHandled);
                                }
                                break;
                            case DriveKind.Reversing:
                                if (entry.Reversing == null)
                                    throw new ArgumentException("Reversing config is required to build entry " + slot.EntryIndex + ".");
                                block = BuildReversingStarter(page, CloneReversingStarter(entry.Reversing, new PointD(slot.ColumnX, slot.OriginY), config.GridMm));
                                break;
                            case DriveKind.StarDelta:
                                if (entry.StarDelta == null)
                                    throw new ArgumentException("StarDelta config is required to build entry " + slot.EntryIndex + ".");
                                block = BuildStarDeltaStarter(page, ApplyAreaIfUnset(entry.StarDelta, config.BottomLeft, config.TopRight, config.GridMm));
                                break;
                            case DriveKind.Vfd:
                                if (entry.Vfd == null)
                                    throw new ArgumentException("Vfd config is required to build entry " + slot.EntryIndex + ".");
                                block = BuildVfdDrive(page, ApplyAreaIfUnset(entry.Vfd, config.BottomLeft, config.TopRight, config.GridMm));
                                break;
                            case DriveKind.Servo:
                                if (entry.Servo == null)
                                    throw new ArgumentException("Servo config is required to build entry " + slot.EntryIndex + ".");
                                block = BuildServoDrive(page, ApplyAreaIfUnset(entry.Servo, config.BottomLeft, config.TopRight, config.GridMm));
                                break;
                            default:
                                throw new ArgumentOutOfRangeException("Kind");
                        }
                        output.Blocks.Add(block);
                    }
                }
                return output;
            }

            private static bool HasArea(PointD bottomLeft, PointD topRight)
            {
                return IsFinite(bottomLeft.X) && IsFinite(bottomLeft.Y) &&
                    IsFinite(topRight.X) && IsFinite(topRight.Y) &&
                    topRight.X > bottomLeft.X && topRight.Y > bottomLeft.Y;
            }

            private static MotorStarterColumnConfig CloneMotorStarter(MotorStarterColumnConfig src, PointD origin)
            {
                return new MotorStarterColumnConfig
                {
                    Origin = origin,
                    BreakerTag = src.BreakerTag,
                    ContactorTag = src.ContactorTag,
                    StripTag = src.StripTag,
                    CableTag = src.CableTag,
                    MotorTag = src.MotorTag,
                    BreakerPart = src.BreakerPart,
                    ContactorPart = src.ContactorPart,
                    MotorPart = src.MotorPart,
                    CablePart = src.CablePart,
                    CableType = src.CableType,
                    CableLength = src.CableLength,
                    PinEvidence = src.PinEvidence,
                    ProtectionDescription = src.ProtectionDescription,
                    MotorDescription = src.MotorDescription,
                    Incoming = src.Incoming,
                    Terminals = src.Terminals,
                    Cores = src.Cores,
                    BreakerPins = src.BreakerPins,
                    MainContactPins = src.MainContactPins,
                    MotorPins = src.MotorPins,
                    CoilPins = src.CoilPins,
                    CoilCommand = src.CoilCommand,
                    CoilReturn = src.CoilReturn,
                    CoreMap = src.CoreMap
                };
            }

            private static ReversingStarterConfig CloneReversingStarter(ReversingStarterConfig src, PointD origin, double grid)
            {
                return new ReversingStarterConfig
                {
                    Origin = origin,
                    GridMm = src.GridMm > 0 ? src.GridMm : grid,
                    BreakerTag = src.BreakerTag,
                    BreakerPart = src.BreakerPart,
                    ProtectionDescription = src.ProtectionDescription,
                    ForwardContactorTag = src.ForwardContactorTag,
                    ForwardContactorPart = src.ForwardContactorPart,
                    ReverseContactorTag = src.ReverseContactorTag,
                    ReverseContactorPart = src.ReverseContactorPart,
                    StripTag = src.StripTag,
                    CableTag = src.CableTag,
                    CablePart = src.CablePart,
                    CableType = src.CableType,
                    CableLength = src.CableLength,
                    MotorTag = src.MotorTag,
                    MotorPart = src.MotorPart,
                    MotorDescription = src.MotorDescription,
                    Incoming = src.Incoming,
                    BreakerPins = src.BreakerPins,
                    ForwardMainPins = src.ForwardMainPins,
                    ReverseMainPins = src.ReverseMainPins,
                    ForwardCoilPins = src.ForwardCoilPins,
                    ReverseCoilPins = src.ReverseCoilPins,
                    ForwardInterlockPins = src.ForwardInterlockPins,
                    ReverseInterlockPins = src.ReverseInterlockPins,
                    ForwardCommandNet = src.ForwardCommandNet,
                    ReverseCommandNet = src.ReverseCommandNet,
                    CoilReturnNet = src.CoilReturnNet,
                    Terminals = src.Terminals,
                    Cores = src.Cores,
                    MotorPins = src.MotorPins,
                    CoreMap = src.CoreMap,
                    PinEvidence = src.PinEvidence
                };
            }

            private static StarDeltaStarterConfig ApplyAreaIfUnset(StarDeltaStarterConfig src,
                PointD bottomLeft, PointD topRight, double grid)
            {
                if (HasArea(src.BottomLeft, src.TopRight)) return src;
                return new StarDeltaStarterConfig
                {
                    BottomLeft = bottomLeft,
                    TopRight = topRight,
                    GridMm = src.GridMm > 0 ? src.GridMm : grid,
                    BreakerTag = src.BreakerTag,
                    BreakerPart = src.BreakerPart,
                    ProtectionDescription = src.ProtectionDescription,
                    MainContactorTag = src.MainContactorTag,
                    MainContactorPart = src.MainContactorPart,
                    DeltaContactorTag = src.DeltaContactorTag,
                    DeltaContactorPart = src.DeltaContactorPart,
                    StarContactorTag = src.StarContactorTag,
                    StarContactorPart = src.StarContactorPart,
                    TimerTag = src.TimerTag,
                    TimerPart = src.TimerPart,
                    TimerDescription = src.TimerDescription,
                    StripTag = src.StripTag,
                    CableTag = src.CableTag,
                    CablePart = src.CablePart,
                    CableType = src.CableType,
                    CableLength = src.CableLength,
                    MotorTag = src.MotorTag,
                    MotorPart = src.MotorPart,
                    MotorDescription = src.MotorDescription,
                    Incoming = src.Incoming,
                    BreakerPins = src.BreakerPins,
                    MainContactorPins = src.MainContactorPins,
                    DeltaContactorPins = src.DeltaContactorPins,
                    StarContactorPins = src.StarContactorPins,
                    MainCoilPins = src.MainCoilPins,
                    DeltaCoilPins = src.DeltaCoilPins,
                    StarCoilPins = src.StarCoilPins,
                    TimerCoilPins = src.TimerCoilPins,
                    TimerStarPins = src.TimerStarPins,
                    TimerDeltaPins = src.TimerDeltaPins,
                    StarInterlockPins = src.StarInterlockPins,
                    DeltaInterlockPins = src.DeltaInterlockPins,
                    StartCommandNet = src.StartCommandNet,
                    CoilReturnNet = src.CoilReturnNet,
                    Terminals = src.Terminals,
                    Cores = src.Cores,
                    MotorPrimaryPins = src.MotorPrimaryPins,
                    MotorSecondaryPins = src.MotorSecondaryPins,
                    MotorEarthPin = src.MotorEarthPin,
                    CoreMap = src.CoreMap,
                    PinEvidence = src.PinEvidence
                };
            }

            private static VfdDriveConfig ApplyAreaIfUnset(VfdDriveConfig src,
                PointD bottomLeft, PointD topRight, double grid)
            {
                if (HasArea(src.BottomLeft, src.TopRight)) return src;
                return new VfdDriveConfig
                {
                    BottomLeft = bottomLeft,
                    TopRight = topRight,
                    GridMm = src.GridMm > 0 ? src.GridMm : grid,
                    PowerSupply = src.PowerSupply,
                    DriveTag = src.DriveTag,
                    DrivePart = src.DrivePart,
                    DriveDescription = src.DriveDescription,
                    BreakerTag = src.BreakerTag,
                    BreakerPart = src.BreakerPart,
                    BreakerDescription = src.BreakerDescription,
                    BreakerPins = src.BreakerPins,
                    ContactorTag = src.ContactorTag,
                    ContactorPart = src.ContactorPart,
                    ContactorMainPins = src.ContactorMainPins,
                    ContactorCoilPins = src.ContactorCoilPins,
                    ContactorCoilCommandNet = src.ContactorCoilCommandNet,
                    ContactorCoilReturnNet = src.ContactorCoilReturnNet,
                    PowerIncomingNets = src.PowerIncomingNets,
                    EarthIncomingNet = src.EarthIncomingNet,
                    PowerInputPins = src.PowerInputPins,
                    InputEarthPin = src.InputEarthPin,
                    PowerOutputPins = src.PowerOutputPins,
                    BrakeResistor = src.BrakeResistor,
                    ControlPins = src.ControlPins,
                    NetworkPorts = src.NetworkPorts,
                    StripTag = src.StripTag,
                    Terminals = src.Terminals,
                    FeedTerminalPart = src.FeedTerminalPart,
                    EarthTerminalPart = src.EarthTerminalPart,
                    CableTag = src.CableTag,
                    CableType = src.CableType,
                    CableLength = src.CableLength,
                    CablePart = src.CablePart,
                    CableCores = src.CableCores,
                    ShieldedMotorCable = src.ShieldedMotorCable,
                    CoreMap = src.CoreMap,
                    MotorTag = src.MotorTag,
                    MotorPart = src.MotorPart,
                    MotorDescription = src.MotorDescription,
                    MotorPins = src.MotorPins,
                    PowerPinPitchMm = src.PowerPinPitchMm,
                    ControlPinPitchMm = src.ControlPinPitchMm,
                    SectionGapMm = src.SectionGapMm,
                    SidePaddingMm = src.SidePaddingMm,
                    MinBoxWidthMm = src.MinBoxWidthMm,
                    BoxHeightMm = src.BoxHeightMm,
                    PinEvidence = src.PinEvidence
                };
            }

            private static ServoDriveConfig ApplyAreaIfUnset(ServoDriveConfig src,
                PointD bottomLeft, PointD topRight, double grid)
            {
                if (HasArea(src.BottomLeft, src.TopRight)) return src;
                return new ServoDriveConfig
                {
                    BottomLeft = bottomLeft,
                    TopRight = topRight,
                    GridMm = src.GridMm > 0 ? src.GridMm : grid,
                    PowerSupply = src.PowerSupply,
                    DriveTag = src.DriveTag,
                    DrivePart = src.DrivePart,
                    DriveDescription = src.DriveDescription,
                    BreakerTag = src.BreakerTag,
                    BreakerPart = src.BreakerPart,
                    BreakerDescription = src.BreakerDescription,
                    BreakerPins = src.BreakerPins,
                    PowerIncomingNets = src.PowerIncomingNets,
                    EarthIncomingNet = src.EarthIncomingNet,
                    PowerInputPins = src.PowerInputPins,
                    InputEarthPin = src.InputEarthPin,
                    ControlPowerNets = src.ControlPowerNets,
                    ControlPowerPins = src.ControlPowerPins,
                    ControlBreakerTag = src.ControlBreakerTag,
                    ControlBreakerPart = src.ControlBreakerPart,
                    ControlBreakerPins = src.ControlBreakerPins,
                    MotorOutputPins = src.MotorOutputPins,
                    MotorTag = src.MotorTag,
                    MotorPart = src.MotorPart,
                    MotorDescription = src.MotorDescription,
                    MotorPins = src.MotorPins,
                    PowerCableTag = src.PowerCableTag,
                    PowerCableType = src.PowerCableType,
                    PowerCableLength = src.PowerCableLength,
                    PowerCablePart = src.PowerCablePart,
                    PowerCableCores = src.PowerCableCores,
                    CoreMap = src.CoreMap,
                    Brake = src.Brake,
                    Encoder = src.Encoder,
                    Sto = src.Sto,
                    NetworkPorts = src.NetworkPorts,
                    AuxControlPins = src.AuxControlPins,
                    PowerPinPitchMm = src.PowerPinPitchMm,
                    ControlPinPitchMm = src.ControlPinPitchMm,
                    SectionGapMm = src.SectionGapMm,
                    SidePaddingMm = src.SidePaddingMm,
                    MinBoxWidthMm = src.MinBoxWidthMm,
                    BoxHeightMm = src.BoxHeightMm,
                    PinEvidence = src.PinEvidence
                };
            }
        }

        static partial void DriveRegisterCableCrossingHook(Page page, Cable cable, PointD at,
            string coreId, EplanApiToolkit.CableCoreMap coreMap, ref bool handled);

        static partial void DriveFinalizeTerminalStripHook(Page page, string stripTag, IEnumerable<Terminal> terminals,
            string feedPart, string neutralPart, string earthPart, string stripDescription,
            ref TerminalStrip createdStrip, ref bool handled);
    }
}
