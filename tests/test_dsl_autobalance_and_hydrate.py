"""Verify cross-page interruption star auto-balancing and resolved-parts hydration DSL."""

import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import unittest

from scripts import preflight_env


REPO = Path(__file__).resolve().parents[1]
KIT = REPO / "runtime" / "eplan-api-kit"
SOURCE = KIT / "EplanSchematicDsl.AutoBalanceAndHydrate.cs"
RESOLVE_PARTS = REPO / "scripts" / "resolve_parts.py"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")


STUBS_AND_HARNESS = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.MasterData;
using D = EplanEngineering.Runtime.EplanSchematicDsl;

namespace Eplan.EplApi.Base
{
    public struct PointD
    {
        public double X { get; set; }
        public double Y { get; set; }
        public PointD(double x, double y) : this() { X = x; Y = y; }
    }

    public class BaseException : Exception
    {
        public BaseException(string message = "base") : base(message) { }
    }

    public static class ISOCode
    {
        public enum Language { L_en_US, L_zh_CN, L___ }
    }

    public class MultiLangString
    {
        private readonly Dictionary<ISOCode.Language, string> map = new Dictionary<ISOCode.Language, string>();
        public void AddString(ISOCode.Language lang, string text) { map[lang] = text; }
        public string GetStringToDisplay(ISOCode.Language lang)
        {
            string val;
            return map.TryGetValue(lang, out val) ? val : map.Values.FirstOrDefault() ?? "";
        }
        public override string ToString() { return map.Values.FirstOrDefault() ?? ""; }
    }

    public static class PathMap
    {
        public static readonly Dictionary<string, string> Variables =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string SubstitutePath(string raw)
        {
            if (String.IsNullOrEmpty(raw)) return raw;
            string current = raw;
            foreach (var kv in Variables)
            {
                string token = "$(" + kv.Key + ")";
                if (current.StartsWith(token, StringComparison.OrdinalIgnoreCase))
                    current = kv.Value + current.Substring(token.Length);
            }
            return current;
        }
    }
}

namespace Eplan.EplApi.DataModel
{
    public class EmptyPropertyException : Exception { }
    public class PropertyNotFoundException : Exception { }

    public class PropertyValue
    {
        public object Value;
        public bool IsEmpty
        {
            get
            {
                if (Value == null) return true;
                var s = Value as string;
                if (s != null) return s.Length == 0;
                return false;
            }
        }
        public override string ToString() { return Value == null ? "" : Convert.ToString(Value, CultureInfo.InvariantCulture); }
        public static implicit operator PropertyValue(string value) { return new PropertyValue { Value = value }; }
        public static implicit operator PropertyValue(MultiLangString value) { return new PropertyValue { Value = value }; }
        public static implicit operator PropertyValue(double value) { return new PropertyValue { Value = value }; }
        public static implicit operator PropertyValue(bool value) { return new PropertyValue { Value = value }; }
        public static implicit operator string(PropertyValue pv) { return pv == null || pv.IsEmpty ? "" : pv.ToString(); }
        public static implicit operator double(PropertyValue pv)
        {
            if (pv == null || pv.IsEmpty) throw new EmptyPropertyException();
            return Convert.ToDouble(pv.Value, CultureInfo.InvariantCulture);
        }
        public static implicit operator bool(PropertyValue pv)
        {
            if (pv == null || pv.IsEmpty) throw new EmptyPropertyException();
            return Convert.ToBoolean(pv.Value, CultureInfo.InvariantCulture);
        }
    }

    public class PagePropertyList
    {
        public PropertyValue PAGE_COUNTER = new PropertyValue();
    }

    public class InterruptionPointPropertyList
    {
        public PropertyValue INTERRUPTIONPOINT_SHOWALLCROSSREFERENCES = new PropertyValue();
        public PropertyValue INTERRUPTIONPOINT_SHOWALLCROSSREFERENCEDESTINATIONS = new PropertyValue();
    }

    public class ArticlePropertyList
    {
        public PropertyValue ARTICLE_WIDTH = new PropertyValue();
        public PropertyValue ARTICLE_HEIGHT = new PropertyValue();
        public PropertyValue ARTICLE_DEPTH = new PropertyValue();
        public PropertyValue ARTICLE_ORDERNR = new PropertyValue();
        public PropertyValue ARTICLE_TYPENR = new PropertyValue();
        public PropertyValue ARTICLE_DESCR1 = new PropertyValue();
        public PropertyValue ARTICLE_MACRO = new PropertyValue();
        public PropertyValue ARTICLE_GROUPSYMBOLMACRO = new PropertyValue();
    }

    public class ReportBlock
    {
        public bool IsValid = true;
        public string FormName = "REPORT_FORM";
    }

    public class Placement
    {
        private static long nextId = 100;
        public long ObjectIdentifier = nextId++;
        public bool IsValid = true;
        public bool IsPlaced = true;
        public Page Page { get; set; }
        public Project Project { get { return Page != null ? Page.Project : null; } }
        public PointD Location { get; set; }
    }

    public class SymbolReference : Placement
    {
        public string Name { get; set; }
    }

    public class InterruptionPoint : SymbolReference
    {
        public bool IsStarSource { get; set; }
        public readonly InterruptionPointPropertyList Properties = new InterruptionPointPropertyList();
    }

    public class Page
    {
        public bool IsValid = true;
        public Project Project { get; set; }
        public string Name { get; set; }
        public ReportBlock ReportBlock { get; set; }
        public readonly PagePropertyList Properties = new PagePropertyList();
        public readonly List<Placement> Placements = new List<Placement>();
        public Placement[] AllPlacements { get { return Placements.ToArray(); } }

        public InterruptionPoint AddInterruption(string name, double x, double y, bool isStarSource = false,
            bool isValid = true, bool isPlaced = true, long? explicitId = null)
        {
            var ip = new InterruptionPoint
            {
                Name = name,
                Location = new PointD(x, y),
                IsStarSource = isStarSource,
                IsValid = isValid,
                IsPlaced = isPlaced,
                Page = this
            };
            if (explicitId.HasValue) ip.ObjectIdentifier = explicitId.Value;
            Placements.Add(ip);
            return ip;
        }
    }

    public class Project
    {
        public bool IsValid = true;
        public bool IsReadOnly = false;
        public string ProjectLinkFilePath { get; set; }
        public readonly List<Page> PagesList = new List<Page>();
        public readonly List<Article> ArticlesList = new List<Article>();
        public Page[] Pages { get { return PagesList.ToArray(); } }

        public Page AddPage(string name, string counter = null, bool isReport = false, bool isValid = true)
        {
            var page = new Page
            {
                Project = this,
                Name = name,
                IsValid = isValid,
                ReportBlock = isReport ? new ReportBlock() : null
            };
            if (counter != null) page.Properties.PAGE_COUNTER = counter;
            PagesList.Add(page);
            return page;
        }
    }
}

namespace Eplan.EplApi.DataModel.MasterData
{
    public class Article
    {
        public bool IsValid = true;
        public string PartNr { get; set; }
        public string VariantNr { get; set; }
        public readonly ArticlePropertyList Properties = new ArticlePropertyList();
    }
}

namespace EplanEngineering.Runtime
{
    public static class EplanProjectCli
    {
        public static int GetOrCreateCallCount;

        internal static Article[] SafeProjectArticles(Project project)
        {
            if (project == null || !project.IsValid) return new Article[0];
            return project.ArticlesList.Where(a => a != null && a.IsValid).ToArray();
        }

        public static Article GetOrCreateProjectArticle(Project project, string partNumber, string variant = "1")
        {
            GetOrCreateCallCount++;
            if (project == null || !project.IsValid) throw new ArgumentNullException("project");
            if (String.IsNullOrWhiteSpace(partNumber)) throw new ArgumentException("Part number is required.", "partNumber");
            string normVar = String.IsNullOrWhiteSpace(variant) ? "1" : variant;
            var existing = project.ArticlesList.FirstOrDefault(a =>
                a != null && a.IsValid &&
                String.Equals(a.PartNr, partNumber, StringComparison.OrdinalIgnoreCase) &&
                String.Equals(String.IsNullOrWhiteSpace(a.VariantNr) ? "1" : a.VariantNr, normVar, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;
            var created = new Article { PartNr = partNumber, VariantNr = normVar };
            project.ArticlesList.Add(created);
            return created;
        }
    }

    public static partial class EplanSchematicDsl
    {
        internal static MultiLangString Localized(string value)
        {
            var text = new MultiLangString();
            text.AddString(ISOCode.Language.L_en_US, value);
            text.AddString(ISOCode.Language.L_zh_CN, value);
            return text;
        }
    }
}

public static class AutoBalanceHydrateSmoke
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("ASSERT FAILED: " + message);
    }

