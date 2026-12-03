"""Exercise the IEC helpers and schematic macro layout without starting EPLAN."""

import json
from pathlib import Path
import subprocess
import tempfile
import unittest
import xml.etree.ElementTree as ET

from test_r05_dsl_engine import CSC, STUBS, members, source


class IecDslTests(unittest.TestCase):
    def test_native_symbols_and_pin_designations(self):
        cases = {
            "AddMotor3Phase": ('"M3_1"', ("U", "V", "W", "PE")),
            "AddSolenoidValve": ('"Y1"', ("1", "2")),
            "AddCoil": ('"K"', ("A1", "A2")),
            "AddContactNO": ('"S"', ("13", "14")),
            "AddContactNC": ('"O"', ("21", "22")),
            "AddPushButton": ('normallyClosed ? "SOD" : "SSD"', ("13", "14")),
            "AddEmergencyStop": ('"SONOT2"', ("11", "12")),
            "AddPilotLamp": ('"H"', ("X1", "X2")),
            "AddSensor3Wire": ('normallyClosed ? "SOLR" : "SSLR"', ("1", "4", "3")),
        }
        for name, (symbol, pins) in cases.items():
            with self.subTest(name=name):
                body = members("EplanSchematicDsl", name)
                self.assertIn("public static Function " + name + "(Page page, string fullTag, PointD origin", body)
                self.assertIn('PlaceDevice(page, fullTag, "IEC_symbol", ' + symbol, body)
                self.assertIn(", ".join(json.dumps(pin) for pin in pins), body)
                self.assertNotIn("AddDeviceBox", body)
                if name.startswith("AddContact"):
                    self.assertIn("main: false", body)
        sensor = members("EplanSchematicDsl", "AddSensor3Wire")
        self.assertIn('output == SensorOutput.Pnp ? "PNP" : "NPN"', sensor)
        self.assertIn('magnetic ? "Magnetic sensor"', sensor)
        warning = members("EplanSchematicDsl", "AddWarningBox")
        self.assertIn("public static G.Rectangle AddWarningBox(Page page, PointD bottomLeft, PointD topRight,", warning)
        for token in ("string text", "new G.Rectangle()", "new G.Line()", "AddZoneLabel(page, line"):
            self.assertIn(token, warning)

    def test_native_macro_and_network_use_the_same_representation(self):
        create = members("EplanProjectCli.Geometry", "Create2dMacro")
        self.assertIn("WindowMacro.Enums.RepresentationType.MultiLine", create)
        self.assertIn("WindowMacro.Enums.RepresentationType.ArticlePlacement", create)
        self.assertIn("switchPortAnchors = geometry.SwitchPortAnchors", create)
        self.assertIn("reopened.Objects.OfType<BoxedDevice>()", create)
        network = members("EplanStandardGenerators.AutoNetwork", "AutoNetwork")
        self.assertIn("ReadSwitchAnchors(spec)", network)
        self.assertIn("NativeNetworkCable(drawing", network)
        hide = members("EplanStandardGenerators.AutoNetwork", "HideRepeatedNetworkBusCaptions")
        for caption in ("20308", "20338", "其它总线系统", "Other bus systems"):
            self.assertIn(caption, hide)


