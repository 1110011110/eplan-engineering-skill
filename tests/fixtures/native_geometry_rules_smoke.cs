// Executes the compiled pure geometry predicates without opening an EPLAN project.
using System;
using System.IO;
using System.Reflection;
using System.Text;

internal static class NativeGeometryRulesSmoke
{
    private static Type owner;
    private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

    private static object Record(string name, params object[] fields)
    {
        var type = owner.GetNestedType(name, BindingFlags.NonPublic);
        var value = Activator.CreateInstance(type, true);
        for (int i = 0; i < fields.Length; i += 2)
            type.GetField((string)fields[i]).SetValue(value, fields[i + 1]);
        return value;
    }

    private static object Line(bool horizontal, double axis, double start, double end)
    {
        return Record("FrameRule", "Horizontal", horizontal, "Axis", axis, "Start", start, "End", end);
    }

    private static object Drawing(params object[] lines)
    {
        var input = Array.CreateInstance(owner.GetNestedType("FrameRule", BindingFlags.NonPublic), lines.Length);
        for (int i = 0; i < lines.Length; ++i) input.SetValue(lines[i], i);
        var bounds = Record("Bounds", "Left", 0.0, "Bottom", 0.0, "Right", 100.0, "Top", 80.0);
        return owner.GetMethod("MatchDrawingBounds", PrivateStatic).Invoke(null, new object[] { input, bounds, .25 });
    }

    private static bool Near(string from, string to, double squaredDistance, bool existing)
    {
        return (bool)owner.GetMethod("EligibleNearMiss", PrivateStatic).Invoke(null,
            new object[] { from, to, squaredDistance, 64.0, existing });
    }

    private static void Check(bool valid, string detail)
    {
        if (!valid) throw new InvalidOperationException(detail);
    }

    private static double Edge(object bounds, string name)
    {
        return (double)bounds.GetType().GetField(name).GetValue(bounds);
    }

    private static void CheckNativeConnectionGroups()
    {
        var groups = Record("ConnectedGroups");
        var join = groups.GetType().GetMethod("Join");
        var root = groups.GetType().GetMethod("Root");
        join.Invoke(groups, new object[] { "B", "C" });
        join.Invoke(groups, new object[] { "A", "B" });
        join.Invoke(groups, new object[] { "D", "E" });
        var first = (string)root.Invoke(groups, new object[] { "A" });
        var second = (string)root.Invoke(groups, new object[] { "D" });
        Check(first == (string)root.Invoke(groups, new object[] { "B" }) &&
            first == (string)root.Invoke(groups, new object[] { "C" }),
            "Native A-B and B-C connections must prove end-to-end continuity.");
        Check(first != second && second == (string)root.Invoke(groups, new object[] { "E" }),
            "A separately connected native net must retain its own identity.");
    }

    private static object AuditRule(string name, params object[] values)
    {
        return owner.GetMethod(name, PrivateStatic).Invoke(null, values);
    }

