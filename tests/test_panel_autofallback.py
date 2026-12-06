"""Run panel placement and default-report decisions on synthetic data without starting EPLAN."""

import os
from pathlib import Path
import re
import subprocess
import tempfile
import unittest

if __package__:
    from .test_r05_dsl_engine import STUBS as BUILDER_STUBS
else:
    from test_r05_dsl_engine import STUBS as BUILDER_STUBS

KIT = Path(__file__).resolve().parents[1] / "runtime" / "eplan-api-kit"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
PANEL = "EplanStandardGenerators.AutoPanel"
DELIVERY = "EplanProjectCli.Deliverables"
ARTICLES = "EplanProjectCli.ProjectArticles"


def members(filename, *names):
    """Compile the production members verbatim, substituting only the licensed host objects."""
    return "\n".join(overloads(filename, name)[0] for name in names)


def overloads(filename, name):
    source = (KIT / (filename + ".cs")).read_text(encoding="utf-8-sig")
    result = []
    declaration = rf"^        (?:private|internal|public) static [^\n]+? {name}\("
    for match in re.finditer(declaration, source, re.M):
        stop = source.index("\n        }", match.end()) + len("\n        }")
        result.append(source[match.start():stop])
    if not result:
        raise AssertionError(f"Missing {filename}.{name}")
    return result


HEADER = """
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Map = System.Collections.Generic.Dictionary<string,object>;
"""

CHECKS = """
    // Distinct, valid 1 x 1 RGB PNGs so portability tests can detect a filename collision.
    static readonly byte[] WhitePixel = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4//8/AAX+Av4N70a4AAAAAElFTkSuQmCC");
    static readonly byte[] BluePixel = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGNQCF0PAAG9ASW04UKkAAAAAElFTkSuQmCC");
    static void Need(bool ok, string detail) {
        if (!ok) throw new Exception(detail);
    }
    static bool Near(double a, double b) { return Math.Abs(a - b) < .001; }
"""

REPORT_TYPES = """
    class Function { public string SymbolName = ""; }
    class Cable : Function {} class Terminal : Function {} class TerminalStrip : Function {} class PLC : Function {}
    enum DocumentType { TitlePage, TableOfContents, PartsSumList, TerminalLineupDiagram,
        TerminalConnectiondiagram, TerminalStripOverview, CableOverview, InterconnectDiagram, PLCDiagram, PLCCardOverview, Circuit }
"""


def report_declarations():
    delivery = (KIT / (DELIVERY + ".cs")).read_text(encoding="utf-8-sig")
    release = (KIT / "EplanProjectCli.Release.cs").read_text(encoding="utf-8-sig")
    report = delivery[delivery.index("        private sealed class RequiredReport"):
                      delivery.index("        private static IEnumerable<RequiredReport> RequiredReportTypes")]
    extensions = release[release.index("        private static readonly KeyValuePair<DocumentType, string>[]"):
                         release.index("        private static int BuildReports")]
    return report + extensions + "static string Symbol(Function f) { return f.SymbolName; }\n"


def panel_geometry_rules():
    return "static class R05GateRules {" + members("R05GateRules","HasInteriorDetail") + "}"


def macro_health_members():
    return members(ARTICLES, "HealthyPanelMacro", "PanelArcPoints", "PanelImageExists", "ResolvePanelImage",
                   "ValidPanelImage", "ValidPanelPng", "ValidPanelSvg", "SelectPanelMacro")


