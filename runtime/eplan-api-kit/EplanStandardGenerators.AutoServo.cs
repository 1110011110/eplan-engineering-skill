using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanStandardGenerators
    {
        private static void AutoServo(Drawing drawing)
        {
            var spec = drawing.Spec.Value;
            var harnesses = Table(spec, "harnesses").ToArray();
            var channels = Table(spec, "stoChannels").ToArray();
            var feeds = Table(spec, "brakeFeeds").Concat(OptionalRoutes(spec, "powerFeed")).ToArray();
            var network = OptionalRoutes(spec, "networkPorts");
            var laneRoutes = channels.Concat(network).ToArray();
            var rows = Table(spec, "placements").ToDictionary(row => Required(row, "id"), StringComparer.Ordinal);
            if (Has(spec, "wireRoutes") || rows.Values.Any(row => new[] { "x", "y", "box", "pinLabel", "partLabel", "functionLabel" }
                    .Any(key => Has(row, key))) || harnesses.Length == 0)
                throw new ArgumentException("Automatic servo layout requires verified harnesses without manual placement or wire geometry.");
            var strandGroups = harnesses.Select(harness => Table(harness, "strands").ToArray()).ToArray();
            var strands = strandGroups.SelectMany(group => group).ToArray();
            if (strandGroups.Any(group => group.Length < 2) || strands.Any(row => Has(row, "x")) ||
                harnesses.Any(harness => new[] { "trunkX", "topY", "bottomY" }.Any(key => Has(harness, key))) ||
                laneRoutes.Concat(feeds).Any(row => Has(row, "corners")))
                throw new ArgumentException("Provide exact harness strand identities and point-to-point safety and brake topology.");
            if (harnesses.Select(row => Required(row, "tag")).Distinct(StringComparer.Ordinal).Count() != harnesses.Length)
                throw new ArgumentException("Each reviewed servo harness needs a unique native cable tag.");
            foreach (var harness in harnesses) Required(harness, "pinEvidence");
            Required(spec, "stoEvidence");
            if (channels.Length != (Boolean(spec, "stoApplicable", true) ? 2 : 0))
                throw new ArgumentException("Declare both independent STO channels when the axis requires STO.");

            string[] strandSources = strands.Select(row => Required(Object(row, "from"), "id")).ToArray();
            string[] strandTargets = strands.Select(row => Required(Object(row, "to"), "id")).ToArray();
            string[] extraSources = laneRoutes.Concat(feeds).Select(row => Required(Object(row, "from"), "id")).ToArray();
            string[] extraTargets = laneRoutes.Concat(feeds).Select(row => Required(Object(row, "to"), "id")).ToArray();
            var endpoints = strandSources.Concat(strandTargets).Concat(extraSources).Concat(extraTargets).ToArray();
            if (endpoints.Distinct(StringComparer.Ordinal).Count() != endpoints.Length ||
                !new HashSet<string>(endpoints, StringComparer.Ordinal).SetEquals(rows.Keys))
                throw new ArgumentException("Every servo placement must be an independent endpoint of one declared strand, feed, STO or network link.");
            if (!strandSources.Contains(Required(spec, "driveId")) || !strandTargets.Contains(Required(spec, "motorId")))
                throw new ArgumentException("The reviewed harness must connect the declared drive and motor.");
            string brakeId = Name(spec, "brakeId");
            if (brakeId.Length != 0 && (!strandSources.Contains(brakeId) ||
                Array.IndexOf(strandSources, brakeId) >= Array.IndexOf(strandSources, Required(spec, "driveId"))))
                throw new ArgumentException("Order the holding brake conductors before the drive conductors.");

            var area = ReadPowerArea(drawing.Page);
            double rowSpacing = Math.Ceiling(16 / area.Grid) * area.Grid;
            double groupGap = Math.Ceiling(32 / area.Grid) * area.Grid;
            double requiredWidth = (strands.Length + laneRoutes.Length - 1) * rowSpacing + groupGap * (harnesses.Length - 1);
            if (harnesses.Length > 1 && laneRoutes.Length > 0) requiredWidth += rowSpacing;
            double start = area.Snap((area.Left + area.Right - requiredWidth) / 2 + 3 * area.Grid);
            double height = area.Top - area.Bottom;
            double deviceBoxHeight = Math.Max(18, 4 * area.Grid);
            double aboveHarness = deviceBoxHeight + (feeds.Length == 0 ? 0 : 8 * area.Grid);
            double upper = Math.Floor(Math.Min(area.Bottom + .66 * height,
                area.Top - aboveHarness - area.Grid) / area.Grid) * area.Grid;
            double lower = area.Snap(Math.Max(area.Bottom + deviceBoxHeight + area.Grid,
                Math.Min(area.Bottom + .30 * height, upper - 11 * area.Grid)));
            var upperAnchors = new Dictionary<string, PointD>(StringComparer.Ordinal);
            var lowerAnchors = new Dictionary<string, PointD>(StringComparer.Ordinal);
            int groupIndex = 0, nextGroup = strandGroups[0].Length;
            for (int index = 0; index < strands.Length + laneRoutes.Length; index++)
            {
                if (index == nextGroup && groupIndex + 1 < strandGroups.Length)
                    nextGroup += strandGroups[++groupIndex].Length;
                double x = start + index * rowSpacing + groupIndex * groupGap + (index < strands.Length ? 0 : rowSpacing);
                upperAnchors.Add(index < strands.Length ? strandSources[index] : extraSources[index - strands.Length], new PointD(x, upper));
                lowerAnchors.Add(index < strands.Length ? strandTargets[index] : extraTargets[index - strands.Length], new PointD(x, lower));
            }
            PlacePowerRows(drawing, rows, upperAnchors, area, true);
            PlacePowerRows(drawing, rows, lowerAnchors, area, false);

            var routedHarnesses = harnesses.Select((harness, index) => ResolveServoHarness(drawing, harness,
                strandGroups[index], area)).ToArray();
            foreach (var channel in laneRoutes)
            {
                var from = ReadPowerPin(drawing, Object(channel, "from"), PinBase.Directions.Down);
                var to = AlignServoPin(drawing, Object(channel, "to"), PinBase.Directions.Up, from.Point.X, area);
                if (from.Point.Y <= to.Point.Y)
                    throw new ArgumentException("The servo connection's native pins do not face each other.");
                if (network.Contains(channel))
                    PlaceServoNetworkLink(drawing, channel, from, to);
            }
            var usedFeedLanes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var feed in feeds)
            {
                string above = Required(feed, "above");
                if (!usedFeedLanes.Add(above) || !upperAnchors.ContainsKey(above) ||
                    Name(rows[above], "deviceId") != Name(rows[Required(Object(feed, "to"), "id")], "deviceId"))
                    throw new ArgumentException("A servo feed must name a unique existing conductor lane of the device receiving it.");
                var fromRef = Object(feed, "from");
                var toRef = Object(feed, "to");
                double x = upperAnchors[above].X;
                PlacePowerRows(drawing, rows, new Dictionary<string, PointD> {
                    { Required(fromRef, "id"), new PointD(x, upper + 8 * area.Grid) } }, area, true);
                PlacePowerRows(drawing, rows, new Dictionary<string, PointD> {
                    { Required(toRef, "id"), new PointD(x, upper + 4 * area.Grid) } }, area, false);
                var from = ReadPowerPin(drawing, fromRef, PinBase.Directions.Down);
                var to = AlignServoPin(drawing, toRef, PinBase.Directions.Up, from.Point.X, area);
                if (from.Point.Y <= to.Point.Y)
                    throw new ArgumentException("The brake feed's native pins do not face each other.");
                Route(drawing, feed);
            }
            try
            {
                var resolved = new Dictionary<string, object>(spec, StringComparer.Ordinal);
                resolved["harnesses"] = routedHarnesses;
                drawing.Spec.Value = resolved;
                Servo(drawing);
            }
            finally { drawing.Spec.Value = spec; }
            foreach (var harness in routedHarnesses)
            {
                var cable = drawing.Cables.SingleOrDefault(item => item.Name == drawing.Tag(Required(harness, "tag")));
                if (cable == null) continue;
                // Keep dynamic cable labels to the left of every strand designation.
                double labelX = Table(harness, "strands").Min(strand => Number(strand, "x")) - 2 * area.Grid;
                cable.SwitchLocalPropertyPlacements(true);
                var labels = cable.PropertyPlacements.Where(item => item.IsVisible)
                    .OrderBy(item => item.DisplayedProperty.AsInt).ToArray();
                double lineGap = labels.Length == 0 ? area.Grid : Math.Max(area.Grid, 1.3 * labels.Max(item => item.Height));
                for (int index = 0; index < labels.Length; index++)
                {
                    var label = labels[index];
                    label.LockObject();
                    label.IsDocked = false;
                    label.Justification = G.TextBase.JustificationType.TopRight;
                    label.Location = new PointD(labelX - cable.Location.X, ((labels.Length - 1) / 2.0 - index) * lineGap);
                }
            }
            foreach (var placement in drawing.Page.AllFirstLevelPlacements)
                foreach (var position in placement.GetBoundingBox())
                    area.RequireInside(position);
            drawing.LayoutEvidence = new { mode = "auto", frame = area.Frame, grid = area.Grid,
                strands = strands.Length, harnesses = harnesses.Length, safetyChannels = channels.Length,
                feeds = feeds.Length, networkPorts = network.Length };
        }

        private static IDictionary<string, object>[] OptionalRoutes(IDictionary<string, object> spec, string key)
        {
            if (!Has(spec, key)) return new IDictionary<string, object>[0];
            var single = spec[key] as IDictionary<string, object>;
            return single == null ? Table(spec, key).ToArray() : (Has(single, "routes")
                ? Table(single, "routes").ToArray() : new[] { single });
        }

        private static IDictionary<string, object> ResolveServoHarness(Drawing drawing, IDictionary<string, object> harness,
            IEnumerable<IDictionary<string, object>> strands, PowerArea area)
        {
            double upperPin = Double.PositiveInfinity, lowerPin = Double.NegativeInfinity;
            var fitted = new List<IDictionary<string, object>>();
            foreach (var strand in strands)
            {
                var from = ReadPowerPin(drawing, Object(strand, "from"), PinBase.Directions.Down);
                var to = AlignServoPin(drawing, Object(strand, "to"), PinBase.Directions.Up, from.Point.X, area);
                upperPin = Math.Min(upperPin, from.Point.Y);
                lowerPin = Math.Max(lowerPin, to.Point.Y);
                fitted.Add(new Dictionary<string, object>(strand, StringComparer.Ordinal) { { "x", from.Point.X } });
            }
            double upper = area.Snap(upperPin - 3 * area.Grid), lower = area.Snap(lowerPin + 3 * area.Grid);
            if (upper - lower < 3 * area.Grid)
                throw new ArgumentException("The measured servo endpoints leave insufficient space for cable " + Required(harness, "tag") + ".");
            var result = new Dictionary<string, object>(harness, StringComparer.Ordinal);
            result["strands"] = fitted.ToArray();
            result["topY"] = upper;
            result["bottomY"] = lower;
            result["trunkX"] = (Number(fitted[0], "x") + Number(fitted[1], "x")) / 2;
            return result;
        }

        private static void PlaceServoNetworkLink(Drawing drawing, IDictionary<string, object> route, PowerPin from, PowerPin to)
        {
            Required(route, "portEvidence");
            if (from.Symbol.SymbolVariant.SymbolName != "NWB1CPPO" || to.Symbol.SymbolVariant.SymbolName != "NWB1CPPO")
                throw new ArgumentException("Servo PROFINET links require verified native RJ45 endpoints.");
            var vertices = new[] { from.Point, to.Point };
            NativePath(drawing, vertices);
            NativeNetworkCable(drawing, route, drawing.Tag(Required(route, "cableTag")), Required(route, "cableType"), vertices);
            Expect(drawing, from.Symbol, from.Index, to.Symbol, to.Index);
            string core = Name(route, "core");
            drawing.ExpectedCableConnections.Add(Tuple.Create(Id(from.Symbol) + ":" + from.Index, Id(to.Symbol) + ":" + to.Index,
                drawing.Cables.Last(), core.Length == 0 ? "ETH" : core));
        }

        private static PowerPin AlignServoPin(Drawing drawing, IDictionary<string, object> reference,
            PinBase.Directions facing, double x, PowerArea area)
        {
            var pin = ReadPowerPin(drawing, reference, facing);
            if (!Near(pin.Point.X, x))
            {
                if (drawing.InsertedMacros.Contains(pin.Id))
                    throw new ArgumentException("The verified macro terminal is outside the automatic harness lane: " + pin.Id + ".");
                var origin = pin.Symbol.Location;
                pin.Symbol.Location = new PointD(origin.X + x - pin.Point.X, origin.Y);
                pin = ReadPowerPin(drawing, reference, facing);
            }
            area.RequireInside(pin.Point);
            if (!Near(pin.Point.X, x))
                throw new ArgumentException("Native servo endpoint did not align with the assigned lane: " + pin.Id + ".");
            return pin;
        }
    }
}
