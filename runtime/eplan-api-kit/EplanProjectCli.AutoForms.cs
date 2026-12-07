using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;
using DocumentType = Eplan.EplApi.DataModel.DocumentTypeManager.DocumentType;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        /// <summary>Scored report-form candidate discovered from master data or bundled skill templates.</summary>
        public sealed class ReportFormCandidate
        {
            public string FullPath { get; set; }
            public string FileName { get; set; }
            public string FormName { get; set; }
            public string Extension { get; set; }
            public string Category { get; set; }
            public int Score { get; set; }
            public string SourceKind { get; set; }
            public string DetectedLocale { get; set; }
            public string[] ScoreReasons { get; set; }
        }

        /// <summary>Deterministic auto-discovery result across localized EPLAN form directories.</summary>
        public sealed class AutoFormDiscoveryResult
        {
            public string PreferredLocale { get; set; }
            public string[] ScannedDirectories { get; set; }
            public Dictionary<string, ReportFormCandidate> SelectedByExtension { get; set; }
            public Dictionary<string, ReportFormCandidate> SelectedByCategory { get; set; }
            public Dictionary<string, ReportFormCandidate[]> RankedByExtension { get; set; }
            public string[] MissingRequiredExtensions { get; set; }
        }

        /// <summary>Receipt returned after importing and binding auto-discovered forms to a working project.</summary>
        public sealed class AutoFormApplyResult
        {
            public AutoFormDiscoveryResult Discovery { get; set; }
            public string[] BoundForms { get; set; }
            public string[] ImportedForms { get; set; }
            public string[] SkippedExistingForms { get; set; }
            public string[] Warnings { get; set; }
        }

        // Canonical EPLAN report form extension -> category map (pure offline, no EPLAN host types).
        private static readonly KeyValuePair<string, string>[] AutoFormCategoryMap = new KeyValuePair<string, string>[]
        {
            new KeyValuePair<string, string>(".f26", "TitlePage"),
            new KeyValuePair<string, string>(".f06", "TableOfContents"),
            new KeyValuePair<string, string>(".f01", "PartsList"),
            new KeyValuePair<string, string>(".f02", "PartsSumList"),
            new KeyValuePair<string, string>(".f07", "CableConnectionDiagram"),
            new KeyValuePair<string, string>(".f09", "InterconnectDiagram"),
            new KeyValuePair<string, string>(".f10", "CableOverview"),
            new KeyValuePair<string, string>(".f11", "TerminalConnectiondiagram"),
            new KeyValuePair<string, string>(".f12", "TerminalLineupDiagram"),
            new KeyValuePair<string, string>(".f13", "TerminalDiagram"),
            new KeyValuePair<string, string>(".f14", "TerminalStripOverview"),
            new KeyValuePair<string, string>(".f15", "FrameOverview"),
            new KeyValuePair<string, string>(".f18", "PanelLayoutCaption"),
            new KeyValuePair<string, string>(".f19", "PLCDiagram"),
            new KeyValuePair<string, string>(".f20", "PLCCardOverview"),
            new KeyValuePair<string, string>(".f24", "StructIdentifierOverview"),
            new KeyValuePair<string, string>(".f27", "ConnectionList")
        };

        private static readonly string[] CoreAutoFormExtensions = new string[]
        {
            ".f26", ".f06", ".f01", ".f02", ".f09", ".f10", ".f11", ".f12", ".f13", ".f14", ".f18", ".f19", ".f20"
        };

        private static readonly string[] LocalizedFormsFolderNames = new string[]
        {
            "表格", "Forms", "Formulare"
        };

        private static readonly string[] StandardFormSubfolders = new string[]
        {
            "CM", "EPLAN", "IEC", "Company name", "Firmenname", "公司名称"
        };

        private const string BundledPanelLegendForm = "STANDARD_PANEL_4COL.f18";

        private static readonly Regex ValidAutoFormFilePattern = new Regex(
            @"^[^<>:""/\\|?*\x00-\x1f]+\.f\d{2}$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex LocaleSuffixPattern = new Regex(
            @"(?:^|[_\-.])(?<lang>[a-z]{2})[_\-](?<region>[A-Z]{2})(?:$|[_\-.])",
            RegexOptions.CultureInvariant);

        private static readonly Regex StandardStockNumberPattern = new Regex(
            @"^F(?<code1>\d{2})_(?<seq>\d{3})(?:$|_)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex UndesirableFormPattern = new Regex(
            @"(?:^|[_\-. ])(?:old|bak|backup|tmp|temp|test|copy|draft|sample|demo|obsolete)(?:$|[_\-. ])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex NonIecRegionalPattern = new Regex(
            @"(?:^|[_\-.])(?:NFPA|ANSI|GOST|JIC)(?:$|[_\-.])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static string NormalizeFormLocale(string locale)
        {
            if (String.IsNullOrWhiteSpace(locale))
                return "neutral";
            string token = locale.Trim().Replace('-', '_');
            if (String.Equals(token, "zh", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(token, "cn", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(token, "zh_CN", StringComparison.OrdinalIgnoreCase))
                return "zh_CN";
            if (String.Equals(token, "en", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(token, "en_US", StringComparison.OrdinalIgnoreCase))
                return "en_US";
            if (String.Equals(token, "en_GB", StringComparison.OrdinalIgnoreCase))
                return "en_GB";
            if (String.Equals(token, "de", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(token, "de_DE", StringComparison.OrdinalIgnoreCase))
                return "de_DE";
            var match = Regex.Match(token, @"^([a-zA-Z]{2})_([a-zA-Z]{2})$");
            if (match.Success)
                return match.Groups[1].Value.ToLowerInvariant() + "_" + match.Groups[2].Value.ToUpperInvariant();
            return token.ToLowerInvariant();
        }

        private static string FormCategoryForExtension(string extension)
        {
            if (String.IsNullOrWhiteSpace(extension))
                return "Unknown";
            string normalized = extension.StartsWith(".", StringComparison.Ordinal)
                ? extension.ToLowerInvariant()
                : "." + extension.ToLowerInvariant();
            for (int i = 0; i < AutoFormCategoryMap.Length; i++)
            {
                if (String.Equals(AutoFormCategoryMap[i].Key, normalized, StringComparison.OrdinalIgnoreCase))
                    return AutoFormCategoryMap[i].Value;
            }
            return "Form_" + normalized.TrimStart('.').ToUpperInvariant();
        }

        private static string DetectFileLocale(string fileNameWithoutExtension)
        {
            if (String.IsNullOrWhiteSpace(fileNameWithoutExtension))
                return "neutral";
            var match = LocaleSuffixPattern.Match(fileNameWithoutExtension);
            if (!match.Success)
                return "neutral";
            return match.Groups["lang"].Value.ToLowerInvariant() + "_" + match.Groups["region"].Value.ToUpperInvariant();
        }

        private static string DetectDirectoryLocale(string path)
        {
            if (String.IsNullOrWhiteSpace(path))
                return "neutral";
            string[] segments = path.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = segments.Length - 1; i >= 0; i--)
            {
                string seg = segments[i].Trim();
                if (String.Equals(seg, "表格", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(seg, "zh_CN", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(seg, "zh-CN", StringComparison.OrdinalIgnoreCase))
                    return "zh_CN";
                if (String.Equals(seg, "Formulare", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(seg, "de_DE", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(seg, "de-DE", StringComparison.OrdinalIgnoreCase))
                    return "de_DE";
                if (String.Equals(seg, "Forms", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(seg, "en_US", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(seg, "en-US", StringComparison.OrdinalIgnoreCase))
                    return "en_US";
            }
            return "neutral";
        }

        private static bool IsBundledTemplatesFormsPath(string fullPath, string fileName)
        {
            if (String.Equals(fileName, BundledPanelLegendForm, StringComparison.OrdinalIgnoreCase))
                return true;
            if (String.IsNullOrWhiteSpace(fullPath))
                return false;
            string normalized = fullPath.Replace('\\', '/');
            return normalized.IndexOf("/templates/forms/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                normalized.StartsWith("templates/forms/", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasStandardSubfolderSegment(string fullPath)
        {
            if (String.IsNullOrWhiteSpace(fullPath))
                return false;
            string[] segments = fullPath.Split(new char[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segments.Length - 1; i++)
            {
                if (String.Equals(segments[i], "CM", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(segments[i], "EPLAN", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(segments[i], "IEC", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool SameLanguageFamily(string left, string right)
        {
            if (String.IsNullOrWhiteSpace(left) || String.IsNullOrWhiteSpace(right))
                return false;
            int li = left.IndexOf('_');
            int ri = right.IndexOf('_');
            string leftLang = li > 0 ? left.Substring(0, li) : left;
            string rightLang = ri > 0 ? right.Substring(0, ri) : right;
            return String.Equals(leftLang, rightLang, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Pure offline deterministic ranking of available EPLAN form files across localized installations
        /// (Chinese 表格, English Forms, German Formulare) and bundled skill templates.
        /// </summary>
        public static Dictionary<string, ReportFormCandidate[]> RankFormCandidates(
            IEnumerable<string> availableFiles, string preferredLocale = null)
        {
            var grouped = new Dictionary<string, List<ReportFormCandidate>>(StringComparer.OrdinalIgnoreCase);
            if (availableFiles == null)
                return new Dictionary<string, ReportFormCandidate[]>(StringComparer.OrdinalIgnoreCase);

            string targetLocale = NormalizeFormLocale(preferredLocale);
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string rawPath in availableFiles)
            {
                if (String.IsNullOrWhiteSpace(rawPath))
                    continue;
                string cleaned = rawPath.Trim();
                if (!seenPaths.Add(cleaned))
                    continue;

                string fileName = Path.GetFileName(cleaned);
                if (String.IsNullOrWhiteSpace(fileName) || !ValidAutoFormFilePattern.IsMatch(fileName))
                    continue;

                string extension = Path.GetExtension(fileName).ToLowerInvariant();
                string stem = Path.GetFileNameWithoutExtension(fileName);
                string extDigits = extension.Substring(2);
                string fileLocale = DetectFileLocale(stem);
                string dirLocale = DetectDirectoryLocale(cleaned);
                string effectiveLocale = fileLocale != "neutral" ? fileLocale : dirLocale;

                int score = 0;
                var reasons = new List<string>();
                bool bundled = IsBundledTemplatesFormsPath(cleaned, fileName);
                string sourceKind = bundled ? "skill-bundled" : "installed-masterdata";

                // 1. Skill-bundled verified four-column panel legend always wins for .f18.
                if (String.Equals(extension, ".f18", StringComparison.OrdinalIgnoreCase))
                {
                    if (String.Equals(fileName, BundledPanelLegendForm, StringComparison.OrdinalIgnoreCase))
                    {
                        score += 1000;
                        reasons.Add("bundled-4col-panel-form:+1000");
                    }
                    else if (stem.IndexOf("4COL", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        score += 200;
                        reasons.Add("4col-panel-hint:+200");
                    }
                }
                if (bundled)
                {
                    score += 150;
                    reasons.Add("skill-bundled:+150");
                }

                // 2. Standard EPLAN stock numbering Fxx_001 > Fxx_002 > ...
                var stockMatch = StandardStockNumberPattern.Match(stem);
                if (stockMatch.Success && String.Equals(stockMatch.Groups["code1"].Value, extDigits, StringComparison.OrdinalIgnoreCase))
                {
                    int seq;
                    if (Int32.TryParse(stockMatch.Groups["seq"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out seq))
                    {
                        if (seq == 1)
                        {
                            score += 300;
                            reasons.Add("primary-stock-001:+300");
                        }
                        else if (seq >= 2 && seq <= 20)
                        {
                            int bonus = Math.Max(160, 230 - seq * 5);
                            score += bonus;
                            reasons.Add("stock-series:" + bonus.ToString(CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            score += 140;
                            reasons.Add("stock-high-index:+140");
                        }
                    }
                }
                else if (stem.StartsWith("F" + extDigits, StringComparison.OrdinalIgnoreCase))
                {
                    score += 120;
                    reasons.Add("matching-extension-prefix:+120");
                }

                // 3. Cross-language locale scoring: explicit locale match vs multilingual neutral vs mismatch.
                if (targetLocale == "neutral")
                {
                    if (fileLocale == "neutral")
                    {
                        score += 100;
                        reasons.Add("multilingual-neutral:+100");
                    }
                    else
                    {
                        score += 40;
                        reasons.Add("explicit-locale:+40");
                    }
                }
                else
                {
                    if (String.Equals(fileLocale, targetLocale, StringComparison.OrdinalIgnoreCase))
                    {
                        score += 120;
                        reasons.Add("exact-file-locale:+120");
                    }
                    else if (fileLocale == "neutral")
                    {
                        score += 100;
                        reasons.Add("multilingual-neutral:+100");
                    }
                    else if (SameLanguageFamily(fileLocale, targetLocale))
                    {
                        score += 60;
                        reasons.Add("language-family-match:+60");
                    }
                    else
                    {
                        score -= 40;
                        reasons.Add("other-file-locale:-40");
                    }

                    if (String.Equals(dirLocale, targetLocale, StringComparison.OrdinalIgnoreCase))
                    {
                        score += 40;
                        reasons.Add("localized-dir-match:+40");
                    }
                    else if (dirLocale != "neutral")
                    {
                        score += 10;
                        reasons.Add("localized-dir-available:+10");
                    }
                }

                // 4. Official master data subfolders (CM / EPLAN / IEC).
                if (HasStandardSubfolderSegment(cleaned))
                {
                    score += 30;
                    reasons.Add("standard-masterdata-dir:+30");
                }

                // 5. Penalize non-IEC regional variants and backup/draft filenames.
                if (NonIecRegionalPattern.IsMatch(stem))
                {
                    score -= 80;
                    reasons.Add("non-iec-regional:-80");
                }
                if (UndesirableFormPattern.IsMatch(stem))
                {
                    score -= 400;
                    reasons.Add("undesirable-name:-400");
                }

                var candidate = new ReportFormCandidate
                {
                    FullPath = cleaned,
                    FileName = fileName,
                    FormName = stem,
                    Extension = extension,
                    Category = FormCategoryForExtension(extension),
                    Score = score,
                    SourceKind = sourceKind,
                    DetectedLocale = effectiveLocale,
                    ScoreReasons = reasons.ToArray()
                };

                List<ReportFormCandidate> list;
                if (!grouped.TryGetValue(extension, out list))
                {
                    list = new List<ReportFormCandidate>();
                    grouped[extension] = list;
                }
                list.Add(candidate);
            }

            var ranked = new Dictionary<string, ReportFormCandidate[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in grouped.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
            {
                ranked[pair.Key] = pair.Value
                    .OrderByDescending(c => c.Score)
                    .ThenBy(c => c.FileName.Length)
                    .ThenBy(c => c.FileName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(c => c.FullPath, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            return ranked;
        }

        /// <summary>Selects the top-ranked form per extension and per EPLAN report category (pure offline).</summary>
        public static AutoFormDiscoveryResult SelectBestFormCandidates(
            IEnumerable<string> availableFiles, string preferredLocale = null, IEnumerable<string> scannedDirectories = null)
        {
            string normalizedLocale = NormalizeFormLocale(preferredLocale);
            var ranked = RankFormCandidates(availableFiles, normalizedLocale);
            var byExtension = new Dictionary<string, ReportFormCandidate>(StringComparer.OrdinalIgnoreCase);
            var byCategory = new Dictionary<string, ReportFormCandidate>(StringComparer.OrdinalIgnoreCase);

            foreach (var pair in ranked)
            {
                if (pair.Value == null || pair.Value.Length == 0)
                    continue;
                ReportFormCandidate winner = pair.Value[0];
                byExtension[pair.Key] = winner;
                if (!String.IsNullOrWhiteSpace(winner.Category) && !byCategory.ContainsKey(winner.Category))
                    byCategory[winner.Category] = winner;
            }

            var missing = CoreAutoFormExtensions
                .Where(ext => !byExtension.ContainsKey(ext))
                .ToArray();

            return new AutoFormDiscoveryResult
            {
                PreferredLocale = normalizedLocale,
                ScannedDirectories = scannedDirectories == null
                    ? new string[0]
                    : scannedDirectories.Where(dir => !String.IsNullOrWhiteSpace(dir))
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                SelectedByExtension = byExtension,
                SelectedByCategory = byCategory,
                RankedByExtension = ranked,
                MissingRequiredExtensions = missing
            };
        }

        /// <summary>
        /// Safely enumerates EPLAN form files (*.fNN) from the given directories,
        /// expanding localized 表格 / Forms / Formulare roots and standard subfolders without following symlinks.
        /// </summary>
        public static string[] CollectFormFilesFromDirectories(IEnumerable<string> directories)
        {
            if (directories == null)
                return new string[0];

            var expandedDirs = new List<string>();
            var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string rawDir in directories)
            {
                if (String.IsNullOrWhiteSpace(rawDir))
                    continue;
                string root;
                try { root = Path.GetFullPath(rawDir.Trim()); }
                catch (ArgumentException) { continue; }
                catch (NotSupportedException) { continue; }

                AddSafeDirectory(root, expandedDirs, seenDirs);
                bool hasLocalizedChild = false;
                for (int i = 0; i < LocalizedFormsFolderNames.Length; i++)
                {
                    string localized = Path.Combine(root, LocalizedFormsFolderNames[i]);
                    if (AddSafeDirectory(localized, expandedDirs, seenDirs))
                    {
                        hasLocalizedChild = true;
                        for (int j = 0; j < StandardFormSubfolders.Length; j++)
                        {
                            string stdSub = Path.Combine(localized, StandardFormSubfolders[j]);
                            if (AddSafeDirectory(stdSub, expandedDirs, seenDirs))
                                CollectSubdirectoriesUpToDepth(stdSub, 2, expandedDirs, seenDirs);
                        }
                        CollectSubdirectoriesUpToDepth(localized, 2, expandedDirs, seenDirs);
                    }
                }
                for (int j = 0; j < StandardFormSubfolders.Length; j++)
                {
                    string stdDirect = Path.Combine(root, StandardFormSubfolders[j]);
                    if (AddSafeDirectory(stdDirect, expandedDirs, seenDirs))
                        CollectSubdirectoriesUpToDepth(stdDirect, 2, expandedDirs, seenDirs);
                }
                if (!hasLocalizedChild)
                    CollectSubdirectoriesUpToDepth(root, 2, expandedDirs, seenDirs);
            }

            var files = new List<string>();
            var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string dir in expandedDirs)
            {
                string[] entries;
                try { entries = Directory.GetFiles(dir, "*.f*", SearchOption.TopDirectoryOnly); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }

                Array.Sort(entries, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < entries.Length; i++)
                {
                    string path = entries[i];
                    string name = Path.GetFileName(path);
                    if (!ValidAutoFormFilePattern.IsMatch(name))
                        continue;
                    try
                    {
                        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                            continue;
                    }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }

                    if (seenFiles.Add(path))
                        files.Add(path);
                }
            }
            return files.ToArray();
        }

        private static bool AddSafeDirectory(string directory, List<string> target, HashSet<string> seen)
        {
            if (String.IsNullOrWhiteSpace(directory))
                return false;
            try
            {
                if (!Directory.Exists(directory))
                    return false;
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                    return false;
                if (seen.Add(directory))
                    target.Add(directory);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static void CollectSubdirectoriesUpToDepth(
            string directory,
            int remainingDepth,
            List<string> target,
            HashSet<string> seen)
        {
            if (remainingDepth <= 0 || String.IsNullOrWhiteSpace(directory))
                return;
            string[] subDirs;
            try { subDirs = Directory.GetDirectories(directory); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }

            Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < subDirs.Length; i++)
            {
                if (AddSafeDirectory(subDirs[i], target, seen))
                    CollectSubdirectoriesUpToDepth(subDirs[i], remainingDepth - 1, target, seen);
            }
        }

        private static string ResolveBundledFormsDirectory(string skillRoot)
        {
            var probes = new List<string>();
            if (!String.IsNullOrWhiteSpace(skillRoot))
                probes.Add(skillRoot.Trim());
            string envRoot = Environment.GetEnvironmentVariable("EPLAN_SKILL_ROOT");
            if (!String.IsNullOrWhiteSpace(envRoot))
                probes.Add(envRoot.Trim());
            try
            {
                string asmLocation = typeof(EplanProjectCli).Assembly.Location;
                if (!String.IsNullOrWhiteSpace(asmLocation))
                {
                    var dir = new DirectoryInfo(Path.GetDirectoryName(asmLocation));
                    for (int depth = 0; depth < 6 && dir != null; depth++, dir = dir.Parent)
                        probes.Add(dir.FullName);
                }
            }
            catch (ArgumentException) { }
            catch (IOException) { }

            foreach (string probe in probes.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string candidate = Path.Combine(probe, "templates", "forms");
                if (Directory.Exists(candidate))
                    return Path.GetFullPath(candidate);
            }
            return null;
        }

        // --- Live EPLAN API Integration (DiscoverMasterDataFormDirectories / DiscoverBestReportForms / ApplyAutoReportForms) ---

        /// <summary>Maps a native EPLAN DocumentType to its standard form file extension.</summary>
        public static string ResolveFormExtension(DocumentType type)
        {
            switch (type)
            {
                case DocumentType.TitlePage: return ".f26";
                case DocumentType.TableOfContents: return ".f06";
                case DocumentType.PartsList: return ".f01";
                case DocumentType.PartsSumList: return ".f02";
                case DocumentType.CableConnectionDiagram: return ".f07";
                case DocumentType.InterconnectDiagram: return ".f09";
                case DocumentType.CableOverview: return ".f10";
                case DocumentType.TerminalConnectiondiagram: return ".f11";
                case DocumentType.TerminalLineupDiagram: return ".f12";
                case DocumentType.TerminalDiagram: return ".f13";
                case DocumentType.TerminalStripOverview: return ".f14";
                case DocumentType.FrameOverview: return ".f15";
                case DocumentType.PanelLayoutCaption: return ".f18";
                case DocumentType.PLCDiagram: return ".f19";
                case DocumentType.PLCCardOverview: return ".f20";
                case DocumentType.StructIdentifierOverview: return ".f24";
                case DocumentType.ConnectionList: return ".f27";
                default: return null;
            }
        }

        /// <summary>Maps a standard EPLAN form extension (e.g. .f02, .f18) to its native DocumentType.</summary>
        public static bool TryResolveDocumentType(string extension, out DocumentType type)
        {
            type = DocumentType.Undefined;
            if (String.IsNullOrWhiteSpace(extension))
                return false;
            string ext = extension.StartsWith(".", StringComparison.Ordinal)
                ? extension.ToLowerInvariant()
                : "." + extension.ToLowerInvariant();
            switch (ext)
            {
                case ".f26": type = DocumentType.TitlePage; return true;
                case ".f06": type = DocumentType.TableOfContents; return true;
                case ".f01": type = DocumentType.PartsList; return true;
                case ".f02": type = DocumentType.PartsSumList; return true;
                case ".f07": type = DocumentType.CableConnectionDiagram; return true;
                case ".f09": type = DocumentType.InterconnectDiagram; return true;
                case ".f10": type = DocumentType.CableOverview; return true;
                case ".f11": type = DocumentType.TerminalConnectiondiagram; return true;
                case ".f12": type = DocumentType.TerminalLineupDiagram; return true;
                case ".f13": type = DocumentType.TerminalDiagram; return true;
                case ".f14": type = DocumentType.TerminalStripOverview; return true;
                case ".f15": type = DocumentType.FrameOverview; return true;
                case ".f18": type = DocumentType.PanelLayoutCaption; return true;
                case ".f19": type = DocumentType.PLCDiagram; return true;
                case ".f20": type = DocumentType.PLCCardOverview; return true;
                case ".f24": type = DocumentType.StructIdentifierOverview; return true;
                case ".f27": type = DocumentType.ConnectionList; return true;
                default: return false;
            }
        }

        /// <summary>
        /// Discovers existing form directories across EPLAN master data (表格 / Forms / Formulare),
        /// bundled skill templates, and optional extra search paths.
        /// </summary>
        public static string[] DiscoverMasterDataFormDirectories(
            string skillRoot = null, IEnumerable<string> extraDirectories = null)
        {
            var roots = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string bundledForms = ResolveBundledFormsDirectory(skillRoot);
            if (!String.IsNullOrWhiteSpace(bundledForms))
                AddSafeDirectory(bundledForms, roots, seen);

            if (extraDirectories != null)
            {
                foreach (string extra in extraDirectories)
                {
                    if (!String.IsNullOrWhiteSpace(extra))
                        AddSafeDirectory(Path.GetFullPath(extra.Trim()), roots, seen);
                }
            }

            string mdForms = SafeSubstitutePath("$(MD_FORMS)");
            if (!String.IsNullOrWhiteSpace(mdForms) && !mdForms.Contains("$("))
            {
                AddSafeDirectory(mdForms, roots, seen);
                string parent = Path.GetDirectoryName(mdForms.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!String.IsNullOrWhiteSpace(parent))
                {
                    AddSafeDirectory(parent, roots, seen);
                    for (int i = 0; i < StandardFormSubfolders.Length; i++)
                        AddSafeDirectory(Path.Combine(parent, StandardFormSubfolders[i]), roots, seen);
                }
            }

            string eplanData = SafeSubstitutePath("$(EPLAN_DATA)");
            if (!String.IsNullOrWhiteSpace(eplanData) && !eplanData.Contains("$("))
            {
                for (int i = 0; i < LocalizedFormsFolderNames.Length; i++)
                    AddSafeDirectory(Path.Combine(eplanData, LocalizedFormsFolderNames[i]), roots, seen);
            }

            return roots.ToArray();
        }

        private static string SafeSubstitutePath(string pathVariable)
        {
            try { return PathMap.SubstitutePath(pathVariable); }
            catch (BaseException) { return null; }
            catch (ApplicationException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        /// <summary>
        /// Scans local EPLAN master data (Chinese/English/German) plus bundled skill templates
        /// and selects the optimal form per report DocumentType.
        /// </summary>
        public static AutoFormDiscoveryResult DiscoverBestReportForms(
            string preferredLocale = null, string skillRoot = null, IEnumerable<string> extraDirectories = null)
        {
            string locale = String.IsNullOrWhiteSpace(preferredLocale)
                ? NormalizeFormLocale(CultureInfo.CurrentUICulture.Name)
                : NormalizeFormLocale(preferredLocale);

            string[] directories = DiscoverMasterDataFormDirectories(skillRoot, extraDirectories);
            string[] files = CollectFormFilesFromDirectories(directories);
            return SelectBestFormCandidates(files, locale, directories);
        }

        /// <summary>
        /// Discovers optimal forms across localized EPLAN installations, imports missing required forms
        /// (including bundled STANDARD_PANEL_4COL.f18) into the writable project, and returns the bound form list.
        /// Caller-supplied explicitForms always take precedence for their extension.
        /// </summary>
        public static AutoFormApplyResult ApplyAutoReportForms(
            Project project, string[] explicitForms = null, string preferredLocale = null,
            string skillRoot = null, IEnumerable<string> extraDirectories = null)
        {
            if (project == null || !project.IsValid || project.IsReadOnly)
                throw new InvalidOperationException("Open the authorized working project for exclusive writing before applying report forms.");

            var explicitList = explicitForms ?? new string[0];
            if (explicitList.Length != 0)
                ValidateReportFormNames(explicitList);

            var explicitByExtension = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string form in explicitList)
            {
                string ext = Path.GetExtension(form).ToLowerInvariant();
                if (explicitByExtension.ContainsKey(ext))
                    throw new ArgumentException("Specify at most one explicit form per extension: " + ext);
                explicitByExtension[ext] = form;
            }

            var discovery = DiscoverBestReportForms(preferredLocale, skillRoot, extraDirectories);

            var neededExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var required in RequiredReportTypes(ReportableFunctions(project)))
                neededExtensions.Add(required.Extension.ToLowerInvariant());

            // Always ensure .f18 is bound if any PanelLayout page exists or bundled STANDARD_PANEL_4COL.f18 is discovered.
            bool hasPanelPage = project.Pages.Any(page => page.IsValid && page.PageType == DocumentType.PanelLayout);
            if (hasPanelPage || discovery.SelectedByExtension.ContainsKey(".f18"))
                neededExtensions.Add(".f18");

            // Also include any explicit form extensions requested by the caller.
            foreach (string ext in explicitByExtension.Keys)
                neededExtensions.Add(ext);

            var bound = new List<string>();
            var imported = new List<string>();
            var skippedExisting = new List<string>();
            var warnings = new List<string>();

            using (var masterdata = new Masterdata())
            {
                var embedded = ProjectFormNames(masterdata, project);

                foreach (string ext in neededExtensions.OrderBy(e => e, StringComparer.OrdinalIgnoreCase))
                {
                    string explicitForm;
                    if (explicitByExtension.TryGetValue(ext, out explicitForm))
                    {
                        if (!embedded.Contains(explicitForm))
                        {
                            ImportProjectMasterData(project, new string[] { explicitForm });
                            embedded.Add(explicitForm);
                            imported.Add(explicitForm);
                        }
                        else
                        {
                            skippedExisting.Add(explicitForm);
                        }
                        bound.Add(explicitForm);
                        continue;
                    }

                    ReportFormCandidate candidate;
                    if (!discovery.SelectedByExtension.TryGetValue(ext, out candidate))
                    {
                        warnings.Add("No auto-discovered form was found for extension " + ext + " (" + FormCategoryForExtension(ext) + ").");
                        continue;
                    }

                    bool forceBundledRefresh = String.Equals(candidate.FileName, BundledPanelLegendForm, StringComparison.OrdinalIgnoreCase) &&
                        !embedded.Contains(candidate.FileName);

                    if (!embedded.Contains(candidate.FileName) || forceBundledRefresh)
                    {
                        try
                        {
                            if (!String.IsNullOrWhiteSpace(candidate.FullPath) && File.Exists(candidate.FullPath))
                                ImportLocalProjectMasterData(project, candidate.FullPath, candidate.FileName, "Forms");
                            else
                                ImportProjectMasterData(project, new string[] { candidate.FileName });
                            embedded.Add(candidate.FileName);
                            imported.Add(candidate.FileName);
                        }
                        catch (BaseException error)
                        {
                            warnings.Add("Could not import " + candidate.FileName + ": " + error.Message);
                            continue;
                        }
                        catch (IOException error)
                        {
                            warnings.Add("Could not import " + candidate.FileName + ": " + error.Message);
                            continue;
                        }
                    }
                    else
                    {
                        skippedExisting.Add(candidate.FileName);
                    }
                    bound.Add(candidate.FileName);
                }
            }

            return new AutoFormApplyResult
            {
                Discovery = discovery,
                BoundForms = bound.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                ImportedForms = imported.ToArray(),
                SkippedExistingForms = skippedExisting.ToArray(),
                Warnings = warnings.ToArray()
            };
        }
    }
}
