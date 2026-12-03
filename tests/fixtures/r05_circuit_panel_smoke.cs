using System;
using System.Collections.Generic;
using System.Linq;
using EplanEngineering.Runtime;

// Compiled with the production decisions; no native API, project, license or installed macro library.
public static class CircuitPanelSmoke
{
    private static void Require(bool value, string condition)
    {
        if (!value) throw new InvalidOperationException(condition);
    }

    public static void Run()
    {
        foreach (string name in new[] { "Terminal", "TerminalStrip", "PlugStrip", "Shield", "Wire",
            "DeviceEndTerminal", "PLCTerminal", "InterruptionPoint", "Blackbox" })
            Require(!R05GateRules.IsElectricalIecFunction("IEC_symbol", name, "X2_NB", true), "auxiliary counted as IEC: " + name);
        Require(R05GateRules.IsElectricalIecFunction("IEC_symbol", "Overload", "FA1", true), "native R05 breaker");
        Require(!R05GateRules.IsElectricalIecFunction("IEC_symbol", "Overload", "FA1", false), "no electrical pin");

        // The 66-page negative pattern has fifteen copied circuit sheets, including independent disconnected boxes.
        for (int page = 0; page < 15; page++)
        {
            Require(R05GateRules.IsStickFigureCircuit(true, 0, 16, 16), "repeated DCP/terminal lanes");
            Require(R05GateRules.IsStickFigureCircuit(true, 0, 16, 1), "one valid module hides another orphan");
        }
        foreach (string tag in new[] { "B2", "S4", "KSR1", "KA1", "A5", "A6", "A7", "A8", "A9", "A10", "A11", "A12", "A13", "A14" })
            Require(R05GateRules.BlackboxEvidenceFailure(tag, 2, true, 0, 0, true, false) ==
                "floatingBlackboxDevice", "review or adjacent native devices hid empty " + tag);
        foreach (string tag in new[] { "QS1", "Y1", "K1", "KSR1", "G1", "KT1", "SOL3" })
            Require(R05GateRules.BlackboxEvidenceFailure(tag, 0, true, 0, 1, false, false) ==
                "standardDeviceOnBlackboxOnlyPage", tag);
        Require(R05GateRules.BlackboxEvidenceFailure("=CELL+C1-UNKNOWN1", 0, true, 0, 2, false, false)
            == "unclassifiedBlackboxOnlyPage", "terminal present but no real IEC");

        var pins = new HashSet<string>(new[] { "P1", "P2", "P3", "P4" });
        Require(R05GateRules.IsVerifiedInterface("multi-pin-interface", pins, pins), "approved multi-pin interface");
        Require(!R05GateRules.IsVerifiedInterface("multi-pin-interface", new[] { "P1" }, pins), "invented pins");
        Require(R05GateRules.HasKnownModuleInterface("-11XD1", 17), "R05 distribution block");
        Require(!R05GateRules.HasKnownModuleInterface("-A14", 1), "arbitrary one-pin module");
        Require(!R05GateRules.IsStickFigureCircuit(true, 0, 4, 0), "verified module with four owned pins");
        Require(R05GateRules.HasRemoteInterface(true, new[] { "X80:1", "X80:2" }), "real remote PLC feed and return");
        Require(!R05GateRules.HasRemoteInterface(false, new[] { "X80:1", "X80:2" }), "synthetic remote source");
        Require(!R05GateRules.HasRemoteInterface(true, new[] { "OUT", "OUT" }), "repeated single remote output");
        Require(R05GateRules.AcceptedInterfacePins(true, false, new[] { "inside" }, new[] { "inside", "outside" })
            .SequenceEqual(new[] { "inside" }), "same-name DCP outside the module cheated ownership");
        Require(R05GateRules.IsCabinetPowerMain("=UNIT+C17-QS1", "C17", "C1"), "undeclared cabinet with real disconnect");
        Require(R05GateRules.IsCabinetPowerMain("=UNIT+MAIN-G1", "MAIN", "MAIN"), "custom cabinet with its power supply");
        Require(!R05GateRules.IsCabinetPowerMain("=UNIT+f01-QF1", "f01", "c01"), "field assembly with a fuse");
        const string pageName = "=LINE01+c01/150", button = "=LINE01+c01-700SB1", part = "SE.XB2BA31C";
        string[] actual = { pageName + "|" + button + ":14|0|14 > " + pageName + "|=LINE01+c01-150XT1:1|1|" };
        Require(R05GateRules.MatchesReferenceInterface(pageName, button, part, actual), "published saved reference circuit");
        Require(!R05GateRules.MatchesReferenceInterface(pageName, button, part, new[] { actual[0] + "2" }), "changed peer pin");

        var board = new PanelShapeBounds(0, 0, 600, 800);
        var rail = new PanelShapeBounds(20, 510, 580, 530);
        var reserve = new PanelShapeBounds(160, 360, 260, 440);
        var q = new PanelShapeBounds(20, 60, 60, 110);
        var a = new PanelShapeBounds(120, 60, 160, 110);
        var x = new PanelShapeBounds(220, 60, 300, 110);
        var shapes = new[] { board, rail, reserve, q, a, x };
        var labels = new[] {
            Tuple.Create("QS1 / QF1 / G1", 22d, 82d), Tuple.Create("A5 · 变体待核", 125d, 82d),
            Tuple.Create("XAC / X24 / XPLC · 规格待核", 223d, 82d), Tuple.Create("I/O 扩展预留", 170d, 418d),
            Tuple.Create("DIN rail 1", 30d, 518d), Tuple.Create("40×60", 80d, 518d),
            Tuple.Create("4", 70d, 519d), Tuple.Create("外框", 2d, 10d), Tuple.Create("outside QF1", 72d, 82d) };
        var matched = R05GateRules.HandDrawnLabels(shapes, new[] { board }, labels);
        Require(matched.Length == 3 && R05GateRules.LabelledPanelReasons(matched.Length).Contains("handDrawnPanelDevices"),
            "six real PANP next to three hand-drawn placeholders");
        Require(R05GateRules.HandDrawnLabels(shapes, new[] { board }, labels.Skip(3)).Length == 0, "ordinary panel labels");
        Require(!R05GateRules.HasInteriorDetail(0, 0, 40, 20, 0, 0, 40, 20), "plain PANP perimeter");
        Require(!R05GateRules.HasInteriorDetail(0, 0, 40, 20, 0, 20, 40, 20), "one perimeter segment");
        Require(!R05GateRules.HasInteriorDetail(0, 0, 40, 20, -200, 10, 200, 10), "rail crossing the PANP");
        Require(R05GateRules.HasInteriorDetail(0, 0, 40, 20, 5, 8, 35, 12), "interior contour");
        Require(R05GateRules.PanelOutlineFailure(true, 0, false, 0) == "barePanelArticlePlacement", "six naked PANP");
        Require(R05GateRules.PanelOutlineFailure(true, 2, false, 1) == "barePanelArticlePlacement", "two parallel lines");
        Require(R05GateRules.PanelOutlineFailure(true, 1, true, 0) == "barePanelArticlePlacement", "single nested rectangle");
        Require(R05GateRules.PanelMacroEvidence("read", 0, true, 20, true, 2) == null, "available macro supports RT=1 only");
        Require(R05GateRules.PanelMacroEvidence("read", 1, false, 20, true, 2) == "sourceRt6Variant", "native RT=6 variant");
        Require(R05GateRules.PanelMacroEvidence("externalLibraryNotRead", 0, false, 18, true, 2) == null,
            "an ordinary schematic .ema path cannot establish an RT=6 binding");
        Require(R05GateRules.PanelMacroEvidence("externalLibraryNotRead", 0, true, 12, true, 2) ==
            "embeddedArticlePlacementGeometry", "portable grouped panel graphics with a panel-specific article binding");
        Require(R05GateRules.PanelOutlineFailure(false, 4, true, 2) == "unboundPanelMacro", "unbound graphics");
        Require(R05GateRules.PanelOutlineFailure(true, 68, false, 2) == null, "R05 switch with 68 native lines");
        Require(R05GateRules.PanelOutlineFailure(true, 11, true, 2) == null, "R05 terminal strip contour");

        var expected = new[] { "=CELL+C1-QS1", "=CELL+C1-X24" };
        var negative = R05GateRules.MeasurePlannedPanelCoverage("C1", expected,
            new[] { "+C1-QS1", "+C1-A5" }, new[] { expected[0] }, .9);
        Require(negative.failed && negative.missingPanelDevices.Length == 2 &&
            negative.missingPanelDevices.Contains("+C1-A5") && negative.missingPanelDevices.Contains(expected[1]),
            "pending plan-only device and strip without a part number");
        var positive = R05GateRules.MeasurePlannedPanelCoverage("C1", expected, new[] { "+C1-QS1" }, expected, .9);
        Require(!positive.failed && positive.schematicCabinetDevices.Length == 2, "unambiguous local plan tag");

        var cables = new[] {
            new KeyValuePair<string,string>("=LINE01+c01/50", "=LINE01+c01-50W1"),
            new KeyValuePair<string,string>("=LINE01+c01/100","=LINE01+c01-100W1"),
            new KeyValuePair<string,string>("=LINE01+c01/200","=LINE01+c01-200W1") };
        Require(CableTerminalRules.MissingCables(cables, new string[0]).Count() == 3, "planned CABDL all missing");
        Require(CableTerminalRules.MissingCables(cables.Take(0), new string[0]).Count() == 0, "no planned cables");
        Require(CableTerminalRules.MissingCables(cables, cables.Select(c => c.Value.ToLowerInvariant())).Count() == 0,
            "R05 native harness, network cable and valve cable");
        Require(CableTerminalRules.MissingCables(cables, new[] {"=LINE01+c02-50W1"}).Count() == 3,
            "local cable tag on the wrong cabinet");
        foreach (string pe in new[] { "PE", "PEN", "PE2", "c01-PE", "PE:3" })
            Require(CableTerminalRules.ConductorRole(pe) == "PE", pe);
        foreach (string n in new[] { "N", "N2", "C01-N" }) Require(CableTerminalRules.ConductorRole(n) == "N", n);
        foreach (string alias in new[] { "Neutral", "M", "0V", "X1:12", "OPEN", "SENSOR", "L1", "N/PE" })
            Require(CableTerminalRules.ConductorRole(alias) == "", "false terminal role: " + alias);
        Require(CableTerminalRules.TerminalTextRoles("zh_CN@PE端子;en_US@PE terminal;").SequenceEqual(new[] {"PE"}),
            "multilingual PE terminal designation");
        Require(!CableTerminalRules.TerminalTextRoles("wire to PE terminal").Any(), "peer note mistaken for local role");
        Require(CableTerminalRules.RoleFailure("N", 0) == "missingNativeTerminalRole", "native N total 0");
        Require(CableTerminalRules.RoleFailure("PE", null) == "unreadableTerminalStripRoleCount", "unreadable PE evidence");
        Require(CableTerminalRules.IsStripTerminal("Terminal"), "native terminal remains in scope with no strip");
        Require(!CableTerminalRules.IsStripTerminal("PLCTerminal"), "PLCCP/NWB network port with a PE connection");
        Require(!CableTerminalRules.IsStripTerminal("DeviceEndTerminal"), "DCP with a PE connection");
        Require(CableTerminalRules.RoleFailure("PE", 1) == null && CableTerminalRules.RoleFailure("", 0) == null,
            "PEN/PE and ordinary numbered R05 terminals");
    }
}
