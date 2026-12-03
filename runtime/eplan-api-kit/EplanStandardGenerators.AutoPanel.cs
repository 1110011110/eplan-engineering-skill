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
            double cabinetMargin = NonnegativePanelValue(spec, "cabinetMarginMm", 0);

            double gap = NonnegativePanelValue(spec, "deviceGapMm", 4);
            double rowGap = Math.Max(area.Grid, Number(spec, "railGapMm", 24));
            bool alternateLegendSide = Boolean(spec, "alternateLegendSide", false);
            var placed = new List<IDictionary<string, object>>();
            var zones = new List<IDictionary<string, object>>();
            var used = new HashSet<string>(StringComparer.Ordinal);
            var rails = Table(spec, "rails").ToArray();
            var railIds = new HashSet<string>(rails.Select(rail => Required(rail, "id")), StringComparer.Ordinal);
            if (railIds.Count != rails.Length)
                throw new ArgumentException("Give each automatic panel rail a unique ID.");
            var beforeDucts = new Dictionary<string, IDictionary<string, object>>(StringComparer.Ordinal);
            var afterDucts = new Dictionary<string, IDictionary<string, object>>(StringComparer.Ordinal);
            foreach (var duct in Table(spec, "wireDucts"))
            {
                string before = Name(duct, "beforeRailId"), after = Name(duct, "afterRailId");
                if ((before.Length != 0) == (after.Length != 0) || !railIds.Contains(before + after))
                    throw new ArgumentException("Each wire duct needs exactly one known beforeRailId or afterRailId.");
                (before.Length != 0 ? beforeDucts : afterDucts).Add(before + after, duct);
            }
            var dinRails = PanelRailOptions(spec, "dinRails", railIds);
            var zoneLabels = PanelRailOptions(spec, "zoneLabels", railIds);
            double labelHeight = 1.6 * scale;
            double labelAnchor = -cabinetMargin - 3 * scale;
            double leftReserve = zoneLabels.Count == 0 ? cabinetMargin :
                -labelAnchor + (zoneLabels.Values.Max(zone => Required(zone, "label").Length) + 2) * labelHeight + scale;
            double rightReserve = Math.Max(legendWidth + legendGap, cabinetMargin);
            double originX = area.Snap((area.Left + area.Right + leftReserve - width - rightReserve) / 2);
            double legendHeight = legendWidth != 0 && Has(spec, "legendHeightMm") ?
                Positive(spec, "legendHeightMm") * scale : 0;
            double below = Math.Max(cabinetMargin, legendHeight - height);
            double above = legendHeight == 0 ? cabinetMargin : Math.Max(cabinetMargin, 10 * scale);
            double originY = area.Snap((area.Bottom + area.Top + below - height - above) / 2);
            area.RequireInside(new PointD(originX - leftReserve, originY - below));
            area.RequireInside(new PointD(originX + width + rightReserve, originY + height + above));

            var ductShapes = new List<Tuple<PointD, PointD, string>>();
            var railShapes = new List<Tuple<PointD, PointD>>();
            var railLines = new List<Tuple<PointD, double>>();
            var labels = new List<Tuple<PointD, string>>();
            var terminalShapes = new List<Tuple<PointD, PointD>>();
            var pending = new List<IDictionary<string, object>>();
            double captionClearance = Math.Max(gap, 3 * scale);
            double top = height - Math.Max(captionClearance, 2 * area.Grid);
            int physicalRows = 0;
            foreach (var rail in rails)
            {
                string railId = Required(rail, "id");
                var ids = Values(rail, "deviceIds").Select(Describe).ToArray();
                if (ids.Length == 0 || ids.Any(id => !devices.ContainsKey(id) || !used.Add(id)))
                    throw new ArgumentException("List every verified device on exactly one rail: " + railId + ".");
                var reserves = Table(rail, "reserves").ToDictionary(row => Required(row, "afterDeviceId"), StringComparer.Ordinal);
                if (reserves.Keys.Any(id => !ids.Contains(id)))
                    throw new ArgumentException("An expansion reserve must follow a device on its own rail: " + railId + ".");
                var dimensions = ids.ToDictionary(id => id, id => {
                    var dev = Device(drawing, id);
                    double w = PanelDimension(devices[id], dev, "width");
                    double h = PanelDimension(devices[id], dev, "height");
                    string pnr = First(dev, "partNumber", "partNr", "model");
                    string varNr = ArticleVariant(dev, true);
                    var art = drawing.Project.Articles.FirstOrDefault(a => a.PartNr == pnr && a.VariantNr == varNr);
                    if (art != null && !art.Properties.ARTICLE_HEIGHT.IsEmpty)
                    {
                        double artH = (double)art.Properties.ARTICLE_HEIGHT;
                        if (artH > h && artH <= h + 22) h = artH;
                    }
                    return new PointD(w, h);
                }, StringComparer.Ordinal);
                if (dimensions.Values.Any(size => !(size.X > 0 && size.Y > 0) ||
                    Double.IsInfinity(size.X) || Double.IsInfinity(size.Y)))
                    throw new ArgumentException("Supply measured dimensions for every device on " + railId + ".");
                var stripIds = ids.Select(id => Name(devices[id], "terminalStrip")).ToArray();
                var widths = ids.Select(id => dimensions[id].X +
                    (reserves.ContainsKey(id) ? gap + Positive(reserves[id], "widthMm") : 0)).ToArray();
                IDictionary<string, object> zone;
                string caption = zoneLabels.TryGetValue(railId, out zone) ? Required(zone, "label") : "";
                var fitted = FitPanelRows(stripIds, widths, width - 2 * gap, gap);
                IDictionary<string, object> duct;
                if (beforeDucts.TryGetValue(railId, out duct))
                    top = PlacePanelDuct(ductShapes, duct, top, width, gap, scale) - captionClearance;
                double rowBottom = top;
                for (int rowIndex = 0; rowIndex < fitted.Length; rowIndex++)
                {
                    int[] indexes = fitted[rowIndex];
                    double rowHeight = indexes.Max(index => dimensions[ids[index]].Y);
                    double y = Math.Floor((top - rowHeight / 2) / area.Grid) * area.Grid;
                    if (y - rowHeight / 2 < gap)
                        throw new ArgumentException("Automatic rail layout exceeds the measured plate height. Split the equipment across plates.");
                    if (rowIndex == 0 && caption.Length != 0)
                        labels.Add(Tuple.Create(new PointD(labelAnchor, y), caption));
                    double next = gap;
                    var railSlots = new List<Tuple<string, double, double>>();
                    foreach (int index in indexes)
                    {
                        string id = ids[index];
                        double x = next;
                        var row = new Dictionary<string, object>(devices[id], StringComparer.Ordinal) { { "x", x }, { "y", y } };
                        bool pendingArticle = IsPendingArticle(row, Device(drawing, id));
                        if (pendingArticle) pending.Add(row);
                        else placed.Add(row);
                        railSlots.Add(Tuple.Create(stripIds[index], x, x + dimensions[id].X));
                        IDictionary<string, object> reserve;
                        if (reserves.TryGetValue(id, out reserve))
                        {
                            var fittedZone = new Dictionary<string, object> {
                                { "x", x + dimensions[id].X + gap }, { "y", y - rowHeight / 2 },
                                { "width", Positive(reserve, "widthMm") }, { "height", rowHeight }, { "label", Name(reserve, "label") }
                            };
                            if (!pendingArticle) fittedZone["deviceId"] = id;
                            zones.Add(fittedZone);
                        }
                        next += widths[index] + gap;
                    }

                    bool drawRail = Boolean(rail, "drawRails", Boolean(spec, "drawRails", false));
                    bool drawCenter = dinRails.ContainsKey(railId);
                    double depth = drawRail && Has(rail, "railHeightMm") ? Positive(rail, "railHeightMm") : 35;
                    if (drawRail && (y - depth / 2 < 0 || y + depth / 2 > height))
                        throw new ArgumentException("DIN rail exceeds the plate: " + railId + ".");
                    // The mounted devices cover the rail. Draw its exposed spans between their outlines.
                    foreach (var span in railSlots.Zip(railSlots.Skip(1), (left, right) =>
                        new PointD(left.Item3, right.Item2)).Where(span => span.X < span.Y))
                    {
                        if (drawRail)
                            railShapes.Add(Tuple.Create(new PointD(span.X, y - depth / 2), new PointD(span.Y, y + depth / 2)));
                        if (drawCenter)
                            railLines.Add(Tuple.Create(new PointD(span.X, y), span.Y - span.X));
                    }
                    foreach (var strip in railSlots.Where(slot => slot.Item1.Length != 0).GroupBy(slot => slot.Item1))
                        terminalShapes.Add(Tuple.Create(new PointD(strip.First().Item2, y - rowHeight / 2),
                            new PointD(strip.Last().Item3, y + rowHeight / 2)));
                    rowBottom = y - rowHeight / 2;
                    top = rowBottom - rowGap;
                    physicalRows++;
                }
                if (afterDucts.TryGetValue(railId, out duct))
                {
                    double ductTop = rowBottom - Math.Max(gap, alternateLegendSide ? 4 * scale : 0);
                    top = Math.Min(top, PlacePanelDuct(ductShapes, duct, ductTop, width, gap, scale) - captionClearance);
                }
            }
            if (used.Count != devices.Count)
                throw new ArgumentException("Assign every panel placement to a rail.");
            var resolved = new Dictionary<string, object>(spec, StringComparer.Ordinal);
            resolved["x"] = originX;
            resolved["y"] = originY;
            resolved["placements"] = placed.ToArray();
            resolved["expansionZones"] = zones.ToArray();
            bool deferredLegend = legendWidth != 0 && placed.Count == 0 && pending.Count != 0;
            if (deferredLegend)
                resolved.Remove("embeddedForm");
            else if (legendWidth != 0)
            {
                resolved["legendX"] = (originX + width + legendGap) / scale;
                resolved["legendY"] = (originY + height) / scale;
            }
            drawing.Spec.Value = resolved;
            try { Panel(drawing, cache, true); }
            finally { drawing.Spec.Value = spec; }

            Func<PointD, PointD> absolute = point => new PointD(originX + point.X, originY + point.Y);
            if (cabinetMargin > 0)
                DrawPanelFeature(drawing, absolute(new PointD(-cabinetMargin, -cabinetMargin)),
                    absolute(new PointD(width + cabinetMargin, height + cabinetMargin)));
            foreach (var shape in railShapes.Concat(terminalShapes))
                DrawPanelFeature(drawing, absolute(shape.Item1), absolute(shape.Item2));
            foreach (var shape in ductShapes)
                EplanSchematicDsl.AddWireDuct(drawing.Page, absolute(shape.Item1), absolute(shape.Item2), shape.Item3, scale);
            foreach (var line in railLines)
                EplanSchematicDsl.AddDinRail(drawing.Page, absolute(line.Item1), line.Item2);
            foreach (var label in labels)
            {
                var zl = EplanSchematicDsl.AddZoneLabel(drawing.Page, label.Item2, absolute(label.Item1), labelHeight);
                zl.Justification = G.TextBase.JustificationType.MiddleRight;
                zl.TextColorId = 5;
            }
            string plateSubtitle = Name(spec, "plateSubtitle");
            if (plateSubtitle.Length != 0)
            {
                var sub = EplanSchematicDsl.AddZoneLabel(drawing.Page, plateSubtitle,
                    absolute(new PointD(width / 2, height + cabinetMargin + 4.5 * scale)), 1.65 * scale);
                sub.Justification = G.TextBase.JustificationType.BottomCenter;
                sub.TextColorId = 5;
            }
            string headerTitle = Name(spec, "headerTitle");
            if (headerTitle.Length != 0)
            {
                var hdr = EplanSchematicDsl.AddZoneLabel(drawing.Page, headerTitle,
                    new PointD(area.Left + 14 * scale, area.Top - 12 * scale), 2.0 * scale);
                hdr.Justification = G.TextBase.JustificationType.TopLeft;
                hdr.TextColorId = 5;
            }
            foreach (var row in pending)
            {
                string id = Required(row, "deviceId");
                var device = Device(drawing, id);
                double x = Number(row, "x"), y = Number(row, "y");
                double halfHeight = PanelDimension(row, device, "height") / 2;
                var first = absolute(new PointD(x, y - halfHeight));
                var last = absolute(new PointD(x + PanelDimension(row, device, "width"), y + halfHeight));
                var placeholder = new Function();
                placeholder.Create(drawing.Page, Variant(drawing, "SPECIAL", "PANP", 0), first, last);
                placeholder.Name = drawing.Tag(Required(device, "tag", "deviceTag"));
                placeholder.IsMainFunction = false;
                placeholder.Properties.FUNC_TEXT = EplanSchematicDsl.Localized(EplanSchematicDsl.PendingArticleText);
                DrawPanelFeature(drawing, first, last);
                double pendingHeight = Math.Min(1.6 * scale, Math.Min(halfHeight / 2, (last.X - first.X) / 6));
                EplanSchematicDsl.AddZoneLabel(drawing.Page, EplanSchematicDsl.PendingArticleText,
                    new PointD(first.X + pendingHeight / 2, last.Y - pendingHeight / 2), pendingHeight);
            }
            foreach (var placement in drawing.Page.AllFirstLevelPlacements)
                foreach (var point in placement.GetBoundingBox())
                    area.RequireInside(point);
            drawing.LayoutEvidence = new { mode = "auto", frame = area.Frame, grid = area.Grid,
                rails = rails.Length, physicalRows, placed = placed.Count + pending.Count, expansionReserves = zones.Count,
                wireDucts = ductShapes.Count, dinRails = dinRails.Count, zoneLabels = labels.Count, terminalStrips = terminalShapes.Count,
                pendingArticles = pending.Select(row => Required(row, "deviceId")).ToArray(), deferredLegend,
                deviceGapMm = gap, cabinetMarginMm = cabinetMargin };
        }

        private static Dictionary<string, IDictionary<string, object>> PanelRailOptions(IDictionary<string, object> spec,
            string field, HashSet<string> knownRails)
        {
            var options = Table(spec, field).ToDictionary(row => Required(row, "railId"), StringComparer.Ordinal);
            if (options.Keys.Any(id => !knownRails.Contains(id)))
                throw new ArgumentException("Each " + field + " entry needs a known railId.");
            return options;
        }

        private static double PlacePanelDuct(List<Tuple<PointD, PointD, string>> shapes,
            IDictionary<string, object> duct, double top, double width, double gap, double scale)
        {
            double height = Has(duct, "heightMm") ? Positive(duct, "heightMm") : 60;
            double bottom = top - height;
            if (bottom < 0 || height < 2 * scale)
                throw new ArgumentException("The wire duct and its label must fit the measured plate.");
            string label = Name(duct, "label");
            shapes.Add(Tuple.Create(new PointD(gap, bottom), new PointD(width - gap, top),
                label.Length == 0 && Near(height, 60) ? "40×60" : label));
            return bottom;
        }

        private static int[][] FitPanelRows(string[] terminalStrips, double[] widths, double available, double gap)
        {
            var result = new List<int[]>();
            var row = new List<int>();
            var seenStrips = new HashSet<string>(StringComparer.Ordinal);
            double used = 0;
            for (int start = 0; start < widths.Length;)
            {
                int end = start + 1;
                string strip = terminalStrips[start];
                if (strip.Length != 0)
                {
                    if (!seenStrips.Add(strip))
                        throw new ArgumentException("Terminal strip must occupy one contiguous rail group: " + strip + ".");
                    while (end < widths.Length && terminalStrips[end] == strip) end++;
                }
                double block = 0;
                for (int index = start; index < end; index++)
                    block += widths[index] + (index == start ? 0 : gap);
                if (block > available + .001)
                    throw new ArgumentException("A device, reserve or terminal group exceeds the available rail width.");
                if (row.Count != 0 && used + gap + block > available + .001)
                {
                    result.Add(row.ToArray());
                    row.Clear();
                    used = 0;
                }
                used += (row.Count == 0 ? 0 : gap) + block;
                row.AddRange(Enumerable.Range(start, end - start));
                start = end;
            }
            if (row.Count != 0) result.Add(row.ToArray());
            return result.ToArray();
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
                var partNumbers = labels.Where(item => {
                    int property = item.DisplayedProperty.AsInt;
                    return property == 20100 || property == 20200 || property == 22001 ||
                        property == 22002 || property == 22003;
                }).ToArray();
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
