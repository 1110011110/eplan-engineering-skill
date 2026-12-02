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
            if (placements.Count == 0 || (routes.Length == 0 && valves.Length == 0 && rails.Count == 0) ||
                routes.Any(route => Has(route, "corners")) ||
                valves.Any(valve => new[] { "x", "topY", "bottomY" }.Any(key => Has(valve, key))))
                throw new ArgumentException("Supply reviewed actual endpoints for each electrical connection.");
            if (valves.Length != 0 && drawing.Spec.Section != "fieldPages")
                throw new ArgumentException("Coordinate-free two-core valve cable definitions belong on field pages.");
            if (rails.Count != 0 && drawing.Spec.Section != "acPowerPages")
                throw new ArgumentException("Declare common electrical nets only on the corresponding verified distribution page.");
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
            foreach (var rail in rails)
                PlaceCircuitDistribution(drawing, area, rail.Key, rail.Value, nativeEndpoints, from, to);
            var routeEvidence = new List<object>();
            for (int index = 0; index < routes.Length; index++)
            {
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
            foreach (var placement in drawing.Page.AllFirstLevelPlacements)
                foreach (var position in placement.GetBoundingBox())
                    area.RequireInside(position);
            drawing.LayoutEvidence = new { mode = "auto", family = drawing.Spec.Section, frame = area.Frame, grid = area.Grid,
                routes = routeEvidence.ToArray(), valveCables = valves.Length, distributionRails = rails.Count,
                pendingArticles = PendingArticleIds(drawing, placements),
                expectedConnections = drawing.ExpectedConnections.Count };
        }

        private static void PlaceCircuitDistribution(Drawing drawing, PowerArea area, string key,
            IDictionary<string, object> rail, HashSet<string> used, string[] from, string[] to)
        {
            Required(rail, "railEvidence");
            var feed = CircuitEndpoint(drawing, Object(rail, "feed"), used);
            var exits = Table(rail, "branches").Select(branch => CircuitEndpoint(drawing, branch, used))
                .OrderBy(pin => pin.Point.X).ToArray();
            if (exits.Length == 0 || PinDirection(feed) != PinBase.Directions.Down ||
                exits.Any(pin => PinDirection(pin) != PinBase.Directions.Up))
                throw new ArgumentException("Distribution needs a physically verified lower-facing source and upward-facing branches: " + key + ".");
            if (feed.Point.X > exits[0].Point.X)
            {
                if (drawing.InsertedMacros.Contains(feed.Id) || to.Contains(feed.Id) || from.Count(id => id == feed.Id) != exits.Length)
                    throw new ArgumentException("The shared source body cannot be moved to the left of its AC distribution branches: " + key + ".");
                var old = feed.Symbol.Location;
                feed.Symbol.Location = new PointD(old.X + exits[0].Point.X - feed.Point.X, old.Y);
                feed.Point = AbsolutePin(feed.Symbol, feed.Index);
            }
            area.RequireInside(feed.Point);
            double y = area.Snap((feed.Point.Y + exits.Max(pin => pin.Point.Y)) / 2);
            foreach (var exit in exits)
            {
                area.RequireInside(exit.Point);
                TrackAutoNet(drawing, exit, "ac-rail:" + key);
            }
            TrackAutoNet(drawing, feed, "ac-rail:" + key);
            PlaceComb(drawing, exits.Select(exit => new Dictionary<string, object> {
                { "rail", exit.Id }, { "railPin", exit.Name }, { "railPinIndex", exit.Index }
            }), feed.Reference(), "rail", y);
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
            string id = Required(endpoint, "id"), pin = Required(endpoint, "pin");
            SymbolReference symbol;
            if (!drawing.Functions.TryGetValue(id, out symbol))
                throw new ArgumentException("Native endpoint was not placed: " + id + ".");
            int index = PinIndex(symbol, endpoint);
            if (!used.Add(Id(symbol) + ":" + index))
                throw new ArgumentException("A native point appears on more than one wire. Supply a verified distribution rail or distinct terminals: " + id + ".");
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
                    InteriorCrosses(start, end, other.Item1, other.Item2) ||
                    OnCircuitSegment(other.Item1, start, end) || OnCircuitSegment(other.Item2, start, end) ||
                    OnCircuitSegment(start, other.Item1, other.Item2) || OnCircuitSegment(end, other.Item1, other.Item2)))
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
