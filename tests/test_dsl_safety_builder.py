"""Offline C# 5 verification and EPLAN 2025/2027 build checks for SafetyBuilder."""

import json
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
SAFETY_CS = KIT / "EplanSchematicDsl.SafetyBuilder.cs"
LAYOUT_CS = KIT / "EplanSchematicDsl.Layout.cs"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")


EPLAN_SAFETY_STUBS = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using G = Eplan.EplApi.DataModel.Graphics;

namespace Eplan.EplApi.Base
{
    public struct PointD
    {
        public double X;
        public double Y;
        public PointD(double x, double y) { X = x; Y = y; }
    }

    public class BaseException : Exception
    {
        public BaseException(string message) : base(message) { }
    }

    public static class Enums
    {
        public enum PinPotentialType { Undefined, PE, N }
        public enum FunctionCategory { Terminal = 100, PLCTerminal = 300 }
    }

    public sealed class MultiLangString
    {
        public string Text;
        public MultiLangString() { }
        public MultiLangString(string text) { Text = text; }
        public override string ToString() { return Text ?? ""; }
    }

    public static class PathMap
    {
        public static string SubstitutePath(string raw) { return raw; }
    }
}

namespace Eplan.EplApi.DataModel.Graphics
{
    public struct Pen
    {
        public short ColorId;
        public short StyleId;
        public double PatternLength;
        public double Width;
        public int LineEndType;
        public Pen(short color, short style, double pattern, double width, int endType)
        {
            ColorId = color; StyleId = style; PatternLength = pattern; Width = width; LineEndType = endType;
        }
    }

    public class TextBase : SymbolReference
    {
        public enum JustificationType
        {
            TopLeft, TopCenter, TopRight, BottomLeft, BottomRight, BottomCenter, MiddleRight, MiddleLeft
        }
    }

    public class PropertyPlacement
    {
        public AnyPropertyId DisplayedProperty;
        public PointD Location;
        public double Height;
        public TextBase.JustificationType Justification;
        public bool IsVisible = true;
        public bool IsValid = true;
        public bool IsDocked;
        public void Remove() { IsVisible = false; IsValid = false; }
    }

    public class Rectangle
    {
        public Pen Pen;
        public PointD BottomLeft, TopRight;
        public string Text;
        public void Create(Page page) { page.GraphicRects.Add(this); }
        public void SetArea(PointD bl, PointD tr) { BottomLeft = bl; TopRight = tr; }
    }

    public class Text : TextBase
    {
        public Pen Pen;
        public string Content;
        public double Height;
        public double Rotation;
        public TextBase.JustificationType Justification;
    }

    public class Line
    {
        public Pen Pen;
        public PointD Start, End;
        public void Create(Page page, PointD start, PointD end) { Start = start; End = end; page.GraphicLines.Add(this); }
    }
}

namespace Eplan.EplApi.DataModel.MasterData
{
    public class FunctionDefinition
    {
        public Eplan.EplApi.Base.Enums.FunctionCategory Category;
        public short Group;
        public short Id;
        public FunctionDefinition(Project project, Eplan.EplApi.Base.Enums.FunctionCategory category, short group, short id)
        {
            Category = category;
            Group = group;
            Id = id;
        }
    }

    public class SymbolVariant { public string SymbolName; public int VariantNr; }

    public class ArticlePropertyValueBase
    {
        public object IsEmpty { get { return false; } }
    }

    public class ArticlePropertyValue : ArticlePropertyValueBase
    {
        public string Value;
        public new bool IsEmpty { get { return String.IsNullOrEmpty(Value); } }
        public override string ToString() { return Value ?? ""; }
        public static implicit operator ArticlePropertyValue(string v) { return new ArticlePropertyValue { Value = v }; }
    }

    public class ArticlePropertiesBase
    {
        public object ARTICLE_GROUPSYMBOLMACRO { get { return null; } }
    }

    public class ArticleProperties : ArticlePropertiesBase
    {
        public ArticlePropertyValue ARTICLE_MACRO = new ArticlePropertyValue();
        public new ArticlePropertyValue ARTICLE_GROUPSYMBOLMACRO { get; set; }
        public ArticleProperties()
        {
            ARTICLE_GROUPSYMBOLMACRO = new ArticlePropertyValue();
        }
    }

    public class Article
    {
        public bool IsValid = true;
        public string PartNr;
        public readonly ArticleProperties Properties = new ArticleProperties();
    }

    public class WindowMacro : IDisposable
    {
        public static class Enums
        {
            public enum RepresentationType { MultiLine = 1 }
            public enum NumerationMode { None = 0 }
        }
        public static readonly Dictionary<string, Action<Page, PointD, int>> SimulatedMacros =
            new Dictionary<string, Action<Page, PointD, int>>(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<string, Func<int, Action<Page, PointD, int>>> SimulatedMacroVariants =
            new Dictionary<string, Func<int, Action<Page, PointD, int>>>(StringComparer.OrdinalIgnoreCase);
        public Enums.RepresentationType RepresentationType { get; private set; }
        public void Open(string path, Project project, Enums.RepresentationType type, int variant, bool flag)
        {
            Func<int, Action<Page, PointD, int>> resolver;
            if (SimulatedMacroVariants.TryGetValue(path, out resolver))
            {
                if (resolver(variant) != null)
                {
                    RepresentationType = type;
                    return;
                }
                throw new BaseException("Variant not present in stub");
            }
            if (SimulatedMacros.ContainsKey(path))
            {
                RepresentationType = type;
                return;
            }
            throw new BaseException("Macro not registered in stub");
        }
        public void Dispose() { }
    }
}

namespace Eplan.EplApi.HEServices
{
    public class Insert
    {
        public enum MoveKind { Absolute }
        public void WindowMacro(string path, Eplan.EplApi.DataModel.MasterData.WindowMacro.Enums.RepresentationType type,
            int variant, Page page, PointD origin, MoveKind move,
            Eplan.EplApi.DataModel.MasterData.WindowMacro.Enums.NumerationMode mode)
        {
            Func<int, Action<Page, PointD, int>> resolver;
            if (Eplan.EplApi.DataModel.MasterData.WindowMacro.SimulatedMacroVariants.TryGetValue(path, out resolver))
            {
                var fn = resolver(variant);
                if (fn != null)
                {
                    fn(page, origin, variant);
                    return;
                }
                throw new BaseException("Variant not present in stub");
            }
            Action<Page, PointD, int> emitter;
            if (Eplan.EplApi.DataModel.MasterData.WindowMacro.SimulatedMacros.TryGetValue(path, out emitter))
            {
                emitter(page, origin, variant);
                return;
            }
            throw new BaseException("Macro not registered in stub");
        }
    }
}

namespace Eplan.EplApi.DataModel
{
    public class CannotAddArticleException : BaseException
    {
        public CannotAddArticleException(string message) : base(message) { }
    }

    public static class DocumentTypeManager
    {
        public enum DocumentType { Circuit, Overview, PanelLayout }
    }

    public struct AnyPropertyId
    {
        public int AsInt;
        public short Index;
    }

    public static class Properties
    {
        public static class Function
        {
            public static readonly AnyPropertyId FUNC_TEXT = new AnyPropertyId { AsInt = 20011 };
            public static readonly AnyPropertyId FUNC_ARTICLE_PARTNR = new AnyPropertyId { AsInt = 20100 };
            public static readonly AnyPropertyId FUNC_PINORTERMINALNUMBER = new AnyPropertyId { AsInt = 20020 };
            public static readonly AnyPropertyId FUNC_PLCPLUG_DESIGNATION_MANUAL = new AnyPropertyId { AsInt = 20400 };
            public static readonly AnyPropertyId FUNC_PLCADDRESS = new AnyPropertyId { AsInt = 20401 };
        }
    }

    public class PinBase
    {
        public enum Directions { Up, Down, Left, Right }
        public string Name { get; set; }
        public PointD Location;
        public Directions Direction;
        public Eplan.EplApi.Base.Enums.PinPotentialType PinPotential;
        public PinBase(double x, double y, Directions d, string name = "") { Location = new PointD(x, y); Direction = d; Name = name; }
    }

    public class IndexedStringMap
    {
        private readonly Dictionary<int, string> map = new Dictionary<int, string>();
        public string this[int index]
        {
            get { string v; return map.TryGetValue(index, out v) ? v : ""; }
            set { map[index] = value; }
        }
        public IEnumerable<KeyValuePair<int, string>> Entries { get { return map; } }
    }

    public class IndexedIntMap
    {
        private readonly Dictionary<int, int> map = new Dictionary<int, int>();
        public int this[int index]
        {
            get { int v; return map.TryGetValue(index, out v) ? v : 0; }
            set { map[index] = value; }
        }
    }

    public class FunctionPropertyBag
    {
        public MultiLangString FUNC_TEXT;
        public string FUNC_PLCPLUG_DESIGNATION_MANUAL;
        public string FUNC_PLCADDRESS;
        public string FUNC_PLCDATATYPE;
        public readonly IndexedStringMap FUNC_CONNECTIONDESIGNATION = new IndexedStringMap();
        public readonly IndexedStringMap FUNC_ARTICLE_PARTNR = new IndexedStringMap();
        public readonly IndexedStringMap FUNC_ARTICLE_VARIANT = new IndexedStringMap();
        public readonly IndexedIntMap FUNC_ARTICLE_COUNT = new IndexedIntMap();
    }

    public class SymbolReference
    {
        private static int nextId;
        public readonly int ObjectIdentifier = ++nextId;
        public Page Page;
        public string Name;
        public string VisibleName;
        public string Symbol;
        public string Library;
        public int Variant;
        public string Description;
        public string Color;
        public PointD Location;
        public SymbolVariant SymbolVariant = new SymbolVariant();
        public bool UseLocalPropertyPlacements;
        public bool IsValid = true;
        public readonly List<G.PropertyPlacement> PropertyPlacements = new List<G.PropertyPlacement>();
        public void SwitchLocalPropertyPlacements(bool local) { UseLocalPropertyPlacements = local; }
        public virtual void Remove() { IsValid = false; }
    }

    public class Group : SymbolReference
    {
        public void DeepUnGroup() { }
    }

    public class MacroBox : SymbolReference
    {
        public PointD[] GetBoundingBox() { return new[] { new PointD(0.0, 0.0), new PointD(0.0, 0.0) }; }
    }

    public class Function : SymbolReference
    {
        public PinBase[] Pins = new PinBase[0];
        public bool IsMainFunction;
        public string PartNumber;
        public FunctionDefinition FunctionDefinition;
        public readonly FunctionPropertyBag Properties = new FunctionPropertyBag();
        public void AddArticleReference(string part, string variant, int count)
        {
            PartNumber = part;
            Properties.FUNC_ARTICLE_PARTNR[1] = part;
            Properties.FUNC_ARTICLE_VARIANT[1] = variant;
            Properties.FUNC_ARTICLE_COUNT[1] = count;
        }
    }

    public class Page
    {
        public Project Project;
        public string Plant, Location, Counter, Title, Frame;
        public readonly List<SymbolReference> AllPlacements = new List<SymbolReference>();
        public SymbolReference[] AllFirstLevelPlacements { get { return AllPlacements.Where(p => p.IsValid).ToArray(); } }
        public Function[] Functions { get { return AllPlacements.OfType<Function>().Where(f => f.IsValid).ToArray(); } }
        public readonly List<G.Rectangle> Warnings = new List<G.Rectangle>();
        public readonly List<G.Rectangle> GraphicRects = new List<G.Rectangle>();
        public readonly List<G.Line> GraphicLines = new List<G.Line>();
        public readonly List<G.Text> Labels = new List<G.Text>();
        public readonly List<G.Line> DashedLines = new List<G.Line>();
        public readonly List<Tuple<string, string, PointD, PointD, string>> FieldBoxes =
            new List<Tuple<string, string, PointD, PointD, string>>();
        public readonly List<Tuple<string, int, List<Tuple<PointD, string>>>> RecordedCables =
            new List<Tuple<string, int, List<Tuple<PointD, string>>>>();
    }

    public class Project
    {
        public readonly List<Page> Pages = new List<Page>();
        public readonly List<Article> ArticlesList = new List<Article>();
        public readonly List<Tuple<string, string, int, string, string>> FinalizedStrips =
            new List<Tuple<string, string, int, string, string>>();
    }
}

namespace Eplan.EplApi.DataModel.EObjects
{
    public class Terminal : Function { public string KindName; }
    public class TerminalStrip : Function { }
    public class BoxedDevice : Function
    {
        public PointD BottomLeft, TopRight;
        public PointD[] GetBoundingBox() { return new[] { BottomLeft, TopRight }; }
    }
    public class PLC : Function
    {
        public PointD BottomLeft, TopRight;
        public void SetLogicalArea(PointD bl, PointD tr) { BottomLeft = bl; TopRight = tr; }
        public PointD[] GetBoundingBox() { return new[] { BottomLeft, TopRight }; }
    }
    public class Cable : Function
    {
        public PointD Start, End;
        public string CableType;
        public int WireCount;
        public string Length;
    }
    public class InterruptionPoint : SymbolReference { public bool IsStarSource; }
    public class ConnectionDefinitionPoint : Function { }
    public class LocationBox : SymbolReference { public PointD BottomLeft, TopRight; }
}

namespace EplanEngineering.Runtime
{
    public static class EplanProjectCli
    {
        public static Article[] SafeProjectArticles(Project project)
        {
            return project == null ? new Article[0] : project.ArticlesList.ToArray();
        }
    }

    public static class EplanApiToolkit
    {
        public sealed class CableCoreMap
        {
            public readonly List<Tuple<string, string>> Recorded = new List<Tuple<string, string>>();
            public void Add(ConnectionDefinitionPoint point, string core)
            {
                Recorded.Add(Tuple.Create(point.Name, core));
            }
        }

        internal static G.PropertyPlacement AppendProperty(SymbolReference symbol, AnyPropertyId prop,
            PointD offset, double height, G.TextBase.JustificationType align)
        {
            var p = new G.PropertyPlacement { DisplayedProperty = prop, Location = offset, Height = height, Justification = align, IsVisible = true };
            symbol.PropertyPlacements.Add(p);
            return p;
        }

