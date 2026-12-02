using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;
using Group = Eplan.EplApi.DataModel.Group;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        private static Dictionary<string, string> ParseOptions(string[] arguments, int start, string[] permitted)
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = start; i < arguments.Length; ++i)
            {
                string option = arguments[i];
                if (!permitted.Contains(option) || options.ContainsKey(option))
                    throw new ArgumentException("Unknown or duplicate option: " + option);
                if (option == "--no-backup" || option == "--export-pdf" || option == "--backup-zw1" ||
                    option == "--base-zw9" || option == "--verify-restore" || option == "--create-page")
                    options.Add(option, "true");
                else if (++i == arguments.Length || String.IsNullOrWhiteSpace(arguments[i]) ||
                    arguments[i].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException("Missing value for " + option);
                else
                    options.Add(option, arguments[i]);
            }
            return options;
        }

        private static string Option(Dictionary<string, string> options, string name)
        {
            string value;
            return options.TryGetValue(name, out value) ? value : null;
        }

        private static string[] ListOption(Dictionary<string, string> options, string name)
        {
            string value = Option(options, name);
            if (value == null)
                return new string[0];
            var items = value.Split(',').Select(item => item.Trim()).ToArray();
            if (items.Any(item => item.Length == 0) || items.Distinct(StringComparer.OrdinalIgnoreCase).Count() != items.Length)
                throw new ArgumentException("Supply a comma-separated list of unique names for " + name);
            return items;
        }

        private static Page[] SelectPages(Page[] pages, string[] requested)
        {
            if (requested.Length == 0)
                return pages;
            var byName = pages.ToDictionary(page => page.Name, StringComparer.Ordinal);
            var missing = requested.Where(name => !byName.ContainsKey(name)).ToArray();
            if (missing.Length != 0)
                throw new ArgumentException("Unknown full page names: " + String.Join(", ", missing));
            return requested.Select(name => byName[name]).ToArray();
        }

        private static void WriteProjectReport(string output, string command, string version, string project, bool readOnly, object result)
        {
            WriteJson(output, new { schemaVersion = 1, command, eplanVersion = version, project, readOnly, result });
        }

        private sealed class TaskResult
        {
            public string task { get; set; }
            public int exitCode { get; set; }
            public string output { get; set; }
            public long elapsedMs { get; set; }
            public string error { get; set; }
        }

        private static int VerifyAll(Project project, Page[] pages, string directory, Dictionary<string, string> options, string version)
        {
            var total = Stopwatch.StartNew();
            var tasks = ListOption(options, "--tasks");
            var supported = new[] { "inspect", "audit", "probe-panel", "export-pdf" };
            if (tasks.Length == 0)
                tasks = supported;
            var unsupported = tasks.Where(task => !supported.Contains(task)).ToArray();
            if (unsupported.Length > 0)
                throw new ArgumentException("Unknown verification tasks: " + String.Join(", ", unsupported));
            if (options.ContainsKey("--scheme") && !tasks.Contains("export-pdf"))
                throw new ArgumentException("--scheme requires export-pdf in --tasks.");

            Directory.CreateDirectory(directory);
            Connection[] connections = null;
            Exception connectionError = null;
            long connectionReadMs = 0;
            if (tasks.Contains("inspect") || tasks.Contains("audit"))
            {
                var readClock = Stopwatch.StartNew();
                try { connections = new DMObjectsFinder(project).GetConnections(null).Where(item => item.IsValid).ToArray(); }
                catch (Exception ex) { connectionError = ex; }
                connectionReadMs = readClock.ElapsedMilliseconds;
            }

            var results = new List<TaskResult>();
            foreach (string task in tasks)
            {
                var clock = Stopwatch.StartNew();
                var result = new TaskResult { task = task };
                try
                {
                    string fileName = task == "export-pdf" ? "project.pdf" : task + ".json";
                    string destination = Path.Combine(directory, fileName);
                    EnsureOutputOutsideDatabase(destination);
                    if (task == "export-pdf")
                        WritePdf(pages, destination, Option(options, "--scheme"));
                    else
                    {
                        if ((task == "inspect" || task == "audit") && connectionError != null)
                            throw new InvalidOperationException("Reading the project connections failed.", connectionError);
                        int status = 0;
                        object data = task == "inspect" ? Inspect(project, pages, connections) : task == "audit"
                            ? Audit(project, pages, connections, out status) : ProbePanel(project, pages);
                        WriteProjectReport(destination, task, version, project.ProjectName, true, data);
                        result.exitCode = status;
                    }
                    result.output = fileName;
                }
                catch (Exception ex)
                {
                    result.exitCode = 1;
                    result.error = ex.InnerException == null ? ex.Message : ex.Message + " " + ex.InnerException.Message;
                }
                result.elapsedMs = clock.ElapsedMilliseconds;
                results.Add(result);
            }
            int exit = results.Any(result => result.exitCode == 1) ? 1 : results.Any(result => result.exitCode == 2) ? 2 : 0;
            string summary = Path.Combine(directory, "verify-all.json");
            EnsureOutputOutsideDatabase(summary);
            WriteProjectReport(summary, "verify-all", version, project.ProjectName, true, new
            {
                passed = exit == 0, exitCode = exit, elapsedMs = total.ElapsedMilliseconds, connectionReadMs,
                pages = pages.Length, connections = connections == null ? (int?)null : connections.Length, tasks = results.ToArray()
            });
            Console.WriteLine(summary);
            return exit;
        }

        private static void CheckSeedDestination(string source, string outputDirectory)
        {
            if (File.Exists(outputDirectory) ||
                (Directory.Exists(outputDirectory) && Directory.EnumerateFileSystemEntries(outputDirectory).Any()))
                throw new IOException("Seed destination must be a new or empty directory.");
            string parent = Path.GetDirectoryName(outputDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (String.IsNullOrEmpty(parent))
                throw new ArgumentException("Supply a dedicated seed directory, not a drive root.");
            if (String.Equals(Path.GetDirectoryName(source), outputDirectory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                throw new IOException("The seed cannot be written back to the source directory.");
        }

        private static int CreateSeed(ProjectManager manager, string input, string outputDirectory, bool archive,
            Dictionary<string, string> options, string version)
        {
            var requested = ListOption(options, "--keep-pages");
            var forms = ListOption(options, "--forms");
            if (forms.Any(form => Path.GetFileName(form) != form ||
                !String.Equals(Path.GetExtension(form), ".f18", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("--forms expects installed .f18 form names without a directory.");
            string projectName = Path.GetFileNameWithoutExtension(input);
            string projectPath = Path.Combine(outputDirectory, projectName + ".elk");
            Directory.CreateDirectory(outputDirectory);
            if (archive)
                new Restore().Project(new StringCollection { input }, outputDirectory, projectName, false, true);
            else
                manager.CopyProject(input, projectPath, ProjectManager.CopyMode.All);
            if (!File.Exists(projectPath) || !Directory.Exists(Path.ChangeExtension(projectPath, ".edb")))
                throw new IOException("EPLAN did not create the seed project pair.");

            var project = manager.OpenProject(projectPath, ProjectManager.OpenMode.Exclusive, false);
            string[] retained;
            int removed = 0;
            var imported = new List<string>();
            try
            {
                var pages = project.Pages.Where(page => page.IsValid).ToArray();
                var keptPages = SelectPages(pages, requested);
                retained = keptPages.Select(page => page.Name).ToArray();
                if (forms.Length > 0)
                {
                    var names = new StringCollection();
                    names.AddRange(forms);
                    var masterdata = new Masterdata();
                    var errors = masterdata.AddToProjectEx(project, names);
                    if (errors.Count != 0)
                        throw new IOException("Native form import failed: " + String.Join(", ", errors.Keys.Cast<object>()));
                    imported.AddRange(forms);
                }
                var keep = new HashSet<string>(retained, StringComparer.Ordinal);
                foreach (var page in pages.Where(page => !keep.Contains(page.Name)))
                {
                    page.Remove();
                    removed++;
                }
            }
            finally { project.Close(); }

            var check = manager.OpenProject(projectPath, ProjectManager.OpenMode.ReadOnly, false);
            try
            {
                var names = new HashSet<string>(check.Pages.Where(page => page.IsValid).Select(page => page.Name), StringComparer.Ordinal);
                if (!names.SetEquals(retained))
                    throw new InvalidOperationException("The reopened seed does not match the requested page set.");
                if (imported.Count != 0)
                {
                    var available = new HashSet<string>(new Masterdata().get_ProjectEntries(check)
                        .Cast<string>().Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
                    if (imported.Any(form => !available.Contains(form)))
                        throw new InvalidOperationException("The reopened seed does not contain every requested .f18 form.");
                }
            }
            finally { check.Close(); }
            WriteProjectReport(Path.Combine(outputDirectory, "seed-report.json"), "create-seed", version, projectName, false,
                new { passed = true, project = projectPath, source = input,
                    keptPages = retained, removedPages = removed, embeddedForms = imported.ToArray() });
            Console.WriteLine(projectPath);
            return 0;
        }

        private static int GeneratePages(ProjectManager manager, string input, string specPath, string output,
            Dictionary<string, string> options, string version)
        {
            if (!File.Exists(specPath) || !String.Equals(Path.GetExtension(specPath), ".json", StringComparison.OrdinalIgnoreCase))
                throw new FileNotFoundException("Supply a readable generation specification JSON.", specPath);
            if (String.Equals(specPath, output, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose a report path separate from the input specification.");
            var pages = ListOption(options, "--pages");
            var cabinets = ListOption(options, "--cabinet");
            string cachePath = Option(options, "--macro-cache");
            var cache = new EplanApiToolkit.MacroOriginOffsetCache();
            if (cachePath != null)
            {
                cachePath = Path.GetFullPath(cachePath);
                if (!String.Equals(Path.GetExtension(cachePath), ".json", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(cachePath, output, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(cachePath, specPath, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Choose a separate .json path for the macro offset cache.");
                EnsureOutputOutsideDatabase(cachePath);
                cache = EplanApiToolkit.MacroOriginOffsetCache.Load(cachePath);
            }
            var serializer = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
            var specification = serializer.DeserializeObject(File.ReadAllText(specPath, Encoding.UTF8)) as IDictionary<string, object>;
            if (specification == null)
                throw new InvalidDataException("The generation specification must be a JSON object.");
            NormalizeMacroPaths(specification, Path.GetDirectoryName(specPath));
            var check = OpenWritableProject(manager, input);
            check.Close();
            string backupPath = null;
            if (!options.ContainsKey("--no-backup"))
            {
                string directory = Path.GetDirectoryName(input);
                string name = Path.GetFileNameWithoutExtension(input) + "-before-" +
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N");
                backupPath = Path.Combine(directory, name + ".zw1");
                new Backup().Project(input, "Before standard page generation", directory, name, Backup.Type.MakeBackup, false);
                if (!File.Exists(backupPath) || new FileInfo(backupPath).Length == 0)
                    throw new IOException("EPLAN did not produce the pre-generation archive.");
            }

            var project = OpenWritableProject(manager, input);
            EplanStandardGenerators.GenerationResult result;
            string projectName = project.ProjectName;
            try
            {
                result = EplanStandardGenerators.Generate(project, specification, pages, cabinets, cache);
            }
            finally { project.Close(); }
            if (cachePath != null)
                cache.Save(cachePath);
            WriteProjectReport(output, "generate-pages", version, projectName, false,
                new { passed = result.passed, backup = backupPath, generation = result });
            return result.passed ? 0 : 2;
        }

        private static void NormalizeMacroPaths(object value, string directory)
        {
            var dictionary = value as IDictionary<string, object>;
            if (dictionary != null)
            {
                foreach (string key in dictionary.Keys.ToArray())
                {
                    var path = dictionary[key] as string;
                    if (!String.IsNullOrWhiteSpace(path) &&
                        (key == "macroPath" || key == "panelMacroPath" || key == "schematicMacroPath"))
                    {
                        if (path.StartsWith("$(", StringComparison.Ordinal))
                            path = PathMap.SubstitutePath(path);
                        dictionary[key] = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(directory, path));
                    }
                    else
                        NormalizeMacroPaths(dictionary[key], directory);
                }
                return;
            }
            var sequence = value as IEnumerable;
            if (sequence != null && !(value is string))
                foreach (object child in sequence)
                    NormalizeMacroPaths(child, directory);
        }

        private static Project OpenWritableProject(ProjectManager manager, string input)
        {
            var project = manager.OpenProject(input, ProjectManager.OpenMode.Exclusive, false);
            if (project == null || !project.IsValid)
                throw new InvalidOperationException("EPLAN could not open the authorized working project.");
            if (project.IsReadOnly)
            {
                project.Close();
                throw new InvalidOperationException("The authorized working project is read-only.");
            }
            return project;
        }

        private static void AuthorizeWorkingCopy(string input, JavaScriptSerializer serializer)
        {
            string directory = Path.GetDirectoryName(input);
            string database = Path.ChangeExtension(input, ".edb");
            EnsureOutputOutsideDatabase(input);
            if ((File.GetAttributes(input) & FileAttributes.ReadOnly) != 0 ||
                (File.GetAttributes(database) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("This command requires a direct, writable project pair.");
            string explicitMarker = Path.Combine(directory, "eplan-working-copy.json");
            string receipt = File.Exists(explicitMarker) ? explicitMarker : Path.Combine(directory, "seed-report.json");
            if (!File.Exists(receipt) || (File.GetAttributes(receipt) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("This command requires a seed report or an explicit working-copy marker.");
            var marker = serializer.DeserializeObject(File.ReadAllText(receipt, Encoding.UTF8)) as IDictionary<string, object>;
            if (marker == null || !Object.Equals(MarkerValue(marker, "schemaVersion"), 1))
                throw new InvalidDataException("Unknown working-copy marker schema.");
            IDictionary<string, object> identity = marker;
            if (String.Equals(Path.GetFileName(receipt), "seed-report.json", StringComparison.OrdinalIgnoreCase))
            {
                identity = MarkerValue(marker, "result") as IDictionary<string, object>;
                if (!Object.Equals(MarkerValue(marker, "command"), "create-seed") || identity == null ||
                    !Object.Equals(MarkerValue(identity, "passed"), true))
                    throw new InvalidDataException("The seed report does not establish a successfully reopened working copy.");
            }
            else if (!Object.Equals(MarkerValue(marker, "approvedWorkingCopy"), true))
                throw new InvalidDataException("Set approvedWorkingCopy to true only for a separately copied working project.");
            string project = MarkerValue(identity, "project") as string;
            string source = MarkerValue(identity, "source") as string;
            if (String.IsNullOrWhiteSpace(project) || String.IsNullOrWhiteSpace(source))
                throw new InvalidDataException("Supply both working project and source identity in the working-copy marker.");
            project = Path.GetFullPath(Path.IsPathRooted(project) ? project : Path.Combine(directory, project));
            source = Path.GetFullPath(Path.IsPathRooted(source) ? source : Path.Combine(directory, source));
            string sourceExtension = Path.GetExtension(source);
            if (!String.Equals(project, input, StringComparison.OrdinalIgnoreCase) || !File.Exists(source) ||
                String.Equals(source, input, StringComparison.OrdinalIgnoreCase) ||
                (!String.Equals(sourceExtension, ".elk", StringComparison.OrdinalIgnoreCase) &&
                 !String.Equals(sourceExtension, ".zw1", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("The marker must point to this working project and a distinct existing source .elk or .zw1.");
            EnsureOutputOutsideDatabase(source);
            if (String.Equals(sourceExtension, ".elk", StringComparison.OrdinalIgnoreCase))
            {
                string sourceDatabase = Path.ChangeExtension(source, ".edb");
                if (!Directory.Exists(sourceDatabase) || (File.GetAttributes(sourceDatabase) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("The source identity must point to a direct EPLAN project pair.");
            }
        }

        private static object MarkerValue(IDictionary<string, object> marker, string key)
        {
            object value;
            return marker.TryGetValue(key, out value) ? value : null;
        }

        private static object VerifyPanelForm(Project project, Page[] pages, out int exit)
        {
            var layouts = pages.Where(page => page.PageType == DocumentTypeManager.DocumentType.PanelLayout).ToArray();
            var articleTypes = project.Articles.GroupBy(article => article.PartNr, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Select(article =>
                    Read(() => article.Properties.ARTICLE_TYPENR)).Where(value => !String.IsNullOrWhiteSpace(value))
                    .Distinct(StringComparer.Ordinal).ToArray(), StringComparer.OrdinalIgnoreCase);
            bool passed = layouts.Length > 0;
            var reportsByPage = new List<object>();
            foreach (var page in layouts)
            {
                var panels = page.Functions.Where(item => Symbol(item) == "PAN").ToArray();
                var items = page.Functions.Where(item => Symbol(item) == "PANP").ToArray();
                var reports = ReportReferences(page.AllFirstLevelPlacements)
                    .Where(reference => reference.ReportBlock != null &&
                        reference.ReportBlock.Type == DocumentTypeManager.DocumentType.PanelLayoutCaption).ToArray();
                var details = items.Select(item => new PanelLegendItem
                {
                    objectId = Id(item),
                    device = item.Name,
                    order = Read(() => item.Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID),
                    functionText = Read(() => item.Properties.FUNC_TEXT),
                    part = Read(() => item.Properties.FUNC_ARTICLE_PARTNR[1])
                }).ToArray();
                bool validPage = panels.Length > 0 && items.Length > 0 && reports.Length > 0 &&
                    details.All(item => !String.IsNullOrWhiteSpace(item.functionText));
                var records = new List<object>();
                var coveredItems = new HashSet<string>(StringComparer.Ordinal);
                foreach (var report in reports)
                {
                    var evidence = ReadReportText(report).ToArray();
                    var rows = MatchLegendRows(evidence, details, articleTypes);
                    coveredItems.UnionWith(rows.Select(item => item.objectId));
                    bool fourColumns = rows.Length > 0;
                    validPage &= fourColumns;
                    records.Add(new
                    {
                        referenceId = Id(report), form = report.ReportBlock.FormName,
                        evaluatedFunctions = report.ReportBlock.Functions.Length, textCells = evidence.Length,
                        fourColumns, matchedRows = rows.Length, fourColumnEvidence = rows
                    });
                }
                validPage &= coveredItems.Count == details.Length;
                passed &= validPage;
                reportsByPage.Add(new { name = page.Name, passed = validPage, panels = panels.Length, placements = items.Length,
                    populatedFunctionTexts = details.Count(item => !String.IsNullOrWhiteSpace(item.functionText)),
                    functionTextProperty = 20011, matchedPlacements = coveredItems.Count, items = details, reports = records });
            }
            exit = passed ? 0 : 2;
            return new { passed, pages = reportsByPage };
        }

        private sealed class PanelLegendItem
        {
            public string objectId { get; set; }
            public string device { get; set; }
            public string order { get; set; }
            public string functionText { get; set; }
            public string part { get; set; }
        }

        private sealed class LegendText
        {
            public double x { get; set; }
            public double y { get; set; }
            public string text { get; set; }
        }

        private static IEnumerable<LegendText> ReadReportText(Group group)
        {
            foreach (var placement in group.SubPlacements)
            {
                var child = placement as Group;
                if (child != null)
                {
                    foreach (var result in ReadReportText(child))
                        yield return result;
                }
                else
                {
                    var label = placement as G.TextBase;
                    if (label == null || !label.IsValid)
                        continue;
                    string text = NormalizeReportText(Read(() => label.Contents));
                    if (text.Length != 0)
                        yield return new LegendText { x = label.Location.X, y = label.Location.Y, text = text };
                }
            }
        }

        private static IEnumerable<ReportBlockReference> ReportReferences(IEnumerable<Placement> placements)
        {
            foreach (var item in placements)
            {
                var report = item as ReportBlockReference;
                if (report != null && report.IsValid)
                    yield return report;
                else
                {
                    var group = item as Group;
                    if (group != null)
                        foreach (var nested in ReportReferences(group.SubPlacements))
                            yield return nested;
                }
            }
        }

        private sealed class LegendRow
        {
            public string objectId { get; set; }
            public LegendText[] columns { get; set; }
        }

        private static LegendRow[] MatchLegendRows(LegendText[] labels, PanelLegendItem[] items,
            Dictionary<string, string[]> articleTypes)
        {
            var rows = labels.GroupBy(item => Math.Round(item.y, 1)).Where(group => group.Count() == 4)
                .Select(group => group.OrderBy(item => item.x).ToArray())
                .Where(row => row.Select(item => Math.Round(item.x, 2)).Distinct().Count() == 4).ToList();
            var matched = new List<LegendRow>();
            foreach (var item in items)
            {
                string design = item.device ?? "";
                int dash = design.LastIndexOf('-');
                string shortDesign = dash < 0 ? design : design.Substring(dash + 1);
                var descriptions = Regex.Split(item.functionText ?? "", @"(?:^|;)[a-z?]{2}_[A-Z?]{2}@")
                    .Select(NormalizeReportText).Where(value => value.Length != 0).ToArray();
                string order = NormalizeReportText(item.order);
                if (shortDesign.Length == 0 || descriptions.Length == 0 || order.Length == 0)
                    continue;
                string[] types;
                if (!articleTypes.TryGetValue(item.part, out types))
                    types = new string[0];
                int index = rows.FindIndex(row => row[0].text == order &&
                    row[1].text.EndsWith(shortDesign, StringComparison.Ordinal) &&
                    descriptions.Contains(row[2].text, StringComparer.Ordinal) &&
                    (types.Length == 0 || types.Contains(row[3].text, StringComparer.Ordinal)));
                if (index >= 0)
                {
                    matched.Add(new LegendRow { objectId = item.objectId, columns = rows[index] });
                    rows.RemoveAt(index);
                }
            }
            return matched.ToArray();
        }

        private static string NormalizeReportText(string text)
        {
            return Regex.Replace(text ?? "", @"(?:^|;)[a-z?]{2}_[A-Z?]{2}@", "").Trim().TrimEnd(';').Trim();
        }
    }
}
