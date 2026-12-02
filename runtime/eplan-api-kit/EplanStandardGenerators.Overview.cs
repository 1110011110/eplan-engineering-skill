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
            var devices = Table(topology, "devices").ToArray();
            var paths = Table(topology, "paths").ToArray();
            if (devices.Length == 0 || paths.Length == 0)
                throw new ArgumentException("The equipment overview requires actual devices and reviewed power or control paths.");
            var anchors = new Dictionary<string, PointD>(StringComparer.Ordinal);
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
                Label(drawing.Page, text, new PointD(left.X + area.Grid / 2, origin.Y), 1.8);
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
            double legendCenter = (area.Left + area.Right) / 2;
            double legendY = anchors.Values.Min(point => point.Y) - Math.Max(18, 5 * area.Grid);
            if (lanes.ContainsKey("control"))
                Label(drawing.Page, "Control and network route", new PointD(legendCenter - 31, legendY), 1.8);
            if (lanes.ContainsKey("power"))
                Label(drawing.Page, "Power route", new PointD(legendCenter + 10, legendY), 1.8);
            drawing.LayoutEvidence = new { mode = auto ? "auto" : "explicit", family = drawing.Spec.Section,
                kind = "equipment-route-overview", devices = devices.Length, paths = paths.Length };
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