        public static IList<G.Line> DashedLineC(Page page, PointD start, PointD end, short colorId,
            double width, double dash = 2.6, double gap = 1.6)
        {
            var line = new G.Line { Start = start, End = end };
            page.DashedLines.Add(line);
            return new List<G.Line> { line };
        }

        public static IList<G.Line> DashedRectC(Page page, PointD first, PointD opposite, short colorId,
            double width, double dash = 3.0, double gap = 1.8)
        {
            var line = new G.Line { Start = first, End = opposite };
            page.DashedLines.Add(line);
            return new List<G.Line> { line };
        }
    }

    public static partial class EplanSchematicDsl
    {
        public enum TeeStem { Down, Right, Up, Left }
        public enum TerminalKind { FeedThrough, ProtectiveEarth, Neutral }

        public sealed class CircuitBlockResult
        {
            public readonly List<Function> Functions = new List<Function>();
            public readonly List<Terminal> Terminals = new List<Terminal>();
            public readonly List<Cable> Cables = new List<Cable>();
            public readonly List<InterruptionPoint> Interruptions = new List<InterruptionPoint>();
            public readonly Dictionary<string, PointD> Ports = new Dictionary<string, PointD>(StringComparer.Ordinal);
        }

        public sealed class CableCoreCrossing
        {
            public CableCoreCrossing() { }
            public CableCoreCrossing(PointD location, string coreId) { Location = location; CoreId = coreId; }
            public PointD Location { get; set; }
            public string CoreId { get; set; }
        }

        public sealed class CableCrossingSpec
        {
            public CableCrossingSpec()
            {
                IsMain = true;
                ArticleVariant = "1";
                Crossings = new List<CableCoreCrossing>();
            }
            public string FullTag { get; set; }
            public PointD Start { get; set; }
            public PointD End { get; set; }
            public bool IsMain { get; set; }
            public string CableType { get; set; }
            public string Length { get; set; }
            public int WireCount { get; set; }
            public string Description { get; set; }
            public string PartNumber { get; set; }
            public string ArticleVariant { get; set; }
            public List<CableCoreCrossing> Crossings { get; set; }
            public EplanApiToolkit.CableCoreMap CoreMap { get; set; }
        }

        public static Page CreatePage(Project project, string plant, string location, string counter, string title,
            DocumentTypeManager.DocumentType type = DocumentTypeManager.DocumentType.Circuit, string frame = null, double scale = 1)
        {
            var page = new Page { Project = project, Plant = plant, Location = location, Counter = counter, Title = title, Frame = frame };
            project.Pages.Add(page);
            return page;
        }

        public static Function PlaceDevice(Page page, string fullTag, string library, string symbol, int variant,
            PointD origin, string description = null, string partNumber = null, string[] pins = null,
            bool main = true, string articleVariant = "1", bool pendingArticle = false)
        {
            if (symbol == "PLCC")
            {
                var plc = new PLC
                {
                    Page = page, Name = fullTag, Library = library, Symbol = symbol, Variant = variant,
                    Location = origin, Description = description, IsMainFunction = main, PartNumber = partNumber,
                    SymbolVariant = new SymbolVariant { SymbolName = symbol, VariantNr = variant }
                };
                if (!String.IsNullOrWhiteSpace(partNumber)) plc.AddArticleReference(partNumber, articleVariant, 1);
                page.AllPlacements.Add(plc);
                return plc;
            }
            PinBase[] createdPins;
            if (symbol == "DCP" || symbol == "PLCCP")
            {
                var dir = variant == 0 ? PinBase.Directions.Up : (variant == 2 ? PinBase.Directions.Down :
                    (variant == 1 ? PinBase.Directions.Left : PinBase.Directions.Right));
                createdPins = new[] { new PinBase(0, 0, dir) };
            }
            else
            {
                createdPins = new[] { new PinBase(0, 4, PinBase.Directions.Up), new PinBase(0, -4, PinBase.Directions.Down) };
            }
            var f = new Function
            {
                Page = page, Name = fullTag, Library = library, Symbol = symbol, Variant = variant, Location = origin,
                Description = description, IsMainFunction = main, PartNumber = partNumber, Pins = createdPins,
                SymbolVariant = new SymbolVariant { SymbolName = symbol, VariantNr = variant }
            };
            if (pins != null)
            {
                for (int i = 0; i < pins.Length; i++)
                    f.Properties.FUNC_CONNECTIONDESIGNATION[i + 1] = pins[i];
            }
            if (main && !String.IsNullOrWhiteSpace(partNumber))
                f.AddArticleReference(partNumber, articleVariant, 1);
            f.PropertyPlacements.Add(new G.PropertyPlacement { DisplayedProperty = new AnyPropertyId { AsInt = 20010 } });
            f.PropertyPlacements.Add(new G.PropertyPlacement { DisplayedProperty = new AnyPropertyId { AsInt = 20022 } });
            page.AllPlacements.Add(f);
            return f;
        }

        public static BoxedDevice AddDeviceBox(Page page, string fullTag, PointD bottomLeft, PointD topRight,
            string description = null, string partNumber = null, string articleVariant = "1")
        {
            var box = new BoxedDevice
            {
                Page = page, Name = fullTag, Symbol = "DC", Location = bottomLeft, BottomLeft = bottomLeft, TopRight = topRight,
                Description = description, PartNumber = partNumber, IsMainFunction = true,
                SymbolVariant = new SymbolVariant { SymbolName = "DC" }
            };
            if (!String.IsNullOrWhiteSpace(partNumber)) box.AddArticleReference(partNumber, articleVariant, 1);
            page.AllPlacements.Add(box);
            return box;
        }

        public static void ArrangeLeftLabels(Function function, double left = -4, double top = 4, double spacing = 2.8, double height = 1.6) { }
        internal static void MarkPending(Function function, string description, PointD offset, double height = 1.6) { }
        internal static MultiLangString Localized(string value) { return new MultiLangString(value); }

        public static Function AddCoil(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, int variant = 0, string articleVariant = "1")
        { return PlaceDevice(page, fullTag, "IEC_symbol", "K", variant, origin, description, partNumber, new[] { "A1", "A2" }, true, articleVariant); }

        public static Function AddContactNO(Page page, string fullTag, PointD origin,
            string description = null, string[] pins = null, int variant = 0)
        { return PlaceDevice(page, fullTag, "IEC_symbol", "S", variant, origin, description, pins: pins ?? new[] { "13", "14" }, main: false); }

        public static Function AddContactNC(Page page, string fullTag, PointD origin,
            string description = null, string[] pins = null, int variant = 0)
        { return PlaceDevice(page, fullTag, "IEC_symbol", "O", variant, origin, description, pins: pins ?? new[] { "21", "22" }, main: false); }

        public static Function AddPushButton(Page page, string fullTag, PointD origin, bool normallyClosed = false,
            string description = null, string partNumber = null, string[] pins = null, int variant = 0, string articleVariant = "1")
        { return PlaceDevice(page, fullTag, "IEC_symbol", normallyClosed ? "SOD" : "SSD", variant, origin, description, partNumber, pins, true, articleVariant); }

        public static Function AddEmergencyStop(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, string[] pins = null, int variant = 0,
            bool main = true, string articleVariant = "1")
        { return PlaceDevice(page, fullTag, "IEC_symbol", "SONOT2", variant, origin, description, partNumber, pins ?? new[] { "11", "12" }, main, articleVariant); }

        public static G.Rectangle AddWarningBox(Page page, PointD bottomLeft, PointD topRight, string text, double textHeight = 2.5)
        {
            RequireArea(bottomLeft, topRight);
            var rect = new G.Rectangle { BottomLeft = bottomLeft, TopRight = topRight, Text = text };
            page.Warnings.Add(rect);
            return rect;
        }

        public static Terminal AddTerminal(Page page, string stripTag, string designation, PointD origin,
            TerminalKind kind = TerminalKind.FeedThrough, bool isMainTerminal = true, string description = null,
            FunctionDefinition functionDefinition = null, string symbol = null, int variant = 0)
        {
            var t = new Terminal
            {
                Page = page, Name = stripTag + ":" + designation,
                Symbol = kind == TerminalKind.ProtectiveEarth ? "X2_PE" : "X2_NB",
                Location = origin, Description = description, KindName = kind.ToString(),
                IsMainFunction = isMainTerminal,
                Pins = new[] { new PinBase(0, 2, PinBase.Directions.Up), new PinBase(0, -2, PinBase.Directions.Down) },
                SymbolVariant = new SymbolVariant { SymbolName = kind == TerminalKind.ProtectiveEarth ? "X2_PE" : "X2_NB" }
            };
            page.AllPlacements.Add(t);
            return t;
        }

        public static TerminalStrip FinalizeTerminalStrip(Page page, string stripTag, IEnumerable<Terminal> terminals,
            string feedPart, string neutralPart, string earthPart, string stripDescription)
        {
            var list = terminals.ToArray();
            var strip = new TerminalStrip
            {
                Page = page, Name = stripTag, Symbol = "TDEF",
                Location = list.Length > 0 ? list[0].Location : new PointD(0, 0),
                Description = stripDescription, IsMainFunction = true
            };
            page.AllPlacements.Add(strip);
            page.Project.FinalizedStrips.Add(Tuple.Create(page.Counter, stripTag, list.Length, feedPart ?? "", earthPart ?? ""));
            return strip;
        }

        public static Cable AddCableWithCores(Page page, CableCrossingSpec spec)
        {
            var cable = new Cable
            {
                Page = page, Name = spec.FullTag, Symbol = "CABDL", Location = spec.Start,
                Start = spec.Start, End = spec.End, CableType = spec.CableType, WireCount = spec.WireCount,
                Description = spec.Description, PartNumber = spec.PartNumber, IsMainFunction = spec.IsMain
            };
            page.AllPlacements.Add(cable);
            var list = new List<Tuple<PointD, string>>();
            if (spec.Crossings != null)
            {
                foreach (var c in spec.Crossings)
                {
                    list.Add(Tuple.Create(c.Location, c.CoreId));
                    if (spec.CoreMap != null)
                    {
                        var cdp = new ConnectionDefinitionPoint { Page = page, Name = spec.FullTag, Location = c.Location };
                        spec.CoreMap.Add(cdp, c.CoreId);
                    }
                }
            }
            page.RecordedCables.Add(Tuple.Create(spec.FullTag, spec.WireCount, list));
            return cable;
        }

        public static LocationBox AddFieldLocationBox(Page page, string plant, string location,
            PointD bottomLeft, PointD topRight, string caption)
        {
            RequireArea(bottomLeft, topRight);
            var box = new LocationBox
            {
                Page = page, Name = "=" + plant + "+" + location, Symbol = "SC",
                Location = new PointD(bottomLeft.X, topRight.Y), BottomLeft = bottomLeft, TopRight = topRight,
                Description = caption
            };
            page.AllPlacements.Add(box);
            page.FieldBoxes.Add(Tuple.Create(plant, location, bottomLeft, topRight, caption ?? ""));
            return box;
        }

        public static ConnectionDefinitionPoint AddWireNumber(Page page, string designation, PointD origin,
            string color = null, bool visible = true, int variant = 0)
        {
            var cdp = new ConnectionDefinitionPoint { Page = page, Name = designation, Symbol = "CDPNG", Location = origin, Color = color };
            page.AllPlacements.Add(cdp);
            return cdp;
        }

        public static SymbolReference AddCorner(Page page, PointD origin, bool opensRight, bool opensUp)
        {
            var item = new SymbolReference
            {
                Page = page, Symbol = "CO", Variant = opensRight ? (opensUp ? 1 : 0) : (opensUp ? 2 : 3),
                Location = origin, SymbolVariant = new SymbolVariant { SymbolName = "CO" }
            };
            page.AllPlacements.Add(item);
            return item;
        }

        public static SymbolReference AddTee(Page page, PointD origin, TeeStem stem)
        {
            string sym = stem == TeeStem.Down ? "TLRU"
                : (stem == TeeStem.Right ? "TOUR" : (stem == TeeStem.Up ? "TLRO" : "TOUL"));
            var item = new SymbolReference
            {
                Page = page, Symbol = sym, Variant = 0,
                Location = origin, SymbolVariant = new SymbolVariant { SymbolName = sym }
            };
            page.AllPlacements.Add(item);
            return item;
        }

        public static InterruptionPoint AddInterruptionUp(Page page, string name, PointD origin, bool isStarSource = false)
        { return AddIp(page, "BPIN", 1, name, origin, isStarSource); }
        public static InterruptionPoint AddInterruptionDown(Page page, string name, PointD origin, bool isStarSource = false)
        { return AddIp(page, "BPIN", 3, name, origin, isStarSource); }
        public static InterruptionPoint AddInterruptionLeft(Page page, string name, PointD origin, bool isStarSource = false)
        { return AddIp(page, "BPIN", 2, name, origin, isStarSource); }
        public static InterruptionPoint AddInterruptionRight(Page page, string name, PointD origin, bool isStarSource = false)
        { return AddIp(page, "BP", 0, name, origin, isStarSource); }

        private static InterruptionPoint AddIp(Page page, string sym, int v, string name, PointD origin, bool star)
        {
            var ip = new InterruptionPoint { Page = page, Symbol = sym, Variant = v, Name = name, Location = origin, IsStarSource = star };
            page.AllPlacements.Add(ip);
            return ip;
        }

