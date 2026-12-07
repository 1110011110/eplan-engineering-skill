"""Verify PLC rack hardware, multi-cabinet network backbone, and /1-/2 overview DSL constructors."""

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
SOURCE = KIT / "EplanSchematicDsl.RackBackboneAndOverviewBuilder.cs"
NETWORK_SOURCE = KIT / "EplanSchematicDsl.NetworkAndFinish.cs"
DXF_SOURCE = KIT / "EplanApiToolkit.Dxf.cs"
CABLE_RULES_SOURCE = KIT / "CableTerminalRules.cs"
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
        public enum DocumentType { Undefined, Circuit, Overview, PanelLayout, Topology, Graphics, TitlePage }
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
        public G.GraphicalPlacement BorderGraphics;

        public virtual void AddArticleReference(string partNr, string variant, int count)
        {
            ArticleReferenceList.Add(new ArticleReference { PartNr = partNr, VariantNr = variant, Count = count });
        }

        public void RemoveArticleReference(ArticleReference reference)
        {
            ArticleReferenceList.Remove(reference);
        }

        public virtual Placement GetGraphics() { return BorderGraphics; }
    }

    public class Connection
    {
        public bool IsValid = true;
        public readonly List<ConnectionDefinitionPoint> DefPoints = new List<ConnectionDefinitionPoint>();
        public ConnectionDefinitionPoint[] ConnectionDefPoints { get { return DefPoints.ToArray(); } }
    }

    public class PagePropertyList
    {
        public string PAGE_COUNTER;
        public string DESIGNATION_PLANT;
        public string DESIGNATION_LOCATION;
    }

    public class PageProperties
    {
        public MultiLangString PAGE_NOMINATIOMN;
        public string PAGE_FORMPLOT;
        public double PAGE_SCALE = 1.0;
    }

    public class Page
    {
        public bool IsValid = true;
        public Project Project { get; set; }
        public string Name { get; set; }
        public string Plant { get; set; }
        public string Location { get; set; }
        public string Counter { get; set; }
        public DocumentTypeManager.DocumentType PageType = DocumentTypeManager.DocumentType.Circuit;
        public readonly PageProperties Properties = new PageProperties();
        public double GridSize = 4.0;
        public PointD Size = new PointD(420.0, 297.0);
        public readonly List<Placement> AllPlacementsList = new List<Placement>();
        public readonly List<G.Text> ZoneLabels = new List<G.Text>();
        public Function[] Functions { get { return AllPlacementsList.OfType<Function>().Where(f => f.IsValid).ToArray(); } }
        public Placement[] AllPlacements { get { return AllPlacementsList.Where(p => p.IsValid).ToArray(); } }
        public Placement[] AllFirstLevelPlacements { get { return AllPlacementsList.Where(p => p.IsValid).ToArray(); } }

        public void Create(Project project, DocumentTypeManager.DocumentType type, PagePropertyList props)
        {
            Project = project;
            PageType = type;
            Plant = props.DESIGNATION_PLANT ?? "";
            Location = props.DESIGNATION_LOCATION ?? "";
            Counter = props.PAGE_COUNTER ?? "";
            Name = "=" + Plant + "+" + Location + "/" + Counter;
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
    public class Terminal : Function { public bool IsMainTerminal = true; }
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
            FunctionCategory = category; Group = group; Id = id;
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
            public enum RepresentationType { MultiLine = 1, SingleLine = 2, Overview = 3, ArticlePlacement = 6 }
            public enum NumerationMode { None = 0 }
        }
        public Enums.RepresentationType RepresentationType { get; private set; }
        public void Open(string path, Project project, Enums.RepresentationType type, int variant, bool flag)
        {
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
        public sbyte LineEndType;
        public Pen(short color, short style, double pattern, double width, sbyte endType)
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
            Bounds = new[]
            {
                new PointD(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y)),
                new PointD(Math.Max(start.X, end.X), Math.Max(start.Y, end.Y))
            };
            page.AddPlacement(this);
        }
    }

    public class Rectangle : GraphicalPlacement
    {
        public PointD BottomLeft, TopRight;
        public void Create(Page page) { page.AddPlacement(this); }
        public void SetArea(PointD bl, PointD tr)
        {
            BottomLeft = bl; TopRight = tr;
            Bounds = new[] { bl, tr };
        }
    }

    public class Arc : GraphicalPlacement
    {
        public PointD Center;
        public double Radius;
        public bool IsCircle;
        public void Create(Page page) { page.AddPlacement(this); }
        public void SetCircle(PointD center, double radius)
        {
            Center = center; Radius = radius; IsCircle = true;
            Bounds = new[]
            {
                new PointD(center.X - radius, center.Y - radius),
                new PointD(center.X + radius, center.Y + radius)
            };
        }
        public void SetArc(PointD center, double radius, double startAngle, double endAngle, bool clockwise)
        {
            Center = center; Radius = radius; IsCircle = false;
            Bounds = new[]
            {
                new PointD(center.X - radius, center.Y - radius),
                new PointD(center.X + radius, center.Y + radius)
            };
        }
    }

    public class PolyLine : GraphicalPlacement
    {
        public readonly List<PointD> Vertices = new List<PointD>();
        public bool Closed;
        public void Create(Page page) { page.AddPlacement(this); }
        public void SetPointAt(int index, ref PointD pt)
        {
            while (Vertices.Count <= index) Vertices.Add(new PointD(0, 0));
            Vertices[index] = pt;
            Bounds = new[]
            {
                new PointD(Vertices.Min(v => v.X), Vertices.Min(v => v.Y)),
                new PointD(Vertices.Max(v => v.X), Vertices.Max(v => v.Y))
            };
        }
        public void SetBulgeAt(int index, double bulge) { }
    }

    public class TextBase : GraphicalPlacement
    {
        public enum JustificationType
        {
            TopLeft, TopCenter, TopRight,
            MiddleLeft, MiddleCenter, MiddleRight,
            BottomLeft, BottomCenter, BottomRight
        }
        public MultiLangString Contents { get; set; }
        public double Height { get; set; }
        public double Rotation { get; set; }
        public short TextColorId { get; set; }
        public JustificationType Justification { get; set; }
    }

    public class Text : TextBase
    {
        public void Create(Page page, MultiLangString text, double height)
        {
            Contents = text;
            Height = height;
            page.AddPlacement(this);
        }
    }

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

    public static partial class EplanApiToolkit
    {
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

        public static IList<Placement> RenderDxfGeometry(Page page, IEnumerable<DxfEntity> entities, PointD offset, double scale)
        {
            if (!(scale > 0) || Double.IsInfinity(scale)) throw new ArgumentOutOfRangeException("scale");
            var result = new List<Placement>();
            foreach (var entity in entities)
            {
                var pts = entity.Points.Select(p => new PointD(offset.X + p.X * scale, offset.Y + p.Y * scale)).ToArray();
                G.GraphicalPlacement placement;
                switch (entity.Type.ToUpperInvariant())
                {
                    case "LINE":
                        var line = new G.Line();
                        line.Create(page, pts[0], pts[1]);
                        placement = line;
                        break;
                    case "CIRCLE":
                    case "ARC":
                        var arc = new G.Arc();
                        arc.Create(page);
                        if (String.Equals(entity.Type, "CIRCLE", StringComparison.OrdinalIgnoreCase))
                            arc.SetCircle(pts[0], entity.Radius * scale);
                        else
                            arc.SetArc(pts[0], entity.Radius * scale, entity.StartAngle, entity.EndAngle, false);
                        placement = arc;
                        break;
                    case "LWPOLYLINE":
                        var poly = new G.PolyLine();
                        poly.Create(page);
                        for (int i = 0; i < pts.Length; i++)
                        {
                            PointD p = pts[i];
                            poly.SetPointAt(i, ref p);
                        }
                        poly.Closed = entity.Closed;
                        placement = poly;
                        break;
                    case "TEXT":
                        var txt = new G.Text();
                        var ml = new MultiLangString();
                        ml.AddString(ISOCode.Language.L___, entity.Text);
                        txt.Create(page, ml, entity.TextHeight * scale);
                        txt.Location = pts[0];
                        txt.Bounds = new[] { pts[0], new PointD(pts[0].X + entity.TextHeight * scale, pts[0].Y + entity.TextHeight * scale) };
                        placement = txt;
                        break;
                    default:
                        throw new InvalidOperationException("Unknown DXF type: " + entity.Type);
                }
                placement.Pen = new G.Pen(entity.ColorId, 0, 1.0, entity.LineWidth, placement.Pen.LineEndType);
                result.Add(placement);
            }
            return result;
        }

        public sealed class CableCoreMap
        {
            public readonly Dictionary<string, string> Entries = new Dictionary<string, string>(StringComparer.Ordinal);
            public void Add(ConnectionDefinitionPoint point, string core)
            {
                if (String.IsNullOrWhiteSpace(core)) throw new ArgumentException("core");
                Entries[point.ObjectIdentifier.ToString()] = core;
                point.Properties.CONNECTION_WIRENUMBER = core;
            }
            public int Reapply(Project project) { return Entries.Count; }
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

        public static IList<G.Line> DashedLineC(Page page, PointD start, PointD end, short colorId,
            double width, double dash = 2.6, double gap = 1.6)
        {
            double dx = end.X - start.X, dy = end.Y - start.Y;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            var lines = new List<G.Line>();
            if (dist < 1e-6) return lines;
            for (double off = 0; off < dist; off += dash + gap)
            {
                double b = off / dist;
                double e = Math.Min(off + dash, dist) / dist;
                var line = new G.Line();
                line.Create(page, new PointD(start.X + dx * b, start.Y + dy * b),
                    new PointD(start.X + dx * e, start.Y + dy * e));
                line.Pen = new G.Pen(colorId, 1, 1.0, width, 0);
                lines.Add(line);
            }
            return lines;
        }

        public static IList<G.Line> DashedRectC(Page page, PointD first, PointD opposite, short colorId,
            double width, double dash = 3.0, double gap = 1.8)
        {
            var result = new List<G.Line>();
            var pts = new[] { first, new PointD(opposite.X, first.Y), opposite, new PointD(first.X, opposite.Y) };
            for (int i = 0; i < pts.Length; i++)
                result.AddRange(DashedLineC(page, pts[i], pts[(i + 1) % pts.Length], colorId, width, dash, gap));
            return result;
        }

        public static int ApplyLocationPrefixToVisibleNames(IEnumerable<Page> pages) { return pages.Count(); }

        public static int NormalizeWireLabelsAndColors(Project project, CableCoreMap cableCores, Page scope,
            Func<Connection, string> colorForIndividualWire, Func<Cable, bool> isNetworkCable)
        {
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

        public static Page CreatePage(Project project, string plant, string location, string counter, string title,
            DocumentTypeManager.DocumentType type = DocumentTypeManager.DocumentType.Circuit, string frame = null, double scale = 1)
        {
            var props = new PagePropertyList { PAGE_COUNTER = counter, DESIGNATION_PLANT = plant, DESIGNATION_LOCATION = location };
            var page = new Page();
            page.Create(project, type, props);
            if (!String.IsNullOrWhiteSpace(title)) page.Properties.PAGE_NOMINATIOMN = Localized(title);
            if (!String.IsNullOrWhiteSpace(frame)) page.Properties.PAGE_FORMPLOT = Path.GetFileNameWithoutExtension(frame);
            page.Properties.PAGE_SCALE = scale;
            return page;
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

        private static AnyPropertyId Property(int id) { return new AnyPropertyId { AsInt = id }; }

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
            var cdp = new ConnectionDefinitionPoint
            {
                Name = designation ?? "",
                Location = origin,
                SymbolVariant = new SymbolVariant { SymbolName = "CDP" }
            };
            cdp.Properties.CONNECTION_WIRENUMBER = designation ?? "";
            page.AddPlacement(cdp);
            return cdp;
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
            var strip = new TerminalStrip { Name = fullTag, Location = origin, SymbolVariant = new SymbolVariant { SymbolName = "TDEF" } };
            if (!String.IsNullOrWhiteSpace(description)) strip.Properties.FUNC_TEXT = Localized(description);
            page.AddPlacement(strip);
            return strip;
        }

        public static LocationBox AddLocationBox(Page page, string plant, string location, PointD bottomLeft, PointD topRight, string label = null)
        {
            var box = new LocationBox
            {
                Name = "=" + plant + "+" + location,
                Location = new PointD(bottomLeft.X, topRight.Y),
                Bounds = new[] { bottomLeft, topRight },
                BorderGraphics = new G.GraphicalPlacement { Pen = new G.Pen(0, 0, 1.0, 0.25, 0) },
                SymbolVariant = new SymbolVariant { SymbolName = "SC" }
            };
            page.AddPlacement(box);
            return box;
        }

        public static G.Text AddZoneLabel(Page page, string text, PointD anchor, double height = 1.6)
        {
            var label = new G.Text { Contents = Localized(text), Location = anchor, Height = height };
            page.ZoneLabels.Add(label);
            page.AddPlacement(label);
            return label;
        }
    }
}

public static class Harness
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception("ASSERTION FAILED: " + message);
    }

    private static void AssertThrows<TException>(Action action, string message) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        throw new Exception("EXPECTED " + typeof(TException).Name + " BUT SUCCEEDED: " + message);
    }

    public static int Main(string[] args)
    {
        try
        {
            string mode = args.Length > 0 ? args[0] : "all";
            string tempDir = args.Length > 1 ? args[1] : Path.GetTempPath();
            if (mode == "rack_build") RunRackBuild();
            else if (mode == "rack_validation") RunRackValidation();
            else if (mode == "network_build") RunNetworkBuild();
            else if (mode == "network_spill") RunNetworkSpillPagination();
            else if (mode == "network_validation") RunNetworkValidation();
            else if (mode == "overview_build") RunOverviewBuild(tempDir);
            else if (mode == "overview_r05_anti_overlap") RunOverviewR05AndAntiOverlap();
            else if (mode == "overview_partial") RunOverviewPartialModes(tempDir);
            else if (mode == "overview_validation") RunOverviewValidation(tempDir);
            else if (mode == "overview_counters_and_bounds") RunOverviewCountersAndBounds(tempDir);
            else throw new Exception("Unknown mode: " + mode);
            Console.WriteLine("PASS:" + mode);
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetType().Name + ": " + ex.Message);
            return 1;
        }
    }

    private static void RunRackBuild()
    {
        var project = new Project();
        var mainSlots = new List<D.RackSlotSpec>
        {
            new D.RackSlotSpec { SlotNumber = 0, ModuleTag = "-100A0", ModuleType = "PS", PartNumber = "SIM-PS-60W", Description = "系统电源 60W", SupplyNet = "1L+", ZeroNet = "1M", WidthWeight = 1.2, IsMainFunction = true },
            new D.RackSlotSpec { SlotNumber = 1, ModuleTag = "-100A1", ModuleType = "CPU", PartNumber = "SIM-CPU-1515", Description = "主控制器 CPU", SupplyNet = "1L+", ZeroNet = "1M", WidthWeight = 1.5, IsMainFunction = true },
            new D.RackSlotSpec { SlotNumber = 2, ModuleTag = "-150A1", ModuleType = "DI", PartNumber = "SIM-DI-16", Description = "数字量输入 16x24VDC", AddressRange = "I0.0–I1.7", BaseUnitKind = D.RackBaseUnitKind.LightNewPotentialGroup, BaseUnitPart = "BU-A0-LIGHT", SupplyNet = "2L+", ZeroNet = "2M", IsMainFunction = false }
        };
        for (int s = 3; s <= 11; s++)
        {
            mainSlots.Add(new D.RackSlotSpec
            {
                SlotNumber = s,
                ModuleTag = "-150A" + s.ToString(CultureInfo.InvariantCulture),
                ModuleType = s % 2 == 0 ? "DO" : "DI",
                PartNumber = s % 2 == 0 ? "SIM-DO-16" : "SIM-DI-16",
                Description = "I/O 模块 #" + s.ToString(CultureInfo.InvariantCulture),
                AddressRange = (s % 2 == 0 ? "Q" : "I") + (s * 2).ToString(CultureInfo.InvariantCulture) + ".0",
                BaseUnitKind = D.RackBaseUnitKind.DarkBridgedPotential,
                BaseUnitPart = "BU-A0-DARK",
                IsMainFunction = false
            });
        }
        mainSlots.Add(new D.RackSlotSpec { SlotNumber = 12, ModuleType = "Spare", Description = "预留槽位", IsSpare = true, WidthWeight = 0.8 });

        var rioSlots = new[]
        {
            new D.RackSlotSpec { SlotNumber = 0, ModuleTag = "-102A0", ModuleType = "IM", PartNumber = "SIM-IM-155", Description = "PROFINET 接口模块", SupplyNet = "3L+", ZeroNet = "3M", IsMainFunction = true },
            new D.RackSlotSpec { SlotNumber = 1, ModuleTag = "-160A1", ModuleType = "F-DI", PartNumber = "SIM-FDI-8", Description = "安全输入 8x24VDC", AddressRange = "I20.0–I20.7", BaseUnitKind = D.RackBaseUnitKind.LightNewPotentialGroup, BaseUnitPart = "BU-A0-LIGHT", SupplyNet = "4L+", ZeroNet = "4M", IsMainFunction = false },
            new D.RackSlotSpec { SlotNumber = 2, ModuleTag = "-160A2", ModuleType = "F-DO", PartNumber = "SIM-FDO-4", Description = "安全输出 4x24VDC", AddressRange = "Q20.0–Q20.3", BaseUnitKind = D.RackBaseUnitKind.DarkBridgedPotential, BaseUnitPart = "BU-A0-DARK", IsMainFunction = false },
            new D.RackSlotSpec { SlotNumber = 3, ModuleTag = "-102A3", ModuleType = "Server", PartNumber = "SIM-SERVER", Description = "终端服务器模块", WidthWeight = 0.6, IsMainFunction = true }
        };

        var cfg = new D.PlcRackHardwareConfig
        {
            Plant = "P1",
            Frame = "STANDARD_IEC_A4_LANDSCAPE",
            StartPageNumber = 100,
            MaxSlotsPerPage = 10,
            Stations = new[]
            {
                new D.PlcRackStationSpec
                {
                    StationName = "PLC-MAIN",
                    Location = "c01",
                    IpAddress = "192.0.2.10",
                    RackTitle = "主站 PLC 硬件机架总览",
                    Slots = mainSlots.ToArray(),
                    IncludeExpansionReserveSlot = true
                },
                new D.PlcRackStationSpec
                {
                    StationName = "RIO-LINE1",
                    Location = "c02",
                    IpAddress = "192.0.2.20",
                    RackTitle = "分柜远程 I/O 硬件总览",
                    Slots = rioSlots,
                    IncludeExpansionReserveSlot = true,
                    ExpansionNote = "远程 I/O 扩展预留"
                }
            }
        };

        var previewPlans = D.PlanPlcRackPages(cfg);
        Assert(previewPlans.Length == 3, "Expected 3 planned pages (2 for PLC-MAIN, 1 for RIO-LINE1), got " + previewPlans.Length);
        Assert(project.Pages.Length == 0, "PlanPlcRackPages must not mutate project.");

        var res = D.BuildPlcRackHardwarePages(project, cfg);
        Assert(res.Pages.Length == 3, "Expected 3 pages");
        Assert(res.PagePlans.Length == 3, "Expected 3 plans");
        Assert(res.PagePlans[0].PageNumber == 100 && !res.PagePlans[0].ContinuesFromPrevious, "Page 100 plan mismatch");
        Assert(res.PagePlans[1].PageNumber == 101 && res.PagePlans[1].ContinuesFromPrevious, "Page 101 continuation mismatch");
        Assert(res.PagePlans[2].PageNumber == 102 && !res.PagePlans[2].ContinuesFromPrevious && res.PagePlans[2].Location == "c02", "Page 102 plan mismatch");
        Assert(res.PagePlans[0].SlotNumbers.Length + res.PagePlans[1].SlotNumbers.Length == 13, "All 13 main station slots accounted for");

        // Non-spare module count: 12 on PLC-MAIN (slot 12 is spare) + 4 on RIO-LINE1 = 16
        Assert(res.ModuleFunctions.Length == 16, "Expected 16 module functions, got " + res.ModuleFunctions.Length);

        var cpuFunc = res.ModuleFunctions.Single(f => f.Name == "=P1+c01-100A1");
        Assert(cpuFunc.IsMainFunction, "CPU slot must be main function");
        Assert(cpuFunc.ArticleReferences.Length == 1 && cpuFunc.ArticleReferences[0].PartNr == "SIM-CPU-1515", "CPU article ref missing");
        Assert(cpuFunc.PropertyPlacements.Any(p => p.DisplayedProperty.AsInt == 20100 && p.DisplayedProperty.Index == 1), "CPU 20100[1] label missing");

        var diFunc = res.ModuleFunctions.Single(f => f.Name == "=P1+c01-150A1");
        Assert(!diFunc.IsMainFunction, "DI overview slot must be non-main");
        Assert(diFunc.ArticleReferences.Length == 0, "Non-main overview slot must not double-count ArticleReferences");
        Assert(diFunc.PropertyPlacements.Any(p => p.DisplayedProperty.AsInt == 20100 && p.DisplayedProperty.Index == 1), "Non-main overview slot still places 20100[1]");

        // Check IP, BU light/dark labels, and expansion reserve on final pages only
        Assert(res.Pages[0].ZoneLabels.Any(t => t.Contents.ToString().Contains("192.0.2.10")), "IP missing on page 100");
        Assert(res.Pages[0].ZoneLabels.Any(t => t.Contents.ToString().Contains("BU 浅色")), "Light BU label missing on page 100");
        Assert(res.Pages[0].ZoneLabels.Any(t => t.Contents.ToString().Contains("BU 深色")), "Dark BU label missing on page 100");
        Assert(!res.Pages[0].ZoneLabels.Any(t => t.Contents.ToString().Contains("I/O 扩展预留槽位")), "Non-final slice must not show expansion reserve");
        Assert(res.Pages[1].ZoneLabels.Any(t => t.Contents.ToString().Contains("I/O 扩展预留槽位")), "Final slice of PLC-MAIN must show expansion reserve");
        Assert(res.Pages[1].ZoneLabels.Any(t => t.Contents.ToString().Contains("← 接 /100")), "Continuation arrow missing on page 101");
        Assert(res.Pages[2].ZoneLabels.Any(t => t.Contents.ToString().Contains("远程 I/O 扩展预留")), "Custom expansion note missing on page 102");

        // Verify zero horizontal overlap between module boxes on every page and all inside working bounds
        foreach (var pg in res.Pages)
        {
            Assert(pg.PageType == DocumentTypeManager.DocumentType.Overview, "Default rack page type should be Overview");
            var boxes = pg.Functions.OfType<BoxedDevice>().OrderBy(b => b.Bounds[0].X).ToArray();
            for (int i = 0; i < boxes.Length; i++)
            {
                Assert(boxes[i].Bounds[0].X >= cfg.BottomLeft.X && boxes[i].Bounds[1].X <= cfg.TopRight.X, "Box X outside frame");
                Assert(boxes[i].Bounds[0].Y >= cfg.BottomLeft.Y && boxes[i].Bounds[1].Y <= cfg.TopRight.Y, "Box Y outside frame");
                if (i > 0)
                    Assert(boxes[i].Bounds[0].X > boxes[i - 1].Bounds[1].X, "Adjacent rack slot boxes overlap");
            }
        }
    }

    private static void RunRackValidation()
    {
        var project = new Project();
        Func<D.PlcRackHardwareConfig> validCfg = () => new D.PlcRackHardwareConfig
        {
            Plant = "P1",
            Stations = new[]
            {
                new D.PlcRackStationSpec
                {
                    StationName = "S1",
                    Location = "c01",
                    Slots = new[]
                    {
                        new D.RackSlotSpec { SlotNumber = 0, ModuleTag = "-100A0", ModuleType = "CPU", SupplyNet = "1L+" },
                        new D.RackSlotSpec { SlotNumber = 1, ModuleTag = "-100A1", ModuleType = "DI", BaseUnitKind = D.RackBaseUnitKind.LightNewPotentialGroup, SupplyNet = "2L+" }
                    }
                }
            }
        };

        AssertThrows<ArgumentNullException>(() => D.BuildPlcRackHardwarePages(null, validCfg()), "null project");
        AssertThrows<ArgumentNullException>(() => D.BuildPlcRackHardwarePages(project, null), "null config");

        var missingSupplyLightBu = validCfg();
        missingSupplyLightBu.Stations[0].Slots[1].SupplyNet = null;
        AssertThrows<ArgumentException>(() => D.BuildPlcRackHardwarePages(project, missingSupplyLightBu), "Light BU without SupplyNet");

        var missingSupplyCpu = validCfg();
        missingSupplyCpu.Stations[0].Slots[0].SupplyNet = "";
        AssertThrows<ArgumentException>(() => D.BuildPlcRackHardwarePages(project, missingSupplyCpu), "CPU without SupplyNet");

        var darkWithoutLight = validCfg();
        darkWithoutLight.Stations[0].Slots[1].BaseUnitKind = D.RackBaseUnitKind.DarkBridgedPotential;
        darkWithoutLight.Stations[0].Slots[1].SupplyNet = null;
        AssertThrows<ArgumentException>(() => D.BuildPlcRackHardwarePages(project, darkWithoutLight), "Dark BU without preceding Light BU");

        var dupSlot = validCfg();
        dupSlot.Stations[0].Slots[1].SlotNumber = 0;
        AssertThrows<ArgumentException>(() => D.BuildPlcRackHardwarePages(project, dupSlot), "Duplicate SlotNumber");

        var badWeight = validCfg();
        badWeight.Stations[0].Slots[0].WidthWeight = 0;
        AssertThrows<ArgumentOutOfRangeException>(() => D.BuildPlcRackHardwarePages(project, badWeight), "Non-positive WidthWeight");

        var dupTag = validCfg();
        dupTag.Stations[0].Slots[1].ModuleTag = "-100A0";
        AssertThrows<ArgumentException>(() => D.BuildPlcRackHardwarePages(project, dupTag), "Duplicate ModuleTag");

        var pageCollision = new D.PlcRackHardwareConfig
        {
            Plant = "P1",
            Stations = new[]
            {
                new D.PlcRackStationSpec
                {
                    StationName = "S1", Location = "c01", PageNumber = 100,
                    Slots = new[] { new D.RackSlotSpec { SlotNumber = 0, ModuleTag = "-100A0", ModuleType = "CPU", SupplyNet = "1L+" } }
                },
                new D.PlcRackStationSpec
                {
                    StationName = "S2", Location = "c01", PageNumber = 100,
                    Slots = new[] { new D.RackSlotSpec { SlotNumber = 0, ModuleTag = "-100A1", ModuleType = "IM", SupplyNet = "1L+" } }
                }
            }
        };
        AssertThrows<ArgumentException>(() => D.BuildPlcRackHardwarePages(project, pageCollision), "Page collision in same cabinet");
        Assert(project.Pages.Length == 0, "Failed validations must not create partial pages");
    }

    private static D.SwitchTopologyConfig MakeSwitch(string cab, string tag, string peerTag, string peerIp)
    {
        return new D.SwitchTopologyConfig
        {
            SwitchTag = "=P1+" + cab + tag,
            SwitchDescription = "工业以太网交换机",
            SwitchPartNumber = "SW-IND-8P",
            AllowProceduralFallback = true,
            PowerFeeds = new List<D.SwitchPowerFeedSpec>
            {
                new D.SwitchPowerFeedSpec { PinName = "L+", NetName = "24V_SW_" + cab, RoleLabel = "+24V" },
                new D.SwitchPowerFeedSpec { PinName = "M", NetName = "0V_SW_" + cab, RoleLabel = "0V" }
            },
            Links = new List<D.SwitchStationLinkSpec>
            {
                new D.SwitchStationLinkSpec
                {
                    SwitchPort = "P1",
                    PeerTag = "=P1+" + cab + peerTag,
                    PeerPort = "X1P1",
                    PeerDescription = "本地站控制器",
                    IpAddress = peerIp,
                    CableTag = "=P1+" + cab + "-W1",
                    CableType = "IE TP Cat 6A",
                    CableLength = "3"
                }
            }
        };
    }

    private static void RunNetworkBuild()
    {
        var project = new Project();
        var coreMap = new K.CableCoreMap();

        var cfg = new D.MultiCabinetNetworkConfig
        {
            Plant = "P1",
            Frame = "STANDARD_IEC_A4_LANDSCAPE",
            StartPageNumber = 105,
            CoreMap = coreMap,
            Cabinets = new[]
            {
                new D.CabinetSwitchPageSpec { Location = "c01", Title = "主控柜以太网拓扑", SwitchConfig = MakeSwitch("c01", "-105K1", "-100A1", "192.0.2.101") },
                new D.CabinetSwitchPageSpec { Location = "c02", Title = "分柜 2 以太网拓扑", SwitchConfig = MakeSwitch("c02", "-106K1", "-102A0", "192.0.2.102") },
                new D.CabinetSwitchPageSpec { Location = "c03", Title = "分柜 3 以太网拓扑", SwitchConfig = MakeSwitch("c03", "-107K1", "-103A0", "192.0.2.103") }
            },
            Trunks = new[]
            {
                new D.CrossCabinetTrunkSpec
                {
                    TrunkNetName = "NET_C01_C02_WDM1",
                    SourceCabinet = "c01",
                    SourceSwitchTag = "=P1+c01-105K1",
                    SourcePort = "P7",
                    TargetCabinet = "c02",
                    TargetSwitchTag = "=P1+c02-106K1",
                    TargetPort = "P7",
                    Medium = D.BackboneMedium.SingleModeWdmFiber,
                    CableTag = "=P1+c01-W901",
                    CableType = "GYXTW-2B1 单模光缆",
                    CableLength = "45",
                    CablePartNumber = "FO-SM-2C",
                    SourceConverter = new D.FiberConverterSpec
                    {
                        DeviceTag = "=P1+c01-105U1",
                        PartNumber = "MC-WDM-A",
                        Description = "单模单纤光端机",
                        SideLabel = "A端 1310nm",
                        CopperPort = "RJ45",
                        FiberPort = "SC-A",
                        SupplyNet = "24V_C01",
                        ZeroNet = "0V_C01",
                        EarthNet = "PE"
                    },
                    TargetConverter = new D.FiberConverterSpec
                    {
                        DeviceTag = "=P1+c02-106U1",
                        PartNumber = "MC-WDM-B",
                        Description = "单模单纤光端机",
                        SideLabel = "B端 1550nm",
                        CopperPort = "RJ45",
                        FiberPort = "SC-B",
                        SupplyNet = "24V_C02",
                        ZeroNet = "0V_C02",
                        EarthNet = "PE"
                    }
                },
                new D.CrossCabinetTrunkSpec
                {
                    TrunkNetName = "NET_C02_C03_CU1",
                    SourceCabinet = "c02",
                    SourceSwitchTag = "=P1+c02-106K1",
                    SourcePort = "P8",
                    TargetCabinet = "c03",
                    TargetSwitchTag = "=P1+c03-107K1",
                    TargetPort = "P8",
                    Medium = D.BackboneMedium.CopperEthernet,
                    CableTag = "=P1+c02-W902",
                    CableType = "IE TP Cat 6A 铠装",
                    CableLength = "18",
                    CablePartNumber = "CAT6A-ARM"
                },
                new D.CrossCabinetTrunkSpec
                {
                    TrunkNetName = "NET_C01_C03_MM1",
                    SourceCabinet = "c01",
                    SourceSwitchTag = "=P1+c01-105K1",
                    SourcePort = "P8",
                    TargetCabinet = "c03",
                    TargetSwitchTag = "=P1+c03-107K1",
                    TargetPort = "P7",
                    Medium = D.BackboneMedium.MultiModeFiber,
                    CableTag = "=P1+c01-W903",
                    CableType = "OM3-4C 多模光缆",
                    CableLength = "32",
                    CablePartNumber = "FO-OM3-4C"
                }
            }
        };

        var res = D.BuildMultiCabinetNetworkPages(project, cfg);
        Assert(res.Pages.Length == 3, "Expected 3 cabinet switch pages, got " + res.Pages.Length);
        Assert(res.Pages[0].Counter == "105" && res.Pages[1].Counter == "106" && res.Pages[2].Counter == "107", "Page numbers 105..107 mismatch");
        Assert(res.TrunkInterruptions.Length == 6, "Expected 6 paired trunk interruptions (2 per trunk), got " + res.TrunkInterruptions.Length);
        Assert(res.TrunkInterruptions.All(ip => !ip.IsStarSource), "All trunk interruptions must be point-to-point (IsStarSource == false)");

        // Every TrunkNetName appears exactly twice: once Right (source), once Left (target)
        foreach (string net in new[] { "NET_C01_C02_WDM1", "NET_C02_C03_CU1", "NET_C01_C03_MM1" })
        {
            var pair = res.TrunkInterruptions.Where(ip => ip.Name == net).ToArray();
            Assert(pair.Length == 2, "Expected 2 interruptions for " + net);
            Assert(pair.Any(ip => ip.ArrowDirection == PinBase.Directions.Right) &&
                   pair.Any(ip => ip.ArrowDirection == PinBase.Directions.Left),
                   "Paired trunk interruptions must face Right (source) and Left (target) for " + net);
        }

        // Exactly 1 main CABDL on source side and 1 aux CABDL on target side per trunk
        Assert(res.BackboneCables.Length == 6, "Expected 6 backbone CABDL placements (3 main + 3 aux)");
        Assert(res.BackboneCables.Count(c => c.IsMainFunction) == 3, "Expected exactly 3 main backbone cables");
        Assert(res.BackboneCables.Count(c => !c.IsMainFunction) == 3, "Expected exactly 3 auxiliary backbone cables");
        var wdmMain = res.BackboneCables.Single(c => c.Name == "=P1+c01-W901" && c.IsMainFunction);
        var wdmAux = res.BackboneCables.Single(c => c.Name == "=P1+c01-W901" && !c.IsMainFunction);
        Assert(wdmMain.Page.Location == "c01", "WDM main cable must live on source cabinet c01");
        Assert(wdmAux.Page.Location == "c02", "WDM aux cable must live on target cabinet c02");
        Assert(wdmAux.PropertyPlacements.Any(p => p.DisplayedProperty.AsInt == 20301), "Aux backbone cable must have 20301 cross-reference");

        // WDM converters placed with 20100[1] and 20301 on NWB1CPPO ports
        Assert(res.ConverterFunctions.Length == 2, "Expected 2 WDM converter functions");
        Assert(res.ConverterFunctions.All(f => f.IsMainFunction && f.ArticleReferences.Length == 1), "Converters must be main with articles");
        var convA = res.ConverterFunctions.Single(f => f.Name == "=P1+c01-105U1");
        var convB = res.ConverterFunctions.Single(f => f.Name == "=P1+c02-106U1");
        Assert(convA.Page.ZoneLabels.Any(z => z.Contents.ToString().Contains("A端 1310nm")), "Converter A wavelength label missing");
        Assert(convB.Page.ZoneLabels.Any(z => z.Contents.ToString().Contains("B端 1550nm")), "Converter B wavelength label missing");

        // Verify NWB1CPPO ports carry 20301 cross-references
        var c01Ports = res.Pages[0].Functions.Where(f => f.SymbolVariant != null && f.SymbolVariant.SymbolName == "NWB1CPPO").ToArray();
        Assert(c01Ports.Any(p => p.Name == "=P1+c01-105K1" && p.Properties.FUNC_CONNECTIONDESIGNATION[1].ToString() == "P7" &&
            p.PropertyPlacements.Any(pp => pp.DisplayedProperty.AsInt == 20301)), "Source switch trunk port P7 needs 20301 cross-reference");
        Assert(c01Ports.Any(p => p.Name == "=P1+c01-105U1" && p.Properties.FUNC_CONNECTIONDESIGNATION[1].ToString() == "SC-A" &&
            p.PropertyPlacements.Any(pp => pp.DisplayedProperty.AsInt == 20301)), "Converter A fiber port needs 20301 cross-reference");

        // Verify switch host and backbone converter boxes do not overlap vertically on c01
        var swHost = res.Pages[0].Functions.OfType<BoxedDevice>().Single(b => b.Name == "=P1+c01-105K1");
        var convBoxA = (BoxedDevice)convA;
        Assert(swHost.Bounds[0].Y > convBoxA.Bounds[1].Y, "Switch topology zone must sit strictly above backbone zone");
    }

    private static void RunNetworkSpillPagination()
    {
        var project = new Project();
        var coreMap = new K.CableCoreMap();
        var cfg = new D.MultiCabinetNetworkConfig
        {
            Plant = "P1",
            StartPageNumber = 120,
            CoreMap = coreMap,
            Cabinets = new[]
            {
                new D.CabinetSwitchPageSpec { Location = "c01", SwitchConfig = MakeSwitch("c01", "-120K1", "-100A1", "192.0.2.51") },
                new D.CabinetSwitchPageSpec { Location = "c02", SwitchConfig = MakeSwitch("c02", "-121K1", "-102A0", "192.0.2.52") },
                new D.CabinetSwitchPageSpec { Location = "c03", SwitchConfig = MakeSwitch("c03", "-122K1", "-103A0", "192.0.2.53") },
                new D.CabinetSwitchPageSpec { Location = "c04", SwitchConfig = MakeSwitch("c04", "-123K1", "-104A0", "192.0.2.54") }
            },
            Trunks = new[]
            {
                new D.CrossCabinetTrunkSpec
                {
                    TrunkNetName = "NET_STAR_12", SourceCabinet = "c01", SourcePort = "P6",
                    TargetCabinet = "c02", TargetPort = "P6", Medium = D.BackboneMedium.CopperEthernet,
                    CableTag = "-W801", CableType = "IE TP Cat 6A", CableLength = "10"
                },
                new D.CrossCabinetTrunkSpec
                {
                    TrunkNetName = "NET_STAR_13", SourceCabinet = "c01", SourcePort = "P7",
                    TargetCabinet = "c03", TargetPort = "P6", Medium = D.BackboneMedium.CopperEthernet,
                    CableTag = "-W802", CableType = "IE TP Cat 6A", CableLength = "14"
                },
                new D.CrossCabinetTrunkSpec
                {
                    TrunkNetName = "NET_STAR_14", SourceCabinet = "c01", SourcePort = "P8",
                    TargetCabinet = "c04", TargetPort = "P6", Medium = D.BackboneMedium.CopperEthernet,
                    CableTag = "-W803", CableType = "IE TP Cat 6A", CableLength = "22"
                }
            }
        };

        var res = D.BuildMultiCabinetNetworkPages(project, cfg);
        // c01 has 3 trunks -> 2 inline + 1 spilled continuation page = 5 total pages
        Assert(res.Pages.Length == 5, "Expected 5 pages (4 cabinet pages + 1 c01 backbone continuation), got " + res.Pages.Length);
        Assert(res.TrunkInterruptions.Length == 6 && res.TrunkInterruptions.All(ip => !ip.IsStarSource), "All 6 trunk IPs must be point-to-point");
        Assert(res.BackboneCables.Count(c => c.IsMainFunction) == 3, "Exactly 3 main backbone cables");
        Assert(res.BackboneCables.Count(c => !c.IsMainFunction) == 3, "Exactly 3 auxiliary backbone cables");
        // Verify unique page names across all 5 pages
        Assert(res.Pages.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 5, "Duplicate page names detected");
    }

    private static void RunNetworkValidation()
    {
        var project = new Project();
        Func<D.MultiCabinetNetworkConfig> baseCfg = () => new D.MultiCabinetNetworkConfig
        {
            Plant = "P1",
            Cabinets = new[]
            {
                new D.CabinetSwitchPageSpec { Location = "c01", SwitchConfig = MakeSwitch("c01", "-105K1", "-100A1", "192.0.2.11") },
                new D.CabinetSwitchPageSpec { Location = "c02", SwitchConfig = MakeSwitch("c02", "-106K1", "-102A0", "192.0.2.12") }
            },
            Trunks = new[]
            {
                new D.CrossCabinetTrunkSpec
                {
                    TrunkNetName = "NET_TRUNK_1",
                    SourceCabinet = "c01", SourceSwitchTag = "=P1+c01-105K1", SourcePort = "P7",
                    TargetCabinet = "c02", TargetSwitchTag = "=P1+c02-106K1", TargetPort = "P7",
                    Medium = D.BackboneMedium.CopperEthernet,
                    CableTag = "=P1+c01-W91", CableType = "IE TP Cat 6A", CableLength = "12"
                }
            }
        };

        // Same cabinet trunk must fail
        var sameCab = baseCfg();
        sameCab.Trunks[0].TargetCabinet = "c01";
        sameCab.Trunks[0].TargetSwitchTag = "=P1+c01-105K1";
        AssertThrows<ArgumentException>(() => D.BuildMultiCabinetNetworkPages(project, sameCab), "Trunk same cabinet");

        // Unknown cabinet must fail
        var unknownCab = baseCfg();
        unknownCab.Trunks[0].TargetCabinet = "c99";
        AssertThrows<ArgumentException>(() => D.BuildMultiCabinetNetworkPages(project, unknownCab), "Trunk unknown cabinet");

        // Duplicate trunk net name must fail
        var dupNet = baseCfg();
        dupNet.Trunks = new[]
        {
            dupNet.Trunks[0],
            new D.CrossCabinetTrunkSpec
            {
                TrunkNetName = "NET_TRUNK_1",
                SourceCabinet = "c01", SourceSwitchTag = "=P1+c01-105K1", SourcePort = "P8",
                TargetCabinet = "c02", TargetSwitchTag = "=P1+c02-106K1", TargetPort = "P8",
                Medium = D.BackboneMedium.CopperEthernet,
                CableTag = "=P1+c01-W92", CableType = "IE TP Cat 6A", CableLength = "12"
            }
        };
        AssertThrows<ArgumentException>(() => D.BuildMultiCabinetNetworkPages(project, dupNet), "Duplicate TrunkNetName");

        // Port collision with local switch link P1 must fail
        var portCollide = baseCfg();
        portCollide.Trunks[0].SourcePort = "P1";
        AssertThrows<ArgumentException>(() => D.BuildMultiCabinetNetworkPages(project, portCollide), "Port collides with local link");

        // Copper with fiber converter must fail
        var copperWithConv = baseCfg();
        copperWithConv.Trunks[0].SourceConverter = new D.FiberConverterSpec { DeviceTag = "=P1+c01-105U1", SideLabel = "A端" };
        AssertThrows<ArgumentException>(() => D.BuildMultiCabinetNetworkPages(project, copperWithConv), "Copper with converter");

        // WDM fiber with identical A/B SideLabel must fail
        var wdmSameSide = baseCfg();
        wdmSameSide.Trunks[0].Medium = D.BackboneMedium.SingleModeWdmFiber;
        wdmSameSide.Trunks[0].SourceConverter = new D.FiberConverterSpec { DeviceTag = "=P1+c01-105U1", SideLabel = "A端 1310nm" };
        wdmSameSide.Trunks[0].TargetConverter = new D.FiberConverterSpec { DeviceTag = "=P1+c02-106U1", SideLabel = "A端 1310nm" };
        AssertThrows<ArgumentException>(() => D.BuildMultiCabinetNetworkPages(project, wdmSameSide), "WDM identical SideLabels");

        // WDM fiber with only one converter must fail
        var wdmHalfConv = baseCfg();
        wdmHalfConv.Trunks[0].Medium = D.BackboneMedium.SingleModeWdmFiber;
        wdmHalfConv.Trunks[0].SourceConverter = new D.FiberConverterSpec { DeviceTag = "=P1+c01-105U1", SideLabel = "A端 1310nm" };
        wdmHalfConv.Trunks[0].TargetConverter = null;
        AssertThrows<ArgumentException>(() => D.BuildMultiCabinetNetworkPages(project, wdmHalfConv), "WDM missing mate converter");

        // WDM fiber with no converters and identical ports must fail
        var wdmNoConvSamePort = baseCfg();
        wdmNoConvSamePort.Trunks[0].Medium = D.BackboneMedium.SingleModeWdmFiber;
        AssertThrows<ArgumentException>(() => D.BuildMultiCabinetNetworkPages(project, wdmNoConvSamePort), "WDM without A/B distinction");

        Assert(project.Pages.Length == 0, "Failed validations must not create partial network pages");
    }

    private static string WriteSampleDxf(string dir)
    {
        string path = Path.Combine(dir, "sample_layout.dxf");
        string content = String.Join("\r\n", new[]
        {
            "0", "SECTION", "2", "ENTITIES",
            "0", "LWPOLYLINE", "90", "4", "70", "1",
            "10", "0", "20", "0",
            "10", "4000", "20", "0",
            "10", "4000", "20", "2000",
            "10", "0", "20", "2000",
            "0", "LINE", "10", "1200", "20", "0", "11", "1200", "21", "2000",
            "0", "CIRCLE", "10", "2600", "20", "1000", "40", "350",
            "0", "TEXT", "10", "200", "20", "1700", "40", "120", "1", "CELL-01",
            "0", "ENDSEC", "0", "EOF"
        });
        File.WriteAllText(path, content);
        return path;
    }

    private static bool SegmentIntersectsInterior(PointD a, PointD b, double left, double bottom, double right, double top)
    {
        double eps = 0.05;
        if (Math.Abs(a.Y - b.Y) < 0.01)
        {
            double y = a.Y;
            if (y <= bottom + eps || y >= top - eps) return false;
            double minX = Math.Min(a.X, b.X), maxX = Math.Max(a.X, b.X);
            return maxX > left + eps && minX < right - eps;
        }
        if (Math.Abs(a.X - b.X) < 0.01)
        {
            double x = a.X;
            if (x <= left + eps || x >= right - eps) return false;
            double minY = Math.Min(a.Y, b.Y), maxY = Math.Max(a.Y, b.Y);
            return maxY > bottom + eps && minY < top - eps;
        }
        return true; // Non-orthogonal segment is invalid
    }

    private static void RunOverviewBuild(string tempDir)
    {
        var project = new Project();
        string dxfPath = WriteSampleDxf(tempDir);

        var cfg = new D.OverviewAndRoutingConfig
        {
            Plant = "P1",
            Location = "c01",
            Frame = "STANDARD_IEC_A4_LANDSCAPE",
            BottomLeft = new PointD(16.0, 40.0),
            TopRight = new PointD(404.0, 280.0),
            GridMm = 4.0,
            MechanicalDxfPath = dxfPath,
            DxfEvidence = "MECH-REV-A",
            IncludeLegend = true,
            Blocks = new[]
            {
                new D.OverviewBlockSpec { Id = "CAB1", Label = "+c01 主控柜", Category = "Cabinet", GridX = 28, GridY = 148, WidthMm = 48, HeightMm = 40, Note = "400V / 24V" },
                new D.OverviewBlockSpec { Id = "MACH1", Label = "主机单元 A", Category = "Machine", GridX = 136, GridY = 128, WidthMm = 104, HeightMm = 76, Note = "工艺核心区" },
                new D.OverviewBlockSpec { Id = "FB1", Label = "+f01 现场箱", Category = "FieldBox", GridX = 304, GridY = 152, WidthMm = 44, HeightMm = 32, Note = "阀岛 / 传感器" },
                new D.OverviewBlockSpec { Id = "VEND1", Label = "外部成套包", Category = "ExternalVendor", GridX = 28, GridY = 56, WidthMm = 112, HeightMm = 52, Note = "仅提供电源接口", DashedBoundary = true }
            },
            Routes = new[]
            {
                new D.RoutingSegmentSpec { FromBlockId = "CAB1", ToBlockId = "FB1", Kind = "Power", CableTag = "-W10", Label = "5G6 / 18 m" },
                new D.RoutingSegmentSpec { FromBlockId = "CAB1", ToBlockId = "FB1", Kind = "Control", CableTag = "-W11", Label = "CAT6A / 20 m" },
                new D.RoutingSegmentSpec
                {
                    FromBlockId = "CAB1", ToBlockId = "VEND1", Kind = "Power", CableTag = "-W12", Label = "5G10 / 8 m",
                    Waypoints = new[] { new PointD(52, 128), new PointD(84, 128) }
                }
            }
        };

        var res = D.BuildOverviewAndRoutingPages(project, cfg);
        Assert(res.MechanicalPage != null && res.MechanicalPage.Counter == "1", "/1 mechanical page missing");
        Assert(res.RoutingPage != null && res.RoutingPage.Counter == "2", "/2 routing page missing");
        Assert(res.MechanicalPage.PageType == DocumentTypeManager.DocumentType.Graphics, "/1 should be Graphics");
        Assert(res.RoutingPage.PageType == DocumentTypeManager.DocumentType.Graphics, "/2 should be Graphics");
        Assert(res.FittedDxfScale > 0.05 && res.FittedDxfScale < 0.15, "Unexpected DXF auto-fit scale: " + res.FittedDxfScale);
        Assert(res.RenderedRouteCount == 3, "Expected 3 rendered routes");
        Assert(res.LegendItems.Length >= 4, "Expected at least 4 legend items, got " + res.LegendItems.Length);

        // Verify /1 DXF entities are centered inside working area
        var dxfPoly = res.MechanicalPage.AllPlacements.OfType<G.PolyLine>().Single();
        Assert(dxfPoly.Bounds[0].X >= cfg.BottomLeft.X && dxfPoly.Bounds[1].X <= cfg.TopRight.X, "DXF X outside frame");
        Assert(dxfPoly.Bounds[0].Y >= cfg.BottomLeft.Y && dxfPoly.Bounds[1].Y <= cfg.TopRight.Y, "DXF Y outside frame");
        double cx = (dxfPoly.Bounds[0].X + dxfPoly.Bounds[1].X) / 2.0;
        double frameCx = (cfg.BottomLeft.X + cfg.TopRight.X) / 2.0;
        Assert(Math.Abs(cx - frameCx) < 2.0, "DXF not centered horizontally");

        // Verify /2 styling: black machine rect, dark-cyan cabinet rect, dark-red power lines & circular nodes, dark-cyan dashed control lines
        var rects = res.RoutingPage.AllPlacements.OfType<G.Rectangle>().ToArray();
        Assert(rects.Any(r => r.Pen.ColorId == 0 && Math.Abs(r.BottomLeft.X - 136) < 0.1), "Black machine outline missing");
        Assert(rects.Any(r => r.Pen.ColorId == 134 && Math.Abs(r.BottomLeft.X - 28) < 0.1), "Dark-cyan cabinet outline missing");

        var powerLines = res.RoutingPage.AllPlacements.OfType<G.Line>().Where(l => l.Pen.ColorId == 14 && l.Pen.StyleId == 0).ToArray();
        var controlDashes = res.RoutingPage.AllPlacements.OfType<G.Line>().Where(l => l.Pen.ColorId == 134 && l.Pen.StyleId == 1).ToArray();
        var powerNodes = res.RoutingPage.AllPlacements.OfType<G.Arc>().Where(a => a.Pen.ColorId == 14 && a.IsCircle).ToArray();
        Assert(powerLines.Length >= 4, "Expected solid dark-red power segments");
        Assert(controlDashes.Length >= 8, "Expected dashed dark-cyan control segments");
        Assert(powerNodes.Length >= 8, "Expected dark-red circular junction nodes on power routes");

        // Every power & control segment must be orthogonal and MUST NOT intersect the central Machine obstacle [136..240, 128..204]!
        foreach (var line in powerLines.Concat(controlDashes))
        {
            bool orth = Math.Abs(line.StartPoint.X - line.EndPoint.X) < 0.01 || Math.Abs(line.StartPoint.Y - line.EndPoint.Y) < 0.01;
            Assert(orth, "Route segment is not orthogonal");
            // Exclude legend mini-symbols inside bottom-right
            if (line.StartPoint.X > 300 && line.StartPoint.Y < 90) continue;
            Assert(!SegmentIntersectsInterior(line.StartPoint, line.EndPoint, 136, 128, 240, 204),
                "Route segment collided with MACH1 obstacle interior!");
        }

        // Verify legend table header "符号" & "名称" and bottom-middle summary box
        Assert(res.RoutingPage.ZoneLabels.Any(t => t.Contents.ToString() == "符号"), "Legend header '符号' missing");
        Assert(res.RoutingPage.ZoneLabels.Any(t => t.Contents.ToString() == "名称"), "Legend header '名称' missing");
        Assert(res.RoutingPage.ZoneLabels.Any(t => t.Contents.ToString() == "走线图例与敷设汇总"), "Bottom-middle routing summary box missing");
        Assert(res.RoutingPage.ZoneLabels.Any(t => t.Contents.ToString().Contains("-W10") && t.Contents.ToString().Contains("5G6 / 18 m")), "Power cable callout missing");
        Assert(res.RoutingPage.ZoneLabels.Any(t => t.Contents.ToString().Contains("-W11") && t.Contents.ToString().Contains("CAT6A / 20 m")), "Control cable callout missing");
        Assert(rects.Any(r => r.Pen.ColorId == 0 && Math.Abs(r.BottomLeft.X - 18.0) < 0.1 && Math.Abs(r.TopRight.X - 402.0) < 0.1),
            "Neat R05 outer border frame (18,42..402,274) missing");
    }

    private static void RunOverviewR05AndAntiOverlap()
    {
        var project = new Project();
        var cfg = new D.OverviewAndRoutingConfig
        {
            Plant = "P1",
            Location = "c01",
            Frame = "STANDARD_IEC_A4_LANDSCAPE",
            BottomLeft = new PointD(16.0, 40.0),
            TopRight = new PointD(404.0, 280.0),
            GridMm = 4.0,
            ZoneTitle = "自动产线核心工艺区",
            SummaryNotes = new[]
            {
                "· 动力电缆 50W1 沿主桥架直达工艺主机（15 m）",
                "· 控制/通信 200W1 与强电分层隔离敷设（16 m）"
            },
            IncludeLegend = true,
            Blocks = new[]
            {
                new D.OverviewBlockSpec { Id = "CAB1", Label = "+c01 主控柜", Category = "Cabinet", ShapeKind = "Cabinet", GridX = 28, GridY = 148, WidthMm = 44, HeightMm = 40 },
                new D.OverviewBlockSpec { Id = "PRESS1", Label = "压机单元", Category = "Machine", ShapeKind = "Press", ZoneGroup = "成形区", GridX = 116, GridY = 188, WidthMm = 68, HeightMm = 56 },
                new D.OverviewBlockSpec { Id = "FURN1", Label = "加热炉", Category = "Machine", ShapeKind = "Furnace", ZoneGroup = "热处理区", GridX = 224, GridY = 188, WidthMm = 72, HeightMm = 56 },
                new D.OverviewBlockSpec { Id = "TRK1", Label = "输送轨道", Category = "Machine", ShapeKind = "Track", GridX = 116, GridY = 148, WidthMm = 180, HeightMm = 20 },
                new D.OverviewBlockSpec { Id = "FB1", Label = "+f01 现场箱", Category = "FieldBox", GridX = 336, GridY = 148, WidthMm = 44, HeightMm = 36 }
            },
            Routes = new[]
            {
                // Intentionally share the EXACT same horizontal corridor y=116 from x=52 to x=356!
                new D.RoutingSegmentSpec
                {
                    FromBlockId = "CAB1", ToBlockId = "FB1", Kind = "Power", CableTag = "50W1", Label = "4G4 / 15 m",
                    Waypoints = new[] { new PointD(52, 116), new PointD(356, 116) }
                },
                new D.RoutingSegmentSpec
                {
                    FromBlockId = "CAB1", ToBlockId = "FB1", Kind = "Control", CableTag = "200W1", Label = "LIYY 12x0.75 / 16 m",
                    Waypoints = new[] { new PointD(52, 116), new PointD(356, 116) }
                },
                new D.RoutingSegmentSpec
                {
                    FromBlockId = "CAB1", ToBlockId = "FB1", Kind = "Network", CableTag = "105W1", Label = "CAT6A / 16 m",
                    Waypoints = new[] { new PointD(52, 116), new PointD(356, 116) }
                }
            }
        };

        var res = D.BuildOverviewAndRoutingPages(project, cfg);
        Assert(res.RoutingPage != null && res.RenderedRouteCount == 3, "Expected 3 shared-corridor routes");

        // Verify ZoneTitle, ZoneGroup frames, and custom SummaryNotes box.
        Assert(res.RoutingPage.ZoneLabels.Any(t => t.Contents.ToString() == "自动产线核心工艺区"), "ZoneTitle missing");
        Assert(res.RoutingPage.ZoneLabels.Any(t => t.Contents.ToString() == "成形区"), "ZoneGroup '成形区' missing");
        Assert(res.RoutingPage.ZoneLabels.Any(t => t.Contents.ToString() == "热处理区"), "ZoneGroup '热处理区' missing");
        Assert(res.RoutingPage.ZoneLabels.Any(t => t.Contents.ToString().Contains("动力电缆 50W1")), "Custom SummaryNotes missing");

        // Verify Press (2 black circles) + Furnace (3 black chamber circles) = 5 black circles, plus Track gray ties.
        var blackCircles = res.RoutingPage.AllPlacements.OfType<G.Arc>().Where(a => a.Pen.ColorId == 0 && a.IsCircle).ToArray();
        Assert(blackCircles.Length >= 5, "Expected Press (2) + Furnace (3) circles, got " + blackCircles.Length);
        var trackTies = res.RoutingPage.AllPlacements.OfType<G.Line>().Where(l => l.Pen.ColorId == 7 && Math.Abs(l.StartPoint.X - l.EndPoint.X) < 0.01).ToArray();
        Assert(trackTies.Length >= 8, "Expected Track rail tie ticks, got " + trackTies.Length);

        // Verify blue Network/Fiber route line & label.
        Assert(res.RoutingPage.AllPlacements.OfType<G.Line>().Any(l => l.Pen.ColorId == 5 && l.Pen.StyleId == 1),
            "Expected blue dashed Network route");

        // CRITICAL ANTI-OVERLAP CHECK: 50W1 (power), 200W1 (control), and 105W1 (network) share y=116
        // and MUST NOT overlap!
        var lbl50 = res.RoutingPage.ZoneLabels.Single(t => t.Contents.ToString().Contains("50W1 4G4"));
        var lbl200 = res.RoutingPage.ZoneLabels.Single(t => t.Contents.ToString().Contains("200W1 LIYY"));
        var lbl105 = res.RoutingPage.ZoneLabels.Single(t => t.Contents.ToString().Contains("105W1 CAT6A"));
        Assert(lbl50.Location.Y >= 116.0 + 4.0, "Power label 50W1 must offset above corridor (+4.5 mm)");
        Assert(lbl200.Location.Y <= 116.0 - 5.0, "Control label 200W1 must offset below corridor (-5.5 mm)");
        Assert(Math.Abs(lbl50.Location.Y - lbl200.Location.Y) >= 9.0, "50W1 and 200W1 labels must be clearly separated");
        Assert(Math.Abs(lbl105.Location.Y - lbl200.Location.Y) >= 4.0 && Math.Abs(lbl105.Location.Y - lbl50.Location.Y) >= 4.0,
            "Third shared-corridor label 105W1 must stagger to a distinct non-overlapping band");

        // QA REGRESSION CHECK: Auto-routed control cable between ZoneGroup "控制柜区" and "现场加工区"
        // must NEVER clip the top 10 mm zone header band of either zone!
        var zoneProj = new Project();
        var zoneCfg = new D.OverviewAndRoutingConfig
        {
            Plant = "LINE01",
            Location = "c01",
            Frame = "STANDARD_IEC_A4_LANDSCAPE",
            BottomLeft = new PointD(16.0, 40.0),
            TopRight = new PointD(404.0, 280.0),
            GridMm = 4.0,
            IncludeLegend = true,
            Blocks = new[]
            {
                new D.OverviewBlockSpec { Id = "CAB1", Label = "+c01 主控柜", Category = "Cabinet", ShapeKind = "Cabinet", ZoneGroup = "控制柜区", GridX = 28, GridY = 148, WidthMm = 48, HeightMm = 40 },
                new D.OverviewBlockSpec { Id = "MACH1", Label = "加工单元", Category = "Machine", ShapeKind = "Press", ZoneGroup = "现场加工区", GridX = 156, GridY = 144, WidthMm = 80, HeightMm = 52 },
                new D.OverviewBlockSpec { Id = "FB1", Label = "+f01 现场箱", Category = "FieldBox", ZoneGroup = "现场加工区", GridX = 284, GridY = 148, WidthMm = 48, HeightMm = 40 }
            },
            Routes = new[]
            {
                new D.RoutingSegmentSpec { FromBlockId = "CAB1", ToBlockId = "FB1", Kind = "Power", CableTag = "=LINE01+c01-50W1", Label = "4G4 / 15 m" },
                new D.RoutingSegmentSpec { FromBlockId = "CAB1", ToBlockId = "FB1", Kind = "Control", CableTag = "=LINE01+c01-200W1", Label = "LIYY 12x0.75 / 16 m" }
            }
        };
        var zoneRes = D.BuildOverviewAndRoutingPages(zoneProj, zoneCfg);
        Assert(zoneRes.RoutingPage != null && zoneRes.RenderedRouteCount == 2, "Expected 2 auto-routed zone-group cables");
        // Zone "控制柜区" top 10 mm header band: [24..80, 188..198]; "现场加工区": [152..336, 196..206].
        var zoneRouteLines = zoneRes.RoutingPage.AllPlacements.OfType<G.Line>()
            .Where(l => (l.Pen.ColorId == 14 && l.Pen.StyleId == 0) || (l.Pen.ColorId == 134 && l.Pen.StyleId == 1))
            .Where(l => !(l.StartPoint.X > 300 && l.StartPoint.Y < 90))
            .ToArray();
        Assert(zoneRouteLines.Length >= 4, "Expected rendered auto-routed lines for zone-group test");
        foreach (var seg in zoneRouteLines)
        {
            Assert(!SegmentIntersectsInterior(seg.StartPoint, seg.EndPoint, 24.0, 188.0, 80.0, 198.0),
                "Auto-routed cable clipped top 10 mm header band of 控制柜区!");
            Assert(!SegmentIntersectsInterior(seg.StartPoint, seg.EndPoint, 152.0, 196.0, 336.0, 206.0),
                "Auto-routed cable clipped top 10 mm header band of 现场加工区!");
        }
    }

    private static void RunOverviewPartialModes(string tempDir)
    {
        // Mode A: /1 DXF only
        var projA = new Project();
        string dxfPath = WriteSampleDxf(tempDir);
        var resA = D.BuildOverviewAndRoutingPages(projA, new D.OverviewAndRoutingConfig
        {
            Plant = "P1", Location = "c01", MechanicalDxfPath = dxfPath, MechanicalScaleNote = "1:15"
        });
        Assert(resA.MechanicalPage != null && resA.RoutingPage == null, "Expected /1 only");
        Assert(resA.FittedDxfScale > 0 && resA.RenderedRouteCount == 0 && resA.LegendItems.Length == 0, "Unexpected /1-only result metrics");

        // Mode B: /2 routing only with ExternalVendor dashed frame enclosing a Machine block and IncludeLegend = false
        var projB = new Project();
        var resB = D.BuildOverviewAndRoutingPages(projB, new D.OverviewAndRoutingConfig
        {
            Plant = "P1", Location = "c01", IncludeLegend = false,
            Blocks = new[]
            {
                new D.OverviewBlockSpec { Id = "CAB1", Label = "+c01 主控柜", Category = "Cabinet", GridX = 32, GridY = 140, WidthMm = 48, HeightMm = 40 },
                new D.OverviewBlockSpec { Id = "VENDOR_SCOPE", Label = "外部供应商范围", Category = "ExternalVendor", GridX = 160, GridY = 100, WidthMm = 160, HeightMm = 120, DashedBoundary = true },
                new D.OverviewBlockSpec { Id = "V_UNIT", Label = "配套主机", Category = "Machine", GridX = 192, GridY = 136, WidthMm = 88, HeightMm = 52 }
            },
            Routes = new[]
            {
                new D.RoutingSegmentSpec { FromBlockId = "CAB1", ToBlockId = "V_UNIT", Kind = "Power", CableTag = "-W20", Label = "5G4 / 9 m" }
            }
        });
        Assert(resB.MechanicalPage == null && resB.RoutingPage != null, "Expected /2 only");
        Assert(resB.RenderedRouteCount == 1 && resB.LegendItems.Length == 0, "Expected 1 route and no legend when IncludeLegend=false");
        Assert(!resB.RoutingPage.ZoneLabels.Any(t => t.Contents.ToString() == "符号"), "Legend must be omitted when IncludeLegend=false");
    }

    private static void RunOverviewValidation(string tempDir)
    {
        var project = new Project();
        // Empty config (neither /1 nor /2)
        AssertThrows<ArgumentException>(() => D.BuildOverviewAndRoutingPages(project,
            new D.OverviewAndRoutingConfig { Plant = "P1", Location = "c01" }), "Empty overview config");

        // Non-.dxf file extension
        AssertThrows<ArgumentException>(() => D.BuildOverviewAndRoutingPages(project,
            new D.OverviewAndRoutingConfig { Plant = "P1", Location = "c01", MechanicalDxfPath = Path.Combine(tempDir, "bad.dwg") }), "Non-dxf path");

        // Missing DXF file
        AssertThrows<FileNotFoundException>(() => D.BuildOverviewAndRoutingPages(project,
            new D.OverviewAndRoutingConfig { Plant = "P1", Location = "c01", MechanicalDxfPath = Path.Combine(tempDir, "missing.dxf") }), "Missing dxf");

        // Invalid block category
        AssertThrows<ArgumentException>(() => D.BuildOverviewAndRoutingPages(project, new D.OverviewAndRoutingConfig
        {
            Plant = "P1", Location = "c01",
            Blocks = new[] { new D.OverviewBlockSpec { Id = "B1", Label = "X", Category = "InvalidCat", GridX = 32, GridY = 60, WidthMm = 40, HeightMm = 30 } }
        }), "Invalid category");

        // Overlapping non-enclosing blocks
        AssertThrows<ArgumentException>(() => D.BuildOverviewAndRoutingPages(project, new D.OverviewAndRoutingConfig
        {
            Plant = "P1", Location = "c01",
            Blocks = new[]
            {
                new D.OverviewBlockSpec { Id = "B1", Label = "A", Category = "Cabinet", GridX = 40, GridY = 80, WidthMm = 50, HeightMm = 40 },
                new D.OverviewBlockSpec { Id = "B2", Label = "B", Category = "Machine", GridX = 70, GridY = 90, WidthMm = 50, HeightMm = 40 }
            }
        }), "Overlapping blocks");

        // Invalid route kind
        AssertThrows<ArgumentException>(() => D.BuildOverviewAndRoutingPages(project, new D.OverviewAndRoutingConfig
        {
            Plant = "P1", Location = "c01",
            Blocks = new[]
            {
                new D.OverviewBlockSpec { Id = "B1", Label = "A", Category = "Cabinet", GridX = 40, GridY = 80, WidthMm = 40, HeightMm = 30 },
                new D.OverviewBlockSpec { Id = "B2", Label = "B", Category = "FieldBox", GridX = 140, GridY = 80, WidthMm = 40, HeightMm = 30 }
            },
            Routes = new[] { new D.RoutingSegmentSpec { FromBlockId = "B1", ToBlockId = "B2", Kind = "Pneumatic" } }
        }), "Invalid route Kind");

        // Diagonal explicit waypoints
        AssertThrows<ArgumentException>(() => D.BuildOverviewAndRoutingPages(project, new D.OverviewAndRoutingConfig
        {
            Plant = "P1", Location = "c01",
            Blocks = new[]
            {
                new D.OverviewBlockSpec { Id = "B1", Label = "A", Category = "Cabinet", GridX = 40, GridY = 80, WidthMm = 40, HeightMm = 30 },
                new D.OverviewBlockSpec { Id = "B2", Label = "B", Category = "FieldBox", GridX = 160, GridY = 140, WidthMm = 40, HeightMm = 30 }
            },
            Routes = new[]
            {
                new D.RoutingSegmentSpec
                {
                    FromBlockId = "B1", ToBlockId = "B2", Kind = "Power",
                    Waypoints = new[] { new PointD(100, 100), new PointD(120, 130) }
                }
            }
        }), "Diagonal explicit waypoints");

        // Unknown route target
        AssertThrows<ArgumentException>(() => D.BuildOverviewAndRoutingPages(project, new D.OverviewAndRoutingConfig
        {
            Plant = "P1", Location = "c01",
            Blocks = new[] { new D.OverviewBlockSpec { Id = "B1", Label = "A", Category = "Cabinet", GridX = 40, GridY = 80, WidthMm = 40, HeightMm = 30 } },
            Routes = new[] { new D.RoutingSegmentSpec { FromBlockId = "B1", ToBlockId = "MISSING", Kind = "Control" } }
        }), "Unknown ToBlockId");

        Assert(project.Pages.Length == 0, "Failed overview validations must not create partial pages");
    }

    private static void RunOverviewCountersAndBounds(string tempDir)
    {
        string dxfPath = WriteSampleDxf(tempDir);

        // 1. Pre-existing TitlePage on /1 -> overview must auto-advance mechanical to /2 and routing to /3 (no collision!)
        var projAuto = new Project();
        D.CreatePage(projAuto, "P1", "c01", "1", "Title Page", DocumentTypeManager.DocumentType.TitlePage);
        var resAuto = D.BuildOverviewAndRoutingPages(projAuto, new D.OverviewAndRoutingConfig
        {
            Plant = "P1",
            Location = "c01",
            MechanicalDxfPath = dxfPath,
            Blocks = new[]
            {
                new D.OverviewBlockSpec { Id = "CAB1", Label = "+c01 Main", Category = "Cabinet", GridX = 32, GridY = 120, WidthMm = 48, HeightMm = 40 }
            }
        });
        Assert(resAuto.MechanicalPage != null && resAuto.MechanicalPage.Name == "=P1+c01/2",
            "Mechanical overview must advance to /2 when /1 is TitlePage, got " + (resAuto.MechanicalPage != null ? resAuto.MechanicalPage.Name : "null"));
        Assert(resAuto.RoutingPage != null && resAuto.RoutingPage.Name == "=P1+c01/3",
            "Routing overview must advance to /3 when /1 is TitlePage and /2 is Mechanical, got " + (resAuto.RoutingPage != null ? resAuto.RoutingPage.Name : "null"));

        // 2. Explicit MechanicalPageCounter / RoutingPageCounter + unset (0,0) bounds derived from VerifiedDrawingBounds(page)!
        var projExplicit = new Project();
        var resExplicit = D.BuildOverviewAndRoutingPages(projExplicit, new D.OverviewAndRoutingConfig
        {
            Plant = "P1",
            Location = "c01",
            BottomLeft = new PointD(0, 0),
            TopRight = new PointD(0, 0),
            MechanicalPageCounter = "4",
            RoutingPageCounter = "5",
            MechanicalDxfPath = dxfPath,
            Blocks = new[]
            {
                new D.OverviewBlockSpec { Id = "CAB1", Label = "+c01 Main", Category = "Cabinet", GridX = 20, GridY = 60, WidthMm = 48, HeightMm = 40 }
            }
        });
        Assert(resExplicit.MechanicalPage != null && resExplicit.MechanicalPage.Name == "=P1+c01/4",
            "Explicit MechanicalPageCounter=4 respected");
        Assert(resExplicit.RoutingPage != null && resExplicit.RoutingPage.Name == "=P1+c01/5",
            "Explicit RoutingPageCounter=5 respected");
        Assert(resExplicit.FittedDxfScale > 0, "Auto-derived VerifiedDrawingBounds computed positive DXF fit scale");
    }
}
"""


class RackBackboneOverviewSourceTests(unittest.TestCase):
    def test_source_is_strict_csharp5(self):
        text = SOURCE.read_text(encoding="utf-8")
        self.assertNotIn('$"', text, "C# 6 string interpolation is forbidden in /langversion:5")
        self.assertNotRegex(text, r"\?\.", "C# 6 null-conditional operator is forbidden in /langversion:5")
        self.assertNotIn("??=", text, "C# 8 null-coalescing assignment is forbidden")
        self.assertNotIn("nameof(", text, "C# 6 nameof is forbidden in /langversion:5")
        self.assertNotRegex(text, r"\bout\s+var\b", "C# 7 out var is forbidden in /langversion:5")
        for symbol in (
            "enum RackBaseUnitKind",
            "class RackSlotSpec",
            "class PlcRackStationSpec",
            "class PlcRackHardwareConfig",
            "class PlcRackPagePlan",
            "class PlcRackHardwareResult",
            "BuildPlcRackHardwarePages(",
            "enum BackboneMedium",
            "class FiberConverterSpec",
            "class CrossCabinetTrunkSpec",
            "class CabinetSwitchPageSpec",
            "class MultiCabinetNetworkConfig",
            "class MultiCabinetNetworkResult",
            "BuildMultiCabinetNetworkPages(",
            "class OverviewBlockSpec",
            "class RoutingSegmentSpec",
            "class OverviewAndRoutingConfig",
            "class OverviewAndRoutingResult",
            "BuildOverviewAndRoutingPages(",
        ):
            self.assertIn(symbol, text)


@unittest.skipUnless(CSC.is_file(), "Requires .NET Framework C# compiler")
class RackBackboneOverviewBehaviorTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tmp = tempfile.TemporaryDirectory()
        root = Path(cls.tmp.name)
        cls.harness_cs = root / "Harness.cs"
        cls.harness_cs.write_text(STUBS_AND_HARNESS, encoding="utf-8")
        cls.exe = root / "RackBackboneHarness.exe"
        fw_dir = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319"
        fw_refs = [f"/reference:{fw_dir / (n + '.dll')}"
                   for n in ("mscorlib", "System", "System.Core", "System.Web.Extensions", "System.Xml")]
        cmd = [
            str(CSC), "/nologo", "/noconfig", "/platform:x64", "/codepage:65001",
            "/langversion:5", "/warnaserror+", "/nostdlib+", "/target:exe",
            f"/out:{cls.exe}", *fw_refs,
            str(cls.harness_cs), str(SOURCE), str(NETWORK_SOURCE), str(DXF_SOURCE), str(CABLE_RULES_SOURCE),
        ]
        res = subprocess.run(cmd, capture_output=True, text=True, errors="replace", timeout=90)
        if res.returncode != 0:
            raise AssertionError(f"Stub harness compile failed:\n{res.stdout}\n{res.stderr}")

    @classmethod
    def tearDownClass(cls):
        cls.tmp.cleanup()

    def run_case(self, mode: str):
        res = subprocess.run([str(self.exe), mode, self.tmp.name], capture_output=True, text=True, errors="replace", timeout=30)
        self.assertEqual(res.returncode, 0, f"{mode} failed:\n{res.stdout}\n{res.stderr}")
        self.assertIn(f"PASS:{mode}", res.stdout)

    def test_plc_rack_pagination_bu_groups_and_reserve(self):
        self.run_case("rack_build")

    def test_plc_rack_validation_errors(self):
        self.run_case("rack_validation")

    def test_multi_cabinet_wdm_fiber_and_copper_backbone(self):
        self.run_case("network_build")

    def test_multi_cabinet_trunk_spill_pagination(self):
        self.run_case("network_spill")

    def test_multi_cabinet_network_validation_errors(self):
        self.run_case("network_validation")

    def test_overview_dxf_autofit_and_orthogonal_routing_with_legend(self):
        self.run_case("overview_build")

    def test_overview_r05_shapes_zones_summary_and_anti_overlap_labels(self):
        self.run_case("overview_r05_anti_overlap")

    def test_overview_partial_modes_and_vendor_enclosure(self):
        self.run_case("overview_partial")

    def test_overview_and_routing_validation_errors(self):
        self.run_case("overview_validation")

    def test_overview_page_counter_collision_avoidance_and_auto_bounds(self):
        self.run_case("overview_counters_and_bounds")


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and .NET Framework C# compiler")
class ApiKitRackBackboneBuildTests(unittest.TestCase):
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

                    contract = out_dir / "RackBackboneOverviewContract.cs"
                    contract.write_text(
                        "using Eplan.EplApi.Base;\n"
                        "using Eplan.EplApi.DataModel;\n"
                        "using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
                        "public static class RackBackboneOverviewContract {\n"
                        "    public static D.PlcRackPagePlan[] PlanRack(D.PlcRackHardwareConfig cfg) {\n"
                        "        return D.PlanPlcRackPages(cfg);\n"
                        "    }\n"
                        "    public static D.PlcRackHardwareResult BuildRack(Project p, D.PlcRackHardwareConfig cfg) {\n"
                        "        return D.BuildPlcRackHardwarePages(p, cfg);\n"
                        "    }\n"
                        "    public static D.MultiCabinetNetworkResult BuildNet(Project p, D.MultiCabinetNetworkConfig cfg) {\n"
                        "        return D.BuildMultiCabinetNetworkPages(p, cfg);\n"
                        "    }\n"
                        "    public static D.OverviewAndRoutingResult BuildOverview(Project p, D.OverviewAndRoutingConfig cfg) {\n"
                        "        return D.BuildOverviewAndRoutingPages(p, cfg);\n"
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
