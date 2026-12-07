"""Exercise the native title and report rules against stock-template and evaluated-page fixtures."""
import os
from pathlib import Path
import re
import subprocess
import tempfile
import unittest
from xml.etree import ElementTree

from scripts.release_gate import valid_report_quantities

ROOT = Path(__file__).resolve().parents[1]
KIT = ROOT / "runtime" / "eplan-api-kit"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "csc.exe"


def method(source, name):
    match = re.search(r"^        private static [^\n]+ " + name + r"\(", source, re.MULTILINE)
    end = source.index("\n        }", match.start()) + len("\n        }")
    return source[match.start():end]


class ReleaseReportEvidence(unittest.TestCase):
    def test_full_release_rejects_false_success_and_missing_row_identity(self):
        row = {"page": "=FINAL+C/910", "objectId": "52", "quantity": 3}
        def check(rows):
            return valid_report_quantities({"passed": True, "issues": [], "quantities": rows})
        self.assertTrue(check([row]))
        for n in (0, -1, True, "", float("nan"), float("inf")):
            self.assertFalse(check([{**row, "quantity": n}]), n)
        self.assertFalse(check([]))
        self.assertFalse(check([row, row]))
        self.assertFalse(check([{**row, "objectId": ""}]))
        self.assertFalse(check([{**row, "page": None}]))

    def test_project_frame_checker_is_an_explicit_project_field(self):
        root = ElementTree.parse(ROOT / "templates" / "frames" / "STANDARD_IEC_A4_LANDSCAPE.fn1")
        fields = {(x.get("A951"), x.get("A771")) for x in root.iter("O53")}
        self.assertTrue({("14", "10011"), ("14", "10013"), ("14", "10015"),
                         ("14", "10162"), ("14", "10300")}.issubset(fields))
        self.assertNotIn(("4", "11022"), fields)


@unittest.skipUnless(CSC.is_file(), "Requires the Windows framework compiler, without EPLAN")
class NativeEvaluatedReports(unittest.TestCase):
    def test_stock_title_bindings_and_66_page_report_regression(self):
        reports = (KIT / "EplanProjectCli.ReportQuality.cs").read_text(encoding="utf-8")
        commands = (KIT / "EplanProjectCli.Commands.cs").read_text(encoding="utf-8")
        structs = reports[reports.index("        private sealed class ReportQuantity"):
                          reports.index("        private static ReportQuality ReadReportQuality")]
        body = structs + "\n".join(method(reports, name) for name in (
            "ReadReportQuality", "IsQuantityProperty", "ParseReportQuantity", "CompositeQuantityColumns"))
        body += "\n".join(method(commands, name) for name in (
            "IsStockBaseName", "SeedProjectName", "StockTitleValue", "ReportTextVariants", "NormalizeReportText"))
        with tempfile.TemporaryDirectory() as scratch:
            directory = Path(scratch)
            src, exe = directory / "Reports.cs", directory / "Reports.exe"
            src.write_text(HARNESS + body + CASES, encoding="utf-8")
            for args in ([CSC, "/nologo", "/langversion:5", "/codepage:65001", f"/out:{exe}", src], [exe]):
                answer = subprocess.run(args, capture_output=True, text=True, errors="replace")
                self.assertEqual(answer.returncode, 0, answer.stdout + answer.stderr)


HARNESS = """
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
public enum DocumentType { Circuit, TitlePage, PartsSumList, PartsList, TerminalStripOverview }
public class Project {}
public class ReportBlock { public bool IsValid = true; public DocumentType Type; public string FormName = "Parts"; }
public class PageProperties { public string PAGE_NOMINATIOMN = "zh_CN@页;"; }
public class NativeId { public int AsInt; }
public class Point { public double X, Y; }
public class PlaceHolderText {
 public bool IsValid = true;
 public string Contents, Id;
 public Point Location = new Point();
 public NativeId PropDescr = new NativeId();
}
public class Page {
 public string Name; public DocumentType PageType; public ReportBlock ReportBlock;
 public PageProperties Properties = new PageProperties();
 public List<PlaceHolderText> AllPlacements = new List<PlaceHolderText>();
}
public static class Runtime {
 private static string Read(Func<object> f) { return Convert.ToString(f()); }
 private static string Id(PlaceHolderText c) { return c.Id; }
 private static bool IsDeliveryDesignPage(Page p) { return p.PageType == DocumentType.Circuit; }
 private static double[] ReadQuantityColumns(Project project, string name) {
   var xml = new XmlDocument();
   xml.LoadXml("<R><O52 A941='0' A501='72/250' A950='[10001&lt;20500,0,2&gt;][10001&lt;20499,0,0&gt;]'/>" +
     "<O52 A941='0' A501='370/250' A950='[(&lt;10001&lt;20499&gt;&gt;*&lt;117&lt;22109&gt;&gt;)0,0,2]'/>" +
     "<O52 A941='0' A501='300/250' A950='[10001&lt;22003,0&gt;]'/></R>");
   return CompositeQuantityColumns(xml);
 }
 private static Page Design(int n) { return new Page { Name = "=CELL+C/" + n, PageType = DocumentType.Circuit }; }
 private static Page Report(int number, DocumentType type) {
   return new Page { Name = "=FINAL+C/" + number, PageType = type, ReportBlock = new ReportBlock { Type = type } };
 }
 private static PlaceHolderText Cell(int id, string objectId, double x, string text) {
   return new PlaceHolderText { PropDescr = new NativeId { AsInt = id }, Id = objectId, Contents = "??_??@" + text + ";",
     Location = new Point {X = x, Y = 220} };
 }
 private static void Need(bool ok, string name) { if (!ok) throw new Exception(name); }
"""