        public static G.Text AddZoneLabel(Page page, string text, PointD anchor, double height = 1.6)
        {
            var label = new G.Text { Content = text, Location = anchor, Height = height };
            page.Labels.Add(label);
            return label;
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
    }
}
"""


TEST_DRIVER_CS = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using D = EplanEngineering.Runtime.EplanSchematicDsl;
using T = EplanEngineering.Runtime.EplanApiToolkit;

public static class SafetySmokeDriver
{
    private static void AssertGeometryClean(Project project, D.SafetySystemConfig config)
    {
        double grid = config.GridMm;
        var mainDeviceTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var page in project.Pages)
        {
            var ipPositions = new HashSet<string>(StringComparer.Ordinal);
            var pinPositions = new HashSet<string>(StringComparer.Ordinal);

            foreach (var item in page.AllPlacements)
            {
                if (item is TerminalStrip || item is LocationBox || item is MacroBox) continue;
                if (!item.IsValid) continue;

                // Grid check for all primary electrical placements.
                if (Math.Abs(item.Location.X / grid - Math.Round(item.Location.X / grid)) > 1e-6)
                    throw new Exception("Off-grid X on page " + page.Counter + " for " + item.Symbol + " (" + item.Name + "): " + item.Location.X);
                if (!(item is Terminal) && Math.Abs(item.Location.Y / grid - Math.Round(item.Location.Y / grid)) > 1e-6)
                    throw new Exception("Off-grid Y on page " + page.Counter + " for " + item.Symbol + " (" + item.Name + "): " + item.Location.Y);

                // In-frame bounds check.
                if (item.Location.X < config.BottomLeft.X - 0.01 || item.Location.X > config.TopRight.X + 0.01 ||
                    item.Location.Y < config.BottomLeft.Y - 0.01 || item.Location.Y > config.TopRight.Y + 0.01)
                    throw new Exception("Out-of-frame placement on page " + page.Counter + " for " + item.Symbol + " (" + item.Name + "): " + item.Location.X + "," + item.Location.Y);

                var ip = item as InterruptionPoint;
                if (ip != null)
                {
                    string key = Math.Round(ip.Location.X, 2).ToString(CultureInfo.InvariantCulture) + "," +
                                 Math.Round(ip.Location.Y, 2).ToString(CultureInfo.InvariantCulture);
                    if (!ipPositions.Add(key))
                        throw new Exception("Overlapping InterruptionPoint at " + key + " on page " + page.Counter);
                }

                var func = item as Function;
                if (func != null && !(func is ConnectionDefinitionPoint) && !(func is Cable))
                {
                    if (func.IsMainFunction && !(func is Terminal))
                    {
                        if (!mainDeviceTags.Add(func.Name))
                            throw new Exception("Duplicate main function BOM entry for tag: " + func.Name);
                    }
                    for (int i = 0; i < func.Pins.Length; i++)
                    {
                        double px = func.Location.X + func.Pins[i].Location.X;
                        double py = func.Location.Y + func.Pins[i].Location.Y;
                        string pkey = Math.Round(px, 2).ToString(CultureInfo.InvariantCulture) + "," +
                                      Math.Round(py, 2).ToString(CultureInfo.InvariantCulture);
                        if (!pinPositions.Add(pkey))
                            throw new Exception("Overlapping electrical pin at " + pkey + " on page " + page.Counter + " (" + func.Name + "/" + func.Symbol + ")");
                    }
                }
            }

            // Verify every BoxedDevice/PLC boundary pin lies on its parent box edge.
            var boxes = page.AllPlacements.OfType<BoxedDevice>().Where(b => b.IsValid).ToArray();
            var plcs = page.AllPlacements.OfType<PLC>().Where(p => p.IsValid).ToArray();
            foreach (var dcp in page.AllPlacements.OfType<Function>().Where(f => f.IsValid && f.Symbol == "DCP"))
            {
                var owner = boxes.FirstOrDefault(b => String.Equals(b.Name, dcp.Name, StringComparison.OrdinalIgnoreCase));
                if (owner == null) throw new Exception("DCP pin has no parent BoxedDevice on page " + page.Counter + ": " + dcp.Name);
                double expectedY = dcp.Pins[0].Direction == PinBase.Directions.Up ? owner.TopRight.Y : owner.BottomLeft.Y;
                if (Math.Abs(dcp.Location.Y - expectedY) > 0.01)
                    throw new Exception("DCP pin off box edge for " + dcp.Name);
                if (dcp.Location.X < owner.BottomLeft.X - 0.01 || dcp.Location.X > owner.TopRight.X + 0.01)
                    throw new Exception("DCP pin outside box X span for " + dcp.Name);
            }
            foreach (var plccp in page.AllPlacements.OfType<Function>().Where(f => f.Symbol == "PLCCP"))
            {
                var owner = plcs.FirstOrDefault(b => String.Equals(b.Name, plccp.Name, StringComparison.OrdinalIgnoreCase));
                if (owner == null) throw new Exception("PLCCP pin has no parent PLCC on page " + page.Counter + ": " + plccp.Name);
                double expectedY = plccp.Pins[0].Direction == PinBase.Directions.Up ? owner.TopRight.Y : owner.BottomLeft.Y;
                if (Math.Abs(plccp.Location.Y - expectedY) > 0.01)
                    throw new Exception("PLCCP pin off PLCC edge for " + plccp.Name);
                if (plccp.Location.X < owner.BottomLeft.X - 0.01 || plccp.Location.X > owner.TopRight.X + 0.01)
                    throw new Exception("PLCCP pin outside PLCC X span for " + plccp.Name);
            }
        }
    }

    private static D.SafetySystemConfig MakeCompactConfig()
    {
        return new D.SafetySystemConfig
        {
            Plant = "SYS",
            Location = "C1",
            FieldLocation = "F1",
            StartPageNumber = 600,
            ControllerKind = D.SafetyControllerKind.SafetyRelay,
            ControllerTag = "=SYS+C1-KSR1",
            ControllerPartNumber = "SAFETY-RELAY-24V",
            ControllerDescription = "主安全继电器",
            SupplyNet = "24V0101",
            ZeroNet = "0V0101",
            SupplyPins = new[] { "A1", "A2" },
            StripTagPrefix = "=SYS+C1-X600",
            FeedTerminalPart = "TERM-2.5",
            EarthTerminalPart = "TERM-PE-2.5",
            CoreMap = new T.CableCoreMap(),
            PinEvidence = "Verified dual-channel safety relay and E-stop pinout datasheet",
            SafetyCategoryNote = "PL e / Cat. 4",
            ResetButtonTag = "=SYS+D1-SB60",
            ResetButtonPart = "PB-NO-BLUE",
            ResetButtonPins = new[] { "13", "14" },
            ResetLoopPins = new[] { "S33", "S34" },
            AuxMonitorPins = new[] { "41", "42" },
            AuxMonitorNet = "DI_SAFETY_OK",
            EmergencyStops = new[]
            {
                new D.SafetyEmergencyStopSpec
                {
                    DeviceTag = "=SYS+D1-SB1",
                    Description = "柜门急停",
                    PartNumber = "ESTOP-2NC",
                    Location = "D1",
                    Channel1Pins = new[] { "11", "12" },
                    Channel2Pins = new[] { "21", "22" },
                    TerminalsCh1 = new[] { "1", "2" },
                    TerminalsCh2 = new[] { "3", "4" },
                    CableTag = "=SYS+D1-W601",
                    CableType = "4x0.75"
                },
                new D.SafetyEmergencyStopSpec
                {
                    DeviceTag = "=SYS+F1-SB2",
                    Description = "操作台急停",
                    PartNumber = "ESTOP-2NC",
                    Location = "F1",
                    Channel1Pins = new[] { "11", "12" },
                    Channel2Pins = new[] { "21", "22" },
                    TerminalsCh1 = new[] { "5", "6" },
                    TerminalsCh2 = new[] { "7", "8" },
                    CableTag = "=SYS+F1-W602",
                    CableType = "4x0.75"
                }
            },
            EdmContacts = new[]
            {
                new D.SafetyEdmContactSpec { ContactorTag = "=SYS+C1-KM1", Description = "主接触器1 EDM", Pins = new[] { "21", "22" } },
                new D.SafetyEdmContactSpec { ContactorTag = "=SYS+C1-KM2", Description = "主接触器2 EDM", Pins = new[] { "21", "22" } }
            },
            OutputZones = new[]
            {
                new D.SafetyOutputZoneSpec
                {
                    ZoneName = "单轴 STO",
                    Channel1OutputPins = new[] { "13", "14" },
                    Channel2OutputPins = new[] { "23", "24" },
                    OutputFeed1Net = "24V0101",
                    OutputFeed2Net = "24V0101",
                    Sto1Net = "STO1_Z1",
                    Sto2Net = "STO2_Z1",
                    TargetCount = 1,
                    TargetDescriptions = new[] { "Drive-1" }
                },
                new D.SafetyOutputZoneSpec
                {
                    ZoneName = "多轴广播 STO",
                    Channel1OutputPins = new[] { "33", "34" },
                    Channel2OutputPins = new[] { "53", "54" },
                    OutputFeed1Net = "24V0101",
                    OutputFeed2Net = "24V0101",
                    Sto1Net = "STO1_Z2",
                    Sto2Net = "STO2_Z2",
                    TargetCount = 3,
                    TargetDescriptions = new[] { "Servo-X", "Servo-Y", "Servo-Z" }
                }
            }
        };
    }

    private static D.SafetySystemConfig MakeMultiPageConfig()
    {
        var estops = new List<D.SafetyEmergencyStopSpec>();
        for (int i = 1; i <= 6; i++)
        {
            int b = ((i - 1) % 4) * 4;
            var spec = new D.SafetyEmergencyStopSpec
            {
                DeviceTag = "=CELL+F1-SB" + i.ToString(CultureInfo.InvariantCulture),
                Description = "工位" + i.ToString(CultureInfo.InvariantCulture) + "急停",
                PartNumber = "ESTOP-2NC",
                Location = "F1",
                Channel1Pins = new[] { "11", "12" },
                Channel2Pins = new[] { "21", "22" },
                TerminalsCh1 = new[] { (b + 1).ToString(CultureInfo.InvariantCulture), (b + 2).ToString(CultureInfo.InvariantCulture) },
                TerminalsCh2 = new[] { (b + 3).ToString(CultureInfo.InvariantCulture), (b + 4).ToString(CultureInfo.InvariantCulture) },
                CableTag = "=CELL+F1-W60" + i.ToString(CultureInfo.InvariantCulture),
                CableType = "4x0.75"
            };
            if (i == 1)
            {
                spec.AuxMonitorPins = new[] { "33", "34" };
                spec.AuxMonitorDiNet = "DI_ESTOP1_AUX";
                spec.AuxMonitorPositiveNet = "24V0101";
            }
            estops.Add(spec);
        }

        return new D.SafetySystemConfig
        {
            Plant = "CELL",
            Location = "C1",
            FieldLocation = "F1",
            StartPageNumber = 600,
            ControllerKind = D.SafetyControllerKind.SafetyRelay,
            ControllerTag = "=CELL+C1-KSR1",
            ControllerPartNumber = "MODULAR-SAFETY-CTRL",
            ControllerDescription = "主安全控制器",
            SupplyNet = "24V0101",
            ZeroNet = "0V0101",
            SupplyPins = new[] { "A1", "A2" },
            StripTagPrefix = "=CELL+C1-XS",
            FeedTerminalPart = "TERM-2.5",
            EarthTerminalPart = "TERM-PE-2.5",
            CoreMap = new T.CableCoreMap(),
            PinEvidence = "Verified multi-station E-stop, guard-lock door and OSSD light curtain datasheet",
            SafetyCategoryNote = "PL d / Cat. 3",
            ResetButtonTag = "=CELL+D1-SB60",
            ResetButtonPart = "PB-RESET-NO",
            ResetButtonPins = new[] { "13", "14" },
            ResetLoopPins = new[] { "S33", "S34" },
            AuxMonitorPins = new[] { "91", "92" },
            AuxMonitorNet = "DI_SAFETY_READY",
            EmergencyStops = estops.ToArray(),
            SafetyDoors = new[]
            {
                new D.SafetyDoorSpec
                {
                    DeviceTag = "=CELL+F1-BG1",
                    Description = "前门电磁锁安全门",
                    PartNumber = "DOOR-GUARDLOCK",
                    Location = "F1",
                    Channel1Pins = new[] { "11", "12" },
                    Channel2Pins = new[] { "21", "22" },
                    TerminalsCh1 = new[] { "21", "22" },
                    TerminalsCh2 = new[] { "23", "24" },
                    HasGuardLock = true,
                    LockCoilPins = new[] { "A1", "A2" },
                    LockUnlockDoNet = "DO_DOOR1_UNLOCK",
                    LockCommonNet = "0V0101",
                    LockFeedbackPins = new[] { "33", "34" },
                    LockFeedbackDiNet = "DI_DOOR1_LOCKED",
                    CableTag = "=CELL+F1-W611",
                    CableType = "8x0.5"
                },
                new D.SafetyDoorSpec
                {
                    DeviceTag = "=CELL+F1-BG2",
                    Description = "后检修安全门",
                    PartNumber = "DOOR-RFID-2NC",
                    Location = "F1",
                    Channel1Pins = new[] { "11", "12" },
                    Channel2Pins = new[] { "21", "22" },
                    TerminalsCh1 = new[] { "25", "26" },
                    TerminalsCh2 = new[] { "27", "28" },
                    CableTag = "=CELL+F1-W612",
                    CableType = "4x0.5"
                }
            },
            LightCurtains = new[]
            {
                new D.SafetyLightCurtainSpec
                {
                    EmitterTag = "=CELL+F1-BL1T",
                    ReceiverTag = "=CELL+F1-BL1R",
                    Description = "上料口安全光栅",
                    EmitterPartNumber = "LC-TX-30",
                    ReceiverPartNumber = "LC-RX-30",
                    Location = "F1",
                    SupplyNet = "24V0101",
                    ZeroNet = "0V0101",
                    EarthNet = "PE",
                    EmitterSupplyPins = new[] { "1", "3" },
                    ReceiverSupplyPins = new[] { "1", "3" },
                    Ossd1Pin = "OSSD1",
                    Ossd2Pin = "OSSD2",
                    Ossd1Net = "LC1_OSSD1",
                    Ossd2Net = "LC1_OSSD2",
                    PinEvidence = "Light curtain M12 5-pin OSSD1(4)/OSSD2(2) datasheet",
                    CableTag = "=CELL+F1-W621",
                    CableType = "8x0.34"
                }
            },
            EdmContacts = new[]
            {
                new D.SafetyEdmContactSpec { ContactorTag = "=CELL+C1-KM61", Description = "主动力接触器1 EDM", Pins = new[] { "21", "22" } },
                new D.SafetyEdmContactSpec { ContactorTag = "=CELL+C1-KM62", Description = "主动力接触器2 EDM", Pins = new[] { "21", "22" } }
            },
            OutputZones = new[]
            {
                new D.SafetyOutputZoneSpec
                {
                    ZoneName = "伺服群组 STO",
                    Channel1OutputPins = new[] { "13", "14" },
                    Channel2OutputPins = new[] { "23", "24" },
                    OutputFeed1Net = "24V0101",
                    OutputFeed2Net = "24V0101",
                    Sto1Net = "STO_GRP1_A",
                    Sto2Net = "STO_GRP1_B",
                    TargetCount = 4,
                    TargetDescriptions = new[] { "Axis1", "Axis2", "Axis3", "Axis4" }
                },
                new D.SafetyOutputZoneSpec
                {
                    ZoneName = "主轴点对点 STO",
                    Channel1OutputPins = new[] { "33", "34" },
                    Channel2OutputPins = new[] { "43", "44" },
                    OutputFeed1Net = "24V0101",
                    OutputFeed2Net = "24V0101",
                    Sto1Net = "STO_SPINDLE_A",
                    Sto2Net = "STO_SPINDLE_B",
                    TargetCount = 1,
                    TargetDescriptions = new[] { "Spindle" }
                },
                new D.SafetyOutputZoneSpec
                {
                    ZoneName = "冗余安全接触器区",
                    Channel1OutputPins = new[] { "53", "54" },
                    Channel2OutputPins = new[] { "63", "64" },
                    OutputFeed1Net = "24V0101",
                    OutputFeed2Net = "24V0101",
                    Sto1Net = "SAFE_PWR_A",
                    Sto2Net = "SAFE_PWR_B",
                    TargetCount = 3,
                    Contactor1Tag = "=CELL+C1-KM61",
                    Contactor1Part = "KM-SAFETY-24V",
                    Contactor2Tag = "=CELL+C1-KM62",
                    Contactor2Part = "KM-SAFETY-24V",
                    CoilReturnNet = "0V0101"
                },
                new D.SafetyOutputZoneSpec
                {
                    ZoneName = "辅助传送 STO",
                    Channel1OutputPins = new[] { "73", "74" },
                    Channel2OutputPins = new[] { "83", "84" },
                    OutputFeed1Net = "24V0101",
                    OutputFeed2Net = "24V0101",
                    Sto1Net = "STO_CONV_A",
                    Sto2Net = "STO_CONV_B",
                    TargetCount = 2
                }
            }
        };
    }

    private static D.SafetySystemConfig MakeFPlcConfig()
    {
        return new D.SafetySystemConfig
        {
            Plant = "LINE1",
            Location = "C1",
            FieldLocation = "F1",
            StartPageNumber = 600,
            ControllerKind = D.SafetyControllerKind.SafetyPlcModule,
            ControllerTag = "=LINE1+C1-A601",
            ControllerPartNumber = "FPLC-SAFETY-MOD",
            ControllerDescription = "安全 PLC F-DI/F-DO 模块",
            SupplyNet = "24V0101",
            ZeroNet = "0V0101",
            SupplyPins = new[] { "L+", "M" },
            PinEvidence = "Verified F-DI/F-DO dual-channel module terminal assignment",
            SafetyCategoryNote = "SIL 3 / PL e",
            ResetButtonTag = "=LINE1+D1-SB61",
            ResetButtonPart = "PB-NO",
            ResetButtonPins = new[] { "13", "14" },
            EdmContacts = new[]
            {
                new D.SafetyEdmContactSpec { ContactorTag = "=LINE1+C1-KM71", Description = "F-DO 安全接触器1 EDM", Pins = new[] { "21", "22" } },
                new D.SafetyEdmContactSpec { ContactorTag = "=LINE1+C1-KM72", Description = "F-DO 安全接触器2 EDM", Pins = new[] { "21", "22" } }
            },
            PlcChannels = new[]
            {
                new D.SafetyPlcChannelSpec
                {
                    ChannelName = "ESTOP_GRP",
                    Plug = "X1",
                    PinCh1 = "1",
                    PinCh2 = "2",
                    AddressCh1 = "I10.0",
                    AddressCh2 = "I10.1",
                    TestPulsePin1 = "VS0",
                    TestPulsePin2 = "VS1",
                    IsOutput = false,
                    NetCh1 = "FDI_ESTOP_CH1",
                    NetCh2 = "FDI_ESTOP_CH2",
                    Description = "急停双通道"
                },
                new D.SafetyPlcChannelSpec
                {
                    ChannelName = "DOOR_GRP",
                    Plug = "X1",
                    PinCh1 = "3",
                    PinCh2 = "4",
                    AddressCh1 = "I10.2",
                    AddressCh2 = "I10.3",
                    TestPulsePin1 = "VS0",
                    TestPulsePin2 = "VS1",
                    IsOutput = false,
                    NetCh1 = "FDI_DOOR_CH1",
                    NetCh2 = "FDI_DOOR_CH2",
                    Description = "安全门双通道"
                },
                new D.SafetyPlcChannelSpec
                {
                    ChannelName = "LC_OSSD",
                    Plug = "X1",
                    PinCh1 = "5",
                    PinCh2 = "6",
                    AddressCh1 = "I10.4",
                    AddressCh2 = "I10.5",
                    IsOutput = false,
                    NetCh1 = "FDI_LC_OSSD1",
                    NetCh2 = "FDI_LC_OSSD2",
                    Description = "光栅 OSSD"
                },
                new D.SafetyPlcChannelSpec
                {
                    ChannelName = "STO_BUS",
                    Plug = "X2",
                    PinCh1 = "1",
                    PinCh2 = "2",
                    AddressCh1 = "Q10.0",
                    AddressCh2 = "Q10.1",
                    IsOutput = true,
                    NetCh1 = "FDO_STO1",
                    NetCh2 = "FDO_STO2",
                    Description = "伺服 STO 广播"
                },
                new D.SafetyPlcChannelSpec
                {
                    ChannelName = "KM_DRIVE",
                    Plug = "X2",
                    PinCh1 = "3",
                    PinCh2 = "4",
                    AddressCh1 = "Q10.2",
                    AddressCh2 = "Q10.3",
                    IsOutput = true,
                    NetCh1 = "FDO_KM1_CMD",
                    NetCh2 = "FDO_KM2_CMD",
                    Description = "冗余接触器指令"
                }
            },
            OutputZones = new[]
            {
                new D.SafetyOutputZoneSpec
                {
                    ZoneName = "伺服群 STO",
                    Channel1OutputPins = new[] { "13", "14" },
                    Channel2OutputPins = new[] { "23", "24" },
                    Sto1Net = "FDO_STO1",
                    Sto2Net = "FDO_STO2",
                    TargetCount = 3
                },
                new D.SafetyOutputZoneSpec
                {
                    ZoneName = "主电源冗余接触器",
                    Channel1OutputPins = new[] { "13", "14" },
                    Channel2OutputPins = new[] { "23", "24" },
                    OutputFeed1Net = "FDO_KM1_CMD",
                    OutputFeed2Net = "FDO_KM2_CMD",
                    Sto1Net = "MAIN_SAFE_A",
                    Sto2Net = "MAIN_SAFE_B",
                    TargetCount = 2,
                    Contactor1Tag = "=LINE1+C1-KM71",
                    Contactor1Part = "KM-SAFETY",
                    Contactor2Tag = "=LINE1+C1-KM72",
                    Contactor2Part = "KM-SAFETY",
                    CoilReturnNet = "0V0101"
                }
            }
        };
    }

    private static bool ExpectThrows<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
    }

    public static void Main(string[] args)
    {
        string cmd = args.Length > 0 ? args[0] : "";
        var json = new JavaScriptSerializer();

        if (cmd == "compact")
        {
            var cfg = MakeCompactConfig();
            var plans = D.PlanSafetyPagination(cfg);
            var prj = new Project();
            var res = D.BuildSafetyPages(prj, cfg);
            AssertGeometryClean(prj, cfg);

            var page0 = res.Pages[0];
            var ips = page0.AllPlacements.OfType<InterruptionPoint>().ToArray();
            var z1Sto1 = ips.Single(p => p.Name == "STO1_Z1");
            var z1Sto2 = ips.Single(p => p.Name == "STO2_Z1");
            var z2Sto1 = ips.Single(p => p.Name == "STO1_Z2");
            var z2Sto2 = ips.Single(p => p.Name == "STO2_Z2");
            var relayBox = page0.AllPlacements.OfType<BoxedDevice>().Single();
            var blueLabels = page0.Labels.Where(l => l.Pen.ColorId == 5).Select(l => l.Content).ToArray();

            Console.WriteLine(json.Serialize(new
            {
                planCount = plans.Length,
                planRole = plans[0].Role,
                planPage = plans[0].PageNumber,
                planStations = plans[0].StationCount,
                planZones = plans[0].OutputZoneCount,
                pageCount = res.Pages.Length,
                stripCount = res.TerminalStrips.Length,
                stripTerminalCount = prj.FinalizedStrips.Sum(s => s.Item3),
                stoPairCount = res.StoNetPairs.Length,
                estopSymbols = page0.AllPlacements.OfType<Function>().Count(f => f.Symbol == "SONOT2"),
                dcpCount = page0.AllPlacements.OfType<Function>().Count(f => f.Symbol == "DCP"),
                edmNcCount = page0.AllPlacements.OfType<Function>().Count(f => f.Symbol == "O"),
                resetCount = page0.AllPlacements.OfType<Function>().Count(f => f.Symbol == "SSD"),
                noContactCount = page0.AllPlacements.OfType<Function>().Count(f => f.Symbol == "S"),
                cableCount = page0.RecordedCables.Count,
                recordedCoreCount = cfg.CoreMap.Recorded.Count,
                fieldBoxCount = page0.FieldBoxes.Count,
                relayWidth = relayBox.TopRight.X - relayBox.BottomLeft.X,
                relayRightX = relayBox.TopRight.X,
                hasTopSupplyTee = page0.AllPlacements.Any(s => s.Symbol == "TLRU"),
                graphicRectCount = page0.GraphicRects.Count,
                graphicLineCount = page0.GraphicLines.Count,
                hasCoilLabel = blueLabels.Any(s => s.Contains("24V DC")),
                hasNoteTitle = blueLabels.Any(s => s == "安全急停与双路 STO 回路说明"),
                noteHasCat = blueLabels.Any(s => s.Contains("PL e / Cat. 4")),
                noteHasSto = blueLabels.Any(s => s.Contains("STO1_Z1") && s.Contains("STO2_Z1")),
                z1IsStar = z1Sto1.IsStarSource || z1Sto2.IsStarSource,
                z2IsStar = z2Sto1.IsStarSource && z2Sto2.IsStarSource
            }));
        }
        else if (cmd == "r05-extras")
        {
            // 1. Custom NoteTitle & NoteLines on R05 compact layout (all NoteLines formatted as bullets; default title when NoteTitle omitted)
            var cfgCustom = MakeCompactConfig();
            cfgCustom.NoteTitle = "定制安全说明";
            cfgCustom.NoteLines = new[] { "双路 STO 严禁短接", "急停状态回传 PLC" };
            var prjCustom = new Project();
            var resCustom = D.BuildSafetyPages(prjCustom, cfgCustom);
            AssertGeometryClean(prjCustom, cfgCustom);
            var customBlue = resCustom.Pages[0].Labels.Where(l => l.Pen.ColorId == 5).Select(l => l.Content).ToArray();

            var cfgDefaultTitle = MakeCompactConfig();
            cfgDefaultTitle.NoteLines = new[] { "单行定制规范", "第二条规范" };
            var prjDefaultTitle = new Project();
            var resDefaultTitle = D.BuildSafetyPages(prjDefaultTitle, cfgDefaultTitle);
            AssertGeometryClean(prjDefaultTitle, cfgDefaultTitle);
            var defTitleBlue = resDefaultTitle.Pages[0].Labels.Where(l => l.Pen.ColorId == 5).Select(l => l.Content).ToArray();

            // Verify E-stop CH1/CH2 labels are on the RIGHT with non-empty VisibleName and cyan field box left edge is >= 10 mm left of CH1.
            var compactEstops = resCustom.Pages[0].AllPlacements.OfType<Function>().Where(f => f.IsValid && f.Symbol == "SONOT2").ToArray();
            bool estopLabelsRight = compactEstops.Length == 4 && compactEstops.All(e =>
                !String.IsNullOrWhiteSpace(e.VisibleName) && e.VisibleName.StartsWith("+", StringComparison.Ordinal) &&
                e.PropertyPlacements.Any(p => p.IsValid && p.IsVisible && !p.IsDocked && p.DisplayedProperty.AsInt == 20010 &&
                    p.Location.X > 0.0 && p.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.TopLeft));
            var firstEstop = compactEstops.OrderBy(e => e.Location.X).First();
            var firstFieldBox = resCustom.Pages[0].FieldBoxes.OrderBy(b => b.Item3.X).First();
            double fieldLeftClearance = firstEstop.Location.X - firstFieldBox.Item3.X;

            // 2. Legacy opt-out (UseR05CompactLayout = false)
            var cfgLegacy = MakeCompactConfig();
            cfgLegacy.UseR05CompactLayout = false;
            var prjLegacy = new Project();
            var resLegacy = D.BuildSafetyPages(prjLegacy, cfgLegacy);
            AssertGeometryClean(prjLegacy, cfgLegacy);
            var legacyBox = resLegacy.Pages[0].AllPlacements.OfType<BoxedDevice>().Single(b => b.IsValid);

            // 3. Realistic vendor RT=1 macro with (0,0) MacroBox sentinel + internal decorative 2-pin K coil
            // emitted BEFORE external single-pin DCP terminals + tight reset pins (S52/S34 < 28 mm -> right-labeled reset button).
            string simMacro = Path.Combine(Path.GetTempPath(), "sim_safety_relay_" + Guid.NewGuid().ToString("N") + ".ema");
            File.WriteAllText(simMacro, "stub");
            bool macroInserted = false;
            string macroHostName = "";
            bool macroA1Aligned = false, macroA2Aligned = false, macroResetAligned = false, macroDoglegsMatchPins = false;
            bool macroHostLabelsClean = false, macroZeroWireInBounds = false, macroResetRightVisible = false;
            try
            {
                WindowMacro.SimulatedMacros[simMacro] = (pg, origin, v) =>
                {
                    macroInserted = true;
                    // Intentional +2mm off-grid pin offset on first pass to verify auto-grid snap & re-insert.
                    double ox = origin.X + 2.0;
                    double oy = origin.Y - 2.0;
                    // EPLAN (0,0) sentinel MacroBox that previously dragged BodyLeft=0 and BodyBottom=0!
                    pg.AllPlacements.Add(new MacroBox { Page = pg, Location = new PointD(0.0, 0.0) });
                    // Internal decorative 2-pin K coil emitted FIRST at ox+24 — MUST NOT shadow external DCP A1/A2 at ox+8!
                    var innerCoil = new Function
                    {
                        Page = pg, Name = "MACRO_RELAY", Symbol = "K", IsMainFunction = false,
                        SymbolVariant = new SymbolVariant { SymbolName = "K" },
                        Location = new PointD(ox + 24.0, oy - 20.0),
                        Pins = new[]
                        {
                            new PinBase(0.0, 4.0, PinBase.Directions.Up, "A1"),
                            new PinBase(0.0, -4.0, PinBase.Directions.Down, "A2")
                        }
                    };
                    innerCoil.Properties.FUNC_CONNECTIONDESIGNATION[1] = "A1";
                    innerCoil.Properties.FUNC_CONNECTIONDESIGNATION[2] = "A2";
                    pg.AllPlacements.Add(innerCoil);

                    var host = new BoxedDevice
                    {
                        Page = pg, Name = "MACRO_RELAY", Symbol = "DC", IsMainFunction = true,
                        SymbolVariant = new SymbolVariant { SymbolName = "DC" },
                        Location = new PointD(ox, oy),
                        BottomLeft = new PointD(ox, oy - 40.0),
                        TopRight = new PointD(ox + 80.0, oy)
                    };
                    pg.AllPlacements.Add(host);
                    var topPins = new[]
                    {
                        Tuple.Create("A1", 8.0), Tuple.Create("S11", 24.0), Tuple.Create("S21", 40.0),
                        Tuple.Create("S22", 56.0), Tuple.Create("S12", 72.0)
                    };
                    foreach (var tp in topPins)
                    {
                        var pf = new Function
                        {
                            Page = pg, Name = "MACRO_RELAY", Symbol = "DCP", IsMainFunction = false,
                            SymbolVariant = new SymbolVariant { SymbolName = "DCP" },
                            Location = new PointD(ox + tp.Item2, oy),
                            Pins = new[] { new PinBase(0, 0, PinBase.Directions.Up, tp.Item1) }
                        };
                        pf.Properties.FUNC_CONNECTIONDESIGNATION[1] = tp.Item1;
                        pg.AllPlacements.Add(pf);
                    }
                    var botPins = new[]
                    {
                        Tuple.Create("A2", 8.0), Tuple.Create("S52", 56.0), Tuple.Create("S34", 72.0)
                    };
                    foreach (var bp in botPins)
                    {
                        var pf = new Function
                        {
                            Page = pg, Name = "MACRO_RELAY", Symbol = "DCP", IsMainFunction = false,
                            SymbolVariant = new SymbolVariant { SymbolName = "DCP" },
                            Location = new PointD(ox + bp.Item2, oy - 40.0),
                            Pins = new[] { new PinBase(0, 0, PinBase.Directions.Down, bp.Item1) }
                        };
                        pf.Properties.FUNC_CONNECTIONDESIGNATION[1] = bp.Item1;
                        pg.AllPlacements.Add(pf);
                    }
                };
                var cfgMacro = MakeCompactConfig();
                cfgMacro.ControllerMacroPath = simMacro;
                cfgMacro.ControllerMacroVariant = 0;
                cfgMacro.EdmContacts = new D.SafetyEdmContactSpec[0];
                var prjMacro = new Project();
                var resMacro = D.BuildSafetyPages(prjMacro, cfgMacro);
                AssertGeometryClean(prjMacro, cfgMacro);
                var macroPage = resMacro.Pages[0];
                var validPlacements = macroPage.AllPlacements.Where(p => p.IsValid).ToArray();
                var macroHost = validPlacements.OfType<BoxedDevice>().Single();
                macroHostName = macroHost.Name;

                var macroPinMap = validPlacements.OfType<Function>()
                    .Where(f => f.Symbol == "DCP")
                    .ToDictionary(f => f.Properties.FUNC_CONNECTIONDESIGNATION[1], f => f.Location, StringComparer.OrdinalIgnoreCase);

                double a1x = macroPinMap["A1"].X;
                double a2x = macroPinMap["A2"].X;
                double s52x = macroPinMap["S52"].X;
                double s34x = macroPinMap["S34"].X;
                double topRailY = validPlacements.OfType<InterruptionPoint>().First(ip => ip.Name == cfgMacro.SupplyNet).Location.Y;
                macroA1Aligned = validPlacements.Any(s => (s.Symbol == "TLRU" || s.Symbol == "CO") && Math.Abs(s.Location.X - a1x) < 0.01 && Math.Abs(s.Location.Y - topRailY) < 0.01);
                macroA2Aligned = validPlacements.OfType<InterruptionPoint>().Any(ip => ip.Name == cfgMacro.ZeroNet && Math.Abs(ip.Location.X - a2x) < 0.01);

                // Verify host tags (20010 / 20100 / 20011) sit strictly at dx = -6.0 left of macro body (NOT clipped at x < 0 by MacroBox!)
                var hostDt = macroHost.PropertyPlacements.SingleOrDefault(p => p.IsValid && p.IsVisible && !p.IsDocked && p.DisplayedProperty.AsInt == 20010);
                var hostPart = macroHost.PropertyPlacements.SingleOrDefault(p => p.IsValid && p.IsVisible && !p.IsDocked && p.DisplayedProperty.AsInt == 20100);
                var hostDesc = macroHost.PropertyPlacements.SingleOrDefault(p => p.IsValid && p.IsVisible && !p.IsDocked && p.DisplayedProperty.AsInt == 20011);
                macroHostLabelsClean = macroHost.VisibleName == "+C1-KSR1" &&
                    hostDt != null && Math.Abs(hostDt.Location.X - (-6.0)) < 0.01 && Math.Abs(hostDt.Height - 2.2) < 0.01 &&
                    hostDt.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.TopRight &&
                    hostPart != null && Math.Abs(hostPart.Location.X - (-6.0)) < 0.01 && Math.Abs(hostPart.Height - 1.7) < 0.01 &&
                    hostDesc != null && Math.Abs(hostDesc.Location.X - (-6.0)) < 0.01 && Math.Abs(hostDesc.Height - 1.8) < 0.01;

                // Verify 0V wire number sits cleanly above BottomLeft.Y (NOT dragged down by MacroBox y=0!)
                var zeroWireCdp = validPlacements.OfType<ConnectionDefinitionPoint>()
                    .SingleOrDefault(c => c.Name == cfgMacro.ZeroNet && Math.Abs(c.Location.X - a2x) < 0.01);
                macroZeroWireInBounds = zeroWireCdp != null && zeroWireCdp.Location.Y > cfgMacro.BottomLeft.Y + 20.0;

                var resetBtn = validPlacements.OfType<Function>().Single(f => f.Symbol == "SSD");
                macroResetAligned = Math.Abs(resetBtn.Location.X - s34x) < 0.01 &&
                    validPlacements.Any(s => s.Symbol == "CO" && Math.Abs(s.Location.X - s52x) < 0.01) &&
                    validPlacements.Any(s => s.Symbol == "CO" && Math.Abs(s.Location.X - s34x) < 0.01);
                macroResetRightVisible = resetBtn.VisibleName == "+D1-SB60" &&
                    resetBtn.PropertyPlacements.Any(p => p.IsValid && p.IsVisible && !p.IsDocked &&
                        p.DisplayedProperty.AsInt == 20010 && p.Location.X > 0.0 &&
                        p.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.TopLeft);
                macroDoglegsMatchPins = new[] { "S11", "S12", "S21", "S22" }.All(pn =>
                {
                    double px = macroPinMap[pn].X;
                    bool hasCorner = validPlacements.Any(s => s.Symbol == "CO" && Math.Abs(s.Location.X - px) < 0.01);
                    bool directTerm = validPlacements.OfType<Terminal>().Any(t => Math.Abs(t.Location.X - px) < 0.01);
                    return hasCorner || directTerm;
                });
            }
            finally
            {
                WindowMacro.SimulatedMacros.Remove(simMacro);
                if (File.Exists(simMacro)) File.Delete(simMacro);
            }

            Console.WriteLine(json.Serialize(new
            {
                customHasTitle = customBlue.Contains("定制安全说明"),
                customHasBothBullets = customBlue.Any(s => s == "· 双路 STO 严禁短接") && customBlue.Any(s => s == "· 急停状态回传 PLC"),
                defaultTitlePreserved = defTitleBlue.Contains("安全急停与双路 STO 回路说明") && defTitleBlue.Any(s => s == "· 单行定制规范"),
                estopLabelsRight = estopLabelsRight,
                fieldLeftClearance = fieldLeftClearance,
                legacyWarningCount = resLegacy.Pages[0].Warnings.Count,
                legacyRelayWidth = legacyBox.TopRight.X - legacyBox.BottomLeft.X,
                macroInserted = macroInserted,
                macroHostName = macroHostName,
                macroA1Aligned = macroA1Aligned,
                macroA2Aligned = macroA2Aligned,
                macroResetAligned = macroResetAligned,
                macroDoglegsMatchPins = macroDoglegsMatchPins,
                macroHostLabelsClean = macroHostLabelsClean,
                macroZeroWireInBounds = macroZeroWireInBounds,
                macroResetRightVisible = macroResetRightVisible
            }));
        }
        else if (cmd == "multipage")
        {
            var cfg = MakeMultiPageConfig();
            var plans = D.PlanSafetyPagination(cfg);
            var prj = new Project();
            var res = D.BuildSafetyPages(prj, cfg);
            AssertGeometryClean(prj, cfg);

            var allIps = res.Pages.SelectMany(p => p.AllPlacements.OfType<InterruptionPoint>()).ToArray();
            var chainIps = allIps.Where(ip => ip.Name.StartsWith("SAFETY_CH", StringComparison.Ordinal)).ToArray();
            bool allChainPaired = chainIps.GroupBy(ip => ip.Name, StringComparer.OrdinalIgnoreCase)
                .All(g => g.Count() == 2 && g.Select(p => p.Page.Counter).Distinct().Count() == 2);
            bool ossd1Paired = allIps.Count(ip => ip.Name == "LC1_OSSD1") == 2;
            bool ossd2Paired = allIps.Count(ip => ip.Name == "LC1_OSSD2") == 2;

            var allFuncs = res.Pages.SelectMany(p => p.AllPlacements.OfType<Function>()).ToArray();
            var stoStarMap = res.StoNetPairs.ToDictionary(
                pair => pair.Item1,
                pair => allIps.Single(ip => ip.Name == pair.Item1).IsStarSource);

            Console.WriteLine(json.Serialize(new
            {
                pages = plans.Select(p => new { num = p.PageNumber, role = p.Role, stations = p.StationCount, zones = p.OutputZoneCount }).ToArray(),
                stripCount = res.TerminalStrips.Length,
                stripNames = res.TerminalStrips.Select(s => s.Name).ToArray(),
                stoPairCount = res.StoNetPairs.Length,
                stoStarMap = stoStarMap,
                allChainPaired = allChainPaired,
                chainNetCount = chainIps.Select(ip => ip.Name).Distinct().Count(),
                ossd1Paired = ossd1Paired,
                ossd2Paired = ossd2Paired,
                guardLockSolenoids = allFuncs.Count(f => f.Symbol == "Y1"),
                peTerminals = res.Pages.SelectMany(p => p.AllPlacements.OfType<Terminal>()).Count(t => t.Symbol == "X2_PE"),
                contactorCoils = allFuncs.Count(f => f.Symbol == "K"),
                dashedBeams = res.Pages.Sum(p => p.DashedLines.Count),
                cableCount = res.Pages.Sum(p => p.RecordedCables.Count),
                recordedCores = cfg.CoreMap.Recorded.Count
            }));
        }
        else if (cmd == "fplc")
        {
            var cfg = MakeFPlcConfig();
            var plans = D.PlanSafetyPagination(cfg);
            var prj = new Project();
            var res = D.BuildSafetyPages(prj, cfg);
            AssertGeometryClean(prj, cfg);

            var allFuncs = res.Pages.SelectMany(p => p.AllPlacements.OfType<Function>()).ToArray();
            var allIps = res.Pages.SelectMany(p => p.AllPlacements.OfType<InterruptionPoint>()).ToArray();
            var plccps = allFuncs.Where(f => f.Symbol == "PLCCP").ToArray();
            var fdiPins = plccps.Where(f => f.FunctionDefinition != null && f.FunctionDefinition.Group == 1 && f.FunctionDefinition.Id == 2).ToArray();
            var fdoPins = plccps.Where(f => f.FunctionDefinition != null && f.FunctionDefinition.Group == 1 && f.FunctionDefinition.Id == 3).ToArray();
            var pwrOrTpPins = plccps.Where(f => f.FunctionDefinition != null && f.FunctionDefinition.Group == 2).ToArray();

            var fdoSto1 = allIps.Where(ip => ip.Name == "FDO_STO1").ToArray();
            var expSafeA = allIps.Where(ip => ip.Name == "MAIN_SAFE_A").ToArray();

            // Also verify F-PLC combined with external field E-stops + Light Curtain.
            var hybridCfg = MakeFPlcConfig();
            hybridCfg.EmergencyStops = new[]
            {
                new D.SafetyEmergencyStopSpec
                {
                    DeviceTag = "=LINE1+F1-SB1",
                    Description = "现场急停",
                    Location = "F1",
                    TerminalsCh1 = new[] { "1", "2" },
                    TerminalsCh2 = new[] { "3", "4" }
                }
            };
            var hybridPlans = D.PlanSafetyPagination(hybridCfg);
            var hybridPrj = new Project();
            D.BuildSafetyPages(hybridPrj, hybridCfg);
            AssertGeometryClean(hybridPrj, hybridCfg);

            Console.WriteLine(json.Serialize(new
            {
                pages = plans.Select(p => new { num = p.PageNumber, role = p.Role, stations = p.StationCount, zones = p.OutputZoneCount }).ToArray(),
                plccCount = res.Pages.SelectMany(p => p.AllPlacements.OfType<PLC>()).Count(),
                fdiPinCount = fdiPins.Length,
                fdoPinCount = fdoPins.Length,
                pwrOrTpPinCount = pwrOrTpPins.Length,
                fdoSto1Count = fdoSto1.Length,
                fdoSto1IsStar = fdoSto1.Length == 1 && fdoSto1[0].IsStarSource,
                expSafeACount = expSafeA.Length,
                expSafeAIsStar = expSafeA.Length == 1 && expSafeA[0].IsStarSource,
                expansionCoils = allFuncs.Count(f => f.Symbol == "K"),
                stoPairCount = res.StoNetPairs.Length,
                hybridRoles = hybridPlans.Select(p => p.Role).ToArray()
            }));
        }
        else if (cmd == "anticheat")
        {
            var checks = new Dictionary<string, bool>();

            checks["missingPinEvidence"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.PinEvidence = "   ";
                D.PlanSafetyPagination(c);
            });

            checks["noSafetyInputs"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.EmergencyStops = new D.SafetyEmergencyStopSpec[0];
                D.PlanSafetyPagination(c);
            });

            checks["estopCh1EqualsCh2"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.EmergencyStops[0].Channel2Pins = new[] { "11", "12" };
                D.PlanSafetyPagination(c);
            });

            checks["estopCh1PartialOverlapCh2"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.EmergencyStops[0].Channel2Pins = new[] { "12", "22" };
                D.PlanSafetyPagination(c);
            });

            checks["estopTerminalsCollide"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.EmergencyStops[0].TerminalsCh2 = new[] { "2", "4" };
                D.PlanSafetyPagination(c);
            });

            checks["estopAsymmetricTerminals"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.EmergencyStops[0].TerminalsCh2 = null;
                D.PlanSafetyPagination(c);
            });

            checks["doorCh1EqualsCh2"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeMultiPageConfig();
                c.SafetyDoors[0].Channel2Pins = new[] { "11", "22" };
                D.PlanSafetyPagination(c);
            });

            checks["doorGuardLockMissingDo"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeMultiPageConfig();
                c.SafetyDoors[0].LockUnlockDoNet = "";
                D.PlanSafetyPagination(c);
            });

            checks["lightCurtainOssdPinCollide"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeMultiPageConfig();
                c.LightCurtains[0].Ossd2Pin = "OSSD1";
                D.PlanSafetyPagination(c);
            });

            checks["lightCurtainOssdNetCollide"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeMultiPageConfig();
                c.LightCurtains[0].Ossd2Net = "lc1_ossd1";
                D.PlanSafetyPagination(c);
            });

            checks["lightCurtainMissingEvidence"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeMultiPageConfig();
                c.LightCurtains[0].PinEvidence = "";
                D.PlanSafetyPagination(c);
            });

            checks["outputZoneSto1EqualsSto2"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.OutputZones[0].Sto2Net = " sto1_z1 ";
                D.PlanSafetyPagination(c);
            });

            checks["outputZoneTargetCountZero"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.OutputZones[0].TargetCount = 0;
                D.PlanSafetyPagination(c);
            });

            checks["outputZonePinsCollide"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.OutputZones[0].Channel2OutputPins = new[] { "14", "24" };
                D.PlanSafetyPagination(c);
            });

            checks["outputZoneStoShortedToFeed"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.OutputZones[0].Sto1Net = "24V0101";
                D.PlanSafetyPagination(c);
            });

            checks["outputZoneSingleContactor"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeMultiPageConfig();
                c.OutputZones[2].Contactor2Tag = "";
                D.PlanSafetyPagination(c);
            });

            checks["outputZoneDuplicateContactor"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeMultiPageConfig();
                c.OutputZones[2].Contactor2Tag = c.OutputZones[2].Contactor1Tag;
                D.PlanSafetyPagination(c);
            });

            checks["duplicateStoAcrossZones"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.OutputZones[1].Sto1Net = "STO1_Z1";
                D.PlanSafetyPagination(c);
            });

            checks["fplcPinCh1EqualsCh2"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeFPlcConfig();
                c.PlcChannels[0].PinCh2 = "1";
                D.PlanSafetyPagination(c);
            });

            checks["fplcNetCh1EqualsCh2"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeFPlcConfig();
                c.PlcChannels[0].NetCh2 = "FDI_ESTOP_CH1";
                D.PlanSafetyPagination(c);
            });

            checks["fplcAddressCh1EqualsCh2"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeFPlcConfig();
                c.PlcChannels[0].AddressCh2 = "I10.0";
                D.PlanSafetyPagination(c);
            });

            checks["fplcTestPulseCollide"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeFPlcConfig();
                c.PlcChannels[0].TestPulsePin2 = "VS0";
                D.PlanSafetyPagination(c);
            });

            checks["fplcEmptyChannels"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeFPlcConfig();
                c.PlcChannels = new D.SafetyPlcChannelSpec[0];
                D.PlanSafetyPagination(c);
            });

            checks["duplicateTerminalsSamePage"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.EmergencyStops[1].TerminalsCh1 = new[] { "1", "9" };
                D.PlanSafetyPagination(c);
            });

            checks["malformedTag"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.ControllerTag = "=SYS+-KSR1";
                D.PlanSafetyPagination(c);
            });

            checks["supplyEqualsZero"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.ZeroNet = c.SupplyNet;
                D.PlanSafetyPagination(c);
            });

            checks["edmPointsToController"] = ExpectThrows<ArgumentException>(() => {
                var c = MakeCompactConfig();
                c.EdmContacts[0].ContactorTag = c.ControllerTag;
                D.PlanSafetyPagination(c);
            });

            Console.WriteLine(json.Serialize(checks));
        }
        else if (cmd == "boundaries")
        {
            // 1. Exactly 3 E-stops -> stays 1 Combined page at /600.
            var cfg3 = MakeCompactConfig();
            cfg3.EmergencyStops = new[]
            {
                cfg3.EmergencyStops[0],
                cfg3.EmergencyStops[1],
                new D.SafetyEmergencyStopSpec
                {
                    DeviceTag = "=SYS+F2-SB3",
                    Description = "机尾急停",
                    Location = "F2",
                    TerminalsCh1 = new[] { "9", "10" },
                    TerminalsCh2 = new[] { "11", "12" }
                }
            };
            var p3 = D.PlanSafetyPagination(cfg3);
            var prj3 = new Project();
            var res3 = D.BuildSafetyPages(prj3, cfg3);
            AssertGeometryClean(prj3, cfg3);

            // 2. 4 E-stops -> splits cleanly to /600 Inputs + /601 ControllerAndOutputs.
            var cfg4 = MakeCompactConfig();
            cfg4.EmergencyStops = new[]
            {
                cfg3.EmergencyStops[0],
                cfg3.EmergencyStops[1],
                cfg3.EmergencyStops[2],
                new D.SafetyEmergencyStopSpec
                {
                    DeviceTag = "=SYS+F3-SB4",
                    Description = "侧面急停",
                    Location = "F3",
                    TerminalsCh1 = new[] { "13", "14" },
                    TerminalsCh2 = new[] { "15", "16" }
                }
            };
            var p4 = D.PlanSafetyPagination(cfg4);
            var prj4 = new Project();
            D.BuildSafetyPages(prj4, cfg4);
            AssertGeometryClean(prj4, cfg4);

            // 3. Mixed 2 E-stops + 1 Light Curtain on one Inputs page + 6 EDM contacts + Reset (2-leg serpentine EDM).
            var cfgMixed = MakeCompactConfig();
            cfgMixed.LightCurtains = new[]
            {
                new D.SafetyLightCurtainSpec
                {
                    EmitterTag = "=SYS+F1-BL1T",
                    ReceiverTag = "=SYS+F1-BL1R",
                    Description = "入口光栅",
                    Location = "F1",
                    SupplyNet = "24V0101",
                    ZeroNet = "0V0101",
                    Ossd1Pin = "OSSD1",
                    Ossd2Pin = "OSSD2",
                    Ossd1Net = "LC_A_OSSD1",
                    Ossd2Net = "LC_A_OSSD2",
                    PinEvidence = "Verified OSSD pinout"
                }
            };
            cfgMixed.EdmContacts = Enumerable.Range(1, 6).Select(i => new D.SafetyEdmContactSpec
            {
                ContactorTag = "=SYS+C1-KM" + (10 + i).ToString(CultureInfo.InvariantCulture),
                Description = "EDM " + i.ToString(CultureInfo.InvariantCulture),
                Pins = new[] { "21", "22" }
            }).ToArray();
            var pMixed = D.PlanSafetyPagination(cfgMixed);
            var prjMixed = new Project();
            var resMixed = D.BuildSafetyPages(prjMixed, cfgMixed);
            AssertGeometryClean(prjMixed, cfgMixed);

            // 4. Multi-page F-PLC with 6 F-DI channels (paginates PLCC onto 2 ControllerAndOutputs pages).
            var cfgPlc6 = MakeFPlcConfig();
            var chList = new List<D.SafetyPlcChannelSpec>();
            for (int i = 1; i <= 6; i++)
            {
                chList.Add(new D.SafetyPlcChannelSpec
                {
                    ChannelName = "FDI_" + i.ToString(CultureInfo.InvariantCulture),
                    Plug = "X1",
                    PinCh1 = (2 * i - 1).ToString(CultureInfo.InvariantCulture),
                    PinCh2 = (2 * i).ToString(CultureInfo.InvariantCulture),
                    AddressCh1 = "I20." + (i - 1).ToString(CultureInfo.InvariantCulture),
                    AddressCh2 = "I21." + (i - 1).ToString(CultureInfo.InvariantCulture),
                    TestPulsePin1 = "VS0",
                    TestPulsePin2 = "VS1",
                    IsOutput = false,
                    NetCh1 = "FDI_NET_" + i.ToString(CultureInfo.InvariantCulture) + "_A",
                    NetCh2 = "FDI_NET_" + i.ToString(CultureInfo.InvariantCulture) + "_B",
                    Description = "安全输入 " + i.ToString(CultureInfo.InvariantCulture)
                });
            }
            chList.Add(cfgPlc6.PlcChannels[3]);
            cfgPlc6.PlcChannels = chList.ToArray();
            cfgPlc6.OutputZones = new[] { cfgPlc6.OutputZones[0] };
            var pPlc6 = D.PlanSafetyPagination(cfgPlc6);
            var prjPlc6 = new Project();
            D.BuildSafetyPages(prjPlc6, cfgPlc6);
            AssertGeometryClean(prjPlc6, cfgPlc6);

            Console.WriteLine(json.Serialize(new
            {
                threeStopPages = p3.Length,
                threeStopRole = p3[0].Role,
                threeStopTerminals = res3.Blocks[0].Terminals.Count,
                fourStopRoles = p4.Select(p => p.Role).ToArray(),
                mixedRoles = pMixed.Select(p => p.Role).ToArray(),
                mixedInputStations = pMixed[0].StationCount,
                mixedEdmCount = resMixed.Pages[1].AllPlacements.OfType<Function>().Count(f => f.Symbol == "O"),
                plc6Roles = pPlc6.Select(p => p.Role).ToArray(),
                plc6MainPlccCount = prjPlc6.Pages.SelectMany(p => p.AllPlacements.OfType<PLC>()).Count(p => p.IsMainFunction),
                plc6TotalPlccCount = prjPlc6.Pages.SelectMany(p => p.AllPlacements.OfType<PLC>()).Count()
            }));
        }
        else if (cmd == "v270-generality")
        {
            // 1. Non-S11/S12/S21/S22 relay macro (T11/T12/T21/T22) via ARTICLE_GROUPSYMBOLMACRO + MacroDirectory + variant 3 probing.
            string dir = Path.Combine(Path.GetTempPath(), "safety_v270_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string grpMacro = Path.Combine(dir, "alt_relay_v3.ema");
            string badMacro = Path.Combine(dir, "bad_pins_relay.ema");
            string multiMacro = Path.Combine(dir, "noncompact_relay.ema");
            File.WriteAllText(grpMacro, "stub");
            File.WriteAllText(badMacro, "stub");
            File.WriteAllText(multiMacro, "stub");
            try
            {
                int chosenVariant = -1;
                WindowMacro.SimulatedMacroVariants[grpMacro] = v =>
                {
                    if (v != 3) return null;
                    return (pg, origin, varNr) =>
                    {
                        chosenVariant = varNr;
                        var host = new BoxedDevice
                        {
                            Page = pg, Name = "ALT_RELAY", Symbol = "DC", IsMainFunction = true,
                            SymbolVariant = new SymbolVariant { SymbolName = "DC" },
                            Location = origin, BottomLeft = new PointD(origin.X, origin.Y - 40.0), TopRight = new PointD(origin.X + 80.0, origin.Y)
                        };
                        pg.AllPlacements.Add(host);
                        var topPins = new[] { Tuple.Create("A1", 8.0), Tuple.Create("T11", 24.0), Tuple.Create("T12", 40.0), Tuple.Create("T21", 56.0), Tuple.Create("T22", 72.0) };
                        foreach (var tp in topPins)
                        {
                            var pf = new Function
                            {
                                Page = pg, Name = "ALT_RELAY", Symbol = "DCP", IsMainFunction = false,
                                SymbolVariant = new SymbolVariant { SymbolName = "DCP" },
                                Location = new PointD(origin.X + tp.Item2, origin.Y),
                                Pins = new[] { new PinBase(0, 0, PinBase.Directions.Up, tp.Item1) }
                            };
                            pf.Properties.FUNC_CONNECTIONDESIGNATION[1] = tp.Item1;
                            pg.AllPlacements.Add(pf);
                        }
                        var botPins = new[] { Tuple.Create("A2", 8.0), Tuple.Create("Y1", 48.0), Tuple.Create("Y2", 64.0) };
                        foreach (var bp in botPins)
                        {
                            var pf = new Function
                            {
                                Page = pg, Name = "ALT_RELAY", Symbol = "DCP", IsMainFunction = false,
                                SymbolVariant = new SymbolVariant { SymbolName = "DCP" },
                                Location = new PointD(origin.X + bp.Item2, origin.Y - 40.0),
                                Pins = new[] { new PinBase(0, 0, PinBase.Directions.Down, bp.Item1) }
                            };
                            pf.Properties.FUNC_CONNECTIONDESIGNATION[1] = bp.Item1;
                            pg.AllPlacements.Add(pf);
                        }
                    };
                };

                var prjGrp = new Project();
                var artGrp = new Article { PartNr = "ALT-RELAY-T11" };
                artGrp.Properties.ARTICLE_GROUPSYMBOLMACRO = Path.GetFileName(grpMacro);
                prjGrp.ArticlesList.Add(artGrp);
                // Verify test stubs actually reproduce EPLAN 2027's AmbiguousMatchException under unqualified GetProperty!
                if (!ExpectThrows<System.Reflection.AmbiguousMatchException>(() => artGrp.Properties.GetType().GetProperty("ARTICLE_GROUPSYMBOLMACRO")) ||
                    !ExpectThrows<System.Reflection.AmbiguousMatchException>(() => artGrp.Properties.ARTICLE_GROUPSYMBOLMACRO.GetType().GetProperty("IsEmpty")))
                    throw new Exception("Test stub must trigger AmbiguousMatchException under unqualified GetProperty.");
                var cfgGrp = MakeCompactConfig();
                cfgGrp.ControllerPartNumber = "ALT-RELAY-T11";
                cfgGrp.ControllerDescription = "长中文双通道安全继电器急停监控模块说明";
                cfgGrp.MacroDirectory = dir;
                cfgGrp.ControllerMacroVariant = 0;
                cfgGrp.NoteLines = new[] { "这是一条非常长的中文安全工程说明条目用于验证在紧凑注释框内部自动换行而不溢出右侧图框边界的完整保护机制并在多轴伺服同步急停与安全门联锁及光栅保护全回路核验中确保所有字符严格位于注释边框以内" };
                cfgGrp.EmergencyStops[0].Description = "操作台左侧主急停按钮";
                var resGrp = D.BuildSafetyPages(prjGrp, cfgGrp);
                AssertGeometryClean(prjGrp, cfgGrp);

                var pgGrp = resGrp.Pages[0];
                var grpPins = pgGrp.AllPlacements.OfType<Function>().Where(f => f.IsValid && f.Symbol == "DCP")
                    .Select(f => f.Properties.FUNC_CONNECTIONDESIGNATION[1]).ToArray();
                bool t11Mapped = chosenVariant == 3 && grpPins.Contains("T11") && grpPins.Contains("T22");
                var grpHost = pgGrp.AllPlacements.OfType<BoxedDevice>().Single(b => b.IsValid);
                bool longDescWrapped = grpHost.Properties.FUNC_TEXT != null && grpHost.Properties.FUNC_TEXT.ToString().Contains("\n");
                bool noteWrapped = pgGrp.Labels.Any(l => l.Pen.ColorId == 5 && l.Content.Contains("\n"));
                var grpEstop = pgGrp.AllPlacements.OfType<Function>().First(f => f.IsValid && f.Symbol == "SONOT2");
                bool estopDescWrapped = !String.IsNullOrEmpty(grpEstop.Description) && grpEstop.Description.Contains("\n");

                // 2. Unmappable vendor macro must roll back cleanly (never leave E-stops disconnected!).
                WindowMacro.SimulatedMacros[badMacro] = (pg, origin, v) =>
                {
                    pg.AllPlacements.Add(new BoxedDevice
                    {
                        Page = pg, Name = "BAD_MACRO", Symbol = "DC", IsMainFunction = true,
                        SymbolVariant = new SymbolVariant { SymbolName = "DC" },
                        Location = origin, BottomLeft = new PointD(origin.X, origin.Y - 40.0), TopRight = new PointD(origin.X + 60.0, origin.Y)
                    });
                    var pf = new Function
                    {
                        Page = pg, Name = "BAD_MACRO", Symbol = "DCP", IsMainFunction = false,
                        SymbolVariant = new SymbolVariant { SymbolName = "DCP" },
                        Location = new PointD(origin.X + 8.0, origin.Y),
                        Pins = new[] { new PinBase(0, 0, PinBase.Directions.Up, "A1") }
                    };
                    pf.Properties.FUNC_CONNECTIONDESIGNATION[1] = "A1";
                    pg.AllPlacements.Add(pf);
                };
                var cfgRollback = MakeCompactConfig();
                cfgRollback.ControllerMacroPath = badMacro;
                cfgRollback.RelayInputPins = new[] { "T1", "IN1", "T2", "IN2" };
                cfgRollback.AllowMacroFallback = true;
                var prjRollback = new Project();
                var resRollback = D.BuildSafetyPages(prjRollback, cfgRollback);
                AssertGeometryClean(prjRollback, cfgRollback);
                var rbPins = resRollback.Pages[0].AllPlacements.OfType<Function>().Where(f => f.IsValid && f.Symbol == "DCP")
                    .Select(f => f.Properties.FUNC_CONNECTIONDESIGNATION[1]).ToArray();
                bool rollbackRestoredInputPins = rbPins.Contains("T1") && rbPins.Contains("IN1") && rbPins.Contains("T2") && rbPins.Contains("IN2");

                var cfgStrict = MakeCompactConfig();
                cfgStrict.ControllerMacroPath = badMacro;
                cfgStrict.AllowMacroFallback = false;
                bool strictMacroThrows = ExpectThrows<InvalidOperationException>(() => D.BuildSafetyPages(new Project(), cfgStrict));

                // 3. Multi-zone global net short prevention on same project (auto-isolation + explicit ChainNetPrefix)
                //    + elastic controller width + parameterized K1/K2 contactor contact & coil pins!
                var prjMulti = new Project();
                var cfgZone1 = MakeMultiPageConfig();
                cfgZone1.StartPageNumber = 600;
                cfgZone1.OutputZones[2].Contactor1ContactPins = null;
                cfgZone1.OutputZones[2].Contactor2ContactPins = null;
                cfgZone1.OutputZones[2].Contactor1CoilPins = new[] { "A1", "A2" };
                cfgZone1.OutputZones[2].Contactor2CoilPins = new[] { "B1", "B2" };
                var resZ1 = D.BuildSafetyPages(prjMulti, cfgZone1);
                AssertGeometryClean(prjMulti, cfgZone1);

                var cfgZone2 = MakeMultiPageConfig();
                cfgZone2.StartPageNumber = 620;
                cfgZone2.ControllerTag = "=CELL+C1-KSR2";
                cfgZone2.StripTagPrefix = "=CELL+C1-XS2";
                cfgZone2.ResetButtonTag = "=CELL+D1-SB62";
                for (int i = 0; i < cfgZone2.EmergencyStops.Length; i++)
                {
                    cfgZone2.EmergencyStops[i].DeviceTag = "=CELL+F2-SB" + (i + 1).ToString(CultureInfo.InvariantCulture);
                    cfgZone2.EmergencyStops[i].CableTag = "=CELL+F2-W62" + (i + 1).ToString(CultureInfo.InvariantCulture);
                }
                for (int i = 0; i < cfgZone2.SafetyDoors.Length; i++)
                {
                    cfgZone2.SafetyDoors[i].DeviceTag = "=CELL+F2-BG" + (i + 1).ToString(CultureInfo.InvariantCulture);
                    cfgZone2.SafetyDoors[i].CableTag = "=CELL+F2-W63" + (i + 1).ToString(CultureInfo.InvariantCulture);
                }
                cfgZone2.LightCurtains[0].EmitterTag = "=CELL+F2-BL2T";
                cfgZone2.LightCurtains[0].ReceiverTag = "=CELL+F2-BL2R";
                cfgZone2.LightCurtains[0].Ossd1Net = "LC2_OSSD1";
                cfgZone2.LightCurtains[0].Ossd2Net = "LC2_OSSD2";
                cfgZone2.LightCurtains[0].CableTag = "=CELL+F2-W641";
                cfgZone2.OutputZones[2].Contactor1Tag = "=CELL+C1-KM81";
                cfgZone2.OutputZones[2].Contactor2Tag = "=CELL+C1-KM82";
                cfgZone2.EdmContacts[0].ContactorTag = "=CELL+C1-KM81";
                cfgZone2.EdmContacts[1].ContactorTag = "=CELL+C1-KM82";
                var resZ2 = D.BuildSafetyPages(prjMulti, cfgZone2);
                AssertGeometryClean(prjMulti, cfgZone2);

                var z1ChainNets = new HashSet<string>(resZ1.Pages.SelectMany(p => p.AllPlacements.OfType<InterruptionPoint>())
                    .Where(ip => ip.Name.Contains("_CH1_") || ip.Name.Contains("_CH2_")).Select(ip => ip.Name), StringComparer.OrdinalIgnoreCase);
                var z2ChainNets = new HashSet<string>(resZ2.Pages.SelectMany(p => p.AllPlacements.OfType<InterruptionPoint>())
                    .Where(ip => ip.Name.Contains("_CH1_") || ip.Name.Contains("_CH2_")).Select(ip => ip.Name), StringComparer.OrdinalIgnoreCase);
                bool zonesIsolated = z1ChainNets.Count > 0 && z2ChainNets.Count > 0 && !z1ChainNets.Overlaps(z2ChainNets);

                // Verify non-compact controller box width is elastic (< 300 mm, not stretched 336 mm)
                var ctrlPageZ1 = resZ1.Pages.Single(p => p.Counter == "603");
                var ctrlBoxZ1 = ctrlPageZ1.AllPlacements.OfType<BoxedDevice>().Single(b => b.IsValid);
                double nonCompactRelayW = ctrlBoxZ1.TopRight.X - ctrlBoxZ1.BottomLeft.X;

                // Verify separate K2 contactor defaults to 13/14 (not forced to 23/24) and custom coil pin B1/B2 honored!
                var expPageZ1 = resZ1.Pages.Single(p => p.Counter == "604");
                var k2Contacts = expPageZ1.AllPlacements.OfType<Function>().Where(f => f.IsValid && f.Name == "=CELL+C1-KM62" && f.Symbol == "S").ToArray();
                var k2Coil = expPageZ1.AllPlacements.OfType<Function>().Single(f => f.IsValid && f.Name == "=CELL+C1-KM62" && f.Symbol == "K");
                bool k2UsesOwn1314 = k2Contacts.Length == 1 && k2Contacts[0].Properties.FUNC_CONNECTIONDESIGNATION[1] == "13" &&
                    k2Contacts[0].Properties.FUNC_CONNECTIONDESIGNATION[2] == "14";
                bool k2CustomCoilPins = k2Coil.Properties.FUNC_CONNECTIONDESIGNATION[1] == "B1" &&
                    k2Coil.Properties.FUNC_CONNECTIONDESIGNATION[2] == "B2";

                // 4. Non-compact DrawRelayControllerPage vendor macro insertion!
                WindowMacro.SimulatedMacros[multiMacro] = (pg, origin, v) =>
                {
                    pg.AllPlacements.Add(new BoxedDevice
                    {
                        Page = pg, Name = "NC_MACRO", Symbol = "DC", IsMainFunction = true,
                        SymbolVariant = new SymbolVariant { SymbolName = "DC" },
                        Location = origin, BottomLeft = new PointD(origin.X, origin.Y - 32.0), TopRight = new PointD(origin.X + 96.0, origin.Y)
                    });
                    var pins = new[] { "A1", "A2", "S11", "S12", "S21", "S22" };
                    for (int i = 0; i < pins.Length; i++)
                    {
                        var pf = new Function
                        {
                            Page = pg, Name = "NC_MACRO", Symbol = "DCP", IsMainFunction = false,
                            SymbolVariant = new SymbolVariant { SymbolName = "DCP" },
                            Location = new PointD(origin.X + 8.0 + i * 16.0, origin.Y),
                            Pins = new[] { new PinBase(0, 0, PinBase.Directions.Up, pins[i]) }
                        };
                        pf.Properties.FUNC_CONNECTIONDESIGNATION[1] = pins[i];
                        pg.AllPlacements.Add(pf);
                    }
                };
                var cfgNcMacro = MakeCompactConfig();
                cfgNcMacro.EmergencyStops = new[]
                {
                    cfgNcMacro.EmergencyStops[0], cfgNcMacro.EmergencyStops[1],
                    new D.SafetyEmergencyStopSpec { DeviceTag = "=SYS+F2-SB3", Location = "F2", TerminalsCh1 = new[] { "9", "10" }, TerminalsCh2 = new[] { "11", "12" } },
                    new D.SafetyEmergencyStopSpec { DeviceTag = "=SYS+F3-SB4", Location = "F3", TerminalsCh1 = new[] { "13", "14" }, TerminalsCh2 = new[] { "15", "16" } }
                };
                cfgNcMacro.EdmContacts = new D.SafetyEdmContactSpec[0];
                cfgNcMacro.ResetButtonTag = null;
                cfgNcMacro.ControllerMacroPath = multiMacro;
                var prjNc = new Project();
                var resNc = D.BuildSafetyPages(prjNc, cfgNcMacro);
                AssertGeometryClean(prjNc, cfgNcMacro);
                var ncCtrlPage = resNc.Pages[1];
                var ncBox = ncCtrlPage.AllPlacements.OfType<BoxedDevice>().Single(b => b.IsValid);
                bool nonCompactMacroUsed = Math.Abs((ncBox.TopRight.X - ncBox.BottomLeft.X) - 96.0) < 0.1;

                Console.WriteLine(json.Serialize(new
                {
                    t11Mapped = t11Mapped,
                    longDescWrapped = longDescWrapped,
                    noteWrapped = noteWrapped,
                    estopDescWrapped = estopDescWrapped,
                    rollbackRestoredInputPins = rollbackRestoredInputPins,
                    strictMacroThrows = strictMacroThrows,
                    zonesIsolated = zonesIsolated,
                    nonCompactRelayW = nonCompactRelayW,
                    k2UsesOwn1314 = k2UsesOwn1314,
                    k2CustomCoilPins = k2CustomCoilPins,
                    nonCompactMacroUsed = nonCompactMacroUsed
                }));
            }
            finally
            {
                WindowMacro.SimulatedMacroVariants.Remove(grpMacro);
                WindowMacro.SimulatedMacros.Remove(badMacro);
                WindowMacro.SimulatedMacros.Remove(multiMacro);
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
        else
        {
            throw new ArgumentException("Unknown command: " + cmd);
        }
    }
}
"""


class SafetyBuilderSourceContractTests(unittest.TestCase):
    def test_strict_csharp5_brand_agnostic_and_public_api(self):
        code = SAFETY_CS.read_text(encoding="utf-8")

