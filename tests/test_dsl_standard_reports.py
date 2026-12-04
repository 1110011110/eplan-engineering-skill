"""Verify brand-agnostic EPLAN standard report planning, form resolution, and generation DSL."""

import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import unittest

from scripts import preflight_env


REPO = Path(__file__).resolve().parents[1]
KIT = REPO / "runtime" / "eplan-api-kit"
SOURCE = KIT / "EplanSchematicDsl.StandardReportsBuilder.cs"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")


STUBS_AND_HARNESS = r"""
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.HEServices;
using D = EplanEngineering.Runtime.EplanSchematicDsl;
using DocumentType = Eplan.EplApi.DataModel.DocumentTypeManager.DocumentType;

namespace Eplan.EplApi.Base
{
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
            return map.TryGetValue(lang, out val) ? val : (map.Values.FirstOrDefault() ?? "");
        }
        public override string ToString() { return map.Values.FirstOrDefault() ?? ""; }
    }

    public static class PathMap
    {
        public static readonly Dictionary<string, string> Variables =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static string SubstitutePath(string raw)
        {
            if (raw == null) return "";
            string result = raw;
            foreach (var pair in Variables)
            {
                if (result.IndexOf(pair.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                    result = ReplaceOrdinalIgnoreCase(result, pair.Key, pair.Value);
            }
            return result;
        }

        private static string ReplaceOrdinalIgnoreCase(string input, string token, string replacement)
        {
            int idx = input.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return input;
            return input.Substring(0, idx) + replacement + input.Substring(idx + token.Length);
        }
    }

    public class Settings
    {
        public static readonly Dictionary<string, string> Store =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string GetStringSetting(string key, int index)
        {
            string value;
            return Store.TryGetValue(key, out value) ? value : "";
        }

        public void SetStringSetting(string key, string value, int index)
        {
            Store[key] = value ?? "";
        }
    }
}

namespace Eplan.EplApi.DataModel
{
    public static class DocumentTypeManager
    {
        public enum DocumentType
        {
            Undefined = 0,
            Circuit = 1,
            Overview = 2,
            PanelLayout = 3,
            CableLayout = 4,
            Graphics = 5,
            ExternalDocument = 6,
            TerminalDiagram = 9,
            TerminalConnectiondiagram = 10,
            InterconnectDiagram = 11,
            TerminalLineupDiagram = 12,
            DeviceList = 13,
            TableOfContents = 14,
            TerminalStripOverview = 15,
            PLCCardOverview = 16,
            TitlePage = 17,
            SymbolOverview = 18,
            ConnectionList = 19,
            PotentialOverview = 20,
            CableOverview = 21,
            PartsList = 22,
            PlugOverview = 23,
            PLCDiagram = 24,
            DeviceConnectionDiagram = 25,
            CableConnectionDiagram = 26,
            PlugConnectionDiagram = 27,
            PlugDiagram = 28,
            PanelLayoutCaption = 29,
            PartsSumList = 30,
            StructIdentifierOverview = 31,
            FormOverview = 32,
            FrameOverview = 33,
            RevisionOverview = 35
        }

        public static bool IsEvaluationPage(DocumentType type)
        {
            return type != DocumentType.Undefined &&
                   type != DocumentType.Circuit &&
                   type != DocumentType.Overview &&
                   type != DocumentType.PanelLayout &&
                   type != DocumentType.Graphics &&
                   type != DocumentType.ExternalDocument &&
                   type != DocumentType.TitlePage;
        }
    }

    public class EmptyPropertyException : Exception { }
    public class PropertyNotFoundException : Exception { }

    public class PropertyValue
    {
        public object Value;
        public bool IsEmpty { get { return Value == null || (Value is string && ((string)Value).Length == 0); } }
        public override string ToString() { return Value == null ? "" : Convert.ToString(Value, CultureInfo.InvariantCulture); }
        public static implicit operator PropertyValue(string value) { return new PropertyValue { Value = value }; }
        public static implicit operator PropertyValue(MultiLangString value) { return new PropertyValue { Value = value }; }
        public static implicit operator string(PropertyValue pv) { return pv == null ? "" : pv.ToString(); }
    }

    public class PagePropertyList
    {
        public PropertyValue PAGE_NOMINATIOMN = new PropertyValue();
        public PropertyValue PAGE_FORMULAR = new PropertyValue();
        public PropertyValue PAGE_FORMPLOT = new PropertyValue();
        public PropertyValue DESIGNATION_PLANT = new PropertyValue();
        public PropertyValue DESIGNATION_LOCATION = new PropertyValue();
    }

    public class SymbolVariant
    {
        public string SymbolName { get; set; }
    }

    public class Function
    {
        public bool IsValid = true;
        public bool IsTemplate = false;
        public string Name { get; set; }
        public SymbolVariant SymbolVariant { get; set; }
    }

    public class ReportBlock
    {
        public bool IsValid = true;
        public Project Project { get; private set; }
        public DocumentType Type { get; set; }
        public string FormName { get; set; }
        public MultiLangString ManualPageDescription { get; set; }
        public bool UpdateUsingThisForm { get; set; }

        public void Create(Project project)
        {
            Project = project;
            IsValid = true;
        }
    }

    public class Page
    {
        public bool IsValid = true;
        public string Name { get; set; }
        public DocumentType PageType { get; set; }
        public ReportBlock ReportBlock { get; set; }
        public PagePropertyList Properties = new PagePropertyList();
    }

    public class Project
    {
        public bool IsValid = true;
        public bool IsReadOnly = false;
        public string ProjectName { get; set; }
        public readonly List<Page> PageList = new List<Page>();
        public readonly List<Function> FunctionList = new List<Function>();
        public readonly List<string> EmbeddedForms = new List<string>();
        public readonly Dictionary<DocumentType, string> TemplateForms = new Dictionary<DocumentType, string>();
        public readonly HashSet<DocumentType> FailCreateReportTypes = new HashSet<DocumentType>();
        public readonly List<string> Events = new List<string>();

        public Page[] Pages { get { return PageList.ToArray(); } }
    }

    public class DMObjectsFinder
    {
        private readonly Project project;
        public DMObjectsFinder(Project project) { this.project = project; }
        public Function[] GetFunctions(object filter) { return project.FunctionList.ToArray(); }
    }
}

namespace Eplan.EplApi.DataModel.EObjects
{
    public class Terminal : Function { }
    public class TerminalStrip : Function { }
    public class Cable : Function { }
    public class PLC : Function { }
}

namespace Eplan.EplApi.HEServices
{
    public class Masterdata : IDisposable
    {
        public static readonly List<string> GlobalSystemEntries = new List<string>();
        public static readonly List<string> ImportCalls = new List<string>();

        public StringCollection SystemEntries
        {
            get
            {
                var sc = new StringCollection();
                foreach (string item in GlobalSystemEntries) sc.Add(item);
                return sc;
            }
        }

        public StringCollection get_ProjectEntries(Project project)
        {
            var sc = new StringCollection();
            foreach (string item in project.EmbeddedForms) sc.Add(item);
            return sc;
        }

        public Hashtable AddToProjectEx(Project project, StringCollection files)
        {
            var errors = new Hashtable();
            string activeFormsDir = new Settings().GetStringSetting("USER.TrDMProject.Masterdata.Pathnames.Forms", 0);
            foreach (string file in files)
            {
                ImportCalls.Add(file + "@" + activeFormsDir);
                bool existsInDir = !String.IsNullOrWhiteSpace(activeFormsDir) &&
                                   Directory.Exists(activeFormsDir) &&
                                   File.Exists(Path.Combine(activeFormsDir, file));
                bool existsInSystem = GlobalSystemEntries.Any(
                    s => String.Equals(Path.GetFileName(s), file, StringComparison.OrdinalIgnoreCase));
                if (!existsInDir && !existsInSystem)
                {
                    errors[file] = "Form not found in active Forms directory or SystemEntries.";
                    continue;
                }
                if (!project.EmbeddedForms.Any(
                    e => String.Equals(e, file, StringComparison.OrdinalIgnoreCase)))
                {
                    project.EmbeddedForms.Add(file);
                }
                project.Events.Add("Import:" + file);
            }
            return errors;
        }

        public void Dispose() { }
    }

    public class Reports : IDisposable
    {
        public void GenerateProject(Project project)
        {
            project.Events.Add("GenerateProject");
            foreach (var page in project.PageList)
            {
                if (page.IsValid && page.ReportBlock != null && page.ReportBlock.IsValid)
                    project.Events.Add("GenerateRefresh:" + page.ReportBlock.Type + ":" + page.ReportBlock.FormName);
            }
        }

        public void CreateReportsFromTemplates(Project project, ICollection<DocumentType> types)
        {
            project.Events.Add("CreateFromTemplates:" + String.Join(",", types.Select(t => t.ToString()).ToArray()));
            int counter = 950;
            foreach (var type in types)
            {
                string formName;
                if (!project.TemplateForms.TryGetValue(type, out formName))
                    continue;
                string pageName = type == DocumentType.TableOfContents ? "=A1+c01/900" : ("=A1+c01/" + counter++);
                var block = new ReportBlock();
                block.Create(project);
                block.Type = type;
                block.FormName = Path.GetFileNameWithoutExtension(formName);
                var page = new Page
                {
                    Name = pageName,
                    PageType = type,
                    ReportBlock = block
                };
                project.PageList.Add(page);
                project.Events.Add("TemplateCreated:" + type + ":" + pageName + ":" + block.FormName);
            }
        }

        public bool CreateReport(ReportBlock block, string startPage)
        {
            var project = block.Project;
            project.Events.Add("CreateReport:" + block.Type + ":" + startPage + ":" + block.FormName +
                ":updateFlag=" + block.UpdateUsingThisForm);
            if (project.FailCreateReportTypes.Contains(block.Type))
                return false;

            var page = new Page
            {
                Name = startPage,
                PageType = block.Type,
                ReportBlock = block
            };
            if (block.Type == DocumentType.TitlePage)
                page.Properties.PAGE_FORMULAR = block.FormName;
            project.PageList.Add(page);
            return true;
        }

        public void Update(Page page)
        {
            if (page == null || !page.IsValid) return;
            var block = page.ReportBlock;
            var project = block != null ? block.Project : null;
            if (project != null)
                project.Events.Add("UpdatePage:" + page.Name + ":" + page.PageType);
        }

        public void Dispose() { }
    }
}

public static class StandardReportsTestRunner
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERT FAILED: " + message);
    }

    private static void ExpectThrows<TException>(Action action, string message) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        throw new InvalidOperationException("Expected " + typeof(TException).Name + ": " + message);
    }

    private static void ResetGlobals()
    {
        PathMap.Variables.Clear();
        Settings.Store.Clear();
        Masterdata.GlobalSystemEntries.Clear();
        Masterdata.ImportCalls.Clear();
    }

    private static void Touch(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, "<form/>");
    }

    private static void TestPlanModesAndOrdering()
    {
        // 1. design-review mode ignores terminals/cables/PLC and keeps TOC strictly LAST.
        var drConfig = new D.StandardReportsConfig { DeliveryMode = "design-review" };
        var drPlan = D.PlanRequiredReports(true, true, true, drConfig);
        Check(drPlan.Length == 3, "design-review should plan exactly 3 reports");
        Check(drPlan[0] == DocumentType.TitlePage, "design-review[0] must be TitlePage");
        Check(drPlan[1] == DocumentType.PartsSumList, "design-review[1] must be PartsSumList");
        Check(drPlan[2] == DocumentType.TableOfContents, "design-review[2] must be TableOfContents LAST");

        // Toggle optional flags in design-review.
        var drNoCover = D.PlanRequiredReports(true, true, true, new D.StandardReportsConfig
        {
            DeliveryMode = "design-review",
            IncludeTitlePage = false
        });
        Check(drNoCover.SequenceEqual(new[] { DocumentType.PartsSumList, DocumentType.TableOfContents }),
            "design-review without TitlePage must keep PartsSumList then TOC");

        // 2. full-release with no conditional functions.
        var minimalFull = D.PlanRequiredReports(false, false, false, null);
        Check(minimalFull.SequenceEqual(new[]
        {
            DocumentType.TitlePage,
            DocumentType.PartsSumList,
            DocumentType.TableOfContents
        }), "full-release with no terminals/cables/PLC must plan TitlePage, PartsSumList, TOC");

        // 3. full-release with all functions + optional ConnectionList & StructIdentifierOverview.
        var fullConfig = new D.StandardReportsConfig
        {
            DeliveryMode = "full-release",
            IncludeConnectionList = true,
            IncludeStructIdentifierOverview = true
        };
        var fullPlan = D.PlanRequiredReports(true, true, true, fullConfig);
        Check(fullPlan.Length == 12, "full-release with all options should plan 12 reports, got " + fullPlan.Length);
        Check(fullPlan[fullPlan.Length - 1] == DocumentType.TableOfContents,
            "TableOfContents MUST be ordered LAST in full-release");
        Check(fullPlan.Contains(DocumentType.TerminalStripOverview) &&
              fullPlan.Contains(DocumentType.TerminalLineupDiagram) &&
              fullPlan.Contains(DocumentType.TerminalConnectiondiagram),
            "Terminal reports must be included when hasTerminals=true");
        Check(fullPlan.Contains(DocumentType.CableOverview) &&
              fullPlan.Contains(DocumentType.InterconnectDiagram),
            "Cable reports must be included when hasCables=true");
        Check(fullPlan.Contains(DocumentType.PLCCardOverview) &&
              fullPlan.Contains(DocumentType.PLCDiagram),
            "PLC reports must be included when hasPlc=true");
        Check(fullPlan.Contains(DocumentType.ConnectionList) &&
              fullPlan.Contains(DocumentType.StructIdentifierOverview),
            "Optional ConnectionList and StructIdentifierOverview must be included when requested");

        // 4. Verified official EPLAN form extensions (A901 ground truth).
        Check(D.GetReportFormExtension(DocumentType.TitlePage) == ".f26", "TitlePage => .f26");
        Check(D.GetReportFormExtension(DocumentType.TableOfContents) == ".f06", "TableOfContents => .f06");
        Check(D.GetReportFormExtension(DocumentType.PartsSumList) == ".f02", "PartsSumList => .f02");
        Check(D.GetReportFormExtension(DocumentType.InterconnectDiagram) == ".f09", "InterconnectDiagram => .f09");
        Check(D.GetReportFormExtension(DocumentType.CableOverview) == ".f10", "CableOverview => .f10");
        Check(D.GetReportFormExtension(DocumentType.TerminalConnectiondiagram) == ".f11", "TerminalConnectiondiagram => .f11");
        Check(D.GetReportFormExtension(DocumentType.TerminalLineupDiagram) == ".f12", "TerminalLineupDiagram => .f12");
        Check(D.GetReportFormExtension(DocumentType.TerminalStripOverview) == ".f14", "TerminalStripOverview => .f14");
        Check(D.GetReportFormExtension(DocumentType.PLCDiagram) == ".f19", "PLCDiagram => .f19");
        Check(D.GetReportFormExtension(DocumentType.PLCCardOverview) == ".f20", "PLCCardOverview => .f20");
        Check(D.GetReportFormExtension(DocumentType.PlugConnectionDiagram) == ".f21", "PlugConnectionDiagram => .f21");
        Check(D.GetReportFormExtension(DocumentType.StructIdentifierOverview) == ".f24", "StructIdentifierOverview => .f24");
        Check(D.GetReportFormExtension(DocumentType.ConnectionList) == ".f27", "ConnectionList => .f27");
        Check(D.GetReportFormExtension(DocumentType.Circuit) == null, "Circuit has no report form extension");

        // 5. PlanReportFormSpecs verifies default page band counters and TOC-last order.
        var specs = D.PlanReportFormSpecs(true, true, true, fullConfig);
        var byType = specs.ToDictionary(s => s.ReportType);
        Check(specs[specs.Length - 1].ReportType == DocumentType.TableOfContents, "Specs must order TOC LAST");
        Check(byType[DocumentType.TitlePage].StartPageCounter == 1, "TitlePage start counter = 1");
        Check(byType[DocumentType.TableOfContents].StartPageCounter == 900, "TOC start counter = 900");
        Check(byType[DocumentType.PartsSumList].StartPageCounter == 910, "PartsSumList start counter = 910");
        Check(byType[DocumentType.TerminalStripOverview].StartPageCounter == 920, "TerminalStripOverview = 920");
        Check(byType[DocumentType.TerminalLineupDiagram].StartPageCounter == 930, "TerminalLineupDiagram = 930");
        Check(byType[DocumentType.TerminalConnectiondiagram].StartPageCounter == 940, "TerminalConnectiondiagram = 940");
        Check(byType[DocumentType.CableOverview].StartPageCounter == 950, "CableOverview = 950");
        Check(byType[DocumentType.InterconnectDiagram].StartPageCounter == 960, "InterconnectDiagram = 960");
        Check(byType[DocumentType.PLCCardOverview].StartPageCounter == 970, "PLCCardOverview = 970");
        Check(byType[DocumentType.PLCDiagram].StartPageCounter == 980, "PLCDiagram = 980");
        Check(byType[DocumentType.ConnectionList].StartPageCounter == 990, "ConnectionList = 990");
        Check(byType[DocumentType.StructIdentifierOverview].StartPageCounter == 1000, "StructIdentifierOverview = 1000");

        // 6. Invalid delivery mode & band arguments throw.
        ExpectThrows<ArgumentException>(
            () => D.PlanRequiredReports(false, false, false, new D.StandardReportsConfig { DeliveryMode = "invalid-mode" }),
            "Invalid delivery mode must throw");
        ExpectThrows<ArgumentOutOfRangeException>(
            () => D.PlanReportFormSpecs(false, false, false, new D.StandardReportsConfig { ReportBandStart = 0 }),
            "ReportBandStart < 1 must throw");
    }

    private static void TestFormResolutionPriority()
    {
        ResetGlobals();
        string root = Path.Combine(Path.GetTempPath(), "eplan-std-reports-prio-" + Guid.NewGuid().ToString("N"));
        string dirCustom1 = Path.Combine(root, "custom1");
        string dirCustom2 = Path.Combine(root, "custom2");
        string dirMdForms = Path.Combine(root, "md_forms");
        Directory.CreateDirectory(dirCustom1);
        Directory.CreateDirectory(dirCustom2);
        Directory.CreateDirectory(dirMdForms);

        try
        {
            PathMap.Variables["$(MD_FORMS)"] = dirMdForms;

            // Populate custom1, custom2, and installed $(MD_FORMS) (including nested subdir).
            Touch(Path.Combine(dirCustom1, "CORP_BOM.f02"));
            Touch(Path.Combine(dirCustom1, "F02_001.f02"));
            Touch(Path.Combine(dirCustom1, "STANDARD_BOM.f02"));
            Touch(Path.Combine(dirCustom1, "CUSTOM_CABLE.f10"));

            Touch(Path.Combine(dirCustom2, "F10_001.f10"));
            Touch(Path.Combine(dirCustom2, "F14_002.f14"));
            Touch(Path.Combine(dirCustom2, "F14_001.f14"));

            Touch(Path.Combine(dirMdForms, "EPLAN", "F06_002.f06"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "F06_001_ISO.f06"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "MY_TOC.f06"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "F19_002.f19"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "F19_001.f19"));
            Touch(Path.Combine(dirMdForms, "ZZZ_CONN.f27"));
            Touch(Path.Combine(dirMdForms, "IEC_CONN.f27"));
            Touch(Path.Combine(dirMdForms, "AAA_CONN.f27"));

            string[] searchDirs = new[] { dirCustom1, dirCustom2, "$(MD_FORMS)" };
            string source;

            // Priority 1: Explicit override beats projectForms, customDir, and installedMdForms.
            var overrides = new Dictionary<DocumentType, string>
            {
                { DocumentType.PartsSumList, "CORP_BOM" } // stem without extension
            };
            string resolved = D.ResolveBestFormFile(DocumentType.PartsSumList,
                new[] { "STANDARD_BOM.f02", "F02_001.f02" }, searchDirs, overrides, out source);
            Check(source == "override", "Override must yield source=override, got " + source);
            Check(String.Equals(Path.GetFileName(resolved), "CORP_BOM.f02", StringComparison.OrdinalIgnoreCase),
                "Stem override must normalize and resolve CORP_BOM.f02, got " + resolved);
            Check(Path.IsPathRooted(resolved), "Override existing in searchDirs should return full path");

            // Priority 2: projectForms beats customDir and installedMdForms.
            resolved = D.ResolveBestFormFile(DocumentType.PartsSumList,
                new[] { "F02_003.f02", "F02_001.f02" }, searchDirs, null, out source);
            Check(source == "project", "Embedded project form must yield source=project, got " + source);
            Check(resolved == "F02_001.f02", "Project forms should prefer F02_001.f02 over F02_003.f02, got " + resolved);

            // Priority 3: customDir prefers STANDARD_* over FXX_001 over arbitrary forms.
            resolved = D.ResolveBestFormFile(DocumentType.PartsSumList,
                new string[0], searchDirs, null, out source);
            Check(source == "customDir", "AdditionalFormDirectories must yield source=customDir, got " + source);
            Check(Path.GetFileName(resolved) == "STANDARD_BOM.f02",
                "customDir must prefer STANDARD_* over F02_001.f02, got " + resolved);

            // Directory ordering: custom1 beats custom2 even when custom1 has non-standard filename.
            resolved = D.ResolveBestFormFile(DocumentType.CableOverview,
                new string[0], searchDirs, null, out source);
            Check(source == "customDir", "CableOverview should come from customDir");
            Check(Path.GetFileName(resolved) == "CUSTOM_CABLE.f10",
                "Earlier customDir must take precedence over later customDir, got " + resolved);

            // custom2 prefers F14_001 over F14_002.
            resolved = D.ResolveBestFormFile(DocumentType.TerminalStripOverview,
                new string[0], searchDirs, null, out source);
            Check(source == "customDir" && Path.GetFileName(resolved) == "F14_001.f14",
                "custom2 should select F14_001.f14, got " + resolved);

            // Priority 4: $(MD_FORMS) nested subdir prefers F19_001.f19, F06_001_ISO.f06, and IEC_CONN.f27.
            resolved = D.ResolveBestFormFile(DocumentType.PLCDiagram,
                new string[0], searchDirs, null, out source);
            Check(source == "installedMdForms" && Path.GetFileName(resolved) == "F19_001.f19",
                "installedMdForms must pick F19_001.f19 with source=installedMdForms, got " + source + ":" + resolved);

            resolved = D.ResolveBestFormFile(DocumentType.TableOfContents,
                new string[0], searchDirs, null, out source);
            Check(source == "installedMdForms" && Path.GetFileName(resolved) == "F06_001_ISO.f06",
                "installedMdForms without F06_001 must prefer F06_001_ISO.f06 over F06_002.f06, got " + resolved);

            resolved = D.ResolveBestFormFile(DocumentType.ConnectionList,
                new string[0], searchDirs, null, out source);
            Check(source == "installedMdForms" && Path.GetFileName(resolved) == "IEC_CONN.f27",
                "installedMdForms must prefer IEC/ISO form IEC_CONN.f27 over AAA_CONN.f27, got " + resolved);

            // Missing form returns null with source == null.
            resolved = D.ResolveBestFormFile(DocumentType.StructIdentifierOverview,
                new string[0], searchDirs, null, out source);
            Check(resolved == null && source == null, "Missing form must return null and source=null");

            // Invalid extension in override throws ArgumentException.
            ExpectThrows<ArgumentException>(() =>
            {
                string ignored;
                D.ResolveBestFormFile(DocumentType.PartsSumList, null, null,
                    new Dictionary<DocumentType, string> { { DocumentType.PartsSumList, "WRONG.f10" } }, out ignored);
            }, "Mismatched override extension must throw ArgumentException");

            // Non-existent explicit file path override throws FileNotFoundException.
            ExpectThrows<FileNotFoundException>(() =>
            {
                string ignored;
                D.ResolveBestFormFile(DocumentType.PartsSumList, null, null,
                    new Dictionary<DocumentType, string>
                    {
                        { DocumentType.PartsSumList, Path.Combine(root, "does-not-exist", "CORP_BOM.f02") }
                    }, out ignored);
            }, "Non-existent explicit file path override must throw FileNotFoundException");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void TestEnsureFullReleaseEndToEnd()
    {
        ResetGlobals();
        string root = Path.Combine(Path.GetTempPath(), "eplan-std-reports-e2e-" + Guid.NewGuid().ToString("N"));
        string dirCustom = Path.Combine(root, "custom_forms");
        string dirMdForms = Path.Combine(root, "md_forms");
        string originalFormsSetting = Path.Combine(root, "original_forms");
        Directory.CreateDirectory(dirCustom);
        Directory.CreateDirectory(dirMdForms);
        Directory.CreateDirectory(originalFormsSetting);

        try
        {
            PathMap.Variables["$(MD_FORMS)"] = dirMdForms;
            Settings.Store["USER.TrDMProject.Masterdata.Pathnames.Forms"] = originalFormsSetting;

            // Company custom BOM override + customDir terminal overview + installed MD_FORMS for everything else.
            string overrideBomPath = Path.Combine(dirCustom, "COMPANY_BOM.f02");
            Touch(overrideBomPath);
            Touch(Path.Combine(dirCustom, "STANDARD_TERM_STRIP.f14"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "F06_001.f06"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "F09_001.f09"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "F10_001.f10"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "F11_001.f11"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "F12_001.f12"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "F19_001.f19"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "F20_001.f20"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "F24_001.f24"));
            Touch(Path.Combine(dirMdForms, "EPLAN", "F27_001.f27"));

            var project = new Project { ProjectName = "TestMachine" };
            project.EmbeddedForms.Add("F26_001.f26"); // TitlePage form already embedded in project.

            // Multi-structure design pages: first is =A1+c01/10, last is =A2+c02/800.
            project.PageList.Add(new Page { Name = "=A1+c01/10", PageType = DocumentType.Circuit });
            project.PageList.Add(new Page { Name = "=A2+c02/800", PageType = DocumentType.PanelLayout });

            // Reportable functions: Terminal, Cable, and PLCCP symbol function.
            project.FunctionList.Add(new Terminal { Name = "=A1+c01-10XT1:1" });
            project.FunctionList.Add(new Cable { Name = "=A1+c01-10W1" });
            project.FunctionList.Add(new Function
            {
                Name = "=A1+c01-100K1",
                SymbolVariant = new SymbolVariant { SymbolName = "PLCCP" }
            });

            var config = new D.StandardReportsConfig
            {
                DeliveryMode = "full-release",
                IncludeConnectionList = true,
                IncludeStructIdentifierOverview = true,
                AdditionalFormDirectories = new[] { dirCustom },
                FormOverrides = new Dictionary<DocumentType, string>
                {
                    { DocumentType.PartsSumList, overrideBomPath }
                }
            };

            var result = D.EnsureStandardReports(project, config);

            Check(result.Passed, "Full release EnsureStandardReports must pass: " + String.Join("; ", result.Errors));
            Check(result.DeliveryMode == "full-release", "DeliveryMode must be full-release");
            Check(result.RequiredTypes.Length == 12, "Expected 12 required types, got " + result.RequiredTypes.Length);
            Check(result.MissingTypes.Length == 0, "Expected 0 missing types");
            Check(result.GeneratedTypes.Length == 12, "Expected 12 generated types");
            Check(result.RequiredTypes[result.RequiredTypes.Length - 1] == "TableOfContents",
                "RequiredTypes must end with TableOfContents");

            var entryMap = result.Entries.ToDictionary(e => e.ReportType);
            Check(entryMap[DocumentType.TitlePage].FormSource == "project" &&
                  entryMap[DocumentType.TitlePage].StartPage == "=A1+c01/1",
                "TitlePage should use embedded project form at first design prefix =A1+c01/1");
            Check(entryMap[DocumentType.PartsSumList].FormSource == "override" &&
                  entryMap[DocumentType.PartsSumList].FormUsed == "COMPANY_BOM.f02" &&
                  entryMap[DocumentType.PartsSumList].StartPage == "=A2+c02/910",
                "PartsSumList should use company override at last design prefix =A2+c02/910");
            Check(entryMap[DocumentType.TerminalStripOverview].FormSource == "customDir" &&
                  entryMap[DocumentType.TerminalStripOverview].FormUsed == "STANDARD_TERM_STRIP.f14" &&
                  entryMap[DocumentType.TerminalStripOverview].StartPage == "=A2+c02/920",
                "TerminalStripOverview should use STANDARD_TERM_STRIP.f14 from customDir at =A2+c02/920");
            Check(entryMap[DocumentType.PLCDiagram].FormSource == "installedMdForms" &&
                  entryMap[DocumentType.PLCDiagram].StartPage == "=A2+c02/980",
                "PLCCP function must trigger PLCDiagram from installedMdForms at =A2+c02/980");
            Check(entryMap[DocumentType.ConnectionList].FormUsed == "F27_001.f27" &&
                  entryMap[DocumentType.ConnectionList].StartPage == "=A2+c02/990",
                "ConnectionList must use .f27 at =A2+c02/990");
            Check(entryMap[DocumentType.StructIdentifierOverview].FormUsed == "F24_001.f24" &&
                  entryMap[DocumentType.StructIdentifierOverview].StartPage == "=A2+c02/1000",
                "StructIdentifierOverview must use .f24 at =A2+c02/1000");
            Check(entryMap[DocumentType.TableOfContents].FormSource == "installedMdForms" &&
                  entryMap[DocumentType.TableOfContents].StartPage == "=A2+c02/900",
                "TableOfContents must land at =A2+c02/900");

            // CRITICAL ORDERING: Every non-TOC CreateReport must happen BEFORE CreateReport:TableOfContents,
            // and UpdatePage for TableOfContents must be the VERY LAST report operation!
            int tocCreateIdx = project.Events.FindIndex(ev => ev.StartsWith("CreateReport:TableOfContents:", StringComparison.Ordinal));
            int tocUpdateIdx = project.Events.FindLastIndex(ev => ev.StartsWith("UpdatePage:=A2+c02/900:TableOfContents", StringComparison.Ordinal));
            Check(tocCreateIdx > 0, "Expected CreateReport for TableOfContents in events");
            Check(tocUpdateIdx == project.Events.Count - 1,
                "Final event must be TOC refresh UpdatePage, got " + project.Events[project.Events.Count - 1]);
            for (int i = 0; i < project.Events.Count; i++)
            {
                if (project.Events[i].StartsWith("CreateReport:", StringComparison.Ordinal) &&
                    !project.Events[i].StartsWith("CreateReport:TableOfContents:", StringComparison.Ordinal))
                {
                    Check(i < tocCreateIdx, "Non-TOC report created after TOC: " + project.Events[i]);
                }
            }

            // Masterdata Forms pathname setting must be restored to original value.
            Check(Settings.Store["USER.TrDMProject.Masterdata.Pathnames.Forms"] == originalFormsSetting,
                "Masterdata Forms setting must be restored after local imports");

            // All non-TitlePage report pages must have non-empty PAGE_NOMINATIOMN filled.
            foreach (var page in project.PageList.Where(p => p.ReportBlock != null && p.PageType != DocumentType.TitlePage))
            {
                Check(!page.Properties.PAGE_NOMINATIOMN.IsEmpty,
                    "Report page missing PAGE_NOMINATIOMN title: " + page.Name);
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void TestDesignReviewAndSkippedEntries()
    {
        ResetGlobals();
        string root = Path.Combine(Path.GetTempPath(), "eplan-std-reports-dr-" + Guid.NewGuid().ToString("N"));
        string dirMdForms = Path.Combine(root, "md_forms");
        Directory.CreateDirectory(dirMdForms);

        try
        {
            PathMap.Variables["$(MD_FORMS)"] = dirMdForms;
            Touch(Path.Combine(dirMdForms, "F02_001.f02"));
            Touch(Path.Combine(dirMdForms, "F06_001.f06"));
            Touch(Path.Combine(dirMdForms, "F11_001.f11"));
            Touch(Path.Combine(dirMdForms, "F12_001.f12"));
            Touch(Path.Combine(dirMdForms, "F14_001.f14"));
            Touch(Path.Combine(dirMdForms, "F26_001.f26"));

            // Case 1: design-review skips terminal/cable/PLC reports even when those functions exist.
            var drProject = new Project { ProjectName = "ReviewOnly" };
            drProject.PageList.Add(new Page { Name = "=P1+c01/10", PageType = DocumentType.Circuit });
            drProject.FunctionList.Add(new Terminal { Name = "=P1+c01-10XT1:1" });
            drProject.FunctionList.Add(new Cable { Name = "=P1+c01-10W1" });
            drProject.FunctionList.Add(new PLC { Name = "=P1+c01-100K1" });

            var drResult = D.EnsureStandardReports(drProject, new D.StandardReportsConfig
            {
                DeliveryMode = "design-review",
                Plant = "=SYS",
                Location = "+DOC"
            });
            Check(drResult.Passed, "design-review should pass");
            Check(drResult.RequiredTypes.SequenceEqual(new[] { "TitlePage", "PartsSumList", "TableOfContents" }),
                "design-review required types mismatch");
            Check(drResult.Entries.Where(e => e.Status == "skipped-not-applicable").Count() == 7,
                "design-review should record 7 skipped-not-applicable conditional entries");
            Check(drResult.Entries.First(e => e.ReportType == DocumentType.PartsSumList).StartPage == "=SYS+DOC/910",
                "Explicit Plant/Location should override page prefix cleanly without duplicate =/+");

            // Case 2: full-release with only terminals (+ template Cable that MUST be ignored).
            var termOnly = new Project { ProjectName = "TerminalsOnly" };
            termOnly.PageList.Add(new Page { Name = "=P1+c01/10", PageType = DocumentType.Circuit });
            termOnly.FunctionList.Add(new TerminalStrip { Name = "=P1+c01-10XT1" });
            termOnly.FunctionList.Add(new Cable { Name = "=P1+c01-10W99", IsTemplate = true }); // template ignored!

            var termResult = D.EnsureStandardReports(termOnly, new D.StandardReportsConfig { DeliveryMode = "full-release" });
            Check(termResult.Passed, "Terminals-only full-release should pass");
            Check(termResult.RequiredTypes.Length == 6, "Expected 6 required types (Title, BOM, 3 terminal, TOC)");
            var skipped = termResult.Entries.Where(e => e.Status == "skipped-not-applicable")
                .Select(e => e.ReportType).ToArray();
            Check(skipped.Contains(DocumentType.CableOverview) &&
                  skipped.Contains(DocumentType.InterconnectDiagram) &&
                  skipped.Contains(DocumentType.PLCCardOverview) &&
                  skipped.Contains(DocumentType.PLCDiagram),
                "Missing cable/PLC categories (and template-only cables) must be marked skipped-not-applicable");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void TestTemplatesOverridesAndCollisionAvoidance()
    {
        ResetGlobals();
        string root = Path.Combine(Path.GetTempPath(), "eplan-std-reports-tpl-" + Guid.NewGuid().ToString("N"));
        string dirCustom = Path.Combine(root, "custom");
        Directory.CreateDirectory(dirCustom);

        try
        {
            Touch(Path.Combine(dirCustom, "CORP_BOM.f02"));
            Touch(Path.Combine(dirCustom, "CORP_CABLE.f10"));
            Touch(Path.Combine(dirCustom, "F06_001.f06"));

            var project = new Project { ProjectName = "TemplateProject" };
            project.PageList.Add(new Page { Name = "=A1+c01/10", PageType = DocumentType.Circuit });

            // Existing TitlePage via PAGE_FORMULAR (no ReportBlock, stock seed cover).
            var cover = new Page { Name = "=A1+c01/1", PageType = DocumentType.TitlePage };
            cover.Properties.PAGE_FORMULAR = "F26_001";
            project.PageList.Add(cover);

            // Existing PartsSumList page using old F02_001 -> must be updated to CORP_BOM via FormOverrides!
            var oldBomBlock = new ReportBlock();
            oldBomBlock.Create(project);
            oldBomBlock.Type = DocumentType.PartsSumList;
            oldBomBlock.FormName = "F02_001";
            project.PageList.Add(new Page
            {
                Name = "=A1+c01/910",
                PageType = DocumentType.PartsSumList,
                ReportBlock = oldBomBlock
            });

            // Existing templates for InterconnectDiagram (no override -> uses template)
            // and CableOverview (HAS override -> MUST skip template and use CORP_CABLE.f10!).
            project.TemplateForms[DocumentType.InterconnectDiagram] = "F09_TEMPLATE.f09";
            project.TemplateForms[DocumentType.CableOverview] = "F10_OLD_TEMPLATE.f10";

            // Pre-occupy =A1+c01/950 and =A1+c01/950.1 so CableOverview must advance to =A1+c01/951!
            project.PageList.Add(new Page { Name = "=A1+c01/950.1", PageType = DocumentType.Graphics });
            project.FunctionList.Add(new Cable { Name = "=A1+c01-10W1" });

            var config = new D.StandardReportsConfig
            {
                DeliveryMode = "full-release",
                AutoDiscoverInstalledForms = false,
                AdditionalFormDirectories = new[] { dirCustom },
                FormOverrides = new Dictionary<DocumentType, string>
                {
                    { DocumentType.PartsSumList, "CORP_BOM.f02" },
                    { DocumentType.CableOverview, "CORP_CABLE.f10" }
                }
            };

            var result = D.EnsureStandardReports(project, config);
            Check(result.Passed, "Templates + overrides case must pass: " + String.Join("; ", result.Errors));

            var byType = result.Entries.ToDictionary(e => e.ReportType);
            Check(byType[DocumentType.TitlePage].Status == "updated" &&
                  byType[DocumentType.TitlePage].FormSource == "existingTemplate",
                "Existing stock cover must be reported as updated/existingTemplate");
            Check(byType[DocumentType.PartsSumList].Status == "updated" &&
                  byType[DocumentType.PartsSumList].FormSource == "override" &&
                  byType[DocumentType.PartsSumList].FormUsed == "CORP_BOM.f02" &&
                  oldBomBlock.FormName == "CORP_BOM" &&
                  oldBomBlock.UpdateUsingThisForm,
                "Override must replace existing ReportBlock FormName and set UpdateUsingThisForm=true");
            Check(byType[DocumentType.InterconnectDiagram].Status == "generated" &&
                  byType[DocumentType.InterconnectDiagram].FormSource == "existingTemplate" &&
                  byType[DocumentType.InterconnectDiagram].FormUsed == "F09_TEMPLATE.f09",
                "Non-overridden missing report must use native project template first");
            Check(byType[DocumentType.CableOverview].Status == "generated" &&
                  byType[DocumentType.CableOverview].FormSource == "override" &&
                  byType[DocumentType.CableOverview].FormUsed == "CORP_CABLE.f10" &&
                  byType[DocumentType.CableOverview].StartPage == "=A1+c01/951",
                "Overridden CableOverview must skip template, use CORP_CABLE.f10, and avoid 950.1 collision -> 951");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void TestMissingFormsAndValidationErrors()
    {
        ResetGlobals();

        // 1. Null / invalid / read-only project validation.
        ExpectThrows<ArgumentNullException>(() => D.EnsureStandardReports(null), "Null project must throw");
        ExpectThrows<ArgumentException>(() => D.EnsureStandardReports(new Project { IsValid = false }),
            "Invalid project must throw");
        ExpectThrows<InvalidOperationException>(() => D.EnsureStandardReports(new Project { IsReadOnly = true }),
            "Read-only project must throw");

        // 2. Missing forms with FailOnMissingRequired=true throws InvalidOperationException.
        var projectStrict = new Project { ProjectName = "MissingStrict" };
        projectStrict.PageList.Add(new Page { Name = "=A1+c01/10", PageType = DocumentType.Circuit });
        var strictConfig = new D.StandardReportsConfig
        {
            DeliveryMode = "design-review",
            AutoDiscoverInstalledForms = false,
            FailOnMissingRequired = true
        };
        ExpectThrows<InvalidOperationException>(
            () => D.EnsureStandardReports(projectStrict, strictConfig),
            "Missing required forms with FailOnMissingRequired=true must throw InvalidOperationException");

        // 3. Missing forms with FailOnMissingRequired=false returns Passed=false and structured diagnostics.
        var projectSoft = new Project { ProjectName = "MissingSoft" };
        projectSoft.PageList.Add(new Page { Name = "=A1+c01/10", PageType = DocumentType.Circuit });
        projectSoft.EmbeddedForms.Add("F26_001.f26"); // TitlePage succeeds; PartsSumList & TOC missing.
        var softResult = D.EnsureStandardReports(projectSoft, new D.StandardReportsConfig
        {
            DeliveryMode = "design-review",
            AutoDiscoverInstalledForms = false,
            FailOnMissingRequired = false
        });
        Check(!softResult.Passed, "Soft failure must set Passed=false");
        Check(softResult.MissingTypes.SequenceEqual(new[] { "PartsSumList", "TableOfContents" }),
            "MissingTypes must list PartsSumList and TableOfContents");
        Check(softResult.GeneratedTypes.SequenceEqual(new[] { "TitlePage" }),
            "GeneratedTypes must include TitlePage");
        Check(softResult.Errors.Length >= 2, "Errors must explain each missing form");
        var softEntries = softResult.Entries.ToDictionary(e => e.ReportType);
        Check(softEntries[DocumentType.PartsSumList].Status == "missing-form",
            "Missing BOM entry must have Status=missing-form");
        Check(softEntries[DocumentType.TableOfContents].Status == "missing-form",
            "Missing TOC entry must have Status=missing-form");

        // 4. CreateReport returning false marks Status=error and fails cleanly.
        var projectCreateErr = new Project { ProjectName = "CreateErr" };
        projectCreateErr.PageList.Add(new Page { Name = "=A1+c01/10", PageType = DocumentType.Circuit });
        projectCreateErr.EmbeddedForms.Add("F26_001.f26");
        projectCreateErr.EmbeddedForms.Add("F02_001.f02");
        projectCreateErr.EmbeddedForms.Add("F06_001.f06");
        projectCreateErr.FailCreateReportTypes.Add(DocumentType.PartsSumList);

        var errResult = D.EnsureStandardReports(projectCreateErr, new D.StandardReportsConfig
        {
            DeliveryMode = "design-review",
            AutoDiscoverInstalledForms = false,
            FailOnMissingRequired = false
        });
        Check(!errResult.Passed, "Failed CreateReport must set Passed=false");
        Check(errResult.MissingTypes.SequenceEqual(new[] { "PartsSumList" }), "Failed CreateReport must appear in MissingTypes");
        Check(errResult.Entries.First(e => e.ReportType == DocumentType.PartsSumList).Status == "error",
            "Failed CreateReport entry must have Status=error");

        // 5. Fallback to Masterdata.SystemEntries when $(MD_FORMS) is unavailable.
        Masterdata.GlobalSystemEntries.Add("F02_001.f02");
        Masterdata.GlobalSystemEntries.Add("F06_001.f06");
        Masterdata.GlobalSystemEntries.Add("F26_001.f26");
        var sysFallbackProject = new Project { ProjectName = "SysFallback" };
        sysFallbackProject.PageList.Add(new Page { Name = "=A1+c01/10", PageType = DocumentType.Circuit });
        var sysResult = D.EnsureStandardReports(sysFallbackProject, new D.StandardReportsConfig
        {
            DeliveryMode = "design-review",
            AutoDiscoverInstalledForms = true
        });
        Check(sysResult.Passed, "SystemEntries fallback should pass");
        Check(sysResult.Entries.First(e => e.ReportType == DocumentType.PartsSumList).FormSource == "installedMdForms",
            "SystemEntries fallback must report FormSource=installedMdForms");
    }

    public static int Main(string[] args)
    {
        try
        {
            string target = args.Length > 0 ? args[0] : "all";
            if (target == "all" || target == "plan_modes") TestPlanModesAndOrdering();
            if (target == "all" || target == "form_priority") TestFormResolutionPriority();
            if (target == "all" || target == "ensure_full_release") TestEnsureFullReleaseEndToEnd();
            if (target == "all" || target == "design_review_skipped") TestDesignReviewAndSkippedEntries();
            if (target == "all" || target == "templates_overrides") TestTemplatesOverridesAndCollisionAvoidance();
            if (target == "all" || target == "missing_forms") TestMissingFormsAndValidationErrors();
            Console.WriteLine("OK:" + target);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.ToString());
            return 1;
        }
    }
}
"""


