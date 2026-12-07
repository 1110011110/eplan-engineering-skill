"""Offline C# 5, pure-algorithm, and multi-version SDK build tests for v2.5 InterCabinetAndOverview DSL."""

from __future__ import annotations

import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import unittest

from scripts import preflight_env, privacy_audit


ROOT = Path(__file__).resolve().parents[1]
KIT = ROOT / "runtime" / "eplan-api-kit"
INTERCAB_CS = KIT / "EplanSchematicDsl.InterCabinetAndOverview.cs"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")

CS_TOKENS = re.compile(
    r'''(?P<comment>//[^\n]*|/\*.*?\*/)
        |(?P<interp>(?:\$@"|@\$")(?:[^"]|"")*"|\$"(?:\\.|[^"\\])*")
        |(?P<string>@"(?:[^"]|"")*"|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*')''',
    re.S | re.X,
)


def strip_comments_and_strings(source: str) -> str:
    def _mask(match):
        token = match.group(0)
        return re.sub(r"[^\n]", " ", token)

    return CS_TOKENS.sub(_mask, source)


def find_interpolated_strings(source: str) -> list[str]:
    return [m.group("interp") for m in CS_TOKENS.finditer(source) if m.group("interp")]


def extract_pure_offline_region(path: Path) -> str:
    text = path.read_text(encoding="utf-8-sig")
    match = re.search(r"#region PureOfflineLogic\s*(.*?)#endregion", text, re.S)
    if not match:
        raise AssertionError(f"Missing #region PureOfflineLogic in {path.name}")
    return match.group(1)


