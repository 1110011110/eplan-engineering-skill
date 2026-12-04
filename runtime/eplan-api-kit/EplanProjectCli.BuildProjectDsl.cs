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
                    "Usage: build-project-dsl BLUEPRINT.json WORKING.elk REPORT.json [--resolved-parts FILE.json] [--macro-dir DIR] [--no-backup].");

            var options = ParseOptions(arguments, 4, new[] { "--resolved-parts", "--macro-dir", "--no-backup" });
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
                            var previousBuilder = activeBuilder;
                            activeBuilder = transactions;
                            try
                            {
                                transactions.Begin();
                                buildResult = EplanSchematicDsl.BuildProjectFromBlueprintFile(
                                    project,
                                    blueprintPath,
                                    new EplanSchematicDsl.ProjectBlueprintBuildOptions
                                    {
                                        ResolvedPartsPath = resolvedParts,
                                        MacroDirectory = macroDir,
                                        BaseDirectory = Path.GetDirectoryName(blueprintPath)
                                    });
                                transactions.Commit(true);
                            }
                            finally
                            {
                                activeBuilder = previousBuilder;
                                transactions.Dispose();
                            }
                            phase = "generate-connections";
                            new Generate().Connections(project, true);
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
    }
}