        # Strict C# 5 checks (no C# 6+ syntax).
        self.assertNotRegex(code, r'\$"', "Interpolated strings are forbidden in C# 5")
        self.assertNotRegex(code, r"\bnameof\s*\(", "nameof() is forbidden in C# 5")
        self.assertNotRegex(code, r"\bout\s+var\b", "out var is forbidden in C# 5")
        self.assertNotRegex(code, r"\?\?=", "??= is forbidden in C# 5")
        self.assertNotRegex(code, r"\?\.", "Null-conditional ?. is forbidden in C# 5")

        # Brand-agnostic checks: zero vendor/customer hardcoding.
        for forbidden in (
            "Siemens", "SIEMENS", "Pilz", "PILZ", "PNOZ", "Sick", "SICK",
            "Omron", "OMRON", "Schneider", "Phoenix", "Inovance", "Mitsubishi",
            "Keyence", "Banner", "Rockwell", "Allen-Bradley", "6ES7",
        ):
            self.assertNotIn(forbidden, code, f"Brand-specific identifier must not be hardcoded: {forbidden}")

        # All required public enums, classes and entrypoints must be present.
        for symbol in (
            "enum SafetyControllerKind",
            "SafetyRelay",
            "SafetyPlcModule",
            "class SafetyEmergencyStopSpec",
            "class SafetyDoorSpec",
            "class SafetyLightCurtainSpec",
            "class SafetyEdmContactSpec",
            "class SafetyOutputZoneSpec",
            "class SafetyPlcChannelSpec",
            "class SafetySystemConfig",
            "class SafetyPagePlan",
            "class SafetySystemResult",
            "PlanSafetyPagination(",
            "BuildSafetyPages(",
            "FinalizeTerminalStrip(",
            "AddCableWithCores(",
            "AddFieldLocationBox(",
        ):
            self.assertIn(symbol, code, f"Missing required SafetyBuilder symbol/hook: {symbol}")


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class SafetyBuilderCompiledTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.workdir = Path(tmp.name)
        stubs_cs = cls.workdir / "Stubs.cs"
        driver_cs = cls.workdir / "Driver.cs"
        cls.exe = cls.workdir / "SafetySmoke.exe"
        stubs_cs.write_text(EPLAN_SAFETY_STUBS, encoding="utf-8")
        driver_cs.write_text(TEST_DRIVER_CS, encoding="utf-8")
        cmd = [
            str(CSC), "/nologo", "/codepage:65001", "/langversion:5", "/warn:4", "/warnaserror+",
            "/reference:System.Web.Extensions.dll", "/target:exe", f"/out:{cls.exe}",
            str(stubs_cs), str(LAYOUT_CS), str(SAFETY_CS), str(driver_cs),
        ]
        result = subprocess.run(cmd, capture_output=True, text=True, errors="replace", timeout=60)
        if result.returncode != 0:
            raise AssertionError(f"Offline C# 5 compilation failed:\n{result.stdout}\n{result.stderr}")

