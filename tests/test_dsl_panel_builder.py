"""Offline flow-layout tests and EPLAN 2025/2027 SDK compilation tests for EplanSchematicDsl.PanelBuilder."""

import os
from pathlib import Path
import re
import subprocess
import tempfile
import unittest

from scripts import preflight_env


REPO = Path(__file__).resolve().parents[1]
KIT = REPO / "runtime" / "eplan-api-kit"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
FRAMEWORK = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319"


OFFLINE_STUBS = r"""
using System;
using System.Collections.Generic;
using System.Linq;

namespace Eplan.EplApi.Base
{
    public struct PointD
    {
        public PointD(double x, double y) : this() { X = x; Y = y; }
        public double X { get; set; }
        public double Y { get; set; }
    }

    public class BaseException : Exception
    {
        public BaseException() { }
        public BaseException(string message) : base(message) { }
    }

    public static class ISOCode
    {
        public enum Language { L___, L_en_US, L_zh_CN }
    }

    public sealed class MultiLangString
    {
        private readonly Dictionary<ISOCode.Language, string> map = new Dictionary<ISOCode.Language, string>();
        public void AddString(ISOCode.Language lang, string value) { map[lang] = value; }
        public string GetStringToDisplay(ISOCode.Language lang)
        {
            string val;
            return map.TryGetValue(lang, out val) ? val : "";
        }
        public override string ToString()
        {
            return map.Values.FirstOrDefault() ?? "";
        }
    }

    public static class PathMap
    {
        public static string SubstitutePath(string path) { return path ?? ""; }
    }

    public sealed class PropertyValue
    {
        public string TextValue;
        public double NumberValue;
        public bool IsEmpty { get { return String.IsNullOrEmpty(TextValue) && NumberValue == 0.0; } }
        public PropertyValue this[int index] { get { return this; } set { } }
        public MultiLangString ToMultiLangString()
        {
            var ml = new MultiLangString();
            if (!String.IsNullOrEmpty(TextValue)) ml.AddString(ISOCode.Language.L_zh_CN, TextValue);
            return ml;
        }
        public static implicit operator string(PropertyValue v) { return v == null ? "" : (v.TextValue ?? ""); }
        public static implicit operator double(PropertyValue v) { return v == null ? 0.0 : v.NumberValue; }
        public static implicit operator PropertyValue(string s) { return new PropertyValue { TextValue = s }; }
        public static implicit operator PropertyValue(double d) { return new PropertyValue { NumberValue = d }; }
        public static implicit operator PropertyValue(int d) { return new PropertyValue { NumberValue = d }; }
        public static implicit operator PropertyValue(MultiLangString s) { return new PropertyValue { TextValue = s == null ? "" : s.ToString() }; }
    }

    namespace Enums
    {
        public enum FunctionCategory { Undefined, ArticlePlacement, Terminal }
    }
}

namespace Eplan.EplApi.DataModel
{
    using Eplan.EplApi.Base;

    public sealed class ObjectIdentifier
    {
        private readonly string id;
        public ObjectIdentifier(string id) { this.id = id; }
        public override string ToString() { return id ?? ""; }
    }

    public static class DocumentTypeManager
    {
        public enum DocumentType { Undefined, Circuit, CircuitSingleLine, CircuitFluid, PanelLayout }
    }

    public sealed class PagePropertyList
    {
        public PropertyValue DESIGNATION_PLANT = new PropertyValue();
        public PropertyValue DESIGNATION_LOCATION = new PropertyValue();
        public PropertyValue PAGE_COUNTER = new PropertyValue();
        public PropertyValue PAGE_SCALE = new PropertyValue { NumberValue = 1.0 };
    }

    public sealed class PlotFrame
    {
        public PointD Size = new PointD(420.0, 297.0);
    }

    public class Placement
    {
        public bool IsValid = true;
        public bool IsPlaced = true;
        public ObjectIdentifier ObjectIdentifier = new ObjectIdentifier(Guid.NewGuid().ToString("N"));
        public PointD Location = new PointD(0, 0);
        public virtual PointD[] GetBoundingBox() { return new[] { new PointD(0, 0), new PointD(10, 10) }; }
        public void LockObject() { }
        public void Remove() { IsValid = false; }
    }

    public class Group : Placement
    {
        public Placement[] SubPlacements = new Placement[0];
    }

    public class Block : Placement
    {
        public Placement[] SubPlacements = new Placement[0];
    }

    public sealed class SymbolVariant
    {
        public string SymbolName = "";
    }

    public sealed class ArticleReference
    {
        public string PartNr;
        public string VariantNr;
    }

    public sealed class CannotAddArticleException : BaseException { }

    public sealed class FunctionProperties
    {
        public PropertyValue FUNC_TEXT = new PropertyValue();
        public PropertyValue FUNC_ARTICLE_PARTNR = new PropertyValue();
        public PropertyValue FUNC_ARTICLE_VARIANT = new PropertyValue();
        public PropertyValue FUNC_ARTICLE_COUNT = new PropertyValue();
        public PropertyValue FUNC_PINORTERMINALNUMBER = new PropertyValue();
        public PropertyValue FUNC_ARTICLEPLACEMENT_CAPTIONID = new PropertyValue();
    }

    public static class Properties
    {
        public static class Function
        {
            public static readonly int FUNC_ARTICLEPLACEMENT_CAPTIONID = 20450;
        }
    }

    public class Function : Placement
    {
        public string Name = "";
        public bool IsMainFunction = true;
        public bool IsTemplate = false;
        public SymbolVariant SymbolVariant = new SymbolVariant();
        public ArticleReference[] ArticleReferences = new ArticleReference[0];
        public FunctionProperties Properties = new FunctionProperties();
        public MasterData.FunctionDefinition FunctionDefinition;
        public Graphics.PropertyPlacement[] PropertyPlacements = new Graphics.PropertyPlacement[0];
        public void SwitchLocalPropertyPlacements(bool local) { }
        public void AddArticleReference(string partNr, string variant, int count) { }
    }

    public sealed class Page
    {
        public bool IsValid = true;
        public string Name = "";
        public Project Project;
        public DocumentTypeManager.DocumentType PageType = DocumentTypeManager.DocumentType.PanelLayout;
        public PagePropertyList Properties = new PagePropertyList();
        public PlotFrame PlotFrame = new PlotFrame();
        public double GridSize = 4.0;
        public Function[] Functions = new Function[0];
        public Placement[] AllFirstLevelPlacements = new Placement[0];
        public void Create(Project project, DocumentTypeManager.DocumentType type, PagePropertyList props) { Project = project; PageType = type; }
        public void Remove() { IsValid = false; }
    }

    public sealed class Project
    {
        public bool IsValid = true;
        public string ProjectDirectoryPath = "";
        public Page[] Pages = new Page[0];
    }

    namespace EObjects
    {
        public class Terminal : Function { public bool IsMainTerminal = true; }
        public class TerminalStrip : Function { }
        public class Cable : Function { }
        public class ConnectionDefinitionPoint : Function { }
        public class PlugStrip : Function { }
        public class Shield : Function { }
    }

    namespace MasterData
    {
        using Eplan.EplApi.Base;

        public sealed class ArticleProperties
        {
            public PropertyValue ARTICLE_GROUPSYMBOLMACRO = new PropertyValue();
            public PropertyValue ARTICLE_MACRO = new PropertyValue();
            public PropertyValue ARTICLE_WIDTH = new PropertyValue();
            public PropertyValue ARTICLE_HEIGHT = new PropertyValue();
            public PropertyValue ARTICLE_ORDERNR = new PropertyValue();
        }

        public sealed class Article
        {
            public string PartNr;
            public string VariantNr;
            public ArticleProperties Properties = new ArticleProperties();
            public bool LoadFromMasterdata() { return false; }
        }

        public sealed class FunctionDefinition
        {
            public Base.Enums.FunctionCategory FunctionCategory;
            public int Group;
            public int Id;
            public FunctionDefinition(Project project, Base.Enums.FunctionCategory category, int group, int id)
            {
                FunctionCategory = category;
                Group = group;
                Id = id;
            }
        }

        public sealed class WindowMacro : IDisposable
        {
            public static class Enums
            {
                public enum RepresentationType { MultiLine = 1, ArticlePlacement = 6 }
            }
            public Enums.RepresentationType RepresentationType = Enums.RepresentationType.ArticlePlacement;
            public Placement[] Objects = new Placement[0];
            public PointD Size = new PointD(0, 0);
            public void Open(string path, Project project, Enums.RepresentationType type, int variant, bool flag) { }
            public void Create(string path, Enums.RepresentationType type, int variant, Placement[] items, MultiLangString desc, PointD origin) { }
            public void Dispose() { }
        }
    }

    namespace Graphics
    {
        using Eplan.EplApi.Base;

        public sealed class Pen
        {
            public int LineEndType = 0;
            public Pen() { }
            public Pen(short color, short style, double scale, double width, int endType) { LineEndType = endType; }
        }

        public class GraphicalPlacement : Placement
        {
            public Pen Pen = new Pen();
        }

        public class TextBase : GraphicalPlacement
        {
            public enum JustificationType { TopLeft, MiddleRight, BottomCenter }
            public MultiLangString Contents = new MultiLangString();
            public double Height;
            public double Rotation;
            public bool IsVisible = true;
            public JustificationType Justification;
        }

        public sealed class Text : TextBase { }

        public sealed class PropertyPlacement : TextBase
        {
            public bool IsDocked;
            public void Create(Function owner, int propId) { }
        }

        public sealed class Rectangle : GraphicalPlacement
        {
            public void Create(Page page) { }
            public void SetArea(PointD a, PointD b) { }
        }

        public sealed class Line : GraphicalPlacement
        {
            public PointD StartPoint;
            public PointD EndPoint;
        }

        public sealed class PolyLine : GraphicalPlacement
        {
            public int NumberOfPoints { get { return 0; } }
            public PointD GetPointAt(int i) { return new PointD(0, 0); }
        }

        public sealed class Image : GraphicalPlacement
        {
            public string FileName = "";
            public PointD PhysicalDimension = new PointD(0, 0);
            public PointD GetPhysicalDimensionOfImage(string path) { return new PointD(0, 0); }
        }
    }
}

namespace EplanEngineering.Runtime
{
    using Eplan.EplApi.Base;
    using Eplan.EplApi.DataModel;
    using Eplan.EplApi.DataModel.MasterData;
    using G = Eplan.EplApi.DataModel.Graphics;

    public static partial class EplanSchematicDsl
    {
        public static Page CreatePage(Project project, string plant, string location, string counter, string title,
            DocumentTypeManager.DocumentType type = DocumentTypeManager.DocumentType.Circuit, string frame = null, double scale = 1)
        {
            return new Page { Project = project, Name = "=" + plant + "+" + location + "/" + counter, PageType = type };
        }
        public static Function AddPanelPlate(Page page, string fullTag, PointD bottomLeft, PointD topRight, string text = null)
        {
            return new Function { Name = fullTag };
        }
        public static G.Line AddDinRail(Page page, PointD start, double length) { return new G.Line(); }
        public static G.Rectangle AddWireDuct(Page page, PointD bottomLeft, PointD topRight, string label = "40×60", double labelHeight = 1.6)
        {
            return new G.Rectangle();
        }
        public static G.Text AddZoneLabel(Page page, string text, PointD anchor, double height = 1.6) { return new G.Text(); }
        internal static MultiLangString Localized(string value)
        {
            var ml = new MultiLangString();
            ml.AddString(ISOCode.Language.L_zh_CN, value);
            return ml;
        }
    }

    public static class EplanProjectCli
    {
        internal static void EnsurePanelLegendForm(Project project, string form) { }
        internal static Article[] SafeProjectArticles(Project project) { return new Article[0]; }
        public static Article GetOrCreateProjectArticle(Project project, string partNr, string variant = "1")
        {
            return new Article { PartNr = partNr, VariantNr = variant };
        }
        internal static bool HealthyPanelMacro(string path, IEnumerable<int> variants, Func<string, string> expand, string imgRoot) { return false; }
        internal static double[] VerifiedDrawingBounds(Page page) { return null; }
    }

    public static class EplanApiToolkit
    {
        public sealed class MacroOriginOffsetCache { }
        public sealed class DxfEntity
        {
            public string Type { get; set; }
            public PointD[] Points { get; set; }
            public double Radius { get; set; }
            public short ColorId { get; set; }
            public double LineWidth { get; set; }
        }
        public static IList<Placement> RenderDxfGeometry(Page page, IEnumerable<DxfEntity> entities, PointD offset, double scale)
        {
            return new List<Placement>();
        }
        public static Function PlaceAlignedArticle(Function panel, Page page, string partNr, string variant,
            int macroVariant, PointD initial, PointD target, bool alignToLeft, double tol,
            MacroOriginOffsetCache cache, string sha)
        {
            return new Function();
        }
        public static int CleanMacroMetadata(IEnumerable<Placement> placements, Predicate<G.TextBase> isMetadata,
            Predicate<G.Image> isUnusableImage = null) { return 0; }
        public static IList<G.Line> DashedRectC(Page page, PointD a, PointD b, short color, double width, double dash, double gap)
        {
            return new List<G.Line>();
        }
        public static void NumberPanelRows(Function panel, IEnumerable<Function> articles, double tol) { }
        public static void EmbedPanelLegend(Project project, Page page, Function panel, string formName, PointD position) { }
    }

    public static class EplanStandardGenerators
    {
        internal static void FitEmbeddedPanelLegends(Page page, string expectedPanel = null) { }
    }

    internal static class R05GateRules
    {
        internal static bool HasInteriorDetail(double left, double bottom, double right, double top,
            double x1, double y1, double x2, double y2)
        {
            const double tol = 0.01;
            if (x1 < left - tol || x2 > right + tol || y1 < bottom - tol || y2 > top + tol) return false;
            return (x1 > left + tol || x2 < right - tol || y1 > bottom + tol || y2 < top - tol) &&
                x2 > left + tol && x1 < right - tol && y2 > bottom + tol && y1 < top - tol;
        }
    }
}
"""


