"""Verify brand-agnostic Ethernet switch topology planning and project finishing DSL."""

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
SOURCE = KIT / "EplanSchematicDsl.NetworkAndFinish.cs"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")


STUBS_AND_HARNESS = r"""
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.Base.Enums;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using G = Eplan.EplApi.DataModel.Graphics;
using D = EplanEngineering.Runtime.EplanSchematicDsl;
using K = EplanEngineering.Runtime.EplanApiToolkit;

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
        public MultiLangString() { }
        public MultiLangString(string raw) { map[ISOCode.Language.L___] = raw; }
        public void AddString(ISOCode.Language lang, string text) { map[lang] = text; }
        public string GetAsString() { return ToString(); }
        public string GetStringToDisplay(ISOCode.Language lang)
        {
            string val;
            return map.TryGetValue(lang, out val) ? val : map.Values.FirstOrDefault() ?? "";
        }
        public override string ToString() { return map.Values.FirstOrDefault() ?? ""; }
    }

    public static class PathMap
    {
        public static string SubstitutePath(string raw) { return raw; }
    }
}

namespace Eplan.EplApi.Base.Enums
{
    public enum FunctionCategory { Undefined, Terminal, PLCTerminal, Blackbox }
    public enum PinPotentialType { Neutral, L, N, PE, Plus, M, Minus, SH, PEN, Invalid }
}

namespace Eplan.EplApi.DataModel
{
    public static class DocumentTypeManager
    {
        public enum DocumentType { Undefined, Circuit, Overview, PanelLayout, Topology, Graphics }
    }

    public class EmptyPropertyException : Exception { }
    public class PropertyNotFoundException : Exception { }
    public class CannotAddArticleException : Exception
    {
        public CannotAddArticleException(string msg = "cannot add") : base(msg) { }
    }

    public struct AnyPropertyId
    {
        public int AsInt { get; set; }
        public int Index { get; set; }
    }

    public static class Properties
    {
        public static class Function
        {
            public static AnyPropertyId FUNC_TEXT = new AnyPropertyId { AsInt = 20011 };
            public static AnyPropertyId FUNC_ARTICLE_PARTNR = new AnyPropertyId { AsInt = 20100 };
            public static AnyPropertyId FUNC_PINORTERMINALNUMBER = new AnyPropertyId { AsInt = 20022 };
        }
    }

    public class PropertyValue
    {
        public object Value;
        public bool IsEmpty { get { return Value == null || (Value is string && ((string)Value).Length == 0); } }
        public override string ToString() { return Value == null ? "" : Convert.ToString(Value, CultureInfo.InvariantCulture); }
        public static implicit operator PropertyValue(string value) { return new PropertyValue { Value = value }; }
        public static implicit operator PropertyValue(MultiLangString value) { return new PropertyValue { Value = value }; }
        public static implicit operator PropertyValue(int value) { return new PropertyValue { Value = value }; }
        public static implicit operator string(PropertyValue pv) { return pv == null ? "" : pv.ToString(); }
    }

    public class IndexedPropertyBag
    {
        public readonly Dictionary<int, PropertyValue> Values = new Dictionary<int, PropertyValue>();
        public PropertyValue this[int index]
        {
            get
            {
                PropertyValue val;
                return Values.TryGetValue(index, out val) ? val : new PropertyValue();
            }
            set { Values[index] = value; }
        }
    }

    public class FunctionProperties
    {
        public PropertyValue FUNC_TEXT = new PropertyValue();
        public PropertyValue FUNC_PLC_BUS_ADDRESS = new PropertyValue();
        public PropertyValue FUNC_PINORTERMINALNUMBER = new PropertyValue();
        public PropertyValue FUNC_CABLETYPE = new PropertyValue();
        public PropertyValue FUNC_CABLEWIRECOUNT = new PropertyValue();
        public PropertyValue FUNC_CABLELENGTH = new PropertyValue();
        public PropertyValue CONNECTION_DESIGNATION = new PropertyValue();
        public PropertyValue CONNECTION_WIRENUMBER = new PropertyValue();
        public PropertyValue CDP_CON_WIRENUMBER = new PropertyValue();
        public readonly IndexedPropertyBag FUNC_CONNECTIONDESIGNATION = new IndexedPropertyBag();
        public readonly IndexedPropertyBag FUNC_ARTICLE_PARTNR = new IndexedPropertyBag();
        public readonly IndexedPropertyBag FUNC_ARTICLE_VARIANT = new IndexedPropertyBag();
        public readonly IndexedPropertyBag FUNC_ARTICLE_COUNT = new IndexedPropertyBag();
    }

    public class ArticleProperties
    {
        public PropertyValue ARTICLE_MACRO = new PropertyValue();
        public PropertyValue ARTICLE_GROUPSYMBOLMACRO = new PropertyValue();
        public PropertyValue ARTICLE_TYPENR = new PropertyValue();
    }

    public class ArticleReference
    {
        public string PartNr { get; set; }
        public string VariantNr { get; set; }
        public int Count { get; set; }
    }

    public class PinBase
    {
        public enum Directions { Undefined, Up, Right, Down, Left }
        public string Name { get; set; }
        public PointD Location { get; set; }
        public Directions Direction { get; set; }
        public PinPotentialType PinPotential { get; set; }
    }

    public class Placement
    {
        private static int nextId = 1;
        public readonly int ObjectIdentifier = nextId++;
        public bool IsValid = true;
        public bool IsPlaced = true;
        public Page Page { get; set; }
        public PointD Location { get; set; }
        public PointD[] Bounds;
        public virtual PointD[] GetBoundingBox() { return Bounds; }
        public virtual void Remove() { IsValid = false; IsPlaced = false; }
    }

    public class Group : Placement
    {
        public Placement[] SubPlacements = new Placement[0];
        public void DeepUnGroup() { }
    }

    public class MacroBox : Placement
    {
    }

    public class SymbolReference : Placement
    {
        public string Name { get; set; }
        public string VisibleName { get; set; }
        public SymbolVariant SymbolVariant { get; set; }
        public bool UseLocalPropertyPlacements { get; set; }
        public readonly List<G.PropertyPlacement> PropertyPlacementsList = new List<G.PropertyPlacement>();
        public G.PropertyPlacement[] PropertyPlacements { get { return PropertyPlacementsList.Where(p => p.IsValid).ToArray(); } }
        public void SwitchLocalPropertyPlacements(bool local) { UseLocalPropertyPlacements = local; }

        public static SymbolReference Create(SymbolVariant variant, Page page)
        {
            Function f;
            if (variant.SymbolName == "NWB1CPPO")
                f = new BusTerminal();
            else
                f = new Function();
            f.Page = page;
            f.SymbolVariant = variant;
            f.Pins = variant.ConnectionPoints.Select(cp => new PinBase
            {
                Name = cp.Name,
                Location = cp.Location,
                Direction = cp.Direction,
                PinPotential = cp.PinPotential
            }).ToArray();
            page.AddPlacement(f);
            return f;
        }
    }

    public class Function : SymbolReference
    {
        public bool IsMainFunction { get; set; }
        public DocumentTypeManager.DocumentType ManualPlacementType { get; set; }
        public PinBase[] Pins = new PinBase[0];
        public FunctionDefinition FunctionDefinition { get; set; }
        public readonly FunctionProperties Properties = new FunctionProperties();
        public readonly List<ArticleReference> ArticleReferenceList = new List<ArticleReference>();
        public ArticleReference[] ArticleReferences { get { return ArticleReferenceList.ToArray(); } }
        public bool ThrowCannotAddArticle;
        public G.GraphicalPlacement BorderGraphics;

        public virtual void AddArticleReference(string partNr, string variant, int count)
        {
            if (ThrowCannotAddArticle) throw new CannotAddArticleException("Simulated uncommitted article failure");
            ArticleReferenceList.Add(new ArticleReference { PartNr = partNr, VariantNr = variant, Count = count });
        }

        public void RemoveArticleReference(ArticleReference reference)
        {
            ArticleReferenceList.Remove(reference);
        }

        public virtual Placement GetGraphics() { return BorderGraphics; }
    }

    public class ConnectionProperties
    {
        public PropertyValue CONNECTION_WIRENUMBER { get; set; }
        public ConnectionProperties() { CONNECTION_WIRENUMBER = new PropertyValue(); }
    }

    public class Connection
    {
        public bool IsValid = true;
        public string KindOfWire = "IndividualConnection";
        public Cable CableDefinitionLine;
        public readonly ConnectionProperties Properties = new ConnectionProperties();
        public readonly List<ConnectionDefinitionPoint> DefPoints = new List<ConnectionDefinitionPoint>();
        public ConnectionDefinitionPoint[] ConnectionDefPoints { get { return DefPoints.ToArray(); } }
    }

    public class PagePropertyList { }

    public class Page
    {
        public bool IsValid = true;
        public Project Project { get; set; }
        public string Name { get; set; }
        public DocumentTypeManager.DocumentType PageType = DocumentTypeManager.DocumentType.Circuit;
        public double GridSize = 4.0;
        public PointD Size = new PointD(420.0, 297.0);
        public readonly List<Placement> AllPlacementsList = new List<Placement>();
        public readonly List<G.Text> ZoneLabels = new List<G.Text>();
        public readonly List<string> Events = new List<string>();
        public Function[] Functions { get { return AllPlacementsList.OfType<Function>().Where(f => f.IsValid).ToArray(); } }
        public Placement[] AllPlacements { get { return AllPlacementsList.Where(p => p.IsValid).ToArray(); } }
        public Placement[] AllFirstLevelPlacements { get { return AllPlacementsList.Where(p => p.IsValid).ToArray(); } }

        public void Create(Project project, DocumentTypeManager.DocumentType type, PagePropertyList props)
        {
            Project = project;
            PageType = type;
            if (project != null) project.PagesList.Add(this);
        }

        public void Remove()
        {
            IsValid = false;
            if (Project != null) Project.PagesList.Remove(this);
        }

        public void AddPlacement(Placement p)
        {
            p.Page = this;
            AllPlacementsList.Add(p);
        }
    }

    public class Project
    {
        public bool IsValid = true;
        public bool IsReadOnly = false;
        public string Name = "TestProject";
        public string ProjectLinkFilePath { get; set; }
        public readonly List<Page> PagesList = new List<Page>();
        public readonly List<Connection> ConnectionsList = new List<Connection>();
        public readonly List<Article> ArticlesList = new List<Article>();
        public readonly List<string> CallLog = new List<string>();
        public Action<Project, bool> OnGenerateConnections;
        public Page[] Pages { get { return PagesList.ToArray(); } }
    }

    public class DMObjectsFinder
    {
        private readonly Project project;
        public DMObjectsFinder(Project project) { this.project = project; }
        public Connection[] GetConnections(object filter) { return project.ConnectionsList.ToArray(); }
        public Function[] GetFunctions(object filter)
        {
            return project.PagesList.SelectMany(p => p.Functions).ToArray();
        }
    }
}

namespace Eplan.EplApi.DataModel.EObjects
{
    public class BoxedDevice : Function { }
    public class PLC : Function { }
    public class BusTerminal : Function { }
    public class Terminal : Function
    {
        public bool IsMainTerminal = true;
    }
    public class TerminalStrip : Function { }
    public class Cable : Function
    {
        public PointD StartPoint;
        public PointD EndPoint;
    }
    public class LocationBox : Function { }
    public class ConnectionDefinitionPoint : Function { }
    public class InterruptionPoint : SymbolReference
    {
        public bool IsStarSource;
        public PinBase.Directions ArrowDirection;
    }
}

namespace Eplan.EplApi.DataModel.MasterData
{
    public class SymbolVariant
    {
        public string LibraryName;
        public string SymbolName;
        public int VariantNr;
        public PinBase[] ConnectionPoints = new PinBase[0];
    }

    public class FunctionDefinition
    {
        public FunctionCategory FunctionCategory { get; private set; }
        public short Group { get; private set; }
        public short Id { get; private set; }

        public FunctionDefinition(Project project, FunctionCategory category, short group, short id)
        {
            FunctionCategory = category;
            Group = group;
            Id = id;
        }
    }

    public class Article
    {
        public bool IsValid = true;
        public string PartNr { get; set; }
        public string VariantNr { get; set; }
        public readonly ArticleProperties Properties = new ArticleProperties();
    }

    public class WindowMacro : IDisposable
    {
        public static class Enums
        {
            public enum RepresentationType { MultiLine = 1, SingleLine = 2, Overview = 4, ArticlePlacement = 6 }
            public enum NumerationMode { None = 0 }
        }
        public static readonly Dictionary<string, Action<Page, PointD, int>> SimulatedMacros =
            new Dictionary<string, Action<Page, PointD, int>>(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<string, Func<Enums.RepresentationType, int, Action<Page, PointD, int>>> SimulatedMacroMatrix =
            new Dictionary<string, Func<Enums.RepresentationType, int, Action<Page, PointD, int>>>(StringComparer.OrdinalIgnoreCase);

        public Enums.RepresentationType RepresentationType { get; private set; }
        public void Open(string path, Project project, Enums.RepresentationType type, int variant, bool flag)
        {
            Func<Enums.RepresentationType, int, Action<Page, PointD, int>> resolver;
            if (SimulatedMacroMatrix.TryGetValue(path, out resolver) && resolver(type, variant) != null)
            {
                RepresentationType = type;
                return;
            }
            if (SimulatedMacros.ContainsKey(path) && type == Enums.RepresentationType.MultiLine && variant == 0)
            {
                RepresentationType = type;
                return;
            }
            throw new BaseException("No native macro in stub");
        }
        public void Dispose() { }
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

    public class GraphicalPlacement : Placement
    {
        public Pen Pen;
    }

    public class Line : GraphicalPlacement
    {
        public PointD StartPoint, EndPoint;
        public void Create(Page page, PointD start, PointD end)
        {
            StartPoint = start; EndPoint = end;
            page.AddPlacement(this);
        }
    }

    public class Rectangle : GraphicalPlacement
    {
        public PointD BottomLeft, TopRight;
        public void Create(Page page)
        {
            page.AddPlacement(this);
        }
        public void SetArea(PointD bottomLeft, PointD topRight)
        {
            BottomLeft = bottomLeft;
            TopRight = topRight;
            Bounds = new[] { bottomLeft, topRight };
        }
    }

    public class Arc : GraphicalPlacement
    {
        public PointD Center;
        public double Radius;
        public void Create(Page page)
        {
            page.AddPlacement(this);
        }
        public void SetCircle(PointD center, double radius)
        {
            Center = center;
            Radius = radius;
        }
    }

    public class TextBase : GraphicalPlacement
    {
        public enum JustificationType { TopLeft, TopCenter, TopRight, MiddleLeft, MiddleCenter, MiddleRight, BottomLeft, BottomCenter, BottomRight }
        public MultiLangString Contents { get; set; }
        public double Height { get; set; }
        public JustificationType Justification { get; set; }
    }

    public class Text : TextBase { }

    public class PropertyPlacement : TextBase
    {
        public AnyPropertyId DisplayedProperty { get; set; }
        public bool IsDocked { get; set; }
        public bool IsVisible { get; set; }
        public override void Remove() { IsValid = false; IsVisible = false; }
    }
}

namespace Eplan.EplApi.HEServices
{
    public class Generate
    {
        public void Connections(Project project, bool all)
        {
            project.CallLog.Add("Generate.Connections:" + all);
            if (project.OnGenerateConnections != null)
                project.OnGenerateConnections(project, all);
        }
    }

    public class Insert
    {
        public enum MoveKind { Absolute }
        public void WindowMacro(string path, WindowMacro.Enums.RepresentationType type, int variant,
            Page page, PointD origin, MoveKind move, WindowMacro.Enums.NumerationMode numeration)
        {
            Func<WindowMacro.Enums.RepresentationType, int, Action<Page, PointD, int>> resolver;
            if (Eplan.EplApi.DataModel.MasterData.WindowMacro.SimulatedMacroMatrix.TryGetValue(path, out resolver))
            {
                var matrixEmitter = resolver(type, variant);
                if (matrixEmitter != null)
                {
                    matrixEmitter(page, origin, variant);
                    return;
                }
            }
            Action<Page, PointD, int> emitter;
            if (Eplan.EplApi.DataModel.MasterData.WindowMacro.SimulatedMacros.TryGetValue(path, out emitter))
            {
                emitter(page, origin, variant);
                return;
            }
            throw new BaseException("No native macro insert in stub");
        }
    }
}

namespace EplanEngineering.Runtime
{
    public static class EplanProjectCli
    {
        public static double[] VerifiedDrawingBounds(Page page)
        {
            return new[] { 8.0, 32.0, page.Size.X - 8.0, page.Size.Y - 8.0 };
        }
        public static Article[] SafeProjectArticles(Project project)
        {
            return project == null ? new Article[0] : project.ArticlesList.ToArray();
        }
    }

    public static class EplanApiToolkit
    {
        public sealed class CableCoreMap
        {
            public readonly Dictionary<string, string> Entries = new Dictionary<string, string>(StringComparer.Ordinal);
            public int ReapplyCount;

            public void Add(ConnectionDefinitionPoint point, string core)
            {
                if (String.IsNullOrWhiteSpace(core)) throw new ArgumentException("core");
                Entries[point.ObjectIdentifier.ToString()] = core;
                point.Properties.CONNECTION_WIRENUMBER = core;
            }

            public int Reapply(Project project)
            {
                ReapplyCount++;
                if (project != null) project.CallLog.Add("CableCoreMap.Reapply:" + Entries.Count);
                return Entries.Count;
            }
        }

        public static G.PropertyPlacement AppendProperty(SymbolReference symbol, AnyPropertyId property,
            PointD offset, double height, G.TextBase.JustificationType justification)
        {
            var p = new G.PropertyPlacement
            {
                DisplayedProperty = property,
                Location = offset,
                Height = height,
                Justification = justification,
                IsVisible = true,
                IsDocked = false
            };
            symbol.PropertyPlacementsList.Add(p);
            return p;
        }

        public static IList<G.Line> DashedRectC(Page page, PointD first, PointD opposite, short colorId, double width)
        {
            var line = new G.Line { Pen = new G.Pen(colorId, 1, 1.0, width, 0) };
            line.Create(page, first, opposite);
            return new List<G.Line> { line };
        }

        public static int ApplyLocationPrefixToVisibleNames(IEnumerable<Page> pages)
        {
            var arr = pages.ToArray();
            if (arr.Length > 0 && arr[0].Project != null)
                arr[0].Project.CallLog.Add("ApplyLocationPrefixToVisibleNames:" + arr.Length);
            return arr.Length;
        }

        public static int NormalizeWireLabelsAndColors(Project project, CableCoreMap cableCores, Page scope,
            Func<Connection, string> colorForIndividualWire, Func<Cable, bool> isNetworkCable)
        {
            project.CallLog.Add("NormalizeWireLabelsAndColors:" + (cableCores == null ? "null" : cableCores.Entries.Count.ToString(CultureInfo.InvariantCulture)));
            if (cableCores != null) cableCores.Reapply(project);
            return 1;
        }
    }

    public static partial class EplanSchematicDsl
    {
        public enum TerminalKind { FeedThrough, ProtectiveEarth, Neutral }
        static partial void DriveRegisterCableCrossingHook(Page page, Cable cable, PointD at,
            string coreId, EplanApiToolkit.CableCoreMap coreMap, ref bool handled);
        static partial void DriveFinalizeTerminalStripHook(Page page, string stripTag, IEnumerable<Terminal> terminals,
            string feedPart, string neutralPart, string earthPart, string stripDescription,
            ref TerminalStrip createdStrip, ref bool handled);
        static partial void PlcRegisterCableCrossingHook(Page page, Cable cable, PointD at,
            string coreId, EplanApiToolkit.CableCoreMap coreMap, ref bool handled);
        static partial void OperatorDoorRegisterCableCrossingHook(Page page, Cable cable, PointD at,
            string coreId, EplanApiToolkit.CableCoreMap coreMap, ref bool handled);
        static partial void PlcFinalizeTerminalStripHook(Page page, string stripTag, IEnumerable<Terminal> terminals,
            string feedPart, string neutralPart, string earthPart, string stripDescription,
            ref TerminalStrip createdStrip, ref bool handled);
        static partial void PlcAddFieldLocationBoxHook(Page page, string plant, string location,
            PointD bottomLeft, PointD topRight, string caption, ref bool handled);

        public sealed class CircuitBlockResult
        {
            public readonly List<Function> Functions = new List<Function>();
            public readonly List<Terminal> Terminals = new List<Terminal>();
            public readonly List<Cable> Cables = new List<Cable>();
            public readonly List<InterruptionPoint> Interruptions = new List<InterruptionPoint>();
            public readonly Dictionary<string, PointD> Ports = new Dictionary<string, PointD>(StringComparer.Ordinal);
        }

        internal static MultiLangString Localized(string value)
        {
            var text = new MultiLangString();
            text.AddString(ISOCode.Language.L_en_US, value);
            text.AddString(ISOCode.Language.L_zh_CN, value);
            return text;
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

        private static AnyPropertyId Property(int id)
        {
            return new AnyPropertyId { AsInt = id };
        }

        private static SymbolVariant Variant(Page page, string library, string symbol, int variant)
        {
            var dirs = new[] { PinBase.Directions.Up, PinBase.Directions.Left, PinBase.Directions.Down, PinBase.Directions.Right };
            if (variant < 0 || variant >= dirs.Length) throw new KeyNotFoundException("variant");
            return new SymbolVariant
            {
                LibraryName = library,
                SymbolName = symbol,
                VariantNr = variant,
                ConnectionPoints = new[] { new PinBase { Location = new PointD(0, 0), Direction = dirs[variant], Name = "" } }
            };
        }

        public static G.PropertyPlacement ShowArticlePartNr(SymbolReference symbol, PointD offset, double height = 1.6,
            G.TextBase.JustificationType justification = G.TextBase.JustificationType.TopLeft)
        {
            AnyPropertyId prop = Properties.Function.FUNC_ARTICLE_PARTNR;
            prop.Index = 1;
            return EplanApiToolkit.AppendProperty(symbol, prop, offset, height, justification);
        }

        public static SymbolReference AddCorner(Page page, PointD origin, bool opensRight, bool opensUp)
        {
            var corner = new SymbolReference { Location = origin, SymbolVariant = new SymbolVariant { SymbolName = "CO" } };
            page.AddPlacement(corner);
            return corner;
        }

        public static ConnectionDefinitionPoint AddWireNumber(Page page, string designation, PointD origin,
            string color = null, bool visible = true, int variant = 0)
        {
            var point = new ConnectionDefinitionPoint
            {
                Location = origin,
                SymbolVariant = new SymbolVariant { SymbolName = "CDPNG", VariantNr = variant }
            };
            point.Properties.CONNECTION_DESIGNATION = designation;
            if (!String.IsNullOrWhiteSpace(color)) point.Properties.CONNECTION_WIRENUMBER = color;
            if (visible)
                EplanApiToolkit.AppendProperty(point, Property(31011), new PointD(-1, 0), 1.45, G.TextBase.JustificationType.MiddleRight);
            page.AddPlacement(point);
            return point;
        }

        public static InterruptionPoint AddInterruptionUp(Page page, string name, PointD origin, bool isStarSource = false)
        {
            var ip = new InterruptionPoint { Name = name, Location = origin, IsStarSource = isStarSource, ArrowDirection = PinBase.Directions.Up };
            page.AddPlacement(ip);
            return ip;
        }

        public static InterruptionPoint AddInterruptionDown(Page page, string name, PointD origin, bool isStarSource = false)
        {
            var ip = new InterruptionPoint { Name = name, Location = origin, IsStarSource = isStarSource, ArrowDirection = PinBase.Directions.Down };
            page.AddPlacement(ip);
            return ip;
        }

        public static InterruptionPoint AddInterruptionLeft(Page page, string name, PointD origin, bool isStarSource = false)
        {
            var ip = new InterruptionPoint { Name = name, Location = origin, IsStarSource = isStarSource, ArrowDirection = PinBase.Directions.Left };
            page.AddPlacement(ip);
            return ip;
        }

        public static InterruptionPoint AddInterruptionRight(Page page, string name, PointD origin, bool isStarSource = false)
        {
            var ip = new InterruptionPoint { Name = name, Location = origin, IsStarSource = isStarSource, ArrowDirection = PinBase.Directions.Right };
            page.AddPlacement(ip);
            return ip;
        }

        public static BoxedDevice AddDeviceBox(Page page, string fullTag, PointD bottomLeft, PointD topRight,
            string description = null, string partNumber = null, string articleVariant = "1")
        {
            var box = new BoxedDevice
            {
                Name = fullTag,
                IsMainFunction = true,
                Location = bottomLeft,
                Bounds = new[] { bottomLeft, topRight },
                SymbolVariant = new SymbolVariant { SymbolName = "DC" }
            };
            if (description != null) box.Properties.FUNC_TEXT = Localized(description);
            if (!String.IsNullOrWhiteSpace(partNumber)) box.AddArticleReference(partNumber, articleVariant, 1);
            page.AddPlacement(box);
            return box;
        }

        public static Cable AddCableDefinition(Page page, string fullTag, PointD start, PointD end, bool main,
            string type = null, string length = null, int wireCount = 0, string description = null,
            string partNumber = null, string articleVariant = "1")
        {
            if (main && (String.IsNullOrWhiteSpace(type) || wireCount < 1))
                throw new ArgumentException("Main cable needs type and wireCount.");
            var cable = new Cable
            {
                Name = fullTag,
                VisibleName = fullTag.IndexOf('+') >= 0 ? fullTag.Substring(fullTag.IndexOf('+')) : fullTag,
                IsMainFunction = main,
                StartPoint = start,
                EndPoint = end,
                Location = new PointD((start.X + end.X) / 2.0, (start.Y + end.Y) / 2.0),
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
            page.AddPlacement(cable);
            return cable;
        }

        public static TerminalStrip AddTerminalStrip(Page page, string fullTag, PointD origin, string description = null)
        {
            var strip = new TerminalStrip
            {
                Name = fullTag,
                VisibleName = fullTag,
                Location = origin,
                SymbolVariant = new SymbolVariant { SymbolName = "TDEF" }
            };
            EplanApiToolkit.AppendProperty(strip, Property(20010), new PointD(0, 0), 2.0, G.TextBase.JustificationType.TopLeft);
            EplanApiToolkit.AppendProperty(strip, Property(20006), new PointD(0, -3), 2.0, G.TextBase.JustificationType.TopLeft);
            page.AddPlacement(strip);
            return strip;
        }

        public static LocationBox AddLocationBox(Page page, string plant, string location, PointD bottomLeft, PointD topRight,
            string label = null)
        {
            RequireArea(bottomLeft, topRight);
            var box = new LocationBox
            {
                Name = "=" + plant + "+" + location,
                VisibleName = "=" + plant + "+" + location,
                Location = new PointD(bottomLeft.X, topRight.Y),
                Bounds = new[] { bottomLeft, topRight },
                BorderGraphics = new G.GraphicalPlacement { Pen = new G.Pen(7, 0, 1.0, 0.25, 0) },
                SymbolVariant = new SymbolVariant { SymbolName = "SC" }
            };
            EplanApiToolkit.AppendProperty(box, Property(20010), new PointD(3, -2), 2.1, G.TextBase.JustificationType.TopLeft);
            EplanApiToolkit.AppendProperty(box, Property(20006), new PointD(3, -5), 2.1, G.TextBase.JustificationType.TopLeft);
            page.AddPlacement(box);
            if (!String.IsNullOrWhiteSpace(label))
                AddZoneLabel(page, label, new PointD(bottomLeft.X + 3, topRight.Y - 6), 1.8);
            return box;
        }

        public static G.Text AddZoneLabel(Page page, string text, PointD anchor, double height = 1.6)
        {
            var label = new G.Text
            {
                Contents = Localized(text),
                Location = anchor,
                Height = height,
                Justification = G.TextBase.JustificationType.TopLeft
            };
            page.ZoneLabels.Add(label);
            page.AddPlacement(label);
            return label;
        }
    }
}

public static class NetworkFinishSmoke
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

    static bool RectsOverlap(D.SwitchRectBounds a, D.SwitchRectBounds b)
    {
        const double eps = 0.001;
        return a.Left < b.Right - eps && a.Right > b.Left + eps &&
               a.Bottom < b.Top - eps && a.Top > b.Bottom + eps;
    }

    static bool SegmentsTouch(PointD a, PointD b, PointD c, PointD d)
    {
        const double eps = 0.001;
        return Math.Max(Math.Min(a.X, b.X), Math.Min(c.X, d.X)) <= Math.Min(Math.Max(a.X, b.X), Math.Max(c.X, d.X)) + eps &&
               Math.Max(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)) <= Math.Min(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)) + eps;
    }

    static bool RoutesTouch(PointD[] first, PointD[] second)
    {
        for (int i = 1; i < first.Length; i++)
            for (int j = 1; j < second.Length; j++)
                if (SegmentsTouch(first[i - 1], first[i], second[j - 1], second[j]))
                    return true;
        return false;
    }

    static void VerifyLayoutZeroOverlap(D.PlannedSwitchLayout layout, double left, double bottom, double right, double top)
    {
        const double eps = 0.001;
        var body = layout.PlannedBodyBounds;
        Check(body.Left >= left - eps && body.Right <= right + eps &&
              body.Bottom >= bottom - eps && body.Top <= top + eps, "switch body inside working area");

        for (int i = 0; i < layout.StationLinks.Count; i++)
        {
            var link = layout.StationLinks[i];
            var box = link.StationBox;
            Check(box.Left >= left - eps && box.Right <= right + eps &&
                  box.Bottom >= bottom - eps && box.Top <= top + eps, "station box inside area: " + link.SwitchPort);
            Check(!RectsOverlap(box, body), "station overlaps body: " + link.SwitchPort);
            Check(link.RouteVertices != null && link.RouteVertices.Length >= 2, "route vertices present");
            for (int j = i + 1; j < layout.StationLinks.Count; j++)
            {
                var other = layout.StationLinks[j];
                Check(!RectsOverlap(box, other.StationBox), "station box overlap: " + link.SwitchPort + " vs " + other.SwitchPort);
                if (link.SwitchPortDirection == other.SwitchPortDirection)
                    Check(!RoutesTouch(link.RouteVertices, other.RouteVertices), "route overlap: " + link.SwitchPort + " vs " + other.SwitchPort);
            }
            // Verify CABDL crossing does not touch any other link's route.
            for (int j = 0; j < layout.StationLinks.Count; j++)
            {
                if (j == i) continue;
                var other = layout.StationLinks[j];
                for (int s = 1; s < other.RouteVertices.Length; s++)
                    Check(!SegmentsTouch(link.CableStartPoint, link.CableEndPoint, other.RouteVertices[s - 1], other.RouteVertices[s]),
                        "CABDL touches neighbor route: " + link.SwitchPort + " vs " + other.SwitchPort);
            }
        }

        for (int i = 0; i < layout.PowerFeeds.Count; i++)
        {
            var pf = layout.PowerFeeds[i];
            Check(pf.InterruptionPoint.X >= left - eps && pf.InterruptionPoint.X <= right + eps &&
                  pf.InterruptionPoint.Y >= bottom - eps && pf.InterruptionPoint.Y <= top + eps,
                  "power interruption inside area: " + pf.PinName);
            for (int j = i + 1; j < layout.PowerFeeds.Count; j++)
            {
                var other = layout.PowerFeeds[j];
                Check(!RectsOverlap(pf.LabelBounds, other.LabelBounds), "power label overlap: " + pf.PinName + " vs " + other.PinName);
                if (pf.PinDirection == other.PinDirection)
                    Check(!RoutesTouch(pf.RouteVertices, other.RouteVertices), "power route cross: " + pf.PinName + " vs " + other.PinName);
            }
            for (int j = 0; j < layout.StationLinks.Count; j++)
                Check(!RectsOverlap(pf.LabelBounds, layout.StationLinks[j].StationBox),
                    "power label overlaps station: " + pf.PinName + " vs " + layout.StationLinks[j].SwitchPort);
        }
    }

    static void TestSiemensBilateralBottomPower()
    {
        var geom = new D.SwitchGeometrySnapshot
        {
            BodyBounds = new D.SwitchRectBounds(0, 0, 72, 140),
            MacroOrigin = new PointD(0, 0),
            GridMm = 4.0
        };
        for (int i = 0; i < 4; i++)
            geom.NetworkPorts.Add(new D.SwitchPortSnapshot("P" + (i + 1), 0, 116 - i * 28, PinBase.Directions.Left));
        for (int i = 0; i < 4; i++)
            geom.NetworkPorts.Add(new D.SwitchPortSnapshot("P" + (i + 5), 72, 116 - i * 28, PinBase.Directions.Right));
        geom.PowerPins.Add(new D.SwitchPortSnapshot("1", 28, 0, PinBase.Directions.Down, true));
        geom.PowerPins.Add(new D.SwitchPortSnapshot("2", 36, 0, PinBase.Directions.Down, true));
        geom.PowerPins.Add(new D.SwitchPortSnapshot("3", 44, 0, PinBase.Directions.Down, true));

        var powerFeeds = new List<D.SwitchPowerFeedSpec>
        {
            new D.SwitchPowerFeedSpec { PinName = "1", RoleLabel = "PE", NetName = "PE" },
            new D.SwitchPowerFeedSpec { PinName = "2", RoleLabel = "M", NetName = "0V0102" },
            new D.SwitchPowerFeedSpec { PinName = "3", RoleLabel = "L+", NetName = "24V0102" }
        };

        // Full 8-port bilateral (4 left + 4 right)
        var links = new List<D.SwitchStationLinkSpec>();
        for (int i = 1; i <= 8; i++)
            links.Add(new D.SwitchStationLinkSpec
            {
                SwitchPort = "P" + i,
                PeerTag = "=S01+c01-DEV" + i,
                PeerPort = "X1 P1",
                IpAddress = "192.0.2." + (10 + i),
                CableTag = "=S01+c01-105W" + i
            });

        var layout = D.PlanSwitchTopologyLayout(geom, links, powerFeeds, 16, 40, 404, 280);
        Check(layout.PortDistribution == D.SwitchPortDistribution.Bilateral, "expected Bilateral");
        Check(Math.Abs(layout.PlannedBodyBounds.CenterX - 210.0) <= 4.0, "bilateral switch should be centered");
        VerifyLayoutZeroOverlap(layout, 16, 40, 404, 280);

        var leftLinks = layout.StationLinks.Where(l => l.SwitchPortDirection == PinBase.Directions.Left).ToArray();
        var rightLinks = layout.StationLinks.Where(l => l.SwitchPortDirection == PinBase.Directions.Right).ToArray();
        Check(leftLinks.Length == 4 && rightLinks.Length == 4, "4 left and 4 right");
        Check(leftLinks.All(l => l.StationBox.Right < layout.PlannedBodyBounds.Left && l.PeerPortDirection == PinBase.Directions.Right),
            "left stations placed outward left of BodyBounds");
        Check(rightLinks.All(l => l.StationBox.Left > layout.PlannedBodyBounds.Right && l.PeerPortDirection == PinBase.Directions.Left),
            "right stations placed outward right of BodyBounds");

        // Downward staggered power feeds + tight <=10mm outward 8mm fan-out (PE left, M center, L+ right)
        Check(layout.PowerFeeds.Count == 3, "3 power feeds");
        Check(layout.PowerFeeds.All(p => p.InterruptionDirection == PinBase.Directions.Down &&
              p.InterruptionPoint.Y < layout.PlannedBodyBounds.Bottom), "power exits downward below body");
        Check(layout.PowerFeeds.Select(p => Math.Round(p.InterruptionPoint.Y, 2)).Distinct().Count() == 3,
            "bottom power tiers must be strictly staggered");
        var orderedPf = layout.PowerFeeds.OrderBy(p => p.PinPoint.X).ToArray();
        Check(orderedPf[0].PinPoint.X - orderedPf[0].InterruptionPoint.X >= 7.999,
            "tightly-spaced left power pin (PE) must fan outward left by >= 8 mm");
        Check(Math.Abs(orderedPf[1].InterruptionPoint.X - orderedPf[1].PinPoint.X) < 0.001,
            "center power pin (M) must drop straight down");
        Check(orderedPf[2].InterruptionPoint.X - orderedPf[2].PinPoint.X >= 7.999,
            "tightly-spaced right power pin (L+) must fan outward right by >= 8 mm");

        // Verify station positions scale dynamically from measured BodyBounds (no hardcoded coordinates)
        var widerGeom = new D.SwitchGeometrySnapshot
        {
            BodyBounds = new D.SwitchRectBounds(50, 20, 150, 160),
            MacroOrigin = new PointD(50, 20),
            GridMm = 4.0
        };
        widerGeom.NetworkPorts.Add(new D.SwitchPortSnapshot("P1", 50, 120, PinBase.Directions.Left));
        widerGeom.NetworkPorts.Add(new D.SwitchPortSnapshot("P5", 150, 120, PinBase.Directions.Right));
        widerGeom.PowerPins.Add(new D.SwitchPortSnapshot("1", 90, 20, PinBase.Directions.Down, true));
        var sparseLinks = new List<D.SwitchStationLinkSpec>
        {
            new D.SwitchStationLinkSpec { SwitchPort = "P1", PeerTag = "=S01+c01-PLC1", PeerPort = "PN" },
            new D.SwitchStationLinkSpec { SwitchPort = "P5", PeerTag = "=S01+f01-IO1", PeerPort = "X1" }
        };
        var sparseLayout = D.PlanSwitchTopologyLayout(widerGeom, sparseLinks,
            new List<D.SwitchPowerFeedSpec> { new D.SwitchPowerFeedSpec { PinName = "1", NetName = "PE" } },
            16, 40, 404, 280);
        VerifyLayoutZeroOverlap(sparseLayout, 16, 40, 404, 280);
        Check(sparseLayout.StationLinks[0].RouteVertices.Length == 2 && sparseLayout.StationLinks[1].RouteVertices.Length == 2,
            "sparse aligned ports should route straight without unnecessary jogs");
    }

    static void TestPhoenixUnilateralRightTopPower()
    {
        // Phoenix Contact FL SWITCH 1008N style: X1..X8 all facing Right, US1/GND/FE on top facing Up!
        var geom = new D.SwitchGeometrySnapshot
        {
            BodyBounds = new D.SwitchRectBounds(0, 0, 56, 128),
            MacroOrigin = new PointD(0, 0),
            GridMm = 4.0
        };
        for (int i = 0; i < 8; i++)
            geom.NetworkPorts.Add(new D.SwitchPortSnapshot("X" + (i + 1), 56, 112 - i * 14, PinBase.Directions.Right));
        geom.PowerPins.Add(new D.SwitchPortSnapshot("US1", 16, 128, PinBase.Directions.Up, true));
        geom.PowerPins.Add(new D.SwitchPortSnapshot("GND", 28, 128, PinBase.Directions.Up, true));
        geom.PowerPins.Add(new D.SwitchPortSnapshot("FE", 40, 128, PinBase.Directions.Up, true));

        var links = new List<D.SwitchStationLinkSpec>();
        for (int i = 1; i <= 8; i++)
            links.Add(new D.SwitchStationLinkSpec
            {
                SwitchPort = "X" + i,
                PeerTag = "=LINE02+f01-STN" + i,
                PeerDescription = "现场从站 " + i,
                PeerPort = "X1 P1",
                IpAddress = "192.168.10." + (10 + i),
                CableTag = "=LINE02+c01-105W" + i
            });
        var powerFeeds = new List<D.SwitchPowerFeedSpec>
        {
            new D.SwitchPowerFeedSpec { PinName = "US1", RoleLabel = "US1", NetName = "24V0102" },
            new D.SwitchPowerFeedSpec { PinName = "GND", RoleLabel = "GND", NetName = "0V0102" },
            new D.SwitchPowerFeedSpec { PinName = "FE", RoleLabel = "FE", NetName = "PE" }
        };

        // 1) Standard A4 IEC landscape working area
        var layout = D.PlanSwitchTopologyLayout(geom, links, powerFeeds, 16, 40, 404, 280);
        Check(layout.PortDistribution == D.SwitchPortDistribution.RightOnly, "expected RightOnly");
        Check(layout.PlannedBodyBounds.CenterX < (16.0 + 404.0) / 2.0 - 80.0,
            "unilateral right switch must shift automatically to the left side of the sheet");
        VerifyLayoutZeroOverlap(layout, 16, 40, 404, 280);

        Check(layout.StationLinks.Count == 8, "all 8 Phoenix ports planned");
        Check(layout.StationLinks.All(l => l.SwitchPortDirection == PinBase.Directions.Right &&
              l.PeerPortDirection == PinBase.Directions.Left &&
              l.StationBox.Left > layout.PlannedBodyBounds.Right),
            "all 8 Phoenix stations must sit in the right column");
        // Verify strictly ascending station vertical slots (zero vertical collision)
        var orderedStations = layout.StationLinks.OrderBy(l => l.StationBox.Bottom).ToArray();
        for (int i = 1; i < orderedStations.Length; i++)
            Check(orderedStations[i].StationBox.Bottom >= orderedStations[i - 1].StationBox.Top + 1.999,
                "adjacent Phoenix stations must have positive clearance");

        // Verify all 3 top power feeds exit Up, above body, staggered Y tiers
        Check(layout.PowerFeeds.Count == 3, "3 top power feeds");
        Check(layout.PowerFeeds.All(p => p.InterruptionDirection == PinBase.Directions.Up &&
              p.InterruptionPoint.Y > layout.PlannedBodyBounds.Top &&
              p.InterruptionPoint.Y <= 280.0),
            "Phoenix US1/GND/FE must exit upward inside working area");
        Check(layout.PowerFeeds.Select(p => Math.Round(p.InterruptionPoint.Y, 2)).Distinct().Count() == 3,
            "top power feeds must stagger into 3 distinct vertical tiers");

        // 2) Tight 1:1 A4 working area [16, 36, 285, 198] with compact 8-port body
        var tightGeom = new D.SwitchGeometrySnapshot
        {
            BodyBounds = new D.SwitchRectBounds(0, 0, 48, 104),
            MacroOrigin = new PointD(0, 0),
            GridMm = 4.0
        };
        for (int i = 0; i < 8; i++)
            tightGeom.NetworkPorts.Add(new D.SwitchPortSnapshot("X" + (i + 1), 48, 92 - i * 12, PinBase.Directions.Right));
        tightGeom.PowerPins.Add(new D.SwitchPortSnapshot("US1", 12, 104, PinBase.Directions.Up, true));
        tightGeom.PowerPins.Add(new D.SwitchPortSnapshot("GND", 24, 104, PinBase.Directions.Up, true));
        tightGeom.PowerPins.Add(new D.SwitchPortSnapshot("FE", 36, 104, PinBase.Directions.Up, true));

        var tightLayout = D.PlanSwitchTopologyLayout(tightGeom, links, powerFeeds, 16, 36, 285, 198);
        Check(tightLayout.PortDistribution == D.SwitchPortDistribution.RightOnly, "tight RightOnly");
        VerifyLayoutZeroOverlap(tightLayout, 16, 36, 285, 198);
    }

    static void TestUnilateralLeftAndSidePower()
    {
        // Left-only ports + Right-side power pins
        var geom = new D.SwitchGeometrySnapshot
        {
            BodyBounds = new D.SwitchRectBounds(0, 0, 56, 120),
            MacroOrigin = new PointD(0, 0),
            GridMm = 4.0
        };
        for (int i = 0; i < 4; i++)
            geom.NetworkPorts.Add(new D.SwitchPortSnapshot("P" + (i + 1), 0, 96 - i * 24, PinBase.Directions.Left));
        geom.PowerPins.Add(new D.SwitchPortSnapshot("L+", 56, 36, PinBase.Directions.Right, true));
        geom.PowerPins.Add(new D.SwitchPortSnapshot("M", 56, 28, PinBase.Directions.Right, true));
        geom.PowerPins.Add(new D.SwitchPortSnapshot("FE", 56, 20, PinBase.Directions.Right, true));

        var links = Enumerable.Range(1, 4).Select(i => new D.SwitchStationLinkSpec
        {
            SwitchPort = "P" + i, PeerTag = "=S01+c01-D" + i, PeerPort = "X1"
        }).ToList();
        var powers = new List<D.SwitchPowerFeedSpec>
        {
            new D.SwitchPowerFeedSpec { PinName = "L+", NetName = "24V01" },
            new D.SwitchPowerFeedSpec { PinName = "M", NetName = "0V01" },
            new D.SwitchPowerFeedSpec { PinName = "FE", NetName = "PE" }
        };
        var layout = D.PlanSwitchTopologyLayout(geom, links, powers, 16, 40, 404, 280);
        Check(layout.PortDistribution == D.SwitchPortDistribution.LeftOnly, "expected LeftOnly");
        Check(layout.PlannedBodyBounds.CenterX > (16.0 + 404.0) / 2.0, "LeftOnly switch shifts right");
        Check(layout.PowerFeeds.All(p => p.InterruptionDirection == PinBase.Directions.Right &&
              p.InterruptionPoint.X > layout.PlannedBodyBounds.Right), "right-side power exits right");
        Check(layout.PowerFeeds.Select(p => Math.Round(p.InterruptionPoint.X, 2)).Distinct().Count() == 3,
            "right-side power staggers horizontally");
        VerifyLayoutZeroOverlap(layout, 16, 40, 404, 280);

        // Left-side power + Right-only network ports (narrow switch with power overhang)
        var narrowGeom = new D.SwitchGeometrySnapshot
        {
            BodyBounds = new D.SwitchRectBounds(0, 0, 28, 100),
            MacroOrigin = new PointD(0, 0),
            GridMm = 4.0
        };
        for (int i = 0; i < 4; i++)
            narrowGeom.NetworkPorts.Add(new D.SwitchPortSnapshot("X" + (i + 1), 28, 84 - i * 20, PinBase.Directions.Right));
        narrowGeom.PowerPins.Add(new D.SwitchPortSnapshot("US1", 0, 70, PinBase.Directions.Left, true));
        narrowGeom.PowerPins.Add(new D.SwitchPortSnapshot("GND", 0, 62, PinBase.Directions.Left, true));
        narrowGeom.PowerPins.Add(new D.SwitchPortSnapshot("FE", 0, 54, PinBase.Directions.Left, true));
        var narrowLinks = Enumerable.Range(1, 4).Select(i => new D.SwitchStationLinkSpec
        {
            SwitchPort = "X" + i, PeerTag = "=S01+f01-N" + i, PeerPort = "X1"
        }).ToList();
        var narrowPowers = new List<D.SwitchPowerFeedSpec>
        {
            new D.SwitchPowerFeedSpec { PinName = "US1", NetName = "24V02" },
            new D.SwitchPowerFeedSpec { PinName = "GND", NetName = "0V02" },
            new D.SwitchPowerFeedSpec { PinName = "FE", NetName = "PE" }
        };
        var narrowLayout = D.PlanSwitchTopologyLayout(narrowGeom, narrowLinks, narrowPowers, 16, 40, 404, 280);
        Check(narrowLayout.PowerFeeds.All(p => p.InterruptionDirection == PinBase.Directions.Left &&
              p.InterruptionPoint.X < narrowLayout.PlannedBodyBounds.Left), "left-side power exits left");
        VerifyLayoutZeroOverlap(narrowLayout, 16, 40, 404, 280);

        // Parameter validation checks
        ExpectThrows<ArgumentNullException>(() => D.PlanSwitchTopologyLayout(null, links, powers, 16, 40, 404, 280), "null geom");
        ExpectThrows<ArgumentException>(() => D.PlanSwitchTopologyLayout(geom, links, powers, 404, 40, 16, 280), "inverted area");
        ExpectThrows<ArgumentException>(() => D.PlanSwitchTopologyLayout(geom,
            new List<D.SwitchStationLinkSpec> { new D.SwitchStationLinkSpec { SwitchPort = "MISSING", PeerTag = "=S+c-D", PeerPort = "P1" } },
            powers, 16, 40, 404, 280), "unknown switch port");
        ExpectThrows<ArgumentException>(() => D.PlanSwitchTopologyLayout(geom, links,
            new List<D.SwitchPowerFeedSpec> { new D.SwitchPowerFeedSpec { PinName = "NOPE", NetName = "PE" } },
            16, 40, 404, 280), "unknown power pin");
    }

    static void TestAddEthernetSwitchTopologyEndToEnd()
    {
        var project = new Project();
        var netPage = new Page { Project = project, Name = "=LINE01+c01/105" };
        var ioPage = new Page { Project = project, Name = "=LINE01+c01/150" };
        project.PagesList.Add(netPage);
        project.PagesList.Add(ioPage);

        var cores = new K.CableCoreMap();
        var config = new D.SwitchTopologyConfig
        {
            SwitchTag = "=LINE01+c01-105SW1",
            SwitchDescription = "非网管型工业以太网交换机",
            SwitchModelCaption = "FL SWITCH 1008N",
            SwitchPartNumber = "PXC.1085256",
            FallbackPortDistribution = D.SwitchPortDistribution.RightOnly,
            FallbackPowerDirection = PinBase.Directions.Up,
            CoreMap = cores,
            PowerFeeds = new List<D.SwitchPowerFeedSpec>
            {
                new D.SwitchPowerFeedSpec { PinName = "US1", RoleLabel = "US1", NetName = "24V0102" },
                new D.SwitchPowerFeedSpec { PinName = "GND", RoleLabel = "GND", NetName = "0V0102" },
                new D.SwitchPowerFeedSpec { PinName = "FE", RoleLabel = "FE", NetName = "PE" }
            },
            Links = new List<D.SwitchStationLinkSpec>
            {
                new D.SwitchStationLinkSpec
                {
                    SwitchPort = "X1",
                    PeerTag = "=LINE01+c01-150PLC1",
                    PeerDescription = "主控 PLC",
                    PeerPort = "PROFINET",
                    IpAddress = "192.0.2.10",
                    CableTag = "=LINE01+c01-105W1",
                    OverviewPage = ioPage,
                    OverviewPoint = new PointD(72, 140),
                    IsPeerMainFunction = false
                },
                new D.SwitchStationLinkSpec
                {
                    SwitchPort = "X2",
                    PeerTag = "=LINE01+f01-105IO1",
                    PeerDescription = "现场分布式 IO",
                    PeerPartNumber = "PXC.2702072",
                    PeerPort = "X1 P1",
                    IpAddress = "192.0.2.20",
                    PeerNote = "+f01 现场站供电",
                    CableTag = "=LINE01+c01-105W2",
                    OverviewPage = ioPage,
                    OverviewPoint = new PointD(350, 146),
                    IsPeerMainFunction = true
                }
            }
        };

        // Strict no-silent-fallback gate: default AllowProceduralFallback is false and must refuse missing macro.
        Check(!config.AllowProceduralFallback, "AllowProceduralFallback must default to false");
        Check(config.UseR05CardStyle, "UseR05CardStyle must default to true");
        bool threwMissingMacro = false;
        try
        {
            D.AddEthernetSwitchTopology(netPage, config);
        }
        catch (InvalidOperationException ex)
        {
            threwMissingMacro = true;
            Check(ex.Message.Contains("MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED"),
                "missing macro exception must include gate code: " + ex.Message);
            Check(ex.Message.Contains(config.SwitchTag) && ex.Message.Contains(config.SwitchPartNumber) &&
                  ex.Message.Contains("AllowProceduralFallback = true"),
                "missing macro exception must identify switch, part, and opt-in flag: " + ex.Message);
        }
        Check(threwMissingMacro, "AddEthernetSwitchTopology without verified macro must throw by default");
        Check(netPage.AllPlacements.Length == 0, "refused call must not leave partial graphics on page");

        // Explicit opt-in to AI procedural chassis drawing + R05 thick-bordered station cards
        config.AllowProceduralFallback = true;
        var result = D.AddEthernetSwitchTopology(netPage, config);
        Check(result.Cables.Count == 2, "2 Cat 6A cables created");
        Check(result.Interruptions.Count == 3, "3 upward power interruptions created");
        Check(result.Interruptions.All(ip => ip.ArrowDirection == PinBase.Directions.Up), "all interruptions face Up");

        var switchBox = netPage.Functions.OfType<BoxedDevice>().Single(b => b.Name == "=LINE01+c01-105SW1");
        Check(switchBox.IsMainFunction && switchBox.VisibleName == "+c01-105SW1", "switch main function and visible tag");

        // Verify detailed procedural switch chassis (bezel + port recesses + LEDs/screws) and R05 0.30 mm peer cards
        var rectangles = netPage.AllPlacements.OfType<G.Rectangle>().ToArray();
        var circles = netPage.AllPlacements.OfType<G.Arc>().ToArray();
        Check(rectangles.Count(r => r.Pen.ColorId == 0 && Math.Abs(r.Pen.Width - 0.30) < 0.01) >= 3,
            "expected 0.30 mm black outer chassis bezel + 2 R05 station card frames");
        Check(rectangles.Length >= 5, "expected chassis bezels, port recesses, and station card frames");
        Check(circles.Length >= 6, "expected chassis LED indicators and power terminal screw circles");
        Check(netPage.ZoneLabels.Any(t => t.Contents.ToString().Contains("[+c01] -150PLC1") &&
              !t.Contents.ToString().Contains("[+c01] +c01-") && t.Pen.ColorId == 5),
            "R05 peer card line 1 must show deduplicated blue [+loc] -DT header");
        Check(netPage.ZoneLabels.Any(t => t.Contents.ToString().Contains("IP: 192.0.2.10") && t.Pen.ColorId == 5),
            "R05 peer card line 3 must show blue IP address");
        var powerWireLabels = netPage.Functions.OfType<ConnectionDefinitionPoint>()
            .Where(c => !String.IsNullOrEmpty((string)c.Properties.CONNECTION_DESIGNATION)).ToArray();
        Check(powerWireLabels.Length == 3, "expected 3 power feed wire number CDPs");

        // Verify vector-box fallback switch ports print clear port designations (X1, X2) strictly inside the switch box
        var vectorSwitchPorts = netPage.Functions.OfType<BusTerminal>().Where(f =>
            f.Name == config.SwitchTag && f.ManualPlacementType == DocumentTypeManager.DocumentType.Circuit).ToArray();
        Check(vectorSwitchPorts.Length == 2, "2 vector switch ports created");
        foreach (var sp in vectorSwitchPorts)
        {
            var pinLbl = sp.PropertyPlacements.SingleOrDefault(p => p.IsVisible && p.DisplayedProperty.AsInt == 20022);
            Check(pinLbl != null, "vector fallback switch port must display 20022 port label");
            Check(pinLbl.Location.X <= -5.0 && pinLbl.Justification == G.TextBase.JustificationType.MiddleRight,
                "RightOnly vector port label must sit inward inside switch box away from magenta port/wire");
        }

        // Verify paired Circuit + Overview NWB1CPPO ports match R05Gates contract
        var circuitPeerPorts = netPage.Functions.OfType<BusTerminal>().Where(f =>
            f.ManualPlacementType == DocumentTypeManager.DocumentType.Circuit && f.Name != config.SwitchTag).ToArray();
        var overviewPeerPorts = ioPage.Functions.OfType<BusTerminal>().Where(f =>
            f.ManualPlacementType == DocumentTypeManager.DocumentType.Overview).ToArray();
        Check(circuitPeerPorts.Length == 2 && overviewPeerPorts.Length == 2, "paired Circuit and Overview ports");
        foreach (var ov in overviewPeerPorts)
        {
            string pin = (string)ov.Properties.FUNC_CONNECTIONDESIGNATION[1];
            Check(!ov.IsMainFunction && circuitPeerPorts.Any(c => c.Name == ov.Name &&
                (string)c.Properties.FUNC_CONNECTIONDESIGNATION[1] == pin),
                "Overview port must exactly pair with Circuit port: " + ov.Name + ":" + pin);
        }

        // Verify cable spec text (FUNC_TEXT) and part number are shifted cleanly below red ETH diagonal slash (-5.0 / -7.8 mm)
        foreach (var cable in result.Cables)
        {
            var specLbl = cable.PropertyPlacements.SingleOrDefault(p => p.IsVisible && p.DisplayedProperty.AsInt == 20011);
            Check(specLbl != null && Math.Abs(specLbl.Location.Y - (-5.0)) < 0.01,
                "cable FUNC_TEXT must sit at -5.0 mm below CABDL stroke to clear red ETH diagonal slash");
            var partLbl = cable.PropertyPlacements.SingleOrDefault(p => p.IsVisible && p.DisplayedProperty.AsInt == 20100);
            if (partLbl != null)
                Check(Math.Abs(partLbl.Location.Y - (-7.8)) < 0.01,
                    "cable FUNC_ARTICLE_PARTNR must sit at -7.8 mm below CABDL stroke");
        }

        // Verify Cat 6A cables are queued for ApplyPendingCableCrossings
        foreach (var cable in result.Cables)
        {
            var cdp = new ConnectionDefinitionPoint { Page = netPage, Location = cable.Location, Name = "" };
            netPage.AddPlacement(cdp);
        }
        int bound = D.ApplyPendingCableCrossings(project);
        Check(bound == 2 && cores.Entries.Count == 2, "all 2 Cat 6A cable crossings bound with ETH core");

        // Tier 1 live RT=1 article macro dynamic scan (Phoenix unilateral right + top power + spare unused ports + OverviewPoint auto-locate)
        string fakeMacro = Path.Combine(Path.GetTempPath(), "sim_phoenix_rt1_" + Guid.NewGuid().ToString("N") + ".ema");
        File.WriteAllText(fakeMacro, "stub");
        try
        {
            int insertCount = 0;
            WindowMacro.SimulatedMacros[fakeMacro] = (p, origin, variant) =>
            {
                insertCount++;
                var host = new BoxedDevice
                {
                    Name = "MACRO_SW",
                    IsMainFunction = true,
                    Location = origin,
                    Bounds = new[] { origin, new PointD(origin.X + 56, origin.Y + 128) },
                    SymbolVariant = new SymbolVariant { SymbolName = "DC" }
                };
                p.AddPlacement(host);
                for (int i = 0; i < 8; i++)
                {
                    var port = new BusTerminal
                    {
                        Name = "MACRO_SW",
                        IsMainFunction = false,
                        Location = new PointD(origin.X + 56, origin.Y + 112 - i * 14),
                        SymbolVariant = new SymbolVariant { SymbolName = "NWB1CPPO" },
                        Pins = new[] { new PinBase { Name = "X" + (i + 1), Location = new PointD(0, 0), Direction = PinBase.Directions.Right } }
                    };
                    p.AddPlacement(port);
                }
                string[] pNames = { "US1", "GND", "FE" };
                for (int i = 0; i < 3; i++)
                {
                    var pin = new Function
                    {
                        Name = "MACRO_SW",
                        IsMainFunction = false,
                        Location = new PointD(origin.X + 16 + i * 12, origin.Y + 128),
                        SymbolVariant = new SymbolVariant { SymbolName = "DCP" },
                        Pins = new[] { new PinBase { Name = pNames[i], Location = new PointD(0, 0), Direction = PinBase.Directions.Up } }
                    };
                    p.AddPlacement(pin);
                }
            };

            var p2 = new Project();
            var art = new Article { PartNr = "PXC.1085256", VariantNr = "1" };
            art.Properties.ARTICLE_MACRO = fakeMacro;
            art.Properties.ARTICLE_TYPENR = "FL SWITCH 1008N";
            p2.ArticlesList.Add(art);
            var net2 = new Page { Project = p2, Name = "=LINE02+c01/105" };
            var plc2 = new Page { Project = p2, Name = "=LINE02+c01/150" };
            p2.PagesList.Add(net2);
            p2.PagesList.Add(plc2);
            // Place a PLC box on plc2 so OverviewPoint == null auto-locates beside it.
            plc2.AddPlacement(new PLC
            {
                Name = "=LINE02+c01-150PLC1",
                IsMainFunction = true,
                Location = new PointD(80, 120),
                Bounds = new[] { new PointD(80, 120), new PointD(200, 160) },
                SymbolVariant = new SymbolVariant { SymbolName = "PLCC" }
            });

            var cfg2 = new D.SwitchTopologyConfig
            {
                SwitchTag = "=LINE02+c01-105SW1",
                SwitchPartNumber = "PXC.1085256",
                PowerFeeds = new List<D.SwitchPowerFeedSpec>
                {
                    new D.SwitchPowerFeedSpec { PinName = "US1", RoleLabel = "US1", NetName = "24V0102" },
                    new D.SwitchPowerFeedSpec { PinName = "GND", RoleLabel = "GND", NetName = "0V0102" },
                    new D.SwitchPowerFeedSpec { PinName = "FE", RoleLabel = "FE", NetName = "PE" }
                },
                Links = new List<D.SwitchStationLinkSpec>
                {
                    new D.SwitchStationLinkSpec
                    {
                        SwitchPort = "X1",
                        PeerTag = "=LINE02+c01-150PLC1",
                        PeerDescription = "PLC",
                        PeerPort = "PROFINET",
                        IpAddress = "192.168.1.10",
                        CableTag = "=LINE02+c01-105W1",
                        OverviewPage = plc2,
                        OverviewPoint = null
                    },
                    new D.SwitchStationLinkSpec
                    {
                        SwitchPort = "X2",
                        PeerTag = "=LINE02+f01-105IO1",
                        PeerDescription = "IO",
                        PeerPort = "X1",
                        IpAddress = "192.168.1.20",
                        CableTag = "=LINE02+c01-105W2",
                        IsPeerMainFunction = true
                    }
                }
            };

            var res2 = D.AddEthernetSwitchTopology(net2, cfg2);
            Check(insertCount == 2, "probe insert + shifted re-insert expected (got " + insertCount + ")");
            var swHost = net2.Functions.OfType<BoxedDevice>().Single(b => b.Name == "=LINE02+c01-105SW1");
            Check(swHost.Location.X < 100.0, "scanned Phoenix RT=1 macro auto-shifted left symmetrically (got X=" + swHost.Location.X + ")");
            Check(res2.Interruptions.Count == 3 && res2.Interruptions.All(ip => ip.ArrowDirection == PinBase.Directions.Up),
                "scanned top power pins generated Up interruptions");
            var unusedPorts = net2.Functions.OfType<BusTerminal>().Where(b => b.Name == "=LINE02+c01-105SW1" &&
                b.Pins[0].Name != "X1" && b.Pins[0].Name != "X2").ToArray();
            Check(unusedPorts.Length == 6 && unusedPorts.All(u => u.Properties.FUNC_TEXT.ToString() == "备用"),
                "unlinked embedded macro ports marked spare");
            var autoOv = plc2.Functions.OfType<BusTerminal>().Single(f => f.ManualPlacementType == DocumentTypeManager.DocumentType.Overview);
            Check(autoOv.Name == "=LINE02+c01-150PLC1" && Math.Abs(autoOv.Location.X - 80.0) < 0.01,
                "OverviewPoint == null auto-located beside PLC box");
        }
        finally
        {
            WindowMacro.SimulatedMacros.Remove(fakeMacro);
            if (File.Exists(fakeMacro)) File.Delete(fakeMacro);
        }

        // Pure 2D faceplate RT=1 vendor macro with (0,0) sentinel MacroBox + sparse V=0 vs rich V=5 graphic faceplate
        // MUST SUCCEED in strict mode (AllowProceduralFallback = false), ignore (0,0) sentinels, and pick rich V=5!
        string faceplateMacro = Path.Combine(Path.GetTempPath(), "sim_faceplate_rt1_" + Guid.NewGuid().ToString("N") + ".ema");
        File.WriteAllText(faceplateMacro, "stub");
        try
        {
            int selectedFaceplateVariant = -1;
            WindowMacro.SimulatedMacroMatrix[faceplateMacro] = (repType, variant) =>
            {
                if (repType == WindowMacro.Enums.RepresentationType.MultiLine && variant == 0)
                {
                    return (p, origin, v) =>
                    {
                        selectedFaceplateVariant = v;
                        // (0,0) sentinel MacroBox that previously dragged Bounds.Left/Bottom to (0,0)!
                        p.AddPlacement(new MacroBox { Bounds = new[] { new PointD(0.0, 0.0), new PointD(0.0, 0.0) } });
                        var host = new BoxedDevice
                        {
                            Name = "SW_FACEPLATE",
                            IsMainFunction = true,
                            Location = origin,
                            Bounds = new[] { origin, new PointD(origin.X + 48.0, origin.Y + 116.0) },
                            SymbolVariant = new SymbolVariant { SymbolName = "PLCC" }
                        };
                        p.AddPlacement(host);
                        var x80 = new Function
                        {
                            Name = "SW_FACEPLATE",
                            IsMainFunction = false,
                            Location = new PointD(origin.X + 12.0, origin.Y),
                            SymbolVariant = new SymbolVariant { SymbolName = "PLCCP" },
                            Pins = new[]
                            {
                                new PinBase { Name = "1", Location = new PointD(0.0, 0.0), Direction = PinBase.Directions.Down },
                                new PinBase { Name = "2", Location = new PointD(8.0, 0.0), Direction = PinBase.Directions.Down },
                                new PinBase { Name = "3", Location = new PointD(16.0, 0.0), Direction = PinBase.Directions.Down }
                            }
                        };
                        p.AddPlacement(x80);
                    };
                }
                if (repType == WindowMacro.Enums.RepresentationType.MultiLine && variant == 5)
                {
                    return (p, origin, v) =>
                    {
                        selectedFaceplateVariant = v;
                        // Both a MacroBox sentinel AND a degenerate (0,0) graphic + corrupted wide hostBox (> 180 mm)
                        // must be ignored when graphic primitives yield a compact 48x116 mm faceplate!
                        p.AddPlacement(new MacroBox { Bounds = new[] { new PointD(0.0, 0.0), new PointD(0.0, 0.0) } });
                        p.AddPlacement(new G.Line { Bounds = new[] { new PointD(0.0, 0.0), new PointD(0.0, 0.0) } });
                        var host = new BoxedDevice
                        {
                            Name = "SW_FACEPLATE",
                            IsMainFunction = true,
                            Location = origin,
                            Bounds = new[] { new PointD(0.0, 0.0), new PointD(origin.X + 48.0, origin.Y + 116.0) },
                            SymbolVariant = new SymbolVariant { SymbolName = "PLCC" }
                        };
                        p.AddPlacement(host);
                        for (int g = 0; g < 12; g++)
                        {
                            p.AddPlacement(new G.Rectangle
                            {
                                Bounds = new[] { new PointD(origin.X, origin.Y), new PointD(origin.X + 48.0, origin.Y + 116.0) }
                            });
                        }
                        // Decorative silkscreen texts simulating real vendor faceplate quirks:
                        // 1) Colliding tiny power-terminal glyphs (L / + / M) in bottom power band -> removed cleanly
                        // 2) Standalone non-colliding LED glyph (L) -> preserved
                        // 3) Colliding stacked silkscreen pairs (BRAND/MODEL at top, 24V/130mA at bottom) -> separated vertically
                        // 4) Printed jack labels P1 (left, y+104) and P5 (right, y+104) -> derived ports align to printed jack Y!
                        p.AddPlacement(new G.Text { Contents = new MultiLangString("??_??@L;"), Height = 1.9, Location = new PointD(origin.X + 12.0, origin.Y + 6.0) });
                        p.AddPlacement(new G.Text { Contents = new MultiLangString("??_??@+;"), Height = 1.9, Location = new PointD(origin.X + 12.4, origin.Y + 6.5) });
                        p.AddPlacement(new G.Text { Contents = new MultiLangString("??_??@M;"), Height = 1.9, Location = new PointD(origin.X + 12.2, origin.Y + 7.8) });
                        p.AddPlacement(new G.Text { Contents = new MultiLangString("??_??@L;"), Height = 1.6, Location = new PointD(origin.X + 42.0, origin.Y + 18.0) });
                        p.AddPlacement(new G.Text { Contents = new MultiLangString("??_??@SWITCH_TOP;"), Height = 2.2, Location = new PointD(origin.X + 24.0, origin.Y + 110.5) });
                        p.AddPlacement(new G.Text { Contents = new MultiLangString("??_??@MODEL_SUB;"), Height = 2.2, Location = new PointD(origin.X + 25.0, origin.Y + 108.0) });
                        p.AddPlacement(new G.Text { Contents = new MultiLangString("??_??@24V;"), Height = 1.6, Location = new PointD(origin.X + 24.0, origin.Y + 14.2) });
                        p.AddPlacement(new G.Text { Contents = new MultiLangString("??_??@130mA;"), Height = 1.6, Location = new PointD(origin.X + 23.0, origin.Y + 12.0) });
                        p.AddPlacement(new G.Text { Contents = new MultiLangString("??_??@P1;"), Height = 1.6, Location = new PointD(origin.X + 4.0, origin.Y + 104.0) });
                        p.AddPlacement(new G.Text { Contents = new MultiLangString("??_??@P5;"), Height = 1.6, Location = new PointD(origin.X + 44.0, origin.Y + 104.0) });
                        // Multi-pin X80 power terminal block (3 pins on ONE Function!)
                        var x80 = new Function
                        {
                            Name = "SW_FACEPLATE",
                            IsMainFunction = false,
                            Location = new PointD(origin.X + 12.0, origin.Y),
                            SymbolVariant = new SymbolVariant { SymbolName = "TERM_X80" },
                            Pins = new[]
                            {
                                new PinBase { Name = "X80:1", Location = new PointD(0.0, 0.0), Direction = PinBase.Directions.Down },
                                new PinBase { Name = "X80:2", Location = new PointD(8.0, 0.0), Direction = PinBase.Directions.Down },
                                new PinBase { Name = "X80:3", Location = new PointD(16.0, 0.0), Direction = PinBase.Directions.Down }
                            }
                        };
                        p.AddPlacement(x80);
                    };
                }
                return null;
            };

            var p3 = new Project();
            var art3 = new Article { PartNr = "SW.16PORT-2D", VariantNr = "1" };
            art3.Properties.ARTICLE_MACRO = faceplateMacro;
            art3.Properties.ARTICLE_TYPENR = "ETH-SW16-SMART-MODEL";
            p3.ArticlesList.Add(art3);
            var net3 = new Page { Project = p3, Name = "=LINE03+c01/105" };
            p3.PagesList.Add(net3);

            var cfg3 = new D.SwitchTopologyConfig
            {
                SwitchTag = "=LINE03+c01-105SW1",
                SwitchPartNumber = "SW.16PORT-2D",
                AllowProceduralFallback = false,
                PowerFeeds = new List<D.SwitchPowerFeedSpec>
                {
                    new D.SwitchPowerFeedSpec { PinName = "1", RoleLabel = "PE", NetName = "PE" },
                    new D.SwitchPowerFeedSpec { PinName = "2", RoleLabel = "M", NetName = "0V0101" },
                    new D.SwitchPowerFeedSpec { PinName = "3", RoleLabel = "L+", NetName = "24V0101" }
                },
                Links = Enumerable.Range(1, 8).Select(i => new D.SwitchStationLinkSpec
                {
                    SwitchPort = "P" + i,
                    PeerTag = "=LINE03+c01-DEV" + i,
                    PeerDescription = "Station " + i,
                    PeerPort = "LAN",
                    IpAddress = "192.0.2." + (20 + i),
                    CableTag = "=LINE03+c01-105W" + i,
                    CablePartNumber = "CBL.CAT6A-3M"
                }).ToList()
            };

            var res3 = D.AddEthernetSwitchTopology(net3, cfg3);
            Check(selectedFaceplateVariant == 5, "rich 2D faceplate variant 5 must strictly beat sparse variant 0 (got V=" + selectedFaceplateVariant + ")");
            Check(res3.Cables.Count == 8, "strict mode faceplate-only RT=1 macro with MacroBox sentinel must succeed and route all 8 ports");
            // Verify narrow faceplate (< 76 mm) stacks host tag and model caption vertically on two centered lines (no horizontal overlap!)
            var host3 = net3.Functions.OfType<BoxedDevice>().Single(b => b.Name == cfg3.SwitchTag);
            var host3TagLbl = host3.PropertyPlacements.Single(p => p.IsVisible && p.DisplayedProperty.AsInt == 20010);
            var model3Lbl = net3.ZoneLabels.Single(t => t.Contents.ToString() == "ETH-SW16-SMART-MODEL");
            Check(host3TagLbl.Justification == G.TextBase.JustificationType.BottomCenter &&
                  model3Lbl.Justification == G.TextBase.JustificationType.BottomCenter,
                "narrow faceplate header must stack host tag and model caption centered");
            Check((host3.Location.Y + host3TagLbl.Location.Y) - model3Lbl.Location.Y >= 4.0,
                "stacked narrow switch host tag must sit >= 4.0 mm above model caption");
            // Verify vendor faceplate silkscreen de-overlap: colliding tiny L/+/M removed, standalone L kept, BRAND/MODEL & 24V/130mA separated!
            var validSilk = net3.AllPlacements.Where(p => !(p is G.PropertyPlacement)).OfType<G.Text>().ToArray();
            Check(!validSilk.Any(t => t.Contents.ToString().Contains("@+;")) && !validSilk.Any(t => t.Contents.ToString().Contains("@M;")),
                "colliding tiny power-terminal glyphs (+ / M) must be removed");
            Check(validSilk.Count(t => t.Contents.ToString().Contains("@L;")) == 1,
                "standalone non-colliding LED glyph L must be preserved while colliding power-icon L is removed");
            var topBrand = validSilk.Single(t => t.Contents.ToString().Contains("SWITCH_TOP"));
            var topModel = validSilk.Single(t => t.Contents.ToString().Contains("MODEL_SUB"));
            Check(topBrand.Location.Y - topModel.Location.Y >= 3.8,
                "colliding silkscreen title pair must be vertically separated (got dy=" + (topBrand.Location.Y - topModel.Location.Y) + ")");
            var voltLbl = validSilk.Single(t => t.Contents.ToString().Contains("@24V;"));
            var currLbl = validSilk.Single(t => t.Contents.ToString().Contains("@130mA;"));
            Check(voltLbl.Location.Y - currLbl.Location.Y >= 3.5,
                "colliding 24V/130mA silkscreen pair must be vertically separated (got dy=" + (voltLbl.Location.Y - currLbl.Location.Y) + ")");
            // Verify silkscreen-aligned ports P1 and P5 snap to printed jack Y (~host.Y + 104) rather than body centerY (~host.Y + 58)!
            var swP1 = net3.Functions.OfType<BusTerminal>().Single(b => b.Name == cfg3.SwitchTag && (string)b.Properties.FUNC_CONNECTIONDESIGNATION[1] == "P1");
            var swP5 = net3.Functions.OfType<BusTerminal>().Single(b => b.Name == cfg3.SwitchTag && (string)b.Properties.FUNC_CONNECTIONDESIGNATION[1] == "P5");
            Check(Math.Abs(swP1.Location.Y - (host3.Location.Y + 104.0)) <= 4.1 &&
                  Math.Abs(swP5.Location.Y - (host3.Location.Y + 104.0)) <= 4.1,
                "derived ports P1 and P5 must align to printed silkscreen jack Y");
            var swP1Lbl = swP1.PropertyPlacements.Single(p => p.IsVisible && p.DisplayedProperty.AsInt == 20022);
            Check(swP1Lbl.Location.X <= -2.4, "faceplate port label must sit strictly outside body border (<= -2.5 mm)");
            foreach (var c3 in res3.Cables)
            {
                var pLbl3 = c3.PropertyPlacements.SingleOrDefault(p => p.IsVisible && p.DisplayedProperty.AsInt == 20100);
                Check(pLbl3 != null && Math.Abs(pLbl3.Location.Y - (-7.8)) < 0.01,
                    "cable part number label must sit at -7.8 mm below CABDL stroke");
            }
            Check(res3.Interruptions.Count == 3 && res3.Interruptions.All(ip => ip.ArrowDirection == PinBase.Directions.Down),
                "multi-pin X80 power function must yield all 3 downward interruptions");
            var derivedSwPorts = net3.Functions.OfType<BusTerminal>().Where(b => b.Name == cfg3.SwitchTag).ToArray();
            Check(derivedSwPorts.Length == 8, "8 native NWB1CPPO ports placed onto real vendor 2D faceplate");
            Check(derivedSwPorts.Count(b => b.Pins[0].Direction == PinBase.Directions.Left) == 4 &&
                  derivedSwPorts.Count(b => b.Pins[0].Direction == PinBase.Directions.Right) == 4,
                "8-port faceplate derives balanced 4-left + 4-right bilateral ports");
        }
        finally
        {
            WindowMacro.SimulatedMacroMatrix.Remove(faceplateMacro);
            if (File.Exists(faceplateMacro)) File.Delete(faceplateMacro);
        }
    }

    static void TestCableCrossingsMissingAndFullBinding()
    {
        var project = new Project();
        var page = new Page { Project = project, Name = "=LINE01+c01/10" };
        project.PagesList.Add(page);
        var cores = new K.CableCoreMap();

        var spec = new D.CableCrossingSpec
        {
            FullTag = "=LINE01+c01-10W1",
            Start = new PointD(100, 120),
            End = new PointD(160, 120),
            IsMain = true,
            CableType = "5 × 2.5 mm²",
            Length = "5 m",
            WireCount = 5,
            Description = "总进线电缆",
            PartNumber = "LAPP.1119805",
            CoreMap = cores,
            Crossings = new List<D.CableCoreCrossing>
            {
                new D.CableCoreCrossing(new PointD(108, 120), "BN"),
                new D.CableCoreCrossing(new PointD(120, 120), "BK"),
                new D.CableCoreCrossing(new PointD(132, 120), "GY"),
                new D.CableCoreCrossing(new PointD(144, 120), "BU"),
                new D.CableCoreCrossing(new PointD(156, 120), "GNYE")
            }
        };

        var cable = D.AddCableWithCores(page, spec);
        Check(cable.Name == "=LINE01+c01-10W1", "cable created");

        // Place only 4 of 5 CDPs -> missing GNYE core must throw clear InvalidDataException!
        double[] xs = { 108, 120, 132, 144 };
        foreach (double x in xs)
            page.AddPlacement(new ConnectionDefinitionPoint { Location = new PointD(x, 120), Name = "OLD" });

        bool threwMissing = false;
        try { D.ApplyPendingCableCrossings(project); }
        catch (InvalidDataException ex)
        {
            threwMissing = true;
            Check(ex.Message.Contains("GNYE") && ex.Message.Contains("=LINE01+c01-10W1") && ex.Message.Contains("156"),
                "diagnostic message must identify missing core and coordinates: " + ex.Message);
        }
        Check(threwMissing, "missing 1 core must throw InvalidDataException");

        // Add the 5th CDP plus an ambiguous duplicate at 156 -> must still throw!
        var fifthA = new ConnectionDefinitionPoint { Location = new PointD(156, 120), Name = "DUP1" };
        var fifthB = new ConnectionDefinitionPoint { Location = new PointD(156, 120), Name = "DUP2" };
        page.AddPlacement(fifthA);
        page.AddPlacement(fifthB);
        ExpectThrows<InvalidDataException>(() => D.ApplyPendingCableCrossings(project), "duplicate CDP at crossing");

        // Remove duplicate -> now exact 5/5 match succeeds!
        fifthB.Remove();
        int bound = D.ApplyPendingCableCrossings(project);
        Check(bound == 5, "expected 5 bound cores, got " + bound);
        Check(cores.Entries.Count == 5, "CableCoreMap has all 5 cores");
        var boundCdps = page.Functions.OfType<ConnectionDefinitionPoint>().ToArray();
        Check(boundCdps.All(c => c.Name == "=LINE01+c01-10W1" && c.VisibleName == "+c01-10W1" && !c.IsMainFunction),
            "every bound CDP updated with Name, VisibleName, IsMainFunction=false");
        Check(D.ApplyPendingCableCrossings(project) == 0, "pending queue drained after success");

        // Trunk crossing (CoreId == null) hides labels and sets CONNECTION_DESIGNATION
        var trunkSpec = new D.CableCrossingSpec
        {
            FullTag = "=LINE01+c01-50W1",
            Start = new PointD(200, 100),
            End = new PointD(208, 100),
            IsMain = true,
            CableType = "4G1.5",
            WireCount = 4,
            Crossings = new List<D.CableCoreCrossing> { new D.CableCoreCrossing(new PointD(204, 100), null) }
        };
        D.AddCableWithCores(page, trunkSpec);
        var trunkCdp = new ConnectionDefinitionPoint { Location = new PointD(204, 100) };
        K.AppendProperty(trunkCdp, new AnyPropertyId { AsInt = 20010 }, new PointD(0, 0), 1.5, G.TextBase.JustificationType.TopLeft);
        page.AddPlacement(trunkCdp);
        Check(D.ApplyPendingCableCrossings(project) == 1, "trunk crossing bound");
        Check((string)trunkCdp.Properties.CONNECTION_DESIGNATION == "=LINE01+c01-50W1" && trunkCdp.PropertyPlacements.Length == 0,
            "trunk CDP sets CONNECTION_DESIGNATION and removes visible labels");

        // Validation checks
        ExpectThrows<ArgumentNullException>(() => D.AddCableWithCores(null, spec), "null page");
        ExpectThrows<ArgumentNullException>(() => D.AddCableWithCores(page, null), "null spec");
        ExpectThrows<ArgumentNullException>(() => D.ApplyPendingCableCrossings(null), "null project");
    }

    static void TestFinalizeTerminalStrip()
    {
        var project = new Project();
        var page = new Page { Project = project, Name = "=LINE01+c01/10" };
        var otherPage = new Page { Project = project, Name = "=LINE01+c01/20" };
        project.PagesList.Add(page);
        project.PagesList.Add(otherPage);

        Func<string, double, PinPotentialType, string, bool, Terminal> makeTerm = (num, x, pot, sym, throwAdd) =>
        {
            var t = new Terminal
            {
                Name = "=LINE01+c01-10XT1:" + num,
                Location = new PointD(x, 120),
                SymbolVariant = new SymbolVariant { SymbolName = sym },
                FunctionDefinition = new FunctionDefinition(project, FunctionCategory.Terminal, 5, 0),
                ThrowCannotAddArticle = throwAdd,
                Pins = new[]
                {
                    new PinBase { Name = "1", Direction = PinBase.Directions.Up, PinPotential = pot },
                    new PinBase { Name = "2", Direction = PinBase.Directions.Down, PinPotential = pot }
                }
            };
            t.Properties.FUNC_PINORTERMINALNUMBER = num;
            K.AppendProperty(t, new AnyPropertyId { AsInt = 20010 }, new PointD(0, 0), 1.5, G.TextBase.JustificationType.TopLeft);
            page.AddPlacement(t);
            return t;
        };

        var tL1 = makeTerm("L1", 100, PinPotentialType.Neutral, "X2_NB", false);
        var tL2 = makeTerm("L2", 112, PinPotentialType.Neutral, "X2_NB", true); // triggers CannotAddArticleException fallback!
        var tL3 = makeTerm("L3", 124, PinPotentialType.Neutral, "X2_NB", false);
        var tN = makeTerm("N", 136, PinPotentialType.Neutral, "X2_NB", false);  // detected as N from designation!
        var tPe = makeTerm("PE", 148, PinPotentialType.PE, "X2_PE", false);     // detected as PE from PinPotential & X2_PE!

        var strip = D.FinalizeTerminalStrip(page, "=LINE01+c01-10XT1",
            new[] { tL1, tL2, tL3, tN, tPe },
            "PXC.3031212", "PXC.3031225", "PXC.3031238", "总进线五线端子排");

        Check(strip.Name == "=LINE01+c01-10XT1", "strip full tag preserved");
        Check(strip.Properties.FUNC_TEXT.ToString() == "总进线五线端子排", "strip description written to TDEF FUNC_TEXT");
        Check(strip.VisibleName == "+c01-10XT1" && !strip.VisibleName.StartsWith("="), "single visible tag without leading '='");
        Check(strip.PropertyPlacements.Length == 1 && strip.PropertyPlacements[0].DisplayedProperty.AsInt == 20010,
            "TDEF has exactly one 20010 placement");
        Check(Math.Abs(strip.Location.X - 97.0) < 0.001 && Math.Abs(strip.Location.Y - 120.0) < 0.001,
            "TDEF anchored left of first terminal");

        // Verify Feed/N/PE part assignment & CannotAddArticleException fallback
        Check(tL1.ArticleReferences.Single().PartNr == "PXC.3031212" && tL1.FunctionDefinition.Group == 6 && tL1.FunctionDefinition.Id == 1,
            "L1 feed-through part and 6/1 upgrade");
        Check(tL2.ArticleReferences.Length == 0 && (string)tL2.Properties.FUNC_ARTICLE_PARTNR[1] == "PXC.3031212" &&
              (string)tL2.Properties.FUNC_ARTICLE_VARIANT[1] == "1",
            "L2 CannotAddArticleException fallback to indexed properties");
        Check(tN.ArticleReferences.Single().PartNr == "PXC.3031225" && tN.FunctionDefinition.Group == 6 && tN.FunctionDefinition.Id == 2 &&
              tN.Pins.All(p => p.PinPotential == PinPotentialType.N),
            "N terminal gets neutral part, 6/2 definition, and N pin potential");
        Check(tPe.ArticleReferences.Single().PartNr == "PXC.3031238" && tPe.Pins.All(p => p.PinPotential == PinPotentialType.PE),
            "PE terminal gets earth part and PE pin potential");

        foreach (var t in new[] { tL1, tL2, tL3, tN, tPe })
        {
            Check(t.PropertyPlacements.Length == 1 && t.PropertyPlacements[0].DisplayedProperty.AsInt == 20022,
                "each terminal has single uniform terminal number placement");
        }

        // Idempotency regression ([MAJOR #5]): calling FinalizeTerminalStrip a second time on the same page
        // (including when the existing TDEF exposes only a short/visible name) must reuse the single TDEF,
        // preserve its existing FUNC_TEXT description, and never stack a duplicate TDEF or duplicate articles!
        strip.Name = "+c01-10XT1";
        var stripAgain = D.FinalizeTerminalStrip(page, "=LINE01+c01-10XT1",
            new[] { tL1, tL2, tL3, tN, tPe },
            "PXC.3031212", "PXC.3031225", "PXC.3031238", "不应覆盖已有描述");
        Check(Object.ReferenceEquals(strip, stripAgain),
            "second FinalizeTerminalStrip call must reuse the existing TerminalStrip instance");
        Check(page.Functions.OfType<TerminalStrip>().Count(s => s.IsValid) == 1,
            "calling FinalizeTerminalStrip twice must produce exactly ONE TerminalStrip (TDEF) on the page");
        Check(stripAgain.Name == "=LINE01+c01-10XT1" && stripAgain.VisibleName == "+c01-10XT1",
            "reused TDEF restores full tag and single visible tag");
        Check(stripAgain.Properties.FUNC_TEXT.ToString() == "总进线五线端子排",
            "reused TDEF preserves existing non-empty FUNC_TEXT description");
        Check(stripAgain.PropertyPlacements.Length == 1 && stripAgain.PropertyPlacements[0].DisplayedProperty.AsInt == 20010,
            "reused TDEF keeps exactly one 20010 placement");
        Check(tL1.ArticleReferences.Length == 1,
            "repeated FinalizeTerminalStrip must not duplicate terminal ArticleReferences");

        // Second strip with empty description first, then description supplied on second call -> sets FUNC_TEXT!
        var tM1 = new Terminal
        {
            Name = "=LINE01+c01-50XT1:1",
            Location = new PointD(144, 170),
            SymbolVariant = new SymbolVariant { SymbolName = "X2_NB" },
            FunctionDefinition = new FunctionDefinition(project, FunctionCategory.Terminal, 5, 0),
            Pins = new[]
            {
                new PinBase { Name = "1", Direction = PinBase.Directions.Up, PinPotential = PinPotentialType.Neutral },
                new PinBase { Name = "2", Direction = PinBase.Directions.Down, PinPotential = PinPotentialType.Neutral }
            }
        };
        tM1.Properties.FUNC_PINORTERMINALNUMBER = "1";
        otherPage.AddPlacement(tM1);
        var s50First = D.FinalizeTerminalStrip(otherPage, "=LINE01+c01-50XT1", new[] { tM1 }, null, null, null);
        var s50Second = D.FinalizeTerminalStrip(otherPage, "=LINE01+c01-50XT1", new[] { tM1 },
            "PXC.3031212", null, null, "电机出线端子排");
        Check(Object.ReferenceEquals(s50First, s50Second),
            "50XT1 double finalization must reuse the same TDEF");
        Check(otherPage.Functions.OfType<TerminalStrip>().Count(s => s.IsValid) == 1,
            "50XT1 double finalization must produce exactly ONE TDEF on /50");
        Check(s50Second.Properties.FUNC_TEXT.ToString() == "电机出线端子排",
            "empty FUNC_TEXT on existing TDEF is populated when second call supplies a non-empty description");
        Check(tM1.ArticleReferences.Single().PartNr == "PXC.3031212",
            "second FinalizeTerminalStrip still hydrates terminal parts cleanly");

        // Parameter validation
        ExpectThrows<ArgumentNullException>(() => D.FinalizeTerminalStrip(null, "=L+c-X1", new[] { tL1 }), "null page");
        ExpectThrows<ArgumentException>(() => D.FinalizeTerminalStrip(page, "   ", new[] { tL1 }), "empty stripTag");
        ExpectThrows<ArgumentNullException>(() => D.FinalizeTerminalStrip(page, "=L+c-X1", null), "null terminals");
        ExpectThrows<ArgumentException>(() => D.FinalizeTerminalStrip(page, "=L+c-X1", new Terminal[0]), "empty terminals");
        var foreign = new Terminal { Page = otherPage, Name = "=LINE01+c01-20XT1:1" };
        ExpectThrows<ArgumentException>(() => D.FinalizeTerminalStrip(page, "=L+c-X1", new[] { foreign }), "foreign page terminal");
    }

    static void TestAddFieldLocationBox()
    {
        var project = new Project();
        var page = new Page { Project = project, Name = "=LINE01+c01/150" };
        project.PagesList.Add(page);

        var box = D.AddFieldLocationBox(page, "=LINE01", "+f01", new PointD(116, 196), new PointD(295, 254), "操作站按钮");
        Check(box.Name == "=LINE01+f01" && box.VisibleName == "+f01", "location box full and visible names");
        Check(box.PropertyPlacements.Length == 1 && box.PropertyPlacements[0].DisplayedProperty.AsInt == 20010,
            "exactly one +f01 property placement");
        var border = box.GetGraphics() as G.GraphicalPlacement;
        Check(border != null && border.Pen.ColorId == 4 && border.Pen.StyleId == 1, "cyan (4) dashed (1) border pen");
        Check(page.ZoneLabels.Count(t => t.Contents.ToString() == "操作站按钮") == 1, "exactly one Chinese caption label");

        // Parameter validation
        ExpectThrows<ArgumentNullException>(() => D.AddFieldLocationBox(null, "LINE01", "f01", new PointD(0, 0), new PointD(10, 10), "cap"), "null page");
        ExpectThrows<ArgumentException>(() => D.AddFieldLocationBox(page, "", "f01", new PointD(0, 0), new PointD(10, 10), "cap"), "empty plant");
        ExpectThrows<ArgumentException>(() => D.AddFieldLocationBox(page, "LINE01", "+", new PointD(0, 0), new PointD(10, 10), "cap"), "empty location");
        ExpectThrows<ArgumentException>(() => D.AddFieldLocationBox(page, "LINE01", "f01", new PointD(50, 50), new PointD(10, 10), "cap"), "invalid area");
    }

    static void TestFinishProjectPipelineAndValidation()
    {
        var project = new Project();
        var otherProject = new Project();
        var page = new Page { Project = project, Name = "=LINE01+c01/10" };
        var foreignPage = new Page { Project = otherProject, Name = "=OTHER+c01/10" };
        project.PagesList.Add(page);
        otherProject.PagesList.Add(foreignPage);

        // Parameter validation
        ExpectThrows<ArgumentNullException>(() => D.FinishProject(null), "null project");
        ExpectThrows<ArgumentException>(() => D.FinishProject(new Project { IsValid = false }), "invalid project");
        ExpectThrows<InvalidOperationException>(() => D.FinishProject(new Project { IsReadOnly = true }), "readonly project");
        ExpectThrows<ArgumentException>(() => D.FinishProject(project, new D.FinishProjectOptions { NormalizeScopePage = foreignPage }),
            "foreign NormalizeScopePage");
        ExpectThrows<ArgumentException>(() => D.FinishProject(project, new D.FinishProjectOptions { LocationPrefixPages = new[] { foreignPage } }),
            "foreign LocationPrefixPages");
        ExpectThrows<ArgumentException>(() => D.FinishProject(project, new D.FinishProjectOptions { LocationPrefixPages = new Page[] { null } }),
            "null page in LocationPrefixPages");

        // End-to-end 4-step pipeline order: Generate -> ApplyPendingCableCrossings -> ApplyLocationPrefix -> NormalizeWireLabelsAndColors
        var userCores = new K.CableCoreMap();
        var strandCdp = new ConnectionDefinitionPoint { Page = page, Location = new PointD(50, 50), Name = "=LINE01+c01-50W1" };
        page.AddPlacement(strandCdp);
        userCores.Add(strandCdp, "7");

        D.AddCableWithCores(page, new D.CableCrossingSpec
        {
            FullTag = "=LINE01+c01-105W1",
            Start = new PointD(120, 97.6),
            End = new PointD(120, 102.4),
            IsMain = true,
            CableType = "IE TP Cat 6A",
            WireCount = 8,
            Crossings = new List<D.CableCoreCrossing> { new D.CableCoreCrossing(new PointD(120, 100), "ETH") }
        });

        // Simulate EPLAN generating the native CDP inside Generate().Connections!
        project.OnGenerateConnections = (p, all) =>
        {
            page.AddPlacement(new ConnectionDefinitionPoint { Location = new PointD(120, 100), Name = "" });
        };

        D.FinishProject(project, new D.FinishProjectOptions { CableCores = userCores });

        // Verify exact execution sequence
        Check(project.CallLog.Count == 5, "expected 5 log entries, got: " + String.Join(", ", project.CallLog.ToArray()));
        Check(project.CallLog[0] == "Generate.Connections:True", "step 1 Generate.Connections");
        Check(project.CallLog[1] == "ApplyLocationPrefixToVisibleNames:1", "step 3 ApplyLocationPrefix");
        Check(project.CallLog[2] == "NormalizeWireLabelsAndColors:1", "step 4 NormalizeWireLabelsAndColors");
        Check(project.CallLog[3] == "CableCoreMap.Reapply:1", "step 4a user CableCoreMap reapplied");
        Check(project.CallLog[4] == "CableCoreMap.Reapply:1", "step 4b default DSL CableCoreMap reapplied");

        // Verify step 2 actually bound the CDP created during step 1!
        var ethCdp = page.Functions.OfType<ConnectionDefinitionPoint>().Single(c => Math.Abs(c.Location.X - 120) < 0.01);
        Check(ethCdp.Name == "=LINE01+c01-105W1" && !ethCdp.IsMainFunction && (string)ethCdp.Properties.CONNECTION_WIRENUMBER == "ETH",
            "step 2 bound the generated CDP before normalization");

        // Verify ProtectCableCoreConnections preserves composite cable core ("6:BK") and clears conflicting upstream net color ("BU")
        // on shared non-cable CDPs so downstream Generate.Connections(project, true) never creates cableCoreOverrides!
        var compProj = new Project();
        var compPage20 = new Page { Project = compProj, Name = "=LINE01+c01/20" };
        var compPage50 = new Page { Project = compProj, Name = "=LINE01+c01/50" };
        compProj.PagesList.Add(compPage20);
        compProj.PagesList.Add(compPage50);
        var upstream0vCdp = new ConnectionDefinitionPoint { Page = compPage20, Location = new PointD(104, 107), Name = "=+" };
        upstream0vCdp.Properties.CONNECTION_DESIGNATION = "0V0101";
        upstream0vCdp.Properties.CONNECTION_WIRENUMBER = "BU";
        upstream0vCdp.Properties.CDP_CON_WIRENUMBER = "BU";
        compPage20.AddPlacement(upstream0vCdp);
        var cable50W1Cdp = new ConnectionDefinitionPoint { Page = compPage50, Location = new PointD(44, 146), Name = "=LINE01+c01-50W1" };
        cable50W1Cdp.Properties.CONNECTION_WIRENUMBER = "6:BK";
        compPage50.AddPlacement(cable50W1Cdp);
        var compositeConn = new Connection
        {
            KindOfWire = "Cable",
            CableDefinitionLine = new Cable { Name = "=LINE01+c01-50W1" }
        };
        compositeConn.Properties.CONNECTION_WIRENUMBER = "BU";
        compositeConn.DefPoints.Add(upstream0vCdp);
        compositeConn.DefPoints.Add(cable50W1Cdp);
        var indiv0vConn = new Connection { KindOfWire = "IndividualConnection" };
        indiv0vConn.Properties.CONNECTION_WIRENUMBER = "BU";
        indiv0vConn.DefPoints.Add(upstream0vCdp);
        compProj.ConnectionsList.Add(compositeConn);
        compProj.ConnectionsList.Add(indiv0vConn);

        D.FinishProject(compProj);
        Check((string)compositeConn.Properties.CONNECTION_WIRENUMBER == "6:BK",
            "FinishProject must preserve cable core '6:BK' on composite cable connection (got '" + compositeConn.Properties.CONNECTION_WIRENUMBER + "')");
        Check((string)upstream0vCdp.Properties.CONNECTION_WIRENUMBER == "" &&
              (string)upstream0vCdp.Properties.CDP_CON_WIRENUMBER == "",
            "FinishProject must clear conflicting 'BU' stamp on shared upstream CDP so Generate.Connections never overrides cable core");
        Check((string)upstream0vCdp.Properties.CONNECTION_DESIGNATION == "0V0101",
            "upstream CDP wire designation '0V0101' must remain intact");
        Check((string)indiv0vConn.Properties.CONNECTION_WIRENUMBER == "BU",
            "individual non-cable 0V0101 connection must keep its 'BU' wire color");

        // Verify FinishProject clears keyed pending cable crossings in finally even when an exception is thrown!
        string sharedPath = Path.Combine(Path.GetTempPath(), "sim_finish_finally_" + Guid.NewGuid().ToString("N") + ".elk");
        var failingProj = new Project { ProjectLinkFilePath = sharedPath };
        var failingPage = new Page { Project = failingProj, Name = "=ERR+c01/10" };
        failingProj.PagesList.Add(failingPage);
        D.AddCableWithCores(failingPage, new D.CableCrossingSpec
        {
            FullTag = "=ERR+c01-10W1",
            Start = new PointD(100, 120),
            End = new PointD(120, 120),
            IsMain = true,
            CableType = "3G1.5",
            WireCount = 3,
            Crossings = new List<D.CableCoreCrossing> { new D.CableCoreCrossing(new PointD(110, 120), "BN") }
        });
        ExpectThrows<InvalidDataException>(() => D.FinishProject(failingProj),
            "missing CDP inside FinishProject must throw InvalidDataException");
        var reopenedSamePath = new Project { ProjectLinkFilePath = sharedPath };
        Check(D.ApplyPendingCableCrossings(reopenedSamePath) == 0,
            "FinishProject finally block must clear static keyed pending crossings after failure");
    }

    static void TestV270UniversalSwitchGenerality()
    {
        // 1. Cross-brand power short prevention: Moxa/Phoenix numeric pins 1(V1+)/2(V1-)/3(FE) must NEVER map PE -> pin 1!
        string moxaMacro = Path.Combine(Path.GetTempPath(), "sim_moxa_num_" + Guid.NewGuid().ToString("N") + ".ema");
        File.WriteAllText(moxaMacro, "stub");
        try
        {
            WindowMacro.SimulatedMacros[moxaMacro] = (p, origin, v) =>
            {
                p.AddPlacement(new BoxedDevice
                {
                    Name = "MOXA_SW",
                    IsMainFunction = true,
                    Location = origin,
                    Bounds = new[] { origin, new PointD(origin.X + 56, origin.Y + 120) },
                    SymbolVariant = new SymbolVariant { SymbolName = "DC" }
                });
                // Non-Siemens DCP network ports (GE1, SFP1, Gi0/1, PORT 1)
                string[] dcpPorts = { "GE1", "SFP1", "Gi0/1", "PORT 1" };
                for (int i = 0; i < dcpPorts.Length; i++)
                {
                    p.AddPlacement(new Function
                    {
                        Name = "MOXA_SW",
                        IsMainFunction = false,
                        Location = new PointD(origin.X + 56, origin.Y + 96 - i * 20),
                        SymbolVariant = new SymbolVariant { SymbolName = "DCP" },
                        Pins = new[] { new PinBase { Name = dcpPorts[i], Location = new PointD(0, 0), Direction = PinBase.Directions.Right } }
                    });
                }
                // Numeric pins 1/2/3 WITHOUT Siemens/X80 metadata (1 = V1+ on Moxa!)
                for (int i = 0; i < 3; i++)
                {
                    p.AddPlacement(new Function
                    {
                        Name = "MOXA_SW",
                        IsMainFunction = false,
                        Location = new PointD(origin.X + 12 + i * 16, origin.Y),
                        SymbolVariant = new SymbolVariant { SymbolName = "DCP" },
                        Pins = new[] { new PinBase { Name = (i + 1).ToString(), Location = new PointD(0, 0), Direction = PinBase.Directions.Down } }
                    });
                }
            };

            var pm = new Project();
            // Also verify empty VariantNr + MacroDirectory path resolution!
            var artMoxa = new Article { PartNr = "MOXA.EDS-208A", VariantNr = "" };
            artMoxa.Properties.ARTICLE_MACRO = Path.GetFileName(moxaMacro);
            artMoxa.Properties.ARTICLE_TYPENR = "EDS-208A";
            pm.ArticlesList.Add(artMoxa);
            var netM = new Page { Project = pm, Name = "=LINE04+c01/105" };
            pm.PagesList.Add(netM);

            // Requesting PE on Moxa numeric pin 1/2/3 MUST NOT silently map PE -> pin 1 (would short PE to V1+!)
            var badCfg = new D.SwitchTopologyConfig
            {
                SwitchTag = "=LINE04+c01-105SW1",
                SwitchPartNumber = "MOXA.EDS-208A",
                SwitchModelCaption = "EDS-208A",
                MacroDirectory = Path.GetDirectoryName(moxaMacro),
                AllowProceduralFallback = false,
                PowerFeeds = new List<D.SwitchPowerFeedSpec>
                {
                    new D.SwitchPowerFeedSpec { PinName = "PE", NetName = "PE" },
                    new D.SwitchPowerFeedSpec { PinName = "M", NetName = "0V01" },
                    new D.SwitchPowerFeedSpec { PinName = "L+", NetName = "24V01" }
                },
                Links = new List<D.SwitchStationLinkSpec>
                {
                    new D.SwitchStationLinkSpec { SwitchPort = "GE1", PeerTag = "=LINE04+c01-PLC1", PeerPort = "X1" }
                }
            };
            ExpectThrows<InvalidOperationException>(() => D.AddEthernetSwitchTopology(netM, badCfg),
                "non-Siemens numeric 1/2/3 must refuse blind PE->1 aliasing");

            // Requesting exact numeric pins or DCP ports GE1/SFP1/Gi0/1/PORT 1 succeeds cleanly via MacroDirectory + empty VariantNr!
            var okCfg = new D.SwitchTopologyConfig
            {
                SwitchTag = "=LINE04+c01-105SW1",
                SwitchPartNumber = "MOXA.EDS-208A",
                SwitchModelCaption = "EDS-208A",
                MacroDirectory = Path.GetDirectoryName(moxaMacro),
                AllowProceduralFallback = false,
                PowerFeeds = new List<D.SwitchPowerFeedSpec>
                {
                    new D.SwitchPowerFeedSpec { PinName = "1", RoleLabel = "V1+", NetName = "24V01" },
                    new D.SwitchPowerFeedSpec { PinName = "2", RoleLabel = "V1-", NetName = "0V01" },
                    new D.SwitchPowerFeedSpec { PinName = "3", RoleLabel = "FE", NetName = "PE" }
                },
                Links = new List<D.SwitchStationLinkSpec>
                {
                    new D.SwitchStationLinkSpec { SwitchPort = "GE1", PeerTag = "=LINE04+c01-700HMI1", PeerDescription = "10寸触摸屏 MTP1000 Unified Comfort", PeerPort = "X1", IpAddress = "192.168.10.10" },
                    new D.SwitchStationLinkSpec { SwitchPort = "SFP1", PeerTag = "=LINE04+f01-105IO1", PeerDescription = "分布式IO站", PeerPort = "X1", IpAddress = "192.168.10.20" },
                    new D.SwitchStationLinkSpec { SwitchPort = "Gi0/1", PeerTag = "=LINE04+f01-105CAM1", PeerDescription = "视觉相机", PeerPort = "ETH1", IpAddress = "192.168.10.30" },
                    new D.SwitchStationLinkSpec { SwitchPort = "PORT 1", PeerTag = "=LINE04+f01-105ROB1", PeerDescription = "工业机器人", PeerPort = "LAN1", IpAddress = "192.168.10.40" }
                }
            };
            var resMoxa = D.AddEthernetSwitchTopology(netM, okCfg);
            Check(resMoxa.Cables.Count == 4, "all 4 non-Siemens DCP network ports (GE1/SFP1/Gi0/1/PORT 1) routed");
            // Verify R05 card header does NOT duplicate [+c01] +c01- and stays inside card width!
            Check(!netM.ZoneLabels.Any(t => t.Contents.ToString().Contains("[+c01] +c01-")),
                "R05 card header must never duplicate [+c01] +c01-");
            var hmiBox = netM.Functions.OfType<BoxedDevice>().Single(b => b.Name == "=LINE04+c01-700HMI1");
            double hmiRight = hmiBox.Bounds.Max(pt => pt.X);
            var hmiLabels = netM.ZoneLabels.Where(t => t.Location.X >= hmiBox.Bounds.Min(pt => pt.X) &&
                t.Location.X <= hmiRight && t.Location.Y >= hmiBox.Bounds.Min(pt => pt.Y) &&
                t.Location.Y <= hmiBox.Bounds.Max(pt => pt.Y)).ToArray();
            Check(hmiLabels.Length >= 2, "HMI card labels present");
            foreach (var lbl in hmiLabels)
            {
                string s = lbl.Contents.ToString();
                double estW = 0.0;
                for (int i = 0; i < s.Length; i++) estW += s[i] > 0x7F ? lbl.Height * 1.45 : lbl.Height * 0.80;
                Check(lbl.Location.X + estW <= hmiRight + 0.5,
                    "R05 card text must not overflow right card border: '" + s + "'");
            }
            // Verify unilateral corridor width is capped <= 96 mm!
            var swMoxaHost = netM.Functions.OfType<BoxedDevice>().Single(b => b.Name == okCfg.SwitchTag);
            double swMoxaRight = swMoxaHost.Bounds.Max(pt => pt.X);
            double hmiLeft = hmiBox.Bounds.Min(pt => pt.X);
            Check(hmiLeft - swMoxaRight <= 96.5,
                "unilateral corridor width must be capped <= 96 mm (got " + (hmiLeft - swMoxaRight) + ")");
        }
        finally
        {
            WindowMacro.SimulatedMacros.Remove(moxaMacro);
            if (File.Exists(moxaMacro)) File.Delete(moxaMacro);
        }

        // 2. Redundant power aliases (L1+/M1/L2+/M2 -> V1+/V1-/V2+/V2-, AC L/N) + data-driven PowerStripLabel + width cap <= 96 mm!
        var pProc = new Project();
        var netProc = new Page { Project = pProc, Name = "=LINE05+c01/105" };
        var ovProc = new Page { Project = pProc, Name = "=LINE05+c01/150" };
        pProc.PagesList.Add(netProc);
        pProc.PagesList.Add(ovProc);
        var procCfg = new D.SwitchTopologyConfig
        {
            SwitchTag = "=LINE05+c01-105SW1",
            SwitchModelCaption = "MOXA EDS-408A",
            SwitchPartNumber = "MOXA.EDS-408A",
            AllowProceduralFallback = true,
            FallbackPowerDirection = PinBase.Directions.Down,
            FallbackPortDistribution = D.SwitchPortDistribution.RightOnly,
            PowerStripLabel = "PWR1/2 · DC 24V",
            PowerFeeds = new List<D.SwitchPowerFeedSpec>
            {
                new D.SwitchPowerFeedSpec { PinName = "V1+", NetName = "24V01" },
                new D.SwitchPowerFeedSpec { PinName = "V1-", NetName = "0V01" },
                new D.SwitchPowerFeedSpec { PinName = "V2+", NetName = "24V02" },
                new D.SwitchPowerFeedSpec { PinName = "V2-", NetName = "0V02" },
                new D.SwitchPowerFeedSpec { PinName = "FE", NetName = "PE" }
            },
            Links = Enumerable.Range(1, 16).Select(i => new D.SwitchStationLinkSpec
            {
                SwitchPort = "P" + i,
                PeerTag = "=LINE05+f01-STN" + i,
                PeerDescription = "现场高密度工业以太网测试从站设备名称" + i,
                PeerPort = "X1",
                IpAddress = "192.168.50." + (10 + i),
                CableTag = "=LINE05+c01-105W" + i,
                OverviewPage = ovProc
            }).ToList()
        };
        var res16 = D.AddEthernetSwitchTopology(netProc, procCfg);
        Check(res16.Cables.Count == 16, "16-port unilateral switch must route all 16 ports without vertical overflow crash");
        var swProcHost = netProc.Functions.OfType<BoxedDevice>().Single(b => b.Name == procCfg.SwitchTag);
        double swProcW = swProcHost.Bounds.Max(pt => pt.X) - swProcHost.Bounds.Min(pt => pt.X);
        Check(swProcW <= 96.01, "procedural switch box width must be capped <= 96 mm (got " + swProcW + ")");
        Check(netProc.ZoneLabels.Any(t => t.Contents.ToString() == "PWR1/2 · DC 24V") &&
              !netProc.ZoneLabels.Any(t => t.Contents.ToString().Contains("X80")),
            "non-Siemens procedural switch must use data-driven PowerStripLabel, not hardcoded X80");
        // Verify all 16 overview ports are clamped strictly inside overview page bounds (Y > 0)!
        var ovPorts = ovProc.Functions.OfType<BusTerminal>().ToArray();
        Check(ovPorts.Length == 16 && ovPorts.All(op => op.Location.Y >= 38.0 && op.Location.Y <= 281.0 &&
            op.Location.X >= 16.0 && op.Location.X <= 404.0),
            "all 16 FindOverviewPoint ports must be clamped strictly inside overview working bounds");

        // 3. Redundant power aliases (L1+/M1/L2+/M2 -> V1+/V1-/V2+/V2-, AC L/N -> L/N) & compact 16-port faceplate de-collision!
        string redMacro = Path.Combine(Path.GetTempPath(), "sim_red_16p_" + Guid.NewGuid().ToString("N") + ".ema");
        File.WriteAllText(redMacro, "stub");
        try
        {
            WindowMacro.SimulatedMacros[redMacro] = (p, origin, v) =>
            {
                p.AddPlacement(new BoxedDevice
                {
                    Name = "RED_SW",
                    IsMainFunction = true,
                    Location = origin,
                    Bounds = new[] { origin, new PointD(origin.X + 52, origin.Y + 68) },
                    SymbolVariant = new SymbolVariant { SymbolName = "DC" }
                });
                string[] redPins = { "V1+", "V1-", "V2+", "V2-", "FE" };
                for (int i = 0; i < redPins.Length; i++)
                {
                    p.AddPlacement(new Function
                    {
                        Name = "RED_SW",
                        IsMainFunction = false,
                        Location = new PointD(origin.X + 6 + i * 10, origin.Y),
                        SymbolVariant = new SymbolVariant { SymbolName = "DCP" },
                        Pins = new[] { new PinBase { Name = redPins[i], Location = new PointD(0, 0), Direction = PinBase.Directions.Down } }
                    });
                }
            };
            var pRed = new Project();
            var artRed = new Article { PartNr = "HIR.RS20-1600", VariantNr = "0" };
            artRed.Properties.ARTICLE_MACRO = redMacro;
            pRed.ArticlesList.Add(artRed);
            var netRed = new Page { Project = pRed, Name = "=LINE06+c01/105" };
            pRed.PagesList.Add(netRed);
            var redCfg = new D.SwitchTopologyConfig
            {
                SwitchTag = "=LINE06+c01-105SW1",
                SwitchPartNumber = "HIR.RS20-1600",
                AllowProceduralFallback = false,
                PowerFeeds = new List<D.SwitchPowerFeedSpec>
                {
                    new D.SwitchPowerFeedSpec { PinName = "L1+", NetName = "24V01" },
                    new D.SwitchPowerFeedSpec { PinName = "M1", NetName = "0V01" },
                    new D.SwitchPowerFeedSpec { PinName = "L2+", NetName = "24V02" },
                    new D.SwitchPowerFeedSpec { PinName = "M2", NetName = "0V02" },
                    new D.SwitchPowerFeedSpec { PinName = "PE", NetName = "PE" }
                },
                Links = Enumerable.Range(1, 16).Select(i => new D.SwitchStationLinkSpec
                {
                    SwitchPort = "P" + i,
                    PeerTag = "=LINE06+f01-DEV" + i,
                    PeerPort = "X1",
                    IpAddress = "192.168.60." + (10 + i)
                }).ToList()
            };
            var resRed = D.AddEthernetSwitchTopology(netRed, redCfg);
            Check(resRed.Cables.Count == 16 && resRed.Interruptions.Count == 5,
                "redundant L1+/M1/L2+/M2/PE aliases with VariantNr=0 and compact 68mm 16-port faceplate must succeed");
        }
        finally
        {
            WindowMacro.SimulatedMacros.Remove(redMacro);
            if (File.Exists(redMacro)) File.Delete(redMacro);
        }
    }

    public static int Main(string[] args)
    {
        try
        {
            string target = args.Length > 0 ? args[0] : "all";
            if (target == "all" || target == "siemens") TestSiemensBilateralBottomPower();
            if (target == "all" || target == "phoenix") TestPhoenixUnilateralRightTopPower();
            if (target == "all" || target == "left_side") TestUnilateralLeftAndSidePower();
            if (target == "all" || target == "switch_e2e") TestAddEthernetSwitchTopologyEndToEnd();
            if (target == "all" || target == "v270_switch") TestV270UniversalSwitchGenerality();
            if (target == "all" || target == "cables") TestCableCrossingsMissingAndFullBinding();
            if (target == "all" || target == "terminals") TestFinalizeTerminalStrip();
            if (target == "all" || target == "locbox") TestAddFieldLocationBox();
            if (target == "all" || target == "finish") TestFinishProjectPipelineAndValidation();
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


class NetworkFinishHygieneTests(unittest.TestCase):
    def test_brand_agnostic_and_csharp5_hygiene(self):
        code = SOURCE.read_text(encoding="utf-8")
        # Zero hardcoded Siemens XB008 coordinates, part numbers, or local paths.
        for forbidden in ("198,222", "198, 222", "223,222", "223, 222", "188,248",
                          "XB008", "6GK5008"):
            self.assertNotIn(forbidden, code, f"Forbidden hardcoded literal found: {forbidden}")
        self.assertNotRegex(code, r"(?i)(?<![a-z])[a-z]:[\\/]")
        # Zero C# 6+ syntax constructs.
        self.assertNotRegex(code, r'\$"')
        self.assertNotRegex(code, r'\?\.')
        self.assertNotRegex(code, r'\bnameof\s*\(')
        self.assertNotRegex(code, r'\bout\s+var\b')
        # Zero bare catch (Exception) in ResolveProjectStateKey or elsewhere.
        self.assertNotRegex(code, r'\bcatch\s*\(\s*Exception\b')

    def test_private_helpers_isolated_in_network_finish_core(self):
        code = SOURCE.read_text(encoding="utf-8")
        core_marker = "private static class NetworkFinishCore"
        self.assertIn(core_marker, code)
        before_core = code[:code.index(core_marker)]
        # No private methods or fields directly on EplanSchematicDsl outside NetworkFinishCore.
        self.assertNotRegex(before_core, r'^\s+private\s+static\s+(?!class\s+NetworkFinishCore\b)', re.M)


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class NetworkAndFinishRuntimeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.workdir = Path(tmp.name)
        harness = cls.workdir / "NetworkFinishSmoke.cs"
        harness.write_text(STUBS_AND_HARNESS, encoding="utf-8")
        cls.exe = cls.workdir / "NetworkFinishSmoke.exe"
        cmd = [
            str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001",
            "/target:exe", f"/out:{cls.exe}",
            "/reference:System.Web.Extensions.dll",
            str(SOURCE), str(KIT / "CableTerminalRules.cs"), str(harness),
        ]
        res = subprocess.run(cmd, capture_output=True, text=True, errors="replace", timeout=60)
        if res.returncode != 0:
            raise AssertionError("Failed to compile offline runtime test harness:\n" + res.stdout + res.stderr)

    def run_case(self, name):
        res = subprocess.run([str(self.exe), name], capture_output=True, text=True, errors="replace", timeout=30)
        self.assertEqual(res.returncode, 0, f"Case '{name}' failed:\n{res.stdout}\n{res.stderr}")
        self.assertIn(f"OK:{name}", res.stdout)

    def test_siemens_bilateral_bottom_power_layout(self):
        self.run_case("siemens")

    def test_phoenix_unilateral_right_top_power_layout(self):
        self.run_case("phoenix")

    def test_unilateral_left_and_side_power_directions(self):
        self.run_case("left_side")

    def test_add_ethernet_switch_topology_vector_and_overview(self):
        self.run_case("switch_e2e")

    def test_v270_universal_switch_generality(self):
        self.run_case("v270_switch")

    def test_cable_crossings_missing_error_and_full_binding(self):
        self.run_case("cables")

    def test_finalize_terminal_strip_roles_and_validation(self):
        self.run_case("terminals")

    def test_add_field_location_box_cyan_dashed_and_validation(self):
        self.run_case("locbox")

    def test_finish_project_pipeline_and_validation(self):
        self.run_case("finish")


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and .NET Framework C# compiler")
class ApiKitNetworkFinishBuildTests(unittest.TestCase):
    def test_compile_kit_against_eplan_2025_and_2027(self):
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

                    # Also verify zero warnings across the entire API kit with strict /warnaserror+.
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

                    # Compile a strict /langversion:5 /warnaserror+ contract consumer against the built DLL.
                    contract = out_dir / "NetworkFinishContract.cs"
                    contract.write_text(
                        "using System.Collections.Generic;\n"
                        "using Eplan.EplApi.Base;\n"
                        "using Eplan.EplApi.DataModel;\n"
                        "using Eplan.EplApi.DataModel.EObjects;\n"
                        "using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
                        "public static class NetworkFinishContract {\n"
                        "    public static D.PlannedSwitchLayout Plan(D.SwitchGeometrySnapshot g, "
                        "IList<D.SwitchStationLinkSpec> l, IList<D.SwitchPowerFeedSpec> p) {\n"
                        "        return D.PlanSwitchTopologyLayout(g, l, p, 16, 40, 404, 280);\n"
                        "    }\n"
                        "    public static D.CircuitBlockResult Switch(Page page, D.SwitchTopologyConfig cfg) {\n"
                        "        cfg.AllowProceduralFallback = false;\n"
                        "        cfg.UseR05CardStyle = true;\n"
                        "        return D.AddEthernetSwitchTopology(page, cfg);\n"
                        "    }\n"
                        "    public static Cable Cable(Page page, D.CableCrossingSpec spec) {\n"
                        "        return D.AddCableWithCores(page, spec);\n"
                        "    }\n"
                        "    public static int Bind(Project project) {\n"
                        "        return D.ApplyPendingCableCrossings(project);\n"
                        "    }\n"
                        "    public static TerminalStrip Strip(Page page, string tag, IEnumerable<Terminal> t) {\n"
                        "        return D.FinalizeTerminalStrip(page, tag, t, \"F\", \"N\", \"PE\");\n"
                        "    }\n"
                        "    public static LocationBox Field(Page page) {\n"
                        "        return D.AddFieldLocationBox(page, \"P\", \"f01\", new PointD(0, 0), new PointD(10, 10), \"Box\");\n"
                        "    }\n"
                        "    public static void Finish(Project project, D.FinishProjectOptions opts) {\n"
                        "        D.FinishProject(project, opts);\n"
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
