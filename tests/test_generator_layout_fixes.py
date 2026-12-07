"""Offline regressions for the native schematic layout, using measured pins and synthetic host objects."""

import json
from pathlib import Path
import re
import subprocess
import tempfile
import unittest

if __package__:
    from .test_r05_dsl_engine import CSC, KIT, members
else:
    from test_r05_dsl_engine import CSC, KIT, members


GEN = "EplanStandardGenerators"
AUTO = GEN + ".Auto"
CIRCUIT = GEN + ".AutoCircuit"
PLC = GEN + ".AutoPlc"
IP = GEN + ".InterruptionRoutes"
DETAILS = GEN + ".DrawingDetails"


def run_recording_case(test, name, source, *arguments):
    with tempfile.TemporaryDirectory() as directory:
        source_file = Path(directory, name + ".cs")
        executable = source_file.with_suffix(".exe")
        source_file.write_text(source, encoding="utf-8")
        for command in ([CSC, "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001",
                         f"/out:{executable}", source_file], [executable, *arguments]):
            result = subprocess.run(command, cwd=directory, capture_output=True, text=True,
                                    errors="replace", timeout=45)
            test.assertEqual(result.returncode, 0, result.stdout + result.stderr)


@unittest.skipUnless(CSC.is_file(), "The network-port audit fixture uses the Windows C# compiler")
class NetworkOverviewAuditTests(unittest.TestCase):
    def test_only_cross_referenced_cabled_circuit_port_satisfies_an_overview(self):
        gate = "EplanProjectCli.R05Gates"
        production = members(gate, "NetworkRepresentation", "NetworkCable", "IsNetworkEndpoint", "NetworkContinuation",
                             "HasNativeNetworkCable", "HasCabledNetworkRepresentation", "ZeroConnectionTerminalsGate")
        self.assertIn("HasCabledNetworkRepresentation(", members("EplanProjectCli", "Audit"))
        host = r"""
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
namespace Eplan.EplApi.Base { public class BaseException : Exception {} }
namespace Eplan.EplApi.Base.Enums { public enum FunctionCategory { Other, PLCTerminal } }
class FunctionDefinition { public Eplan.EplApi.Base.Enums.FunctionCategory FunctionCategory; public int Group,Id; }
enum DocumentType { Undefined, Circuit, Overview, Graphics }
class Page {
    public DocumentType PageType = DocumentType.Circuit;
    public string Name="=LINE01+c01/105";
    public Function[] Functions=new Function[0];
}
class Pin { public string Name = "P1"; }
class SymbolReference {
    public string Name = "=LINE01+c01-105SW1:P1", SymbolName = "NWB1CPPO";
    public bool IsPlaced = true, IsValid = true;
    public Page Page = new Page();
    public object[] CrossReferencedObjectsAll = new object[0];
    public SymbolVariant SymbolVariant {get{return new SymbolVariant{Name=SymbolName};}}
}
class SymbolVariant { public string Name; public string SymbolName {get{return Name;}} }
class InterruptionPoint : SymbolReference {public bool IsStarSource=false;}
class PropertyList { public string FUNC_PLC_BUS_INTERFACENAME="", FUNC_PLC_BUS_ADDRESS=""; }
class Function : SymbolReference {
    public bool IsTemplate = false;
    public string Owner = "=LINE01+c01-105SW1";
    public Pin[] Pins = {new Pin()};
    public Function ParentFunction=null;
    public FunctionDefinition FunctionDefinition=null;
    public DocumentType ManualPlacementType = DocumentType.Undefined;
    public PropertyList Properties=new PropertyList();
    public Connection[] Connections = new Connection[0];
}
class Terminal : Function {}
class BusTerminal : Terminal {}
class BoxedDevice : Function {}
class PLC : Function {}
class Cable : Function {}
class Connection {
    public bool IsValid = true, IsTemplate = false;
    public DocumentType RepresentationType = DocumentType.Circuit;
    public SymbolReference StartSymbolReference, EndSymbolReference;
    public ConnectionDefinitionPoint[] ConnectionDefPoints = new ConnectionDefinitionPoint[0];
    public static class Enums {public enum KindOfWire {IndividualConnection,Cable}}
    public Enums.KindOfWire KindOfWire=Enums.KindOfWire.Cable;
    public bool Ambiguous=false;
    public Cable BoundCable;
    public Cable CableDefinitionLine {get {
        if(Ambiguous) throw new Eplan.EplApi.Base.BaseException();
        return BoundCable;
    }}
    public int StartIndex = 0, EndIndex = 0;
}
class ConnectionDefinitionPoint : Function { public Cable CableDefinitionLine; }
class TerminalRow { public Terminal Terminal; public bool Spare = false; public int Internal = 0, External = 0; }
class R05GateRules { public static bool HasZeroTerminalConnections(bool spare,int i,int e) { return !spare && i+e==0; } }
class NetworkAuditCase {
    static string Symbol(Function f) { return f.SymbolName; }
    static string Read(Func<object> get) { return Convert.ToString(get()); }
    static string PhysicalDeviceName(Function f,bool auxiliary) { return f.Owner; }
    static bool IsNativePlacedFunction(Function f) { return f.IsValid && f.IsPlaced && !f.IsTemplate; }
    static object Device(Function f) { return f; }
    static TerminalRow ReadTerminalConnectionEvidence(Terminal t) { return new TerminalRow {Terminal=t}; }
"""
        checks = r"""
    static void Check(Terminal view,bool expected,string change) {
        if (HasCabledNetworkRepresentation(view)!=expected ||
            (ZeroConnectionTerminalsGate(new Function[] {view}).Length==0)!=expected)
            throw new Exception(change);
    }
    public static void Main() {
        var view=new Terminal {ManualPlacementType=DocumentType.Overview};
        var peer=new Terminal();
        var other=new BusTerminal {Name="=LINE01+c01-150PLC1:PROFINET", Owner="=LINE01+c01-150PLC1",Pins=new[]{new Pin{Name="PROFINET"}}};
        var cable=new Cable {Name="=LINE01+c01-105W1",SymbolName="CABDL"};
        var cdp=new ConnectionDefinitionPoint {CableDefinitionLine=cable};
        var wire=new Connection {StartSymbolReference=other,EndSymbolReference=peer,BoundCable=cable,
            ConnectionDefPoints=new[] {new ConnectionDefinitionPoint(),cdp}};
        peer.Connections=new[] {wire};
        view.CrossReferencedObjectsAll=new object[] {peer};
        Check(view,true,"overview via genuine cable");
        Check(peer,true,"direct circuit port");
        other.Connections=new[]{wire};
        var stationView=new BusTerminal{Name=other.Name,Owner=other.Owner,Pins=new[]{new Pin{Name="PROFINET"}},
            Page=new Page{Name="=LINE01+c01/150"},ManualPlacementType=DocumentType.Overview,
            CrossReferencedObjectsAll=new object[]{other}};
        Check(stationView,true,"/150 PLC overview through /105 PROFINET to switch P1");
        var failures = new List<string>();
        var impostor=new Function{Name="=LINE01+c01-10K1",Owner="=LINE01+c01-10K1",SymbolName="K",
            Pins=new[]{new Pin{Name="A1"}}};
        wire.StartSymbolReference=impostor;
        if(HasCabledNetworkRepresentation(view)) failures.Add("ordinary relay coil accepted as network peer");
        wire.StartSymbolReference=other;
        cdp.CableDefinitionLine=new Cable{Name=cable.Name,SymbolName="CABDL"};
        if(HasCabledNetworkRepresentation(peer)) failures.Add("different native cable with same DT accepted");
        cdp.CableDefinitionLine=cable;
        if(failures.Count!=0) {Console.Error.WriteLine(String.Join(" / ",failures)); Environment.Exit(1);}
        wire.BoundCable=new Cable{Name="=LINE01+c01-105W99",SymbolName="CABDL"};
        Check(view,false,"overview must reject native wire W99 even with CDP W1"); wire.BoundCable=cable;
        wire.KindOfWire=Connection.Enums.KindOfWire.IndividualConnection;
        Check(view,false,"individual wire at a cable-looking CDP"); wire.KindOfWire=Connection.Enums.KindOfWire.Cable;
        wire.BoundCable=null; Check(view,false,"CDP alone cannot create a native cable wire"); wire.BoundCable=cable;
        wire.Ambiguous=true; Check(view,true,"SDK multi-CDP fallback with a single assigned cable");
        wire.ConnectionDefPoints[0].CableDefinitionLine=new Cable{Name=cable.Name,SymbolName="CABDL"};
        Check(view,false,"ambiguous assignment between two same-DT native cables");
        wire.ConnectionDefPoints[0].CableDefinitionLine=null; wire.Ambiguous=false;
        peer.Name="=LINE01+c01-105SW1:P5"; peer.Pins[0].Name="P5";
        other.Name="=LINE01+f01-105IO1:X1 P1 R"; other.Owner="=LINE01+f01-105IO1"; other.Pins[0].Name="X1 P1 R";
        cable.Name="=LINE01+c01-105W2"; Check(peer,true,"/105 switch P5 to the ET 200SP remote IO");
        stationView.Name=other.Name; stationView.Owner=other.Owner; stationView.Pins[0].Name=other.Pins[0].Name;
        Check(stationView,true,"/150 remote IO overview through /105 W2 to switch P5");
        view.Name=peer.Name; view.Pins[0].Name="P5"; Check(view,true,"cross-referenced P5 overview to switch and ET 200SP");
        view.Name=peer.Name="=LINE01+c01-105SW1:P1"; view.Pins[0].Name=peer.Pins[0].Name="P1";
        cable.Name="=LINE01+c01-105W1";
        var box=new BoxedDevice{Name="=LINE01+f01-BOX",SymbolName="DC",Pins=new[]{new Pin{Name="L+"},new Pin{Name="Ethernet 1"}}};
        wire.StartSymbolReference=box; wire.StartIndex=1; Check(view,true,"native enclosure Ethernet interface");
        wire.StartIndex=0; Check(view,false,"power terminal on the same enclosure");
        var plc=new PLC{SymbolName="PLCC",Pins=new[]{new Pin{Name="PROFINET"}}};
        wire.StartSymbolReference=plc; Check(view,true,"bus interface pin on PLC");
        var io=new Function{SymbolName="PLCCP",ParentFunction=plc,Pins=new[]{new Pin{Name="P1"}}};
        io.FunctionDefinition=new FunctionDefinition{FunctionCategory=Eplan.EplApi.Base.Enums.FunctionCategory.PLCTerminal,Group=1,Id=1};
        wire.StartSymbolReference=io;
        if(HasCabledNetworkRepresentation(view)) failures.Add("ordinary PLCCP P1 accepted without native bus evidence");
        io.Pins[0].Name="PROFINET"; Check(view,false,"renaming a digital input cannot create a bus interface");
        io.Pins[0].Name="P1"; io.Properties.FUNC_PLC_BUS_ADDRESS="  ";
        Check(view,false,"blank native bus address");
        io.Properties.FUNC_PLC_BUS_INTERFACENAME="-"; io.Properties.FUNC_PLC_BUS_ADDRESS="?";
        Check(view,false,"punctuation placeholders are not assigned bus data"); io.Properties.FUNC_PLC_BUS_INTERFACENAME="";
        io.Properties.FUNC_PLC_BUS_ADDRESS="192.0.2.20"; Check(view,true,"dedicated pin with assigned native bus address");
        io.Pins=new[]{new Pin{Name="P1"},new Pin{Name="PROFINET"}};
        Check(view,false,"device-wide bus data cannot turn an unrelated numbered pin into the port");
        wire.StartIndex=1; Check(view,true,"actual interface pin on a mixed device carrying native bus data"); wire.StartIndex=0;
        io.Pins=new[]{new Pin{Name="P1"}}; io.Properties.FUNC_PLC_BUS_ADDRESS=""; io.FunctionDefinition.Group=4;
        Check(view,true,"native PLCTerminal/4/1 bus definition");
        io.FunctionDefinition.Group=1; io.SymbolName="NWB1CPPO";
        io.Pins=new[]{new Pin{Name="L+"},new Pin{Name="X1 P1 R"}};
        Check(view,false,"power pin on a multi-pin network symbol");
        wire.StartIndex=1; Check(view,true,"actual data pin on a native network symbol"); wire.StartIndex=0;
        var aux=new Function{SymbolName="DCP",ParentFunction=box,Pins=new[]{new Pin{Name="X2"}}};
        aux.Properties.FUNC_PLC_BUS_INTERFACENAME="PN IO"; wire.StartSymbolReference=aux;
        Check(view,true,"separate native bus interface on a device box");
        aux.Properties.FUNC_PLC_BUS_INTERFACENAME=""; Check(view,false,"ordinary enclosure auxiliary pin");
        wire.StartSymbolReference=impostor; impostor.Pins[0].Name="PROFINET";
        Check(view,false,"relay contact with a communication-looking pin label");
        other.IsPlaced=false; wire.StartSymbolReference=other; Check(view,false,"unplaced network endpoint");
        other.IsPlaced=true; wire.StartIndex=7; Check(view,false,"nonexistent remote pin"); wire.StartIndex=0;
        var local=new InterruptionPoint{Name="=LINE01+c01-NET-P3",SymbolName="BPIN"};
        var remote=new InterruptionPoint{Name=local.Name,SymbolName="BPIN",Page=new Page{Name="=LINE01+f01/110"}};
        local.CrossReferencedObjectsAll=new object[]{remote}; remote.CrossReferencedObjectsAll=new object[]{local};
        var remoteWire=new Connection{StartSymbolReference=remote,EndSymbolReference=other,BoundCable=cable,
            ConnectionDefPoints=new[]{cdp}};
        remote.Page.Functions=new Function[]{other}; other.Page=remote.Page; other.Connections=new[]{remoteWire};
        wire.StartSymbolReference=local; Check(view,true,"cross-cabinet BPIN pair and remote cabled network port");
        remoteWire.BoundCable=new Cable{Name=cable.Name,SymbolName="CABDL"}; Check(view,false,"BPIN peer cable identity mismatch");
        remoteWire.BoundCable=cable;
        remote.Page.Functions=new Function[]{impostor}; impostor.Connections=new[]{remoteWire};
        remoteWire.EndSymbolReference=impostor; Check(view,false,"BPIN remote side terminates on relay");
        remoteWire.EndSymbolReference=other; remote.Page.Functions=new Function[]{other};
        remote.CrossReferencedObjectsAll=new object[]{local,new InterruptionPoint{Name=local.Name}};
        Check(view,false,"ambiguous remote branch"); remote.CrossReferencedObjectsAll=new object[]{local};
        remote.Page.Name="=LINE01+c01/110";
        if(!HasCabledNetworkRepresentation(view)) failures.Add("same-cabinet drawings rejected coupled BPIN to +f01 remote device");
        if(failures.Count!=0) {Console.Error.WriteLine(String.Join(" / ",failures)); Environment.Exit(1);}
        Check(view,true,"cross-cabinet devices represented on two +c01 pages");
        other.Owner="=LINE01+c01-105IO1"; other.Name=other.Owner+":X1 P1 R";
        Check(view,true,"same-cabinet endpoints on a reciprocally paired same cable");
        remote.Page.Functions=new Function[]{peer}; remoteWire.EndSymbolReference=peer;
        peer.Connections=new[]{wire,remoteWire}; Check(view,false,"both segments return to the same physical port");
        remote.Page.Functions=new Function[]{other}; remoteWire.EndSymbolReference=other; peer.Connections=new[]{wire};
        remoteWire.BoundCable=new Cable{Name=cable.Name,SymbolName="CABDL"};
        Check(view,false,"same-cabinet page does not waive native cable identity"); remoteWire.BoundCable=cable;
        remote.CrossReferencedObjectsAll=new object[0]; Check(view,false,"one-way reference is not a BPIN pair");
        remote.CrossReferencedObjectsAll=new object[]{local};
        remote.Page.Name="=LINE01+f01/110";
        local.CrossReferencedObjectsAll=new object[0]; Check(view,false,"unpaired same-name interruption");
        wire.StartSymbolReference=other;
        view.ManualPlacementType=DocumentType.Undefined; view.Page.PageType=DocumentType.Overview;
        Check(view,true,"inherited overview representation");
        view.ManualPlacementType=DocumentType.Circuit;
        Check(view,false,"unwired circuit representation cannot borrow its peer");
        view.ManualPlacementType=DocumentType.Overview;
        view.CrossReferencedObjectsAll=new object[0]; Check(view,false,"no native cross-reference"); view.CrossReferencedObjectsAll=new object[] {peer};
        peer.Name+="0"; Check(view,false,"similar DT"); peer.Name=view.Name;
        peer.Owner="=LINE+C-OTHER"; Check(view,false,"wrong owner"); peer.Owner=view.Owner;
        peer.Pins[0].Name="P2"; Check(view,false,"different port"); peer.Pins[0].Name="P1";
        peer.ManualPlacementType=DocumentType.Overview; Check(view,false,"only another overview"); peer.ManualPlacementType=DocumentType.Circuit;
        cdp.CableDefinitionLine=null; Check(view,false,"uncabled wire"); cdp.CableDefinitionLine=cable;
        wire.EndIndex=1; Check(view,false,"wrong physical pin"); wire.EndIndex=0;
        wire.StartSymbolReference=null; Check(view,false,"missing far endpoint"); wire.StartSymbolReference=other;
        cable.IsPlaced=false; Check(view,false,"unplaced cable"); cable.IsPlaced=true;
        wire.IsTemplate=true; Check(view,false,"template connection"); wire.IsTemplate=false;
        wire.RepresentationType=DocumentType.Graphics; Check(view,false,"graphical connection"); wire.RepresentationType=DocumentType.Circuit;
        wire.EndSymbolReference=other; Check(view,false,"wire belongs to another object"); wire.EndSymbolReference=peer;
        wire.StartSymbolReference=peer; wire.EndSymbolReference=other; Check(view,true,"opposite wire direction");
        peer.Connections=new Connection[0]; Check(view,false,"unwired peer"); Check(peer,false,"unwired physical port");
    }
}
"""
        r05_pin_rule = members("R05GateRules", "IsNetworkProtocolPin")
        r05_pin_regex = re.search(
            r"private static readonly Regex NetworkProtocolPinPattern = .*?;",
            (KIT / "R05GateRules.cs").read_text(encoding="utf-8"),
            re.DOTALL,
        ).group(0)
        host = host.replace(
            "class R05GateRules { public static bool HasZeroTerminalConnections(bool spare,int i,int e) { return !spare && i+e==0; } }",
            "class R05GateRules {\n"
            + "    public static bool HasZeroTerminalConnections(bool spare,int i,int e) { return !spare && i+e==0; }\n"
            + "    " + r05_pin_regex + "\n"
            + r05_pin_rule + "\n}",
        )
        run_recording_case(self, "NetworkOverview", host + production + checks)


