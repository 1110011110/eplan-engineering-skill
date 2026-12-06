
using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Microsoft.CSharp;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.HEServices;
using Eplan.EplApi.System;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        [ThreadStatic]
        private static BuilderTransactions activeBuilder;

        internal static Transaction ActiveBuilderTransaction
        {
            get { return activeBuilder == null ? null : activeBuilder.Current; }
        }

        private sealed class BuilderTransactions : IDisposable
        {
            internal Transaction Current { get; private set; }
            internal bool Committed { get; private set; }
            internal bool PartialCommit { get; private set; }

            internal void Begin()
            {
                Current = new TransactionManager().CreateTransaction();
            }

            internal void Commit(bool final)
            {
                var transaction = Current;
                transaction.Commit();
                // Disposal and opening the next transaction can both fail after the native commit.
                Committed = true;
                PartialCommit = !final;
                Dispose();
            }

            public void Dispose()
            {
                var transaction = Current;
                Current = null;
                if (transaction != null) transaction.Dispose();
            }
        }

        private static bool RestartBuilderTransaction()
        {
            var builder = activeBuilder;
            if (builder == null || builder.Current == null) return false;
            builder.Commit(false);
            builder.Begin();
            return true;
        }

        static partial void ClearBuilderArticleState(Project project);

        private static void CloseBuilderProject(Project project)
        {
            try { ClearBuilderArticleState(project); }
            finally { project.Close(); }
        }

        private static int RunBuilder(string platformBin, string variantBin, string[] arguments)
        {
            if (arguments.Length != 4 && (arguments.Length != 6 || arguments[4] != "--args"))
                throw new ArgumentException("Usage: run-builder BUILDER.cs WORKING.elk REPORT.json [--args VALUE].");
            string source = Path.GetFullPath(arguments[1]);
            string input = Path.GetFullPath(arguments[2]);
            string report = Path.GetFullPath(arguments[3]);
            if (!String.Equals(Path.GetExtension(report), ".json", StringComparison.OrdinalIgnoreCase) ||
                new[] { "eplan-working-copy.json", "seed-report.json" }.Contains(Path.GetFileName(report), StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("Supply a separate .json report path outside the project database.");
            EnsureOutputOutsideDatabase(report);

            string version = null, projectName = null, phase = "authorization";
            var transactions = new BuilderTransactions();
            bool reopenedReadOnly = false;
            object counts = null;
            var diagnostics = new List<object>();
            try
            {
                CheckBuilderInput(source, input);
                phase = "compile";
                CompilerResults compilation = CompileBuilder(platformBin, source);
                diagnostics.AddRange(compilation.Errors.Cast<CompilerError>().Select(error => (object)new
                {
                    file = Path.GetFileName(error.FileName), line = error.Line, column = error.Column,
                    code = error.ErrorNumber, severity = error.IsWarning ? "warning" : "error", message = error.ErrorText
                }));
                if (compilation.Errors.HasErrors)
                {
                    WriteProjectReport(report, "run-builder", version, null, false, new
                    {
                        passed = false, phase, committed = transactions.Committed,
                        partialCommit = transactions.PartialCommit, reopenedReadOnly, diagnostics
                    });
                    return 2;
                }

                phase = "entrypoint";
                MethodInfo entryPoint = BuilderEntryPoint(compilation.CompiledAssembly);
                phase = "initialize";
                var application = new EplApplication { EplanBinFolder = variantBin, QuietMode = EplApplication.QuietModes.ShowNoDialogs };
                application.Init("Basic", false, false);
                try
                {
                    version = application.Version.ToString();
                    using (var locking = new LockingStep())
                    {
                        var manager = new ProjectManager();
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
                                entryPoint.Invoke(null, new object[] { project, arguments.Length == 6 ? arguments[5] : "" });
                                transactions.Commit(true);
                            }
                            finally
                            {
                                activeBuilder = previousBuilder;
                                transactions.Dispose();
                            }
                            phase = "generate-connections";
                            new Generate().Connections(project, true);
                            RestoreCableCoreColorsAfterGenerate(project);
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
                var invocation = exception as TargetInvocationException;
                var error = invocation == null ? exception : invocation.InnerException ?? exception;
                diagnostics.Add(new { severity = "error", message = error.Message });
                WriteProjectReport(report, "run-builder", version, projectName, reopenedReadOnly, new
                {
                    passed = false, phase, committed = transactions.Committed,
                    partialCommit = transactions.PartialCommit, reopenedReadOnly, diagnostics
                });
                return 2;
            }

            WriteProjectReport(report, "run-builder", version, projectName, reopenedReadOnly, new
            {
                passed = true, phase = "complete", committed = transactions.Committed,
                partialCommit = transactions.PartialCommit, reopenedReadOnly, counts, diagnostics
            });
            Console.WriteLine(report);
            return 0;
        }

        private static void CheckBuilderInput(string source, string input)
        {
            if (!String.Equals(Path.GetExtension(input), ".elk", StringComparison.OrdinalIgnoreCase) || !File.Exists(input))
                throw new FileNotFoundException("A readable EPLAN .elk working copy is required.", input);
            if (!Directory.Exists(Path.ChangeExtension(input, ".edb")))
                throw new DirectoryNotFoundException("The companion EPLAN .edb project directory is missing.");
            AuthorizeWorkingCopy(input, new JavaScriptSerializer());
            if (!String.Equals(Path.GetExtension(source), ".cs", StringComparison.OrdinalIgnoreCase) || !File.Exists(source))
                throw new FileNotFoundException("A readable builder .cs file is required.", source);
        }

        private static CompilerResults CompileBuilder(string platformBin, string source)
        {
            using (var provider = new CSharpCodeProvider())
            using (var temporary = new TempFileCollection())
            {
                var options = new CompilerParameters
                {
                    GenerateInMemory = true, GenerateExecutable = false, IncludeDebugInformation = false,
                    CompilerOptions = "/platform:x64 /optimize+ /langversion:5 /codepage:65001",
                    TempFiles = temporary
                };
                options.ReferencedAssemblies.AddRange(new[] {
                    "System.dll", "System.Core.dll", "System.Web.Extensions.dll", "System.Xml.dll",
                    typeof(EplanProjectCli).Assembly.Location
                });
                options.ReferencedAssemblies.AddRange(Directory.GetFiles(platformBin, "Eplan.EplApi.*u.dll")
                    .Where(file => !Path.GetFileName(file).EndsWith("Netu.dll", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(file => file, StringComparer.OrdinalIgnoreCase).ToArray());
                return provider.CompileAssemblyFromFile(options, source);
            }
        }

        private static MethodInfo BuilderEntryPoint(Assembly assembly)
        {
            var methods = assembly.GetExportedTypes().SelectMany(type =>
                type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Where(method => method.Name == "Build" && method.ReturnType == typeof(void) && !method.ContainsGenericParameters &&
                    method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(new[] { typeof(Project), typeof(string) }))
                .ToArray();
            if (methods.Length != 1)
                throw new InvalidDataException("Expose exactly one public static void Build(Project project, string args) on a public type.");
            return methods[0];
        }

        static partial void RestoreCableCoreColorsAfterGenerate(Project project);

        private static object BuilderReadback(Project project)
        {
            var pages = project.Pages.Where(page => page.IsValid).ToArray();
            var functions = pages.SelectMany(page => page.Functions.Concat(page.AllPlacements.OfType<Function>()))
                .Where(function => function.IsValid && function.IsPlaced)
                .GroupBy(Id, StringComparer.Ordinal).Select(group => group.First()).ToArray();
            var connections = new DMObjectsFinder(project).GetConnections(null)
                .Where(connection => connection.IsValid && !connection.IsTemplate).ToArray();
            return new
            {
                pages = pages.Length,
                devices = functions.Count(function => IsPhysicalMainFunction(function) || function is Terminal || Symbol(function) == "PANP"),
                functions = functions.Length,
                connections = connections.Length,
                cables = functions.OfType<Cable>().Count(function => function.IsMainFunction),
                cableDefinitions = functions.OfType<Cable>().Count(),
                cableConnections = connections.Count(connection => !String.IsNullOrWhiteSpace(
                    Read(() => connection.CableDefinitionLine.Name))),
                circuitConnections = connections.Count(connection => Read(() => connection.RepresentationType) == "Circuit")
            };
        }
    }
}