TEST_DRIVER = r"""
using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.DataModel;
using Dsl = EplanEngineering.Runtime.EplanSchematicDsl;

public static class PanelBuilderOfflineRunner
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("ASSERT FAILED: " + message);
    }

    static void Near(double actual, double expected, string label)
    {
        Check(Math.Abs(actual - expected) <= 1e-6,
            label + ": expected " + expected + ", got " + actual);
    }

    static void ExpectThrows<TException>(Action action, string label) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        throw new Exception("ASSERT FAILED: expected " + typeof(TException).Name + " for " + label);
    }

    static Dsl.PanelFootprintItem Dev(string tag, double w, double h, int group)
    {
        return new Dsl.PanelFootprintItem
        {
            DeviceTag = tag,
            ShortTag = tag.Contains("-") ? tag.Substring(tag.LastIndexOf('-') + 1) : tag,
            PartNumber = "PART-" + group,
            WidthMm = w,
            HeightMm = h,
            RowGroup = group,
            IsTerminal = false
        };
    }

    static Dsl.PanelFootprintItem Term(string stripTag, string desig, double w = 5.2, double h = 48.5)
    {
        return new Dsl.PanelFootprintItem
        {
            DeviceTag = stripTag + ":" + desig,
            ShortTag = (stripTag.Contains("-") ? stripTag.Substring(stripTag.LastIndexOf('-') + 1) : stripTag) + ":" + desig,
            PartNumber = "TERM-2.5",
            WidthMm = w,
            HeightMm = h,
            RowGroup = 4,
            IsTerminal = true,
            TerminalStripTag = stripTag,
            TerminalDesignation = desig
        };
    }

    static void AssertStrictPlateAndDuctClearance(
        Dsl.PlannedPanelPage page, double sideMargin, double topBottomMargin, double minClearance)
    {
        Check(Dsl.CountDuctDeviceIntersections(page) == 0,
            "Duct-device intersection count must be 0 on page " + page.PageIndex);
        Check(page.RailCenterYsMm.Count == page.Rows.Count, "Rail count matches row count");
        Check(page.DuctCenterYsMm.Count == Math.Max(0, page.Rows.Count - 1), "Duct count matches gaps");

        double halfDuct = page.DuctHeightMm / 2.0;
        for (int r = 0; r < page.Rows.Count; r++)
        {
            var row = page.Rows[r];
            Near(page.RailCenterYsMm[r], row.RailCenterYMm, "RailCenterY[" + r + "]");
            Check(row.TopYMm <= page.PlateHeightMm - topBottomMargin + 1e-6, "Row top within plate");
            Check(row.BottomYMm >= topBottomMargin - 1e-6, "Row bottom within plate");
            for (int i = 0; i < row.Placements.Count; i++)
            {
                var p = row.Placements[i];
                Check(p.LeftMm >= sideMargin - 1e-6, "Device left >= sideMargin");
                Check(p.RightMm <= page.PlateWidthMm - sideMargin + 1e-6, "Device right <= plateWidth - sideMargin");
                Check(p.BottomMm >= row.BottomYMm - 1e-6 && p.TopMm <= row.TopYMm + 1e-6, "Device within row height");
                for (int d = 0; d < page.DuctCenterYsMm.Count; d++)
                {
                    double ductBottom = page.DuctCenterYsMm[d] - halfDuct;
                    double ductTop = page.DuctCenterYsMm[d] + halfDuct;
                    bool strictlyAbove = p.BottomMm >= ductTop + minClearance / 2.0 - 1e-6;
                    bool strictlyBelow = p.TopMm <= ductBottom - minClearance / 2.0 + 1e-6;
                    Check(strictlyAbove || strictlyBelow,
                        "Device " + p.Item.DeviceTag + " violates duct clearance for duct " + d);
                }
            }
        }
    }

    static List<Dsl.PanelFootprintItem> BuildBaseCabinet(double switchW, double switchH)
    {
        var items = new List<Dsl.PanelFootprintItem>();
        items.Add(Dev("=P01+c01-20QF1", 36.0, 85.0, 0));
        items.Add(Dev("=P01+c01-20QF2", 36.0, 85.0, 0));
        items.Add(Dev("=P01+c01-20PS1", 40.0, 125.0, 1));
        items.Add(Dev("=P01+c01-50KM1", 45.0, 85.0, 1));
        items.Add(Dev("=P01+c01-110SW1", switchW, switchH, 2));
        items.Add(Dev("=P01+c01-120IO1", 25.0, 95.0, 2));
        items.Add(Dev("=P01+c01-200KA1", 15.5, 78.0, 3));
        items.Add(Dev("=P01+c01-200KA2", 15.5, 78.0, 3));
        for (int t = 1; t <= 6; t++) items.Add(Term("=P01+c01-10XT1", t.ToString()));
        for (int t = 1; t <= 4; t++) items.Add(Term("=P01+c01-20XT1", t.ToString()));
        return items;
    }

    static void Case01_SwitchSwapSiemensToPhoenix()
    {
        var siemensPages = Dsl.PlanPanelFlowRows(
            BuildBaseCabinet(45.0, 100.0), 600, 620, 18, 16, 12, 14, 24, 16, 30);
        var phoenixPages = Dsl.PlanPanelFlowRows(
            BuildBaseCabinet(22.5, 140.0), 600, 620, 18, 16, 12, 14, 24, 16, 30);

        Check(siemensPages.Count == 1, "Siemens layout fits on 1 page");
        Check(phoenixPages.Count == 1, "Phoenix narrow-tall layout still fits on 1 page");

        var sPage = siemensPages[0];
        var pPage = phoenixPages[0];
        AssertStrictPlateAndDuctClearance(sPage, 24, 16, 14);
        AssertStrictPlateAndDuctClearance(pPage, 24, 16, 14);

        Check(sPage.Rows.Count == 5 && pPage.Rows.Count == 5, "Both have 5 physical rows");
        Near(sPage.Rows[2].RowHeightMm, 100.0, "Siemens row 2 height");
        Near(pPage.Rows[2].RowHeightMm, 140.0, "Phoenix row 2 height automatically expands to 140 mm");

        double sGapAbove = sPage.RailCenterYsMm[1] - sPage.RailCenterYsMm[2];
        double pGapAbove = pPage.RailCenterYsMm[1] - pPage.RailCenterYsMm[2];
        Near(pGapAbove - sGapAbove, 20.0, "Rail pitch above row 2 expands by +20 mm");

        double sGapBelow = sPage.RailCenterYsMm[2] - sPage.RailCenterYsMm[3];
        double pGapBelow = pPage.RailCenterYsMm[2] - pPage.RailCenterYsMm[3];
        Near(pGapBelow - sGapBelow, 20.0, "Rail pitch below row 2 expands by +20 mm");

        Near(sPage.RailCenterYsMm[3] - pPage.RailCenterYsMm[3], 40.0, "Row 3 shifts down by 40 mm");
        Near(sPage.RailCenterYsMm[4] - pPage.RailCenterYsMm[4], 40.0, "Row 4 shifts down by 40 mm");

        // Adjacent IO module shifts left cleanly when 45 mm switch is replaced by 22.5 mm switch.
        var sIo = sPage.Rows[2].Placements[1];
        var pIo = pPage.Rows[2].Placements[1];
        Near(sIo.LeftMm - pIo.LeftMm, 22.5, "IO module shifts left by 22.5 mm");
    }

    static void Case02_HighPowerAutoWrap()
    {
        var items = new List<Dsl.PanelFootprintItem>
        {
            Dev("=P01+c01-10QF1", 54.0, 90.0, 0),
            Dev("=P01+c01-30VFD1", 180.0, 220.0, 1),
            Dev("=P01+c01-30VFD2", 180.0, 220.0, 1),
            Dev("=P01+c01-30VFD3", 180.0, 220.0, 1),
            Dev("=P01+c01-20PS1", 70.0, 125.0, 1)
        };
        var pages = Dsl.PlanPanelFlowRows(items, 600, 620, 18, 16, 12, 14, 24, 16, 30);
        // Usable width = 552 mm: 180 + 18 + 180 = 378 <= 552, adding 3rd VFD = 576 > 552 -> wraps!
        var allRows = pages.SelectMany(p => p.Rows).ToList();
        var group1Rows = allRows.Where(r => r.RowGroup == 1).ToList();
        Check(group1Rows.Count == 2, "High-power VFDs must wrap into 2 physical rows");
        Check(group1Rows[0].WrapIndex == 0 && group1Rows[0].Placements.Count == 2, "Wrap row 0 has 2 VFDs");
        Check(group1Rows[1].WrapIndex == 1 && group1Rows[1].Placements.Count == 2, "Wrap row 1 has 3rd VFD + PSU");
        Near(group1Rows[0].RowHeightMm, 220.0, "Wrap row 0 height");
        Near(group1Rows[1].RowHeightMm, 220.0, "Wrap row 1 height takes max(220, 125)");
        foreach (var p in pages)
            AssertStrictPlateAndDuctClearance(p, 24, 16, 14);
        Check(pages.Sum(p => p.TotalPlacementCount) == items.Count, "All 5 high-power items preserved");
    }

    static void Case03_HeightOverflowSplitsContinuationPages()
    {
        var items = new List<Dsl.PanelFootprintItem>
        {
            Dev("=P01+c01-10QF1", 54.0, 90.0, 0),
            Dev("=P01+c01-30VFD1", 190.0, 220.0, 1),
            Dev("=P01+c01-30VFD2", 190.0, 220.0, 1),
            Dev("=P01+c01-30VFD3", 190.0, 220.0, 1),
            Dev("=P01+c01-30VFD4", 190.0, 220.0, 1),
            Dev("=P01+c01-30VFD5", 190.0, 220.0, 1),
            Dev("=P01+c01-100PLC1", 70.0, 147.0, 2),
            Term("=P01+c01-10XT1", "1"),
            Term("=P01+c01-10XT1", "2")
        };
        var pages = Dsl.PlanPanelFlowRows(items, 600, 620, 18, 16, 12, 14, 24, 16, 40);
        Check(pages.Count >= 2, "Height overflow must split into /800 and /801+ pages");
        for (int i = 0; i < pages.Count; i++)
        {
            Check(pages[i].PageIndex == i, "Sequential PageIndex for /" + (800 + i));
            AssertStrictPlateAndDuctClearance(pages[i], 24, 16, 14);
            var nums = pages[i].Rows.SelectMany(r => r.Placements)
                .Where(pl => pl.IsLegendRepresentative).Select(pl => pl.LegendNumber).ToList();
            Check(nums.SequenceEqual(Enumerable.Range(1, pages[i].LegendRowCount)),
                "Per-page numbering must be contiguous 1..N");
        }
        Check(pages.Sum(p => p.TotalPlacementCount) == items.Count, "No items dropped across height split");
    }

    static void Case04_LegendRowOverflowSplitsContinuationPages()
    {
        // Compact devices fit easily in height on 1 plate, but exceed maxLegendRowsPerPage = 10.
        var items = new List<Dsl.PanelFootprintItem>();
        for (int i = 1; i <= 25; i++)
            items.Add(Dev("=P01+c01-200KA" + i, 20.0, 50.0, i <= 15 ? 2 : 3));

        var pages = Dsl.PlanPanelFlowRows(items, 600, 620, 10, 16, 12, 14, 24, 16, 10);
        Check(pages.Count >= 3, "25 legend rows with max 10/page must produce >= 3 pages (/800, /801, /802)");
        Check(pages.Sum(p => p.TotalPlacementCount) == 25, "All 25 items placed");
        Check(pages.Sum(p => p.LegendRowCount) == 25, "All 25 legend rows accounted for");
        for (int i = 0; i < pages.Count; i++)
        {
            Check(pages[i].PageIndex == i, "Sequential page index");
            Check(pages[i].LegendRowCount >= 1 && pages[i].LegendRowCount <= 10,
                "Page " + i + " legend count must stay <= 10, got " + pages[i].LegendRowCount);
            AssertStrictPlateAndDuctClearance(pages[i], 24, 16, 14);
            var nums = pages[i].Rows.SelectMany(r => r.Placements)
                .Where(pl => pl.IsLegendRepresentative).Select(pl => pl.LegendNumber).ToList();
            Check(nums.SequenceEqual(Enumerable.Range(1, pages[i].LegendRowCount)),
                "Legend numbers restart cleanly 1..N on page " + i);
        }
    }

    static void Case05_TerminalStripGroupingAndNumbering()
    {
        var items = new List<Dsl.PanelFootprintItem>
        {
            Dev("=P01+c01-20QF1", 36.0, 85.0, 0),
            Dev("=P01+c01-20QF2", 36.0, 85.0, 0),
            Dev("=P01+c01-20PS1", 40.0, 125.0, 1),
            Dev("=P01+c01-100PLC1", 70.0, 147.0, 2),
            Dev("=P01+c01-200KA1", 15.5, 78.0, 3),
            // Deliberately out-of-order terminal designations inside strip 10XT1 to verify sorting & grouping.
            Term("=P01+c01-10XT1", "3"),
            Term("=P01+c01-10XT1", "1"),
            Term("=P01+c01-10XT1", "2"),
            Term("=P01+c01-10XT1", "10"),
            Term("=P01+c01-10XT1", "PE"),
            Term("=P01+c01-20XT1", "1"),
            Term("=P01+c01-20XT1", "2"),
            Term("=P01+c01-20XT1", "3"),
            Term("=P01+c01-50XT1", "1"),
            Term("=P01+c01-50XT1", "2")
        };

        var groupedPages = Dsl.PlanPanelFlowRows(items, 600, 620, 18, 16, 12, 14, 24, 16, 30, true, 0, 2);
        Check(groupedPages.Count == 1, "Grouped layout fits on 1 page");
        var page = groupedPages[0];
        AssertStrictPlateAndDuctClearance(page, 24, 16, 14);
        Check(page.TotalPlacementCount == 15, "All 15 physical placements present");
        Check(page.LegendRowCount == 8, "5 devices + 3 grouped terminal strips = 8 legend rows");

        var allPlacements = page.Rows.SelectMany(r => r.Placements).ToList();
        var reps = allPlacements.Where(p => p.IsLegendRepresentative).ToList();
        Check(reps.Select(p => p.LegendNumber).SequenceEqual(Enumerable.Range(1, 8)),
            "Grouped representatives numbered strictly 1..8");

        var termRow = page.Rows.Single(r => r.RowGroup == 4);
        Check(termRow.Placements.Count == 10, "10 terminals on row 4");

        // Verify 10XT1 internal order (1, 2, 3, 10, PE), tight 0-gap contiguity, and 1 rep + 4 continuations.
        var xt1 = termRow.Placements.Take(5).ToList();
        Check(xt1.Select(p => p.Item.TerminalDesignation).SequenceEqual(new[] { "1", "2", "3", "10", "PE" }),
            "Strip 10XT1 sorted numerically then non-numeric");
        Check(xt1[0].IsLegendRepresentative && !xt1[0].IsContinuationOfStrip && xt1[0].LegendNumber == 6,
            "10XT1 representative gets legend number 6");
        for (int i = 1; i < xt1.Count; i++)
        {
            Check(!xt1[i].IsLegendRepresentative && xt1[i].IsContinuationOfStrip && xt1[i].LegendNumber == 0,
                "10XT1 member " + i + " is non-representative continuation with LegendNumber=0");
            Near(xt1[i].LeftMm, xt1[i - 1].RightMm, "Zero gap inside 10XT1");
            Near(xt1[i].CenterYMm, xt1[0].CenterYMm, "Same CenterY inside 10XT1");
        }

        // Verify stripGapMm (16 mm) between 10XT1 -> 20XT1 and 20XT1 -> 50XT1.
        Near(termRow.Placements[5].LeftMm - termRow.Placements[4].RightMm, 16.0, "Strip gap 10XT1->20XT1");
        Check(termRow.Placements[5].IsLegendRepresentative && termRow.Placements[5].LegendNumber == 7,
            "20XT1 representative gets legend number 7");
        Near(termRow.Placements[8].LeftMm - termRow.Placements[7].RightMm, 16.0, "Strip gap 20XT1->50XT1");
        Check(termRow.Placements[8].IsLegendRepresentative && termRow.Placements[8].LegendNumber == 8,
            "50XT1 representative gets legend number 8");

        // Verify ungrouped mode (groupTerminalStrips = false) numbers all 15 placements 1..15.
        var ungroupedPages = Dsl.PlanPanelFlowRows(items, 600, 620, 18, 16, 12, 14, 24, 16, 30, false, 0, 2);
        Check(ungroupedPages.Count == 1 && ungroupedPages[0].LegendRowCount == 15,
            "Ungrouped mode assigns 15 legend rows");
        var ungroupedNums = ungroupedPages[0].Rows.SelectMany(r => r.Placements)
            .Select(p => p.LegendNumber).ToList();
        Check(ungroupedNums.SequenceEqual(Enumerable.Range(1, 15)), "Ungrouped numbering is 1..15");

        // Verify alphabetic phase/motor terminal strips always sort N, PE, SH AFTER phase/signal terminals
        // so 50XT1 (U, V, W, PE) picks feed-through 'U' as the grouped legend representative rather than 'PE'!
        var alphaTerminals = new List<Dsl.PanelFootprintItem>
        {
            Term("=P01+c01-50XT1", "PE"),
            Term("=P01+c01-50XT1", "W"),
            Term("=P01+c01-50XT1", "SH"),
            Term("=P01+c01-50XT1", "N"),
            Term("=P01+c01-50XT1", "V"),
            Term("=P01+c01-50XT1", "U"),
            Term("=P01+c01-10XT1", "PE"),
            Term("=P01+c01-10XT1", "N"),
            Term("=P01+c01-10XT1", "L3"),
            Term("=P01+c01-10XT1", "L1"),
            Term("=P01+c01-10XT1", "L2")
        };
        var alphaPages = Dsl.PlanPanelFlowRows(alphaTerminals, 600, 620, 18, 16, 12, 14, 24, 16, 30, true, 0, 2);
        Check(alphaPages.Count == 1 && alphaPages[0].LegendRowCount == 2, "Two alphabetic terminal strips grouped");
        var alphaRow = alphaPages[0].Rows.Single();
        var xt10 = alphaRow.Placements.Where(p => p.Item.TerminalStripTag == "=P01+c01-10XT1").ToList();
        var xt50 = alphaRow.Placements.Where(p => p.Item.TerminalStripTag == "=P01+c01-50XT1").ToList();
        Check(xt10.Select(p => p.Item.TerminalDesignation).SequenceEqual(new[] { "L1", "L2", "L3", "N", "PE" }),
            "10XT1 must sort L1, L2, L3 before N and PE");
        Check(xt10[0].IsLegendRepresentative && xt10[0].Item.TerminalDesignation == "L1",
            "10XT1 representative must be L1");
        Check(xt50.Select(p => p.Item.TerminalDesignation).SequenceEqual(new[] { "U", "V", "W", "N", "PE", "SH" }),
            "50XT1 must sort U, V, W before N, PE, SH");
        Check(xt50[0].IsLegendRepresentative && xt50[0].Item.TerminalDesignation == "U",
            "50XT1 representative must be U (feed-through) rather than PE");
    }

    static void Case06_RejectCommonCabinetAndPages()
    {
        Check(Dsl.IsCommonCabinetDesignation("=COMMON"), "=COMMON detected");
        Check(Dsl.IsCommonCabinetDesignation("=COMMON+c01-"), "=COMMON+c01- detected");
        Check(Dsl.IsCommonCabinetDesignation("=common+C02"), "case-insensitive =common detected");
        Check(Dsl.IsCommonCabinetDesignation("=COMMON/800"), "=COMMON/800 detected");
        Check(Dsl.IsCommonCabinetDesignation("COMMON"), "bare COMMON detected");
        Check(!Dsl.IsCommonCabinetDesignation("=P01+c01-"), "valid cabinet not flagged");
        Check(!Dsl.IsCommonCabinetDesignation("=COMMON_AREA+c01-"), "prefix word boundary respected");

        ExpectThrows<ArgumentException>(() => Dsl.ValidateCabinetPrefix("=COMMON+c01-"), "Validate =COMMON+c01-");
        ExpectThrows<ArgumentException>(() => Dsl.ValidateCabinetPrefix("=common+C1"), "Validate =common+C1");
        ExpectThrows<ArgumentException>(() => Dsl.ValidateCabinetPrefix("COMMON"), "Validate COMMON");

        string[] rejected;
        ExpectThrows<ArgumentException>(() =>
            Dsl.DiscoverValidCabinetPrefixes(new[] { "=COMMON+c01-20QF1", "=COMMON+c01-20PS1" }, null, out rejected),
            "Auto-scan with only =COMMON throws");

        ExpectThrows<ArgumentException>(() =>
            Dsl.DiscoverValidCabinetPrefixes(new[] { "=P01+c01-20QF1" }, "=COMMON+c01-", out rejected),
            "Explicit =COMMON prefix throws");

        var valid = Dsl.DiscoverValidCabinetPrefixes(
            new[] { "=P01+c01-20QF1", "=P01+c02-10QF1", "=COMMON+c03-10QF1", "=P01+f01-50M1" },
            null,
            out rejected);
        Check(valid.SequenceEqual(new[] { "=P01+c01-", "=P01+c02-" }), "Valid +cXX cabinets discovered, +f01 ignored");
        Check(rejected.SequenceEqual(new[] { "=COMMON+c03-" }), "=COMMON+c03- recorded as rejected");

        var stubProject = new Project();
        ExpectThrows<ArgumentException>(() =>
            Dsl.BuildCabinetPanels(stubProject, new Dsl.CabinetPanelOptions { CabinetPrefix = "=COMMON+c01-" }),
            "BuildCabinetPanels rejects explicit =COMMON");

        var commonNamePage = new Page { Project = stubProject, Name = "=COMMON+c01/800" };
        ExpectThrows<ArgumentException>(() =>
            Dsl.BuildCabinetPanelPage(commonNamePage, new Function[0]),
            "BuildCabinetPanelPage rejects =COMMON page name");

        var commonPropPage = new Page { Project = stubProject, Name = "+c01/800" };
        commonPropPage.Properties.DESIGNATION_PLANT = "COMMON";
        ExpectThrows<ArgumentException>(() =>
            Dsl.BuildCabinetPanelPage(commonPropPage, new Function[0]),
            "BuildCabinetPanelPage rejects DESIGNATION_PLANT=COMMON");
    }

    static void Case07_DefaultsClassifierIoReserveAndValidation()
    {
        var opts = new Dsl.CabinetPanelOptions();
        Check(opts.Frame == "STANDARD_IEC_A4_LANDSCAPE", "Default frame");
        Check(opts.LegendForm == "STANDARD_PANEL_4COL", "Default legend form");
        Near(opts.PlateWidthMm, 600.0, "PlateWidthMm");
        Near(opts.PlateHeightMm, 620.0, "PlateHeightMm");
        Near(opts.ShellWidthMm, 700.0, "ShellWidthMm");
        Near(opts.ShellHeightMm, 700.0, "ShellHeightMm");
        Check(opts.StartPageNumber == 800, "StartPageNumber");
        Near(opts.DuctHeightMm, 12.0, "DuctHeightMm");
        Near(opts.MinDuctClearanceMm, 14.0, "MinDuctClearanceMm");
        Near(opts.DeviceGapMm, 18.0, "DeviceGapMm");
        Near(opts.TerminalStripGapMm, 16.0, "TerminalStripGapMm");
        Check(opts.GroupTerminalStrips, "GroupTerminalStrips default true");
        Check(opts.IncludeIoReserve, "IncludeIoReserve default true");
        Near(opts.IoReserveWidthMm, 88.0, "IoReserveWidthMm");
        Check(opts.ZoneLabels != null && opts.ZoneLabels.Length == 5, "Default 5 ZoneLabels");

        Check(Dsl.ClassifyPanelDeviceRow("=P01+c01-20QF1", false) == 0, "QF -> 0");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+c01-10QS1", false) == 0, "QS -> 0");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+c01-20PS1", false) == 1, "PS -> 1");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+c01-30VFD1", false) == 1, "VFD -> 1");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+c01-40SD1", false) == 1, "SD -> 1");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+c01-50KM1", false) == 1, "KM -> 1");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+c01-100PLC1", false) == 2, "PLC -> 2");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+c01-110SW1", false) == 2, "SW -> 2");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+c01-120IO1", false) == 2, "IO -> 2");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+c01-200KA1", false) == 3, "KA -> 3");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+c01-10QF1:1", true) == 4, "Terminal always -> 4");

        // I/O reserve inline placement on row 2.
        var ioInline = Dsl.PlanPanelFlowRows(BuildBaseCabinet(45.0, 100.0), 600, 620, 18, 16, 12, 14, 24, 16, 30, true, 88.0, 2);
        Check(ioInline.Count == 1 && ioInline[0].Rows[2].HasIoReserve, "I/O reserve placed inline on row 2");
        Near(ioInline[0].Rows[2].IoReserveWidthMm, 88.0, "I/O reserve width");
        AssertStrictPlateAndDuctClearance(ioInline[0], 24, 16, 14);

        // Input validation guards.
        ExpectThrows<ArgumentException>(() =>
            Dsl.PlanPanelFlowRows(new[] { Dev("=P01+c01-BIG1", 600.0, 100.0, 1) }, 600, 620, 18, 16, 12, 14, 24, 16, 10),
            "Device wider than usable plate width throws");
        ExpectThrows<ArgumentException>(() =>
            Dsl.PlanPanelFlowRows(new[] { Dev("=P01+c01-TALL1", 100.0, 600.0, 1) }, 600, 620, 18, 16, 12, 14, 24, 16, 10),
            "Device taller than usable plate height throws");
        ExpectThrows<ArgumentOutOfRangeException>(() =>
            Dsl.PlanPanelFlowRows(new Dsl.PanelFootprintItem[0], 600, 620, 18, 16, 12, 14, 24, 16, 0),
            "maxLegendRowsPerPage <= 0 throws");
    }

    public static int Main(string[] args)
    {
        try
        {
            string test = args.Length > 0 ? args[0] : "all";
            if (test == "all" || test == "case01") Case01_SwitchSwapSiemensToPhoenix();
            if (test == "all" || test == "case02") Case02_HighPowerAutoWrap();
            if (test == "all" || test == "case03") Case03_HeightOverflowSplitsContinuationPages();
            if (test == "all" || test == "case04") Case04_LegendRowOverflowSplitsContinuationPages();
            if (test == "all" || test == "case05") Case05_TerminalStripGroupingAndNumbering();
            if (test == "all" || test == "case06") Case06_RejectCommonCabinetAndPages();
            if (test == "all" || test == "case07") Case07_DefaultsClassifierIoReserveAndValidation();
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


SDK_CONTRACT = r"""
using System.Collections.Generic;
using Eplan.EplApi.DataModel;
using D = EplanEngineering.Runtime.EplanSchematicDsl;

