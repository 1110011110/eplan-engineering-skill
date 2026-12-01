using System;
using System.IO;
using System.Reflection;
using Eplan.EplApi.Starter;

public static class NativeLauncher
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] == "--help")
            {
                Usage();
                return 0;
            }
            if (args.Length < 2 || args[0] != "merge")
            {
                Usage();
                return 2;
            }
            string plan = Path.GetFullPath(args[1]);
            if (Directory.Exists(plan))
                plan = Path.Combine(plan, "native-plan.xml");
            if (Path.GetFileName(plan) != "native-plan.xml" || !File.Exists(plan))
                throw new FileNotFoundException("Expected an existing native-plan.xml.", plan);
            string platform = Environment.GetEnvironmentVariable("EPLAN_PLATFORM_BIN");
            string variant = Environment.GetEnvironmentVariable("EPLAN_VARIANT_BIN");
            for (int index = 2; index < args.Length; index += 2)
            {
                if (index + 1 >= args.Length)
                    throw new ArgumentException("A path is required for " + args[index]);
                if (args[index] == "--platform-bin")
                    platform = args[index + 1];
                else if (args[index] == "--variant-bin")
                    variant = args[index + 1];
                else
                    throw new ArgumentException("Unexpected argument " + args[index]);
            }
            ReadSetupPaths(ref platform, ref variant);
            ResolveBins(ref platform, ref variant);
            return InvokeWorker(plan, platform, variant);
        }
        catch (Exception error)
        {
            var invocation = error as TargetInvocationException;
            if (invocation != null && invocation.InnerException != null)
                error = invocation.InnerException;
            Console.Error.WriteLine(error.GetType().Name + ": " + error.Message);
            return 1;
        }
    }

    private static void Usage()
    {
        Console.WriteLine("NativeLauncher merge <native-plan.xml> [--platform-bin <directory> --variant-bin <directory>]");
    }

    private static void ReadSetupPaths(ref string platform, ref string variant)
    {
        if (!string.IsNullOrWhiteSpace(platform) && !string.IsNullOrWhiteSpace(variant))
            return;

        string settings = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "eplan-runtime.paths");
        if (!File.Exists(settings))
            return;

        string[] paths = File.ReadAllLines(settings, System.Text.Encoding.UTF8);
        if (paths.Length != 3 || !System.Text.RegularExpressions.Regex.IsMatch(paths[0], @"^2027(?:\.[0-9]+)*$") ||
            !Path.IsPathRooted(paths[1]) || !Path.IsPathRooted(paths[2]))
            throw new InvalidDataException("Run setup for EPLAN 2027, or supply both Platform and Electric P8 Bin paths.");

        // An explicit path can point at a different build. Resolve its partner
        // from that installation instead of mixing assemblies from two builds.
        if (string.IsNullOrWhiteSpace(platform) && string.IsNullOrWhiteSpace(variant))
        {
            platform = paths[1];
            variant = paths[2];
        }
        else if (string.IsNullOrWhiteSpace(platform) && SameDirectory(variant, paths[2]))
            platform = paths[1];
        else if (string.IsNullOrWhiteSpace(variant) && SameDirectory(platform, paths[1]))
            variant = paths[2];
    }

    private static bool SameDirectory(string first, string second)
    {
        string left = Path.GetFullPath(first).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string right = Path.GetFullPath(second).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static void ResolveBins(ref string platform, ref string variant)
    {
        if (string.IsNullOrWhiteSpace(platform) && !string.IsNullOrWhiteSpace(variant))
            platform = SiblingBin(variant, "Platform");
        if (string.IsNullOrWhiteSpace(platform))
        {
            string platforms = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "EPLAN", "Platform");
            if (!Directory.Exists(platforms))
                throw new DirectoryNotFoundException("Set EPLAN_PLATFORM_BIN to the EPLAN 2027 Platform Bin.");
            var candidates = Directory.GetDirectories(platforms, "2027.*");
            if (candidates.Length != 1)
                throw new InvalidOperationException("Select the EPLAN 2027 Platform Bin explicitly.");
            platform = Path.Combine(candidates[0], "Bin");
        }
        platform = Path.GetFullPath(platform);
        if (string.IsNullOrWhiteSpace(variant))
            variant = SiblingBin(platform, "Electric P8");
        if (string.IsNullOrWhiteSpace(variant))
            throw new ArgumentException("Set EPLAN_VARIANT_BIN to the matching Electric P8 Bin.");
        variant = Path.GetFullPath(variant);
        if (!File.Exists(Path.Combine(platform, "Eplan.EplApi.Starteru.dll")) || !Directory.Exists(variant))
            throw new DirectoryNotFoundException("The matching Platform and Electric P8 Bin directories are required.");
    }

    private static string SiblingBin(string bin, string product)
    {
        var build = Directory.GetParent(Path.GetFullPath(bin));
        if (build == null || build.Parent == null || build.Parent.Parent == null)
            return null;
        return Path.Combine(build.Parent.Parent.FullName, product, build.Name, "Bin");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int InvokeWorker(string plan, string platform, string variant)
    {
        var resolver = new AssemblyResolver();
        resolver.SetBinPaths(platform, variant);
        resolver.PinToEplan();
        const string type = "ProductionMergeWorker";
        var assembly = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, type + ".dll"));
        return (int)assembly.GetType(type, true).GetMethod("Run").Invoke(null, new object[] { variant, Path.GetDirectoryName(plan) });
    }
}
