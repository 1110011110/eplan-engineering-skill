"""Offline C# 5 compliance, planning verification, and SDK build tests for v2.5 multi-zone heating builder."""

from __future__ import annotations

import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import unittest

from scripts import preflight_env


ROOT = Path(__file__).resolve().parents[1]
KIT = ROOT / "runtime" / "eplan-api-kit"
BUILDER_CS = KIT / "EplanSchematicDsl.HeatingZoneBuilder.cs"
LAYOUT_CS = KIT / "EplanSchematicDsl.Layout.cs"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")


def strip_csharp_comments_and_strings(source: str) -> str:
    pattern = re.compile(
        r'//[^\n]*|/\*.*?\*/|@"(?:""|[^"])*"|"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'',
        re.DOTALL,
    )
    return pattern.sub(lambda m: "\n" * m.group(0).count("\n"), source)


OFFLINE_HARNESS = r"""
using System;
using System.Globalization;
using System.Linq;
using D = EplanEngineering.Runtime.EplanSchematicDsl;

public static class HeatingZoneOfflineSmoke
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("Assertion failed: " + message);
    }

    static void Reject(Action action, string reason)
    {
        try
        {
            action();
        }
        catch (ArgumentException)
        {
            return;
        }
        throw new Exception("Invalid configuration was accepted: " + reason);
    }

    static D.HeatingZoneSpec MakeHeatingZone(int idx, D.HeatingPhaseMode phase, D.HeatingSwitchKind sw, D.TempSensorKind sensor, bool withFuse, bool withCt)
    {
        string id = "HZ" + idx.ToString("D2", CultureInfo.InvariantCulture);
        bool is3p = phase == D.HeatingPhaseMode.ThreePhase3P;
        string[] incoming = is3p
            ? new[] { "L1_H", "L2_H", "L3_H", "PE" }
            : (phase == D.HeatingPhaseMode.SinglePhase2P ? new[] { "L1_H", "L2_H", "PE" } : new[] { "L1_H", "N_H", "PE" });
        int termBase = (idx - 1) * 4 + 1;
        string[] outTerms = is3p
            ? new[] { termBase.ToString(CultureInfo.InvariantCulture), (termBase + 1).ToString(CultureInfo.InvariantCulture), (termBase + 2).ToString(CultureInfo.InvariantCulture), (termBase + 3).ToString(CultureInfo.InvariantCulture) }
            : new[] { termBase.ToString(CultureInfo.InvariantCulture), (termBase + 1).ToString(CultureInfo.InvariantCulture), (termBase + 2).ToString(CultureInfo.InvariantCulture) };

        var spec = new D.HeatingZoneSpec
        {
            ZoneId = id,
            ZoneName = idx.ToString(CultureInfo.InvariantCulture) + "# 温区",
            PowerKw = is3p ? 6.0 : 2.0,
            PhaseMode = phase,
            SwitchKind = sw,
            IncludePe = true,
            IncomingNets = incoming,
            BreakerTag = "=LINE+C1-120QF" + idx.ToString(CultureInfo.InvariantCulture),
            FuseTag = withFuse ? ("=LINE+C1-120FU" + idx.ToString(CultureInfo.InvariantCulture)) : null,
            SwitchTag = "=LINE+C1-120" + (sw == D.HeatingSwitchKind.SolidStateRelay ? "SSR" : (sw == D.HeatingSwitchKind.Contactor ? "KM" : "SCR")) + idx.ToString(CultureInfo.InvariantCulture),
            ControlCommandNet = id + "_CTRL",
            ControlCommonNet = "0V_HEAT",
            OutputStripTag = "=LINE+C1-120XT1",
            OutputTerminals = outTerms,
            CableTag = "=LINE+C1-120W" + idx.ToString(CultureInfo.InvariantCulture),
            CableType = is3p ? "AGR 4x4mm2" : "AGR 3x2.5mm2",
            CableLengthMeters = 5.5,
            HeaterTag = "=LINE+F1-120" + (is3p ? "JR" : "HE") + idx.ToString(CultureInfo.InvariantCulture),
            HeaterLocation = "F1",
            TempSensorKind = sensor
        };

        if (withCt)
        {
            spec.CurrentTransformerTag = "=LINE+C1-120TA" + idx.ToString(CultureInfo.InvariantCulture);
            spec.CurrentTransformerNets = new[] { id + "_CT_S1", id + "_CT_S2" };
            spec.CurrentTransformerTerminals = new[] { (idx * 2 - 1).ToString(CultureInfo.InvariantCulture), (idx * 2).ToString(CultureInfo.InvariantCulture) };
        }

        if (sensor == D.TempSensorKind.Pt100ThreeWire)
        {
            int sb = (idx - 1) * 3 + 1;
            spec.TempSensorTag = "=LINE+F1-120BT" + idx.ToString(CultureInfo.InvariantCulture);
            spec.TempSensorStripTag = "=LINE+C1-120XT2";
            spec.TempSensorTerminals = new[] { sb.ToString(CultureInfo.InvariantCulture), (sb + 1).ToString(CultureInfo.InvariantCulture), (sb + 2).ToString(CultureInfo.InvariantCulture) };
            spec.TempSensorNets = new[] { id + "_RTD_A", id + "_RTD_B1", id + "_RTD_B2" };
        }
        else if (sensor == D.TempSensorKind.Thermocouple)
        {
            int sb = (idx - 1) * 2 + 1;
            spec.TempSensorTag = "=LINE+F1-120BT" + idx.ToString(CultureInfo.InvariantCulture);
            spec.TempSensorStripTag = "=LINE+C1-120XT2";
            spec.TempSensorTerminals = new[] { sb.ToString(CultureInfo.InvariantCulture), (sb + 1).ToString(CultureInfo.InvariantCulture) };
            spec.TempSensorNets = new[] { id + "_TC_P", id + "_TC_N" };
        }
        return spec;
    }

    static void TestHeatingZonePaginationPositive()
    {
        var mixed16 = new D.HeatingZoneSpec[16];
        for (int i = 0; i < 8; i++)
            mixed16[i] = MakeHeatingZone(i + 1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Pt100ThreeWire, true, i % 2 == 0);
        for (int i = 8; i < 16; i++)
            mixed16[i] = MakeHeatingZone(i + 1, D.HeatingPhaseMode.ThreePhase3P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Thermocouple, true, true);

        var mixedPlan = D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig
        {
            StartPageNumber = 120,
            Zones = mixed16
        });

        Check(mixedPlan.TotalZones == 16, "mixed 16 zones");
        Check(mixedPlan.SinglePhaseZones == 8 && mixedPlan.ThreePhaseZones == 8, "8 single + 8 three-phase");
        Check(mixedPlan.TempSensorCount == 16 && mixedPlan.CurrentTransformerCount == 12, "sensor & CT counts");
        Check(mixedPlan.TotalPages >= 3 && mixedPlan.TotalPages <= 4, "16 mixed SSR zones split into 3-4 pages");
        Check(mixedPlan.Pages[0].PageCounter == "120", "first heating page /120");
        Check(mixedPlan.Pages.Sum(p => p.Columns.Length) == 16, "all 16 columns placed");

        foreach (var page in mixedPlan.Pages)
        {
            Check(page.Columns.Length >= 1 && page.Columns.Length <= 6, "page column count within bounds");
            for (int c = 0; c < page.Columns.Length; c++)
            {
                var col = page.Columns[c];
                Check(Math.Abs(col.ColumnX % mixedPlan.GridMm) < 1e-6, "AutoColumns X on grid");
                if (c > 0)
                    Check(col.ColumnX - page.Columns[c - 1].ColumnX >= col.RequiredPitchMm - 1e-6,
                        "column pitch respects RequiredPitchMm");
            }
        }

        var single16 = Enumerable.Range(1, 16)
            .Select(i => MakeHeatingZone(i, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Pt100ThreeWire, true, false))
            .ToArray();
        var single16Plan = D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = single16 });
        Check(single16Plan.TotalPages == 3, "16 single-phase zones split into 3 pages");
        Check(single16Plan.Pages.All(p => p.Columns.Length >= 4 && p.Columns.Length <= 6), "every page has 4-6 columns");

        var three16 = Enumerable.Range(1, 16)
            .Select(i => MakeHeatingZone(i, D.HeatingPhaseMode.ThreePhase3P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Thermocouple, true, true))
            .ToArray();
        var three16Plan = D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = three16 });
        Check(three16Plan.TotalPages == 4, "16 three-phase zones split into 4 pages");
        Check(three16Plan.Pages.All(p => p.Columns.Length == 4), "each 3P page has 4 columns");

        var zones24 = new D.HeatingZoneSpec[24];
        for (int i = 0; i < 24; i++)
        {
            var sw = (D.HeatingSwitchKind)(i % 3);
            var ph = (i % 2 == 0) ? D.HeatingPhaseMode.SinglePhase1P : D.HeatingPhaseMode.SinglePhase2P;
            zones24[i] = MakeHeatingZone(i + 1, ph, sw, D.TempSensorKind.None, true, false);
            if (sw == D.HeatingSwitchKind.ThyristorController)
                zones24[i].ThyristorAuxSupplyNets = new[] { "24V_AUX", "0V_AUX" };
        }
        var plan24 = D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = zones24 });
        Check(plan24.TotalZones == 24 && plan24.TotalPages == 4, "24 single-phase zones split into 4 pages");
        Check(plan24.Pages.All(p => p.Columns.Length == 6), "6 columns per page for 24 1P/2P zones");

        var single1 = D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig
        {
            Zones = new[] { MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.Contactor, D.TempSensorKind.Thermocouple, false, false) }
        });
        Check(single1.TotalPages == 1 && single1.Pages[0].Columns.Length == 1, "1 heating zone -> 1 page");
    }

    static void TestHeatingZoneNegativeGuards()
    {
        Reject(() => D.PlanHeatingZonePagination(null), "null heating config");

        var z = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Pt100ThreeWire, true, true);
        z.HeaterSymbol = "DC";
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z } }),
            "blank DC blackbox forbidden for heating resistor");

        z = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Pt100ThreeWire, true, false);
        z.TempSensorStripTag = z.OutputStripTag;
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z } }),
            "temperature sensor strip cannot reuse power OutputStripTag");

        z = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Pt100ThreeWire, true, false);
        z.TempSensorTerminals = new[] { "1", "2" };
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z } }),
            "3-wire PT100 requires 3 terminals");

        z = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Pt100ThreeWire, true, false);
        z.TempSensorNets = new[] { "HZ01_RTD_A", "HZ01_RTD_B", "HZ01_RTD_b" };
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z } }),
            "case-colliding PT100 interruption nets");

        z = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Thermocouple, true, false);
        z.TempSensorNets = new[] { "TC_P", "TC_N", "TC_X" };
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z } }),
            "2-wire thermocouple requires 2 nets");

        z = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.None, true, false);
        z.ControlCommonNet = z.ControlCommandNet;
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z } }),
            "control command and common nets must be distinct");

        z = MakeHeatingZone(1, D.HeatingPhaseMode.ThreePhase3P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.None, true, false);
        z.IncomingNets = new[] { "PE", "L2", "L3", "L1" };
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z } }),
            "PE placed in live phase conductor");

        z = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.None, true, false);
        z.ThyristorAuxSupplyNets = new[] { "24V", "0V" };
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z } }),
            "ThyristorAuxSupplyNets on non-thyristor switch");
    }

    public static int Main()
    {
        try
        {
            TestHeatingZonePaginationPositive();
            TestHeatingZoneNegativeGuards();
            Console.WriteLine("ALL_V25_HEATING_ZONE_CHECKS_PASSED");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL: " + ex.GetType().FullName + ": " + ex.Message);
            return 1;
        }
    }
}
"""