@unittest.skipUnless(CSC.is_file(), "Offline PE verification uses the Windows C# compiler")
class ProtectiveEarthTerminalTests(unittest.TestCase):
    def test_pe_terminal_reads_back_the_definition_and_every_pin(self):
        production = members("EplanSchematicDsl", "AddTerminal", "ConfigureProtectiveEarthTerminal")
        run_recording_case(self, "ProtectiveEarth", PE_HOST.replace("// DSL_METHODS", production))

    def test_creation_rolls_back_wrong_symbol_and_each_failed_setter(self):
        production = members("EplanSchematicDsl", "AddTerminal", "ConfigureProtectiveEarthTerminal")
        run_recording_case(self, "TerminalRollback", PE_HOST.replace("// DSL_METHODS", production), "rollback")


# Only the project library and placement storage are simulated. Run AddTerminal
# itself so a failed conversion must also remove the ordinary terminal it created.
PE_HOST = r"""
using System;
using System.Linq;
using System.Collections.Generic;
using Eplan.EplApi.Base.Enums;
namespace Eplan.EplApi.Base.Enums {
    public enum FunctionCategory { Terminal, Other }
    public enum PinPotentialType { Undefined, PE }
}
public class Project {
    public bool HasPeSymbol, MissingDefinition, IgnoreDefinition, IgnorePotential;
    public string FailAt;
    public int PinCount = 3;
    public int Lookups;
    public void Write(string field) {
        if (FailAt == field) throw new InvalidOperationException(field);
    }
}
public class FunctionDefinition {
    public FunctionCategory FunctionCategory;
    public short Group, Id;
    public Pin[] ConnectionPoints = { new Pin(), new Pin() };
    public FunctionDefinition(Project project, FunctionCategory category, short group, short id) {
        project.Lookups++;
        if (project.MissingDefinition) throw new ArgumentException("missing catalog definition");
        FunctionCategory = category; Group = group; Id = id;
        if (category == FunctionCategory.Terminal && group == 6 && id == 3)
            foreach (var pin in ConnectionPoints) pin.PinPotential = PinPotentialType.PE;
    }
}
public class Pin {
    public bool IgnoresWrite;
    private PinPotentialType value;
    public PinPotentialType PinPotential {
        get { return value; }
        set { if (!IgnoresWrite) this.value = value; }
    }
}
public class Page { public Project Project = new Project(); public Terminal Last; public SymbolReference Placed; }
public struct PointD { }
public class SymbolVariant { public string SymbolName; }
public class Data {
    readonly Project project;
    public Data(Project project) { this.project = project; }
    public string FUNC_TEXT { set { project.Write("text"); } }
}
public class SymbolReference {
    public bool Removed;
    public bool IsValid { get { return !Removed; } }
    public void Remove() {
        if (Removed) throw new InvalidOperationException("removed twice");
        Removed = true;
    }
    public static SymbolReference Create(SymbolVariant symbol, Page page) {
        return page.Placed = page.Project.FailAt == "cast" ? new SymbolReference() :
            (page.Last = new Terminal(symbol, page.Project));
    }
}
public class Terminal : SymbolReference {
    public FunctionDefinition FunctionDefinition {
        get { return definition; }
        set { project.Write("definition"); if (!project.IgnoreDefinition) definition = value; }
    }
    public SymbolVariant SymbolVariant;
    public Pin[] Pins;
    public bool IsMainTerminal { set { project.Write("main"); } }
    public PointD Location { set { project.Write("location"); } }
    public string Name { set { project.Write("name"); } }
    public Data Properties;
    private readonly Project project;
    private FunctionDefinition definition;
    public Terminal(SymbolVariant symbol, Project project) {
        this.project = project; SymbolVariant = symbol; Properties = new Data(project);
        bool nativePe = symbol.SymbolName == "X2_PE";
        // These records represent existing library defaults, independent of the
        // lookup being tested. The native PE uses a library-specific definition.
        definition = new FunctionDefinition(new Project(), FunctionCategory.Terminal, 1, (short)(nativePe ? 9 : 1));
        Pins = Enumerable.Range(0, project.PinCount).Select(i => new Pin {
            PinPotential = nativePe ? PinPotentialType.PE : PinPotentialType.Undefined,
            IgnoresWrite = i == project.PinCount - 1 && project.IgnorePotential
        }).ToArray();
    }
}
static class Program {
    public enum TerminalKind { FeedThrough, Neutral, ProtectiveEarth }
    static string Localized(string s) { return s; }
    static SymbolVariant Variant(Page page, string library, string name, int variant) {
        if (name == "X2_PE" && !page.Project.HasPeSymbol) throw new ArgumentException("absent variant");
        return new SymbolVariant { SymbolName = name };
    }
    // DSL_METHODS
    static Terminal Place(Page page, FunctionDefinition candidate = null) {
        return AddTerminal(page, "=LINE+c01-X1", "PE", new PointD(), TerminalKind.ProtectiveEarth,
                           functionDefinition: candidate);
    }
    static void Reject(Project simulated, string cause, FunctionDefinition candidate = null) {
        var page = new Page { Project = simulated };
        try { Place(page, candidate); } catch (InvalidOperationException error) {
            if (page.Last == null || !page.Last.Removed || !error.Message.Contains("X1:PE") ||
                !error.Message.Contains(simulated.HasPeSymbol ? "X2_PE" : "X2_NB") || error.InnerException == null)
                throw new Exception("Missing rollback or PE diagnosis for " + cause);
            return;
        }
        throw new Exception("A terminal with " + cause + " was accepted as protective earth");
    }
    static void CheckRollback() {
        var leaks = new List<string>();
        foreach (string step in new[] { "cast", "definition", "location", "name", "main", "text" }) {
            var page = new Page();
            var existing = AddTerminal(page, "-X1", "1", new PointD());
            page.Project.FailAt = step;
            var definition = new FunctionDefinition(page.Project, FunctionCategory.Terminal, 1, 1);
            try {
                AddTerminal(page, "-X1", "2", new PointD(), description: "new terminal", functionDefinition: definition);
                throw new Exception("Expected " + step + " to fail");
            }
            catch (InvalidCastException) { if (step != "cast") throw; }
            catch (InvalidOperationException error) { if (error.Message != step) throw; }
            if (page.Placed == null || page.Placed.IsValid || !existing.IsValid) leaks.Add(step);
        }
        if (leaks.Count != 0) throw new Exception("Terminal rollback failed for " + String.Join(", ", leaks));
    }
    static void Main(string[] args) {
        if (args.Contains("rollback")) {
            try { CheckRollback(); }
            catch (Exception error) { Console.Error.WriteLine(error.Message); Environment.ExitCode = 1; }
            return;
        }
        foreach (bool native in new[] { false, true }) {
            var page = new Page();
            page.Project.HasPeSymbol = native;
            var terminal = Place(page);
            if (terminal.Removed || terminal.FunctionDefinition.Id != (native ? 9 : 3) ||
                (!native && terminal.FunctionDefinition.Group != 6) ||
                terminal.Pins.Any(pin => pin.PinPotential != PinPotentialType.PE) ||
                page.Project.Lookups != (native ? 0 : 1))
                throw new Exception("Incorrect symbol, function or potential on a PE terminal");
        }
        Reject(new Project { MissingDefinition = true }, "missing library entry");
        Reject(new Project { IgnoreDefinition = true }, "discarded definition");
        Reject(new Project { IgnorePotential = true }, "unconverted bridge pin");
        Reject(new Project { PinCount = 1 }, "one conducting pin");
        var alternative = new FunctionDefinition(new Project(), FunctionCategory.Terminal, 4, 27);
        Reject(new Project { HasPeSymbol = true }, "non-PE library definition on native PE symbol", alternative);
        foreach (var pin in alternative.ConnectionPoints) pin.PinPotential = PinPotentialType.PE;
        var overridden = Place(new Page(), alternative);
        if (!Object.ReferenceEquals(overridden.FunctionDefinition, alternative) ||
            overridden.Pins.Any(pin => pin.PinPotential != PinPotentialType.PE))
            throw new Exception("Project-specific protective-earth definition was not applied");
    }
}
"""


