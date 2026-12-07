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
            int sb = (idx - 1) * 3 + 1;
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

        // v2.7.0 cross-page / cross-zone duplicate breaker, fuse, CT, sensor, and strip:terminal guards
        var z1 = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Pt100ThreeWire, true, true);
        var z2 = MakeHeatingZone(2, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Pt100ThreeWire, true, true);
        z2.BreakerTag = z1.BreakerTag;
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z1, z2 } }),
            "duplicate BreakerTag across zones");

        z1 = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.None, true, false);
        z2 = MakeHeatingZone(2, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.None, true, false);
        z2.FuseTag = z1.FuseTag;
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z1, z2 } }),
            "duplicate FuseTag across zones");

        z1 = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.None, false, false);
        z2 = MakeHeatingZone(2, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.None, false, false);
        z2.OutputTerminals[0] = z1.OutputTerminals[0];
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z1, z2 } }),
            "duplicate OutputStripTag:Terminal across zones");

        z1 = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Thermocouple, false, false);
        z2 = MakeHeatingZone(2, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.Thermocouple, false, false);
        z2.TempSensorTerminals[0] = z1.TempSensorTerminals[0];
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z1, z2 } }),
            "duplicate TempSensorStripTag:Terminal across zones");

        z1 = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.None, false, true);
        z2 = MakeHeatingZone(2, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.None, false, true);
        z1.CurrentTransformerStripTag = "=LINE+C1-120XT_CT";
        z2.CurrentTransformerStripTag = "=LINE+C1-120XT_CT";
        z2.CurrentTransformerTerminals[0] = z1.CurrentTransformerTerminals[0];
        Reject(() => D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { z1, z2 } }),
            "duplicate CurrentTransformerStripTag:Terminal across zones");

        // Tightened PlannerIsProtectiveName: PE_SENSOR / PEN_UP must NOT be rejected as protective earth!
        var nonPe = MakeHeatingZone(1, D.HeatingPhaseMode.SinglePhase1P, D.HeatingSwitchKind.SolidStateRelay, D.TempSensorKind.None, false, false);
        nonPe.IncomingNets = new[] { "PE_SENSOR", "PEN_UP", "PE" };
        var nonPePlan = D.PlanHeatingZonePagination(new D.HeatingZoneBatchConfig { Zones = new[] { nonPe } });
        Check(nonPePlan.TotalZones == 1, "PE_SENSOR and PEN_UP accepted as non-PE incoming nets");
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

    def test_v27_heating_builder_fa2_delta_ct_cables_and_strips(self):
        runtime_harness = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using EplanEngineering.Runtime;
using D = EplanEngineering.Runtime.EplanSchematicDsl;

