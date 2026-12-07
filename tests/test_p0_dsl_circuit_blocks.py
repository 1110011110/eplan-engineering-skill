"""Exercise the DSL layout on a plain CLR and compile the kit against installed API versions."""

import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import unittest

from scripts import preflight_env


KIT = Path(__file__).resolve().parents[1] / "runtime" / "eplan-api-kit"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")
BLOCKS = {
    "AddPower24VComb": "Power24VCombConfig",
    "AddSensor3WireLoop": "Sensor3WireLoopConfig",
    "AddButtonDiLoop": "ButtonDiLoopConfig",
    "AddValveDoLoop": "ValveDoLoopConfig",
    "AddSafetyDualChannelBlock": "SafetyDualChannelConfig",
    "AddMotorStarterColumn": "MotorStarterColumnConfig",
}


GEOMETRY_HARNESS = """
using System;
using Dsl = EplanEngineering.Runtime.EplanSchematicDsl;

public static class LayoutSmoke
{
    static void Check(bool ok, string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    static void Near(double actual, double expected)
    {
        Check(Math.Abs(actual - expected) < 1e-8, actual + " differs from " + expected);
    }

    static void Reject(Action action, bool mustSuggestSplit = false)
    {
        try { action(); }
        catch (ArgumentException e)
        {
            if (mustSuggestSplit) Check(e.Message.ToLowerInvariant().Contains("split"), e.Message);
            return;
        }
        throw new Exception("Invalid layout was accepted.");
    }

    public static void Main()
    {
        double[] centred = Dsl.AutoColumns(0, 160, 3);
        Check(centred.Length == 3, "column count");
        Near(centred[0], 32); Near(centred[1], 80); Near(centred[2], 128);
        double[] exact = Dsl.AutoColumns(-31, 29, 3, 4, 20, 24, 8);
        Near(exact[0], -20); Near(exact[1], 0); Near(exact[2], 20);
        Near(Dsl.AutoColumns(0.99, 10.90, 1, 1, 2, 2, 0)[0], 6);
        double[] fractional = Dsl.AutoColumns(0, 0.6, 3, 0.1, 0.3, 0.3, 0);
        Near(fractional[0], 0); Near(fractional[1], 0.3); Near(fractional[2], 0.6);
        Reject(() => Dsl.AutoColumns(0, 55.9, 3), true);
        Reject(() => Dsl.AutoColumns(1, 2, 1, 4, 20, 48, 0), true);
        Reject(() => Dsl.AutoColumns(0, 100, 0));
        Reject(() => Dsl.AutoColumns(0, 100, 2, 0));
        Reject(() => Dsl.AutoColumns(double.NaN, 100, 1));

        var narrow = Dsl.ShouldRotateLabel90(27.9, 1);
        Check(narrow.Rotate90, "narrow lane"); Near(narrow.OffsetXMm, -2); Near(narrow.OffsetYMm, 0);
        var atThreshold = Dsl.ShouldRotateLabel90(28, 12);
        Check(!atThreshold.Rotate90, "exact label clearance");
        Near(atThreshold.OffsetXMm, 2); Near(atThreshold.OffsetYMm, 2);
        Check(Dsl.ShouldRotateLabel90(40, 20).Rotate90, "long label in a wide lane");
        Check(!Dsl.ShouldRotateLabel90(20, 2, 18).Rotate90, "custom limit");
        Reject(() => Dsl.ShouldRotateLabel90(28, -1));
        Reject(() => Dsl.ShouldRotateLabel90(28, 1, double.PositiveInfinity));

        var fit = Dsl.SelectOptimalPanelScale(600, 400, 260, 180);
        Check(fit.Scale == 6, "width controls the denominator");
        Near(fit.OriginX, 222); Near(fit.OriginY, 340); Near(fit.LegendX, 852); Near(fit.LegendY, 740);
        var tall = Dsl.SelectOptimalPanelScale(100, 1800, 277, 170);
        Check(tall.Scale == 12, "height controls the denominator"); Near(tall.OriginY, 120);
        foreach (int scale in new[] { 1, 2, 4, 5, 6, 8, 10, 12, 15, 20 })
        {
            var boundary = Dsl.SelectOptimalPanelScale(100 * scale, 100 * scale, 144, 110, 14, 20, 5);
            Check(boundary.Scale == scale, "exact fit at 1:" + scale);
            Near(boundary.OriginX, 25 * scale); Near(boundary.OriginY, 5 * scale);
        }
        Reject(() => Dsl.SelectOptimalPanelScale(2000.01, 1, 100, 100, 0, 0, 0), true);
        Reject(() => Dsl.SelectOptimalPanelScale(1, 1, 100, 100), true);
        Reject(() => Dsl.SelectOptimalPanelScale(0, 2, 300, 200));
        Reject(() => Dsl.SelectOptimalPanelScale(1, 1, 300, 200, -1));
    }
}
"""


@unittest.skipUnless(CSC.is_file(), "Requires a .NET Framework C# 5 compiler")
class LayoutGeometryTests(unittest.TestCase):
    def test_compiled_geometry(self):
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            harness = directory / "LayoutSmoke.cs"
            program = directory / "LayoutSmoke.exe"
            harness.write_text(GEOMETRY_HARNESS, encoding="utf-8")
            subprocess.run([str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/target:exe",
                            f"/out:{program}", str(KIT / "EplanSchematicDsl.Layout.cs"), str(harness)],
                           check=True, timeout=60)
            subprocess.run([str(program)], check=True, cwd=directory, timeout=30)

    def test_power_comb_with_recorded_native_placements(self):
        # Keep real block decisions, offsets and junction variants. The fixture supplies
        # only a recording page in place of the licensed native placement services.
        groups = {
            "EplanSchematicDsl.CircuitBlocks.cs": (
                "CircuitBlockResult", "PowerCombLayoutStyle", "PowerCombBranch", "Power24VCombConfig",
                "BlockNames", "BlockDistinct", "BlockPin", "BlockProtectiveMarker", "BlockCorner", "CheckPowerComb",
                "PlacePowerSupplyModuleBox", "SupplyConnection", "PowerPolePins",
                "CheckPowerBreakerPins", "NamePowerBreakerPoles", "PhaseInfeedAnchor",
                "AddPower24VComb", "AddPower24VCombClassic", "DrawCombOutlet", "ShowMotorCableCores",
            ),
            "EplanSchematicDsl.cs": ("RequireArea", "StandardWireColor", "AddCorner", "AddTee"),
        }
        members = []
        for source, names in groups.items():
            code = (KIT / source).read_text(encoding="utf-8-sig")
            for name in names:
                start = re.search(r"^        (?:public|internal|private) (?:enum|sealed class|static [^\n]+?) "
                                  + name + r"\b", code, re.MULTILINE)
                self.assertIsNotNone(start, name)
                if "enum " in start.group(0) and "\n" not in start.group(0) and "}" in code[start.start():code.index("\n", start.start())]:
                    end = code.index("\n", start.start())
                else:
                    end = code.index("\n        }", start.end()) + len("\n        }")
                members.append(code[start.start():end])
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            production = directory / "Comb.cs"
            production.write_text(
                "using System; using System.Collections.Generic; using System.Globalization; using System.Linq; "
                "using System.Text.RegularExpressions;\n"
                "namespace EplanEngineering.Runtime { public static partial class EplanSchematicDsl {\n"
                + "\n".join(members)
                + "\n        private static CircuitBlockResult AddPower24VCombR05(Page p, Power24VCombConfig c) { return AddPower24VCombClassic(p, c); }\n"
                + "}}\n", encoding="utf-8",
            )
            program = directory / "PowerCombSmoke.exe"
            fixture_src = (Path(__file__).parent / "fixtures" / "p0_power_comb_smoke.cs").read_text(encoding="utf-8")
            fixture_copy = directory / "p0_power_comb_smoke_classic.cs"
            fixture_copy.write_text(
                fixture_src.replace(
                    "BottomLeft = new PointD(0, 0), TopRight = new PointD(300, 188),",
                    "LayoutStyle = EplanSchematicDsl.PowerCombLayoutStyle.ClassicMirror,\n                BottomLeft = new PointD(0, 0), TopRight = new PointD(300, 188),",
                ),
                encoding="utf-8",
            )
            subprocess.run([str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001",
                            f"/out:{program}", str(production), str(KIT / "EplanSchematicDsl.Layout.cs"), str(fixture_copy)],
                           check=True, timeout=60)
            subprocess.run([str(program)], check=True, cwd=directory, timeout=30)

    def test_power_comb_r05_industrial_default_optional_dc_breaker_and_vendor_macro(self):
        groups = {
            "EplanSchematicDsl.CircuitBlocks.cs": (
                "CircuitBlockResult", "PowerCombLayoutStyle", "PowerCombBranch", "Power24VCombConfig",
                "BlockNames", "BlockDistinct", "BlockPin", "BlockProtectiveMarker", "BlockCorner", "CheckPowerComb",
                "FormatPowerWireCrossSection", "ResolvePowerMacroFilePath", "CollectPowerSupplyMacroCandidates",
                "CleanPowerMultiLangText", "ReadPowerPinDescription", "ReadPowerPinName",
                "PowerPinAliasMatches", "TryMapPowerPinPools", "MapPowerMacroPins",
                "TryPlacePowerSupplyVendorMacro", "PlacePowerSupplyModuleBox", "SupplyConnection",
                "PowerPolePins", "CheckPowerBreakerPins", "NamePowerBreakerPoles", "PhaseInfeedAnchor",
                "DrawPowerHorizontalWire", "DrawPowerSlashMarker", "DrawPowerFeedElbow",
                "AddPower24VComb", "AddPower24VCombR05", "DrawR05CombOutlet",
                "AddPower24VCombClassic", "DrawCombOutlet",
                "DrawMotorFieldLocationBox", "DrawMotorSpecNoteBox",
            ),
            "EplanSchematicDsl.cs": (
                "IsWideCjkChar", "EstimateTextWidthMm", "WrapTextToWidth", "FitTextHeightMm",
                "RequireArea", "StandardWireColor", "AddCorner", "AddTee",
            ),
        }
        members = []
        for source, names in groups.items():
            code = (KIT / source).read_text(encoding="utf-8-sig")
            for name in names:
                start = re.search(r"^        (?:public|internal|private) (?:enum|sealed class|static [^\n]+?) "
                                  + name + r"\b", code, re.MULTILINE)
                self.assertIsNotNone(start, name)
                if "enum " in start.group(0) and "}" in code[start.start():code.index("\n", start.start())]:
                    end = code.index("\n", start.start())
                else:
                    end = code.index("\n        }", start.end()) + len("\n        }")
                members.append(code[start.start():end])

        harness_cs = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using G = Eplan.EplApi.DataModel.Graphics;
