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
        private sealed class PlcLeg
        {
            public IDictionary<string, object> Point, Field;
            public string Number, Rail;
            public bool Above, Spare;
            public PointD ModuleAnchor, FieldAnchor;
        }

        private static void AutoPlc(Drawing drawing)
        {
            var spec = drawing.Spec.Value;
            if (Values(spec, "wireRoutes").Any() || Values(spec, "valveCables").Any() ||
                new[] { "left", "right", "bottom", "top" }.Any(key => Has(spec, key)))
                throw new ArgumentException("PLC auto layout takes verified topology without manual page geometry or wireRoutes.");
            var points = Table(spec, "points").ToDictionary(row => Required(row, "id"), StringComparer.Ordinal);
            var rows = Table(spec, "placements").ToDictionary(row => Required(row, "id"), StringComparer.Ordinal);
            string moduleId = Required(spec, "moduleId");
            if (points.Count == 0 || points.Count > 64 || rows.Keys.Any(points.ContainsKey) ||
                points.ContainsKey(moduleId) || rows.ContainsKey(moduleId))
                throw new ArgumentException("PLC auto layout needs 1–64 individually identified module points and distinct field placements.");
            foreach (string id in rows.Where(row => IsTerminalStripDefinitionRow(row.Value)).Select(row => row.Key).ToArray())
                rows.Remove(id); // The shared drawing stage places this pinless definition beside its first terminal.
            foreach (var point in points.Values)
                if (Has(point, "x") || Has(point, "y") || !Has(point, "definitionGroup", "definitionId") ||
                    Name(point, "pinEvidence").Length == 0 || Name(point, "pin").Length == 0)
                    throw new ArgumentException("A PLC auto point needs its approved native pin and function definition without x or y.");
            foreach (var row in rows.Values)
            {
                bool interruption = Name(row, "role") == "interruption";
                if (new[] { "x", "y", "box", "macroPath", "schematicMacroPath" }.Any(key => Has(row, key)) ||
                    Boolean(row, "macroFromArticle", false) || Name(row, "pinEvidence").Length == 0 ||
                    !Has(row, "variant") || Name(row, "library").Length == 0 || Name(row, "symbol").Length == 0)
                    throw new ArgumentException("PLC auto field placements need an approved exact native symbol, variant and pin evidence.");
                if (interruption)
                {
                    Required(row, "tag");
                    if (Name(row, "symbol") != "BPIN" || Integer(row, "endpointCount", 0) != 2)
                        throw new ArgumentException("Use a native point-to-point interruption for the verified field-page interface.");
                }
                else Required(row, "deviceId");
            }
            var topology = Object(spec, "plcTopology");
            var legs = new List<PlcLeg>();
            var usedPoints = new HashSet<string>(StringComparer.Ordinal);
            var usedFields = new HashSet<string>(StringComparer.Ordinal);
            foreach (var route in Table(topology, "routes"))
            {
                var field = Object(route, "field");
                string pointId = Required(route, "pointId"), fieldId = Required(field, "id"), pin = Required(field, "pin");
                IDictionary<string, object> point, row;
                if (!points.TryGetValue(pointId, out point) || !rows.TryGetValue(fieldId, out row) ||
                    !Values(row, "pins").Select(Describe).Contains(pin, StringComparer.Ordinal) ||
                    Boolean(point, "spare", false) || !usedPoints.Add(pointId) || !usedFields.Add(fieldId))
                    throw new ArgumentException("Every PLC auto route needs a unique module point and a verified, dedicated field pin: " + pointId + ".");
                legs.Add(new PlcLeg { Point = point, Field = field, Above = PlcUpperRow(drawing, point), Number = Name(route, "number") });
            }
            var commonRails = Table(topology, "commonRails").ToDictionary(row => Required(row, "id"), StringComparer.Ordinal);
            foreach (var rail in commonRails)
            {
                Required(rail.Value, "railEvidence");
                var feed = Object(rail.Value, "feed");
                string fieldId = Required(feed, "id"), pin = Required(feed, "pin");
                IDictionary<string, object> field;
                if (!rows.TryGetValue(fieldId, out field) || !Values(field, "pins").Select(Describe).Contains(pin) ||
                    !usedFields.Add(fieldId))
                    throw new ArgumentException("The PLC common rail must have a dedicated verified power feed: " + rail.Key + ".");
                var railPoints = Values(rail.Value, "points").Select(Describe).ToArray();
                var branches = Table(rail.Value, "branches").ToArray();
                if ((railPoints.Length == 0) == (branches.Length == 0))
                    throw new ArgumentException("Give each PLC rail either declared module common points or independent field-side branch pins.");
                foreach (var branch in branches)
                {
                    string id = Required(branch, "id"), terminal = Required(branch, "pin");
                    if (!legs.Any(leg => leg.Rail == null && Required(leg.Field, "id") == id) ||
                        !Values(rows[id], "pins").Select(Describe).Contains(terminal, StringComparer.Ordinal))
                        throw new ArgumentException("A field rail must terminate on a verified pin of a routed field component: " + id + ".");
                }
                foreach (var id in railPoints)
                {
                    IDictionary<string, object> point;
                    if (!points.TryGetValue(id, out point) || !usedPoints.Add(id) || Boolean(point, "spare", false) ||
                        !new[] { "POWER", "COMMON" }.Contains(Required(point, "direction").ToUpperInvariant()))
                        throw new ArgumentException("PLC common rails cannot connect an ordinary I/O or a spare point: " + id + ".");
                    var fittedPoint = new Dictionary<string, object>(point, StringComparer.Ordinal);
                    fittedPoint["moduleSide"] = "top";
                    legs.Add(new PlcLeg { Point = fittedPoint, Field = feed, Above = true, Rail = rail.Key });
                }
            }
            if (legs.Count == 0)
                throw new ArgumentException("The PLC page needs a wired module connection in addition to any spare channels.");
            foreach (var spare in points.Values.Where(point => Boolean(point, "spare", false)))
            {
                Required(spare, "spareEvidence");
                usedPoints.Add(Required(spare, "id"));
                var reserved = new Dictionary<string, object>(spare, StringComparer.Ordinal);
                if (First(reserved, "functionText", "description").Length == 0)
                    reserved["functionText"] = "Spare / NC";
                legs.Add(new PlcLeg { Point = reserved, Above = PlcUpperRow(drawing, spare), Spare = true });
            }
            if (usedPoints.Count != points.Count || usedFields.Count != rows.Count)
                throw new ArgumentException("Every PLC terminal needs one verified route or an explicit spare disposition, and every field placement must be used.");

            PowerArea area;
            try { area = ReadPowerArea(drawing.Page); }
            catch (ArgumentException error)
            {
                throw new ArgumentException("Select a fitted frame and native drawing grid with adequate room for the PLC module and field rows.", error);
            }
            double centerX = (area.Left + area.Right) / 2, centerY = (area.Bottom + area.Top) / 2;
            double pitch = Math.Ceiling(Math.Max(30, 6 * area.Grid) / area.Grid) * area.Grid;
            int maxLanes = Math.Max(legs.Count(leg => leg.Above), legs.Count(leg => !leg.Above));
            if (maxLanes > 1)
            {
                // Keep space at either end for the module border and the common rail feed.
                double availablePitch = (area.Right - area.Left - 8 * area.Grid) / (maxLanes - 1);
                pitch = Math.Min(pitch, Math.Floor(availablePitch / area.Grid) * area.Grid);
                if (pitch < Math.Max(16, 4 * area.Grid))
                    throw new ArgumentException("Split the PLC channels across pages to leave room for the verified pins and device captions.");
            }
            double halfWidth = Math.Max(40, (maxLanes - 1) * pitch / 2 + 2 * area.Grid);
            double halfHeight = Math.Max(10, 2 * area.Grid);
            double left = area.Snap(centerX - halfWidth), right = area.Snap(centerX + halfWidth);
            double bottom = area.Snap(centerY - halfHeight), top = area.Snap(centerY + halfHeight);
            RequirePlcInside(area, new PointD(left, bottom));
            RequirePlcInside(area, new PointD(right, top));

            double fieldDepth = Math.Ceiling(Math.Max(34, 8 * area.Grid) / area.Grid) * area.Grid;
            foreach (var group in legs.GroupBy(leg => leg.Above))
            {
                var lane = group.ToArray();
                double moduleY = group.Key ? top + area.Grid : bottom - area.Grid;
                double fieldY = group.Key ? top + fieldDepth : bottom - fieldDepth;
                for (int index = 0; index < lane.Length; index++)
                {
                    double x = area.Snap(centerX + (index - (lane.Length - 1) / 2.0) * pitch);
                    lane[index].ModuleAnchor = new PointD(x, moduleY);
                    lane[index].FieldAnchor = new PointD(x, fieldY);
                    RequirePlcInside(area, lane[index].ModuleAnchor);
                    RequirePlcInside(area, lane[index].FieldAnchor);
                }
            }

            var resolved = new Dictionary<string, object>(spec, StringComparer.Ordinal);
            resolved["left"] = left;
            resolved["right"] = right;
            resolved["bottom"] = bottom;
            resolved["top"] = top;
            resolved["points"] = legs.Select(leg => {
                var row = new Dictionary<string, object>(leg.Point, StringComparer.Ordinal);
                row["x"] = leg.ModuleAnchor.X;
                row["y"] = leg.ModuleAnchor.Y;
                if (!Has(row, "variant")) row["variant"] = leg.Above ? 0 : 2;
                return row;
            }).ToArray();
            var moduleDevice = Device(drawing, moduleId);
            var fittedModuleDevice = new Dictionary<string, object>(moduleDevice, StringComparer.Ordinal);
            fittedModuleDevice["partLabel"] = new Dictionary<string, object> {
                { "x", Math.Max(4, area.Grid) }, { "y", -(top - bottom) / 2 }, { "height", 1.6 }
            };
            drawing.Spec.Value = resolved;
            drawing.Devices[moduleId] = fittedModuleDevice;
            try { Plc(drawing); }
            finally
            {
                drawing.Spec.Value = spec;
                drawing.Devices[moduleId] = moduleDevice;
            }
            foreach (var leg in legs)
            {
                if (leg.Spare) ReadPlcModulePin(drawing, leg.Point, leg.Above);
                PlacePlcTerminalCaptions(drawing, leg);
            }

            foreach (var field in rows.Keys.ToArray())
            {
                var exact = new Dictionary<string, object>(rows[field], StringComparer.Ordinal);
                exact["nativeSymbolOnly"] = true;
                if (Name(exact, "role") != "interruption")
                {
                    exact["fixedLabels"] = true;
                    exact["clearDefaultLabels"] = true;
                    double captionX = Math.Max(4, area.Grid);
                    if (!Has(exact, "tagLabel")) exact["tagLabel"] = PlcCaption(captionX, 4);
                    if (!Has(exact, "partLabel")) exact["partLabel"] = PlcCaption(captionX, 0);
                    if (!Has(exact, "functionLabel")) exact["functionLabel"] = PlcCaption(captionX, -4);
                }
                rows[field] = exact;
            }
            foreach (var group in legs.Where(leg => !leg.Spare).GroupBy(leg => leg.Above))
                PlacePowerRows(drawing, rows, group.GroupBy(leg => Required(leg.Field, "id"))
                    .ToDictionary(leg => leg.Key, leg => leg.First().FieldAnchor,
                    StringComparer.Ordinal), area, group.Key);
            RemoveDuplicatePlcFieldCaptions(drawing, rows);

            var evidence = new List<object>();
            foreach (var rail in legs.Where(item => item.Rail != null).GroupBy(item => item.Rail))
            {
                var firstLeg = rail.First();
                var feed = ReadPowerPin(drawing, firstLeg.Field, PinBase.Directions.Down);
                if (!Near(feed.Point.X, firstLeg.ModuleAnchor.X))
                {
                    var origin = feed.Symbol.Location;
                    feed.Symbol.Location = new PointD(origin.X + firstLeg.ModuleAnchor.X - feed.Point.X, origin.Y);
                    feed = ReadPowerPin(drawing, firstLeg.Field, PinBase.Directions.Down);
                }
                RequirePlcInside(area, feed.Point);
                var exits = rail.Select(leg => ReadPlcModulePin(drawing, leg.Point, true)).ToArray();
                foreach (var exit in exits)
                {
                    RequirePlcInside(area, exit.Point);
                    TrackAutoNet(drawing, exit, "plc-rail:" + rail.Key);
                }
                TrackAutoNet(drawing, feed, "plc-rail:" + rail.Key);
                double y = area.Snap((feed.Point.Y + exits.Max(exit => exit.Point.Y)) / 2);
                PlaceComb(drawing, exits.Select(exit => new Dictionary<string, object> {
                    { "rail", exit.Id }, { "railPin", exit.Name }
                }), feed.Reference(), "rail", y);
            }
            foreach (var leg in legs.Where(item => !item.Spare && item.Rail == null))
            {
                var module = ReadPlcModulePin(drawing, leg.Point, leg.Above);
                var field = CircuitEndpoint(drawing, leg.Field, new HashSet<string>(StringComparer.Ordinal));
                var facing = PinDirection(field);
                bool straight = facing == (leg.Above ? PinBase.Directions.Down : PinBase.Directions.Up);
                // The approved symbol variant can face away from the module. Keep the native
                // variant and provide a separate return lane within this channel's column.
                double targetX = leg.FieldAnchor.X + (straight ? 0 : (facing == PinBase.Directions.Right ? -2 : 2) * area.Grid);
                if (!Near(field.Point.X, targetX) || !Near(field.Point.Y, leg.FieldAnchor.Y))
                {
                    var origin = field.Symbol.Location;
                    field.Symbol.Location = new PointD(origin.X + targetX - field.Point.X,
                        origin.Y + leg.FieldAnchor.Y - field.Point.Y);
                    field = ReadPowerPin(drawing, leg.Field, facing);
                }
                if (!Near(module.Point.X, leg.ModuleAnchor.X) || !Near(module.Point.Y, leg.ModuleAnchor.Y) ||
                    !Near(field.Point.X, targetX) || !Near(field.Point.Y, leg.FieldAnchor.Y) ||
                    (leg.Above ? field.Point.Y <= module.Point.Y : field.Point.Y >= module.Point.Y))
                    throw new ArgumentException("Actual native PLC and field pins cannot form the reserved straight lane for " + module.Id + ".");
                RequirePlcInside(area, module.Point);
                RequirePlcInside(area, field.Point);
                TrackAutoNet(drawing, module, module.Id);
                TrackAutoNet(drawing, field, module.Id);
                PointD[] vertices;
                if (straight)
                    vertices = new[] { module.Point, field.Point };
                else if (facing == PinBase.Directions.Up || facing == PinBase.Directions.Down)
                {
                    double bendY = field.Point.Y + (leg.Above ? 1 : -1) * Math.Max(8, 2 * area.Grid);
                    var bend = new PointD(module.Point.X, bendY);
                    var turn = new PointD(field.Point.X, bendY);
                    RequirePlcInside(area, bend);
                    RequirePlcInside(area, turn);
                    vertices = new[] { module.Point, bend, turn, field.Point };
                }
                else vertices = AutoCircuitRoute(drawing, area, module, field);
                NativePath(drawing, vertices);
                if (leg.Number.Length != 0)
                    PlaceWireNumber(drawing, module.Symbol, module.Index, field.Symbol, field.Index, leg.Number,
                        new PointD((vertices[0].X + vertices[1].X) / 2, (vertices[0].Y + vertices[1].Y) / 2));
                Expect(drawing, module.Symbol, module.Index, field.Symbol, field.Index);
                evidence.Add(new { modulePoint = module.Id, pin = Required(leg.Point, "pin"), fieldPoint = field.Id,
                    fieldPin = field.Name, x = module.Point.X, moduleY = module.Point.Y, fieldY = field.Point.Y });
            }
            var fieldRailLevels = new Dictionary<bool, List<double>> {
                { true, new List<double>() }, { false, new List<double>() }
            };
            foreach (var rail in commonRails.Where(entry => Table(entry.Value, "branches").Any()))
                PlacePlcFieldRail(drawing, area, rows, rail.Key, rail.Value, fieldRailLevels);
            foreach (var placed in drawing.Page.AllFirstLevelPlacements)
                foreach (var point in placed.GetBoundingBox())
                    RequirePlcInside(area, point);
            drawing.LayoutEvidence = new { mode = "auto", frame = area.Frame, grid = area.Grid, topology = "plc",
                orientation = "horizontal",
                moduleBounds = new { left, right, bottom, top }, routes = evidence.ToArray(),
                spareChannels = legs.Count(leg => leg.Spare), commonRails = commonRails.Count,
                expectedConnections = drawing.ExpectedConnections.Count };
        }

        private static bool PlcUpperRow(Drawing drawing, IDictionary<string, object> point)
        {
            string side = Name(point, "moduleSide");
            if (side == "top" || side == "bottom") return side == "top";
            if (side.Length != 0) throw new ArgumentException("PLC moduleSide must be top or bottom.");
            if (Has(point, "variant"))
            {
                var ports = Variant(drawing, "SPECIAL", "PLCCP", Integer(point, "variant", 0)).ConnectionPoints;
                if (ports.Length == 1 && ports[0].Direction == PinBase.Directions.Up) return true;
                if (ports.Length == 1 && ports[0].Direction == PinBase.Directions.Down) return false;
                throw new ArgumentException("Use a verified upward or downward PLCCP variant in automatic layout.");
            }
            return !IsOutput(point);
        }

        private static IDictionary<string, object> PlcCaption(double x, double y)
        {
            return new Dictionary<string, object> { { "x", x }, { "y", y }, { "height", 1.5 } };
        }

        private static void PlacePlcTerminalCaptions(Drawing drawing, PlcLeg leg)
        {
            var terminal = (Function)drawing.Functions[Required(leg.Point, "id")];
            var ids = new[] { Property(20022, 1), (AnyPropertyId)Properties.Function.FUNC_PLCADDRESS,
                Property(20301), (AnyPropertyId)Properties.Function.FUNC_TEXT };
            foreach (var old in terminal.PropertyPlacements.Where(p => ids.Any(id => p.DisplayedProperty.AsInt == id.AsInt)).ToArray())
                old.Remove();
            double sign = leg.Above ? 1 : -1;
            for (int i = 0; i < ids.Length; i++)
                EplanApiToolkit.AppendProperty(terminal, ids[i], new PointD(1.5, sign * (1.6 + i * 2.4)), 1.5,
                    leg.Above ? G.TextBase.JustificationType.BottomLeft : G.TextBase.JustificationType.TopLeft);
        }

        private static void PlacePlcFieldRail(Drawing drawing, PowerArea area,
            IDictionary<string, IDictionary<string, object>> rows, string key, IDictionary<string, object> rail,
            IDictionary<bool, List<double>> fieldRailLevels)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            var taps = Table(rail, "branches").Select(branch => CircuitEndpoint(drawing, branch, used))
                .OrderBy(pin => pin.Point.X).ToArray();
            var direction = PinDirection(taps[0]);
            bool upper = direction == PinBase.Directions.Up;
            if ((!upper && direction != PinBase.Directions.Down) || taps.Any(pin => PinDirection(pin) != direction) ||
                taps.Select(pin => pin.Point.X).Distinct().Count() != taps.Length)
                throw new ArgumentException("A PLC field rail needs distinct columns with all verified taps facing the same outer rail: " + key);
            double sign = upper ? 1 : -1;
            double outer = upper ? taps.Max(pin => pin.Point.Y) : taps.Min(pin => pin.Point.Y);
            double railY = area.Snap(outer + sign * Math.Max(8, 2 * area.Grid));
            var reference = Object(rail, "feed");
            string id = Required(reference, "id");
            double feedX = area.Snap(taps[0].Point.X - Math.Max(12, 3 * area.Grid));
            var anchor = new PointD(feedX, railY);
            PlacePowerRows(drawing, rows, new Dictionary<string, PointD> { { id, anchor } }, area, upper);
            var feed = CircuitEndpoint(drawing, reference, used);
            var feedDirection = PinDirection(feed);
            if (feedDirection != PinBase.Directions.Right &&
                feedDirection != (upper ? PinBase.Directions.Down : PinBase.Directions.Up))
                throw new ArgumentException("A PLC field rail feed must face right or point toward its bus from outside: " + key);
            bool elbow = feedDirection != PinBase.Directions.Right;
            var foreignPins = new List<PointD>();
            var tapPins = new HashSet<string>(taps.Select(tap => Key(tap.Symbol, tap.Index)), StringComparer.Ordinal);
            foreach (var symbol in drawing.Functions.Values.Where(symbol => !symbol.Equals(feed.Symbol)))
            {
                var function = symbol as Function;
                int count = function != null ? function.Pins.Length : (symbol is InterruptionPoint ? 1 : 0);
                for (int i = 0; i < count; i++)
                    if (!tapPins.Contains(Key(symbol, i))) foreignPins.Add(AbsolutePin(symbol, i));
            }
            railY = ReservePlcFieldRailLevel(drawing, area, key, fieldRailLevels[upper], railY, sign,
                feedX, elbow, taps, foreignPins);
            double feedY = railY + (elbow ? sign * 2 * area.Grid : 0);
            feed.Symbol.Location = new PointD(feed.Symbol.Location.X + feedX - feed.Point.X,
                feed.Symbol.Location.Y + feedY - feed.Point.Y);
            feed = ReadPowerPin(drawing, reference, feedDirection);
            RequirePlcInside(area, feed.Point);
            var start = new PointD(feedX, railY);
            var end = new PointD(taps.Last().Point.X, railY);
            RequirePlcInside(area, start);
            RequirePlcInside(area, end);
            NativePath(drawing, elbow ? new[] { feed.Point, start, end } : new[] { feed.Point, end });
            string net = "plc-field-rail:" + key;
            TrackAutoNet(drawing, feed, net);
            for (int i = 0; i < taps.Length; i++)
            {
                var tap = taps[i];
                var joint = new PointD(tap.Point.X, railY);
                NativePath(drawing, new[] { joint, tap.Point });
                if (i + 1 == taps.Length) EplanSchematicDsl.AddCorner(drawing.Page, joint, false, !upper);
                else EplanSchematicDsl.AddTee(drawing.Page, joint, upper ? EplanSchematicDsl.TeeStem.Down : EplanSchematicDsl.TeeStem.Up);
                TrackAutoNet(drawing, tap, net);
                Expect(drawing, feed.Symbol, feed.Index, tap.Symbol, tap.Index);
            }
            string number = Name(rail, "number");
            if (number.Length != 0)
                PlaceWireNumber(drawing, feed.Symbol, feed.Index, taps[0].Symbol, taps[0].Index, number,
                    new PointD((feedX + taps[0].Point.X) / 2, railY), Name(rail, "color"), null, true);
        }

        private static double ReservePlcFieldRailLevel(Drawing drawing, PowerArea area, string key,
            List<double> occupied, double nominalY, double sign, double feedX, bool elbow, PowerPin[] taps,
            List<PointD> foreignPins)
        {
            // Moving the trunk alone can leave its new drops crossing an inner live bus.
            // Check the complete conductor footprint before creating native corners or tees.
            foreach (var tap in taps) RequirePlcInside(area, tap.Point);
            for (double y = nominalY; y >= area.Bottom && y <= area.Top; y += sign * 2 * area.Grid)
            {
                var start = new PointD(feedX, y);
                var end = new PointD(taps[taps.Length - 1].Point.X, y);
                RequirePlcInside(area, start);
                RequirePlcInside(area, end);
                var feed = new PointD(feedX, y + (elbow ? sign * 2 * area.Grid : 0));
                if (feed.Y < area.Bottom || feed.Y > area.Top) break;
                RequirePlcInside(area, feed);
                if (occupied.Any(level => Math.Abs(level - y) < area.Grid)) continue;
                var drops = taps.Select(tap => new[] { tap.Point, new PointD(tap.Point.X, y) }).ToList();
                if (elbow) drops.Add(new[] { feed, start });
                if (!ClearCircuitBus(drawing, area, drops.ToArray(), start, end, foreignPins)) continue;
                occupied.Add(y);
                return y;
            }
            throw new ArgumentException("No separate PLC field rail fits " + key +
                " inside the drawing frame without touching another conductor or terminal. Group the branch columns or split this page.");
        }

        // Used by the shared drawing-details stage for both specified and automatic coordinates.
        private static void ArrangePlcRelayContactImages(Drawing drawing)
        {
            if (drawing.Spec.Section != "plcModulePages" && drawing.Spec.Section != "fieldPages") return;
            var coils = drawing.Page.Functions.Where(f => f.IsValid && f.IsPlaced && f.IsMainFunction &&
                f.FunctionDefinition != null && f.FunctionDefinition.FunctionCategory == Eplan.EplApi.Base.Enums.FunctionCategory.Coil &&
                (f.ContactImage != null || (f.SymbolVariant != null && f.SymbolVariant.SymbolName.StartsWith("K", StringComparison.OrdinalIgnoreCase))))
                .OrderBy(f => f.Location.X).ThenByDescending(f => f.Location.Y).ToArray();
            if (coils.Length == 0) return;
            var area = ReadPowerArea(drawing.Page);
            var occupied = drawing.Page.AllFirstLevelPlacements.OfType<Function>()
                .Where(item => item.IsValid && item.IsPlaced)
                .Select(item => item.GetBoundingBox()).Where(box => box != null && box.Length == 2)
                .Select(box => PlcRectangle(box[0], box[1])).ToList();
            occupied.AddRange(drawing.PathSegments.Select(segment => PlcRectangle(segment.Item1, segment.Item2)));
            double step = Math.Max(4, area.Grid);
            for (int i = 0; i < coils.Length; i++)
            {
                var coil = coils[i];
                var image = coil.ContactImage;
                if (image == null)
                {
                    image = new G.ContactImage();
                    image.Create(coil, true);
                }
                var box = image.GetBoundingBox();
                var current = image.Location;
                var extent = box != null && box.Length == 2 ? PlcRectangle(box[0], box[1]) : null;
                // A coil with no published contacts yet has an empty native extent.
                // Reserve an individual 24 x 12 mm cell until its references are published.
                double dx = extent != null && extent[2] - extent[0] > .01 ? extent[0] - current.X : -12;
                double dy = extent != null && extent[3] - extent[1] > .01 ? extent[1] - current.Y : -6;
                double width = extent == null ? 24 : Math.Max(24, extent[2] - extent[0]);
                double height = extent == null ? 12 : Math.Max(12, extent[3] - extent[1]);
                var preferred = new PointD(coil.Location.X + 3 * step, coil.Location.Y - (i % 2 == 0 ? 4 : 7) * step);
                double[] selected = null;
                double distance = Double.PositiveInfinity;
                for (double x = area.Snap(area.Left) + step; x + width <= area.Right; x += step)
                    for (double y = area.Snap(area.Bottom) + step; y + height <= area.Top; y += step)
                    {
                        double rank = Math.Abs(x - dx - preferred.X) + Math.Abs(y - dy - preferred.Y);
                        if (rank >= distance) continue;
                        var cell = new[] { x, y, x + width, y + height };
                        if (occupied.Any(other => PlcOverlap(cell, other))) continue;
                        selected = cell;
                        distance = rank;
                    }
                if (selected == null)
                    throw new ArgumentException("No independent contact-image area remains for " + coil.Name + ". Split the relay row or enlarge the approved frame.");
                image.Location = new PointD(selected[0] - dx, selected[1] - dy);
                // Both 2025 and 2027 document that assigning Location enables AutoAlign.
                image.AutoAlign = false;
                var actual = image.GetBoundingBox();
                if (image.AutoAlign || !Near(image.Location.X, selected[0] - dx) || !Near(image.Location.Y, selected[1] - dy))
                    throw new InvalidOperationException("Native contact image did not retain its manual anchor: " + coil.Name);
                if (actual != null && actual.Length == 2 &&
                    Math.Abs(actual[1].X - actual[0].X) > .01 && Math.Abs(actual[1].Y - actual[0].Y) > .01)
                {
                    var measured = PlcRectangle(actual[0], actual[1]);
                    if (occupied.Any(other => PlcOverlap(measured, other)))
                        throw new InvalidOperationException("Native contact-image readback overlaps occupied geometry: " + coil.Name);
                    foreach (var corner in actual) RequirePlcInside(area, corner);
                    occupied.Add(measured);
                }
                occupied.Add(selected);
            }
        }

        private static double[] PlcRectangle(PointD a, PointD b)
        {
            return new[] { Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y) };
        }

        private static bool PlcOverlap(double[] a, double[] b)
        {
            const double margin = 1.5;
            return a[0] < b[2] + margin && a[2] > b[0] - margin &&
                a[1] < b[3] + margin && a[3] > b[1] - margin;
        }

        private static void RemoveDuplicatePlcFieldCaptions(Drawing drawing,
            IDictionary<string, IDictionary<string, object>> rows)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows.Values.Where(entry => Name(entry, "symbol") == "DCP"))
            {
                string tag = First(row, "tag", "name");
                if (tag.Length == 0)
                    tag = First(Device(drawing, Required(row, "deviceId")), "tag", "deviceTag");
                if (tag.Length != 0)
                    names.Add(drawing.Tag(tag));
            }
            foreach (var box in drawing.Page.AllFirstLevelPlacements.OfType<BoxedDevice>()
                .Where(item => names.Contains(item.Name)))
                // The native boxed-device caption remains. Only the supplemental local text near the pin is redundant.
                foreach (var property in box.PropertyPlacements.Where(item =>
                    !item.IsDocked && item.DisplayedProperty.AsInt == 20011).ToArray())
                    property.Remove();
        }

        private static PowerPin ReadPlcModulePin(Drawing drawing, IDictionary<string, object> point, bool above)
        {
            string id = Required(point, "id"), approved = Required(point, "pin");
            SymbolReference reference;
            var names = approved.Split(new[] { ':' }, 2);
            if (!drawing.Functions.TryGetValue(id, out reference))
                throw new ArgumentException("No actual native module point was placed: " + id + ".");
            var terminal = reference as Function;
            if (terminal == null || terminal.Pins.Length != 1)
                throw new ArgumentException("Expected one native pin on PLC point " + id + ".");
            string native = terminal.Pins[0].Name;
            if ((native != approved && native != names.Last()) ||
                (names.Length == 2 && (string)terminal.Properties.FUNC_PLCPLUG_DESIGNATION_MANUAL != names[0]))
                throw new ArgumentException("Native PLC terminal designation differs from the approved pin " + approved + ".");
            return ReadPowerPin(drawing, new Dictionary<string, object> { { "id", id }, { "pin", native } },
                above ? PinBase.Directions.Up : PinBase.Directions.Down);
        }

        private static void RequirePlcInside(PowerArea area, PointD point)
        {
            if (point.X < area.Left || point.X > area.Right || point.Y < area.Bottom || point.Y > area.Top)
                throw new ArgumentException("PLC auto layout exceeds the fitted plot-frame working area. " +
                    "Use a larger approved frame or split the point presentation without reassigning hardware.");
        }
    }
}
