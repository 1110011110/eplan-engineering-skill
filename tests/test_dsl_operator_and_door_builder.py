"""Offline C# 5 behavioral tests and EPLAN 2025/2027 SDK compile tests for EplanSchematicDsl.OperatorAndDoorBuilder."""

import os
from pathlib import Path
import re
import subprocess
import tempfile
import unittest

from scripts import preflight_env


REPO = Path(__file__).resolve().parents[1]
KIT = REPO / "runtime" / "eplan-api-kit"
SOURCE = KIT / "EplanSchematicDsl.OperatorAndDoorBuilder.cs"
LAYOUT_SOURCE = KIT / "EplanSchematicDsl.Layout.cs"
DXF_SOURCE = KIT / "EplanApiToolkit.Dxf.cs"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
FRAMEWORK = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319"


OFFLINE_STUBS = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using G = Eplan.EplApi.DataModel.Graphics;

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
            string zh;
            if (map.TryGetValue(ISOCode.Language.L_zh_CN, out zh)) return zh;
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
        private readonly Dictionary<int, PropertyValue> indexed = new Dictionary<int, PropertyValue>();

        public bool IsEmpty { get { return String.IsNullOrEmpty(TextValue) && NumberValue == 0.0; } }

        public PropertyValue this[int index]
        {
            get
            {
                PropertyValue v;
                if (!indexed.TryGetValue(index, out v))
                {
                    v = new PropertyValue();
                    indexed[index] = v;
                }
                return v;
            }
            set { indexed[index] = value ?? new PropertyValue(); }
        }

        public MultiLangString ToMultiLangString()
        {
            var ml = new MultiLangString();
            if (!String.IsNullOrEmpty(TextValue)) ml.AddString(ISOCode.Language.L_zh_CN, TextValue);
            return ml;
        }

        public override string ToString()
        {
            if (!String.IsNullOrEmpty(TextValue)) return TextValue;
            return NumberValue.ToString(CultureInfo.InvariantCulture);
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
        public enum PinPotentialType { Undefined, PE, PEN, N }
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

    public struct AnyPropertyId
    {
        public int AsInt;
        public short Index;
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
        private static int nextSeq = 1;
        public bool IsValid = true;
        public bool IsPlaced = true;
        public Page Page;
        public ObjectIdentifier ObjectIdentifier = new ObjectIdentifier("OBJ" + (nextSeq++).ToString(CultureInfo.InvariantCulture));
        public PointD Location = new PointD(0, 0);
        public PointD[] Bounds;
        public virtual PointD[] GetBoundingBox()
        {
            if (Bounds != null) return Bounds;
            return new[] { new PointD(Location.X - 5.0, Location.Y - 5.0), new PointD(Location.X + 5.0, Location.Y + 5.0) };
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
        public void Remove() { IsValid = false; IsPlaced = false; }
    }

    public class Group : Placement
    {
        public Placement[] SubPlacements = new Placement[0];
        public void DeepUnGroup() { }
    }

    public class ReportBlockReference : Group { }

    public sealed class SymbolVariant
    {
        public string SymbolName = "";
    }

    public sealed class ArticleReference
    {
        public string PartNr;
        public string VariantNr;
        public int Count;
    }

    public sealed class CannotAddArticleException : BaseException { }

    public sealed class PinBase
    {
        public enum Directions { Undefined, Up, Down, Left, Right }
        public PointD Location;
        public Directions Direction;
        public Base.Enums.PinPotentialType PinPotential;
        public PinBase(double x, double y, Directions d, Base.Enums.PinPotentialType pot = Base.Enums.PinPotentialType.Undefined)
        {
            Location = new PointD(x, y);
            Direction = d;
            PinPotential = pot;
        }
    }

    public sealed class FunctionProperties
    {
        public PropertyValue FUNC_TEXT = new PropertyValue();
        public PropertyValue FUNC_ARTICLE_PARTNR = new PropertyValue();
        public PropertyValue FUNC_ARTICLE_VARIANT = new PropertyValue();
        public PropertyValue FUNC_ARTICLE_COUNT = new PropertyValue();
        public PropertyValue FUNC_PINORTERMINALNUMBER = new PropertyValue();
        public PropertyValue FUNC_ARTICLEPLACEMENT_CAPTIONID = new PropertyValue();
        public PropertyValue FUNC_CONNECTIONDESIGNATION = new PropertyValue();
        public PropertyValue FUNC_CABLETYPE = new PropertyValue();
        public PropertyValue FUNC_CABLEWIRECOUNT = new PropertyValue();
        public PropertyValue FUNC_CABLELENGTH = new PropertyValue();
    }

    public static class Properties
    {
        public static class Function
        {
            public static readonly AnyPropertyId FUNC_TEXT = new AnyPropertyId { AsInt = 20011 };
            public static readonly AnyPropertyId FUNC_ARTICLE_PARTNR = new AnyPropertyId { AsInt = 20100 };
            public static readonly AnyPropertyId FUNC_PINORTERMINALNUMBER = new AnyPropertyId { AsInt = 20020 };
            public static readonly AnyPropertyId FUNC_ARTICLEPLACEMENT_CAPTIONID = new AnyPropertyId { AsInt = 20450 };
        }
    }

    public class SymbolReference : Placement
    {
        public string Name = "";
        public string VisibleName = "";
        public string Library = "";
        public string Symbol = "";
        public int Variant;
        public SymbolVariant SymbolVariant = new SymbolVariant();
        public bool UseLocalPropertyPlacements;
        public readonly List<G.PropertyPlacement> PropertyPlacementsList = new List<G.PropertyPlacement>();
        public G.PropertyPlacement[] PropertyPlacements { get { return PropertyPlacementsList.Where(p => p.IsValid).ToArray(); } }
        public void SwitchLocalPropertyPlacements(bool local)
        {
            // Simulate real EPLAN behavior: calling SwitchLocalPropertyPlacements(true)
            // when ALREADY using local placements resets them back to symbol defaults.
            if (local && UseLocalPropertyPlacements)
                PropertyPlacementsList.Clear();
            UseLocalPropertyPlacements = local;
        }
    }

    public class Function : SymbolReference
    {
        public bool IsMainFunction = true;
        public bool IsTemplate = false;
        public PinBase[] Pins = new PinBase[0];
        public string[] PinNames = new string[0];
        public readonly List<ArticleReference> ArticleReferencesList = new List<ArticleReference>();
        public ArticleReference[] ArticleReferences { get { return ArticleReferencesList.ToArray(); } }
        public FunctionProperties Properties = new FunctionProperties();
        public MasterData.FunctionDefinition FunctionDefinition;

        public void AddArticleReference(string partNr, string variant, int count)
        {
            ArticleReferencesList.Add(new ArticleReference { PartNr = partNr, VariantNr = variant, Count = count });
            Properties.FUNC_ARTICLE_PARTNR[1] = partNr;
            Properties.FUNC_ARTICLE_VARIANT[1] = variant;
            Properties.FUNC_ARTICLE_COUNT[1] = count;
        }
    }

    public sealed class Page
    {
        public bool IsValid = true;
        public string Name = "";
        public string Plant = "";
        public string Location = "";
        public string Counter = "";
        public string Title = "";
        public string Frame = "";
        public Project Project;
        public DocumentTypeManager.DocumentType PageType = DocumentTypeManager.DocumentType.Circuit;
        public PagePropertyList Properties = new PagePropertyList();
        public PlotFrame PlotFrame = new PlotFrame();
        public double GridSize = 4.0;
        public readonly List<Function> FunctionsList = new List<Function>();
        public readonly List<Placement> PlacementsList = new List<Placement>();
        public readonly List<G.Text> ZoneLabels = new List<G.Text>();
        public readonly List<G.Arc> Arcs = new List<G.Arc>();
        public readonly List<G.Line> Lines = new List<G.Line>();
        public readonly List<G.Rectangle> Rectangles = new List<G.Rectangle>();
        public readonly List<LocationBox> LocationBoxes = new List<LocationBox>();
        public readonly List<InterruptionPoint> Interruptions = new List<InterruptionPoint>();
        public readonly List<string> WireNumbers = new List<string>();
        public readonly List<Tuple<string, string>> WireNumberEntries = new List<Tuple<string, string>>();
        public Function[] Functions { get { return FunctionsList.Where(f => f.IsValid).ToArray(); } }
        public Placement[] AllFirstLevelPlacements { get { return PlacementsList.Where(p => p.IsValid).ToArray(); } }
        public void Create(Project project, DocumentTypeManager.DocumentType type, PagePropertyList props)
        {
            Project = project;
            PageType = type;
            Properties = props ?? new PagePropertyList();
        }
        public void Remove() { IsValid = false; }
    }

    public sealed class Project
    {
        public bool IsValid = true;
        public string ProjectDirectoryPath = "";
        public readonly List<Page> PagesList = new List<Page>();
        public Page[] Pages { get { return PagesList.Where(p => p.IsValid).ToArray(); } }
        public readonly Dictionary<string, Article> ArticlesMap = new Dictionary<string, Article>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> EnsuredLegendForms = new List<string>();
        public readonly List<Tuple<Page, Function, string, PointD>> EmbeddedLegends = new List<Tuple<Page, Function, string, PointD>>();
        public readonly List<Tuple<Page, IList<EplanEngineering.Runtime.EplanApiToolkit.DxfEntity>, PointD, double>> RenderedDxfCalls =
            new List<Tuple<Page, IList<EplanEngineering.Runtime.EplanApiToolkit.DxfEntity>, PointD, double>>();
        public int NumberPanelRowsCalls;
        public double[] VerifiedBoundsOverride;
    }

    namespace EObjects
    {
        public class Terminal : Function
        {
            public bool IsMainTerminal = true;
            public string KindName = "";
        }
        public class TerminalStrip : Function { }
        public class BoxedDevice : Function
        {
            public PointD BottomLeft;
            public PointD TopRight;
        }
        public class Cable : Function
        {
            public PointD Start;
            public PointD End;
            public string CableType;
            public string Length;
            public int WireCount;
        }
        public class InterruptionPoint : SymbolReference
        {
            public string Direction = "";
            public bool IsStarSource;
        }
        public class ConnectionDefinitionPoint : Function { }
        public class LocationBox : SymbolReference
        {
            public PointD BottomLeft;
            public PointD TopRight;
            public string Caption;
            public G.GraphicalPlacement BorderGraphic = new G.Rectangle();
            public object GetGraphics() { return BorderGraphic; }
        }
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
                public enum NumerationMode { None = 0 }
            }
            public Enums.RepresentationType RepresentationType = Enums.RepresentationType.ArticlePlacement;
            public Placement[] Objects = new Placement[0];
            public PointD Size = new PointD(0, 0);

            public void Open(string path, Project project, Enums.RepresentationType type, int variant, bool flag)
            {
                RepresentationType = type;
                double w = 30.0, h = 30.0;
                if (File.Exists(path))
                {
                    string text = File.ReadAllText(path);
                    var mw = System.Text.RegularExpressions.Regex.Match(text, "MacroW=\"([0-9.]+)\"");
                    var mh = System.Text.RegularExpressions.Regex.Match(text, "MacroH=\"([0-9.]+)\"");
                    if (mw.Success) double.TryParse(mw.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out w);
                    if (mh.Success) double.TryParse(mh.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out h);
                }
                Size = new PointD(w, h);
                Objects = new Placement[] { new G.Rectangle { Bounds = new[] { new PointD(0, 0), new PointD(w, h) } } };
            }

            public void Create(string path, Enums.RepresentationType type, int variant, Placement[] items, MultiLangString desc, PointD origin)
            {
                double maxX = 30.0, maxY = 30.0;
                if (items != null && items.Length > 0)
                {
                    maxX = items.SelectMany(i => i.GetBoundingBox()).Max(p => p.X);
                    maxY = items.SelectMany(i => i.GetBoundingBox()).Max(p => p.Y);
                }
                string xml = String.Format(CultureInfo.InvariantCulture,
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?><EplanPxfRoot Source=\"test\" SourceProject=\"test\"><MacroVariant MacroW=\"{0:R}\" MacroH=\"{1:R}\"><O4><O30 A414=\"1\" /></O4></MacroVariant></EplanPxfRoot>",
                    maxX, maxY);
                File.WriteAllText(path, xml);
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
            public int LineEndType;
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
            public enum JustificationType { TopLeft, TopCenter, TopRight, BottomLeft, BottomCenter, BottomRight, MiddleRight }
            public MultiLangString Contents = new MultiLangString();
            public double Height;
            public double Rotation;
            public bool IsVisible = true;
            public JustificationType Justification;
        }

        public sealed class Text : TextBase { }

        public sealed class PropertyPlacement : TextBase
        {
            public AnyPropertyId DisplayedProperty;
            public bool IsDocked;
            public void Create(SymbolReference owner, AnyPropertyId propId)
            {
                DisplayedProperty = propId;
                owner.PropertyPlacementsList.Add(this);
            }
        }

        public sealed class Rectangle : GraphicalPlacement
        {
            public PointD BottomLeft;
            public PointD TopRight;
            public void Create(Page page) { Page = page; page.Rectangles.Add(this); page.PlacementsList.Add(this); }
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
                Page = page;
                StartPoint = start;
                EndPoint = end;
                Bounds = new[] { start, end };
                page.Lines.Add(this);
                page.PlacementsList.Add(this);
            }
        }

        public sealed class Arc : GraphicalPlacement
        {
            public PointD Center;
            public double Radius;
            public bool IsCircle;
            public void Create(Page page) { Page = page; page.Arcs.Add(this); page.PlacementsList.Add(this); }
            public void SetCircle(PointD center, double radius)
            {
                Center = center;
                Radius = radius;
                IsCircle = true;
                Bounds = new[] { new PointD(center.X - radius, center.Y - radius), new PointD(center.X + radius, center.Y + radius) };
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

namespace Eplan.EplApi.HEServices
{
    using Eplan.EplApi.Base;
    using Eplan.EplApi.DataModel;
    using Eplan.EplApi.DataModel.MasterData;

    public sealed class Insert
    {
        public enum MoveKind { Absolute, Relative }

        public void WindowMacro(
            string path,
            WindowMacro.Enums.RepresentationType repType,
            int variant,
            Page page,
            PointD origin,
            MoveKind moveKind,
            WindowMacro.Enums.NumerationMode numMode)
        {
            var fn = new Function
            {
                Page = page,
                Name = "MACRO_HMI",
                IsMainFunction = true,
                Library = "MACRO",
                Symbol = "HMI_RT1",
                SymbolVariant = new SymbolVariant { SymbolName = "HMI_RT1" },
                Location = origin
            };
            page.FunctionsList.Add(fn);
            page.PlacementsList.Add(fn);
        }
    }
}

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        public enum TerminalKind { FeedThrough, ProtectiveEarth, Neutral }

        public sealed class CircuitBlockResult
        {
            public readonly List<Function> Functions = new List<Function>();
            public readonly List<Terminal> Terminals = new List<Terminal>();
            public readonly List<Cable> Cables = new List<Cable>();
            public readonly List<InterruptionPoint> Interruptions = new List<InterruptionPoint>();
            public readonly Dictionary<string, PointD> Ports = new Dictionary<string, PointD>(StringComparer.Ordinal);
        }

        public static Page CreatePage(Project project, string plant, string location, string counter, string title,
            DocumentTypeManager.DocumentType type = DocumentTypeManager.DocumentType.Circuit, string frame = null, double scale = 1)
        {
            var page = new Page
            {
                Project = project,
                Plant = plant,
                Location = location,
                Counter = counter,
                Title = title,
                Frame = frame,
                PageType = type,
                Name = "=" + plant + "+" + location + "/" + counter
            };
            page.Properties.DESIGNATION_PLANT = plant;
            page.Properties.DESIGNATION_LOCATION = location;
            page.Properties.PAGE_COUNTER = counter;
            page.Properties.PAGE_SCALE = scale;
            project.PagesList.Add(page);
            return page;
        }

        public static Function PlaceDevice(Page page, string fullTag, string library, string symbol, int variant,
            PointD origin, string description = null, string partNumber = null, string[] pins = null,
            bool main = true, string articleVariant = "1", bool pendingArticle = false)
        {
            Function fn;
            if (symbol == "CDP")
            {
                fn = new ConnectionDefinitionPoint();
            }
            else
            {
                fn = new Function();
            }
            fn.Page = page;
            fn.Name = fullTag;
            fn.Library = library;
            fn.Symbol = symbol;
            fn.SymbolVariant = new SymbolVariant { SymbolName = symbol };
            fn.Variant = variant;
            fn.Location = origin;
            fn.IsMainFunction = main;
            if (symbol == "DCP")
            {
                fn.Pins = new[] { new PinBase(0, 0, PinBase.Directions.Up) };
            }
            else if (symbol != "CDP")
            {
                fn.Pins = new[] { new PinBase(0, 4, PinBase.Directions.Up), new PinBase(0, -4, PinBase.Directions.Down) };
            }
            fn.PinNames = pins ?? new string[0];
            if (description != null) fn.Properties.FUNC_TEXT = Localized(description);
            if (main && !String.IsNullOrWhiteSpace(partNumber)) fn.AddArticleReference(partNumber, articleVariant, 1);
            page.FunctionsList.Add(fn);
            page.PlacementsList.Add(fn);
            return fn;
        }

        public static BoxedDevice AddDeviceBox(Page page, string fullTag, PointD bottomLeft, PointD topRight,
            string description = null, string partNumber = null, string articleVariant = "1")
        {
            var box = new BoxedDevice
            {
                Page = page,
                Name = fullTag,
                IsMainFunction = true,
                Library = "SPECIAL",
                Symbol = "DC",
                SymbolVariant = new SymbolVariant { SymbolName = "DC" },
                Location = bottomLeft,
                BottomLeft = bottomLeft,
                TopRight = topRight,
                Bounds = new[] { bottomLeft, topRight }
            };
            if (description != null) box.Properties.FUNC_TEXT = Localized(description);
            if (!String.IsNullOrWhiteSpace(partNumber)) box.AddArticleReference(partNumber, articleVariant, 1);
            // Seed default symbol 20301 cross-reference right on box left edge to test repositioning.
            var defaultXref = new G.PropertyPlacement
            {
                DisplayedProperty = new AnyPropertyId { AsInt = 20301 },
                Location = new PointD(0.0, 0.0),
                IsDocked = true,
                IsVisible = true,
                Height = 1.45,
                Justification = G.TextBase.JustificationType.TopLeft
            };
            box.PropertyPlacementsList.Add(defaultXref);
            page.FunctionsList.Add(box);
            page.PlacementsList.Add(box);
            return box;
        }

        public static Function AddBreaker(Page page, string fullTag, PointD origin, int poles,
            string partNumber = null, string description = null, string[] pins = null, int variant = 0,
            string articleVariant = "1", bool pendingArticle = false)
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "FA" + poles.ToString(CultureInfo.InvariantCulture),
                variant, origin, description, partNumber, pins, true, articleVariant, pendingArticle);
        }

        public static Function AddPushButton(Page page, string fullTag, PointD origin, bool normallyClosed = false,
            string description = null, string partNumber = null, string[] pins = null, int variant = 0,
            string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", normallyClosed ? "SOD" : "SSD", variant,
                origin, description, partNumber, pins, true, articleVariant);
        }

        public static Function AddEmergencyStop(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, string[] pins = null, int variant = 0,
            bool main = true, string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "SONOT2", variant, origin, description, partNumber, pins, main, articleVariant);
        }

        public static Function AddPilotLamp(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, string[] pins = null, int variant = 0,
            bool main = true, string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "H", variant, origin, description, partNumber, pins, main, articleVariant);
        }

        public static Function AddContactNO(Page page, string fullTag, PointD origin,
            string description = null, string[] pins = null, int variant = 0)
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "S", variant, origin, description, null, pins, false);
        }

        public static Function AddContactNC(Page page, string fullTag, PointD origin,
            string description = null, string[] pins = null, int variant = 0)
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "O", variant, origin, description, null, pins, false);
        }

        public static TerminalStrip AddTerminalStrip(Page page, string fullTag, PointD origin, string description = null)
        {
            var strip = new TerminalStrip
            {
                Page = page,
                Name = fullTag,
                Location = origin,
                Library = "SPECIAL",
                Symbol = "TDEF",
                SymbolVariant = new SymbolVariant { SymbolName = "TDEF" },
                IsMainFunction = true
            };
            if (!String.IsNullOrWhiteSpace(description)) strip.Properties.FUNC_TEXT = Localized(description);
            page.FunctionsList.Add(strip);
            page.PlacementsList.Add(strip);
            return strip;
        }

        public static Terminal AddTerminal(Page page, string stripTag, string designation, PointD origin,
            TerminalKind kind = TerminalKind.FeedThrough, bool isMainTerminal = true, string description = null,
            FunctionDefinition functionDefinition = null, string symbol = null, int variant = 0)
        {
            var pot = kind == TerminalKind.ProtectiveEarth
                ? Eplan.EplApi.Base.Enums.PinPotentialType.PE
                : Eplan.EplApi.Base.Enums.PinPotentialType.Undefined;
            var term = new Terminal
            {
                Page = page,
                Name = stripTag + ":" + designation,
                Location = origin,
                IsMainTerminal = isMainTerminal,
                IsMainFunction = isMainTerminal,
                KindName = kind.ToString(),
                Library = "IEC_symbol",
                Symbol = kind == TerminalKind.ProtectiveEarth ? "X2_PE" : "X2_NB",
                SymbolVariant = new SymbolVariant { SymbolName = kind == TerminalKind.ProtectiveEarth ? "X2_PE" : "X2_NB" },
                Pins = new[]
                {
                    new PinBase(0, 2, PinBase.Directions.Up, pot),
                    new PinBase(0, -2, PinBase.Directions.Down, pot)
                }
            };
            term.Properties.FUNC_PINORTERMINALNUMBER = designation;
            if (!String.IsNullOrWhiteSpace(description)) term.Properties.FUNC_TEXT = Localized(description);
            page.FunctionsList.Add(term);
            page.PlacementsList.Add(term);
            return term;
        }

        public static ConnectionDefinitionPoint AddWireNumber(Page page, string designation, PointD origin,
            string color = null, bool visible = true, int variant = 0)
        {
            page.WireNumbers.Add(designation);
            page.WireNumberEntries.Add(Tuple.Create(designation, color));
            return new ConnectionDefinitionPoint { Page = page, Name = designation, Location = origin };
        }

        public static InterruptionPoint AddInterruptionUp(Page page, string name, PointD origin, bool isStarSource = false)
        {
            var pt = new InterruptionPoint { Page = page, Name = name, Location = origin, Direction = "Up", IsStarSource = isStarSource };
            page.Interruptions.Add(pt);
            page.PlacementsList.Add(pt);
            return pt;
        }

        public enum TeeStem { Down, Right, Up, Left }

        public static SymbolReference AddCorner(Page page, PointD origin, bool opensRight, bool opensUp)
        {
            var pt = new SymbolReference { Page = page, Location = origin, Symbol = "CORNER", SymbolVariant = new SymbolVariant { SymbolName = "CORNER" } };
            page.PlacementsList.Add(pt);
            return pt;
        }

        public static SymbolReference AddTee(Page page, PointD origin, TeeStem stem)
        {
            var pt = new SymbolReference { Page = page, Location = origin, Symbol = "TEE_" + stem, SymbolVariant = new SymbolVariant { SymbolName = "TEE_" + stem } };
            page.PlacementsList.Add(pt);
            return pt;
        }

        public static InterruptionPoint AddInterruptionDown(Page page, string name, PointD origin, bool isStarSource = false)
        {
            var pt = new InterruptionPoint { Page = page, Name = name, Location = origin, Direction = "Down", IsStarSource = isStarSource };
            page.Interruptions.Add(pt);
            page.PlacementsList.Add(pt);
            return pt;
        }

        public static Cable AddCableDefinition(Page page, string fullTag, PointD start, PointD end, bool main,
            string type = null, string length = null, int wireCount = 0, string description = null,
            string partNumber = null, string articleVariant = "1")
        {
            var cable = new Cable
            {
                Page = page,
                Name = fullTag,
                IsMainFunction = main,
                Start = start,
                End = end,
                Location = start,
                CableType = type,
                Length = length,
                WireCount = wireCount,
                Library = "SPECIAL",
                Symbol = "CABDL",
                SymbolVariant = new SymbolVariant { SymbolName = "CABDL" }
            };
            if (main)
            {
                cable.Properties.FUNC_CABLETYPE = type;
                cable.Properties.FUNC_CABLEWIRECOUNT = wireCount.ToString(CultureInfo.InvariantCulture);
                if (!String.IsNullOrWhiteSpace(length)) cable.Properties.FUNC_CABLELENGTH = length;
                if (description != null) cable.Properties.FUNC_TEXT = Localized(description);
                if (!String.IsNullOrWhiteSpace(partNumber)) cable.AddArticleReference(partNumber, articleVariant, 1);
            }
            page.FunctionsList.Add(cable);
            page.PlacementsList.Add(cable);
            return cable;
        }

        public static LocationBox AddLocationBox(Page page, string plant, string location, PointD bottomLeft, PointD topRight, string label = null)
        {
            var box = new LocationBox
            {
                Page = page,
                Name = "=" + plant + "+" + location,
                VisibleName = "+" + location,
                BottomLeft = bottomLeft,
                TopRight = topRight,
                Location = new PointD(bottomLeft.X, topRight.Y),
                Caption = label
            };
            page.LocationBoxes.Add(box);
            page.PlacementsList.Add(box);
            return box;
        }

        public static Function AddPanelPlate(Page page, string fullTag, PointD bottomLeft, PointD topRight, string text = null)
        {
            var pan = new Function
            {
                Page = page,
                Name = fullTag,
                Library = "SPECIAL",
                Symbol = "PAN",
                SymbolVariant = new SymbolVariant { SymbolName = "PAN" },
                Location = bottomLeft,
                Bounds = new[] { bottomLeft, topRight }
            };
            if (!String.IsNullOrWhiteSpace(text)) pan.Properties.FUNC_TEXT = Localized(text);
            // Seed default tiny unscaled 20010 placement on PAN to verify cleanup removes corner speck.
            var defaultPanTag = new G.PropertyPlacement
            {
                DisplayedProperty = new AnyPropertyId { AsInt = 20010 },
                Location = new PointD(0.0, 0.0),
                IsDocked = true,
                IsVisible = true,
                Height = 2.0
            };
            pan.PropertyPlacementsList.Add(defaultPanTag);
            page.FunctionsList.Add(pan);
            page.PlacementsList.Add(pan);
            return pan;
        }

        public static G.Text AddZoneLabel(Page page, string text, PointD anchor, double height = 1.6)
        {
            var lbl = new G.Text { Page = page, Contents = Localized(text), Location = anchor, Height = height };
            page.ZoneLabels.Add(lbl);
            page.PlacementsList.Add(lbl);
            return lbl;
        }

        public static G.PropertyPlacement ShowArticlePartNr(SymbolReference symbol, PointD offset, double height = 1.6,
            G.TextBase.JustificationType justification = G.TextBase.JustificationType.TopLeft)
        {
            return EplanApiToolkit.AppendProperty(symbol, Properties.Function.FUNC_ARTICLE_PARTNR, offset, height, justification);
        }

        public static void ArrangeLeftLabels(Function function, double left = -4, double top = 4, double spacing = 2.8, double height = 1.6)
        {
            if (function == null || !function.IsValid) return;
            if (!function.UseLocalPropertyPlacements) function.SwitchLocalPropertyPlacements(true);
            foreach (var old in function.PropertyPlacements.Where(p =>
                p.DisplayedProperty.AsInt == 20005 || p.DisplayedProperty.AsInt == 20006 ||
                p.DisplayedProperty.AsInt == 20009 || p.DisplayedProperty.AsInt == 20010 ||
                p.DisplayedProperty.AsInt == 20012 || p.DisplayedProperty.AsInt == 20011 ||
                p.DisplayedProperty.AsInt == 20031 || p.DisplayedProperty.AsInt == 20100 ||
                p.DisplayedProperty.AsInt == 20101 || p.DisplayedProperty.AsInt == 20106).ToArray())
                old.Remove();
            var align = G.TextBase.JustificationType.TopRight;
            EplanApiToolkit.AppendProperty(function, new AnyPropertyId { AsInt = 20010 }, new PointD(left, top), height, align);
            EplanApiToolkit.AppendProperty(function, Properties.Function.FUNC_TEXT, new PointD(left, top - spacing), height, align);
            int lines = 1;
            if (!function.Properties.FUNC_TEXT.IsEmpty)
            {
                string norm = function.Properties.FUNC_TEXT.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
                for (int i = 0; i < norm.Length; i++) if (norm[i] == '\n') lines++;
            }
            if (function.ArticleReferences.Length != 0 || !function.Properties.FUNC_ARTICLE_PARTNR[1].IsEmpty)
                ShowArticlePartNr(function, new PointD(left, top - (1 + lines) * spacing), height, align);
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

        internal static string WrapTextToWidth(string text, double maxWidthMm, double heightMm, int maxLines = 3)
        {
            if (String.IsNullOrWhiteSpace(text)) return text ?? "";
            if (!(maxWidthMm > 0) || Double.IsInfinity(maxWidthMm) || !(heightMm > 0) || Double.IsInfinity(heightMm))
                return text;
            if (maxLines < 1) maxLines = 1;
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            if (EstimateTextWidthMm(normalized, heightMm) <= maxWidthMm)
                return text;
            var outputLines = new List<string>();
            string[] paragraphs = normalized.Split('\n');
            for (int p = 0; p < paragraphs.Length; p++)
            {
                string para = paragraphs[p].Trim();
                if (para.Length == 0) { outputLines.Add(""); continue; }
                if (EstimateTextWidthMm(para, heightMm) <= maxWidthMm) { outputLines.Add(para); continue; }
                var tokens = new List<string>();
                int idx = 0;
                while (idx < para.Length)
                {
                    char ch = para[idx];
                    if (Char.IsWhiteSpace(ch))
                    {
                        while (idx < para.Length && Char.IsWhiteSpace(para[idx])) idx++;
                        tokens.Add(" ");
                    }
                    else if (IsWideCjkChar(ch))
                    {
                        tokens.Add(ch.ToString());
                        idx++;
                    }
                    else
                    {
                        int start = idx;
                        while (idx < para.Length && !Char.IsWhiteSpace(para[idx]) && !IsWideCjkChar(para[idx])) idx++;
                        tokens.Add(para.Substring(start, idx - start));
                    }
                }
                string current = "";
                for (int t = 0; t < tokens.Count; t++)
                {
                    string tok = tokens[t];
                    if (tok == " " && current.Length == 0) continue;
                    string candidate = current + tok;
                    if (EstimateTextWidthMm(candidate, heightMm) <= maxWidthMm)
                    {
                        current = candidate;
                        continue;
                    }
                    if (current.Trim().Length > 0)
                    {
                        outputLines.Add(current.TrimEnd());
                        current = tok == " " ? "" : tok;
                        if (current.Length > 0 && EstimateTextWidthMm(current, heightMm) > maxWidthMm)
                        {
                            string piece = "";
                            for (int c = 0; c < current.Length; c++)
                            {
                                string next = piece + current[c];
                                if (piece.Length > 0 && EstimateTextWidthMm(next, heightMm) > maxWidthMm)
                                {
                                    outputLines.Add(piece);
                                    piece = current[c].ToString();
                                }
                                else piece = next;
                            }
                            current = piece;
                        }
                    }
                    else
                    {
                        string piece = "";
                        for (int c = 0; c < tok.Length; c++)
                        {
                            string next = piece + tok[c];
                            if (piece.Length > 0 && EstimateTextWidthMm(next, heightMm) > maxWidthMm)
                            {
                                outputLines.Add(piece);
                                piece = tok[c].ToString();
                            }
                            else piece = next;
                        }
                        current = piece;
                    }
                }
                if (current.Trim().Length > 0) outputLines.Add(current.TrimEnd());
            }
            if (outputLines.Count > maxLines)
            {
                var merged = new List<string>();
                for (int i = 0; i < maxLines - 1; i++) merged.Add(outputLines[i]);
                var tailParts = new List<string>();
                for (int i = maxLines - 1; i < outputLines.Count; i++)
                    if (!String.IsNullOrWhiteSpace(outputLines[i])) tailParts.Add(outputLines[i].Trim());
                merged.Add(String.Join(" ", tailParts.ToArray()));
                outputLines = merged;
            }
            return String.Join("\n", outputLines.ToArray());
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
                    if (prevCjk && nextCjk) prevSpace = false;
                    else if (!prevSpace && sb.Length > 0 && nextIdx < norm.Length) { sb.Append(' '); prevSpace = true; }
                }
                else if (Char.IsWhiteSpace(ch))
                {
                    if (!prevSpace && sb.Length > 0) { sb.Append(' '); prevSpace = true; }
                }
                else { sb.Append(ch); prevSpace = false; }
            }
            string singleLine = sb.ToString().Trim();
            if (!(maxMm > 0.0) || Double.IsInfinity(maxMm) || !(fontHeightMm > 0.0) || Double.IsInfinity(fontHeightMm))
                return singleLine;
            if (EstimateTextWidthMm(singleLine, fontHeightMm) <= maxMm) return singleLine;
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

        private static void RequireArea(PointD bottomLeft, PointD topRight)
        {
            if (Double.IsNaN(bottomLeft.X) || Double.IsInfinity(bottomLeft.X) ||
                Double.IsNaN(bottomLeft.Y) || Double.IsInfinity(bottomLeft.Y) ||
                Double.IsNaN(topRight.X) || Double.IsInfinity(topRight.X) ||
                Double.IsNaN(topRight.Y) || Double.IsInfinity(topRight.Y) ||
                !(topRight.X > bottomLeft.X && topRight.Y > bottomLeft.Y))
                throw new ArgumentException("Supply a finite positive width and height.");
        }

        internal static MultiLangString Localized(string value)
        {
            var ml = new MultiLangString();
            ml.AddString(ISOCode.Language.L_en_US, value);
            ml.AddString(ISOCode.Language.L_zh_CN, value);
            return ml;
        }
    }

    public static class EplanProjectCli
    {
        internal static void EnsurePanelLegendForm(Project project, string form)
        {
            project.EnsuredLegendForms.Add(form);
        }

        internal static Article[] SafeProjectArticles(Project project)
        {
            return project.ArticlesMap.Values.ToArray();
        }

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
            return !String.IsNullOrWhiteSpace(path) && File.Exists(path);
        }

        internal static bool HasMacroVariant(string path, string repType, int variant)
        {
            if (String.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            string text = File.ReadAllText(path);
            return text.Contains("RepresentationType=\"" + repType + "\"");
        }

        internal static double[] VerifiedDrawingBounds(Page page)
        {
            return page.Project == null ? null : page.Project.VerifiedBoundsOverride;
        }
    }

    public static class EplanStandardGenerators
    {
        internal static void FitEmbeddedPanelLegends(Page page, string panelName) { }
    }

    public static partial class EplanApiToolkit
    {
        public sealed class MacroOriginOffsetCache { }

        public sealed class CableCoreMap
        {
            public readonly List<Tuple<string, string, PointD>> Entries = new List<Tuple<string, string, PointD>>();
            public void Add(ConnectionDefinitionPoint point, string core)
            {
                Entries.Add(Tuple.Create(point.Name, core, point.Location));
            }
        }

        public sealed class DxfEntity
        {
            public DxfEntity() { LineWidth = 0.25; }
            public string Type { get; set; }
            public PointD[] Points { get; set; }
            public double[] Bulges { get; set; }
            public bool Closed { get; set; }
            public double Radius { get; set; }
            public double StartAngle { get; set; }
            public double EndAngle { get; set; }
            public string Text { get; set; }
            public double TextHeight { get; set; }
            public double Rotation { get; set; }
            public short ColorId { get; set; }
            public double LineWidth { get; set; }
        }

        internal static G.PropertyPlacement AppendProperty(SymbolReference symbol, AnyPropertyId prop,
            PointD offset, double height, G.TextBase.JustificationType align)
        {
            var p = new G.PropertyPlacement
            {
                DisplayedProperty = prop,
                Location = offset,
                Height = height,
                Justification = align,
                IsVisible = true
            };
            symbol.PropertyPlacementsList.Add(p);
            return p;
        }

        public static IList<G.Line> DashedLineC(Page page, PointD start, PointD end, short colorId,
            double width, double dash = 2.6, double gap = 1.6)
        {
            var line = new G.Line();
            line.Create(page, start, end);
            line.Pen = new G.Pen(colorId, 1, 1.0, width, 0);
            return new List<G.Line> { line };
        }

        public static IList<G.Line> DashedRectC(Page page, PointD first, PointD opposite, short colorId,
            double width, double dash = 3.0, double gap = 1.8)
        {
            var pts = new[] { first, new PointD(opposite.X, first.Y), opposite, new PointD(first.X, opposite.Y) };
            var list = new List<G.Line>();
            for (int i = 0; i < 4; i++)
            {
                var line = new G.Line();
                line.Create(page, pts[i], pts[(i + 1) % 4]);
                line.Pen = new G.Pen(colorId, 1, 1.0, width, 0);
                list.Add(line);
            }
            return list;
        }

        public static IList<Placement> RenderDxfGeometry(Page page, IEnumerable<DxfEntity> entities, PointD offset, double scale)
        {
            var list = entities.ToList();
            if (page.Project != null && page.PageType == DocumentTypeManager.DocumentType.PanelLayout && !String.IsNullOrEmpty(page.Counter))
                page.Project.RenderedDxfCalls.Add(Tuple.Create(page, (IList<DxfEntity>)list, offset, scale));
            var result = new List<Placement>();
            foreach (var e in list)
            {
                var pts = e.Points.Select(p => new PointD(offset.X + p.X * scale, offset.Y + p.Y * scale)).ToArray();
                double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X);
                double minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
                if (String.Equals(e.Type, "CIRCLE", StringComparison.OrdinalIgnoreCase))
                {
                    minX -= e.Radius * scale; maxX += e.Radius * scale;
                    minY -= e.Radius * scale; maxY += e.Radius * scale;
                }
                var pl = new Placement { Page = page, Location = pts[0], Bounds = new[] { new PointD(minX, minY), new PointD(maxX, maxY) } };
                page.PlacementsList.Add(pl);
                result.Add(pl);
            }
            return result;
        }

        public static Function PlaceAlignedArticle(Function panel, Page page, string partNr, string variant,
            int macroVariant, PointD initial, PointD target, bool alignToLeft, double tol,
            MacroOriginOffsetCache cache, string sha)
        {
            Article art = EplanProjectCli.GetOrCreateProjectArticle(page.Project, partNr, variant);
            double w = (double)art.Properties.ARTICLE_WIDTH;
            double h = (double)art.Properties.ARTICLE_HEIGHT;
            if (w <= 0) w = 30.0;
            if (h <= 0) h = 30.0;
            double left = alignToLeft ? target.X : target.X - w / 2.0;
            double bottom = target.Y - h / 2.0;
            var fn = new Function
            {
                Page = page,
                Location = target,
                Library = "SPECIAL",
                Symbol = "PANP",
                SymbolVariant = new SymbolVariant { SymbolName = "PANP" },
                IsMainFunction = false,
                Bounds = new[] { new PointD(left, bottom), new PointD(left + w, bottom + h) }
            };
            fn.AddArticleReference(partNr, variant, 1);
            page.FunctionsList.Add(fn);
            page.PlacementsList.Add(fn);
            return fn;
        }

        public static int CleanMacroMetadata(IEnumerable<Placement> placements, Predicate<G.TextBase> isMetadata,
            Predicate<G.Image> isUnusableImage = null)
        {
            return 0;
        }

        public static void NumberPanelRows(Function panel, IEnumerable<Function> articles, double tol)
        {
            if (panel.Page != null && panel.Page.Project != null)
                panel.Page.Project.NumberPanelRowsCalls++;
        }

        public static void EmbedPanelLegend(Project project, Page page, Function panel, string formName, PointD position)
        {
            project.EmbeddedLegends.Add(Tuple.Create(page, panel, formName, position));
            double s = page.Properties.PAGE_SCALE;
            if (s <= 0.0) s = 1.0;
            // Simulate STANDARD_PANEL_4COL geometry (x = +12..+172 mm, y = -46..+10 mm paper).
            var legendStub = new ReportBlockReference
            {
                Page = page,
                Location = position,
                Bounds = new[]
                {
                    new PointD(position.X + 12.0 * s, position.Y - 46.0 * s),
                    new PointD(position.X + 172.0 * s, position.Y + 10.0 * s)
                }
            };
            page.PlacementsList.Add(legendStub);
        }
    }
}
"""


TEST_DRIVER = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using EplanEngineering.Runtime;
using D = EplanEngineering.Runtime.EplanSchematicDsl;

public static class Program
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }

    private static void AssertNear(double actual, double expected, double tol, string message)
    {
        if (Math.Abs(actual - expected) > tol)
            throw new InvalidOperationException(String.Format(CultureInfo.InvariantCulture,
                "ASSERTION FAILED: {0} (expected {1:0.###}, actual {2:0.###})", message, expected, actual));
    }

    private static void AssertThrows<TException>(Action action, string label) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        throw new InvalidOperationException("Expected " + typeof(TException).Name + " for: " + label);
    }

    private static D.OperatorDoorDeviceSpec[] FullSuiteDevices()
    {
        return new[]
        {
            new D.OperatorDoorDeviceSpec
            {
                DeviceTag = "=LINE01+d01-700HMI1",
                Kind = D.OperatorDeviceKind.HmiPanel,
                Description = "操作员触摸屏 7寸",
                PartNumber = "HMI-7IN-24V",
                FaceWidthMm = 214.0,
                FaceHeightMm = 158.0,
                CutoutShape = D.DoorCutoutShape.Rectangular,
                CutoutWidthMm = 205.0,
                CutoutHeightMm = 148.0,
                PositiveNet = "24V0101",
                ZeroNet = "0V0101",
                EarthNet = "PE",
                SupplyPins = new[] { "L+", "M" },
                EarthPin = "PE",
                SupplyBreakerTag = "=LINE01+c01-700QF1",
                SupplyBreakerPart = "MCB-1P-4A",
                IpAddress = "192.168.10.20"
            },
            new D.OperatorDoorDeviceSpec
            {
                DeviceTag = "=LINE01+d01-700HL1",
                Kind = D.OperatorDeviceKind.StackLight,
                Description = "三色声光报警灯",
                PartNumber = "TL-3C-BUZ-24V",
                FaceWidthMm = 70.0,
                FaceHeightMm = 70.0,
                CutoutShape = D.DoorCutoutShape.Circular,
                CutoutWidthMm = 22.5,
                ZeroNet = "0V0102",
                TierNets = new[] { "DO_TL_RD", "DO_TL_YE", "DO_TL_GN", "DO_TL_BUZ" },
                TierLabels = new[] { "红灯", "黄灯", "绿灯", "蜂鸣" },
                TierPins = new[] { "R", "Y", "G", "B" },
                CommonPin = "COM"
            },
            new D.OperatorDoorDeviceSpec
            {
                DeviceTag = "=LINE01+d01-700SA1",
                Kind = D.OperatorDeviceKind.SelectorSwitch,
                Description = "手自动选择开关",
                PartNumber = "SEL-3POS-22",
                PositiveNet = "24V0102",
                DiNet = "DI_MODE_MAN",
                SecondDiNet = "DI_MODE_AUTO",
                ContactPins = new[] { "13", "14" },
                SecondContactPins = new[] { "23", "24" }
            },
            new D.OperatorDoorDeviceSpec
            {
                DeviceTag = "=LINE01+d01-700SB0",
                Kind = D.OperatorDeviceKind.EmergencyStop,
                Description = "柜门急停按钮",
                PartNumber = "ESTOP-NC-22",
                PositiveNet = "24V_SF",
                DiNet = "ESTOP_CH1",
                SecondDiNet = "ESTOP_CH2",
                ContactPins = new[] { "11", "12" },
                SecondContactPins = new[] { "21", "22" }
            },
            new D.OperatorDoorDeviceSpec
            {
                DeviceTag = "=LINE01+d01-700HL2",
                Kind = D.OperatorDeviceKind.PilotLamp,
                Description = "故障指示灯",
                PartNumber = "LAMP-RD-24V",
                LampDoNet = "DO_FAULT",
                ZeroNet = "0V0102",
                LampColor = "RD"
            },
            new D.OperatorDoorDeviceSpec
            {
                DeviceTag = "=LINE01+d01-700SB1",
                Kind = D.OperatorDeviceKind.IlluminatedButton,
                Description = "循环启动按钮",
                PartNumber = "PB-ILLUM-GN-24V",
                PositiveNet = "24V0102",
                DiNet = "DI_START",
                LampDoNet = "DO_RUN_LAMP",
                ZeroNet = "0V0102",
                LampColor = "GN"
            },
            new D.OperatorDoorDeviceSpec
            {
                DeviceTag = "=LINE01+d01-700SB2",
                Kind = D.OperatorDeviceKind.PushButtonNC,
                Description = "循环停止按钮",
                PartNumber = "PB-NC-RD-22",
                PositiveNet = "24V0102",
                DiNet = "DI_STOP"
            },
            new D.OperatorDoorDeviceSpec
            {
                DeviceTag = "=LINE01+d01-700SB3",
                Kind = D.OperatorDeviceKind.PushButtonNO,
                Description = "报警复位按钮",
                PartNumber = "PB-NO-BL-22",
                PositiveNet = "24V0102",
                DiNet = "DI_RESET"
            }
        };
    }

    private static D.OperatorDoorConfig CreateFullConfig(string tempRoot)
    {
        return new D.OperatorDoorConfig
        {
            Plant = "LINE01",
            CabinetLocation = "c01",
            DoorLocation = "d01",
            DoorWidthMm = 700.0,
            DoorHeightMm = 700.0,
            DoorMarginMm = 40.0,
            HorizontalPitchMm = 45.0,
            VerticalPitchMm = 55.0,
            StripTag = "=LINE01+c01-700XT1",
            FeedTerminalPart = "TERM-2.5-GY",
            EarthTerminalPart = "TERM-2.5-PE",
            DoorCableTag = "=LINE01+c01-700W1",
            DoorCableType = "LIYY 25x0.75",
            DoorCableLength = "2.5",
            DoorCablePartNumber = "CBL-25X0.75",
            MaxSchematicColumnsPerPage = 6,
            Devices = FullSuiteDevices()
        };
    }

    private static void Case01_FullDualOutput(string tempRoot)
    {
        // Verify default AllowProceduralFallback is false and refuses missing RT=6 door macros.
        var gateProject = new Project
        {
            ProjectDirectoryPath = tempRoot,
            VerifiedBoundsOverride = new[] { 16.0, 36.0, 404.0, 283.0 }
        };
        var gateCfg = CreateFullConfig(tempRoot);
        Assert(!gateCfg.AllowProceduralFallback, "OperatorDoorConfig.AllowProceduralFallback must default to false");
        gateCfg.GenerateSchematic = false;
        string refusalMsg = null;
        try
        {
            D.BuildOperatorAndDoorPages(gateProject, gateCfg);
        }
        catch (InvalidOperationException ex)
        {
            refusalMsg = ex.Message;
        }
        Assert(refusalMsg != null, "Default BuildOperatorAndDoorPages must refuse missing RT=6 door macros");
        Assert(refusalMsg.Contains("MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED"), "Refusal message must contain standard code");
        Assert(refusalMsg.Contains("=LINE01+d01-700HMI1 (HMI-7IN-24V)"), "Refusal message must list missing HMI part");
        Assert(refusalMsg.Contains("=LINE01+d01-700SB3 (PB-NO-BL-22)"), "Refusal message must list all missing door parts");
        Assert(gateProject.Pages.Length == 0, "Refused door build must not create orphan /805 pages");

        var project = new Project
        {
            ProjectDirectoryPath = tempRoot,
            VerifiedBoundsOverride = new[] { 16.0, 36.0, 404.0, 283.0 }
        };
        var cfg = CreateFullConfig(tempRoot);
        cfg.AllowProceduralFallback = true;
        var res = D.BuildOperatorAndDoorPages(project, cfg);

        // Columns: HMI(3) + StackLight(5) -> page 700 has HMI(3), page 701 has StackLight(5),
        // Selector(2)+EStop(2)+Lamp(1)=5 -> page 702, IllumBtn(2)+BtnNC(1)+BtnNO(1)=4 -> page 703.
        Assert(res.SchematicPages.Length == 4, "Expected 4 paginated schematic pages, got " + res.SchematicPages.Length);
        Assert(res.Blocks.Length == 4, "Expected 4 CircuitBlockResult entries");
        Assert(res.TerminalStrips.Length == 4, "Expected 4 finalized TDEF strips across 4 pages");
        Assert(res.SchematicPages[0].Counter == "700", "First schematic page counter should be 700");
        Assert(res.SchematicPages[3].Counter == "703", "Fourth schematic page counter should be 703");

        // Verify HMI supply breaker, IP note, PE terminal, and exactly 1 main function per device.
        var allSchematicFns = res.SchematicPages.SelectMany(p => p.Functions).ToArray();
        foreach (var spec in cfg.Devices)
        {
            var mains = allSchematicFns.Where(f => String.Equals(f.Name, spec.DeviceTag, StringComparison.OrdinalIgnoreCase) && f.IsMainFunction).ToArray();
            Assert(mains.Length == 1, "Expected exactly 1 main schematic function for " + spec.DeviceTag + ", found " + mains.Length);
        }

        // Verify HMI breaker + IP note + R05 right-side bordered HMI configuration note box.
        var hmiBreaker = allSchematicFns.SingleOrDefault(f => f.Name == "=LINE01+c01-700QF1" && f.Symbol == "FA1");
        Assert(hmiBreaker != null && hmiBreaker.IsMainFunction, "HMI supply breaker FA1 must be placed as main function");
        Assert(res.SchematicPages[0].ZoneLabels.Any(z => z.Contents.ToString().Contains("192.168.10.20")), "HMI IP address note missing");
        Assert(res.SchematicPages[0].Rectangles.Count >= 1, "R05 bordered HMI note box rectangle missing on /700");
        Assert(res.SchematicPages[0].ZoneLabels.Any(z => z.Contents.ToString() == "触摸屏组态与安装说明"), "R05 HMI note box title missing");
        Assert(res.SchematicPages[0].ZoneLabels.Any(z => z.Contents.ToString().Contains("HMI-7IN-24V")), "Auto-populated HMI model note missing");
        Assert(res.SchematicPages[0].ZoneLabels.Any(z => z.Contents.ToString().Contains("205×148 mm")), "Auto-populated HMI cutout note missing");

        // QA REGRESSION CHECKS on /700:
        // (a) Combined HMI LocationBox + right-side note box horizontally centered around (BottomLeft.X + TopRight.X) / 2.
        var p700Lb = res.SchematicPages[0].LocationBoxes[0];
        var p700NoteRect = res.SchematicPages[0].Rectangles[0];
        double p700CombinedCenterX = (p700Lb.BottomLeft.X + p700NoteRect.TopRight.X) / 2.0;
        double p700TargetCenterX = (cfg.SchematicBottomLeft.X + cfg.SchematicTopRight.X) / 2.0;
        Assert(Math.Abs(p700CombinedCenterX - p700TargetCenterX) <= 6.0,
            "HMI /700 combined layout centerX (" + p700CombinedCenterX + ") must stay within 6 mm of " + p700TargetCenterX);
        // (b) HMI 20301 cross-reference shifted >= 5.5 mm left of HMI box left blue border with TopRight justification.
        var hmiMainBox = res.SchematicPages[0].Functions.OfType<BoxedDevice>().Single(f => f.Name == "=LINE01+d01-700HMI1");
        var hmiXref = hmiMainBox.PropertyPlacements.Single(pp => pp.DisplayedProperty.AsInt == 20301);
        Assert(!hmiXref.IsDocked && hmiXref.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.TopRight &&
            hmiMainBox.Location.X + hmiXref.Location.X <= hmiMainBox.BottomLeft.X - 5.5 + 1e-4,
            "HMI 20301 cross-reference must sit >= 5.5 mm left of HMI blue border (TopRight)");

        // Verify PE terminal and earth part assignment.
        var peTerms = res.Blocks.SelectMany(b => b.Terminals).Where(t => t.KindName == "ProtectiveEarth").ToArray();
        Assert(peTerms.Length == 1, "Expected 1 PE transition terminal for HMI PE");
        Assert(peTerms[0].ArticleReferences.Any(a => a.PartNr == "TERM-2.5-PE"), "PE terminal must receive EarthTerminalPart");

        // Verify StackLight 4 tiers use native IEC H lamps (1 main + 3 aux, zero DC blackbox abuse) on page 701,
        // and every lamp carries a globally unique connection-point designation under =LINE01+d01-700HL1 (zero EPLAN id=4 duplicate pin errors).
        var stackLamps = res.SchematicPages[1].Functions.Where(f => f.Name == "=LINE01+d01-700HL1" && f.Symbol == "H").ToArray();
        Assert(stackLamps.Length == 4, "StackLight must place 4 native IEC H lamps (one per tier)");
        Assert(stackLamps.Count(f => f.IsMainFunction) == 1, "StackLight must have exactly 1 main H lamp to prevent BOM double counting");
        var stackPinNames = stackLamps.SelectMany(f => f.PinNames).ToArray();
        Assert(stackPinNames.Length == 8 && stackPinNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 8,
            "All 8 StackLight connection point designations must be unique (got: " + String.Join(",", stackPinNames) + ")");
        Assert(stackLamps.Select(f => f.PinNames[1]).SequenceEqual(new[] { "COM1", "COM2", "COM3", "COM4" }),
            "Multi-tier StackLight common pins must auto-disambiguate as COM1..COM4");
        Assert(!res.SchematicPages[1].Functions.Any(f => f.Name == "=LINE01+d01-700HL1" && f.Symbol == "DC"), "StackLight must not use DC blackbox");
        var buzzerLbl = res.SchematicPages[1].ZoneLabels.FirstOrDefault(z => z.Contents.ToString() == "蜂鸣");
        Assert(buzzerLbl != null && buzzerLbl.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.TopLeft,
            "StackLight tier label must sit off the vertical wire (TopLeft)");

        // Verify HMI DCP top boundary pin labels sit well below the blue pin circle (<= -4.5 mm).
        var hmiDcps = res.SchematicPages[0].Functions.Where(f => f.Name == "=LINE01+d01-700HMI1" && f.Symbol == "DCP").ToArray();
        Assert(hmiDcps.Length == 3 && hmiDcps.All(d => d.PropertyPlacements.Any(pp => pp.DisplayedProperty.AsInt == 20022 && pp.Location.Y <= -4.5)),
            "HMI DCP pin labels must sit clearly below the blue boundary dot (offset Y <= -4.5 mm)");

        // Verify IlluminatedButton has main SSD contact + auxiliary H lamp on same page.
        var illumContact = res.SchematicPages[3].Functions.SingleOrDefault(f => f.Name == "=LINE01+d01-700SB1" && f.Symbol == "SSD" && f.IsMainFunction);
        var illumLamp = res.SchematicPages[3].Functions.SingleOrDefault(f => f.Name == "=LINE01+d01-700SB1" && f.Symbol == "H" && !f.IsMainFunction);
        Assert(illumContact != null && illumLamp != null, "IlluminatedButton must have main SSD contact and auxiliary H lamp");

        // Verify 3-pos SelectorSwitch has 2 contacts (1 main + 1 aux) and dual-ch EmergencyStop has SONOT2 + O.
        var selContacts = res.SchematicPages[2].Functions.Where(f => f.Name == "=LINE01+d01-700SA1").ToArray();
        Assert(selContacts.Length == 2 && selContacts.Count(f => f.IsMainFunction) == 1, "3-pos SelectorSwitch must have 1 main + 1 aux contact");
        var estopMain = res.SchematicPages[2].Functions.SingleOrDefault(f => f.Name == "=LINE01+d01-700SB0" && f.Symbol == "SONOT2" && f.IsMainFunction);
        var estopAux = res.SchematicPages[2].Functions.SingleOrDefault(f => f.Name == "=LINE01+d01-700SB0" && f.Symbol == "O" && !f.IsMainFunction);
        Assert(estopMain != null && estopAux != null, "2-channel EmergencyStop must have SONOT2 main and O auxiliary");

        // Verify Door Cable definitions lie strictly outside +d01 LocationBox and CoreMap tracks all cores including GNYE.
        // Total terminals: HMI(3) + Stack(5) + Sel(4) + Estop(4) + Lamp(2) + Illum(4) + BtnNC(2) + BtnNO(2) = 26 cores.
        var allCables = res.Blocks.SelectMany(b => b.Cables).ToArray();
        Assert(allCables.Count(c => c.IsMainFunction) == 1, "Door cable must have exactly 1 main CABDL");
        var mainCable = allCables.Single(c => c.IsMainFunction);
        Assert(mainCable.WireCount == 26, "Door cable WireCount should be 26, got " + mainCable.WireCount);
        Assert(cfg.CoreMap.Entries.Count == 26, "CoreMap should register 26 crossings, got " + cfg.CoreMap.Entries.Count);
        Assert(cfg.CoreMap.Entries.Any(e => e.Item2 == "GNYE"), "CoreMap must include GNYE for PE conductor");
        foreach (var pg in res.SchematicPages)
        {
            Assert(pg.LocationBoxes.Count == 1, "Each schematic page must have +d01 LocationBox");
            var lb = pg.LocationBoxes[0];
            foreach (var c in pg.Functions.OfType<Cable>())
            {
                Assert(c.Start.Y > lb.TopRight.Y || c.Start.Y < lb.BottomLeft.Y,
                    "CABDL cable line must lie strictly outside +d01 LocationBox");
            }
        }

        // Verify /805 door layout page.
        Assert(res.DoorPage != null, "DoorPage must be generated");
        Assert(res.DoorPage.PageType == DocumentTypeManager.DocumentType.PanelLayout, "DoorPage must be PanelLayout");
        Assert(res.DoorPage.Counter == "805", "DoorPage counter should be 805");
        Assert(res.DoorPlan != null && res.DoorPlan.Cutouts.Length == 8, "DoorPlan must contain 8 cutouts");
        Assert(res.DoorPlacements.Length == 8, "DoorPage must place 8 PANP devices");
        Assert(res.DoorPage.Functions.Any(f => f.Symbol == "PAN" && f.Name == "=LINE01+d01-805DR1"), "Native PAN door envelope missing");

        // Verify all PANP are non-main, have 20450 captions 1..8, and synced FUNC_TEXT with main schematic functions.
        for (int i = 0; i < res.DoorPlacements.Length; i++)
        {
            var ap = res.DoorPlacements[i];
            var cutout = res.DoorPlan.Cutouts[i];
            Assert(!ap.IsMainFunction, "PANP placement must be non-main: " + ap.Name);
            Assert(ap.Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID == cutout.LegendNumber.ToString(CultureInfo.InvariantCulture),
                "Caption ID mismatch on " + ap.Name);
            Assert(ap.PropertyPlacements.Any(p => p.DisplayedProperty.AsInt == 20450 && p.IsVisible),
                "Visible 20450 PropertyPlacement missing on " + ap.Name);

            var mainFn = allSchematicFns.Single(f => String.Equals(f.Name, ap.Name, StringComparison.OrdinalIgnoreCase) && f.IsMainFunction);
            Assert(ap.Properties.FUNC_TEXT.ToString() == mainFn.Properties.FUNC_TEXT.ToString(),
                "FUNC_TEXT (20011) must sync between /805 PANP and schematic main function for " + ap.Name);
        }

        // Verify cutout callouts, R05 top header + machining note box, circular arcs, procedural RT=6 macros created on disk, NumberPanelRows, and STANDARD_PANEL_4COL legend.
        var doorHeaderLbl = res.DoorPage.ZoneLabels.Single(z => z.Contents.ToString().Contains("+d01 柜门正面布置与开孔加工图（1:"));
        int doorScale = res.DoorPlan.Scale;
        AssertNear(doorHeaderLbl.Location.X / doorScale, 16.0 + 13.0, 1e-4, "/805 header left margin must be OriginXPaper + 13.0 mm (>= 8.0 mm PDF)");
        AssertNear(doorHeaderLbl.Location.Y / doorScale, 283.0 - 12.5, 1e-4, "/805 header top margin must be frameTop - 12.5 mm (>= 8.0 mm PDF)");
        var doorPanFn = res.DoorPage.Functions.Single(f => f.Symbol == "PAN" && f.Name == "=LINE01+d01-805DR1");
        Assert(doorPanFn.PropertyPlacements.All(pp => !pp.IsVisible),
            "/805 PAN door plate must hide default tiny unscaled 20010 tag speck");
        Assert(res.DoorPage.Rectangles.Count >= 1, "R05 bottom-right machining note box rectangle missing on /805");
        var doorNoteRect = res.DoorPage.Rectangles[res.DoorPage.Rectangles.Count - 1];
        Assert(doorNoteRect.BottomLeft.Y / doorScale >= 54.0 - 1e-4,
            "/805 machining note box bottom must sit >= 54 mm paper (>= 8.0 mm PDF above title block), got " + (doorNoteRect.BottomLeft.Y / doorScale));
        Assert(doorNoteRect.TopRight.X / doorScale <= 404.0 - 13.0 + 1e-4,
            "/805 machining note box right edge must inset >= 13 mm paper from right frame (>= 8.0 mm PDF), got " + (doorNoteRect.TopRight.X / doorScale));
        var doorLegendPlacement = res.DoorPage.AllFirstLevelPlacements.OfType<ReportBlockReference>().Last();
        double doorLegendRightPaper = doorLegendPlacement.GetBoundingBox().Max(pt => pt.X) / doorScale;
        Assert(doorLegendRightPaper <= 404.0 - 13.0 + 1e-4,
            "/805 embedded legend right edge must stay >= 13 mm inside right frame, got " + doorLegendRightPaper);
        Assert(res.DoorPage.ZoneLabels.Any(z => z.Contents.ToString() == "加工与装配核对要点"),
            "R05 machining note box title missing on /805");
        Assert(res.DoorPage.ZoneLabels.Any(z => z.Contents.ToString() == "开孔 205×148 mm"), "HMI rectangular cutout callout missing");
        Assert(res.DoorPage.ZoneLabels.Any(z => z.Contents.ToString() == "开孔 Ø22.5 mm"), "Circular Ø22.5 cutout callout missing");
        Assert(res.DoorPage.Arcs.Count == 7, "Expected 7 circular cutout arcs (all except rectangular HMI), got " + res.DoorPage.Arcs.Count);
        Assert(project.NumberPanelRowsCalls == 1, "NumberPanelRows must be called once");
        Assert(project.EnsuredLegendForms.Contains("STANDARD_PANEL_4COL"), "EnsurePanelLegendForm must be called");
        Assert(project.EmbeddedLegends.Count == 1 && project.EmbeddedLegends[0].Item3 == "STANDARD_PANEL_4COL",
            "Embedded STANDARD_PANEL_4COL legend must be placed on /805");
        string macroDir = Path.Combine(tempRoot, "DOC", "DoorMacros");
        Assert(Directory.Exists(macroDir) && Directory.GetFiles(macroDir, "*.ema").Length >= 4,
            "Procedural RT=6 door faceplate macros must be materialized on disk");
    }

    private static void Case02_PureLayoutMathPitchMarginsAndWrap()
    {
        var cfg = new D.OperatorDoorConfig
        {
            DoorWidthMm = 700.0,
            DoorHeightMm = 700.0,
            DoorMarginMm = 40.0,
            HorizontalPitchMm = 45.0,
            VerticalPitchMm = 55.0,
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE01+d01-700HMI1",
                    Kind = D.OperatorDeviceKind.HmiPanel,
                    FaceWidthMm = 214.0,
                    FaceHeightMm = 158.0,
                    CutoutWidthMm = 205.0,
                    CutoutHeightMm = 148.0
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE01+d01-700SA1",
                    Kind = D.OperatorDeviceKind.SelectorSwitch
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE01+d01-700SB0",
                    Kind = D.OperatorDeviceKind.EmergencyStop
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE01+d01-700HL1",
                    Kind = D.OperatorDeviceKind.PilotLamp
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE01+d01-700SB1",
                    Kind = D.OperatorDeviceKind.IlluminatedButton
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE01+d01-700SB2",
                    Kind = D.OperatorDeviceKind.PushButtonNC
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE01+d01-700SB3",
                    Kind = D.OperatorDeviceKind.PushButtonNO
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE01+d01-700TL1",
                    Kind = D.OperatorDeviceKind.StackLight,
                    CutoutShape = D.DoorCutoutShape.None,
                    RowGroup = 3
                }
            }
        };

        var plan = D.PlanDoorFrontLayout(cfg, 260.0, 180.0);
        Assert(plan.Scale == 6 || plan.Scale == 8 || plan.Scale == 4 || plan.Scale == 5,
            "Unexpected standard scale: " + plan.Scale);
        Assert(plan.Cutouts.Length == 8, "Expected 8 planned cutouts");

        // Single HMI in RowGroup 0 must be dead-centered horizontally and in upper ergonomic half.
        var hmi = plan.Cutouts[0];
        Assert(hmi.ShortTag == "700HMI1", "ShortTag should be 700HMI1");
        Assert(hmi.CutoutShape == D.DoorCutoutShape.Rectangular, "HMI should default to Rectangular cutout");
        Assert(hmi.CutoutCallout == "开孔 205×148 mm", "HMI callout mismatch: " + hmi.CutoutCallout);
        AssertNear(hmi.CenterXMm, 350.0, 1e-6, "HMI must be centered horizontally on 700 mm door");
        Assert(hmi.CenterYMm > 420.0 && hmi.CenterYMm < 660.0, "HMI must be in upper ergonomic zone");

        // Row 1 (SA1, SB0, HL1): aligned Y, exact 45 mm pitch, Ø22.5 default cutout.
        var r1 = new[] { plan.Cutouts[1], plan.Cutouts[2], plan.Cutouts[3] };
        AssertNear(r1[0].CenterYMm, r1[1].CenterYMm, 1e-6, "Row 1 Y must align");
        AssertNear(r1[1].CenterYMm, r1[2].CenterYMm, 1e-6, "Row 1 Y must align");
        AssertNear(r1[1].CenterXMm - r1[0].CenterXMm, 45.0, 1e-6, "Row 1 horizontal pitch must be exact 45 mm");
        AssertNear(r1[2].CenterXMm - r1[1].CenterXMm, 45.0, 1e-6, "Row 1 horizontal pitch must be exact 45 mm");
        Assert(r1[0].CutoutCallout == "开孔 Ø22.5 mm", "Default circular callout mismatch");

        // Row 2 (SB1, SB2, SB3): exact 55 mm vertical pitch below Row 1, exact 45 mm horizontal pitch.
        var r2 = new[] { plan.Cutouts[4], plan.Cutouts[5], plan.Cutouts[6] };
        AssertNear(r1[0].CenterYMm - r2[0].CenterYMm, 55.0, 1e-6, "Vertical pitch between control rows must be exact 55 mm");
        AssertNear(r2[1].CenterXMm - r2[0].CenterXMm, 45.0, 1e-6, "Row 2 horizontal pitch must be exact 45 mm");
        AssertNear(r2[2].CenterXMm - r2[1].CenterXMm, 45.0, 1e-6, "Row 2 horizontal pitch must be exact 45 mm");

        // StackLight with CutoutShape.None.
        var tl = plan.Cutouts[7];
        Assert(tl.CutoutShape == D.DoorCutoutShape.None && tl.CutoutCallout == "免开孔", "CutoutShape.None callout mismatch");

        // Sequential 1..8 legend numbers, top-to-bottom left-to-right, strict margin containment, zero collisions.
        for (int i = 0; i < plan.Cutouts.Length; i++)
        {
            var a = plan.Cutouts[i];
            Assert(a.LegendNumber == i + 1, "LegendNumber must be sequential 1..N");
            Assert(a.CenterXMm - a.FaceWidthMm / 2.0 >= 40.0 - 1e-6, "Left margin violated");
            Assert(a.CenterXMm + a.FaceWidthMm / 2.0 <= 660.0 + 1e-6, "Right margin violated");
            Assert(a.CenterYMm - a.FaceHeightMm / 2.0 >= 40.0 - 1e-6, "Bottom margin violated");
            Assert(a.CenterYMm + a.FaceHeightMm / 2.0 <= 660.0 + 1e-6, "Top margin violated");
            for (int j = i + 1; j < plan.Cutouts.Length; j++)
            {
                var b = plan.Cutouts[j];
                bool ox = (a.CenterXMm + a.FaceWidthMm / 2.0) > (b.CenterXMm - b.FaceWidthMm / 2.0) + 1e-4 &&
                          (b.CenterXMm + b.FaceWidthMm / 2.0) > (a.CenterXMm - a.FaceWidthMm / 2.0) + 1e-4;
                bool oy = (a.CenterYMm + a.FaceHeightMm / 2.0) > (b.CenterYMm - b.FaceHeightMm / 2.0) + 1e-4 &&
                          (b.CenterYMm + b.FaceHeightMm / 2.0) > (a.CenterYMm - a.FaceHeightMm / 2.0) + 1e-4;
                Assert(!(ox && oy), "Collision between " + a.DeviceTag + " and " + b.DeviceTag);
            }
        }

        // Row auto-wrap test: 10 buttons on a 400 mm wide x 500 mm tall door (usable 320 mm -> 7 per row -> wraps to 2 rows).
        var wrapCfg = new D.OperatorDoorConfig
        {
            DoorWidthMm = 400.0,
            DoorHeightMm = 500.0,
            DoorMarginMm = 40.0,
            HorizontalPitchMm = 45.0,
            VerticalPitchMm = 55.0,
            Devices = Enumerable.Range(1, 10).Select(n => new D.OperatorDoorDeviceSpec
            {
                DeviceTag = "=LINE01+d01-700SB" + n.ToString(CultureInfo.InvariantCulture),
                Kind = D.OperatorDeviceKind.PushButtonNO
            }).ToArray()
        };
        var wrapPlan = D.PlanDoorFrontLayout(wrapCfg);
        var distinctYs = wrapPlan.Cutouts.Select(c => Math.Round(c.CenterYMm, 3)).Distinct().ToArray();
        Assert(distinctYs.Length == 2, "10 buttons on 400 mm door should auto-wrap into 2 rows, got " + distinctYs.Length);
        AssertNear(distinctYs[0] - distinctYs[1], 55.0, 1e-6, "Wrapped button rows must keep exact 55 mm vertical pitch");
    }

    private static void Case03_DxfOverlayAndSelectiveModes(string tempRoot)
    {
        string dxfPath = Path.Combine(tempRoot, "door-contour.dxf");
        string dxfContent = String.Join("\n", new[]
        {
            "0", "SECTION",
            "2", "ENTITIES",
            "0", "LINE", "10", "0", "20", "0", "11", "700", "21", "0",
            "0", "LINE", "10", "700", "20", "0", "11", "700", "21", "700",
            "0", "CIRCLE", "10", "640", "20", "350", "40", "12.5",
            "0", "TEXT", "10", "20", "20", "680", "40", "5", "1", "DOOR-LOCK",
            "0", "ENDSEC",
            "0", "EOF"
        });
        File.WriteAllText(dxfPath, dxfContent);

        // Pre-seed a Tier-2 macro inside MacroDirectory to verify directory macro resolution.
        string customMacroDir = Path.Combine(tempRoot, "VendorMacros");
        Directory.CreateDirectory(customMacroDir);
        string vendorEma = Path.Combine(customMacroDir, "METER-96X96.ema");
        File.WriteAllText(vendorEma, "<?xml version=\"1.0\" encoding=\"utf-8\"?><EplanPxfRoot><MacroVariant MacroW=\"96\" MacroH=\"96\"><O4 /></MacroVariant></EplanPxfRoot>");

        // Pre-populate an existing schematic page with a main function to verify door-only FUNC_TEXT sync.
        var project = new Project { ProjectDirectoryPath = tempRoot };
        var existingPage = D.CreatePage(project, "LINE01", "c01", "710", "Existing", DocumentTypeManager.DocumentType.Circuit);
        var existingMain = D.AddDeviceBox(existingPage, "=LINE01+d01-710P1", new PointD(80, 120), new PointD(120, 160), "Old Text", "METER-96X96");

        var cfg = new D.OperatorDoorConfig
        {
            Plant = "LINE01",
            CabinetLocation = "c01",
            DoorLocation = "d01",
            GenerateSchematic = false,
            GenerateDoorLayout = true,
            MacroDirectory = customMacroDir,
            DxfOverlayPath = dxfPath,
            DxfOverlayOffset = new PointD(10.0, 5.0),
            DxfOverlayScale = 1.0,
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE01+d01-710P1",
                    Kind = D.OperatorDeviceKind.PanelMeter,
                    Description = "多功能电力仪表",
                    PartNumber = "METER-96X96",
                    FaceWidthMm = 96.0,
                    FaceHeightMm = 96.0,
                    CutoutWidthMm = 92.0,
                    CutoutHeightMm = 92.0
                }
            }
        };

        var res = D.BuildOperatorAndDoorPages(project, cfg);
        Assert(res.SchematicPages.Length == 0, "GenerateSchematic=false must create 0 schematic pages");
        Assert(res.DoorPage != null && res.DoorPlacements.Length == 1, "Door-only mode must build /805 page");
        Assert(existingMain.Properties.FUNC_TEXT.ToString() == "多功能电力仪表", "Door-only mode must sync FUNC_TEXT to existing main function");

        // Verify DXF overlay parsed all 4 entities and passed exact doorOrigin + DxfOverlayOffset and scale.
        Assert(project.RenderedDxfCalls.Count == 1, "RenderDxfGeometry must be called once for DXF overlay");
        var dxfCall = project.RenderedDxfCalls[0];
        Assert(dxfCall.Item2.Count == 4, "DXF parser should yield 4 entities, got " + dxfCall.Item2.Count);
        AssertNear(dxfCall.Item3.X, res.DoorPlan.OriginX + 10.0, 1e-6, "DXF overlay X offset mismatch");
        AssertNear(dxfCall.Item3.Y, res.DoorPlan.OriginY + 5.0, 1e-6, "DXF overlay Y offset mismatch");
        AssertNear(dxfCall.Item4, 1.0, 1e-6, "DXF overlay scale mismatch");

        // Verify Tier-2 MacroDirectory binding took precedence over procedural fallback.
        var art = EplanProjectCli.GetOrCreateProjectArticle(project, "METER-96X96", "1");
        Assert(String.Equals(art.Properties.ARTICLE_MACRO.ToString(), Path.GetFullPath(vendorEma), StringComparison.OrdinalIgnoreCase),
            "Article should bind Tier-2 MacroDirectory .ema path");

        // Also test schematic-only mode with vendor RT=1 HMI macro + custom HmiNoteLines and custom DoorNoteLines.
        string hmiVendorEma = Path.Combine(customMacroDir, "HMI-VENDOR-RT1.ema");
        File.WriteAllText(hmiVendorEma, "<EplanPxfRoot><MacroVariant RepresentationType=\"1\" Variant=\"0\" /></EplanPxfRoot>");
        var hmiCustomCfg = new D.OperatorDoorConfig
        {
            Plant = "LINE01",
            CabinetLocation = "c01",
            DoorLocation = "d01",
            GenerateSchematic = true,
            GenerateDoorLayout = false,
            StripTag = "=LINE01+c01-720XT1",
            SchematicStartPage = 720,
            HmiMacroPath = hmiVendorEma,
            HmiMacroVariant = 0,
            HmiNoteLines = new[] { "· 自定义组态说明 A", "· 自定义安装说明 B" },
            DoorNoteLines = new[] { "· 自定义门板加工说明" },
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE01+d01-720HMI1",
                    Kind = D.OperatorDeviceKind.HmiPanel,
                    Description = "操作屏",
                    PartNumber = "HMI-VENDOR",
                    PositiveNet = "24V",
                    ZeroNet = "0V",
                    Terminals = new[] { "1", "2" }
                }
            }
        };
        var schOnlyRes = D.BuildOperatorAndDoorPages(project, hmiCustomCfg);
        Assert(schOnlyRes.SchematicPages.Length == 1 && schOnlyRes.DoorPage == null && schOnlyRes.DoorPlan == null,
            "Schematic-only mode must generate schematic without door page");
        Assert(schOnlyRes.SchematicPages[0].Functions.Any(f => f.Name == "=LINE01+d01-720HMI1" && f.Symbol == "HMI_RT1"),
            "Vendor RT=1 HmiMacroPath must be placed instead of fallback device box");
        Assert(schOnlyRes.SchematicPages[0].ZoneLabels.Any(z => z.Contents.ToString() == "· 自定义组态说明 A"),
            "Custom HmiNoteLines must be rendered inside HMI note box");
    }

    private static void Case04_NegativeOverflowCollisionsAndDuplicates(string tempRoot)
    {
        var project = new Project { ProjectDirectoryPath = tempRoot };

        // Null guards.
        AssertThrows<ArgumentNullException>(() => D.PlanDoorFrontLayout(null), "null config in PlanDoorFrontLayout");
        AssertThrows<ArgumentNullException>(() => D.BuildOperatorAndDoorPages(null, new D.OperatorDoorConfig()), "null project");
        AssertThrows<ArgumentNullException>(() => D.BuildOperatorAndDoorPages(project, null), "null config");

        // Empty devices.
        AssertThrows<ArgumentException>(() => D.PlanDoorFrontLayout(new D.OperatorDoorConfig()), "empty Devices");

        // Door too narrow for HMI (usable width = 260 - 80 = 180 < 214).
        AssertThrows<ArgumentException>(() => D.PlanDoorFrontLayout(new D.OperatorDoorConfig
        {
            DoorWidthMm = 260.0,
            DoorHeightMm = 500.0,
            DoorMarginMm = 40.0,
            Devices = new[] { new D.OperatorDoorDeviceSpec { DeviceTag = "=L+d01-HMI1", Kind = D.OperatorDeviceKind.HmiPanel } }
        }), "door too narrow for HMI");

        // Door too short for HMI + 2 button rows (usable height = 280 - 80 = 200 < 158 + 14 + 30 + 55).
        AssertThrows<ArgumentException>(() => D.PlanDoorFrontLayout(new D.OperatorDoorConfig
        {
            DoorWidthMm = 500.0,
            DoorHeightMm = 280.0,
            DoorMarginMm = 40.0,
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec { DeviceTag = "=L+d01-HMI1", Kind = D.OperatorDeviceKind.HmiPanel },
                new D.OperatorDoorDeviceSpec { DeviceTag = "=L+d01-SA1", Kind = D.OperatorDeviceKind.SelectorSwitch },
                new D.OperatorDoorDeviceSpec { DeviceTag = "=L+d01-SB1", Kind = D.OperatorDeviceKind.PushButtonNO }
            }
        }), "door too short for stacked rows");

        // Margins exceed door size.
        AssertThrows<ArgumentException>(() => D.PlanDoorFrontLayout(new D.OperatorDoorConfig
        {
            DoorWidthMm = 100.0,
            DoorHeightMm = 100.0,
            DoorMarginMm = 50.0,
            Devices = new[] { new D.OperatorDoorDeviceSpec { DeviceTag = "=L+d01-SB1", Kind = D.OperatorDeviceKind.PushButtonNO } }
        }), "margins leave zero usable area");

        // HorizontalPitchMm too small -> faceplate collision.
        AssertThrows<ArgumentException>(() => D.PlanDoorFrontLayout(new D.OperatorDoorConfig
        {
            DoorWidthMm = 500.0,
            DoorHeightMm = 500.0,
            HorizontalPitchMm = 20.0,
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec { DeviceTag = "=L+d01-SB1", Kind = D.OperatorDeviceKind.PushButtonNO },
                new D.OperatorDoorDeviceSpec { DeviceTag = "=L+d01-SB2", Kind = D.OperatorDeviceKind.PushButtonNO }
            }
        }), "HorizontalPitchMm collision");

        // VerticalPitchMm too small -> row collision.
        AssertThrows<ArgumentException>(() => D.PlanDoorFrontLayout(new D.OperatorDoorConfig
        {
            DoorWidthMm = 500.0,
            DoorHeightMm = 500.0,
            VerticalPitchMm = 20.0,
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec { DeviceTag = "=L+d01-SA1", Kind = D.OperatorDeviceKind.SelectorSwitch },
                new D.OperatorDoorDeviceSpec { DeviceTag = "=L+d01-SB1", Kind = D.OperatorDeviceKind.PushButtonNO }
            }
        }), "VerticalPitchMm collision");

        // Cutout larger than faceplate.
        AssertThrows<ArgumentException>(() => D.PlanDoorFrontLayout(new D.OperatorDoorConfig
        {
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=L+d01-HMI1",
                    Kind = D.OperatorDeviceKind.HmiPanel,
                    FaceWidthMm = 100.0,
                    FaceHeightMm = 100.0,
                    CutoutWidthMm = 120.0,
                    CutoutHeightMm = 80.0
                }
            }
        }), "cutout wider than faceplate");

        // Duplicate DeviceTag (case-insensitive).
        AssertThrows<ArgumentException>(() => D.PlanDoorFrontLayout(new D.OperatorDoorConfig
        {
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec { DeviceTag = "=LINE01+d01-700SB1", Kind = D.OperatorDeviceKind.PushButtonNO },
                new D.OperatorDoorDeviceSpec { DeviceTag = "=line01+D01-700sb1", Kind = D.OperatorDeviceKind.PushButtonNC }
            }
        }), "duplicate DeviceTag");

        // Duplicate explicit terminals.
        AssertThrows<ArgumentException>(() => D.BuildOperatorAndDoorPages(project, new D.OperatorDoorConfig
        {
            Plant = "LINE01",
            CabinetLocation = "c01",
            DoorLocation = "d01",
            StripTag = "=LINE01+c01-700XT1",
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec { DeviceTag = "=LINE01+d01-700SB1", Kind = D.OperatorDeviceKind.PushButtonNO, PositiveNet = "24V", DiNet = "DI1", Terminals = new[] { "1", "2" } },
                new D.OperatorDoorDeviceSpec { DeviceTag = "=LINE01+d01-700SB2", Kind = D.OperatorDeviceKind.PushButtonNO, PositiveNet = "24V", DiNet = "DI2", Terminals = new[] { "2", "3" } }
            }
        }), "duplicate terminal numbers");

        // Terminal with colon.
        AssertThrows<ArgumentException>(() => D.BuildOperatorAndDoorPages(project, new D.OperatorDoorConfig
        {
            Plant = "LINE01",
            CabinetLocation = "c01",
            StripTag = "=LINE01+c01-700XT1",
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec { DeviceTag = "=LINE01+d01-700SB1", Kind = D.OperatorDeviceKind.PushButtonNO, PositiveNet = "24V", DiNet = "DI1", Terminals = new[] { "XT1:1", "2" } }
            }
        }), "terminal with colon");

        // COMMON plant rejected.
        AssertThrows<ArgumentException>(() => D.BuildOperatorAndDoorPages(project, new D.OperatorDoorConfig
        {
            Plant = "COMMON",
            CabinetLocation = "c01",
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec { DeviceTag = "=COMMON+d01-700SB1", Kind = D.OperatorDeviceKind.PushButtonNO, PositiveNet = "24V", DiNet = "DI1" }
            }
        }), "COMMON plant rejected");

        // DoorLayoutPage colliding with SchematicStartPage.
        AssertThrows<ArgumentException>(() => D.BuildOperatorAndDoorPages(project, new D.OperatorDoorConfig
        {
            Plant = "LINE01",
            CabinetLocation = "c01",
            SchematicStartPage = 700,
            DoorLayoutPage = 700,
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec { DeviceTag = "=LINE01+d01-700SB1", Kind = D.OperatorDeviceKind.PushButtonNO, PositiveNet = "24V", DiNet = "DI1" }
            }
        }), "DoorLayoutPage collision with schematic page");

        // StackLight missing TierNets.
        AssertThrows<ArgumentException>(() => D.BuildOperatorAndDoorPages(project, new D.OperatorDoorConfig
        {
            Plant = "LINE01",
            CabinetLocation = "c01",
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec { DeviceTag = "=LINE01+d01-700HL1", Kind = D.OperatorDeviceKind.StackLight, ZeroNet = "0V" }
            }
        }), "StackLight empty TierNets");

        // Missing DXF overlay file.
        AssertThrows<FileNotFoundException>(() => D.BuildOperatorAndDoorPages(project, new D.OperatorDoorConfig
        {
            Plant = "LINE01",
            CabinetLocation = "c01",
            GenerateSchematic = false,
            GenerateDoorLayout = true,
            DxfOverlayPath = Path.Combine(tempRoot, "nonexistent-contour.dxf"),
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec { DeviceTag = "=LINE01+d01-700SB1", Kind = D.OperatorDeviceKind.PushButtonNO }
            }
        }), "missing DXF file");

        // Wrong explicit terminal count.
        AssertThrows<ArgumentException>(() => D.BuildOperatorAndDoorPages(project, new D.OperatorDoorConfig
        {
            Plant = "LINE01",
            CabinetLocation = "c01",
            StripTag = "=LINE01+c01-700XT1",
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE01+d01-700SB1",
                    Kind = D.OperatorDeviceKind.IlluminatedButton,
                    PositiveNet = "24V",
                    DiNet = "DI1",
                    LampDoNet = "DO1",
                    ZeroNet = "0V",
                    Terminals = new[] { "1", "2" }
                }
            }
        }), "wrong explicit terminal count for IlluminatedButton");

        // Duplicate SupplyBreakerTag.
        AssertThrows<ArgumentException>(() => D.BuildOperatorAndDoorPages(project, new D.OperatorDoorConfig
        {
            Plant = "LINE01",
            CabinetLocation = "c01",
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec { DeviceTag = "=LINE01+d01-700HMI1", Kind = D.OperatorDeviceKind.HmiPanel, SupplyBreakerTag = "=LINE01+c01-700QF1" },
                new D.OperatorDoorDeviceSpec { DeviceTag = "=LINE01+d01-700P1", Kind = D.OperatorDeviceKind.PanelMeter, SupplyBreakerTag = "=LINE01+c01-700QF1" }
            }
        }), "duplicate SupplyBreakerTag");
    }

    private static void Case05_CompactSheetExplicitTerminalsAndCustomRowGroups(string tempRoot)
    {
        var project = new Project { ProjectDirectoryPath = tempRoot };
        var cfg = new D.OperatorDoorConfig
        {
            Plant = "CELL02",
            CabinetLocation = "c02",
            DoorLocation = "d02",
            SchematicBottomLeft = new PointD(20.0, 44.0),
            SchematicTopRight = new PointD(268.0, 188.0), // compact 144 mm height (36 grid units)
            StripTag = "=CELL02+c02-700XT1",
            DoorCableTag = "=CELL02+c02-700W1",
            AllowProceduralFallback = true,
            DoorNoteLines = new[] { "· 紧凑柜门加工核对 1", "· 紧凑柜门加工核对 2" },
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=CELL02+d02-700P1",
                    Kind = D.OperatorDeviceKind.PanelMeter,
                    Description = "电流表",
                    PartNumber = "MTR-96",
                    RowGroup = 0,
                    PositiveNet = "24V_M",
                    ZeroNet = "0V_M",
                    Terminals = new[] { "10", "11" }
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=CELL02+d02-700SA1",
                    Kind = D.OperatorDeviceKind.SelectorSwitch,
                    Description = "两档旋钮",
                    PartNumber = "SEL-2POS",
                    RowGroup = 2,
                    PositiveNet = "24V_M",
                    DiNet = "DI_LOCAL",
                    Terminals = new[] { "12", "13" }
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=CELL02+d02-700HL1",
                    Kind = D.OperatorDeviceKind.PilotLamp,
                    Description = "电源指示灯",
                    PartNumber = "LAMP-GN",
                    RowGroup = 1,
                    PositiveNet = "24V_M",
                    ZeroNet = "0V_M",
                    LampColor = "GN",
                    Terminals = new[] { "14", "15" }
                }
            }
        };

        var res = D.BuildOperatorAndDoorPages(project, cfg);
        Assert(res.SchematicPages.Length == 1, "All 4 columns should fit on 1 compact schematic page");
        var termNames = res.Blocks[0].Terminals.Select(t => t.Name).ToArray();
        Assert(termNames.SequenceEqual(new[]
        {
            "=CELL02+c02-700XT1:10", "=CELL02+c02-700XT1:11",
            "=CELL02+c02-700XT1:12", "=CELL02+c02-700XT1:13",
            "=CELL02+c02-700XT1:14", "=CELL02+c02-700XT1:15"
        }), "Explicit terminal designations must be honored in exact order");

        // Verify custom RowGroup ordering on door layout: RowGroup 0 (P1) > RowGroup 1 (HL1) > RowGroup 2 (SA1).
        Assert(res.DoorPlan.Cutouts.Length == 3, "Expected 3 door cutouts");
        Assert(res.DoorPlan.Cutouts[0].ShortTag == "700P1" && res.DoorPlan.Cutouts[0].LegendNumber == 1, "RowGroup 0 must be legend #1");
        Assert(res.DoorPlan.Cutouts[1].ShortTag == "700HL1" && res.DoorPlan.Cutouts[1].LegendNumber == 2, "RowGroup 1 must be legend #2");
        Assert(res.DoorPlan.Cutouts[2].ShortTag == "700SA1" && res.DoorPlan.Cutouts[2].LegendNumber == 3, "RowGroup 2 must be legend #3");
        Assert(res.DoorPlan.Cutouts[0].CenterYMm > res.DoorPlan.Cutouts[1].CenterYMm &&
               res.DoorPlan.Cutouts[1].CenterYMm > res.DoorPlan.Cutouts[2].CenterYMm,
               "Custom RowGroups must stack strictly top-to-bottom");
        Assert(res.DoorPage.ZoneLabels.Any(z => z.Contents.ToString() == "· 紧凑柜门加工核对 1"),
               "Custom DoorNoteLines must be rendered on /805");
    }

    private static void Case06_TallDoorEnvelopeDenseCalloutsAndAcSupply(string tempRoot)
    {
        // 1. Tall 800x1950 door on 420x297 (verified bounds [5, 32, 415, 292]):
        //    unified vertical envelope selects 1:10 (never 1:8), clears header/subtitle/widthDim,
        //    and dense Ø22.5 cutout callouts switch to compact "Ø22.5" with staggered Y.
        var project = new Project
        {
            ProjectDirectoryPath = tempRoot,
            VerifiedBoundsOverride = new[] { 5.0, 32.0, 415.0, 292.0 }
        };
        var cfg = new D.OperatorDoorConfig
        {
            Plant = "LINE04",
            CabinetLocation = "MCC01",
            DoorLocation = "D01",
            DoorWidthMm = 800.0,
            DoorHeightMm = 1950.0,
            DoorMarginMm = 40.0,
            HorizontalPitchMm = 45.0,
            VerticalPitchMm = 55.0,
            StripTag = "=LINE04+MCC01-700XT1",
            DoorCableTag = "=LINE04+MCC01-700W1",
            AllowProceduralFallback = true,
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE04+D01-700HMI1",
                    Kind = D.OperatorDeviceKind.HmiPanel,
                    Description = "AC 触摸屏",
                    PartNumber = "HMI-AC-230V",
                    SupplyKind = "AC",
                    SupplyVoltage = "230VAC",
                    PositiveNet = "L1",
                    ZeroNet = "N",
                    EarthNet = "PE",
                    SupplyBreakerTag = "=LINE04+MCC01-700QF1",
                    SupplyBreakerPart = "MCB-1P-6A"
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE04+D01-700P1",
                    Kind = D.OperatorDeviceKind.PanelMeter,
                    Description = "48V 直流仪表",
                    PartNumber = "MTR-48VDC",
                    SupplyKind = "DC",
                    SupplyVoltage = "48VDC",
                    PositiveNet = "48V",
                    ZeroNet = "0V",
                    SupplyBreakerTag = "=LINE04+MCC01-700QF2"
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE04+D01-700P2",
                    Kind = D.OperatorDeviceKind.PanelMeter,
                    Description = "交流电表",
                    PartNumber = "MTR-220VAC",
                    PositiveNet = "220VAC",
                    ZeroNet = "N",
                    SupplyBreakerTag = "=LINE04+MCC01-700QF3"
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE04+D01-700SB1",
                    Kind = D.OperatorDeviceKind.PushButtonNO,
                    Description = "启动 1",
                    PartNumber = "PB-NO-22",
                    SupplyKind = "AC",
                    PositiveNet = "L1",
                    DiNet = "AC_CMD1"
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE04+D01-700SB2",
                    Kind = D.OperatorDeviceKind.PushButtonNO,
                    Description = "启动 2",
                    PartNumber = "PB-NO-22",
                    SupplyKind = "AC",
                    PositiveNet = "L1",
                    DiNet = "AC_CMD2"
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE04+D01-700SB3",
                    Kind = D.OperatorDeviceKind.PushButtonNO,
                    Description = "启动 3",
                    PartNumber = "PB-NO-22",
                    SupplyKind = "AC",
                    PositiveNet = "L1",
                    DiNet = "AC_CMD3"
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE04+D01-700SB4",
                    Kind = D.OperatorDeviceKind.PushButtonNO,
                    Description = "启动 4",
                    PartNumber = "PB-NO-22",
                    SupplyKind = "AC",
                    PositiveNet = "L1",
                    DiNet = "AC_CMD4"
                }
            }
        };

        var res = D.BuildOperatorAndDoorPages(project, cfg);

        // AC / non-24V supply checks: zero hardcoded "+24V" labels or "BU" wire colors.
        var allWireEntries = res.SchematicPages.SelectMany(p => p.WireNumberEntries).ToArray();
        Assert(!allWireEntries.Any(w => w.Item1.Contains("+24V")),
            "Non-24V/AC devices must NEVER receive hardcoded +24V wire labels");
        Assert(!allWireEntries.Any(w => String.Equals(w.Item2, "BU", StringComparison.OrdinalIgnoreCase)),
            "Non-24V/AC devices must NEVER receive hardcoded BU wire color");
        Assert(allWireEntries.Any(w => w.Item1 == "700HMI1_230VAC" && w.Item2 == null),
            "230VAC HMI breaker output wire label must reflect SupplyVoltage without BU color");
        Assert(allWireEntries.Any(w => w.Item1 == "700P1_48VDC" && w.Item2 == null),
            "48VDC meter breaker output wire label must reflect SupplyVoltage without BU color");
        Assert(allWireEntries.Any(w => w.Item1 == "700P2_L" && w.Item2 == null),
            "Inferred-AC meter breaker output wire label must use neutral _L suffix without BU color");
        Assert(res.SchematicPages[0].ZoneLabels.Any(z => z.Contents.ToString().Contains("230VAC 供电")),
            "AC HMI note box must show 230VAC 供电 instead of hardcoded 24V 供电");
        Assert(!res.SchematicPages[0].ZoneLabels.Any(z => z.Contents.ToString().Contains("24V 供电")),
            "AC HMI note box must not show hardcoded 24V 供电");

        // Tall 800x1950 door envelope checks.
        int scale = res.DoorPlan.Scale;
        Assert(scale == 10, "Tall 800x1950 door on 420x297 must select 1:10 (got 1:" + scale + ")");
        double doorBottomPaper = res.DoorPlan.OriginY / scale;
        double doorTopPaper = (res.DoorPlan.OriginY + cfg.DoorHeightMm) / scale;
        Assert(doorBottomPaper >= 59.0 - 1e-4, "Door bottom must stay >= safeBottomPaper + 4 mm (got " + doorBottomPaper + ")");
        Assert(doorTopPaper <= 292.0 - 22.0 + 1e-4, "Door top must stay <= frameTop - 22 mm (got " + doorTopPaper + ")");

        var headerLbl = res.DoorPage.ZoneLabels.Single(z => z.Contents.ToString().Contains("+D01 柜门正面布置与开孔加工图"));
        var subLbl = res.DoorPage.ZoneLabels.Single(z => z.Contents.ToString().Contains("+D01 柜门正面布置与开孔图 ("));
        var widthDim = res.DoorPage.ZoneLabels.Single(z => z.Contents.ToString() == "W = 800 mm");
        double subTopPaper = (subLbl.Location.Y + subLbl.Height) / scale;
        double headerBotPaper = (headerLbl.Location.Y - headerLbl.Height) / scale;
        double widthDimBotPaper = (widthDim.Location.Y - widthDim.Height) / scale;
        Assert(subTopPaper < headerBotPaper - 1.0,
            "Tall door subtitle top (" + subTopPaper + ") must clear headerLbl bottom (" + headerBotPaper + ")");
        Assert(widthDimBotPaper >= 55.0 - 1e-4,
            "Tall door widthDim bottom (" + widthDimBotPaper + ") must clear safeBottomPaper (55 mm)");

        // Dense Ø22.5 callouts at 1:10 (45/10 = 4.5 mm paper pitch < 9.0): compact "Ø22.5" + staggered Y.
        var compactCallouts = res.DoorPage.ZoneLabels
            .Where(z => z.Contents.ToString() == "Ø22.5")
            .OrderBy(z => z.Location.X)
            .ToArray();
        Assert(compactCallouts.Length == 4, "Expected 4 compact Ø22.5 callouts at 1:10, got " + compactCallouts.Length);
        Assert(!res.DoorPage.ZoneLabels.Any(z => z.Contents.ToString() == "开孔 Ø22.5 mm"),
            "Verbose '开孔 Ø22.5 mm' callout must not be used when pitch/scale < 9.0");
        Assert(Math.Abs(compactCallouts[0].Location.Y - compactCallouts[1].Location.Y) >= 0.5 * scale,
            "Adjacent dense Ø22.5 callouts must stagger vertically to prevent overlap");

        // [MAJOR #9] Tall 800x1950 door: scale-aware inter-row edge gap >= 8.5 * scale (85 mm at 1:10)
        // and ergonomic top height (~0.82 * DoorHeightMm from door bottom instead of 0.95 * DoorHeightMm).
        var doorRowGroups = res.DoorPlan.Cutouts
            .GroupBy(c => Math.Round(c.CenterYMm, 1))
            .OrderByDescending(g => g.Key)
            .ToArray();
        Assert(doorRowGroups.Length >= 2, "Expected >= 2 rows on tall door");
        var row0Cutouts = doorRowGroups[0].ToArray();
        var row1Cutouts = doorRowGroups[1].ToArray();
        double row0Top = row0Cutouts.Max(c => c.CenterYMm + c.FaceHeightMm / 2.0);
        double row0Bottom = row0Cutouts.Min(c => c.CenterYMm - c.FaceHeightMm / 2.0);
        double row1Top = row1Cutouts.Max(c => c.CenterYMm + c.FaceHeightMm / 2.0);
        double row01EdgeGap = row0Bottom - row1Top;
        Assert(row01EdgeGap >= 8.5 * scale - 1e-4,
            "Tall door inter-row edge gap must be >= 8.5*scale (85 mm at 1:10) so HMI cutout caption clears Row 1 item numbers, got " + row01EdgeGap);
        Assert(row0Top <= cfg.DoorHeightMm * 0.85 + 1e-4 && row0Top >= cfg.DoorHeightMm * 0.72 - 1e-4,
            "Tall 1950 mm door controls must start at ergonomic operator height (~0.82*H), got top=" + row0Top);
        var tallDoorLegend = res.DoorPage.AllFirstLevelPlacements.OfType<ReportBlockReference>().Last();
        double tallDoorLegendRight = tallDoorLegend.GetBoundingBox().Max(pt => pt.X) / scale;
        Assert(tallDoorLegendRight <= 415.0 - 13.0 + 1e-4,
            "Widened 160 mm door legend right edge (" + tallDoorLegendRight + ") must stay <= frameRight - 13 mm");

        // 2. Wide 2400x2000 door (which previously failed on hardcoded 260x180 pre-plan) succeeds on real 420x297 frame.
        var wideProject = new Project
        {
            ProjectDirectoryPath = tempRoot,
            VerifiedBoundsOverride = new[] { 5.0, 32.0, 415.0, 292.0 }
        };
        var wideCfg = new D.OperatorDoorConfig
        {
            Plant = "LINE05",
            CabinetLocation = "MCC02",
            DoorLocation = "D02",
            DoorWidthMm = 2400.0,
            DoorHeightMm = 2000.0,
            GenerateSchematic = false,
            GenerateDoorLayout = true,
            AllowProceduralFallback = true,
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=LINE05+D02-700HMI1",
                    Kind = D.OperatorDeviceKind.HmiPanel,
                    PartNumber = "HMI-LARGE"
                }
            }
        };
        var wideRes = D.BuildOperatorAndDoorPages(wideProject, wideCfg);
        Assert(wideRes.DoorPage != null && wideRes.DoorPlan.Scale == 12,
            "2400x2000 door must fit cleanly on 410x260 verified frame at 1:12 without failing on hardcoded 260x180 pre-plan (got 1:" +
            wideRes.DoorPlan.Scale + ")");
    }

    private static void Case07_LongDescriptionsSchematicWrapAndLegendFit(string tempRoot)
    {
        var project = new Project
        {
            ProjectDirectoryPath = tempRoot,
            VerifiedBoundsOverride = new[] { 5.0, 32.0, 415.0, 292.0 }
        };
        string hmiLong = "7英寸工业以太网人机界面触摸屏操作监控面板";
        string stackLong = "三色声光报警信号塔灯含蜂鸣器主运行状态综合指示灯";
        string btn1Long = "高型落地柜自动循环运行启动绿色复位操作按钮";
        string btn2Extreme = "超长测试中文描述用于验证柜门操控元件原理图左置换行及四列柜门图例部件说明单行宽度截断绝不溢出";
        string selLong = "主控系统手动与自动双模式转换两挡位选择旋钮开关";
        string lampLong = "高型落地控制柜主控系统上电就绪绿色状态指示灯";
        string illumLong = "加工工位急停复位与运行就绪带灯指示绿色确认按钮";
        string estopLong = "控制柜门主安全回路双通道常闭蘑菇头急停拍下开关";

        var cfg = new D.OperatorDoorConfig
        {
            Plant = "CELL01",
            CabinetLocation = "MCC1",
            DoorLocation = "D01",
            DoorWidthMm = 800.0,
            DoorHeightMm = 1950.0,
            MaxSchematicColumnsPerPage = 9,
            StripTag = "=CELL01+MCC1-700XT1",
            DoorCableTag = "=CELL01+MCC1-700W1",
            AllowProceduralFallback = true,
            Devices = new[]
            {
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=CELL01+D01-700HMI1",
                    Kind = D.OperatorDeviceKind.HmiPanel,
                    Description = hmiLong,
                    PartNumber = "6AV2123-2GB03-0AX0",
                    PositiveNet = "24V",
                    ZeroNet = "0V",
                    EarthNet = "PE",
                    SupplyBreakerTag = "=CELL01+MCC1-700QF1",
                    SupplyBreakerPart = "MCB-1P-4A"
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=CELL01+D01-700HL1",
                    Kind = D.OperatorDeviceKind.StackLight,
                    Description = stackLong,
                    PartNumber = "SL-RGB-24V",
                    ZeroNet = "0V",
                    TierNets = new[] { "DO_RUN", "DO_WARN", "DO_FAULT" },
                    TierLabels = new[] { "运行(绿)", "待机(黄)", "故障(红)" }
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=CELL01+D01-700SB1",
                    Kind = D.OperatorDeviceKind.PushButtonNO,
                    Description = btn1Long,
                    PartNumber = "XB4BA31",
                    PositiveNet = "24V",
                    DiNet = "DI_START"
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=CELL01+D01-700SB2",
                    Kind = D.OperatorDeviceKind.PushButtonNC,
                    Description = btn2Extreme,
                    PartNumber = "XB4BA42",
                    PositiveNet = "24V",
                    DiNet = "DI_STOP"
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=CELL01+D01-700SA1",
                    Kind = D.OperatorDeviceKind.SelectorSwitch,
                    Description = selLong,
                    PartNumber = "XB4BD21",
                    PositiveNet = "24V",
                    DiNet = "DI_MAN",
                    SecondDiNet = "DI_AUTO"
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=CELL01+D01-700HL2",
                    Kind = D.OperatorDeviceKind.PilotLamp,
                    Description = lampLong,
                    PartNumber = "XB4BVB3",
                    LampDoNet = "DO_READY",
                    ZeroNet = "0V",
                    LampColor = "GN"
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=CELL01+D01-700SB3",
                    Kind = D.OperatorDeviceKind.IlluminatedButton,
                    Description = illumLong,
                    PartNumber = "XB4BW33B5",
                    PositiveNet = "24V",
                    DiNet = "DI_RST",
                    LampDoNet = "DO_RST",
                    ZeroNet = "0V",
                    LampColor = "GN"
                },
                new D.OperatorDoorDeviceSpec
                {
                    DeviceTag = "=CELL01+D01-700ES1",
                    Kind = D.OperatorDeviceKind.EmergencyStop,
                    Description = estopLong,
                    PartNumber = "XB4BS8445",
                    PositiveNet = "24V",
                    DiNet = "DI_ES1",
                    SecondDiNet = "DI_ES2"
                }
            }
        };

        var res = D.BuildOperatorAndDoorPages(project, cfg);
        Assert(res.SchematicPages.Length >= 2, "Expected HMI on /700 and remaining controls across >= 1 additional page");

        // 1. [MAJOR #10] /700 HMI: wrapped inside door location box, left labels preserved (NOT wiped by PositionDeviceBoxCrossReferences!),
        //    and 20301 cross-reference placed strictly below 20100 part number.
        var hmiPage = res.SchematicPages[0];
        var hmiDoorBox = hmiPage.LocationBoxes.Single();
        var hmiFn = hmiPage.Functions.Single(f => f.Name == "=CELL01+D01-700HMI1" && f.IsMainFunction);
        string hmiFuncText = hmiFn.Properties.FUNC_TEXT.ToString();
        Assert(hmiFuncText.IndexOf('\n') >= 0,
            "Long 700HMI1 description must wrap across multiple lines on /700, got: " + hmiFuncText);
        var hmiBoxed = (Eplan.EplApi.DataModel.EObjects.BoxedDevice)hmiFn;
        double hmiBudget = Math.Max(16.0, (hmiBoxed.BottomLeft.X - 5.5) - (hmiDoorBox.BottomLeft.X + 4.0));
        Assert(D.EstimateTextWidthMm(hmiFuncText, 2.0) <= hmiBudget + 1e-6,
            "Every wrapped line of 700HMI1 FUNC_TEXT must stay inside cyan dashed +D01 border (w=" +
            D.EstimateTextWidthMm(hmiFuncText, 2.0) + ", budget=" + hmiBudget + ")");
        var hmi20010 = hmiFn.PropertyPlacements.SingleOrDefault(p => p.DisplayedProperty.AsInt == 20010);
        var hmi20011 = hmiFn.PropertyPlacements.SingleOrDefault(p => p.DisplayedProperty.AsInt == 20011);
        var hmi20100 = hmiFn.PropertyPlacements.SingleOrDefault(p => p.DisplayedProperty.AsInt == 20100);
        var hmi20301 = hmiFn.PropertyPlacements.SingleOrDefault(p => p.DisplayedProperty.AsInt == 20301);
        Assert(hmi20010 != null && hmi20011 != null && hmi20100 != null && hmi20301 != null,
            "PositionDeviceBoxCrossReferences must NOT reset 700HMI1's ArrangeLeftLabels (20010/20011/20100) while adding 20301");
        Assert(hmi20100.Location.Y < hmi20011.Location.Y - 2.8 - 1e-4,
            "Multi-line 700HMI1 FUNC_TEXT must shift 20100 part number downward below all wrapped lines");
        Assert(hmi20301.Location.Y < hmi20100.Location.Y - 1.5,
            "700HMI1 20301 cross-reference (" + hmi20301.Location.Y + ") must sit strictly below 20100 (" + hmi20100.Location.Y + ")");

        // 2. [MAJOR #10] StackLight: Tier 1 wrapped within door box; Tiers 2 & 3 use ONLY concise tier labels (never repeating device description).
        var allSchFns = res.SchematicPages.SelectMany(p => p.Functions).ToArray();
        var stackFns = allSchFns.Where(f => f.Name == "=CELL01+D01-700HL1").ToArray();
        Assert(stackFns.Length == 3, "Expected 3 StackLight tier functions");
        var stackMain = stackFns.Single(f => f.IsMainFunction);
        var stackAux = stackFns.Where(f => !f.IsMainFunction).ToArray();
        Assert(stackMain.Properties.FUNC_TEXT.ToString().IndexOf('\n') >= 0,
            "StackLight Tier 1 long description must wrap across multiple lines");
        Assert(stackAux.All(a => !a.Properties.FUNC_TEXT.ToString().Contains("报警信号塔灯")),
            "StackLight Tiers 2 & 3 must NEVER repeat the full device description");
        Assert(stackAux.Select(a => a.Properties.FUNC_TEXT.ToString()).SequenceEqual(new[] { "待机(黄)", "故障(红)" }),
            "StackLight Tiers 2 & 3 must carry only concise tier labels 待机(黄) and 故障(红)");
        Assert(stackAux.All(a => a.PropertyPlacements.Any(p => p.DisplayedProperty.AsInt == 20011)),
            "StackLight Tiers 2 & 3 must place their concise 20011 tier text");

        // 3. [MAJOR #10] Buttons/Selector/Lamp/Illuminated/EStop: wrapped strictly inside column width budget,
        //    20100 shifted below wrapped lines, and schematic FUNC_TEXT preserved after /805 door layout build.
        foreach (string tag in new[]
        {
            "=CELL01+D01-700SB1", "=CELL01+D01-700SB2", "=CELL01+D01-700SA1",
            "=CELL01+D01-700HL2", "=CELL01+D01-700SB3", "=CELL01+D01-700ES1"
        })
        {
            var pg = res.SchematicPages.Single(p => p.Functions.Any(f => f.Name == tag && f.IsMainFunction));
            var fn = pg.Functions.Single(f => f.Name == tag && f.IsMainFunction);
            var lb = pg.LocationBoxes.Single();
            var colXs = pg.Functions
                .Where(f => f is Eplan.EplApi.DataModel.EObjects.Terminal)
                .Select(t => Math.Round(t.Location.X, 1))
                .Distinct()
                .OrderBy(x => x)
                .ToArray();
            double pagePitch = colXs.Length >= 2 ? (colXs[1] - colXs[0]) : 36.0;
            double maxAllowedAt2mm = Math.Max(16.0, pagePitch - 10.0);
            string txt = fn.Properties.FUNC_TEXT.ToString();
            Assert(txt.IndexOf('\n') >= 0,
                "Long schematic FUNC_TEXT on " + tag + " must stay wrapped after door build (got: " + txt + ")");
            Assert(D.EstimateTextWidthMm(txt, 2.0) <= maxAllowedAt2mm + 1e-6,
                "Every wrapped line on " + tag + " must stay <= colPitch-10 (" + maxAllowedAt2mm + "), got width " + D.EstimateTextWidthMm(txt, 2.0));
            var pp11 = fn.PropertyPlacements.Single(p => p.DisplayedProperty.AsInt == 20011);
            var pp100 = fn.PropertyPlacements.Single(p => p.DisplayedProperty.AsInt == 20100);
            double renderedLeftEdge = fn.Location.X + pp11.Location.X - D.EstimateTextWidthMm(txt, pp11.Height);
            Assert(renderedLeftEdge >= lb.BottomLeft.X + 2.0,
                "Rendered FUNC_TEXT on " + tag + " must stay strictly inside +D01 LocationBox left border");
            Assert(pp100.Location.Y < pp11.Location.Y - 2.8 - 1e-4,
                "Wrapped FUNC_TEXT on " + tag + " must push 20100 part number downward below all wrapped lines");
        }

        // 4. [MAJOR #7] Door /805 PANP FUNC_TEXT: single-line <= 73.0 mm @ 1.50 mm font (verbatim for <= 32 chars, truncated with … for 44 chars).
        var doorPans = res.DoorPage.Functions.Where(f => f.Symbol == "PANP").ToArray();
        Assert(doorPans.Length == 8, "Expected 8 PANP article placements on /805, got " + doorPans.Length);
        foreach (var pan in doorPans)
        {
            string panText = pan.Properties.FUNC_TEXT.ToString();
            Assert(panText.IndexOf('\n') < 0, "Door PANP FUNC_TEXT must be single-line for legend table: " + pan.Name);
            Assert(D.EstimateTextWidthMm(panText, 1.50) <= 73.0 + 1e-6,
                "Door PANP FUNC_TEXT on " + pan.Name + " must stay <= 73.0 mm @ 1.50 mm font (got " + D.EstimateTextWidthMm(panText, 1.50) + ")");
        }
        var hmiPan = doorPans.Single(f => f.Name == "=CELL01+D01-700HMI1");
        Assert(hmiPan.Properties.FUNC_TEXT.ToString() == hmiLong,
            "21-char HMI description must remain verbatim in widened door legend");
        var sb2Pan = doorPans.Single(f => f.Name == "=CELL01+D01-700SB2");
        Assert(sb2Pan.Properties.FUNC_TEXT.ToString().EndsWith("…"),
            "44-char extreme button description must truncate cleanly with ellipsis in door legend, got: " + sb2Pan.Properties.FUNC_TEXT.ToString());
    }

    public static int Main(string[] args)
    {
        try
        {
            string mode = args.Length > 0 ? args[0] : "";
            string tempRoot = args.Length > 1 ? args[1] : Path.GetTempPath();
            switch (mode)
            {
                case "case01": Case01_FullDualOutput(tempRoot); break;
                case "case02": Case02_PureLayoutMathPitchMarginsAndWrap(); break;
                case "case03": Case03_DxfOverlayAndSelectiveModes(tempRoot); break;
                case "case04": Case04_NegativeOverflowCollisionsAndDuplicates(tempRoot); break;
                case "case05": Case05_CompactSheetExplicitTerminalsAndCustomRowGroups(tempRoot); break;
                case "case06": Case06_TallDoorEnvelopeDenseCalloutsAndAcSupply(tempRoot); break;
                case "case07": Case07_LongDescriptionsSchematicWrapAndLegendFit(tempRoot); break;
                default: throw new ArgumentException("Unknown test case: " + mode);
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetType().FullName + ": " + ex.Message);
            return 1;
        }
    }
}
"""


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class OperatorAndDoorBuilderBehaviorTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls._tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls._tmp.cleanup)
        folder = Path(cls._tmp.name)
        stubs_cs = folder / "Stubs.cs"
        driver_cs = folder / "Driver.cs"
        cls.exe = folder / "OperatorAndDoorOfflineTests.exe"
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
            str(LAYOUT_SOURCE),
            str(DXF_SOURCE),
            str(SOURCE),
            str(driver_cs),
        ]
        result = subprocess.run(
            cmd, capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=60
        )
        if result.returncode != 0:
            raise AssertionError(f"Offline C# 5 compile failed:\n{result.stdout}\n{result.stderr}")

    def _run_case(self, case_name):
        with tempfile.TemporaryDirectory() as case_tmp:
            result = subprocess.run(
                [str(self.exe), case_name, case_tmp],
                capture_output=True,
                text=True,
                encoding="utf-8",
                errors="replace",
                timeout=30,
            )
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_01_full_hmi_stacklight_illuminated_selector_estop_lamp_dual_output(self):
        self._run_case("case01")

    def test_02_door_cutout_math_exact_pitch_margins_callouts_and_row_wrap(self):
        self._run_case("case02")

    def test_03_dxf_overlay_macro_directory_and_selective_modes(self):
        self._run_case("case03")

    def test_04_negative_overflow_collision_duplicate_and_electrical_checks(self):
        self._run_case("case04")

    def test_05_compact_sheet_explicit_terminals_and_custom_row_groups(self):
        self._run_case("case05")

    def test_06_tall_door_envelope_dense_callouts_and_ac_supply(self):
        self._run_case("case06")

    def test_08_long_descriptions_schematic_wrap_and_legend_fit(self):
        self._run_case("case07")

    def test_07_csharp5_syntax_and_zero_private_tokens(self):
        text = SOURCE.read_text(encoding="utf-8")
        # Check interpolated strings (preceded by syntax delimiter, not regex end-of-line anchor "...$").
        self.assertNotRegex(text, r'(?:^|[\s(=,+\[:])\$\"')
        self.assertNotRegex(text, r"\?\.")
        self.assertNotRegex(text, r"\?\?=")
        self.assertNotRegex(text, r"\bnameof\s*\(")
        self.assertNotRegex(text, r"\bout\s+var\b")


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class OperatorAndDoorSdkCompileTests(unittest.TestCase):
    def _kit_sources(self):
        selected = {p.resolve() for p in KIT.glob("*.cs") if p.name != "EplanApiLauncher.cs"}
        selected.add(SOURCE.resolve())
        return sorted(selected, key=lambda p: p.name)

    def test_07_compile_against_eplan_2025_and_2027_zero_errors_zero_warnings(self):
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
                    runtime_dll = Path(tmp) / "EplanApiRuntime.dll"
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


if __name__ == "__main__":
    unittest.main()
