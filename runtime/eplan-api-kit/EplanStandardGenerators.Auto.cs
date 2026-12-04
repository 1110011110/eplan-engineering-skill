using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanStandardGenerators
    {
        private sealed class PowerArea
        {
            public string Frame;
            public double Grid, Left, Right, Bottom, Top;

            public double Snap(double value)
            {
                return Math.Round(value / Grid, MidpointRounding.AwayFromZero) * Grid;
            }

            public void RequireInside(PointD point)
            {
                if (point.X < Left || point.X > Right || point.Y < Bottom || point.Y > Top)
                    throw new ArgumentException(String.Format(Invariant,
                        "Automatic layout point ({0:0.###}, {1:0.###}) mm exceeds the fitted plot-frame working area " +
                        "[{2:0.###}, {3:0.###}] × [{4:0.###}, {5:0.###}] mm. Use a larger approved frame or split the page.",
                        point.X, point.Y, Left, Right, Bottom, Top));
            }
        }

        private sealed class PowerPin
        {
            public string Id, Name;
            public SymbolReference Symbol;
            public int Index;
            public PointD Point;

            public IDictionary<string, object> Reference()
            {
                return new Dictionary<string, object> { { "id", Id }, { "pin", Name }, { "pinIndex", Index } };
            }
        }

        private static PowerArea ReadPowerArea(Page page)
        {
            var frame = page.PlotFrame;
            double grid = page.GridSize;
            double[] available = EplanProjectCli.VerifiedDrawingBounds(page);
            if (available == null || Double.IsNaN(grid) || Double.IsInfinity(grid) || grid <= 0)
                throw new ArgumentException("Automatic layout requires measured inner plot-frame rules and a positive native grid. Run probe-geometry and select a supported frame.");
            double margin = Math.Max(8, 2 * grid);
            var area = new PowerArea { Frame = frame.Name, Grid = grid, Left = available[0] + margin,
                Bottom = available[1] + margin, Right = available[2] - margin, Top = available[3] - margin };
            if (area.Right - area.Left < Math.Max(72, 12 * grid) || area.Top - area.Bottom < Math.Max(80, 12 * grid))
                throw new ArgumentException("The fitted plot-frame working area is too small for automatic layout.");
            return area;
        }

        private static void AutoPower(Drawing drawing)
        {
            var spec = drawing.Spec.Value;
            if (Values(spec, "wireRoutes").Any() || Object(spec, "distribution").Count != 0 ||
                Values(spec, "valveCables").Any())
                throw new ArgumentException("24 VDC auto layout takes topology only. Remove manual wireRoutes, distribution or valveCables.");
            var rows = Table(spec, "placements").ToDictionary(row => Required(row, "id"), StringComparer.Ordinal);
            if (rows.Values.Any(row => Has(row, "x") || Has(row, "y") || Has(row, "box")))
                throw new ArgumentException("24 VDC auto placements cannot contain manual x, y or box geometry.");
            foreach (string id in rows.Where(p => IsTerminalStripDefinitionRow(p.Value)).Select(p => p.Key).ToArray())
                rows.Remove(id); // Pinless strip headers are attached to the first physical terminal after placement.
            var topology = Object(spec, "powerTopology");
            var minus = Object(topology, "sourceReturn");
            var plus = Object(topology, "sourcePositive");
            var protection = Object(topology, "positiveProtection");
            var protectionIn = Object(protection, "input");
            var protectionOut = Object(protection, "output");
            var feeds = ReadPowerInputFeeds(topology);
            string minusId = Required(minus, "id"), plusId = Required(plus, "id");
            string supplyId = Required(spec, "supplyId");
            string supplyDevice = Required(rows[supplyId], "deviceId");
            bool hasDcProtection = protection.Count != 0;
            string protectorId = hasDcProtection ? Required(protectionIn, "id") : null;
            if ((!hasDcProtection && feeds.Length == 0) ||
                (hasDcProtection && (protectorId != Required(protectionOut, "id") ||
                 protectorId == minusId || protectorId == plusId || Required(protectionIn, "pin") == Required(protectionOut, "pin"))))
                throw new ArgumentException("Declare a distinct DC output protector or a reviewed input breaker feed.");
            if ((supplyId != minusId && supplyId != plusId) ||
                new[] { minusId, plusId }.Any(id => Required(rows[id], "deviceId") != supplyDevice))
                throw new ArgumentException("Both DC source terminals must belong to the designated supply device.");
            var supplyPorts = feeds.Select(feed => Required(Object(feed, "supplyInput"), "id")).Distinct().ToArray();
            var macroPorts = new HashSet<string>(new[] { minusId, plusId }.Distinct().SelectMany(id => Table(rows[id], "macroPorts"))
                .Select(port => Required(port, "id")), StringComparer.Ordinal);
            if (supplyPorts.Any(id => rows.ContainsKey(id) ? Required(rows[id], "deviceId") != supplyDevice : !macroPorts.Contains(id)))
                throw new ArgumentException("Each breaker feed must end at the designated supply device or a declared native macro port.");
            if (rows.Values.Count(row => Name(row, "role") == "supply") > 1)
                throw new ArgumentException("One 24 V power source is allowed per page.");
            var branches = Table(spec, "branches").OrderBy(row => Integer(row, "number", 0))
                .ThenBy(row => Integer(row, "segment", 0)).ToArray();
            if (branches.Length == 0)
                throw new ArgumentException("24 VDC auto layout requires at least one paired branch.");
            int group = Integer(spec, "group", 0);
            if (group < 1 || group > 99)
                throw new ArgumentException("Supply group must explicitly be 01–99.");
            var branchNames = new HashSet<string>(StringComparer.Ordinal);
            var terminalStrip = new Dictionary<string, IDictionary<string, object>>(StringComparer.Ordinal);
            foreach (var branch in branches)
            {
                string suffix = PowerBranchSuffix(branch, group);
                if (!branchNames.Add(suffix))
                    throw new ArgumentException("Duplicate 24 V branch or transfer segment: " + suffix);
                bool spare = Boolean(branch, "spare", false);
                foreach (string polarity in new[] { "return", "positive" })
                {
                    var terminal = Object(branch, polarity + "Terminal");
                    string endpointId = Required(branch, polarity);
                    var row = rows[endpointId];
                    var fitted = new Dictionary<string, object>(row, StringComparer.Ordinal);
                    if (spare)
                    {
                        if (Name(row, "role") != "terminal" || terminal.Count != 0)
                            throw new ArgumentException("A spare branch ends at its physical terminals.");
                        fitted["description"] = "备用";
                    }
                    else if (Name(row, "role") == "interruption")
                    {
                        if (First(row, "tag", "name").Length == 0 && Name(row, "deviceId").Length == 0)
                            fitted["tag"] = (polarity == "return" ? "0V" : "24V") + suffix;
                        if (!Has(row, "endpointCount") && !Boolean(row, "starSource", false))
                            fitted["endpointCount"] = 2;
                        if (!Has(row, "variant") && Name(row, "symbol").Length == 0)
                            fitted["variant"] = 3; // The lead enters the downward arrow from above.
                    }
                    rows[endpointId] = fitted;
                    if (terminal.Count == 0) continue;
                    string terminalId = Required(terminal, "id");
                    Required(terminal, "pinEvidence");
                    if (!rows.ContainsKey(terminalId) || Name(rows[terminalId], "role") != "terminal" ||
                        Name(rows[endpointId], "role") != "interruption" || Integer(branch, "segment", 0) == 0)
                        throw new ArgumentException("A through-terminal branch needs a verified actual XT and a three-level interruption endpoint.");
                    terminalStrip.Add(endpointId, terminal);
                }
            }
            var sourceIds = new[] { minusId, plusId }.Concat(supplyPorts.Where(id => rows.ContainsKey(id))).Distinct();
            var breakerIds = feeds.Select(feed => Required(Object(feed, "breakerInput"), "id")).Distinct();
            var infeedIds = feeds.Select(feed => Required(Object(feed, "source"), "id")).Distinct();
            string[] used = sourceIds.Concat(breakerIds).Concat(infeedIds)
                .Concat(hasDcProtection ? new[] { protectorId } : new string[0])
                .Concat(branches.SelectMany(branch => new[] { Required(branch, "return"), Required(branch, "positive") }))
                .Concat(terminalStrip.Values.Select(row => Required(row, "id"))).ToArray();
            if (used.Distinct().Count() != used.Length || !new HashSet<string>(used, StringComparer.Ordinal).SetEquals(rows.Keys))
                throw new ArgumentException("Each 24 VDC auto placement must be assigned to exactly one topology role or branch endpoint.");

            var area = ReadPowerArea(drawing.Page);
            double width = area.Right - area.Left, height = area.Top - area.Bottom;
            double spacing = Math.Ceiling(Math.Max(14, 3 * area.Grid) / area.Grid) * area.Grid;
            double span = (branches.Length - 1) * spacing;
            double rowSpacing = Math.Ceiling(Math.Max(feeds.Length == 0 ? 30 : 8, (feeds.Length == 0 ? 6 : 2) * area.Grid) / area.Grid) * area.Grid;
            double staggerCorrection = Math.Min(2 * area.Grid, (branches.Length - 1) * rowSpacing / 4);
            double middle = area.Left + width / 2 + staggerCorrection;
            double fromY = area.Snap(area.Bottom + height * (feeds.Length == 0 ? .69 : .55) + staggerCorrection);
            double protectY = area.Snap(area.Bottom + height * (feeds.Length == 0 ? .53 : .40) + staggerCorrection);
            double terminalY = area.Snap(area.Bottom + height * (feeds.Length == 0 ? .32 : .16) + (branches.Length - 1) * rowSpacing / 2 + staggerCorrection);
            double railY = terminalY + spacing;
            double negativeX = area.Snap(middle - width * .158 - span / 2);
            double positiveX = area.Snap(middle + width * .202 - span / 2);
            var sourceLocations = new Dictionary<string, PointD> { { minusId, new PointD(negativeX, fromY) } };
            if (plusId == minusId)
                sourceLocations[minusId] = new PointD(area.Snap(middle), fromY);
            else
                sourceLocations.Add(plusId, new PointD(positiveX, fromY));
            int supplyColumn = 0;
            foreach (string port in supplyPorts.Where(id => rows.ContainsKey(id) && !sourceLocations.ContainsKey(id)))
                sourceLocations.Add(port, new PointD(area.Snap(middle) + supplyColumn++ * 2 * area.Grid,
                    fromY + Math.Max(18, 4 * area.Grid)));
            PlacePowerRows(drawing, rows, sourceLocations, area, true, feeds.Length != 0);

            var returnFeed = ReadPowerPin(drawing, minus, PinBase.Directions.Down);
            var sourcePositive = ReadPowerPin(drawing, plus, PinBase.Directions.Down);
            PowerPin input = null, positiveFeed = sourcePositive;
            if (hasDcProtection)
            {
                PlacePowerRows(drawing, rows, new Dictionary<string, PointD> {
                    { protectorId, new PointD(sourcePositive.Point.X, protectY) } }, area, true);
                input = ReadPowerPin(drawing, protectionIn, PinBase.Directions.Up);
                if (!Near(input.Point.X, sourcePositive.Point.X))
                {
                    if (drawing.InsertedMacros.Contains(input.Id))
                        throw new ArgumentException("The protection macro's native input does not align with the positive feed lane.");
                    var position = input.Symbol.Location;
                    var moved = new PointD(position.X + sourcePositive.Point.X - input.Point.X, position.Y);
                    area.RequireInside(moved);
                    input.Symbol.Location = moved;
                    input = ReadPowerPin(drawing, protectionIn, PinBase.Directions.Up);
                }
                positiveFeed = ReadPowerPin(drawing, protectionOut, PinBase.Directions.Down);
                if (input.Index == positiveFeed.Index || sourcePositive.Point.Y <= input.Point.Y || input.Point.Y <= positiveFeed.Point.Y)
                    throw new ArgumentException("The DC protector needs separate input and output pins along its feed.");
            }
            bool shiftCombs = returnFeed.Point.X + span + area.Grid >= Math.Min(positiveFeed.Point.X, sourcePositive.Point.X);
            double returnLane = shiftCombs ? Math.Min(negativeX, returnFeed.Point.X) : returnFeed.Point.X;
            double positiveLane = shiftCombs ? Math.Max(positiveX, positiveFeed.Point.X) : positiveFeed.Point.X;
            if (positiveFeed.Point.Y <= railY || returnFeed.Point.Y <= railY ||
                returnFeed.Point.X >= Math.Min(positiveFeed.Point.X, sourcePositive.Point.X) ||
                returnLane + span + area.Grid >= positiveLane)
                throw new ArgumentException("Native pins cannot form two separated, downward 24 VDC rail corridors on the fitted frame.");

            var terminals = new Dictionary<string, PointD>(StringComparer.Ordinal);
            for (int i = 0; i < branches.Length; i++)
            {
                // Lower branch leads run outside the earlier device boxes on both sides.
                double y = terminalY - i * rowSpacing;
                terminals.Add(Required(branches[i], "return"), new PointD(returnLane + (branches.Length - 1 - i) * spacing, y));
                terminals.Add(Required(branches[i], "positive"), new PointD(positiveLane + i * spacing, y));
            }
            var stripAnchors = terminalStrip.ToDictionary(pair => Required(pair.Value, "id"),
                pair => terminals[pair.Key], StringComparer.Ordinal);
            PlacePowerRows(drawing, rows, stripAnchors, area, false);
            var throughOutputs = new Dictionary<string, PowerPin>(StringComparer.Ordinal);
            foreach (var terminal in terminalStrip)
            {
                var incoming = ReadThroughTerminalPin(drawing, terminal.Value, "input", PinBase.Directions.Up);
                double lane = terminals[terminal.Key].X;
                if (!Near(incoming.Point.X, lane))
                {
                    var location = incoming.Symbol.Location;
                    incoming.Symbol.Location = new PointD(location.X + lane - incoming.Point.X, location.Y);
                    incoming = ReadThroughTerminalPin(drawing, terminal.Value, "input", PinBase.Directions.Up);
                }
                var outgoing = ReadThroughTerminalPin(drawing, terminal.Value, "output", PinBase.Directions.Down);
                if (incoming.Index == outgoing.Index || incoming.Point.Y >= railY || !Near(incoming.Point.X, lane) || !Near(outgoing.Point.X, lane))
                    throw new ArgumentException("Use two distinct verified native XT pins aligned on the vertical branch lane.");
                throughOutputs.Add(terminal.Key, outgoing);
                terminals[terminal.Key] = new PointD(lane, area.Snap(outgoing.Point.Y - 4 * area.Grid));
            }
            PlacePowerRows(drawing, rows, terminals, area, false);
            var pins = new List<PowerPin> { returnFeed, positiveFeed };
            TrackAutoNet(drawing, returnFeed, "return");
            TrackAutoNet(drawing, positiveFeed, "positive");
            if (hasDcProtection)
            {
                pins.Add(sourcePositive);
                pins.Add(input);
                TrackAutoNet(drawing, sourcePositive, "unprotected");
                TrackAutoNet(drawing, input, "unprotected");
            }
            var combBranches = new List<IDictionary<string, object>>();
            foreach (var branch in branches)
            {
                var fittedBranch = new Dictionary<string, object>(branch, StringComparer.Ordinal);
                combBranches.Add(fittedBranch);
                string destination = Boolean(branch, "spare", false) ? "备用" : Name(branch, "destination");
                if (destination.Length != 0)
                {
                    var left = terminals[Required(branch, "return")];
                    var right = terminals[Required(branch, "positive")];
                    var caption = EplanSchematicDsl.AddZoneLabel(drawing.Page, destination,
                        new PointD((left.X + right.X) / 2, Math.Min(left.Y, right.Y) + (feeds.Length == 0 ? 3 : 1) * area.Grid), 1.6);
                    caption.Justification = Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.TopCenter;
                    var bounds = caption.GetBoundingBox();
                    if (bounds.Any(point => point.X <= left.X + area.Grid || point.X >= right.X - area.Grid))
                        throw new ArgumentException("Shorten the branch destination caption to fit the space between the two combs.");
                }
                foreach (string polarity in new[] { "return", "positive" })
                {
                    var reference = new Dictionary<string, object> {
                        { "id", Required(branch, polarity) }, { "pin", Required(branch, polarity + "Pin") }
                    };
                    var terminal = ReadPowerPin(drawing, reference, PinBase.Directions.Up);
                    double x = terminals[terminal.Id].X, y = area.Snap(terminal.Point.Y);
                    if ((!Near(x, terminal.Point.X) || !Near(y, terminal.Point.Y)) &&
                        !drawing.InsertedMacros.Contains(terminal.Id))
                    {
                        var origin = terminal.Symbol.Location;
                        terminal.Symbol.Location = new PointD(origin.X + x - terminal.Point.X,
                            origin.Y + y - terminal.Point.Y);
                        terminal = ReadPowerPin(drawing, reference, PinBase.Directions.Up);
                    }
                    if (!Near(terminal.Point.X, terminals[terminal.Id].X) || terminal.Point.Y >= railY)
                        throw new ArgumentException("A native branch pin is outside its assigned comb lane: " + terminal.Id + ".");
                    pins.Add(terminal);
                    TrackAutoNet(drawing, terminal, polarity);
                    if (shiftCombs) ValidateSupplyLabel(drawing, terminal.Symbol, (polarity == "return" ? "0V" : "24V") + PowerBranchSuffix(branch, group));
                    PowerPin outgoing;
                    if (throughOutputs.TryGetValue(terminal.Id, out outgoing))
                    {
                        var description = terminalStrip[terminal.Id];
                        var incoming = ReadThroughTerminalPin(drawing, description, "input", PinBase.Directions.Up);
                        fittedBranch[polarity] = incoming.Id;
                        fittedBranch[polarity + "Pin"] = incoming.Name;
                        fittedBranch[polarity + "PinIndex"] = incoming.Index;
                        TrackAutoNet(drawing, incoming, polarity);
                        TrackAutoNet(drawing, outgoing, polarity);
                        Route(drawing, new Dictionary<string, object> {
                            { "from", outgoing.Reference() }, { "to", terminal.Reference() }
                        });
                    }
                }
            }
            foreach (var pin in pins)
            {
                area.RequireInside(pin.Point);
                if (!Near(area.Snap(pin.Point.X), pin.Point.X) || !Near(area.Snap(pin.Point.Y), pin.Point.Y))
                    throw new ArgumentException(String.Format(Invariant,
                        "Native pin is off the fitted page grid: {0}/{1} at ({2:0.###}, {3:0.###}), grid {4:0.###}.",
                        pin.Id, pin.Name, pin.Point.X, pin.Point.Y, area.Grid));
            }

            if (shiftCombs)
            {
                PlaceShiftedPowerComb(drawing, area, returnFeed, returnLane, railY, combBranches, "return");
                PlaceShiftedPowerComb(drawing, area, positiveFeed, positiveLane, railY, combBranches, "positive");
            }
            else
                Power(drawing, new Dictionary<string, object> { { "railY", railY },
                    { "returnFeed", returnFeed.Reference() }, { "positiveFeed", positiveFeed.Reference() } }, combBranches.ToArray());
            if (hasDcProtection)
                Route(drawing, new Dictionary<string, object> { { "from", sourcePositive.Reference() },
                    { "to", input.Reference() }, { "number", "24V" + group.ToString("00", Invariant) } });
            PlacePowerInfeed(drawing, area, rows, feeds, railY);
            foreach (var placed in drawing.Page.AllFirstLevelPlacements)
                foreach (var point in placed.GetBoundingBox())
                    area.RequireInside(point);
            drawing.LayoutEvidence = new { mode = "auto", frame = area.Frame, grid = area.Grid,
                workingArea = new { left = area.Left, right = area.Right, bottom = area.Bottom, top = area.Top }, shiftedCombs = shiftCombs,
                pins = pins.Select(pin => new { id = pin.Id, name = pin.Name, index = pin.Index,
                    x = pin.Point.X, y = pin.Point.Y }).ToArray(), throughTerminals = terminalStrip.Count, inputFeeds = feeds.Length,
                spareBranches = branches.Count(branch => Boolean(branch, "spare", false)), pendingArticles = PendingArticleIds(drawing, rows),
                expectedConnections = drawing.ExpectedConnections.Count };
        }

        private static void PlaceShiftedPowerComb(Drawing drawing, PowerArea area, PowerPin feed, double lane,
            double railY, IEnumerable<IDictionary<string, object>> branches, string polarity)
        {
            var exits = branches.Select(branch =>
            {
                var endpoint = new Dictionary<string, object> {
                    { "id", Required(branch, polarity) }, { "pin", Required(branch, polarity + "Pin") }
                };
                if (Has(branch, polarity + "PinIndex"))
                    endpoint["pinIndex"] = branch[polarity + "PinIndex"];
                return ReadPowerPin(drawing, endpoint, PinBase.Directions.Up);
            }).OrderBy(pin => pin.Point.X).ToArray();

            if (!Near(lane, feed.Point.X))
            {
                double bendY = area.Snap((feed.Point.Y + railY) / 2);
                if (bendY <= railY || bendY >= feed.Point.Y)
                    throw new ArgumentException("Reserve at least two grid intervals above each offset comb.");
                NativePath(drawing, new[] { feed.Point, new PointD(feed.Point.X, bendY),
                    new PointD(lane, bendY), new PointD(lane, railY) });
            }

            for (int i = 0; i < exits.Length; i++)
            {
                var exit = exits[i];
                var joint = new PointD(exit.Point.X, railY);
                area.RequireInside(joint);
                if (exits.Length > 1)
                {
                    if (i == 0) EplanSchematicDsl.AddTee(drawing.Page, joint, EplanSchematicDsl.TeeStem.Right);
                    else if (i == exits.Length - 1) EplanSchematicDsl.AddCorner(drawing.Page, joint, false, false);
                    else EplanSchematicDsl.AddTee(drawing.Page, joint, EplanSchematicDsl.TeeStem.Down);
                }
                Expect(drawing, feed.Symbol, feed.Index, exit.Symbol, exit.Index);
            }
        }

        private static IDictionary<string, object>[] ReadPowerInputFeeds(IDictionary<string, object> topology)
        {
            var feeds = Table(topology, "inputFeeds").ToArray();
            foreach (var feed in feeds)
            {
                foreach (string key in new[] { "source", "breakerInput", "breakerOutput", "supplyInput" })
                {
                    var endpoint = Object(feed, key);
                    Required(endpoint, "id");
                    Required(endpoint, "pin");
                }
                var input = Object(feed, "breakerInput");
                var output = Object(feed, "breakerOutput");
                if (Required(input, "id") != Required(output, "id") || Required(input, "pin") == Required(output, "pin"))
                    throw new ArgumentException("Each input feed must pass through two distinct pins of the same breaker.");
            }
            return feeds;
        }

        private static bool IsPendingArticle(IDictionary<string, object> row, IDictionary<string, object> device)
        {
            return First(device, "partNumber", "partNr", "model").Length == 0 &&
                (Boolean(row, "pendingArticle", false) || Boolean(device, "pendingArticle", false) ||
                 String.Equals(Name(row, "status"), "pending", StringComparison.OrdinalIgnoreCase) ||
                 String.Equals(Name(device, "status"), "pending", StringComparison.OrdinalIgnoreCase));
        }

        private static string[] PendingArticleIds(Drawing drawing, IEnumerable<KeyValuePair<string, IDictionary<string, object>>> rows)
        {
            return rows.Where(entry =>
            {
                string deviceId = Name(entry.Value, "deviceId");
                var device = deviceId.Length == 0 ? entry.Value : Device(drawing, deviceId);
                string role = Name(entry.Value, "role");
                return role != "terminal" && role != "interruption" &&
                    Boolean(entry.Value, "main", role != "auxiliary") && IsPendingArticle(entry.Value, device);
            }).Select(entry => entry.Key).ToArray();
        }

        private static void MarkPendingAutoDevice(Drawing drawing, string id, IDictionary<string, object> row)
        {
            string deviceId = Name(row, "deviceId");
            var device = deviceId.Length == 0 ? row : Device(drawing, deviceId);
            if (!IsPendingArticle(row, device)) return;
            SymbolReference reference;
            if (!drawing.Functions.TryGetValue(id, out reference)) return;
            var function = reference as Function;
            if (function == null || function is Eplan.EplApi.DataModel.EObjects.Terminal ||
                !Boolean(row, "main", Name(row, "role") != "auxiliary")) return;
            if (Name(row, "symbol") == "DCP" && !function.IsMainFunction)
                function = drawing.Page.Functions.OfType<BoxedDevice>().SingleOrDefault(item => item.Name == function.Name && item.IsMainFunction);
            if (function == null) return;
            foreach (var article in function.ArticleReferences.ToArray())
                function.RemoveArticleReference(article);
            drawing.Missing.Remove(id + ": exact article number missing.");
            string description = First(row, "description", "functionText");
            if (description.Length == 0 && Boolean(row, "inheritDescription", true))
                description = First(device, "description", "functionText", "name");
            var label = Object(row, "functionLabel");
            var offset = label.Count == 0 ? new PointD(6, -4) : Point(label);
            EplanSchematicDsl.MarkPending(function, description, offset, Number(label, "height", 1.6));
        }

        private static void PlacePowerInfeed(Drawing drawing, PowerArea area,
            IDictionary<string, IDictionary<string, object>> rows, IDictionary<string, object>[] feeds, double railY)
        {
            if (feeds.Length == 0) return;
            var inputArea = new PowerArea { Left = area.Left, Right = area.Right, Top = area.Top, Grid = area.Grid,
                Bottom = railY + area.Grid, Frame = area.Frame };
            double spacing = Math.Max(8 * area.Grid, 20);
            double center = area.Snap((area.Left + area.Right) / 2);
            double sourceY = area.Snap(area.Top - 3 * area.Grid);
            var used = new HashSet<string>(StringComparer.Ordinal);
            var supplyPins = feeds.Select(feed => CircuitEndpoint(drawing, Object(feed, "supplyInput"), used)).ToArray();
            double breakerY = area.Snap((sourceY + supplyPins.Max(pin => pin.Point.Y)) / 2);
            var sourcePins = new Dictionary<string, PointD>(StringComparer.Ordinal);
            var breakerPins = new Dictionary<string, PointD>(StringComparer.Ordinal);
            for (int i = 0; i < feeds.Length; i++)
            {
                double x = area.Snap(center + (i - (feeds.Length - 1) / 2.0) * spacing);
                string source = Required(Object(feeds[i], "source"), "id");
                string breaker = Required(Object(feeds[i], "breakerInput"), "id");
                if (!sourcePins.ContainsKey(source)) sourcePins.Add(source, new PointD(x, sourceY));
                if (!breakerPins.ContainsKey(breaker)) breakerPins.Add(breaker, new PointD(x, breakerY));
            }
            PlacePowerRows(drawing, rows, sourcePins, area, true);
            PlacePowerRows(drawing, rows, breakerPins, area, true);
            for (int i = 0; i < feeds.Length; i++)
            {
                var feed = feeds[i];
                PowerPin source = CircuitEndpoint(drawing, Object(feed, "source"), used);
                PowerPin breakerInput = CircuitEndpoint(drawing, Object(feed, "breakerInput"), used);
                PowerPin breakerOutput = CircuitEndpoint(drawing, Object(feed, "breakerOutput"), used);
                PlacePowerInfeedLeg(drawing, inputArea, source, breakerInput, Name(feed, "number"));
                PlacePowerInfeedLeg(drawing, inputArea, breakerOutput, supplyPins[i], Name(feed, "loadNumber"));
            }
        }

        private static void PlacePowerInfeedLeg(Drawing drawing, PowerArea area, PowerPin from, PowerPin to, string number)
        {
            var vertices = AutoCircuitRoute(drawing, area, from, to);
            NativePath(drawing, vertices);
            string net = "input:" + from.Id + ":" + from.Index.ToString(Invariant);
            TrackAutoNet(drawing, from, net);
            TrackAutoNet(drawing, to, net);
            if (number.Length != 0)
                PlaceWireNumber(drawing, from.Symbol, from.Index, to.Symbol, to.Index, number,
                    new PointD((vertices[0].X + vertices[1].X) / 2, (vertices[0].Y + vertices[1].Y) / 2));
            Expect(drawing, from.Symbol, from.Index, to.Symbol, to.Index);
        }

        private static PowerPin ReadThroughTerminalPin(Drawing drawing, IDictionary<string, object> row, string role,
            PinBase.Directions facing)
        {
            var reference = new Dictionary<string, object> { { "id", Required(row, "id") }, { "pin", Required(row, role + "Pin") } };
            if (Has(row, role + "PinIndex"))
                reference["pinIndex"] = row[role + "PinIndex"];
            var measured = ReadPowerPin(drawing, reference, facing);
            if (!(measured.Symbol is Eplan.EplApi.DataModel.EObjects.Terminal))
                throw new ArgumentException("The comb branch must use a native physical terminal.");
            return measured;
        }

        private static void StaggerBreakerInfeed(Drawing drawing,
            IDictionary<string, IDictionary<string, object>> rows, IDictionary<string, PointD> anchors, PowerArea area)
        {
            // Phase poles can go to different single-pole breakers; N and PE often bypass them.
            // Use the actual parallel symbol row instead of relying on a shared three-pole destination.
            if (drawing.Spec.Section != "acPowerPages" && drawing.Spec.Section != "powerPages" &&
                !rows.Values.Any(r => Name(r, "symbol") == "FA3" || Name(r, "symbol") == "Q_3LI" ||
                                      Name(r, "role") == "breaker")) return;
            var bands = anchors.Keys.Where(id => IsInterruptionRow(rows[id]))
                .GroupBy(id => anchors[id].Y).Where(group => group.Count() >= 3).ToArray();
            foreach (var band in bands)
            {
                string[] ids = band.ToArray();
                var fitted = FitBreakerInfeedRows(ids.Select(id => anchors[id]).ToArray(), area);
                for (int i = 0; i < ids.Length; i++)
                    anchors[ids[i]] = fitted[i];
            }
        }

        private static bool IsInterruptionRow(IDictionary<string, object> row)
        {
            string symbol = Name(row, "symbol");
            return Name(row, "role") == "interruption" || symbol == "BP" || symbol == "BPIN";
        }

        private static PointD[] FitBreakerInfeedRows(PointD[] points, PowerArea area)
        {
            double horizontalGap = Math.Max(24, 6 * area.Grid);
            double verticalGap = Math.Ceiling(Math.Max(6, 2 * area.Grid) / area.Grid) * area.Grid;
            var order = Enumerable.Range(0, points.Length).OrderBy(i => points[i].X).ToArray();
            var fitted = (PointD[])points.Clone();
            for (int i = 0; i < order.Length; i++)
            {
                int right = order[i];
                double y = fitted[right].Y;
                for (int j = 0; j < i; j++)
                {
                    int left = order[j];
                    if (points[right].X - points[left].X < horizontalGap)
                        y = Math.Max(y, fitted[left].Y + verticalGap);
                }
                fitted[right] = new PointD(points[right].X, y);
            }
            if (Enumerable.Range(0, points.Length).All(i => fitted[i].Y == points[i].Y))
                return fitted;
            // Keep the phase lanes and a text-height band above the uppermost native reference.
            double top = area.Grid * Math.Floor((area.Top - verticalGap) / area.Grid);
            double shift = Math.Max(0, fitted.Max(point => point.Y) - top);
            for (int phase = 0; phase < points.Length; phase++)
            {
                fitted[phase] = new PointD(points[phase].X, fitted[phase].Y - shift);
                area.RequireInside(fitted[phase]);
            }
            return fitted;
        }

        private static void PlacePowerRows(Drawing drawing, IDictionary<string, IDictionary<string, object>> rows,
            IDictionary<string, PointD> anchors, PowerArea area, bool pointsDown, bool mixedDirections = false)
        {
            if (pointsDown && anchors.Keys.Count(id => IsInterruptionRow(rows[id])) >= 3)
                StaggerBreakerInfeed(drawing, rows, anchors, area);
            foreach (var anchor in anchors)
            {
                area.RequireInside(anchor.Value);
                var row = new Dictionary<string, object>(rows[anchor.Key], StringComparer.Ordinal);
                if (Name(row, "symbol").Length != 0 && Name(row, "schematicMacroPath").Length == 0)
                    row["nativeSymbolOnly"] = true;
                row["x"] = anchor.Value.X;
                row["y"] = anchor.Value.Y;
                string deviceId = Name(row, "deviceId");
                var device = deviceId.Length == 0 ? row : Device(drawing, deviceId);
                if (Name(row, "symbol") == "DCP" && Boolean(row, "main", Name(row, "role") != "auxiliary") &&
                    MacroPath(drawing.Project, row, device, "schematicMacroPath").Length == 0)
                {
                    var group = anchors.Where(item => item.Key == anchor.Key || deviceId.Length != 0 &&
                        Name(rows[item.Key], "deviceId") == deviceId).Select(item => item.Value).ToArray();
                    if (!mixedDirections && group.Any(point => !Near(point.Y, anchor.Value.Y)))
                        throw new ArgumentException("A generated schematic box cannot span several distinct branch rows: " + anchor.Key + ".");
                    double padding = Math.Max(6, 2 * area.Grid), height = Math.Max(18, 4 * area.Grid);
                    double left = group.Min(point => point.X) - padding, right = group.Max(point => point.X) + padding;
                    double bottom = group.Min(point => point.Y) - (pointsDown ? 0 : height);
                    if (mixedDirections) height = Math.Max(height, group.Max(point => point.Y) - bottom);
                    row["box"] = new Dictionary<string, object> { { "x", left }, { "y", bottom },
                        { "width", right - left }, { "height", height } };
                    row["partLabel"] = new Dictionary<string, object> { { "x", 4 }, { "y", -7 } };
                    row["functionLabel"] = new Dictionary<string, object> { { "x", 4 }, { "y", -11 } };
                }
                Place(drawing, row);
                MarkPendingAutoDevice(drawing, anchor.Key, row);
            }
        }

        private static PointD TerminalStripLabelAnchor(PointD first, double grid)
        {
            // Right-justification keeps the location/tag to the left even when the designation is long.
            double clearance = Math.Max(6, Math.Min(12, 2 * grid));
            return new PointD(first.X - clearance, first.Y + 3.2);
        }

        private static bool IsTerminalStripDefinitionRow(IDictionary<string, object> row)
        {
            string symbol = Name(row, "symbol");
            return symbol == "TDEF" || symbol == "XDP" || Name(row, "role") == "terminalStrip";
        }

        private static void PlaceDeclaredStripDefinitions(Drawing drawing, IDictionary<string, Terminal> firstByStrip)
        {
            if (Name(drawing.Spec.Value, "layoutMode") != "auto") return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in Table(drawing.Spec.Value, "placements").Where(IsTerminalStripDefinitionRow))
            {
                string id = Required(row, "id"), deviceId = Name(row, "deviceId");
                var device = deviceId.Length == 0 ? row : Device(drawing, deviceId);
                string tag = First(row, "tag", "name");
                if (tag.Length == 0) tag = Required(device, "tag", "deviceTag");
                string full = drawing.Tag(tag);
                Terminal first;
                if (!firstByStrip.TryGetValue(full, out first) || !seen.Add(full))
                    throw new ArgumentException("A declared terminal-strip definition needs one real matching strip on this page: " + full);
                string symbol = Name(row, "symbol"), library = Name(row, "library");
                if (symbol.Length == 0) symbol = "TDEF";
                if (symbol != "TDEF" && symbol != "XDP")
                    throw new ArgumentException("A terminal-strip definition needs its native TDEF or XDP symbol: " + id);
                var strip = SymbolReference.Create(Variant(drawing, library.Length == 0 ? "SPECIAL" : library,
                    symbol, Integer(row, "variant", 0)), drawing.Page) as TerminalStrip;
                if (strip == null || strip.Pins.Length != 0)
                    throw new ArgumentException("The selected terminal-strip definition must be a native pinless strip: " + id);
                strip.Location = TerminalStripLabelAnchor(first.Location, drawing.Page.GridSize);
                strip.Name = full;
                string description = First(row, "description", "functionText");
                if (description.Length != 0) strip.Properties.FUNC_TEXT = Text(description);
                // Native TDEF is a definition; keep parts on the actual terminal unless explicitly assigned here.
                if (First(device, "partNumber", "partNr", "model").Length != 0)
                    ConfigureDevice(drawing, strip, row, device, id, deviceId.Length != 0);
                else if (Boolean(row, "fixedLabels", false) || Object(row, "tagLabel").Count != 0)
                    FixedDeviceLabels(strip, row);
                drawing.Functions.Add(id, strip);
            }
        }

        private static void FitTerminalStripLabels(Drawing drawing)
        {
            var terminals = drawing.Page.AllPlacements.OfType<Terminal>().Where(t => t.IsValid && t.IsPlaced &&
                CableTerminalRules.IsStripTerminal(t.FunctionCategory.ToString()));
            var groups = terminals.GroupBy(t => (string)t.Properties.FUNC_FULLDEVICETAG)
                .Where(g => !String.IsNullOrEmpty(g.Key)).ToArray();
            var firstByStrip = groups.ToDictionary(g => g.Key, g => g.OrderBy(t => {
                int number;
                return Int32.TryParse(t.Properties.FUNC_PINORTERMINALNUMBER.ToString(), out number) ? number : Int32.MaxValue;
            }).ThenBy(t => t.Location.X).ThenByDescending(t => t.Location.Y).First(), StringComparer.Ordinal);
            PlaceDeclaredStripDefinitions(drawing, firstByStrip);
            if (groups.Length == 0) return;
            var rows = Table(drawing.Spec.Value, "placements").Where(r => drawing.Functions.ContainsKey(Name(r, "id")))
                .ToLookup(r => Id(drawing.Functions[Name(r, "id")]));
            var strips = drawing.Page.AllPlacements.OfType<Function>().Where(f => f.IsValid && f.IsPlaced &&
                (f is TerminalStrip || f.SymbolVariant.SymbolName == "XDP" || f.SymbolVariant.SymbolName == "TDEF"))
                .ToLookup(f => f.Name);
            foreach (var group in groups)
            {
                var first = firstByStrip[group.Key];
                var definitions = strips[group.Key].ToArray();
                // A strip may be owned on another sheet. Show the real DT on this sheet's first
                // terminal without creating a second physical strip definition or changing its name.
                Function host = definitions.Length == 0 ? (Function)first : definitions[0];
                var anchor = TerminalStripLabelAnchor(first.Location, drawing.Page.GridSize);
                foreach (var item in group.Cast<Function>().Concat(definitions))
                {
                    var declared = rows[Id(item)].ToArray();
                    if (declared.Any(r => Object(r, "tagLabel").Count != 0)) continue;
                    bool definition = !(item is Terminal) || definitions.Contains(item);
                    // A pinless header owns no wire. Relocate its glyph as well as its caption,
                    // including legacy sheets which placed the definition in the first column.
                    if (definition && item.Pins.Length == 0)
                        item.Location = anchor;
                    if (!item.UseLocalPropertyPlacements) item.SwitchLocalPropertyPlacements(true);
                    foreach (var prop in item.PropertyPlacements.ToArray())
                    {
                        int id = prop.DisplayedProperty.AsInt;
                        // Preserve terminal numbers, pin designations, article assignments and function text.
                        if (id == 20010 || id == 20006 || id == 20005 || id == 20009 ||
                            (definition && (id == 1120 || id == 1220 || id == 20058)))
                            prop.Remove();
                    }
                    if (!item.Equals(host)) continue;
                    // Read-only full DT excludes the terminal number; it cannot collapse to an inherited "=".
                    EplanApiToolkit.AppendProperty(item, Property(20006),
                        new PointD(anchor.X - item.Location.X, anchor.Y - item.Location.Y), 1.7,
                        G.TextBase.JustificationType.BottomRight);
                }
            }
        }

        private static PowerPin ReadPowerPin(Drawing drawing, IDictionary<string, object> reference, PinBase.Directions direction)
        {
            string id = Required(reference, "id"), name = Required(reference, "pin");
            SymbolReference symbol;
            if (!drawing.Functions.TryGetValue(id, out symbol))
                throw new ArgumentException("Native auto endpoint could not be placed: " + id + ".");
            int index = PinIndex(symbol, reference);
            Function function = symbol as Function;
            PinBase pin = function != null ? function.Pins[index] : symbol.SymbolVariant.ConnectionPoints[index];
            if (pin.Direction != direction)
                throw new ArgumentException("Wrong native pin facing for " + id + "/" + name + ": expected " + direction + ".");
            return new PowerPin { Id = id, Name = name, Symbol = symbol, Index = index, Point = AbsolutePin(symbol, index) };
        }

        private static void TrackAutoNet(Drawing drawing, PowerPin pin, string net)
        {
            drawing.AutoNets.Add(Id(pin.Symbol) + ":" + pin.Index.ToString(Invariant), net);
        }
    }
}
