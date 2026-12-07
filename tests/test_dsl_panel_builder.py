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
        public override string ToString()
        {
            if (!String.IsNullOrEmpty(TextValue)) return TextValue;
            return NumberValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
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
        public PointD[] Bounds;
        public virtual PointD[] GetBoundingBox()
        {
            if (Bounds != null) return Bounds;
            return new[] { new PointD(0, 0), new PointD(10, 10) };
        }
        public void LockObject() { }
        public void Move(PointD delta)
        {
            Location = new PointD(Location.X + delta.X, Location.Y + delta.Y);
            if (Bounds != null)
            {
                for (int i = 0; i < Bounds.Length; i++)
                    Bounds[i] = new PointD(Bounds[i].X + delta.X, Bounds[i].Y + delta.Y);
            }
        }
        public void Remove() { IsValid = false; }
    }

    public class Group : Placement
    {
        public Placement[] SubPlacements = new Placement[0];
    }

    public class ReportBlockReference : Group { }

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
        public readonly List<Graphics.PropertyPlacement> PropertyPlacementsList = new List<Graphics.PropertyPlacement>();
        public Graphics.PropertyPlacement[] PropertyPlacements { get { return PropertyPlacementsList.Where(p => p.IsValid).ToArray(); } }
        public void SwitchLocalPropertyPlacements(bool local) { }
        public void AddArticleReference(string partNr, string variant, int count)
        {
            var list = ArticleReferences.ToList();
            list.Add(new ArticleReference { PartNr = partNr, VariantNr = variant });
            ArticleReferences = list.ToArray();
        }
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
        public readonly List<Function> FunctionsList = new List<Function>();
        public readonly List<Placement> PlacementsList = new List<Placement>();
        public readonly List<Graphics.Line> Lines = new List<Graphics.Line>();
        public readonly List<Graphics.Rectangle> Rectangles = new List<Graphics.Rectangle>();
        public readonly List<Graphics.Text> ZoneLabels = new List<Graphics.Text>();
        public Function[] Functions { get { return FunctionsList.Where(f => f.IsValid).ToArray(); } }
        public Placement[] AllFirstLevelPlacements { get { return PlacementsList.Where(p => p.IsValid).ToArray(); } }
        public void Create(Project project, DocumentTypeManager.DocumentType type, PagePropertyList props) { Project = project; PageType = type; }
        public void Remove() { IsValid = false; }
    }

    public sealed class Project
    {
        public bool IsValid = true;
        public string ProjectDirectoryPath = "";
        public double[] VerifiedBoundsOverride;
        public readonly List<Page> PagesList = new List<Page>();
        public Page[] Pages { get { return PagesList.Where(p => p.IsValid).ToArray(); } set { PagesList.Clear(); if (value != null) PagesList.AddRange(value); } }
        public readonly Dictionary<string, MasterData.Article> ArticlesMap = new Dictionary<string, MasterData.Article>(StringComparer.OrdinalIgnoreCase);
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
            public void Open(string path, Project project, Enums.RepresentationType type, int variant, bool flag)
            {
                RepresentationType = type;
                double w = 36.0, h = 85.0;
                if (System.IO.File.Exists(path))
                {
                    string text = System.IO.File.ReadAllText(path);
                    var mw = System.Text.RegularExpressions.Regex.Match(text, "MacroW=\"([0-9.]+)\"");
                    var mh = System.Text.RegularExpressions.Regex.Match(text, "MacroH=\"([0-9.]+)\"");
                    if (mw.Success) double.TryParse(mw.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out w);
                    if (mh.Success) double.TryParse(mh.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out h);
                }
                Size = new PointD(w, h);
                var outer = new Graphics.Rectangle { Bounds = new[] { new PointD(0, 0), new PointD(w, h) } };
                var inner1 = new Graphics.Rectangle { Bounds = new[] { new PointD(w * 0.2, h * 0.2), new PointD(w * 0.8, h * 0.8) } };
                var inner2 = new Graphics.Rectangle { Bounds = new[] { new PointD(w * 0.3, h * 0.3), new PointD(w * 0.7, h * 0.7) } };
                Objects = new Placement[] { outer, inner1, inner2 };
            }
            public void Create(string path, Enums.RepresentationType type, int variant, Placement[] items, MultiLangString desc, PointD origin)
            {
                double maxX = 36.0, maxY = 85.0;
                if (items != null && items.Length > 0)
                {
                    maxX = items.SelectMany(i => i.GetBoundingBox()).Max(p => p.X);
                    maxY = items.SelectMany(i => i.GetBoundingBox()).Max(p => p.Y);
                }
                string xml = String.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?><EplanPxfRoot Source=\"test\" SourceProject=\"test\"><MacroVariant MacroW=\"{0:R}\" MacroH=\"{1:R}\"><O4><O30 A414=\"1\" /></O4></MacroVariant></EplanPxfRoot>",
                    maxX, maxY);
                System.IO.File.WriteAllText(path, xml);
            }
            public void Dispose() { }
        }
    }

    namespace Graphics
    {
        using Eplan.EplApi.Base;

        public sealed class Pen
        {
            public short ColorId;
            public short StyleId;
            public double Width;
            public int LineEndType = 0;
            public Pen() { }
            public Pen(short color, short style, double scale, double width, int endType)
            {
                ColorId = color;
                StyleId = style;
                Width = width;
                LineEndType = endType;
            }
        }

        public class GraphicalPlacement : Placement
        {
            public Pen Pen = new Pen();
        }

        public class TextBase : GraphicalPlacement
        {
            public enum JustificationType { TopLeft, TopCenter, TopRight, BottomLeft, BottomCenter, BottomRight, MiddleLeft, MiddleCenter, MiddleRight }
            public MultiLangString Contents = new MultiLangString();
            public double Height;
            public double Rotation;
            public bool IsVisible = true;
            public short TextColorId;
            public JustificationType Justification;
        }

        public sealed class Text : TextBase { }

        public sealed class PropertyPlacement : TextBase
        {
            public bool IsDocked;
            public int PropertyId;
            public void Create(Function owner, int propId)
            {
                PropertyId = propId;
                owner.PropertyPlacementsList.Add(this);
            }
        }

        public sealed class Rectangle : GraphicalPlacement
        {
            public PointD BottomLeft;
            public PointD TopRight;
            public void Create(Page page) { page.Rectangles.Add(this); page.PlacementsList.Add(this); }
            public void SetArea(PointD a, PointD b)
            {
                BottomLeft = a;
                TopRight = b;
                Bounds = new[] { a, b };
            }
        }

        public sealed class Line : GraphicalPlacement
        {
            public PointD StartPoint;
            public PointD EndPoint;
            public void Create(Page page, PointD start, PointD end)
            {
                StartPoint = start;
                EndPoint = end;
                Bounds = new[] { start, end };
                page.Lines.Add(this);
                page.PlacementsList.Add(this);
            }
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
            var page = new Page { Project = project, Name = "=" + plant + "+" + location + "/" + counter, PageType = type };
            page.Properties.DESIGNATION_PLANT = plant;
            page.Properties.DESIGNATION_LOCATION = location;
            page.Properties.PAGE_COUNTER = counter;
            page.Properties.PAGE_SCALE = scale;
            project.PagesList.Add(page);
            return page;
        }
        public static Function AddPanelPlate(Page page, string fullTag, PointD bottomLeft, PointD topRight, string text = null)
        {
            var fn = new Function { Name = fullTag, Location = bottomLeft, Bounds = new[] { bottomLeft, topRight } };
            // Seed default tiny unscaled 20010 placement on PAN to verify corner speck cleanup.
            fn.PropertyPlacementsList.Add(new G.PropertyPlacement
            {
                PropertyId = 20010,
                Location = new PointD(0.0, 0.0),
                IsDocked = true,
                IsVisible = true,
                Height = 2.0
            });
            page.FunctionsList.Add(fn);
            page.PlacementsList.Add(fn);
            return fn;
        }
        public static G.Line AddDinRail(Page page, PointD start, double length)
        {
            var line = new G.Line();
            line.Create(page, start, new PointD(start.X + length, start.Y));
            return line;
        }
        public static G.Rectangle AddWireDuct(Page page, PointD bottomLeft, PointD topRight, string label = "40×60", double labelHeight = 1.6)
        {
            var rect = new G.Rectangle();
            rect.Create(page);
            rect.SetArea(bottomLeft, topRight);
            rect.Pen = new G.Pen(7, 0, 1, 0.18, 0);
            return rect;
        }
        public static G.Text AddZoneLabel(Page page, string text, PointD anchor, double height = 1.6)
        {
            var lbl = new G.Text { Contents = Localized(text), Location = anchor, Height = height };
            page.ZoneLabels.Add(lbl);
            page.PlacementsList.Add(lbl);
            return lbl;
        }
        internal static MultiLangString Localized(string value)
        {
            var ml = new MultiLangString();
            ml.AddString(ISOCode.Language.L_zh_CN, value);
            return ml;
        }
        internal static bool IsWideCjkChar(char ch)
        {
            return (ch >= 0x2E80 && ch <= 0x9FFF) ||
                (ch >= 0xF900 && ch <= 0xFAFF) ||
                (ch >= 0xFE30 && ch <= 0xFE6F) ||
                (ch >= 0xFF00 && ch <= 0xFF60) ||
                (ch >= 0xFFE0 && ch <= 0xFFE6) ||
                (ch >= 0xAC00 && ch <= 0xD7AF);
        }
        internal static double EstimateTextWidthMm(string text, double heightMm)
        {
            if (String.IsNullOrEmpty(text) || !(heightMm > 0) || Double.IsInfinity(heightMm))
                return 0.0;
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            double maxWidth = 0.0;
            double current = 0.0;
            for (int i = 0; i < normalized.Length; i++)
            {
                char ch = normalized[i];
                if (ch == '\n')
                {
                    if (current > maxWidth) maxWidth = current;
                    current = 0.0;
                }
                else
                {
                    current += IsWideCjkChar(ch) ? (1.45 * heightMm) : (0.78 * heightMm);
                }
            }
            if (current > maxWidth) maxWidth = current;
            return maxWidth;
        }
        internal static string FitTextToSingleLineWidth(string text, double maxMm, double fontHeightMm)
        {
            if (String.IsNullOrWhiteSpace(text)) return text ?? "";
            string norm = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            var sb = new System.Text.StringBuilder(norm.Length);
            bool prevSpace = false;
            for (int i = 0; i < norm.Length; i++)
            {
                char ch = norm[i];
                if (ch == '\n' || ch == '\t')
                {
                    bool prevCjk = sb.Length > 0 && IsWideCjkChar(sb[sb.Length - 1]);
                    int nextIdx = i + 1;
                    while (nextIdx < norm.Length && Char.IsWhiteSpace(norm[nextIdx])) nextIdx++;
                    bool nextCjk = nextIdx < norm.Length && IsWideCjkChar(norm[nextIdx]);
                    if (prevCjk && nextCjk)
                    {
                        prevSpace = false;
                    }
                    else if (!prevSpace && sb.Length > 0 && nextIdx < norm.Length)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                }
                else if (Char.IsWhiteSpace(ch))
                {
                    if (!prevSpace && sb.Length > 0)
                    {
                        sb.Append(' ');
                        prevSpace = true;
                    }
                }
                else
                {
                    sb.Append(ch);
                    prevSpace = false;
                }
            }
            string singleLine = sb.ToString().Trim();
            if (!(maxMm > 0.0) || Double.IsInfinity(maxMm) || !(fontHeightMm > 0.0) || Double.IsInfinity(fontHeightMm))
                return singleLine;
            if (EstimateTextWidthMm(singleLine, fontHeightMm) <= maxMm)
                return singleLine;
            double ellipsisW = Math.Max(EstimateTextWidthMm("…", fontHeightMm), 1.45 * fontHeightMm);
            double budget = maxMm - ellipsisW;
            if (budget <= 0.0) return "…";
            double acc = 0.0;
            int cut = 0;
            for (int i = 0; i < singleLine.Length; i++)
            {
                double cw = IsWideCjkChar(singleLine[i]) ? (1.45 * fontHeightMm) : (0.78 * fontHeightMm);
                if (acc + cw > budget) break;
                acc += cw;
                cut = i + 1;
            }
            if (cut <= 0) return "…";
            string prefix = singleLine.Substring(0, cut).TrimEnd(' ', '\t', '（', '(', '【', '[', '·', '-', '/', '、', '，', ',');
            if (prefix.Length == 0) prefix = singleLine.Substring(0, cut).TrimEnd();
            return prefix + "…";
        }
    }

    public static class EplanProjectCli
    {
        internal static void EnsurePanelLegendForm(Project project, string form) { }
        internal static Article[] SafeProjectArticles(Project project) { return project.ArticlesMap.Values.ToArray(); }
        public static Article GetOrCreateProjectArticle(Project project, string partNr, string variant = "1")
        {
            string key = partNr + "|" + variant;
            Article art;
            if (!project.ArticlesMap.TryGetValue(key, out art))
            {
                art = new Article { PartNr = partNr, VariantNr = variant };
                project.ArticlesMap[key] = art;
            }
            return art;
        }
        internal static bool HealthyPanelMacro(string path, IEnumerable<int> variants, Func<string, string> expand, string imgRoot)
        {
            return !String.IsNullOrWhiteSpace(path) && System.IO.File.Exists(path);
        }
        internal static double[] VerifiedDrawingBounds(Page page) { return page == null || page.Project == null ? null : page.Project.VerifiedBoundsOverride; }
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
            var list = new List<Placement>();
            foreach (var e in entities)
            {
                var pts = e.Points.Select(p => new PointD(offset.X + p.X * scale, offset.Y + p.Y * scale)).ToArray();
                list.Add(new Placement { Location = pts[0], Bounds = new[] { new PointD(pts.Min(p => p.X), pts.Min(p => p.Y)), new PointD(pts.Max(p => p.X), pts.Max(p => p.Y)) } });
            }
            return list;
        }
        public static Function PlaceAlignedArticle(Function panel, Page page, string partNr, string variant,
            int macroVariant, PointD initial, PointD target, bool alignToLeft, double tol,
            MacroOriginOffsetCache cache, string sha)
        {
            var art = EplanProjectCli.GetOrCreateProjectArticle(page.Project, partNr, variant);
            double w = (double)art.Properties.ARTICLE_WIDTH;
            double h = (double)art.Properties.ARTICLE_HEIGHT;
            if (w <= 0) w = 36.0;
            if (h <= 0) h = 85.0;
            double left = alignToLeft ? target.X : target.X - w / 2.0;
            double bottom = target.Y - h / 2.0;
            var fn = new Function
            {
                Location = target,
                Bounds = new[] { new PointD(left, bottom), new PointD(left + w, bottom + h) }
            };
            fn.AddArticleReference(partNr, variant, 1);
            page.FunctionsList.Add(fn);
            page.PlacementsList.Add(fn);
            return fn;
        }
        public static int CleanMacroMetadata(IEnumerable<Placement> placements, Predicate<G.TextBase> isMetadata,
            Predicate<G.Image> isUnusableImage = null) { return 0; }
        public static IList<G.Line> DashedRectC(Page page, PointD a, PointD b, short color, double width, double dash, double gap)
        {
            return new List<G.Line>();
        }
        public static void NumberPanelRows(Function panel, IEnumerable<Function> articles, double tol) { }
        public static void EmbedPanelLegend(Project project, Page page, Function panel, string formName, PointD position)
        {
            double s = page.Properties.PAGE_SCALE;
            if (s <= 0.0) s = 1.0;
            // Simulate STANDARD_PANEL_4COL geometry (x = +12..+172 mm, y = -40..+10 mm paper).
            var legendStub = new ReportBlockReference
            {
                Location = position,
                Bounds = new[]
                {
                    new PointD(position.X + 12.0 * s, position.Y - 40.0 * s),
                    new PointD(position.X + 172.0 * s, position.Y + 10.0 * s)
                }
            };
            page.PlacementsList.Add(legendStub);
        }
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
        Check(!opts.AllowProceduralFallback, "AllowProceduralFallback must default to false");
        Check(opts.DrawR05DuctDiagonals, "DrawR05DuctDiagonals must default to true");
        Check(opts.DrawDinRails, "DrawDinRails must default to true");
        Check(opts.AlternateDenseItemNumbers, "AlternateDenseItemNumbers must default to true");
        Check(opts.SheetHeaderText == null, "SheetHeaderText defaults to null");
        Check(opts.DuctSpecLabel == "线槽 40×60", "DuctSpecLabel default mismatch");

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

    static void Case08_HardNoSilentFallbackGateAndR05Visuals()
    {
        // Pure alternating item-number helper tests.
        var denseFlags = Dsl.ComputeAlternatingPanelCaptionFlags(
            new[] { 50.0, 100.0, 125.0, 150.0, 175.0, 230.0 },
            new[] { 45.0, 15.8, 15.8, 15.8, 15.8, 15.8 },
            new[] { false, false, false, false, false, false },
            true);
        Check(denseFlags.SequenceEqual(new[] { false, false, true, false, true, false }),
            "Dense narrow non-terminal relays (< 32 mm pitch) must alternate above/below");

        var termFlags = Dsl.ComputeAlternatingPanelCaptionFlags(
            new[] { 100.0, 105.2, 110.4 },
            new[] { 5.2, 5.2, 5.2 },
            new[] { true, true, true },
            true);
        Check(termFlags.All(f => !f), "Terminals must never alternate below");

        var disabledFlags = Dsl.ComputeAlternatingPanelCaptionFlags(
            new[] { 100.0, 125.0, 150.0 },
            new[] { 15.8, 15.8, 15.8 },
            new[] { false, false, false },
            false);
        Check(disabledFlags.All(f => !f), "AlternateDenseItemNumbers=false keeps all captions above");

        string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "panel-r05-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(tempDir);
        try
        {
            var project = new Project { ProjectDirectoryPath = tempDir };
            var schPage = Dsl.CreatePage(project, "LINE01", "c01", "10", "Power & Relays", DocumentTypeManager.DocumentType.Circuit);

            Action<string, string, double, double, bool> addDev = (tag, partNr, w, h, isTerm) =>
            {
                Function fn = isTerm ? (Function)new Eplan.EplApi.DataModel.EObjects.Terminal { IsMainTerminal = true } : new Function();
                fn.Name = tag;
                fn.IsMainFunction = true;
                fn.AddArticleReference(partNr, "1", 1);
                schPage.FunctionsList.Add(fn);
                var art = EplanEngineering.Runtime.EplanProjectCli.GetOrCreateProjectArticle(project, partNr, "1");
                art.Properties.ARTICLE_WIDTH = w;
                art.Properties.ARTICLE_HEIGHT = h;
            };

            addDev("=LINE01+c01-10QF1", "MCB-2P-16A", 36.0, 85.0, false);
            addDev("=LINE01+c01-200KA1", "RELAY-15MM", 15.8, 78.0, false);
            addDev("=LINE01+c01-200KA2", "RELAY-15MM", 15.8, 78.0, false);
            addDev("=LINE01+c01-200KA3", "RELAY-15MM", 15.8, 78.0, false);
            addDev("=LINE01+c01-10XT1:1", "TERM-5MM", 5.2, 48.5, true);
            addDev("=LINE01+c01-10XT1:2", "TERM-5MM", 5.2, 48.5, true);

            // 1. Default AllowProceduralFallback=false MUST refuse missing vendor macros and list ALL missing devices.
            string refusalMsg = null;
            try
            {
                Dsl.BuildCabinetPanels(project, new Dsl.CabinetPanelOptions { DeviceGapMm = 10.0 });
            }
            catch (InvalidOperationException ex)
            {
                refusalMsg = ex.Message;
            }
            Check(refusalMsg != null, "Default BuildCabinetPanels must refuse missing vendor macros");
            Check(refusalMsg.Contains("MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED"), "Refusal message code missing");
            Check(refusalMsg.Contains("=LINE01+c01-10QF1 (MCB-2P-16A)"), "Missing breaker must be listed");
            Check(refusalMsg.Contains("=LINE01+c01-200KA1 (RELAY-15MM)"), "Missing relay KA1 must be listed");
            Check(refusalMsg.Contains("=LINE01+c01-200KA3 (RELAY-15MM)"), "Missing relay KA3 must be listed");
            Check(refusalMsg.Contains("=LINE01+c01-10XT1:1 (TERM-5MM)"), "Missing terminal must be listed");
            Check(project.Pages.Length == 1, "Refused panel build must not leave orphan /800 pages");
            Check(!System.IO.Directory.Exists(System.IO.Path.Combine(tempDir, "DOC", "PanelMacros")),
                "Refused panel build must not generate Tier 3 procedural macros");

            // 2. Explicit AllowProceduralFallback=true succeeds and renders R05 visuals.
            var res = Dsl.BuildCabinetPanels(project, new Dsl.CabinetPanelOptions
            {
                AllowProceduralFallback = true,
                DeviceGapMm = 10.0
            });
            Check(res.TotalPages == 1, "Expected 1 panel page with AllowProceduralFallback=true");
            var pageSummary = res.Pages[0];
            var panelPage = pageSummary.Page;
            Check(pageSummary.DuctDeviceIntersections == 0, "Zero duct-device intersections guaranteed");
            Check(pageSummary.WireDuctCount >= 2, "Expected horizontal wire ducts");

            // Sheet header caption & mounting-plate dimension caption.
            var headerLbl = panelPage.ZoneLabels.Single(z => z.Contents.ToString().Contains("+c01 控制柜安装板 2D 布局（1:"));
            int pScale = pageSummary.Scale;
            // Fallback frame metrics for 420x297: OriginX=16, OriginY=38, Width=388, Height=247 (frameTop=285).
            Near(headerLbl.Location.X / pScale, 16.0 + 13.0, "/800 header left margin must be OriginXPaper + 13.0 mm (>= 8.0 mm PDF)");
            Near(headerLbl.Location.Y / pScale, 285.0 - 12.5, "/800 header top margin must be frameTop - 12.5 mm (>= 8.0 mm PDF)");
            Check(pageSummary.Plate.PropertyPlacements.All(pp => !pp.IsVisible),
                "/800 PAN mounting plate must hide default tiny unscaled 20010 tag speck");
            var shellRect = panelPage.Rectangles[0];
            double shellBottomPaper = shellRect.BottomLeft.Y / pScale;
            Check(shellBottomPaper >= 54.0 - 1e-4 && shellBottomPaper <= 60.0 + 1e-4,
                "/800 cabinet shell bottom must sit >= 12 mm above 42 mm title block and keep |centerY| <= 6 mm, got " + shellBottomPaper);
            // Embedded legend right edge must be clamped <= OriginX + Width - 13.0 mm (>= 9.19 mm PDF right margin).
            var embeddedLegendPlacement = panelPage.AllFirstLevelPlacements.OfType<ReportBlockReference>().Last();
            double legendRightPaper = embeddedLegendPlacement.GetBoundingBox().Max(pt => pt.X) / pScale;
            Check(legendRightPaper <= 16.0 + 388.0 - 13.0 + 1e-4,
                "/800 embedded legend right edge must stay >= 13 mm inside right frame, got " + legendRightPaper);
            Check(panelPage.ZoneLabels.Any(z => z.Contents.ToString().Contains("安装板 600×620mm（柜体 700×700mm · 比例 1:")),
                "R05 top mounting-plate dimension caption missing");

            // Visible 35 mm DIN rail parallel lines at yCenter - 17.5 and yCenter + 17.5.
            foreach (double railY in pageSummary.MeasuredRailCenterYs)
            {
                Check(panelPage.Lines.Any(l => Math.Abs(l.StartPoint.Y - (railY - 17.5)) < 0.05 && Math.Abs(l.EndPoint.Y - (railY - 17.5)) < 0.05),
                    "Missing lower DIN rail line at yCenter - 17.5");
                Check(panelPage.Lines.Any(l => Math.Abs(l.StartPoint.Y - (railY + 17.5)) < 0.05 && Math.Abs(l.EndPoint.Y - (railY + 17.5)) < 0.05),
                    "Missing upper DIN rail line at yCenter + 17.5");
            }

            // Diagonal cross-lines inside horizontal wire ducts & centered DuctSpecLabel ("线槽 40×60").
            var diagonals = panelPage.Lines.Where(l =>
                l.Pen.ColorId == 7 && Math.Abs(l.EndPoint.X - l.StartPoint.X) > 100.0 && Math.Abs(l.EndPoint.Y - l.StartPoint.Y) > 5.0).ToArray();
            Check(diagonals.Length == pageSummary.WireDuctCount,
                "Expected one bottom-left to top-right diagonal per horizontal wire duct, got " + diagonals.Length);
            var ductLabels = panelPage.ZoneLabels.Where(z => z.Contents.ToString() == "线槽 40×60" &&
                z.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.MiddleCenter).ToArray();
            Check(ductLabels.Length >= 2, "Expected centered DuctSpecLabel in top and bottom wire ducts, got " + ductLabels.Length);

            // Dense narrow relays KA1/KA2/KA3 (15.8 mm wide, 25.8 mm pitch < 32 mm) alternate BottomCenter / TopCenter / BottomCenter.
            var ka1 = pageSummary.LegendRepresentatives.Single(f => f.Name == "=LINE01+c01-200KA1");
            var ka2 = pageSummary.LegendRepresentatives.Single(f => f.Name == "=LINE01+c01-200KA2");
            var ka3 = pageSummary.LegendRepresentatives.Single(f => f.Name == "=LINE01+c01-200KA3");
            Check(ka1.PropertyPlacements.Single().Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.BottomCenter,
                "Even dense relay KA1 must place 20450 caption above (BottomCenter)");
            var ka2Cap = ka2.PropertyPlacements.Single();
            Check(ka2Cap.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.TopCenter,
                "Odd dense relay KA2 must place 20450 caption below (TopCenter)");
            double ka2BotY = ka2.GetBoundingBox().Min(pt => pt.Y);
            double ka2CapTopY = ka2.Location.Y + ka2Cap.Location.Y;
            Near(ka2BotY - ka2CapTopY, 0.7 * pScale, "Downward alternating caption must sit at tight 0.7*scale offset below device");
            double ka2CapBottomY = ka2CapTopY - 1.45 * 1.4 * pScale;
            // Verify the wire duct immediately below the relay row stays strictly below ka2's downward item caption!
            var lowerDucts = panelPage.Rectangles.Skip(1).Where(r => r.TopRight.Y < ka2BotY).ToArray();
            Check(lowerDucts.Length >= 1, "Expected wire duct below dense relay row");
            double closestDuctTopY = lowerDucts.Max(r => r.TopRight.Y);
            Check(ka2CapBottomY > closestDuctTopY + 1.0,
                "Alternating downward item number on KA2 must clear lower wire duct cleanly (capBot=" + ka2CapBottomY + ", ductTop=" + closestDuctTopY + ")");
            Check(ka3.PropertyPlacements.Single().Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.BottomCenter,
                "Even dense relay KA3 must place 20450 caption above (BottomCenter)");

            // 3. Verified Tier-2 vendor macros work cleanly with default AllowProceduralFallback=false.
            string vendorDir = System.IO.Path.Combine(tempDir, "VendorMacros");
            System.IO.Directory.CreateDirectory(vendorDir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(vendorDir, "MCB-2P-16A.ema"),
                "<EplanPxfRoot><MacroVariant MacroW=\"36\" MacroH=\"85\" /></EplanPxfRoot>");
            var project2 = new Project { ProjectDirectoryPath = tempDir };
            var sch2 = Dsl.CreatePage(project2, "LINE01", "c02", "10", "Vendor Only", DocumentTypeManager.DocumentType.Circuit);
            var qf = new Function { Name = "=LINE01+c02-10QF1", IsMainFunction = true };
            qf.AddArticleReference("MCB-2P-16A", "1", 1);
            sch2.FunctionsList.Add(qf);
            var res2 = Dsl.BuildCabinetPanels(project2, new Dsl.CabinetPanelOptions
            {
                MacroDirectory = vendorDir,
                DrawDinRails = false,
                DrawR05DuctDiagonals = false,
                SheetHeaderText = "CUSTOM HEADER"
            });
            Check(res2.TotalPages == 1 && res2.Pages[0].FallbackVectorParts.Count == 0,
                "Tier-2 vendor macro must succeed with default AllowProceduralFallback=false");
            Check(res2.Pages[0].Page.ZoneLabels.Any(z => z.Contents.ToString() == "CUSTOM HEADER"),
                "Custom SheetHeaderText must be honored");
            Check(!res2.Pages[0].Page.Lines.Any(l => Math.Abs(l.EndPoint.Y - l.StartPoint.Y) < 0.01 &&
                Math.Abs(l.StartPoint.Y - (res2.Pages[0].MeasuredRailCenterYs[0] - 17.5)) < 0.05),
                "DrawDinRails=false must suppress DIN rail lines");
        }
        finally
        {
            try { if (System.IO.Directory.Exists(tempDir)) System.IO.Directory.Delete(tempDir, true); }
            catch (System.IO.IOException) { }
        }
    }

    static void Case09_UniversalCabinetScaleAndIec81346Generality()
    {
        // 1. General cabinet location discovery (accepts MCC/A/PCC/CAB/JB/PLC/K/E, excludes field/door/machine/line/station).
        string[] rejected;
        var discovered = Dsl.DiscoverValidCabinetPrefixes(
            new[]
            {
                "=PLANT1+MCC1-10QA1",
                "=PLANT1+A1-20FC1",
                "=PLANT1+PCC1-10QB1",
                "=PLANT1+CAB1-20TC1",
                "=PLANT1+JB01-10XT1:1",
                "=PLANT1+PLC1-100A1",
                "=PLANT1+K01-200KAS1",
                "=PLANT1+E01-110GW1",
                "=PLANT1+c01-10QF1",
                "=COMMON+MCC9-10QA1",
                "=PLANT1+f01-50M1",
                "=PLANT1+FLD1-60B1",
                "=PLANT1+field02-60B2",
                "=PLANT1+mach01-70Y1",
                "=PLANT1+st01-80B1",
                "=PLANT1+line1-90M1",
                "=PLANT1+d01-700HMI1",
                "=PLANT1+door1-700SB1"
            },
            null,
            out rejected);
        var expectedCabinets = new[]
        {
            "=PLANT1+A1-", "=PLANT1+c01-", "=PLANT1+CAB1-", "=PLANT1+E01-",
            "=PLANT1+JB01-", "=PLANT1+K01-", "=PLANT1+MCC1-", "=PLANT1+PCC1-", "=PLANT1+PLC1-"
        };
        Check(discovered.SequenceEqual(expectedCabinets),
            "Generalized cabinet discovery mismatch: " + String.Join(", ", discovered));
        Check(rejected.SequenceEqual(new[] { "=COMMON+MCC9-" }),
            "COMMON cabinet under +MCC9 must still be rejected");

        // 2. Expanded IEC 81346 device row classification.
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-10QA1", false) == 0, "QA -> 0");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-10QB1", false) == 0, "QB -> 0");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-10FA1", false) == 0, "FA -> 0");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-10FB1", false) == 0, "FB -> 0");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-10FC1", false) == 0, "FC -> 0");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-10FU1", false) == 0, "FU -> 0");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-20TA1", false) == 1, "TA -> 1");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-20TC1", false) == 1, "TC -> 1");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-20G1", false) == 1, "G -> 1");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-30U1", false) == 1, "U -> 1");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-100A1", false) == 2, "A -> 2");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-110IM1", false) == 2, "IM -> 2");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-120GW1", false) == 2, "GW -> 2");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-130HMI1", false) == 2, "HMI -> 2");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-200KAS1", false) == 3, "KAS -> 3");
        Check(Dsl.ClassifyPanelDeviceRow("=P01+MCC1-200KSR1", false) == 3, "KSR -> 3");

        // 3. Scale-aware alternating item-number thresholds in paper mm.
        var scale2Flags = Dsl.ComputeAlternatingPanelCaptionFlags(
            new[] { 100.0, 125.8, 151.6 },
            new[] { 15.8, 15.8, 15.8 },
            new[] { false, false, false },
            true,
            2.0);
        Check(scale2Flags.All(f => !f), "At 1:2 (12.9 mm paper pitch), relays must NOT needlessly alternate");

        var scale10Flags = Dsl.ComputeAlternatingPanelCaptionFlags(
            new[] { 100.0, 154.0, 208.0 },
            new[] { 36.0, 36.0, 36.0 },
            new[] { false, false, false },
            true,
            10.0);
        Check(scale10Flags.SequenceEqual(new[] { false, true, false }),
            "At 1:10 (3.6 mm width, 5.4 mm paper pitch), 36 mm breakers MUST alternate");

        // 4. Tall 800x1950 mm cabinet on 420x297 (verified bounds [5, 32, 415, 292]):
        //    unified vertical envelope picks 1:10 (never 1:8), avoids header collision,
        //    clamps duct label height <= 0.62*ductH, and clamps I/O reserve label inside 88 mm.
        string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "panel-v27-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(tempDir);
        try
        {
            var project = new Project
            {
                ProjectDirectoryPath = tempDir,
                VerifiedBoundsOverride = new[] { 5.0, 32.0, 415.0, 292.0 }
            };
            var schPage = Dsl.CreatePage(project, "LINE02", "MCC01", "10", "Tall MCC", DocumentTypeManager.DocumentType.Circuit);
            Action<string, string, double, double, bool> addDev = (tag, partNr, w, h, isTerm) =>
            {
                Function fn = isTerm ? (Function)new Eplan.EplApi.DataModel.EObjects.Terminal { IsMainTerminal = true } : new Function();
                fn.Name = tag;
                fn.IsMainFunction = true;
                fn.AddArticleReference(partNr, "1", 1);
                schPage.FunctionsList.Add(fn);
                var art = EplanEngineering.Runtime.EplanProjectCli.GetOrCreateProjectArticle(project, partNr, "1");
                art.Properties.ARTICLE_WIDTH = w;
                art.Properties.ARTICLE_HEIGHT = h;
            };

            addDev("=LINE02+MCC01-10QA1", "MCCB-160A", 105.0, 165.0, false);
            addDev("=LINE02+MCC01-20FC1", "MCB-3P-32A", 54.0, 85.0, false);
            addDev("=LINE02+MCC01-20TC1", "PSU-24V-20A", 70.0, 125.0, false);
            addDev("=LINE02+MCC01-30U1", "VFD-15KW", 140.0, 240.0, false);
            addDev("=LINE02+MCC01-100A1", "PLC-CPU", 70.0, 147.0, false);
            addDev("=LINE02+MCC01-110IM1", "ET200-IM", 50.0, 117.0, false);
            addDev("=LINE02+MCC01-200KAS1", "SAFETY-RLY", 22.5, 99.0, false);
            addDev("=LINE02+MCC01-10XT1:1", "TERM-2.5", 5.2, 48.5, true);
            addDev("=LINE02+MCC01-10XT1:2", "TERM-2.5", 5.2, 48.5, true);

            var res = Dsl.BuildCabinetPanels(project, new Dsl.CabinetPanelOptions
            {
                AllowProceduralFallback = true,
                PlateWidthMm = 700.0,
                PlateHeightMm = 1850.0,
                ShellWidthMm = 800.0,
                ShellHeightMm = 1950.0,
                DuctHeightMm = 12.0,
                IncludeIoReserve = true,
                IoReserveWidthMm = 88.0
            });
            Check(res.Cabinets.SequenceEqual(new[] { "=LINE02+MCC01-" }),
                "Auto-discovery must find +MCC01 cabinet");
            Check(res.TotalPages == 1, "Tall 800x1950 cabinet must fit on 1 page");
            var summary = res.Pages[0];
            var pPage = summary.Page;
            Check(summary.Scale == 10, "Tall 800x1950 cabinet on 420x297 must pick 1:10 (got 1:" + summary.Scale + ")");
            Check(summary.DuctDeviceIntersections == 0, "Tall cabinet must have 0 duct-device intersections");
            Check(summary.HasIoReserve, "Tall cabinet must include I/O reserve box");

            var shell = pPage.Rectangles[0];
            double shellBottomPaper = shell.BottomLeft.Y / summary.Scale;
            double shellTopPaper = shell.TopRight.Y / summary.Scale;
            Check(shellBottomPaper >= 55.0 - 1e-4, "Tall cabinet bottom must clear safeBottomPaper (got " + shellBottomPaper + ")");
            Check(shellTopPaper <= 292.0 - 22.0 + 1e-4, "Tall cabinet top must stay <= frameTop - 22 mm (got " + shellTopPaper + ")");

            var headerLbl = pPage.ZoneLabels.Single(z => z.Contents.ToString().Contains("+MCC01 控制柜安装板 2D 布局"));
            var dimLbl = pPage.ZoneLabels.Single(z => z.Contents.ToString().Contains("安装板 700×1850mm"));
            double dimTopPaper = (dimLbl.Location.Y + dimLbl.Height) / summary.Scale;
            double headerBottomPaper = (headerLbl.Location.Y - headerLbl.Height) / summary.Scale;
            Check(dimTopPaper < headerBottomPaper - 1.0,
                "Dimension caption top (" + dimTopPaper + ") must clear sheetHeaderLabel bottom (" + headerBottomPaper + ")");

            var ductLabels = pPage.ZoneLabels.Where(z => z.Contents.ToString() == "线槽 40×60").ToArray();
            Check(ductLabels.Length >= 2, "Expected top and bottom wire duct labels");
            Check(ductLabels.All(z => z.Height <= 12.0 * 0.62 + 1e-4),
                "DuctSpecLabel height must clamp <= 0.62*ductHeightMm at 1:10 (max=" + ductLabels.Max(z => z.Height) + ")");

            var ioLbl = pPage.ZoneLabels.Single(z => z.Contents.ToString() == "I/O 扩展预留区");
            Check(ioLbl.Height * 9.13 <= 88.0 - 6.0 + 0.5,
                "I/O reserve label must clamp strictly inside IoReserveWidthMm=88 mm at 1:10 (h=" + ioLbl.Height + ")");

            // 5. Tall custom title block (OriginY=62 -> safeBottomPaper=72) must push cabinet bottom >= 72 mm paper.
            var tallTbProject = new Project
            {
                ProjectDirectoryPath = tempDir,
                VerifiedBoundsOverride = new[] { 16.0, 62.0, 404.0, 285.0 }
            };
            var tbSch = Dsl.CreatePage(tallTbProject, "LINE03", "CAB01", "10", "Tall TB", DocumentTypeManager.DocumentType.Circuit);
            var tbDev = new Function { Name = "=LINE03+CAB01-10QA1", IsMainFunction = true };
            tbDev.AddArticleReference("MCCB-160A", "1", 1);
            tbSch.FunctionsList.Add(tbDev);
            var tbArt = EplanEngineering.Runtime.EplanProjectCli.GetOrCreateProjectArticle(tallTbProject, "MCCB-160A", "1");
            tbArt.Properties.ARTICLE_WIDTH = 105.0;
            tbArt.Properties.ARTICLE_HEIGHT = 165.0;
            var tbRes = Dsl.BuildCabinetPanels(tallTbProject, new Dsl.CabinetPanelOptions { AllowProceduralFallback = true });
            double tbShellBottomPaper = tbRes.Pages[0].Page.Rectangles[0].BottomLeft.Y / tbRes.Pages[0].Scale;
            Check(tbShellBottomPaper >= 72.0 - 1e-4,
                "Tall title block (OriginY=62) must lift safeBottomPaper to >= 72 mm (got " + tbShellBottomPaper + ")");
        }
        finally
        {
            try { if (System.IO.Directory.Exists(tempDir)) System.IO.Directory.Delete(tempDir, true); }
            catch (System.IO.IOException) { }
        }
    }

    static void Case10_TallCabinetTopClearanceRowSpreadIoReserveAndLegendFit()
    {
        string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "panel-v27-r1-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(tempDir);
        try
        {
            var project = new Project
            {
                ProjectDirectoryPath = tempDir,
                VerifiedBoundsOverride = new[] { 5.0, 32.0, 415.0, 292.0 }
            };
            var schPage = Dsl.CreatePage(project, "CELL01", "MCC1", "10", "Tall Cabinet R1", DocumentTypeManager.DocumentType.Circuit);
            string desc27 = "高型落地控制柜主进线带分励脱扣塑壳断路器总开关";
            string desc42 = "超长测试中文描述用于验证四列箱柜设备清单部件说明单行宽度截断绝不会溢出到右侧类型号列中";
            string wrappedSchDesc = "主轴伺服驱动器\n带安全转矩关断";

            Action<string, string, double, double, bool, string> addDev = (tag, partNr, w, h, isTerm, funcText) =>
            {
                Function fn = isTerm ? (Function)new Eplan.EplApi.DataModel.EObjects.Terminal { IsMainTerminal = true } : new Function();
                fn.Name = tag;
                fn.IsMainFunction = true;
                if (!String.IsNullOrEmpty(funcText))
                    fn.Properties.FUNC_TEXT = Dsl.Localized(funcText);
                fn.AddArticleReference(partNr, "1", 1);
                schPage.FunctionsList.Add(fn);
                var art = EplanEngineering.Runtime.EplanProjectCli.GetOrCreateProjectArticle(project, partNr, "1");
                art.Properties.ARTICLE_WIDTH = w;
                art.Properties.ARTICLE_HEIGHT = h;
            };

            addDev("=CELL01+MCC1-10QF1", "MCCB-160A", 105.0, 165.0, false, desc27);
            addDev("=CELL01+MCC1-20QF2", "MCB-3P-32A", 54.0, 85.0, false, desc42);
            addDev("=CELL01+MCC1-50SD1", "SERVO-4KW", 75.0, 180.0, false, wrappedSchDesc);
            addDev("=CELL01+MCC1-100A1", "PLC-CPU", 70.0, 147.0, false, "主站可编程逻辑控制器中央处理单元");
            addDev("=CELL01+MCC1-200KA1", "RELAY-15MM", 15.8, 78.0, false, "系统急停安全回路中间继电器");
            addDev("=CELL01+MCC1-10XT1:1", "TERM-2.5", 5.2, 48.5, true, "主柜跨接信号端子");
            addDev("=CELL01+MCC1-10XT1:2", "TERM-2.5", 5.2, 48.5, true, "主柜跨接信号端子");

            var res = Dsl.BuildCabinetPanels(project, new Dsl.CabinetPanelOptions
            {
                AllowProceduralFallback = true,
                PlateWidthMm = 700.0,
                PlateHeightMm = 1850.0,
                ShellWidthMm = 800.0,
                ShellHeightMm = 1950.0,
                DuctHeightMm = 12.0,
                IncludeIoReserve = true,
                IoReserveWidthMm = 88.0
            });
            Check(res.TotalPages == 1, "Tall 800x1950 cabinet must fit on 1 page");
            var summary = res.Pages[0];
            var pPage = summary.Page;
            int scale = summary.Scale;
            Check(scale == 10, "Expected 1:10 scale for 800x1950 cabinet, got 1:" + scale);

            // 1. [MAJOR #8] Scale-aware top clearance above Row 1: effective top margin >= 22 + 4.5 * scale = 67 mm.
            double plateTopY = summary.Plate.GetBoundingBox().Max(pt => pt.Y);
            double plateBottomY = summary.Plate.GetBoundingBox().Min(pt => pt.Y);
            double maxDevTopY = summary.LegendRepresentatives.Max(f => f.GetBoundingBox().Max(pt => pt.Y));
            Check(plateTopY - maxDevTopY >= 67.0 - 1e-4,
                "Row 1 top must clear top mounting-plate border by >= 67 mm at 1:10 (got " + (plateTopY - maxDevTopY) + ")");
            // Row 1 item callouts (20450) must stay strictly below plateTopY by >= 2.5 mm on paper.
            var row1Reps = summary.LegendRepresentatives
                .Where(f => Math.Abs(f.Location.Y - summary.MeasuredRailCenterYs[0]) < 10.0)
                .ToArray();
            Check(row1Reps.Length >= 2, "Expected >= 2 devices on Row 1");
            foreach (var rep in row1Reps)
            {
                var pp = rep.PropertyPlacements.Single();
                if (pp.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.BottomCenter)
                {
                    double capTopPaper = (rep.Location.Y + pp.Location.Y + pp.Height) / scale;
                    double plateTopPaper = plateTopY / scale;
                    Check(plateTopPaper - capTopPaper >= 2.5 - 1e-3,
                        "Row 1 item caption top (" + capTopPaper + ") must clear plate top (" + plateTopPaper + ") by >= 2.5 mm paper");
                }
            }

            // 2. [MAJOR #8] Tall plate vertical distribution: rows spread >= 45% of plate height instead of top-35% cramming.
            double minDevBotY = summary.LegendRepresentatives.Min(f => f.GetBoundingBox().Min(pt => pt.Y));
            double spanRatio = (maxDevTopY - minDevBotY) / (plateTopY - plateBottomY);
            Check(spanRatio >= 0.45,
                "Tall 1850 mm plate rows must spread comfortably across >= 45% of plate height (got " + (spanRatio * 100.0) + "%)");

            // 3. [MAJOR #8] I/O reserve label must sit strictly clear of the horizontal DIN rail (railCenterY + 17.5).
            var ioLbl = pPage.ZoneLabels.Single(z => z.Contents.ToString() == "I/O 扩展预留区");
            double ioRailY = summary.MeasuredRailCenterYs.OrderBy(y => Math.Abs(y - ioLbl.Location.Y)).First();
            double ioLblBottomY = ioLbl.Location.Y - ioLbl.Height * 0.5;
            Check(ioLblBottomY > ioRailY + 17.5 + 1.0,
                "I/O reserve caption bottom (" + ioLblBottomY + ") must sit strictly above upper DIN rail (" + (ioRailY + 17.5) + ")");

            // 4. [MAJOR #7] Widened 160 mm legend fits inside right margin; PANP FUNC_TEXT fits 73 mm single-line; schematic wrap preserved.
            var embeddedLegend = pPage.AllFirstLevelPlacements.OfType<ReportBlockReference>().Last();
            double legendRightPaper = embeddedLegend.GetBoundingBox().Max(pt => pt.X) / scale;
            Check(legendRightPaper <= 415.0 - 13.0 + 1e-4,
                "Widened 160 mm legend right edge (" + legendRightPaper + ") must stay <= frameRight - 13 mm");

            var qf1Pan = summary.LegendRepresentatives.Single(f => f.Name == "=CELL01+MCC1-10QF1");
            Check(qf1Pan.Properties.FUNC_TEXT.ToString() == desc27,
                "27-char Chinese description must remain verbatim in widened 78 mm legend column");

            var qf2Pan = summary.LegendRepresentatives.Single(f => f.Name == "=CELL01+MCC1-20QF2");
            string qf2Text = qf2Pan.Properties.FUNC_TEXT.ToString();
            Check(qf2Text.EndsWith("…"), "42-char extreme Chinese description must truncate cleanly with ellipsis, got: " + qf2Text);
            Check(Dsl.EstimateTextWidthMm(qf2Text, 1.50) <= 73.0 + 1e-6,
                "Truncated PANP FUNC_TEXT must stay <= 73.0 mm @ 1.50 mm font");

            var sd1Pan = summary.LegendRepresentatives.Single(f => f.Name == "=CELL01+MCC1-50SD1");
            string sd1PanText = sd1Pan.Properties.FUNC_TEXT.ToString();
            Check(sd1PanText.IndexOf('\n') < 0 && sd1PanText == "主轴伺服驱动器带安全转矩关断",
                "PANP FUNC_TEXT must collapse wrapped CJK newlines cleanly without spaces, got: " + sd1PanText);
            var sd1Sch = schPage.Functions.Single(f => f.Name == "=CELL01+MCC1-50SD1");
            Check(sd1Sch.Properties.FUNC_TEXT.ToString() == wrappedSchDesc,
                "PanelBuilder must NOT overwrite already-populated wrapped schematic FUNC_TEXT");
        }
        finally
        {
            try { if (System.IO.Directory.Exists(tempDir)) System.IO.Directory.Delete(tempDir, true); }
            catch (System.IO.IOException) { }
        }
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
            if (test == "all" || test == "case08") Case08_HardNoSilentFallbackGateAndR05Visuals();
            if (test == "all" || test == "case09") Case09_UniversalCabinetScaleAndIec81346Generality();
            if (test == "all" || test == "case10") Case10_TallCabinetTopClearanceRowSpreadIoReserveAndLegendFit();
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
            CabinetPrefix = null,
            AllowProceduralFallback = false,
            DrawR05DuctDiagonals = true,
            DrawDinRails = true,
            AlternateDenseItemNumbers = true,
            SheetHeaderText = null,
            DuctSpecLabel = "线槽 40×60"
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

    def test_08_hard_no_silent_fallback_gate_and_r05_visuals(self):
        self.run_case("case08")

    def test_09_universal_cabinet_scale_and_iec81346_generality(self):
        self.run_case("case09")

    def test_10_tall_cabinet_top_clearance_row_spread_io_reserve_and_legend_fit(self):
        self.run_case("case10")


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
