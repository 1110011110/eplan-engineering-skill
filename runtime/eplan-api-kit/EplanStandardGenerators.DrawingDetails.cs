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
            FitTerminalStripLabels(drawing);
            FitInterruptionReferenceLabels(drawing);
            PlaceFieldLocationBoxes(drawing);
            FitFieldCableLabels(drawing);
            ArrangePlcRelayContactImages(drawing);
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
            // Style the native SC border. A second rectangle would print over its dashes.
            var border = box.GetGraphics() as G.GraphicalPlacement;
            if (border != null)
            {
                var pen = border.Pen;
                pen.StyleId = 1;
                border.Pen = pen;
            }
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

        private struct DetailRegion
        {
            internal double Left, Bottom, Right, Top;

            internal DetailRegion(double x1, double y1, double x2, double y2)
            {
                Left = Math.Min(x1, x2); Right = Math.Max(x1, x2);
                Bottom = Math.Min(y1, y2); Top = Math.Max(y1, y2);
            }

            internal bool Touches(DetailRegion other)
            {
                return Left <= other.Right && Right >= other.Left && Bottom <= other.Top && Top >= other.Bottom;
            }

            internal static DetailRegion Bounds(IEnumerable<PointD> corners)
            {
                var points = corners.ToArray();
                return new DetailRegion(points.Min(p => p.X), points.Min(p => p.Y),
                    points.Max(p => p.X), points.Max(p => p.Y));
            }

            internal static DetailRegion Bounds(RectangleD rectangle)
            {
                return new DetailRegion(rectangle.LowerLeft.X, rectangle.LowerLeft.Y,
                    rectangle.UpperRight.X, rectangle.UpperRight.Y);
            }
        }

        // Use declared installation locations and actual native identities. A cabinet on
        // the sheet may contain a relay for a field load without belonging inside its box.
        private static void PlaceFieldLocationBoxes(Drawing drawing)
        {
            // Network pages group endpoints in their own device/port cards.
            if (drawing.Spec.Section == "networkPages") return;
            var members = new Dictionary<string, List<Function>>(StringComparer.OrdinalIgnoreCase);
            var explicitBoxes = drawing.Page.AllPlacements.OfType<LocationBox>().ToArray();
            var functions = drawing.Page.Functions.Where(f => f.IsPlaced && f.IsValid).ToArray();
            var assigned = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in Table(drawing.Spec.Value, "placements"))
            {
                SymbolReference reference;
                IDictionary<string, object> device;
                if (!drawing.Devices.TryGetValue(Name(row, "deviceId"), out device) ||
                    !drawing.Functions.TryGetValue(Name(row, "id"), out reference)) continue;
                var target = reference as Function;
                if (target == null || target is Terminal || target is TerminalStrip || target is ConnectionDefinitionPoint || target is Cable) continue;
                string tag = First(row, "tag", "name");
                if (tag.Length == 0) tag = First(device, "tag", "deviceTag");
                string full = target.Name;
                int plus = full.IndexOf('+'), dash = plus < 0 ? -1 : full.IndexOf('-', plus + 1);
                if (plus < 0 || dash <= plus + 1) continue;
                string location = full.Substring(plus + 1, dash - plus - 1);
                string declared = First(device, "actualLocation", "cabinet").TrimStart('+');
                if (tag.IndexOf('+') < 0 && Structure.IsMatch(declared))
                    location = declared;
                if (String.Equals(location, drawing.Spec.Cabinet, StringComparison.OrdinalIgnoreCase)) continue;
                string structure = full.Substring(0, plus + 1) + location;
                string desired = structure + full.Substring(dash);
                List<Function> group;
                if (!members.TryGetValue(structure, out group))
                    members.Add(structure, group = new List<Function>());
                // A compact tag may be reused in two field boxes. Move only its own
                // placement and a matching native device box enclosing this placement.
                foreach (var function in functions.Where(f => f.Equals(target) ||
                    (f.Name == full && f is BoxedDevice && ((BoxedDevice)f).IsFunctionInside(target))))
                {
                    if (!assigned.Add(Id(function))) continue;
                    if (function.Name != desired) function.Name = desired;
                    if (function.Equals(target) && (function.IsMainFunction || function.VisibleName.Length != 0))
                    {
                        function.VisibleName = desired.Substring(plus);
                        if (function.Name != desired) function.Name = desired;
                    }
                    if (!explicitBoxes.Any(box => box.Name == structure && box.IsPointInsideLogicalArea(function.Location)))
                        group.Add(function);
                }
            }
            foreach (var group in members.Where(pair => pair.Value.Count != 0))
            {
                var ids = new HashSet<string>(group.Value.Select(Id), StringComparer.Ordinal);
                var obstacles = drawing.Functions.Values.Where(f => !ids.Contains(Id(f)))
                    .Select(f => DetailRegion.Bounds(f.GetBoundingBox())).ToList();
                obstacles.AddRange(drawing.Page.AllPlacements.OfType<Cable>().Select(c => DetailRegion.Bounds(c.GetLogicalArea())));
                obstacles.AddRange(drawing.Page.AllPlacements.OfType<LocationBox>().Select(b => DetailRegion.Bounds(b.GetLogicalArea())));
                FitFieldBox(drawing, group.Key, group.Value.ToArray(), obstacles);
            }
        }

        private static void FitFieldBox(Drawing drawing, string structure, Function[] members, List<DetailRegion> obstacles)
        {
            var body = DetailRegion.Bounds(members.SelectMany(f => f.GetBoundingBox()));
            var frame = EplanProjectCli.VerifiedDrawingBounds(drawing.Page);
            foreach (double pad in new[] { 3.0, 1.5 })
            {
                var box = new DetailRegion(body.Left - pad, body.Bottom - pad, body.Right + pad, body.Top + pad + 4);
                if ((frame != null && (box.Left < frame[0] || box.Right > frame[2] ||
                    box.Bottom < frame[1] || box.Top > frame[3])) || obstacles.Any(box.Touches)) continue;
                int plus = structure.IndexOf('+');
                PlaceSpecLocationBox(drawing, new Dictionary<string, object> {
                    { "plant", structure.Substring(0, plus).TrimStart('=') }, { "location", structure.Substring(plus + 1) },
                    { "x", box.Left }, { "y", box.Bottom }, { "width", box.Right - box.Left }, { "height", box.Top - box.Bottom }
                });
                obstacles.Add(box);
                return;
            }
            if (members.Length == 1)
                throw new ArgumentException("No clear structure box around " + members[0].Name +
                    ". Separate the field device from the cabinet boundary or provide its reviewed location box.");
            var sorted = body.Right - body.Left >= body.Top - body.Bottom ?
                members.OrderBy(f => f.Location.X) : members.OrderBy(f => f.Location.Y);
            var ordered = sorted.ToArray();
            int cut = ordered.Length / 2;
            FitFieldBox(drawing, structure, ordered.Take(cut).ToArray(), obstacles);
            FitFieldBox(drawing, structure, ordered.Skip(cut).ToArray(), obstacles);
        }

        private static void FitFieldCableLabels(Drawing drawing)
        {
            var valves = new HashSet<string>(Table(drawing.Spec.Value, "valveCables")
                .Concat(Table(Object(drawing.Spec.Value, "circuitTopology"), "valveCables"))
                .Select(row => drawing.Tag(Required(row, "tag"))), StringComparer.Ordinal);
            // Strand cables already carry native connector designations. Label their
            // individual core points, never the shared trunk. Network links own their layout.
            var cables = drawing.Cables.Where(c => valves.Contains(c.Name) || drawing.Spec.Section == "servoPages").ToArray();
            if (cables.Length == 0) return;
            var occupied = drawing.PathSegments.Select(s => new DetailRegion(s.Item1.X, s.Item1.Y, s.Item2.X, s.Item2.Y)).ToList();
            var definitions = drawing.Page.AllPlacements.OfType<Cable>().Where(c => c.IsPlaced && c.IsValid).ToArray();
            occupied.AddRange(definitions.Select(c => DetailRegion.Bounds(c.GetLogicalArea())));
            var frame = EplanProjectCli.VerifiedDrawingBounds(drawing.Page);
            var points = drawing.Page.Functions.OfType<ConnectionDefinitionPoint>().Where(p => p.IsPlaced)
                .ToLookup(p => p.Name, StringComparer.Ordinal);
            foreach (var main in cables)
            {
                var line = DetailRegion.Bounds(main.GetLogicalArea());
                var crossing = new PointD((line.Left + line.Right) / 2, (line.Bottom + line.Top) / 2);
                string full = main.Name;
                int plus = full.IndexOf('+');
                string shown = plus < 0 ? full : full.Substring(plus);
                main.VisibleName = shown;
                if (main.Name != full) main.Name = full;
                // Both the valve and strand generators have already selected local
                // properties. Switching again would reinstate the symbol's defaults.
                var tag = main.PropertyPlacements.FirstOrDefault(p => p.DisplayedProperty.AsInt == 20010);
                foreach (var duplicate in main.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20010 &&
                    (tag == null || !p.Equals(tag))).ToArray()) duplicate.Remove();
                if (tag == null)
                    tag = EplanApiToolkit.AppendProperty(main, Property(20010), new PointD(0, 0), 1.5, G.TextBase.JustificationType.MiddleLeft);
                FitCableText(main, tag, crossing, shown, false, occupied, frame);
                foreach (var point in points[full])
                {
                    if (!valves.Contains(full) && Near(crossing.X, point.Location.X) && Near(crossing.Y, point.Location.Y))
                        continue;
                    point.SwitchLocalPropertyPlacements(true);
                    // 31011 is the connection designation, 31002 its cross-section.
                    // CableCoreMap writes the physical color/number to 31004, including after regeneration.
                    foreach (var old in point.PropertyPlacements.ToArray()) old.Remove();
                    var coreLabel = EplanApiToolkit.AppendProperty(point, Property(31004), new PointD(0, 0), 1.45,
                        G.TextBase.JustificationType.MiddleRight);
                    string core = drawing.ExpectedCableConnections.Where(e => e.Item3.Equals(main))
                        .Select(e => e.Item4).OrderByDescending(s => s.Length).FirstOrDefault() ?? "1";
                    FitCableText(point, coreLabel, point.Location, core, true, occupied, frame);
                }
            }
        }

        private static void FitCableText(SymbolReference owner, G.PropertyPlacement text, PointD anchor, string sample,
            bool core, List<DetailRegion> occupied, double[] frame)
        {
            // A core value can be empty until Generate.Connections. Reserve the
            // longest planned core caption even during that first geometry pass.
            double width = Math.Max(1.8, sample.Sum(c => c > 127 ? 1.7 : 1.05));
            text.IsDocked = false;
            text.IsVisible = true;
            text.Height = core ? 1.45 : 1.5;
            text.Rotation = 0;
            PointD[] measured;
            try { measured = text.GetBoundingBox(); }
            catch (InvalidOperationException) { measured = null; } // No glyph extent before the first connection update.
            double height = 2.2;
            if (measured != null && measured.Length >= 2)
            {
                // Consume dimensions only. Property placements use owner-relative
                // offsets, whereas the wire and frame obstacles are in page coordinates.
                width = Math.Max(width, Math.Abs(measured[1].X - measured[0].X));
                height = Math.Max(height, Math.Abs(measured[1].Y - measured[0].Y));
            }
            foreach (double dy in new[] { 2.5, -2.5, 5.0, -5.0 })
                foreach (int side in core ? new[] { -1, 1 } : new[] { 1, -1 })
                {
                    double x = anchor.X + side * (core ? 1.4 : 3.8), y = anchor.Y + dy;
                    double end = x + side * width;
                    var bounds = new DetailRegion(x, y - height / 2, end, y + height / 2);
                    text.Location = new PointD(x - owner.Location.X, y - owner.Location.Y);
                    text.Justification = side > 0 ? G.TextBase.JustificationType.MiddleLeft : G.TextBase.JustificationType.MiddleRight;
                    if (occupied.Any(bounds.Touches) || (frame != null && (bounds.Left < frame[0] ||
                        bounds.Right > frame[2] || bounds.Bottom < frame[1] || bounds.Top > frame[3]))) continue;
                    occupied.Add(bounds);
                    return;
                }
            throw new ArgumentException("No free cable text position for " + sample +
                ". Increase the cable lane spacing or split this page.");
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