using D = EplanEngineering.Runtime.EplanSchematicDsl;

namespace Eplan.EplApi.Base
{
    public class BaseException : Exception { }
    public static class ISOCode { public enum Language { L___, L_en_US, L_zh_CN } }
    public class MultiLangString
    {
        public string Text;
        public string GetStringToDisplay(ISOCode.Language lang) { return Text ?? ""; }
        public static implicit operator MultiLangString(string s) { return new MultiLangString { Text = s }; }
        public override string ToString() { return Text ?? ""; }
    }
    public static class PathMap { public static string SubstitutePath(string raw) { return raw; } }
    public struct PointD { public readonly double X, Y; public PointD(double x, double y) { X = x; Y = y; } }
}

namespace Eplan.EplApi.DataModel.Graphics
{
    public static class TextBase
    {
        public enum JustificationType { TopLeft, TopCenter, TopRight, BottomLeft, BottomRight, BottomCenter, MiddleRight }
    }
    public struct Pen
    {
        public short ColorId, StyleId, LineEndType;
        public double PatternLength, Width;
        public Pen(short colorId, short styleId, double patternLength, double width, short lineEndType)
        { ColorId = colorId; StyleId = styleId; PatternLength = patternLength; Width = width; LineEndType = lineEndType; }
    }
    public class GraphicalPlacement { public Pen Pen; }
    public class PropertyPlacement
    {
        public AnyPropertyId DisplayedProperty;
        public PointD Location;
        public double Height;
        public double Rotation;
        public TextBase.JustificationType Justification;
        public bool IsVisible = true;
        public void Remove() { IsVisible = false; }
    }
    public class Line : GraphicalPlacement
    {
        public PointD Start, End;
        public void Create(Page page, PointD start, PointD end) { Start = start; End = end; page.Lines.Add(this); }
    }
    public class Rectangle : GraphicalPlacement
    {
        public PointD BottomLeft, TopRight;
        public void Create(Page page) { page.Rectangles.Add(this); }
        public void SetArea(PointD bl, PointD tr) { BottomLeft = bl; TopRight = tr; }
    }
    public class Text : GraphicalPlacement
    {
        public string Content;
        public PointD Location;
        public double Rotation, Height;
        public TextBase.JustificationType Justification;
    }
}

namespace Eplan.EplApi.DataModel.MasterData
{
    public class ArticlePropertyValue
    {
        public string Value;
        public bool IsEmpty { get { return String.IsNullOrWhiteSpace(Value); } }
        public static explicit operator string(ArticlePropertyValue v) { return v == null ? null : v.Value; }
    }
    public class ArticlePropertyBag
    {
        public ArticlePropertyValue ARTICLE_MACRO = new ArticlePropertyValue();
        public ArticlePropertyValue ARTICLE_GROUPSYMBOLMACRO = new ArticlePropertyValue();
    }
    public class Article { public bool IsValid = true; public string PartNr; public readonly ArticlePropertyBag Properties = new ArticlePropertyBag(); }
    public class WindowMacro : IDisposable
    {
        public static class Enums { public enum RepresentationType { MultiLine = 1, Overview = 3 } public enum NumerationMode { None = 0 } }
        public Enums.RepresentationType RepresentationType;
        public void Open(string path, Project project, Enums.RepresentationType rep, int variant, bool readOnly)
        {
            if (String.IsNullOrWhiteSpace(path) || !File.Exists(path)) throw new IOException("missing");
            if (path.IndexOf("MOCK_VARIANT3_PSU.ema", StringComparison.OrdinalIgnoreCase) >= 0 && variant != 3)
                throw new BaseException();
            RepresentationType = Enums.RepresentationType.MultiLine;
        }
        public void Dispose() { }
    }
}

