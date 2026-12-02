using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;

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

        private static int BuildReports(ProjectManager manager, string input, string output,
            Dictionary<string, string> options, string version)
        {
            bool export = options.ContainsKey("--export-pdf");
            bool backup = options.ContainsKey("--backup-zw1");
            bool createBase = options.ContainsKey("--base-zw9");
            bool verifyRestore = options.ContainsKey("--verify-restore");
            if (verifyRestore && !backup)
                throw new ArgumentException("--verify-restore requires --backup-zw1.");
            if (options.ContainsKey("--scheme") && !export)
                throw new ArgumentException("--scheme requires --export-pdf.");
            var forms = ListOption(options, "--forms");
            if (forms.Any(form => Path.GetFileName(form) != form ||
                !System.Text.RegularExpressions.Regex.IsMatch(form, @"^[^<>:""/\\|?*\x00-\x1f]+\.f\d{2}$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                throw new ArgumentException("--forms requires installed form file names such as F18_001.f18.");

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
            }

            string staging = Path.Combine(output, ".eplan-reports-" + Guid.NewGuid().ToString("N"));
            var published = new List<string>();
            Directory.CreateDirectory(staging);
            try
            {
                var project = OpenWritableProject(manager, input);
                string projectName = project.ProjectName;
                ReleaseSnapshot baseline;
                string[] addedForms;
                int generatedLegends;
                try
                {
                    new Generate().Connections(project, true);
                    addedForms = ImportReportForms(project, forms);
                    using (var reports = new Reports())
                        reports.GenerateProject(project);
                    generatedLegends = EnsurePanelLegends(project, forms);
                    baseline = ReadReleaseSnapshot(project);
                    if (export)
                        WritePdf(project.Pages.Where(page => page.IsValid).ToArray(),
                            Path.Combine(staging, "project.pdf"), Option(options, "--scheme"));
                }
                finally { project.Close(); }

                ReleaseSnapshot restored = null;
                bool passed = true;
                if (backup)
                {
                    string archive = WriteProjectArchive(input, staging, "project", false, "Project release backup");
                    if (verifyRestore)
                    {
                        restored = ReadRestoredProject(manager, archive, Path.Combine(staging, "restore-verification"));
                        passed = baseline.pageIdentities.SequenceEqual(restored.pageIdentities) &&
                            baseline.reportIdentities.SequenceEqual(restored.reportIdentities);
                    }
                }
                if (createBase)
                    WriteProjectArchive(input, staging, "project", true, "Project release base");

                var report = new
                {
                    passed, connectionsGenerated = true, requestedForms = forms, importedForms = addedForms,
                    panelLegendsGenerated = generatedLegends, projectSnapshot = baseline, restoredSnapshot = restored,
                    restoreVerified = verifyRestore && passed, files = names.Where(name => name != "build-reports.json").ToArray()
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

        private static string[] ImportReportForms(Project project, IEnumerable<string> forms)
        {
            var masterdata = new Masterdata();
            var available = ProjectFormNames(masterdata, project);
            var missing = forms.Where(form => !available.Contains(form)).ToArray();
            if (missing.Length == 0)
                return missing;
            var names = new StringCollection();
            names.AddRange(missing);
            var errors = masterdata.AddToProjectEx(project, names);
            if (errors.Count != 0)
                throw new IOException("Native form import failed: " + String.Join(", ", errors.Keys.Cast<object>()));
            available = ProjectFormNames(masterdata, project);
            if (missing.Any(form => !available.Contains(form)))
                throw new IOException("The imported forms could not be read back from the project.");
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
                        form = forms.FirstOrDefault(name => name.EndsWith(".f18", StringComparison.OrdinalIgnoreCase));
                        if (form == null)
                        {
                            var available = ProjectFormNames(new Masterdata(), project);
                            form = available.Where(name => name.EndsWith(".f18", StringComparison.OrdinalIgnoreCase))
                                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).FirstOrDefault() ?? "F18_001.f18";
                            ImportReportForms(project, new[] { form });
                        }
                    }
                    double scale = (double)page.Properties.PAGE_SCALE;
                    EplanApiToolkit.EmbedPanelLegend(project, page, panel, form, new PointD(right + 8 * scale, top - 5 * scale));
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
                    reports.Add(page.Name + "|page|" + block.Type + "|" + block.FormName);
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
            try { return ReadReleaseSnapshot(project); }
            finally { project.Close(); }
        }
    }
}