class NativeLayoutContracts(unittest.TestCase):
    @unittest.skipUnless(CSC.is_file(), "Requires the Windows C# compiler")
    def test_generate_pages_evicts_article_state_before_close_even_on_failure(self):
        generate = members("EplanProjectCli.Commands", "GeneratePages")
        end_of_generation = generate.index("result = EplanStandardGenerators.Generate(")
        close = generate[generate.index("finally", end_of_generation):generate.index("if (titleChanges.Count", end_of_generation)]
        clear = members("EplanProjectCli.ProjectArticles", "ClearProjectArticleState")
        host = r"""
using System;
using System.Collections.Generic;
class Project {
    public bool IsValid = true;
    public Action BeforeClose;
    public void Close() { BeforeClose(); IsValid = false; }
}
static class EplanApiToolkit { public static void BeginPanelPlacement() {} }
static class EplanProjectCli {
    static readonly Dictionary<string, object> PanelArticles = new Dictionary<string, object>();
    static string ProjectStateKey(Project project) { return project.IsValid ? "same.elk" : null; }
    // CLEAR_STATE
    static void Main() {
        try { CheckSessions(); }
        catch (Exception error) { Console.Error.WriteLine(error.Message); Environment.ExitCode = 1; }
    }
    static void CheckSessions() {
        foreach (bool fail in new[] { false, true }) {
            var project = new Project();
            project.BeforeClose = () => {
                if (PanelArticles.Count != 0) throw new Exception("generate-pages closed with cached article handles");
            };
            try {
                try {
                    PanelArticles.Add(ProjectStateKey(project), new object());
                    if (fail) throw new ApplicationException("generation failed");
                }
                // GENERATOR_FINALLY
            } catch (ApplicationException) { if (!fail) throw; }
            if (project.IsValid || PanelArticles.ContainsKey(ProjectStateKey(new Project())))
                throw new Exception("A reopened project inherited the closed session");
        }
    }
}
"""
        run_recording_case(self, "GeneratedPageSession", host.replace("// CLEAR_STATE", clear)
                           .replace("// GENERATOR_FINALLY", close))

    def test_final_drawing_stage_applies_to_explicit_and_automatic_pages(self):
        dispatch = (KIT / (GEN + ".cs")).read_text(encoding="utf-8-sig")
        self.assertIn("PlaceDrawingDetails(drawing);", dispatch)
        details = members(DETAILS, "PlaceDrawingDetails")
        for name in ("FitTerminalStripLabels", "FitInterruptionReferenceLabels",
                     "PlaceFieldLocationBoxes", "FitFieldCableLabels", "ArrangePlcRelayContactImages"):
            self.assertIn(name + "(drawing);", details)

    def test_definition_uses_real_strip_identity_without_number_or_inherited_equal(self):
        place = members(AUTO, "PlaceDeclaredStripDefinitions")
        self.assertIn("firstByStrip.TryGetValue(full", place)
        self.assertIn("strip.Name = full", place)
        self.assertIn("TerminalStripLabelAnchor(first.Location", place)
        fit = members(AUTO, "FitTerminalStripLabels")
        self.assertIn("FUNC_FULLDEVICETAG", fit)
        self.assertIn("FUNC_PINORTERMINALNUMBER", fit)
        self.assertIn("Property(20006)", fit)
        self.assertIn("BottomRight", fit)
        self.assertIn("if (definition && item.Pins.Length == 0)", fit)
        self.assertIn("IsTerminalStripDefinitionRow", members(CIRCUIT, "AutoCircuit"))
        self.assertIn("IsTerminalStripDefinitionRow", members(PLC, "AutoPlc"))

    def test_real_plc_properties_and_native_contact_image_readback(self):
        auto = members(PLC, "AutoPlc")
        self.assertIn("Above = PlcUpperRow(drawing, point)", auto)
        self.assertIn("PlacePlcTerminalCaptions", auto)
        self.assertIn("FUNC_PLCADDRESS", members(PLC, "PlacePlcTerminalCaptions"))
        images = members(PLC, "ArrangePlcRelayContactImages")
        self.assertIn("image.Create(coil, true)", images)
        self.assertLess(images.index("image.Location ="), images.index("image.AutoAlign = false"))
        self.assertIn("image.GetBoundingBox()", images[images.index("image.AutoAlign = false"):])
        self.assertIn("occupied.Add(selected)", images)

    def test_plc_page_shares_field_rail_levels_by_side(self):
        auto = members(PLC, "AutoPlc")
        self.assertLess(auto.index("var fieldRailLevels"), auto.index("PlacePlcFieldRail(drawing"))
        rail = members(PLC, "PlacePlcFieldRail")
        self.assertIn("fieldRailLevels[upper]", rail)
        self.assertLess(rail.index("ReservePlcFieldRailLevel"), rail.index("NativePath(drawing"))

    def test_field_valves_keep_native_cabdl_cores_and_structure(self):
        reference = json.loads((KIT.parents[1] / "templates/project-spec.r05-reference.json").read_text(encoding="utf-8"))
        field = next(p for p in reference["fieldPages"] if p.get("valveCables"))
        self.assertGreaterEqual(len(field["valveCables"]), 2)
        self.assertTrue(all(v["wireCount"] == 2 and v["tag"] for v in field["valveCables"]))
        self.assertTrue(any(len(r["branches"]) >= 2 for r in field["commonRails"]))
        self.assertTrue(field["locationBoxes"][0]["location"])
        circuit = members(CIRCUIT, "AutoCircuit")
        self.assertIn('drawing.Spec.Section == "safetyPages" ? 0', circuit)
        self.assertIn("Key(leg.Feed.Symbol, leg.Feed.Index)", members(CIRCUIT, "PlaceSharedCircuitBuses"))
        self.assertLess(circuit.index("PlaceValveCable(drawing"), circuit.index("PlaceSharedCircuitBuses"))
        cables = members(DETAILS, "FitFieldCableLabels")
        self.assertIn("Property(20010)", cables)
        self.assertIn("Property(31004)", cables)
        self.assertNotIn("Property(31011)", cables)
        self.assertNotIn("Property(31002)", cables)
        self.assertIn("point.PropertyPlacements.ToArray()", cables)
        self.assertIn("drawing.PathSegments", cables)
        fit = members(DETAILS, "FitCableText")
        self.assertIn("text.GetBoundingBox()", fit)
        self.assertIn("occupied.Any(bounds.Touches)", fit)
        loc = members(DETAILS, "PlaceSpecLocationBox")
        self.assertIn('"SPECIAL", "SC"', loc)
        self.assertIn("SetLogicalArea", loc)
        self.assertIn("StyleId = 1", loc)
        groups = members(DETAILS, "PlaceFieldLocationBoxes")
        self.assertIn("IsPointInsideLogicalArea", groups)
        self.assertIn("FitFieldBox", groups)