    def run_driver(self, command):
        res = subprocess.run([str(self.exe), command], capture_output=True, text=True, errors="replace", timeout=30)
        self.assertEqual(res.returncode, 0, res.stdout + res.stderr)
        return json.loads(res.stdout)

    def test_compact_single_page_safety_relay(self):
        data = self.run_driver("compact")
        self.assertEqual(data["planCount"], 1)
        self.assertEqual(data["planRole"], "Combined")
        self.assertEqual(data["planPage"], 600)
        self.assertEqual(data["planStations"], 2)
        self.assertEqual(data["planZones"], 2)
        self.assertEqual(data["pageCount"], 1)
        self.assertEqual(data["stripCount"], 1)
        self.assertEqual(data["stripTerminalCount"], 8)
        self.assertEqual(data["stoPairCount"], 2)
        self.assertEqual(data["estopSymbols"], 4)
        self.assertEqual(data["dcpCount"], 8)
        self.assertEqual(data["edmNcCount"], 2)
        self.assertEqual(data["resetCount"], 1)
        self.assertEqual(data["noContactCount"], 5)
        self.assertEqual(data["cableCount"], 2)
        self.assertEqual(data["recordedCoreCount"], 8)
        self.assertEqual(data["fieldBoxCount"], 2)
        # R05 compact layout: left-middle safety relay (NOT full-page-width bar), internal 24V coil, top +24V rail, bottom-right note box
        self.assertLess(data["relayWidth"], 180)
        self.assertLess(data["relayRightX"], 220)
        self.assertTrue(data["hasTopSupplyTee"])
        self.assertGreaterEqual(data["graphicRectCount"], 3)
        self.assertGreaterEqual(data["graphicLineCount"], 2)
        self.assertTrue(data["hasCoilLabel"])
        self.assertTrue(data["hasNoteTitle"])
        self.assertTrue(data["noteHasCat"])
        self.assertTrue(data["noteHasSto"])
        self.assertFalse(data["z1IsStar"])
        self.assertTrue(data["z2IsStar"])