class HeatingZoneSourceComplianceTests(unittest.TestCase):
    def test_csharp5_syntax_compliance_and_native_symbols(self):
        self.assertTrue(BUILDER_CS.is_file(), f"Missing {BUILDER_CS}")
        raw = BUILDER_CS.read_text(encoding="utf-8")
        cleaned = strip_csharp_comments_and_strings(raw)

        self.assertIsNone(re.search(r'\$@?"', raw), "C# 6 string interpolation is forbidden.")
        self.assertIsNone(re.search(r"\?\.", cleaned), "C# 6 null-conditional operator is forbidden.")
        self.assertIsNone(re.search(r"\?\[", cleaned), "C# 6 null-conditional indexer is forbidden.")
        self.assertIsNone(re.search(r"\bnameof\s*\(", cleaned), "C# 6 nameof(...) is forbidden.")
        self.assertIsNone(re.search(r"\busing\s+static\b", cleaned), "C# 6 using static is forbidden.")
        self.assertIsNone(re.search(r"\{\s*get;\s*(?:private\s+)?set;\s*\}\s*=", cleaned),
                          "C# 6 auto-property initializer is forbidden.")
        self.assertIsNone(re.search(r"\?\?=", cleaned), "C# 8 null-coalescing assignment is forbidden.")
        self.assertIsNone(re.search(r"\bout\s+var\b", cleaned), "C# 7 inline out var is forbidden.")
        self.assertIsNone(
            re.search(r"^\s*(?:public|private|internal|protected)\s+[^\n;{}]*=>", cleaned, re.MULTILINE),
            "C# 6 expression-bodied member is forbidden.",
        )

        for token in (
            "PlanHeatingZonePagination",
            "BuildHeatingZonePages",
            "HeatingZoneBatchConfig",
            "HeatingSwitchKind",
            "SolidStateRelay",
            "Contactor",
            "ThyristorController",
            "Pt100ThreeWire",
            "Thermocouple",
        ):
            self.assertIn(token, raw, f"Expected public API symbol missing: {token}")

        start = raw.index("private static void PlaceHeatingLoad(")
        end = raw.index("\n        }\n", start)
        heater_body = raw[start:end]
        self.assertNotIn("AddDeviceBox(", heater_body, "Heater load must not use AddDeviceBox.")
        self.assertIn("IEC_symbol", heater_body, "Heater load must use native IEC_symbol.")
        self.assertIn("ResolveNativeIecVariant(", heater_body)


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class HeatingZoneOfflineCompileTests(unittest.TestCase):
    def test_offline_heating_planning_harness(self):
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            harness = directory / "HeatingZoneOfflineSmoke.cs"
            program = directory / "HeatingZoneOfflineSmoke.exe"
            harness.write_text(OFFLINE_HARNESS, encoding="utf-8")

            compile_res = subprocess.run(
                [
                    str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001",
                    "/define:EPLAN_PLANNING_ONLY", "/target:exe", f"/out:{program}",
                    str(LAYOUT_CS), str(BUILDER_CS), str(harness),
                ],
                capture_output=True, text=True, errors="replace", timeout=60,
            )
            self.assertEqual(compile_res.returncode, 0, compile_res.stdout + compile_res.stderr)

            run_res = subprocess.run(
                [str(program)],
                capture_output=True, text=True, errors="replace", cwd=directory, timeout=30,
            )
            self.assertEqual(run_res.returncode, 0, run_res.stdout + run_res.stderr)
            self.assertIn("ALL_V25_HEATING_ZONE_CHECKS_PASSED", run_res.stdout)


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and .NET Framework C# 5 compiler")
class HeatingZoneSdkBuildTests(unittest.TestCase):
    def test_compile_full_kit_and_api_contract_against_installed_eplan_sdks(self):
        hints = preflight_env.registry_paths()
        roots = preflight_env.installation_roots(hints)
        tested = 0
        for year in ("2025", "2027"):
            candidates = preflight_env.find_platforms(year, hints, roots)
            if not candidates:
                continue
            tested += 1
            version, platform_bin = candidates[0]
            with self.subTest(year=year, version=version):
                with tempfile.TemporaryDirectory() as tmp:
                    out_dir = Path(tmp)
                    build_res = subprocess.run(
                        [
                            POWERSHELL, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                            "-File", str(KIT / "build.ps1"),
                            "-PlatformBin", str(platform_bin),
                            "-OutputDir", str(out_dir),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=120,
                    )
                    log = build_res.stdout + build_res.stderr
                    self.assertEqual(build_res.returncode, 0, f"{version}: {log}")
                    self.assertNotRegex(log, r"\bCS\d{4,}\s*:", f"{version} warnings/errors: {log}")

                    contract = out_dir / "V25HeatingZoneContract.cs"
                    contract.write_text(
                        "using Eplan.EplApi.DataModel;\n"
                        "using EplanEngineering.Runtime;\n"
                        "using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
                        "public static class V25HeatingZoneContract {\n"
                        "    public static D.HeatingZonePaginationPlan P(D.HeatingZoneBatchConfig c) { return D.PlanHeatingZonePagination(c); }\n"
                        "    public static D.HeatingZoneBuildResult B1(Project p, D.HeatingZoneBatchConfig c) { return D.BuildHeatingZonePages(p, c); }\n"
                        "    public static D.HeatingZoneBuildResult B2(Project p, D.HeatingZoneBatchConfig c, EplanApiToolkit.CableCoreMap m) { return D.BuildHeatingZonePages(p, c, m); }\n"
                        "}\n",
                        encoding="utf-8",
                    )
                    refs = [
                        out_dir / "EplanApiRuntime.dll",
                        platform_bin / "Eplan.EplApi.Baseu.dll",
                        platform_bin / "Eplan.EplApi.DataModelu.dll",
                    ]
                    contract_res = subprocess.run(
                        [
                            str(CSC), "/nologo", "/target:library", "/langversion:5", "/warnaserror+",
                            "/codepage:65001", f"/out:{out_dir / 'Contract.dll'}",
                            *(f"/reference:{r}" for r in refs), str(contract),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=60,
                    )
                    self.assertEqual(contract_res.returncode, 0, contract_res.stdout + contract_res.stderr)
        if tested == 0:
            self.skipTest("No local EPLAN 2025/2027 SDK installations detected.")


if __name__ == "__main__":
    unittest.main()
