using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanApiToolkit
    {
        public static int ApplyLocationPrefixToVisibleNames(IEnumerable<Page> pages)
        {
            if (pages == null)
                throw new ArgumentNullException("pages");
            return pages.Where(page => page != null && page.IsValid).Select(page => ApplyLocationPrefixToVisibleNames(page)).Sum();
        }

        public static int ApplyLocationPrefixToVisibleNames(Page page)
        {
            var boxes = page.AllPlacements.OfType<LocationBox>().Where(box => box.IsValid).ToArray();
            int changed = 0;
            foreach (var function in page.Functions.Where(item => item.IsValid && item.IsPlaced))
            {
                if (function is Cable || function is ConnectionDefinitionPoint || function is Terminal)
                    continue;
                string name = function.Name ?? "";
                string shown = function.VisibleName ?? "";
                string symbol = ReadOptional(() => function.SymbolVariant.SymbolName);
                if (symbol == "NWB1CPPO")
                {
                    var duplicate = Regex.Match(name, @"^(?<prefix>.*?)-(?<tag>[^-+:]+)-\k<tag>(?<suffix>:[^-+]+)?$");
                    if (duplicate.Success)
                    {
                        string deviceTag = "-" + duplicate.Groups["tag"].Value;
                        name = duplicate.Groups["prefix"].Value + deviceTag + duplicate.Groups["suffix"].Value;
                        function.Name = name;
                        shown = deviceTag;
                        changed++;
                    }
                }
                var match = Regex.Match(name, @"(?<location>\+[^+\-:]+)(?<device>-[^-+:]+)");
                if (!match.Success)
                    continue;
                if (shown.Length == 0 && function.IsMainFunction &&
                    (ReadOptional(() => function.FunctionCategory).IndexOf("motor", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     Regex.IsMatch(match.Groups["device"].Value, @"^-\d+M\d+$", RegexOptions.IgnoreCase)) &&
                    boxes.Any(box => Contains(box.GetBoundingBox(), function.Location)))
                    shown = match.Groups["device"].Value;
                if (!shown.StartsWith("-", StringComparison.Ordinal))
                    continue;
                function.VisibleName = match.Groups["location"].Value + shown;
                foreach (var property in function.PropertyPlacements.Where(item => item.DisplayedProperty.AsInt == 20010))
                    property.Justification = G.TextBase.JustificationType.TopRight;
                changed++;
            }
            return changed;
        }

        private static bool Contains(PointD[] box, PointD point)
        {
            return box != null && box.Length >= 2 &&
                point.X >= Math.Min(box[0].X, box[1].X) && point.X <= Math.Max(box[0].X, box[1].X) &&
                point.Y >= Math.Min(box[0].Y, box[1].Y) && point.Y <= Math.Max(box[0].Y, box[1].Y);
        }

        public static Cable ValveCable(Project project, Page page, string fullTag, double x, double topY,
            double bottomY, string cableType, double? lengthMeters, int wireCount, CableCoreMap cores,
            string partNr = null, string variant = "1")
        {
            if (String.IsNullOrWhiteSpace(fullTag) || String.IsNullOrWhiteSpace(cableType) || wireCount < 2 || cores == null ||
                topY <= bottomY || (lengthMeters.HasValue && !(lengthMeters.Value > 0 && !Double.IsInfinity(lengthMeters.Value))))
                throw new ArgumentException("Supply an actual valve cable tag, type, wire count, endpoints and core map.");
            foreach (var box in page.AllPlacements.OfType<LocationBox>().Where(box => box.IsValid))
            {
                var bounds = box.GetBoundingBox();
                if (SegmentOverlapsBox(bounds, x, topY) || SegmentOverlapsBox(bounds, x, bottomY))
                    throw new ArgumentException("Main and auxiliary valve cable definitions must lie outside native location boxes.");
            }

            Cable main = null;
            for (int index = 0; index < 2; ++index)
            {
                bool isMain = index == 0;
                double y = isMain ? topY : bottomY;
                ConnectionDefinitionPoint point;
                var cable = CreateCableDefinitionWithCrossing(project, page, fullTag,
                    new PointD(x - 2.4, y), new PointD(x + 2.4, y), isMain, out point);
                cable.SwitchLocalPropertyPlacements(true);
                foreach (var placement in cable.PropertyPlacements.ToArray())
                    placement.Remove();
                if (isMain)
                {
                    main = cable;
                    cable.Properties.FUNC_CABLETYPE = cableType;
                    cable.Properties.FUNC_CABLEWIRECOUNT = wireCount.ToString(CultureInfo.InvariantCulture);
                    if (lengthMeters.HasValue)
                        cable.Properties.FUNC_CABLELENGTH = lengthMeters.Value.ToString(CultureInfo.InvariantCulture);
                    if (!String.IsNullOrWhiteSpace(partNr))
                    {
                        cable.AddArticleReference(partNr, variant, 1);
                        ShowPart(cable, new PointD(6.6, -2.0), 1.65);
                    }
                    var tagProperty = new AnyPropertyId { AsInt = 20010 };
                    ShowProperty(cable, tagProperty, new PointD(6.6, 2.6), 1.5, G.TextBase.JustificationType.TopLeft);
                }
                if (point == null)
                {
                    point = (ConnectionDefinitionPoint)SymbolReference.Create(Variant(project, "CDP", 0), page);
                    point.Location = new PointD(x, y);
                    point.Name = fullTag;
                    point.IsMainFunction = false;
                }
                cores.Add(point, (index + 1).ToString(CultureInfo.InvariantCulture));
            }
            return main;
        }

        private static bool SegmentOverlapsBox(PointD[] box, double x, double y)
        {
            return box != null && box.Length >= 2 &&
                x + 2.4 >= Math.Min(box[0].X, box[1].X) && x - 2.4 <= Math.Max(box[0].X, box[1].X) &&
                y >= Math.Min(box[0].Y, box[1].Y) && y <= Math.Max(box[0].Y, box[1].Y);
        }

        public static int NormalizeWireLabelsAndColors(Project project, CableCoreMap cableCores,
            Func<Connection, string> colorForIndividualWire = null, Func<Cable, bool> isNetworkCable = null)
        {
            return NormalizeWireLabelsAndColors(project, cableCores, null, colorForIndividualWire, isNetworkCable);
        }

        public static int NormalizeWireLabelsAndColors(Project project, CableCoreMap cableCores, Page scope,
            Func<Connection, string> colorForIndividualWire, Func<Cable, bool> isNetworkCable)
        {
            int updated = 0;
            var networkPoints = new Dictionary<Tuple<string, string>, PointD>();
            foreach (var connection in new DMObjectsFinder(project).GetConnections(null)
                .Where(item => item.IsValid && !item.IsTemplate && item.RepresentationType.ToString() == "Circuit" &&
                    (scope == null || item.StartSymbolReference != null && item.EndSymbolReference != null &&
                    scope.Equals(item.StartSymbolReference.Page) && scope.Equals(item.EndSymbolReference.Page))))
            {
                string cableName = ReadOptional(() => connection.CableDefinitionLine.Name);
                if (connection.KindOfWire.ToString() == "Cable" || cableName.Length != 0 ||
                    NativeCableFlag(connection))
                {
                    if (cableName.Length > 0)
                        foreach (var point in connection.ConnectionDefPoints.Where(item =>
                            item.Name == cableName && (scope == null || scope.Equals(item.Page))))
                        {
                            var key = Tuple.Create(cableName, point.Page.Name);
                            if (!networkPoints.ContainsKey(key))
                                networkPoints.Add(key, point.Location);
                        }
                    continue;
                }
                string designation = ReadOptional(() => connection.Properties.CONNECTION_DESIGNATION);
                var defPoints = connection.ConnectionDefPoints.Where(item => scope == null || scope.Equals(item.Page)).ToArray();
                if (designation.Length == 0)
                {
                    foreach (var dp in defPoints)
                    {
                        string candidate = ReadOptional(() => dp.Properties.CONNECTION_DESIGNATION);
                        if (candidate.Length == 0)
                            candidate = ReadOptional(() => dp.Properties.CDP_CON_DESIGNATION);
                        if (candidate.Length > 0)
                        {
                            designation = candidate;
                            break;
                        }
                    }
                }
                string color = colorForIndividualWire == null ? DefaultWireColor(designation) : colorForIndividualWire(connection);
                if (!String.IsNullOrEmpty(color))
                {
                    connection.Properties.CONNECTION_WIRENUMBER = color;
                    connection.Properties.CONNECTION_WIRETYPE = "ZR-RV";
                    updated++;
                }
                foreach (var point in defPoints)
                {
                    string label = ReadOptional(() => point.Properties.CDP_CON_DESIGNATION);
                    if (label.Length == 0)
                        label = ReadOptional(() => point.Properties.CONNECTION_DESIGNATION);
                    if (label.Length > 0 && designation.Length > 0 &&
                        !String.Equals(label, designation, StringComparison.Ordinal))
                    {
                        point.Properties.CONNECTION_DESIGNATION = designation;
                        label = designation;
                    }
                    if (!String.IsNullOrEmpty(color))
                    {
                        string ptColor = ReadOptional(() => point.Properties.CONNECTION_WIRENUMBER);
                        if (ptColor.Length > 0 && !String.Equals(ptColor, color, StringComparison.OrdinalIgnoreCase))
                            point.Properties.CONNECTION_WIRENUMBER = color;
                    }
                    if (label.Length == 0 && !point.PropertyPlacements.Any(item => item.IsVisible && item.DisplayedProperty.AsInt == 31011))
                    {
                        point.SymbolVariant = Variant(project, "CDPNG", 0);
                        point.SwitchLocalPropertyPlacements(true);
                        foreach (var property in point.PropertyPlacements.ToArray())
                            property.Remove();
                        continue;
                    }
                    foreach (var property in point.PropertyPlacements.Where(item => item.IsVisible))
                    {
                        int attribute = property.DisplayedProperty.AsInt;
                        if ((attribute == 31004 || attribute == 31031) &&
                            Regex.IsMatch(ReadOptional(() => property.Contents).Trim().TrimEnd(';'),
                                @"(?:^|@)(BU|BK|LBU|GNYE)$", RegexOptions.IgnoreCase))
                            property.IsVisible = false;
                        else if (property.DisplayedProperty.AsInt == 31011)
                        {
                            var original = property.Location;
                            property.LockObject();
                            if (property.IsDocked) property.IsDocked = false;
                            property.Location = Math.Abs(original.Y) > Math.Abs(original.X)
                                ? new PointD(0, original.Y < 0 ? -0.5 : 0.5)
                                : new PointD(original.X < 0 ? -0.5 : 0.5, 0);
                        }
                    }
                }
            }

            var pages = scope == null ? project.Pages : new[] { scope };
            foreach (var cable in pages.Where(page => page.IsValid).SelectMany(page => page.Functions)
                .OfType<Cable>().Where(item => item.IsMainFunction && item.IsPlaced))
            {
                bool network = isNetworkCable != null ? isNetworkCable(cable) :
                    Regex.IsMatch(ReadOptional(() => cable.Properties.FUNC_CABLETYPE),
                        @"\b(CAT\s*[5678][A-Z]?|PROFINET|ETHERNET|RJ45|PATCHCORD)\b", RegexOptions.IgnoreCase);
                PointD point;
                if (!network || !networkPoints.TryGetValue(Tuple.Create(cable.Name, cable.Page.Name), out point))
                    continue;
                var visibleLabels = cable.PropertyPlacements.Where(item => item.IsVisible).ToArray();
                if (visibleLabels.Length == 1 && visibleLabels[0].DisplayedProperty.AsInt == 20010)
                    continue;
                cable.SwitchLocalPropertyPlacements(true);
                foreach (var label in cable.PropertyPlacements.Where(item => item.DisplayedProperty.AsInt == 20010 && item.IsVisible))
                {
                    var origin = cable.Location;
                    var previous = label.Location;
                    label.LockObject();
                    if (label.IsDocked) label.IsDocked = false;
                    bool vertical = Math.Abs(Math.Sin(label.Rotation)) > 0.7;
                    label.Location = vertical
                        ? new PointD(point.X + 2.1 - origin.X, previous.Y)
                        : new PointD(previous.X, point.Y + 2.1 - origin.Y);
                }
            }
            if (cableCores != null)
                cableCores.Reapply(project);
            return updated;
        }

        private static string DefaultWireColor(string designation)
        {
            if (Regex.IsMatch(designation, @"^(?:[A-Z][0-9]{2})?\d*PE$", RegexOptions.IgnoreCase)) return "GNYE";
            if (Regex.IsMatch(designation, @"^(?:[A-Z][0-9]{2})?N[0-9]*$", RegexOptions.IgnoreCase)) return "LBU";
            if (Regex.IsMatch(designation, @"^(?:[A-Z][0-9]{2})?(?:24|0)V[0-9]*$", RegexOptions.IgnoreCase)) return "BU";
            if (Regex.IsMatch(designation, @"^(?:[A-Z][0-9]{2})?[0-9]*L[1-3]$", RegexOptions.IgnoreCase)) return "BK";
            return null;
        }

        private static bool NativeCableFlag(Connection connection)
        {
            try { return connection.Properties.CONNECTION_IS_CABLE.ToBool(); }
            catch (EmptyPropertyException) { return false; }
            catch (PropertyNotFoundException) { return false; }
        }

        public static int ArrangeContactImages(IEnumerable<Function> functions, PointD firstOffset, PointD? alternateOffset = null)
        {
            int count = 0;
            foreach (var function in functions.Where(item => item.IsValid && item.IsPlaced)
                .OrderBy(item => item.Location.X).ThenByDescending(item => item.Location.Y))
            {
                var image = function.ContactImage;
                if (image == null)
                    continue;
                PointD offset = count % 2 == 1 && alternateOffset.HasValue ? alternateOffset.Value : firstOffset;
                image.AutoAlign = false;
                image.Location = new PointD(function.Location.X + offset.X, function.Location.Y + offset.Y);
                count++;
            }
            return count;
        }

        public sealed class DxfEntity
        {
            public DxfEntity() { LineWidth = 0.25; }
            public string Type { get; set; }
            public PointD[] Points { get; set; }
            public double[] Bulges { get; set; }
            public bool Closed { get; set; }
            public double Radius { get; set; }
            public double StartAngle { get; set; }
            public double EndAngle { get; set; }
            public string Text { get; set; }
            public double TextHeight { get; set; }
            public double Rotation { get; set; }
            public short ColorId { get; set; }
            public double LineWidth { get; set; }
        }

        public static IList<Placement> RenderDxfGeometry(Page page, IEnumerable<DxfEntity> entities, PointD offset, double scale)
        {
            if (!(scale > 0) || Double.IsInfinity(scale))
                throw new ArgumentOutOfRangeException("scale");
            var source = entities.ToArray();
            foreach (var entity in source)
                ValidateDxfEntity(entity);
            var result = new List<Placement>();
            foreach (var entity in source)
            {
                var points = entity.Points.Select(point => new PointD(offset.X + point.X * scale, offset.Y + point.Y * scale)).ToArray();
                G.GraphicalPlacement placement;
                switch (entity.Type.ToUpperInvariant())
                {
                    case "LINE":
                        var line = new G.Line();
                        line.Create(page, points[0], points[1]);
                        placement = line;
                        break;
                    case "CIRCLE":
                    case "ARC":
                        var arc = new G.Arc();
                        arc.Create(page);
                        if (String.Equals(entity.Type, "CIRCLE", StringComparison.OrdinalIgnoreCase))
                            arc.SetCircle(points[0], entity.Radius * scale);
                        else
                            arc.SetArc(points[0], entity.Radius * scale, ToRadians(entity.StartAngle), ToRadians(entity.EndAngle), false);
                        placement = arc;
                        break;
                    case "LWPOLYLINE":
                        var polyline = new G.PolyLine();
                        polyline.Create(page);
                        for (int i = 0; i < points.Length; i++)
                        {
                            PointD point = points[i];
                            polyline.SetPointAt(i, ref point);
                        }
                        polyline.Closed = entity.Closed;
                        if (entity.Bulges != null)
                            for (int i = 0; i < entity.Bulges.Length; i++)
                                if (entity.Bulges[i] != 0)
                                    polyline.SetBulgeAt(i, entity.Bulges[i]);
                        placement = polyline;
                        break;
                    case "TEXT":
                        var label = new G.Text();
                        var localized = new MultiLangString();
                        localized.AddString(ISOCode.Language.L___, entity.Text);
                        label.Create(page, localized, entity.TextHeight * scale);
                        label.Location = points[0];
                        label.Rotation = ToRadians(entity.Rotation);
                        placement = label;
                        break;
                    default:
                        throw new InvalidOperationException("Unknown DXF geometry type.");
                }
                placement.Pen = new G.Pen(entity.ColorId, 0, 1.0, entity.LineWidth, placement.Pen.LineEndType);
                result.Add(placement);
            }
            return result;
        }

        private static void ValidateDxfEntity(DxfEntity item)
        {
            if (item == null || item.Points == null || item.Points.Length == 0 || String.IsNullOrWhiteSpace(item.Type) ||
                !Finite(item.LineWidth) || item.LineWidth <= 0 || item.Points.Any(point => !Finite(point.X) || !Finite(point.Y)))
                throw new ArgumentException("DXF geometry requires a supported type, finite points and a positive line width.");
            switch (item.Type.ToUpperInvariant())
            {
                case "LINE":
                    if (item.Points.Length == 2) return;
                    break;
                case "CIRCLE":
                case "ARC":
                    if (item.Points.Length == 1 && item.Radius > 0 && Finite(item.Radius) &&
                        Finite(item.StartAngle) && Finite(item.EndAngle)) return;
                    break;
                case "LWPOLYLINE":
                    if (item.Points.Length >= 2 && (item.Bulges == null ||
                        item.Bulges.Length <= item.Points.Length && item.Bulges.All(Finite))) return;
                    break;
                case "TEXT":
                    if (item.Points.Length == 1 && !String.IsNullOrWhiteSpace(item.Text) && item.TextHeight > 0 &&
                        Finite(item.TextHeight) && Finite(item.Rotation)) return;
                    break;
            }
            throw new ArgumentException("Invalid DXF entity geometry: " + item.Type);
        }

        private static bool Finite(double value) { return !Double.IsNaN(value) && !Double.IsInfinity(value); }
        private static double ToRadians(double angle) { return angle * Math.PI / 180.0; }

        private static string ReadOptional(Func<object> get)
        {
            try { return Convert.ToString(get(), CultureInfo.InvariantCulture) ?? ""; }
            catch (EmptyPropertyException) { return ""; }
            catch (PropertyNotFoundException) { return ""; }
            catch (NullReferenceException) { return ""; }
        }
    }
}