namespace Eplan.EplApi.HEServices
{
    public class Insert
    {
        public enum MoveKind { Absolute = 0 }
        public void WindowMacro(string path, WindowMacro.Enums.RepresentationType rep, int variant,
            Page page, PointD origin, MoveKind moveKind, WindowMacro.Enums.NumerationMode numeration)
        {
            if (path.IndexOf("MOCK_NDR120_PSU.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Simulate EPLAN's WindowMacro side-effect: mutate any pre-existing InterruptionPoint on the page!
                foreach (var existingIp in page.Placed.OfType<InterruptionPoint>())
                {
                    if (existingIp.IsValid && !String.IsNullOrEmpty(existingIp.Name) && !existingIp.Name.StartsWith("=MUTATED+", StringComparison.Ordinal))
                        existingIp.Name = "=MUTATED+c01-" + existingIp.Name;
                }
                // Realistic NDR-style PSU macro: A185="1","2","3" top & "1","2","3","4" bottom;
                // A186="FG","N","L" top & "-V","-V","+V","+V" bottom!
                var box = new BoxedDevice
                {
                    Name = "=MOCK-NDR", Symbol = "VENDOR_NDR_MACRO", Location = origin,
                    BottomLeft = new PointD(origin.X - 18, origin.Y - 22),
                    TopRight = new PointD(origin.X + 18, origin.Y + 22),
                    IsMainFunction = true,
                    Pins = new[]
                    {
                        new PinBase(-8, 22, PinBase.Directions.Up) { Name = "1" },
                        new PinBase(0, 22, PinBase.Directions.Up) { Name = "2" },
                        new PinBase(8, 22, PinBase.Directions.Up) { Name = "3" },
                        new PinBase(-12, -22, PinBase.Directions.Down) { Name = "1" },
                        new PinBase(-4, -22, PinBase.Directions.Down) { Name = "2" },
                        new PinBase(4, -22, PinBase.Directions.Down) { Name = "3" },
                        new PinBase(12, -22, PinBase.Directions.Down) { Name = "4" }
                    }
                };
                box.Properties.FUNC_CONNECTIONDESCRIPTION[1] = "??_??@FG;";
                box.Properties.FUNC_CONNECTIONDESCRIPTION[2] = "??_??@N;";
                box.Properties.FUNC_CONNECTIONDESCRIPTION[3] = "??_??@L;";
                box.Properties.FUNC_CONNECTIONDESCRIPTION[4] = "??_??@-V;";
                box.Properties.FUNC_CONNECTIONDESCRIPTION[5] = "??_??@-V;";
                box.Properties.FUNC_CONNECTIONDESCRIPTION[6] = "??_??@+V;";
                box.Properties.FUNC_CONNECTIONDESCRIPTION[7] = "??_??@+V;";
                page.Placed.Add(box);
            }
            else if (path.IndexOf("MOCK_VALID_PSU.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var box = new BoxedDevice
                {
                    Name = "=MOCK-PS1", Symbol = "VENDOR_PSU_MACRO", Location = origin,
                    BottomLeft = new PointD(origin.X - 24, origin.Y - 12),
                    TopRight = new PointD(origin.X + 24, origin.Y + 12),
                    IsMainFunction = true,
                    Pins = new[]
                    {
                        new PinBase(-16, 12, PinBase.Directions.Up) { Name = "L" },
                        new PinBase(0, 12, PinBase.Directions.Up) { Name = "N" },
                        new PinBase(16, 12, PinBase.Directions.Up) { Name = "PE" },
                        new PinBase(-12, -12, PinBase.Directions.Down) { Name = "V-" },
                        new PinBase(12, -12, PinBase.Directions.Down) { Name = "V+" }
                    }
                };
                page.Placed.Add(box);
            }
            else if (path.IndexOf("MOCK_VARIANT3_PSU.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (variant != 3) throw new BaseException();
                page.Placed.Add(new BoxedDevice
                {
                    Name = "=MOCK-V3", Symbol = "VENDOR_V3_PSU", Location = origin,
                    BottomLeft = new PointD(origin.X - 24, origin.Y - 12),
                    TopRight = new PointD(origin.X + 24, origin.Y + 12),
                    IsMainFunction = true,
                    Pins = new[]
                    {
                        new PinBase(-16, 12, PinBase.Directions.Up) { Name = "L" },
                        new PinBase(0, 12, PinBase.Directions.Up) { Name = "N" },
                        new PinBase(16, 12, PinBase.Directions.Up) { Name = "PE" },
                        new PinBase(-12, -12, PinBase.Directions.Down) { Name = "M" },
                        new PinBase(12, -12, PinBase.Directions.Down) { Name = "L+" }
                    }
                });
            }
            else if (path.IndexOf("MOCK_SITOP_NUMERIC_PSU.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // 4 unlabeled numeric DC pins (1,2,3,4): must NOT fall back to MeanWell 1/2=-V, 3/4=+V!
                page.Placed.Add(new BoxedDevice
                {
                    Name = "=MOCK-SITOP-NUM", Symbol = "VENDOR_SITOP_NUM", Location = origin,
                    BottomLeft = new PointD(origin.X - 24, origin.Y - 12),
                    TopRight = new PointD(origin.X + 24, origin.Y + 12),
                    IsMainFunction = true,
                    Pins = new[]
                    {
                        new PinBase(-16, 12, PinBase.Directions.Up) { Name = "L" },
                        new PinBase(0, 12, PinBase.Directions.Up) { Name = "N" },
                        new PinBase(16, 12, PinBase.Directions.Up) { Name = "PE" },
                        new PinBase(-12, -12, PinBase.Directions.Down) { Name = "1" },
                        new PinBase(-4, -12, PinBase.Directions.Down) { Name = "2" },
                        new PinBase(4, -12, PinBase.Directions.Down) { Name = "3" },
                        new PinBase(12, -12, PinBase.Directions.Down) { Name = "4" }
                    }
                });
            }
            else if (path.IndexOf("MOCK_AC_BOTTOM_PSU.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Inverted AC-bottom / DC-top tall SITOP-style PSU macro (52 mm height).
                page.Placed.Add(new BoxedDevice
                {
                    Name = "=MOCK-INV", Symbol = "VENDOR_AC_BOTTOM_PSU", Location = origin,
                    BottomLeft = new PointD(origin.X - 24, origin.Y - 26),
                    TopRight = new PointD(origin.X + 24, origin.Y + 26),
                    IsMainFunction = true,
                    Pins = new[]
                    {
                        new PinBase(-12, 26, PinBase.Directions.Up) { Name = "L+" },
                        new PinBase(12, 26, PinBase.Directions.Up) { Name = "M" },
                        new PinBase(-16, -26, PinBase.Directions.Down) { Name = "L" },
                        new PinBase(0, -26, PinBase.Directions.Down) { Name = "N" },
                        new PinBase(16, -26, PinBase.Directions.Down) { Name = "PE" }
                    }
                });
            }
            else if (path.IndexOf("MOCK_3P_PSU.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // 3-phase PSU where L2 must stay distinct from N.
                page.Placed.Add(new BoxedDevice
                {
                    Name = "=MOCK-3P", Symbol = "VENDOR_3P_PSU", Location = origin,
                    BottomLeft = new PointD(origin.X - 28, origin.Y - 12),
                    TopRight = new PointD(origin.X + 28, origin.Y + 12),
                    IsMainFunction = true,
                    Pins = new[]
                    {
                        new PinBase(-20, 12, PinBase.Directions.Up) { Name = "L1" },
                        new PinBase(-8, 12, PinBase.Directions.Up) { Name = "L2" },
                        new PinBase(4, 12, PinBase.Directions.Up) { Name = "L3" },
                        new PinBase(16, 12, PinBase.Directions.Up) { Name = "PE" },
                        new PinBase(-12, -12, PinBase.Directions.Down) { Name = "-" },
                        new PinBase(12, -12, PinBase.Directions.Down) { Name = "+" }
                    }
                });
            }
            else if (path.IndexOf("MOCK_BAD_PSU.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                page.Placed.Add(new BoxedDevice
                {
                    Name = "=MOCK-BAD", Symbol = "VENDOR_BAD_PSU", Location = origin,
                    BottomLeft = new PointD(origin.X - 12, origin.Y - 8),
                    TopRight = new PointD(origin.X + 12, origin.Y + 8),
                    Pins = new[] { new PinBase(0, 8, PinBase.Directions.Up) { Name = "X" } }
                });
            }
        }
    }
}

namespace Eplan.EplApi.DataModel
{
    public class CannotAddArticleException : Exception { }
    public class PagePropertyList { }
    public static class DocumentTypeManager { public enum DocumentType { Circuit } }
    public struct AnyPropertyId { public int AsInt; public short Index; }
    public class PinBase
    {
        public enum Directions { Up, Down, Left, Right }
        public string Name;
        public PointD Location;
        public Directions Direction;
        public PinBase(double x, double y, Directions d) { Location = new PointD(x, y); Direction = d; }
    }
    public class FunctionPropertyValue
    {
        public string Text;
        public bool IsEmpty { get { return String.IsNullOrWhiteSpace(Text); } }
        public MultiLangString ToMultiLangString() { return new MultiLangString { Text = Text }; }
        public static implicit operator FunctionPropertyValue(string s) { return new FunctionPropertyValue { Text = s }; }
        public static explicit operator string(FunctionPropertyValue v) { return v == null ? null : v.Text; }
        public override string ToString() { return Text ?? ""; }
    }
    public class FunctionConnectionMap
    {
        private readonly Dictionary<int, FunctionPropertyValue> map = new Dictionary<int, FunctionPropertyValue>();
        public FunctionPropertyValue this[int index]
        {
            get { FunctionPropertyValue v; return map.TryGetValue(index, out v) ? v : new FunctionPropertyValue(); }
            set { map[index] = value; }
        }
    }
    public class FunctionPropertyBag
    {
        public MultiLangString FUNC_TEXT;
        public readonly FunctionConnectionMap FUNC_CONNECTIONDESIGNATION = new FunctionConnectionMap();
        public readonly FunctionConnectionMap FUNC_CONNECTIONDESCRIPTION = new FunctionConnectionMap();
        public readonly Dictionary<int, string> FUNC_ARTICLE_PARTNR = new Dictionary<int, string>();
        public readonly Dictionary<int, string> FUNC_ARTICLE_VARIANT = new Dictionary<int, string>();
        public readonly Dictionary<int, int> FUNC_ARTICLE_COUNT = new Dictionary<int, int>();
    }
    public class ArticleReference { public string PartNr; }
    public class SymbolReference
    {
        private static int nextId;
        public readonly int ObjectIdentifier = ++nextId;
        public bool IsValid = true;
        public string Name, VisibleName, Symbol, Color, Description;
        public int Variant;
        public PointD Location;
        public readonly List<G.PropertyPlacement> PropertyPlacements = new List<G.PropertyPlacement>();
        public bool LocalPlacements;
        public void SwitchLocalPropertyPlacements(bool local) { LocalPlacements = local; }
        public void Remove() { IsValid = false; }
    }
    public class Group : SymbolReference { public void DeepUnGroup() { } }
    public class Function : SymbolReference
    {
        public PinBase[] Pins = new PinBase[0];
        public bool IsMainFunction;
        public readonly List<ArticleReference> ArticleReferences = new List<ArticleReference>();
        public readonly FunctionPropertyBag Properties = new FunctionPropertyBag();
        public PointD? CaptionAnchor;
        public void AddArticleReference(string part, string variant, int count) { ArticleReferences.Add(new ArticleReference { PartNr = part }); }
        public void RemoveArticleReference(ArticleReference ar) { ArticleReferences.Remove(ar); }
        public virtual PointD[] GetBoundingBox() { return new[] { Location, Location }; }
    }
    public class LocationBox : Function
    {
        public PointD BottomLeft, TopRight;
        public readonly G.GraphicalPlacement BorderGraphics = new G.GraphicalPlacement();
        public G.GraphicalPlacement GetGraphics() { return BorderGraphics; }
    }
    public class Page
    {
        public bool IsValid = true;
        public Project Project = new Project();
        public readonly List<SymbolReference> Placed = new List<SymbolReference>();
        public IEnumerable<SymbolReference> AllFirstLevelPlacements { get { return Placed.Where(p => p.IsValid); } }
        public IEnumerable<Function> Functions { get { return Placed.OfType<Function>().Where(f => f.IsValid); } }
        public readonly List<G.Line> Lines = new List<G.Line>();
        public readonly List<G.Rectangle> Rectangles = new List<G.Rectangle>();
        public readonly List<G.Text> Labels = new List<G.Text>();
        public readonly List<LocationBox> LocationBoxes = new List<LocationBox>();
        public readonly List<Tuple<PointD, PointD, short>> DashedRects = new List<Tuple<PointD, PointD, short>>();
        public T Place<T>(T item, string symbol, string name, PointD at) where T : SymbolReference
        { item.Symbol = symbol; item.Name = name; item.Location = at; Placed.Add(item); return item; }
        public void Create(Project project, DocumentTypeManager.DocumentType type, PagePropertyList props) { Project = project; IsValid = true; }
        public void Remove() { IsValid = false; Placed.Clear(); }
    }
    public class Project { public readonly List<Article> Articles = new List<Article>(); }
}

namespace Eplan.EplApi.DataModel.EObjects
{
    public class Terminal : Function { }
    public class Cable : Function { }
    public class BoxedDevice : Function
    {
        public PointD BottomLeft, TopRight;
        public override PointD[] GetBoundingBox() { return new[] { BottomLeft, TopRight }; }
    }
    public class InterruptionPoint : SymbolReference { public bool IsStarSource; }
    public class ConnectionDefinitionPoint : Function { }
}

namespace EplanEngineering.Runtime
{
    public static class EplanProjectCli
    {
        public static IEnumerable<Article> SafeProjectArticles(Project project) { return project == null ? new Article[0] : project.Articles.ToArray(); }
    }

    public static class EplanApiToolkit
    {
        public static void DashedRectC(Page page, PointD bl, PointD tr, short colorId, double width, double dash, double gap)
        { page.DashedRects.Add(Tuple.Create(bl, tr, colorId)); }

        internal static G.PropertyPlacement AppendProperty(SymbolReference symbol, AnyPropertyId prop,
            PointD offset, double height, G.TextBase.JustificationType align)
        {
            var p = new G.PropertyPlacement { DisplayedProperty = prop, Location = offset, Height = height, Justification = align, IsVisible = true };
            symbol.PropertyPlacements.Add(p);
            return p;
        }
    }

    public static partial class EplanSchematicDsl
    {
        public enum TeeStem { Down, Right, Up, Left }
        internal static MultiLangString Localized(string text) { return new MultiLangString { Text = text }; }

        static Function AddBreaker(Page p, string tag, PointD at, int poles, string part, string description, bool pendingArticle)
        {
            var pins = new List<PinBase>();
            for (int i = 0; i < poles; i++)
            {
                pins.Add(new PinBase(i * 8, 4, PinBase.Directions.Up));
                pins.Add(new PinBase(i * 8, -4, PinBase.Directions.Down));
            }
            var brk = p.Place(new Function { Pins = pins.ToArray() }, "FA" + poles, tag, at);
            brk.PropertyPlacements.Add(new G.PropertyPlacement { DisplayedProperty = new AnyPropertyId { AsInt = 20022 } });
            return brk;
        }
        static BoxedDevice AddDeviceBox(Page p, string tag, PointD bottom, PointD top, string text, string part)
        { return p.Place(new BoxedDevice { BottomLeft = bottom, TopRight = top, Description = text }, "DC", tag, bottom); }
        static void ArrangeLeftLabels(Function f, double left, double top) { f.CaptionAnchor = new PointD(f.Location.X + left, f.Location.Y + top); }
        static void MarkPending(Function f, string text, PointD hint) { f.Description = text; }
        static Function PlaceDevice(Page p, string tag, string library, string symbol, int variant, PointD at, string[] pins, bool main)
        {
            var dir = variant == 0 ? PinBase.Directions.Up : PinBase.Directions.Down;
            var fn = p.Place(new Function { Pins = new[] { new PinBase(0, 0, dir) } }, symbol, tag, at);
            fn.PropertyPlacements.Add(new G.PropertyPlacement { DisplayedProperty = new AnyPropertyId { AsInt = 20022 } });
            return fn;
        }
        static Terminal AddTerminal(Page p, string strip, string number, PointD at, string description)
        {
            var t = new Terminal { Description = description, Pins = new[] { new PinBase(0, 2, PinBase.Directions.Up), new PinBase(0, -2, PinBase.Directions.Down) } };
            t.PropertyPlacements.Add(new G.PropertyPlacement { DisplayedProperty = new AnyPropertyId { AsInt = 20011 } });
            t.PropertyPlacements.Add(new G.PropertyPlacement { DisplayedProperty = new AnyPropertyId { AsInt = 20022 } });
            return p.Place(t, "terminal", strip + ":" + number, at);
        }
        static SymbolReference PlaceSymbol(Page p, string name, int variant, PointD at)
        { return p.Place(new SymbolReference { Variant = variant }, name, null, at); }
        static SymbolReference AddTee(Page p, PointD at, string symbol, int variant)
        { return PlaceSymbol(p, symbol, variant, at); }
        static ConnectionDefinitionPoint AddWireNumber(Page p, string number, PointD at, string color = null, bool visible = true, int variant = 0)
        {
            var cdp = p.Place(new ConnectionDefinitionPoint { Color = color ?? StandardWireColor(number), Variant = variant }, "CDPNG", number, at);
            cdp.PropertyPlacements.Add(new G.PropertyPlacement { DisplayedProperty = new AnyPropertyId { AsInt = 31011 }, IsVisible = visible });
            return cdp;
        }
        static G.Text AddZoneLabel(Page p, string text, PointD at, double height = 1.6)
        {
            var t = new G.Text { Content = text, Location = at, Height = height };
            p.Labels.Add(t);
            return t;
        }
        static InterruptionPoint AddInterruptionUp(Page p, string name, PointD at)
        { return p.Place(new InterruptionPoint(), "up", name, at); }
        static InterruptionPoint AddInterruptionDown(Page p, string name, PointD at, bool star)
        { return p.Place(new InterruptionPoint { IsStarSource = star }, "down", name, at); }
        static LocationBox AddLocationBox(Page p, string plant, string loc, PointD bl, PointD tr)
        {
            var b = new LocationBox { Name = "=" + plant + "+" + loc, BottomLeft = bl, TopRight = tr, Location = bl };
            p.LocationBoxes.Add(b);
            p.Placed.Add(b);
            return b;
        }

        public static void RunMotorDecorationsTest()
        {
            var p = new Page();
            DrawMotorFieldLocationBox(p, "=P1+f01-50M1", new PointD(40, 50), new PointD(120, 90), "现场设备区（测试电机）");
            DrawMotorSpecNoteBox(p, new PointD(220, 120), new PointD(320, 170), new[] { "电机保护参数", "1. 断路器整定: 2.5A", "2. 电机功率: 0.75kW" });
            if (p.LocationBoxes.Count != 1 || p.LocationBoxes[0].BorderGraphics.Pen.ColorId != 134 || p.LocationBoxes[0].BorderGraphics.Pen.StyleId != 1)
                throw new Exception("DOL field location box must be cyan dashed");
            var locLbl = p.Labels.FirstOrDefault(l => l.Content == "现场设备区（测试电机）");
            if (locLbl == null || locLbl.Justification != G.TextBase.JustificationType.TopRight || locLbl.Location.X < 115.0)
                throw new Exception("DOL field location caption must sit right-aligned clear of U/V/W wires");
            if (p.Rectangles.Count != 1 || !p.Labels.Any(l => l.Content == "1. 断路器整定: 2.5A"))
                throw new Exception("DOL spec note box failed");
        }
    }
}

public static class R05PowerCombSmoke
{
    static void Check(bool cond, string msg) { if (!cond) throw new Exception("R05PowerCombSmoke failed: " + msg); }

    static D.Power24VCombConfig MakeR05Config(int poles, string dcBreakerTag)
    {
        return new D.Power24VCombConfig
        {
            BottomLeft = new PointD(20, 40),
            TopRight = new PointD(380, 260),
            GridMm = 4,
            Group = 1,
            AcBreakerTag = "=P1+c01-20QF1",
            SupplyTag = "=P1+c01-20PS1",
            DcBreakerTag = dcBreakerTag,
            StripTag = "=P1+c01-20XT1",
            SupplyPart = "PSU-24V-10A",
            AcNetworks = poles == 2 ? new[] { "1L1", "N" } : new[] { "1L1", "1L2", "1L3" },
            AcSupplyPins = poles == 2 ? new[] { "L", "N" } : new[] { "L1", "L2", "L3" },
            EarthNetwork = "PE",
            EarthPin = "PE",
            ReturnPin = "V-",
            PositivePin = "V+",
            PinEvidence = "Manufacturer datasheet",
            WireCrossSection = "2.5",
            NoteLines = new[] { "输入: AC220V 50Hz", "输出: DC24V 10A 240W", "接线线径: 2.5mm²" },
            Branches = new[]
            {
                new D.PowerCombBranch { Number = 1, ReturnTerminal = "1", PositiveTerminal = "5", Destination = "PLC主站" },
                new D.PowerCombBranch { Number = 2, ReturnTerminal = "2", PositiveTerminal = "6", Destination = "HMI触摸屏", PositiveTargets = 2 },
                new D.PowerCombBranch { Number = 3, ReturnTerminal = "3", PositiveTerminal = "7", Destination = "安全继电器" },
                new D.PowerCombBranch { Number = 4, ReturnTerminal = "4", PositiveTerminal = "8", Spare = true }
            }
        };
    }

    public static int Main()
    {
        try
        {
            return RunAll();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.GetType().Name + ": " + e.Message);
            Console.Error.WriteLine(e.StackTrace);
            return 1;
        }
    }

    static int RunAll()
    {
        // 1. Default R05Industrial without DcBreakerTag (2P AC)
        var cfg = MakeR05Config(2, null);
        Check(cfg.LayoutStyle == D.PowerCombLayoutStyle.R05Industrial, "Default LayoutStyle must be R05Industrial");
        var page = new Page();
        var res = D.AddPower24VComb(page, cfg);
        Check(res.Terminals.Count == 8, "8 terminals");
        Check(res.Functions.Any(f => f.Symbol == "FA2"), "AC breaker placed");
        Check(!res.Functions.Any(f => f.Symbol == "FA1"), "No DC breaker when DcBreakerTag is null");
        var ac = res.Functions.Single(f => f.Symbol == "FA2");
        var psu = res.Functions.OfType<BoxedDevice>().Single();
        Check(ac.Location.X < psu.BottomLeft.X, "Upper-left AC breaker must sit LEFT of PSU box");
        var texts = page.Labels.Select(l => l.Content).ToArray();
        foreach (string inner in new[] { "TB1", "Input", "Output", "TB2" })
            Check(texts.Contains(inner), "Missing R05 PSU internal label: " + inner);
        Check(page.Labels.Any(l => l.Content == "输出: DC24V 10A 240W" && l.Location.X > psu.TopRight.X && l.Pen.ColorId == 5),
            "Multi-line blue engineering note block must sit RIGHT of PSU");
        Check(texts.Contains("0V01 就近分路回线（负极）") && texts.Contains("24V01 就近分路配电（正极）"),
            "Default group header captions above combs");

        // Verify left-to-right sequential ordering on BOTH combs (0V left half, 24V right half)
        var retTerms = Enumerable.Range(1, 4).Select(i => res.Terminals.Single(t => t.Name == "=P1+c01-20XT1:" + i)).ToArray();
        var posTerms = Enumerable.Range(5, 4).Select(i => res.Terminals.Single(t => t.Name == "=P1+c01-20XT1:" + i)).ToArray();
        for (int i = 1; i < 4; i++)
        {
            Check(retTerms[i].Location.X > retTerms[i - 1].Location.X, "0V comb must run strictly left-to-right");
            Check(posTerms[i].Location.X > posTerms[i - 1].Location.X, "24V comb must run strictly left-to-right");
        }
        Check(retTerms[3].Location.X < posTerms[0].Location.X, "0V comb on left half, 24V comb on right half");

        // Verify TOUR -> TLRU -> CO(v3) on both combs (at comb railY)
        double combRailY = page.Placed.First(s => s.Symbol == "TOUR").Location.Y;
        Check(page.Placed.Count(s => s.Symbol == "TOUR" && Math.Abs(s.Location.Y - combRailY) < 0.01) == 2, "Both combs start with TOUR");
        Check(page.Placed.Count(s => s.Symbol == "TLRU" && Math.Abs(s.Location.Y - combRailY) < 0.01) == 4, "4 intermediate TLRU tees");
        Check(page.Placed.Count(s => s.Symbol == "CO" && s.Variant == 3 && Math.Abs(s.Location.Y - combRailY) < 0.01) == 2, "Both combs end with CO(v3)");

        // Verify horizontal centering around page center (|centerX| <= 8 mm)
        double combMidX = (retTerms[0].Location.X + posTerms[3].Location.X) / 2.0;
        double pageCenterX = (cfg.BottomLeft.X + cfg.TopRight.X) / 2.0;
        Check(Math.Abs(combMidX - pageCenterX) <= 4.0, "Dual comb must be horizontally centered on page");
        double allMinX = Math.Min(ac.Location.X - 18.0, retTerms[0].Location.X);
        double allMaxX = posTerms[3].Location.X + 4.0;
        Check(Math.Abs((allMinX + allMaxX) / 2.0 - pageCenterX) <= 8.0, "Overall /20 page horizontal center must be within 8 mm");

        // Verify zero-overlap split: branch caption strictly LEFT of wire, native 24301 cross-ref strictly RIGHT of wire!
        var activeIps = res.Interruptions.Where(ip => ip.Symbol == "down").ToArray();
        Check(activeIps.Length == 6, "6 active downward interruptions");
        foreach (var ip in activeIps)
        {
            var xrefProps = ip.PropertyPlacements.Where(p => p.IsVisible).ToArray();
            Check(xrefProps.Length == 1 && xrefProps[0].DisplayedProperty.AsInt == 24301 &&
                  xrefProps[0].Location.X >= 2.0 && Math.Abs(xrefProps[0].Rotation - Math.PI / 2.0) < 0.001 &&
                  xrefProps[0].Justification == G.TextBase.JustificationType.TopRight,
                "Interruption point must show ONLY right-shifted 90-deg cross-reference 24301");
            var cap = page.Labels.Single(l => l.Content.StartsWith(ip.Name + "  ", StringComparison.Ordinal));
            Check(cap.Location.X <= ip.Location.X - 1.0 && Math.Abs(cap.Rotation - Math.PI / 2.0) < 0.001 &&
                  cap.Justification == G.TextBase.JustificationType.BottomRight,
                "90-deg branch caption must sit strictly LEFT of interruption wire");
        }

        // Verify diagonal slash + BU + normalized 2.5mm² markers on all 6 active branches (not on 2 spare branches)
        Check(page.Lines.Count == 6, "Exactly 6 diagonal slash wire-spec markers on 6 active branches");
        Check(page.Labels.Count(l => l.Content == "2.5mm²") == 6, "6 normalized 2.5mm² wire gauge markers");
        Check(page.Labels.Count(l => l.Content == "BU") == 6, "6 BU wire color markers");
        Check(page.Labels.Any(l => l.Content == "0V01  备用" && Math.Abs(l.Rotation - Math.PI / 2.0) < 0.001), "Spare 0V vertical label");
        Check(page.Labels.Any(l => l.Content == "24V01  备用" && Math.Abs(l.Rotation - Math.PI / 2.0) < 0.001), "Spare 24V vertical label");
        Check(!res.Interruptions.Any(ip => ip.Name == "0V0104" || ip.Name == "24V0104"), "No dangling arrows on spare terminals");

        // 2. R05Industrial WITH optional DcBreakerTag (3P AC)
        var cfgWithDc = MakeR05Config(3, "=P1+c01-20QF2");
        cfgWithDc.ReturnGroupCaption = "0V01 自定义负极";
        cfgWithDc.PositiveGroupCaption = "24V01 自定义正极";
        var pWithDc = new Page();
        var rWithDc = D.AddPower24VComb(pWithDc, cfgWithDc);
        Check(rWithDc.Functions.Any(f => f.Symbol == "FA3"), "3P AC breaker placed");
        Check(rWithDc.Functions.Any(f => f.Symbol == "FA1" && f.Name == "=P1+c01-20QF2"), "Optional DC breaker placed inline");
        Check(pWithDc.Labels.Any(l => l.Content == "0V01 自定义负极") && pWithDc.Labels.Any(l => l.Content == "24V01 自定义正极"),
            "Custom group captions respected");

        // 3. Vendor RT=1 macro priority (including A185/A186 split NDR-120 style) + non-silent explicit error vs article fallback
        string tmpDir = Path.Combine(Path.GetTempPath(), "eplan_psu_macro_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            string ndrPsu = Path.Combine(tmpDir, "MOCK_NDR120_PSU.ema");
            string validPsu = Path.Combine(tmpDir, "MOCK_VALID_PSU.ema");
            string badPsu = Path.Combine(tmpDir, "MOCK_BAD_PSU.ema");
            File.WriteAllText(ndrPsu, "stub");
            File.WriteAllText(validPsu, "stub");
            File.WriteAllText(badPsu, "stub");

            // 3a. Real NDR-120-style macro with A185=1..3 / A186=FG,N,L top and A185=1..4 / A186=-V,-V,+V,+V bottom
            var ndrCfg = MakeR05Config(2, null);
            ndrCfg.SupplyMacroPath = ndrPsu;
            var pNdr = new Page();
            var preExistingIp = pNdr.Place(new InterruptionPoint(), "up", "=+-PRE_NET", new PointD(10, 10));
            var rNdr = D.AddPower24VComb(pNdr, ndrCfg);
            Check(rNdr.Functions.Any(f => f.Symbol == "VENDOR_NDR_MACRO"), "NDR-120 A185/A186 PSU macro must map and insert cleanly");
            Check(!rNdr.Functions.Any(f => f.Symbol == "DC"), "Procedural DC box skipped when NDR macro succeeds");
            Check(rNdr.Ports["supply:PE"].X < rNdr.Ports["supply:N"].X && rNdr.Ports["supply:N"].X < rNdr.Ports["supply:L"].X,
                "NDR top pins mapped FG(1) < N(2) < L(3) via A186 description");
            Check(rNdr.Ports["supply:V-"].X < rNdr.Ports["supply:V+"].X,
                "NDR bottom pins mapped -V left of +V via A186 description");
            Check(rNdr.Interruptions.Any(ip => ip.Name == "1L1") && rNdr.Interruptions.Any(ip => ip.Name == "N"),
                "AC incoming IPs (1L1, N) must be placed AFTER WindowMacro insertion so they never mutate");
            Check(!rNdr.Interruptions.Any(ip => ip.Name.StartsWith("=MUTATED+", StringComparison.Ordinal)),
                "No interruption point may inherit mutated page prefix after WindowMacro insertion");
            Check(preExistingIp.Name == "=+-PRE_NET",
                "Belt-and-suspenders snapshot must restore any pre-existing global InterruptionPoint name mutated by WindowMacro");

            var macroCfg = MakeR05Config(2, null);
            macroCfg.SupplyMacroPath = validPsu;
            var pMacro = new Page();
            var rMacro = D.AddPower24VComb(pMacro, macroCfg);
            Check(rMacro.Functions.Any(f => f.Symbol == "VENDOR_PSU_MACRO"), "Real vendor RT=1 PSU macro prioritized");
            Check(!rMacro.Functions.Any(f => f.Symbol == "DC"), "Parametric DC module box skipped when vendor macro succeeds");
            Check(rMacro.Terminals.Count == 8 && pMacro.Lines.Count == 6, "Combs and slash markers still built cleanly after vendor macro");

            // 3b. Explicit existing SupplyMacroPath with unmappable pins must NOT silently swallow failure
            var explicitBadCfg = MakeR05Config(2, null);
            explicitBadCfg.SupplyMacroPath = badPsu;
            bool threw = false;
            try { D.AddPower24VComb(new Page(), explicitBadCfg); }
            catch (InvalidOperationException) { threw = true; }
            Check(threw, "Explicit existing SupplyMacroPath with unmappable pins must throw InvalidOperationException");

            // 3c. Article-bound unmappable macro rolls back cleanly and falls back to R05 procedural PSU box
            var fallbackCfg = MakeR05Config(2, null);
            var pFallback = new Page();
            var badArticle = new Article { PartNr = fallbackCfg.SupplyPart };
            badArticle.Properties.ARTICLE_MACRO.Value = badPsu;
            pFallback.Project.Articles.Add(badArticle);
            var rFallback = D.AddPower24VComb(pFallback, fallbackCfg);
            Check(!rFallback.Functions.Any(f => f.Symbol == "VENDOR_BAD_PSU"), "Invalid article-bound macro rolled back");
            Check(rFallback.Functions.Any(f => f.Symbol == "DC"), "Article-bound macro failure fell back cleanly to R05 PSU module box");

            // 3d. Variant probing 0..15 finds variant 3 even when SupplyMacroVariant = 0
            string var3Psu = Path.Combine(tmpDir, "MOCK_VARIANT3_PSU.ema");
            string sitopNumPsu = Path.Combine(tmpDir, "MOCK_SITOP_NUMERIC_PSU.ema");
            string acBotPsu = Path.Combine(tmpDir, "MOCK_AC_BOTTOM_PSU.ema");
            string psu3p = Path.Combine(tmpDir, "MOCK_3P_PSU.ema");
            File.WriteAllText(var3Psu, "stub");
            File.WriteAllText(sitopNumPsu, "stub");
            File.WriteAllText(acBotPsu, "stub");
            File.WriteAllText(psu3p, "stub");

            var var3Cfg = MakeR05Config(2, null);
            var3Cfg.SupplyMacroPath = var3Psu;
            var3Cfg.SupplyMacroVariant = 0;
            var rVar3 = D.AddPower24VComb(new Page(), var3Cfg);
            Check(rVar3.Functions.Any(f => f.Symbol == "VENDOR_V3_PSU"), "Variant probing 0..15 must find variant 3 SITOP macro");

            // 3e. Unlabeled 4-pin numeric DC bottom pins MUST NOT blindly reverse polarity
            var numCfg = MakeR05Config(2, null);
            numCfg.SupplyMacroPath = sitopNumPsu;
            bool numRejected = false;
            try { D.AddPower24VComb(new Page(), numCfg); }
            catch (InvalidOperationException) { numRejected = true; }
            Check(numRejected, "Unlabeled 1/2/3/4 numeric PSU output pins must be rejected rather than blindly assuming MeanWell polarity");

            // 3f. AC-bottom / DC-top tall SITOP-style PSU macro maps and adapts vertical bands
            var invCfg = MakeR05Config(2, null);
            invCfg.SupplyMacroPath = acBotPsu;
            var rInv = D.AddPower24VComb(new Page(), invCfg);
            Check(rInv.Functions.Any(f => f.Symbol == "VENDOR_AC_BOTTOM_PSU"), "AC-bottom / DC-top tall PSU macro must map cleanly");
            Check(rInv.Ports["supply:V+"].Y > rInv.Ports["supply:L"].Y, "DC-top pins sit above AC-bottom pins");

            // 3g. 3-phase PSU macro separates L2 from N cleanly
            var cfg3p = MakeR05Config(3, null);
            cfg3p.SupplyMacroPath = psu3p;
            var r3p = D.AddPower24VComb(new Page(), cfg3p);
            Check(r3p.Functions.Any(f => f.Symbol == "VENDOR_3P_PSU"), "3-phase PSU macro must resolve L1/L2/L3/PE and +/-");
            Check(r3p.Ports["supply:L1"].X < r3p.Ports["supply:L2"].X && r3p.Ports["supply:L2"].X < r3p.Ports["supply:L3"].X,
                "3-phase AC pins ordered L1 < L2 < L3");
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch (IOException) { }
        }

        // 3h. AllowZeroSpareBranches, optional InputBlockLabel/OutputBlockLabel, NetPrefix, and CJK text fit
        var noSpareReject = MakeR05Config(2, null);
        noSpareReject.Branches = new[]
        {
            new D.PowerCombBranch { Number = 1, ReturnTerminal = "1", PositiveTerminal = "3", Destination = "PLC主站" },
            new D.PowerCombBranch { Number = 2, ReturnTerminal = "2", PositiveTerminal = "4", Destination = "HMI触摸屏" }
        };
        bool spareThrew = false;
        try { D.AddPower24VComb(new Page(), noSpareReject); }
        catch (ArgumentException) { spareThrew = true; }
        Check(spareThrew, "AllowZeroSpareBranches=false default must still reject zero spare branches");

        var noSpareOk = MakeR05Config(2, null);
        noSpareOk.AllowZeroSpareBranches = true;
        noSpareOk.InputBlockLabel = null;
        noSpareOk.OutputBlockLabel = "";
        noSpareOk.NetPrefix = "=P1+c02-";
        noSpareOk.NoteLines = new[] { "超长中文工程技术说明测试用于验证自动换行不会超出右侧图框边界并且保持清晰可读的工业电气配电回路设计规范文档与现场接线工艺要求完整描述信息补充段落内容测试" };
        noSpareOk.Branches = new[]
        {
            new D.PowerCombBranch { Number = 1, ReturnTerminal = "1", PositiveTerminal = "3", Destination = "主控系统超长中文支路名称测试" },
            new D.PowerCombBranch { Number = 2, ReturnTerminal = "2", PositiveTerminal = "4", Destination = "安全回路支路" }
        };
        var pNoSpare = new Page();
        var rNoSpare = D.AddPower24VComb(pNoSpare, noSpareOk);
        Check(!pNoSpare.Labels.Any(l => l.Content == "TB1" || l.Content == "TB2"), "Null/empty block labels omit TB1/TB2");
        Check(rNoSpare.Interruptions.Any(ip => ip.Name == "=P1+c02-24V0101") &&
              rNoSpare.Interruptions.Any(ip => ip.Name == "=P1+c02-0V0101"),
            "NetPrefix qualifies outgoing 24V/0V branch interruption names");
        Check(pNoSpare.Labels.Count(l => l.Pen.ColorId == 5) >= 2, "Long CJK NoteLines wrapped into multiple fitted lines");

        // 4. DOL FieldLocationBox & SpecNoteBox helper check
        D.RunMotorDecorationsTest();
        return 0;
    }
}
"""
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            production = directory / "CombR05.cs"
            production.write_text(
                "using System; using System.Collections.Generic; using System.Globalization; using System.IO; "
                "using System.Linq; using System.Text.RegularExpressions; "
                "using Eplan.EplApi.Base; using Eplan.EplApi.DataModel; using Eplan.EplApi.DataModel.EObjects; "
                "using Eplan.EplApi.DataModel.MasterData; using Eplan.EplApi.HEServices; "
                "using G = Eplan.EplApi.DataModel.Graphics;\n"
                "namespace EplanEngineering.Runtime { public static partial class EplanSchematicDsl {\n"
                + "\n".join(members) + "\n}}\n", encoding="utf-8",
            )
            harness = directory / "R05PowerCombSmoke.cs"
            harness.write_text(harness_cs, encoding="utf-8")
            program = directory / "R05PowerCombSmoke.exe"
            compile_res = subprocess.run(
                [str(CSC), "/nologo", "/langversion:5", "/warn:4", "/warnaserror+", "/codepage:65001",
                 f"/out:{program}", str(production), str(KIT / "EplanSchematicDsl.Layout.cs"), str(harness)],
                capture_output=True, text=True, errors="replace", timeout=60,
            )
            self.assertEqual(compile_res.returncode, 0, compile_res.stdout + compile_res.stderr)
            run_res = subprocess.run([str(program)], capture_output=True, text=True, errors="replace", cwd=directory, timeout=30)
            self.assertEqual(run_res.returncode, 0, run_res.stdout + run_res.stderr)


class CircuitPrimitiveTests(unittest.TestCase):
    @unittest.skipUnless(CSC.is_file(), "Windows .NET Framework C# compiler required")
    def test_circuit_configurations(self):
        source = (KIT / "EplanSchematicDsl.CircuitBlocks.cs").read_text(encoding="utf-8-sig")
        names = (
            "BlockNames", "BlockDistinct", "BlockProtectiveMarker", "SafetyMotorOrigin", "SafetyMotorList",
            "SafetyChannelConfig", "SafetySeriesStop", "SafetyLoopContact", "SafetyDualChannelConfig",
            "MotorStarterColumnConfig", "MotorProtectiveDesignation", "MotorPhaseOrNeutralLabel",
            "CheckSafetyDualChannel", "CheckMotorStarter", "CheckRelayNetworks",
        )
        members = []
        for name in names:
            declaration = rf"^        (?:public sealed class|private static [\w\[\]]+) {name}\b"
            member = re.search(declaration + r".*?^        \}", source, re.M | re.S)
            self.assertIsNotNone(member, name)
            members.append(member.group())
        fixture = Path(__file__).parent / "fixtures" / "p0_circuit_config_smoke.cs"
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            harness = directory / "SafetyMotorChecks.cs"
            program = directory / "SafetyMotorChecks.exe"
            harness.write_text(fixture.read_text(encoding="utf-8").replace(
                "// PRODUCTION_MEMBERS", "\n".join(members)), encoding="utf-8")
            subprocess.run([str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001",
                            f"/out:{program}", str(harness)], check=True, cwd=directory, timeout=60)
            subprocess.run([str(program)], check=True, cwd=directory, timeout=30)

    def test_native_primitives_and_permitted_module_boxes(self):
        code = (KIT / "EplanSchematicDsl.CircuitBlocks.cs").read_text(encoding="utf-8")
        # Follow private helpers as well, including overloads. Boxed modules are allowed only
        # for the power supply, the safety controller, and the two light-curtain units.
        methods = {}
        for match in re.finditer(r"^        (?:public|private) static [\w\[\]]+ (\w+)\([^\n]*", code, re.M):
            end = code.index("\n        }", match.end())
            methods.setdefault(match[1], []).append(code[match.end():end])

        def reachable(entry):
            pending, seen, bodies = [entry], set(), []
            while pending:
                name = pending.pop()
                if name in seen:
                    continue
                seen.add(name)
                body = "\n".join(methods[name])
                bodies.append(body)
                calls = set(re.findall(r"\b(\w+)\(", body))
                pending.extend(calls.intersection(methods).difference(seen))
            return "\n".join(bodies)

        required = {
            "AddPower24VComb": ("AddBreaker(", "AddTee(", "AddWireNumber(", "AddTerminal("),
            "AddSensor3WireLoop": ("AddSensor3Wire(", "AddTerminal(", "CreateCableDefinitionWithCrossing("),
            "AddButtonDiLoop": ("AddPushButton(", "AddContactNC(", "AddContactNO(", "AddTerminal("),
            "AddValveDoLoop": ("AddSolenoidValve(", "AddCoil(", "AddContactNO(", "CreateCableDefinitionWithCrossing("),
            "AddSafetyDualChannelBlock": ("CheckSafetyDualChannel(", "AddEmergencyStop(", "AddContactNC(",
                                         "AddContactNO(", "AddWarningBox("),
            "AddMotorStarterColumn": ("CheckMotorStarter(", '"SL3"', "AddBreaker(", "AddStrandCable(",
                                      "AddMotor3Phase(", "ProtectiveEarth"),
        }
        self.assertEqual(set(required), set(BLOCKS))
        self.assertNotIn("new BoxedDevice(", code)
        for entry, primitives in required.items():
            with self.subTest(entry=entry):
                body = reachable(entry)
                for primitive in primitives:
                    self.assertIn(primitive, body)
                expected_boxes = {
                    "AddPower24VComb": ["config.SupplyTag"],
                    "AddSafetyDualChannelBlock": ["c.RelayTag", "tag"],
                }.get(entry, [])
                self.assertCountEqual(re.findall(r"AddDeviceBox\(page, ([\w.]+),", body), expected_boxes)
                self.assertNotRegex(body, r'PlaceDevice\([^;]*"SPECIAL",\s*"DC"')

    def test_add_interruption_normalizes_bare_global_net_names(self):
        dsl_code = (KIT / "EplanSchematicDsl.cs").read_text(encoding="utf-8-sig")
        match = re.search(
            r"private static InterruptionPoint AddInterruption\([^)]*\)\s*\{.*?\n        \}",
            dsl_code,
            re.DOTALL,
        )
        self.assertIsNotNone(match, "AddInterruption helper must exist in EplanSchematicDsl.cs")
        method_src = match.group(0)
        harness = (
            "using System;\n"
            "namespace EplanEngineering.Runtime {\n"
            "  public struct PointD { public double X, Y; public PointD(double x, double y) { X = x; Y = y; } }\n"
            "  public class Page { }\n"
            "  public class IpProps { public bool INTERRUPTIONPOINT_SHOWALLCROSSREFERENCES; public bool INTERRUPTIONPOINT_SHOWALLCROSSREFERENCEDESTINATIONS; }\n"
            "  public class InterruptionPoint { public string Name; public bool IsStarSource; public IpProps Properties = new IpProps(); }\n"
            "  public static class Program {\n"
            "    private static object PlaceSymbol(Page p, string s, int v, PointD o) { return new InterruptionPoint(); }\n"
            + method_src + "\n"
            "    public static int Main() {\n"
            "      var p = new Page(); var o = new PointD(0, 0);\n"
            "      var a = AddInterruption(p, \"1L1\", o, \"BPIN\", 1, false);\n"
            "      var b = AddInterruption(p, \" N \", o, \"BPIN\", 1, false);\n"
            "      var c = AddInterruption(p, \"=+-1L1\", o, \"BPIN\", 1, false);\n"
            "      var d = AddInterruption(p, \"=LINE01+c01-1L1\", o, \"BPIN\", 1, false);\n"
            "      var e = AddInterruption(p, \"+c01-N\", o, \"BPIN\", 1, false);\n"
            "      var f = AddInterruption(p, \"-PE\", o, \"BPIN\", 1, true);\n"
            "      var g = AddInterruption(p, \"+24V\", o, \"BPIN\", 1, false);\n"
            "      var h = AddInterruption(p, \"DC+\", o, \"BPIN\", 1, false);\n"
            "      var i = AddInterruption(p, \"US+\", o, \"BPIN\", 1, false);\n"
            "      var j = AddInterruption(p, \"PS+\", o, \"BPIN\", 1, false);\n"
            "      var k = AddInterruption(p, \"BRK+\", o, \"BPIN\", 1, false);\n"
            "      if (a.Name != \"=+-1L1\" || b.Name != \"=+-N\" || c.Name != \"=+-1L1\" ||\n"
            "          d.Name != \"=LINE01+c01-1L1\" || e.Name != \"+c01-N\" || f.Name != \"-PE\" || !f.IsStarSource ||\n"
            "          g.Name != \"=+-+24V\" || h.Name != \"=+-DC+\" || i.Name != \"=+-US+\" ||\n"
            "          j.Name != \"=+-PS+\" || k.Name != \"=+-BRK+\")\n"
            "          throw new Exception(\"Unexpected normalized interruption name\");\n"
            "      return 0;\n"
            "    }\n"
            "  }\n"
            "}\n"
        )
        with tempfile.TemporaryDirectory() as tmp:
            src = Path(tmp) / "IpTest.cs"
            exe = Path(tmp) / "IpTest.exe"
            src.write_text(harness, encoding="utf-8")
            subprocess.run(
                [str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001", f"/out:{exe}", str(src)],
                check=True, timeout=60,
            )
            subprocess.run([str(exe)], check=True, cwd=tmp, timeout=30)

    @unittest.skipUnless(CSC.is_file(), "Windows .NET Framework C# compiler required")
    def test_v27_core_primitives_text_metrics_and_regex_generality(self):
        dsl_code = (KIT / "EplanSchematicDsl.cs").read_text(encoding="utf-8-sig")
        cb_code = (KIT / "EplanSchematicDsl.CircuitBlocks.cs").read_text(encoding="utf-8-sig")

        # Verify AddBreaker supports poles = 4 (FA4), AddLocationBox normalizes '='/'+',
        # AddSensor3Wire avoids duplicate (PNP)/(NPN), and AddDeviceBox/AddCableDefinition use BindArticleReferenceSafe.
        self.assertIn("poles > 4", dsl_code)
        self.assertIn("TrimStart('=')", dsl_code)
        self.assertIn("TrimStart('+')", dsl_code)
        self.assertIn("BindArticleReferenceSafe(box, partNumber, articleVariant)", dsl_code)
        self.assertIn("BindArticleReferenceSafe(cable, partNumber, articleVariant)", dsl_code)
        self.assertIn("Regex.IsMatch(trimmedDesc", dsl_code)

        # Extract and compile real CJK text helpers + motor/protective regex validators.
        def extract(code, names):
            out = []
            for name in names:
                m = re.search(
                    r"^        (?:public|internal|private) (?:sealed class|static [^\n]+?) " + name + r"\b",
                    code,
                    re.M,
                )
                self.assertIsNotNone(m, name)
                end = code.index("\n        }", m.end()) + len("\n        }")
                out.append(code[m.start():end])
            return "\n".join(out)

        text_members = extract(dsl_code, ("IsWideCjkChar", "EstimateTextWidthMm", "WrapTextToWidth", "FitTextHeightMm"))
        cb_members = extract(cb_code, (
            "BlockNames", "BlockDistinct", "BlockProtectiveMarker", "SafetyMotorOrigin", "SafetyMotorList",
            "MotorStarterColumnConfig", "MotorProtectiveDesignation", "MotorPhaseOrNeutralLabel",
            "CheckMotorStarter",
        ))
        harness = (
            "using System;\n"
            "using System.Collections.Generic;\n"
            "using System.Linq;\n"
            "using System.Text.RegularExpressions;\n"
            "namespace EplanEngineering.Runtime {\n"
            "  public struct PointD { public double X, Y; public PointD(double x, double y) { X = x; Y = y; } }\n"
            "  public static class EplanApiToolkit { public class CableCoreMap { } }\n"
            "  public static class EplanSchematicDsl {\n"
            + text_members + "\n"
            + cb_members + "\n"
            "    static void Check(bool cond, string msg) { if (!cond) throw new Exception(msg); }\n"
            "    public static int Main() {\n"
            "      // 1. CJK-aware text metrics\n"
            "      double cjkW = EstimateTextWidthMm(\"中文测试\", 2.0);\n"
            "      double ascW = EstimateTextWidthMm(\"ABCD\", 2.0);\n"
            "      Check(Math.Abs(cjkW - 11.6) < 0.05, \"CJK width ~1.45*h: \" + cjkW);\n"
            "      Check(Math.Abs(ascW - 6.24) < 0.05, \"ASCII width ~0.78*h: \" + ascW);\n"
            "      Check(EstimateTextWidthMm(\"AB\\n中文测试\", 2.0) == cjkW, \"Multi-line takes max line width\");\n"
            "      Check(WrapTextToWidth(\"短文本\", 40.0, 2.0) == \"短文本\", \"WrapTextToWidth must be no-op when fitting\");\n"
            "      string wrapped = WrapTextToWidth(\"超长中文电气回路说明需要自动折行处理\", 24.0, 2.0, 3);\n"
            "      Check(wrapped.Contains(\"\\n\"), \"Long CJK string must wrap\");\n"
            "      Check(wrapped.Split('\\n').Length <= 3, \"Wrapped lines bounded by maxLines\");\n"
            "      double fitH = FitTextHeightMm(\"超长文本需要缩放\", 12.0, 2.0, 1.2);\n"
            "      Check(fitH >= 1.2 && fitH < 2.0, \"FitTextHeightMm shrinks down to minHeightMm\");\n"
            "      Check(FitTextHeightMm(\"OK\", 20.0, 2.0, 1.2) == 2.0, \"FitTextHeightMm preserves preferredHeight when fitting\");\n"
            "      // 2. Tightened PE regex: PE_SENSOR / PEN_UP NOT falsely treated as PE\n"
            "      Check(!BlockProtectiveMarker(\"PE_SENSOR\"), \"PE_SENSOR must not match PE\");\n"
            "      Check(!BlockProtectiveMarker(\"PEN_UP\"), \"PEN_UP must not match PE\");\n"
            "      Check(BlockProtectiveMarker(\"PE\") && BlockProtectiveMarker(\"PE1\") && BlockProtectiveMarker(\"GNYE\"), \"Real PE markers match\");\n"
            "      Check(!MotorProtectiveDesignation(\"PE_SENSOR\") && !MotorProtectiveDesignation(\"PEN_UP\"), \"Motor PE regex skips PE_SENSOR/PEN_UP\");\n"
            "      // 3. Voltage-prefixed AC phase nets (380V_L1, 400V_L1, 480V-L1) NOT falsely rejected as motor outputs\n"
            "      var cfg = new MotorStarterColumnConfig {\n"
            "        Origin = new PointD(80, 220),\n"
            "        BreakerTag = \"=P1+c01-50QF1\", ContactorTag = \"=P1+c01-50KM1\", StripTag = \"=P1+c01-50XT1\",\n"
            "        CableTag = \"=P1+c01-50W1\", MotorTag = \"=P1+f01-50M1\", CableType = \"4G1.5\",\n"
            "        PinEvidence = \"IEC\", ProtectionDescription = \"保护\", MotorDescription = \"输送电机\",\n"
            "        Incoming = new[] { \"380V_L1\", \"400V_L2\", \"480V-L3\", \"PE\" },\n"
            "        BreakerPins = new[] { \"1\", \"2\", \"3\", \"4\", \"5\", \"6\" },\n"
            "        MainContactPins = new[] { \"1\", \"2\", \"3\", \"4\", \"5\", \"6\" },\n"
            "        Terminals = new[] { \"1\", \"2\", \"3\", \"PE\" },\n"
            "        Cores = new[] { \"1\", \"2\", \"3\", \"GNYE\" },\n"
            "        CoilCommand = \"PE_SENSOR\", CoilReturn = \"PEN_UP\"\n"
            "      };\n"
            "      CheckMotorStarter(cfg);\n"
            "      // Real U/V/W incoming must still be rejected\n"
            "      bool rejected = false;\n"
            "      try { cfg.Incoming = new[] { \"U1\", \"V1\", \"W1\", \"PE\" }; CheckMotorStarter(cfg); }\n"
            "      catch (ArgumentException) { rejected = true; }\n"
            "      Check(rejected, \"Motor outputs U1/V1/W1 as incoming must still be rejected\");\n"
            "      return 0;\n"
            "    }\n"
            "  }\n"
            "}\n"
        )
        with tempfile.TemporaryDirectory() as tmp:
            src = Path(tmp) / "V27CoreTest.cs"
            exe = Path(tmp) / "V27CoreTest.exe"
            src.write_text(harness, encoding="utf-8")
            subprocess.run(
                [str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001", f"/out:{exe}", str(src)],
                check=True, timeout=60,
            )
            subprocess.run([str(exe)], check=True, cwd=tmp, timeout=30)


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and the .NET Framework compiler")
class ApiKitBuildTests(unittest.TestCase):
    def test_compile_against_installed_api_versions(self):
        hints = preflight_env.registry_paths()
        roots = preflight_env.installation_roots(hints)
        for year in ("2025", "2027"):
            with self.subTest(year=year):
                candidates = preflight_env.find_platforms(year, hints, roots)
                if not candidates:
                    self.skipTest(f"No local EPLAN {year} platform assemblies")
                version, platform_bin = candidates[0]
                with tempfile.TemporaryDirectory() as tmp:
                    result = subprocess.run(
                        [POWERSHELL, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                         "-File", str(KIT / "build.ps1"), "-PlatformBin", str(platform_bin), "-OutputDir", tmp],
                        capture_output=True, text=True, errors="replace", timeout=120,
                    )
                    log = result.stdout + result.stderr
                    self.assertEqual(result.returncode, 0, f"{version}: {log}")
                    self.assertNotRegex(log, r"\bCS\d{4,}\s*:", f"{version}: {log}")
                    for name in ("EplanApiRuntime.dll", "EplanApiLauncher.exe"):
                        self.assertGreater((Path(tmp) / name).stat().st_size, 0, name)
                    self.compile_public_examples(Path(tmp), platform_bin)

    def compile_public_examples(self, directory, platform_bin):
        guide = (KIT.parents[1] / "references/07-dsl-circuit-blocks.md").read_text(encoding="utf-8")
        examples = re.findall(r"^```csharp\n(.*?)^```$", guide, re.M | re.S)
        self.assertTrue(examples, "No compilable examples found in the public guide.")
        sources = []
        for index, example in enumerate(examples):
            path = directory / f"Example{index}.cs"
            path.write_text(example, encoding="utf-8")
            sources.append(str(path))
        # Returning the actual result checks parameter and result types against each SDK.
        contract = directory / "Contract.cs"
        contract.write_text(
            "using Eplan.EplApi.DataModel; using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
            "public static class Contract {\n" + "\n".join(
                f"public static D.CircuitBlockResult {name}(Page page, D.{config} options) "
                f"{{ return D.{name}(page, options); }}" for name, config in BLOCKS.items()
            ) + "\n}\n", encoding="utf-8",
        )
        references = [directory / "EplanApiRuntime.dll"]
        references.extend(platform_bin / f"Eplan.EplApi.{name}.dll" for name in ("Baseu", "DataModelu"))
        result = subprocess.run(
            [str(CSC), "/nologo", "/target:library", "/langversion:5", "/warnaserror+", "/codepage:65001",
             f"/out:{directory / 'Examples.dll'}", *(f"/reference:{path}" for path in references),
             str(contract), *sources], capture_output=True, text=True, errors="replace", timeout=45,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
