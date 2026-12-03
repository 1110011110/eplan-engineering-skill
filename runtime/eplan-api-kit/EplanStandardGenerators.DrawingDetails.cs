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
        private static void PlaceDrawingDetails(Drawing drawing)
        {
            foreach (var rail in Table(drawing.Spec.Value, "commonRails"))
                PlaceCommonRail(drawing, rail);
            foreach (var loc in Table(drawing.Spec.Value, "locationBoxes"))
                PlaceSpecLocationBox(drawing, loc);
            foreach (var shape in Table(drawing.Spec.Value, "graphics"))
                PlaceSpecGraphic(drawing.Page, shape);
            foreach (var annotation in Table(drawing.Spec.Value, "annotations"))
            {
                var anchor = Point(annotation);
                short colorId = (short)Integer(annotation, "colorId", 7);
                double lineWidth = Number(annotation, "lineWidthMm", .18);
                if (Has(annotation, "width", "heightMm"))
                {
                    var frame = new G.Rectangle();
                    frame.Create(drawing.Page);
                    frame.SetArea(anchor, new PointD(anchor.X + Positive(annotation, "width"),
                        anchor.Y + Positive(annotation, "heightMm")));
                    frame.Pen = new G.Pen(colorId, 0, 1, lineWidth, frame.Pen.LineEndType);
                }
                if (!Has(annotation, "text")) continue;
                var label = EplanSchematicDsl.AddZoneLabel(drawing.Page, Required(annotation, "text"), anchor,
                    Positive(annotation, "height"));
                label.Rotation = Number(annotation, "rotationDegrees", 0) * Math.PI / 180;
                label.TextColorId = colorId;
                string align = Name(annotation, "align");
                if (align.Length != 0)
                    label.Justification = ParseTextJustification(align);
            }
        }

        private static void PlaceSpecLocationBox(Drawing drawing, IDictionary<string, object> loc)
        {
            string plant = Name(loc, "plant");
            if (plant.Length == 0) plant = drawing.Spec.Function;
            string location = Required(loc, "location").TrimStart('+');
            double x = Number(loc, "x"), y = Number(loc, "y");
            double w = Positive(loc, "width"), h = Positive(loc, "height");
            var bottomLeft = new PointD(x, y);
            var topRight = new PointD(x + w, y + h);
            var box = new LocationBox();
            box.Create(drawing.Page, Variant(drawing, "SPECIAL", "SC", 0));
            box.Location = new PointD(bottomLeft.X, topRight.Y);
            box.SetLogicalArea(bottomLeft, topRight);
            box.Name = "=" + plant + "+" + location;
            box.VisibleName = "+" + location;
            box.SwitchLocalPropertyPlacements(true);
            foreach (var existing in box.PropertyPlacements.ToArray()) existing.Remove();
            var tagPos = Object(loc, "tagOffset");
            var offset = tagPos.Count != 0 ? Point(tagPos) : new PointD(3, -1.5);
            EplanApiToolkit.AppendProperty(box, Property(20010), offset, Number(loc, "tagHeight", 2.0),
                G.TextBase.JustificationType.TopLeft);
            string label = Name(loc, "label");
            if (label.Length != 0)
            {
                var labelPos = Object(loc, "labelPos");
                var pos = labelPos.Count != 0 ? Point(labelPos) : new PointD(bottomLeft.X + w / 2, topRight.Y - 2.0);
                var t = EplanSchematicDsl.AddZoneLabel(drawing.Page, label, pos, Number(loc, "labelHeight", 1.7));
                t.TextColorId = (short)Integer(loc, "labelColorId", 5);
                string align = Name(loc, "labelAlign");
                t.Justification = align.Length != 0 ? ParseTextJustification(align) : G.TextBase.JustificationType.TopCenter;
            }
        }

        private static void PlaceSpecGraphic(Page page, IDictionary<string, object> shape)
        {
            string type = Required(shape, "type").ToLowerInvariant();
            short color = (short)Integer(shape, "colorId", 7);
            double lw = Number(shape, "lineWidthMm", .18);
            if (type == "line" || type == "dashedline")
            {
                double x1 = Number(shape, "x1"), y1 = Number(shape, "y1");
                double x2 = Number(shape, "x2"), y2 = Number(shape, "y2");
                if (type == "line")
                {
                    var seg = new G.Line();
                    seg.Create(page, new PointD(x1, y1), new PointD(x2, y2));
                    seg.Pen = new G.Pen(color, 0, 1, lw, seg.Pen.LineEndType);
                }
                else
                    DrawDashedSegment(page, x1, y1, x2, y2, color, lw, Number(shape, "dashMm", 2.5), Number(shape, "gapMm", 1.5));
            }
            else if (type == "rect" || type == "dashedrect")
            {
                double x = Number(shape, "x"), y = Number(shape, "y");
                double w = Positive(shape, "width"), h = Positive(shape, "height");
                if (type == "rect")
                {
                    var rect = new G.Rectangle();
                    rect.Create(page);
                    rect.SetArea(new PointD(x, y), new PointD(x + w, y + h));
                    rect.Pen = new G.Pen(color, 0, 1, lw, rect.Pen.LineEndType);
                }
                else
                {
                    double dash = Number(shape, "dashMm", 2.5), gap = Number(shape, "gapMm", 1.5);
                    DrawDashedSegment(page, x, y, x + w, y, color, lw, dash, gap);
                    DrawDashedSegment(page, x + w, y, x + w, y + h, color, lw, dash, gap);
                    DrawDashedSegment(page, x + w, y + h, x, y + h, color, lw, dash, gap);
                    DrawDashedSegment(page, x, y + h, x, y, color, lw, dash, gap);
                }
            }
            else if (type == "circle")
            {
                var arc = new G.Arc();
                arc.Create(page);
                arc.SetCircle(new PointD(Number(shape, "cx"), Number(shape, "cy")), Positive(shape, "radius"));
                arc.Pen = new G.Pen(color, 0, 1, lw, arc.Pen.LineEndType);
            }
        }

        private static void DrawDashedSegment(Page page, double x1, double y1, double x2, double y2,
            short color, double lw, double dash, double gap)
        {
            double dx = x2 - x1, dy = y2 - y1;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4) return;
            double ux = dx / len, uy = dy / len;
            for (double d = 0; d < len; d += dash + gap)
            {
                double end = Math.Min(d + dash, len);
                var seg = new G.Line();
                seg.Create(page, new PointD(x1 + ux * d, y1 + uy * d), new PointD(x1 + ux * end, y1 + uy * end));
                seg.Pen = new G.Pen(color, 0, 1, lw, seg.Pen.LineEndType);
            }
        }

        private static G.TextBase.JustificationType ParseTextJustification(string align)
        {
            switch (align.Trim().ToLowerInvariant())
            {
                case "topleft": return G.TextBase.JustificationType.TopLeft;
                case "topcenter": return G.TextBase.JustificationType.TopCenter;
                case "topright": return G.TextBase.JustificationType.TopRight;
                case "middleleft": return G.TextBase.JustificationType.MiddleLeft;
                case "middlecenter": return G.TextBase.JustificationType.MiddleCenter;
                case "middleright": return G.TextBase.JustificationType.MiddleRight;
                case "bottomleft": return G.TextBase.JustificationType.BottomLeft;
                case "bottomcenter": return G.TextBase.JustificationType.BottomCenter;
                case "bottomright": return G.TextBase.JustificationType.BottomRight;
                default: return G.TextBase.JustificationType.TopLeft;
            }
        }

        // A left-hand supply with physical vertical branches on one side of a horizontal rail.
        // Bind the entire net for readback: EPLAN may resolve bus connections between adjacent pins.
        private static void PlaceCommonRail(Drawing drawing, IDictionary<string, object> rail)
        {
            string name = Required(rail, "net");
            var feed = RailPin(drawing, Object(rail, "feed"));
            var taps = Table(rail, "branches").Select(row => RailPin(drawing, row))
                .OrderBy(pin => pin.Point.X).ToArray();
            if (taps.Length < 2 || PinDirection(feed) != PinBase.Directions.Right ||
                taps[0].Point.X <= feed.Point.X ||
                taps.Select(pin => pin.Point.X).Distinct().Count() != taps.Length)
                throw new ArgumentException("A common rail needs a left-hand horizontal feed and distinct branch columns: " + name);
            bool above = taps[0].Point.Y > feed.Point.Y;
            if (taps.Any(pin => InvalidRailBranch(pin, feed, above)))
                throw new ArgumentException("Common-rail branches must all face the rail from the same side: " + name);
            NativePath(drawing, new[] { feed.Point, new PointD(taps.Last().Point.X, feed.Point.Y) });
            TrackAutoNet(drawing, feed, name);
            for (int index = 0; index < taps.Length; index++)
            {
                var pin = taps[index];
                var tap = new PointD(pin.Point.X, feed.Point.Y);
                NativePath(drawing, new[] { tap, pin.Point });
                bool last = index == taps.Length - 1;
                var symbol = last ? "CO" : above ? "TLRO" : "TLRU";
                int variant = last ? (above ? 2 : 3) : 0;
                SymbolReference.Create(Variant(drawing, "SPECIAL", symbol, variant), drawing.Page)
                    .Location = tap;
                TrackAutoNet(drawing, pin, name);
                Expect(drawing, feed.Symbol, feed.Index, pin.Symbol, pin.Index);
            }
        }

        private static bool InvalidRailBranch(PowerPin pin, PowerPin feed, bool above)
        {
            return above ? pin.Point.Y <= feed.Point.Y || PinDirection(pin) != PinBase.Directions.Down :
                pin.Point.Y >= feed.Point.Y || PinDirection(pin) != PinBase.Directions.Up;
        }

        private static PowerPin RailPin(Drawing drawing, IDictionary<string, object> endpoint)
        {
            var symbol = drawing.Functions[Required(endpoint, "id")];
            int index = PinIndex(symbol, endpoint);
            return new PowerPin { Symbol = symbol, Index = index, Point = AbsolutePin(symbol, index) };
        }
    }
}
