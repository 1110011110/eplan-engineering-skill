
"""Exercise builder preflight and layout code with a C# compiler and no EPLAN host."""

import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import unittest
import xml.etree.ElementTree as ET

from scripts import normalize_2d_macro


KIT = Path(__file__).resolve().parents[1] / "runtime" / "eplan-api-kit"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "csc.exe"
CATEGORIES = ("breaker", "psu", "plc", "switch", "servo", "vfd", "relay", "terminal")


def source(name):
    return (KIT / (name + ".cs")).read_text(encoding="utf-8-sig")


def members(name, *methods):
    code = source(name)
    extracted = []
    for method in methods:
        header = re.search(r"^        (?:public|private|internal) static [^\n]*\b" + method + r"\(", code, re.M)
        if header is None:
            raise AssertionError("Missing production method " + method)
        end = code.index("\n        }", header.end()) + len("\n        }")
        extracted.append(code[header.start():end])
    return "\n\n".join(extracted)


STUBS = """
namespace Eplan.EplApi.Base {
    public struct PointD {
        public PointD(double x, double y) : this() { X = x; Y = y; }
        public double X { get; set; }
        public double Y { get; set; }
    }
}
namespace Eplan.EplApi.DataModel {
    public class Project {
        public string ProjectName = "stub";
        public bool IsValid = true, IsReadOnly = true;
        public Page[] Pages = new Page[0];
        public void Close() {}
    }
    public class Page {
        public bool IsValid = true;
        public Function[] Functions = new Function[0];
        public object[] AllPlacements = new object[0];
    }
    public class Function { public bool IsValid = true, IsPlaced = true; }
    public class Connection {
        public bool IsValid = true, IsTemplate;
        public string RepresentationType;
        public EObjects.Cable CableDefinitionLine;
    }
    public class DMObjectsFinder {
        public DMObjectsFinder(Project p) {}
        public Connection[] GetConnections(object filter) { return new Connection[0]; }
    }
    public class ProjectManager {
        public enum OpenMode { ReadOnly }
        public Project OpenProject(string file, OpenMode mode, bool flag) { throw new Exception("Unexpected native open"); }
    }
    public class LockingStep : IDisposable { public void Dispose() {} }
    public class Transaction : IDisposable {
        public void Commit() {}
        public void Dispose() {}
    }
    public class TransactionManager {
        public Transaction CreateTransaction() { return new Transaction(); }
    }
}
namespace Eplan.EplApi.DataModel.EObjects {
    public class Terminal : Function {}
    public class Cable : Function { public bool IsMainFunction; public string Name; }
}
namespace Eplan.EplApi.HEServices {
    public class Generate { public void Connections(Project project, bool all) {} }
}
namespace Eplan.EplApi.System {
    public class EplApplication {
        public enum QuietModes { ShowNoDialogs }
        public string EplanBinFolder;
        public QuietModes QuietMode;
        public Version Version;
        public void Init(string product, bool first, bool second) {
            throw new InvalidOperationException("Offline host sentinel");
        }
        public void Exit() {}
    }
}
namespace EplanEngineering.Runtime {
    public static class EplanApiToolkit {
        public sealed class DxfEntity {
            public string Type { get; set; }
            public PointD[] Points { get; set; }
            public double Radius { get; set; }
            public double LineWidth { get; set; }
            public int ColorId { get; set; }
            public string Text { get; set; }
            public double TextHeight { get; set; }
        }
    }
    public static class EplanSchematicDsl {
        public const string PendingArticleText = "待核";
    }
    public static partial class EplanProjectCli {
        private static Project OpenWritableProject(ProjectManager manager, string file) { throw new Exception("Unexpected native open"); }
        private static bool IsPhysicalMainFunction(Function function) { return true; }
        private static string Id(Function function) { return ""; }
        private static string Symbol(Function function) { return ""; }
        private static string Read(Func<object> value) { return Convert.ToString(value()); }

        public static int Main(string[] args) {
            try {
                if (args[0] == "run-builder")
                    return RunBuilder(AppDomain.CurrentDomain.BaseDirectory, "", args);
                var serializer = new JavaScriptSerializer();
                object result;
                switch (args[0]) {
                    case "options":
                        result = ParseOptions(args, 1, new[] { "--style", "--category" });
                        break;
                    case "macro":
                        result = MacroEntities(ReadMacroGeometry(args[1], args.Length > 2 ? args[2] : null,
                            args.Length > 3 ? args[3] : null));
                        break;
                    case "clean":
                        result = CleanGeneratedMacro(args[1]);
                        break;
                    case "rows":
                        result = EplanStandardGenerators.Rows(args[1], args[2], args[3], args[4]);
                        break;
                    case "feeds":
                        result = EplanStandardGenerators.Feeds(serializer.Deserialize<Dictionary<string, object>>(args[1]));
                        break;
                    case "pending":
                        result = EplanStandardGenerators.Pending(serializer.Deserialize<Dictionary<string, object>>(args[1]),
                            serializer.Deserialize<Dictionary<string, object>>(args[2]));
                        break;
                    default:
                        throw new ArgumentException("Unknown test command");
                }
                Console.WriteLine(serializer.Serialize(result));
                return 0;
            } catch (Exception error) {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }
    }
    public static partial class EplanStandardGenerators {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        internal static int[][] Rows(string types, string widths, string available, string gap) {
            return FitPanelRows(types.Split(','), widths.Split(',').Select(x => Double.Parse(x, Invariant)).ToArray(),
                Double.Parse(available, Invariant), Double.Parse(gap, Invariant));
        }
        internal static int Feeds(IDictionary<string, object> topology) { return ReadPowerInputFeeds(topology).Length; }
        internal static bool Pending(IDictionary<string, object> row, IDictionary<string, object> device) {
            return IsPendingArticle(row, device);
        }
    }
}
"""


