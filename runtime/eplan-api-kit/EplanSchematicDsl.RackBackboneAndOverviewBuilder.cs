using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using G = Eplan.EplApi.DataModel.Graphics;
using DocumentType = Eplan.EplApi.DataModel.DocumentTypeManager.DocumentType;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        public enum RackBaseUnitKind
        {
            None,
            LightNewPotentialGroup,
            DarkBridgedPotential
        }

        public sealed class RackSlotSpec
        {
            public RackSlotSpec()
            {
                WidthWeight = 1.0;
                ArticleVariant = "1";
                BaseUnitKind = RackBaseUnitKind.None;
            }

            public int SlotNumber { get; set; }
            public string ModuleTag { get; set; }
            public string ModuleType { get; set; }
            public string PartNumber { get; set; }
            public string ArticleVariant { get; set; }
            public string Description { get; set; }
            public string AddressRange { get; set; }
            public RackBaseUnitKind BaseUnitKind { get; set; }
            public string BaseUnitPart { get; set; }
            public double WidthWeight { get; set; }
            public string SupplyNet { get; set; }
            public string ZeroNet { get; set; }
            public bool IsSpare { get; set; }
            public bool IsMainFunction { get; set; }
        }

        public sealed class PlcRackStationSpec
        {
            public PlcRackStationSpec()
            {
                Slots = new RackSlotSpec[0];
                IncludeExpansionReserveSlot = true;
                ExpansionNote = "I/O 扩展预留槽位";
            }

            public string StationName { get; set; }
            public string Location { get; set; }
            public string IpAddress { get; set; }
            public string RackTitle { get; set; }
            public int? PageNumber { get; set; }
            public RackSlotSpec[] Slots { get; set; }
            public bool IncludeExpansionReserveSlot { get; set; }
            public string ExpansionNote { get; set; }
        }

        public sealed class PlcRackHardwareConfig
        {
            public PlcRackHardwareConfig()
            {
                StartPageNumber = 100;
                BottomLeft = new PointD(16.0, 40.0);
                TopRight = new PointD(404.0, 280.0);
                GridMm = 4.0;
                MaxSlotsPerPage = 10;
                PageType = DocumentType.Overview;
                Stations = new PlcRackStationSpec[0];
            }

            public string Plant { get; set; }
            public string Frame { get; set; }
            public int StartPageNumber { get; set; }
            public PointD BottomLeft { get; set; }
            public PointD TopRight { get; set; }
            public double GridMm { get; set; }
            public int MaxSlotsPerPage { get; set; }
            public DocumentType PageType { get; set; }
            public PlcRackStationSpec[] Stations { get; set; }
        }

        public sealed class PlcRackPagePlan
        {
            public PlcRackPagePlan()
            {
                SlotNumbers = new int[0];
            }

            public string StationName { get; set; }
            public string Location { get; set; }
            public int PageNumber { get; set; }
            public int[] SlotNumbers { get; set; }
            public bool ContinuesFromPrevious { get; set; }
        }

        public sealed class PlcRackHardwareResult
        {
            public PlcRackHardwareResult()
            {
                Pages = new Page[0];
                PagePlans = new PlcRackPagePlan[0];
                ModuleFunctions = new Function[0];
            }

            public Page[] Pages { get; set; }
            public PlcRackPagePlan[] PagePlans { get; set; }
            public Function[] ModuleFunctions { get; set; }
        }

        public enum BackboneMedium
        {
            CopperEthernet,
            SingleModeWdmFiber,
            MultiModeFiber
        }

        public sealed class FiberConverterSpec
        {
            public FiberConverterSpec()
            {
                ArticleVariant = "1";
                CopperPort = "RJ45";
                FiberPort = "SC";
            }

            public string DeviceTag { get; set; }
            public string PartNumber { get; set; }
            public string ArticleVariant { get; set; }
            public string Description { get; set; }
            public string SideLabel { get; set; }
            public string CopperPort { get; set; }
            public string FiberPort { get; set; }
            public string SupplyNet { get; set; }
            public string ZeroNet { get; set; }
            public string EarthNet { get; set; }
        }

        public sealed class CrossCabinetTrunkSpec
        {
            public CrossCabinetTrunkSpec()
            {
                CableArticleVariant = "1";
            }

            public string TrunkNetName { get; set; }
            public string SourceCabinet { get; set; }
            public string SourceSwitchTag { get; set; }
            public string SourcePort { get; set; }
            public string TargetCabinet { get; set; }
            public string TargetSwitchTag { get; set; }
            public string TargetPort { get; set; }
            public BackboneMedium Medium { get; set; }
            public string CableTag { get; set; }
            public string CableType { get; set; }
            public string CableLength { get; set; }
            public string CablePartNumber { get; set; }
            public string CableArticleVariant { get; set; }
            public int CableWireCount { get; set; }
            public string CableDescription { get; set; }
            public FiberConverterSpec SourceConverter { get; set; }
            public FiberConverterSpec TargetConverter { get; set; }
            public EplanApiToolkit.CableCoreMap CoreMap { get; set; }
        }

        public sealed class CabinetSwitchPageSpec
        {
            public string Location { get; set; }
            public int? PageNumber { get; set; }
            public string Title { get; set; }
            public SwitchTopologyConfig SwitchConfig { get; set; }
        }

        public sealed class MultiCabinetNetworkConfig
        {
            public MultiCabinetNetworkConfig()
            {
                StartPageNumber = 105;
                BottomLeft = new PointD(16.0, 40.0);
                TopRight = new PointD(404.0, 280.0);
                GridMm = 4.0;
                Cabinets = new CabinetSwitchPageSpec[0];
                Trunks = new CrossCabinetTrunkSpec[0];
            }

            public string Plant { get; set; }
            public string Frame { get; set; }
            public int StartPageNumber { get; set; }
            public PointD BottomLeft { get; set; }
            public PointD TopRight { get; set; }
            public double GridMm { get; set; }
            public CabinetSwitchPageSpec[] Cabinets { get; set; }
            public CrossCabinetTrunkSpec[] Trunks { get; set; }
            public EplanApiToolkit.CableCoreMap CoreMap { get; set; }
        }

        public sealed class MultiCabinetNetworkResult
        {
            public MultiCabinetNetworkResult()
            {
                Pages = new Page[0];
                TrunkInterruptions = new InterruptionPoint[0];
                BackboneCables = new Cable[0];
                ConverterFunctions = new Function[0];
            }

            public Page[] Pages { get; set; }
            public InterruptionPoint[] TrunkInterruptions { get; set; }
            public Cable[] BackboneCables { get; set; }
            public Function[] ConverterFunctions { get; set; }
        }

        public sealed class OverviewBlockSpec
        {
            public string Id { get; set; }
            public string Label { get; set; }
            public string Category { get; set; }
            public double GridX { get; set; }
            public double GridY { get; set; }
            public double WidthMm { get; set; }
            public double HeightMm { get; set; }
            public string Note { get; set; }
            public bool DashedBoundary { get; set; }
            public string ShapeKind;
            public string ZoneGroup;
        }

        public sealed class RoutingSegmentSpec
        {
            public string FromBlockId { get; set; }
            public string ToBlockId { get; set; }
            public string Kind { get; set; }
            public string Label { get; set; }
            public string CableTag { get; set; }
            public PointD[] Waypoints { get; set; }
        }

        public sealed class OverviewAndRoutingConfig
        {
            public OverviewAndRoutingConfig()
            {
                BottomLeft = new PointD(16.0, 40.0);
                TopRight = new PointD(404.0, 280.0);
                GridMm = 4.0;
                MechanicalTitle = "设备机械布置总图";
                RoutingTitle = "设备分布与动力弱电走线总览";
                Blocks = new OverviewBlockSpec[0];
                Routes = new RoutingSegmentSpec[0];
                IncludeLegend = true;
            }

            public string Plant { get; set; }
            public string Location { get; set; }
            public string Frame { get; set; }
            public PointD BottomLeft { get; set; }
            public PointD TopRight { get; set; }
            public double GridMm { get; set; }
            public string MechanicalDxfPath { get; set; }
            public string MechanicalPageCounter { get; set; }
            public string MechanicalTitle { get; set; }
            public string MechanicalScaleNote { get; set; }
            public string DxfEvidence { get; set; }
            public string RoutingPageCounter { get; set; }
            public string RoutingTitle { get; set; }
            public OverviewBlockSpec[] Blocks { get; set; }
            public RoutingSegmentSpec[] Routes { get; set; }
            public bool IncludeLegend { get; set; }
            public string[] SummaryNotes;
            public string ZoneTitle;
        }

        public sealed class OverviewAndRoutingResult
        {
            public OverviewAndRoutingResult()
            {
                LegendItems = new string[0];
            }

            public Page MechanicalPage { get; set; }
            public Page RoutingPage { get; set; }
            public double FittedDxfScale { get; set; }
            public int RenderedRouteCount { get; set; }
            public string[] LegendItems { get; set; }
        }

        /// <summary>Plans PLC / remote I/O rack overview pagination without mutating an EPLAN project.</summary>
        public static PlcRackPagePlan[] PlanPlcRackPages(PlcRackHardwareConfig config)
        {
            if (config == null) throw new ArgumentNullException("config");
            return RackBackboneOverviewCore.PlanRackPages(config);
        }

        /// <summary>Creates PLC and remote I/O hardware rack overview pages (/100-/104) with BU potential bars and expansion reserve slots.</summary>
        public static PlcRackHardwareResult BuildPlcRackHardwarePages(Project project, PlcRackHardwareConfig config)
        {
            if (project == null) throw new ArgumentNullException("project");
            if (config == null) throw new ArgumentNullException("config");
            return RackBackboneOverviewCore.BuildPlcRackHardwarePages(project, config);
        }

        /// <summary>Creates multi-cabinet Ethernet switch pages (/105-/149) with paired cross-cabinet fiber/copper trunks and media converters.</summary>
        public static MultiCabinetNetworkResult BuildMultiCabinetNetworkPages(Project project, MultiCabinetNetworkConfig config)
        {
            if (project == null) throw new ArgumentNullException("project");
            if (config == null) throw new ArgumentNullException("config");
            return RackBackboneOverviewCore.BuildMultiCabinetNetworkPages(project, config);
        }

        /// <summary>Creates optional /1 mechanical DXF overview and /2 simplified equipment & orthogonal cable routing overview with legend.</summary>
        public static OverviewAndRoutingResult BuildOverviewAndRoutingPages(Project project, OverviewAndRoutingConfig config)
        {
            if (project == null) throw new ArgumentNullException("project");
            if (config == null) throw new ArgumentNullException("config");
            return RackBackboneOverviewCore.BuildOverviewAndRoutingPages(project, config);
        }

        private static class RackBackboneOverviewCore
        {
            private const double Tolerance = 0.001;
            private const short ColorBlack = 0;
            private const short ColorBlue = 5;
            private const short ColorGray = 7;
            private const short ColorDarkRed = 14;
            private const short ColorDarkCyan = 134;

            private sealed class PlannedRackSlice
            {
                public PlcRackStationSpec Station;
                public PlcRackPagePlan Plan;
                public RackSlotSpec[] Slots;
                public bool IsLastSliceOfStation;
                public int? PreviousPageNumber;
                public int? NextPageNumber;
            }

            private sealed class TrunkEndpointBinding
            {
                public CrossCabinetTrunkSpec Trunk;
                public bool IsSource;
                public string Cabinet;
                public string SwitchTag;
                public string Port;
                public string PeerCabinet;
                public string PeerSwitchTag;
                public string PeerPort;
                public FiberConverterSpec Converter;
            }

            private sealed class RectBox
            {
                public double Left;
                public double Bottom;
                public double Right;
                public double Top;
                public double Width { get { return Right - Left; } }
                public double Height { get { return Top - Bottom; } }
                public double CenterX { get { return (Left + Right) / 2.0; } }
                public double CenterY { get { return (Bottom + Top) / 2.0; } }

                public RectBox(double left, double bottom, double right, double top)
                {
                    Left = left;
                    Bottom = bottom;
                    Right = right;
                    Top = top;
                }

                public bool Contains(double x, double y, double margin)
                {
                    return x > Left - margin && x < Right + margin && y > Bottom - margin && y < Top + margin;
                }

                public bool Overlaps(RectBox other, double margin)
                {
                    return Left < other.Right + margin && Right + margin > other.Left &&
                        Bottom < other.Top + margin && Top + margin > other.Bottom;
                }

                public bool Encloses(RectBox inner)
                {
                    return Left <= inner.Left + Tolerance && Right >= inner.Right - Tolerance &&
                        Bottom <= inner.Bottom + Tolerance && Top >= inner.Top - Tolerance;
                }
            }

            private sealed class BlockLayout
            {
                public OverviewBlockSpec Spec;
                public string NormalizedCategory;
                public RectBox Bounds;
                public bool IsDashed;
            }

            private sealed class LegendRowSpec
            {
                public string SymbolKind;
                public string Label;
                public short ColorId;
            }

            private sealed class GridMinHeap
            {
                private readonly List<HeapItem> items = new List<HeapItem>();

                public struct HeapItem
                {
                    public int Key;
                    public double Priority;
                }

                public int Count { get { return items.Count; } }

                public void Push(int key, double priority)
                {
                    items.Add(new HeapItem { Key = key, Priority = priority });
                    int child = items.Count - 1;
                    while (child > 0)
                    {
                        int parent = (child - 1) / 2;
                        if (items[parent].Priority <= items[child].Priority) break;
                        HeapItem tmp = items[parent];
                        items[parent] = items[child];
                        items[child] = tmp;
                        child = parent;
                    }
                }

                public HeapItem Pop()
                {
                    HeapItem top = items[0];
                    int last = items.Count - 1;
                    items[0] = items[last];
                    items.RemoveAt(last);
                    int parent = 0;
                    while (true)
                    {
                        int left = parent * 2 + 1;
                        int right = left + 1;
                        int smallest = parent;
                        if (left < items.Count && items[left].Priority < items[smallest].Priority) smallest = left;
                        if (right < items.Count && items[right].Priority < items[smallest].Priority) smallest = right;
                        if (smallest == parent) break;
                        HeapItem tmp = items[parent];
                        items[parent] = items[smallest];
                        items[smallest] = tmp;
                        parent = smallest;
                    }
                    return top;
                }
            }

            private static bool IsFinite(double value)
            {
                return !Double.IsNaN(value) && !Double.IsInfinity(value);
            }

            private static bool IsFinitePoint(PointD p)
            {
                return IsFinite(p.X) && IsFinite(p.Y);
            }

            private static bool Near(double a, double b)
            {
                return Math.Abs(a - b) <= Tolerance;
            }

            private static double Snap(double value, double grid)
            {
                return Math.Round(value / grid, MidpointRounding.AwayFromZero) * grid;
            }

            private static double SnapDown(double value, double grid)
            {
                return Math.Floor(value / grid + 1e-9) * grid;
            }

            private static double SnapUp(double value, double grid)
            {
                return Math.Ceiling(value / grid - 1e-9) * grid;
            }

            private static string RequireText(string value, string paramName, string message)
            {
                if (String.IsNullOrWhiteSpace(value))
                    throw new ArgumentException(message, paramName);
                return value.Trim();
            }

            private static string TrimOrEmpty(string value)
            {
                return String.IsNullOrWhiteSpace(value) ? "" : value.Trim();
            }

            private static string CleanStructure(string value)
            {
                return TrimOrEmpty(value).TrimStart('=', '+');
            }

            private static string QualifyTag(string plant, string location, string rawTag)
            {
                string trimmed = TrimOrEmpty(rawTag);
                if (trimmed.Length == 0) return "";
                if (trimmed.StartsWith("=", StringComparison.Ordinal)) return trimmed;
                string p = CleanStructure(plant);
                string l = CleanStructure(location);
                if (trimmed.StartsWith("+", StringComparison.Ordinal)) return "=" + p + trimmed;
                if (trimmed.StartsWith("-", StringComparison.Ordinal)) return "=" + p + "+" + l + trimmed;
                return "=" + p + "+" + l + "-" + trimmed;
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

            private static void AttachArticleSafe(Function function, string partNumber, string articleVariant)
            {
                if (function == null || String.IsNullOrWhiteSpace(partNumber)) return;
                string part = partNumber.Trim();
                string variant = String.IsNullOrWhiteSpace(articleVariant) ? "1" : articleVariant.Trim();
                bool exists = function.ArticleReferences != null &&
                    function.ArticleReferences.Any(a =>
                        String.Equals(a.PartNr, part, StringComparison.OrdinalIgnoreCase) &&
                        String.Equals(String.IsNullOrWhiteSpace(a.VariantNr) ? "1" : a.VariantNr, variant, StringComparison.OrdinalIgnoreCase));
                if (exists) return;
                try
                {
                    function.AddArticleReference(part, variant, 1);
                }
                catch (CannotAddArticleException)
                {
                    function.Properties.FUNC_ARTICLE_PARTNR[1] = part;
                    function.Properties.FUNC_ARTICLE_VARIANT[1] = variant;
                    function.Properties.FUNC_ARTICLE_COUNT[1] = 1;
                }
            }

            private static G.Line DrawLine(Page page, PointD start, PointD end, short colorId, double width)
            {
                var line = new G.Line();
                line.Create(page, start, end);
                line.Pen = new G.Pen(colorId, 0, 1.0, width, line.Pen.LineEndType);
                return line;
            }

            private static G.Rectangle DrawRect(Page page, PointD bottomLeft, PointD topRight, short colorId, double width)
            {
                var rect = new G.Rectangle();
                rect.Create(page);
                rect.SetArea(bottomLeft, topRight);
                rect.Pen = new G.Pen(colorId, 0, 1.0, width, rect.Pen.LineEndType);
                return rect;
            }

            private static void DrawJunctionNode(Page page, PointD center, short colorId, double outerRadius)
            {
                var outer = new G.Arc();
                outer.Create(page);
                outer.SetCircle(center, outerRadius);
                outer.Pen = new G.Pen(colorId, 0, 1.0, 0.28, outer.Pen.LineEndType);
                var inner = new G.Arc();
                inner.Create(page);
                inner.SetCircle(center, Math.Max(0.35, outerRadius * 0.25));
                inner.Pen = new G.Pen(colorId, 0, 1.0, 0.24, inner.Pen.LineEndType);
            }

            private static G.Text DrawLabel(Page page, string text, PointD anchor, double height,
                G.TextBase.JustificationType justify, short colorId)
            {
                var label = AddZoneLabel(page, text, anchor, height);
                label.Justification = justify;
                label.TextColorId = colorId;
                return label;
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
                if (func.Pins != null && func.Pins.Length > 0)
                {
                    PointD offset = func.Pins[0].Location;
                    func.Location = new PointD(pinTarget.X - offset.X, pinTarget.Y - offset.Y);
                }
                return func;
            }

            private static Function PlaceNetworkPortWithCrossRef(Page page, string fullTag, string pinName,
                PinBase.Directions facing, PointD pinTarget)
            {
                var port = PlaceAuxiliaryPin(page, fullTag, "NWB1CPPO", facing, pinName, pinTarget);
                port.ManualPlacementType = DocumentType.Circuit;
                port.VisibleName = "";
                if (port.Name != fullTag) port.Name = fullTag;
                port.IsMainFunction = false;
                port.Properties.FUNC_CONNECTIONDESIGNATION[1] = pinName;
                port.SwitchLocalPropertyPlacements(true);
                foreach (var old in port.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();

                bool facesLeft = facing == PinBase.Directions.Left;
                var pinProp = Property(20022);
                pinProp.Index = 1;
                EplanApiToolkit.AppendProperty(port, pinProp,
                    new PointD(facesLeft ? 2.5 : -2.5, 2.2), 1.35,
                    facesLeft ? G.TextBase.JustificationType.BottomLeft : G.TextBase.JustificationType.BottomRight);
                EplanApiToolkit.AppendProperty(port, Property(20301),
                    new PointD(facesLeft ? 2.5 : -2.5, -2.2), 1.35,
                    facesLeft ? G.TextBase.JustificationType.TopLeft : G.TextBase.JustificationType.TopRight);
                return port;
            }

            // =========================================================================
            // 1. PLC / Remote I/O Station Rack Hardware Overview (/100 - /104)
            // =========================================================================

            private static bool RequiresSupplyNet(RackSlotSpec slot)
            {
                if (slot.IsSpare) return false;
                if (slot.BaseUnitKind == RackBaseUnitKind.LightNewPotentialGroup) return true;
                string mtype = TrimOrEmpty(slot.ModuleType).ToUpperInvariant();
                return mtype == "PS" || mtype == "CPU" || mtype == "IM";
            }

            private static List<PlannedRackSlice> BuildRackSlices(PlcRackHardwareConfig config)
            {
                RequireArea(config.BottomLeft, config.TopRight);
                if (!IsFinite(config.GridMm) || config.GridMm <= 0)
                    throw new ArgumentOutOfRangeException("config", "GridMm must be finite and positive.");
                if (config.StartPageNumber < 1)
                    throw new ArgumentOutOfRangeException("config", "StartPageNumber must be positive.");
                if (config.MaxSlotsPerPage < 1)
                    throw new ArgumentOutOfRangeException("config", "MaxSlotsPerPage must be at least 1.");
                RequireText(config.Plant, "config", "PlcRackHardwareConfig requires a non-empty Plant.");
                if (config.Stations == null || config.Stations.Length == 0)
                    throw new ArgumentException("PlcRackHardwareConfig requires at least one station.", "config");

                double usableWidth = (config.TopRight.X - config.BottomLeft.X) - 16.0;
                if (usableWidth < 40.0)
                    throw new ArgumentException("Working area is too narrow for a PLC rack overview.", "config");

                var slices = new List<PlannedRackSlice>();
                var seenStationNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var usedPages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int nextAutoPage = config.StartPageNumber;

                for (int sIdx = 0; sIdx < config.Stations.Length; sIdx++)
                {
                    var station = config.Stations[sIdx];
                    if (station == null)
                        throw new ArgumentException("Station entry at index " + sIdx + " is null.", "config");
                    string stationName = RequireText(station.StationName, "config",
                        "Each PlcRackStationSpec requires a non-empty StationName.");
                    string location = CleanStructure(RequireText(station.Location, "config",
                        "Station '" + stationName + "' requires a non-empty Location."));
                    if (!seenStationNames.Add(stationName))
                        throw new ArgumentException("Duplicate PLC rack StationName: " + stationName, "config");
                    if (station.PageNumber.HasValue && station.PageNumber.Value < 1)
                        throw new ArgumentOutOfRangeException("config", "Station PageNumber must be positive.");
                    if (station.Slots == null || station.Slots.Length == 0)
                        throw new ArgumentException("Station '" + stationName + "' requires at least one RackSlotSpec.", "config");

                    var seenSlotNumbers = new HashSet<int>();
                    var seenTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < station.Slots.Length; i++)
                    {
                        var slot = station.Slots[i];
                        if (slot == null)
                            throw new ArgumentException("Station '" + stationName + "' contains a null RackSlotSpec.", "config");
                        if (slot.SlotNumber < 0)
                            throw new ArgumentOutOfRangeException("config",
                                "SlotNumber must be non-negative on station '" + stationName + "'.");
                        if (!seenSlotNumbers.Add(slot.SlotNumber))
                            throw new ArgumentException("Duplicate SlotNumber " + slot.SlotNumber +
                                " on station '" + stationName + "'.", "config");
                        if (!IsFinite(slot.WidthWeight) || slot.WidthWeight <= 0)
                            throw new ArgumentOutOfRangeException("config",
                                "WidthWeight must be finite and positive for slot " + slot.SlotNumber + ".");
                        if (!slot.IsSpare)
                        {
                            string tag = RequireText(slot.ModuleTag, "config",
                                "Non-spare slot " + slot.SlotNumber + " on station '" + stationName + "' requires ModuleTag.");
                            RequireText(slot.ModuleType, "config",
                                "Non-spare slot " + slot.SlotNumber + " on station '" + stationName + "' requires ModuleType.");
                            if (!seenTags.Add(tag))
                                throw new ArgumentException("Duplicate ModuleTag '" + tag +
                                    "' on station '" + stationName + "'.", "config");
                        }
                        if (RequiresSupplyNet(slot) && String.IsNullOrWhiteSpace(slot.SupplyNet))
                            throw new ArgumentException("Slot " + slot.SlotNumber + " (" + TrimOrEmpty(slot.ModuleType) +
                                ") on station '" + stationName + "' requires SupplyNet.", "config");
                    }

                    var ordered = station.Slots.OrderBy(s => s.SlotNumber).ToArray();

                    // Validate BaseUnit potential-group continuity: a dark bridged BU must follow a light new-potential BU.
                    bool hasActivePotentialGroup = false;
                    for (int i = 0; i < ordered.Length; i++)
                    {
                        var slot = ordered[i];
                        if (slot.BaseUnitKind == RackBaseUnitKind.LightNewPotentialGroup)
                            hasActivePotentialGroup = true;
                        else if (slot.BaseUnitKind == RackBaseUnitKind.DarkBridgedPotential && !hasActivePotentialGroup)
                            throw new ArgumentException("Slot " + slot.SlotNumber + " on station '" + stationName +
                                "' uses DarkBridgedPotential without a preceding LightNewPotentialGroup BaseUnit.", "config");
                    }

                    int stationStartPage = station.PageNumber.HasValue ? station.PageNumber.Value : nextAutoPage;
                    var stationSlices = new List<PlannedRackSlice>();
                    int cursor = 0;
                    int sliceIndex = 0;
                    while (cursor < ordered.Length)
                    {
                        int count = Math.Min(config.MaxSlotsPerPage, ordered.Length - cursor);
                        // Ensure every slot gets at least 18 mm of usable horizontal width on the page.
                        const double minSlotWidthMm = 18.0;
                        while (count > 1)
                        {
                            bool lastCandidate = (cursor + count) >= ordered.Length;
                            double totalWeight = 0.0;
                            double minWeight = Double.MaxValue;
                            for (int k = 0; k < count; k++)
                            {
                                double w = ordered[cursor + k].WidthWeight;
                                totalWeight += w;
                                if (w < minWeight) minWeight = w;
                            }
                            if (lastCandidate && station.IncludeExpansionReserveSlot)
                                totalWeight += 0.85;
                            double gaps = Math.Max(0, count - 1 + (lastCandidate && station.IncludeExpansionReserveSlot ? 1 : 0)) * 2.0;
                            double narrowest = (usableWidth - gaps) * (minWeight / totalWeight);
                            if (narrowest >= minSlotWidthMm - Tolerance) break;
                            count--;
                        }

                        var chunk = new RackSlotSpec[count];
                        Array.Copy(ordered, cursor, chunk, 0, count);
                        int pageNum = stationStartPage + sliceIndex;
                        string pageKey = location + "/" + pageNum.ToString(CultureInfo.InvariantCulture);
                        if (!usedPages.Add(pageKey))
                            throw new ArgumentException("Page number collision at +" + pageKey +
                                " while planning PLC rack pages.", "config");

                        var plan = new PlcRackPagePlan
                        {
                            StationName = stationName,
                            Location = location,
                            PageNumber = pageNum,
                            SlotNumbers = chunk.Select(s => s.SlotNumber).ToArray(),
                            ContinuesFromPrevious = sliceIndex > 0
                        };
                        stationSlices.Add(new PlannedRackSlice
                        {
                            Station = station,
                            Plan = plan,
                            Slots = chunk,
                            IsLastSliceOfStation = (cursor + count) >= ordered.Length
                        });

                        cursor += count;
                        sliceIndex++;
                    }

                    for (int i = 0; i < stationSlices.Count; i++)
                    {
                        if (i > 0) stationSlices[i].PreviousPageNumber = stationSlices[i - 1].Plan.PageNumber;
                        if (i + 1 < stationSlices.Count) stationSlices[i].NextPageNumber = stationSlices[i + 1].Plan.PageNumber;
                        slices.Add(stationSlices[i]);
                    }
                    int lastAssigned = stationSlices[stationSlices.Count - 1].Plan.PageNumber;
                    if (lastAssigned + 1 > nextAutoPage) nextAutoPage = lastAssigned + 1;
                }

                return slices;
            }

            public static PlcRackPagePlan[] PlanRackPages(PlcRackHardwareConfig config)
            {
                return BuildRackSlices(config).Select(s => s.Plan).ToArray();
            }

            public static PlcRackHardwareResult BuildPlcRackHardwarePages(Project project, PlcRackHardwareConfig config)
            {
                var slices = BuildRackSlices(config);
                string plant = CleanStructure(config.Plant);
                double grid = config.GridMm;
                var pages = new List<Page>();
                var plans = new List<PlcRackPagePlan>();
                var moduleFunctions = new List<Function>();

                for (int sIdx = 0; sIdx < slices.Count; sIdx++)
                {
                    var slice = slices[sIdx];
                    var station = slice.Station;
                    var plan = slice.Plan;
                    string baseTitle = String.IsNullOrWhiteSpace(station.RackTitle)
                        ? plan.StationName + " PLC 机架硬件总览"
                        : station.RackTitle.Trim();
                    string pageTitle = plan.ContinuesFromPrevious ? baseTitle + " (续)" : baseTitle;

                    var page = CreatePage(project, plant, plan.Location,
                        plan.PageNumber.ToString(CultureInfo.InvariantCulture),
                        pageTitle, config.PageType, config.Frame);
                    pages.Add(page);
                    plans.Add(plan);

                    RenderRackSlice(page, plant, config, slice, moduleFunctions, grid);
                }

                return new PlcRackHardwareResult
                {
                    Pages = pages.ToArray(),
                    PagePlans = plans.ToArray(),
                    ModuleFunctions = moduleFunctions.ToArray()
                };
            }

            private static void RenderRackSlice(Page page, string plant, PlcRackHardwareConfig config,
                PlannedRackSlice slice, List<Function> moduleFunctions, double grid)
            {
                var station = slice.Station;
                var plan = slice.Plan;
                var slots = slice.Slots;
                double left = config.BottomLeft.X;
                double bottom = config.BottomLeft.Y;
                double right = config.TopRight.X;
                double top = config.TopRight.Y;
                double areaH = top - bottom;

                // 1. Station header banner
                double headerBottom = SnapDown(top - Math.Min(26.0, areaH * 0.14), grid);
                DrawRect(page, new PointD(left, headerBottom), new PointD(right, top), ColorDarkCyan, 0.25);

                string bannerTitle = String.IsNullOrWhiteSpace(station.RackTitle)
                    ? plan.StationName + " 硬件机架总览"
                    : station.RackTitle.Trim();
                if (plan.ContinuesFromPrevious) bannerTitle += " (续)";
                DrawLabel(page, bannerTitle, new PointD(left + 4.0, top - 4.0), 2.4,
                    G.TextBase.JustificationType.TopLeft, ColorBlack);

                string slotSpan = "槽位 #" + slots[0].SlotNumber.ToString(CultureInfo.InvariantCulture) +
                    "–#" + slots[slots.Length - 1].SlotNumber.ToString(CultureInfo.InvariantCulture);
                string meta = "站名: " + plan.StationName + "   位置: +" + plan.Location + "   " + slotSpan;
                if (!String.IsNullOrWhiteSpace(station.IpAddress))
                    meta += "   IP: " + station.IpAddress.Trim();
                DrawLabel(page, meta, new PointD(left + 4.0, headerBottom + 4.5), 1.6,
                    G.TextBase.JustificationType.BottomLeft, ColorDarkCyan);

                if (slice.PreviousPageNumber.HasValue)
                {
                    DrawLabel(page, "← 接 /" + slice.PreviousPageNumber.Value.ToString(CultureInfo.InvariantCulture),
                        new PointD(right - 4.0, top - 4.0), 1.6,
                        G.TextBase.JustificationType.TopRight, ColorDarkRed);
                }
                if (slice.NextPageNumber.HasValue)
                {
                    DrawLabel(page, "续至 /" + slice.NextPageNumber.Value.ToString(CultureInfo.InvariantCulture) + " →",
                        new PointD(right - 4.0, headerBottom + 4.5), 1.6,
                        G.TextBase.JustificationType.BottomRight, ColorDarkRed);
                }

                // 2. Vertical bands for rack modules, BaseUnit potential bar, and bottom legend
                bool hasAnyBu = slots.Any(s => s.BaseUnitKind != RackBaseUnitKind.None);
                double legendTop = SnapUp(bottom + 14.0, grid);
                double buBottom = legendTop + 4.0;
                double buTop = hasAnyBu ? SnapUp(buBottom + 32.0, grid) : buBottom;
                double cardBottom = hasAnyBu ? buTop + 6.0 : legendTop + 12.0;
                double cardTop = SnapDown(headerBottom - 10.0, grid);
                if (cardTop - cardBottom < 44.0)
                {
                    cardBottom = Math.Max(bottom + 18.0, cardTop - 64.0);
                    buTop = cardBottom - 4.0;
                    buBottom = Math.Max(bottom + 6.0, buTop - 24.0);
                }

                // Backplane / DIN rail horizontal guide line behind modules
                double railY = Snap((cardBottom + cardTop) / 2.0, grid);
                double rackLeft = left + 8.0;
                double rackRight = right - 8.0;
                DrawLine(page, new PointD(left + 2.0, railY), new PointD(right - 2.0, railY), ColorGray, 0.18);

                // 3. Proportional horizontal slot widths
                bool drawReserve = slice.IsLastSliceOfStation && station.IncludeExpansionReserveSlot;
                double slotGap = 2.0;
                int visualSlotCount = slots.Length + (drawReserve ? 1 : 0);
                double totalWeight = slots.Sum(s => s.WidthWeight) + (drawReserve ? 0.85 : 0.0);
                double usableW = (rackRight - rackLeft) - Math.Max(0, visualSlotCount - 1) * slotGap;

                double cursorX = rackLeft;
                double prevBuRight = 0.0;
                bool prevHadBu = false;
                double buMidY = (buBottom + buTop) / 2.0;

                for (int i = 0; i < slots.Length; i++)
                {
                    var slot = slots[i];
                    double rawW = usableW * (slot.WidthWeight / totalWeight);
                    double slotLeft = cursorX;
                    double slotRight = (i == slots.Length - 1 && !drawReserve) ? rackRight : (cursorX + rawW);
                    double slotW = slotRight - slotLeft;
                    double slotCenterX = (slotLeft + slotRight) / 2.0;

                    if (slot.IsSpare)
                    {
                        EplanApiToolkit.DashedRectC(page, new PointD(slotLeft, cardBottom),
                            new PointD(slotRight, cardTop), ColorGray, 0.20, 2.6, 1.6);
                        string spareHead = "#" + slot.SlotNumber.ToString(CultureInfo.InvariantCulture) + "  " +
                            (String.IsNullOrWhiteSpace(slot.ModuleType) ? "Spare" : slot.ModuleType.Trim());
                        DrawLabel(page, spareHead, new PointD(slotCenterX, cardTop - 4.0), 1.5,
                            G.TextBase.JustificationType.TopCenter, ColorGray);
                        string spareBody = String.IsNullOrWhiteSpace(slot.Description) ? "备用槽位" : slot.Description.Trim();
                        DrawLabel(page, spareBody, new PointD(slotCenterX, railY), 1.45,
                            G.TextBase.JustificationType.MiddleCenter, ColorGray);
                    }
                    else
                    {
                        string fullTag = QualifyTag(plant, plan.Location, slot.ModuleTag);
                        string desc = TrimOrEmpty(slot.Description);
                        var box = AddDeviceBox(page, fullTag, new PointD(slotLeft, cardBottom),
                            new PointD(slotRight, cardTop), desc.Length == 0 ? null : desc, null, slot.ArticleVariant);
                        box.IsMainFunction = slot.IsMainFunction;
                        box.VisibleName = ShortVisibleTag(fullTag);
                        if (box.Name != fullTag) box.Name = fullTag;

                        if (slot.IsMainFunction && !String.IsNullOrWhiteSpace(slot.PartNumber))
                            AttachArticleSafe(box, slot.PartNumber, slot.ArticleVariant);

                        box.SwitchLocalPropertyPlacements(true);
                        foreach (var old in box.PropertyPlacements.ToArray())
                            if (old.IsValid) old.Remove();

                        double textH = slotW >= 32.0 ? 1.55 : 1.30;
                        double headerLineY = cardTop - 11.0;
                        DrawLine(page, new PointD(slotLeft, headerLineY), new PointD(slotRight, headerLineY), ColorDarkCyan, 0.18);

                        // Top slot index & module type badge
                        string badge = "#" + slot.SlotNumber.ToString(CultureInfo.InvariantCulture) + " " + slot.ModuleType.Trim();
                        DrawLabel(page, badge, new PointD(slotCenterX, cardTop - 3.0), textH,
                            G.TextBase.JustificationType.TopCenter, ColorBlack);

                        // Device tag (20010), description (20011), part number (20100[1])
                        EplanApiToolkit.AppendProperty(box, Property(20010),
                            new PointD(slotCenterX - box.Location.X, (headerLineY - 3.5) - box.Location.Y),
                            textH, G.TextBase.JustificationType.TopCenter);
                        if (desc.Length > 0)
                        {
                            EplanApiToolkit.AppendProperty(box, Properties.Function.FUNC_TEXT,
                                new PointD(slotCenterX - box.Location.X, (headerLineY - 12.0) - box.Location.Y),
                                Math.Max(1.2, textH - 0.15), G.TextBase.JustificationType.TopCenter);
                        }
                        if (!String.IsNullOrWhiteSpace(slot.PartNumber) || slot.IsMainFunction)
                        {
                            ShowArticlePartNr(box,
                                new PointD(slotCenterX - box.Location.X, (cardBottom + 24.0) - box.Location.Y),
                                Math.Max(1.15, textH - 0.2), G.TextBase.JustificationType.BottomCenter);
                        }

                        // Address range band
                        double addrLineY = cardBottom + 16.0;
                        DrawLine(page, new PointD(slotLeft, addrLineY), new PointD(slotRight, addrLineY), ColorGray, 0.14);
                        if (!String.IsNullOrWhiteSpace(slot.AddressRange))
                        {
                            DrawLabel(page, slot.AddressRange.Trim(), new PointD(slotCenterX, addrLineY - 3.0),
                                Math.Max(1.2, textH - 0.1), G.TextBase.JustificationType.TopCenter, ColorDarkCyan);
                        }

                        // Supply / Zero net summary at card bottom for PS/CPU/IM or light BU feeds
                        if (!String.IsNullOrWhiteSpace(slot.SupplyNet))
                        {
                            string pwr = slot.SupplyNet.Trim();
                            if (!String.IsNullOrWhiteSpace(slot.ZeroNet))
                                pwr += " / " + slot.ZeroNet.Trim();
                            DrawLabel(page, pwr, new PointD(slotCenterX, cardBottom + 2.5),
                                1.25, G.TextBase.JustificationType.BottomCenter, ColorDarkRed);
                        }

                        moduleFunctions.Add(box);
                    }

                    // 4. BaseUnit potential group bar below the slot
                    if (slot.BaseUnitKind != RackBaseUnitKind.None)
                    {
                        bool isLight = slot.BaseUnitKind == RackBaseUnitKind.LightNewPotentialGroup;
                        if (isLight)
                        {
                            // Vertical potential-group isolation bar on the left boundary of a new light BU
                            DrawLine(page, new PointD(slotLeft - slotGap / 2.0, buBottom - 2.0),
                                new PointD(slotLeft - slotGap / 2.0, buTop + 3.0), ColorDarkRed, 0.35);
                            DrawRect(page, new PointD(slotLeft, buBottom), new PointD(slotRight, buTop), ColorDarkCyan, 0.24);
                            DrawLabel(page, "BU 浅色 · 新建电位组", new PointD(slotCenterX, buTop - 2.5), 1.3,
                                G.TextBase.JustificationType.TopCenter, ColorDarkRed);
                            string feedText = TrimOrEmpty(slot.SupplyNet);
                            if (!String.IsNullOrWhiteSpace(slot.ZeroNet))
                                feedText += " / " + slot.ZeroNet.Trim();
                            if (feedText.Length > 0)
                                DrawLabel(page, "↑ " + feedText, new PointD(slotCenterX, buMidY - 1.0), 1.25,
                                    G.TextBase.JustificationType.MiddleCenter, ColorDarkRed);
                        }
                        else
                        {
                            // Dark bridged BU: thicker dark border + internal shading lines + bridge link from previous BU
                            DrawRect(page, new PointD(slotLeft, buBottom), new PointD(slotRight, buTop), ColorBlack, 0.24);
                            DrawLine(page, new PointD(slotLeft + 1.5, buTop - 1.5),
                                new PointD(slotRight - 1.5, buTop - 1.5), ColorGray, 0.16);
                            DrawLine(page, new PointD(slotLeft + 1.5, buBottom + 1.5),
                                new PointD(slotRight - 1.5, buBottom + 1.5), ColorGray, 0.16);
                            DrawLabel(page, "BU 深色 · 桥接电位", new PointD(slotCenterX, buTop - 2.8), 1.3,
                                G.TextBase.JustificationType.TopCenter, ColorBlack);
                            if (prevHadBu)
                            {
                                DrawLine(page, new PointD(prevBuRight, buMidY), new PointD(slotLeft, buMidY),
                                    ColorDarkRed, 0.30);
                            }
                            else if (plan.ContinuesFromPrevious)
                            {
                                DrawLine(page, new PointD(left + 2.0, buMidY), new PointD(slotLeft, buMidY),
                                    ColorDarkRed, 0.30);
                            }
                        }

                        if (!String.IsNullOrWhiteSpace(slot.BaseUnitPart))
                        {
                            DrawLabel(page, slot.BaseUnitPart.Trim(), new PointD(slotCenterX, buBottom + 2.5), 1.2,
                                G.TextBase.JustificationType.BottomCenter, ColorGray);
                        }

                        // Vertical tick linking slot to BU
                        DrawLine(page, new PointD(slotCenterX, cardBottom), new PointD(slotCenterX, buTop), ColorGray, 0.16);
                        prevBuRight = slotRight;
                        prevHadBu = true;
                    }
                    else
                    {
                        prevHadBu = false;
                    }

                    cursorX = slotRight + slotGap;
                }

                // 5. Optional dashed I/O expansion reserve slot
                if (drawReserve)
                {
                    double resLeft = cursorX;
                    double resRight = rackRight;
                    double resCenter = (resLeft + resRight) / 2.0;
                    EplanApiToolkit.DashedRectC(page, new PointD(resLeft, cardBottom),
                        new PointD(resRight, cardTop), ColorDarkCyan, 0.22, 2.8, 1.6);
                    string note = String.IsNullOrWhiteSpace(station.ExpansionNote)
                        ? "I/O 扩展预留槽位"
                        : station.ExpansionNote.Trim();
                    DrawLabel(page, "预留", new PointD(resCenter, cardTop - 4.0), 1.5,
                        G.TextBase.JustificationType.TopCenter, ColorDarkCyan);
                    DrawLabel(page, note, new PointD(resCenter, railY), 1.4,
                        G.TextBase.JustificationType.MiddleCenter, ColorDarkCyan);
                }

                // 6. Footer potential-group / hardware legend strip
                string footer = hasAnyBu
                    ? "图例: 浅色 BU = 新建 24V 电位组（左侧暗红隔离线，独立馈电）；深色 BU = 向右桥接上一电位组；虚线框 = 备用 / 扩展预留"
                    : "图例: 实线框 = 实装机架模块（动态展示 20100[1] 部件号）；虚线框 = 备用 / 扩展预留";
                DrawLabel(page, footer, new PointD(left + 4.0, bottom + 4.0), 1.35,
                    G.TextBase.JustificationType.BottomLeft, ColorGray);
            }

            // =========================================================================
            // 2. Multi-Cabinet Network & Fiber Backbone (/105 - /149)
            // =========================================================================

            private static void ValidateFiberConverter(FiberConverterSpec conv, string label)
            {
                RequireText(conv.DeviceTag, "config", label + " requires a non-empty DeviceTag.");
                RequireText(conv.CopperPort, "config", label + " requires a non-empty CopperPort.");
                RequireText(conv.FiberPort, "config", label + " requires a non-empty FiberPort.");
            }

            private static string DefaultTrunkCoreId(BackboneMedium medium)
            {
                switch (medium)
                {
                    case BackboneMedium.SingleModeWdmFiber: return "FO-WDM";
                    case BackboneMedium.MultiModeFiber: return "FO-MM";
                    default: return "ETH";
                }
            }

            private static int DefaultTrunkWireCount(BackboneMedium medium)
            {
                switch (medium)
                {
                    case BackboneMedium.SingleModeWdmFiber: return 2;
                    case BackboneMedium.MultiModeFiber: return 4;
                    default: return 8;
                }
            }

            private static string MediumDisplayLabel(BackboneMedium medium)
            {
                switch (medium)
                {
                    case BackboneMedium.SingleModeWdmFiber: return "单模单纤 WDM 光纤主干";
                    case BackboneMedium.MultiModeFiber: return "多模光纤主干";
                    default: return "跨柜铜缆以太网主干";
                }
            }

            private static SwitchTopologyConfig CloneSwitchConfig(SwitchTopologyConfig src,
                PointD areaBl, PointD areaTr, double grid, EplanApiToolkit.CableCoreMap fallbackCoreMap)
            {
                return new SwitchTopologyConfig
                {
                    SwitchTag = src.SwitchTag,
                    SwitchDescription = src.SwitchDescription,
                    SwitchModelCaption = src.SwitchModelCaption,
                    SwitchPartNumber = src.SwitchPartNumber,
                    SwitchArticleVariant = src.SwitchArticleVariant,
                    PreferredMacroVariant = src.PreferredMacroVariant,
                    FallbackMacroPath = src.FallbackMacroPath,
                    FallbackAnchorsJsonPath = src.FallbackAnchorsJsonPath,
                    AreaBottomLeft = areaBl,
                    AreaTopRight = areaTr,
                    GridMm = src.GridMm > 0 ? src.GridMm : grid,
                    Links = src.Links == null ? new List<SwitchStationLinkSpec>() : src.Links.ToList(),
                    PowerFeeds = src.PowerFeeds == null ? new List<SwitchPowerFeedSpec>() : src.PowerFeeds.ToList(),
                    CoreMap = src.CoreMap ?? fallbackCoreMap,
                    FallbackPortDistribution = src.FallbackPortDistribution,
                    FallbackPowerDirection = src.FallbackPowerDirection,
                    AllowProceduralFallback = src.AllowProceduralFallback,
                    UseR05CardStyle = src.UseR05CardStyle
                };
            }

            public static MultiCabinetNetworkResult BuildMultiCabinetNetworkPages(Project project, MultiCabinetNetworkConfig config)
            {
                RequireArea(config.BottomLeft, config.TopRight);
                if (!IsFinite(config.GridMm) || config.GridMm <= 0)
                    throw new ArgumentOutOfRangeException("config", "GridMm must be finite and positive.");
                if (config.StartPageNumber < 1)
                    throw new ArgumentOutOfRangeException("config", "StartPageNumber must be positive.");
                string plant = CleanStructure(RequireText(config.Plant, "config",
                    "MultiCabinetNetworkConfig requires a non-empty Plant."));
                if (config.Cabinets == null || config.Cabinets.Length == 0)
                    throw new ArgumentException("MultiCabinetNetworkConfig requires at least one CabinetSwitchPageSpec.", "config");

                var cabinetByLocation = new Dictionary<string, CabinetSwitchPageSpec>(StringComparer.OrdinalIgnoreCase);
                var usedSwitchPortsByCab = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                var endpointsByCab = new Dictionary<string, List<TrunkEndpointBinding>>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < config.Cabinets.Length; i++)
                {
                    var cab = config.Cabinets[i];
                    if (cab == null)
                        throw new ArgumentException("Cabinet entry at index " + i + " is null.", "config");
                    string loc = CleanStructure(RequireText(cab.Location, "config",
                        "Each CabinetSwitchPageSpec requires a non-empty Location."));
                    if (cabinetByLocation.ContainsKey(loc))
                        throw new ArgumentException("Duplicate cabinet Location: " + loc, "config");
                    if (cab.SwitchConfig == null)
                        throw new ArgumentException("Cabinet '" + loc + "' requires SwitchConfig.", "config");
                    RequireText(cab.SwitchConfig.SwitchTag, "config",
                        "Cabinet '" + loc + "' SwitchConfig requires SwitchTag.");
                    if (cab.PageNumber.HasValue && cab.PageNumber.Value < 1)
                        throw new ArgumentOutOfRangeException("config", "Cabinet PageNumber must be positive.");

                    cabinetByLocation[loc] = cab;
                    endpointsByCab[loc] = new List<TrunkEndpointBinding>();
                    var usedPorts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (cab.SwitchConfig.Links != null)
                    {
                        foreach (var link in cab.SwitchConfig.Links)
                        {
                            if (link != null && !String.IsNullOrWhiteSpace(link.SwitchPort))
                                usedPorts.Add(link.SwitchPort.Trim());
                        }
                    }
                    usedSwitchPortsByCab[loc] = usedPorts;
                }

                var trunks = config.Trunks ?? new CrossCabinetTrunkSpec[0];
                var seenTrunkNets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seenTrunkCables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < trunks.Length; i++)
                {
                    var trunk = trunks[i];
                    if (trunk == null)
                        throw new ArgumentException("CrossCabinetTrunkSpec at index " + i + " is null.", "config");
                    string netName = RequireText(trunk.TrunkNetName, "config",
                        "Each CrossCabinetTrunkSpec requires a non-empty TrunkNetName.");
                    if (!seenTrunkNets.Add(netName))
                        throw new ArgumentException("Duplicate cross-cabinet TrunkNetName: " + netName, "config");

                    string srcCab = CleanStructure(RequireText(trunk.SourceCabinet, "config",
                        "Trunk '" + netName + "' requires SourceCabinet."));
                    string tgtCab = CleanStructure(RequireText(trunk.TargetCabinet, "config",
                        "Trunk '" + netName + "' requires TargetCabinet."));
                    if (String.Equals(srcCab, tgtCab, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Trunk '" + netName +
                            "' must connect two distinct cabinets (both are '" + srcCab + "').", "config");
                    CabinetSwitchPageSpec srcSpec, tgtSpec;
                    if (!cabinetByLocation.TryGetValue(srcCab, out srcSpec))
                        throw new ArgumentException("Trunk '" + netName + "' references unknown SourceCabinet: " + srcCab, "config");
                    if (!cabinetByLocation.TryGetValue(tgtCab, out tgtSpec))
                        throw new ArgumentException("Trunk '" + netName + "' references unknown TargetCabinet: " + tgtCab, "config");

                    string srcSwitch = String.IsNullOrWhiteSpace(trunk.SourceSwitchTag)
                        ? srcSpec.SwitchConfig.SwitchTag.Trim()
                        : trunk.SourceSwitchTag.Trim();
                    string tgtSwitch = String.IsNullOrWhiteSpace(trunk.TargetSwitchTag)
                        ? tgtSpec.SwitchConfig.SwitchTag.Trim()
                        : trunk.TargetSwitchTag.Trim();
                    if (!String.Equals(QualifyTag(plant, srcCab, srcSwitch),
                        QualifyTag(plant, srcCab, srcSpec.SwitchConfig.SwitchTag), StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Trunk '" + netName + "' SourceSwitchTag '" + srcSwitch +
                            "' does not match cabinet '" + srcCab + "' switch '" + srcSpec.SwitchConfig.SwitchTag + "'.", "config");
                    if (!String.Equals(QualifyTag(plant, tgtCab, tgtSwitch),
                        QualifyTag(plant, tgtCab, tgtSpec.SwitchConfig.SwitchTag), StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("Trunk '" + netName + "' TargetSwitchTag '" + tgtSwitch +
                            "' does not match cabinet '" + tgtCab + "' switch '" + tgtSpec.SwitchConfig.SwitchTag + "'.", "config");

                    string srcPort = RequireText(trunk.SourcePort, "config", "Trunk '" + netName + "' requires SourcePort.");
                    string tgtPort = RequireText(trunk.TargetPort, "config", "Trunk '" + netName + "' requires TargetPort.");
                    if (!usedSwitchPortsByCab[srcCab].Add(srcPort))
                        throw new ArgumentException("Trunk '" + netName + "' collides with an already-used port '" +
                            srcPort + "' on cabinet '" + srcCab + "'.", "config");
                    if (!usedSwitchPortsByCab[tgtCab].Add(tgtPort))
                        throw new ArgumentException("Trunk '" + netName + "' collides with an already-used port '" +
                            tgtPort + "' on cabinet '" + tgtCab + "'.", "config");

                    string cableTag = RequireText(trunk.CableTag, "config", "Trunk '" + netName + "' requires CableTag.");
                    if (!seenTrunkCables.Add(QualifyTag(plant, srcCab, cableTag)))
                        throw new ArgumentException("Duplicate backbone CableTag: " + cableTag, "config");
                    RequireText(trunk.CableType, "config", "Trunk '" + netName + "' requires CableType.");

                    if (trunk.Medium == BackboneMedium.CopperEthernet)
                    {
                        if (trunk.SourceConverter != null || trunk.TargetConverter != null)
                            throw new ArgumentException("CopperEthernet trunk '" + netName +
                                "' cannot attach a FiberConverterSpec.", "config");
                    }
                    else if (trunk.Medium == BackboneMedium.SingleModeWdmFiber)
                    {
                        if ((trunk.SourceConverter == null) != (trunk.TargetConverter == null))
                            throw new ArgumentException("SingleModeWdmFiber trunk '" + netName +
                                "' requires both SourceConverter and TargetConverter when media converters are used.", "config");
                        if (trunk.SourceConverter != null && trunk.TargetConverter != null)
                        {
                            ValidateFiberConverter(trunk.SourceConverter, "SourceConverter on trunk '" + netName + "'");
                            ValidateFiberConverter(trunk.TargetConverter, "TargetConverter on trunk '" + netName + "'");
                            if (String.Equals(QualifyTag(plant, srcCab, trunk.SourceConverter.DeviceTag),
                                QualifyTag(plant, tgtCab, trunk.TargetConverter.DeviceTag), StringComparison.OrdinalIgnoreCase))
                                throw new ArgumentException("WDM SourceConverter and TargetConverter must have distinct DeviceTags on trunk '" +
                                    netName + "'.", "config");
                            string sideA = TrimOrEmpty(trunk.SourceConverter.SideLabel);
                            string sideB = TrimOrEmpty(trunk.TargetConverter.SideLabel);
                            if (sideA.Length == 0 || sideB.Length == 0 ||
                                String.Equals(sideA, sideB, StringComparison.OrdinalIgnoreCase))
                                throw new ArgumentException("SingleModeWdmFiber trunk '" + netName +
                                    "' requires distinct non-empty A/B SideLabels on its paired converters.", "config");
                        }
                        else if (String.Equals(srcPort, tgtPort, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new ArgumentException("SingleModeWdmFiber trunk '" + netName +
                                "' requires paired A/B media converters or distinct A/B SFP port designations.", "config");
                        }
                    }
                    else if (trunk.Medium == BackboneMedium.MultiModeFiber)
                    {
                        if (trunk.SourceConverter != null)
                            ValidateFiberConverter(trunk.SourceConverter, "SourceConverter on trunk '" + netName + "'");
                        if (trunk.TargetConverter != null)
                            ValidateFiberConverter(trunk.TargetConverter, "TargetConverter on trunk '" + netName + "'");
                    }
                    else
                    {
                        throw new ArgumentOutOfRangeException("config", "Unknown BackboneMedium on trunk '" + netName + "'.");
                    }

                    endpointsByCab[srcCab].Add(new TrunkEndpointBinding
                    {
                        Trunk = trunk,
                        IsSource = true,
                        Cabinet = srcCab,
                        SwitchTag = QualifyTag(plant, srcCab, srcSwitch),
                        Port = srcPort,
                        PeerCabinet = tgtCab,
                        PeerSwitchTag = QualifyTag(plant, tgtCab, tgtSwitch),
                        PeerPort = tgtPort,
                        Converter = trunk.SourceConverter
                    });
                    endpointsByCab[tgtCab].Add(new TrunkEndpointBinding
                    {
                        Trunk = trunk,
                        IsSource = false,
                        Cabinet = tgtCab,
                        SwitchTag = QualifyTag(plant, tgtCab, tgtSwitch),
                        Port = tgtPort,
                        PeerCabinet = srcCab,
                        PeerSwitchTag = QualifyTag(plant, srcCab, srcSwitch),
                        PeerPort = srcPort,
                        Converter = trunk.TargetConverter
                    });
                }

                // Assign unique page numbers across cabinets (including any continuation backbone pages)
                var pages = new List<Page>();
                var trunkInterruptions = new List<InterruptionPoint>();
                var backboneCables = new List<Cable>();
                var converterFunctions = new List<Function>();
                var usedPages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int nextPage = config.StartPageNumber;
                double grid = config.GridMm;

                for (int i = 0; i < config.Cabinets.Length; i++)
                {
                    var cab = config.Cabinets[i];
                    string loc = CleanStructure(cab.Location);
                    int pageNum = cab.PageNumber.HasValue ? cab.PageNumber.Value : nextPage;
                    string pageKey = loc + "/" + pageNum.ToString(CultureInfo.InvariantCulture);
                    if (!usedPages.Add(pageKey))
                        throw new ArgumentException("Page number collision at +" + pageKey +
                            " in MultiCabinetNetworkConfig.", "config");
                    if (pageNum + 1 > nextPage) nextPage = pageNum + 1;

                    string title = String.IsNullOrWhiteSpace(cab.Title)
                        ? "+" + loc + " 工业以太网交换机与主干拓扑"
                        : cab.Title.Trim();
                    var page = CreatePage(project, plant, loc, pageNum.ToString(CultureInfo.InvariantCulture),
                        title, DocumentType.Circuit, config.Frame);
                    pages.Add(page);

                    var cabTrunks = endpointsByCab[loc];
                    double areaLeft = config.BottomLeft.X;
                    double areaBottom = config.BottomLeft.Y;
                    double areaRight = config.TopRight.X;
                    double areaTop = config.TopRight.Y;

                    // Reserve bottom band for up to 2 trunks on the switch page; spill extra trunks to continuation pages.
                    var inlineTrunks = new List<TrunkEndpointBinding>();
                    var spillTrunks = new List<TrunkEndpointBinding>();
                    double reservedBackboneH = 0.0;
                    double totalAreaH = areaTop - areaBottom;
                    for (int t = 0; t < cabTrunks.Count; t++)
                    {
                        double rowH = ComputeTrunkRowHeight(cabTrunks[t]);
                        double candidateBand = (inlineTrunks.Count == 0 ? 10.0 : reservedBackboneH) + rowH;
                        if (inlineTrunks.Count < 2 && totalAreaH - candidateBand - 8.0 >= 132.0)
                        {
                            inlineTrunks.Add(cabTrunks[t]);
                            reservedBackboneH = candidateBand;
                        }
                        else
                        {
                            spillTrunks.Add(cabTrunks[t]);
                        }
                    }

                    double switchBottom = inlineTrunks.Count > 0
                        ? SnapUp(areaBottom + reservedBackboneH + 8.0, grid)
                        : areaBottom;
                    var effectiveSwitch = CloneSwitchConfig(cab.SwitchConfig,
                        new PointD(areaLeft, switchBottom), new PointD(areaRight, areaTop), grid, config.CoreMap);
                    AddEthernetSwitchTopology(page, effectiveSwitch);

                    if (inlineTrunks.Count > 0)
                    {
                        double bandTop = switchBottom - 4.0;
                        RenderBackboneBand(page, plant, config, inlineTrunks, areaLeft, areaBottom, areaRight, bandTop,
                            grid, trunkInterruptions, backboneCables, converterFunctions);
                    }

                    if (spillTrunks.Count > 0)
                    {
                        int cursor = 0;
                        int contIdx = 1;
                        while (cursor < spillTrunks.Count)
                        {
                            int contPageNum = nextPage;
                            string contKey = loc + "/" + contPageNum.ToString(CultureInfo.InvariantCulture);
                            while (!usedPages.Add(contKey))
                            {
                                contPageNum++;
                                contKey = loc + "/" + contPageNum.ToString(CultureInfo.InvariantCulture);
                            }
                            nextPage = contPageNum + 1;

                            var batch = new List<TrunkEndpointBinding>();
                            double usedH = 12.0;
                            while (cursor < spillTrunks.Count)
                            {
                                double rowH = ComputeTrunkRowHeight(spillTrunks[cursor]);
                                if (batch.Count > 0 && usedH + rowH > totalAreaH) break;
                                batch.Add(spillTrunks[cursor]);
                                usedH += rowH;
                                cursor++;
                            }

                            var contPage = CreatePage(project, plant, loc,
                                contPageNum.ToString(CultureInfo.InvariantCulture),
                                title + " - 跨柜主干 (" + contIdx.ToString(CultureInfo.InvariantCulture) + ")",
                                DocumentType.Circuit, config.Frame);
                            pages.Add(contPage);
                            RenderBackboneBand(contPage, plant, config, batch, areaLeft, areaBottom, areaRight, areaTop,
                                grid, trunkInterruptions, backboneCables, converterFunctions);
                            contIdx++;
                        }
                    }
                }

                return new MultiCabinetNetworkResult
                {
                    Pages = pages.ToArray(),
                    TrunkInterruptions = trunkInterruptions.ToArray(),
                    BackboneCables = backboneCables.ToArray(),
                    ConverterFunctions = converterFunctions.ToArray()
                };
            }

            private static double ComputeTrunkRowHeight(TrunkEndpointBinding binding)
            {
                if (binding.Converter == null) return 24.0;
                bool hasPower = !String.IsNullOrWhiteSpace(binding.Converter.SupplyNet) ||
                    !String.IsNullOrWhiteSpace(binding.Converter.ZeroNet) ||
                    !String.IsNullOrWhiteSpace(binding.Converter.EarthNet);
                return hasPower ? 36.0 : 28.0;
            }

            private static void RenderBackboneBand(Page page, string plant, MultiCabinetNetworkConfig config,
                List<TrunkEndpointBinding> bindings, double areaLeft, double bandBottom, double areaRight, double bandTop,
                double grid, List<InterruptionPoint> trunkInterruptions, List<Cable> backboneCables,
                List<Function> converterFunctions)
            {
                if (areaRight - areaLeft < 140.0)
                    throw new ArgumentException("Working area width must be at least 140 mm for cross-cabinet backbone lanes.", "config");

                // Zone divider & header
                DrawLine(page, new PointD(areaLeft, bandTop), new PointD(areaRight, bandTop), ColorDarkCyan, 0.22);
                DrawLabel(page, "跨柜主干与光纤互联区", new PointD(areaLeft + 2.0, bandTop - 1.5), 1.6,
                    G.TextBase.JustificationType.TopLeft, ColorDarkCyan);

                double currentTop = bandTop - 8.0;
                for (int i = 0; i < bindings.Count; i++)
                {
                    var binding = bindings[i];
                    double rowH = ComputeTrunkRowHeight(binding);
                    double rowBottom = Math.Max(bandBottom, currentTop - rowH);
                    bool hasConverterPower = binding.Converter != null &&
                        (!String.IsNullOrWhiteSpace(binding.Converter.SupplyNet) ||
                         !String.IsNullOrWhiteSpace(binding.Converter.ZeroNet) ||
                         !String.IsNullOrWhiteSpace(binding.Converter.EarthNet));
                    double minLaneY = SnapUp(bandBottom + (hasConverterPower ? 20.0 : 12.0), grid);
                    double laneY = Snap(rowBottom + (binding.Converter != null ? Math.Min(rowH * 0.62, rowH - 10.0) : rowH * 0.52), grid);
                    if (laneY > currentTop - 8.0) laneY = SnapDown(currentTop - 8.0, grid);
                    if (laneY < minLaneY) laneY = minLaneY;

                    RenderSingleTrunkLane(page, plant, config, binding, areaLeft, areaRight, laneY, grid,
                        trunkInterruptions, backboneCables, converterFunctions);

                    currentTop = rowBottom;
                }
            }

            private static void RenderSingleTrunkLane(Page page, string plant, MultiCabinetNetworkConfig config,
                TrunkEndpointBinding binding, double areaLeft, double areaRight, double laneY, double grid,
                List<InterruptionPoint> trunkInterruptions, List<Cable> backboneCables,
                List<Function> converterFunctions)
            {
                var trunk = binding.Trunk;
                string fullCableTag = QualifyTag(plant, trunk.SourceCabinet, trunk.CableTag);
                string coreId = DefaultTrunkCoreId(trunk.Medium);
                int wireCount = trunk.CableWireCount > 0 ? trunk.CableWireCount : DefaultTrunkWireCount(trunk.Medium);
                var coreMap = trunk.CoreMap ?? config.CoreMap;
                string mediumNote = MediumDisplayLabel(trunk.Medium);
                string lengthText = String.IsNullOrWhiteSpace(trunk.CableLength) ? "" : (" / " + trunk.CableLength.Trim() + " m");
                string cableDesc = String.IsNullOrWhiteSpace(trunk.CableDescription)
                    ? mediumNote + " · " + trunk.CableType.Trim() + lengthText
                    : trunk.CableDescription.Trim() + " · " + trunk.CableType.Trim() + lengthText;

                double spanW = areaRight - areaLeft;
                double swCardW = spanW >= 240.0 ? 48.0 : 36.0;
                double jumperSpan = spanW >= 240.0 ? 32.0 : 16.0;
                double convW = spanW >= 240.0 ? 80.0 : 56.0;

                if (binding.IsSource)
                {
                    double swCardLeft = SnapUp(areaLeft + 4.0, grid);
                    double swPortX = SnapUp(swCardLeft + swCardW, grid);
                    double ipX = SnapDown(areaRight - 20.0, grid);

                    // Switch trunk port reference frame + native NWB1CPPO with 20301 cross-reference
                    EplanApiToolkit.DashedRectC(page, new PointD(swCardLeft, laneY - 6.0),
                        new PointD(swPortX, laneY + 6.0), ColorDarkCyan, 0.18, 2.4, 1.4);
                    DrawLabel(page, ShortVisibleTag(binding.SwitchTag) + " : " + binding.Port,
                        new PointD(swCardLeft + 2.5, laneY + 2.0), 1.4,
                        G.TextBase.JustificationType.BottomLeft, ColorBlack);
                    DrawLabel(page, "主干出口 → +" + binding.PeerCabinet,
                        new PointD(swCardLeft + 2.5, laneY - 1.5), 1.25,
                        G.TextBase.JustificationType.TopLeft, ColorDarkCyan);
                    PlaceNetworkPortWithCrossRef(page, binding.SwitchTag, binding.Port,
                        PinBase.Directions.Right, new PointD(swPortX, laneY));

                    double cableFromX = swPortX;
                    if (binding.Converter != null)
                    {
                        double convLeft = SnapUp(swPortX + jumperSpan, grid);
                        double convRight = SnapUp(convLeft + convW, grid);
                        var convBox = PlaceFiberConverterBox(page, plant, binding.Cabinet, binding.Converter,
                            convLeft, convRight, laneY, true, grid);
                        converterFunctions.Add(convBox);
                        DrawLabel(page, "铜缆跳线", new PointD((swPortX + convLeft) / 2.0, laneY + 2.0), 1.25,
                            G.TextBase.JustificationType.BottomCenter, ColorGray);
                        cableFromX = convRight;
                    }

                    double crossX = Snap((cableFromX + ipX) / 2.0, grid);
                    var mainCable = PlaceTrunkCable(page, fullCableTag, crossX, laneY, true,
                        trunk.CableType.Trim(), trunk.CableLength, wireCount, cableDesc,
                        trunk.CablePartNumber, trunk.CableArticleVariant, coreId, coreMap);
                    backboneCables.Add(mainCable);

                    var ip = AddInterruptionRight(page, trunk.TrunkNetName.Trim(), new PointD(ipX, laneY), false);
                    trunkInterruptions.Add(ip);
                    DrawLabel(page, "→ +" + binding.PeerCabinet + " " + ShortVisibleTag(binding.PeerSwitchTag) + ":" + binding.PeerPort,
                        new PointD(ipX - 2.0, laneY - 6.0), 1.25,
                        G.TextBase.JustificationType.TopRight, ColorDarkCyan);
                }
                else
                {
                    double ipX = SnapUp(areaLeft + 20.0, grid);
                    double swCardRight = SnapDown(areaRight - 4.0, grid);
                    double swPortX = SnapDown(swCardRight - swCardW, grid);

                    var ip = AddInterruptionLeft(page, trunk.TrunkNetName.Trim(), new PointD(ipX, laneY), false);
                    trunkInterruptions.Add(ip);
                    DrawLabel(page, "← +" + binding.PeerCabinet + " " + ShortVisibleTag(binding.PeerSwitchTag) + ":" + binding.PeerPort,
                        new PointD(ipX + 2.0, laneY - 6.0), 1.25,
                        G.TextBase.JustificationType.TopLeft, ColorDarkCyan);

                    double cableToX = swPortX;
                    if (binding.Converter != null)
                    {
                        double convRight = SnapDown(swPortX - jumperSpan, grid);
                        double convLeft = SnapDown(convRight - convW, grid);
                        var convBox = PlaceFiberConverterBox(page, plant, binding.Cabinet, binding.Converter,
                            convLeft, convRight, laneY, false, grid);
                        converterFunctions.Add(convBox);
                        DrawLabel(page, "铜缆跳线", new PointD((convRight + swPortX) / 2.0, laneY + 2.0), 1.25,
                            G.TextBase.JustificationType.BottomCenter, ColorGray);
                        cableToX = convLeft;
                    }

                    double crossX = Snap((ipX + cableToX) / 2.0, grid);
                    var auxCable = PlaceTrunkCable(page, fullCableTag, crossX, laneY, false,
                        null, null, 0, null, null, trunk.CableArticleVariant, coreId, coreMap);
                    backboneCables.Add(auxCable);

                    // Target switch trunk port reference frame + native NWB1CPPO with 20301 cross-reference
                    EplanApiToolkit.DashedRectC(page, new PointD(swPortX, laneY - 6.0),
                        new PointD(swCardRight, laneY + 6.0), ColorDarkCyan, 0.18, 2.4, 1.4);
                    DrawLabel(page, ShortVisibleTag(binding.SwitchTag) + " : " + binding.Port,
                        new PointD(swCardRight - 2.5, laneY + 2.0), 1.4,
                        G.TextBase.JustificationType.BottomRight, ColorBlack);
                    DrawLabel(page, "主干入口 ← +" + binding.PeerCabinet,
                        new PointD(swCardRight - 2.5, laneY - 1.5), 1.25,
                        G.TextBase.JustificationType.TopRight, ColorDarkCyan);
                    PlaceNetworkPortWithCrossRef(page, binding.SwitchTag, binding.Port,
                        PinBase.Directions.Left, new PointD(swPortX, laneY));
                }
            }

            private static BoxedDevice PlaceFiberConverterBox(Page page, string plant, string location,
                FiberConverterSpec conv, double left, double right, double laneY, bool copperOnLeft, double grid)
            {
                string fullTag = QualifyTag(plant, location, conv.DeviceTag);
                string desc = String.IsNullOrWhiteSpace(conv.Description) ? "工业光纤收发器" : conv.Description.Trim();
                double boxBottom = laneY - 8.0;
                double boxTop = laneY + 8.0;
                var box = AddDeviceBox(page, fullTag, new PointD(left, boxBottom), new PointD(right, boxTop),
                    desc, null, conv.ArticleVariant);
                box.IsMainFunction = true;
                box.VisibleName = ShortVisibleTag(fullTag);
                if (box.Name != fullTag) box.Name = fullTag;
                if (!String.IsNullOrWhiteSpace(conv.PartNumber))
                    AttachArticleSafe(box, conv.PartNumber, conv.ArticleVariant);

                box.SwitchLocalPropertyPlacements(true);
                foreach (var old in box.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();

                double centerX = (left + right) / 2.0;
                EplanApiToolkit.AppendProperty(box, Property(20010),
                    new PointD(left + 3.0 - box.Location.X, boxTop - 2.0 - box.Location.Y),
                    1.45, G.TextBase.JustificationType.TopLeft);
                EplanApiToolkit.AppendProperty(box, Properties.Function.FUNC_TEXT,
                    new PointD(right - 3.0 - box.Location.X, boxTop - 2.0 - box.Location.Y),
                    1.35, G.TextBase.JustificationType.TopRight);
                if (!String.IsNullOrWhiteSpace(conv.PartNumber))
                {
                    ShowArticlePartNr(box,
                        new PointD(centerX - box.Location.X, boxBottom + 2.0 - box.Location.Y),
                        1.3, G.TextBase.JustificationType.BottomCenter);
                }
                if (!String.IsNullOrWhiteSpace(conv.SideLabel))
                {
                    DrawLabel(page, conv.SideLabel.Trim(), new PointD(centerX, laneY), 1.35,
                        G.TextBase.JustificationType.MiddleCenter, ColorDarkRed);
                }

                // Copper & fiber NWB1CPPO ports on left/right edges with 20301 cross-references
                string leftPin = copperOnLeft ? conv.CopperPort.Trim() : conv.FiberPort.Trim();
                string rightPin = copperOnLeft ? conv.FiberPort.Trim() : conv.CopperPort.Trim();
                PlaceNetworkPortWithCrossRef(page, fullTag, leftPin, PinBase.Directions.Left, new PointD(left, laneY));
                PlaceNetworkPortWithCrossRef(page, fullTag, rightPin, PinBase.Directions.Right, new PointD(right, laneY));

                // Optional power feeds (SupplyNet / ZeroNet / EarthNet) on bottom edge
                var feeds = new List<Tuple<string, string>>();
                if (!String.IsNullOrWhiteSpace(conv.SupplyNet)) feeds.Add(Tuple.Create("+24V", conv.SupplyNet.Trim()));
                if (!String.IsNullOrWhiteSpace(conv.ZeroNet)) feeds.Add(Tuple.Create("0V", conv.ZeroNet.Trim()));
                if (!String.IsNullOrWhiteSpace(conv.EarthNet)) feeds.Add(Tuple.Create("PE", conv.EarthNet.Trim()));
                for (int i = 0; i < feeds.Count; i++)
                {
                    double frac = (i + 1.0) / (feeds.Count + 1.0);
                    double px = Snap(left + (right - left) * frac, grid);
                    if (px <= left + 4.0) px = SnapUp(left + 4.0, grid);
                    if (px >= right - 4.0) px = SnapDown(right - 4.0, grid);
                    PlaceAuxiliaryPin(page, fullTag, "DCP", PinBase.Directions.Down, feeds[i].Item1, new PointD(px, boxBottom));
                    AddInterruptionDown(page, feeds[i].Item2, new PointD(px, SnapDown(boxBottom - 8.0, grid)), false);
                }

                return box;
            }

            private static Cable PlaceTrunkCable(Page page, string fullCableTag, double crossX, double laneY,
                bool isMain, string cableType, string cableLength, int wireCount, string cableDesc,
                string partNumber, string articleVariant, string coreId, EplanApiToolkit.CableCoreMap coreMap)
            {
                const double cabdlHalf = 2.4;
                var spec = new CableCrossingSpec
                {
                    FullTag = fullCableTag,
                    Start = new PointD(crossX, laneY - cabdlHalf),
                    End = new PointD(crossX, laneY + cabdlHalf),
                    IsMain = isMain,
                    CableType = cableType,
                    Length = cableLength,
                    WireCount = wireCount,
                    Description = cableDesc,
                    PartNumber = isMain ? partNumber : null,
                    ArticleVariant = String.IsNullOrWhiteSpace(articleVariant) ? "1" : articleVariant.Trim(),
                    CoreMap = coreMap,
                    Crossings = new List<CableCoreCrossing>
                    {
                        new CableCoreCrossing(new PointD(crossX, laneY), coreId)
                    }
                };
                var cable = AddCableWithCores(page, spec);
                cable.VisibleName = ShortVisibleTag(fullCableTag);
                if (cable.Name != fullCableTag) cable.Name = fullCableTag;
                cable.SwitchLocalPropertyPlacements(true);
                foreach (var old in cable.PropertyPlacements.ToArray())
                    if (old.IsValid) old.Remove();

                EplanApiToolkit.AppendProperty(cable, Property(20010),
                    new PointD(0.0, 5.2), 1.45, G.TextBase.JustificationType.BottomCenter);
                if (isMain)
                {
                    EplanApiToolkit.AppendProperty(cable, Properties.Function.FUNC_TEXT,
                        new PointD(0.0, 2.8), 1.3, G.TextBase.JustificationType.BottomCenter);
                    if (!String.IsNullOrWhiteSpace(partNumber))
                    {
                        ShowArticlePartNr(cable, new PointD(0.0, -5.0), 1.3,
                            G.TextBase.JustificationType.TopCenter);
                    }
                }
                else
                {
                    EplanApiToolkit.AppendProperty(cable, Property(20301),
                        new PointD(0.0, -4.6), 1.3, G.TextBase.JustificationType.TopCenter);
                }
                return cable;
            }

            // =========================================================================
            // 3. Mechanical Layout (/1) + Equipment & Cable Routing Overview (/2)
            // =========================================================================

            private static string NormalizeBlockCategory(string category)
            {
                string raw = TrimOrEmpty(category);
                if (String.Equals(raw, "Cabinet", StringComparison.OrdinalIgnoreCase)) return "Cabinet";
                if (String.Equals(raw, "FieldBox", StringComparison.OrdinalIgnoreCase)) return "FieldBox";
                if (String.Equals(raw, "Machine", StringComparison.OrdinalIgnoreCase)) return "Machine";
                if (String.Equals(raw, "ExternalVendor", StringComparison.OrdinalIgnoreCase)) return "ExternalVendor";
                throw new ArgumentException("OverviewBlockSpec.Category must be Cabinet, FieldBox, Machine, or ExternalVendor (got '" +
                    raw + "').", "config");
            }

            private static string NormalizeRouteKind(string kind)
            {
                string raw = TrimOrEmpty(kind);
                if (String.Equals(raw, "Power", StringComparison.OrdinalIgnoreCase)) return "Power";
                if (String.Equals(raw, "Control", StringComparison.OrdinalIgnoreCase)) return "Control";
                if (String.Equals(raw, "Network", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(raw, "Fiber", StringComparison.OrdinalIgnoreCase)) return "Network";
                throw new ArgumentException("RoutingSegmentSpec.Kind must be Power, Control, Network, or Fiber (got '" + raw + "').", "config");
            }

            private static bool IsUnsetArea(PointD bl, PointD tr)
            {
                return Math.Abs(bl.X) < Tolerance && Math.Abs(bl.Y) < Tolerance &&
                    Math.Abs(tr.X) < Tolerance && Math.Abs(tr.Y) < Tolerance;
            }

            private static void ResolveOverviewDrawingBounds(Page page, PointD configBl, PointD configTr,
                out PointD resolvedBl, out PointD resolvedTr)
            {
                if (!IsUnsetArea(configBl, configTr))
                {
                    resolvedBl = configBl;
                    resolvedTr = configTr;
                    return;
                }
                double[] bounds = null;
                try { bounds = EplanProjectCli.VerifiedDrawingBounds(page); }
                catch (BaseException) { bounds = null; }
                catch (InvalidOperationException) { bounds = null; }

                if (bounds != null && bounds.Length == 4 &&
                    IsFinite(bounds[0]) && IsFinite(bounds[1]) && IsFinite(bounds[2]) && IsFinite(bounds[3]) &&
                    bounds[2] > bounds[0] + 40.0 && bounds[3] > bounds[1] + 40.0)
                {
                    resolvedBl = new PointD(bounds[0], bounds[1]);
                    resolvedTr = new PointD(bounds[2], bounds[3]);
                }
                else
                {
                    resolvedBl = new PointD(16.0, 40.0);
                    resolvedTr = new PointD(404.0, 280.0);
                }
            }

            private static bool IsPageCounterOccupied(Project project, string plant, string location, string counter)
            {
                if (project == null || project.Pages == null) return false;
                string expectedName = "=" + plant + "+" + location + "/" + counter;
                string counterSuffix = "/" + counter;
                foreach (var p in project.Pages)
                {
                    if (p == null || !p.IsValid) continue;
                    string name = p.Name ?? "";
                    if (String.Equals(name, expectedName, StringComparison.OrdinalIgnoreCase))
                        return true;
                    if (p.PageType == DocumentType.TitlePage &&
                        name.EndsWith(counterSuffix, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }

            private static string ResolveOverviewPageCounter(
                Project project,
                string plant,
                string location,
                string explicitCounter,
                int defaultStartNumber,
                HashSet<string> reservedCounters)
            {
                if (!String.IsNullOrWhiteSpace(explicitCounter))
                {
                    string chosen = explicitCounter.Trim();
                    reservedCounters.Add(chosen);
                    return chosen;
                }
                int candidate = Math.Max(1, defaultStartNumber);
                while (candidate < 900)
                {
                    string text = candidate.ToString(CultureInfo.InvariantCulture);
                    if (!reservedCounters.Contains(text) && !IsPageCounterOccupied(project, plant, location, text))
                    {
                        reservedCounters.Add(text);
                        return text;
                    }
                    candidate++;
                }
                string fallback = defaultStartNumber.ToString(CultureInfo.InvariantCulture);
                reservedCounters.Add(fallback);
                return fallback;
            }

            public static OverviewAndRoutingResult BuildOverviewAndRoutingPages(Project project, OverviewAndRoutingConfig config)
            {
                bool autoArea = IsUnsetArea(config.BottomLeft, config.TopRight);
                if (!autoArea)
                    RequireArea(config.BottomLeft, config.TopRight);
                if (!IsFinite(config.GridMm) || config.GridMm <= 0)
                    throw new ArgumentOutOfRangeException("config", "GridMm must be finite and positive.");
                string plant = CleanStructure(RequireText(config.Plant, "config",
                    "OverviewAndRoutingConfig requires a non-empty Plant."));
                string location = CleanStructure(RequireText(config.Location, "config",
                    "OverviewAndRoutingConfig requires a non-empty Location."));

                bool buildMechanical = !String.IsNullOrWhiteSpace(config.MechanicalDxfPath);
                bool buildRouting = (config.Blocks != null && config.Blocks.Length > 0) ||
                    (config.Routes != null && config.Routes.Length > 0);
                if (!buildMechanical && !buildRouting)
                    throw new ArgumentException("Supply MechanicalDxfPath for /1 and/or Blocks for /2.", "config");

                // Validate inputs upfront before creating pages so errors fail atomically.
                IList<EplanApiToolkit.DxfEntity> dxfEntities = null;
                double dxfScale = 0.0;
                PointD dxfOrigin = new PointD(0.0, 0.0);
                if (buildMechanical)
                {
                    dxfEntities = ReadValidatedDxf(config.MechanicalDxfPath);
                    if (!autoArea)
                        ComputeDxfFit(config.BottomLeft, config.TopRight, dxfEntities, out dxfOrigin, out dxfScale);
                }

                List<BlockLayout> validatedBlocks = null;
                Dictionary<string, BlockLayout> blockById = null;
                List<Tuple<RoutingSegmentSpec, string>> validatedRoutes = null;
                if (buildRouting && !autoArea)
                {
                    ValidateRoutingSpecs(config, config.BottomLeft, config.TopRight, out validatedBlocks, out blockById, out validatedRoutes);
                }

                var result = new OverviewAndRoutingResult();
                var reservedCounters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // Render mechanical DXF overview (default /1, auto-advancing if /1 is occupied e.g. by TitlePage)
                if (buildMechanical)
                {
                    string mechCounter = ResolveOverviewPageCounter(
                        project, plant, location, config.MechanicalPageCounter, 1, reservedCounters);
                    string mechTitle = String.IsNullOrWhiteSpace(config.MechanicalTitle)
                        ? "设备机械布置总图" : config.MechanicalTitle.Trim();
                    var mechPage = CreatePage(project, plant, location, mechCounter, mechTitle,
                        DocumentType.Graphics, config.Frame);
                    PointD mechBl, mechTr;
                    ResolveOverviewDrawingBounds(mechPage, config.BottomLeft, config.TopRight, out mechBl, out mechTr);
                    if (autoArea)
                        ComputeDxfFit(mechBl, mechTr, dxfEntities, out dxfOrigin, out dxfScale);

                    var rendered = EplanApiToolkit.RenderDxfGeometry(mechPage, dxfEntities, dxfOrigin, dxfScale);
                    foreach (var placement in rendered)
                    {
                        var bb = placement.GetBoundingBox();
                        if (bb == null) continue;
                        for (int i = 0; i < bb.Length; i++)
                        {
                            if (bb[i].X < mechBl.X - 1.0 || bb[i].X > mechTr.X + 1.0 ||
                                bb[i].Y < mechBl.Y - 1.0 || bb[i].Y > mechTr.Y + 1.0)
                                throw new InvalidOperationException("Rendered DXF entity exceeds the working frame bounds.");
                        }
                    }

                    string scaleCaption = String.IsNullOrWhiteSpace(config.MechanicalScaleNote)
                        ? (dxfScale <= 1.0 + Tolerance
                            ? "比例约 1:" + Math.Round(1.0 / dxfScale, 1).ToString("0.#", CultureInfo.InvariantCulture)
                            : "缩放系数: " + dxfScale.ToString("0.###", CultureInfo.InvariantCulture))
                        : config.MechanicalScaleNote.Trim();
                    if (!String.IsNullOrWhiteSpace(config.DxfEvidence))
                        scaleCaption += "   |   依据: " + config.DxfEvidence.Trim();
                    DrawLabel(mechPage, scaleCaption,
                        new PointD(mechBl.X + 2.0, mechBl.Y + 2.0),
                        1.5, G.TextBase.JustificationType.BottomLeft, ColorGray);

                    result.MechanicalPage = mechPage;
                    result.FittedDxfScale = dxfScale;
                }

                // Render simplified equipment & orthogonal cable routing overview (default /2 or next free counter)
                if (buildRouting)
                {
                    string routeCounter = ResolveOverviewPageCounter(
                        project, plant, location, config.RoutingPageCounter, 2, reservedCounters);
                    string routeTitle = String.IsNullOrWhiteSpace(config.RoutingTitle)
                        ? "设备分布与动力弱电走线总览" : config.RoutingTitle.Trim();
                    var routingPage = CreatePage(project, plant, location, routeCounter, routeTitle,
                        DocumentType.Graphics, config.Frame);

                    PointD routeBl, routeTr;
                    ResolveOverviewDrawingBounds(routingPage, config.BottomLeft, config.TopRight, out routeBl, out routeTr);
                    if (autoArea)
                    {
                        try
                        {
                            ValidateRoutingSpecs(config, routeBl, routeTr, out validatedBlocks, out blockById, out validatedRoutes);
                        }
                        catch (ArgumentException)
                        {
                            if (routingPage != null && routingPage.IsValid) routingPage.Remove();
                            throw;
                        }
                    }

                    RectBox outerFrame = ComputeOverviewOuterFrame(routeBl, routeTr, validatedBlocks);
                    DrawRect(routingPage, new PointD(outerFrame.Left, outerFrame.Bottom),
                        new PointD(outerFrame.Right, outerFrame.Top), ColorBlack, 0.25);

                    var legendRows = BuildLegendRows(validatedBlocks, validatedRoutes);
                    RectBox legendBox = config.IncludeLegend
                        ? ChooseLegendBox(new PointD(outerFrame.Left, outerFrame.Bottom),
                            new PointD(outerFrame.Right, outerFrame.Top), validatedBlocks, legendRows.Count)
                        : null;

                    string[] summaryLines = ResolveSummaryNoteLines(config, validatedRoutes);
                    RectBox summaryBox = (summaryLines != null && summaryLines.Length > 0)
                        ? ChooseSummaryBox(outerFrame, validatedBlocks, legendBox, summaryLines.Length)
                        : null;

                    // Optional gray production-zone frames and ZoneTitle banner
                    List<RectBox> zoneHeaderBands;
                    List<RectBox> zoneLabelBoxes;
                    DrawProductionZoneFrames(
                        routingPage,
                        outerFrame,
                        config.ZoneTitle,
                        validatedBlocks,
                        legendBox,
                        summaryBox,
                        out zoneHeaderBands,
                        out zoneLabelBoxes);

                    // Draw blocks first
                    for (int i = 0; i < validatedBlocks.Count; i++)
                        DrawOverviewBlock(routingPage, validatedBlocks[i]);

                    // Track occupied label boxes across ALL routes to guarantee zero route label collisions.
                    var occupiedLabelBoxes = new List<RectBox>();
                    if (legendBox != null) occupiedLabelBoxes.Add(legendBox);
                    if (summaryBox != null) occupiedLabelBoxes.Add(summaryBox);
                    for (int i = 0; i < zoneLabelBoxes.Count; i++)
                        occupiedLabelBoxes.Add(zoneLabelBoxes[i]);

                    // Compute & render orthogonal routes
                    var routeGridState = new Dictionary<long, int>();
                    var renderedCount = 0;
                    var blockPowerExitCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    var blockControlExitCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                    for (int i = 0; i < validatedRoutes.Count; i++)
                    {
                        var route = validatedRoutes[i].Item1;
                        string kind = validatedRoutes[i].Item2;
                        var fromBlock = blockById[route.FromBlockId.Trim()];
                        var toBlock = blockById[route.ToBlockId.Trim()];
                        bool isPower = kind == "Power";
                        var exitCounter = isPower ? blockPowerExitCount : blockControlExitCount;
                        int fromRank;
                        exitCounter.TryGetValue(fromBlock.Spec.Id.Trim(), out fromRank);
                        exitCounter[fromBlock.Spec.Id.Trim()] = fromRank + 1;
                        int toRank;
                        exitCounter.TryGetValue(toBlock.Spec.Id.Trim(), out toRank);
                        exitCounter[toBlock.Spec.Id.Trim()] = toRank + 1;

                        PointD[] path = (route.Waypoints != null && route.Waypoints.Length > 0)
                            ? BuildExplicitOrthogonalRoute(fromBlock, toBlock, route.Waypoints, routeBl, routeTr)
                            : AutoRouteOrthogonal(fromBlock, toBlock, validatedBlocks, legendBox, summaryBox,
                                zoneHeaderBands, zoneLabelBoxes,
                                routeBl, routeTr, config.GridMm, isPower, fromRank, toRank, routeGridState);

                        RenderRoutingPath(
                            routingPage, path, kind, route.CableTag, route.Label, outerFrame, occupiedLabelBoxes);
                        renderedCount++;
                    }

                    // Render bottom-middle bordered routing legend & cable-length summary box
                    if (summaryBox != null && summaryLines != null && summaryLines.Length > 0)
                    {
                        RenderSummaryNoteBox(routingPage, summaryBox, summaryLines);
                    }

                    // Render bottom-right "符号｜名称" legend table
                    if (config.IncludeLegend && legendBox != null)
                    {
                        RenderLegendTable(routingPage, legendBox, legendRows);
                        result.LegendItems = legendRows.Select(r => r.Label).ToArray();
                    }

                    result.RoutingPage = routingPage;
                    result.RenderedRouteCount = renderedCount;
                }

                return result;
            }

            private static IList<EplanApiToolkit.DxfEntity> ReadValidatedDxf(string path)
            {
                string trimmed = path.Trim();
                if (!String.Equals(Path.GetExtension(trimmed), ".dxf", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("MechanicalDxfPath must point to an ASCII .dxf file.", "config");
                if (!File.Exists(trimmed))
                    throw new FileNotFoundException("Mechanical DXF file was not found.", trimmed);
                using (var reader = new StreamReader(trimmed))
                {
                    var entities = EplanApiToolkit.ReadDxfGeometry(reader);
                    if (entities == null || entities.Count == 0)
                        throw new ArgumentException("The mechanical DXF contains no supported geometry.", "config");
                    return entities;
                }
            }

            private static void ComputeDxfFit(PointD areaBl, PointD areaTr, IList<EplanApiToolkit.DxfEntity> entities,
                out PointD origin, out double scale)
            {
                double minX = Double.MaxValue, minY = Double.MaxValue;
                double maxX = Double.MinValue, maxY = Double.MinValue;
                for (int i = 0; i < entities.Count; i++)
                {
                    var e = entities[i];
                    if (e == null || e.Points == null) continue;
                    double pad = e.Radius > 0 ? e.Radius : Math.Max(0.0, e.TextHeight);
                    for (int k = 0; k < e.Points.Length; k++)
                    {
                        PointD p = e.Points[k];
                        if (p.X - pad < minX) minX = p.X - pad;
                        if (p.X + pad > maxX) maxX = p.X + pad;
                        if (p.Y - pad < minY) minY = p.Y - pad;
                        if (p.Y + pad > maxY) maxY = p.Y + pad;
                    }
                }
                if (minX > maxX || minY > maxY || (Near(minX, maxX) && Near(minY, maxY)))
                    throw new ArgumentException("The mechanical DXF has no measurable extent.", "config");

                double fitLeft = areaBl.X + 4.0;
                double fitBottom = areaBl.Y + 10.0;
                double fitRight = areaTr.X - 4.0;
                double fitTop = areaTr.Y - 4.0;
                double dxfW = Math.Max(maxX - minX, 0.001);
                double dxfH = Math.Max(maxY - minY, 0.001);
                double rawScale = Math.Min((fitRight - fitLeft) * 0.88 / dxfW, (fitTop - fitBottom) * 0.88 / dxfH);
                double maxExtent = Math.Max(maxX - minX, maxY - minY);
                scale = maxExtent >= 50.0 ? Math.Min(1.0, rawScale) : rawScale;
                if (!IsFinite(scale) || scale <= 0)
                    throw new ArgumentException("Unable to compute a positive DXF fit scale.", "config");

                origin = new PointD(
                    (fitLeft + fitRight - (minX + maxX) * scale) / 2.0,
                    (fitBottom + fitTop - (minY + maxY) * scale) / 2.0);
            }

            private static void ValidateRoutingSpecs(OverviewAndRoutingConfig config, PointD areaBl, PointD areaTr,
                out List<BlockLayout> layouts, out Dictionary<string, BlockLayout> byId,
                out List<Tuple<RoutingSegmentSpec, string>> routes)
            {
                if (config.Blocks == null || config.Blocks.Length == 0)
                    throw new ArgumentException("OverviewAndRoutingConfig requires at least one OverviewBlockSpec when building /2.", "config");

                layouts = new List<BlockLayout>();
                byId = new Dictionary<string, BlockLayout>(StringComparer.OrdinalIgnoreCase);
                double areaLeft = areaBl.X, areaBottom = areaBl.Y;
                double areaRight = areaTr.X, areaTop = areaTr.Y;

                for (int i = 0; i < config.Blocks.Length; i++)
                {
                    var block = config.Blocks[i];
                    if (block == null)
                        throw new ArgumentException("OverviewBlockSpec at index " + i + " is null.", "config");
                    string id = RequireText(block.Id, "config", "Each OverviewBlockSpec requires a non-empty Id.");
                    RequireText(block.Label, "config", "OverviewBlockSpec '" + id + "' requires a non-empty Label.");
                    string cat = NormalizeBlockCategory(block.Category);
                    if (!IsFinite(block.GridX) || !IsFinite(block.GridY) ||
                        !IsFinite(block.WidthMm) || !IsFinite(block.HeightMm) ||
                        block.WidthMm <= 0 || block.HeightMm <= 0)
                        throw new ArgumentException("OverviewBlockSpec '" + id + "' requires finite coordinates and positive WidthMm/HeightMm.", "config");

                    var bounds = new RectBox(block.GridX, block.GridY, block.GridX + block.WidthMm, block.GridY + block.HeightMm);
                    if (bounds.Left < areaLeft - Tolerance || bounds.Right > areaRight + Tolerance ||
                        bounds.Bottom < areaBottom - Tolerance || bounds.Top > areaTop + Tolerance)
                        throw new ArgumentException("OverviewBlockSpec '" + id + "' exceeds the working frame area.", "config");

                    var item = new BlockLayout
                    {
                        Spec = block,
                        NormalizedCategory = cat,
                        Bounds = bounds,
                        IsDashed = block.DashedBoundary || cat == "ExternalVendor"
                    };
                    if (byId.ContainsKey(id))
                        throw new ArgumentException("Duplicate OverviewBlockSpec Id: " + id, "config");
                    byId[id] = item;
                    layouts.Add(item);
                }

                // Check overlapping non-enclosing blocks (allow ExternalVendor scope frames to enclose equipment).
                for (int i = 0; i < layouts.Count; i++)
                {
                    for (int j = i + 1; j < layouts.Count; j++)
                    {
                        var a = layouts[i];
                        var b = layouts[j];
                        if (!a.Bounds.Overlaps(b.Bounds, -Tolerance)) continue;
                        bool vendorEnclosure = (a.NormalizedCategory == "ExternalVendor" && a.Bounds.Encloses(b.Bounds)) ||
                            (b.NormalizedCategory == "ExternalVendor" && b.Bounds.Encloses(a.Bounds));
                        if (!vendorEnclosure)
                            throw new ArgumentException("Overview blocks '" + a.Spec.Id + "' and '" + b.Spec.Id + "' overlap.", "config");
                    }
                }

                routes = new List<Tuple<RoutingSegmentSpec, string>>();
                if (config.Routes != null)
                {
                    for (int i = 0; i < config.Routes.Length; i++)
                    {
                        var route = config.Routes[i];
                        if (route == null)
                            throw new ArgumentException("RoutingSegmentSpec at index " + i + " is null.", "config");
                        string fromId = RequireText(route.FromBlockId, "config", "RoutingSegmentSpec requires FromBlockId.");
                        string toId = RequireText(route.ToBlockId, "config", "RoutingSegmentSpec requires ToBlockId.");
                        if (String.Equals(fromId, toId, StringComparison.OrdinalIgnoreCase))
                            throw new ArgumentException("RoutingSegmentSpec cannot connect block '" + fromId + "' to itself.", "config");
                        if (!byId.ContainsKey(fromId))
                            throw new ArgumentException("RoutingSegmentSpec references unknown FromBlockId: " + fromId, "config");
                        if (!byId.ContainsKey(toId))
                            throw new ArgumentException("RoutingSegmentSpec references unknown ToBlockId: " + toId, "config");
                        string kind = NormalizeRouteKind(route.Kind);
                        if (route.Waypoints != null && route.Waypoints.Length > 0)
                        {
                            for (int k = 0; k < route.Waypoints.Length; k++)
                            {
                                PointD wp = route.Waypoints[k];
                                if (!IsFinitePoint(wp) || wp.X < areaLeft - Tolerance || wp.X > areaRight + Tolerance ||
                                    wp.Y < areaBottom - Tolerance || wp.Y > areaTop + Tolerance)
                                    throw new ArgumentException("Routing waypoint out of working area bounds on route " +
                                        fromId + " -> " + toId + ".", "config");
                                if (k > 0)
                                {
                                    PointD prev = route.Waypoints[k - 1];
                                    bool sameX = Near(prev.X, wp.X);
                                    bool sameY = Near(prev.Y, wp.Y);
                                    if (sameX == sameY)
                                        throw new ArgumentException("Explicit routing waypoints must form non-zero orthogonal segments.", "config");
                                }
                            }
                        }
                        routes.Add(Tuple.Create(route, kind));
                    }
                }
            }

            private static List<LegendRowSpec> BuildLegendRows(List<BlockLayout> blocks,
                List<Tuple<RoutingSegmentSpec, string>> routes)
            {
                var rows = new List<LegendRowSpec>();
                if (blocks.Any(b => b.NormalizedCategory == "Machine"))
                    rows.Add(new LegendRowSpec { SymbolKind = "Machine", Label = "设备 / 工艺单元轮廓", ColorId = ColorBlack });
                if (blocks.Any(b => b.NormalizedCategory == "Cabinet" || b.NormalizedCategory == "FieldBox"))
                    rows.Add(new LegendRowSpec { SymbolKind = "Cabinet", Label = "电控柜 / 现场接线盒", ColorId = ColorDarkCyan });
                if (blocks.Any(b => b.IsDashed))
                    rows.Add(new LegendRowSpec { SymbolKind = "ExternalVendor", Label = "外部配套供货边界", ColorId = ColorGray });
                if (routes.Any(r => r.Item2 == "Power"))
                    rows.Add(new LegendRowSpec { SymbolKind = "Power", Label = "动力电缆走线及节点", ColorId = ColorDarkRed });
                if (routes.Any(r => r.Item2 == "Control"))
                    rows.Add(new LegendRowSpec { SymbolKind = "Control", Label = "弱电 / 控制信号走线", ColorId = ColorDarkCyan });
                if (routes.Any(r => r.Item2 == "Network"))
                    rows.Add(new LegendRowSpec { SymbolKind = "Network", Label = "光纤 / 工业以太网走线", ColorId = ColorBlue });
                if (rows.Count == 0)
                    rows.Add(new LegendRowSpec { SymbolKind = "Cabinet", Label = "设备与电控布置", ColorId = ColorDarkCyan });
                return rows;
            }

            private static RectBox ChooseLegendBox(PointD areaBl, PointD areaTr, List<BlockLayout> blocks, int rowCount)
            {
                const double col1 = 22.0;
                const double col2 = 66.0;
                const double rowH = 6.2;
                double w = col1 + col2;
                double h = (rowCount + 1) * rowH;
                double pad = 2.0;

                // Prefer bottom-right, falling back to top-right, bottom-left, top-left if occupied.
                var candidates = new[]
                {
                    new RectBox(areaTr.X - pad - w, areaBl.Y + pad, areaTr.X - pad, areaBl.Y + pad + h),
                    new RectBox(areaTr.X - pad - w, areaTr.Y - pad - h, areaTr.X - pad, areaTr.Y - pad),
                    new RectBox(areaBl.X + pad, areaBl.Y + pad, areaBl.X + pad + w, areaBl.Y + pad + h),
                    new RectBox(areaBl.X + pad, areaTr.Y - pad - h, areaBl.X + pad + w, areaTr.Y - pad)
                };
                for (int i = 0; i < candidates.Length; i++)
                {
                    var box = candidates[i];
                    if (!blocks.Any(b => b.Bounds.Overlaps(box, 2.0)))
                        return box;
                }
                return candidates[0];
            }

            private static RectBox ComputeOverviewOuterFrame(
                PointD areaBl, PointD areaTr, List<BlockLayout> blocks)
            {
                double left = Math.Max(areaBl.X, 18.0);
                double bottom = Math.Max(areaBl.Y, 42.0);
                double right = Math.Min(areaTr.X, 402.0);
                double top = Math.Min(areaTr.Y, 274.0);
                if (right <= left + 40.0 || top <= bottom + 40.0)
                {
                    left = areaBl.X;
                    bottom = areaBl.Y;
                    right = areaTr.X;
                    top = areaTr.Y;
                }
                for (int i = 0; i < blocks.Count; i++)
                {
                    var bb = blocks[i].Bounds;
                    if (bb.Left - 2.0 < left) left = Math.Max(areaBl.X, bb.Left - 2.0);
                    if (bb.Bottom - 2.0 < bottom) bottom = Math.Max(areaBl.Y, bb.Bottom - 2.0);
                    if (bb.Right + 2.0 > right) right = Math.Min(areaTr.X, bb.Right + 2.0);
                    if (bb.Top + 2.0 > top) top = Math.Min(areaTr.Y, bb.Top + 2.0);
                }
                return new RectBox(left, bottom, right, top);
            }

            private static string[] ResolveSummaryNoteLines(
                OverviewAndRoutingConfig config, List<Tuple<RoutingSegmentSpec, string>> routes)
            {
                if (config.SummaryNotes != null && config.SummaryNotes.Length > 0)
                {
                    return config.SummaryNotes
                        .Where(s => !String.IsNullOrWhiteSpace(s))
                        .Select(s => s.Trim())
                        .ToArray();
                }
                if (!config.IncludeLegend || routes == null || routes.Count == 0)
                    return new string[0];

                var lines = new List<string>();
                int powerCount = routes.Count(r => r.Item2 == "Power");
                int ctrlCount = routes.Count(r => r.Item2 == "Control");
                int netCount = routes.Count(r => r.Item2 == "Network");
                if (powerCount > 0)
                    lines.Add("· 动力主干：" + powerCount.ToString(CultureInfo.InvariantCulture) + " 条（暗红实线 + 双圆路径节点）");
                if (ctrlCount > 0)
                    lines.Add("· 控制信号：" + ctrlCount.ToString(CultureInfo.InvariantCulture) + " 条（深青虚线独立通道）");
                if (netCount > 0)
                    lines.Add("· 光纤/网络：" + netCount.ToString(CultureInfo.InvariantCulture) + " 条（蓝色通信主干）");
                var cableSummaries = routes
                    .Select(r =>
                    {
                        string tag = TrimOrEmpty(r.Item1.CableTag);
                        string lbl = TrimOrEmpty(r.Item1.Label);
                        if (tag.Length > 0 && lbl.Length > 0) return tag + "(" + lbl + ")";
                        return tag.Length > 0 ? tag : lbl;
                    })
                    .Where(s => s.Length > 0)
                    .Take(3)
                    .ToArray();
                if (cableSummaries.Length > 0)
                    lines.Add("· 路径电缆：" + String.Join(" · ", cableSummaries));
                return lines.ToArray();
            }

            private static RectBox ChooseSummaryBox(
                RectBox outerFrame, List<BlockLayout> blocks, RectBox legendBox, int lineCount)
            {
                double h = Math.Max(18.0, 6.0 + lineCount * 4.2 + 2.6);
                double pad = 2.0;
                double rightLimit = legendBox != null && legendBox.Bottom <= outerFrame.Bottom + h + 10.0 && legendBox.Left > outerFrame.CenterX
                    ? legendBox.Left - 4.0
                    : outerFrame.Right - pad;

                // Measure rightmost edge of any block sitting in the bottom-left band so we can tuck cleanly between it and legendBox.
                double bottomBandTop = outerFrame.Bottom + pad + h + 2.0;
                double leftClear = outerFrame.Left + pad;
                for (int i = 0; i < blocks.Count; i++)
                {
                    var bb = blocks[i].Bounds;
                    if (bb.Bottom < bottomBandTop && bb.Right < rightLimit - 40.0 && bb.Right + 4.0 > leftClear)
                        leftClear = bb.Right + 4.0;
                }

                var candidates = new List<RectBox>();
                double slotW = rightLimit - leftClear;
                if (slotW >= 64.0)
                {
                    double w = Math.Min(138.0, slotW);
                    candidates.Add(new RectBox(rightLimit - w, outerFrame.Bottom + pad, rightLimit, outerFrame.Bottom + pad + h));
                }
                double stdW = Math.Min(126.0, outerFrame.Width - 2.0 * pad);
                candidates.Add(new RectBox(outerFrame.CenterX - stdW / 2.0, outerFrame.Bottom + pad,
                    outerFrame.CenterX + stdW / 2.0, outerFrame.Bottom + pad + h));
                candidates.Add(new RectBox(outerFrame.Left + pad, outerFrame.Bottom + pad,
                    outerFrame.Left + pad + stdW, outerFrame.Bottom + pad + h));
                candidates.Add(new RectBox(outerFrame.Left + pad, outerFrame.Top - pad - h,
                    outerFrame.Left + pad + stdW, outerFrame.Top - pad));

                for (int i = 0; i < candidates.Count; i++)
                {
                    var cand = candidates[i];
                    if (cand.Left < outerFrame.Left + 0.5 || cand.Right > outerFrame.Right - 0.5 ||
                        cand.Bottom < outerFrame.Bottom + 0.5 || cand.Top > outerFrame.Top - 0.5)
                        continue;
                    if (legendBox != null && cand.Overlaps(legendBox, 1.5))
                        continue;
                    if (!blocks.Any(b => b.Bounds.Overlaps(cand, 1.5)))
                        return cand;
                }
                return null;
            }

            private static void RenderSummaryNoteBox(Page page, RectBox box, string[] lines)
            {
                DrawRect(page, new PointD(box.Left, box.Bottom), new PointD(box.Right, box.Top), ColorBlack, 0.20);
                double headerY = box.Top - 5.6;
                DrawLine(page, new PointD(box.Left, headerY), new PointD(box.Right, headerY), ColorGray, 0.14);
                DrawLabel(page, "走线图例与敷设汇总", new PointD(box.Left + 2.5, box.Top - 1.6), 1.55,
                    G.TextBase.JustificationType.TopLeft, ColorBlack);

                double cursorY = headerY - 1.8;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (cursorY - 1.4 < box.Bottom + 0.8) break;
                    DrawLabel(page, lines[i], new PointD(box.Left + 2.5, cursorY), 1.35,
                        G.TextBase.JustificationType.TopLeft, ColorBlue);
                    cursorY -= 4.2;
                }
            }

            private static void DrawProductionZoneFrames(
                Page page,
                RectBox outerFrame,
                string zoneTitle,
                List<BlockLayout> blocks,
                RectBox legendBox,
                RectBox summaryBox,
                out List<RectBox> zoneHeaderBands,
                out List<RectBox> zoneLabelBoxes)
            {
                zoneHeaderBands = new List<RectBox>();
                zoneLabelBoxes = new List<RectBox>();
                bool hasZoneTitle = !String.IsNullOrWhiteSpace(zoneTitle);
                double titleReserveTop = hasZoneTitle ? (outerFrame.Top - 11.5) : (outerFrame.Top - 2.0);

                // Draw gray group enclosures for any blocks sharing a non-empty ZoneGroup,
                // strictly reserving the top 10 mm inside each zone frame for its header title.
                var groups = blocks
                    .Where(b => !String.IsNullOrWhiteSpace(b.Spec.ZoneGroup))
                    .GroupBy(b => b.Spec.ZoneGroup.Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                for (int g = 0; g < groups.Length; g++)
                {
                    var members = groups[g].ToArray();
                    double membersMaxTop = members.Max(m => m.Bounds.Top);
                    double minX = Math.Max(outerFrame.Left + 2.0, members.Min(m => m.Bounds.Left) - 4.0);
                    double minY = Math.Max(outerFrame.Bottom + 2.0, members.Min(m => m.Bounds.Bottom) - 4.0);
                    double maxX = Math.Min(outerFrame.Right - 2.0, members.Max(m => m.Bounds.Right) + 4.0);
                    double maxY = Math.Min(titleReserveTop, membersMaxTop + 10.0);
                    if (maxY < membersMaxTop + 4.0)
                        maxY = Math.Min(outerFrame.Top - 2.0, membersMaxTop + 10.0);
                    var zBox = new RectBox(minX, minY, maxX, maxY);
                    if (legendBox != null && zBox.Overlaps(legendBox, 0.5))
                        minY = Math.Max(minY, legendBox.Top + 2.0);
                    if (summaryBox != null && zBox.Overlaps(summaryBox, 0.5))
                        minY = Math.Max(minY, summaryBox.Top + 2.0);
                    if (maxX > minX + 10.0 && maxY > minY + 10.0)
                    {
                        DrawRect(page, new PointD(minX, minY), new PointD(maxX, maxY), ColorGray, 0.16);
                        var labelAnchor = new PointD((minX + maxX) / 2.0, maxY - 1.5);
                        DrawLabel(page, groups[g].Key, labelAnchor, 1.7,
                            G.TextBase.JustificationType.TopCenter, ColorBlue);

                        double headerBottom = Math.Max(membersMaxTop, maxY - 10.0);
                        if (maxY > headerBottom + 0.5)
                            zoneHeaderBands.Add(new RectBox(minX, headerBottom, maxX, maxY));

                        var rawLbl = EstimateLabelBox(groups[g].Key, labelAnchor, 1.7, G.TextBase.JustificationType.TopCenter);
                        zoneLabelBoxes.Add(new RectBox(
                            Math.Max(minX, rawLbl.Left - 2.0),
                            Math.Max(headerBottom, rawLbl.Bottom - 1.5),
                            Math.Min(maxX, rawLbl.Right + 2.0),
                            Math.Min(maxY, rawLbl.Top + 1.5)));
                    }
                }

                // Draw top production-zone header frame when ZoneTitle is provided.
                if (hasZoneTitle)
                {
                    string title = zoneTitle.Trim();
                    var titleBox = new RectBox(
                        outerFrame.Left + 3.0, outerFrame.Top - 9.5, outerFrame.Right - 3.0, outerFrame.Top - 2.0);
                    if (!blocks.Any(b => b.Bounds.Overlaps(titleBox, 0.5)))
                    {
                        DrawRect(page, new PointD(titleBox.Left, titleBox.Bottom),
                            new PointD(titleBox.Right, titleBox.Top), ColorGray, 0.15);
                        zoneHeaderBands.Add(titleBox);
                    }
                    var titleAnchor = new PointD(outerFrame.CenterX, outerFrame.Top - 3.4);
                    DrawLabel(page, title, titleAnchor, 2.1,
                        G.TextBase.JustificationType.TopCenter, ColorBlue);
                    zoneLabelBoxes.Add(titleBox);
                }
            }

            private static void DrawCircle(Page page, PointD center, double radius, short colorId, double width)
            {
                if (radius <= 0.1) return;
                var arc = new G.Arc();
                arc.Create(page);
                arc.SetCircle(center, radius);
                arc.Pen = new G.Pen(colorId, 0, 1.0, width, arc.Pen.LineEndType);
            }

            private static void DrawOverviewBlock(Page page, BlockLayout block)
            {
                var b = block.Bounds;
                var bl = new PointD(b.Left, b.Bottom);
                var tr = new PointD(b.Right, b.Top);
                string shape = TrimOrEmpty(block.Spec.ShapeKind);
                bool hasShape = shape.Length > 0;

                if (hasShape && String.Equals(shape, "Press", StringComparison.OrdinalIgnoreCase))
                {
                    DrawRect(page, bl, tr, ColorBlack, 0.28);
                    double minDim = Math.Min(b.Width, b.Height);
                    DrawCircle(page, new PointD(b.CenterX, b.CenterY), minDim * 0.24, ColorBlack, 0.18);
                    DrawCircle(page, new PointD(b.CenterX, b.CenterY), minDim * 0.08, ColorBlack, 0.16);
                    double lblH = Math.Min(1.9, Math.Max(1.3, b.Height * 0.12));
                    DrawLabel(page, block.Spec.Label.Trim(), new PointD(b.CenterX, b.Top - 1.8),
                        lblH, G.TextBase.JustificationType.TopCenter, ColorBlack);
                    if (!String.IsNullOrWhiteSpace(block.Spec.Note))
                    {
                        DrawLabel(page, block.Spec.Note.Trim(), new PointD(b.CenterX, b.Bottom + 1.8),
                            Math.Max(1.15, lblH - 0.25), G.TextBase.JustificationType.BottomCenter, ColorGray);
                    }
                    return;
                }

                if (hasShape && String.Equals(shape, "Furnace", StringComparison.OrdinalIgnoreCase))
                {
                    DrawRect(page, bl, tr, ColorBlack, 0.28);
                    double sideW = Math.Min(6.0, b.Width * 0.12);
                    if (sideW >= 2.0 && b.Width > 3.0 * sideW)
                    {
                        DrawRect(page, bl, new PointD(b.Left + sideW, b.Top), ColorBlack, 0.18);
                        DrawRect(page, new PointD(b.Right - sideW, b.Bottom), tr, ColorBlack, 0.18);
                    }
                    double innerW = Math.Max(4.0, b.Width - 2.0 * sideW);
                    double r = Math.Min(innerW * 0.16, b.Height * 0.14);
                    double dx = innerW * 0.24;
                    double dy = b.Height * 0.16;
                    DrawCircle(page, new PointD(b.CenterX, b.CenterY + dy), r, ColorBlack, 0.16);
                    DrawCircle(page, new PointD(b.CenterX - dx, b.CenterY - dy), r, ColorBlack, 0.16);
                    DrawCircle(page, new PointD(b.CenterX + dx, b.CenterY - dy), r, ColorBlack, 0.16);
                    double lblH = Math.Min(1.9, Math.Max(1.3, b.Height * 0.12));
                    DrawLabel(page, block.Spec.Label.Trim(), new PointD(b.CenterX, b.Top - 1.6),
                        lblH, G.TextBase.JustificationType.TopCenter, ColorBlack);
                    if (!String.IsNullOrWhiteSpace(block.Spec.Note))
                    {
                        DrawLabel(page, block.Spec.Note.Trim(), new PointD(b.CenterX, b.Bottom + 1.6),
                            Math.Max(1.15, lblH - 0.25), G.TextBase.JustificationType.BottomCenter, ColorGray);
                    }
                    return;
                }

                if (hasShape && String.Equals(shape, "Track", StringComparison.OrdinalIgnoreCase))
                {
                    bool horizontalTrack = b.Width >= b.Height;
                    if (horizontalTrack)
                    {
                        double bandH = Math.Max(1.8, b.Height * 0.22);
                        DrawLine(page, new PointD(b.Left, b.Bottom), new PointD(b.Right, b.Bottom), ColorBlack, 0.22);
                        DrawLine(page, new PointD(b.Left, b.Bottom + bandH), new PointD(b.Right, b.Bottom + bandH), ColorBlack, 0.20);
                        DrawLine(page, new PointD(b.Left, b.Top - bandH), new PointD(b.Right, b.Top - bandH), ColorBlack, 0.20);
                        DrawLine(page, new PointD(b.Left, b.Top), new PointD(b.Right, b.Top), ColorBlack, 0.22);
                        double pitch = Math.Max(4.0, b.Width / 16.0);
                        for (double x = b.Left + pitch * 0.5; x < b.Right - 0.5; x += pitch)
                        {
                            DrawLine(page, new PointD(x, b.Bottom), new PointD(x, b.Bottom + bandH), ColorGray, 0.12);
                            DrawLine(page, new PointD(x, b.Top - bandH), new PointD(x, b.Top), ColorGray, 0.12);
                        }
                    }
                    else
                    {
                        double bandW = Math.Max(1.8, b.Width * 0.22);
                        DrawLine(page, new PointD(b.Left, b.Bottom), new PointD(b.Left, b.Top), ColorBlack, 0.22);
                        DrawLine(page, new PointD(b.Left + bandW, b.Bottom), new PointD(b.Left + bandW, b.Top), ColorBlack, 0.20);
                        DrawLine(page, new PointD(b.Right - bandW, b.Bottom), new PointD(b.Right - bandW, b.Top), ColorBlack, 0.20);
                        DrawLine(page, new PointD(b.Right, b.Bottom), new PointD(b.Right, b.Top), ColorBlack, 0.22);
                        double pitch = Math.Max(4.0, b.Height / 16.0);
                        for (double y = b.Bottom + pitch * 0.5; y < b.Top - 0.5; y += pitch)
                        {
                            DrawLine(page, new PointD(b.Left, y), new PointD(b.Left + bandW, y), ColorGray, 0.12);
                            DrawLine(page, new PointD(b.Right - bandW, y), new PointD(b.Right, y), ColorGray, 0.12);
                        }
                    }
                    DrawLabel(page, block.Spec.Label.Trim(), new PointD(b.CenterX, b.CenterY),
                        1.45, G.TextBase.JustificationType.MiddleCenter, ColorBlue);
                    return;
                }

                if (hasShape && String.Equals(shape, "Zone", StringComparison.OrdinalIgnoreCase))
                {
                    DrawRect(page, bl, tr, ColorGray, 0.16);
                    DrawLabel(page, block.Spec.Label.Trim(), new PointD(b.CenterX, b.Top - 1.8),
                        1.75, G.TextBase.JustificationType.TopCenter, ColorBlue);
                    if (!String.IsNullOrWhiteSpace(block.Spec.Note))
                    {
                        DrawLabel(page, block.Spec.Note.Trim(), new PointD(b.Right - 2.5, b.Top - 1.8),
                            1.35, G.TextBase.JustificationType.TopRight, ColorGray);
                    }
                    return;
                }

                short color;
                double width;
                bool isCabinetShape = hasShape && String.Equals(shape, "Cabinet", StringComparison.OrdinalIgnoreCase);
                bool isEquipmentShape = hasShape && String.Equals(shape, "Equipment", StringComparison.OrdinalIgnoreCase);
                if (isCabinetShape || (!isEquipmentShape && block.NormalizedCategory == "Cabinet"))
                {
                    color = ColorDarkCyan;
                    width = isCabinetShape ? 0.34 : 0.30;
                }
                else if (!isEquipmentShape && block.NormalizedCategory == "FieldBox")
                {
                    color = ColorDarkCyan;
                    width = 0.22;
                }
                else if (!isEquipmentShape && block.NormalizedCategory == "ExternalVendor")
                {
                    color = ColorGray;
                    width = 0.22;
                }
                else
                {
                    color = ColorBlack;
                    width = 0.28;
                }

                if (block.IsDashed && !isCabinetShape && !isEquipmentShape)
                {
                    EplanApiToolkit.DashedRectC(page, bl, tr, color, width, 3.0, 1.8);
                }
                else
                {
                    DrawRect(page, bl, tr, color, width);
                    if ((isCabinetShape || block.NormalizedCategory == "Cabinet") && b.Width >= 14.0 && b.Height >= 14.0)
                    {
                        DrawRect(page, new PointD(b.Left + 1.5, b.Bottom + 1.5),
                            new PointD(b.Right - 1.5, b.Top - 1.5), ColorDarkCyan, 0.14);
                    }
                }

                bool isOuterVendor = !isCabinetShape && !isEquipmentShape && block.NormalizedCategory == "ExternalVendor";
                double labelHeight = Math.Min(2.0, Math.Max(1.35, b.Height * 0.14));
                if (isOuterVendor)
                {
                    DrawLabel(page, block.Spec.Label.Trim(), new PointD(b.Left + 3.0, b.Top - 2.5),
                        labelHeight, G.TextBase.JustificationType.TopLeft, color);
                    string note = String.IsNullOrWhiteSpace(block.Spec.Note) ? "外部配套供货边界" : block.Spec.Note.Trim();
                    DrawLabel(page, note, new PointD(b.Right - 3.0, b.Top - 2.5),
                        Math.Max(1.25, labelHeight - 0.2), G.TextBase.JustificationType.TopRight, ColorGray);
                }
                else
                {
                    bool hasNote = !String.IsNullOrWhiteSpace(block.Spec.Note);
                    double titleY = hasNote ? (b.CenterY + 2.2) : b.CenterY;
                    DrawLabel(page, block.Spec.Label.Trim(), new PointD(b.CenterX, titleY),
                        labelHeight, G.TextBase.JustificationType.MiddleCenter, color);
                    if (hasNote)
                    {
                        DrawLabel(page, block.Spec.Note.Trim(), new PointD(b.CenterX, b.CenterY - 2.6),
                            Math.Max(1.2, labelHeight - 0.3), G.TextBase.JustificationType.MiddleCenter, ColorGray);
                    }
                }
            }

            private static PointD ClosestEdgePointAligned(RectBox box, PointD target)
            {
                if (target.X >= box.Left - Tolerance && target.X <= box.Right + Tolerance)
                {
                    double clampedX = Math.Max(box.Left, Math.Min(box.Right, target.X));
                    return new PointD(clampedX, target.Y >= box.CenterY ? box.Top : box.Bottom);
                }
                if (target.Y >= box.Bottom - Tolerance && target.Y <= box.Top + Tolerance)
                {
                    double clampedY = Math.Max(box.Bottom, Math.Min(box.Top, target.Y));
                    return new PointD(target.X >= box.CenterX ? box.Right : box.Left, clampedY);
                }
                double dx = target.X < box.Left ? (box.Left - target.X) : (target.X - box.Right);
                double dy = target.Y < box.Bottom ? (box.Bottom - target.Y) : (target.Y - box.Top);
                if (dx >= dy)
                    return new PointD(target.X >= box.CenterX ? box.Right : box.Left, box.CenterY);
                return new PointD(box.CenterX, target.Y >= box.CenterY ? box.Top : box.Bottom);
            }

            private static PointD[] BuildExplicitOrthogonalRoute(BlockLayout fromBlock, BlockLayout toBlock,
                PointD[] waypoints, PointD areaBl, PointD areaTr)
            {
                var pts = new List<PointD>();
                PointD startAnchor = ClosestEdgePointAligned(fromBlock.Bounds, waypoints[0]);
                pts.Add(startAnchor);
                if (!Near(startAnchor.X, waypoints[0].X) && !Near(startAnchor.Y, waypoints[0].Y))
                {
                    // Choose elbow exiting perpendicular to the chosen edge
                    bool horizEdge = Near(startAnchor.Y, fromBlock.Bounds.Top) || Near(startAnchor.Y, fromBlock.Bounds.Bottom);
                    pts.Add(horizEdge ? new PointD(startAnchor.X, waypoints[0].Y) : new PointD(waypoints[0].X, startAnchor.Y));
                }
                for (int i = 0; i < waypoints.Length; i++)
                    pts.Add(waypoints[i]);

                PointD lastWp = waypoints[waypoints.Length - 1];
                PointD endAnchor = ClosestEdgePointAligned(toBlock.Bounds, lastWp);
                if (!Near(lastWp.X, endAnchor.X) && !Near(lastWp.Y, endAnchor.Y))
                {
                    bool horizEdge = Near(endAnchor.Y, toBlock.Bounds.Top) || Near(endAnchor.Y, toBlock.Bounds.Bottom);
                    pts.Add(horizEdge ? new PointD(endAnchor.X, lastWp.Y) : new PointD(lastWp.X, endAnchor.Y));
                }
                pts.Add(endAnchor);

                var cleaned = CompressOrthogonalPath(pts);
                for (int i = 0; i < cleaned.Length; i++)
                {
                    if (cleaned[i].X < areaBl.X - Tolerance || cleaned[i].X > areaTr.X + Tolerance ||
                        cleaned[i].Y < areaBl.Y - Tolerance || cleaned[i].Y > areaTr.Y + Tolerance)
                        throw new ArgumentException("Explicit routing elbow exceeds the working area bounds.", "config");
                }
                return cleaned;
            }

            private static bool OrthogonalSegmentHitsBox(PointD a, PointD b, RectBox box)
            {
                const double eps = 0.05;
                if (Near(a.Y, b.Y))
                {
                    double y = a.Y;
                    if (y <= box.Bottom + eps || y >= box.Top - eps) return false;
                    double minX = Math.Min(a.X, b.X);
                    double maxX = Math.Max(a.X, b.X);
                    return maxX > box.Left + eps && minX < box.Right - eps;
                }
                if (Near(a.X, b.X))
                {
                    double x = a.X;
                    if (x <= box.Left + eps || x >= box.Right - eps) return false;
                    double minY = Math.Min(a.Y, b.Y);
                    double maxY = Math.Max(a.Y, b.Y);
                    return maxY > box.Bottom + eps && minY < box.Top - eps;
                }
                return true;
            }

            private static bool ExitStubHitsObstacle(
                RectBox ownBlock, PointD edgePt, PointD gridPt, List<RectBox> obstacles)
            {
                if (obstacles == null || obstacles.Count == 0) return false;
                bool hasElbow = !Near(edgePt.X, gridPt.X) && !Near(edgePt.Y, gridPt.Y);
                PointD elbow = gridPt;
                if (hasElbow)
                {
                    bool horizEdge = Near(edgePt.Y, ownBlock.Top) || Near(edgePt.Y, ownBlock.Bottom);
                    elbow = horizEdge ? new PointD(edgePt.X, gridPt.Y) : new PointD(gridPt.X, edgePt.Y);
                }
                for (int i = 0; i < obstacles.Count; i++)
                {
                    var obs = obstacles[i];
                    if (ReferenceEquals(obs, ownBlock)) continue;
                    if (!hasElbow)
                    {
                        if (OrthogonalSegmentHitsBox(edgePt, gridPt, obs)) return true;
                    }
                    else
                    {
                        if (OrthogonalSegmentHitsBox(edgePt, elbow, obs) ||
                            OrthogonalSegmentHitsBox(elbow, gridPt, obs))
                            return true;
                    }
                }
                return false;
            }

            private static PointD[] AutoRouteOrthogonal(BlockLayout fromBlock, BlockLayout toBlock,
                List<BlockLayout> allBlocks, RectBox legendBox, RectBox summaryBox,
                List<RectBox> zoneHeaderBands, List<RectBox> zoneLabelBoxes,
                PointD areaBl, PointD areaTr,
                double gridMm, bool isPower, int fromRank, int toRank, Dictionary<long, int> usedCells)
            {
                double areaW = areaTr.X - areaBl.X;
                double areaH = areaTr.Y - areaBl.Y;
                double step = Math.Max(1.0, gridMm);
                while ((areaW / step) * (areaH / step) > 22000.0)
                    step += gridMm;

                int cols = (int)Math.Floor(areaW / step) + 1;
                int rows = (int)Math.Floor(areaH / step) + 1;

                // Collect obstacle rectangles (exclude ExternalVendor boundaries that enclose either endpoint).
                var baseObstacles = new List<RectBox>();
                for (int i = 0; i < allBlocks.Count; i++)
                {
                    var blk = allBlocks[i];
                    if (blk.NormalizedCategory == "ExternalVendor" &&
                        (blk.Bounds.Encloses(fromBlock.Bounds) || blk.Bounds.Encloses(toBlock.Bounds)))
                        continue;
                    baseObstacles.Add(blk.Bounds);
                }
                if (legendBox != null) baseObstacles.Add(legendBox);

                // Tier 0 & 1 protect the full 10 mm ZoneGroup header bands + summary box;
                // Tier 2 falls back to protecting exact zone label bounding boxes only on cramped layouts.
                double[] clearances = new[] { Math.Min(step * 0.45, 1.8), 0.1, 0.1 };
                for (int attempt = 0; attempt < clearances.Length; attempt++)
                {
                    double margin = clearances[attempt];
                    var obstacles = new List<RectBox>(baseObstacles);
                    if (attempt < 2)
                    {
                        if (summaryBox != null) obstacles.Add(summaryBox);
                        if (zoneHeaderBands != null)
                        {
                            for (int z = 0; z < zoneHeaderBands.Count; z++)
                                obstacles.Add(zoneHeaderBands[z]);
                        }
                    }
                    else if (zoneLabelBoxes != null)
                    {
                        for (int z = 0; z < zoneLabelBoxes.Count; z++)
                            obstacles.Add(zoneLabelBoxes[z]);
                    }

                    var blocked = new bool[cols * rows];
                    for (int cy = 0; cy < rows; cy++)
                    {
                        double y = areaBl.Y + cy * step;
                        for (int cx = 0; cx < cols; cx++)
                        {
                            double x = areaBl.X + cx * step;
                            for (int o = 0; o < obstacles.Count; o++)
                            {
                                if (obstacles[o].Contains(x, y, margin))
                                {
                                    blocked[cy * cols + cx] = true;
                                    break;
                                }
                            }
                        }
                    }

                    var startCandidates = FindBlockExitCandidates(fromBlock.Bounds, toBlock.Bounds, areaBl, step, cols, rows,
                        blocked, obstacles, isPower, fromRank);
                    var endCandidates = FindBlockExitCandidates(toBlock.Bounds, fromBlock.Bounds, areaBl, step, cols, rows,
                        blocked, obstacles, isPower, toRank);

                    double yOverlap = Math.Min(fromBlock.Bounds.Top, toBlock.Bounds.Top) -
                        Math.Max(fromBlock.Bounds.Bottom, toBlock.Bounds.Bottom);
                    bool horizontalFacing = yOverlap >= 2.0 * step &&
                        (toBlock.Bounds.Left >= fromBlock.Bounds.Right - Tolerance ||
                         toBlock.Bounds.Right <= fromBlock.Bounds.Left + Tolerance);
                    double sidePenaltyWeight = (!isPower && horizontalFacing) ? 20.0 : 1.5;

                    PointD[] bestPath = null;
                    double bestScore = Double.MaxValue;

                    for (int s = 0; s < startCandidates.Count; s++)
                    {
                        for (int e = 0; e < endCandidates.Count; e++)
                        {
                            double cost;
                            var gridPts = RunOrthogonalAStar(startCandidates[s].Item2, startCandidates[s].Item3,
                                endCandidates[e].Item2, endCandidates[e].Item3, cols, rows, blocked, usedCells, out cost);
                            if (gridPts == null) continue;
                            double totalScore = cost + (s + e) * sidePenaltyWeight;
                            if (totalScore >= bestScore) continue;

                            var full = new List<PointD>();
                            PointD startEdge = startCandidates[s].Item1;
                            PointD startGridPt = new PointD(areaBl.X + startCandidates[s].Item2 * step,
                                areaBl.Y + startCandidates[s].Item3 * step);
                            full.Add(startEdge);
                            if (!Near(startEdge.X, startGridPt.X) && !Near(startEdge.Y, startGridPt.Y))
                            {
                                bool startHorizEdge = Near(startEdge.Y, fromBlock.Bounds.Top) || Near(startEdge.Y, fromBlock.Bounds.Bottom);
                                full.Add(startHorizEdge
                                    ? new PointD(startEdge.X, startGridPt.Y)
                                    : new PointD(startGridPt.X, startEdge.Y));
                            }
                            for (int p = 0; p < gridPts.Count; p++)
                                full.Add(new PointD(areaBl.X + gridPts[p].Item1 * step, areaBl.Y + gridPts[p].Item2 * step));
                            PointD endEdge = endCandidates[e].Item1;
                            PointD endGridPt = new PointD(areaBl.X + endCandidates[e].Item2 * step,
                                areaBl.Y + endCandidates[e].Item3 * step);
                            if (!Near(endGridPt.X, endEdge.X) && !Near(endGridPt.Y, endEdge.Y))
                            {
                                bool endHorizEdge = Near(endEdge.Y, toBlock.Bounds.Top) || Near(endEdge.Y, toBlock.Bounds.Bottom);
                                full.Add(endHorizEdge
                                    ? new PointD(endEdge.X, endGridPt.Y)
                                    : new PointD(endGridPt.X, endEdge.Y));
                            }
                            full.Add(endEdge);

                            bestPath = CompressOrthogonalPath(full);
                            bestScore = totalScore;
                        }
                    }

                    if (bestPath != null)
                    {
                        MarkUsedCells(bestPath, areaBl, step, cols, rows, usedCells);
                        return bestPath;
                    }
                }

                throw new ArgumentException("No collision-free orthogonal route found between '" +
                    fromBlock.Spec.Id + "' and '" + toBlock.Spec.Id + "'.", "config");
            }

            private static List<Tuple<PointD, int, int>> FindBlockExitCandidates(RectBox block, RectBox peer,
                PointD areaBl, double step, int cols, int rows, bool[] blocked, List<RectBox> obstacles,
                bool isPower, int rank)
            {
                // Side codes: 0=Bottom, 1=Top, 2=Left, 3=Right
                var preferredSides = new List<int>();
                double xOverlap = Math.Min(block.Right, peer.Right) - Math.Max(block.Left, peer.Left);
                double yOverlap = Math.Min(block.Top, peer.Top) - Math.Max(block.Bottom, peer.Bottom);
                bool peerDirectlyBelow = peer.Top <= block.Bottom + Tolerance && xOverlap >= step;
                bool peerDirectlyAbove = peer.Bottom >= block.Top - Tolerance && xOverlap >= step;
                bool horizontalFacing = yOverlap >= 2.0 * step &&
                    (peer.Left >= block.Right - Tolerance || peer.Right <= block.Left + Tolerance);

                if (peerDirectlyBelow)
                {
                    preferredSides.Add(0);
                    preferredSides.Add(2);
                    preferredSides.Add(3);
                    preferredSides.Add(1);
                }
                else if (peerDirectlyAbove)
                {
                    preferredSides.Add(1);
                    preferredSides.Add(2);
                    preferredSides.Add(3);
                    preferredSides.Add(0);
                }
                else if (isPower && horizontalFacing)
                {
                    preferredSides.Add(peer.Left >= block.Right - Tolerance ? 3 : 2);
                    preferredSides.Add(0);
                    preferredSides.Add(1);
                }
                else
                {
                    preferredSides.Add(isPower ? 0 : 1);
                    if (peer.CenterX > block.Right) preferredSides.Add(3);
                    else if (peer.CenterX < block.Left) preferredSides.Add(2);
                    preferredSides.Add(isPower ? 1 : 0);
                }
                foreach (int side in new[] { 3, 2, 0, 1 })
                    if (!preferredSides.Contains(side)) preferredSides.Add(side);

                var result = new List<Tuple<PointD, int, int>>();
                int offsetSign = (rank % 2 == 0) ? 1 : -1;
                int offsetMag = (rank + 1) / 2;

                foreach (int side in preferredSides)
                {
                    if (side == 0 || side == 1)
                    {
                        int minCx = Math.Max(0, (int)Math.Ceiling((block.Left + 0.5 - areaBl.X) / step));
                        int maxCx = Math.Min(cols - 1, (int)Math.Floor((block.Right - 0.5 - areaBl.X) / step));
                        bool verticalFacing = peerDirectlyBelow || peerDirectlyAbove;
                        double idealX = verticalFacing
                            ? (Math.Max(block.Left, peer.Left) + Math.Min(block.Right, peer.Right)) / 2.0
                            : block.CenterX;
                        int centerCx = (int)Math.Round((idealX - areaBl.X) / step);
                        if (minCx > maxCx) { minCx = Math.Max(0, Math.Min(cols - 1, centerCx)); maxCx = minCx; }
                        int targetCx = verticalFacing
                            ? Math.Max(minCx, Math.Min(maxCx, centerCx))
                            : Math.Max(minCx, Math.Min(maxCx, centerCx + offsetSign * offsetMag));
                        int baseCy = side == 0
                            ? (int)Math.Floor((block.Bottom - areaBl.Y) / step) - 1
                            : (int)Math.Ceiling((block.Top - areaBl.Y) / step) + 1;
                        int dirY = side == 0 ? -1 : 1;

                        bool added = false;
                        int maxSpread = Math.Max(targetCx - minCx, maxCx - targetCx);
                        for (int spread = 0; spread <= maxSpread && !added; spread++)
                        {
                            int[] candidateCxs = spread == 0
                                ? new[] { targetCx }
                                : new[] { targetCx + spread, targetCx - spread };
                            for (int ci = 0; ci < candidateCxs.Length && !added; ci++)
                            {
                                int cx = candidateCxs[ci];
                                if (cx < minCx || cx > maxCx) continue;
                                for (int delta = 0; delta <= 2; delta++)
                                {
                                    int cy = baseCy + dirY * delta;
                                    if (cy < 0 || cy >= rows) continue;
                                    if (!blocked[cy * cols + cx])
                                    {
                                        double x = areaBl.X + cx * step;
                                        double clampedX = Math.Max(block.Left + 0.5, Math.Min(block.Right - 0.5, x));
                                        var edgePt = new PointD(clampedX, side == 0 ? block.Bottom : block.Top);
                                        var gridPt = new PointD(x, areaBl.Y + cy * step);
                                        if (!ExitStubHitsObstacle(block, edgePt, gridPt, obstacles))
                                        {
                                            result.Add(Tuple.Create(edgePt, cx, cy));
                                            added = true;
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    else
                    {
                        int minCy = Math.Max(0, (int)Math.Ceiling((block.Bottom + 0.5 - areaBl.Y) / step));
                        int maxCy = Math.Min(rows - 1, (int)Math.Floor((block.Top - 0.5 - areaBl.Y) / step));
                        double idealY = horizontalFacing
                            ? (Math.Max(block.Bottom, peer.Bottom) + Math.Min(block.Top, peer.Top)) / 2.0
                            : block.CenterY;
                        int centerCy = (int)Math.Round((idealY - areaBl.Y) / step);
                        if (minCy > maxCy) { minCy = Math.Max(0, Math.Min(rows - 1, centerCy)); maxCy = minCy; }
                        int targetCy = horizontalFacing
                            ? Math.Max(minCy, Math.Min(maxCy, centerCy))
                            : Math.Max(minCy, Math.Min(maxCy, centerCy + offsetSign * offsetMag));
                        int baseCx = side == 2
                            ? (int)Math.Floor((block.Left - areaBl.X) / step) - 1
                            : (int)Math.Ceiling((block.Right - areaBl.X) / step) + 1;
                        int dirX = side == 2 ? -1 : 1;

                        bool added = false;
                        int maxSpread = Math.Max(targetCy - minCy, maxCy - targetCy);
                        for (int spread = 0; spread <= maxSpread && !added; spread++)
                        {
                            int[] candidateCys = spread == 0
                                ? new[] { targetCy }
                                : new[] { targetCy + spread, targetCy - spread };
                            for (int ci = 0; ci < candidateCys.Length && !added; ci++)
                            {
                                int cy = candidateCys[ci];
                                if (cy < minCy || cy > maxCy) continue;
                                for (int delta = 0; delta <= 2; delta++)
                                {
                                    int cx = baseCx + dirX * delta;
                                    if (cx < 0 || cx >= cols) continue;
                                    if (!blocked[cy * cols + cx])
                                    {
                                        double y = areaBl.Y + cy * step;
                                        double clampedY = Math.Max(block.Bottom + 0.5, Math.Min(block.Top - 0.5, y));
                                        var edgePt = new PointD(side == 2 ? block.Left : block.Right, clampedY);
                                        var gridPt = new PointD(areaBl.X + cx * step, y);
                                        if (!ExitStubHitsObstacle(block, edgePt, gridPt, obstacles))
                                        {
                                            result.Add(Tuple.Create(edgePt, cx, cy));
                                            added = true;
                                            break;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                return result;
            }

            private static List<Tuple<int, int>> RunOrthogonalAStar(int startX, int startY, int goalX, int goalY,
                int cols, int rows, bool[] blocked, Dictionary<long, int> usedCells, out double totalCost)
            {
                totalCost = Double.MaxValue;
                int stateCount = cols * rows * 4;
                var gScore = new double[stateCount];
                var parent = new int[stateCount];
                for (int i = 0; i < stateCount; i++)
                {
                    gScore[i] = Double.MaxValue;
                    parent[i] = -1;
                }

                var heap = new GridMinHeap();
                int[] dxs = new[] { 1, -1, 0, 0 };
                int[] dys = new[] { 0, 0, 1, -1 };

                double startH = Math.Abs(goalX - startX) + Math.Abs(goalY - startY);
                for (int dir = 0; dir < 4; dir++)
                {
                    int skey = ((startY * cols + startX) << 2) | dir;
                    gScore[skey] = 0.0;
                    heap.Push(skey, startH);
                }

                int bestGoalKey = -1;
                while (heap.Count > 0)
                {
                    var curr = heap.Pop();
                    int key = curr.Key;
                    int cell = key >> 2;
                    int dir = key & 3;
                    int cx = cell % cols;
                    int cy = cell / cols;
                    double g = gScore[key];
                    if (curr.Priority > g + Math.Abs(goalX - cx) + Math.Abs(goalY - cy) + 0.001)
                        continue;

                    if (cx == goalX && cy == goalY)
                    {
                        bestGoalKey = key;
                        totalCost = g;
                        break;
                    }

                    for (int ndir = 0; ndir < 4; ndir++)
                    {
                        int nx = cx + dxs[ndir];
                        int ny = cy + dys[ndir];
                        if (nx < 0 || nx >= cols || ny < 0 || ny >= rows) continue;
                        int ncell = ny * cols + nx;
                        if (blocked[ncell]) continue;

                        double stepCost = 1.0 + (ndir != dir ? 3.0 : 0.0);
                        int usage;
                        long cellKey = ((long)ny << 32) | (uint)nx;
                        if (usedCells.TryGetValue(cellKey, out usage))
                            stepCost += usage * 6.0;
                        else
                        {
                            // Soft corridor buffer so parallel routes keep >= 2 grid cells apart for readable callouts.
                            for (int adj = 0; adj < 4; adj++)
                            {
                                int ax = nx + dxs[adj];
                                int ay = ny + dys[adj];
                                if (ax < 0 || ax >= cols || ay < 0 || ay >= rows) continue;
                                long adjKey = ((long)ay << 32) | (uint)ax;
                                if (usedCells.TryGetValue(adjKey, out usage) && usage > 0)
                                {
                                    stepCost += 4.5;
                                    break;
                                }
                            }
                        }

                        double ng = g + stepCost;
                        int nkey = (ncell << 2) | ndir;
                        if (ng < gScore[nkey])
                        {
                            gScore[nkey] = ng;
                            parent[nkey] = key;
                            double h = Math.Abs(goalX - nx) + Math.Abs(goalY - ny);
                            heap.Push(nkey, ng + h);
                        }
                    }
                }

                if (bestGoalKey < 0) return null;
                var path = new List<Tuple<int, int>>();
                int cursor = bestGoalKey;
                while (cursor >= 0)
                {
                    int cell = cursor >> 2;
                    path.Add(Tuple.Create(cell % cols, cell / cols));
                    cursor = parent[cursor];
                }
                path.Reverse();
                return path;
            }

            private static void MarkUsedCells(PointD[] path, PointD areaBl, double step, int cols, int rows,
                Dictionary<long, int> usedCells)
            {
                for (int i = 1; i < path.Length; i++)
                {
                    int x1 = Math.Max(0, Math.Min(cols - 1, (int)Math.Round((path[i - 1].X - areaBl.X) / step)));
                    int y1 = Math.Max(0, Math.Min(rows - 1, (int)Math.Round((path[i - 1].Y - areaBl.Y) / step)));
                    int x2 = Math.Max(0, Math.Min(cols - 1, (int)Math.Round((path[i].X - areaBl.X) / step)));
                    int y2 = Math.Max(0, Math.Min(rows - 1, (int)Math.Round((path[i].Y - areaBl.Y) / step)));
                    int dx = Math.Sign(x2 - x1);
                    int dy = Math.Sign(y2 - y1);
                    int cx = x1, cy = y1;
                    while (true)
                    {
                        long key = ((long)cy << 32) | (uint)cx;
                        int count;
                        usedCells.TryGetValue(key, out count);
                        usedCells[key] = count + 1;
                        if (cx == x2 && cy == y2) break;
                        cx += dx;
                        cy += dy;
                    }
                }
            }

            private static PointD[] CompressOrthogonalPath(List<PointD> raw)
            {
                var dedup = new List<PointD>();
                for (int i = 0; i < raw.Count; i++)
                {
                    if (dedup.Count == 0 || !Near(dedup[dedup.Count - 1].X, raw[i].X) ||
                        !Near(dedup[dedup.Count - 1].Y, raw[i].Y))
                        dedup.Add(raw[i]);
                }
                var compressed = new List<PointD>();
                for (int i = 0; i < dedup.Count; i++)
                {
                    if (compressed.Count >= 2)
                    {
                        PointD a = compressed[compressed.Count - 2];
                        PointD b = compressed[compressed.Count - 1];
                        PointD c = dedup[i];
                        bool collinearX = Near(a.X, b.X) && Near(b.X, c.X);
                        bool collinearY = Near(a.Y, b.Y) && Near(b.Y, c.Y);
                        if (collinearX || collinearY)
                        {
                            compressed[compressed.Count - 1] = c;
                            continue;
                        }
                    }
                    compressed.Add(dedup[i]);
                }
                return compressed.ToArray();
            }

            private static double EstimateLabelWidthMm(string text, double height)
            {
                if (String.IsNullOrEmpty(text)) return 0.0;
                double w = 0.0;
                for (int i = 0; i < text.Length; i++)
                    w += text[i] > 127 ? height * 1.15 : height * 0.68;
                return Math.Max(w, height * 2.0);
            }

            private static RectBox EstimateLabelBox(
                string text, PointD anchor, double height, G.TextBase.JustificationType align)
            {
                double w = EstimateLabelWidthMm(text, height);
                double h = height * 1.5;
                double left = anchor.X;
                double bottom = anchor.Y;
                switch (align)
                {
                    case G.TextBase.JustificationType.TopCenter:
                        left = anchor.X - w / 2.0; bottom = anchor.Y - h; break;
                    case G.TextBase.JustificationType.BottomCenter:
                        left = anchor.X - w / 2.0; bottom = anchor.Y; break;
                    case G.TextBase.JustificationType.MiddleCenter:
                        left = anchor.X - w / 2.0; bottom = anchor.Y - h / 2.0; break;
                    case G.TextBase.JustificationType.MiddleLeft:
                        left = anchor.X; bottom = anchor.Y - h / 2.0; break;
                    case G.TextBase.JustificationType.MiddleRight:
                        left = anchor.X - w; bottom = anchor.Y - h / 2.0; break;
                    case G.TextBase.JustificationType.TopLeft:
                        left = anchor.X; bottom = anchor.Y - h; break;
                    case G.TextBase.JustificationType.TopRight:
                        left = anchor.X - w; bottom = anchor.Y - h; break;
                    case G.TextBase.JustificationType.BottomRight:
                        left = anchor.X - w; bottom = anchor.Y; break;
                    default:
                        left = anchor.X; bottom = anchor.Y; break;
                }
                return new RectBox(left, bottom, left + w, bottom + h);
            }

            private static void PlaceNonOverlappingRouteCallout(
                Page page,
                string callout,
                PointD mid,
                bool horizontal,
                bool isPower,
                short textColor,
                double textHeight,
                RectBox outerFrame,
                List<RectBox> occupiedLabelBoxes)
            {
                var candidates = new List<Tuple<PointD, G.TextBase.JustificationType>>();
                if (horizontal)
                {
                    double[] yOffsets = isPower
                        ? new[] { 4.5, 9.0, -5.5, 13.5, -10.0, 18.0, -14.5 }
                        : new[] { -5.5, -10.0, 4.5, -14.5, 9.0, -19.0, 13.5 };
                    double[] xShifts = new[] { 0.0, 18.0, -18.0, 36.0, -36.0 };
                    for (int xi = 0; xi < xShifts.Length; xi++)
                    {
                        for (int yi = 0; yi < yOffsets.Length; yi++)
                        {
                            double dy = yOffsets[yi];
                            var align = dy >= 0.0
                                ? G.TextBase.JustificationType.BottomCenter
                                : G.TextBase.JustificationType.TopCenter;
                            candidates.Add(Tuple.Create(new PointD(mid.X + xShifts[xi], mid.Y + dy), align));
                        }
                    }
                }
                else
                {
                    double[] xOffsets = isPower ? new[] { 3.2, -3.2 } : new[] { -3.2, 3.2 };
                    double[] yShifts = new[] { 0.0, 4.5, -4.5, 9.0, -9.0, 13.5, -13.5 };
                    for (int xi = 0; xi < xOffsets.Length; xi++)
                    {
                        double dx = xOffsets[xi];
                        var align = dx >= 0.0
                            ? G.TextBase.JustificationType.MiddleLeft
                            : G.TextBase.JustificationType.MiddleRight;
                        for (int yi = 0; yi < yShifts.Length; yi++)
                            candidates.Add(Tuple.Create(new PointD(mid.X + dx, mid.Y + yShifts[yi]), align));
                    }
                }

                PointD chosenAnchor = candidates[0].Item1;
                G.TextBase.JustificationType chosenAlign = candidates[0].Item2;
                RectBox chosenBox = EstimateLabelBox(callout, chosenAnchor, textHeight, chosenAlign);

                for (int c = 0; c < candidates.Count; c++)
                {
                    var candAnchor = candidates[c].Item1;
                    var candAlign = candidates[c].Item2;
                    var candBox = EstimateLabelBox(callout, candAnchor, textHeight, candAlign);
                    if (outerFrame != null &&
                        (candBox.Left < outerFrame.Left + 0.5 || candBox.Right > outerFrame.Right - 0.5 ||
                         candBox.Bottom < outerFrame.Bottom + 0.5 || candBox.Top > outerFrame.Top - 0.5))
                    {
                        continue;
                    }
                    bool hits = false;
                    for (int k = 0; k < occupiedLabelBoxes.Count; k++)
                    {
                        if (candBox.Overlaps(occupiedLabelBoxes[k], 0.6))
                        {
                            hits = true;
                            break;
                        }
                    }
                    if (!hits)
                    {
                        chosenAnchor = candAnchor;
                        chosenAlign = candAlign;
                        chosenBox = candBox;
                        break;
                    }
                }

                occupiedLabelBoxes.Add(chosenBox);
                DrawLabel(page, callout, chosenAnchor, textHeight, chosenAlign, textColor);
            }

            private static void RenderRoutingPath(
                Page page,
                PointD[] path,
                string routeKind,
                string cableTag,
                string label,
                RectBox outerFrame,
                List<RectBox> occupiedLabelBoxes)
            {
                if (path == null || path.Length < 2) return;
                bool isPower = routeKind == "Power";
                bool isNetwork = routeKind == "Network";
                short lineColor = isPower ? ColorDarkRed : (isNetwork ? ColorBlue : ColorDarkCyan);
                int bestSegIndex = 1;
                double bestSegLen = -1.0;

                for (int i = 1; i < path.Length; i++)
                {
                    PointD a = path[i - 1];
                    PointD b = path[i];
                    if (isPower)
                        DrawLine(page, a, b, ColorDarkRed, 0.35);
                    else
                        EplanApiToolkit.DashedLineC(page, a, b, lineColor, 0.24, 2.6, 1.5);

                    double segLen = Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y);
                    if (segLen > bestSegLen)
                    {
                        bestSegLen = segLen;
                        bestSegIndex = i;
                    }
                }

                if (isPower)
                {
                    var drawnNodes = new List<PointD>();
                    PointD endPt = path[path.Length - 1];
                    for (int i = 0; i < path.Length; i++)
                    {
                        PointD pt = path[i];
                        bool isEndpoint = i == 0 || i == path.Length - 1;
                        if (!isEndpoint)
                        {
                            bool nearPrev = drawnNodes.Count > 0 &&
                                (Math.Abs(pt.X - drawnNodes[drawnNodes.Count - 1].X) +
                                 Math.Abs(pt.Y - drawnNodes[drawnNodes.Count - 1].Y) < 5.5);
                            bool nearEnd = Math.Abs(pt.X - endPt.X) + Math.Abs(pt.Y - endPt.Y) < 5.5;
                            if (nearPrev || nearEnd) continue;
                        }
                        DrawJunctionNode(page, pt, ColorDarkRed, 1.35);
                        drawnNodes.Add(pt);
                    }
                }

                string callout = "";
                if (!String.IsNullOrWhiteSpace(cableTag)) callout = cableTag.Trim();
                if (!String.IsNullOrWhiteSpace(label))
                    callout = callout.Length == 0 ? label.Trim() : (callout + " " + label.Trim());
                if (callout.Length > 0)
                {
                    PointD p1 = path[bestSegIndex - 1];
                    PointD p2 = path[bestSegIndex];
                    PointD mid = new PointD((p1.X + p2.X) / 2.0, (p1.Y + p2.Y) / 2.0);
                    bool horizontal = Near(p1.Y, p2.Y);
                    PlaceNonOverlappingRouteCallout(
                        page,
                        callout,
                        mid,
                        horizontal,
                        isPower,
                        lineColor,
                        isPower ? 1.5 : 1.4,
                        outerFrame,
                        occupiedLabelBoxes);
                }
            }

            private static void RenderLegendTable(Page page, RectBox box, List<LegendRowSpec> rows)
            {
                const double col1 = 22.0;
                double totalW = box.Width;
                double rowH = box.Height / (rows.Count + 1);
                double tx = box.Left;
                double ty = box.Top;

                DrawRect(page, new PointD(box.Left, box.Bottom), new PointD(box.Right, box.Top), ColorBlack, 0.24);
                DrawLine(page, new PointD(tx + col1, box.Bottom), new PointD(tx + col1, ty), ColorBlack, 0.20);
                DrawLabel(page, "符号", new PointD(tx + col1 / 2.0, ty - rowH / 2.0), 1.65,
                    G.TextBase.JustificationType.MiddleCenter, ColorBlack);
                DrawLabel(page, "名称", new PointD(tx + col1 + (totalW - col1) / 2.0, ty - rowH / 2.0), 1.65,
                    G.TextBase.JustificationType.MiddleCenter, ColorBlack);

                for (int i = 0; i < rows.Count; i++)
                {
                    double yLine = ty - (i + 1) * rowH;
                    DrawLine(page, new PointD(tx, yLine), new PointD(tx + totalW, yLine), ColorBlack, i == 0 ? 0.22 : 0.14);
                    double cy = yLine - rowH / 2.0;
                    double symLeft = tx + 4.0;
                    double symRight = tx + col1 - 4.0;
                    var row = rows[i];

                    if (row.SymbolKind == "Machine")
                    {
                        DrawRect(page, new PointD(symLeft, cy - 1.6), new PointD(symRight, cy + 1.6), ColorBlack, 0.24);
                    }
                    else if (row.SymbolKind == "Cabinet")
                    {
                        DrawRect(page, new PointD(symLeft, cy - 1.6), new PointD(symRight, cy + 1.6), ColorDarkCyan, 0.26);
                    }
                    else if (row.SymbolKind == "ExternalVendor")
                    {
                        EplanApiToolkit.DashedRectC(page, new PointD(symLeft, cy - 1.6),
                            new PointD(symRight, cy + 1.6), ColorGray, 0.20, 2.0, 1.2);
                    }
                    else if (row.SymbolKind == "Power")
                    {
                        DrawLine(page, new PointD(symLeft, cy), new PointD(symRight, cy), ColorDarkRed, 0.35);
                        DrawJunctionNode(page, new PointD((symLeft + symRight) / 2.0, cy), ColorDarkRed, 1.2);
                    }
                    else if (row.SymbolKind == "Control")
                    {
                        EplanApiToolkit.DashedLineC(page, new PointD(symLeft, cy),
                            new PointD(symRight, cy), ColorDarkCyan, 0.24, 2.2, 1.2);
                    }
                    else if (row.SymbolKind == "Network")
                    {
                        EplanApiToolkit.DashedLineC(page, new PointD(symLeft, cy),
                            new PointD(symRight, cy), ColorBlue, 0.24, 2.2, 1.2);
                    }

                    DrawLabel(page, row.Label, new PointD(tx + col1 + 2.5, cy), 1.45,
                        G.TextBase.JustificationType.MiddleLeft, ColorBlue);
                }
            }
        }
    }
}