    def test_r05_compact_custom_notes_legacy_opt_out_and_vendor_macro(self):
        data = self.run_driver("r05-extras")
        self.assertTrue(data["customHasTitle"])
        self.assertTrue(data["customHasBothBullets"])
        self.assertTrue(data["defaultTitlePreserved"])
        self.assertTrue(data["estopLabelsRight"])
        self.assertGreaterEqual(data["fieldLeftClearance"], 10.0)
        self.assertEqual(data["legacyWarningCount"], 1)
        self.assertGreater(data["legacyRelayWidth"], 260)
        self.assertTrue(data["macroInserted"])
        self.assertEqual(data["macroHostName"], "=SYS+C1-KSR1")
        self.assertTrue(data["macroA1Aligned"])
        self.assertTrue(data["macroA2Aligned"])
        self.assertTrue(data["macroResetAligned"])
        self.assertTrue(data["macroDoglegsMatchPins"])
        self.assertTrue(data["macroHostLabelsClean"])
        self.assertTrue(data["macroZeroWireInBounds"])
        self.assertTrue(data["macroResetRightVisible"])

    def test_multipage_6_estops_2_doors_light_curtain_edm_and_multizone_sto_broadcast(self):
        data = self.run_driver("multipage")
        pages = data["pages"]
        self.assertEqual(len(pages), 5)
        self.assertEqual(
            [(p["num"], p["role"], p["stations"], p["zones"]) for p in pages],
            [
                (600, "Inputs", 4, 0),
                (601, "Inputs", 4, 0),
                (602, "Inputs", 1, 0),
                (603, "ControllerAndOutputs", 0, 2),
                (604, "OutputExpansion", 0, 2),
            ],
        )
        self.assertEqual(data["stripCount"], 3)
        self.assertEqual(len(set(data["stripNames"])), 3)
        self.assertEqual(data["stoPairCount"], 4)
        self.assertEqual(
            data["stoStarMap"],
            {
                "STO_GRP1_A": True,
                "STO_SPINDLE_A": False,
                "SAFE_PWR_A": True,
                "STO_CONV_A": True,
            },
        )
        self.assertTrue(data["allChainPaired"])
        self.assertEqual(data["chainNetCount"], 6)
        self.assertTrue(data["ossd1Paired"])
        self.assertTrue(data["ossd2Paired"])
        self.assertEqual(data["guardLockSolenoids"], 1)
        self.assertEqual(data["peTerminals"], 2)
        self.assertEqual(data["contactorCoils"], 2)
        self.assertEqual(data["dashedBeams"], 1)
        self.assertEqual(data["cableCount"], 9)
        self.assertGreaterEqual(data["recordedCores"], 36)