namespace Eplan.EplApi.Base
{
    public struct PointD { public double X, Y; public PointD(double x, double y) { X = x; Y = y; } }
}
namespace Eplan.EplApi.DataModel.MasterData
{
    public class SymbolVariant
    {
        public string SymbolName;
        public int VariantNr;
        public PinBase[] ConnectionPoints = new PinBase[0];
    }
    public class Symbol
    {
        public string Name;
        public SymbolVariant[] Variants = new SymbolVariant[0];
    }
    public class SymbolLibrary
    {
        public string Name;
        public Symbol[] Symbols = new Symbol[0];
    }
}
namespace Eplan.EplApi.DataModel
{
    public static class DocumentTypeManager { public enum DocumentType { Circuit } }
    public class PinBase
    {
        public enum Directions { Up, Down, Left, Right }
        public PointD Location;
        public Directions Direction;
        public PinBase(double x, double y, Directions d) { Location = new PointD(x, y); Direction = d; }
    }
    public class FunctionPropertyBag
    {
        public readonly Dictionary<int, string> FUNC_CONNECTIONDESIGNATION = new Dictionary<int, string>();
    }
    public class SymbolReference
    {
        public string Name, Symbol, Description;
        public int Variant;
        public PointD Location;
    }
    public class Function : SymbolReference
    {
        public PinBase[] Pins = new PinBase[0];
        public bool IsMainFunction;
        public readonly FunctionPropertyBag Properties = new FunctionPropertyBag();
    }
    public class LocationBox : Function { public PointD BottomLeft, TopRight; }
    public class Page
    {
        public Project Project;
        public string Counter, Title;
        public readonly List<SymbolReference> Placed = new List<SymbolReference>();
        public readonly List<Tuple<PointD, D.TeeStem>> Tees = new List<Tuple<PointD, D.TeeStem>>();
        public readonly List<Tuple<string, PointD, double>> Labels = new List<Tuple<string, PointD, double>>();
        public readonly List<D.CableCrossingSpec> CableSpecs = new List<D.CableCrossingSpec>();
        public readonly List<Tuple<string, int, string>> FinalizedStrips = new List<Tuple<string, int, string>>();
    }
    public class Project
    {
        public readonly List<SymbolLibrary> SymbolLibraries = new List<SymbolLibrary>();
        public readonly List<Page> Pages = new List<Page>();
    }
}
namespace Eplan.EplApi.DataModel.EObjects
{
    public class Terminal : Function { public D.TerminalKind Kind; }
    public class TerminalStrip : Function { }
    public class BoxedDevice : Function { public PointD BottomLeft, TopRight; }
    public class Cable : Function { public int WireCount; }
    public class InterruptionPoint : SymbolReference { public bool IsStarSource; }
    public class ConnectionDefinitionPoint : Function { }
}
namespace EplanEngineering.Runtime
{
    public static class EplanApiToolkit
    {
        public sealed class CableCoreMap
        {
            public readonly List<Tuple<string, string>> Recorded = new List<Tuple<string, string>>();
            public void Add(ConnectionDefinitionPoint p, string core) { Recorded.Add(Tuple.Create(p.Name, core)); }
        }
    }
    public static partial class EplanSchematicDsl
    {
        public enum TeeStem { Down, Right, Up, Left }
        public enum TerminalKind { FeedThrough, ProtectiveEarth, Neutral }
        public sealed class CircuitBlockResult
        {
            public readonly List<Function> Functions = new List<Function>();
            public readonly List<Terminal> Terminals = new List<Terminal>();
            public readonly List<Cable> Cables = new List<Cable>();
            public readonly List<InterruptionPoint> Interruptions = new List<InterruptionPoint>();
            public readonly Dictionary<string, PointD> Ports = new Dictionary<string, PointD>(StringComparer.Ordinal);
        }
        public sealed class CableCoreCrossing
        {
            public CableCoreCrossing() { }
            public CableCoreCrossing(PointD loc, string core) { Location = loc; CoreId = core; }
            public PointD Location { get; set; }
            public string CoreId { get; set; }
        }
        public sealed class CableCrossingSpec
        {
            public string FullTag { get; set; }
            public PointD Start { get; set; }
            public PointD End { get; set; }
            public bool IsMain { get; set; }
            public string CableType { get; set; }
            public string Length { get; set; }
            public int WireCount { get; set; }
            public string Description { get; set; }
            public string PartNumber { get; set; }
            public List<CableCoreCrossing> Crossings { get; set; }
            public EplanApiToolkit.CableCoreMap CoreMap { get; set; }
        }
        internal static double EstimateTextWidthMm(string text, double h)
        {
            if (String.IsNullOrEmpty(text) || !(h > 0)) return 0.0;
            double maxW = 0.0;
            foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
            {
                double w = 0.0;
                for (int i = 0; i < line.Length; i++) w += (line[i] >= '\u4E00' ? 1.45 : 0.78) * h;
                if (w > maxW) maxW = w;
            }
            return maxW;
        }
        internal static string WrapTextToWidth(string text, double maxW, double h, int maxLines = 3)
        {
            if (String.IsNullOrEmpty(text) || EstimateTextWidthMm(text, h) <= maxW) return text ?? "";
            var lines = new List<string>();
            string cur = ""; double cw = 0;
            for (int i = 0; i < text.Length; i++)
            {
                double step = (text[i] >= '\u4E00' ? 1.45 : 0.78) * h;
                if (cur.Length > 0 && cw + step > maxW && lines.Count < maxLines - 1) { lines.Add(cur); cur = ""; cw = 0; }
                cur += text[i]; cw += step;
            }
            if (cur.Length > 0) lines.Add(cur);
            return String.Join("\n", lines.ToArray());
        }
        internal static double FitTextHeightMm(string text, double maxW, double prefH, double minH = 1.2)
        {
            double w = EstimateTextWidthMm(text, prefH);
            if (w <= maxW || w <= 0) return prefH;
            return Math.Max(minH, Math.Min(prefH, prefH * (maxW / w)));
        }
        public static Page CreatePage(Project proj, string plant, string loc, string counter, string title,
            DocumentTypeManager.DocumentType type, string frame, double scale)
        {
            var p = new Page { Project = proj, Counter = counter, Title = title };
            proj.Pages.Add(p);
            return p;
        }
        public static void AddZoneLabel(Page p, string text, PointD at, double h = 1.6) { p.Labels.Add(Tuple.Create(text, at, h)); }
        public static Function AddBreaker(Page p, string tag, PointD origin, int poles, string part, string desc, string[] pins, bool pendingArticle = false)
        {
            double pitch = poles == 2 ? 16.0 : 8.0; // Realistic EPLAN IEC FA2 = 16 mm pitch, FA3 = 8 mm pitch!
            var list = new List<PinBase>();
            for (int i = 0; i < poles; i++)
            {
                list.Add(new PinBase(i * pitch, 4, PinBase.Directions.Up));
                list.Add(new PinBase(i * pitch, -4, PinBase.Directions.Down));
            }
            var fn = new Function { Name = tag, Symbol = "FA" + poles, Location = origin, Description = desc, Pins = list.ToArray(), IsMainFunction = true };
            p.Placed.Add(fn);
            return fn;
        }
        private static void NamePowerBreakerPoles(Function brk, int poles, string[] pins, out int[] up, out int[] down)
        {
            up = Enumerable.Range(0, brk.Pins.Length).Where(i => brk.Pins[i].Direction == PinBase.Directions.Up).OrderBy(i => brk.Pins[i].Location.X).ToArray();
            down = Enumerable.Range(0, brk.Pins.Length).Where(i => brk.Pins[i].Direction == PinBase.Directions.Down).OrderBy(i => brk.Pins[i].Location.X).ToArray();
            for (int i = 0; i < poles; i++)
            {
                brk.Properties.FUNC_CONNECTIONDESIGNATION[up[i] + 1] = pins[2 * i];
                brk.Properties.FUNC_CONNECTIONDESIGNATION[down[i] + 1] = pins[2 * i + 1];
            }
        }
        private static PointD BlockPin(Function fn, int idx) { return new PointD(fn.Location.X + fn.Pins[idx].Location.X, fn.Location.Y + fn.Pins[idx].Location.Y); }
        private static int[] SafetyMotorDirectionPins(Function fn, PinBase.Directions dir, int count)
        { return Enumerable.Range(0, count).Where(i => fn.Pins[i].Direction == dir).OrderBy(i => BlockPin(fn, i).X).ToArray(); }
        private static void SafetyMotorAlign(Function fn, int idx, PointD target)
        { var a = BlockPin(fn, idx); fn.Location = new PointD(fn.Location.X + target.X - a.X, fn.Location.Y + target.Y - a.Y); }
        private static void SafetyMotorVertical(Function fn, string[] pins, PointD upper)
        {
            int u = SafetyMotorDirectionPins(fn, PinBase.Directions.Up, 2).Single();
            int d = SafetyMotorDirectionPins(fn, PinBase.Directions.Down, 2).Single();
            fn.Properties.FUNC_CONNECTIONDESIGNATION[u + 1] = pins[0];
            fn.Properties.FUNC_CONNECTIONDESIGNATION[d + 1] = pins[1];
            SafetyMotorAlign(fn, u, upper);
        }
        private static void SafetyMotorReference(Page p, CircuitBlockResult r, string role, string net, PointD pos, bool up, bool star)
        {
            var ip = new InterruptionPoint { Name = net, Location = pos, Symbol = up ? "UP" : "DOWN", IsStarSource = star };
            p.Placed.Add(ip);
            r.Interruptions.Add(ip);
            r.Ports[role] = pos;
        }
        private static Function SafetyBoxPin(Page p, CircuitBlockResult r, string tag, string pin, PointD pos, bool top)
        {
            var fn = new Function { Name = tag, Symbol = "DCP", Location = pos, Pins = new[] { new PinBase(0, 0, top ? PinBase.Directions.Up : PinBase.Directions.Down) } };
            fn.Properties.FUNC_CONNECTIONDESIGNATION[1] = pin;
            p.Placed.Add(fn);
            r.Functions.Add(fn);
            return fn;
        }
        private static void BlockCorner(Page p, PointD prev, PointD corner, PointD next)
        { p.Placed.Add(new SymbolReference { Symbol = "CO", Location = corner }); }
        public static void AddCorner(Page p, PointD at, bool right, bool up)
        { p.Placed.Add(new SymbolReference { Symbol = "CO", Location = at }); }
        public static void AddTee(Page p, PointD at, TeeStem stem) { p.Tees.Add(Tuple.Create(at, stem)); }
        public static void ArrangeLeftLabels(Function fn, double x, double y) { }
        internal static void MarkPending(Function fn, string desc, PointD offset) { }
        public static BoxedDevice AddDeviceBox(Page p, string tag, PointD bl, PointD tr, string desc, string part)
        { var b = new BoxedDevice { Name = tag, Symbol = "DC", Location = bl, BottomLeft = bl, TopRight = tr, Description = desc }; p.Placed.Add(b); return b; }
        public static LocationBox AddLocationBox(Page p, string plant, string loc, PointD bl, PointD tr, string caption)
        { var b = new LocationBox { Name = "=" + plant + "+" + loc, BottomLeft = bl, TopRight = tr, Location = bl, Description = caption }; p.Placed.Add(b); return b; }
        public static Function AddCoil(Page p, string tag, PointD at, string desc, string part)
        {
            var fn = new Function { Name = tag, Symbol = "K", Location = at, Description = desc, Pins = new[] { new PinBase(0, 4, PinBase.Directions.Up), new PinBase(0, -4, PinBase.Directions.Down) } };
            p.Placed.Add(fn); return fn;
        }
        public static Terminal AddTerminal(Page p, string strip, string num, PointD at, TerminalKind kind)
        {
            var t = new Terminal { Name = strip + ":" + num, Symbol = kind == TerminalKind.ProtectiveEarth ? "X2_PE" : "X2_NB", Location = at, Kind = kind, Pins = new[] { new PinBase(0, 2, PinBase.Directions.Up), new PinBase(0, -2, PinBase.Directions.Down) } };
            p.Placed.Add(t); return t;
        }
        public static Function PlaceDevice(Page p, string tag, string lib, string sym, int variant, PointD at,
            string description = null, string partNumber = null, string[] pins = null, bool main = true, bool pendingArticle = false)
        {
            var symDef = p.Project.SymbolLibraries.SelectMany(l => l.Symbols).First(s => s.Name == sym);
            var vDef = symDef.Variants.First(v => v.VariantNr == variant);
            var fn = new Function { Name = tag, Symbol = sym, Variant = variant, Location = at, Description = description, IsMainFunction = main, Pins = vDef.ConnectionPoints };
            p.Placed.Add(fn); return fn;
        }
        public static Cable AddCableWithCores(Page p, CableCrossingSpec spec)
        {
            p.CableSpecs.Add(spec);
            var c = new Cable { Name = spec.FullTag, Symbol = "CABDL", Location = spec.Start, WireCount = spec.WireCount };
            p.Placed.Add(c);
            return c;
        }
        public static TerminalStrip FinalizeTerminalStrip(Page p, string stripTag, IEnumerable<Terminal> terms,
            string feedPart, string neutralPart, string earthPart, string desc)
        {
            var list = terms.ToArray();
            p.FinalizedStrips.Add(Tuple.Create(stripTag, list.Length, desc ?? ""));
            var s = new TerminalStrip { Name = stripTag, Symbol = "TDEF", Description = desc };
            p.Placed.Add(s); return s;
        }
    }
}

