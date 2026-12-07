using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using G = Eplan.EplApi.DataModel.Graphics;
using DmGroup = Eplan.EplApi.DataModel.Group;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        public enum OperatorDeviceKind
        {
            HmiPanel,
            StackLight,
            PushButtonNO,
            PushButtonNC,
            IlluminatedButton,
            SelectorSwitch,
            EmergencyStop,
            PilotLamp,
            PanelMeter
        }

        public enum DoorCutoutShape
        {
            Circular,
            Rectangular,
            None
        }

        /// <summary>Unified declarative specification for one cabinet-door operator or display device.</summary>
        public sealed class OperatorDoorDeviceSpec
        {
            private DoorCutoutShape cutoutShape;
            private bool cutoutShapeSpecified;

            public OperatorDoorDeviceSpec()
            {
                ArticleVariant = "1";
                RowGroup = -1;
                LampPins = new[] { "X1", "X2" };
                EarthPin = "PE";
            }

            public string DeviceTag { get; set; }
            public OperatorDeviceKind Kind { get; set; }
            public string Description { get; set; }
            public string PartNumber { get; set; }
            public string ArticleVariant { get; set; }

            // Door mechanical geometry (physical millimetres).
            public double FaceWidthMm { get; set; }
            public double FaceHeightMm { get; set; }
            public DoorCutoutShape CutoutShape
            {
                get
                {
                    if (cutoutShapeSpecified) return cutoutShape;
                    return (Kind == OperatorDeviceKind.HmiPanel || Kind == OperatorDeviceKind.PanelMeter)
                        ? DoorCutoutShape.Rectangular
                        : DoorCutoutShape.Circular;
                }
                set
                {
                    cutoutShape = value;
                    cutoutShapeSpecified = true;
                }
            }
            public double CutoutWidthMm { get; set; }
            public double CutoutHeightMm { get; set; }
            // 0 = top (HMI/meter/stack light), 1 = middle (controls/indicators), 2 = lower (buttons), -1 = auto by Kind.
            public int RowGroup { get; set; }

            // Electrical schematic data.
            public string PositiveNet { get; set; }
            public string ZeroNet { get; set; }
            public string EarthNet { get; set; }

            // Pushbuttons / selector switches / emergency stops.
            public string DiNet { get; set; }
            public string SecondDiNet { get; set; }
            public string[] ContactPins { get; set; }
            public string[] SecondContactPins { get; set; }

            // Pilot lamps / illuminated buttons.
            public string LampDoNet { get; set; }
            public string[] LampPins { get; set; }
            public string LampColor { get; set; }

            // Multi-tier signal tower / stack light.
            public string[] TierNets { get; set; }
            public string[] TierLabels { get; set; }
            public string[] TierPins { get; set; }
            public string CommonPin { get; set; }

            // HMI panel / panel meter power & metadata.
            public string[] SupplyPins { get; set; }
            public string EarthPin { get; set; }
            public string SupplyBreakerTag { get; set; }
            public string SupplyBreakerPart { get; set; }
            public string SupplyVoltage { get; set; }
            public string SupplyKind { get; set; }
            public string IpAddress { get; set; }

            // Optional explicit cabinet-to-door transition terminal designations and pin evidence.
            public string[] Terminals { get; set; }
            public string PinEvidence { get; set; }
        }

        /// <summary>One-table configuration driving both /700+ operator schematics and /805 door front cutout layout.</summary>
        public sealed class OperatorDoorConfig
        {
            public OperatorDoorConfig()
            {
                Frame = "STANDARD_IEC_A4_LANDSCAPE";
                LegendForm = "STANDARD_PANEL_4COL";
                SchematicStartPage = 700;
                SchematicTitlePrefix = "柜门操作与显示回路";
                DoorLayoutPage = 805;
                DoorLayoutTitle = "柜门正面布置与开孔图";
                DoorWidthMm = 700.0;
                DoorHeightMm = 700.0;
                DoorMarginMm = 40.0;
                HorizontalPitchMm = 45.0;
                VerticalPitchMm = 55.0;
                DxfOverlayOffset = new PointD(0.0, 0.0);
                DxfOverlayScale = 1.0;
                CoreMap = new EplanApiToolkit.CableCoreMap();
                SchematicBottomLeft = new PointD(32.0, 44.0);
                SchematicTopRight = new PointD(400.0, 276.0);
                GridMm = 4.0;
                MaxSchematicColumnsPerPage = 6;
                GenerateSchematic = true;
                GenerateDoorLayout = true;
                AllowProceduralFallback = false;
                HmiMacroPath = null;
                HmiMacroVariant = 0;
                HmiNoteLines = null;
                DoorNoteLines = null;
                Devices = new OperatorDoorDeviceSpec[0];
            }

            public string Plant { get; set; }
            public string CabinetLocation { get; set; }
            public string DoorLocation { get; set; }
            public string Frame { get; set; }
            public string LegendForm { get; set; }
            public int SchematicStartPage { get; set; }
            public string SchematicTitlePrefix { get; set; }
            public int DoorLayoutPage { get; set; }
            public string DoorLayoutTitle { get; set; }
            public double DoorWidthMm { get; set; }
            public double DoorHeightMm { get; set; }
            public double DoorMarginMm { get; set; }
            public double HorizontalPitchMm { get; set; }
            public double VerticalPitchMm { get; set; }
            public string DxfOverlayPath { get; set; }
            public PointD DxfOverlayOffset { get; set; }
            public double DxfOverlayScale { get; set; }
            public string StripTag { get; set; }
            public string FeedTerminalPart { get; set; }
            public string EarthTerminalPart { get; set; }
            public string DoorCableTag { get; set; }
            public string DoorCableType { get; set; }
            public string DoorCableLength { get; set; }
            public string DoorCablePartNumber { get; set; }
            public EplanApiToolkit.CableCoreMap CoreMap { get; set; }
            public string MacroDirectory { get; set; }
            public PointD SchematicBottomLeft { get; set; }
            public PointD SchematicTopRight { get; set; }
            public double GridMm { get; set; }
            public int MaxSchematicColumnsPerPage { get; set; }
            public bool GenerateSchematic { get; set; }
            public bool GenerateDoorLayout { get; set; }
            public bool AllowProceduralFallback { get; set; }
            public string HmiMacroPath;
            public int HmiMacroVariant = 0;
            public string[] HmiNoteLines;
            public string[] DoorNoteLines;
            public OperatorDoorDeviceSpec[] Devices { get; set; }
        }

        /// <summary>Door-local mechanical position, cutout shape, legend number and dimension callout for one door device.</summary>
        public sealed class PlannedDoorCutout
        {
            public string DeviceTag { get; set; }
            public string ShortTag { get; set; }
            public OperatorDeviceKind Kind { get; set; }
            public double CenterXMm { get; set; }
            public double CenterYMm { get; set; }
            public double FaceWidthMm { get; set; }
            public double FaceHeightMm { get; set; }
            public DoorCutoutShape CutoutShape { get; set; }
            public double CutoutWidthMm { get; set; }
            public double CutoutHeightMm { get; set; }
            public int LegendNumber { get; set; }
            public string CutoutCallout { get; set; }
        }

        /// <summary>Deterministic pure-geometry layout plan for a cabinet door front elevation and cutout drawing.</summary>
        public sealed class DoorLayoutPlan
        {
            public DoorLayoutPlan()
            {
                Cutouts = new PlannedDoorCutout[0];
            }

            public double DoorWidthMm { get; set; }
            public double DoorHeightMm { get; set; }
            public int Scale { get; set; }
            public double OriginX { get; set; }
            public double OriginY { get; set; }
            public double LegendX { get; set; }
            public double LegendY { get; set; }
            public PlannedDoorCutout[] Cutouts { get; set; }
        }

        /// <summary>Dual-output result containing generated /700+ schematic pages and /805 native door layout page.</summary>
        public sealed class OperatorDoorResult
        {
            public OperatorDoorResult()
            {
                SchematicPages = new Page[0];
                Blocks = new CircuitBlockResult[0];
                TerminalStrips = new TerminalStrip[0];
                DoorPlacements = new Function[0];
            }

            public Page[] SchematicPages { get; set; }
            public Page DoorPage { get; set; }
            public DoorLayoutPlan DoorPlan { get; set; }
            public CircuitBlockResult[] Blocks { get; set; }
            public TerminalStrip[] TerminalStrips { get; set; }
            public Function[] DoorPlacements { get; set; }
        }

        /// <summary>
        /// Pure deterministic cabinet door front layout and cutout planner.
        /// Selects optimal standard scale, centers HMI/meters in the upper ergonomic zone, arranges controls/buttons
        /// in aligned horizontal rows with exact equal pitch, verifies zero collisions and strict margin containment,
        /// assigns 1..N top-to-bottom left-to-right legend numbers, and formats clean cutout callouts.
        /// </summary>
        public static DoorLayoutPlan PlanDoorFrontLayout(
            OperatorDoorConfig config,
            double frameWidthMm = 260,
            double frameHeightMm = 180)
        {
            if (config == null) throw new ArgumentNullException("config");
            return OperatorDoorCore.PlanDoorLayout(config, frameWidthMm, frameHeightMm);
        }

        /// <summary>
        /// Builds both /700+ IEC operator schematics (HMI, stack light, illuminated buttons, selector switches,
        /// emergency stops, pilot lamps, transition terminal strip and door harness cable) and the /805 native
        /// PanelLayout door elevation and cutout page from one unified device list.
        /// </summary>
        public static OperatorDoorResult BuildOperatorAndDoorPages(Project project, OperatorDoorConfig config)
        {
            if (project == null) throw new ArgumentNullException("project");
            if (config == null) throw new ArgumentNullException("config");
            return OperatorDoorCore.BuildDualOutput(project, config);
        }

        static partial void OperatorDoorRegisterCableCrossingHook(Page page, Cable cable, PointD at,
            string coreId, EplanApiToolkit.CableCoreMap coreMap, ref bool handled);

        private static class OperatorDoorCore
        {
            private const double GeometryEps = 1e-4;
            private const double CaptionHeightMm = 1.45;
            private static readonly Regex MetadataTextRegex = new Regex(
                @"^(?:[A-Z]{2,}\.[A-Z0-9._-]{3,}|[0-9]{4,}[-_][0-9A-Z_-]+|W\d+xH\d+xD\d+|scale\s*1\s*:\s*\d+|M\s*1\s*:\s*\d+)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            private static readonly Regex AcNetRegex = new Regex(
                @"^(?:L[123]?|AC\w*|220V\w*|230V\w*|110V\w*|120V\w*|380V\w*|400V\w*)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            private static readonly Regex AcNeutralNetRegex = new Regex(
                @"^(?:N\d*|N_.*|NEUTRAL)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            private sealed class ResolvedMechanical
            {
                public int InputIndex;
                public OperatorDoorDeviceSpec Spec;
                public string DeviceTag;
                public string ShortTag;
                public int RowGroup;
                public DoorCutoutShape CutoutShape;
                public double CutoutWidthMm;
                public double CutoutHeightMm;
                public double FaceWidthMm;
                public double FaceHeightMm;
                public bool IsUniformControl;
            }

            private sealed class DoorRowDraft
            {
                public int RowGroup;
                public bool IsUniformControl;
                public readonly List<ResolvedMechanical> Items = new List<ResolvedMechanical>();
                public double RowHeightMm;
                public double CenterYMm;
            }

            private sealed class FramePaperMetrics
            {
                public double OriginXPaper;
                public double OriginYPaper;
                public double WidthPaper;
                public double HeightPaper;
                public double SheetWidthPaper;
                public double SheetHeightPaper;
                public bool HasVerifiedBounds;
            }

            private sealed class ResolvedDoorMacro
            {
                public string Path;
                public string Directory;
                public string Sha256;
                public double WidthMm;
                public double HeightMm;
                public bool IsVectorFallback;
            }

            private sealed class SchematicDevicePlan
            {
                public OperatorDoorDeviceSpec Spec;
                public string DeviceTag;
                public string ShortTag;
                public string Description;
                public string ArticleVariant;
                public int ColumnCount;
                public int RequiredTerminals;
                public string[] Terminals;
                public bool HasEarthColumn;
                public bool HasSupplyBreaker;
                public bool HasLowerTerminals;
                public string PositiveNet;
                public string ZeroNet;
                public string EarthNet;
                public string DiNet;
                public string SecondDiNet;
                public string LampTopNet;
                public string[] ContactPins;
                public string[] SecondContactPins;
                public string[] LampPins;
                public string[] SupplyPins;
                public string EarthPin;
                public string[] TierNets;
                public string[] TierLabels;
                public string[] TierPins;
                public string[] TierCommonPins;
                public string CommonPin;
                public bool IsAcSupply;
                public bool Is24VdcSupply;
                public string SupplyVoltageLabel;
            }

            private sealed class SchematicPagePlan
            {
                public int PageIndex;
                public int PageNumber;
                public int TotalColumns;
                public bool HasBreaker;
                public bool HasLowerTerminals;
                public readonly List<SchematicDevicePlan> Devices = new List<SchematicDevicePlan>();
            }

            private sealed class DoorCableState
            {
                public bool MainCablePlaced;
                public bool MainStripPlaced;
                public int NextCoreNumber = 1;
                public bool PeCoreUsed;

                public string NextCoreId(bool isPe)
                {
                    if (isPe && !PeCoreUsed)
                    {
                        PeCoreUsed = true;
                        return "GNYE";
                    }
                    string id = NextCoreNumber.ToString(CultureInfo.InvariantCulture);
                    NextCoreNumber++;
                    return id;
                }
            }

            private sealed class DoorCableCrossing
            {
                public PointD Location;
                public string CoreId;

                public DoorCableCrossing(PointD location, string coreId)
                {
                    Location = location;
                    CoreId = coreId;
                }
            }

            private static bool IsFinite(double value)
            {
                return !Double.IsNaN(value) && !Double.IsInfinity(value);
            }

            private static bool IsFinitePoint(PointD pt)
            {
                return IsFinite(pt.X) && IsFinite(pt.Y);
            }

            private static void RequirePositiveFinite(double value, string paramName)
            {
                if (!IsFinite(value) || value <= 0.0)
                    throw new ArgumentOutOfRangeException(paramName, paramName + " must be finite and positive.");
            }

            private static void RequireNonNegativeFinite(double value, string paramName)
            {
                if (!IsFinite(value) || value < 0.0)
                    throw new ArgumentOutOfRangeException(paramName, paramName + " must be finite and non-negative.");
            }

            private static bool IsCommonPlant(string plant)
            {
                if (String.IsNullOrWhiteSpace(plant)) return false;
                string cleaned = plant.Trim().TrimStart('=');
                return String.Equals(cleaned, "COMMON", StringComparison.OrdinalIgnoreCase);
            }

            private static string ExtractShortTag(string deviceTag)
            {
                if (String.IsNullOrWhiteSpace(deviceTag)) return "";
                string trimmed = deviceTag.Trim();
                int dash = trimmed.LastIndexOf('-');
                string afterDash = dash >= 0 ? trimmed.Substring(dash + 1) : trimmed;
                int colon = afterDash.IndexOf(':');
                return colon >= 0 ? afterDash.Substring(0, colon) : afterDash;
            }

            private static bool IsUniformControlKind(OperatorDeviceKind kind)
            {
                return kind == OperatorDeviceKind.PushButtonNO ||
                    kind == OperatorDeviceKind.PushButtonNC ||
                    kind == OperatorDeviceKind.IlluminatedButton ||
                    kind == OperatorDeviceKind.SelectorSwitch ||
                    kind == OperatorDeviceKind.EmergencyStop ||
                    kind == OperatorDeviceKind.PilotLamp;
            }

            private static int DefaultRowGroup(OperatorDeviceKind kind)
            {
                switch (kind)
                {
                    case OperatorDeviceKind.HmiPanel:
                    case OperatorDeviceKind.PanelMeter:
                    case OperatorDeviceKind.StackLight:
                        return 0;
                    case OperatorDeviceKind.PilotLamp:
                    case OperatorDeviceKind.SelectorSwitch:
                    case OperatorDeviceKind.EmergencyStop:
                        return 1;
                    case OperatorDeviceKind.PushButtonNO:
                    case OperatorDeviceKind.PushButtonNC:
                    case OperatorDeviceKind.IlluminatedButton:
                        return 2;
                    default:
                        throw new ArgumentOutOfRangeException("Kind");
                }
            }

            private static string DefaultDescriptionForKind(OperatorDeviceKind kind, string shortTag)
            {
                switch (kind)
                {
                    case OperatorDeviceKind.HmiPanel: return "人机界面 HMI";
                    case OperatorDeviceKind.PanelMeter: return "盘装仪表";
                    case OperatorDeviceKind.StackLight: return "多层信号灯";
                    case OperatorDeviceKind.PushButtonNO: return "常开按钮";
                    case OperatorDeviceKind.PushButtonNC: return "常闭按钮";
                    case OperatorDeviceKind.IlluminatedButton: return "带灯按钮";
                    case OperatorDeviceKind.SelectorSwitch: return "选择开关";
                    case OperatorDeviceKind.EmergencyStop: return "急停按钮";
                    case OperatorDeviceKind.PilotLamp: return "指示灯";
                    default: return shortTag;
                }
            }

            private static string FormatCutoutCallout(DoorCutoutShape shape, double widthMm, double heightMm)
            {
                switch (shape)
                {
                    case DoorCutoutShape.Rectangular:
                        return String.Format(CultureInfo.InvariantCulture, "开孔 {0:0.##}×{1:0.##} mm", widthMm, heightMm);
                    case DoorCutoutShape.Circular:
                        return String.Format(CultureInfo.InvariantCulture, "开孔 Ø{0:0.##} mm", widthMm);
                    case DoorCutoutShape.None:
                        return "免开孔";
                    default:
                        throw new ArgumentOutOfRangeException("shape");
                }
            }

            private static ResolvedMechanical ResolveMechanicalDevice(OperatorDoorDeviceSpec spec, int inputIndex)
            {
                if (spec == null)
                    throw new ArgumentException("Device entry at index " + inputIndex.ToString(CultureInfo.InvariantCulture) + " cannot be null.", "config");
                if (String.IsNullOrWhiteSpace(spec.DeviceTag))
                    throw new ArgumentException("Every operator/door device must specify a non-empty DeviceTag.", "config");
                if (!Enum.IsDefined(typeof(OperatorDeviceKind), spec.Kind))
                    throw new ArgumentOutOfRangeException("Kind", "Unsupported OperatorDeviceKind on device " + spec.DeviceTag + ".");
                var shape = spec.CutoutShape;
                if (!Enum.IsDefined(typeof(DoorCutoutShape), shape))
                    throw new ArgumentOutOfRangeException("CutoutShape", "Unsupported DoorCutoutShape on device " + spec.DeviceTag + ".");
                if (spec.RowGroup < -1)
                    throw new ArgumentOutOfRangeException("RowGroup", "RowGroup must be -1 (auto) or non-negative on device " + spec.DeviceTag + ".");

                RequireNonNegativeFinite(spec.FaceWidthMm, "FaceWidthMm");
                RequireNonNegativeFinite(spec.FaceHeightMm, "FaceHeightMm");
                RequireNonNegativeFinite(spec.CutoutWidthMm, "CutoutWidthMm");
                RequireNonNegativeFinite(spec.CutoutHeightMm, "CutoutHeightMm");

                double defaultFaceW, defaultFaceH, defaultCutW, defaultCutH, bezelPad;
                switch (spec.Kind)
                {
                    case OperatorDeviceKind.HmiPanel:
                        defaultFaceW = 214.0;
                        defaultFaceH = 158.0;
                        defaultCutW = 204.0;
                        defaultCutH = 148.0;
                        bezelPad = 10.0;
                        break;
                    case OperatorDeviceKind.PanelMeter:
                        defaultFaceW = 96.0;
                        defaultFaceH = 96.0;
                        defaultCutW = 92.0;
                        defaultCutH = 92.0;
                        bezelPad = 4.0;
                        break;
                    case OperatorDeviceKind.StackLight:
                        defaultFaceW = 70.0;
                        defaultFaceH = 70.0;
                        defaultCutW = 22.5;
                        defaultCutH = 22.5;
                        bezelPad = 16.0;
                        break;
                    case OperatorDeviceKind.EmergencyStop:
                        defaultFaceW = 40.0;
                        defaultFaceH = 40.0;
                        defaultCutW = 22.5;
                        defaultCutH = 22.5;
                        bezelPad = 17.5;
                        break;
                    default:
                        defaultFaceW = 30.0;
                        defaultFaceH = 30.0;
                        defaultCutW = 22.5;
                        defaultCutH = 22.5;
                        bezelPad = 7.5;
                        break;
                }

                double cutW = 0.0;
                double cutH = 0.0;
                if (shape == DoorCutoutShape.Circular)
                {
                    cutW = spec.CutoutWidthMm > 0.0 ? spec.CutoutWidthMm : defaultCutW;
                    cutH = cutW;
                }
                else if (shape == DoorCutoutShape.Rectangular)
                {
                    if (spec.CutoutWidthMm > 0.0)
                        cutW = spec.CutoutWidthMm;
                    else if (spec.FaceWidthMm > bezelPad)
                        cutW = spec.FaceWidthMm - bezelPad;
                    else
                        cutW = defaultCutW;

                    if (spec.CutoutHeightMm > 0.0)
                        cutH = spec.CutoutHeightMm;
                    else if (spec.FaceHeightMm > bezelPad)
                        cutH = spec.FaceHeightMm - bezelPad;
                    else
                        cutH = defaultCutH;
                }

                double faceW;
                double faceH;
                if (spec.FaceWidthMm > 0.0)
                {
                    faceW = spec.FaceWidthMm;
                }
                else
                {
                    faceW = shape == DoorCutoutShape.None
                        ? defaultFaceW
                        : Math.Max(defaultFaceW, cutW + bezelPad);
                }

                if (spec.FaceHeightMm > 0.0)
                {
                    faceH = spec.FaceHeightMm;
                }
                else
                {
                    faceH = shape == DoorCutoutShape.None
                        ? defaultFaceH
                        : Math.Max(defaultFaceH, cutH + bezelPad);
                }

                if (shape != DoorCutoutShape.None)
                {
                    if (cutW > faceW + GeometryEps)
                        throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                            "Device {0} cutout width ({1:0.##} mm) exceeds faceplate width ({2:0.##} mm).",
                            spec.DeviceTag, cutW, faceW));
                    if (cutH > faceH + GeometryEps)
                        throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                            "Device {0} cutout height ({1:0.##} mm) exceeds faceplate height ({2:0.##} mm).",
                            spec.DeviceTag, cutH, faceH));
                }

                string trimmedTag = spec.DeviceTag.Trim();
                int rowGroup = spec.RowGroup >= 0 ? spec.RowGroup : DefaultRowGroup(spec.Kind);
                return new ResolvedMechanical
                {
                    InputIndex = inputIndex,
                    Spec = spec,
                    DeviceTag = trimmedTag,
                    ShortTag = ExtractShortTag(trimmedTag),
                    RowGroup = rowGroup,
                    CutoutShape = shape,
                    CutoutWidthMm = cutW,
                    CutoutHeightMm = cutH,
                    FaceWidthMm = faceW,
                    FaceHeightMm = faceH,
                    IsUniformControl = IsUniformControlKind(spec.Kind)
                };
            }

            private static bool IsAcSupplySpec(OperatorDoorDeviceSpec spec)
            {
                if (spec == null) return false;
                string kind = (spec.SupplyKind ?? "").Trim();
                if (kind.StartsWith("AC", StringComparison.OrdinalIgnoreCase)) return true;
                if (kind.StartsWith("DC", StringComparison.OrdinalIgnoreCase)) return false;
                string voltage = (spec.SupplyVoltage ?? "").Trim();
                if (voltage.Length > 0)
                {
                    if (voltage.IndexOf("AC", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    if (voltage.IndexOf("DC", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                    if (voltage.IndexOf("230", StringComparison.Ordinal) >= 0 ||
                        voltage.IndexOf("220", StringComparison.Ordinal) >= 0 ||
                        voltage.IndexOf("110", StringComparison.Ordinal) >= 0 ||
                        voltage.IndexOf("120", StringComparison.Ordinal) >= 0 ||
                        voltage.IndexOf("380", StringComparison.Ordinal) >= 0 ||
                        voltage.IndexOf("400", StringComparison.Ordinal) >= 0)
                        return true;
                }
                string pos = (spec.PositiveNet ?? "").Trim();
                string zero = (spec.ZeroNet ?? "").Trim();
                if (pos.Length > 0 && (AcNetRegex.IsMatch(pos) || pos.IndexOf("AC", StringComparison.OrdinalIgnoreCase) >= 0))
                    return true;
                if (zero.Length > 0 && AcNeutralNetRegex.IsMatch(zero))
                    return true;
                return false;
            }

            private static bool Is24VdcSupplySpec(OperatorDoorDeviceSpec spec, bool isAc, string positiveNet)
            {
                if (isAc) return false;
                string voltage = spec != null ? (spec.SupplyVoltage ?? "").Trim() : "";
                if (voltage.Length > 0)
                    return voltage.IndexOf("24", StringComparison.Ordinal) >= 0;
                string pos = (positiveNet ?? "").Trim();
                if (pos.Length == 0) return true;
                return pos.IndexOf("24", StringComparison.Ordinal) >= 0;
            }

            private static string FormatBreakerOutputWireLabel(SchematicDevicePlan dev)
            {
                if (dev.Is24VdcSupply)
                    return dev.ShortTag + "+24V";
                if (!String.IsNullOrWhiteSpace(dev.SupplyVoltageLabel))
                    return dev.ShortTag + "_" + dev.SupplyVoltageLabel.Replace(" ", "");
                return dev.IsAcSupply ? dev.ShortTag + "_L" : dev.ShortTag + "_PWR";
            }

            private static string FormatBreakerOutputWireColor(SchematicDevicePlan dev)
            {
                return dev.Is24VdcSupply ? "BU" : null;
            }

            private static double ComputeSafeBottomPaper(FramePaperMetrics metrics)
            {
                double fallback = metrics.SheetHeightPaper >= 260.0 ? 55.0 : metrics.OriginYPaper + 10.0;
                if (metrics.HasVerifiedBounds)
                    return Math.Max(metrics.OriginYPaper + 10.0, fallback);
                double innerBottom = metrics.SheetHeightPaper >= 260.0
                    ? Math.Max(metrics.OriginYPaper, 42.0)
                    : metrics.OriginYPaper;
                return Math.Max(innerBottom + 13.0, fallback);
            }

            private static void ComputeDoorVerticalEnvelope(
                FramePaperMetrics metrics,
                out double safeBottomPaper,
                out double minDoorBottomPaper,
                out double maxDoorTopPaper,
                out double availPaperH)
            {
                double frameTopPaper = metrics.OriginYPaper + metrics.HeightPaper;
                safeBottomPaper = ComputeSafeBottomPaper(metrics);
                minDoorBottomPaper = safeBottomPaper + 4.0;
                maxDoorTopPaper = frameTopPaper - 22.0;
                availPaperH = Math.Max(40.0, maxDoorTopPaper - minDoorBottomPaper);
            }

            private static FramePaperMetrics DefaultFramePaperMetrics()
            {
                return new FramePaperMetrics
                {
                    OriginXPaper = 16.0,
                    OriginYPaper = 38.0,
                    WidthPaper = 388.0,
                    HeightPaper = 247.0,
                    SheetWidthPaper = 420.0,
                    SheetHeightPaper = 297.0,
                    HasVerifiedBounds = false
                };
            }

            private static FramePaperMetrics MeasureProjectFrameMetrics(Project project)
            {
                if (project != null && project.Pages != null)
                {
                    Page sample = project.Pages.FirstOrDefault(p =>
                        p != null && p.IsValid && p.PageType == DocumentTypeManager.DocumentType.PanelLayout);
                    if (sample == null)
                        sample = project.Pages.FirstOrDefault(p => p != null && p.IsValid);
                    if (sample != null)
                        return MeasureFramePaperArea(sample);
                }
                return DefaultFramePaperMetrics();
            }

            private static PanelScaleLayout SelectDoorScale(
                double doorWidthMm,
                double doorHeightMm,
                double frameWidthMm,
                double frameHeightMm,
                double availPaperHeightOverride = 0.0)
            {
                double legendReserve;
                double leftLabel;
                double margin;
                if (frameWidthMm >= 340.0)
                {
                    legendReserve = 162.0;
                    leftLabel = 20.0;
                    margin = 8.0;
                }
                else
                {
                    legendReserve = Math.Min(110.0, frameWidthMm * 0.42);
                    leftLabel = Math.Min(16.0, frameWidthMm * 0.06);
                    margin = Math.Min(8.0, Math.Min(frameWidthMm, frameHeightMm) * 0.05);
                }
                double bottomReservePaper = frameHeightMm >= 220.0 ? 21.0 : 10.0;
                double availPaperH = availPaperHeightOverride > 0.0
                    ? availPaperHeightOverride
                    : Math.Max(40.0, frameHeightMm - 22.0 - bottomReservePaper);
                double effectiveFrameHeight = availPaperH + 2.0 * margin;
                return SelectOptimalPanelScale(
                    doorWidthMm,
                    doorHeightMm,
                    frameWidthMm,
                    effectiveFrameHeight,
                    legendReserve,
                    leftLabel,
                    margin);
            }

            internal static DoorLayoutPlan PlanDoorLayout(
                OperatorDoorConfig config,
                double frameWidthMm,
                double frameHeightMm)
            {
                return PlanDoorLayoutCore(config, frameWidthMm, frameHeightMm, 0.0);
            }

            private static DoorLayoutPlan PlanDoorLayoutWithMetrics(
                OperatorDoorConfig config,
                FramePaperMetrics metrics)
            {
                double safeBottom, minDoorBottom, maxDoorTop, availPaperH;
                ComputeDoorVerticalEnvelope(metrics, out safeBottom, out minDoorBottom, out maxDoorTop, out availPaperH);
                return PlanDoorLayoutCore(config, metrics.WidthPaper, metrics.HeightPaper, availPaperH);
            }

            private static DoorLayoutPlan PlanDoorLayoutCore(
                OperatorDoorConfig config,
                double frameWidthMm,
                double frameHeightMm,
                double availPaperHeightOverride)
            {
                RequirePositiveFinite(config.DoorWidthMm, "DoorWidthMm");
                RequirePositiveFinite(config.DoorHeightMm, "DoorHeightMm");
                RequireNonNegativeFinite(config.DoorMarginMm, "DoorMarginMm");
                RequirePositiveFinite(config.HorizontalPitchMm, "HorizontalPitchMm");
                RequirePositiveFinite(config.VerticalPitchMm, "VerticalPitchMm");
                RequirePositiveFinite(frameWidthMm, "frameWidthMm");
                RequirePositiveFinite(frameHeightMm, "frameHeightMm");

                double usableW = config.DoorWidthMm - 2.0 * config.DoorMarginMm;
                double usableH = config.DoorHeightMm - 2.0 * config.DoorMarginMm;
                if (usableW <= 0.0 || usableH <= 0.0)
                    throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                        "Door margins ({0:0.##} mm) leave no usable interior inside {1:0.##}x{2:0.##} mm.",
                        config.DoorMarginMm, config.DoorWidthMm, config.DoorHeightMm));

                if (config.Devices == null || config.Devices.Length == 0)
                    throw new ArgumentException("Supply at least one operator/door device.", "config");

                var resolved = new List<ResolvedMechanical>(config.Devices.Length);
                var seenTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < config.Devices.Length; i++)
                {
                    var item = ResolveMechanicalDevice(config.Devices[i], i);
                    if (!seenTags.Add(item.DeviceTag))
                        throw new ArgumentException("Duplicate DeviceTag in OperatorDoorConfig: " + item.DeviceTag + ".", "config");
                    if (item.FaceWidthMm > usableW + GeometryEps || item.FaceHeightMm > usableH + GeometryEps)
                        throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                            "Device {0} ({1:0.##}x{2:0.##} mm) exceeds usable door area ({3:0.##}x{4:0.##} mm after {5:0.##} mm margins).",
                            item.DeviceTag, item.FaceWidthMm, item.FaceHeightMm, usableW, usableH, config.DoorMarginMm));
                    resolved.Add(item);
                }

                var scaleFit = SelectDoorScale(
                    config.DoorWidthMm, config.DoorHeightMm, frameWidthMm, frameHeightMm, availPaperHeightOverride);

                // Stage 1: Group by RowGroup ascending and pack into aligned horizontal rows (auto-wrapping only on width overflow).
                var rowDrafts = new List<DoorRowDraft>();
                double largeItemGap = Math.Max(20.0, config.HorizontalPitchMm * 0.5);
                var grouped = resolved
                    .GroupBy(item => item.RowGroup)
                    .OrderBy(g => g.Key)
                    .ToArray();

                for (int gIdx = 0; gIdx < grouped.Length; gIdx++)
                {
                    var members = grouped[gIdx].OrderBy(item => item.InputIndex).ToArray();
                    bool uniformRow = members.All(item => item.IsUniformControl);
                    if (uniformRow && members.Length > 1)
                    {
                        for (int m = 0; m < members.Length - 1; m++)
                        {
                            double minNonOverlap = (members[m].FaceWidthMm + members[m + 1].FaceWidthMm) / 2.0 + 0.5;
                            if (config.HorizontalPitchMm < minNonOverlap - GeometryEps)
                                throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                                    "HorizontalPitchMm ({0:0.##} mm) is too small to place {1} ({2:0.##} mm) beside {3} ({4:0.##} mm) without collision.",
                                    config.HorizontalPitchMm, members[m].DeviceTag, members[m].FaceWidthMm,
                                    members[m + 1].DeviceTag, members[m + 1].FaceWidthMm));
                        }
                    }

                    var current = new DoorRowDraft { RowGroup = grouped[gIdx].Key, IsUniformControl = uniformRow };
                    for (int m = 0; m < members.Length; m++)
                    {
                        var candidate = members[m];
                        if (current.Items.Count > 0)
                        {
                            double projectedSpan = MeasureRowSpan(current.Items, candidate, uniformRow, config.HorizontalPitchMm, largeItemGap);
                            if (projectedSpan > usableW + GeometryEps)
                            {
                                current.RowHeightMm = current.Items.Max(x => x.FaceHeightMm);
                                rowDrafts.Add(current);
                                current = new DoorRowDraft { RowGroup = grouped[gIdx].Key, IsUniformControl = uniformRow };
                            }
                        }
                        current.Items.Add(candidate);
                    }
                    if (current.Items.Count > 0)
                    {
                        current.RowHeightMm = current.Items.Max(x => x.FaceHeightMm);
                        rowDrafts.Add(current);
                    }
                }

                // Stage 2: Vertical ergonomics & gap resolution inside [DoorMarginMm, DoorHeightMm - DoorMarginMm].
                var edgeGaps = new double[Math.Max(0, rowDrafts.Count - 1)];
                bool scaleAwareDoorGaps = config.DoorHeightMm > 1000.0 || scaleFit.Scale >= 8;
                double totalHeight = ComputeVerticalStack(
                    rowDrafts, config.VerticalPitchMm, false, edgeGaps, scaleAwareDoorGaps ? scaleFit.Scale : 0);
                if (totalHeight > usableH + GeometryEps && scaleAwareDoorGaps)
                {
                    totalHeight = ComputeVerticalStack(rowDrafts, config.VerticalPitchMm, false, edgeGaps, 0);
                }
                if (totalHeight > usableH + GeometryEps)
                {
                    totalHeight = ComputeVerticalStack(rowDrafts, config.VerticalPitchMm, true, edgeGaps, 0);
                }
                if (totalHeight > usableH + GeometryEps)
                {
                    throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                        "Cabinet door height ({0:0.##} mm, usable {1:0.##} mm) is too small for {2} rows requiring {3:0.##} mm.",
                        config.DoorHeightMm, usableH, rowDrafts.Count, totalHeight));
                }

                double usableTop = config.DoorHeightMm - config.DoorMarginMm;
                double usableBottom = config.DoorMarginMm;
                double cursorTop;
                if (config.DoorHeightMm >= 1400.0)
                {
                    // Tall floor-standing doors: start controls at ergonomic operator height (~0.82 * doorH),
                    // clamped so all rows fit strictly inside [doorMargin, doorHeight - doorMargin].
                    double ergonomicTop = config.DoorHeightMm * 0.82;
                    double minTop = usableBottom + totalHeight;
                    cursorTop = Math.Max(minTop, Math.Min(usableTop, ergonomicTop));
                }
                else
                {
                    double slack = Math.Max(0.0, usableH - totalHeight);
                    double topOffset = Math.Min(slack * 0.30, 85.0);
                    cursorTop = usableTop - topOffset;
                }

                var plannedCutouts = new List<PlannedDoorCutout>(resolved.Count);
                int nextLegendNumber = 1;

                for (int r = 0; r < rowDrafts.Count; r++)
                {
                    var row = rowDrafts[r];
                    row.CenterYMm = cursorTop - row.RowHeightMm / 2.0;

                    var xs = ComputeRowCenterXs(row, config.DoorWidthMm, config.HorizontalPitchMm, largeItemGap);
                    for (int k = 0; k < row.Items.Count; k++)
                    {
                        var item = row.Items[k];
                        plannedCutouts.Add(new PlannedDoorCutout
                        {
                            DeviceTag = item.DeviceTag,
                            ShortTag = item.ShortTag,
                            Kind = item.Spec.Kind,
                            CenterXMm = xs[k],
                            CenterYMm = row.CenterYMm,
                            FaceWidthMm = item.FaceWidthMm,
                            FaceHeightMm = item.FaceHeightMm,
                            CutoutShape = item.CutoutShape,
                            CutoutWidthMm = item.CutoutWidthMm,
                            CutoutHeightMm = item.CutoutHeightMm,
                            LegendNumber = nextLegendNumber++,
                            CutoutCallout = FormatCutoutCallout(item.CutoutShape, item.CutoutWidthMm, item.CutoutHeightMm)
                        });
                    }

                    cursorTop -= row.RowHeightMm;
                    if (r < edgeGaps.Length) cursorTop -= edgeGaps[r];
                }

                // Stage 3: Strict post-layout audit — zero bounding-box collisions and strict margin containment.
                VerifyDoorPlanGeometry(config, plannedCutouts);

                return new DoorLayoutPlan
                {
                    DoorWidthMm = config.DoorWidthMm,
                    DoorHeightMm = config.DoorHeightMm,
                    Scale = scaleFit.Scale,
                    OriginX = scaleFit.OriginX,
                    OriginY = scaleFit.OriginY,
                    LegendX = scaleFit.LegendX,
                    LegendY = scaleFit.LegendY,
                    Cutouts = plannedCutouts.ToArray()
                };
            }

            private static double MeasureRowSpan(
                List<ResolvedMechanical> existing,
                ResolvedMechanical candidate,
                bool uniformRow,
                double horizontalPitchMm,
                double largeItemGap)
            {
                if (uniformRow)
                {
                    int totalCount = existing.Count + 1;
                    double firstHalf = existing[0].FaceWidthMm / 2.0;
                    double lastHalf = candidate.FaceWidthMm / 2.0;
                    return firstHalf + (totalCount - 1) * horizontalPitchMm + lastHalf;
                }
                double sum = candidate.FaceWidthMm;
                for (int i = 0; i < existing.Count; i++) sum += existing[i].FaceWidthMm;
                return sum + existing.Count * largeItemGap;
            }

            private static double ComputeVerticalStack(
                List<DoorRowDraft> rows,
                double verticalPitchMm,
                bool compactMode,
                double[] edgeGaps,
                int scaleForPaperClearance = 0)
            {
                if (rows.Count == 0) return 0.0;
                double scaleEdgeFloor = (!compactMode && scaleForPaperClearance > 0)
                    ? Math.Max(verticalPitchMm, 8.5 * scaleForPaperClearance)
                    : 0.0;
                double total = rows[0].RowHeightMm;
                for (int r = 0; r < rows.Count - 1; r++)
                {
                    var upper = rows[r];
                    var lower = rows[r + 1];
                    double halfSum = (upper.RowHeightMm + lower.RowHeightMm) / 2.0;
                    double edgeGap;
                    if (upper.IsUniformControl && lower.IsUniformControl)
                    {
                        double minCenter = halfSum + 4.0;
                        if (verticalPitchMm < halfSum + 0.5 - GeometryEps)
                            throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                                "VerticalPitchMm ({0:0.##} mm) is too small to separate control rows ({1:0.##} mm and {2:0.##} mm) without collision.",
                                verticalPitchMm, upper.RowHeightMm, lower.RowHeightMm));
                        double targetCenter = Math.Max(verticalPitchMm, compactMode ? halfSum + 2.0 : minCenter);
                        edgeGap = targetCenter - halfSum;
                    }
                    else
                    {
                        edgeGap = compactMode
                            ? Math.Max(14.0, verticalPitchMm * 0.25)
                            : Math.Max(28.0, verticalPitchMm * 0.60);
                    }
                    if (scaleEdgeFloor > edgeGap)
                        edgeGap = scaleEdgeFloor;
                    edgeGaps[r] = edgeGap;
                    total += edgeGap + lower.RowHeightMm;
                }
                return total;
            }

            private static double[] ComputeRowCenterXs(
                DoorRowDraft row,
                double doorWidthMm,
                double horizontalPitchMm,
                double largeItemGap)
            {
                int n = row.Items.Count;
                var xs = new double[n];
                if (n == 1)
                {
                    xs[0] = doorWidthMm / 2.0;
                    return xs;
                }
                if (row.IsUniformControl)
                {
                    double firstHalf = row.Items[0].FaceWidthMm / 2.0;
                    double lastHalf = row.Items[n - 1].FaceWidthMm / 2.0;
                    double span = firstHalf + (n - 1) * horizontalPitchMm + lastHalf;
                    double leftEdge = (doorWidthMm - span) / 2.0;
                    double startX = leftEdge + firstHalf;
                    for (int i = 0; i < n; i++) xs[i] = startX + i * horizontalPitchMm;
                    return xs;
                }
                double totalWidth = (n - 1) * largeItemGap;
                for (int i = 0; i < n; i++) totalWidth += row.Items[i].FaceWidthMm;
                double cursor = (doorWidthMm - totalWidth) / 2.0;
                for (int i = 0; i < n; i++)
                {
                    xs[i] = cursor + row.Items[i].FaceWidthMm / 2.0;
                    cursor += row.Items[i].FaceWidthMm + largeItemGap;
                }
                return xs;
            }

            private static void VerifyDoorPlanGeometry(OperatorDoorConfig config, List<PlannedDoorCutout> cutouts)
            {
                double minBoundX = config.DoorMarginMm;
                double maxBoundX = config.DoorWidthMm - config.DoorMarginMm;
                double minBoundY = config.DoorMarginMm;
                double maxBoundY = config.DoorHeightMm - config.DoorMarginMm;

                for (int i = 0; i < cutouts.Count; i++)
                {
                    var a = cutouts[i];
                    double aLeft = a.CenterXMm - a.FaceWidthMm / 2.0;
                    double aRight = a.CenterXMm + a.FaceWidthMm / 2.0;
                    double aBottom = a.CenterYMm - a.FaceHeightMm / 2.0;
                    double aTop = a.CenterYMm + a.FaceHeightMm / 2.0;

                    if (aLeft < minBoundX - GeometryEps || aRight > maxBoundX + GeometryEps ||
                        aBottom < minBoundY - GeometryEps || aTop > maxBoundY + GeometryEps)
                    {
                        throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                            "Device {0} faceplate [{1:0.##}..{2:0.##}, {3:0.##}..{4:0.##}] violates door margins [{5:0.##}..{6:0.##}, {7:0.##}..{8:0.##}].",
                            a.DeviceTag, aLeft, aRight, aBottom, aTop, minBoundX, maxBoundX, minBoundY, maxBoundY));
                    }

                    for (int j = i + 1; j < cutouts.Count; j++)
                    {
                        var b = cutouts[j];
                        double bLeft = b.CenterXMm - b.FaceWidthMm / 2.0;
                        double bRight = b.CenterXMm + b.FaceWidthMm / 2.0;
                        double bBottom = b.CenterYMm - b.FaceHeightMm / 2.0;
                        double bTop = b.CenterYMm + b.FaceHeightMm / 2.0;

                        bool overlapX = aRight > bLeft + GeometryEps && bRight > aLeft + GeometryEps;
                        bool overlapY = aTop > bBottom + GeometryEps && bTop > aBottom + GeometryEps;
                        if (overlapX && overlapY)
                        {
                            throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                                "Door faceplate collision detected between {0} and {1}.",
                                a.DeviceTag, b.DeviceTag));
                        }
                    }
                }
            }

            internal static OperatorDoorResult BuildDualOutput(Project project, OperatorDoorConfig config)
            {
                if (!project.IsValid)
                    throw new ArgumentException("Supply a valid open EPLAN project.", "project");
                if (config.Devices == null || config.Devices.Length == 0)
                    throw new ArgumentException("Supply at least one operator/door device.", "config");

                var result = new OperatorDoorResult();
                var projectMetrics = MeasureProjectFrameMetrics(project);
                if (!config.GenerateSchematic && !config.GenerateDoorLayout)
                {
                    // Still validate mechanical specs so caller gets immediate feedback on malformed device specs.
                    PlanDoorLayoutWithMetrics(config, projectMetrics);
                    return result;
                }

                string plant = CleanDesignation(config.Plant, "Plant");
                if (IsCommonPlant(plant))
                    throw new ArgumentException("Refusing to generate cabinet/door engineering pages under =COMMON.", "config");
                string cabinetLoc = CleanDesignation(config.CabinetLocation, "CabinetLocation");
                string doorLoc = String.IsNullOrWhiteSpace(config.DoorLocation)
                    ? cabinetLoc
                    : CleanDesignation(config.DoorLocation, "DoorLocation");

                // Pre-validate door geometry and unique tags before creating any pages in the project.
                if (config.GenerateDoorLayout)
                {
                    if (config.DoorLayoutPage <= 0)
                        throw new ArgumentOutOfRangeException("DoorLayoutPage", "DoorLayoutPage must be positive.");
                    PlanDoorLayoutWithMetrics(config, projectMetrics);
                }

                var createdMainByTag = new Dictionary<string, Function>(StringComparer.OrdinalIgnoreCase);

                if (config.GenerateSchematic)
                {
                    if (config.SchematicStartPage <= 0)
                        throw new ArgumentOutOfRangeException("SchematicStartPage", "SchematicStartPage must be positive.");
                    if (config.MaxSchematicColumnsPerPage < 1)
                        throw new ArgumentOutOfRangeException("MaxSchematicColumnsPerPage", "MaxSchematicColumnsPerPage must be at least 1.");
                    RequirePositiveFinite(config.GridMm, "GridMm");
                    RequireArea(config.SchematicBottomLeft, config.SchematicTopRight);

                    var schematicPagesPlan = PlanSchematicPages(config);
                    if (config.GenerateDoorLayout &&
                        schematicPagesPlan.Any(p => p.PageNumber == config.DoorLayoutPage))
                    {
                        throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                            "DoorLayoutPage /{0} collides with generated operator schematic pages /{1}..//{2}.",
                            config.DoorLayoutPage, config.SchematicStartPage,
                            schematicPagesPlan[schematicPagesPlan.Count - 1].PageNumber));
                    }

                    // Hydrate schematic articles before placing devices.
                    PreEnsureProjectArticles(project, config);

                    var pages = new List<Page>(schematicPagesPlan.Count);
                    var blocks = new List<CircuitBlockResult>(schematicPagesPlan.Count);
                    var strips = new List<TerminalStrip>();

                    int totalCableCores = 0;
                    for (int p = 0; p < schematicPagesPlan.Count; p++)
                    {
                        var sp = schematicPagesPlan[p];
                        for (int d = 0; d < sp.Devices.Count; d++)
                            totalCableCores += sp.Devices[d].RequiredTerminals;
                    }

                    var cableState = new DoorCableState();

                    for (int pIdx = 0; pIdx < schematicPagesPlan.Count; pIdx++)
                    {
                        var pagePlan = schematicPagesPlan[pIdx];
                        string title = ResolveSchematicPageTitle(config.SchematicTitlePrefix, pIdx, schematicPagesPlan.Count);
                        var page = CreatePage(
                            project,
                            plant,
                            cabinetLoc,
                            pagePlan.PageNumber.ToString(CultureInfo.InvariantCulture),
                            title,
                            DocumentTypeManager.DocumentType.Circuit,
                            config.Frame,
                            1.0);

                        TerminalStrip pageStrip;
                        var block = RenderSchematicPage(
                            page,
                            plant,
                            doorLoc,
                            config,
                            pagePlan,
                            totalCableCores,
                            cableState,
                            createdMainByTag,
                            out pageStrip);

                        pages.Add(page);
                        blocks.Add(block);
                        if (pageStrip != null) strips.Add(pageStrip);
                    }

                    result.SchematicPages = pages.ToArray();
                    result.Blocks = blocks.ToArray();
                    result.TerminalStrips = strips.ToArray();
                }

                if (config.GenerateDoorLayout)
                {
                    if (!config.GenerateSchematic)
                        PreEnsureProjectArticles(project, config);

                    Page doorPage;
                    DoorLayoutPlan renderedPlan;
                    Function[] placements;
                    RenderDoorLayoutPage(
                        project,
                        plant,
                        doorLoc,
                        config,
                        createdMainByTag,
                        out doorPage,
                        out renderedPlan,
                        out placements);

                    result.DoorPage = doorPage;
                    result.DoorPlan = renderedPlan;
                    result.DoorPlacements = placements;
                }

                return result;
            }

            private static string CleanDesignation(string raw, string paramName)
            {
                if (String.IsNullOrWhiteSpace(raw))
                    throw new ArgumentException("Supply a non-empty " + paramName + ".", paramName);
                string cleaned = raw.Trim().TrimStart('=', '+');
                if (cleaned.Length == 0)
                    throw new ArgumentException("Supply a non-empty " + paramName + ".", paramName);
                return cleaned;
            }

            private static string ResolveSchematicPageTitle(string prefix, int pageIndex, int totalPages)
            {
                string baseTitle = String.IsNullOrWhiteSpace(prefix) ? "柜门操作与显示回路" : prefix.Trim();
                if (totalPages <= 1) return baseTitle;
                return String.Format(CultureInfo.InvariantCulture, "{0} ({1}/{2})", baseTitle, pageIndex + 1, totalPages);
            }

            private static void PreEnsureProjectArticles(Project project, OperatorDoorConfig config)
            {
                EplanProjectCli.SafeProjectArticles(project);
                if (config.Devices != null)
                {
                    for (int i = 0; i < config.Devices.Length; i++)
                    {
                        var dev = config.Devices[i];
                        if (dev == null) continue;
                        string variant = String.IsNullOrWhiteSpace(dev.ArticleVariant) ? "1" : dev.ArticleVariant.Trim();
                        if (!String.IsNullOrWhiteSpace(dev.PartNumber))
                            EplanProjectCli.GetOrCreateProjectArticle(project, dev.PartNumber.Trim(), variant);
                        if (!String.IsNullOrWhiteSpace(dev.SupplyBreakerPart))
                            EplanProjectCli.GetOrCreateProjectArticle(project, dev.SupplyBreakerPart.Trim(), "1");
                    }
                }
                if (!String.IsNullOrWhiteSpace(config.FeedTerminalPart))
                    EplanProjectCli.GetOrCreateProjectArticle(project, config.FeedTerminalPart.Trim(), "1");
                if (!String.IsNullOrWhiteSpace(config.EarthTerminalPart))
                    EplanProjectCli.GetOrCreateProjectArticle(project, config.EarthTerminalPart.Trim(), "1");
                if (!String.IsNullOrWhiteSpace(config.DoorCablePartNumber))
                    EplanProjectCli.GetOrCreateProjectArticle(project, config.DoorCablePartNumber.Trim(), "1");
            }

            private static string[] ResolvePinPair(string[] supplied, string firstDefault, string secondDefault, string label, string deviceTag)
            {
                string[] pins = (supplied == null || supplied.Length == 0)
                    ? new[] { firstDefault, secondDefault }
                    : supplied;
                if (pins.Length != 2 || String.IsNullOrWhiteSpace(pins[0]) || String.IsNullOrWhiteSpace(pins[1]))
                    throw new ArgumentException("Device " + deviceTag + " requires two non-empty " + label + ".");
                string a = pins[0].Trim();
                string b = pins[1].Trim();
                if (String.Equals(a, b, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Device " + deviceTag + " has duplicate " + label + ": " + a + ".");
                return new[] { a, b };
            }

            private static List<SchematicPagePlan> PlanSchematicPages(OperatorDoorConfig config)
            {
                var devicePlans = new List<SchematicDevicePlan>(config.Devices.Length);
                var seenDeviceTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seenBreakerTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var usedTerminals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // First pass: validate tags, breakers, electrical nets, and collect all explicit terminal designations.
                for (int i = 0; i < config.Devices.Length; i++)
                {
                    var spec = config.Devices[i];
                    if (spec == null)
                        throw new ArgumentException("Device entry at index " + i.ToString(CultureInfo.InvariantCulture) + " cannot be null.", "config");
                    if (String.IsNullOrWhiteSpace(spec.DeviceTag))
                        throw new ArgumentException("Every operator/door device requires a non-empty DeviceTag.", "config");
                    if (!Enum.IsDefined(typeof(OperatorDeviceKind), spec.Kind))
                        throw new ArgumentOutOfRangeException("Kind");

                    string tag = spec.DeviceTag.Trim();
                    if (!seenDeviceTags.Add(tag))
                        throw new ArgumentException("Duplicate DeviceTag in OperatorDoorConfig: " + tag + ".", "config");

                    if (!String.IsNullOrWhiteSpace(spec.SupplyBreakerTag))
                    {
                        string breakerTag = spec.SupplyBreakerTag.Trim();
                        if (!seenBreakerTags.Add(breakerTag))
                            throw new ArgumentException("Duplicate SupplyBreakerTag in OperatorDoorConfig: " + breakerTag + ".", "config");
                    }

                    if (spec.Terminals != null)
                    {
                        for (int t = 0; t < spec.Terminals.Length; t++)
                        {
                            string rawTerm = spec.Terminals[t];
                            if (String.IsNullOrWhiteSpace(rawTerm))
                                throw new ArgumentException("Device " + tag + " contains an empty terminal designation.", "config");
                            string cleanTerm = rawTerm.Trim();
                            if (cleanTerm.IndexOf(':') >= 0)
                                throw new ArgumentException("Device " + tag + " terminal '" + cleanTerm + "' must be a local designation without ':'.", "config");
                            if (!usedTerminals.Add(cleanTerm))
                                throw new ArgumentException("Duplicate transition terminal designation '" + cleanTerm + "' on strip " + (config.StripTag ?? "") + ".", "config");
                        }
                    }
                }

                foreach (string bTag in seenBreakerTags)
                {
                    if (seenDeviceTags.Contains(bTag))
                        throw new ArgumentException("SupplyBreakerTag collides with DeviceTag: " + bTag + ".", "config");
                }

                int nextAutoTerminal = 1;
                int nextAutoPeTerminal = 1;
                Func<bool, string> allocateTerminal = isPe =>
                {
                    if (isPe)
                    {
                        string peCandidate = nextAutoPeTerminal == 1 ? "PE" : "PE" + nextAutoPeTerminal.ToString(CultureInfo.InvariantCulture);
                        while (!usedTerminals.Add(peCandidate))
                        {
                            nextAutoPeTerminal++;
                            peCandidate = "PE" + nextAutoPeTerminal.ToString(CultureInfo.InvariantCulture);
                        }
                        nextAutoPeTerminal++;
                        return peCandidate;
                    }
                    string candidate = nextAutoTerminal.ToString(CultureInfo.InvariantCulture);
                    while (!usedTerminals.Add(candidate))
                    {
                        nextAutoTerminal++;
                        candidate = nextAutoTerminal.ToString(CultureInfo.InvariantCulture);
                    }
                    nextAutoTerminal++;
                    return candidate;
                };

                // Second pass: build validated per-device electrical plans.
                for (int i = 0; i < config.Devices.Length; i++)
                {
                    var spec = config.Devices[i];
                    string tag = spec.DeviceTag.Trim();
                    string shortTag = ExtractShortTag(tag);
                    string desc = String.IsNullOrWhiteSpace(spec.Description)
                        ? DefaultDescriptionForKind(spec.Kind, shortTag)
                        : spec.Description.Trim();
                    string variant = String.IsNullOrWhiteSpace(spec.ArticleVariant) ? "1" : spec.ArticleVariant.Trim();

                    bool isAc = IsAcSupplySpec(spec);
                    string supplyVoltageLabel = String.IsNullOrWhiteSpace(spec.SupplyVoltage)
                        ? ""
                        : spec.SupplyVoltage.Trim();
                    string defaultPosNet = isAc ? "L" : "24V";
                    string defaultZeroNet = isAc ? "N" : "0V";

                    var plan = new SchematicDevicePlan
                    {
                        Spec = spec,
                        DeviceTag = tag,
                        ShortTag = shortTag,
                        Description = desc,
                        ArticleVariant = variant,
                        IsAcSupply = isAc,
                        SupplyVoltageLabel = supplyVoltageLabel
                    };

                    switch (spec.Kind)
                    {
                        case OperatorDeviceKind.HmiPanel:
                        case OperatorDeviceKind.PanelMeter:
                        {
                            string pos = String.IsNullOrWhiteSpace(spec.PositiveNet) ? defaultPosNet : spec.PositiveNet.Trim();
                            string zero = String.IsNullOrWhiteSpace(spec.ZeroNet) ? defaultZeroNet : spec.ZeroNet.Trim();
                            if (String.Equals(pos, zero, StringComparison.OrdinalIgnoreCase))
                                throw new ArgumentException("Device " + tag + " PositiveNet and ZeroNet must be distinct.");
                            bool hasEarth = !String.IsNullOrWhiteSpace(spec.EarthNet);
                            string earth = hasEarth ? spec.EarthNet.Trim() : null;
                            if (hasEarth && (String.Equals(earth, pos, StringComparison.OrdinalIgnoreCase) ||
                                String.Equals(earth, zero, StringComparison.OrdinalIgnoreCase)))
                                throw new ArgumentException("Device " + tag + " EarthNet must differ from supply nets.");
                            var sPins = ResolvePinPair(spec.SupplyPins, isAc ? "L" : "L+", isAc ? "N" : "M", "SupplyPins", tag);
                            string ePin = String.IsNullOrWhiteSpace(spec.EarthPin) ? "PE" : spec.EarthPin.Trim();
                            if (hasEarth && (String.Equals(ePin, sPins[0], StringComparison.OrdinalIgnoreCase) ||
                                String.Equals(ePin, sPins[1], StringComparison.OrdinalIgnoreCase)))
                                throw new ArgumentException("Device " + tag + " EarthPin collides with SupplyPins.");

                            plan.PositiveNet = pos;
                            plan.ZeroNet = zero;
                            plan.EarthNet = earth;
                            plan.SupplyPins = sPins;
                            plan.EarthPin = ePin;
                            plan.Is24VdcSupply = Is24VdcSupplySpec(spec, isAc, pos);
                            plan.HasEarthColumn = hasEarth;
                            plan.HasSupplyBreaker = !String.IsNullOrWhiteSpace(spec.SupplyBreakerTag);
                            plan.HasLowerTerminals = false;
                            plan.ColumnCount = hasEarth ? 3 : 2;
                            plan.RequiredTerminals = plan.ColumnCount;
                            break;
                        }
                        case OperatorDeviceKind.StackLight:
                        {
                            if (spec.TierNets == null || spec.TierNets.Length == 0)
                                throw new ArgumentException("StackLight " + tag + " requires at least one entry in TierNets.");
                            var tierNets = new string[spec.TierNets.Length];
                            var tierSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            for (int t = 0; t < spec.TierNets.Length; t++)
                            {
                                if (String.IsNullOrWhiteSpace(spec.TierNets[t]))
                                    throw new ArgumentException("StackLight " + tag + " has an empty net in TierNets.");
                                tierNets[t] = spec.TierNets[t].Trim();
                                if (!tierSet.Add(tierNets[t]))
                                    throw new ArgumentException("StackLight " + tag + " has duplicate net in TierNets: " + tierNets[t] + ".");
                            }
                            string zero = String.IsNullOrWhiteSpace(spec.ZeroNet) ? defaultZeroNet : spec.ZeroNet.Trim();
                            if (tierSet.Contains(zero))
                                throw new ArgumentException("StackLight " + tag + " ZeroNet collides with TierNets.");

                            string[] tierLabels;
                            if (spec.TierLabels != null && spec.TierLabels.Length > 0)
                            {
                                if (spec.TierLabels.Length != tierNets.Length)
                                    throw new ArgumentException("StackLight " + tag + " TierLabels length must match TierNets length.");
                                tierLabels = spec.TierLabels.Select(x => String.IsNullOrWhiteSpace(x) ? "" : x.Trim()).ToArray();
                            }
                            else
                            {
                                tierLabels = Enumerable.Range(1, tierNets.Length)
                                    .Select(n => "T" + n.ToString(CultureInfo.InvariantCulture)).ToArray();
                            }

                            string[] tierPins;
                            if (spec.TierPins != null && spec.TierPins.Length > 0)
                            {
                                if (spec.TierPins.Length != tierNets.Length || spec.TierPins.Any(String.IsNullOrWhiteSpace))
                                    throw new ArgumentException("StackLight " + tag + " TierPins length must match TierNets length with non-empty pin names.");
                                tierPins = spec.TierPins.Select(p => p.Trim()).ToArray();
                            }
                            else
                            {
                                tierPins = Enumerable.Range(1, tierNets.Length)
                                    .Select(n => n.ToString(CultureInfo.InvariantCulture)).ToArray();
                            }

                            string commonPin = String.IsNullOrWhiteSpace(spec.CommonPin) ? "COM" : spec.CommonPin.Trim();
                            var allPins = tierPins.Concat(new[] { commonPin }).ToArray();
                            if (allPins.Distinct(StringComparer.OrdinalIgnoreCase).Count() != allPins.Length)
                                throw new ArgumentException("StackLight " + tag + " TierPins and CommonPin must be distinct.");

                            // Assign unique lower common pins (e.g. C1/C2/C3) across multi-tier stack light lamps
                            // sharing a single DeviceTag so EPLAN native check reports 0 duplicate connection point errors.
                            var tierCommonPins = new string[tierNets.Length];
                            if (tierNets.Length == 1)
                            {
                                tierCommonPins[0] = commonPin;
                            }
                            else
                            {
                                var usedPins = new HashSet<string>(tierPins, StringComparer.OrdinalIgnoreCase);
                                for (int t = 0; t < tierNets.Length; t++)
                                {
                                    int seq = t + 1;
                                    string candidate = commonPin + seq.ToString(CultureInfo.InvariantCulture);
                                    while (!usedPins.Add(candidate))
                                    {
                                        seq++;
                                        candidate = commonPin + "_" + seq.ToString(CultureInfo.InvariantCulture);
                                    }
                                    tierCommonPins[t] = candidate;
                                }
                            }

                            plan.TierNets = tierNets;
                            plan.TierLabels = tierLabels;
                            plan.TierPins = tierPins;
                            plan.TierCommonPins = tierCommonPins;
                            plan.CommonPin = commonPin;
                            plan.ZeroNet = zero;
                            plan.HasLowerTerminals = false;
                            plan.ColumnCount = tierNets.Length + 1;
                            plan.RequiredTerminals = plan.ColumnCount;
                            break;
                        }
                        case OperatorDeviceKind.PushButtonNO:
                        case OperatorDeviceKind.PushButtonNC:
                        {
                            bool nc = spec.Kind == OperatorDeviceKind.PushButtonNC;
                            string pos = String.IsNullOrWhiteSpace(spec.PositiveNet) ? defaultPosNet : spec.PositiveNet.Trim();
                            if (String.IsNullOrWhiteSpace(spec.DiNet))
                                throw new ArgumentException("Button " + tag + " requires a non-empty DiNet.");
                            string di = spec.DiNet.Trim();
                            if (String.Equals(pos, di, StringComparison.OrdinalIgnoreCase))
                                throw new ArgumentException("Button " + tag + " PositiveNet and DiNet must be distinct.");
                            plan.PositiveNet = pos;
                            plan.DiNet = di;
                            plan.Is24VdcSupply = Is24VdcSupplySpec(spec, isAc, pos);
                            plan.ContactPins = ResolvePinPair(spec.ContactPins, nc ? "21" : "13", nc ? "22" : "14", "ContactPins", tag);
                            plan.HasLowerTerminals = true;
                            plan.ColumnCount = 1;
                            plan.RequiredTerminals = 2;
                            break;
                        }
                        case OperatorDeviceKind.IlluminatedButton:
                        {
                            string pos = String.IsNullOrWhiteSpace(spec.PositiveNet) ? defaultPosNet : spec.PositiveNet.Trim();
                            string zero = String.IsNullOrWhiteSpace(spec.ZeroNet) ? defaultZeroNet : spec.ZeroNet.Trim();
                            if (String.IsNullOrWhiteSpace(spec.DiNet))
                                throw new ArgumentException("IlluminatedButton " + tag + " requires a non-empty DiNet.");
                            if (String.IsNullOrWhiteSpace(spec.LampDoNet))
                                throw new ArgumentException("IlluminatedButton " + tag + " requires a non-empty LampDoNet.");
                            string di = spec.DiNet.Trim();
                            string lampDo = spec.LampDoNet.Trim();
                            if (String.Equals(pos, di, StringComparison.OrdinalIgnoreCase))
                                throw new ArgumentException("IlluminatedButton " + tag + " PositiveNet and DiNet must be distinct.");
                            if (String.Equals(lampDo, zero, StringComparison.OrdinalIgnoreCase))
                                throw new ArgumentException("IlluminatedButton " + tag + " LampDoNet and ZeroNet must be distinct.");
                            var cPins = ResolvePinPair(spec.ContactPins, "13", "14", "ContactPins", tag);
                            var lPins = ResolvePinPair(spec.LampPins, "X1", "X2", "LampPins", tag);
                            if (cPins.Concat(lPins).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 4)
                                throw new ArgumentException("IlluminatedButton " + tag + " ContactPins and LampPins must be distinct.");

                            plan.PositiveNet = pos;
                            plan.ZeroNet = zero;
                            plan.DiNet = di;
                            plan.LampTopNet = lampDo;
                            plan.Is24VdcSupply = Is24VdcSupplySpec(spec, isAc, pos);
                            plan.ContactPins = cPins;
                            plan.LampPins = lPins;
                            plan.HasLowerTerminals = true;
                            plan.ColumnCount = 2;
                            plan.RequiredTerminals = 4;
                            break;
                        }
                        case OperatorDeviceKind.SelectorSwitch:
                        case OperatorDeviceKind.EmergencyStop:
                        {
                            bool isEstop = spec.Kind == OperatorDeviceKind.EmergencyStop;
                            string pos = String.IsNullOrWhiteSpace(spec.PositiveNet) ? defaultPosNet : spec.PositiveNet.Trim();
                            if (String.IsNullOrWhiteSpace(spec.DiNet))
                                throw new ArgumentException("Device " + tag + " requires a non-empty DiNet.");
                            string di1 = spec.DiNet.Trim();
                            if (String.Equals(pos, di1, StringComparison.OrdinalIgnoreCase))
                                throw new ArgumentException("Device " + tag + " PositiveNet and DiNet must be distinct.");
                            bool hasSecond = !String.IsNullOrWhiteSpace(spec.SecondDiNet);
                            string di2 = hasSecond ? spec.SecondDiNet.Trim() : null;
                            if (hasSecond && (String.Equals(pos, di2, StringComparison.OrdinalIgnoreCase) ||
                                String.Equals(di1, di2, StringComparison.OrdinalIgnoreCase)))
                                throw new ArgumentException("Device " + tag + " SecondDiNet must differ from PositiveNet and DiNet.");

                            var p1 = ResolvePinPair(spec.ContactPins, isEstop ? "11" : "13", isEstop ? "12" : "14", "ContactPins", tag);
                            string[] p2 = null;
                            if (hasSecond)
                            {
                                p2 = ResolvePinPair(spec.SecondContactPins, isEstop ? "21" : "23", isEstop ? "22" : "24", "SecondContactPins", tag);
                                if (p1.Concat(p2).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 4)
                                    throw new ArgumentException("Device " + tag + " ContactPins and SecondContactPins must be distinct.");
                            }

                            plan.PositiveNet = pos;
                            plan.DiNet = di1;
                            plan.SecondDiNet = di2;
                            plan.Is24VdcSupply = Is24VdcSupplySpec(spec, isAc, pos);
                            plan.ContactPins = p1;
                            plan.SecondContactPins = p2;
                            plan.HasLowerTerminals = true;
                            plan.ColumnCount = hasSecond ? 2 : 1;
                            plan.RequiredTerminals = hasSecond ? 4 : 2;
                            break;
                        }
                        case OperatorDeviceKind.PilotLamp:
                        {
                            string topNet = !String.IsNullOrWhiteSpace(spec.LampDoNet)
                                ? spec.LampDoNet.Trim()
                                : (!String.IsNullOrWhiteSpace(spec.PositiveNet) ? spec.PositiveNet.Trim() : null);
                            if (String.IsNullOrWhiteSpace(topNet))
                                throw new ArgumentException("PilotLamp " + tag + " requires LampDoNet or PositiveNet.");
                            string zero = String.IsNullOrWhiteSpace(spec.ZeroNet) ? defaultZeroNet : spec.ZeroNet.Trim();
                            if (String.Equals(topNet, zero, StringComparison.OrdinalIgnoreCase))
                                throw new ArgumentException("PilotLamp " + tag + " top net and ZeroNet must be distinct.");

                            plan.LampTopNet = topNet;
                            plan.ZeroNet = zero;
                            plan.Is24VdcSupply = Is24VdcSupplySpec(spec, isAc, topNet);
                            plan.LampPins = ResolvePinPair(spec.LampPins, "X1", "X2", "LampPins", tag);
                            plan.HasLowerTerminals = true;
                            plan.ColumnCount = 1;
                            plan.RequiredTerminals = 2;
                            break;
                        }
                    }

                    // Resolve terminal designations for this device.
                    if (spec.Terminals != null && spec.Terminals.Length > 0)
                    {
                        if (spec.Terminals.Length != plan.RequiredTerminals)
                            throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                                "Device {0} expects {1} transition terminals, but {2} were supplied.",
                                tag, plan.RequiredTerminals, spec.Terminals.Length));
                        plan.Terminals = spec.Terminals.Select(t => t.Trim()).ToArray();
                    }
                    else
                    {
                        var autoTerms = new string[plan.RequiredTerminals];
                        for (int t = 0; t < plan.RequiredTerminals; t++)
                        {
                            bool isPeTerm = plan.HasEarthColumn && t == 2;
                            autoTerms[t] = allocateTerminal(isPeTerm);
                        }
                        plan.Terminals = autoTerms;
                    }

                    devicePlans.Add(plan);
                }

                // Third pass: paginate into SchematicPagePlans without splitting any multi-column device.
                var pages = new List<SchematicPagePlan>();
                SchematicPagePlan active = null;
                int nextPageNum = config.SchematicStartPage;

                for (int i = 0; i < devicePlans.Count; i++)
                {
                    var dev = devicePlans[i];
                    if (active == null ||
                        (active.Devices.Count > 0 && active.TotalColumns + dev.ColumnCount > config.MaxSchematicColumnsPerPage))
                    {
                        active = new SchematicPagePlan
                        {
                            PageIndex = pages.Count,
                            PageNumber = nextPageNum++
                        };
                        pages.Add(active);
                    }
                    active.Devices.Add(dev);
                    active.TotalColumns += dev.ColumnCount;
                    if (dev.HasSupplyBreaker) active.HasBreaker = true;
                    if (dev.HasLowerTerminals) active.HasLowerTerminals = true;
                }

                return pages;
            }

            private static double SnapFloor(double value, double grid)
            {
                return Math.Floor(value / grid + 1e-9) * grid;
            }

            private static double SnapCeiling(double value, double grid)
            {
                return Math.Ceiling(value / grid - 1e-9) * grid;
            }

            private static void StripDuplicatePinLabels(Function fn)
            {
                if (fn == null || fn is Terminal) return;
                if (!fn.UseLocalPropertyPlacements) fn.SwitchLocalPropertyPlacements(true);
                foreach (var label in fn.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray())
                    label.Remove();
            }

            private static void AlignHorizontalToPin(Function fn, int pinIndex, double targetX)
            {
                if (fn == null || fn.Pins == null || pinIndex < 0 || pinIndex >= fn.Pins.Length)
                    return;
                double pinX = fn.Location.X + fn.Pins[pinIndex].Location.X;
                double dx = targetX - pinX;
                if (Math.Abs(dx) > 0.001)
                    fn.Location = new PointD(fn.Location.X + dx, fn.Location.Y);
                if (!(fn is Terminal))
                    StripDuplicatePinLabels(fn);
            }

            private static PointD PinWorldLocation(Function fn, int pinIndex)
            {
                if (fn == null || fn.Pins == null || pinIndex < 0 || pinIndex >= fn.Pins.Length)
                    return fn == null ? new PointD(0, 0) : fn.Location;
                var off = fn.Pins[pinIndex].Location;
                return new PointD(fn.Location.X + off.X, fn.Location.Y + off.Y);
            }

            private static void AttachArticleSafely(Function fn, string partNr, string variant)
            {
                if (fn == null || String.IsNullOrWhiteSpace(partNr)) return;
                string p = partNr.Trim();
                string v = String.IsNullOrWhiteSpace(variant) ? "1" : variant.Trim();
                if (fn.ArticleReferences != null && fn.ArticleReferences.Any(a =>
                    String.Equals(a.PartNr, p, StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(a.VariantNr, v, StringComparison.OrdinalIgnoreCase)))
                    return;
                try
                {
                    fn.AddArticleReference(p, v, 1);
                }
                catch (CannotAddArticleException)
                {
                    fn.Properties.FUNC_ARTICLE_PARTNR[1] = p;
                    fn.Properties.FUNC_ARTICLE_VARIANT[1] = v;
                    fn.Properties.FUNC_ARTICLE_COUNT[1] = 1;
                }
            }

            private static Function PlaceDeviceBoxPin(
                Page page,
                CircuitBlockResult block,
                string deviceTag,
                string pinName,
                PointD boundaryTop,
                string portKey)
            {
                var port = PlaceDevice(page, deviceTag, "SPECIAL", "DCP", 0, boundaryTop,
                    pins: new[] { pinName }, main: false);
                if (port.Pins != null && port.Pins.Length > 0)
                {
                    var off = port.Pins[0].Location;
                    port.Location = new PointD(boundaryTop.X - off.X, boundaryTop.Y - off.Y);
                }
                port.SwitchLocalPropertyPlacements(true);
                foreach (var label in port.PropertyPlacements.ToArray())
                    label.IsVisible = false;
                if (port.Pins != null && port.Pins.Length > 0)
                {
                    PointD pOff = port.Pins[0].Location;
                    var pinProp = MakePropertyId(20022);
                    pinProp.Index = 1;
                    EplanApiToolkit.AppendProperty(port, pinProp,
                        new PointD(pOff.X, pOff.Y - 5.2), 1.45, G.TextBase.JustificationType.TopCenter);
                }
                block.Functions.Add(port);
                block.Ports[portKey] = PinWorldLocation(port, 0);
                return port;
            }

            private static Function PlaceSelectorContact(
                Page page,
                string fullTag,
                PointD origin,
                string description,
                string partNumber,
                string[] pins,
                bool main,
                string articleVariant)
            {
                try
                {
                    return PlaceDevice(page, fullTag, "IEC_symbol", "SSDR", 0, origin,
                        description, main ? partNumber : null, pins, main, articleVariant);
                }
                catch (InvalidOperationException) { }
                catch (ArgumentException) { }
                catch (KeyNotFoundException) { }
                catch (BaseException) { }

                if (main)
                    return AddPushButton(page, fullTag, origin, false, description, partNumber, pins, 0, articleVariant);
                return AddContactNO(page, fullTag, origin, description, pins, 0);
            }

            private static string FormatLampCaption(string baseDesc, string lampColor)
            {
                if (String.IsNullOrWhiteSpace(lampColor)) return baseDesc;
                string col = lampColor.Trim();
                if (baseDesc.IndexOf(col, StringComparison.OrdinalIgnoreCase) >= 0) return baseDesc;
                return baseDesc + " (" + col + ")";
            }

            private static string ShortVisibleTag(string fullTag)
            {
                if (String.IsNullOrWhiteSpace(fullTag)) return "";
                string trimmed = fullTag.Trim();
                int plus = trimmed.IndexOf('+');
                if (plus >= 0) return trimmed.Substring(plus);
                int dash = trimmed.IndexOf('-');
                return dash >= 0 ? trimmed.Substring(dash) : trimmed;
            }

            private static AnyPropertyId MakePropertyId(int id)
            {
                var prop = new AnyPropertyId();
                prop.AsInt = id;
                return prop;
            }

            private static LocationBox AddDoorLocationBox(
                Page page,
                string plant,
                string doorLoc,
                PointD bottomLeft,
                PointD topRight,
                string caption)
            {
                var box = AddLocationBox(page, plant, doorLoc, bottomLeft, topRight, caption);
                string fullName = "=" + plant + "+" + doorLoc;
                box.VisibleName = "+" + doorLoc;
                if (box.Name != fullName) box.Name = fullName;
                box.SwitchLocalPropertyPlacements(true);
                foreach (var old in box.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();
                EplanApiToolkit.AppendProperty(box, MakePropertyId(20010), new PointD(3.0, -1.5), 1.8,
                    G.TextBase.JustificationType.TopLeft);

                var border = box.GetGraphics() as G.GraphicalPlacement;
                if (border != null)
                {
                    var pen = border.Pen;
                    pen.StyleId = 1;
                    pen.ColorId = 4;
                    border.Pen = pen;
                }
                else
                {
                    EplanApiToolkit.DashedRectC(page, bottomLeft, topRight, 4, 0.18);
                }
                return box;
            }

            private static Cable AddDoorHarnessCable(
                Page page,
                string cableTag,
                double cableY,
                List<DoorCableCrossing> crossings,
                bool isMain,
                string cableType,
                string length,
                int totalCores,
                string partNumber,
                EplanApiToolkit.CableCoreMap coreMap)
            {
                double minX = crossings.Min(c => c.Location.X) - 4.0;
                double maxX = crossings.Max(c => c.Location.X) + 4.0;
                string cableCaption = isMain
                    ? (String.IsNullOrWhiteSpace(length) ? cableType : cableType + " / " + length + " m")
                    : null;
                var cable = AddCableDefinition(
                    page,
                    cableTag,
                    new PointD(minX, cableY),
                    new PointD(maxX, cableY),
                    isMain,
                    cableType,
                    length,
                    Math.Max(totalCores, crossings.Count),
                    cableCaption,
                    null,
                    "1");
                if (isMain)
                {
                    if (!String.IsNullOrWhiteSpace(partNumber))
                        AttachArticleSafely(cable, partNumber, "1");
                    cable.SwitchLocalPropertyPlacements(true);
                    foreach (var old in cable.PropertyPlacements.ToArray())
                        if (old.IsValid) old.Remove();
                    ArrangeLeftLabels(cable, -3.5, 4.4, 2.8, 1.45);
                }
                else
                {
                    cable.VisibleName = ShortVisibleTag(cableTag);
                    if (cable.Name != cableTag) cable.Name = cableTag;
                    cable.SwitchLocalPropertyPlacements(true);
                    foreach (var old in cable.PropertyPlacements.ToArray())
                        if (old.IsValid) old.Remove();
                    EplanApiToolkit.AppendProperty(cable, MakePropertyId(20010),
                        new PointD(-3.5, 2.6), 1.45, G.TextBase.JustificationType.TopRight);
                }

                for (int i = 0; i < crossings.Count; i++)
                {
                    var crossing = crossings[i];
                    bool handled = false;
                    OperatorDoorRegisterCableCrossingHook(page, cable, crossing.Location, crossing.CoreId, coreMap, ref handled);
                    if (!handled)
                    {
                        var cdp = (ConnectionDefinitionPoint)PlaceDevice(
                            page,
                            cableTag,
                            "SPECIAL",
                            "CDP",
                            0,
                            crossing.Location,
                            main: false);
                        cdp.Name = cableTag;
                        cdp.IsMainFunction = false;
                        if (coreMap != null && !String.IsNullOrWhiteSpace(crossing.CoreId))
                            coreMap.Add(cdp, crossing.CoreId);
                    }
                }
                return cable;
            }

            private static bool IsProtectiveEarthTerminal(Terminal terminal)
            {
                if (terminal == null) return false;
                if (terminal.Pins != null && terminal.Pins.Any(p =>
                    p.PinPotential == Eplan.EplApi.Base.Enums.PinPotentialType.PE ||
                    p.PinPotential == Eplan.EplApi.Base.Enums.PinPotentialType.PEN))
                    return true;
                try
                {
                    if (terminal.SymbolVariant != null &&
                        String.Equals(terminal.SymbolVariant.SymbolName, "X2_PE", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (BaseException) { }
                string desig = "";
                if (!String.IsNullOrWhiteSpace(terminal.Name))
                {
                    int colon = terminal.Name.LastIndexOf(':');
                    if (colon >= 0 && colon + 1 < terminal.Name.Length)
                        desig = terminal.Name.Substring(colon + 1).Trim();
                }
                return Regex.IsMatch(desig, @"^PE\d*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }

            private static TerminalStrip FinalizeDoorTerminalStrip(
                Page page,
                string stripTag,
                List<Terminal> terminals,
                string feedPart,
                string earthPart,
                string stripDescription,
                bool isMainStrip)
            {
                var list = terminals.Where(t => t != null && t.IsValid).ToArray();
                if (list.Length == 0) return null;

                for (int i = 0; i < list.Length; i++)
                {
                    var term = list[i];
                    bool isPe = IsProtectiveEarthTerminal(term);
                    string part = isPe ? earthPart : feedPart;
                    if (!String.IsNullOrWhiteSpace(part))
                        AttachArticleSafely(term, part, "1");
                    term.SwitchLocalPropertyPlacements(true);
                    foreach (var old in term.PropertyPlacements.ToArray())
                        if (old.IsValid) old.Remove();
                    EplanApiToolkit.AppendProperty(term, Properties.Function.FUNC_PINORTERMINALNUMBER,
                        new PointD(1.4, 1.7), 1.5, G.TextBase.JustificationType.TopLeft);
                }

                double xSpan = list.Max(t => t.Location.X) - list.Min(t => t.Location.X);
                double ySpan = list.Max(t => t.Location.Y) - list.Min(t => t.Location.Y);
                bool verticalStrip = ySpan > xSpan + 0.001;
                var anchor = verticalStrip
                    ? list.OrderByDescending(t => t.Location.Y).First()
                    : list.OrderBy(t => t.Location.X).First();
                var stripOrigin = verticalStrip
                    ? new PointD(anchor.Location.X, anchor.Location.Y + 4.0)
                    : new PointD(anchor.Location.X - 3.0, anchor.Location.Y);

                var strip = AddTerminalStrip(page, stripTag, stripOrigin, isMainStrip ? stripDescription : null);
                strip.IsMainFunction = isMainStrip;
                strip.VisibleName = ShortVisibleTag(stripTag);
                if (strip.Name != stripTag) strip.Name = stripTag;
                strip.SwitchLocalPropertyPlacements(true);
                foreach (var old in strip.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();
                var labelOffset = verticalStrip ? new PointD(0.0, 2.0) : new PointD(-1.0, 0.0);
                var justify = verticalStrip
                    ? G.TextBase.JustificationType.BottomCenter
                    : G.TextBase.JustificationType.MiddleRight;
                EplanApiToolkit.AppendProperty(strip, MakePropertyId(20010), labelOffset, 1.7, justify);
                return strip;
            }

            private static CircuitBlockResult RenderSchematicPage(
                Page page,
                string plant,
                string doorLoc,
                OperatorDoorConfig config,
                SchematicPagePlan pagePlan,
                int totalCableCores,
                DoorCableState cableState,
                Dictionary<string, Function> createdMainByTag,
                out TerminalStrip pageStrip)
            {
                pageStrip = null;
                var block = new CircuitBlockResult();
                double grid = config.GridMm;
                double left = config.SchematicBottomLeft.X;
                double right = config.SchematicTopRight.X;
                double top = SnapFloor(config.SchematicTopRight.Y, grid);
                double bottom = SnapCeiling(config.SchematicBottomLeft.Y, grid);
                double height = top - bottom;
                if (height < 28.0 * grid)
                    throw new ArgumentException("Schematic drawing height is too small for operator circuits (need at least 28 grid units).");

                // Compute adaptive vertical grid lanes strictly ordered top-to-bottom.
                double topBusY, breakerY, upperTermY, upperCableY, doorBoxTop, boxTop, deviceY, boxBottom, doorBoxBottom, lowerCableY, lowerTermY, bottomBusY;
                if (height >= 50.0 * grid)
                {
                    if (!pagePlan.HasLowerTerminals)
                    {
                        // Upper-only schematic pages (e.g., HMI / StackLight only): center vertically and keep generous clearance between strip and cable captions.
                        topBusY = top - 5.0 * grid;
                        breakerY = top - 11.0 * grid;
                        upperTermY = top - 17.0 * grid;
                        upperCableY = top - 23.0 * grid;
                        doorBoxTop = top - 27.0 * grid;
                        boxTop = top - 32.0 * grid;
                        deviceY = top - 38.0 * grid;
                        boxBottom = top - 45.0 * grid;
                        doorBoxBottom = top - 49.0 * grid;
                        lowerCableY = bottom + 6.0 * grid;
                        lowerTermY = bottom + 4.0 * grid;
                        bottomBusY = bottom + 2.0 * grid;
                    }
                    else
                    {
                        topBusY = top - 3.0 * grid;
                        breakerY = top - 9.0 * grid;
                        upperTermY = top - 15.0 * grid;
                        upperCableY = top - 21.0 * grid;
                        doorBoxTop = top - 24.0 * grid;
                        boxTop = top - 29.0 * grid;
                        deviceY = top - 34.0 * grid;
                        boxBottom = top - 39.0 * grid;
                        doorBoxBottom = top - 43.0 * grid;
                        lowerCableY = top - 46.0 * grid;
                        lowerTermY = top - 50.0 * grid;
                        bottomBusY = bottom + 3.0 * grid;
                    }
                }
                else
                {
                    // Compact sheet fallback (down to 28 * grid height).
                    topBusY = top - 2.0 * grid;
                    breakerY = top - 6.0 * grid;
                    upperTermY = top - (pagePlan.HasBreaker ? 10.0 : 6.0) * grid;
                    upperCableY = upperTermY - 3.0 * grid;
                    doorBoxTop = upperCableY - 2.0 * grid;
                    boxTop = doorBoxTop - 3.0 * grid;
                    deviceY = boxTop - 3.0 * grid;
                    boxBottom = deviceY - 3.0 * grid;
                    doorBoxBottom = boxBottom - 2.0 * grid;
                    lowerCableY = doorBoxBottom - 2.0 * grid;
                    lowerTermY = lowerCableY - 2.0 * grid;
                    bottomBusY = bottom + 1.0 * grid;
                    if (lowerTermY <= bottomBusY + grid)
                        bottomBusY = lowerTermY - 2.0 * grid;
                }

                // Resolve HMI note box content up front so we can center the combined HMI + note-box layout.
                var hmiPlan = pagePlan.Devices.FirstOrDefault(d => d.Spec.Kind == OperatorDeviceKind.HmiPanel);
                string[] hmiNoteLines = hmiPlan != null ? ResolveHmiNoteLines(config, hmiPlan, doorLoc) : null;
                bool hasHmiNoteBox = hmiPlan != null && hmiNoteLines != null && hmiNoteLines.Length > 0;

                bool firstHasWideLeftOffset = pagePlan.Devices.Count > 0 &&
                    (pagePlan.Devices[0].Spec.Kind == OperatorDeviceKind.PushButtonNO ||
                     pagePlan.Devices[0].Spec.Kind == OperatorDeviceKind.PushButtonNC ||
                     pagePlan.Devices[0].Spec.Kind == OperatorDeviceKind.IlluminatedButton ||
                     pagePlan.Devices[0].Spec.Kind == OperatorDeviceKind.SelectorSwitch ||
                     pagePlan.Devices[0].Spec.Kind == OperatorDeviceKind.EmergencyStop);
                double leftBoxPad = pagePlan.Devices.Any(d =>
                    d.Spec.Kind == OperatorDeviceKind.HmiPanel || d.Spec.Kind == OperatorDeviceKind.PanelMeter)
                    ? 12.0 * grid
                    : (firstHasWideLeftOffset ? 10.0 * grid : 8.0 * grid);
                double rightBoxPad = 4.0 * grid;

                // Compute grid-aligned column X coordinates via AutoColumns.
                double minPitch = pagePlan.TotalColumns <= 6 ? 6.0 * grid : 5.0 * grid;
                double maxPitch = 14.0 * grid;
                double marginX = 5.0 * grid;
                double plannedNoteLeft = Double.NaN;
                double plannedNoteRight = Double.NaN;
                double[] columns;
                if (hasHmiNoteBox)
                {
                    double areaW = right - left;
                    double noteGap = 16.0;
                    double noteWidth = Math.Min(108.0, Math.Max(72.0, Math.Round(areaW * 0.29 / grid) * grid));
                    double circuitRightLimit = right - noteWidth - noteGap;
                    if (circuitRightLimit - left < leftBoxPad + rightBoxPad + Math.Max(0, pagePlan.TotalColumns - 1) * minPitch + 2.0 * grid)
                    {
                        noteGap = 8.0;
                        noteWidth = 56.0;
                        circuitRightLimit = right - noteWidth - noteGap;
                    }
                    try
                    {
                        columns = AutoColumns(left, Math.Max(left + 12.0 * grid, circuitRightLimit),
                            pagePlan.TotalColumns, grid, minPitch, maxPitch, marginX);
                    }
                    catch (ArgumentException)
                    {
                        try
                        {
                            columns = AutoColumns(left, right, pagePlan.TotalColumns, grid, minPitch, maxPitch, marginX);
                        }
                        catch (ArgumentException)
                        {
                            columns = AutoColumns(left, right, pagePlan.TotalColumns, grid, 4.0 * grid, maxPitch, 3.0 * grid);
                        }
                    }

                    double colSpan = columns[columns.Length - 1] - columns[0];
                    double maxNoteRight = right - 4.0;
                    double minDoorLeft = left + grid;
                    double availableForNote = maxNoteRight - (minDoorLeft + leftBoxPad + colSpan + rightBoxPad + noteGap);
                    if (availableForNote < noteWidth)
                    {
                        noteGap = Math.Min(noteGap, 8.0);
                        availableForNote = maxNoteRight - (minDoorLeft + leftBoxPad + colSpan + rightBoxPad + noteGap);
                        noteWidth = Math.Min(noteWidth, availableForNote);
                    }

                    if (noteWidth >= 42.0)
                    {
                        double combinedWidth = leftBoxPad + colSpan + rightBoxPad + noteGap + noteWidth;
                        double targetCenterX = (left + right) / 2.0;
                        double idealDoorLeft = targetCenterX - combinedWidth / 2.0;
                        double idealCol0 = Math.Round((idealDoorLeft + leftBoxPad) / grid) * grid;
                        double minCol0 = SnapCeiling(minDoorLeft + leftBoxPad, grid);
                        double maxCol0 = SnapFloor(maxNoteRight - noteWidth - noteGap - rightBoxPad - colSpan, grid);
                        if (maxCol0 >= minCol0)
                        {
                            double clampedCol0 = Math.Max(minCol0, Math.Min(maxCol0, idealCol0));
                            double shiftX = clampedCol0 - columns[0];
                            for (int c = 0; c < columns.Length; c++)
                                columns[c] += shiftX;
                            double shiftedDoorRight = Math.Min(right - grid, columns[columns.Length - 1] + rightBoxPad);
                            plannedNoteLeft = shiftedDoorRight + noteGap;
                            plannedNoteRight = Math.Min(maxNoteRight, plannedNoteLeft + noteWidth);
                        }
                    }
                }
                else
                {
                    try
                    {
                        columns = AutoColumns(left, right, pagePlan.TotalColumns, grid, minPitch, maxPitch, marginX);
                    }
                    catch (ArgumentException)
                    {
                        columns = AutoColumns(left, right, pagePlan.TotalColumns, grid, 4.0 * grid, maxPitch, 3.0 * grid);
                    }

                    // Ensure col 0 leaves full leftBoxPad inside [left + grid, right - grid] so col 0 left labels
                    // never cross the cyan dashed +doorLocation border on dense 7-10 column pages.
                    double minSafeCol0 = left + grid + leftBoxPad;
                    if (columns.Length > 0 && columns[0] < minSafeCol0 - 1e-6)
                    {
                        double safeLeftArg = minSafeCol0 - marginX;
                        double safeRightArg = right - grid - rightBoxPad + marginX;
                        if (safeRightArg - safeLeftArg >= 2.0 * marginX + Math.Max(0, pagePlan.TotalColumns - 1) * 4.0 * grid)
                        {
                            try
                            {
                                columns = AutoColumns(safeLeftArg, safeRightArg, pagePlan.TotalColumns, grid, minPitch, maxPitch, marginX);
                            }
                            catch (ArgumentException)
                            {
                                try
                                {
                                    columns = AutoColumns(safeLeftArg, safeRightArg, pagePlan.TotalColumns, grid, 4.0 * grid, maxPitch, marginX);
                                }
                                catch (ArgumentException) { }
                            }
                        }
                    }
                }

                // Draw +doorLocation dashed native LocationBox enclosing all door-mounted devices and their left labels.
                double doorBoxLeft = Math.Max(left + grid, columns[0] - leftBoxPad);
                double doorBoxRight = Math.Min(right - grid, columns[columns.Length - 1] + rightBoxPad);
                double colPitch = columns.Length >= 2 ? (columns[1] - columns[0]) : Math.Max(32.0, leftBoxPad);
                AddDoorLocationBox(
                    page,
                    plant,
                    doorLoc,
                    new PointD(doorBoxLeft, doorBoxBottom),
                    new PointD(doorBoxRight, doorBoxTop),
                    "柜门元件区");

                bool hasStrip = !String.IsNullOrWhiteSpace(config.StripTag);
                bool hasCable = !String.IsNullOrWhiteSpace(config.DoorCableTag);
                var upperCrossings = new List<DoorCableCrossing>();
                var lowerCrossings = new List<DoorCableCrossing>();

                Action<double, string, TerminalKind, string> placeUpperTerminal = (x, termNo, kind, termDesc) =>
                {
                    if (!hasStrip) return;
                    var term = AddTerminal(page, config.StripTag.Trim(), termNo, new PointD(x, upperTermY), kind, true, termDesc);
                    AlignHorizontalToPin(term, 0, x);
                    block.Terminals.Add(term);
                    block.Ports["term:" + termNo] = term.Location;
                };

                Action<double, string, TerminalKind, string> placeLowerTerminal = (x, termNo, kind, termDesc) =>
                {
                    if (!hasStrip) return;
                    var term = AddTerminal(page, config.StripTag.Trim(), termNo, new PointD(x, lowerTermY), kind, true, termDesc);
                    AlignHorizontalToPin(term, 0, x);
                    block.Terminals.Add(term);
                    block.Ports["term:" + termNo] = term.Location;
                };

                int colCursor = 0;
                for (int dIdx = 0; dIdx < pagePlan.Devices.Count; dIdx++)
                {
                    var dev = pagePlan.Devices[dIdx];
                    var spec = dev.Spec;
                    int startCol = colCursor;
                    int endCol = colCursor + dev.ColumnCount - 1;
                    colCursor += dev.ColumnCount;

                    if (spec.Kind == OperatorDeviceKind.HmiPanel || spec.Kind == OperatorDeviceKind.PanelMeter)
                    {
                        double xPos = columns[startCol];
                        double xZero = columns[startCol + 1];
                        double boxLeft = columns[startCol] - 2.0 * grid;
                        double boxRight = columns[endCol] + 2.0 * grid;
                        double hmiLeftAvail = Math.Max(16.0, (boxLeft - 5.5) - (doorBoxLeft + 4.0));
                        string wrappedHmiDesc = WrapOperatorFuncText(dev.Description, hmiLeftAvail, 4, 6);

                        Function hmiMain = null;
                        if (spec.Kind == OperatorDeviceKind.HmiPanel)
                        {
                            hmiMain = TryPlaceHmiVendorMacro(
                                page, config, dev, new PointD(boxLeft, boxBottom), new PointD(boxRight, boxTop), wrappedHmiDesc);
                        }
                        if (hmiMain == null)
                        {
                            var box = AddDeviceBox(page, dev.DeviceTag, new PointD(boxLeft, boxBottom),
                                new PointD(boxRight, boxTop), wrappedHmiDesc, null, dev.ArticleVariant);
                            AttachArticleSafely(box, spec.PartNumber, dev.ArticleVariant);
                            if (!String.IsNullOrWhiteSpace(spec.PartNumber))
                                ShowArticlePartNr(box, new PointD(6.0, -4.0));
                            ArrangeOperatorLeftLabels(
                                box, boxLeft - box.Location.X - 5.5, (boxTop + boxBottom) / 2.0 - box.Location.Y + 5.0, wrappedHmiDesc);
                            hmiMain = box;
                        }
                        PositionDeviceBoxCrossReferences(hmiMain, boxLeft, boxBottom, boxTop, CountTextLines(wrappedHmiDesc));
                        block.Functions.Add(hmiMain);
                        createdMainByTag[dev.DeviceTag] = hmiMain;

                        if (!String.IsNullOrWhiteSpace(spec.IpAddress))
                        {
                            AddZoneLabel(page, "IP: " + spec.IpAddress.Trim(),
                                new PointD(boxLeft + 2.0, boxBottom + 5.0), 1.5);
                        }

                        // Supply live/positive column with optional supply breaker.
                        block.Interruptions.Add(AddInterruptionUp(page, dev.PositiveNet, new PointD(xPos, topBusY)));
                        if (dev.HasSupplyBreaker)
                        {
                            string bTag = spec.SupplyBreakerTag.Trim();
                            var brk = AddBreaker(page, bTag, new PointD(xPos, breakerY), 1,
                                null, dev.ShortTag + " 电源保护", new[] { "1", "2" }, 0, "1",
                                String.IsNullOrWhiteSpace(spec.SupplyBreakerPart));
                            AttachArticleSafely(brk, spec.SupplyBreakerPart, "1");
                            if (!String.IsNullOrWhiteSpace(spec.SupplyBreakerPart))
                                ShowArticlePartNr(brk, new PointD(6.0, -4.0));
                            AlignHorizontalToPin(brk, 0, xPos);
                            ArrangeLeftLabels(brk, -5.0, 4.0);
                            block.Functions.Add(brk);
                            AddWireNumber(page, dev.PositiveNet, new PointD(xPos, (topBusY + breakerY) / 2.0));
                            AddWireNumber(page, FormatBreakerOutputWireLabel(dev),
                                new PointD(xPos, (breakerY + upperTermY) / 2.0),
                                FormatBreakerOutputWireColor(dev));
                        }
                        else
                        {
                            AddWireNumber(page, dev.PositiveNet, new PointD(xPos, (topBusY + upperTermY) / 2.0));
                        }
                        placeUpperTerminal(xPos, dev.Terminals[0], TerminalKind.FeedThrough, dev.Description + (dev.IsAcSupply ? " L" : " +"));
                        if (hasCable) upperCrossings.Add(new DoorCableCrossing(new PointD(xPos, upperCableY), cableState.NextCoreId(false)));
                        PlaceDeviceBoxPin(page, block, dev.DeviceTag, dev.SupplyPins[0], new PointD(xPos, boxTop), dev.DeviceTag + ":" + dev.SupplyPins[0]);

                        // Supply neutral/0V column.
                        block.Interruptions.Add(AddInterruptionUp(page, dev.ZeroNet, new PointD(xZero, topBusY)));
                        AddWireNumber(page, dev.ZeroNet, new PointD(xZero, (topBusY + upperTermY) / 2.0));
                        placeUpperTerminal(xZero, dev.Terminals[1], TerminalKind.FeedThrough, dev.Description + (dev.IsAcSupply ? " N" : " -"));
                        if (hasCable) upperCrossings.Add(new DoorCableCrossing(new PointD(xZero, upperCableY), cableState.NextCoreId(false)));
                        PlaceDeviceBoxPin(page, block, dev.DeviceTag, dev.SupplyPins[1], new PointD(xZero, boxTop), dev.DeviceTag + ":" + dev.SupplyPins[1]);

                        // Optional PE earth column.
                        if (dev.HasEarthColumn)
                        {
                            double xPe = columns[startCol + 2];
                            block.Interruptions.Add(AddInterruptionUp(page, dev.EarthNet, new PointD(xPe, topBusY)));
                            AddWireNumber(page, dev.EarthNet, new PointD(xPe, (topBusY + upperTermY) / 2.0), "GNYE");
                            placeUpperTerminal(xPe, dev.Terminals[2], TerminalKind.ProtectiveEarth, dev.Description + " PE");
                            if (hasCable) upperCrossings.Add(new DoorCableCrossing(new PointD(xPe, upperCableY), cableState.NextCoreId(true)));
                            PlaceDeviceBoxPin(page, block, dev.DeviceTag, dev.EarthPin, new PointD(xPe, boxTop), dev.DeviceTag + ":" + dev.EarthPin);
                        }
                    }
                    else if (spec.Kind == OperatorDeviceKind.StackLight)
                    {
                        double commonBusY = Math.Round((deviceY - 16.0) / grid) * grid;
                        if (commonBusY <= lowerCableY + grid) commonBusY = Math.Round((deviceY - 12.0) / grid) * grid;
                        for (int t = 0; t < dev.TierNets.Length; t++)
                        {
                            double x = columns[startCol + t];
                            string tierNet = dev.TierNets[t];
                            string tierLabel = dev.TierLabels[t];
                            bool isMain = t == 0;
                            double tierAvail = ComputeLeftLabelWidthBudget(columns, startCol + t, -4.5, doorBoxLeft, colPitch);
                            string lampDesc;
                            if (isMain)
                            {
                                lampDesc = WrapOperatorFuncText(dev.Description, tierAvail, 4, 6);
                            }
                            else
                            {
                                string conciseTier = !String.IsNullOrWhiteSpace(tierLabel)
                                    ? tierLabel
                                    : ("T" + (t + 1).ToString(CultureInfo.InvariantCulture));
                                lampDesc = WrapOperatorFuncText(conciseTier, tierAvail, 2, 3);
                            }
                            string commonPinName = (dev.TierCommonPins != null && t < dev.TierCommonPins.Length)
                                ? dev.TierCommonPins[t]
                                : dev.CommonPin;
                            var lamp = AddPilotLamp(page, dev.DeviceTag, new PointD(x, deviceY),
                                lampDesc,
                                null, new[] { dev.TierPins[t], commonPinName }, 0, isMain, dev.ArticleVariant);
                            if (isMain)
                            {
                                AttachArticleSafely(lamp, spec.PartNumber, dev.ArticleVariant);
                                if (!String.IsNullOrWhiteSpace(spec.PartNumber))
                                    ShowArticlePartNr(lamp, new PointD(6.0, -4.0));
                                createdMainByTag[dev.DeviceTag] = lamp;
                            }
                            AlignHorizontalToPin(lamp, 0, x);
                            if (isMain)
                                ArrangeOperatorLeftLabels(lamp, -4.5, 4.0, lampDesc);
                            else
                                ArrangeAuxLeftText(lamp, -4.5, 1.2, 1.5);
                            block.Functions.Add(lamp);
                            block.Ports[dev.DeviceTag + ":" + dev.TierPins[t]] = new PointD(x, deviceY);

                            block.Interruptions.Add(AddInterruptionUp(page, tierNet, new PointD(x, topBusY)));
                            AddWireNumber(page, tierNet, new PointD(x, (topBusY + upperTermY) / 2.0));
                            placeUpperTerminal(x, dev.Terminals[t], TerminalKind.FeedThrough, dev.Description + " " + tierLabel);
                            if (hasCable) upperCrossings.Add(new DoorCableCrossing(new PointD(x, upperCableY), cableState.NextCoreId(false)));
                            if (!String.IsNullOrWhiteSpace(tierLabel))
                            {
                                var lbl = AddZoneLabel(page, tierLabel, new PointD(x + 2.5, deviceY - 7.0), 1.5);
                                lbl.Justification = G.TextBase.JustificationType.TopLeft;
                            }
                            if (t == 0)
                                AddCorner(page, new PointD(x, commonBusY), true, true);
                            else
                                AddTee(page, new PointD(x, commonBusY), TeeStem.Up);
                        }

                        // Common 0V column routed horizontally along commonBusY and up through COM terminal.
                        double xCom = columns[endCol];
                        AddCorner(page, new PointD(xCom, commonBusY), false, true);
                        block.Interruptions.Add(AddInterruptionUp(page, dev.ZeroNet, new PointD(xCom, topBusY)));
                        AddWireNumber(page, dev.ZeroNet, new PointD(xCom, (topBusY + upperTermY) / 2.0));
                        placeUpperTerminal(xCom, dev.Terminals[dev.TierNets.Length], TerminalKind.FeedThrough, dev.Description + " COM");
                        if (hasCable) upperCrossings.Add(new DoorCableCrossing(new PointD(xCom, upperCableY), cableState.NextCoreId(false)));
                        block.Ports[dev.DeviceTag + ":" + dev.CommonPin] = new PointD(xCom, commonBusY);
                        var comLbl = AddZoneLabel(page, "COM", new PointD(xCom + 2.5, deviceY - 7.0), 1.5);
                        comLbl.Justification = G.TextBase.JustificationType.TopLeft;
                    }
                    else if (spec.Kind == OperatorDeviceKind.PushButtonNO || spec.Kind == OperatorDeviceKind.PushButtonNC)
                    {
                        double x = columns[startCol];
                        bool nc = spec.Kind == OperatorDeviceKind.PushButtonNC;
                        double btnAvail = ComputeLeftLabelWidthBudget(columns, startCol, -12.0, doorBoxLeft, colPitch);
                        string wrappedBtnDesc = WrapOperatorFuncText(dev.Description, btnAvail, 4, 6);
                        var btn = AddPushButton(page, dev.DeviceTag, new PointD(x, deviceY), nc,
                            wrappedBtnDesc, null, dev.ContactPins, 0, dev.ArticleVariant);
                        AttachArticleSafely(btn, spec.PartNumber, dev.ArticleVariant);
                        if (!String.IsNullOrWhiteSpace(spec.PartNumber))
                            ShowArticlePartNr(btn, new PointD(6.0, -4.0));
                        AlignHorizontalToPin(btn, 0, x);
                        ArrangeOperatorLeftLabels(btn, -12.0, 4.5, wrappedBtnDesc);
                        block.Functions.Add(btn);
                        createdMainByTag[dev.DeviceTag] = btn;

                        block.Interruptions.Add(AddInterruptionUp(page, dev.PositiveNet, new PointD(x, topBusY)));
                        AddWireNumber(page, dev.PositiveNet, new PointD(x, (topBusY + upperTermY) / 2.0));
                        placeUpperTerminal(x, dev.Terminals[0], TerminalKind.FeedThrough, dev.Description + " +");
                        if (hasCable) upperCrossings.Add(new DoorCableCrossing(new PointD(x, upperCableY), cableState.NextCoreId(false)));

                        if (hasCable) lowerCrossings.Add(new DoorCableCrossing(new PointD(x, lowerCableY), cableState.NextCoreId(false)));
                        placeLowerTerminal(x, dev.Terminals[1], TerminalKind.FeedThrough, dev.Description + " DI");
                        AddWireNumber(page, dev.DiNet, new PointD(x, (lowerTermY + bottomBusY) / 2.0));
                        block.Interruptions.Add(AddInterruptionDown(page, dev.DiNet, new PointD(x, bottomBusY)));
                        block.Ports[dev.DeviceTag + ":DI"] = new PointD(x, bottomBusY);
                    }
                    else if (spec.Kind == OperatorDeviceKind.PilotLamp)
                    {
                        double x = columns[startCol];
                        string lampText = FormatLampCaption(dev.Description, spec.LampColor);
                        double lampAvail = ComputeLeftLabelWidthBudget(columns, startCol, -4.5, doorBoxLeft, colPitch);
                        string wrappedLampText = WrapOperatorFuncText(lampText, lampAvail, 4, 6);
                        var lamp = AddPilotLamp(page, dev.DeviceTag, new PointD(x, deviceY), wrappedLampText,
                            null, dev.LampPins, 0, true, dev.ArticleVariant);
                        AttachArticleSafely(lamp, spec.PartNumber, dev.ArticleVariant);
                        if (!String.IsNullOrWhiteSpace(spec.PartNumber))
                            ShowArticlePartNr(lamp, new PointD(6.0, -4.0));
                        AlignHorizontalToPin(lamp, 0, x);
                        ArrangeOperatorLeftLabels(lamp, -4.5, 4.0, wrappedLampText);
                        block.Functions.Add(lamp);
                        createdMainByTag[dev.DeviceTag] = lamp;

                        block.Interruptions.Add(AddInterruptionUp(page, dev.LampTopNet, new PointD(x, topBusY)));
                        AddWireNumber(page, dev.LampTopNet, new PointD(x, (topBusY + upperTermY) / 2.0));
                        placeUpperTerminal(x, dev.Terminals[0], TerminalKind.FeedThrough, lampText + " +");
                        if (hasCable) upperCrossings.Add(new DoorCableCrossing(new PointD(x, upperCableY), cableState.NextCoreId(false)));

                        if (hasCable) lowerCrossings.Add(new DoorCableCrossing(new PointD(x, lowerCableY), cableState.NextCoreId(false)));
                        placeLowerTerminal(x, dev.Terminals[1], TerminalKind.FeedThrough, lampText + " -");
                        AddWireNumber(page, dev.ZeroNet, new PointD(x, (lowerTermY + bottomBusY) / 2.0));
                        block.Interruptions.Add(AddInterruptionDown(page, dev.ZeroNet, new PointD(x, bottomBusY)));
                        block.Ports[dev.DeviceTag + ":DO"] = new PointD(x, topBusY);
                    }
                    else if (spec.Kind == OperatorDeviceKind.IlluminatedButton)
                    {
                        double xBtn = columns[startCol];
                        double xLamp = columns[startCol + 1];
                        string lampText = FormatLampCaption(dev.Description + " 指示", spec.LampColor);
                        double btnAvail = ComputeLeftLabelWidthBudget(columns, startCol, -12.0, doorBoxLeft, colPitch);
                        string wrappedBtnDesc = WrapOperatorFuncText(dev.Description, btnAvail, 4, 6);

                        // Column 1: Main pushbutton NO contact (owns article).
                        var btn = AddPushButton(page, dev.DeviceTag, new PointD(xBtn, deviceY), false,
                            wrappedBtnDesc, null, dev.ContactPins, 0, dev.ArticleVariant);
                        AttachArticleSafely(btn, spec.PartNumber, dev.ArticleVariant);
                        if (!String.IsNullOrWhiteSpace(spec.PartNumber))
                            ShowArticlePartNr(btn, new PointD(6.0, -4.0));
                        AlignHorizontalToPin(btn, 0, xBtn);
                        ArrangeOperatorLeftLabels(btn, -12.0, 4.5, wrappedBtnDesc);
                        block.Functions.Add(btn);
                        createdMainByTag[dev.DeviceTag] = btn;

                        block.Interruptions.Add(AddInterruptionUp(page, dev.PositiveNet, new PointD(xBtn, topBusY)));
                        AddWireNumber(page, dev.PositiveNet, new PointD(xBtn, (topBusY + upperTermY) / 2.0));
                        placeUpperTerminal(xBtn, dev.Terminals[0], TerminalKind.FeedThrough, dev.Description + " +");
                        if (hasCable) upperCrossings.Add(new DoorCableCrossing(new PointD(xBtn, upperCableY), cableState.NextCoreId(false)));

                        if (hasCable) lowerCrossings.Add(new DoorCableCrossing(new PointD(xBtn, lowerCableY), cableState.NextCoreId(false)));
                        placeLowerTerminal(xBtn, dev.Terminals[1], TerminalKind.FeedThrough, dev.Description + " DI");
                        AddWireNumber(page, dev.DiNet, new PointD(xBtn, (lowerTermY + bottomBusY) / 2.0));
                        block.Interruptions.Add(AddInterruptionDown(page, dev.DiNet, new PointD(xBtn, bottomBusY)));
                        block.Ports[dev.DeviceTag + ":DI"] = new PointD(xBtn, bottomBusY);

                        // Column 2: Auxiliary integrated lamp under same DeviceTag (IsMainFunction = false).
                        double auxLampAvail = ComputeLeftLabelWidthBudget(columns, startCol + 1, -4.5, doorBoxLeft, colPitch);
                        string auxLampDesc = EstimateTextWidthMm(lampText, 2.0) > auxLampAvail
                            ? FormatLampCaption("指示灯", spec.LampColor)
                            : lampText;
                        auxLampDesc = WrapOperatorFuncText(auxLampDesc, auxLampAvail, 3, 4);
                        var lamp = AddPilotLamp(page, dev.DeviceTag, new PointD(xLamp, deviceY), auxLampDesc,
                            null, dev.LampPins, 0, false, dev.ArticleVariant);
                        AlignHorizontalToPin(lamp, 0, xLamp);
                        ArrangeOperatorLeftLabels(lamp, -4.5, 4.0, auxLampDesc);
                        block.Functions.Add(lamp);

                        block.Interruptions.Add(AddInterruptionUp(page, dev.LampTopNet, new PointD(xLamp, topBusY)));
                        AddWireNumber(page, dev.LampTopNet, new PointD(xLamp, (topBusY + upperTermY) / 2.0));
                        placeUpperTerminal(xLamp, dev.Terminals[2], TerminalKind.FeedThrough, lampText + " +");
                        if (hasCable) upperCrossings.Add(new DoorCableCrossing(new PointD(xLamp, upperCableY), cableState.NextCoreId(false)));

                        if (hasCable) lowerCrossings.Add(new DoorCableCrossing(new PointD(xLamp, lowerCableY), cableState.NextCoreId(false)));
                        placeLowerTerminal(xLamp, dev.Terminals[3], TerminalKind.FeedThrough, lampText + " -");
                        AddWireNumber(page, dev.ZeroNet, new PointD(xLamp, (lowerTermY + bottomBusY) / 2.0));
                        block.Interruptions.Add(AddInterruptionDown(page, dev.ZeroNet, new PointD(xLamp, bottomBusY)));
                        block.Ports[dev.DeviceTag + ":DO"] = new PointD(xLamp, topBusY);

                        // Mechanical/functional link line between button contact and integrated lamp.
                        if (xLamp - xBtn > 6.0)
                            EplanApiToolkit.DashedLineC(page, new PointD(xBtn + 2.5, deviceY), new PointD(xLamp - 2.5, deviceY), 7, 0.14, 1.8, 1.2);
                    }
                    else if (spec.Kind == OperatorDeviceKind.SelectorSwitch || spec.Kind == OperatorDeviceKind.EmergencyStop)
                    {
                        bool isEstop = spec.Kind == OperatorDeviceKind.EmergencyStop;
                        double x1 = columns[startCol];
                        double c1Avail = ComputeLeftLabelWidthBudget(columns, startCol, -12.0, doorBoxLeft, colPitch);
                        string wrappedC1Desc = WrapOperatorFuncText(dev.Description, c1Avail, 4, 6);
                        Function contact1 = isEstop
                            ? AddEmergencyStop(page, dev.DeviceTag, new PointD(x1, deviceY), wrappedC1Desc,
                                null, dev.ContactPins, 0, true, dev.ArticleVariant)
                            : PlaceSelectorContact(page, dev.DeviceTag, new PointD(x1, deviceY), wrappedC1Desc,
                                null, dev.ContactPins, true, dev.ArticleVariant);
                        AttachArticleSafely(contact1, spec.PartNumber, dev.ArticleVariant);
                        if (!String.IsNullOrWhiteSpace(spec.PartNumber))
                            ShowArticlePartNr(contact1, new PointD(6.0, -4.0));
                        AlignHorizontalToPin(contact1, 0, x1);
                        ArrangeOperatorLeftLabels(contact1, -12.0, 4.5, wrappedC1Desc);
                        block.Functions.Add(contact1);
                        createdMainByTag[dev.DeviceTag] = contact1;

                        block.Interruptions.Add(AddInterruptionUp(page, dev.PositiveNet, new PointD(x1, topBusY)));
                        AddWireNumber(page, dev.PositiveNet, new PointD(x1, (topBusY + upperTermY) / 2.0));
                        placeUpperTerminal(x1, dev.Terminals[0], TerminalKind.FeedThrough, dev.Description + " 1+");
                        if (hasCable) upperCrossings.Add(new DoorCableCrossing(new PointD(x1, upperCableY), cableState.NextCoreId(false)));

                        if (hasCable) lowerCrossings.Add(new DoorCableCrossing(new PointD(x1, lowerCableY), cableState.NextCoreId(false)));
                        placeLowerTerminal(x1, dev.Terminals[1], TerminalKind.FeedThrough, dev.Description + " 1-");
                        AddWireNumber(page, dev.DiNet, new PointD(x1, (lowerTermY + bottomBusY) / 2.0));
                        block.Interruptions.Add(AddInterruptionDown(page, dev.DiNet, new PointD(x1, bottomBusY)));
                        block.Ports[dev.DeviceTag + ":DI1"] = new PointD(x1, bottomBusY);

                        if (!String.IsNullOrWhiteSpace(dev.SecondDiNet))
                        {
                            double x2 = columns[startCol + 1];
                            double c2Avail = ComputeLeftLabelWidthBudget(columns, startCol + 1, -12.0, doorBoxLeft, colPitch);
                            string rawC2 = isEstop ? (dev.Description + " 通道2") : (dev.Description + " 挡位2");
                            string c2Desc = EstimateTextWidthMm(rawC2, 2.0) > c2Avail
                                ? (isEstop ? "急停 通道2" : "选择 挡位2")
                                : rawC2;
                            c2Desc = WrapOperatorFuncText(c2Desc, c2Avail, 3, 4);
                            Function contact2 = isEstop
                                ? AddContactNC(page, dev.DeviceTag, new PointD(x2, deviceY), c2Desc, dev.SecondContactPins, 0)
                                : PlaceSelectorContact(page, dev.DeviceTag, new PointD(x2, deviceY), c2Desc,
                                    null, dev.SecondContactPins, false, dev.ArticleVariant);
                            AlignHorizontalToPin(contact2, 0, x2);
                            ArrangeOperatorLeftLabels(contact2, -12.0, 4.5, c2Desc);
                            block.Functions.Add(contact2);

                            block.Interruptions.Add(AddInterruptionUp(page, dev.PositiveNet, new PointD(x2, topBusY)));
                            AddWireNumber(page, dev.PositiveNet, new PointD(x2, (topBusY + upperTermY) / 2.0));
                            placeUpperTerminal(x2, dev.Terminals[2], TerminalKind.FeedThrough, dev.Description + " 2+");
                            if (hasCable) upperCrossings.Add(new DoorCableCrossing(new PointD(x2, upperCableY), cableState.NextCoreId(false)));

                            if (hasCable) lowerCrossings.Add(new DoorCableCrossing(new PointD(x2, lowerCableY), cableState.NextCoreId(false)));
                            placeLowerTerminal(x2, dev.Terminals[3], TerminalKind.FeedThrough, dev.Description + " 2-");
                            AddWireNumber(page, dev.SecondDiNet, new PointD(x2, (lowerTermY + bottomBusY) / 2.0));
                            block.Interruptions.Add(AddInterruptionDown(page, dev.SecondDiNet, new PointD(x2, bottomBusY)));
                            block.Ports[dev.DeviceTag + ":DI2"] = new PointD(x2, bottomBusY);

                            if (x2 - x1 > 6.0)
                                EplanApiToolkit.DashedLineC(page, new PointD(x1 + 2.5, deviceY), new PointD(x2 - 2.5, deviceY), 7, 0.14, 1.8, 1.2);
                        }
                    }
                }

                // Place spanning native CABDL door harness definitions outside the +doorLoc LocationBox.
                if (hasCable)
                {
                    string cableTag = config.DoorCableTag.Trim();
                    string cableType = String.IsNullOrWhiteSpace(config.DoorCableType)
                        ? String.Format(CultureInfo.InvariantCulture, "RVV {0}x0.75", Math.Max(1, totalCableCores))
                        : config.DoorCableType.Trim();
                    var coreMap = config.CoreMap ?? new EplanApiToolkit.CableCoreMap();

                    if (upperCrossings.Count > 0)
                    {
                        bool isMain = !cableState.MainCablePlaced;
                        cableState.MainCablePlaced = true;
                        block.Cables.Add(AddDoorHarnessCable(
                            page, cableTag, upperCableY, upperCrossings, isMain,
                            cableType, config.DoorCableLength, totalCableCores, config.DoorCablePartNumber, coreMap));
                    }

                    if (lowerCrossings.Count > 0)
                    {
                        bool isMain = !cableState.MainCablePlaced;
                        cableState.MainCablePlaced = true;
                        block.Cables.Add(AddDoorHarnessCable(
                            page, cableTag, lowerCableY, lowerCrossings, isMain,
                            cableType, config.DoorCableLength, totalCableCores, config.DoorCablePartNumber, coreMap));
                    }
                }

                // Finalize cabinet-to-door transition terminal strip (700XT1).
                if (hasStrip && block.Terminals.Count > 0)
                {
                    bool isMainStrip = !cableState.MainStripPlaced;
                    cableState.MainStripPlaced = true;
                    pageStrip = FinalizeDoorTerminalStrip(
                        page,
                        config.StripTag.Trim(),
                        block.Terminals,
                        config.FeedTerminalPart,
                        config.EarthTerminalPart,
                        "柜门跨接端子排",
                        isMainStrip);
                }

                // R05 right-side bordered HMI configuration & mounting note box on pages containing an HMI panel.
                if (hasHmiNoteBox)
                {
                    DrawHmiNoteBox(
                        page,
                        hmiNoteLines,
                        doorBoxRight,
                        right,
                        bottom,
                        top,
                        doorBoxTop,
                        topBusY,
                        plannedNoteLeft,
                        plannedNoteRight);
                }

                return block;
            }

            private static int CountTextLines(string text)
            {
                if (String.IsNullOrEmpty(text)) return 1;
                string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
                int lines = 1;
                for (int i = 0; i < normalized.Length; i++)
                    if (normalized[i] == '\n') lines++;
                return lines;
            }

            private static bool IsOperatorLeftLabelProperty(int propId)
            {
                return propId == 20005 || propId == 20006 || propId == 20009 || propId == 20010 || propId == 20012 ||
                       propId == 20011 || propId == 20031 || propId == 20100 || propId == 20101 || propId == 20106;
            }

            private static double ComputeLeftLabelWidthBudget(
                double[] columns,
                int colIndex,
                double leftOffset,
                double doorBoxLeft,
                double colPitch)
            {
                double labelRightX = columns[colIndex] + leftOffset;
                double leftLimitX = colIndex == 0
                    ? (doorBoxLeft + 3.0)
                    : (columns[colIndex - 1] + 5.0);
                // Actual rendered left-label font is 1.6 mm while WrapOperatorFuncText wraps at 2.0 mm (1.25x margin),
                // so scaling the physical boundary by 1.12 still keeps rendered text <= 0.896 * byBoundary strictly clear.
                double byBoundary = (labelRightX - leftLimitX) * 1.12;
                double byPitch = colPitch - 10.0;
                double upper = Math.Min(byPitch, byBoundary);
                double floor = byBoundary < 16.0 ? Math.Max(8.0, byBoundary) : 16.0;
                return Math.Max(floor, upper);
            }

            private static string WrapOperatorFuncText(
                string text,
                double maxWidthMm,
                int preferredMaxLines = 4,
                int hardMaxLines = 6)
            {
                if (String.IsNullOrWhiteSpace(text)) return text ?? "";
                string wrapped = WrapTextToWidth(text, maxWidthMm, 2.0, preferredMaxLines);
                if (EstimateTextWidthMm(wrapped, 2.0) <= maxWidthMm)
                    return wrapped;
                wrapped = WrapTextToWidth(text, maxWidthMm, 2.0, hardMaxLines);
                if (EstimateTextWidthMm(wrapped, 2.0) <= maxWidthMm)
                    return wrapped;
                string[] lines = wrapped.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (EstimateTextWidthMm(lines[i], 2.0) > maxWidthMm)
                        lines[i] = FitTextToSingleLineWidth(lines[i], maxWidthMm, 2.0);
                }
                return String.Join("\n", lines);
            }

            private static void ArrangeOperatorLeftLabels(
                Function function,
                double left,
                double top,
                string wrappedDesc,
                double spacing = 2.8,
                double height = 1.6)
            {
                ArrangeLeftLabels(function, left, top, spacing, height);
                int lines = CountTextLines(wrappedDesc);
                if (lines > 1 && function != null)
                {
                    double targetPartY = top - (1 + lines) * spacing;
                    foreach (var pp in function.PropertyPlacements)
                    {
                        if (pp != null && pp.IsValid && pp.DisplayedProperty.AsInt == 20100)
                        {
                            pp.Location = new PointD(left, targetPartY);
                        }
                    }
                }
            }

            private static void ArrangeAuxLeftText(
                Function function,
                double left,
                double top,
                double height = 1.5)
            {
                if (function == null || !function.IsValid) return;
                if (!function.UseLocalPropertyPlacements) function.SwitchLocalPropertyPlacements(true);
                foreach (var old in function.PropertyPlacements.Where(p =>
                    p != null && p.IsValid && IsOperatorLeftLabelProperty(p.DisplayedProperty.AsInt)).ToArray())
                    old.Remove();
                EplanApiToolkit.AppendProperty(
                    function,
                    Properties.Function.FUNC_TEXT,
                    new PointD(left, top),
                    height,
                    G.TextBase.JustificationType.TopRight);
            }

            private static bool IsCrossReferencePropertyId(int propId)
            {
                return propId == 20017 || propId == 20018 || propId == 20039 ||
                       propId == 20300 || propId == 20301 || propId == 20302 || propId == 20303;
            }

            private static void PositionDeviceBoxCrossReferences(
                Function host,
                double boxLeft,
                double boxBottom,
                double boxTop,
                int funcTextLines = 1)
            {
                if (host == null || !host.IsValid) return;
                if (!host.UseLocalPropertyPlacements) host.SwitchLocalPropertyPlacements(true);

                double refLeft = boxLeft;
                try
                {
                    var bb = host.GetBoundingBox();
                    if (bb != null && bb.Length >= 2)
                    {
                        double bbMinX = bb.Min(pt => pt.X);
                        if (!Double.IsNaN(bbMinX) && !Double.IsInfinity(bbMinX) && bbMinX < refLeft)
                            refLeft = bbMinX;
                    }
                }
                catch (BaseException) { }

                double targetX = refLeft - host.Location.X - 5.5;
                int clampedLines = funcTextLines < 1 ? 1 : funcTextLines;
                double relY = Math.Min(-4.0, 5.0 - (2 + clampedLines) * 2.8);
                double baseY = (boxTop + boxBottom) / 2.0 - host.Location.Y + relY;
                int visibleRow = 0;
                int positionedCount = 0;
                var existing = host.PropertyPlacements.ToArray();
                for (int i = 0; i < existing.Length; i++)
                {
                    var pp = existing[i];
                    if (pp == null || !pp.IsValid) continue;
                    if (!IsCrossReferencePropertyId(pp.DisplayedProperty.AsInt)) continue;
                    pp.LockObject();
                    pp.IsDocked = false;
                    pp.Location = new PointD(targetX, baseY - visibleRow * 2.6);
                    pp.Height = 1.45;
                    pp.Justification = G.TextBase.JustificationType.TopRight;
                    positionedCount++;
                    if (pp.IsVisible) visibleRow++;
                }

                if (positionedCount == 0)
                {
                    EplanApiToolkit.AppendProperty(
                        host,
                        MakePropertyId(20301),
                        new PointD(targetX, baseY),
                        1.45,
                        G.TextBase.JustificationType.TopRight);
                }
            }

            private static string[] ResolveHmiNoteLines(
                OperatorDoorConfig config,
                SchematicDevicePlan hmiPlan,
                string doorLoc)
            {
                return (config.HmiNoteLines != null && config.HmiNoteLines.Length > 0)
                    ? config.HmiNoteLines.Where(l => !String.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToArray()
                    : BuildDefaultHmiNoteLines(config, hmiPlan, doorLoc);
            }

            private static Function TryPlaceHmiVendorMacro(
                Page page,
                OperatorDoorConfig config,
                SchematicDevicePlan dev,
                PointD boxBottomLeft,
                PointD boxTopRight,
                string wrappedDescription = null)
            {
                string candidate = null;
                if (!String.IsNullOrWhiteSpace(config.HmiMacroPath))
                {
                    candidate = ResolveMacroDiskPath(config.HmiMacroPath) ?? config.HmiMacroPath.Trim();
                }
                else if (page != null && page.Project != null && !String.IsNullOrWhiteSpace(dev.Spec.PartNumber))
                {
                    var art = EplanProjectCli.GetOrCreateProjectArticle(
                        page.Project, dev.Spec.PartNumber.Trim(), dev.ArticleVariant);
                    string bound = ReadPropertyString(art.Properties.ARTICLE_MACRO);
                    if (!String.IsNullOrWhiteSpace(bound))
                        candidate = ResolveMacroDiskPath(bound);
                }

                if (String.IsNullOrWhiteSpace(candidate) || !File.Exists(candidate))
                    return null;
                if (!EplanProjectCli.HasMacroVariant(candidate, "1", config.HmiMacroVariant))
                    return null;

                var priorPlacements = new HashSet<string>(
                    page.AllFirstLevelPlacements.Select(p => p.ObjectIdentifier.ToString()),
                    StringComparer.Ordinal);
                var priorFuncs = new HashSet<string>(
                    page.Functions.Select(f => f.ObjectIdentifier.ToString()),
                    StringComparer.Ordinal);
                try
                {
                    var center = new PointD(
                        (boxBottomLeft.X + boxTopRight.X) / 2.0,
                        (boxBottomLeft.Y + boxTopRight.Y) / 2.0);
                    new Insert().WindowMacro(
                        candidate,
                        WindowMacro.Enums.RepresentationType.MultiLine,
                        config.HmiMacroVariant,
                        page,
                        center,
                        Insert.MoveKind.Absolute,
                        WindowMacro.Enums.NumerationMode.None);

                    foreach (var grp in page.AllFirstLevelPlacements.OfType<DmGroup>()
                        .Where(g => !priorPlacements.Contains(g.ObjectIdentifier.ToString())).ToArray())
                    {
                        grp.DeepUnGroup();
                    }

                    EplanApiToolkit.CleanMacroMetadata(
                        page.AllFirstLevelPlacements.Where(p => !priorPlacements.Contains(p.ObjectIdentifier.ToString())),
                        null,
                        null);

                    var added = page.Functions
                        .Where(f => !priorFuncs.Contains(f.ObjectIdentifier.ToString()) &&
                            !(f is ConnectionDefinitionPoint))
                        .ToArray();
                    var host = added.FirstOrDefault(f => f.IsMainFunction) ?? added.FirstOrDefault();
                    if (host == null)
                    {
                        foreach (var p in page.AllFirstLevelPlacements
                            .Where(item => !priorPlacements.Contains(item.ObjectIdentifier.ToString())).ToArray())
                            if (p.IsValid) p.Remove();
                        return null;
                    }

                    host.Name = dev.DeviceTag;
                    host.IsMainFunction = true;
                    host.VisibleName = ShortVisibleTag(dev.DeviceTag);
                    if (host.Name != dev.DeviceTag) host.Name = dev.DeviceTag;
                    string macroDesc = !String.IsNullOrWhiteSpace(wrappedDescription) ? wrappedDescription : dev.Description;
                    if (!String.IsNullOrWhiteSpace(macroDesc))
                        host.Properties.FUNC_TEXT = Localized(macroDesc);
                    AttachArticleSafely(host, dev.Spec.PartNumber, dev.ArticleVariant);
                    return host;
                }
                catch (BaseException)
                {
                    foreach (var p in page.AllFirstLevelPlacements
                        .Where(item => !priorPlacements.Contains(item.ObjectIdentifier.ToString())).ToArray())
                        if (p.IsValid) p.Remove();
                    return null;
                }
            }

            private static void DrawHmiNoteBox(
                Page page,
                string[] lines,
                double doorBoxRight,
                double right,
                double bottom,
                double top,
                double doorBoxTop,
                double topBusY,
                double plannedNoteLeft,
                double plannedNoteRight)
            {
                if (lines == null || lines.Length == 0) return;

                double noteLeft;
                double noteRight;
                if (!Double.IsNaN(plannedNoteLeft) && !Double.IsNaN(plannedNoteRight) &&
                    plannedNoteRight - plannedNoteLeft >= 42.0)
                {
                    noteLeft = plannedNoteLeft;
                    noteRight = plannedNoteRight;
                }
                else
                {
                    noteLeft = Math.Max(doorBoxRight + 8.0, right - 116.0);
                    noteRight = right - 4.0;
                    if (noteRight - noteLeft < 48.0)
                    {
                        noteLeft = doorBoxRight + 4.0;
                        if (noteRight - noteLeft < 42.0) return;
                    }
                }

                double titleHeight = 2.0;
                double lineHeight = 1.5;
                double headerBand = 7.5;
                double lineStep = 5.2;
                double boxHeight = headerBand + lines.Length * lineStep + 4.0;
                double noteTop = Math.Min(topBusY - 4.0, Math.Max(doorBoxTop + 12.0, bottom + boxHeight + 8.0));
                if (noteTop > top - 4.0) noteTop = top - 4.0;
                double noteBottom = noteTop - boxHeight;
                if (noteBottom < bottom + 2.0)
                {
                    noteBottom = bottom + 2.0;
                    if (noteTop - noteBottom < 18.0) return;
                }

                var frame = new G.Rectangle();
                frame.Create(page);
                frame.SetArea(new PointD(noteLeft, noteBottom), new PointD(noteRight, noteTop));
                frame.Pen = new G.Pen(7, 0, 1.0, 0.18, frame.Pen.LineEndType);

                double dividerY = noteTop - headerBand;
                var divider = new G.Line();
                divider.Create(page, new PointD(noteLeft, dividerY), new PointD(noteRight, dividerY));
                divider.Pen = new G.Pen(7, 0, 1.0, 0.13, divider.Pen.LineEndType);

                var titleLabel = AddZoneLabel(
                    page,
                    "触摸屏组态与安装说明",
                    new PointD(noteLeft + 3.0, noteTop - 2.2),
                    titleHeight);
                titleLabel.Justification = G.TextBase.JustificationType.TopLeft;

                double cursorY = dividerY - 2.6;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (cursorY - lineHeight < noteBottom + 1.0) break;
                    var rowLabel = AddZoneLabel(page, lines[i], new PointD(noteLeft + 3.0, cursorY), lineHeight);
                    rowLabel.Justification = G.TextBase.JustificationType.TopLeft;
                    cursorY -= lineStep;
                }
            }

            private static string[] BuildDefaultHmiNoteLines(
                OperatorDoorConfig config,
                SchematicDevicePlan hmiPlan,
                string doorLoc)
            {
                string model = !String.IsNullOrWhiteSpace(hmiPlan.Spec.PartNumber)
                    ? hmiPlan.Spec.PartNumber.Trim()
                    : hmiPlan.Description;
                string ip = !String.IsNullOrWhiteSpace(hmiPlan.Spec.IpAddress)
                    ? hmiPlan.Spec.IpAddress.Trim()
                    : "待按网络表配置";
                string cable = !String.IsNullOrWhiteSpace(config.DoorCableTag)
                    ? ShortVisibleTag(config.DoorCableTag) +
                      (String.IsNullOrWhiteSpace(config.DoorCableType) ? "" : " (" + config.DoorCableType.Trim() + ")")
                    : "独立柜门电源与以太网跳线";
                string powerBranch = hmiPlan.PositiveNet + " / " + hmiPlan.ZeroNet +
                    (hmiPlan.HasSupplyBreaker
                        ? "（经 " + ShortVisibleTag(hmiPlan.Spec.SupplyBreakerTag) + " 保护）"
                        : "");
                var mech = ResolveMechanicalDevice(hmiPlan.Spec, 0);
                string cutout = String.Format(
                    CultureInfo.InvariantCulture,
                    "+{0} 柜门开孔 {1:0.##}×{2:0.##} mm（见 +{0}/{3}）",
                    doorLoc,
                    mech.CutoutWidthMm,
                    mech.CutoutHeightMm,
                    config.DoorLayoutPage);
                string supplyHeading;
                if (hmiPlan.Is24VdcSupply)
                    supplyHeading = "24V 供电";
                else if (!String.IsNullOrWhiteSpace(hmiPlan.SupplyVoltageLabel))
                    supplyHeading = hmiPlan.SupplyVoltageLabel + " 供电";
                else if (hmiPlan.IsAcSupply)
                    supplyHeading = "交流供电";
                else
                    supplyHeading = "电源供电";
                return new[]
                {
                    "· 设备型号：" + model,
                    "· 固定 IP：" + ip,
                    "· 柜门线缆：" + cable,
                    "· " + supplyHeading + "：" + powerBranch,
                    "· 安装开孔：" + cutout
                };
            }

            // =========================================================================
            // Door Front Layout & Cutout Page (/805)
            // =========================================================================

            private static double ReadPropertyNumber(PropertyValue value)
            {
                try
                {
                    if (value == null || value.IsEmpty) return 0.0;
                    double n = (double)value;
                    return Double.IsNaN(n) || Double.IsInfinity(n) ? 0.0 : n;
                }
                catch (BaseException) { return 0.0; }
                catch (InvalidCastException) { return 0.0; }
            }

            private static string ReadPropertyString(PropertyValue value)
            {
                try { return value == null || value.IsEmpty ? "" : ((string)value ?? ""); }
                catch (BaseException) { return ""; }
                catch (InvalidCastException)
                {
                    try { return value.ToString() ?? ""; }
                    catch (BaseException) { return ""; }
                }
            }

            private static FramePaperMetrics MeasureFramePaperArea(Page page)
            {
                double savedScale = ReadPropertyNumber(page.Properties.PAGE_SCALE);
                if (savedScale <= 0.0) savedScale = 1.0;
                page.Properties.PAGE_SCALE = 1.0;

                PointD paper;
                try { paper = page.PlotFrame.Size; }
                catch (BaseException) { paper = new PointD(420.0, 297.0); }
                catch (NullReferenceException) { paper = new PointD(420.0, 297.0); }
                if (!(paper.X > 0.0 && paper.Y > 0.0) || Double.IsInfinity(paper.X) || Double.IsInfinity(paper.Y))
                    paper = new PointD(420.0, 297.0);

                double[] verified = null;
                try { verified = EplanProjectCli.VerifiedDrawingBounds(page); }
                catch (BaseException) { }
                catch (InvalidOperationException) { }
                page.Properties.PAGE_SCALE = savedScale;

                if (verified != null && verified.Length == 4 &&
                    verified[2] > verified[0] + 50.0 && verified[3] > verified[1] + 50.0)
                {
                    return new FramePaperMetrics
                    {
                        OriginXPaper = verified[0],
                        OriginYPaper = verified[1],
                        WidthPaper = verified[2] - verified[0],
                        HeightPaper = verified[3] - verified[1],
                        SheetWidthPaper = paper.X,
                        SheetHeightPaper = paper.Y,
                        HasVerifiedBounds = true
                    };
                }

                double leftMargin = Math.Min(16.0, paper.X * 0.05);
                double rightMargin = Math.Min(16.0, paper.X * 0.05);
                double bottomMargin = Math.Min(38.0, paper.Y * 0.14);
                double topMargin = Math.Min(12.0, paper.Y * 0.05);
                return new FramePaperMetrics
                {
                    OriginXPaper = leftMargin,
                    OriginYPaper = bottomMargin,
                    WidthPaper = Math.Max(100.0, paper.X - leftMargin - rightMargin),
                    HeightPaper = Math.Max(80.0, paper.Y - bottomMargin - topMargin),
                    SheetWidthPaper = paper.X,
                    SheetHeightPaper = paper.Y,
                    HasVerifiedBounds = false
                };
            }

            private static IEnumerable<Placement> FlattenPlacements(IEnumerable<Placement> items)
            {
                if (items == null) yield break;
                foreach (var item in items)
                {
                    if (item == null || !item.IsValid) continue;
                    var group = item as DmGroup;
                    if (group == null) yield return item;
                    else
                    {
                        foreach (var child in FlattenPlacements(group.SubPlacements))
                            yield return child;
                    }
                }
            }

            private static bool IsBadDoorImage(G.Image image, Project project, string macroFolder)
            {
                try
                {
                    string raw = image.FileName;
                    if (String.IsNullOrWhiteSpace(raw)) return true;
                    string path = PathMap.SubstitutePath(raw);
                    string edb = project.ProjectDirectoryPath ?? "";
                    var sources = Path.IsPathRooted(path)
                        ? new[] { path }
                        : new[]
                        {
                            String.IsNullOrWhiteSpace(macroFolder) ? null : Path.Combine(macroFolder, path),
                            Path.Combine(edb, path),
                            Path.Combine(edb, "Images", path),
                            Path.Combine(edb, "DOC", path),
                            Path.Combine(PathMap.SubstitutePath("$(MD_IMG)"), path)
                        };
                    string actual = sources.FirstOrDefault(p => !String.IsNullOrWhiteSpace(p) && File.Exists(p));
                    if (actual == null || new FileInfo(actual).Length == 0) return true;
                    var pixels = image.GetPhysicalDimensionOfImage(actual);
                    return !(pixels.X > 0 && pixels.Y > 0 &&
                        image.PhysicalDimension.X > 0 && image.PhysicalDimension.Y > 0);
                }
                catch (BaseException) { return true; }
                catch (IOException) { return true; }
                catch (UnauthorizedAccessException) { return true; }
                catch (ArgumentException) { return true; }
                catch (NotSupportedException) { return true; }
            }

            private static string ResolveMacroDiskPath(string raw)
            {
                if (String.IsNullOrWhiteSpace(raw)) return null;
                try
                {
                    string expanded = PathMap.SubstitutePath(raw.Trim());
                    if (String.IsNullOrWhiteSpace(expanded)) return null;
                    if (!Path.IsPathRooted(expanded))
                        expanded = Path.Combine(PathMap.SubstitutePath("$(MD_MACROS)"), expanded);
                    return Path.GetFullPath(expanded);
                }
                catch (BaseException) { return null; }
                catch (ArgumentException) { return null; }
                catch (NotSupportedException) { return null; }
                catch (IOException) { return null; }
            }

            private static string SafeMacroFileName(string name)
            {
                if (String.IsNullOrWhiteSpace(name)) return null;
                string trimmed = name.Trim();
                if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    trimmed != Path.GetFileName(trimmed))
                    return null;
                return trimmed;
            }

            private static string ComputeFileSha256(string path)
            {
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(path))
                    return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            }

            private static bool TryValidateHealthyDoorMacro(
                Project project,
                string rawPath,
                string imageRoot,
                out ResolvedDoorMacro resolved)
            {
                resolved = null;
                string fullPath = ResolveMacroDiskPath(rawPath);
                if (String.IsNullOrWhiteSpace(fullPath) || !File.Exists(fullPath))
                    return false;
                if (!EplanProjectCli.HealthyPanelMacro(fullPath, new[] { 0 }, PathMap.SubstitutePath, imageRoot))
                    return false;
                try
                {
                    using (var macro = new WindowMacro())
                    {
                        var rt = WindowMacro.Enums.RepresentationType.ArticlePlacement;
                        macro.Open(fullPath, project, rt, 0, false);
                        if (macro.RepresentationType != rt || macro.Objects.Length == 0)
                            return false;
                        var size = macro.Size;
                        if (!(size.X > 0.0 && size.Y > 0.0) || Double.IsInfinity(size.X) || Double.IsInfinity(size.Y))
                            return false;
                        var flat = FlattenPlacements(macro.Objects).ToArray();
                        string folder = Path.GetDirectoryName(fullPath);
                        if (flat.OfType<G.Image>().Any(img => IsBadDoorImage(img, project, folder)))
                            return false;
                        resolved = new ResolvedDoorMacro
                        {
                            Path = fullPath,
                            Directory = folder,
                            Sha256 = ComputeFileSha256(fullPath),
                            WidthMm = size.X,
                            HeightMm = size.Y,
                            IsVectorFallback = false
                        };
                        return true;
                    }
                }
                catch (BaseException) { return false; }
                catch (InvalidOperationException) { return false; }
                catch (ArgumentException) { return false; }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }

            private static List<EplanApiToolkit.DxfEntity> BuildDoorFaceplateEntities(
                OperatorDeviceKind kind, double width, double height)
            {
                var entities = new List<EplanApiToolkit.DxfEntity>();
                Action<double, double, double, double, short, double> addLine =
                    (x1, y1, x2, y2, color, lw) =>
                        entities.Add(new EplanApiToolkit.DxfEntity
                        {
                            Type = "LINE",
                            Points = new[] { new PointD(x1, y1), new PointD(x2, y2) },
                            ColorId = color,
                            LineWidth = lw
                        });
                Action<double, double, double, double, short, double> addRect =
                    (x, y, w, h, color, lw) =>
                    {
                        addLine(x, y, x + w, y, color, lw);
                        addLine(x + w, y, x + w, y + h, color, lw);
                        addLine(x + w, y + h, x, y + h, color, lw);
                        addLine(x, y + h, x, y, color, lw);
                    };
                Action<double, double, double, short, double> addCircle =
                    (cx, cy, r, color, lw) =>
                    {
                        if (r >= 0.4 && cx - r >= 0.0 && cx + r <= width && cy - r >= 0.0 && cy + r <= height)
                        {
                            entities.Add(new EplanApiToolkit.DxfEntity
                            {
                                Type = "CIRCLE",
                                Points = new[] { new PointD(cx, cy) },
                                Radius = r,
                                ColorId = color,
                                LineWidth = lw
                            });
                        }
                    };

                double cx0 = width / 2.0;
                double cy0 = height / 2.0;
                double minDim = Math.Min(width, height);

                // Exact outer faceplate envelope [0, 0]..[width, height].
                addRect(0.0, 0.0, width, height, 7, 0.25);

                if (kind == OperatorDeviceKind.HmiPanel)
                {
                    double bezelX = Math.Min(12.0, width * 0.08);
                    double bezelY = Math.Min(12.0, height * 0.10);
                    if (width - 2.0 * bezelX > 4.0 && height - 2.0 * bezelY > 4.0)
                    {
                        addRect(bezelX, bezelY, width - 2.0 * bezelX, height - 2.0 * bezelY, 7, 0.18);
                        double scrX = bezelX + Math.Min(6.0, width * 0.04);
                        double scrY = bezelY + Math.Min(8.0, height * 0.06);
                        double scrW = width - 2.0 * scrX;
                        double scrH = height - 2.0 * scrY;
                        if (scrW > 4.0 && scrH > 4.0)
                            addRect(scrX, scrY, scrW, scrH, 5, 0.18);
                    }
                    double ledR = Math.Min(2.0, minDim * 0.02);
                    addCircle(width * 0.88, height * 0.06, ledR, 3, 0.18);
                    addCircle(width * 0.82, height * 0.06, ledR, 1, 0.18);
                }
                else if (kind == OperatorDeviceKind.PanelMeter)
                {
                    double pad = Math.Min(6.0, minDim * 0.08);
                    addRect(pad, pad, width - 2.0 * pad, height - 2.0 * pad, 7, 0.18);
                    addRect(pad + width * 0.08, height * 0.45, width - 2.0 * (pad + width * 0.08), height * 0.36, 5, 0.18);
                    double keyW = (width - 2.0 * pad) * 0.18;
                    double keyH = Math.Min(8.0, height * 0.12);
                    for (int k = 0; k < 3; k++)
                    {
                        double kx = pad + (k + 0.5) * ((width - 2.0 * pad) / 3.0) - keyW / 2.0;
                        addRect(kx, height * 0.18, keyW, keyH, 7, 0.14);
                    }
                }
                else if (kind == OperatorDeviceKind.EmergencyStop)
                {
                    double outerR = minDim * 0.44;
                    double innerR = minDim * 0.30;
                    addCircle(cx0, cy0, outerR, 1, 0.25);
                    addCircle(cx0, cy0, innerR, 1, 0.18);
                    addLine(cx0 - innerR * 0.6, cy0, cx0 + innerR * 0.6, cy0, 1, 0.14);
                    addLine(cx0, cy0 - innerR * 0.6, cx0, cy0 + innerR * 0.6, 1, 0.14);
                }
                else if (kind == OperatorDeviceKind.SelectorSwitch)
                {
                    double outerR = minDim * 0.44;
                    double innerR = minDim * 0.32;
                    addCircle(cx0, cy0, outerR, 7, 0.22);
                    addCircle(cx0, cy0, innerR, 7, 0.18);
                    double lever = innerR * 0.85;
                    addLine(cx0 - lever * 0.7, cy0 - lever * 0.7, cx0 + lever * 0.7, cy0 + lever * 0.7, 7, 0.25);
                    addLine(cx0 - lever * 0.5, cy0 + lever * 0.5, cx0 + lever * 0.5, cy0 - lever * 0.5, 5, 0.14);
                }
                else if (kind == OperatorDeviceKind.StackLight)
                {
                    addCircle(cx0, cy0, minDim * 0.44, 7, 0.22);
                    addCircle(cx0, cy0, minDim * 0.30, 5, 0.18);
                    addCircle(cx0, cy0, minDim * 0.14, 1, 0.18);
                    addLine(cx0 - minDim * 0.36, cy0, cx0 + minDim * 0.36, cy0, 7, 0.14);
                    addLine(cx0, cy0 - minDim * 0.36, cx0, cy0 + minDim * 0.36, 7, 0.14);
                }
                else
                {
                    // PushButtonNO, PushButtonNC, IlluminatedButton, PilotLamp.
                    double outerR = minDim * 0.44;
                    double innerR = minDim * 0.32;
                    addCircle(cx0, cy0, outerR, 7, 0.22);
                    addCircle(cx0, cy0, innerR, 5, 0.18);
                    if (kind == OperatorDeviceKind.PilotLamp || kind == OperatorDeviceKind.IlluminatedButton)
                    {
                        double diag = innerR * 0.68;
                        addLine(cx0 - diag, cy0 - diag, cx0 + diag, cy0 + diag, 5, 0.14);
                        addLine(cx0 - diag, cy0 + diag, cx0 + diag, cy0 - diag, 5, 0.14);
                    }
                    else
                    {
                        addCircle(cx0, cy0, minDim * 0.16, 7, 0.14);
                    }
                }

                return entities;
            }

            private static void CleanGeneratedMacroXml(string path)
            {
                var doc = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
                using (var reader = XmlReader.Create(path, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null
                }))
                {
                    doc.Load(reader);
                }
                var root = doc.DocumentElement;
                if (root == null || root.Name != "EplanPxfRoot")
                    throw new InvalidDataException("EPLAN did not produce a valid WindowMacro XML file.");
                foreach (XmlElement element in root.SelectNodes("self::*|.//*"))
                {
                    if (element.HasAttribute("SourceProject")) element.SetAttribute("SourceProject", "");
                    if (element.HasAttribute("Source")) element.SetAttribute("Source", "");
                }
                string metadata = ".//MacroVariant/O14|.//MacroVariant/O4/P11|.//MacroVariant/O4/P49|.//MacroVariant/ESymLib";
                foreach (XmlNode node in root.SelectNodes(metadata).Cast<XmlNode>().ToArray())
                    node.ParentNode.RemoveChild(node);
                foreach (XmlElement graphic in root.SelectNodes(".//MacroVariant/O4/*").Cast<XmlElement>()
                    .Where(el => el.Name == "O30" || el.Name == "O31" || el.Name == "O32"))
                {
                    graphic.SetAttribute("A414", "0");
                    graphic.SetAttribute("A415", "L");
                    graphic.SetAttribute("A416", "0");
                }
                doc.Save(path);
            }

            private static ResolvedDoorMacro CreateProceduralDoorFaceplateMacro(
                Project project,
                OperatorDeviceKind kind,
                double widthMm,
                double heightMm)
            {
                string rootDir = String.IsNullOrWhiteSpace(project.ProjectDirectoryPath)
                    ? Path.Combine(Path.GetTempPath(), "EplanDoorMacros")
                    : Path.Combine(project.ProjectDirectoryPath, "DOC", "DoorMacros");
                Directory.CreateDirectory(rootDir);

                string key = String.Format(CultureInfo.InvariantCulture,
                    "door-faceplate-v1|{0}|{1}|{2:R}|{3:R}",
                    typeof(WindowMacro).Assembly.FullName, kind.ToString(), widthMm, heightMm);
                string hash;
                using (var sha = SHA256.Create())
                    hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key)))
                        .Replace("-", "").ToLowerInvariant();
                string file = Path.Combine(rootDir, hash + ".ema");

                ResolvedDoorMacro existing;
                if (File.Exists(file) &&
                    TryValidateHealthyDoorMacro(project, file, null, out existing) &&
                    Math.Abs(existing.WidthMm - widthMm) <= 0.05 &&
                    Math.Abs(existing.HeightMm - heightMm) <= 0.05)
                {
                    existing.IsVectorFallback = true;
                    return existing;
                }

                string staged = Path.Combine(rootDir, Guid.NewGuid().ToString("N") + ".ema");
                var tempPage = new Page();
                try
                {
                    tempPage.Create(project, DocumentTypeManager.DocumentType.PanelLayout, new PagePropertyList());
                    tempPage.Properties.PAGE_SCALE = 1;
                    var entities = BuildDoorFaceplateEntities(kind, widthMm, heightMm);
                    var placements = EplanApiToolkit.RenderDxfGeometry(tempPage, entities, new PointD(0.0, 0.0), 1.0).ToArray();
                    var rt = WindowMacro.Enums.RepresentationType.ArticlePlacement;
                    var desc = new MultiLangString();
                    desc.AddString(ISOCode.Language.L___, "Door faceplate");
                    using (var macro = new WindowMacro())
                        macro.Create(staged, rt, 0, placements, desc, new PointD(0.0, 0.0));
                    CleanGeneratedMacroXml(staged);

                    ResolvedDoorMacro checkedMacro;
                    if (!TryValidateHealthyDoorMacro(project, staged, null, out checkedMacro))
                        throw new InvalidDataException("Generated procedural door faceplate macro failed RT=6 health check.");

                    if (File.Exists(file)) File.Delete(file);
                    File.Move(staged, file);
                    checkedMacro.Path = file;
                    checkedMacro.Directory = rootDir;
                    checkedMacro.Sha256 = ComputeFileSha256(file);
                    checkedMacro.IsVectorFallback = true;
                    return checkedMacro;
                }
                finally
                {
                    try { if (tempPage.IsValid) tempPage.Remove(); }
                    finally { if (File.Exists(staged)) File.Delete(staged); }
                }
            }

            private static ResolvedDoorMacro ResolveDoorArticleMacro(
                Project project,
                string partNr,
                string partVar,
                OperatorDeviceKind kind,
                double faceWidthMm,
                double faceHeightMm,
                string macroDirectory,
                bool allowProceduralFallback)
            {
                var article = EplanProjectCli.GetOrCreateProjectArticle(project, partNr, partVar);
                string boundPrimary = ReadPropertyString(article.Properties.ARTICLE_MACRO);
                string boundGroup = ReadPropertyString(article.Properties.ARTICLE_GROUPSYMBOLMACRO);
                if (String.IsNullOrWhiteSpace(boundPrimary) && String.IsNullOrWhiteSpace(boundGroup))
                {
                    try
                    {
                        if (article.LoadFromMasterdata())
                        {
                            boundPrimary = ReadPropertyString(article.Properties.ARTICLE_MACRO);
                            boundGroup = ReadPropertyString(article.Properties.ARTICLE_GROUPSYMBOLMACRO);
                        }
                    }
                    catch (BaseException) { }
                    catch (ApplicationException) { }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                string orderNr = ReadPropertyString(article.Properties.ARTICLE_ORDERNR);
                string imageRoot = PathMap.SubstitutePath("$(MD_IMG)");

                // Tier 1: Bound RT=6 macro on project article.
                ResolvedDoorMacro resolved;
                var boundCandidates = new[] { boundPrimary, boundGroup }
                    .Where(s => !String.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                for (int i = 0; i < boundCandidates.Length; i++)
                {
                    if (TryValidateHealthyDoorMacro(project, boundCandidates[i], imageRoot, out resolved))
                    {
                        BindDoorArticleMacro(article, resolved, boundGroup, false);
                        return resolved;
                    }
                }

                // Tier 2: MacroDirectory lookup (<partNr>.ema / <orderNr>.ema).
                if (!String.IsNullOrWhiteSpace(macroDirectory) && Directory.Exists(macroDirectory))
                {
                    string dirFull = Path.GetFullPath(macroDirectory);
                    string varSuffix = String.Equals(partVar, "1", StringComparison.OrdinalIgnoreCase) ? "" : "-" + partVar;
                    var candidates = new List<string>();
                    string safePart = SafeMacroFileName(partNr);
                    string safeOrder = SafeMacroFileName(orderNr);
                    if (safePart != null)
                    {
                        if (varSuffix.Length > 0) candidates.Add(Path.Combine(dirFull, safePart + varSuffix + ".ema"));
                        candidates.Add(Path.Combine(dirFull, safePart + ".ema"));
                    }
                    if (safeOrder != null && !String.Equals(safeOrder, safePart, StringComparison.OrdinalIgnoreCase))
                    {
                        if (varSuffix.Length > 0) candidates.Add(Path.Combine(dirFull, safeOrder + varSuffix + ".ema"));
                        candidates.Add(Path.Combine(dirFull, safeOrder + ".ema"));
                    }
                    foreach (string cand in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        if (!File.Exists(cand)) continue;
                        if (TryValidateHealthyDoorMacro(project, cand, imageRoot, out resolved))
                        {
                            BindDoorArticleMacro(article, resolved, boundGroup, false);
                            return resolved;
                        }
                    }
                }

                // Hard gate: never silently fall back to procedural vector macros unless explicitly authorized.
                if (!allowProceduralFallback)
                    return null;

                // Tier 3: Procedural pure-vector RT=6 faceplate macro matching exact FaceWidthMm x FaceHeightMm.
                resolved = CreateProceduralDoorFaceplateMacro(project, kind, faceWidthMm, faceHeightMm);
                BindDoorArticleMacro(article, resolved, boundGroup, true);
                return resolved;
            }

            private static void BindDoorArticleMacro(
                Article article,
                ResolvedDoorMacro resolved,
                string previousGroupMacro,
                bool forcePrimary)
            {
                string bindingPath = resolved.Path;
                if (!String.Equals(previousGroupMacro, bindingPath, StringComparison.OrdinalIgnoreCase))
                    article.Properties.ARTICLE_GROUPSYMBOLMACRO = bindingPath;
                string primary = ReadPropertyString(article.Properties.ARTICLE_MACRO);
                if (String.IsNullOrWhiteSpace(primary) || forcePrimary)
                    article.Properties.ARTICLE_MACRO = bindingPath;
                if (ReadPropertyNumber(article.Properties.ARTICLE_WIDTH) <= 0.0)
                    article.Properties.ARTICLE_WIDTH = resolved.WidthMm;
                if (ReadPropertyNumber(article.Properties.ARTICLE_HEIGHT) <= 0.0)
                    article.Properties.ARTICLE_HEIGHT = resolved.HeightMm;
            }

            private static Function FindProjectMainFunction(
                Project project,
                string deviceTag,
                Dictionary<string, Function> createdMainByTag)
            {
                Function found;
                if (createdMainByTag != null && createdMainByTag.TryGetValue(deviceTag, out found) &&
                    found != null && found.IsValid)
                    return found;
                if (project.Pages == null) return null;
                foreach (var p in project.Pages)
                {
                    if (p == null || !p.IsValid || p.PageType == DocumentTypeManager.DocumentType.PanelLayout)
                        continue;
                    if (p.Functions == null) continue;
                    foreach (var fn in p.Functions)
                    {
                        if (fn == null || !fn.IsValid || !fn.IsMainFunction) continue;
                        if (String.Equals(fn.Name, deviceTag, StringComparison.OrdinalIgnoreCase))
                            return fn;
                    }
                }
                return null;
            }

            private static string ResolveDoorCutoutCalloutText(
                PlannedDoorCutout cutout,
                double minRowPitchMm,
                int colIndexInRow,
                double availGapBelowMm,
                int scale,
                out double offsetBelowModel,
                out double fontHeightModel)
            {
                offsetBelowModel = 1.2 * scale;
                fontHeightModel = 1.05 * scale;
                if (cutout == null || String.IsNullOrWhiteSpace(cutout.CutoutCallout))
                    return "";

                double pitchPaper = scale > 0 ? minRowPitchMm / scale : Double.PositiveInfinity;
                if (pitchPaper >= 9.0)
                    return cutout.CutoutCallout;

                string compact;
                if (cutout.CutoutShape == DoorCutoutShape.Circular)
                    compact = String.Format(CultureInfo.InvariantCulture, "Ø{0:0.##}", cutout.CutoutWidthMm);
                else if (cutout.CutoutShape == DoorCutoutShape.Rectangular)
                    compact = String.Format(CultureInfo.InvariantCulture, "{0:0.##}×{1:0.##}", cutout.CutoutWidthMm, cutout.CutoutHeightMm);
                else
                    compact = cutout.CutoutCallout;

                if (pitchPaper < 6.0)
                {
                    fontHeightModel = 0.88 * scale;
                    if ((colIndexInRow % 2) == 1)
                    {
                        double desiredStagger = 1.7 * scale;
                        if (!Double.IsPositiveInfinity(availGapBelowMm))
                            desiredStagger = Math.Min(desiredStagger, Math.Max(0.6 * scale, availGapBelowMm - fontHeightModel - 0.25 * scale));
                        offsetBelowModel = desiredStagger;
                    }
                    else
                    {
                        offsetBelowModel = 0.6 * scale;
                    }
                }
                else
                {
                    fontHeightModel = 0.95 * scale;
                }

                return compact;
            }

            private static void DrawDoorCutoutAndCallout(
                Page page,
                PlannedDoorCutout cutout,
                double absCenterX,
                double absCenterY,
                int scale,
                double minRowPitchMm,
                int colIndexInRow,
                double availGapBelowMm)
            {
                if (cutout.CutoutShape == DoorCutoutShape.Rectangular)
                {
                    double halfW = cutout.CutoutWidthMm / 2.0;
                    double halfH = cutout.CutoutHeightMm / 2.0;
                    EplanApiToolkit.DashedRectC(
                        page,
                        new PointD(absCenterX - halfW, absCenterY - halfH),
                        new PointD(absCenterX + halfW, absCenterY + halfH),
                        1,
                        0.18,
                        2.0 * scale,
                        1.2 * scale);

                    double crossExtend = Math.Min(4.0, Math.Min(halfW, halfH) * 0.25);
                    DrawCenterLine(page, new PointD(absCenterX - halfW - crossExtend, absCenterY),
                        new PointD(absCenterX + halfW + crossExtend, absCenterY));
                    DrawCenterLine(page, new PointD(absCenterX, absCenterY - halfH - crossExtend),
                        new PointD(absCenterX, absCenterY + halfH + crossExtend));
                }
                else if (cutout.CutoutShape == DoorCutoutShape.Circular)
                {
                    double radius = cutout.CutoutWidthMm / 2.0;
                    var circle = new G.Arc();
                    circle.Create(page);
                    circle.SetCircle(new PointD(absCenterX, absCenterY), radius);
                    circle.Pen = new G.Pen(1, 0, 1.0, 0.18, circle.Pen.LineEndType);

                    double ext = radius + 3.0;
                    DrawCenterLine(page, new PointD(absCenterX - ext, absCenterY), new PointD(absCenterX + ext, absCenterY));
                    DrawCenterLine(page, new PointD(absCenterX, absCenterY - ext), new PointD(absCenterX, absCenterY + ext));
                }

                double offsetBelowModel;
                double fontHeightModel;
                string calloutText = ResolveDoorCutoutCalloutText(
                    cutout, minRowPitchMm, colIndexInRow, availGapBelowMm, scale,
                    out offsetBelowModel, out fontHeightModel);
                if (!String.IsNullOrWhiteSpace(calloutText))
                {
                    double textY = absCenterY - cutout.FaceHeightMm / 2.0 - offsetBelowModel;
                    var callout = AddZoneLabel(page, calloutText, new PointD(absCenterX, textY), fontHeightModel);
                    callout.Justification = G.TextBase.JustificationType.TopCenter;
                }
            }

            private static void DrawCenterLine(Page page, PointD start, PointD end)
            {
                var line = new G.Line();
                line.Create(page, start, end);
                line.Pen = new G.Pen(4, 0, 1.0, 0.13, line.Pen.LineEndType);
            }

            private static void FormatDoorLegendCaptions(
                List<Function> doorPlacements,
                PlannedDoorCutout[] cutouts,
                int scale)
            {
                for (int i = 0; i < doorPlacements.Count; i++)
                {
                    var ap = doorPlacements[i];
                    var cutout = cutouts[i];
                    ap.Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID = cutout.LegendNumber.ToString(CultureInfo.InvariantCulture);

                    ap.SwitchLocalPropertyPlacements(true);
                    var existing = ap.PropertyPlacements.ToArray();
                    for (int k = 0; k < existing.Length; k++)
                    {
                        if (!existing[k].IsValid) continue;
                        existing[k].LockObject();
                        existing[k].IsDocked = false;
                        existing[k].Remove();
                    }

                    var box = ap.GetBoundingBox();
                    double centerX = box != null && box.Length >= 2
                        ? (box.Min(pt => pt.X) + box.Max(pt => pt.X)) / 2.0
                        : ap.Location.X;
                    double topY = box != null && box.Length >= 2
                        ? box.Max(pt => pt.Y)
                        : ap.Location.Y + cutout.FaceHeightMm / 2.0;

                    var caption = new G.PropertyPlacement();
                    caption.Create(ap, Properties.Function.FUNC_ARTICLEPLACEMENT_CAPTIONID);
                    caption.IsDocked = false;
                    caption.IsVisible = true;
                    caption.Rotation = 0.0;
                    caption.Height = CaptionHeightMm;
                    caption.Justification = G.TextBase.JustificationType.BottomCenter;
                    caption.Location = new PointD(
                        centerX - ap.Location.X,
                        topY + 0.6 * scale - ap.Location.Y);
                }
            }

            private static void RenderDoorLayoutPage(
                Project project,
                string plant,
                string doorLoc,
                OperatorDoorConfig config,
                Dictionary<string, Function> createdMainByTag,
                out Page doorPage,
                out DoorLayoutPlan renderedPlan,
                out Function[] placedArray)
            {
                // Validate DXF overlay parameters and existence before creating the page or running macro checks.
                if (!String.IsNullOrWhiteSpace(config.DxfOverlayPath))
                {
                    RequirePositiveFinite(config.DxfOverlayScale, "DxfOverlayScale");
                    if (!IsFinitePoint(config.DxfOverlayOffset))
                        throw new ArgumentException("DxfOverlayOffset must have finite coordinates.", "config");
                    if (!File.Exists(config.DxfOverlayPath))
                        throw new FileNotFoundException("Door DXF overlay file was not found: " + config.DxfOverlayPath, config.DxfOverlayPath);
                }

                // Map specs by DeviceTag and pre-resolve ALL RT=6 door macros BEFORE creating /805 page.
                var specByTag = new Dictionary<string, OperatorDoorDeviceSpec>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < config.Devices.Length; i++)
                    specByTag[config.Devices[i].DeviceTag.Trim()] = config.Devices[i];

                var initialMetrics = MeasureProjectFrameMetrics(project);
                var prePlan = PlanDoorLayoutWithMetrics(config, initialMetrics);
                var macroCache = new Dictionary<string, ResolvedDoorMacro>(StringComparer.OrdinalIgnoreCase);
                var missingDoorMacros = new List<string>();
                var missingDoorMacroSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < prePlan.Cutouts.Length; i++)
                {
                    var cutout = prePlan.Cutouts[i];
                    var spec = specByTag[cutout.DeviceTag];
                    string partVar = String.IsNullOrWhiteSpace(spec.ArticleVariant) ? "1" : spec.ArticleVariant.Trim();
                    string partNr = String.IsNullOrWhiteSpace(spec.PartNumber)
                        ? "DOOR-" + cutout.ShortTag
                        : spec.PartNumber.Trim();
                    string cacheKey = String.Format(CultureInfo.InvariantCulture,
                        "{0}|{1}|{2}|{3:R}|{4:R}|{5}",
                        partNr, partVar, spec.Kind.ToString(), cutout.FaceWidthMm, cutout.FaceHeightMm,
                        config.AllowProceduralFallback ? "1" : "0");
                    ResolvedDoorMacro macro;
                    if (!macroCache.TryGetValue(cacheKey, out macro))
                    {
                        macro = ResolveDoorArticleMacro(
                            project,
                            partNr,
                            partVar,
                            spec.Kind,
                            cutout.FaceWidthMm,
                            cutout.FaceHeightMm,
                            config.MacroDirectory,
                            config.AllowProceduralFallback);
                        macroCache[cacheKey] = macro;
                    }
                    if (macro == null)
                    {
                        string missingEntry = cutout.DeviceTag + " (" + partNr + ")";
                        if (missingDoorMacroSet.Add(missingEntry))
                            missingDoorMacros.Add(missingEntry);
                    }
                }

                if (missingDoorMacros.Count > 0)
                {
                    throw new InvalidOperationException(
                        "MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED: The following door devices lack verified RT=6 vendor macros: " +
                        String.Join(", ", missingDoorMacros.ToArray()) +
                        ". Ask the user whether to provide official macros, swap to in-stock models, or explicitly authorize AI datasheet-based vector drawing (AllowProceduralFallback = true).");
                }

                if (!String.IsNullOrWhiteSpace(config.LegendForm))
                    EplanProjectCli.EnsurePanelLegendForm(project, config.LegendForm);

                string pageTitle = String.IsNullOrWhiteSpace(config.DoorLayoutTitle)
                    ? "柜门正面布置与开孔图"
                    : config.DoorLayoutTitle.Trim();

                doorPage = CreatePage(
                    project,
                    plant,
                    doorLoc,
                    config.DoorLayoutPage.ToString(CultureInfo.InvariantCulture),
                    pageTitle,
                    DocumentTypeManager.DocumentType.PanelLayout,
                    config.Frame,
                    1.0);

                var frameMetrics = MeasureFramePaperArea(doorPage);
                try
                {
                    renderedPlan = PlanDoorLayoutWithMetrics(config, frameMetrics);
                }
                catch
                {
                    if (doorPage != null && doorPage.IsValid) doorPage.Remove();
                    throw;
                }
                int scale = renderedPlan.Scale;
                doorPage.Properties.PAGE_SCALE = scale;

                double frameTopPaper = frameMetrics.OriginYPaper + frameMetrics.HeightPaper;
                double frameTopModel = frameTopPaper * scale;
                double safeBottomPaper, minDoorBottomPaper, maxDoorTopPaper, availPaperH;
                ComputeDoorVerticalEnvelope(
                    frameMetrics, out safeBottomPaper, out minDoorBottomPaper, out maxDoorTopPaper, out availPaperH);
                double doorPaperH = config.DoorHeightMm / scale;
                double doorBottomPaper = availPaperH >= doorPaperH
                    ? minDoorBottomPaper + (availPaperH - doorPaperH) * 0.5
                    : Math.Max(frameMetrics.OriginYPaper + 10.0, maxDoorTopPaper - doorPaperH);

                double doorOriginX = renderedPlan.OriginX + frameMetrics.OriginXPaper * scale;
                double doorOriginY = doorBottomPaper * scale;
                double legendAnchorX = renderedPlan.LegendX + frameMetrics.OriginXPaper * scale;
                double legendAnchorY = Math.Min(frameTopPaper - 23.0, (doorOriginY + config.DoorHeightMm) / scale) * scale;

                renderedPlan.OriginX = doorOriginX;
                renderedPlan.OriginY = doorOriginY;
                renderedPlan.LegendX = legendAnchorX;
                renderedPlan.LegendY = legendAnchorY;

                // Compute subtitle Y before placing sheet header so tall doors never collide with headerLbl.
                double subtitleY = Math.Min(
                    doorOriginY + config.DoorHeightMm + 3.0 * scale,
                    frameTopModel - 18.5 * scale);
                double subtitleTopPaper = subtitleY / scale + 1.65;
                double headerBottomPaper = frameTopPaper - 12.5 - 1.85;
                double headerAnchorX = (frameMetrics.OriginXPaper + 13.0) * scale;
                if (subtitleTopPaper > headerBottomPaper - 1.0)
                {
                    double rightZoneX = Math.Max(legendAnchorX, doorOriginX + config.DoorWidthMm + 4.0 * scale);
                    double maxHeaderX = (frameMetrics.OriginXPaper + frameMetrics.WidthPaper - 13.0) * scale;
                    if (rightZoneX < maxHeaderX - 40.0 * scale)
                        headerAnchorX = rightZoneX;
                }

                // R05 top sheet header caption in sheet coordinates (>= 8.8 mm left/top PDF margin > 8.0 mm gate).
                string sheetHeader = String.Format(
                    CultureInfo.InvariantCulture,
                    "+{0} 柜门正面布置与开孔加工图（1:{1} · 门板 {2:0.##}×{3:0.##} mm · 原生 2D 部件与 4 列清单）",
                    doorLoc, scale, config.DoorWidthMm, config.DoorHeightMm);
                var headerLbl = AddZoneLabel(
                    doorPage,
                    sheetHeader,
                    new PointD(headerAnchorX, frameTopModel - 12.5 * scale),
                    1.85 * scale);
                headerLbl.Justification = G.TextBase.JustificationType.TopLeft;

                // Native PAN door envelope.
                string doorPlateTag = "=" + plant + "+" + doorLoc + "-" +
                    config.DoorLayoutPage.ToString(CultureInfo.InvariantCulture) + "DR1";
                var doorPanel = AddPanelPlate(
                    doorPage,
                    doorPlateTag,
                    new PointD(doorOriginX, doorOriginY),
                    new PointD(doorOriginX + config.DoorWidthMm, doorOriginY + config.DoorHeightMm),
                    "+" + doorLoc + " 柜门正面");
                HidePanelPlateDefaultCaptions(doorPanel);

                // Inner usable margin guide rectangle.
                if (config.DoorMarginMm > 0.0)
                {
                    EplanApiToolkit.DashedRectC(
                        doorPage,
                        new PointD(doorOriginX + config.DoorMarginMm, doorOriginY + config.DoorMarginMm),
                        new PointD(doorOriginX + config.DoorWidthMm - config.DoorMarginMm,
                                   doorOriginY + config.DoorHeightMm - config.DoorMarginMm),
                        7,
                        0.13,
                        3.0 * scale,
                        2.0 * scale);
                }

                // Door dimensions and title subtitle (strictly below top-left sheet header).
                string subtitle = String.Format(CultureInfo.InvariantCulture,
                    "+{0} 柜门正面布置与开孔图 ({1:0.##}×{2:0.##} mm  1:{3})",
                    doorLoc, config.DoorWidthMm, config.DoorHeightMm, scale);
                var subLabel = AddZoneLabel(
                    doorPage,
                    subtitle,
                    new PointD(doorOriginX + config.DoorWidthMm / 2.0, subtitleY),
                    1.65 * scale);
                subLabel.Justification = G.TextBase.JustificationType.BottomCenter;

                var widthDim = AddZoneLabel(
                    doorPage,
                    String.Format(CultureInfo.InvariantCulture, "W = {0:0.##} mm", config.DoorWidthMm),
                    new PointD(doorOriginX + config.DoorWidthMm / 2.0, doorOriginY - 2.0 * scale),
                    1.5 * scale);
                widthDim.Justification = G.TextBase.JustificationType.TopCenter;

                var heightDim = AddZoneLabel(
                    doorPage,
                    String.Format(CultureInfo.InvariantCulture, "H = {0:0.##} mm", config.DoorHeightMm),
                    new PointD(doorOriginX - 2.0 * scale, doorOriginY + config.DoorHeightMm / 2.0),
                    1.5 * scale);
                heightDim.Justification = G.TextBase.JustificationType.MiddleRight;

                // Optional customer door contour DXF overlay.
                if (!String.IsNullOrWhiteSpace(config.DxfOverlayPath))
                {
                    using (var reader = new StreamReader(config.DxfOverlayPath, new UTF8Encoding(false, true), true))
                    {
                        var entities = EplanApiToolkit.ReadDxfGeometry(reader);
                        var dxfOrigin = new PointD(
                            doorOriginX + config.DxfOverlayOffset.X,
                            doorOriginY + config.DxfOverlayOffset.Y);
                        EplanApiToolkit.RenderDxfGeometry(doorPage, entities, dxfOrigin, config.DxfOverlayScale);
                    }
                }

                var offsetCache = new EplanApiToolkit.MacroOriginOffsetCache();
                var doorPlacements = new List<Function>(renderedPlan.Cutouts.Length);

                for (int i = 0; i < renderedPlan.Cutouts.Length; i++)
                {
                    var cutout = renderedPlan.Cutouts[i];
                    var spec = specByTag[cutout.DeviceTag];
                    string partVar = String.IsNullOrWhiteSpace(spec.ArticleVariant) ? "1" : spec.ArticleVariant.Trim();
                    string partNr = String.IsNullOrWhiteSpace(spec.PartNumber)
                        ? "DOOR-" + cutout.ShortTag
                        : spec.PartNumber.Trim();
                    string baseDescription = String.IsNullOrWhiteSpace(spec.Description)
                        ? DefaultDescriptionForKind(spec.Kind, cutout.ShortTag)
                        : spec.Description.Trim();
                    string description = spec.Kind == OperatorDeviceKind.PilotLamp
                        ? FormatLampCaption(baseDescription, spec.LampColor)
                        : baseDescription;

                    string cacheKey = String.Format(CultureInfo.InvariantCulture,
                        "{0}|{1}|{2}|{3:R}|{4:R}|{5}",
                        partNr, partVar, spec.Kind.ToString(), cutout.FaceWidthMm, cutout.FaceHeightMm,
                        config.AllowProceduralFallback ? "1" : "0");
                    ResolvedDoorMacro macro;
                    if (!macroCache.TryGetValue(cacheKey, out macro))
                    {
                        macro = ResolveDoorArticleMacro(
                            project,
                            partNr,
                            partVar,
                            spec.Kind,
                            cutout.FaceWidthMm,
                            cutout.FaceHeightMm,
                            config.MacroDirectory,
                            config.AllowProceduralFallback);
                        macroCache[cacheKey] = macro;
                    }

                    double absCenterX = doorOriginX + cutout.CenterXMm;
                    double absCenterY = doorOriginY + cutout.CenterYMm;
                    var targetCenter = new PointD(absCenterX, absCenterY);

                    var priorIds = new HashSet<string>(
                        doorPage.AllFirstLevelPlacements.Select(item => item.ObjectIdentifier.ToString()),
                        StringComparer.Ordinal);

                    // Center-align PANP directly onto the planned door cutout center (alignToLeft: false).
                    var ap = EplanApiToolkit.PlaceAlignedArticle(
                        doorPanel,
                        doorPage,
                        partNr,
                        partVar,
                        0,
                        targetCenter,
                        targetCenter,
                        false,
                        0.01,
                        offsetCache,
                        macro.Sha256);

                    var fd = ap.FunctionDefinition;
                    if (fd == null ||
                        fd.FunctionCategory != Eplan.EplApi.Base.Enums.FunctionCategory.ArticlePlacement ||
                        fd.Group != 1 || fd.Id != 1)
                    {
                        ap.FunctionDefinition = new FunctionDefinition(
                            project,
                            Eplan.EplApi.Base.Enums.FunctionCategory.ArticlePlacement,
                            1,
                            1);
                    }

                    ap.Name = cutout.DeviceTag;
                    ap.IsMainFunction = false;

                    // Fit single-line PANP FUNC_TEXT to Col 3 (78 mm @ 1.50 mm font -> <= 73 mm) so /805 legend never bleeds into 类型号.
                    // Preserve wrapped multi-line FUNC_TEXT on schematic main functions freshly created in RenderSchematicPage;
                    // sync onto pre-existing schematic main functions only in door-only mode or when empty.
                    string fittedLegendDesc = FitTextToSingleLineWidth(description, 73.0, 1.50);
                    var localizedDesc = Localized(fittedLegendDesc);
                    ap.Properties.FUNC_TEXT = localizedDesc;
                    var mainFn = FindProjectMainFunction(project, cutout.DeviceTag, createdMainByTag);
                    if (mainFn != null && (!createdMainByTag.ContainsKey(cutout.DeviceTag) || mainFn.Properties.FUNC_TEXT.IsEmpty))
                        mainFn.Properties.FUNC_TEXT = localizedDesc;

                    AttachArticleSafely(ap, partNr, partVar);

                    var added = doorPage.AllFirstLevelPlacements
                        .Where(item => item != null && item.IsValid && !priorIds.Contains(item.ObjectIdentifier.ToString()))
                        .ToArray();
                    EplanApiToolkit.CleanMacroMetadata(
                        added,
                        t =>
                        {
                            string txt = t.Contents == null ? "" : t.Contents.ToString().Trim();
                            return MetadataTextRegex.IsMatch(txt) ||
                                (txt.Length > 6 && t.Height > 0 && t.Height < 0.8 * scale);
                        },
                        img => IsBadDoorImage(img, project, macro.Directory));

                    // Compute horizontal neighbor pitch and below-row vertical gap for dense callout spacing.
                    var sameRow = renderedPlan.Cutouts
                        .Where(c => Math.Abs(c.CenterYMm - cutout.CenterYMm) <= 1.0)
                        .OrderBy(c => c.CenterXMm)
                        .ToArray();
                    int colIdxInRow = 0;
                    double minRowPitch = Double.PositiveInfinity;
                    for (int sIdx = 0; sIdx < sameRow.Length; sIdx++)
                    {
                        if (Object.ReferenceEquals(sameRow[sIdx], cutout))
                        {
                            colIdxInRow = sIdx;
                            if (sIdx > 0)
                                minRowPitch = Math.Min(minRowPitch, Math.Abs(sameRow[sIdx].CenterXMm - sameRow[sIdx - 1].CenterXMm));
                            if (sIdx + 1 < sameRow.Length)
                                minRowPitch = Math.Min(minRowPitch, Math.Abs(sameRow[sIdx + 1].CenterXMm - sameRow[sIdx].CenterXMm));
                            break;
                        }
                    }
                    double cutoutBottomLocal = cutout.CenterYMm - cutout.FaceHeightMm / 2.0;
                    double availGapBelow = Double.PositiveInfinity;
                    for (int oIdx = 0; oIdx < renderedPlan.Cutouts.Length; oIdx++)
                    {
                        var other = renderedPlan.Cutouts[oIdx];
                        if (other.CenterYMm >= cutout.CenterYMm - 1.0) continue;
                        double otherTopLocal = other.CenterYMm + other.FaceHeightMm / 2.0;
                        double gap = cutoutBottomLocal - otherTopLocal;
                        if (gap > 0.0 && gap < availGapBelow)
                            availGapBelow = gap;
                    }

                    DrawDoorCutoutAndCallout(doorPage, cutout, absCenterX, absCenterY, scale, minRowPitch, colIdxInRow, availGapBelow);
                    doorPlacements.Add(ap);
                }

                // Assign native 1..N legend numbers and 20450 property placements.
                if (doorPlacements.Count > 0)
                {
                    EplanApiToolkit.NumberPanelRows(doorPanel, doorPlacements, 4.0);
                    FormatDoorLegendCaptions(doorPlacements, renderedPlan.Cutouts, scale);
                }

                // Embed right-side STANDARD_PANEL_4COL 4-column legend strictly inside >= 13.0 mm sheet margins (>= 9.19 mm PDF).
                double rightBoxLeftModel = Math.Max(legendAnchorX, doorOriginX + config.DoorWidthMm + 4.0 * scale);
                double legendBottomPaper = frameTopPaper - 18.0;
                double noteBoxLeftModel = rightBoxLeftModel;
                if (doorPlacements.Count > 0 && !String.IsNullOrWhiteSpace(config.LegendForm))
                {
                    double legendXModel = rightBoxLeftModel;
                    double legendTopPaper = Math.Min(frameTopPaper - 23.0, (doorOriginY + config.DoorHeightMm) / scale);
                    double neededBottom = legendTopPaper - (18.0 + 4.0 * doorPlacements.Count);
                    if (neededBottom < safeBottomPaper)
                    {
                        legendTopPaper = Math.Min(
                            frameTopPaper - 23.0,
                            safeBottomPaper + 18.0 + 4.0 * doorPlacements.Count);
                    }
                    legendBottomPaper = legendTopPaper - (18.0 + 4.0 * doorPlacements.Count);

                    renderedPlan.LegendX = legendXModel;
                    renderedPlan.LegendY = legendTopPaper * scale;

                    var beforeLegendIds = new HashSet<string>(
                        doorPage.AllFirstLevelPlacements.Select(item => item.ObjectIdentifier.ToString()),
                        StringComparer.Ordinal);

                    EplanApiToolkit.EmbedPanelLegend(
                        project,
                        doorPage,
                        doorPanel,
                        config.LegendForm,
                        new PointD(legendXModel, legendTopPaper * scale));

                    if (frameMetrics.HasVerifiedBounds && doorPage.GridSize > 0.0)
                    {
                        double minYModel = safeBottomPaper * scale;
                        double maxXModel = (frameMetrics.OriginXPaper + frameMetrics.WidthPaper - 13.0) * scale;
                        double maxYModel = (frameTopPaper - 13.0) * scale;
                        bool overflows = false;
                        foreach (var addedLegend in doorPage.AllFirstLevelPlacements
                            .Where(item => item != null && item.IsValid && !beforeLegendIds.Contains(item.ObjectIdentifier.ToString())))
                        {
                            var bb = addedLegend.GetBoundingBox();
                            if (bb == null || bb.Length < 2) continue;
                            if (bb.Any(pt => pt.Y < minYModel || pt.X > maxXModel || pt.Y > maxYModel))
                            {
                                overflows = true;
                                break;
                            }
                        }
                        if (overflows)
                        {
                            try { EplanStandardGenerators.FitEmbeddedPanelLegends(doorPage, doorPanel.Name); }
                            catch (ArgumentException) { }
                        }
                    }

                    ClampEmbeddedDoorLegendToMargins(
                        doorPage,
                        beforeLegendIds,
                        doorOriginX + config.DoorWidthMm + 2.0 * scale,
                        (frameMetrics.OriginXPaper + frameMetrics.WidthPaper - 13.0) * scale,
                        safeBottomPaper * scale,
                        (frameTopPaper - 13.0) * scale);

                    double measuredLegendMinX = Double.PositiveInfinity;
                    foreach (var addedLegend in doorPage.AllFirstLevelPlacements
                        .Where(item => item != null && item.IsValid && !beforeLegendIds.Contains(item.ObjectIdentifier.ToString())))
                    {
                        var bb = addedLegend.GetBoundingBox();
                        if (bb == null || bb.Length < 2) continue;
                        double minLegendYPaper = bb.Min(pt => pt.Y) / scale;
                        if (minLegendYPaper < legendBottomPaper)
                            legendBottomPaper = minLegendYPaper;
                        double minLegendX = bb.Min(pt => pt.X);
                        if (minLegendX < measuredLegendMinX)
                            measuredLegendMinX = minLegendX;
                    }
                    double maxNoteRightModel = (frameMetrics.OriginXPaper + frameMetrics.WidthPaper - 13.0) * scale;
                    if (!Double.IsPositiveInfinity(measuredLegendMinX) &&
                        measuredLegendMinX >= doorOriginX + config.DoorWidthMm + 2.0 * scale &&
                        maxNoteRightModel - measuredLegendMinX >= 48.0 * scale)
                    {
                        noteBoxLeftModel = measuredLegendMinX;
                    }
                }

                // R05 bottom-right bordered machining & assembly note box below the 4-column legend.
                DrawDoorMachiningNoteBox(
                    doorPage,
                    config,
                    renderedPlan,
                    frameMetrics,
                    noteBoxLeftModel,
                    legendBottomPaper,
                    scale);

                placedArray = doorPlacements.ToArray();
            }

            private static void ClampEmbeddedDoorLegendToMargins(
                Page page,
                HashSet<string> beforeLegendIds,
                double minAllowedX,
                double maxAllowedX,
                double minAllowedY,
                double maxAllowedY)
            {
                var added = page.AllFirstLevelPlacements
                    .Where(item => item != null && item.IsValid && !beforeLegendIds.Contains(item.ObjectIdentifier.ToString()))
                    .ToArray();
                if (added.Length == 0) return;

                double minX = Double.PositiveInfinity;
                double minY = Double.PositiveInfinity;
                double maxX = Double.NegativeInfinity;
                double maxY = Double.NegativeInfinity;
                for (int i = 0; i < added.Length; i++)
                {
                    var bb = added[i].GetBoundingBox();
                    if (bb == null || bb.Length < 2) continue;
                    for (int p = 0; p < bb.Length; p++)
                    {
                        if (bb[p].X < minX) minX = bb[p].X;
                        if (bb[p].Y < minY) minY = bb[p].Y;
                        if (bb[p].X > maxX) maxX = bb[p].X;
                        if (bb[p].Y > maxY) maxY = bb[p].Y;
                    }
                }
                if (Double.IsPositiveInfinity(minX) || Double.IsNegativeInfinity(maxX)) return;

                double dx = 0.0;
                if (maxX > maxAllowedX)
                {
                    dx = -(maxX - maxAllowedX);
                    if (minX + dx < minAllowedX)
                        dx = Math.Min(0.0, minAllowedX - minX);
                }
                else if (minX < minAllowedX)
                {
                    dx = minAllowedX - minX;
                    if (maxX + dx > maxAllowedX)
                        dx = Math.Max(0.0, maxAllowedX - maxX);
                }

                double dy = 0.0;
                if (maxY > maxAllowedY)
                {
                    dy = -(maxY - maxAllowedY);
                    if (minY + dy < minAllowedY)
                        dy = Math.Min(0.0, minAllowedY - minY);
                }
                else if (minY < minAllowedY)
                {
                    dy = minAllowedY - minY;
                    if (maxY + dy > maxAllowedY)
                        dy = Math.Max(0.0, maxAllowedY - maxY);
                }

                if (Math.Abs(dx) <= 0.05 && Math.Abs(dy) <= 0.05) return;
                for (int i = 0; i < added.Length; i++)
                {
                    try
                    {
                        added[i].LockObject();
                        var reportRef = added[i] as ReportBlockReference;
                        if (reportRef != null)
                            reportRef.Move(new PointD(dx, dy));
                        else
                            added[i].Location = new PointD(added[i].Location.X + dx, added[i].Location.Y + dy);
                    }
                    catch (BaseException) { }
                }
            }

            private static void HidePanelPlateDefaultCaptions(Function plate)
            {
                if (plate == null || !plate.IsValid) return;
                plate.SwitchLocalPropertyPlacements(true);
                var existing = plate.PropertyPlacements.ToArray();
                for (int i = 0; i < existing.Length; i++)
                {
                    var pp = existing[i];
                    if (pp == null || !pp.IsValid) continue;
                    pp.LockObject();
                    pp.IsDocked = false;
                    pp.IsVisible = false;
                }
            }

            private static void DrawDoorMachiningNoteBox(
                Page page,
                OperatorDoorConfig config,
                DoorLayoutPlan plan,
                FramePaperMetrics frameMetrics,
                double boxLeftModel,
                double legendBottomPaper,
                int scale)
            {
                string[] lines = (config.DoorNoteLines != null && config.DoorNoteLines.Length > 0)
                    ? config.DoorNoteLines.Where(l => !String.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToArray()
                    : BuildDefaultDoorNoteLines(config, plan);
                if (lines.Length == 0) return;

                double boxRightModel = (frameMetrics.OriginXPaper + frameMetrics.WidthPaper - 13.0) * scale;
                if (boxRightModel - boxLeftModel < 48.0 * scale) return;

                double headerBandPaper = 6.5;
                double lineStepPaper = 4.2;
                double targetPaperH = headerBandPaper + lines.Length * lineStepPaper + 3.5;
                double boxBottomPaper = ComputeSafeBottomPaper(frameMetrics);
                double maxBoxTopPaper = legendBottomPaper - 4.0;
                if (maxBoxTopPaper - boxBottomPaper < 14.0) return;

                double boxTopPaper = Math.Min(maxBoxTopPaper, boxBottomPaper + targetPaperH);
                double boxBottomModel = boxBottomPaper * scale;
                double boxTopModel = boxTopPaper * scale;
                double dividerYModel = (boxTopPaper - headerBandPaper) * scale;

                var frame = new G.Rectangle();
                frame.Create(page);
                frame.SetArea(new PointD(boxLeftModel, boxBottomModel), new PointD(boxRightModel, boxTopModel));
                frame.Pen = new G.Pen(7, 0, 1.0, 0.18, frame.Pen.LineEndType);

                var divider = new G.Line();
                divider.Create(page, new PointD(boxLeftModel, dividerYModel), new PointD(boxRightModel, dividerYModel));
                divider.Pen = new G.Pen(7, 0, 1.0, 0.13, divider.Pen.LineEndType);

                var titleLabel = AddZoneLabel(
                    page,
                    "加工与装配核对要点",
                    new PointD(boxLeftModel + 2.5 * scale, boxTopModel - 1.8 * scale),
                    1.65 * scale);
                titleLabel.Justification = G.TextBase.JustificationType.TopLeft;

                double cursorY = dividerYModel - 2.0 * scale;
                double lineHeightModel = 1.25 * scale;
                double stepModel = lineStepPaper * scale;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (cursorY - lineHeightModel < boxBottomModel + 1.0 * scale) break;
                    var rowLabel = AddZoneLabel(page, lines[i], new PointD(boxLeftModel + 2.5 * scale, cursorY), lineHeightModel);
                    rowLabel.Justification = G.TextBase.JustificationType.TopLeft;
                    cursorY -= stepModel;
                }
            }

            private static string[] BuildDefaultDoorNoteLines(OperatorDoorConfig config, DoorLayoutPlan plan)
            {
                var lines = new List<string>();
                lines.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "· 门板外形：{0:0.##}×{1:0.##} mm，有效安装边距 ≥ {2:0.##} mm",
                    config.DoorWidthMm, config.DoorHeightMm, config.DoorMarginMm));

                var rectCutouts = plan.Cutouts.Where(c => c.CutoutShape == DoorCutoutShape.Rectangular).ToArray();
                if (rectCutouts.Length > 0)
                {
                    var rectGroups = rectCutouts
                        .GroupBy(c => String.Format(CultureInfo.InvariantCulture, "{0:0.##}×{1:0.##} mm", c.CutoutWidthMm, c.CutoutHeightMm))
                        .Select(g => g.Count() > 1 ? g.Key + " ×" + g.Count().ToString(CultureInfo.InvariantCulture) : g.Key)
                        .ToArray();
                    lines.Add("· 矩形开孔：" + String.Join("、", rectGroups) + "（共 " +
                        rectCutouts.Length.ToString(CultureInfo.InvariantCulture) + " 处）");
                }
                else
                {
                    lines.Add("· 矩形开孔：无");
                }

                var circCutouts = plan.Cutouts.Where(c => c.CutoutShape == DoorCutoutShape.Circular).ToArray();
                if (circCutouts.Length > 0)
                {
                    var circGroups = circCutouts
                        .GroupBy(c => String.Format(CultureInfo.InvariantCulture, "Ø{0:0.##} mm", c.CutoutWidthMm))
                        .Select(g => g.Key + " ×" + g.Count().ToString(CultureInfo.InvariantCulture))
                        .ToArray();
                    lines.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "· 圆形开孔：{0}（标准中心距 H={1:0.##} / V={2:0.##} mm）",
                        String.Join("、", circGroups), config.HorizontalPitchMm, config.VerticalPitchMm));
                }
                else
                {
                    lines.Add("· 圆形开孔：无");
                }

                lines.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "· 装配核对：编号 1..{0} 与右侧 4 列清单及原理图代号严格对应",
                    plan.Cutouts.Length));
                return lines.ToArray();
            }
        }
    }
}
