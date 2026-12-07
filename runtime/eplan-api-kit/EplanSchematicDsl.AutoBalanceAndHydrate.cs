using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.MasterData;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        /// <summary>
        /// Options controlling cross-page interruption star auto-balancing.
        /// </summary>
        public sealed class InterruptionBalanceOptions
        {
            public InterruptionBalanceOptions()
            {
                ThrowOnUnpaired = false;
                ExcludeReportPages = true;
                PreferredSourcePageBands = new[]
                {
                    10, 49,
                    600, 699,
                    100, 199
                };
            }

            public bool ThrowOnUnpaired { get; set; }
            public bool ExcludeReportPages { get; set; }

            /// <summary>
            /// Flat [min0, max0, min1, max1, ...] inclusive local page-counter bands in priority order.
            /// Defaults to power (10..49), safety (600..699), and PLC/network (100..199).
            /// </summary>
            public int[] PreferredSourcePageBands { get; set; }
        }

        /// <summary>
        /// Summary for one same-name interruption point group after balancing.
        /// </summary>
        public sealed class InterruptionGroupSummary
        {
            public InterruptionGroupSummary()
            {
                Pages = new string[0];
            }

            public string Name { get; set; }
            public int TotalCount { get; set; }
            public string Mode { get; set; }
            public string StarSourcePage { get; set; }
            public string[] Pages { get; set; }
        }

        /// <summary>
        /// Aggregate report returned by <see cref="AutoBalanceInterruptionStars"/>.
        /// </summary>
        public sealed class InterruptionBalanceReport
        {
            public InterruptionBalanceReport()
            {
                UnpairedNames = new string[0];
                Groups = new InterruptionGroupSummary[0];
            }

            public int TotalGroups { get; set; }
            public int PointToPointGroups { get; set; }
            public int StarGroups { get; set; }
            public int ModifiedCount { get; set; }
            public string[] UnpairedNames { get; set; }
            public InterruptionGroupSummary[] Groups { get; set; }
        }

        /// <summary>
        /// Pure-data candidate describing one interruption placement for deterministic star selection.
        /// </summary>
        public sealed class InterruptionPointCandidate
        {
            public InterruptionPointCandidate()
            {
                PageCounter = -1;
            }

            public string Name { get; set; }
            public string PageName { get; set; }
            public int PageCounter { get; set; }
            public double X { get; set; }
            public double Y { get; set; }
            public bool IsStarSource { get; set; }
            public bool IsPreferredSource { get; set; }
        }

        /// <summary>
        /// Pure-data decision produced by <see cref="PlanInterruptionStarSelection"/>.
        /// </summary>
        public sealed class InterruptionStarDecision
        {
            public InterruptionStarDecision()
            {
                Mode = "unpaired";
                SelectedSourceIndex = -1;
                DesiredStarSource = new bool[0];
            }

            public string Name { get; set; }
            public string Mode { get; set; }
            public int SelectedSourceIndex { get; set; }
            public bool[] DesiredStarSource { get; set; }
        }

        /// <summary>
        /// Normalized part record parsed from <c>resolve_parts.py</c> JSON output.
        /// </summary>
        public sealed class ResolvedPartRecord
        {
            public ResolvedPartRecord()
            {
                Variant = "1";
            }

            public string PartNumber { get; set; }
            public string Variant { get; set; }
            public string OrderNumber { get; set; }
            public string TypeNumber { get; set; }
            public string Description { get; set; }
            public string Source { get; set; }
            public double WidthMm { get; set; }
            public double HeightMm { get; set; }
            public double DepthMm { get; set; }
            public string MacroPath { get; set; }
            public string GroupSymbolMacroPath { get; set; }
            public bool RequiresUserDecision { get; set; }
        }

        /// <summary>
        /// Options controlling project-local article hydration from resolved part records.
        /// </summary>
        public sealed class HydrateOptions
        {
            public HydrateOptions()
            {
                OverwriteExistingDimensions = false;
                BindMacros = true;
                ThrowOnNeedsUserDecision = true;
            }

            public string BaseDirectory { get; set; }
            public bool OverwriteExistingDimensions { get; set; }
            public bool BindMacros { get; set; }
            public string MacroDirectory { get; set; }
            public bool ThrowOnNeedsUserDecision { get; set; }
        }

        /// <summary>
        /// Summary report returned by <see cref="HydrateFromResolvedParts"/> and <see cref="HydrateFromRecords"/>.
        /// </summary>
        public sealed class HydrateReport
        {
            public HydrateReport()
            {
                SkippedMissingMacros = new string[0];
                PartNumbers = new string[0];
                BySource = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                NeedsUserDecisionParts = new List<string>();
            }

            public int TotalRecords { get; set; }
            public int HydratedCount { get; set; }
            public int CreatedCount { get; set; }
            public int UpdatedCount { get; set; }
            public int MacrosBound { get; set; }
            public int NeedsUserDecisionCount { get; set; }
            public IList<string> NeedsUserDecisionParts { get; set; }
            public string[] SkippedMissingMacros { get; set; }
            public string[] PartNumbers { get; set; }
            public Dictionary<string, int> BySource { get; set; }
        }

        /// <summary>
        /// Registers an interruption point as the preferred star source when its name appears 3 or more times.
        /// </summary>
        public static void MarkPreferredStarSource(InterruptionPoint point)
        {
            AutoBalanceAndHydrateCore.MarkPreferredStarSource(point);
        }

        /// <summary>
        /// Clears any preferred star-source registrations previously recorded for the specified project.
        /// </summary>
        public static void ClearPreferredStarSources(Project project)
        {
            AutoBalanceAndHydrateCore.ClearPreferredStarSources(project);
        }

        /// <summary>
        /// Clears static interruption star registry entries cached for the specified project.
        /// </summary>
        public static void ClearInterruptionStarRegistry(Project project)
        {
            AutoBalanceAndHydrateCore.ClearPreferredStarSources(project);
        }

        /// <summary>
        /// Pure deterministic planner for one same-name interruption group.
        /// </summary>
        public static InterruptionStarDecision PlanInterruptionStarSelection(
            IList<InterruptionPointCandidate> candidates,
            InterruptionBalanceOptions options = null)
        {
            return AutoBalanceAndHydrateCore.PlanInterruptionStarSelection(candidates, options);
        }

        /// <summary>
        /// Scans all valid interruption points in the project and enforces EPLAN star-source topology:
        /// Count == 1 recorded as unpaired (optionally throws), Count == 2 sets IsStarSource = false on both,
        /// Count &gt;= 3 elects exactly one deterministic star source and clears all other points in the group.
        /// </summary>
        public static InterruptionBalanceReport AutoBalanceInterruptionStars(
            Project project,
            InterruptionBalanceOptions options = null)
        {
            return AutoBalanceAndHydrateCore.AutoBalanceInterruptionStars(project, options);
        }

        /// <summary>
        /// Parses the JSON output produced by <c>scripts/resolve_parts.py</c> (as well as compatible
        /// <c>items</c>/<c>results</c>/<c>parts</c> or bare-array formats) into normalized part records.
        /// </summary>
        public static ResolvedPartRecord[] ParseResolvedPartsJson(string jsonText, string baseDirectory = null)
        {
            return AutoBalanceAndHydrateCore.ParseResolvedPartsJson(jsonText, baseDirectory);
        }

        /// <summary>
        /// Reads a <c>resolved-parts.json</c> file emitted by <c>scripts/resolve_parts.py</c> and hydrates
        /// all resolved project-local articles (dimensions, order/type numbers, description, and verified 2D macros).
        /// </summary>
        public static HydrateReport HydrateFromResolvedParts(
            Project project,
            string resolvedPartsJsonPath,
            HydrateOptions options = null)
        {
            return AutoBalanceAndHydrateCore.HydrateFromResolvedParts(project, resolvedPartsJsonPath, options);
        }

        /// <summary>
        /// Hydrates project-local articles directly from normalized <see cref="ResolvedPartRecord"/> entries.
        /// </summary>
        public static HydrateReport HydrateFromRecords(
            Project project,
            IEnumerable<ResolvedPartRecord> records,
            HydrateOptions options = null)
        {
            return AutoBalanceAndHydrateCore.HydrateFromRecords(project, records, options);
        }

        private static class AutoBalanceAndHydrateCore
        {
            private const double DimensionTolerance = 0.0001;
            private const double CoordinateTolerance = 1e-6;

            private static readonly Regex CounterNumberRegex = new Regex(
                @"^(?<number>[0-9]+)(?:[.\-_A-Za-z].*)?$",
                RegexOptions.CultureInvariant);

            private static readonly HashSet<string> FailedStatuses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "failed",
                "error",
                "unresolved",
                "unmatched",
                "not_found",
                "notfound",
                "skipped",
                "excluded"
            };

            private sealed class PreferredRegistry
            {
                public readonly ConditionalWeakTable<InterruptionPoint, object> DirectRefs =
                    new ConditionalWeakTable<InterruptionPoint, object>();
                public readonly HashSet<string> ObjectIds = new HashSet<string>(StringComparer.Ordinal);
                public readonly HashSet<string> FallbackKeys = new HashSet<string>(StringComparer.Ordinal);
            }

            private sealed class ScannedInterruption
            {
                public InterruptionPoint Point;
                public string Name;
                public string PageName;
                public int PageCounter;
                public double X;
                public double Y;
                public bool IsStarSource;
                public bool IsPreferredSource;
            }

            private static readonly object RegistryLock = new object();
            private static readonly ConditionalWeakTable<Project, PreferredRegistry> ProjectRegistries =
                new ConditionalWeakTable<Project, PreferredRegistry>();
            private static readonly Dictionary<string, PreferredRegistry> KeyedRegistries =
                new Dictionary<string, PreferredRegistry>(StringComparer.OrdinalIgnoreCase);
            private static readonly ConditionalWeakTable<InterruptionPoint, object> DetachedDirectRefs =
                new ConditionalWeakTable<InterruptionPoint, object>();
            private static readonly object MarkerToken = new object();

            private static string ResolveProjectKey(Project project)
            {
                if (project == null) return null;
                string[] propertyNames = new[] { "ProjectLinkFilePath", "ProjectFullName" };
                for (int i = 0; i < propertyNames.Length; i++)
                {
                    try
                    {
                        var prop = project.GetType().GetProperty(propertyNames[i]);
                        if (prop == null) continue;
                        string raw = prop.GetValue(project, null) as string;
                        if (!String.IsNullOrWhiteSpace(raw))
                        {
                            try { return Path.GetFullPath(raw.Trim()); }
                            catch (ArgumentException) { return raw.Trim(); }
                            catch (NotSupportedException) { return raw.Trim(); }
                            catch (PathTooLongException) { return raw.Trim(); }
                        }
                    }
                    catch (BaseException) { }
                    catch (InvalidOperationException) { }
                    catch (ArgumentException) { }
                    catch (System.Reflection.TargetInvocationException) { }
                }
                return null;
            }

            private static PreferredRegistry GetOrCreateRegistry(Project project)
            {
                string key = ResolveProjectKey(project);
                if (!String.IsNullOrEmpty(key))
                {
                    lock (RegistryLock)
                    {
                        PreferredRegistry registry;
                        if (!KeyedRegistries.TryGetValue(key, out registry))
                        {
                            registry = new PreferredRegistry();
                            KeyedRegistries[key] = registry;
                        }
                        return registry;
                    }
                }
                return ProjectRegistries.GetOrCreateValue(project);
            }

            private static PreferredRegistry TryGetRegistry(Project project)
            {
                string key = ResolveProjectKey(project);
                if (!String.IsNullOrEmpty(key))
                {
                    lock (RegistryLock)
                    {
                        PreferredRegistry registry;
                        if (KeyedRegistries.TryGetValue(key, out registry))
                            return registry;
                    }
                }
                PreferredRegistry weakRegistry;
                return ProjectRegistries.TryGetValue(project, out weakRegistry) ? weakRegistry : null;
            }

            private static string SafeObjectId(InterruptionPoint point)
            {
                try
                {
                    long id = Convert.ToInt64(point.ObjectIdentifier, CultureInfo.InvariantCulture);
                    return id != 0 ? id.ToString(CultureInfo.InvariantCulture) : null;
                }
                catch (BaseException) { return null; }
                catch (InvalidCastException) { return null; }
                catch (FormatException) { return null; }
                catch (OverflowException) { return null; }
            }

            private static string MakeFallbackKey(string pageName, PointD location, string name)
            {
                return String.Format(
                    CultureInfo.InvariantCulture,
                    "{0}\0{1:F2}\0{2:F2}\0{3}",
                    pageName ?? "",
                    Double.IsNaN(location.X) || Double.IsInfinity(location.X) ? 0.0 : location.X,
                    Double.IsNaN(location.Y) || Double.IsInfinity(location.Y) ? 0.0 : location.Y,
                    name ?? "");
            }

            private static void RegisterWeakPoint(ConditionalWeakTable<InterruptionPoint, object> table, InterruptionPoint point)
            {
                object existing;
                if (!table.TryGetValue(point, out existing))
                    table.Add(point, MarkerToken);
            }

            private static Project ResolvePointProject(InterruptionPoint point)
            {
                Project project = null;
                try { project = point.Project; }
                catch (BaseException) { project = null; }
                if (project == null && point.Page != null)
                {
                    try { project = point.Page.Project; }
                    catch (BaseException) { project = null; }
                }
                return project;
            }

            internal static void MarkPreferredStarSource(InterruptionPoint point)
            {
                if (point == null) throw new ArgumentNullException("point");
                if (!point.IsValid) throw new ArgumentException("Interruption point is not valid.", "point");

                Project project = ResolvePointProject(point);
                if (project == null)
                {
                    lock (RegistryLock)
                    {
                        RegisterWeakPoint(DetachedDirectRefs, point);
                    }
                    return;
                }

                PreferredRegistry registry = GetOrCreateRegistry(project);
                string pageName = point.Page != null ? (point.Page.Name ?? "") : "";
                string objectId = SafeObjectId(point);
                string fallbackKey = MakeFallbackKey(pageName, point.Location, point.Name);
                lock (RegistryLock)
                {
                    RegisterWeakPoint(registry.DirectRefs, point);
                    if (objectId != null)
                        registry.ObjectIds.Add(objectId);
                    registry.FallbackKeys.Add(fallbackKey);
                }
            }

            internal static void ClearPreferredStarSources(Project project)
            {
                if (project == null) return;
                string key = ResolveProjectKey(project);
                lock (RegistryLock)
                {
                    if (!String.IsNullOrEmpty(key))
                        KeyedRegistries.Remove(key);
                    ProjectRegistries.Remove(project);
                }
            }

            private static bool IsMarkedPreferred(Project project, InterruptionPoint point, string pageName)
            {
                object marker;
                lock (RegistryLock)
                {
                    if (DetachedDirectRefs.TryGetValue(point, out marker))
                        return true;
                }

                PreferredRegistry registry = TryGetRegistry(project);
                if (registry == null) return false;

                string objectId = SafeObjectId(point);
                string fallbackKey = MakeFallbackKey(pageName, point.Location, point.Name);
                lock (RegistryLock)
                {
                    if (registry.DirectRefs.TryGetValue(point, out marker))
                        return true;
                    if (objectId != null && registry.ObjectIds.Contains(objectId))
                        return true;
                    return registry.FallbackKeys.Contains(fallbackKey);
                }
            }

            private static int[] ValidateBands(int[] bands)
            {
                if (bands == null || bands.Length == 0)
                    return new int[0];
                if ((bands.Length % 2) != 0)
                    throw new ArgumentException(
                        "PreferredSourcePageBands must contain an even number of inclusive [min, max] page-number pairs.",
                        "options");
                for (int i = 0; i < bands.Length; i += 2)
                {
                    if (bands[i] > bands[i + 1])
                        throw new ArgumentException(
                            String.Format(
                                CultureInfo.InvariantCulture,
                                "Invalid PreferredSourcePageBands range [{0}..{1}]: minimum must be <= maximum.",
                                bands[i],
                                bands[i + 1]),
                            "options");
                }
                return bands;
            }

            private static int GetBandRank(int pageCounter, int[] bands)
            {
                if (pageCounter < 0 || bands == null || bands.Length == 0)
                    return Int32.MaxValue;
                for (int i = 0; i < bands.Length; i += 2)
                {
                    if (pageCounter >= bands[i] && pageCounter <= bands[i + 1])
                        return i / 2;
                }
                return Int32.MaxValue;
            }

            private static int ParsePageCounterFromText(string raw)
            {
                if (String.IsNullOrWhiteSpace(raw)) return -1;
                Match match = CounterNumberRegex.Match(raw.Trim());
                int parsed;
                if (match.Success &&
                    Int32.TryParse(match.Groups["number"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out parsed))
                    return parsed;
                return -1;
            }

            private static int ParsePageCounterFromPageName(string pageName)
            {
                if (String.IsNullOrWhiteSpace(pageName)) return -1;
                int slash = pageName.LastIndexOf('/');
                if (slash >= 0 && slash + 1 < pageName.Length)
                    return ParsePageCounterFromText(pageName.Substring(slash + 1));
                return ParsePageCounterFromText(pageName);
            }

            private static int ParsePageCounter(Page page)
            {
                string pageName = page.Name ?? "";
                int slash = pageName.LastIndexOf('/');
                if (slash >= 0 && slash + 1 < pageName.Length)
                {
                    int fromSlash = ParsePageCounterFromText(pageName.Substring(slash + 1));
                    if (fromSlash >= 0) return fromSlash;
                }
                string counterProp = SafeReadPageCounter(page);
                int fromProp = ParsePageCounterFromText(counterProp);
                if (fromProp >= 0) return fromProp;
                return ParsePageCounterFromText(pageName);
            }

            private static string SafeReadPageCounter(Page page)
            {
                try
                {
                    if (page == null || page.Properties == null) return "";
                    return ReadPropertyString(page.Properties.PAGE_COUNTER);
                }
                catch (EmptyPropertyException) { return ""; }
                catch (PropertyNotFoundException) { return ""; }
                catch (BaseException) { return ""; }
                catch (NullReferenceException) { return ""; }
            }

            private static bool HasReportBlock(Page page)
            {
                try { return page.ReportBlock != null; }
                catch (BaseException) { return false; }
            }

            private static int CompareCoord(double a, double b)
            {
                double va = Double.IsNaN(a) || Double.IsInfinity(a) ? Double.MaxValue : a;
                double vb = Double.IsNaN(b) || Double.IsInfinity(b) ? Double.MaxValue : b;
                if (Math.Abs(va - vb) <= CoordinateTolerance) return 0;
                return va.CompareTo(vb);
            }

            private static int CompareDeterministic(
                int pageA, string nameA, double xA, double yA, int indexA,
                int pageB, string nameB, double xB, double yB, int indexB)
            {
                int sortPageA = pageA >= 0 ? pageA : Int32.MaxValue;
                int sortPageB = pageB >= 0 ? pageB : Int32.MaxValue;
                int cmp = sortPageA.CompareTo(sortPageB);
                if (cmp != 0) return cmp;
                cmp = StringComparer.Ordinal.Compare(nameA ?? "", nameB ?? "");
                if (cmp != 0) return cmp;
                cmp = CompareCoord(xA, xB);
                if (cmp != 0) return cmp;
                cmp = CompareCoord(yA, yB);
                if (cmp != 0) return cmp;
                return indexA.CompareTo(indexB);
            }

            private static int PickBestIndex(
                IList<int> indices,
                IList<InterruptionPointCandidate> candidates,
                int[] effectiveCounters,
                int[] bandRanks,
                bool useBandRank)
            {
                int best = indices[0];
                for (int i = 1; i < indices.Count; i++)
                {
                    int cur = indices[i];
                    int cmp = 0;
                    if (useBandRank)
                        cmp = bandRanks[cur].CompareTo(bandRanks[best]);
                    if (cmp == 0)
                    {
                        InterruptionPointCandidate a = candidates[cur];
                        InterruptionPointCandidate b = candidates[best];
                        cmp = CompareDeterministic(
                            effectiveCounters[cur], a.PageName, a.X, a.Y, cur,
                            effectiveCounters[best], b.PageName, b.X, b.Y, best);
                    }
                    if (cmp < 0)
                        best = cur;
                }
                return best;
            }

            internal static InterruptionStarDecision PlanInterruptionStarSelection(
                IList<InterruptionPointCandidate> candidates,
                InterruptionBalanceOptions options)
            {
                if (candidates == null) throw new ArgumentNullException("candidates");
                InterruptionBalanceOptions opts = options ?? new InterruptionBalanceOptions();
                int[] bands = ValidateBands(opts.PreferredSourcePageBands);

                if (candidates.Count == 0)
                {
                    return new InterruptionStarDecision
                    {
                        Name = "",
                        Mode = "empty",
                        SelectedSourceIndex = -1,
                        DesiredStarSource = new bool[0]
                    };
                }

                for (int i = 0; i < candidates.Count; i++)
                {
                    if (candidates[i] == null)
                        throw new ArgumentException("Candidate entries cannot be null.", "candidates");
                }

                string groupName = candidates[0].Name ?? "";
                if (candidates.Count == 1)
                {
                    return new InterruptionStarDecision
                    {
                        Name = groupName,
                        Mode = "unpaired",
                        SelectedSourceIndex = -1,
                        DesiredStarSource = new[] { candidates[0].IsStarSource }
                    };
                }

                if (candidates.Count == 2)
                {
                    return new InterruptionStarDecision
                    {
                        Name = groupName,
                        Mode = "point-to-point",
                        SelectedSourceIndex = -1,
                        DesiredStarSource = new[] { false, false }
                    };
                }

                int count = candidates.Count;
                var effectiveCounters = new int[count];
                var bandRanks = new int[count];
                var preferredIndices = new List<int>();
                var existingStarIndices = new List<int>();
                var bandIndices = new List<int>();
                var allIndices = new List<int>(count);

                for (int i = 0; i < count; i++)
                {
                    InterruptionPointCandidate c = candidates[i];
                    int counter = c.PageCounter >= 0 ? c.PageCounter : ParsePageCounterFromPageName(c.PageName);
                    effectiveCounters[i] = counter;
                    int rank = GetBandRank(counter, bands);
                    bandRanks[i] = rank;
                    allIndices.Add(i);
                    if (c.IsPreferredSource) preferredIndices.Add(i);
                    if (c.IsStarSource) existingStarIndices.Add(i);
                    if (rank < Int32.MaxValue) bandIndices.Add(i);
                }

                int winner;
                if (preferredIndices.Count > 0)
                    winner = PickBestIndex(preferredIndices, candidates, effectiveCounters, bandRanks, false);
                else if (existingStarIndices.Count > 0)
                    winner = PickBestIndex(existingStarIndices, candidates, effectiveCounters, bandRanks, false);
                else if (bandIndices.Count > 0)
                    winner = PickBestIndex(bandIndices, candidates, effectiveCounters, bandRanks, true);
                else
                    winner = PickBestIndex(allIndices, candidates, effectiveCounters, bandRanks, false);

                var desired = new bool[count];
                desired[winner] = true;
                return new InterruptionStarDecision
                {
                    Name = groupName,
                    Mode = "star",
                    SelectedSourceIndex = winner,
                    DesiredStarSource = desired
                };
            }

            private static void TrySetStarSourceCrossRefDefaults(InterruptionPoint point)
            {
                try
                {
                    if (point.Properties == null) return;
                    point.Properties.INTERRUPTIONPOINT_SHOWALLCROSSREFERENCES = false;
                    point.Properties.INTERRUPTIONPOINT_SHOWALLCROSSREFERENCEDESTINATIONS = false;
                }
                catch (PropertyNotFoundException) { }
                catch (BaseException) { }
                catch (NullReferenceException) { }
            }

            internal static InterruptionBalanceReport AutoBalanceInterruptionStars(
                Project project,
                InterruptionBalanceOptions options)
            {
                if (project == null) throw new ArgumentNullException("project");
                if (!project.IsValid) throw new ArgumentException("Project is not valid.", "project");
                if (project.IsReadOnly)
                    throw new InvalidOperationException("Project must be writable to auto-balance interruption stars.");

                InterruptionBalanceOptions opts = options ?? new InterruptionBalanceOptions();
                ValidateBands(opts.PreferredSourcePageBands);

                var scanned = new List<ScannedInterruption>();
                Page[] pages = project.Pages;
                if (pages != null)
                {
                    for (int p = 0; p < pages.Length; p++)
                    {
                        Page page = pages[p];
                        if (page == null || !page.IsValid) continue;
                        if (opts.ExcludeReportPages && HasReportBlock(page)) continue;

                        string pageName = page.Name ?? "";
                        int pageCounter = ParsePageCounter(page);
                        Placement[] placements = page.AllPlacements;
                        if (placements == null) continue;

                        for (int k = 0; k < placements.Length; k++)
                        {
                            InterruptionPoint ip = placements[k] as InterruptionPoint;
                            if (ip == null || !ip.IsValid || !ip.IsPlaced) continue;
                            string name = ip.Name;
                            if (String.IsNullOrWhiteSpace(name)) continue;

                            PointD loc = ip.Location;
                            scanned.Add(new ScannedInterruption
                            {
                                Point = ip,
                                Name = name,
                                PageName = pageName,
                                PageCounter = pageCounter,
                                X = loc.X,
                                Y = loc.Y,
                                IsStarSource = ip.IsStarSource,
                                IsPreferredSource = IsMarkedPreferred(project, ip, pageName)
                            });
                        }
                    }
                }

                var grouped = scanned
                    .GroupBy(item => item.Name, StringComparer.Ordinal)
                    .OrderBy(group => group.Key, StringComparer.Ordinal)
                    .ToArray();

                var planned = new List<Tuple<string, List<ScannedInterruption>, InterruptionStarDecision>>(grouped.Length);
                var unpairedDescriptions = new List<string>();
                var unpairedNames = new List<string>();

                for (int g = 0; g < grouped.Length; g++)
                {
                    var group = grouped[g];
                    var items = group.ToList();
                    var candidates = new InterruptionPointCandidate[items.Count];
                    for (int i = 0; i < items.Count; i++)
                    {
                        ScannedInterruption entry = items[i];
                        candidates[i] = new InterruptionPointCandidate
                        {
                            Name = entry.Name,
                            PageName = entry.PageName,
                            PageCounter = entry.PageCounter,
                            X = entry.X,
                            Y = entry.Y,
                            IsStarSource = entry.IsStarSource,
                            IsPreferredSource = entry.IsPreferredSource
                        };
                    }

                    InterruptionStarDecision decision = PlanInterruptionStarSelection(candidates, opts);
                    planned.Add(Tuple.Create(group.Key, items, decision));

                    if (items.Count == 1)
                    {
                        unpairedNames.Add(group.Key);
                        unpairedDescriptions.Add(group.Key + " (" +
                            (String.IsNullOrEmpty(items[0].PageName) ? "<unnamed page>" : items[0].PageName) + ")");
                    }
                }

                if (opts.ThrowOnUnpaired && unpairedDescriptions.Count > 0)
                {
                    throw new InvalidOperationException(String.Format(
                        CultureInfo.InvariantCulture,
                        "Unpaired interruption points found ({0}): {1}.",
                        unpairedDescriptions.Count,
                        String.Join(", ", unpairedDescriptions.ToArray())));
                }

                int pointToPointGroups = 0;
                int starGroups = 0;
                int modifiedCount = 0;
                var summaries = new List<InterruptionGroupSummary>(planned.Count);

                for (int g = 0; g < planned.Count; g++)
                {
                    string name = planned[g].Item1;
                    List<ScannedInterruption> items = planned[g].Item2;
                    InterruptionStarDecision decision = planned[g].Item3;

                    if (items.Count == 2)
                        pointToPointGroups++;
                    else if (items.Count >= 3)
                        starGroups++;

                    if (items.Count >= 2)
                    {
                        for (int i = 0; i < items.Count; i++)
                        {
                            InterruptionPoint point = items[i].Point;
                            bool desired = decision.DesiredStarSource[i];
                            if (point.IsStarSource != desired)
                            {
                                point.IsStarSource = desired;
                                modifiedCount++;
                                if (desired)
                                    TrySetStarSourceCrossRefDefaults(point);
                            }
                        }
                    }

                    string[] distinctPages = items
                        .OrderBy(item => item.PageCounter >= 0 ? item.PageCounter : Int32.MaxValue)
                        .ThenBy(item => item.PageName ?? "", StringComparer.Ordinal)
                        .Select(item => item.PageName ?? "")
                        .Distinct(StringComparer.Ordinal)
                        .ToArray();

                    summaries.Add(new InterruptionGroupSummary
                    {
                        Name = name,
                        TotalCount = items.Count,
                        Mode = decision.Mode,
                        StarSourcePage = decision.SelectedSourceIndex >= 0
                            ? items[decision.SelectedSourceIndex].PageName
                            : null,
                        Pages = distinctPages
                    });
                }

                return new InterruptionBalanceReport
                {
                    TotalGroups = summaries.Count,
                    PointToPointGroups = pointToPointGroups,
                    StarGroups = starGroups,
                    ModifiedCount = modifiedCount,
                    UnpairedNames = unpairedNames.ToArray(),
                    Groups = summaries.ToArray()
                };
            }

            // -----------------------------------------------------------------
            // Part 2: ParseResolvedPartsJson + HydrateFromResolvedParts/Records
            // -----------------------------------------------------------------

            private static bool TryGetCaseInsensitive(IDictionary<string, object> dict, string key, out object value)
            {
                value = null;
                if (dict == null || String.IsNullOrEmpty(key)) return false;
                if (dict.TryGetValue(key, out value)) return true;
                foreach (KeyValuePair<string, object> pair in dict)
                {
                    if (String.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                    {
                        value = pair.Value;
                        return true;
                    }
                }
                return false;
            }

            private static string JsonString(IDictionary<string, object> dict, params string[] keys)
            {
                if (dict == null || keys == null) return null;
                for (int i = 0; i < keys.Length; i++)
                {
                    object raw;
                    if (!TryGetCaseInsensitive(dict, keys[i], out raw) || raw == null) continue;
                    string text = raw as string;
                    if (text == null && (raw is int || raw is long || raw is decimal || raw is double))
                        text = Convert.ToString(raw, CultureInfo.InvariantCulture);
                    if (!String.IsNullOrWhiteSpace(text))
                        return text.Trim();
                }
                return null;
            }

            private static bool? JsonBool(IDictionary<string, object> dict, params string[] keys)
            {
                if (dict == null || keys == null) return null;
                for (int i = 0; i < keys.Length; i++)
                {
                    object raw;
                    if (!TryGetCaseInsensitive(dict, keys[i], out raw) || raw == null) continue;
                    if (raw is bool) return (bool)raw;
                    string text = raw as string;
                    bool parsed;
                    if (text != null && Boolean.TryParse(text.Trim(), out parsed))
                        return parsed;
                }
                return null;
            }

            private static double JsonPositiveDouble(IDictionary<string, object> dict, params string[] keys)
            {
                if (dict == null || keys == null) return 0.0;
                for (int i = 0; i < keys.Length; i++)
                {
                    object raw;
                    if (!TryGetCaseInsensitive(dict, keys[i], out raw) || raw == null) continue;
                    double value;
                    if (raw is double) value = (double)raw;
                    else if (raw is float) value = (float)raw;
                    else if (raw is decimal) value = (double)(decimal)raw;
                    else if (raw is int) value = (int)raw;
                    else if (raw is long) value = (long)raw;
                    else
                    {
                        string text = Convert.ToString(raw, CultureInfo.InvariantCulture);
                        if (String.IsNullOrWhiteSpace(text) ||
                            !Double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                            continue;
                    }
                    if (!Double.IsNaN(value) && !Double.IsInfinity(value) && value > 0.0)
                        return value;
                }
                return 0.0;
            }

            private static IDictionary<string, object> JsonDict(IDictionary<string, object> dict, params string[] keys)
            {
                if (dict == null || keys == null) return null;
                for (int i = 0; i < keys.Length; i++)
                {
                    object raw;
                    if (TryGetCaseInsensitive(dict, keys[i], out raw))
                    {
                        var child = raw as IDictionary<string, object>;
                        if (child != null) return child;
                    }
                }
                return null;
            }

            private static string ResolvePathAgainstBase(string rawPath, string baseDirectory)
            {
                if (String.IsNullOrWhiteSpace(rawPath)) return null;
                string trimmed = rawPath.Trim();
                if (trimmed.StartsWith("$(", StringComparison.Ordinal))
                    return trimmed;
                if (String.IsNullOrWhiteSpace(baseDirectory))
                    return trimmed;
                try
                {
                    if (Path.IsPathRooted(trimmed))
                        return Path.GetFullPath(trimmed);
                    return Path.GetFullPath(Path.Combine(baseDirectory, trimmed));
                }
                catch (ArgumentException) { return trimmed; }
                catch (NotSupportedException) { return trimmed; }
                catch (PathTooLongException) { return trimmed; }
            }

            private static bool IsFailedEntry(IDictionary<string, object> row)
            {
                bool? flag = JsonBool(row, "resolved", "success", "ok");
                if (flag.HasValue && !flag.Value)
                    return true;
                string status = JsonString(row, "status", "resolutionStatus", "matchStatus");
                if (status != null && FailedStatuses.Contains(status))
                    return true;
                return false;
            }

            internal static ResolvedPartRecord[] ParseResolvedPartsJson(string jsonText, string baseDirectory)
            {
                if (String.IsNullOrWhiteSpace(jsonText))
                    throw new ArgumentException("Resolved parts JSON text is required.", "jsonText");

                var serializer = new JavaScriptSerializer
                {
                    MaxJsonLength = Int32.MaxValue,
                    RecursionLimit = 192
                };

                object root;
                try
                {
                    root = serializer.DeserializeObject(jsonText);
                }
                catch (ArgumentException error)
                {
                    throw new InvalidDataException("Invalid resolved parts JSON: " + error.Message, error);
                }
                catch (InvalidOperationException error)
                {
                    throw new InvalidDataException("Invalid resolved parts JSON: " + error.Message, error);
                }

                IList rawItems = root as IList;
                if (rawItems == null)
                {
                    var rootDict = root as IDictionary<string, object>;
                    if (rootDict == null)
                        throw new InvalidDataException("Expected a JSON object or array for resolved parts.");

                    object found = null;
                    bool foundKey = TryGetCaseInsensitive(rootDict, "items", out found) ||
                                    TryGetCaseInsensitive(rootDict, "results", out found) ||
                                    TryGetCaseInsensitive(rootDict, "parts", out found);
                    if (!foundKey)
                        throw new InvalidDataException(
                            "Resolved parts JSON object must contain an 'items', 'results', or 'parts' array.");
                    rawItems = found as IList;
                    if (rawItems == null)
                        throw new InvalidDataException(
                            "The resolved parts collection property must be a JSON array.");
                }

                var parsed = new List<ResolvedPartRecord>(rawItems.Count);
                for (int i = 0; i < rawItems.Count; i++)
                {
                    var row = rawItems[i] as IDictionary<string, object>;
                    if (row == null || IsFailedEntry(row))
                        continue;

                    string identitySource = JsonString(row, "identitySource");
                    string explicitPart = JsonString(row, "partNumber", "partNr", "matchedPartNumber", "articleNumber");
                    string rawSource = JsonString(row, "source", "tier", "resolutionSource", "identitySource");
                    bool? requiresDecisionFlag = JsonBool(row, "requiresUserDecision", "requires_user_decision");
                    bool needsUserDecision =
                        String.Equals(rawSource, "needs_user_decision", StringComparison.OrdinalIgnoreCase) ||
                        (requiresDecisionFlag.HasValue && requiresDecisionFlag.Value);

                    if (!needsUserDecision &&
                        explicitPart == null &&
                        String.Equals(identitySource, "unresolved", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string partNumber = explicitPart ?? JsonString(row, "query", "requestedModel");
                    if (String.IsNullOrWhiteSpace(partNumber))
                        continue;

                    IDictionary<string, object> portal = JsonDict(row, "portal");
                    IDictionary<string, object> dims = JsonDict(row, "dimensionsMm", "dimensions");
                    IDictionary<string, object> portalDims = portal != null ? JsonDict(portal, "dimensionsMm", "dimensions") : null;

                    double width = JsonPositiveDouble(dims, "width", "widthMm");
                    if (width <= 0.0) width = JsonPositiveDouble(row, "widthMm", "width");
                    if (width <= 0.0) width = JsonPositiveDouble(portalDims, "width", "widthMm");

                    double height = JsonPositiveDouble(dims, "height", "heightMm");
                    if (height <= 0.0) height = JsonPositiveDouble(row, "heightMm", "height");
                    if (height <= 0.0) height = JsonPositiveDouble(portalDims, "height", "heightMm");

                    double depth = JsonPositiveDouble(dims, "depth", "depthMm");
                    if (depth <= 0.0) depth = JsonPositiveDouble(row, "depthMm", "depth");
                    if (depth <= 0.0) depth = JsonPositiveDouble(portalDims, "depth", "depthMm");

                    string variant = JsonString(row, "variant", "articleVariant", "variantNr", "variantNumber") ?? "1";
                    string orderNumber = JsonString(row, "orderNumber", "orderNr", "orderNo") ??
                        JsonString(portal, "orderNumber", "orderNr", "orderNo");
                    string typeNumber = JsonString(row, "typeNumber", "typeNr", "typeNo", "model") ??
                        JsonString(portal, "typeNumber", "typeNr", "typeNo");
                    string description = JsonString(row, "description", "descr1", "name", "designation");
                    string source = needsUserDecision && String.IsNullOrWhiteSpace(rawSource)
                        ? "needs_user_decision"
                        : rawSource;
                    string schematicMacroPath = ResolvePathAgainstBase(
                        JsonString(row, "schematicMacroPath"),
                        baseDirectory);
                    string generalMacroPath = ResolvePathAgainstBase(
                        JsonString(row, "macroPath", "macro2dPath", "selectedMacro", "macro", "symbolMacro"),
                        baseDirectory);
                    string macroPath = schematicMacroPath ?? generalMacroPath;
                    string groupSymbolMacroPath = ResolvePathAgainstBase(
                        JsonString(row, "groupSymbolMacroPath", "groupSymbolMacro", "panelMacroPath"),
                        baseDirectory);
                    if (groupSymbolMacroPath == null && schematicMacroPath != null && generalMacroPath != null)
                        groupSymbolMacroPath = generalMacroPath;

                    parsed.Add(new ResolvedPartRecord
                    {
                        PartNumber = partNumber,
                        Variant = variant,
                        OrderNumber = orderNumber,
                        TypeNumber = typeNumber,
                        Description = description,
                        Source = source,
                        WidthMm = width,
                        HeightMm = height,
                        DepthMm = depth,
                        MacroPath = macroPath,
                        GroupSymbolMacroPath = groupSymbolMacroPath,
                        RequiresUserDecision = needsUserDecision
                    });
                }

                return parsed.ToArray();
            }

            internal static HydrateReport HydrateFromResolvedParts(
                Project project,
                string resolvedPartsJsonPath,
                HydrateOptions options)
            {
                if (project == null) throw new ArgumentNullException("project");
                if (!project.IsValid) throw new ArgumentException("Project is not valid.", "project");
                if (project.IsReadOnly)
                    throw new InvalidOperationException("Project must be writable to hydrate project articles.");
                if (String.IsNullOrWhiteSpace(resolvedPartsJsonPath))
                    throw new ArgumentException("Resolved parts JSON path is required.", "resolvedPartsJsonPath");

                string fullPath = Path.GetFullPath(resolvedPartsJsonPath.Trim());
                if (!File.Exists(fullPath))
                    throw new FileNotFoundException("Resolved parts JSON file was not found: " + fullPath, fullPath);

                var effectiveOptions = new HydrateOptions
                {
                    BaseDirectory = options != null && !String.IsNullOrWhiteSpace(options.BaseDirectory)
                        ? options.BaseDirectory
                        : Path.GetDirectoryName(fullPath),
                    OverwriteExistingDimensions = options != null && options.OverwriteExistingDimensions,
                    BindMacros = options == null || options.BindMacros,
                    MacroDirectory = options != null ? options.MacroDirectory : null,
                    ThrowOnNeedsUserDecision = options == null || options.ThrowOnNeedsUserDecision
                };

                string jsonText = File.ReadAllText(fullPath, Encoding.UTF8);
                ResolvedPartRecord[] records = ParseResolvedPartsJson(jsonText, effectiveOptions.BaseDirectory);
                return HydrateFromRecords(project, records, effectiveOptions);
            }

            private static string ArticleKey(string partNumber, string variant)
            {
                return partNumber + "\0" + variant;
            }

            private static string ReadPropertyString(PropertyValue value)
            {
                if (value == null) return "";
                try { return value.IsEmpty ? "" : ((string)value ?? ""); }
                catch (EmptyPropertyException) { return ""; }
                catch (PropertyNotFoundException) { return ""; }
                catch (BaseException) { return ""; }
                catch (InvalidCastException)
                {
                    try { return value.ToString() ?? ""; }
                    catch (BaseException) { return ""; }
                }
            }

            private static double ReadPropertyDouble(PropertyValue value)
            {
                if (value == null) return 0.0;
                try
                {
                    if (value.IsEmpty) return 0.0;
                    double number = (double)value;
                    return Double.IsNaN(number) || Double.IsInfinity(number) ? 0.0 : number;
                }
                catch (EmptyPropertyException) { return 0.0; }
                catch (PropertyNotFoundException) { return 0.0; }
                catch (BaseException) { return 0.0; }
                catch (InvalidCastException) { return 0.0; }
            }

            private static string SafeSubstitutePath(string raw)
            {
                if (String.IsNullOrWhiteSpace(raw)) return null;
                try
                {
                    string expanded = PathMap.SubstitutePath(raw);
                    return String.IsNullOrWhiteSpace(expanded) ? raw : expanded;
                }
                catch (BaseException) { return raw; }
                catch (ApplicationException) { return raw; }
                catch (InvalidOperationException) { return raw; }
                catch (ArgumentException) { return raw; }
            }

            private static bool IsExistingEmaFile(string candidate, out string fullPath)
            {
                fullPath = null;
                if (String.IsNullOrWhiteSpace(candidate)) return false;
                try
                {
                    if (!String.Equals(Path.GetExtension(candidate), ".ema", StringComparison.OrdinalIgnoreCase))
                        return false;
                    string resolved = Path.GetFullPath(candidate);
                    if (!File.Exists(resolved))
                        return false;
                    fullPath = resolved;
                    return true;
                }
                catch (ArgumentException) { return false; }
                catch (NotSupportedException) { return false; }
                catch (PathTooLongException) { return false; }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }

            private static string ResolveExistingEmaPath(string rawPath, string baseDirectory, string macroDirectory)
            {
                if (String.IsNullOrWhiteSpace(rawPath)) return null;
                string trimmed = rawPath.Trim();
                string fullPath;

                string substituted = SafeSubstitutePath(trimmed);
                if (!String.IsNullOrWhiteSpace(substituted) &&
                    substituted.IndexOf("$(", StringComparison.Ordinal) < 0 &&
                    Path.IsPathRooted(substituted) &&
                    IsExistingEmaFile(substituted, out fullPath))
                {
                    return fullPath;
                }

                bool isRooted = false;
                try { isRooted = Path.IsPathRooted(trimmed); }
                catch (ArgumentException) { return null; }

                if (isRooted && IsExistingEmaFile(trimmed, out fullPath))
                    return fullPath;

                if (!isRooted && !String.IsNullOrWhiteSpace(baseDirectory))
                {
                    try
                    {
                        if (IsExistingEmaFile(Path.Combine(baseDirectory, trimmed), out fullPath))
                            return fullPath;
                    }
                    catch (ArgumentException) { }
                }

                if (!String.IsNullOrWhiteSpace(macroDirectory))
                {
                    try
                    {
                        if (!isRooted && IsExistingEmaFile(Path.Combine(macroDirectory, trimmed), out fullPath))
                            return fullPath;
                        string fileName = Path.GetFileName(trimmed);
                        if (!String.IsNullOrWhiteSpace(fileName) &&
                            IsExistingEmaFile(Path.Combine(macroDirectory, fileName), out fullPath))
                            return fullPath;
                    }
                    catch (ArgumentException) { }
                }

                return null;
            }

            private static bool HasMacroFuncType(string path, string funcType)
            {
                if (String.IsNullOrWhiteSpace(path) || String.IsNullOrWhiteSpace(funcType))
                    return false;
                string fullPath;
                if (!IsExistingEmaFile(path, out fullPath))
                    return false;
                try
                {
                    var settings = new XmlReaderSettings
                    {
                        DtdProcessing = DtdProcessing.Prohibit,
                        XmlResolver = null
                    };
                    using (var reader = XmlReader.Create(fullPath, settings))
                    {
                        if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "EplanPxfRoot")
                            return false;
                        while (reader.Read())
                        {
                            if (reader.Depth == 1 && reader.NodeType == XmlNodeType.Element &&
                                reader.LocalName == "MacroVariant" &&
                                String.Equals(reader.GetAttribute("MacroFuncType"), funcType, StringComparison.Ordinal))
                                return true;
                        }
                    }
                    return false;
                }
                catch (XmlException) { return false; }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
                catch (ArgumentException) { return false; }
            }

            private static bool IsExistingFileMissingRt1(string currentValue)
            {
                if (String.IsNullOrWhiteSpace(currentValue))
                    return false;
                string expanded = SafeSubstitutePath(currentValue.Trim());
                if (String.IsNullOrWhiteSpace(expanded) || expanded.IndexOf("$(", StringComparison.Ordinal) >= 0)
                    return false;
                string fullPath;
                if (!IsExistingEmaFile(expanded, out fullPath))
                    return false;
                return !HasMacroFuncType(fullPath, "1") && HasMacroFuncType(fullPath, "6");
            }

            private static string FindFallbackMacroInDirectory(
                string macroDirectory,
                string partNumber,
                string orderNumber,
                string variant,
                string requiredFuncType = null)
            {
                if (String.IsNullOrWhiteSpace(macroDirectory) || !Directory.Exists(macroDirectory))
                    return null;
                string suffix = String.Equals(variant, "1", StringComparison.OrdinalIgnoreCase) ? "" : "-" + variant;
                var stems = new List<string>();
                if (!String.IsNullOrWhiteSpace(partNumber))
                    stems.Add(partNumber.Trim());
                if (!String.IsNullOrWhiteSpace(orderNumber))
                    stems.Add(orderNumber.Trim());
                if (!String.IsNullOrWhiteSpace(partNumber))
                {
                    int dot = partNumber.IndexOf('.');
                    if (dot > 0 && dot < partNumber.Length - 1)
                        stems.Add(partNumber.Substring(dot + 1).Trim());
                }

                char[] invalidChars = Path.GetInvalidFileNameChars();
                var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < stems.Count; i++)
                {
                    string stem = stems[i];
                    if (String.IsNullOrWhiteSpace(stem)) continue;
                    string[] candidateNames = suffix.Length > 0
                        ? new[] { stem + suffix + ".ema", stem + ".ema" }
                        : new[] { stem + ".ema" };
                    for (int c = 0; c < candidateNames.Length; c++)
                    {
                        string candidateName = candidateNames[c];
                        if (!seenNames.Add(candidateName)) continue;
                        if (candidateName.IndexOfAny(invalidChars) >= 0) continue;
                        if (!String.Equals(candidateName, Path.GetFileName(candidateName), StringComparison.Ordinal))
                            continue;
                        string fullPath;
                        if (!IsExistingEmaFile(Path.Combine(macroDirectory, candidateName), out fullPath))
                            continue;
                        if (requiredFuncType != null && !HasMacroFuncType(fullPath, requiredFuncType))
                            continue;
                        return fullPath;
                    }
                }
                return null;
            }

            private static bool IsExistingValidMacroBinding(string currentValue)
            {
                if (String.IsNullOrWhiteSpace(currentValue))
                    return false;
                string trimmed = currentValue.Trim();
                string expanded = SafeSubstitutePath(trimmed);
                if (String.IsNullOrWhiteSpace(expanded))
                    return false;
                if (expanded.IndexOf("$(", StringComparison.Ordinal) >= 0)
                {
                    // Unexpanded EPLAN path variable: preserve rather than clobbering a binding we cannot verify.
                    return trimmed.EndsWith(".ema", StringComparison.OrdinalIgnoreCase);
                }
                string fullPath;
                return IsExistingEmaFile(expanded, out fullPath);
            }

            private static bool IsPositiveFinite(double value)
            {
                return !Double.IsNaN(value) && !Double.IsInfinity(value) && value > 0.0;
            }

            private static bool ApplyDimension(
                double currentValue,
                double candidateValue,
                bool overwriteExisting,
                Action<double> setter)
            {
                if (!IsPositiveFinite(candidateValue))
                    return false;
                bool shouldWrite = currentValue <= 0.0 ||
                    (overwriteExisting && Math.Abs(currentValue - candidateValue) > DimensionTolerance);
                if (!shouldWrite)
                    return false;
                setter(candidateValue);
                return true;
            }

            private static bool TrySetArticleDescription(Article article, string description)
            {
                if (String.IsNullOrWhiteSpace(description)) return false;
                try
                {
                    string existing = ReadPropertyString(article.Properties.ARTICLE_DESCR1);
                    if (!String.IsNullOrWhiteSpace(existing))
                        return false;
                    article.Properties.ARTICLE_DESCR1 = Localized(description.Trim());
                    return true;
                }
                catch (PropertyNotFoundException) { return false; }
                catch (BaseException) { return false; }
                catch (NullReferenceException) { return false; }
            }

            internal static HydrateReport HydrateFromRecords(
                Project project,
                IEnumerable<ResolvedPartRecord> records,
                HydrateOptions options)
            {
                if (project == null) throw new ArgumentNullException("project");
                if (!project.IsValid) throw new ArgumentException("Project is not valid.", "project");
                if (project.IsReadOnly)
                    throw new InvalidOperationException("Project must be writable to hydrate project articles.");
                if (records == null) throw new ArgumentNullException("records");

                HydrateOptions opts = options ?? new HydrateOptions();
                var recordList = records.ToList();

                // Hard gate: scan for parts requiring user decision BEFORE mutating any project articles.
                var needsUserDecisionParts = new List<string>();
                var needsUserDecisionSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int needsUserDecisionCount = 0;
                for (int i = 0; i < recordList.Count; i++)
                {
                    ResolvedPartRecord rec = recordList[i];
                    if (rec == null) continue;
                    bool isPendingDecision = rec.RequiresUserDecision ||
                        String.Equals(rec.Source, "needs_user_decision", StringComparison.OrdinalIgnoreCase);
                    if (!isPendingDecision) continue;
                    needsUserDecisionCount++;
                    string label = !String.IsNullOrWhiteSpace(rec.PartNumber)
                        ? rec.PartNumber.Trim()
                        : (!String.IsNullOrWhiteSpace(rec.OrderNumber) ? rec.OrderNumber.Trim() : "<unnamed>");
                    if (needsUserDecisionSet.Add(label))
                        needsUserDecisionParts.Add(label);
                }

                if (opts.ThrowOnNeedsUserDecision && needsUserDecisionCount > 0)
                {
                    throw new InvalidOperationException(
                        "MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED: resolved-parts.json contains parts requiring user decision before drawing: " +
                        String.Join(", ", needsUserDecisionParts.ToArray()) + ".");
                }

                var existingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Article[] existingArticles = EplanProjectCli.SafeProjectArticles(project);
                if (existingArticles != null)
                {
                    for (int i = 0; i < existingArticles.Length; i++)
                    {
                        Article art = existingArticles[i];
                        if (art == null || !art.IsValid || String.IsNullOrWhiteSpace(art.PartNr)) continue;
                        string normVar = String.IsNullOrWhiteSpace(art.VariantNr) ? "1" : art.VariantNr.Trim();
                        existingKeys.Add(ArticleKey(art.PartNr.Trim(), normVar));
                    }
                }

                var createdKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var updatedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var macroBoundKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var seenPartNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var partNumbers = new List<string>();
                var skippedMacroSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var skippedMissingMacros = new List<string>();
                var bySource = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < recordList.Count; i++)
                {
                    ResolvedPartRecord rec = recordList[i];
                    if (rec == null || String.IsNullOrWhiteSpace(rec.PartNumber))
                        continue;

                    string partNr = rec.PartNumber.Trim();
                    string variant = String.IsNullOrWhiteSpace(rec.Variant) ? "1" : rec.Variant.Trim();
                    string key = ArticleKey(partNr, variant);

                    string sourceKey = String.IsNullOrWhiteSpace(rec.Source) ? "unknown" : rec.Source.Trim();
                    int srcCount;
                    bySource[sourceKey] = bySource.TryGetValue(sourceKey, out srcCount) ? srcCount + 1 : 1;

                    if (rec.RequiresUserDecision ||
                        String.Equals(rec.Source, "needs_user_decision", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    bool existedBefore = existingKeys.Contains(key);
                    Article article = EplanProjectCli.GetOrCreateProjectArticle(project, partNr, variant);
                    existingKeys.Add(key);
                    if (!existedBefore)
                        createdKeys.Add(key);

                    if (seenPartNumbers.Add(partNr))
                        partNumbers.Add(partNr);

                    bool changed = false;
                    var props = article.Properties;

                    changed |= ApplyDimension(
                        ReadPropertyDouble(props.ARTICLE_WIDTH),
                        rec.WidthMm,
                        opts.OverwriteExistingDimensions,
                        v => props.ARTICLE_WIDTH = v);
                    changed |= ApplyDimension(
                        ReadPropertyDouble(props.ARTICLE_HEIGHT),
                        rec.HeightMm,
                        opts.OverwriteExistingDimensions,
                        v => props.ARTICLE_HEIGHT = v);
                    changed |= ApplyDimension(
                        ReadPropertyDouble(props.ARTICLE_DEPTH),
                        rec.DepthMm,
                        opts.OverwriteExistingDimensions,
                        v => props.ARTICLE_DEPTH = v);

                    string orderNr = String.IsNullOrWhiteSpace(rec.OrderNumber) ? null : rec.OrderNumber.Trim();
                    if (orderNr != null && String.IsNullOrWhiteSpace(ReadPropertyString(props.ARTICLE_ORDERNR)))
                    {
                        props.ARTICLE_ORDERNR = orderNr;
                        changed = true;
                    }

                    string typeNr = !String.IsNullOrWhiteSpace(rec.TypeNumber) ? rec.TypeNumber.Trim() : orderNr;
                    if (typeNr != null && String.IsNullOrWhiteSpace(ReadPropertyString(props.ARTICLE_TYPENR)))
                    {
                        props.ARTICLE_TYPENR = typeNr;
                        changed = true;
                    }

                    if (!String.IsNullOrWhiteSpace(rec.Description))
                        changed |= TrySetArticleDescription(article, rec.Description);

                    if (opts.BindMacros)
                    {
                        bool hasExplicitMacro = !String.IsNullOrWhiteSpace(rec.MacroPath);
                        bool hasExplicitGroupMacro = !String.IsNullOrWhiteSpace(rec.GroupSymbolMacroPath);
                        string resolvedMacro = hasExplicitMacro
                            ? ResolveExistingEmaPath(rec.MacroPath, opts.BaseDirectory, opts.MacroDirectory)
                            : null;
                        string resolvedGroupMacro = hasExplicitGroupMacro
                            ? ResolveExistingEmaPath(rec.GroupSymbolMacroPath, opts.BaseDirectory, opts.MacroDirectory)
                            : null;

                        if (hasExplicitMacro && resolvedMacro == null)
                        {
                            string missingEntry = partNr + ": " + rec.MacroPath.Trim();
                            if (skippedMacroSet.Add(missingEntry))
                                skippedMissingMacros.Add(missingEntry);
                        }
                        if (hasExplicitGroupMacro && resolvedGroupMacro == null)
                        {
                            string trimmedGroup = rec.GroupSymbolMacroPath.Trim();
                            string trimmedMacro = hasExplicitMacro ? rec.MacroPath.Trim() : "";
                            if (!String.Equals(trimmedGroup, trimmedMacro, StringComparison.OrdinalIgnoreCase))
                            {
                                string missingEntry = partNr + ": " + trimmedGroup;
                                if (skippedMacroSet.Add(missingEntry))
                                    skippedMissingMacros.Add(missingEntry);
                            }
                        }

                        if (resolvedMacro == null)
                        {
                            // Always probe MacroDirectory for an RT=1 schematic macro even when groupSymbolMacroPath/panelMacroPath is set.
                            resolvedMacro = FindFallbackMacroInDirectory(
                                opts.MacroDirectory, partNr, orderNr, variant, "1");
                            if (resolvedMacro == null && !hasExplicitMacro && !hasExplicitGroupMacro)
                            {
                                resolvedMacro = FindFallbackMacroInDirectory(
                                    opts.MacroDirectory, partNr, orderNr, variant, null);
                            }
                            if (resolvedMacro == null && resolvedGroupMacro != null &&
                                HasMacroFuncType(resolvedGroupMacro, "1"))
                            {
                                resolvedMacro = resolvedGroupMacro;
                            }
                        }

                        string targetPrimary = resolvedMacro;
                        string targetGroup = hasExplicitGroupMacro
                            ? resolvedGroupMacro
                            : (hasExplicitMacro
                                ? resolvedMacro
                                : (FindFallbackMacroInDirectory(opts.MacroDirectory, partNr, orderNr, variant, "6") ?? resolvedMacro));
                        bool boundAny = false;

                        if (targetPrimary != null)
                        {
                            string currentPrimary = ReadPropertyString(props.ARTICLE_MACRO);
                            bool canWritePrimary = !IsExistingValidMacroBinding(currentPrimary) ||
                                (HasMacroFuncType(targetPrimary, "1") && IsExistingFileMissingRt1(currentPrimary));
                            if (canWritePrimary &&
                                !String.Equals(currentPrimary, targetPrimary, StringComparison.OrdinalIgnoreCase))
                            {
                                props.ARTICLE_MACRO = targetPrimary;
                                changed = true;
                                boundAny = true;
                            }
                        }

                        if (targetGroup != null)
                        {
                            string currentGroup = ReadPropertyString(props.ARTICLE_GROUPSYMBOLMACRO);
                            if (!IsExistingValidMacroBinding(currentGroup) &&
                                !String.Equals(currentGroup, targetGroup, StringComparison.OrdinalIgnoreCase))
                            {
                                props.ARTICLE_GROUPSYMBOLMACRO = targetGroup;
                                changed = true;
                                boundAny = true;
                            }
                        }

                        if (boundAny)
                            macroBoundKeys.Add(key);
                    }

                    if (changed && !createdKeys.Contains(key))
                        updatedKeys.Add(key);
                }

                return new HydrateReport
                {
                    TotalRecords = recordList.Count,
                    HydratedCount = createdKeys.Count + updatedKeys.Count,
                    CreatedCount = createdKeys.Count,
                    UpdatedCount = updatedKeys.Count,
                    MacrosBound = macroBoundKeys.Count,
                    NeedsUserDecisionCount = needsUserDecisionCount,
                    NeedsUserDecisionParts = needsUserDecisionParts,
                    SkippedMissingMacros = skippedMissingMacros.ToArray(),
                    PartNumbers = partNumbers.ToArray(),
                    BySource = bySource
                };
            }
        }
    }
}
