using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using G = Eplan.EplApi.DataModel.Graphics;
using Group = Eplan.EplApi.DataModel.Group;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        private const double NearMissLimitMm = 8;
        private const double GeometryToleranceMm = .01;
        private const double FrameRuleToleranceMm = .25;
        private const double FrameSideCoverage = .9;
        private static readonly Regex OptionalPinLabel = new Regex(
            @"^(?:spare|reserved?|unused|not[ -]+connected|no[ -]+connect|N\.?\s*C\.?|SH|SHIELD|屏蔽|备用|预留|未用|空脚)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex SpareDeviceLabel = new Regex(
            @"(?:^|[@\s（(])备件(?:[\s）);；]|$)", RegexOptions.CultureInvariant);
        private static readonly Regex SupplyTag = new Regex(@"(?:^|-)\d*PS\d+(?=$|:)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex SupplyDescription = new Regex(
            @"\b(?:power|dc|vdc)\s+supply\b|(?:开关|稳压|直流)\s*电源",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex SupplyModel24V = new Regex(@"[-_/]24(?:V(?:DC)?)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex Power24Volts = new Regex(
            @"(?<![A-Z0-9])(?:DC\s*)?24(?:[.,]0+)?\s*V(?:DC|\d{2,6})?(?![A-Z0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private sealed class Bounds
        {
            public double Left, Bottom, Right, Top;
            public double Width { get { return Right - Left; } }
            public double Height { get { return Top - Bottom; } }

            public static Bounds Of(IEnumerable<PointD> points)
            {
                if (points == null) return null;
                var data = points.ToArray();
                if (data.Length == 0 || data.Any(p => !IsFiniteGeometry(p.X) || !IsFiniteGeometry(p.Y)))
                    return null;
                return new Bounds { Left = data.Min(p => p.X), Bottom = data.Min(p => p.Y),
                    Right = data.Max(p => p.X), Top = data.Max(p => p.Y) };
            }

            public object Report()
            {
                return new { left = Left, bottom = Bottom, right = Right, top = Top };
            }
        }

        private sealed class PageFrameEvidence
        {
            public Page Page;
            public string Name, OriginSource, DrawingBoundsSource, DrawingBoundsError, Error;
            public PointD PaperSize, PageSize;
            public PointD? GridOffsetMm;
            public Bounds Bounds, DrawingBounds;
            public double UnitsPerMm = 1;

            public object Report()
            {
                return new {
                    page = Page.Name, type = Page.PageType.ToString(), frame = Name, gridSize = Page.GridSize,
                    gridOffsetMm = GridOffsetMm.HasValue ? Coordinates(GridOffsetMm.Value) : null,
                    scale = Read(() => Page.Properties.PAGE_SCALE), frameSizeMm = Bounds == null ? null : Coordinates(PaperSize),
                    size = Bounds == null ? null : Coordinates(PageSize), bounds = Bounds == null ? null : Bounds.Report(),
                    drawingBounds = DrawingBounds == null ? null : DrawingBounds.Report(),
                    drawingBoundsSource = DrawingBoundsSource, drawingBoundsUnits = "logicalPageCoordinates",
                    drawingBoundsError = DrawingBoundsError,
                    originSource = OriginSource, modelUnitsPerMm = UnitsPerMm, error = Error
                };
            }
        }

        private sealed class ElectricalPoint
        {
            public string Key, Kind, Page, ObjectId, DeviceTag, Symbol, Pin, Designation;
            public int Index, NativeIndex;
            public PointD Location;
            public Function Owner;

            public object Report()
            {
                string label = !String.IsNullOrWhiteSpace(Pin) ? Pin :
                    !String.IsNullOrWhiteSpace(Designation) ? Designation : "#" + NativeIndex.ToString(CultureInfo.InvariantCulture);
                return new { objectId = ObjectId, page = Page, deviceTag = DeviceTag, symbol = Symbol,
                    index = Index, nativeIndex = NativeIndex, pin = Pin, designation = Designation,
                    pinLabel = label, world = Coordinates(Location), kind = Kind };
            }
        }

        private sealed class CircuitGeometryAudit
        {
            public object[] OpenDevicePins, FloatingFunctions, OutOfFramePlacements, NearMissPins,
                MissingPageTitles, Multiple24VSupplies, UnavailablePageFrames, UnreadablePlacementBounds,
                UnusedAuxiliaryPins;
            public HashSet<string> UnusedAuxiliaryObjectIds;

            public int Findings
            {
                get { return OpenDevicePins.Length + FloatingFunctions.Length + OutOfFramePlacements.Length +
                    MissingPageTitles.Length + Multiple24VSupplies.Length + UnavailablePageFrames.Length +
                    UnreadablePlacementBounds.Length; }
            }
        }

        private static bool IsFiniteGeometry(double value)
        {
            return !Double.IsNaN(value) && !Double.IsInfinity(value);
        }

        private static bool IsCoverOrIndex(Page page)
        {
            return page.PageType == DocumentTypeManager.DocumentType.TitlePage ||
                   page.PageType == DocumentTypeManager.DocumentType.TableOfContents;
        }

        private static bool IsElectricalCircuitFunction(Function item)
        {
            if (!item.IsPlaced || item.IsTemplate || item.Page.PageType != DocumentTypeManager.DocumentType.Circuit ||
                item is Cable || item is ConnectionDefinitionPoint || item is TerminalStrip || item is PlugStrip ||
                item is Shield || String.IsNullOrWhiteSpace(item.Name))
                return false;
            var representation = item.ManualPlacementType;
            return representation == DocumentTypeManager.DocumentType.Circuit ||
                   representation == DocumentTypeManager.DocumentType.Undefined;
        }

        private sealed class TerminalConnectionEvidence
        {
            public Terminal Terminal;
            public bool Spare;
            public int Internal, External;
        }

        private static TerminalConnectionEvidence ReadTerminalConnectionEvidence(Terminal terminal)
        {
            return new TerminalConnectionEvidence {
                Terminal = terminal, Spare = IsSpare(terminal),
                Internal = terminal.InternalConnections.Length, External = terminal.ExternalConnections.Length
            };
        }

        private static bool RequiresElectricalPin(Function item, Pin pin, int index)
        {
            if (item is Terminal && IsTerminalSideBridge(Symbol(item), item.Pins.Length, index))
                return false;
            if (pin.SymbolConnPoint == null || pin.PinPotential == Eplan.EplApi.Base.Enums.PinPotentialType.SH ||
                pin.Type == Pin.ConnPointType.NonElectrical || pin.Type == Pin.ConnPointType.SaddleJumper ||
                pin.Type == Pin.ConnPointType.Jumper || pin.Type == Pin.ConnPointType.Intern)
                return false;
            if (IsSpare(item))
                return false;

            string description = Read(() => item.Properties.FUNC_CONNECTIONDESCRIPTION[index + 1]).Trim();
            if (OptionalPinLabel.IsMatch(description))
                return false;
            string name = Read(() => pin.Name).Trim();
            if (!OptionalPinLabel.IsMatch(name))
                return true;
            // In a switch or relay, NC can identify a real normally closed contact.
            return Regex.IsMatch(name, @"^N\.?\s*C\.?$", RegexOptions.IgnoreCase) &&
                Regex.IsMatch(Read(() => item.FunctionCategory), "contact|switch|relay", RegexOptions.IgnoreCase);
        }

        private static bool IsTerminalSideBridge(string symbol, int pinCount, int index)
        {
            return symbol == "X2_NB" && pinCount == 4 && (index == 2 || index == 3);
        }

        private static bool IsAuxiliaryMacroPin(string symbol, bool main, int pinCount)
        {
            return !main && pinCount == 1 &&
                (symbol == "DCP" || symbol == "DCPP3" || symbol == "PLCCP" || symbol == "NWB1CPPO");
        }

        private static string PhysicalDeviceName(string name, string parentName, bool auxiliary)
        {
            if (!auxiliary)
                return name;
            if (!String.IsNullOrWhiteSpace(parentName))
                return parentName;
            int index = name.IndexOf(':');
            return index > 0 ? name.Substring(0, index) : name;
        }

        private static string PhysicalDeviceName(Function item, bool auxiliary)
        {
            string parentName = auxiliary ? Read(() => {
                var parent = item.ParentFunction;
                return parent != null && parent.IsValid && parent.IsMainFunction ? parent.Name : "";
            }) : "";
            return PhysicalDeviceName(item.Name, parentName, auxiliary);
        }

        private static bool IsExplicitlyReservedDevice(Function item)
        {
            return item.IsMainFunction &&
                (IsSpare(item) || SpareDeviceLabel.IsMatch(Read(() => item.Properties.FUNC_TEXT)));
        }

        private static ElectricalPoint MakePoint(SymbolReference placement, PinBase pin, int index, string kind)
        {
            var function = placement as Function;
            var interruption = placement as InterruptionPoint;
            var origin = placement.Location;
            var offset = pin == null ? new PointD(0, 0) : pin.Location;
            var electricalPin = pin as Pin;
            return new ElectricalPoint {
                Key = PinKey(placement, index), Kind = kind, ObjectId = Id(placement), Page = placement.Page.Name,
                DeviceTag = function != null ? function.Name : interruption != null ? interruption.Name : null,
                Symbol = Read(() => placement.SymbolVariant.SymbolName),
                Pin = electricalPin == null ? null : Read(() => electricalPin.Name),
                Designation = electricalPin == null ? null : Read(() => electricalPin.Designation),
                NativeIndex = pin == null ? index : pin.Index,
                Index = index, Location = new PointD(origin.X + offset.X, origin.Y + offset.Y), Owner = function
            };
        }

        private static IEnumerable<Connection> PhysicalWireSegments(Connection connection)
        {
            yield return connection;
            foreach (var segment in connection.SubConnections ?? new Connection[0])
                if (segment != null && segment.IsValid && !segment.IsTemplate)
                    yield return segment;
        }

        private static IEnumerable<ElectricalPoint> WireEndpoints(IEnumerable<Connection> wires)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var wire in wires.SelectMany(PhysicalWireSegments))
            {
                if (wire.StartSymbolReference != null && keys.Add(PinKey(wire.StartSymbolReference, wire.StartIndex)))
                    yield return MakePoint(wire.StartSymbolReference, wire.StartPin ?? wire.StartSymbolConnPoint,
                        wire.StartIndex, "wireEndpoint");
                if (wire.EndSymbolReference != null && keys.Add(PinKey(wire.EndSymbolReference, wire.EndIndex)))
                    yield return MakePoint(wire.EndSymbolReference, wire.EndPin ?? wire.EndSymbolConnPoint,
                        wire.EndIndex, "wireEndpoint");
            }
        }

        private static bool EligibleNearMiss(string source, string target, double squaredDistance,
            double bestSquaredDistance, bool found)
        {
            return source != target && squaredDistance > 0 && squaredDistance <= bestSquaredDistance &&
                (!found || squaredDistance < bestSquaredDistance);
        }

        private static object[] NearMisses(ElectricalPoint[] openPins, ElectricalPoint[] wires,
            IDictionary<string, PageFrameEvidence> frames)
        {
            var result = new List<object>();
            var byPage = openPins.Concat(wires).ToLookup(point => point.Page, StringComparer.Ordinal);
            foreach (var pin in openPins)
            {
                PageFrameEvidence frame;
                double scale = frames.TryGetValue(pin.Page, out frame) ? frame.UnitsPerMm : 1;
                double best = NearMissLimitMm * NearMissLimitMm;
                ElectricalPoint nearest = null;
                double dx = 0, dy = 0;
                foreach (var candidate in byPage[pin.Page])
                {
                    double x = (candidate.Location.X - pin.Location.X) / scale;
                    double y = (candidate.Location.Y - pin.Location.Y) / scale;
                    double distance = x * x + y * y;
                    if (EligibleNearMiss(pin.ObjectId, candidate.ObjectId, distance, best, nearest != null))
                    {
                        best = distance;
                        nearest = candidate;
                        dx = x;
                        dy = y;
                    }
                }
                if (nearest != null)
                    result.Add(new { source = pin.Report(), target = nearest.Report(),
                        distanceMm = Math.Sqrt(best), offsetMm = new { x = dx, y = dy } });
            }
            return result.ToArray();
        }

        private static Bounds ReadFrameOutline(PlotFrame frame)
        {
            var points = new List<PointD>();
            foreach (var item in frame.SubPlacements.Where(p => p.IsValid))
            {
                var rectangle = item as G.Rectangle;
                var line = item as G.Line;
                if (rectangle != null)
                {
                    points.Add(rectangle.LowerLeftCorner);
                    points.Add(rectangle.UpperRightCorner);
                }
                else if (line != null)
                {
                    points.Add(line.StartPoint);
                    points.Add(line.EndPoint);
                }
            }
            return Bounds.Of(points);
        }

        private static bool SameFrameSize(Bounds outline, PointD size)
        {
            return outline != null && Math.Abs(outline.Width - size.X) <= .5 &&
                Math.Abs(outline.Height - size.Y) <= .5;
        }

        private sealed class FrameRule
        {
            public bool Horizontal;
            public double Axis, Start, End;
        }

        private static void AddFrameRule(List<FrameRule> rules, PointD first, PointD last, double tolerance)
        {
            if (!IsFiniteGeometry(first.X) || !IsFiniteGeometry(first.Y) ||
                !IsFiniteGeometry(last.X) || !IsFiniteGeometry(last.Y))
                return;
            if (Math.Abs(first.Y - last.Y) <= tolerance && Math.Abs(first.X - last.X) > tolerance)
                rules.Add(new FrameRule { Horizontal = true, Axis = (first.Y + last.Y) / 2,
                    Start = Math.Min(first.X, last.X), End = Math.Max(first.X, last.X) });
            else if (Math.Abs(first.X - last.X) <= tolerance && Math.Abs(first.Y - last.Y) > tolerance)
                rules.Add(new FrameRule { Axis = (first.X + last.X) / 2,
                    Start = Math.Min(first.Y, last.Y), End = Math.Max(first.Y, last.Y) });
        }

        private static void CollectFrameRules(IEnumerable<Placement> placements, List<FrameRule> rules, double tolerance)
        {
            foreach (var item in placements.Where(placement => placement.IsValid))
            {
                var group = item as Group;
                if (group != null)
                {
                    CollectFrameRules(group.SubPlacements, rules, tolerance);
                    continue;
                }
                var line = item as G.Line;
                if (line != null)
                {
                    AddFrameRule(rules, line.StartPoint, line.EndPoint, tolerance);
                    continue;
                }
                var rectangle = item as G.Rectangle;
                if (rectangle == null || rectangle.HasChamfers || Math.Abs(rectangle.Angle) > .001)
                    continue;
                var lower = rectangle.LowerLeftCorner;
                var upper = rectangle.UpperRightCorner;
                var lowerRight = new PointD(upper.X, lower.Y);
                var upperLeft = new PointD(lower.X, upper.Y);
                AddFrameRule(rules, lower, lowerRight, tolerance);
                AddFrameRule(rules, lowerRight, upper, tolerance);
                AddFrameRule(rules, upper, upperLeft, tolerance);
                AddFrameRule(rules, upperLeft, lower, tolerance);
            }
        }

        private static double FrameSideSupport(FrameRule[] vertical, double x, double bottom, double top, double tolerance)
        {
            double length = 0, covered = bottom;
            foreach (var rule in vertical.Where(rule => Math.Abs(rule.Axis - x) <= tolerance).OrderBy(rule => rule.Start))
            {
                double start = Math.Max(covered, rule.Start);
                double end = Math.Min(top, rule.End);
                if (end <= start) continue;
                length += end - start;
                covered = end;
            }
            return length / (top - bottom);
        }

        private static Bounds FindDrawingBounds(PlotFrame frame, Bounds outer, double tolerance)
        {
            var rules = new List<FrameRule>();
            CollectFrameRules(frame.SubPlacements, rules, tolerance);
            return MatchDrawingBounds(rules, outer, tolerance);
        }

        private static Bounds MatchDrawingBounds(IEnumerable<FrameRule> rules, Bounds outer, double tolerance)
        {
            var horizontal = rules.Where(rule => rule.Horizontal && rule.End - rule.Start >= outer.Width / 2)
                .OrderBy(rule => rule.Axis).ToArray();
            var vertical = rules.Where(rule => !rule.Horizontal).ToArray();
            var eligible = new List<Bounds>();
            foreach (var lower in horizontal)
            {
                // Adjacent rules of the same span delimit one band. A title divider then excludes the band below it.
                var upper = horizontal.FirstOrDefault(rule => rule.Axis > lower.Axis + tolerance &&
                    Math.Abs(rule.Start - lower.Start) <= tolerance && Math.Abs(rule.End - lower.End) <= tolerance);
                if (upper == null || upper.Axis - lower.Axis <= outer.Height / 2 ||
                    lower.Axis < outer.Bottom - tolerance || upper.Axis > outer.Top + tolerance ||
                    lower.Start < outer.Left - tolerance || lower.End > outer.Right + tolerance)
                    continue;
                var bounds = new Bounds { Left = (lower.Start + upper.Start) / 2,
                    Right = (lower.End + upper.End) / 2, Bottom = lower.Axis, Top = upper.Axis };
                bool distinct = bounds.Left > outer.Left + tolerance || bounds.Bottom > outer.Bottom + tolerance ||
                    bounds.Right < outer.Right - tolerance || bounds.Top < outer.Top - tolerance;
                if (!distinct || FrameSideSupport(vertical, bounds.Left, bounds.Bottom, bounds.Top, tolerance) < FrameSideCoverage ||
                    FrameSideSupport(vertical, bounds.Right, bounds.Bottom, bounds.Top, tolerance) < FrameSideCoverage)
                    continue;
                if (!eligible.Any(item => SameBounds(item, bounds, tolerance)))
                    eligible.Add(bounds);
            }
            var ranked = eligible.OrderByDescending(bounds => bounds.Width * bounds.Height).ToArray();
            if (ranked.Length == 0 || (ranked.Length > 1 &&
                ranked[1].Width * ranked[1].Height >= .99 * ranked[0].Width * ranked[0].Height))
                return null;
            return ranked[0];
        }

        private static bool SameBounds(Bounds first, Bounds second, double tolerance)
        {
            return Math.Abs(first.Left - second.Left) <= tolerance && Math.Abs(first.Bottom - second.Bottom) <= tolerance &&
                Math.Abs(first.Right - second.Right) <= tolerance && Math.Abs(first.Top - second.Top) <= tolerance;
        }

        internal static double[] VerifiedDrawingBounds(Page page)
        {
            var drawing = ReadPageFrame(page, true).DrawingBounds;
            return drawing == null ? null : new[] { drawing.Left, drawing.Bottom, drawing.Right, drawing.Top };
        }

        private static PageFrameEvidence ReadPageFrame(Page page, bool measureDrawingBounds = false)
        {
            var evidence = new PageFrameEvidence { Page = page };
            try
            {
                var frame = page.PlotFrame;
                evidence.Name = frame.Name;
                evidence.PaperSize = frame.Size;
                double gridX, gridY;
                if (Double.TryParse(Read(() => frame.Properties.FRAME_EVALUATION_AREA_START_POINT_X.ToDouble()),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out gridX) &&
                    Double.TryParse(Read(() => frame.Properties.FRAME_EVALUATION_AREA_START_POINT_Y.ToDouble()),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out gridY))
                    evidence.GridOffsetMm = new PointD(gridX, gridY);
                evidence.PageSize = page.Size;
                if (!IsFiniteGeometry(evidence.PaperSize.X) || !IsFiniteGeometry(evidence.PaperSize.Y) ||
                    !IsFiniteGeometry(evidence.PageSize.X) || !IsFiniteGeometry(evidence.PageSize.Y) ||
                    evidence.PaperSize.X <= 0 || evidence.PaperSize.Y <= 0 ||
                    evidence.PageSize.X <= 0 || evidence.PageSize.Y <= 0)
                    throw new InvalidOperationException("EPLAN returned no finite plot frame dimensions.");

                evidence.UnitsPerMm = evidence.PageSize.X / evidence.PaperSize.X;
                Bounds outline = ReadFrameOutline(frame);
                double left = 0, bottom = 0, frameToPageScale = 0;
                evidence.OriginSource = "pageCoordinateOrigin";
                if (SameFrameSize(outline, evidence.PageSize))
                {
                    left = outline.Left;
                    bottom = outline.Bottom;
                    frameToPageScale = 1;
                    evidence.OriginSource = "nativeFrameOutline";
                }
                else if (SameFrameSize(outline, evidence.PaperSize))
                {
                    left = outline.Left * evidence.UnitsPerMm;
                    bottom = outline.Bottom * evidence.UnitsPerMm;
                    frameToPageScale = evidence.UnitsPerMm;
                    evidence.OriginSource = "scaledNativeFrameOutline";
                }
                evidence.Bounds = new Bounds { Left = left, Bottom = bottom,
                    Right = left + evidence.PageSize.X, Top = bottom + evidence.PageSize.Y };
                if (measureDrawingBounds && frameToPageScale > 0)
                    MeasureDrawingBounds(frame, outline, frameToPageScale, evidence);
            }
            catch (BaseException error) { evidence.Error = error.Message; }
            catch (InvalidOperationException error) { evidence.Error = error.Message; }
            return evidence;
        }

        private static void MeasureDrawingBounds(PlotFrame frame, Bounds outline, double frameToPageScale,
            PageFrameEvidence evidence)
        {
            try
            {
                double tolerance = FrameRuleToleranceMm * evidence.UnitsPerMm / frameToPageScale;
                Bounds drawing = FindDrawingBounds(frame, outline, tolerance);
                if (drawing == null) return;
                evidence.DrawingBounds = new Bounds { Left = drawing.Left * frameToPageScale,
                    Bottom = drawing.Bottom * frameToPageScale, Right = drawing.Right * frameToPageScale,
                    Top = drawing.Top * frameToPageScale };
                evidence.DrawingBoundsSource = "nativePlotFrameBoundaryRules";
            }
            catch (BaseException error) { evidence.DrawingBoundsError = error.Message; }
            catch (InvalidOperationException error) { evidence.DrawingBoundsError = error.Message; }
        }

        internal sealed class ConnectedGroups
        {
            private readonly Dictionary<string, string> parents = new Dictionary<string, string>(StringComparer.Ordinal);

            public string Root(string key)
            {
                string root = key, parent;
                while (parents.TryGetValue(root, out parent)) root = parent;
                if (root != key) parents[key] = root;
                return root;
            }

            public void Join(string one, string another)
            {
                string first = Root(one);
                string second = Root(another);
                if (first != second) parents[second] = first;
            }
        }

        private static string SupplyDeviceTag(Function item)
        {
            if (item.IsMainFunction || Symbol(item) != "DCP")
                return item.Name;
            // EPLAN adds the connection designation to the auxiliary DCP name, e.g. DT:+V.
            string parentName = Read(() => item.ParentFunction.Name);
            if (!String.IsNullOrWhiteSpace(parentName))
                return parentName;
            int colon = item.Name.LastIndexOf(':');
            return colon > 0 ? item.Name.Substring(0, colon) : item.Name;
        }

        private static int SupplyPolarity(Pin pin)
        {
            string name = Read(() => pin.Name).Trim();
            if (name.Equals("-V", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("0V", StringComparison.OrdinalIgnoreCase) ||
                pin.PinPotential == Eplan.EplApi.Base.Enums.PinPotentialType.Minus)
                return -1;
            if (name.Equals("+V", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("L+", StringComparison.OrdinalIgnoreCase) || Power24Volts.IsMatch(name) ||
                pin.PinPotential == Eplan.EplApi.Base.Enums.PinPotentialType.Plus)
                return 1;
            return 0;
        }

        private static string ReadNominalDcVoltage(Function function)
        {
            // Property 26493 is not named in older EPLAN API references.
            try { return Read(() => function.Properties[new AnyPropertyId { AsInt = 26493 }, 1]).Trim(); }
            catch (BaseException) { return ""; }
            catch (ArgumentException) { return ""; }
        }

        private static object[] MultiplePowerSupplies(IEnumerable<Function> functions, IEnumerable<Connection> wires)
        {
            var powerPins = new HashSet<string>(StringComparer.Ordinal);
            var nets = new ConnectedGroups();
            foreach (var wire in wires.SelectMany(PhysicalWireSegments))
            {
                var start = wire.StartSymbolReference;
                var end = wire.EndSymbolReference;
                string from = start == null ? null : PinKey(start, wire.StartIndex);
                string to = end == null ? null : PinKey(end, wire.EndIndex);
                if (from != null && to != null) nets.Join(from, to);
                if (!Power24Volts.IsMatch(Read(() => wire.Properties.POTENTIAL_NAME)) &&
                    !Power24Volts.IsMatch(Read(() => wire.Properties.CONNECTION_WIRENUMBER)))
                    continue;
                if (from != null) powerPins.Add(from);
                if (to != null) powerPins.Add(to);
            }

            var findings = new List<object>();
            foreach (var page in functions.GroupBy(item => item.Page.Name, StringComparer.Ordinal))
            {
                var supplies = new List<object>();
                var tags = new List<string>();
                var connectedSources = new ConnectedGroups();
                bool pageLabel24V = Power24Volts.IsMatch(Read(() => page.First().Page.Properties.PAGE_NOMINATIOMN));
                foreach (var device in page.GroupBy(SupplyDeviceTag, StringComparer.Ordinal))
                {
                    var main = device.FirstOrDefault(item => item.IsMainFunction);
                    if (main == null) continue;
                    string text = Read(() => main.Properties.FUNC_TEXT);
                    string category = Read(() => main.FunctionCategory);
                    if (!SupplyTag.IsMatch(main.Name) && !SupplyDescription.IsMatch(text) &&
                        !category.Equals("Rectifier", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var pins = device.SelectMany(item => item.Pins.Select((pin, i) => new {
                        key = PinKey(item, i), polarity = SupplyPolarity(pin) })).ToArray();
                    bool bipolarOutputs = pins.Any(pin => pin.polarity == 1) && pins.Any(pin => pin.polarity == -1);
                    bool labeled24V = Power24Volts.IsMatch(text);
                    bool connected24V = pins.Any(pin => powerPins.Contains(pin.key));
                    string nominalDc = ReadNominalDcVoltage(main);
                    bool rated24V = Power24Volts.IsMatch(nominalDc) ||
                        nominalDc.Equals("24", StringComparison.Ordinal);
                    bool model24V = SupplyModel24V.IsMatch(Read(() => main.Properties.FUNC_ARTICLE_PARTNR[1]));
                    if (!labeled24V && !connected24V && !rated24V && !(bipolarOutputs && (pageLabel24V || model24V)))
                        continue;

                    string identity = "device:" + Id(main);
                    foreach (var pin in pins.Where(pin => pin.polarity == 1))
                        connectedSources.Join(identity, "pin:" + nets.Root(pin.key));
                    tags.Add(identity);
                    supplies.Add(new { device = Device(main), bipolarOutputs, labeled24V, connected24V,
                        rated24V, pageLabel24V, taggedSupplyModel24V = model24V });
                }
                int independent = tags.Select(connectedSources.Root).Distinct(StringComparer.Ordinal).Count();
                if (independent > 1)
                    findings.Add(new { page = page.Key, supplyCount = supplies.Count,
                        independentSupplyCount = independent, supplies = supplies.ToArray() });
            }
            return findings.ToArray();
        }

        private static CircuitGeometryAudit AuditGeometry(Page[] pages, Function[] functions, Connection[] wires,
            HashSet<string> connectedPins)
        {
            var circuitFunctions = functions.Where(IsElectricalCircuitFunction).ToArray();
            var wireEndpoints = WireEndpoints(wires).ToArray();
            connectedPins.UnionWith(wireEndpoints.Select(point => point.Key));
            var devices = circuitFunctions.Select(function => {
                bool auxiliary = IsAuxiliaryMacroPin(Symbol(function), function.IsMainFunction, function.Pins.Length);
                return new { function, auxiliary, name = PhysicalDeviceName(function, auxiliary) };
            }).ToArray();
            var names = devices.ToDictionary(device => Id(device.function), device => device.name, StringComparer.Ordinal);
            var wiredDevices = new HashSet<string>(StringComparer.Ordinal);
            foreach (var point in wireEndpoints.Where(endpoint => endpoint.Owner != null &&
                !String.IsNullOrWhiteSpace(endpoint.DeviceTag)).GroupBy(endpoint => endpoint.ObjectId).Select(group => group.First()))
            {
                string name;
                if (!names.TryGetValue(point.ObjectId, out name))
                    name = PhysicalDeviceName(point.Owner,
                        IsAuxiliaryMacroPin(point.Symbol, point.Owner.IsMainFunction, point.Owner.Pins.Length));
                wiredDevices.Add(name);
            }
            var reservedDevices = new HashSet<string>(devices.Where(device => IsExplicitlyReservedDevice(device.function))
                .Select(device => device.name), StringComparer.Ordinal);
            var open = new List<ElectricalPoint>();
            var unusedAuxiliary = new List<ElectricalPoint>();
            var auxiliaryExemptions = new HashSet<string>(StringComparer.Ordinal);
            var floating = new List<object>();
            foreach (var device in devices)
            {
                var function = device.function;
                bool wiredDevice = wiredDevices.Contains(device.name);
                if (!wiredDevice && reservedDevices.Contains(device.name))
                {
                    if (device.auxiliary) auxiliaryExemptions.Add(Id(function));
                    continue;
                }
                var required = function.Pins.Select((pin, index) => new { pin, index })
                    .Where(row => RequiresElectricalPin(function, row.pin, row.index)).ToArray();
                bool diagnosticOnly = device.auxiliary && wiredDevice;
                var missing = required.Where(row => !connectedPins.Contains(PinKey(function, row.index))).Select(row =>
                    MakePoint(function, row.pin, row.index, diagnosticOnly ? "unusedAuxiliaryPin" : "openPin")).ToArray();
                if (diagnosticOnly)
                {
                    unusedAuxiliary.AddRange(missing);
                    if (missing.Length != 0) auxiliaryExemptions.Add(Id(function));
                    continue;
                }
                open.AddRange(missing);
                if (!wiredDevice && missing.Length > 0 && missing.Length == required.Length)
                    floating.Add(new { device = Device(function), requiredPins = required.Length });
            }

            var drawings = pages.Where(page => !IsCoverOrIndex(page)).ToArray();
            var frames = new Dictionary<string, PageFrameEvidence>(StringComparer.Ordinal);
            var physicalFunctions = new HashSet<string>(circuitFunctions.Select(Id), StringComparer.Ordinal);
            var outOfFrame = new List<object>();
            var unavailableFrames = new List<object>();
            var unreadablePlacements = new List<object>();
            foreach (var page in drawings.Where(item => item.ReportBlock == null || IsPanelDrawing(item)))
            {
                bool panelDrawing = IsPanelDrawing(page);
                var placements = page.AllPlacements.Where(item => item.IsValid && item.IsPlaced && !(item is MacroBox)).ToArray();
                var frame = ReadPageFrame(page, placements.OfType<Function>()
                    .Any(function => physicalFunctions.Contains(Id(function))));
                frames.Add(page.Name, frame);
                if (frame.Bounds == null)
                {
                    if (placements.Length > 0) unavailableFrames.Add(frame.Report());
                    continue;
                }
                foreach (var item in placements)
                {
                    Bounds shape;
                    try { shape = Bounds.Of(item.GetBoundingBox()); }
                    catch (BaseException) { shape = null; }
                    catch (InvalidOperationException) { shape = null; }
                    var function = item as Function;
                    bool physicalFunction = function != null && physicalFunctions.Contains(Id(function));
                    if (shape == null)
                    {
                        if (physicalFunction || (panelDrawing &&
                            (item is G.Line || item is G.PolyLine || item is G.Rectangle || item is G.Text)))
                            unreadablePlacements.Add(new { page = page.Name, objectId = Id(item),
                                deviceTag = function == null ? null : function.Name,
                                symbol = function == null ? null : Symbol(function), kind = item.GetType().Name });
                        continue;
                    }
                    bool useDrawingBounds = physicalFunction && frame.DrawingBounds != null;
                    Bounds limit = useDrawingBounds ? frame.DrawingBounds : frame.Bounds;
                    double left = Math.Max(0, (limit.Left - shape.Left) / frame.UnitsPerMm);
                    double bottom = Math.Max(0, (limit.Bottom - shape.Bottom) / frame.UnitsPerMm);
                    double right = Math.Max(0, (shape.Right - limit.Right) / frame.UnitsPerMm);
                    double top = Math.Max(0, (shape.Top - limit.Top) / frame.UnitsPerMm);
                    if (Math.Max(Math.Max(left, bottom), Math.Max(right, top)) > GeometryToleranceMm)
                        outOfFrame.Add(new { page = page.Name, objectId = Id(item), kind = item.GetType().Name,
                            deviceTag = function == null ? null : function.Name,
                            symbol = function == null ? null : Symbol(function),
                            bounds = shape.Report(), frameBounds = limit.Report(), outerFrameBounds = frame.Bounds.Report(),
                            boundarySource = useDrawingBounds ? frame.DrawingBoundsSource : frame.OriginSource,
                            overhangMm = new { left, bottom, right, top } });
                }
            }

            return new CircuitGeometryAudit {
                OpenDevicePins = open.Select(p => p.Report()).ToArray(), FloatingFunctions = floating.ToArray(),
                UnusedAuxiliaryPins = unusedAuxiliary.Select(p => p.Report()).ToArray(),
                UnusedAuxiliaryObjectIds = auxiliaryExemptions,
                OutOfFramePlacements = outOfFrame.ToArray(), NearMissPins = NearMisses(open.ToArray(), wireEndpoints, frames),
                MissingPageTitles = drawings.Where(page => String.IsNullOrWhiteSpace(Read(() => page.Properties.PAGE_NOMINATIOMN)))
                    .Select(page => new { page = page.Name, type = page.PageType.ToString() }).ToArray(),
                Multiple24VSupplies = MultiplePowerSupplies(circuitFunctions, wires),
                UnavailablePageFrames = unavailableFrames.ToArray(), UnreadablePlacementBounds = unreadablePlacements.ToArray()
            };
        }

        // The links are required project storage descriptors, unlike transient .lck table locks.
        private static readonly Dictionary<string, string> EmbeddedStorageLinks = new Dictionary<string, string>(
            StringComparer.OrdinalIgnoreCase) { { ".slk", ".sdb" }, { ".flk", ".fdb" }, { ".xlk", ".xdb" } };

        private static IEnumerable<string> SnapshotDataFiles(string database)
        {
            if ((File.GetAttributes(database) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("A native geometry snapshot must use direct database directories.");
            foreach (var path in Directory.EnumerateFileSystemEntries(database))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("A native geometry snapshot cannot follow reparse points.");
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    foreach (var child in SnapshotDataFiles(path))
                        yield return child;
                }
                else if (!String.Equals(Path.GetExtension(path), ".lck", StringComparison.OrdinalIgnoreCase))
                    yield return path;
            }
        }

        private static string[] SnapshotPaths(string source)
        {
            return new[] { source }.Concat(SnapshotDataFiles(Path.ChangeExtension(source, ".edb"))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)).ToArray();
        }

        private static Tuple<long, DateTime> SnapshotStamp(string path)
        {
            var info = new FileInfo(path);
            return Tuple.Create(info.Length, info.LastWriteTimeUtc);
        }

        private static void VerifySnapshotPaths(string source, string[] paths, Tuple<long, DateTime>[] stamps)
        {
            var current = SnapshotPaths(source);
            if (!paths.SequenceEqual(current, StringComparer.OrdinalIgnoreCase) ||
                !stamps.SequenceEqual(paths.Select(SnapshotStamp)))
                throw new IOException("The source project changed during snapshot capture. Retry with an idle project copy.");
        }

        private static string ReadStorageLink(FileStream input)
        {
            string reference;
            using (var link = new StreamReader(input, Encoding.UTF8, true, 1024, true))
                reference = link.ReadLine();
            input.Position = 0;
            return reference;
        }

        private static void CheckStorageDescriptor(FileStream input, string path, string expectedExtension)
        {
            string reference = ReadStorageLink(input);
            if (String.IsNullOrWhiteSpace(reference) ||
                !String.Equals(reference, Path.GetFileName(reference), StringComparison.Ordinal) ||
                !String.Equals(Path.GetExtension(reference), expectedExtension, StringComparison.OrdinalIgnoreCase) ||
                !Directory.Exists(Path.Combine(Path.GetDirectoryName(path), reference)))
                throw new InvalidDataException("A geometry snapshot requires local embedded storage: " + Path.GetFileName(path));
        }

        private static string CopyGeometrySnapshot(string source, string directory)
        {
            string sourceRoot = Path.GetDirectoryName(source).TrimEnd(Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string target = Path.Combine(directory, Path.GetFileName(source));
            string[] paths = SnapshotPaths(source);
            var stamps = paths.Select(SnapshotStamp).ToArray();
            var readers = new List<FileStream>();
            try
            {
                foreach (string path in paths)
                    readers.Add(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
                        FileOptions.SequentialScan));
                VerifySnapshotPaths(source, paths, stamps);

                // Retain the descriptor and the companion path literally. A redirected descriptor could reopen the source.
                string expected = Path.GetFileName(Path.ChangeExtension(source, ".edb"));
                if (!String.Equals(ReadStorageLink(readers[0]), expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Use a standard project descriptor referring to its adjacent .edb directory.");
                for (int i = 0; i < paths.Length; ++i)
                {
                    string companionExtension;
                    if (EmbeddedStorageLinks.TryGetValue(Path.GetExtension(paths[i]), out companionExtension))
                        CheckStorageDescriptor(readers[i], paths[i], companionExtension);
                    string destination = Path.Combine(directory, paths[i].Substring(sourceRoot.Length));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    using (var writer = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        readers[i].CopyTo(writer);
                }
                VerifySnapshotPaths(source, paths, stamps);
            }
            finally
            {
                foreach (var reader in readers) reader.Dispose();
            }
            return target;
        }

        private static int ProbeGeometry(ProjectManager manager, string input, string output,
            Dictionary<string, string> options, string version)
        {
            string pageName = Option(options, "--page");
            string library = Option(options, "--library");
            string symbol = Option(options, "--symbol");
            string requestedVariant = Option(options, "--variant");
            int variant = 0;
            bool withSymbol = library != null || symbol != null || requestedVariant != null;
            if (withSymbol && (library == null || symbol == null || (requestedVariant != null &&
                (!Int32.TryParse(requestedVariant, NumberStyles.None, CultureInfo.InvariantCulture, out variant) || variant < 0 || variant > 7))))
                throw new ArgumentException("Supply --library and --symbol, and optionally --variant 0-7.");

            string scratch = Path.Combine(Path.GetTempPath(), "eplan-geometry-" + Guid.NewGuid().ToString("N"));
            EnsureOutputOutsideDatabase(Path.Combine(scratch, Path.GetFileName(input)));
            Directory.CreateDirectory(scratch);
            try
            {
                string copied = CopyGeometrySnapshot(input, scratch);
                object[] pages;
                bool passed;
                string projectName;
                var snapshot = manager.OpenProject(copied, ProjectManager.OpenMode.ReadOnly, false);
                if (snapshot == null || !snapshot.IsValid)
                    throw new InvalidOperationException("EPLAN did not open the geometry snapshot.");
                try
                {
                    if (!snapshot.IsReadOnly)
                        throw new InvalidOperationException("EPLAN did not open the geometry snapshot read-only.");
                    projectName = snapshot.ProjectName;
                    var selected = SelectPages(snapshot.Pages.Where(page => page.IsValid).ToArray(),
                        pageName == null ? new string[0] : new[] { pageName });
                    if (selected.Length == 0)
                        throw new InvalidOperationException("The seed contains no pages to probe.");
                    var frames = selected.Select(page => ReadPageFrame(page, true)).ToArray();
                    passed = frames.Any(frame => frame.Bounds != null) &&
                        frames.All(frame => frame.Bounds != null || (pageName == null && IsCoverOrIndex(frame.Page)));
                    pages = frames.Select(frame => frame.Report()).ToArray();
                }
                finally { snapshot.Close(); }

                object variantGeometry = withSymbol ? ProbeSymbolVariant(manager, copied, library, symbol, variant) : null;
                WriteProjectReport(output, "probe-geometry", version, projectName, true, new {
                    passed, pages, symbolVariant = variantGeometry, sourceProjectReadOnly = true,
                    sourceProjectOpened = false, inspectedSnapshot = true,
                    previewIsolation = withSymbol ? "temporaryProjectCopy" : null
                });
                return passed ? 0 : 2;
            }
            finally { Directory.Delete(scratch, true); }
        }

        private static object ProbeSymbolVariant(ProjectManager manager, string snapshot, string library, string symbol, int index)
        {
            var preview = OpenWritableProject(manager, snapshot);
            try
            {
                var page = new Page();
                page.Create(preview, DocumentTypeManager.DocumentType.Circuit, new PagePropertyList());
                var variant = EplanApiToolkit.SymbolVariantCache.Get(preview, library, symbol, index);
                var placement = SymbolReference.Create(variant, page);
                placement.Location = new PointD(0, 0);
                Bounds bounds = Bounds.Of(placement.GetBoundingBox());
                if (bounds == null)
                    throw new InvalidOperationException("EPLAN did not return the preview symbol bounding box.");
                var points = variant.ConnectionPoints.Select(point => new {
                    index = point.Index, offset = Coordinates(point.Location),
                    direction = Convert.ToString(point.Direction, CultureInfo.InvariantCulture)
                }).ToArray();
                return new { library = variant.SymbolLibraryName, symbol = variant.SymbolName,
                    variant = variant.VariantNr, bounds = bounds.Report(), pinOffsets = points };
            }
            finally { preview.Close(); }
        }
    }
}
