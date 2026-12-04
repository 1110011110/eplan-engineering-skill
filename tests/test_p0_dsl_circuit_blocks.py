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
                "CircuitBlockResult", "PowerCombBranch", "Power24VCombConfig", "BlockNames", "BlockDistinct",
                "BlockPin", "BlockProtectiveMarker", "CheckPowerComb", "SupplyConnection", "PowerPolePins",
                "CheckPowerBreakerPins", "NamePowerBreakerPoles", "PhaseInfeedAnchor", "AddPower24VComb", "DrawCombOutlet",
                "ShowMotorCableCores",
            ),
            "EplanSchematicDsl.cs": ("RequireArea", "StandardWireColor", "AddCorner", "AddTee"),
        }
        members = []
        for source, names in groups.items():
            code = (KIT / source).read_text(encoding="utf-8-sig")
            for name in names:
                start = re.search(r"^        (?:public|internal|private) (?:sealed class|static [^\n]+?) "
                                  + name + r"\b", code, re.MULTILINE)
                self.assertIsNotNone(start, name)
                end = code.index("\n        }", start.end()) + len("\n        }")
                members.append(code[start.start():end])
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            production = directory / "Comb.cs"
            production.write_text(
                "using System; using System.Collections.Generic; using System.Globalization; using System.Linq; "
                "using System.Text.RegularExpressions;\n"
                "namespace EplanEngineering.Runtime { public static partial class EplanSchematicDsl {\n"
                + "\n".join(members) + "\n}}\n", encoding="utf-8",
            )
            program = directory / "PowerCombSmoke.exe"
            fixture = Path(__file__).parent / "fixtures" / "p0_power_comb_smoke.cs"
            subprocess.run([str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001",
                            f"/out:{program}", str(production), str(KIT / "EplanSchematicDsl.Layout.cs"), str(fixture)],
                           check=True, timeout=60)
            subprocess.run([str(program)], check=True, cwd=directory, timeout=30)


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