OFFLINE_HARNESS = r"""
using System;
using System.Collections.Generic;
using System.Linq;
using EplanEngineering.Runtime;
using Dsl = EplanEngineering.Runtime.EplanSchematicDsl;

public static class V25InterCabinetOfflineSmoke
{
    static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception("Assertion failed: " + message);
    }

    static void Reject<TException>(Action action, string label) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new Exception("Expected " + typeof(TException).Name + " for: " + label);
    }

    static void TestInterCabinetFeederPlanning()
    {
        var batch = new InterCabinetFeedBatchSpec
        {
            DefaultPlant = "LINE01",
            DefaultSourceCabinet = "c01",
            SourcePageCounter = "12",
            Feeds = new[]
            {
                new InterCabinetFeedSpec
                {
                    FeedId = "PWR_C02",
                    Kind = InterCabinetFeedKind.Power,
                    TargetCabinet = "c02",
                    TargetPageCounter = "10",
                    CableType = "5G6",
                    CableLength = "12 m"
                },
                new InterCabinetFeedSpec
                {
                    FeedId = "CTRL_C02",
                    Kind = InterCabinetFeedKind.Control,
                    TargetCabinet = "c02",
                    TargetPageCounter = "20",
                    Conductors = new[] { "24V", "0V" }
                },
                new InterCabinetFeedSpec
                {
                    FeedId = "NET_C03",
                    Kind = InterCabinetFeedKind.Network,
                    TargetCabinet = "c03",
                    TargetPageCounter = "105"
                }
            }
        };

        var pairs = Dsl.PlanInterCabinetFeederPairs(batch);
        Check(pairs.Count == 3, "Planned 3 inter-cabinet feeder pairs");

        var pwr = pairs[0];
        Check(pwr.ProtectedPoles == 3, "3P+N+PE power feed protects 3 phase poles");
        Check(pwr.Signals.Length == 5, "Power feed has 5 conductors");
        Check(pwr.Signals.Count(s => s.RoutedThroughBreaker) == 3, "Exactly 3 phase conductors routed through breaker");
        var peSig = pwr.Signals.Single(s => s.IsProtectiveEarth);
        Check(!peSig.RoutedThroughBreaker && peSig.CoreId == "GNYE", "PE bypasses breaker with GNYE core");
        var nSig = pwr.Signals.Single(s => s.IsNeutral);
        Check(!nSig.RoutedThroughBreaker && nSig.CoreId == "BU", "N bypasses 3P breaker with BU core");

        var ctrl = pairs[1];
        Check(ctrl.ProtectedPoles == 1, "24V/0V control feed protects +24V with 1P breaker");
        Check(ctrl.Signals.Single(s => s.Conductor == "24V").RoutedThroughBreaker, "24V routed through breaker");
        Check(!ctrl.Signals.Single(s => s.Conductor == "0V").RoutedThroughBreaker, "0V bypasses 1P breaker");

        var net = pairs[2];
        Check(net.ProtectedPoles == 0 && net.SourceBreakerFullTag == null && net.TargetBreakerFullTag == null,
            "Network feed has no circuit breaker");
        Check(net.Signals.Length == 1 && net.Signals[0].CoreId == "ETH", "Network feed single ETH core");

        // All 5 + 2 + 1 = 8 shared interruption nets must be unique across all pairs.
        var allSharedNets = pairs.SelectMany(p => p.Signals.Select(s => s.SharedInterruptionNet)).ToArray();
        Check(allSharedNets.Length == 8, "8 total inter-cabinet signals");
        Check(allSharedNets.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 8, "All 8 shared nets are distinct");

        Reject<ArgumentException>(() => Dsl.PlanInterCabinetFeederPairs(new InterCabinetFeedBatchSpec
        {
            DefaultPlant = "LINE01",
            DefaultSourceCabinet = "c01",
            Feeds = new[] { new InterCabinetFeedSpec { FeedId = "SELF", TargetCabinet = "c01" } }
        }), "self-cabinet loop");

        Reject<ArgumentException>(() => Dsl.PlanInterCabinetFeederPairs(new InterCabinetFeedBatchSpec
        {
            DefaultPlant = "LINE01",
            DefaultSourceCabinet = "c01",
            Feeds = new[]
            {
                new InterCabinetFeedSpec { FeedId = "A", TargetCabinet = "c02", NetworkPrefix = "SAME_NET", Conductors = new[] { "24V" } },
                new InterCabinetFeedSpec { FeedId = "B", TargetCabinet = "c03", NetworkPrefix = "SAME_NET", Conductors = new[] { "24V" } }
            }
        }), "shared interruption net collision");
    }

    static void TestIpTableSortingAndPagination()
    {
        Check(Dsl.CompareIpAddresses("192.0.2.2", "192.0.2.10") < 0, "192.0.2.2 < 192.0.2.10");
        Check(Dsl.CompareIpAddresses("192.0.2.10", "192.0.2.100") < 0, "192.0.2.10 < 192.0.2.100");
        Check(Dsl.CompareIpAddresses("192.0.2.200", "198.51.100.1") < 0, "192.0.2.200 < 198.51.100.1");
        Check(Dsl.CompareIpAddresses("203.0.113.5", "DHCP") < 0, "Valid IPv4 sorts before DHCP");

        var scanned = new List<NetworkIpEntry>
        {
            new NetworkIpEntry { DeviceTag = "=LINE01+c01-105IO3", DeviceName = "远程 IO 站 3", IpAddress = "192.0.2.100", DetailPage = "=LINE01+c01/105" },
            new NetworkIpEntry { DeviceTag = "=LINE01+c01-100PLC1", DeviceName = "主站 PLC", IpAddress = "192.0.2.2/24", DetailPage = "=LINE01+c01/100" },
            new NetworkIpEntry { DeviceTag = "=LINE01+c01-100PLC1", ModelOrPart = "SIE.6ES7515-2AM02-0AB0", InterfaceName = "X1 P1 R", IpAddress = "192.0.2.2", DetailPage = "=LINE01+c01/105" },
            new NetworkIpEntry { DeviceTag = "=LINE01+c01-105IO1", DeviceName = "远程 IO 站 1", IpAddress = "192.0.2.10", DetailPage = "=LINE01+c01/105" },
            new NetworkIpEntry { DeviceTag = "=LINE01+c02-105HMI1", DeviceName = "触摸屏", IpAddress = "192.0.2.20", DetailPage = "=LINE01+c02/105" },
            new NetworkIpEntry { DeviceTag = "=LINE01+c02-105CAM1", DeviceName = "视觉相机", IpAddress = "192.0.2.20", DetailPage = "=LINE01+c02/106" }
        };
        var external = new List<NetworkIpEntry>
        {
            new NetworkIpEntry { DeviceTag = "=LINE01+f01-EXT1", DeviceName = "上位机 MES 网关", IpAddress = "192.0.2.1", DetailPage = "外部接口" },
            new NetworkIpEntry { DeviceTag = "=LINE01+f01-EXT2", DeviceName = "条码枪", IpAddress = "DHCP", DetailPage = "外部接口" }
        };

        var plan = Dsl.PlanIpAddressTable(scanned, external, "100", 20, 26);
        Check(plan.SortedEntries.Count == 7, "Deduplicated 8 inputs into 7 entries");
        Check(plan.SortedEntries[0].IpAddress == "192.0.2.1", "First sorted IP is 192.0.2.1");
        Check(plan.SortedEntries[1].IpAddress == "192.0.2.2", "Second sorted IP is 192.0.2.2");
        Check(plan.SortedEntries[1].ModelOrPart == "SIE.6ES7515-2AM02-0AB0", "Merged part number on deduplicated PLC");
        Check(plan.SortedEntries[1].DetailPage == "=LINE01+c01/105", "Preferred non-/100 detail page on merge");
        Check(plan.SortedEntries[2].IpAddress == "192.0.2.10", "Third sorted IP is 192.0.2.10");
        Check(plan.SortedEntries[5].IpAddress == "192.0.2.100", "Sixth sorted IP is 192.0.2.100");
        Check(plan.SortedEntries[6].IpAddress == "DHCP", "Non-IPv4 sorts last");
        Check(plan.DuplicateIps.Count == 1 && plan.DuplicateIps[0].StartsWith("192.0.2.20", StringComparison.Ordinal),
            "Duplicate IP 192.0.2.20 flagged in DuplicateIps");

        var many = new List<NetworkIpEntry>();
        for (int i = 48; i >= 1; i--)
        {
            many.Add(new NetworkIpEntry
            {
                DeviceTag = "=LINE01+c01-DEV" + i.ToString("00"),
                DeviceName = "节点 " + i,
                IpAddress = "198.51.100." + i,
                DetailPage = "=LINE01+c01/105"
            });
        }
        var paged = Dsl.PlanIpAddressTable(many, null, "100", 18, 20);
        Check(paged.Pages.Count == 3, "48 entries split into 3 pages (18 + 20 + 10)");
        Check(paged.Pages[0].PageCounter == "100" && paged.Pages[0].Rows.Count == 18, "Page 0 is /100 with 18 rows");
        Check(paged.Pages[1].PageCounter == "100.1" && paged.Pages[1].Rows.Count == 20, "Page 1 is /100.1 with 20 rows");
        Check(paged.Pages[2].PageCounter == "100.2" && paged.Pages[2].Rows.Count == 10, "Page 2 is /100.2 with 10 rows");
        Check(paged.Pages[0].Rows[0].IpAddress == "198.51.100.1", "First row on /100 is .1");
        Check(paged.Pages[1].Rows[0].IpAddress == "198.51.100.19", "First row on /100.1 is .19");
        Check(paged.Pages[2].Rows[9].IpAddress == "198.51.100.48", "Last row on /100.2 is .48");

        // Hard 35-row pagination cap: >35 rows MUST paginate even if caller requests larger maxRows!
        var capped = Dsl.PlanIpAddressTable(many, null, "100", 50, 50);
        Check(capped.Pages.Count == 2, "48 entries with firstPageMaxRows=50 must still cap at 35 -> 2 pages (35 + 13)");
        Check(capped.Pages[0].PageCounter == "100" && capped.Pages[0].Rows.Count == 35, "First page capped at 35 rows");
        Check(capped.Pages[1].PageCounter == "100.1" && capped.Pages[1].Rows.Count == 13, "Second page carries remaining 13 rows");
    }

    static void TestRoutingOverviewPlanning()
    {
        var spec = new RoutingOverviewSpec
        {
            Plant = "LINE01",
            Cabinet = "c01",
            EquipmentOutlines = new[]
            {
                new RoutingEquipmentOutline { SymbolCode = "EQ1", Name = "主机工位", X = 50, Y = 120, Width = 100, Height = 60 }
            },
            Cabinets = new[]
            {
                new RoutingCabinetBox { SymbolCode = "+c01", Name = "主控电控柜", X = 40, Y = 60, Width = 40, Height = 30 },
                new RoutingCabinetBox { SymbolCode = "+f01", Name = "现场接线盒", X = 180, Y = 135, Width = 28, Height = 20, IsFieldBox = true }
            },
            Routes = new[]
            {
                new RoutingPathSpec
                {
                    Kind = RoutingPathKind.Power,
                    Label = "400V 动力",
                    Waypoints = new[] { new RoutingPoint(80, 75), new RoutingPoint(194, 75), new RoutingPoint(194, 135) },
                    SegmentLengthsMeters = new[] { 12.5, 6.0 }
                },
                new RoutingPathSpec
                {
                    Kind = RoutingPathKind.ControlOrFiber,
                    Label = "PROFINET 光纤",
                    Waypoints = new[] { new RoutingPoint(80, 82), new RoutingPoint(186, 82), new RoutingPoint(186, 135) },
                    SegmentLengthsMeters = new[] { 12.0, 5.5 }
                }
            }
        };

        var plan = Dsl.ValidateAndPlanRoutingOverview(spec);
        Check(plan.PowerSegmentCount == 2 && plan.ControlSegmentCount == 2, "2 power + 2 control segments");
        Check(plan.PowerNodes.Count == 3, "3 unique dark-red circular power nodes");
        Check(Math.Abs(plan.TotalPowerLengthMeters - 18.5) < 1e-6, "Total power length 18.5 m");
        Check(Math.Abs(plan.TotalControlLengthMeters - 17.5) < 1e-6, "Total control length 17.5 m");
        Check(plan.Segments.Where(s => s.Kind == RoutingPathKind.Power).All(s => s.ColorId == 14), "Power routes use ColorId 14");
        Check(plan.Segments.Where(s => s.Kind == RoutingPathKind.ControlOrFiber).All(s => s.ColorId == 134), "Control/fiber routes use ColorId 134");
        Check(plan.LegendRows.Any(r => r.LineKind == RoutingLegendLineKind.PowerLine), "Legend includes PowerLine row");
        Check(plan.LegendRows.Any(r => r.LineKind == RoutingLegendLineKind.ControlDashedLine), "Legend includes ControlDashedLine row");
        Check(plan.LegendRows.Any(r => r.Symbol == "+c01"), "Legend includes cabinet +c01");

        // Shared horizontal corridor anti-overlap test: 3 routes overlapping along y=100 must stagger labels cleanly!
        var sharedSpec = new RoutingOverviewSpec
        {
            Plant = "LINE01",
            Cabinet = "c01",
            Routes = new[]
            {
                new RoutingPathSpec
                {
                    Kind = RoutingPathKind.Power,
                    Label = "50W1 动力",
                    Waypoints = new[] { new RoutingPoint(60, 100), new RoutingPoint(240, 100) },
                    SegmentLengthsMeters = new[] { 14.0 }
                },
                new RoutingPathSpec
                {
                    Kind = RoutingPathKind.ControlOrFiber,
                    Label = "200W1 控制",
                    Waypoints = new[] { new RoutingPoint(60, 100), new RoutingPoint(240, 100) },
                    SegmentLengthsMeters = new[] { 14.0 }
                },
                new RoutingPathSpec
                {
                    Kind = RoutingPathKind.ControlOrFiber,
                    Label = "105W1 光纤",
                    Waypoints = new[] { new RoutingPoint(60, 100), new RoutingPoint(240, 100) },
                    SegmentLengthsMeters = new[] { 14.0 }
                }
            }
        };
        var sharedPlan = Dsl.ValidateAndPlanRoutingOverview(sharedSpec);
        Check(sharedPlan.Segments.Count == 3, "3 shared corridor segments planned");
        var s0 = sharedPlan.Segments[0].LabelAnchor;
        var s1 = sharedPlan.Segments[1].LabelAnchor;
        var s2 = sharedPlan.Segments[2].LabelAnchor;
        Check(s0.Y >= 104.0, "Power route label starts above corridor (+4.5 mm)");
        Check(s1.Y <= 95.0, "Control route label starts below corridor (-5.5 mm)");
        Check(Math.Abs(s0.Y - s1.Y) >= 9.0, "Power and control shared-corridor labels do not overlap");
        Check(Math.Abs(s2.Y - s1.Y) >= 4.0 && Math.Abs(s2.Y - s0.Y) >= 4.0, "Third shared-corridor label auto-staggers cleanly");

        Reject<ArgumentException>(() => Dsl.ValidateAndPlanRoutingOverview(new RoutingOverviewSpec
        {
            Routes = new[]
            {
                new RoutingPathSpec
                {
                    Kind = RoutingPathKind.Power,
                    Waypoints = new[] { new RoutingPoint(50, 50), new RoutingPoint(80, 90) }
                }
            }
        }), "non-orthogonal power route");
    }

    public static void Main()
    {
        TestInterCabinetFeederPlanning();
        TestIpTableSortingAndPagination();
        TestRoutingOverviewPlanning();
        Console.WriteLine("V25_INTERCABINET_OFFLINE_TESTS_PASSED");
    }
}
"""


