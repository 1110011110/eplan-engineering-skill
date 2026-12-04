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
using Eplan.EplApi.ApplicationFramework;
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
                    option == "--base-zw9" || option == "--verify-restore" || option == "--verify-base" ||
                    option == "--allow-incomplete" || option == "--empty-pages" || option == "--apply-frame" || option == "--create-page" || option == "--from-eplan-base")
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
            if (new[] { "--delivery-mode", "--plan", "--expected-frame" }.Any(options.ContainsKey) &&
                !tasks.Contains("audit"))
                tasks = tasks.Concat(new[] { "audit" }).ToArray();
            if (options.ContainsKey("--scheme") && !tasks.Contains("export-pdf"))
                throw new ArgumentException("--scheme requires export-pdf in --tasks.");

            string summary = Path.Combine(directory, "verify-all.json");
            if (options.ContainsKey("--plan") && tasks.Select(task => Path.Combine(directory,
                task == "export-pdf" ? "project.pdf" : task + ".json")).Concat(new[] { summary })
                .Any(path => String.Equals(Path.GetFullPath(options["--plan"]), path, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("--plan must be separate from verification output files.");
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
                            ? Audit(project, pages, connections, options, out status) : ProbePanel(project, pages);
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
            EnsureOutputOutsideDatabase(summary);
            WriteProjectReport(summary, "verify-all", version, project.ProjectName, true, new
            {
                passed = exit == 0, exitCode = exit, elapsedMs = total.ElapsedMilliseconds, connectionReadMs,
                pages = pages.Length, connections = connections == null ? (int?)null : connections.Length,
                deliveryMode = Option(options, "--delivery-mode"), tasks = results.ToArray()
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

        private static bool AutoSeedSource(string source, bool fromEplanBase)
        {
            bool isAuto = String.Equals(source, "auto", StringComparison.OrdinalIgnoreCase);
            if (fromEplanBase && source != null && !isAuto)
                throw new ArgumentException("--from-eplan-base accepts no source or the positional value auto.");
            if (!fromEplanBase && source == null)
                throw new ArgumentException("Supply a source or use --from-eplan-base.");
            return fromEplanBase || isAuto;
        }

        private static string DiscoverEplanBase()
        {
            string templates = PathMap.SubstitutePath("$(MD_TEMPLATES)");
            string data = PathMap.SubstitutePath("$(EPLAN_DATA)");
            var roots = new List<string>();
            if (Directory.Exists(templates))
            {
                string configured = Path.GetFullPath(templates);
                roots.Add(configured);
                string parent = Path.GetDirectoryName(configured.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (parent != null) roots.AddRange(new[] { Path.Combine(parent, "EPLAN"), Path.Combine(parent, "CM") });
            }
            if (Directory.Exists(data))
                roots.AddRange(new[] { "Templates", "Vorlagen", "模板" }.Select(name => Path.Combine(data, name)));
            return FindStandardBase(roots);
        }

        private static string FindStandardBase(IEnumerable<string> roots)
        {
            var directories = roots.Where(Directory.Exists)
                .SelectMany(root => new[] { root, Path.Combine(root, "EPLAN"), Path.Combine(root, "CM") })
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (string name in new[] { "IEC_bas001.zw9", "IEC_bas003.zw9", "GB_bas001.zw9" })
                foreach (string directory in directories)
                {
                    string candidate = Path.Combine(directory, name);
                    if (File.Exists(candidate)) return Path.GetFullPath(candidate);
                }
            throw new FileNotFoundException("No IEC_bas001.zw9, IEC_bas003.zw9 or GB_bas001.zw9 was found in the EPLAN template directories. Supply a .zw9 path.");
        }

        private static bool CreateSeedFromBase(ProjectManager manager, string projectPath, string input)
        {
            Project created;
            bool upgraded = false;
            try { created = manager.CreateProject(projectPath, input); }
            catch (ProjectCreationException error)
            {
                if (File.Exists(projectPath) || Directory.Exists(Path.ChangeExtension(projectPath, ".edb")))
                    throw;
                // EPLAN upgrades .zw9 files in place. Run it only on a private copy.
                string staging = Path.Combine(Path.GetTempPath(), "eplan-seed-base-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(staging);
                try
                {
                    string copy = Path.Combine(staging, Path.GetFileName(input));
                    File.Copy(input, copy);
                    File.SetAttributes(copy, FileAttributes.Normal);
                    var context = new ActionCallingContext();
                    context.AddParameter("Project", copy);
                    context.AddParameter("BaseProject", "1");
                    context.AddParameter("PackOriginalProject", "0");
                    if (!new CommandLineInterpreter().Execute("XPrjActionUpgradeProjects", context))
                        throw new InvalidOperationException("EPLAN could not upgrade a temporary copy of the basic project.", error);
                    created = manager.CreateProject(projectPath, copy);
                    upgraded = true;
                }
                finally { Directory.Delete(staging, true); }
            }
            if (created == null || !created.IsValid)
                throw new InvalidOperationException("EPLAN did not create a project from the basic template.");
            created.Close();
            return upgraded;
        }

        private static int CreateSeed(ProjectManager manager, string input, string outputDirectory,
            Dictionary<string, string> options, string version)
        {
            CheckSeedDestination(input, outputDirectory);
            var requested = ListOption(options, "--keep-pages");
            bool emptyPages = options.ContainsKey("--empty-pages");
            if (emptyPages && requested.Length != 0)
                throw new ArgumentException("--empty-pages and --keep-pages are mutually exclusive.");
            var formInputs = ListOption(options, "--forms");
            var forms = SeedFormNames(formInputs);
            string author = Option(options, "--author");
            string editor = Option(options, "--editor");
            string company = Option(options, "--company");
            string description = Option(options, "--project-description");
            string requestedFrame = Option(options, "--frame");
            string frame = PlotFrameFileName(requestedFrame);
            bool applyFrame = options.ContainsKey("--apply-frame");
            if (applyFrame && frame == null)
                throw new ArgumentException("--apply-frame requires --frame.");
            bool stockBase = String.Equals(Path.GetExtension(input), ".zw9", StringComparison.OrdinalIgnoreCase) &&
                (options.ContainsKey("--from-eplan-base") || IsStockBaseName(Path.GetFileNameWithoutExtension(input)));
            string projectName = SeedProjectName(input, outputDirectory, Option(options, "--project-name"), stockBase);
            string projectPath = Path.Combine(outputDirectory, projectName + ".elk");
            Directory.CreateDirectory(outputDirectory);
            string sourceType = Path.GetExtension(input).ToLowerInvariant();
            bool baseUpgraded = false;
            if (sourceType == ".zw9")
                baseUpgraded = CreateSeedFromBase(manager, projectPath, input);
            else if (sourceType == ".zw1")
                new Restore().Project(new StringCollection { input }, outputDirectory, projectName, false, true);
            else
                manager.CopyProject(input, projectPath, ProjectManager.CopyMode.All);
            if (!File.Exists(projectPath) || !Directory.Exists(Path.ChangeExtension(projectPath, ".edb")))
                throw new IOException("EPLAN did not create the seed project pair.");

            var project = OpenWritableProject(manager, projectPath);
            string[] retained;
            string[] importedForms;
            var titleChanges = new Dictionary<int, string>();
            int removed = 0;
            try
            {
                SetProjectEditor(project, editor);
                var pages = project.Pages.Where(page => page.IsValid).ToArray();
                var keptPages = emptyPages ? new Page[0] : SelectPages(pages, requested);
                retained = keptPages.Select(page => page.Name).ToArray();
                importedForms = ImportSeedForms(project, formInputs, forms);
                if (stockBase)
                    foreach (int id in TitleFields.Values) titleChanges[id] = "";
                if (author != null) titleChanges[10020] = author;
                if (company != null) titleChanges[10015] = company;
                if (description != null) titleChanges[10011] = description;
                SetTitleFields(project, titleChanges);
                if (frame != null)
                {
                    ImportSeedFrame(project, requestedFrame, frame);
                    SetDefaultPlotFrame(project, frame);
                    if (applyFrame)
                        foreach (var page in keptPages)
                            page.Properties.PAGE_FORMPLOT = Path.GetFileNameWithoutExtension(frame);
                }
                var keep = new HashSet<string>(retained, StringComparer.Ordinal);
                foreach (var page in pages.Where(page => !keep.Contains(page.Name)))
                {
                    page.Remove();
                    removed++;
                }
                if (editor != null) project.Properties.PROJ_LASTMODIFICATOR = editor;
            }
            finally { project.Close(); }

            var check = manager.OpenProject(projectPath, ProjectManager.OpenMode.ReadOnly, false);
            if (editor != null && check != null && check.IsValid && check.IsReadOnly &&
                Read(() => check.Properties.PROJ_LASTMODIFICATOR) != editor)
            {
                check.Close();
                // The copy's host user can win an edit made in the same native timestamp second.
                // Advance past it before restamping only this explicitly attributed working copy.
                System.Threading.Thread.Sleep(1100);
                var stamp = OpenWritableProject(manager, projectPath);
                try
                {
                    SetProjectEditor(stamp, editor);
                    stamp.Properties.PROJ_LASTMODIFICATOR = editor;
                }
                finally { stamp.Close(); }
                check = manager.OpenProject(projectPath, ProjectManager.OpenMode.ReadOnly, false);
            }
            if (check == null || !check.IsValid)
                throw new InvalidOperationException("EPLAN could not reopen the seed.");
            try
            {
                if (!check.IsReadOnly) throw new InvalidOperationException("The seed readback must be read-only.");
                if (editor != null && Read(() => check.Properties.PROJ_LASTMODIFICATOR) != editor)
                    throw new InvalidOperationException("The reopened seed did not retain the requested last editor.");
                VerifyTitleFields(check, titleChanges);
                if (!String.Equals(check.ProjectName, projectName, StringComparison.OrdinalIgnoreCase) ||
                    !String.Equals(Path.GetFullPath((string)check.Properties.PROJ_FULL_PROJECTNAME),
                        projectPath, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The seed retained an incorrect native project name or path.");
                var names = new HashSet<string>(check.Pages.Where(page => page.IsValid).Select(page => page.Name), StringComparer.Ordinal);
                if (!names.SetEquals(retained))
                    throw new InvalidOperationException("The reopened seed does not match the requested page set.");
                if (forms.Length != 0 || frame != null)
                {
                    var available = ProjectFormNames(new Masterdata(), check);
                    if (forms.Any(form => !available.Contains(form)) || (frame != null && !available.Contains(frame)))
                        throw new InvalidOperationException("The reopened seed does not contain all requested master data.");
                    if (frame != null && (!SameFrameName(ReadDefaultPlotFrame(check), frame) ||
                        (applyFrame && check.Pages.Where(page => page.IsValid).Any(page => !SameFrameName(
                            Read(() => page.PlotFrame.Name), frame)))))
                        throw new InvalidOperationException("The reopened seed did not retain the requested project or page plot frame.");
                }
            }
            finally { check.Close(); }
            WriteProjectReport(Path.Combine(outputDirectory, "seed-report.json"), "create-seed", version, projectName, false,
                new { passed = true, project = projectPath, source = input, baseUpgraded, stockBase,
                    reopenedTitleBlock = TitleReceipt(titleChanges), reopenedEditor = editor, projectIdentityVerified = true,
                    keptPages = retained, removedPages = removed, embeddedForms = forms, importedForms,
                    plotFrame = frame, applyFrame, defaultFrameVerified = frame != null });
            WriteJson(Path.Combine(outputDirectory, "eplan-working-copy.json"),
                new { schemaVersion = 1, approvedWorkingCopy = true, project = projectPath, source = input });
            Console.WriteLine(projectPath);
            return 0;
        }

        private static string DefaultPlotFrameKey(ProjectSettings settings)
        {
            foreach (string key in new[] { "TrDMProject.Frame", "PROJECT.TrDMProject.Frame" })
                if (settings.ExistSetting(key))
                    return key;
            throw new InvalidOperationException("The EPLAN project has no native standard plot frame setting.");
        }

        private static void SetDefaultPlotFrame(Project project, string frame)
        {
            using (var settings = new ProjectSettings(project))
                settings.SetStringSetting(DefaultPlotFrameKey(settings), frame, 0);
        }

        private static string ReadDefaultPlotFrame(Project project)
        {
            using (var settings = new ProjectSettings(project))
                return settings.GetStringSetting(DefaultPlotFrameKey(settings), 0);
        }

        private static bool SameFrameName(string left, string right)
        {
            return String.Equals(Path.GetFileNameWithoutExtension(left), Path.GetFileNameWithoutExtension(right),
                StringComparison.OrdinalIgnoreCase);
        }

        private static string PlotFrameFileName(string requested)
        {
            if (requested == null) return null;
            string name = Path.GetFileName(requested);
            if (!Regex.IsMatch(name, @"^[^<>:""/\\|?*\x00-\x1f]+\.fn1$", RegexOptions.IgnoreCase))
                throw new ArgumentException("--frame requires a .fn1 master data file.");
            return name;
        }

        private static void ImportSeedFrame(Project project, string requested, string name)
        {
            if (String.Equals(requested, name, StringComparison.Ordinal))
            {
                ImportProjectMasterData(project, new[] { name });
                return;
            }

            ImportLocalProjectMasterData(project, requested, name, "Frames");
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
            ProjectArticleSync articleSync;
            Dictionary<int, string> titleChanges;
            string requestedEditor;
            string projectName = project.ProjectName;
            try
            {
                using (var transaction = new TransactionManager().CreateTransaction())
                {
                    articleSync = EnsureProjectArticles(project, specification, Option(options, "--catalog"),
                        Option(options, "--macro-dir"));
                    transaction.Commit();
                }
                titleChanges = ApplyProjectTitleBlock(project, specification, out requestedEditor);
                result = EplanStandardGenerators.Generate(project, specification, pages, cabinets, cache);
            }
            finally
            {
                try { ClearProjectArticleState(project); }
                finally { project.Close(); }
            }
            if (titleChanges.Count > 0 || !String.IsNullOrWhiteSpace(requestedEditor))
            {
                var reopened = manager.OpenProject(input, ProjectManager.OpenMode.ReadOnly, false);
                if (reopened == null || !reopened.IsValid)
                    throw new InvalidOperationException("Could not reopen the generated project for title-block readback.");
                try
                {
                    VerifyTitleFields(reopened, titleChanges);
                    if (!String.IsNullOrWhiteSpace(requestedEditor))
                    {
                        var generated = new HashSet<string>(result.pages.Where(row => row.state.StartsWith("generated",
                            StringComparison.Ordinal)).Select(row => row.page), StringComparer.OrdinalIgnoreCase);
                        foreach (var page in reopened.Pages.Where(item => generated.Contains(item.Name)))
                            if (Read(() => page.Properties.PAGE_LASTMODIFICATOR) != requestedEditor)
                                throw new InvalidOperationException("The reopened page has an unexpected editor: " + page.Name);
                    }
                }
                finally { reopened.Close(); }
            }
            if (cachePath != null)
                cache.Save(cachePath);
            WriteProjectReport(output, "generate-pages", version, projectName, false,
                new { passed = result.passed, backup = backupPath, articleSync, requestedEditor, reopenedTitleBlock = TitleReceipt(titleChanges), generation = result });
            return result.passed ? 0 : 2;
        }

        // IDs and types are shared by the supported API hosts. 10000/10009/10010 are
        // derived from the project filename and directory; they cannot be cleared as user fields.
        private static readonly Dictionary<string, int> TitleFields = new Dictionary<string, int> {
            { "projectDescription", 10011 }, { "orderNumber", 10013 }, { "commission", 10014 },
            { "company", 10015 }, { "companyAddress1", 10016 }, { "companyAddress2", 10017 },
            { "author", 10020 }, { "checkedBy", 10162 }, { "responsible", 10025 },
            { "make", 10030 }, { "projectType", 10031 }, { "installationLocation", 10032 },
            { "partFeatures", 10033 }, { "customerCode", 10100 }, { "creatorStreet", 10235 },
            { "creatorPostalCode", 10237 }, { "creatorCity", 10238 }, { "creatorPhone", 10240 },
            { "coverNote", 10901 }
        };

        private static bool IsStockBaseName(string name)
        {
            return Regex.IsMatch(name ?? "", @"^(?:IEC_bas00[13]|GB_bas001)$", RegexOptions.IgnoreCase);
        }

        private static string SeedProjectName(string input, string outputDirectory, string requested, bool stockBase)
        {
            string fallback = stockBase ? new DirectoryInfo(outputDirectory).Name : Path.GetFileNameWithoutExtension(input);
            if (stockBase && IsStockBaseName(fallback)) fallback = "Project";
            string name = requested ?? fallback;
            if (String.IsNullOrWhiteSpace(name) || name != name.Trim() || name.TrimEnd('.') != name ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name == "." || name == ".." ||
                (stockBase && IsStockBaseName(name)))
                throw new ArgumentException("Choose a single project name distinct from the stock template.");
            return name;
        }

        private static bool StockTitleValue(int id, string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return false;
            if (id == 10013) return IsStockBaseName(value);
            if (id == 10011) return Regex.IsMatch(value,
                @"Basisprojekt mit Kennzeichnungsstruktur|basic project with (?:an? )?identifier structure|带[有]?\s*(?:IEC|GB).*基本项目",
                RegexOptions.IgnoreCase);
            if (id == 10014) return ReportTextVariants(value).All(v => v.Equals("EPLAN", StringComparison.OrdinalIgnoreCase));
            if (id == 10015 || id == 10020) return Regex.IsMatch(value, @"^EPLAN (?:GmbH|Software)", RegexOptions.IgnoreCase);
            if (id == 10901) return Regex.IsMatch(value, @"EPLAN (?:Beispielprojekt|sample project|example project)", RegexOptions.IgnoreCase);
            return false;
        }

        private static AnyPropertyId TitleId(int id)
        {
            var property = new AnyPropertyId { AsInt = id };
            if (id == 10901) property.Index = 1; // F26_001 uses supplementary field [1].
            return property;
        }

        private static bool MultilingualTitle(int id)
        {
            return id == 10011 || id == 10014 || (id >= 10030 && id <= 10033) || id == 10901;
        }

        private static void SetTitleFields(Project project, IDictionary<int, string> changes)
        {
            foreach (var pair in changes)
            {
                ValidateMacroLabel(pair.Value);
                var id = TitleId(pair.Key);
                if (MultilingualTitle(pair.Key))
                    project.Properties[id] = pair.Value.Length == 0 ? new MultiLangString() : EplanSchematicDsl.Localized(pair.Value);
                else
                    project.Properties[id] = pair.Value;
            }
        }

        private static object[] TitleReceipt(Dictionary<int, string> fields)
        {
            return fields.OrderBy(pair => pair.Key).Select(pair => (object)new { id = pair.Key, value = pair.Value }).ToArray();
        }

        private static void VerifyTitleFields(Project project, IDictionary<int, string> changes)
        {
            foreach (var pair in changes)
            {
                string raw = Read(() => project.Properties[TitleId(pair.Key)]);
                var variants = ReportTextVariants(raw);
                bool matches = pair.Value.Length == 0 ? variants.Length == 0 :
                    (MultilingualTitle(pair.Key) ? variants.Length == 1 && variants[0] == NormalizeReportText(pair.Value) :
                    raw == pair.Value);
                if (!matches) throw new InvalidOperationException("Reopened title-block property " + pair.Key + " differs from its expected value.");
            }
        }

        private static Dictionary<int, string> ApplyProjectTitleBlock(Project project, IDictionary<string, object> specification, out string editor)
        {
            var projectSpec = MarkerValue(specification, "project") as IDictionary<string, object>;
            var title = projectSpec == null ? null : MarkerValue(projectSpec, "titleBlock") as IDictionary<string, object>;
            var changes = new Dictionary<int, string>();
            bool stockContact = StockTitleValue(10020, Read(() => project.Properties.PROJ_CREATOR));
            foreach (var field in TitleFields)
            {
                object value;
                if (title != null && title.TryGetValue(field.Key, out value))
                {
                    if (!(value is string)) throw new InvalidDataException("Expected text for titleBlock." + field.Key);
                    changes[field.Value] = (string)value;
                }
                else if (StockTitleValue(field.Value, Read(() => project.Properties[TitleId(field.Value)])) ||
                    (stockContact && (field.Value == 10016 || field.Value == 10017 || (field.Value >= 10235 && field.Value <= 10240))))
                    changes[field.Value] = "";
            }
            editor = title == null ? null : MarkerValue(title, "editor") as string;
            SetProjectEditor(project, editor);
            SetTitleFields(project, changes);
            return changes;
        }

        private static void SetProjectEditor(Project project, string editor)
        {
            ValidateMacroLabel(editor);
            if (!String.IsNullOrWhiteSpace(editor))
            {
                var currentUser = typeof(Project).GetProperty("CurrentUserName");
                if (currentUser == null || !currentUser.CanWrite)
                    throw new NotSupportedException("This EPLAN host cannot set the title-block editor identity.");
                currentUser.SetValue(project, editor, null);
            }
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
                        (key == "macroPath" || key == "panelMacroPath" || key == "schematicMacroPath" || key == "dxfPath"))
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
                !new[] { ".elk", ".zw1", ".zw9" }.Contains(sourceExtension, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("The marker must point to this working project and a distinct existing source .elk, .zw1 or .zw9.");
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
            var articleTypes = PanelLegendArticleTypes(project);
            bool passed = layouts.Length > 0;
            var reportsByPage = new List<object>();
            foreach (var page in layouts)
            {
                bool validPage;
                reportsByPage.Add(ReadPanelFormPage(page, articleTypes, out validPage));
                passed &= validPage;
            }
            exit = passed ? 0 : 2;
            return new { passed, pages = reportsByPage };
        }

        private static Dictionary<string, string[]> PanelLegendArticleTypes(Project project)
        {
            return project.Articles.GroupBy(article => article.PartNr, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.SelectMany(article => new[] {
                    Read(() => article.Properties.ARTICLE_TYPENR),
                    Read(() => article.Properties.ARTICLE_ORDERNR),
                    article.PartNr
                }).Where(value => !String.IsNullOrWhiteSpace(value))
                    .Distinct(StringComparer.Ordinal).ToArray(), StringComparer.OrdinalIgnoreCase);
        }

        private static object ReadPanelFormPage(Page page, Dictionary<string, string[]> articleTypes, out bool valid)
        {
            var panels = page.Functions.Where(item => Symbol(item) == "PAN").ToArray();
            var items = page.Functions.Where(item => Symbol(item) == "PANP").ToArray();
            var reports = PanelLegendReferences(page).ToArray();
            var plateBounds = panels.Select(p => new { plate = p, box = Bounds.Of(p.GetBoundingBox()) })
                .Where(p => p.box != null).ToArray();
            var details = items.Select(item => {
                var b = Bounds.Of(item.GetBoundingBox());
                var owners = plateBounds.Where(p => b != null && b.Left >= p.box.Left - .01 && b.Right <= p.box.Right + .01 &&
                    b.Bottom >= p.box.Bottom - .01 && b.Top <= p.box.Top + .01).ToArray();
                var fd = item.FunctionDefinition;
                return new PanelLegendItem {
                    objectId = Id(item), device = item.Name,
                    order = Read(() => item.Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID),
                    functionText = Read(() => item.Properties.FUNC_TEXT),
                    part = Read(() => item.Properties.FUNC_ARTICLE_PARTNR[1]),
                    terminalNumber = Read(() => item.Properties.FUNC_PINORTERMINALNUMBER),
                    panel = owners.Length == 1 ? owners[0].plate.Name : null,
                    kind = fd != null && fd.FunctionCategory == Eplan.EplApi.Base.Enums.FunctionCategory.ArticlePlacement &&
                        fd.Group == 1 ? fd.Id : -1,
                    left = b == null ? 0 : b.Left, right = b == null ? 0 : b.Right,
                    centerY = b == null ? 0 : (b.Bottom + b.Top) / 2
                };
            }).ToArray();
            valid = panels.Length > 0 && items.Length > 0 && reports.Length > 0 &&
                items.All(item => !item.IsMainFunction);
            var records = new List<object>();
            var coveredItems = new HashSet<string>(StringComparer.Ordinal);
            foreach (var report in reports)
            {
                var evidence = ReadReportText(report).ToArray();
                var rows = MatchLegendRows(evidence, details, articleTypes);
                coveredItems.UnionWith(rows.Select(item => item.objectId));
                bool fourColumns = rows.Length > 0;
                valid &= fourColumns;
                records.Add(new
                {
                    referenceId = Id(report), form = report.ReportBlock.FormName,
                    evaluatedFunctions = report.ReportBlock.Functions.Length, textCells = evidence.Length,
                    fourColumns, matchedRows = rows.Length, fourColumnEvidence = rows
                });
            }
            int matchedRows = coveredItems.Count;
            if (matchedRows < details.Length && details.Any(d => d.kind == 3 && String.IsNullOrWhiteSpace(d.order))) {
                var installed = page.Project.Pages.Where(p => IsNativeSchematic(p.PageType)).SelectMany(p => p.Functions)
                    // EPLAN 2027 reports IsTemplate=true on the placed ST 2,5 when it covers its exact
                    // article template. Require a native placed schematic symbol and a real strip instead.
                    .OfType<Eplan.EplApi.DataModel.EObjects.Terminal>().Where(t => t.IsValid && t.IsPlaced && t.IsMainTerminal &&
                        !String.IsNullOrWhiteSpace(Symbol(t)) &&
                        t.FunctionDefinition.FunctionCategory == Eplan.EplApi.Base.Enums.FunctionCategory.Terminal &&
                        t.TerminalStrip != null && t.TerminalStrip.IsValid)
                    .ToLookup(t => t.TerminalStrip.Name, t => new KeyValuePair<string,string>(t.Name,
                        Read(() => t.Properties.FUNC_ARTICLE_PARTNR[1])), StringComparer.Ordinal);
                var orders = details.Where(d => !String.IsNullOrWhiteSpace(d.order)).ToLookup(d => d.order.Trim());
                foreach (var strip in details.GroupBy(d => (d.device ?? "").Split(':')[0])) {
                    var first = strip.OrderBy(d => d.left).First();
                    if (!String.IsNullOrWhiteSpace(first.order) && orders[first.order.Trim()].Count() == 1)
                        CoverTerminalStripMembers(strip.ToArray(), installed[strip.Key].ToArray(), coveredItems);
                }
            }
            valid &= coveredItems.Count == details.Length;
            return new { name = page.Name, passed = valid, panels = panels.Length, placements = items.Length,
                populatedFunctionTexts = details.Count(item => !String.IsNullOrWhiteSpace(item.functionText)),
                functionTextProperty = 20011, matchedLegendRows = matchedRows, matchedPlacements = coveredItems.Count, items = details, reports = records };
        }

        private static void CoverTerminalStripMembers(PanelLegendItem[] strip, KeyValuePair<string,string>[] schematic, HashSet<string> covered)
        {
            var sequence = strip.OrderBy(d => d.left).ToArray();
            var first = sequence[0];
            int dash = (first.device ?? "").IndexOf('-');
            if (sequence.Length < 2 || String.IsNullOrEmpty(first.panel) || dash <= 0 ||
                !first.panel.StartsWith(first.device.Substring(0, dash + 1), StringComparison.Ordinal) ||
                !covered.Contains(first.objectId) || first.kind != 1 || String.IsNullOrWhiteSpace(first.order) ||
                String.IsNullOrWhiteSpace(first.functionText)) return;
            // One real main terminal and one matching part per mounted position. A device name
            // or a blank caption alone is insufficient to waive a native four-column row.
            if (sequence.Any(d => String.IsNullOrWhiteSpace(d.part)) || schematic.Select(p => p.Key).Distinct().Count() != schematic.Length ||
                !sequence.Select(d => d.part).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).SequenceEqual(
                    schematic.Select(p => p.Value).OrderBy(s => s, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase)) return;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 1; i < sequence.Length; i++) {
                var member = sequence[i];
                if (member.kind != 3 || member.panel != first.panel || !String.IsNullOrWhiteSpace(member.order) ||
                    Math.Abs(member.centerY - first.centerY) > .1 || Math.Abs(member.left - sequence[i-1].right) > .25) return;
                string terminal = member.device.Contains(":") ? member.device : first.device + ":" + member.terminalNumber;
                if (!seen.Add(terminal) || !schematic.Any(p => p.Key == terminal &&
                    String.Equals(p.Value, member.part, StringComparison.OrdinalIgnoreCase))) return;
            }
            covered.UnionWith(sequence.Select(d => d.objectId));
        }

        private sealed class PanelLegendItem
        {
            public string objectId { get; set; }
            public string device { get; set; }
            public string order { get; set; }
            public string functionText { get; set; }
            public string part { get; set; }
            internal string panel, terminalNumber;
            internal int kind;
            internal double left, right, centerY;
        }

        private sealed class LegendText
        {
            public double x { get; set; }
            public double y { get; set; }
            public string text { get; set; }
            public string[] variants { get; set; }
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
                    var variants = ReportTextVariants(Read(() => label.Contents));
                    if (variants.Length != 0)
                        yield return new LegendText {
                            x = label.Location.X, y = label.Location.Y, text = variants[0], variants = variants
                        };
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
                var descriptions = ReportTextVariants(item.functionText);
                string order = NormalizeReportText(item.order);
                if (shortDesign.Length == 0 || descriptions.Length == 0 || order.Length == 0)
                    continue;
                string[] types;
                if (!articleTypes.TryGetValue(item.part, out types))
                    continue;
                int index = rows.FindIndex(row => row[0].variants.Contains(order, StringComparer.Ordinal) &&
                    row[1].variants.Any(value => value.EndsWith(shortDesign, StringComparison.Ordinal)) &&
                    row[2].variants.Intersect(descriptions, StringComparer.Ordinal).Any() &&
                    row[3].variants.Intersect(types, StringComparer.Ordinal).Any());
                if (index >= 0)
                {
                    matched.Add(new LegendRow { objectId = item.objectId, columns = rows[index] });
                    rows.RemoveAt(index);
                }
            }
            return matched.ToArray();
        }

        private static string[] ReportTextVariants(string text)
        {
            return Regex.Split(text ?? "", @"(?:^|;)[a-z?]{2}_[A-Z?]{2}@")
                .Select(NormalizeReportText).Where(value => value.Length != 0)
                .Distinct(StringComparer.Ordinal).ToArray();
        }

        private static string NormalizeReportText(string text)
        {
            return Regex.Replace(text ?? "", @"(?:^|;)[a-z?]{2}_[A-Z?]{2}@", "").Trim().TrimEnd(';').Trim();
        }
    }
}