# The doubles below stand in for native pin positions, movements and visible bounds.
# The contact-image double mirrors the EPLAN setter which enables AutoAlign.
HOST = r"""
using System;
using System.Collections.Generic;
using System.Linq;
using Map = System.Collections.Generic.Dictionary<string, object>;
namespace Eplan.EplApi.Base.Enums { enum FunctionCategory { Coil, Other } }
class Checks {
    struct PointD {
        public double X, Y;
        public PointD(double x, double y) { X = x; Y = y; }
    }
    class PowerArea {
        public double Bottom = 0, Top = 140, Left = 0, Right = 220, Grid = 4;
        public double Snap(double v) { return Grid * Math.Round(v / Grid, MidpointRounding.AwayFromZero); }
        public void RequireInside(PointD p) { Need(p.X >= Left && p.X <= Right && p.Y >= Bottom && p.Y <= Top, "frame"); }
    }
    class PinBase { public enum Directions { Up, Down, Left, Right } public Directions Direction; }
    class VariantData { public string SymbolName = "K"; public PinBase[] ConnectionPoints; }
    class SymbolReference { public PointD Location; }
    class InterruptionPoint : SymbolReference {}
    class Definition {
        public Eplan.EplApi.Base.Enums.FunctionCategory FunctionCategory = Eplan.EplApi.Base.Enums.FunctionCategory.Coil;
    }
    class Function : SymbolReference {
        public bool IsValid = true, IsPlaced = true, IsMainFunction = true;
        public string Name;
        public Definition FunctionDefinition = new Definition();
        public VariantData SymbolVariant = new VariantData();
        public G.ContactImage ContactImage;
        public PointD[] Pins = new PointD[0];
        public PointD[] GetBoundingBox() {
            return new[] {new PointD(Location.X - 3, Location.Y - 4), new PointD(Location.X + 3, Location.Y + 4)};
        }
    }
    static class EplanProjectCli {
        public static double[] VerifiedDrawingBounds(Page page) {return new[] {0d, 0d, 220d, 140d};}
    }
    struct RectangleD {public PointD LowerLeft, UpperRight;}
    static List<Map> boxes = new List<Map>();
    static void PlaceSpecLocationBox(Drawing d, IDictionary<string, object> loc) {boxes.Add(new Map(loc));}
    static class G {
        public class TextBase {public enum JustificationType {MiddleLeft, MiddleRight}}
        public class PropertyPlacement {
            public PointD Location;
            public bool IsDocked, IsVisible;
            public double Height, Rotation;
            public TextBase.JustificationType Justification;
            public PointD[] GetBoundingBox() {throw new InvalidOperationException("Connection text has no glyphs yet.");}
        }
        public class ContactImage {
            PointD origin;
            public bool AutoAlign = true, Empty;
            public int Writes;
            public PointD Location {
                get {return origin;}
                set {origin = value; AutoAlign = true; Writes++;}
            }
            public void Create(Function owner, bool visible) {owner.ContactImage = this; origin = owner.Location;}
            public PointD[] GetBoundingBox() {
                if (Empty) return new PointD[0];
                return new[] {new PointD(origin.X - 11, origin.Y - 5), new PointD(origin.X + 15, origin.Y + 8)};
            }
        }
    }
    class Page {
        public List<Function> Functions = new List<Function>();
        public IEnumerable<Function> AllFirstLevelPlacements {get {return Functions;}}
    }
    class Sheet {public string Section = "plcModulePages";}
    class Drawing {
        public Page Page = new Page();
        public Sheet Spec = new Sheet();
        public Dictionary<string, SymbolReference> Functions = new Dictionary<string, SymbolReference>();
        public List<Tuple<PointD, PointD>> PathSegments = new List<Tuple<PointD, PointD>>();
        public int Expects, Nets;
    }
    class PowerPin {
        public PointD Point;
        public string Name = "1", Id = "pin";
        public SymbolReference Symbol = new SymbolReference();
        public int Index = 0;
        public PinBase.Directions Facing;
    }
    static class EplanSchematicDsl {
        public enum TeeStem {Up, Down}
        public static int Tees, Corners;
        public static void AddTee(Page page, PointD point, TeeStem stem) {Tees++;}
        public static void AddCorner(Page page, PointD point, bool right, bool above) {Corners++;}
    }
    static void Need(bool ok, string text) {if (!ok) throw new Exception(text);}
    static bool Near(double a, double b) {return Math.Abs(a-b) < .001;}
    static PowerArea ReadPowerArea(Page page) {return new PowerArea();}
    static string Name(IDictionary<string, object> row, string key) {return row.ContainsKey(key) ? (string)row[key] : "";}
    static string Required(IDictionary<string, object> row, string key) {return (string)row[key];}
    static int Integer(IDictionary<string, object> row, string key, int fallback) {return (int)row[key];}
    static VariantData Variant(Drawing d, string lib, string symbol, int v) {
        return new VariantData {ConnectionPoints = new[] {new PinBase {Direction = PinBase.Directions.Down}}};
    }
    static string Key(SymbolReference s, int i) {return s.GetHashCode() + ":" + i;}
    static PointD AbsolutePin(SymbolReference s, int i) {return ((Function)s).Pins[i];}
    static PinBase.Directions PinDirection(PowerPin pin) {return pin.Facing;}
    static void TrackAutoNet(Drawing d, PowerPin pin, string net) {d.Nets++;}
    static void Expect(Drawing d, SymbolReference a, int p, SymbolReference b, int q) {d.Expects++;}
    static void NativePath(Drawing d, PointD[] path) {
        for (int i = 1; i < path.Length; i++) {
            var a = path[i-1]; var b = path[i];
            Need(Near(a.X,b.X) != Near(a.Y,b.Y), "nonzero orthogonal segment");
            Need(!d.PathSegments.Any(s => InteriorCrosses(a,b,s.Item1,s.Item2)), "crossed existing conductor");
            d.PathSegments.Add(Tuple.Create(a,b));
        }
    }
"""

