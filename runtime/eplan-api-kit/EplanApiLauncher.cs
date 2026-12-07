using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

internal static class EplanApiLauncher
{
    private const string DefaultWorkerType = "EplanEngineering.Runtime.EplanProjectCli";

    [STAThread]
    public static int Main(string[] arguments)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        if (arguments.Length == 0 || arguments[0] == "--help" || arguments[0] == "-h")
        {
            Console.WriteLine("EplanApiLauncher [--platform-bin PATH] [--variant-bin PATH] [--version VERSION] [--worker DLL] [--worker-type TYPE] COMMAND ...");
            Console.WriteLine("Commands: inspect PROJECT.elk OUT.json");
            Console.WriteLine("          export-pdf PROJECT.elk OUT.pdf [--scheme NAME] [--pages PAGE,...]");
            Console.WriteLine("          probe-panel PROJECT.elk OUT.json | verify-panel-form PROJECT.elk OUT.json");
            Console.WriteLine("          probe-geometry SEED.elk OUT.json [--page FULL-PAGE] [--library LIBRARY --symbol SYMBOL [--variant N]]");
            Console.WriteLine("          audit PROJECT.elk OUT.json [--delivery-mode design-review|full-release] [--plan SPEC.json] [--expected-frame NAME]");
            Console.WriteLine("          verify-all PROJECT.elk OUT-DIR [--tasks inspect,audit,probe-panel,export-pdf] [--scheme NAME] [--delivery-mode design-review|full-release] [--plan SPEC.json] [--expected-frame NAME]");
            Console.WriteLine("          create-seed SOURCE.elk|SOURCE.zw1|SOURCE.zw9 OUT-DIR [--keep-pages PAGE,... | --empty-pages]");
            Console.WriteLine("          create-seed [auto] OUT-DIR --from-eplan-base");
            Console.WriteLine("            Seed options: [--forms NAME-OR-PATH.fNN,...] [--frame FILE.fn1] [--apply-frame]");
            Console.WriteLine("                          [--project-name NAME] [--author NAME] [--editor NAME] [--company NAME] [--project-description TEXT]");
            Console.WriteLine("          generate-pages WORKING.elk SPEC.json OUT.json [--pages PAGE,...] [--cabinet ID,...] [--no-backup] [--macro-cache CACHE.json] [--catalog PARTS.json] [--macro-dir DIR]");
            Console.WriteLine("          sync-articles WORKING.elk OUT.json [--spec SPEC.json] [--catalog PARTS.json] [--macro-dir DIR]");
            Console.WriteLine("          build-reports WORKING.elk OUT-DIR [--forms FILE.fNN,...] [--plan SPEC.json] [--export-pdf] [--scheme NAME] [--backup-zw1] [--base-zw9] [--verify-restore] [--verify-base] [--allow-incomplete]");
            Console.WriteLine("          render-dxf WORKING.elk PAGE FILE.dxf OUT.json [--scale 1:10] [--offset X,Y] [--create-page] [--no-backup]");
            Console.WriteLine("          create-2d-macro SEED.elk MACRO-SPEC.json OUT.ema OUT.json [--style box|detailed] [--category CATEGORY] [--representation panel|schematic]");
            Console.WriteLine("          run-builder BUILDER.cs WORKING.elk REPORT.json [--args VALUE]");
            Console.WriteLine("            Run trusted C# with one public static void Build(Project project, string args).");
            Console.WriteLine("            Call EplanProjectCli.HydrateProjectArticles from Build before article placement.");
            Console.WriteLine("          build-project-dsl BLUEPRINT.json WORKING.elk REPORT.json [--resolved-parts FILE.json] [--macro-dir DIR] [--no-backup] [--allow-procedural-fallback] [--run-reports] [--throw-on-unpaired]");
            Console.WriteLine("            Build a full native project from a schemaVersion=1 JSON blueprint without custom C#.");
            Console.WriteLine("Custom workers expose public static int Run(string platformBin, string variantBin, string[] arguments).");
            return 0;
        }