class InterCabinetSourceContractTests(unittest.TestCase):
    def test_file_exists_and_follows_csharp5_rules(self):
        self.assertTrue(INTERCAB_CS.is_file(), f"Missing {INTERCAB_CS}")
        raw = INTERCAB_CS.read_text(encoding="utf-8-sig")
        masked = strip_comments_and_strings(raw)

        self.assertIn("namespace EplanEngineering.Runtime", raw)
        self.assertIn("public static partial class EplanSchematicDsl", raw)
        self.assertEqual(find_interpolated_strings(raw), [], "C# 6 string interpolation is forbidden")
        self.assertNotRegex(masked, r"\?\.|\?\[", "C# 6 null-conditional operator is forbidden")
        self.assertNotRegex(masked, r"\bnameof\s*\(", "C# 6 nameof() is forbidden")
        self.assertNotRegex(masked, r"\busing\s+static\b", "C# 6 using static is forbidden")
        self.assertNotRegex(masked, r"\bout\s+var\b", "C# 7 out var is forbidden")
        self.assertNotRegex(
            masked,
            r"\{\s*get\s*;\s*(?:(?:private|protected|internal)\s+)?set\s*;\s*\}\s*=",
            "C# 6 auto-property initializer is forbidden",
        )
        self.assertNotRegex(
            masked,
            r"(?m)^\s*(?:public|private|internal|protected)\s+[^{};=>]+=>",
            "C# 6 expression-bodied member is forbidden",
        )

    def test_required_public_api_symbols_and_visual_standards(self):
        inter_text = INTERCAB_CS.read_text(encoding="utf-8-sig")
        for symbol in (
            "BuildInterCabinetFeederPairs",
            "PlanInterCabinetFeederPairs",
            "BuildPlcOverviewAndIpTablePage",
            "ScanProjectIpEntries",
            "PlanIpAddressTable",
            "BuildSystemRoutingOverviewPage",
            "ValidateAndPlanRoutingOverview",
            "FUNC_PLC_BUS_ADDRESS",
            "EplanApiToolkit.DashedLineC",
            "ResolveDrawingArea(page, 18.0, 42.0, 402.0, 274.0",
            "VerifiedDrawingBounds(page)",
        ):
            self.assertIn(symbol, inter_text)

        self.assertNotRegex(inter_text, r"new\s+G\.Pen\s*\(\s*8\s*,")

    def test_open_source_privacy(self):
        for path in (INTERCAB_CS, Path(__file__)):
            text = path.read_text(encoding="utf-8-sig")
            for kind, pattern in privacy_audit.SENSITIVE.items():
                with self.subTest(file=path.name, kind=kind):
                    self.assertIsNone(pattern.search(text), f"{path.name} matched sensitive pattern {kind}")


