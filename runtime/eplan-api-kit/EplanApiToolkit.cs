using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    /// <summary>Helpers for an explicitly writable project or working copy.</summary>
    public static partial class EplanApiToolkit
    {
        public static G.PropertyPlacement ShowPart(SymbolReference symbol, PointD offset, double height,
            G.TextBase.JustificationType justification = G.TextBase.JustificationType.TopLeft)
        {
            AnyPropertyId property = Properties.Function.FUNC_ARTICLE_PARTNR;
            property.Index = 1;
            return ShowProperty(symbol, property, offset, height, justification);
        }

        public static G.PropertyPlacement ShowProperty(SymbolReference symbol, AnyPropertyId property,
            PointD offset, double height, G.TextBase.JustificationType justification)
        {
            symbol.SwitchLocalPropertyPlacements(true);
            return AppendProperty(symbol, property, offset, height, justification);
        }

        // SwitchLocalPropertyPlacements(true) recopies the symbol defaults on this host.
        // Call this after selecting the local arrangement once for a group of labels.
        internal static G.PropertyPlacement AppendProperty(SymbolReference symbol, AnyPropertyId property,
            PointD offset, double height, G.TextBase.JustificationType justification)
        {
            var placement = new G.PropertyPlacement();
            placement.Create(symbol, property);
            placement.IsDocked = false;
            placement.Location = offset;
            placement.Height = height;
            placement.Justification = justification;
            placement.IsVisible = true;
            return placement;
        }

        public static IList<G.Line> DashedLineC(Page page, PointD start, PointD end, short colorId,
            double width, double dash = 2.6, double gap = 1.6)
        {
            if (Double.IsNaN(dash) || Double.IsInfinity(dash) || dash <= 0 || Double.IsNaN(gap) ||
                Double.IsInfinity(gap) || gap < 0 || width <= 0)
                throw new ArgumentOutOfRangeException("dash", "Dash and width must be positive; gap must be nonnegative.");

            double dx = end.X - start.X;
            double dy = end.Y - start.Y;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            if (Double.IsNaN(distance) || Double.IsInfinity(distance))
                throw new ArgumentException("Line points must be finite.");
            var lines = new List<G.Line>();
            for (double offset = 0; offset < distance; offset += dash + gap)
            {
                double begin = offset / distance;
                double finish = Math.Min(offset + dash, distance) / distance;
                var line = new G.Line();
                line.Create(page, new PointD(start.X + dx * begin, start.Y + dy * begin),
                    new PointD(start.X + dx * finish, start.Y + dy * finish));
                line.Pen = new G.Pen(colorId, 0, 1.0, width, line.Pen.LineEndType);
                lines.Add(line);
            }
            return lines;
        }

        public static IList<G.Line> DashedRectC(Page page, PointD first, PointD opposite, short colorId,
            double width, double dash = 3.0, double gap = 1.8)
        {
            var result = new List<G.Line>();
            var points = new[] { first, new PointD(opposite.X, first.Y), opposite, new PointD(first.X, opposite.Y) };
            for (int i = 0; i < points.Length; ++i)
                result.AddRange(DashedLineC(page, points[i], points[(i + 1) % points.Length], colorId, width, dash, gap));
            return result;
        }

        public sealed class Strand
        {
            public Strand(double x, string designation, string core)
            {
                X = x;
                Designation = designation;
                Core = core;
            }

            public double X { get; private set; }
            public string Designation { get; private set; }
            public string Core { get; private set; }
        }

        /// <summary>Record cable core identifiers before regeneration and restore after wire numbering/coloring.</summary>
        public sealed class CableCoreMap
        {
            private sealed class Entry
            {
                public Page Page;
                public PointD Location;
                public string Cable;
                public string Core;
            }

            private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);

            public void Add(ConnectionDefinitionPoint point, string core)
            {
                if (String.IsNullOrWhiteSpace(core))
                    throw new ArgumentException("Supply the physical core identifier.", "core");
                entries[point.ObjectIdentifier.ToString()] = new Entry
                {
                    Page = point.Page, Location = point.Location, Cable = point.Name, Core = core
                };
                SetDefinitionCore(point, core);
            }

            public int Reapply(Project project)
            {
                int updated = 0;
                foreach (var connection in new DMObjectsFinder(project).GetConnections(null))
                {
                    var points = connection.ConnectionDefPoints;
                    var matchedPoints = new List<ConnectionDefinitionPoint>();
                    var values = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var point in points)
                    {
                        Entry entry;
                        if (!entries.TryGetValue(point.ObjectIdentifier.ToString(), out entry))
                            entry = entries.Values.FirstOrDefault(record => record.Page.Equals(point.Page) &&
                                String.Equals(record.Cable, point.Name, StringComparison.Ordinal) &&
                                Math.Abs(record.Location.X - point.Location.X) < 0.001 &&
                                Math.Abs(record.Location.Y - point.Location.Y) < 0.001);
                        if (entry == null)
                            continue;
                        values.Add(entry.Core);
                        matchedPoints.Add(point);
                    }
                    if (values.Count > 1)
                        throw new InvalidOperationException("Multiple physical cores resolve to the same native connection.");
                    if (values.Count == 0)
                        continue;
                    string core = values.First();
                    connection.Properties.CONNECTION_WIRENUMBER = core;
                    // A trunk definition point can be attached to every strand; only the
                    // registered strand points own core identifiers.
                    foreach (var point in matchedPoints)
                        SetDefinitionCore(point, core);
                    updated++;
                }
                return updated;
            }

            private static void SetDefinitionCore(ConnectionDefinitionPoint point, string core)
            {
                // The documented CDP_CON_WIRENUMBER field is legacy and read-only in current builds.
                // Some raw symbols cannot hold an assigned wire number until connections exist.
                try { point.Properties.CONNECTION_WIRENUMBER = core; }
                catch (PropertyNotFoundException) { }
                catch (EmptyPropertyException) { }
            }
        }

        /// <summary>Creates native strand connectors and one main cable. Call after placing real endpoint functions.
        /// The caller must run Generate.Connections and verify that every intended core belongs to this cable.</summary>
        public static Cable NativeStrandCable(Project project, Page page, string fullDeviceTag, double topY,
            double bottomY, double trunkX, IEnumerable<Strand> strands, string cableType, string articlePartNr,
            string articleVariant, string length, int wireCount, MultiLangString functionText, CableCoreMap cores)
        {
            var ordered = strands.OrderBy(strand => strand.X).ToArray();
            if (ordered.Length < 2 || ordered.Select(strand => strand.X).Distinct().Count() != ordered.Length ||
                ordered.Select(strand => strand.Designation).Distinct(StringComparer.Ordinal).Count() != ordered.Length ||
                ordered.Any(strand => String.IsNullOrWhiteSpace(strand.Designation) || String.IsNullOrWhiteSpace(strand.Core)) ||
                topY <= bottomY || trunkX <= ordered[0].X || trunkX >= ordered[ordered.Length - 1].X ||
                ordered.Any(strand => Math.Abs(strand.X - trunkX) < 0.001) || wireCount < ordered.Length || cores == null ||
                String.IsNullOrWhiteSpace(fullDeviceTag) || String.IsNullOrWhiteSpace(cableType))
                throw new ArgumentException("Supply unique strand positions and designations, a separate central trunk, and the native cable properties.");
            double middleY = (topY + bottomY) / 2.0;
            for (int i = 0; i < ordered.Length; i++)
            {
                var strand = ordered[i];
                bool first = i == 0;
                bool last = i == ordered.Length - 1;
                string symbol = first || last ? "COST" : "TST";
                AddStrand(project, page, symbol, last ? 4 : 0, strand.X, topY, strand.Designation, true);
                AddStrand(project, page, symbol, first ? 6 : 2, strand.X, bottomY, strand.Designation, false);
            }
            var top = SymbolReference.Create(Variant(project, "TS", 0), page);
            top.Location = new PointD(trunkX, topY);
            var bottom = SymbolReference.Create(Variant(project, "TS", 2), page);
            bottom.Location = new PointD(trunkX, bottomY);

            ConnectionDefinitionPoint trunkPoint;
            var cable = CreateCableDefinitionWithCrossing(project, page, fullDeviceTag,
                new PointD(trunkX - 4, middleY), new PointD(trunkX + 4, middleY), true, out trunkPoint);
            if (trunkPoint != null)
            {
                // The trunk carries the bundle identity. The individual strand
                // definition points below retain each conductor's own core.
                trunkPoint.Properties.CONNECTION_DESIGNATION = fullDeviceTag;
                trunkPoint.SwitchLocalPropertyPlacements(true);
                foreach (var property in trunkPoint.PropertyPlacements.ToArray()) property.Remove();
            }
            cable.Properties.FUNC_CABLETYPE = cableType;
            cable.Properties.FUNC_CABLEWIRECOUNT = wireCount.ToString(CultureInfo.InvariantCulture);
            if (!String.IsNullOrWhiteSpace(length))
                cable.Properties.FUNC_CABLELENGTH = length;
            if (functionText != null)
                cable.Properties.FUNC_TEXT = functionText;
            if (!String.IsNullOrWhiteSpace(articlePartNr))
            {
                cable.AddArticleReference(articlePartNr, String.IsNullOrWhiteSpace(articleVariant) ? "1" : articleVariant, 1);
                ShowPart(cable, new PointD(10.5, 2.0), 1.65);
            }

            foreach (var strand in ordered)
            {
                var point = (ConnectionDefinitionPoint)SymbolReference.Create(Variant(project, "CDPNG", 0), page);
                point.Location = new PointD(strand.X, topY + 6);
                point.Name = cable.Name;
                point.IsMainFunction = false;
                cores.Add(point, strand.Core);
                point.SwitchLocalPropertyPlacements(true);
                foreach (var property in point.PropertyPlacements.ToArray())
                    property.Remove();
            }
            return cable;
        }

        internal static Cable CreateCableDefinitionWithCrossing(Project project, Page page, string tag,
            PointD start, PointD end, bool main, out ConnectionDefinitionPoint crossing)
        {
            var midpoint = new PointD((start.X + end.X) / 2, (start.Y + end.Y) / 2);
            Func<ConnectionDefinitionPoint, bool> atMidpoint = point => point.IsValid && point.IsPlaced &&
                Math.Abs(point.Location.X - midpoint.X) < .001 && Math.Abs(point.Location.Y - midpoint.Y) < .001;
            var before = new HashSet<string>(page.Functions.OfType<ConnectionDefinitionPoint>()
                .Where(atMidpoint).Select(point => point.ObjectIdentifier.ToString()), StringComparer.Ordinal);
            var cable = new Cable();
            cable.Create(page, Variant(project, "CABDL", 0), start, end);
            cable.Name = tag;
            cable.IsMainFunction = main;
            crossing = page.Functions.OfType<ConnectionDefinitionPoint>().Where(atMidpoint)
                .SingleOrDefault(point => !before.Contains(point.ObjectIdentifier.ToString()));
            if (crossing != null)
            {
                crossing.Name = tag;
                crossing.IsMainFunction = false;
            }
            return cable;
        }

        private static SymbolVariant Variant(Project project, string symbol, int version)
        {
            return SymbolVariantCache.Get(project, "SPECIAL", symbol, version);
        }

        private static void AddStrand(Project project, Page page, string symbol, int version, double x, double y,
            string designation, bool upper)
        {
            var connector = (StrandConnector)SymbolReference.Create(Variant(project, symbol, version), page);
            connector.Location = new PointD(x, y);
            connector.Properties.STRANDCONNECTOR_DESIGNATION = designation;
            connector.SwitchLocalPropertyPlacements(true);
            foreach (var property in connector.PropertyPlacements)
            {
                property.IsDocked = false;
                property.Location = new PointD(0.7, upper ? 1.8 : -1.8);
                property.Height = 1.4;
                property.Justification = upper ? G.TextBase.JustificationType.BottomLeft : G.TextBase.JustificationType.TopLeft;
                property.IsVisible = true;
            }
        }

        /// <summary>Verifies the actual macro bounding box and compensates for a non-centered insertion origin.</summary>
        public static Function PlaceAlignedArticle(Function panel, Page page, string partNr, string variant,
            int macroVariant, PointD initialInsertion, PointD target, bool alignToLeft, double tolerance = 0.01)
        {
            return PlaceAlignedArticle(panel, page, partNr, variant, macroVariant, initialInsertion, target, alignToLeft,
                tolerance, null);
        }

        public static Function PlaceAlignedArticle(Function panel, Page page, string partNr, string variant,
            int macroVariant, PointD initialInsertion, PointD target, bool alignToLeft, double tolerance,
            MacroOriginOffsetCache cache, string macroSha256 = null)
        {
            if (tolerance < 0 || Double.IsNaN(tolerance))
                throw new ArgumentOutOfRangeException("tolerance");
            if (!panel.Page.Equals(page))
                throw new ArgumentException("The panel must belong to the supplied page.", "page");
            var existing = new HashSet<string>(page.AllFirstLevelPlacements.Select(placement => placement.ObjectIdentifier.ToString()));
            var service = new MountingPanelService();
            PointD shift;
            if (cache == null || !cache.TryGet(partNr, variant, macroVariant, alignToLeft, macroSha256, out shift))
                shift = new PointD(0, 0);
            var insertion = new PointD(initialInsertion.X + shift.X, initialInsertion.Y + shift.Y);
            Function function = null;
            try
            {
                service.CreateArticlePlacement(panel, partNr, variant, macroVariant, insertion, ref function);
                PointD offset = AlignmentOffset(function, target, alignToLeft);
                var measured = new PointD(shift.X + offset.X, shift.Y + offset.Y);
                if (Math.Abs(offset.X) > tolerance || Math.Abs(offset.Y) > tolerance)
                {
                    bool moved = TryMoveNewPlacements(page, existing, offset);
                    if (moved)
                        offset = AlignmentOffset(function, target, alignToLeft);
                    if (!moved || Math.Abs(offset.X) > tolerance || Math.Abs(offset.Y) > tolerance)
                    {
                        RemoveNewPlacements(page, existing);
                        function = null;
                        service.CreateArticlePlacement(panel, partNr, variant, macroVariant,
                            new PointD(initialInsertion.X + measured.X, initialInsertion.Y + measured.Y), ref function);
                        offset = AlignmentOffset(function, target, alignToLeft);
                        if (Math.Abs(offset.X) > tolerance || Math.Abs(offset.Y) > tolerance)
                            throw new InvalidOperationException("The actual article bounds fall outside the specified tolerance.");
                    }
                }
                if (cache != null)
                    cache.Set(partNr, variant, macroVariant, alignToLeft, macroSha256, measured);
            }
            catch
            {
                RemoveNewPlacements(page, existing);
                throw;
            }
            return function;
        }

        private static PointD AlignmentOffset(Function function, PointD target, bool alignToLeft)
        {
            if (function == null)
                throw new InvalidOperationException("The native module did not create an article placement.");
            PointD[] box = function.GetBoundingBox();
            if (box == null || box.Length < 2)
                throw new InvalidOperationException("The article placement has no readable bounds.");
            double x = alignToLeft ? Math.Min(box[0].X, box[1].X) : (box[0].X + box[1].X) / 2;
            return new PointD(target.X - x, target.Y - (box[0].Y + box[1].Y) / 2);
        }

        private static void RemoveNewPlacements(Page page, HashSet<string> existing)
        {
            foreach (var placement in page.AllFirstLevelPlacements.Where(item => !existing.Contains(item.ObjectIdentifier.ToString())).ToArray())
                placement.Remove();
        }

        private static bool TryMoveNewPlacements(Page page, HashSet<string> existing, PointD offset)
        {
            var placed = page.AllFirstLevelPlacements.Where(item => !existing.Contains(item.ObjectIdentifier.ToString())).ToArray();
            if (placed.Length == 0)
                return false;
            Group group = null;
            try
            {
                if (placed.Length == 1)
                {
                    var onlyGroup = placed[0] as Group;
                    if (onlyGroup != null)
                        onlyGroup.Move(offset);
                    else
                    {
                        var origin = placed[0].Location;
                        placed[0].Location = new PointD(origin.X + offset.X, origin.Y + offset.Y);
                    }
                }
                else
                {
                    group = new Group();
                    group.Create(placed);
                    group.Move(offset);
                    group.UnGroup(placed, true);
                }
                return true;
            }
            catch (BaseException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        /// <summary>Remove only caller-reviewed decoration from the imported macro, including nested groups.</summary>
        public static int CleanMacroMetadata(IEnumerable<Placement> placements, Predicate<G.TextBase> isMetadata,
            Predicate<G.Image> isUnusableImage = null)
        {
            int count = 0;
            foreach (var placement in placements.ToArray())
            {
                if (!placement.IsValid)
                    continue;
                var group = placement as Group;
                if (group != null)
                {
                    count += CleanMacroMetadata(group.SubPlacements, isMetadata, isUnusableImage);
                    continue;
                }
                var text = placement as G.TextBase;
                var image = placement as G.Image;
                bool remove = placement is MacroBox ||
                    (text != null && !(placement is G.PropertyPlacement) && isMetadata != null && isMetadata(text)) ||
                    (image != null && isUnusableImage != null && isUnusableImage(image));
                if (remove)
                {
                    placement.Remove();
                    count++;
                }
            }
            return count;
        }

        public static void NumberPanelRows(Function panel, IEnumerable<Function> articles, double rowToleranceMm)
        {
            if (rowToleranceMm < 0)
                throw new ArgumentOutOfRangeException("rowToleranceMm");
            var ordered = articles.Select(article =>
            {
                PointD[] bounds = article.GetBoundingBox();
                return new { Article = article, Left = Math.Min(bounds[0].X, bounds[1].X), CenterY = (bounds[0].Y + bounds[1].Y) / 2 };
            }).OrderByDescending(article => article.CenterY).ToList();
            new MountingPanelService().ReorganizeLegendNumbers(panel, 1, 1, MountingPanelService.NumberingDirection.Horizontal);
            int number = 1;
            while (ordered.Count != 0)
            {
                double top = ordered[0].CenterY;
                var row = ordered.TakeWhile(article => top - article.CenterY <= rowToleranceMm).ToArray();
                foreach (var article in row.OrderBy(item => item.Left))
                    article.Article.Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID = (number++).ToString(CultureInfo.InvariantCulture);
                ordered.RemoveRange(0, row.Length);
            }
        }

        /// <summary>Creates a native embedded legend from a supplied project form with four dynamic columns.</summary>
        public static void EmbedPanelLegend(Project project, Page page, Function panel, string formName, PointD position)
        {
            if (String.IsNullOrWhiteSpace(formName))
                throw new ArgumentException("Provide the project form with the four dynamic legend columns.", "formName");
            var block = new ReportBlock();
            block.Create(project);
            block.Type = DocumentTypeManager.DocumentType.PanelLayoutCaption;
            block.FormName = Path.GetFileNameWithoutExtension(formName);
            using (var reports = new Reports())
                reports.CreateEmbeddedReport(block, page, position, new StorableObject[] { panel });
        }

        public static void ExportClickablePdf(IEnumerable<Page> pages, string output, string requestedScheme = null)
        {
            const string schemeNode = "USER.PDFExportGUI.SCHEMAS";
            var settings = new Settings();
            string schemeName;
            using (var schemes = new SchemeSetting())
            {
                schemes.Init(schemeNode);
                string active = schemes.GetLastUsed();
                schemeName = String.IsNullOrWhiteSpace(requestedScheme) || requestedScheme == "auto" ? active : requestedScheme;
                if (String.Equals(schemeName, "InternalRefDefScheme", StringComparison.Ordinal))
                    schemeName = "";
                if (String.IsNullOrWhiteSpace(schemeName))
                    schemeName = "EPLAN_default_value";
                if (!schemes.CheckIfSchemeExists(schemeName))
                {
                    if (!String.IsNullOrWhiteSpace(requestedScheme) && requestedScheme != "auto")
                        throw new ArgumentException("The specified EPLAN PDF scheme does not exist: " + requestedScheme);
                    if (schemes.CheckIfSchemeExists("EPLAN_default_value"))
                        schemeName = "EPLAN_default_value";
                    else if (schemes.GetCount() > 0)
                    {
                        schemes.SetScheme(0);
                        schemeName = schemes.GetName();
                    }
                    else
                        throw new InvalidOperationException("EPLAN does not have an available PDF export scheme.");
                }
            }

            string data = schemeNode + "." + schemeName + ".Data.";
            var wanted = new Dictionary<string, bool>
            {
                { "SimplifiedJump", true }, { "GenerateDevicePages", false },
                { "LinkToEvaluationDescription", true }, { "LinkToFuncDescription", true }
            };
            var old = new Dictionary<string, bool>();
            var list = new ArrayList(pages.Where(page => page.IsValid).ToArray());
            if (list.Count == 0)
                throw new ArgumentException("Select at least one valid project page.", "pages");

            Exception exportFailure = null;
            try
            {
                foreach (var value in wanted)
                {
                    string key = data + value.Key;
                    if (!settings.ExistSetting(key))
                    {
                        if (value.Key == "SimplifiedJump")
                            throw new InvalidOperationException("The selected PDF scheme has no SimplifiedJump setting.");
                        continue;
                    }
                    old.Add(key, settings.GetBoolSetting(key, 0));
                    settings.SetBoolSetting(key, value.Value, 0);
                }
                new Export().PdfPages(list, schemeName, output, Export.DegreeOfColor.Color, false, "", false);
            }
            catch (Exception ex)
            {
                exportFailure = ex;
                throw;
            }
            finally
            {
                var restoreErrors = new List<Exception>();
                foreach (var value in old)
                {
                    try { settings.SetBoolSetting(value.Key, value.Value, 0); }
                    catch (Exception ex) { restoreErrors.Add(ex); }
                }
                if (restoreErrors.Count > 0)
                {
                    if (exportFailure != null)
                        restoreErrors.Insert(0, exportFailure);
                    throw new AggregateException("PDF settings restoration failed.", restoreErrors);
                }
            }
        }
    }
}