    static void ExpectThrows<TException>(Action action, string label) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new Exception("Expected " + typeof(TException).Name + " for " + label);
    }

    static void CasePlanStarSelection()
    {
        // Empty
        var empty = D.PlanInterruptionStarSelection(new List<D.InterruptionPointCandidate>());
        Check(empty.Mode == "empty" && empty.SelectedSourceIndex == -1 && empty.DesiredStarSource.Length == 0, "empty decision");

        // Unpaired preserves existing flag
        var unpaired = D.PlanInterruptionStarSelection(new[]
        {
            new D.InterruptionPointCandidate { Name = "SOLO", PageName = "=P+K/20", PageCounter = 20, IsStarSource = true }
        });
        Check(unpaired.Mode == "unpaired" && unpaired.SelectedSourceIndex == -1 && unpaired.DesiredStarSource[0], "unpaired decision");

        // Point-to-point forces both false
        var p2p = D.PlanInterruptionStarSelection(new[]
        {
            new D.InterruptionPointCandidate { Name = "PAIR", PageName = "=P+K/10", PageCounter = 10, IsStarSource = true },
            new D.InterruptionPointCandidate { Name = "PAIR", PageName = "=P+K/20", PageCounter = 20, IsStarSource = true }
        });
        Check(p2p.Mode == "point-to-point" && p2p.SelectedSourceIndex == -1 &&
              !p2p.DesiredStarSource[0] && !p2p.DesiredStarSource[1], "point-to-point clears both");

        // Priority (a): explicit preferred beats existing star and power band
        var prioA = D.PlanInterruptionStarSelection(new[]
        {
            new D.InterruptionPointCandidate { Name = "NET", PageName = "=P+K/10", PageCounter = 10, IsStarSource = true },
            new D.InterruptionPointCandidate { Name = "NET", PageName = "=P+K/200", PageCounter = 200, IsPreferredSource = true },
            new D.InterruptionPointCandidate { Name = "NET", PageName = "=P+K/210", PageCounter = 210 }
        });
        Check(prioA.Mode == "star" && prioA.SelectedSourceIndex == 1 &&
              !prioA.DesiredStarSource[0] && prioA.DesiredStarSource[1] && !prioA.DesiredStarSource[2], "priority (a) wins");

        // Priority (b): existing star beats source bands; multiple existing stars pick lowest page number
        var prioB = D.PlanInterruptionStarSelection(new[]
        {
            new D.InterruptionPointCandidate { Name = "NET", PageName = "=P+K/10", PageCounter = 10, IsStarSource = false },
            new D.InterruptionPointCandidate { Name = "NET", PageName = "=P+K/110", PageCounter = 110, IsStarSource = true },
            new D.InterruptionPointCandidate { Name = "NET", PageName = "=P+K/50", PageCounter = 50, IsStarSource = true }
        });
        Check(prioB.SelectedSourceIndex == 2, "priority (b) lowest page number among existing stars");

        // Priority (c): default bands power (10..49) > safety (600..699) > plc (100..199) > other
        var safetyVsPlc = D.PlanInterruptionStarSelection(new[]
        {
            new D.InterruptionPointCandidate { Name = "ESTOP", PageName = "=P+K/105", PageCounter = -1 },
            new D.InterruptionPointCandidate { Name = "ESTOP", PageName = "=P+K/205", PageCounter = -1 },
            new D.InterruptionPointCandidate { Name = "ESTOP", PageName = "=P+K/600.1", PageCounter = -1 }
        });
        Check(safetyVsPlc.SelectedSourceIndex == 2, "safety band 600..699 beats PLC 100..199");

        var powerVsSafety = D.PlanInterruptionStarSelection(new[]
        {
            new D.InterruptionPointCandidate { Name = "24V", PageName = "=P+K/600", PageCounter = 600 },
            new D.InterruptionPointCandidate { Name = "24V", PageName = "=P+K/12", PageCounter = 12 },
            new D.InterruptionPointCandidate { Name = "24V", PageName = "=P+K/100", PageCounter = 100 }
        });
        Check(powerVsSafety.SelectedSourceIndex == 1, "power band 10..49 beats safety 600..699");

        // Custom PreferredSourcePageBands
        var customOpts = new D.InterruptionBalanceOptions { PreferredSourcePageBands = new[] { 300, 399, 10, 49 } };
        var customBand = D.PlanInterruptionStarSelection(new[]
        {
            new D.InterruptionPointCandidate { Name = "BUS", PageName = "=P+K/10", PageCounter = 10 },
            new D.InterruptionPointCandidate { Name = "BUS", PageName = "=P+K/320", PageCounter = 320 },
            new D.InterruptionPointCandidate { Name = "BUS", PageName = "=P+K/200", PageCounter = 200 }
        }, customOpts);
        Check(customBand.SelectedSourceIndex == 1, "custom band order respected");

        // Priority (d): deterministic lowest page -> pageName -> X -> Y when outside all bands
        var samePageXY = D.PlanInterruptionStarSelection(new[]
        {
            new D.InterruptionPointCandidate { Name = "SIG", PageName = "=P+K/250", PageCounter = 250, X = 120, Y = 50 },
            new D.InterruptionPointCandidate { Name = "SIG", PageName = "=P+K/250", PageCounter = 250, X = 40, Y = 100 },
            new D.InterruptionPointCandidate { Name = "SIG", PageName = "=P+K/250", PageCounter = 250, X = 40, Y = 60 }
        });
        Check(samePageXY.SelectedSourceIndex == 2, "same-page tie-break picks lowest X then lowest Y");

        // Invalid band options validation
        ExpectThrows<ArgumentException>(() =>
            D.PlanInterruptionStarSelection(new[] { new D.InterruptionPointCandidate { Name = "A" } },
                new D.InterruptionBalanceOptions { PreferredSourcePageBands = new[] { 10, 20, 30 } }),
            "odd band array");
        ExpectThrows<ArgumentException>(() =>
            D.PlanInterruptionStarSelection(new[] { new D.InterruptionPointCandidate { Name = "A" } },
                new D.InterruptionBalanceOptions { PreferredSourcePageBands = new[] { 50, 10 } }),
            "inverted band range");

        Console.WriteLine("OK:plan_star_selection");
    }

    static void CaseAutoBalanceModesAndPriorities()
    {
        var project = new Project();
        var p12 = project.AddPage("=P01+K1/12", "12");
        var p55 = project.AddPage("=P01+K1/55", "55");
        var p105 = project.AddPage("=P01+K1/105", "105");
        var p205 = project.AddPage("=P01+K1/205", "205");
        var p300 = project.AddPage("=P01+K1/300", "300");
        var p600 = project.AddPage("=P01+K1/600", "600");

        // 1) Unpaired net
        var solo = p205.AddInterruption("NET_SOLO", 40, 80, false);

        // 2) Point-to-point net with BOTH mistakenly marked IsStarSource = true
        var pairA = p12.AddInterruption("NET_PAIR", 20, 100, true);
        var pairB = p105.AddInterruption("NET_PAIR", 20, 100, true);

        // 3) Point-to-point net already clean
        p55.AddInterruption("NET_PAIR_OK", 30, 100, false);
        p205.AddInterruption("NET_PAIR_OK", 30, 100, false);

        // 4) Star net with NO star source -> power band /12 wins over /105 and /205
        var pwr1 = p105.AddInterruption("24V_MAIN", 50, 120, false);
        var pwr2 = p12.AddInterruption("24V_MAIN", 50, 120, false);
        var pwr3 = p205.AddInterruption("24V_MAIN", 50, 120, false);

        // 5) Star net safety /600 vs PLC /105 vs drive /205 -> /600 wins
        var saf1 = p105.AddInterruption("S_24V", 60, 120, false);
        var saf2 = p205.AddInterruption("S_24V", 60, 120, false);
        var saf3 = p600.AddInterruption("S_24V", 60, 120, false);

        // 6) Star net with TWO existing star sources (/55 and /105) -> /55 wins
        var dup1 = p12.AddInterruption("DUP_STAR", 70, 120, false);
        var dup2 = p55.AddInterruption("DUP_STAR", 70, 120, true);
        var dup3 = p105.AddInterruption("DUP_STAR", 70, 120, true);
        var dup4 = p205.AddInterruption("DUP_STAR", 70, 120, false);

        // 7) Star net with MarkPreferredStarSource on /300 beating /12 and existing star on /55
        var pref1 = p12.AddInterruption("PREF_NET", 80, 120, false);
        var pref2 = p55.AddInterruption("PREF_NET", 80, 120, true);
        var pref3 = p300.AddInterruption("PREF_NET", 80, 120, false);
        D.MarkPreferredStarSource(pref3);

        // 8) Star net verifying ObjectIdentifier match across different wrapper instance + fallback match when id == 0
        var fbA = p12.AddInterruption("FALLBACK_PREF", 90, 100, false, true, true, 0);
        var fbB = p205.AddInterruption("FALLBACK_PREF", 90, 100, false, true, true, 0);
        var fbC = p300.AddInterruption("FALLBACK_PREF", 90, 100, false, true, true, 0);
        // Mark via a separate wrapper with identical page/location/name and ObjectIdentifier == 0
        var fbMarker = new InterruptionPoint
        {
            Name = "FALLBACK_PREF",
            Location = new PointD(90, 100),
            Page = p300,
            ObjectIdentifier = 0
        };
        D.MarkPreferredStarSource(fbMarker);

        var report = D.AutoBalanceInterruptionStars(project);
        Check(report.TotalGroups == 8, "TotalGroups == 8, got " + report.TotalGroups);
        Check(report.PointToPointGroups == 2, "PointToPointGroups == 2");
        Check(report.StarGroups == 5, "StarGroups == 5");
        Check(report.UnpairedNames.Length == 1 && report.UnpairedNames[0] == "NET_SOLO", "UnpairedNames contains NET_SOLO");

        // Verify mutations:
        // NET_PAIR: 2 changes (both true->false)
        // 24V_MAIN: 1 change (pwr2 false->true)
        // S_24V: 1 change (saf3 false->true)
        // DUP_STAR: 1 change (dup3 true->false)
        // PREF_NET: 2 changes (pref2 true->false, pref3 false->true)
        // FALLBACK_PREF: 1 change (fbC false->true)
        // Total = 8
        Check(report.ModifiedCount == 8, "ModifiedCount == 8, got " + report.ModifiedCount);

        Check(!solo.IsStarSource, "solo untouched");
        Check(!pairA.IsStarSource && !pairB.IsStarSource, "NET_PAIR both false");
        Check(pwr2.IsStarSource && !pwr1.IsStarSource && !pwr3.IsStarSource, "24V_MAIN source on /12");
        Check(!(bool)pwr2.Properties.INTERRUPTIONPOINT_SHOWALLCROSSREFERENCES, "24V_MAIN star source disables show-all crossrefs");
        Check(!(bool)pwr2.Properties.INTERRUPTIONPOINT_SHOWALLCROSSREFERENCEDESTINATIONS, "24V_MAIN star source disables show-all destinations");
        Check(saf3.IsStarSource && !saf1.IsStarSource && !saf2.IsStarSource, "S_24V source on /600");
        Check(dup2.IsStarSource && !dup1.IsStarSource && !dup3.IsStarSource && !dup4.IsStarSource, "DUP_STAR source on /55");
        Check(pref3.IsStarSource && !pref1.IsStarSource && !pref2.IsStarSource, "PREF_NET source on /300");
        Check(fbC.IsStarSource && !fbA.IsStarSource && !fbB.IsStarSource, "FALLBACK_PREF source on /300 via page+loc+name fallback");

        // Verify summary details
        var pwrSummary = report.Groups.Single(g => g.Name == "24V_MAIN");
        Check(pwrSummary.TotalCount == 3 && pwrSummary.Mode == "star" && pwrSummary.StarSourcePage == "=P01+K1/12", "24V_MAIN summary");
        Check(pwrSummary.Pages.SequenceEqual(new[] { "=P01+K1/12", "=P01+K1/105", "=P01+K1/205" }), "24V_MAIN pages ordered by page counter");

        var pairSummary = report.Groups.Single(g => g.Name == "NET_PAIR");
        Check(pairSummary.Mode == "point-to-point" && pairSummary.StarSourcePage == null, "NET_PAIR summary");

        // Idempotent second pass -> ModifiedCount == 0
        var second = D.AutoBalanceInterruptionStars(project);
        Check(second.ModifiedCount == 0, "second pass ModifiedCount == 0");

        // ClearPreferredStarSources lets /12 win when existing star flags are cleared
        D.ClearPreferredStarSources(project);
        pref3.IsStarSource = false;
        var afterClear = D.AutoBalanceInterruptionStars(project);
        Check(pref1.IsStarSource && !pref2.IsStarSource && !pref3.IsStarSource, "after clear, power band /12 wins");
        Check(afterClear.ModifiedCount == 1, "after clear modified 1 point");

        Console.WriteLine("OK:autobalance_modes_and_priorities");
    }

    static void CaseAutoBalanceUnpairedThrowAndFilters()
    {
        var project = new Project();
        var p10 = project.AddPage("=P01+K1/10", "10");
        var p20 = project.AddPage("=P01+K1/20", "20");
        var reportPage = project.AddPage("=P01+K1/900", "900", true);
        var invalidPage = project.AddPage("=P01+K1/99", "99", false, false);

        // Unpaired nets
        p10.AddInterruption("ORPHAN_A", 10, 20, false);
        p20.AddInterruption("ORPHAN_B", 10, 20, false);

        // Pair that should NOT be mutated if ThrowOnUnpaired aborts before mutation
        var pair1 = p10.AddInterruption("CLEAN_PAIR", 20, 20, true);
        var pair2 = p20.AddInterruption("CLEAN_PAIR", 20, 20, true);

        // Ignored placements: whitespace name, invalid, unplaced, invalid page, report page
        p10.AddInterruption("   ", 30, 20, false);
        p10.AddInterruption("IGNORED_INVALID", 40, 20, false, false, true);
        p10.AddInterruption("IGNORED_UNPLACED", 50, 20, false, true, false);
        invalidPage.AddInterruption("IGNORED_BAD_PAGE", 60, 20, false);
        reportPage.AddInterruption("REPORT_NET", 70, 20, false);

        string errMsg = null;
        try
        {
            D.AutoBalanceInterruptionStars(project, new D.InterruptionBalanceOptions { ThrowOnUnpaired = true });
        }
        catch (InvalidOperationException ex)
        {
            errMsg = ex.Message;
        }
        Check(errMsg != null, "ThrowOnUnpaired threw InvalidOperationException");
        Check(errMsg.Contains("ORPHAN_A") && errMsg.Contains("=P01+K1/10"), "error lists ORPHAN_A and page");
        Check(errMsg.Contains("ORPHAN_B") && errMsg.Contains("=P01+K1/20"), "error lists ORPHAN_B and page");
        Check(!errMsg.Contains("REPORT_NET"), "report page excluded by default");
        Check(pair1.IsStarSource && pair2.IsStarSource, "failed ThrowOnUnpaired left placements unmutated");

        // With ExcludeReportPages = false, REPORT_NET is included as unpaired
        var includeReports = D.AutoBalanceInterruptionStars(project, new D.InterruptionBalanceOptions
        {
            ThrowOnUnpaired = false,
            ExcludeReportPages = false
        });
        Check(includeReports.UnpairedNames.SequenceEqual(new[] { "ORPHAN_A", "ORPHAN_B", "REPORT_NET" }),
            "ExcludeReportPages=false includes report page point");
        Check(!pair1.IsStarSource && !pair2.IsStarSource, "pair balanced when not throwing");

        // Argument / state validation
        ExpectThrows<ArgumentNullException>(() => D.AutoBalanceInterruptionStars(null), "null project");
        ExpectThrows<ArgumentException>(() => D.AutoBalanceInterruptionStars(new Project { IsValid = false }), "invalid project");
        ExpectThrows<InvalidOperationException>(() => D.AutoBalanceInterruptionStars(new Project { IsReadOnly = true }), "readonly project");
        ExpectThrows<ArgumentNullException>(() => D.MarkPreferredStarSource(null), "null point");
        ExpectThrows<ArgumentException>(() => D.MarkPreferredStarSource(new InterruptionPoint { IsValid = false }), "invalid point");

        Console.WriteLine("OK:autobalance_unpaired_throw_and_filters");
    }

    static void CaseParseResolvedPartsJson()
    {
        string baseDir = Path.Combine(Path.GetTempPath(), "eplan-parse-base");

        // 1) Exact resolve_parts.py output format (schemaVersion=1, items=[...])
        string resolvePartsJson = @"{
            ""schemaVersion"": 1,
            ""summary"": { ""total"": 4, ""localDb"": 1, ""dataportal"": 1, ""procedural2d"": 2 },
            ""items"": [
                {
                    ""query"": ""5SY4110-7"",
                    ""source"": ""local_db"",
                    ""identitySource"": ""local_db"",
                    ""partNumber"": ""SIE.5SY4110-7"",
                    ""orderNumber"": ""5SY4110-7"",
                    ""variant"": ""1"",
                    ""dimensionsMm"": { ""width"": 18.0, ""height"": 90.0, ""depth"": 70.0 },
                    ""macroPath"": ""$(MD_MACROS)/SIE/5SY4110.ema"",
                    ""description"": ""MCB 1P C10""
                },
                {
                    ""query"": ""6ES7515-2AN03-0AB0"",
                    ""source"": ""dataportal"",
                    ""identitySource"": ""dataportal"",
                    ""partNumber"": ""SIE.6ES7515-2AN03-0AB0"",
                    ""orderNumber"": ""6ES7515-2AN03-0AB0"",
                    ""variant"": null,
                    ""dimensionsMm"": { ""width"": 70.0, ""height"": 147.0, ""depth"": 129.0 },
                    ""macroPath"": ""macros_2d/official-cpu.ema"",
                    ""portal"": { ""typeNumber"": ""CPU 1515-2 PN"", ""status"": ""matched"" }
                },
                {
                    ""query"": ""CUSTOM-UNKNOWN-XYZ"",
                    ""source"": ""procedural_2d"",
                    ""identitySource"": ""unresolved"",
                    ""partNumber"": null,
                    ""orderNumber"": null,
                    ""dimensionsMm"": { ""width"": 45.0, ""height"": 90.0, ""depth"": 65.0 },
                    ""macroPath"": ""macros_2d/procedural-xyz.ema""
                },
                {
                    ""query"": ""NDR-240-24"",
                    ""source"": ""procedural_2d"",
                    ""identitySource"": ""verified_catalog"",
                    ""partNumber"": ""MW.NDR-240-24"",
                    ""orderNumber"": ""NDR-240-24"",
                    ""dimensionsMm"": { ""width"": 63.0, ""height"": 125.2, ""depth"": 113.5 },
                    ""macroPath"": ""macros_2d/procedural-ndr.ema""
                }
            ]
        }";

        var recs = D.ParseResolvedPartsJson(resolvePartsJson, baseDir);
        Check(recs.Length == 3, "unresolved item skipped, expected 3 records, got " + recs.Length);
        Check(recs[0].PartNumber == "SIE.5SY4110-7" && recs[0].Variant == "1" && recs[0].Source == "local_db" &&
              recs[0].WidthMm == 18.0 && recs[0].MacroPath == "$(MD_MACROS)/SIE/5SY4110.ema" &&
              recs[0].Description == "MCB 1P C10", "record 0 fields");
        Check(recs[1].PartNumber == "SIE.6ES7515-2AN03-0AB0" && recs[1].Variant == "1" &&
              recs[1].TypeNumber == "CPU 1515-2 PN" && recs[1].Source == "dataportal" &&
              recs[1].MacroPath == Path.GetFullPath(Path.Combine(baseDir, "macros_2d/official-cpu.ema")),
              "record 1 fields + portal typeNumber + baseDir relative resolution");
        Check(recs[2].PartNumber == "MW.NDR-240-24" && recs[2].Source == "procedural_2d" &&
              Math.Abs(recs[2].HeightMm - 125.2) < 0.001, "record 2 fields");

        // 2) Alternative shapes: results / parts / bare array + alias keys + failed skipping
        string resultsShape = @"{
            ""results"": [
                {
                    ""matchedPartNumber"": ""PHX.3044102"",
                    ""orderNr"": ""3044102"",
                    ""typeNr"": ""UT 4"",
                    ""variantNr"": ""2"",
                    ""widthMm"": 6.2,
                    ""heightMm"": 47.7,
                    ""depthMm"": 46.9,
                    ""selectedMacro"": ""ut4.ema"",
                    ""groupSymbolMacro"": ""ut4-panel.ema"",
                    ""tier"": ""local_db""
                },
                {
                    ""partNr"": ""SKIP.FAILED"",
                    ""status"": ""failed""
                },
                {
                    ""partNr"": ""SKIP.UNRESOLVED"",
                    ""resolved"": false
                },
                {
                    ""query"": ""SCH.LC1D09BD"",
                    ""resolutionSource"": ""dataportal"",
                    ""macro2dPath"": ""lc1d.ema""
                }
            ]
        }";
        var altRecs = D.ParseResolvedPartsJson(resultsShape);
        Check(altRecs.Length == 2, "results shape skips failed/unresolved, got " + altRecs.Length);
        Check(altRecs[0].PartNumber == "PHX.3044102" && altRecs[0].Variant == "2" &&
              altRecs[0].OrderNumber == "3044102" && altRecs[0].TypeNumber == "UT 4" &&
              Math.Abs(altRecs[0].WidthMm - 6.2) < 0.001 &&
              altRecs[0].MacroPath == "ut4.ema" && altRecs[0].GroupSymbolMacroPath == "ut4-panel.ema" &&
              altRecs[0].Source == "local_db", "alias fields parsed");
        Check(altRecs[1].PartNumber == "SCH.LC1D09BD" && altRecs[1].Source == "dataportal" &&
              altRecs[1].MacroPath == "lc1d.ema", "query fallback + macro2dPath");

        var partsShape = D.ParseResolvedPartsJson(@"{ ""parts"": [ { ""partNr"": ""ABB.S201-C16"", ""widthMm"": 17.5 } ] }");
        Check(partsShape.Length == 1 && partsShape[0].PartNumber == "ABB.S201-C16", "parts array shape");

        var bareArray = D.ParseResolvedPartsJson(@"[ { ""partNumber"": ""OMR.MY2N-GS"" } ]");
        Check(bareArray.Length == 1 && bareArray[0].PartNumber == "OMR.MY2N-GS" && bareArray[0].Variant == "1", "bare array shape");

        // Error cases
        ExpectThrows<ArgumentException>(() => D.ParseResolvedPartsJson("   "), "whitespace json");
        ExpectThrows<InvalidDataException>(() => D.ParseResolvedPartsJson("{not valid json"), "malformed json");
        ExpectThrows<InvalidDataException>(() => D.ParseResolvedPartsJson(@"{ ""other"": [] }"), "missing array property");

        Console.WriteLine("OK:parse_resolved_parts_json");
    }

    static void CaseHydrateEndToEnd(string workDir)
    {
        string macrosDir = Path.Combine(workDir, "macros_2d");
        string fallbackDir = Path.Combine(workDir, "fallback_macros");
        Directory.CreateDirectory(macrosDir);
        Directory.CreateDirectory(fallbackDir);

        string emaA = Path.Combine(macrosDir, "part-a.ema");
        string emaB = Path.Combine(macrosDir, "part-b.ema");
        string emaExisting = Path.Combine(macrosDir, "existing-valid.ema");
        string emaPanelOnly = Path.Combine(macrosDir, "panel-only.ema");
        string emaFallback = Path.Combine(fallbackDir, "FALLBACK.PART.ema");
        string emaRelocated = Path.Combine(fallbackDir, "relocated.ema");
        File.WriteAllText(emaA, "<EplanPxfRoot Type=\"WindowMacro\"/>");
        File.WriteAllText(emaB, "<EplanPxfRoot Type=\"WindowMacro\"/>");
        File.WriteAllText(emaExisting, "<EplanPxfRoot Type=\"WindowMacro\"/>");
        File.WriteAllText(emaPanelOnly, "<EplanPxfRoot Type=\"WindowMacro\"/>");
        File.WriteAllText(emaFallback, "<EplanPxfRoot Type=\"WindowMacro\"/>");
        File.WriteAllText(emaRelocated, "<EplanPxfRoot Type=\"WindowMacro\"/>");

        string jsonPath = Path.Combine(workDir, "resolved-parts.json");
        File.WriteAllText(jsonPath, @"{
            ""schemaVersion"": 1,
            ""items"": [
                {
                    ""partNumber"": ""BRAND.PART-A"",
                    ""orderNumber"": ""PART-A"",
                    ""typeNumber"": ""TYPE-A"",
                    ""description"": ""Breaker A"",
                    ""source"": ""local_db"",
                    ""dimensionsMm"": { ""width"": 18, ""height"": 90, ""depth"": 70 },
                    ""macroPath"": ""macros_2d/part-a.ema""
                },
                {
                    ""partNumber"": ""BRAND.PART-B"",
                    ""orderNumber"": ""PART-B"",
                    ""source"": ""dataportal"",
                    ""dimensionsMm"": { ""width"": 45, ""height"": 100, ""depth"": 85 },
                    ""macroPath"": ""macros_2d/part-b.ema""
                },
                {
                    ""partNumber"": ""BRAND.PART-A"",
                    ""orderNumber"": ""PART-A"",
                    ""source"": ""local_db"",
                    ""dimensionsMm"": { ""width"": 18, ""height"": 90, ""depth"": 70 },
                    ""macroPath"": ""macros_2d/part-a.ema""
                },
                {
                    ""partNumber"": ""BRAND.MISSING-MACRO"",
                    ""orderNumber"": ""MISSING-M"",
                    ""source"": ""procedural_2d"",
                    ""dimensionsMm"": { ""width"": 50, ""height"": 120, ""depth"": 90 },
                    ""macroPath"": ""macros_2d/does-not-exist.ema""
                },
                {
                    ""query"": ""UNRESOLVED-ONLY"",
                    ""identitySource"": ""unresolved"",
                    ""partNumber"": null,
                    ""source"": ""procedural_2d""
                }
            ]
        }");

        var project = new Project();
        // Pre-seed BRAND.PART-B with existing Width=42 (should be kept when OverwriteExistingDimensions=false)
        // AND existing valid ARTICLE_MACRO (should be preserved while empty ARTICLE_GROUPSYMBOLMACRO gets emaB!)
        var preB = new Article { PartNr = "BRAND.PART-B", VariantNr = "1" };
        preB.Properties.ARTICLE_WIDTH = 42.0;
        preB.Properties.ARTICLE_MACRO = emaExisting;
        project.ArticlesList.Add(preB);

        var report = D.HydrateFromResolvedParts(project, jsonPath);
        Check(report.TotalRecords == 4, "TotalRecords == 4 (duplicate included, unresolved excluded), got " + report.TotalRecords);
        Check(report.CreatedCount == 2, "CreatedCount == 2 (PART-A + MISSING-MACRO), got " + report.CreatedCount);
        Check(report.UpdatedCount == 1, "UpdatedCount == 1 (PART-B), got " + report.UpdatedCount);
        Check(report.HydratedCount == 3, "HydratedCount == 3, got " + report.HydratedCount);
        Check(report.MacrosBound == 2, "MacrosBound == 2 (PART-A + PART-B group macro), got " + report.MacrosBound);
        Check(report.SkippedMissingMacros.Length == 1 && report.SkippedMissingMacros[0].Contains("BRAND.MISSING-MACRO"),
            "SkippedMissingMacros flags missing macro");
        Check(report.PartNumbers.SequenceEqual(new[] { "BRAND.PART-A", "BRAND.PART-B", "BRAND.MISSING-MACRO" }),
            "PartNumbers deduplicated in order");
        Check(report.BySource["local_db"] == 2 && report.BySource["dataportal"] == 1 && report.BySource["procedural_2d"] == 1,
            "BySource counts");

        // Verify PART-A properties
        var artA = project.ArticlesList.Single(a => a.PartNr == "BRAND.PART-A");
        Check(Math.Abs((double)artA.Properties.ARTICLE_WIDTH - 18.0) < 0.001, "PART-A width");
        Check(Math.Abs((double)artA.Properties.ARTICLE_HEIGHT - 90.0) < 0.001, "PART-A height");
        Check(Math.Abs((double)artA.Properties.ARTICLE_DEPTH - 70.0) < 0.001, "PART-A depth");
        Check((string)artA.Properties.ARTICLE_ORDERNR == "PART-A", "PART-A orderNr");
        Check((string)artA.Properties.ARTICLE_TYPENR == "TYPE-A", "PART-A typeNr");
        Check((string)artA.Properties.ARTICLE_DESCR1 == "Breaker A", "PART-A descr1");
        Check(String.Equals((string)artA.Properties.ARTICLE_MACRO, Path.GetFullPath(emaA), StringComparison.OrdinalIgnoreCase), "PART-A macro");
        Check(String.Equals((string)artA.Properties.ARTICLE_GROUPSYMBOLMACRO, Path.GetFullPath(emaA), StringComparison.OrdinalIgnoreCase), "PART-A group macro");

        // Verify PART-B preserved width=42 and preserved existing valid ARTICLE_MACRO while filling Height/Depth/Order/Type/GroupMacro
        Check(Math.Abs((double)preB.Properties.ARTICLE_WIDTH - 42.0) < 0.001, "PART-B kept existing width 42");
        Check(Math.Abs((double)preB.Properties.ARTICLE_HEIGHT - 100.0) < 0.001, "PART-B filled height 100");
        Check(Math.Abs((double)preB.Properties.ARTICLE_DEPTH - 85.0) < 0.001, "PART-B filled depth 85");
        Check((string)preB.Properties.ARTICLE_ORDERNR == "PART-B", "PART-B filled orderNr");
        Check((string)preB.Properties.ARTICLE_TYPENR == "PART-B", "PART-B typeNr fell back to orderNr");
        Check(String.Equals((string)preB.Properties.ARTICLE_MACRO, emaExisting, StringComparison.OrdinalIgnoreCase),
            "PART-B preserved existing valid ARTICLE_MACRO");
        Check(String.Equals((string)preB.Properties.ARTICLE_GROUPSYMBOLMACRO, Path.GetFullPath(emaB), StringComparison.OrdinalIgnoreCase),
            "PART-B filled empty ARTICLE_GROUPSYMBOLMACRO");

        // Verify PART-MISSING did not write broken macro path
        var artMiss = project.ArticlesList.Single(a => a.PartNr == "BRAND.MISSING-MACRO");
        Check(artMiss.Properties.ARTICLE_MACRO.IsEmpty && artMiss.Properties.ARTICLE_GROUPSYMBOLMACRO.IsEmpty,
            "missing macro not written");

        // Idempotent second run -> zero changes
        var second = D.HydrateFromResolvedParts(project, jsonPath);
        Check(second.CreatedCount == 0 && second.UpdatedCount == 0 && second.HydratedCount == 0 && second.MacrosBound == 0,
            "idempotent second run changes nothing");

        // OverwriteExistingDimensions = true updates PART-B width from 42 -> 45
        var overwrite = D.HydrateFromResolvedParts(project, jsonPath, new D.HydrateOptions
        {
            OverwriteExistingDimensions = true,
            BindMacros = false
        });
        Check(overwrite.UpdatedCount == 1 && overwrite.HydratedCount == 1 && overwrite.MacrosBound == 0 &&
              overwrite.SkippedMissingMacros.Length == 0, "OverwriteExistingDimensions + BindMacros=false");
        Check(Math.Abs((double)preB.Properties.ARTICLE_WIDTH - 45.0) < 0.001, "PART-B width updated to 45");

        // Test broken existing macro repair, $(MD_MACROS) preservation, GroupSymbolMacroPath isolation, MacroDirectory fallback
        var brokenArt = new Article { PartNr = "REPAIR.PART", VariantNr = "1" };
        brokenArt.Properties.ARTICLE_MACRO = Path.Combine(workDir, "gone.ema");
        project.ArticlesList.Add(brokenArt);

        var varArt = new Article { PartNr = "VAR.PART", VariantNr = "1" };
        varArt.Properties.ARTICLE_MACRO = "$(MD_MACROS)/kept.ema";
        varArt.Properties.ARTICLE_GROUPSYMBOLMACRO = "$(MD_MACROS)/kept-group.ema";
        project.ArticlesList.Add(varArt);

        var extraReport = D.HydrateFromRecords(project, new[]
        {
            new D.ResolvedPartRecord { PartNumber = "REPAIR.PART", MacroPath = emaA, Source = "local_db" },
            new D.ResolvedPartRecord { PartNumber = "VAR.PART", MacroPath = emaA, Source = "local_db" },
            new D.ResolvedPartRecord { PartNumber = "PANEL.ONLY", GroupSymbolMacroPath = emaPanelOnly, Source = "procedural_2d" },
            new D.ResolvedPartRecord { PartNumber = "FALLBACK.PART", Source = "local_db" },
            new D.ResolvedPartRecord { PartNumber = "RELOCATED.PART", MacroPath = Path.Combine(workDir, "old-dir", "relocated.ema"), Source = "local_db" },
            new D.ResolvedPartRecord { PartNumber = "SPLIT.MISS", MacroPath = emaA, GroupSymbolMacroPath = Path.Combine(workDir, "missing-group.ema"), Source = "local_db" }
        }, new D.HydrateOptions { MacroDirectory = fallbackDir });

        Check(String.Equals((string)brokenArt.Properties.ARTICLE_MACRO, Path.GetFullPath(emaA), StringComparison.OrdinalIgnoreCase),
            "broken macro path repaired");
        Check((string)varArt.Properties.ARTICLE_MACRO == "$(MD_MACROS)/kept.ema" &&
              (string)varArt.Properties.ARTICLE_GROUPSYMBOLMACRO == "$(MD_MACROS)/kept-group.ema",
            "unexpanded $(MD_MACROS) binding preserved");

        var panelOnlyArt = project.ArticlesList.Single(a => a.PartNr == "PANEL.ONLY");
        Check(panelOnlyArt.Properties.ARTICLE_MACRO.IsEmpty &&
              String.Equals((string)panelOnlyArt.Properties.ARTICLE_GROUPSYMBOLMACRO, Path.GetFullPath(emaPanelOnly), StringComparison.OrdinalIgnoreCase),
            "GroupSymbolMacroPath-only binds only ARTICLE_GROUPSYMBOLMACRO");

        var fbArt = project.ArticlesList.Single(a => a.PartNr == "FALLBACK.PART");
        Check(String.Equals((string)fbArt.Properties.ARTICLE_MACRO, Path.GetFullPath(emaFallback), StringComparison.OrdinalIgnoreCase),
            "MacroDirectory filename fallback found FALLBACK.PART.ema");

        var relocArt = project.ArticlesList.Single(a => a.PartNr == "RELOCATED.PART");
        Check(String.Equals((string)relocArt.Properties.ARTICLE_MACRO, Path.GetFullPath(emaRelocated), StringComparison.OrdinalIgnoreCase),
            "MacroDirectory fallback resolved relocated filename");

        var splitArt = project.ArticlesList.Single(a => a.PartNr == "SPLIT.MISS");
        Check(String.Equals((string)splitArt.Properties.ARTICLE_MACRO, Path.GetFullPath(emaA), StringComparison.OrdinalIgnoreCase) &&
              splitArt.Properties.ARTICLE_GROUPSYMBOLMACRO.IsEmpty &&
              extraReport.SkippedMissingMacros.Any(s => s.Contains("SPLIT.MISS")),
            "missing explicit GroupSymbolMacroPath skipped without misbinding MacroPath");

        // Error checks
        ExpectThrows<ArgumentNullException>(() => D.HydrateFromRecords(null, new D.ResolvedPartRecord[0]), "null project");
        ExpectThrows<ArgumentException>(() => D.HydrateFromRecords(new Project { IsValid = false }, new D.ResolvedPartRecord[0]), "invalid project");
        ExpectThrows<InvalidOperationException>(() => D.HydrateFromRecords(new Project { IsReadOnly = true }, new D.ResolvedPartRecord[0]), "readonly project");
        ExpectThrows<ArgumentNullException>(() => D.HydrateFromRecords(project, null), "null records");
        ExpectThrows<FileNotFoundException>(() => D.HydrateFromResolvedParts(project, Path.Combine(workDir, "no-such-file.json")), "missing json file");

        // Hard gate: needs_user_decision / requiresUserDecision=true refuses by default without mutating project articles.
        var defaultOpts = new D.HydrateOptions();
        Check(defaultOpts.ThrowOnNeedsUserDecision, "HydrateOptions.ThrowOnNeedsUserDecision must default to true");

        string pendingJsonPath = Path.Combine(workDir, "pending-decision.json");
        File.WriteAllText(pendingJsonPath, @"{
            ""schemaVersion"": 1,
            ""items"": [
                {
                    ""partNumber"": ""BRAND.OK-PART"",
                    ""source"": ""local_db"",
                    ""dimensionsMm"": { ""width"": 18, ""height"": 90, ""depth"": 70 },
                    ""macroPath"": ""macros_2d/part-a.ema""
                },
                {
                    ""query"": ""CUSTOM-SENSOR-X1"",
                    ""source"": ""needs_user_decision"",
                    ""identitySource"": ""unresolved"",
                    ""partNumber"": null,
                    ""requiresUserDecision"": true,
                    ""macroPath"": null
                },
                {
                    ""query"": ""SPECIAL-DRV-99"",
                    ""source"": ""verified_catalog"",
                    ""partNumber"": ""VND.SPECIAL-DRV-99"",
                    ""requiresUserDecision"": true,
                    ""macroPath"": null
                }
            ]
        }");

        var gateProject = new Project();
        string gateErr = null;
        try
        {
            D.HydrateFromResolvedParts(gateProject, pendingJsonPath);
        }
        catch (InvalidOperationException ex)
        {
            gateErr = ex.Message;
        }
        Check(gateErr != null, "Default HydrateFromResolvedParts must throw on needs_user_decision");
        Check(gateErr.Contains("MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED"), "Gate error code missing");
        Check(gateErr.Contains("CUSTOM-SENSOR-X1") && gateErr.Contains("VND.SPECIAL-DRV-99"),
            "Gate error must list all pending user-decision parts");
        Check(gateProject.ArticlesList.Count == 0, "Refused hydration must not mutate project articles");

        // When ThrowOnNeedsUserDecision = false, valid items hydrate and pending items are reported cleanly.
        var softReport = D.HydrateFromResolvedParts(gateProject, pendingJsonPath, new D.HydrateOptions
        {
            ThrowOnNeedsUserDecision = false
        });
        Check(softReport.NeedsUserDecisionCount == 2, "Expected NeedsUserDecisionCount == 2, got " + softReport.NeedsUserDecisionCount);
        Check(softReport.NeedsUserDecisionParts.SequenceEqual(new[] { "CUSTOM-SENSOR-X1", "VND.SPECIAL-DRV-99" }),
            "NeedsUserDecisionParts must list both pending parts");
        Check(softReport.CreatedCount == 1 && softReport.HydratedCount == 1,
            "Only the valid part should hydrate when ThrowOnNeedsUserDecision=false");
        Check(gateProject.ArticlesList.Count == 1 && gateProject.ArticlesList[0].PartNr == "BRAND.OK-PART",
            "Pending user-decision parts must not create bogus project articles");

        // Task 1A: Independent RT=1 ARTICLE_MACRO + RT=6 ARTICLE_GROUPSYMBOLMACRO binding:
        // 1) ParseResolvedPartsJson reads schematicMacroPath separately from groupSymbolMacroPath/panelMacroPath/macroPath.
        // 2) Even when groupSymbolMacroPath/panelMacroPath is set, MacroDirectory is still probed for an RT=1 schematic .ema,
        //    and ARTICLE_MACRO + ARTICLE_GROUPSYMBOLMACRO are bound independently!
        string rt1MacroDir = Path.Combine(workDir, "switch_rt1_macros");
        Directory.CreateDirectory(rt1MacroDir);
        string rt1SwitchXml = "<EplanPxfRoot Type=\"WindowMacro\"><MacroVariant MacroFuncType=\"1\" VariantId=\"0\"><O4><O89 A1651=\"0/0\" A1652=\"40/60\"/><O31 A531=\"2/5\" A532=\"38/5\"/></O4></MacroVariant></EplanPxfRoot>";
        string rt6SwitchXml = "<EplanPxfRoot Type=\"WindowMacro\"><MacroVariant MacroFuncType=\"6\" VariantId=\"0\"><O4><O89 A1651=\"0/0\" A1652=\"45/100\"/><O31 A531=\"2/5\" A532=\"43/5\"/></O4></MacroVariant></EplanPxfRoot>";
        string swRt1Path = Path.Combine(rt1MacroDir, "SW-105.ema");
        string swRt6Path = Path.Combine(macrosDir, "sw-105-panel.ema");
        File.WriteAllText(swRt1Path, rt1SwitchXml);
        File.WriteAllText(swRt6Path, rt6SwitchXml);

        string dualMacroJson = @"{
            ""schemaVersion"": 1,
            ""items"": [
                {
                    ""partNumber"": ""VND.SW-105"",
                    ""orderNumber"": ""SW-105"",
                    ""source"": ""local_db"",
                    ""panelMacroPath"": ""macros_2d/sw-105-panel.ema""
                },
                {
                    ""partNumber"": ""VND.SW-106"",
                    ""orderNumber"": ""SW-106"",
                    ""source"": ""local_db"",
                    ""schematicMacroPath"": ""switch_rt1_macros/SW-105.ema"",
                    ""macroPath"": ""macros_2d/sw-105-panel.ema""
                }
            ]
        }";
        var dualRecs = D.ParseResolvedPartsJson(dualMacroJson, workDir);
        Check(dualRecs.Length == 2, "Expected 2 dual-macro records");
        Check(dualRecs[0].MacroPath == null &&
              String.Equals(dualRecs[0].GroupSymbolMacroPath, Path.GetFullPath(swRt6Path), StringComparison.OrdinalIgnoreCase),
            "Record 0 has only panelMacroPath before MacroDirectory probe");
        Check(String.Equals(dualRecs[1].MacroPath, Path.GetFullPath(swRt1Path), StringComparison.OrdinalIgnoreCase) &&
              String.Equals(dualRecs[1].GroupSymbolMacroPath, Path.GetFullPath(swRt6Path), StringComparison.OrdinalIgnoreCase),
            "Record 1 parses schematicMacroPath -> MacroPath and macroPath -> GroupSymbolMacroPath");

        var dualProj = new Project();
        var dualRep = D.HydrateFromRecords(dualProj, dualRecs, new D.HydrateOptions
        {
            BaseDirectory = workDir,
            MacroDirectory = rt1MacroDir
        });
        var artSw105 = dualProj.ArticlesList.Single(a => a.PartNr == "VND.SW-105");
        Check(String.Equals((string)artSw105.Properties.ARTICLE_MACRO, Path.GetFullPath(swRt1Path), StringComparison.OrdinalIgnoreCase),
            "SW-105 must probe MacroDirectory for RT=1 ARTICLE_MACRO even when panelMacroPath is set");
        Check(String.Equals((string)artSw105.Properties.ARTICLE_GROUPSYMBOLMACRO, Path.GetFullPath(swRt6Path), StringComparison.OrdinalIgnoreCase),
            "SW-105 must bind RT=6 ARTICLE_GROUPSYMBOLMACRO independently");

        var artSw106 = dualProj.ArticlesList.Single(a => a.PartNr == "VND.SW-106");
        Check(String.Equals((string)artSw106.Properties.ARTICLE_MACRO, Path.GetFullPath(swRt1Path), StringComparison.OrdinalIgnoreCase),
            "SW-106 binds explicit schematicMacroPath to ARTICLE_MACRO");
        Check(String.Equals((string)artSw106.Properties.ARTICLE_GROUPSYMBOLMACRO, Path.GetFullPath(swRt6Path), StringComparison.OrdinalIgnoreCase),
            "SW-106 binds RT=6 macroPath to ARTICLE_GROUPSYMBOLMACRO");

        Console.WriteLine("OK:hydrate_end_to_end");
    }

    static void CaseHydrateRealResolvePartsOutput(string defaultJsonPath, string approvedJsonPath)
    {
        // 1) Default resolve_parts.py (--no-online, without --user-approved-procedural) emits needs_user_decision
        //    whenever official macros are missing; HydrateFromResolvedParts must refuse by default and report cleanly when disabled.
        var defaultProject = new Project();
        var defaultRecs = D.ParseResolvedPartsJson(File.ReadAllText(defaultJsonPath), Path.GetDirectoryName(defaultJsonPath));
        bool anyPending = defaultRecs.Any(r => r.RequiresUserDecision ||
            String.Equals(r.Source, "needs_user_decision", StringComparison.OrdinalIgnoreCase));
        if (anyPending)
        {
            string msg = null;
            try { D.HydrateFromResolvedParts(defaultProject, defaultJsonPath); }
            catch (InvalidOperationException ex) { msg = ex.Message; }
            Check(msg != null && msg.Contains("MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED"),
                "Real resolve_parts.py needs_user_decision output must trigger default hard refusal gate");
            var soft = D.HydrateFromResolvedParts(defaultProject, defaultJsonPath, new D.HydrateOptions
            {
                ThrowOnNeedsUserDecision = false
            });
            Check(soft.NeedsUserDecisionCount >= 1 && soft.NeedsUserDecisionParts.Count >= 1,
                "Non-throwing hydration must populate NeedsUserDecisionCount and NeedsUserDecisionParts");
        }

        // 2) Explicitly user-approved procedural output (--user-approved-procedural) hydrates cleanly with 0 pending decisions.
        var project = new Project();
        var report = D.HydrateFromResolvedParts(project, approvedJsonPath);
        Check(report.NeedsUserDecisionCount == 0 && report.NeedsUserDecisionParts.Count == 0,
            "Approved procedural output should have 0 pending user decisions");
        Check(report.TotalRecords >= 2, "expected at least 2 resolved records from real resolve_parts.py, got " + report.TotalRecords);
        Check(report.CreatedCount == report.TotalRecords, "all distinct resolved records created");
        Check(report.MacrosBound == report.TotalRecords, "all generated 2D macros bound on disk");
        Check(report.SkippedMissingMacros.Length == 0, "zero missing macros");
        foreach (var art in project.ArticlesList)
        {
            Check((double)art.Properties.ARTICLE_WIDTH > 0, "positive width for " + art.PartNr);
            Check((double)art.Properties.ARTICLE_HEIGHT > 0, "positive height for " + art.PartNr);
            Check((double)art.Properties.ARTICLE_DEPTH > 0, "positive depth for " + art.PartNr);
            Check(!String.IsNullOrWhiteSpace((string)art.Properties.ARTICLE_MACRO) &&
                  File.Exists((string)art.Properties.ARTICLE_MACRO), "bound ARTICLE_MACRO exists for " + art.PartNr);
            Check(!String.IsNullOrWhiteSpace((string)art.Properties.ARTICLE_GROUPSYMBOLMACRO) &&
                  File.Exists((string)art.Properties.ARTICLE_GROUPSYMBOLMACRO), "bound ARTICLE_GROUPSYMBOLMACRO exists for " + art.PartNr);
        }
        Console.WriteLine("OK:hydrate_real_resolve_parts");
    }

    public static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Supply test case name.");
            return 2;
        }
        switch (args[0])
        {
            case "plan_star_selection": CasePlanStarSelection(); return 0;
            case "autobalance_modes_and_priorities": CaseAutoBalanceModesAndPriorities(); return 0;
            case "autobalance_unpaired_throw_and_filters": CaseAutoBalanceUnpairedThrowAndFilters(); return 0;
            case "parse_resolved_parts_json": CaseParseResolvedPartsJson(); return 0;
            case "hydrate_end_to_end": CaseHydrateEndToEnd(args[1]); return 0;
            case "hydrate_real_resolve_parts": CaseHydrateRealResolvePartsOutput(args[1], args[2]); return 0;
            default:
                Console.Error.WriteLine("Unknown test case: " + args[0]);
                return 2;
        }
    }
}
"""


class AutoBalanceHydrateHygieneTests(unittest.TestCase):
    def test_csharp5_and_privacy_hygiene(self):
        code = SOURCE.read_text(encoding="utf-8")
        # Zero hardcoded drive-letter paths or UUIDs.
        self.assertNotRegex(code, r"(?i)(?<![a-z])[a-z]:[\\/]")
        self.assertNotRegex(code, r"(?i)\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\b")
        # Zero C# 6+ syntax constructs (match opening $" interpolation, not regex end-of-line $").
        self.assertNotRegex(code, r'(?:^|[\s(,=:+])\$@?"')
        self.assertNotRegex(code, r'\?\.')
        self.assertNotRegex(code, r'\?\?=')
        self.assertNotRegex(code, r'\bnameof\s*\(')
        self.assertNotRegex(code, r'\bout\s+var\b')
        # Zero bare catch (Exception).
        self.assertNotRegex(code, r'\bcatch\s*\(\s*Exception\b')

    def test_private_helpers_isolated_in_core_class(self):
        code = SOURCE.read_text(encoding="utf-8")
        core_marker = "private static class AutoBalanceAndHydrateCore"
        self.assertIn(core_marker, code)
        before_core = code[:code.index(core_marker)]
        self.assertNotRegex(before_core, r'^\s+private\s+static\s+(?!class\s+AutoBalanceAndHydrateCore\b)', re.M)


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class AutoBalanceAndHydrateRuntimeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.workdir = Path(tmp.name)
        harness = cls.workdir / "AutoBalanceHydrateSmoke.cs"
        harness.write_text(STUBS_AND_HARNESS, encoding="utf-8")
        cls.exe = cls.workdir / "AutoBalanceHydrateSmoke.exe"
        cmd = [
            str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001",
            "/target:exe", f"/out:{cls.exe}",
            "/reference:System.Web.Extensions.dll",
            str(SOURCE), str(harness),
        ]
        res = subprocess.run(cmd, capture_output=True, text=True, errors="replace", timeout=60)
        if res.returncode != 0:
            raise AssertionError("Failed to compile offline runtime test harness:\n" + res.stdout + res.stderr)

    def run_case(self, name, *extra_args):
        res = subprocess.run([str(self.exe), name, *extra_args], capture_output=True, text=True, errors="replace", timeout=30)
        self.assertEqual(res.returncode, 0, f"Case '{name}' failed:\n{res.stdout}\n{res.stderr}")
        self.assertIn(f"OK:{name}", res.stdout)

    def test_plan_interruption_star_selection_priorities(self):
        self.run_case("plan_star_selection")

    def test_autobalance_modes_priorities_and_idempotency(self):
        self.run_case("autobalance_modes_and_priorities")

    def test_autobalance_unpaired_throw_and_filters(self):
        self.run_case("autobalance_unpaired_throw_and_filters")

    def test_parse_resolved_parts_json_shapes_and_aliases(self):
        self.run_case("parse_resolved_parts_json")

    def test_hydrate_from_resolved_parts_and_records(self):
        with tempfile.TemporaryDirectory() as tmp:
            self.run_case("hydrate_end_to_end", tmp)

    def test_hydrate_interoperates_with_real_resolve_parts_py_output(self):
        with tempfile.TemporaryDirectory() as tmp:
            default_json = Path(tmp) / "resolved-parts-default.json"
            approved_json = Path(tmp) / "resolved-parts-approved.json"
            proc_default = subprocess.run(
                [sys.executable, "-B", "-X", "utf8", str(RESOLVE_PARTS),
                 "--query", "LC1D09BD", "NDR-240-24", "NONEXISTENT-MODEL-9999",
                 "--no-online", "--output", str(default_json)],
                cwd=str(REPO), capture_output=True, text=True, errors="replace", timeout=60,
            )
            self.assertIn(proc_default.returncode, (0, 3), f"resolve_parts.py default failed:\n{proc_default.stdout}\n{proc_default.stderr}")
            self.assertTrue(default_json.is_file())
            proc_approved = subprocess.run(
                [sys.executable, "-B", "-X", "utf8", str(RESOLVE_PARTS),
                 "--query", "LC1D09BD", "NDR-240-24", "NONEXISTENT-MODEL-9999",
                 "--no-online", "--user-approved-procedural", "--output", str(approved_json)],
                cwd=str(REPO), capture_output=True, text=True, errors="replace", timeout=60,
            )
            self.assertEqual(proc_approved.returncode, 0, f"resolve_parts.py approved failed:\n{proc_approved.stdout}\n{proc_approved.stderr}")
            self.assertTrue(approved_json.is_file())
            self.run_case("hydrate_real_resolve_parts", str(default_json), str(approved_json))


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and .NET Framework C# compiler")
class ApiKitAutoBalanceHydrateBuildTests(unittest.TestCase):
    def test_compile_kit_and_contract_against_eplan_2025_and_2027(self):
        hints = preflight_env.registry_paths()
        roots = preflight_env.installation_roots(hints)
        for year in ("2025", "2027"):
            with self.subTest(year=year):
                candidates = preflight_env.find_platforms(year, hints, roots)
                if not candidates:
                    self.skipTest(f"No local EPLAN {year} platform assemblies")
                version, platform_bin = candidates[0]
                with tempfile.TemporaryDirectory() as tmp:
                    out_dir = Path(tmp)
                    build = subprocess.run(
                        [POWERSHELL, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                         "-File", str(KIT / "build.ps1"),
                         "-PlatformBin", str(platform_bin), "-OutputDir", str(out_dir)],
                        capture_output=True, text=True, errors="replace", timeout=120,
                    )
                    log = build.stdout + build.stderr
                    self.assertEqual(build.returncode, 0, f"{version}: {log}")
                    self.assertNotRegex(log, r"\bCS\d{4,}\s*:", f"{version} warnings/errors: {log}")

                    # Verify zero warnings across the entire API kit with strict /warnaserror+.
                    fw_dir = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319"
                    sources = sorted(p for p in KIT.glob("*.cs") if p.name != "EplanApiLauncher.cs")
                    fw_refs = [f"/reference:{fw_dir / (n + '.dll')}"
                               for n in ("mscorlib", "System", "System.Core", "System.Web.Extensions", "System.Xml")]
                    ep_refs = [f"/reference:{platform_bin / ('Eplan.EplApi.' + n + '.dll')}"
                               for n in ("Baseu", "DataModelu", "Systemu", "HEServicesu", "MasterDatau", "AFu")]
                    strict = subprocess.run(
                        [str(CSC), "/nologo", "/noconfig", "/platform:x64", "/codepage:65001", "/optimize+",
                         "/debug-", "/langversion:5", "/warnaserror+", "/nostdlib+", "/target:library",
                         f"/out:{out_dir / 'StrictRuntime.dll'}", *fw_refs, *ep_refs, *(str(s) for s in sources)],
                        capture_output=True, text=True, errors="replace", timeout=90,
                    )
                    self.assertEqual(strict.returncode, 0, f"{version} strict:\n{strict.stdout}\n{strict.stderr}")

                    # Compile a strict C# 5 contract consumer calling every public API created here.
                    contract = out_dir / "AutoBalanceHydrateContract.cs"
                    contract.write_text(
                        "using System.Collections.Generic;\n"
                        "using Eplan.EplApi.DataModel;\n"
                        "using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
                        "public static class AutoBalanceHydrateContract {\n"
                        "    public static void Mark(InterruptionPoint pt) { D.MarkPreferredStarSource(pt); }\n"
                        "    public static void Clear(Project prj) { D.ClearPreferredStarSources(prj); }\n"
                        "    public static D.InterruptionStarDecision Plan(IList<D.InterruptionPointCandidate> c, D.InterruptionBalanceOptions o) {\n"
                        "        return D.PlanInterruptionStarSelection(c, o);\n"
                        "    }\n"
                        "    public static D.InterruptionBalanceReport Balance(Project prj, D.InterruptionBalanceOptions o) {\n"
                        "        return D.AutoBalanceInterruptionStars(prj, o);\n"
                        "    }\n"
                        "    public static D.ResolvedPartRecord[] Parse(string json, string dir) {\n"
                        "        return D.ParseResolvedPartsJson(json, dir);\n"
                        "    }\n"
                        "    public static D.HydrateReport HydrateFile(Project prj, string path, D.HydrateOptions o) {\n"
                        "        return D.HydrateFromResolvedParts(prj, path, o);\n"
                        "    }\n"
                        "    public static D.HydrateReport HydrateRecs(Project prj, IEnumerable<D.ResolvedPartRecord> r, D.HydrateOptions o) {\n"
                        "        o.ThrowOnNeedsUserDecision = true;\n"
                        "        D.HydrateReport rep = D.HydrateFromRecords(prj, r, o);\n"
                        "        int pending = rep.NeedsUserDecisionCount + rep.NeedsUserDecisionParts.Count;\n"
                        "        return pending >= 0 ? rep : rep;\n"
                        "    }\n"
                        "}\n",
                        encoding="utf-8",
                    )
                    refs = [
                        out_dir / "EplanApiRuntime.dll",
                        platform_bin / "Eplan.EplApi.Baseu.dll",
                        platform_bin / "Eplan.EplApi.DataModelu.dll",
                    ]
                    check = subprocess.run(
                        [str(CSC), "/nologo", "/target:library", "/langversion:5", "/warnaserror+",
                         "/codepage:65001", f"/out:{out_dir / 'Contract.dll'}",
                         *(f"/reference:{r}" for r in refs), str(contract)],
                        capture_output=True, text=True, errors="replace", timeout=60,
                    )
                    self.assertEqual(check.returncode, 0, f"{version} contract:\n{check.stdout}\n{check.stderr}")


if __name__ == "__main__":
    unittest.main()