CASES = r"""
    static void StripAndPhases() {
        foreach (double grid in new[] {2d,4d,8d}) {
            var anchor = TerminalStripLabelAnchor(new PointD(40,20), grid);
            Need(anchor.X >= 28 && anchor.X <= 34, "strip caption 6 to 12 mm left");
        }
        foreach (string symbol in new[] {"TDEF", "XDP"})
            Need(IsTerminalStripDefinitionRow(new Map {{"symbol",symbol}}), "native strip identity " + symbol);
        Need(!IsTerminalStripDefinitionRow(new Map {{"symbol","X2_NB"}}), "electrical terminal is not a strip definition");
        var area = new PowerArea();
        var phases = Enumerable.Range(0,5).Select(i => new PointD(48 + 8*i, 120)).ToArray();
        var fitted = FitBreakerInfeedRows(phases, area);
        var occupied = new List<double[]>();
        for (int i=0; i<fitted.Length; i++) {
            Need(fitted[i].X == phases[i].X, "preserve phase lanes");
            if (i>0) Need(fitted[i].Y - fitted[i-1].Y >= 6, "neighbouring phase captions staggered");
            var box = FindInterruptionLabelBox(fitted[i], 34, i==0 ? 24 : 8, false,
                new[] {0d,0d,220d,140d}, occupied);
            Need(box != null && !occupied.Any(b => box[0]<b[2] && box[2]>b[0] &&
                 box[1]<b[3] && box[3]>b[1]), "star and phase cross references");
            occupied.Add(box);
        }
    }

    static void PlcCoils() {
        var d = new Drawing();
        Need(PlcUpperRow(d,new Map {{"direction","DI"}}), "DI above");
        Need(!PlcUpperRow(d,new Map {{"direction","DO"}}), "DO below");
        Need(!PlcUpperRow(d,new Map {{"direction","DI"},{"moduleSide","bottom"}}), "honour explicit side");
        Need(!PlcUpperRow(d,new Map {{"direction","DI"},{"variant",1}}), "honour verified variant");
        for (int i=0;i<8;i++) {
            var coil = new Function {Name = "coil" + i, Location = new PointD(26+i*24,90)};
            if (i%2==0) coil.ContactImage = new G.ContactImage {Empty=true};
            d.Page.Functions.Add(coil);
        }
        d.PathSegments.Add(Tuple.Create(new PointD(10,65),new PointD(210,65)));
        ArrangePlcRelayContactImages(d);
        var cells = new List<double[]>();
        foreach (var coil in d.Page.Functions) {
            var image = coil.ContactImage;
            Need(image != null && !image.AutoAlign && image.Writes==1, "saved native manual contact image");
            var p=image.Location; var native=image.GetBoundingBox();
            double[] box = image.Empty ? new[] {p.X-12,p.Y-6,p.X+12,p.Y+6} : PlcRectangle(native[0],native[1]);
            Need(box[0]>=0 && box[1]>=0 && box[2]<=220 && box[3]<=140, "contact image in frame");
            Need(!cells.Any(other=>PlcOverlap(box,other)), "eight separate image regions");
            Need(!PlcOverlap(box,new[] {10d,65d,210d,65d}), "clear live conductor");
            cells.Add(box);
        }
    }

    static PowerPin BusPin(double x, double y, PinBase.Directions facing) {
        return new PowerPin {Point=new PointD(x,y), Facing=facing};
    }
    static void PlcRailLevels() {
        foreach (double sign in new[] {-1d,1d}) {
            var area = new PowerArea();
            var drawing = new Drawing();
            var levels = new List<double>();
            var foreign = new List<PointD>();
            var facing = sign > 0 ? PinBase.Directions.Up : PinBase.Directions.Down;
            double nominal = 72 + sign*8;
            var taps = new[] {BusPin(40,72,facing),BusPin(64,72,facing)};
            double first = ReservePlcFieldRailLevel(drawing,area,"first",levels,nominal,sign,28,false,taps,foreign);
            Need(first == nominal, "first rail retains its nominal Y");
            NativePath(drawing,new[] {new PointD(28,first),new PointD(64,first)});
            foreach (var tap in taps)
                NativePath(drawing,new[] {tap.Point,new PointD(tap.Point.X,first)});
            var secondTaps = new[] {BusPin(100,72,facing),BusPin(124,72,facing)};
            double second = ReservePlcFieldRailLevel(drawing,area,"second",levels,nominal,sign,88,true,secondTaps,foreign);
            Need(second == first + sign * 2 * area.Grid, "same-side rails move out by exactly two grid intervals");
            double third = ReservePlcFieldRailLevel(drawing,area,"third",levels,nominal,sign,148,false,
                new[] {BusPin(160,72,facing)},foreign);
            Need(third == first + sign * 4 * area.Grid && levels.Count==3, "successive occupied tracks are skipped");

            var blocked = new[] {BusPin(52,72,facing),BusPin(116,72,facing)};
            bool rejected = false;
            try {ReservePlcFieldRailLevel(drawing,area,"crossing",levels,nominal,sign,40,false,blocked,foreign);}
            catch (ArgumentException) {rejected = true;}
            Need(rejected && levels.Count==3 && drawing.PathSegments.Count==3,
                "an outer tap crossing the inner live net must not create a half-drawn rail");

            var boundary = sign>0 ? area.Top-area.Grid : area.Bottom+area.Grid;
            var edge = new List<double> {boundary};
            rejected = false;
            try {ReservePlcFieldRailLevel(new Drawing(),area,"edge",edge,boundary,sign,140,false,
                new[] {BusPin(164,boundary-sign*8,facing)},foreign);}
            catch (ArgumentException) {rejected = true;}
            Need(rejected && edge.Count==1, "a two-grid shift beyond the frame fails without consuming a track");
        }
    }
    static void CircuitBuses() {
        foreach (int n in new[] {2,3,4}) foreach (bool reverse in new[] {false,true}) {
            var d = new Drawing();
            var area = new PowerArea();
            var feed=BusPin(100,reverse ? 30 : 100,reverse ? PinBase.Directions.Up : PinBase.Directions.Down);
            var taps=Enumerable.Range(0,n).Select(i=>BusPin(100+(i-(n-1)/2.0)*24,reverse ? 100 : 30,
                reverse ? PinBase.Directions.Down : PinBase.Directions.Up)).ToArray();
            EplanSchematicDsl.Tees=0; EplanSchematicDsl.Corners=0;
            var paths=PlaceCircuitBus(d,area,"verified feed",feed,taps);
            Need(paths.Select(path=>path.Last().Y).Distinct().Count()==1, "one horizontal bus");
            Need(d.Nets==n+1 && d.Expects==n && EplanSchematicDsl.Tees==n-1 &&
                EplanSchematicDsl.Corners==2, "each tap has a native junction and electrical evidence");
        }
    }

    static void CablesAndBoxes() {
        var line = new DetailRegion(60,10,60,120);
        var occupied = new List<DetailRegion> {line};
        var owner = new SymbolReference {Location = new PointD(60,65)};
        foreach (var core in new[] {false,true,true}) {
            var label = new G.PropertyPlacement();
            int before = occupied.Count;
            FitCableText(owner,label,owner.Location,core ? "2" : "+F02-200W1",core,occupied,new[] {0d,0d,220d,140d});
            Need(label.IsVisible && !label.IsDocked && occupied.Count == before+1, "fitted native cable/core label");
            Need(!occupied.Take(before).Any(occupied.Last().Touches), "label clear of wire and earlier captions");
        }
        var devices = new[] {new Function {Location=new PointD(50,25)}, new Function {Location=new PointD(150,25)}};
        boxes.Clear();
        FitFieldBox(new Drawing(),"=LINE+F02",devices,new List<DetailRegion>{new DetailRegion(96,10,100,42)});
        Need(boxes.Count==2 && boxes.All(b=>(string)b["location"]=="F02" && (string)b["plant"]=="LINE"),
            "preserve off-cabinet structure on both sides of neighboring equipment");
    }
    public static void Main(string[] args) {
        switch(args[0]) {
            case "strip-phases": StripAndPhases(); break;
            case "plc-coils": PlcCoils(); break;
            case "plc-rail-levels": PlcRailLevels(); break;
            case "circuit-buses": CircuitBuses(); break;
            case "cables-boxes": CablesAndBoxes(); break;
            default: throw new ArgumentException("Unknown test.");
        }
    }
}
"""


