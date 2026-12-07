using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;
using System.Threading;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.HEServices;
using G = Eplan.EplApi.DataModel.Graphics;
using DocumentType = Eplan.EplApi.DataModel.DocumentTypeManager.DocumentType;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        /// <summary>Specification of one EPLAN standard report type, its form file, and preferred start page counter.</summary>
        public sealed class ReportFormSpec
        {
            public ReportFormSpec() { }

            public ReportFormSpec(DocumentTypeManager.DocumentType reportType, string formFileName, int startPageCounter)
            {
                ReportType = reportType;
                FormFileName = formFileName;
                StartPageCounter = startPageCounter;
            }

            public DocumentTypeManager.DocumentType ReportType { get; set; }
            public string FormFileName { get; set; }
            public int StartPageCounter { get; set; }
        }

        /// <summary>Configuration for brand-agnostic native EPLAN standard report generation.</summary>
        public sealed class StandardReportsConfig
        {
            public StandardReportsConfig()
            {
                DeliveryMode = "full-release";
                IncludeTitlePage = true;
                IncludeTableOfContents = true;
                IncludePartsSumList = true;
                IncludeConnectionList = false;
                IncludeStructIdentifierOverview = false;
                FormOverrides = new Dictionary<DocumentTypeManager.DocumentType, string>();
                AdditionalFormDirectories = new string[0];
                AutoDiscoverInstalledForms = true;
                ReportBandStart = 900;
                StepPerReportType = 10;
                RefreshTableOfContentsLast = true;
                FailOnMissingRequired = true;
                PruneUnusedArticles = true;
            }

            public string Plant { get; set; }
            public string Location { get; set; }
            public string DeliveryMode { get; set; }
            public bool IncludeTitlePage { get; set; }
            public bool IncludeTableOfContents { get; set; }
            public bool IncludePartsSumList { get; set; }
            public bool IncludeConnectionList { get; set; }
            public bool IncludeStructIdentifierOverview { get; set; }
            public IDictionary<DocumentTypeManager.DocumentType, string> FormOverrides { get; set; }
            public string[] AdditionalFormDirectories { get; set; }
            public bool AutoDiscoverInstalledForms { get; set; }
            public int ReportBandStart { get; set; }
            public int StepPerReportType { get; set; }
            public bool RefreshTableOfContentsLast { get; set; }
            public bool FailOnMissingRequired { get; set; }
            public bool PruneUnusedArticles { get; set; }
            public IList<ReportFormSpec> FormSpecs { get; set; }
        }

        /// <summary>Audit record for one planned or evaluated standard report type.</summary>
        public sealed class StandardReportEntry
        {
            public DocumentTypeManager.DocumentType ReportType { get; set; }
            public string FormUsed { get; set; }
            public string FormSource { get; set; }
            public string StartPage { get; set; }
            public string Status { get; set; }
            public string Detail { get; set; }
        }

        /// <summary>Aggregate verification result returned by <see cref="EnsureStandardReports"/>.</summary>
        public sealed class StandardReportsResult
        {
            public StandardReportsResult()
            {
                RequiredTypes = new string[0];
                GeneratedTypes = new string[0];
                MissingTypes = new string[0];
                Entries = new StandardReportEntry[0];
                Errors = new string[0];
            }

            public bool Passed { get; set; }
            public string DeliveryMode { get; set; }
            public string[] RequiredTypes { get; set; }
            public string[] GeneratedTypes { get; set; }
            public string[] MissingTypes { get; set; }
            public StandardReportEntry[] Entries { get; set; }
            public string[] Errors { get; set; }
        }

        /// <summary>
        /// Returns the official EPLAN form file extension (e.g. ".f02", ".f06", ".f24", ".f26", ".f27")
        /// for a report document type, or null if the document type does not have a mapped form extension.
        /// </summary>
        public static string GetReportFormExtension(DocumentTypeManager.DocumentType type)
        {
            return StandardReportsCore.GetFormExtension(type);
        }

        /// <summary>
        /// Deterministically plans the ordered list of required EPLAN standard report types matching
        /// default-drawing-rules.json deliveryModes. TableOfContents is always ordered LAST so page
        /// numbers reflect every generated report page.
        /// </summary>
        public static DocumentTypeManager.DocumentType[] PlanRequiredReports(
            bool hasTerminals, bool hasCables, bool hasPlc, StandardReportsConfig config = null)
        {
            return StandardReportsCore.PlanRequiredReports(hasTerminals, hasCables, hasPlc, config);
        }

        /// <summary>
        /// Deterministically plans <see cref="ReportFormSpec"/> entries (preferred form file name and
        /// start page counter in the 900+ report band, or page 1 for TitlePage) in generation order
        /// with TableOfContents LAST.
        /// </summary>
        public static ReportFormSpec[] PlanReportFormSpecs(
            bool hasTerminals, bool hasCables, bool hasPlc, StandardReportsConfig config = null)
        {
            return StandardReportsCore.PlanReportFormSpecs(hasTerminals, hasCables, hasPlc, config);
        }

        /// <summary>
        /// Deterministically resolves the best EPLAN form file for a report type.
        /// Priority: (1) explicit overrides, (2) projectForms already embedded in project master data,
        /// (3) AdditionalFormDirectories in searchDirs (preferring STANDARD_* then FXX_001),
        /// (4) installed $(MD_FORMS) directory in searchDirs (preferring FXX_001 or standard ISO/IEC forms).
        /// </summary>
        public static string ResolveBestFormFile(
            DocumentTypeManager.DocumentType type,
            IEnumerable<string> projectForms,
            IEnumerable<string> searchDirs,
            IDictionary<DocumentTypeManager.DocumentType, string> overrides,
            out string source)
        {
            return StandardReportsCore.ResolveBestFormFile(type, projectForms, searchDirs, overrides, out source);
        }

        /// <summary>
        /// Scans project functions, resolves and imports required standard report forms, runs native
        /// EPLAN report generation and missing-block creation cleanly in the 900+ band, refreshes
        /// TableOfContents LAST, and verifies report presence.
        /// </summary>
        public static StandardReportsResult EnsureStandardReports(Project project, StandardReportsConfig config = null)
        {
            return StandardReportsCore.EnsureStandardReports(project, config);
        }

        private static class StandardReportsCore
        {
            private const string DeliveryDesignReview = "design-review";
            private const string DeliveryFullRelease = "full-release";

            private const string SourceOverride = "override";
            private const string SourceProject = "project";
            private const string SourceCustomDir = "customDir";
            private const string SourceInstalledMdForms = "installedMdForms";
            private const string SourceExistingTemplate = "existingTemplate";

            private const string StatusGenerated = "generated";
            private const string StatusUpdated = "updated";
            private const string StatusSkippedNotApplicable = "skipped-not-applicable";
            private const string StatusMissingForm = "missing-form";
            private const string StatusError = "error";

            // Native EPLAN FilterSchemaData for PartsSumList/PartsList:
            // CriteriaType=0 (property), Activ=1, Negation=0, PropDescr=20481;0 (Part number), Operator=5 (not empty).
            // Prevents blank-part-number 0-quantity summary rows for unparted mounting plates / headers.
            private const string BomNonEmptyPartFilterSchemaData = "0|1|0|20481;0|5||0|1|1|0|0|0;0||";

            private static readonly Regex ValidFormFileNamePattern = new Regex(
                @"^[^<>:""/\\|?*\x00-\x1f]+\.f\d{2}$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            private static readonly Regex IsoIecTokenPattern = new Regex(
                @"(?:^|[_-])(?:IEC|ISO)(?:[_.-]|$)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            private static readonly Regex LocaleVariantFormPattern = new Regex(
                @"(?:^|[_\-.])[a-z]{2}[_\-][A-Z]{2}(?:$|[_\-.])",
                RegexOptions.CultureInvariant);

            private static readonly Regex NonIecRegionalFormPattern = new Regex(
                @"(?:^|[_\-.])(?:ANSI|NFPA|GOST|JIC)(?:$|[_\-.])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            private static readonly Regex UndesirableFormNamePattern = new Regex(
                @"(?:^|[_\-. ])(?:old|bak|backup|tmp|temp|test|copy|draft|sample|demo|obsolete)(?:$|[_\-. ])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            private static readonly Regex PlantTokenPattern = new Regex(
                @"=([^+/&-]+)",
                RegexOptions.CultureInvariant);

            private static readonly Regex LocationTokenPattern = new Regex(
                @"\+([^+/&-]+)",
                RegexOptions.CultureInvariant);

            // Verified against EPLAN native form A901 document-type metadata:
            // StructIdentifierOverview (A901=31) => .f24, ConnectionList (A901=19) => .f27,
            // PlugConnectionDiagram (A901=27) => .f21, TitlePage (A901=17) => .f26.
            private static readonly Dictionary<DocumentType, string> FormExtensions =
                new Dictionary<DocumentType, string>
                {
                    { DocumentType.PartsList, ".f01" },
                    { DocumentType.PartsSumList, ".f02" },
                    { DocumentType.DeviceList, ".f03" },
                    { DocumentType.FormOverview, ".f04" },
                    { DocumentType.DeviceConnectionDiagram, ".f05" },
                    { DocumentType.TableOfContents, ".f06" },
                    { DocumentType.CableConnectionDiagram, ".f07" },
                    { DocumentType.CableLayout, ".f08" },
                    { DocumentType.InterconnectDiagram, ".f09" },
                    { DocumentType.CableOverview, ".f10" },
                    { DocumentType.TerminalConnectiondiagram, ".f11" },
                    { DocumentType.TerminalLineupDiagram, ".f12" },
                    { DocumentType.TerminalDiagram, ".f13" },
                    { DocumentType.TerminalStripOverview, ".f14" },
                    { DocumentType.FrameOverview, ".f15" },
                    { DocumentType.PotentialOverview, ".f16" },
                    { DocumentType.RevisionOverview, ".f17" },
                    { DocumentType.PanelLayoutCaption, ".f18" },
                    { DocumentType.PLCDiagram, ".f19" },
                    { DocumentType.PLCCardOverview, ".f20" },
                    { DocumentType.PlugConnectionDiagram, ".f21" },
                    { DocumentType.PlugDiagram, ".f22" },
                    { DocumentType.PlugOverview, ".f23" },
                    { DocumentType.StructIdentifierOverview, ".f24" },
                    { DocumentType.SymbolOverview, ".f25" },
                    { DocumentType.TitlePage, ".f26" },
                    { DocumentType.ConnectionList, ".f27" }
                };

            private static readonly DocumentType[] ConditionalTerminalTypes = new[]
            {
                DocumentType.TerminalStripOverview,
                DocumentType.TerminalLineupDiagram,
                DocumentType.TerminalConnectiondiagram
            };

            private static readonly DocumentType[] ConditionalCableTypes = new[]
            {
                DocumentType.CableOverview,
                DocumentType.InterconnectDiagram
            };

            private static readonly DocumentType[] ConditionalPlcTypes = new[]
            {
                DocumentType.PLCCardOverview,
                DocumentType.PLCDiagram
            };

            private sealed class FormCandidate
            {
                public string ResolvedValue;
                public string FileName;
                public int Tier;
                public int SequenceNumber;
                public int Depth;
            }

            private sealed class ReportPageInfo
            {
                public Page Page;
                public string PageName;
                public string FormName;
            }

            public static string GetFormExtension(DocumentType type)
            {
                string ext;
                return FormExtensions.TryGetValue(type, out ext) ? ext : null;
            }

            private static string NormalizeDeliveryMode(string raw)
            {
                if (String.IsNullOrWhiteSpace(raw))
                    return DeliveryFullRelease;
                string trimmed = raw.Trim();
                if (String.Equals(trimmed, DeliveryDesignReview, StringComparison.OrdinalIgnoreCase))
                    return DeliveryDesignReview;
                if (String.Equals(trimmed, DeliveryFullRelease, StringComparison.OrdinalIgnoreCase))
                    return DeliveryFullRelease;
                throw new ArgumentException("DeliveryMode must be 'design-review' or 'full-release'.", "DeliveryMode");
            }

            private static void ValidateBandSettings(StandardReportsConfig effective)
            {
                if (effective.ReportBandStart < 1)
                    throw new ArgumentOutOfRangeException("ReportBandStart", "ReportBandStart must be at least 1.");
                if (effective.StepPerReportType < 1)
                    throw new ArgumentOutOfRangeException("StepPerReportType", "StepPerReportType must be at least 1.");
            }

            public static DocumentType[] PlanRequiredReports(
                bool hasTerminals, bool hasCables, bool hasPlc, StandardReportsConfig config)
            {
                var effective = config ?? new StandardReportsConfig();
                string mode = NormalizeDeliveryMode(effective.DeliveryMode);
                var planned = new List<DocumentType>();

                if (effective.IncludeTitlePage)
                    planned.Add(DocumentType.TitlePage);
                if (effective.IncludePartsSumList)
                    planned.Add(DocumentType.PartsSumList);

                if (mode == DeliveryFullRelease)
                {
                    if (hasTerminals)
                    {
                        planned.Add(DocumentType.TerminalStripOverview);
                        planned.Add(DocumentType.TerminalLineupDiagram);
                        planned.Add(DocumentType.TerminalConnectiondiagram);
                    }
                    if (hasCables)
                    {
                        planned.Add(DocumentType.CableOverview);
                        planned.Add(DocumentType.InterconnectDiagram);
                    }
                    if (hasPlc)
                    {
                        planned.Add(DocumentType.PLCCardOverview);
                        planned.Add(DocumentType.PLCDiagram);
                    }
                    if (effective.IncludeConnectionList)
                        planned.Add(DocumentType.ConnectionList);
                    if (effective.IncludeStructIdentifierOverview)
                        planned.Add(DocumentType.StructIdentifierOverview);
                }

                // TableOfContents MUST always be LAST so TOC page numbers include every generated report page.
                if (effective.IncludeTableOfContents)
                    planned.Add(DocumentType.TableOfContents);

                return planned.ToArray();
            }

            public static ReportFormSpec[] PlanReportFormSpecs(
                bool hasTerminals, bool hasCables, bool hasPlc, StandardReportsConfig config)
            {
                var effective = config ?? new StandardReportsConfig();
                ValidateBandSettings(effective);
                var required = PlanRequiredReports(hasTerminals, hasCables, hasPlc, effective);
                var specsByType = BuildSpecLookup(effective.FormSpecs);
                var result = new List<ReportFormSpec>(required.Length);

                foreach (var type in required)
                {
                    ReportFormSpec custom;
                    specsByType.TryGetValue(type, out custom);

                    string formName = null;
                    if (effective.FormOverrides != null)
                    {
                        string overrideValue;
                        if (effective.FormOverrides.TryGetValue(type, out overrideValue) &&
                            !String.IsNullOrWhiteSpace(overrideValue))
                        {
                            formName = NormalizeOverrideFormName(type, overrideValue);
                        }
                    }
                    if (formName == null && custom != null && !String.IsNullOrWhiteSpace(custom.FormFileName))
                        formName = NormalizeOverrideFormName(type, custom.FormFileName);
                    if (formName == null)
                        formName = DefaultStockFormFileName(type);

                    int startCounter = custom != null && custom.StartPageCounter >= 0
                        ? custom.StartPageCounter
                        : DefaultStartPageCounter(type, effective, 0);

                    result.Add(new ReportFormSpec(type, formName, startCounter));
                }

                return result.ToArray();
            }

            private static Dictionary<DocumentType, ReportFormSpec> BuildSpecLookup(IList<ReportFormSpec> specs)
            {
                var map = new Dictionary<DocumentType, ReportFormSpec>();
                if (specs == null) return map;
                foreach (var spec in specs)
                {
                    if (spec != null)
                        map[spec.ReportType] = spec;
                }
                return map;
            }

            private static string DefaultStockFormFileName(DocumentType type)
            {
                string ext = GetFormExtension(type);
                if (ext == null) return null;
                return ext.Substring(1).ToUpperInvariant() + "_001" + ext;
            }

            private static int ComputeTocBandHeadroom(int totalPages, int configuredStep)
            {
                int minStep = Math.Max(1, configuredStep);
                if (totalPages <= 0)
                    return minStep;
                int dynamicHeadroom = Math.Max(10, (int)Math.Ceiling(totalPages / 25.0) + 5);
                return Math.Max(minStep, dynamicHeadroom);
            }

            private static int DefaultStartPageCounter(DocumentType type, StandardReportsConfig config, int totalPages)
            {
                int band = config.ReportBandStart;
                int step = config.StepPerReportType;
                int tocHeadroom = ComputeTocBandHeadroom(totalPages, step);
                int firstNonToc = band + tocHeadroom;
                switch (type)
                {
                    case DocumentType.TitlePage: return 1;
                    case DocumentType.TableOfContents: return band;
                    case DocumentType.PartsSumList: return firstNonToc;
                    case DocumentType.TerminalStripOverview: return firstNonToc + 1 * step;
                    case DocumentType.TerminalLineupDiagram: return firstNonToc + 2 * step;
                    case DocumentType.TerminalConnectiondiagram: return firstNonToc + 3 * step;
                    case DocumentType.CableOverview: return firstNonToc + 4 * step;
                    case DocumentType.InterconnectDiagram: return firstNonToc + 5 * step;
                    case DocumentType.PLCCardOverview: return firstNonToc + 6 * step;
                    case DocumentType.PLCDiagram: return firstNonToc + 7 * step;
                    case DocumentType.ConnectionList: return firstNonToc + 8 * step;
                    case DocumentType.StructIdentifierOverview: return firstNonToc + 9 * step;
                    default: return firstNonToc + 10 * step;
                }
            }

            public static string ResolveBestFormFile(
                DocumentType type,
                IEnumerable<string> projectForms,
                IEnumerable<string> searchDirs,
                IDictionary<DocumentType, string> overrides,
                out string source)
            {
                source = null;
                string expectedExt = GetFormExtension(type);
                var embeddedList = NormalizeProjectForms(projectForms);

                // Priority 1: Explicit FormOverrides (company custom forms ALWAYS win).
                if (overrides != null)
                {
                    string rawOverride;
                    if (overrides.TryGetValue(type, out rawOverride) && !String.IsNullOrWhiteSpace(rawOverride))
                    {
                        string resolved = ResolveExplicitOverride(type, expectedExt, rawOverride, embeddedList, searchDirs);
                        source = SourceOverride;
                        return resolved;
                    }
                }

                if (expectedExt == null)
                    return null;

                // Priority 2: Already embedded in project master data.
                var embeddedCandidates = embeddedList
                    .Where(name => HasExtension(name, expectedExt))
                    .Select(name => CreateCandidate(name, name, expectedExt, 0))
                    .ToArray();
                if (embeddedCandidates.Length != 0)
                {
                    source = SourceProject;
                    return PickBestCandidate(embeddedCandidates).ResolvedValue;
                }

                // Priority 3 & 4: Search directories in priority order (customDir before installedMdForms).
                if (searchDirs == null)
                    return null;

                string installedMdForms = SafeSubstitutePath("$(MD_FORMS)");
                var visitedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (string rawDir in searchDirs)
                {
                    if (String.IsNullOrWhiteSpace(rawDir))
                        continue;

                    string trimmedRaw = rawDir.Trim();
                    bool explicitMdToken = IsMdFormsVariableToken(trimmedRaw);
                    string expanded = ExpandDirectoryPath(trimmedRaw);
                    if (String.IsNullOrWhiteSpace(expanded) || !Directory.Exists(expanded))
                        continue;

                    string normalizedDir = SafeGetFullPath(expanded);
                    if (normalizedDir == null || !visitedDirs.Add(normalizedDir))
                        continue;

                    var dirCandidates = ScanDirectoryForForms(normalizedDir, expectedExt);
                    if (dirCandidates.Length == 0)
                        continue;

                    bool isInstalledDir = explicitMdToken ||
                        (!String.IsNullOrWhiteSpace(installedMdForms) &&
                         IsSameOrSubdirectory(normalizedDir, installedMdForms));

                    source = isInstalledDir ? SourceInstalledMdForms : SourceCustomDir;
                    return PickBestCandidate(dirCandidates).ResolvedValue;
                }

                return null;
            }

            private static string ResolveExplicitOverride(
                DocumentType type,
                string expectedExt,
                string rawOverride,
                IList<string> embeddedList,
                IEnumerable<string> searchDirs)
            {
                string trimmed = rawOverride.Trim();
                string expanded = trimmed.IndexOf("$(", StringComparison.Ordinal) >= 0
                    ? (SafeSubstitutePath(trimmed) ?? trimmed)
                    : trimmed;

                bool hasDirectory = expanded.IndexOf('\\') >= 0 || expanded.IndexOf('/') >= 0;
                string normalized = AppendOrValidateExtension(type, expectedExt, expanded);
                string fileName = Path.GetFileName(normalized);
                ValidateFormFileName(fileName, type);

                if (hasDirectory)
                {
                    string fullPath = SafeGetFullPath(normalized);
                    if (fullPath == null || !File.Exists(fullPath))
                        throw new FileNotFoundException(
                            "Explicit form override file was not found for " + type + ": " + normalized, normalized);
                    return fullPath;
                }

                if (embeddedList.Any(item => String.Equals(item, fileName, StringComparison.OrdinalIgnoreCase)))
                    return fileName;

                if (searchDirs != null)
                {
                    foreach (string rawDir in searchDirs)
                    {
                        if (String.IsNullOrWhiteSpace(rawDir))
                            continue;
                        string expandedDir = ExpandDirectoryPath(rawDir.Trim());
                        if (String.IsNullOrWhiteSpace(expandedDir) || !Directory.Exists(expandedDir))
                            continue;
                        string match = FindExactFileInDirectory(expandedDir, fileName);
                        if (match != null)
                            return match;
                    }
                }

                return fileName;
            }

            private static string NormalizeOverrideFormName(DocumentType type, string rawValue)
            {
                string expectedExt = GetFormExtension(type);
                string normalized = AppendOrValidateExtension(type, expectedExt, rawValue.Trim());
                string fileName = Path.GetFileName(normalized);
                ValidateFormFileName(fileName, type);
                return fileName;
            }

            private static string AppendOrValidateExtension(DocumentType type, string expectedExt, string value)
            {
                string currentExt = Path.GetExtension(value);
                if (String.IsNullOrEmpty(currentExt))
                {
                    if (expectedExt == null)
                        throw new ArgumentException("Supply a form file name with a valid .fXX extension for " + type + ".");
                    return value + expectedExt;
                }
                if (expectedExt != null && !String.Equals(currentExt, expectedExt, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException(
                        "Form '" + value + "' has extension '" + currentExt + "', expected '" + expectedExt + "' for " + type + ".");
                }
                return value;
            }

            private static void ValidateFormFileName(string fileName, DocumentType type)
            {
                if (String.IsNullOrWhiteSpace(fileName) || !ValidFormFileNamePattern.IsMatch(fileName))
                {
                    throw new ArgumentException(
                        "Invalid EPLAN form file name '" + fileName + "' for " + type + ". Expected a valid *.fXX name.");
                }
            }

            private static IList<string> NormalizeProjectForms(IEnumerable<string> projectForms)
            {
                var list = new List<string>();
                if (projectForms == null) return list;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in projectForms)
                {
                    if (String.IsNullOrWhiteSpace(raw)) continue;
                    string name = Path.GetFileName(raw.Trim());
                    if (!String.IsNullOrWhiteSpace(name) && seen.Add(name))
                        list.Add(name);
                }
                return list;
            }

            private static bool HasExtension(string pathOrName, string expectedExt)
            {
                return !String.IsNullOrWhiteSpace(pathOrName) &&
                    String.Equals(Path.GetExtension(pathOrName), expectedExt, StringComparison.OrdinalIgnoreCase);
            }

            private static FormCandidate[] ScanDirectoryForForms(string rootDir, string expectedExt)
            {
                var found = new List<FormCandidate>();
                var queue = new Queue<KeyValuePair<string, int>>();
                queue.Enqueue(new KeyValuePair<string, int>(rootDir, 0));

                while (queue.Count > 0)
                {
                    var current = queue.Dequeue();
                    string dir = current.Key;
                    int depth = current.Value;

                    string[] files = null;
                    try { files = Directory.GetFiles(dir, "*" + expectedExt, SearchOption.TopDirectoryOnly); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (SecurityException) { }

                    if (files != null)
                    {
                        foreach (string file in files)
                        {
                            string fileName = Path.GetFileName(file);
                            if (HasExtension(fileName, expectedExt))
                                found.Add(CreateCandidate(file, fileName, expectedExt, depth));
                        }
                    }

                    string[] subDirs = null;
                    try { subDirs = Directory.GetDirectories(dir); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (SecurityException) { }

                    if (subDirs != null)
                    {
                        Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);
                        foreach (string sub in subDirs)
                            queue.Enqueue(new KeyValuePair<string, int>(sub, depth + 1));
                    }
                }

                return found.ToArray();
            }

            private static string FindExactFileInDirectory(string rootDir, string targetFileName)
            {
                var queue = new Queue<string>();
                queue.Enqueue(rootDir);

                while (queue.Count > 0)
                {
                    string dir = queue.Dequeue();
                    string[] files = null;
                    try { files = Directory.GetFiles(dir); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (SecurityException) { }

                    if (files != null)
                    {
                        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                        foreach (string file in files)
                        {
                            if (String.Equals(Path.GetFileName(file), targetFileName, StringComparison.OrdinalIgnoreCase))
                                return file;
                        }
                    }

                    string[] subDirs = null;
                    try { subDirs = Directory.GetDirectories(dir); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (SecurityException) { }

                    if (subDirs != null)
                    {
                        Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);
                        foreach (string sub in subDirs)
                            queue.Enqueue(sub);
                    }
                }

                return null;
            }

            private static FormCandidate CreateCandidate(string resolvedValue, string fileName, string expectedExt, int depth)
            {
                string stem = Path.GetFileNameWithoutExtension(fileName) ?? "";
                string codePrefix = expectedExt.Substring(1).ToUpperInvariant(); // e.g. "F02"
                int tier;
                int sequence = Int32.MaxValue;

                if (UndesirableFormNamePattern.IsMatch(stem))
                {
                    tier = 20;
                }
                else if (NonIecRegionalFormPattern.IsMatch(stem))
                {
                    tier = 15;
                }
                else if (stem.StartsWith("STANDARD_", StringComparison.OrdinalIgnoreCase))
                {
                    tier = 0;
                }
                else if (String.Equals(stem, codePrefix + "_001", StringComparison.OrdinalIgnoreCase))
                {
                    tier = 1;
                    sequence = 1;
                }
                else if (stem.StartsWith(codePrefix + "_001_", StringComparison.OrdinalIgnoreCase) &&
                         IsoIecTokenPattern.IsMatch(stem))
                {
                    tier = 2;
                    sequence = 1;
                }
                else if (stem.StartsWith(codePrefix + "_001_", StringComparison.OrdinalIgnoreCase) &&
                         LocaleVariantFormPattern.IsMatch(stem))
                {
                    tier = 3;
                    sequence = 1;
                }
                else if (TryParseStandardNumberedForm(stem, codePrefix, out sequence))
                {
                    tier = 4;
                }
                else if (stem.StartsWith(codePrefix + "_", StringComparison.OrdinalIgnoreCase))
                {
                    tier = 5;
                }
                else if (IsoIecTokenPattern.IsMatch(stem))
                {
                    tier = 6;
                }
                else
                {
                    tier = 7;
                }

                return new FormCandidate
                {
                    ResolvedValue = resolvedValue,
                    FileName = fileName,
                    Tier = tier,
                    SequenceNumber = sequence,
                    Depth = depth
                };
            }

            private static bool TryParseStandardNumberedForm(string stem, string codePrefix, out int sequence)
            {
                sequence = Int32.MaxValue;
                if (!stem.StartsWith(codePrefix + "_", StringComparison.OrdinalIgnoreCase))
                    return false;
                string tail = stem.Substring(codePrefix.Length + 1);
                var match = Regex.Match(tail, @"^(\d{3})(?:_(?:IEC|ISO))?$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                return match.Success && Int32.TryParse(match.Groups[1].Value, NumberStyles.None,
                    CultureInfo.InvariantCulture, out sequence);
            }

            private static FormCandidate PickBestCandidate(FormCandidate[] candidates)
            {
                return candidates
                    .OrderBy(c => c.Tier)
                    .ThenBy(c => c.SequenceNumber)
                    .ThenBy(c => c.Depth)
                    .ThenBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(c => c.FileName, StringComparer.Ordinal)
                    .ThenBy(c => c.ResolvedValue, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(c => c.ResolvedValue, StringComparer.Ordinal)
                    .First();
            }

            public static StandardReportsResult EnsureStandardReports(Project project, StandardReportsConfig config)
            {
                if (project == null)
                    throw new ArgumentNullException("project");
                if (!project.IsValid)
                    throw new ArgumentException("Supply a valid open EPLAN project.", "project");
                if (project.IsReadOnly)
                    throw new InvalidOperationException("EnsureStandardReports requires a writable EPLAN project.");

                var effective = config ?? new StandardReportsConfig();
                string deliveryMode = NormalizeDeliveryMode(effective.DeliveryMode);
                ValidateBandSettings(effective);

                // 0. Prune unreferenced 0-quantity ghost articles before generating BOM (PartsSumList / F02_001).
                if (effective.PruneUnusedArticles)
                    PruneUnusedProjectArticles(project);

                // 1. Scan project functions for terminals, cables, and real PLC I/O functions.
                bool hasTerminals;
                bool hasCables;
                bool hasPlc;
                HashSet<string> realPlcIoDevices;
                HashSet<string> busOnlyDevices;
                ScanReportableCapabilities(
                    project, out hasTerminals, out hasCables, out hasPlc,
                    out realPlcIoDevices, out busOnlyDevices);
                string plcFilterData = BuildPlcTagFilterSchemaData(realPlcIoDevices);

                int initialPageCount = GetValidPages(project).Length;

                // 2. Plan required report types (TableOfContents guaranteed LAST).
                var required = PlanRequiredReports(hasTerminals, hasCables, hasPlc, effective);
                var requiredSet = new HashSet<DocumentType>(required);
                var specLookup = BuildSpecLookup(effective.FormSpecs);
                var searchDirs = BuildSearchDirectories(effective);
                var overrides = BuildEffectiveOverrides(effective);

                var entriesByType = new Dictionary<DocumentType, StandardReportEntry>();
                var errors = new List<string>();
                var templateWarnings = new List<string>();

                // Snapshot pre-existing report pages before any generation.
                var preExisting = ReadPresentReportPages(project);

                HashSet<string> embeddedForms;
                using (var initialMd = new Masterdata())
                {
                    embeddedForms = ReadProjectFormNames(initialMd, project);
                }

                HashSet<string> embeddedPlotFrames = ExtractPlotFrameStems(embeddedForms);
                string defaultPlotFrame = ResolveDefaultPlotFrame(project, embeddedPlotFrames);
                EnsureProjectDefaultPlotFrameSetting(project, defaultPlotFrame);

                // 3. Apply explicit company form overrides upfront (importing and updating pre-existing blocks).
                foreach (var type in required)
                {
                    string rawOverride;
                    if (!overrides.TryGetValue(type, out rawOverride) || String.IsNullOrWhiteSpace(rawOverride))
                        continue;

                    try
                    {
                        string overrideSource;
                        string resolved = ResolveBestFormFile(type, embeddedForms, searchDirs, overrides, out overrideSource);
                        if (resolved == null)
                            continue;

                        string fileName = Path.GetFileName(resolved);
                        bool refresh = IsFilePathWithDirectory(resolved);
                        ImportFormIntoProject(project, resolved, fileName, embeddedForms, refresh);

                        if (preExisting.ContainsKey(type))
                            ApplyOverrideToExistingReportPages(project, type, fileName);
                    }
                    catch (FileNotFoundException error)
                    {
                        RecordFailure(entriesByType, errors, type, null, SourceOverride, null,
                            StatusMissingForm, error.Message);
                    }
                    catch (IOException error)
                    {
                        RecordFailure(entriesByType, errors, type, null, SourceOverride, null,
                            StatusError, error.Message);
                    }
                    catch (ArgumentException error)
                    {
                        RecordFailure(entriesByType, errors, type, null, SourceOverride, null,
                            StatusError, error.Message);
                    }
                    catch (BaseException error)
                    {
                        RecordFailure(entriesByType, errors, type, null, SourceOverride, null,
                            StatusError, error.Message);
                    }
                }

                // Restrict pre-existing PLC report blocks to real PLC I/O devices and exclude blank 0-qty BOM rows.
                ApplyReportFiltersToExistingPages(project, plcFilterData, effective.PruneUnusedArticles);

                using (var reports = new Reports())
                {
                    // 4. Refresh existing report blocks via native Reports.GenerateProject.
                    try
                    {
                        reports.GenerateProject(project);
                    }
                    catch (BaseException error) { templateWarnings.Add("GenerateProject: " + error.Message); }
                    catch (ApplicationException error) { templateWarnings.Add("GenerateProject: " + error.Message); }

                    EnsureReportPagesPlotFrame(project, defaultPlotFrame, embeddedPlotFrames);

                    var afterGenerate = ReadPresentReportPages(project);
                    foreach (var type in required)
                    {
                        if (entriesByType.ContainsKey(type))
                            continue;
                        ReportPageInfo info;
                        if (afterGenerate.TryGetValue(type, out info))
                        {
                            bool hadOverride = overrides.ContainsKey(type);
                            string formWithExt = FormatFormWithExtension(info.FormName, type);
                            entriesByType[type] = new StandardReportEntry
                            {
                                ReportType = type,
                                FormUsed = formWithExt,
                                FormSource = hadOverride ? SourceOverride : SourceExistingTemplate,
                                StartPage = info.PageName,
                                Status = preExisting.ContainsKey(type) ? StatusUpdated : StatusGenerated,
                                Detail = preExisting.ContainsKey(type)
                                    ? "Updated existing native report via GenerateProject."
                                    : "Generated via GenerateProject."
                            };
                        }
                    }

                    // 5. Try native templates for missing NON-TOC required reports first
                    //    (excluding types with explicit FormOverrides so company overrides always win).
                    var missingNonToc = required
                        .Where(t => t != DocumentType.TableOfContents &&
                                    !overrides.ContainsKey(t) &&
                                    !afterGenerate.ContainsKey(t) &&
                                    !entriesByType.ContainsKey(t))
                        .ToArray();

                    if (missingNonToc.Length != 0)
                    {
                        try
                        {
                            reports.CreateReportsFromTemplates(project, missingNonToc);
                        }
                        catch (BaseException error) { templateWarnings.Add("CreateReportsFromTemplates: " + error.Message); }
                        catch (ApplicationException error) { templateWarnings.Add("CreateReportsFromTemplates: " + error.Message); }

                        ApplyReportFiltersAndUpdatePages(project, reports, plcFilterData, effective.PruneUnusedArticles);
                        EnsureReportPagesPlotFrame(project, defaultPlotFrame, embeddedPlotFrames);

                        var afterTemplates = ReadPresentReportPages(project);
                        foreach (var type in missingNonToc)
                        {
                            ReportPageInfo info;
                            if (afterTemplates.TryGetValue(type, out info))
                            {
                                entriesByType[type] = new StandardReportEntry
                                {
                                    ReportType = type,
                                    FormUsed = FormatFormWithExtension(info.FormName, type),
                                    FormSource = SourceExistingTemplate,
                                    StartPage = info.PageName,
                                    Status = StatusGenerated,
                                    Detail = "Generated from existing native project report template."
                                };
                            }
                        }
                    }

                    // 6. Create remaining missing NON-TOC report blocks cleanly in band 900+ (or cover page 1).
                    string[] installedSystemEntries = null;
                    foreach (var type in required)
                    {
                        if (type == DocumentType.TableOfContents)
                            continue;
                        if (entriesByType.ContainsKey(type))
                            continue;
                        if (ReadPresentReportPages(project).ContainsKey(type))
                            continue;

                        CreateMissingReportBlock(
                            project, reports, type, effective, specLookup,
                            embeddedForms, searchDirs, overrides, initialPageCount,
                            plcFilterData, defaultPlotFrame, embeddedPlotFrames,
                            ref installedSystemEntries, entriesByType, errors);
                    }

                    // 6b. Safety-net removal of any remaining empty bus-only PLCDiagram / PLCCardOverview pages
                    //     BEFORE TOC refresh.
                    PruneEmptyBusOnlyPlcReportPages(project, realPlcIoDevices, busOnlyDevices, entriesByType);

                    // 7. Fill missing titles and plot frames on all non-TitlePage reports before generating/updating TOC.
                    EnsureReportPagesPlotFrame(project, defaultPlotFrame, embeddedPlotFrames);
                    FillMissingReportTitles(project);

                    // 8. Generate or refresh TableOfContents LAST so TOC reflects every generated report page.
                    if (requiredSet.Contains(DocumentType.TableOfContents))
                    {
                        HandleTableOfContentsLast(
                            project, reports, effective, specLookup,
                            embeddedForms, searchDirs, overrides, initialPageCount,
                            plcFilterData, defaultPlotFrame, embeddedPlotFrames,
                            ref installedSystemEntries, entriesByType, errors, templateWarnings);
                    }
                }

                // 8b. Final plot-frame guard across all generated/refreshed report pages.
                EnsureReportPagesPlotFrame(project, defaultPlotFrame, embeddedPlotFrames);

                // 9. Final verification via PresentReportTypes.
                var finalPresent = PresentReportTypes(project.Pages);
                var missingTypes = required
                    .Where(t => !finalPresent.Contains(t))
                    .Select(t => t.ToString())
                    .ToArray();

                if (missingTypes.Length != 0 && templateWarnings.Count != 0)
                    errors.AddRange(templateWarnings);

                var orderedEntries = new List<StandardReportEntry>();
                foreach (var type in required)
                {
                    StandardReportEntry entry;
                    if (entriesByType.TryGetValue(type, out entry))
                    {
                        if (!finalPresent.Contains(type) &&
                            entry.Status != StatusMissingForm &&
                            entry.Status != StatusError)
                        {
                            entry.Status = StatusError;
                            entry.Detail = "Report type " + type + " was not present after generation.";
                            errors.Add(entry.Detail);
                        }
                        orderedEntries.Add(entry);
                    }
                    else if (finalPresent.Contains(type))
                    {
                        var pagesMap = ReadPresentReportPages(project);
                        ReportPageInfo info;
                        pagesMap.TryGetValue(type, out info);
                        orderedEntries.Add(new StandardReportEntry
                        {
                            ReportType = type,
                            FormUsed = info != null ? FormatFormWithExtension(info.FormName, type) : null,
                            FormSource = SourceExistingTemplate,
                            StartPage = info != null ? info.PageName : null,
                            Status = StatusUpdated,
                            Detail = "Verified present in project."
                        });
                    }
                    else
                    {
                        string msg = "Required report type " + type + " is missing after generation.";
                        errors.Add(msg);
                        orderedEntries.Add(new StandardReportEntry
                        {
                            ReportType = type,
                            FormUsed = null,
                            FormSource = null,
                            StartPage = null,
                            Status = StatusError,
                            Detail = msg
                        });
                    }
                }

                // Append audit entries for conditional report types skipped as not applicable.
                AppendSkippedEntries(orderedEntries, requiredSet, deliveryMode, hasTerminals, hasCables, hasPlc);

                var generatedTypes = orderedEntries
                    .Where(e => e.Status == StatusGenerated || e.Status == StatusUpdated)
                    .Select(e => e.ReportType.ToString())
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();

                var distinctErrors = errors
                    .Where(e => !String.IsNullOrWhiteSpace(e))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();

                var result = new StandardReportsResult
                {
                    Passed = missingTypes.Length == 0 && distinctErrors.Length == 0,
                    DeliveryMode = deliveryMode,
                    RequiredTypes = required.Select(t => t.ToString()).ToArray(),
                    GeneratedTypes = generatedTypes,
                    MissingTypes = missingTypes,
                    Entries = orderedEntries.ToArray(),
                    Errors = distinctErrors
                };

                if (effective.FailOnMissingRequired && missingTypes.Length != 0)
                {
                    string message = "Missing required standard EPLAN reports (" + deliveryMode + "): " +
                        String.Join(", ", missingTypes) + ".";
                    if (distinctErrors.Length != 0)
                        message += " Details: " + String.Join(" | ", distinctErrors);
                    throw new InvalidOperationException(message);
                }

                return result;
            }

            private static void HandleTableOfContentsLast(
                Project project,
                Reports reports,
                StandardReportsConfig effective,
                Dictionary<DocumentType, ReportFormSpec> specLookup,
                HashSet<string> embeddedForms,
                string[] searchDirs,
                Dictionary<DocumentType, string> overrides,
                int initialPageCount,
                string plcFilterData,
                string defaultPlotFrame,
                HashSet<string> embeddedPlotFrames,
                ref string[] installedSystemEntries,
                Dictionary<DocumentType, StandardReportEntry> entriesByType,
                List<string> errors,
                List<string> templateWarnings)
            {
                var presentBeforeToc = ReadPresentReportPages(project);
                if (!presentBeforeToc.ContainsKey(DocumentType.TableOfContents))
                {
                    // Try existing template first unless an explicit company override is configured or already failed.
                    if (!entriesByType.ContainsKey(DocumentType.TableOfContents))
                    {
                        bool hasTocOverride = overrides.ContainsKey(DocumentType.TableOfContents);
                        ReportPageInfo templateInfo = null;
                        if (!hasTocOverride)
                        {
                            try
                            {
                                reports.CreateReportsFromTemplates(project, new[] { DocumentType.TableOfContents });
                            }
                            catch (BaseException error) { templateWarnings.Add("TOC template: " + error.Message); }
                            catch (ApplicationException error) { templateWarnings.Add("TOC template: " + error.Message); }

                            EnsureReportPagesPlotFrame(project, defaultPlotFrame, embeddedPlotFrames);
                            var afterTocTemplate = ReadPresentReportPages(project);
                            afterTocTemplate.TryGetValue(DocumentType.TableOfContents, out templateInfo);
                        }

                        if (templateInfo != null)
                        {
                            entriesByType[DocumentType.TableOfContents] = new StandardReportEntry
                            {
                                ReportType = DocumentType.TableOfContents,
                                FormUsed = FormatFormWithExtension(templateInfo.FormName, DocumentType.TableOfContents),
                                FormSource = SourceExistingTemplate,
                                StartPage = templateInfo.PageName,
                                Status = StatusGenerated,
                                Detail = "Generated TableOfContents last from existing native report template."
                            };
                        }
                        else
                        {
                            CreateMissingReportBlock(
                                project, reports, DocumentType.TableOfContents, effective, specLookup,
                                embeddedForms, searchDirs, overrides, initialPageCount,
                                plcFilterData, defaultPlotFrame, embeddedPlotFrames,
                                ref installedSystemEntries, entriesByType, errors);
                        }
                    }

                    EnsureReportPagesPlotFrame(project, defaultPlotFrame, embeddedPlotFrames);
                    FillMissingReportTitles(project);
                }

                if (effective.RefreshTableOfContentsLast)
                {
                    var tocPages = GetValidPages(project)
                        .Where(p => p.PageType == DocumentType.TableOfContents ||
                                    (p.ReportBlock != null && p.ReportBlock.IsValid &&
                                     p.ReportBlock.Type == DocumentType.TableOfContents))
                        .ToArray();

                    if (tocPages.Length != 0)
                    {
                        try
                        {
                            foreach (var tocPage in tocPages)
                            {
                                if (tocPage.IsValid)
                                    reports.Update(tocPage);
                            }

                            EnsureReportPagesPlotFrame(project, defaultPlotFrame, embeddedPlotFrames);

                            StandardReportEntry tocEntry;
                            if (entriesByType.TryGetValue(DocumentType.TableOfContents, out tocEntry))
                            {
                                if (tocEntry.Status == StatusUpdated)
                                    tocEntry.Detail = "Refreshed TableOfContents last after all non-TOC reports.";
                                else if (tocEntry.Status == StatusGenerated)
                                    tocEntry.Detail = "Generated and refreshed TableOfContents last after all non-TOC reports.";
                            }
                        }
                        catch (BaseException error)
                        {
                            errors.Add("TableOfContents update: " + error.Message);
                        }
                        catch (ApplicationException error)
                        {
                            errors.Add("TableOfContents update: " + error.Message);
                        }
                    }
                }
            }

            private static void CreateMissingReportBlock(
                Project project,
                Reports reports,
                DocumentType type,
                StandardReportsConfig effective,
                Dictionary<DocumentType, ReportFormSpec> specLookup,
                HashSet<string> embeddedForms,
                string[] searchDirs,
                Dictionary<DocumentType, string> overrides,
                int initialPageCount,
                string plcFilterData,
                string defaultPlotFrame,
                HashSet<string> embeddedPlotFrames,
                ref string[] installedSystemEntries,
                Dictionary<DocumentType, StandardReportEntry> entriesByType,
                List<string> errors)
            {
                string ext = GetFormExtension(type);
                string resolvedForm = null;
                string formSource = null;

                try
                {
                    resolvedForm = ResolveBestFormFile(type, embeddedForms, searchDirs, overrides, out formSource);

                    // Fallback to Masterdata.SystemEntries when AutoDiscoverInstalledForms is enabled.
                    if (resolvedForm == null && effective.AutoDiscoverInstalledForms && ext != null)
                    {
                        if (installedSystemEntries == null)
                        {
                            using (var sysMd = new Masterdata())
                            {
                                installedSystemEntries = ReadSystemFormNames(sysMd);
                            }
                        }
                        var sysCandidates = installedSystemEntries
                            .Where(name => HasExtension(name, ext))
                            .Select(name => CreateCandidate(name, name, ext, 0))
                            .ToArray();
                        if (sysCandidates.Length != 0)
                        {
                            resolvedForm = PickBestCandidate(sysCandidates).ResolvedValue;
                            formSource = SourceInstalledMdForms;
                        }
                    }
                }
                catch (FileNotFoundException error)
                {
                    RecordFailure(entriesByType, errors, type, null, SourceOverride, null, StatusMissingForm, error.Message);
                    return;
                }
                catch (ArgumentException error)
                {
                    RecordFailure(entriesByType, errors, type, null, SourceOverride, null, StatusError, error.Message);
                    return;
                }

                if (String.IsNullOrWhiteSpace(resolvedForm))
                {
                    string detail = "No matching " + (ext ?? ".fXX") + " form found for " + type +
                        ". Supply FormOverrides, AdditionalFormDirectories, or enable AutoDiscoverInstalledForms.";
                    RecordFailure(entriesByType, errors, type, null, null, null, StatusMissingForm, detail);
                    return;
                }

                string formFileName = Path.GetFileName(resolvedForm);
                string startPage = null;

                try
                {
                    bool refresh = formSource == SourceOverride && IsFilePathWithDirectory(resolvedForm);
                    if (refresh || !ContainsFormName(embeddedForms, formFileName))
                        ImportFormIntoProject(project, resolvedForm, formFileName, embeddedForms, refresh);

                    ReportFormSpec customSpec;
                    int preferredCounter = specLookup.TryGetValue(type, out customSpec) && customSpec.StartPageCounter >= 0
                        ? customSpec.StartPageCounter
                        : DefaultStartPageCounter(type, effective, initialPageCount);

                    startPage = AllocateStartPage(project, type, preferredCounter, effective);

                    var block = new ReportBlock();
                    block.Create(project);
                    block.Type = type;
                    block.FormName = Path.GetFileNameWithoutExtension(formFileName);
                    block.ManualPageDescription = CreateReportTitle(type);
                    SetUpdateUsingThisForm(block, true);
                    ApplyReportBlockFilters(block, type, plcFilterData, effective.PruneUnusedArticles);

                    bool created = reports.CreateReport(block, startPage);
                    EnsureReportPagesPlotFrame(project, defaultPlotFrame, embeddedPlotFrames);
                    if (created && PresentReportTypes(project.Pages).Contains(type))
                    {
                        entriesByType[type] = new StandardReportEntry
                        {
                            ReportType = type,
                            FormUsed = formFileName,
                            FormSource = formSource,
                            StartPage = startPage,
                            Status = StatusGenerated,
                            Detail = "Created native " + type + " report block from " + formFileName + "."
                        };
                    }
                    else
                    {
                        string detail = "Native CreateReport did not produce a verified " + type +
                            " page from " + formFileName + " at " + startPage + ".";
                        RecordFailure(entriesByType, errors, type, formFileName, formSource, startPage, StatusError, detail);
                    }
                }
                catch (FileNotFoundException error)
                {
                    RecordFailure(entriesByType, errors, type, formFileName, formSource, startPage, StatusMissingForm, error.Message);
                }
                catch (IOException error)
                {
                    RecordFailure(entriesByType, errors, type, formFileName, formSource, startPage, StatusError, error.Message);
                }
                catch (BaseException error)
                {
                    RecordFailure(entriesByType, errors, type, formFileName, formSource, startPage, StatusError, error.Message);
                }
                catch (ApplicationException error)
                {
                    RecordFailure(entriesByType, errors, type, formFileName, formSource, startPage, StatusError, error.Message);
                }
                catch (InvalidOperationException error)
                {
                    RecordFailure(entriesByType, errors, type, formFileName, formSource, startPage, StatusError, error.Message);
                }
                catch (ArgumentException error)
                {
                    RecordFailure(entriesByType, errors, type, formFileName, formSource, startPage, StatusError, error.Message);
                }
            }

            private static void AppendSkippedEntries(
                List<StandardReportEntry> entries,
                HashSet<DocumentType> requiredSet,
                string deliveryMode,
                bool hasTerminals,
                bool hasCables,
                bool hasPlc)
            {
                AppendSkippedGroup(entries, requiredSet, ConditionalTerminalTypes,
                    deliveryMode == DeliveryDesignReview
                        ? "Not required in design-review delivery mode."
                        : (!hasTerminals ? "No terminal or terminal-strip functions present in project." : null));
                AppendSkippedGroup(entries, requiredSet, ConditionalCableTypes,
                    deliveryMode == DeliveryDesignReview
                        ? "Not required in design-review delivery mode."
                        : (!hasCables ? "No cable functions present in project." : null));
                AppendSkippedGroup(entries, requiredSet, ConditionalPlcTypes,
                    deliveryMode == DeliveryDesignReview
                        ? "Not required in design-review delivery mode."
                        : (!hasPlc ? "No PLC functions present in project." : null));
            }

            private static void AppendSkippedGroup(
                List<StandardReportEntry> entries,
                HashSet<DocumentType> requiredSet,
                DocumentType[] groupTypes,
                string reason)
            {
                if (String.IsNullOrWhiteSpace(reason))
                    return;
                foreach (var type in groupTypes)
                {
                    if (requiredSet.Contains(type))
                        continue;
                    entries.Add(new StandardReportEntry
                    {
                        ReportType = type,
                        FormUsed = null,
                        FormSource = null,
                        StartPage = null,
                        Status = StatusSkippedNotApplicable,
                        Detail = reason
                    });
                }
            }

            private static void RecordFailure(
                Dictionary<DocumentType, StandardReportEntry> entriesByType,
                List<string> errors,
                DocumentType type,
                string formUsed,
                string formSource,
                string startPage,
                string status,
                string detail)
            {
                errors.Add(type + ": " + detail);
                entriesByType[type] = new StandardReportEntry
                {
                    ReportType = type,
                    FormUsed = formUsed,
                    FormSource = formSource,
                    StartPage = startPage,
                    Status = status,
                    Detail = detail
                };
            }

            private static Dictionary<DocumentType, string> BuildEffectiveOverrides(StandardReportsConfig effective)
            {
                var merged = new Dictionary<DocumentType, string>();
                if (effective.FormSpecs != null)
                {
                    foreach (var spec in effective.FormSpecs)
                    {
                        if (spec != null && !String.IsNullOrWhiteSpace(spec.FormFileName))
                            merged[spec.ReportType] = spec.FormFileName;
                    }
                }
                if (effective.FormOverrides != null)
                {
                    foreach (var pair in effective.FormOverrides)
                    {
                        if (!String.IsNullOrWhiteSpace(pair.Value))
                            merged[pair.Key] = pair.Value;
                    }
                }
                return merged;
            }

            private static string[] BuildSearchDirectories(StandardReportsConfig effective)
            {
                var dirs = new List<string>();
                if (effective.AdditionalFormDirectories != null)
                {
                    foreach (string dir in effective.AdditionalFormDirectories)
                    {
                        if (!String.IsNullOrWhiteSpace(dir))
                            dirs.Add(dir.Trim());
                    }
                }
                if (effective.AutoDiscoverInstalledForms)
                {
                    string mdForms = SafeSubstitutePath("$(MD_FORMS)");
                    if (!String.IsNullOrWhiteSpace(mdForms))
                        dirs.Add(mdForms);
                }
                return dirs.ToArray();
            }

            private static string NormalizeArticleKey(string partNr, string variantNr)
            {
                string part = String.IsNullOrWhiteSpace(partNr) ? "" : partNr.Trim();
                string variant = String.IsNullOrWhiteSpace(variantNr) ? "1" : variantNr.Trim();
                return part + "\0" + variant;
            }

            private static void CollectArticleReferencesFromFunction(Function fn, HashSet<string> referencedKeys)
            {
                if (fn == null || !fn.IsValid || fn.IsTemplate || !fn.IsPlaced)
                    return;
                ArticleReference[] refs = null;
                try { refs = fn.ArticleReferences; }
                catch (BaseException) { refs = null; }
                if (refs == null) return;
                for (int i = 0; i < refs.Length; i++)
                {
                    ArticleReference ar = refs[i];
                    if (ar == null || !ar.IsValid || String.IsNullOrWhiteSpace(ar.PartNr))
                        continue;
                    referencedKeys.Add(NormalizeArticleKey(ar.PartNr, ar.VariantNr));
                }
            }

            private static int PruneUnusedProjectArticles(Project project)
            {
                Article[] storedArticles = null;
                try { storedArticles = project.Articles; }
                catch (BaseException) { storedArticles = null; }
                if (storedArticles == null || storedArticles.Length == 0)
                    return 0;

                var referencedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var finder = new DMObjectsFinder(project);

                ArticleReference[] allRefs = null;
                try { allRefs = finder.GetArticleReferences(null); }
                catch (BaseException) { allRefs = null; }
                if (allRefs != null)
                {
                    for (int i = 0; i < allRefs.Length; i++)
                    {
                        ArticleReference ar = allRefs[i];
                        if (ar == null || !ar.IsValid || String.IsNullOrWhiteSpace(ar.PartNr))
                            continue;
                        bool isActiveRef = false;
                        if (ar.BelongsToArticlePlacement)
                        {
                            isActiveRef = true;
                        }
                        else
                        {
                            StorableObject parent = null;
                            try { parent = ar.ParentObject; }
                            catch (BaseException) { parent = null; }
                            var fnParent = parent as Function;
                            if (fnParent != null)
                            {
                                isActiveRef = fnParent.IsValid && !fnParent.IsTemplate && fnParent.IsPlaced;
                            }
                            else
                            {
                                var plParent = parent as Placement;
                                if (plParent != null)
                                    isActiveRef = plParent.IsValid && plParent.IsPlaced;
                            }
                        }
                        if (isActiveRef)
                            referencedKeys.Add(NormalizeArticleKey(ar.PartNr, ar.VariantNr));
                    }
                }

                Function[] allFunctions = null;
                try { allFunctions = finder.GetFunctions(null); }
                catch (BaseException) { allFunctions = null; }
                if (allFunctions != null)
                {
                    for (int i = 0; i < allFunctions.Length; i++)
                        CollectArticleReferencesFromFunction(allFunctions[i], referencedKeys);
                }

                Page[] pages = GetValidPages(project);
                for (int p = 0; p < pages.Length; p++)
                {
                    Function[] pageFuncs = null;
                    try { pageFuncs = pages[p].Functions; }
                    catch (BaseException) { pageFuncs = null; }
                    if (pageFuncs == null) continue;
                    for (int f = 0; f < pageFuncs.Length; f++)
                        CollectArticleReferencesFromFunction(pageFuncs[f], referencedKeys);
                }

                int pruned = 0;
                for (int i = 0; i < storedArticles.Length; i++)
                {
                    Article art = storedArticles[i];
                    if (art == null || !art.IsValid || String.IsNullOrWhiteSpace(art.PartNr))
                        continue;
                    string key = NormalizeArticleKey(art.PartNr, art.VariantNr);
                    if (referencedKeys.Contains(key))
                        continue;
                    try
                    {
                        art.Remove();
                        pruned++;
                    }
                    catch (BaseException) { }
                    catch (InvalidOperationException) { }
                }
                return pruned;
            }

            private static string StripDevicePinSuffix(string fullTag)
            {
                if (String.IsNullOrWhiteSpace(fullTag)) return "";
                string trimmed = fullTag.Trim();
                int colon = trimmed.IndexOf(':');
                return colon >= 0 ? trimmed.Substring(0, colon).Trim() : trimmed;
            }

            private static bool TryReadFunctionDefinition(
                Function item,
                out Eplan.EplApi.Base.Enums.FunctionCategory category,
                out short group,
                out short id)
            {
                category = Eplan.EplApi.Base.Enums.FunctionCategory.Undefined;
                group = 0;
                id = 0;
                if (item == null) return false;
                try
                {
                    FunctionDefinition fd = item.FunctionDefinition;
                    if (fd == null) return false;
                    category = fd.FunctionCategory;
                    group = fd.Group;
                    id = fd.Id;
                    return true;
                }
                catch (BaseException) { return false; }
                catch (NullReferenceException) { return false; }
            }

            private static bool IsBusPortFunction(Function item)
            {
                if (item == null) return false;
                if (item is BusTerminal) return true;
                string sym = ReadSymbolName(item);
                if (sym.StartsWith("NWB", StringComparison.OrdinalIgnoreCase))
                    return true;
                Eplan.EplApi.Base.Enums.FunctionCategory cat;
                short group, id;
                return TryReadFunctionDefinition(item, out cat, out group, out id) &&
                       cat == Eplan.EplApi.Base.Enums.FunctionCategory.PLCTerminal && group == 4;
            }

            private static bool IsPlcCardPowerSupplyFunction(Function item)
            {
                if (item == null) return false;
                Eplan.EplApi.Base.Enums.FunctionCategory cat;
                short group, id;
                return TryReadFunctionDefinition(item, out cat, out group, out id) &&
                       cat == Eplan.EplApi.Base.Enums.FunctionCategory.PLCTerminal && group == 2;
            }

            private static bool HasNonEmptyPlcAddress(Function item)
            {
                if (item == null) return false;
                string addr = SafeReadString(() => item.Properties.FUNC_PLCADDRESS);
                return !String.IsNullOrWhiteSpace(addr);
            }

            private static bool IsRealPlcIoChannelFunction(Function item)
            {
                if (item == null || IsBusPortFunction(item) || IsPlcCardPowerSupplyFunction(item))
                    return false;
                if (HasNonEmptyPlcAddress(item))
                    return true;

                Eplan.EplApi.Base.Enums.FunctionCategory cat;
                short group, id;
                if (TryReadFunctionDefinition(item, out cat, out group, out id) &&
                    cat == Eplan.EplApi.Base.Enums.FunctionCategory.PLCTerminal)
                {
                    // Group 1 = real PLC I/O connection points (DI/DO/AI/AO/multifunction);
                    // Group 2 (PLC card power supply) and Group 4 (bus ports) are excluded above.
                    return group == 1;
                }

                string sym = ReadSymbolName(item);
                if (String.Equals(sym, "PLCCP", StringComparison.OrdinalIgnoreCase) ||
                    sym.StartsWith("PLCCP", StringComparison.OrdinalIgnoreCase))
                    return true;

                var plc = item as PLC;
                if (plc != null)
                {
                    Terminal[] plcTerms = null;
                    try { plcTerms = plc.PLCTerminals; }
                    catch (BaseException) { plcTerms = null; }
                    if (plcTerms != null)
                    {
                        for (int i = 0; i < plcTerms.Length; i++)
                        {
                            Terminal t = plcTerms[i];
                            if (t != null && t.IsValid && !t.IsTemplate &&
                                !IsBusPortFunction(t) && !IsPlcCardPowerSupplyFunction(t) &&
                                IsRealPlcIoChannelFunction(t))
                                return true;
                        }
                    }
                }
                return false;
            }

            private static string BuildPlcTagFilterSchemaData(HashSet<string> realPlcIoDevices)
            {
                if (realPlcIoDevices == null || realPlcIoDevices.Count == 0)
                    return null;

                var cleanTags = new List<string>();
                foreach (string raw in realPlcIoDevices.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
                {
                    if (String.IsNullOrWhiteSpace(raw))
                        continue;
                    string tag = raw.Trim();
                    // EPLAN encodes FilterSchemaData criteria using '|' and '#' delimiters.
                    if (tag.IndexOf('|') >= 0 || tag.IndexOf('#') >= 0)
                        return null;
                    cleanTags.Add(tag);
                }

                if (cleanTags.Count == 0)
                    return null;

                var clauses = new List<string>(cleanTags.Count * 2 - 1);
                for (int i = 0; i < cleanTags.Count; i++)
                {
                    if (i > 0)
                        clauses.Add("3|1|0|;0|0||0|1|1|0|0|0;0||");
                    // Native EPLAN ReportBlock FilterSchemaData criterion:
                    // CriteriaType=0 (property), Activ=1, Negation=0, PropDescr=20006;0 (Full DT), Operator=0 (=)
                    clauses.Add("0|1|0|20006;0|0|" + cleanTags[i] + "|0|1|1|0|0|0;0||");
                }
                return String.Join("#", clauses.ToArray());
            }

            private static bool ApplyReportBlockFilters(
                ReportBlock block,
                DocumentType type,
                string plcFilterData,
                bool pruneUnusedArticles)
            {
                if (block == null || !block.IsValid)
                    return false;
                if ((type == DocumentType.PLCCardOverview || type == DocumentType.PLCDiagram) &&
                    !String.IsNullOrWhiteSpace(plcFilterData))
                {
                    string existing = SafeReadString(() => block.FilterSchemaData);
                    if (String.Equals(existing, plcFilterData, StringComparison.Ordinal))
                        return false;
                    try
                    {
                        block.FilterSchemaData = plcFilterData;
                        return true;
                    }
                    catch (BaseException) { return false; }
                    catch (InvalidOperationException) { return false; }
                }
                if (pruneUnusedArticles &&
                    (type == DocumentType.PartsSumList || type == DocumentType.PartsList))
                {
                    string existing = SafeReadString(() => block.FilterSchemaData);
                    if (!String.IsNullOrWhiteSpace(existing))
                        return false;
                    try
                    {
                        block.FilterSchemaData = BomNonEmptyPartFilterSchemaData;
                        return true;
                    }
                    catch (BaseException) { return false; }
                    catch (InvalidOperationException) { return false; }
                }
                return false;
            }

            private static void ApplyReportFiltersToExistingPages(
                Project project,
                string plcFilterData,
                bool pruneUnusedArticles)
            {
                foreach (var page in GetValidPages(project))
                {
                    var block = page.ReportBlock;
                    if (block != null && block.IsValid)
                        ApplyReportBlockFilters(block, block.Type, plcFilterData, pruneUnusedArticles);
                }
            }

            private static void ApplyReportFiltersAndUpdatePages(
                Project project,
                Reports reports,
                string plcFilterData,
                bool pruneUnusedArticles)
            {
                var candidatePages = GetValidPages(project)
                    .Where(p => p.ReportBlock != null && p.ReportBlock.IsValid &&
                                (p.ReportBlock.Type == DocumentType.PLCCardOverview ||
                                 p.ReportBlock.Type == DocumentType.PLCDiagram ||
                                 p.ReportBlock.Type == DocumentType.PartsSumList ||
                                 p.ReportBlock.Type == DocumentType.PartsList))
                    .ToArray();
                foreach (var page in candidatePages)
                {
                    if (!page.IsValid || page.ReportBlock == null || !page.ReportBlock.IsValid)
                        continue;
                    if (!ApplyReportBlockFilters(page.ReportBlock, page.ReportBlock.Type, plcFilterData, pruneUnusedArticles))
                        continue;
                    try
                    {
                        reports.Update(page);
                    }
                    catch (BaseException) { }
                    catch (ApplicationException) { }
                }
            }

            private static void AnalyzePlcDeviceCapabilities(
                Project project,
                out HashSet<string> realPlcIoDevices,
                out HashSet<string> busOnlyDevices,
                out bool hasRealPlc)
            {
                realPlcIoDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                busOnlyDevices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                hasRealPlc = false;

                var functions = new DMObjectsFinder(project).GetFunctions(null);
                if (functions == null) return;

                var hasIoByTag = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var hasBusByTag = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var hasPlcObjByTag = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var allTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < functions.Length; i++)
                {
                    Function item = functions[i];
                    if (item == null || !item.IsValid || item.IsTemplate)
                        continue;

                    string tag = StripDevicePinSuffix(item.Name);
                    bool isBus = IsBusPortFunction(item);
                    bool isRealIo = IsRealPlcIoChannelFunction(item);
                    bool isPlcObj = item is PLC;

                    if (tag.Length == 0)
                    {
                        if (isRealIo || (isPlcObj && !isBus))
                            hasRealPlc = true;
                        continue;
                    }

                    if (isBus || isRealIo || isPlcObj)
                        allTags.Add(tag);
                    if (isRealIo)
                        hasIoByTag.Add(tag);
                    if (isBus)
                        hasBusByTag.Add(tag);
                    if (isPlcObj)
                        hasPlcObjByTag.Add(tag);
                }

                foreach (string tag in allTags)
                {
                    bool hasIo = hasIoByTag.Contains(tag);
                    bool hasBus = hasBusByTag.Contains(tag);
                    bool hasPlcObj = hasPlcObjByTag.Contains(tag);

                    if (hasIo || (hasPlcObj && !hasBus))
                    {
                        realPlcIoDevices.Add(tag);
                        hasRealPlc = true;
                    }
                    else if (hasBus)
                    {
                        busOnlyDevices.Add(tag);
                    }
                }
            }

            private static bool TextContainsDeviceTag(string text, string fullTag)
            {
                if (String.IsNullOrWhiteSpace(text) || String.IsNullOrWhiteSpace(fullTag))
                    return false;
                if (text.IndexOf(fullTag, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                int dash = fullTag.LastIndexOf('-');
                string shortTag = dash >= 0 && dash < fullTag.Length - 1 ? fullTag.Substring(dash + 1) : fullTag;
                if (shortTag.Length < 3)
                    return false;
                int idx = 0;
                while ((idx = text.IndexOf(shortTag, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    bool leftOk = idx == 0 || !Char.IsLetterOrDigit(text[idx - 1]);
                    int after = idx + shortTag.Length;
                    bool rightOk = after >= text.Length || !Char.IsLetterOrDigit(text[after]);
                    if (leftOk && rightOk)
                        return true;
                    idx = after;
                }
                return false;
            }

            private static HashSet<string> CollectPlcReportPageDeviceTags(
                Page page,
                HashSet<string> realPlcIoDevices,
                HashSet<string> busOnlyDevices)
            {
                var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                Placement[] placements = null;
                try { placements = page.AllPlacements; }
                catch (BaseException) { placements = null; }

                if (placements != null)
                {
                    for (int i = 0; i < placements.Length; i++)
                    {
                        var pht = placements[i] as PlaceHolderText;
                        if (pht == null || !pht.IsValid) continue;
                        StorableObject src = null;
                        try { src = pht.SourceObject; }
                        catch (BaseException) { src = null; }
                        var srcFn = src as Function;
                        if (srcFn != null && srcFn.IsValid)
                        {
                            string tag = StripDevicePinSuffix(srcFn.Name);
                            if (tag.Length > 0)
                                found.Add(tag);
                        }
                    }
                }

                if (found.Count > 0)
                    return found;

                ReportBlock block = page.ReportBlock;
                if (block != null && block.IsValid)
                {
                    string blockTag = StripDevicePinSuffix(SafeReadString(() => block.DeviceTag));
                    if (blockTag.Length > 0)
                    {
                        found.Add(blockTag);
                        return found;
                    }
                }

                if (placements != null)
                {
                    for (int i = 0; i < placements.Length; i++)
                    {
                        Placement pl = placements[i];
                        if (pl == null || !pl.IsValid) continue;
                        string content = "";
                        var pht = pl as PlaceHolderText;
                        if (pht != null)
                            content = SafeReadString(() => pht.Contents);
                        else
                        {
                            var txt = pl as G.Text;
                            if (txt != null)
                                content = SafeReadString(() => txt.Contents);
                        }
                        if (String.IsNullOrWhiteSpace(content)) continue;

                        foreach (string tag in realPlcIoDevices)
                        {
                            if (TextContainsDeviceTag(content, tag))
                                found.Add(tag);
                        }
                        foreach (string tag in busOnlyDevices)
                        {
                            if (TextContainsDeviceTag(content, tag))
                                found.Add(tag);
                        }
                    }
                }

                return found;
            }

            private static int PruneEmptyBusOnlyPlcReportPages(
                Project project,
                HashSet<string> realPlcIoDevices,
                HashSet<string> busOnlyDevices,
                Dictionary<DocumentType, StandardReportEntry> entriesByType)
            {
                if (busOnlyDevices == null || busOnlyDevices.Count == 0)
                    return 0;

                int removed = 0;
                Page[] pages = GetValidPages(project);
                for (int i = 0; i < pages.Length; i++)
                {
                    Page page = pages[i];
                    ReportBlock block = page.ReportBlock;
                    DocumentType effectiveType = (block != null && block.IsValid) ? block.Type : page.PageType;
                    if (effectiveType != DocumentType.PLCDiagram && effectiveType != DocumentType.PLCCardOverview)
                        continue;

                    HashSet<string> pageDevices = CollectPlcReportPageDeviceTags(page, realPlcIoDevices, busOnlyDevices);
                    if (pageDevices.Count == 0)
                        continue;

                    bool anyRealPlc = pageDevices.Any(tag => realPlcIoDevices.Contains(tag));
                    bool allBusOnly = pageDevices.All(tag => busOnlyDevices.Contains(tag));
                    if (!anyRealPlc && allBusOnly)
                    {
                        try
                        {
                            page.Remove();
                            removed++;
                        }
                        catch (BaseException) { }
                        catch (InvalidOperationException) { }
                    }
                }

                if (removed > 0 && entriesByType != null)
                {
                    var remaining = ReadPresentReportPages(project);
                    DocumentType[] plcTypes = new[] { DocumentType.PLCDiagram, DocumentType.PLCCardOverview };
                    for (int i = 0; i < plcTypes.Length; i++)
                    {
                        DocumentType t = plcTypes[i];
                        StandardReportEntry entry;
                        ReportPageInfo info;
                        if (entriesByType.TryGetValue(t, out entry) && remaining.TryGetValue(t, out info))
                            entry.StartPage = info.PageName;
                    }
                }

                return removed;
            }

            private static void ScanReportableCapabilities(
                Project project,
                out bool hasTerminals,
                out bool hasCables,
                out bool hasPlc,
                out HashSet<string> realPlcIoDevices,
                out HashSet<string> busOnlyDevices)
            {
                hasTerminals = false;
                hasCables = false;
                hasPlc = false;

                var functions = new DMObjectsFinder(project).GetFunctions(null);
                if (functions != null)
                {
                    foreach (var item in functions)
                    {
                        if (item == null || !item.IsValid || item.IsTemplate)
                            continue;
                        if (!hasTerminals && (item is Terminal || item is TerminalStrip) && !(item is BusTerminal))
                            hasTerminals = true;
                        if (!hasCables && item is Cable)
                            hasCables = true;
                        if (hasTerminals && hasCables)
                            break;
                    }
                }

                AnalyzePlcDeviceCapabilities(project, out realPlcIoDevices, out busOnlyDevices, out hasPlc);
            }

            private static HashSet<DocumentType> PresentReportTypes(IEnumerable<Page> pages)
            {
                var result = new HashSet<DocumentType>();
                if (pages == null) return result;
                foreach (var page in pages)
                {
                    if (page == null || !page.IsValid)
                        continue;
                    var block = page.ReportBlock;
                    if (block != null && block.IsValid && !String.IsNullOrWhiteSpace(block.FormName))
                        result.Add(block.Type);
                    if (page.PageType == DocumentType.TitlePage)
                    {
                        string formular = ReadPageFormular(page);
                        if (!String.IsNullOrWhiteSpace(formular))
                            result.Add(DocumentType.TitlePage);
                    }
                }
                return result;
            }

            private static Dictionary<DocumentType, ReportPageInfo> ReadPresentReportPages(Project project)
            {
                var map = new Dictionary<DocumentType, ReportPageInfo>();
                foreach (var page in GetValidPages(project))
                {
                    var block = page.ReportBlock;
                    if (block != null && block.IsValid && !String.IsNullOrWhiteSpace(block.FormName))
                    {
                        if (!map.ContainsKey(block.Type))
                        {
                            map[block.Type] = new ReportPageInfo
                            {
                                Page = page,
                                PageName = page.Name,
                                FormName = block.FormName
                            };
                        }
                    }
                    if (page.PageType == DocumentType.TitlePage && !map.ContainsKey(DocumentType.TitlePage))
                    {
                        string formular = ReadPageFormular(page);
                        if (!String.IsNullOrWhiteSpace(formular))
                        {
                            map[DocumentType.TitlePage] = new ReportPageInfo
                            {
                                Page = page,
                                PageName = page.Name,
                                FormName = formular
                            };
                        }
                    }
                }
                return map;
            }

            private static void ApplyOverrideToExistingReportPages(Project project, DocumentType type, string formFileName)
            {
                string stem = Path.GetFileNameWithoutExtension(formFileName);
                foreach (var page in GetValidPages(project))
                {
                    var block = page.ReportBlock;
                    if (block != null && block.IsValid && block.Type == type)
                    {
                        if (!String.Equals(block.FormName, stem, StringComparison.OrdinalIgnoreCase))
                        {
                            block.FormName = stem;
                            SetUpdateUsingThisForm(block, true);
                        }
                    }
                    else if (type == DocumentType.TitlePage && page.PageType == DocumentType.TitlePage)
                    {
                        page.Properties.PAGE_FORMULAR = stem;
                    }
                }
            }

            private static void FillMissingReportTitles(Project project)
            {
                foreach (var page in GetValidPages(project))
                {
                    var block = page.ReportBlock;
                    if (block == null || !block.IsValid || page.PageType == DocumentType.TitlePage)
                        continue;
                    string currentTitle = SafeReadString(() => page.Properties.PAGE_NOMINATIOMN);
                    if (!String.IsNullOrWhiteSpace(currentTitle))
                        continue;
                    var localized = CreateReportTitle(block.Type);
                    block.ManualPageDescription = localized;
                    page.Properties.PAGE_NOMINATIOMN = localized;
                }
            }

            private static string AllocateStartPage(
                Project project, DocumentType type, int preferredCounter, StandardReportsConfig config)
            {
                var pages = GetValidPages(project);
                var used = new HashSet<string>(
                    pages.Select(p => p.Name ?? ""), StringComparer.OrdinalIgnoreCase);

                bool isCover = type == DocumentType.TitlePage;
                string prefix = ResolveStructurePrefix(pages, config);

                if (isCover)
                {
                    var candidates = new List<string>();
                    if (preferredCounter >= 0)
                        candidates.Add(preferredCounter.ToString(CultureInfo.InvariantCulture));
                    for (int i = 1; i <= 9; i++)
                    {
                        string text = i.ToString(CultureInfo.InvariantCulture);
                        if (!candidates.Contains(text))
                            candidates.Add(text);
                    }
                    for (int i = 1; i <= pages.Length + 10; i++)
                        candidates.Add("1." + i.ToString(CultureInfo.InvariantCulture));

                    foreach (string counterText in candidates)
                    {
                        string candidate = prefix + counterText;
                        if (IsPageSlotFree(used, candidate))
                            return candidate;
                    }
                }
                else
                {
                    int start = preferredCounter >= 1 ? preferredCounter : config.ReportBandStart;
                    int limit = start + 10000;
                    for (int counter = start; counter <= limit; counter++)
                    {
                        string candidate = prefix + counter.ToString(CultureInfo.InvariantCulture);
                        if (IsPageSlotFree(used, candidate))
                            return candidate;
                    }
                }

                throw new InvalidOperationException(
                    "Unable to allocate a free report page slot for " + type + " under prefix '" + prefix + "'.");
            }

            private static bool IsPageSlotFree(HashSet<string> used, string candidate)
            {
                foreach (string existing in used)
                {
                    if (String.Equals(existing, candidate, StringComparison.OrdinalIgnoreCase) ||
                        existing.StartsWith(candidate + ".", StringComparison.OrdinalIgnoreCase))
                        return false;
                }
                return true;
            }

            private static string ResolveStructurePrefix(Page[] pages, StandardReportsConfig config)
            {
                var designPages = pages.Where(IsDeliveryDesignPage).ToArray();
                // Always prefer explicit config.Plant/config.Location; otherwise fall back to the first (primary) design cabinet.
                Page anchor = designPages.Length != 0
                    ? designPages[0]
                    : (pages.Length != 0 ? pages[0] : null);

                string detectedPlant = "";
                string detectedLocation = "";
                if (anchor != null)
                    ExtractStructureParts(anchor, out detectedPlant, out detectedLocation);

                string plant = !String.IsNullOrWhiteSpace(config.Plant)
                    ? config.Plant.Trim().TrimStart('=')
                    : detectedPlant;
                string location = !String.IsNullOrWhiteSpace(config.Location)
                    ? config.Location.Trim().TrimStart('+')
                    : detectedLocation;

                return (plant.Length != 0 ? "=" + plant : "") +
                       (location.Length != 0 ? "+" + location : "") + "/";
            }

            private static void ExtractStructureParts(Page page, out string plant, out string location)
            {
                plant = "";
                location = "";
                string name = page.Name ?? "";
                int slash = name.LastIndexOf('/');
                string head = slash >= 0 ? name.Substring(0, slash) : "";

                var plantMatch = PlantTokenPattern.Match(head);
                if (plantMatch.Success)
                    plant = plantMatch.Groups[1].Value.Trim();

                var locMatch = LocationTokenPattern.Match(head);
                if (locMatch.Success)
                    location = locMatch.Groups[1].Value.Trim();

                if (plant.Length == 0)
                    plant = SafeReadString(() => page.Properties.DESIGNATION_PLANT).Trim().TrimStart('=');
                if (location.Length == 0)
                    location = SafeReadString(() => page.Properties.DESIGNATION_LOCATION).Trim().TrimStart('+');
            }

            private static bool IsDeliveryDesignPage(Page page)
            {
                if (page == null || !page.IsValid)
                    return false;
                var block = page.ReportBlock;
                if (block != null && block.IsValid)
                    return false;
                if (page.PageType == DocumentType.TitlePage ||
                    page.PageType == DocumentType.TableOfContents ||
                    page.PageType == DocumentType.ExternalDocument)
                    return false;
                return !DocumentTypeManager.IsEvaluationPage(page.PageType);
            }

            private static Page[] GetValidPages(Project project)
            {
                if (project == null || project.Pages == null)
                    return new Page[0];
                return project.Pages.Where(p => p != null && p.IsValid).ToArray();
            }

            private static HashSet<string> ReadProjectFormNames(Masterdata masterdata, Project project)
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var entries = masterdata.get_ProjectEntries(project);
                if (entries == null) return set;
                foreach (string item in entries)
                {
                    if (String.IsNullOrWhiteSpace(item)) continue;
                    string name = Path.GetFileName(item.Trim());
                    if (!String.IsNullOrWhiteSpace(name))
                        set.Add(name);
                }
                return set;
            }

            private static string[] ReadSystemFormNames(Masterdata masterdata)
            {
                var list = new List<string>();
                StringCollection entries = null;
                try { entries = masterdata.SystemEntries; }
                catch (BaseException) { }
                catch (InvalidOperationException) { }

                if (entries == null) return new string[0];
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string item in entries)
                {
                    if (String.IsNullOrWhiteSpace(item)) continue;
                    string name = Path.GetFileName(item.Trim());
                    if (!String.IsNullOrWhiteSpace(name) && seen.Add(name))
                        list.Add(name);
                }
                return list.ToArray();
            }

            private static HashSet<string> ExtractPlotFrameStems(HashSet<string> masterdataEntries)
            {
                var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (masterdataEntries == null) return stems;
                foreach (string entry in masterdataEntries)
                {
                    if (String.IsNullOrWhiteSpace(entry)) continue;
                    string fileName = Path.GetFileName(entry.Trim());
                    if (String.Equals(Path.GetExtension(fileName), ".fn1", StringComparison.OrdinalIgnoreCase))
                    {
                        string stem = Path.GetFileNameWithoutExtension(fileName);
                        if (!String.IsNullOrWhiteSpace(stem))
                            stems.Add(stem);
                    }
                }
                return stems;
            }

            private static string NormalizeFrameStem(string raw)
            {
                if (String.IsNullOrWhiteSpace(raw)) return "";
                string fileName = Path.GetFileName(raw.Trim());
                string stem = Path.GetFileNameWithoutExtension(fileName);
                return String.IsNullOrWhiteSpace(stem) ? "" : stem.Trim();
            }

            private static string ReadProjectDefaultPlotFrameStem(Project project)
            {
                try
                {
                    using (var settings = new ProjectSettings(project))
                    {
                        string[] keys = new[] { "TrDMProject.Frame", "PROJECT.TrDMProject.Frame" };
                        for (int i = 0; i < keys.Length; i++)
                        {
                            if (!settings.ExistSetting(keys[i]))
                                continue;
                            string val = settings.GetStringSetting(keys[i], 0);
                            string stem = NormalizeFrameStem(val);
                            if (stem.Length > 0)
                                return stem;
                        }
                    }
                }
                catch (BaseException) { }
                catch (InvalidOperationException) { }
                catch (NullReferenceException) { }
                return "";
            }

            private static string ReadPagePlotFrameName(Page page)
            {
                if (page == null || !page.IsValid) return "";
                try
                {
                    return SafeReadString(() => page.PlotFrame.Name);
                }
                catch (BaseException) { return ""; }
                catch (InvalidOperationException) { return ""; }
                catch (NullReferenceException) { return ""; }
            }

            private static string ResolveDefaultPlotFrame(Project project, HashSet<string> embeddedPlotFrames)
            {
                var candidates = new List<string>();
                string fromSettings = ReadProjectDefaultPlotFrameStem(project);
                if (fromSettings.Length > 0)
                    candidates.Add(fromSettings);

                Page[] pages = GetValidPages(project);
                for (int i = 0; i < pages.Length; i++)
                {
                    if (!IsDeliveryDesignPage(pages[i]))
                        continue;
                    string fromProp = NormalizeFrameStem(SafeReadString(() => pages[i].Properties.PAGE_FORMPLOT));
                    if (fromProp.Length > 0)
                    {
                        candidates.Add(fromProp);
                        break;
                    }
                    string fromLive = NormalizeFrameStem(ReadPagePlotFrameName(pages[i]));
                    if (fromLive.Length > 0)
                    {
                        candidates.Add(fromLive);
                        break;
                    }
                }

                candidates.Add("STANDARD_IEC_A4_LANDSCAPE");

                if (embeddedPlotFrames != null && embeddedPlotFrames.Count > 0)
                {
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        if (embeddedPlotFrames.Contains(candidates[i]))
                            return candidates[i];
                    }
                    return embeddedPlotFrames.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).First();
                }

                return candidates[0];
            }

            private static void EnsureProjectDefaultPlotFrameSetting(Project project, string defaultPlotFrameStem)
            {
                if (String.IsNullOrWhiteSpace(defaultPlotFrameStem))
                    return;
                try
                {
                    using (var settings = new ProjectSettings(project))
                    {
                        string[] keys = new[] { "TrDMProject.Frame", "PROJECT.TrDMProject.Frame" };
                        for (int i = 0; i < keys.Length; i++)
                        {
                            if (!settings.ExistSetting(keys[i]))
                                continue;
                            string existing = settings.GetStringSetting(keys[i], 0);
                            if (String.IsNullOrWhiteSpace(existing))
                                settings.SetStringSetting(keys[i], defaultPlotFrameStem + ".fn1", 0);
                            break;
                        }
                    }
                }
                catch (BaseException) { }
                catch (InvalidOperationException) { }
                catch (NullReferenceException) { }
            }

            private static bool IsReportOrTitlePage(Page page)
            {
                if (page == null || !page.IsValid)
                    return false;
                if (page.ReportBlock != null && page.ReportBlock.IsValid)
                    return true;
                if (page.PageType == DocumentType.TitlePage)
                    return true;
                return DocumentTypeManager.IsEvaluationPage(page.PageType);
            }

            private static void EnsureReportPagesPlotFrame(
                Project project,
                string defaultPlotFrameStem,
                HashSet<string> embeddedPlotFrames)
            {
                if (String.IsNullOrWhiteSpace(defaultPlotFrameStem))
                    return;
                bool hasKnownFrames = embeddedPlotFrames != null && embeddedPlotFrames.Count > 0;
                foreach (var page in GetValidPages(project))
                {
                    if (!IsReportOrTitlePage(page))
                        continue;
                    string propStem = NormalizeFrameStem(SafeReadString(() => page.Properties.PAGE_FORMPLOT));
                    string liveStem = NormalizeFrameStem(ReadPagePlotFrameName(page));
                    bool missingProp = propStem.Length == 0;
                    bool missingLive = liveStem.Length == 0;
                    bool invalidProp = hasKnownFrames && propStem.Length > 0 && !embeddedPlotFrames.Contains(propStem);
                    if (missingProp || missingLive || invalidProp)
                    {
                        try
                        {
                            page.Properties.PAGE_FORMPLOT = defaultPlotFrameStem;
                        }
                        catch (BaseException) { }
                        catch (InvalidOperationException) { }
                    }
                }
            }

            private static bool ContainsFormName(HashSet<string> formNames, string formFileName)
            {
                if (formNames == null || String.IsNullOrWhiteSpace(formFileName))
                    return false;
                string cleanFile = Path.GetFileName(formFileName.Trim());
                if (String.IsNullOrWhiteSpace(cleanFile))
                    return false;
                if (formNames.Contains(cleanFile))
                    return true;
                string targetStem = Path.GetFileNameWithoutExtension(cleanFile);
                string targetExt = Path.GetExtension(cleanFile);
                if (!String.IsNullOrWhiteSpace(targetStem) && formNames.Contains(targetStem))
                    return true;
                foreach (string entry in formNames)
                {
                    if (String.IsNullOrWhiteSpace(entry))
                        continue;
                    string entryFile = Path.GetFileName(entry.Trim());
                    if (String.Equals(entryFile, cleanFile, StringComparison.OrdinalIgnoreCase))
                        return true;
                    string entryStem = Path.GetFileNameWithoutExtension(entryFile);
                    string entryExt = Path.GetExtension(entryFile);
                    if (!String.IsNullOrWhiteSpace(targetStem) &&
                        String.Equals(entryStem, targetStem, StringComparison.OrdinalIgnoreCase) &&
                        (String.IsNullOrEmpty(entryExt) || String.IsNullOrEmpty(targetExt) ||
                         String.Equals(entryExt, targetExt, StringComparison.OrdinalIgnoreCase)))
                    {
                        return true;
                    }
                }
                return false;
            }

            private static void ImportFormIntoProject(
                Project project,
                string resolvedForm,
                string formFileName,
                HashSet<string> embeddedForms,
                bool refresh)
            {
                bool alreadyEmbedded = ContainsFormName(embeddedForms, formFileName);
                bool hasExternalPath = IsFilePathWithDirectory(resolvedForm);

                if (!refresh && alreadyEmbedded)
                    return;
                if (alreadyEmbedded && !hasExternalPath)
                    return;

                HashSet<string> refreshed;
                if (hasExternalPath)
                {
                    string fullPath = Path.GetFullPath(resolvedForm);
                    if (!File.Exists(fullPath))
                        throw new FileNotFoundException("The requested report form file does not exist.", fullPath);

                    string directory = Path.GetDirectoryName(fullPath);
                    refreshed = InMasterDataFormsDirectory(directory, () =>
                    {
                        using (var localMd = new Masterdata())
                        {
                            try
                            {
                                ExecuteAddToProject(localMd, project, formFileName);
                            }
                            catch (IOException)
                            {
                                if (!alreadyEmbedded)
                                    throw;
                            }
                            catch (BaseException)
                            {
                                if (!alreadyEmbedded)
                                    throw;
                            }
                            return ReadProjectFormNames(localMd, project);
                        }
                    });
                }
                else
                {
                    using (var localMd = new Masterdata())
                    {
                        ExecuteAddToProject(localMd, project, formFileName);
                        refreshed = ReadProjectFormNames(localMd, project);
                    }
                }

                if (!ContainsFormName(refreshed, formFileName))
                {
                    if (alreadyEmbedded)
                        return;
                    throw new IOException(
                        "Imported report form '" + formFileName + "' could not be read back from project master data.");
                }
                embeddedForms.UnionWith(refreshed);
            }

            private static void ExecuteAddToProject(Masterdata masterdata, Project project, string formFileName)
            {
                var names = new StringCollection();
                names.Add(formFileName);
                Hashtable importErrors = masterdata.AddToProjectEx(project, names);
                if (importErrors != null && importErrors.Count != 0)
                {
                    var keys = importErrors.Keys.Cast<object>().Select(k => Convert.ToString(k, CultureInfo.InvariantCulture));
                    throw new IOException("Native project master data import failed for: " + String.Join(", ", keys));
                }
            }

            private static T InMasterDataFormsDirectory<T>(string directory, Func<T> operation)
            {
                const string settingKey = "USER.TrDMProject.Masterdata.Pathnames.Forms";
                string target = Path.GetFullPath(directory);

                using (var guard = new Mutex(false, @"Local\EplanEngineering_Masterdata_Forms"))
                {
                    try { guard.WaitOne(); }
                    catch (AbandonedMutexException) { /* this process now owns the mutex */ }
                    try
                    {
                        var settings = new Settings();
                        string original = settings.GetStringSetting(settingKey, 0) ?? "";
                        string originalFull = SafeGetFullPath(SafeSubstitutePath(original) ?? original);
                        if (originalFull != null &&
                            String.Equals(originalFull.TrimEnd('\\', '/'), target.TrimEnd('\\', '/'),
                                StringComparison.OrdinalIgnoreCase))
                        {
                            return operation();
                        }

                        settings.SetStringSetting(settingKey, target, 0);
                        try
                        {
                            string active = settings.GetStringSetting(settingKey, 0) ?? "";
                            string activeFull = SafeGetFullPath(active);
                            if (activeFull == null ||
                                !String.Equals(activeFull.TrimEnd('\\', '/'), target.TrimEnd('\\', '/'),
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                throw new IOException("EPLAN did not activate the requested master data Forms directory.");
                            }
                            return operation();
                        }
                        finally
                        {
                            string current = settings.GetStringSetting(settingKey, 0) ?? "";
                            string currentFull = SafeGetFullPath(current);
                            if (currentFull != null &&
                                String.Equals(currentFull.TrimEnd('\\', '/'), target.TrimEnd('\\', '/'),
                                    StringComparison.OrdinalIgnoreCase))
                            {
                                settings.SetStringSetting(settingKey, original, 0);
                            }
                        }
                    }
                    finally
                    {
                        guard.ReleaseMutex();
                    }
                }
            }

            private static bool IsFilePathWithDirectory(string value)
            {
                return !String.IsNullOrWhiteSpace(value) &&
                    (value.IndexOf('\\') >= 0 || value.IndexOf('/') >= 0);
            }

            private static bool IsMdFormsVariableToken(string value)
            {
                string trimmed = value.Trim().TrimEnd('\\', '/');
                return String.Equals(trimmed, "$(MD_FORMS)", StringComparison.OrdinalIgnoreCase);
            }

            private static string ExpandDirectoryPath(string rawDir)
            {
                if (rawDir.IndexOf("$(", StringComparison.Ordinal) >= 0)
                    return SafeSubstitutePath(rawDir);
                return rawDir;
            }

            private static string SafeSubstitutePath(string raw)
            {
                if (String.IsNullOrWhiteSpace(raw))
                    return null;
                try
                {
                    string expanded = PathMap.SubstitutePath(raw.Trim());
                    if (String.IsNullOrWhiteSpace(expanded) ||
                        expanded.IndexOf("$(", StringComparison.Ordinal) >= 0)
                        return null;
                    return expanded.Trim();
                }
                catch (BaseException) { return null; }
                catch (InvalidOperationException) { return null; }
                catch (NotSupportedException) { return null; }
                catch (ArgumentException) { return null; }
            }

            private static string SafeGetFullPath(string path)
            {
                if (String.IsNullOrWhiteSpace(path))
                    return null;
                try { return Path.GetFullPath(path); }
                catch (ArgumentException) { return null; }
                catch (NotSupportedException) { return null; }
                catch (PathTooLongException) { return null; }
                catch (SecurityException) { return null; }
            }

            private static bool IsSameOrSubdirectory(string candidateDir, string rootDir)
            {
                string fullCandidate = SafeGetFullPath(candidateDir);
                string fullRoot = SafeGetFullPath(rootDir);
                if (fullCandidate == null || fullRoot == null)
                    return false;
                string normCandidate = fullCandidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string normRoot = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (String.Equals(normCandidate, normRoot, StringComparison.OrdinalIgnoreCase))
                    return true;
                return normCandidate.StartsWith(normRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }

            private static void SetUpdateUsingThisForm(ReportBlock block, bool value)
            {
                var property = typeof(ReportBlock).GetProperty("UpdateUsingThisForm");
                if (property != null && property.CanWrite)
                    property.SetValue(block, value, null);
            }

            private static string FormatFormWithExtension(string formName, DocumentType type)
            {
                if (String.IsNullOrWhiteSpace(formName))
                    return null;
                string fileName = Path.GetFileName(formName.Trim());
                if (!String.IsNullOrEmpty(Path.GetExtension(fileName)))
                    return fileName;
                string ext = GetFormExtension(type);
                return ext != null ? fileName + ext : fileName;
            }

            private static string ReadPageFormular(Page page)
            {
                try
                {
                    if (page.Properties == null || page.Properties.PAGE_FORMULAR.IsEmpty)
                        return "";
                    return (string)page.Properties.PAGE_FORMULAR ?? "";
                }
                catch (EmptyPropertyException) { return ""; }
                catch (PropertyNotFoundException) { return ""; }
                catch (NullReferenceException) { return ""; }
            }

            private static string ReadSymbolName(Function item)
            {
                return SafeReadString(() => item.SymbolVariant.SymbolName);
            }

            private static string SafeReadString(Func<object> getter)
            {
                try
                {
                    object value = getter();
                    return value == null ? "" : (Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
                }
                catch (EmptyPropertyException) { return ""; }
                catch (PropertyNotFoundException) { return ""; }
                catch (NullReferenceException) { return ""; }
            }

            private static MultiLangString CreateReportTitle(DocumentType type)
            {
                string en = ReportTypeTitleEn(type);
                string zh = ReportTypeTitleZh(type);
                var localized = new MultiLangString();
                localized.AddString(ISOCode.Language.L_en_US, en);
                localized.AddString(ISOCode.Language.L_zh_CN, zh);
                localized.AddString(ISOCode.Language.L___, en);
                return localized;
            }

            private static string ReportTypeTitleEn(DocumentType type)
            {
                switch (type)
                {
                    case DocumentType.TitlePage: return "Title Page";
                    case DocumentType.TableOfContents: return "Table of Contents";
                    case DocumentType.PartsSumList: return "Parts Summary";
                    case DocumentType.PartsList: return "Parts List";
                    case DocumentType.InterconnectDiagram: return "Cable Connection Diagram";
                    case DocumentType.CableOverview: return "Cable Overview";
                    case DocumentType.CableConnectionDiagram: return "Cable Wiring Diagram";
                    case DocumentType.TerminalConnectiondiagram: return "Terminal Connection Diagram";
                    case DocumentType.TerminalLineupDiagram: return "Terminal Line-up Diagram";
                    case DocumentType.TerminalStripOverview: return "Terminal Strip Overview";
                    case DocumentType.TerminalDiagram: return "Terminal Diagram";
                    case DocumentType.PLCDiagram: return "PLC Diagram";
                    case DocumentType.PLCCardOverview: return "PLC Card Overview";
                    case DocumentType.ConnectionList: return "Connection List";
                    case DocumentType.StructIdentifierOverview: return "Structure Identifier Overview";
                    case DocumentType.DeviceList: return "Device List";
                    case DocumentType.PlugOverview: return "Plug Overview";
                    case DocumentType.PlugConnectionDiagram: return "Plug Connection Diagram";
                    case DocumentType.PotentialOverview: return "Potential Overview";
                    case DocumentType.RevisionOverview: return "Revision Overview";
                    default: return type.ToString();
                }
            }

            private static string ReportTypeTitleZh(DocumentType type)
            {
                switch (type)
                {
                    case DocumentType.TitlePage: return "封面";
                    case DocumentType.TableOfContents: return "目录";
                    case DocumentType.PartsSumList: return "部件汇总表";
                    case DocumentType.PartsList: return "部件明细表";
                    case DocumentType.InterconnectDiagram: return "电缆连接图";
                    case DocumentType.CableOverview: return "电缆总览";
                    case DocumentType.CableConnectionDiagram: return "电缆接线图";
                    case DocumentType.TerminalConnectiondiagram: return "端子接线图";
                    case DocumentType.TerminalLineupDiagram: return "端子排图";
                    case DocumentType.TerminalStripOverview: return "端子排总览";
                    case DocumentType.TerminalDiagram: return "端子图表";
                    case DocumentType.PLCDiagram: return "PLC 图表";
                    case DocumentType.PLCCardOverview: return "PLC 卡总览";
                    case DocumentType.ConnectionList: return "连接列表";
                    case DocumentType.StructIdentifierOverview: return "结构标识符总览";
                    case DocumentType.DeviceList: return "设备清单";
                    case DocumentType.PlugOverview: return "插头总览";
                    case DocumentType.PlugConnectionDiagram: return "插头连接图";
                    case DocumentType.PotentialOverview: return "电位总览";
                    case DocumentType.RevisionOverview: return "修订总览";
                    default: return type.ToString();
                }
            }
        }
    }
}
