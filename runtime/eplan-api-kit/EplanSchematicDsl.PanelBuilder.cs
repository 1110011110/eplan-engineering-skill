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
using G = Eplan.EplApi.DataModel.Graphics;
using DmGroup = Eplan.EplApi.DataModel.Group;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        /// <summary>Configuration for brand-agnostic adaptive cabinet mounting plate generation.</summary>
        public sealed class CabinetPanelOptions
        {
            public CabinetPanelOptions()
            {
                Frame = "STANDARD_IEC_A4_LANDSCAPE";
                LegendForm = "STANDARD_PANEL_4COL";
                MacroDirectory = null;
                PlateWidthMm = 600.0;
                PlateHeightMm = 620.0;
                ShellWidthMm = 700.0;
                ShellHeightMm = 700.0;
                StartPageNumber = 800;
                DuctHeightMm = 12.0;
                MinDuctClearanceMm = 14.0;
                DeviceGapMm = 18.0;
                TerminalStripGapMm = 16.0;
                SideMarginMm = 24.0;
                TopBottomMarginMm = 16.0;
                MaxLegendRowsPerPage = 0;
                GroupTerminalStrips = true;
                IncludeIoReserve = true;
                IoReserveWidthMm = 88.0;
                RowClassifier = null;
                ZoneLabels = new[]
                {
                    "进线与支路保护",
                    "电源与动力",
                    "PLC 与通信",
                    "控制继电器",
                    "现场接线端子"
                };
                Descriptions = null;
                CabinetPrefix = null;
                AllowProceduralFallback = false;
                DrawR05DuctDiagonals = true;
                DrawDinRails = true;
                AlternateDenseItemNumbers = true;
                SheetHeaderText = null;
                DuctSpecLabel = "线槽 40×60";
            }

            public string Frame { get; set; }
            public string LegendForm { get; set; }
            public string MacroDirectory { get; set; }
            public double PlateWidthMm { get; set; }
            public double PlateHeightMm { get; set; }
            public double ShellWidthMm { get; set; }
            public double ShellHeightMm { get; set; }
            public int StartPageNumber { get; set; }
            public double DuctHeightMm { get; set; }
            public double MinDuctClearanceMm { get; set; }
            public double DeviceGapMm { get; set; }
            public double TerminalStripGapMm { get; set; }
            public double SideMarginMm { get; set; }
            public double TopBottomMarginMm { get; set; }
            public int MaxLegendRowsPerPage { get; set; }
            public bool GroupTerminalStrips { get; set; }
            public bool IncludeIoReserve { get; set; }
            public double IoReserveWidthMm { get; set; }
            public Func<Function, int> RowClassifier { get; set; }
            public string[] ZoneLabels { get; set; }
            public IDictionary<string, string> Descriptions { get; set; }
            public string CabinetPrefix { get; set; }
            public bool AllowProceduralFallback { get; set; }
            public bool DrawR05DuctDiagonals { get; set; }
            public bool DrawDinRails { get; set; }
            public bool AlternateDenseItemNumbers { get; set; }
            public string SheetHeaderText { get; set; }
            public string DuctSpecLabel { get; set; }
        }

        /// <summary>Measured physical footprint of one device or terminal for flow-based panel planning.</summary>
        public sealed class PanelFootprintItem
        {
            public PanelFootprintItem()
            {
                ArticleVariant = "1";
            }

            public string DeviceTag { get; set; }
            public string ShortTag { get; set; }
            public string PartNumber { get; set; }
            public string ArticleVariant { get; set; }
            public string Description { get; set; }
            public double WidthMm { get; set; }
            public double HeightMm { get; set; }
            public int RowGroup { get; set; }
            public bool IsTerminal { get; set; }
            public string TerminalStripTag { get; set; }
            public string TerminalDesignation { get; set; }
            public object Tag { get; set; }
        }

        /// <summary>Plate-local position and legend assignment of one planned panel item.</summary>
        public sealed class PlannedPanelPlacement
        {
            public PanelFootprintItem Item { get; set; }
            public double LeftMm { get; set; }
            public double RightMm { get; set; }
            public double BottomMm { get; set; }
            public double TopMm { get; set; }
            public double CenterYMm { get; set; }
            public double WidthMm { get; set; }
            public double HeightMm { get; set; }
            public bool IsLegendRepresentative { get; set; }
            public int LegendNumber { get; set; }
            public bool IsContinuationOfStrip { get; set; }
        }

        /// <summary>One physical DIN rail row planned on a mounting plate page.</summary>
        public sealed class PlannedPanelRow
        {
            public PlannedPanelRow()
            {
                Placements = new List<PlannedPanelPlacement>();
            }

            public int RowGroup { get; set; }
            public int WrapIndex { get; set; }
            public double RailCenterYMm { get; set; }
            public double RowHeightMm { get; set; }
            public double BottomYMm { get; set; }
            public double TopYMm { get; set; }
            public double UsedWidthMm { get; set; }
            public bool HasIoReserve { get; set; }
            public double IoReserveLeftMm { get; set; }
            public double IoReserveWidthMm { get; set; }
            public double? DuctAboveCenterYMm { get; set; }
            public double? DuctBelowCenterYMm { get; set; }
            public IList<PlannedPanelPlacement> Placements { get; set; }
        }

        /// <summary>Complete pure-geometry plan for one mounting plate page (/800, /801, ...).</summary>
        public sealed class PlannedPanelPage
        {
            public PlannedPanelPage()
            {
                Rows = new List<PlannedPanelRow>();
                RailCenterYsMm = new List<double>();
                DuctCenterYsMm = new List<double>();
            }

            public int PageIndex { get; set; }
            public double PlateWidthMm { get; set; }
            public double PlateHeightMm { get; set; }
            public double DuctHeightMm { get; set; }
            public int LegendRowCount { get; set; }
            public int TotalPlacementCount { get; set; }
            public IList<PlannedPanelRow> Rows { get; set; }
            public IList<double> RailCenterYsMm { get; set; }
            public IList<double> DuctCenterYsMm { get; set; }
        }

        /// <summary>Readback summary for one generated native panel layout page.</summary>
        public sealed class CabinetPanelPageSummary
        {
            public CabinetPanelPageSummary()
            {
                MeasuredRailCenterYs = new List<double>();
                MeasuredDuctCenterYs = new List<double>();
                PlacedArticles = new List<Function>();
                LegendRepresentatives = new List<Function>();
                FallbackVectorParts = new List<string>();
            }

            public string CabinetPrefix { get; set; }
            public string PageName { get; set; }
            public int PageNumber { get; set; }
            public Page Page { get; set; }
            public Function Plate { get; set; }
            public int Scale { get; set; }
            public double PlateOriginX { get; set; }
            public double PlateOriginY { get; set; }
            public double PlateWidthMm { get; set; }
            public double PlateHeightMm { get; set; }
            public int PlacedCount { get; set; }
            public int LegendRowCount { get; set; }
            public int RowCount { get; set; }
            public int WireDuctCount { get; set; }
            public int DuctDeviceIntersections { get; set; }
            public bool HasIoReserve { get; set; }
            public IList<double> MeasuredRailCenterYs { get; set; }
            public IList<double> MeasuredDuctCenterYs { get; set; }
            public IList<Function> PlacedArticles { get; set; }
            public IList<Function> LegendRepresentatives { get; set; }
            public IList<string> FallbackVectorParts { get; set; }
            public PlannedPanelPage Plan { get; set; }
        }

        /// <summary>Aggregated result across all built cabinets and continuation pages.</summary>
        public sealed class CabinetPanelResult
        {
            public CabinetPanelResult()
            {
                Cabinets = new List<string>();
                Pages = new List<CabinetPanelPageSummary>();
                RejectedCommonCabinets = new List<string>();
                SkippedUnpartedDevices = new List<string>();
            }

            public IList<string> Cabinets { get; set; }
            public IList<CabinetPanelPageSummary> Pages { get; set; }
            public IList<string> RejectedCommonCabinets { get; set; }
            public IList<string> SkippedUnpartedDevices { get; set; }

            public int TotalPages
            {
                get { return Pages == null ? 0 : Pages.Count; }
            }

            public int TotalPlacedCount
            {
                get
                {
                    if (Pages == null) return 0;
                    int sum = 0;
                    for (int i = 0; i < Pages.Count; i++) sum += Pages[i].PlacedCount;
                    return sum;
                }
            }

            public int TotalLegendRows
            {
                get
                {
                    if (Pages == null) return 0;
                    int sum = 0;
                    for (int i = 0; i < Pages.Count; i++) sum += Pages[i].LegendRowCount;
                    return sum;
                }
            }
        }

        /// <summary>
        /// Pure geometric flow-layout engine for brand-agnostic mounting plate planning.
        /// Flows items horizontally by measured width with automatic row wrap, sizes each row
        /// to its tallest measured item, maintains strict ductHeightMm + minClearanceMm vertical
        /// clearance between adjacent rows, and auto-splits across continuation pages when plate
        /// height or legend row count would be exceeded.
        /// </summary>
        public static IList<PlannedPanelPage> PlanPanelFlowRows(
            IList<PanelFootprintItem> items,
            double plateWidthMm,
            double plateHeightMm,
            double deviceGapMm,
            double stripGapMm,
            double ductHeightMm,
            double minClearanceMm,
            double sideMarginMm,
            double topBottomMarginMm,
            int maxLegendRowsPerPage)
        {
            return PlanPanelFlowRows(
                items,
                plateWidthMm,
                plateHeightMm,
                deviceGapMm,
                stripGapMm,
                ductHeightMm,
                minClearanceMm,
                sideMarginMm,
                topBottomMarginMm,
                maxLegendRowsPerPage,
                true,
                0.0,
                2);
        }

        /// <summary>
        /// Pure geometric flow-layout engine with explicit terminal strip grouping and I/O reserve controls.
        /// </summary>
        public static IList<PlannedPanelPage> PlanPanelFlowRows(
            IList<PanelFootprintItem> items,
            double plateWidthMm,
            double plateHeightMm,
            double deviceGapMm,
            double stripGapMm,
            double ductHeightMm,
            double minClearanceMm,
            double sideMarginMm,
            double topBottomMarginMm,
            int maxLegendRowsPerPage,
            bool groupTerminalStrips,
            double ioReserveWidthMm,
            int ioReserveRowGroup)
        {
            return PanelBuilderCore.PlanFlowRows(
                items,
                plateWidthMm,
                plateHeightMm,
                deviceGapMm,
                stripGapMm,
                ductHeightMm,
                minClearanceMm,
                sideMarginMm,
                topBottomMarginMm,
                maxLegendRowsPerPage,
                groupTerminalStrips,
                ioReserveWidthMm,
                ioReserveRowGroup);
        }

        /// <summary>Verify mathematically how many duct-to-device bounding-box intersections exist on a planned page.</summary>
        public static int CountDuctDeviceIntersections(PlannedPanelPage page)
        {
            if (page == null) throw new ArgumentNullException("page");
            return PanelBuilderCore.CountPlannedDuctIntersections(page);
        }

        /// <summary>Default 5-zone device row classifier: 0=QF/QS, 1=PS/VFD/SD/KM, 2=PLC/SW/IO, 3=other, 4=Terminal.</summary>
        internal static int ClassifyPanelDeviceRow(string deviceTag, bool isTerminal)
        {
            return PanelBuilderCore.ClassifyDeviceRow(deviceTag, isTerminal);
        }

        /// <summary>Return true when a plant/prefix/page designation uses the disallowed =COMMON placeholder.</summary>
        internal static bool IsCommonCabinetDesignation(string designation)
        {
            return PanelBuilderCore.IsCommonDesignation(designation);
        }

        /// <summary>Validate an explicit cabinet prefix and reject =COMMON.</summary>
        internal static void ValidateCabinetPrefix(string prefix)
        {
            PanelBuilderCore.ValidateExplicitPrefix(prefix);
        }

        /// <summary>Compute alternating below-placement flags for consecutive narrow non-terminal panel devices (defaults to 1:6 scale).</summary>
        internal static bool[] ComputeAlternatingPanelCaptionFlags(
            double[] centerXs, double[] widths, bool[] isTerminals, bool alternateDense)
        {
            return PanelBuilderCore.ComputeAlternatingCaptionBelowFlags(centerXs, widths, isTerminals, alternateDense, 6.0);
        }

        /// <summary>Compute alternating below-placement flags for consecutive narrow non-terminal panel devices at the given panel scale.</summary>
        internal static bool[] ComputeAlternatingPanelCaptionFlags(
            double[] centerXs, double[] widths, bool[] isTerminals, bool alternateDense, double scale)
        {
            return PanelBuilderCore.ComputeAlternatingCaptionBelowFlags(centerXs, widths, isTerminals, alternateDense, scale);
        }

        /// <summary>Discover valid non-COMMON cabinet prefixes from device tags (or validate an explicit prefix).</summary>
        internal static string[] DiscoverValidCabinetPrefixes(
            IEnumerable<string> deviceTags, string requestedPrefix, out string[] rejectedCommon)
        {
            return PanelBuilderCore.DiscoverCabinetPrefixes(deviceTags, requestedPrefix, out rejectedCommon);
        }

        /// <summary>
        /// Scan the project for valid cabinets (or the explicitly requested CabinetPrefix),
        /// verify/prepare RT=6 macros with pure-vector fallback, plan adaptive multi-page flow layouts,
        /// and create native PanelLayout pages (/800, /801, ...) with DIN rails, wire ducts, item numbers,
        /// and embedded four-column legends.
        /// </summary>
        public static CabinetPanelResult BuildCabinetPanels(Project project, CabinetPanelOptions options = null)
        {
            if (project == null || !project.IsValid)
                throw new ArgumentNullException("project");
            var effective = options ?? new CabinetPanelOptions();
            PanelBuilderCore.ValidateOptions(effective);
            if (!String.IsNullOrWhiteSpace(effective.CabinetPrefix))
                PanelBuilderCore.ValidateExplicitPrefix(effective.CabinetPrefix);

            return PanelBuilderCore.BuildAllCabinets(project, effective);
        }

        /// <summary>
        /// Populate a single native PanelLayout page for the supplied cabinet devices using
        /// adaptive flow layout, macro health validation, measured DIN rails/wire ducts, item numbering,
        /// and embedded four-column legend. Rejects =COMMON pages/prefixes and overflows that require split pages.
        /// </summary>
        public static CabinetPanelPageSummary BuildCabinetPanelPage(
            Page page, IEnumerable<Function> devices, CabinetPanelOptions options = null)
        {
            if (page == null || !page.IsValid)
                throw new ArgumentNullException("page");
            if (devices == null)
                throw new ArgumentNullException("devices");
            var effective = options ?? new CabinetPanelOptions();
            PanelBuilderCore.ValidateOptions(effective);
            PanelBuilderCore.ValidatePageNotCommon(page);
            if (!String.IsNullOrWhiteSpace(effective.CabinetPrefix))
                PanelBuilderCore.ValidateExplicitPrefix(effective.CabinetPrefix);

            return PanelBuilderCore.BuildSinglePage(page, devices, effective);
        }

        private static class PanelBuilderCore
        {
            private const double GeometryEps = 1e-6;
            private const double CaptionHeightMm = 1.45;
            private static readonly Regex TagLettersRegex = new Regex(
                @"^\d*([A-Z]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            private static readonly Regex CabinetTagRegex = new Regex(
                @"^=(?<plant>[^+=/&\s-]+)\+(?<loc>[^+=/&\s-]+)(?:-|$)",
                RegexOptions.CultureInvariant);
            private static readonly Regex CabinetLocationShapeRegex = new Regex(
                @"^[A-Za-z0-9][A-Za-z0-9_.-]*$", RegexOptions.CultureInvariant);
            private static readonly Regex NonCabinetLocationRegex = new Regex(
                @"^(?:f\d+|fld\w*|field\w*|mach\w*|st\d+\w*|station\w*|line\w*|ext\w*|site\w*|plant\w*|area\w*|zone\w*|d\d+|door\w*|dr\d+)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            private static readonly Regex CommonPrefixRegex = new Regex(
                @"(?:^|\s)=COMMON(?=$|[+/&\s-])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            private static readonly Regex MetadataTextRegex = new Regex(
                @"\.(?:ema|emp)\b|\bpanel\s+layout\b|^\s*variant\s+[A-H]\s*$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            private sealed class FlowUnit
            {
                public readonly List<PanelFootprintItem> Items = new List<PanelFootprintItem>();
                public bool IsTerminalBlock;
                public bool GroupedStrip;
                public string StripKey;
                public double WidthMm;
                public double HeightMm;
                public int LegendCount;
            }

            private sealed class DraftRow
            {
                public int RowGroup;
                public int WrapIndex;
                public double RowHeightMm;
                public double UsedWidthMm;
                public int LegendCount;
                public bool HasIoReserve;
                public double IoReserveLeftMm;
                public double IoReserveWidthMm;
                public readonly List<PlannedPanelPlacement> Placements = new List<PlannedPanelPlacement>();
            }

            private sealed class CabinetIdentity
            {
                public string Plant;
                public string Location;
                public string Prefix;
            }

            private sealed class ResolvedPanelMacro
            {
                public string Path;
                public string Directory;
                public string Sha256;
                public double WidthMm;
                public double HeightMm;
                public bool IsVectorFallback;
            }

            private sealed class DeviceRecord
            {
                public Function Source;
                public string DeviceTag;
                public string ShortTag;
                public string PartNumber;
                public string ArticleVariant;
                public bool IsTerminal;
                public string StripTag;
                public string TerminalDesignation;
                public string Description;
                public int RowGroup;
                public ResolvedPanelMacro Macro;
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

            internal static void ValidateFinitePositive(double value, string paramName)
            {
                if (Double.IsNaN(value) || Double.IsInfinity(value) || value <= 0.0)
                    throw new ArgumentOutOfRangeException(paramName, "Value must be finite and positive.");
            }

            internal static void ValidateFiniteNonNegative(double value, string paramName)
            {
                if (Double.IsNaN(value) || Double.IsInfinity(value) || value < 0.0)
                    throw new ArgumentOutOfRangeException(paramName, "Value must be finite and nonnegative.");
            }

            internal static void ValidateOptions(CabinetPanelOptions options)
            {
                if (options == null) throw new ArgumentNullException("options");
                ValidateFinitePositive(options.PlateWidthMm, "PlateWidthMm");
                ValidateFinitePositive(options.PlateHeightMm, "PlateHeightMm");
                ValidateFinitePositive(options.ShellWidthMm, "ShellWidthMm");
                ValidateFinitePositive(options.ShellHeightMm, "ShellHeightMm");
                ValidateFiniteNonNegative(options.DuctHeightMm, "DuctHeightMm");
                ValidateFiniteNonNegative(options.MinDuctClearanceMm, "MinDuctClearanceMm");
                ValidateFiniteNonNegative(options.DeviceGapMm, "DeviceGapMm");
                ValidateFiniteNonNegative(options.TerminalStripGapMm, "TerminalStripGapMm");
                ValidateFiniteNonNegative(options.SideMarginMm, "SideMarginMm");
                ValidateFiniteNonNegative(options.TopBottomMarginMm, "TopBottomMarginMm");
                ValidateFiniteNonNegative(options.IoReserveWidthMm, "IoReserveWidthMm");
                if (options.StartPageNumber < 800 || options.StartPageNumber > 899)
                    throw new ArgumentOutOfRangeException("StartPageNumber",
                        "Panel layout page numbers must stay within the standard 800-899 band.");
                if (options.MaxLegendRowsPerPage < 0)
                    throw new ArgumentOutOfRangeException("MaxLegendRowsPerPage");
            }

            internal static bool IsCommonDesignation(string value)
            {
                if (String.IsNullOrWhiteSpace(value)) return false;
                string trimmed = value.Trim();
                if (String.Equals(trimmed, "COMMON", StringComparison.OrdinalIgnoreCase))
                    return true;
                return CommonPrefixRegex.IsMatch(trimmed);
            }

            internal static void ValidateExplicitPrefix(string prefix)
            {
                if (String.IsNullOrWhiteSpace(prefix)) return;
                if (IsCommonDesignation(prefix))
                    throw new ArgumentException(
                        "Refusing to build a mounting plate under =COMMON; assign an actual plant/function designation.",
                        "CabinetPrefix");
            }

            internal static void ValidatePageNotCommon(Page page)
            {
                if (IsCommonDesignation(page.Name))
                    throw new ArgumentException(
                        "Refusing to build a mounting plate on a =COMMON page: " + page.Name, "page");
                string plant = ReadPropertyString(page.Properties.DESIGNATION_PLANT);
                if (IsCommonDesignation(plant))
                    throw new ArgumentException(
                        "Refusing to build a mounting plate with DESIGNATION_PLANT=COMMON: " + page.Name, "page");
            }

            internal static string ExtractShortTag(string deviceTag)
            {
                if (String.IsNullOrWhiteSpace(deviceTag)) return "";
                string trimmed = deviceTag.Trim();
                int dash = trimmed.LastIndexOf('-');
                string afterDash = dash >= 0 ? trimmed.Substring(dash + 1) : trimmed;
                int colon = afterDash.IndexOf(':');
                return colon >= 0 ? afterDash.Substring(0, colon) : afterDash;
            }

            internal static bool IsCabinetLocation(string location)
            {
                if (String.IsNullOrWhiteSpace(location)) return false;
                string loc = location.Trim();
                if (!CabinetLocationShapeRegex.IsMatch(loc)) return false;
                return !NonCabinetLocationRegex.IsMatch(loc);
            }

            internal static int ClassifyDeviceRow(string deviceTag, bool isTerminal)
            {
                if (isTerminal) return 4;
                string shortTag = ExtractShortTag(deviceTag);
                var match = TagLettersRegex.Match(shortTag);
                if (!match.Success) return 3;
                string code = match.Groups[1].Value.ToUpperInvariant();
                if (code == "QF" || code == "QS" || code == "QM" || code == "QA" || code == "QB" ||
                    code == "FA" || code == "FB" || code == "FC" || code == "FU" || code == "F")
                    return 0;
                if (code == "PS" || code == "G" || code == "GS" || code == "TA" || code == "TC" ||
                    code == "T" || code == "U" || code == "VFD" || code == "VF" || code == "INV" ||
                    code == "SD" || code == "KM")
                    return 1;
                if (code == "PLC" || code == "SW" || code == "IO" || code == "IM" || code == "GW" ||
                    code == "HMI" || code == "A" || code == "KF")
                    return 2;
                if (code == "KA" || code == "KAS" || code == "KSR" || code == "KS" || code == "KT" || code == "K")
                    return 3;
                return 3;
            }

            private static CabinetIdentity ParseTagCabinet(string fullTag)
            {
                if (String.IsNullOrWhiteSpace(fullTag)) return null;
                var match = CabinetTagRegex.Match(fullTag.Trim());
                if (!match.Success) return null;
                string plant = match.Groups["plant"].Value;
                string loc = match.Groups["loc"].Value;
                return new CabinetIdentity
                {
                    Plant = plant,
                    Location = loc,
                    Prefix = "=" + plant + "+" + loc + "-"
                };
            }

            private static CabinetIdentity ParsePageCabinet(Page page)
            {
                string plant = ReadPropertyString(page.Properties.DESIGNATION_PLANT);
                string loc = ReadPropertyString(page.Properties.DESIGNATION_LOCATION);
                if (!String.IsNullOrWhiteSpace(plant) && !String.IsNullOrWhiteSpace(loc))
                {
                    return new CabinetIdentity
                    {
                        Plant = plant.Trim(),
                        Location = loc.Trim(),
                        Prefix = "=" + plant.Trim() + "+" + loc.Trim() + "-"
                    };
                }
                string name = page.Name ?? "";
                int slash = name.IndexOf('/');
                string head = slash >= 0 ? name.Substring(0, slash) : name;
                return ParseTagCabinet(head);
            }

            internal static string[] DiscoverCabinetPrefixes(
                IEnumerable<string> deviceTags, string requestedPrefix, out string[] rejectedCommon)
            {
                ValidateExplicitPrefix(requestedPrefix);
                var tags = (deviceTags ?? Enumerable.Empty<string>())
                    .Where(t => !String.IsNullOrWhiteSpace(t)).ToArray();
                var rejected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var valid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                if (!String.IsNullOrWhiteSpace(requestedPrefix))
                {
                    string req = requestedPrefix.Trim();
                    var parsedReq = ParseTagCabinet(req);
                    if (parsedReq != null)
                    {
                        rejectedCommon = new string[0];
                        return new[] { parsedReq.Prefix };
                    }
                    string locFilter = req.TrimStart('+').TrimEnd('-');
                    foreach (string tag in tags)
                    {
                        var id = ParseTagCabinet(tag);
                        if (id == null) continue;
                        if (!String.Equals(id.Location, locFilter, StringComparison.OrdinalIgnoreCase)) continue;
                        if (IsCommonDesignation(id.Plant))
                        {
                            rejected.Add(id.Prefix);
                            continue;
                        }
                        valid.Add(id.Prefix);
                    }
                    rejectedCommon = rejected.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
                    if (valid.Count == 0 && rejected.Count > 0)
                        throw new ArgumentException(
                            "Cabinet " + requestedPrefix + " only exists under =COMMON; assign an actual plant designation.");
                    return valid.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
                }

                foreach (string tag in tags)
                {
                    var id = ParseTagCabinet(tag);
                    if (id == null) continue;
                    if (!IsCabinetLocation(id.Location)) continue;
                    if (IsCommonDesignation(id.Plant))
                    {
                        rejected.Add(id.Prefix);
                        continue;
                    }
                    valid.Add(id.Prefix);
                }

                rejectedCommon = rejected.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
                if (valid.Count == 0 && rejected.Count > 0)
                    throw new ArgumentException(
                        "Only =COMMON cabinet tags were found (" + String.Join(", ", rejectedCommon) +
                        "); assign actual plant/function designations before building mounting plates.");
                return valid.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
            }

            private static readonly Regex NeutralTerminalRegex =
                new Regex(@"^(?:N\d*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

            private static readonly Regex EarthTerminalRegex =
                new Regex(@"^(?:PE\d*|PEN|FE\d*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

            private static readonly Regex ShieldTerminalRegex =
                new Regex(@"^(?:SH\d*|SHD|SHLD)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

            private static int TerminalDesignationRank(string designation)
            {
                if (String.IsNullOrWhiteSpace(designation)) return 5;
                string s = designation.Trim();
                int n;
                if (Int32.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n)) return 0;
                if (NeutralTerminalRegex.IsMatch(s)) return 2;
                if (EarthTerminalRegex.IsMatch(s)) return 3;
                if (ShieldTerminalRegex.IsMatch(s)) return 4;
                return 1;
            }

            private static int CompareTerminalDesignations(string left, string right)
            {
                string a = (left ?? "").Trim();
                string b = (right ?? "").Trim();
                int rankA = TerminalDesignationRank(a);
                int rankB = TerminalDesignationRank(b);
                if (rankA != rankB) return rankA.CompareTo(rankB);
                if (rankA == 0)
                {
                    int na = Int32.Parse(a, NumberStyles.None, CultureInfo.InvariantCulture);
                    int nb = Int32.Parse(b, NumberStyles.None, CultureInfo.InvariantCulture);
                    return na.CompareTo(nb);
                }
                return StringComparer.OrdinalIgnoreCase.Compare(a, b);
            }

            private static double ResolveEffectiveTopMargin(double topBottomMarginMm, double scale)
            {
                // Keep Row 1 20450 item captions strictly inside the top mounting-plate border at every scale
                // (1:4 -> 40 mm matching R05; 1:10 -> 67 mm physical = 6.7 mm paper).
                return Math.Max(topBottomMarginMm, 22.0 + 4.5 * scale);
            }

            private static double ResolveEffectiveMinDuctClearance(double minDuctClearanceMm, double scale)
            {
                // Reserve 2.6*scale for 20450 item captions plus >= 1.1*scale visual breathing margin on both duct edges.
                return Math.Max(minDuctClearanceMm, 4.8 * scale);
            }

            private static double ResolveRowDuctClearance(
                double minDuctClearanceMm, double scale, bool upperRowHasBelowCaptions)
            {
                double baseClearance = ResolveEffectiveMinDuctClearance(minDuctClearanceMm, scale);
                if (!upperRowHasBelowCaptions)
                    return baseClearance;
                return Math.Max(Math.Max(baseClearance, 18.0) + 6.0, 6.6 * scale);
            }

            private static bool RowHasAlternatingBelowCaptions(
                IList<PlannedPanelPlacement> placements, bool alternateDense, double scale)
            {
                if (!alternateDense || placements == null || placements.Count < 2)
                    return false;
                var reps = new List<PlannedPanelPlacement>(placements.Count);
                for (int i = 0; i < placements.Count; i++)
                {
                    if (placements[i].IsLegendRepresentative)
                        reps.Add(placements[i]);
                }
                if (reps.Count < 2) return false;
                var centerXs = new double[reps.Count];
                var widths = new double[reps.Count];
                var isTerms = new bool[reps.Count];
                for (int i = 0; i < reps.Count; i++)
                {
                    centerXs[i] = (reps[i].LeftMm + reps[i].RightMm) / 2.0;
                    widths[i] = reps[i].WidthMm;
                    isTerms[i] = reps[i].Item != null && reps[i].Item.IsTerminal;
                }
                var flags = ComputeAlternatingCaptionBelowFlags(centerXs, widths, isTerms, true, scale);
                for (int i = 0; i < flags.Length; i++)
                    if (flags[i]) return true;
                return false;
            }

            private static bool MeasuredRowHasAlternatingBelowCaptions(
                List<Function> rowReps,
                Dictionary<Function, bool> repIsTerminalMap,
                Dictionary<Function, List<PointD[]>> repToGroupBoxes,
                bool alternateDense,
                double scale)
            {
                if (!alternateDense || rowReps == null || rowReps.Count < 2)
                    return false;
                var measured = new List<Tuple<double, double, bool>>(rowReps.Count);
                for (int k = 0; k < rowReps.Count; k++)
                {
                    var rep = rowReps[k];
                    List<PointD[]> boxes;
                    var pts = repToGroupBoxes.TryGetValue(rep, out boxes)
                        ? boxes.SelectMany(b => b).ToArray()
                        : rep.GetBoundingBox();
                    if (pts == null || pts.Length < 2) continue;
                    double minX = pts.Min(pt => pt.X);
                    double maxX = pts.Max(pt => pt.X);
                    bool isTerm;
                    if (!repIsTerminalMap.TryGetValue(rep, out isTerm))
                        isTerm = rep is Terminal;
                    measured.Add(Tuple.Create((minX + maxX) / 2.0, maxX - minX, isTerm));
                }
                if (measured.Count < 2) return false;
                measured.Sort((a, b) => a.Item1.CompareTo(b.Item1));
                int count = measured.Count;
                var centerXs = new double[count];
                var widths = new double[count];
                var isTerms = new bool[count];
                for (int k = 0; k < count; k++)
                {
                    centerXs[k] = measured[k].Item1;
                    widths[k] = measured[k].Item2;
                    isTerms[k] = measured[k].Item3;
                }
                var flags = ComputeAlternatingCaptionBelowFlags(centerXs, widths, isTerms, true, scale);
                for (int k = 0; k < flags.Length; k++)
                    if (flags[k]) return true;
                return false;
            }

            private static string ResolveStripKey(PanelFootprintItem item)
            {
                if (!String.IsNullOrWhiteSpace(item.TerminalStripTag))
                    return item.TerminalStripTag.Trim();
                if (!String.IsNullOrWhiteSpace(item.DeviceTag))
                {
                    int colon = item.DeviceTag.IndexOf(':');
                    if (colon > 0) return item.DeviceTag.Substring(0, colon).Trim();
                }
                return item.DeviceTag ?? "";
            }

            private static string ResolveTerminalDesignation(PanelFootprintItem item)
            {
                if (!String.IsNullOrWhiteSpace(item.TerminalDesignation))
                    return item.TerminalDesignation.Trim();
                if (!String.IsNullOrWhiteSpace(item.DeviceTag))
                {
                    int colon = item.DeviceTag.IndexOf(':');
                    if (colon >= 0 && colon + 1 < item.DeviceTag.Length)
                        return item.DeviceTag.Substring(colon + 1).Trim();
                }
                return "";
            }

            private static List<FlowUnit> BuildFlowUnits(
                IEnumerable<PanelFootprintItem> rowItems,
                double usableWidthMm,
                bool groupTerminalStrips)
            {
                var result = new List<FlowUnit>();
                var list = rowItems.ToList();
                var emittedStrips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < list.Count; i++)
                {
                    var item = list[i];
                    if (!item.IsTerminal)
                    {
                        result.Add(new FlowUnit
                        {
                            IsTerminalBlock = false,
                            GroupedStrip = false,
                            StripKey = null,
                            WidthMm = item.WidthMm,
                            HeightMm = item.HeightMm,
                            LegendCount = 1
                        });
                        result[result.Count - 1].Items.Add(item);
                        continue;
                    }

                    string stripKey = ResolveStripKey(item);
                    if (!groupTerminalStrips)
                    {
                        var single = new FlowUnit
                        {
                            IsTerminalBlock = true,
                            GroupedStrip = false,
                            StripKey = stripKey,
                            WidthMm = item.WidthMm,
                            HeightMm = item.HeightMm,
                            LegendCount = 1
                        };
                        single.Items.Add(item);
                        result.Add(single);
                        continue;
                    }

                    if (!emittedStrips.Add(stripKey)) continue;

                    var stripMembers = new List<PanelFootprintItem>();
                    for (int j = i; j < list.Count; j++)
                    {
                        if (list[j].IsTerminal &&
                            String.Equals(ResolveStripKey(list[j]), stripKey, StringComparison.OrdinalIgnoreCase))
                        {
                            stripMembers.Add(list[j]);
                        }
                    }

                    // Keep numeric designations ordered within each strip while preserving ties.
                    var orderedMembers = stripMembers
                        .Select((m, idx) => new { Item = m, Index = idx, Desig = ResolveTerminalDesignation(m) })
                        .OrderBy(x => x.Desig, Comparer<string>.Create(CompareTerminalDesignations))
                        .ThenBy(x => x.Index)
                        .Select(x => x.Item)
                        .ToList();

                    // Keep an entire terminal strip atomic whenever it fits on one rail.
                    // Split into maximal contiguous chunks only if a single strip exceeds usableWidthMm.
                    FlowUnit chunk = null;
                    for (int k = 0; k < orderedMembers.Count; k++)
                    {
                        var member = orderedMembers[k];
                        if (chunk != null && chunk.WidthMm + member.WidthMm > usableWidthMm + GeometryEps)
                        {
                            result.Add(chunk);
                            chunk = null;
                        }
                        if (chunk == null)
                        {
                            chunk = new FlowUnit
                            {
                                IsTerminalBlock = true,
                                GroupedStrip = true,
                                StripKey = stripKey,
                                WidthMm = 0.0,
                                HeightMm = 0.0,
                                LegendCount = 1
                            };
                        }
                        chunk.Items.Add(member);
                        chunk.WidthMm += member.WidthMm;
                        if (member.HeightMm > chunk.HeightMm) chunk.HeightMm = member.HeightMm;
                    }
                    if (chunk != null) result.Add(chunk);
                }

                return result;
            }

            private static double HorizontalGap(
                FlowUnit prev, FlowUnit curr, double deviceGapMm, double stripGapMm)
            {
                if (prev == null) return 0.0;
                if (prev.IsTerminalBlock && curr.IsTerminalBlock)
                {
                    if (!prev.GroupedStrip && !curr.GroupedStrip &&
                        !String.IsNullOrEmpty(prev.StripKey) &&
                        String.Equals(prev.StripKey, curr.StripKey, StringComparison.OrdinalIgnoreCase))
                    {
                        return 0.0;
                    }
                    return stripGapMm;
                }
                return deviceGapMm;
            }

            internal static IList<PlannedPanelPage> PlanFlowRows(
                IList<PanelFootprintItem> items,
                double plateWidthMm,
                double plateHeightMm,
                double deviceGapMm,
                double stripGapMm,
                double ductHeightMm,
                double minClearanceMm,
                double sideMarginMm,
                double topBottomMarginMm,
                int maxLegendRowsPerPage,
                bool groupTerminalStrips,
                double ioReserveWidthMm,
                int ioReserveRowGroup,
                bool alternateDenseItemNumbers = false,
                double scaleForAlternatingClearance = 0.0,
                double topMarginOverrideMm = -1.0)
            {
                if (items == null) throw new ArgumentNullException("items");
                ValidateFinitePositive(plateWidthMm, "plateWidthMm");
                ValidateFinitePositive(plateHeightMm, "plateHeightMm");
                ValidateFiniteNonNegative(deviceGapMm, "deviceGapMm");
                ValidateFiniteNonNegative(stripGapMm, "stripGapMm");
                ValidateFiniteNonNegative(ductHeightMm, "ductHeightMm");
                ValidateFiniteNonNegative(minClearanceMm, "minClearanceMm");
                ValidateFiniteNonNegative(sideMarginMm, "sideMarginMm");
                ValidateFiniteNonNegative(topBottomMarginMm, "topBottomMarginMm");
                ValidateFiniteNonNegative(ioReserveWidthMm, "ioReserveWidthMm");
                if (maxLegendRowsPerPage < 1)
                    throw new ArgumentOutOfRangeException("maxLegendRowsPerPage",
                        "At least one legend row per page is required.");

                double effectiveTopMargin = topMarginOverrideMm >= 0.0 ? topMarginOverrideMm : topBottomMarginMm;
                ValidateFiniteNonNegative(effectiveTopMargin, "topMarginOverrideMm");
                double usableWidth = plateWidthMm - 2.0 * sideMarginMm;
                double usableHeight = plateHeightMm - effectiveTopMargin - topBottomMarginMm;
                if (usableWidth <= 0.0)
                    throw new ArgumentException("Usable plate width after side margins must be positive.");
                if (usableHeight <= 0.0)
                    throw new ArgumentException("Usable plate height after top/bottom margins must be positive.");

                var pages = new List<PlannedPanelPage>();
                if (items.Count == 0) return pages;

                for (int i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    if (item == null)
                        throw new ArgumentException("Footprint items cannot contain null entries.", "items");
                    ValidateFinitePositive(item.WidthMm, "WidthMm");
                    ValidateFinitePositive(item.HeightMm, "HeightMm");
                    if (item.WidthMm > usableWidth + GeometryEps)
                        throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                            "Device {0} width ({1:0.##} mm) exceeds usable plate width ({2:0.##} mm).",
                            item.DeviceTag ?? item.ShortTag ?? "?", item.WidthMm, usableWidth));
                    if (item.HeightMm > usableHeight + GeometryEps)
                        throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                            "Device {0} height ({1:0.##} mm) exceeds usable plate height ({2:0.##} mm).",
                            item.DeviceTag ?? item.ShortTag ?? "?", item.HeightMm, usableHeight));
                }

                // Stage 1: Flow horizontally within each RowGroup with automatic row wrap.
                var draftRows = new List<DraftRow>();
                foreach (var group in items.GroupBy(it => it.RowGroup).OrderBy(g => g.Key))
                {
                    var units = BuildFlowUnits(group, usableWidth, groupTerminalStrips);
                    int wrapIndex = 0;
                    DraftRow current = null;
                    FlowUnit previousUnit = null;
                    double cursorX = 0.0;

                    for (int uIndex = 0; uIndex < units.Count; uIndex++)
                    {
                        var unit = units[uIndex];
                        double gap = HorizontalGap(previousUnit, unit, deviceGapMm, stripGapMm);
                        bool widthOverflow = current != null && cursorX + gap + unit.WidthMm > usableWidth + GeometryEps;
                        bool legendOverflow = current != null && current.LegendCount + unit.LegendCount > maxLegendRowsPerPage;

                        if (current == null || widthOverflow || legendOverflow)
                        {
                            if (current != null)
                            {
                                current.UsedWidthMm = cursorX;
                                draftRows.Add(current);
                                wrapIndex++;
                            }
                            current = new DraftRow
                            {
                                RowGroup = group.Key,
                                WrapIndex = wrapIndex,
                                RowHeightMm = 0.0,
                                UsedWidthMm = 0.0,
                                LegendCount = 0
                            };
                            previousUnit = null;
                            cursorX = 0.0;
                            gap = 0.0;
                        }

                        double unitLeft = sideMarginMm + cursorX + gap;
                        double memberX = unitLeft;
                        for (int m = 0; m < unit.Items.Count; m++)
                        {
                            var member = unit.Items[m];
                            bool isRep = !unit.GroupedStrip || m == 0;
                            current.Placements.Add(new PlannedPanelPlacement
                            {
                                Item = member,
                                LeftMm = memberX,
                                RightMm = memberX + member.WidthMm,
                                WidthMm = member.WidthMm,
                                HeightMm = member.HeightMm,
                                IsLegendRepresentative = isRep,
                                IsContinuationOfStrip = unit.GroupedStrip && m > 0,
                                LegendNumber = 0
                            });
                            memberX += member.WidthMm;
                        }

                        cursorX = cursorX + gap + unit.WidthMm;
                        if (unit.HeightMm > current.RowHeightMm) current.RowHeightMm = unit.HeightMm;
                        current.LegendCount += unit.LegendCount;
                        previousUnit = unit;
                    }

                    if (current != null)
                    {
                        current.UsedWidthMm = cursorX;
                        if (group.Key == ioReserveRowGroup && ioReserveWidthMm > 0.0 &&
                            ioReserveWidthMm <= usableWidth + GeometryEps)
                        {
                            double reserveGap = current.Placements.Count > 0 ? deviceGapMm : 0.0;
                            if (cursorX + reserveGap + ioReserveWidthMm <= usableWidth + GeometryEps)
                            {
                                current.HasIoReserve = true;
                                current.IoReserveLeftMm = sideMarginMm + cursorX + reserveGap;
                                current.IoReserveWidthMm = ioReserveWidthMm;
                                draftRows.Add(current);
                            }
                            else
                            {
                                draftRows.Add(current);
                                draftRows.Add(new DraftRow
                                {
                                    RowGroup = group.Key,
                                    WrapIndex = wrapIndex + 1,
                                    RowHeightMm = Math.Min(80.0, usableHeight),
                                    UsedWidthMm = ioReserveWidthMm,
                                    LegendCount = 0,
                                    HasIoReserve = true,
                                    IoReserveLeftMm = sideMarginMm,
                                    IoReserveWidthMm = ioReserveWidthMm
                                });
                            }
                        }
                        else
                        {
                            draftRows.Add(current);
                        }
                    }
                }

                // Stage 2: Stack physical rows vertically with exact inter-row clearance and automatic pagination.
                var pageBuckets = new List<List<DraftRow>>();
                var activeBucket = new List<DraftRow>();
                double activeContentHeight = 0.0;
                int activeLegendRows = 0;

                for (int i = 0; i < draftRows.Count; i++)
                {
                    var row = draftRows[i];
                    double interRowGap = ductHeightMm + minClearanceMm;
                    if (activeBucket.Count > 0 && alternateDenseItemNumbers && scaleForAlternatingClearance > 0.0)
                    {
                        var prevDraft = activeBucket[activeBucket.Count - 1];
                        if (RowHasAlternatingBelowCaptions(prevDraft.Placements, true, scaleForAlternatingClearance))
                        {
                            interRowGap = ductHeightMm + ResolveRowDuctClearance(
                                minClearanceMm, scaleForAlternatingClearance, true);
                        }
                    }
                    double addedHeight = activeBucket.Count == 0 ? row.RowHeightMm : interRowGap + row.RowHeightMm;
                    bool exceedsHeight = activeBucket.Count > 0 &&
                        activeContentHeight + addedHeight > usableHeight + GeometryEps;
                    bool exceedsLegend = activeBucket.Count > 0 &&
                        activeLegendRows + row.LegendCount > maxLegendRowsPerPage;

                    if (exceedsHeight || exceedsLegend)
                    {
                        pageBuckets.Add(activeBucket);
                        activeBucket = new List<DraftRow>();
                        activeContentHeight = 0.0;
                        activeLegendRows = 0;
                        addedHeight = row.RowHeightMm;
                    }

                    activeBucket.Add(row);
                    activeContentHeight += addedHeight;
                    activeLegendRows += row.LegendCount;
                }
                if (activeBucket.Count > 0) pageBuckets.Add(activeBucket);

                // Stage 3: Materialize exact top-down coordinates, duct centers, and 1..N per-page legend numbers.
                for (int pIdx = 0; pIdx < pageBuckets.Count; pIdx++)
                {
                    var bucket = pageBuckets[pIdx];
                    var plannedPage = new PlannedPanelPage
                    {
                        PageIndex = pIdx,
                        PlateWidthMm = plateWidthMm,
                        PlateHeightMm = plateHeightMm,
                        DuctHeightMm = ductHeightMm
                    };

                    var rowGaps = new double[Math.Max(0, bucket.Count - 1)];
                    double packedHeight = 0.0;
                    for (int rIdx = 0; rIdx < bucket.Count; rIdx++)
                    {
                        packedHeight += bucket[rIdx].RowHeightMm;
                        if (rIdx < bucket.Count - 1)
                        {
                            double baseGap = ductHeightMm +
                                ((alternateDenseItemNumbers && scaleForAlternatingClearance > 0.0 &&
                                  RowHasAlternatingBelowCaptions(bucket[rIdx].Placements, true, scaleForAlternatingClearance))
                                    ? ResolveRowDuctClearance(minClearanceMm, scaleForAlternatingClearance, true)
                                    : minClearanceMm);
                            rowGaps[rIdx] = baseGap;
                            packedHeight += baseGap;
                        }
                    }

                    // On tall mounting plates (>= 1200 mm), distribute moderate extra vertical spacing between rows
                    // when packed content occupies < 65% of usable height so rows don't cram into the top third.
                    // Keep standard R05 plates (<= 1000 mm) 100% unchanged.
                    if (plateHeightMm >= 1200.0 && bucket.Count >= 2 && packedHeight < 0.65 * usableHeight)
                    {
                        double targetSpan = 0.65 * usableHeight;
                        double maxExtraPerGap = Math.Min(180.0, plateHeightMm * 0.10);
                        double extraPerGap = Math.Min(maxExtraPerGap, (targetSpan - packedHeight) / (bucket.Count - 1));
                        if (extraPerGap > 1.0)
                        {
                            for (int rIdx = 0; rIdx < rowGaps.Length; rIdx++)
                                rowGaps[rIdx] += extraPerGap;
                        }
                    }

                    double cursorTop = plateHeightMm - effectiveTopMargin;
                    int nextLegendNumber = 1;
                    int totalPlacements = 0;

                    for (int rIdx = 0; rIdx < bucket.Count; rIdx++)
                    {
                        var draft = bucket[rIdx];
                        double rowTop = cursorTop;
                        double rowBottom = rowTop - draft.RowHeightMm;
                        double railCenterY = (rowTop + rowBottom) / 2.0;

                        var plannedRow = new PlannedPanelRow
                        {
                            RowGroup = draft.RowGroup,
                            WrapIndex = draft.WrapIndex,
                            RailCenterYMm = railCenterY,
                            RowHeightMm = draft.RowHeightMm,
                            BottomYMm = rowBottom,
                            TopYMm = rowTop,
                            UsedWidthMm = draft.UsedWidthMm,
                            HasIoReserve = draft.HasIoReserve,
                            IoReserveLeftMm = draft.IoReserveLeftMm,
                            IoReserveWidthMm = draft.IoReserveWidthMm
                        };

                        for (int k = 0; k < draft.Placements.Count; k++)
                        {
                            var pl = draft.Placements[k];
                            pl.CenterYMm = railCenterY;
                            pl.BottomMm = railCenterY - pl.HeightMm / 2.0;
                            pl.TopMm = railCenterY + pl.HeightMm / 2.0;
                            if (pl.IsLegendRepresentative)
                            {
                                pl.LegendNumber = nextLegendNumber++;
                            }
                            else
                            {
                                pl.LegendNumber = 0;
                            }
                            plannedRow.Placements.Add(pl);
                            totalPlacements++;
                        }

                        if (rIdx > 0)
                        {
                            var prevRow = plannedPage.Rows[rIdx - 1];
                            double ductCenterY = (prevRow.BottomYMm + rowTop) / 2.0;
                            prevRow.DuctBelowCenterYMm = ductCenterY;
                            plannedRow.DuctAboveCenterYMm = ductCenterY;
                            plannedPage.DuctCenterYsMm.Add(ductCenterY);
                        }

                        plannedPage.Rows.Add(plannedRow);
                        plannedPage.RailCenterYsMm.Add(railCenterY);
                        double rowGapBelow = rIdx < rowGaps.Length
                            ? rowGaps[rIdx]
                            : (ductHeightMm + minClearanceMm);
                        cursorTop = rowBottom - rowGapBelow;
                    }

                    plannedPage.LegendRowCount = nextLegendNumber - 1;
                    plannedPage.TotalPlacementCount = totalPlacements;
                    pages.Add(plannedPage);
                }

                return pages;
            }

            internal static int CountPlannedDuctIntersections(PlannedPanelPage page)
            {
                if (page.DuctCenterYsMm == null || page.DuctCenterYsMm.Count == 0 || page.DuctHeightMm <= 0.0)
                    return 0;

                double halfDuct = page.DuctHeightMm / 2.0;
                int hits = 0;
                for (int d = 0; d < page.DuctCenterYsMm.Count; d++)
                {
                    double ductBottom = page.DuctCenterYsMm[d] - halfDuct;
                    double ductTop = page.DuctCenterYsMm[d] + halfDuct;
                    for (int r = 0; r < page.Rows.Count; r++)
                    {
                        var placements = page.Rows[r].Placements;
                        for (int k = 0; k < placements.Count; k++)
                        {
                            var item = placements[k];
                            if (ductTop > item.BottomMm + GeometryEps && ductBottom < item.TopMm - GeometryEps)
                                hits++;
                        }
                    }
                }
                return hits;
            }

            private static string ResolveZoneLabel(string[] labels, int rowGroup, int wrapIndex)
            {
                if (labels == null || rowGroup < 0 || rowGroup >= labels.Length)
                    return "";
                string baseLabel = labels[rowGroup];
                if (String.IsNullOrWhiteSpace(baseLabel)) return "";
                return wrapIndex > 0 ? baseLabel + "（续）" : baseLabel;
            }

            internal static CabinetPanelResult BuildAllCabinets(Project project, CabinetPanelOptions options)
            {
                var result = new CabinetPanelResult();
                var schematicDevices = CollectProjectSchematicDevices(project);
                var stripDescriptions = CollectTerminalStripDescriptions(project);
                var doorPlacedTags = CollectDoorPanelPlacedTags(project, options.StartPageNumber);

                string[] rejectedCommon;
                var prefixes = DiscoverCabinetPrefixes(
                    schematicDevices.Select(f => f.Name),
                    options.CabinetPrefix,
                    out rejectedCommon);

                for (int i = 0; i < rejectedCommon.Length; i++)
                    result.RejectedCommonCabinets.Add(rejectedCommon[i]);

                if (prefixes.Length == 0)
                    return result;

                EplanProjectCli.EnsurePanelLegendForm(project, options.LegendForm);

                var macroCache = new Dictionary<string, ResolvedPanelMacro>(StringComparer.OrdinalIgnoreCase);
                var offsetCache = new EplanApiToolkit.MacroOriginOffsetCache();

                for (int cIdx = 0; cIdx < prefixes.Length; cIdx++)
                {
                    string prefix = prefixes[cIdx];
                    var identity = ParseTagCabinet(prefix);
                    if (identity == null || IsCommonDesignation(identity.Plant))
                        throw new ArgumentException("Invalid cabinet prefix: " + prefix);

                    var skipped = new List<string>();
                    var records = PrepareCabinetDeviceRecords(
                        project, schematicDevices, prefix, options, stripDescriptions, macroCache, skipped, doorPlacedTags);
                    for (int s = 0; s < skipped.Count; s++)
                        result.SkippedUnpartedDevices.Add(skipped[s]);

                    if (records.Count == 0)
                        continue;

                    // Create page 0 first so we can measure the actual project plot frame accurately.
                    int firstPageNum = options.StartPageNumber;
                    string firstTitle = "+" + identity.Location + " 控制柜安装板布局";
                    var firstPage = CreatePage(
                        project,
                        identity.Plant,
                        identity.Location,
                        firstPageNum.ToString(CultureInfo.InvariantCulture),
                        firstTitle,
                        DocumentTypeManager.DocumentType.PanelLayout,
                        options.Frame,
                        1.0);

                    var frameMetrics = MeasureFramePaperArea(firstPage);
                    int maxLegendRows = ResolveMaxLegendRows(options, frameMetrics);
                    double effShellW = options.ShellWidthMm >= options.PlateWidthMm ? options.ShellWidthMm : options.PlateWidthMm + 100.0;
                    double effShellH = options.ShellHeightMm >= options.PlateHeightMm ? options.ShellHeightMm : options.PlateHeightMm + 80.0;
                    var previewFit = SelectFitForCabinet(effShellW, effShellH, frameMetrics);
                    double effMinClearance = ResolveEffectiveMinDuctClearance(options.MinDuctClearanceMm, previewFit.Scale);
                    double effTopMargin = ResolveEffectiveTopMargin(options.TopBottomMarginMm, previewFit.Scale);

                    var footprints = BuildFootprints(records);
                    var plannedPages = PlanFlowRows(
                        footprints,
                        options.PlateWidthMm,
                        options.PlateHeightMm,
                        options.DeviceGapMm,
                        options.TerminalStripGapMm,
                        options.DuctHeightMm,
                        effMinClearance,
                        options.SideMarginMm,
                        options.TopBottomMarginMm,
                        maxLegendRows,
                        options.GroupTerminalStrips,
                        options.IncludeIoReserve ? options.IoReserveWidthMm : 0.0,
                        2,
                        options.AlternateDenseItemNumbers,
                        previewFit.Scale,
                        effTopMargin);
                    if (options.PlateHeightMm <= 1000.0 && plannedPages.Count > 1 && effTopMargin > options.TopBottomMarginMm)
                    {
                        double tightTopMargin = Math.Max(options.TopBottomMarginMm, 3.5 * previewFit.Scale);
                        if (tightTopMargin < effTopMargin - GeometryEps)
                        {
                            var compactPages = PlanFlowRows(
                                footprints,
                                options.PlateWidthMm,
                                options.PlateHeightMm,
                                options.DeviceGapMm,
                                options.TerminalStripGapMm,
                                options.DuctHeightMm,
                                effMinClearance,
                                options.SideMarginMm,
                                options.TopBottomMarginMm,
                                maxLegendRows,
                                options.GroupTerminalStrips,
                                options.IncludeIoReserve ? options.IoReserveWidthMm : 0.0,
                                2,
                                options.AlternateDenseItemNumbers,
                                previewFit.Scale,
                                tightTopMargin);
                            if (compactPages.Count < plannedPages.Count)
                                plannedPages = compactPages;
                        }
                    }

                    if (options.StartPageNumber + plannedPages.Count - 1 > 899)
                        throw new InvalidOperationException(String.Format(CultureInfo.InvariantCulture,
                            "Cabinet {0} requires {1} panel pages starting at /{2}, exceeding the 800-899 panel page band.",
                            prefix, plannedPages.Count, options.StartPageNumber));

                    result.Cabinets.Add(prefix);

                    for (int pIdx = 0; pIdx < plannedPages.Count; pIdx++)
                    {
                        int pageNum = options.StartPageNumber + pIdx;
                        Page targetPage;
                        if (pIdx == 0)
                        {
                            targetPage = firstPage;
                        }
                        else
                        {
                            string contTitle = "+" + identity.Location + " 控制柜安装板布局（续 " +
                                (pIdx + 1).ToString(CultureInfo.InvariantCulture) + "）";
                            targetPage = CreatePage(
                                project,
                                identity.Plant,
                                identity.Location,
                                pageNum.ToString(CultureInfo.InvariantCulture),
                                contTitle,
                                DocumentTypeManager.DocumentType.PanelLayout,
                                options.Frame,
                                1.0);
                        }

                        var summary = RenderPlannedPanelPage(
                            targetPage,
                            identity,
                            pageNum,
                            plannedPages[pIdx],
                            options,
                            frameMetrics,
                            offsetCache);
                        result.Pages.Add(summary);
                    }
                }

                return result;
            }

            internal static CabinetPanelPageSummary BuildSinglePage(
                Page page, IEnumerable<Function> devices, CabinetPanelOptions options)
            {
                var project = page.Project;
                var deviceList = devices.Where(f => f != null && f.IsValid).ToArray();
                CabinetIdentity identity = null;

                if (!String.IsNullOrWhiteSpace(options.CabinetPrefix))
                {
                    identity = ParseTagCabinet(options.CabinetPrefix);
                }
                if (identity == null)
                {
                    identity = ParsePageCabinet(page);
                }
                if (identity == null)
                {
                    foreach (var f in deviceList)
                    {
                        identity = ParseTagCabinet(f.Name);
                        if (identity != null) break;
                    }
                }
                if (identity == null)
                    throw new ArgumentException(
                        "Cannot determine cabinet prefix (=PLANT+LOCATION-) from page or devices.", "page");
                if (IsCommonDesignation(identity.Plant))
                    throw new ArgumentException(
                        "Refusing to build a mounting plate under =COMMON: " + identity.Prefix, "page");

                EplanProjectCli.EnsurePanelLegendForm(project, options.LegendForm);

                var stripDescriptions = CollectTerminalStripDescriptions(project);
                var macroCache = new Dictionary<string, ResolvedPanelMacro>(StringComparer.OrdinalIgnoreCase);
                var offsetCache = new EplanApiToolkit.MacroOriginOffsetCache();
                var skipped = new List<string>();
                var records = PrepareCabinetDeviceRecords(
                    project, deviceList, identity.Prefix, options, stripDescriptions, macroCache, skipped);

                if (records.Count == 0)
                    throw new ArgumentException("No valid parted cabinet devices were supplied for " + identity.Prefix + ".");

                var frameMetrics = MeasureFramePaperArea(page);
                int maxLegendRows = ResolveMaxLegendRows(options, frameMetrics);
                double effShellW = options.ShellWidthMm >= options.PlateWidthMm ? options.ShellWidthMm : options.PlateWidthMm + 100.0;
                double effShellH = options.ShellHeightMm >= options.PlateHeightMm ? options.ShellHeightMm : options.PlateHeightMm + 80.0;
                var previewFit = SelectFitForCabinet(effShellW, effShellH, frameMetrics);
                double effMinClearance = ResolveEffectiveMinDuctClearance(options.MinDuctClearanceMm, previewFit.Scale);
                double effTopMargin = ResolveEffectiveTopMargin(options.TopBottomMarginMm, previewFit.Scale);
                var footprints = BuildFootprints(records);
                var plannedPages = PlanFlowRows(
                    footprints,
                    options.PlateWidthMm,
                    options.PlateHeightMm,
                    options.DeviceGapMm,
                    options.TerminalStripGapMm,
                    options.DuctHeightMm,
                    effMinClearance,
                    options.SideMarginMm,
                    options.TopBottomMarginMm,
                    maxLegendRows,
                    options.GroupTerminalStrips,
                    options.IncludeIoReserve ? options.IoReserveWidthMm : 0.0,
                    2,
                    options.AlternateDenseItemNumbers,
                    previewFit.Scale,
                    effTopMargin);
                if (options.PlateHeightMm <= 1000.0 && plannedPages.Count > 1 && effTopMargin > options.TopBottomMarginMm)
                {
                    double tightTopMargin = Math.Max(options.TopBottomMarginMm, 3.5 * previewFit.Scale);
                    if (tightTopMargin < effTopMargin - GeometryEps)
                    {
                        var compactPages = PlanFlowRows(
                            footprints,
                            options.PlateWidthMm,
                            options.PlateHeightMm,
                            options.DeviceGapMm,
                            options.TerminalStripGapMm,
                            options.DuctHeightMm,
                            effMinClearance,
                            options.SideMarginMm,
                            options.TopBottomMarginMm,
                            maxLegendRows,
                            options.GroupTerminalStrips,
                            options.IncludeIoReserve ? options.IoReserveWidthMm : 0.0,
                            2,
                            options.AlternateDenseItemNumbers,
                            previewFit.Scale,
                            tightTopMargin);
                        if (compactPages.Count < plannedPages.Count)
                            plannedPages = compactPages;
                    }
                }

                if (plannedPages.Count > 1)
                    throw new InvalidOperationException(String.Format(CultureInfo.InvariantCulture,
                        "Devices for {0} require {1} mounting plate pages; call BuildCabinetPanels to automatically create continuation pages.",
                        page.Name, plannedPages.Count));

                int pageNum = ParsePageNumber(page, options.StartPageNumber);
                return RenderPlannedPanelPage(
                    page,
                    identity,
                    pageNum,
                    plannedPages[0],
                    options,
                    frameMetrics,
                    offsetCache);
            }

            private static int ParsePageNumber(Page page, int fallback)
            {
                string counter = ReadPropertyString(page.Properties.PAGE_COUNTER);
                if (String.IsNullOrWhiteSpace(counter) && !String.IsNullOrWhiteSpace(page.Name))
                {
                    int slash = page.Name.LastIndexOf('/');
                    if (slash >= 0 && slash + 1 < page.Name.Length)
                        counter = page.Name.Substring(slash + 1);
                }
                int dot = counter.IndexOf('.');
                if (dot >= 0) counter = counter.Substring(0, dot);
                int parsed;
                return Int32.TryParse(counter.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)
                    ? parsed : fallback;
            }

            private static List<Function> CollectProjectSchematicDevices(Project project)
            {
                var result = new List<Function>();
                foreach (var page in project.Pages)
                {
                    if (page == null || !page.IsValid) continue;
                    var type = page.PageType;
                    if (type != DocumentTypeManager.DocumentType.Circuit &&
                        type != DocumentTypeManager.DocumentType.CircuitSingleLine &&
                        type != DocumentTypeManager.DocumentType.CircuitFluid)
                    {
                        continue;
                    }
                    foreach (var fn in page.Functions)
                    {
                        if (fn == null || !fn.IsValid || !fn.IsPlaced) continue;
                        result.Add(fn);
                    }
                }
                return result;
            }

            private static Dictionary<string, string> CollectTerminalStripDescriptions(Project project)
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var page in project.Pages)
                {
                    if (page == null || !page.IsValid) continue;
                    foreach (var strip in page.Functions.OfType<TerminalStrip>())
                    {
                        if (!strip.IsValid || String.IsNullOrWhiteSpace(strip.Name)) continue;
                        string text = ReadLocalizedText(strip.Properties.FUNC_TEXT);
                        if (!String.IsNullOrWhiteSpace(text) && !map.ContainsKey(strip.Name))
                            map[strip.Name] = text;
                    }
                }
                return map;
            }

            private static HashSet<string> CollectDoorPanelPlacedTags(Project project, int mountingPlateStartPage)
            {
                var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (project == null || project.Pages == null) return tags;
                foreach (var page in project.Pages)
                {
                    if (page == null || !page.IsValid) continue;
                    if (page.PageType != DocumentTypeManager.DocumentType.PanelLayout) continue;
                    int pageNum = ParsePageNumber(page, -1);
                    if (pageNum < 805 || pageNum == mountingPlateStartPage) continue;
                    foreach (var fn in page.Functions)
                    {
                        if (fn == null || !fn.IsValid || !fn.IsPlaced || String.IsNullOrWhiteSpace(fn.Name)) continue;
                        if (String.Equals(ReadSymbolName(fn), "PANP", StringComparison.OrdinalIgnoreCase))
                            tags.Add(fn.Name);
                    }
                }
                return tags;
            }

            private static List<DeviceRecord> PrepareCabinetDeviceRecords(
                Project project,
                IEnumerable<Function> candidates,
                string cabinetPrefix,
                CabinetPanelOptions options,
                Dictionary<string, string> stripDescriptions,
                Dictionary<string, ResolvedPanelMacro> macroCache,
                List<string> skippedUnparted,
                HashSet<string> excludedTags = null)
            {
                var filtered = new List<Function>();
                foreach (var f in candidates)
                {
                    if (f == null || !f.IsValid || !f.IsPlaced) continue;
                    if (String.IsNullOrWhiteSpace(f.Name)) continue;
                    if (excludedTags != null && excludedTags.Contains(f.Name)) continue;
                    if (!f.Name.StartsWith(cabinetPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsCommonDesignation(f.Name)) continue;
                    if (f is Cable || f is TerminalStrip || f is ConnectionDefinitionPoint ||
                        f is PlugStrip || f is Shield)
                        continue;

                    string sym = ReadSymbolName(f);
                    if (String.Equals(sym, "PAN", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(sym, "PANP", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var terminal = f as Terminal;
                    if (terminal != null)
                    {
                        // EPLAN 2027 can mark placed native terminals as IsTemplate=true when matching templates.
                        if (!terminal.IsMainTerminal) continue;
                        filtered.Add(f);
                        continue;
                    }

                    if (f.IsTemplate || !f.IsMainFunction) continue;
                    filtered.Add(f);
                }

                // Deduplicate by full tag, preferring main terminal / main function.
                var unique = filtered
                    .GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.OrderByDescending(f => f is Terminal ? 1 : (f.IsMainFunction ? 1 : 0)).First())
                    .ToList();

                // Deterministic engineering ordering: strip/device tag, then numeric terminal designation.
                unique.Sort((a, b) =>
                {
                    string sa = a.Name.Split(':')[0];
                    string sb = b.Name.Split(':')[0];
                    int cmp = StringComparer.OrdinalIgnoreCase.Compare(sa, sb);
                    if (cmp != 0) return cmp;
                    string da = a.Name.Contains(":") ? a.Name.Substring(a.Name.IndexOf(':') + 1) : "";
                    string db = b.Name.Contains(":") ? b.Name.Substring(b.Name.IndexOf(':') + 1) : "";
                    int tcmp = CompareTerminalDesignations(da, db);
                    return tcmp != 0 ? tcmp : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
                });

                // Pre-cache existing project articles before any LoadFromMasterdata call on EPLAN 2027.
                EplanProjectCli.SafeProjectArticles(project);

                var records = new List<DeviceRecord>();
                var missingVendorMacros = new List<string>();
                var missingVendorMacroSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < unique.Count; i++)
                {
                    var fn = unique[i];
                    string partNr, partVar;
                    if (!ReadFunctionPart(fn, out partNr, out partVar))
                    {
                        skippedUnparted.Add(fn.Name);
                        continue;
                    }

                    bool isTerminal = fn is Terminal;
                    string stripTag = isTerminal ? fn.Name.Split(':')[0] : null;
                    string termDesig = "";
                    if (isTerminal)
                    {
                        termDesig = ReadPropertyString(fn.Properties.FUNC_PINORTERMINALNUMBER);
                        if (String.IsNullOrWhiteSpace(termDesig) && fn.Name.Contains(":"))
                            termDesig = fn.Name.Substring(fn.Name.IndexOf(':') + 1);
                    }

                    int rowGroup = options.RowClassifier != null
                        ? options.RowClassifier(fn)
                        : ClassifyDeviceRow(fn.Name, isTerminal);

                    string shortTag = ExtractShortTag(fn.Name);
                    string description = ResolveDescription(
                        fn, isTerminal, stripTag, shortTag, cabinetPrefix, options.Descriptions, stripDescriptions);

                    string cacheKey = partNr + "|" + partVar + "|" + (isTerminal ? "T" : "D") + "|" +
                        (options.AllowProceduralFallback ? "1" : "0");
                    ResolvedPanelMacro macro;
                    if (!macroCache.TryGetValue(cacheKey, out macro))
                    {
                        macro = ResolveArticleMacro(
                            project, partNr, partVar, isTerminal, rowGroup, options.MacroDirectory,
                            options.AllowProceduralFallback);
                        macroCache[cacheKey] = macro;
                    }

                    if (macro == null)
                    {
                        string missingEntry = fn.Name + " (" + partNr + ")";
                        if (missingVendorMacroSet.Add(missingEntry))
                            missingVendorMacros.Add(missingEntry);
                        continue;
                    }

                    records.Add(new DeviceRecord
                    {
                        Source = fn,
                        DeviceTag = fn.Name,
                        ShortTag = shortTag,
                        PartNumber = partNr,
                        ArticleVariant = partVar,
                        IsTerminal = isTerminal,
                        StripTag = stripTag,
                        TerminalDesignation = termDesig,
                        Description = description,
                        RowGroup = rowGroup,
                        Macro = macro
                    });
                }

                if (missingVendorMacros.Count > 0)
                {
                    throw new InvalidOperationException(
                        "MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED: The following panel devices lack verified RT=6 vendor macros: " +
                        String.Join(", ", missingVendorMacros.ToArray()) +
                        ". Ask the user whether to provide official macros, swap to in-stock models, or explicitly authorize AI datasheet-based vector drawing (AllowProceduralFallback = true).");
                }

                return records;
            }

            private static List<PanelFootprintItem> BuildFootprints(List<DeviceRecord> records)
            {
                var items = new List<PanelFootprintItem>(records.Count);
                for (int i = 0; i < records.Count; i++)
                {
                    var r = records[i];
                    items.Add(new PanelFootprintItem
                    {
                        DeviceTag = r.DeviceTag,
                        ShortTag = r.ShortTag,
                        PartNumber = r.PartNumber,
                        ArticleVariant = r.ArticleVariant,
                        Description = r.Description,
                        WidthMm = r.Macro.WidthMm,
                        HeightMm = r.Macro.HeightMm,
                        RowGroup = r.RowGroup,
                        IsTerminal = r.IsTerminal,
                        TerminalStripTag = r.StripTag,
                        TerminalDesignation = r.TerminalDesignation,
                        Tag = r
                    });
                }
                return items;
            }

            private static string ResolveDescription(
                Function source,
                bool isTerminal,
                string stripTag,
                string shortTag,
                string cabinetPrefix,
                IDictionary<string, string> overrides,
                Dictionary<string, string> stripDescriptions)
            {
                if (overrides != null)
                {
                    string found;
                    if (TryLookupDescription(overrides, source.Name, out found)) return found;
                    if (isTerminal && !String.IsNullOrWhiteSpace(stripTag))
                    {
                        if (TryLookupDescription(overrides, stripTag, out found)) return found;
                        if (stripTag.StartsWith(cabinetPrefix, StringComparison.OrdinalIgnoreCase) &&
                            TryLookupDescription(overrides, stripTag.Substring(cabinetPrefix.Length), out found))
                            return found;
                    }
                    if (!String.IsNullOrWhiteSpace(shortTag) &&
                        TryLookupDescription(overrides, shortTag, out found))
                        return found;
                    if (source.Name.StartsWith(cabinetPrefix, StringComparison.OrdinalIgnoreCase) &&
                        TryLookupDescription(overrides, source.Name.Substring(cabinetPrefix.Length), out found))
                        return found;
                }

                if (isTerminal && !String.IsNullOrWhiteSpace(stripTag))
                {
                    string stripDesc;
                    if (stripDescriptions != null && stripDescriptions.TryGetValue(stripTag, out stripDesc) &&
                        !String.IsNullOrWhiteSpace(stripDesc))
                        return stripDesc;
                    string termText = ReadLocalizedText(source.Properties.FUNC_TEXT);
                    if (!String.IsNullOrWhiteSpace(termText)) return termText;
                    return ExtractShortTag(stripTag) + " 端子排";
                }

                string fnText = ReadLocalizedText(source.Properties.FUNC_TEXT);
                if (!String.IsNullOrWhiteSpace(fnText)) return fnText;
                return shortTag;
            }

            private static bool TryLookupDescription(
                IDictionary<string, string> overrides, string key, out string value)
            {
                value = null;
                if (overrides == null || String.IsNullOrWhiteSpace(key)) return false;
                if (overrides.TryGetValue(key, out value) && !String.IsNullOrWhiteSpace(value))
                    return true;
                foreach (var kv in overrides)
                {
                    if (String.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase) &&
                        !String.IsNullOrWhiteSpace(kv.Value))
                    {
                        value = kv.Value;
                        return true;
                    }
                }
                return false;
            }

            private static bool ReadFunctionPart(Function fn, out string partNr, out string partVar)
            {
                partNr = null;
                partVar = "1";
                var partRef = fn.ArticleReferences.FirstOrDefault(a => !String.IsNullOrWhiteSpace(a.PartNr));
                if (partRef != null)
                {
                    partNr = partRef.PartNr.Trim();
                    partVar = String.IsNullOrWhiteSpace(partRef.VariantNr) ? "1" : partRef.VariantNr.Trim();
                    return true;
                }
                string indexed = ReadPropertyString(fn.Properties.FUNC_ARTICLE_PARTNR[1]);
                if (!String.IsNullOrWhiteSpace(indexed))
                {
                    partNr = indexed.Trim();
                    string iv = ReadPropertyString(fn.Properties.FUNC_ARTICLE_VARIANT[1]);
                    partVar = String.IsNullOrWhiteSpace(iv) ? "1" : iv.Trim();
                    return true;
                }
                return false;
            }

            private static string ReadSymbolName(Function fn)
            {
                try { return fn.SymbolVariant == null ? "" : (fn.SymbolVariant.SymbolName ?? ""); }
                catch (BaseException) { return ""; }
                catch (NullReferenceException) { return ""; }
            }

            private static string ReadPropertyString(PropertyValue value)
            {
                try { return value.IsEmpty ? "" : ((string)value ?? ""); }
                catch (BaseException) { return ""; }
                catch (InvalidCastException)
                {
                    try { return value.ToString() ?? ""; }
                    catch (BaseException) { return ""; }
                }
            }

            private static double ReadPropertyNumber(PropertyValue value)
            {
                try
                {
                    if (value.IsEmpty) return 0.0;
                    double n = (double)value;
                    return Double.IsNaN(n) || Double.IsInfinity(n) ? 0.0 : n;
                }
                catch (BaseException) { return 0.0; }
                catch (InvalidCastException) { return 0.0; }
            }

            private static string ReadLocalizedText(PropertyValue value)
            {
                try
                {
                    if (value.IsEmpty) return "";
                    MultiLangString ml = value.ToMultiLangString();
                    string zh = ml.GetStringToDisplay(ISOCode.Language.L_zh_CN);
                    if (!String.IsNullOrWhiteSpace(zh)) return zh.Trim();
                    string en = ml.GetStringToDisplay(ISOCode.Language.L_en_US);
                    if (!String.IsNullOrWhiteSpace(en)) return en.Trim();
                    string any = ml.GetStringToDisplay(ISOCode.Language.L___);
                    if (!String.IsNullOrWhiteSpace(any)) return any.Trim();
                    return (value.ToString() ?? "").Trim();
                }
                catch (BaseException) { return ""; }
            }

            private static IEnumerable<Placement> PanelPlacementsFlat(IEnumerable<Placement> items)
            {
                if (items == null) yield break;
                foreach (var item in items)
                {
                    if (item == null || !item.IsValid) continue;
                    var group = item as DmGroup;
                    if (group == null) yield return item;
                    else
                    {
                        foreach (var child in PanelPlacementsFlat(group.SubPlacements))
                            yield return child;
                    }
                }
            }

            private static bool IsBadPanelImage(G.Image image, Project project, string macroFolder)
            {
                try
                {
                    string raw = image.FileName;
                    if (String.IsNullOrWhiteSpace(raw)) return true;
                    string path = PathMap.SubstitutePath(raw);
                    string edb = project.ProjectDirectoryPath;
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

            private static bool HasRichPanelInterior(IEnumerable<Placement> placements)
            {
                var items = PanelPlacementsFlat(placements).ToArray();
                if (items.OfType<Block>().Any(b => HasRichPanelInterior(b.SubPlacements)))
                    return true;
                var vectors = items.OfType<G.GraphicalPlacement>()
                    .Where(g => !(g is G.TextBase || g is G.Image))
                    .Select(g => new { Graphic = g, Box = g.GetBoundingBox() })
                    .Where(v => v.Box != null && v.Box.Length >= 2)
                    .ToArray();
                if (vectors.Length < 2) return false;
                var corners = vectors.SelectMany(v => v.Box).ToArray();
                double left = corners.Min(p => p.X);
                double right = corners.Max(p => p.X);
                double bottom = corners.Min(p => p.Y);
                double top = corners.Max(p => p.Y);
                var detail = vectors.Where(v =>
                    R05GateRules.HasInteriorDetail(
                        left, bottom, right, top,
                        v.Box.Min(p => p.X), v.Box.Min(p => p.Y),
                        v.Box.Max(p => p.X), v.Box.Max(p => p.Y)) ||
                    (v.Graphic is G.PolyLine &&
                        Enumerable.Range(0, ((G.PolyLine)v.Graphic).NumberOfPoints)
                            .Select(((G.PolyLine)v.Graphic).GetPointAt)
                            .Any(p => R05GateRules.HasInteriorDetail(left, bottom, right, top, p.X, p.Y, p.X, p.Y))))
                    .ToArray();
                if (detail.Length < 2) return false;
                if (detail.Any(v => !(v.Graphic is G.Line))) return true;
                int distinctDirs = detail.Select(v =>
                {
                    var line = (G.Line)v.Graphic;
                    if (Math.Abs(line.StartPoint.X - line.EndPoint.X) < 0.01) return 0;
                    if (Math.Abs(line.StartPoint.Y - line.EndPoint.Y) < 0.01) return 1;
                    return 2;
                }).Distinct().Count();
                return distinctDirs >= 2;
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

            private static void AccumulateMacroVectorBounds(IEnumerable<Placement> placements,
                ref double minX, ref double minY, ref double maxX, ref double maxY, ref bool found)
            {
                foreach (var item in PanelPlacementsFlat(placements))
                {
                    var block = item as Block;
                    if (block != null)
                    {
                        AccumulateMacroVectorBounds(block.SubPlacements, ref minX, ref minY, ref maxX, ref maxY, ref found);
                        continue;
                    }
                    if (item is G.TextBase || item is G.Image) continue;
                    if (!(item is G.GraphicalPlacement) && !(item is Function)) continue;
                    var box = item.GetBoundingBox();
                    if (box == null || box.Length < 2) continue;
                    for (int i = 0; i < box.Length; i++)
                    {
                        if (!found)
                        {
                            minX = maxX = box[i].X;
                            minY = maxY = box[i].Y;
                            found = true;
                        }
                        else
                        {
                            if (box[i].X < minX) minX = box[i].X;
                            if (box[i].X > maxX) maxX = box[i].X;
                            if (box[i].Y < minY) minY = box[i].Y;
                            if (box[i].Y > maxY) maxY = box[i].Y;
                        }
                    }
                }
            }

            private static bool TryValidateHealthyMacro(
                Project project,
                string rawPath,
                bool isTerminal,
                double articleWidthMm,
                string imageRoot,
                out ResolvedPanelMacro resolved)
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

                        double vMinX = 0.0, vMinY = 0.0, vMaxX = 0.0, vMaxY = 0.0;
                        bool vFound = false;
                        AccumulateMacroVectorBounds(macro.Objects, ref vMinX, ref vMinY, ref vMaxX, ref vMaxY, ref vFound);
                        double measuredW = vFound && (vMaxX - vMinX) > 0.1 ? Math.Max(size.X, vMaxX - vMinX) : size.X;
                        double measuredH = vFound && (vMaxY - vMinY) > 0.1 ? Math.Max(size.Y, vMaxY - vMinY) : size.Y;

                        // Reject historical multi-position strip macros when placing a single terminal.
                        if (isTerminal)
                        {
                            double maxSingleWidth = articleWidthMm > 0.0 && articleWidthMm <= 20.0
                                ? Math.Max(articleWidthMm + 2.0, articleWidthMm * 1.5)
                                : 25.0;
                            if (measuredW > maxSingleWidth)
                                return false;
                        }

                        var flat = PanelPlacementsFlat(macro.Objects).ToArray();
                        string folder = Path.GetDirectoryName(fullPath);
                        if (flat.OfType<G.Image>().Any(img => IsBadPanelImage(img, project, folder)))
                            return false;
                        if (!HasRichPanelInterior(flat))
                            return false;

                        resolved = new ResolvedPanelMacro
                        {
                            Path = fullPath,
                            Directory = folder,
                            Sha256 = ComputeFileSha256(fullPath),
                            WidthMm = measuredW,
                            HeightMm = measuredH,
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

            private static string SafeMacroFileName(string name)
            {
                if (String.IsNullOrWhiteSpace(name)) return null;
                string trimmed = name.Trim();
                if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    trimmed != Path.GetFileName(trimmed))
                    return null;
                return trimmed;
            }

            private static void InferFallbackDimensions(
                Article article, bool isTerminal, int rowGroup, out double width, out double height)
            {
                double aw = ReadPropertyNumber(article.Properties.ARTICLE_WIDTH);
                double ah = ReadPropertyNumber(article.Properties.ARTICLE_HEIGHT);
                if (aw > 0.0 && ah > 0.0)
                {
                    width = aw;
                    height = ah;
                    return;
                }
                if (isTerminal)
                {
                    width = aw > 0.0 ? aw : 5.2;
                    height = ah > 0.0 ? ah : 48.5;
                    return;
                }
                switch (rowGroup)
                {
                    case 0:
                        width = aw > 0.0 ? aw : 36.0;
                        height = ah > 0.0 ? ah : 85.0;
                        break;
                    case 1:
                        width = aw > 0.0 ? aw : 45.0;
                        height = ah > 0.0 ? ah : 125.0;
                        break;
                    case 2:
                        width = aw > 0.0 ? aw : 45.0;
                        height = ah > 0.0 ? ah : 100.0;
                        break;
                    default:
                        width = aw > 0.0 ? aw : 22.5;
                        height = ah > 0.0 ? ah : 78.0;
                        break;
                }
            }

            private static ResolvedPanelMacro ResolveArticleMacro(
                Project project,
                string partNr,
                string partVar,
                bool isTerminal,
                int rowGroup,
                string macroDirectory,
                bool allowProceduralFallback)
            {
                var article = EplanProjectCli.GetOrCreateProjectArticle(project, partNr, partVar);
                string boundGroupMacro = ReadPropertyString(article.Properties.ARTICLE_GROUPSYMBOLMACRO);
                string boundPrimaryMacro = ReadPropertyString(article.Properties.ARTICLE_MACRO);
                double articleWidth = ReadPropertyNumber(article.Properties.ARTICLE_WIDTH);
                double articleHeight = ReadPropertyNumber(article.Properties.ARTICLE_HEIGHT);
                if (String.IsNullOrWhiteSpace(boundGroupMacro) && String.IsNullOrWhiteSpace(boundPrimaryMacro) &&
                    articleWidth <= 0.0 && articleHeight <= 0.0)
                {
                    try
                    {
                        if (article.LoadFromMasterdata())
                        {
                            boundGroupMacro = ReadPropertyString(article.Properties.ARTICLE_GROUPSYMBOLMACRO);
                            boundPrimaryMacro = ReadPropertyString(article.Properties.ARTICLE_MACRO);
                            articleWidth = ReadPropertyNumber(article.Properties.ARTICLE_WIDTH);
                        }
                    }
                    catch (BaseException) { }
                    catch (ApplicationException) { }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                string orderNr = ReadPropertyString(article.Properties.ARTICLE_ORDERNR);
                string imageRoot = PathMap.SubstitutePath("$(MD_IMG)");

                // Tier 1: Prefer already-bound clean RT=6 macro on the project article.
                // Match EPLAN MountingPanelService priority: ARTICLE_MACRO first for non-terminals,
                // ARTICLE_GROUPSYMBOLMACRO first for single terminals.
                ResolvedPanelMacro resolved;
                var boundCandidates = (isTerminal
                    ? new[] { boundGroupMacro, boundPrimaryMacro }
                    : new[] { boundPrimaryMacro, boundGroupMacro })
                    .Where(s => !String.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                for (int i = 0; i < boundCandidates.Length; i++)
                {
                    if (TryValidateHealthyMacro(project, boundCandidates[i], isTerminal, articleWidth, imageRoot, out resolved))
                    {
                        BindArticleMacroAndDimensions(article, resolved, boundGroupMacro, isTerminal, false);
                        return resolved;
                    }
                }

                // Tier 2: Check MacroDirectory for <partNr>.ema / single-<partNr>.ema.
                if (!String.IsNullOrWhiteSpace(macroDirectory) && Directory.Exists(macroDirectory))
                {
                    string dirFull = Path.GetFullPath(macroDirectory);
                    string varSuffix = String.Equals(partVar, "1", StringComparison.OrdinalIgnoreCase) ? "" : "-" + partVar;
                    var baseNames = new List<string>();
                    string safePart = SafeMacroFileName(partNr);
                    string safeOrder = SafeMacroFileName(orderNr);
                    if (safePart != null) baseNames.Add(safePart);
                    if (safeOrder != null && !String.Equals(safeOrder, safePart, StringComparison.OrdinalIgnoreCase))
                        baseNames.Add(safeOrder);

                    var dirCandidates = new List<string>();
                    if (isTerminal)
                    {
                        for (int b = 0; b < baseNames.Count; b++)
                        {
                            if (varSuffix.Length > 0)
                                dirCandidates.Add(Path.Combine(dirFull, "single-" + baseNames[b] + varSuffix + ".ema"));
                            dirCandidates.Add(Path.Combine(dirFull, "single-" + baseNames[b] + ".ema"));
                        }
                    }
                    for (int b = 0; b < baseNames.Count; b++)
                    {
                        if (varSuffix.Length > 0)
                            dirCandidates.Add(Path.Combine(dirFull, baseNames[b] + varSuffix + ".ema"));
                        dirCandidates.Add(Path.Combine(dirFull, baseNames[b] + ".ema"));
                    }

                    foreach (string candidate in dirCandidates.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        if (!File.Exists(candidate)) continue;
                        if (TryValidateHealthyMacro(project, candidate, isTerminal, articleWidth, imageRoot, out resolved))
                        {
                            BindArticleMacroAndDimensions(article, resolved, boundGroupMacro, isTerminal, false);
                            return resolved;
                        }
                    }
                }

                // Hard gate: never silently fall back to procedural vector macros unless explicitly authorized.
                if (!allowProceduralFallback)
                    return null;

                // Tier 3: Generate deterministic project-local pure-vector RT=6 fallback macro.
                double fbWidth, fbHeight;
                InferFallbackDimensions(article, isTerminal, rowGroup, out fbWidth, out fbHeight);
                resolved = CreatePureVectorFallbackMacro(project, fbWidth, fbHeight, isTerminal, rowGroup);
                BindArticleMacroAndDimensions(article, resolved, boundGroupMacro, isTerminal, true);
                return resolved;
            }

            private static void BindArticleMacroAndDimensions(
                Article article,
                ResolvedPanelMacro resolved,
                string previousGroupMacro,
                bool isTerminal,
                bool usePortableDocPath)
            {
                // MountingPanelService.CreateArticlePlacement does not expand $(P) on EPLAN 2027;
                // bind the verified rooted macro path so RT=6 vector detail always instantiates cleanly.
                string bindingPath = resolved.Path;
                if (!String.Equals(previousGroupMacro, bindingPath, StringComparison.OrdinalIgnoreCase))
                    article.Properties.ARTICLE_GROUPSYMBOLMACRO = bindingPath;
                string primary = ReadPropertyString(article.Properties.ARTICLE_MACRO);
                if (isTerminal || String.IsNullOrWhiteSpace(primary) || usePortableDocPath)
                    article.Properties.ARTICLE_MACRO = bindingPath;
                if (ReadPropertyNumber(article.Properties.ARTICLE_WIDTH) <= 0.0)
                    article.Properties.ARTICLE_WIDTH = resolved.WidthMm;
                if (ReadPropertyNumber(article.Properties.ARTICLE_HEIGHT) <= 0.0)
                    article.Properties.ARTICLE_HEIGHT = resolved.HeightMm;
            }

            private static List<EplanApiToolkit.DxfEntity> BuildPureVectorEntities(
                double width, double height, bool isTerminal, int rowGroup)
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
                        if (r >= 0.25 && cx - r > 0.05 && cx + r < width - 0.05 &&
                            cy - r > 0.05 && cy + r < height - 0.05)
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

                // Exact outer contour [0, 0]..[width, height].
                addRect(0.0, 0.0, width, height, 7, 0.25);

                // Inner bezel inset strictly inside the outer contour.
                double dx = Math.Min(2.2, width * 0.14);
                double dy = Math.Min(3.0, height * 0.08);
                if (width - 2.0 * dx > 0.5 && height - 2.0 * dy > 0.5)
                    addRect(dx, dy, width - 2.0 * dx, height - 2.0 * dy, 7, 0.18);

                if (isTerminal)
                {
                    double r = Math.Min(1.1, Math.Min(width * 0.22, height * 0.06));
                    addLine(dx, height * 0.34, width - dx, height * 0.34, 7, 0.18);
                    addLine(dx, height * 0.66, width - dx, height * 0.66, 7, 0.18);
                    addLine(width * 0.5, height * 0.36, width * 0.5, height * 0.64, 7, 0.18);
                    addCircle(width * 0.5, height * 0.20, r, 7, 0.18);
                    addCircle(width * 0.5, height * 0.80, r, 7, 0.18);
                    addCircle(width * 0.5, height * 0.50, r * 0.8, 5, 0.18);
                }
                else
                {
                    double topBandY = height * 0.82;
                    double botBandY = height * 0.18;
                    addLine(dx, topBandY, width - dx, topBandY, 7, 0.18);
                    addLine(dx, botBandY, width - dx, botBandY, 7, 0.18);

                    // Top & bottom terminal screw rows inside the bands.
                    int cols = Math.Max(2, Math.Min(6, (int)Math.Floor((width - 2.0 * dx) / 9.0)));
                    double cellW = (width - 2.0 * dx) / cols;
                    double screwR = Math.Min(1.6, Math.Min(cellW * 0.24, (height - topBandY - dy) * 0.28));
                    for (int c = 0; c < cols; c++)
                    {
                        double cx = dx + (c + 0.5) * cellW;
                        addCircle(cx, (topBandY + height - dy) * 0.5, screwR, 7, 0.18);
                        addCircle(cx, (dy + botBandY) * 0.5, screwR, 7, 0.18);
                    }

                    // Center functional detail block (breaker toggle / LED / vent slots).
                    double midW = (width - 2.0 * dx) * 0.64;
                    double midH = (topBandY - botBandY) * 0.50;
                    double midX = (width - midW) * 0.5;
                    double midY = (height - midH) * 0.5;
                    if (midW > 2.0 && midH > 2.0)
                    {
                        addRect(midX, midY, midW, midH, 7, 0.18);
                        if (rowGroup == 2)
                        {
                            double ledR = Math.Min(1.2, Math.Min(midW * 0.08, midH * 0.08));
                            addCircle(midX + midW * 0.25, midY + midH * 0.78, ledR, 5, 0.18);
                            addCircle(midX + midW * 0.50, midY + midH * 0.78, ledR, 5, 0.18);
                        }
                        else
                        {
                            addLine(midX + midW * 0.15, midY + midH * 0.5,
                                midX + midW * 0.85, midY + midH * 0.5, 5, 0.18);
                        }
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

            private static ResolvedPanelMacro CreatePureVectorFallbackMacro(
                Project project, double widthMm, double heightMm, bool isTerminal, int rowGroup)
            {
                string folder = Path.Combine(project.ProjectDirectoryPath, "DOC", "PanelMacros");
                Directory.CreateDirectory(folder);
                string key = String.Format(CultureInfo.InvariantCulture,
                    "panel-builder-vector-v1|{0}|{1:R}|{2:R}|{3}|{4}",
                    typeof(WindowMacro).Assembly.FullName, widthMm, heightMm, isTerminal ? 1 : 0, rowGroup);
                string hash;
                using (var sha = SHA256.Create())
                    hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key)))
                        .Replace("-", "").ToLowerInvariant();
                string file = Path.Combine(folder, hash + ".ema");

                ResolvedPanelMacro existing;
                if (File.Exists(file) &&
                    TryValidateHealthyMacro(project, file, isTerminal, widthMm, null, out existing) &&
                    Math.Abs(existing.WidthMm - widthMm) <= 0.05 &&
                    Math.Abs(existing.HeightMm - heightMm) <= 0.05)
                {
                    existing.IsVectorFallback = true;
                    return existing;
                }

                string staged = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".ema");
                var tempPage = new Page();
                try
                {
                    tempPage.Create(project, DocumentTypeManager.DocumentType.PanelLayout, new PagePropertyList());
                    tempPage.Properties.PAGE_SCALE = 1;
                    var entities = BuildPureVectorEntities(widthMm, heightMm, isTerminal, rowGroup);
                    var placements = EplanApiToolkit.RenderDxfGeometry(tempPage, entities, new PointD(0, 0), 1).ToArray();
                    var rt = WindowMacro.Enums.RepresentationType.ArticlePlacement;
                    var desc = new MultiLangString();
                    desc.AddString(ISOCode.Language.L___, "Panel outline");
                    using (var macro = new WindowMacro())
                        macro.Create(staged, rt, 0, placements, desc, new PointD(0, 0));
                    CleanGeneratedMacroXml(staged);

                    ResolvedPanelMacro checkedMacro;
                    if (!TryValidateHealthyMacro(project, staged, isTerminal, widthMm, null, out checkedMacro))
                        throw new InvalidDataException("Generated pure-vector panel macro failed RT=6 health check.");

                    if (File.Exists(file)) File.Delete(file);
                    File.Move(staged, file);
                    checkedMacro.Path = file;
                    checkedMacro.Directory = folder;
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

            private static string ComputeFileSha256(string path)
            {
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(path))
                    return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            }

            private static FramePaperMetrics MeasureFramePaperArea(Page page)
            {
                double savedScale = ReadPropertyNumber(page.Properties.PAGE_SCALE);
                if (savedScale <= 0.0) savedScale = 1.0;
                page.Properties.PAGE_SCALE = 1.0;

                PointD paper;
                try { paper = page.PlotFrame.Size; }
                catch (BaseException) { paper = new PointD(420.0, 297.0); }
                if (!(paper.X > 0.0 && paper.Y > 0.0) || Double.IsInfinity(paper.X) || Double.IsInfinity(paper.Y))
                    paper = new PointD(420.0, 297.0);

                double[] verified = EplanProjectCli.VerifiedDrawingBounds(page);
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

            private static double ComputeCabinetAvailPaperHeight(FramePaperMetrics metrics)
            {
                double frameTopPaper = metrics.OriginYPaper + metrics.HeightPaper;
                double safeBottomPaper = ComputeSafeBottomPaper(metrics);
                double maxCabinetTopPaper = frameTopPaper - 22.0;
                return Math.Max(40.0, maxCabinetTopPaper - safeBottomPaper);
            }

            private static int ResolveMaxLegendRows(CabinetPanelOptions options, FramePaperMetrics metrics)
            {
                if (options.MaxLegendRowsPerPage > 0)
                    return options.MaxLegendRowsPerPage;
                double frameTopPaper = metrics.OriginYPaper + metrics.HeightPaper;
                double safeBottomPaper = ComputeSafeBottomPaper(metrics);
                // STANDARD_PANEL_4COL uses 4 mm per data row and ~18 mm header/footer (expanded O128 y=267..280 + footer y=259..263).
                double usableForRows = frameTopPaper - 23.0 - safeBottomPaper - 18.0;
                int computed = (int)Math.Floor(usableForRows / 4.0);
                return Math.Max(1, computed);
            }

            private static PanelScaleLayout SelectFitForCabinet(
                double shellWidthMm, double shellHeightMm, FramePaperMetrics metrics)
            {
                double legendReservePaper = 162.0;
                double leftLabelPaper = 24.0;
                double marginPaper = 12.0;
                if (metrics.WidthPaper <= legendReservePaper + leftLabelPaper + 2.0 * marginPaper + 20.0)
                {
                    legendReservePaper = 158.0;
                    leftLabelPaper = 14.0;
                    marginPaper = 6.0;
                }
                double availPaperH = ComputeCabinetAvailPaperHeight(metrics);
                double effectiveFrameHeight = availPaperH + 2.0 * marginPaper;
                return SelectOptimalPanelScale(
                    shellWidthMm,
                    shellHeightMm,
                    metrics.WidthPaper,
                    effectiveFrameHeight,
                    legendReservePaper,
                    leftLabelPaper,
                    marginPaper);
            }

            private static void AttachArticleSafely(Function ap, string partNr, string partVar)
            {
                if (ap.ArticleReferences.Any(a =>
                    String.Equals(a.PartNr, partNr, StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(a.VariantNr, partVar, StringComparison.OrdinalIgnoreCase)))
                    return;

                try
                {
                    ap.AddArticleReference(partNr, partVar, 1);
                }
                catch (CannotAddArticleException)
                {
                    ap.Properties.FUNC_ARTICLE_PARTNR[1] = partNr;
                    ap.Properties.FUNC_ARTICLE_VARIANT[1] = partVar;
                    ap.Properties.FUNC_ARTICLE_COUNT[1] = 1;
                }
            }

            private static CabinetPanelPageSummary RenderPlannedPanelPage(
                Page page,
                CabinetIdentity identity,
                int pageNumber,
                PlannedPanelPage plan,
                CabinetPanelOptions options,
                FramePaperMetrics frameMetrics,
                EplanApiToolkit.MacroOriginOffsetCache offsetCache)
            {
                double plateW = options.PlateWidthMm;
                double plateH = options.PlateHeightMm;
                double shellW = options.ShellWidthMm >= plateW ? options.ShellWidthMm : plateW + 100.0;
                double shellH = options.ShellHeightMm >= plateH ? options.ShellHeightMm : plateH + 80.0;

                var fit = SelectFitForCabinet(shellW, shellH, frameMetrics);
                int scale = fit.Scale;
                page.Properties.PAGE_SCALE = scale;

                double frameTopPaper = frameMetrics.OriginYPaper + frameMetrics.HeightPaper;
                double frameTopModel = frameTopPaper * scale;
                double innerBottomPaper = frameMetrics.SheetHeightPaper >= 260.0
                    ? Math.Max(frameMetrics.OriginYPaper, 42.0)
                    : frameMetrics.OriginYPaper;
                double safeBottomPaper = ComputeSafeBottomPaper(frameMetrics);
                double maxCabinetTopPaper = frameTopPaper - 22.0;
                double shellPaperH = shellH / scale;
                double availPaperH = maxCabinetTopPaper - safeBottomPaper;
                double cabinetBottomPaper;
                if (availPaperH >= shellPaperH)
                {
                    // Balance bottom clearance with the top sheet-header margin (12.5 mm sheet / 8.84 mm PDF)
                    // so every edge clears the 8.0 mm PDF normal margin gate while keeping |centerY| <= 4 mm PDF.
                    double slackPaper = availPaperH - shellPaperH;
                    cabinetBottomPaper = safeBottomPaper + Math.Min(slackPaper * 0.10, 2.0);
                }
                else
                {
                    cabinetBottomPaper = Math.Max(innerBottomPaper + 12.5, maxCabinetTopPaper - shellPaperH);
                }

                double cabinetX = fit.OriginX + frameMetrics.OriginXPaper * scale;
                double cabinetY = cabinetBottomPaper * scale;

                var shell = new G.Rectangle();
                shell.Create(page);
                shell.SetArea(
                    new PointD(cabinetX, cabinetY),
                    new PointD(cabinetX + shellW, cabinetY + shellH));
                shell.Pen = new G.Pen(7, 0, 1, 0.18, shell.Pen.LineEndType);

                double ox = cabinetX + (shellW - plateW) / 2.0;
                double oy = cabinetY + (shellH - plateH) / 2.0;
                string plateTag = identity.Prefix + pageNumber.ToString(CultureInfo.InvariantCulture) + "MP1";
                string plateTitle = plan.PageIndex == 0
                    ? "+" + identity.Location + " 安装板"
                    : "+" + identity.Location + " 安装板（续 " + (plan.PageIndex + 1).ToString(CultureInfo.InvariantCulture) + "）";
                var plate = AddPanelPlate(page, plateTag, new PointD(ox, oy), new PointD(ox + plateW, oy + plateH), plateTitle);
                HidePanelPlateDefaultCaptions(plate);

                // Compute top mounting-plate dimension bar Y first so sheet header can avoid it if frame is unusually cramped.
                double dimY = cabinetY + shellH + 3.0 * scale;
                double maxDimY = frameTopModel - 19.0 * scale;
                if (dimY > maxDimY)
                    dimY = Math.Max(cabinetY + shellH + 1.2 * scale, maxDimY);

                // R05 top sheet header caption in sheet coordinates (>= 8.8 mm left/top PDF margin > 8.0 mm gate).
                string sheetHeader = !String.IsNullOrWhiteSpace(options.SheetHeaderText)
                    ? options.SheetHeaderText.Trim()
                    : String.Format(
                        CultureInfo.InvariantCulture,
                        "+{0} 控制柜安装板 2D 布局（1:{1} · EPLAN 原生 2D 部件放置与嵌入式箱柜设备清单）",
                        identity.Location,
                        scale);
                double headerAnchorX = (frameMetrics.OriginXPaper + 13.0) * scale;
                double dimCaptionTopPaper = dimY / scale + 0.6 + 1.55;
                double headerBottomPaper = frameTopPaper - 12.5 - 1.85;
                if (dimCaptionTopPaper > headerBottomPaper - 1.0)
                {
                    double rightZoneX = Math.Max(
                        fit.LegendX + frameMetrics.OriginXPaper * scale,
                        cabinetX + shellW + 4.0 * scale);
                    double maxHeaderX = (frameMetrics.OriginXPaper + frameMetrics.WidthPaper - 13.0) * scale;
                    if (rightZoneX < maxHeaderX - 40.0 * scale)
                        headerAnchorX = rightZoneX;
                }
                var sheetHeaderLabel = AddZoneLabel(
                    page,
                    sheetHeader,
                    new PointD(headerAnchorX, frameTopModel - 12.5 * scale),
                    1.85 * scale);
                sheetHeaderLabel.Justification = G.TextBase.JustificationType.TopLeft;

                // R05 top mounting-plate dimension bar + caption (strictly below sheet header).
                var dimBar = new G.Line();
                dimBar.Create(page, new PointD(ox, dimY), new PointD(ox + plateW, dimY));
                dimBar.Pen = new G.Pen(7, 0, 1, 0.15, dimBar.Pen.LineEndType);
                double tickHalf = 1.0 * scale;
                var dimTickLeft = new G.Line();
                dimTickLeft.Create(page, new PointD(ox, dimY - tickHalf), new PointD(ox, dimY + tickHalf));
                dimTickLeft.Pen = new G.Pen(7, 0, 1, 0.15, dimTickLeft.Pen.LineEndType);
                var dimTickRight = new G.Line();
                dimTickRight.Create(page, new PointD(ox + plateW, dimY - tickHalf), new PointD(ox + plateW, dimY + tickHalf));
                dimTickRight.Pen = new G.Pen(7, 0, 1, 0.15, dimTickRight.Pen.LineEndType);
                string dimCaptionText = String.Format(
                    CultureInfo.InvariantCulture,
                    "安装板 {0:0}×{1:0}mm（柜体 {2:0}×{3:0}mm · 比例 1:{4}）",
                    plateW, plateH, shellW, shellH, scale);
                var dimCaption = AddZoneLabel(
                    page,
                    dimCaptionText,
                    new PointD(ox + plateW / 2.0, dimY + 0.6 * scale),
                    1.55 * scale);
                dimCaption.Justification = G.TextBase.JustificationType.BottomCenter;

                var summary = new CabinetPanelPageSummary
                {
                    CabinetPrefix = identity.Prefix,
                    PageName = page.Name,
                    PageNumber = pageNumber,
                    Page = page,
                    Plate = plate,
                    Scale = scale,
                    PlateOriginX = ox,
                    PlateOriginY = oy,
                    PlateWidthMm = plateW,
                    PlateHeightMm = plateH,
                    Plan = plan
                };

                var fallbackParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var rowBoxes = new List<List<PointD[]>>();
                var placedArticles = new List<Function>();
                var representatives = new List<Function>();
                var rowRepLists = new List<List<Function>>();
                var repIsTerminalMap = new Dictionary<Function, bool>();
                var repToGroupBoxes = new Dictionary<Function, List<PointD[]>>();
                var activeStripRepByRowKey = new Dictionary<string, Function>(StringComparer.OrdinalIgnoreCase);

                var rowHasBelowCaptions = new List<bool>();
                double cumulativeYShift = 0.0;
                double prevRowActualBottom = Double.PositiveInfinity;

                for (int rIdx = 0; rIdx < plan.Rows.Count; rIdx++)
                {
                    var row = plan.Rows[rIdx];
                    bool prevRowHasBelow = rIdx > 0 && rowHasBelowCaptions[rIdx - 1];
                    double rowClearance = ResolveRowDuctClearance(options.MinDuctClearanceMm, scale, prevRowHasBelow);
                    double rowRequiredChannel = options.DuctHeightMm > 0.0
                        ? options.DuctHeightMm + rowClearance
                        : rowClearance;
                    if (rIdx > 0 && !Double.IsPositiveInfinity(prevRowActualBottom))
                    {
                        double plannedTopNow = oy + row.TopYMm - cumulativeYShift;
                        double preShortfall = plannedTopNow - (prevRowActualBottom - rowRequiredChannel);
                        if (preShortfall > 0.05)
                            cumulativeYShift += preShortfall;
                    }

                    List<PointD[]> boxesInRow = null;
                    List<Function> rowPlaced = null;
                    List<Function> rowReps = null;
                    Dictionary<Function, bool> rowRepIsTerminal = null;
                    Dictionary<Function, List<PointD[]>> rowRepGroups = null;

                    for (int attempt = 0; attempt < 2; attempt++)
                    {
                        var rowPriorIds = new HashSet<string>(
                            page.AllFirstLevelPlacements.Select(item => item.ObjectIdentifier.ToString()),
                            StringComparer.Ordinal);
                        boxesInRow = new List<PointD[]>();
                        rowPlaced = new List<Function>();
                        rowReps = new List<Function>();
                        rowRepIsTerminal = new Dictionary<Function, bool>();
                        rowRepGroups = new Dictionary<Function, List<PointD[]>>();
                        var activeStripRep = new Dictionary<string, Function>(StringComparer.OrdinalIgnoreCase);

                        double prevRightModel = Double.NegativeInfinity;
                        PlannedPanelPlacement prevPlacement = null;
                        double rowCenterTargetY = oy + row.RailCenterYMm - cumulativeYShift;

                        for (int pIdx = 0; pIdx < row.Placements.Count; pIdx++)
                        {
                            var pl = row.Placements[pIdx];
                            var rec = (DeviceRecord)pl.Item.Tag;
                            if (rec.Macro.IsVectorFallback) fallbackParts.Add(rec.PartNumber);

                            double targetX = ox + pl.LeftMm;
                            if (pl.IsContinuationOfStrip && !Double.IsNegativeInfinity(prevRightModel))
                            {
                                // Chain contiguous strip terminals tightly on real placed right edge.
                                targetX = prevRightModel;
                            }
                            else if (prevPlacement != null && !Double.IsNegativeInfinity(prevRightModel))
                            {
                                double minGap = (prevPlacement.Item.IsTerminal && pl.Item.IsTerminal)
                                    ? options.TerminalStripGapMm
                                    : options.DeviceGapMm;
                                if (targetX < prevRightModel + minGap - 0.01)
                                    targetX = prevRightModel + minGap;
                            }

                            var targetPt = new PointD(targetX, rowCenterTargetY);

                            var priorIds = new HashSet<string>(
                                page.AllFirstLevelPlacements.Select(item => item.ObjectIdentifier.ToString()),
                                StringComparer.Ordinal);

                            var ap = EplanApiToolkit.PlaceAlignedArticle(
                                plate,
                                page,
                                rec.PartNumber,
                                rec.ArticleVariant,
                                0,
                                targetPt,
                                targetPt,
                                true,
                                0.01,
                                offsetCache,
                                rec.Macro.Sha256);

                            short kind = (short)(pl.IsLegendRepresentative ? 1 : 3);
                            var fd = ap.FunctionDefinition;
                            if (fd == null ||
                                fd.FunctionCategory != Eplan.EplApi.Base.Enums.FunctionCategory.ArticlePlacement ||
                                fd.Group != 1 || fd.Id != kind)
                            {
                                ap.FunctionDefinition = new FunctionDefinition(
                                    page.Project,
                                    Eplan.EplApi.Base.Enums.FunctionCategory.ArticlePlacement,
                                    1,
                                    kind);
                            }

                            bool groupedTerminal = rec.IsTerminal && options.GroupTerminalStrips;
                            ap.Name = groupedTerminal ? rec.StripTag : rec.DeviceTag;
                            ap.IsMainFunction = false;
                            if (groupedTerminal && !pl.IsLegendRepresentative && !String.IsNullOrWhiteSpace(rec.TerminalDesignation))
                            {
                                ap.Properties.FUNC_PINORTERMINALNUMBER = rec.TerminalDesignation;
                            }

                            if (pl.IsLegendRepresentative)
                            {
                                if (!String.IsNullOrWhiteSpace(rec.Description))
                                {
                                    string fittedDesc = FitTextToSingleLineWidth(rec.Description, 73.0, 1.50);
                                    var localized = Localized(fittedDesc);
                                    if (!groupedTerminal && rec.Source != null && rec.Source.IsValid &&
                                        rec.Source.Properties.FUNC_TEXT.IsEmpty)
                                    {
                                        rec.Source.Properties.FUNC_TEXT = localized;
                                    }
                                    ap.Properties.FUNC_TEXT = localized;
                                }
                                else if (!groupedTerminal && rec.Source != null && rec.Source.IsValid)
                                {
                                    string srcText = ReadLocalizedText(rec.Source.Properties.FUNC_TEXT);
                                    if (String.IsNullOrWhiteSpace(srcText))
                                        ap.Properties.FUNC_TEXT = rec.Source.Properties.FUNC_TEXT;
                                    else
                                        ap.Properties.FUNC_TEXT = Localized(FitTextToSingleLineWidth(srcText, 73.0, 1.50));
                                }
                                rowReps.Add(ap);
                                rowRepIsTerminal[ap] = rec.IsTerminal;
                            }

                            AttachArticleSafely(ap, rec.PartNumber, rec.ArticleVariant);

                            var added = page.AllFirstLevelPlacements
                                .Where(item => !priorIds.Contains(item.ObjectIdentifier.ToString()))
                                .ToArray();
                            EplanApiToolkit.CleanMacroMetadata(
                                added,
                                t =>
                                {
                                    string txt = t.Contents == null ? "" : t.Contents.ToString().Trim();
                                    return MetadataTextRegex.IsMatch(txt) ||
                                        (txt.Length > 6 && t.Height > 0 && t.Height < 0.8 * scale);
                                },
                                img => IsBadPanelImage(img, page.Project, rec.Macro.Directory));

                            var box = ap.GetBoundingBox();
                            boxesInRow.Add(box);
                            rowPlaced.Add(ap);

                            string rowStripKey = rIdx.ToString(CultureInfo.InvariantCulture) + "|" + (rec.StripTag ?? "");
                            if (pl.IsLegendRepresentative)
                            {
                                var grp = new List<PointD[]> { box };
                                rowRepGroups[ap] = grp;
                                if (groupedTerminal) activeStripRep[rowStripKey] = ap;
                            }
                            else if (groupedTerminal)
                            {
                                Function stripRep;
                                if (activeStripRep.TryGetValue(rowStripKey, out stripRep))
                                    rowRepGroups[stripRep].Add(box);
                            }

                            prevRightModel = box.Max(pt => pt.X);
                            prevPlacement = pl;
                        }

                        if (attempt == 0 && rIdx > 0 && boxesInRow.Count > 0 && !Double.IsPositiveInfinity(prevRowActualBottom))
                        {
                            double actualTop = boxesInRow.SelectMany(b => b).Max(pt => pt.Y);
                            double actualBottom = boxesInRow.SelectMany(b => b).Min(pt => pt.Y);
                            double postShortfall = actualTop - (prevRowActualBottom - rowRequiredChannel);
                            double availableBelow = actualBottom - (oy + 8.0);
                            if (postShortfall > 0.1 && availableBelow > 0.5)
                            {
                                double delta = Math.Min(postShortfall, availableBelow);
                                foreach (var created in page.AllFirstLevelPlacements
                                    .Where(item => !rowPriorIds.Contains(item.ObjectIdentifier.ToString())).ToArray())
                                {
                                    if (created.IsValid) created.Remove();
                                }
                                cumulativeYShift += delta;
                                continue;
                            }
                        }
                        break;
                    }

                    rowBoxes.Add(boxesInRow);
                    placedArticles.AddRange(rowPlaced);
                    representatives.AddRange(rowReps);
                    rowRepLists.Add(rowReps);
                    foreach (var kv in rowRepIsTerminal)
                        repIsTerminalMap[kv.Key] = kv.Value;
                    foreach (var kv in rowRepGroups)
                    {
                        repToGroupBoxes[kv.Key] = kv.Value;
                        activeStripRepByRowKey[kv.Key.ObjectIdentifier.ToString()] = kv.Key;
                    }
                    rowHasBelowCaptions.Add(MeasuredRowHasAlternatingBelowCaptions(
                        rowReps, rowRepIsTerminal, rowRepGroups, options.AlternateDenseItemNumbers, scale));
                    if (boxesInRow.Count > 0)
                        prevRowActualBottom = boxesInRow.SelectMany(b => b).Min(pt => pt.Y);
                }

                // Draw DIN rails, zone labels, I/O reserve, and wire ducts anchored to real measured GetBoundingBox().
                var drawnDucts = new List<double[]>();
                bool hasIoReserve = false;

                double ductLeftX = ox + 14.0;
                double ductRightX = ox + plateW - 14.0;
                double globalDeviceMaxY = Double.NegativeInfinity;
                double globalDeviceMinY = Double.PositiveInfinity;
                for (int rIdx = 0; rIdx < rowBoxes.Count; rIdx++)
                {
                    for (int bIdx = 0; bIdx < rowBoxes[rIdx].Count; bIdx++)
                    {
                        var bb = rowBoxes[rIdx][bIdx];
                        if (bb == null || bb.Length < 2) continue;
                        double bMinY = bb.Min(pt => pt.Y);
                        double bMaxY = bb.Max(pt => pt.Y);
                        if (bMaxY > globalDeviceMaxY) globalDeviceMaxY = bMaxY;
                        if (bMinY < globalDeviceMinY) globalDeviceMinY = bMinY;
                    }
                }

                // Optional top wire duct above row 0 when strict vertical clearance exists.
                if (options.DuctHeightMm > 0.0 && !Double.IsNegativeInfinity(globalDeviceMaxY))
                {
                    double ductH = options.DuctHeightMm;
                    double minTopDuctBottom = globalDeviceMaxY + 2.6 * scale + 0.5;
                    double maxTopDuctTop = oy + plateH - 2.0;
                    if (maxTopDuctTop - minTopDuctBottom >= ductH)
                    {
                        double topDuctTop = maxTopDuctTop;
                        double topDuctBottom = topDuctTop - ductH;
                        drawnDucts.Add(new[] { ductLeftX, topDuctBottom, ductRightX, topDuctTop });
                    }
                }

                for (int rIdx = 0; rIdx < plan.Rows.Count; rIdx++)
                {
                    var row = plan.Rows[rIdx];
                    var boxesInRow = rowBoxes[rIdx];
                    double railCenterY = oy + row.RailCenterYMm;
                    if (boxesInRow.Count > 0)
                    {
                        double sumY = 0.0;
                        for (int bIdx = 0; bIdx < boxesInRow.Count; bIdx++)
                        {
                            PointD[] boxPts = boxesInRow[bIdx];
                            double minY = boxPts[0].Y;
                            double maxY = boxPts[0].Y;
                            for (int pIdx = 1; pIdx < boxPts.Length; pIdx++)
                            {
                                if (boxPts[pIdx].Y < minY) minY = boxPts[pIdx].Y;
                                if (boxPts[pIdx].Y > maxY) maxY = boxPts[pIdx].Y;
                            }
                            sumY += (minY + maxY) / 2.0;
                        }
                        railCenterY = sumY / boxesInRow.Count;
                    }

                    summary.MeasuredRailCenterYs.Add(railCenterY);
                    if (options.DrawDinRails)
                    {
                        var railLower = new G.Line();
                        railLower.Create(page, new PointD(ductLeftX, railCenterY - 17.5), new PointD(ductRightX, railCenterY - 17.5));
                        railLower.Pen = new G.Pen(7, 0, 1, 0.12, railLower.Pen.LineEndType);
                        var railUpper = new G.Line();
                        railUpper.Create(page, new PointD(ductLeftX, railCenterY + 17.5), new PointD(ductRightX, railCenterY + 17.5));
                        railUpper.Pen = new G.Pen(7, 0, 1, 0.12, railUpper.Pen.LineEndType);
                    }

                    string zoneText = ResolveZoneLabel(options.ZoneLabels, row.RowGroup, row.WrapIndex);
                    if (!String.IsNullOrWhiteSpace(zoneText))
                    {
                        double zoneAnchorPaperX = cabinetX / scale - 3.0;
                        double availZoneW = zoneAnchorPaperX - (frameMetrics.OriginXPaper + 13.0);
                        double estZoneW = EstimatePaperTextWidth(zoneText, 1.6);
                        double zoneFontPaper = (availZoneW > 6.0 && estZoneW > availZoneW)
                            ? Math.Max(1.15, 1.6 * (availZoneW / estZoneW))
                            : 1.6;
                        var label = AddZoneLabel(page, zoneText, new PointD(cabinetX - 3.0 * scale, railCenterY), zoneFontPaper * scale);
                        label.Justification = G.TextBase.JustificationType.MiddleRight;
                    }

                    if (row.HasIoReserve && row.IoReserveWidthMm > 0.0)
                    {
                        double resLeft = boxesInRow.Count > 0
                            ? boxesInRow.SelectMany(b => b).Max(pt => pt.X) + options.DeviceGapMm
                            : ox + row.IoReserveLeftMm;
                        double plateRightLimit = ox + plateW - Math.Min(16.0, options.SideMarginMm);
                        double resWidth = Math.Min(row.IoReserveWidthMm, plateRightLimit - resLeft);
                        if (resWidth >= 20.0)
                        {
                            double resHalfH = Math.Min(
                                Math.Max(40.0, 22.0 + 2.6 * scale),
                                Math.Max(20.0, row.RowHeightMm / 2.0));
                            double reserveBottom = railCenterY - resHalfH;
                            double reserveTop = railCenterY + resHalfH;
                            EplanApiToolkit.DashedRectC(
                                page,
                                new PointD(resLeft, reserveBottom),
                                new PointD(resLeft + resWidth, reserveTop),
                                7,
                                0.14,
                                2.5 * scale,
                                1.5 * scale);
                            const string ioLabelText = "I/O 扩展预留区";
                            double ioAvailModelW = Math.Max(10.0, resWidth - 6.0);
                            double ioEstUnitW = EstimatePaperTextWidth(ioLabelText, 1.0);
                            double ioFontModel = 1.5 * scale;
                            if (ioEstUnitW > 0.0 && ioFontModel * ioEstUnitW > ioAvailModelW)
                                ioFontModel = ioAvailModelW / ioEstUnitW;
                            double dinRailTop = options.DrawDinRails ? (railCenterY + 17.5) : railCenterY;
                            double clearPad = Math.Max(2.0, 0.35 * scale);
                            double upperBandBottom = dinRailTop + clearPad;
                            double upperBandTop = reserveTop - clearPad;
                            double upperBandH = upperBandTop - upperBandBottom;
                            if (upperBandH >= 4.0)
                            {
                                ioFontModel = Math.Min(ioFontModel, upperBandH * 0.58);
                                var ioLabel = AddZoneLabel(
                                    page,
                                    ioLabelText,
                                    new PointD(resLeft + resWidth / 2.0, (upperBandBottom + upperBandTop) / 2.0),
                                    ioFontModel);
                                ioLabel.Justification = G.TextBase.JustificationType.MiddleCenter;
                            }
                            else
                            {
                                ioFontModel = Math.Min(ioFontModel, resHalfH * 0.55);
                                double ioTopPad = Math.Min(6.0, resHalfH * 0.25);
                                var ioLabel = AddZoneLabel(
                                    page,
                                    ioLabelText,
                                    new PointD(resLeft + 3.0, reserveTop - ioTopPad),
                                    ioFontModel);
                                ioLabel.Justification = G.TextBase.JustificationType.TopLeft;
                            }
                            hasIoReserve = true;
                        }
                    }

                    if (rIdx == 0 || options.DuctHeightMm <= 0.0) continue;

                    var upperBoxes = rowBoxes[rIdx - 1];
                    double upperBottom = upperBoxes.Count > 0
                        ? upperBoxes.SelectMany(b => b).Min(pt => pt.Y)
                        : oy + plan.Rows[rIdx - 1].BottomYMm;
                    double lowerTop = boxesInRow.Count > 0
                        ? boxesInRow.SelectMany(b => b).Max(pt => pt.Y)
                        : oy + row.TopYMm;

                    double channel = upperBottom - lowerTop;
                    double ductH = options.DuctHeightMm;
                    if (channel > ductH + 0.1)
                    {
                        // Strictly clear both the upward 20450 caption above the lower row
                        // and any alternating downward 20450 caption below the upper row.
                        bool upperHasBelow = rowHasBelowCaptions[rIdx - 1];
                        double lowerCaptionReserve = 2.8 * scale;
                        double upperCaptionReserve = upperHasBelow ? 3.2 * scale : 1.2 * scale;
                        double ductBottom;
                        if (channel >= ductH + upperCaptionReserve + lowerCaptionReserve)
                        {
                            double topBound = upperBottom - upperCaptionReserve - ductH;
                            double botBound = lowerTop + lowerCaptionReserve;
                            ductBottom = (botBound + topBound) / 2.0;
                        }
                        else if (upperHasBelow)
                        {
                            double freeSlack = channel - ductH;
                            double desiredTopGap = freeSlack * (upperCaptionReserve / (upperCaptionReserve + lowerCaptionReserve));
                            ductBottom = upperBottom - desiredTopGap - ductH;
                        }
                        else if (channel >= ductH + lowerCaptionReserve + 1.0)
                        {
                            double topBound = upperBottom - ductH;
                            double botBound = lowerTop + lowerCaptionReserve;
                            ductBottom = (botBound + topBound) / 2.0;
                        }
                        else
                        {
                            double freeSlack = channel - ductH;
                            double desiredBottom = lowerTop + Math.Min(lowerCaptionReserve, Math.Max(0.25, freeSlack - 0.5));
                            ductBottom = Math.Min(desiredBottom, upperBottom - ductH - Math.Min(0.5, freeSlack * 0.25));
                        }
                        double ductTop = ductBottom + ductH;
                        drawnDucts.Add(new[] { ductLeftX, ductBottom, ductRightX, ductTop });
                    }
                }

                // Optional bottom wire duct below the last row when strict vertical clearance exists.
                if (options.DuctHeightMm > 0.0 && !Double.IsPositiveInfinity(globalDeviceMinY))
                {
                    double ductH = options.DuctHeightMm;
                    double minBotDuctBottom = oy + 2.0;
                    bool lastRowHasBelow = rowHasBelowCaptions.Count > 0 &&
                        rowHasBelowCaptions[rowHasBelowCaptions.Count - 1];
                    double maxBotDuctTop = globalDeviceMinY - (lastRowHasBelow ? 3.4 * scale : 2.6 * scale) - 0.5;
                    if (maxBotDuctTop - minBotDuctBottom >= ductH)
                    {
                        double botDuctBottom = minBotDuctBottom;
                        double botDuctTop = botDuctBottom + ductH;
                        drawnDucts.Add(new[] { ductLeftX, botDuctBottom, ductRightX, botDuctTop });
                    }
                }

                // Render all horizontal wire ducts, optional R05 bottom-left to top-right diagonals,
                // and centered DuctSpecLabel in the topmost and bottommost wire ducts.
                string ductLabelText = String.IsNullOrWhiteSpace(options.DuctSpecLabel)
                    ? null
                    : options.DuctSpecLabel.Trim();
                for (int d = 0; d < drawnDucts.Count; d++)
                {
                    var duct = drawnDucts[d];
                    double ductCenterY = (duct[1] + duct[3]) / 2.0;
                    AddWireDuct(
                        page,
                        new PointD(duct[0], duct[1]),
                        new PointD(duct[2], duct[3]),
                        null);
                    if (options.DrawR05DuctDiagonals)
                    {
                        var diag = new G.Line();
                        diag.Create(page, new PointD(duct[0], duct[1]), new PointD(duct[2], duct[3]));
                        diag.Pen = new G.Pen(7, 0, 1, 0.09, diag.Pen.LineEndType);
                    }
                    if (ductLabelText != null && (d == 0 || d == drawnDucts.Count - 1))
                    {
                        double ductHActual = Math.Abs(duct[3] - duct[1]);
                        double ductFontHeight = Math.Min(1.25 * scale, ductHActual * 0.62);
                        var specLbl = AddZoneLabel(
                            page,
                            ductLabelText,
                            new PointD((duct[0] + duct[2]) / 2.0, ductCenterY),
                            ductFontHeight);
                        specLbl.Justification = G.TextBase.JustificationType.MiddleCenter;
                    }
                    summary.MeasuredDuctCenterYs.Add(ductCenterY);
                }

                // Audit real measured bounding-box intersections between all drawn ducts and all placed devices.
                int measuredIntersections = 0;
                for (int d = 0; d < drawnDucts.Count; d++)
                {
                    var duct = drawnDucts[d];
                    for (int a = 0; a < placedArticles.Count; a++)
                    {
                        var bb = placedArticles[a].GetBoundingBox();
                        if (bb == null || bb.Length < 2) continue;
                        double l = bb.Min(pt => pt.X), r = bb.Max(pt => pt.X);
                        double b = bb.Min(pt => pt.Y), t = bb.Max(pt => pt.Y);
                        if (duct[2] > l + GeometryEps && duct[0] < r - GeometryEps &&
                            duct[3] > b + GeometryEps && duct[1] < t - GeometryEps)
                        {
                            measuredIntersections++;
                        }
                    }
                }

                // Assign native 1..N item numbers and place 1.45 mm caption (20450) on each representative.
                if (representatives.Count > 0)
                {
                    EplanApiToolkit.NumberPanelRows(plate, representatives, 4.0);
                    FormatPanelCaptions(
                        placedArticles,
                        representatives,
                        rowRepLists,
                        repIsTerminalMap,
                        repToGroupBoxes,
                        scale,
                        options.AlternateDenseItemNumbers);
                }

                // Embed right-side STANDARD_PANEL_4COL legend and align strictly within >= 13.0 mm sheet margins (>= 9.19 mm PDF).
                if (representatives.Count > 0 && !String.IsNullOrWhiteSpace(options.LegendForm))
                {
                    double legendXModel = Math.Max(
                        fit.LegendX + frameMetrics.OriginXPaper * scale,
                        cabinetX + shellW + 4.0 * scale);
                    double legendTopPaper = Math.Min(frameTopPaper - 23.0, (cabinetY + shellH) / scale - 10.0);
                    double neededBottom = legendTopPaper - (18.0 + 4.0 * representatives.Count);
                    if (neededBottom < safeBottomPaper)
                    {
                        legendTopPaper = Math.Min(
                            frameTopPaper - 23.0,
                            safeBottomPaper + 18.0 + 4.0 * representatives.Count);
                    }
                    var beforeLegendIds = new HashSet<string>(
                        page.AllFirstLevelPlacements.Select(item => item.ObjectIdentifier.ToString()),
                        StringComparer.Ordinal);
                    EplanApiToolkit.EmbedPanelLegend(
                        page.Project,
                        page,
                        plate,
                        options.LegendForm,
                        new PointD(legendXModel, legendTopPaper * scale));

                    if (frameMetrics.HasVerifiedBounds && page.GridSize > 0.0)
                    {
                        double minYModel = safeBottomPaper * scale;
                        double maxXModel = (frameMetrics.OriginXPaper + frameMetrics.WidthPaper - 13.0) * scale;
                        double maxYModel = (frameTopPaper - 13.0) * scale;
                        bool overflowsFrame = false;
                        foreach (var addedLegend in page.AllFirstLevelPlacements
                            .Where(item => item != null && item.IsValid && !beforeLegendIds.Contains(item.ObjectIdentifier.ToString())))
                        {
                            var bb = addedLegend.GetBoundingBox();
                            if (bb == null || bb.Length < 2) continue;
                            if (bb.Any(pt => pt.Y < minYModel || pt.X > maxXModel || pt.Y > maxYModel))
                            {
                                overflowsFrame = true;
                                break;
                            }
                        }
                        if (overflowsFrame)
                        {
                            try { EplanStandardGenerators.FitEmbeddedPanelLegends(page, plate.Name); }
                            catch (ArgumentException) { }
                        }
                    }

                    ClampEmbeddedLegendToMargins(
                        page,
                        beforeLegendIds,
                        cabinetX + shellW + 2.0 * scale,
                        (frameMetrics.OriginXPaper + frameMetrics.WidthPaper - 13.0) * scale,
                        safeBottomPaper * scale,
                        (frameTopPaper - 13.0) * scale);
                }

                summary.PlacedCount = placedArticles.Count;
                summary.LegendRowCount = representatives.Count;
                summary.RowCount = plan.Rows.Count;
                summary.WireDuctCount = drawnDucts.Count;
                summary.DuctDeviceIntersections = measuredIntersections;
                summary.HasIoReserve = hasIoReserve;
                for (int i = 0; i < placedArticles.Count; i++) summary.PlacedArticles.Add(placedArticles[i]);
                for (int i = 0; i < representatives.Count; i++) summary.LegendRepresentatives.Add(representatives[i]);
                foreach (string part in fallbackParts.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                    summary.FallbackVectorParts.Add(part);

                return summary;
            }

            internal static bool[] ComputeAlternatingCaptionBelowFlags(
                double[] centerXs,
                double[] widths,
                bool[] isTerminals,
                bool alternateDense,
                double scale = 6.0)
            {
                int n = centerXs == null ? 0 : centerXs.Length;
                var below = new bool[n];
                if (!alternateDense || n < 2 || widths == null || isTerminals == null ||
                    widths.Length < n || isTerminals.Length < n)
                {
                    return below;
                }

                double effScale = scale > 0.0 ? scale : 6.0;
                int runPos = 0;
                for (int i = 0; i < n; i++)
                {
                    if (isTerminals[i])
                    {
                        runPos = 0;
                        continue;
                    }
                    double wPaper = widths[i] / effScale;
                    bool isNarrow = wPaper <= 4.5 + GeometryEps;
                    bool prevNonTerm = i > 0 && !isTerminals[i - 1];
                    double dxPaper = prevNonTerm
                        ? Math.Abs(centerXs[i] - centerXs[i - 1]) / effScale
                        : Double.PositiveInfinity;
                    bool prevNarrow = prevNonTerm && (widths[i - 1] / effScale <= 4.5 + GeometryEps);
                    bool tightPitch = prevNonTerm && dxPaper < 5.5 - GeometryEps;
                    bool narrowPairClose = isNarrow && prevNarrow && dxPaper < 6.5 - GeometryEps;
                    if (tightPitch || narrowPairClose)
                    {
                        runPos++;
                        below[i] = (runPos % 2) == 1;
                    }
                    else
                    {
                        runPos = 0;
                    }
                }
                return below;
            }

            private static void FormatPanelCaptions(
                List<Function> placedArticles,
                List<Function> representatives,
                List<List<Function>> rowRepLists,
                Dictionary<Function, bool> repIsTerminalMap,
                Dictionary<Function, List<PointD[]>> repToGroupBoxes,
                int scale,
                bool alternateDense)
            {
                var repSet = new HashSet<Function>(representatives);
                var repBelowMap = new Dictionary<Function, bool>();

                if (alternateDense && rowRepLists != null)
                {
                    for (int r = 0; r < rowRepLists.Count; r++)
                    {
                        var rowReps = rowRepLists[r];
                        if (rowReps == null || rowReps.Count < 2) continue;
                        var measured = new List<Tuple<Function, double, double, bool>>(rowReps.Count);
                        for (int k = 0; k < rowReps.Count; k++)
                        {
                            var rep = rowReps[k];
                            List<PointD[]> boxes;
                            var pts = repToGroupBoxes.TryGetValue(rep, out boxes)
                                ? boxes.SelectMany(b => b).ToArray()
                                : rep.GetBoundingBox();
                            double minX = pts.Min(pt => pt.X);
                            double maxX = pts.Max(pt => pt.X);
                            bool isTerm;
                            if (!repIsTerminalMap.TryGetValue(rep, out isTerm))
                                isTerm = rep is Terminal;
                            measured.Add(Tuple.Create(rep, (minX + maxX) / 2.0, maxX - minX, isTerm));
                        }
                        measured.Sort((a, b) => a.Item2.CompareTo(b.Item2));
                        int count = measured.Count;
                        var centerXs = new double[count];
                        var widths = new double[count];
                        var isTerms = new bool[count];
                        for (int k = 0; k < count; k++)
                        {
                            centerXs[k] = measured[k].Item2;
                            widths[k] = measured[k].Item3;
                            isTerms[k] = measured[k].Item4;
                        }
                        var flags = ComputeAlternatingCaptionBelowFlags(centerXs, widths, isTerms, true, scale);
                        for (int k = 0; k < count; k++)
                            repBelowMap[measured[k].Item1] = flags[k];
                    }
                }

                for (int i = 0; i < placedArticles.Count; i++)
                {
                    var ap = placedArticles[i];
                    ap.SwitchLocalPropertyPlacements(true);
                    var existing = ap.PropertyPlacements.ToArray();
                    for (int k = 0; k < existing.Length; k++)
                    {
                        if (!existing[k].IsValid) continue;
                        existing[k].LockObject();
                        existing[k].IsDocked = false;
                        existing[k].Remove();
                    }

                    if (!repSet.Contains(ap))
                    {
                        ap.Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID = "";
                        continue;
                    }

                    List<PointD[]> boxes;
                    var points = repToGroupBoxes.TryGetValue(ap, out boxes)
                        ? boxes.SelectMany(b => b).ToArray()
                        : ap.GetBoundingBox();
                    double centerX = (points.Min(pt => pt.X) + points.Max(pt => pt.X)) / 2.0;
                    double topY = points.Max(pt => pt.Y);
                    double botY = points.Min(pt => pt.Y);
                    bool placeBelow;
                    if (!repBelowMap.TryGetValue(ap, out placeBelow))
                        placeBelow = false;

                    var caption = new G.PropertyPlacement();
                    caption.Create(ap, Properties.Function.FUNC_ARTICLEPLACEMENT_CAPTIONID);
                    caption.IsDocked = false;
                    caption.IsVisible = true;
                    caption.Rotation = 0.0;
                    caption.Height = CaptionHeightMm;
                    if (placeBelow)
                    {
                        caption.Justification = G.TextBase.JustificationType.TopCenter;
                        caption.Location = new PointD(
                            centerX - ap.Location.X,
                            botY - 0.7 * scale - ap.Location.Y);
                    }
                    else
                    {
                        caption.Justification = G.TextBase.JustificationType.BottomCenter;
                        caption.Location = new PointD(
                            centerX - ap.Location.X,
                            topY + 0.6 * scale - ap.Location.Y);
                    }
                }
            }

            private static double EstimatePaperTextWidth(string text, double heightPaper)
            {
                if (String.IsNullOrEmpty(text)) return 0.0;
                double w = 0.0;
                for (int i = 0; i < text.Length; i++)
                    w += text[i] > 127 ? heightPaper * 1.25 : heightPaper * 0.72;
                return w;
            }

            private static void ClampEmbeddedLegendToMargins(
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
        }
    }
}