@unittest.skipUnless(CSC.is_file(), "Offline geometry uses the Windows .NET Framework C# compiler")
class OfflineNativeLayout(unittest.TestCase):
    def test_production_geometry(self):
        source = (KIT / (DETAILS + ".cs")).read_text(encoding="utf-8-sig")
        start = source.index("        private struct DetailRegion")
        region = source[start:source.index("\n        }", start) + len("\n        }")]
        code = "\n".join([
            HOST, region,
            members(GEN, "Has", "IsOutput", "InteriorCrosses"),
            members(AUTO, "TerminalStripLabelAnchor", "IsTerminalStripDefinitionRow", "FitBreakerInfeedRows"),
            members(IP, "FindInterruptionLabelBox"),
            members(PLC, "PlcUpperRow", "ArrangePlcRelayContactImages", "PlcRectangle", "PlcOverlap",
                    "RequirePlcInside", "ReservePlcFieldRailLevel"),
            members(CIRCUIT, "PlaceCircuitBus", "CircuitBusLead", "ClearCircuitBus", "CircuitSegmentsTouch",
                    "CircuitLead", "OnCircuitSegment"),
            members(DETAILS, "FitCableText", "FitFieldBox"), CASES,
        ])
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder)
            source_file, exe = path / "Geometry.cs", path / "Geometry.exe"
            source_file.write_text(code, encoding="utf-8")
            compiler = subprocess.run([CSC, "/nologo", "/langversion:5", "/codepage:65001", "/nowarn:0649",
                                       f"/out:{exe}", source_file], capture_output=True, text=True, errors="replace", timeout=35)
            self.assertEqual(compiler.returncode, 0, (compiler.stdout or "") + (compiler.stderr or ""))
            for case in ("strip-phases", "plc-coils", "plc-rail-levels", "circuit-buses", "cables-boxes"):
                with self.subTest(case=case):
                    run = subprocess.run([exe, case], capture_output=True, text=True, errors="replace", timeout=15)
                    self.assertEqual(run.returncode, 0, (run.stdout or "") + (run.stderr or ""))