    private static void CheckAuxiliaryAndDrawingStandards()
    {
        foreach (string symbol in new[] { "DCP", "DCPP3", "PLCCP", "NWB1CPPO" })
        {
            Check((bool)AuditRule("IsAuxiliaryMacroPin", symbol, false, 1), "The documented native subfunction may be unused.");
            Check(!(bool)AuditRule("IsAuxiliaryMacroPin", symbol, true, 1) &&
                !(bool)AuditRule("IsAuxiliaryMacroPin", symbol, false, 2),
                "The exemption needs a one-pin auxiliary macro subfunction.");
        }
        Check(!(bool)AuditRule("IsAuxiliaryMacroPin", "M3", false, 1), "Ordinary electrical functions stay auditable.");
        Check(!(bool)AuditRule("IsTerminalSideBridge", "X2_NB", 4, 0) &&
            !(bool)AuditRule("IsTerminalSideBridge", "X2_NB", 4, 1) &&
            (bool)AuditRule("IsTerminalSideBridge", "X2_NB", 4, 2) &&
            (bool)AuditRule("IsTerminalSideBridge", "X2_NB", 4, 3) &&
            !(bool)AuditRule("IsTerminalSideBridge", "X2_PE", 4, 2),
            "The X2_NB longitudinal legs stay required and the side bridge alone may be open.");
        var physicalName = owner.GetMethod("PhysicalDeviceName", PrivateStatic, null,
            new[] { typeof(string), typeof(string), typeof(bool) }, null);
        Check((string)physicalName.Invoke(null, new object[] { "=EQ+c01-24PS1:-V", "", true }) == "=EQ+c01-24PS1" &&
            (string)physicalName.Invoke(null, new object[] { "=EQ+c01-24PS1:CN6:2", "=EQ+b01-50M1", true }) == "=EQ+b01-50M1" &&
            (string)physicalName.Invoke(null, new object[] { "=EQ+c01-20XT1:2", "", false }) == "=EQ+c01-20XT1:2",
            "Use the placed parent when present. Fallback keeps the cabinet and never merges actual terminal positions.");

        Check((int)AuditRule("ParseMainPageNumber", "805.2") == 805 &&
            (int)AuditRule("ParseMainPageNumber", "805A") == -1, "Numbered continuation pages share their parent's section.");
        var bandMethod = owner.GetMethod("DrawingPageBands", PrivateStatic);
        var nativeType = bandMethod.GetParameters()[0].ParameterType;
        var panelBands = (Array)bandMethod.Invoke(null, new[] { Enum.Parse(nativeType, "PanelLayout"), (object)false });
        var reportBands = (Array)bandMethod.Invoke(null, new[] { Enum.Parse(nativeType, "TableOfContents"), (object)false });
        object panelBand = panelBands.GetValue(0), reportBand = reportBands.GetValue(0);
        var contains = panelBand.GetType().GetMethod("Contains");
        Check((bool)contains.Invoke(panelBand, new object[] { 805 }) &&
            !(bool)contains.Invoke(panelBand, new object[] { 200 }) &&
            (bool)contains.Invoke(reportBand, new object[] { 900 }) &&
            !(bool)contains.Invoke(reportBand, new object[] { 899 }), "Panel and generated report pages occupy distinct sections.");
        Check((string)AuditRule("StandardFrameName", "Company.fn1") == "Company",
            "The expected frame can be supplied as its filename.");
        Check((bool)AuditRule("MismatchedLocationPrefix", "=EQ+MCC1-50M1", "+b01-50M1", false) &&
            !(bool)AuditRule("MismatchedLocationPrefix", "=EQ+MCC1-50M1", "+mcc1-50M1", true) &&
            !(bool)AuditRule("MismatchedLocationPrefix", "=EQ+MCC1-50M1", "-50M1", false) &&
            (bool)AuditRule("MismatchedLocationPrefix", "=EQ+MCC1-50M1", "-50M1", true),
            "The published location must agree with native identity. A compact scratch-page tag may omit the prefix.");
        var safetyPotential = owner.GetMethod("SafetyPotential", PrivateStatic, null, new[] { typeof(string) }, null);
        Check((string)safetyPotential.Invoke(null, new object[] { "c01N2" }) == "N" &&
            (string)safetyPotential.Invoke(null, new object[] { "MCC1PE" }) == "PE" &&
            (string)safetyPotential.Invoke(null, new object[] { "0V" }) == "" &&
            (string)safetyPotential.Invoke(null, new object[] { "PEN" }) == "",
            "Recognize N and PE across structure tags while preserving distinct PEN and DC networks.");
        Check((string)AuditRule("RequiredWireColor", "N") == "LBU" &&
            (string)AuditRule("RequiredWireColor", "PE") == "GNYE" &&
            (string)AuditRule("NormalizeWireColor", "YE/GN") == "GNYE",
            "The protective and neutral colors retain their native meanings.");
        Check((string)AuditRule("ReplacedCableCore", "BU", new[] { "13" }) == "13" &&
            (string)AuditRule("ReplacedCableCore", "BU", new[] { "BU" }) == "" &&
            (string)AuditRule("ReplacedCableCore", "BU", new[] { "13", "BU" }) == "" &&
            (string)AuditRule("ReplacedCableCore", "BU", new string[0]) == "",
            "A color-coded cable conductor is not a numeric overwrite without independent saved strand evidence.");
    }

