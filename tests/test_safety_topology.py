"""Exercise the native topology decisions without starting EPLAN or using a license."""

import os
from pathlib import Path
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"


@unittest.skipUnless(CSC.is_file(), "Windows .NET Framework C# compiler required")
class NativeTopologyTests(unittest.TestCase):
    def test_safety_cross_page_and_structure_rules(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory)
            harness = path / "TopologyCases.cs"
            harness.write_text(HARNESS, encoding="utf-8")
            exe = path / "TopologyCases.exe"
            subprocess.run([str(CSC), "/nologo", "/codepage:65001", "/langversion:5", f"/out:{exe}",
                            str(ROOT / "runtime/eplan-api-kit/TopologyRules.cs"), str(harness)],
                           check=True, capture_output=True)
            result = subprocess.run([str(exe)], capture_output=True, text=True)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)


HARNESS = r"""
using System;
using System.Linq;
using System.Collections.Generic;
using EplanEngineering.Runtime;

class TopologyCases {
    static SafetyPin Pin(string name, string peer, string owner = "KSR1") {
        return new SafetyPin { Page = "/600", Owner = owner, Name = name, Peer = peer };
    }
    static void Check(bool condition, string reason) {
        if (!condition) throw new Exception(reason);
    }
    static void Main() {
        Check(!TopologyRules.InCircuitBand(9) && TopologyRules.InCircuitBand(10) &&
              TopologyRules.InCircuitBand(749) && !TopologyRules.InCircuitBand(750), "schematic page range");
        Check(TopologyRules.CrossPageFailure(15, 0, false) == "missingInterruptionPoints", "15 disconnected circuits");
        Check(TopologyRules.CrossPageFailure(3, 2, false) == "noCrossPageInterruptionGroup", "same-page pair");
        Check(TopologyRules.CrossPageFailure(2, 0, false) == null, "two-page boundary");
        Check(TopologyRules.CrossPageFailure(13, 103, true) == null, "R05 cross-page power distribution");
        var terminals = new[] { new HashSet<string> { "drive:2" }, new HashSet<string> { "relay:13" },
                                new HashSet<string> { "relay:33" } };
        var connected = new[] { Tuple.Create("drive:2","relay:13"), Tuple.Create("drive:2","relay:33") }
            .SelectMany(w => new[] { w, Tuple.Create(w.Item2,w.Item1) }).ToLookup(w => w.Item1, w => w.Item2);
        Check(TopologyRules.ConnectedInterruptionGroup(terminals, connected), "24VSTO physical three-end star");
        Check(!TopologyRules.ConnectedInterruptionGroup(terminals, new Tuple<string,string>[0].ToLookup(w => w.Item1,w => w.Item2)),
              "matching interruption names without any physical wire");
        terminals[2] = new HashSet<string> { "relay:wrong-pin" };
        Check(!TopologyRules.ConnectedInterruptionGroup(terminals, connected), "third branch has no matching logical endpoint");
        terminals[2].Clear();
        Check(!TopologyRules.ConnectedInterruptionGroup(terminals, connected), "floating arrow has no physical local pin");
        Check(TopologyRules.IsSafetyPage(600, "", false) && TopologyRules.IsSafetyPage(699, "", false) &&
              TopologyRules.IsSafetyPage(30, "安全回路", false) && TopologyRules.IsSafetyPage(30, "", true) &&
              !TopologyRules.IsSafetyPage(30, "Maintenance sockets", false), "explicit and numbered safety pages");
        Check(TopologyRules.MalformedTag("=CELL+-A8") && TopologyRules.MalformedTag("+-X1:2") &&
              !TopologyRules.MalformedTag("=CELL+C1-A8") && !TopologyRules.MalformedTag("-A8"), "empty location");
        var r05 = new[] { Pin("S11", "contact1:11"), Pin("S12", "contact1:12"),
                          Pin("S21", "contact2:11"), Pin("S22", "contact2:12") };
        Check(TopologyRules.HasIndependentChannels(r05), "R05 /600 has two connected contact paths");
        Check(!TopologyRules.HasIndependentChannels(new SafetyPin[0]), "five unconnected boxes");
        Check(!TopologyRules.HasIndependentChannels(r05.Take(2)), "one contact path");
        Check(!TopologyRules.HasIndependentChannels(r05.Take(3)), "missing second-channel return");
        Check(!TopologyRules.HasIndependentChannels(new[] { Pin("A1", "supply:1"), Pin("A2", "supply:2") }),
              "ordinary power supply");
        Check(!TopologyRules.HasIndependentChannels(new[] { Pin("OSSD1", "PLC:1"), Pin("OSSD2", "PLC:1") }),
              "channels bridged onto the same native target");
        Check(!TopologyRules.HasIndependentChannels(new[] { Pin("OSSD1", "PLC:1"), Pin("OSSD2", "PLC:2", "B2") }),
              "unrelated devices cannot supply each other's missing channel");
        Check(TopologyRules.HasIndependentChannels(new[] { Pin("OSSD1", "PLC:1"), Pin("OSSD2", "PLC:2") }),
              "two independent outputs of the same device");
        Check(TopologyRules.HasIndependentChannels(new[] {
            Pin("T11", "c1:1"), Pin("T12", "c1:2"), Pin("T21", "c2:1"), Pin("T22", "c2:2") }),
              "Rockwell T11/T12/T21/T22 dual contact channels");
        Check(TopologyRules.HasIndependentChannels(new[] {
            Pin("S13", "c1:1"), Pin("S14", "c1:2"), Pin("S23", "c2:1"), Pin("S24", "c2:2") }),
              "S13/S14/S23/S24 dual contact channels");
        Check(TopologyRules.HasIndependentChannels(new[] { Pin("F-DI0", "s1:1"), Pin("F-DI1", "s2:1") }),
              "Siemens F-DI0/F-DI1 fail-safe inputs");
        Check(TopologyRules.HasIndependentChannels(new[] { Pin("H1", "sto1:1"), Pin("H2", "sto2:1") }),
              "Mitsubishi/Yaskawa H1/H2 STO inputs");
        Check(TopologyRules.HasIndependentChannels(new[] { Pin("SF1", "sto1:1"), Pin("SF2", "sto2:1") }),
              "SF1/SF2 dual STO inputs");
        Check(TopologyRules.HasIndependentChannels(new[] { Pin("IN1", "s1:1"), Pin("IN2", "s2:1") }),
              "IN1/IN2 dual safety inputs");
        Check(TopologyRules.HasIndependentChannels(new[] { Pin("Y1", "f1:1"), Pin("Y2", "f2:1") }),
              "Y1/Y2 dual feedback channels");
        Check(!TopologyRules.HasIndependentChannels(new[] { Pin("F-DI0", "s1:1"), Pin("F-DI1", "s1:1") }),
              "shorted F-DI0/F-DI1 must fail");
        Check(!TopologyRules.HasIndependentChannels(new[] { Pin("H1", "sto1:1") }),
              "single H1 channel without H2 must fail");
        var vendor = new[] { Pin("IN_A", "B1|Q_A"), Pin("IN_B", "B1|Q_B") };
        var routes = new[] {
            new SafetyRoute { Channel="A", From="KSR1|IN_A", To="B1|Q_A" },
            new SafetyRoute { Channel="B", From="B1|Q_B", To="KSR1|IN_B" }
        };
        Check(TopologyRules.MatchesReviewedChannels(vendor, routes), "approved manufacturer-specific pins");
        Check(!TopologyRules.MatchesReviewedChannels(vendor.Take(1).ToArray(), routes), "declared channel missing from the saved project");
        routes[1].From = "B1|Q_A";
        Check(!TopologyRules.MatchesReviewedChannels(vendor, routes), "actual peer differs from the planned one");
    }
}
"""