        try
        {
            var options = new Dictionary<string, string>(StringComparer.Ordinal);
            int firstCommand = 0;
            while (firstCommand < arguments.Length && arguments[firstCommand].StartsWith("--", StringComparison.Ordinal))
            {
                string option = arguments[firstCommand++];
                if (!new[] { "--platform-bin", "--variant-bin", "--version", "--worker", "--worker-type" }.Contains(option) ||
                    firstCommand == arguments.Length || arguments[firstCommand].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException("Unknown launcher option or missing value: " + option);
                if (options.ContainsKey(option))
                    throw new ArgumentException("Duplicate launcher option: " + option);
                options.Add(option, arguments[firstCommand++]);
            }
            if (firstCommand == arguments.Length)
                throw new ArgumentException("Supply a command. Use --help for usage.");

            string platform = Option(options, "--platform-bin", "EPLAN_PLATFORM_BIN");
            string variant = Option(options, "--variant-bin", "EPLAN_VARIANT_BIN");
            string version = Option(options, "--version", "EPLAN_VERSION");
            if (String.IsNullOrWhiteSpace(platform) && String.IsNullOrWhiteSpace(variant) &&
                String.IsNullOrWhiteSpace(version) && String.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EPLAN_INSTALL_ROOT")))
            {
                string localPaths = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "eplan-runtime.paths");
                if (File.Exists(localPaths))
                {
                    string[] paths = File.ReadAllLines(localPaths);
                    if (paths.Length != 3 || paths.Any(String.IsNullOrWhiteSpace))
                        throw new InvalidOperationException("The runtime path file is invalid. Run setup again or specify installation paths.");
                    version = paths[0];
                    platform = paths[1];
                    variant = paths[2];
                }
            }
            ResolveInstallation(ref platform, ref variant, version);

            string worker = Option(options, "--worker", "EPLAN_API_WORKER");
            if (String.IsNullOrWhiteSpace(worker))
                worker = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "EplanApiRuntime.dll");
            worker = Path.GetFullPath(worker);
            string type = Option(options, "--worker-type", "EPLAN_API_WORKER_TYPE") ?? DefaultWorkerType;
            return RunWorker(platform, variant, worker, type, arguments.Skip(firstCommand).ToArray());
        }
        catch (TargetInvocationException ex)
        {
            Console.Error.WriteLine(ex.InnerException ?? ex);
            return 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static string Option(Dictionary<string, string> options, string flag, string variable)
    {
        string value;
        return options.TryGetValue(flag, out value) ? value : Environment.GetEnvironmentVariable(variable);
    }

    private static readonly string[] VariantProductFolders = new[] { "Electric P8", "CPM" };

    private static List<string> CollectInstallRoots()
    {
        var roots = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Action<string> addRoot = delegate(string candidate)
        {
            if (String.IsNullOrWhiteSpace(candidate)) return;
            try
            {
                string full = Path.GetFullPath(candidate.Trim());
                if (seen.Add(full) && Directory.Exists(full))
                    roots.Add(full);
            }
            catch (ArgumentException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (NotSupportedException) { }
        };

        string envRoot = Environment.GetEnvironmentVariable("EPLAN_INSTALL_ROOT");
        if (!String.IsNullOrWhiteSpace(envRoot))
        {
            addRoot(envRoot);
            return roots;
        }

        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!String.IsNullOrWhiteSpace(programFiles))
            addRoot(Path.Combine(programFiles, "EPLAN"));

        try
        {
            DriveInfo[] drives = DriveInfo.GetDrives();
            for (int i = 0; i < drives.Length; i++)
            {
                DriveInfo drive = drives[i];
                if (drive == null || drive.DriveType != DriveType.Fixed)
                    continue;
                bool ready;
                try { ready = drive.IsReady; }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                if (!ready) continue;
                string driveRoot = drive.RootDirectory.FullName;
                addRoot(Path.Combine(Path.Combine(driveRoot, "Program Files"), "EPLAN"));
                addRoot(Path.Combine(driveRoot, "EPLAN"));
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return roots;
    }

    private static string ResolveVariantBin(string installRoot, string buildName)
    {
        for (int i = 0; i < VariantProductFolders.Length; i++)
        {
            string candidate = Path.Combine(installRoot, VariantProductFolders[i], buildName, "Bin");
            if (Directory.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static void ResolveInstallation(ref string platform, ref string variant, string version)
    {
        if (!String.IsNullOrWhiteSpace(platform))
            platform = Path.GetFullPath(platform);
        if (!String.IsNullOrWhiteSpace(variant))
            variant = Path.GetFullPath(variant);
        if (String.IsNullOrWhiteSpace(platform) != String.IsNullOrWhiteSpace(variant))
        {
            DirectoryInfo supplied = new DirectoryInfo(platform ?? variant);
            if (supplied.Parent == null || supplied.Parent.Parent == null || supplied.Parent.Parent.Parent == null)
                throw new InvalidOperationException("Supply both bin paths for an unconventional installation layout.");
            string installRoot = supplied.Parent.Parent.Parent.FullName;
            string buildName = supplied.Parent.Name;
            if (platform == null)
            {
                platform = Path.Combine(installRoot, "Platform", buildName, "Bin");
            }
            else
            {
                variant = ResolveVariantBin(installRoot, buildName) ??
                    Path.Combine(installRoot, "Electric P8", buildName, "Bin");
            }
        }
        if (String.IsNullOrWhiteSpace(platform))
        {
            List<string> roots = CollectInstallRoots();
            Version bestVersion = null;
            int bestProductRank = Int32.MaxValue;
            string bestPlatform = null;
            string bestVariant = null;

            for (int r = 0; r < roots.Count; r++)
            {
                string root = roots[r];
                string platformRoot = Path.Combine(root, "Platform");
                if (!Directory.Exists(platformRoot))
                    continue;
                string[] dirs;
                try { dirs = Directory.GetDirectories(platformRoot); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }

                for (int d = 0; d < dirs.Length; d++)
                {
                    string directory = dirs[d];
                    Version candidate;
                    string name = Path.GetFileName(directory);
                    if (!Version.TryParse(name, out candidate) || candidate.Major < 2025 || candidate.Major > 2027)
                        continue;
                    if (!String.IsNullOrWhiteSpace(version) && version != "auto" &&
                        name != version && !name.StartsWith(version + ".", StringComparison.Ordinal))
                        continue;
                    string platBin = Path.Combine(directory, "Bin");
                    if (!File.Exists(Path.Combine(platBin, "Eplan.EplApi.Starteru.dll")))
                        continue;
                    for (int p = 0; p < VariantProductFolders.Length; p++)
                    {
                        string varBin = Path.Combine(root, VariantProductFolders[p], name, "Bin");
                        if (!Directory.Exists(varBin))
                            continue;
                        bool better = bestVersion == null ||
                            candidate > bestVersion ||
                            (candidate == bestVersion && p < bestProductRank);
                        if (better)
                        {
                            bestVersion = candidate;
                            bestProductRank = p;
                            bestPlatform = platBin;
                            bestVariant = varBin;
                        }
                        break;
                    }
                }
            }

            if (bestVersion != null)
            {
                platform = bestPlatform;
                variant = bestVariant;
            }
        }
        if (String.IsNullOrWhiteSpace(platform) || String.IsNullOrWhiteSpace(variant) || !Directory.Exists(variant) ||
            !File.Exists(Path.Combine(platform, "Eplan.EplApi.Starteru.dll")))
            throw new InvalidOperationException("An EPLAN 2025–2027 Platform/(Electric P8 or CPM) installation pair was not found. Pass --platform-bin and --variant-bin.");
        var platformVersion = new DirectoryInfo(platform).Parent.Name;
        var variantVersion = new DirectoryInfo(variant).Parent.Name;
        Version platformBuild;
        Version variantBuild;
        if (Version.TryParse(platformVersion, out platformBuild) && Version.TryParse(variantVersion, out variantBuild) &&
            platformBuild != variantBuild)
            throw new InvalidOperationException("Platform and Electric P8/CPM bin paths must belong to the same EPLAN build.");
    }

    private static int RunWorker(string platformBin, string variantBin, string worker, string typeName, string[] arguments)
    {
        if (!File.Exists(worker))
            throw new FileNotFoundException("Worker DLL was not found. Run setup first.", worker);
        // Resolve the starter for the chosen installation before loading worker dependencies.
        var starter = Assembly.LoadFrom(Path.Combine(platformBin, "Eplan.EplApi.Starteru.dll"));
        Type resolverType = starter.GetType("Eplan.EplApi.Starter.AssemblyResolver", true);
        object resolver = Activator.CreateInstance(resolverType);
        resolverType.GetMethod("SetBinPaths", new[] { typeof(string), typeof(string) })
            .Invoke(resolver, new object[] { platformBin, variantBin });
        resolverType.GetMethod("PinToEplan", Type.EmptyTypes).Invoke(resolver, null);

        Type workerType = Assembly.LoadFrom(worker).GetType(typeName, true);
        MethodInfo method = workerType.GetMethod("Run", BindingFlags.Public | BindingFlags.Static,
            null, new[] { typeof(string), typeof(string), typeof(string[]) }, null);
        if (method == null || method.ReturnType != typeof(int))
            throw new InvalidOperationException("Worker entry point must be public static int Run(string, string, string[]).");
        return (int)method.Invoke(null, new object[] { platformBin, variantBin, arguments });
    }
}
