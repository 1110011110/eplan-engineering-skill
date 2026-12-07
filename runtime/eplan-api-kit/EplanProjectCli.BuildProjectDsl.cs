using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;
using Eplan.EplApi.System;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        static partial void BuildProjectDslHook(string platformBin, string variantBin, string[] arguments,
            ref int exitCode, ref bool handled)
        {
            handled = true;
            exitCode = BuildProjectDsl(platformBin, variantBin, arguments);
        }

        private static int BuildProjectDsl(string platformBin, string variantBin, string[] arguments)
        {
            if (arguments.Length < 4)
                throw new ArgumentException(
                    "Usage: build-project-dsl BLUEPRINT.json WORKING.elk REPORT.json [--resolved-parts FILE.json] [--macro-dir DIR] [--no-backup] [--allow-procedural-fallback] [--run-reports] [--throw-on-unpaired].");

            bool allowProceduralFallback = false;
            bool runReports = false;
            bool throwOnUnpaired = false;
            var filteredArgs = new List<string>(arguments.Length);
            for (int i = 0; i < arguments.Length; i++)
            {
                if (i >= 4 && String.Equals(arguments[i], "--allow-procedural-fallback", StringComparison.Ordinal))
                {
                    if (allowProceduralFallback)
                        throw new ArgumentException("Unknown or duplicate option: --allow-procedural-fallback");
                    allowProceduralFallback = true;
                    continue;
                }
                if (i >= 4 && String.Equals(arguments[i], "--run-reports", StringComparison.Ordinal))
                {
                    if (runReports)
                        throw new ArgumentException("Unknown or duplicate option: --run-reports");
                    runReports = true;
                    continue;
                }
                if (i >= 4 && String.Equals(arguments[i], "--throw-on-unpaired", StringComparison.Ordinal))
                {
                    if (throwOnUnpaired)
                        throw new ArgumentException("Unknown or duplicate option: --throw-on-unpaired");
                    throwOnUnpaired = true;
                    continue;
                }
                filteredArgs.Add(arguments[i]);
            }
            var options = ParseOptions(filteredArgs.ToArray(), 4, new[] { "--resolved-parts", "--macro-dir", "--no-backup" });
            string blueprintPath = Path.GetFullPath(arguments[1]);
            string input = Path.GetFullPath(arguments[2]);
            string report = Path.GetFullPath(arguments[3]);
            string resolvedParts = Option(options, "--resolved-parts");
            if (resolvedParts != null) resolvedParts = Path.GetFullPath(resolvedParts);
            string macroDir = Option(options, "--macro-dir");
            if (macroDir != null) macroDir = Path.GetFullPath(macroDir);
            bool noBackup = options.ContainsKey("--no-backup");

            string database = Path.ChangeExtension(input, ".edb");
            if (!String.Equals(Path.GetExtension(report), ".json", StringComparison.OrdinalIgnoreCase) ||
                new[] { "eplan-working-copy.json", "seed-report.json" }.Contains(Path.GetFileName(report), StringComparer.OrdinalIgnoreCase) ||
                String.Equals(report, blueprintPath, StringComparison.OrdinalIgnoreCase) ||
                (resolvedParts != null && String.Equals(report, resolvedParts, StringComparison.OrdinalIgnoreCase)) ||
                report.Equals(database, StringComparison.OrdinalIgnoreCase) ||
                report.StartsWith(database + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Supply a separate .json report path outside the project database.");
            EnsureOutputOutsideDatabase(report);

            string version = null, projectName = null, backupPath = null, phase = "authorization";
            var transactions = new BuilderTransactions();
            bool reopenedReadOnly = false;
            object counts = null;
            EplanSchematicDsl.BlueprintValidationResult validation = null;
            EplanSchematicDsl.ProjectBlueprintBuildResult buildResult = null;
            var diagnostics = new List<object>();

            try
            {
                if (!String.Equals(Path.GetExtension(input), ".elk", StringComparison.OrdinalIgnoreCase) || !File.Exists(input))
                    throw new FileNotFoundException("A readable EPLAN .elk working copy is required.", input);
                if (!Directory.Exists(database))
                    throw new DirectoryNotFoundException("The companion EPLAN .edb project directory is missing.");
                AuthorizeWorkingCopy(input, new JavaScriptSerializer());
                if (!String.Equals(Path.GetExtension(blueprintPath), ".json", StringComparison.OrdinalIgnoreCase) || !File.Exists(blueprintPath))
                    throw new FileNotFoundException("A readable blueprint .json file is required.", blueprintPath);
                if (resolvedParts != null && !File.Exists(resolvedParts))
                    throw new FileNotFoundException("The supplied --resolved-parts file was not found.", resolvedParts);
                if (macroDir != null && !Directory.Exists(macroDir))
                    throw new DirectoryNotFoundException("The supplied --macro-dir directory was not found: " + macroDir);

                phase = "validate-blueprint";
                string jsonText = File.ReadAllText(blueprintPath, Encoding.UTF8);
                validation = EplanSchematicDsl.ValidateBlueprintJson(jsonText);
                if (validation.Warnings != null)
                {
                    foreach (string warning in validation.Warnings)
                        diagnostics.Add(new { severity = "warning", message = warning });
                }
                if (!validation.Valid)
                {
                    foreach (string err in validation.Errors)
                        diagnostics.Add(new { severity = "error", message = err });
                    WriteProjectReport(report, "build-project-dsl", version, null, false, new
                    {
                        passed = false, phase, committed = false, partialCommit = false,
                        backup = backupPath, reopenedReadOnly, validation, diagnostics
                    });
                    return 2;
                }

                phase = "initialize";
                var application = new EplApplication { EplanBinFolder = variantBin, QuietMode = EplApplication.QuietModes.ShowNoDialogs };
                application.Init("Basic", false, false);
                try
                {
                    version = application.Version.ToString();
                    using (var locking = new LockingStep())
                    {
                        var manager = new ProjectManager();

                        if (!noBackup)
                        {
                            phase = "backup";
                            var preCheck = OpenWritableProject(manager, input);
                            preCheck.Close();
                            string directory = Path.GetDirectoryName(input);
                            string name = Path.GetFileNameWithoutExtension(input) + "-before-" +
                                DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" +
                                Guid.NewGuid().ToString("N");
                            backupPath = Path.Combine(directory, name + ".zw1");
                            new Backup().Project(input, "Before DSL blueprint build", directory, name, Backup.Type.MakeBackup, false);
                            if (!File.Exists(backupPath) || new FileInfo(backupPath).Length == 0)
                                throw new IOException("EPLAN did not produce the pre-build backup archive.");
                        }

                        phase = "open";
                        AuthorizeWorkingCopy(input, new JavaScriptSerializer());
                        var project = OpenWritableProject(manager, input);
                        try
                        {
                            phase = "build";
                            var preExistingPages = SnapshotProjectPageNames(project);
                            var buildOptions = new EplanSchematicDsl.ProjectBlueprintBuildOptions
                            {
                                ResolvedPartsPath = resolvedParts,
                                MacroDirectory = macroDir,
                                BaseDirectory = Path.GetDirectoryName(blueprintPath),
                                RunStandardReports = runReports,
                                ThrowOnUnpairedInterruptions = throwOnUnpaired,
                                AllowProceduralFallback = allowProceduralFallback,
                                DeferReportsToPostCommit = true
                            };
                            bool buildSucceeded = false;
                            var previousBuilder = activeBuilder;
                            activeBuilder = transactions;
                            try
                            {
                                transactions.Begin();
                                buildResult = EplanSchematicDsl.BuildProjectFromBlueprintFile(
                                    project,
                                    blueprintPath,
                                    buildOptions);
                                transactions.Commit(true);
                                buildSucceeded = true;
                            }
                            finally
                            {
                                activeBuilder = previousBuilder;
                                transactions.Dispose();
                                if (!buildSucceeded)
                                {
                                    try
                                    {
                                        int rolledBack = RollbackCreatedPages(project, preExistingPages);
                                        if (rolledBack > 0)
                                        {
                                            diagnostics.Add(new
                                            {
                                                severity = "info",
                                                message = "Rolled back " + rolledBack.ToString(CultureInfo.InvariantCulture) +
                                                    " newly created page(s) after build failure."
                                            });
                                        }
                                    }
                                    catch (Eplan.EplApi.Base.BaseException cleanupEx)
                                    {
                                        diagnostics.Add(new { severity = "warning", message = "Page rollback warning: " + cleanupEx.Message });
                                    }
                                    catch (InvalidOperationException cleanupEx)
                                    {
                                        diagnostics.Add(new { severity = "warning", message = "Page rollback warning: " + cleanupEx.Message });
                                    }
                                }
                            }
                            phase = "generate-connections";
                            new Generate().Connections(project, true);
                            RestoreCableCoreColorsAfterGenerate(project);
                            phase = "reports";
                            EplanSchematicDsl.ExecuteDeferredStandardReports(project, blueprintPath, buildOptions, buildResult);
                            phase = "close";
                        }
                        finally { CloseBuilderProject(project); }

                        phase = "readback";
                        var reopened = manager.OpenProject(input, ProjectManager.OpenMode.ReadOnly, false);
                        if (reopened == null || !reopened.IsValid)
                            throw new InvalidOperationException("EPLAN could not reopen the saved working copy.");
                        try
                        {
                            if (!reopened.IsReadOnly)
                                throw new InvalidOperationException("The readback project was not opened read-only.");
                            reopenedReadOnly = true;
                            projectName = reopened.ProjectName;
                            counts = BuilderReadback(reopened);
                        }
                        finally { CloseBuilderProject(reopened); }
                    }
                }
                finally { application.Exit(); }
            }
            catch (Exception exception)
            {
                diagnostics.Add(new { severity = "error", message = exception.Message });
                WriteProjectReport(report, "build-project-dsl", version, projectName, reopenedReadOnly, new
                {
                    passed = false, phase, committed = transactions.Committed,
                    partialCommit = transactions.PartialCommit, backup = backupPath,
                    reopenedReadOnly, validation, build = buildResult, diagnostics
                });
                return 2;
            }

            bool passed = buildResult != null && buildResult.Passed;
            WriteProjectReport(report, "build-project-dsl", version, projectName, reopenedReadOnly, new
            {
                passed, phase = "complete", committed = transactions.Committed,
                partialCommit = transactions.PartialCommit, backup = backupPath,
                reopenedReadOnly, counts, validation, build = buildResult, diagnostics
            });
            Console.WriteLine(report);
            return passed ? 0 : 2;
        }

        internal static HashSet<string> SnapshotProjectPageNames(Project project)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (project == null || !project.IsValid || project.Pages == null)
                return names;
            foreach (Page p in project.Pages)
            {
                if (p != null && p.IsValid && !String.IsNullOrWhiteSpace(p.Name))
                    names.Add(p.Name);
            }
            return names;
        }

        internal static int RollbackCreatedPages(Project project, HashSet<string> preExistingPages)
        {
            if (project == null || !project.IsValid || project.Pages == null || preExistingPages == null)
                return 0;
            Page[] leakedPages = project.Pages
                .Where(p => p != null && p.IsValid && !preExistingPages.Contains(p.Name ?? ""))
                .ToArray();
            if (leakedPages.Length == 0)
                return 0;
            int removed = 0;
            using (var cleanupTx = new TransactionManager().CreateTransaction())
            {
                for (int i = 0; i < leakedPages.Length; i++)
                {
                    Page page = leakedPages[i];
                    if (page != null && page.IsValid)
                    {
                        page.Remove();
                        removed++;
                    }
                }
                cleanupTx.Commit();
            }
            return removed;
        }
    }
}
