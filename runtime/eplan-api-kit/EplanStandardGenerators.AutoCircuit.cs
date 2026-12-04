using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;

namespace EplanEngineering.Runtime
{
    public static partial class EplanStandardGenerators
    {
        private static void AutoCircuit(Drawing drawing)
        {
            var spec = drawing.Spec.Value;
            var topology = Object(spec, "circuitTopology");
            var placements = Table(spec, "placements").ToDictionary(row => Required(row, "id"), StringComparer.Ordinal);
            var routes = Table(topology, "routes").ToArray();
            var valves = Table(topology, "valveCables").ToArray();
            var rails = Table(topology, "distributionRails").ToDictionary(row => Required(row, "id"), StringComparer.Ordinal);
            if (Table(spec, "wireRoutes").Any() || Table(spec, "valveCables").Any() ||
                placements.Values.Any(row => new[] { "x", "y", "box", "partLabel", "pinLabel", "functionLabel" }.Any(key => Has(row, key))))
                throw new ArgumentException("A native automatic circuit accepts verified devices and electrical topology without manual locations.");
            // XDP/TDEF carries the strip identity, not a conductor. Fit its caption
            // against the real terminal positions after routing is complete.
            foreach (string id in placements.Where(p => IsTerminalStripDefinitionRow(p.Value)).Select(p => p.Key).ToArray())
                placements.Remove(id);
            if (placements.Count == 0 || (routes.Length == 0 && valves.Length == 0 && rails.Count == 0) ||
                routes.Any(route => Has(route, "corners")) ||
                valves.Any(valve => new[] { "x", "topY", "bottomY" }.Any(key => Has(valve, key))))
                throw new ArgumentException("Supply reviewed actual endpoints for each electrical connection.");
            if (valves.Length != 0 && drawing.Spec.Section != "fieldPages")
                throw new ArgumentException("Coordinate-free two-core valve cable definitions belong on field pages.");
            if (rails.Count != 0 && drawing.Spec.Section == "safetyPages")
                throw new ArgumentException("Keep the verified safety channel routes physically separate.");
            if (drawing.Spec.Section == "safetyPages")
            {
                Required(topology, "safetyEvidence");
                if (routes.Select(route => Required(route, "channel")).Distinct(StringComparer.Ordinal).Count() < 2)
                    throw new ArgumentException("Safety auto layout needs separate verified circuits for at least two channels.");
            }

            var railRoutes = rails.Values.SelectMany(rail => Table(rail, "branches").Select(branch => new Dictionary<string, object> {
                { "from", Object(rail, "feed") }, { "to", branch }
            }));
            var allRoutes = routes.Concat(valves.SelectMany(valve => new[] { Object(valve, "upper"), Object(valve, "lower") }))
                .Concat(railRoutes).ToArray();
            var from = allRoutes.Select(route => Required(Object(route, "from"), "id")).ToArray();
            var to = allRoutes.Select(route => Required(Object(route, "to"), "id")).ToArray();
            if (from.Concat(to).Any(id => !placements.ContainsKey(id)) ||
                !new HashSet<string>(from.Concat(to), StringComparer.Ordinal).SetEquals(placements.Keys))
                throw new ArgumentException("Every placed device must be present in the reviewed wiring topology.");
            var rows = CircuitDeviceRows(topology, placements.Keys, from, to);
            var area = ReadPowerArea(drawing.Page);
            double coverage = rows.Length < 4 ? .63 : .70;
            double gapY = rows.Length < 2 ? 0 : (area.Top - area.Bottom) * coverage / (rows.Length - 1);
            int maxColumns = rows.Max(row => row.Length);
            double gapX = maxColumns < 2 ? 0 : Math.Min(48, (area.Right - area.Left) * .77 / (maxColumns - 1));
            if ((rows.Length > 1 && gapY < 7 * area.Grid) || (maxColumns > 1 && gapX < 5 * area.Grid))
                throw new ArgumentException("Split the circuit before laying out devices in the measured frame.");
            // Reserve left-side room for native device captions and the longer cable metadata stack.
            double centerX = (area.Left + area.Right) / 2 + (valves.Length == 0 ? 3 : 5) * area.Grid;
            for (int row = 0; row < rows.Length; row++)
            {
                var anchors = new Dictionary<string, PointD>(StringComparer.Ordinal);
                double y = area.Snap((area.Top + area.Bottom) / 2 + ((rows.Length - 1) / 2.0 - row) * gapY);
                for (int column = 0; column < rows[row].Length; column++)
                {
                    double x = area.Snap(centerX + (column - (rows[row].Length - 1) / 2.0) * gapX);
                    anchors.Add(rows[row][column], new PointD(x, y));
                }
                bool sourceRow = rows[row].Any(id => from.Contains(id));
                PlacePowerRows(drawing, placements, anchors, area, sourceRow);
            }

            var nativeEndpoints = new HashSet<string>(StringComparer.Ordinal);
            // Fixed cable crossings occupy their real conductors before bus lanes are selected.
            foreach (var valve in valves)
            {
                Required(valve, "pinEvidence");
                var upstairs = Object(valve, "upper");
                var downstairs = Object(valve, "lower");
                var a = CircuitEndpoint(drawing, Object(upstairs, "from"), nativeEndpoints);
                var b = CircuitEndpoint(drawing, Object(upstairs, "to"), nativeEndpoints);
                var c = CircuitEndpoint(drawing, Object(downstairs, "from"), nativeEndpoints);
                var d = CircuitEndpoint(drawing, Object(downstairs, "to"), nativeEndpoints);
                if (!Near(a.Point.X, b.Point.X) || !Near(a.Point.X, c.Point.X) || !Near(a.Point.X, d.Point.X) ||
                    a.Point.Y <= b.Point.Y || b.Point.Y <= c.Point.Y || c.Point.Y <= d.Point.Y ||
                    PinDirection(a) != PinBase.Directions.Down || PinDirection(c) != PinBase.Directions.Down ||
                    PinDirection(b) != PinBase.Directions.Up || PinDirection(d) != PinBase.Directions.Up)
                    throw new ArgumentException("A two-core valve cable needs two independent vertical legs on the reviewed cable drawing lane.");
                var fitted = new Dictionary<string, object>(valve, StringComparer.Ordinal) {
                    { "x", a.Point.X }, { "topY", (a.Point.Y + b.Point.Y) / 2 }, { "bottomY", (c.Point.Y + d.Point.Y) / 2 }
                };
                PlaceValveCable(drawing, fitted);
            }
            foreach (var rail in rails)
                PlaceCircuitDistribution(drawing, area, rail.Key, rail.Value, nativeEndpoints);
            var routeEvidence = new List<object>();
            var sharedRoutes = new HashSet<int>();
            int inferredRails = drawing.Spec.Section == "safetyPages" ? 0 :
                PlaceSharedCircuitBuses(drawing, area, routes, nativeEndpoints, sharedRoutes, routeEvidence);
            for (int index = 0; index < routes.Length; index++)
            {
                if (sharedRoutes.Contains(index)) continue;
                var route = routes[index];
                var start = CircuitEndpoint(drawing, Object(route, "from"), nativeEndpoints);
                var end = CircuitEndpoint(drawing, Object(route, "to"), nativeEndpoints);
                var vertices = AutoCircuitRoute(drawing, area, start, end);
                NativePath(drawing, vertices);
                string number = Name(route, "number");
                if (number.Length != 0)
                    PlaceWireNumber(drawing, start.Symbol, start.Index, end.Symbol, end.Index, number,
                        new PointD((vertices[0].X + vertices[1].X) / 2, (vertices[0].Y + vertices[1].Y) / 2));
                string net = "circuit-" + index.ToString(Invariant);
                TrackAutoNet(drawing, start, net);
                TrackAutoNet(drawing, end, net);
                Expect(drawing, start.Symbol, start.Index, end.Symbol, end.Index);
                routeEvidence.Add(new { from = start.Id, fromPin = start.Name, to = end.Id, toPin = end.Name,
                    points = vertices.Select(point => new { x = point.X, y = point.Y }).ToArray() });
            }
            foreach (var placement in drawing.Page.AllFirstLevelPlacements)
                foreach (var position in placement.GetBoundingBox())
                    area.RequireInside(position);
            drawing.LayoutEvidence = new { mode = "auto", family = drawing.Spec.Section, frame = area.Frame, grid = area.Grid,
                routes = routeEvidence.ToArray(), valveCables = valves.Length, distributionRails = rails.Count + inferredRails,
                pendingArticles = PendingArticleIds(drawing, placements),
                expectedConnections = drawing.ExpectedConnections.Count };
        }