@unittest.skipUnless(CSC.is_file(), "Offline label layout uses the .NET Framework C# compiler")
class OfflineLeftLabels(unittest.TestCase):
    def test_left_labels_are_idempotent_with_a_deferred_article_reference(self):
        host = r"""
using System;
using System.Linq;
using System.Collections.Generic;
struct AnyPropertyId { public int AsInt, Index; }
struct PointD { public double X,Y; public PointD(double x,double y){X=x;Y=y;} }
static class Properties {
    public static class Function {
        public static AnyPropertyId FUNC_TEXT = new AnyPropertyId {AsInt=20011},
            FUNC_TEXT_AUTOMATIC = new AnyPropertyId {AsInt=20031}, FUNC_ARTICLE_PARTNR = new AnyPropertyId {AsInt=20100};
    }
}
class SymbolReference {
    public bool UseLocalPropertyPlacements;
    public int Switches;
    public List<G.PropertyPlacement> PropertyPlacements = new List<G.PropertyPlacement>();
    public void SwitchLocalPropertyPlacements(bool local) {
        Switches++; UseLocalPropertyPlacements=local;
        // The host recopies the symbol defaults each time local placement is selected.
        PropertyPlacements.Clear();
        foreach (var id in new[] {20005,20006,20009,20010,20011,20012,20031,20100,20101,20106,20022,20017})
            new G.PropertyPlacement().Create(this,new AnyPropertyId {AsInt=id});
    }
}
class Function : SymbolReference {
    public string Name="=DEMO+C01-K1";
    public bool Abbreviates, IsMainFunction=true;
    string visible="=";
    public string VisibleName {get {return visible;} set {visible=Abbreviates ? "=" : value; Name=value;}}
    public object[] ArticleReferences = new object[0];
    public Values Properties = new Values();
    public class Value { public bool IsEmpty; }
    public class Values {
        public Value FUNC_TEXT = new Value();
        public Value[] FUNC_ARTICLE_PARTNR = {new Value {IsEmpty=true}, new Value()};
    }
}
static class G {
    public class TextBase {public enum JustificationType {TopLeft,TopRight}}
    public class PropertyPlacement {
        SymbolReference owner;
        public AnyPropertyId DisplayedProperty;
        public PointD Location;
        public double Height;
        public bool IsVisible,IsDocked;
        public TextBase.JustificationType Justification;
        public void Create(SymbolReference f,AnyPropertyId property) {
            owner=f; DisplayedProperty=property; f.PropertyPlacements.Add(this);
        }
        public void Remove() {owner.PropertyPlacements.Remove(this);}
    }
}
static class EplanApiToolkit {
"""
        checks = r"""
    static void Need(bool value,string name) {if (!value) throw new Exception(name);}
    public static void Main() {
        foreach (bool abbreviated in new[] {false,true}) {
            var f=new Function {Abbreviates=abbreviated};
            f.Properties.FUNC_TEXT.IsEmpty=abbreviated;
            G.PropertyPlacement pin=null,reference=null;
            for (int repeat=0; repeat<2; repeat++) {
                ArrangeLeftLabels(f,-7,8,3,1.5);
                var rows=f.PropertyPlacements;
                Need(f.Switches==1 && rows.Count==5, "one localization, exactly three left labels and two kept properties");
                Need(f.Name=="=DEMO+C01-K1", "keep the identifying name after setting VisibleName");
                if (!abbreviated) Need(f.VisibleName=="+C01-K1","show the cabinet-qualified DT");
                var expected=new[] {abbreviated ? 20006 : 20010, abbreviated ? 20031 : 20011, 20100};
                for (int i=0;i<expected.Length;i++) {
                    var label=rows.Single(p=>p.DisplayedProperty.AsInt==expected[i]);
                    Need(label.Location.X==-7 && label.Location.Y==8-3*i && label.Height==1.5 &&
                        label.IsVisible && !label.IsDocked && label.Justification==G.TextBase.JustificationType.TopRight,
                        "one row in the correct position and alignment");
                    if (i==2) Need(label.DisplayedProperty.Index==1 && f.IsMainFunction && f.ArticleReferences.Length==0,
                        "main device shows its index-one part before an ArticleReference is available");
                }
                var keptPin=rows.Single(p=>p.DisplayedProperty.AsInt==20022);
                var keptReference=rows.Single(p=>p.DisplayedProperty.AsInt==20017);
                if (repeat==1) Need(keptPin==pin && keptReference==reference,"keep original pin and cross-reference placements");
                pin=keptPin; reference=keptReference;
            }
        }
    }
}
"""
        production = members("EplanSchematicDsl", "ArrangeLeftLabels", "IsLeftLabelProperty",
                             "Property", "ShowArticlePartNr", "ReplaceLabel")
        code = "\n".join([host, members("EplanApiToolkit", "AppendProperty"), "}", "class LabelCase {",
                          production, checks])
        run_recording_case(self, "LeftLabels", code)

