using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        public enum AcInletSystem
        {
            SinglePhaseThreeWire = 3,
            ThreePhaseFourWire = 4,
            ThreePhaseFiveWire = 5
        }

        public enum AcInletLayoutStyle
        {
            R05BottomUp = 0,
            TopDown = 1
        }

        public enum DrivePowerSupplyKind
        {
            SinglePhase = 2,
            ThreePhase = 3,
            DcBus = 4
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
            public AcInletLayoutStyle LayoutStyle = AcInletLayoutStyle.R05BottomUp;
            public string SupplyCaption;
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
            public string WarningText = "断开主开关后仍会有电压存在";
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
            public string DriveMacroPath;
            public int DriveMacroVariant = 0;
            public string[] NoteLines;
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
            public string BrakePart;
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
            public string DriveMacroPath;
            public int DriveMacroVariant = 0;
            public string KitNote;
            public string FieldLocationCaption;
            public string[] HarnessCheckNotes;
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

            private static int PowerSupplyPoleCount(DrivePowerSupplyKind kind)
            {
                return kind == DrivePowerSupplyKind.ThreePhase ? 3 : 2;
            }

            private static bool IsProtective(string value)
            {
                if (String.IsNullOrWhiteSpace(value)) return false;
                return Regex.IsMatch(value,
                    @"(?:^|[^A-Z])(?:(?:PEN|PE|GN[ /-]?YE|YE[ /-]?GN)(?:[0-9]*$|(?:_|-)[0-9]+$|(?=[/\s,;:)\]]|$)))|黄绿|绿黄|⏚|保护接地",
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

            private static System.Reflection.PropertyInfo FindScalarPropertySafe(Type type, string name)
            {
                if (type == null || String.IsNullOrEmpty(name)) return null;
                const System.Reflection.BindingFlags flags =
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.DeclaredOnly;
                for (Type t = type; t != null; t = t.BaseType)
                {
                    var props = t.GetProperties(flags);
                    for (int i = 0; i < props.Length; i++)
                    {
                        if (String.Equals(props[i].Name, name, StringComparison.Ordinal) &&
                            props[i].GetIndexParameters().Length == 0)
                            return props[i];
                    }
                }
                var allProps = type.GetProperties(
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                for (int i = 0; i < allProps.Length; i++)
                {
                    if (String.Equals(allProps[i].Name, name, StringComparison.Ordinal) &&
                        allProps[i].GetIndexParameters().Length == 0)
                        return allProps[i];
                }
                return null;
            }

            private static void SetShortVisibleNameSafe(Function function, string fullTag)
            {
                if (function == null || String.IsNullOrWhiteSpace(fullTag)) return;
                int plus = fullTag.IndexOf('+');
                string visible = plus >= 0 ? fullTag.Substring(plus) : fullTag;
                try
                {
                    var prop = FindScalarPropertySafe(function.GetType(), "VisibleName");
                    if (prop != null && prop.CanWrite)
                    {
                        prop.SetValue(function, visible, null);
                        if (!String.Equals(function.Name, fullTag, StringComparison.Ordinal))
                            function.Name = fullTag;
                    }
                }
                catch (BaseException) { }
                catch (System.Reflection.AmbiguousMatchException) { }
                catch (System.Reflection.TargetInvocationException) { }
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

            private static void WireNetworkPortFromPoint(Page page, CircuitBlockResult result, DriveNetworkPort port,
                PointD pinPos, double leadLength, string portKey, PinBase.Directions? pinDir = null)
            {
                PinBase.Directions dir = pinDir.HasValue
                    ? pinDir.Value
                    : (port.Side == PinEdgeSide.Top ? PinBase.Directions.Up : PinBase.Directions.Down);
                result.Ports[portKey] = pinPos;
                PointD refPos;
                InterruptionPoint ip;
                if (dir == PinBase.Directions.Left)
                {
                    refPos = new PointD(pinPos.X - leadLength, pinPos.Y);
                    ip = AddInterruptionLeft(page, port.PeerNet, refPos, port.IsStarSource);
                }
                else if (dir == PinBase.Directions.Right)
                {
                    refPos = new PointD(pinPos.X + leadLength, pinPos.Y);
                    ip = AddInterruptionRight(page, port.PeerNet, refPos, port.IsStarSource);
                }
                else if (dir == PinBase.Directions.Up)
                {
                    refPos = new PointD(pinPos.X, pinPos.Y + leadLength);
                    ip = AddInterruptionUp(page, port.PeerNet, refPos, port.IsStarSource);
                }
                else
                {
                    refPos = new PointD(pinPos.X, pinPos.Y - leadLength);
                    ip = AddInterruptionDown(page, port.PeerNet, refPos, port.IsStarSource);
                }
                result.Interruptions.Add(ip);
                result.Ports[portKey + ".ref"] = ip.Location;
                if (!String.IsNullOrWhiteSpace(port.CableTag))
                {
                    string cableType = String.IsNullOrWhiteSpace(port.CableType) ? "ETH" : port.CableType;
                    Cable cable;
                    if (dir == PinBase.Directions.Left || dir == PinBase.Directions.Right)
                    {
                        double midX = (pinPos.X + refPos.X) / 2.0;
                        cable = AddCableDefinition(page, port.CableTag, new PointD(midX, pinPos.Y - 2),
                            new PointD(midX, pinPos.Y + 2), true, cableType, null, 1, port.Description);
                    }
                    else
                    {
                        double midY = (pinPos.Y + refPos.Y) / 2.0;
                        cable = AddCableDefinition(page, port.CableTag, new PointD(pinPos.X - 2, midY),
                            new PointD(pinPos.X + 2, midY), true, cableType, null, 1, port.Description);
                    }
                    result.Cables.Add(cable);
                }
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
                WireNetworkPortFromPoint(page, result, port, PinPoint(socket, 0), leadLength, portKey);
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
                double labelRightX, bool labelOnRight = false, string topNote = null, string botNote = null,
                bool drawCoreSlash = false)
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
                double midY = (topY + bottomY) / 2.0;
                if (labelOnRight)
                {
                    double rx = trunkX + 6.0 - cable.Location.X;
                    double ry = midY + 4.0 - cable.Location.Y;
                    EplanApiToolkit.AppendProperty(cable, new AnyPropertyId { AsInt = 20010 },
                        new PointD(rx, ry), 1.8, G.TextBase.JustificationType.TopLeft);
                    if (!String.IsNullOrWhiteSpace(partNumber))
                        ShowArticlePartNr(cable, new PointD(rx, ry - 3.2), 1.5, G.TextBase.JustificationType.TopLeft);
                    EplanApiToolkit.AppendProperty(cable, Properties.Function.FUNC_TEXT,
                        new PointD(rx, ry - (!String.IsNullOrWhiteSpace(partNumber) ? 6.4 : 3.2)), 1.5,
                        G.TextBase.JustificationType.TopLeft);
                }
                else
                {
                    ArrangeLeftLabels(cable, labelRightX - cable.Location.X, midY - cable.Location.Y);
                }
                FormatNewStrandCores(page, existing, strands, topY);

                if (drawCoreSlash && topY - bottomY >= 12.0)
                {
                    double slashY = Math.Min(topY - 3.5, midY + Math.Min(7.5, (topY - midY) * 0.55));
                    var slash = new G.Line();
                    slash.Create(page, new PointD(trunkX - 1.8, slashY - 1.8), new PointD(trunkX + 1.8, slashY + 1.8));
                    var countLbl = AddZoneLabel(page, strands.Length.ToString(CultureInfo.InvariantCulture),
                        new PointD(trunkX - 2.4, slashY - 0.8), 1.55);
                    countLbl.Justification = G.TextBase.JustificationType.BottomRight;
                }
                if (topY - bottomY >= 20.0)
                {
                    if (!String.IsNullOrWhiteSpace(topNote))
                    {
                        var tn = AddZoneLabel(page, topNote, new PointD(trunkX + 2.5, topY - 1.8), 1.45);
                        tn.Justification = G.TextBase.JustificationType.TopLeft;
                    }
                    if (!String.IsNullOrWhiteSpace(botNote))
                    {
                        var bn = AddZoneLabel(page, botNote, new PointD(trunkX + 2.5, bottomY + 1.8), 1.45);
                        bn.Justification = G.TextBase.JustificationType.BottomLeft;
                    }
                }
                return cable;
            }

            private static string ShortTagOnly(string fullTag)
            {
                if (String.IsNullOrWhiteSpace(fullTag)) return "";
                int dash = fullTag.IndexOf('-');
                return dash >= 0 ? fullTag.Substring(dash) : fullTag.Trim();
            }

            private static void DrawDriveFieldLocationBox(Page page, string motorTag, PointD bottomLeft, PointD topRight,
                string caption, bool captionAtBottomRight = false)
            {
                string plant = null;
                string loc = null;
                if (!String.IsNullOrWhiteSpace(motorTag))
                {
                    var match = Regex.Match(motorTag.Trim(), @"^=(?<plant>[^+=:-]+)\+(?<loc>[^+=:-]+)");
                    if (match.Success)
                    {
                        plant = match.Groups["plant"].Value;
                        loc = match.Groups["loc"].Value;
                    }
                }
                if (!String.IsNullOrWhiteSpace(plant) && !String.IsNullOrWhiteSpace(loc))
                {
                    var box = AddLocationBox(page, plant, loc, bottomLeft, topRight);
                    var border = box.GetGraphics() as G.GraphicalPlacement;
                    if (border != null)
                    {
                        var cur = border.Pen;
                        double w = cur.Width > 0 ? cur.Width : 0.18;
                        border.Pen = new G.Pen(134, 1, 1.0, w, cur.LineEndType);
                    }
                }
                else
                {
                    EplanApiToolkit.DashedRectC(page, bottomLeft, topRight, 134, 0.18, 2.6, 1.6);
                }
                if (!String.IsNullOrWhiteSpace(caption))
                {
                    double maxCapW = Math.Max(14.0, topRight.X - bottomLeft.X - 6.0);
                    double prefH = captionAtBottomRight ? 1.65 : 1.85;
                    double capH = FitTextHeightMm(caption.Trim(), maxCapW, prefH, 1.1);
                    if (captionAtBottomRight)
                    {
                        var lbl = AddZoneLabel(page, caption, new PointD(topRight.X - 3.0, bottomLeft.Y + 1.4), capH);
                        lbl.Justification = G.TextBase.JustificationType.BottomRight;
                    }
                    else
                    {
                        var lbl = AddZoneLabel(page, caption, new PointD((bottomLeft.X + topRight.X) / 2.0, topRight.Y - 1.8), capH);
                        lbl.Justification = G.TextBase.JustificationType.TopCenter;
                    }
                }
            }

            private static void DrawBorderedNoteCard(Page page, PointD bottomLeft, PointD topRight, string title, string[] rawLines)
            {
                var inputLines = new List<string>();
                if (!String.IsNullOrWhiteSpace(title)) inputLines.Add(title.Trim());
                if (rawLines != null)
                {
                    foreach (string l in rawLines)
                    {
                        if (!String.IsNullOrWhiteSpace(l)) inputLines.Add(l.Trim());
                    }
                }
                if (inputLines.Count == 0) return;

                var frame = new G.Rectangle();
                frame.Create(page);
                frame.SetArea(bottomLeft, topRight);
                frame.Pen = new G.Pen(0, 0, 1.0, 0.24, frame.Pen.LineEndType);

                double width = topRight.X - bottomLeft.X;
                double height = topRight.Y - bottomLeft.Y;
                double innerW = Math.Max(16.0, width - 7.0);
                var lines = new List<string>();
                for (int i = 0; i < inputLines.Count; i++)
                {
                    bool isTitle = i == 0 && !String.IsNullOrWhiteSpace(title);
                    double testH = isTitle ? 1.65 : 1.35;
                    string wrapped = EstimateTextWidthMm(inputLines[i], testH) > innerW
                        ? WrapTextToWidth(inputLines[i], innerW, testH, isTitle ? 2 : 3)
                        : inputLines[i];
                    foreach (string seg in wrapped.Split('\n'))
                    {
                        string trimmed = seg.Trim();
                        if (trimmed.Length > 0) lines.Add(trimmed);
                    }
                }
                if (lines.Count == 0) return;

                double fontH = 1.65;
                foreach (string l in lines)
                    fontH = Math.Min(fontH, FitTextHeightMm(l, innerW, 1.65, 1.0));
                fontH = Math.Min(fontH, (height - 6.0) / Math.Max(2.0, lines.Count * 1.85));
                if (fontH < 1.0) fontH = 1.0;
                double stepY = Math.Min(6.5, (height - 6.0) / Math.Max(1, lines.Count));
                double curY = topRight.Y - 3.2;
                for (int i = 0; i < lines.Count; i++)
                {
                    double h = (i == 0 && !String.IsNullOrWhiteSpace(title))
                        ? FitTextHeightMm(lines[i], innerW, Math.Min(1.85, fontH + 0.15), 1.05)
                        : fontH;
                    var t = AddZoneLabel(page, lines[i], new PointD(bottomLeft.X + 3.5, curY - i * stepY), h);
                    t.Justification = G.TextBase.JustificationType.TopLeft;
                }
            }

            private static void DrawR05WarningBox(Page page, PointD bottomLeft, PointD topRight, string warningText)
            {
                var frame = new G.Rectangle();
                frame.Create(page);
                frame.SetArea(bottomLeft, topRight);
                frame.Pen = new G.Pen(0, 0, 1.0, 0.28, frame.Pen.LineEndType);

                double w = topRight.X - bottomLeft.X;
                double h = topRight.Y - bottomLeft.Y;
                double cx = (bottomLeft.X + topRight.X) / 2.0;

                double titleH = Math.Min(4.6, Math.Max(2.4, h * 0.08));
                var title = AddZoneLabel(page, "小心!", new PointD(cx, topRight.Y - h * 0.22), titleH);
                title.Justification = G.TextBase.JustificationType.BottomCenter;

                // 3-segment R05 lightning bolt polyline matching page-010.png
                double boltTopY = topRight.Y - h * 0.34;
                double boltMidY = topRight.Y - h * 0.52;
                double boltBotY = topRight.Y - h * 0.70;
                double dx = Math.Min(w * 0.10, 6.0);
                var p0 = new PointD(cx + dx * 0.15, boltTopY);
                var p1 = new PointD(cx - dx, boltMidY);
                var p2 = new PointD(cx + dx * 0.5, boltMidY);
                var p3 = new PointD(cx - dx * 0.6, boltBotY);
                var boltPts = new[] { p0, p1, p2, p3 };
                for (int i = 0; i < 3; i++)
                {
                    var seg = new G.Line();
                    seg.Create(page, boltPts[i], boltPts[i + 1]);
                    seg.Pen = new G.Pen(0, 0, 1.0, 0.32, seg.Pen.LineEndType);
                }

                string effectiveText = String.IsNullOrWhiteSpace(warningText)
                    ? "断开主开关后仍会有电压存在" : warningText;
                double innerW = Math.Max(12.0, w - 6.0);
                var rawParagraphs = effectiveText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
                    .Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
                if (rawParagraphs.Length == 0) rawParagraphs = new[] { "断开主开关后仍会有电压存在" };
                var lineList = new List<string>();
                foreach (string para in rawParagraphs)
                {
                    string wrapped = EstimateTextWidthMm(para, 1.8) > innerW
                        ? WrapTextToWidth(para, innerW, 1.8, 3)
                        : para;
                    foreach (string seg in wrapped.Split('\n'))
                    {
                        string trimmed = seg.Trim();
                        if (trimmed.Length > 0) lineList.Add(trimmed);
                    }
                }
                var lines = lineList.Count > 0 ? lineList.ToArray() : new[] { "断开主开关后仍会有电压存在" };
                double availTextH = Math.Max(6.0, boltBotY - bottomLeft.Y - 6.0);
                double textH = 2.6;
                foreach (string l in lines)
                    textH = Math.Min(textH, FitTextHeightMm(l, innerW, 2.6, 1.15));
                textH = Math.Min(textH, availTextH / Math.Max(1.0, lines.Length * 1.55));
                if (textH < 1.15) textH = 1.15;
                double step = textH * 1.55;
                double firstY = bottomLeft.Y + (availTextH + (lines.Length - 1) * step) / 2.0 + 1.5;
                for (int i = 0; i < lines.Length; i++)
                {
                    var lineLbl = AddZoneLabel(page, lines[i], new PointD(cx, firstY - i * step), textH);
                    lineLbl.Justification = G.TextBase.JustificationType.BottomCenter;
                }
            }

            private static string ResolveDriveMacroFilePath(string raw)
            {
                if (String.IsNullOrWhiteSpace(raw)) return null;
                try
                {
                    string expanded = PathMap.SubstitutePath(raw.Trim());
                    if (String.IsNullOrWhiteSpace(expanded)) return null;
                    if (!Path.IsPathRooted(expanded))
                    {
                        string root = PathMap.SubstitutePath("$(MD_MACROS)");
                        if (!String.IsNullOrWhiteSpace(root))
                            expanded = Path.Combine(root, expanded);
                    }
                    return Path.GetFullPath(expanded);
                }
                catch (BaseException) { return null; }
                catch (ArgumentException) { return null; }
                catch (IOException) { return null; }
            }

            private static string[] CollectDriveMacroCandidates(Project project, string explicitPath, string partNumber)
            {
                var candidates = new List<string>();
                Action<string> add = delegate(string raw)
                {
                    if (String.IsNullOrWhiteSpace(raw)) return;
                    string resolved = ResolveDriveMacroFilePath(raw);
                    if (!String.IsNullOrWhiteSpace(resolved) && File.Exists(resolved) &&
                        !candidates.Contains(resolved, StringComparer.OrdinalIgnoreCase))
                        candidates.Add(resolved);
                };
                add(explicitPath);
                if (project != null && !String.IsNullOrWhiteSpace(partNumber))
                {
                    var article = EplanProjectCli.SafeProjectArticles(project).FirstOrDefault(a =>
                        a != null && a.IsValid &&
                        String.Equals(a.PartNr, partNumber, StringComparison.OrdinalIgnoreCase));
                    if (article != null)
                    {
                        try { add(article.Properties.ARTICLE_MACRO.IsEmpty ? null : (string)article.Properties.ARTICLE_MACRO); }
                        catch (BaseException) { }
                        try { add(article.Properties.ARTICLE_GROUPSYMBOLMACRO.IsEmpty ? null : (string)article.Properties.ARTICLE_GROUPSYMBOLMACRO); }
                        catch (BaseException) { }
                    }
                }
                return candidates.ToArray();
            }

            private static string CleanDriveMultiLangText(string raw)
            {
                if (String.IsNullOrWhiteSpace(raw)) return "";
                string s = raw.Trim();
                int semi = s.IndexOf(';');
                if (semi > 0) s = s.Substring(0, semi).Trim();
                int at = s.IndexOf('@');
                if (at >= 0 && at <= 8) s = s.Substring(at + 1).Trim();
                return s;
            }

            private static string ReadDriveMacroPinName(Function fn, int pinIndex)
            {
                try
                {
                    string direct = fn.Pins[pinIndex].Name;
                    if (!String.IsNullOrWhiteSpace(direct)) return direct.Trim();
                }
                catch (BaseException) { }
                try
                {
                    var prop = fn.Properties.FUNC_CONNECTIONDESIGNATION[pinIndex + 1];
                    if (!prop.IsEmpty)
                    {
                        string val = CleanDriveMultiLangText(Convert.ToString((object)prop, CultureInfo.InvariantCulture));
                        if (!String.IsNullOrWhiteSpace(val)) return val;
                    }
                }
                catch (BaseException) { }
                return "";
            }

            private static string ReadDriveMacroPinDescription(Function fn, int pinIndex)
            {
                try
                {
                    var prop = fn.Properties.FUNC_CONNECTIONDESCRIPTION[pinIndex + 1];
                    if (!prop.IsEmpty)
                    {
                        try
                        {
                            var ml = prop.ToMultiLangString();
                            string[] langs =
                            {
                                ml.GetStringToDisplay(ISOCode.Language.L___),
                                ml.GetStringToDisplay(ISOCode.Language.L_en_US),
                                ml.GetStringToDisplay(ISOCode.Language.L_zh_CN)
                            };
                            foreach (string candidate in langs)
                            {
                                string cleaned = CleanDriveMultiLangText(candidate);
                                if (cleaned.Length > 0) return cleaned;
                            }
                        }
                        catch (BaseException) { }
                        string fallback = CleanDriveMultiLangText(Convert.ToString((object)prop, CultureInfo.InvariantCulture));
                        if (fallback.Length > 0) return fallback;
                    }
                }
                catch (BaseException) { }
                return "";
            }

            private enum DrivePinSection
            {
                TopPower = 0,
                TopControlPower = 1,
                TopBrake = 2,
                TopSto = 3,
                TopControl = 4,
                TopNetwork = 5,
                BottomPower = 6,
                BottomBrakeCmd = 7,
                BottomEncoder = 8,
                BottomSto = 9,
                BottomControl = 10,
                BottomNetwork = 11
            }

            private sealed class DrivePinRequest
            {
                public string Key;
                public string RequestedName;
                public bool IsTop;
                public DrivePinSection Section;
                public bool IsEarth;
            }

            private sealed class DriveMacroPin
            {
                public PointD Location;
                public string Designation;
                public string Description;
                public bool IsTop;
                public PinBase.Directions Direction;
            }

            private sealed class PlacedDriveMacroInfo
            {
                public Function MainFunction;
                public double BoxLeft;
                public double BoxRight;
                public double BoxBottom;
                public double BoxTop;
                public double PinMinY;
                public double PinMaxY;
                public readonly List<DriveMacroPin> TopPinList = new List<DriveMacroPin>();
                public readonly List<DriveMacroPin> BottomPinList = new List<DriveMacroPin>();
                public readonly List<DriveMacroPin> LeftPinList = new List<DriveMacroPin>();
                public readonly List<DriveMacroPin> RightPinList = new List<DriveMacroPin>();
                public readonly Dictionary<string, PointD> Resolved = new Dictionary<string, PointD>(StringComparer.OrdinalIgnoreCase);
                public readonly Dictionary<string, PinBase.Directions> ResolvedDirections = new Dictionary<string, PinBase.Directions>(StringComparer.OrdinalIgnoreCase);
            }

            private static PinBase.Directions GetMacroPinDirection(PlacedDriveMacroInfo macro, string key, PinBase.Directions fallback)
            {
                PinBase.Directions dir;
                if (macro != null && !String.IsNullOrWhiteSpace(key) && macro.ResolvedDirections.TryGetValue(key, out dir))
                    return dir;
                return fallback;
            }

            private static PlacedDriveMacroInfo ScanDriveMacroFunctions(Function[] addedFuncs)
            {
                var info = new PlacedDriveMacroInfo
                {
                    BoxLeft = Double.MaxValue,
                    BoxRight = Double.MinValue,
                    BoxBottom = Double.MaxValue,
                    BoxTop = Double.MinValue,
                    PinMinY = Double.MaxValue,
                    PinMaxY = Double.MinValue
                };
                var collected = new List<Tuple<string, string, PointD, PinBase.Directions>>();
                foreach (var fn in addedFuncs)
                {
                    if (fn == null || !fn.IsValid || fn is ConnectionDefinitionPoint) continue;
                    try
                    {
                        var bb = fn.GetBoundingBox();
                        if (bb != null && bb.Length >= 2)
                        {
                            info.BoxLeft = Math.Min(info.BoxLeft, Math.Min(bb[0].X, bb[1].X));
                            info.BoxRight = Math.Max(info.BoxRight, Math.Max(bb[0].X, bb[1].X));
                            info.BoxBottom = Math.Min(info.BoxBottom, Math.Min(bb[0].Y, bb[1].Y));
                            info.BoxTop = Math.Max(info.BoxTop, Math.Max(bb[0].Y, bb[1].Y));
                        }
                    }
                    catch (BaseException) { }
                    if (fn.Pins == null) continue;
                    for (int i = 0; i < fn.Pins.Length; i++)
                    {
                        PointD abs = PinPoint(fn, i);
                        string desig = ReadDriveMacroPinName(fn, i);
                        string desc = ReadDriveMacroPinDescription(fn, i);
                        if (!String.IsNullOrWhiteSpace(desig) || !String.IsNullOrWhiteSpace(desc))
                            collected.Add(Tuple.Create(desig, desc, abs, fn.Pins[i].Direction));
                        info.BoxLeft = Math.Min(info.BoxLeft, abs.X);
                        info.BoxRight = Math.Max(info.BoxRight, abs.X);
                        info.BoxBottom = Math.Min(info.BoxBottom, abs.Y);
                        info.BoxTop = Math.Max(info.BoxTop, abs.Y);
                        info.PinMinY = Math.Min(info.PinMinY, abs.Y);
                        info.PinMaxY = Math.Max(info.PinMaxY, abs.Y);
                    }
                }
                if (info.BoxLeft >= info.BoxRight || info.BoxBottom >= info.BoxTop || collected.Count == 0)
                    return null;
                if (info.PinMinY >= info.PinMaxY)
                {
                    info.PinMinY = info.BoxBottom;
                    info.PinMaxY = info.BoxTop;
                }
                double midY = (info.PinMinY + info.PinMaxY) / 2.0;
                foreach (var item in collected)
                {
                    var dir = item.Item4;
                    bool isTop = dir == PinBase.Directions.Up ||
                        (dir != PinBase.Directions.Down && dir != PinBase.Directions.Left && dir != PinBase.Directions.Right && item.Item3.Y >= midY);
                    var record = new DriveMacroPin
                    {
                        Location = item.Item3,
                        Designation = item.Item1,
                        Description = item.Item2,
                        IsTop = isTop,
                        Direction = dir
                    };
                    if (dir == PinBase.Directions.Left) info.LeftPinList.Add(record);
                    else if (dir == PinBase.Directions.Right) info.RightPinList.Add(record);
                    else if (isTop) info.TopPinList.Add(record);
                    else info.BottomPinList.Add(record);
                }
                Comparison<DriveMacroPin> byX = delegate(DriveMacroPin a, DriveMacroPin b)
                {
                    int c = a.Location.X.CompareTo(b.Location.X);
                    return c != 0 ? c : b.Location.Y.CompareTo(a.Location.Y);
                };
                Comparison<DriveMacroPin> byYDesc = delegate(DriveMacroPin a, DriveMacroPin b)
                {
                    int c = b.Location.Y.CompareTo(a.Location.Y);
                    return c != 0 ? c : a.Location.X.CompareTo(b.Location.X);
                };
                info.TopPinList.Sort(byX);
                info.BottomPinList.Sort(byX);
                info.LeftPinList.Sort(byYDesc);
                info.RightPinList.Sort(byYDesc);
                info.MainFunction = addedFuncs.FirstOrDefault(f => f is BoxedDevice)
                    ?? addedFuncs.FirstOrDefault(f => f.IsMainFunction)
                    ?? addedFuncs.FirstOrDefault(f => !(f is ConnectionDefinitionPoint));
                return info;
            }

            private static List<List<DriveMacroPin>> SplitHorizontalPinClusters(List<DriveMacroPin> sortedPins)
            {
                var clusters = new List<List<DriveMacroPin>>();
                if (sortedPins == null || sortedPins.Count == 0) return clusters;
                var gaps = new List<double>();
                for (int i = 1; i < sortedPins.Count; i++)
                {
                    double g = sortedPins[i].Location.X - sortedPins[i - 1].Location.X;
                    if (g > 0.5) gaps.Add(g);
                }
                double splitThreshold = 14.0;
                if (gaps.Count >= 3)
                {
                    gaps.Sort();
                    double median = gaps[gaps.Count / 2];
                    splitThreshold = Math.Max(14.0, median * 1.65);
                }
                var current = new List<DriveMacroPin> { sortedPins[0] };
                for (int i = 1; i < sortedPins.Count; i++)
                {
                    if (sortedPins[i].Location.X - sortedPins[i - 1].Location.X >= splitThreshold)
                    {
                        clusters.Add(current);
                        current = new List<DriveMacroPin>();
                    }
                    current.Add(sortedPins[i]);
                }
                clusters.Add(current);
                return clusters;
            }

            private static string StripConnectorPrefix(string raw)
            {
                if (String.IsNullOrWhiteSpace(raw)) return "";
                string trimmed = raw.Trim();
                int colon = trimmed.LastIndexOf(':');
                return colon >= 0 && colon + 1 < trimmed.Length ? trimmed.Substring(colon + 1).Trim() : trimmed;
            }

            private static bool IsMotorPhaseToken(string token)
            {
                if (String.IsNullOrWhiteSpace(token)) return false;
                return token == "U" || token == "V" || token == "W" ||
                    token == "U1" || token == "V1" || token == "W1" ||
                    token == "U2" || token == "V2" || token == "W2" ||
                    token == "T1" || token == "T2" || token == "T3" ||
                    token.StartsWith("U/", StringComparison.Ordinal) ||
                    token.StartsWith("V/", StringComparison.Ordinal) ||
                    token.StartsWith("W/", StringComparison.Ordinal) ||
                    token.StartsWith("T1/", StringComparison.Ordinal) ||
                    token.StartsWith("T2/", StringComparison.Ordinal) ||
                    token.StartsWith("T3/", StringComparison.Ordinal);
            }

            private static bool DrivePinTextMatches(string candidate, string requested, DrivePinSection section, bool isEarth)
            {
                if (String.IsNullOrWhiteSpace(candidate) || String.IsNullOrWhiteSpace(requested)) return false;
                string cFull = candidate.Trim().ToUpperInvariant();
                string c = StripConnectorPrefix(candidate).ToUpperInvariant();
                string rFull = requested.Trim().ToUpperInvariant();
                string r = StripConnectorPrefix(requested).ToUpperInvariant();
                if (cFull == rFull || c == rFull || c == r) return true;

                if (isEarth)
                    return c == "PE" || c == "PE1" || c == "PE2" || c == "FG" || c == "GND" || c == "EARTH" || c == "E";

                if (section == DrivePinSection.BottomEncoder)
                {
                    if (r == "+5V" || r == "5V" || r == "VCC" || r == "PG5V" || r == "P5")
                        return c == "+5V" || c == "5V" || c == "VCC" || c == "PG5V" || c == "P5" || c.Contains("+5V") || c.Contains("5V");
                    if (r == "0V" || r == "GND" || r == "0V5" || r == "PG0V" || r == "LG")
                        return c == "0V" || c == "GND" || c == "0V5" || c == "GND5" || c == "PG0V" || c == "LG";
                    if (r == "PS+" || r == "SD+" || r == "DATA+" || r == "MR")
                        return c == "PS+" || c == "SD+" || c == "DATA+" || c == "MR" || c.Contains("PS+") || c.Contains("SD+");
                    if (r == "PS-" || r == "SD-" || r == "DATA-" || r == "MRR")
                        return c == "PS-" || c == "SD-" || c == "DATA-" || c == "MRR" || c.Contains("PS-") || c.Contains("SD-");
                    if (r == "SH" || r == "SHIELD" || r == "FG")
                        return c == "SH" || c == "SHIELD" || c == "FG";
                }
                else if (section == DrivePinSection.BottomSto || section == DrivePinSection.TopSto)
                {
                    bool reqCh1 = r.Contains("STO1") || r == "SF1" || r == "STO_A" || r == "STOA" || r == "IN1" || r == "H1" || r == "S1";
                    bool reqCh2 = r.Contains("STO2") || r == "SF2" || r == "STO_B" || r == "STOB" || r == "IN2" || r == "H2" || r == "S2";
                    bool reqCommon = r == "COM-" || r == "STO_COM" || r == "SCOM" || r == "SGND" || r == "HC" || r == "SCM1" || r == "SCM2" || r == "0V_STO" || r == "STO_0V";
                    if (reqCh1)
                        return c.Contains("STO1") || c == "SF1" || c == "STO_A" || c == "STOA" || c == "IN1" || c == "H1" || c == "S1";
                    if (reqCh2)
                        return c.Contains("STO2") || c == "SF2" || c == "STO_B" || c == "STOB" || c == "IN2" || c == "H2" || c == "S2";
                    if (reqCommon)
                        return c == "COM-" || c == "STO_COM" || c == "SCOM" || c == "SGND" || c == "HC" || c == "SCM1" || c == "SCM2" ||
                            c == "0V_STO" || c == "STO_0V" || c.StartsWith("COM-", StringComparison.Ordinal);
                    if (r == "24V" || r == "+24V" || r == "24V_STO" || r == "STO24V")
                        return c == "24V" || c == "+24V" || c.Contains("24V");
                }
                else if (section == DrivePinSection.TopPower)
                {
                    if (r == "L1" || r == "R" || r == "R1") return c == "L1" || c == "R" || c == "R1" || c == "L1/R" || c == "R/L1";
                    if (r == "L2" || r == "S" || r == "S1") return c == "L2" || c == "S" || c == "S1" || c == "L2/S" || c == "S/L2";
                    if (r == "L3" || r == "T" || r == "T1") return c == "L3" || c == "T" || c == "T1" || c == "L3/T" || c == "T/L3";
                    if (r == "L") return c == "L" || c == "L1" || c == "R" || c == "L1/R";
                    if (r == "N") return c == "N" || c == "L2" || c == "S" || c == "L2/S";
                    if (r == "DC+" || r == "+DC" || r == "UD+" || r == "P+" || r == "DCP")
                        return c == "DC+" || c == "+DC" || c == "UD+" || c == "P+" || c == "DCP" || c == "C+";
                    if (r == "DC-" || r == "-DC" || r == "UD-" || r == "N-" || r == "DCN")
                        return c == "DC-" || c == "-DC" || c == "UD-" || c == "N-" || c == "DCN" || c == "C-";
                }
                else if (section == DrivePinSection.BottomPower)
                {
                    if (r == "U" || r == "U1" || r == "U2" || r == "T1")
                        return c == "U" || c == "U1" || c == "U2" || c == "T1" || c.StartsWith("U/", StringComparison.Ordinal) || c.StartsWith("T1/", StringComparison.Ordinal);
                    if (r == "V" || r == "V1" || r == "V2" || r == "T2")
                        return c == "V" || c == "V1" || c == "V2" || c == "T2" || c.StartsWith("V/", StringComparison.Ordinal) || c.StartsWith("T2/", StringComparison.Ordinal);
                    if (r == "W" || r == "W1" || r == "W2" || r == "T3")
                        return c == "W" || c == "W1" || c == "W2" || c == "T3" || c.StartsWith("W/", StringComparison.Ordinal) || c.StartsWith("T3/", StringComparison.Ordinal);
                }
                else if (section == DrivePinSection.TopControlPower)
                {
                    if (r == "24V" || r == "+24V" || r == "L1C" || r == "L+") return c == "24V" || c == "+24V" || c == "L1C" || c == "L+";
                    if (r == "0V" || r == "-V" || r == "L2C" || r == "M") return c == "0V" || c == "GND" || c == "L2C" || c == "M" || c == "-V";
                }
                return false;
            }

            private static bool IsEncoderCluster(List<DriveMacroPin> cluster)
            {
                return cluster.Any(p =>
                {
                    string d = StripConnectorPrefix(p.Description).ToUpperInvariant();
                    string n = StripConnectorPrefix(p.Designation).ToUpperInvariant();
                    return d.Contains("+5V") || d == "5V" || d == "PG5V" || d == "PG0V" ||
                        d.Contains("PS+") || d.Contains("PS-") || d.Contains("SD+") || d.Contains("SD-") ||
                        d == "MR" || d == "MRR" || d == "LG" || d.Contains("ENC") ||
                        n.StartsWith("E", StringComparison.Ordinal) || n == "PG5V" || n == "PG0V" || n == "MR" || n == "MRR";
                });
            }

            private static bool IsStoCluster(List<DriveMacroPin> cluster)
            {
                return cluster.Any(p =>
                {
                    string d = StripConnectorPrefix(p.Description).ToUpperInvariant();
                    string n = StripConnectorPrefix(p.Designation).ToUpperInvariant();
                    return d.Contains("STO") || n.Contains("STO") ||
                        d == "SF1" || d == "SF2" || n == "SF1" || n == "SF2" ||
                        d == "STO_A" || d == "STO_B" || n == "STO_A" || n == "STO_B" ||
                        d == "IN1" || d == "IN2" || d == "SGND" || n == "SGND" ||
                        d == "H1" || d == "H2" || d == "HC" ||
                        d == "S1" || d == "S2" || d == "SCM1" || d == "SCM2" || n == "SCM1" || n == "SCM2";
                });
            }

            private static bool IsMotorPowerCluster(List<DriveMacroPin> cluster)
            {
                int uvw = cluster.Count(p =>
                {
                    string n = StripConnectorPrefix(p.Designation).ToUpperInvariant();
                    string d = StripConnectorPrefix(p.Description).ToUpperInvariant();
                    return IsMotorPhaseToken(n) || IsMotorPhaseToken(d);
                });
                return uvw >= 3;
            }

            private static bool ResolveDriveMacroPins(PlacedDriveMacroInfo info, DrivePinRequest[] requests)
            {
                info.Resolved.Clear();
                info.ResolvedDirections.Clear();
                if (requests == null || requests.Length == 0) return true;

                var botClusters = SplitHorizontalPinClusters(info.BottomPinList);
                var motorCluster = botClusters.FirstOrDefault(IsMotorPowerCluster)
                    ?? (botClusters.Count > 0 ? botClusters[0] : null);
                var stoCluster = botClusters.LastOrDefault(IsStoCluster)
                    ?? (botClusters.Count >= 2 ? botClusters[botClusters.Count - 1] : null);
                var encCluster = botClusters.FirstOrDefault(c => c != motorCluster && c != stoCluster && IsEncoderCluster(c));
                if (encCluster == null && botClusters.Count >= 3)
                {
                    // Encoder plug sits strictly between Motor cluster (leftmost) and STO cluster (rightmost).
                    int motorIdx = botClusters.IndexOf(motorCluster);
                    int stoIdx = botClusters.IndexOf(stoCluster);
                    if (motorIdx >= 0 && stoIdx > motorIdx + 1)
                        encCluster = botClusters[motorIdx + 1];
                }
                var sidePool = info.LeftPinList.Concat(info.RightPinList).ToList();

                var used = new HashSet<DriveMacroPin>();
                Func<List<DriveMacroPin>, DrivePinRequest, bool, DriveMacroPin> findInPool =
                    delegate(List<DriveMacroPin> pool, DrivePinRequest req, bool descriptionOnly)
                {
                    if (pool == null || pool.Count == 0) return null;
                    // Pass 0: exact Description match; Pass 1: alias Description match;
                    // Pass 2 (if !descriptionOnly): exact Designation match; Pass 3: alias Designation match.
                    int maxPass = descriptionOnly ? 2 : 4;
                    for (int pass = 0; pass < maxPass; pass++)
                    {
                        foreach (var pin in pool)
                        {
                            if (used.Contains(pin)) continue;
                            bool hit;
                            if (pass == 0)
                                hit = !String.IsNullOrWhiteSpace(pin.Description) &&
                                    (String.Equals(pin.Description, req.RequestedName, StringComparison.OrdinalIgnoreCase) ||
                                     String.Equals(StripConnectorPrefix(pin.Description), StripConnectorPrefix(req.RequestedName), StringComparison.OrdinalIgnoreCase));
                            else if (pass == 1)
                                hit = DrivePinTextMatches(pin.Description, req.RequestedName, req.Section, req.IsEarth);
                            else if (pass == 2)
                                hit = !String.IsNullOrWhiteSpace(pin.Designation) &&
                                    (String.Equals(pin.Designation, req.RequestedName, StringComparison.OrdinalIgnoreCase) ||
                                     String.Equals(StripConnectorPrefix(pin.Designation), StripConnectorPrefix(req.RequestedName), StringComparison.OrdinalIgnoreCase));
                            else
                                hit = DrivePinTextMatches(pin.Designation, req.RequestedName, req.Section, req.IsEarth);
                            if (hit) return pin;
                        }
                    }
                    return null;
                };

                // Resolve in deterministic section order: Motor Power -> STO -> Encoder -> remaining sections.
                var orderedRequests = requests.OrderBy(r =>
                {
                    if (r.Section == DrivePinSection.BottomPower || r.Section == DrivePinSection.TopPower) return 0;
                    if (r.Section == DrivePinSection.BottomSto || r.Section == DrivePinSection.TopSto) return 1;
                    if (r.Section == DrivePinSection.BottomEncoder) return 2;
                    return 3;
                }).ToArray();

                foreach (var req in orderedRequests)
                {
                    DriveMacroPin chosen = null;
                    if (req.IsTop)
                    {
                        chosen = findInPool(info.TopPinList, req, false);
                        if (chosen == null && sidePool.Count > 0)
                            chosen = findInPool(sidePool, req, false);
                    }
                    else if (req.Section == DrivePinSection.BottomPower)
                    {
                        chosen = findInPool(motorCluster, req, false);
                        if (chosen == null && botClusters.Count <= 1)
                            chosen = findInPool(info.BottomPinList, req, false);
                        if (chosen == null && sidePool.Count > 0)
                            chosen = findInPool(sidePool, req, false);
                    }
                    else if (req.Section == DrivePinSection.BottomSto)
                    {
                        // STO: match Description first (globally on bottom or inside rightmost STO cluster),
                        // then match bare Designation strictly inside the rightmost STO cluster, then side pins!
                        chosen = findInPool(stoCluster, req, true);
                        if (chosen == null)
                            chosen = findInPool(info.BottomPinList.Where(p => motorCluster == null || !motorCluster.Contains(p)).ToList(), req, true);
                        if (chosen == null)
                            chosen = findInPool(stoCluster, req, false);
                        if (chosen == null && botClusters.Count <= 1)
                            chosen = findInPool(info.BottomPinList, req, false);
                        if (chosen == null && sidePool.Count > 0)
                            chosen = findInPool(sidePool, req, false);
                    }
                    else if (req.Section == DrivePinSection.BottomEncoder)
                    {
                        // Encoder: match Description first inside encoder cluster or non-STO/non-motor bottom pins,
                        // then bare Designation STRICTLY inside the Encoder cluster (NEVER STO cluster!), then side pins.
                        var nonStoPool = info.BottomPinList
                            .Where(p => (stoCluster == null || botClusters.Count <= 1 || !stoCluster.Contains(p)) &&
                                        (motorCluster == null || botClusters.Count <= 1 || !motorCluster.Contains(p)))
                            .ToList();
                        chosen = findInPool(encCluster, req, true);
                        if (chosen == null)
                            chosen = findInPool(nonStoPool, req, true);
                        if (chosen == null)
                            chosen = findInPool(encCluster, req, false);
                        if (chosen == null && botClusters.Count <= 1)
                            chosen = findInPool(info.BottomPinList, req, false);
                        if (chosen == null && sidePool.Count > 0)
                            chosen = findInPool(sidePool, req, false);
                    }
                    else
                    {
                        var remainingPool = info.BottomPinList
                            .Where(p => (motorCluster == null || botClusters.Count <= 1 || !motorCluster.Contains(p)))
                            .ToList();
                        chosen = findInPool(remainingPool, req, false);
                        if (chosen == null)
                            chosen = findInPool(info.BottomPinList, req, false);
                        if (chosen == null && sidePool.Count > 0)
                            chosen = findInPool(sidePool, req, false);
                    }

                    if (chosen == null) return false;
                    used.Add(chosen);
                    info.Resolved[req.Key] = chosen.Location;
                    info.ResolvedDirections[req.Key] = chosen.Direction;
                }
                return true;
            }

            private static PlacedDriveMacroInfo TryPlaceDriveVendorMacro(Page page, CircuitBlockResult result,
                string explicitMacroPath, int macroVariant, string driveTag, string drivePart, string driveDescription,
                DrivePinRequest[] pinRequests,
                double targetCenterX, double targetCenterY,
                double minLeft, double maxRight, double minBottom, double maxTop, double grid)
            {
                if (page == null || page.Project == null) return null;
                var candidates = CollectDriveMacroCandidates(page.Project, explicitMacroPath, drivePart);
                if (candidates.Length == 0) return null;

                var variants = new List<int> { macroVariant };
                for (int v = 0; v < 16; v++)
                {
                    if (!variants.Contains(v)) variants.Add(v);
                }

                foreach (string macroPath in candidates)
                {
                    foreach (int variant in variants)
                    {
                        try
                        {
                            using (var probeMacro = new WindowMacro())
                            {
                                probeMacro.Open(macroPath, page.Project, WindowMacro.Enums.RepresentationType.MultiLine, variant, false);
                                if (probeMacro.RepresentationType != WindowMacro.Enums.RepresentationType.MultiLine)
                                    continue;
                            }
                        }
                        catch (BaseException) { continue; }
                        catch (ApplicationException) { continue; }
                        catch (IOException) { continue; }

                        PointD probeOrigin = new PointD(SnapNearest(targetCenterX, grid), SnapNearest(targetCenterY, grid));
                        PointD finalOrigin = probeOrigin;
                        bool probeOk = false;
                        var probePage = new Page();
                        try
                        {
                            probePage.Create(page.Project, DocumentTypeManager.DocumentType.Circuit, new PagePropertyList());
                            new Insert().WindowMacro(macroPath, WindowMacro.Enums.RepresentationType.MultiLine, variant,
                                probePage, probeOrigin, Insert.MoveKind.Absolute, WindowMacro.Enums.NumerationMode.None);
                            foreach (var g in probePage.AllFirstLevelPlacements.OfType<Eplan.EplApi.DataModel.Group>().ToArray())
                                try { if (g.IsValid) g.DeepUnGroup(); } catch (BaseException) { }
                            var probeFuncs = probePage.Functions.Where(f => f != null && f.IsValid).ToArray();
                            var probeBox = probeFuncs.FirstOrDefault(f => f is BoxedDevice);
                            if (probeBox != null)
                            {
                                try
                                {
                                    probeBox.SwitchLocalPropertyPlacements(true);
                                    foreach (var old in probeBox.PropertyPlacements.ToArray()) old.Remove();
                                }
                                catch (BaseException) { }
                            }
                            var scanned = ScanDriveMacroFunctions(probeFuncs);
                            if (scanned != null && ResolveDriveMacroPins(scanned, pinRequests))
                            {
                                double dx = SnapNearest(targetCenterX - (scanned.BoxLeft + scanned.BoxRight) / 2.0, grid);
                                if (scanned.BoxLeft + dx < minLeft)
                                    dx = SnapUp(minLeft - scanned.BoxLeft, grid);
                                if (scanned.BoxRight + dx > maxRight)
                                    dx = SnapDown(maxRight - scanned.BoxRight, grid);
                                double dy = SnapNearest(targetCenterY - (scanned.PinMinY + scanned.PinMaxY) / 2.0, grid);
                                if (scanned.PinMaxY + dy > maxTop)
                                    dy = SnapDown(maxTop - scanned.PinMaxY, grid);
                                if (scanned.PinMinY + dy < minBottom)
                                    dy = SnapUp(minBottom - scanned.PinMinY, grid);
                                if (scanned.BoxLeft + dx >= minLeft - 0.01 && scanned.BoxRight + dx <= maxRight + 0.01 &&
                                    scanned.PinMinY + dy >= minBottom - 0.01 && scanned.PinMaxY + dy <= maxTop + 0.01)
                                {
                                    finalOrigin = new PointD(probeOrigin.X + dx, probeOrigin.Y + dy);
                                    probeOk = true;
                                }
                            }
                        }
                        catch (BaseException) { probeOk = false; }
                        catch (InvalidOperationException) { probeOk = false; }
                        finally
                        {
                            try { if (probePage.IsValid) probePage.Remove(); } catch (BaseException) { }
                        }

                        if (!probeOk) continue;

                        var priorIds = new HashSet<string>(page.AllFirstLevelPlacements
                            .Where(p => p != null && p.IsValid)
                            .Select(p => p.ObjectIdentifier.ToString()), StringComparer.Ordinal);
                        var priorFuncIds = new HashSet<string>(page.Functions
                            .Where(f => f != null && f.IsValid)
                            .Select(f => f.ObjectIdentifier.ToString()), StringComparer.Ordinal);
                        var priorIpNames = new List<Tuple<InterruptionPoint, string>>();
                        foreach (var ip in page.AllFirstLevelPlacements.OfType<InterruptionPoint>().Where(x => x != null && x.IsValid))
                            priorIpNames.Add(Tuple.Create(ip, ip.Name));
                        try
                        {
                            new Insert().WindowMacro(macroPath, WindowMacro.Enums.RepresentationType.MultiLine, variant,
                                page, finalOrigin, Insert.MoveKind.Absolute, WindowMacro.Enums.NumerationMode.None);
                            foreach (var g in page.AllFirstLevelPlacements.OfType<Eplan.EplApi.DataModel.Group>()
                                .Where(g => g.IsValid && !priorIds.Contains(g.ObjectIdentifier.ToString())).ToArray())
                                try { g.DeepUnGroup(); } catch (BaseException) { }
                            foreach (var snap in priorIpNames)
                            {
                                if (snap.Item1 != null && snap.Item1.IsValid && !String.IsNullOrEmpty(snap.Item2)
                                    && !String.Equals(snap.Item1.Name, snap.Item2, StringComparison.Ordinal))
                                {
                                    try { snap.Item1.Name = snap.Item2; } catch (BaseException) { }
                                }
                            }
                            var addedFuncs = page.Functions
                                .Where(f => f != null && f.IsValid && !priorFuncIds.Contains(f.ObjectIdentifier.ToString()))
                                .ToArray();
                            var preBox = addedFuncs.FirstOrDefault(f => f is BoxedDevice);
                            if (preBox != null)
                            {
                                try
                                {
                                    preBox.SwitchLocalPropertyPlacements(true);
                                    foreach (var old in preBox.PropertyPlacements.ToArray()) old.Remove();
                                }
                                catch (BaseException) { }
                            }
                            var placed = ScanDriveMacroFunctions(addedFuncs);
                            if (placed == null || !ResolveDriveMacroPins(placed, pinRequests))
                            {
                                foreach (var item in page.AllFirstLevelPlacements
                                    .Where(p => p != null && p.IsValid && !priorIds.Contains(p.ObjectIdentifier.ToString())).ToArray())
                                    try { item.Remove(); } catch (BaseException) { }
                                continue;
                            }
                            if (placed.MainFunction != null)
                            {
                                placed.MainFunction.IsMainFunction = true;
                                placed.MainFunction.Name = driveTag;
                                SetShortVisibleNameSafe(placed.MainFunction, driveTag);
                                if (!String.IsNullOrWhiteSpace(driveDescription))
                                    placed.MainFunction.Properties.FUNC_TEXT = Localized(driveDescription);
                                if (!String.IsNullOrWhiteSpace(drivePart))
                                {
                                    foreach (var ar in placed.MainFunction.ArticleReferences.ToArray())
                                    {
                                        if (!String.Equals(ar.PartNr, drivePart, StringComparison.OrdinalIgnoreCase))
                                            try { placed.MainFunction.RemoveArticleReference(ar); } catch (BaseException) { }
                                    }
                                    if (!placed.MainFunction.ArticleReferences.Any(ar => String.Equals(ar.PartNr, drivePart, StringComparison.OrdinalIgnoreCase)))
                                        AttachOptionalPart(placed.MainFunction, drivePart);
                                }
                                // Suppress duplicate part/model text over vendor macro's own printed graphic model;
                                // keep only clean left-aligned tag + description in the clear middle band.
                                placed.MainFunction.SwitchLocalPropertyPlacements(true);
                                foreach (var old in placed.MainFunction.PropertyPlacements.ToArray())
                                    old.Remove();
                                double macroW = placed.BoxRight - placed.BoxLeft;
                                double midY = (placed.PinMaxY + placed.PinMinY) / 2.0;
                                double tagX = placed.BoxLeft + Math.Min(46.0, Math.Max(8.0, macroW * 0.20)) - placed.MainFunction.Location.X;
                                double tagY = midY + 3.0 - placed.MainFunction.Location.Y;
                                EplanApiToolkit.AppendProperty(placed.MainFunction, new AnyPropertyId { AsInt = 20010 },
                                    new PointD(tagX, tagY), 2.3, G.TextBase.JustificationType.TopLeft);
                                if (!String.IsNullOrWhiteSpace(driveDescription))
                                {
                                    double descDx = macroW >= 180.0 ? (tagX + 52.0) : tagX;
                                    double descDy = macroW >= 180.0 ? tagY : (tagY - 4.2);
                                    EplanApiToolkit.AppendProperty(placed.MainFunction, Properties.Function.FUNC_TEXT,
                                        new PointD(descDx, descDy), 1.9, G.TextBase.JustificationType.TopLeft);
                                }
                            }
                            foreach (var child in addedFuncs)
                            {
                                if (child == null || child == placed.MainFunction || child is ConnectionDefinitionPoint) continue;
                                try
                                {
                                    // Replicate clean vendor-macro child handling: preserve native pin designations and
                                    // vendor-authored docked pin descriptions (20036/20039) without calling
                                    // SwitchLocalPropertyPlacements(true), which would reset docked top-pin descriptions
                                    // upward onto the drive box outline.
                                    int pinCount = child.Pins == null ? 0 : child.Pins.Length;
                                    var savedPins = new string[pinCount];
                                    for (int pi = 0; pi < pinCount; pi++)
                                    {
                                        try { savedPins[pi] = child.Pins[pi].Name; } catch (BaseException) { savedPins[pi] = ""; }
                                    }
                                    child.IsMainFunction = false;
                                    child.VisibleName = "";
                                    child.Name = driveTag;
                                    for (int pi = 0; pi < pinCount; pi++)
                                    {
                                        if (!String.IsNullOrEmpty(savedPins[pi]))
                                            try { child.Properties.FUNC_CONNECTIONDESIGNATION[pi + 1] = savedPins[pi]; } catch (BaseException) { }
                                    }
                                    if (child.PropertyPlacements != null)
                                    {
                                        foreach (var prop in child.PropertyPlacements.ToArray())
                                        {
                                            int id = prop.DisplayedProperty.AsInt;
                                            if (id == 20010 || id == 20011 || id == 20100)
                                                prop.IsVisible = false;
                                        }
                                    }
                                    KeepChildPinLabelsInsideOutline(child, placed.BoxBottom, placed.BoxTop);
                                }
                                catch (BaseException) { }
                            }
                            foreach (var fn in addedFuncs)
                                if (fn != null && !(fn is ConnectionDefinitionPoint)) result.Functions.Add(fn);
                            return placed;
                        }
                        catch (BaseException)
                        {
                            foreach (var item in page.AllFirstLevelPlacements
                                .Where(p => p != null && p.IsValid && !priorIds.Contains(p.ObjectIdentifier.ToString())).ToArray())
                                try { item.Remove(); } catch (BaseException) { }
                        }
                    }
                }
                return null;
            }

            private static void KeepChildPinLabelsInsideOutline(Function child, double boxBottom, double boxTop)
            {
                if (child == null || child.PropertyPlacements == null || boxTop <= boxBottom) return;
                double cy = child.Location.Y;
                bool nearTop = Math.Abs(cy - boxTop) <= 6.0;
                bool nearBottom = Math.Abs(cy - boxBottom) <= 6.0;
                if (!nearTop && !nearBottom) return;

                foreach (var prop in child.PropertyPlacements.ToArray())
                {
                    if (prop == null || !prop.IsVisible || prop.IsDocked) continue;
                    int id = prop.DisplayedProperty.AsInt;
                    if (id != 20022 && id != 20024 && id != 20036 && id != 20039) continue;
                    double absY = cy + prop.Location.Y;
                    if (nearTop && absY >= boxTop - 1.2)
                    {
                        double targetY = (id == 20024 || id == 20039) ? (boxTop - 6.0) : (boxTop - 3.0);
                        prop.Location = new PointD(prop.Location.X, targetY - cy);
                        prop.Justification = G.TextBase.JustificationType.TopCenter;
                    }
                    else if (nearBottom && absY <= boxBottom + 1.2)
                    {
                        double targetY = (id == 20024 || id == 20039) ? (boxBottom + 6.0) : (boxBottom + 3.0);
                        prop.Location = new PointD(prop.Location.X, targetY - cy);
                        prop.Justification = G.TextBase.JustificationType.BottomCenter;
                    }
                }
            }

            private static PointD[] PlaceMotorWithPe(Page page, CircuitBlockResult result, string motorTag,
                string description, string partNumber, string[] motorPins, PointD uPinTarget, double[] upperLanes,
                double peLaneX, double lowerStrandY, double labelRightX, bool labelsBelow = false)
            {
                double ignoredLocY;
                return PlaceMotorWithPe(page, result, motorTag, description, partNumber, motorPins, uPinTarget,
                    upperLanes, peLaneX, lowerStrandY, labelRightX, labelsBelow, out ignoredLocY);
            }

            private static PointD[] PlaceMotorWithPe(Page page, CircuitBlockResult result, string motorTag,
                string description, string partNumber, string[] motorPins, PointD uPinTarget, double[] upperLanes,
                double peLaneX, double lowerStrandY, double labelRightX, bool labelsBelow, out double motorLocationY)
            {
                var motor = AddMotor3Phase(page, motorTag, uPinTarget, description, partNumber);
                if (String.IsNullOrWhiteSpace(partNumber))
                    MarkPending(motor, description, new PointD(6, -4));
                result.Functions.Add(motor);
                for (int i = 0; i < 4; i++)
                    motor.Properties.FUNC_CONNECTIONDESIGNATION[i + 1] = motorPins[i];
                StripDuplicatePinLabels(motor);
                AlignPin(motor, 0, uPinTarget);
                motorLocationY = motor.Location.Y;
                if (motor.Pins.Take(3).Any(p => p.Direction != PinBase.Directions.Up))
                    throw new InvalidOperationException("Use an M3_1 variant with upward U/V/W pins.");
                var ends = Enumerable.Range(0, 4).Select(i => PinPoint(motor, i)).ToArray();
                if (labelsBelow)
                {
                    motor.SwitchLocalPropertyPlacements(true);
                    foreach (var old in motor.PropertyPlacements.ToArray()) old.Remove();
                    double cx = (ends[0].X + ends[2].X) / 2.0 - motor.Location.X;
                    EplanApiToolkit.AppendProperty(motor, new AnyPropertyId { AsInt = 20010 },
                        new PointD(cx, -14.5), 1.9, G.TextBase.JustificationType.TopCenter);
                    if (!String.IsNullOrWhiteSpace(description))
                        EplanApiToolkit.AppendProperty(motor, Properties.Function.FUNC_TEXT,
                            new PointD(cx, -18.3), 1.55, G.TextBase.JustificationType.TopCenter);
                    if (!String.IsNullOrWhiteSpace(partNumber))
                        ShowArticlePartNr(motor, new PointD(cx, -21.9), 1.4, G.TextBase.JustificationType.TopCenter);
                }
                else
                {
                    ArrangeLeftLabels(motor, labelRightX - motor.Location.X, 4);
                }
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
                    throw new ArgumentOutOfRangeException("System", "Select ThreePhaseFiveWire, ThreePhaseFourWire, or SinglePhaseThreeWire.");
                if (!Enum.IsDefined(typeof(AcInletLayoutStyle), c.LayoutStyle))
                    throw new ArgumentOutOfRangeException("LayoutStyle");

                int count = (int)c.System;
                int poles = c.BreakerPoles == 0 ? (count >= 4 ? 3 : 2) : c.BreakerPoles;
                if ((count == 5 || count == 4) && poles != 3)
                    throw new ArgumentException("Three-phase inlet requires a 3-pole main breaker (FA3).");
                if (count == 3 && (poles < 1 || poles > 2))
                    throw new ArgumentException("SinglePhaseThreeWire inlet requires a 2-pole (FA2) or 1-pole (FA1) main breaker.");

                bool topDown = c.LayoutStyle == AcInletLayoutStyle.TopDown;
                bool hasUpstream = topDown || !String.IsNullOrWhiteSpace(c.UpstreamTag);
                bool hasCable = topDown || !String.IsNullOrWhiteSpace(c.CableTag);

                var tags = new List<string> { c.StripTag, c.BreakerTag };
                if (hasUpstream) tags.Add(c.UpstreamTag);
                if (hasCable) tags.Add(c.CableTag);
                if (c.Spd != null)
                {
                    tags.Add(c.Spd.Tag);
                    if (!String.IsNullOrWhiteSpace(c.Spd.BackupBreakerTag))
                        tags.Add(c.Spd.BackupBreakerTag);
                }
                RequireDistinct(tags.ToArray());
                RequireNames(c.StripDescription, c.BreakerDescription);
                if (hasUpstream) RequireNames(c.UpstreamDescription);
                if (hasCable) RequireNames(c.CableType);
                if (topDown && c.IncludeWarningBox && String.IsNullOrWhiteSpace(c.WarningText))
                    throw new ArgumentException("Supply warning box text when IncludeWarningBox is enabled.");

                if (hasUpstream) RequireList(c.UpstreamPins, count, "UpstreamPins");
                if (hasCable) RequireList(c.CableCores, count, "CableCores");
                CheckTerminalNumbers(c.Terminals, count);
                RequireList(c.OutgoingNets, count, "OutgoingNets");
                CheckBreakerPins(c.BreakerPins, poles);

                if (c.WireColors != null)
                    RequireList(c.WireColors, count, "WireColors", distinct: false);

                // Validate PE isolation: last index only.
                int peIdx = count - 1;
                if (!IsProtective(c.OutgoingNets[peIdx]))
                    throw new ArgumentException("The final outgoing net of a main AC inlet must be PE.");
                if (IsPhaseOrNeutral(c.Terminals[peIdx]) || (hasCable && IsPhaseOrNeutral(c.CableCores[peIdx])))
                    throw new ArgumentException("Assign a dedicated PE terminal and core to the protective earth conductor.");
                for (int i = 0; i < peIdx; i++)
                {
                    if (IsProtective(c.OutgoingNets[i]) ||
                        (hasUpstream && IsProtective(c.UpstreamPins[i])) ||
                        (hasCable && IsProtective(c.CableCores[i])) ||
                        IsProtective(c.Terminals[i]))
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

                if (hasCable && c.CoreMap == null)
                    throw new ArgumentNullException("config.CoreMap");

                return poles;
            }

            internal static CircuitBlockResult BuildMainAcInlet(Page page, MainAcInletConfig config)
            {
                if (page == null) throw new ArgumentNullException("page");
                int poles = ValidateMainAcInlet(config);
                if (config.LayoutStyle == AcInletLayoutStyle.TopDown)
                    return BuildMainAcInletTopDown(page, config, poles);
                return BuildMainAcInletR05BottomUp(page, config, poles);
            }

            private static CircuitBlockResult BuildMainAcInletR05BottomUp(Page page, MainAcInletConfig config, int poles)
            {
                int count = (int)config.System;
                int peIdx = count - 1;
                int neutralIdx = count == 4 ? -1 : count - 2;
                bool hasUpstream = !String.IsNullOrWhiteSpace(config.UpstreamTag);
                bool hasCable = !String.IsNullOrWhiteSpace(config.CableTag);

                double grid = config.GridMm;
                double left = SnapUp(config.BottomLeft.X, grid);
                double right = SnapDown(config.TopRight.X, grid);
                double bottom = SnapUp(config.BottomLeft.Y, grid);
                double top = SnapDown(config.TopRight.Y, grid);
                double height = top - bottom;
                if (height < 38 * grid || right - left < 44 * grid)
                    throw new ArgumentException("Main AC inlet needs more frame area; enlarge the frame or adjust margins.");

                // Top staggered horizontal busbars with 16 mm (4*grid) separation above PE so star-source PE cross-refs never hit N/L3.
                double busTopY = top - grid;
                var busYs = new double[count];
                if (count == 5)
                {
                    busYs[0] = busTopY;
                    busYs[1] = busTopY - 2 * grid;
                    busYs[2] = busTopY - 4 * grid;
                    busYs[3] = busTopY - 7 * grid;
                    busYs[4] = busTopY - 11 * grid;
                }
                else if (count == 4)
                {
                    busYs[0] = busTopY;
                    busYs[1] = busTopY - 2 * grid;
                    busYs[2] = busTopY - 4 * grid;
                    busYs[3] = busTopY - 8 * grid;
                }
                else
                {
                    busYs[0] = busTopY;
                    busYs[1] = busTopY - 3 * grid;
                    busYs[2] = busTopY - 7 * grid;
                }

                bool compact = height < 46 * grid;
                double breakerY = busYs[peIdx] - (compact ? 4 : 5) * grid;

                double captionY;
                double upstreamBoxBottom = 0;
                double upstreamBoxTop = 0;
                double cableY = 0;
                double terminalY;
                if (hasUpstream || hasCable)
                {
                    captionY = bottom + grid;
                    upstreamBoxBottom = bottom + 3 * grid;
                    upstreamBoxTop = upstreamBoxBottom + (compact ? 4 : 5) * grid;
                    cableY = upstreamBoxTop + (compact ? 3 : 4) * grid;
                    terminalY = cableY + (compact ? 4 : 5) * grid;
                }
                else
                {
                    captionY = bottom + 3 * grid;
                    terminalY = bottom + 9 * grid;
                }

                double mainStartX = SnapNearest(left + (right - left) * (config.Spd != null ? 0.25 : 0.28), grid);
                if (mainStartX < left + 20 * grid) mainStartX = left + 20 * grid;

                var result = new CircuitBlockResult();

                // Upper-mid main breaker (FA3 / FA2 / FA1)
                double brkLeftClear = Math.Max(16.0, mainStartX - left - 12.0);
                string brkDesc = EstimateTextWidthMm(config.BreakerDescription, 1.8) > brkLeftClear
                    ? WrapTextToWidth(config.BreakerDescription, brkLeftClear, 1.8, 2)
                    : config.BreakerDescription;
                var breaker = AddBreaker(page, config.BreakerTag, new PointD(mainStartX, breakerY), poles,
                    config.BreakerPart, brkDesc, config.BreakerPins,
                    pendingArticle: String.IsNullOrWhiteSpace(config.BreakerPart));
                int[] brkUp, brkDown;
                ConfigurePoleDevice(breaker, poles, new PointD(mainStartX, breakerY), config.BreakerPins, out brkUp, out brkDown);
                result.Functions.Add(breaker);

                // Conductor X lanes: phase poles from breaker + separated N / PE bypass lanes to the right.
                var xs = new double[count];
                for (int i = 0; i < poles; i++)
                    xs[i] = PinPoint(breaker, brkUp[i]).X;
                if (count == 5)
                {
                    double gapN = config.Spd != null ? 4 * grid : 5 * grid;
                    xs[3] = SnapUp(xs[2] + gapN, grid);
                    xs[4] = xs[3] + 2 * grid;
                }
                else if (count == 4)
                {
                    double gapPe = config.Spd != null ? 4 * grid : 5 * grid;
                    xs[3] = SnapUp(xs[2] + gapPe, grid);
                }
                else
                {
                    double gapFirst = poles == 1 ? 5 * grid : 3 * grid;
                    for (int i = poles; i < count; i++)
                        xs[i] = i == poles ? SnapUp(xs[poles - 1] + gapFirst, grid) : xs[i - 1] + 2 * grid;
                }

                double brkDownY = PinPoint(breaker, brkDown[0]).Y;
                if (brkDownY <= terminalY + 4 * grid)
                    throw new ArgumentException("Insufficient vertical clearance between incoming terminals and main breaker.");

                ArrangeLeftLabels(breaker, xs[0] - breaker.Location.X - 10, 4);

                // Optional upstream interface box below terminals (pins face UP toward terminals).
                if (hasUpstream)
                {
                    var upstreamBox = AddDeviceBox(page, config.UpstreamTag,
                        new PointD(xs[0] - 2 * grid, upstreamBoxBottom), new PointD(xs[peIdx] + 2 * grid, upstreamBoxTop),
                        config.UpstreamDescription, config.UpstreamPart);
                    SetShortVisibleNameSafe(upstreamBox, config.UpstreamTag);
                    if (String.IsNullOrWhiteSpace(config.UpstreamPart))
                        MarkPending(upstreamBox, config.UpstreamDescription, new PointD(2, -3));
                    else
                    {
                        upstreamBox.SwitchLocalPropertyPlacements(true);
                        foreach (var old in upstreamBox.PropertyPlacements.ToArray()) old.Remove();
                        double boxRelLeft = xs[0] - 2 * grid - upstreamBox.Location.X;
                        double boxRelBottom = upstreamBoxBottom - upstreamBox.Location.Y;
                        EplanApiToolkit.AppendProperty(upstreamBox, new AnyPropertyId { AsInt = 20010 },
                            new PointD(boxRelLeft + 2.5, boxRelBottom + 5.6), 1.65, G.TextBase.JustificationType.BottomLeft);
                        EplanApiToolkit.AppendProperty(upstreamBox, Properties.Function.FUNC_TEXT,
                            new PointD(boxRelLeft + 2.5, boxRelBottom + 2.0), 1.55, G.TextBase.JustificationType.BottomLeft);
                        AnyPropertyId upPart = Properties.Function.FUNC_ARTICLE_PARTNR;
                        upPart.Index = 1;
                        EplanApiToolkit.AppendProperty(upstreamBox, upPart,
                            new PointD(xs[peIdx] + 2 * grid - upstreamBox.Location.X - 2.5, boxRelBottom + 5.6), 1.45,
                            G.TextBase.JustificationType.BottomRight);
                    }
                    result.Functions.Add(upstreamBox);
                }

                // Bottom incoming terminals, optional upward upstream pins, vertical incoming wire numbers, and top corners.
                double wireInY = SnapNearest((terminalY + brkDownY) / 2.0, grid);
                for (int i = 0; i < count; i++)
                {
                    if (hasUpstream)
                    {
                        PlaceBoxPin(page, result, config.UpstreamTag, config.UpstreamPins[i],
                            new PointD(xs[i], upstreamBoxTop), true, "upstream:" + config.UpstreamPins[i]);
                    }

                    TerminalKind kind = i == peIdx ? TerminalKind.ProtectiveEarth
                        : (i == neutralIdx ? TerminalKind.Neutral : TerminalKind.FeedThrough);
                    string tPart = i == peIdx ? config.EarthTerminalPart
                        : (i == neutralIdx ? config.NeutralTerminalPart : config.FeedTerminalPart);
                    FunctionDefinition tDef = i == peIdx ? config.EarthFunctionDefinition
                        : (i == neutralIdx ? config.NeutralFunctionDefinition : null);
                    var term = PlaceAlignedTerminal(page, result, config.StripTag, config.Terminals[i],
                        new PointD(xs[i], terminalY), kind, null, tDef, tPart, true);
                    result.Ports["terminal:" + config.Terminals[i]] = PinPoint(term, 0);

                    if (i < poles)
                    {
                        string inWire = count >= 4
                            ? ("L" + (i + 1).ToString(CultureInfo.InvariantCulture))
                            : (i == 0 ? "L" : "N");
                        string inColor = (count == 3 && i == 1) ? "LBU" : "BK";
                        AddWireNumber(page, inWire, new PointD(xs[i], wireInY), inColor);
                    }

                    // Bottom-to-top riser turns right onto staggered top horizontal busbar (CO variant 0 ┌).
                    AddCorner(page, new PointD(xs[i], busYs[i]), true, false);
                }

                TerminalStrip earlyStrip = null;
                bool stripHandled = false;
                DriveFinalizeTerminalStripHook(page, config.StripTag, result.Terminals,
                    config.FeedTerminalPart, config.NeutralTerminalPart, config.EarthTerminalPart,
                    config.StripDescription, ref earlyStrip, ref stripHandled);
                if (!stripHandled)
                    earlyStrip = AddTerminalStrip(page, config.StripTag, new PointD(xs[0] - 4 * grid, terminalY), config.StripDescription);
                if (earlyStrip != null) result.Functions.Add(earlyStrip);

                // Optional incoming main cable between upstream box and incoming terminals.
                if (hasCable)
                {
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
                }

                double exitX = SnapDown(config.TopRight.X - 18.0, grid);
                if (exitX <= xs[peIdx] + 12 * grid)
                    exitX = right - 4 * grid;
                double wireX = SnapNearest((xs[peIdx] + exitX) / 2.0, grid);

                // Optional Surge Protection Device (SPD) tapping DOWN from top horizontal busbars.
                if (config.Spd != null)
                {
                    var spd = config.Spd;
                    int spdInputs = spd.InputPins.Length;
                    double spdStartX = SnapUp(xs[peIdx] + 8 * grid, grid);
                    var spdXs = new double[spdInputs + 1];
                    double spdBoxTop;

                    if (!String.IsNullOrWhiteSpace(spd.BackupBreakerTag))
                    {
                        int backupPoles = spd.BackupBreakerPoles == 0
                            ? Math.Min(3, spdInputs) : spd.BackupBreakerPoles;
                        double backupY = breakerY;
                        var spdBrk = AddBreaker(page, spd.BackupBreakerTag, new PointD(spdStartX, backupY),
                            backupPoles, spd.BackupBreakerPart, spd.BackupBreakerDescription, spd.BackupBreakerPins,
                            pendingArticle: String.IsNullOrWhiteSpace(spd.BackupBreakerPart));
                        int[] bUp, bDown;
                        ConfigurePoleDevice(spdBrk, backupPoles, new PointD(spdStartX, backupY),
                            spd.BackupBreakerPins, out bUp, out bDown);
                        result.Functions.Add(spdBrk);
                        if (PinPoint(spdBrk, bUp[0]).Y >= busYs[peIdx] - Tolerance)
                            throw new ArgumentException("Insufficient vertical clearance between SPD backup breaker and top bus lanes.");
                        for (int k = 0; k < backupPoles; k++)
                            spdXs[k] = PinPoint(spdBrk, bUp[k]).X;
                        double step = backupPoles > 1
                            ? Math.Max(2 * grid, SnapUp(spdXs[backupPoles - 1] - spdXs[backupPoles - 2], grid))
                            : 2 * grid;
                        for (int k = backupPoles; k < spdInputs + 1; k++)
                            spdXs[k] = spdXs[backupPoles - 1] + (k - backupPoles + 1) * step;
                        ArrangeLeftLabels(spdBrk, spdXs[0] - spdBrk.Location.X - 5, 4);
                        spdBoxTop = PinPoint(spdBrk, bDown[0]).Y - 4 * grid;
                    }
                    else
                    {
                        for (int k = 0; k < spdInputs + 1; k++)
                            spdXs[k] = spdStartX + k * 2 * grid;
                        spdBoxTop = busYs[peIdx] - 5 * grid;
                    }

                    double spdBoxRight = spdXs[spdInputs] + 2 * grid;
                    double spdBoxBottom = spdBoxTop - 5 * grid;
                    if (spdBoxRight >= exitX - 8 * grid || spdBoxBottom <= bottom + 2 * grid)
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
                            new PointD(spdXs[k], spdBoxTop), true, "spd:" + spd.InputPins[k]);
                        AddTee(page, new PointD(spdXs[k], busYs[k]), TeeStem.Down);
                    }
                    PlaceBoxPin(page, result, spd.Tag, spd.EarthPin,
                        new PointD(spdXs[spdInputs], spdBoxTop), true, "spd:" + spd.EarthPin);
                    AddTee(page, new PointD(spdXs[spdInputs], busYs[peIdx]), TeeStem.Down);

                    wireX = SnapNearest((spdBoxRight + exitX) / 2.0, grid);
                }

                // Horizontal wire numbers + right-facing outgoing interruption points on top busbars.
                for (int i = 0; i < count; i++)
                {
                    string net = config.OutgoingNets[i];
                    string color = config.WireColors != null ? config.WireColors[i] : StandardWireColor(net);
                    bool isStar = config.StarSourceNets != null &&
                        config.StarSourceNets.Contains(net, StringComparer.OrdinalIgnoreCase);
                    PlaceHorizontalWireLabel(page, net, new PointD(wireX, busYs[i]), color);
                    var exitIp = PlaceReference(page, result, "out:" + net, net, new PointD(exitX, busYs[i]),
                        PinBase.Directions.Right, isStar);
                    if (i == peIdx && isStar)
                    {
                        // Keep multi-target PE star-source cross-reference growing strictly below the PE line away from N.
                        exitIp.SwitchLocalPropertyPlacements(true);
                        foreach (var prop in exitIp.PropertyPlacements)
                        {
                            if (prop.DisplayedProperty.AsInt == 24301)
                            {
                                prop.IsDocked = false;
                                prop.Location = new PointD(Math.Max(2.0, prop.Location.X), -1.5);
                                prop.Justification = G.TextBase.JustificationType.TopLeft;
                            }
                        }
                    }
                }

                // Bottom supply caption (auto-defaulted to standard TN-S / 3PE caption when omitted).
                string supplyCaption = !String.IsNullOrWhiteSpace(config.SupplyCaption)
                    ? config.SupplyCaption.Trim()
                    : (count == 5 ? "3/N/PE AC380V 50Hz  TN-S" : (count == 4 ? "3/PE AC380V 50Hz" : "1/N/PE AC220V 50Hz  TN-S"));
                double capH = FitTextHeightMm(supplyCaption, Math.Max(24.0, right - (xs[0] - grid) - 2.0), 2.2, 1.3);
                var capLbl = AddZoneLabel(page, supplyCaption, new PointD(xs[0] - grid, captionY), capH);
                capLbl.Justification = G.TextBase.JustificationType.BottomLeft;

                // Left high-voltage R05 warning box (clean border, bold "小心!", 3-segment lightning bolt, warning text).
                if (config.IncludeWarningBox)
                {
                    double warnLeft = left + grid;
                    double warnRight = Math.Min(xs[0] - 8 * grid, warnLeft + 17 * grid);
                    double warnTop = Math.Min(breakerY - 5 * grid, bottom + height * 0.62);
                    double warnBottom = Math.Max(bottom + 14 * grid, warnTop - 16 * grid);
                    if (warnTop - warnBottom < 12 * grid)
                        warnBottom = Math.Max(bottom + 6 * grid, warnTop - 12 * grid);
                    if (warnRight > warnLeft + 8 * grid && warnTop > warnBottom + 8 * grid)
                        DrawR05WarningBox(page, new PointD(warnLeft, warnBottom), new PointD(warnRight, warnTop),
                            config.WarningText);
                }

                return result;
            }

            private static CircuitBlockResult BuildMainAcInletTopDown(Page page, MainAcInletConfig config, int poles)
            {
                int count = (int)config.System;
                int peIdx = count - 1;
                int neutralIdx = count == 4 ? -1 : count - 2;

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
                double tdBrkLeftClear = Math.Max(16.0, mainStartX - left - 12.0);
                string tdBrkDesc = EstimateTextWidthMm(config.BreakerDescription, 1.8) > tdBrkLeftClear
                    ? WrapTextToWidth(config.BreakerDescription, tdBrkLeftClear, 1.8, 2)
                    : config.BreakerDescription;
                var breaker = AddBreaker(page, config.BreakerTag, new PointD(mainStartX, breakerY), poles,
                    config.BreakerPart, tdBrkDesc, config.BreakerPins,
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

                if (!String.IsNullOrWhiteSpace(config.SupplyCaption))
                {
                    string cap = config.SupplyCaption.Trim();
                    double capH = FitTextHeightMm(cap, Math.Max(24.0, right - (xs[0] - grid) - 2.0), 2.0, 1.25);
                    var capLbl = AddZoneLabel(page, cap, new PointD(xs[0] - grid, bottom), capH);
                    capLbl.Justification = G.TextBase.JustificationType.BottomLeft;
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

            private static PlannedAcFeederPage[] PlanAcFeederPagesWithRightMargin(AcFeederCombConfig config, double rightMarginMm)
            {
                double grid = config.GridMm;
                double left = SnapUp(config.BottomLeft.X, grid);
                double right = SnapDown(config.TopRight.X, grid);
                double busAreaLeft = left + 8 * grid;
                double busAreaRight = right - rightMarginMm;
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

            internal static PlannedAcFeederPage[] PlanAcFeederPages(AcFeederCombConfig config)
            {
                ValidateAcFeederComb(config);
                double grid = config.GridMm;
                if (config.ContinueBusRight)
                    return PlanAcFeederPagesWithRightMargin(config, 8 * grid);
                var initial = PlanAcFeederPagesWithRightMargin(config, 6 * grid);
                if (initial.Length <= 1)
                    return initial;
                // Multi-page feeder pages continue the horizontal busbar right, requiring an 8*grid right margin.
                return PlanAcFeederPagesWithRightMargin(config, 8 * grid);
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
                double colPitch = columns.Length > 1 ? columns[1] - columns[0] : (busAreaRight - busAreaLeft);
                for (int b = 0; b < config.Branches.Length; b++)
                {
                    var branch = config.Branches[b];
                    string rawDesc = branch.Spare ? "备用" : branch.Description;
                    double brkLeftClear = b == 0
                        ? Math.Max(14.0, columns[0] - left - 7.0)
                        : Math.Max(14.0, colPitch - 14.0);
                    string desc = !String.IsNullOrWhiteSpace(rawDesc) && EstimateTextWidthMm(rawDesc, 1.7) > brkLeftClear
                        ? WrapTextToWidth(rawDesc, brkLeftClear, 1.7, 2)
                        : rawDesc;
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
                        double maxCapW = Math.Max(10.0, colPitch - 4.0);
                        bool rotate90 = ShouldRotateLabel90(colPitch, caption.Length).Rotate90 ||
                            EstimateTextWidthMm(caption, 1.9) > maxCapW;
                        if (rotate90)
                        {
                            double maxRotLen = Math.Max(12.0, exitBaseY - (branch.Poles + 1) * grid - (bottom + grid));
                            double rotH = FitTextHeightMm(caption, maxRotLen, 1.9, 1.2);
                            var text = AddZoneLabel(page, caption, new PointD(poleXs[0] + 1.5, bottom + grid), rotH);
                            text.Rotation = Math.PI / 2.0;
                        }
                        else
                        {
                            double capH = FitTextHeightMm(caption, maxCapW, 2.0, 1.25);
                            AddZoneLabel(page, caption, new PointD(poleXs[0] + 1.5, bottom + grid), capH);
                        }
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

                int powerCount = PowerSupplyPoleCount(c.PowerSupply);
                bool hasBreaker = c.PowerSupply != DrivePowerSupplyKind.DcBus || !String.IsNullOrWhiteSpace(c.BreakerTag);
                var deviceTags = new List<string> { c.DriveTag, c.CableTag, c.MotorTag };
                if (hasBreaker) deviceTags.Add(c.BreakerTag);
                if (!String.IsNullOrWhiteSpace(c.ContactorTag)) deviceTags.Add(c.ContactorTag);
                if (!String.IsNullOrWhiteSpace(c.StripTag)) deviceTags.Add(c.StripTag);
                if (c.BrakeResistor != null) deviceTags.Add(c.BrakeResistor.Tag);
                RequireDistinct(deviceTags.ToArray());

                RequireNames(c.DriveDescription, c.CableType, c.MotorDescription,
                    c.EarthIncomingNet, c.InputEarthPin);
                if (hasBreaker) RequireNames(c.BreakerDescription);
                if (!IsProtective(c.EarthIncomingNet))
                    throw new ArgumentException("EarthIncomingNet must carry a protective earth designation.");

                RequireList(c.PowerIncomingNets, powerCount, "PowerIncomingNets");
                RequireList(c.PowerInputPins, powerCount, "PowerInputPins");
                if (c.PowerIncomingNets.Any(IsProtective) || c.PowerInputPins.Any(IsProtective))
                    throw new ArgumentException("PowerIncomingNets and PowerInputPins must not carry PE; use EarthIncomingNet / InputEarthPin.");
                if (hasBreaker) CheckBreakerPins(c.BreakerPins, powerCount);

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

                int powerCount = PowerSupplyPoleCount(config.PowerSupply);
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

            private static PointD RouteMacroPowerLeadToVertical(Page page, PointD pinPt, PinBase.Directions dir,
                bool goUp, int laneIndex, int totalLanes, double grid)
            {
                if (dir == PinBase.Directions.Left)
                {
                    double offset = (totalLanes - laneIndex) * 2 * grid;
                    var corner = new PointD(pinPt.X - offset, pinPt.Y);
                    AddCorner(page, corner, true, goUp);
                    return corner;
                }
                if (dir == PinBase.Directions.Right)
                {
                    double offset = (laneIndex + 1) * 2 * grid;
                    var corner = new PointD(pinPt.X + offset, pinPt.Y);
                    AddCorner(page, corner, false, goUp);
                    return corner;
                }
                return pinPt;
            }

            internal static CircuitBlockResult BuildVfdDrive(Page page, VfdDriveConfig config)
            {
                if (page == null) throw new ArgumentNullException("page");
                var geo = PlanVfdBoxGeometry(config);
                double grid = config.GridMm;
                int powerCount = PowerSupplyPoleCount(config.PowerSupply);
                bool hasBreaker = config.PowerSupply != DrivePowerSupplyKind.DcBus || !String.IsNullOrWhiteSpace(config.BreakerTag);
                bool hasContactor = !String.IsNullOrWhiteSpace(config.ContactorTag);
                var result = new CircuitBlockResult();

                var controls = config.ControlPins ?? new VfdControlPin[0];
                var topCtrls = controls.Where(p => p.Side == PinEdgeSide.Top).ToArray();
                var botCtrls = controls.Where(p => p.Side == PinEdgeSide.Bottom).ToArray();
                var networks = config.NetworkPorts ?? new DriveNetworkPort[0];
                var topNets = networks.Where(n => n.Side == PinEdgeSide.Top).ToArray();
                var botNets = networks.Where(n => n.Side == PinEdgeSide.Bottom).ToArray();

                // Prioritize real vendor RT=1 schematic macro when bound on article or supplied via config.
                var pinReqs = new List<DrivePinRequest>();
                for (int i = 0; i < powerCount; i++)
                    pinReqs.Add(new DrivePinRequest { Key = "top.in:" + i, RequestedName = config.PowerInputPins[i], IsTop = true, Section = DrivePinSection.TopPower });
                pinReqs.Add(new DrivePinRequest { Key = "top.pe", RequestedName = config.InputEarthPin, IsTop = true, Section = DrivePinSection.TopPower, IsEarth = true });
                if (config.BrakeResistor != null)
                {
                    for (int k = 0; k < config.BrakeResistor.DrivePins.Length; k++)
                        pinReqs.Add(new DrivePinRequest { Key = "top.brk:" + k, RequestedName = config.BrakeResistor.DrivePins[k], IsTop = true, Section = DrivePinSection.TopBrake });
                }
                for (int i = 0; i < topCtrls.Length; i++)
                    pinReqs.Add(new DrivePinRequest { Key = "top.ctrl:" + i, RequestedName = topCtrls[i].Pin, IsTop = true, Section = DrivePinSection.TopControl });
                for (int i = 0; i < topNets.Length; i++)
                    pinReqs.Add(new DrivePinRequest { Key = "top.net:" + i, RequestedName = topNets[i].PortPin, IsTop = true, Section = DrivePinSection.TopNetwork });
                for (int i = 0; i < 4; i++)
                    pinReqs.Add(new DrivePinRequest { Key = "bot.out:" + i, RequestedName = config.PowerOutputPins[i], IsTop = false, Section = DrivePinSection.BottomPower, IsEarth = i == 3 });
                for (int i = 0; i < botCtrls.Length; i++)
                    pinReqs.Add(new DrivePinRequest { Key = "bot.ctrl:" + i, RequestedName = botCtrls[i].Pin, IsTop = false, Section = DrivePinSection.BottomControl });
                for (int i = 0; i < botNets.Length; i++)
                    pinReqs.Add(new DrivePinRequest { Key = "bot.net:" + i, RequestedName = botNets[i].PortPin, IsTop = false, Section = DrivePinSection.BottomNetwork });

                var placedMacro = TryPlaceDriveVendorMacro(page, result,
                    config.DriveMacroPath, config.DriveMacroVariant,
                    config.DriveTag, config.DrivePart, config.DriveDescription,
                    pinReqs.ToArray(),
                    (geo.BoxLeft + geo.BoxRight) / 2.0, (geo.BoxBottom + geo.BoxTop) / 2.0,
                    config.BottomLeft.X + 4 * grid,
                    config.TopRight.X - (hasContactor ? 10 : 3) * grid,
                    config.BottomLeft.Y + 18 * grid,
                    config.TopRight.Y - (hasContactor ? 18 : 13) * grid,
                    grid);

                double boxLeft = placedMacro != null ? placedMacro.BoxLeft : geo.BoxLeft;
                double boxRight = placedMacro != null ? placedMacro.BoxRight : geo.BoxRight;
                double boxBottom = placedMacro != null ? placedMacro.PinMinY : geo.BoxBottom;
                double boxTop = placedMacro != null ? placedMacro.PinMaxY : geo.BoxTop;

                var vfdTopInPts = new PointD[powerCount];
                double peInX;
                PointD peInPt;
                PinBase.Directions peInDir = PinBase.Directions.Up;
                var botPowerXs = new double[4];

                if (placedMacro == null)
                {
                    // Main VFD BoxedDevice with dynamic elastic width
                    double vfdLeftClear = Math.Max(14.0, boxLeft - config.BottomLeft.X - 7.0);
                    string vfdDesc = EstimateTextWidthMm(config.DriveDescription, 1.8) > vfdLeftClear
                        ? WrapTextToWidth(config.DriveDescription, vfdLeftClear, 1.8, 2)
                        : config.DriveDescription;
                    var vfdBox = AddDeviceBox(page, config.DriveTag,
                        new PointD(boxLeft, boxBottom), new PointD(boxRight, boxTop),
                        vfdDesc, config.DrivePart);
                    if (String.IsNullOrWhiteSpace(config.DrivePart))
                        MarkPending(vfdBox, config.DriveDescription, new PointD(2, -3));
                    ArrangeLeftLabels(vfdBox, boxLeft - vfdBox.Location.X - 5,
                        (boxTop + boxBottom) / 2.0 - vfdBox.Location.Y + 3);
                    result.Functions.Add(vfdBox);

                    // Top power input pins on VFD box
                    for (int i = 0; i < powerCount; i++)
                    {
                        var p = PlaceBoxPin(page, result, config.DriveTag, config.PowerInputPins[i],
                            new PointD(geo.TopPowerPinXs[i], boxTop), true, "vfd.in:" + config.PowerInputPins[i]);
                        vfdTopInPts[i] = PinPoint(p, 0);
                    }
                    peInX = geo.TopPowerPinXs[powerCount];
                    peInPt = new PointD(peInX, boxTop);
                    PlaceBoxPin(page, result, config.DriveTag, config.InputEarthPin,
                        peInPt, true, "vfd.in:" + config.InputEarthPin);
                }
                else
                {
                    for (int i = 0; i < powerCount; i++)
                    {
                        var pt = placedMacro.Resolved["top.in:" + i];
                        var dir = GetMacroPinDirection(placedMacro, "top.in:" + i, PinBase.Directions.Up);
                        result.Ports["vfd.in:" + config.PowerInputPins[i]] = pt;
                        vfdTopInPts[i] = RouteMacroPowerLeadToVertical(page, pt, dir, true, i, powerCount, grid);
                    }
                    peInPt = placedMacro.Resolved["top.pe"];
                    peInDir = GetMacroPinDirection(placedMacro, "top.pe", PinBase.Directions.Up);
                    result.Ports["vfd.in:" + config.InputEarthPin] = peInPt;
                    if (peInDir == PinBase.Directions.Left || peInDir == PinBase.Directions.Right)
                        peInPt = RouteMacroPowerLeadToVertical(page, peInPt, peInDir, true, powerCount, powerCount + 1, grid);
                    peInX = peInPt.X;
                }

                result.Ports["drive.box.left"] = new PointD(boxLeft, boxBottom);
                result.Ports["drive.box.right"] = new PointD(boxRight, boxTop);

                // Upstream breaker (+ optional contactor), or direct DC-bus feed when PowerSupply == DcBus without breaker
                double breakerY = boxTop + (hasContactor ? 11 : 6) * grid;
                double refTopY = breakerY + 6 * grid;
                if (hasBreaker)
                {
                    double brkLeftClear = Math.Max(14.0, boxLeft - config.BottomLeft.X - 7.0);
                    string brkDesc = EstimateTextWidthMm(config.BreakerDescription, 1.8) > brkLeftClear
                        ? WrapTextToWidth(config.BreakerDescription, brkLeftClear, 1.8, 2)
                        : config.BreakerDescription;
                    var breaker = AddBreaker(page, config.BreakerTag, new PointD(vfdTopInPts[0].X, breakerY),
                        powerCount, config.BreakerPart, brkDesc, config.BreakerPins,
                        pendingArticle: String.IsNullOrWhiteSpace(config.BreakerPart));
                    int[] brkUp, brkDown;
                    ConfigurePoleDevice(breaker, powerCount, new PointD(vfdTopInPts[0].X, breakerY),
                        config.BreakerPins, out brkUp, out brkDown);
                    ArrangeLeftLabels(breaker, boxLeft - breaker.Location.X - 5, 4);
                    result.Functions.Add(breaker);

                    // Incoming phase & PE interruption references above breaker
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
                        double kmY = boxTop + 5 * grid;
                        PointD[] kmInPts, kmOutPts;
                        PlacePowerContactor(page, result, config.ContactorTag, config.ContactorMainPins, powerCount,
                            new PointD(vfdTopInPts[0].X, kmY), boxLeft - 5, out kmInPts, out kmOutPts);
                        FanLanes(page, brkOutPts, kmInPts);
                        FanLanes(page, kmOutPts, vfdTopInPts);

                        // Contactor coil to the right of VFD box
                        double coilX = boxRight + 6 * grid;
                        double coilY = boxTop + 6 * grid;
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
                }
                else
                {
                    if (hasContactor)
                    {
                        double kmY = boxTop + 5 * grid;
                        PointD[] kmInPts, kmOutPts;
                        PlacePowerContactor(page, result, config.ContactorTag, config.ContactorMainPins, powerCount,
                            new PointD(vfdTopInPts[0].X, kmY), boxLeft - 5, out kmInPts, out kmOutPts);
                        FanLanes(page, kmOutPts, vfdTopInPts);
                        for (int i = 0; i < powerCount; i++)
                        {
                            double ry = kmInPts[i].Y + (6 - i * 2) * grid;
                            if (ry <= kmInPts[i].Y + grid) ry = kmInPts[i].Y + 2 * grid;
                            PlaceReference(page, result, "in.phase." + (i + 1), config.PowerIncomingNets[i],
                                new PointD(kmInPts[i].X, ry), PinBase.Directions.Up);
                            AddWireNumber(page, config.PowerIncomingNets[i], new PointD(kmInPts[i].X, (kmInPts[i].Y + ry) / 2.0));
                        }
                        double coilX = boxRight + 6 * grid;
                        double coilY = boxTop + 6 * grid;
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
                        for (int i = 0; i < powerCount; i++)
                        {
                            double ry = boxTop + (8 - i * 2) * grid;
                            if (ry <= vfdTopInPts[i].Y + 2 * grid) ry = vfdTopInPts[i].Y + 4 * grid;
                            PlaceReference(page, result, "in.phase." + (i + 1), config.PowerIncomingNets[i],
                                new PointD(vfdTopInPts[i].X, ry), PinBase.Directions.Up);
                            AddWireNumber(page, config.PowerIncomingNets[i], new PointD(vfdTopInPts[i].X, (vfdTopInPts[i].Y + ry) / 2.0));
                        }
                    }
                    double peRefY = boxTop + 8 * grid;
                    PlaceReference(page, result, "in.PE", config.EarthIncomingNet,
                        new PointD(peInX, peRefY), PinBase.Directions.Up);
                    AddWireNumber(page, config.EarthIncomingNet, new PointD(peInX, (peInPt.Y + peRefY) / 2.0), "GNYE");
                }

                // Optional braking resistor
                if (config.BrakeResistor != null)
                {
                    var br = config.BrakeResistor;
                    int bCount = br.DrivePins.Length;
                    var brakePinXs = placedMacro != null
                        ? Enumerable.Range(0, bCount).Select(k => placedMacro.Resolved["top.brk:" + k].X).ToArray()
                        : geo.TopBrakePinXs;
                    double resBottom = boxTop + 6 * grid;
                    double resTop = resBottom + 5 * grid;
                    var resBox = AddDeviceBox(page, br.Tag,
                        new PointD(brakePinXs.Min() - grid, resBottom),
                        new PointD(brakePinXs.Max() + grid, resTop),
                        br.Description, br.PartNumber);
                    if (String.IsNullOrWhiteSpace(br.PartNumber))
                        MarkPending(resBox, br.Description, new PointD(2, -3));
                    result.Functions.Add(resBox);
                    for (int k = 0; k < bCount; k++)
                    {
                        string resPin = br.ResistorPins != null ? br.ResistorPins[k]
                            : (k + 1).ToString(CultureInfo.InvariantCulture);
                        if (placedMacro == null)
                        {
                            PlaceBoxPin(page, result, config.DriveTag, br.DrivePins[k],
                                new PointD(brakePinXs[k], boxTop), true, "vfd.brake:" + br.DrivePins[k]);
                        }
                        else
                        {
                            result.Ports["vfd.brake:" + br.DrivePins[k]] = placedMacro.Resolved["top.brk:" + k];
                        }
                        PlaceBoxPin(page, result, br.Tag, resPin,
                            new PointD(brakePinXs[k], resBottom), false, "brake.res:" + resPin);
                    }
                }

                // Elastic control terminals (Top & Bottom)
                if (placedMacro == null)
                {
                    PlaceControlPinGroup(page, result, config.DriveTag, topCtrls,
                        geo.TopControlPinXs, boxTop, true, 6 * grid, config.ControlPinPitchMm);
                    PlaceControlPinGroup(page, result, config.DriveTag, botCtrls,
                        geo.BottomControlPinXs, boxBottom, false, 6 * grid, config.ControlPinPitchMm);
                }
                else
                {
                    for (int i = 0; i < topCtrls.Length; i++)
                        WireControlPinFromPoint(page, result, topCtrls[i], placedMacro.Resolved["top.ctrl:" + i], true, 6 * grid, config.ControlPinPitchMm,
                            GetMacroPinDirection(placedMacro, "top.ctrl:" + i, PinBase.Directions.Up));
                    for (int i = 0; i < botCtrls.Length; i++)
                        WireControlPinFromPoint(page, result, botCtrls[i], placedMacro.Resolved["bot.ctrl:" + i], false, 6 * grid, config.ControlPinPitchMm,
                            GetMacroPinDirection(placedMacro, "bot.ctrl:" + i, PinBase.Directions.Down));
                }

                // Optional bus network ports (Top & Bottom)
                for (int i = 0; i < topNets.Length; i++)
                {
                    if (placedMacro == null)
                        PlaceNetworkPortPin(page, result, config.DriveTag, topNets[i],
                            new PointD(geo.TopNetworkPinXs[i], boxTop), 6 * grid, "vfd.net.top:" + topNets[i].PortPin);
                    else
                        WireNetworkPortFromPoint(page, result, topNets[i], placedMacro.Resolved["top.net:" + i],
                            6 * grid, "vfd.net.top:" + topNets[i].PortPin,
                            GetMacroPinDirection(placedMacro, "top.net:" + i, PinBase.Directions.Up));
                }
                for (int i = 0; i < botNets.Length; i++)
                {
                    if (placedMacro == null)
                        PlaceNetworkPortPin(page, result, config.DriveTag, botNets[i],
                            new PointD(geo.BottomNetworkPinXs[i], boxBottom), 6 * grid, "vfd.net.bot:" + botNets[i].PortPin);
                    else
                        WireNetworkPortFromPoint(page, result, botNets[i], placedMacro.Resolved["bot.net:" + i],
                            6 * grid, "vfd.net.bot:" + botNets[i].PortPin,
                            GetMacroPinDirection(placedMacro, "bot.net:" + i, PinBase.Directions.Down));
                }

                // Bottom motor power output pins (U, V, W, PE)
                for (int i = 0; i < 4; i++)
                {
                    if (placedMacro == null)
                    {
                        PlaceBoxPin(page, result, config.DriveTag, config.PowerOutputPins[i],
                            new PointD(geo.BottomPowerPinXs[i], boxBottom), false, "vfd.out:" + config.PowerOutputPins[i]);
                        botPowerXs[i] = geo.BottomPowerPinXs[i];
                    }
                    else
                    {
                        var pt = placedMacro.Resolved["bot.out:" + i];
                        var dir = GetMacroPinDirection(placedMacro, "bot.out:" + i, PinBase.Directions.Down);
                        result.Ports["vfd.out:" + config.PowerOutputPins[i]] = pt;
                        var routed = RouteMacroPowerLeadToVertical(page, pt, dir, false, i, 4, grid);
                        botPowerXs[i] = routed.X;
                    }
                }

                bool hasStrip = !String.IsNullOrWhiteSpace(config.StripTag);
                if (hasStrip)
                {
                    double termY = boxBottom - 5 * grid;
                    var stripTerms = new List<Terminal>();
                    for (int i = 0; i < 4; i++)
                    {
                        var term = PlaceAlignedTerminal(page, result, config.StripTag, config.Terminals[i],
                            new PointD(botPowerXs[i], termY),
                            i == 3 ? TerminalKind.ProtectiveEarth : TerminalKind.FeedThrough,
                            null, null, i == 3 ? config.EarthTerminalPart : config.FeedTerminalPart, false);
                        stripTerms.Add(term);
                        result.Ports["terminal:" + config.Terminals[i]] = PinPoint(term, 0);
                    }
                    AddWireNumber(page, "PE", new PointD(botPowerXs[3], (boxBottom + termY) / 2.0), "GNYE");
                    TerminalStrip vfdStrip = null;
                    bool vfdStripHandled = false;
                    DriveFinalizeTerminalStripHook(page, config.StripTag, stripTerms,
                        config.FeedTerminalPart, null, config.EarthTerminalPart, "变频器出线端子排",
                        ref vfdStrip, ref vfdStripHandled);
                    if (!vfdStripHandled)
                        vfdStrip = AddTerminalStrip(page, config.StripTag,
                            new PointD(botPowerXs[0] - 2 * grid, termY), "变频器出线端子排");
                    if (vfdStrip != null) result.Functions.Add(vfdStrip);
                }

                // 4-core shielded motor power cable + 3-phase motor M3_1
                double strandTop = hasStrip ? boxBottom - 9 * grid : boxBottom - 5 * grid;
                double strandBottom = strandTop - 4 * grid;
                double motorY = strandBottom - 5 * grid;
                var strands = Enumerable.Range(0, 4).Select(i => new EplanApiToolkit.Strand(
                    botPowerXs[i],
                    config.PowerOutputPins[i] + ":" + config.MotorPins[i],
                    config.CableCores[i])).ToArray();
                string cableDesc = config.ShieldedMotorCable
                    ? (config.MotorDescription + " (屏蔽动力缆)") : config.MotorDescription;
                PlaceTrackedStrandCable(page, result, config.CableTag, strandTop, strandBottom, strands,
                    config.CableType, 4, config.CoreMap, config.CablePart, config.CableLength, cableDesc,
                    boxLeft - 5, false, null, null, true);

                PlaceMotorWithPe(page, result, config.MotorTag, config.MotorDescription, config.MotorPart,
                    config.MotorPins, new PointD(botPowerXs[0], motorY), botPowerXs,
                    botPowerXs[3], strandBottom, boxLeft - 5);

                // Optional lower-right engineering spec note box when NoteLines is supplied and room exists.
                if (config.NoteLines != null && config.NoteLines.Any(l => !String.IsNullOrWhiteSpace(l)))
                {
                    double maxBotOccupiedX = botPowerXs.Max();
                    if (placedMacro == null)
                    {
                        if (geo.BottomControlPinXs.Length > 0) maxBotOccupiedX = Math.Max(maxBotOccupiedX, geo.BottomControlPinXs.Max());
                        if (geo.BottomNetworkPinXs.Length > 0) maxBotOccupiedX = Math.Max(maxBotOccupiedX, geo.BottomNetworkPinXs.Max());
                    }
                    else
                    {
                        for (int i = 0; i < botCtrls.Length; i++) maxBotOccupiedX = Math.Max(maxBotOccupiedX, placedMacro.Resolved["bot.ctrl:" + i].X);
                        for (int i = 0; i < botNets.Length; i++) maxBotOccupiedX = Math.Max(maxBotOccupiedX, placedMacro.Resolved["bot.net:" + i].X);
                    }
                    double noteLeft = Math.Max(maxBotOccupiedX + 8 * grid, botPowerXs[3] + 10 * grid);
                    double noteRight = config.TopRight.X - 4.0;
                    double noteBottom = Math.Max(config.BottomLeft.Y + 4.0, motorY - 16.0);
                    double noteTop = Math.Min(boxBottom - 8 * grid, noteBottom + 36.0);
                    if (noteRight - noteLeft >= 56.0 && noteTop - noteBottom >= 20.0)
                    {
                        DrawBorderedNoteCard(page, new PointD(noteLeft, noteBottom), new PointD(noteRight, noteTop),
                            "变频器参数与接线说明", config.NoteLines);
                    }
                }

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

            private static void WireControlPinFromPoint(Page page, CircuitBlockResult result,
                VfdControlPin ctrl, PointD pinPos, bool isTop, double leadLength, double pitchMm,
                PinBase.Directions? pinDir = null)
            {
                PinBase.Directions dir = pinDir.HasValue
                    ? pinDir.Value
                    : (isTop ? PinBase.Directions.Up : PinBase.Directions.Down);
                result.Ports["ctrl:" + ctrl.Pin] = pinPos;
                string color = !String.IsNullOrWhiteSpace(ctrl.WireColor)
                    ? ctrl.WireColor : StandardWireColor(ctrl.SignalNet);
                if (dir == PinBase.Directions.Left || dir == PinBase.Directions.Right)
                {
                    double refX = dir == PinBase.Directions.Left ? pinPos.X - leadLength : pinPos.X + leadLength;
                    PlaceHorizontalWireLabel(page, ctrl.SignalNet, new PointD((pinPos.X + refX) / 2.0, pinPos.Y), color);
                    PlaceReference(page, result, "ctrl.ref:" + ctrl.Pin, ctrl.SignalNet, new PointD(refX, pinPos.Y),
                        dir, ctrl.IsStarSource);
                    if (!String.IsNullOrWhiteSpace(ctrl.Description))
                    {
                        double descH = FitTextHeightMm(ctrl.Description, Math.Max(8.0, leadLength - 2.0), 1.6, 1.15);
                        var text = AddZoneLabel(page, ctrl.Description,
                            new PointD(dir == PinBase.Directions.Left ? pinPos.X - 2.0 : pinPos.X + 2.0, pinPos.Y - 1.5), descH);
                        text.Justification = dir == PinBase.Directions.Left
                            ? G.TextBase.JustificationType.TopRight : G.TextBase.JustificationType.TopLeft;
                    }
                    return;
                }
                bool goUp = dir == PinBase.Directions.Up;
                double refY = goUp ? pinPos.Y + leadLength : pinPos.Y - leadLength;
                AddWireNumber(page, ctrl.SignalNet, new PointD(pinPos.X, (pinPos.Y + refY) / 2.0), color);
                PlaceReference(page, result, "ctrl.ref:" + ctrl.Pin, ctrl.SignalNet, new PointD(pinPos.X, refY),
                    dir, ctrl.IsStarSource);
                if (!String.IsNullOrWhiteSpace(ctrl.Description))
                {
                    bool rotate90 = ShouldRotateLabel90(pitchMm, ctrl.Description.Length).Rotate90 ||
                        EstimateTextWidthMm(ctrl.Description, 1.8) > Math.Max(6.0, pitchMm - 2.0);
                    double maxW = rotate90 ? Math.Max(8.0, leadLength - 2.0) : Math.Max(6.0, pitchMm - 2.0);
                    double descH = FitTextHeightMm(ctrl.Description, maxW, 1.8, 1.15);
                    var text = AddZoneLabel(page, ctrl.Description,
                        new PointD(pinPos.X + 1.5, goUp ? pinPos.Y + 2 : pinPos.Y - 2), descH);
                    if (rotate90) text.Rotation = Math.PI / 2.0;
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
                    WireControlPinFromPoint(page, result, ctrl, PinPoint(placed, 0), isTop, leadLength, pitchMm);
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

                int powerCount = PowerSupplyPoleCount(c.PowerSupply);
                bool hasBreaker = c.PowerSupply != DrivePowerSupplyKind.DcBus || !String.IsNullOrWhiteSpace(c.BreakerTag);
                var tags = new List<string> { c.DriveTag, c.PowerCableTag, c.MotorTag };
                if (hasBreaker) tags.Add(c.BreakerTag);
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

                RequireNames(c.DriveDescription, c.PowerCableType, c.MotorDescription,
                    c.EarthIncomingNet, c.InputEarthPin);
                if (hasBreaker) RequireNames(c.BreakerDescription);
                if (!IsProtective(c.EarthIncomingNet))
                    throw new ArgumentException("Servo EarthIncomingNet must carry protective earth.");

                RequireList(c.PowerIncomingNets, powerCount, "PowerIncomingNets");
                RequireList(c.PowerInputPins, powerCount, "PowerInputPins");
                if (c.PowerIncomingNets.Any(IsProtective) || c.PowerInputPins.Any(IsProtective))
                    throw new ArgumentException("Servo power input poles must not carry PE.");
                if (hasBreaker) CheckBreakerPins(c.BreakerPins, powerCount);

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

                // Validate uniqueness per physical connector section (separate bottom plugs such as Encoder vs STO
                // legitimately reuse bare pin numbers like "1" / "2").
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
                }

                var auxPins = c.AuxControlPins ?? new VfdControlPin[0];
                var topAuxNames = new List<string>();
                var botAuxNames = new List<string>();
                foreach (var aux in auxPins)
                {
                    if (aux == null) throw new ArgumentException("AuxControlPins entries must not be null.");
                    if (!Enum.IsDefined(typeof(PinEdgeSide), aux.Side))
                        throw new ArgumentOutOfRangeException("Side");
                    RequireNames(aux.Pin, aux.SignalNet);
                    if (aux.Side == PinEdgeSide.Top) topAuxNames.Add(aux.Pin);
                    else botAuxNames.Add(aux.Pin);
                }
                if (topAuxNames.Count > 0) RequireDistinct(topAuxNames.ToArray());
                if (botAuxNames.Count > 0) RequireDistinct(botAuxNames.ToArray());

                var netPorts = c.NetworkPorts ?? new DriveNetworkPort[0];
                var topNetNames = new List<string>();
                var botNetNames = new List<string>();
                foreach (var net in netPorts)
                {
                    if (net == null) throw new ArgumentException("NetworkPorts entries must not be null.");
                    if (!Enum.IsDefined(typeof(PinEdgeSide), net.Side))
                        throw new ArgumentOutOfRangeException("Side");
                    RequireNames(net.PortPin, net.PeerNet);
                    if (net.Side == PinEdgeSide.Top) topNetNames.Add(net.PortPin);
                    else botNetNames.Add(net.PortPin);
                }
                if (topNetNames.Count > 0) RequireDistinct(topNetNames.ToArray());
                if (botNetNames.Count > 0) RequireDistinct(botNetNames.ToArray());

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
                int powerCount = PowerSupplyPoleCount(config.PowerSupply);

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

            private sealed class ServoPartitionSpec
            {
                public string Title;
                public double MinX;
                public double MaxX;
            }

            private static string DeriveServoNetworkCaption(DriveNetworkPort[] ports)
            {
                if (ports == null || ports.Length == 0) return "Network";
                var parts = new List<string>();
                foreach (var p in ports)
                {
                    if (p == null) continue;
                    if (!String.IsNullOrWhiteSpace(p.Description)) parts.Add(p.Description);
                    if (!String.IsNullOrWhiteSpace(p.PeerNet)) parts.Add(p.PeerNet);
                    if (!String.IsNullOrWhiteSpace(p.CableType)) parts.Add(p.CableType);
                    if (!String.IsNullOrWhiteSpace(p.PortPin)) parts.Add(p.PortPin);
                }
                string combined = String.Join(" ", parts.ToArray()).ToUpperInvariant();
                if (combined.Contains("ETHERCAT") || combined.Contains("ECAT")) return "EtherCAT";
                if (combined.Contains("PROFINET") || Regex.IsMatch(combined, @"(?:^|[^A-Z0-9])PN(?:[^A-Z0-9]|$)", RegexOptions.CultureInvariant))
                    return "Profinet";
                if (combined.Contains("CANOPEN") || Regex.IsMatch(combined, @"(?:^|[^A-Z0-9])CAN(?:[^A-Z0-9]|$)", RegexOptions.CultureInvariant))
                    return "CANopen";
                if (combined.Contains("MODBUS") || combined.Contains("RS485") || combined.Contains("RS-485"))
                    return "Modbus / RS485";
                if (combined.Contains("MECHATROLINK") || combined.Contains("MLINK"))
                    return "MECHATROLINK";
                if (combined.Contains("CCLINK") || combined.Contains("CC-LINK"))
                    return "CC-Link IE";
                if (combined.Contains("EIP") || combined.Contains("ETHERNET") || combined.Contains("ETH"))
                    return "Ethernet";
                return "Network";
            }

            private static void DrawDynamicServoPartitionRow(Page page, double innerLeft, double innerRight,
                double bandBottom, double bandTop, bool isTopBand, List<ServoPartitionSpec> groups, bool stretchFullWidth)
            {
                if (groups == null || groups.Count == 0) return;
                double gapX = 2.5;
                int n = groups.Count;
                var lefts = new double[n];
                var rights = new double[n];

                if (n == 1)
                {
                    lefts[0] = (groups[0].MinX - innerLeft <= 14.0)
                        ? innerLeft : Math.Max(innerLeft, groups[0].MinX - 5.0);
                    double minW = Math.Min(innerRight - lefts[0],
                        Math.Max(20.0, EstimateTextWidthMm(groups[0].Title, 1.45) + 6.0));
                    double natR = Math.Max(groups[0].MaxX + 5.0, lefts[0] + minW);
                    rights[0] = (stretchFullWidth || innerRight - natR <= 12.0)
                        ? innerRight : Math.Min(innerRight, natR);
                }
                else
                {
                    lefts[0] = (groups[0].MinX - innerLeft <= 14.0)
                        ? innerLeft : Math.Max(innerLeft, groups[0].MinX - 5.0);
                    for (int k = 0; k < n - 1; k++)
                    {
                        double mid = (groups[k].MaxX + groups[k + 1].MinX) / 2.0;
                        rights[k] = Math.Max(lefts[k] + 8.0, mid - gapX / 2.0);
                        lefts[k + 1] = Math.Min(innerRight - 8.0, mid + gapX / 2.0);
                    }
                    double minLastW = Math.Max(18.0, EstimateTextWidthMm(groups[n - 1].Title, 1.45) + 5.0);
                    double natLastR = Math.Max(groups[n - 1].MaxX + 5.0, lefts[n - 1] + minLastW);
                    rights[n - 1] = (stretchFullWidth || innerRight - natLastR <= 16.0)
                        ? innerRight : Math.Min(innerRight, natLastR);
                }

                for (int i = 0; i < n; i++)
                {
                    double x0 = Math.Max(innerLeft, lefts[i]);
                    double x1 = Math.Min(innerRight, rights[i]);
                    if (x1 - x0 < 10.0) continue;
                    var sub = new G.Rectangle();
                    sub.Create(page);
                    sub.SetArea(new PointD(x0, bandBottom), new PointD(x1, bandTop));
                    sub.Pen = new G.Pen(0, 0, 1.0, 0.18, sub.Pen.LineEndType);

                    double titleW = Math.Max(6.0, x1 - x0 - 2.5);
                    double titleH = FitTextHeightMm(groups[i].Title, titleW, 1.55, 0.95);
                    double textY = isTopBand ? (bandBottom + 1.3) : (bandTop - 1.3);
                    var lbl = AddZoneLabel(page, groups[i].Title, new PointD((x0 + x1) / 2.0, textY), titleH);
                    lbl.Justification = isTopBand
                        ? G.TextBase.JustificationType.BottomCenter
                        : G.TextBase.JustificationType.TopCenter;
                }
            }

            private static void DrawDynamicServoPartitionFrames(Page page, double boxLeft, double boxBottom,
                double boxRight, double boxTop,
                List<ServoPartitionSpec> topGroups, List<ServoPartitionSpec> botGroups, bool stretchFullWidth)
            {
                double w = boxRight - boxLeft;
                double h = boxTop - boxBottom;
                if (w < 32.0 || h < 28.0) return;

                double padX = 2.0;
                double padY = 1.6;
                double subH = Math.Min(11.0, Math.Max(8.0, h * 0.27));
                double innerLeft = boxLeft + padX;
                double innerRight = boxRight - padX;

                DrawDynamicServoPartitionRow(page, innerLeft, innerRight,
                    boxTop - padY - subH, boxTop - padY, true, topGroups, stretchFullWidth);
                DrawDynamicServoPartitionRow(page, innerLeft, innerRight,
                    boxBottom + padY, boxBottom + padY + subH, false, botGroups, stretchFullWidth);
            }

            private static int CountWrappedLines(string text)
            {
                if (String.IsNullOrEmpty(text)) return 1;
                string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
                int count = 1;
                for (int i = 0; i < normalized.Length; i++)
                    if (normalized[i] == '\n') count++;
                return count;
            }

            private static string ShortVisibleTagOrShort(string fullTag)
            {
                if (String.IsNullOrWhiteSpace(fullTag)) return "";
                string trimmed = fullTag.Trim();
                int plus = trimmed.IndexOf('+');
                if (plus >= 0) return trimmed.Substring(plus);
                return ShortTagOnly(trimmed);
            }

            private static string[] BuildDefaultServoHarnessNotes(ServoDriveConfig config)
            {
                var lines = new List<string>();
                int idx = 1;
                lines.Add(idx.ToString(CultureInfo.InvariantCulture) + ". 主电源与电机动力: " +
                    String.Join("/", config.PowerInputPins) + "/" + config.InputEarthPin +
                    " -> " + String.Join("/", config.MotorOutputPins) + " (" + config.PowerCableType + ")");
                idx++;
                if (config.Encoder != null)
                {
                    lines.Add(idx.ToString(CultureInfo.InvariantCulture) + ". 编码器反馈线束: " +
                        ShortTagOnly(config.Encoder.CableTag) + " " + config.Encoder.CableType +
                        " (" + String.Join("/", config.Encoder.DrivePins) + ")");
                    idx++;
                }
                if (config.Sto != null)
                {
                    lines.Add(idx.ToString(CultureInfo.InvariantCulture) + ". 双通道STO安全关断: " +
                        config.Sto.Channel1Pin + "(" + config.Sto.Channel1Net + ") / " +
                        config.Sto.Channel2Pin + "(" + config.Sto.Channel2Net + ")");
                    idx++;
                }
                if (config.Brake != null)
                {
                    lines.Add(idx.ToString(CultureInfo.InvariantCulture) + ". 24V抱闸控制: " +
                        ShortTagOnly(config.Brake.RelayTag) +
                        " (" + config.Brake.BrakeSupplyNet + "/" + config.Brake.BrakeReturnNet + ")");
                }
                else
                {
                    string shieldScope = config.Encoder != null ? "动力及编码器屏蔽层" : "动力屏蔽层";
                    lines.Add(idx.ToString(CultureInfo.InvariantCulture) + ". 屏蔽与接地: " +
                        shieldScope + "两端360°可靠接地");
                }
                return lines.ToArray();
            }

            internal static CircuitBlockResult BuildServoDrive(Page page, ServoDriveConfig config)
            {
                if (page == null) throw new ArgumentNullException("page");
                var geo = PlanServoBoxGeometry(config);
                double grid = config.GridMm;
                int powerCount = PowerSupplyPoleCount(config.PowerSupply);
                bool hasBreaker = config.PowerSupply != DrivePowerSupplyKind.DcBus || !String.IsNullOrWhiteSpace(config.BreakerTag);
                var result = new CircuitBlockResult();

                var aux = config.AuxControlPins ?? new VfdControlPin[0];
                var topAux = aux.Where(p => p.Side == PinEdgeSide.Top).ToArray();
                var botAux = aux.Where(p => p.Side == PinEdgeSide.Bottom).ToArray();
                var nets = config.NetworkPorts ?? new DriveNetworkPort[0];
                var topNets = nets.Where(p => p.Side == PinEdgeSide.Top).ToArray();
                var botNets = nets.Where(p => p.Side == PinEdgeSide.Bottom).ToArray();

                // Build section-aware required pin list for real vendor RT=1 macro priority check.
                var pinReqs = new List<DrivePinRequest>();
                for (int i = 0; i < powerCount; i++)
                    pinReqs.Add(new DrivePinRequest { Key = "top.in:" + i, RequestedName = config.PowerInputPins[i], IsTop = true, Section = DrivePinSection.TopPower });
                pinReqs.Add(new DrivePinRequest { Key = "top.pe", RequestedName = config.InputEarthPin, IsTop = true, Section = DrivePinSection.TopPower, IsEarth = true });
                if (geo.TopControlPowerPinXs.Length == 2)
                {
                    for (int i = 0; i < 2; i++)
                        pinReqs.Add(new DrivePinRequest { Key = "top.ctrlpow:" + i, RequestedName = config.ControlPowerPins[i], IsTop = true, Section = DrivePinSection.TopControlPower });
                }
                if (config.Sto != null)
                {
                    var sto = config.Sto;
                    bool topSto = sto.Side == PinEdgeSide.Top;
                    var stoPins = new[] { sto.Channel1Pin, sto.Channel2Pin }.Concat(sto.CommonPins ?? new string[0]).ToArray();
                    for (int i = 0; i < stoPins.Length; i++)
                        pinReqs.Add(new DrivePinRequest
                        {
                            Key = (topSto ? "top.sto:" : "bot.sto:") + i,
                            RequestedName = stoPins[i],
                            IsTop = topSto,
                            Section = topSto ? DrivePinSection.TopSto : DrivePinSection.BottomSto
                        });
                }
                for (int i = 0; i < topAux.Length; i++)
                    pinReqs.Add(new DrivePinRequest { Key = "top.ctrl:" + i, RequestedName = topAux[i].Pin, IsTop = true, Section = DrivePinSection.TopControl });
                for (int i = 0; i < topNets.Length; i++)
                    pinReqs.Add(new DrivePinRequest { Key = "top.net:" + i, RequestedName = topNets[i].PortPin, IsTop = true, Section = DrivePinSection.TopNetwork });

                for (int i = 0; i < 4; i++)
                    pinReqs.Add(new DrivePinRequest { Key = "bot.out:" + i, RequestedName = config.MotorOutputPins[i], IsTop = false, Section = DrivePinSection.BottomPower, IsEarth = i == 3 });
                if (geo.BottomBrakeCommandPinXs.Length == 2)
                {
                    for (int i = 0; i < 2; i++)
                        pinReqs.Add(new DrivePinRequest { Key = "bot.brk:" + i, RequestedName = config.Brake.DriveBrakeCommandPins[i], IsTop = false, Section = DrivePinSection.BottomBrakeCmd });
                }
                if (config.Encoder != null)
                {
                    for (int i = 0; i < config.Encoder.DrivePins.Length; i++)
                        pinReqs.Add(new DrivePinRequest { Key = "bot.enc:" + i, RequestedName = config.Encoder.DrivePins[i], IsTop = false, Section = DrivePinSection.BottomEncoder });
                }
                for (int i = 0; i < botAux.Length; i++)
                    pinReqs.Add(new DrivePinRequest { Key = "bot.ctrl:" + i, RequestedName = botAux[i].Pin, IsTop = false, Section = DrivePinSection.BottomControl });
                for (int i = 0; i < botNets.Length; i++)
                    pinReqs.Add(new DrivePinRequest { Key = "bot.net:" + i, RequestedName = botNets[i].PortPin, IsTop = false, Section = DrivePinSection.BottomNetwork });

                double frameW = config.TopRight.X - config.BottomLeft.X;
                double leftMargin = config.Brake != null
                    ? (frameW >= 380.0 ? 10 * grid : 6 * grid)
                    : 6 * grid;
                double usableLeft = SnapUp(config.BottomLeft.X + leftMargin, grid);
                double usableRight = SnapDown(config.TopRight.X - 3 * grid, grid);
                double bottom = SnapUp(config.BottomLeft.Y, grid);
                double top = SnapDown(config.TopRight.Y, grid);

                double macroMaxRight = config.Brake != null && (usableRight - usableLeft >= 280.0)
                    ? SnapDown(config.TopRight.X - 9 * grid, grid) : usableRight;
                double macroMaxTop = top - 13 * grid;
                double macroMinBottom = bottom + 17 * grid;
                double macroTargetCenterX = config.Brake != null
                    ? Math.Min((usableLeft + macroMaxRight) / 2.0, usableLeft + 150.0)
                    : (usableLeft + macroMaxRight) / 2.0;
                double macroTargetCenterY = Math.Max((geo.BoxBottom + geo.BoxTop) / 2.0, macroMaxTop - 28.0);
                var placedMacro = TryPlaceDriveVendorMacro(page, result,
                    config.DriveMacroPath, config.DriveMacroVariant,
                    config.DriveTag, config.DrivePart, config.DriveDescription,
                    pinReqs.ToArray(),
                    macroTargetCenterX, macroTargetCenterY,
                    usableLeft, macroMaxRight,
                    macroMinBottom, macroMaxTop, grid);
                if (placedMacro == null && macroMaxRight < usableRight)
                {
                    placedMacro = TryPlaceDriveVendorMacro(page, result,
                        config.DriveMacroPath, config.DriveMacroVariant,
                        config.DriveTag, config.DrivePart, config.DriveDescription,
                        pinReqs.ToArray(),
                        macroTargetCenterX, macroTargetCenterY,
                        usableLeft, usableRight,
                        macroMinBottom, macroMaxTop, grid);
                }

                int activeTopGroups = 1
                    + (geo.TopControlPowerPinXs.Length > 0 ? 1 : 0)
                    + (geo.TopStoPinXs.Length > 0 ? 1 : 0)
                    + (geo.TopControlPinXs.Length > 0 ? 1 : 0)
                    + (geo.TopNetworkPinXs.Length > 0 ? 1 : 0);
                int activeBotGroups = (geo.BottomBrakeCommandPinXs.Length > 0 ? 1 : 0)
                    + 1
                    + (geo.BottomEncoderPinXs.Length > 0 ? 1 : 0)
                    + (geo.BottomStoPinXs.Length > 0 ? 1 : 0)
                    + (geo.BottomControlPinXs.Length > 0 ? 1 : 0)
                    + (geo.BottomNetworkPinXs.Length > 0 ? 1 : 0);
                bool fullFeaturePartition = activeTopGroups >= 4 && activeBotGroups >= 4;

                string[] resolvedNoteLines = (config.HarnessCheckNotes != null && config.HarnessCheckNotes.Any(l => !String.IsNullOrWhiteSpace(l)))
                    ? config.HarnessCheckNotes
                    : BuildDefaultServoHarnessNotes(config);
                bool isCollapsedMinimal = false;
                double collapsedNoteW = 0.0;

                double drawLeft, drawRight, drawBottom, drawTop;
                double shiftX = 0.0;
                if (placedMacro != null)
                {
                    drawLeft = placedMacro.BoxLeft;
                    drawRight = placedMacro.BoxRight;
                    drawBottom = placedMacro.PinMinY;
                    drawTop = placedMacro.PinMaxY;
                }
                else
                {
                    // Expand rendered parametric servo chassis to R05 full width ONLY when all 4+4 feature groups
                    // are configured; keep minimal/partial drives elastic around their active pins!
                    double paramMaxRight = (config.Brake != null && usableRight - usableLeft >= 240.0)
                        ? Math.Max(geo.BoxRight, SnapDown(config.TopRight.X - 10 * grid, grid))
                        : usableRight;
                    double minRenderedW = fullFeaturePartition ? 232.0 : geo.BoxWidth;
                    double desiredW = Math.Min(paramMaxRight - usableLeft, Math.Max(geo.BoxWidth, minRenderedW));
                    double targetLeft = (paramMaxRight - geo.BoxLeft >= desiredW)
                        ? geo.BoxLeft
                        : Math.Max(usableLeft, SnapDown(paramMaxRight - desiredW, grid));
                    shiftX = targetLeft - geo.BoxLeft;
                    drawLeft = geo.BoxLeft + shiftX;
                    drawRight = Math.Min(paramMaxRight, Math.Max(geo.BoxRight + shiftX, SnapUp(drawLeft + desiredW, grid)));

                    // When optional subsystems (Brake / Encoder / STO) are absent so the parametric servo collapses narrowly,
                    // size the note card cleanly and recenter the combined [leftLabels..noteCardRight] layout near sheet center.
                    if (!fullFeaturePartition && config.Brake == null &&
                        (config.Encoder == null || config.Sto == null) &&
                        (drawRight - drawLeft) <= 136.0)
                    {
                        isCollapsedMinimal = true;
                        double maxNoteLineW = EstimateTextWidthMm("伺服线束与接线核对说明", 1.65);
                        for (int i = 0; i < resolvedNoteLines.Length; i++)
                        {
                            if (!String.IsNullOrWhiteSpace(resolvedNoteLines[i]))
                                maxNoteLineW = Math.Max(maxNoteLineW, EstimateTextWidthMm(resolvedNoteLines[i].Trim(), 1.45));
                        }
                        collapsedNoteW = Math.Min(108.0, Math.Max(78.0, maxNoteLineW + 14.0));

                        double maxLeftTextW = Math.Max(
                            EstimateTextWidthMm(config.BreakerDescription ?? "", 1.65),
                            EstimateTextWidthMm((config.MotorDescription ?? "") + " 动力缆", 1.55));
                        double estLeftPad = Math.Min(78.0, Math.Max(34.0, maxLeftTextW + 10.0));
                        double peRelX = geo.BottomPowerPinXs[3] - geo.BoxLeft;
                        double encRelMaxX = geo.BottomEncoderPinXs.Length > 0
                            ? (geo.BottomEncoderPinXs.Max() - geo.BoxLeft) : peRelX;
                        double estFieldRight = config.Encoder != null
                            ? (drawLeft + encRelMaxX + 4 * grid)
                            : (drawLeft + peRelX + 5 * grid);
                        double estNoteRight = Math.Min(config.TopRight.X - 4.0, estFieldRight + 6.0 + collapsedNoteW);
                        double estCombinedLeft = Math.Max(config.BottomLeft.X + 4.0, drawLeft - estLeftPad);
                        double estCombinedRight = Math.Max(drawRight, estNoteRight);
                        double targetCenterX = (config.BottomLeft.X + config.TopRight.X) / 2.0 -
                            (config.BottomLeft.X >= 36.0 && config.TopRight.X >= 390.0 ? 11.0 : 0.0);
                        double recenterShift = SnapNearest(targetCenterX - (estCombinedLeft + estCombinedRight) / 2.0, grid);
                        double minAllowedLeft = Math.Max(usableLeft, SnapUp(config.BottomLeft.X + 6.0 + estLeftPad, grid));
                        if (drawLeft + recenterShift < minAllowedLeft)
                            recenterShift = SnapUp(minAllowedLeft - drawLeft, grid);
                        double maxAllowedShift = SnapDown((config.TopRight.X - 4.0) - estCombinedRight, grid);
                        if (recenterShift > maxAllowedShift)
                            recenterShift = maxAllowedShift;
                        if (drawLeft + recenterShift >= usableLeft - Tolerance &&
                            drawRight + recenterShift <= usableRight + Tolerance)
                        {
                            shiftX += recenterShift;
                            drawLeft += recenterShift;
                            drawRight += recenterShift;
                        }
                    }

                    double frameH = top - bottom;
                    double targetHeight = frameH >= 196.0 ? Math.Max(geo.BoxHeight, 44.0)
                        : (frameH >= 172.0 ? Math.Max(geo.BoxHeight, 36.0) : geo.BoxHeight);
                    targetHeight = SnapUp(targetHeight, grid);
                    drawBottom = geo.BoxBottom;
                    if (drawBottom + targetHeight + 13 * grid > top)
                        drawBottom = Math.Max(bottom + 20 * grid, SnapDown(top - 13 * grid - targetHeight, grid));
                    if (drawBottom + targetHeight + 12 * grid > top)
                        targetHeight = Math.Max(geo.BoxHeight, SnapDown(top - 12 * grid - drawBottom, grid));
                    drawTop = drawBottom + targetHeight;
                }

                double[] topPowerXs = ShiftXs(geo.TopPowerPinXs, shiftX);
                double[] topCtrlPowXs = ShiftXs(geo.TopControlPowerPinXs, shiftX);
                double[] topStoXs = ShiftXs(geo.TopStoPinXs, shiftX);
                double[] topAuxXs = ShiftXs(geo.TopControlPinXs, shiftX);
                double[] topNetXs = ShiftXs(geo.TopNetworkPinXs, shiftX);
                double[] botBrakeCmdXs = ShiftXs(geo.BottomBrakeCommandPinXs, shiftX);
                double[] botPowerXs = ShiftXs(geo.BottomPowerPinXs, shiftX);
                double[] botEncXs = ShiftXs(geo.BottomEncoderPinXs, shiftX);
                double[] botStoXs = ShiftXs(geo.BottomStoPinXs, shiftX);
                double[] botAuxXs = ShiftXs(geo.BottomControlPinXs, shiftX);
                double[] botNetXs = ShiftXs(geo.BottomNetworkPinXs, shiftX);

                var drivePowerPts = new PointD[powerCount];
                double peInX;
                PointD peInPt;

                if (placedMacro == null)
                {
                    var topGroups = new List<ServoPartitionSpec>();
                    if (topPowerXs.Length > 0)
                        topGroups.Add(new ServoPartitionSpec { Title = "POWER", MinX = topPowerXs.Min(), MaxX = topPowerXs.Max() });
                    if (topCtrlPowXs.Length > 0)
                        topGroups.Add(new ServoPartitionSpec { Title = "Control Power", MinX = topCtrlPowXs.Min(), MaxX = topCtrlPowXs.Max() });
                    if (topStoXs.Length > 0)
                        topGroups.Add(new ServoPartitionSpec { Title = "STO Function Terminal", MinX = topStoXs.Min(), MaxX = topStoXs.Max() });
                    if (topAuxXs.Length > 0)
                        topGroups.Add(new ServoPartitionSpec { Title = "Control / Pulse IN", MinX = topAuxXs.Min(), MaxX = topAuxXs.Max() });
                    if (topNetXs.Length > 0)
                        topGroups.Add(new ServoPartitionSpec { Title = DeriveServoNetworkCaption(topNets), MinX = topNetXs.Min(), MaxX = topNetXs.Max() });

                    var botGroups = new List<ServoPartitionSpec>();
                    if (botBrakeCmdXs.Length > 0)
                        botGroups.Add(new ServoPartitionSpec { Title = "Brake Cmd", MinX = botBrakeCmdXs.Min(), MaxX = botBrakeCmdXs.Max() });
                    if (botPowerXs.Length > 0)
                        botGroups.Add(new ServoPartitionSpec { Title = "MOTOR", MinX = botPowerXs.Min(), MaxX = botPowerXs.Max() });
                    if (botEncXs.Length > 0)
                        botGroups.Add(new ServoPartitionSpec { Title = "Encoder", MinX = botEncXs.Min(), MaxX = botEncXs.Max() });
                    if (botStoXs.Length > 0)
                        botGroups.Add(new ServoPartitionSpec { Title = "STO Function Terminal", MinX = botStoXs.Min(), MaxX = botStoXs.Max() });
                    if (botAuxXs.Length > 0)
                        botGroups.Add(new ServoPartitionSpec { Title = "Digital Out", MinX = botAuxXs.Min(), MaxX = botAuxXs.Max() });
                    if (botNetXs.Length > 0)
                        botGroups.Add(new ServoPartitionSpec { Title = DeriveServoNetworkCaption(botNets), MinX = botNetXs.Min(), MaxX = botNetXs.Max() });

                    // Dynamic elastic partitioned servo drive BoxedDevice
                    double boxW = drawRight - drawLeft;
                    double boxInnerW = Math.Max(20.0, boxW - 8.0);
                    double idAvailW = !String.IsNullOrWhiteSpace(config.KitNote)
                        ? Math.Max(18.0, boxInnerW * 0.48) : boxInnerW;
                    string srvDesc = WrapTextToWidth(config.DriveDescription, Math.Max(20.0, idAvailW), 2.2, 3);
                    var driveBox = AddDeviceBox(page, config.DriveTag,
                        new PointD(drawLeft, drawBottom), new PointD(drawRight, drawTop),
                        srvDesc, config.DrivePart);
                    SetShortVisibleNameSafe(driveBox, config.DriveTag);
                    if (String.IsNullOrWhiteSpace(config.DrivePart))
                        MarkPending(driveBox, config.DriveDescription, new PointD(2, -3));

                    DrawDynamicServoPartitionFrames(page, drawLeft, drawBottom, drawRight, drawTop,
                        topGroups, botGroups, fullFeaturePartition);

                    // Clean identity properties + optional KitNote in the unobstructed middle band
                    driveBox.SwitchLocalPropertyPlacements(true);
                    foreach (var old in driveBox.PropertyPlacements.ToArray())
                        old.Remove();
                    double midY = (drawTop + drawBottom) / 2.0;
                    int descLines = CountWrappedLines(srvDesc);
                    var tagId = new AnyPropertyId();
                    tagId.AsInt = 20010;
                    if (descLines <= 1)
                    {
                        double lx = drawLeft + 5.0 - driveBox.Location.X;
                        double ly = midY + 4.0 - driveBox.Location.Y;
                        double tagH = FitTextHeightMm(ShortVisibleTagOrShort(config.DriveTag), idAvailW, 2.0, 1.25);
                        double descH = FitTextHeightMm(srvDesc, idAvailW, 1.6, 1.15);
                        EplanApiToolkit.AppendProperty(driveBox, tagId, new PointD(lx, ly), tagH, G.TextBase.JustificationType.TopLeft);
                        EplanApiToolkit.AppendProperty(driveBox, Properties.Function.FUNC_TEXT, new PointD(lx, ly - 3.4), descH, G.TextBase.JustificationType.TopLeft);
                        if (!String.IsNullOrWhiteSpace(config.DrivePart))
                            ShowArticlePartNr(driveBox, new PointD(lx, ly - 6.6),
                                FitTextHeightMm(config.DrivePart, idAvailW, 1.55, 1.1), G.TextBase.JustificationType.TopLeft);
                    }
                    else
                    {
                        double lx = drawLeft + 4.0 - driveBox.Location.X;
                        double boxH = drawTop - drawBottom;
                        double subH = Math.Min(11.0, Math.Max(8.0, boxH * 0.27));
                        double midBandHalf = Math.Max(4.0, boxH / 2.0 - subH - 2.4);
                        double tagH = FitTextHeightMm(ShortVisibleTagOrShort(config.DriveTag), idAvailW, 1.85, 1.15);
                        double descH = FitTextHeightMm(srvDesc, idAvailW, descLines >= 3 ? 1.30 : 1.45, 1.05);
                        double tagStep = 3.6;
                        double descLineStep = Math.Max(2.7, descH * 2.05);
                        double totalBlockH = tagStep + descLines * descLineStep + (!String.IsNullOrWhiteSpace(config.DrivePart) ? 2.4 : 0.0);
                        double topWorldY = Math.Min(midY + midBandHalf, midY + totalBlockH / 2.0);
                        double ly = topWorldY - driveBox.Location.Y;
                        EplanApiToolkit.AppendProperty(driveBox, tagId, new PointD(lx, ly), tagH, G.TextBase.JustificationType.TopLeft);
                        EplanApiToolkit.AppendProperty(driveBox, Properties.Function.FUNC_TEXT, new PointD(lx, ly - tagStep), descH, G.TextBase.JustificationType.TopLeft);
                        if (!String.IsNullOrWhiteSpace(config.DrivePart))
                        {
                            double partY = ly - tagStep - descLines * descLineStep - 0.8;
                            ShowArticlePartNr(driveBox, new PointD(lx, partY),
                                FitTextHeightMm(config.DrivePart, idAvailW, 1.45, 1.05), G.TextBase.JustificationType.TopLeft);
                        }
                    }
                    if (!String.IsNullOrWhiteSpace(config.KitNote))
                    {
                        double kitAvailW = Math.Max(18.0, boxInnerW * 0.50);
                        double kitH = FitTextHeightMm(config.KitNote, kitAvailW, 1.55, 1.05);
                        var kitLbl = AddZoneLabel(page, config.KitNote, new PointD(drawRight - 5.0, midY + 2.0), kitH);
                        kitLbl.Justification = G.TextBase.JustificationType.TopRight;
                    }
                    result.Functions.Add(driveBox);

                    for (int i = 0; i < powerCount; i++)
                    {
                        var p = PlaceBoxPin(page, result, config.DriveTag, config.PowerInputPins[i],
                            new PointD(topPowerXs[i], drawTop), true, "servo.in:" + config.PowerInputPins[i]);
                        drivePowerPts[i] = PinPoint(p, 0);
                    }
                    peInX = topPowerXs[powerCount];
                    peInPt = new PointD(peInX, drawTop);
                    PlaceBoxPin(page, result, config.DriveTag, config.InputEarthPin,
                        peInPt, true, "servo.in:" + config.InputEarthPin);
                }
                else
                {
                    for (int i = 0; i < powerCount; i++)
                    {
                        var pt = placedMacro.Resolved["top.in:" + i];
                        var dir = GetMacroPinDirection(placedMacro, "top.in:" + i, PinBase.Directions.Up);
                        result.Ports["servo.in:" + config.PowerInputPins[i]] = pt;
                        drivePowerPts[i] = RouteMacroPowerLeadToVertical(page, pt, dir, true, i, powerCount, grid);
                    }
                    peInPt = placedMacro.Resolved["top.pe"];
                    var peDir = GetMacroPinDirection(placedMacro, "top.pe", PinBase.Directions.Up);
                    result.Ports["servo.in:" + config.InputEarthPin] = peInPt;
                    if (peDir == PinBase.Directions.Left || peDir == PinBase.Directions.Right)
                        peInPt = RouteMacroPowerLeadToVertical(page, peInPt, peDir, true, powerCount, powerCount + 1, grid);
                    peInX = peInPt.X;
                    if (!String.IsNullOrWhiteSpace(config.KitNote))
                    {
                        double kitAvailW = Math.Max(18.0, (drawRight - drawLeft) * 0.55);
                        double kitH = FitTextHeightMm(config.KitNote, kitAvailW, 1.55, 1.05);
                        var kitLbl = AddZoneLabel(page, config.KitNote, new PointD(drawRight - 4.0, (drawTop + drawBottom) / 2.0 + 1.5), kitH);
                        kitLbl.Justification = G.TextBase.JustificationType.TopRight;
                    }
                }

                result.Ports["drive.box.left"] = new PointD(drawLeft, drawBottom);
                result.Ports["drive.box.right"] = new PointD(drawRight, drawTop);

                // Main power breaker + incoming references (or direct DC-bus feed when PowerSupply == DcBus without breaker)
                double breakerY = drawTop + 6 * grid;
                double refTopY = breakerY + 6 * grid;
                if (hasBreaker)
                {
                    double brkLeftClear = Math.Max(22.0, drawLeft - Math.Min(config.BottomLeft.X, 24.0) - 7.0);
                    string brkDesc = EstimateTextWidthMm(config.BreakerDescription, 1.8) > brkLeftClear
                        ? WrapTextToWidth(config.BreakerDescription, brkLeftClear, 1.8, 2)
                        : config.BreakerDescription;
                    var breaker = AddBreaker(page, config.BreakerTag, new PointD(drivePowerPts[0].X, breakerY),
                        powerCount, config.BreakerPart, brkDesc, config.BreakerPins,
                        pendingArticle: String.IsNullOrWhiteSpace(config.BreakerPart));
                    int[] brkUp, brkDown;
                    ConfigurePoleDevice(breaker, powerCount, new PointD(drivePowerPts[0].X, breakerY),
                        config.BreakerPins, out brkUp, out brkDown);
                    ArrangeLeftLabels(breaker, drawLeft - breaker.Location.X - 5, 4);
                    result.Functions.Add(breaker);
                    FanLanes(page, brkDown.Select(i => PinPoint(breaker, i)).ToArray(), drivePowerPts);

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
                }
                else
                {
                    for (int i = 0; i < powerCount; i++)
                    {
                        double ry = drawTop + (8 - i * 2) * grid;
                        if (ry <= drivePowerPts[i].Y + 2 * grid) ry = drivePowerPts[i].Y + 4 * grid;
                        PlaceReference(page, result, "servo.in." + (i + 1), config.PowerIncomingNets[i],
                            new PointD(drivePowerPts[i].X, ry), PinBase.Directions.Up);
                        AddWireNumber(page, config.PowerIncomingNets[i], new PointD(drivePowerPts[i].X, (drivePowerPts[i].Y + ry) / 2.0));
                    }
                    double peRefY = drawTop + 8 * grid;
                    PlaceReference(page, result, "servo.in.PE", config.EarthIncomingNet,
                        new PointD(peInX, peRefY), PinBase.Directions.Up);
                    AddWireNumber(page, config.EarthIncomingNet, new PointD(peInX, (peInPt.Y + peRefY) / 2.0), "GNYE");
                }

                // Optional control power (24V / 0V)
                if (topCtrlPowXs.Length == 2)
                {
                    var ctrlPts = new PointD[2];
                    for (int i = 0; i < 2; i++)
                    {
                        if (placedMacro == null)
                        {
                            var p = PlaceBoxPin(page, result, config.DriveTag, config.ControlPowerPins[i],
                                new PointD(topCtrlPowXs[i], drawTop), true,
                                "servo.ctrlpow:" + config.ControlPowerPins[i]);
                            ctrlPts[i] = PinPoint(p, 0);
                        }
                        else
                        {
                            ctrlPts[i] = placedMacro.Resolved["top.ctrlpow:" + i];
                            result.Ports["servo.ctrlpow:" + config.ControlPowerPins[i]] = ctrlPts[i];
                        }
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
                            var cDir = placedMacro != null
                                ? GetMacroPinDirection(placedMacro, "top.ctrlpow:" + i, PinBase.Directions.Up)
                                : PinBase.Directions.Up;
                            if (cDir == PinBase.Directions.Left || cDir == PinBase.Directions.Right)
                            {
                                double rx = cDir == PinBase.Directions.Left ? ctrlPts[i].X - 6 * grid : ctrlPts[i].X + 6 * grid;
                                PlaceHorizontalWireLabel(page, config.ControlPowerNets[i], new PointD((ctrlPts[i].X + rx) / 2.0, ctrlPts[i].Y),
                                    StandardWireColor(config.ControlPowerNets[i]));
                                PlaceReference(page, result, "servo.ctrlpow.ref." + i, config.ControlPowerNets[i],
                                    new PointD(rx, ctrlPts[i].Y), cDir);
                            }
                            else
                            {
                                double ry = ctrlPts[i].Y + 6 * grid;
                                AddWireNumber(page, config.ControlPowerNets[i], new PointD(ctrlPts[i].X, (ctrlPts[i].Y + ry) / 2.0));
                                PlaceReference(page, result, "servo.ctrlpow.ref." + i, config.ControlPowerNets[i],
                                    new PointD(ctrlPts[i].X, ry), PinBase.Directions.Up);
                            }
                        }
                    }
                }

                // Dual-channel STO (independent channels, never merged)
                if (config.Sto != null)
                {
                    var sto = config.Sto;
                    bool topSto = sto.Side == PinEdgeSide.Top;
                    var stoXs = topSto ? topStoXs : botStoXs;
                    double stoEdgeY = topSto ? drawTop : drawBottom;
                    var stoPins = new[] { sto.Channel1Pin, sto.Channel2Pin }.Concat(sto.CommonPins ?? new string[0]).ToArray();
                    var stoNets = new[] { sto.Channel1Net, sto.Channel2Net }.Concat(sto.CommonNets ?? new string[0]).ToArray();
                    for (int i = 0; i < stoPins.Length; i++)
                    {
                        PointD pinPos;
                        PinBase.Directions stoDir = topSto ? PinBase.Directions.Up : PinBase.Directions.Down;
                        if (placedMacro == null)
                        {
                            var p = PlaceBoxPin(page, result, config.DriveTag, stoPins[i],
                                new PointD(stoXs[i], stoEdgeY), topSto, "servo.sto:" + stoPins[i]);
                            pinPos = PinPoint(p, 0);
                        }
                        else
                        {
                            string key = (topSto ? "top.sto:" : "bot.sto:") + i;
                            pinPos = placedMacro.Resolved[key];
                            stoDir = GetMacroPinDirection(placedMacro, key, stoDir);
                            result.Ports["servo.sto:" + stoPins[i]] = pinPos;
                        }
                        if (stoDir == PinBase.Directions.Left || stoDir == PinBase.Directions.Right)
                        {
                            double rx = stoDir == PinBase.Directions.Left ? pinPos.X - 6 * grid : pinPos.X + 6 * grid;
                            PlaceHorizontalWireLabel(page, stoNets[i], new PointD((pinPos.X + rx) / 2.0, pinPos.Y),
                                StandardWireColor(stoNets[i]));
                            PlaceReference(page, result, "servo.sto.ref:" + stoPins[i], stoNets[i], new PointD(rx, pinPos.Y), stoDir);
                        }
                        else
                        {
                            bool goUp = stoDir == PinBase.Directions.Up;
                            double ry = goUp ? pinPos.Y + 6 * grid : pinPos.Y - 6 * grid;
                            AddWireNumber(page, stoNets[i], new PointD(pinPos.X, (pinPos.Y + ry) / 2.0));
                            PlaceReference(page, result, "servo.sto.ref:" + stoPins[i], stoNets[i], new PointD(pinPos.X, ry), stoDir);
                        }
                    }
                }

                // Aux control pins & Network ports
                if (placedMacro == null)
                {
                    PlaceControlPinGroup(page, result, config.DriveTag, topAux,
                        topAuxXs, drawTop, true, 6 * grid, config.ControlPinPitchMm);
                    PlaceControlPinGroup(page, result, config.DriveTag, botAux,
                        botAuxXs, drawBottom, false, 6 * grid, config.ControlPinPitchMm);
                }
                else
                {
                    for (int i = 0; i < topAux.Length; i++)
                        WireControlPinFromPoint(page, result, topAux[i], placedMacro.Resolved["top.ctrl:" + i], true, 6 * grid, config.ControlPinPitchMm,
                            GetMacroPinDirection(placedMacro, "top.ctrl:" + i, PinBase.Directions.Up));
                    for (int i = 0; i < botAux.Length; i++)
                        WireControlPinFromPoint(page, result, botAux[i], placedMacro.Resolved["bot.ctrl:" + i], false, 6 * grid, config.ControlPinPitchMm,
                            GetMacroPinDirection(placedMacro, "bot.ctrl:" + i, PinBase.Directions.Down));
                }

                for (int i = 0; i < topNets.Length; i++)
                {
                    if (placedMacro == null)
                        PlaceNetworkPortPin(page, result, config.DriveTag, topNets[i],
                            new PointD(topNetXs[i], drawTop), 6 * grid, "servo.net.top:" + topNets[i].PortPin);
                    else
                        WireNetworkPortFromPoint(page, result, topNets[i], placedMacro.Resolved["top.net:" + i],
                            6 * grid, "servo.net.top:" + topNets[i].PortPin,
                            GetMacroPinDirection(placedMacro, "top.net:" + i, PinBase.Directions.Up));
                }
                for (int i = 0; i < botNets.Length; i++)
                {
                    if (placedMacro == null)
                        PlaceNetworkPortPin(page, result, config.DriveTag, botNets[i],
                            new PointD(botNetXs[i], drawBottom), 6 * grid, "servo.net.bot:" + botNets[i].PortPin);
                    else
                        WireNetworkPortFromPoint(page, result, botNets[i], placedMacro.Resolved["bot.net:" + i],
                            6 * grid, "servo.net.bot:" + botNets[i].PortPin,
                            GetMacroPinDirection(placedMacro, "bot.net:" + i, PinBase.Directions.Down));
                }

                // Bottom motor output pins (U/V/W/PE)
                for (int i = 0; i < 4; i++)
                {
                    if (placedMacro == null)
                    {
                        PlaceBoxPin(page, result, config.DriveTag, config.MotorOutputPins[i],
                            new PointD(botPowerXs[i], drawBottom), false, "servo.out:" + config.MotorOutputPins[i]);
                    }
                    else
                    {
                        var pt = placedMacro.Resolved["bot.out:" + i];
                        var dir = GetMacroPinDirection(placedMacro, "bot.out:" + i, PinBase.Directions.Down);
                        result.Ports["servo.out:" + config.MotorOutputPins[i]] = pt;
                        var routed = RouteMacroPowerLeadToVertical(page, pt, dir, false, i, 4, grid);
                        botPowerXs[i] = routed.X;
                    }
                }

                double belowDrive = drawBottom - bottom;
                double strandTop = drawBottom - (belowDrive >= 96.0 ? 4 * grid : 3 * grid);
                double strandHeight = belowDrive >= 104.0 ? 6 * grid : (belowDrive >= 84.0 ? 5 * grid : 4 * grid);
                double strandBottom = strandTop - strandHeight;
                double motorY = strandBottom - 3 * grid;
                if (motorY < bottom + 42.0 && belowDrive >= 88.0)
                {
                    motorY = SnapUp(bottom + 42.0, grid);
                    if (strandBottom < motorY + 3 * grid)
                    {
                        strandBottom = motorY + 3 * grid;
                        strandTop = Math.Min(drawBottom - 3 * grid, Math.Max(strandBottom + 4 * grid, strandTop));
                    }
                }
                else if (motorY < bottom + 28.0 && belowDrive >= 72.0)
                {
                    motorY = SnapUp(bottom + 28.0, grid);
                    strandBottom = Math.Max(motorY + 3 * grid, strandBottom);
                }

                // Optional 24V holding brake relay circuit:
                // Place brake NO contact (11/14) cleanly on the LEFT of motor U/V/W, and move relay coil (A1/A2)
                // to the RIGHT side of the drive whenever room exists (eliminating left-margin intrusion & coil/contact collisions).
                var powerStrands = new List<EplanApiToolkit.Strand>();
                double brakePosX, brakeNegX;
                if (drawLeft - config.BottomLeft.X >= 12 * grid)
                {
                    brakePosX = drawLeft - 6 * grid;
                    brakeNegX = drawLeft - 3 * grid;
                }
                else
                {
                    brakePosX = Math.Max(SnapUp(config.BottomLeft.X + 2 * grid, grid), drawLeft - 4 * grid);
                    brakeNegX = brakePosX + 2 * grid;
                    if (brakeNegX >= drawLeft)
                    {
                        brakeNegX = drawLeft - grid;
                        brakePosX = brakeNegX - 2 * grid;
                    }
                }
                if (config.Brake != null)
                {
                    var brk = config.Brake;
                    bool coilOnRight = config.TopRight.X - drawRight >= 7 * grid;
                    double contactRowY = drawBottom + 3 * grid;
                    double brakeSupplyRefY = contactRowY + 5 * grid;
                    double brakeReturnRefY = brakeSupplyRefY - 2 * grid;
                    double coilX;
                    double relayRowY;
                    if (coilOnRight)
                    {
                        double rightGap = config.TopRight.X - drawRight;
                        double prefCoilX = rightGap >= 11 * grid
                            ? Math.Min(config.TopRight.X - 3 * grid, drawRight + 8 * grid)
                            : (config.TopRight.X - 2.5 * grid);
                        coilX = SnapNearest(prefCoilX, grid);
                        if (coilX > config.TopRight.X - 2 * grid)
                            coilX = SnapDown(config.TopRight.X - 2 * grid, grid);
                        relayRowY = SnapNearest((drawBottom + drawTop) / 2.0, grid);
                    }
                    else
                    {
                        double minLeftCoilX = SnapUp(config.BottomLeft.X + 4 * grid, grid);
                        double desiredLeftCoilX = SnapDown(brakePosX - 6 * grid, grid);
                        if (desiredLeftCoilX >= minLeftCoilX)
                        {
                            coilX = desiredLeftCoilX;
                            relayRowY = contactRowY;
                        }
                        else
                        {
                            // Insufficient horizontal clearance left of brakePosX: lift coil onto a separate upper Y tier
                            // well above brakeSupplyRefY so coil + lower return IP never collide with contact / supply IP.
                            coilX = minLeftCoilX;
                            double upperTierY = SnapUp(brakeSupplyRefY + 8 * grid, grid);
                            double maxCoilY = SnapDown(top - 6 * grid, grid);
                            relayRowY = Math.Min(maxCoilY, upperTierY);
                            if (relayRowY < brakeSupplyRefY + 6 * grid)
                                relayRowY = SnapUp(brakeSupplyRefY + 6 * grid, grid);
                        }
                    }

                    // Holding brake relay coil
                    var coil = AddCoil(page, brk.RelayTag, new PointD(coilX, relayRowY),
                        brk.RelayDescription, brk.RelayPart);
                    if (String.IsNullOrWhiteSpace(brk.RelayPart))
                        MarkPending(coil, brk.RelayDescription, new PointD(6, -4));
                    ConfigureVerticalTwoPin(coil, brk.RelayCoilPins, new PointD(coilX, relayRowY));
                    double coilLabelOffset = (!coilOnRight && (coilX - config.BottomLeft.X < 36.0)) ? -3.5 : -6.0;
                    ArrangeLeftLabels(coil, coilLabelOffset, 4);
                    result.Functions.Add(coil);

                    if (botBrakeCmdXs.Length == 2)
                    {
                        PointD cmdAPt, cmdBPt;
                        if (placedMacro == null)
                        {
                            var cmdA = PlaceBoxPin(page, result, config.DriveTag, brk.DriveBrakeCommandPins[0],
                                new PointD(botBrakeCmdXs[0], drawBottom), false, "servo.brkcmd:0");
                            var cmdB = PlaceBoxPin(page, result, config.DriveTag, brk.DriveBrakeCommandPins[1],
                                new PointD(botBrakeCmdXs[1], drawBottom), false, "servo.brkcmd:1");
                            cmdAPt = PinPoint(cmdA, 0);
                            cmdBPt = PinPoint(cmdB, 0);
                        }
                        else
                        {
                            cmdAPt = placedMacro.Resolved["bot.brk:0"];
                            cmdBPt = placedMacro.Resolved["bot.brk:1"];
                            result.Ports["servo.brkcmd:0"] = cmdAPt;
                            result.Ports["servo.brkcmd:1"] = cmdBPt;
                        }
                        string netA = config.DriveTag + "_BRK+";
                        string netB = config.DriveTag + "_BRK-";
                        PlaceReference(page, result, "servo.brkcmd.out0", netA,
                            new PointD(cmdAPt.X, cmdAPt.Y - 3 * grid), PinBase.Directions.Down);
                        PlaceReference(page, result, "servo.brkcmd.out1", netB,
                            new PointD(cmdBPt.X, cmdBPt.Y - 3 * grid), PinBase.Directions.Down);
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

                    // Brake relay NO contact drops straight down on the left of motor U/V/W with clean non-overlapping labels.
                    var contact = AddContactNO(page, brk.RelayTag, new PointD(brakePosX, contactRowY),
                        "抱闸控制触点", brk.RelayContactPins);
                    ConfigureVerticalTwoPin(contact, brk.RelayContactPins, new PointD(brakePosX, contactRowY));
                    contact.SwitchLocalPropertyPlacements(true);
                    foreach (var old in contact.PropertyPlacements.ToArray())
                    {
                        if (old.DisplayedProperty.AsInt != 20022) old.Remove();
                    }
                    if (coilOnRight)
                    {
                        EplanApiToolkit.AppendProperty(contact, new AnyPropertyId { AsInt = 20010 },
                            new PointD(-3.5, 4.8), 1.75, G.TextBase.JustificationType.TopRight);
                        if (brakePosX - config.BottomLeft.X >= 36.0)
                        {
                            EplanApiToolkit.AppendProperty(contact, Properties.Function.FUNC_TEXT,
                                new PointD(-3.5, 1.0), 1.5, G.TextBase.JustificationType.TopRight);
                        }
                    }
                    else
                    {
                        EplanApiToolkit.AppendProperty(contact, new AnyPropertyId { AsInt = 20010 },
                            new PointD(2.8, 4.2), 1.65, G.TextBase.JustificationType.TopLeft);
                    }
                    result.Functions.Add(contact);
                    PlaceReference(page, result, "brake.supply", brk.BrakeSupplyNet,
                        new PointD(brakePosX, brakeSupplyRefY), PinBase.Directions.Up);
                    PlaceReference(page, result, "brake.return", brk.BrakeReturnNet,
                        new PointD(brakeNegX, brakeReturnRefY), PinBase.Directions.Up);

                    // Motor holding brake actuator box at motor level (clean centered lower-half label below pins).
                    // When BrakePart is omitted, the holding brake is integrated inside the brake-equipped servo motor
                    // so it must be marked IsMainFunction = false (0 missingPartNr and no BOM double-counting).
                    string brakeTag = String.IsNullOrWhiteSpace(brk.BrakeCoilTag) ? config.MotorTag : brk.BrakeCoilTag;
                    double brakeBoxBottom = motorY - 4 * grid;
                    bool hasSeparateBrakePart = !String.IsNullOrWhiteSpace(brk.BrakePart);
                    var brakeBox = AddDeviceBox(page, brakeTag,
                        new PointD(brakePosX - grid, brakeBoxBottom), new PointD(brakeNegX + grid, motorY),
                        brk.BrakeDescription, hasSeparateBrakePart ? brk.BrakePart : null);
                    brakeBox.IsMainFunction = hasSeparateBrakePart;
                    brakeBox.SwitchLocalPropertyPlacements(true);
                    foreach (var old in brakeBox.PropertyPlacements.ToArray()) old.Remove();
                    double brkCx = (brakePosX + brakeNegX) / 2.0 - brakeBox.Location.X;
                    double brkBotRel = brakeBoxBottom - brakeBox.Location.Y;
                    EplanApiToolkit.AppendProperty(brakeBox, Properties.Function.FUNC_TEXT,
                        new PointD(brkCx, brkBotRel + 2.5), 1.45, G.TextBase.JustificationType.BottomCenter);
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
                        bool brakeCableOnRight = brakePosX - config.BottomLeft.X < 36.0;
                        PlaceTrackedStrandCable(page, result, brk.BrakeCableTag, strandTop, strandBottom,
                            brakeStrands, brk.BrakeCableType, 2, config.CoreMap, brk.BrakeCablePart,
                            brk.BrakeCableLength, brk.BrakeDescription, brakePosX - 3 * grid, brakeCableOnRight, null, null, true);
                    }
                }

                int coreOffset = (config.Brake != null && config.Brake.CompositePowerCable) ? 2 : 0;
                for (int i = 0; i < 4; i++)
                {
                    powerStrands.Add(new EplanApiToolkit.Strand(
                        botPowerXs[i],
                        config.MotorOutputPins[i] + ":" + config.MotorPins[i],
                        config.PowerCableCores[coreOffset + i]));
                }
                bool powerLabelOnRight = (config.Brake != null && config.Brake.CompositePowerCable)
                    || (drawLeft - config.BottomLeft.X < 40.0);
                double powerLabelRightX = (config.Brake != null && config.Brake.CompositePowerCable)
                    ? (brakePosX - 3 * grid) : (drawLeft - 5);
                PlaceTrackedStrandCable(page, result, config.PowerCableTag, strandTop, strandBottom,
                    powerStrands.ToArray(), config.PowerCableType, powerStrands.Count, config.CoreMap,
                    config.PowerCablePart, config.PowerCableLength, config.MotorDescription + " 动力缆",
                    powerLabelRightX, powerLabelOnRight, "驱动侧动力端", "电机动力插头", true);

                // Place servo motor with tag + description + part centered cleanly BELOW M3~ circle (zero collision with brake box).
                double motorLocY;
                PlaceMotorWithPe(page, result, config.MotorTag, config.MotorDescription, config.MotorPart,
                    config.MotorPins, new PointD(botPowerXs[0], motorY), botPowerXs,
                    botPowerXs[3], strandBottom, drawLeft - 5, true, out motorLocY);

                // Encoder harness (StrandConnector bundle OR dedicated CABDL cable)
                double[] effectiveEncXs = botEncXs;
                // Keep cyan field box bottom comfortably below motor's lowest text line (motorLocY - 23.3).
                double fieldBottom = Math.Max(config.BottomLeft.Y + 4.0, Math.Min(motorY - 28.0, motorLocY - 30.0));
                if (config.Encoder != null)
                {
                    var enc = config.Encoder;
                    int encCount = enc.DrivePins.Length;
                    if (placedMacro != null)
                    {
                        effectiveEncXs = new double[encCount];
                        for (int i = 0; i < encCount; i++)
                        {
                            var pt = placedMacro.Resolved["bot.enc:" + i];
                            result.Ports["servo.enc.drv:" + enc.DrivePins[i]] = pt;
                            effectiveEncXs[i] = pt.X;
                        }
                    }
                    string encTag = String.IsNullOrWhiteSpace(enc.EncoderTag) ? config.MotorTag : enc.EncoderTag;
                    double encBoxLeft = effectiveEncXs.Min() - grid;
                    double encBoxRight = effectiveEncXs.Max() + grid;
                    double encBoxBottom = Math.Max(fieldBottom + 4.5, motorY - 5 * grid);
                    var encBox = AddDeviceBox(page, encTag,
                        new PointD(encBoxLeft, encBoxBottom),
                        new PointD(encBoxRight, motorY),
                        enc.EncoderDescription, enc.EncoderPart);
                    if (String.Equals(encTag, config.MotorTag, StringComparison.OrdinalIgnoreCase))
                        encBox.IsMainFunction = false;
                    if (String.IsNullOrWhiteSpace(enc.EncoderPart) && !String.IsNullOrWhiteSpace(enc.EncoderTag))
                        MarkPending(encBox, enc.EncoderDescription, new PointD(2, -3));
                    // Center encoder description & part cleanly in the lower half of the encoder box, well below top pins.
                    encBox.SwitchLocalPropertyPlacements(true);
                    foreach (var old in encBox.PropertyPlacements.ToArray()) old.Remove();
                    double encCx = (encBoxLeft + encBoxRight) / 2.0 - encBox.Location.X;
                    double encBotRel = encBoxBottom - encBox.Location.Y;
                    bool hasPart = !String.IsNullOrWhiteSpace(enc.EncoderPart);
                    if (!String.IsNullOrWhiteSpace(enc.EncoderDescription))
                        EplanApiToolkit.AppendProperty(encBox, Properties.Function.FUNC_TEXT,
                            new PointD(encCx, encBotRel + (hasPart ? 8.2 : 6.0)), 1.5, G.TextBase.JustificationType.BottomCenter);
                    if (hasPart)
                        ShowArticlePartNr(encBox, new PointD(encCx, encBotRel + 4.0), 1.35, G.TextBase.JustificationType.BottomCenter);
                    result.Functions.Add(encBox);

                    for (int i = 0; i < encCount; i++)
                    {
                        if (placedMacro == null)
                        {
                            PlaceBoxPin(page, result, config.DriveTag, enc.DrivePins[i],
                                new PointD(effectiveEncXs[i], drawBottom), false, "servo.enc.drv:" + enc.DrivePins[i]);
                        }
                        PlaceBoxPin(page, result, encTag, enc.MotorEncoderPins[i],
                            new PointD(effectiveEncXs[i], motorY), true, "servo.enc.mot:" + enc.MotorEncoderPins[i]);
                    }

                    int encWireCount = enc.WireCount > 0 ? enc.WireCount : encCount;
                    if (enc.UseStrandHarness)
                    {
                        var encStrands = Enumerable.Range(0, encCount).Select(i => new EplanApiToolkit.Strand(
                            effectiveEncXs[i],
                            enc.DrivePins[i] + ":" + enc.MotorEncoderPins[i],
                            enc.CoreIds[i])).ToArray();
                        PlaceTrackedStrandCable(page, result, enc.CableTag, strandTop, strandBottom,
                            encStrands, enc.CableType, encWireCount, config.CoreMap, enc.CablePart,
                            enc.CableLength, enc.EncoderDescription + " 线束", effectiveEncXs[0] - 2 * grid,
                            true, "驱动侧编码器端", "电机编码器插头", true);
                    }
                    else
                    {
                        double encCableY = SnapNearest((strandTop + strandBottom) / 2.0, grid);
                        var encCrossings = new List<CableCoreCrossing>();
                        for (int i = 0; i < encCount; i++)
                            encCrossings.Add(new CableCoreCrossing(new PointD(effectiveEncXs[i], encCableY), enc.CoreIds[i]));
                        var encCable = AddCableWithCores(page, new CableCrossingSpec
                        {
                            FullTag = enc.CableTag,
                            Start = new PointD(effectiveEncXs.Min() - grid, encCableY),
                            End = new PointD(effectiveEncXs.Max() + grid, encCableY),
                            IsMain = true,
                            CableType = enc.CableType,
                            Length = enc.CableLength,
                            WireCount = encWireCount,
                            Description = enc.EncoderDescription,
                            PartNumber = enc.CablePart,
                            Crossings = encCrossings,
                            CoreMap = config.CoreMap
                        });
                        result.Cables.Add(encCable);
                    }
                }

                // Cyan dashed field location box enclosing motor + optional holding brake + optional encoder
                double fieldLeft = config.Brake != null
                    ? Math.Max(config.BottomLeft.X + 2.0, brakePosX - 2.5 * grid)
                    : Math.Max(config.BottomLeft.X + 2.0, botPowerXs[0] - 5 * grid);
                double fieldRight = (config.Encoder != null && effectiveEncXs.Length > 0)
                    ? (effectiveEncXs.Max() + 4 * grid)
                    : (botPowerXs[3] + 5 * grid);
                double fieldTop = Math.Min(strandBottom - 1.5, motorY + 3.5 * grid);
                string fieldCaption = String.IsNullOrWhiteSpace(config.FieldLocationCaption)
                    ? ("现场设备区（" + config.MotorDescription + "）")
                    : config.FieldLocationCaption;
                DrawDriveFieldLocationBox(page, config.MotorTag,
                    new PointD(fieldLeft, fieldBottom), new PointD(fieldRight, fieldTop), fieldCaption,
                    captionAtBottomRight: true);

                // Bottom-right bordered engineering note card (HarnessCheckNotes or auto-populated summary)
                double noteLeft = fieldRight + 6.0;
                double noteRight = isCollapsedMinimal && collapsedNoteW > 0.0
                    ? Math.Min(config.TopRight.X - 4.0, noteLeft + collapsedNoteW)
                    : (config.TopRight.X - 4.0);
                double noteBottom = fieldBottom;
                double noteTop = Math.Min(fieldTop, drawBottom - 8 * grid);
                if (noteRight - noteLeft >= 56.0 && noteTop - noteBottom >= 18.0)
                {
                    DrawBorderedNoteCard(page, new PointD(noteLeft, noteBottom), new PointD(noteRight, noteTop),
                        "伺服线束与接线核对说明", resolvedNoteLines);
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
                var revTerms = new List<Terminal>();
                for (int i = 0; i < 4; i++)
                {
                    var t = PlaceAlignedTerminal(page, result, c.StripTag, c.Terminals[i],
                        new PointD(lanes[i], termY), i == 3 ? TerminalKind.ProtectiveEarth : TerminalKind.FeedThrough,
                        null, null, null, false);
                    revTerms.Add(t);
                    result.Ports["terminal." + c.Terminals[i]] = PinPoint(t, 0);
                }
                var revStrip = FinalizeTerminalStrip(page, c.StripTag, revTerms, null, null, null, "正反转电机端子排");
                if (revStrip != null && !result.Functions.Contains(revStrip))
                    result.Functions.Add(revStrip);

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
                var sdTerms = new List<Terminal>();
                for (int i = 0; i < 7; i++)
                {
                    var t = PlaceAlignedTerminal(page, result, c.StripTag, c.Terminals[i],
                        new PointD(lanes[i], termY), i == 6 ? TerminalKind.ProtectiveEarth : TerminalKind.FeedThrough,
                        null, null, null, false);
                    sdTerms.Add(t);
                    result.Ports["terminal." + c.Terminals[i]] = PinPoint(t, 0);
                }
                var sdStrip = FinalizeTerminalStrip(page, c.StripTag, sdTerms, null, null, null, "星三角电机端子排");
                if (sdStrip != null && !result.Functions.Contains(sdStrip))
                    result.Functions.Add(sdStrip);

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

                            var slice = group.Skip(offset).Take(fit).ToArray();
                            if (kind == DriveKind.DirectOnLine && fit == 1)
                            {
                                // Center single-column DOL + right-side spec note card symmetrically around page center.
                                var dol = slice[0].Entry.DirectOnLine;
                                bool hasNote = dol != null &&
                                    ((dol.NoteLines != null && dol.NoteLines.Any(l => !String.IsNullOrWhiteSpace(l))) ||
                                     !String.IsNullOrWhiteSpace(dol.ProtectionDescription));
                                double pageCenterX = (config.BottomLeft.X + config.TopRight.X) / 2.0;
                                double visualCenterOffset = hasNote ? 76.0 : 12.0;
                                double centeredX = SnapNearest(pageCenterX - visualCenterOffset, grid);
                                double minSafeX = Math.Max(colLeft, SnapUp(config.BottomLeft.X + 48.0, grid));
                                double maxSafeX = hasNote ? SnapDown(config.TopRight.X - 180.0, grid) : colRight;
                                if (maxSafeX >= minSafeX)
                                    cols[0] = Math.Max(minSafeX, Math.Min(maxSafeX, centeredX));
                                else
                                    cols[0] = Math.Max(colLeft, SnapDown(cols[0] - 3 * grid, grid));
                            }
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
                                var dolCfg = CloneMotorStarter(entry.DirectOnLine, new PointD(slot.ColumnX, slot.OriginY));
                                if (planned.Slots.Length == 1)
                                {
                                    if (String.IsNullOrWhiteSpace(dolCfg.FieldLocationCaption) &&
                                        !String.IsNullOrWhiteSpace(dolCfg.MotorDescription))
                                    {
                                        dolCfg.FieldLocationCaption = "现场设备区（" + dolCfg.MotorDescription + "）";
                                    }
                                    if ((dolCfg.NoteLines == null || dolCfg.NoteLines.Length == 0) &&
                                        !String.IsNullOrWhiteSpace(dolCfg.ProtectionDescription) &&
                                        config.TopRight.X - (slot.ColumnX + 74.0) >= 92.0)
                                    {
                                        dolCfg.NoteLines = new[]
                                        {
                                            "电机保护与启动参数说明",
                                            "1. 保护器件: " + ShortTagOnly(dolCfg.BreakerTag) + " / " + dolCfg.ProtectionDescription,
                                            "2. 控制接触器: " + ShortTagOnly(dolCfg.ContactorTag) + " (" + dolCfg.CoilCommand + " / " + dolCfg.CoilReturn + ")",
                                            "3. 电机与电缆: " + ShortTagOnly(dolCfg.MotorTag) + " " + dolCfg.MotorDescription +
                                                " / " + ShortTagOnly(dolCfg.CableTag) + " " + dolCfg.CableType
                                        };
                                    }
                                }
                                block = AddMotorStarterColumn(page, dolCfg);
                                if (block.Terminals.Count > 0 && !String.IsNullOrWhiteSpace(dolCfg.StripTag))
                                {
                                    var dolStrip = FinalizeTerminalStrip(page, dolCfg.StripTag, block.Terminals,
                                        null, null, null, "电机出线端子排");
                                    if (dolStrip != null && !block.Functions.Contains(dolStrip))
                                        block.Functions.Add(dolStrip);
                                }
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
                    CoreMap = src.CoreMap,
                    FieldLocationCaption = src.FieldLocationCaption,
                    NoteLines = src.NoteLines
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
                    DriveMacroPath = src.DriveMacroPath,
                    DriveMacroVariant = src.DriveMacroVariant,
                    NoteLines = src.NoteLines,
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
                    DriveMacroPath = src.DriveMacroPath,
                    DriveMacroVariant = src.DriveMacroVariant,
                    KitNote = src.KitNote,
                    FieldLocationCaption = src.FieldLocationCaption,
                    HarnessCheckNotes = src.HarnessCheckNotes,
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
