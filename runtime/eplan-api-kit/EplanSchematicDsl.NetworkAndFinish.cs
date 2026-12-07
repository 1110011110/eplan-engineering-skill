using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Web.Script.Serialization;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using G = Eplan.EplApi.DataModel.Graphics;
using DocumentType = Eplan.EplApi.DataModel.DocumentTypeManager.DocumentType;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        public enum SwitchPortDistribution
        {
            Empty,
            Bilateral,
            RightOnly,
            LeftOnly
        }

        public sealed class SwitchRectBounds
        {
            public SwitchRectBounds() { }

            public SwitchRectBounds(double left, double bottom, double right, double top)
            {
                Left = left;
                Bottom = bottom;
                Right = right;
                Top = top;
            }

            public double Left { get; set; }
            public double Bottom { get; set; }
            public double Right { get; set; }
            public double Top { get; set; }
            public double Width { get { return Right - Left; } }
            public double Height { get { return Top - Bottom; } }
            public double CenterX { get { return (Left + Right) / 2.0; } }
            public double CenterY { get { return (Bottom + Top) / 2.0; } }
        }

        public sealed class SwitchPowerFeedSpec
        {
            public string PinName { get; set; }
            public string RoleLabel { get; set; }
            public string NetName { get; set; }
            public bool IsStarSource { get; set; }
        }

        public sealed class SwitchStationLinkSpec
        {
            public SwitchStationLinkSpec()
            {
                CableType = "IE TP Cat 6A";
                CableLength = "3";
                CableWireCount = 8;
                CableDescription = "PROFINET";
                CableCoreId = "ETH";
                PeerArticleVariant = "1";
                CableArticleVariant = "1";
            }

            public string SwitchPort { get; set; }
            public string PeerTag { get; set; }
            public string PeerDescription { get; set; }
            public string PeerPartNumber { get; set; }
            public string PeerArticleVariant { get; set; }
            public string PeerPort { get; set; }
            public string IpAddress { get; set; }
            public string PeerNote { get; set; }
            public string CableTag { get; set; }
            public string CableType { get; set; }
            public string CableLength { get; set; }
            public int CableWireCount { get; set; }
            public string CableDescription { get; set; }
            public string CableCoreId { get; set; }
            public string CablePartNumber { get; set; }
            public string CableArticleVariant { get; set; }
            public Page OverviewPage { get; set; }
            public PointD? OverviewPoint { get; set; }
            public bool IsPeerMainFunction { get; set; }
        }

        public sealed class SwitchTopologyConfig
        {
            public SwitchTopologyConfig()
            {
                SwitchDescription = "工业以太网交换机";
                SwitchArticleVariant = "1";
                Links = new List<SwitchStationLinkSpec>();
                PowerFeeds = new List<SwitchPowerFeedSpec>();
                FallbackPowerDirection = PinBase.Directions.Down;
                AllowProceduralFallback = false;
                UseR05CardStyle = true;
            }

            public string SwitchTag { get; set; }
            public string SwitchDescription { get; set; }
            public string SwitchModelCaption { get; set; }
            public string SwitchPartNumber { get; set; }
            public string SwitchArticleVariant { get; set; }
            public int? PreferredMacroVariant { get; set; }
            public string MacroDirectory { get; set; }
            public string PowerStripLabel { get; set; }
            public string FallbackMacroPath { get; set; }
            public string FallbackAnchorsJsonPath { get; set; }
            public PointD? AreaBottomLeft { get; set; }
            public PointD? AreaTopRight { get; set; }
            public double GridMm { get; set; }
            public IList<SwitchStationLinkSpec> Links { get; set; }
            public IList<SwitchPowerFeedSpec> PowerFeeds { get; set; }
            public EplanApiToolkit.CableCoreMap CoreMap { get; set; }
            public SwitchPortDistribution? FallbackPortDistribution { get; set; }
            public PinBase.Directions FallbackPowerDirection { get; set; }
            public bool AllowProceduralFallback { get; set; }
            public bool UseR05CardStyle { get; set; }
        }

        public sealed class SwitchPortSnapshot
        {
            public SwitchPortSnapshot() { }

            public SwitchPortSnapshot(string name, double x, double y, PinBase.Directions direction,
                bool isPowerPin = false, string symbolName = null)
            {
                Name = name;
                X = x;
                Y = y;
                Direction = direction;
                IsPowerPin = isPowerPin;
                SymbolName = symbolName;
            }

            public string Name { get; set; }
            public double X { get; set; }
            public double Y { get; set; }
            public PinBase.Directions Direction { get; set; }
            public bool IsPowerPin { get; set; }
            public string SymbolName { get; set; }
        }

        public sealed class SwitchGeometrySnapshot
        {
            public SwitchGeometrySnapshot()
            {
                BodyBounds = new SwitchRectBounds();
                NetworkPorts = new List<SwitchPortSnapshot>();
                PowerPins = new List<SwitchPortSnapshot>();
                SilkscreenPortAnchors = new Dictionary<string, PointD>(StringComparer.OrdinalIgnoreCase);
                GridMm = 4.0;
            }

            public SwitchRectBounds BodyBounds { get; set; }
            public PointD MacroOrigin { get; set; }
            public List<SwitchPortSnapshot> NetworkPorts { get; set; }
            public List<SwitchPortSnapshot> PowerPins { get; set; }
            public double GridMm { get; set; }
            public bool IsFixedInPlace { get; set; }
            internal int GraphicPlacementCount { get; set; }
            internal Dictionary<string, PointD> SilkscreenPortAnchors { get; set; }
        }

        public sealed class PlannedStationLink
        {
            public SwitchStationLinkSpec Spec { get; set; }
            public string SwitchPort { get; set; }
            public PinBase.Directions SwitchPortDirection { get; set; }
            public PointD SwitchPinPoint { get; set; }
            public PointD PeerPinPoint { get; set; }
            public PinBase.Directions PeerPortDirection { get; set; }
            public SwitchRectBounds StationBox { get; set; }
            public PointD[] RouteVertices { get; set; }
            public PointD CableCrossingPoint { get; set; }
            public PointD CableStartPoint { get; set; }
            public PointD CableEndPoint { get; set; }
        }

        public sealed class PlannedPowerFeed
        {
            public SwitchPowerFeedSpec Spec { get; set; }
            public string PinName { get; set; }
            public PinBase.Directions PinDirection { get; set; }
            public PointD PinPoint { get; set; }
            public PointD InterruptionPoint { get; set; }
            public PinBase.Directions InterruptionDirection { get; set; }
            public PointD[] RouteVertices { get; set; }
            public SwitchRectBounds LabelBounds { get; set; }
        }

        public sealed class PlannedSwitchLayout
        {
            public PlannedSwitchLayout()
            {
                StationLinks = new List<PlannedStationLink>();
                PowerFeeds = new List<PlannedPowerFeed>();
            }

            public SwitchPortDistribution PortDistribution { get; set; }
            public SwitchRectBounds PlannedBodyBounds { get; set; }
            public PointD TargetMacroOrigin { get; set; }
            public double DeltaX { get; set; }
            public double DeltaY { get; set; }
            public List<PlannedStationLink> StationLinks { get; set; }
            public List<PlannedPowerFeed> PowerFeeds { get; set; }
        }

        public sealed class CableCoreCrossing
        {
            public CableCoreCrossing() { }

            public CableCoreCrossing(PointD location, string coreId)
            {
                Location = location;
                CoreId = coreId;
            }

            public PointD Location { get; set; }
            public string CoreId { get; set; }
        }

        public sealed class CableCrossingSpec
        {
            public CableCrossingSpec()
            {
                IsMain = true;
                ArticleVariant = "1";
                Crossings = new List<CableCoreCrossing>();
            }

            public string FullTag { get; set; }
            public PointD Start { get; set; }
            public PointD End { get; set; }
            public bool IsMain { get; set; }
            public string CableType { get; set; }
            public string Length { get; set; }
            public int WireCount { get; set; }
            public string Description { get; set; }
            public string PartNumber { get; set; }
            public string ArticleVariant { get; set; }
            public List<CableCoreCrossing> Crossings { get; set; }
            public EplanApiToolkit.CableCoreMap CoreMap { get; set; }
        }

        public sealed class FinishProjectOptions
        {
            public FinishProjectOptions()
            {
                AutoBalanceInterruptions = true;
                ThrowOnUnpairedInterruptions = false;
                GenerateConnections = true;
                GenerateAllConnections = true;
                ApplyPendingCableCrossings = true;
                ApplyLocationPrefix = true;
                NormalizeWireLabelsAndColors = true;
            }

            public bool AutoBalanceInterruptions { get; set; }
            public bool ThrowOnUnpairedInterruptions { get; set; }
            public bool GenerateConnections { get; set; }
            public bool GenerateAllConnections { get; set; }
            public bool ApplyPendingCableCrossings { get; set; }
            public bool ApplyLocationPrefix { get; set; }
            public bool NormalizeWireLabelsAndColors { get; set; }
            public IEnumerable<Page> LocationPrefixPages { get; set; }
            public Page NormalizeScopePage { get; set; }
            public EplanApiToolkit.CableCoreMap CableCores { get; set; }
            public Func<Connection, string> ColorForIndividualWire { get; set; }
            public Func<Cable, bool> IsNetworkCable { get; set; }
        }

        /// <summary>
        /// Pure geometry layout planner for brand-agnostic industrial Ethernet switches.
        /// Adapts automatically to bilateral vs unilateral ports and Down/Up/Left/Right power pins.
        /// </summary>
        public static PlannedSwitchLayout PlanSwitchTopologyLayout(SwitchGeometrySnapshot geometry,
            IList<SwitchStationLinkSpec> links, IList<SwitchPowerFeedSpec> powerFeeds,
            double areaLeft, double areaBottom, double areaRight, double areaTop)
        {
            return NetworkFinishCore.PlanSwitchTopologyLayout(geometry, links, powerFeeds,
                areaLeft, areaBottom, areaRight, areaTop);
        }

        /// <summary>
        /// Places a brand-agnostic industrial Ethernet switch (RT=1 article macro -> fallback macro ->
        /// adaptive vector box), power feeds, station boxes, paired Circuit/Overview RJ45 ports, and Cat 6A cables.
        /// </summary>
        public static CircuitBlockResult AddEthernetSwitchTopology(Page page, SwitchTopologyConfig config)
        {
            return NetworkFinishCore.AddEthernetSwitchTopology(page, config);
        }

        /// <summary>
        /// Draws a native CABDL cable definition and registers all expected core crossings so
        /// ApplyPendingCableCrossings can bind the native CDPs after Generate().Connections.
        /// </summary>
        public static Cable AddCableWithCores(Page page, CableCrossingSpec spec)
        {
            return NetworkFinishCore.AddCableWithCores(page, spec);
        }

        /// <summary>
        /// Binds every registered cable crossing CDP on the project after connections are generated.
        /// Throws InvalidDataException with diagnostics if even a single core crossing is missing or ambiguous.
        /// </summary>
        public static int ApplyPendingCableCrossings(Project project)
        {
            return NetworkFinishCore.ApplyPendingCableCrossings(project);
        }

        /// <summary>Clears any pending cable crossings registered for the specified project.</summary>
        public static void ClearPendingCableCrossings(Project project)
        {
            NetworkFinishCore.ClearPendingCableCrossings(project);
        }

        /// <summary>
        /// Assigns feed-through/N/PE terminal parts (with CannotAddArticleException fallback),
        /// normalizes terminal number labels, and creates a single-label TDEF strip definition without redundant '='.
        /// </summary>
        public static TerminalStrip FinalizeTerminalStrip(Page page, string stripTag, IEnumerable<Terminal> terminals,
            string feedPart = null, string neutralPart = null, string earthPart = null)
        {
            return NetworkFinishCore.FinalizeTerminalStrip(page, stripTag, terminals, feedPart, neutralPart, earthPart);
        }

        /// <summary>
        /// Overload that also assigns a localized strip description on the native TDEF definition so
        /// panel legends display the strip purpose instead of falling back to the first terminal text.
        /// </summary>
        public static TerminalStrip FinalizeTerminalStrip(Page page, string stripTag, IEnumerable<Terminal> terminals,
            string feedPart, string neutralPart, string earthPart, string stripDescription)
        {
            var strip = NetworkFinishCore.FinalizeTerminalStrip(page, stripTag, terminals, feedPart, neutralPart, earthPart);
            NetworkFinishCore.SetStripDescriptionIfMissing(strip, stripDescription);
            return strip;
        }

        /// <summary>
        /// Places a native cyan dashed location box with a single non-duplicated '+location' tag and zone caption.
        /// </summary>
        public static LocationBox AddFieldLocationBox(Page page, string plant, string location,
            PointD bottomLeft, PointD topRight, string caption)
        {
            return NetworkFinishCore.AddFieldLocationBox(page, plant, location, bottomLeft, topRight, caption);
        }

        /// <summary>
        /// Runs the complete end-of-builder pipeline:
        /// AutoBalanceInterruptionStars -> Generate().Connections -> ApplyPendingCableCrossings -> ApplyLocationPrefixToVisibleNames -> NormalizeWireLabelsAndColors.
        /// </summary>
        public static void FinishProject(Project project, FinishProjectOptions options = null)
        {
            NetworkFinishCore.FinishProject(project, options);
        }

        private static class NetworkFinishCore
        {
            private const double CoordinateTolerance = 0.001;

            private sealed class PendingCableCrossing
            {
                public Page Page;
                public Cable Cable;
                public string CableName;
                public string CableVisibleName;
                public PointD Location;
                public string CoreId;
                public EplanApiToolkit.CableCoreMap CoreMap;
            }

            private sealed class PendingProjectState
            {
                public readonly List<PendingCableCrossing> Crossings = new List<PendingCableCrossing>();
                public readonly List<TerminalStrip> FinalizedStrips = new List<TerminalStrip>();
                public readonly EplanApiToolkit.CableCoreMap DefaultCoreMap = new EplanApiToolkit.CableCoreMap();
                public bool HasDefaultCores;
            }

            private static readonly object StateLock = new object();
            private static readonly ConditionalWeakTable<Project, PendingProjectState> ProjectStates =
                new ConditionalWeakTable<Project, PendingProjectState>();
            private static readonly Dictionary<string, PendingProjectState> KeyedProjectStates =
                new Dictionary<string, PendingProjectState>(StringComparer.OrdinalIgnoreCase);

            private sealed class MatchedLink
            {
                public int InputIndex;
                public SwitchStationLinkSpec Spec;
                public SwitchPortSnapshot Port;
                public PinBase.Directions Direction;
            }

            private sealed class MatchedPower
            {
                public int InputIndex;
                public SwitchPowerFeedSpec Spec;
                public SwitchPortSnapshot Pin;
                public PinBase.Directions Direction;
            }

            private sealed class PowerProfile
            {
                public double DownClearance;
                public double UpClearance;
                public double LeftClearance;
                public double RightClearance;
                public double UpDownOverhangLeft;
                public double UpDownOverhangRight;
                public double LeftRightOverhangBottom;
                public double LeftRightOverhangTop;
                public bool Compact;
            }

            private sealed class AnchorRow
            {
                public string port;
                public string side;
                public double x;
                public double y;
            }

            private sealed class PowerAnchorRow
            {
                public string pin;
                public string side;
                public double x;
                public double y;
            }

            private sealed class FallbackMacroAnchors
            {
                public double WidthMm;
                public double HeightMm;
                public int Variant;
                public List<AnchorRow> Ports = new List<AnchorRow>();
                public List<PowerAnchorRow> PowerPins = new List<PowerAnchorRow>();
            }

            private sealed class PlacedSwitchResult
            {
                public Function Host;
                public SwitchGeometrySnapshot Geometry;
                public PlannedSwitchLayout Layout;
                public readonly Dictionary<string, Function> PortFunctions =
                    new Dictionary<string, Function>(StringComparer.OrdinalIgnoreCase);
                public readonly Dictionary<string, Function> PowerFunctions =
                    new Dictionary<string, Function>(StringComparer.OrdinalIgnoreCase);
                public bool FromVendorMacro;
                public bool IsVectorFallback;
            }

            private static string ResolveProjectStateKey(Project project)
            {
                if (project == null) return null;
                try
                {
                    var prop = FindScalarProperty(project.GetType(), "ProjectLinkFilePath");
                    if (prop != null && prop.CanRead)
                    {
                        var val = prop.GetValue(project, null) as string;
                        if (!String.IsNullOrWhiteSpace(val))
                            return Path.GetFullPath(val.Trim());
                    }
                }
                catch (BaseException) { }
                catch (InvalidOperationException) { }
                catch (NotSupportedException) { }
                catch (IOException) { }
                catch (ArgumentException) { }
                catch (AmbiguousMatchException) { }
                catch (System.Reflection.TargetInvocationException) { }
                return null;
            }

            private static PendingProjectState GetOrCreateState(Project project)
            {
                string key = ResolveProjectStateKey(project);
                if (!String.IsNullOrEmpty(key))
                {
                    lock (StateLock)
                    {
                        PendingProjectState state;
                        if (!KeyedProjectStates.TryGetValue(key, out state))
                        {
                            state = new PendingProjectState();
                            KeyedProjectStates[key] = state;
                        }
                        return state;
                    }
                }
                return ProjectStates.GetOrCreateValue(project);
            }

            private static PendingProjectState TryGetState(Project project)
            {
                string key = ResolveProjectStateKey(project);
                if (!String.IsNullOrEmpty(key))
                {
                    lock (StateLock)
                    {
                        PendingProjectState state;
                        return KeyedProjectStates.TryGetValue(key, out state) ? state : null;
                    }
                }
                PendingProjectState weakState;
                return ProjectStates.TryGetValue(project, out weakState) ? weakState : null;
            }

            private static void RemoveProjectState(Project project)
            {
                string key = ResolveProjectStateKey(project);
                if (!String.IsNullOrEmpty(key))
                {
                    lock (StateLock)
                    {
                        KeyedProjectStates.Remove(key);
                    }
                }
            }

            private static bool IsFinite(double value)
            {
                return !Double.IsNaN(value) && !Double.IsInfinity(value);
            }

            private static bool IsFinitePoint(PointD point)
            {
                return IsFinite(point.X) && IsFinite(point.Y);
            }

            private static double Snap(double value, double grid)
            {
                return Math.Round(value / grid, MidpointRounding.AwayFromZero) * grid;
            }

            private static double SnapUp(double value, double grid)
            {
                double ticks = value / grid;
                double rounded = Math.Round(ticks);
                if (Math.Abs(ticks - rounded) < 1e-9) return rounded * grid;
                return Math.Ceiling(ticks) * grid;
            }

            private static double SnapDown(double value, double grid)
            {
                double ticks = value / grid;
                double rounded = Math.Round(ticks);
                if (Math.Abs(ticks - rounded) < 1e-9) return rounded * grid;
                return Math.Floor(ticks) * grid;
            }

            private static bool RectsOverlap(SwitchRectBounds a, SwitchRectBounds b, double margin)
            {
                if (a == null || b == null) return false;
                return a.Left < b.Right + margin && a.Right + margin > b.Left &&
                    a.Bottom < b.Top + margin && a.Top + margin > b.Bottom;
            }

            private static bool SegmentsTouch(PointD a, PointD b, PointD c, PointD d)
            {
                return Math.Max(Math.Min(a.X, b.X), Math.Min(c.X, d.X)) <=
                    Math.Min(Math.Max(a.X, b.X), Math.Max(c.X, d.X)) + CoordinateTolerance &&
                    Math.Max(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)) <=
                    Math.Min(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)) + CoordinateTolerance;
            }

            private static bool RoutesTouch(PointD[] first, PointD[] second)
            {
                if (first == null || second == null) return false;
                for (int i = 1; i < first.Length; i++)
                    for (int j = 1; j < second.Length; j++)
                        if (SegmentsTouch(first[i - 1], first[i], second[j - 1], second[j]))
                            return true;
                return false;
            }

            private static string ShortVisibleTag(string fullTag)
            {
                if (String.IsNullOrWhiteSpace(fullTag)) return "";
                string trimmed = fullTag.Trim();
                int plus = trimmed.IndexOf('+');
                if (plus >= 0) return trimmed.Substring(plus);
                int dash = trimmed.IndexOf('-');
                if (dash >= 0) return trimmed.Substring(dash);
                return trimmed.TrimStart('=');
            }

            private static string SafePropString(PropertyValue value)
            {
                try
                {
                    if (value == null || value.IsEmpty) return "";
                    return value.ToString() ?? "";
                }
                catch (EmptyPropertyException) { return ""; }
                catch (PropertyNotFoundException) { return ""; }
                catch (BaseException) { return ""; }
                catch (NullReferenceException) { return ""; }
            }

            private static string SafeReadString(Func<string> getter)
            {
                try { return getter() ?? ""; }
                catch (EmptyPropertyException) { return ""; }
                catch (PropertyNotFoundException) { return ""; }
                catch (BaseException) { return ""; }
                catch (NullReferenceException) { return ""; }
            }

            private static PointD PinAbsolute(Function function, int index)
            {
                PointD offset = function.Pins[index].Location;
                return new PointD(function.Location.X + offset.X, function.Location.Y + offset.Y);
            }

            private static PinBase.Directions InferHorizontalDirection(SwitchPortSnapshot port, SwitchRectBounds body)
            {
                if (port.Direction == PinBase.Directions.Left || port.Direction == PinBase.Directions.Right)
                    return port.Direction;
                if (port.Direction == PinBase.Directions.Undefined)
                    return Math.Abs(port.X - body.Left) <= Math.Abs(port.X - body.Right)
                        ? PinBase.Directions.Left : PinBase.Directions.Right;
                throw new ArgumentException("Switch network port '" + port.Name +
                    "' must face Left or Right (got " + port.Direction + ").");
            }

            private static PinBase.Directions InferPowerDirection(SwitchPortSnapshot pin, SwitchRectBounds body)
            {
                if (pin.Direction == PinBase.Directions.Down || pin.Direction == PinBase.Directions.Up ||
                    pin.Direction == PinBase.Directions.Left || pin.Direction == PinBase.Directions.Right)
                    return pin.Direction;
                double dDown = Math.Abs(pin.Y - body.Bottom);
                double dUp = Math.Abs(pin.Y - body.Top);
                double dLeft = Math.Abs(pin.X - body.Left);
                double dRight = Math.Abs(pin.X - body.Right);
                double best = Math.Min(Math.Min(dDown, dUp), Math.Min(dLeft, dRight));
                if (best == dDown) return PinBase.Directions.Down;
                if (best == dUp) return PinBase.Directions.Up;
                if (best == dLeft) return PinBase.Directions.Left;
                return PinBase.Directions.Right;
            }

            private static PinBase.Directions OppositeDirection(PinBase.Directions direction)
            {
                switch (direction)
                {
                    case PinBase.Directions.Left: return PinBase.Directions.Right;
                    case PinBase.Directions.Right: return PinBase.Directions.Left;
                    case PinBase.Directions.Up: return PinBase.Directions.Down;
                    case PinBase.Directions.Down: return PinBase.Directions.Up;
                    default: throw new ArgumentOutOfRangeException("direction");
                }
            }

            private static double[] ComputePowerTargets(double[] positions, double minSpacing, double grid,
                double minOutwardFan = 0.0)
            {
                int count = positions.Length;
                var targets = new double[count];
                if (count == 0) return targets;
                if (count == 1)
                {
                    targets[0] = positions[0];
                    return targets;
                }
                bool tightlySpaced = false;
                bool alreadySpaced = true;
                for (int i = 1; i < count; i++)
                {
                    double gap = positions[i] - positions[i - 1];
                    if (gap <= 10.0 + CoordinateTolerance) tightlySpaced = true;
                    if (gap < minSpacing - CoordinateTolerance) alreadySpaced = false;
                }
                if (alreadySpaced && !(minOutwardFan > CoordinateTolerance && tightlySpaced))
                {
                    Array.Copy(positions, targets, count);
                    return targets;
                }
                double effectiveFan = tightlySpaced ? minOutwardFan : 0.0;
                if (count % 2 == 1)
                {
                    int mid = count / 2;
                    targets[mid] = positions[mid];
                    for (int i = mid - 1; i >= 0; i--)
                    {
                        double fanLimit = effectiveFan > 0.0 ? positions[i] - effectiveFan : positions[i];
                        double desired = Math.Min(fanLimit, targets[i + 1] - minSpacing);
                        targets[i] = SnapDown(desired, grid);
                        if (targets[i + 1] - targets[i] < minSpacing - CoordinateTolerance)
                            targets[i] = targets[i + 1] - minSpacing;
                    }
                    for (int i = mid + 1; i < count; i++)
                    {
                        double fanLimit = effectiveFan > 0.0 ? positions[i] + effectiveFan : positions[i];
                        double desired = Math.Max(fanLimit, targets[i - 1] + minSpacing);
                        targets[i] = SnapUp(desired, grid);
                        if (targets[i] - targets[i - 1] < minSpacing - CoordinateTolerance)
                            targets[i] = targets[i - 1] + minSpacing;
                    }
                }
                else
                {
                    double center = (positions[count / 2 - 1] + positions[count / 2]) / 2.0;
                    double snappedCenter = Snap(center, grid);
                    double start = snappedCenter - (count - 1) * minSpacing / 2.0;
                    for (int i = 0; i < count; i++)
                        targets[i] = start + i * minSpacing;
                    // Keep target monotonic with respect to pins without shrinking spacing.
                    double maxShiftLeft = 0, maxShiftRight = 0;
                    for (int i = 0; i < count; i++)
                    {
                        if (i < count / 2 && targets[i] > positions[i])
                            maxShiftLeft = Math.Max(maxShiftLeft, targets[i] - positions[i]);
                        if (i >= count / 2 && targets[i] < positions[i])
                            maxShiftRight = Math.Max(maxShiftRight, positions[i] - targets[i]);
                    }
                    if (maxShiftLeft > 0 && maxShiftRight == 0)
                        for (int i = 0; i < count; i++) targets[i] -= maxShiftLeft;
                    else if (maxShiftRight > 0 && maxShiftLeft == 0)
                        for (int i = 0; i < count; i++) targets[i] += maxShiftRight;
                }
                return targets;
            }

            private static double ComputeTightPowerOutwardFan(double[] coords, double grid, bool compact)
            {
                if (coords == null || coords.Length < 2) return 0.0;
                for (int i = 1; i < coords.Length; i++)
                {
                    if (coords[i] - coords[i - 1] <= 10.0 + CoordinateTolerance)
                        return compact ? Math.Min(8.0, 2.0 * grid) : 8.0;
                }
                return 0.0;
            }

            private static PowerProfile MeasurePowerProfile(List<MatchedPower> powers, SwitchRectBounds body,
                double grid, bool compact)
            {
                var profile = new PowerProfile { Compact = compact };
                double vLanePitch = compact ? Math.Max(12.0, 3.0 * grid) : Math.Max(16.0, 4.0 * grid);
                double hLanePitch = compact ? Math.Max(10.0, 2.5 * grid) : Math.Max(12.0, 3.0 * grid);
                double vJogStep = compact ? grid : Math.Max(4.0, grid);
                double vBaseJog = compact ? Math.Max(6.0, 1.5 * grid) : Math.Max(8.0, 2.0 * grid);
                double vTierStep = compact ? Math.Max(6.0, 1.5 * grid) : Math.Max(8.0, 2.0 * grid);
                double vLabelClear = compact ? 5.0 : 8.0;
                double hTierStep = compact ? Math.Max(10.0, 2.5 * grid) : Math.Max(12.0, 3.0 * grid);
                double hLabelClear = compact ? 10.0 : 14.0;
                double labelHalfW = 7.0;
                double labelHalfH = 3.0;

                foreach (var dir in new[] { PinBase.Directions.Down, PinBase.Directions.Up })
                {
                    var group = powers.Where(p => p.Direction == dir).OrderBy(p => p.Pin.X).ToArray();
                    if (group.Length == 0) continue;
                    var xs = group.Select(p => p.Pin.X).ToArray();
                    double outwardFan = ComputeTightPowerOutwardFan(xs, grid, compact);
                    var targets = ComputePowerTargets(xs, vLanePitch, grid, outwardFan);
                    int leftJogs = 0, rightJogs = 0;
                    for (int i = 0; i < group.Length; i++)
                    {
                        if (targets[i] < xs[i] - CoordinateTolerance) leftJogs++;
                        else if (targets[i] > xs[i] + CoordinateTolerance) rightJogs++;
                    }
                    int maxSideJogs = Math.Max(leftJogs, rightJogs);
                    double maxJogDepth = maxSideJogs == 0 ? 0.0 : vBaseJog + (maxSideJogs - 1) * vJogStep;
                    double baseDepth = Math.Max(maxJogDepth + (compact ? 6.0 : 8.0), compact ? 14.0 : 20.0);
                    double maxPinRecess = dir == PinBase.Directions.Down
                        ? group.Max(p => Math.Max(0.0, body.Bottom - p.Pin.Y))
                        : group.Max(p => Math.Max(0.0, p.Pin.Y - body.Top));
                    double depth = maxPinRecess + baseDepth + (group.Length - 1) * vTierStep + vLabelClear;
                    if (dir == PinBase.Directions.Down) profile.DownClearance = Math.Max(profile.DownClearance, depth);
                    else profile.UpClearance = Math.Max(profile.UpClearance, depth);

                    double minTarget = targets.Min() - labelHalfW;
                    double maxTarget = targets.Max() + labelHalfW;
                    if (minTarget < body.Left)
                        profile.UpDownOverhangLeft = Math.Max(profile.UpDownOverhangLeft, body.Left - minTarget);
                    if (maxTarget > body.Right)
                        profile.UpDownOverhangRight = Math.Max(profile.UpDownOverhangRight, maxTarget - body.Right);
                }

                foreach (var dir in new[] { PinBase.Directions.Left, PinBase.Directions.Right })
                {
                    var group = powers.Where(p => p.Direction == dir).OrderBy(p => p.Pin.Y).ToArray();
                    if (group.Length == 0) continue;
                    var ys = group.Select(p => p.Pin.Y).ToArray();
                    var targets = ComputePowerTargets(ys, hLanePitch, grid);
                    int lowJogs = 0, highJogs = 0;
                    for (int i = 0; i < group.Length; i++)
                    {
                        if (targets[i] < ys[i] - CoordinateTolerance) lowJogs++;
                        else if (targets[i] > ys[i] + CoordinateTolerance) highJogs++;
                    }
                    int maxSideJogs = Math.Max(lowJogs, highJogs);
                    double maxJogDepth = maxSideJogs == 0 ? 0.0 : vBaseJog + (maxSideJogs - 1) * vJogStep;
                    double baseDepth = Math.Max(maxJogDepth + (compact ? 8.0 : 10.0), compact ? 16.0 : 20.0);
                    double maxPinRecess = dir == PinBase.Directions.Left
                        ? group.Max(p => Math.Max(0.0, body.Left - p.Pin.X))
                        : group.Max(p => Math.Max(0.0, p.Pin.X - body.Right));
                    double depth = maxPinRecess + baseDepth + (group.Length - 1) * hTierStep + hLabelClear;
                    if (dir == PinBase.Directions.Left) profile.LeftClearance = Math.Max(profile.LeftClearance, depth);
                    else profile.RightClearance = Math.Max(profile.RightClearance, depth);

                    double minTarget = targets.Min() - labelHalfH;
                    double maxTarget = targets.Max() + labelHalfH;
                    if (minTarget < body.Bottom)
                        profile.LeftRightOverhangBottom = Math.Max(profile.LeftRightOverhangBottom, body.Bottom - minTarget);
                    if (maxTarget > body.Top)
                        profile.LeftRightOverhangTop = Math.Max(profile.LeftRightOverhangTop, maxTarget - body.Top);
                }
                return profile;
            }

            private static List<PlannedPowerFeed> BuildPlannedPowerFeeds(List<MatchedPower> powers,
                double deltaX, double deltaY, double grid, bool compact)
            {
                var planned = new PlannedPowerFeed[powers.Count];
                double vLanePitch = compact ? Math.Max(12.0, 3.0 * grid) : Math.Max(16.0, 4.0 * grid);
                double hLanePitch = compact ? Math.Max(10.0, 2.5 * grid) : Math.Max(12.0, 3.0 * grid);
                double jogStep = Math.Max(4.0, grid);
                double baseJog = compact ? Math.Max(6.0, 1.5 * grid) : Math.Max(8.0, 2.0 * grid);
                double vTierStep = compact ? Math.Max(6.0, 1.5 * grid) : Math.Max(8.0, 2.0 * grid);
                double hTierStep = compact ? Math.Max(10.0, 2.5 * grid) : Math.Max(12.0, 3.0 * grid);

                foreach (var dir in new[] { PinBase.Directions.Down, PinBase.Directions.Up })
                {
                    var group = powers.Where(p => p.Direction == dir).OrderBy(p => p.Pin.X).ToArray();
                    if (group.Length == 0) continue;
                    double sign = dir == PinBase.Directions.Up ? 1.0 : -1.0;
                    var xs = group.Select(p => p.Pin.X + deltaX).ToArray();
                    var ys = group.Select(p => p.Pin.Y + deltaY).ToArray();
                    double outwardFan = ComputeTightPowerOutwardFan(xs, grid, compact);
                    var targets = ComputePowerTargets(xs, vLanePitch, grid, outwardFan);

                    // Outer pins jog closest to the switch body so zero jog segments can cross.
                    var jogDepths = new double[group.Length];
                    int leftRank = 0;
                    for (int i = 0; i < group.Length; i++)
                    {
                        if (targets[i] < xs[i] - CoordinateTolerance)
                            jogDepths[i] = baseJog + (leftRank++) * jogStep;
                    }
                    int rightRank = 0;
                    for (int i = group.Length - 1; i >= 0; i--)
                    {
                        if (targets[i] > xs[i] + CoordinateTolerance)
                            jogDepths[i] = baseJog + (rightRank++) * jogStep;
                    }
                    double maxJog = jogDepths.Length == 0 ? 0.0 : jogDepths.Max();
                    double baseDepth = Math.Max(maxJog + (compact ? 6.0 : 8.0), compact ? 14.0 : 20.0);
                    double anchorY = dir == PinBase.Directions.Up ? ys.Max() : ys.Min();

                    for (int i = 0; i < group.Length; i++)
                    {
                        double x = xs[i], y = ys[i], tx = targets[i];
                        double ipY = anchorY + sign * (baseDepth + i * vTierStep);
                        var pinPt = new PointD(x, y);
                        var ipPt = new PointD(tx, ipY);
                        PointD[] route;
                        if (Math.Abs(tx - x) <= CoordinateTolerance)
                        {
                            route = new[] { pinPt, ipPt };
                        }
                        else
                        {
                            double turnY = anchorY + sign * jogDepths[i];
                            route = new[] { pinPt, new PointD(x, turnY), new PointD(tx, turnY), ipPt };
                        }
                        var labelBounds = new SwitchRectBounds(tx - 6.5, ipY - 2.5, tx + 6.5, ipY + 2.5);
                        planned[group[i].InputIndex] = new PlannedPowerFeed
                        {
                            Spec = group[i].Spec,
                            PinName = group[i].Pin.Name,
                            PinDirection = dir,
                            PinPoint = pinPt,
                            InterruptionPoint = ipPt,
                            InterruptionDirection = dir,
                            RouteVertices = route,
                            LabelBounds = labelBounds
                        };
                    }
                }

                foreach (var dir in new[] { PinBase.Directions.Left, PinBase.Directions.Right })
                {
                    var group = powers.Where(p => p.Direction == dir).OrderBy(p => p.Pin.Y).ToArray();
                    if (group.Length == 0) continue;
                    double sign = dir == PinBase.Directions.Right ? 1.0 : -1.0;
                    var xs = group.Select(p => p.Pin.X + deltaX).ToArray();
                    var ys = group.Select(p => p.Pin.Y + deltaY).ToArray();
                    var targets = ComputePowerTargets(ys, hLanePitch, grid);

                    var jogDepths = new double[group.Length];
                    int lowRank = 0;
                    for (int i = 0; i < group.Length; i++)
                    {
                        if (targets[i] < ys[i] - CoordinateTolerance)
                            jogDepths[i] = baseJog + (lowRank++) * jogStep;
                    }
                    int highRank = 0;
                    for (int i = group.Length - 1; i >= 0; i--)
                    {
                        if (targets[i] > ys[i] + CoordinateTolerance)
                            jogDepths[i] = baseJog + (highRank++) * jogStep;
                    }
                    double maxJog = jogDepths.Length == 0 ? 0.0 : jogDepths.Max();
                    double baseDepth = Math.Max(maxJog + (compact ? 8.0 : 10.0), compact ? 16.0 : 20.0);
                    double anchorX = dir == PinBase.Directions.Right ? xs.Max() : xs.Min();

                    for (int i = 0; i < group.Length; i++)
                    {
                        double x = xs[i], y = ys[i], ty = targets[i];
                        double ipX = anchorX + sign * (baseDepth + i * hTierStep);
                        var pinPt = new PointD(x, y);
                        var ipPt = new PointD(ipX, ty);
                        PointD[] route;
                        if (Math.Abs(ty - y) <= CoordinateTolerance)
                        {
                            route = new[] { pinPt, ipPt };
                        }
                        else
                        {
                            double turnX = anchorX + sign * jogDepths[i];
                            route = new[] { pinPt, new PointD(turnX, y), new PointD(turnX, ty), ipPt };
                        }
                        var labelBounds = dir == PinBase.Directions.Right
                            ? new SwitchRectBounds(ipX, ty - 2.5, ipX + 11.0, ty + 2.5)
                            : new SwitchRectBounds(ipX - 11.0, ty - 2.5, ipX, ty + 2.5);
                        planned[group[i].InputIndex] = new PlannedPowerFeed
                        {
                            Spec = group[i].Spec,
                            PinName = group[i].Pin.Name,
                            PinDirection = dir,
                            PinPoint = pinPt,
                            InterruptionPoint = ipPt,
                            InterruptionDirection = dir,
                            RouteVertices = route,
                            LabelBounds = labelBounds
                        };
                    }
                }

                return planned.ToList();
            }

            public static PlannedSwitchLayout PlanSwitchTopologyLayout(SwitchGeometrySnapshot geometry,
                IList<SwitchStationLinkSpec> links, IList<SwitchPowerFeedSpec> powerFeeds,
                double areaLeft, double areaBottom, double areaRight, double areaTop)
            {
                if (geometry == null) throw new ArgumentNullException("geometry");
                if (geometry.BodyBounds == null)
                    throw new ArgumentException("SwitchGeometrySnapshot requires non-null BodyBounds.", "geometry");
                if (!IsFinite(areaLeft) || !IsFinite(areaBottom) || !IsFinite(areaRight) || !IsFinite(areaTop) ||
                    !(areaRight > areaLeft) || !(areaTop > areaBottom))
                    throw new ArgumentException("Supply a finite working area with positive width and height.");
                var rawBody = geometry.BodyBounds;
                if (!IsFinite(rawBody.Left) || !IsFinite(rawBody.Bottom) || !IsFinite(rawBody.Right) ||
                    !IsFinite(rawBody.Top) || !(rawBody.Width > 0) || !(rawBody.Height > 0))
                    throw new ArgumentException("Switch BodyBounds must have finite positive width and height.", "geometry");

                double grid = IsFinite(geometry.GridMm) && geometry.GridMm > 0 ? geometry.GridMm : 4.0;
                var linkList = links == null ? new List<SwitchStationLinkSpec>() : links.ToList();
                var powerList = powerFeeds == null ? new List<SwitchPowerFeedSpec>() : powerFeeds.ToList();
                var availablePorts = geometry.NetworkPorts ?? new List<SwitchPortSnapshot>();
                var availablePowers = geometry.PowerPins ?? new List<SwitchPortSnapshot>();

                var matchedLinks = new List<MatchedLink>();
                var seenPorts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < linkList.Count; i++)
                {
                    var spec = linkList[i];
                    if (spec == null || String.IsNullOrWhiteSpace(spec.SwitchPort))
                        throw new ArgumentException("Each SwitchStationLinkSpec requires a non-empty SwitchPort.", "links");
                    if (!seenPorts.Add(spec.SwitchPort.Trim()))
                        throw new ArgumentException("Duplicate switch port in links: " + spec.SwitchPort, "links");
                    var port = availablePorts.FirstOrDefault(p => p != null &&
                        String.Equals(p.Name, spec.SwitchPort.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (port == null)
                        throw new ArgumentException("Switch port '" + spec.SwitchPort +
                            "' was not found in measured geometry. Available ports: " +
                            String.Join(", ", availablePorts.Where(p => p != null).Select(p => p.Name).ToArray()), "links");
                    if (!IsFinite(port.X) || !IsFinite(port.Y))
                        throw new ArgumentException("Switch port coordinates must be finite: " + port.Name, "geometry");
                    var dir = InferHorizontalDirection(port, rawBody);
                    matchedLinks.Add(new MatchedLink { InputIndex = i, Spec = spec, Port = port, Direction = dir });
                }

                var matchedPowers = new List<MatchedPower>();
                var seenPowerPins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < powerList.Count; i++)
                {
                    var spec = powerList[i];
                    if (spec == null || String.IsNullOrWhiteSpace(spec.PinName) || String.IsNullOrWhiteSpace(spec.NetName))
                        throw new ArgumentException("Each SwitchPowerFeedSpec requires non-empty PinName and NetName.", "powerFeeds");
                    if (!seenPowerPins.Add(spec.PinName.Trim()))
                        throw new ArgumentException("Duplicate power pin in powerFeeds: " + spec.PinName, "powerFeeds");
                    var pin = availablePowers.FirstOrDefault(p => p != null &&
                        String.Equals(p.Name, spec.PinName.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (pin == null)
                        throw new ArgumentException("Switch power pin '" + spec.PinName +
                            "' was not found in measured geometry. Available power pins: " +
                            String.Join(", ", availablePowers.Where(p => p != null).Select(p => p.Name).ToArray()), "powerFeeds");
                    if (!IsFinite(pin.X) || !IsFinite(pin.Y))
                        throw new ArgumentException("Switch power pin coordinates must be finite: " + pin.Name, "geometry");
                    var dir = InferPowerDirection(pin, rawBody);
                    matchedPowers.Add(new MatchedPower { InputIndex = i, Spec = spec, Pin = pin, Direction = dir });
                }

                bool hasLeft, hasRight;
                if (matchedLinks.Count > 0)
                {
                    hasLeft = matchedLinks.Any(l => l.Direction == PinBase.Directions.Left);
                    hasRight = matchedLinks.Any(l => l.Direction == PinBase.Directions.Right);
                }
                else
                {
                    var inferred = availablePorts.Where(p => p != null)
                        .Select(p => InferHorizontalDirection(p, rawBody)).ToArray();
                    hasLeft = inferred.Any(d => d == PinBase.Directions.Left);
                    hasRight = inferred.Any(d => d == PinBase.Directions.Right);
                }

                SwitchPortDistribution distribution = hasLeft && hasRight
                    ? SwitchPortDistribution.Bilateral
                    : hasRight ? SwitchPortDistribution.RightOnly
                    : hasLeft ? SwitchPortDistribution.LeftOnly
                    : SwitchPortDistribution.Empty;

                double margin = Math.Max(4.0, grid);
                double bodyW = rawBody.Width;
                double bodyH = rawBody.Height;
                double areaW = areaRight - areaLeft;
                double areaH = areaTop - areaBottom;

                var powerProfile = MeasurePowerProfile(matchedPowers, rawBody, grid, false);
                bool hasUpPower = powerProfile.UpClearance > CoordinateTolerance;
                double minBottomReserve = Math.Max(hasUpPower ? Math.Max(margin + 4.0, 8.0) : margin,
                    Math.Max(powerProfile.DownClearance, powerProfile.LeftRightOverhangBottom));
                double minTopReserve = Math.Max(Math.Max(margin + 6.0, 10.0), Math.Max(powerProfile.UpClearance, powerProfile.LeftRightOverhangTop));
                if (bodyH + minBottomReserve + minTopReserve > areaH + CoordinateTolerance)
                {
                    powerProfile = MeasurePowerProfile(matchedPowers, rawBody, grid, true);
                    minBottomReserve = Math.Max(margin, Math.Max(powerProfile.DownClearance, powerProfile.LeftRightOverhangBottom));
                    minTopReserve = Math.Max(margin, Math.Max(powerProfile.UpClearance, powerProfile.LeftRightOverhangTop));
                }

                double deltaX, deltaY;
                if (geometry.IsFixedInPlace)
                {
                    deltaX = 0.0;
                    deltaY = 0.0;
                }
                else
                {
                    if (bodyH + minBottomReserve + minTopReserve > areaH + CoordinateTolerance)
                        throw new ArgumentException("Switch body plus power feed clearance exceeds working area height. Use a larger frame or split the page.");

                    double minBodyBottom = areaBottom + minBottomReserve;
                    double maxBodyBottom = areaTop - minTopReserve - bodyH;
                    double centeredBottom = Snap((minBodyBottom + maxBodyBottom) / 2.0, grid);
                    double lowBottom = SnapUp(minBodyBottom, grid);
                    double highBottom = SnapDown(maxBodyBottom, grid);
                    double targetBodyBottom = lowBottom <= highBottom
                        ? Math.Max(lowBottom, Math.Min(highBottom, centeredBottom))
                        : (minBodyBottom + maxBodyBottom) / 2.0;

                    double leftPowerReserve = Math.Max(powerProfile.LeftClearance, powerProfile.UpDownOverhangLeft);
                    double rightPowerReserve = Math.Max(powerProfile.RightClearance, powerProfile.UpDownOverhangRight);
                    double targetBodyLeft;
                    if (distribution == SwitchPortDistribution.RightOnly)
                    {
                        double leftPad = Math.Max(margin + 8.0, margin + leftPowerReserve);
                        double usableLeft = areaLeft + Math.Max(margin, leftPowerReserve);
                        double usableRight = areaRight - margin;
                        double estCardW = areaW >= 320.0 ? 104.0 : 64.0;
                        double corridorReserve = Math.Max(0.0, rightPowerReserve);
                        double assemblyW = bodyW + corridorReserve + 96.0 + estCardW;
                        double availableSpan = usableRight - usableLeft;
                        if (availableSpan > assemblyW + CoordinateTolerance)
                        {
                            double centeredLeft = Snap(usableLeft + (availableSpan - assemblyW) / 2.0, grid);
                            targetBodyLeft = Math.Max(SnapUp(usableLeft, grid), centeredLeft);
                        }
                        else
                        {
                            targetBodyLeft = SnapUp(areaLeft + leftPad, grid);
                        }
                        if (targetBodyLeft + bodyW + margin > areaRight)
                            targetBodyLeft = SnapDown(areaRight - margin - bodyW, grid);
                    }
                    else if (distribution == SwitchPortDistribution.LeftOnly)
                    {
                        double rightPad = Math.Max(margin + 8.0, margin + rightPowerReserve);
                        double usableLeft = areaLeft + margin;
                        double usableRight = areaRight - Math.Max(margin, rightPowerReserve);
                        double estCardW = areaW >= 320.0 ? 104.0 : 64.0;
                        double corridorReserve = Math.Max(0.0, leftPowerReserve);
                        double assemblyW = bodyW + corridorReserve + 96.0 + estCardW;
                        double availableSpan = usableRight - usableLeft;
                        double targetBodyRight;
                        if (availableSpan > assemblyW + CoordinateTolerance)
                        {
                            double centeredRight = Snap(usableRight - (availableSpan - assemblyW) / 2.0, grid);
                            targetBodyRight = Math.Min(SnapDown(usableRight, grid), centeredRight);
                        }
                        else
                        {
                            targetBodyRight = SnapDown(areaRight - rightPad, grid);
                        }
                        targetBodyLeft = targetBodyRight - bodyW;
                        if (targetBodyLeft < areaLeft + margin)
                            targetBodyLeft = SnapUp(areaLeft + margin, grid);
                    }
                    else
                    {
                        double usableLeft = areaLeft + Math.Max(margin, leftPowerReserve);
                        double usableRight = areaRight - Math.Max(margin, rightPowerReserve);
                        if (usableRight - usableLeft < bodyW)
                            throw new ArgumentException("Switch body plus power feed clearance exceeds working area width.");
                        targetBodyLeft = Snap((usableLeft + usableRight - bodyW) / 2.0, grid);
                        targetBodyLeft = Math.Max(usableLeft, Math.Min(usableRight - bodyW, targetBodyLeft));
                    }

                    deltaX = targetBodyLeft - rawBody.Left;
                    deltaY = targetBodyBottom - rawBody.Bottom;
                }

                var plannedBody = new SwitchRectBounds(
                    rawBody.Left + deltaX, rawBody.Bottom + deltaY,
                    rawBody.Right + deltaX, rawBody.Top + deltaY);
                if (plannedBody.Left < areaLeft - CoordinateTolerance ||
                    plannedBody.Right > areaRight + CoordinateTolerance ||
                    plannedBody.Bottom < areaBottom - CoordinateTolerance ||
                    plannedBody.Top > areaTop + CoordinateTolerance)
                    throw new ArgumentException("Planned switch body falls outside the working area.");

                var plannedPowerFeeds = BuildPlannedPowerFeeds(matchedPowers, deltaX, deltaY, grid, powerProfile.Compact);
                foreach (var feed in plannedPowerFeeds)
                {
                    if (feed.InterruptionPoint.X < areaLeft - CoordinateTolerance ||
                        feed.InterruptionPoint.X > areaRight + CoordinateTolerance ||
                        feed.InterruptionPoint.Y < areaBottom - CoordinateTolerance ||
                        feed.InterruptionPoint.Y > areaTop + CoordinateTolerance)
                        throw new ArgumentException("Power feed interruption '" + feed.Spec.NetName +
                            "' exceeds the working area. Enlarge the frame or reduce vertical crowding.");
                }

                var plannedLinks = new PlannedStationLink[matchedLinks.Count];
                bool isUnilateral = distribution == SwitchPortDistribution.RightOnly ||
                    distribution == SwitchPortDistribution.LeftOnly;
                foreach (bool isRight in new[] { false, true })
                {
                    var sideDir = isRight ? PinBase.Directions.Right : PinBase.Directions.Left;
                    var sideLinks = matchedLinks.Where(l => l.Direction == sideDir)
                        .OrderBy(l => l.Port.Y).ThenBy(l => l.Port.Name, StringComparer.OrdinalIgnoreCase).ToArray();
                    if (sideLinks.Length == 0) continue;

                    PlanStationSide(sideLinks, plannedLinks, plannedBody, plannedPowerFeeds, isRight, isUnilateral,
                        deltaX, deltaY, areaLeft, areaBottom, areaRight, areaTop, grid, areaW);
                }

                // Final safety verification: zero overlaps between station boxes, switch body, power labels, and routes.
                ValidatePlannedLayout(plannedBody, plannedLinks, plannedPowerFeeds, areaLeft, areaBottom, areaRight, areaTop);

                return new PlannedSwitchLayout
                {
                    PortDistribution = distribution,
                    PlannedBodyBounds = plannedBody,
                    TargetMacroOrigin = new PointD(geometry.MacroOrigin.X + deltaX, geometry.MacroOrigin.Y + deltaY),
                    DeltaX = deltaX,
                    DeltaY = deltaY,
                    StationLinks = plannedLinks.ToList(),
                    PowerFeeds = plannedPowerFeeds
                };
            }

            private static void PlanStationSide(MatchedLink[] sideLinks, PlannedStationLink[] output,
                SwitchRectBounds body, List<PlannedPowerFeed> powerFeeds, bool isRight, bool isUnilateral,
                double deltaX, double deltaY, double areaLeft, double areaBottom, double areaRight, double areaTop,
                double grid, double areaW)
            {
                int count = sideLinks.Length;
                double direction = isRight ? 1.0 : -1.0;
                double outerMargin = Math.Max(4.0, grid);
                double switchEdge = isRight ? body.Right : body.Left;

                // Translated switch pin points (strictly ascending Y).
                var switchPts = new PointD[count];
                for (int i = 0; i < count; i++)
                {
                    switchPts[i] = new PointD(sideLinks[i].Port.X + deltaX, sideLinks[i].Port.Y + deltaY);
                    if (i > 0 && Math.Abs(switchPts[i].Y - switchPts[i - 1].Y) <= CoordinateTolerance)
                        throw new ArgumentException("Two switch ports on the same edge share the same Y coordinate: " +
                            sideLinks[i - 1].Port.Name + " and " + sideLinks[i].Port.Name + ".");
                }

                // Choose station box height and vertical gap so all cards fit with zero overlap.
                double cardH, gap, vMargin;
                ChooseStationVerticalSizing(count, areaTop - areaBottom, grid, out cardH, out gap, out vMargin);
                double minBoxBottom = areaBottom + vMargin;
                double maxBoxTop = areaTop - vMargin;

                // Decide peer pin Y coordinates: prefer direct horizontal alignment when switch ports are already well spaced.
                var boxBottoms = new double[count];
                var peerYs = new double[count];
                bool directFits = true;
                for (int i = 0; i < count; i++)
                {
                    double bottom = switchPts[i].Y - cardH / 2.0;
                    double top = bottom + cardH;
                    if (bottom < minBoxBottom - CoordinateTolerance || top > maxBoxTop + CoordinateTolerance)
                    {
                        directFits = false;
                        break;
                    }
                    if (i > 0 && bottom < boxBottoms[i - 1] + cardH + gap - CoordinateTolerance)
                    {
                        directFits = false;
                        break;
                    }
                    boxBottoms[i] = bottom;
                    peerYs[i] = switchPts[i].Y;
                }

                if (!directFits)
                {
                    double stackH = count * cardH + (count - 1) * gap;
                    double avgPinY = switchPts.Average(p => p.Y);
                    double idealStart = avgPinY - stackH / 2.0;
                    double clampedStart = Math.Max(minBoxBottom, Math.Min(maxBoxTop - stackH, idealStart));
                    double snappedStart = Snap(clampedStart, grid);
                    if (snappedStart < minBoxBottom - CoordinateTolerance) snappedStart = SnapUp(minBoxBottom, grid);
                    if (snappedStart + stackH > maxBoxTop + CoordinateTolerance) snappedStart = SnapDown(maxBoxTop - stackH, grid);
                    if (snappedStart < minBoxBottom - CoordinateTolerance || snappedStart + stackH > maxBoxTop + CoordinateTolerance)
                        snappedStart = clampedStart;
                    for (int i = 0; i < count; i++)
                    {
                        boxBottoms[i] = snappedStart + i * (cardH + gap);
                        double centerY = boxBottoms[i] + cardH / 2.0;
                        double snappedPeerY = Snap(centerY, grid);
                        if (snappedPeerY < boxBottoms[i] + 3.0 || snappedPeerY > boxBottoms[i] + cardH - 3.0)
                            snappedPeerY = centerY;
                        peerYs[i] = snappedPeerY;
                    }
                }

                double sideStackBottom = boxBottoms[0];
                double sideStackTop = boxBottoms[count - 1] + cardH;

                // Determine horizontal corridor clearance (respecting any power feed labels on this side).
                double corridorOrigin = switchEdge;
                foreach (var feed in powerFeeds)
                {
                    if (feed.LabelBounds == null) continue;
                    bool overlapsVerticalBand = feed.LabelBounds.Top >= sideStackBottom - 2.0 &&
                        feed.LabelBounds.Bottom <= sideStackTop + 2.0;
                    bool sameHorizontalSide = isRight
                        ? feed.LabelBounds.Right > corridorOrigin
                        : feed.LabelBounds.Left < corridorOrigin;
                    if (overlapsVerticalBand && sameHorizontalSide)
                    {
                        corridorOrigin = isRight
                            ? Math.Max(corridorOrigin, feed.LabelBounds.Right + grid)
                            : Math.Min(corridorOrigin, feed.LabelBounds.Left - grid);
                    }
                }

                // Count maximum simultaneous jog lanes needed on this side.
                int maxRunLanes = ComputeMaxJogRunLength(switchPts, peerYs);
                double laneStep = Math.Max(4.0, grid);
                double cableZone = 16.0;
                double preferredCardW = areaW >= 320.0 ? (isUnilateral ? 104.0 : 80.0) : 64.0;
                double minCardW = 44.0;
                double availableX = isRight ? (areaRight - outerMargin - corridorOrigin) : (corridorOrigin - (areaLeft + outerMargin));
                double minCorridor = Math.Max(20.0, (maxRunLanes + 1) * laneStep + cableZone);

                double cardW = Math.Min(preferredCardW, SnapDown(availableX - minCorridor, grid));
                if (cardW < minCardW)
                {
                    cableZone = 12.0;
                    laneStep = Math.Max(3.0, Math.Min(grid, 4.0));
                    minCorridor = Math.Max(16.0, (maxRunLanes + 1) * laneStep + cableZone);
                    cardW = Math.Min(preferredCardW, SnapDown(availableX - minCorridor, grid));
                }
                if (cardW < 36.0)
                    throw new ArgumentException("Insufficient horizontal clearance for switch stations and wiring corridor. Use a larger frame or split links across pages.");

                double corridorAvail = availableX - cardW;
                double desiredCorridor = Math.Min(corridorAvail, Math.Max(minCorridor, Math.Min(96.0, corridorAvail)));
                double boxLeft, boxRight, peerPinX;
                if (isRight)
                {
                    double balancedMargin = isUnilateral ? Math.Max(outerMargin, body.Left - areaLeft) : outerMargin;
                    boxRight = SnapDown(areaRight - balancedMargin, grid);
                    boxLeft = boxRight - cardW;
                    if (isUnilateral && boxLeft - corridorOrigin > desiredCorridor + CoordinateTolerance)
                    {
                        boxLeft = SnapUp(corridorOrigin + desiredCorridor, grid);
                        boxRight = boxLeft + cardW;
                        if (boxRight > areaRight - outerMargin)
                        {
                            boxRight = SnapDown(areaRight - outerMargin, grid);
                            boxLeft = boxRight - cardW;
                        }
                    }
                    else if (!isUnilateral && boxLeft - corridorOrigin > desiredCorridor + 24.0 && count <= 4)
                    {
                        boxLeft = SnapUp(corridorOrigin + desiredCorridor, grid);
                        boxRight = boxLeft + cardW;
                        if (boxRight > areaRight - outerMargin)
                        {
                            boxRight = SnapDown(areaRight - outerMargin, grid);
                            boxLeft = boxRight - cardW;
                        }
                    }
                    else if (boxLeft < corridorOrigin + minCorridor)
                    {
                        boxRight = SnapDown(areaRight - outerMargin, grid);
                        boxLeft = boxRight - cardW;
                    }
                    peerPinX = boxLeft;
                }
                else
                {
                    double balancedMargin = isUnilateral ? Math.Max(outerMargin, areaRight - body.Right) : outerMargin;
                    boxLeft = SnapUp(areaLeft + balancedMargin, grid);
                    boxRight = boxLeft + cardW;
                    if (isUnilateral && corridorOrigin - boxRight > desiredCorridor + CoordinateTolerance)
                    {
                        boxRight = SnapDown(corridorOrigin - desiredCorridor, grid);
                        boxLeft = boxRight - cardW;
                        if (boxLeft < areaLeft + outerMargin)
                        {
                            boxLeft = SnapUp(areaLeft + outerMargin, grid);
                            boxRight = boxLeft + cardW;
                        }
                    }
                    else if (!isUnilateral && corridorOrigin - boxRight > desiredCorridor + 24.0 && count <= 4)
                    {
                        boxRight = SnapDown(corridorOrigin - desiredCorridor, grid);
                        boxLeft = boxRight - cardW;
                        if (boxLeft < areaLeft + outerMargin)
                        {
                            boxLeft = SnapUp(areaLeft + outerMargin, grid);
                            boxRight = boxLeft + cardW;
                        }
                    }
                    else if (boxRight > corridorOrigin - minCorridor)
                    {
                        boxLeft = SnapUp(areaLeft + outerMargin, grid);
                        boxRight = boxLeft + cardW;
                    }
                    peerPinX = boxRight;
                }

                // Compute guaranteed non-crossing corridor X for each jogged link.
                var corridorXs = AssignNonCrossingCorridorX(switchPts, peerYs, corridorOrigin, peerPinX, isRight, laneStep, cableZone);
                double cableColumnOffset = Math.Min(10.0, Math.Max(6.0, cableZone * 0.5));
                double alignedCableX = Snap(peerPinX - direction * cableColumnOffset, grid);
                if (isRight ? alignedCableX >= peerPinX - 3.0 : alignedCableX <= peerPinX + 3.0)
                    alignedCableX = peerPinX - direction * cableColumnOffset;

                for (int i = 0; i < count; i++)
                {
                    var swPt = switchPts[i];
                    var peerPt = new PointD(peerPinX, peerYs[i]);
                    var box = new SwitchRectBounds(boxLeft, boxBottoms[i], boxRight, boxBottoms[i] + cardH);
                    PointD[] route;
                    PointD crossPt;
                    if (Math.Abs(peerPt.Y - swPt.Y) <= CoordinateTolerance)
                    {
                        route = new[] { swPt, peerPt };
                        crossPt = new PointD((swPt.X + peerPt.X) / 2.0, peerPt.Y);
                    }
                    else
                    {
                        double cxLane = corridorXs[i];
                        route = new[] { swPt, new PointD(cxLane, swPt.Y), new PointD(cxLane, peerPt.Y), peerPt };
                        double span = Math.Abs(peerPt.X - cxLane);
                        double cableX = span >= 20.0 ? (cxLane + peerPt.X) / 2.0
                            : (isRight ? (alignedCableX > cxLane + 2.0 && alignedCableX < peerPt.X - 2.0)
                                : (alignedCableX < cxLane - 2.0 && alignedCableX > peerPt.X + 2.0))
                                ? alignedCableX : (cxLane + peerPt.X) / 2.0;
                        crossPt = new PointD(cableX, peerPt.Y);
                    }

                    const double cabdlHalf = 2.4;
                    output[sideLinks[i].InputIndex] = new PlannedStationLink
                    {
                        Spec = sideLinks[i].Spec,
                        SwitchPort = sideLinks[i].Port.Name,
                        SwitchPortDirection = sideLinks[i].Direction,
                        SwitchPinPoint = swPt,
                        PeerPinPoint = peerPt,
                        PeerPortDirection = OppositeDirection(sideLinks[i].Direction),
                        StationBox = box,
                        RouteVertices = route,
                        CableCrossingPoint = crossPt,
                        CableStartPoint = new PointD(crossPt.X, crossPt.Y - cabdlHalf),
                        CableEndPoint = new PointD(crossPt.X, crossPt.Y + cabdlHalf)
                    };
                }
            }

            private static void ChooseStationVerticalSizing(int count, double areaH, double grid,
                out double cardH, out double gap, out double vMargin)
            {
                double[][] candidates = new[]
                {
                    new[] { 24.0, Math.Max(4.0, grid), Math.Max(4.0, grid) },
                    new[] { 20.0, Math.Max(4.0, grid), Math.Max(4.0, grid) },
                    new[] { 16.0, Math.Max(4.0, grid), Math.Max(4.0, grid) },
                    new[] { 16.0, 2.0, 2.0 },
                    new[] { 14.0, 2.0, 2.0 },
                    new[] { 12.0, 2.0, 2.0 },
                    new[] { 11.0, 1.5, 2.0 },
                    new[] { 10.0, 2.0, 2.0 },
                    new[] { 10.0, 1.0, 1.5 }
                };
                foreach (var candidate in candidates)
                {
                    double h = candidate[0], g = candidate[1], m = candidate[2];
                    double total = count * h + (count - 1) * g + 2.0 * m;
                    if (total <= areaH + CoordinateTolerance)
                    {
                        cardH = h;
                        gap = g;
                        vMargin = m;
                        return;
                    }
                }
                throw new ArgumentException("Station count (" + count +
                    ") exceeds available vertical height (" + areaH.ToString("0.#", CultureInfo.InvariantCulture) +
                    " mm). Use a larger frame or split links across pages.");
            }

            private static int ComputeMaxJogRunLength(PointD[] switchPts, double[] peerYs)
            {
                int maxRun = 0, current = 0, prevSign = 0;
                for (int i = 0; i < switchPts.Length; i++)
                {
                    double diff = peerYs[i] - switchPts[i].Y;
                    int sign = Math.Abs(diff) <= CoordinateTolerance ? 0 : (diff > 0 ? 1 : -1);
                    if (sign == 0)
                    {
                        current = 0;
                        prevSign = 0;
                    }
                    else if (sign == prevSign)
                    {
                        current++;
                    }
                    else
                    {
                        current = 1;
                        prevSign = sign;
                    }
                    if (current > maxRun) maxRun = current;
                }
                return maxRun;
            }

            private static double[] AssignNonCrossingCorridorX(PointD[] switchPts, double[] peerYs,
                double corridorOrigin, double peerPinX, bool isRight, double laneStep, double cableZone)
            {
                int count = switchPts.Length;
                var result = new double[count];
                double dir = isRight ? 1.0 : -1.0;
                double firstLane = corridorOrigin + dir * Math.Max(4.0, laneStep);
                double maxLaneLimit = peerPinX - dir * cableZone;
                double usableSpan = dir * (maxLaneLimit - firstLane);
                int maxRun = ComputeMaxJogRunLength(switchPts, peerYs);
                double effectiveStep = laneStep;
                if (maxRun > 1 && usableSpan > 0 && (maxRun - 1) * effectiveStep > usableSpan)
                    effectiveStep = usableSpan / (maxRun - 1);

                // Contiguous UP runs turn highest-index closest to switch; DOWN runs turn lowest-index closest to switch.
                int i = 0;
                while (i < count)
                {
                    double diff = peerYs[i] - switchPts[i].Y;
                    int sign = Math.Abs(diff) <= CoordinateTolerance ? 0 : (diff > 0 ? 1 : -1);
                    if (sign == 0)
                    {
                        result[i] = (corridorOrigin + peerPinX) / 2.0;
                        i++;
                        continue;
                    }
                    int start = i;
                    while (i < count)
                    {
                        double d = peerYs[i] - switchPts[i].Y;
                        int s = Math.Abs(d) <= CoordinateTolerance ? 0 : (d > 0 ? 1 : -1);
                        if (s != sign) break;
                        i++;
                    }
                    int runLen = i - start;
                    for (int k = 0; k < runLen; k++)
                    {
                        int laneRank = sign > 0 ? (runLen - 1 - k) : k;
                        double x = firstLane + dir * laneRank * effectiveStep;
                        if (isRight ? x >= peerPinX - 2.0 : x <= peerPinX + 2.0)
                            throw new ArgumentException("Insufficient corridor width for non-crossing station routes.");
                        result[start + k] = x;
                    }
                }
                return result;
            }

            private static void ValidatePlannedLayout(SwitchRectBounds body, PlannedStationLink[] links,
                List<PlannedPowerFeed> powerFeeds, double areaLeft, double areaBottom, double areaRight, double areaTop)
            {
                for (int i = 0; i < links.Length; i++)
                {
                    var box = links[i].StationBox;
                    if (box.Left < areaLeft - CoordinateTolerance || box.Right > areaRight + CoordinateTolerance ||
                        box.Bottom < areaBottom - CoordinateTolerance || box.Top > areaTop + CoordinateTolerance)
                        throw new ArgumentException("Station box for port " + links[i].SwitchPort + " exceeds the working area.");
                    if (RectsOverlap(box, body, -CoordinateTolerance))
                        throw new ArgumentException("Station box for port " + links[i].SwitchPort + " overlaps the switch body.");
                    for (int j = i + 1; j < links.Length; j++)
                    {
                        if (RectsOverlap(box, links[j].StationBox, -CoordinateTolerance))
                            throw new ArgumentException("Station boxes overlap between ports " +
                                links[i].SwitchPort + " and " + links[j].SwitchPort + ".");
                        if (links[i].SwitchPortDirection == links[j].SwitchPortDirection &&
                            RoutesTouch(links[i].RouteVertices, links[j].RouteVertices))
                            throw new ArgumentException("Station routes touch between ports " +
                                links[i].SwitchPort + " and " + links[j].SwitchPort + ".");
                    }
                }
                for (int i = 0; i < powerFeeds.Count; i++)
                {
                    var label = powerFeeds[i].LabelBounds;
                    for (int j = i + 1; j < powerFeeds.Count; j++)
                    {
                        if (RectsOverlap(label, powerFeeds[j].LabelBounds, -CoordinateTolerance))
                            throw new ArgumentException("Power interruption labels overlap between " +
                                powerFeeds[i].PinName + " and " + powerFeeds[j].PinName + ".");
                        if (powerFeeds[i].PinDirection == powerFeeds[j].PinDirection &&
                            RoutesTouch(powerFeeds[i].RouteVertices, powerFeeds[j].RouteVertices))
                            throw new ArgumentException("Power feed routes cross between " +
                                powerFeeds[i].PinName + " and " + powerFeeds[j].PinName + ".");
                    }
                    for (int j = 0; j < links.Length; j++)
                    {
                        if (RectsOverlap(label, links[j].StationBox, -CoordinateTolerance))
                            throw new ArgumentException("Power feed label " + powerFeeds[i].PinName +
                                " overlaps station box for port " + links[j].SwitchPort + ".");
                    }
                }
            }

            public static CircuitBlockResult AddEthernetSwitchTopology(Page page, SwitchTopologyConfig config)
            {
                if (page == null) throw new ArgumentNullException("page");
                if (config == null) throw new ArgumentNullException("config");
                if (String.IsNullOrWhiteSpace(config.SwitchTag))
                    throw new ArgumentException("Supply SwitchTag for the Ethernet switch.", "config");

                double grid = ResolvePageGrid(page, config.GridMm);
                double areaLeft, areaBottom, areaRight, areaTop;
                ResolveWorkingArea(page, config, grid, out areaLeft, out areaBottom, out areaRight, out areaTop);

                var links = config.Links == null ? new List<SwitchStationLinkSpec>() : config.Links.ToList();
                var powers = config.PowerFeeds == null ? new List<SwitchPowerFeedSpec>() : config.PowerFeeds.ToList();

                var placedSwitch = PlaceAdaptiveSwitch(page, config, links, powers,
                    areaLeft, areaBottom, areaRight, areaTop, grid);

                var result = new CircuitBlockResult();
                if (placedSwitch.Host != null) result.Functions.Add(placedSwitch.Host);

                // 1. Place power feeds in their measured native pin directions.
                foreach (var plannedFeed in placedSwitch.Layout.PowerFeeds)
                {
                    Function powerFunc;
                    placedSwitch.PowerFunctions.TryGetValue(plannedFeed.PinName, out powerFunc);
                    if (powerFunc == null)
                    {
                        powerFunc = PlaceAuxiliaryPin(page, config.SwitchTag, "DCP",
                            plannedFeed.PinDirection, plannedFeed.PinName, plannedFeed.PinPoint);
                        placedSwitch.PowerFunctions[plannedFeed.PinName] = powerFunc;
                    }
                    StyleSwitchPowerPin(page, powerFunc, plannedFeed, placedSwitch.FromVendorMacro);
                    if (!result.Functions.Contains(powerFunc)) result.Functions.Add(powerFunc);
                    DrawRouteCorners(page, plannedFeed.RouteVertices);
                    var interruption = PlaceDirectionalInterruption(page, plannedFeed.Spec.NetName,
                        plannedFeed.InterruptionPoint, plannedFeed.InterruptionDirection, plannedFeed.Spec.IsStarSource);
                    PlacePowerFeedWireLabel(page, plannedFeed);
                    result.Interruptions.Add(interruption);
                    result.Ports["power:" + plannedFeed.PinName] = plannedFeed.PinPoint;
                }

                // 2. Place station boxes, paired Circuit + Overview NWB1CPPO ports, orthogonal corners and Cat 6A cables.
                int cableIndex = 0;
                foreach (var plannedLink in placedSwitch.Layout.StationLinks)
                {
                    cableIndex++;
                    var spec = plannedLink.Spec;
                    if (String.IsNullOrWhiteSpace(spec.PeerTag))
                        throw new ArgumentException("SwitchStationLinkSpec for port '" + spec.SwitchPort + "' requires PeerTag.");
                    if (String.IsNullOrWhiteSpace(spec.PeerPort))
                        throw new ArgumentException("SwitchStationLinkSpec for port '" + spec.SwitchPort + "' requires PeerPort.");

                    Function swPort;
                    placedSwitch.PortFunctions.TryGetValue(plannedLink.SwitchPort, out swPort);
                    bool wasDerivedPort = swPort == null;
                    swPort = ConfigureNetworkPort(page, config.SwitchTag, plannedLink.SwitchPort, null,
                        plannedLink.SwitchPortDirection, plannedLink.SwitchPinPoint, false, swPort, false);
                    if (wasDerivedPort)
                    {
                        StyleSwitchVectorPortLabel(page, swPort, plannedLink, placedSwitch.FromVendorMacro);
                        if (placedSwitch.FromVendorMacro)
                            ClearSilkscreenUnderDerivedPort(page, swPort, placedSwitch.Layout.PlannedBodyBounds);
                    }
                    result.Functions.Add(swPort);

                    var box = PlaceStationBox(page, plannedLink, config.UseR05CardStyle);
                    result.Functions.Add(box);

                    string cableTag = String.IsNullOrWhiteSpace(spec.CableTag)
                        ? BuildFallbackCableTag(config.SwitchTag, cableIndex)
                        : spec.CableTag;
                    string cableType = String.IsNullOrWhiteSpace(spec.CableType) ? "IE TP Cat 6A" : spec.CableType;
                    string cableLength = String.IsNullOrWhiteSpace(spec.CableLength) ? "3" : spec.CableLength;
                    string cableDesc = String.IsNullOrWhiteSpace(spec.CableDescription)
                        ? cableType + " / " + cableLength + " m"
                        : spec.CableDescription + " · " + cableType + " / " + cableLength + " m";

                    double peerGap = Math.Abs(plannedLink.PeerPinPoint.X - plannedLink.CableCrossingPoint.X);
                    double estCableTagW = EstimateSwitchTextWidthMm(ShortVisibleTag(cableTag), 1.45);
                    double estCableDescW = EstimateSwitchTextWidthMm(cableDesc, 1.35);
                    double estCablePartW = String.IsNullOrWhiteSpace(spec.CablePartNumber)
                        ? 0.0 : EstimateSwitchTextWidthMm(spec.CablePartNumber.Trim(), 1.3);
                    double estPeerIpW = String.IsNullOrWhiteSpace(spec.IpAddress)
                        ? 0.0 : EstimateSwitchTextWidthMm(spec.IpAddress.Trim(), 1.4);
                    double estPeerPinW = String.IsNullOrWhiteSpace(spec.PeerPort)
                        ? 0.0 : EstimateSwitchTextWidthMm(spec.PeerPort.Trim(), 1.45);
                    // In R05 card style, the IP address is already displayed inside the station card (Line 3);
                    // only mirror it in the wiring corridor when wide non-colliding clearance exists.
                    bool showPeerCorridorIp = !String.IsNullOrWhiteSpace(spec.IpAddress) &&
                        (!config.UseR05CardStyle || peerGap >= 5.0 + estPeerIpW + Math.Max(estCableDescW, estCablePartW) / 2.0 + 4.0);
                    bool compactPeerPinLabel = config.UseR05CardStyle &&
                        (5.0 + estPeerPinW + estCableTagW / 2.0 + 2.0 > peerGap);

                    var peerPort = ConfigureNetworkPort(page, spec.PeerTag, spec.PeerPort, spec.IpAddress,
                        plannedLink.PeerPortDirection, plannedLink.PeerPinPoint, false, null,
                        config.UseR05CardStyle, showPeerCorridorIp, compactPeerPinLabel);
                    result.Functions.Add(peerPort);

                    if (spec.OverviewPage != null)
                    {
                        PointD overviewAt = spec.OverviewPoint.HasValue
                            ? spec.OverviewPoint.Value
                            : FindOverviewPoint(spec.OverviewPage, spec.PeerTag);
                        var overviewPort = ConfigureNetworkPort(spec.OverviewPage, spec.PeerTag, spec.PeerPort,
                            spec.IpAddress, PinBase.Directions.Left, overviewAt, true, null, config.UseR05CardStyle);
                        result.Functions.Add(overviewPort);
                        result.Ports["overview:" + plannedLink.SwitchPort] = PinAbsolute(overviewPort, 0);
                        bool hasHostOnOverview = spec.OverviewPage.Functions.Any(f => f != null && f.IsValid && f.IsPlaced &&
                            String.Equals(f.Name, spec.PeerTag, StringComparison.OrdinalIgnoreCase) &&
                            !(f is ConnectionDefinitionPoint) &&
                            !String.Equals(SafeReadString(() => f.SymbolVariant.SymbolName), "NWB1CPPO", StringComparison.OrdinalIgnoreCase));
                        if (!hasHostOnOverview)
                        {
                            string caption = ShortVisibleTag(spec.PeerTag);
                            if (!String.IsNullOrWhiteSpace(spec.PeerDescription)) caption += "  " + spec.PeerDescription;
                            if (!String.IsNullOrWhiteSpace(spec.IpAddress)) caption += "  " + spec.IpAddress;
                            var ovLabel = AddZoneLabel(spec.OverviewPage, caption, new PointD(overviewAt.X, overviewAt.Y + 8.0), 1.5);
                            ovLabel.Justification = G.TextBase.JustificationType.BottomCenter;
                        }
                    }

                    DrawRouteCorners(page, plannedLink.RouteVertices);

                    var cableSpec = new CableCrossingSpec
                    {
                        FullTag = cableTag,
                        Start = plannedLink.CableStartPoint,
                        End = plannedLink.CableEndPoint,
                        IsMain = true,
                        CableType = cableType,
                        Length = cableLength,
                        WireCount = spec.CableWireCount > 0 ? spec.CableWireCount : 8,
                        Description = cableDesc,
                        PartNumber = spec.CablePartNumber,
                        ArticleVariant = String.IsNullOrWhiteSpace(spec.CableArticleVariant) ? "1" : spec.CableArticleVariant,
                        CoreMap = config.CoreMap,
                        Crossings = new List<CableCoreCrossing>
                        {
                            new CableCoreCrossing(plannedLink.CableCrossingPoint,
                                String.IsNullOrWhiteSpace(spec.CableCoreId) ? "ETH" : spec.CableCoreId)
                        }
                    };
                    var cable = AddCableWithCores(page, cableSpec);
                    cable.VisibleName = ShortVisibleTag(cableTag);
                    cable.SwitchLocalPropertyPlacements(true);
                    foreach (var old in cable.PropertyPlacements.ToArray())
                        if (old.IsValid) old.Remove();

                    bool rightSideStation = plannedLink.SwitchPortDirection == PinBase.Directions.Right;
                    double segStartX = (plannedLink.RouteVertices != null && plannedLink.RouteVertices.Length > 2)
                        ? plannedLink.RouteVertices[plannedLink.RouteVertices.Length - 2].X
                        : plannedLink.SwitchPinPoint.X;
                    double ipCorridorReserve = (config.UseR05CardStyle && showPeerCorridorIp) ? (5.0 + estPeerIpW + 2.0) : 2.0;
                    double safeLeft = rightSideStation ? (segStartX + 1.5) : (plannedLink.PeerPinPoint.X + ipCorridorReserve);
                    double safeRight = rightSideStation ? (plannedLink.PeerPinPoint.X - ipCorridorReserve) : (segStartX - 1.5);
                    double corridorSpan = Math.Max(8.0, safeRight - safeLeft);
                    double descH = 1.35;
                    if (estCableDescW > corridorSpan && estCableDescW > CoordinateTolerance)
                    {
                        descH = Math.Max(1.05, Math.Min(1.35, 1.35 * (corridorSpan / estCableDescW)));
                        estCableDescW = EstimateSwitchTextWidthMm(cableDesc, descH);
                    }
                    double maxSubW = Math.Max(estCableDescW, estCablePartW);
                    double clampedCenterX = plannedLink.CableCrossingPoint.X;
                    if (safeLeft + maxSubW / 2.0 <= safeRight - maxSubW / 2.0)
                    {
                        clampedCenterX = Math.Max(safeLeft + maxSubW / 2.0,
                            Math.Min(safeRight - maxSubW / 2.0, plannedLink.CableCrossingPoint.X));
                    }
                    else
                    {
                        clampedCenterX = (safeLeft + safeRight) / 2.0;
                    }
                    double subDx = clampedCenterX - plannedLink.CableCrossingPoint.X;

                    double pinCorridorReserve = config.UseR05CardStyle
                        ? ((compactPeerPinLabel ? 2.2 : 5.0) + EstimateSwitchTextWidthMm(spec.PeerPort, compactPeerPinLabel ? 1.25 : 1.45) + 1.5)
                        : 2.0;
                    double tagSafeLeft = rightSideStation ? (segStartX + 1.5) : (plannedLink.PeerPinPoint.X + pinCorridorReserve);
                    double tagSafeRight = rightSideStation ? (plannedLink.PeerPinPoint.X - pinCorridorReserve) : (segStartX - 1.5);
                    double tagCenterX = plannedLink.CableCrossingPoint.X;
                    if (tagSafeLeft + estCableTagW / 2.0 <= tagSafeRight - estCableTagW / 2.0)
                    {
                        tagCenterX = Math.Max(tagSafeLeft + estCableTagW / 2.0,
                            Math.Min(tagSafeRight - estCableTagW / 2.0, plannedLink.CableCrossingPoint.X));
                    }
                    else if (tagSafeRight > tagSafeLeft)
                    {
                        tagCenterX = (tagSafeLeft + tagSafeRight) / 2.0;
                    }
                    double tagDx = tagCenterX - plannedLink.CableCrossingPoint.X;

                    EplanApiToolkit.AppendProperty(cable, Property(20010),
                        new PointD(tagDx, 3.0), 1.45, G.TextBase.JustificationType.BottomCenter);
                    EplanApiToolkit.AppendProperty(cable, Properties.Function.FUNC_TEXT,
                        new PointD(subDx, -5.0), descH, G.TextBase.JustificationType.TopCenter);
                    if (!String.IsNullOrWhiteSpace(spec.CablePartNumber))
                    {
                        AnyPropertyId cp = Properties.Function.FUNC_ARTICLE_PARTNR;
                        cp.Index = 1;
                        EplanApiToolkit.AppendProperty(cable, cp,
                            new PointD(subDx, -7.8), 1.3, G.TextBase.JustificationType.TopCenter);
                    }
                    result.Cables.Add(cable);
                    result.Ports["switch:" + plannedLink.SwitchPort] = plannedLink.SwitchPinPoint;
                    result.Ports["peer:" + plannedLink.SwitchPort] = plannedLink.PeerPinPoint;
                }

                // Mark any unlinked embedded vendor NWB* ports as spare so zero-connection terminal gates stay clean.
                var linkedPortNames = new HashSet<string>(
                    placedSwitch.Layout.StationLinks.Select(l => l.SwitchPort), StringComparer.OrdinalIgnoreCase);
                foreach (var kv in placedSwitch.PortFunctions)
                {
                    if (linkedPortNames.Contains(kv.Key) || kv.Value == null || !kv.Value.IsValid) continue;
                    kv.Value.Properties.FUNC_TEXT = Localized("备用");
                    kv.Value.IsMainFunction = false;
                }

                CleanNetworkBusCaptions(page);
                return result;
            }

            private static double ResolvePageGrid(Page page, double configuredGrid)
            {
                if (IsFinite(configuredGrid) && configuredGrid > 0) return configuredGrid;
                try
                {
                    double g = page.GridSize;
                    if (IsFinite(g) && g > 0) return g;
                }
                catch (BaseException) { }
                return 4.0;
            }

            private static void ResolveWorkingArea(Page page, SwitchTopologyConfig config, double grid,
                out double left, out double bottom, out double right, out double top)
            {
                if (config.AreaBottomLeft.HasValue && config.AreaTopRight.HasValue)
                {
                    RequireArea(config.AreaBottomLeft.Value, config.AreaTopRight.Value);
                    left = config.AreaBottomLeft.Value.X;
                    bottom = config.AreaBottomLeft.Value.Y;
                    right = config.AreaTopRight.Value.X;
                    top = config.AreaTopRight.Value.Y;
                    return;
                }
                double[] verified = null;
                try { verified = EplanProjectCli.VerifiedDrawingBounds(page); }
                catch (BaseException) { }
                catch (InvalidOperationException) { }
                if (verified != null && verified.Length == 4)
                {
                    double pad = Math.Max(8.0, 2.0 * grid);
                    left = verified[0] + pad;
                    bottom = verified[1] + pad;
                    right = verified[2] - pad;
                    top = verified[3] - pad;
                    return;
                }
                PointD size = page.Size;
                if (IsFinite(size.X) && IsFinite(size.Y) && size.X > 40 && size.Y > 40)
                {
                    left = 16.0;
                    bottom = 38.0;
                    right = size.X - 16.0;
                    top = size.Y - 16.0;
                    return;
                }
                left = 16.0;
                bottom = 40.0;
                right = 404.0;
                top = 280.0;
            }

            private static PlacedSwitchResult PlaceAdaptiveSwitch(Page page, SwitchTopologyConfig config,
                List<SwitchStationLinkSpec> links, List<SwitchPowerFeedSpec> powers,
                double areaLeft, double areaBottom, double areaRight, double areaTop, double grid)
            {
                // Tier 1: Automatically inspect project.Articles for a valid RT=1 MultiLine switch macro.
                var macroCandidates = CollectSwitchMacroCandidates(page.Project, config);
                foreach (string macroPath in macroCandidates)
                {
                    var fromArticle = TryPlaceAndScanMacro(page, macroPath, config, links, powers,
                        areaLeft, areaBottom, areaRight, areaTop, grid, null);
                    if (fromArticle != null)
                        return fromArticle;
                }

                // Tier 2: Fallback macro + optional anchors JSON.
                if (!String.IsNullOrWhiteSpace(config.FallbackMacroPath))
                {
                    string fallbackResolved = File.Exists(config.FallbackMacroPath)
                        ? Path.GetFullPath(config.FallbackMacroPath)
                        : ResolveMacroFilePath(config.FallbackMacroPath, config.MacroDirectory);
                    if (!String.IsNullOrWhiteSpace(fallbackResolved) && File.Exists(fallbackResolved))
                    {
                        var anchors = ReadFallbackAnchors(config.FallbackAnchorsJsonPath);
                        var fromFallback = TryPlaceAndScanMacro(page, fallbackResolved, config,
                            links, powers, areaLeft, areaBottom, areaRight, areaTop, grid, anchors);
                        if (fromFallback != null)
                            return fromFallback;
                    }
                }

                // Tier 3: Strict no-silent-fallback gate before procedural industrial chassis rendering.
                if (!config.AllowProceduralFallback)
                {
                    string partText = String.IsNullOrWhiteSpace(config.SwitchPartNumber) ? "unknown" : config.SwitchPartNumber;
                    throw new InvalidOperationException(
                        "MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED: Switch " + config.SwitchTag +
                        " (" + partText + ") lacks a verified RT=1 schematic macro. Ask the user whether to provide the official macro, swap to an in-stock model, or explicitly authorize AI procedural drawing (AllowProceduralFallback = true).");
                }
                return PlaceAdaptiveVectorSwitch(page, config, links, powers, areaLeft, areaBottom, areaRight, areaTop, grid);
            }

            private static string[] CollectSwitchMacroCandidates(Project project, SwitchTopologyConfig config)
            {
                var paths = new List<string>();
                if (project == null || String.IsNullOrWhiteSpace(config.SwitchPartNumber))
                    return paths.ToArray();
                string variant = String.IsNullOrWhiteSpace(config.SwitchArticleVariant) ? "1" : config.SwitchArticleVariant.Trim();
                var matchingArticles = EplanProjectCli.SafeProjectArticles(project).Where(a =>
                    a != null && a.IsValid &&
                    String.Equals(a.PartNr, config.SwitchPartNumber, StringComparison.OrdinalIgnoreCase)).ToList();
                var article = matchingArticles.FirstOrDefault(a =>
                        String.Equals((a.VariantNr ?? "").Trim(), variant, StringComparison.OrdinalIgnoreCase))
                    ?? matchingArticles.FirstOrDefault(a =>
                        String.IsNullOrWhiteSpace(a.VariantNr) ||
                        String.Equals(a.VariantNr.Trim(), "0", StringComparison.OrdinalIgnoreCase));
                if (article == null) return paths.ToArray();

                foreach (string raw in new[] {
                    SafePropString(article.Properties.ARTICLE_MACRO),
                    SafePropString(article.Properties.ARTICLE_GROUPSYMBOLMACRO)
                })
                {
                    if (String.IsNullOrWhiteSpace(raw)) continue;
                    string resolved = ResolveMacroFilePath(raw, config.MacroDirectory);
                    if (!String.IsNullOrWhiteSpace(resolved) && File.Exists(resolved) &&
                        !paths.Contains(resolved, StringComparer.OrdinalIgnoreCase))
                        paths.Add(resolved);
                }
                return paths.ToArray();
            }

            private static string ResolveMacroFilePath(string raw, string macroDirectory)
            {
                if (String.IsNullOrWhiteSpace(raw)) return null;
                try
                {
                    string trimmed = raw.Trim();
                    string expanded = PathMap.SubstitutePath(trimmed);
                    if (String.IsNullOrWhiteSpace(expanded)) expanded = trimmed;

                    if (Path.IsPathRooted(expanded))
                    {
                        string fullRooted = Path.GetFullPath(expanded);
                        if (File.Exists(fullRooted)) return fullRooted;
                    }
                    else
                    {
                        string root = PathMap.SubstitutePath("$(MD_MACROS)");
                        if (!String.IsNullOrWhiteSpace(root) && !String.Equals(root, "$(MD_MACROS)", StringComparison.OrdinalIgnoreCase))
                        {
                            string underMd = Path.GetFullPath(Path.Combine(root, expanded));
                            if (File.Exists(underMd)) return underMd;
                        }
                    }

                    if (!String.IsNullOrWhiteSpace(macroDirectory))
                    {
                        string dir = Path.GetFullPath(macroDirectory.Trim());
                        if (Directory.Exists(dir))
                        {
                            string cleanRel = expanded;
                            const string mdPrefix = "$(MD_MACROS)";
                            if (cleanRel.StartsWith(mdPrefix, StringComparison.OrdinalIgnoreCase))
                                cleanRel = cleanRel.Substring(mdPrefix.Length).TrimStart('\\', '/');
                            if (!Path.IsPathRooted(cleanRel))
                            {
                                string underDir = Path.GetFullPath(Path.Combine(dir, cleanRel));
                                if (File.Exists(underDir)) return underDir;
                            }
                            string fileName = Path.GetFileName(cleanRel);
                            if (!String.IsNullOrWhiteSpace(fileName))
                            {
                                string flatCand = Path.GetFullPath(Path.Combine(dir, fileName));
                                if (File.Exists(flatCand)) return flatCand;
                                string[] recursive = Directory.GetFiles(dir, fileName, SearchOption.AllDirectories);
                                if (recursive != null && recursive.Length > 0)
                                    return Path.GetFullPath(recursive[0]);
                            }
                        }
                    }

                    if (!Path.IsPathRooted(expanded))
                    {
                        string root = PathMap.SubstitutePath("$(MD_MACROS)");
                        expanded = Path.Combine(root, expanded);
                    }
                    return Path.GetFullPath(expanded);
                }
                catch (BaseException) { return null; }
                catch (ArgumentException) { return null; }
                catch (IOException) { return null; }
                catch (UnauthorizedAccessException) { return null; }
            }

            private static FallbackMacroAnchors ReadFallbackAnchors(string jsonPath)
            {
                if (String.IsNullOrWhiteSpace(jsonPath) || !File.Exists(jsonPath)) return null;
                var serializer = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
                var root = serializer.DeserializeObject(File.ReadAllText(jsonPath, Encoding.UTF8)) as IDictionary<string, object>;
                if (root == null) return null;
                var payload = root.ContainsKey("result") && root["result"] is IDictionary<string, object>
                    ? (IDictionary<string, object>)root["result"] : root;
                var anchors = new FallbackMacroAnchors();
                anchors.WidthMm = ReadJsonDouble(payload, "widthMm", 0.0);
                anchors.HeightMm = ReadJsonDouble(payload, "heightMm", 0.0);
                anchors.Variant = (int)Math.Round(ReadJsonDouble(payload, "variant", 0.0));

                object rawPorts;
                if (payload.TryGetValue("switchPortAnchors", out rawPorts) && rawPorts is IEnumerable)
                {
                    foreach (var item in (IEnumerable)rawPorts)
                    {
                        var dict = item as IDictionary<string, object>;
                        if (dict == null) continue;
                        string port = ReadJsonString(dict, "port");
                        string side = ReadJsonString(dict, "side");
                        if (String.IsNullOrWhiteSpace(port)) continue;
                        anchors.Ports.Add(new AnchorRow
                        {
                            port = port,
                            side = side,
                            x = ReadJsonDouble(dict, "x", 0.0),
                            y = ReadJsonDouble(dict, "y", 0.0)
                        });
                    }
                }
                object rawPower;
                if (payload.TryGetValue("powerPinAnchors", out rawPower) && rawPower is IEnumerable)
                {
                    foreach (var item in (IEnumerable)rawPower)
                    {
                        var dict = item as IDictionary<string, object>;
                        if (dict == null) continue;
                        string pin = ReadJsonString(dict, "pin");
                        string side = ReadJsonString(dict, "side");
                        if (String.IsNullOrWhiteSpace(pin)) continue;
                        anchors.PowerPins.Add(new PowerAnchorRow
                        {
                            pin = pin,
                            side = side,
                            x = ReadJsonDouble(dict, "x", 0.0),
                            y = ReadJsonDouble(dict, "y", 0.0)
                        });
                    }
                }
                return anchors;
            }

            private static double ReadJsonDouble(IDictionary<string, object> dict, string key, double fallback)
            {
                object val;
                if (dict == null || !dict.TryGetValue(key, out val) || val == null) return fallback;
                double parsed;
                return Double.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ? parsed : fallback;
            }

            private static string ReadJsonString(IDictionary<string, object> dict, string key)
            {
                object val;
                if (dict == null || !dict.TryGetValue(key, out val) || val == null) return "";
                return Convert.ToString(val, CultureInfo.InvariantCulture) ?? "";
            }

            private static PinBase.Directions ParseSideDirection(string side, PinBase.Directions fallback)
            {
                if (String.IsNullOrWhiteSpace(side)) return fallback;
                switch (side.Trim().ToLowerInvariant())
                {
                    case "left": return PinBase.Directions.Left;
                    case "right": return PinBase.Directions.Right;
                    case "up": case "top": return PinBase.Directions.Up;
                    case "down": case "bottom": return PinBase.Directions.Down;
                    default: return fallback;
                }
            }

            private static PlacedSwitchResult TryPlaceAndScanMacro(Page page, string macroPath, SwitchTopologyConfig config,
                List<SwitchStationLinkSpec> links, List<SwitchPowerFeedSpec> powers,
                double areaLeft, double areaBottom, double areaRight, double areaTop, double grid,
                FallbackMacroAnchors fallbackAnchors)
            {
                var variants = new List<int>();
                if (config.PreferredMacroVariant.HasValue)
                    variants.Add(config.PreferredMacroVariant.Value);
                if (fallbackAnchors != null && !variants.Contains(fallbackAnchors.Variant))
                    variants.Add(fallbackAnchors.Variant);
                for (int v = 0; v < 16; v++)
                    if (!variants.Contains(v)) variants.Add(v);

                var probeOrigin = new PointD(Snap((areaLeft + areaRight) / 2.0, grid),
                    Snap((areaBottom + areaTop) / 2.0, grid));

                int bestFaceplateVariant = -1;
                double bestFaceplateScore = -1.0;
                PointD bestFaceplateOrigin = probeOrigin;
                List<SwitchPortSnapshot> cachedAltPorts = null;
                bool altPortsProbed = false;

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

                    // Probe on an isolated scratch page so failed variants never leave invalidated handles on the target page.
                    PointD targetOrigin = probeOrigin;
                    bool nativePassed = false;
                    var probePage = new Page();
                    try
                    {
                        probePage.Create(page.Project, DocumentType.Circuit, new PagePropertyList());
                        var probePriorPlacements = CapturePlacementIds(probePage);
                        var probePriorFunctions = CaptureFunctionIds(probePage);
                        InsertAndUngroupMacro(probePage, macroPath, variant, probeOrigin, probePriorPlacements);
                        Function probeHost;
                        Dictionary<string, Function> probePortFuncs;
                        Dictionary<string, Function> probePowerFuncs;
                        var probeScanned = ScanInsertedMacroGeometry(probePage, probeOrigin, probePriorPlacements,
                            probePriorFunctions, grid, fallbackAnchors, powers,
                            out probeHost, out probePortFuncs, out probePowerFuncs);
                        if (probeScanned != null && probeHost != null)
                        {
                            ResolvePowerPinAliases(probeScanned, probePowerFuncs, powers, config);
                            bool allLinksCovered = links.All(l => probeScanned.NetworkPorts.Any(p =>
                                String.Equals(p.Name, l.SwitchPort, StringComparison.OrdinalIgnoreCase)));
                            bool allPowersCovered = powers.All(pw => probeScanned.PowerPins.Any(p =>
                                String.Equals(p.Name, pw.PinName, StringComparison.OrdinalIgnoreCase)));
                            if (allLinksCovered && allPowersCovered)
                            {
                                var probePlanned = PlanSwitchTopologyLayout(probeScanned, links, powers,
                                    areaLeft, areaBottom, areaRight, areaTop);
                                targetOrigin = probePlanned.TargetMacroOrigin;
                                nativePassed = true;
                            }
                            else
                            {
                                // Valid RT=1 faceplate macro without all embedded NWB* ports (e.g., 2D faceplate + X80 power pins):
                                // probe RT=4 (Overview) / RT=2 (SingleLine) of the same .ema or derive clean edge anchors.
                                if (!altPortsProbed)
                                {
                                    cachedAltPorts = ProbeAlternateRepresentationPorts(page.Project, macroPath);
                                    altPortsProbed = true;
                                }
                                SupplementFaceplateAnchors(probeScanned, config, links, powers, cachedAltPorts, grid);
                                bool supLinksOk = links.All(l => probeScanned.NetworkPorts.Any(p =>
                                    String.Equals(p.Name, l.SwitchPort, StringComparison.OrdinalIgnoreCase)));
                                bool supPowersOk = powers.All(pw => probeScanned.PowerPins.Any(p =>
                                    String.Equals(p.Name, pw.PinName, StringComparison.OrdinalIgnoreCase)));
                                if (supLinksOk && supPowersOk)
                                {
                                    var supPlanned = PlanSwitchTopologyLayout(probeScanned, links, powers,
                                        areaLeft, areaBottom, areaRight, areaTop);
                                    double score = probeScanned.BodyBounds.Width * probeScanned.BodyBounds.Height +
                                        probeScanned.GraphicPlacementCount * 50.0 +
                                        probePowerFuncs.Count * 10000.0 + probePortFuncs.Count * 20000.0 +
                                        (config.PreferredMacroVariant.HasValue && variant == config.PreferredMacroVariant.Value ? 1000000.0 : 0.0);
                                    if (score > bestFaceplateScore)
                                    {
                                        bestFaceplateScore = score;
                                        bestFaceplateVariant = variant;
                                        bestFaceplateOrigin = supPlanned.TargetMacroOrigin;
                                    }
                                }
                            }
                        }
                    }
                    catch (BaseException) { nativePassed = false; }
                    catch (ArgumentException) { nativePassed = false; }
                    catch (InvalidOperationException) { nativePassed = false; }
                    finally
                    {
                        try { if (probePage.IsValid) probePage.Remove(); }
                        catch (BaseException) { }
                    }

                    if (!nativePassed) continue;

                    var nativePlaced = CommitMacroVariant(page, macroPath, variant, targetOrigin, config,
                        links, powers, areaLeft, areaBottom, areaRight, areaTop, grid, fallbackAnchors, null);
                    if (nativePlaced != null)
                        return nativePlaced;
                }

                // Pass 2: Place the best valid RT=1 vendor faceplate variant and populate discovered/derived NWB1CPPO ports.
                if (bestFaceplateVariant >= 0)
                {
                    var faceplatePlaced = CommitMacroVariant(page, macroPath, bestFaceplateVariant, bestFaceplateOrigin, config,
                        links, powers, areaLeft, areaBottom, areaRight, areaTop, grid, fallbackAnchors, cachedAltPorts);
                    if (faceplatePlaced != null)
                        return faceplatePlaced;
                }
                return null;
            }

            private static PlacedSwitchResult CommitMacroVariant(Page page, string macroPath, int variant, PointD targetOrigin,
                SwitchTopologyConfig config, List<SwitchStationLinkSpec> links, List<SwitchPowerFeedSpec> powers,
                double areaLeft, double areaBottom, double areaRight, double areaTop, double grid,
                FallbackMacroAnchors fallbackAnchors, List<SwitchPortSnapshot> altPorts)
            {
                var priorPlacements = CapturePlacementIds(page);
                var priorFunctions = CaptureFunctionIds(page);
                try
                {
                    InsertAndUngroupMacro(page, macroPath, variant, targetOrigin, priorPlacements);
                    Function host;
                    Dictionary<string, Function> portFuncs;
                    Dictionary<string, Function> powerFuncs;
                    var scanned = ScanInsertedMacroGeometry(page, targetOrigin, priorPlacements,
                        priorFunctions, grid, fallbackAnchors, powers, out host, out portFuncs, out powerFuncs);
                    if (scanned == null || host == null)
                    {
                        RollbackNewPlacements(page, priorPlacements);
                        return null;
                    }
                    ResolvePowerPinAliases(scanned, powerFuncs, powers, config);
                    if (altPorts != null ||
                        !links.All(l => scanned.NetworkPorts.Any(p => String.Equals(p.Name, l.SwitchPort, StringComparison.OrdinalIgnoreCase))) ||
                        !powers.All(pw => scanned.PowerPins.Any(p => String.Equals(p.Name, pw.PinName, StringComparison.OrdinalIgnoreCase))))
                    {
                        SupplementFaceplateAnchors(scanned, config, links, powers, altPorts, grid);
                    }
                    scanned.IsFixedInPlace = true;
                    var planned = PlanSwitchTopologyLayout(scanned, links, powers,
                        areaLeft, areaBottom, areaRight, areaTop);

                    ConfigureSwitchHost(page, host, config, planned, priorFunctions);
                    if (fallbackAnchors == null)
                        CleanVendorMacroSilkscreenTexts(page, priorPlacements, planned.PlannedBodyBounds);
                    var res = new PlacedSwitchResult
                    {
                        Host = host,
                        Geometry = scanned,
                        Layout = planned,
                        FromVendorMacro = fallbackAnchors == null,
                        IsVectorFallback = false
                    };
                    foreach (var kv in portFuncs) res.PortFunctions[kv.Key] = kv.Value;
                    foreach (var kv in powerFuncs) res.PowerFunctions[kv.Key] = kv.Value;
                    return res;
                }
                catch (BaseException)
                {
                    RollbackNewPlacements(page, priorPlacements);
                    return null;
                }
                catch (ArgumentException)
                {
                    RollbackNewPlacements(page, priorPlacements);
                    return null;
                }
                catch (InvalidOperationException)
                {
                    RollbackNewPlacements(page, priorPlacements);
                    return null;
                }
            }

            private static List<SwitchPortSnapshot> ProbeAlternateRepresentationPorts(Project project, string macroPath)
            {
                var discovered = new List<SwitchPortSnapshot>();
                if (project == null || String.IsNullOrWhiteSpace(macroPath)) return discovered;

                var repTypes = new[]
                {
                    Tuple.Create(WindowMacro.Enums.RepresentationType.Overview, DocumentType.Overview),
                    Tuple.Create(WindowMacro.Enums.RepresentationType.SingleLine, DocumentType.Circuit)
                };
                for (int r = 0; r < repTypes.Length; r++)
                {
                    var repType = repTypes[r].Item1;
                    var docType = repTypes[r].Item2;
                    for (int variant = 0; variant < 8; variant++)
                    {
                        bool opened = false;
                        try
                        {
                            using (var probeMacro = new WindowMacro())
                            {
                                probeMacro.Open(macroPath, project, repType, variant, false);
                                opened = probeMacro.RepresentationType == repType;
                            }
                        }
                        catch (BaseException) { opened = false; }
                        catch (ApplicationException) { opened = false; }
                        catch (IOException) { opened = false; }
                        if (!opened) continue;

                        var scratch = new Page();
                        try
                        {
                            scratch.Create(project, docType, new PagePropertyList());
                            var priorPlacements = CapturePlacementIds(scratch);
                            var priorFunctions = CaptureFunctionIds(scratch);
                            var origin = new PointD(100.0, 100.0);
                            new Insert().WindowMacro(macroPath, repType, variant,
                                scratch, origin, Insert.MoveKind.Absolute, WindowMacro.Enums.NumerationMode.None);
                            foreach (var group in scratch.AllFirstLevelPlacements.OfType<Group>()
                                .Where(g => g.IsValid && !priorPlacements.Contains(g.ObjectIdentifier.ToString())).ToArray())
                            {
                                group.DeepUnGroup();
                            }

                            var addedFuncs = scratch.Functions
                                .Where(f => f != null && f.IsValid && !priorFunctions.Contains(f.ObjectIdentifier.ToString()) &&
                                    !(f is ConnectionDefinitionPoint))
                                .ToArray();
                            var rawPorts = new List<Tuple<string, double, double, PinBase.Directions>>();
                            foreach (var fn in addedFuncs)
                            {
                                if (fn.Pins == null || fn.Pins.Length == 0) continue;
                                string symbol = SafeReadString(() => fn.SymbolVariant.SymbolName);
                                bool isNetFunc = fn is BusTerminal || symbol.StartsWith("NWB", StringComparison.OrdinalIgnoreCase);
                                bool isDcpLike = symbol.StartsWith("DCP", StringComparison.OrdinalIgnoreCase);
                                if (!isNetFunc && !isDcpLike) continue;
                                for (int i = 0; i < fn.Pins.Length; i++)
                                {
                                    var pin = fn.Pins[i];
                                    string pn = SafeReadString(() => pin.Name).Trim();
                                    if (pn.Length == 0)
                                        pn = SafePropString(fn.Properties.FUNC_CONNECTIONDESIGNATION[i + 1]).Trim();
                                    if (pn.Length == 0) continue;
                                    if (!isNetFunc && (!SilkscreenPortNamePattern.IsMatch(pn) || IsPowerPinPotential(pin.PinPotential)))
                                        continue;
                                    if (rawPorts.Any(p => String.Equals(p.Item1, pn, StringComparison.OrdinalIgnoreCase)))
                                        continue;
                                    PointD abs = PinAbsolute(fn, i);
                                    rawPorts.Add(Tuple.Create(pn, abs.X, abs.Y, pin.Direction));
                                }
                            }
                            if (rawPorts.Count > 0)
                            {
                                double minX = rawPorts.Min(p => p.Item2);
                                double maxX = rawPorts.Max(p => p.Item2);
                                double minY = rawPorts.Min(p => p.Item3);
                                double maxY = rawPorts.Max(p => p.Item3);
                                double spanX = maxX - minX;
                                double spanY = maxY - minY;
                                foreach (var rp in rawPorts)
                                {
                                    // Store normalized relative coordinates in [0..1] inside SwitchPortSnapshot for body mapping.
                                    double normX = spanX > 1.0 ? (rp.Item2 - minX) / spanX : 0.5;
                                    double normY = spanY > 1.0 ? (rp.Item3 - minY) / spanY : 0.5;
                                    discovered.Add(new SwitchPortSnapshot(rp.Item1, normX, normY, rp.Item4, false, "NWB1CPPO"));
                                }
                                return discovered;
                            }
                        }
                        catch (BaseException) { }
                        finally
                        {
                            try { if (scratch.IsValid) scratch.Remove(); }
                            catch (BaseException) { }
                        }
                    }
                }
                return discovered;
            }

            private static bool IsPowerPinPotential(Eplan.EplApi.Base.Enums.PinPotentialType potential)
            {
                return potential == Eplan.EplApi.Base.Enums.PinPotentialType.L ||
                    potential == Eplan.EplApi.Base.Enums.PinPotentialType.N ||
                    potential == Eplan.EplApi.Base.Enums.PinPotentialType.PE ||
                    potential == Eplan.EplApi.Base.Enums.PinPotentialType.PEN ||
                    potential == Eplan.EplApi.Base.Enums.PinPotentialType.Plus ||
                    potential == Eplan.EplApi.Base.Enums.PinPotentialType.M ||
                    potential == Eplan.EplApi.Base.Enums.PinPotentialType.Minus;
            }

            private static bool IsExplicitRequestedPowerPin(List<SwitchPowerFeedSpec> requestedPowers, string pinName)
            {
                if (requestedPowers == null || String.IsNullOrWhiteSpace(pinName)) return false;
                string trimmed = pinName.Trim();
                for (int i = 0; i < requestedPowers.Count; i++)
                {
                    var pw = requestedPowers[i];
                    if (pw == null || String.IsNullOrWhiteSpace(pw.PinName)) continue;
                    string req = pw.PinName.Trim();
                    if (String.Equals(req, trimmed, StringComparison.OrdinalIgnoreCase)) return true;
                    int colon = trimmed.LastIndexOf(':');
                    if (colon >= 0 && colon + 1 < trimmed.Length &&
                        String.Equals(trimmed.Substring(colon + 1).Trim(), req, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }

            private static bool IsSiemensX80PowerContext(SwitchTopologyConfig config, SwitchGeometrySnapshot snapshot)
            {
                if (config != null)
                {
                    string part = (config.SwitchPartNumber ?? "").Trim().ToUpperInvariant();
                    string model = (config.SwitchModelCaption ?? "").Trim().ToUpperInvariant();
                    string desc = (config.SwitchDescription ?? "").Trim().ToUpperInvariant();
                    if (part.StartsWith("SIE.", StringComparison.Ordinal) ||
                        part.StartsWith("6GK", StringComparison.Ordinal) ||
                        part.IndexOf("SIEMENS", StringComparison.Ordinal) >= 0 ||
                        part.IndexOf("SCALANCE", StringComparison.Ordinal) >= 0 ||
                        model.IndexOf("SIEMENS", StringComparison.Ordinal) >= 0 ||
                        model.IndexOf("SCALANCE", StringComparison.Ordinal) >= 0 ||
                        model.IndexOf("X80", StringComparison.Ordinal) >= 0 ||
                        desc.IndexOf("SIEMENS", StringComparison.Ordinal) >= 0 ||
                        desc.IndexOf("SCALANCE", StringComparison.Ordinal) >= 0 ||
                        desc.IndexOf("X80", StringComparison.Ordinal) >= 0)
                        return true;
                }
                if (snapshot != null && snapshot.PowerPins != null)
                {
                    for (int i = 0; i < snapshot.PowerPins.Count; i++)
                    {
                        var pin = snapshot.PowerPins[i];
                        if (pin == null) continue;
                        string n = (pin.Name ?? "").Trim().ToUpperInvariant();
                        string sym = (pin.SymbolName ?? "").Trim().ToUpperInvariant();
                        if (n.StartsWith("X80:", StringComparison.Ordinal) ||
                            sym.IndexOf("X80", StringComparison.Ordinal) >= 0)
                            return true;
                    }
                }
                return false;
            }

            private static string ClassifyPowerRoleFamily(string token)
            {
                if (String.IsNullOrWhiteSpace(token)) return "";
                string u = token.Trim().ToUpperInvariant();
                if (u == "PE" || u == "FE" || u == "EARTH" || u == "SHIELD" || u == "GND_PE") return "PE";
                if (u == "L2+" || u == "V2+" || u == "US2" || u == "US2+" || u == "P2+" || u == "+V2" || u == "PWR2+") return "POS2";
                if (u == "M2" || u == "V2-" || u == "P2-" || u == "-V2" || u == "US2-" || u == "GND2" || u == "0V2" || u == "PWR2-") return "NEG2";
                if (u == "L+" || u == "L1+" || u == "V1+" || u == "US1" || u == "US1+" || u == "P1+" || u == "+V1" || u == "PWR1+" ||
                    u == "+24V" || u == "24V" || u == "DC24V" || u == "+24VDC" || u == "PWR+") return "POS1";
                if (u == "M" || u == "M1" || u == "V1-" || u == "P1-" || u == "-V1" || u == "US1-" || u == "PWR1-" ||
                    u == "0V" || u == "0V1" || u == "GND" || u == "GND1" || u == "L-" || u == "PWR-" || u == "COM") return "NEG1";
                if (u == "L" || u == "AC L" || u == "ACL" || u == "L1" || u == "LINE") return "AC_L";
                if (u == "N" || u == "AC N" || u == "ACN" || u == "NEUTRAL") return "AC_N";
                return "";
            }

            private static bool IsPureNumericPowerPinName(string name)
            {
                if (String.IsNullOrWhiteSpace(name)) return false;
                string s = name.Trim();
                int colon = s.LastIndexOf(':');
                if (colon >= 0 && colon + 1 < s.Length) s = s.Substring(colon + 1).Trim();
                if (s.Length == 0) return false;
                for (int i = 0; i < s.Length; i++)
                    if (!Char.IsDigit(s[i])) return false;
                return true;
            }

            private static bool DoesNumericPowerPinMatchByMetadata(SwitchPortSnapshot candidate,
                Dictionary<string, Function> powerFuncs, string reqFamily)
            {
                if (candidate == null || String.IsNullOrEmpty(reqFamily) || powerFuncs == null) return false;
                Function fn;
                if (!powerFuncs.TryGetValue(candidate.Name, out fn) || fn == null) return false;
                if (fn.Pins != null)
                {
                    for (int i = 0; i < fn.Pins.Length; i++)
                    {
                        var pin = fn.Pins[i];
                        string pn = SafeReadString(() => pin.Name).Trim();
                        if (pn.Length == 0) pn = SafePropString(fn.Properties.FUNC_CONNECTIONDESIGNATION[i + 1]).Trim();
                        if (!String.Equals(pn, candidate.Name, StringComparison.OrdinalIgnoreCase)) continue;
                        var pot = pin.PinPotential;
                        if (reqFamily == "PE" && (pot == Eplan.EplApi.Base.Enums.PinPotentialType.PE || pot == Eplan.EplApi.Base.Enums.PinPotentialType.PEN))
                            return true;
                        if ((reqFamily == "POS1" || reqFamily == "POS2") && pot == Eplan.EplApi.Base.Enums.PinPotentialType.Plus)
                            return true;
                        if ((reqFamily == "NEG1" || reqFamily == "NEG2") &&
                            (pot == Eplan.EplApi.Base.Enums.PinPotentialType.M || pot == Eplan.EplApi.Base.Enums.PinPotentialType.Minus))
                            return true;
                        if (reqFamily == "AC_L" && pot == Eplan.EplApi.Base.Enums.PinPotentialType.L)
                            return true;
                        if (reqFamily == "AC_N" && pot == Eplan.EplApi.Base.Enums.PinPotentialType.N)
                            return true;
                    }
                }
                if (fn.Pins == null || fn.Pins.Length == 1)
                {
                    string desc = SafePropString(fn.Properties.FUNC_TEXT).Trim().ToUpperInvariant();
                    if (desc.Length > 0)
                    {
                        if (reqFamily == "PE" && (desc.IndexOf("PE", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("FE", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("EARTH", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("接地", StringComparison.Ordinal) >= 0))
                            return true;
                        if (reqFamily == "POS1" && (desc.IndexOf("US1", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("V1+", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("L1+", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("L+", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("24V", StringComparison.Ordinal) >= 0))
                            return true;
                        if (reqFamily == "POS2" && (desc.IndexOf("US2", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("V2+", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("L2+", StringComparison.Ordinal) >= 0))
                            return true;
                        if (reqFamily == "NEG1" && (desc.IndexOf("V1-", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("M1", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("0V", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("GND", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("L-", StringComparison.Ordinal) >= 0))
                            return true;
                        if (reqFamily == "NEG2" && (desc.IndexOf("V2-", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("M2", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("GND2", StringComparison.Ordinal) >= 0))
                            return true;
                        if (reqFamily == "AC_L" && (desc.IndexOf("AC L", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("LINE", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("火线", StringComparison.Ordinal) >= 0))
                            return true;
                        if (reqFamily == "AC_N" && (desc.IndexOf("AC N", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("NEUTRAL", StringComparison.Ordinal) >= 0 ||
                            desc.IndexOf("零线", StringComparison.Ordinal) >= 0))
                            return true;
                    }
                }
                return false;
            }

            private static void ResolvePowerPinAliases(SwitchGeometrySnapshot snapshot,
                Dictionary<string, Function> powerFuncs, List<SwitchPowerFeedSpec> requestedPowers,
                SwitchTopologyConfig config)
            {
                if (snapshot == null || requestedPowers == null || requestedPowers.Count == 0 || snapshot.PowerPins.Count == 0)
                    return;
                bool allowSiemensX80Numeric = IsSiemensX80PowerContext(config, snapshot);
                var claimedPhysical = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // First mark exact matches as claimed so aliases never steal another feed's exact pin.
                for (int i = 0; i < requestedPowers.Count; i++)
                {
                    var pw = requestedPowers[i];
                    if (pw == null || String.IsNullOrWhiteSpace(pw.PinName)) continue;
                    string req = pw.PinName.Trim();
                    var exact = snapshot.PowerPins.FirstOrDefault(p =>
                        p != null && String.Equals(p.Name, req, StringComparison.OrdinalIgnoreCase));
                    if (exact != null) claimedPhysical.Add(exact.Name);
                }

                foreach (var pw in requestedPowers)
                {
                    if (pw == null || String.IsNullOrWhiteSpace(pw.PinName)) continue;
                    string req = pw.PinName.Trim();
                    if (snapshot.PowerPins.Any(p => p != null && String.Equals(p.Name, req, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    // 1. Match stripped connector prefix (e.g., "X80:1" -> "1", or "PWR:US1" -> "US1").
                    var colonMatch = snapshot.PowerPins.FirstOrDefault(p =>
                    {
                        if (p == null || claimedPhysical.Contains(p.Name)) return false;
                        int colon = p.Name.LastIndexOf(':');
                        return colon >= 0 && colon + 1 < p.Name.Length &&
                            String.Equals(p.Name.Substring(colon + 1).Trim(), req, StringComparison.OrdinalIgnoreCase);
                    });
                    if (colonMatch != null)
                    {
                        claimedPhysical.Add(colonMatch.Name);
                        snapshot.PowerPins.Add(new SwitchPortSnapshot(req, colonMatch.X, colonMatch.Y,
                            colonMatch.Direction, true, colonMatch.SymbolName));
                        Function fn;
                        if (powerFuncs != null && powerFuncs.TryGetValue(colonMatch.Name, out fn) && !powerFuncs.ContainsKey(req))
                            powerFuncs[req] = fn;
                        continue;
                    }

                    // 2. Semantic power alias matching (numeric 1/2/3 strictly gated on Siemens/X80/SCALANCE context).
                    string[] aliases = ResolvePowerPinSemanticAliases(req, allowSiemensX80Numeric);
                    SwitchPortSnapshot aliasMatch = null;
                    for (int a = 0; a < aliases.Length && aliasMatch == null; a++)
                    {
                        string cand = aliases[a];
                        aliasMatch = snapshot.PowerPins.FirstOrDefault(p =>
                        {
                            if (p == null || claimedPhysical.Contains(p.Name)) return false;
                            if (String.Equals(p.Name, cand, StringComparison.OrdinalIgnoreCase)) return true;
                            int colon = p.Name.LastIndexOf(':');
                            return colon >= 0 && colon + 1 < p.Name.Length &&
                                String.Equals(p.Name.Substring(colon + 1).Trim(), cand, StringComparison.OrdinalIgnoreCase);
                        });
                    }

                    // 3. On non-Siemens macros with numeric pins, only map via explicit pin description or PinPotential metadata.
                    if (aliasMatch == null)
                    {
                        string reqFamily = ClassifyPowerRoleFamily(req);
                        if (reqFamily.Length == 0 && !String.IsNullOrWhiteSpace(pw.RoleLabel))
                            reqFamily = ClassifyPowerRoleFamily(pw.RoleLabel);
                        if (reqFamily.Length > 0)
                        {
                            aliasMatch = snapshot.PowerPins.FirstOrDefault(p =>
                                p != null && !claimedPhysical.Contains(p.Name) &&
                                IsPureNumericPowerPinName(p.Name) &&
                                DoesNumericPowerPinMatchByMetadata(p, powerFuncs, reqFamily));
                        }
                    }

                    if (aliasMatch != null)
                    {
                        claimedPhysical.Add(aliasMatch.Name);
                        snapshot.PowerPins.Add(new SwitchPortSnapshot(req, aliasMatch.X, aliasMatch.Y,
                            aliasMatch.Direction, true, aliasMatch.SymbolName));
                        Function fn;
                        if (powerFuncs != null && powerFuncs.TryGetValue(aliasMatch.Name, out fn) && !powerFuncs.ContainsKey(req))
                            powerFuncs[req] = fn;
                    }
                }
            }

            private static string[] ResolvePowerPinSemanticAliases(string pinName, bool allowSiemensX80Numeric)
            {
                string upper = pinName.Trim().ToUpperInvariant();
                if (upper == "PE" || upper == "FE" || upper == "EARTH" || upper == "GND_PE")
                    return allowSiemensX80Numeric ? new[] { "FE", "PE", "1" } : new[] { "FE", "PE" };
                if (upper == "L2+" || upper == "V2+" || upper == "US2" || upper == "US2+" || upper == "P2+" || upper == "+V2" || upper == "PWR2+")
                    return new[] { "L2+", "V2+", "US2", "US2+", "P2+", "+V2", "PWR2+" };
                if (upper == "M2" || upper == "V2-" || upper == "P2-" || upper == "-V2" || upper == "US2-" || upper == "GND2" || upper == "0V2" || upper == "PWR2-")
                    return new[] { "M2", "V2-", "P2-", "-V2", "US2-", "GND2", "0V2", "PWR2-" };
                if (upper == "L+" || upper == "L1+" || upper == "V1+" || upper == "US1" || upper == "US1+" || upper == "P1+" || upper == "+V1" ||
                    upper == "24V" || upper == "+24V" || upper == "DC24V" || upper == "+24VDC" || upper == "PWR1+")
                    return allowSiemensX80Numeric
                        ? new[] { "L+", "L1+", "V1+", "US1", "US1+", "+24V", "24V", "P1+", "+V1", "PWR1+", "3" }
                        : new[] { "L+", "L1+", "V1+", "US1", "US1+", "+24V", "24V", "P1+", "+V1", "PWR1+" };
                if (upper == "M" || upper == "M1" || upper == "V1-" || upper == "P1-" || upper == "-V1" || upper == "US1-" ||
                    upper == "0V" || upper == "0V1" || upper == "GND" || upper == "GND1" || upper == "L-" || upper == "PWR1-")
                    return allowSiemensX80Numeric
                        ? new[] { "M", "M1", "V1-", "0V", "GND", "L-", "P1-", "-V1", "US1-", "GND1", "2" }
                        : new[] { "M", "M1", "V1-", "0V", "GND", "L-", "P1-", "-V1", "US1-", "GND1" };
                if (upper == "L" || upper == "AC L" || upper == "ACL" || upper == "L1" || upper == "LINE")
                    return new[] { "L", "AC L", "ACL", "L1", "LINE" };
                if (upper == "N" || upper == "AC N" || upper == "ACN" || upper == "NEUTRAL")
                    return new[] { "N", "AC N", "ACN", "NEUTRAL" };
                if (allowSiemensX80Numeric)
                {
                    if (upper == "1") return new[] { "PE", "FE" };
                    if (upper == "2") return new[] { "M", "M1", "0V", "GND", "L-" };
                    if (upper == "3") return new[] { "L+", "L1+", "+24V", "24V", "US1" };
                }
                return new string[0];
            }

            private static int ExtractTrailingPortNumber(string portName, int fallbackOrder)
            {
                if (String.IsNullOrWhiteSpace(portName)) return fallbackOrder;
                string s = portName.Trim();
                int end = s.Length - 1;
                while (end >= 0 && !Char.IsDigit(s[end])) end--;
                if (end < 0) return fallbackOrder;
                int start = end;
                while (start > 0 && Char.IsDigit(s[start - 1])) start--;
                int val;
                return Int32.TryParse(s.Substring(start, end - start + 1), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out val) ? val : fallbackOrder;
            }

            private static void SupplementFaceplateAnchors(SwitchGeometrySnapshot snapshot, SwitchTopologyConfig config,
                List<SwitchStationLinkSpec> links, List<SwitchPowerFeedSpec> powers,
                List<SwitchPortSnapshot> discoveredAltPorts, double grid)
            {
                if (snapshot == null || snapshot.BodyBounds == null) return;
                var b = snapshot.BodyBounds;

                // 1. Map any ports discovered from RT=4 (Overview) / RT=2 (SingleLine) onto the RT=1 faceplate edges.
                if (discoveredAltPorts != null && discoveredAltPorts.Count > 0)
                {
                    var altLeft = new List<SwitchPortSnapshot>();
                    var altRight = new List<SwitchPortSnapshot>();
                    bool hasDistinctSides = discoveredAltPorts.Any(p => p.Direction == PinBase.Directions.Left || p.X < 0.35) &&
                        discoveredAltPorts.Any(p => p.Direction == PinBase.Directions.Right || p.X > 0.65);
                    if (hasDistinctSides)
                    {
                        foreach (var ap in discoveredAltPorts)
                        {
                            if (ap.Direction == PinBase.Directions.Left || (ap.Direction != PinBase.Directions.Right && ap.X < 0.5))
                                altLeft.Add(ap);
                            else
                                altRight.Add(ap);
                        }
                    }
                    else
                    {
                        var ordered = discoveredAltPorts
                            .Select((p, idx) => new { Port = p, Num = ExtractTrailingPortNumber(p.Name, idx + 1), Idx = idx })
                            .OrderBy(x => x.Num).ThenBy(x => x.Idx)
                            .Select(x => x.Port)
                            .ToList();
                        int leftN = ordered.Count >= 2 ? (ordered.Count + 1) / 2 : 0;
                        altLeft.AddRange(ordered.Take(leftN));
                        altRight.AddRange(ordered.Skip(leftN));
                    }
                    PlaceDerivedSidePorts(snapshot, b, altLeft.Select(p => p.Name).ToList(), PinBase.Directions.Left, grid);
                    PlaceDerivedSidePorts(snapshot, b, altRight.Select(p => p.Name).ToList(), PinBase.Directions.Right, grid);
                }

                // 2. For any remaining requested link ports (pure 2D RT=1 faceplate macros),
                // align first to printed faceplate silkscreen jack labels (e.g. P1..P16 / X1..X16), then derive clean edge anchors.
                var missingLinks = links == null ? new List<SwitchStationLinkSpec>() : links
                    .Where(l => l != null && !String.IsNullOrWhiteSpace(l.SwitchPort) &&
                        !snapshot.NetworkPorts.Any(p => String.Equals(p.Name, l.SwitchPort.Trim(), StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                if (missingLinks.Count > 0 && snapshot.SilkscreenPortAnchors != null && snapshot.SilkscreenPortAnchors.Count > 0)
                {
                    var usedLeftYs = snapshot.NetworkPorts
                        .Where(p => p != null && InferHorizontalDirection(p, b) == PinBase.Directions.Left)
                        .Select(p => p.Y).ToList();
                    var usedRightYs = snapshot.NetworkPorts
                        .Where(p => p != null && InferHorizontalDirection(p, b) == PinBase.Directions.Right)
                        .Select(p => p.Y).ToList();
                    double minPortY = Math.Min(b.CenterY, SnapUp(b.Bottom + 4.0, grid));
                    double maxPortY = Math.Max(b.CenterY, SnapDown(b.Top - 4.0, grid));
                    if (minPortY > maxPortY)
                    {
                        minPortY = b.Bottom + 2.0;
                        maxPortY = b.Top - 2.0;
                    }
                    double minGap = Math.Max(4.0, grid);
                    var stillMissing = new List<SwitchStationLinkSpec>();
                    for (int i = 0; i < missingLinks.Count; i++)
                    {
                        var link = missingLinks[i];
                        string portName = link.SwitchPort.Trim();
                        PointD silkAnchor;
                        if (!snapshot.SilkscreenPortAnchors.TryGetValue(portName, out silkAnchor))
                        {
                            stillMissing.Add(link);
                            continue;
                        }
                        PinBase.Directions side;
                        if (config != null && config.FallbackPortDistribution == SwitchPortDistribution.LeftOnly)
                            side = PinBase.Directions.Left;
                        else if (config != null && config.FallbackPortDistribution == SwitchPortDistribution.RightOnly)
                            side = PinBase.Directions.Right;
                        else
                            side = silkAnchor.X < b.CenterX ? PinBase.Directions.Left : PinBase.Directions.Right;

                        var sideYs = side == PinBase.Directions.Left ? usedLeftYs : usedRightYs;
                        double edgeX = side == PinBase.Directions.Left ? b.Left : b.Right;
                        double py = Math.Max(minPortY, Math.Min(maxPortY, Snap(silkAnchor.Y, grid)));
                        if (sideYs.Any(y => Math.Abs(y - py) < minGap - CoordinateTolerance))
                        {
                            bool foundFree = false;
                            for (int step = 1; step <= 32 && !foundFree; step++)
                            {
                                double downY = py - step * grid;
                                if (downY >= minPortY - CoordinateTolerance &&
                                    !sideYs.Any(y => Math.Abs(y - downY) < minGap - CoordinateTolerance))
                                {
                                    py = downY;
                                    foundFree = true;
                                    break;
                                }
                                double upY = py + step * grid;
                                if (upY <= maxPortY + CoordinateTolerance &&
                                    !sideYs.Any(y => Math.Abs(y - upY) < minGap - CoordinateTolerance))
                                {
                                    py = upY;
                                    foundFree = true;
                                }
                            }
                            if (!foundFree)
                            {
                                stillMissing.Add(link);
                                continue;
                            }
                        }
                        sideYs.Add(py);
                        snapshot.NetworkPorts.Add(new SwitchPortSnapshot(portName, edgeX, py, side, false, "NWB1CPPO"));
                    }
                    missingLinks = stillMissing;
                }
                if (missingLinks.Count > 0)
                {
                    SwitchPortDistribution dist = config != null && config.FallbackPortDistribution.HasValue
                        ? config.FallbackPortDistribution.Value
                        : (missingLinks.Count >= 2 ? SwitchPortDistribution.Bilateral : SwitchPortDistribution.RightOnly);
                    var orderedMissing = missingLinks
                        .Select((l, idx) => new { Name = l.SwitchPort.Trim(), Num = ExtractTrailingPortNumber(l.SwitchPort, idx + 1), Idx = idx })
                        .OrderBy(x => x.Num).ThenBy(x => x.Idx)
                        .Select(x => x.Name)
                        .ToList();
                    int leftCount = dist == SwitchPortDistribution.LeftOnly ? orderedMissing.Count
                        : (dist == SwitchPortDistribution.Bilateral ? (orderedMissing.Count + 1) / 2 : 0);
                    PlaceDerivedSidePorts(snapshot, b, orderedMissing.Take(leftCount).ToList(), PinBase.Directions.Left, grid);
                    PlaceDerivedSidePorts(snapshot, b, orderedMissing.Skip(leftCount).ToList(), PinBase.Directions.Right, grid);
                }

                // 3. If a pure 2D faceplate macro has 0 embedded power pins, derive clean edge power anchors.
                if (powers != null && powers.Count > 0 && snapshot.PowerPins.Count == 0)
                {
                    PinBase.Directions powerDir = config != null && config.FallbackPowerDirection != PinBase.Directions.Undefined
                        ? config.FallbackPowerDirection : PinBase.Directions.Down;
                    int n = powers.Count;
                    for (int i = 0; i < n; i++)
                    {
                        double frac = (i + 1.0) / (n + 1.0);
                        double px = powerDir == PinBase.Directions.Left ? b.Left
                            : (powerDir == PinBase.Directions.Right ? b.Right : Snap(b.Left + b.Width * frac, grid));
                        double py = powerDir == PinBase.Directions.Down ? b.Bottom
                            : (powerDir == PinBase.Directions.Up ? b.Top : Snap(b.Bottom + b.Height * frac, grid));
                        snapshot.PowerPins.Add(new SwitchPortSnapshot(powers[i].PinName.Trim(), px, py, powerDir, true, "DCP"));
                    }
                }
            }

            private static void PlaceDerivedSidePorts(SwitchGeometrySnapshot snapshot, SwitchRectBounds b,
                List<string> portNames, PinBase.Directions side, double grid)
            {
                if (portNames == null || portNames.Count == 0) return;
                var pending = portNames
                    .Where(n => !String.IsNullOrWhiteSpace(n) &&
                        !snapshot.NetworkPorts.Any(p => String.Equals(p.Name, n.Trim(), StringComparison.OrdinalIgnoreCase)))
                    .Select(n => n.Trim())
                    .ToList();
                if (pending.Count == 0) return;

                double edgeX = side == PinBase.Directions.Left ? b.Left : b.Right;
                double minPad = Math.Min(12.0, Math.Max(4.0, b.Height * 0.10));
                double usableH = Math.Max(0.0, b.Height - 2.0 * minPad);
                var usedYs = snapshot.NetworkPorts
                    .Where(p => p != null && InferHorizontalDirection(p, b) == side)
                    .Select(p => p.Y).ToList();
                double minY = b.Bottom + 2.0;
                double maxY = b.Top - 2.0;
                int totalOnSide = usedYs.Count + pending.Count;
                double maxEvenGap = totalOnSide > 1 ? Math.Max(1.0, (maxY - minY) / (totalOnSide - 1)) : Math.Max(4.0, grid);
                double minGap = Math.Min(Math.Max(4.0, grid), Math.Max(1.0, maxEvenGap * 0.85));
                Func<double, double> resolveFreeY = desired =>
                {
                    double clamped = Math.Max(minY, Math.Min(maxY, desired));
                    if (!usedYs.Any(u => Math.Abs(u - clamped) < minGap - CoordinateTolerance))
                        return clamped;
                    for (int s = 1; s <= 64; s++)
                    {
                        double down = clamped - s * grid;
                        if (down >= minY - CoordinateTolerance &&
                            !usedYs.Any(u => Math.Abs(u - down) < minGap - CoordinateTolerance))
                            return down;
                        double up = clamped + s * grid;
                        if (up <= maxY + CoordinateTolerance &&
                            !usedYs.Any(u => Math.Abs(u - up) < minGap - CoordinateTolerance))
                            return up;
                    }
                    // Fine de-collision fallback for high-density 16-port switches on compact bodies:
                    // choose the Y in [minY, maxY] maximizing minimum distance to all already-used Ys.
                    double bestY = clamped;
                    double bestDist = -1.0;
                    double fineStep = Math.Min(1.0, Math.Max(0.25, minGap * 0.5));
                    for (double cand = maxY; cand >= minY - CoordinateTolerance; cand -= fineStep)
                    {
                        double c = Math.Max(minY, cand);
                        double nearest = Double.PositiveInfinity;
                        for (int k = 0; k < usedYs.Count; k++)
                        {
                            double d = Math.Abs(usedYs[k] - c);
                            if (d < nearest) nearest = d;
                        }
                        if (nearest > bestDist + 1e-6 ||
                            (Math.Abs(nearest - bestDist) <= 1e-6 && Math.Abs(c - clamped) < Math.Abs(bestY - clamped)))
                        {
                            bestDist = nearest;
                            bestY = c;
                        }
                    }
                    return bestY;
                };

                if (pending.Count == 1)
                {
                    double y = Snap(b.CenterY, grid);
                    if (y < minY || y > maxY) y = b.CenterY;
                    y = resolveFreeY(y);
                    usedYs.Add(y);
                    snapshot.NetworkPorts.Add(new SwitchPortSnapshot(pending[0], edgeX, y, side, false, "NWB1CPPO"));
                    return;
                }

                double rawStep = usableH / (pending.Count - 1);
                double step = rawStep >= grid ? SnapDown(rawStep, grid) : Math.Max(1.0, rawStep);
                if (step > rawStep) step = rawStep;
                if (step < 1.0) step = Math.Max(0.5, (maxY - minY) / Math.Max(1, pending.Count - 1));
                double span = (pending.Count - 1) * step;
                double topY = Snap(b.CenterY + span / 2.0, grid);
                if (topY > maxY) topY = SnapDown(maxY, grid);
                if (topY > maxY) topY = maxY;
                if (topY - span < minY) topY = Math.Min(maxY, b.CenterY + span / 2.0);

                for (int i = 0; i < pending.Count; i++)
                {
                    double py = resolveFreeY(topY - i * step);
                    usedYs.Add(py);
                    snapshot.NetworkPorts.Add(new SwitchPortSnapshot(pending[i], edgeX, py, side, false, "NWB1CPPO"));
                }
            }

            private static HashSet<string> CapturePlacementIds(Page page)
            {
                return new HashSet<string>(page.AllFirstLevelPlacements
                    .Where(p => p != null && p.IsValid)
                    .Select(p => p.ObjectIdentifier.ToString()), StringComparer.Ordinal);
            }

            private static HashSet<string> CaptureFunctionIds(Page page)
            {
                return new HashSet<string>(page.Functions
                    .Where(f => f != null && f.IsValid)
                    .Select(f => f.ObjectIdentifier.ToString()), StringComparer.Ordinal);
            }

            private static void InsertAndUngroupMacro(Page page, string macroPath, int variant, PointD origin,
                HashSet<string> priorPlacements)
            {
                new Insert().WindowMacro(macroPath, WindowMacro.Enums.RepresentationType.MultiLine, variant,
                    page, origin, Insert.MoveKind.Absolute, WindowMacro.Enums.NumerationMode.None);
                foreach (var group in page.AllFirstLevelPlacements.OfType<Group>()
                    .Where(g => g.IsValid && !priorPlacements.Contains(g.ObjectIdentifier.ToString())).ToArray())
                {
                    group.DeepUnGroup();
                }
            }

            private static void RollbackNewPlacements(Page page, HashSet<string> priorPlacements)
            {
                foreach (var item in page.AllFirstLevelPlacements
                    .Where(p => p != null && p.IsValid && !priorPlacements.Contains(p.ObjectIdentifier.ToString())).ToArray())
                {
                    try { if (item.IsValid) item.Remove(); }
                    catch (BaseException) { }
                }
            }

            private static bool IsMacroMetadataPlacement(Placement item)
            {
                if (item == null) return true;
                string typeName = item.GetType().Name;
                return String.Equals(typeName, "MacroBox", StringComparison.Ordinal) ||
                    String.Equals(typeName, "PlaceHolder", StringComparison.Ordinal);
            }

            private static bool IsOriginSentinelBox(PointD[] box)
            {
                if (box == null || box.Length < 2) return true;
                double minX = Double.PositiveInfinity, minY = Double.PositiveInfinity;
                double maxX = Double.NegativeInfinity, maxY = Double.NegativeInfinity;
                for (int i = 0; i < box.Length; i++)
                {
                    if (!IsFinite(box[i].X) || !IsFinite(box[i].Y)) return true;
                    if (box[i].X < minX) minX = box[i].X;
                    if (box[i].X > maxX) maxX = box[i].X;
                    if (box[i].Y < minY) minY = box[i].Y;
                    if (box[i].Y > maxY) maxY = box[i].Y;
                }
                return Math.Abs(minX) < 1e-6 && Math.Abs(maxX) < 1e-6 &&
                    Math.Abs(minY) < 1e-6 && Math.Abs(maxY) < 1e-6;
            }

            private static SwitchGeometrySnapshot ScanInsertedMacroGeometry(Page page, PointD origin,
                HashSet<string> priorPlacements, HashSet<string> priorFunctions, double grid,
                FallbackMacroAnchors fallbackAnchors, List<SwitchPowerFeedSpec> requestedPowers,
                out Function host, out Dictionary<string, Function> portFuncs, out Dictionary<string, Function> powerFuncs)
            {
                portFuncs = new Dictionary<string, Function>(StringComparer.OrdinalIgnoreCase);
                powerFuncs = new Dictionary<string, Function>(StringComparer.OrdinalIgnoreCase);
                host = null;

                var addedFunctions = page.Functions
                    .Where(f => f != null && f.IsValid && !priorFunctions.Contains(f.ObjectIdentifier.ToString()) &&
                        !(f is ConnectionDefinitionPoint))
                    .ToArray();
                if (addedFunctions.Length == 0) return null;

                var resolvedHost = addedFunctions.FirstOrDefault(f => f.IsMainFunction)
                    ?? addedFunctions.FirstOrDefault(f => f is BoxedDevice || f is PLC)
                    ?? addedFunctions[0];
                host = resolvedHost;

                var addedPlacements = page.AllFirstLevelPlacements
                    .Where(p => p != null && p.IsValid && !priorPlacements.Contains(p.ObjectIdentifier.ToString()))
                    .ToArray();
                var graphicPoints = new List<PointD>();
                int graphicCount = 0;
                foreach (var item in addedPlacements)
                {
                    if (item is G.TextBase) continue;
                    if (IsMacroMetadataPlacement(item)) continue;
                    if (item is Function) continue;
                    var box = item.GetBoundingBox();
                    if (IsOriginSentinelBox(box)) continue;
                    graphicPoints.AddRange(box);
                    graphicCount++;
                }

                bool hasCompactGraphics = false;
                if (graphicPoints.Count >= 2)
                {
                    double gW = graphicPoints.Max(p => p.X) - graphicPoints.Min(p => p.X);
                    double gH = graphicPoints.Max(p => p.Y) - graphicPoints.Min(p => p.Y);
                    hasCompactGraphics = gW > 1.0 && gH > 1.0 && gW <= 180.0;
                }

                var bodyPoints = new List<PointD>(graphicPoints);
                var hostBox = resolvedHost.GetBoundingBox();
                if (!IsOriginSentinelBox(hostBox))
                {
                    double hW = hostBox.Max(p => p.X) - hostBox.Min(p => p.X);
                    if (!(hasCompactGraphics && hW > 180.0))
                        bodyPoints.AddRange(hostBox);
                }
                if (bodyPoints.Count < 2) return null;

                var bounds = new SwitchRectBounds(
                    bodyPoints.Min(p => p.X), bodyPoints.Min(p => p.Y),
                    bodyPoints.Max(p => p.X), bodyPoints.Max(p => p.Y));
                if (!(bounds.Width > 1.0) || !(bounds.Height > 1.0)) return null;

                var snapshot = new SwitchGeometrySnapshot
                {
                    BodyBounds = bounds,
                    MacroOrigin = origin,
                    GridMm = grid,
                    GraphicPlacementCount = graphicCount
                };

                // Record printed faceplate silkscreen port jack labels (e.g. P1..P16 / X1..X16) for jack-aligned port derivation.
                foreach (var item in addedPlacements)
                {
                    if (item is G.PropertyPlacement) continue;
                    var txt = item as G.Text;
                    if (txt == null) continue;
                    string plain = ExtractPlainText(txt);
                    if (plain.Length == 0 || !SilkscreenPortNamePattern.IsMatch(plain)) continue;
                    PointD anchor;
                    PointD[] tbox = null;
                    try { tbox = txt.GetBoundingBox(); }
                    catch (BaseException) { tbox = null; }
                    if (!IsOriginSentinelBox(tbox))
                    {
                        anchor = new PointD(
                            (tbox.Min(p => p.X) + tbox.Max(p => p.X)) / 2.0,
                            (tbox.Min(p => p.Y) + tbox.Max(p => p.Y)) / 2.0);
                    }
                    else
                    {
                        anchor = txt.Location;
                    }
                    if (anchor.X < bounds.Left - 2.0 || anchor.X > bounds.Right + 2.0 ||
                        anchor.Y < bounds.Bottom - 2.0 || anchor.Y > bounds.Top + 2.0)
                        continue;
                    PointD existing;
                    if (!snapshot.SilkscreenPortAnchors.TryGetValue(plain, out existing) || anchor.Y > existing.Y)
                        snapshot.SilkscreenPortAnchors[plain] = anchor;
                }

                // Scan pins across ALL inserted functions (including multi-pin power blocks, BusTerminals, and DCP ports).
                foreach (var fn in addedFunctions)
                {
                    if (fn.Pins == null || fn.Pins.Length == 0) continue;
                    string symbol = SafeReadString(() => fn.SymbolVariant.SymbolName);
                    bool isNetworkFunc = fn is BusTerminal ||
                        symbol.StartsWith("NWB", StringComparison.OrdinalIgnoreCase);
                    bool isDcpLike = symbol.StartsWith("DCP", StringComparison.OrdinalIgnoreCase);
                    for (int i = 0; i < fn.Pins.Length; i++)
                    {
                        var pin = fn.Pins[i];
                        string pinName = SafeReadString(() => pin.Name).Trim();
                        if (pinName.Length == 0)
                            pinName = SafePropString(fn.Properties.FUNC_CONNECTIONDESIGNATION[i + 1]).Trim();
                        if (pinName.Length == 0) continue;
                        PointD abs = PinAbsolute(fn, i);
                        bool isNetworkPin = isNetworkFunc ||
                            (isDcpLike && SilkscreenPortNamePattern.IsMatch(pinName) &&
                             !IsPowerPinPotential(pin.PinPotential) &&
                             !IsExplicitRequestedPowerPin(requestedPowers, pinName));
                        if (isNetworkPin)
                        {
                            if (!portFuncs.ContainsKey(pinName))
                            {
                                portFuncs[pinName] = fn;
                                snapshot.NetworkPorts.Add(new SwitchPortSnapshot(pinName, abs.X, abs.Y, pin.Direction, false, symbol));
                            }
                        }
                        else
                        {
                            if (!powerFuncs.ContainsKey(pinName))
                            {
                                powerFuncs[pinName] = fn;
                                snapshot.PowerPins.Add(new SwitchPortSnapshot(pinName, abs.X, abs.Y, pin.Direction, true, symbol));
                            }
                        }
                    }
                }

                // Supplement with reviewed fallback anchors JSON when using a body-only fallback macro.
                if (fallbackAnchors != null)
                {
                    foreach (var row in fallbackAnchors.Ports)
                    {
                        if (snapshot.NetworkPorts.Any(p => String.Equals(p.Name, row.port, StringComparison.OrdinalIgnoreCase)))
                            continue;
                        var dir = ParseSideDirection(row.side, PinBase.Directions.Right);
                        snapshot.NetworkPorts.Add(new SwitchPortSnapshot(row.port, origin.X + row.x, origin.Y + row.y, dir, false, "NWB1CPPO"));
                    }
                    foreach (var row in fallbackAnchors.PowerPins)
                    {
                        if (snapshot.PowerPins.Any(p => String.Equals(p.Name, row.pin, StringComparison.OrdinalIgnoreCase)))
                            continue;
                        var dir = ParseSideDirection(row.side, PinBase.Directions.Down);
                        snapshot.PowerPins.Add(new SwitchPortSnapshot(row.pin, origin.X + row.x, origin.Y + row.y, dir, true, "DCP"));
                    }
                    if (requestedPowers != null && requestedPowers.Count > 0 && snapshot.PowerPins.Count == 0)
                    {
                        int n = requestedPowers.Count;
                        double spanW = bounds.Width;
                        for (int i = 0; i < n; i++)
                        {
                            double px = Snap(bounds.Left + spanW * (i + 1.0) / (n + 1.0), grid);
                            snapshot.PowerPins.Add(new SwitchPortSnapshot(requestedPowers[i].PinName,
                                px, bounds.Bottom, PinBase.Directions.Down, true, "DCP"));
                        }
                    }
                }

                return snapshot;
            }

            private static PlacedSwitchResult PlaceAdaptiveVectorSwitch(Page page, SwitchTopologyConfig config,
                List<SwitchStationLinkSpec> links, List<SwitchPowerFeedSpec> powers,
                double areaLeft, double areaBottom, double areaRight, double areaTop, double grid)
            {
                int linkCount = links.Count;
                int powerCount = powers.Count;
                SwitchPortDistribution dist = config.FallbackPortDistribution.HasValue
                    ? config.FallbackPortDistribution.Value
                    : (linkCount >= 2 ? SwitchPortDistribution.Bilateral : (linkCount == 1 ? SwitchPortDistribution.RightOnly : SwitchPortDistribution.Empty));
                PinBase.Directions powerDir = config.FallbackPowerDirection == PinBase.Directions.Undefined
                    ? PinBase.Directions.Down : config.FallbackPowerDirection;

                int leftCount = dist == SwitchPortDistribution.LeftOnly ? linkCount
                    : (dist == SwitchPortDistribution.Bilateral ? (linkCount + 1) / 2 : 0);
                int rightCount = linkCount - leftCount;
                int maxSidePorts = Math.Max(1, Math.Max(leftCount, rightCount));

                double maxUsableBodyH = Math.Max(48.0, (areaTop - areaBottom) - 52.0);
                double portPitch = Math.Max(grid, Math.Min(Math.Max(16.0, 4.0 * grid),
                    SnapDown(maxUsableBodyH / (maxSidePorts + 1), grid)));
                double rawBodyW = (powerDir == PinBase.Directions.Down || powerDir == PinBase.Directions.Up)
                    ? Math.Max(52.0, (powerCount + 1) * 12.0) : 56.0;
                double bodyW = Math.Min(96.0, SnapUp(Math.Max(52.0, rawBodyW), grid));
                double bodyH = SnapUp(Math.Max(56.0, Math.Max((maxSidePorts + 1) * portPitch,
                    (powerDir == PinBase.Directions.Left || powerDir == PinBase.Directions.Right)
                        ? (powerCount + 1) * 12.0 : 56.0)), grid);

                var synthetic = new SwitchGeometrySnapshot
                {
                    BodyBounds = new SwitchRectBounds(0.0, 0.0, bodyW, bodyH),
                    MacroOrigin = new PointD(0.0, 0.0),
                    GridMm = grid
                };

                if (leftCount > 0)
                {
                    double step = Math.Max(grid, SnapDown(bodyH / (leftCount + 1), grid));
                    double span = (leftCount - 1) * step;
                    double topY = Snap((bodyH + span) / 2.0, grid);
                    for (int i = 0; i < leftCount; i++)
                    {
                        double py = topY - i * step;
                        synthetic.NetworkPorts.Add(new SwitchPortSnapshot(links[i].SwitchPort, 0.0, py, PinBase.Directions.Left, false, "NWB1CPPO"));
                    }
                }
                if (rightCount > 0)
                {
                    double step = Math.Max(grid, SnapDown(bodyH / (rightCount + 1), grid));
                    double span = (rightCount - 1) * step;
                    double topY = Snap((bodyH + span) / 2.0, grid);
                    for (int i = 0; i < rightCount; i++)
                    {
                        double py = topY - i * step;
                        synthetic.NetworkPorts.Add(new SwitchPortSnapshot(links[leftCount + i].SwitchPort, bodyW, py, PinBase.Directions.Right, false, "NWB1CPPO"));
                    }
                }
                for (int i = 0; i < powerCount; i++)
                {
                    double frac = (i + 1.0) / (powerCount + 1.0);
                    double px, py;
                    if (powerDir == PinBase.Directions.Down)
                    {
                        px = Snap(bodyW * frac, grid);
                        py = 0.0;
                    }
                    else if (powerDir == PinBase.Directions.Up)
                    {
                        px = Snap(bodyW * frac, grid);
                        py = bodyH;
                    }
                    else if (powerDir == PinBase.Directions.Left)
                    {
                        px = 0.0;
                        py = Snap(bodyH * frac, grid);
                    }
                    else
                    {
                        px = bodyW;
                        py = Snap(bodyH * frac, grid);
                    }
                    synthetic.PowerPins.Add(new SwitchPortSnapshot(powers[i].PinName, px, py, powerDir, true, "DCP"));
                }

                var planned = PlanSwitchTopologyLayout(synthetic, links, powers,
                    areaLeft, areaBottom, areaRight, areaTop);
                var b = planned.PlannedBodyBounds;

                var host = AddDeviceBox(page, config.SwitchTag, new PointD(b.Left, b.Bottom),
                    new PointD(b.Right, b.Top), config.SwitchDescription, null, config.SwitchArticleVariant);
                host.IsMainFunction = true;
                host.VisibleName = ShortVisibleTag(config.SwitchTag);
                if (host.Name != config.SwitchTag) host.Name = config.SwitchTag;
                if (!String.IsNullOrWhiteSpace(config.SwitchPartNumber))
                    AttachArticleSafe(host, config.SwitchPartNumber, config.SwitchArticleVariant, false, new PointD(0, 0));

                StyleSwitchHostLabels(page, host, config, planned);

                // Draw detailed procedural industrial switch chassis (never a bare empty rectangle).
                DrawProceduralSwitchChassis(page, config, planned);

                return new PlacedSwitchResult
                {
                    Host = host,
                    Geometry = synthetic,
                    Layout = planned,
                    FromVendorMacro = false,
                    IsVectorFallback = true
                };
            }

            private static void SetTextColor(G.Text text, short colorId)
            {
                if (text == null) return;
                var p = text.Pen;
                text.Pen = new G.Pen(colorId, p.StyleId, 1.0, p.Width, p.LineEndType);
            }

            private static string ResolvePowerStripLabel(SwitchTopologyConfig config, PlannedSwitchLayout planned)
            {
                if (config != null && !String.IsNullOrWhiteSpace(config.PowerStripLabel))
                    return config.PowerStripLabel.Trim();
                bool hasX80 = false;
                bool hasAc = false;
                bool hasRedundant = false;
                string connectorPrefix = "";
                if (planned != null && planned.PowerFeeds != null)
                {
                    for (int i = 0; i < planned.PowerFeeds.Count; i++)
                    {
                        var pf = planned.PowerFeeds[i];
                        if (pf == null) continue;
                        string pin = (pf.PinName ?? "").Trim().ToUpperInvariant();
                        string net = (pf.Spec != null && pf.Spec.NetName != null) ? pf.Spec.NetName.Trim().ToUpperInvariant() : "";
                        if (pin.StartsWith("X80:", StringComparison.Ordinal)) hasX80 = true;
                        int colon = pin.IndexOf(':');
                        if (colon > 0 && connectorPrefix.Length == 0)
                            connectorPrefix = pin.Substring(0, colon);
                        string fam = ClassifyPowerRoleFamily(pin);
                        if (fam == "AC_L" || fam == "AC_N" || net.IndexOf("230V", StringComparison.Ordinal) >= 0 ||
                            net.IndexOf("110V", StringComparison.Ordinal) >= 0 || net.IndexOf("AC", StringComparison.Ordinal) >= 0)
                            hasAc = true;
                        if (fam == "POS2" || fam == "NEG2")
                            hasRedundant = true;
                    }
                }
                if (hasX80 || (IsSiemensX80PowerContext(config, null) && !hasAc))
                    return "X80 · DC 24V";
                string supplyText = hasAc ? "AC POWER" : (hasRedundant ? "DC 24V (REDUNDANT)" : "DC 24V");
                if (connectorPrefix.Length > 0)
                    return connectorPrefix + " · " + supplyText;
                return "PWR · " + supplyText;
            }

            private static void DrawProceduralSwitchChassis(Page page, SwitchTopologyConfig config, PlannedSwitchLayout planned)
            {
                var b = planned.PlannedBodyBounds;

                // 1. Outer heavy industrial chassis bezel (0.30 mm black) + recessed inner panel bezel.
                var outerBezel = new G.Rectangle();
                outerBezel.Create(page);
                outerBezel.SetArea(new PointD(b.Left, b.Bottom), new PointD(b.Right, b.Top));
                outerBezel.Pen = new G.Pen(0, 0, 1.0, 0.30, outerBezel.Pen.LineEndType);

                if (b.Width > 12.0 && b.Height > 16.0)
                {
                    var innerBezel = new G.Rectangle();
                    innerBezel.Create(page);
                    innerBezel.SetArea(new PointD(b.Left + 1.6, b.Bottom + 1.6), new PointD(b.Right - 1.6, b.Top - 1.6));
                    innerBezel.Pen = new G.Pen(8, 0, 1.0, 0.14, innerBezel.Pen.LineEndType);
                }

                // 2. Top brand/model header compartment + divider rule.
                double headerBottom = b.Top - 10.0;
                if (headerBottom > b.Bottom + 18.0)
                {
                    var headerRule = new G.Line();
                    headerRule.Create(page, new PointD(b.Left, headerBottom), new PointD(b.Right, headerBottom));
                    headerRule.Pen = new G.Pen(0, 0, 1.0, 0.22, headerRule.Pen.LineEndType);

                    string headerText = !String.IsNullOrWhiteSpace(config.SwitchModelCaption)
                        ? config.SwitchModelCaption.Trim()
                        : (!String.IsNullOrWhiteSpace(config.SwitchPartNumber)
                            ? config.SwitchPartNumber.Trim()
                            : "INDUSTRIAL SWITCH");
                    var headerLbl = AddZoneLabel(page, headerText, new PointD(b.CenterX, (b.Top + headerBottom) / 2.0), 1.55);
                    headerLbl.Justification = G.TextBase.JustificationType.MiddleCenter;
                    SetTextColor(headerLbl, 5);
                }

                // 3. Status LED indicator bank (PWR / RUN / LNK / ALM).
                double ledRowY = b.Top - 14.2;
                double ledRuleY = b.Top - 18.0;
                if (ledRuleY > b.Bottom + 16.0 && b.Width >= 28.0)
                {
                    string[] ledTags = { "PWR", "RUN", "LNK", "ALM" };
                    int ledCount = b.Width >= 44.0 ? 4 : 3;
                    double span = Math.Min(b.Width - 10.0, ledCount * 9.0);
                    double startX = b.CenterX - span / 2.0 + span / (2.0 * ledCount);
                    double stepX = span / ledCount;
                    for (int i = 0; i < ledCount; i++)
                    {
                        double lx = startX + i * stepX;
                        var led = new G.Arc();
                        led.Create(page);
                        led.SetCircle(new PointD(lx, ledRowY + 0.8), 0.9);
                        led.Pen = new G.Pen(0, 0, 1.0, 0.16, led.Pen.LineEndType);
                        var ledLbl = AddZoneLabel(page, ledTags[i], new PointD(lx, ledRowY - 1.2), 1.05);
                        ledLbl.Justification = G.TextBase.JustificationType.TopCenter;
                        SetTextColor(ledLbl, 5);
                    }
                    var ledDivider = new G.Line();
                    ledDivider.Create(page, new PointD(b.Left + 1.6, ledRuleY), new PointD(b.Right - 1.6, ledRuleY));
                    ledDivider.Pen = new G.Pen(8, 0, 1.0, 0.14, ledDivider.Pen.LineEndType);
                }

                // 4. Recessed RJ45 port pockets + activity LEDs along active port edges.
                foreach (var link in planned.StationLinks)
                {
                    double py = link.SwitchPinPoint.Y;
                    if (py - 3.2 < b.Bottom + 1.6 || py + 3.2 > b.Top - 1.6) continue;
                    bool onRight = link.SwitchPortDirection == PinBase.Directions.Right;
                    double rx1 = onRight ? (b.Right - 4.8) : (b.Left + 1.2);
                    double rx2 = onRight ? (b.Right - 1.2) : (b.Left + 4.8);
                    var recess = new G.Rectangle();
                    recess.Create(page);
                    recess.SetArea(new PointD(rx1, py - 2.6), new PointD(rx2, py + 2.6));
                    recess.Pen = new G.Pen(0, 0, 1.0, 0.16, recess.Pen.LineEndType);

                    double latchX = onRight ? (rx1 + 1.0) : (rx2 - 1.0);
                    var latch = new G.Line();
                    latch.Create(page, new PointD(latchX, py - 1.4), new PointD(latchX, py + 1.4));
                    latch.Pen = new G.Pen(8, 0, 1.0, 0.12, latch.Pen.LineEndType);
                }

                // 5. Data-driven power terminal strip compartment + screw-terminal circles along the power edge.
                if (planned.PowerFeeds.Count > 0)
                {
                    var dir = planned.PowerFeeds[0].PinDirection;
                    if (dir == PinBase.Directions.Down && b.Height >= 34.0)
                    {
                        double stripTop = b.Bottom + 11.0;
                        var stripLine = new G.Line();
                        stripLine.Create(page, new PointD(b.Left, stripTop), new PointD(b.Right, stripTop));
                        stripLine.Pen = new G.Pen(0, 0, 1.0, 0.20, stripLine.Pen.LineEndType);

                        string stripLabel = ResolvePowerStripLabel(config, planned);
                        double stripH = 1.25;
                        double stripEstW = EstimateSwitchTextWidthMm(stripLabel, stripH);
                        if (stripEstW > b.Width - 4.0 && stripEstW > CoordinateTolerance)
                            stripH = Math.Max(0.95, stripH * ((b.Width - 4.0) / stripEstW));
                        var pwrLbl = AddZoneLabel(page, stripLabel, new PointD(b.CenterX, stripTop - 1.4), stripH);
                        pwrLbl.Justification = G.TextBase.JustificationType.TopCenter;
                        SetTextColor(pwrLbl, 5);

                        foreach (var pf in planned.PowerFeeds)
                        {
                            var screw = new G.Arc();
                            screw.Create(page);
                            screw.SetCircle(new PointD(pf.PinPoint.X, b.Bottom + 4.0), 1.05);
                            screw.Pen = new G.Pen(0, 0, 1.0, 0.16, screw.Pen.LineEndType);
                        }
                    }
                    else if (dir == PinBase.Directions.Up && b.Height >= 34.0)
                    {
                        foreach (var pf in planned.PowerFeeds)
                        {
                            var screw = new G.Arc();
                            screw.Create(page);
                            screw.SetCircle(new PointD(pf.PinPoint.X, b.Top - 3.0), 1.05);
                            screw.Pen = new G.Pen(0, 0, 1.0, 0.16, screw.Pen.LineEndType);
                        }
                    }
                    else if (dir == PinBase.Directions.Left || dir == PinBase.Directions.Right)
                    {
                        double sx = dir == PinBase.Directions.Left ? (b.Left + 3.2) : (b.Right - 3.2);
                        foreach (var pf in planned.PowerFeeds)
                        {
                            var screw = new G.Arc();
                            screw.Create(page);
                            screw.SetCircle(new PointD(sx, pf.PinPoint.Y), 1.05);
                            screw.Pen = new G.Pen(0, 0, 1.0, 0.16, screw.Pen.LineEndType);
                        }
                    }
                }
            }

            private static void PlacePowerFeedWireLabel(Page page, PlannedPowerFeed feed)
            {
                if (feed == null || feed.Spec == null || String.IsNullOrWhiteSpace(feed.Spec.NetName)) return;
                if (feed.RouteVertices == null || feed.RouteVertices.Length < 2) return;
                PointD start = feed.RouteVertices[feed.RouteVertices.Length - 2];
                PointD end = feed.RouteVertices[feed.RouteVertices.Length - 1];
                var mid = new PointD((start.X + end.X) / 2.0, (start.Y + end.Y) / 2.0);
                string net = feed.Spec.NetName.Trim();
                string role = String.IsNullOrWhiteSpace(feed.Spec.RoleLabel) ? "" : feed.Spec.RoleLabel.Trim().ToUpperInvariant();
                string color = (role == "PE" || role == "FE" || String.Equals(net, "PE", StringComparison.OrdinalIgnoreCase))
                    ? "GNYE"
                    : "BU";
                var cdp = AddWireNumber(page, net, mid, color, true, 0);
                if (cdp == null) return;
                bool fannedRight = (feed.PinDirection == PinBase.Directions.Down || feed.PinDirection == PinBase.Directions.Up) &&
                    feed.InterruptionPoint.X > feed.PinPoint.X + CoordinateTolerance;
                if (fannedRight)
                {
                    cdp.SwitchLocalPropertyPlacements(true);
                    foreach (var old in cdp.PropertyPlacements.ToArray())
                        if (old.IsValid) old.Remove();
                    EplanApiToolkit.AppendProperty(cdp, Property(31011),
                        new PointD(0.8, 0.0), 1.45, G.TextBase.JustificationType.MiddleLeft);
                }
            }

            private static void ConfigureSwitchHost(Page page, Function host, SwitchTopologyConfig config,
                PlannedSwitchLayout planned, HashSet<string> priorFunctions)
            {
                host.Name = config.SwitchTag;
                host.VisibleName = ShortVisibleTag(config.SwitchTag);
                host.IsMainFunction = true;
                if (host.Name != config.SwitchTag) host.Name = config.SwitchTag;
                if (!String.IsNullOrWhiteSpace(config.SwitchDescription))
                    host.Properties.FUNC_TEXT = Localized(config.SwitchDescription);

                if (!String.IsNullOrWhiteSpace(config.SwitchPartNumber))
                {
                    string variant = String.IsNullOrWhiteSpace(config.SwitchArticleVariant) ? "1" : config.SwitchArticleVariant;
                    foreach (var existing in host.ArticleReferences.Where(a =>
                        !String.Equals(a.PartNr, config.SwitchPartNumber, StringComparison.OrdinalIgnoreCase) ||
                        !String.Equals(a.VariantNr, variant, StringComparison.OrdinalIgnoreCase)).ToArray())
                    {
                        host.RemoveArticleReference(existing);
                    }
                    AttachArticleSafe(host, config.SwitchPartNumber, variant, false, new PointD(0, 0));
                }

                foreach (var child in page.Functions.Where(f => f != null && f.IsValid &&
                    !priorFunctions.Contains(f.ObjectIdentifier.ToString()) &&
                    !(f is ConnectionDefinitionPoint) && !f.Equals(host)).ToArray())
                {
                    var savedPins = new string[child.Pins != null ? child.Pins.Length : 0];
                    for (int i = 0; i < savedPins.Length; i++)
                    {
                        string pn = SafeReadString(() => child.Pins[i].Name).Trim();
                        if (pn.Length == 0) pn = SafePropString(child.Properties.FUNC_CONNECTIONDESIGNATION[i + 1]).Trim();
                        savedPins[i] = pn;
                    }
                    child.IsMainFunction = false;
                    child.VisibleName = "";
                    child.Name = config.SwitchTag;
                    for (int i = 0; i < savedPins.Length; i++)
                    {
                        if (!String.IsNullOrWhiteSpace(savedPins[i]))
                        {
                            try { child.Properties.FUNC_CONNECTIONDESIGNATION[i + 1] = savedPins[i]; }
                            catch (BaseException) { }
                        }
                    }
                }

                StyleSwitchHostLabels(page, host, config, planned);
            }

            private static readonly System.Text.RegularExpressions.Regex SilkscreenPortNamePattern =
                new System.Text.RegularExpressions.Regex(
                    @"^(?:[PX]\d{1,2}|ETH\d{1,2}|LAN\d{1,2}|[GF]E\d{1,2}|SFP\d{1,2}|PORT\s*\d{1,2}|Gi[\d/]+)\z",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant);

            private static readonly HashSet<string> TinyPowerGlyphTokens = new HashSet<string>(
                new[] { "L", "+", "-", "M", "GND", "FE", "PE", "DC", "L+", "L-", "0V" },
                StringComparer.OrdinalIgnoreCase);

            private sealed class SilkscreenTextEntry
            {
                public G.Text Text;
                public string Plain;
                public double Height;
                public bool IsVertical;
                public bool IsTinyPowerGlyph;
                public SwitchRectBounds Bounds;
                public bool Removed;
            }

            private static double EstimateSwitchTextWidthMm(string text, double textHeight)
            {
                if (String.IsNullOrWhiteSpace(text)) return 0.0;
                double w = 0.0;
                for (int i = 0; i < text.Length; i++)
                    w += text[i] > 0x7F ? textHeight * 1.45 : textHeight * 0.80;
                return w;
            }

            private static string ExtractPlainText(G.Text text)
            {
                if (text == null) return "";
                try
                {
                    object contents = text.Contents;
                    if (contents == null) return "";
                    string raw = null;
                    var getAsStr = contents.GetType().GetMethod("GetAsString", Type.EmptyTypes);
                    if (getAsStr != null)
                        raw = getAsStr.Invoke(contents, null) as string;
                    if (String.IsNullOrEmpty(raw))
                        raw = contents.ToString();
                    if (String.IsNullOrWhiteSpace(raw)) return "";

                    string[] parts = raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < parts.Length; i++)
                    {
                        string part = parts[i].Trim();
                        int at = part.IndexOf('@');
                        string clean = (at >= 0 && at + 1 < part.Length) ? part.Substring(at + 1).Trim() : part;
                        if (clean.Length > 0) return clean;
                    }
                    return raw.Trim();
                }
                catch (BaseException) { return ""; }
                catch (AmbiguousMatchException) { return ""; }
                catch (TargetInvocationException) { return ""; }
                catch (InvalidOperationException) { return ""; }
            }

            private static SwitchRectBounds EstimateSilkscreenTextBounds(G.Text text, string plainText, out bool isVertical)
            {
                double h = text.Height > 0.1 ? text.Height : 1.6;
                PointD[] box = null;
                try { box = text.GetBoundingBox(); }
                catch (BaseException) { box = null; }
                bool hasRawBox = !IsOriginSentinelBox(box);
                double rawMinX, rawMinY, rawMaxX, rawMaxY;
                if (hasRawBox)
                {
                    rawMinX = box.Min(p => p.X);
                    rawMaxX = box.Max(p => p.X);
                    rawMinY = box.Min(p => p.Y);
                    rawMaxY = box.Max(p => p.Y);
                }
                else
                {
                    double estW = Math.Max(h * 0.8, EstimateSwitchTextWidthMm(plainText, h));
                    rawMinX = text.Location.X;
                    rawMaxX = text.Location.X + estW;
                    rawMinY = text.Location.Y;
                    rawMaxY = text.Location.Y + h;
                }

                double rawW = Math.Max(0.4, rawMaxX - rawMinX);
                double rawH = Math.Max(0.4, rawMaxY - rawMinY);
                isVertical = rawH > rawW * 1.8 && plainText.Length >= 3;
                double cx = (rawMinX + rawMaxX) / 2.0;
                double cy = (rawMinY + rawMaxY) / 2.0;

                // PDF glyph ascent/descent spans ~1.55x EPLAN nominal text height along the character-height axis.
                double padW = isVertical
                    ? Math.Max(rawW * 1.55, h * 1.55)
                    : Math.Max(rawW + 0.3, EstimateSwitchTextWidthMm(plainText, h) * 0.90);
                double padH = isVertical
                    ? rawH + 0.3
                    : Math.Max(rawH * 1.55, h * 1.60);
                return new SwitchRectBounds(cx - padW / 2.0, cy - padH / 2.0, cx + padW / 2.0, cy + padH / 2.0);
            }

            private static bool TextBoundsOverlap(SwitchRectBounds a, SwitchRectBounds b, double margin = 0.0)
            {
                return a.Left - margin < b.Right && a.Right + margin > b.Left &&
                    a.Bottom - margin < b.Top && a.Top + margin > b.Bottom;
            }

            private static void CleanVendorMacroSilkscreenTexts(Page page, HashSet<string> priorPlacements,
                SwitchRectBounds bodyBounds)
            {
                if (page == null || bodyBounds == null) return;
                double powerBandBottomMaxY = bodyBounds.Bottom + bodyBounds.Height * 0.30;
                double powerBandTopMinY = bodyBounds.Top - bodyBounds.Height * 0.30;

                var entries = new List<SilkscreenTextEntry>();
                foreach (var item in page.AllFirstLevelPlacements)
                {
                    if (item == null || !item.IsValid) continue;
                    if (priorPlacements != null && priorPlacements.Contains(item.ObjectIdentifier.ToString())) continue;
                    if (item is G.PropertyPlacement) continue;
                    var txt = item as G.Text;
                    if (txt == null) continue;
                    string plain = ExtractPlainText(txt);
                    if (plain.Length == 0) continue;

                    bool isVertical;
                    var tb = EstimateSilkscreenTextBounds(txt, plain, out isVertical);
                    if (!TextBoundsOverlap(tb, bodyBounds, 2.5)) continue;
                    double h = txt.Height > 0.1 ? txt.Height : 1.6;
                    bool inPowerZone = tb.CenterY <= powerBandBottomMaxY || tb.CenterY >= powerBandTopMinY;
                    bool isTinyPower = inPowerZone && h <= 2.2 && TinyPowerGlyphTokens.Contains(plain);

                    entries.Add(new SilkscreenTextEntry
                    {
                        Text = txt,
                        Plain = plain,
                        Height = h,
                        IsVertical = isVertical,
                        IsTinyPowerGlyph = isTinyPower,
                        Bounds = tb
                    });
                }
                if (entries.Count < 2) return;

                // Pass 1: Remove colliding tiny power-terminal glyphs (L / + / M / GND / FE / DC) near power pins
                // so crisp schematic power pin annotations replace cluttered micro-silkscreen glyphs.
                var toRemove = new HashSet<int>();
                for (int i = 0; i < entries.Count; i++)
                {
                    for (int j = i + 1; j < entries.Count; j++)
                    {
                        if (!TextBoundsOverlap(entries[i].Bounds, entries[j].Bounds, 0.25)) continue;
                        if (entries[i].IsTinyPowerGlyph && entries[j].IsTinyPowerGlyph)
                        {
                            toRemove.Add(i);
                            toRemove.Add(j);
                        }
                        else if (entries[i].IsTinyPowerGlyph)
                        {
                            toRemove.Add(i);
                        }
                        else if (entries[j].IsTinyPowerGlyph)
                        {
                            toRemove.Add(j);
                        }
                    }
                }
                foreach (int idx in toRemove)
                {
                    entries[idx].Removed = true;
                    try { if (entries[idx].Text.IsValid) entries[idx].Text.Remove(); }
                    catch (BaseException) { }
                }

                // Pass 2: Vertically separate any remaining colliding horizontal decorative silkscreen G.Text pairs.
                for (int pass = 0; pass < 3; pass++)
                {
                    bool movedAny = false;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var a = entries[i];
                        if (a.Removed || a.IsVertical) continue;
                        for (int j = i + 1; j < entries.Count; j++)
                        {
                            var b = entries[j];
                            if (b.Removed || b.IsVertical) continue;
                            if (!TextBoundsOverlap(a.Bounds, b.Bounds, 0.15)) continue;

                            SilkscreenTextEntry upper = a.Bounds.CenterY >= b.Bounds.CenterY ? a : b;
                            SilkscreenTextEntry lower = Object.ReferenceEquals(upper, a) ? b : a;
                            double overlapY = Math.Min(upper.Bounds.Top, lower.Bounds.Top) -
                                Math.Max(upper.Bounds.Bottom, lower.Bounds.Bottom);
                            double push = Math.Max(1.5, overlapY + 0.6);
                            double half = push / 2.0;

                            try
                            {
                                upper.Text.Location = new PointD(upper.Text.Location.X, upper.Text.Location.Y + half);
                                upper.Bounds = new SwitchRectBounds(upper.Bounds.Left, upper.Bounds.Bottom + half,
                                    upper.Bounds.Right, upper.Bounds.Top + half);
                                lower.Text.Location = new PointD(lower.Text.Location.X, lower.Text.Location.Y - half);
                                lower.Bounds = new SwitchRectBounds(lower.Bounds.Left, lower.Bounds.Bottom - half,
                                    lower.Bounds.Right, lower.Bounds.Top - half);
                                movedAny = true;
                            }
                            catch (BaseException) { }
                        }
                    }
                    if (!movedAny) break;
                }
            }

            private static void ClearSilkscreenUnderDerivedPort(Page page, Function swPort, SwitchRectBounds bodyBounds)
            {
                if (page == null || swPort == null || bodyBounds == null) return;
                PointD portLoc = swPort.Location;
                double nudgeX = portLoc.X < bodyBounds.CenterX ? 3.0 : -3.0;
                foreach (var item in page.AllFirstLevelPlacements)
                {
                    if (item == null || !item.IsValid) continue;
                    if (item is G.PropertyPlacement) continue;
                    var txt = item as G.Text;
                    if (txt == null) continue;
                    string plain = ExtractPlainText(txt);
                    if (plain.Length == 0 || !SilkscreenPortNamePattern.IsMatch(plain)) continue;
                    bool isVertical;
                    var tb = EstimateSilkscreenTextBounds(txt, plain, out isVertical);
                    if (Math.Abs(tb.CenterX - portLoc.X) <= 3.2 && Math.Abs(tb.CenterY - portLoc.Y) <= 2.2)
                    {
                        try
                        {
                            txt.Location = new PointD(txt.Location.X + nudgeX, txt.Location.Y);
                        }
                        catch (BaseException) { }
                    }
                }
            }

            private static void StyleSwitchHostLabels(Page page, Function host, SwitchTopologyConfig config,
                PlannedSwitchLayout planned)
            {
                var b = planned.PlannedBodyBounds;
                bool powerOnTop = planned.PowerFeeds.Any(p => p.PinDirection == PinBase.Directions.Up);
                host.SwitchLocalPropertyPlacements(true);
                foreach (var old in host.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();

                string modelCaption = config.SwitchModelCaption;
                if (String.IsNullOrWhiteSpace(modelCaption) && !String.IsNullOrWhiteSpace(config.SwitchPartNumber))
                {
                    var art = EplanProjectCli.SafeProjectArticles(page.Project).FirstOrDefault(a =>
                        a != null && a.IsValid &&
                        String.Equals(a.PartNr, config.SwitchPartNumber, StringComparison.OrdinalIgnoreCase));
                    if (art != null) modelCaption = SafePropString(art.Properties.ARTICLE_TYPENR);
                }

                string hostTagText = String.IsNullOrWhiteSpace(host.VisibleName)
                    ? ShortVisibleTag(config.SwitchTag) : host.VisibleName;
                double estHostW = EstimateSwitchTextWidthMm(hostTagText, 2.0);
                double estModelW = EstimateSwitchTextWidthMm(modelCaption, 1.8);
                bool stackVertically = !String.IsNullOrWhiteSpace(modelCaption) &&
                    (b.Width < 76.0 || estHostW + estModelW + 8.0 > b.Width);

                if (stackVertically)
                {
                    double tagY = powerOnTop ? (b.Bottom - 3.0) : (b.Top + 7.5);
                    double modelY = powerOnTop ? (b.Bottom - 7.5) : (b.Top + 3.0);
                    var align = powerOnTop
                        ? G.TextBase.JustificationType.TopCenter
                        : G.TextBase.JustificationType.BottomCenter;
                    EplanApiToolkit.AppendProperty(host, Property(20010),
                        new PointD(b.CenterX - host.Location.X, tagY - host.Location.Y), 2.0, align);
                    var modelLabel = AddZoneLabel(page, modelCaption, new PointD(b.CenterX, modelY), 1.8);
                    modelLabel.Justification = align;
                    return;
                }

                double labelY = powerOnTop ? (b.Bottom - 3.5) : (b.Top + 6.5);
                var justify = powerOnTop ? G.TextBase.JustificationType.TopLeft : G.TextBase.JustificationType.BottomLeft;
                EplanApiToolkit.AppendProperty(host, Property(20010),
                    new PointD(b.Left - host.Location.X, labelY - host.Location.Y), 2.0, justify);

                if (!String.IsNullOrWhiteSpace(modelCaption))
                {
                    var modelLabel = AddZoneLabel(page, modelCaption,
                        new PointD(b.Right, labelY), 1.8);
                    modelLabel.Justification = powerOnTop
                        ? G.TextBase.JustificationType.TopRight
                        : G.TextBase.JustificationType.BottomRight;
                }
            }

            private static void StyleSwitchPowerPin(Page page, Function powerFunc, PlannedPowerFeed feed, bool fromVendorMacro)
            {
                if (powerFunc == null || powerFunc.Pins == null || powerFunc.Pins.Length == 0) return;

                if (powerFunc.Pins.Length == 1)
                {
                    powerFunc.SwitchLocalPropertyPlacements(true);
                    foreach (var old in powerFunc.PropertyPlacements.ToArray())
                        if (old.IsValid) old.Remove();

                    PointD pinOffset = powerFunc.Pins[0].Location;
                    double dx = feed.PinDirection == PinBase.Directions.Left ? 2.0 :
                        feed.PinDirection == PinBase.Directions.Right ? -2.0 : 1.5;
                    double dy = feed.PinDirection == PinBase.Directions.Up ? -3.0 :
                        feed.PinDirection == PinBase.Directions.Down ? 3.5 : 1.5;
                    var align = feed.PinDirection == PinBase.Directions.Right
                        ? G.TextBase.JustificationType.TopRight : G.TextBase.JustificationType.TopLeft;
                    var pinProp = Property(20022);
                    pinProp.Index = 1;
                    EplanApiToolkit.AppendProperty(powerFunc, pinProp, new PointD(pinOffset.X + dx, pinOffset.Y + dy), 1.3, align);
                }

                string role = String.IsNullOrWhiteSpace(feed.Spec.RoleLabel) ? feed.PinName : feed.Spec.RoleLabel;
                if (!String.Equals(role, feed.PinName, StringComparison.OrdinalIgnoreCase))
                {
                    double rx = feed.PinPoint.X + (feed.PinDirection == PinBase.Directions.Right ? -2.0 : 1.5);
                    double ry = feed.PinPoint.Y + (feed.PinDirection == PinBase.Directions.Up ? 2.5 : -0.5);
                    var roleText = AddZoneLabel(page, role, new PointD(rx, ry), 1.3);
                    if (feed.PinDirection == PinBase.Directions.Right)
                        roleText.Justification = G.TextBase.JustificationType.TopRight;
                }
            }

            private static void StyleSwitchVectorPortLabel(Page page, Function swPort, PlannedStationLink plannedLink, bool outwardForFaceplate)
            {
                if (swPort == null || plannedLink == null || String.IsNullOrWhiteSpace(plannedLink.SwitchPort)) return;
                double dx = 0.0;
                double dy = 0.0;
                G.TextBase.JustificationType align;
                if (outwardForFaceplate)
                {
                    switch (plannedLink.SwitchPortDirection)
                    {
                        case PinBase.Directions.Right:
                            dx = 2.5;
                            dy = 1.2;
                            align = G.TextBase.JustificationType.BottomLeft;
                            break;
                        case PinBase.Directions.Left:
                            dx = -2.5;
                            dy = 1.2;
                            align = G.TextBase.JustificationType.BottomRight;
                            break;
                        case PinBase.Directions.Up:
                            dy = 2.0;
                            align = G.TextBase.JustificationType.BottomCenter;
                            break;
                        default:
                            dy = -2.0;
                            align = G.TextBase.JustificationType.TopCenter;
                            break;
                    }
                }
                else
                {
                    switch (plannedLink.SwitchPortDirection)
                    {
                        case PinBase.Directions.Right:
                            dx = -6.0;
                            align = G.TextBase.JustificationType.MiddleRight;
                            break;
                        case PinBase.Directions.Left:
                            dx = 6.0;
                            align = G.TextBase.JustificationType.MiddleLeft;
                            break;
                        case PinBase.Directions.Up:
                            dy = -6.0;
                            align = G.TextBase.JustificationType.TopCenter;
                            break;
                        default:
                            dy = 6.0;
                            align = G.TextBase.JustificationType.BottomCenter;
                            break;
                    }
                }
                if (swPort.Pins != null && swPort.Pins.Length > 0)
                {
                    PointD pinOffset = swPort.Pins[0].Location;
                    var pinProp = Property(20022);
                    pinProp.Index = 1;
                    EplanApiToolkit.AppendProperty(swPort, pinProp,
                        new PointD(pinOffset.X + dx, pinOffset.Y + dy), 1.5, align);
                }
                else
                {
                    var label = AddZoneLabel(page, plannedLink.SwitchPort,
                        new PointD(plannedLink.SwitchPinPoint.X + dx, plannedLink.SwitchPinPoint.Y + dy), 1.5);
                    label.Justification = align;
                }
            }

            private static string FormatR05CardHeader(string peerTag, string description)
            {
                string shortDt = ShortVisibleTag(peerTag);
                string headerTag = shortDt;
                if (!String.IsNullOrWhiteSpace(shortDt) && shortDt.StartsWith("+", StringComparison.Ordinal))
                {
                    int dash = shortDt.IndexOf('-');
                    if (dash > 1)
                    {
                        string locPart = shortDt.Substring(0, dash);
                        string dtPart = shortDt.Substring(dash);
                        headerTag = "[" + locPart + "] " + dtPart;
                    }
                    else
                    {
                        headerTag = "[" + shortDt + "]";
                    }
                }
                string desc = String.IsNullOrWhiteSpace(description) ? "" : " " + description.Trim();
                return (headerTag + desc).Trim();
            }

            private static string TruncateSwitchCardLine(string text, double maxWidthMm, double textHeight)
            {
                if (String.IsNullOrWhiteSpace(text)) return "";
                string trimmed = text.Trim();
                if (EstimateSwitchTextWidthMm(trimmed, textHeight) <= maxWidthMm + CoordinateTolerance)
                    return trimmed;
                const string ellipsis = "...";
                double ellW = EstimateSwitchTextWidthMm(ellipsis, textHeight);
                double budget = Math.Max(0.0, maxWidthMm - ellW);
                var sb = new StringBuilder();
                double acc = 0.0;
                for (int i = 0; i < trimmed.Length; i++)
                {
                    char ch = trimmed[i];
                    double cw = ch > 0x7F ? textHeight * 1.45 : textHeight * 0.80;
                    if (acc + cw > budget + CoordinateTolerance) break;
                    sb.Append(ch);
                    acc += cw;
                }
                string head = sb.ToString().TrimEnd();
                return head.Length > 0 ? head + ellipsis : ellipsis;
            }

            private static List<string> WrapSwitchCardText(string text, double maxWidthMm, double textHeight, int maxLines)
            {
                var lines = new List<string>();
                if (String.IsNullOrWhiteSpace(text)) return lines;
                string remaining = text.Trim();
                int limit = Math.Max(1, maxLines);
                if (EstimateSwitchTextWidthMm(remaining, textHeight) <= maxWidthMm + CoordinateTolerance)
                {
                    lines.Add(remaining);
                    return lines;
                }
                while (remaining.Length > 0 && lines.Count < limit - 1)
                {
                    if (EstimateSwitchTextWidthMm(remaining, textHeight) <= maxWidthMm + CoordinateTolerance)
                    {
                        lines.Add(remaining);
                        remaining = "";
                        break;
                    }
                    double acc = 0.0;
                    int fitEnd = 0;
                    int lastBreak = -1;
                    for (int i = 0; i < remaining.Length; i++)
                    {
                        char ch = remaining[i];
                        double cw = ch > 0x7F ? textHeight * 1.45 : textHeight * 0.80;
                        if (acc + cw > maxWidthMm + CoordinateTolerance) break;
                        acc += cw;
                        fitEnd = i + 1;
                        if (ch == ' ' || ch == '/' || ch == '-' || ch == '·' || ch == ',' || ch == '，' || ch == '、')
                            lastBreak = i + 1;
                        else if (ch > 0x7F)
                            lastBreak = i + 1;
                    }
                    if (fitEnd <= 0) fitEnd = 1;
                    int splitAt = (lastBreak > 0 && lastBreak >= fitEnd / 2) ? lastBreak : fitEnd;
                    string chunk = remaining.Substring(0, splitAt).Trim();
                    if (chunk.Length == 0)
                    {
                        chunk = remaining.Substring(0, fitEnd).Trim();
                        splitAt = fitEnd;
                    }
                    lines.Add(chunk);
                    remaining = remaining.Substring(splitAt).TrimStart();
                }
                if (remaining.Length > 0)
                    lines.Add(TruncateSwitchCardLine(remaining, maxWidthMm, textHeight));
                return lines;
            }

            private static BoxedDevice PlaceStationBox(Page page, PlannedStationLink planned, bool useR05CardStyle)
            {
                var spec = planned.Spec;
                var b = planned.StationBox;
                var box = AddDeviceBox(page, spec.PeerTag, new PointD(b.Left, b.Bottom),
                    new PointD(b.Right, b.Top), spec.PeerDescription, null, spec.PeerArticleVariant);
                box.IsMainFunction = spec.IsPeerMainFunction;
                box.VisibleName = ShortVisibleTag(spec.PeerTag);
                if (box.Name != spec.PeerTag) box.Name = spec.PeerTag;

                if (spec.IsPeerMainFunction && !String.IsNullOrWhiteSpace(spec.PeerPartNumber))
                    AttachArticleSafe(box, spec.PeerPartNumber, spec.PeerArticleVariant, false, new PointD(0, 0));

                box.SwitchLocalPropertyPlacements(true);
                foreach (var old in box.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();

                if (useR05CardStyle)
                {
                    var cardFrame = new G.Rectangle();
                    cardFrame.Create(page);
                    cardFrame.SetArea(new PointD(b.Left, b.Bottom), new PointD(b.Right, b.Top));
                    cardFrame.Pen = new G.Pen(0, 0, 1.0, 0.30, cardFrame.Pen.LineEndType);

                    bool portOnLeft = planned.PeerPortDirection == PinBase.Directions.Left;
                    double padX = portOnLeft
                        ? Math.Min(7.0, Math.Max(5.0, b.Width * 0.08))
                        : Math.Min(3.0, Math.Max(2.0, b.Width * 0.04));
                    double rightPad = portOnLeft
                        ? Math.Min(3.0, Math.Max(2.0, b.Width * 0.04))
                        : Math.Min(7.0, Math.Max(5.0, b.Width * 0.08));
                    double textX = b.Left + padX;
                    double usableWidth = Math.Max(16.0, b.Width - padX - rightPad);
                    bool spacious = b.Height >= 18.0;
                    bool veryCompact = b.Height < 13.5;
                    double y1 = b.CenterY + (spacious ? Math.Min(5.4, b.Height * 0.27) : Math.Min(4.2, b.Height * 0.28));
                    double y2 = b.CenterY - 0.3;
                    double y3 = b.CenterY - (spacious ? Math.Min(5.8, b.Height * 0.29) : Math.Min(4.4, b.Height * 0.29));
                    double h1 = spacious ? 1.55 : (veryCompact ? 1.15 : 1.35);
                    double hSub = spacious ? 1.45 : (veryCompact ? 1.05 : 1.25);

                    // Line 1: [+loc] -DT 名称
                    string line1Text = FormatR05CardHeader(spec.PeerTag, spec.PeerDescription);

                    // Line 2: 型号 / 规格
                    string line2Text = "";
                    if (!String.IsNullOrWhiteSpace(spec.PeerPartNumber))
                    {
                        string modelCaption = null;
                        if (page.Project != null)
                        {
                            var art = EplanProjectCli.SafeProjectArticles(page.Project).FirstOrDefault(a =>
                                a != null && a.IsValid &&
                                String.Equals(a.PartNr, spec.PeerPartNumber, StringComparison.OrdinalIgnoreCase));
                            if (art != null) modelCaption = SafePropString(art.Properties.ARTICLE_TYPENR);
                        }
                        line2Text = !String.IsNullOrWhiteSpace(modelCaption) ? modelCaption.Trim() : spec.PeerPartNumber.Trim();
                    }
                    else if (!String.IsNullOrWhiteSpace(spec.PeerNote) && !String.IsNullOrWhiteSpace(spec.IpAddress))
                    {
                        line2Text = spec.PeerNote.Trim();
                    }
                    else if (!String.IsNullOrWhiteSpace(spec.PeerPort))
                    {
                        line2Text = "端口: " + spec.PeerPort.Trim();
                    }

                    // Line 3: IP: ... or destination note
                    string line3Text = "";
                    if (!String.IsNullOrWhiteSpace(spec.IpAddress))
                    {
                        line3Text = "IP: " + spec.IpAddress.Trim();
                        if (!String.IsNullOrWhiteSpace(spec.PeerPartNumber) && !String.IsNullOrWhiteSpace(spec.PeerNote))
                            line3Text += " · " + spec.PeerNote.Trim();
                    }
                    else if (!String.IsNullOrWhiteSpace(spec.PeerNote))
                    {
                        line3Text = spec.PeerNote.Trim();
                    }
                    else if (!String.IsNullOrWhiteSpace(spec.PeerPartNumber) && !String.IsNullOrWhiteSpace(spec.PeerPort))
                    {
                        line3Text = "端口: " + spec.PeerPort.Trim();
                    }

                    bool l1Fits = EstimateSwitchTextWidthMm(line1Text, h1) <= usableWidth + CoordinateTolerance;
                    bool l2Fits = line2Text.Length == 0 || EstimateSwitchTextWidthMm(line2Text, hSub) <= usableWidth + CoordinateTolerance;
                    bool l3Fits = line3Text.Length == 0 || EstimateSwitchTextWidthMm(line3Text, hSub) <= usableWidth + CoordinateTolerance;

                    // Fast path: preserve exact R05 3-line layout whenever all lines fit natively!
                    if (l1Fits && l2Fits && l3Fits && !veryCompact)
                    {
                        var line1 = AddZoneLabel(page, line1Text, new PointD(textX, y1), h1);
                        line1.Justification = G.TextBase.JustificationType.MiddleLeft;
                        SetTextColor(line1, 5);
                        if (line2Text.Length > 0)
                        {
                            var line2 = AddZoneLabel(page, line2Text, new PointD(textX, y2), hSub);
                            line2.Justification = G.TextBase.JustificationType.MiddleLeft;
                            SetTextColor(line2, 5);
                        }
                        if (line3Text.Length > 0)
                        {
                            var line3 = AddZoneLabel(page, line3Text, new PointD(textX, y3), hSub);
                            line3.Justification = G.TextBase.JustificationType.MiddleLeft;
                            SetTextColor(line3, 5);
                        }
                        return box;
                    }

                    // Auto-fit / auto-wrap path for long Chinese & English lines or compact 16-port cards.
                    double minH1 = spacious ? 1.25 : 1.05;
                    double minHSub = spacious ? 1.15 : 1.00;
                    int maxRenderedLines = b.Height >= 18.0 ? 4 : (b.Height >= 13.5 ? 4 : 3);
                    int subCount = (line2Text.Length > 0 ? 1 : 0) + (line3Text.Length > 0 ? 1 : 0);
                    int headerMaxLines = Math.Max(1, Math.Min(2, maxRenderedLines - subCount));

                    var rendered = new List<Tuple<string, double>>();
                    double effH1 = h1;
                    if (!l1Fits)
                    {
                        double w1 = EstimateSwitchTextWidthMm(line1Text, h1);
                        double scaled = h1 * (usableWidth / Math.Max(CoordinateTolerance, w1));
                        if (scaled >= minH1)
                        {
                            effH1 = scaled;
                            rendered.Add(Tuple.Create(line1Text, effH1));
                        }
                        else
                        {
                            effH1 = Math.Max(minH1, h1 - 0.20);
                            foreach (var wl in WrapSwitchCardText(line1Text, usableWidth, effH1, headerMaxLines))
                                rendered.Add(Tuple.Create(wl, effH1));
                        }
                    }
                    else
                    {
                        rendered.Add(Tuple.Create(line1Text, effH1));
                    }

                    string[] subLines = { line2Text, line3Text };
                    for (int s = 0; s < subLines.Length; s++)
                    {
                        string st = subLines[s];
                        if (String.IsNullOrWhiteSpace(st)) continue;
                        double effH = hSub;
                        double ws = EstimateSwitchTextWidthMm(st, hSub);
                        if (ws <= usableWidth + CoordinateTolerance)
                        {
                            rendered.Add(Tuple.Create(st, effH));
                        }
                        else
                        {
                            double scaled = hSub * (usableWidth / Math.Max(CoordinateTolerance, ws));
                            if (scaled >= minHSub)
                            {
                                rendered.Add(Tuple.Create(st, scaled));
                            }
                            else
                            {
                                int remainingSlots = Math.Max(1, maxRenderedLines - rendered.Count - (s == 0 && line3Text.Length > 0 ? 1 : 0));
                                double wrapH = minHSub;
                                foreach (var wl in WrapSwitchCardText(st, usableWidth, wrapH, Math.Min(2, remainingSlots)))
                                    rendered.Add(Tuple.Create(wl, wrapH));
                            }
                        }
                    }

                    if (rendered.Count > maxRenderedLines)
                        rendered = rendered.Take(maxRenderedLines).ToList();

                    double vPad = Math.Max(1.8, Math.Min(3.2, b.Height * 0.16));
                    int rc = rendered.Count;
                    for (int idx = 0; idx < rc; idx++)
                    {
                        double ry = rc == 1
                            ? b.CenterY
                            : (b.Top - vPad) - idx * ((b.Height - 2.0 * vPad) / (rc - 1));
                        var lbl = AddZoneLabel(page, rendered[idx].Item1, new PointD(textX, ry), rendered[idx].Item2);
                        lbl.Justification = G.TextBase.JustificationType.MiddleLeft;
                        SetTextColor(lbl, 5);
                    }

                    return box;
                }

                double legacyPadX = Math.Min(6.0, b.Width * 0.08);
                double topRowY = b.Top - 2.0;
                double textHeight = b.Height >= 20.0 ? 1.6 : 1.35;
                EplanApiToolkit.AppendProperty(box, Property(20010),
                    new PointD(b.Left + legacyPadX - box.Location.X, topRowY - box.Location.Y),
                    textHeight, G.TextBase.JustificationType.TopLeft);
                if (!String.IsNullOrWhiteSpace(spec.PeerDescription))
                {
                    EplanApiToolkit.AppendProperty(box, Properties.Function.FUNC_TEXT,
                        new PointD(b.Right - legacyPadX - box.Location.X, topRowY - box.Location.Y),
                        textHeight, G.TextBase.JustificationType.TopRight);
                }
                if (spec.IsPeerMainFunction && !String.IsNullOrWhiteSpace(spec.PeerPartNumber) && b.Height >= 20.0)
                {
                    AnyPropertyId partProp = Properties.Function.FUNC_ARTICLE_PARTNR;
                    partProp.Index = 1;
                    EplanApiToolkit.AppendProperty(box, partProp,
                        new PointD(b.Right - legacyPadX - box.Location.X, topRowY - 4.8 - box.Location.Y),
                        1.4, G.TextBase.JustificationType.TopRight);
                }

                string portLine = String.IsNullOrWhiteSpace(spec.IpAddress)
                    ? spec.PeerPort : spec.PeerPort + "   " + spec.IpAddress;
                double portLineY = b.Height >= 20.0 ? (b.CenterY - 2.0) : (b.Bottom + b.Height * 0.48);
                AddZoneLabel(page, portLine, new PointD(b.Left + legacyPadX, portLineY), textHeight);

                if (!String.IsNullOrWhiteSpace(spec.PeerNote) && b.Height >= 18.0)
                    AddZoneLabel(page, spec.PeerNote, new PointD(b.Left + legacyPadX, b.Bottom + 4.5), 1.35);

                return box;
            }

            private static SymbolVariant FindDirectionalVariant(Page page, string library, string symbol, PinBase.Directions facing)
            {
                for (int v = 0; v < 8; v++)
                {
                    SymbolVariant candidate;
                    try { candidate = Variant(page, library, symbol, v); }
                    catch (BaseException) { continue; }
                    catch (ArgumentException) { continue; }
                    catch (InvalidOperationException) { continue; }
                    catch (KeyNotFoundException) { continue; }
                    var pins = candidate.ConnectionPoints;
                    if (pins != null && pins.Length == 1 && pins[0].Direction == facing)
                        return candidate;
                }
                throw new InvalidOperationException("No native " + library + "/" + symbol + " variant faces " + facing + ".");
            }

            private static Function PlaceAuxiliaryPin(Page page, string fullTag, string symbol,
                PinBase.Directions facing, string pinName, PointD pinTarget)
            {
                var sv = FindDirectionalVariant(page, "SPECIAL", symbol, facing);
                var func = (Function)SymbolReference.Create(sv, page);
                func.Location = pinTarget;
                func.Name = fullTag;
                func.IsMainFunction = false;
                func.Properties.FUNC_CONNECTIONDESIGNATION[1] = pinName;
                PointD offset = func.Pins[0].Location;
                func.Location = new PointD(pinTarget.X - offset.X, pinTarget.Y - offset.Y);
                return func;
            }

            private static Function ConfigureNetworkPort(Page page, string fullTag, string pinName, string ipAddress,
                PinBase.Directions facing, PointD pinTarget, bool overview, Function existing,
                bool r05PeerCardStyle = false, bool showCorridorIp = true, bool compactPinLabel = false)
            {
                Function port = existing ?? PlaceAuxiliaryPin(page, fullTag, "NWB1CPPO", facing, pinName, pinTarget);
                port.ManualPlacementType = overview ? DocumentType.Overview : DocumentType.Circuit;
                port.VisibleName = "";
                if (port.Name != fullTag) port.Name = fullTag;
                port.IsMainFunction = false;
                if (existing == null || port.Pins == null || port.Pins.Length <= 1)
                {
                    port.Properties.FUNC_CONNECTIONDESIGNATION[1] = pinName;
                }
                else
                {
                    int matchIdx = -1;
                    for (int i = 0; i < port.Pins.Length; i++)
                    {
                        string pn = SafeReadString(() => port.Pins[i].Name).Trim();
                        if (pn.Length == 0) pn = SafePropString(port.Properties.FUNC_CONNECTIONDESIGNATION[i + 1]).Trim();
                        if (String.Equals(pn, pinName, StringComparison.OrdinalIgnoreCase))
                        {
                            matchIdx = i + 1;
                            break;
                        }
                    }
                    if (matchIdx > 0)
                        port.Properties.FUNC_CONNECTIONDESIGNATION[matchIdx] = pinName;
                }
                if (!String.IsNullOrWhiteSpace(ipAddress))
                    port.Properties.FUNC_PLC_BUS_ADDRESS = ipAddress;
                port.SwitchLocalPropertyPlacements(true);
                foreach (var old in port.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();
                if (r05PeerCardStyle && !overview)
                {
                    bool facesLeft = facing == PinBase.Directions.Left;
                    double pinDx = facesLeft ? (compactPinLabel ? -2.2 : -5.0) : (compactPinLabel ? 2.2 : 5.0);
                    double pinH = compactPinLabel ? 1.25 : 1.45;
                    var pinProp = Property(20022);
                    pinProp.Index = 1;
                    EplanApiToolkit.AppendProperty(port, pinProp,
                        new PointD(pinDx, 1.5), pinH,
                        facesLeft ? G.TextBase.JustificationType.BottomRight : G.TextBase.JustificationType.BottomLeft);
                    if (showCorridorIp && !String.IsNullOrWhiteSpace(ipAddress))
                    {
                        double ipDx = facesLeft ? -5.0 : 5.0;
                        EplanApiToolkit.AppendProperty(port, Property(20301),
                            new PointD(ipDx, -1.5), 1.4,
                            facesLeft ? G.TextBase.JustificationType.TopRight : G.TextBase.JustificationType.TopLeft);
                    }
                }
                else if (!String.IsNullOrWhiteSpace(ipAddress))
                {
                    bool facesLeft = facing == PinBase.Directions.Left;
                    EplanApiToolkit.AppendProperty(port, Property(20301),
                        new PointD(facesLeft ? 6.0 : -6.0, 5.0), 1.45,
                        facesLeft ? G.TextBase.JustificationType.TopLeft : G.TextBase.JustificationType.TopRight);
                }
                return port;
            }

            private static PointD FindOverviewPoint(Page overviewPage, string peerTag)
            {
                var host = overviewPage.Functions.FirstOrDefault(f => f != null && f.IsValid && f.IsPlaced &&
                    String.Equals(f.Name, peerTag, StringComparison.OrdinalIgnoreCase) &&
                    !(f is ConnectionDefinitionPoint) &&
                    !String.Equals(SafeReadString(() => f.SymbolVariant.SymbolName), "NWB1CPPO", StringComparison.OrdinalIgnoreCase));
                int existingCount = overviewPage.Functions.Count(f => f != null && f.IsValid && f.IsPlaced &&
                    String.Equals(SafeReadString(() => f.SymbolVariant.SymbolName), "NWB1CPPO", StringComparison.OrdinalIgnoreCase));
                double grid = ResolvePageGrid(overviewPage, 0.0);
                double areaLeft, areaBottom, areaRight, areaTop;
                ResolveWorkingArea(overviewPage, new SwitchTopologyConfig(), grid,
                    out areaLeft, out areaBottom, out areaRight, out areaTop);
                double minX = SnapUp(areaLeft + 8.0, grid);
                double maxX = SnapDown(areaRight - 8.0, grid);
                double minY = SnapUp(areaBottom + 8.0, grid);
                double maxY = SnapDown(areaTop - 12.0, grid);
                if (minX > maxX) { minX = areaLeft; maxX = areaRight; }
                if (minY > maxY) { minY = areaBottom; maxY = areaTop; }

                double baseX = Snap(64.0, grid);
                double baseY = Snap(140.0, grid);
                double rowStep = 12.0;
                if (host != null)
                {
                    var box = host.GetBoundingBox();
                    if (box != null && box.Length >= 2)
                    {
                        baseX = Snap(Math.Min(box[0].X, box[1].X), grid);
                        baseY = Snap((box[0].Y + box[1].Y) / 2.0, grid);
                        rowStep = 8.0;
                    }
                }
                baseX = Math.Max(minX, Math.Min(maxX, baseX));
                baseY = Math.Max(minY, Math.Min(maxY, baseY));
                int rowsPerCol = Math.Max(1, (int)Math.Floor((baseY - minY) / rowStep) + 1);
                int col = existingCount / rowsPerCol;
                int row = existingCount % rowsPerCol;
                double x = Snap(baseX + col * 48.0, grid);
                if (x > maxX) x = maxX;
                double y = Snap(baseY - row * rowStep, grid);
                if (y < minY) y = minY;
                if (y > maxY) y = maxY;
                return new PointD(x, y);
            }

            private static InterruptionPoint PlaceDirectionalInterruption(Page page, string netName,
                PointD location, PinBase.Directions direction, bool isStarSource)
            {
                switch (direction)
                {
                    case PinBase.Directions.Up: return AddInterruptionUp(page, netName, location, isStarSource);
                    case PinBase.Directions.Down: return AddInterruptionDown(page, netName, location, isStarSource);
                    case PinBase.Directions.Left: return AddInterruptionLeft(page, netName, location, isStarSource);
                    case PinBase.Directions.Right: return AddInterruptionRight(page, netName, location, isStarSource);
                    default: throw new ArgumentOutOfRangeException("direction");
                }
            }

            private static void DrawRouteCorners(Page page, PointD[] vertices)
            {
                if (vertices == null || vertices.Length < 3) return;
                for (int i = 1; i < vertices.Length - 1; i++)
                {
                    var prev = vertices[i - 1];
                    var curr = vertices[i];
                    var next = vertices[i + 1];
                    bool opensRight = prev.X > curr.X + CoordinateTolerance || next.X > curr.X + CoordinateTolerance;
                    bool opensUp = prev.Y > curr.Y + CoordinateTolerance || next.Y > curr.Y + CoordinateTolerance;
                    AddCorner(page, curr, opensRight, opensUp);
                }
            }

            private static string BuildFallbackCableTag(string switchTag, int index)
            {
                int dash = switchTag.LastIndexOf('-');
                string prefix = dash >= 0 ? switchTag.Substring(0, dash + 1) : switchTag + "-";
                return prefix + "W" + index.ToString(CultureInfo.InvariantCulture);
            }

            private static void CleanNetworkBusCaptions(Page page)
            {
                foreach (var port in page.Functions.Where(f => f != null && f.IsValid &&
                    String.Equals(SafeReadString(() => f.SymbolVariant.SymbolName), "NWB1CPPO", StringComparison.OrdinalIgnoreCase)).ToArray())
                {
                    var unwanted = port.PropertyPlacements.Where(p => p.IsValid &&
                        (p.DisplayedProperty.AsInt == 20308 || p.DisplayedProperty.AsInt == 20338)).ToArray();
                    if (unwanted.Length == 0) continue;
                    port.SwitchLocalPropertyPlacements(true);
                    foreach (var label in port.PropertyPlacements.Where(p => p.IsValid &&
                        (p.DisplayedProperty.AsInt == 20308 || p.DisplayedProperty.AsInt == 20338)).ToArray())
                        label.Remove();
                }
            }

            private static void AttachArticleSafe(Function function, string partNumber, string articleVariant,
                bool showLabel, PointD labelOffset)
            {
                if (function == null || String.IsNullOrWhiteSpace(partNumber)) return;
                string variant = String.IsNullOrWhiteSpace(articleVariant) ? "1" : articleVariant;
                bool alreadyAttached = function.ArticleReferences != null &&
                    function.ArticleReferences.Any(a =>
                        String.Equals(a.PartNr, partNumber, StringComparison.OrdinalIgnoreCase) &&
                        String.Equals(String.IsNullOrWhiteSpace(a.VariantNr) ? "1" : a.VariantNr, variant, StringComparison.OrdinalIgnoreCase));
                if (!alreadyAttached)
                {
                    try
                    {
                        function.AddArticleReference(partNumber, variant, 1);
                    }
                    catch (CannotAddArticleException)
                    {
                        function.Properties.FUNC_ARTICLE_PARTNR[1] = partNumber;
                        function.Properties.FUNC_ARTICLE_VARIANT[1] = variant;
                        function.Properties.FUNC_ARTICLE_COUNT[1] = 1;
                    }
                }
                if (showLabel)
                    ShowArticlePartNr(function, labelOffset);
            }

            public static Cable AddCableWithCores(Page page, CableCrossingSpec spec)
            {
                if (page == null) throw new ArgumentNullException("page");
                if (spec == null) throw new ArgumentNullException("spec");
                if (String.IsNullOrWhiteSpace(spec.FullTag))
                    throw new ArgumentException("CableCrossingSpec requires a non-empty FullTag.", "spec");
                if (!IsFinitePoint(spec.Start) || !IsFinitePoint(spec.End) ||
                    (Math.Abs(spec.Start.X - spec.End.X) <= CoordinateTolerance &&
                     Math.Abs(spec.Start.Y - spec.End.Y) <= CoordinateTolerance))
                    throw new ArgumentException("CableCrossingSpec requires two distinct finite endpoints.", "spec");

                var crossings = spec.Crossings == null ? new List<CableCoreCrossing>() : spec.Crossings.ToList();
                if (crossings.Any(c => c == null || !IsFinitePoint(c.Location)))
                    throw new ArgumentException("Each CableCoreCrossing requires finite coordinates.", "spec");
                for (int i = 0; i < crossings.Count; i++)
                    for (int j = i + 1; j < crossings.Count; j++)
                        if (Math.Abs(crossings[i].Location.X - crossings[j].Location.X) <= CoordinateTolerance &&
                            Math.Abs(crossings[i].Location.Y - crossings[j].Location.Y) <= CoordinateTolerance)
                            throw new ArgumentException("Duplicate cable crossing coordinates in CableCrossingSpec for " + spec.FullTag + ".", "spec");

                if (spec.IsMain && (String.IsNullOrWhiteSpace(spec.CableType) || spec.WireCount < 1))
                    throw new ArgumentException("Main cable definition requires a non-empty CableType and positive WireCount.", "spec");

                var cable = AddCableDefinition(page, spec.FullTag, spec.Start, spec.End, spec.IsMain,
                    spec.CableType, spec.Length, spec.WireCount, spec.Description, null, spec.ArticleVariant);
                bool horizontal = Math.Abs(spec.End.X - spec.Start.X) >= Math.Abs(spec.End.Y - spec.Start.Y);
                if (spec.IsMain && !String.IsNullOrWhiteSpace(spec.PartNumber))
                {
                    AttachArticleSafe(cable, spec.PartNumber, spec.ArticleVariant, !horizontal, new PointD(6, 2));
                }
                if (horizontal)
                {
                    string cleanTag = spec.FullTag.Trim();
                    cable.VisibleName = ShortVisibleTag(cleanTag);
                    if (cable.Name != cleanTag) cable.Name = cleanTag;
                    cable.SwitchLocalPropertyPlacements(true);
                    foreach (var old in cable.PropertyPlacements.ToArray())
                        if (old.IsValid) old.Remove();
                    if (spec.IsMain)
                    {
                        EplanApiToolkit.AppendProperty(cable, Property(20010),
                            new PointD(-3.5, 4.4), 1.55, G.TextBase.JustificationType.TopRight);
                        EplanApiToolkit.AppendProperty(cable, Properties.Function.FUNC_TEXT,
                            new PointD(-3.5, 1.4), 1.4, G.TextBase.JustificationType.TopRight);
                        if (!String.IsNullOrWhiteSpace(spec.PartNumber))
                            ShowArticlePartNr(cable, new PointD(-3.5, -1.6), 1.35, G.TextBase.JustificationType.TopRight);
                    }
                    else
                    {
                        EplanApiToolkit.AppendProperty(cable, Property(20010),
                            new PointD(-3.5, 2.6), 1.45, G.TextBase.JustificationType.TopRight);
                    }
                }

                if (crossings.Count > 0)
                {
                    var state = GetOrCreateState(page.Project);
                    string cableVisible = String.IsNullOrWhiteSpace(cable.VisibleName)
                        ? ShortVisibleTag(cable.Name) : cable.VisibleName;
                    foreach (var crossing in crossings)
                    {
                        state.Crossings.Add(new PendingCableCrossing
                        {
                            Page = page,
                            Cable = cable,
                            CableName = cable.Name,
                            CableVisibleName = cableVisible,
                            Location = crossing.Location,
                            CoreId = crossing.CoreId,
                            CoreMap = spec.CoreMap
                        });
                    }
                }
                return cable;
            }

            public static int ApplyPendingCableCrossings(Project project)
            {
                if (project == null) throw new ArgumentNullException("project");
                var state = TryGetState(project);
                if (state == null || state.Crossings.Count == 0) return 0;

                var finder = new DMObjectsFinder(project);
                var allList = new List<ConnectionDefinitionPoint>();
                var connections = finder.GetConnections(null);
                if (connections != null)
                {
                    foreach (var conn in connections)
                    {
                        if (conn == null || conn.ConnectionDefPoints == null) continue;
                        allList.AddRange(conn.ConnectionDefPoints);
                    }
                }
                var allFuncs = finder.GetFunctions(null);
                if (allFuncs != null)
                    allList.AddRange(allFuncs.OfType<ConnectionDefinitionPoint>());
                if (project.Pages != null)
                {
                    foreach (var p in project.Pages.Where(pg => pg != null && pg.IsValid))
                    {
                        if (p.AllPlacements != null)
                            allList.AddRange(p.AllPlacements.OfType<ConnectionDefinitionPoint>());
                        if (p.Functions != null)
                            allList.AddRange(p.Functions.OfType<ConnectionDefinitionPoint>());
                    }
                }

                var all = allList.Where(p => p != null && p.IsValid && p.IsPlaced)
                    .GroupBy(p => p.ObjectIdentifier.ToString(), StringComparer.Ordinal)
                    .Select(g => g.First())
                    .ToArray();

                var resolved = new List<Tuple<PendingCableCrossing, ConnectionDefinitionPoint>>();
                var claimedIds = new HashSet<string>(StringComparer.Ordinal);
                var errors = new List<string>();

                foreach (var entry in state.Crossings)
                {
                    var matches = all.Where(p => p.Page != null && p.Page.Equals(entry.Page) &&
                        Math.Abs(p.Location.X - entry.Location.X) < CoordinateTolerance &&
                        Math.Abs(p.Location.Y - entry.Location.Y) < CoordinateTolerance).ToArray();
                    if (matches.Length != 1)
                    {
                        string pageCdps = String.Join(", ", all.Where(p => p.Page != null && p.Page.Equals(entry.Page))
                            .Select(p => String.Format(CultureInfo.InvariantCulture, "{0}@({1:0.###},{2:0.###})",
                                p.Name, p.Location.X, p.Location.Y)).ToArray());
                        errors.Add(String.Format(CultureInfo.InvariantCulture,
                            "Cable {0} core '{1}' on page '{2}' expected 1 native CDP at ({3:0.###}, {4:0.###}), found {5}. Page CDPs: [{6}]",
                            entry.CableName, entry.CoreId ?? "<trunk>",
                            entry.Page == null ? "" : entry.Page.Name,
                            entry.Location.X, entry.Location.Y, matches.Length, pageCdps));
                        continue;
                    }
                    string cdpId = matches[0].ObjectIdentifier.ToString();
                    if (!claimedIds.Add(cdpId))
                    {
                        errors.Add(String.Format(CultureInfo.InvariantCulture,
                            "Cable {0} core '{1}' at ({2:0.###}, {3:0.###}) collided with another pending crossing on the same native CDP.",
                            entry.CableName, entry.CoreId ?? "<trunk>", entry.Location.X, entry.Location.Y));
                        continue;
                    }
                    resolved.Add(Tuple.Create(entry, matches[0]));
                }

                if (errors.Count > 0)
                    throw new InvalidDataException("Failed to bind " + errors.Count +
                        " cable core crossing(s): " + String.Join(" | ", errors.ToArray()));

                foreach (var pair in resolved)
                {
                    var entry = pair.Item1;
                    var point = pair.Item2;
                    point.VisibleName = entry.CableVisibleName;
                    point.Name = entry.CableName;
                    point.IsMainFunction = false;
                    if (!String.IsNullOrWhiteSpace(entry.CoreId))
                    {
                        if (entry.CoreMap != null)
                            entry.CoreMap.Add(point, entry.CoreId);
                        if (entry.CoreMap == null || !Object.ReferenceEquals(entry.CoreMap, state.DefaultCoreMap))
                        {
                            state.DefaultCoreMap.Add(point, entry.CoreId);
                            state.HasDefaultCores = true;
                        }
                    }
                    else
                    {
                        point.Properties.CONNECTION_DESIGNATION = entry.CableName;
                        point.SwitchLocalPropertyPlacements(true);
                        foreach (var label in point.PropertyPlacements.ToArray())
                            if (label.IsValid) label.Remove();
                    }
                }

                int count = resolved.Count;
                state.Crossings.Clear();
                return count;
            }

            public static void ClearPendingCableCrossings(Project project)
            {
                if (project == null) throw new ArgumentNullException("project");
                var state = TryGetState(project);
                if (state != null)
                {
                    state.Crossings.Clear();
                    state.FinalizedStrips.Clear();
                }
                RemoveProjectState(project);
            }

            private static TerminalKind DetectTerminalKind(Terminal terminal)
            {
                if (terminal.Pins != null)
                {
                    if (terminal.Pins.Any(p => p.PinPotential == Eplan.EplApi.Base.Enums.PinPotentialType.PE ||
                        p.PinPotential == Eplan.EplApi.Base.Enums.PinPotentialType.PEN))
                        return TerminalKind.ProtectiveEarth;
                    if (terminal.Pins.Any(p => p.PinPotential == Eplan.EplApi.Base.Enums.PinPotentialType.N))
                        return TerminalKind.Neutral;
                }
                string symbol = SafeReadString(() => terminal.SymbolVariant.SymbolName);
                if (String.Equals(symbol, "X2_PE", StringComparison.OrdinalIgnoreCase))
                    return TerminalKind.ProtectiveEarth;
                var fd = terminal.FunctionDefinition;
                if (fd != null && fd.FunctionCategory == Eplan.EplApi.Base.Enums.FunctionCategory.Terminal)
                {
                    if (fd.Group == 6 && fd.Id == 3) return TerminalKind.ProtectiveEarth;
                    if (fd.Group == 6 && fd.Id == 2) return TerminalKind.Neutral;
                }

                string designation = SafePropString(terminal.Properties.FUNC_PINORTERMINALNUMBER).Trim();
                if (designation.Length == 0 && !String.IsNullOrWhiteSpace(terminal.Name))
                {
                    int colon = terminal.Name.LastIndexOf(':');
                    if (colon >= 0 && colon + 1 < terminal.Name.Length)
                        designation = terminal.Name.Substring(colon + 1).Trim();
                }
                string role = CableTerminalRules.ConductorRole(designation);
                if (role == "PE") return TerminalKind.ProtectiveEarth;
                if (role == "N") return TerminalKind.Neutral;

                string text = SafePropString(terminal.Properties.FUNC_TEXT);
                var textRoles = CableTerminalRules.TerminalTextRoles(text);
                if (textRoles.Contains("PE")) return TerminalKind.ProtectiveEarth;
                if (textRoles.Contains("N")) return TerminalKind.Neutral;

                return TerminalKind.FeedThrough;
            }

            private static void EnsureTerminalNativeRole(Project project, Terminal terminal, TerminalKind kind)
            {
                var cat = Eplan.EplApi.Base.Enums.FunctionCategory.Terminal;
                var fd = terminal.FunctionDefinition;
                if (kind == TerminalKind.ProtectiveEarth)
                {
                    string symbol = SafeReadString(() => terminal.SymbolVariant.SymbolName);
                    bool isNativePe = String.Equals(symbol, "X2_PE", StringComparison.OrdinalIgnoreCase);
                    if (!isNativePe && (fd == null || fd.FunctionCategory != cat || fd.Group != 6 || fd.Id != 3))
                        terminal.FunctionDefinition = new FunctionDefinition(project, cat, 6, 3);
                    if (terminal.Pins != null)
                        foreach (var pin in terminal.Pins)
                            if (pin.PinPotential != Eplan.EplApi.Base.Enums.PinPotentialType.PE &&
                                pin.PinPotential != Eplan.EplApi.Base.Enums.PinPotentialType.SH)
                                pin.PinPotential = Eplan.EplApi.Base.Enums.PinPotentialType.PE;
                }
                else if (kind == TerminalKind.Neutral)
                {
                    if (fd == null || fd.FunctionCategory != cat || fd.Group != 6 || fd.Id != 2)
                        terminal.FunctionDefinition = new FunctionDefinition(project, cat, 6, 2);
                    if (terminal.Pins != null)
                        foreach (var pin in terminal.Pins)
                            if (pin.PinPotential != Eplan.EplApi.Base.Enums.PinPotentialType.N)
                                pin.PinPotential = Eplan.EplApi.Base.Enums.PinPotentialType.N;
                }
                else
                {
                    // Upgrade generic 100/5/0 X2_NB terminals to 100/6/1 feed-through with saddle jumpers when assigning a part.
                    if (fd != null && fd.FunctionCategory == cat && fd.Group == 5 && fd.Id == 0)
                        terminal.FunctionDefinition = new FunctionDefinition(project, cat, 6, 1);
                }
            }

            private static bool StripMatchesTag(TerminalStrip candidate, Page page, string stripTag)
            {
                if (candidate == null || !candidate.IsValid || !candidate.IsPlaced) return false;
                if (candidate.Page != null && !candidate.Page.Equals(page)) return false;

                string targetFull = stripTag.Trim();
                string targetShort = ShortVisibleTag(targetFull);
                string candName = SafeReadString(() => candidate.Name).Trim();
                string candVisible = SafeReadString(() => candidate.VisibleName).Trim();

                if (String.Equals(candName, targetFull, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(candVisible, targetFull, StringComparison.OrdinalIgnoreCase))
                    return true;

                if (!String.IsNullOrEmpty(targetShort))
                {
                    string candNameShort = ShortVisibleTag(candName);
                    string candVisShort = ShortVisibleTag(candVisible);
                    if (String.Equals(candNameShort, targetShort, StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(candVisShort, targetShort, StringComparison.OrdinalIgnoreCase))
                        return true;
                }

                int dashIdx = targetFull.LastIndexOf('-');
                string targetBare = dashIdx >= 0 ? targetFull.Substring(dashIdx) : "";
                if (!String.IsNullOrEmpty(targetBare))
                {
                    bool bareHit =
                        (candName.StartsWith("-", StringComparison.Ordinal) &&
                         String.Equals(candName, targetBare, StringComparison.OrdinalIgnoreCase)) ||
                        (candVisible.StartsWith("-", StringComparison.Ordinal) &&
                         String.Equals(candVisible, targetBare, StringComparison.OrdinalIgnoreCase));
                    if (bareHit)
                    {
                        int plusIdx = targetFull.IndexOf('+');
                        string targetLoc = (plusIdx >= 0 && dashIdx > plusIdx)
                            ? targetFull.Substring(plusIdx, dashIdx - plusIdx) : "";
                        string pageName = SafeReadString(() => page.Name);
                        if (String.IsNullOrEmpty(targetLoc) || String.IsNullOrEmpty(pageName) ||
                            pageName.IndexOf('+') < 0 ||
                            pageName.IndexOf(targetLoc, StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                    }
                }
                return false;
            }

            private static TerminalStrip FindExistingTerminalStrip(Page page, string stripTag, Terminal[] terminals)
            {
                if (page == null || String.IsNullOrWhiteSpace(stripTag)) return null;

                if (page.Functions != null)
                {
                    foreach (var s in page.Functions.OfType<TerminalStrip>())
                        if (StripMatchesTag(s, page, stripTag)) return s;
                }
                if (page.AllFirstLevelPlacements != null)
                {
                    foreach (var s in page.AllFirstLevelPlacements.OfType<TerminalStrip>())
                        if (StripMatchesTag(s, page, stripTag)) return s;
                }
                if (page.AllPlacements != null)
                {
                    foreach (var s in page.AllPlacements.OfType<TerminalStrip>())
                        if (StripMatchesTag(s, page, stripTag)) return s;
                }

                var nativeStrips = ReadScalarPropertyObject(page, "TerminalStrips") as IEnumerable;
                if (nativeStrips != null)
                {
                    foreach (object obj in nativeStrips)
                    {
                        var s = obj as TerminalStrip;
                        if (StripMatchesTag(s, page, stripTag)) return s;
                    }
                }

                if (terminals != null)
                {
                    for (int i = 0; i < terminals.Length; i++)
                    {
                        var ts = ReadScalarPropertyObject(terminals[i], "TerminalStrip") as TerminalStrip;
                        if (ts != null && ts.Page != null && StripMatchesTag(ts, page, stripTag))
                            return ts;
                    }
                }

                if (page.Project != null)
                {
                    var state = TryGetState(page.Project);
                    if (state != null)
                    {
                        for (int i = 0; i < state.FinalizedStrips.Count; i++)
                        {
                            var cached = state.FinalizedStrips[i];
                            if (cached != null && cached.Page != null && StripMatchesTag(cached, page, stripTag))
                                return cached;
                        }
                    }
                }

                return null;
            }

            public static void SetStripDescriptionIfMissing(TerminalStrip strip, string stripDescription)
            {
                if (strip == null || String.IsNullOrWhiteSpace(stripDescription)) return;
                string existing = SafePropString(strip.Properties.FUNC_TEXT);
                if (String.IsNullOrWhiteSpace(existing))
                    strip.Properties.FUNC_TEXT = Localized(stripDescription);
            }

            public static TerminalStrip FinalizeTerminalStrip(Page page, string stripTag, IEnumerable<Terminal> terminals,
                string feedPart, string neutralPart, string earthPart)
            {
                if (page == null) throw new ArgumentNullException("page");
                if (String.IsNullOrWhiteSpace(stripTag))
                    throw new ArgumentException("Supply the terminal strip full tag.", "stripTag");
                if (terminals == null) throw new ArgumentNullException("terminals");

                string normalizedStripTag = stripTag.Trim();
                var list = terminals.Where(t => t != null && t.IsValid).ToArray();
                if (list.Length == 0)
                    throw new ArgumentException("Supply at least one valid terminal for the strip.", "terminals");
                if (list.Any(t => t.Page != null && !t.Page.Equals(page)))
                    throw new ArgumentException("All terminals passed to FinalizeTerminalStrip must belong to the supplied page.", "terminals");

                foreach (var terminal in list)
                {
                    var kind = DetectTerminalKind(terminal);
                    string part = kind == TerminalKind.ProtectiveEarth ? earthPart
                        : kind == TerminalKind.Neutral ? neutralPart : feedPart;
                    if (!String.IsNullOrWhiteSpace(part))
                    {
                        AttachArticleSafe(terminal, part, "1", false, new PointD(0, 0));
                        EnsureTerminalNativeRole(page.Project, terminal, kind);
                    }
                    terminal.SwitchLocalPropertyPlacements(true);
                    foreach (var old in terminal.PropertyPlacements.ToArray())
                        if (old.IsValid) old.Remove();
                    EplanApiToolkit.AppendProperty(terminal, Properties.Function.FUNC_PINORTERMINALNUMBER,
                        new PointD(1.4, 1.7), 1.5, G.TextBase.JustificationType.TopLeft);
                }

                double xSpan = list.Max(t => t.Location.X) - list.Min(t => t.Location.X);
                double ySpan = list.Max(t => t.Location.Y) - list.Min(t => t.Location.Y);
                bool verticalStrip = ySpan > xSpan + CoordinateTolerance;
                Terminal anchor = verticalStrip
                    ? list.OrderByDescending(t => t.Location.Y).First()
                    : list.OrderBy(t => t.Location.X).First();
                PointD stripOrigin = verticalStrip
                    ? new PointD(anchor.Location.X, anchor.Location.Y + 4.0)
                    : new PointD(anchor.Location.X - 3.0, anchor.Location.Y);

                TerminalStrip strip = FindExistingTerminalStrip(page, normalizedStripTag, list);
                if (strip == null)
                    strip = AddTerminalStrip(page, normalizedStripTag, stripOrigin);
                else
                    strip.Location = stripOrigin;
                string visibleTag = ShortVisibleTag(normalizedStripTag);
                strip.VisibleName = visibleTag;
                if (!String.Equals(strip.Name, normalizedStripTag, StringComparison.Ordinal))
                    strip.Name = normalizedStripTag;

                if (page.Project != null)
                {
                    var state = GetOrCreateState(page.Project);
                    if (!state.FinalizedStrips.Contains(strip))
                        state.FinalizedStrips.Add(strip);
                }

                strip.SwitchLocalPropertyPlacements(true);
                foreach (var old in strip.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();
                PointD labelOffset = verticalStrip ? new PointD(0.0, 2.0) : new PointD(-1.0, 0.0);
                var justify = verticalStrip
                    ? G.TextBase.JustificationType.BottomCenter
                    : G.TextBase.JustificationType.MiddleRight;
                EplanApiToolkit.AppendProperty(strip, Property(20010), labelOffset, 1.7, justify);
                return strip;
            }

            public static LocationBox AddFieldLocationBox(Page page, string plant, string location,
                PointD bottomLeft, PointD topRight, string caption)
            {
                if (page == null) throw new ArgumentNullException("page");
                if (String.IsNullOrWhiteSpace(plant))
                    throw new ArgumentException("Supply the plant designation.", "plant");
                if (String.IsNullOrWhiteSpace(location))
                    throw new ArgumentException("Supply the field location designation.", "location");
                string cleanPlant = plant.Trim().TrimStart('=');
                string cleanLoc = location.Trim().TrimStart('+');
                if (cleanPlant.Length == 0 || cleanLoc.Length == 0)
                    throw new ArgumentException("Plant and location designations cannot be empty after removing prefix characters.");
                RequireArea(bottomLeft, topRight);

                // AddLocationBox creates the native SC box and at most one caption label.
                var box = AddLocationBox(page, cleanPlant, cleanLoc, bottomLeft, topRight, caption);
                string fullName = "=" + cleanPlant + "+" + cleanLoc;
                string visibleLoc = "+" + cleanLoc;
                box.VisibleName = visibleLoc;
                if (box.Name != fullName) box.Name = fullName;

                box.SwitchLocalPropertyPlacements(true);
                foreach (var old in box.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();
                EplanApiToolkit.AppendProperty(box, Property(20010), new PointD(3.0, -1.5), 1.8,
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

            public static void FinishProject(Project project, FinishProjectOptions options)
            {
                if (project == null) throw new ArgumentNullException("project");
                if (!project.IsValid)
                    throw new ArgumentException("Supply a valid open EPLAN project.", "project");
                if (project.IsReadOnly)
                    throw new InvalidOperationException("FinishProject requires a writable EPLAN project.");

                var effective = options ?? new FinishProjectOptions();
                if (effective.NormalizeScopePage != null)
                {
                    if (!effective.NormalizeScopePage.IsValid ||
                        (effective.NormalizeScopePage.Project != null && !effective.NormalizeScopePage.Project.Equals(project)))
                        throw new ArgumentException("NormalizeScopePage must be a valid page belonging to the supplied project.", "options");
                }
                Page[] prefixPages = null;
                if (effective.LocationPrefixPages != null)
                {
                    prefixPages = effective.LocationPrefixPages.ToArray();
                    if (prefixPages.Any(p => p == null || !p.IsValid || (p.Project != null && !p.Project.Equals(project))))
                        throw new ArgumentException("LocationPrefixPages must contain only valid pages belonging to the supplied project.", "options");
                }

                try
                {
                    if (effective.AutoBalanceInterruptions)
                    {
                        bool balanced = false;
                        AutoBalanceInterruptionsHook(project, effective.ThrowOnUnpairedInterruptions, ref balanced);
                        if (balanced)
                        {
                            // Handled by AutoBalanceInterruptionsHook prior to Generate.Connections.
                        }
                    }

                    if (effective.GenerateConnections)
                        new Generate().Connections(project, effective.GenerateAllConnections);

                    if (effective.ApplyPendingCableCrossings)
                        ApplyPendingCableCrossings(project);

                    if (effective.ApplyLocationPrefix)
                    {
                        var pages = prefixPages ?? (project.Pages == null
                            ? new Page[0]
                            : project.Pages.Where(p => p != null && p.IsValid && p.PageType != DocumentType.PanelLayout).ToArray());
                        EplanApiToolkit.ApplyLocationPrefixToVisibleNames(pages);
                    }

                    if (effective.NormalizeWireLabelsAndColors)
                    {
                        var state = TryGetState(project);
                        var defaultCores = state != null && state.HasDefaultCores ? state.DefaultCoreMap : null;
                        var primaryCores = effective.CableCores ?? defaultCores;
                        EplanApiToolkit.NormalizeWireLabelsAndColors(project, primaryCores,
                            effective.NormalizeScopePage, effective.ColorForIndividualWire, effective.IsNetworkCable);
                        if (effective.CableCores != null && defaultCores != null &&
                            !Object.ReferenceEquals(effective.CableCores, defaultCores))
                        {
                            defaultCores.Reapply(project);
                        }
                        ProtectCableCoreConnections(project);
                    }
                    else if (effective.ApplyPendingCableCrossings)
                    {
                        ProtectCableCoreConnections(project);
                    }
                }
                finally
                {
                    ClearPendingCableCrossings(project);
                    ClearInterruptionStarRegistryHook(project);
                }
            }

            private static PropertyInfo FindScalarProperty(Type type, string name)
            {
                if (type == null || String.IsNullOrEmpty(name)) return null;
                const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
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
                var allProps = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
                for (int i = 0; i < allProps.Length; i++)
                {
                    if (String.Equals(allProps[i].Name, name, StringComparison.Ordinal) &&
                        allProps[i].GetIndexParameters().Length == 0)
                        return allProps[i];
                }
                return null;
            }

            private static FieldInfo FindDeclaredField(Type type, string name)
            {
                if (type == null || String.IsNullOrEmpty(name)) return null;
                const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
                for (Type t = type; t != null; t = t.BaseType)
                {
                    var fld = t.GetField(name, flags);
                    if (fld != null) return fld;
                }
                return null;
            }

            private static object ReadScalarPropertyObject(object target, string propName)
            {
                if (target == null) return null;
                try
                {
                    var prop = FindScalarProperty(target.GetType(), propName);
                    if (prop != null && prop.CanRead)
                        return prop.GetValue(target, null);
                    var fld = FindDeclaredField(target.GetType(), propName);
                    if (fld != null)
                        return fld.GetValue(target);
                    return null;
                }
                catch (BaseException) { return null; }
                catch (AmbiguousMatchException) { return null; }
                catch (TargetInvocationException) { return null; }
                catch (InvalidOperationException) { return null; }
            }

            private static string ReadScalarPropertyString(object target, string propName)
            {
                object val = ReadScalarPropertyObject(target, propName);
                if (val == null) return "";
                try
                {
                    var isEmptyProp = FindScalarProperty(val.GetType(), "IsEmpty");
                    if (isEmptyProp != null && isEmptyProp.CanRead && isEmptyProp.PropertyType == typeof(bool) &&
                        (bool)isEmptyProp.GetValue(val, null))
                        return "";
                    string s = val.ToString();
                    return String.IsNullOrWhiteSpace(s) ? "" : s.Trim();
                }
                catch (BaseException) { return ""; }
                catch (AmbiguousMatchException) { return ""; }
                catch (TargetInvocationException) { return ""; }
                catch (InvalidOperationException) { return ""; }
            }

            private static bool WriteScalarPropertyString(object target, string propName, string value)
            {
                if (target == null) return false;
                try
                {
                    var prop = FindScalarProperty(target.GetType(), propName);
                    if (prop != null)
                    {
                        if (prop.CanWrite)
                        {
                            if (prop.PropertyType == typeof(string))
                            {
                                prop.SetValue(target, value ?? "", null);
                                return true;
                            }
                            var opImplicit = prop.PropertyType.GetMethod("op_Implicit",
                                BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                            if (opImplicit != null)
                            {
                                object converted = opImplicit.Invoke(null, new object[] { value ?? "" });
                                prop.SetValue(target, converted, null);
                                return true;
                            }
                        }
                        if (prop.CanRead)
                        {
                            object existing = prop.GetValue(target, null);
                            if (existing != null)
                            {
                                var setMethod = existing.GetType().GetMethod("Set", new[] { typeof(string) });
                                if (setMethod != null)
                                {
                                    setMethod.Invoke(existing, new object[] { value ?? "" });
                                    return true;
                                }
                            }
                        }
                        return false;
                    }
                    var fld = FindDeclaredField(target.GetType(), propName);
                    if (fld != null)
                    {
                        if (fld.FieldType == typeof(string))
                        {
                            fld.SetValue(target, value ?? "");
                            return true;
                        }
                        var opImplicitF = fld.FieldType.GetMethod("op_Implicit",
                            BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                        if (opImplicitF != null)
                        {
                            object converted = opImplicitF.Invoke(null, new object[] { value ?? "" });
                            fld.SetValue(target, converted);
                            return true;
                        }
                    }
                }
                catch (BaseException) { }
                catch (AmbiguousMatchException) { }
                catch (TargetInvocationException) { }
                catch (InvalidOperationException) { }
                return false;
            }

            private static void ProtectCableCoreConnections(Project project)
            {
                if (project == null) return;
                var finder = new DMObjectsFinder(project);
                var connections = finder.GetConnections(null);
                if (connections == null || connections.Length == 0) return;

                foreach (var conn in connections)
                {
                    if (conn == null || !conn.IsValid) continue;
                    var cableDefLine = ReadScalarPropertyObject(conn, "CableDefinitionLine");
                    string cableName = ReadScalarPropertyString(cableDefLine, "Name");
                    string kindOfWire = ReadScalarPropertyString(conn, "KindOfWire");
                    bool isCable = cableName.Length > 0 ||
                        String.Equals(kindOfWire, "Cable", StringComparison.OrdinalIgnoreCase);
                    if (!isCable) continue;

                    var defPoints = conn.ConnectionDefPoints == null
                        ? new ConnectionDefinitionPoint[0]
                        : conn.ConnectionDefPoints.Where(p => p != null && p.IsValid).ToArray();
                    if (defPoints.Length == 0) continue;

                    var cableCdps = new List<ConnectionDefinitionPoint>();
                    var nonCableCdps = new List<ConnectionDefinitionPoint>();
                    for (int i = 0; i < defPoints.Length; i++)
                    {
                        var pt = defPoints[i];
                        bool ownedByCable = cableName.Length > 0
                            ? String.Equals(pt.Name ?? "", cableName, StringComparison.OrdinalIgnoreCase)
                            : (!String.IsNullOrWhiteSpace(pt.Name) && !String.Equals(pt.Name.Trim(), "=+", StringComparison.Ordinal));
                        if (ownedByCable) cableCdps.Add(pt);
                        else nonCableCdps.Add(pt);
                    }

                    string expectedCore = "";
                    for (int i = 0; i < cableCdps.Count; i++)
                    {
                        object ptProps = ReadScalarPropertyObject(cableCdps[i], "Properties");
                        string c = ReadScalarPropertyString(ptProps, "CONNECTION_WIRENUMBER");
                        if (c.Length > 0)
                        {
                            expectedCore = c;
                            break;
                        }
                    }
                    if (expectedCore.Length == 0) continue;

                    // Preserve the declared cable core (e.g. "6:BK", "GNYE") on the connection itself.
                    object connProps = ReadScalarPropertyObject(conn, "Properties");
                    if (connProps != null)
                        WriteScalarPropertyString(connProps, "CONNECTION_WIRENUMBER", expectedCore);

                    // Clear conflicting individual-wire color stamps (e.g. "BU" on a shared upstream 0V0101 CDP)
                    // so subsequent Generate.Connections(project, true) passes never overwrite the cable core.
                    for (int i = 0; i < nonCableCdps.Count; i++)
                    {
                        object otherProps = ReadScalarPropertyObject(nonCableCdps[i], "Properties");
                        if (otherProps == null) continue;
                        string otherColor = ReadScalarPropertyString(otherProps, "CONNECTION_WIRENUMBER");
                        if (otherColor.Length > 0 && !String.Equals(otherColor, expectedCore, StringComparison.OrdinalIgnoreCase))
                        {
                            WriteScalarPropertyString(otherProps, "CONNECTION_WIRENUMBER", "");
                            WriteScalarPropertyString(otherProps, "CDP_CON_WIRENUMBER", "");
                        }
                    }
                }
            }

            public static void RegisterPendingCrossing(Page page, Cable cable, PointD location,
                string coreId, EplanApiToolkit.CableCoreMap coreMap)
            {
                if (page == null || page.Project == null || cable == null) return;
                var state = GetOrCreateState(page.Project);
                string cableVisible = String.IsNullOrWhiteSpace(cable.VisibleName)
                    ? ShortVisibleTag(cable.Name) : cable.VisibleName;
                state.Crossings.Add(new PendingCableCrossing
                {
                    Page = page,
                    Cable = cable,
                    CableName = cable.Name,
                    CableVisibleName = cableVisible,
                    Location = location,
                    CoreId = coreId,
                    CoreMap = coreMap
                });
            }
        }

        static partial void DriveRegisterCableCrossingHook(Page page, Cable cable, PointD at,
            string coreId, EplanApiToolkit.CableCoreMap coreMap, ref bool handled)
        {
            NetworkFinishCore.RegisterPendingCrossing(page, cable, at, coreId, coreMap);
            handled = true;
        }

        static partial void DriveFinalizeTerminalStripHook(Page page, string stripTag, IEnumerable<Terminal> terminals,
            string feedPart, string neutralPart, string earthPart, string stripDescription,
            ref TerminalStrip createdStrip, ref bool handled)
        {
            var strip = NetworkFinishCore.FinalizeTerminalStrip(page, stripTag, terminals, feedPart, neutralPart, earthPart);
            NetworkFinishCore.SetStripDescriptionIfMissing(strip, stripDescription);
            createdStrip = strip;
            handled = true;
        }

        static partial void PlcRegisterCableCrossingHook(Page page, Cable cable, PointD at,
            string coreId, EplanApiToolkit.CableCoreMap coreMap, ref bool handled)
        {
            NetworkFinishCore.RegisterPendingCrossing(page, cable, at, coreId, coreMap);
            handled = true;
        }

        static partial void OperatorDoorRegisterCableCrossingHook(Page page, Cable cable, PointD at,
            string coreId, EplanApiToolkit.CableCoreMap coreMap, ref bool handled)
        {
            NetworkFinishCore.RegisterPendingCrossing(page, cable, at, coreId, coreMap);
            handled = true;
        }

        static partial void PlcFinalizeTerminalStripHook(Page page, string stripTag, IEnumerable<Terminal> terminals,
            string feedPart, string neutralPart, string earthPart, string stripDescription,
            ref TerminalStrip createdStrip, ref bool handled)
        {
            var strip = NetworkFinishCore.FinalizeTerminalStrip(page, stripTag, terminals, feedPart, neutralPart, earthPart);
            NetworkFinishCore.SetStripDescriptionIfMissing(strip, stripDescription);
            createdStrip = strip;
            handled = true;
        }

        static partial void PlcAddFieldLocationBoxHook(Page page, string plant, string location,
            PointD bottomLeft, PointD topRight, string caption, ref bool handled)
        {
            NetworkFinishCore.AddFieldLocationBox(page, plant, location, bottomLeft, topRight, caption);
            handled = true;
        }

        static partial void AutoBalanceInterruptionsHook(Project project, bool throwOnUnpaired, ref bool handled);

        static partial void ClearInterruptionStarRegistryHook(Project project);
    }
}
