using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;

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
                legs.Add(new PlcLeg { Point = point, Field = field, Above = IsOutput(point), Number = Name(route, "number") });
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
                if (railPoints.Length == 0)
                    throw new ArgumentException("Specify each verified module power or common terminal on the rail.");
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
                legs.Add(new PlcLeg { Point = reserved, Above = IsOutput(spare), Spare = true });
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

            foreach (var field in rows.Keys.ToArray())
            {
                var exact = new Dictionary<string, object>(rows[field], StringComparer.Ordinal);
                exact["nativeSymbolOnly"] = true;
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
                var facing = leg.Above ? PinBase.Directions.Down : PinBase.Directions.Up;
                var field = ReadPowerPin(drawing, leg.Field, facing);
                if (!Near(field.Point.X, module.Point.X) || !Near(field.Point.Y, leg.FieldAnchor.Y))
                {
                    var origin = field.Symbol.Location;
                    field.Symbol.Location = new PointD(origin.X + module.Point.X - field.Point.X,
                        origin.Y + leg.FieldAnchor.Y - field.Point.Y);
                    field = ReadPowerPin(drawing, leg.Field, facing);
                }
                if (!Near(module.Point.X, leg.ModuleAnchor.X) || !Near(module.Point.Y, leg.ModuleAnchor.Y) ||
                    !Near(field.Point.X, module.Point.X) || !Near(field.Point.Y, leg.FieldAnchor.Y) ||
                    (leg.Above ? field.Point.Y <= module.Point.Y : field.Point.Y >= module.Point.Y))
                    throw new ArgumentException("Actual native PLC and field pins cannot form the reserved straight lane for " + module.Id + ".");
                RequirePlcInside(area, module.Point);
                RequirePlcInside(area, field.Point);
                TrackAutoNet(drawing, module, module.Id);
                TrackAutoNet(drawing, field, module.Id);
                var first = leg.Above ? module : field;
                var last = leg.Above ? field : module;
                Route(drawing, new Dictionary<string, object> { { "from", first.Reference() }, { "to", last.Reference() },
                    { "number", leg.Number } });
                evidence.Add(new { modulePoint = module.Id, pin = Required(leg.Point, "pin"), fieldPoint = field.Id,
                    fieldPin = field.Name, x = module.Point.X, moduleY = module.Point.Y, fieldY = field.Point.Y });
            }
            foreach (var placed in drawing.Page.AllFirstLevelPlacements)
                foreach (var point in placed.GetBoundingBox())
                    RequirePlcInside(area, point);
            drawing.LayoutEvidence = new { mode = "auto", frame = area.Frame, grid = area.Grid, topology = "plc",
                moduleBounds = new { left, right, bottom, top }, routes = evidence.ToArray(),
                spareChannels = legs.Count(leg => leg.Spare), commonRails = commonRails.Count,
                expectedConnections = drawing.ExpectedConnections.Count };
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