class EntrypointTests(unittest.TestCase):
    def test_cli_exposes_commands_and_native_readback_order(self):
        launcher = source("EplanApiLauncher")
        cli = source("EplanProjectCli")
        builder = source("EplanProjectCli.RunBuilder")
        self.assertIn("run-builder BUILDER.cs WORKING.elk REPORT.json [--args VALUE]", launcher)
        self.assertIn('if (command == "run-builder")', cli)
        self.assertIn('new[] { "--style", "--category", "--representation" }', cli)
        self.assertRegex(cli, r'ReadMacroGeometry\(specification,.*\n\s*Option\(options, "--representation"\)\)')
        self.assertLess(builder.index("CheckBuilderInput(source, input)"), builder.index("CompileBuilder(platformBin, source)"))
        self.assertLess(builder.index("if (compilation.Errors.HasErrors)"), builder.index("application.Init"))
        self.assertLess(builder.index("OpenWritableProject(manager, input)"), builder.index("entryPoint.Invoke"))
        self.assertLess(builder.index("transaction.Commit()"), builder.index("Generate().Connections"))
        self.assertLess(builder.index("project.Close()"), builder.index("ProjectManager.OpenMode.ReadOnly"))
        self.assertIn("reopened.IsReadOnly", builder)
        self.assertIn("AuthorizeWorkingCopy(input", builder)

    def test_pending_and_spare_have_distinct_native_roles(self):
        power = source("EplanStandardGenerators.Auto")
        self.assertIn('Name(row, "role") != "terminal"', power)
        self.assertIn('fitted["description"] = "备用"', power)
        self.assertIn("MarkPendingAutoDevice(drawing, anchor.Key, row)", power)
        self.assertIn("PendingArticleIds(drawing, placements)", source("EplanStandardGenerators.AutoCircuit"))