    private static void CheckSnapshotLinks()
    {
        string parent = Path.GetFullPath(Path.GetTempPath());
        string root = Path.Combine(parent, "eplan-geometry-rules-" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "seed.elk");
        string database = Path.Combine(root, "seed.edb");
        string library = Path.Combine(database, "SPECIAL.sdb");
        string link = Path.Combine(database, "SPECIAL.slk");
        var copy = owner.GetMethod("CopyGeometrySnapshot", PrivateStatic);
        Directory.CreateDirectory(library);
        try
        {
            File.WriteAllText(source, "seed.edb\r\n19.0\r\n", Encoding.Unicode);
            File.WriteAllText(link, "SPECIAL.sdb\r\n1.2\r\n", Encoding.Unicode);
            File.WriteAllText(Path.Combine(library, "SymbolBib.eod"), "example");
            File.WriteAllText(Path.Combine(library, "SymbolBib.lck"), "transient");
            string output = Path.Combine(root, "copy");
            string cloned = (string)copy.Invoke(null, new object[] { source, output });
            string copiedDb = Path.ChangeExtension(cloned, ".edb");
            Check(File.ReadAllText(Path.Combine(copiedDb, "SPECIAL.slk"), Encoding.Unicode) ==
                File.ReadAllText(link, Encoding.Unicode), "A snapshot must preserve persistent symbol descriptors.");
            Check(File.Exists(Path.Combine(copiedDb, "SPECIAL.sdb", "SymbolBib.eod")) &&
                !File.Exists(Path.Combine(copiedDb, "SPECIAL.sdb", "SymbolBib.lck")),
                "Persistent symbol data must be copied without transient native table locks.");

            string outside = "..\\SPECIAL.sdb\r\n1.2\r\n";
            File.WriteAllText(link, outside, Encoding.Unicode);
            try
            {
                copy.Invoke(null, new object[] { source, Path.Combine(root, "rejected") });
                throw new InvalidOperationException("A storage link must not redirect outside the isolated snapshot.");
            }
            catch (TargetInvocationException error)
            {
                Check(error.InnerException is InvalidDataException, "Expected redirected-storage validation failure.");
            }
            Check(File.ReadAllText(link, Encoding.Unicode) == outside, "Rejection must preserve the original link bytes.");
        }
        finally
        {
            if (new DirectoryInfo(root).Parent.FullName.TrimEnd(Path.DirectorySeparatorChar) ==
                parent.TrimEnd(Path.DirectorySeparatorChar))
                Directory.Delete(root, true);
        }
    }

    public static int Main(string[] args)
    {
        if (args.Length != 2) throw new ArgumentException("Pass the compiled runtime DLL and platform Bin directory.");
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs item)
        {
            string path = Path.Combine(args[1], new AssemblyName(item.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        owner = Assembly.LoadFrom(args[0]).GetType("EplanEngineering.Runtime.EplanProjectCli", true);

        var inside = new[] { Line(true, 4, 4, 96), Line(true, 12, 4, 96), Line(true, 76, 4, 96),
            Line(false, 4, 14, 76), Line(false, 96, 14, 76) };
        object area = Drawing(inside);
        Check(area != null && Edge(area, "Left") == 4 && Edge(area, "Bottom") == 12 &&
            Edge(area, "Right") == 96 && Edge(area, "Top") == 76, "The title band must be outside the drawing interior.");
        Check(Drawing(Line(true, 0, 0, 100), Line(true, 80, 0, 100),
            Line(false, 0, 0, 80), Line(false, 100, 0, 80)) == null,
            "An outer outline alone does not prove a separate interior.");
        Check(Drawing(Line(true, 12, 4, 96), Line(true, 76, 4, 96),
            Line(false, 4, 14, 76)) == null, "A missing vertical boundary prevents a measurement.");
        Check(Drawing(Line(true, 12, 4, 96), Line(true, 76, 4, 96),
            Line(false, 4, 14, 76), Line(false, 96, 14, 76),
            Line(true, 12, 5, 97), Line(true, 76, 5, 97),
            Line(false, 5, 14, 76), Line(false, 97, 14, 76)) == null,
            "Equal competing interiors must not be resolved by guesswork.");
        Check(!Near("same", "same", 4, false), "A function cannot align its own pins.");
        Check(!Near("one", "two", 0, false), "Coincident points are not near misses.");
        Check(Near("one", "two", 64, false), "The 8 mm maximum is inclusive.");
        Check(!Near("one", "two", 64.01, false), "Points beyond 8 mm must be excluded.");
        Check(Near("one", "two", 1, true) && !Near("one", "two", 64, true),
            "An already selected candidate must be replaced only by a nearer point.");
        CheckNativeConnectionGroups();
        CheckAuxiliaryAndDrawingStandards();
        CheckSnapshotLinks();
        Console.WriteLine("Compiled geometry, connectivity, and snapshot safeguards passed without starting EPLAN.");
        return 0;
    }
}