@unittest.skipUnless(CSC.is_file(), "Requires the Windows .NET Framework C# 5 compiler")
class OfflineSchematicTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.folder = Path(tmp.name)
        cls.exe = cls.folder / "SchematicTests.exe"
        geometry = source("EplanProjectCli.Geometry")
        types = geometry[geometry.index("        private sealed class MacroPort"):
                         geometry.index("        private static void CheckMacroPaths")]
        production = "\n".join([
            types,
            members("EplanProjectCli.Commands", "MarkerValue"),
            members("EplanProjectCli.Geometry", "GeometryNumber", "ReadMacroGeometry", "MacroOption", "MacroCount",
                    "ValidateMacroLabel", "MacroEntities", "AddMacroDetails", "AddMacroPortGrid",
                    "AddMacroOutline", "AddMacroLabel", "CleanGeneratedMacro"),
            members("EplanStandardGenerators.Auto", "FitBreakerInfeedRows"),
            members("EplanStandardGenerators.AutoNetwork", "ReadSwitchAnchors"),
            members("EplanStandardGenerators", "Has", "Describe", "Name", "First", "Required", "Values",
                    "Number", "Table"),
        ])
        auto = source("EplanStandardGenerators.Auto")
        area = auto[auto.index("        private sealed class PowerArea"):
                    auto.index("        private sealed class PowerPin")]
        dxf_stub = STUBS[STUBS.index("namespace EplanEngineering.Runtime {"):
                         STUBS.index("    public static class EplanSchematicDsl")]
        point_stub = STUBS[:STUBS.index("namespace Eplan.EplApi.DataModel")]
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
""" + point_stub + dxf_stub + """
    public static class OfflineSchematic {
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static bool Near(double a, double b) { return Math.Abs(a - b) < .000001; }
""" + area + production + """
        public static int Main(string[] args) {
            try {
                var json = new JavaScriptSerializer();
                object result;
                if (args[0] == "macro") {
                    var macro = ReadMacroGeometry(args[1], null, null, args.Length == 3 ? args[2] : null);
                    var anchors = macro.SwitchPortAnchors;
                    var normalized = ReadSwitchAnchors(json.Deserialize<Dictionary<string, object>>(
                        json.Serialize(new { switchPortAnchors = anchors })));
                    result = new { rt = macro.Schematic ? 1 : 6, anchors = anchors,
                        normalized = normalized, entities = MacroEntities(macro) };
                } else if (args[0] == "clean") {
                    result = CleanGeneratedMacro(args[1], Int32.Parse(args[2], Invariant));
                } else {
                    var points = json.Deserialize<PointD[]>(args[1]);
                    var area = new PowerArea { Grid = 4, Top = 180, Bottom = 12, Left = 12, Right = 270,
                        Frame = "Test frame" };
                    result = FitBreakerInfeedRows(points, area);
                }
                Console.WriteLine(json.Serialize(result));
                return 0;
            } catch (Exception error) {
                Console.Error.WriteLine(error.Message);
                return 1;
            }
        }
    }
}
"""
        cs = cls.folder / "SchematicTests.cs"
        cs.write_text(harness, encoding="utf-8")
        compilation = subprocess.run(
            [str(CSC), "/nologo", "/codepage:65001", "/langversion:5", "/warnaserror+",
             "/reference:System.Web.Extensions.dll", "/out:" + str(cls.exe), str(cs)],
            capture_output=True, text=True, encoding="utf-8", errors="replace", check=False,
        )
        if compilation.returncode:
            raise AssertionError(compilation.stdout + compilation.stderr)

    def run_harness(self, *args, error=None):
        result = subprocess.run([str(self.exe), *map(str, args)], capture_output=True, check=False)
        if error is not None:
            self.assertEqual(result.returncode, 1, result.stdout)
            self.assertIn(error, result.stderr.decode(errors="replace"))
            return None
        self.assertEqual(result.returncode, 0, result.stderr.decode(errors="replace"))
        return json.loads(result.stdout)

    def write_spec(self, **overrides):
        spec = {"widthMm": 44.5, "heightMm": 92, "label": "INDUSTRIAL DEVICE", "category": "switch",
                "portCount": 8}
        spec.update(overrides)
        path = self.folder / "macro.json"
        path.write_text(json.dumps(spec), encoding="utf-8")
        return path

    def test_schematic_geometry_and_consumable_edge_anchors(self):
        for category, count, x80 in (("switch", 8, True), ("plc", 1, False), ("switch", 3, False),
                                     ("switch", 24, True)):
            with self.subTest(category=category, count=count, x80=x80):
                path = self.write_spec(category=category, portCount=count, includeX80=x80)
                result = self.run_harness("macro", path, "schematic")
                self.assertEqual(result["rt"], 1)
                entities, anchors = result["entities"], result["anchors"]
                self.assertEqual(len(anchors), count)
                self.assertEqual(sum(anchor["side"] == "left" for anchor in anchors), (count + 1) // 2)
                self.assertEqual(sum(entity["Type"] == "CIRCLE" for entity in entities), 3)
                labels = {entity["Text"] for entity in entities if entity["Type"] == "TEXT"}
                self.assertEqual({"X80", "PE", "M", "L+"}.issubset(labels), x80)
                self.assertIn("INDUSTRIAL DEVICE", labels)
                for entity in entities:
                    self.assertEqual(entity["LineWidth"], .18)
                    for point in entity["Points"]:
                        for axis, limit in (("X", 44.5), ("Y", 92)):
                            self.assertGreaterEqual(point[axis] - entity["Radius"], -1e-9)
                            self.assertLessEqual(point[axis] + entity["Radius"], limit + 1e-9)
                for i, (anchor, normalized) in enumerate(zip(anchors, result["normalized"]), 1):
                    self.assertEqual(anchor["port"], f"P{i}")
                    self.assertIn(f"P{i}", labels)
                    self.assertEqual(anchor["x"], 0 if anchor["side"] == "left" else 44.5)
                    self.assertGreater(anchor["y"], 21 if x80 else 0)
                    self.assertLess(anchor["y"], 92 * .72)
                    self.assertTrue(anchor["evidence"])
                    self.assertAlmostEqual(normalized["dx"], anchor["x"], places=9)
                    self.assertAlmostEqual(normalized["dy"], anchor["y"], places=9)
                    self.assertTrue(normalized["local"])
                    self.assertTrue(any(
                        entity["Type"] == "LINE"
                        and a["X"] == b["X"] == anchor["x"]
                        and min(a["Y"], b["Y"]) < anchor["y"] < max(a["Y"], b["Y"])
                        and abs(a["Y"] - b["Y"]) < 12.01
                        for entity in entities if len(entity["Points"]) == 2
                        for a, b in [entity["Points"]]
                    ))

    def test_default_rt6_and_invalid_schematic_input(self):
        result = self.run_harness("macro", self.write_spec())
        self.assertEqual(result["rt"], 6)
        self.assertEqual(result["anchors"], [])
        path = self.write_spec(representation="schematic")
        self.assertEqual(self.run_harness("macro", path)["rt"], 1)
        self.assertEqual(self.run_harness("macro", path, "panel")["rt"], 6)
        self.run_harness("macro", path, "unknown", error="panel or schematic")
        self.run_harness("macro", self.write_spec(category="breaker"), "schematic", error="switch and PLC")
        self.run_harness("macro", self.write_spec(heightMm=15), "schematic", error="insufficient room")
        self.run_harness("macro", self.write_spec(includeX80="true"), "schematic", error="must be a boolean")

    def test_rt1_xml_cleans_metadata_and_retains_native_host(self):
        path = self.folder / "schematic.ema"
        path.write_text(
            '<EplanPxfRoot Type="WindowMacro" SourceProject="old.elk"><MacroVariant MacroFuncType="1">'
            '<ESymLib/><O14/><O4><P11/><O31 A414="L"/><O26/></O4></MacroVariant></EplanPxfRoot>',
            encoding="utf-8",
        )
        self.assertEqual(self.run_harness("clean", path, 1), 1)
        root = ET.parse(path).getroot()
        self.assertEqual(root.get("SourceProject"), "")
        self.assertIsNotNone(root.find(".//ESymLib"))
        self.assertIsNotNone(root.find(".//O26"))
        self.assertIsNone(root.find(".//O14"))
        self.assertEqual(root.find(".//O31").get("A414"), "0")
        self.run_harness("clean", path, 6, error="declare RT=6")

    def test_three_pole_clearance_preserves_pin_columns_and_fits_at_top(self):
        for xs, y, expected_y in (
            ([120, 124, 128], 136, [136, 144, 152]),
            ([120, 144, 168], 136, [136, 136, 136]),
            ([128, 120, 124], 176, [172, 156, 164]),
            ([120, 124, 152], 136, [136, 144, 136]),
        ):
            with self.subTest(xs=xs, y=y):
                points = self.run_harness("spacing", json.dumps([{"X": x, "Y": y} for x in xs]))
                self.assertEqual([point["X"] for point in points], xs)
                self.assertEqual([point["Y"] for point in points], expected_y)
                for i, a in enumerate(points):
                    for b in points[:i]:
                        self.assertTrue(abs(a["X"] - b["X"]) >= 24 or abs(a["Y"] - b["Y"]) >= 8)


if __name__ == "__main__":
    unittest.main()