class StandardReportsHygieneTests(unittest.TestCase):
    def test_brand_agnostic_and_csharp5_hygiene(self):
        code = SOURCE.read_text(encoding="utf-8")
        # Zero hardcoded drive paths or vendor-private directories.
        self.assertNotRegex(code, r"(?i)(?<![a-z])[a-z]:[\\/]")
        # Zero C# 6+ syntax constructs (match interpolated string prefix, not regex end-anchor $").
        self.assertNotRegex(code, r'(?:^|[\s(=,+])\$@?"')
        self.assertNotRegex(code, r'\?\.')
        self.assertNotRegex(code, r'\?\?=')
        self.assertNotRegex(code, r'\bnameof\s*\(')
        self.assertNotRegex(code, r'\bout\s+var\b')
        # Zero bare catch (Exception).
        self.assertNotRegex(code, r'\bcatch\s*\(\s*Exception\b')

    def test_private_helpers_isolated_in_standard_reports_core(self):
        code = SOURCE.read_text(encoding="utf-8")
        core_marker = "private static class StandardReportsCore"
        self.assertIn(core_marker, code)
        before_core = code[:code.index(core_marker)]
        self.assertNotRegex(before_core, r'^\s+private\s+static\s+(?!class\s+StandardReportsCore\b)', re.M)


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class StandardReportsRuntimeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.workdir = Path(tmp.name)
        harness = cls.workdir / "StandardReportsSmoke.cs"
        harness.write_text(STUBS_AND_HARNESS, encoding="utf-8")
        cls.exe = cls.workdir / "StandardReportsSmoke.exe"
        cmd = [
            str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001",
            "/target:exe", f"/out:{cls.exe}",
            str(SOURCE), str(harness),
        ]
        res = subprocess.run(cmd, capture_output=True, text=True, errors="replace", timeout=60)
        if res.returncode != 0:
            raise AssertionError("Failed to compile offline runtime test harness:\n" + res.stdout + res.stderr)

    def run_case(self, name):
        res = subprocess.run([str(self.exe), name], capture_output=True, text=True, errors="replace", timeout=30)
        self.assertEqual(res.returncode, 0, f"Case '{name}' failed:\n{res.stdout}\n{res.stderr}")
        self.assertIn(f"OK:{name}", res.stdout)

    def test_plan_modes_and_toc_last_ordering(self):
        self.run_case("plan_modes")

    def test_form_resolution_priority_and_validation(self):
        self.run_case("form_priority")

    def test_ensure_standard_reports_full_release_end_to_end(self):
        self.run_case("ensure_full_release")

    def test_design_review_and_skipped_not_applicable_entries(self):
        self.run_case("design_review_skipped")

    def test_existing_templates_overrides_and_page_collision_avoidance(self):
        self.run_case("templates_overrides")

    def test_missing_form_failures_and_validation_errors(self):
        self.run_case("missing_forms")


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and .NET Framework C# compiler")
class ApiKitStandardReportsBuildTests(unittest.TestCase):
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

                    # Compile a strict /langversion:5 /warnaserror+ contract consumer against EplanApiRuntime.dll.
                    contract = out_dir / "StandardReportsContract.cs"
                    contract.write_text(
                        "using System.Collections.Generic;\n"
                        "using Eplan.EplApi.DataModel;\n"
                        "using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
                        "public static class StandardReportsContract {\n"
                        "    public static DocumentTypeManager.DocumentType[] Plan(D.StandardReportsConfig c) {\n"
                        "        return D.PlanRequiredReports(true, true, true, c);\n"
                        "    }\n"
                        "    public static D.ReportFormSpec[] Specs(D.StandardReportsConfig c) {\n"
                        "        return D.PlanReportFormSpecs(true, true, true, c);\n"
                        "    }\n"
                        "    public static string Resolve(DocumentTypeManager.DocumentType t, IEnumerable<string> p,\n"
                        "        IEnumerable<string> d, IDictionary<DocumentTypeManager.DocumentType, string> o, out string src) {\n"
                        "        return D.ResolveBestFormFile(t, p, d, o, out src);\n"
                        "    }\n"
                        "    public static D.StandardReportsResult Run(Project p, D.StandardReportsConfig c) {\n"
                        "        return D.EnsureStandardReports(p, c);\n"
                        "    }\n"
                        "}\n",
                        encoding="utf-8",
                    )
                    consumer = subprocess.run(
                        [str(CSC), "/nologo", "/noconfig", "/platform:x64", "/codepage:65001",
                         "/langversion:5", "/warnaserror+", "/nostdlib+", "/target:library",
                         f"/out:{out_dir / 'Contract.dll'}", *fw_refs, *ep_refs,
                         f"/reference:{out_dir / 'EplanApiRuntime.dll'}", str(contract)],
                        capture_output=True, text=True, errors="replace", timeout=60,
                    )
                    self.assertEqual(consumer.returncode, 0, f"{version} contract:\n{consumer.stdout}\n{consumer.stderr}")


if __name__ == "__main__":
    unittest.main()