        private sealed class CircuitBusLeg
        {
            public PowerPin Feed, Tap;
            public IDictionary<string, object> Route;
            public int Index;
        }

        // A repeated native pin in the reviewed routes is an electrical junction.
        // Captions, equipment type, device identity alone and safety channel names never join nets.
        private static int PlaceSharedCircuitBuses(Drawing drawing, PowerArea area, IDictionary<string, object>[] routes,
            HashSet<string> used, HashSet<int> shared, List<object> evidence)
        {
            var ends = new List<CircuitBusLeg>();
            for (int index = 0; index < routes.Length; index++)
            {
                var route = routes[index];
                var start = ReadCircuitEndpoint(drawing, Object(route, "from"));
                var end = ReadCircuitEndpoint(drawing, Object(route, "to"));
                if (Key(start.Symbol, start.Index) == Key(end.Symbol, end.Index))
                    throw new ArgumentException("A wire cannot connect a native pin to itself: " + start.Id + ".");
                ends.Add(new CircuitBusLeg { Feed = start, Tap = end, Route = route, Index = index });
                ends.Add(new CircuitBusLeg { Feed = end, Tap = start, Route = route, Index = index });
            }
            int count = 0;
            foreach (var group in ends.GroupBy(leg => Key(leg.Feed.Symbol, leg.Feed.Index), StringComparer.Ordinal)
                .Where(group => group.Count() > 1))
            {
                var legs = group.ToArray();
                if (legs.Select(leg => Name(leg.Route, "channel")).Distinct(StringComparer.Ordinal).Count() > 1 ||
                    legs.Any(leg => shared.Contains(leg.Index)))
                    throw new ArgumentException("Name an explicit verified distribution for a branched net; keep channel pins separate.");
                string net = "circuit-bus:" + group.Key;
                var feed = legs[0].Feed;
                ReserveCircuitPin(feed, used);
                foreach (var leg in legs) ReserveCircuitPin(leg.Tap, used);
                var paths = PlaceCircuitBus(drawing, area, net, feed, legs.Select(leg => leg.Tap).ToArray());
                for (int i = 0; i < legs.Length; i++)
                {
                    var leg = legs[i];
                    var path = paths[i + 1]; // branch pin to trunk
                    string number = Name(leg.Route, "number");
                    if (number.Length != 0)
                    {
                        var top = path[path.Length - 1];
                        var bottom = path[path.Length - 2];
                        PlaceWireNumber(drawing, feed.Symbol, feed.Index, leg.Tap.Symbol, leg.Tap.Index, number,
                            new PointD(top.X, (bottom.Y + top.Y) / 2), Name(leg.Route, "color"),
                            Has(leg.Route, "crossSectionMm2") ? (double?)Positive(leg.Route, "crossSectionMm2") : null);
                    }
                    shared.Add(leg.Index);
                    evidence.Add(new { from = Required(Object(leg.Route, "from"), "id"),
                        fromPin = Required(Object(leg.Route, "from"), "pin"), to = Required(Object(leg.Route, "to"), "id"),
                        toPin = Required(Object(leg.Route, "to"), "pin"), bus = net,
                        tap = new { x = path.Last().X, y = path.Last().Y } });
                }
                count++;
            }
            return count;
        }

