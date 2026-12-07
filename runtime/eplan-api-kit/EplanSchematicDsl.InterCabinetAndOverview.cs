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
    #region PureOfflineLogic
    /// <summary>Category of an inter-cabinet feeder link.</summary>
    public enum InterCabinetFeedKind
    {
        Power,
        Control,
        Network
    }

    /// <summary>Declarative specification for one atomic source-cabinet to target-cabinet feeder pair.</summary>
    public sealed class InterCabinetFeedSpec
    {
        public InterCabinetFeedSpec()
        {
            Kind = InterCabinetFeedKind.Power;
        }

        public string FeedId { get; set; }
        public InterCabinetFeedKind Kind { get; set; }
        public string SourcePlant { get; set; }
        public string SourceCabinet { get; set; }
        public string TargetPlant { get; set; }
        public string TargetCabinet { get; set; }
        public string SourcePageCounter { get; set; }
        public string SourcePageTitle { get; set; }
        public string TargetPageCounter { get; set; }
        public string TargetPageTitle { get; set; }
        public string SourceBreakerTag { get; set; }
        public string SourceBreakerPart { get; set; }
        public string SourceStripTag { get; set; }
        public string CableTag { get; set; }
        public string CableType { get; set; }
        public string CableLength { get; set; }
        public string CablePart { get; set; }
        public string TargetBreakerTag { get; set; }
        public string TargetBreakerPart { get; set; }
        public string Description { get; set; }
        public string[] Conductors { get; set; }
        public string[] CoreIds { get; set; }
        public string[] SourceIncomingNets { get; set; }
        public string[] TargetBusNets { get; set; }
        public string[] SourceTerminals { get; set; }
        public string NetworkPrefix { get; set; }
        public int ProtectedPoles { get; set; }
        public string FeedTerminalPart { get; set; }
        public string NeutralTerminalPart { get; set; }
        public string EarthTerminalPart { get; set; }
        public bool TargetBusStarSource { get; set; }
    }

    /// <summary>Pure-CLR batch configuration for planning inter-cabinet feeder pairs.</summary>
    public class InterCabinetFeedBatchSpec
    {
        public InterCabinetFeedBatchSpec()
        {
            DefaultFrame = "STANDARD_IEC_A4_LANDSCAPE";
            SourcePageCounter = "12";
            SourcePageTitle = "跨柜出线馈电";
            GridMm = 4.0;
            AreaLeft = 32.0;
            AreaRight = 400.0;
            AreaBottom = 44.0;
            AreaTop = 268.0;
            Feeds = new InterCabinetFeedSpec[0];
        }

        public string DefaultPlant { get; set; }
        public string DefaultSourceCabinet { get; set; }
        public string DefaultFrame { get; set; }
        public string SourcePageCounter { get; set; }
        public string SourcePageTitle { get; set; }
        public double GridMm { get; set; }
        public double AreaLeft { get; set; }
        public double AreaRight { get; set; }
        public double AreaBottom { get; set; }
        public double AreaTop { get; set; }
        public InterCabinetFeedSpec[] Feeds { get; set; }
    }

    /// <summary>Single planned conductor inside an inter-cabinet feeder pair. Both ends share SharedInterruptionNet.</summary>
    public sealed class InterCabinetPlannedSignal
    {
        public int Index { get; set; }
        public string Conductor { get; set; }
        public string CoreId { get; set; }
        public string TerminalNumber { get; set; }
        public string SourceUpstreamNet { get; set; }
        public string SharedInterruptionNet { get; set; }
        public string TargetDownstreamNet { get; set; }
        public bool IsProtectiveEarth { get; set; }
        public bool IsNeutral { get; set; }
        public bool RoutedThroughBreaker { get; set; }
    }

    /// <summary>Resolved source/target pairing plan for one inter-cabinet feeder.</summary>
    public sealed class InterCabinetPlannedPair
    {
        public InterCabinetPlannedPair()
        {
            Signals = new InterCabinetPlannedSignal[0];
        }

        public string FeedId { get; set; }
        public InterCabinetFeedKind Kind { get; set; }
        public string SourcePlant { get; set; }
        public string SourceCabinet { get; set; }
        public string TargetPlant { get; set; }
        public string TargetCabinet { get; set; }
        public string SourcePageCounter { get; set; }
        public string SourcePageTitle { get; set; }
        public string TargetPageCounter { get; set; }
        public string TargetPageTitle { get; set; }
        public string SourceBreakerFullTag { get; set; }
        public string SourceBreakerPart { get; set; }
        public string SourceStripFullTag { get; set; }
        public string CableFullTag { get; set; }
        public string CableType { get; set; }
        public string CableLength { get; set; }
        public string CablePart { get; set; }
        public string TargetBreakerFullTag { get; set; }
        public string TargetBreakerPart { get; set; }
        public string Description { get; set; }
        public string FeedTerminalPart { get; set; }
        public string NeutralTerminalPart { get; set; }
        public string EarthTerminalPart { get; set; }
        public int ProtectedPoles { get; set; }
        public bool TargetBusStarSource { get; set; }
        public InterCabinetPlannedSignal[] Signals { get; set; }
    }

    /// <summary>Single row in the machine-wide Ethernet / PROFINET IP address schedule.</summary>
    public sealed class NetworkIpEntry
    {
        public string DeviceTag { get; set; }
        public string Location { get; set; }
        public string DeviceName { get; set; }
        public string ModelOrPart { get; set; }
        public string InterfaceName { get; set; }
        public string IpAddress { get; set; }
        public string SubnetMaskOrPrefix { get; set; }
        public string Protocol { get; set; }
        public string DetailPage { get; set; }
        public string Remark { get; set; }
        public bool IsExternal { get; set; }
    }

    /// <summary>One paginated slice of the sorted IP address table.</summary>
    public sealed class IpTablePageSlice
    {
        public IpTablePageSlice()
        {
            Rows = new List<NetworkIpEntry>();
        }

        public int PageIndex { get; set; }
        public string PageCounter { get; set; }
        public IList<NetworkIpEntry> Rows { get; private set; }
    }

    /// <summary>Sorted, deduplicated, and paginated plan for the full IP address schedule.</summary>
    public sealed class IpTablePlan
    {
        public IpTablePlan()
        {
            SortedEntries = new List<NetworkIpEntry>();
            Pages = new List<IpTablePageSlice>();
            DuplicateIps = new List<string>();
        }

        public IList<NetworkIpEntry> SortedEntries { get; private set; }
        public IList<IpTablePageSlice> Pages { get; private set; }
        public IList<string> DuplicateIps { get; private set; }
    }

    /// <summary>2D coordinate used in pure-CLR routing overview specifications.</summary>
    public struct RoutingPoint
    {
        public double X;
        public double Y;

        public RoutingPoint(double x, double y)
        {
            X = x;
            Y = y;
        }
    }

    /// <summary>Declarative equipment mechanical outline on the /2 system routing overview page.</summary>
    public sealed class RoutingEquipmentOutline
    {
        public RoutingEquipmentOutline()
        {
            ColorId = 0;
            LineWidthMm = 0.24;
            IncludeInLegend = true;
        }

        public string SymbolCode { get; set; }
        public string Name { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool Dashed { get; set; }
        public short ColorId { get; set; }
        public double LineWidthMm { get; set; }
        public bool IncludeInLegend { get; set; }
    }

    /// <summary>Declarative electrical cabinet or field junction box on the /2 routing overview page.</summary>
    public sealed class RoutingCabinetBox
    {
        public RoutingCabinetBox()
        {
            ColorId = 134;
            LineWidthMm = 0.28;
            IncludeInLegend = true;
        }

        public string SymbolCode { get; set; }
        public string Name { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool IsFieldBox { get; set; }
        public short ColorId { get; set; }
        public double LineWidthMm { get; set; }
        public bool IncludeInLegend { get; set; }
    }

    /// <summary>Cable route category on the /2 routing overview page.</summary>
    public enum RoutingPathKind
    {
        Power,
        ControlOrFiber
    }

    /// <summary>Declarative power or weak-current/fiber cable route with waypoints and optional segment lengths.</summary>
    public sealed class RoutingPathSpec
    {
        public RoutingPathSpec()
        {
            Kind = RoutingPathKind.Power;
            RequireOrthogonal = true;
            ShowNodes = true;
            ShowLengthLabels = true;
            DashMm = 2.5;
            GapMm = 1.5;
            Waypoints = new RoutingPoint[0];
        }

        public RoutingPathKind Kind { get; set; }
        public string Label { get; set; }
        public RoutingPoint[] Waypoints { get; set; }
        public double[] SegmentLengthsMeters { get; set; }
        public bool RequireOrthogonal { get; set; }
        public bool ShowNodes { get; set; }
        public bool ShowLengthLabels { get; set; }
        public short ColorId { get; set; }
        public double LineWidthMm { get; set; }
        public double DashMm { get; set; }
        public double GapMm { get; set; }
    }

    /// <summary>Visual swatch kind rendered in the first column of the /2 legend table.</summary>
    public enum RoutingLegendLineKind
    {
        None,
        PowerLine,
        ControlDashedLine,
        CabinetBox,
        FieldBox,
        EquipmentBox
    }

    /// <summary>One row in the /2 standard "符号 | 名称" legend box.</summary>
    public sealed class RoutingLegendRow
    {
        public RoutingLegendRow()
        {
            LineKind = RoutingLegendLineKind.None;
        }

        public string Symbol { get; set; }
        public string Name { get; set; }
        public RoutingLegendLineKind LineKind { get; set; }
    }

    /// <summary>Pure-CLR declarative specification for the /2 equipment and routing overview page.</summary>
    public class RoutingOverviewSpec
    {
        public RoutingOverviewSpec()
        {
            PageCounter = "2";
            PageTitle = "设备布局与动力/弱电走线总览";
            Frame = "STANDARD_IEC_A4_LANDSCAPE";
            LegendOriginX = 310.0;
            LegendTopY = 258.0;
            LegendCol1WidthMm = 26.0;
            LegendCol2WidthMm = 60.0;
            LegendRowHeightMm = 6.2;
            LegendCol1Header = "符号";
            LegendCol2Header = "名称";
            AutoAppendRouteLegend = true;
            EquipmentOutlines = new RoutingEquipmentOutline[0];
            Cabinets = new RoutingCabinetBox[0];
            Routes = new RoutingPathSpec[0];
            LegendRows = new RoutingLegendRow[0];
            Notes = new string[0];
        }

        public string Plant { get; set; }
        public string Cabinet { get; set; }
        public string PageCounter { get; set; }
        public string PageTitle { get; set; }
        public string Frame { get; set; }
        public RoutingEquipmentOutline[] EquipmentOutlines { get; set; }
        public RoutingCabinetBox[] Cabinets { get; set; }
        public RoutingPathSpec[] Routes { get; set; }
        public RoutingLegendRow[] LegendRows { get; set; }
        public double LegendOriginX { get; set; }
        public double LegendTopY { get; set; }
        public double LegendCol1WidthMm { get; set; }
        public double LegendCol2WidthMm { get; set; }
        public double LegendRowHeightMm { get; set; }
        public string LegendCol1Header { get; set; }
        public string LegendCol2Header { get; set; }
        public bool AutoAppendRouteLegend { get; set; }
        public string[] Notes { get; set; }
    }

    /// <summary>Computed orthogonal segment and its label anchor for the /2 routing overview.</summary>
    public sealed class RoutingPlannedSegment
    {
        public RoutingPathKind Kind { get; set; }
        public RoutingPoint Start { get; set; }
        public RoutingPoint End { get; set; }
        public short ColorId { get; set; }
        public double LineWidthMm { get; set; }
        public double DashMm { get; set; }
        public double GapMm { get; set; }
        public double? DeclaredLengthMeters { get; set; }
        public string LabelText { get; set; }
        public RoutingPoint LabelAnchor { get; set; }
        public bool Horizontal { get; set; }
    }

    /// <summary>Validated and precomputed geometry plan for the /2 routing overview page.</summary>
    public sealed class RoutingOverviewPlan
    {
        public RoutingOverviewPlan()
        {
            Segments = new List<RoutingPlannedSegment>();
            PowerNodes = new List<RoutingPoint>();
            LegendRows = new List<RoutingLegendRow>();
        }

        public IList<RoutingPlannedSegment> Segments { get; private set; }
        public IList<RoutingPoint> PowerNodes { get; private set; }
        public IList<RoutingLegendRow> LegendRows { get; private set; }
        public int PowerSegmentCount { get; set; }
        public int ControlSegmentCount { get; set; }
        public double TotalPowerLengthMeters { get; set; }
        public double TotalControlLengthMeters { get; set; }
    }

    public static partial class EplanSchematicDsl
    {
        private static readonly Regex InterCabinetTokenCleanRegex = new Regex(
            @"[^A-Za-z0-9_]+", RegexOptions.CultureInvariant);
        private static readonly Regex InterCabinetEarthRegex = new Regex(
            @"^(?:[A-Z0-9_]*[_.-])?(?:PEN|PE[0-9]*|FG|FE|GND_PE)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex InterCabinetNeutralRegex = new Regex(
            @"^(?:[A-Z0-9_]*[_.-])?N[0-9]*$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex InterCabinetZeroDcRegex = new Regex(
            @"^(?:[A-Z0-9_]*[_.-])?(?:0V[0-9]*|M|-V|GND|COM)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex LocationTokenRegex = new Regex(
            @"\+(?<loc>[^+\-:/=\s]+)", RegexOptions.CultureInvariant);

        private static string SanitizeInterCabinetToken(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return "";
            string token = InterCabinetTokenCleanRegex.Replace(raw.Trim(), "_").Trim('_');
            return token.ToUpperInvariant();
        }

        private static string FormatFullCabinetTag(string plant, string cabinet, string tag)
        {
            string trimmed = (tag ?? "").Trim();
            if (trimmed.StartsWith("=", StringComparison.Ordinal))
                return trimmed;
            if (trimmed.StartsWith("+", StringComparison.Ordinal))
                return "=" + plant + trimmed;
            return "=" + plant + "+" + cabinet + "-" + trimmed.TrimStart('-');
        }

        private static string[] DefaultConductorsForKind(InterCabinetFeedKind kind)
        {
            switch (kind)
            {
                case InterCabinetFeedKind.Power: return new[] { "L1", "L2", "L3", "N", "PE" };
                case InterCabinetFeedKind.Control: return new[] { "24V", "0V" };
                case InterCabinetFeedKind.Network: return new[] { "ETH" };
                default: throw new ArgumentOutOfRangeException("kind");
            }
        }

        private static string DefaultCoreForConductor(InterCabinetFeedKind kind, string conductor, int index)
        {
            if (kind == InterCabinetFeedKind.Network)
                return "ETH";
            if (InterCabinetEarthRegex.IsMatch(conductor))
                return "GNYE";
            if (InterCabinetNeutralRegex.IsMatch(conductor))
                return "BU";
            string upper = conductor.Trim().ToUpperInvariant();
            if (upper == "L1" || upper.EndsWith("L1", StringComparison.Ordinal)) return "BN";
            if (upper == "L2" || upper.EndsWith("L2", StringComparison.Ordinal)) return "BK";
            if (upper == "L3" || upper.EndsWith("L3", StringComparison.Ordinal)) return "GY";
            return (index + 1).ToString(CultureInfo.InvariantCulture);
        }

        private static string DefaultCableTypeForKind(InterCabinetFeedKind kind, int wireCount)
        {
            switch (kind)
            {
                case InterCabinetFeedKind.Power:
                    return wireCount.ToString(CultureInfo.InvariantCulture) + "G6";
                case InterCabinetFeedKind.Control:
                    return wireCount.ToString(CultureInfo.InvariantCulture) + "x1.5";
                case InterCabinetFeedKind.Network:
                    return "IE TP Cat 6A";
                default:
                    return wireCount.ToString(CultureInfo.InvariantCulture) + "x1.5";
            }
        }

        /// <summary>
        /// Pure offline planner for atomic inter-cabinet feeder pairs.
        /// Guarantees 100% identical interruption signal names between source outgoing arrows and target incoming arrows,
        /// protects only non-PE conductors through breakers, and rejects duplicate shared net collisions or self-loops.
        /// </summary>
        public static IList<InterCabinetPlannedPair> PlanInterCabinetFeederPairs(InterCabinetFeedBatchSpec config)
        {
            if (config == null)
                throw new ArgumentNullException("config");
            if (config.Feeds == null || config.Feeds.Length == 0)
                throw new ArgumentException("Supply at least one inter-cabinet feeder specification.", "config");
            if (!(config.GridMm > 0) || Double.IsNaN(config.GridMm) || Double.IsInfinity(config.GridMm))
                throw new ArgumentOutOfRangeException("config", "GridMm must be positive and finite.");

            var planned = new List<InterCabinetPlannedPair>();
            var usedFeedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedSharedNets = new HashSet<string>(StringComparer.Ordinal);
            var usedCables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int index = 0; index < config.Feeds.Length; index++)
            {
                var spec = config.Feeds[index];
                if (spec == null)
                    throw new ArgumentException("Inter-cabinet feed entry cannot be null at index " +
                        index.ToString(CultureInfo.InvariantCulture) + ".");

                string feedId = String.IsNullOrWhiteSpace(spec.FeedId)
                    ? "FEED" + (index + 1).ToString("00", CultureInfo.InvariantCulture)
                    : spec.FeedId.Trim();
                if (!usedFeedIds.Add(feedId))
                    throw new ArgumentException("Duplicate FeedId in inter-cabinet batch: " + feedId);

                string srcPlant = (String.IsNullOrWhiteSpace(spec.SourcePlant) ? config.DefaultPlant : spec.SourcePlant ?? "").Trim().TrimStart('=');
                string dstPlant = (String.IsNullOrWhiteSpace(spec.TargetPlant) ? srcPlant : spec.TargetPlant ?? "").Trim().TrimStart('=');
                string srcCab = (String.IsNullOrWhiteSpace(spec.SourceCabinet) ? config.DefaultSourceCabinet : spec.SourceCabinet ?? "").Trim().TrimStart('+');
                string dstCab = (spec.TargetCabinet ?? "").Trim().TrimStart('+');

                if (srcPlant.Length == 0 || dstPlant.Length == 0 || srcCab.Length == 0 || dstCab.Length == 0)
                    throw new ArgumentException("Supply non-empty plant and source/target cabinet identifiers for feed " + feedId + ".");
                if (String.Equals(srcPlant, dstPlant, StringComparison.OrdinalIgnoreCase) &&
                    String.Equals(srcCab, dstCab, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Source and target cabinet must differ for inter-cabinet feed " + feedId + ".");

                string srcPage = String.IsNullOrWhiteSpace(spec.SourcePageCounter) ? config.SourcePageCounter : spec.SourcePageCounter.Trim();
                string dstPage = String.IsNullOrWhiteSpace(spec.TargetPageCounter) ? "10" : spec.TargetPageCounter.Trim();
                if (String.IsNullOrWhiteSpace(srcPage) || String.IsNullOrWhiteSpace(dstPage))
                    throw new ArgumentException("Supply valid source and target page counters for feed " + feedId + ".");

                string[] conductors = (spec.Conductors == null || spec.Conductors.Length == 0)
                    ? DefaultConductorsForKind(spec.Kind)
                    : spec.Conductors.Select(c => (c ?? "").Trim()).ToArray();
                if (conductors.Any(String.IsNullOrWhiteSpace) ||
                    conductors.Distinct(StringComparer.OrdinalIgnoreCase).Count() != conductors.Length)
                    throw new ArgumentException("Conductors must be non-empty and distinct for feed " + feedId + ".");

                if (spec.CoreIds != null && spec.CoreIds.Length != conductors.Length)
                    throw new ArgumentException("CoreIds length must match Conductors length for feed " + feedId + ".");
                if (spec.SourceIncomingNets != null && spec.SourceIncomingNets.Length != conductors.Length)
                    throw new ArgumentException("SourceIncomingNets length must match Conductors length for feed " + feedId + ".");
                if (spec.TargetBusNets != null && spec.TargetBusNets.Length != conductors.Length)
                    throw new ArgumentException("TargetBusNets length must match Conductors length for feed " + feedId + ".");
                if (spec.SourceTerminals != null && spec.SourceTerminals.Length != conductors.Length)
                    throw new ArgumentException("SourceTerminals length must match Conductors length for feed " + feedId + ".");

                int protectedPoles = ResolveProtectedPoles(spec, conductors);
                if (protectedPoles < 0 || protectedPoles > 3)
                    throw new ArgumentOutOfRangeException("ProtectedPoles", "ProtectedPoles must be between 0 and 3.");

                string prefix = String.IsNullOrWhiteSpace(spec.NetworkPrefix)
                    ? SanitizeInterCabinetToken(srcCab) + "_TO_" + SanitizeInterCabinetToken(dstCab) + "_" + SanitizeInterCabinetToken(feedId)
                    : SanitizeInterCabinetToken(spec.NetworkPrefix);
                if (prefix.Length == 0)
                    throw new ArgumentException("Unable to build a valid shared interruption prefix for feed " + feedId + ".");

                string srcBreakerLocal = String.IsNullOrWhiteSpace(spec.SourceBreakerTag)
                    ? srcPage + "QF" + (index + 1).ToString(CultureInfo.InvariantCulture)
                    : spec.SourceBreakerTag;
                string srcStripLocal = String.IsNullOrWhiteSpace(spec.SourceStripTag)
                    ? srcPage + "XT" + (index + 1).ToString(CultureInfo.InvariantCulture)
                    : spec.SourceStripTag;
                string cableLocal = String.IsNullOrWhiteSpace(spec.CableTag)
                    ? srcPage + "W" + (index + 1).ToString(CultureInfo.InvariantCulture)
                    : spec.CableTag;
                string dstBreakerLocal = String.IsNullOrWhiteSpace(spec.TargetBreakerTag)
                    ? dstPage + "QF1"
                    : spec.TargetBreakerTag;

                string cableFull = FormatFullCabinetTag(srcPlant, srcCab, cableLocal);
                if (!usedCables.Add(cableFull))
                    throw new ArgumentException("Duplicate cable tag in inter-cabinet batch: " + cableFull);

                var signals = new InterCabinetPlannedSignal[conductors.Length];
                int assignedBreakerPoles = 0;
                for (int c = 0; c < conductors.Length; c++)
                {
                    string cond = conductors[c];
                    bool isPe = InterCabinetEarthRegex.IsMatch(cond);
                    bool isN = !isPe && InterCabinetNeutralRegex.IsMatch(cond);
                    bool isZeroDc = !isPe && !isN && spec.Kind == InterCabinetFeedKind.Control && InterCabinetZeroDcRegex.IsMatch(cond);

                    bool throughBreaker = false;
                    if (protectedPoles > 0 && assignedBreakerPoles < protectedPoles && !isPe)
                    {
                        bool bypassNeutral = isN && (protectedPoles < conductors.Count(x => !InterCabinetEarthRegex.IsMatch(x)));
                        bool bypassZero = isZeroDc && (protectedPoles == 1);
                        if (!bypassNeutral && !bypassZero)
                        {
                            throughBreaker = true;
                            assignedBreakerPoles++;
                        }
                    }

                    string condToken = SanitizeInterCabinetToken(cond);
                    string sharedNet = prefix + "_" + condToken;
                    if (!usedSharedNets.Add(sharedNet))
                        throw new ArgumentException("Duplicate shared inter-cabinet interruption signal: " + sharedNet);

                    string upstreamNet = spec.SourceIncomingNets != null && !String.IsNullOrWhiteSpace(spec.SourceIncomingNets[c])
                        ? spec.SourceIncomingNets[c].Trim()
                        : cond;
                    string downstreamNet = spec.TargetBusNets != null && !String.IsNullOrWhiteSpace(spec.TargetBusNets[c])
                        ? spec.TargetBusNets[c].Trim()
                        : SanitizeInterCabinetToken(dstCab) + "_" + condToken;
                    string coreId = spec.CoreIds != null && !String.IsNullOrWhiteSpace(spec.CoreIds[c])
                        ? spec.CoreIds[c].Trim()
                        : DefaultCoreForConductor(spec.Kind, cond, c);
                    string termNo = spec.SourceTerminals != null && !String.IsNullOrWhiteSpace(spec.SourceTerminals[c])
                        ? spec.SourceTerminals[c].Trim()
                        : cond;
                    if (termNo.Contains(":"))
                        throw new ArgumentException("Terminal designation cannot contain ':' in feed " + feedId + ": " + termNo);

                    signals[c] = new InterCabinetPlannedSignal
                    {
                        Index = c,
                        Conductor = cond,
                        CoreId = coreId,
                        TerminalNumber = termNo,
                        SourceUpstreamNet = upstreamNet,
                        SharedInterruptionNet = sharedNet,
                        TargetDownstreamNet = downstreamNet,
                        IsProtectiveEarth = isPe,
                        IsNeutral = isN,
                        RoutedThroughBreaker = throughBreaker
                    };
                }

                if (protectedPoles > 0 && assignedBreakerPoles != protectedPoles)
                    throw new ArgumentException("ProtectedPoles (" + protectedPoles.ToString(CultureInfo.InvariantCulture) +
                        ") exceeds eligible non-PE conductors in feed " + feedId + ".");

                // Keep breaker-routed conductors contiguous at the left of the column for zero-crossing alignment.
                var orderedSignals = signals.Where(s => s.RoutedThroughBreaker)
                    .Concat(signals.Where(s => !s.RoutedThroughBreaker && !s.IsProtectiveEarth))
                    .Concat(signals.Where(s => s.IsProtectiveEarth))
                    .ToArray();
                for (int i = 0; i < orderedSignals.Length; i++)
                    orderedSignals[i].Index = i;

                string desc = String.IsNullOrWhiteSpace(spec.Description)
                    ? "+" + srcCab + " -> +" + dstCab + " " + spec.Kind.ToString()
                    : spec.Description.Trim();

                planned.Add(new InterCabinetPlannedPair
                {
                    FeedId = feedId,
                    Kind = spec.Kind,
                    SourcePlant = srcPlant,
                    SourceCabinet = srcCab,
                    TargetPlant = dstPlant,
                    TargetCabinet = dstCab,
                    SourcePageCounter = srcPage,
                    SourcePageTitle = String.IsNullOrWhiteSpace(spec.SourcePageTitle) ? config.SourcePageTitle : spec.SourcePageTitle.Trim(),
                    TargetPageCounter = dstPage,
                    TargetPageTitle = String.IsNullOrWhiteSpace(spec.TargetPageTitle) ? ("+" + dstCab + " 进线主开关") : spec.TargetPageTitle.Trim(),
                    SourceBreakerFullTag = protectedPoles > 0 ? FormatFullCabinetTag(srcPlant, srcCab, srcBreakerLocal) : null,
                    SourceBreakerPart = spec.SourceBreakerPart,
                    SourceStripFullTag = FormatFullCabinetTag(srcPlant, srcCab, srcStripLocal),
                    CableFullTag = cableFull,
                    CableType = String.IsNullOrWhiteSpace(spec.CableType) ? DefaultCableTypeForKind(spec.Kind, orderedSignals.Length) : spec.CableType.Trim(),
                    CableLength = spec.CableLength,
                    CablePart = spec.CablePart,
                    TargetBreakerFullTag = protectedPoles > 0 ? FormatFullCabinetTag(dstPlant, dstCab, dstBreakerLocal) : null,
                    TargetBreakerPart = spec.TargetBreakerPart,
                    Description = desc,
                    FeedTerminalPart = spec.FeedTerminalPart,
                    NeutralTerminalPart = spec.NeutralTerminalPart,
                    EarthTerminalPart = spec.EarthTerminalPart,
                    ProtectedPoles = protectedPoles,
                    TargetBusStarSource = spec.TargetBusStarSource,
                    Signals = orderedSignals
                });
            }

            return planned;
        }

        private static int ResolveProtectedPoles(InterCabinetFeedSpec spec, string[] conductors)
        {
            if (spec.Kind == InterCabinetFeedKind.Network)
                return 0;
            if (spec.ProtectedPoles > 0)
                return spec.ProtectedPoles;
            if (spec.Kind == InterCabinetFeedKind.Control)
            {
                int liveCount = conductors.Count(c => !InterCabinetEarthRegex.IsMatch(c) && !InterCabinetZeroDcRegex.IsMatch(c));
                return Math.Max(0, Math.Min(2, liveCount));
            }
            int phaseCount = conductors.Count(c => !InterCabinetEarthRegex.IsMatch(c) && !InterCabinetNeutralRegex.IsMatch(c));
            if (phaseCount > 0)
                return Math.Min(3, phaseCount);
            int nonPe = conductors.Count(c => !InterCabinetEarthRegex.IsMatch(c));
            return Math.Min(3, nonPe);
        }

        /// <summary>Strictly parse an IPv4 address (optionally with /prefix) into a sortable big-endian uint32.</summary>
        public static bool TryParseIpv4Sortable(string rawIp, out uint numericValue, out string cleanIp, out string cidrSuffix)
        {
            numericValue = 0;
            cleanIp = "";
            cidrSuffix = "";
            if (String.IsNullOrWhiteSpace(rawIp))
                return false;

            string trimmed = rawIp.Trim();
            string host = trimmed;
            int slash = trimmed.IndexOf('/');
            if (slash >= 0)
            {
                host = trimmed.Substring(0, slash).Trim();
                string prefixStr = trimmed.Substring(slash + 1).Trim();
                int prefix;
                if (!Int32.TryParse(prefixStr, NumberStyles.None, CultureInfo.InvariantCulture, out prefix) ||
                    prefix < 0 || prefix > 32)
                    return false;
                cidrSuffix = "/" + prefix.ToString(CultureInfo.InvariantCulture);
            }

            string[] parts = host.Split('.');
            if (parts.Length != 4)
                return false;

            uint value = 0;
            var normalized = new string[4];
            for (int i = 0; i < 4; i++)
            {
                string octetText = parts[i].Trim();
                int octet;
                if (octetText.Length == 0 || octetText.Length > 3 ||
                    !Int32.TryParse(octetText, NumberStyles.None, CultureInfo.InvariantCulture, out octet) ||
                    octet < 0 || octet > 255)
                    return false;
                value = (value << 8) | (uint)octet;
                normalized[i] = octet.ToString(CultureInfo.InvariantCulture);
            }

            numericValue = value;
            cleanIp = String.Join(".", normalized);
            return true;
        }

        /// <summary>Compare two IP strings numerically by IPv4 octets, placing valid IPv4 addresses before non-IPv4 values.</summary>
        public static int CompareIpAddresses(string leftIp, string rightIp)
        {
            uint aVal, bVal;
            string aClean, bClean, aCidr, bCidr;
            bool aOk = TryParseIpv4Sortable(leftIp, out aVal, out aClean, out aCidr);
            bool bOk = TryParseIpv4Sortable(rightIp, out bVal, out bClean, out bCidr);
            if (aOk && bOk)
            {
                int cmp = aVal.CompareTo(bVal);
                return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(aCidr, bCidr);
            }
            if (aOk != bOk)
                return aOk ? -1 : 1;
            return StringComparer.OrdinalIgnoreCase.Compare((leftIp ?? "").Trim(), (rightIp ?? "").Trim());
        }

        /// <summary>
        /// Merge project-scanned and external IP entries, deduplicate identical (DeviceTag, IP) pairs,
        /// sort strictly by numeric IPv4 order, detect IP collisions, and paginate cleanly across /100, /100.1, ...
        /// </summary>
        public static IpTablePlan PlanIpAddressTable(
            IEnumerable<NetworkIpEntry> scannedEntries,
            IEnumerable<NetworkIpEntry> externalEntries = null,
            string basePageCounter = "100",
            int firstPageMaxRows = 20,
            int continuationPageMaxRows = 26)
        {
            const int MaxIpRowsPerPage = 35;
            if (firstPageMaxRows < 1)
                throw new ArgumentOutOfRangeException("firstPageMaxRows");
            if (continuationPageMaxRows < 1)
                throw new ArgumentOutOfRangeException("continuationPageMaxRows");
            int effectiveFirstMaxRows = Math.Min(MaxIpRowsPerPage, firstPageMaxRows);
            int effectiveContinuationMaxRows = Math.Min(MaxIpRowsPerPage, continuationPageMaxRows);

            string baseCounter = String.IsNullOrWhiteSpace(basePageCounter) ? "100" : basePageCounter.Trim();
            var combined = new List<NetworkIpEntry>();
            if (scannedEntries != null)
            {
                foreach (var entry in scannedEntries)
                    if (entry != null) combined.Add(NormalizeIpEntry(entry, false));
            }
            if (externalEntries != null)
            {
                foreach (var entry in externalEntries)
                    if (entry != null) combined.Add(NormalizeIpEntry(entry, true));
            }

            // Merge duplicate (DeviceTag, CleanIp) rows (e.g., same PLC port shown on both /105 and /150).
            var mergedByKey = new Dictionary<string, NetworkIpEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in combined)
            {
                if (String.IsNullOrWhiteSpace(item.IpAddress) && String.IsNullOrWhiteSpace(item.DeviceTag))
                    continue;
                uint numeric;
                string cleanIp, cidr;
                string ipKey = TryParseIpv4Sortable(item.IpAddress, out numeric, out cleanIp, out cidr)
                    ? cleanIp
                    : (item.IpAddress ?? "").Trim();
                string key = (item.DeviceTag ?? "").Trim() + "|" + ipKey;

                NetworkIpEntry existing;
                if (!mergedByKey.TryGetValue(key, out existing))
                {
                    mergedByKey[key] = item;
                }
                else
                {
                    MergeIpEntryFields(existing, item);
                }
            }

            var sorted = mergedByKey.Values.ToList();
            sorted.Sort(CompareNetworkIpEntries);

            var plan = new IpTablePlan();
            foreach (var entry in sorted)
                plan.SortedEntries.Add(entry);

            // Detect distinct devices sharing the same IPv4 address.
            var devicesByIp = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in sorted)
            {
                uint numeric;
                string cleanIp, cidr;
                if (!TryParseIpv4Sortable(entry.IpAddress, out numeric, out cleanIp, out cidr))
                    continue;
                HashSet<string> devices;
                if (!devicesByIp.TryGetValue(cleanIp, out devices))
                {
                    devices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    devicesByIp[cleanIp] = devices;
                }
                devices.Add(String.IsNullOrWhiteSpace(entry.DeviceTag) ? (entry.DeviceName ?? "<unnamed>") : entry.DeviceTag);
            }
            foreach (var pair in devicesByIp.Where(kv => kv.Value.Count > 1).OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                plan.DuplicateIps.Add(pair.Key + " (" + String.Join(", ", pair.Value.OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToArray()) + ")");
            }

            // Paginate rows across baseCounter, baseCounter.1, baseCounter.2, ...
            if (sorted.Count == 0)
            {
                plan.Pages.Add(new IpTablePageSlice { PageIndex = 0, PageCounter = baseCounter });
                return plan;
            }

            int offset = 0;
            int pageIdx = 0;
            while (offset < sorted.Count)
            {
                int capacity = pageIdx == 0 ? effectiveFirstMaxRows : effectiveContinuationMaxRows;
                int take = Math.Min(capacity, sorted.Count - offset);
                var slice = new IpTablePageSlice
                {
                    PageIndex = pageIdx,
                    PageCounter = pageIdx == 0 ? baseCounter : baseCounter + "." + pageIdx.ToString(CultureInfo.InvariantCulture)
                };
                for (int i = 0; i < take; i++)
                    slice.Rows.Add(sorted[offset + i]);
                plan.Pages.Add(slice);
                offset += take;
                pageIdx++;
            }

            return plan;
        }

        private static NetworkIpEntry NormalizeIpEntry(NetworkIpEntry source, bool defaultExternal)
        {
            string tag = (source.DeviceTag ?? "").Trim();
            string loc = (source.Location ?? "").Trim();
            if (loc.Length == 0 && tag.Length > 0)
            {
                var match = LocationTokenRegex.Match(tag);
                if (match.Success)
                    loc = "+" + match.Groups["loc"].Value;
            }
            string rawIp = (source.IpAddress ?? "").Trim();
            string subnet = (source.SubnetMaskOrPrefix ?? "").Trim();
            uint numeric;
            string cleanIp, cidr;
            if (TryParseIpv4Sortable(rawIp, out numeric, out cleanIp, out cidr))
            {
                rawIp = cleanIp;
                if (subnet.Length == 0 && cidr.Length > 0)
                    subnet = cidr;
            }
            return new NetworkIpEntry
            {
                DeviceTag = tag,
                Location = loc,
                DeviceName = (source.DeviceName ?? "").Trim(),
                ModelOrPart = (source.ModelOrPart ?? "").Trim(),
                InterfaceName = (source.InterfaceName ?? "").Trim(),
                IpAddress = rawIp,
                SubnetMaskOrPrefix = subnet,
                Protocol = (source.Protocol ?? "").Trim(),
                DetailPage = (source.DetailPage ?? "").Trim(),
                Remark = (source.Remark ?? "").Trim(),
                IsExternal = source.IsExternal || defaultExternal
            };
        }

        private static readonly Regex InterCabMainPageRegex = new Regex(
            @"(?:^|/)0*(?<num>[1-9][0-9]*)(?:\.[0-9]+)*$",
            RegexOptions.CultureInvariant);

        /// <summary>Extract the integer main page number from an EPLAN page name or counter (e.g. "=LINE01+c01/20.1" -> 20).</summary>
        public static int ParseMainPageNumberFromName(string pageNameOrCounter)
        {
            if (String.IsNullOrWhiteSpace(pageNameOrCounter))
                return 0;
            var match = InterCabMainPageRegex.Match(pageNameOrCounter.Trim());
            int number;
            if (match.Success && Int32.TryParse(match.Groups["num"].Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out number))
                return number;
            return 0;
        }

        private static void MergeIpEntryFields(NetworkIpEntry target, NetworkIpEntry incoming)
        {
            if (String.IsNullOrWhiteSpace(target.Location) && !String.IsNullOrWhiteSpace(incoming.Location))
                target.Location = incoming.Location;
            if (String.IsNullOrWhiteSpace(target.DeviceName) && !String.IsNullOrWhiteSpace(incoming.DeviceName))
                target.DeviceName = incoming.DeviceName;
            if (String.IsNullOrWhiteSpace(target.ModelOrPart) && !String.IsNullOrWhiteSpace(incoming.ModelOrPart))
                target.ModelOrPart = incoming.ModelOrPart;
            if (String.IsNullOrWhiteSpace(target.InterfaceName) && !String.IsNullOrWhiteSpace(incoming.InterfaceName))
                target.InterfaceName = incoming.InterfaceName;
            if (String.IsNullOrWhiteSpace(target.SubnetMaskOrPrefix) && !String.IsNullOrWhiteSpace(incoming.SubnetMaskOrPrefix))
                target.SubnetMaskOrPrefix = incoming.SubnetMaskOrPrefix;
            if (String.IsNullOrWhiteSpace(target.Protocol) && !String.IsNullOrWhiteSpace(incoming.Protocol))
                target.Protocol = incoming.Protocol;
            if (String.IsNullOrWhiteSpace(target.DetailPage) && !String.IsNullOrWhiteSpace(incoming.DetailPage))
                target.DetailPage = incoming.DetailPage;
            else if (!String.IsNullOrWhiteSpace(incoming.DetailPage) &&
                ParseMainPageNumberFromName(target.DetailPage) == 100 &&
                ParseMainPageNumberFromName(incoming.DetailPage) != 100)
                target.DetailPage = incoming.DetailPage;
            if (String.IsNullOrWhiteSpace(target.Remark) && !String.IsNullOrWhiteSpace(incoming.Remark))
                target.Remark = incoming.Remark;
            target.IsExternal = target.IsExternal && incoming.IsExternal;
        }

        private static int CompareNetworkIpEntries(NetworkIpEntry left, NetworkIpEntry right)
        {
            int ipCmp = CompareIpAddresses(left.IpAddress, right.IpAddress);
            if (ipCmp != 0) return ipCmp;
            int tagCmp = StringComparer.OrdinalIgnoreCase.Compare(left.DeviceTag ?? "", right.DeviceTag ?? "");
            if (tagCmp != 0) return tagCmp;
            int ifCmp = StringComparer.OrdinalIgnoreCase.Compare(left.InterfaceName ?? "", right.InterfaceName ?? "");
            if (ifCmp != 0) return ifCmp;
            return StringComparer.OrdinalIgnoreCase.Compare(left.DetailPage ?? "", right.DetailPage ?? "");
        }

        /// <summary>
        /// Pure offline validator and geometry planner for the /2 equipment and routing overview page.
        /// Enforces orthogonal power routes, computes circular junction nodes, segment length label positions,
        /// and constructs the standard "符号 | 名称" legend table.
        /// </summary>
        public static RoutingOverviewPlan ValidateAndPlanRoutingOverview(RoutingOverviewSpec config)
        {
            if (config == null)
                throw new ArgumentNullException("config");

            var plan = new RoutingOverviewPlan();
            var equipments = config.EquipmentOutlines ?? new RoutingEquipmentOutline[0];
            var cabinets = config.Cabinets ?? new RoutingCabinetBox[0];
            var routes = config.Routes ?? new RoutingPathSpec[0];

            for (int i = 0; i < equipments.Length; i++)
            {
                var eq = equipments[i];
                if (eq == null) throw new ArgumentException("Equipment outline entry cannot be null.");
                RequirePositiveFiniteBox(eq.X, eq.Y, eq.Width, eq.Height, "Equipment outline " + (eq.SymbolCode ?? eq.Name ?? ""));
            }

            for (int i = 0; i < cabinets.Length; i++)
            {
                var cab = cabinets[i];
                if (cab == null) throw new ArgumentException("Cabinet box entry cannot be null.");
                RequirePositiveFiniteBox(cab.X, cab.Y, cab.Width, cab.Height, "Cabinet box " + (cab.SymbolCode ?? cab.Name ?? ""));
            }

            bool hasPower = false;
            bool hasControl = false;
            var occupiedLabelBoxes = new List<double[]>();

            for (int r = 0; r < routes.Length; r++)
            {
                var route = routes[r];
                if (route == null) throw new ArgumentException("Route entry cannot be null.");
                if (route.Waypoints == null || route.Waypoints.Length < 2)
                    throw new ArgumentException("Each overview route requires at least two waypoints.");

                int segCount = route.Waypoints.Length - 1;
                if (route.SegmentLengthsMeters != null && route.SegmentLengthsMeters.Length != segCount)
                    throw new ArgumentException("SegmentLengthsMeters count must match waypoint segment count.");

                bool isPower = route.Kind == RoutingPathKind.Power;
                if (isPower) hasPower = true; else hasControl = true;

                short colorId = route.ColorId > 0 ? route.ColorId : (isPower ? (short)14 : (short)134);
                double widthMm = route.LineWidthMm > 0 ? route.LineWidthMm : (isPower ? 0.32 : 0.22);
                double dashMm = route.DashMm > 0 ? route.DashMm : 2.5;
                double gapMm = route.GapMm >= 0 ? route.GapMm : 1.5;

                for (int i = 0; i < route.Waypoints.Length; i++)
                {
                    var pt = route.Waypoints[i];
                    if (!IsFiniteDouble(pt.X) || !IsFiniteDouble(pt.Y))
                        throw new ArgumentException("Route waypoints must be finite coordinates.");
                    if (isPower && route.ShowNodes)
                        AddUniqueRoutingNode(plan.PowerNodes, pt);
                }

                for (int s = 0; s < segCount; s++)
                {
                    var a = route.Waypoints[s];
                    var b = route.Waypoints[s + 1];
                    bool sameX = Math.Abs(a.X - b.X) <= 0.001;
                    bool sameY = Math.Abs(a.Y - b.Y) <= 0.001;
                    if (sameX && sameY)
                        throw new ArgumentException("Overview route contains a zero-length segment.");
                    if ((isPower || route.RequireOrthogonal) && !(sameX || sameY))
                        throw new ArgumentException("Orthogonal overview route contains a non-orthogonal diagonal segment.");

                    double? lengthMeters = null;
                    if (route.SegmentLengthsMeters != null)
                    {
                        double len = route.SegmentLengthsMeters[s];
                        if (!IsFiniteDouble(len) || len <= 0)
                            throw new ArgumentException("Declared segment length in meters must be positive and finite.");
                        lengthMeters = len;
                        if (isPower) plan.TotalPowerLengthMeters += len;
                        else plan.TotalControlLengthMeters += len;
                    }

                    string segLabel = null;
                    if (route.ShowLengthLabels && lengthMeters.HasValue)
                    {
                        segLabel = lengthMeters.Value.ToString("0.#", CultureInfo.InvariantCulture) + " m";
                        if (s == 0 && !String.IsNullOrWhiteSpace(route.Label))
                            segLabel = route.Label.Trim() + " " + segLabel;
                    }
                    else if (s == 0 && !String.IsNullOrWhiteSpace(route.Label))
                    {
                        segLabel = route.Label.Trim();
                    }

                    double midX = (a.X + b.X) / 2.0;
                    double midY = (a.Y + b.Y) / 2.0;
                    RoutingPoint anchor = ResolveNonOverlappingRoutingLabelAnchor(
                        segLabel, midX, midY, sameY, isPower, occupiedLabelBoxes);

                    plan.Segments.Add(new RoutingPlannedSegment
                    {
                        Kind = route.Kind,
                        Start = a,
                        End = b,
                        ColorId = colorId,
                        LineWidthMm = widthMm,
                        DashMm = dashMm,
                        GapMm = gapMm,
                        DeclaredLengthMeters = lengthMeters,
                        LabelText = segLabel,
                        LabelAnchor = anchor,
                        Horizontal = sameY
                    });

                    if (isPower) plan.PowerSegmentCount++;
                    else plan.ControlSegmentCount++;
                }
            }

            // Build standard "符号 | 名称" legend rows.
            var existingLegend = config.LegendRows ?? new RoutingLegendRow[0];
            if (existingLegend.Length > 0)
            {
                foreach (var row in existingLegend)
                    if (row != null) plan.LegendRows.Add(row);
            }
            else
            {
                var seenSymbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var cab in cabinets.Where(c => c.IncludeInLegend))
                {
                    string sym = String.IsNullOrWhiteSpace(cab.SymbolCode) ? (cab.IsFieldBox ? "JB" : "CAB") : cab.SymbolCode.Trim();
                    if (!seenSymbols.Add(sym + "|" + (cab.Name ?? ""))) continue;
                    plan.LegendRows.Add(new RoutingLegendRow
                    {
                        Symbol = sym,
                        Name = String.IsNullOrWhiteSpace(cab.Name) ? sym : cab.Name.Trim(),
                        LineKind = cab.IsFieldBox ? RoutingLegendLineKind.FieldBox : RoutingLegendLineKind.CabinetBox
                    });
                }
                foreach (var eq in equipments.Where(e => e.IncludeInLegend))
                {
                    string sym = String.IsNullOrWhiteSpace(eq.SymbolCode) ? "EQ" : eq.SymbolCode.Trim();
                    if (!seenSymbols.Add(sym + "|" + (eq.Name ?? ""))) continue;
                    plan.LegendRows.Add(new RoutingLegendRow
                    {
                        Symbol = sym,
                        Name = String.IsNullOrWhiteSpace(eq.Name) ? sym : eq.Name.Trim(),
                        LineKind = RoutingLegendLineKind.EquipmentBox
                    });
                }
            }

            if (config.AutoAppendRouteLegend)
            {
                if (hasPower && !plan.LegendRows.Any(r => r.LineKind == RoutingLegendLineKind.PowerLine))
                {
                    plan.LegendRows.Add(new RoutingLegendRow
                    {
                        Symbol = "—●—",
                        Name = "动力走线 (暗红正交/圆节点)",
                        LineKind = RoutingLegendLineKind.PowerLine
                    });
                }
                if (hasControl && !plan.LegendRows.Any(r => r.LineKind == RoutingLegendLineKind.ControlDashedLine))
                {
                    plan.LegendRows.Add(new RoutingLegendRow
                    {
                        Symbol = "- - -",
                        Name = "弱电 / 光纤走线 (深青短虚线)",
                        LineKind = RoutingLegendLineKind.ControlDashedLine
                    });
                }
            }

            return plan;
        }

        private static double EstimateRoutingLabelWidth(string text, double heightMm)
        {
            if (String.IsNullOrEmpty(text)) return 0.0;
            double width = 0.0;
            for (int i = 0; i < text.Length; i++)
                width += text[i] > 127 ? heightMm * 1.15 : heightMm * 0.68;
            return Math.Max(width, heightMm * 2.0);
        }

        private static double[] BuildRoutingLabelBox(
            string text, double anchorX, double anchorY, bool horizontal, bool isAboveOrRight)
        {
            const double textHeight = 1.55;
            double w = EstimateRoutingLabelWidth(text, textHeight);
            double h = textHeight * 1.5;
            if (horizontal)
            {
                double left = anchorX - w / 2.0;
                double bottom = isAboveOrRight ? anchorY : anchorY - h;
                return new[] { left, bottom, left + w, bottom + h };
            }
            double vLeft = isAboveOrRight ? anchorX : anchorX - w;
            double vBottom = anchorY - h / 2.0;
            return new[] { vLeft, vBottom, vLeft + w, vBottom + h };
        }

        private static bool RoutingLabelBoxOverlapsAny(double[] candidate, IList<double[]> occupied)
        {
            const double pad = 0.6;
            for (int i = 0; i < occupied.Count; i++)
            {
                var other = occupied[i];
                if (candidate[0] < other[2] + pad && candidate[2] + pad > other[0] &&
                    candidate[1] < other[3] + pad && candidate[3] + pad > other[1])
                    return true;
            }
            return false;
        }

        private static RoutingPoint ResolveNonOverlappingRoutingLabelAnchor(
            string labelText,
            double midX,
            double midY,
            bool horizontal,
            bool isPower,
            IList<double[]> occupied)
        {
            if (String.IsNullOrWhiteSpace(labelText))
            {
                return horizontal
                    ? new RoutingPoint(midX, midY + (isPower ? 4.5 : -5.5))
                    : new RoutingPoint(midX + (isPower ? 3.0 : -3.0), midY);
            }

            if (horizontal)
            {
                double[] yOffsets = isPower
                    ? new[] { 4.5, 9.0, -5.5, 13.5, -10.0, 18.0, -14.5 }
                    : new[] { -5.5, -10.0, 4.5, -14.5, 9.0, -19.0, 13.5 };
                double[] xShifts = new[] { 0.0, 18.0, -18.0, 36.0, -36.0 };

                double bestX = midX;
                double bestY = midY + yOffsets[0];
                double[] bestBox = BuildRoutingLabelBox(labelText, bestX, bestY, true, yOffsets[0] >= 0.0);

                for (int xi = 0; xi < xShifts.Length; xi++)
                {
                    for (int yi = 0; yi < yOffsets.Length; yi++)
                    {
                        double cx = midX + xShifts[xi];
                        double cy = midY + yOffsets[yi];
                        double[] box = BuildRoutingLabelBox(labelText, cx, cy, true, yOffsets[yi] >= 0.0);
                        if (!RoutingLabelBoxOverlapsAny(box, occupied))
                        {
                            occupied.Add(box);
                            return new RoutingPoint(cx, cy);
                        }
                    }
                }
                occupied.Add(bestBox);
                return new RoutingPoint(bestX, bestY);
            }
            else
            {
                double[] xOffsets = isPower ? new[] { 3.0, -3.0 } : new[] { -3.0, 3.0 };
                double[] yShifts = new[] { 0.0, 4.5, -4.5, 9.0, -9.0, 13.5, -13.5 };

                double bestX = midX + xOffsets[0];
                double bestY = midY;
                double[] bestBox = BuildRoutingLabelBox(labelText, bestX, bestY, false, xOffsets[0] >= 0.0);

                for (int xi = 0; xi < xOffsets.Length; xi++)
                {
                    for (int yi = 0; yi < yShifts.Length; yi++)
                    {
                        double cx = midX + xOffsets[xi];
                        double cy = midY + yShifts[yi];
                        double[] box = BuildRoutingLabelBox(labelText, cx, cy, false, xOffsets[xi] >= 0.0);
                        if (!RoutingLabelBoxOverlapsAny(box, occupied))
                        {
                            occupied.Add(box);
                            return new RoutingPoint(cx, cy);
                        }
                    }
                }
                occupied.Add(bestBox);
                return new RoutingPoint(bestX, bestY);
            }
        }

        private static bool IsFiniteDouble(double value)
        {
            return !Double.IsNaN(value) && !Double.IsInfinity(value);
        }

        private static void RequirePositiveFiniteBox(double x, double y, double width, double height, string label)
        {
            if (!IsFiniteDouble(x) || !IsFiniteDouble(y) || !IsFiniteDouble(width) || !IsFiniteDouble(height) ||
                !(width > 0) || !(height > 0))
                throw new ArgumentException("Supply finite coordinates and positive dimensions for " + label + ".");
        }

        private static void AddUniqueRoutingNode(IList<RoutingPoint> nodes, RoutingPoint candidate)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                if (Math.Abs(nodes[i].X - candidate.X) <= 0.01 && Math.Abs(nodes[i].Y - candidate.Y) <= 0.01)
                    return;
            }
            nodes.Add(candidate);
        }
    }
    #endregion

    /// <summary>Full runtime configuration for BuildInterCabinetFeederPairs.</summary>
    public sealed class InterCabinetFeedBatchConfig : InterCabinetFeedBatchSpec
    {
        public EplanApiToolkit.CableCoreMap CoreMap { get; set; }
    }

    /// <summary>Native objects and paired interruption names produced by BuildInterCabinetFeederPairs.</summary>
    public sealed class InterCabinetFeedBatchResult
    {
        public InterCabinetFeedBatchResult()
        {
            PlannedPairs = new List<InterCabinetPlannedPair>();
            SourcePages = new List<Page>();
            TargetPages = new List<Page>();
            Breakers = new List<Function>();
            Terminals = new List<Terminal>();
            Cables = new List<Cable>();
            SourceInterruptions = new List<InterruptionPoint>();
            TargetInterruptions = new List<InterruptionPoint>();
            PairedSignalNames = new List<string>();
        }

        public IList<InterCabinetPlannedPair> PlannedPairs { get; private set; }
        public IList<Page> SourcePages { get; private set; }
        public IList<Page> TargetPages { get; private set; }
        public IList<Function> Breakers { get; private set; }
        public IList<Terminal> Terminals { get; private set; }
        public IList<Cable> Cables { get; private set; }
        public IList<InterruptionPoint> SourceInterruptions { get; private set; }
        public IList<InterruptionPoint> TargetInterruptions { get; private set; }
        public IList<string> PairedSignalNames { get; private set; }
    }

    /// <summary>Configuration for the /100 PLC master overview and machine-wide IP address schedule page.</summary>
    public sealed class PlcIpOverviewConfig
    {
        public PlcIpOverviewConfig()
        {
            PageCounter = "100";
            PageTitle = "PLC 主站总览与全机 IP 地址总表";
            Frame = "STANDARD_IEC_A4_LANDSCAPE";
            PageType = DocumentTypeManager.DocumentType.Circuit;
            TableTitle = "全机以太网 / PROFINET IP 地址总表";
            PlcName = "主站 PLC 控制器";
            PlcInterfaceName = "PROFINET";
            PlcProtocol = "PROFINET";
            PlcIsMainFunction = true;
            IncludePlcMasterInTable = true;
            SupplyPositivePin = "L+";
            SupplyZeroPin = "M";
            EarthPin = "PE";
            DefaultSubnetPrefix = "/24";
            FirstPageMaxRows = 20;
            ContinuationPageMaxRows = 26;
            RowHeightMm = 8.0;
            ExternalEntries = new NetworkIpEntry[0];
        }

        public string Plant { get; set; }
        public string Cabinet { get; set; }
        public string PageCounter { get; set; }
        public string PageTitle { get; set; }
        public string Frame { get; set; }
        public DocumentTypeManager.DocumentType PageType { get; set; }
        public string TableTitle { get; set; }
        public string PlcTag { get; set; }
        public string PlcName { get; set; }
        public string PlcPartNumber { get; set; }
        public string PlcIpAddress { get; set; }
        public string PlcInterfaceName { get; set; }
        public string PlcProtocol { get; set; }
        public string PlcMacroPath { get; set; }
        public int PlcMacroVariant { get; set; }
        public bool PlcIsMainFunction { get; set; }
        public bool IncludePlcMasterInTable { get; set; }
        public string SupplyPositiveNet { get; set; }
        public string SupplyZeroNet { get; set; }
        public string EarthNet { get; set; }
        public string SupplyPositivePin { get; set; }
        public string SupplyZeroPin { get; set; }
        public string EarthPin { get; set; }
        public string DefaultSubnetPrefix { get; set; }
        public int FirstPageMaxRows { get; set; }
        public int ContinuationPageMaxRows { get; set; }
        public double RowHeightMm { get; set; }
        public NetworkIpEntry[] ExternalEntries { get; set; }
    }

    /// <summary>Result returned by BuildPlcOverviewAndIpTablePage.</summary>
    public sealed class PlcIpOverviewResult
    {
        public PlcIpOverviewResult()
        {
            Pages = new List<Page>();
            Interruptions = new List<InterruptionPoint>();
        }

        public Page MainPage { get; set; }
        public IList<Page> Pages { get; private set; }
        public Function PlcFunction { get; set; }
        public IList<InterruptionPoint> Interruptions { get; private set; }
        public IpTablePlan Plan { get; set; }
    }

    /// <summary>Full runtime configuration for the /2 equipment and routing overview page.</summary>
    public sealed class RoutingOverviewConfig : RoutingOverviewSpec
    {
        public RoutingOverviewConfig()
        {
            PageType = DocumentTypeManager.DocumentType.Overview;
        }

        public DocumentTypeManager.DocumentType PageType { get; set; }
    }

    /// <summary>Result returned by BuildSystemRoutingOverviewPage.</summary>
    public sealed class RoutingOverviewResult
    {
        public Page Page { get; set; }
        public RoutingOverviewPlan Plan { get; set; }
        public int EquipmentCount { get; set; }
        public int CabinetCount { get; set; }
        public int PowerSegmentCount { get; set; }
        public int ControlSegmentCount { get; set; }
        public int NodeCount { get; set; }
        public int LegendRowCount { get; set; }
    }

    public static partial class EplanSchematicDsl
    {
        /// <summary>
        /// Atomically generate paired source-cabinet outgoing feeder columns (breaker + terminal strip + main CABDL +
        /// downward interruption) and target-cabinet incoming main switch pages (100% matching upward interruption +
        /// incoming breaker + horizontal bus exits), preventing inter-cabinet net-name typos by construction.
        /// </summary>
        public static InterCabinetFeedBatchResult BuildInterCabinetFeederPairs(
            Project project,
            InterCabinetFeedBatchConfig config)
        {
            if (project == null || !project.IsValid)
                throw new ArgumentNullException("project");
            if (config == null)
                throw new ArgumentNullException("config");

            var plannedPairs = PlanInterCabinetFeederPairs(config);
            var coreMap = config.CoreMap ?? new EplanApiToolkit.CableCoreMap();
            var result = new InterCabinetFeedBatchResult();
            foreach (var pair in plannedPairs)
                result.PlannedPairs.Add(pair);

            double grid = config.GridMm;

            // 1. Source cabinet feeder pages (grouped by Plant + Cabinet + PageCounter).
            var sourceGroups = plannedPairs.GroupBy(
                p => p.SourcePlant + "|" + p.SourceCabinet + "|" + p.SourcePageCounter,
                StringComparer.OrdinalIgnoreCase).ToArray();

            foreach (var group in sourceGroups)
            {
                var first = group.First();
                var page = FindOrCreateBuilderPage(
                    project,
                    first.SourcePlant,
                    first.SourceCabinet,
                    first.SourcePageCounter,
                    first.SourcePageTitle,
                    DocumentTypeManager.DocumentType.Circuit,
                    config.DefaultFrame);
                result.SourcePages.Add(page);

                double left, bottom, right, top;
                ResolveDrawingArea(page, config.AreaLeft, config.AreaBottom, config.AreaRight, config.AreaTop,
                    out left, out bottom, out right, out top);

                var items = group.ToArray();
                double slotWidth = (right - left) / items.Length;

                for (int i = 0; i < items.Length; i++)
                {
                    var pair = items[i];
                    double slotLeft = left + i * slotWidth;
                    double anchorX = InterCabSnapToGrid(slotLeft + Math.Min(36.0, slotWidth * 0.28), grid);
                    double topY = InterCabSnapToGrid(top - 4.0 * grid, grid);
                    double breakerY = InterCabSnapToGrid(top - 14.0 * grid, grid);
                    double terminalY = InterCabSnapToGrid(top - 24.0 * grid, grid);
                    double cableY = InterCabSnapToGrid(top - 32.0 * grid, grid);
                    double exitY = InterCabSnapToGrid(bottom + 5.0 * grid, grid);

                    double[] laneXs;
                    if (pair.ProtectedPoles > 0)
                    {
                        var breaker = AddBreaker(
                            page,
                            pair.SourceBreakerFullTag,
                            new PointD(anchorX, breakerY),
                            pair.ProtectedPoles,
                            pair.SourceBreakerPart,
                            pair.Description,
                            pendingArticle: String.IsNullOrWhiteSpace(pair.SourceBreakerPart));
                        int[] inPins, outPins;
                        NamePowerBreakerPoles(breaker, pair.ProtectedPoles, null, out inPins, out outPins);
                        ArrangeLeftLabels(breaker, BlockPin(breaker, inPins[0]).X - breaker.Location.X - 8.0, 4.0);
                        result.Breakers.Add(breaker);

                        laneXs = ComputeAlignedConductorLanes(breaker, inPins, pair.Signals.Length, grid);
                    }
                    else
                    {
                        laneXs = new double[pair.Signals.Length];
                        for (int c = 0; c < pair.Signals.Length; c++)
                            laneXs[c] = InterCabSnapToGrid(anchorX + c * 12.0, grid);
                    }

                    var stripTerminals = new List<Terminal>();
                    for (int c = 0; c < pair.Signals.Length; c++)
                    {
                        var sig = pair.Signals[c];
                        double x = laneXs[c];

                        // Upstream supply interruption staggered cleanly on top tiers.
                        double infeedY = topY - (c % 3) * (2.0 * grid);
                        AddInterruptionUp(page, sig.SourceUpstreamNet, new PointD(x, infeedY), false);
                        double upperWireY = sig.RoutedThroughBreaker
                            ? (infeedY + breakerY + 6.0) / 2.0
                            : (infeedY + terminalY + 4.0) / 2.0;
                        AddWireNumber(page, sig.SourceUpstreamNet, new PointD(x, upperWireY));

                        // Cabinet outgoing terminal aligned strictly to the conductor axis.
                        var terminal = PlaceAlignedCabinetTerminal(
                            project,
                            page,
                            pair.SourceStripFullTag,
                            sig,
                            new PointD(x, terminalY),
                            pair.FeedTerminalPart,
                            pair.NeutralTerminalPart,
                            pair.EarthTerminalPart);
                        stripTerminals.Add(terminal);
                        result.Terminals.Add(terminal);

                        // Outgoing downward interruption carrying the canonical shared net name.
                        var downIp = AddInterruptionDown(page, sig.SharedInterruptionNet, new PointD(x, exitY), false);
                        result.SourceInterruptions.Add(downIp);
                        AddWireNumber(page, sig.SharedInterruptionNet, new PointD(x, (cableY - 8.0 + exitY) / 2.0));
                    }

                    // Close the source terminal strip cleanly.
                    if (stripTerminals.Count > 0)
                        FinalizeSingleTerminalStripImmediate(page, pair.SourceStripFullTag, stripTerminals, pair.Description);

                    // Main CABDL spanning all conductors + explicit CDPNG core markers on every lane.
                    double cableLeft = laneXs.Min() - 4.0;
                    double cableRight = laneXs.Max() + 4.0;
                    var cable = AddCableDefinition(
                        page,
                        pair.CableFullTag,
                        new PointD(cableLeft, cableY),
                        new PointD(cableRight, cableY),
                        true,
                        pair.CableType,
                        pair.CableLength,
                        pair.Signals.Length,
                        pair.Description,
                        pair.CablePart);
                    int plusIdx = pair.CableFullTag.IndexOf('+');
                    cable.VisibleName = plusIdx >= 0 ? pair.CableFullTag.Substring(plusIdx) : pair.CableFullTag;
                    if (cable.Name != pair.CableFullTag) cable.Name = pair.CableFullTag;
                    result.Cables.Add(cable);

                    for (int c = 0; c < pair.Signals.Length; c++)
                    {
                        var corePoint = (ConnectionDefinitionPoint)PlaceSymbol(page, "CDPNG", 0, new PointD(laneXs[c], cableY - 6.0));
                        corePoint.Name = cable.Name;
                        corePoint.IsMainFunction = false;
                        coreMap.Add(corePoint, pair.Signals[c].CoreId);
                        corePoint.SwitchLocalPropertyPlacements(true);
                        foreach (var prop in corePoint.PropertyPlacements.ToArray())
                            if (prop.IsValid) prop.Remove();
                    }

                    // Destination column note.
                    var destLabel = AddZoneLabel(
                        page,
                        "-> +" + pair.TargetCabinet + "/" + pair.TargetPageCounter + " " + pair.Description,
                        new PointD(laneXs.Min(), bottom + 2.0),
                        1.7);
                    destLabel.TextColorId = 5;
                }
            }

            // 2. Target cabinet incoming main-switch pages (100% matching upward interruptions).
            var targetGroups = plannedPairs.GroupBy(
                p => p.TargetPlant + "|" + p.TargetCabinet + "|" + p.TargetPageCounter,
                StringComparer.OrdinalIgnoreCase).ToArray();

            foreach (var group in targetGroups)
            {
                var first = group.First();
                var page = FindOrCreateBuilderPage(
                    project,
                    first.TargetPlant,
                    first.TargetCabinet,
                    first.TargetPageCounter,
                    first.TargetPageTitle,
                    DocumentTypeManager.DocumentType.Circuit,
                    config.DefaultFrame);
                result.TargetPages.Add(page);

                double left, bottom, right, top;
                ResolveDrawingArea(page, config.AreaLeft, config.AreaBottom, config.AreaRight, config.AreaTop,
                    out left, out bottom, out right, out top);

                var items = group.ToArray();
                double slotWidth = (right - left) / items.Length;

                for (int i = 0; i < items.Length; i++)
                {
                    var pair = items[i];
                    double slotLeft = left + i * slotWidth;
                    double slotRight = slotLeft + slotWidth;
                    double anchorX = InterCabSnapToGrid(slotLeft + Math.Min(52.0, slotWidth * 0.25), grid);
                    double topY = InterCabSnapToGrid(top - 4.0 * grid, grid);
                    double breakerY = InterCabSnapToGrid(top - 16.0 * grid, grid);
                    double busStartY = InterCabSnapToGrid(bottom + 8.0 * grid, grid);
                    double busRowStep = 3.0 * grid;
                    double busExitX = InterCabSnapToGrid(Math.Min(slotRight - 14.0, right - 18.0), grid);

                    double[] laneXs;
                    if (pair.ProtectedPoles > 0)
                    {
                        var breaker = AddBreaker(
                            page,
                            pair.TargetBreakerFullTag,
                            new PointD(anchorX, breakerY),
                            pair.ProtectedPoles,
                            pair.TargetBreakerPart,
                            "进线总开关 (" + pair.Description + ")",
                            pendingArticle: String.IsNullOrWhiteSpace(pair.TargetBreakerPart));
                        int[] inPins, outPins;
                        NamePowerBreakerPoles(breaker, pair.ProtectedPoles, null, out inPins, out outPins);
                        ArrangeLeftLabels(breaker, BlockPin(breaker, inPins[0]).X - breaker.Location.X - 8.0, 4.0);
                        result.Breakers.Add(breaker);

                        laneXs = ComputeAlignedConductorLanes(breaker, inPins, pair.Signals.Length, grid);
                    }
                    else
                    {
                        laneXs = new double[pair.Signals.Length];
                        for (int c = 0; c < pair.Signals.Length; c++)
                            laneXs[c] = InterCabSnapToGrid(anchorX + c * 12.0, grid);
                    }

                    double busRightEdge = Math.Max(laneXs.Max() + 16.0, busExitX);
                    double wireLabelX = InterCabSnapToGrid((laneXs.Max() + busRightEdge) / 2.0, grid);
                    busExitX = InterCabSnapToGrid(busRightEdge, grid);
                    for (int c = 0; c < pair.Signals.Length; c++)
                    {
                        var sig = pair.Signals[c];
                        double x = laneXs[c];

                        // 100% matching upward interruption point from the exact same InterCabinetPlannedSignal.
                        double infeedY = topY - (c % 3) * (2.0 * grid);
                        var upIp = AddInterruptionUp(page, sig.SharedInterruptionNet, new PointD(x, infeedY), false);
                        result.TargetInterruptions.Add(upIp);
                        result.PairedSignalNames.Add(sig.SharedInterruptionNet);

                        double upperWireY = pair.ProtectedPoles > 0 && sig.RoutedThroughBreaker
                            ? (infeedY + breakerY + 6.0) / 2.0
                            : (infeedY + busStartY + c * busRowStep) / 2.0;
                        AddWireNumber(page, sig.SharedInterruptionNet, new PointD(x, upperWireY));

                        // Turn cleanly rightward onto staggered horizontal cabinet bus exits.
                        double busY = busStartY + c * busRowStep;
                        AddCorner(page, new PointD(x, busY), true, true);
                        var busWire = AddWireNumber(page, sig.TargetDownstreamNet, new PointD(wireLabelX, busY));
                        foreach (var prop in busWire.PropertyPlacements.Where(p => p.IsVisible && p.DisplayedProperty.AsInt == 31011))
                        {
                            prop.Location = new PointD(0, 1.0);
                            prop.Justification = G.TextBase.JustificationType.BottomCenter;
                        }
                        AddInterruptionRight(page, sig.TargetDownstreamNet, new PointD(busExitX, busY), pair.TargetBusStarSource);
                    }

                    if (pair.Kind == InterCabinetFeedKind.Power && items.Length == 1 && anchorX - left >= 56.0)
                    {
                        AddWarningBox(
                            page,
                            new PointD(left + 6.0, busStartY),
                            new PointD(anchorX - 10.0, busStartY + 34.0),
                            "上级来电来自 +" + pair.SourceCabinet + "\n检修前先断开上级馈电断路器并验电",
                            1.9);
                    }
                }
            }

            return result;
        }

        private static double[] ComputeAlignedConductorLanes(Function breaker, int[] inPins, int totalConductors, double grid)
        {
            var lanes = new double[totalConductors];
            for (int i = 0; i < inPins.Length && i < totalConductors; i++)
                lanes[i] = BlockPin(breaker, inPins[i]).X;
            double lastX = inPins.Length > 0 ? lanes[inPins.Length - 1] : breaker.Location.X;
            double step = Math.Max(12.0, 3.0 * grid);
            for (int i = inPins.Length; i < totalConductors; i++)
                lanes[i] = InterCabSnapToGrid(lastX + (i - inPins.Length + 1) * step, grid);
            return lanes;
        }

        private static Terminal PlaceAlignedCabinetTerminal(
            Project project,
            Page page,
            string stripTag,
            InterCabinetPlannedSignal signal,
            PointD origin,
            string feedPart,
            string neutralPart,
            string earthPart)
        {
            TerminalKind kind = signal.IsProtectiveEarth ? TerminalKind.ProtectiveEarth : TerminalKind.FeedThrough;
            FunctionDefinition neutralDef = null;
            if (signal.IsNeutral)
            {
                try
                {
                    neutralDef = new FunctionDefinition(project, Eplan.EplApi.Base.Enums.FunctionCategory.Terminal, 6, 2);
                }
                catch (BaseException) { neutralDef = null; }
                catch (ArgumentException) { neutralDef = null; }
            }

            var terminal = AddTerminal(page, stripTag, signal.TerminalNumber, origin, kind, true, signal.Conductor, neutralDef);
            if (terminal.Pins.Length > 0)
            {
                var pin0 = terminal.Pins[0].Location;
                terminal.Location = new PointD(origin.X - pin0.X, origin.Y);
            }
            if (signal.IsNeutral)
            {
                foreach (var pin in terminal.Pins.Take(2))
                    pin.PinPotential = Eplan.EplApi.Base.Enums.PinPotentialType.N;
            }

            string part = signal.IsProtectiveEarth ? earthPart : signal.IsNeutral ? neutralPart : feedPart;
            if (!String.IsNullOrWhiteSpace(part))
            {
                try { terminal.AddArticleReference(part, "1", 1); }
                catch (CannotAddArticleException)
                {
                    terminal.Properties.FUNC_ARTICLE_PARTNR[1] = part;
                    terminal.Properties.FUNC_ARTICLE_VARIANT[1] = "1";
                    terminal.Properties.FUNC_ARTICLE_COUNT[1] = 1;
                }
            }
            return terminal;
        }

        private static void FinalizeSingleTerminalStripImmediate(Page page, string stripTag, IList<Terminal> terminals, string description)
        {
            foreach (var terminal in terminals)
            {
                if (!terminal.UseLocalPropertyPlacements) terminal.SwitchLocalPropertyPlacements(true);
                foreach (var old in terminal.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();
                EplanApiToolkit.AppendProperty(terminal, Properties.Function.FUNC_PINORTERMINALNUMBER,
                    new PointD(-1.8, 1.4), 1.5, G.TextBase.JustificationType.BottomRight);
            }
            var first = terminals.OrderBy(t => t.Location.X).First();
            var strip = AddTerminalStrip(page, stripTag, new PointD(first.Location.X - 3.0, first.Location.Y), description);
            int plus = stripTag.IndexOf('+');
            strip.VisibleName = plus >= 0 ? stripTag.Substring(plus) : stripTag;
            if (strip.Name != stripTag) strip.Name = stripTag;
            strip.SwitchLocalPropertyPlacements(true);
            foreach (var old in strip.PropertyPlacements.ToArray())
                if (old.IsValid) old.Remove();
            EplanApiToolkit.AppendProperty(strip, Property(20010), new PointD(-1.0, 0.0), 1.7,
                G.TextBase.JustificationType.MiddleRight);
        }

        /// <summary>
        /// Scan every valid placed function in the project for native FUNC_PLC_BUS_ADDRESS / IP metadata,
        /// automatically enriching auxiliary network ports with their parent/main device description and part number.
        /// </summary>
        public static IList<NetworkIpEntry> ScanProjectIpEntries(Project project, string defaultSubnetPrefix = "/24")
        {
            if (project == null || !project.IsValid)
                throw new ArgumentNullException("project");

            var mainInfoByTag = new Dictionary<string, Tuple<string, string, string>>(StringComparer.OrdinalIgnoreCase);
            var allFunctions = new List<Function>();

            foreach (var page in project.Pages.Where(p => p != null && p.IsValid))
            {
                foreach (var func in page.Functions.Where(f => f != null && f.IsValid && f.IsPlaced))
                {
                    allFunctions.Add(func);
                    string tag = (func.Name ?? "").Trim();
                    if (tag.Length == 0) continue;
                    string baseTag = StripPinSuffix(tag);
                    if (func.IsMainFunction && !mainInfoByTag.ContainsKey(baseTag))
                    {
                        string text = SafeReadFuncProp(() => func.Properties.FUNC_TEXT);
                        string part = SafeReadFuncProp(() => func.Properties.FUNC_ARTICLE_PARTNR[1]);
                        mainInfoByTag[baseTag] = Tuple.Create(text, part, page.Name ?? "");
                    }
                }
            }

            var entries = new List<NetworkIpEntry>();
            foreach (var func in allFunctions)
            {
                string busAddress = SafeReadFuncProp(() => func.Properties.FUNC_PLC_BUS_ADDRESS).Trim();
                if (busAddress.Length == 0)
                    continue;

                string rawTag = (func.Name ?? "").Trim();
                string baseTag = StripPinSuffix(rawTag);
                string desc = SafeReadFuncProp(() => func.Properties.FUNC_TEXT).Trim();
                string part = SafeReadFuncProp(() => func.Properties.FUNC_ARTICLE_PARTNR[1]).Trim();
                string iface = SafeReadFuncProp(() => func.Properties.FUNC_PLC_BUS_INTERFACENAME).Trim();
                if (iface.Length == 0 && func.Pins != null && func.Pins.Length > 0)
                    iface = SafeReadFuncProp(() => func.Pins[0].Name).Trim();

                string detailPage = func.Page != null ? (func.Page.Name ?? "") : "";
                Tuple<string, string, string> mainInfo;
                if (mainInfoByTag.TryGetValue(baseTag, out mainInfo))
                {
                    if (desc.Length == 0) desc = mainInfo.Item1;
                    if (part.Length == 0) part = mainInfo.Item2;
                    if (detailPage.Length == 0) detailPage = mainInfo.Item3;
                }

                string protocol = InferProtocolName(iface, desc, part);
                entries.Add(new NetworkIpEntry
                {
                    DeviceTag = baseTag.Length > 0 ? baseTag : rawTag,
                    DeviceName = desc,
                    ModelOrPart = part,
                    InterfaceName = iface,
                    IpAddress = busAddress,
                    SubnetMaskOrPrefix = defaultSubnetPrefix ?? "",
                    Protocol = protocol,
                    DetailPage = detailPage,
                    IsExternal = false
                });
            }

            return entries;
        }

        /// <summary>
        /// Build the /100 PLC master overview and machine-wide IP address table page.
        /// Left zone: master PLC outline/2D macro + native power wiring (+24V / 0V / PE).
        /// Right zone (and automatic continuation pages /100.1, ...): full sorted Ethernet / PROFINET IP table
        /// scanned automatically from project FUNC_PLC_BUS_ADDRESS functions plus optional external entries.
        /// </summary>
        public static PlcIpOverviewResult BuildPlcOverviewAndIpTablePage(Project project, PlcIpOverviewConfig config)
        {
            if (project == null || !project.IsValid)
                throw new ArgumentNullException("project");
            if (config == null)
                throw new ArgumentNullException("config");

            string plant = String.IsNullOrWhiteSpace(config.Plant)
                ? ""
                : config.Plant.Trim().TrimStart('=');
            string cabinet = String.IsNullOrWhiteSpace(config.Cabinet)
                ? ""
                : config.Cabinet.Trim().TrimStart('+');
            string frame = String.IsNullOrWhiteSpace(config.Frame)
                ? "STANDARD_IEC_A4_LANDSCAPE"
                : config.Frame;

            var mainPage = FindOrCreateBuilderPage(
                project,
                plant,
                cabinet,
                config.PageCounter,
                config.PageTitle,
                config.PageType,
                frame);

            double left, bottom, right, top;
            ResolveDrawingArea(mainPage, 28.0, 40.0, 400.0, 268.0, out left, out bottom, out right, out top);

            var result = new PlcIpOverviewResult { MainPage = mainPage };
            result.Pages.Add(mainPage);

            // 1. Left zone: master PLC outline / macro + power wiring.
            double plcZoneLeft = left + 8.0;
            double plcZoneRight = left + Math.Min(122.0, Math.Max(60.0, (right - left) * 0.34));
            double plcBottom = bottom + 64.0;
            double plcTop = top - 28.0;

            string plcFullTag = String.IsNullOrWhiteSpace(config.PlcTag)
                ? FormatFullCabinetTag(plant, cabinet, config.PageCounter + "PLC1")
                : (String.IsNullOrWhiteSpace(plant) || String.IsNullOrWhiteSpace(cabinet)
                    ? config.PlcTag.Trim()
                    : FormatFullCabinetTag(plant, cabinet, config.PlcTag));

            Function plcHost = TryPlacePlcOverviewMacro(mainPage, config, plcFullTag, new PointD(plcZoneLeft, plcBottom));
            if (plcHost == null)
            {
                var box = AddDeviceBox(
                    mainPage,
                    plcFullTag,
                    new PointD(plcZoneLeft, plcBottom),
                    new PointD(plcZoneRight, plcTop),
                    config.PlcName,
                    config.PlcIsMainFunction ? config.PlcPartNumber : null);
                box.IsMainFunction = config.PlcIsMainFunction;
                int plus = plcFullTag.IndexOf('+');
                box.VisibleName = plus >= 0 ? plcFullTag.Substring(plus) : plcFullTag;
                if (box.Name != plcFullTag) box.Name = plcFullTag;
                box.SwitchLocalPropertyPlacements(true);
                foreach (var old in box.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();
                EplanApiToolkit.AppendProperty(box, Property(20010),
                    new PointD(plcZoneLeft + 4.0 - box.Location.X, plcTop - 5.0 - box.Location.Y),
                    2.2, G.TextBase.JustificationType.TopLeft);
                EplanApiToolkit.AppendProperty(box, Properties.Function.FUNC_TEXT,
                    new PointD(plcZoneLeft + 4.0 - box.Location.X, plcTop - 12.0 - box.Location.Y),
                    1.8, G.TextBase.JustificationType.TopLeft);
                if (!String.IsNullOrWhiteSpace(config.PlcPartNumber))
                {
                    AnyPropertyId partProp = Properties.Function.FUNC_ARTICLE_PARTNR;
                    partProp.Index = 1;
                    EplanApiToolkit.AppendProperty(box, partProp,
                        new PointD(plcZoneLeft + 4.0 - box.Location.X, plcTop - 19.0 - box.Location.Y),
                        1.6, G.TextBase.JustificationType.TopLeft);
                }
                plcHost = box;
            }

            result.PlcFunction = plcHost;

            if (!String.IsNullOrWhiteSpace(config.PlcIpAddress))
            {
                var port = PlaceDevice(mainPage, plcFullTag, "SPECIAL", "NWB1CPPO", 3,
                    new PointD(plcZoneRight, (plcBottom + plcTop) / 2.0),
                    pins: new[] { config.PlcInterfaceName }, main: false);
                port.ManualPlacementType = DocumentTypeManager.DocumentType.Overview;
                port.Properties.FUNC_PLC_BUS_ADDRESS = config.PlcIpAddress.Trim();
                if (!String.IsNullOrWhiteSpace(config.PlcInterfaceName))
                    port.Properties.FUNC_PLC_BUS_INTERFACENAME = config.PlcInterfaceName.Trim();
                port.SwitchLocalPropertyPlacements(true);
                foreach (var old in port.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();
                var ipCaption = AddZoneLabel(
                    mainPage,
                    (config.PlcInterfaceName ?? "ETH") + " : " + config.PlcIpAddress.Trim(),
                    new PointD(plcZoneLeft + 4.0, plcBottom + 16.0),
                    1.7);
                ipCaption.TextColorId = 5;
            }

            // Optional native PLC power supply wiring (+24V, 0V, PE) on bottom edge of PLC box.
            var powerSpecs = new[]
            {
                Tuple.Create(config.SupplyPositivePin, config.SupplyPositiveNet, "BU"),
                Tuple.Create(config.SupplyZeroPin, config.SupplyZeroNet, "BU"),
                Tuple.Create(config.EarthPin, config.EarthNet, "GNYE")
            }.Where(item => !String.IsNullOrWhiteSpace(item.Item2)).ToArray();

            for (int i = 0; i < powerSpecs.Length; i++)
            {
                double pinX = InterCabSnapToGrid(plcZoneLeft + 24.0 + i * 28.0, 4.0);
                var pinFunc = PlaceDevice(mainPage, plcFullTag, "SPECIAL", "DCP", 2,
                    new PointD(pinX, plcBottom), pins: new[] { powerSpecs[i].Item1 }, main: false);
                if (pinFunc.Pins.Length > 0)
                {
                    var offset = pinFunc.Pins[0].Location;
                    pinFunc.Location = new PointD(pinX - offset.X, plcBottom - offset.Y);
                }
                pinFunc.SwitchLocalPropertyPlacements(true);
                foreach (var old in pinFunc.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();
                var pinProp = Property(20022);
                pinProp.Index = 1;
                EplanApiToolkit.AppendProperty(pinFunc, pinProp, new PointD(0.0, 2.2), 1.5,
                    G.TextBase.JustificationType.BottomCenter);

                double ipY = InterCabSnapToGrid(plcBottom - 24.0 - i * 8.0, 4.0);
                AddWireNumber(mainPage, powerSpecs[i].Item2.Trim(), new PointD(pinX, (plcBottom + ipY) / 2.0), powerSpecs[i].Item3);
                result.Interruptions.Add(AddInterruptionDown(mainPage, powerSpecs[i].Item2.Trim(), new PointD(pinX, ipY), false));
            }

            // 2. Scan project + merge external entries -> sort & paginate IP table.
            var scanned = ScanProjectIpEntries(project, config.DefaultSubnetPrefix);
            var external = new List<NetworkIpEntry>();
            if (config.ExternalEntries != null)
                external.AddRange(config.ExternalEntries);
            if (config.IncludePlcMasterInTable && !String.IsNullOrWhiteSpace(config.PlcIpAddress))
            {
                external.Add(new NetworkIpEntry
                {
                    DeviceTag = plcFullTag,
                    Location = String.IsNullOrWhiteSpace(cabinet) ? "" : "+" + cabinet,
                    DeviceName = config.PlcName,
                    ModelOrPart = config.PlcPartNumber,
                    InterfaceName = config.PlcInterfaceName,
                    IpAddress = config.PlcIpAddress,
                    SubnetMaskOrPrefix = config.DefaultSubnetPrefix,
                    Protocol = config.PlcProtocol,
                    DetailPage = mainPage.Name,
                    IsExternal = false
                });
            }

            double rowHeight = config.RowHeightMm > 0 ? config.RowHeightMm : 8.0;
            double tableTop = top - 16.0;
            double tableBottomMin = bottom + 14.0;
            int fitFirst = Math.Max(1, Math.Min(35, Math.Min(config.FirstPageMaxRows, (int)Math.Floor((tableTop - tableBottomMin) / rowHeight) - 1)));
            int fitCont = Math.Max(1, Math.Min(35, Math.Min(config.ContinuationPageMaxRows, (int)Math.Floor((tableTop - tableBottomMin) / rowHeight) - 1)));

            var plan = PlanIpAddressTable(scanned, external, config.PageCounter, fitFirst, fitCont);
            result.Plan = plan;

            // 3. Render IP table onto /100 (right half) and any continuation pages (/100.1, ... full width).
            int globalSeq = 1;
            for (int p = 0; p < plan.Pages.Count; p++)
            {
                var slice = plan.Pages[p];
                Page targetPage = p == 0
                    ? mainPage
                    : FindOrCreateBuilderPage(
                        project,
                        plant,
                        cabinet,
                        slice.PageCounter,
                        config.PageTitle + " (续 " + p.ToString(CultureInfo.InvariantCulture) + ")",
                        DocumentTypeManager.DocumentType.Overview,
                        frame);
                if (p > 0) result.Pages.Add(targetPage);

                double pLeft = left, pBottom = bottom, pRight = right, pTop = top;
                if (p > 0)
                    ResolveDrawingArea(targetPage, 28.0, 40.0, 400.0, 268.0, out pLeft, out pBottom, out pRight, out pTop);
                double pTableTop = pTop - 16.0;
                double tLeft = p == 0 ? plcZoneRight + 10.0 : pLeft + 8.0;
                double tRight = pRight - 6.0;
                string title = p == 0
                    ? config.TableTitle
                    : config.TableTitle + " (续 " + p.ToString(CultureInfo.InvariantCulture) + ")";

                DrawIpScheduleTable(targetPage, title, slice.Rows, tLeft, tRight, pTableTop, rowHeight, ref globalSeq, plan.DuplicateIps);
            }

            return result;
        }

        private static Function TryPlacePlcOverviewMacro(Page page, PlcIpOverviewConfig config, string fullTag, PointD origin)
        {
            if (String.IsNullOrWhiteSpace(config.PlcMacroPath))
                return null;
            string resolved = config.PlcMacroPath.Trim();
            if (String.IsNullOrWhiteSpace(resolved) || !File.Exists(resolved))
                return null;

            var repType = WindowMacro.Enums.RepresentationType.MultiLine;
            if (!EplanProjectCli.HasMacroVariant(resolved, "1", config.PlcMacroVariant))
            {
                if (EplanProjectCli.HasMacroVariant(resolved, "2", config.PlcMacroVariant))
                    repType = WindowMacro.Enums.RepresentationType.Overview;
                else
                    return null;
            }

            var priorPlacements = new HashSet<string>(page.AllFirstLevelPlacements.Select(p => p.ObjectIdentifier.ToString()), StringComparer.Ordinal);
            var priorFuncs = new HashSet<string>(page.Functions.Select(f => f.ObjectIdentifier.ToString()), StringComparer.Ordinal);
            try
            {
                new Insert().WindowMacro(
                    resolved,
                    repType,
                    config.PlcMacroVariant,
                    page,
                    origin,
                    Insert.MoveKind.Absolute,
                    WindowMacro.Enums.NumerationMode.None);

                foreach (var grp in page.AllFirstLevelPlacements.OfType<Eplan.EplApi.DataModel.Group>()
                    .Where(g => !priorPlacements.Contains(g.ObjectIdentifier.ToString())).ToArray())
                    grp.DeepUnGroup();

                EplanApiToolkit.CleanMacroMetadata(
                    page.AllFirstLevelPlacements.Where(p => !priorPlacements.Contains(p.ObjectIdentifier.ToString())),
                    null,
                    null);

                var added = page.Functions.Where(f => !priorFuncs.Contains(f.ObjectIdentifier.ToString()) &&
                    !(f is ConnectionDefinitionPoint)).ToArray();
                var host = added.FirstOrDefault(f => f.IsMainFunction) ??
                    added.FirstOrDefault(f => f is PLC || f is BoxedDevice);
                if (host == null)
                    return null;

                host.Name = fullTag;
                host.IsMainFunction = config.PlcIsMainFunction;
                int plus = fullTag.IndexOf('+');
                host.VisibleName = plus >= 0 ? fullTag.Substring(plus) : fullTag;
                if (host.Name != fullTag) host.Name = fullTag;
                if (!String.IsNullOrWhiteSpace(config.PlcName))
                    host.Properties.FUNC_TEXT = Localized(config.PlcName);
                return host;
            }
            catch (BaseException)
            {
                foreach (var p in page.AllFirstLevelPlacements.Where(item => !priorPlacements.Contains(item.ObjectIdentifier.ToString())).ToArray())
                    if (p.IsValid) p.Remove();
                return null;
            }
        }

        private static void DrawIpScheduleTable(
            Page page,
            string title,
            IList<NetworkIpEntry> rows,
            double left,
            double right,
            double topY,
            double rowHeight,
            ref int sequenceNumber,
            IList<string> duplicateIps)
        {
            double width = right - left;
            // Proportions: 序号, 设备代号, 设备名称/功能, 型号/订货号, 接口, IP 地址, 详图页
            double[] ratios = { 0.055, 0.165, 0.210, 0.195, 0.095, 0.165, 0.115 };
            string[] headers = { "序号", "设备代号", "设备名称 / 功能", "型号 / 订货号", "接口", "IP 地址", "详图页" };

            var colX = new double[ratios.Length + 1];
            colX[0] = left;
            for (int c = 0; c < ratios.Length; c++)
                colX[c + 1] = c == ratios.Length - 1 ? right : colX[c] + width * ratios[c];

            var heading = AddZoneLabel(page, title ?? "全机以太网 / PROFINET IP 地址总表", new PointD(left, topY + 6.5), 2.6);
            heading.TextColorId = 0;

            int displayRows = Math.Max(1, rows.Count);
            double totalHeight = (displayRows + 1) * rowHeight;
            double bottomY = topY - totalHeight;

            var border = new G.Rectangle();
            border.Create(page);
            border.SetArea(new PointD(left, bottomY), new PointD(right, topY));
            border.Pen = new G.Pen(0, 0, 1.0, 0.26, border.Pen.LineEndType);

            for (int c = 1; c < ratios.Length; c++)
            {
                var colLine = new G.Line();
                colLine.Create(page, new PointD(colX[c], bottomY), new PointD(colX[c], topY));
                colLine.Pen = new G.Pen(0, 0, 1.0, 0.14, colLine.Pen.LineEndType);
            }

            // Header row
            var headerDivider = new G.Line();
            headerDivider.Create(page, new PointD(left, topY - rowHeight), new PointD(right, topY - rowHeight));
            headerDivider.Pen = new G.Pen(0, 0, 1.0, 0.22, headerDivider.Pen.LineEndType);

            for (int c = 0; c < headers.Length; c++)
            {
                var cell = AddZoneLabel(page, headers[c], new PointD((colX[c] + colX[c + 1]) / 2.0, topY - rowHeight / 2.0), 1.65);
                cell.Justification = G.TextBase.JustificationType.MiddleCenter;
                cell.TextColorId = 0;
            }

            if (rows.Count == 0)
            {
                var emptyNote = AddZoneLabel(page, "工程中暂未扫描到已配置 IP 地址的设备节点",
                    new PointD((left + right) / 2.0, topY - 1.5 * rowHeight), 1.6);
                emptyNote.Justification = G.TextBase.JustificationType.MiddleCenter;
                emptyNote.TextColorId = 5;
                return;
            }

            for (int r = 0; r < rows.Count; r++)
            {
                var entry = rows[r];
                double yTop = topY - (r + 1) * rowHeight;
                double yMid = yTop - rowHeight / 2.0;

                if (r > 0)
                {
                    var rule = new G.Line();
                    rule.Create(page, new PointD(left, yTop), new PointD(right, yTop));
                    rule.Pen = new G.Pen(0, 0, 1.0, 0.12, rule.Pen.LineEndType);
                }

                string ipDisplay = entry.IpAddress ?? "";
                if (!String.IsNullOrWhiteSpace(entry.SubnetMaskOrPrefix) && !ipDisplay.Contains("/"))
                    ipDisplay = ipDisplay + entry.SubnetMaskOrPrefix;

                string[] values =
                {
                    (sequenceNumber++).ToString(CultureInfo.InvariantCulture),
                    entry.DeviceTag ?? "",
                    entry.DeviceName ?? "",
                    entry.ModelOrPart ?? "",
                    entry.InterfaceName ?? "",
                    ipDisplay,
                    entry.DetailPage ?? ""
                };

                for (int c = 0; c < values.Length; c++)
                {
                    if (String.IsNullOrWhiteSpace(values[c])) continue;
                    double cellWidth = colX[c + 1] - colX[c];
                    double textHeight = FitTableCellTextHeight(values[c], cellWidth - 2.4, 1.5);
                    bool center = (c == 0 || c == 4);
                    var anchor = center
                        ? new PointD((colX[c] + colX[c + 1]) / 2.0, yMid)
                        : new PointD(colX[c] + 1.5, yMid);
                    var label = AddZoneLabel(page, values[c], anchor, textHeight);
                    label.Justification = center
                        ? G.TextBase.JustificationType.MiddleCenter
                        : G.TextBase.JustificationType.MiddleLeft;
                    label.TextColorId = 5;
                }
            }

            if (duplicateIps != null && duplicateIps.Count > 0)
            {
                var warn = AddZoneLabel(
                    page,
                    "注意：检测到重复 IP 地址冲突 — " + String.Join("; ", duplicateIps.ToArray()),
                    new PointD(left, bottomY - 3.0),
                    1.55);
                warn.TextColorId = 14;
            }
        }

        private static double FitTableCellTextHeight(string text, double maxWidthMm, double preferredHeight)
        {
            if (String.IsNullOrEmpty(text) || maxWidthMm <= 2.0)
                return preferredHeight;
            double estimatedUnits = 0;
            for (int i = 0; i < text.Length; i++)
                estimatedUnits += text[i] > 127 ? 1.15 : 0.68;
            if (estimatedUnits <= 0.1) return preferredHeight;
            double maxHeight = maxWidthMm / estimatedUnits;
            return Math.Max(1.0, Math.Min(preferredHeight, maxHeight));
        }

        /// <summary>
        /// Build the /2 declarative equipment and cable-routing overview page:
        /// black equipment outlines, dark-cyan cabinets/field boxes, dark-red orthogonal power routes
        /// with circular nodes and segment lengths, dark-cyan short-dashed weak-current/fiber routes,
        /// and a standard "符号 | 名称" legend box.
        /// </summary>
        public static RoutingOverviewResult BuildSystemRoutingOverviewPage(Project project, RoutingOverviewConfig config)
        {
            if (project == null || !project.IsValid)
                throw new ArgumentNullException("project");
            if (config == null)
                throw new ArgumentNullException("config");

            var plan = ValidateAndPlanRoutingOverview(config);

            string plant = String.IsNullOrWhiteSpace(config.Plant)
                ? ""
                : config.Plant.Trim().TrimStart('=');
            string cabinet = String.IsNullOrWhiteSpace(config.Cabinet)
                ? ""
                : config.Cabinet.Trim().TrimStart('+');
            string frame = String.IsNullOrWhiteSpace(config.Frame)
                ? "STANDARD_IEC_A4_LANDSCAPE"
                : config.Frame;

            var page = FindOrCreateBuilderPage(
                project,
                plant,
                cabinet,
                config.PageCounter,
                config.PageTitle,
                config.PageType,
                frame);

            // 0. Frame-derived outer border enclosing the verified drawing area (fallback: 18, 42, 402, 274).
            double frameLeft, frameBottom, frameRight, frameTop;
            ResolveDrawingArea(page, 18.0, 42.0, 402.0, 274.0, out frameLeft, out frameBottom, out frameRight, out frameTop);
            var outerBorder = new G.Rectangle();
            outerBorder.Create(page);
            outerBorder.SetArea(new PointD(frameLeft, frameBottom), new PointD(frameRight, frameTop));
            outerBorder.Pen = new G.Pen(0, 0, 1.0, 0.25, outerBorder.Pen.LineEndType);

            // 1. Equipment outlines.
            var equipments = config.EquipmentOutlines ?? new RoutingEquipmentOutline[0];
            foreach (var eq in equipments)
            {
                var p1 = new PointD(eq.X, eq.Y);
                var p2 = new PointD(eq.X + eq.Width, eq.Y + eq.Height);
                if (eq.Dashed)
                {
                    EplanApiToolkit.DashedRectC(page, p1, p2, eq.ColorId, eq.LineWidthMm, 2.5, 1.5);
                }
                else
                {
                    var rect = new G.Rectangle();
                    rect.Create(page);
                    rect.SetArea(p1, p2);
                    rect.Pen = new G.Pen(eq.ColorId, 0, 1.0, eq.LineWidthMm, rect.Pen.LineEndType);
                }

                string caption = String.IsNullOrWhiteSpace(eq.SymbolCode)
                    ? (eq.Name ?? "")
                    : (String.IsNullOrWhiteSpace(eq.Name) ? eq.SymbolCode : eq.SymbolCode + " " + eq.Name);
                if (!String.IsNullOrWhiteSpace(caption))
                {
                    var lbl = AddZoneLabel(page, caption,
                        new PointD(eq.X + eq.Width / 2.0, eq.Y + eq.Height / 2.0),
                        FitTableCellTextHeight(caption, eq.Width - 4.0, 2.0));
                    lbl.Justification = G.TextBase.JustificationType.MiddleCenter;
                    lbl.TextColorId = eq.ColorId == 0 ? (short)0 : (short)5;
                }
            }

            // 2. Electrical cabinets and field junction boxes (dark cyan ColorId = 134).
            var cabinets = config.Cabinets ?? new RoutingCabinetBox[0];
            foreach (var cab in cabinets)
            {
                var p1 = new PointD(cab.X, cab.Y);
                var p2 = new PointD(cab.X + cab.Width, cab.Y + cab.Height);
                if (cab.IsFieldBox)
                {
                    EplanApiToolkit.DashedRectC(page, p1, p2, cab.ColorId, cab.LineWidthMm, 2.5, 1.5);
                }
                else
                {
                    var rect = new G.Rectangle();
                    rect.Create(page);
                    rect.SetArea(p1, p2);
                    rect.Pen = new G.Pen(cab.ColorId, 0, 1.0, cab.LineWidthMm, rect.Pen.LineEndType);
                }

                string code = (cab.SymbolCode ?? "").Trim();
                string name = (cab.Name ?? "").Trim();
                if (code.Length > 0 && name.Length > 0)
                {
                    var tCode = AddZoneLabel(page, code, new PointD(cab.X + cab.Width / 2.0, cab.Y + cab.Height * 0.64),
                        FitTableCellTextHeight(code, cab.Width - 3.0, 1.9));
                    tCode.Justification = G.TextBase.JustificationType.MiddleCenter;
                    tCode.TextColorId = cab.ColorId;
                    var tName = AddZoneLabel(page, name, new PointD(cab.X + cab.Width / 2.0, cab.Y + cab.Height * 0.34),
                        FitTableCellTextHeight(name, cab.Width - 3.0, 1.55));
                    tName.Justification = G.TextBase.JustificationType.MiddleCenter;
                    tName.TextColorId = 5;
                }
                else if (code.Length > 0 || name.Length > 0)
                {
                    string single = code.Length > 0 ? code : name;
                    var tSingle = AddZoneLabel(page, single, new PointD(cab.X + cab.Width / 2.0, cab.Y + cab.Height / 2.0),
                        FitTableCellTextHeight(single, cab.Width - 3.0, 1.8));
                    tSingle.Justification = G.TextBase.JustificationType.MiddleCenter;
                    tSingle.TextColorId = cab.ColorId;
                }
            }

            // 3. Orthogonal dark-red power routes and dark-cyan short-dashed weak-current/fiber routes.
            foreach (var seg in plan.Segments)
            {
                var p1 = new PointD(seg.Start.X, seg.Start.Y);
                var p2 = new PointD(seg.End.X, seg.End.Y);
                if (seg.Kind == RoutingPathKind.Power)
                {
                    var line = new G.Line();
                    line.Create(page, p1, p2);
                    line.Pen = new G.Pen(seg.ColorId, 0, 1.0, seg.LineWidthMm, line.Pen.LineEndType);
                }
                else
                {
                    EplanApiToolkit.DashedLineC(page, p1, p2, seg.ColorId, seg.LineWidthMm, seg.DashMm, seg.GapMm);
                }

                if (!String.IsNullOrWhiteSpace(seg.LabelText))
                {
                    var lbl = AddZoneLabel(page, seg.LabelText, new PointD(seg.LabelAnchor.X, seg.LabelAnchor.Y), 1.55);
                    if (seg.Horizontal)
                    {
                        lbl.Justification = seg.LabelAnchor.Y >= seg.Start.Y
                            ? G.TextBase.JustificationType.BottomCenter
                            : G.TextBase.JustificationType.TopCenter;
                    }
                    else
                    {
                        lbl.Justification = seg.LabelAnchor.X >= seg.Start.X
                            ? G.TextBase.JustificationType.MiddleLeft
                            : G.TextBase.JustificationType.MiddleRight;
                    }
                    lbl.TextColorId = seg.ColorId;
                }
            }

            // 4. Concentric circular nodes on power routing junctions/corners.
            foreach (var node in plan.PowerNodes)
            {
                var center = new PointD(node.X, node.Y);
                var outer = new G.Arc();
                outer.Create(page);
                outer.SetCircle(center, 1.8);
                outer.Pen = new G.Pen(14, 0, 1.0, 0.28, outer.Pen.LineEndType);

                var inner = new G.Arc();
                inner.Create(page);
                inner.SetCircle(center, 0.4);
                inner.Pen = new G.Pen(14, 0, 1.0, 0.24, inner.Pen.LineEndType);
            }

            // 5. Standard "符号 | 名称" legend box.
            double legendBoxLeft = config.LegendOriginX;
            if (plan.LegendRows.Count > 0)
                legendBoxLeft = DrawRoutingLegendBox(page, config, plan.LegendRows, frameLeft, frameBottom, frameRight, frameTop);

            // 6. Optional bordered summary & footnote box.
            if (config.Notes != null && config.Notes.Length > 0)
            {
                var cleanNotes = config.Notes.Where(n => !String.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).ToArray();
                if (cleanNotes.Length > 0)
                {
                    double boxLeft = frameLeft + 6.0;
                    double boxRight = Math.Min(legendBoxLeft - 6.0, frameLeft + 206.0);
                    if (boxRight - boxLeft < 60.0) boxRight = Math.Min(frameRight - 6.0, boxLeft + 110.0);
                    double boxBottom = frameBottom + 3.0;
                    double headerBand = 5.6;
                    double boxTop = boxBottom + headerBand + cleanNotes.Length * 4.2 + 2.6;
                    var noteBorder = new G.Rectangle();
                    noteBorder.Create(page);
                    noteBorder.SetArea(new PointD(boxLeft, boxBottom), new PointD(boxRight, boxTop));
                    noteBorder.Pen = new G.Pen(0, 0, 1.0, 0.18, noteBorder.Pen.LineEndType);
                    var noteDiv = new G.Line();
                    noteDiv.Create(page, new PointD(boxLeft, boxTop - headerBand), new PointD(boxRight, boxTop - headerBand));
                    noteDiv.Pen = new G.Pen(7, 0, 1.0, 0.13, noteDiv.Pen.LineEndType);
                    var noteTitle = AddZoneLabel(page, "走线与敷设说明", new PointD(boxLeft + 2.5, boxTop - 1.6), 1.55);
                    noteTitle.Justification = G.TextBase.JustificationType.TopLeft;
                    noteTitle.TextColorId = 0;

                    double noteY = boxTop - headerBand - 1.8;
                    for (int i = 0; i < cleanNotes.Length; i++)
                    {
                        var note = AddZoneLabel(page, cleanNotes[i], new PointD(boxLeft + 2.5, noteY - i * 4.2), 1.4);
                        note.Justification = G.TextBase.JustificationType.TopLeft;
                        note.TextColorId = 5;
                    }
                }
            }

            return new RoutingOverviewResult
            {
                Page = page,
                Plan = plan,
                EquipmentCount = equipments.Length,
                CabinetCount = cabinets.Length,
                PowerSegmentCount = plan.PowerSegmentCount,
                ControlSegmentCount = plan.ControlSegmentCount,
                NodeCount = plan.PowerNodes.Count,
                LegendRowCount = plan.LegendRows.Count
            };
        }

        private static double DrawRoutingLegendBox(
            Page page,
            RoutingOverviewConfig config,
            IList<RoutingLegendRow> rows,
            double frameLeft,
            double frameBottom,
            double frameRight,
            double frameTop)
        {
            double col1 = config.LegendCol1WidthMm;
            double col2 = config.LegendCol2WidthMm;
            double rowH = config.LegendRowHeightMm;
            double totalW = col1 + col2;
            double totalH = (rows.Count + 1) * rowH;
            double tx = config.LegendOriginX;
            double ty = config.LegendTopY;
            if (tx + totalW > frameRight - 2.0)
                tx = Math.Max(frameLeft + 2.0, frameRight - 2.0 - totalW);
            if (tx < frameLeft + 2.0)
                tx = frameLeft + 2.0;
            if (ty > frameTop - 2.0)
                ty = frameTop - 2.0;
            if (ty - totalH < frameBottom + 2.0)
                ty = Math.Min(frameTop - 2.0, frameBottom + 2.0 + totalH);

            var border = new G.Rectangle();
            border.Create(page);
            border.SetArea(new PointD(tx, ty - totalH), new PointD(tx + col1 + col2, ty));
            border.Pen = new G.Pen(0, 0, 1.0, 0.24, border.Pen.LineEndType);

            var divider = new G.Line();
            divider.Create(page, new PointD(tx + col1, ty - totalH), new PointD(tx + col1, ty));
            divider.Pen = new G.Pen(0, 0, 1.0, 0.20, divider.Pen.LineEndType);

            var hdr1 = AddZoneLabel(page, config.LegendCol1Header ?? "符号", new PointD(tx + col1 / 2.0, ty - rowH / 2.0), 1.65);
            hdr1.Justification = G.TextBase.JustificationType.MiddleCenter;
            hdr1.TextColorId = 0;

            var hdr2 = AddZoneLabel(page, config.LegendCol2Header ?? "名称", new PointD(tx + col1 + col2 / 2.0, ty - rowH / 2.0), 1.65);
            hdr2.Justification = G.TextBase.JustificationType.MiddleCenter;
            hdr2.TextColorId = 0;

            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                double yLine = ty - (i + 1) * rowH;
                var rule = new G.Line();
                rule.Create(page, new PointD(tx, yLine), new PointD(tx + col1 + col2, yLine));
                rule.Pen = new G.Pen(0, 0, 1.0, i == 0 ? 0.22 : 0.14, rule.Pen.LineEndType);

                double cy = yLine - rowH / 2.0;
                if (row.LineKind == RoutingLegendLineKind.PowerLine)
                {
                    var sample = new G.Line();
                    sample.Create(page, new PointD(tx + 4.0, cy), new PointD(tx + col1 - 4.0, cy));
                    sample.Pen = new G.Pen(14, 0, 1.0, 0.32, sample.Pen.LineEndType);
                    var node = new G.Arc();
                    node.Create(page);
                    node.SetCircle(new PointD(tx + col1 / 2.0, cy), 1.2);
                    node.Pen = new G.Pen(14, 0, 1.0, 0.24, node.Pen.LineEndType);
                }
                else if (row.LineKind == RoutingLegendLineKind.ControlDashedLine)
                {
                    EplanApiToolkit.DashedLineC(page, new PointD(tx + 4.0, cy), new PointD(tx + col1 - 4.0, cy), 134, 0.22, 2.2, 1.3);
                }
                else
                {
                    var c1 = AddZoneLabel(page, row.Symbol ?? "", new PointD(tx + col1 / 2.0, cy),
                        FitTableCellTextHeight(row.Symbol ?? "", col1 - 3.0, 1.45));
                    c1.Justification = G.TextBase.JustificationType.MiddleCenter;
                    c1.TextColorId = (row.LineKind == RoutingLegendLineKind.CabinetBox || row.LineKind == RoutingLegendLineKind.FieldBox)
                        ? (short)134
                        : (short)5;
                }

                var c2 = AddZoneLabel(page, row.Name ?? "", new PointD(tx + col1 + 2.2, cy),
                    FitTableCellTextHeight(row.Name ?? "", col2 - 3.5, 1.45));
                c2.Justification = G.TextBase.JustificationType.MiddleLeft;
                c2.TextColorId = 5;
            }
            return tx;
        }

        private static Page FindOrCreateBuilderPage(
            Project project,
            string plant,
            string location,
            string counter,
            string title,
            DocumentTypeManager.DocumentType type,
            string frame)
        {
            string expectedName = (!String.IsNullOrWhiteSpace(plant) ? "=" + plant.Trim().TrimStart('=') : "") +
                (!String.IsNullOrWhiteSpace(location) ? "+" + location.Trim().TrimStart('+') : "") +
                "/" + counter.Trim();
            var existing = project.Pages.FirstOrDefault(p => p != null && p.IsValid &&
                String.Equals(p.Name, expectedName, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
                return existing;
            return CreatePage(project, plant, location, counter, title, type, frame);
        }

        private static void ResolveDrawingArea(
            Page page,
            double fallbackLeft,
            double fallbackBottom,
            double fallbackRight,
            double fallbackTop,
            out double left,
            out double bottom,
            out double right,
            out double top)
        {
            double[] bounds = null;
            try { bounds = EplanProjectCli.VerifiedDrawingBounds(page); }
            catch (BaseException) { bounds = null; }
            catch (InvalidOperationException) { bounds = null; }

            if (bounds != null && bounds.Length == 4 && bounds[2] > bounds[0] + 40.0 && bounds[3] > bounds[1] + 40.0)
            {
                left = bounds[0];
                bottom = bounds[1];
                right = bounds[2];
                top = bounds[3];
            }
            else
            {
                left = fallbackLeft;
                bottom = fallbackBottom;
                right = fallbackRight;
                top = fallbackTop;
            }
        }

        private static double InterCabSnapToGrid(double value, double grid)
        {
            return Math.Round(value / grid, MidpointRounding.AwayFromZero) * grid;
        }

        private static string StripPinSuffix(string fullTag)
        {
            if (String.IsNullOrEmpty(fullTag)) return "";
            int colon = fullTag.IndexOf(':');
            return colon >= 0 ? fullTag.Substring(0, colon) : fullTag;
        }

        private static string SafeReadFuncProp(Func<object> reader)
        {
            try { return Convert.ToString(reader(), CultureInfo.InvariantCulture) ?? ""; }
            catch (EmptyPropertyException) { return ""; }
            catch (PropertyNotFoundException) { return ""; }
            catch (NullReferenceException) { return ""; }
        }

        private static string InferProtocolName(string iface, string desc, string part)
        {
            string joined = (iface + " " + desc + " " + part).ToUpperInvariant();
            if (joined.Contains("PROFINET") || joined.Contains(" PN")) return "PROFINET";
            if (joined.Contains("ETHERCAT")) return "EtherCAT";
            if (joined.Contains("MODBUS")) return "Modbus TCP";
            if (joined.Contains("ETHERNET/IP") || joined.Contains("EIP")) return "EtherNet/IP";
            return "Ethernet";
        }
    }
}
