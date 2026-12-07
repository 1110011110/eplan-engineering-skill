using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Xml;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.MasterData;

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
            public string primaryMacro { get; set; }

            public bool HasValues
            {
                get
                {
                    return !String.IsNullOrWhiteSpace(typeNumber) || !String.IsNullOrWhiteSpace(orderNumber) ||
                        !String.IsNullOrWhiteSpace(groupSymbolMacro) || !String.IsNullOrWhiteSpace(primaryMacro) ||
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

        // Generate() can hydrate several panels individually on the same exclusively writable project.
        // Keep the complete variant contract and library lookups only for that live project handle.
        private sealed class PanelArticleState
        {
            public readonly Dictionary<string, Article> handles = new Dictionary<string, Article>(ArticleIdentityComparer);
            public bool projectArticlesPoisoned;
            public readonly Dictionary<string, int[]> variants = new Dictionary<string, int[]>(ArticleIdentityComparer);
            public readonly Dictionary<string, string> planned = new Dictionary<string, string>(ArticleIdentityComparer);
            public readonly Dictionary<string, string[]> library = new Dictionary<string, string[]>(ArticleIdentityComparer);
            public readonly Dictionary<string, ArticleMetadata> librarySizes = new Dictionary<string, ArticleMetadata>(ArticleIdentityComparer);
        }

        private static readonly Dictionary<string, PanelArticleState> PanelArticles =
            new Dictionary<string, PanelArticleState>(StringComparer.OrdinalIgnoreCase);

        private static string ProjectStateKey(Project project)
        {
            if (project == null || !project.IsValid) return null;
            string full = project.ProjectFullName;
            if (String.IsNullOrWhiteSpace(full)) return null;
            try { return Path.GetFullPath(full); }
            catch (ArgumentException) { return full; }
        }

        private static PanelArticleState GetPanelArticleState(Project project)
        {
            string key = ProjectStateKey(project);
            if (key == null) return new PanelArticleState();
            PanelArticleState state;
            if (!PanelArticles.TryGetValue(key, out state))
            {
                state = new PanelArticleState();
                PanelArticles[key] = state;
            }
            return state;
        }

        internal static void ClearProjectArticleState(Project project)
        {
            EplanApiToolkit.BeginPanelPlacement();
            string key = ProjectStateKey(project);
            if (key != null) PanelArticles.Remove(key);
        }

        static partial void ClearBuilderArticleState(Project project)
        {
            ClearProjectArticleState(project);
        }

        internal static bool TryGetPlannedPanelMacro(Project project, string number, string variant, out string path)
        {
            string key = ProjectStateKey(project);
            PanelArticleState state;
            path = null;
            return key != null && PanelArticles.TryGetValue(key, out state) &&
                state.planned.TryGetValue(ArticleIdentity(number, String.IsNullOrWhiteSpace(variant) ? "1" : variant), out path);
        }

        internal static void FlushBuilderTransaction(Project project)
        {
            if (!RestartBuilderTransaction()) return;
            if (project != null && project.IsValid)
                GetPanelArticleState(project).projectArticlesPoisoned = false;
        }

        /// <summary>Fill project-local part properties before creating article placements in a builder.</summary>
        /// <remarks>Call inside the builder's existing transaction on its authorized writable project.</remarks>
        public static void HydrateProjectArticles(Project project, string specificationPath = null,
            string catalogPath = null, string macroDirectory = null)
        {
            EnsureProjectArticles(project, ReadArticleInput(specificationPath), catalogPath, macroDirectory);
            FlushBuilderTransaction(project);
        }

        /// <summary>Return cached/live project-local articles without throwing if LoadFromMasterdata invalidated Project.Articles in this transaction.</summary>
        internal static Article[] SafeProjectArticles(Project project)
        {
            if (project == null || !project.IsValid)
                return new Article[0];
            return ProjectArticleIndex(project).Values.ToArray();
        }

        /// <summary>Return or create a live project-local article handle without re-enumerating Project.Articles after LoadFromMasterdata.</summary>
        public static Article GetOrCreateProjectArticle(Project project, string partNumber, string variant = "1")
        {
            if (project == null || !project.IsValid)
                throw new ArgumentNullException("project");
            if (String.IsNullOrWhiteSpace(partNumber))
                throw new ArgumentException("Part number is required.", "partNumber");
            string normalizedVariant = String.IsNullOrWhiteSpace(variant) ? "1" : variant;
            string key = ArticleIdentity(partNumber, normalizedVariant);
            var existing = ProjectArticleIndex(project);
            Article article;
            if (existing.TryGetValue(key, out article) && article != null && article.IsValid)
                return article;
            article = new Article();
            article.Create(project, partNumber, normalizedVariant);
            GetPanelArticleState(project).handles[key] = article;
            return article;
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
            finally
            {
                try { ClearProjectArticleState(project); }
                finally { project.Close(); }
            }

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
            finally
            {
                try { ClearProjectArticleState(reopened); }
                finally { reopened.Close(); }
            }
            bool passed = errors.Count == 0;
            WriteProjectReport(output, "sync-articles", version, projectName, true, new
            {
                passed, synced.changes, synced.unresolved, readbackErrors = errors
            });
            return passed ? 0 : 2;
        }

        internal static void PreparePanelArticles(Project project, IDictionary<string, object> page,
            IEnumerable<IDictionary<string, object>> devices, bool preferPlanned)
        {
            EplanApiToolkit.BeginPanelPlacement();
            var ids = new HashSet<string>(ArticleRows(page, "placements").Select(row => ArticleText(row, "deviceId")),
                StringComparer.Ordinal);
            if (ids.Count == 0) return;
            var specification = new Dictionary<string, object> {
                { "panelPages", new[] { page } },
                { "devices", devices.Where(row => ids.Contains(ArticleText(row, "id"))).ToArray() },
                { "project", new Dictionary<string, object> { { "usePlannedPanelMacros", preferPlanned } } }
            };
            EnsureProjectArticles(project, specification, null, null, true);
        }

        private static ProjectArticleSync EnsureProjectArticles(Project project, IDictionary<string, object> specification,
            string catalogPath, string macroDirectory, bool panelOnly = false)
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
            var placementsByArticle = placements.ToLookup(row => {
                var device = devicesById[ArticleText(row, "deviceId")];
                return ArticleIdentity(ArticlePartNumber(device), ArticleVariantNumber(device));
            }, ArticleIdentityComparer);

            // A placement can supply a verified panel macro even when its device row only supplies the part number.
            var placementHints = placements.Select(row =>
            {
                var hint = new Dictionary<string, object>(devicesById[ArticleText(row, "deviceId")]);
                var dimensions = MarkerValue(hint, "dimensionsMm") as IDictionary<string, object>;
                var size = dimensions == null ? new Dictionary<string, object>() : new Dictionary<string, object>(dimensions);
                foreach (string axis in new[] { "width", "height", "depth" })
                    if (ArticleDimension(row, axis + "Mm") > 0) size[axis] = row[axis + "Mm"];
                hint["dimensionsMm"] = size;
                foreach (string key in new[] { "panelMacroPath", "macroPath", "outlineProfile" })
                    if (MarkerValue(row, key) != null) hint[key] = row[key];
                return hint;
            });
            var hints = placementHints.Concat(devices).Where(row => ArticlePartNumber(row) != null)
                .ToLookup(row => ArticleIdentity(ArticlePartNumber(row), ArticleVariantNumber(row)), ArticleIdentityComparer);
            var used = devices.Where(row => ArticlePartNumber(row) != null)
                .Select(row => Tuple.Create(ArticlePartNumber(row), ArticleVariantNumber(row)))
                .Concat(panelOnly ? Enumerable.Empty<Tuple<string, string>>() :
                    new DMObjectsFinder(project).GetArticleReferences(null).Select(reference =>
                    Tuple.Create(reference.PartNr, String.IsNullOrWhiteSpace(reference.VariantNr) ? "1" : reference.VariantNr)))
                .GroupBy(pair => ArticleIdentity(pair.Item1, pair.Item2), ArticleIdentityComparer);
            var existing = ProjectArticleIndex(project);
            var result = new ProjectArticleSync();
            var state = GetPanelArticleState(project);
            var projectOptions = specification == null ? null : MarkerValue(specification, "project") as IDictionary<string, object>;
            bool usePlannedMacros = projectOptions != null && Object.Equals(MarkerValue(projectOptions, "usePlannedPanelMacros"), true);
            var planned = used.Select(group =>
            {
                string number = group.First().Item1, variant = group.First().Item2;
                var sources = hints[group.Key].ToArray();
                var exact = MatchCatalogArticle(catalog, number, variant);
                var candidates = PlanArticleMetadata(number, variant, sources, exact, macroDirectory);
                var rows = placementsByArticle[group.Key].ToArray();
                int[] prior;
                var variants = rows.Select(PanelVariant).Concat(rows.Length != 0 && panelOnly &&
                    state.variants.TryGetValue(group.Key, out prior) ? prior : new int[0]).Distinct().OrderBy(v => v).ToArray();
                var allSources = sources.Concat(new[] { exact }).Where(row => row != null).ToArray();
                var macroPaths = allSources.SelectMany(row => new[] { ArticleText(row, "panelMacroPath"), ArticleText(row, "macroPath") })
                    .Concat(new[] { candidates.groupSymbolMacro }).Where(path => path != null)
                    .Concat(macroDirectory == null ? Enumerable.Empty<string>() :
                        new[] { number, candidates.orderNumber }.Where(name => name != null)
                            .Select(name => name + (variant == "1" ? "" : "-" + variant) + ".ema")
                            .Where(name => name == Path.GetFileName(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                            .Select(name => Path.Combine(macroDirectory, name)))
                    .Select(ResolveArticleMacro).Distinct(ArticleIdentityComparer).ToArray();
                return new { group.Key, number, variant, candidates, allSources, rows, variants, macroPaths,
                    created = !existing.ContainsKey(group.Key), hydrate = rows.Length != 0 || candidates.HasValues };
            }).ToArray();

            // Loading one master can add sibling variants. Create all requested project-local handles first.
            // EPLAN 2027 can expose deleted internal handles through Project.Articles until the import transaction commits.
            foreach (var item in planned.Where(p => p.created && p.hydrate))
            {
                var article = new Article();
                article.Create(project, item.number, item.variant);
                existing.Add(item.Key, article);
                state.handles[item.Key] = article;
            }
            var loadedMasters = new HashSet<string>(ArticleIdentityComparer);
            string imageRoot = PathMap.SubstitutePath("$(MD_IMG)");
            foreach (var item in planned.Where(p => p.created && p.hydrate))
            {
                if (loadedMasters.Contains(item.number) ||
                    (usePlannedMacros && item.variants.Length == 0 && item.candidates.groupSymbolMacro != null)) continue;
                try
                {
                    if (existing[item.Key].LoadFromMasterdata())
                    {
                        loadedMasters.Add(item.number);
                        state.projectArticlesPoisoned = true;
                    }
                }
                catch (BaseException) { if (item.variants.Length == 0) throw; }
                catch (ApplicationException) { if (item.variants.Length == 0) throw; }
                catch (IOException) { if (item.variants.Length == 0) throw; }
                catch (UnauthorizedAccessException) { if (item.variants.Length == 0) throw; }
            }
            ReadInstalledPanelMacros(state, planned.Where(p => !p.created && p.variants.Length != 0 &&
                !state.library.ContainsKey(p.Key)).Select(p => Tuple.Create(p.number, p.variant)).ToArray());

            foreach (var item in planned)
            {
                Article article;
                if (!existing.TryGetValue(item.Key, out article))
                {
                    result.unresolved.Add(item.number + " / " + item.variant);
                    continue;
                }
                var original = ReadArticleMetadata(article);
                ArticleMetadata librarySize;
                if (state.librarySizes.TryGetValue(item.Key, out librarySize))
                {
                    if (item.candidates.width <= 0 && original.width <= 0) item.candidates.width = librarySize.width;
                    if (item.candidates.height <= 0 && original.height <= 0) item.candidates.height = librarySize.height;
                    if (item.candidates.depth <= 0 && original.depth <= 0) item.candidates.depth = librarySize.depth;
                }
                var delta = MissingArticleMetadata(original, item.candidates);
                if (item.variants.Length != 0)
                {
                    string primary = ArticleString(article.Properties.ARTICLE_MACRO);
                    if (item.created && loadedMasters.Contains(item.number))
                        state.library[item.Key] = new[] { original.groupSymbolMacro, primary };
                    string[] installed;
                    var master = (state.library.TryGetValue(item.Key, out installed) ? installed : new string[0])
                        .Concat(new[] { original.groupSymbolMacro, primary }).Where(path => path != null)
                        .Select(ResolveArticleMacro).Where(path => !IsGeneratedPanelMacro(path));
                    var sizes = new Dictionary<int, PointD>();
                    Func<string, bool> healthy = path => HealthyPanelMacro(path, item.variants, PathMap.SubstitutePath, imageRoot) &&
                        TryReadPanelSizes(project, path, item.variants, sizes);
                    string previous = ResolveArticleMacro(original.groupSymbolMacro);
                    var plannedPaths = item.macroPaths.Where(path => !IsGeneratedPanelMacro(path));
                    string priorPlan;
                    if (panelOnly && usePlannedMacros && state.planned.TryGetValue(item.Key, out priorPlan))
                        plannedPaths = plannedPaths.Concat(new[] { priorPlan });
                    var plannedSources = plannedPaths.Distinct(ArticleIdentityComparer).ToArray();
                    MacroGeometry geometry = null;
                    string chosen = SelectPanelMacro(master, plannedSources, usePlannedMacros, healthy, () => {
                            geometry = PanelFallbackGeometry(item.allSources, original, item.candidates);
                            // A low-level placement may have no profile to repeat an earlier, more specific outline.
                            if (panelOnly && geometry.Category == "generic" && IsGeneratedPanelMacro(previous) &&
                                ArticleIdentityComparer.Equals(Path.GetDirectoryName(previous), PanelMacroFolder(project)) &&
                                healthy(previous) && sizes.Values.All(size => Math.Abs(size.X - geometry.Width) <= .01 &&
                                    Math.Abs(size.Y - geometry.Height) <= .01)) return previous;
                            return CreatePanelFallback(project, geometry, item.variants);
                        });
                    bool generated = geometry != null;
                    bool fromPlan = !generated && plannedSources.Contains(chosen, ArticleIdentityComparer);
                    string approvedSource = fromPlan && usePlannedMacros ? chosen : null;
                    if (generated || (fromPlan && usePlannedMacros))
                    {
                        double width = generated ? geometry.Width : item.candidates.width;
                        double height = generated ? geometry.Height : item.candidates.height;
                        if (width > 0) delta.width = Math.Abs(original.width - width) > .001 ? width : 0;
                        if (height > 0) delta.height = Math.Abs(original.height - height) > .001 ? height : 0;
                        if (item.candidates.depth > 0 && Math.Abs(original.depth - item.candidates.depth) > .001)
                            delta.depth = item.candidates.depth;
                    }
                    if (!generated && original.width <= 0 && delta.width <= 0) delta.width = sizes[item.variants[0]].X;
                    if (!generated && original.height <= 0 && delta.height <= 0) delta.height = sizes[item.variants[0]].Y;
                    if (generated && original.depth <= 0 && delta.depth <= 0)
                        delta.depth = PanelReferenceSize(geometry.Category)[2];
                    chosen = PreserveOtherMacroViews(project, previous, chosen, item.variants, imageRoot);
                    if (!ArticleIdentityComparer.Equals(previous, chosen))
                    {
                        string portable = Path.Combine("$(P)", "DOC", "PanelMacros", Path.GetFileName(chosen));
                        delta.groupSymbolMacro = IsGeneratedPanelMacro(chosen) && ArticleIdentityComparer.Equals(ResolveArticleMacro(portable), chosen)
                            ? portable : chosen;
                    }
                    else delta.groupSymbolMacro = null;
                    foreach (var row in item.rows)
                    {
                        row["panelMacroPath"] = chosen;
                        if (generated) row["panelMacroSource"] = "generated-vector";
                        else
                        {
                            // Different views of one article need not have the same physical envelope.
                            var size = sizes[PanelVariant(row)];
                            var deviceDims = MarkerValue(devicesById[ArticleText(row, "deviceId")], "dimensionsMm") as IDictionary<string, object>;
                            if (ArticleDimension(row, "widthMm") == 0 && ArticleDimension(deviceDims, "width") == 0)
                                row["widthMm"] = size.X;
                            if (ArticleDimension(row, "heightMm") == 0 && ArticleDimension(deviceDims, "height") == 0)
                                row["heightMm"] = size.Y;
                        }
                    }
                    state.variants[item.Key] = item.variants;
                    if (approvedSource != null) state.planned[item.Key] = approvedSource;
                    else state.planned.Remove(item.Key);
                }
                else if (usePlannedMacros && (item.candidates.groupSymbolMacro != null || item.candidates.primaryMacro != null))
                {
                    if (item.candidates.groupSymbolMacro != null &&
                        !ArticleIdentityComparer.Equals(original.groupSymbolMacro, item.candidates.groupSymbolMacro))
                        delta.groupSymbolMacro = item.candidates.groupSymbolMacro;
                    if (item.candidates.primaryMacro != null &&
                        !ArticleIdentityComparer.Equals(original.primaryMacro, item.candidates.primaryMacro))
                        delta.primaryMacro = item.candidates.primaryMacro;
                    if (item.candidates.width > 0 && Math.Abs(original.width - item.candidates.width) > .001) delta.width = item.candidates.width;
                    if (item.candidates.height > 0 && Math.Abs(original.height - item.candidates.height) > .001) delta.height = item.candidates.height;
                    if (item.candidates.depth > 0 && Math.Abs(original.depth - item.candidates.depth) > .001) delta.depth = item.candidates.depth;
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
            return result;
        }

        private static int PanelVariant(IDictionary<string, object> row)
        {
            object raw = MarkerValue(row, "macroVariant");
            if (raw == null) return 0;
            int variant;
            if (!Int32.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.None,
                CultureInfo.InvariantCulture, out variant) || variant < 0 || variant > 15)
                throw new InvalidDataException("Panel macroVariant must be an integer from 0 to 15.");
            return variant;
        }

        private static void ReadInstalledPanelMacros(PanelArticleState state, Tuple<string, string>[] parts)
        {
            if (parts.Length == 0) return;
            foreach (var part in parts) state.library[ArticleIdentity(part.Item1, part.Item2)] = new string[0];
            if (ActiveBuilderTransaction != null) return; // Opening MDPartsDatabase inside an active EPLAN Transaction corrupts subsequent HEServices calls.
            try
            {
                // Reading the installed part avoids overwriting the project's custom properties and other variants.
                using (var db = new Eplan.EplApi.MasterData.MDPartsManagement().OpenDatabase())
                {
                    if (db == null) return;
                    foreach (var part in parts)
                    {
                        var item = db.GetPart(part.Item1, part.Item2);
                        if (item == null) continue;
                        var props = item.Properties;
                        string key = ArticleIdentity(part.Item1, part.Item2);
                        state.library[key] = new[] {
                            (string)props.ARTICLE_GROUPSYMBOLMACRO, (string)props.ARTICLE_MACRO };
                        state.librarySizes[key] = new ArticleMetadata {
                            width = (double)props.ARTICLE_WIDTH, height = (double)props.ARTICLE_HEIGHT, depth = (double)props.ARTICLE_DEPTH };
                    }
                }
            }
            catch (BaseException) { } // The project-local and planned sources remain available in offline installations.
            catch (ApplicationException) { }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }

        private static bool TryReadPanelSizes(Project project, string path, int[] variants, Dictionary<int, PointD> sizes)
        {
            var type = WindowMacro.Enums.RepresentationType.ArticlePlacement;
            try
            {
                foreach (int variant in variants)
                    using (var macro = new WindowMacro())
                    {
                        macro.Open(path, project, type, variant, false);
                        var size = macro.Size;
                        if (macro.RepresentationType != type || macro.Objects.Length == 0 ||
                            !(size.X > 0 && size.Y > 0) || Double.IsInfinity(size.X) || Double.IsInfinity(size.Y))
                            return false;
                        sizes[variant] = size;
                    }
                return true;
            }
            catch (BaseException) { return false; }
            catch (ApplicationException) { return false; }
            catch (InvalidOperationException) { return false; }
            catch (ArgumentException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static string ResolveArticleMacro(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return null;
            try
            {
                string resolved = PathMap.SubstitutePath(path);
                if (String.IsNullOrWhiteSpace(resolved)) return null;
                return Path.GetFullPath(Path.IsPathRooted(resolved) ? resolved :
                    Path.Combine(PathMap.SubstitutePath("$(MD_MACROS)"), resolved));
            }
            catch (BaseException) { return null; }
            catch (ApplicationException) { return null; }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (IOException) { return null; }
        }

        internal static string SelectPanelMacro(IEnumerable<string> master, IEnumerable<string> planned,
            bool preferPlanned, Func<string, bool> healthy, Func<string> fallback = null)
        {
            var candidates = preferPlanned ? planned.Concat(master) : master.Concat(planned);
            string selected = candidates.Where(path => !String.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.OrdinalIgnoreCase).FirstOrDefault(healthy);
            return selected ?? (fallback == null ? null : fallback());
        }

        internal static bool PanelImageExists(string reference, string macroDirectory, Func<string, string> expandPath,
            string imageRoot)
        {
            return ResolvePanelImage(reference, macroDirectory, expandPath, imageRoot) != null;
        }

        private static string ResolvePanelImage(string reference, string macroDirectory, Func<string, string> expandPath,
            string imageRoot)
        {
            if (String.IsNullOrWhiteSpace(reference)) return null;
            try
            {
                string path = expandPath(reference.Trim());
                if (path != null && !String.IsNullOrEmpty(imageRoot))
                    foreach (string variable in new[] { "$(MD_IMG)", "$(MD_IMAGES)" })
                        if (path.StartsWith(variable + "\\", StringComparison.OrdinalIgnoreCase) ||
                            path.StartsWith(variable + "/", StringComparison.OrdinalIgnoreCase))
                            path = Path.Combine(imageRoot, path.Substring(variable.Length + 1));
                if (String.IsNullOrWhiteSpace(path) || path.Contains("$(")) return null;
                Uri uri;
                if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(path, UriKind.Absolute, out uri))
                    path = uri.LocalPath;
                string projectImages = null;
                if (path.StartsWith("$IMG\\", StringComparison.OrdinalIgnoreCase) || path.StartsWith("$IMG/", StringComparison.OrdinalIgnoreCase))
                {
                    // Older PXF image references use this token. Require the image to actually exist on disk.
                    path = path.Substring(5);
                    projectImages = expandPath("$(IMG)");
                }
                var candidates = Path.IsPathRooted(path) ? new[] { path } :
                    new[] { macroDirectory, projectImages, imageRoot }.Where(dir => !String.IsNullOrWhiteSpace(dir) && !dir.Contains("$("))
                        .Select(dir => Path.Combine(dir, path)).ToArray();
                foreach (string candidate in candidates)
                    if (File.Exists(candidate))
                        using (var stream = File.OpenRead(candidate))
                            if (ValidPanelImage(stream, Path.GetExtension(candidate))) return Path.GetFullPath(candidate);
                return null;
            }
            catch (ApplicationException) { return null; }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private static bool ValidPanelImage(Stream stream, string extension)
        {
            string format;
            switch (extension.ToLowerInvariant())
            {
                case ".svg": return ValidPanelSvg(stream);
                case ".png": format = "Png"; break;
                case ".jpg": case ".jpeg": format = "Jpeg"; break;
                case ".bmp": format = "Bmp"; break;
                case ".gif": format = "Gif"; break;
                case ".tif": case ".tiff": format = "Tiff"; break;
                case ".ico": format = "Icon"; break;
                case ".wmf": format = "Wmf"; break;
                case ".emf": format = "Emf"; break;
                default: return false;
            }
            if (stream.Length < 14) return false;
            // GDI+ can display partial raster files. Require their terminal record before decoding.
            using (var reader = new BinaryReader(stream, Encoding.ASCII, true))
            {
                if (format == "Png")
                {
                    if (!ValidPanelPng(stream)) return false;
                }
                else if (format == "Jpeg" || format == "Gif")
                {
                    stream.Position = stream.Length - (format == "Jpeg" ? 2 : 1);
                    if (format == "Jpeg" ? reader.ReadUInt16() != 0xd9ff : reader.ReadByte() != 0x3b) return false;
                }
                else if (format == "Bmp")
                {
                    stream.Position = 2;
                    if (reader.ReadUInt32() > stream.Length) return false;
                    stream.Position = 10;
                    if (reader.ReadUInt32() >= stream.Length) return false;
                }
                else if (format == "Icon")
                {
                    stream.Position = 0;
                    if (reader.ReadUInt32() != 0x00010000) return false;
                    int entries = reader.ReadUInt16();
                    if (entries == 0 || 6 + 16 * entries > stream.Length) return false;
                    bool hasPngFrame = false;
                    for (int i = 0; i < entries; i++)
                    {
                        stream.Position = 6 + 16 * i + 8;
                        long size = reader.ReadUInt32(), offset = reader.ReadUInt32();
                        if (size < 8 || size > Int32.MaxValue || offset < 6 + 16 * entries || offset + size > stream.Length) return false;
                        stream.Position = offset;
                        if (reader.ReadUInt64() == 0x0a1a0a0d474e5089UL)
                        {
                            // Framework GDI+ decodes DIB icons but cannot read a PNG-encoded ICO frame.
                            stream.Position = offset;
                            using (var frame = new MemoryStream(reader.ReadBytes((int)size)))
                                if (!ValidPanelImage(frame, ".png")) return false;
                            hasPngFrame = true;
                        }
                    }
                    if (hasPngFrame) return true;
                }
            }
            stream.Position = 0;
            // Bind the Windows image decoder at runtime across EPLAN's Framework and modern .NET hosts.
            Type imageType = Type.GetType("System.Drawing.Image, System.Drawing, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a", false) ??
                Type.GetType("System.Drawing.Image, System.Drawing.Common", false);
            if (imageType == null) return false;
            try
            {
                var decode = imageType.GetMethod("FromStream", new[] { typeof(Stream), typeof(bool), typeof(bool) });
                using (var image = (IDisposable)decode.Invoke(null, new object[] { stream, false, true }))
                {
                    object actual = imageType.GetProperty("RawFormat").GetValue(image, null);
                    object expected = actual.GetType().GetProperty(format).GetValue(null, null);
                    return actual.Equals(expected) && (int)imageType.GetProperty("Width").GetValue(image, null) > 0 &&
                        (int)imageType.GetProperty("Height").GetValue(image, null) > 0;
                }
            }
            catch (System.Reflection.TargetInvocationException) { return false; }
        }

        private static bool ValidPanelPng(Stream stream)
        {
            // GDI+ silently replaces corrupt PNG scanlines with black pixels, even in validation mode.
            Func<byte[], int, uint> bigEndian = (b, i) => (uint)b[i] << 24 | (uint)b[i+1] << 16 | (uint)b[i+2] << 8 | b[i+3];
            var crcTable = new uint[256];
            for (uint i = 0; i < crcTable.Length; i++)
            {
                uint value = i;
                for (int bit = 0; bit < 8; bit++) value = (value >> 1) ^ ((value & 1) == 0 ? 0 : 0xedb88320U);
                crcTable[i] = value;
            }
            stream.Position = 0;
            using (var reader = new BinaryReader(stream, Encoding.ASCII, true))
            using (var compressed = new MemoryStream())
            {
                if (reader.ReadUInt64() != 0x0a1a0a0d474e5089UL) return false;
                bool ended = false;
                long expectedBytes = 0;
                var rowStrides = new long[7];
                var passEnds = new long[7];
                int passCount = 0;
                // Keep each unreduced Adler-32 block below its 32-bit overflow bound (5552 bytes).
                var buffer = new byte[4096];
                while (stream.Length - stream.Position >= 12)
                {
                    uint length = bigEndian(reader.ReadBytes(4), 0);
                    byte[] tag = reader.ReadBytes(4);
                    string kind = Encoding.ASCII.GetString(tag);
                    if (length > stream.Length - stream.Position - 4) return false;
                    if (expectedBytes == 0)
                    {
                        if (kind != "IHDR" || length != 13) return false;
                        byte[] header = reader.ReadBytes(13);
                        long w = bigEndian(header, 0), h = bigEndian(header, 4);
                        if (w == 0 || h == 0 || w > Int32.MaxValue || h > Int32.MaxValue || header[12] > 1) return false;
                        int channels = header[9] <= 6 ? new[] { 1,0,3,1,2,0,4 }[header[9]] : 0;
                        if (channels == 0 || header[8] == 0 || header[8] > 16) return false;
                        // One filter byte per row, including the shorter rows of an Adam7 pass.
                        int[] x = {0,4,0,2,0,1,0}, y = {0,0,4,0,2,0,1};
                        int[] dx = {8,8,4,4,2,2,1}, dy = {8,8,8,4,4,2,2};
                        try
                        {
                            for (int p = 0; p < (header[12] == 0 ? 1 : 7); p++)
                            {
                                long width = header[12] == 0 ? w : (w - x[p] + dx[p] - 1) / dx[p];
                                long height = header[12] == 0 ? h : (h - y[p] + dy[p] - 1) / dy[p];
                                if (width > 0 && height > 0)
                                {
                                    long stride = 1 + (width * header[8] * channels + 7) / 8;
                                    expectedBytes = checked(expectedBytes + height * stride);
                                    rowStrides[passCount] = stride;
                                    passEnds[passCount++] = expectedBytes;
                                }
                            }
                        }
                        catch (OverflowException) { return false; }
                        stream.Position -= header.Length;
                    }
                    uint crc = UInt32.MaxValue;
                    foreach (byte b in tag) crc = crcTable[(byte)(crc ^ b)] ^ (crc >> 8);
                    long remaining = length;
                    while (remaining > 0)
                    {
                        int n = reader.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                        if (n == 0) return false;
                        for (int i = 0; i < n; i++) crc = crcTable[(byte)(crc ^ buffer[i])] ^ (crc >> 8);
                        if (kind == "IDAT")
                        {
                            if (compressed.Length + n > Int32.MaxValue) return false;
                            compressed.Write(buffer, 0, n);
                        }
                        remaining -= n;
                    }
                    if (~crc != bigEndian(reader.ReadBytes(4), 0)) return false;
                    if (kind == "IEND") { ended = length == 0 && stream.Position == stream.Length; break; }
                }
                if (!ended || compressed.Length < 7) return false;
                byte[] data = compressed.GetBuffer();
                int end = (int)compressed.Length - 4;
                if ((data[0] & 15) != 8 || (data[0] >> 4) > 7 || (data[1] & 32) != 0 ||
                    ((data[0] << 8 | data[1]) % 31) != 0) return false;
                uint a = 1, bSum = 0;
                long decoded = 0, nextFilter = 0;
                int pass = 0;
                try
                {
                    using (var raw = new MemoryStream(data, 2, end - 2, false))
                    using (var inflate = new System.IO.Compression.DeflateStream(raw, System.IO.Compression.CompressionMode.Decompress))
                    {
                        int n;
                        while ((n = inflate.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            if (n > expectedBytes - decoded) return false;
                            long blockEnd = decoded + n;
                            while (nextFilter < blockEnd)
                            {
                                if (buffer[(int)(nextFilter - decoded)] > 4) return false;
                                nextFilter += rowStrides[pass];
                                if (nextFilter == passEnds[pass]) pass++;
                            }
                            decoded = blockEnd;
                            for (int i = 0; i < n; i++) { a += buffer[i]; bSum += a; }
                            a %= 65521; bSum %= 65521;
                        }
                    }
                }
                catch (InvalidDataException) { return false; }
                return decoded == expectedBytes && (bSum << 16 | a) == bigEndian(data, end);
            }
        }

        private static bool ValidPanelSvg(Stream stream)
        {
            try
            {
                var xml = new XmlDocument { XmlResolver = null };
                using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }))
                    xml.Load(reader);
                var svg = xml.DocumentElement;
                if (svg == null || svg.LocalName != "svg" || svg.NamespaceURI != "http://www.w3.org/2000/svg") return false;
                bool hasViewBox = svg.HasAttribute("viewBox");
                if (hasViewBox)
                {
                    string[] bounds = System.Text.RegularExpressions.Regex.Split(svg.GetAttribute("viewBox").Trim(), @"[\s,]+");
                    if (bounds.Length != 4) return false;
                    for (int i = 0; i < bounds.Length; i++)
                    {
                        double value;
                        if (!Double.TryParse(bounds[i], NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                            Double.IsNaN(value) || Double.IsInfinity(value) || (i >= 2 && value <= 0)) return false;
                    }
                }
                foreach (string axis in new[] { "width", "height" })
                {
                    if (!svg.HasAttribute(axis)) { if (!hasViewBox) return false; continue; }
                    var length = System.Text.RegularExpressions.Regex.Match(svg.GetAttribute(axis).Trim(),
                        @"^([+]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?)(px|pt|pc|cm|mm|in|%)?$");
                    double value;
                    if (!length.Success || !Double.TryParse(length.Groups[1].Value, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out value) || Double.IsInfinity(value) || value <= 0 ||
                        (length.Groups[2].Value == "%" && !hasViewBox)) return false;
                }
                return true;
            }
            catch (XmlException) { return false; }
        }

        internal static bool HealthyPanelMacro(string path, IEnumerable<int> variants,
            Func<string, string> expandPath, string imageRoot)
        {
            if (!File.Exists(path) || !String.Equals(Path.GetExtension(path), ".ema", StringComparison.OrdinalIgnoreCase))
                return false;
            var wanted = new HashSet<int>(variants);
            if (wanted.Count == 0) return false;
            try
            {
                var xml = new XmlDocument { XmlResolver = null };
                using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                    xml.Load(reader);
                var root = xml.DocumentElement;
                if (root == null || root.LocalName != "EplanPxfRoot" ||
                    (root.HasAttribute("Type") && root.GetAttribute("Type") != "WindowMacro")) return false;
                string folder = Path.GetDirectoryName(Path.GetFullPath(path));
                Func<string, double[]> point = value => {
                    string[] xy = value.Split('/');
                    double x, y;
                    return xy.Length == 2 && Double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
                        Double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y) &&
                        !Double.IsNaN(x) && !Double.IsInfinity(x) && !Double.IsNaN(y) && !Double.IsInfinity(y)
                        ? new[] { x, y } : null;
                };
                Func<string, string> pxfTag = tag => {
                    if (tag.Length < 4 || tag[0] != 'S') return tag;
                    int sep = tag.IndexOf('x');
                    if (sep <= 1 || sep >= tag.Length - 1) return tag;
                    for (int i = 1; i < tag.Length; i++)
                        if (i != sep && (tag[i] < '0' || tag[i] > '9')) return tag;
                    return "O" + tag.Substring(1, sep - 1);
                };
                Func<XmlElement, string, double, double> attrNumber = (el, name, fallback) => {
                    double val;
                    if (!el.HasAttribute(name)) return fallback;
                    return Double.TryParse(el.GetAttribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out val) &&
                        !Double.IsNaN(val) && !Double.IsInfinity(val) ? val : fallback;
                };
                Func<XmlElement, double[]> readTransform = node => {
                    double tx = 0, ty = 0, m11 = 1, m12 = 0, m21 = 0, m22 = 1;
                    foreach (XmlNode child in node.ChildNodes)
                    {
                        var placement = child as XmlElement;
                        if (placement == null || placement.LocalName != "S40x1201") continue;
                        var offset = point(placement.GetAttribute("A762"));
                        if (offset != null) { tx = offset[0]; ty = offset[1]; }
                        foreach (XmlNode sub in placement.ChildNodes)
                        {
                            var matrix = sub as XmlElement;
                            if (matrix == null || matrix.LocalName != "S39x761") continue;
                            m11 = attrNumber(matrix, "A751", 1);
                            m12 = attrNumber(matrix, "A752", 0);
                            m21 = attrNumber(matrix, "A753", 0);
                            m22 = attrNumber(matrix, "A754", 1);
                            break;
                        }
                        break;
                    }
                    return new[] { tx, ty, m11, m12, m21, m22 };
                };
                Func<double[], double[], double[]> composeTransform = (a, b) => new[] {
                    a[0] + a[2] * b[0] + a[3] * b[1],
                    a[1] + a[4] * b[0] + a[5] * b[1],
                    a[2] * b[2] + a[3] * b[4],
                    a[2] * b[3] + a[3] * b[5],
                    a[4] * b[2] + a[5] * b[4],
                    a[4] * b[3] + a[5] * b[5]
                };
                Func<double[], double[], double[]> transformPoint = (xf, p) => p == null ? null :
                    new[] { xf[0] + xf[2] * p[0] + xf[3] * p[1], xf[1] + xf[4] * p[0] + xf[5] * p[1] };
                Func<double[], double[], double, double, double, double[], double[][]> transformedArcPoints =
                    (center, axis, ratio, start, sweep, xf) => {
                        if (xf[3] == 0 && xf[4] == 0)
                            return PanelArcPoints(center, axis, ratio, start, sweep).Select(p => transformPoint(xf, p)).ToArray();
                        var c = transformPoint(xf, center);
                        double ux = xf[2] * axis[0] + xf[3] * axis[1], uy = xf[4] * axis[0] + xf[5] * axis[1];
                        double lvx = -axis[1] * ratio, lvy = axis[0] * ratio;
                        double vx = xf[2] * lvx + xf[3] * lvy, vy = xf[4] * lvx + xf[5] * lvy;
                        double circle = 2 * Math.PI;
                        double xExtreme = Math.Atan2(vx, ux), yExtreme = Math.Atan2(vy, uy);
                        var angles = new List<double> { start, start + sweep };
                        foreach (double angle in new[] { xExtreme, xExtreme + Math.PI, yExtreme, yExtreme + Math.PI })
                        {
                            double distance = ((sweep < 0 ? start - angle : angle - start) % circle + circle) % circle;
                            if (distance <= Math.Abs(sweep) + 1e-10) angles.Add(angle);
                        }
                        return angles.Select(a => new[] { c[0] + ux * Math.Cos(a) + vx * Math.Sin(a),
                            c[1] + uy * Math.Cos(a) + vy * Math.Sin(a) }).ToArray();
                    };
                foreach (XmlElement view in root.SelectNodes("*[local-name()='MacroVariant' and @MacroFuncType='6']"))
                {
                    int variant;
                    if (!Int32.TryParse(view.GetAttribute("VariantId"), out variant) || !wanted.Contains(variant)) continue;
                    bool hasImage = false;
                    var bounds = new List<double[]>();
                    var polylineVertices = new List<double[]>();
                    Action<double[][]> addBounds = points => {
                        if (points.Length < 2 || points.Any(p => p == null ||
                            p.Any(n => Double.IsNaN(n) || Double.IsInfinity(n)))) return;
                        var box = new[] { points.Min(p => p[0]), points.Min(p => p[1]),
                            points.Max(p => p[0]), points.Max(p => p[1]) };
                        if (box[2] > box[0] || box[3] > box[1]) bounds.Add(box);
                    };
                    // Exclude symbol libraries, other representations and previews from the actual placed graphics.
                    var sheets = view.SelectNodes("*[local-name()='O4']").Cast<XmlElement>().ToArray();
                    var blocks = new Dictionary<string, XmlElement>(StringComparer.Ordinal);
                    foreach (var sheet in sheets)
                        foreach (XmlElement block in sheet.SelectNodes(".//*[local-name()='O5' and @A1]"))
                        {
                            string blockId = block.GetAttribute("A1");
                            if (!String.IsNullOrWhiteSpace(blockId)) blocks[blockId] = block;
                        }
                    Func<XmlElement, double[], HashSet<string>, bool> inspect = null;
                    inspect = (container, xf, activeBlocks) => {
                        string parentTag = container.LocalName;
                        foreach (XmlNode child in container.ChildNodes)
                        {
                            var node = child as XmlElement;
                            if (node == null) continue;
                            string tag = node.LocalName;
                            if (tag == "O5")
                            {
                                // Named O5 graphic blocks are evaluated through O144/S144x* placement transforms.
                                if (node.HasAttribute("A1") && !String.IsNullOrWhiteSpace(node.GetAttribute("A1"))) continue;
                                if (!inspect(node, xf, activeBlocks)) return false;
                                continue;
                            }
                            string kind = pxfTag(tag);
                            bool isSub = !String.Equals(kind, tag, StringComparison.Ordinal);
                            if (new[] { "O91", "Image", "GraphicImage", "Bitmap", "ImageRef" }.Contains(kind, StringComparer.OrdinalIgnoreCase))
                            {
                                var reference = node.Attributes.Cast<XmlAttribute>().FirstOrDefault(a =>
                                    new[] { "A1671", "src", "path", "filename", "href", "source" }.Contains(a.LocalName, StringComparer.OrdinalIgnoreCase));
                                if (reference == null || !PanelImageExists(reference.Value, folder, expandPath, imageRoot)) return false;
                                if (node.HasAttribute("A1651") || node.HasAttribute("A1652"))
                                {
                                    var a = point(node.GetAttribute("A1651")); var b = point(node.GetAttribute("A1652"));
                                    hasImage |= a != null && b != null && a[0] != b[0] && a[1] != b[1] &&
                                        Math.Abs(xf[2] * xf[5] - xf[3] * xf[4]) > 1e-12;
                                }
                                else hasImage = true;
                            }
                            else if (kind == "O31")
                                addBounds(new[] { transformPoint(xf, point(node.GetAttribute("A531"))), transformPoint(xf, point(node.GetAttribute("A532"))) });
                            else if (kind == "O32")
                            {
                                var center = point(node.GetAttribute("A555")); var axis = point(node.GetAttribute("A556"));
                                double ratio = 1, start = 0, end = 2 * Math.PI;
                                if (center != null && axis != null &&
                                    (!node.HasAttribute("A557") || Double.TryParse(node.GetAttribute("A557"), NumberStyles.Float, CultureInfo.InvariantCulture, out ratio)) &&
                                    (!node.HasAttribute("A553") || Double.TryParse(node.GetAttribute("A553"), NumberStyles.Float, CultureInfo.InvariantCulture, out start)) &&
                                    (!node.HasAttribute("A554") || Double.TryParse(node.GetAttribute("A554"), NumberStyles.Float, CultureInfo.InvariantCulture, out end)) &&
                                    !Double.IsNaN(ratio) && !Double.IsInfinity(ratio) &&
                                    !Double.IsNaN(start) && !Double.IsInfinity(start) &&
                                    !Double.IsNaN(end) && !Double.IsInfinity(end))
                                {
                                    double sweep = end - start;
                                    if (Math.Abs(sweep) >= 2 * Math.PI - 1e-8) sweep = 2 * Math.PI;
                                    else if (sweep < 0) sweep += 2 * Math.PI;
                                    if (ratio > 0 && sweep > 0) addBounds(transformedArcPoints(center, axis, ratio, start, sweep, xf));
                                }
                            }
                            else if (kind == "O34")
                            {
                                var vertices = node.GetAttribute("A621").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                                    .Select(point).ToArray();
                                if (vertices.Length >= 2 && !vertices.Any(p => p == null))
                                {
                                    var points = vertices.Select(v => transformPoint(xf, v)).ToList();
                                    var bulges = node.GetAttribute("A622").Split(';');
                                    for (int i = 0; i < Math.Min(vertices.Length, bulges.Length); i++)
                                    {
                                        double bulge;
                                        if (!Double.TryParse(bulges[i], NumberStyles.Float, CultureInfo.InvariantCulture, out bulge) ||
                                            Math.Abs(bulge) < 1e-10 || Double.IsInfinity(bulge) || Double.IsNaN(bulge)) continue;
                                        var a = vertices[i]; var b = vertices[(i + 1) % vertices.Length];
                                        double dx = b[0] - a[0], dy = b[1] - a[1], sag = (1 / bulge - bulge) / 4;
                                        var center = new[] { (a[0] + b[0]) / 2 - dy * sag, (a[1] + b[1]) / 2 + dx * sag };
                                        var axis = new[] { a[0] - center[0], a[1] - center[1] };
                                        points.AddRange(transformedArcPoints(center, axis, 1, 0, 4 * Math.Atan(bulge), xf));
                                    }
                                    addBounds(points.ToArray());
                                    if (vertices.Length > 4) polylineVertices.AddRange(vertices.Select(v => transformPoint(xf, v)));
                                }
                            }
                            else if (kind == "O89")
                            {
                                // Exclude MacroBox (O37) and PANP function (O17) structural boundary rectangles;
                                // keep top-level O89 rectangles and drawn S89x* rectangles inside graphic blocks.
                                string ownerRef = node.GetAttribute("R7");
                                bool structuralFrame = isSub && (parentTag == "O37" || parentTag == "O17" ||
                                    ownerRef.StartsWith("37/", StringComparison.Ordinal) || ownerRef.StartsWith("17/", StringComparison.Ordinal));
                                if (!structuralFrame)
                                {
                                    var a = point(node.GetAttribute("A1651")); var b = point(node.GetAttribute("A1652"));
                                    if (a != null && b != null)
                                        addBounds(new[] {
                                            transformPoint(xf, new[] { a[0], a[1] }), transformPoint(xf, new[] { b[0], a[1] }),
                                            transformPoint(xf, new[] { b[0], b[1] }), transformPoint(xf, new[] { a[0], b[1] })
                                        });
                                }
                            }
                            else if (kind == "O144" || ((tag == "O17" || tag == "O191") && node.HasAttribute("R9")))
                            {
                                string blockId = node.GetAttribute("R9");
                                XmlElement block;
                                if (!String.IsNullOrEmpty(blockId) && blocks.TryGetValue(blockId, out block) &&
                                    activeBlocks.Count < 16 && activeBlocks.Add(blockId))
                                {
                                    try
                                    {
                                        if (!inspect(block, composeTransform(xf, readTransform(node)), activeBlocks)) return false;
                                    }
                                    finally { activeBlocks.Remove(blockId); }
                                }
                            }
                            if (node.HasChildNodes && !inspect(node, xf, activeBlocks)) return false;
                        }
                        return true;
                    };
                    foreach (var sheet in sheets)
                        if (!inspect(sheet, new[] { 0.0, 0.0, 1.0, 0.0, 0.0, 1.0 }, new HashSet<string>(StringComparer.Ordinal)))
                            return false;
                    if (!hasImage)
                    {
                        if (bounds.Count == 0) return false;
                        double left = bounds.Min(b => b[0]), bottom = bounds.Min(b => b[1]);
                        double right = bounds.Max(b => b[2]), top = bounds.Max(b => b[3]);
                        // Match probe-panel's 0.01 mm tolerance and object-level bounds: a contour, a corner-to-corner
                        // line or a second coincident border is not a terminal feature inside the mounting envelope.
                        if (!bounds.Any(b => R05GateRules.HasInteriorDetail(left, bottom, right, top, b[0], b[1], b[2], b[3])) &&
                            !polylineVertices.Any(p => R05GateRules.HasInteriorDetail(left, bottom, right, top, p[0], p[1], p[0], p[1])))
                            return false;
                    }
                    wanted.Remove(variant);
                }
                return wanted.Count == 0;
            }
            catch (XmlException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static double[][] PanelArcPoints(double[] center, double[] axis, double ratio, double start, double sweep)
        {
            double vx = -axis[1] * ratio, vy = axis[0] * ratio, circle = 2 * Math.PI;
            double xExtreme = Math.Atan2(vx, axis[0]), yExtreme = Math.Atan2(vy, axis[1]);
            var angles = new List<double> { start, start + sweep };
            foreach (double angle in new[] { xExtreme, xExtreme + Math.PI, yExtreme, yExtreme + Math.PI })
            {
                double distance = ((sweep < 0 ? start - angle : angle - start) % circle + circle) % circle;
                if (distance <= Math.Abs(sweep) + 1e-10) angles.Add(angle);
            }
            return angles.Select(a => new[] { center[0] + axis[0] * Math.Cos(a) + vx * Math.Sin(a),
                center[1] + axis[1] * Math.Cos(a) + vy * Math.Sin(a) }).ToArray();
        }

        private static double[] PanelReferenceSize(string category)
        {
            // Nominal design envelopes, in mm. Exact device, catalogue and project-local values take precedence.
            switch (category)
            {
                case "breaker": return new[] { 18.0, 85.0, 78.5 };
                case "psu": return new[] { 40.0, 125.2, 113.5 };
                case "plc": return new[] { 70.0, 147.0, 129.0 };
                case "switch": return new[] { 45.0, 100.0, 87.0 };
                case "servo": return new[] { 50.0, 170.0, 173.0 };
                case "vfd": return new[] { 105.0, 142.0, 158.0 };
                case "relay": return new[] { 13.0, 36.1, 28.8 };
                case "terminal": return new[] { 5.2, 48.5, 36.5 };
                case "terminal-strip": return new[] { 65.0, 48.5, 36.5 };
                case "earth-bar": return new[] { 100.0, 22.0, 25.0 };
                case "distribution": return new[] { 90.0, 85.0, 65.0 };
                case "socket": return new[] { 35.5, 82.0, 65.5 };
                case "hmi": return new[] { 280.0, 205.0, 64.0 };
                case "gateway": return new[] { 29.0, 89.2, 118.5 };
                default: return new[] { 45.0, 90.0, 65.0 };
            }
        }

        private static MacroGeometry PanelFallbackGeometry(IDictionary<string, object>[] sources,
            ArticleMetadata original, ArticleMetadata planned)
        {
            var profiles = sources.SelectMany(row => new[] { MarkerValue(row, "outlineProfile") as IDictionary<string, object>,
                MarkerValue(row, "macroProfile") as IDictionary<string, object> }).Where(row => row != null).ToArray();
            string category = profiles.Concat(sources).Select(row => ArticleText(row, "category"))
                .FirstOrDefault(value => !String.IsNullOrWhiteSpace(value)) ?? "generic";
            category = category.ToLowerInvariant();
            switch (category)
            {
                case "断路器": case "circuit-breaker": category = "breaker"; break;
                case "电源": case "power-supply": category = "psu"; break;
                case "remote-io": case "plc-io": case "plc模块": category = "plc"; break;
                case "network": case "交换机": category = "switch"; break;
                case "servo-drive": case "伺服驱动器": category = "servo"; break;
                case "变频器": category = "vfd"; break;
                case "继电器": case "safety-relay": category = "relay"; break;
                case "端子": category = "terminal"; break;
                case "端子排": category = "terminal-strip"; break;
                case "网关": case "fiber-converter": category = "gateway"; break;
                case "触摸屏": category = "hmi"; break;
            }
            var reference = PanelReferenceSize(category);
            var geometry = new MacroGeometry { Width = planned.width > 0 ? planned.width : original.width > 0 ? original.width : reference[0],
                Height = planned.height > 0 ? planned.height : original.height > 0 ? original.height : reference[1],
                Label = "Panel outline", Style = "detailed", Category = category, Ports = new MacroPort[0] };
            var settings = profiles.FirstOrDefault() ?? new Dictionary<string, object>();
            geometry.Poles = category == "breaker" ? MacroCount(settings, "poles",
                Math.Max(1, Math.Min(3, (int)Math.Round(geometry.Width / 18))), 1, 16) : 1;
            geometry.PortCount = MacroCount(settings, "portCount", category == "switch" || category == "terminal-strip" ||
                category == "earth-bar" ? 8 : 1, 1, 24);
            return geometry;
        }

        private static XmlDocument ReadPanelXml(string path)
        {
            var xml = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
            using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                xml.Load(reader);
            return xml;
        }

        private static void ReplacePanelViews(XmlDocument target, XmlDocument source, int[] variants)
        {
            foreach (int variant in variants)
            {
                string key = "[@MacroFuncType='6' and @VariantId='" + variant.ToString(CultureInfo.InvariantCulture) + "']";
                foreach (string entry in new[] { "MacroVariant", "EplPxfDirEntry" })
                {
                    string branch = entry == "MacroVariant" ? "" : "*[local-name()='EplPxfDir']/";
                    string query = branch + "*[local-name()='" + entry + "']" + key;
                    var old = target.DocumentElement.SelectSingleNode(query);
                    var replacement = source.DocumentElement.SelectSingleNode(query);
                    if (replacement == null)
                    {
                        if (entry == "MacroVariant") throw new InvalidDataException("Verified RT=6 variant disappeared.");
                        if (old != null) old.ParentNode.RemoveChild(old);
                        continue;
                    }
                    var copy = target.ImportNode(replacement, true);
                    if (old != null) old.ParentNode.ReplaceChild(copy, old);
                    else if (entry == "MacroVariant") target.DocumentElement.AppendChild(copy);
                    else
                    {
                        var directory = target.DocumentElement.SelectSingleNode("*[local-name()='EplPxfDir']") ??
                            target.DocumentElement.PrependChild(target.ImportNode(replacement.ParentNode, false));
                        directory.AppendChild(copy);
                    }
                }
            }
        }

        private static void PreserveRelativeImages(XmlNode scope, string macro, string folder,
            Func<string, string> expandPath, string imageRoot)
        {
            foreach (XmlElement image in scope.SelectNodes(".//*[local-name()='O91' or starts-with(local-name(),'S91x') or local-name()='Image' or local-name()='GraphicImage' or local-name()='Bitmap' or local-name()='ImageRef']"))
                foreach (XmlAttribute field in image.Attributes)
                    if (new[] { "A1671", "src", "path", "filename", "href", "source" }.Contains(field.LocalName, StringComparer.OrdinalIgnoreCase) &&
                        !String.IsNullOrWhiteSpace(field.Value))
                    {
                        string original = field.Value;
                        string path = ResolvePanelImage(original, Path.GetDirectoryName(macro), expandPath, imageRoot);
                        if (path == null) throw new InvalidDataException("A retained macro image is missing, empty or unreadable.");
                        string extension = Path.GetExtension(path).ToLowerInvariant();
                        if (!new[] { ".bmp", ".gif", ".jpg", ".jpeg", ".png", ".svg", ".tif", ".tiff", ".wmf", ".emf", ".ico" }.Contains(extension))
                            throw new InvalidDataException("A retained macro image has an unsupported file format.");
                        string staged = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
                        try
                        {
                            // The archive must own the sidecar; a junction or symbolic link cannot travel with it.
                            var outputFolder = new DirectoryInfo(folder);
                            if ((outputFolder.Exists && (outputFolder.Attributes & FileAttributes.ReparsePoint) != 0) ||
                                (outputFolder.Parent != null && outputFolder.Parent.Exists &&
                                 (outputFolder.Parent.Attributes & FileAttributes.ReparsePoint) != 0))
                                throw new InvalidDataException("The project macro image directory must be a physical project folder.");
                            Directory.CreateDirectory(folder);
                            File.Copy(path, staged);
                            using (var input = File.OpenRead(staged))
                                if (!ValidPanelImage(input, extension)) throw new InvalidDataException("The retained macro image is invalid.");
                            Func<string, string> digest = file => {
                                using (var sha = SHA256.Create())
                                using (var stream = File.OpenRead(file))
                                    return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                            };
                            string hash = digest(staged);
                            string filename = "image-" + hash + extension;
                            string dest = Path.Combine(folder, filename);
                            if (!File.Exists(dest))
                            {
                                try { File.Move(staged, dest); }
                                catch (IOException) { if (!File.Exists(dest)) throw; }
                            }
                            if ((File.GetAttributes(dest) & FileAttributes.ReparsePoint) != 0 || digest(dest) != hash)
                                throw new InvalidDataException("The project macro image failed its content verification.");
                            field.Value = filename;
                            foreach (XmlElement attachment in scope.SelectNodes(".//*[local-name()='ExternalFile' and @Path]"))
                                if (String.Equals(attachment.GetAttribute("Path"), original, StringComparison.OrdinalIgnoreCase))
                                    attachment.SetAttribute("Path", filename);
                        }
                        catch (IOException) { throw new InvalidDataException("Could not copy or verify the project macro image."); }
                        catch (UnauthorizedAccessException) { throw new InvalidDataException("Access to the macro image or its project destination was denied."); }
                        finally { if (File.Exists(staged)) File.Delete(staged); }
                    }
        }

        private static string PreserveOtherMacroViews(Project project, string previous, string chosen, int[] variants, string imageRoot)
        {
            string folder = PanelMacroFolder(project);
            if (IsGeneratedPanelMacro(previous))
            {
                string relocated = Path.Combine(folder, Path.GetFileName(previous));
                if (File.Exists(relocated)) previous = relocated;
            }
            bool same = ArticleIdentityComparer.Equals(previous, chosen);
            bool priorCombined = same && IsGeneratedPanelMacro(chosen) &&
                Path.GetFileName(chosen).StartsWith("combined-", StringComparison.OrdinalIgnoreCase);
            if ((same && !priorCombined) || !File.Exists(previous) ||
                !String.Equals(Path.GetExtension(previous), ".ema", StringComparison.OrdinalIgnoreCase)) return chosen;
            XmlDocument target;
            try { target = ReadPanelXml(previous); }
            catch (XmlException) { return chosen; }
            catch (IOException) { return chosen; }
            catch (UnauthorizedAccessException) { return chosen; }
            var root = target.DocumentElement;
            if (root == null || root.LocalName != "EplanPxfRoot" ||
                (root.HasAttribute("Type") && root.GetAttribute("Type") != "WindowMacro") ||
                root.SelectSingleNode("*[local-name()='MacroVariant' and @MacroFuncType!='6']") == null) return chosen;
            // 22145 may carry both circuit and panel views. Keep the other views in this slot,
            // including their embedded libraries, while leaving the separate 22010 graphical/3D macro intact.
            if (!same) ReplacePanelViews(target, ReadPanelXml(chosen), variants);
            // Localize just the views retained in the combined macro. Dropped variants may reference broken pictures.
            foreach (XmlElement view in root.SelectNodes("*[local-name()='MacroVariant']"))
            {
                int id;
                bool donor = view.GetAttribute("MacroFuncType") == "6" &&
                    Int32.TryParse(view.GetAttribute("VariantId"), out id) && variants.Contains(id);
                PreserveRelativeImages(view, donor ? chosen : previous, folder, PathMap.SubstitutePath, imageRoot);
            }
            // Older combined files can also carry the authoring machine's path in PXF provenance.
            foreach (XmlElement node in target.SelectNodes("//*[@SourceProject or @Source]"))
                foreach (string key in new[] { "SourceProject", "Source" })
                {
                    string value = node.GetAttribute(key);
                    if (Path.IsPathRooted(value) || value.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                        node.SetAttribute(key, "");
                }
            Directory.CreateDirectory(folder);
            string staged = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".ema");
            try
            {
                target.Save(staged);
                string file;
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(staged))
                    file = Path.Combine(folder, "combined-" + BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") + ".ema");
                if (File.Exists(file))
                    using (var sha = SHA256.Create())
                    using (var stream = File.OpenRead(file))
                        if ("combined-" + BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") == Path.GetFileNameWithoutExtension(file))
                            return file;
                if (!HealthyPanelMacro(staged, variants, PathMap.SubstitutePath, imageRoot) ||
                    !TryReadPanelSizes(project, staged, variants, new Dictionary<int, PointD>()))
                    throw new InvalidDataException("Combined panel macro failed RT=6 readback.");
                using (var check = new WindowMacro())
                {
                    check.Open(staged, project, false);
                    foreach (XmlElement view in root.SelectNodes("*[local-name()='MacroVariant' and @MacroFuncType!='6']"))
                    {
                        int rt, variant;
                        if (Int32.TryParse(view.GetAttribute("MacroFuncType"), out rt) && Int32.TryParse(view.GetAttribute("VariantId"), out variant) &&
                            !check.ExistVariant((WindowMacro.Enums.RepresentationType)rt, variant))
                            throw new InvalidDataException("Combined panel macro lost a companion representation or variant.");
                    }
                }
                PublishFile(staged, file);
                return file;
            }
            finally { if (File.Exists(staged)) File.Delete(staged); }
        }

        private static string PanelMacroFolder(Project project)
        {
            // DOC is the project's managed documents directory and travels with a complete project backup.
            return Path.Combine(project.ProjectDirectoryPath, "DOC", "PanelMacros");
        }

        private static bool IsGeneratedPanelMacro(string path)
        {
            if (String.IsNullOrEmpty(path)) return false;
            string parent = Path.GetDirectoryName(path);
            if (!ArticleIdentityComparer.Equals(Path.GetFileName(parent), "PanelMacros") ||
                !ArticleIdentityComparer.Equals(Path.GetFileName(Path.GetDirectoryName(parent)), "DOC")) return false;
            string name = Path.GetFileNameWithoutExtension(path);
            if (name.StartsWith("combined-", StringComparison.OrdinalIgnoreCase)) name = name.Substring("combined-".Length);
            return name.Length == 64 && name.All(Uri.IsHexDigit);
        }

        private static string CreatePanelFallback(Project project, MacroGeometry geometry, int[] variants)
        {
            string folder = PanelMacroFolder(project);
            Directory.CreateDirectory(folder);
            string key = String.Format(CultureInfo.InvariantCulture, "panel-vector-v1|{0}|{1}|{2:R}|{3:R}|{4}|{5}",
                typeof(WindowMacro).Assembly.FullName, geometry.Category, geometry.Width, geometry.Height,
                geometry.Poles, geometry.PortCount);
            string file;
            using (var sha = SHA256.Create())
                file = Path.Combine(folder, BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-", "") + ".ema");
            if (HealthyPanelMacro(file, variants, PathMap.SubstitutePath, null)) return file;
            var required = new SortedSet<int>(variants);
            // Builders can hydrate pages individually. Keep earlier variant bindings valid on subsequent calls.
            if (File.Exists(file))
                for (int variant = 0; variant < 16; variant++)
                    if (HasMacroVariant(file, "6", variant)) required.Add(variant);
            string staged = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".ema");
            var page = new Page();
            try
            {
                page.Create(project, DocumentTypeManager.DocumentType.PanelLayout, new PagePropertyList());
                page.Properties.PAGE_SCALE = 1;
                var placements = EplanApiToolkit.RenderDxfGeometry(page, MacroEntities(geometry), new PointD(0, 0), 1).ToArray();
                var type = WindowMacro.Enums.RepresentationType.ArticlePlacement;
                var description = new MultiLangString();
                description.AddString(ISOCode.Language.L___, geometry.Label);
                foreach (int variant in required)
                    using (var macro = new WindowMacro())
                        macro.Create(staged, type, variant, placements, description, new PointD(0, 0));
                CleanGeneratedMacro(staged);
                foreach (int variant in required)
                    using (var check = new WindowMacro())
                    {
                        check.Open(staged, project, type, variant, false);
                        if (check.RepresentationType != type || check.Objects.Length != placements.Length ||
                            Math.Abs(check.Size.X - geometry.Width) > .01 || Math.Abs(check.Size.Y - geometry.Height) > .01)
                            throw new InvalidDataException("Generated panel macro failed native variant or size readback.");
                    }
                if (!HealthyPanelMacro(staged, required, PathMap.SubstitutePath, null))
                    throw new InvalidDataException("Generated panel macro failed its vector and image checks.");
                PublishFile(staged, file);
                return file;
            }
            finally
            {
                try { if (page.IsValid) page.Remove(); }
                finally { if (File.Exists(staged)) File.Delete(staged); }
            }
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
            var state = GetPanelArticleState(project);
            if (!state.projectArticlesPoisoned)
            {
                try
                {
                    foreach (var item in project.Articles)
                    {
                        if (item != null && item.IsValid)
                            state.handles[ArticleIdentity(item.PartNr, item.VariantNr)] = item;
                    }
                }
                catch (InvalidHandleException)
                {
                    // EPLAN 2027 can expose deleted internal handles through Project.Articles after LoadFromMasterdata
                    // until the enclosing transaction commits; reuse the cached live handles for this project.
                    state.projectArticlesPoisoned = true;
                }
                catch (BaseException)
                {
                    state.projectArticlesPoisoned = true;
                }
            }
            return state.handles.Where(kv => kv.Value != null && kv.Value.IsValid)
                .ToDictionary(kv => kv.Key, kv => kv.Value, ArticleIdentityComparer);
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
            var dirMacros = Enumerable.Empty<string>();
            if (macroDirectory != null)
            {
                string suffix = variant == "1" ? "" : "-" + variant;
                var stems = new[] { number, order }.Where(name => name != null).ToList();
                if (number != null)
                {
                    int dot = number.IndexOf('.');
                    if (dot > 0 && dot < number.Length - 1) stems.Add(number.Substring(dot + 1));
                }
                dirMacros = stems.Distinct(ArticleIdentityComparer)
                    .Select(name => name + suffix + ".ema")
                    .Where(name => name == Path.GetFileName(name) &&
                        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                    .Select(name => Path.Combine(macroDirectory, name));
            }
            var groupMacros = sources.SelectMany(row => new[]
                {
                    ArticleText(row, "panelMacroPath"),
                    ArticleText(row, "groupSymbolMacroPath"),
                    ArticleText(row, "macroPath"),
                    ArticleText(row, "schematicMacroPath")
                }).Concat(dirMacros);
            var schematicMacros = sources.SelectMany(row => new[]
                {
                    ArticleText(row, "schematicMacroPath"),
                    ArticleText(row, "macroPath"),
                    ArticleText(row, "panelMacroPath"),
                    ArticleText(row, "groupSymbolMacroPath")
                }).Concat(dirMacros);
            return new ArticleMetadata
            {
                typeNumber = type ?? order, orderNumber = order,
                width = dimensions.Select(row => ArticleDimension(row, "width")).FirstOrDefault(value => value > 0),
                height = dimensions.Select(row => ArticleDimension(row, "height")).FirstOrDefault(value => value > 0),
                depth = dimensions.Select(row => ArticleDimension(row, "depth")).FirstOrDefault(value => value > 0),
                groupSymbolMacro = groupMacros.Where(path => path != null).Distinct(ArticleIdentityComparer).FirstOrDefault(IsRt6ArticleMacro),
                primaryMacro = schematicMacros.Where(path => path != null).Distinct(ArticleIdentityComparer).FirstOrDefault(IsRt1ArticleMacro)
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

        private static bool IsRt1ArticleMacro(string path)
        {
            if (String.IsNullOrWhiteSpace(path) ||
                !String.Equals(Path.GetExtension(path), ".ema", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                return false;
            try
            {
                var doc = new XmlDocument();
                doc.XmlResolver = null;
                using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                    doc.Load(reader);
                var root = doc.DocumentElement;
                if (root == null || root.LocalName != "EplanPxfRoot" ||
                    (root.HasAttribute("Type") && root.GetAttribute("Type") != "WindowMacro"))
                    return false;
                foreach (XmlNode child in root.ChildNodes)
                {
                    var elem = child as XmlElement;
                    if (elem == null || elem.LocalName != "MacroVariant" || elem.GetAttribute("MacroFuncType") != "1")
                        continue;
                    if (HasSchematicVariantContent(elem))
                        return true;
                }
                return false;
            }
            catch (XmlException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static bool HasSchematicVariantContent(XmlElement parent)
        {
            foreach (XmlNode child in parent.ChildNodes)
            {
                var elem = child as XmlElement;
                if (elem == null) continue;
                string name = elem.LocalName;
                if (name.Length >= 2 && name[0] == 'O' && !String.Equals(name, "O4", StringComparison.Ordinal))
                {
                    bool allDigits = true;
                    for (int i = 1; i < name.Length; i++)
                    {
                        if (!Char.IsDigit(name[i])) { allDigits = false; break; }
                    }
                    if (allDigits) return true;
                }
                if (elem.HasChildNodes && HasSchematicVariantContent(elem))
                    return true;
            }
            return false;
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
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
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
                groupSymbolMacro = ArticleString(properties.ARTICLE_GROUPSYMBOLMACRO),
                primaryMacro = ArticleString(properties.ARTICLE_MACRO)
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
                groupSymbolMacro = String.IsNullOrWhiteSpace(existing.groupSymbolMacro) ? candidates.groupSymbolMacro : null,
                primaryMacro = String.IsNullOrWhiteSpace(existing.primaryMacro) ? candidates.primaryMacro : null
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
                    ArticleIdentityComparer.Equals(actual.groupSymbolMacro, expected.groupSymbolMacro)) &&
                (String.IsNullOrWhiteSpace(expected.primaryMacro) ||
                    ArticleIdentityComparer.Equals(actual.primaryMacro, expected.primaryMacro));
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
            if (values.primaryMacro != null) properties.ARTICLE_MACRO = values.primaryMacro;
        }
    }
}