CASES = """
 public static void Main() {
   foreach (string seed in new[]{"IEC_bas001","IEC_bas003","GB_bas001"}) {
     Need(StockTitleValue(10013,seed),"sample drawing number");
     Need(SeedProjectName(seed+".zw9","Line-QA",null,true)=="Line-QA","native project identity");
   }
   Need(SeedProjectName("approved.elk","scratch",null,false)=="approved","copy keeps approved project identity");
   Need(StockTitleValue(10011,"de_DE@Basisprojekt mit Kennzeichnungsstruktur gemäß IEC;"), "multilingual template");
   Need(!StockTitleValue(10011,"Line 1 control cabinet") && !StockTitleValue(10013,"JOB-01"),"approved identity");
   Need(StockTitleValue(10901,"de_DE@EPLAN Beispielprojekt;zh_CN@示例项目;"),"cover note");
   var refPages = Enumerable.Range(1,17).Select(Design).ToArray();
   var p = new Project();
   Need(ReadReportQuality(p,refPages).passed, "R05 design review without full-release reports");
   var bom = Report(910,DocumentType.PartsSumList);
   bom.AllPlacements.Add(Cell(0,"qty",72,"3"));
   bom.AllPlacements.Add(Cell(20503,"zero-price",380,"0.00"));
   bom.AllPlacements.Add(Cell(0,"calculated-price",370,"0"));
   var good = ReadReportQuality(p,refPages.Concat(new[]{bom}).ToArray());
   Need(good.passed && good.quantities.Count==1 && good.quantities[0].quantity==3,"genuine evaluated count, zero price");
   bom.AllPlacements[0].Contents="??_??@0;";
   var many = new List<Page>();
   many.AddRange(Enumerable.Range(1,4).Select(i=>new Page{Name="/"+i,PageType=DocumentType.TitlePage}));
   many.Add(Design(10));
   many.Add(bom);
   for(int i=0;i<46;i++){
      var report=Report(920+i,DocumentType.TerminalStripOverview); report.Properties.PAGE_NOMINATIOMN="zh_CN@;";
      many.Add(report);
   }
   many.AddRange(Enumerable.Range(20,14).Select(Design));
   var bad=ReadReportQuality(p,many.ToArray());
   var codes=bad.issues.Select(row=>(string)row.GetType().GetProperty("code").GetValue(row,null)).ToArray();
   Need(many.Count==66 && codes.Count(c=>c=="interleavedReport")==47 && codes.Count(c=>c=="emptyReportTitle")==46 &&
        codes.Count(c=>c=="nonPositiveBomQuantity")==1, "66-page interleaved unnamed reports and zero ghost row");
   bom.AllPlacements.Clear();
   Need(!ReadReportQuality(p,new[]{bom}).passed,"missing quantity evidence");
   bom.AllPlacements.Add(Cell(20499,"count",30,"1,5"));
   Need(ReadReportQuality(p,new[]{bom}).quantities[0].quantity==1.5,"native scalar, decimal comma");
   foreach (string unit in new[]{"套","根","台","支","卷","盒","组","块","m²","mm²"}) {
     double parsed;
     Need(ParseReportQuantity("2.5 " + unit, out parsed) && parsed == 2.5, "unit " + unit);
   }
   var partsList = Report(911, DocumentType.PartsList);
   partsList.AllPlacements.Add(Cell(20499, "pl-zero", 30, "0 套"));
   var plBad = ReadReportQuality(p, new[]{partsList});
   Need(!plBad.passed && plBad.issues.Count == 1, "PartsList zero quantity must fail");
   partsList.AllPlacements[0].Contents = "??_??@4 根;";
   var plGood = ReadReportQuality(p, new[]{partsList});
   Need(plGood.passed && plGood.quantities.Count == 1 && plGood.quantities[0].quantity == 4, "PartsList positive unit quantity");
 }
}
"""