public static class PanelBuilderApiContract
{
    public static D.CabinetPanelOptions DefaultOptions()
    {
        return new D.CabinetPanelOptions
        {
            Frame = "STANDARD_IEC_A4_LANDSCAPE",
            LegendForm = "STANDARD_PANEL_4COL",
            MacroDirectory = null,
            PlateWidthMm = 600,
            PlateHeightMm = 620,
            ShellWidthMm = 700,
            ShellHeightMm = 700,
            StartPageNumber = 800,
            DuctHeightMm = 12,
            MinDuctClearanceMm = 14,
            DeviceGapMm = 18,
            TerminalStripGapMm = 16,
            GroupTerminalStrips = true,
            IncludeIoReserve = true,
            IoReserveWidthMm = 88,
            RowClassifier = null,
            ZoneLabels = new[] { "A", "B", "C", "D", "E" },
            Descriptions = new Dictionary<string, string>(),
            CabinetPrefix = null
        };
    }

    public static IList<D.PlannedPanelPage> Plan(IList<D.PanelFootprintItem> items)
    {
        return D.PlanPanelFlowRows(items, 600, 620, 18, 16, 12, 14, 24, 16, 30);
    }

    public static int Intersections(D.PlannedPanelPage page)
    {
        return D.CountDuctDeviceIntersections(page);
    }