    def test_safety_plc_module_fdi_fdo_and_test_pulses(self):
        data = self.run_driver("fplc")
        pages = data["pages"]
        self.assertEqual(
            [(p["num"], p["role"], p["stations"], p["zones"]) for p in pages],
            [
                (600, "ControllerAndOutputs", 3, 1),
                (601, "OutputExpansion", 0, 1),
            ],
        )
        self.assertEqual(data["plccCount"], 1)
        self.assertEqual(data["fdiPinCount"], 6)
        self.assertEqual(data["fdoPinCount"], 4)
        # 2 power pins (L+, M) + 2 deduplicated test-pulse pins (VS0, VS1).
        self.assertEqual(data["pwrOrTpPinCount"], 4)
        self.assertEqual(data["fdoSto1Count"], 1)
        self.assertTrue(data["fdoSto1IsStar"])
        self.assertEqual(data["expSafeACount"], 1)
        self.assertTrue(data["expSafeAIsStar"])
        self.assertEqual(data["expansionCoils"], 2)
        self.assertEqual(data["stoPairCount"], 3)
        self.assertEqual(data["hybridRoles"], ["Inputs", "ControllerAndOutputs", "OutputExpansion"])

    def test_anti_cheating_validation_rejections(self):
        checks = self.run_driver("anticheat")
        self.assertGreaterEqual(len(checks), 25)
        failed = [name for name, passed in checks.items() if not passed]
        self.assertEqual(failed, [], f"Anti-cheating checks failed to reject invalid inputs: {failed}")