@unittest.skipUnless(CSC.is_file(), "Requires the Windows .NET Framework C# compiler, no EPLAN")
class OfflineCompilerTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.folder = Path(tmp.name)
        cls.exe = cls.folder / "OfflineEngine.exe"
        geometry = source("EplanProjectCli.Geometry")
        macro_types = geometry[geometry.index("        private sealed class MacroPort"):
                               geometry.index("        private static void CheckMacroPaths")]
        cli = "\n".join([
            members("EplanProjectCli.Commands", "ParseOptions", "WriteProjectReport", "AuthorizeWorkingCopy", "MarkerValue"),
            members("EplanProjectCli", "EnsureOutputOutsideDatabase", "WriteJson", "PublishFile"),
            macro_types,
            members("EplanProjectCli.Geometry", "GeometryNumber", "ReadMacroGeometry", "MacroOption", "MacroCount",
                    "ValidateMacroLabel", "MacroEntities", "AddMacroDetails", "AddMacroPortGrid", "AddMacroOutline",
                    "AddMacroLabel", "CleanGeneratedMacro"),
        ])
        layout = "\n".join([
            members("EplanStandardGenerators.AutoPanel", "FitPanelRows"),
            members("EplanStandardGenerators.Auto", "ReadPowerInputFeeds", "IsPendingArticle"),
            members("EplanStandardGenerators", "First", "Name", "Has", "Describe", "Boolean", "Required",
                    "Object", "Values", "Table"),
        ])
        harness = """
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
""" + STUBS + """
namespace EplanEngineering.Runtime {
    public static partial class EplanProjectCli {
""" + cli + """
    }
    public static partial class EplanStandardGenerators {
""" + layout + """
    }
}
"""
        harness_file = cls.folder / "Harness.cs"
        harness_file.write_text(harness, encoding="utf-8")
        command = [str(CSC), "/nologo", "/codepage:65001", "/langversion:5", "/warnaserror+",
                   "/reference:System.Web.Extensions.dll", "/out:" + str(cls.exe), str(harness_file),
                   str(KIT / "EplanProjectCli.RunBuilder.cs")]
        result = subprocess.run(command, capture_output=True, text=True, errors="replace", timeout=30)
        if result.returncode:
            raise AssertionError(result.stdout + result.stderr)

    def invoke(self, *args, expected=0):
        result = subprocess.run([str(self.exe), *map(str, args)], capture_output=True, text=True,
                                errors="replace", timeout=30)
        self.assertEqual(result.returncode, expected, result.stdout + result.stderr)
        return result

    def test_option_parser_rejects_ambiguity(self):
        output = self.invoke("options", "--style", "detailed", "--category", "relay").stdout
        self.assertEqual(json.loads(output), {"--style": "detailed", "--category": "relay"})
        self.invoke("options", "--style", "box", "--style", "detailed", expected=1)
        self.invoke("options", "--category", expected=1)
        self.invoke("options", "--unknown", "detailed", expected=1)

    def test_compiler_reports_errors_before_host_and_checks_entrypoint(self):
        with tempfile.TemporaryDirectory(dir=self.folder) as directory:
            folder = Path(directory)
            working = folder / "work.elk"
            original = folder / "seed.zw1"
            builder = folder / "Builder.cs"
            report = folder / "report.json"
            marker = folder / "eplan-working-copy.json"
            working.write_text("working fixture", encoding="utf-8")
            original.touch()
            working.with_suffix(".edb").mkdir()
            builder.write_text("public class Builder {\ninvalid syntax;\n}\n", encoding="utf-8")
            args = ("run-builder", builder, working, report)

            def run():
                self.invoke(*args, "--args", "--opaque value", expected=2)
                result = json.loads(report.read_text(encoding="utf-8"))["result"]
                self.assertFalse(result["committed"])
                self.assertFalse(result["reopenedReadOnly"])
                self.assertEqual(working.read_text(encoding="utf-8"), "working fixture")
                return result

            self.assertEqual(run()["phase"], "authorization")
            marker.write_text(json.dumps({"schemaVersion": 1, "approvedWorkingCopy": True,
                                          "project": "work.elk", "source": "work.elk"}), encoding="utf-8")
            self.assertEqual(run()["phase"], "authorization")
            marker.write_text(json.dumps({"schemaVersion": 1, "approvedWorkingCopy": True,
                                          "project": "work.elk", "source": "seed.zw1"}), encoding="utf-8")
            result = run()
            self.assertEqual(result["phase"], "compile")
            self.assertTrue(any(error["file"] == "Builder.cs" and error["severity"] == "error" and error["line"] == 2
                                and error["column"] > 0 and error["code"].startswith("CS")
                                for error in result["diagnostics"]), result)
            builder.write_text("public static class Builder { public static void Build() {} }", encoding="utf-8")
            self.assertEqual(run()["phase"], "entrypoint")
            builder.write_text("""
using Eplan.EplApi.DataModel;
using EplanEngineering.Runtime;
public static class Builder {
    public static void Build(Project project, string args) {
        var text = EplanSchematicDsl.PendingArticleText;
        throw new System.Exception(text + args);
    }
}
""", encoding="utf-8")
            result = run()
            self.assertEqual(result["phase"], "initialize")
            self.assertEqual(result["diagnostics"][0]["message"], "Offline host sentinel")
            self.invoke(*args, "--unknown", "value", expected=1)
            self.invoke("run-builder", builder, working, marker, expected=1)
            self.invoke("run-builder", builder, working, working.with_suffix(".edb") / "report.json", expected=1)

    def test_pending_flags_feed_rows_and_wrap(self):
        for row, device, expected in (
            ({"pendingArticle": True}, {}, True),
            ({"status": "pending"}, {}, True),
            ({}, {"status": "pending"}, True),
            ({"status": "pending"}, {"partNumber": "PART-1"}, False),
            ({}, {}, False),
        ):
            with self.subTest(row=row, device=device):
                output = self.invoke("pending", json.dumps(row), json.dumps(device)).stdout
                self.assertEqual(json.loads(output), expected)
        self.assertEqual(json.loads(self.invoke("rows", ",XT,XT,", "25,20,20,40", "65", "4").stdout),
                         [[0], [1, 2], [3]])
        self.invoke("rows", "XT,,XT", "15,15,15", "60", "4", expected=1)
        self.invoke("rows", "", "90", "65", "4", expected=1)

        def endpoint(name, pin):
            return {"id": name, "pin": pin}

        feed = {"source": endpoint("source", "L"), "breakerInput": endpoint("breaker", "1"),
                "breakerOutput": endpoint("breaker", "2"), "supplyInput": endpoint("supply", "L")}
        output = self.invoke("feeds", json.dumps({"inputFeeds": [feed]})).stdout
        self.assertEqual(json.loads(output), 1)
        feed["breakerOutput"] = endpoint("breaker", "1")
        self.invoke("feeds", json.dumps({"inputFeeds": [feed]}), expected=1)

    def test_macro_category_vectors_stay_inside_measured_mm(self):
        spec = self.folder / "shape.json"
        spec.write_text(json.dumps({"widthMm": 42.5, "heightMm": 91, "label": "DEVICE",
                                    "poles": 2, "portCount": 8}), encoding="utf-8")
        box = json.loads(self.invoke("macro", spec).stdout)
        self.assertEqual(len(box), 5)
        self.assertGreater(len(json.loads(self.invoke("macro", spec, "detailed").stdout)), len(box))
        for category in CATEGORIES:
            with self.subTest(category=category):
                detailed = json.loads(self.invoke("macro", spec, "detailed", category).stdout)
                self.assertGreater(len(detailed), len(box))
                for entity in detailed:
                    self.assertLessEqual(entity["LineWidth"], 0.5)
                    radius = entity["Radius"]
                    for point in entity["Points"]:
                        self.assertLessEqual(radius, point["X"])
                        self.assertLessEqual(radius, point["Y"])
                        self.assertLessEqual(point["X"] + radius, 42.5)
                        self.assertLessEqual(point["Y"] + radius, 91)
                self.assertEqual(json.loads(self.invoke("macro", spec, "box", category).stdout), box)
        self.invoke("macro", spec, "other", "plc", expected=1)
        self.invoke("macro", spec, "detailed", "other", expected=1)

    def test_cleaned_rt6_graphics_pass_normalizer(self):
        macro = self.folder / "graphics.ema"
        macro.write_text("""<EplanPxfRoot Type="WindowMacro" SourceProject="old.elk">
<MacroVariant MacroFuncType="6"><O4><P11/><O31 A531="0/0" A532="42/0" A414="L"/>
<O30 A501="1/4" A511="DEVICE"/><O32 A555="5/5" A556="1/0"/></O4></MacroVariant>
</EplanPxfRoot>""", encoding="utf-8")
        self.assertEqual(json.loads(self.invoke("clean", macro).stdout), 3)
        result = normalize_2d_macro.check(ET.parse(macro), macro.parent)
        self.assertTrue(result["passed"], result)


if __name__ == "__main__":
    unittest.main()