        private static void PlaceCircuitDistribution(Drawing drawing, PowerArea area, string key,
            IDictionary<string, object> rail, HashSet<string> used)
        {
            Required(rail, "railEvidence");
            var feed = CircuitEndpoint(drawing, Object(rail, "feed"), used);
            var taps = Table(rail, "branches").Select(branch => CircuitEndpoint(drawing, branch, used)).ToArray();
            if (taps.Length == 0) throw new ArgumentException("Distribution rail has no branch: " + key + ".");
            if (taps.Length > 1)
                PlaceCircuitBus(drawing, area, "declared-rail:" + key, feed, taps);
            else
            {
                NativePath(drawing, AutoCircuitRoute(drawing, area, feed, taps[0]));
                TrackAutoNet(drawing, feed, "declared-rail:" + key);
                TrackAutoNet(drawing, taps[0], "declared-rail:" + key);
                Expect(drawing, feed.Symbol, feed.Index, taps[0].Symbol, taps[0].Index);
            }
        }

        // All taps get their own vertical drop onto one horizontal conductor. Try the
        // midpoint first, then neighbouring grid lanes; leave earlier nets and cables clear.
        private static PointD[][] PlaceCircuitBus(Drawing drawing, PowerArea area, string net, PowerPin feed, PowerPin[] taps)
        {
            var pins = new[] { feed }.Concat(taps).ToArray();
            var busPins = new HashSet<string>(pins.Select(pin => Key(pin.Symbol, pin.Index)), StringComparer.Ordinal);
            var otherPins = new List<PointD>();
            foreach (var symbol in drawing.Functions.Values)
            {
                var function = symbol as Function;
                int count = function != null ? function.Pins.Length : (symbol is InterruptionPoint ? 1 : 0);
                for (int i = 0; i < count; i++)
                    if (!busPins.Contains(Key(symbol, i))) otherPins.Add(AbsolutePin(symbol, i));
            }
            double low = area.Bottom, high = area.Top;
            foreach (var pin in pins)
            {
                area.RequireInside(pin.Point);
                var facing = PinDirection(pin);
                if (facing == PinBase.Directions.Up) low = Math.Max(low, pin.Point.Y + area.Grid);
                if (facing == PinBase.Directions.Down) high = Math.Min(high, pin.Point.Y - area.Grid);
            }
            var lanes = Enumerable.Range(0, 1 + (int)Math.Floor((area.Top - area.Bottom) / area.Grid))
                .Select(i => area.Grid * (Math.Ceiling(low / area.Grid) + i)).TakeWhile(y => y <= high)
                .OrderBy(y => Math.Abs(y - (feed.Point.Y + taps.Average(t => t.Point.Y)) / 2));
            foreach (double y in lanes)
            {
                // A centred feed and middle tap can be collinear. Offset only the
                // incoming lead so each junction has three ways; never move equipment.
                foreach (int shift in new[] { 0, -1, 1, -2, 2 })
                {
                    var paths = pins.Select((pin, index) => CircuitBusLead(pin, area, y, index == 0 ? shift : 0)).ToArray();
                    if (paths.Any(path => path.Length < 2)) continue;
                    var ordered = paths.OrderBy(path => path.Last().X).ToArray();
                    var left = ordered.First().Last();
                    var right = ordered.Last().Last();
                    if (ordered.Skip(1).Where((path, i) => Near(path.Last().X, ordered[i].Last().X)).Any() ||
                        !ClearCircuitBus(drawing, area, ordered, left, right, otherPins)) continue;
                    NativePath(drawing, new[] { left, right });
                    for (int i = 0; i < ordered.Length; i++)
                    {
                        var path = ordered[i];
                        var tap = path.Last();
                        NativePath(drawing, path);
                        bool above = path[path.Length - 2].Y > y;
                        if (i == 0 || i == ordered.Length - 1)
                            EplanSchematicDsl.AddCorner(drawing.Page, tap, i == 0, above);
                        else EplanSchematicDsl.AddTee(drawing.Page, tap,
                            above ? EplanSchematicDsl.TeeStem.Up : EplanSchematicDsl.TeeStem.Down);
                    }
                    foreach (var pin in pins) TrackAutoNet(drawing, pin, net);
                    foreach (var tap in taps) Expect(drawing, feed.Symbol, feed.Index, tap.Symbol, tap.Index);
                    return paths;
                }
            }
            throw new ArgumentException("No clear horizontal bus with separate taps fits " + feed.Id + "/" + feed.Name +
                ". Check pin facings, branch columns and the ordered device rows.");
        }