    def test_pagination_boundaries_mixed_page_serpentine_edm_and_multipage_fplc(self):
        data = self.run_driver("boundaries")
        self.assertEqual(data["threeStopPages"], 1)
        self.assertEqual(data["threeStopRole"], "Combined")
        self.assertEqual(data["threeStopTerminals"], 12)
        self.assertEqual(data["fourStopRoles"], ["Inputs", "ControllerAndOutputs"])
        self.assertEqual(data["mixedRoles"], ["Inputs", "ControllerAndOutputs"])
        self.assertEqual(data["mixedInputStations"], 3)
        self.assertEqual(data["mixedEdmCount"], 6)
        self.assertEqual(data["plc6Roles"], ["ControllerAndOutputs", "ControllerAndOutputs"])
        self.assertEqual(data["plc6MainPlccCount"], 1)
        self.assertEqual(data["plc6TotalPlccCount"], 2)

    def test_v270_universal_safety_generality(self):
        data = self.run_driver("v270-generality")
        self.assertTrue(data["t11Mapped"])
        self.assertTrue(data["longDescWrapped"])
        self.assertTrue(data["noteWrapped"])
        self.assertTrue(data["estopDescWrapped"])
        self.assertTrue(data["rollbackRestoredInputPins"])
        self.assertTrue(data["strictMacroThrows"])
        self.assertTrue(data["zonesIsolated"])
        self.assertLess(data["nonCompactRelayW"], 300.0)
        self.assertTrue(data["k2UsesOwn1314"])
        self.assertTrue(data["k2CustomCoilPins"])
        self.assertTrue(data["nonCompactMacroUsed"])


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and .NET Framework C# 5 compiler")
class ApiKitSafetyBuildTests(unittest.TestCase):
    def test_compile_full_kit_against_installed_eplan_2025_and_2027(self):
        hints = preflight_env.registry_paths()
        roots = preflight_env.installation_roots(hints)
        for year in ("2025", "2027"):
            with self.subTest(year=year):
                candidates = preflight_env.find_platforms(year, hints, roots)
                if not candidates:
                    self.skipTest(f"No local EPLAN {year} platform assemblies")
                version, platform_bin = candidates[0]
                with tempfile.TemporaryDirectory() as tmp:
                    out = Path(tmp)
                    result = subprocess.run(
                        [
                            POWERSHELL, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                            "-File", str(KIT / "build.ps1"), "-PlatformBin", str(platform_bin), "-OutputDir", str(out),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=120,
                    )
                    log = result.stdout + result.stderr
                    self.assertEqual(result.returncode, 0, f"{version}: {log}")
                    self.assertNotRegex(log, r"\bCS\d{4,}\s*:", f"{version}: {log}")
                    self.assertGreater((out / "EplanApiRuntime.dll").stat().st_size, 0)

                    # Strict C# 5 consumer binding every newly added SafetyBuilder public type and method.
                    contract = out / "SafetyContract.cs"
                    contract.write_text(
                        "using Eplan.EplApi.DataModel;\n"
                        "using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
                        "public static class SafetyContract {\n"
                        "    public static D.SafetyPagePlan[] Plan(D.SafetySystemConfig c) { return D.PlanSafetyPagination(c); }\n"
                        "    public static D.SafetySystemResult Build(Project p, D.SafetySystemConfig c) {\n"
                        "        c.ControllerMacroPath = null;\n"
                        "        c.ControllerMacroVariant = 0;\n"
                        "        c.NoteTitle = \"Safety Notes\";\n"
                        "        c.NoteLines = new[] { \"Rule 1\" };\n"
                        "        c.UseR05CompactLayout = true;\n"
                        "        return D.BuildSafetyPages(p, c);\n"
                        "    }\n"
                        "    public static D.SafetyControllerKind Kind() { return D.SafetyControllerKind.SafetyPlcModule; }\n"
                        "    public static object Types() {\n"
                        "        return new object[] {\n"
                        "            new D.SafetyEmergencyStopSpec(), new D.SafetyDoorSpec(), new D.SafetyLightCurtainSpec(),\n"
                        "            new D.SafetyEdmContactSpec(), new D.SafetyOutputZoneSpec(), new D.SafetyPlcChannelSpec(),\n"
                        "            new D.SafetySystemConfig(), new D.SafetyPagePlan(), new D.SafetySystemResult()\n"
                        "        };\n"
                        "    }\n"
                        "}\n",
                        encoding="utf-8",
                    )
                    refs = [out / "EplanApiRuntime.dll"]
                    refs.extend(platform_bin / f"Eplan.EplApi.{name}.dll" for name in ("Baseu", "DataModelu"))
                    check = subprocess.run(
                        [
                            str(CSC), "/nologo", "/target:library", "/langversion:5", "/warn:4", "/warnaserror+",
                            "/codepage:65001", f"/out:{out / 'SafetyContract.dll'}",
                            *(f"/reference:{r}" for r in refs), str(contract),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=60,
                    )
                    self.assertEqual(check.returncode, 0, check.stdout + check.stderr)


if __name__ == "__main__":
    unittest.main()
