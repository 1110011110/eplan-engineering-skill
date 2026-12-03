using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Eplan.EplApi.Base;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanStandardGenerators
    {
        private static void Overview(Drawing drawing, bool auto)
        {
            var spec = drawing.Spec.Value;
            var area = ReadPowerArea(drawing.Page);
            int counter = Int32.Parse(drawing.Spec.Counter.Split('.')[0], Invariant);
            if (counter == 1)
            {
                Required(spec, "dxfEvidence");
                var entities = ReadDrawingDxf(spec);
                var registration = Object(spec, "dxfRegistration");
                var origin = auto ? FitDxfOrigin(area, entities, out registration) :
                    new PointD(Number(registration, "x"), Number(registration, "y"));
                double scale = Positive(registration, "scale");
                foreach (var placement in EplanApiToolkit.RenderDxfGeometry(drawing.Page, entities, origin, scale))
                    foreach (var point in placement.GetBoundingBox()) area.RequireInside(point);
                drawing.LayoutEvidence = new { mode = auto ? "auto" : "explicit", family = drawing.Spec.Section,
                    kind = "mechanical-dxf", entityCount = entities.Count, scale = scale };
                return;
            }
            if (counter != 2)
                throw new ArgumentException("Use overview page /1 for mechanical DXF and /2 for equipment and route diagrams.");
            var topology = Object(spec, "overviewTopology");
            Required(topology, "layoutEvidence");
            var floorplan = Object(topology, "floorplan");
            if (floorplan.Count != 0)
            {
                RenderOverviewFloorplan(drawing, area, floorplan);
                return;
            }
            var devices = Table(topology, "devices").ToArray();
            var paths = Table(topology, "paths").ToArray();
            if (devices.Length == 0 || paths.Length == 0)
                throw new ArgumentException("The equipment overview requires actual devices and reviewed power or control paths.");
            var anchors = new Dictionary<string, PointD>(StringComparer.Ordinal);
            var bounds = new Dictionary<string, PointD[]>(StringComparer.Ordinal);
            double pitch = (area.Right - area.Left) / (devices.Length + 1);
            for (int index = 0; index < devices.Length; index++)
            {
                var device = devices[index];
                string id = Required(device, "deviceId");
                string text = Required(Device(drawing, id), "tag", "deviceTag");
                var origin = auto ? new PointD(area.Snap(area.Left + (index + 1) * pitch), area.Snap((area.Top + area.Bottom) / 2)) : Point(device);
                double width = Positive(device, "widthMm"), height = Positive(device, "heightMm");
                var left = new PointD(origin.X - width / 2, origin.Y - height / 2);
                var right = new PointD(origin.X + width / 2, origin.Y + height / 2);
                area.RequireInside(left);
                area.RequireInside(right);
                if (auto && width + area.Grid >= pitch)
                    throw new ArgumentException("Equipment outlines collide in the measured overview frame. Split the overview.");
                DrawRectangle(drawing.Page, left, right);
                if (Has(device, "caption"))
                {
                    Label(drawing.Page, drawing.Tag(text), new PointD(left.X + 3, right.Y - 7), 2);
                    Label(drawing.Page, Required(device, "caption"), new PointD(left.X + 3, right.Y - 15), 2.7);
                    Label(drawing.Page, Required(device, "detail"), new PointD(left.X + 3, right.Y - 23), 2);
                    Label(drawing.Page, Required(device, "drawingRef"), new PointD(left.X + 3, right.Y - 31), 2);
                }
                else Label(drawing.Page, text, new PointD(left.X + area.Grid / 2, origin.Y), 1.8);
                bounds.Add(id, new[] { left, right });
                anchors.Add(id + ":power", new PointD(origin.X, left.Y));
                anchors.Add(id + ":control", new PointD(origin.X, right.Y));
            }
            var lanes = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var path in paths)
            {
                Required(path, "evidence");
                string kind = Required(path, "kind");
                if (kind != "power" && kind != "control")
                    throw new ArgumentException("Classify each overview route as power or control.");
                var from = anchors[Required(path, "from") + ":" + kind];
                var to = anchors[Required(path, "to") + ":" + kind];
                if (!auto && Has(path, "fromSide")) from = OverviewEdge(bounds[Required(path, "from")], path, "from");
                if (!auto && Has(path, "toSide")) to = OverviewEdge(bounds[Required(path, "to")], path, "to");
                bool power = kind == "power";
                int ordinal;
                lanes.TryGetValue(kind, out ordinal);
                double lane = power ? Math.Min(from.Y, to.Y) - (1 + ordinal) * area.Grid :
                    Math.Max(from.Y, to.Y) + (1 + ordinal) * area.Grid;
                var intermediate = auto ? new[] { new PointD(from.X, lane), new PointD(to.X, lane) } :
                    Table(path, "corners").Select(Point).ToArray();
                var points = new[] { from }.Concat(intermediate).Concat(new[] { to }).ToArray();
                short color = power ? (short)1 : (short)5;
                var route = new List<EplanApiToolkit.DxfEntity>();
                for (int index = 1; index < points.Length; index++)
                {
                    area.RequireInside(points[index - 1]);
                    area.RequireInside(points[index]);
                    if (Near(points[index - 1].X, points[index].X) == Near(points[index - 1].Y, points[index].Y))
                        throw new ArgumentException("Overview paths must consist of nonzero orthogonal segments.");
                    route.Add(new EplanApiToolkit.DxfEntity { Type = "LINE", Points = new[] { points[index - 1], points[index] },
                        ColorId = color, LineWidth = .25 });
                }
                EplanApiToolkit.RenderDxfGeometry(drawing.Page, route, new PointD(0, 0), 1);
                lanes[kind] = ordinal + 1;
            }
            var labels = Table(topology, "annotations").ToArray();
            foreach (var label in labels)
            {
                var position = Point(label);
                area.RequireInside(position);
                Label(drawing.Page, Required(label, "text"), position, Positive(label, "heightMm"));
            }
            double legendCenter = (area.Left + area.Right) / 2;
            double legendY = anchors.Values.Min(point => point.Y) - Math.Max(18, 5 * area.Grid);
            if (labels.Length == 0 && lanes.ContainsKey("control"))
                Label(drawing.Page, "Control and network route", new PointD(legendCenter - 31, legendY), 1.8);
            if (labels.Length == 0 && lanes.ContainsKey("power"))
                Label(drawing.Page, "Power route", new PointD(legendCenter + 10, legendY), 1.8);
            drawing.LayoutEvidence = new { mode = auto ? "auto" : "explicit", family = drawing.Spec.Section,
                kind = "equipment-route-overview", devices = devices.Length, paths = paths.Length };
        }

        private static void RenderOverviewFloorplan(Drawing drawing, PowerArea area, IDictionary<string, object> floorplan)
        {
            var page = drawing.Page;
            int shapeCount = 0;
            foreach (var shape in Table(floorplan, "graphics"))
            {
                PlaceSpecGraphic(page, shape);
                shapeCount++;
            }
            int nodeCount = 0;
            foreach (var node in Table(floorplan, "nodes"))
            {
                double cx = Number(node, "x"), cy = Number(node, "y");
                short col = (short)Integer(node, "colorId", 14);
                var outer = new G.Arc();
                outer.Create(page);
                outer.SetCircle(new PointD(cx, cy), Number(node, "radiusMm", 1.8));
                outer.Pen = new G.Pen(col, 0, 1, .28, outer.Pen.LineEndType);
                var inner = new G.Arc();
                inner.Create(page);
                inner.SetCircle(new PointD(cx, cy), .4);
                inner.Pen = new G.Pen(col, 0, 1, .24, inner.Pen.LineEndType);
                nodeCount++;
            }
            var table = Object(floorplan, "equipmentTable");
            if (table.Count != 0)
            {
                double tx = Number(table, "x"), ty = Number(table, "y");
                double col1 = Positive(table, "col1WidthMm"), col2 = Positive(table, "col2WidthMm");
                double rowH = Number(table, "rowHeightMm", 6.2);
                var rows = Table(table, "rows").ToArray();
                double totalH = (rows.Length + 1) * rowH;
                var border = new G.Rectangle();
                border.Create(page);
                border.SetArea(new PointD(tx, ty - totalH), new PointD(tx + col1 + col2, ty));
                border.Pen = new G.Pen(0, 0, 1, .24, border.Pen.LineEndType);
                var divider = new G.Line();
                divider.Create(page, new PointD(tx + col1, ty - totalH), new PointD(tx + col1, ty));
                divider.Pen = new G.Pen(0, 0, 1, .20, divider.Pen.LineEndType);
                var hdr1 = EplanSchematicDsl.AddZoneLabel(page, First(table, "col1Header").Length != 0 ? First(table, "col1Header") : "符号",
                    new PointD(tx + col1 / 2, ty - rowH / 2), 1.65);
                hdr1.Justification = G.TextBase.JustificationType.MiddleCenter;
                hdr1.TextColorId = 0;
                var hdr2 = EplanSchematicDsl.AddZoneLabel(page, First(table, "col2Header").Length != 0 ? First(table, "col2Header") : "名称",
                    new PointD(tx + col1 + col2 / 2, ty - rowH / 2), 1.65);
                hdr2.Justification = G.TextBase.JustificationType.MiddleCenter;
                hdr2.TextColorId = 0;
                for (int i = 0; i < rows.Length; i++)
                {
                    double yLine = ty - (i + 1) * rowH;
                    var rule = new G.Line();
                    rule.Create(page, new PointD(tx, yLine), new PointD(tx + col1 + col2, yLine));
                    rule.Pen = new G.Pen(0, 0, 1, i == 0 ? .22 : .14, rule.Pen.LineEndType);
                    double cy = yLine - rowH / 2;
                    var c1 = EplanSchematicDsl.AddZoneLabel(page, Required(rows[i], "symbol"), new PointD(tx + col1 / 2, cy), 1.45);
                    c1.Justification = G.TextBase.JustificationType.MiddleCenter;
                    c1.TextColorId = 5;
                    var c2 = EplanSchematicDsl.AddZoneLabel(page, Required(rows[i], "name"), new PointD(tx + col1 + 2.5, cy), 1.45);
                    c2.Justification = G.TextBase.JustificationType.MiddleLeft;
                    c2.TextColorId = 5;
                }
            }
            foreach (var annotation in Table(floorplan, "annotations"))
            {
                var anchor = Point(annotation);
                var label = EplanSchematicDsl.AddZoneLabel(page, Required(annotation, "text"), anchor,
                    Positive(annotation, "heightMm"));
                label.TextColorId = (short)Integer(annotation, "colorId", 5);
                string align = Name(annotation, "align");
                label.Justification = align.Length != 0 ? ParseTextJustification(align) : G.TextBase.JustificationType.BottomLeft;
            }
            drawing.LayoutEvidence = new { mode = "explicit", family = drawing.Spec.Section,
                kind = "equipment-route-floorplan", shapes = shapeCount, nodes = nodeCount };
        }

        private static PointD OverviewEdge(PointD[] bounds, IDictionary<string, object> route, string end)
        {
            var a = bounds[0]; var b = bounds[1];
            double x = (a.X + b.X) / 2, y = (a.Y + b.Y) / 2, offset = Number(route, end + "Offset", 0);
            string side = Required(route, end + "Side");
            if (side == "left" || side == "right")
            {
                if (y + offset <= a.Y || y + offset >= b.Y) throw new ArgumentException("Overview side port outside card.");
                return new PointD(side == "left" ? a.X : b.X, y + offset);
            }
            if ((side != "top" && side != "bottom") || x + offset <= a.X || x + offset >= b.X)
                throw new ArgumentException("Invalid overview card port.");
            return new PointD(x + offset, side == "top" ? b.Y : a.Y);
        }

        private static void PlaceDoorCutouts(Drawing drawing)
        {
            var spec = drawing.Spec.Value;
            if (drawing.Spec.Counter != "805" || Name(spec, "embeddedForm").Length == 0)
                throw new ArgumentException("A native /805 door layout requires its approved four-column embedded panel form.");
            Required(spec, "dxfEvidence");
            var registration = Object(spec, "dxfRegistration");
            if (!Has(registration, "x", "y", "scale"))
                throw new ArgumentException("A door cutout DXF requires measured registration to the panel origin.");
            var area = ReadPowerArea(drawing.Page);
            var panels = drawing.Page.Functions.Where(item => item.SymbolVariant.SymbolName == "PAN").ToArray();
            if (panels.Length != 1) throw new ArgumentException("The door page needs one native panel outline.");
            PointD[] outline = panels[0].GetBoundingBox();
            var origin = new PointD(outline.Min(point => point.X) + Number(registration, "x"),
                outline.Min(point => point.Y) + Number(registration, "y"));
            foreach (var drawingObject in EplanApiToolkit.RenderDxfGeometry(drawing.Page, ReadDrawingDxf(spec),
                origin, Positive(registration, "scale")))
                foreach (var point in drawingObject.GetBoundingBox()) area.RequireInside(point);
        }

        private static IList<EplanApiToolkit.DxfEntity> ReadDrawingDxf(IDictionary<string, object> spec)
        {
            string path = Required(spec, "dxfPath");
            if (!String.Equals(Path.GetExtension(path), ".dxf", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Provide an approved ASCII DXF file for mechanical geometry.");
            using (var reader = new StreamReader(path))
            {
                var entities = EplanApiToolkit.ReadDxfGeometry(reader);
                if (entities.Count == 0)
                    throw new ArgumentException("The DXF asset contains no supported geometry.");
                return entities;
            }
        }

        private static PointD FitDxfOrigin(PowerArea area, IEnumerable<EplanApiToolkit.DxfEntity> entities,
            out IDictionary<string, object> registration)
        {
            var points = entities.SelectMany(entity => entity.Points.SelectMany(point => {
                // Radius padding gives a safe fit for both full circles and arcs.
                double padding = entity.Radius > 0 ? entity.Radius : entity.TextHeight;
                return new[] { new PointD(point.X - padding, point.Y - padding),
                    new PointD(point.X + padding, point.Y + padding) };
            })).ToArray();
            double left = points.Min(point => point.X), right = points.Max(point => point.X);
            double bottom = points.Min(point => point.Y), top = points.Max(point => point.Y);
            if (Near(left, right) && Near(top, bottom))
                throw new ArgumentException("The reviewed mechanical drawing has no measurable extent.");
            double scale = Math.Min(1, Math.Min((area.Right - area.Left) * .86 / Math.Max(right - left, .001),
                (area.Top - area.Bottom) * .86 / Math.Max(top - bottom, .001)));
            registration = new Dictionary<string, object> { { "scale", scale } };
            return new PointD((area.Left + area.Right - (left + right) * scale) / 2,
                (area.Bottom + area.Top - (bottom + top) * scale) / 2);
        }
    }
}