public static class V27HeatingRuntimeSmoke
{
    static void Check(bool cond, string msg) { if (!cond) throw new Exception("FAIL: " + msg); }
    static Symbol Make2Pin(string name)
    {
        return new Symbol { Name = name, Variants = new[] { new SymbolVariant { SymbolName = name, VariantNr = 0, ConnectionPoints = new[] { new PinBase(0, 4, PinBase.Directions.Up), new PinBase(0, -4, PinBase.Directions.Down) } } } };
    }
    static Symbol MakeMultiPin(string name, int poles, double pitch)
    {
        var pts = new List<PinBase>();
        for (int i = 0; i < poles; i++) { pts.Add(new PinBase(i * pitch, 4, PinBase.Directions.Up)); pts.Add(new PinBase(i * pitch, -4, PinBase.Directions.Down)); }
        return new Symbol { Name = name, Variants = new[] { new SymbolVariant { SymbolName = name, VariantNr = 0, ConnectionPoints = pts.ToArray() } } };
    }
    public static int Main()
    {
        try
        {
            return Run();
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.GetType().Name + ": " + ex.Message);
            return 1;
        }
    }
    static int Run()
    {
        var proj = new Project();
        proj.SymbolLibraries.Add(new SymbolLibrary
        {
            Name = "IEC_symbol",
            Symbols = new[]
            {
                Make2Pin("F1"), MakeMultiPin("F2", 2, 8.0), MakeMultiPin("F3", 3, 8.0),
                Make2Pin("S"), MakeMultiPin("SL2", 2, 8.0), MakeMultiPin("SL3", 3, 8.0),
                Make2Pin("RE"), Make2Pin("RT"), Make2Pin("BT"), Make2Pin("LSW1"), Make2Pin("W1")
            }
        });

        // Zone 1: SinglePhase2P with FA2 (16 mm pole pitch!) + Fuse + SSR + PE + Thyristor-free + Long CJK name
        var z2p = new D.HeatingZoneSpec
        {
            ZoneId = "HZ01", ZoneName = "超长中文第一主加热温区名称测试验证自动折行不会裁剪超出左侧图框边界并且保持清晰可读", PowerKw = 3.5,
            PhaseMode = D.HeatingPhaseMode.SinglePhase2P, SwitchKind = D.HeatingSwitchKind.SolidStateRelay,
            IncludePe = true, IncomingNets = new[] { "1L1", "1L2", "PE" },
            BreakerTag = "=P1+C1-120QF1", FuseTag = "=P1+C1-120FU1", SwitchTag = "=P1+C1-120SSR1",
            ControlCommandNet = "HZ01_CMD", ControlCommonNet = "0V_H",
            OutputStripTag = "=P1+C1-120XT1", OutputTerminals = new[] { "1", "2", "PE1" },
            CableTag = "=P1+C1-120W1", CableType = "AGR 3G2.5",
            HeaterTag = "=P1+F1-120HE1", HeaterLocation = "F1"
        };
        // Zone 2: ThreePhase3P Delta + ThyristorController + AuxSupply + CT + PT100 (with TempSensorCableTag)
        var zDelta = new D.HeatingZoneSpec
        {
            ZoneId = "HZ02", ZoneName = "角形加热温区", PowerKw = 12.0,
            PhaseMode = D.HeatingPhaseMode.ThreePhase3P, ThreePhaseWiring = D.ThreePhaseHeaterWiring.Delta,
            SwitchKind = D.HeatingSwitchKind.ThyristorController, IncludePe = true,
            IncomingNets = new[] { "1L1", "1L2", "1L3", "PE" },
            BreakerTag = "=P1+C1-120QF2", SwitchTag = "=P1+C1-120SCR2",
            ControlCommandNet = "HZ02_AO", ControlCommonNet = "0V_AO",
            ThyristorAuxSupplyNets = new[] { "24V_SCR", "0V_SCR" },
            CurrentTransformerTag = "=P1+C1-120TA2", CurrentTransformerStripTag = "=P1+C1-120XT_TA",
            CurrentTransformerTerminals = new[] { "1", "2" }, CurrentTransformerNets = new[] { "HZ02_I1", "HZ02_I2" },
            OutputStripTag = "=P1+C1-120XT1", OutputTerminals = new[] { "3", "4", "5", "PE2" },
            CableTag = "=P1+C1-120W2", CableType = "AGR 4G6",
            HeaterTag = "=P1+F1-120JR2", HeaterLocation = "F1",
            TempSensorKind = D.TempSensorKind.Pt100ThreeWire, TempSensorTag = "=P1+F1-120BT2",
            TempSensorStripTag = "=P1+C1-120XT2", TempSensorTerminals = new[] { "1", "2", "3" },
            TempSensorNets = new[] { "HZ02_A", "HZ02_B", "HZ02_B2" }, TempSensorCableTag = "=P1+C1-120W2T"
        };
        // Zone 3: ThreePhase3P Star for direct comparison against Delta
        var zStar = new D.HeatingZoneSpec
        {
            ZoneId = "HZ03", ZoneName = "星形加热温区", PowerKw = 9.0,
            PhaseMode = D.HeatingPhaseMode.ThreePhase3P, ThreePhaseWiring = D.ThreePhaseHeaterWiring.Star,
            SwitchKind = D.HeatingSwitchKind.Contactor, IncludePe = true,
            IncomingNets = new[] { "1L1", "1L2", "1L3", "PE" },
            BreakerTag = "=P1+C1-120QF3", SwitchTag = "=P1+C1-120KM3",
            ControlCommandNet = "HZ03_CMD", ControlCommonNet = "0V_H",
            OutputStripTag = "=P1+C1-120XT1", OutputTerminals = new[] { "6", "7", "8", "PE3" },
            CableTag = "=P1+C1-120W3", CableType = "AGR 4G4",
            HeaterTag = "=P1+F1-120JR3", HeaterLocation = "F1"
        };

        var cfg = new D.HeatingZoneBatchConfig
        {
            Plant = "P1", CabinetLocation = "C1", StartPageNumber = 120,
            Zones = new[] { z2p, zDelta, zStar }
        };
        var res = D.BuildHeatingZonePages(proj, cfg);
        Check(res.Pages.Count == 1, "3 zones fit on 1 page");
        var page = res.Pages[0];
        var r2p = res.ZoneResults[0];
        var rDelta = res.ZoneResults[1];
        var rStar = res.ZoneResults[2];

        // 1. FA2 2P breaker pole-2-to-PE short fix:
        //    pole 0 at X, pole 1 at X+16, PE at X+24 (NOT X+16!)
        double p0X = r2p.Ports["in.1L1"].X;
        double p1X = r2p.Ports["in.1L2"].X;
        double peX = r2p.Ports["in.PE"].X;
        Check(Math.Abs((p1X - p0X) - 16.0) < 0.01, "FA2 pole 2 aligned at +16 mm, got " + (p1X - p0X));
        Check(peX >= p1X + 8.0 - 0.01, "PE lane sits strictly right of FA2 pole 2 (zero short!), got PE-P1=" + (peX - p1X));
        // 8 mm F2/SL2 mismatched with 16 mm FA2 -> must place 2 single-pole F1 and 2 single-pole S elements at p0X & p1X!
        var z2pFuses = r2p.Functions.Where(f => f.Name == z2p.FuseTag).ToArray();
        Check(z2pFuses.Length == 2 && Math.Abs(z2pFuses[0].Location.X - p0X) < 0.01 && Math.Abs(z2pFuses[1].Location.X - p1X) < 0.01,
            "2P fuse on 16 mm FA2 lanes uses two single-pole elements aligned to exact FA2 pole Xs");

        // 2. True ThreePhaseHeaterWiring.Delta vs Star:
        var leftTees = page.Tees.Where(t => t.Item2 == D.TeeStem.Left).ToArray();
        var upTees = page.Tees.Where(t => t.Item2 == D.TeeStem.Up).ToArray();
        Check(leftTees.Length == 3, "Delta 3-phase heater places 3 distinct TeeStem.Left phase bridges (U-V, V-W, W-U), got " + leftTees.Length);
        Check(upTees.Length >= 2, "Star heater + PT100 compensation loop place TeeStem.Up bridges");
        var deltaHeaters = rDelta.Functions.Where(f => f.Name == zDelta.HeaterTag && f.Symbol == "RE").ToArray();
        Check(deltaHeaters.Length == 3 && deltaHeaters[0].Properties.FUNC_CONNECTIONDESIGNATION[1] == "U1" &&
              deltaHeaters[0].Properties.FUNC_CONNECTIONDESIGNATION[2] == "U2",
            "Delta heater elements receive U1/U2, V1/V2, W1/W2 terminal designations");

        // 3. CT dedicated offset X lane: strictly right of Thyristor aux IPs AND PT100 sensor IPs (zero vertical collision!)
        double thyAuxMaxX = Math.Max(rDelta.Ports["thyristor.aux.0"].X, rDelta.Ports["thyristor.aux.1"].X);
        double pt100MaxX = rDelta.Ports["sensor.HZ02.2"].X;
        double ct0X = rDelta.Ports["ct.0"].X;
        double ct1X = rDelta.Ports["ct.1"].X;
        Check(ct0X > thyAuxMaxX && ct0X > pt100MaxX,
            "CT terminal X (" + ct0X + ") must sit strictly right of Thyristor aux (" + thyAuxMaxX + ") and PT100 (" + pt100MaxX + ")");
        Check(Math.Abs((ct1X - ct0X) - 4.0) < 0.01, "CT secondary pair separated by 4 mm grid lane");
        var ctFuncs = rDelta.Functions.Where(f => f.Name == zDelta.CurrentTransformerTag).ToArray();
        Check(ctFuncs.Length == 2, "2-pin primary CT places linked secondary winding element wired orthogonally to CT terminals");

        // 4. AddCableWithCores & FinalizeTerminalStrip verification:
        Check(page.CableSpecs.Count == 4, "3 power cables + 1 temp sensor cable routed through AddCableWithCores, got " + page.CableSpecs.Count);
        Check(page.CableSpecs.Any(s => s.FullTag == zDelta.TempSensorCableTag && s.Crossings.Count == 3),
            "Temp sensor cable routed through AddCableWithCores with 3 crossings");
        Check(page.FinalizedStrips.Any(s => s.Item1 == "=P1+C1-120XT1" && s.Item2 == 11),
            "OutputStripTag finalized with all 11 power terminals on page");
        Check(page.FinalizedStrips.Any(s => s.Item1 == "=P1+C1-120XT_TA" && s.Item2 == 2),
            "CT strip finalized with 2 terminals");
        Check(page.FinalizedStrips.Any(s => s.Item1 == "=P1+C1-120XT2" && s.Item2 == 3),
            "TempSensor strip finalized with 3 terminals");

        // 5. Left-frame clipping guard:
        Check(page.Labels.All(l => l.Item2.X >= cfg.AreaLeft + 2.0 - 0.01), "All column header banners stay inside AreaLeft + 2 mm");
        Check(res.LocationBoxes.All(b => b.BottomLeft.X >= cfg.AreaLeft + 2.0 - 0.01), "All LocationBoxes stay inside AreaLeft + 2 mm");
        var z2pBrk = r2p.Functions.Single(f => f.Name == z2p.BreakerTag);
        Check(z2pBrk.Description.Contains("\n"), "Long column-0 breaker description wrapped to prevent left-frame clipping");

        Console.WriteLine("ALL_V27_HEATING_RUNTIME_CHECKS_PASSED");
        return 0;
    }
}
"""
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            harness = directory / "V27HeatingRuntimeSmoke.cs"
            program = directory / "V27HeatingRuntimeSmoke.exe"
            harness.write_text(runtime_harness, encoding="utf-8")

            compile_res = subprocess.run(
                [
                    str(CSC), "/nologo", "/langversion:5", "/warn:4", "/warnaserror+", "/codepage:65001",
                    "/target:exe", f"/out:{program}",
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
            self.assertIn("ALL_V27_HEATING_RUNTIME_CHECKS_PASSED", run_res.stdout)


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