        private static PointD[] CircuitBusLead(PowerPin pin, PowerArea area, double y, int shift)
        {
            bool vertical;
            var lead = CircuitLead(pin, area.Grid, out vertical);
            if (Math.Abs(pin.Point.Y - y) < area.Grid - .001) return new PointD[0];
            if (vertical && shift == 0) return new[] { pin.Point, new PointD(pin.Point.X, y) };
            double x = lead.X + shift * area.Grid;
            if (!vertical)
            {
                if ((x - pin.Point.X) * (lead.X - pin.Point.X) <= 0) return new PointD[0];
                return new[] { pin.Point, new PointD(x, pin.Point.Y), new PointD(x, y) };
            }
            double bend = area.Snap((pin.Point.Y + y) / 2);
            if (bend <= Math.Min(y, pin.Point.Y) || bend >= Math.Max(y, pin.Point.Y)) return new PointD[0];
            return new[] { pin.Point, new PointD(pin.Point.X, bend), new PointD(x, bend), new PointD(x, y) };
        }

        private static bool ClearCircuitBus(Drawing drawing, PowerArea area, PointD[][] paths, PointD left, PointD right,
            List<PointD> otherPins)
        {
            var reserved = new List<Tuple<PointD, PointD>>(drawing.PathSegments);
            if (otherPins.Any(p => OnCircuitSegment(p, left, right)) ||
                reserved.Any(s => CircuitSegmentsTouch(left, right, s.Item1, s.Item2))) return false;
            foreach (var path in paths)
            {
                if (path.Any(p => p.X < area.Left || p.X > area.Right || p.Y < area.Bottom || p.Y > area.Top))
                    return false;
                var lead = path.Skip(1).Select((end, i) => Tuple.Create(path[i], end)).ToArray();
                if (lead.Any(segment => otherPins.Any(p => OnCircuitSegment(p, segment.Item1, segment.Item2)) || reserved.Any(s =>
                    CircuitSegmentsTouch(segment.Item1, segment.Item2, s.Item1, s.Item2)))) return false;
                reserved.AddRange(lead);
            }
            return true;
        }

