using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Regex = System.Text.RegularExpressions.Regex;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanStandardGenerators
    {
        private const double PanelCaptionHeight = 1.45;  // paper millimetres

        private static void PreparePanel(Drawing drawing)
        {
            if (drawing.Spec.Section == "panelPages" &&
                String.Equals(drawing.Spec.Function, "COMMON", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Assign the mounting plate to its actual cabinet function.");
            EplanProjectCli.PreparePanelArticles(drawing.Project, drawing.Spec.Value, drawing.Devices.Values,
                Boolean(drawing.Spec.Value, "usePlannedPanelMacros", false));
            EnforcePanelMacroFallbackPolicy(drawing.Spec.Value);
            if (drawing.Spec.Section != "panelPages") return;
            string form = Name(drawing.Spec.Value, "embeddedForm");
            if (form.Length == 0) form = "STANDARD_PANEL_4COL";
            EplanProjectCli.EnsurePanelLegendForm(drawing.Project, form);
            drawing.Spec.Value["embeddedForm"] = Path.GetFileNameWithoutExtension(form);
        }

        // Strict NO-SILENT-PROCEDURAL-FALLBACK guard: unless the spec explicitly sets
        // allowProceduralFallback=true (after user approval), halt whenever any device lacks
        // an official RT=6 macro and would otherwise rely on a generated vector fallback.
        internal static void EnforcePanelMacroFallbackPolicy(IDictionary<string, object> spec)
        {
            if (spec == null || Boolean(spec, "allowProceduralFallback", false)) return;
            string[] generated = PanelVectorDevices(spec);
            if (generated.Length == 0) return;
            throw new InvalidOperationException(
                "Missing official RT=6 panel macro(s) for device(s): " + String.Join(", ", generated) +
                ". Silent procedural vector fallback is disabled by default; ask the user to supply official .ema macros, " +
                "replace the part, or explicitly authorize procedural fallback (allowProceduralFallback=true).");
        }

        // Generate's two-argument call is the explicit-layout entry point. Keep the
        // original three-argument builder for placing the actual PAN, PANP and ReportBlock.
        private static void Panel(Drawing drawing, EplanApiToolkit.MacroOriginOffsetCache cache)
        {
            PreparePanel(drawing);
            var spec = drawing.Spec.Value;
            var existing = new HashSet<string>(drawing.Page.AllFirstLevelPlacements.Select(Id), StringComparer.Ordinal);
            double requestedScale = Positive(spec, "scale"), scale = requestedScale;
            double requestedX = Number(spec, "x", 10 * scale), requestedY = Number(spec, "y", 12 * scale);
            double x = requestedX, y = requestedY;
            if (drawing.Spec.Section == "panelPages" && Name(spec, "embeddedForm").Length != 0)
            {
                double width = Positive(spec, "widthMm"), height = Positive(spec, "heightMm");
                double margin = NonnegativePanelValue(spec, "cabinetMarginMm", 0);
                var legend = PanelLegendPaperSize(spec, Table(spec, "placements").Count(), false);
                drawing.Page.Properties.PAGE_SCALE = scale;
                var area = ReadPowerArea(drawing.Page);
                scale = FitPanelScale(requestedScale, (area.Right - area.Left) / scale,
                    (area.Top - area.Bottom) / scale, width, height, margin, 0, legend.X, legend.Y, 0);
                // The original explicit placement API also checks the plate against
                // the A4 paper rectangle; the legend may use a larger native frame.
                double legacyWidth = 297 - Math.Max(0, area.Left / requestedScale);
                double legacyHeight = 210 - Math.Max(0, area.Bottom / requestedScale);
                if (legacyWidth <= 0 || legacyHeight <= 0) throw new ArgumentException("The explicit panel origin is outside the usable sheet.");
                double legacyScale = Math.Max((width + margin) / legacyWidth, (height + margin) / legacyHeight);
                if (legacyScale > scale) scale = Math.Ceiling(legacyScale * 10) / 10;
                if (!Near(scale, requestedScale))
                {
                    drawing.Page.Properties.PAGE_SCALE = scale;
                    area = ReadPowerArea(drawing.Page);
                }
                x = FitPanelOrigin(requestedX / requestedScale, scale, Math.Max(0, area.Left + margin),
                    Math.Min(297 * scale - width, area.Right - width - margin - (4 + legend.X) * scale));
                y = FitPanelOrigin(requestedY / requestedScale, scale, Math.Max(0, area.Bottom + Math.Max(margin, legend.Y * scale - height)),
                    Math.Min(210 * scale - height, area.Top - height - margin));
                var resolved = new Dictionary<string, object>(spec, StringComparer.Ordinal);
                resolved["x"] = x;
                resolved["y"] = y;
                resolved["scale"] = scale;
                resolved["legendX"] = (x + width + margin) / scale + 4;
                resolved["legendY"] = (y + height) / scale;
                drawing.Spec.Value = resolved;
            }
            try { Panel(drawing, cache, false); }
            finally { drawing.Spec.Value = spec; }
            var items = drawing.Page.Functions.Where(item => item.SymbolVariant.SymbolName == "PANP").ToArray();
            PositionAutomaticPanelLegends(items, scale, Boolean(spec, "alternateLegendSide", false));
            CleanPlacedPanelMacros(drawing, scale, existing);
            if (drawing.Spec.Section == "panelPages")
            {
                FitEmbeddedPanelLegends(drawing.Page, VerifyPanelArticles(drawing));
                drawing.LayoutEvidence = new { mode = "explicit", requestedScale, scale,
                    requestedOrigin = new[] { requestedX, requestedY }, origin = new[] { x, y },
                    generatedVectorDevices = PanelVectorDevices(spec) };
            }
        }

        private static void AutoPanel(Drawing drawing, EplanApiToolkit.MacroOriginOffsetCache cache)
        {
            PreparePanel(drawing);
            var spec = drawing.Spec.Value;
            if (new[] { "x", "y", "legendX", "legendY", "expansionZones", "wireRoutes" }.Any(key => Has(spec, key)))
                throw new ArgumentException("Automatic panel layout takes measured dimensions and rail order without manual geometry.");
            var devices = Table(spec, "placements").ToDictionary(row => Required(row, "deviceId"), StringComparer.Ordinal);
            if (devices.Count == 0 || devices.Values.Any(row => Has(row, "x") || Has(row, "y")))
                throw new ArgumentException("Supply the verified articles, placement variants and dimensions without x/y.");

            double width = Positive(spec, "widthMm"), height = Positive(spec, "heightMm"), requestedScale = Positive(spec, "scale");
            double scale = requestedScale;
            drawing.Page.Properties.PAGE_SCALE = scale;
            var area = ReadPowerArea(drawing.Page);
            var legendSize = PanelLegendPaperSize(spec, devices.Count, true);
            double paperLegendWidth = legendSize.X, paperLegendHeight = legendSize.Y;
            double cabinetMargin = NonnegativePanelValue(spec, "cabinetMarginMm", 0);

            double gap = NonnegativePanelValue(spec, "deviceGapMm", 4);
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
            double labelStrip = zoneLabels.Count == 0 ? 0 :
                4 + 1.6 * (zoneLabels.Values.Max(zone => Required(zone, "label").Length) + 2);
            double topBand = Name(spec, "headerTitle").Length != 0 ? 18 : Name(spec, "plateSubtitle").Length != 0 ? 8 : 0;
            scale = FitPanelScale(requestedScale, (area.Right - area.Left) / requestedScale,
                (area.Top - area.Bottom) / requestedScale, width, height, cabinetMargin,
                labelStrip, paperLegendWidth, paperLegendHeight, topBand);
            if (!Near(scale, requestedScale))
            {
                drawing.Page.Properties.PAGE_SCALE = scale;
                area = ReadPowerArea(drawing.Page);
            }
            double rowGap = Math.Max(area.Grid, Number(spec, "railGapMm", 24));
            double legendWidth = paperLegendWidth * scale, legendGap = legendWidth == 0 ? 0 : 4 * scale;
            double labelHeight = 1.6 * scale;
            double labelAnchor = -cabinetMargin - 3 * scale;
            double leftReserve = cabinetMargin + labelStrip * scale;
            double rightReserve = cabinetMargin + legendWidth + legendGap;
            double originX = CenterPanel(area, area.Left + leftReserve, area.Right - width - rightReserve);
            double legendHeight = paperLegendHeight * scale;
            double below = Math.Max(cabinetMargin, legendHeight - height);
            double above = cabinetMargin + topBand * scale;
            double originY = CenterPanel(area, area.Bottom + below, area.Top - height - above);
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
                    var art = EplanProjectCli.SafeProjectArticles(drawing.Project)
                        .FirstOrDefault(a => a.PartNr == pnr && a.VariantNr == varNr);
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
                    double ductTop = rowBottom - Math.Max(gap, (PanelCaptionHeight + 1.4) * scale);
                    top = Math.Min(top, PlacePanelDuct(ductShapes, duct, ductTop, width, gap, scale) - captionClearance);
                }
            }
            if (used.Count != devices.Count)
                throw new ArgumentException("Assign every panel placement to a rail.");
            var resolved = new Dictionary<string, object>(spec, StringComparer.Ordinal);
            resolved["scale"] = scale;
            resolved["x"] = originX;
            resolved["y"] = originY;
            resolved["placements"] = placed.ToArray();
            resolved["expansionZones"] = zones.ToArray();
            bool deferredLegend = legendWidth != 0 && placed.Count == 0 && pending.Count != 0;
            if (deferredLegend)
                resolved.Remove("embeddedForm");
            else if (legendWidth != 0)
            {
                resolved["legendX"] = (originX + width + cabinetMargin + legendGap) / scale;
                resolved["legendY"] = (originY + height) / scale;
            }
            var existing = new HashSet<string>(drawing.Page.AllFirstLevelPlacements.Select(Id), StringComparer.Ordinal);
            drawing.Spec.Value = resolved;
            try { Panel(drawing, cache, true); }
            finally { drawing.Spec.Value = spec; }
            CleanPlacedPanelMacros(drawing, scale, existing);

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
            string plateSubtitle = PanelScaleText(Name(spec, "plateSubtitle"), requestedScale, scale);
            if (plateSubtitle.Length != 0)
            {
                var sub = EplanSchematicDsl.AddZoneLabel(drawing.Page, plateSubtitle,
                    absolute(new PointD(width / 2, height + cabinetMargin + 4.5 * scale)), 1.65 * scale);
                sub.Justification = G.TextBase.JustificationType.BottomCenter;
                sub.TextColorId = 5;
            }
            string headerTitle = PanelScaleText(Name(spec, "headerTitle"), requestedScale, scale);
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
            if (drawing.Spec.Section == "panelPages") FitEmbeddedPanelLegends(drawing.Page, VerifyPanelArticles(drawing));
            foreach (var placement in drawing.Page.AllFirstLevelPlacements)
                foreach (var point in placement.GetBoundingBox())
                    area.RequireInside(point);
            drawing.LayoutEvidence = new { mode = "auto", frame = area.Frame, grid = area.Grid, requestedScale, scale,
                rails = rails.Length, physicalRows, placed = placed.Count + pending.Count, expansionReserves = zones.Count,
                wireDucts = ductShapes.Count, dinRails = dinRails.Count, zoneLabels = labels.Count, terminalStrips = terminalShapes.Count,
                pendingArticles = pending.Select(row => Required(row, "deviceId")).ToArray(), deferredLegend,
                generatedVectorDevices = PanelVectorDevices(spec),
                deviceGapMm = gap, cabinetMarginMm = cabinetMargin };
        }

        private static PointD PanelLegendPaperSize(IDictionary<string, object> spec, int rows, bool automatic)
        {
            string form = Name(spec, "embeddedForm");
            if (form.Length == 0) return new PointD(0, 0);
            bool standard = String.Equals(Path.GetFileNameWithoutExtension(form), "STANDARD_PANEL_4COL",
                StringComparison.OrdinalIgnoreCase);
            // STANDARD_PANEL_4COL spans x=12..166 mm. Its expanded header (y=267..280,
            // 13 mm including title), repeating data rows (4 mm each) and closing band
            // (y=259..263, 4 mm) use 17 + 4 * rows mm on paper.
            double width = Has(spec, "legendWidthMm") || (!standard && automatic) ? Positive(spec, "legendWidthMm") : 0;
            double height = Has(spec, "legendHeightMm") ? Positive(spec, "legendHeightMm") : 0;
            return new PointD(Math.Max(width, standard ? 154 : 0), Math.Max(height, standard ? 17.0 + 4.0 * rows : 0));
        }

        internal static double FitPanelOrigin(double requestedPaperPosition, double scale, double minimum, double maximum)
        {
            if (maximum < minimum - .001) throw new ArgumentException("No panel origin fits inside the native frame.");
            return Math.Max(minimum, Math.Min(maximum, requestedPaperPosition * scale));
        }

        internal static double FitPanelScale(double requested, double paperWidth, double paperHeight,
            double width, double height, double margin, double labelStrip, double legendWidth,
            double legendHeight, double topBand)
        {
            double boardWidth = paperWidth - labelStrip - legendWidth - (legendWidth > 0 ? 4 : 0);
            double boardHeight = paperHeight - topBand;
            if (boardWidth <= 0 || boardHeight <= 0 || boardHeight < legendHeight || (margin > 0 && boardHeight == legendHeight))
                throw new ArgumentException("The fixed-size report or annotation band exceeds the paper work area. Split the legend or use a larger sheet.");
            double minimum = Math.Max((width + 2 * margin) / boardWidth, (height + 2 * margin) / boardHeight);
            // When the table is taller than the board, the upper cabinet rim and
            // header must still fit. Only the physical plate changes paper size.
            if (margin > 0) minimum = Math.Max(minimum, margin / (boardHeight - legendHeight));
            return minimum <= requested ? requested : Math.Ceiling(minimum * 10) / 10;
        }

        private static double CenterPanel(PowerArea area, double minimum, double maximum)
        {
            if (maximum < minimum - .001)
                throw new ArgumentException("The native scaled work area cannot contain the mounting layout.");
            return Math.Max(minimum, Math.Min(maximum, area.Snap((minimum + maximum) / 2)));
        }

        private static string PanelScaleText(string label, double requested, double actual)
        {
            if (Near(requested, actual)) return label;
            return Regex.Replace(label, @"(?<![0-9.])1\s*[:：]\s*" +
                Regex.Escape(requested.ToString("0.###", Invariant)) + @"(?![0-9.])",
                "1:" + actual.ToString("0.###", Invariant));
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

        private static double[] PanelBounds(Placement placement)
        {
            var points = placement.GetBoundingBox();
            return new[] { points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y) };
        }

        internal static bool[] PanelCaptionSides(double[][] boxes, string[] numbers, double scale, bool alternate)
        {
            var below = new bool[boxes.Length];
            var remaining = Enumerable.Range(0, boxes.Length)
                .OrderByDescending(i => boxes[i][1] + boxes[i][3]).ToList();
            while (remaining.Count != 0)
            {
                double topCenter = (boxes[remaining[0]][1] + boxes[remaining[0]][3]) / 2;
                var row = remaining.TakeWhile(i => topCenter - (boxes[i][1] + boxes[i][3]) / 2 <= 4)
                    .OrderBy(i => boxes[i][0]).ToArray();
                for (int k = 1; k < row.Length; k++)
                {
                    int i = row[k], prior = row[k - 1];
                    double pitch = (boxes[i][0] + boxes[i][2] - boxes[prior][0] - boxes[prior][2]) / 2;
                    double labelSpace = scale * (2 + PanelCaptionHeight * .5 * (numbers[i].Length + numbers[prior].Length));
                    bool closeNarrow = boxes[i][0] - boxes[prior][2] <= 3 * scale &&
                        Math.Min(boxes[i][2] - boxes[i][0], boxes[prior][2] - boxes[prior][0]) <= 5 * scale;
                    below[i] = !below[prior] && (alternate || closeNarrow || pitch < labelSpace);
                }
                remaining.RemoveRange(0, row.Length);
            }
            return below;
        }

        private static void PositionAutomaticPanelLegends(IEnumerable<Function> articles, double scale, bool alternate,
            Function selected = null)
        {
            var items = articles.ToArray();
            var boxes = items.Select(PanelBounds).ToArray();
            var numbers = items.Select(article => article.Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID.ToString()).ToArray();
            var sides = PanelCaptionSides(boxes, numbers, scale, alternate);
            var occupied = new List<double[]>(boxes);
            foreach (int i in Enumerable.Range(0, items.Length).OrderBy(index => boxes[index][0]))
            {
                var article = items[i];
                var box = boxes[i];
                bool below = sides[i];
                double centerX = (box[0] + box[2]) / 2;
                double halfWidth = scale * (.45 + .5 * PanelCaptionHeight * Math.Max(1, numbers[i].Length));
                double height = 1.6 * PanelCaptionHeight * scale, gap = .6 * scale;
                double y = below ? box[1] - gap : box[3] + gap;
                // For very fine terminal pitches two alternating tracks can still
                // overlap. Walk past the actual bodies and previously reserved captions.
                while (true)
                {
                    double bottom = below ? y - height : y, top = below ? y : y + height;
                    var hit = occupied.FirstOrDefault(rect => centerX + halfWidth > rect[0] &&
                        centerX - halfWidth < rect[2] && top > rect[1] && bottom < rect[3]);
                    if (hit == null)
                    {
                        occupied.Add(new[] { centerX - halfWidth, bottom, centerX + halfWidth, top });
                        break;
                    }
                    y = below ? hit[1] - gap : hit[3] + gap;
                }
                if (selected != null && !System.Object.ReferenceEquals(selected, article)) continue;
                article.SwitchLocalPropertyPlacements(true);
                var labels = article.PropertyPlacements.ToArray();
                var legend = labels.FirstOrDefault(label => label.DisplayedProperty.AsInt == 20450);
                // Undock dependants before removing any parent in the arrangement.
                foreach (var label in labels)
                {
                    label.LockObject();
                    if (label.IsDocked) label.IsDocked = false;
                }
                foreach (var label in labels)
                    if (!System.Object.ReferenceEquals(label, legend)) label.Remove();
                if (legend == null)
                {
                    legend = new G.PropertyPlacement();
                    legend.Create(article, Properties.Function.FUNC_ARTICLEPLACEMENT_CAPTIONID);
                }
                legend.IsDocked = false;
                legend.IsVisible = true;
                legend.Rotation = 0;
                legend.Height = PanelCaptionHeight;
                legend.Justification = below ? G.TextBase.JustificationType.TopCenter : G.TextBase.JustificationType.BottomCenter;
                legend.Location = new PointD(centerX - article.Location.X, y - article.Location.Y);
            }
        }

        private static void CleanPlacedPanelMacros(Drawing drawing, double scale, HashSet<string> existing)
        {
            var macroByTag = Table(drawing.Spec.Value, "placements").Select(row => {
                var device = Device(drawing, Required(row, "deviceId"));
                return new { tag = drawing.Tag(Required(device, "tag", "deviceTag")),
                    macro = MacroPath(drawing.Project, row, device, "panelMacroPath") };
            }).ToLookup(row => row.tag, row => row.macro, StringComparer.OrdinalIgnoreCase);
            var articles = drawing.Page.Functions.Where(item => item.SymbolVariant.SymbolName == "PANP").Select(article => {
                string macro = macroByTag[article.Name].FirstOrDefault(path => !String.IsNullOrWhiteSpace(path));
                return new { id = Id(article), box = PanelBounds(article),
                    directory = macro == null ? null : Path.GetDirectoryName(macro) };
            }).ToArray();
            string projectDirectory = drawing.Project.ProjectDirectoryPath;
            var work = new Stack<Placement>(drawing.Page.AllFirstLevelPlacements.Where(item => !existing.Contains(Id(item))));
            while (work.Count != 0)
            {
                var item = work.Pop();
                if (!item.IsValid || item is ReportBlockReference || item is Function || item is G.PropertyPlacement) continue;
                var group = item as Group;
                if (group != null)
                {
                    var children = group.SubPlacements;
                    var owners = children.OfType<Function>().Where(f => f.IsValid && f.SymbolVariant.SymbolName == "PANP").ToArray();
                    if (owners.Length == 1)
                    {
                        var owner = articles.SingleOrDefault(article => article.id == Id(owners[0]));
                        if (owner != null) CleanPanelDecoration(children, scale, owner.directory, projectDirectory);
                    }
                    // A group can hold nested article groups of its own.
                    foreach (var child in children)
                        if (owners.Length != 1 || child is Group) work.Push(child);
                }
                else if (item is G.Text || item is G.Image || item is Block)
                {
                    // Some vendors insert loose graphics next to PANP. Only touch
                    // newly inserted decoration fully within exactly one physical body.
                    double[] bounds = PanelBounds(item);
                    var owners = articles.Where(a => bounds[0] >= a.box[0] - .01 && bounds[1] >= a.box[1] - .01 &&
                        bounds[2] <= a.box[2] + .01 && bounds[3] <= a.box[3] + .01).Take(2).ToArray();
                    if (owners.Length == 1) CleanPanelDecoration(new[] { item }, scale, owners[0].directory, projectDirectory);
                }
            }
        }

        private static void CleanPanelDecoration(IEnumerable<Placement> children, double scale,
            string macroDirectory, string projectDirectory)
        {
            foreach (var item in children.ToArray())
            {
                if (!item.IsValid || item is Function || item is ReportBlockReference || item is G.PropertyPlacement)
                    continue;
                var group = item as Group;
                if (group != null)
                {
                    // A nested device or report owns its own annotation.
                    if (!group.SubPlacements.OfType<Function>().Any())
                        CleanPanelDecoration(group.SubPlacements, scale, macroDirectory, projectDirectory);
                    continue;
                }
                var block = item as Block;
                if (block != null)
                {
                    if (block.RefCount == 1 && !block.SubPlacements.OfType<Function>().Any())
                        CleanPanelDecoration(block.SubPlacements, scale, macroDirectory, projectDirectory);
                    continue;
                }
                var text = item as G.Text;
                if (text != null && text.IsVisible && text.Height > 0 && text.Height / scale < 1.1)
                {
                    text.LockObject();
                    text.IsVisible = false;
                    continue;
                }
                var image = item as G.Image;
                if (image == null || !image.IsVisible) continue;
                string file = image.FileName;
                if (String.IsNullOrWhiteSpace(file)) continue;  // no proven external reference
                if (!EplanProjectCli.PanelImageExists(file, macroDirectory, path => PathMap.SubstitutePath(path),
                        PathMap.SubstitutePath("$(MD_IMG)")) &&
                    !EplanProjectCli.PanelImageExists(file, projectDirectory, path => PathMap.SubstitutePath(path),
                        PathMap.SubstitutePath("$(IMG)")))
                {
                    image.LockObject();
                    image.IsVisible = false;
                }
            }
        }

        internal static void FinishSinglePanelPlacement(Function article, string macro, Placement[] additions)
        {
            var page = article.Page;
            double scale = (double)page.Properties.PAGE_SCALE;
            var work = new Stack<Placement>(additions);
            while (work.Count != 0)
            {
                var item = work.Pop();
                if (!item.IsValid || item is ReportBlockReference || item is Function) continue;
                var group = item as Group;
                if (group != null)
                    foreach (var child in group.SubPlacements) work.Push(child);
                else CleanPanelDecoration(new[] { item }, scale, Path.GetDirectoryName(macro), page.Project.ProjectDirectoryPath);
            }
            string plate = article.Properties.FUNC_ARTICLEPLACEMENT_MOUNTINGPLATE.ToString();
            var siblings = page.Functions.Where(f => f.IsValid && f.SymbolVariant.SymbolName == "PANP" &&
                Id(f) != Id(article) && plate.Length != 0 &&
                String.Equals(f.Properties.FUNC_ARTICLEPLACEMENT_MOUNTINGPLATE.ToString(), plate, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (article.Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID.IsEmpty)
            {
                var used = new HashSet<string>(siblings.Select(f => f.Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID.ToString()),
                    StringComparer.Ordinal);
                int next = 1;
                while (used.Contains(next.ToString(Invariant))) next++;
                article.Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID = next.ToString(Invariant);
            }
            PositionAutomaticPanelLegends(siblings.Concat(new[] { article }), scale, false, article);
        }

        // Geometry is in native page units. Return a measured rectangle for
        // each native form, with space for existing notes and other legends.
        internal static double[][] FitPanelLegendColumn(double[] area, double platesRight, double gap,
            double[][] sizes, double[][] obstacles)
        {
            var result = new List<double[]>();
            double first = Math.Max(area[0], platesRight + gap);
            var taken = obstacles.Where(box => box[2] + gap > first && box[0] - gap < area[2] &&
                box[3] + gap > area[1] && box[1] - gap < area[3]).ToList();
            foreach (var size in sizes)
            {
                if (!(size[0] > 0 && size[1] > 0))
                    throw new ArgumentException("An embedded panel form has no measurable native bounds.");
                var columns = new[] { first }.Concat(taken.Select(box => box[2] + gap))
                    .Where(x => x >= first && x + size[0] <= area[2] + .001).Distinct().OrderBy(x => x);
                var tops = new[] { area[3] }.Concat(taken.Select(box => box[1] - gap))
                    .Where(y => y <= area[3] && y - size[1] >= area[1] - .001).Distinct().OrderByDescending(y => y);
                var fit = (from x in columns from y in tops
                           where !taken.Any(box => x < box[2] + gap - .001 && x + size[0] > box[0] - gap + .001 &&
                               y > box[1] - gap + .001 && y - size[1] < box[3] + gap - .001)
                           select new[] { x, y - size[1], x + size[0], y }).FirstOrDefault();
                if (fit == null)
                    throw new ArgumentException("The measured panel legends and notes do not fit to the right of all plates. " +
                        "Use a larger approved frame, change the panel scale, or split the sheet.");
                taken.Add(fit);
                result.Add(fit);
            }
            return result.ToArray();
        }

        private static string[] PanelVectorDevices(IDictionary<string, object> spec)
        {
            return Table(spec, "placements").Where(row => Name(row, "panelMacroSource") == "generated-vector")
                .Select(row => Required(row, "deviceId")).ToArray();
        }

        // A graphic outline or another device's article must never satisfy a
        // planned placement, including in the legacy explicit layout path.
        private static string VerifyPanelArticles(Drawing drawing)
        {
            var unmatched = drawing.Page.Functions.Where(f => f.IsValid && f.SymbolVariant.SymbolName == "PANP").ToList();
            int matched = 0;
            foreach (var row in Table(drawing.Spec.Value, "placements"))
            {
                var device = Device(drawing, Required(row, "deviceId"));
                string part = First(device, "partNumber", "partNr", "model");
                if (part.Length == 0) continue;
                string variant = ArticleVariant(device, true), tag = drawing.Tag(Required(device, "tag", "deviceTag"));
                var article = unmatched.FirstOrDefault(f => String.Equals(f.Name, tag, StringComparison.OrdinalIgnoreCase) &&
                    f.ArticleReferences.Any(r => String.Equals(r.PartNr, part, StringComparison.OrdinalIgnoreCase) &&
                        String.Equals(r.VariantNr, variant, StringComparison.OrdinalIgnoreCase)));
                if (article == null) throw new InvalidOperationException("Missing native PANP placement for " +
                    tag + " (" + part + ", variant " + variant + ").");
                unmatched.Remove(article);
                matched++;
            }
            if (matched == 0 || Name(drawing.Spec.Value, "embeddedForm").Length == 0) return null;
            string panelTag = Name(drawing.Spec.Value, "panelTag");
            return drawing.Tag(panelTag.Length == 0 ? drawing.Spec.Counter + "UE1" : panelTag);
        }

        internal static void FitEmbeddedPanelLegends(Page page, string expectedPanel = null)
        {
            var plates = page.Functions.Where(item => item.IsValid && item.SymbolVariant.SymbolName == "PAN").ToArray();
            if (plates.Length == 0 && expectedPanel == null) return;
            var native = new List<ReportBlockReference>();
            var obstacles = new List<double[]>();
            var stack = new Stack<Placement>(page.AllFirstLevelPlacements);
            while (stack.Count != 0)
            {
                var item = stack.Pop();
                if (!item.IsValid || item is MacroBox) continue;
                var report = item as ReportBlockReference;
                if (report != null && report.ReportBlock != null && report.ReportBlock.IsValid &&
                    report.ReportBlock.Type == DocumentTypeManager.DocumentType.PanelLayoutCaption)
                {
                    native.Add(report);
                    continue;
                }
                var group = item as Group;
                if (group != null && !(item is ReportBlockReference))
                    foreach (var child in group.SubPlacements) stack.Push(child);
                else
                {
                    var graphic = item as G.GraphicalPlacement;
                    if (graphic == null || graphic.IsVisible) obstacles.Add(PanelBounds(item));
                }
            }
            if (expectedPanel != null && !native.Any(report => report.ReportBlock.Functions.OfType<Function>().Any(f =>
                f.IsValid && f.SymbolVariant.SymbolName == "PAN" && String.Equals(f.Name, expectedPanel, StringComparison.OrdinalIgnoreCase))))
                throw new InvalidOperationException("Missing native embedded panel legend for " + expectedPanel + ".");
            if (native.Count == 0) return;
            var reports = native.OrderBy(item => item.ReportBlock.Functions.OfType<Function>().Select(f => f.Name)
                .OrderBy(name => name, StringComparer.Ordinal).FirstOrDefault(), StringComparer.Ordinal)
                .ThenBy(Id, StringComparer.Ordinal).ToArray();
            var area = ReadPowerArea(page);
            var original = reports.Select(PanelBounds).ToArray();
            var targets = FitPanelLegendColumn(new[] { area.Left, area.Bottom, area.Right, area.Top },
                plates.Max(plate => PanelBounds(plate)[2]), 4 * (double)page.Properties.PAGE_SCALE,
                original.Select(box => new[] { box[2] - box[0], box[3] - box[1] }).ToArray(), obstacles.ToArray());
            for (int i = 0; i < reports.Length; i++)
            {
                double dx = targets[i][0] - original[i][0], dy = targets[i][1] - original[i][1];
                if (Math.Abs(dx) <= .01 && Math.Abs(dy) <= .01) continue;
                reports[i].LockObject();
                reports[i].Move(new PointD(dx, dy));
                var saved = PanelBounds(reports[i]);
                if (saved.Where((value, n) => Math.Abs(value - targets[i][n]) > .1).Any())
                    throw new InvalidOperationException("The native panel form did not move to its reserved column on " + page.Name);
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

    public static partial class EplanApiToolkit
    {
        public static Function PlaceAlignedArticle(Function panel, Page page, string partNr, string variant,
            int macroVariant, PointD initialInsertion, PointD target, bool alignToLeft)
        {
            return PlaceAlignedArticle(panel, page, partNr, variant, macroVariant, initialInsertion, target,
                alignToLeft, .01, null, false);
        }

        public static Function PlaceAlignedArticle(Function panel, Page page, string partNr, string variant,
            int macroVariant, PointD initialInsertion, PointD target, bool alignToLeft, double tolerance, MacroOriginOffsetCache cache)
        {
            return PlaceAlignedArticle(panel, page, partNr, variant, macroVariant, initialInsertion, target,
                alignToLeft, tolerance, cache, false);
        }

        public static Function PlaceAlignedArticle(Function panel, Page page, string partNr, string variant,
            int macroVariant, PointD initialInsertion, PointD target, bool alignToLeft, double tolerance,
            MacroOriginOffsetCache cache, bool allowProceduralFallback)
        {
            if (panel == null || page == null || !panel.Page.Equals(page))
                throw new ArgumentException("The panel must belong to the supplied page.");
            if (EplanProjectCli.IsMountingPlatePage(page.Name) && page.Name.StartsWith("=COMMON+", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Place the mounting plate in its actual cabinet function before adding articles.");
            if (Double.IsNaN(tolerance) || tolerance < 0) throw new ArgumentOutOfRangeException("tolerance");
            var device = new Dictionary<string, object> { { "id", "article" }, { "partNumber", partNr }, { "articleVariant", variant } };
            var row = new Dictionary<string, object> { { "deviceId", "article" }, { "macroVariant", macroVariant } };
            var spec = new Dictionary<string, object> { { "placements", new[] { row } } };
            string planned;
            bool preferPlanned = EplanProjectCli.TryGetPlannedPanelMacro(page.Project, partNr, variant, out planned);
            if (preferPlanned) row["panelMacroPath"] = planned;
            EplanProjectCli.PreparePanelArticles(page.Project, spec, new[] { device }, preferPlanned);
            object macroSource;
            if (!allowProceduralFallback &&
                row.TryGetValue("panelMacroSource", out macroSource) &&
                String.Equals(Convert.ToString(macroSource, System.Globalization.CultureInfo.InvariantCulture),
                    "generated-vector", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Missing official RT=6 panel macro for " + partNr + " (variant " + variant +
                    "). Silent procedural vector fallback is disabled by default; ask the user to supply an official .ema macro, " +
                    "replace the part, or pass allowProceduralFallback: true after explicit user approval.");
            }
            string macro = Convert.ToString(row["panelMacroPath"], System.Globalization.CultureInfo.InvariantCulture);
            var prior = new HashSet<string>(page.AllFirstLevelPlacements.Select(p => p.ObjectIdentifier.ToString()), StringComparer.Ordinal);
            try
            {
                string checksum = null;
                if (cache != null)
                    using (var hash = System.Security.Cryptography.SHA256.Create())
                    using (var stream = File.OpenRead(macro))
                        checksum = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                var article = PlaceAlignedArticle(panel, page, partNr, variant, macroVariant, initialInsertion, target,
                    alignToLeft, tolerance, cache, checksum);
                if (!article.ArticleReferences.Any(r => r.PartNr == partNr && r.VariantNr == variant))
                {
                    try { article.AddArticleReference(partNr, variant, 1); }
                    catch (CannotAddArticleException)
                    {
                        article.Properties.FUNC_ARTICLE_PARTNR[1] = partNr;
                        article.Properties.FUNC_ARTICLE_VARIANT[1] = variant;
                        article.Properties.FUNC_ARTICLE_COUNT[1] = 1;
                    }
                }
                var additions = page.AllFirstLevelPlacements.Where(p => !prior.Contains(p.ObjectIdentifier.ToString())).ToArray();
                EplanStandardGenerators.FinishSinglePanelPlacement(article, macro, additions);
                return article;
            }
            catch
            {
                RemoveNewPlacements(page, prior);
                throw;
            }
        }
    }

    public static partial class EplanProjectCli
    {
        internal static void EnsurePanelLegendForm(Project project, string form)
        {
            string name = Path.GetFileNameWithoutExtension(form) + ".f18";
            using (var masterdata = new Eplan.EplApi.HEServices.Masterdata())
            {
                if (ProjectFormNames(masterdata, project).Contains(name)) return;
                if (File.Exists(form))
                {
                    ImportLocalProjectMasterData(project, form, name, "Forms");
                    return;
                }
                if (String.Equals(name, "STANDARD_PANEL_4COL.f18", StringComparison.OrdinalIgnoreCase))
                    foreach (string start in new[] { AppDomain.CurrentDomain.BaseDirectory, Directory.GetCurrentDirectory() })
                        for (var root = new DirectoryInfo(start); root != null; root = root.Parent)
                        {
                            string source = Path.Combine(root.FullName, "templates", "forms", name);
                            if (!File.Exists(source)) continue;
                            ImportLocalProjectMasterData(project, source, name, "Forms");
                            return;
                        }
                ImportProjectMasterData(project, new[] { name });
            }
        }
    }
}
