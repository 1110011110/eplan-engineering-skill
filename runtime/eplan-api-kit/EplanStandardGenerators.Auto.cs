using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;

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
            var topology = Object(spec, "powerTopology");
            var minus = Object(topology, "sourceReturn");
            var plus = Object(topology, "sourcePositive");
            var protection = Object(topology, "positiveProtection");
            var protectionIn = Object(protection, "input");
            var protectionOut = Object(protection, "output");
            string minusId = Required(minus, "id"), plusId = Required(plus, "id");
            string protectorId = Required(protectionIn, "id");
            string supplyId = Required(spec, "supplyId");
            if ((supplyId != minusId && supplyId != plusId) || protectorId != Required(protectionOut, "id") ||
                protectorId == minusId || protectorId == plusId || Required(protectionIn, "pin") == Required(protectionOut, "pin"))
                throw new ArgumentException("Use one placed source and one distinct positive protector with separate input and output pins.");
            if (minusId != plusId && (Required(rows[minusId], "deviceId") != Required(rows[plusId], "deviceId")))
                throw new ArgumentException("Both DC source terminals must belong to the same supply device.");
            var branches = Table(spec, "branches").OrderBy(row => Integer(row, "number", 0))
                .ThenBy(row => Integer(row, "segment", 0)).ToArray();
            if (branches.Length == 0)
                throw new ArgumentException("24 VDC auto layout requires at least one paired branch.");
            var terminalStrip = new Dictionary<string, IDictionary<string, object>>(StringComparer.Ordinal);
            foreach (var branch in branches)
            {
                foreach (string polarity in new[] { "return", "positive" })
                {
                    var terminal = Object(branch, polarity + "Terminal");
                    if (terminal.Count == 0) continue;
                    string terminalId = Required(terminal, "id"), endpointId = Required(branch, polarity);
                    Required(terminal, "pinEvidence");
                    if (!rows.ContainsKey(terminalId) || Name(rows[terminalId], "role") != "terminal" ||
                        Name(rows[endpointId], "role") != "interruption" || Integer(branch, "segment", 0) == 0)
                        throw new ArgumentException("A through-terminal branch needs a verified actual XT and a three-level interruption endpoint.");
                    terminalStrip.Add(endpointId, terminal);
                }
            }
            string[] used = new[] { minusId, plusId }.Distinct().Concat(new[] { protectorId }).Concat(
                branches.SelectMany(branch => new[] { Required(branch, "return"), Required(branch, "positive") }))
                .Concat(terminalStrip.Values.Select(row => Required(row, "id"))).ToArray();
            if (used.Distinct().Count() != used.Length || !new HashSet<string>(used, StringComparer.Ordinal).SetEquals(rows.Keys))
                throw new ArgumentException("Each 24 VDC auto placement must be assigned to exactly one topology role or branch endpoint.");

            var area = ReadPowerArea(drawing.Page);
            double width = area.Right - area.Left, height = area.Top - area.Bottom;
            double spacing = Math.Ceiling(Math.Max(14, 3 * area.Grid) / area.Grid) * area.Grid;
            double span = (branches.Length - 1) * spacing;
            double rowSpacing = Math.Ceiling(Math.Max(30, 6 * area.Grid) / area.Grid) * area.Grid;
            double staggerCorrection = Math.Min(2 * area.Grid, (branches.Length - 1) * rowSpacing / 4);
            double middle = area.Left + width / 2 + staggerCorrection;
            double fromY = area.Snap(area.Bottom + height * .69 + staggerCorrection);
            double protectY = area.Snap(area.Bottom + height * .53 + staggerCorrection);
            double terminalY = area.Snap(area.Bottom + height * .32 + (branches.Length - 1) * rowSpacing / 2 + staggerCorrection);
            double railY = terminalY + spacing;
            double negativeX = area.Snap(middle - width * .158 - span / 2);
            double positiveX = area.Snap(middle + width * .202 - span / 2);
            var sourceLocations = new Dictionary<string, PointD> { { minusId, new PointD(negativeX, fromY) } };
            if (plusId == minusId)
                sourceLocations[minusId] = new PointD(area.Snap(middle), fromY);
            else
                sourceLocations.Add(plusId, new PointD(positiveX, fromY));
            PlacePowerRows(drawing, rows, sourceLocations, area, true);

            var returnFeed = ReadPowerPin(drawing, minus, PinBase.Directions.Down);
            var sourcePositive = ReadPowerPin(drawing, plus, PinBase.Directions.Down);
            PlacePowerRows(drawing, rows, new Dictionary<string, PointD> {
                { protectorId, new PointD(sourcePositive.Point.X, protectY) } }, area, true);
            var input = ReadPowerPin(drawing, protectionIn, PinBase.Directions.Up);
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
            var positiveFeed = ReadPowerPin(drawing, protectionOut, PinBase.Directions.Down);
            if (input.Index == positiveFeed.Index || sourcePositive.Point.Y <= input.Point.Y ||
                input.Point.Y <= positiveFeed.Point.Y || positiveFeed.Point.Y <= railY || returnFeed.Point.Y <= railY ||
                returnFeed.Point.X + span + area.Grid >= Math.Min(positiveFeed.Point.X, sourcePositive.Point.X))
                throw new ArgumentException("Native pins cannot form two separated, downward 24 VDC rail corridors on the fitted frame.");

            var terminals = new Dictionary<string, PointD>(StringComparer.Ordinal);
            for (int i = 0; i < branches.Length; i++)
            {
                // Lower branch leads run outside the earlier device boxes on both sides.
                double y = terminalY - i * rowSpacing;
                terminals.Add(Required(branches[i], "return"), new PointD(returnFeed.Point.X + (branches.Length - 1 - i) * spacing, y));
                terminals.Add(Required(branches[i], "positive"), new PointD(positiveFeed.Point.X + i * spacing, y));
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
            var pins = new List<PowerPin> { returnFeed, sourcePositive, input, positiveFeed };
            TrackAutoNet(drawing, returnFeed, "return");
            TrackAutoNet(drawing, sourcePositive, "unprotected");
            TrackAutoNet(drawing, input, "unprotected");
            TrackAutoNet(drawing, positiveFeed, "positive");
            var combBranches = new List<IDictionary<string, object>>();
            foreach (var branch in branches)
            {
                var fittedBranch = new Dictionary<string, object>(branch, StringComparer.Ordinal);
                combBranches.Add(fittedBranch);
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

            int group = Integer(spec, "group", 0);
            if (group < 1 || group > 99)
                throw new ArgumentException("Supply group must explicitly be 01–99.");
            Route(drawing, new Dictionary<string, object> { { "from", sourcePositive.Reference() },
                { "to", input.Reference() }, { "number", "24V" + group.ToString("00", Invariant) } });
            Power(drawing, new Dictionary<string, object> { { "railY", railY },
                { "returnFeed", returnFeed.Reference() }, { "positiveFeed", positiveFeed.Reference() } }, combBranches.ToArray());
            foreach (var placed in drawing.Page.AllFirstLevelPlacements)
                foreach (var point in placed.GetBoundingBox())
                    area.RequireInside(point);
            drawing.LayoutEvidence = new { mode = "auto", frame = area.Frame, grid = area.Grid,
                workingArea = new { left = area.Left, right = area.Right, bottom = area.Bottom, top = area.Top },
                pins = pins.Select(pin => new { id = pin.Id, name = pin.Name, index = pin.Index,
                    x = pin.Point.X, y = pin.Point.Y }).ToArray(), throughTerminals = terminalStrip.Count,
                expectedConnections = drawing.ExpectedConnections.Count };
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

        private static void PlacePowerRows(Drawing drawing, IDictionary<string, IDictionary<string, object>> rows,
            IDictionary<string, PointD> anchors, PowerArea area, bool pointsDown)
        {
            foreach (var anchor in anchors)
            {
                area.RequireInside(anchor.Value);
                var row = new Dictionary<string, object>(rows[anchor.Key], StringComparer.Ordinal);
                if (Name(row, "symbol").Length != 0 && Name(row, "schematicMacroPath").Length == 0)
                    row["nativeSymbolOnly"] = true;
                row["x"] = anchor.Value.X;
                row["y"] = anchor.Value.Y;
                if (Name(row, "symbol") == "DCP" && Boolean(row, "main", Name(row, "role") != "auxiliary") &&
                    MacroPath(drawing.Project, row, Device(drawing, Required(row, "deviceId")), "schematicMacroPath").Length == 0)
                {
                    var group = anchors.Where(item => Name(rows[item.Key], "deviceId") == Name(row, "deviceId"))
                        .Select(item => item.Value).ToArray();
                    if (group.Any(point => !Near(point.Y, anchor.Value.Y)))
                        throw new ArgumentException("A generated schematic box cannot span several distinct branch rows: " + anchor.Key + ".");
                    double padding = Math.Max(6, 2 * area.Grid), height = Math.Max(18, 4 * area.Grid);
                    double left = group.Min(point => point.X) - padding, right = group.Max(point => point.X) + padding;
                    double bottom = anchor.Value.Y - (pointsDown ? 0 : height);
                    row["box"] = new Dictionary<string, object> { { "x", left }, { "y", bottom },
                        { "width", right - left }, { "height", height } };
                    row["partLabel"] = new Dictionary<string, object> { { "x", 4 }, { "y", -7 } };
                    row["functionLabel"] = new Dictionary<string, object> { { "x", 4 }, { "y", -11 } };
                }
                Place(drawing, row);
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
