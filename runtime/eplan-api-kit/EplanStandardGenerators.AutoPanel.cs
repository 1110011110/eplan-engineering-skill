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
        private static void AutoPanel(Drawing drawing, EplanApiToolkit.MacroOriginOffsetCache cache)
        {
            var spec = drawing.Spec.Value;
            if (new[] { "x", "y", "legendX", "legendY", "expansionZones", "wireRoutes" }.Any(key => Has(spec, key)))
                throw new ArgumentException("Automatic panel layout takes measured dimensions and rail order without manual geometry.");
            var devices = Table(spec, "placements").ToDictionary(row => Required(row, "deviceId"), StringComparer.Ordinal);
            if (devices.Count == 0 || devices.Values.Any(row => Has(row, "x") || Has(row, "y")))
                throw new ArgumentException("Supply the verified articles, placement variants and dimensions without x/y.");

            double width = Positive(spec, "widthMm"), height = Positive(spec, "heightMm"), scale = Positive(spec, "scale");
            drawing.Page.Properties.PAGE_SCALE = scale;
            var area = ReadPowerArea(drawing.Page);
            double legendWidth = Name(spec, "embeddedForm").Length == 0 ? 0 : Positive(spec, "legendWidthMm") * scale;
            double legendGap = legendWidth == 0 ? 0 : 4 * scale;
            double originX = area.Snap((area.Left + area.Right - width - legendWidth - legendGap) / 2);
            double originY = area.Snap((area.Bottom + area.Top - height) / 2);
            double cabinetMargin = NonnegativePanelValue(spec, "cabinetMarginMm", 0);
            area.RequireInside(new PointD(originX - cabinetMargin, originY - cabinetMargin));
            area.RequireInside(new PointD(originX + width + Math.Max(legendWidth + legendGap, cabinetMargin),
                originY + height + cabinetMargin));

            double gap = NonnegativePanelValue(spec, "deviceGapMm", 4);
            double rowGap = Math.Max(area.Grid, Number(spec, "railGapMm", 24));
            bool alternateLegendSide = Boolean(spec, "alternateLegendSide", false);
            var placed = new List<IDictionary<string, object>>();
            var zones = new List<IDictionary<string, object>>();
            var used = new HashSet<string>(StringComparer.Ordinal);
            var rails = Table(spec, "rails").ToArray();
            if (rails.GroupBy(rail => Required(rail, "id"), StringComparer.Ordinal).Any(group => group.Count() != 1))
                throw new ArgumentException("Give each automatic panel rail a unique ID.");
            var ducts = Table(spec, "wireDucts").ToDictionary(row => Required(row, "afterRailId"), StringComparer.Ordinal);
            if (ducts.Keys.Any(id => rails.All(rail => Required(rail, "id") != id)))
                throw new ArgumentException("Each wire duct must follow an existing rail.");
            var railShapes = new List<Tuple<PointD, PointD, string>>();
            var terminalShapes = new List<Tuple<PointD, PointD>>();
            double top = height - Math.Max(gap, 2 * area.Grid);
            foreach (var rail in rails)
            {
                string railId = Required(rail, "id");
                var ids = Values(rail, "deviceIds").Select(Describe).ToArray();
                if (ids.Length == 0 || ids.Any(id => !devices.ContainsKey(id) || !used.Add(id)))
                    throw new ArgumentException("List every verified device on exactly one rail: " + railId + ".");
                var reserves = Table(rail, "reserves").ToDictionary(row => Required(row, "afterDeviceId"), StringComparer.Ordinal);
                if (reserves.Keys.Any(id => !ids.Contains(id)))
                    throw new ArgumentException("An expansion reserve must follow a device on its own rail: " + railId + ".");

                var dimensions = ids.ToDictionary(id => id, id => new PointD(
                    PanelDimension(devices[id], Device(drawing, id), "width"),
                    PanelDimension(devices[id], Device(drawing, id), "height")), StringComparer.Ordinal);
                if (dimensions.Values.Any(size => size.X <= 0 || size.Y <= 0))
                    throw new ArgumentException("Supply measured dimensions for every physical article on " + railId + ".");
                double railHeight = dimensions.Values.Max(size => size.Y);
                double y = Math.Floor((top - railHeight / 2) / area.Grid) * area.Grid;
                if (y - railHeight / 2 < gap)
                    throw new ArgumentException("Automatic rail layout exceeds the measured plate height. Split the equipment across plates.");
                double next = gap;
                var railSlots = new List<Tuple<string, double, double>>();
                foreach (string id in ids)
                {
                    double x = next;
                    var row = new Dictionary<string, object>(devices[id], StringComparer.Ordinal) { { "x", x }, { "y", y } };
                    placed.Add(row);
                    next = x + dimensions[id].X;
                    railSlots.Add(Tuple.Create(Name(row, "terminalStrip"), x, next));
                    IDictionary<string, object> reserve;
                    if (reserves.TryGetValue(id, out reserve))
                    {
                        double zoneWidth = Positive(reserve, "widthMm");
                        double zoneX = next + gap;
                        zones.Add(new Dictionary<string, object> {
                            { "deviceId", id }, { "x", zoneX }, { "y", y - railHeight / 2 },
                            { "width", zoneWidth }, { "height", railHeight }, { "label", Name(reserve, "label") }
                        });
                        next = zoneX + zoneWidth;
                    }
                    if (next > width - gap + .001)
                        throw new ArgumentException("Devices and reserves exceed the measured width on rail " + railId + ". Split the rail.");
                    next += gap;
                }
                double firstX = railSlots.First().Item2;
                double lastX = next - gap;
                if (Boolean(rail, "drawRails", Boolean(spec, "drawRails", false)))
                {
                    double railDepth = Has(rail, "railHeightMm") ? Positive(rail, "railHeightMm") : 35;
                    if (y - railDepth / 2 < 0 || y + railDepth / 2 > height)
                        throw new ArgumentException("DIN rail exceeds the plate: " + railId + ".");
                    railShapes.Add(Tuple.Create(new PointD(firstX, y - railDepth / 2),
                        new PointD(lastX, y + railDepth / 2), ""));
                }
                foreach (var strip in railSlots.Where(slot => slot.Item1.Length != 0).GroupBy(slot => slot.Item1))
                {
                    var first = strip.First();
                    var last = strip.Last();
                    if (railSlots.Skip(railSlots.IndexOf(first)).Take(railSlots.IndexOf(last) - railSlots.IndexOf(first) + 1)
                        .Any(slot => slot.Item1 != strip.Key))
                        throw new ArgumentException("Terminal strip must occupy one contiguous rail group: " + strip.Key + ".");
                    terminalShapes.Add(Tuple.Create(new PointD(first.Item2, y - railHeight / 2), new PointD(last.Item3, y + railHeight / 2)));
                }
                top = y - railHeight / 2 - rowGap;
                IDictionary<string, object> duct;
                if (ducts.TryGetValue(railId, out duct))
                {
                    double ductHeight = Positive(duct, "heightMm");
                    double ductTop = y - railHeight / 2 - Math.Max(gap, alternateLegendSide ? 4 * scale : 0);
                    if (ductTop - ductHeight < 0)
                        throw new ArgumentException("Wire duct exceeds the plate below rail " + railId + ".");
                    railShapes.Add(Tuple.Create(new PointD(gap, ductTop - ductHeight),
                        new PointD(width - gap, ductTop), Name(duct, "label")));
                    top = Math.Min(top, ductTop - ductHeight - gap);
                }
            }
            if (used.Count != devices.Count)
                throw new ArgumentException("Assign every panel placement to a rail.");
            var resolved = new Dictionary<string, object>(spec, StringComparer.Ordinal);
            resolved["x"] = originX;
            resolved["y"] = originY;
            resolved["placements"] = placed.ToArray();
            resolved["expansionZones"] = zones.ToArray();
            if (legendWidth != 0)
            {
                resolved["legendX"] = (originX + width + legendGap) / scale;
                resolved["legendY"] = (originY + height) / scale;
            }
            drawing.Spec.Value = resolved;
            try { Panel(drawing, cache, true); }
            finally { drawing.Spec.Value = spec; }
            if (cabinetMargin > 0)
                DrawPanelFeature(drawing, new PointD(originX - cabinetMargin, originY - cabinetMargin),
                    new PointD(originX + width + cabinetMargin, originY + height + cabinetMargin));
            foreach (var shape in railShapes)
            {
                PointD corner = new PointD(originX + shape.Item1.X, originY + shape.Item1.Y);
                DrawPanelFeature(drawing, corner, new PointD(originX + shape.Item2.X, originY + shape.Item2.Y));
                if (shape.Item3.Length != 0)
                    Label(drawing.Page, shape.Item3, new PointD(corner.X + scale, corner.Y + scale), scale);
            }
            foreach (var strip in terminalShapes)
                DrawPanelFeature(drawing, new PointD(originX + strip.Item1.X, originY + strip.Item1.Y),
                    new PointD(originX + strip.Item2.X, originY + strip.Item2.Y));
            foreach (var placement in drawing.Page.AllFirstLevelPlacements)
                foreach (var point in placement.GetBoundingBox())
                    area.RequireInside(point);
            drawing.LayoutEvidence = new { mode = "auto", frame = area.Frame, grid = area.Grid,
                rails = rails.Length, placed = placed.Count, expansionReserves = zones.Count,
                wireDucts = ducts.Count, terminalStrips = terminalShapes.Count,
                deviceGapMm = gap, cabinetMarginMm = cabinetMargin };
        }

        private static double NonnegativePanelValue(IDictionary<string, object> spec, string key, double fallback)
        {
            double value = Number(spec, key, fallback);
            if (Double.IsNaN(value) || Double.IsInfinity(value) || value < 0)
                throw new ArgumentException(key + " must be a finite nonnegative physical distance.");
            return value;
        }

        private static void PositionAutomaticPanelLegends(IEnumerable<Function> articles, double scale, bool alternate)
        {
            int index = 0;
            foreach (var article in articles)
            {
                PointD[] bounds = article.GetBoundingBox();
                double minY = Math.Min(bounds[0].Y, bounds[1].Y), maxY = Math.Max(bounds[0].Y, bounds[1].Y);
                double centerX = (bounds[0].X + bounds[1].X) / 2;
                bool below = alternate && (index++ % 2 != 0);
                article.SwitchLocalPropertyPlacements(true);
                var labels = article.PropertyPlacements.ToArray();
                var partNumbers = labels.Where(item => item.DisplayedProperty.AsInt == 20100).ToArray();
                var legends = labels.Where(item => item.DisplayedProperty.AsInt == 20450).ToArray();
                var legend = legends.FirstOrDefault();
                foreach (var mutable in partNumbers.Concat(legends))
                {
                    mutable.LockObject();
                    mutable.IsDocked = false;
                }
                foreach (var duplicate in legends.Skip(1)) duplicate.Remove();
                foreach (var partNumber in partNumbers) partNumber.Remove();
                if (legend == null)
                {
                    legend = new G.PropertyPlacement();
                    legend.Create(article, Properties.Function.FUNC_ARTICLEPLACEMENT_CAPTIONID);
                }
                double y = below ? minY - .6 * scale : maxY + .6 * scale;
                legend.IsDocked = false;
                legend.IsVisible = true;
                legend.Height = 1.6;
                legend.Justification = below ? G.TextBase.JustificationType.TopCenter : G.TextBase.JustificationType.BottomCenter;
                legend.Location = new PointD(centerX - article.Location.X, y - article.Location.Y);
            }
        }

        private static void DrawPanelFeature(Drawing drawing, PointD first, PointD last)
        {
            EplanApiToolkit.RenderDxfGeometry(drawing.Page, new[] { new EplanApiToolkit.DxfEntity {
                Type = "LWPOLYLINE", Closed = true, LineWidth = .18, ColorId = 7,
                Points = new[] { first, new PointD(last.X, first.Y), last, new PointD(first.X, last.Y) }
            } }, new PointD(0, 0), 1);
        }
    }
}
