using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Xml;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        private static readonly StringComparer ArticleIdentityComparer = StringComparer.OrdinalIgnoreCase;

        private sealed class ArticleMetadata
        {
            public string typeNumber { get; set; }
            public string orderNumber { get; set; }
            public double width { get; set; }
            public double height { get; set; }
            public double depth { get; set; }
            public string groupSymbolMacro { get; set; }

            public bool HasValues
            {
                get
                {
                    return !String.IsNullOrWhiteSpace(typeNumber) || !String.IsNullOrWhiteSpace(orderNumber) ||
                        !String.IsNullOrWhiteSpace(groupSymbolMacro) ||
                        width > 0 || height > 0 || depth > 0;
                }
            }
        }

        private sealed class ArticleChange
        {
            public string partNumber { get; set; }
            public string variant { get; set; }
            public bool created { get; set; }
            public ArticleMetadata values { get; set; }
        }

        private sealed class ProjectArticleSync
        {
            public readonly List<ArticleChange> changes = new List<ArticleChange>();
            public readonly List<string> unresolved = new List<string>();
        }

        /// <summary>Fill project-local part properties before creating article placements in a builder.</summary>
        /// <remarks>Call inside the builder's existing transaction on its authorized writable project.</remarks>
        public static void HydrateProjectArticles(Project project, string specificationPath = null,
            string catalogPath = null, string macroDirectory = null)
        {
            EnsureProjectArticles(project, ReadArticleInput(specificationPath), catalogPath, macroDirectory);
        }

        private static void CheckArticleReportPath(string output, Dictionary<string, string> options)
        {
            if (new[] { "eplan-working-copy.json", "seed-report.json" }.Contains(Path.GetFileName(output), ArticleIdentityComparer) ||
                new[] { Option(options, "--spec"), ResolveArticleCatalog(Option(options, "--catalog")) }.Any(path =>
                    path != null && ArticleIdentityComparer.Equals(Path.GetFullPath(path), output)))
                throw new ArgumentException("Supply a report path separate from all article inputs and working-copy receipts.");
        }

        private static int SyncArticles(ProjectManager manager, string input, string output,
            Dictionary<string, string> options, string version)
        {
            var specification = ReadArticleInput(Option(options, "--spec"));
            var project = OpenWritableProject(manager, input);
            string projectName = project.ProjectName;
            ProjectArticleSync synced;
            try
            {
                using (var transaction = new TransactionManager().CreateTransaction())
                {
                    synced = EnsureProjectArticles(project, specification, Option(options, "--catalog"),
                        Option(options, "--macro-dir"));
                    transaction.Commit();
                }
            }
            finally { project.Close(); }

            var reopened = manager.OpenProject(input, ProjectManager.OpenMode.ReadOnly, false);
            if (reopened == null || !reopened.IsValid)
                throw new InvalidOperationException("EPLAN could not reopen the synchronized project.");
            var errors = new List<string>();
            try
            {
                if (!reopened.IsReadOnly)
                    throw new InvalidOperationException("The synchronized project did not reopen read-only.");
                var articles = ProjectArticleIndex(reopened);
                foreach (var change in synced.changes)
                {
                    Article article;
                    if (!articles.TryGetValue(ArticleIdentity(change.partNumber, change.variant), out article) ||
                        !ArticleMetadataMatches(ReadArticleMetadata(article), change.values))
                        errors.Add(change.partNumber + " / " + change.variant);
                }
            }
            finally { reopened.Close(); }
            bool passed = errors.Count == 0;
            WriteProjectReport(output, "sync-articles", version, projectName, true, new
            {
                passed, synced.changes, synced.unresolved, readbackErrors = errors
            });
            return passed ? 0 : 2;
        }

        private static ProjectArticleSync EnsureProjectArticles(Project project, IDictionary<string, object> specification,
            string catalogPath, string macroDirectory)
        {
            if (project == null || !project.IsValid || project.IsReadOnly)
                throw new InvalidOperationException("Open the authorized working project for exclusive writing.");

            if (macroDirectory != null)
            {
                macroDirectory = Path.GetFullPath(macroDirectory);
                if (!Directory.Exists(macroDirectory))
                    throw new DirectoryNotFoundException("The article macro directory is unavailable: " + macroDirectory);
            }
            var catalog = ArticleRows(ReadArticleInput(ResolveArticleCatalog(catalogPath)), "parts")
                .Where(row => Object.Equals(MarkerValue(row, "exact"), true)).ToArray();
            var devices = ArticleRows(specification, "devices").ToArray();
            var devicesById = devices.Where(row => ArticleText(row, "id") != null)
                .ToDictionary(row => ArticleText(row, "id"), StringComparer.Ordinal);
            var placements = new[] { "panelPages", "doorPages" }.SelectMany(section => ArticleRows(specification, section))
                .SelectMany(page => ArticleRows(page, "placements"))
                .Where(row => devicesById.ContainsKey(ArticleText(row, "deviceId") ?? "")).ToArray();

            // A placement can supply a verified panel macro even when its device row only supplies the part number.
            var placementHints = placements.Select(row =>
            {
                var hint = new Dictionary<string, object>(devicesById[ArticleText(row, "deviceId")]);
                string path = ArticleText(row, "panelMacroPath", "macroPath");
                if (path != null) hint["panelMacroPath"] = path;
                return hint;
            });
            var hints = placementHints.Concat(devices).Where(row => ArticlePartNumber(row) != null)
                .ToLookup(row => ArticleIdentity(ArticlePartNumber(row), ArticleVariantNumber(row)), ArticleIdentityComparer);
            var used = devices.Where(row => ArticlePartNumber(row) != null)
                .Select(row => Tuple.Create(ArticlePartNumber(row), ArticleVariantNumber(row)))
                .Concat(new DMObjectsFinder(project).GetArticleReferences(null).Select(reference =>
                    Tuple.Create(reference.PartNr, String.IsNullOrWhiteSpace(reference.VariantNr) ? "1" : reference.VariantNr)))
                .GroupBy(pair => ArticleIdentity(pair.Item1, pair.Item2), ArticleIdentityComparer);
            var existing = ProjectArticleIndex(project);
            var result = new ProjectArticleSync();
            var projectOptions = specification == null ? null : MarkerValue(specification, "project") as IDictionary<string, object>;
            bool usePlannedMacros = projectOptions != null && Object.Equals(MarkerValue(projectOptions, "usePlannedPanelMacros"), true);
            var planned = used.Select(group =>
            {
                string number = group.First().Item1, variant = group.First().Item2;
                var candidates = PlanArticleMetadata(number, variant, hints[group.Key].ToArray(),
                    MatchCatalogArticle(catalog, number, variant), macroDirectory);
                return new { group.Key, number, variant, candidates, created = !existing.ContainsKey(group.Key) };
            }).ToArray();

            // Loading one master can add sibling variants. Create all requested project-local handles first.
            // EPLAN 2027 can expose deleted internal handles through Project.Articles until the import transaction commits.
            foreach (var item in planned.Where(p => p.created && p.candidates.HasValues))
            {
                var article = new Article();
                article.Create(project, item.number, item.variant);
                existing.Add(item.Key, article);
            }
            var loadedMasters = new HashSet<string>(ArticleIdentityComparer);
            foreach (var item in planned.Where(p => p.created && p.candidates.HasValues))
                if (!(usePlannedMacros && item.candidates.groupSymbolMacro != null) &&
                    !loadedMasters.Contains(item.number) && existing[item.Key].LoadFromMasterdata())
                    loadedMasters.Add(item.number);

            var requiredVariantsByPart = new Dictionary<string, HashSet<int>>(ArticleIdentityComparer);
            foreach (var row in placements)
            {
                var device = devicesById[ArticleText(row, "deviceId")];
                string partNumber = ArticlePartNumber(device);
                if (partNumber == null) continue;
                string key = ArticleIdentity(partNumber, ArticleVariantNumber(device));
                HashSet<int> set;
                if (!requiredVariantsByPart.TryGetValue(key, out set))
                    requiredVariantsByPart.Add(key, set = new HashSet<int>());
                int mv = 0;
                object rawMv = MarkerValue(row, "macroVariant");
                if (rawMv != null) Int32.TryParse(Convert.ToString(rawMv, CultureInfo.InvariantCulture), out mv);
                set.Add(mv);
            }

            foreach (var item in planned)
            {
                Article article;
                if (!existing.TryGetValue(item.Key, out article))
                {
                    result.unresolved.Add(item.number + " / " + item.variant);
                    continue;
                }
                var original = ReadArticleMetadata(article);
                var delta = MissingArticleMetadata(original, item.candidates);
                HashSet<int> neededVariants;
                bool needsRt6 = requiredVariantsByPart.TryGetValue(item.Key, out neededVariants) && neededVariants.Count > 0;
                bool originalHasValidRt6 = false;
                string[] origMacros = { original.groupSymbolMacro, ArticleString(article.Properties.ARTICLE_MACRO) };
                foreach (string origMacro in origMacros)
                {
                    if (String.IsNullOrWhiteSpace(origMacro)) continue;
                    string resolvedOrig = PathMap.SubstitutePath(origMacro);
                    if (!Path.IsPathRooted(resolvedOrig))
                        resolvedOrig = Path.Combine(PathMap.SubstitutePath("$(MD_MACROS)"), resolvedOrig);
                    bool ok = needsRt6
                        ? neededVariants.All(v => HasMacroVariant(resolvedOrig, "6", v))
                        : IsRt6ArticleMacro(resolvedOrig);
                    if (ok) { originalHasValidRt6 = true; break; }
                }
                bool fallbackToPlannedMacro = !originalHasValidRt6 && item.candidates.groupSymbolMacro != null &&
                    (usePlannedMacros || needsRt6);
                if ((usePlannedMacros || fallbackToPlannedMacro) && item.candidates.groupSymbolMacro != null)
                {
                    if (Math.Abs(original.width - item.candidates.width) > .001) delta.width = item.candidates.width;
                    if (Math.Abs(original.height - item.candidates.height) > .001) delta.height = item.candidates.height;
                    if (Math.Abs(original.depth - item.candidates.depth) > .001) delta.depth = item.candidates.depth;
                    if (!ArticleIdentityComparer.Equals(original.groupSymbolMacro, item.candidates.groupSymbolMacro))
                        delta.groupSymbolMacro = item.candidates.groupSymbolMacro;
                }
                WriteArticleMetadata(article, delta);
                if (item.created || delta.HasValues)
                    result.changes.Add(new ArticleChange { partNumber = item.number, variant = item.variant,
                        created = item.created, values = item.created ? ReadArticleMetadata(article) : delta });
                if ((String.IsNullOrWhiteSpace(original.typeNumber) && delta.typeNumber == null) ||
                    (String.IsNullOrWhiteSpace(original.orderNumber) && delta.orderNumber == null))
                    result.unresolved.Add(item.number + " / " + item.variant);
            }

            foreach (var row in devices)
            {
                Article article;
                string partNumber = ArticlePartNumber(row);
                if (partNumber != null && existing.TryGetValue(ArticleIdentity(partNumber, ArticleVariantNumber(row)), out article))
                    AddArticleDimensions(row, ReadArticleMetadata(article));
            }
            foreach (var row in placements)
            {
                var device = devicesById[ArticleText(row, "deviceId")];
                if (Object.Equals(MarkerValue(row, "macroFromArticle"), false) ||
                    ArticleText(row, "panelMacroPath") != null || ArticleText(device, "panelMacroPath") != null)
                    continue;
                Article article;
                string partNumber = ArticlePartNumber(device);
                if (partNumber == null || !existing.TryGetValue(ArticleIdentity(partNumber, ArticleVariantNumber(device)), out article))
                    continue;
                string[] artMacros = {
                    ArticleString(article.Properties.ARTICLE_GROUPSYMBOLMACRO),
                    ArticleString(article.Properties.ARTICLE_MACRO)
                };
                int wantedMv = 0;
                object rawMv = MarkerValue(row, "macroVariant");
                if (rawMv != null) Int32.TryParse(Convert.ToString(rawMv, CultureInfo.InvariantCulture), out wantedMv);
                foreach (string rawMac in artMacros)
                {
                    if (String.IsNullOrWhiteSpace(rawMac)) continue;
                    string macro = PathMap.SubstitutePath(rawMac);
                    if (!Path.IsPathRooted(macro)) macro = Path.Combine(PathMap.SubstitutePath("$(MD_MACROS)"), macro);
                    if (HasMacroVariant(macro, "6", wantedMv) &&
                        !IsRt6ArticleMacro(ArticleText(row, "macroPath") ?? ArticleText(device, "macroPath")))
                    {
                        row["panelMacroPath"] = macro;
                        break;
                    }
                }
            }
            return result;
        }

        private static IDictionary<string, object> ReadArticleInput(string path)
        {
            if (path == null) return null;
            path = Path.GetFullPath(path);
            var serializer = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue, RecursionLimit = 192 };
            var data = serializer.DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as IDictionary<string, object>;
            if (data == null)
                throw new InvalidDataException("Expected an article input JSON object in " + path);
            NormalizeMacroPaths(data, Path.GetDirectoryName(path));
            return data;
        }

        private static string ResolveArticleCatalog(string path)
        {
            if (path != null) return Path.GetFullPath(path);
            foreach (string start in new[] { AppDomain.CurrentDomain.BaseDirectory, Directory.GetCurrentDirectory() })
                for (var root = new DirectoryInfo(start); root != null; root = root.Parent)
                {
                    string file = Path.Combine(root.FullName, "catalog", "verified-parts.json");
                    if (File.Exists(file)) return file;
                }
            return null;
        }

        private static IEnumerable<IDictionary<string, object>> ArticleRows(IDictionary<string, object> data, string key)
        {
            object value;
            if (data == null || !data.TryGetValue(key, out value) || value == null)
                yield break;
            var rows = value as IList;
            if (rows == null) throw new InvalidDataException(key + " must be an array of objects.");
            foreach (object item in rows)
            {
                var row = item as IDictionary<string, object>;
                if (row == null) throw new InvalidDataException(key + " must contain objects.");
                yield return row;
            }
        }

        private static string ArticleText(IDictionary<string, object> row, params string[] keys)
        {
            if (row == null) return null;
            foreach (string key in keys)
            {
                object value = MarkerValue(row, key);
                string text = value is int || value is long ? Convert.ToString(value, CultureInfo.InvariantCulture) : value as string;
                if (!String.IsNullOrWhiteSpace(text)) return text.Trim();
            }
            return null;
        }

        private static string ArticlePartNumber(IDictionary<string, object> row)
        {
            return ArticleText(row, "partNumber", "partNr", "model");
        }

        private static string ArticleVariantNumber(IDictionary<string, object> row)
        {
            return ArticleText(row, "articleVariant", "variant", "variantNr") ?? "1";
        }

        private static string ArticleIdentity(string number, string variant)
        {
            return number + "\0" + variant;
        }

        private static Dictionary<string, Article> ProjectArticleIndex(Project project)
        {
            return project.Articles.ToDictionary(item => ArticleIdentity(item.PartNr, item.VariantNr), ArticleIdentityComparer);
        }

        private static IDictionary<string, object> MatchCatalogArticle(IEnumerable<IDictionary<string, object>> catalog,
            string number, string variant)
        {
            var matches = catalog.Where(row =>
            {
                string order = ArticleText(row, "orderNumber", "orderNr");
                string brand = ArticleText(row, "brand");
                string declaredVariant = ArticleText(row, "articleVariant", "variant", "variantNr");
                return (declaredVariant == null || ArticleIdentityComparer.Equals(declaredVariant, variant)) &&
                    (ArticleIdentityComparer.Equals(ArticlePartNumber(row), number) ||
                     (brand != null && order != null && ArticleIdentityComparer.Equals(brand + "." + order, number)) ||
                     ArticleIdentityComparer.Equals(order, number));
            }).ToArray();
            var exactVariant = matches.Where(row =>
                ArticleIdentityComparer.Equals(ArticleText(row, "articleVariant", "variant", "variantNr"), variant)).ToArray();
            return exactVariant.Length == 1 ? exactVariant[0] : matches.Length == 1 ? matches[0] : null;
        }

        private static ArticleMetadata PlanArticleMetadata(string number, string variant,
            IDictionary<string, object>[] hints, IDictionary<string, object> catalog, string macroDirectory)
        {
            var sources = hints.Concat(new[] { catalog }).Where(row => row != null).ToArray();
            string order = sources.Select(row => ArticleText(row, "orderNumber", "orderNr")).FirstOrDefault(text => text != null);
            string type = sources.Select(row => ArticleText(row, "typeNumber", "typeNr")).FirstOrDefault(text => text != null);
            var dimensions = sources.Select(row => MarkerValue(row, "dimensionsMm") as IDictionary<string, object>).ToArray();
            var macros = sources.SelectMany(row => new[]
                { ArticleText(row, "panelMacroPath"), ArticleText(row, "macroPath") });
            if (macroDirectory != null)
            {
                string suffix = variant == "1" ? "" : "-" + variant;
                macros = macros.Concat(new[] { number, order }.Where(name => name != null)
                    .Select(name => name + suffix + ".ema").Where(name => name == Path.GetFileName(name) &&
                        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                    .Select(name => Path.Combine(macroDirectory, name)));
            }
            return new ArticleMetadata
            {
                typeNumber = type ?? order, orderNumber = order,
                width = dimensions.Select(row => ArticleDimension(row, "width")).FirstOrDefault(value => value > 0),
                height = dimensions.Select(row => ArticleDimension(row, "height")).FirstOrDefault(value => value > 0),
                depth = dimensions.Select(row => ArticleDimension(row, "depth")).FirstOrDefault(value => value > 0),
                groupSymbolMacro = macros.Where(path => path != null).Distinct(ArticleIdentityComparer).FirstOrDefault(IsRt6ArticleMacro)
            };
        }

        private static double ArticleDimension(IDictionary<string, object> row, string key)
        {
            object value;
            double dimension;
            return row != null && row.TryGetValue(key, out value) &&
                Double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out dimension) && dimension > 0 && !Double.IsInfinity(dimension)
                ? dimension : 0;
        }

        private static bool IsRt6ArticleMacro(string path)
        {
            return HasMacroVariant(path, "6", null);
        }

        internal static bool HasMacroVariant(string path, string funcType, int? requiredVariant)
        {
            if (String.IsNullOrWhiteSpace(path) ||
                !String.Equals(Path.GetExtension(path), ".ema", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                return false;
            try
            {
                string wantedVar = requiredVariant.HasValue ? requiredVariant.Value.ToString(CultureInfo.InvariantCulture) : null;
                using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                {
                    if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "EplanPxfRoot" ||
                        (reader.GetAttribute("Type") ?? "WindowMacro") != "WindowMacro")
                        return false;
                    while (reader.Read())
                        if (reader.Depth == 1 && reader.NodeType == XmlNodeType.Element && reader.LocalName == "MacroVariant" &&
                            reader.GetAttribute("MacroFuncType") == funcType &&
                            (wantedVar == null || reader.GetAttribute("VariantId") == wantedVar))
                            return true;
                }
                return false;
            }
            catch (XmlException) { return false; }
        }

        private static void AddArticleDimensions(IDictionary<string, object> device, ArticleMetadata metadata)
        {
            var dimensions = MarkerValue(device, "dimensionsMm") as IDictionary<string, object>;
            if (dimensions == null && !(metadata.width > 0 || metadata.height > 0 || metadata.depth > 0))
                return;
            if (dimensions == null)
                device["dimensionsMm"] = dimensions = new Dictionary<string, object>();
            if (ArticleDimension(dimensions, "width") == 0 && metadata.width > 0) dimensions["width"] = metadata.width;
            if (ArticleDimension(dimensions, "height") == 0 && metadata.height > 0) dimensions["height"] = metadata.height;
            if (ArticleDimension(dimensions, "depth") == 0 && metadata.depth > 0) dimensions["depth"] = metadata.depth;
        }

        private static ArticleMetadata ReadArticleMetadata(Article article)
        {
            var properties = article.Properties;
            return new ArticleMetadata
            {
                typeNumber = ArticleString(properties.ARTICLE_TYPENR),
                orderNumber = ArticleString(properties.ARTICLE_ORDERNR),
                width = ArticleNumber(properties.ARTICLE_WIDTH),
                height = ArticleNumber(properties.ARTICLE_HEIGHT),
                depth = ArticleNumber(properties.ARTICLE_DEPTH),
                groupSymbolMacro = ArticleString(properties.ARTICLE_GROUPSYMBOLMACRO)
            };
        }

        private static string ArticleString(PropertyValue value)
        {
            return value.IsEmpty ? null : (string)value;
        }

        private static double ArticleNumber(PropertyValue value)
        {
            return value.IsEmpty ? 0 : (double)value;
        }

        private static ArticleMetadata MissingArticleMetadata(ArticleMetadata existing, ArticleMetadata candidates)
        {
            return new ArticleMetadata
            {
                typeNumber = String.IsNullOrWhiteSpace(existing.typeNumber) ? candidates.typeNumber : null,
                orderNumber = String.IsNullOrWhiteSpace(existing.orderNumber) ? candidates.orderNumber : null,
                width = existing.width > 0 ? 0 : candidates.width,
                height = existing.height > 0 ? 0 : candidates.height,
                depth = existing.depth > 0 ? 0 : candidates.depth,
                groupSymbolMacro = String.IsNullOrWhiteSpace(existing.groupSymbolMacro) ? candidates.groupSymbolMacro : null
            };
        }

        private static bool ArticleMetadataMatches(ArticleMetadata actual, ArticleMetadata expected)
        {
            return (String.IsNullOrWhiteSpace(expected.typeNumber) || actual.typeNumber == expected.typeNumber) &&
                (String.IsNullOrWhiteSpace(expected.orderNumber) || actual.orderNumber == expected.orderNumber) &&
                (expected.width <= 0 || Math.Abs(actual.width - expected.width) < 0.0001) &&
                (expected.height <= 0 || Math.Abs(actual.height - expected.height) < 0.0001) &&
                (expected.depth <= 0 || Math.Abs(actual.depth - expected.depth) < 0.0001) &&
                (String.IsNullOrWhiteSpace(expected.groupSymbolMacro) ||
                    ArticleIdentityComparer.Equals(actual.groupSymbolMacro, expected.groupSymbolMacro));
        }

        private static void WriteArticleMetadata(Article article, ArticleMetadata values)
        {
            var properties = article.Properties;
            if (values.typeNumber != null) properties.ARTICLE_TYPENR = values.typeNumber;
            if (values.orderNumber != null) properties.ARTICLE_ORDERNR = values.orderNumber;
            if (values.width > 0) properties.ARTICLE_WIDTH = values.width;
            if (values.height > 0) properties.ARTICLE_HEIGHT = values.height;
            if (values.depth > 0) properties.ARTICLE_DEPTH = values.depth;
            if (values.groupSymbolMacro != null) properties.ARTICLE_GROUPSYMBOLMACRO = values.groupSymbolMacro;
        }
    }
}