@unittest.skipUnless(CSC.is_file(), "Windows .NET Framework C# compiler is required")
class PanelAutoFallbackTests(unittest.TestCase):
    def exercise(self, methods, cases, stubs="", sources=()):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            source, program = folder / "Checks.cs", folder / "Checks.exe"
            source.write_text(HEADER + stubs + "\nstatic class Checks {" + CHECKS + methods
                              + "\n public static void Main() {try {" + cases +
                              "\n} catch(Exception e){Console.Error.WriteLine(e.GetType().FullName + \" \" + e.Message);"
                              "Console.Error.WriteLine(e.StackTrace);Environment.ExitCode=1;}}}", encoding="utf-8")
            for command in ([CSC, "/nologo", "/codepage:65001", "/langversion:5", "/r:System.Web.Extensions.dll",
                             f"/out:{program}", source, *sources], [program]):
                result = subprocess.run(command, cwd=folder, capture_output=True, text=True,
                                        encoding="utf-8", errors="replace", timeout=40)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_terminal_strip_legend_covers_only_the_real_contiguous_members(self):
        commands = "EplanProjectCli.Commands"
        source = (KIT / (commands + ".cs")).read_text(encoding="utf-8-sig")
        item = re.search(r"        private sealed class PanelLegendItem\b.*?^        }", source, re.S | re.M).group()
        self.exercise(item + members(commands, "CoverTerminalStripMembers"), """
            string strip = "=PLANT+C1-X1", plate = "=PLANT+C1-MP1";
            var row = new [] {
                new PanelLegendItem { objectId="a", device=strip, panel=plate, kind=1,
                    left=0, right=5, centerY=50, order="11", functionText="Infeed", part="grey" },
                new PanelLegendItem { objectId="b", device=strip+":N", panel=plate, kind=3,
                    left=5, right=10, centerY=50, part="blue" },
                new PanelLegendItem { objectId="c", device=strip, terminalNumber="PE", panel=plate, kind=3,
                    left=10, right=15, centerY=50, part="earth" }
            };
            var parts = new [] { new KeyValuePair<string,string>(strip+":L", "grey"),
                new KeyValuePair<string,string>(strip+":N", "blue"), new KeyValuePair<string,string>(strip+":PE", "earth") };
            Func<KeyValuePair<string,string>[], int> count = claims => {
                var covered = new HashSet<string> { "a" };
                CoverTerminalStripMembers(row, claims, covered);
                return covered.Count;
            };
            Need(count(parts)==3, "one native report row covers all three physical terminals");
            Need(count(parts.Take(2).ToArray())==1, "missing real schematic terminal");
            Need(count(new KeyValuePair<string,string>[0])==1, "ordinary device with no schematic strip");
            var missing = new HashSet<string>();
            CoverTerminalStripMembers(row, parts, missing);
            Need(missing.Count==0, "no actual native report row");
            row[1].panel="=PLANT+C1-MP2"; Need(count(parts)==1, "different plate"); row[1].panel=plate;
            foreach(var p in row) p.panel="=PLANT+C2-MP1";
            Need(count(parts)==1, "different cabinet"); foreach(var p in row) p.panel=plate;
            row[2].centerY=100; Need(count(parts)==1, "different rail"); row[2].centerY=50;
            row[2].left=16; Need(count(parts)==1, "different physical strip"); row[2].left=10;
            row[1].kind=1; Need(count(parts)==1, "ordinary or duplicate representative"); row[1].kind=3;
            row[0].kind=3; Need(count(parts)==1, "no (1,1) representative"); row[0].kind=1;
            row[2].order="12"; Need(count(parts)==1, "individually numbered member requires its own row"); row[2].order="";
            row[2].part="blue"; Need(count(parts)==1, "wrong article"); row[2].part="earth";
            row[2].terminalNumber="L"; Need(count(parts)==1, "wrong schematic identity for article");
        """)

    def test_panel_legend_columns_fit_the_frame_and_avoid_each_other_and_obstacles(self):
        self.exercise(members(PANEL, "FitPanelLegendColumn"), """
            double[] frame = {0, 0, 265, 180};
            var sizes = new[] {new[] {48d, 55d}, new[] {48d, 55d}, new[] {48d, 55d}};
            var reserved = new[] {new[] {140d, 110d, 191d, 180d}};
            var result = FitPanelLegendColumn(frame, 130, 4, sizes, reserved);
            Need(result.Length == 3, "one native report per plate");
            for (int i = 0; i < result.Length; i++) {
                var a = result[i];
                Need(a[0] >= 134 && a[1] >= 0 && a[2] <= 265 && a[3] <= 180, "outside the report area");
                Need(Near(a[2] - a[0], 48) && Near(a[3] - a[1], 55), "incorrect form extent");
                foreach (var b in reserved.Concat(result.Take(i)))
                    Need(a[2] <= b[0] || b[2] <= a[0] || a[3] <= b[1] || b[3] <= a[1], "overlap");
            }
            bool rejected = false;
            try { FitPanelLegendColumn(frame, 250, 4, sizes, reserved); }
            catch (ArgumentException) { rejected = true; }
            Need(rejected, "oversized forms must not be placed on top of the panel");
        """)

    def test_scale_uses_the_measured_sheet_and_keeps_paper_form_dimensions_fixed(self):
        self.exercise(members(PANEL, "FitPanelScale", "FitPanelOrigin"), """
            double a4=FitPanelScale(5,270,172,775,855,12,15,154,129,18);
            Need(Near(a4,8.3), "A4 must shrink the physical plate until its paper footprint fits");
            Need((775+24)/a4+15+154+4<=270 && (855+24)/a4+18<=172, "plate / form bounds");
            Need(Near(FitPanelScale(5,400,240,775,855,12,15,154,129,18),5), "wide R05 sheet retains requested scale");
            bool rejected=false;
            try {FitPanelScale(5,270,140,775,855,12,15,154,129,18);}
            catch(ArgumentException) {rejected=true;}
            Need(rejected,"a fixed-height form cannot be rescued by reducing the plate");
            Need(Near(FitPanelOrigin(15,a4,90,160),15*a4), "retain explicit paper anchor at the new page scale");
            Need(Near(FitPanelOrigin(3,a4,90,160),90) && Near(FitPanelOrigin(25,a4,90,160),160),
                 "move origin only as far as the available frame requires");
            rejected=false;
            try {FitPanelOrigin(15,a4,165,160);} catch(ArgumentException) {rejected=true;}
            Need(rejected,"insufficient space has no valid panel origin");
        """)

    def test_default_reports_follow_device_types_and_form_precedence(self):
        self.exercise(report_declarations()
                      + members(DELIVERY, "DefaultReportForm", "DataReportTypes", "RequiredReportTypes"), """
            var basic = new HashSet<DocumentType> {DocumentType.TitlePage, DocumentType.TableOfContents, DocumentType.PartsSumList};
            var empty = new Function[0];
            Need(basic.SetEquals(RequiredReportTypes(empty).Select(r=>r.Type)), "empty cabinet needs only cover, contents and BOM");
            Need(RequiredReportTypes(empty).Single(x=>x.Type==DocumentType.TitlePage).Extension==".f26", "cover form");
            Need(new HashSet<DocumentType>(RequiredReportTypes(new Function[] {new Cable()}).Select(r=>r.Type)).SetEquals(
                basic.Concat(new[] {DocumentType.CableOverview, DocumentType.InterconnectDiagram})), "cables");
            Need(new HashSet<DocumentType>(RequiredReportTypes(new Function[] {new Function {SymbolName = "PLCCP"}}).Select(r=>r.Type)).SetEquals(
                basic.Concat(new[] {DocumentType.PLCDiagram, DocumentType.PLCCardOverview})), "PLC terminals");
            Need(new HashSet<DocumentType>(RequiredReportTypes(new Function[] {new TerminalStrip()}).Select(r=>r.Type)).SetEquals(
                basic.Concat(new[]{DocumentType.TerminalLineupDiagram, DocumentType.TerminalConnectiondiagram,
                                   DocumentType.TerminalStripOverview})), "terminal strip");
            string[] none = new string[0], seed = {"Seed.f02"}, installed = {"System.f02", "Other.f06"};
            Need(DefaultReportForm(".f02", new[]{"Job.f02"}, seed, installed) == "Job.f02", "explicit form");
            Need(DefaultReportForm(".f02", none, seed, installed) == "Seed.f02", "embedded form");
            Need(DefaultReportForm(".f02", none, none, installed) == "System.f02", "installed form");
            Need(DefaultReportForm(".f02", none, none, new[]{"Another.f02", "F02_001.f02"}) == "F02_001.f02", "stock choice");
            Need(DefaultReportForm(".f02", none, none, new[]{"wrong.f06"}) == null, "no suitable template");
            bool duplicate = false;
            try { DefaultReportForm(".f02", new[]{"A.f02", "B.f02"}, seed, installed); }
            catch (ArgumentException) { duplicate = true; }
            Need(duplicate, "ambiguous explicit forms");
        """, REPORT_TYPES)

    def test_terminal_only_project_adds_missing_native_reports_and_a_second_run_is_idle(self):
        host = REPORT_TYPES + """
            class BaseException : Exception {}
            class Masterdata : IDisposable {
                public string[] SystemEntries {get{return new[]{"F26_001.f26","F02_001.f02","F06_001.f06",
                    "F11_001.f11","F12_001.f12","F14_001.f14"};}}
                public void Dispose(){}
            }
            class Transaction : IDisposable {public void Commit(){} public void Dispose(){}}
            class TransactionManager {public Transaction CreateTransaction(){return new Transaction();}}
            class Project {
                public List<Page> Pages=new List<Page>(); public HashSet<string> Forms=new HashSet<string>();
                public List<string> Events=new List<string>();
            }
            class ReportBlock {
                public Project Project; public bool IsValid=true; public DocumentType Type;
                public string FormName,ManualPageDescription; public bool UpdateUsingThisForm {get;set;}
                public void Create(Project p){Project=p;}
            }
            class FormProperty {public bool IsEmpty=true; public static explicit operator string(FormProperty p){return "";}}
            class Page {
                public class Props {public FormProperty PAGE_FORMULAR=new FormProperty();}
                public Props Properties=new Props(); public string Name; public bool IsValid=true;
                public DocumentType PageType; public ReportBlock ReportBlock;
            }
            class Reports {
                public bool CreateReport(ReportBlock b,string name) {
                    var p=b.Project;
                    if(!p.Forms.Any(f=>Path.GetFileNameWithoutExtension(f)==b.FormName))
                        throw new Exception("form not imported before creating "+b.Type);
                    p.Events.Add("create:"+b.Type);
                    p.Pages.Add(new Page{Name=name,PageType=b.Type,ReportBlock=b}); return true;
                }
            }
            static class EplanSchematicDsl {public static string Localized(string s){return s;}}
        """
        adapters = """
            static bool IsDeliveryDesignPage(Page p){return p.PageType==DocumentType.Circuit;}
            static string ReportTypeTitle(DocumentType t){return t.ToString();}
            static HashSet<string> ProjectFormNames(Masterdata m,Project p){return new HashSet<string>(p.Forms);}
            static void ImportProjectMasterData(Project p,string[] forms){
                foreach(var f in forms){p.Forms.Add(f);p.Events.Add("import:"+f);}
            }
        """
        self.exercise(report_declarations() + adapters + members(DELIVERY,"RequiredReportTypes","DataReportTypes",
                      "PresentReportTypes","DefaultReportForm","FillMissingReportBlocks","CreateDefaultCover")
                      + members("EplanProjectCli.Release","FillMissingReportBlocks","NextReportPage"), """
            var p=new Project(); var service=new Reports();
            p.Pages.Add(new Page {Name="=LINE+C1/10",PageType=DocumentType.Circuit});
            var required=RequiredReportTypes(new Function[]{new TerminalStrip()}).ToArray();
            foreach(var t in required.Where(r=>r.Type.ToString().StartsWith("Terminal")))
                p.Pages.Add(new Page{Name="=LINE+C1/"+(920+p.Pages.Count),PageType=t.Type,
                    ReportBlock=new ReportBlock{Type=t.Type,FormName="Terminal sheet"}});
            p.Forms.Add("F06_001.f06");
            var errors=new List<string>(); var forms=new string[0];
            var added=FillMissingReportBlocks(p,service,forms,required,errors);
            Need(errors.Count==0 && new HashSet<string>(added).SetEquals(new[]{"TitlePage","TableOfContents","PartsSumList"}),
                 "complete only missing native reports: "+String.Join(",",errors));
            Need(p.Events.SequenceEqual(new[]{"import:F26_001.f26","create:TitlePage","import:F02_001.f02",
                 "create:PartsSumList","create:TableOfContents"}),"form import and native generation order");
            Need(p.Pages.Single(x=>x.PageType==DocumentType.TitlePage).Name=="=LINE+C1/1","cover page number");
            Need(p.Pages.Single(x=>x.PageType==DocumentType.TableOfContents).Name=="=LINE+C1/900","contents page number");
            int count=p.Pages.Count; p.Events.Clear();
            Need(FillMissingReportBlocks(p,service,forms,required,errors).Length==0 && p.Events.Count==0
                 && p.Pages.Count==count && errors.Count==0,"rechecking a complete native project must be idle");
        """,host)

    def test_planned_panel_page_uses_the_cabinet_function_and_rejects_ambiguous_ownership(self):
        general = "EplanStandardGenerators"
        source = (KIT / (general + ".cs")).read_text(encoding="utf-8-sig")
        fields = source[source.index("        private static readonly string[] Sections"):
                        source.index("        private sealed class SpecPage")]
        spec = source[source.index("        private sealed class SpecPage"):source.index("\n        }",
                      source.index("        private sealed class SpecPage")) + len("\n        }")]
        self.exercise(fields + spec + members(DELIVERY, "PlannedDeliveryPages", "ApprovedSpecPages",
                                              "ReadPage", "PanelPageStructure")
                      + members(general, "ReadPage", "PanelSection", "First", "Boolean", "Name", "Has",
                                "Describe", "Table", "Values", "Integer", "Number", "Object"), """
            var page = new Map {{"page", "=COMMON+C1/800"}};
            var options = new Map {{"function", "SYS"}};
            var cabinet = new Map {{"id","C1"},{"function","LINE"}};
            var plan = new Map {{"schemaVersion",1},{"project",options},{"cabinets",new[]{cabinet}},{"panelPages",new[]{page}}};
            Need(PlannedDeliveryPages(plan).Single()=="=LINE+C1/800", "use cabinet's actual owner");
            Need((string)page["page"]=="=COMMON+C1/800" && !page.ContainsKey("function"), "preserve caller's plan");
            page["function"]="DIFFERENT";
            bool ambiguous=false;
            try { PlannedDeliveryPages(plan); } catch(ArgumentException) { ambiguous=true; }
            Need(ambiguous, "conflicting cabinet and page declarations must be resolved");
            cabinet.Remove("function");
            Need(PlannedDeliveryPages(plan).Single()=="=DIFFERENT+C1/800", "explicit page function precedes project fallback");
        """)

    def test_narrow_neighbors_stagger_their_one_visible_item_number(self):
        host = """
            struct PointD {
                public double X, Y;
                public PointD(double x, double y) { X=x; Y=y; }
            }
            class PropertyId { public int AsInt; }
            static class Properties { public enum Function { FUNC_ARTICLEPLACEMENT_CAPTIONID=20450 } }
            static class G {
                public class TextBase { public enum JustificationType { TopCenter, BottomCenter } }
                public class PropertyPlacement {
                    public PropertyId DisplayedProperty = new PropertyId();
                    public bool IsVisible=true, IsDocked=true;
                    public PointD Location; public double Height;
                    public double Rotation;
                    public TextBase.JustificationType Justification;
                    private Function owner;
                    public void Create(Function f, Properties.Function id) {
                        owner=f; DisplayedProperty.AsInt=(int)id; f.PropertyPlacements.Add(this);
                    }
                    public void LockObject() {}
                    public void Remove() { owner.PropertyPlacements.Remove(this); }
                }
            }
            abstract class Placement { public abstract PointD[] GetBoundingBox(); }
            class Function : Placement {
                public class FunctionProperties { public string FUNC_ARTICLEPLACEMENT_CAPTIONID; }
                public FunctionProperties Properties = new FunctionProperties();
                public List<G.PropertyPlacement> PropertyPlacements = new List<G.PropertyPlacement>();
                public PointD Location;
                public bool Local;
                public Function(double x, params int[] ids) {
                    Location=new PointD(x,50);
                    Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID=((int)x).ToString();
                    foreach (int id in ids) new G.PropertyPlacement().Create(this, (global::Properties.Function)id);
                }
                public override PointD[] GetBoundingBox() {
                    return new[] {Location, new PointD(Location.X+5,Location.Y+40)};
                }
                public void SwitchLocalPropertyPlacements(bool local) { Local=local; }
            }
        """
        panel = (KIT / (PANEL + ".cs")).read_text(encoding="utf-8-sig")
        height = re.search(r"\bconst double PanelCaptionHeight\s*=\s*[^;]+;", panel)
        self.assertIsNotNone(height)
        self.exercise(height.group() + "\n" + members(PANEL, "PanelBounds", "PanelCaptionSides",
                                                    "PositionAutomaticPanelLegends"), """
            var items = new[] {new Function(10,20450,20450,20000,20100), new Function(16,22001,22002),
                               new Function(22,20450,20200,22003)};
            PositionAutomaticPanelLegends(items, 4, false);
            bool[] below = new bool[3];
            for (int i=0; i<items.Length; i++) {
                var f=items[i];
                var label=f.PropertyPlacements.Single(x=>x.IsVisible);
                Need(f.Local && !label.IsDocked && label.DisplayedProperty.AsInt==20450, "extra tag or wrong item number");
                Need(Near(label.Height,1.45) && Near(label.Location.X,2.5), "small centered legend");
                below[i]=label.Location.Y<0;
                Need(below[i] || label.Location.Y>=40, "number inside the body");
            }
            Need(below[0]!=below[1] && below[1]!=below[2], "three adjacent narrow devices must stagger");
        """, host)

    def test_rt6_geometry_variant_health_image_resolution_and_macro_priority(self):
        fixture = """
            static string WriteMacro(string name, params string[] views) {
                File.WriteAllText(name, "<EplanPxfRoot Type='WindowMacro'>" + String.Join("",views) + "</EplanPxfRoot>");
                return Path.GetFullPath(name);
            }
            static string View(int variant, string objects, int rt = 6) {
                return "<MacroVariant MacroFuncType='" + rt + "' VariantId='" + variant + "'><O4>"
                    + objects + "</O4></MacroVariant>";
            }
        """
        self.exercise(fixture + macro_health_members(), """
            var zero = new[] {0}; var both = new[] {0, 2};
            string outline = "<O89 A1651='0/0' A1652='20/40'/>";
            string face = outline + "<O31 A531='2/10' A532='18/10'/>";
            string picture = "<O91 A1671='face.png' A1651='0/0' A1652='20/40'/>";
            string bad = "<O91 A1671='absent.png' A1651='0/0' A1652='20/40'/>";
            string customer = WriteMacro("customer.ema", View(0, face), View(2, picture), View(1, bad));
            string planned = WriteMacro("planned.ema", View(0, face), View(2, face));
            string damaged = WriteMacro("damaged.ema", View(0, face + bad));
            Func<string,string> expand = s => s;
            Func<string,bool> ok = p => HealthyPanelMacro(p, both, expand, Directory.GetCurrentDirectory());
            File.WriteAllBytes("face.png",WhitePixel);
            Need(ok(customer), "one vector view and one valid photo, unused broken variant ignored");
            Need(!HealthyPanelMacro(customer, new[]{1}, expand, null), "missing picture on requested variant");
            Need(!HealthyPanelMacro(customer, new[]{0, 3}, expand, null), "requested variant absent");
            Need(!HealthyPanelMacro(damaged, zero, expand, null), "vector detail cannot hide a missing image");
            foreach (string rejected in new[] {WriteMacro("shell.ema", View(0, outline)), WriteMacro("empty.ema", View(0,"")),
                     WriteMacro("circuit.ema", View(0, face, 1)), "missing.ema"})
                Need(!HealthyPanelMacro(rejected, zero, expand, null), rejected);
            string[] master = {damaged, customer}, plans = {planned};
            Need(SelectPanelMacro(master, plans, false, ok) == customer, "healthy customer view must win");
            Need(SelectPanelMacro(master, plans, true, ok) == planned, "approved planned override");
            Need(SelectPanelMacro(new[]{damaged}, plans, false, ok) == planned, "unhealthy customer falls through");
            int calls=0;
            Func<string> generate=()=>{ calls++; return WriteMacro("generated.ema", View(0, face), View(2, face)); };
            string keep=SelectPanelMacro(master, plans, false, ok, generate);
            Need(keep==customer && calls==0, "an existing healthy customer macro must prevent generation");
            string replacement=SelectPanelMacro(new[]{damaged}, new[]{"missing.ema"}, false, ok, generate);
            Need(calls==1 && Path.GetFileName(replacement)=="generated.ema" && ok(replacement), "generated fallback");
        """, panel_geometry_rules())

    def test_vendor_microtext_and_missing_picture_cleanup_is_confined_to_owned_graphics(self):
        host = """
            struct PointD { public double X,Y; public PointD(double x,double y){X=x;Y=y;} }
            class Placement {
                public bool IsValid=true, IsVisible=true, Locked;
                public string Key=Guid.NewGuid().ToString();
                public double Left,Right,Bottom,Top;
                public void LockObject(){Locked=true;}
                public PointD[] GetBoundingBox(){return new[]{new PointD(Left,Bottom),new PointD(Right,Top)};}
            }
            class SymbolVariant {public string SymbolName="PANP";}
            class Function : Placement {public string Name="QF1"; public SymbolVariant SymbolVariant=new SymbolVariant();}
            class ReportBlockReference : Placement {}
            class Group : Placement { public Placement[] SubPlacements; }
            class Block : Placement { public int RefCount; public Placement[] SubPlacements; }
            static class G {
                public class Text : Placement { public double Height; }
                public class PropertyPlacement : Text {}
                public class Image : Placement { public string FileName; }
            }
            static class PathMap { public static string SubstitutePath(string s){return s;} }
            class Drawing {
                public class P {public string ProjectDirectoryPath=Directory.GetCurrentDirectory();}
                public class S {public Map Value=new Map();}
                public class Sheet {public Function[] Functions; public Placement[] AllFirstLevelPlacements;}
                public S Spec=new S(); public P Project=new P(); public Sheet Page=new Sheet();
                public string Tag(string raw){return raw;}
            }
            static class EplanProjectCli {
        """ + members(ARTICLES, "PanelImageExists", "ResolvePanelImage", "ValidPanelImage", "ValidPanelPng", "ValidPanelSvg") + "}"
        adapters = """
            static string Id(Placement p){return p.Key;}
            static IDictionary<string,object> Device(Drawing d,string id){return new Map{{"tag",id}};}
            static string MacroPath(Drawing.P p,IDictionary<string,object> row,IDictionary<string,object> device,string key){
                return Path.GetFullPath("local.ema");
            }
            static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
        """
        self.exercise(adapters + members(PANEL, "CleanPlacedPanelMacros", "PanelBounds", "CleanPanelDecoration")
                      + members("EplanStandardGenerators","Table","Values","Has","Required","First","Name","Describe"), """
            var tiny=new G.Text {Height=2}; var legible=new G.Text {Height=6}; var label=new G.PropertyPlacement {Height=2};
            var shared=new G.Text {Height=1}; var otherDevice=new G.Text {Height=1}; var line=new Placement();
            var good=new G.Image {FileName="photo.png"}; var bad=new G.Image {FileName="absent.jpg"};
            File.WriteAllBytes("photo.png",WhitePixel);
            var items=new Placement[] {new Group {SubPlacements=new Placement[]{tiny,line}},legible,label,good,bad,
                new Block {RefCount=2,SubPlacements=new Placement[]{shared}},
                new Group {SubPlacements=new Placement[]{new Function(),otherDevice}}};
            CleanPanelDecoration(items,4,Directory.GetCurrentDirectory(),Directory.GetCurrentDirectory());
            Need(!tiny.IsVisible && tiny.Locked && !bad.IsVisible && bad.Locked,"clean illegible source graphics");
            Need(new Placement[]{line,legible,label,good,shared,otherDevice}.All(p=>p.IsVisible && !p.Locked),
                 "preserve vector geometry, readable text, valid images and independently owned graphics");

            var drawing=new Drawing();
            drawing.Spec.Value["placements"]=new[]{new Map{{"deviceId","QF1"}},new Map{{"deviceId","QF2"}}};
            drawing.Page.Functions=new[]{new Function{Name="QF1",Right=30,Top=40},new Function{Name="QF2",Left=20,Right=60,Top=40}};
            var loose=new G.Text{Height=2,Left=5,Right=9,Bottom=3,Top=5};
            var ambiguous=new G.Text{Height=2,Left=21,Right=23,Bottom=4,Top=6};
            var previous=new G.Text{Height=2,Left=5,Right=9,Bottom=7,Top=9};
            var outside=new G.Image{FileName="absent.png",Left=61,Right=63,Bottom=2,Top=6};
            drawing.Page.AllFirstLevelPlacements=new Placement[]{loose,ambiguous,previous,outside};
            CleanPlacedPanelMacros(drawing,4,new HashSet<string>{Id(previous)});
            Need(!loose.IsVisible && loose.Locked,"new loose vendor text inside one device");
            Need(ambiguous.IsVisible && previous.IsVisible && outside.IsVisible,"ambiguous, existing or external decoration");
        """, host)

    def test_fallback_builds_detailed_vector_features_with_exact_or_reference_dimensions(self):
        geometry = "EplanProjectCli.Geometry"
        graphics = (KIT / (geometry + ".cs")).read_text(encoding="utf-8-sig")
        articles = (KIT / (ARTICLES + ".cs")).read_text(encoding="utf-8-sig")
        types = graphics[graphics.index("        private sealed class MacroPort"):
                         graphics.index("        private static void CheckMacroPaths")]
        types += articles[articles.index("        private sealed class ArticleMetadata"):
                          articles.index("        private sealed class ArticleChange")]
        host = """
            struct PointD {
                public double X,Y; public PointD(double x,double y) {X=x;Y=y;}
            }
            static class EplanApiToolkit {
                public class DxfEntity {
                    public string Type,Text; public PointD[] Points; public int ColorId;
                    public double Radius,LineWidth,TextHeight; public bool Closed;
                }
            }
        """
        self.exercise(types + members(geometry, "MacroEntities", "AddMacroDetails", "AddMacroPortGrid",
                                      "AddMacroOutline", "AddMacroLabel", "MacroCount")
                      + members(ARTICLES, "PanelFallbackGeometry", "PanelReferenceSize", "ArticleText")
                      + members("EplanProjectCli.Commands", "MarkerValue"), """
            var sources=new[] {new Map {{"category","breaker"}, {"name","Circuit breaker"}}};
            var exact=PanelFallbackGeometry(sources, new ArticleMetadata {width=53,height=81,depth=65},new ArticleMetadata());
            Need(Near(exact.Width,53) && Near(exact.Height,81), "exact project part dimensions");
            var fallback=PanelFallbackGeometry(sources,new ArticleMetadata(),new ArticleMetadata());
            var reference=PanelReferenceSize(fallback.Category);
            Need(reference.Length==3 && reference.All(v=>v>0) && Near(reference[0],fallback.Width)
                 && Near(reference[1],fallback.Height), "category dimensions when measurements are unavailable");
            foreach (var g in new[]{exact,fallback}) {
                Need(g.Category=="breaker" && !g.Schematic, "native panel representation");
                var shape=MacroEntities(g);
                Need(shape.Count>12 && shape.Any(e=>e.Type=="CIRCLE"), "terminals and internal detail, not four edges");
                Need(shape.All(e=>e.Type=="LINE" || e.Type=="CIRCLE" || e.Type=="LWPOLYLINE"), "pure vector macro");
                var points=shape.SelectMany(e=>e.Points).ToArray();
                Need(Near(points.Min(p=>p.X),0) && Near(points.Min(p=>p.Y),0)
                     && Near(points.Max(p=>p.X),g.Width) && Near(points.Max(p=>p.Y),g.Height), "exact vector envelope");
            }
        """,host)

    def test_combined_macro_keeps_other_representations_and_replaces_only_selected_panel_views(self):
        fixtures = """
            static XmlDocument Combined(params string[] views) {
                var xml = new XmlDocument();
                xml.LoadXml("<EplanPxfRoot Type='WindowMacro'><EplPxfDir/><Notes>Customer metadata</Notes></EplanPxfRoot>");
                foreach(var key in views) {
                    var fields = key.Split('/');
                    foreach(var tag in new[]{"MacroVariant","EplPxfDirEntry"}) {
                        var entry=xml.CreateElement(tag);
                        entry.SetAttribute("MacroFuncType",fields[0]); entry.SetAttribute("VariantId",fields[1]);
                        entry.SetAttribute("stamp",fields[2]);
                        if(tag=="MacroVariant") entry.InnerXml="<O4><O31 A531='1/3' A532='8/3'/></O4>";
                        (tag=="MacroVariant" ? xml.DocumentElement : xml.SelectSingleNode("//EplPxfDir")).AppendChild(entry);
                    }
                }
                return xml;
            }
            static string Content(XmlDocument xml,string tag,int rt,int variant) {
                return xml.SelectSingleNode("//"+tag+"[@MacroFuncType='"+rt+"' and @VariantId='"+variant+"']").OuterXml;
            }
        """
        self.exercise(fixtures + members(ARTICLES, "ReplacePanelViews"), """
            var original=Combined("1/0/circuit","2/3/single-line","6/0/broken","6/4/spare");
            var target=(XmlDocument)original.CloneNode(true);
            var donor=Combined("1/0/unrelated","6/0/replacement","6/2/added");
            string donorBefore=donor.OuterXml;
            ReplacePanelViews(target,donor,new[]{0,2});
            foreach(var tag in new[]{"MacroVariant","EplPxfDirEntry"}) {
                foreach(var pair in new[]{new[]{1,0},new[]{2,3},new[]{6,4}})
                    Need(Content(target,tag,pair[0],pair[1])==Content(original,tag,pair[0],pair[1]),"lost retained "+tag);
                foreach(int variant in new[]{0,2})
                    Need(Content(target,tag,6,variant)==Content(donor,tag,6,variant),"missing donor "+tag);
                Need(target.SelectNodes("//"+tag).Count==5,"missing/duplicated view or directory entry");
            }
            Need(target.SelectSingleNode("//Notes").InnerText=="Customer metadata" && donor.OuterXml==donorBefore,
                 "metadata or donor mutated");
            string once=target.OuterXml;
            ReplacePanelViews(target,donor,new[]{0,2});
            Need(target.OuterXml==once,"second transplant must be idempotent");
            bool rejected=false;
            try {ReplacePanelViews(target,donor,new[]{9});} catch(InvalidDataException) {rejected=true;}
            Need(rejected,"missing requested donor variant");
        """)

    def test_direct_placement_api_prepares_the_macro_preserves_exact_binding_and_rolls_back_on_failure(self):
        host = """
            struct PointD {}
            class MacroOriginOffsetCache {}
            class Project {}
            class Placement {public string ObjectIdentifier=Guid.NewGuid().ToString();}
            class Page {public string Name="=LINE+C1/800"; public Project Project=new Project();
                public List<Placement> AllFirstLevelPlacements=new List<Placement>();}
            class CannotAddArticleException : Exception {}
            class IndexedProp<T> {public T this[int i]{get{return default(T);}set{}}}
            class FunctionProps {public IndexedProp<string> FUNC_ARTICLE_PARTNR=new IndexedProp<string>(), FUNC_ARTICLE_VARIANT=new IndexedProp<string>(); public IndexedProp<int> FUNC_ARTICLE_COUNT=new IndexedProp<int>();}
            class Reference {public string PartNr,VariantNr;}
            class Function : Placement {
                public Page Page; public List<Reference> ArticleReferences=new List<Reference>();
                public FunctionProps Properties=new FunctionProps();
                public void AddArticleReference(string part,string variant,int quantity) {
                    if(quantity!=1) throw new Exception("reference quantity");
                    ArticleReferences.Add(new Reference{PartNr=part,VariantNr=variant});
                }
            }
            static class EplanProjectCli {
        """ + members(DELIVERY, "IsMountingPlatePage") + """
                public static List<string> Events=new List<string>();
                public static bool UsePlan;
                public static bool TryGetPlannedPanelMacro(Project p,string number,string variant,out string path) {
                    path=UsePlan ? Path.GetFullPath("approved.ema") : null; return UsePlan;
                }
                public static void PreparePanelArticles(Project project,Map spec,Map[] devices,bool planned) {
                    var item=devices.Single(); var row=((Map[])spec["placements"]).Single();
                    if(planned!=UsePlan || (planned && !Equals(row["panelMacroPath"],Path.GetFullPath("approved.ema"))) ||
                       !Equals(item["partNumber"],"TEST.BREAKER") || !Equals(item["articleVariant"],"B")
                       || !Equals(item["id"],row["deviceId"]) || !Equals(row["macroVariant"],2))
                        throw new Exception("lost part / article variant / selected macro variant");
                    row["panelMacroPath"]=Path.GetFullPath("verified.ema"); Events.Add("prepare");
                }
            }
            static class EplanStandardGenerators {
                public static bool Fail;
                public static void FinishSinglePanelPlacement(Function f,string macro,Placement[] additions) {
                    if(!Path.IsPathRooted(macro) || Path.GetFileName(macro)!="verified.ema" ||
                       additions.Length!=1 || additions[0]!=f || f.ArticleReferences.Count!=1 ||
                       f.ArticleReferences[0].PartNr!="TEST.BREAKER" || f.ArticleReferences[0].VariantNr!="B")
                        throw new Exception("native PANP, selected hash path or article reference mismatch");
                    EplanProjectCli.Events.Add("finish");
                    if(Fail) throw new InvalidOperationException("simulated native finalisation failure");
                }
            }
        """
        native = """
            static Function PlaceAlignedArticle(Function panel,Page page,string part,string variant,int view,
                PointD at,PointD target,bool left,double tolerance,MacroOriginOffsetCache cache,string digest=null) {
                Need(part=="TEST.BREAKER" && variant=="B" && view==2 && left,"native placement arguments");
                if(cache==null) Need(tolerance==.01 && digest==null,"8-argument defaults");
                else Need(tolerance==.05 && digest=="ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                          "digest must describe the selected macro file");
                var placed=new Function{Page=page};
                if(cache!=null) placed.AddArticleReference(part,variant,1);
                page.AllFirstLevelPlacements.Add(placed); EplanProjectCli.Events.Add("place"); return placed;
            }
            static void RemoveNewPlacements(Page page,HashSet<string> prior) {
                page.AllFirstLevelPlacements.RemoveAll(p=>!prior.Contains(p.ObjectIdentifier)); EplanProjectCli.Events.Add("rollback");
            }
        """
        wrappers = "\n".join(overloads(PANEL, "PlaceAlignedArticle")) + members("EplanApiToolkit","PlaceAlignedArticle")
        self.exercise(wrappers + native, """
            var page=new Page(); var panel=new Function{Page=page}; page.AllFirstLevelPlacements.Add(panel);
            var point=new PointD(); File.WriteAllBytes("verified.ema",Encoding.ASCII.GetBytes("abc"));
            page.Name="=COMMON+C1/800";
            bool rejected=false;
            try {PlaceAlignedArticle(panel,page,"TEST.BREAKER","B",2,point,point,true);}
            catch (ArgumentException) {rejected=true;}
            Need(rejected && EplanProjectCli.Events.Count==0,"COMMON page is rejected before mutating its articles");
            page.Name="=LINE+C1/800";
            var first=PlaceAlignedArticle(panel,page,"TEST.BREAKER","B",2,point,point,true);
            EplanProjectCli.UsePlan=true;
            var second=PlaceAlignedArticle(panel,page,"TEST.BREAKER","B",2,point,point,true,.05,new MacroOriginOffsetCache());
            Need(page.AllFirstLevelPlacements.SequenceEqual(new Placement[]{panel,first,second}),"placements were not preserved");
            EplanStandardGenerators.Fail=true;
            bool failed=false;
            try {PlaceAlignedArticle(panel,page,"TEST.BREAKER","B",2,point,point,true);}
            catch(InvalidOperationException) {failed=true;}
            Need(failed && page.AllFirstLevelPlacements.SequenceEqual(new Placement[]{panel,first,second}),"rollback scope");
            Need(String.Join(",",EplanProjectCli.Events)=="prepare,place,finish,prepare,place,finish,prepare,place,finish,rollback",
                 "overload must prepare, place, finalize and rollback only on failure");
        """,host)

    def test_builder_failure_receipt_distinguishes_prior_flush_no_commit_and_failed_readback(self):
        # Use the existing unlicensed CLR host. Record real calls to its transaction API
        # and execute the complete RunBuilder, including C# compilation, reflection and JSON output.
        host = "using Eplan.EplApi.DataModel;\n" + BUILDER_STUBS.split("namespace EplanEngineering.Runtime")[0]
        host = host.replace("throw new InvalidOperationException(\"Offline host sentinel\");", "Version = new Version(1,0);")
        host = host.replace("public class Transaction : IDisposable {", """public class Transaction : IDisposable {
            public static int Writes, Disposals, DuplicateDisposals, FailRestartAfter=-1; bool disposed;""")
        host = host.replace("public void Commit() {}\n        public void Dispose() {}", """public void Commit() { Writes++; }
            public void Dispose(){ if(disposed) DuplicateDisposals++; disposed=true; Disposals++; }""")
        host = host.replace("return new Transaction();", """if(Transaction.Writes==Transaction.FailRestartAfter)
            throw new InvalidOperationException("replacement transaction failed"); return new Transaction();""")
        host = host.replace('throw new Exception("Unexpected native open");',
                            'return File.Exists("fail-readback") ? null : new Project();')
        native = """
            namespace EplanEngineering.Runtime {
                using Eplan.EplApi.DataModel;
                using System.Web.Script.Serialization;
                public static partial class EplanProjectCli {
                    static void EnsureOutputOutsideDatabase(string _) {}
                    static void AuthorizeWorkingCopy(string _,JavaScriptSerializer serializer) {}
                    static Project OpenWritableProject(ProjectManager manager,string _) {return new Project{IsReadOnly=false};}
                    static bool IsPhysicalMainFunction(Function _) {return false;}
                    static string Id(Function _) {return "";}
                    static string Symbol(Function _) {return "";}
                    static string Read(Func<object> f) {return Convert.ToString(f());}
                    static void WriteJson(string path,object result){
                        File.WriteAllText(path,new JavaScriptSerializer().Serialize(result));
                    }
                    class ArticleState {public bool projectArticlesPoisoned;}
                    static ArticleState GetPanelArticleState(Project p){return new ArticleState();}
                    public static void FlushForTest(Project p){FlushBuilderTransaction(p);}
                    public static int Invoke(string mode) {
                        return RunBuilder(Path.GetFullPath("."),"",new[]{"run-builder","Builder.cs","case.elk","receipt.json","--args",mode});
                    }
        """ + members("EplanProjectCli.Commands","WriteProjectReport") + members(ARTICLES,"FlushBuilderTransaction") + "}}"
        self.exercise("", r"""
            File.WriteAllText("case.elk","fixture"); Directory.CreateDirectory("case.edb");
            File.WriteAllText("Builder.cs",
                "using Eplan.EplApi.DataModel; using EplanEngineering.Runtime; public class Builder {" +
                "public static void Build(Project p,string s) {" +
                "if(s==\"partial\" || s==\"restart\") EplanProjectCli.FlushForTest(p);" +
                "if(s==\"partial\" || s==\"none\") throw new System.Exception(\"builder failure\"); }}");
            // Run in one CLR so a commit flag leaking into the next invocation is observable.
            foreach(string mode in new[]{"partial","none","restart","readback","complete","none"}) {
                if(mode=="readback") File.WriteAllText("fail-readback",""); else File.Delete("fail-readback");
                int before=Eplan.EplApi.DataModel.Transaction.Writes;
                int disposed=Eplan.EplApi.DataModel.Transaction.Disposals;
                Eplan.EplApi.DataModel.Transaction.FailRestartAfter=mode=="restart"?before+1:-1;
                int status=EplanEngineering.Runtime.EplanProjectCli.Invoke(mode);
                var receipt=new System.Web.Script.Serialization.JavaScriptSerializer()
                    .Deserialize<Map>(File.ReadAllText("receipt.json"));
                var result=(Map)receipt["result"];
                bool didCommit=Eplan.EplApi.DataModel.Transaction.Writes!=before;
                Need(didCommit==(mode!="none") && (bool)result["committed"]==didCommit,"committed status for "+mode);
                Need((bool)result["partialCommit"]==(mode=="partial" || mode=="restart"),"partialCommit for "+mode);
                Need(Eplan.EplApi.DataModel.Transaction.DuplicateDisposals==0 &&
                     Eplan.EplApi.DataModel.Transaction.Disposals-disposed==(mode=="partial"?2:1),"transaction disposal for "+mode);
                Need((string)result["phase"]==(mode=="complete" ? "complete" : mode=="readback" ? "readback" : "build"),
                     "failure phase for "+mode);
                Need(status==(mode=="complete"?0:2) && (bool)result["passed"]==(status==0),"exit status");
            }
        """, host+native, [KIT / "EplanProjectCli.RunBuilder.cs"])

    def test_terminal_outer_geometry_needs_strict_interior_detail_or_a_resolved_picture(self):
        self.exercise(macro_health_members(), """
            Func<string,string,string> line=(a,b)=>"<O31 A531='"+a+"' A532='"+b+"'/>";
            Func<string,string> body=ink=>"<EplanPxfRoot Type='WindowMacro'><MacroVariant MacroFuncType='6'"
                +" VariantId='0' SelectionArea='0/40/20/0'><O4>"+ink+"</O4></MacroVariant></EplanPxfRoot>";
            string outline=line("0/0","20/0")+line("20/0","20/40")+line("20/40","0/40")+line("0/40","0/0");
            string[] hollow={outline,
                outline+line("0.004/0","0.004/40"),       // nearly coincident with the left border
                outline+line("0/0","20/40"),             // this object's extents equal the entire frame
                outline+"<O32 A555='10/20' A556='0/0'/>", // point rather than a terminal screw
                "<O32 A555='10/10' A556='10/0'/>",       // lone enclosing circle
                "<O91 A1671='unavailable.png'/><O17/>"}; // picture-only terminal with a broken link
            Func<string,bool> ok=path=>HealthyPanelMacro(path,new[]{0},s=>s,null);
            string detailed=Path.GetFullPath("terminal-detail.ema");
            File.WriteAllText(detailed,body(outline+line("2.5/9","17.5/9")+line("8/5","8/15")));
            Need(ok(detailed),"a terminal's strict interior linework must remain eligible");
            foreach(string ink in hollow) {
                string candidate=Path.GetFullPath("terminal-vendor.ema");
                File.WriteAllText(candidate,body(ink)); int generated=0;
                string chosen=SelectPanelMacro(new[]{candidate},new string[0],false,ok,()=>{generated++;return detailed;});
                Need(chosen==detailed && generated==1,"hollow vendor RT6 must fall back: "+ink);
            }
            File.WriteAllText("raster.ema",body("<O91 A1671='installed.png' A1651='0/0' A1652='20/40'/>"));
            File.WriteAllBytes("installed.png",new byte[0]);
            Need(!ok("raster.ema"),"zero-byte picture is not evidence of a usable terminal face");
            File.WriteAllBytes("installed.png",WhitePixel);
            Need(ok("raster.ema"),"a valid picture-only macro remains eligible");
        """, panel_geometry_rules())

    def test_reopened_project_uses_fresh_article_state_and_can_move_its_macro_images(self):
        source = (KIT / (ARTICLES + ".cs")).read_text(encoding="utf-8-sig")
        cache = source[source.index("        private sealed class PanelArticleState"):
                       source.index("        private static string ProjectStateKey")]
        # Sync and the builder close the writable handle before the independent readback.
        sync = members(ARTICLES, "SyncArticles")
        for handle in ("project", "reopened"):
            self.assertLess(sync.index(f"ClearProjectArticleState({handle})"), sync.index(f"{handle}.Close()"))
        guard = members("EplanProjectCli.RunBuilder","CloseBuilderProject")
        self.assertLess(guard.index("ClearBuilderArticleState(project)"), guard.index("project.Close()"))
        native = """
            using System.Security.Cryptography;
            class Project { public string ProjectFullName, ProjectDirectoryPath; public bool IsValid=true; }
            class Article {} class ArticleMetadata {}
            struct PointD {}
            static class PathMap { public static string SubstitutePath(string path){return path;} }
            class WindowMacro : IDisposable {
                public static class Enums {public enum RepresentationType{ArticlePlacement=6}}
                XmlDocument pxf;
                public void Open(string path,Project project,bool write){pxf=new XmlDocument();pxf.Load(path);}
                public bool ExistVariant(Enums.RepresentationType rt,int id){
                    return pxf.SelectSingleNode("//MacroVariant[@MacroFuncType='"+(int)rt+"' and @VariantId='"+id+"']")!=null;
                }
                public void Dispose(){}
            }
            static class EplanApiToolkit {
                public static int ReceiptResets;
                public static void BeginPanelPlacement(){ReceiptResets++;}
            }
        """
        helpers = """
            static readonly StringComparer ArticleIdentityComparer=StringComparer.OrdinalIgnoreCase;
            static bool TryReadPanelSizes(Project p,string path,int[] variants,Dictionary<int,PointD> sizes) {
                using(var macro=new WindowMacro()){
                    macro.Open(path,p,false);
                    return variants.All(id=>macro.ExistVariant(WindowMacro.Enums.RepresentationType.ArticlePlacement,id));
                }
            }
        """
        self.exercise(helpers + cache + members(ARTICLES,"ProjectStateKey","GetPanelArticleState",
                      "ClearProjectArticleState","ArticleIdentity","TryGetPlannedPanelMacro","PreserveRelativeImages",
                      "PreserveOtherMacroViews","PanelMacroFolder","ReadPanelXml","IsGeneratedPanelMacro","ReplacePanelViews")
                      + macro_health_members() + members("EplanProjectCli","PublishFile"), """
            var write=new Project{ProjectFullName=Path.GetFullPath("cupboard.elk")};
            var other=new Project{ProjectFullName=Path.GetFullPath("other.elk")};
            var old=GetPanelArticleState(write); string key=ArticleIdentity("QA.PART","2");
            old.handles[key]=new Article(); old.projectArticlesPoisoned=true; old.planned[key]="old.ema";
            old.variants[key]=new[]{2}; old.library[key]=new[]{"old.ema"};
            var independent=GetPanelArticleState(other); independent.handles[key]=new Article();
            ClearProjectArticleState(write); write.IsValid=false;
            Need(EplanApiToolkit.ReceiptResets==1,"closed session retained its placement receipt");
            var read=new Project{ProjectFullName=write.ProjectFullName};
            var fresh=GetPanelArticleState(read); string path;
            Need(!Object.ReferenceEquals(old,fresh) && fresh.handles.Count==0 && fresh.library.Count==0 &&
                 fresh.variants.Count==0 && !fresh.projectArticlesPoisoned &&
                 !TryGetPlannedPanelMacro(read,"QA.PART","2",out path),"closed project leaked handles, variants or planned macro");
            Need(Object.ReferenceEquals(independent,GetPanelArticleState(other)) && independent.handles.Count==1,"evicted other project");
            read.ProjectDirectoryPath=Path.GetFullPath("job");
            var original=new List<string>();
            foreach(int rt in new[]{1,6}) {
                string dir=Path.GetFullPath(Path.Combine("library","rt-"+rt));
                Directory.CreateDirectory(Path.Combine(dir,"art"));
                File.WriteAllBytes(Path.Combine(dir,"art","face.png"),rt==1?WhitePixel:BluePixel);
                string macro=Path.Combine(dir,"master.ema");
                File.WriteAllText(macro,"<EplanPxfRoot Type='WindowMacro'><MacroVariant MacroFuncType='"+rt+
                    "' VariantId='0'><O4><O91 A1671='art/face.png'/></O4></MacroVariant></EplanPxfRoot>");
                original.Add(macro);
            }
            var combined=PreserveOtherMacroViews(read,original[0],original[1],new[]{0},null);
            Need(File.Exists(combined) && Path.GetDirectoryName(combined)==PanelMacroFolder(read),"combined macro did not travel with project");
            Need(combined==PreserveOtherMacroViews(read,original[0],original[1],new[]{0},null),"repeat import duplicated assets");
            Directory.Move("job","moved"); Directory.Move("library","offline-library");
            string moved=Path.GetFullPath(Path.Combine("moved","DOC","PanelMacros"));
            var saved=ReadPanelXml(Path.Combine(moved,Path.GetFileName(combined)));
            foreach(int rt in new[]{1,6}){
                string img=saved.SelectSingleNode("//MacroVariant[@MacroFuncType='"+rt+"']//O91").Attributes["A1671"].Value;
                Need(!Path.IsPathRooted(img) && !img.Contains("library"),"retained machine-specific image path");
                Need(File.ReadAllBytes(Path.Combine(moved,img)).SequenceEqual(rt==1?WhitePixel:BluePixel),
                     "lost or aliased same-name companion/donor image in relocated project");
            }
        """,native + panel_geometry_rules())

    def exercise_article_placement(self, cases):
        host = """
            using System.Runtime.CompilerServices;
            struct PointD {
                public double X,Y;
                public PointD(double x,double y){X=x;Y=y;}
            }
            class BaseException : Exception {}
            class Page { public List<Placement> AllFirstLevelPlacements=new List<Placement>(); }
            class Placement {
                static int serial;
                public int ObjectIdentifier=++serial;
                public Page Page; public Group Group; public bool IsValid=true;
                public object NativeRecord=new object(); // Test oracle survives wrapper/ID replacement.
                public string Name; public PointD Location; public double Width=20,Height=85;
                public virtual PointD[] GetBoundingBox(){
                    return new[]{Location,new PointD(Location.X+Width,Location.Y+Height)};
                }
                public virtual void Remove(){
                    IsValid=false;
                    if(Group!=null) Group.SubPlacements=Group.SubPlacements.Where(x=>x!=this).ToArray();
                    Page.AllFirstLevelPlacements.Remove(this);
                }
                public void Reindex(){ObjectIdentifier=++serial;}
                public string ToStringIdentifier(){return ObjectIdentifier.ToString();}
            }
            class Function : Placement {}
            class Block : Placement {}
            class MacroBox : Placement { public string MacroName; }
            static class G {
                public struct Pen { public short ColorId,StyleId; public double Width; }
                public class GraphicalPlacement : Placement { public Pen Pen; public int LayerId; }
                public class Line : GraphicalPlacement {} public class Rectangle : GraphicalPlacement {}
                public class TextValue { public string Value; public string GetAsString(){return Value;} }
                public class TextBase : GraphicalPlacement { public TextValue Contents=new TextValue(); }
                public class Text : TextBase {}
                public class PlaceHolder : GraphicalPlacement {}
                public class Image : GraphicalPlacement { public string FileName; }
            }
            class Unmeasured : G.GraphicalPlacement {
                public bool Throws;
                public override PointD[] GetBoundingBox(){
                    if(Throws) throw new BaseException();
                    return null;
                }
            }
            class Group : Placement {
                public Placement[] SubPlacements=new Placement[0];
                public override void Remove(){
                    foreach(var p in SubPlacements.ToArray()) p.Remove();
                    base.Remove();
                }
            }
            class MacroOriginOffsetCache {
                public bool TryGet(string n,string a,int v,bool left,string sha,out PointD p){p=new PointD();return false;}
                public void Set(string n,string a,int v,bool left,string sha,PointD p){}
            }
            class MountingPanelService {
                public static int Insertions;
                public static bool Grouped,BadAlignment,ReindexExisting=true,RenewLineWrapper,PrependDetail;
                public static G.Line RenewedLine;
                public static object StableRecord;
                public static PointD? DetailLocation;
                public static G.Line SharedRail;
                public static Action<Page,Function,int> AfterCreate;
                public void CreateArticlePlacement(Function panel,string part,string articleVariant,int macroVariant,
                                                   PointD at,ref Function function){
                    var page=panel.Page;
                    // The service renumbers the prior native wrappers even during the failed attempt.
                    foreach(var prior in page.AllFirstLevelPlacements.ToArray()) {
                        if(Object.ReferenceEquals(prior.NativeRecord,StableRecord)) continue;
                        if(RenewLineWrapper && prior is G.Line) {
                            var old=(G.Line)prior;
                            var line=new G.Line{Page=page,Name=old.Name,Location=old.Location,Width=old.Width,Height=old.Height,
                                NativeRecord=old.NativeRecord,Pen=old.Pen,LayerId=old.LayerId};
                            if(!ReindexExisting) line.ObjectIdentifier=prior.ObjectIdentifier;
                            page.AllFirstLevelPlacements[page.AllFirstLevelPlacements.IndexOf(prior)]=line;
                            prior.IsValid=false; RenewedLine=line;
                        } else if(ReindexExisting) {
                            prior.Reindex(); var group=prior as Group;
                            if(group!=null) foreach(var child in group.SubPlacements) child.Reindex();
                        }
                    }
                    Insertions++;
                    function=new Function{Page=page,Name="QF1",Location=new PointD(at.X,
                        BadAlignment && Insertions==2 ? at.Y+3 : at.Y)};
                    if(Grouped) {
                        var owner=SharedRail!=null?SharedRail.Group:null;
                        if(owner==null) {
                            owner=new Group{Page=page,Location=function.Location};
                            page.AllFirstLevelPlacements.Insert(PrependDetail?0:page.AllFirstLevelPlacements.Count,owner);
                            if(SharedRail!=null) {
                                page.AllFirstLevelPlacements.Remove(SharedRail);
                                SharedRail.Group=owner; owner.SubPlacements=new Placement[]{SharedRail};
                            }
                        }
                        // Vendor etching can protrude beyond the PANP bounds on a failed insertion.
                        var etch=new G.Line{Page=page,Group=owner,Location=DetailLocation??at,Height=1,Width=3};
                        function.Group=owner; owner.SubPlacements=owner.SubPlacements.Concat(new Placement[]{function,etch}).ToArray();
                    } else {
                        page.AllFirstLevelPlacements.Add(function);
                        var etch=new G.Line{Page=page,Location=DetailLocation??function.Location,Height=1,Width=3};
                        page.AllFirstLevelPlacements.Insert(PrependDetail?0:page.AllFirstLevelPlacements.Count,etch);
                    }
                    if(AfterCreate!=null) AfterCreate(page,function,Insertions);
                }
            }
        """
        toolkit = (KIT / "EplanApiToolkit.cs").read_text(encoding="utf-8-sig")
        ownership = toolkit[toolkit.rindex("        [ThreadStatic]",0,toolkit.index("        internal static void BeginPanelPlacement()")):
                            toolkit.index("        /// <summary>Remove only caller-reviewed decoration")]
        primitive = overloads("EplanApiToolkit","PlaceAlignedArticle")[-1]
        if primitive not in ownership:
            ownership += primitive
        if "static PointD AlignmentOffset(" not in ownership:
            ownership += members("EplanApiToolkit","AlignmentOffset")
        self.exercise(ownership, cases, host)

    def test_first_article_alignment_and_error_cleanup_preserve_reindexed_rails_and_ducts(self):
        self.exercise_article_placement("""
            foreach(bool grouped in new[]{false,true}) foreach(bool bad in new[]{false,true}) {
                var page=new Page(); var panel=new Function{Page=page,Name="mounting plate",Width=800,Height=900};
                page.AllFirstLevelPlacements.Add(panel);
                for(int i=0;i<9;i++) {
                    Placement feature=i<5?(Placement)new G.Line():new G.Rectangle();
                    feature.Page=page; feature.Name=i<5?"DIN rail":"wiring duct";
                    feature.Width=410+i;feature.Height=i<5?0:40;feature.Location=new PointD(8,25+65*i);
                    page.AllFirstLevelPlacements.Add(feature);
                }
                var old=page.AllFirstLevelPlacements.ToArray(); var prior=old.Select(p=>p.ObjectIdentifier).ToArray();
                var positions=old.Select(p=>p.Location).ToArray(); MountingPanelService.Insertions=0;
                MountingPanelService.Grouped=grouped; MountingPanelService.BadAlignment=bad;
                var target=new PointD(120,280); Function result=null; bool failed=false;
                try {result=PlaceAlignedArticle(panel,page,"QA.QF1","1",0,target,target,true,.01,null,null);}
                catch(InvalidOperationException) {failed=true;}
                Need(failed==bad && MountingPanelService.Insertions==2,"85 mm part must be reinserted with -42.5 mm compensation");
                for(int i=0;i<old.Length;i++) {
                    var p=old[i];
                    Need(p.IsValid && page.AllFirstLevelPlacements.Contains(p) && p.ObjectIdentifier!=prior[i] &&
                         Near(p.Location.X,positions[i].X) && Near(p.Location.Y,positions[i].Y),"existing rail/duct moved or deleted");
                }
                Need(page.AllFirstLevelPlacements.Count==old.Length+(bad?0:grouped?1:2),"orphan or removed non-member after placement");
                if(!bad) {
                    Need(result.IsValid && Near(result.Location.X,target.X) &&
                         Near(result.Location.Y+42.5,target.Y),"actual article position after compensation");
                    RemoveNewPlacements(page,new HashSet<string>(prior.Select(id=>id.ToString())));
                    Need(!result.IsValid && page.AllFirstLevelPlacements.SequenceEqual(old),
                         "wrapper finalization failure must remove only the current macro and its detail");
                }
            }
            foreach(bool throws in new[]{false,true}) foreach(bool bad in new[]{false,true}) {
                var page=new Page(); var panel=new Function{Page=page,Width=800,Height=900};
                var rail=new G.Line{Page=page,Location=new PointD(75,122),Width=345,Height=0};
                var unknown=new Unmeasured{Page=page,Throws=throws};
                page.AllFirstLevelPlacements.AddRange(new Placement[]{panel,rail,unknown});
                var prior=new HashSet<string>(page.AllFirstLevelPlacements.Select(p=>p.ObjectIdentifier.ToString()));
                MountingPanelService.SharedRail=rail; MountingPanelService.Insertions=0;
                MountingPanelService.Grouped=true; MountingPanelService.BadAlignment=bad;
                var at=new PointD(120,280); bool failed=false;
                try {PlaceAlignedArticle(panel,page,"QA.QF1","1",0,at,at,true,.01,null,null);}
                catch(InvalidOperationException) {failed=true;}
                var group=rail.Group;
                Need(failed==bad && group!=null && group.IsValid && rail.IsValid && panel.IsValid && unknown.IsValid &&
                     page.AllFirstLevelPlacements.Contains(unknown) && group.SubPlacements.Contains(rail) &&
                     Near(rail.Location.X,75) && Near(rail.Location.Y,122),"mixed group or protected old geometry was damaged");
                Need(group.SubPlacements.Length==(bad?1:3) && MountingPanelService.Insertions==2,
                     "mixed group orphan or duplicated detail after correction; faulty alignment="+bad+
                     ", protected bounds throw="+throws+", members="+String.Join(",",group.SubPlacements.Select(p=>p.GetType().Name)));
                if(!bad) {
                    RemoveNewPlacements(page,prior);
                    Need(group.IsValid && group.SubPlacements.SequenceEqual(new Placement[]{rail}) &&
                         page.AllFirstLevelPlacements.Count==3,"mixed group retained new detail or deleted an old member");
                }
                MountingPanelService.SharedRail=null;
            }
        """)

    def test_same_shape_etch_rollback_preserves_only_the_original_instances(self):
        self.exercise_article_placement("""
            foreach(bool reindex in new[]{false,true}) {
                var page=new Page(); var panel=new Function{Page=page,Width=800,Height=900};
                var start=new PointD(120,237.5); var target=new PointD(120,280);
                var old=new G.Line{Page=page,Location=start,Width=3,Height=1};
                page.AllFirstLevelPlacements.AddRange(new Placement[]{panel,old});
                var prior=new HashSet<string>(page.AllFirstLevelPlacements.Select(p=>p.ToStringIdentifier()));
                MountingPanelService.ReindexExisting=reindex; MountingPanelService.Grouped=false;
                MountingPanelService.Insertions=0;
                var created=PlaceAlignedArticle(panel,page,"QA.QF1","1",0,start,target,true,.01,null,null);
                RemoveNewPlacements(page,prior);
                Need(MountingPanelService.Insertions==1 && !created.IsValid && old.IsValid &&
                    page.AllFirstLevelPlacements.SequenceEqual(new Placement[]{panel,old}),
                    "same-fingerprint finalization rollback: 2 -> "+page.AllFirstLevelPlacements.Count+", reindex="+reindex);
            }
            foreach(bool reindex in new[]{false,true}) foreach(bool grouped in new[]{false,true})
            foreach(bool fail in new[]{false,true}) foreach(int copies in new[]{1,2}) {
                var page=new Page(); var panel=new Function{Page=page,Width=800,Height=900};
                var spot=new PointD(122,288); var target=new PointD(120,280);
                var old=Enumerable.Range(0,copies).Select(i=>new G.Line{Page=page,Location=spot,
                    Width=3,Height=1,Name="old etched rail"}).ToArray();
                page.AllFirstLevelPlacements.Add(panel); page.AllFirstLevelPlacements.AddRange(old);
                var initial=page.AllFirstLevelPlacements.ToArray();
                var prior=new HashSet<string>(initial.Select(p=>p.ToStringIdentifier()));
                MountingPanelService.Insertions=0; MountingPanelService.DetailLocation=spot;
                MountingPanelService.PrependDetail=true;
                MountingPanelService.ReindexExisting=reindex; MountingPanelService.Grouped=grouped;
                MountingPanelService.BadAlignment=fail;
                string scenario=" reindex="+reindex+" grouped="+grouped+" fail="+fail+" copies="+copies;
                Function result=null; bool threw=false;
                try {result=PlaceAlignedArticle(panel,page,"QA.QF1","1",0,target,target,true,.01,null,null);}
                catch(InvalidOperationException){threw=true;}
                Need(threw==fail && MountingPanelService.Insertions==2,"unexpected placement result"+scenario);
                if(!fail) {
                    var all=PanelPlacementBaseline.Tree(page.AllFirstLevelPlacements).ToArray();
                    Need(all.OfType<G.Line>().Count()==copies+1 && result.IsValid,
                        "first insertion retained a duplicate same-shape etching"+scenario);
                    RemoveNewPlacements(page,prior);
                }
                Need(initial.All(p=>p.IsValid) && initial.SequenceEqual(page.AllFirstLevelPlacements) &&
                    old.All(line=>line.Group==null && Near(line.Location.X,spot.X) && Near(line.Location.Y,spot.Y)),
                    "same-shape rollback did not restore the original instances and count"+scenario);
                Need(reindex==old.All(p=>!prior.Contains(p.ToStringIdentifier())),"fixture identity regime"+scenario);
            }
            foreach(bool reindex in new[]{false,true}) foreach(bool grouped in new[]{false,true}) {
                var page=new Page(); var panel=new Function{Page=page,Width=800,Height=900};
                var start=new PointD(120,237.5); var target=new PointD(120,280);
                var old=new G.Line{Page=page,Location=start,Width=3,Height=1,Name="existing rail",LayerId=10};
                page.AllFirstLevelPlacements.AddRange(new Placement[]{panel,old});
                var prior=new HashSet<string>(page.AllFirstLevelPlacements.Select(p=>p.ToStringIdentifier()));
                MountingPanelService.RenewLineWrapper=true; MountingPanelService.DetailLocation=start;
                MountingPanelService.ReindexExisting=reindex; MountingPanelService.Grouped=grouped;
                MountingPanelService.PrependDetail=true; MountingPanelService.BadAlignment=false;
                MountingPanelService.Insertions=0;
                var created=PlaceAlignedArticle(panel,page,"QA.QF1","1",0,start,target,true,.01,null,null);
                RemoveNewPlacements(page,prior);
                var renewed=MountingPanelService.RenewedLine;
                Need(!old.IsValid && renewed!=null && renewed.IsValid && !created.IsValid &&
                    renewed.Name=="existing rail" && (renewed.ObjectIdentifier!=old.ObjectIdentifier)==reindex &&
                    page.AllFirstLevelPlacements.SequenceEqual(new Placement[]{panel,renewed}),
                    "retired wrapper or identical loose/group etching defeated multiplicity protection");
            }
        """)

    def test_replaced_reindexed_loose_rail_survives_new_etch_enumerated_first(self):
        self.exercise_article_placement("""
            var failures=new List<string>();
            foreach(string feature in new[]{"color","style","width","layer","indistinguishable"})
            foreach(string outcome in new[]{"outer","retry-outer","retry-error"}) foreach(bool partialId in new[]{false,true}) {
                var page=new Page(); var panel=new Function{Page=page,Width=800,Height=900};
                var spot=new PointD(122,288); var target=new PointD(120,280);
                var rail=new G.Line{Page=page,Location=spot,Width=3,Height=1};
                if(feature=="color") rail.Pen.ColorId=6;
                if(feature=="style") rail.Pen.StyleId=2;
                if(feature=="width") rail.Pen.Width=.35;
                if(feature=="layer") rail.LayerId=17;
                page.AllFirstLevelPlacements.AddRange(new Placement[]{panel,rail});
                var stable=new G.Line{Page=page,Location=spot,Width=3,Height=1,Pen=rail.Pen,LayerId=rail.LayerId};
                if(partialId) page.AllFirstLevelPlacements.Add(stable);
                MountingPanelService.StableRecord=partialId?stable.NativeRecord:null;
                MountingPanelService.RenewLineWrapper=true; MountingPanelService.ReindexExisting=true;
                MountingPanelService.PrependDetail=true; MountingPanelService.DetailLocation=spot;
                MountingPanelService.Insertions=0; MountingPanelService.Grouped=false;
                MountingPanelService.BadAlignment=outcome=="retry-error";
                var prior=new HashSet<string>(page.AllFirstLevelPlacements.Select(p=>p.ToStringIdentifier()));
                var at=outcome=="outer"?new PointD(120,237.5):target;
                Function created=null; bool threw=false;
                try {created=PlaceAlignedArticle(panel,page,"QA.QF1","1",0,at,target,true,.01,null,null);}
                catch(InvalidOperationException){threw=true;}
                int attempts=outcome=="outer"?1:2;
                string scenario=feature+" "+outcome+" partial ID="+partialId;
                Need(threw==(outcome=="retry-error") && MountingPanelService.Insertions==attempts,"retry state "+scenario);
                if(!threw) RemoveNewPlacements(page,prior);
                var lines=page.AllFirstLevelPlacements.OfType<G.Line>().ToArray();
                if(rail.IsValid || !lines.Any(l=>l.IsValid && Object.ReferenceEquals(l.NativeRecord,rail.NativeRecord)
                    && !prior.Contains(l.ToStringIdentifier()))) failures.Add("actual existing rail deleted: "+scenario);
                Need(!partialId || (lines.Contains(stable) && stable.IsValid),"known old sibling deleted: "+scenario);
                if(lines.Length!=1+(partialId?1:0)+(feature=="indistinguishable"?attempts:0))
                    failures.Add("unexpected same-shape survivors: "+scenario+" count="+lines.Length);
                Need(page.AllFirstLevelPlacements.Count==1+lines.Length && panel.IsValid && (created==null || !created.IsValid),
                    "PANP still present after rollback: "+scenario);
            }
            Need(failures.Count==0,String.Join(Environment.NewLine,failures));
        """)

    def test_native_family_cleanup_preserves_ambiguous_loose_lines_and_uses_text_and_block_names(self):
        self.exercise_article_placement("""
            var page=new Page(); var at=new PointD(100,100);
            var panel=new Function{Page=page,Width=800,Height=900};
            Func<G.Line> line=()=>new G.Line{Page=page,Location=at,Width=3,Height=1};
            Func<string,G.Text> label=s=>new G.Text{Page=page,Location=at,Width=2,Height=1,Contents=new G.TextValue{Value=s}};
            Func<string,Block> block=s=>new Block{Page=page,Location=at,Width=2,Height=1,Name=s};
            var prior=line(); var rail=line(); rail.LayerId=4;
            var oldText=label("DIN rail"); var oldBlock=block("DIN rail");
            page.AllFirstLevelPlacements.AddRange(new Placement[]{panel,prior,rail,oldText,oldBlock});
            var baseline=new PanelPlacementBaseline(page);
            var group=new Group{Page=page,Location=at}; var article=new Function{Page=page,Group=group,Location=at};
            var etch=line(); etch.LayerId=8; etch.Group=group; rail.Group=group; rail.Reindex();
            group.SubPlacements=new Placement[]{rail,article,etch};
            prior.IsValid=false; oldText.IsValid=false; oldBlock.IsValid=false;
            var actualOld=line(); var newLoose=line();
            var actualText=label("DIN rail"); var newText=label("Vendor");
            var actualBlock=block("DIN rail"); var newBlock=block("Vendor");
            page.AllFirstLevelPlacements.Clear();
            page.AllFirstLevelPlacements.AddRange(new Placement[]{newLoose,newText,newBlock,group,panel,actualOld,actualText,actualBlock});
            baseline.Capture(page,article).Remove();
            Need(group.IsValid && group.SubPlacements.SequenceEqual(new Placement[]{rail}) && rail.IsValid &&
                !article.IsValid && !etch.IsValid,"failed to separate the reparented rail and native PANP family");
            Need(newLoose.IsValid && actualOld.IsValid && page.AllFirstLevelPlacements.Contains(newLoose) &&
                page.AllFirstLevelPlacements.Contains(actualOld),"ambiguous loose survivors were removed");
            Need(actualText.IsValid && actualBlock.IsValid && !newText.IsValid && !newBlock.IsValid,
                "text contents and native block name must distinguish identical bounds");
        """)

    def exercise_reparented_old_record(self, second_insertion_fails):
        self.exercise_article_placement("bool retry=" + ("true;" if second_insertion_fails else "false;") + """
            var page=new Page(); var panel=new Function{Page=page,Width=800,Height=900};
            var spot=new PointD(123,289); var target=new PointD(120,280);
            Func<G.Line> railShape=()=>new G.Line{Page=page,Location=spot,Width=4,Height=1,LayerId=12,
                Pen=new G.Pen{ColorId=3,StyleId=2,Width=.35}};
            var old=railShape(); int oldId=old.ObjectIdentifier; object record=old.NativeRecord;
            page.AllFirstLevelPlacements.AddRange(new Placement[]{panel,old});
            var before=new HashSet<string>(page.AllFirstLevelPlacements.Select(p=>p.ToStringIdentifier()));
            var definite=new List<Placement>(); G.Line renewed=null,loose=null;
            MountingPanelService.Grouped=true; MountingPanelService.BadAlignment=retry;
            MountingPanelService.AfterCreate=(p,article,attempt)=>{
                var group=article.Group;
                definite.AddRange(group.SubPlacements); // PANP and etching at the insertion point.
                var distinct=new G.Rectangle{Page=p,Location=spot,Width=2,Height=.5};
                p.AllFirstLevelPlacements.Add(distinct); definite.Add(distinct);
                if(attempt!=(retry?2:1)) return;
                Need(old.IsValid && p.AllFirstLevelPlacements.Contains(old),"first attempt damaged the old rail");
                p.AllFirstLevelPlacements.Remove(old); old.IsValid=false;
                renewed=railShape(); renewed.NativeRecord=record; renewed.Group=group;
                group.SubPlacements=group.SubPlacements.Concat(new Placement[]{renewed}).ToArray();
                loose=railShape(); p.AllFirstLevelPlacements.Insert(0,loose);
                Need(renewed.ObjectIdentifier!=oldId && !Object.ReferenceEquals(old,renewed) &&
                    Object.ReferenceEquals(p.AllFirstLevelPlacements[0],loose),"wrapper/ID/ordering fixture");
            };
            bool failed=false;
            try {PlaceAlignedArticle(panel,page,"QA.QF1","1",0,retry?target:new PointD(120,237.5),target,true,.01,null,null);}
            catch(InvalidOperationException){failed=true;}
            Need(failed==retry && MountingPanelService.Insertions==(retry?2:1),"wrong alignment/rollback path");
            if(!retry) RemoveNewPlacements(page,before);
            var survivors=PanelPlacementBaseline.Tree(page.AllFirstLevelPlacements).ToArray();
            int originals=survivors.Count(p=>Object.ReferenceEquals(p.NativeRecord,record));
            Need(originals==1 && renewed.IsValid && survivors.Contains(renewed),
                "original rail record survivors="+originals+"; rollback="+(retry?"second insertion failure":"outer failure"));
            Need(loose.IsValid && survivors.Contains(loose),"indistinguishable loose candidate was removed");
            Need(definite.All(p=>!p.IsValid) && survivors.OfType<Function>().SequenceEqual(new[]{panel}),
                "definitely new PANP or graphic survived rollback");
        """)

    def test_reparented_old_record_survives_outer_rollback(self):
        self.exercise_reparented_old_record(False)

    def test_reparented_old_record_survives_second_insertion_failure(self):
        self.exercise_reparented_old_record(True)

    def test_strict_panel_fallback_policy_blocks_silent_vector_generation_by_default(self):
        # 1) Verify EnforcePanelMacroFallbackPolicy on spec-driven AutoPanel / Panel path
        self.exercise(
            "static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;\n"
            + members(PANEL, "EnforcePanelMacroFallbackPolicy", "PanelVectorDevices")
            + members("EplanStandardGenerators", "Table", "Values", "Has", "Required", "First", "Boolean", "Name", "Describe"),
            """
            var officialSpec = new Map {
                { "placements", new[] { new Map { { "deviceId", "QF1" } } } }
            };
            EnforcePanelMacroFallbackPolicy(officialSpec);

            var fallbackSpec = new Map {
                { "placements", new[] {
                    new Map { { "deviceId", "QF1" } },
                    new Map { { "deviceId", "U1" }, { "panelMacroSource", "generated-vector" } }
                } }
            };
            bool blocked = false;
            try { EnforcePanelMacroFallbackPolicy(fallbackSpec); }
            catch (InvalidOperationException ex) {
                blocked = ex.Message.Contains("U1") && ex.Message.Contains("allowProceduralFallback");
            }
            Need(blocked, "Default panel policy must halt on silent generated-vector fallback");

            fallbackSpec["allowProceduralFallback"] = true;
            EnforcePanelMacroFallbackPolicy(fallbackSpec);
            """,
        )

        # 2) Verify PlaceAlignedArticle overloads enforce AllowProceduralFallback=false by default
        host = """
            struct PointD {}
            class MacroOriginOffsetCache {}
            class Project {}
            class Placement {public string ObjectIdentifier=Guid.NewGuid().ToString();}
            class Page {public string Name="=LINE+C1/800"; public Project Project=new Project();
                public List<Placement> AllFirstLevelPlacements=new List<Placement>();}
            class CannotAddArticleException : Exception {}
            class IndexedProp<T> {public T this[int i]{get{return default(T);}set{}}}
            class FunctionProps {public IndexedProp<string> FUNC_ARTICLE_PARTNR=new IndexedProp<string>(), FUNC_ARTICLE_VARIANT=new IndexedProp<string>(); public IndexedProp<int> FUNC_ARTICLE_COUNT=new IndexedProp<int>();}
            class Reference {public string PartNr,VariantNr;}
            class Function : Placement {
                public Page Page; public List<Reference> ArticleReferences=new List<Reference>();
                public FunctionProps Properties=new FunctionProps();
                public void AddArticleReference(string part,string variant,int quantity) {
                    ArticleReferences.Add(new Reference{PartNr=part,VariantNr=variant});
                }
            }
            static class EplanProjectCli {
        """ + members(DELIVERY, "IsMountingPlatePage") + """
                public static bool SimulateGeneratedFallback;
                public static bool TryGetPlannedPanelMacro(Project p,string number,string variant,out string path) {
                    path=null; return false;
                }
                public static void PreparePanelArticles(Project project,Map spec,Map[] devices,bool planned) {
                    var row=((Map[])spec["placements"]).Single();
                    row["panelMacroPath"]=Path.GetFullPath("verified.ema");
                    if(SimulateGeneratedFallback) row["panelMacroSource"]="generated-vector";
                }
            }
            static class EplanStandardGenerators {
                public static void FinishSinglePanelPlacement(Function f,string macro,Placement[] additions) {}
            }
        """
        native = """
            static Function PlaceAlignedArticle(Function panel,Page page,string part,string variant,int view,
                PointD at,PointD target,bool left,double tolerance,MacroOriginOffsetCache cache,string digest=null) {
                var placed=new Function{Page=page};
                page.AllFirstLevelPlacements.Add(placed);
                return placed;
            }
            static void RemoveNewPlacements(Page page,HashSet<string> prior) {
                page.AllFirstLevelPlacements.RemoveAll(p=>!prior.Contains(p.ObjectIdentifier));
            }
        """
        wrappers = "\n".join(overloads(PANEL, "PlaceAlignedArticle")) + members("EplanApiToolkit", "PlaceAlignedArticle")
        self.exercise(wrappers + native, """
            var page=new Page(); var panel=new Function{Page=page}; page.AllFirstLevelPlacements.Add(panel);
            var pt=new PointD(); File.WriteAllBytes("verified.ema",Encoding.ASCII.GetBytes("abc"));
            EplanProjectCli.SimulateGeneratedFallback=true;
            bool blocked8=false, blocked10=false;
            try { PlaceAlignedArticle(panel,page,"QA.MISSING","1",0,pt,pt,true); }
            catch (InvalidOperationException ex) { blocked8=ex.Message.Contains("QA.MISSING"); }
            try { PlaceAlignedArticle(panel,page,"QA.MISSING","1",0,pt,pt,true,.01,null); }
            catch (InvalidOperationException ex) { blocked10=ex.Message.Contains("QA.MISSING"); }
            Need(blocked8 && blocked10, "Default PlaceAlignedArticle overloads must block silent generated-vector fallback");
            Need(page.AllFirstLevelPlacements.Count==1, "No placements must be created when fallback policy blocks");
            var approved=PlaceAlignedArticle(panel,page,"QA.MISSING","1",0,pt,pt,true,.01,null,true);
            Need(approved!=null && page.AllFirstLevelPlacements.Count==2, "Explicit allowProceduralFallback=true must succeed");
        """, host)

    def test_pxf123_pure_vector_block_macros_are_validated_strictly(self):
        self.exercise(macro_health_members(), """
            Func<string,string,string> sline=(a,b)=>"<S31x5 R7='5/12' A531='"+a+"' A532='"+b+"'/>";
            Func<string,string,string> oline=(a,b)=>"<O31 A531='"+a+"' A532='"+b+"'/>";
            Func<string,string,string> write=(name,body)=>{
                string p=Path.GetFullPath(name);
                File.WriteAllText(p,"<EplanPxfRoot Type='WindowMacro' Version='2027.0.27418' PxfVersion='1.23'>"+body+"</EplanPxfRoot>");
                return p;
            };
            Func<string,int[],bool> ok=(p,vars)=>HealthyPanelMacro(p,vars,s=>s,Directory.GetCurrentDirectory());
            string layers="<O76 A1='76/1' A1424='PANEL_LAYER_1'/>";
            string frames="<O37 A1='37/10'><S40x1201 A762='12/264'><S39x761 A751='1' A752='0' A753='0' A754='1'/></S40x1201>"
                +"<S89x5 R7='37/10' A1651='0/-115' A1652='45/0'/></O37>"
                +"<O17 A1='17/11'><S40x1201 A762='12/264'><S39x761 A751='1' A752='0' A753='0' A754='1'/></S40x1201>"
                +"<S89x5 R7='17/11' A1651='0/-115' A1652='45/0'/></O17>";
            string blockOutline=sline("0/-115","45/-115")+sline("45/-115","45/0")+sline("45/0","0/0")+sline("0/0","0/-115");
            string richBlockContent=blockOutline
                +sline("8/-15","36/-15")+sline("8/-92","36/-92")
                +"<S32x5 R7='5/12' A553='0' A554='3.14159265358979' A555='22.5/-111' A556='2.15/0' A557='1'/>"
                +"<S34x5 R7='5/12' A621='26.4/-102.7;26.9/-102.3;27.3/-102.8;26.9/-103.2;26.4/-102.7' A623='0'/>"
                +"<S89x5 R7='5/12' A1651='9.6/-73.6' A1652='35.4/-90.6'/>"
                +"<S30x5 R7='5/12' A501='10/-13' A511='??_??@PANEL;'/>"
                +"<S144x5 R7='5/12' R9='5/13'><S40x1201 A762='24/-97'><S39x761 A751='1' A752='0' A753='0' A754='1'/></S40x1201></S144x5>";
            string nestedPe="<O5 A1='5/13'><S31x5 R7='5/13' A531='-0.7/-2.5' A532='0.04/-2.5'/>"
                +"<S31x5 R7='5/13' A531='-0.9/-2.1' A532='0.23/-2.1'/></O5>";
            string placeMain="<O144 A1='144/14' R9='5/12'><S40x1201 A762='12/264'><S39x761 A751='1' A752='0' A753='0' A754='1'/></S40x1201></O144>";
            Func<int,string,string> variant=(id,o26)=>"<MacroVariant MacroFuncType='6' VariantId='"+id+"'>"+layers+"<O4><O26>"+o26+"</O26></O4></MacroVariant>";

            // 1. Realistic EPLAN 2027 PXF 1.23 pure-vector macro (two healthy RT=6 variants, 0 images).
            string pxf123=write("pxf123-switch.ema",
                variant(0,frames+nestedPe+"<O5 A1='5/12'>"+richBlockContent+"</O5>"+placeMain)
                +variant(1,frames+nestedPe+"<O5 A1='5/12'>"+richBlockContent+"</O5>"+placeMain));
            Need(ok(pxf123,new[]{0,1}),"PXF 1.23 pure-vector O5 block macro must pass HealthyPanelMacro");
            int fallbackCalls=0;
            Need(SelectPanelMacro(new[]{pxf123},new string[0],false,p=>ok(p,new[]{0,1}),()=>{fallbackCalls++;return "gen.ema";})==pxf123
                 && fallbackCalls==0,"healthy PXF 1.23 vendor macro must be selected without fallback");

            // 2. Inline O76/S31x5+S32x5+S34x5 pure-vector container inside O4 also passes.
            string inlineO76=write("pxf123-o76.ema",
                "<MacroVariant MacroFuncType='6' VariantId='0'><O4><O76>"
                +blockOutline+sline("6/-20","39/-20")
                +"<S32x5 A553='0' A554='3.14159265358979' A555='22.5/-50' A556='3/0' A557='1'/>"
                +"<S34x5 A621='10/-60;35/-60;35/-80;10/-80;10/-60'/>"
                +"</O76></O4></MacroVariant>");
            Need(ok(inlineO76,new[]{0}),"PXF 1.23 pure-vector S31x5/S32x5/S34x5 inside O76 must pass");

            // 3. Mixed legacy O31 + scaled PXF 1.23 O5/O144 block passes.
            string mixed=write("pxf123-mixed.ema",variant(0,frames
                +oline("12/149","57/149")+oline("57/149","57/264")+oline("57/264","12/264")+oline("12/264","12/149")
                +"<O5 A1='5/12'>"+sline("5/-20","40/-20")+"</O5>"
                +"<O144 R9='5/12'><S40x1201 A762='12/264'><S39x761 A751='0.98' A752='0' A753='0' A754='1'/></S40x1201></O144>"));
            Need(ok(mixed,new[]{0}),"mixed O31 + scaled O5/O144 block must pass");

            // 4. Bare 4-line PXF 1.23 rectangle in O5 or O76 must still be rejected.
            string hollowBlock=write("pxf123-hollow-block.ema",variant(0,frames+"<O5 A1='5/12'>"+blockOutline+"</O5>"+placeMain));
            Need(!ok(hollowBlock,new[]{0}),"bare 4-line PXF 1.23 O5 rectangle must be rejected");
            string hollowO76=write("pxf123-hollow-o76.ema",
                "<MacroVariant MacroFuncType='6' VariantId='0'><O4><O76>"+blockOutline+"</O76></O4></MacroVariant>");
            Need(!ok(hollowO76,new[]{0}),"bare 4-line PXF 1.23 O76 rectangle must be rejected");

            // 5. Structural O37/O17 S89x5 frames alone (even nested with different extents) must be rejected.
            string emptyFrames=write("pxf123-empty-frames.ema",variant(0,
                "<O37 A1='37/1'><S40x1201 A762='312/996'/><S89x5 R7='37/1' A1651='0/-116' A1652='1016/0'/></O37>"
                +"<O17 A1='17/2'><S40x1201 A762='320/988'/><S89x5 R7='17/2' A1651='0/-100' A1652='1000/0'/></O17>"));
            Need(!ok(emptyFrames,new[]{0}),"O37/O17 structural S89x5 frames without drawn graphics must be rejected");

            // 6. Coincident transformed O5 border on top of page-level O31 border must still be rejected.
            string doubleBorder=write("pxf123-double-border.ema",variant(0,frames
                +oline("12/149","57/149")+oline("57/149","57/264")+oline("57/264","12/264")+oline("12/264","12/149")
                +"<O5 A1='5/12'>"+blockOutline+"</O5>"+placeMain));
            Need(!ok(doubleBorder,new[]{0}),"coincident transformed O5 border and O31 border must be rejected");

            // 7. Missing O91 or S91x5 raster references still strictly fail even with rich PXF 1.23 vectors.
            string missingO91=write("pxf123-missing-o91.ema",variant(0,frames
                +"<O5 A1='5/12'>"+richBlockContent+"</O5>"+placeMain
                +"<O91 A1671='missing.png' A1651='12/149' A1652='57/264'/>"));
            Need(!ok(missingO91,new[]{0}),"missing O91 image must fail even when rich PXF 1.23 vectors exist");
            string missingS91=write("pxf123-missing-s91.ema",variant(0,frames
                +"<O5 A1='5/12'>"+richBlockContent+"<S91x5 R7='5/12' A1671='missing.png' A1651='0/-115' A1652='45/0'/></O5>"+placeMain));
            Need(!ok(missingS91,new[]{0}),"missing S91x5 block image must fail");
            File.WriteAllBytes("valid-block.png",WhitePixel);
            string validS91=write("pxf123-valid-s91.ema",variant(0,frames
                +"<O5 A1='5/12'><S91x5 R7='5/12' A1671='valid-block.png' A1651='0/-115' A1652='45/0'/></O5>"+placeMain));
            Need(ok(validS91,new[]{0}),"valid S91x5 block image must pass");

            // 8. Cyclic O5/S144x5 reference must terminate cleanly without stack overflow.
            string cyclic=write("pxf123-cyclic.ema",variant(0,
                "<O5 A1='5/12'>"+blockOutline+"<S144x5 R9='5/12'><S40x1201 A762='0/0'/></S144x5></O5>"+placeMain));
            Need(!ok(cyclic,new[]{0}),"cyclic hollow block must terminate safely and be rejected");
        """, panel_geometry_rules())