        private static bool CircuitSegmentsTouch(PointD a, PointD b, PointD c, PointD d)
        {
            return InteriorCrosses(a, b, c, d) || OnCircuitSegment(a, c, d) || OnCircuitSegment(b, c, d) ||
                OnCircuitSegment(c, a, b) || OnCircuitSegment(d, a, b);
        }

        private static string[][] CircuitDeviceRows(IDictionary<string, object> topology, IEnumerable<string> ids,
            string[] from, string[] to)
        {
            string[][] rows;
            var declared = Has(topology, "deviceRows") ? topology["deviceRows"] as IDictionary<string, object> : null;
            if (declared != null)
                rows = new[] { Values(declared, "upper").Select(Describe).ToArray(), Values(declared, "lower").Select(Describe).ToArray() };
            else
                rows = Table(topology, "deviceRows").Select(row => Values(row, "deviceIds").Select(Describe).ToArray()).ToArray();
            if (rows.Length == 0)
            {
                var discovered = new List<string[]>();
                var remaining = new HashSet<string>(ids, StringComparer.Ordinal);
                while (remaining.Count != 0)
                {
                    var targets = new HashSet<string>(to.Where((id, index) => remaining.Contains(from[index])), StringComparer.Ordinal);
                    var top = ids.Where(id => remaining.Contains(id) && !targets.Contains(id)).ToArray();
                    if (top.Length == 0)
                        throw new ArgumentException("Specify deviceRows for a reviewed circuit with return paths or cycles.");
                    discovered.Add(top);
                    remaining.ExceptWith(top);
                }
                rows = discovered.ToArray();
            }
            var all = rows.SelectMany(row => row).ToArray();
            if (rows.Any(row => row.Length == 0) || all.Distinct(StringComparer.Ordinal).Count() != all.Length ||
                !new HashSet<string>(all, StringComparer.Ordinal).SetEquals(ids))
                throw new ArgumentException("Every actual schematic placement must appear in one ordered device row.");
            return rows;
        }

        private static PowerPin CircuitEndpoint(Drawing drawing, IDictionary<string, object> endpoint, HashSet<string> used)
        {
            var pin = ReadCircuitEndpoint(drawing, endpoint);
            ReserveCircuitPin(pin, used);
            return pin;
        }

        private static void ReserveCircuitPin(PowerPin pin, HashSet<string> used)
        {
            if (!used.Add(Key(pin.Symbol, pin.Index)))
                throw new ArgumentException("A native pin belongs to more than one physical net: " + pin.Id + "/" + pin.Name + ".");
        }