    public static D.CabinetPanelResult BuildAll(Project project, D.CabinetPanelOptions options)
    {
        return D.BuildCabinetPanels(project, options);
    }

    public static D.CabinetPanelPageSummary BuildOne(Page page, IEnumerable<Function> devices, D.CabinetPanelOptions options)
    {
        return D.BuildCabinetPanelPage(page, devices, options);
    }
}
"""


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class PanelBuilderFlowTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls._tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls._tmp.cleanup)
        folder = Path(cls._tmp.name)
        stubs_cs = folder / "Stubs.cs"
        driver_cs = folder / "Driver.cs"
        cls.exe = folder / "PanelBuilderOfflineTests.exe"
        stubs_cs.write_text(OFFLINE_STUBS, encoding="utf-8")
        driver_cs.write_text(TEST_DRIVER, encoding="utf-8")
        cmd = [
            str(CSC),
            "/nologo",
            "/langversion:5",
            "/warnaserror+",
            "/codepage:65001",
            "/target:exe",
            f"/out:{cls.exe}",
            str(stubs_cs),
            str(KIT / "EplanSchematicDsl.Layout.cs"),
            str(KIT / "EplanSchematicDsl.PanelBuilder.cs"),
            str(driver_cs),
        ]
        result = subprocess.run(
            cmd, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=60
        )
        if result.returncode != 0:
            raise AssertionError(f"Offline C# 5 compile failed:\n{result.stdout}\n{result.stderr}")

    def run_case(self, case_name):
        result = subprocess.run(
            [str(self.exe), case_name],
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_01_switch_swap_siemens_to_phoenix_expands_rail_and_zero_duct_intersections(self):
        self.run_case("case01")

    def test_02_high_power_devices_trigger_horizontal_auto_wrap(self):
        self.run_case("case02")

    def test_03_plate_height_overflow_splits_continuation_pages(self):
        self.run_case("case03")

    def test_04_legend_row_overflow_splits_continuation_pages(self):
        self.run_case("case04")

    def test_05_terminal_strips_grouped_contiguous_and_numbered_1_to_N(self):
        self.run_case("case05")

    def test_06_rejects_common_cabinet_and_common_pages(self):
        self.run_case("case06")

    def test_07_defaults_classifier_io_reserve_and_validation(self):
        self.run_case("case07")


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class PanelBuilderSdkCompileTests(unittest.TestCase):
    def _kit_sources(self):
        panel_builder = KIT / "EplanSchematicDsl.PanelBuilder.cs"
        selected = {p.resolve() for p in KIT.glob("*.cs") if p.name != "EplanApiLauncher.cs"}
        selected.add(panel_builder.resolve())
        return sorted(selected, key=lambda p: p.name)

    def test_08_compile_against_eplan_2025_and_2027_zero_errors_zero_warnings(self):
        hints = preflight_env.registry_paths()
        roots = preflight_env.installation_roots(hints)
        sources = self._kit_sources()
        framework_refs = [
            f"/reference:{FRAMEWORK / (name + '.dll')}"
            for name in ("mscorlib", "System", "System.Core", "System.Web.Extensions", "System.Xml")
        ]
        for year in ("2025", "2027"):
            with self.subTest(year=year):
                candidates = preflight_env.find_platforms(year, hints, roots)
                if not candidates:
                    self.skipTest(f"No local EPLAN {year} platform assemblies")
                version, platform_bin = candidates[0]
                eplan_refs = [
                    f"/reference:{platform_bin / ('Eplan.EplApi.' + name + '.dll')}"
                    for name in ("Baseu", "DataModelu", "Systemu", "HEServicesu", "MasterDatau", "AFu")
                ]
                with tempfile.TemporaryDirectory() as tmp:
                    out_dir = Path(tmp)
                    runtime_dll = out_dir / "EplanApiRuntime.dll"
                    cmd = [
                        str(CSC),
                        "/nologo",
                        "/noconfig",
                        "/platform:x64",
                        "/codepage:65001",
                        "/optimize+",
                        "/debug-",
                        "/langversion:5",
                        "/warnaserror+",
                        "/nostdlib+",
                        *framework_refs,
                        *eplan_refs,
                        "/target:library",
                        f"/out:{runtime_dll}",
                        *(str(p) for p in sources),
                    ]
                    res = subprocess.run(
                        cmd, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=90
                    )
                    log = res.stdout + res.stderr
                    self.assertEqual(res.returncode, 0, f"{version}: {log}")
                    self.assertNotRegex(log, r"\bCS\d{4,}\s*:", f"{version}: {log}")
                    self.assertGreater(runtime_dll.stat().st_size, 0)

                    contract_cs = out_dir / "Contract.cs"
                    contract_dll = out_dir / "Contract.dll"
                    contract_cs.write_text(SDK_CONTRACT, encoding="utf-8")
                    contract_cmd = [
                        str(CSC),
                        "/nologo",
                        "/noconfig",
                        "/platform:x64",
                        "/codepage:65001",
                        "/langversion:5",
                        "/warnaserror+",
                        "/nostdlib+",
                        *framework_refs,
                        *eplan_refs,
                        f"/reference:{runtime_dll}",
                        "/target:library",
                        f"/out:{contract_dll}",
                        str(contract_cs),
                    ]
                    cres = subprocess.run(
                        contract_cmd, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=60
                    )
                    clog = cres.stdout + cres.stderr
                    self.assertEqual(cres.returncode, 0, f"{version} contract: {clog}")
                    self.assertNotRegex(clog, r"\bCS\d{4,}\s*:", f"{version} contract: {clog}")


if __name__ == "__main__":
    unittest.main()
