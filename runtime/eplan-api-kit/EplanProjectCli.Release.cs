using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;
using DocumentType = Eplan.EplApi.DataModel.DocumentTypeManager.DocumentType;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        private sealed class ReleaseSnapshot
        {
            public int pages { get { return pageIdentities.Length; } }
            public int reports { get { return reportIdentities.Length; } }
            public string[] pageIdentities { get; set; }
            public string[] reportIdentities { get; set; }
        }

        private static readonly KeyValuePair<DocumentType, string>[] ReportFormExtensions = {
            new KeyValuePair<DocumentType, string>(DocumentType.PartsSumList, ".f02"),
            new KeyValuePair<DocumentType, string>(DocumentType.InterconnectDiagram, ".f09"),
            new KeyValuePair<DocumentType, string>(DocumentType.CableOverview, ".f10"),
            new KeyValuePair<DocumentType, string>(DocumentType.TerminalConnectiondiagram, ".f11"),
            new KeyValuePair<DocumentType, string>(DocumentType.TerminalLineupDiagram, ".f12"),
            new KeyValuePair<DocumentType, string>(DocumentType.TerminalStripOverview, ".f14"),
            new KeyValuePair<DocumentType, string>(DocumentType.PLCDiagram, ".f19"),
            new KeyValuePair<DocumentType, string>(DocumentType.PLCCardOverview, ".f20"),
            new KeyValuePair<DocumentType, string>(DocumentType.TableOfContents, ".f06")
        };

        private static int BuildReports(ProjectManager manager, string input, string output,
            Dictionary<string, string> options, string version)
        {
            bool export = options.ContainsKey("--export-pdf");
            bool backup = options.ContainsKey("--backup-zw1");
            bool createBase = options.ContainsKey("--base-zw9");
            bool verifyRestore = options.ContainsKey("--verify-restore");
            bool verifyBase = options.ContainsKey("--verify-base") || (createBase && verifyRestore);
            bool allowIncomplete = options.ContainsKey("--allow-incomplete");
            if (verifyRestore && !backup)
                throw new ArgumentException("--verify-restore requires --backup-zw1.");
            if (verifyBase && !createBase)
                throw new ArgumentException("--verify-base requires --base-zw9.");
            if (options.ContainsKey("--scheme") && !export)
                throw new ArgumentException("--scheme requires --export-pdf.");
            var forms = ListOption(options, "--forms");
            ValidateReportFormNames(forms);

            var names = new List<string>();
            if (export) names.Add("project.pdf");
            if (backup) names.Add("project.zw1");
            if (createBase) names.Add("project.zw9");
            names.Add("build-reports.json");
            foreach (string name in names)
            {
                string target = Path.Combine(output, name);
                EnsureOutputOutsideDatabase(target);
                if (File.Exists(target) || Directory.Exists(target))
                    throw new IOException("Release output already exists: " + target);
                if (options.ContainsKey("--plan") && String.Equals(Path.GetFullPath(options["--plan"]),
                    target, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("--plan must be separate from report output files.");
            }

            string staging = Path.Combine(output, ".eplan-reports-" + Guid.NewGuid().ToString("N"));
            var published = new List<string>();
            Directory.CreateDirectory(staging);
            try
            {
                var project = OpenWritableProject(manager, input);
                string projectName = project.ProjectName;
                ReleaseSnapshot baseline;
                ReportQuality reportQuality;
                DeliverySummary deliverables;
                string[] addedForms;
                string[] generatedTemplates;
                int generatedLegends;
                var reportErrors = new List<string>();
                try
                {
                    new Generate().Connections(project, true);
                    addedForms = ImportProjectMasterData(project, forms);
                    using (var reports = new Reports())
                    {
                        var required = RequiredReportTypes(ReportableFunctions(project)).ToArray();
                        try
                        {
                            reports.GenerateProject(project);
                            var present = PresentReportTypes(project.Pages);
                            var missing = required.Where(type => !present.Contains(type)).ToArray();
                            if (missing.Length != 0)
                                reports.CreateReportsFromTemplates(project, missing);
                        }
                        catch (BaseException error) { reportErrors.Add("Existing report templates: " + error.Message); }
                        catch (ApplicationException error) { reportErrors.Add("Existing report templates: " + error.Message); }
                        generatedTemplates = FillMissingReportBlocks(project, reports, forms, required, reportErrors);
                        bool filledTitles = FillReportTitles(project);
                        var contentsPages = project.Pages.Where(page => page.IsValid && page.ReportBlock != null &&
                            page.ReportBlock.Type == DocumentType.TableOfContents).ToArray();
                        if (contentsPages.Length != 0 && (filledTitles || generatedTemplates.Length != 0))
                        {
                            try
                            {
                                foreach (var page in contentsPages)
                                    if (page.IsValid) reports.Update(page);
                            }
                            catch (BaseException error) { reportErrors.Add("Table of contents update: " + error.Message); }
                            catch (ApplicationException error) { reportErrors.Add("Table of contents update: " + error.Message); }
                        }
                    }
                    try { generatedLegends = EnsurePanelLegends(project, forms); }
                    catch (BaseException error) { generatedLegends = 0; reportErrors.Add(error.Message); }
                    catch (InvalidOperationException error) { generatedLegends = 0; reportErrors.Add(error.Message); }
                    FillReportTitles(project);
                    reportQuality = ReadReportQuality(project, project.Pages.Where(page => page.IsValid).ToArray());
                    baseline = ReadReleaseSnapshot(project);
                    deliverables = InspectDeliverables(project, project.Pages.Where(page => page.IsValid).ToArray(), options);
                    if (export && (allowIncomplete || (deliverables.fullReleaseReady && reportQuality.passed)))
                        WritePdf(project.Pages.Where(page => page.IsValid).ToArray(),
                            Path.Combine(staging, "project.pdf"), Option(options, "--scheme"));
                }
                finally { project.Close(); }

                ReleaseSnapshot restored = null;
                ReleaseSnapshot baseRestored = null;
                var verificationErrors = new List<string>();
                bool generateArtifacts = allowIncomplete || (deliverables.fullReleaseReady && reportQuality.passed);
                if (backup && generateArtifacts)
                {
                    string archive = WriteProjectArchive(input, staging, "project", false, "Project release backup");
                    if (verifyRestore)
                    {
                        try { restored = ReadRestoredProject(manager, archive, Path.Combine(staging, "restore-verification")); }
                        catch (BaseException error) { verificationErrors.Add("Backup restore: " + error.Message); }
                        catch (InvalidOperationException error) { verificationErrors.Add("Backup restore: " + error.Message); }
                        if (restored != null && !SameReleaseSnapshot(baseline, restored))
                            verificationErrors.Add("The restored backup has different page or report identities.");
                    }
                }
                if (createBase && generateArtifacts)
                {
                    string archive = WriteProjectArchive(input, staging, "project", true, "Project release base");
                    if (verifyBase)
                    {
                        try { baseRestored = ReadRebuiltBase(manager, archive, Path.Combine(staging, "base-verification")); }
                        catch (BaseException error) { verificationErrors.Add("Base project rebuild: " + error.Message); }
                        catch (InvalidOperationException error) { verificationErrors.Add("Base project rebuild: " + error.Message); }
                        if (baseRestored != null && !SameReleaseSnapshot(baseline, baseRestored))
                            verificationErrors.Add("The rebuilt base has different page or report identities.");
                    }
                }

                bool passed = generateArtifacts && verificationErrors.Count == 0;
                var report = new
                {
                    passed, allowIncomplete, connectionsGenerated = true, requestedForms = forms, importedForms = addedForms,
                    createdReportTypes = generatedTemplates, reportErrors = reportErrors.ToArray(), reportQuality, deliverables,
                    panelLegendsGenerated = generatedLegends, projectSnapshot = baseline, restoredSnapshot = restored,
                    restoreVerified = verifyRestore && SameReleaseSnapshot(baseline, restored),
                    baseVerified = verifyBase && SameReleaseSnapshot(baseline, baseRestored), baseRestoredSnapshot = baseRestored,
                    verificationErrors = verificationErrors.ToArray(),
                    files = passed ? names.Where(name => name != "build-reports.json").ToArray() : new string[0]
                };
                if (!passed)
                {
                    WriteProjectReport(Path.Combine(output, "build-reports.json"), "build-reports", version, projectName, false, report);
                    return 2;
                }
                WriteProjectReport(Path.Combine(staging, "build-reports.json"), "build-reports", version, projectName, false, report);
                foreach (string name in names)
                {
                    string destination = Path.Combine(output, name);
                    File.Move(Path.Combine(staging, name), destination);
                    published.Add(destination);
                }
                Console.WriteLine(Path.Combine(output, "build-reports.json"));
                return 0;
            }
            catch
            {
                foreach (string path in published) File.Delete(path);
                throw;
            }
            finally { Directory.Delete(staging, true); }
        }

        private static void ValidateReportFormNames(IEnumerable<string> forms)
        {
            if (forms.Any(form => Path.GetFileName(form) != form ||
                !System.Text.RegularExpressions.Regex.IsMatch(form, @"^[^<>:""/\\|?*\x00-\x1f]+\.f\d{2}$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                throw new ArgumentException("--forms requires installed form file names such as F18_001.f18.");
        }

        private static string[] FillMissingReportBlocks(Project project, Reports reports, string[] forms,
            DocumentType[] required, List<string> errors)
        {
            var created = new List<string>();
            var actual = PresentReportTypes(project.Pages.Where(page => page.IsValid));
            foreach (var entry in ReportFormExtensions.Where(item => required.Contains(item.Key) && !actual.Contains(item.Key)))
            {
                var candidates = forms.Where(form => String.Equals(Path.GetExtension(form), entry.Value,
                    StringComparison.OrdinalIgnoreCase)).ToArray();
                if (candidates.Length != 1)
                {
                    if (candidates.Length > 1)
                        errors.Add("Supply one approved " + entry.Value + " form for " + entry.Key + ".");
                    continue;
                }
                try
                {
                    var block = new ReportBlock();
                    block.Create(project);
                    block.Type = entry.Key;
                    block.ManualPageDescription = EplanSchematicDsl.Localized(ReportTypeTitle(entry.Key));
                    block.FormName = Path.GetFileNameWithoutExtension(candidates[0]);
                    var updateForm = typeof(ReportBlock).GetProperty("UpdateUsingThisForm");
                    if (updateForm != null && updateForm.CanWrite)
                        updateForm.SetValue(block, true, null);
                    string start = NextReportPage(project, entry.Key);
                    if (reports.CreateReport(block, start) && PresentReportTypes(project.Pages).Contains(entry.Key))
                        created.Add(entry.Key.ToString());
                    else
                        errors.Add("No native " + entry.Key + " report was produced from " + candidates[0] + ".");
                }
                catch (BaseException error) { errors.Add(entry.Key + ": " + error.Message); }
                catch (ApplicationException error) { errors.Add(entry.Key + ": " + error.Message); }
                catch (InvalidOperationException error) { errors.Add(entry.Key + ": " + error.Message); }
            }
            return created.ToArray();
        }

        private static string NextReportPage(Project project, DocumentType type)
        {
            var pages = project.Pages.Where(page => page.IsValid).ToArray();
            // Page enumeration is the native export order, including structure ordering.
            string original = pages.Where(IsDeliveryDesignPage).Select(page => page.Name).LastOrDefault() ?? "";
            string prefix = original.Substring(0, original.LastIndexOf('/') + 1);
            var used = new HashSet<string>(pages.Select(page => page.Name), StringComparer.OrdinalIgnoreCase);
            int start = type == DocumentType.TableOfContents ? 900 : 910;
            for (int counter = start; counter <= 999; ++counter)
            {
                string candidate = prefix + counter.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!used.Any(name => name.Equals(candidate, StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith(candidate + ".", StringComparison.OrdinalIgnoreCase)))
                    return candidate;
            }
            throw new InvalidOperationException("The report page band 900–999 has no free page in " + prefix + ".");
        }

        private static string[] SeedFormNames(string[] inputs)
        {
            var names = inputs.Select(Path.GetFileName).ToArray();
            ValidateReportFormNames(names);
            if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
                throw new ArgumentException("Specify each seed form name only once.");
            for (int index = 0; index < inputs.Length; ++index)
                if (inputs[index] != names[index] && !File.Exists(inputs[index]))
                    throw new FileNotFoundException("The specified seed form is unavailable.", inputs[index]);
            return names;
        }

        private static string[] ImportSeedForms(Project project, string[] inputs, string[] names)
        {
            var imported = new List<string>();
            for (int index = 0; index < inputs.Length; ++index)
                imported.AddRange(inputs[index] == names[index] ?
                    ImportProjectMasterData(project, new[] { names[index] }) :
                    ImportLocalProjectMasterData(project, inputs[index], names[index], "Forms"));
            return imported.ToArray();
        }

        private static string[] ImportLocalProjectMasterData(Project project, string requested, string name, string directorySetting)
        {
            string source = Path.GetFullPath(requested);
            if (!File.Exists(source))
                throw new FileNotFoundException("The selected local master data file is unavailable.", source);

            // AddToProjectEx takes a file name and resolves it against the configured directory.
            // Point it to the source only for this import, then restore the previous directory.
            return InMasterDataDirectory(directorySetting, Path.GetDirectoryName(source),
                () => ImportProjectMasterData(project, new[] { name }, true));
        }

        // EPLAN routes both project-form exports and explicit-path imports through this user setting.
        // The mutex is shared between every kit process using the same named directory.
        private static T InMasterDataDirectory<T>(string directorySetting, string directory, Func<T> operation)
        {
            string key = "USER.TrDMProject.Masterdata.Pathnames." + directorySetting;
            using (var guard = new System.Threading.Mutex(false, @"Local\EplanEngineering_Masterdata_" + directorySetting))
            {
                try { guard.WaitOne(); }
                catch (System.Threading.AbandonedMutexException) { /* this process owns the mutex */ }
                try
                {
                    var settings = new Settings();
                    string original = settings.GetStringSetting(key, 0);
                    string target = Path.GetFullPath(directory);
                    settings.SetStringSetting(key, target, 0);
                    try
                    {
                        if (!String.Equals(Path.GetFullPath(settings.GetStringSetting(key, 0)), target, StringComparison.OrdinalIgnoreCase))
                            throw new IOException("EPLAN did not activate the requested master data directory.");
                        return operation();
                    }
                    finally
                    {
                        if (String.Equals(settings.GetStringSetting(key, 0), target, StringComparison.OrdinalIgnoreCase))
                            settings.SetStringSetting(key, original, 0);
                        else
                            throw new IOException("The master data directory was changed externally during the operation.");
                    }
                }
                finally { guard.ReleaseMutex(); }
            }
        }

        private static string[] ImportProjectMasterData(Project project, IEnumerable<string> files, bool refresh = false)
        {
            var requested = files.ToArray();
            if (requested.Length == 0)
                return requested;
            var masterdata = new Masterdata();
            var available = ProjectFormNames(masterdata, project);
            var missing = requested.Where(file => refresh || !available.Contains(file)).ToArray();
            if (missing.Length == 0)
                return missing;
            var names = new StringCollection();
            names.AddRange(missing);
            var errors = masterdata.AddToProjectEx(project, names);
            if (errors.Count != 0)
                throw new IOException("Native project master data import failed: " + String.Join(", ", errors.Keys.Cast<object>()));
            available = ProjectFormNames(masterdata, project);
            if (missing.Any(form => !available.Contains(form)))
                throw new IOException("The imported master data could not be read back from the project.");
            return missing;
        }

        private static HashSet<string> ProjectFormNames(Masterdata masterdata, Project project)
        {
            return new HashSet<string>(masterdata.get_ProjectEntries(project).Cast<string>()
                .Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
        }

        private static int EnsurePanelLegends(Project project, string[] forms)
        {
            int generated = 0;
            string form = null;
            foreach (var page in project.Pages.Where(page => page.IsValid && page.PageType == DocumentTypeManager.DocumentType.PanelLayout))
            {
                var placed = page.Functions.Where(item => Symbol(item) == "PANP").ToArray();
                if (placed.Length == 0)
                    continue;
                var covered = new HashSet<string>(PanelLegendReferences(page)
                    .SelectMany(reference => reference.ReportBlock.Functions).Select(Id), StringComparer.Ordinal);
                foreach (var panel in page.Functions.Where(item => Symbol(item) == "PAN"))
                {
                    // Captions created against a mounting panel retain its PAN reference rather than listing every PANP.
                    if (covered.Contains(Id(panel)))
                        continue;
                    PointD[] box = panel.GetBoundingBox();
                    double left = Math.Min(box[0].X, box[1].X);
                    double right = Math.Max(box[0].X, box[1].X);
                    double top = Math.Max(box[0].Y, box[1].Y);
                    double bottom = Math.Min(box[0].Y, box[1].Y);
                    var items = placed.Where(item => item.Location.X >= left && item.Location.X <= right &&
                        item.Location.Y >= bottom && item.Location.Y <= top).ToArray();
                    if (items.Length == 0 || items.All(item => covered.Contains(Id(item))))
                        continue;
                    if (items.Any(item => covered.Contains(Id(item))))
                        throw new InvalidOperationException("An existing panel legend covers only part of a panel. Review the legend on " + page.Name + ".");
                    if (form == null)
                    {
                        var candidates = forms.Where(name => name.EndsWith(".f18", StringComparison.OrdinalIgnoreCase)).ToArray();
                        if (candidates.Length == 0)
                            continue;
                        if (candidates.Length > 1)
                            throw new InvalidOperationException("Supply one approved four-column .f18 form for automatic legend generation.");
                        form = candidates[0];
                    }
                    double scale = (double)page.Properties.PAGE_SCALE;
                    EplanApiToolkit.EmbedPanelLegend(project, page, panel, form, new PointD(right + 8 * scale, top - 12.0 * scale));
                    if (!PanelLegendReferences(page).Any(reference => String.Equals(
                        reference.ReportBlock.FormName, Path.GetFileNameWithoutExtension(form), StringComparison.OrdinalIgnoreCase) &&
                        reference.ReportBlock.Functions.Any(function => Id(function) == Id(panel))))
                        throw new InvalidOperationException("The embedded panel legend could not be read back on " + page.Name + ".");
                    covered.Add(Id(panel));
                    covered.UnionWith(items.Select(Id));
                    generated++;
                }
            }
            return generated;
        }

        private static IEnumerable<ReportBlockReference> PanelLegendReferences(Page page)
        {
            return ReportReferences(page.AllFirstLevelPlacements).Where(reference => reference.ReportBlock != null &&
                reference.ReportBlock.IsValid && reference.ReportBlock.Type == DocumentTypeManager.DocumentType.PanelLayoutCaption);
        }

        private static ReleaseSnapshot ReadReleaseSnapshot(Project project)
        {
            var pages = project.Pages.Where(page => page.IsValid).ToArray();
            var reports = new List<string>();
            foreach (var page in pages)
            {
                var block = page.ReportBlock;
                if (block != null && block.IsValid)
                    reports.Add(page.Name + "|page|" + block.Type + "|" + block.FormName + "|" + Read(() => page.Properties.PAGE_NOMINATIOMN));
                foreach (var reference in ReportReferences(page.AllFirstLevelPlacements))
                {
                    block = reference.ReportBlock;
                    if (block != null && block.IsValid)
                        reports.Add(page.Name + "|embedded|" + block.Type + "|" + block.FormName);
                }
            }
            return new ReleaseSnapshot
            {
                pageIdentities = pages.Select(page => page.Name + "|" + page.PageType).OrderBy(name => name, StringComparer.Ordinal).ToArray(),
                reportIdentities = reports.OrderBy(name => name, StringComparer.Ordinal).ToArray()
            };
        }

        private static string WriteProjectArchive(string project, string directory, string name, bool createBase, string comment)
        {
            string path = Path.Combine(directory, name + (createBase ? ".zw9" : ".zw1"));
            new Backup().Project(project, comment, directory, name, createBase ? Backup.Type.CreateBase : Backup.Type.MakeBackup, false);
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
                throw new IOException("EPLAN did not create the requested project archive: " + Path.GetFileName(path));
            return path;
        }

        private static ReleaseSnapshot ReadRestoredProject(ProjectManager manager, string archive, string destination)
        {
            Directory.CreateDirectory(destination);
            new Restore().Project(new StringCollection { archive }, destination, "restored", false, true);
            var project = manager.OpenProject(Path.Combine(destination, "restored.elk"), ProjectManager.OpenMode.ReadOnly, false);
            if (project == null || !project.IsValid)
                throw new InvalidOperationException("EPLAN could not open the project restored from the archive.");
            try
            {
                if (!project.IsReadOnly)
                    throw new InvalidOperationException("The restored backup was not reopened read-only.");
                return ReadReleaseSnapshot(project);
            }
            finally { project.Close(); }
        }

        private static bool SameReleaseSnapshot(ReleaseSnapshot first, ReleaseSnapshot second)
        {
            return first != null && second != null && first.pageIdentities.SequenceEqual(second.pageIdentities) &&
                first.reportIdentities.SequenceEqual(second.reportIdentities);
        }

        private static ReleaseSnapshot ReadRebuiltBase(ProjectManager manager, string archive, string destination)
        {
            Directory.CreateDirectory(destination);
            string input = Path.Combine(destination, "rebuilt.elk");
            var project = manager.CreateProject(input, archive);
            if (project == null || !project.IsValid)
                throw new InvalidOperationException("EPLAN could not create a project from the saved base.");
            try
            {
                if (project.IsReadOnly)
                    throw new InvalidOperationException("The rebuilt base could not be opened for report regeneration.");
                new Generate().Connections(project, true);
                using (var reports = new Reports())
                    reports.GenerateProject(project);
            }
            finally { project.Close(); }
            project = manager.OpenProject(input, ProjectManager.OpenMode.ReadOnly, false);
            if (project == null || !project.IsValid)
                throw new InvalidOperationException("EPLAN could not reopen the rebuilt project.");
            try
            {
                if (!project.IsReadOnly)
                    throw new InvalidOperationException("The rebuilt base was not reopened read-only.");
                return ReadReleaseSnapshot(project);
            }
            finally { project.Close(); }
        }
    }
}