@unittest.skipUnless(CSC.is_file(), "Requires .NET Framework C# 5 compiler (csc.exe)")
class InterCabinetOfflineCompiledLogicTests(unittest.TestCase):
    def test_compiled_offline_algorithms(self):
        pure_inter = extract_pure_offline_region(INTERCAB_CS)
        combined_pure = (
            "using System;\n"
            "using System.Collections.Generic;\n"
            "using System.Globalization;\n"
            "using System.Linq;\n"
            "using System.Text.RegularExpressions;\n\n"
            "namespace EplanEngineering.Runtime\n{\n"
            + pure_inter
            + "\n}\n"
        )

        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            pure_cs = directory / "V25InterCabinetPure.cs"
            harness_cs = directory / "V25InterCabinetOfflineSmoke.cs"
            exe_path = directory / "V25InterCabinetOfflineSmoke.exe"
            pure_cs.write_text(combined_pure, encoding="utf-8")
            harness_cs.write_text(OFFLINE_HARNESS, encoding="utf-8")

            framework = CSC.parent
            refs = [f"/reference:{framework / name}.dll" for name in ("mscorlib", "System", "System.Core")]
            compile_res = subprocess.run(
                [
                    str(CSC), "/nologo", "/noconfig", "/nostdlib+", "/langversion:5",
                    "/warnaserror+", "/codepage:65001", "/target:exe",
                    f"/out:{exe_path}", *refs, str(pure_cs), str(harness_cs),
                ],
                capture_output=True, text=True, errors="replace", timeout=60,
            )
            self.assertEqual(compile_res.returncode, 0, compile_res.stdout + compile_res.stderr)

            run_res = subprocess.run(
                [str(exe_path)],
                capture_output=True, text=True, errors="replace", cwd=directory, timeout=30,
            )
            self.assertEqual(run_res.returncode, 0, run_res.stdout + run_res.stderr)
            self.assertIn("V25_INTERCABINET_OFFLINE_TESTS_PASSED", run_res.stdout)


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and .NET Framework C# 5 compiler")
class InterCabinetMultiVersionContractTests(unittest.TestCase):
    def test_compile_kit_and_consumer_contract_on_installed_sdks(self):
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
                    build = subprocess.run(
                        [
                            POWERSHELL, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                            "-File", str(KIT / "build.ps1"),
                            "-PlatformBin", str(platform_bin),
                            "-OutputDir", str(out_dir),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=120,
                    )
                    log = build.stdout + build.stderr
                    self.assertEqual(build.returncode, 0, f"{version}: {log}")
                    self.assertNotRegex(log, r"\bCS\d{4,}\s*:", f"{version}: {log}")

                    contract_cs = out_dir / "V25InterCabinetContract.cs"
                    contract_cs.write_text(
                        "using Eplan.EplApi.DataModel;\n"
                        "using EplanEngineering.Runtime;\n"
                        "using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
                        "public static class V25InterCabinetContract {\n"
                        "  public static InterCabinetFeedBatchResult RunFeeds(Project p, InterCabinetFeedBatchConfig c) {\n"
                        "    return D.BuildInterCabinetFeederPairs(p, c);\n"
                        "  }\n"
                        "  public static PlcIpOverviewResult RunPlc(Project p, PlcIpOverviewConfig c) {\n"
                        "    return D.BuildPlcOverviewAndIpTablePage(p, c);\n"
                        "  }\n"
                        "  public static RoutingOverviewResult RunRouting(Project p, RoutingOverviewConfig c) {\n"
                        "    return D.BuildSystemRoutingOverviewPage(p, c);\n"
                        "  }\n"
                        "}\n",
                        encoding="utf-8",
                    )
                    refs = [
                        out_dir / "EplanApiRuntime.dll",
                        platform_bin / "Eplan.EplApi.Baseu.dll",
                        platform_bin / "Eplan.EplApi.DataModelu.dll",
                    ]
                    check = subprocess.run(
                        [
                            str(CSC), "/nologo", "/target:library", "/langversion:5", "/warnaserror+",
                            "/codepage:65001", f"/out:{out_dir / 'V25InterCabinetContract.dll'}",
                            *(f"/reference:{r}" for r in refs), str(contract_cs),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=60,
                    )
                    self.assertEqual(check.returncode, 0, check.stdout + check.stderr)
        if tested == 0:
            self.skipTest("No local EPLAN 2025/2027 platform assemblies detected")


if __name__ == "__main__":
    unittest.main()