        private static PowerPin ReadCircuitEndpoint(Drawing drawing, IDictionary<string, object> endpoint)
        {
            string id = Required(endpoint, "id"), pin = Required(endpoint, "pin");
            SymbolReference symbol;
            if (!drawing.Functions.TryGetValue(id, out symbol))
                throw new ArgumentException("Native endpoint was not placed: " + id + ".");
            int index = PinIndex(symbol, endpoint);
            return new PowerPin { Id = id, Name = pin, Symbol = symbol, Index = index, Point = AbsolutePin(symbol, index) };
        }

        private static PinBase.Directions PinDirection(PowerPin pin)
        {
            var function = pin.Symbol as Function;
            return function == null ? pin.Symbol.SymbolVariant.ConnectionPoints[pin.Index].Direction : function.Pins[pin.Index].Direction;
        }

        private static PointD CircuitLead(PowerPin pin, double grid, out bool vertical)
        {
            var direction = PinDirection(pin);
            vertical = direction == PinBase.Directions.Up || direction == PinBase.Directions.Down;
            if (vertical)
                return new PointD(pin.Point.X, pin.Point.Y + (direction == PinBase.Directions.Up ? grid : -grid));
            if (direction != PinBase.Directions.Left && direction != PinBase.Directions.Right)
                throw new ArgumentException("Unsupported native pin direction for " + pin.Id + ".");
            return new PointD(pin.Point.X + (direction == PinBase.Directions.Right ? grid : -grid), pin.Point.Y);
        }

        private static PointD[] AutoCircuitRoute(Drawing drawing, PowerArea area, PowerPin first, PowerPin last)
        {
            bool firstVertical, lastVertical;
            PointD a = CircuitLead(first, area.Grid, out firstVertical);
            PointD b = CircuitLead(last, area.Grid, out lastVertical);
            double middle = firstVertical ? (a.Y + b.Y) / 2 : (a.X + b.X) / 2;
            var candidates = new List<PointD[]> { new[] { first.Point, last.Point } };
            if (firstVertical != lastVertical)
                candidates.Add(new[] { first.Point, firstVertical ? new PointD(a.X, b.Y) : new PointD(b.X, a.Y), last.Point });
            else
                for (int index = 0; index <= 16; index++)
                {
                    double offset = index == 0 ? 0 : ((index + 1) / 2) * (index % 2 == 0 ? 1 : -1) * area.Grid;
                    double lane = area.Snap(middle + offset);
                    candidates.Add(firstVertical
                        ? new[] { first.Point, new PointD(a.X, lane), new PointD(b.X, lane), last.Point }
                        : new[] { first.Point, new PointD(lane, a.Y), new PointD(lane, b.Y), last.Point });
                }
            var valid = candidates.Select(points => points.Where((point, index) => index == 0 ||
                !Near(point.X, points[index - 1].X) || !Near(point.Y, points[index - 1].Y)).ToArray())
                .FirstOrDefault(points => ValidCircuitRoute(drawing, area, points, a, b));
            if (valid == null)
                throw new InvalidOperationException("No clear orthogonal path joins " + first.Id + "/" + first.Name +
                    " to " + last.Id + "/" + last.Name + ". Adjust device row order or split the drawing.");
            return valid;
        }

        private static bool ValidCircuitRoute(Drawing drawing, PowerArea area, PointD[] points, PointD a, PointD b)
        {
            if (points.Length < 2 || points.Any(point => point.X < area.Left || point.X > area.Right ||
                point.Y < area.Bottom || point.Y > area.Top) || !OnCircuitSegment(a, points[0], points[1]) ||
                !OnCircuitSegment(b, points[points.Length - 2], points[points.Length - 1]))
                return false;
            for (int index = 1; index < points.Length; index++)
            {
                var start = points[index - 1];
                var end = points[index];
                if (Near(start.X, end.X) == Near(start.Y, end.Y) || drawing.PathSegments.Any(other =>
                    CircuitSegmentsTouch(start, end, other.Item1, other.Item2)))
                    return false;
            }
            return true;
        }

        private static bool OnCircuitSegment(PointD point, PointD a, PointD b)
        {
            return ((Near(a.X, b.X) && Near(point.X, a.X)) || (Near(a.Y, b.Y) && Near(point.Y, a.Y))) &&
                point.X >= Math.Min(a.X, b.X) - .001 && point.X <= Math.Max(a.X, b.X) + .001 &&
                point.Y >= Math.Min(a.Y, b.Y) - .001 && point.Y <= Math.Max(a.Y, b.Y) + .001;
        }
    }
}
