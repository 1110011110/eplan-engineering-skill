"""Verify zero-C# blueprint orchestrator, FinishProject star-balancer hook, build-project-dsl CLI, and R01 compiler."""

from contextlib import redirect_stdout
from io import StringIO
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import unittest

import openpyxl

from scripts import compile_r01_to_blueprint as r01_bp
from scripts import generate_intake_template, preflight_env


REPO = Path(__file__).resolve().parents[1]
KIT = REPO / "runtime" / "eplan-api-kit"
ORCHESTRATOR = KIT / "EplanSchematicDsl.ProjectOrchestrator.cs"
NETWORK_FINISH = KIT / "EplanSchematicDsl.NetworkAndFinish.cs"
AUTO_BALANCE = KIT / "EplanSchematicDsl.AutoBalanceAndHydrate.cs"
EXAMPLE_BLUEPRINT = REPO / "templates" / "project-blueprint.example.json"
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
        public enum DocumentType
        {
            Undefined, Circuit, Overview, PanelLayout, Topology, Graphics,
            TitlePage, TableOfContents, PartsSumList, TerminalStripOverview,
            TerminalLineupDiagram, TerminalConnectiondiagram, CableOverview,
            InterconnectDiagram, PLCCardOverview, PLCDiagram, ConnectionList,
            StructIdentifierOverview
        }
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
        public static implicit operator PropertyValue(double value) { return new PropertyValue { Value = value }; }
        public static implicit operator PropertyValue(bool value) { return new PropertyValue { Value = value }; }
        public static implicit operator string(PropertyValue pv) { return pv == null ? "" : pv.ToString(); }
        public static implicit operator double(PropertyValue pv)
        {
            if (pv == null || pv.Value == null) return 0.0;
            return Convert.ToDouble(pv.Value, CultureInfo.InvariantCulture);
        }
        public static implicit operator bool(PropertyValue pv)
        {
            if (pv == null || pv.Value == null) return false;
            return Convert.ToBoolean(pv.Value, CultureInfo.InvariantCulture);
        }
    }

    public class IndexedProperty
    {
        private readonly Dictionary<int, PropertyValue> values = new Dictionary<int, PropertyValue>();
        public PropertyValue this[int index]
        {
            get { PropertyValue v; return values.TryGetValue(index, out v) ? v : new PropertyValue(); }
            set { values[index] = value; }
        }
    }

    public class FunctionPropertyList
    {
        public PropertyValue FUNC_TEXT = new PropertyValue();
        public PropertyValue FUNC_CABLETYPE = new PropertyValue();
        public PropertyValue FUNC_CABLELENGTH = new PropertyValue();
        public PropertyValue FUNC_CABLEWIRECOUNT = new PropertyValue();
        public PropertyValue FUNC_PLC_BUS_ADDRESS = new PropertyValue();
        public PropertyValue FUNC_PINORTERMINALNUMBER = new PropertyValue();
        public PropertyValue CONNECTION_WIRENUMBER = new PropertyValue();
        public PropertyValue CONNECTION_DESIGNATION = new PropertyValue();
        public PropertyValue INTERRUPTIONPOINT_ISSTARSOURCE = new PropertyValue();
        public PropertyValue INTERRUPTIONPOINT_STARSOURCECROSSREF_NUMBER = new PropertyValue();
        public PropertyValue INTERRUPTIONPOINT_STARSOURCECROSSREF_VERTICAL = new PropertyValue();
        public PropertyValue INTERRUPTIONPOINT_SHOWALLCROSSREFERENCES = new PropertyValue();
        public PropertyValue INTERRUPTIONPOINT_SHOWALLCROSSREFERENCEDESTINATIONS = new PropertyValue();
        public IndexedProperty FUNC_CONNECTIONDESIGNATION = new IndexedProperty();
        public IndexedProperty FUNC_ARTICLE_PARTNR = new IndexedProperty();
        public IndexedProperty FUNC_ARTICLE_VARIANT = new IndexedProperty();
        public IndexedProperty FUNC_ARTICLE_COUNT = new IndexedProperty();
        private readonly Dictionary<int, PropertyValue> bag = new Dictionary<int, PropertyValue>();
        public PropertyValue this[AnyPropertyId id]
        {
            get { PropertyValue v; return bag.TryGetValue(id.AsInt, out v) ? v : new PropertyValue(); }
            set { bag[id.AsInt] = value; }
        }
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

    public class Article
    {
        public bool IsValid = true;
        public string PartNr;
        public string VariantNr = "1";
        public ArticlePropertyList Properties = new ArticlePropertyList();
        public void Create(Project project, string partNr, string variantNr)
        {
            PartNr = partNr;
            VariantNr = variantNr;
            project.ArticlesList.Add(this);
        }
    }

    public class ArticleReference
    {
        public string PartNr;
        public string VariantNr;
        public int Count;
    }

    public class FunctionDefinition
    {
        public FunctionDefinition() { }
        public FunctionDefinition(Project project, FunctionCategory category, short group, short id)
        {
            FunctionCategory = category;
            Group = group;
            Id = id;
        }
        public FunctionCategory FunctionCategory = FunctionCategory.Undefined;
        public short Group;
        public short Id;
        public MultiLangString Name = new MultiLangString();
        public PinPotentialType[] PinPotentialTypes = new PinPotentialType[0];
        public string[] PinDesignations = new string[0];
    }

    public class PinBase
    {
        public enum Directions { Undefined, Up, Down, Left, Right }
        public PointD Location { get; set; }
        public Directions Direction { get; set; }
        public PinPotentialType PinPotential { get; set; }
        public string Name { get; set; }
    }

    public class Placement
    {
        private static int nextId = 1;
        public bool IsValid = true;
        public bool IsPlaced = true;
        public int ObjectIdentifier = nextId++;
        public Page Page { get; set; }
        public PointD Location { get; set; }
        public virtual PointD[] GetBoundingBox()
        {
            return new[] { new PointD(Location.X - 4, Location.Y - 4), new PointD(Location.X + 4, Location.Y + 4) };
        }
        public virtual void Remove() { IsValid = false; }
    }

    public class Group : Placement
    {
        public Placement[] SubPlacements = new Placement[0];
        public void DeepUnGroup() { }
    }

    public class SymbolReference : Placement
    {
        public SymbolVariant SymbolVariant { get; set; }
        public bool UseLocalPropertyPlacements { get; set; }
        public readonly List<G.PropertyPlacement> PropertyPlacementsList = new List<G.PropertyPlacement>();
        public G.PropertyPlacement[] PropertyPlacements { get { return PropertyPlacementsList.ToArray(); } }
        public void SwitchLocalPropertyPlacements(bool value) { UseLocalPropertyPlacements = value; }
        public override PointD[] GetBoundingBox()
        {
            return new[] { new PointD(Location.X - 4, Location.Y - 4), new PointD(Location.X + 4, Location.Y + 4) };
        }
        public static Placement Create(SymbolVariant variant, Page page)
        {
            if (variant.SymbolName == "CDP")
            {
                var cdp = new ConnectionDefinitionPoint { Page = page, SymbolVariant = variant };
                page.AddPlacement(cdp);
                return cdp;
            }
            var fn = new Function { Page = page, SymbolVariant = variant };
            page.AddPlacement(fn);
            return fn;
        }
    }

    public class Function : SymbolReference
    {
        public string Name { get; set; }
        public string VisibleName { get; set; }
        public bool IsMainFunction { get; set; }
        public bool IsTemplate { get; set; }
        public FunctionPropertyList Properties = new FunctionPropertyList();
        public FunctionDefinition FunctionDefinition = new FunctionDefinition();
        public PinBase[] Pins = new[] { new PinBase { Location = new PointD(0, 0), Direction = PinBase.Directions.Down } };
        public readonly List<ArticleReference> ArticleReferenceList = new List<ArticleReference>();
        public ArticleReference[] ArticleReferences { get { return ArticleReferenceList.ToArray(); } }
        public DocumentTypeManager.DocumentType RepresentationType = DocumentTypeManager.DocumentType.Circuit;
        public G.GraphicalPlacement GraphicsObject;
        public PointD[] Bounds;
        public override PointD[] GetBoundingBox()
        {
            return Bounds ?? base.GetBoundingBox();
        }
        public G.GraphicalPlacement GetGraphics() { return GraphicsObject; }
        public DocumentTypeManager.DocumentType ManualPlacementType { get; set; }
        public void AddArticleReference(string partNr, string variant, int count)
        {
            ArticleReferenceList.Add(new ArticleReference { PartNr = partNr, VariantNr = variant, Count = count });
            Properties.FUNC_ARTICLE_PARTNR[1] = partNr;
            Properties.FUNC_ARTICLE_VARIANT[1] = variant;
            Properties.FUNC_ARTICLE_COUNT[1] = count;
        }
        public void RemoveArticleReference(ArticleReference reference)
        {
            ArticleReferenceList.Remove(reference);
        }
    }

    public class ConnectionDefinitionPoint : Function { }
    public class Cable : Function
    {
        public PointD StartPoint;
        public PointD EndPoint;
        public void Create(Project project, Page page, PointD start, PointD end)
        {
            Page = page;
            StartPoint = start;
            EndPoint = end;
            Location = new PointD((start.X + end.X) / 2.0, (start.Y + end.Y) / 2.0);
            page.AddPlacement(this);
        }
    }

    public class InterruptionPoint : SymbolReference
    {
        public string Name { get; set; }
        public bool IsStarSource { get; set; }
        public PinBase.Directions ArrowDirection;
        public FunctionPropertyList Properties = new FunctionPropertyList();
        public Project Project { get { return Page == null ? null : Page.Project; } }
    }

    public class LocationBox : Function { }

    public class PagePropertyList
    {
        public PropertyValue PAGE_GRID = new PropertyValue { Value = 4.0 };
        public PropertyValue PAGE_COUNTER = new PropertyValue();
        public PropertyValue PAGE_NOMINATIOMN = new PropertyValue();
    }

    public class Page
    {
        public bool IsValid = true;
        public Project Project { get; set; }
        public string Name { get; set; }
        public DocumentTypeManager.DocumentType PageType = DocumentTypeManager.DocumentType.Circuit;
        public object ReportBlock { get; set; }
        public double GridSize = 4.0;
        public PointD Size = new PointD(420.0, 297.0);
        public PagePropertyList Properties = new PagePropertyList();
        public readonly List<Placement> PlacementsList = new List<Placement>();
        public Placement[] AllPlacements { get { return PlacementsList.Where(p => p.IsValid).ToArray(); } }
        public Placement[] AllFirstLevelPlacements { get { return PlacementsList.Where(p => p.IsValid).ToArray(); } }
        public Function[] Functions { get { return PlacementsList.OfType<Function>().Where(f => f.IsValid).ToArray(); } }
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
        public void AddPlacement(Placement p) { p.Page = this; PlacementsList.Add(p); }
    }

    public class Project
    {
        public bool IsValid = true;
        public bool IsReadOnly = false;
        public string ProjectFullName { get; set; }
        public string ProjectLinkFilePath { get; set; }
        public readonly List<Page> PagesList = new List<Page>();
        public readonly List<Article> ArticlesList = new List<Article>();
        public readonly List<string> CallLog = new List<string>();
        public Action<Project, bool> OnGenerateConnections;
        public Page[] Pages { get { return PagesList.Where(p => p.IsValid).ToArray(); } }
        public Article[] Articles { get { return ArticlesList.Where(a => a.IsValid).ToArray(); } }
    }

    public class Connection
    {
        public bool IsValid = true;
        public bool IsTemplate = false;
        public readonly List<ConnectionDefinitionPoint> DefPoints = new List<ConnectionDefinitionPoint>();
        public ConnectionDefinitionPoint[] ConnectionDefPoints { get { return DefPoints.ToArray(); } }
    }

    public class DMObjectsFinder
    {
        private readonly Project project;
        public DMObjectsFinder(Project project) { this.project = project; }
        public InterruptionPoint[] GetInterruptionPoints(object filter)
        {
            return project.PagesList.SelectMany(p => p.AllPlacements.OfType<InterruptionPoint>()).ToArray();
        }
        public Function[] GetFunctions(object filter)
        {
            return project.PagesList.SelectMany(p => p.Functions).ToArray();
        }
        public Connection[] GetConnections(object filter) { return new Connection[0]; }
    }
}

namespace Eplan.EplApi.DataModel.EObjects
{
    public class BoxedDevice : Function { }
    public class PLC : Function { }
    public class BusTerminal : Function { }
    public class Terminal : Function
    {
        public bool IsMainTerminal { get; set; }
    }
    public class TerminalStrip : Function { }
}

namespace Eplan.EplApi.DataModel.MasterData
{
    public class SymbolVariant
    {
        public string LibraryName;
        public string SymbolName { get; set; }
        public int VariantNr { get; set; }
        public PinBase[] ConnectionPoints = new PinBase[0];
    }

    public class FunctionDefinitionLibrary
    {
        public FunctionDefinitionLibrary(Project project) { }
        public FunctionDefinition[] FunctionDefinitions { get { return new FunctionDefinition[0]; } }
    }

    public class WindowMacro : IDisposable
    {
        public static class Enums
        {
            public enum RepresentationType { MultiLine = 1, SingleLine = 2, PairCrossReference = 3, Overview = 4, Graphics = 5, ArticlePlacement = 6 }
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

namespace Eplan.EplApi.HEServices
{
    public class Generate
    {
        public void Connections(Project project, bool all)
        {
            project.CallLog.Add("Generate.Connections:" + all);
            if (project.OnGenerateConnections != null) project.OnGenerateConnections(project, all);
        }
    }

    public class Insert
    {
        public enum MoveKind { Absolute }
        public void WindowMacro(string path, WindowMacro.Enums.RepresentationType type, int variant,
            Page page, PointD origin, MoveKind move, WindowMacro.Enums.NumerationMode numeration)
        {
            throw new BaseException("No native macro in stub");
        }
    }
}

namespace Eplan.EplApi.DataModel.Graphics
{
    public enum LineEndType { Flat }
    public struct Pen
    {
        public short ColorId;
        public short StyleId;
        public double PatternLength;
        public double Width;
        public LineEndType LineEndType;
        public Pen(short colorId, short styleId, double patternLength, double width, LineEndType endType)
        {
            ColorId = colorId; StyleId = styleId; PatternLength = patternLength; Width = width; LineEndType = endType;
        }
    }
    public class GraphicalPlacement : Placement
    {
        public Pen Pen = new Pen(0, 0, 1, 0.25, LineEndType.Flat);
    }
    public class Line : GraphicalPlacement
    {
        public void Create(Page page, PointD start, PointD end) { page.AddPlacement(this); }
    }
    public class Rectangle : GraphicalPlacement
    {
        public void Create(Page page) { page.AddPlacement(this); }
        public void SetArea(PointD bl, PointD tr) { Location = bl; }
    }
    public class Arc : GraphicalPlacement
    {
        public double Radius;
        public void Create(Page page) { page.AddPlacement(this); }
        public void SetCircle(PointD center, double radius) { Location = center; Radius = radius; }
    }
    public class TextBase : GraphicalPlacement
    {
        public enum JustificationType { TopLeft, TopCenter, TopRight, MiddleLeft, MiddleCenter, MiddleRight, BottomLeft, BottomCenter, BottomRight }
        public JustificationType Justification;
        public double Height;
        public string Contents;
    }
    public class Text : TextBase { }
    public class PropertyPlacement : TextBase
    {
        public AnyPropertyId DisplayedProperty;
        public bool IsDocked;
        public bool IsVisible = true;
        public void Create(SymbolReference owner, AnyPropertyId prop) { DisplayedProperty = prop; owner.PropertyPlacementsList.Add(this); }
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
            return project == null ? new Article[0] : project.Articles;
        }
        public static Article GetOrCreateProjectArticle(Project project, string partNr, string variant)
        {
            var existing = project.ArticlesList.FirstOrDefault(a =>
                String.Equals(a.PartNr, partNr, StringComparison.OrdinalIgnoreCase) &&
                String.Equals(a.VariantNr, variant, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;
            var art = new Article();
            art.Create(project, partNr, variant);
            return art;
        }
    }

    public static class EplanApiToolkit
    {
        public sealed class CableCoreMap
        {
            private readonly Dictionary<string, string> entries = new Dictionary<string, string>(StringComparer.Ordinal);
            public void Add(ConnectionDefinitionPoint cdp, string core)
            {
                entries[cdp.ObjectIdentifier.ToString(CultureInfo.InvariantCulture)] = core;
            }
            public int Reapply(Project project)
            {
                project.CallLog.Add("CableCoreMap.Reapply:" + entries.Count);
                return entries.Count;
            }
        }

        public static G.PropertyPlacement AppendProperty(SymbolReference symbol, AnyPropertyId prop, PointD offset,
            double height, G.TextBase.JustificationType justify)
        {
            var pp = new G.PropertyPlacement { Location = offset, Height = height, Justification = justify };
            pp.Create(symbol, prop);
            return pp;
        }

        public static IList<G.Line> DashedRectC(Page page, PointD bl, PointD tr, short colorId, double width)
        {
            return new List<G.Line>();
        }

        public static void ApplyLocationPrefixToVisibleNames(IEnumerable<Page> pages)
        {
            var list = pages.ToArray();
            if (list.Length > 0 && list[0].Project != null)
                list[0].Project.CallLog.Add("ApplyLocationPrefixToVisibleNames:" + list.Length);
        }

        public static void NormalizeWireLabelsAndColors(Project project, CableCoreMap cores, Page scopePage,
            Func<Connection, string> colorForWire, Func<Cable, bool> isNetCable)
        {
            project.CallLog.Add("NormalizeWireLabelsAndColors");
            if (cores != null) cores.Reapply(project);
        }
    }

    public enum InterCabinetFeedKind { Power, Control, Network }
    public sealed class InterCabinetFeedSpec { public string FeedId { get; set; } public InterCabinetFeedKind Kind { get; set; } public string SourcePlant { get; set; } public string SourceCabinet { get; set; } public string TargetPlant { get; set; } public string TargetCabinet { get; set; } public string SourcePageCounter { get; set; } public string SourcePageTitle { get; set; } public string TargetPageCounter { get; set; } public string TargetPageTitle { get; set; } public string SourceBreakerTag { get; set; } public string SourceBreakerPart { get; set; } public string SourceStripTag { get; set; } public string CableTag { get; set; } public string CableType { get; set; } public string CableLength { get; set; } public string CablePart { get; set; } public string TargetBreakerTag { get; set; } public string TargetBreakerPart { get; set; } public string Description { get; set; } public string[] Conductors { get; set; } public string[] CoreIds { get; set; } public string[] SourceIncomingNets { get; set; } public string[] TargetBusNets { get; set; } public string[] SourceTerminals { get; set; } public string NetworkPrefix { get; set; } public int ProtectedPoles { get; set; } public string FeedTerminalPart { get; set; } public string NeutralTerminalPart { get; set; } public string EarthTerminalPart { get; set; } public bool TargetBusStarSource { get; set; } }
    public class InterCabinetFeedBatchSpec { public string DefaultPlant { get; set; } public string DefaultSourceCabinet { get; set; } public string DefaultFrame { get; set; } public string SourcePageCounter { get; set; } public string SourcePageTitle { get; set; } public double GridMm { get; set; } public double AreaLeft { get; set; } public double AreaRight { get; set; } public double AreaBottom { get; set; } public double AreaTop { get; set; } public InterCabinetFeedSpec[] Feeds { get; set; } }
    public sealed class InterCabinetFeedBatchConfig : InterCabinetFeedBatchSpec { public EplanApiToolkit.CableCoreMap CoreMap { get; set; } }
    public sealed class InterCabinetFeedBatchResult { public InterCabinetFeedBatchResult() { SourcePages = new List<Page>(); TargetPages = new List<Page>(); } public IList<Page> SourcePages { get; private set; } public IList<Page> TargetPages { get; private set; } }

    public sealed class NetworkIpEntry { public string DeviceTag { get; set; } public string Location { get; set; } public string DeviceName { get; set; } public string ModelOrPart { get; set; } public string InterfaceName { get; set; } public string IpAddress { get; set; } public string SubnetMaskOrPrefix { get; set; } public string Protocol { get; set; } public string DetailPage { get; set; } public string Remark { get; set; } public bool IsExternal { get; set; } }
    public sealed class PlcIpOverviewConfig { public string Plant { get; set; } public string Cabinet { get; set; } public string PageCounter { get; set; } public string PageTitle { get; set; } public string Frame { get; set; } public DocumentTypeManager.DocumentType PageType { get; set; } public string TableTitle { get; set; } public string PlcTag { get; set; } public string PlcName { get; set; } public string PlcPartNumber { get; set; } public string PlcIpAddress { get; set; } public string PlcInterfaceName { get; set; } public string PlcProtocol { get; set; } public string PlcMacroPath { get; set; } public int PlcMacroVariant { get; set; } public bool PlcIsMainFunction { get; set; } public bool IncludePlcMasterInTable { get; set; } public string SupplyPositiveNet { get; set; } public string SupplyZeroNet { get; set; } public string EarthNet { get; set; } public string SupplyPositivePin { get; set; } public string SupplyZeroPin { get; set; } public string EarthPin { get; set; } public string DefaultSubnetPrefix { get; set; } public int FirstPageMaxRows { get; set; } public int ContinuationPageMaxRows { get; set; } public double RowHeightMm { get; set; } public NetworkIpEntry[] ExternalEntries { get; set; } }
    public sealed class PlcIpOverviewResult { public PlcIpOverviewResult() { Pages = new List<Page>(); } public Page MainPage { get; set; } public IList<Page> Pages { get; private set; } }

    public struct RoutingPoint { public double X; public double Y; public RoutingPoint(double x, double y) { X = x; Y = y; } }
    public sealed class RoutingEquipmentOutline { public string SymbolCode { get; set; } public string Name { get; set; } public double X { get; set; } public double Y { get; set; } public double Width { get; set; } public double Height { get; set; } public bool Dashed { get; set; } public short ColorId { get; set; } public double LineWidthMm { get; set; } public bool IncludeInLegend { get; set; } }
    public sealed class RoutingCabinetBox { public string SymbolCode { get; set; } public string Name { get; set; } public double X { get; set; } public double Y { get; set; } public double Width { get; set; } public double Height { get; set; } public bool IsFieldBox { get; set; } public short ColorId { get; set; } public double LineWidthMm { get; set; } public bool IncludeInLegend { get; set; } }
    public enum RoutingPathKind { Power, ControlOrFiber }
    public sealed class RoutingPathSpec { public RoutingPathKind Kind { get; set; } public string Label { get; set; } public RoutingPoint[] Waypoints { get; set; } public double[] SegmentLengthsMeters { get; set; } public bool RequireOrthogonal { get; set; } public bool ShowNodes { get; set; } public bool ShowLengthLabels { get; set; } public short ColorId { get; set; } public double LineWidthMm { get; set; } public double DashMm { get; set; } public double GapMm { get; set; } }
    public enum RoutingLegendLineKind { None, PowerLine, ControlDashedLine, CabinetBox, FieldBox, EquipmentBox }
    public sealed class RoutingLegendRow { public string Symbol { get; set; } public string Name { get; set; } public RoutingLegendLineKind LineKind { get; set; } }
    public class RoutingOverviewSpec { public string Plant { get; set; } public string Cabinet { get; set; } public string PageCounter { get; set; } public string PageTitle { get; set; } public string Frame { get; set; } public RoutingEquipmentOutline[] EquipmentOutlines { get; set; } public RoutingCabinetBox[] Cabinets { get; set; } public RoutingPathSpec[] Routes { get; set; } public RoutingLegendRow[] LegendRows { get; set; } public double LegendOriginX { get; set; } public double LegendTopY { get; set; } public double LegendCol1WidthMm { get; set; } public double LegendCol2WidthMm { get; set; } public double LegendRowHeightMm { get; set; } public string LegendCol1Header { get; set; } public string LegendCol2Header { get; set; } public bool AutoAppendRouteLegend { get; set; } public string[] Notes { get; set; } }
    public sealed class RoutingOverviewConfig : RoutingOverviewSpec { public DocumentTypeManager.DocumentType PageType { get; set; } }
    public sealed class RoutingOverviewResult { public Page Page { get; set; } }

    public static partial class EplanSchematicDsl
    {
        public static readonly List<string> BuilderCalls = new List<string>();
        public static readonly Dictionary<string, object> CapturedConfigs = new Dictionary<string, object>(StringComparer.Ordinal);
        public static readonly List<Tuple<string, double, double>> CapturedAnalogPlacements = new List<Tuple<string, double, double>>();

        public enum TerminalKind { FeedThrough, ProtectiveEarth, Neutral }
        public enum SensorOutput { Pnp, Npn }
        public enum FieldOutputSide { HighSide, LowSide }
        public enum AcInletSystem { SinglePhaseThreeWire = 3, ThreePhaseFiveWire = 5 }
        public enum AcInletLayoutStyle { R05BottomUp, TopDown }
        public enum PowerCombLayoutStyle { R05Industrial, ClassicMirror }
        public enum DrivePowerSupplyKind { SinglePhase = 2, ThreePhase = 3 }
        public enum PinEdgeSide { Top, Bottom }
        public enum DriveKind { DirectOnLine, Reversing, StarDelta, Vfd, Servo }
        public enum RackBaseUnitKind { None, LightNewPotentialGroup, DarkBridgedPotential }
        public enum BackboneMedium { CopperEthernet, SingleModeWdmFiber, MultiModeFiber }
        public enum AnalogSignalKind { TwoWire4To20mA, FourWire4To20mA, Voltage0To10V, RtdPt100ThreeWire, AnalogOutput4To20mA }
        public enum PlcChannelRole { DigitalInput, DigitalOutput, AnalogInput, AnalogOutput }
        public enum PlcFieldDeviceKind { CrossPageOnly, PushButtonNO, PushButtonNC, Sensor3WirePnp, Sensor3WireNpn, RelayCoil, SolenoidValve, PilotLamp, AnalogTransmitter }
        public enum FieldMechanismKind { DoubleCoilCylinder, SingleCoilValve, SensorCluster, HeaterZone }
        public enum SafetyControllerKind { SafetyRelay, SafetyPlcModule }
        public enum OperatorDeviceKind { HmiPanel, StackLight, PushButtonNO, PushButtonNC, IlluminatedButton, SelectorSwitch, EmergencyStop, PilotLamp, PanelMeter }
        public enum DoorCutoutShape { Circular, Rectangular, None }
        public enum FieldLoopKind { SingleSolenoidValve, DualCoilCylinder, Sensor3Wire, ButtonOrLimit, RelayCoil, AlarmOrIndicator }
        public enum ButtonDiContact { PushButton, Selector, DoorSwitch, EmergencyStop, EmergencyStopAuxiliary }
        public sealed class ActuatedContactConfig { public string Symbol, FunctionDefinitionName, Evidence; public int Variant; public ButtonDiContact Actuator; public bool NormallyClosed; }
        public sealed class FieldLoopEntry { public FieldLoopKind Kind; public string Tag, Description, PartNumber, ArticleVariant, StripTag, ControlNet, CommonNet, SupplyNet, RelayContactFeedNet, RelayContactOutputNet, CoilBTag, CoilBDescription, CoilBDoNet, CoilBCableTag, ExtendFeedbackTag, ExtendFeedbackDescription, ExtendFeedbackPartNumber, ExtendFeedbackDiNet, RetractFeedbackTag, RetractFeedbackDescription, RetractFeedbackPartNumber, RetractFeedbackDiNet, FeedbackPositiveNet, FeedbackZeroNet, FeedbackStripTag, FeedbackPinEvidence, PinEvidence, CableTag, CableType, CablePartNumber, SupplyKind, NeutralNet, EarthNet, PeTerminalNumber, PePin, PeCoreId, LocationGroup, LocationLabel; public string[] DevicePins, TerminalNumbers, RelayContactPins, CoilBPins, CoilBTerminalNumbers, CoilBCableCoreIds, ExtendFeedbackPins, ExtendFeedbackTerminalNumbers, RetractFeedbackPins, RetractFeedbackTerminalNumbers, CableCoreIds; public FieldOutputSide OutputSide; public ValveRelayConfig Relay, CoilBRelay; public bool RelayContactNormallyClosed, MagneticSensor, NormallyClosed, MainContact, IncludePe; public SensorOutput FeedbackSensorOutput, SensorOutput; public int SensorVariant, CableWireCount; public int[] SensorNativePinIndices; public ButtonDiContact ButtonContact; public ActuatedContactConfig ActuatedContact; public FieldCableConfig Cable; public double? CableLengthMeters; }
        public sealed class FieldLoopBatchConfig { public string Plant, Location, FieldLocation, Frame, PageTitlePrefix; public int StartPageCounter, MaxColumnsPerPage; public PointD BottomLeft, TopRight; public double GridMm, MinColumnPitchMm, MaxColumnPitchMm, MarginMm, LabelRotateThresholdMm; public bool GroupByLocation; public string[] NoteLines; public K.CableCoreMap CoreMap; public FieldLoopEntry[] Entries; }
        public sealed class FieldLoopBatchResult { public readonly List<Page> Pages = new List<Page>(); }

        public sealed class CircuitBlockResult
        {
            public readonly List<Function> Functions = new List<Function>();
            public readonly List<Terminal> Terminals = new List<Terminal>();
            public readonly List<Cable> Cables = new List<Cable>();
            public readonly List<InterruptionPoint> Interruptions = new List<InterruptionPoint>();
            public readonly Dictionary<string, PointD> Ports = new Dictionary<string, PointD>(StringComparer.Ordinal);
        }

        public static MultiLangString Localized(string text)
        {
            var m = new MultiLangString();
            m.AddString(ISOCode.Language.L_zh_CN, text ?? "");
            return m;
        }

        private static AnyPropertyId Property(int id) { return new AnyPropertyId { AsInt = id }; }
        private static void RequireArea(PointD bl, PointD tr)
        {
            if (!(tr.X > bl.X && tr.Y > bl.Y)) throw new ArgumentException("Invalid area");
        }
        private static SymbolVariant Variant(Page page, string lib, string sym, int v)
        {
            var dirs = new[] { PinBase.Directions.Up, PinBase.Directions.Left, PinBase.Directions.Down, PinBase.Directions.Right };
            if (v < 0 || v >= dirs.Length) throw new KeyNotFoundException("variant");
            return new SymbolVariant { LibraryName = lib, SymbolName = sym, VariantNr = v, ConnectionPoints = new[] { new PinBase { Location = new PointD(0, 0), Direction = dirs[v] } } };
        }
        public static G.PropertyPlacement ShowArticlePartNr(SymbolReference symbol, PointD offset, double height = 1.6,
            G.TextBase.JustificationType justification = G.TextBase.JustificationType.TopLeft)
        {
            AnyPropertyId prop = Properties.Function.FUNC_ARTICLE_PARTNR;
            prop.Index = 1;
            return EplanApiToolkit.AppendProperty(symbol, prop, offset, height, justification);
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
        public static Function PlaceDevice(Page page, string fullTag, string lib, string sym, int v, PointD origin,
            string desc = null, string part = null, string[] pins = null, bool main = true, string articleVariant = "1")
        {
            var sv = Variant(page, lib, sym, v);
            var fn = new Function { Name = fullTag, VisibleName = fullTag, Location = origin, IsMainFunction = main, SymbolVariant = sv, Pins = sv.ConnectionPoints };
            if (desc != null) fn.Properties.FUNC_TEXT = Localized(desc);
            if (!String.IsNullOrWhiteSpace(part)) fn.AddArticleReference(part, articleVariant, 1);
            page.AddPlacement(fn);
            return fn;
        }
        static partial void DriveRegisterCableCrossingHook(Page page, Cable cable, PointD at, string coreId, K.CableCoreMap coreMap, ref bool handled);
        static partial void DriveFinalizeTerminalStripHook(Page page, string stripTag, IEnumerable<Terminal> terminals, string feedPart, string neutralPart, string earthPart, string stripDescription, ref TerminalStrip createdStrip, ref bool handled);
        static partial void PlcRegisterCableCrossingHook(Page page, Cable cable, PointD at, string coreId, K.CableCoreMap coreMap, ref bool handled);
        static partial void OperatorDoorRegisterCableCrossingHook(Page page, Cable cable, PointD at, string coreId, K.CableCoreMap coreMap, ref bool handled);
        static partial void PlcFinalizeTerminalStripHook(Page page, string stripTag, IEnumerable<Terminal> terminals, string feedPart, string neutralPart, string earthPart, string stripDescription, ref TerminalStrip createdStrip, ref bool handled);
        static partial void PlcAddFieldLocationBoxHook(Page page, string plant, string location, PointD bottomLeft, PointD topRight, string caption, ref bool handled);
        public static G.Text AddZoneLabel(Page page, string text, PointD origin, double height = 2.0)
        {
            var t = new G.Text { Contents = text, Location = origin, Height = height };
            page.AddPlacement(t);
            return t;
        }
        public static ConnectionDefinitionPoint AddWireNumber(Page page, string wireNumber, PointD at,
            string color = null, bool visible = true, int variant = 0)
        {
            var cdp = new ConnectionDefinitionPoint { Page = page, Location = at, SymbolVariant = new SymbolVariant { SymbolName = "CDP" } };
            cdp.Properties.CONNECTION_WIRENUMBER = wireNumber;
            cdp.Properties.CONNECTION_DESIGNATION = wireNumber;
            page.AddPlacement(cdp);
            return cdp;
        }
        public static Function AddCorner(Page page, PointD at, bool right, bool up)
        {
            var fn = new Function { Location = at, SymbolVariant = new SymbolVariant { SymbolName = "ANGLE" } };
            page.AddPlacement(fn);
            return fn;
        }
        public static InterruptionPoint AddInterruptionUp(Page page, string name, PointD at, bool star = false)
        {
            var ip = new InterruptionPoint { Name = name, Location = at, IsStarSource = star };
            page.AddPlacement(ip);
            return ip;
        }
        public static InterruptionPoint AddInterruptionDown(Page page, string name, PointD at, bool star = false) { return AddInterruptionUp(page, name, at, star); }
        public static InterruptionPoint AddInterruptionLeft(Page page, string name, PointD at, bool star = false) { return AddInterruptionUp(page, name, at, star); }
        public static InterruptionPoint AddInterruptionRight(Page page, string name, PointD at, bool star = false) { return AddInterruptionUp(page, name, at, star); }
        public static TerminalStrip AddTerminalStrip(Page page, string fullTag, PointD origin, string desc = null)
        {
            var ts = new TerminalStrip { Name = fullTag, VisibleName = fullTag, Location = origin, SymbolVariant = new SymbolVariant { SymbolName = "TDEF" } };
            page.AddPlacement(ts);
            return ts;
        }
        public static LocationBox AddLocationBox(Page page, string plant, string loc, PointD bl, PointD tr, string caption)
        {
            var box = new LocationBox { Name = "=" + plant + "+" + loc, VisibleName = "+" + loc, Location = bl };
            page.AddPlacement(box);
            return box;
        }
        public static Page CreatePage(Project project, string plant, string loc, string counter, string title,
            DocumentTypeManager.DocumentType type = DocumentTypeManager.DocumentType.Circuit, string frame = null, double scale = 1)
        {
            var page = new Page { Project = project, Name = "=" + plant + "+" + loc + "/" + counter, PageType = type };
            page.Properties.PAGE_COUNTER = counter;
            page.Properties.PAGE_NOMINATIOMN = title;
            project.PagesList.Add(page);
            return page;
        }

        // Stub config POCOs matching the real DSL constructors
        public sealed class OverviewBlockSpec { public string Id { get; set; } public string Label { get; set; } public string Category { get; set; } public string ShapeKind; public string ZoneGroup; public double GridX { get; set; } public double GridY { get; set; } public double WidthMm { get; set; } public double HeightMm { get; set; } public string Note { get; set; } public bool DashedBoundary { get; set; } }
        public sealed class RoutingSegmentSpec { public string FromBlockId { get; set; } public string ToBlockId { get; set; } public string Kind { get; set; } public string Label { get; set; } public string CableTag { get; set; } public PointD[] Waypoints { get; set; } }
        public sealed class OverviewAndRoutingConfig { public string Plant { get; set; } public string Location { get; set; } public string Frame { get; set; } public PointD BottomLeft { get; set; } public PointD TopRight { get; set; } public double GridMm { get; set; } public string MechanicalDxfPath { get; set; } public string MechanicalPageCounter { get; set; } public string MechanicalTitle { get; set; } public string MechanicalScaleNote { get; set; } public string DxfEvidence { get; set; } public string RoutingPageCounter { get; set; } public string RoutingTitle { get; set; } public OverviewBlockSpec[] Blocks { get; set; } public RoutingSegmentSpec[] Routes { get; set; } public bool IncludeLegend { get; set; } public string[] SummaryNotes; public string ZoneTitle; }
        public sealed class OverviewAndRoutingResult { public Page MechanicalPage { get; set; } public Page RoutingPage { get; set; } }

        public sealed class MainAcSpdConfig { public string Tag, PartNumber, Description, EarthPin, BackupBreakerTag, BackupBreakerPart, BackupBreakerDescription; public string[] InputPins, BackupBreakerPins; public int BackupBreakerPoles; }
        public sealed class MainAcInletConfig { public PointD BottomLeft, TopRight; public double GridMm; public AcInletSystem System; public AcInletLayoutStyle LayoutStyle = AcInletLayoutStyle.R05BottomUp; public string SupplyCaption; public int BreakerPoles; public string UpstreamTag, UpstreamDescription, UpstreamPart, CableTag, CableType, CableLength, CablePart, StripTag, StripDescription, FeedTerminalPart, NeutralTerminalPart, EarthTerminalPart, BreakerTag, BreakerPart, BreakerDescription, WarningText, PinEvidence; public string[] UpstreamPins, CableCores, Terminals, BreakerPins, OutgoingNets, WireColors, StarSourceNets; public K.CableCoreMap CoreMap; public MainAcSpdConfig Spd; public bool IncludeWarningBox; }

        public sealed class AcFeederBranch { public string BreakerTag, BreakerPart, Description, NeutralSourceNet, NeutralOutgoingNet, PeSourceNet, PeOutgoingNet; public int Poles; public string[] BreakerPins, SourceNets, OutgoingNets, OutgoingColors, StarSourceNets; public bool IncludeNeutralBypass, IncludePe, Spare; }
        public sealed class AcFeederCombConfig { public PointD BottomLeft, TopRight; public double GridMm, MinBranchPitchMm, MaxBranchPitchMm; public string[] BusNets, BusColors; public AcFeederBranch[] Branches; public bool ContinueBusRight; public int MaxBranchesPerPage, StartPageCounter, PageStep; public string Plant, Location, Frame, TitlePrefix, PinEvidence; }
        public sealed class AcFeederPagesResult { public readonly List<Page> Pages = new List<Page>(); }

        public sealed class PowerCombBranch { public int Number, ReturnTargets, PositiveTargets; public string ReturnTerminal, PositiveTerminal, Destination; public bool Spare; }
        public sealed class Power24VCombConfig { public PointD BottomLeft, TopRight; public double GridMm; public int Group; public PowerCombLayoutStyle LayoutStyle = PowerCombLayoutStyle.R05Industrial; public string SupplyMacroPath; public int SupplyMacroVariant; public string AcBreakerTag, SupplyTag, DcBreakerTag, StripTag, AcBreakerPart, SupplyPart, DcBreakerPart, EarthNetwork, EarthPin, ReturnPin, PositivePin, PinEvidence, Note, ReturnColor, PositiveColor, WireCrossSection, ReturnGroupCaption, PositiveGroupCaption; public string[] AcNetworks, AcSupplyPins, AcBreakerPins, DcBreakerPins, NoteLines; public bool ClassII; public PowerCombBranch[] Branches; }
        public sealed class Power24VSubBranchSpec { public int SubNumber, PositiveTargets, ReturnTargets; public string ReturnTerminal, PositiveTerminal, Destination; public bool Spare; }
        public sealed class Power24VSubDistributionSpec { public int ParentBranchNumber, PageNumber; public string TargetLocation, SubStripTag, SubPageTitle, FeedTerminalPart, StripDescription, PositiveColor, ReturnColor, Note; public Power24VSubBranchSpec[] SubBranches; }
        public sealed class Power24VSupplyUnitConfig { public int PageNumber, Group; public string Location, Title, FeedTerminalPart, NeutralTerminalPart, EarthTerminalPart, StripDescription; public Power24VCombConfig Comb; public Power24VSubDistributionSpec[] SubDistributions; }
        public sealed class Power24VTreeConfig { public string Plant, Frame; public int StartPageNumber; public PointD BottomLeft, TopRight; public double GridMm; public Power24VSupplyUnitConfig[] Supplies; }
        public sealed class Power24VTreeResult { public Page[] Pages; }

        public sealed class CabinetUtilityConfig { public PointD BottomLeft, TopRight; public double GridMm; public string IncomingPhaseNet, IncomingNeutralNet, EarthNet, MainBreakerTag, MainBreakerPart, MainBreakerDescription, StripTag, StripDescription, FeedTerminalPart, NeutralTerminalPart, EarthTerminalPart, TransformerTag, TransformerPart, TransformerDescription, SecondaryPhaseNet, SecondaryNeutralNet, LightBreakerTag, LightBreakerPart, DoorSwitchTag, DoorSwitchPart, LightTag, LightPart, LightDescription, SocketBreakerTag, SocketBreakerPart, SocketTag, SocketPart, SocketDescription, FanBreakerTag, FanBreakerPart, FanThermostatTag, FanThermostatPart, FanTag, FanPart, FanDescription, HeaterBreakerTag, HeaterBreakerPart, HeaterThermostatTag, HeaterThermostatPart, HeaterTag, HeaterPart, HeaterDescription, PinEvidence; public int MainBreakerPoles, LightBreakerPoles, SocketBreakerPoles, FanBreakerPoles, HeaterBreakerPoles; public string[] MainBreakerPins, PrimaryPins, SecondaryPins, PrimaryFeedNets, LightBreakerPins, DoorSwitchPins, LightPins, SocketBreakerPins, SocketPins, FanBreakerPins, FanThermostatPins, FanPins, HeaterBreakerPins, HeaterThermostatPins, HeaterPins; public bool HasTransformer, HasCabinetLight, DoorSwitchNormallyClosed, HasServiceSocket, HasCoolingFan, FanThermostatNormallyClosed, HasCabinetHeater, HeaterThermostatNormallyClosed; }
        public sealed class CabinetUtilityPageSpec { public int PageNumber; public string Location, Title; public CabinetUtilityConfig Utility; }
        public sealed class CabinetUtilityBatchConfig { public string Plant, Frame; public int StartPageNumber; public PointD BottomLeft, TopRight; public double GridMm; public CabinetUtilityPageSpec[] Pages; }
        public sealed class CabinetUtilityPagesResult { public Page[] Pages; }

        public sealed class DriveNetworkPort { public string PortPin, PeerNet, CableTag, CableType, Description; public PinEdgeSide Side; public bool IsStarSource; }
        public sealed class VfdBrakeResistorConfig { public string Tag, PartNumber, Description; public string[] DrivePins, ResistorPins; }
        public sealed class VfdControlPin { public string Pin, SignalNet, Description, WireColor; public PinEdgeSide Side; public bool IsStarSource; }
        public sealed class MotorStarterColumnConfig { public PointD Origin; public string BreakerTag, ContactorTag, StripTag, CableTag, MotorTag, BreakerPart, ContactorPart, MotorPart, CablePart, CableType, CableLength, PinEvidence, ProtectionDescription, MotorDescription, CoilCommand, CoilReturn, FieldLocationCaption; public string[] Incoming, Terminals, Cores, BreakerPins, MainContactPins, MotorPins, CoilPins, NoteLines; public K.CableCoreMap CoreMap; }
        public sealed class ReversingStarterConfig { public PointD Origin; public double GridMm; public string BreakerTag, BreakerPart, ProtectionDescription, ForwardContactorTag, ForwardContactorPart, ReverseContactorTag, ReverseContactorPart, StripTag, CableTag, CablePart, CableType, CableLength, MotorTag, MotorPart, MotorDescription, ForwardCommandNet, ReverseCommandNet, CoilReturnNet, PinEvidence; public string[] Incoming, BreakerPins, ForwardMainPins, ReverseMainPins, ForwardCoilPins, ReverseCoilPins, ForwardInterlockPins, ReverseInterlockPins, Terminals, Cores, MotorPins; public K.CableCoreMap CoreMap; }
        public sealed class StarDeltaStarterConfig { public PointD BottomLeft, TopRight; public double GridMm; public string BreakerTag, BreakerPart, ProtectionDescription, MainContactorTag, MainContactorPart, DeltaContactorTag, DeltaContactorPart, StarContactorTag, StarContactorPart, TimerTag, TimerPart, TimerDescription, StripTag, CableTag, CablePart, CableType, CableLength, MotorTag, MotorPart, MotorDescription, StartCommandNet, CoilReturnNet, MotorEarthPin, PinEvidence; public string[] Incoming, BreakerPins, MainContactorPins, DeltaContactorPins, StarContactorPins, MainCoilPins, DeltaCoilPins, StarCoilPins, TimerCoilPins, TimerStarPins, TimerDeltaPins, StarInterlockPins, DeltaInterlockPins, Terminals, Cores, MotorPrimaryPins, MotorSecondaryPins; public K.CableCoreMap CoreMap; }
        public sealed class VfdDriveConfig { public PointD BottomLeft, TopRight; public double GridMm, PowerPinPitchMm, ControlPinPitchMm, SectionGapMm, SidePaddingMm, MinBoxWidthMm, BoxHeightMm; public DrivePowerSupplyKind PowerSupply; public string DriveTag, DrivePart, DriveDescription, DriveMacroPath, BreakerTag, BreakerPart, BreakerDescription, ContactorTag, ContactorPart, ContactorCoilCommandNet, ContactorCoilReturnNet, EarthIncomingNet, InputEarthPin, StripTag, FeedTerminalPart, EarthTerminalPart, CableTag, CableType, CableLength, CablePart, MotorTag, MotorPart, MotorDescription, PinEvidence; public int DriveMacroVariant; public string[] BreakerPins, ContactorMainPins, ContactorCoilPins, PowerIncomingNets, PowerInputPins, PowerOutputPins, Terminals, CableCores, MotorPins, NoteLines; public VfdBrakeResistorConfig BrakeResistor; public VfdControlPin[] ControlPins; public DriveNetworkPort[] NetworkPorts; public bool ShieldedMotorCable; public K.CableCoreMap CoreMap; }
        public sealed class ServoBrakeConfig { public string RelayTag, RelayPart, RelayDescription, CoilCommandNet, CoilReturnNet, BrakeSupplyNet, BrakeReturnNet, BrakeCoilTag, BrakeDescription, BrakeCableTag, BrakeCableType, BrakeCableLength, BrakeCablePart; public string[] DriveBrakeCommandPins, RelayCoilPins, RelayContactPins, MotorBrakePins, BrakeCableCores; public bool CompositePowerCable; }
        public sealed class ServoEncoderConfig { public string CableTag, CableType, CableLength, CablePart, EncoderTag, EncoderPart, EncoderDescription; public int WireCount; public string[] DrivePins, MotorEncoderPins, CoreIds; public bool UseStrandHarness; }
        public sealed class ServoStoConfig { public string Channel1Pin, Channel1Net, Channel2Pin, Channel2Net; public string[] CommonPins, CommonNets; public PinEdgeSide Side; }
        public sealed class ServoDriveConfig { public PointD BottomLeft, TopRight; public double GridMm, PowerPinPitchMm, ControlPinPitchMm, SectionGapMm, SidePaddingMm, MinBoxWidthMm, BoxHeightMm; public DrivePowerSupplyKind PowerSupply; public string DriveTag, DrivePart, DriveDescription, DriveMacroPath, KitNote, FieldLocationCaption, BreakerTag, BreakerPart, BreakerDescription, EarthIncomingNet, InputEarthPin, ControlBreakerTag, ControlBreakerPart, MotorTag, MotorPart, MotorDescription, PowerCableTag, PowerCableType, PowerCableLength, PowerCablePart, PinEvidence; public int DriveMacroVariant; public string[] BreakerPins, PowerIncomingNets, PowerInputPins, ControlPowerNets, ControlPowerPins, ControlBreakerPins, MotorOutputPins, MotorPins, PowerCableCores, HarnessCheckNotes; public K.CableCoreMap CoreMap; public ServoBrakeConfig Brake; public ServoEncoderConfig Encoder; public ServoStoConfig Sto; public DriveNetworkPort[] NetworkPorts; public VfdControlPin[] AuxControlPins; }
        public sealed class DriveBatchEntry { public DriveKind Kind; public string Label; public MotorStarterColumnConfig DirectOnLine; public ReversingStarterConfig Reversing; public StarDeltaStarterConfig StarDelta; public VfdDriveConfig Vfd; public ServoDriveConfig Servo; }
        public sealed class DriveBatchConfig { public string Plant, Location, Frame; public int StartPageCounter, PageStep, MaxDirectOnLinePerPage, MaxReversingPerPage; public PointD BottomLeft, TopRight; public double GridMm, DirectOnLineMinPitchMm, DirectOnLineMaxPitchMm, ReversingMinPitchMm, ReversingMaxPitchMm; public bool GroupByKind; public DriveBatchEntry[] Entries; }
        public sealed class PlannedDriveSlot { public int EntryIndex; public DriveBatchEntry Entry; }
        public sealed class PlannedDrivePage { public int PageCounter; public PlannedDriveSlot[] Slots; }
        public sealed class DriveBatchBuildResult { public readonly List<PlannedDrivePage> Plan = new List<PlannedDrivePage>(); public readonly List<Page> Pages = new List<Page>(); public readonly List<CircuitBlockResult> Blocks = new List<CircuitBlockResult>(); }

        public sealed class HarnessStrandSpec { public string SourcePin, TargetPin, SignalName, CoreId, CoreColor, WireCrossSection; public bool IsShield, IsProtectiveEarth; }
        public sealed class MultiPinHarnessConfig { public PointD BottomLeft, TopRight; public double GridMm; public string SourceDeviceTag, SourceDevicePart, SourceDeviceDescription, SourceConnectorTag, SourceConnectorPart, TargetDeviceTag, TargetDevicePart, TargetDeviceDescription, TargetConnectorTag, TargetConnectorPart, CableTag, CableType, CableLength, CablePartNumber, CableDescription, ShieldEarthNet, PinEvidence; public int WireCount; public K.CableCoreMap CoreMap; public bool IncludeShield, UseCoreIdInDesignation; public HarnessStrandSpec[] Strands; }
        public sealed class MultiPinHarnessPageSpec { public int PageNumber; public string Location, Title; public MultiPinHarnessConfig Harness; }
        public sealed class MultiPinHarnessBatchConfig { public string Plant, Frame; public int StartPageNumber; public PointD BottomLeft, TopRight; public double GridMm; public MultiPinHarnessPageSpec[] Pages; }
        public sealed class MultiPinHarnessPagesResult { public Page[] Pages; }

        public sealed class RackSlotSpec { public int SlotNumber { get; set; } public string ModuleTag { get; set; } public string ModuleType { get; set; } public string PartNumber { get; set; } public string ArticleVariant { get; set; } public string Description { get; set; } public string AddressRange { get; set; } public RackBaseUnitKind BaseUnitKind { get; set; } public string BaseUnitPart { get; set; } public double WidthWeight { get; set; } public string SupplyNet { get; set; } public string ZeroNet { get; set; } public bool IsSpare { get; set; } public bool IsMainFunction { get; set; } }
        public sealed class PlcRackStationSpec { public string StationName { get; set; } public string Location { get; set; } public string IpAddress { get; set; } public string RackTitle { get; set; } public int? PageNumber { get; set; } public RackSlotSpec[] Slots { get; set; } public bool IncludeExpansionReserveSlot { get; set; } public string ExpansionNote { get; set; } }
        public sealed class PlcRackHardwareConfig { public string Plant { get; set; } public string Frame { get; set; } public int StartPageNumber { get; set; } public PointD BottomLeft { get; set; } public PointD TopRight { get; set; } public double GridMm { get; set; } public int MaxSlotsPerPage { get; set; } public DocumentTypeManager.DocumentType PageType { get; set; } public PlcRackStationSpec[] Stations { get; set; } }
        public sealed class PlcRackHardwareResult { public Page[] Pages { get; set; } }

        public sealed class FiberConverterSpec { public string DeviceTag { get; set; } public string PartNumber { get; set; } public string ArticleVariant { get; set; } public string Description { get; set; } public string SideLabel { get; set; } public string CopperPort { get; set; } public string FiberPort { get; set; } public string SupplyNet { get; set; } public string ZeroNet { get; set; } public string EarthNet { get; set; } }
        public sealed class CrossCabinetTrunkSpec { public string TrunkNetName { get; set; } public string SourceCabinet { get; set; } public string SourceSwitchTag { get; set; } public string SourcePort { get; set; } public string TargetCabinet { get; set; } public string TargetSwitchTag { get; set; } public string TargetPort { get; set; } public BackboneMedium Medium { get; set; } public string CableTag { get; set; } public string CableType { get; set; } public string CableLength { get; set; } public string CablePartNumber { get; set; } public string CableArticleVariant { get; set; } public int CableWireCount { get; set; } public string CableDescription { get; set; } public FiberConverterSpec SourceConverter { get; set; } public FiberConverterSpec TargetConverter { get; set; } public K.CableCoreMap CoreMap { get; set; } }
        public sealed class CabinetSwitchPageSpec { public string Location { get; set; } public int? PageNumber { get; set; } public string Title { get; set; } public SwitchTopologyConfig SwitchConfig { get; set; } }
        public sealed class MultiCabinetNetworkConfig { public string Plant { get; set; } public string Frame { get; set; } public int StartPageNumber { get; set; } public PointD BottomLeft { get; set; } public PointD TopRight { get; set; } public double GridMm { get; set; } public CabinetSwitchPageSpec[] Cabinets { get; set; } public CrossCabinetTrunkSpec[] Trunks { get; set; } public K.CableCoreMap CoreMap { get; set; } }
        public sealed class MultiCabinetNetworkResult { public Page[] Pages { get; set; } }

        public sealed class FieldCableConfig { public string Tag, Type, PartNumber; public double? LengthMeters; public int WireCount; public string[] CoreIds; public K.CableCoreMap CoreMap; }
        public sealed class ValveRelayConfig { public string Tag, PartNumber, CoilCommonNet, ValveFeedNet; public string[] CoilPins, ContactPins; public bool NormallyClosed; }
        public sealed class ValveDoLoopConfig { public PointD Origin; public string DeviceTag, Description, PartNumber, StripTag, DoNet, CommonNet; public string[] DevicePins, TerminalNumbers; public FieldCableConfig Cable; public FieldOutputSide OutputSide; public ValveRelayConfig Relay; }
        public sealed class AnalogChannelConfig { public PointD Origin; public string DeviceTag, Description, PartNumber, PlcTag, PlcPlug, PlcPositivePin, PlcNegativePin, PlcThirdPin, Address, StripTag, ShieldTerminal, SupplyNet, ReturnNet, FieldLocation, ShieldEarthNet, PositiveSignalNet, NegativeSignalNet, ThirdSignalNet, DataType, ArticleVariant; public AnalogSignalKind SignalKind; public string[] TerminalNumbers, DevicePins; public FieldCableConfig Cable; public bool UseCrossPageInterruptions; public double GridMm, LanePitchMm; }
        public sealed class PlcPowerPinSpec { public string Plug, Pin, Label, NetName; public bool UpperSide; public short Group, Kind; }
        public sealed class PlcChannelSpec { public PlcChannelRole Role; public string Plug, Pin, Address, Description, FieldDeviceTag, FieldPartNumber, TerminalNumber, WireNumber, CommonNet, OutputContactPageNet, RelayContactTargetNet, CableGroup, FieldBoxCaption, SecondPin, ThirdPin, ShieldTerminal, ShieldEarthNet, SensorPositiveNet, SensorZeroNet, FieldPartVariant; public PlcFieldDeviceKind FieldKind; public string[] FieldPins, ExtraTerminalNumbers, RelayContactPins; public AnalogSignalKind? AnalogKind; }
        public sealed class PlcStationConfig { public string Plant, Location, FieldLocation, Frame, PageTitlePrefix, PlcTag, PlcDescription, PlcPartNumber, PlcArticleVariant, StripTag, StripDescription, TerminalPartNumber, CableTagPrefix, CableType, CableLength, CablePartNumber; public int StartPageNumber, MaxChannelsPerSide; public K.CableCoreMap CoreMap; public double GridMm, AreaLeft, AreaRight, AreaBottom, AreaTop, MinColumnPitchMm, MaxColumnPitchMm, PowerPinPitchMm, BoxBottomY, BoxTopY; public bool RepeatPowerPinsOnAllPages; public bool PlacePowerPinsOnRight { get; set; } public string UpperZoneCaption { get; set; } public string LowerZoneCaption { get; set; } public PlcChannelRole[] AllowedRoles; public bool AllowMixedIoOverride; public PlcPowerPinSpec[] PowerPins; public PlcChannelSpec[] Channels; }

        public sealed class DoubleCoilCylinderConfig { public string StationName, ValveTag, ValvePartNumber, ValveDescription, ExtendCoilLabel, RetractCoilLabel, ExtendDoNet, RetractDoNet, CommonNet, CableTag, CableType, CableLength, CablePartNumber, ExtendSensorTag, ExtendSensorPart, ExtendSensorDiNet, RetractSensorTag, RetractSensorPart, RetractSensorDiNet, SensorPositiveNet, SensorZeroNet, SensorCableTag, SensorCableType, SensorCableLength, SensorCablePart, StripTag, PinEvidence; public FieldOutputSide OutputSide; public string[] ExtendCoilPins, RetractCoilPins, ExtendTerminals, RetractTerminals, ValveCores, ExtendSensorPins, ExtendSensorTerminals, RetractSensorPins, RetractSensorTerminals, SensorCableCores; public SensorOutput SensorOutput; public int[] SensorNativePinIndices; public bool SensorMagnetic; public int SensorVariant; }
        public sealed class SensorFeedbackEntry { public string DeviceTag, Description, PartNumber, PositiveNet, DiNet, ZeroNet, CableTag, CableType, CableLength, CablePartNumber, PinEvidence; public SensorOutput Output; public bool Magnetic, NormallyClosed; public int Variant; public string[] DevicePins, TerminalNumbers, CableCores; public int[] NativePinIndices; }
        public sealed class SingleCoilValveMechanismConfig { public string StationName, PinEvidence; public ValveDoLoopConfig Valve; public SensorFeedbackEntry[] FeedbackSensors; }
        public sealed class SensorClusterItem { public string DeviceTag, Description, PartNumber, DiNet, PinEvidence; public SensorOutput Output; public bool Magnetic, NormallyClosed; public int Variant; public string[] DevicePins, TerminalNumbers; public int[] NativePinIndices; }
        public sealed class SensorClusterConfig { public string ClusterName, PositiveNet, ZeroNet, CableTag, CableType, CableLength, CablePartNumber, StripTag; public string[] CableCores; public SensorClusterItem[] Sensors; }
        public sealed class HeaterZoneConfig { public string ZoneName, BreakerTag, BreakerPart, EarthNet, SsrTag, SsrPart, SsrDescription, ControlDoNet, ControlReturnNet, HeaterTag, HeaterPart, HeaterDescription, CableTag, CableType, CableLength, CablePartNumber, TempSensorTag, TempSensorPart, TempSensorDescription, TempSensorKind, TempCableTag, TempCableType, TempCableLength, TempCablePart, TempShieldTerminal, StripTag, PinEvidence; public int BreakerPoles; public string[] BreakerPins, AcFeedNets, SsrLoadPins, SsrControlPins, HeaterPins, Terminals, CableCores, TempSensorPins, TempTerminals, TempSignalNets, TempCableCores; }
        public sealed class FieldMechanismEntry { public FieldMechanismKind Kind; public string Label; public DoubleCoilCylinderConfig DoubleCoilCylinder; public SingleCoilValveMechanismConfig SingleCoilValve; public SensorClusterConfig SensorCluster; public HeaterZoneConfig HeaterZone; }
        public sealed class FieldMechanismBatchConfig { public string Plant, Location, FieldLocation, Frame, PageTitlePrefix, StripTagPrefix, FeedTerminalPart, NeutralTerminalPart, EarthTerminalPart; public int StartPageNumber, PageStep, MaxColumnsPerPage; public PointD BottomLeft, TopRight; public double GridMm; public string[] NoteLines; public K.CableCoreMap CoreMap; public FieldMechanismEntry[] Entries; }
        public sealed class FieldMechanismBatchResult { public Page[] Pages; }

        public sealed class SafetyEmergencyStopSpec { public string DeviceTag, Description, PartNumber, Location, AuxMonitorDiNet, AuxMonitorPositiveNet, CableTag, CableType, CablePartNumber; public string[] Channel1Pins, Channel2Pins, TerminalsCh1, TerminalsCh2, AuxMonitorPins; }
        public sealed class SafetyDoorSpec { public string DeviceTag, Description, PartNumber, Location, LockUnlockDoNet, LockCommonNet, LockFeedbackDiNet, CableTag, CableType, CablePartNumber; public string[] Channel1Pins, Channel2Pins, TerminalsCh1, TerminalsCh2, LockCoilPins, LockFeedbackPins; public bool HasGuardLock; }
        public sealed class SafetyLightCurtainSpec { public string EmitterTag, ReceiverTag, Description, EmitterPartNumber, ReceiverPartNumber, Location, SupplyNet, ZeroNet, EarthNet, Ossd1Pin, Ossd2Pin, Ossd1Net, Ossd2Net, PinEvidence, CableTag, CableType, CablePartNumber; public string[] EmitterSupplyPins, ReceiverSupplyPins; }
        public sealed class SafetyEdmContactSpec { public string ContactorTag, Description; public string[] Pins; }
        public sealed class SafetyOutputZoneSpec { public string ZoneName, OutputFeed1Net, OutputFeed2Net, Sto1Net, Sto2Net, Contactor1Tag, Contactor1Part, Contactor2Tag, Contactor2Part, CoilReturnNet; public string[] Channel1OutputPins, Channel2OutputPins, TargetDescriptions, Contactor1ContactPins, Contactor1CoilPins, Contactor2ContactPins, Contactor2CoilPins; public int TargetCount; }
        public sealed class SafetyPlcChannelSpec { public string ChannelName, Plug, PinCh1, PinCh2, AddressCh1, AddressCh2, TestPulsePin1, TestPulsePin2, NetCh1, NetCh2, Description; public bool IsOutput; }
        public sealed class SafetySystemConfig { public string Plant, Location, FieldLocation, Frame, PageTitlePrefix, ControllerTag, ControllerPartNumber, ControllerDescription, ControllerMacroPath, MacroDirectory, ChainNetPrefix, SupplyNet, ZeroNet, StripTagPrefix, FeedTerminalPart, EarthTerminalPart, ResetButtonTag, ResetButtonPart, AuxMonitorNet, PinEvidence, SafetyCategoryNote; public int StartPageNumber, MaxInputStationsPerPage, MaxOutputZonesPerPage, ControllerMacroVariant; public bool UseR05CompactLayout = true; public bool AllowMacroFallback = true; public SafetyControllerKind ControllerKind; public string[] SupplyPins, ResetButtonPins, ResetLoopPins, RelayInputPins, AuxMonitorPins, NoteLines; public SafetyEmergencyStopSpec[] EmergencyStops; public SafetyDoorSpec[] SafetyDoors; public SafetyLightCurtainSpec[] LightCurtains; public SafetyEdmContactSpec[] EdmContacts; public SafetyOutputZoneSpec[] OutputZones; public SafetyPlcChannelSpec[] PlcChannels; public PointD BottomLeft, TopRight; public double GridMm; public K.CableCoreMap CoreMap; }
        public sealed class SafetySystemResult { public Page[] Pages; }

        public sealed class OperatorDoorDeviceSpec { public string DeviceTag { get; set; } public OperatorDeviceKind Kind { get; set; } public string Description { get; set; } public string PartNumber { get; set; } public string ArticleVariant { get; set; } public double FaceWidthMm { get; set; } public double FaceHeightMm { get; set; } public DoorCutoutShape CutoutShape { get; set; } public double CutoutWidthMm { get; set; } public double CutoutHeightMm { get; set; } public int RowGroup { get; set; } public string PositiveNet { get; set; } public string ZeroNet { get; set; } public string EarthNet { get; set; } public string DiNet { get; set; } public string SecondDiNet { get; set; } public string[] ContactPins { get; set; } public string[] SecondContactPins { get; set; } public string LampDoNet { get; set; } public string[] LampPins { get; set; } public string LampColor { get; set; } public string[] TierNets { get; set; } public string[] TierLabels { get; set; } public string[] TierPins { get; set; } public string CommonPin { get; set; } public string[] SupplyPins { get; set; } public string SupplyVoltage { get; set; } public string SupplyKind { get; set; } public string EarthPin { get; set; } public string SupplyBreakerTag { get; set; } public string SupplyBreakerPart { get; set; } public string IpAddress { get; set; } public string[] Terminals { get; set; } public string PinEvidence { get; set; } }
        public sealed class OperatorDoorConfig { public string Plant { get; set; } public string CabinetLocation { get; set; } public string DoorLocation { get; set; } public string Frame { get; set; } public string LegendForm { get; set; } public int SchematicStartPage { get; set; } public string SchematicTitlePrefix { get; set; } public int DoorLayoutPage { get; set; } public string DoorLayoutTitle { get; set; } public double DoorWidthMm { get; set; } public double DoorHeightMm { get; set; } public double DoorMarginMm { get; set; } public double HorizontalPitchMm { get; set; } public double VerticalPitchMm { get; set; } public string DxfOverlayPath { get; set; } public PointD DxfOverlayOffset { get; set; } public double DxfOverlayScale { get; set; } public string StripTag { get; set; } public string FeedTerminalPart { get; set; } public string EarthTerminalPart { get; set; } public string DoorCableTag { get; set; } public string DoorCableType { get; set; } public string DoorCableLength { get; set; } public string DoorCablePartNumber { get; set; } public K.CableCoreMap CoreMap { get; set; } public string MacroDirectory { get; set; } public PointD SchematicBottomLeft { get; set; } public PointD SchematicTopRight { get; set; } public double GridMm { get; set; } public int MaxSchematicColumnsPerPage { get; set; } public bool GenerateSchematic { get; set; } public bool GenerateDoorLayout { get; set; } public bool AllowProceduralFallback { get; set; } public string HmiMacroPath; public int HmiMacroVariant; public string[] HmiNoteLines; public string[] DoorNoteLines; public OperatorDoorDeviceSpec[] Devices { get; set; } }
        public sealed class OperatorDoorResult { public Page[] SchematicPages { get; set; } public Page DoorPage { get; set; } }

        public sealed class CabinetPanelOptions { public string Frame { get; set; } public string LegendForm { get; set; } public string MacroDirectory { get; set; } public double PlateWidthMm { get; set; } public double PlateHeightMm { get; set; } public double ShellWidthMm { get; set; } public double ShellHeightMm { get; set; } public int StartPageNumber { get; set; } public double DuctHeightMm { get; set; } public double MinDuctClearanceMm { get; set; } public double DeviceGapMm { get; set; } public double TerminalStripGapMm { get; set; } public double SideMarginMm { get; set; } public double TopBottomMarginMm { get; set; } public int MaxLegendRowsPerPage { get; set; } public bool GroupTerminalStrips { get; set; } public bool IncludeIoReserve { get; set; } public double IoReserveWidthMm { get; set; } public string[] ZoneLabels { get; set; } public IDictionary<string, string> Descriptions { get; set; } public string CabinetPrefix { get; set; } public bool AllowProceduralFallback { get; set; } public bool DrawR05DuctDiagonals { get; set; } public bool DrawDinRails { get; set; } public bool AlternateDenseItemNumbers { get; set; } public string SheetHeaderText { get; set; } public string DuctSpecLabel { get; set; } }
        public sealed class CabinetPanelPageSummary { public string PageName { get; set; } public Page Page { get; set; } }
        public sealed class CabinetPanelResult { public IList<CabinetPanelPageSummary> Pages { get; set; } }

        public sealed class ReportFormSpec { public ReportFormSpec(DocumentTypeManager.DocumentType t, string f, int c) { ReportType = t; FormFileName = f; StartPageCounter = c; } public DocumentTypeManager.DocumentType ReportType { get; set; } public string FormFileName { get; set; } public int StartPageCounter { get; set; } }
        public sealed class StandardReportsConfig { public StandardReportsConfig() { FormOverrides = new Dictionary<DocumentTypeManager.DocumentType, string>(); AdditionalFormDirectories = new string[0]; ReportBandStart = 900; StepPerReportType = 10; PruneUnusedArticles = true; } public string Plant { get; set; } public string Location { get; set; } public string DeliveryMode { get; set; } public bool IncludeTitlePage { get; set; } public bool IncludeTableOfContents { get; set; } public bool IncludePartsSumList { get; set; } public bool IncludeConnectionList { get; set; } public bool IncludeStructIdentifierOverview { get; set; } public IDictionary<DocumentTypeManager.DocumentType, string> FormOverrides { get; set; } public string[] AdditionalFormDirectories { get; set; } public bool AutoDiscoverInstalledForms { get; set; } public int ReportBandStart { get; set; } public int StepPerReportType { get; set; } public bool RefreshTableOfContentsLast { get; set; } public bool FailOnMissingRequired { get; set; } public bool PruneUnusedArticles { get; set; } public IList<ReportFormSpec> FormSpecs { get; set; } }
        public sealed class StandardReportEntry { public DocumentTypeManager.DocumentType ReportType { get; set; } public string Status { get; set; } }
        public sealed class StandardReportsResult { public bool Passed { get; set; } public string DeliveryMode { get; set; } public string[] GeneratedTypes { get; set; } public StandardReportEntry[] Entries { get; set; } }

        // Mock constructor implementations recording calls, configs, pages, interruptions, and cable cores
        public static OverviewAndRoutingResult BuildOverviewAndRoutingPages(Project project, OverviewAndRoutingConfig cfg)
        {
            BuilderCalls.Add("overview"); CapturedConfigs["overview"] = cfg;
            Page mech = !String.IsNullOrWhiteSpace(cfg.MechanicalDxfPath) ? CreatePage(project, cfg.Plant, cfg.Location, "1", cfg.MechanicalTitle, DocumentTypeManager.DocumentType.Graphics) : null;
            Page route = CreatePage(project, cfg.Plant, cfg.Location, "2", cfg.RoutingTitle, DocumentTypeManager.DocumentType.Overview);
            return new OverviewAndRoutingResult { MechanicalPage = mech, RoutingPage = route };
        }
        public static CircuitBlockResult AddMainAcInlet(Page page, MainAcInletConfig cfg)
        {
            BuilderCalls.Add("acInlet:" + page.Name); CapturedConfigs["acInlet"] = cfg;
            if (cfg.OutgoingNets != null)
                for (int i = 0; i < cfg.OutgoingNets.Length; i++)
                    AddInterruptionDown(page, cfg.OutgoingNets[i], new PointD(80 + i * 16, 80));
            var cdp = new ConnectionDefinitionPoint { Name = cfg.CableTag ?? "=P+c01-10W1", Location = new PointD(80, 100) };
            page.AddPlacement(cdp);
            if (cfg.CoreMap != null) cfg.CoreMap.Add(cdp, "BN");
            return new CircuitBlockResult();
        }
        public static AcFeederPagesResult BuildAcFeederPages(Project project, AcFeederCombConfig cfg)
        {
            BuilderCalls.Add("acFeeders"); CapturedConfigs["acFeeders"] = cfg;
            var res = new AcFeederPagesResult();
            res.Pages.Add(CreatePage(project, cfg.Plant, cfg.Location, cfg.StartPageCounter.ToString(CultureInfo.InvariantCulture), cfg.TitlePrefix));
            return res;
        }
        public static Power24VTreeResult BuildPower24VPages(Project project, Power24VTreeConfig cfg)
        {
            BuilderCalls.Add("dcPowerTree"); CapturedConfigs["dcPowerTree"] = cfg;
            var pages = new List<Page>();
            for (int i = 0; i < cfg.Supplies.Length; i++)
            {
                var s = cfg.Supplies[i];
                var p = CreatePage(project, cfg.Plant, s.Location, (s.PageNumber > 0 ? s.PageNumber : cfg.StartPageNumber + i).ToString(CultureInfo.InvariantCulture), s.Title);
                AddInterruptionUp(p, "1L1", new PointD(60, 220));
                AddInterruptionDown(p, "24V0101", new PointD(100, 72));
                AddInterruptionDown(p, "0V0101", new PointD(120, 72));
                pages.Add(p);
            }
            return new Power24VTreeResult { Pages = pages.ToArray() };
        }
        public static CabinetUtilityPagesResult BuildCabinetUtilityPages(Project project, CabinetUtilityBatchConfig cfg)
        {
            BuilderCalls.Add("cabinetUtilities"); CapturedConfigs["cabinetUtilities"] = cfg;
            var p = CreatePage(project, cfg.Plant, cfg.Pages[0].Location, cfg.StartPageNumber.ToString(CultureInfo.InvariantCulture), cfg.Pages[0].Title);
            return new CabinetUtilityPagesResult { Pages = new[] { p } };
        }
        public static DriveBatchBuildResult BuildDrivePages(Project project, DriveBatchConfig cfg)
        {
            BuilderCalls.Add("drives:" + cfg.Entries.Length); CapturedConfigs["drives"] = cfg;
            var res = new DriveBatchBuildResult();
            var page = CreatePage(project, cfg.Plant, cfg.Location, cfg.StartPageCounter.ToString(CultureInfo.InvariantCulture), "Drives");
            res.Pages.Add(page);
            var slots = new List<PlannedDriveSlot>();
            for (int i = 0; i < cfg.Entries.Length; i++)
            {
                slots.Add(new PlannedDriveSlot { EntryIndex = i, Entry = cfg.Entries[i] });
                var block = new CircuitBlockResult();
                if (cfg.Entries[i].Kind == DriveKind.DirectOnLine && cfg.Entries[i].DirectOnLine != null)
                {
                    var t = new Terminal { Name = cfg.Entries[i].DirectOnLine.StripTag + ":1", Location = new PointD(100 + i * 20, 120) };
                    page.AddPlacement(t);
                    block.Terminals.Add(t);
                    AddInterruptionUp(page, "1L1", new PointD(100 + i * 20, 220));
                    AddInterruptionUp(page, "MOTOR_RUN", new PointD(140 + i * 20, 200));
                }
                else if (cfg.Entries[i].Kind == DriveKind.Reversing && cfg.Entries[i].Reversing != null && !String.IsNullOrWhiteSpace(cfg.Entries[i].Reversing.StripTag))
                {
                    var t = new Terminal { Name = cfg.Entries[i].Reversing.StripTag + ":1", Location = new PointD(100 + i * 20, 120) };
                    page.AddPlacement(t);
                    block.Terminals.Add(t);
                }
                else if (cfg.Entries[i].Kind == DriveKind.StarDelta && cfg.Entries[i].StarDelta != null && !String.IsNullOrWhiteSpace(cfg.Entries[i].StarDelta.StripTag))
                {
                    var t = new Terminal { Name = cfg.Entries[i].StarDelta.StripTag + ":1", Location = new PointD(100 + i * 20, 120) };
                    page.AddPlacement(t);
                    block.Terminals.Add(t);
                }
                res.Blocks.Add(block);
            }
            res.Plan.Add(new PlannedDrivePage { PageCounter = cfg.StartPageCounter, Slots = slots.ToArray() });
            return res;
        }
        public static MultiPinHarnessPagesResult BuildMultiPinHarnessPages(Project project, MultiPinHarnessBatchConfig cfg)
        {
            BuilderCalls.Add("harnesses"); CapturedConfigs["harnesses"] = cfg;
            var p = CreatePage(project, cfg.Plant, cfg.Pages[0].Location, cfg.StartPageNumber.ToString(CultureInfo.InvariantCulture), cfg.Pages[0].Title);
            return new MultiPinHarnessPagesResult { Pages = new[] { p } };
        }
        public static PlcRackHardwareResult BuildPlcRackHardwarePages(Project project, PlcRackHardwareConfig cfg)
        {
            BuilderCalls.Add("plcRacks"); CapturedConfigs["plcRacks"] = cfg;
            var p = CreatePage(project, cfg.Plant, cfg.Stations[0].Location, cfg.StartPageNumber.ToString(CultureInfo.InvariantCulture), cfg.Stations[0].RackTitle, cfg.PageType);
            return new PlcRackHardwareResult { Pages = new[] { p } };
        }
        public static MultiCabinetNetworkResult BuildMultiCabinetNetworkPages(Project project, MultiCabinetNetworkConfig cfg)
        {
            BuilderCalls.Add("network:multi"); CapturedConfigs["networkMulti"] = cfg;
            var pages = new List<Page>();
            for (int i = 0; i < cfg.Cabinets.Length; i++)
                pages.Add(CreatePage(project, cfg.Plant, cfg.Cabinets[i].Location, (cfg.Cabinets[i].PageNumber ?? (cfg.StartPageNumber + i)).ToString(CultureInfo.InvariantCulture), cfg.Cabinets[i].Title));
            return new MultiCabinetNetworkResult { Pages = pages.ToArray() };
        }
        public static IList<CircuitBlockResult> BuildPlcPages(Project project, PlcStationConfig cfg)
        {
            BuilderCalls.Add("plcStations"); CapturedConfigs["plcStation"] = cfg;
            var p = CreatePage(project, cfg.Plant, cfg.Location, cfg.StartPageNumber.ToString(CultureInfo.InvariantCulture), cfg.PageTitlePrefix);
            var plcFn = PlaceDevice(p, cfg.PlcTag, "SPECIAL", "PLCC", 0, new PointD(120, 140), cfg.PlcDescription, cfg.PlcPartNumber);
            AddInterruptionUp(p, "24V0101", new PointD(80, 220));
            AddInterruptionDown(p, "0V0101", new PointD(100, 80));
            AddInterruptionDown(p, "MOTOR_RUN", new PointD(260, 80));
            var blk = new CircuitBlockResult();
            blk.Functions.Add(plcFn);
            return new List<CircuitBlockResult> { blk };
        }
        public static CircuitBlockResult AddAnalogChannelLoop(Page page, AnalogChannelConfig cfg)
        {
            BuilderCalls.Add("analog:" + cfg.DeviceTag); CapturedConfigs["analog"] = cfg;
            CapturedAnalogPlacements.Add(Tuple.Create(page.Name, cfg.Origin.X, cfg.Origin.Y));
            return new CircuitBlockResult();
        }
        public static RoutingOverviewResult BuildSystemRoutingOverviewPage(Project project, RoutingOverviewConfig cfg)
        {
            BuilderCalls.Add("routingOverview"); CapturedConfigs["routingOverview"] = cfg;
            var p = CreatePage(project, cfg.Plant, cfg.Cabinet, cfg.PageCounter ?? "2", cfg.PageTitle, cfg.PageType);
            return new RoutingOverviewResult { Page = p };
        }
        public static InterCabinetFeedBatchResult BuildInterCabinetFeederPairs(Project project, InterCabinetFeedBatchConfig cfg)
        {
            BuilderCalls.Add("interCabinetFeeders:" + (cfg.Feeds != null ? cfg.Feeds.Length : 0)); CapturedConfigs["interCabinetFeeders"] = cfg;
            var res = new InterCabinetFeedBatchResult();
            res.SourcePages.Add(CreatePage(project, cfg.DefaultPlant, cfg.DefaultSourceCabinet, cfg.SourcePageCounter ?? "12", cfg.SourcePageTitle));
            if (cfg.Feeds != null && cfg.Feeds.Length > 0)
                res.TargetPages.Add(CreatePage(project, cfg.Feeds[0].TargetPlant ?? cfg.DefaultPlant, cfg.Feeds[0].TargetCabinet ?? "c02", cfg.Feeds[0].TargetPageCounter ?? "10", cfg.Feeds[0].TargetPageTitle ?? "Incoming"));
            return res;
        }
        public static FieldLoopBatchResult BuildFieldLoopPages(Project project, FieldLoopBatchConfig cfg)
        {
            BuilderCalls.Add("fieldLoops:" + (cfg.Entries != null ? cfg.Entries.Length : 0)); CapturedConfigs["fieldLoops"] = cfg;
            var res = new FieldLoopBatchResult();
            res.Pages.Add(CreatePage(project, cfg.Plant, cfg.Location, cfg.StartPageCounter.ToString(CultureInfo.InvariantCulture), cfg.PageTitlePrefix));
            return res;
        }
        public static PlcIpOverviewResult BuildPlcOverviewAndIpTablePage(Project project, PlcIpOverviewConfig cfg)
        {
            BuilderCalls.Add("plcIpOverview"); CapturedConfigs["plcIpOverview"] = cfg;
            var p = CreatePage(project, cfg.Plant, cfg.Cabinet, cfg.PageCounter ?? "100", cfg.PageTitle, cfg.PageType);
            var res = new PlcIpOverviewResult { MainPage = p };
            res.Pages.Add(p);
            return res;
        }
        public static FieldMechanismBatchResult BuildFieldMechanismPages(Project project, FieldMechanismBatchConfig cfg)
        {
            BuilderCalls.Add("fieldMechanisms:" + cfg.Entries.Length); CapturedConfigs["fieldMechanisms"] = cfg;
            var p = CreatePage(project, cfg.Plant, cfg.Location, cfg.StartPageNumber.ToString(CultureInfo.InvariantCulture), cfg.PageTitlePrefix);
            AddInterruptionUp(p, "24V0101", new PointD(120, 220));
            return new FieldMechanismBatchResult { Pages = new[] { p } };
        }
        public static SafetySystemResult BuildSafetyPages(Project project, SafetySystemConfig cfg)
        {
            BuilderCalls.Add("safety:" + cfg.ControllerKind); CapturedConfigs["safety"] = cfg;
            var p = CreatePage(project, cfg.Plant, cfg.Location, cfg.StartPageNumber.ToString(CultureInfo.InvariantCulture), cfg.PageTitlePrefix);
            return new SafetySystemResult { Pages = new[] { p } };
        }
        public static OperatorDoorResult BuildOperatorAndDoorPages(Project project, OperatorDoorConfig cfg)
        {
            BuilderCalls.Add("operatorDoors:" + cfg.Devices.Length); CapturedConfigs["operatorDoors"] = cfg;
            var s = CreatePage(project, cfg.Plant, cfg.CabinetLocation, cfg.SchematicStartPage.ToString(CultureInfo.InvariantCulture), cfg.SchematicTitlePrefix);
            var d = CreatePage(project, cfg.Plant, cfg.DoorLocation, cfg.DoorLayoutPage.ToString(CultureInfo.InvariantCulture), cfg.DoorLayoutTitle, DocumentTypeManager.DocumentType.PanelLayout);
            return new OperatorDoorResult { SchematicPages = new[] { s }, DoorPage = d };
        }
        public static CabinetPanelResult BuildCabinetPanels(Project project, CabinetPanelOptions opts)
        {
            BuilderCalls.Add("panels"); CapturedConfigs["panels"] = opts;
            var p = CreatePage(project, "LINE01", "c01", (opts.StartPageNumber > 0 ? opts.StartPageNumber : 800).ToString(CultureInfo.InvariantCulture), "Panel", DocumentTypeManager.DocumentType.PanelLayout);
            return new CabinetPanelResult { Pages = new List<CabinetPanelPageSummary> { new CabinetPanelPageSummary { Page = p, PageName = p.Name } } };
        }
        public static StandardReportsResult EnsureStandardReports(Project project, StandardReportsConfig cfg)
        {
            BuilderCalls.Add("reports"); CapturedConfigs["reports"] = cfg;
            CreatePage(project, cfg.Plant, cfg.Location, "900", "Table of Contents", DocumentTypeManager.DocumentType.TableOfContents);
            return new StandardReportsResult { Passed = true, DeliveryMode = cfg.DeliveryMode ?? "full-release", GeneratedTypes = new[] { "TableOfContents" }, Entries = new StandardReportEntry[0] };
        }
    }
}

public static class Program
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("ASSERTION FAILED: " + message);
    }

    private static void ExpectThrows<TEx>(Action action, string label) where TEx : Exception
    {
        try { action(); }
        catch (TEx) { return; }
        throw new Exception("Expected " + typeof(TEx).Name + " for: " + label);
    }

    private static void TestValidateExample(string examplePath)
    {
        string json = File.ReadAllText(examplePath, System.Text.Encoding.UTF8);
        var res = D.ValidateBlueprintJson(json);
        Check(res.Valid, "example blueprint must be valid; errors: " + String.Join("; ", res.Errors));
        Check(res.SchemaVersion == 1, "schemaVersion == 1");
        Check(res.Plant == "LINE01", "plant == LINE01");
        Check(res.Location == "c01", "location == c01");
        Check(res.Frame == "STANDARD_IEC_A4_LANDSCAPE", "frame matches");
        Check(res.ArticleCount >= 20, "expected >= 20 articles, got " + res.ArticleCount);
        Check(res.DriveCount == 1, "expected 1 drive");
        Check(res.PlcStationCount == 1, "expected 1 plcStation");
        Check(res.FieldMechanismCount == 1, "expected 1 fieldMechanism");
        var expectedStages = new[] { "hydrate", "overview", "acInlets", "dcPowerTree", "drives", "network", "plcStations", "fieldMechanisms", "safety", "operatorDoors", "panels", "finish" };
        Check(res.PlannedStages.SequenceEqual(expectedStages),
            "planned stages mismatch: " + String.Join(",", res.PlannedStages));
    }

    private static void TestValidateErrors()
    {
        Check(!D.ValidateBlueprintJson("").Valid, "empty rejected");
        Check(!D.ValidateBlueprintJson("{bad json").Valid, "malformed rejected");
        Check(!D.ValidateBlueprintJson("[1,2,3]").Valid, "array root rejected");
        Check(!D.ValidateBlueprintJson("{\"schemaVersion\":2,\"project\":{\"plant\":\"LINE01\"}}").Valid, "schemaVersion 2 rejected");
        Check(!D.ValidateBlueprintJson("{\"schemaVersion\":1,\"project\":{\"plant\":\"COMMON\"}}").Valid, "COMMON plant rejected");
        Check(!D.ValidateBlueprintJson("{\"schemaVersion\":1,\"project\":{\"plant\":\"LINE01\"},\"bogusSection\":{}}").Valid, "unknown section rejected");
        Check(!D.ValidateBlueprintJson("{\"schemaVersion\":1,\"project\":{\"plant\":\"LINE01\"},\"drives\":{\"entries\":[{\"kind\":\"Rocket\"}]}}").Valid, "invalid DriveKind rejected");
        Check(!D.ValidateBlueprintJson("{\"schemaVersion\":1,\"project\":{\"plant\":\"LINE01\"},\"acInlets\":[{\"layoutStyle\":\"BadStyle\"}]}").Valid, "invalid AcInletLayoutStyle rejected");
        Check(!D.ValidateBlueprintJson("{\"schemaVersion\":1,\"project\":{\"plant\":\"LINE01\"},\"dcPowerTree\":{\"supplies\":[{\"comb\":{\"layoutStyle\":\"BadComb\"}}]}}").Valid, "invalid PowerCombLayoutStyle rejected");
        Check(!D.ValidateBlueprintJson("{\"schemaVersion\":1,\"project\":{\"plant\":\"LINE01\",\"bottomLeft\":[100,100],\"topRight\":[50,50]}}").Valid, "inverted area rejected");
    }

    private static void TestAutoBalanceHookInFinishProject()
    {
        var proj = new Project();
        var p10 = D.CreatePage(proj, "LINE01", "c01", "10", "Inlet");
        var p20 = D.CreatePage(proj, "LINE01", "c01", "20", "Power");
        var p50 = D.CreatePage(proj, "LINE01", "c01", "50", "Drive");

        // 3 occurrences of 1L1 with duplicate IsStarSource flags (p20 and p50 both true -> p20 kept, p50 cleared)
        var a1 = D.AddInterruptionDown(p10, "1L1", new PointD(80, 60), false);
        var a2 = D.AddInterruptionUp(p20, "1L1", new PointD(80, 220), true);
        var a3 = D.AddInterruptionUp(p50, "1L1", new PointD(80, 220), true);

        // 3 occurrences of 24V0101 with zero initial IsStarSource flags -> p10 elected in preferred band 10..49
        var b1 = D.AddInterruptionDown(p10, "24V0101", new PointD(100, 60), false);
        var b2 = D.AddInterruptionUp(p20, "24V0101", new PointD(100, 220), false);
        var b3 = D.AddInterruptionUp(p50, "24V0101", new PointD(100, 220), false);

        // 2 occurrences of MOTOR_RUN with wrong IsStarSource=true -> must become false/false!
        var m1 = D.AddInterruptionDown(p20, "MOTOR_RUN", new PointD(120, 60), true);
        var m2 = D.AddInterruptionUp(p50, "MOTOR_RUN", new PointD(120, 220), false);

        bool starWasBalancedBeforeGenerate = false;
        proj.OnGenerateConnections = (p, all) =>
        {
            // Assert hook ran BEFORE Generate.Connections!
            starWasBalancedBeforeGenerate =
                !a1.IsStarSource && a2.IsStarSource && !a3.IsStarSource &&
                b1.IsStarSource && !b2.IsStarSource && !b3.IsStarSource &&
                !m1.IsStarSource && !m2.IsStarSource;
        };

        D.FinishProject(proj);
        Check(starWasBalancedBeforeGenerate, "AutoBalanceInterruptionStars must run BEFORE Generate.Connections");

        // Verify FinishProject finally block clears static preferred star registry for project (M3)
        var regProj = new Project();
        var rp1 = D.CreatePage(regProj, "LINE01", "c01", "10", "P10");
        var rp2 = D.CreatePage(regProj, "LINE01", "c01", "20", "P20");
        var rp3 = D.CreatePage(regProj, "LINE01", "c01", "50", "P50");
        var ri1 = D.AddInterruptionDown(rp1, "CACHE_NET", new PointD(80, 60), false);
        var ri2 = D.AddInterruptionUp(rp2, "CACHE_NET", new PointD(80, 220), false);
        var ri3 = D.AddInterruptionUp(rp3, "CACHE_NET", new PointD(80, 220), false);
        D.MarkPreferredStarSource(ri3);
        D.FinishProject(regProj);
        Check(ri3.IsStarSource && !ri1.IsStarSource && !ri2.IsStarSource, "Marked preferred source must win on first FinishProject");
        // After FinishProject cleared the registry, resetting IsStarSource and re-balancing elects preferred band /10 (ri1), not stale ri3
        ri3.IsStarSource = false;
        D.AutoBalanceInterruptionStars(regProj);
        Check(ri1.IsStarSource && !ri3.IsStarSource, "FinishProject finally must clear interruption star registry so stale preferred markers do not leak");
        D.ClearInterruptionStarRegistry(regProj);

        // Unpaired interruption with ThrowOnUnpairedInterruptions = true must throw BEFORE Generate.Connections
        var unpairedProj = new Project();
        var upPage = D.CreatePage(unpairedProj, "LINE01", "c01", "10", "Unpaired");
        D.AddInterruptionDown(upPage, "ORPHAN_NET", new PointD(80, 60));
        bool genCalled = false;
        unpairedProj.OnGenerateConnections = (p, all) => { genCalled = true; };
        ExpectThrows<InvalidOperationException>(
            () => D.FinishProject(unpairedProj, new D.FinishProjectOptions { ThrowOnUnpairedInterruptions = true }),
            "unpaired interruption with ThrowOnUnpairedInterruptions=true");
        Check(!genCalled, "Generate.Connections must not run when ThrowOnUnpairedInterruptions fails");

        // AutoBalanceInterruptions = false skips balancing
        var skipProj = new Project();
        var sp1 = D.CreatePage(skipProj, "LINE01", "c01", "10", "Skip");
        var sp2 = D.CreatePage(skipProj, "LINE01", "c01", "20", "Skip2");
        var s1 = D.AddInterruptionDown(sp1, "SKIP_NET", new PointD(80, 60), true);
        var s2 = D.AddInterruptionUp(sp2, "SKIP_NET", new PointD(80, 220), true);
        D.FinishProject(skipProj, new D.FinishProjectOptions { AutoBalanceInterruptions = false });
        Check(s1.IsStarSource && s2.IsStarSource, "AutoBalanceInterruptions=false must not modify star flags");
    }

    private static void TestOrchestrateExample(string examplePath)
    {
        D.BuilderCalls.Clear();
        D.CapturedConfigs.Clear();
        var proj = new Project();
        // Simulate EPLAN generating CDPs during Generate.Connections for any AddEthernetSwitchTopology cables
        proj.OnGenerateConnections = (p, all) =>
        {
            foreach (var page in p.PagesList)
            {
                foreach (var cab in page.Functions.OfType<Cable>().ToArray())
                {
                    if (cab.Name != null && cab.Name.Contains("105W"))
                    {
                        var mid = new PointD((cab.StartPoint.X + cab.EndPoint.X) / 2.0, (cab.StartPoint.Y + cab.EndPoint.Y) / 2.0);
                        page.AddPlacement(new ConnectionDefinitionPoint { Location = mid, Name = "" });
                    }
                }
            }
        };

        // With example blueprint's safe default allowProceduralFallback=false and zero vendor macros on disk,
        // atomic preflight MUST refuse BEFORE creating a single page!
        var refusalProj = new Project();
        string refusalMessage = null;
        try
        {
            D.BuildProjectFromBlueprintFile(refusalProj, examplePath);
        }
        catch (InvalidOperationException ex)
        {
            refusalMessage = ex.Message;
        }
        Check(refusalMessage != null && refusalMessage.Contains("MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED"),
            "default allowProceduralFallback=false must fail with MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED, got: " + (refusalMessage ?? "<none>"));
        Check(refusalProj.Pages.Length == 0,
            "Atomic preflight must create ZERO pages on refusal, got: " + refusalProj.Pages.Length);
        Check(D.BuilderCalls.Count == 0,
            "Atomic preflight must invoke ZERO page builders before refusal, got: " + String.Join(",", D.BuilderCalls));

        D.BuilderCalls.Clear();
        D.CapturedConfigs.Clear();
        var res = D.BuildProjectFromBlueprintFile(proj, examplePath, new D.ProjectBlueprintBuildOptions
        {
            AllowProceduralFallback = true
        });
        Check(res.Passed, "example build passed");
        Check(res.Plant == "LINE01", "result.Plant == LINE01");
        Check(res.HydratedArticles == 30, "expected 30 hydrated articles, got " + res.HydratedArticles);
        Check(res.BalanceSummary != null && res.BalanceSummary.TotalGroups >= 3, "BalanceSummary populated");
        Check(res.CoreCount >= 1, "CoreCount >= 1, got " + res.CoreCount);
        Check(res.PagesCreated.Length >= 10, "expected >= 10 pages, got " + res.PagesCreated.Length);
        // Verify /150 existed before /105 network placed its paired overview port!
        int plcIdx = Array.IndexOf(res.ExecutedStages, "plcStations");
        int netIdx = Array.IndexOf(res.ExecutedStages, "network");
        Check(plcIdx >= 0 && netIdx > plcIdx, "network deferred after plcStations for /150 overviewPage resolution");
        var page150 = proj.PagesList.Single(p => p.Name.EndsWith("/150", StringComparison.Ordinal));
        Check(page150.Functions.Any(f => f.SymbolVariant != null && f.SymbolVariant.SymbolName == "NWB1CPPO"),
            "paired NWB1CPPO overview port created on /150");
        // Verify DirectOnLine strip finalized on /50
        var page50 = proj.PagesList.Single(p => p.Name.EndsWith("/50", StringComparison.Ordinal));
        Check(page50.Functions.OfType<TerminalStrip>().Any(ts => ts.Name == "=LINE01+c01-50XT1"),
            "DirectOnLine strip =LINE01+c01-50XT1 finalized");

        // Verify all new R05 blueprint fields propagated accurately into DSL configs
        var ovCfg = (D.OverviewAndRoutingConfig)D.CapturedConfigs["overview"];
        Check(!String.IsNullOrWhiteSpace(ovCfg.ZoneTitle), "overview.ZoneTitle wired");
        Check(ovCfg.SummaryNotes != null && ovCfg.SummaryNotes.Length >= 2, "overview.SummaryNotes wired");
        Check(ovCfg.Blocks[0].ShapeKind == "Cabinet" && ovCfg.Blocks[1].ShapeKind == "Press", "overview.Blocks[].ShapeKind wired");
        Check(!String.IsNullOrWhiteSpace(ovCfg.Blocks[0].ZoneGroup), "overview.Blocks[].ZoneGroup wired");

        var inletCfg = (D.MainAcInletConfig)D.CapturedConfigs["acInlet"];
        Check(inletCfg.LayoutStyle == D.AcInletLayoutStyle.R05BottomUp, "acInlet.LayoutStyle wired");
        Check(!String.IsNullOrWhiteSpace(inletCfg.SupplyCaption), "acInlet.SupplyCaption wired");

        var dcCfg = (D.Power24VTreeConfig)D.CapturedConfigs["dcPowerTree"];
        var combCfg = dcCfg.Supplies[0].Comb;
        Check(combCfg.LayoutStyle == D.PowerCombLayoutStyle.R05Industrial, "dcPowerTree comb.LayoutStyle wired");
        Check(combCfg.WireCrossSection == "1.5mm²", "dcPowerTree comb.WireCrossSection wired");
        Check(combCfg.NoteLines != null && combCfg.NoteLines.Length >= 2, "dcPowerTree comb.NoteLines wired");
        Check(!String.IsNullOrWhiteSpace(combCfg.ReturnGroupCaption) && !String.IsNullOrWhiteSpace(combCfg.PositiveGroupCaption),
            "dcPowerTree comb group captions wired");

        var drvCfg = (D.DriveBatchConfig)D.CapturedConfigs["drives"];
        Check(!String.IsNullOrWhiteSpace(drvCfg.Entries[0].DirectOnLine.FieldLocationCaption), "DOL FieldLocationCaption wired");
        Check(drvCfg.Entries[0].DirectOnLine.NoteLines != null && drvCfg.Entries[0].DirectOnLine.NoteLines.Length >= 1, "DOL NoteLines wired");

        var plcCfg = (D.PlcStationConfig)D.CapturedConfigs["plcStation"];
        Check(plcCfg.PlacePowerPinsOnRight, "plcStation.PlacePowerPinsOnRight wired");
        Check(!String.IsNullOrWhiteSpace(plcCfg.UpperZoneCaption) && !String.IsNullOrWhiteSpace(plcCfg.LowerZoneCaption),
            "plcStation zone captions wired");

        var mechCfg = (D.FieldMechanismBatchConfig)D.CapturedConfigs["fieldMechanisms"];
        Check(mechCfg.NoteLines != null && mechCfg.NoteLines.Length >= 1, "fieldMechanisms.NoteLines wired");

        var safetyCfg = (D.SafetySystemConfig)D.CapturedConfigs["safety"];
        Check(safetyCfg.UseR05CompactLayout, "safety.UseR05CompactLayout wired");
        Check(safetyCfg.NoteLines != null && safetyCfg.NoteLines.Length >= 1, "safety.NoteLines wired");

        var opCfg = (D.OperatorDoorConfig)D.CapturedConfigs["operatorDoors"];
        Check(opCfg.AllowProceduralFallback, "operatorDoors.AllowProceduralFallback received effective true");
        Check(opCfg.HmiNoteLines != null && opCfg.HmiNoteLines.Length >= 1, "operatorDoors.HmiNoteLines wired");
        Check(opCfg.DoorNoteLines != null && opCfg.DoorNoteLines.Length >= 1, "operatorDoors.DoorNoteLines wired");

        var panelCfg = (D.CabinetPanelOptions)D.CapturedConfigs["panels"];
        Check(panelCfg.AllowProceduralFallback, "panels.AllowProceduralFallback received effective true");
        Check(panelCfg.DrawR05DuctDiagonals && panelCfg.DrawDinRails && panelCfg.AlternateDenseItemNumbers,
            "panels R05 toggles wired");
        Check(!String.IsNullOrWhiteSpace(panelCfg.SheetHeaderText) && !String.IsNullOrWhiteSpace(panelCfg.DuctSpecLabel),
            "panels SheetHeaderText and DuctSpecLabel wired");
    }

    private static void TestStrictFallbackPolicy()
    {
        // 1) Hydrate stage must throw when any part has source=needs_user_decision and AllowProceduralFallback=false
        string bpNeedsDecision = "{"
            + "\"schemaVersion\":1,"
            + "\"project\":{\"plant\":\"CELL03\",\"location\":\"c01\",\"allowProceduralFallback\":false,"
            + "\"articles\":[{\"partNumber\":\"GEN.MISSING-01\",\"source\":\"needs_user_decision\",\"requiresUserDecision\":true}]},"
            + "\"operatorDoors\":[{\"schematicStartPage\":700,\"doorLayoutPage\":805,\"hmiMacroPath\":\"hmi.ema\",\"hmiMacroVariant\":2,\"devices\":[{\"deviceTag\":\"700HMI1\",\"kind\":\"HmiPanel\"}]}],"
            + "\"panels\":{\"startPageNumber\":800}"
            + "}";
        ExpectThrows<InvalidOperationException>(
            () => D.BuildProjectFromBlueprintJson(new Project(), bpNeedsDecision),
            "needs_user_decision article throws when allowProceduralFallback=false");

        // 2) With explicit AllowProceduralFallback=true (CLI override), HydrateOptions.ThrowOnNeedsUserDecision=false
        D.CapturedConfigs.Clear();
        var resAllowed = D.BuildProjectFromBlueprintJson(new Project(), bpNeedsDecision,
            new D.ProjectBlueprintBuildOptions { AllowProceduralFallback = true });
        Check(resAllowed.NeedsUserDecisionCount == 1, "NeedsUserDecisionCount recorded when fallback allowed");
        Check(resAllowed.NeedsUserDecisionParts.Length == 1 && resAllowed.NeedsUserDecisionParts[0].Contains("GEN.MISSING-01"),
            "NeedsUserDecisionParts populated");
        var opAllowed = (D.OperatorDoorConfig)D.CapturedConfigs["operatorDoors"];
        Check(opAllowed.AllowProceduralFallback && opAllowed.HmiMacroVariant == 2 && opAllowed.HmiMacroPath.EndsWith("hmi.ema", StringComparison.OrdinalIgnoreCase),
            "operatorDoors macro path/variant and AllowProceduralFallback wired");
        var panelAllowed = (D.CabinetPanelOptions)D.CapturedConfigs["panels"];
        Check(panelAllowed.AllowProceduralFallback, "panels.AllowProceduralFallback true when CLI override set");

        // 3) Atomic preflight checks network (RT=1), operatorDoors (RT=6), and panels (RT=6) BEFORE any page is created,
        //    and passes cleanly with AllowProceduralFallback=false when healthy vendor .ema files exist on disk!
        string tmpMacros = Path.Combine(Path.GetTempPath(), "preflight_macros_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpMacros);
        try
        {
            string healthyRt1Only = "<EplanPxfRoot Type=\"WindowMacro\"><MacroVariant MacroFuncType=\"1\" VariantId=\"0\"><O4><O89 A1651=\"0/0\" A1652=\"40/60\"/><O31 A531=\"2/5\" A532=\"38/5\"/></O4></MacroVariant></EplanPxfRoot>";
            string healthyRt1AndRt6 = "<EplanPxfRoot Type=\"WindowMacro\">"
                + "<MacroVariant MacroFuncType=\"1\" VariantId=\"0\"><O4><O89 A1651=\"0/0\" A1652=\"40/60\"/><O31 A531=\"2/5\" A532=\"38/5\"/></O4></MacroVariant>"
                + "<MacroVariant MacroFuncType=\"6\" VariantId=\"0\"><O4><O89 A1651=\"0/0\" A1652=\"45/100\"/><O31 A531=\"2/5\" A532=\"43/5\"/></O4></MacroVariant>"
                + "</EplanPxfRoot>";
            string healthyRt6 = "<EplanPxfRoot Type=\"WindowMacro\"><MacroVariant MacroFuncType=\"6\" VariantId=\"0\"><O4><O89 A1651=\"0/0\" A1652=\"30/80\"/><O31 A531=\"2/5\" A532=\"28/5\"/></O4></MacroVariant></EplanPxfRoot>";
            string brokenRt6 = "<EplanPxfRoot Type=\"WindowMacro\"><MacroVariant MacroFuncType=\"6\" VariantId=\"0\"><O4><O89 A1651=\"0/0\" A1652=\"30/80\"/><O91 A1671=\"missing-photo.png\"/></O4></MacroVariant></EplanPxfRoot>";

            string swMacro = Path.Combine(tmpMacros, "GEN.SW01.ema");
            string qfMacro = Path.Combine(tmpMacros, "GEN.QF01.ema");
            string sbMacro = Path.Combine(tmpMacros, "GEN.SB01.ema");
            File.WriteAllText(swMacro, healthyRt1Only, System.Text.Encoding.UTF8);
            File.WriteAllText(qfMacro, healthyRt6, System.Text.Encoding.UTF8);
            File.WriteAllText(sbMacro, brokenRt6, System.Text.Encoding.UTF8);

            string bpCleanDefault = "{"
                + "\"schemaVersion\":1,"
                + "\"project\":{\"plant\":\"CELL04\",\"location\":\"c01\",\"articles\":["
                + "  {\"partNumber\":\"GEN.SW01\",\"macroPath\":\"" + swMacro.Replace("\\", "\\\\") + "\"},"
                + "  {\"partNumber\":\"GEN.QF01\",\"groupSymbolMacroPath\":\"" + qfMacro.Replace("\\", "\\\\") + "\"},"
                + "  {\"partNumber\":\"GEN.SB01\",\"groupSymbolMacroPath\":\"" + sbMacro.Replace("\\", "\\\\") + "\"}"
                + "]},"
                + "\"dcPowerTree\":{\"startPageNumber\":20,\"supplies\":[{\"pageNumber\":20,\"location\":\"c01\",\"group\":1,\"comb\":{\"layoutStyle\":\"R05Industrial\",\"acBreakerTag\":\"20QF1\",\"acBreakerPart\":\"GEN.QF01\",\"supplyTag\":\"20PS1\",\"supplyMacroPath\":\"psu.ema\",\"supplyMacroVariant\":1,\"stripTag\":\"20XT1\",\"branches\":[{\"number\":1,\"returnTerminal\":\"1\",\"positiveTerminal\":\"3\",\"destination\":\"PLC\"},{\"number\":2,\"returnTerminal\":\"2\",\"positiveTerminal\":\"4\",\"destination\":\"Spare\",\"spare\":true}]}}]},"
                + "\"drives\":{\"startPageCounter\":50,\"entries\":["
                + "  {\"kind\":\"Vfd\",\"vfd\":{\"driveTag\":\"53U1\",\"driveMacroPath\":\"vfd.ema\",\"driveMacroVariant\":3,\"noteLines\":[\"VFD note\"],\"motorTag\":\"53M1\"}},"
                + "  {\"kind\":\"Servo\",\"servo\":{\"driveTag\":\"54U1\",\"driveMacroPath\":\"srv.ema\",\"driveMacroVariant\":1,\"kitNote\":\"Kit A\",\"fieldLocationCaption\":\"+f01 Axis\",\"harnessCheckNotes\":[\"Check shield\"],\"motorTag\":\"54M1\"}}"
                + "]},"
                + "\"safety\":{\"startPageNumber\":600,\"controllerTag\":\"600KS1\",\"controllerMacroPath\":\"safety.ema\",\"controllerMacroVariant\":4,\"useR05CompactLayout\":false,\"noteLines\":[\"Safety note\"]},"
                + "\"network\":{\"startPageNumber\":105,\"cabinets\":[{\"location\":\"c01\",\"pageNumber\":105,\"switchTag\":\"105SW1\",\"switchPartNumber\":\"GEN.SW01\",\"useR05CardStyle\":true}]},"
                + "\"operatorDoors\":[{\"schematicStartPage\":700,\"doorLayoutPage\":805,\"devices\":[{\"deviceTag\":\"700SB1\",\"partNumber\":\"GEN.SB01\",\"kind\":\"PushButtonNO\"}]}],"
                + "\"panels\":{\"startPageNumber\":800}"
                + "}";

            // 3a) GEN.SB01 has broken RT=6 image and GEN.SW01 lacks RT=6 for panel -> atomic preflight MUST refuse both with 0 pages created!
            var brokenProj = new Project();
            D.BuilderCalls.Clear();
            string brokenErr = null;
            try { D.BuildProjectFromBlueprintJson(brokenProj, bpCleanDefault); }
            catch (InvalidOperationException ex) { brokenErr = ex.Message; }
            Check(brokenErr != null && brokenErr.Contains("MISSING_VENDOR_MACRO_USER_DECISION_REQUIRED")
                && brokenErr.Contains("GEN.SB01") && brokenErr.Contains("GEN.SW01"),
                "Broken door RT=6 and missing switch panel RT=6 must both be refused by preflight, got: " + (brokenErr ?? "<none>"));
            Check(brokenProj.Pages.Length == 0 && D.BuilderCalls.Count == 0,
                "Broken macro preflight refusal must leave ZERO created pages");

            // 3b) Supply healthy RT=1+RT=6 for GEN.SW01 and healthy RT=6 for GEN.SB01 -> default allowProceduralFallback=false succeeds cleanly!
            File.WriteAllText(swMacro, healthyRt1AndRt6, System.Text.Encoding.UTF8);
            File.WriteAllText(sbMacro, healthyRt6, System.Text.Encoding.UTF8);
            D.CapturedConfigs.Clear();
            D.BuildProjectFromBlueprintJson(new Project(), bpCleanDefault, new D.ProjectBlueprintBuildOptions
            {
                MacroDirectory = tmpMacros
            });
            Check(!((D.CabinetPanelOptions)D.CapturedConfigs["panels"]).AllowProceduralFallback, "panels default AllowProceduralFallback=false");
            Check(!((D.OperatorDoorConfig)D.CapturedConfigs["operatorDoors"]).AllowProceduralFallback, "operatorDoors default AllowProceduralFallback=false");
            var netMulti = (D.MultiCabinetNetworkConfig)D.CapturedConfigs["networkMulti"];
            Check(!netMulti.Cabinets[0].SwitchConfig.AllowProceduralFallback, "network default AllowProceduralFallback=false");
            Check(netMulti.Cabinets[0].SwitchConfig.UseR05CardStyle, "network UseR05CardStyle wired");
            var dcNoBreaker = (D.Power24VTreeConfig)D.CapturedConfigs["dcPowerTree"];
            Check(dcNoBreaker.Supplies[0].Comb.DcBreakerTag == null, "optional DcBreakerTag stays null when omitted");
            Check(dcNoBreaker.Supplies[0].Comb.SupplyMacroVariant == 1 && dcNoBreaker.Supplies[0].Comb.SupplyMacroPath.EndsWith("psu.ema", StringComparison.OrdinalIgnoreCase),
                "SupplyMacroPath and SupplyMacroVariant wired");
            var drv2 = (D.DriveBatchConfig)D.CapturedConfigs["drives"];
            Check(drv2.Entries[0].Vfd.DriveMacroVariant == 3 && drv2.Entries[0].Vfd.NoteLines[0] == "VFD note", "VFD R05 fields wired");
            Check(drv2.Entries[1].Servo.DriveMacroVariant == 1 && drv2.Entries[1].Servo.KitNote == "Kit A" &&
                drv2.Entries[1].Servo.FieldLocationCaption == "+f01 Axis" && drv2.Entries[1].Servo.HarnessCheckNotes[0] == "Check shield",
                "Servo R05 fields wired");
            var saf2 = (D.SafetySystemConfig)D.CapturedConfigs["safety"];
            Check(saf2.ControllerMacroVariant == 4 && !saf2.UseR05CompactLayout && saf2.ControllerMacroPath.EndsWith("safety.ema", StringComparison.OrdinalIgnoreCase),
                "Safety R05 fields wired");
        }
        finally
        {
            if (Directory.Exists(tmpMacros)) Directory.Delete(tmpMacros, true);
        }
    }

    private static void TestOrchestrateAll17Stages()
    {
        D.BuilderCalls.Clear();
        D.CapturedConfigs.Clear();
        string tmpDir = Path.Combine(Path.GetTempPath(), "orch17_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            string partsPath = Path.Combine(tmpDir, "resolved-parts.json");
            File.WriteAllText(partsPath, "{\"items\":[{\"partNumber\":\"GEN.PART-A\",\"orderNumber\":\"PART-A\",\"widthMm\":18,\"heightMm\":80,\"depthMm\":70}]}");

            string bp = "{"
                + "\"schemaVersion\":1,"
                + "\"project\":{\"plant\":\"CELL02\",\"location\":\"c01\",\"fieldLocation\":\"f01\",\"frame\":\"STANDARD_IEC_A4_LANDSCAPE\","
                + "\"resolvedPartsPath\":\"resolved-parts.json\",\"articles\":[{\"partNumber\":\"GEN.PART-B\",\"typeNumber\":\"PART-B\"}]},"
                + "\"overview\":{\"blocks\":[{\"id\":\"c01\",\"label\":\"Main\"}],\"routes\":[]},"
                + "\"acInlets\":[{\"pageNumber\":10,\"breakerTag\":\"10QF1\",\"stripTag\":\"10XT1\",\"outgoingNets\":[\"1L1\",\"1L2\",\"1L3\",\"N\",\"PE\"]}],"
                + "\"acFeeders\":{\"startPageCounter\":11,\"busNets\":[\"1L1\",\"1L2\",\"1L3\",\"N\",\"PE\"],\"branches\":[{\"breakerTag\":\"11QF1\",\"poles\":3,\"sourceNets\":[\"1L1\",\"1L2\",\"1L3\"],\"outgoingNets\":[\"2L1\",\"2L2\",\"2L3\"]}]},"
                + "\"dcPowerTree\":{\"startPageNumber\":20,\"supplies\":[{\"pageNumber\":20,\"location\":\"c01\",\"group\":1,\"comb\":{\"acBreakerTag\":\"20QF1\",\"supplyTag\":\"20PS1\",\"dcBreakerTag\":\"20QF2\",\"stripTag\":\"20XT1\",\"branches\":[{\"number\":1,\"returnTerminal\":\"1\",\"positiveTerminal\":\"3\",\"destination\":\"PLC\"},{\"number\":2,\"returnTerminal\":\"2\",\"positiveTerminal\":\"4\",\"destination\":\"Spare\",\"spare\":true}]}}]},"
                + "\"cabinetUtilities\":{\"startPageNumber\":30,\"pages\":[{\"pageNumber\":30,\"location\":\"c01\",\"title\":\"Aux\",\"hasCabinetLight\":true,\"mainBreakerTag\":\"30QF1\"}]},"
                + "\"drives\":{\"startPageCounter\":50,\"entries\":["
                + "  {\"kind\":\"DirectOnLine\",\"label\":\"DOL\",\"directOnLine\":{\"breakerTag\":\"50QF1\",\"contactorTag\":\"50KM1\",\"stripTag\":\"50XT1\",\"motorTag\":\"50M1\"}},"
                + "  {\"kind\":\"Reversing\",\"label\":\"REV\",\"reversing\":{\"breakerTag\":\"51QF1\",\"forwardContactorTag\":\"51KM1\",\"reverseContactorTag\":\"51KM2\",\"motorTag\":\"51M1\"}},"
                + "  {\"kind\":\"StarDelta\",\"label\":\"SD\",\"starDelta\":{\"breakerTag\":\"52QF1\",\"mainContactorTag\":\"52KM1\",\"deltaContactorTag\":\"52KM2\",\"starContactorTag\":\"52KM3\",\"timerTag\":\"52KT1\",\"motorTag\":\"52M1\"}},"
                + "  {\"kind\":\"Vfd\",\"label\":\"VFD\",\"vfd\":{\"driveTag\":\"53U1\",\"motorTag\":\"53M1\",\"brakeResistor\":{\"tag\":\"53R1\"}}},"
                + "  {\"kind\":\"Servo\",\"label\":\"SRV\",\"servo\":{\"driveTag\":\"54U1\",\"motorTag\":\"54M1\",\"sto\":{\"channel1Pin\":\"STO1\",\"channel1Net\":\"STO_A\",\"channel2Pin\":\"STO2\",\"channel2Net\":\"STO_B\"}}}"
                + "]},"
                + "\"harnesses\":{\"startPageNumber\":90,\"pages\":[{\"pageNumber\":90,\"location\":\"c01\",\"title\":\"Harness\",\"cableTag\":\"90W1\",\"strands\":[{\"sourcePin\":\"1\",\"targetPin\":\"1\",\"signalName\":\"SIG1\",\"coreId\":\"1\"}]}]},"
                + "\"plcRacks\":{\"startPageNumber\":100,\"stations\":[{\"stationName\":\"PLC1\",\"location\":\"c01\",\"ipAddress\":\"192.0.2.10\",\"slots\":[{\"slotNumber\":1,\"moduleTag\":\"100PLC1\",\"baseUnitKind\":\"LightNewPotentialGroup\"}]}]},"
                + "\"network\":{\"startPageNumber\":105,\"cabinets\":[{\"location\":\"c01\",\"pageNumber\":105,\"title\":\"Net c01\",\"switchTag\":\"105SW1\"},{\"location\":\"c02\",\"pageNumber\":106,\"title\":\"Net c02\",\"switchTag\":\"106SW1\"}],\"trunks\":[{\"trunkNetName\":\"FIBER_TRUNK\",\"sourceCabinet\":\"c01\",\"sourceSwitchTag\":\"105SW1\",\"sourcePort\":\"P8\",\"targetCabinet\":\"c02\",\"targetSwitchTag\":\"106SW1\",\"targetPort\":\"P8\",\"medium\":\"SingleModeWdmFiber\",\"sourceConverter\":{\"deviceTag\":\"105MC1\"},\"targetConverter\":{\"deviceTag\":\"106MC1\"}}]},"
                + "\"plcStations\":[{\"startPageNumber\":150,\"plcTag\":\"150PLC1\",\"channels\":[{\"role\":\"DigitalInput\",\"plug\":\"X10\",\"pin\":\"1\",\"address\":\"I0.0\"}],\"analogChannels\":[{\"deviceTag\":\"155B1\",\"signalKind\":\"TwoWire4To20mA\",\"address\":\"IW64\",\"cable\":{\"tag\":\"155W1\",\"type\":\"2x0.5\",\"wireCount\":2,\"coreIds\":[\"1\",\"2\"]}}]}],"
                + "\"fieldMechanisms\":{\"startPageNumber\":200,\"entries\":["
                + "  {\"kind\":\"DoubleCoilCylinder\",\"doubleCoilCylinder\":{\"valveTag\":\"200YV1\"}},"
                + "  {\"kind\":\"SingleCoilValve\",\"singleCoilValve\":{\"valve\":{\"deviceTag\":\"201YV1\"}}},"
                + "  {\"kind\":\"SensorCluster\",\"sensorCluster\":{\"clusterName\":\"C1\",\"sensors\":[{\"deviceTag\":\"202BG1\"}]}},"
                + "  {\"kind\":\"HeaterZone\",\"heaterZone\":{\"heaterTag\":\"203EH1\",\"ssrTag\":\"203SSR1\"}}"
                + "]},"
                + "\"safety\":{\"startPageNumber\":600,\"controllerKind\":\"SafetyPlcModule\",\"controllerTag\":\"600FPLC1\",\"lightCurtains\":[{\"emitterTag\":\"600LC1_TX\",\"receiverTag\":\"600LC1_RX\"}],\"safetyDoors\":[{\"deviceTag\":\"600SQ1\",\"hasGuardLock\":true}]},"
                + "\"operatorDoors\":[{\"schematicStartPage\":700,\"doorLayoutPage\":805,\"devices\":[{\"deviceTag\":\"700HMI1\",\"kind\":\"HmiPanel\",\"ipAddress\":\"192.0.2.30\"}]}],"
                + "\"autoPanels\":true,"
                + "\"finish\":{\"autoBalanceInterruptions\":true,\"throwOnUnpairedInterruptions\":false},"
                + "\"reports\":{\"deliveryMode\":\"full-release\",\"includeTableOfContents\":true}"
                + "}";

            string bpPath = Path.Combine(tmpDir, "full17.json");
            File.WriteAllText(bpPath, bp, System.Text.Encoding.UTF8);

            // Default allowProceduralFallback=false without vendor macros must fail in preflight with 0 pages created
            var refusalProj = new Project();
            ExpectThrows<InvalidOperationException>(
                () => D.BuildProjectFromBlueprintFile(refusalProj, bpPath),
                "full17 without vendor macros must refuse in preflight");
            Check(refusalProj.Pages.Length == 0, "full17 preflight refusal must leave 0 pages");

            D.BuilderCalls.Clear();
            D.CapturedConfigs.Clear();
            var proj = new Project();
            var res = D.BuildProjectFromBlueprintFile(proj, bpPath, new D.ProjectBlueprintBuildOptions
            {
                AllowProceduralFallback = true
            });
            var expectedAll17 = new[]
            {
                "hydrate", "overview", "acInlets", "acFeeders", "dcPowerTree", "cabinetUtilities",
                "drives", "harnesses", "plcRacks", "network", "plcStations", "fieldMechanisms",
                "safety", "operatorDoors", "panels", "finish", "reports"
            };
            Check(res.ExecutedStages.SequenceEqual(expectedAll17),
                "Expected all 17 stages in exact canonical order, got: " + String.Join(",", res.ExecutedStages));
            Check(res.HydratedArticles == 2, "Hydrated both resolved-parts.json and inline article, got " + res.HydratedArticles);
            Check(res.ReportSummary != null && res.ReportSummary.Passed, "StandardReports executed and passed");
            Check(D.BuilderCalls.Contains("analog:=CELL02+f01-155B1"), "analog channel loop invoked with qualified tag");
            var drivesCfg = (D.DriveBatchConfig)D.CapturedConfigs["drives"];
            Check(drivesCfg.Entries.Length == 5, "all 5 drive kinds parsed");
            Check(drivesCfg.Entries[4].Servo.Sto.Channel1Net == "STO_A", "servo STO parsed");
            var netMulti = (D.MultiCabinetNetworkConfig)D.CapturedConfigs["networkMulti"];
            Check(netMulti.Trunks.Length == 1 && netMulti.Trunks[0].Medium == D.BackboneMedium.SingleModeWdmFiber, "multi-cabinet fiber trunk parsed");
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    private static void TestGuards()
    {
        ExpectThrows<ArgumentNullException>(() => D.BuildProjectFromBlueprintJson(null, "{}"), "null project");
        ExpectThrows<ArgumentException>(() => D.BuildProjectFromBlueprintJson(new Project { IsValid = false }, "{}"), "invalid project");
        ExpectThrows<InvalidOperationException>(() => D.BuildProjectFromBlueprintJson(new Project { IsReadOnly = true }, "{}"), "readonly project");
        ExpectThrows<InvalidDataException>(() => D.BuildProjectFromBlueprintJson(new Project(), "{\"schemaVersion\":99}"), "invalid blueprint");
        ExpectThrows<FileNotFoundException>(() => D.BuildProjectFromBlueprintFile(new Project(), Path.Combine(Path.GetTempPath(), "no_such_blueprint_" + Guid.NewGuid().ToString("N") + ".json")), "missing file");
    }

    private static void TestV27SemanticValidationAndUpgrades()
    {
        // 1. Cross-stage DUPLICATE_TAG_CONFLICTING_PART: same full device tag with two different parts must be rejected before creating any page!
        string dupConflictBp = "{"
            + "\"schemaVersion\":1,"
            + "\"project\":{\"plant\":\"SYS\",\"location\":\"c01\"},"
            + "\"acFeeders\":{\"startPageCounter\":25,\"branches\":[{\"breakerTag\":\"25QF1\",\"breakerPart\":\"VND.AC-BRK\"}]},"
            + "\"dcPowerTree\":{\"startPageNumber\":24,\"supplies\":[{\"pageNumber\":24,\"comb\":{\"dcBreakerTag\":\"25QF1\",\"dcBreakerPart\":\"VND.DC-BRK\",\"stripTag\":\"24XT1\",\"branches\":[{\"number\":1}]}}]}"
            + "}";
        var dupRes = D.ValidateBlueprintJson(dupConflictBp);
        Check(!dupRes.Valid && dupRes.Errors.Any(e => e.Contains("DUPLICATE_TAG_CONFLICTING_PART") && e.Contains("=SYS+c01-25QF1")),
            "Conflicting part numbers on same full tag must fail with DUPLICATE_TAG_CONFLICTING_PART, got: " + String.Join("; ", dupRes.Errors));
        var dupProj = new Project();
        ExpectThrows<InvalidDataException>(() => D.BuildProjectFromBlueprintJson(dupProj, dupConflictBp), "conflicting part build refused");
        Check(dupProj.Pages.Length == 0, "Conflicting tag/part refusal must leave 0 pages");

        // Same full tag with IDENTICAL part across plcRacks + plcStations is valid!
        string samePartBp = "{"
            + "\"schemaVersion\":1,"
            + "\"project\":{\"plant\":\"SYS\",\"location\":\"c01\"},"
            + "\"plcRacks\":{\"stations\":[{\"stationName\":\"S1\",\"slots\":[{\"slotNumber\":1,\"moduleTag\":\"150PLC1\",\"partNumber\":\"VND.CPU1\"}]}]},"
            + "\"plcStations\":[{\"plcTag\":\"150PLC1\",\"plcPartNumber\":\"VND.CPU1\",\"channels\":[{\"role\":\"DigitalInput\",\"pin\":\"1\",\"address\":\"I0.0\"}]}]"
            + "}";
        var sameRes = D.ValidateBlueprintJson(samePartBp);
        Check(sameRes.Valid, "Same tag with identical part must be valid, got: " + String.Join("; ", sameRes.Errors));

        // 2. PLC DI-only / DO-only module validation (+ allowMixedIoOverride=true escape hatch)
        string diOnlyMismatch = "{"
            + "\"schemaVersion\":1,"
            + "\"project\":{\"plant\":\"SYS\",\"location\":\"c01\"},"
            + "\"plcStations\":[{\"plcTag\":\"151DI1\",\"plcPartNumber\":\"SIE.6ES7131-6BH01-0BA0\",\"channels\":[{\"role\":\"DigitalOutput\",\"pin\":\"1\",\"address\":\"Q0.0\"}]}]"
            + "}";
        var diErr = D.ValidateBlueprintJson(diOnlyMismatch);
        Check(!diErr.Valid && diErr.Errors.Any(e => e.Contains("PLC_MODULE_ROLE_MISMATCH")),
            "DigitalOutput on 6ES7131 DI-only module must fail with PLC_MODULE_ROLE_MISMATCH");

        string doOnlyMismatch = "{"
            + "\"schemaVersion\":1,"
            + "\"project\":{\"plant\":\"SYS\",\"location\":\"c01\"},"
            + "\"plcStations\":[{\"plcTag\":\"152DO1\",\"plcPartNumber\":\"6ES7222-1BH32-0XB0\",\"channels\":[{\"role\":\"DigitalInput\",\"pin\":\"1\",\"address\":\"I0.0\"}]}]"
            + "}";
        var doErr = D.ValidateBlueprintJson(doOnlyMismatch);
        Check(!doErr.Valid && doErr.Errors.Any(e => e.Contains("PLC_MODULE_ROLE_MISMATCH")),
            "DigitalInput on 6ES7222 DO-only module must fail with PLC_MODULE_ROLE_MISMATCH");

        string diOverrideOk = "{"
            + "\"schemaVersion\":1,"
            + "\"project\":{\"plant\":\"SYS\",\"location\":\"c01\"},"
            + "\"plcStations\":[{\"plcTag\":\"151DI1\",\"plcPartNumber\":\"SIE.6ES7131-6BH01-0BA0\",\"allowMixedIoOverride\":true,\"channels\":[{\"role\":\"DigitalOutput\",\"pin\":\"1\",\"address\":\"Q0.0\"}]}]"
            + "}";
        Check(D.ValidateBlueprintJson(diOverrideOk).Valid, "allowMixedIoOverride=true must permit mixed IO");

        // 3. Malformed GetIntArray produces clean validation error (never unhandled FormatException)
        string badIntArrBp = "{"
            + "\"schemaVersion\":1,"
            + "\"project\":{\"plant\":\"SYS\",\"location\":\"c01\"},"
            + "\"fieldMechanisms\":{\"entries\":[{\"kind\":\"DoubleCoilCylinder\",\"doubleCoilCylinder\":{\"valveTag\":\"200YV1\",\"sensorNativePinIndices\":[0,\"not-an-int\",2]}}]}"
            + "}";
        var badIntRes = D.ValidateBlueprintJson(badIntArrBp);
        Check(!badIntRes.Valid && badIntRes.Errors.Any(e => e.Contains("sensorNativePinIndices")),
            "Malformed int array must yield clean validation error, got: " + String.Join("; ", badIntRes.Errors));

        // 4. SwitchTopology RT=1 auto-population + articleVariant consistency in panel preflight +
        //    4 newly wired stages (routingOverview, interCabinetFeeders, fieldLoops, plcIpOverview) +
        //    analogChannels pagination (6 channels -> 2 pages, x <= 300) +
        //    Reversing & StarDelta terminal strip finalization!
        string tmpDir = Path.Combine(Path.GetTempPath(), "orch_v27_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            string rt1SwitchXml = "<EplanPxfRoot Type=\"WindowMacro\"><MacroVariant MacroFuncType=\"1\" VariantId=\"0\"><O4><O89 A1651=\"0/0\" A1652=\"40/60\"/><O31 A531=\"2/5\" A532=\"38/5\"/></O4></MacroVariant></EplanPxfRoot>";
            string rt6SwitchXml = "<EplanPxfRoot Type=\"WindowMacro\"><MacroVariant MacroFuncType=\"6\" VariantId=\"0\"><O4><O89 A1651=\"0/0\" A1652=\"45/100\"/><O31 A531=\"2/5\" A532=\"43/5\"/></O4></MacroVariant></EplanPxfRoot>";
            string rt6Var2Xml = "<EplanPxfRoot Type=\"WindowMacro\"><MacroVariant MacroFuncType=\"6\" VariantId=\"0\"><O4><O89 A1651=\"0/0\" A1652=\"18/85\"/><O31 A531=\"2/5\" A532=\"16/5\"/></O4></MacroVariant></EplanPxfRoot>";
            string swRt1Path = Path.Combine(tmpDir, "SW105.ema");
            string swRt6Path = Path.Combine(tmpDir, "sw105-panel.ema");
            string var2Rt6Path = Path.Combine(tmpDir, "BRK-VAR2-2.ema");
            File.WriteAllText(swRt1Path, rt1SwitchXml, System.Text.Encoding.UTF8);
            File.WriteAllText(swRt6Path, rt6SwitchXml, System.Text.Encoding.UTF8);
            File.WriteAllText(var2Rt6Path, rt6Var2Xml, System.Text.Encoding.UTF8);

            // Notice: JSON omits fallbackMacroPath on switch AND sets panelMacroPath (RT=6 only) on article!
            // Hydration probes MacroDirectory for RT=1 SW105.ema, and ParseSwitchTopologyConfig auto-populates FallbackMacroPath!
            // Also notice: acFeeders breaker uses articleVariant="2", matching BRK-VAR2-2.ema!
            string fullV27Bp = "{"
                + "\"schemaVersion\":1,"
                + "\"project\":{\"plant\":\"V27\",\"location\":\"c01\",\"fieldLocation\":\"f01\",\"articles\":["
                + "  {\"partNumber\":\"VND.SW105\",\"orderNumber\":\"SW105\",\"panelMacroPath\":\"" + swRt6Path.Replace("\\", "\\\\") + "\"},"
                + "  {\"partNumber\":\"VND.BRK-VAR2\",\"variant\":\"2\",\"groupSymbolMacroPath\":\"" + var2Rt6Path.Replace("\\", "\\\\") + "\"}"
                + "]},"
                + "\"routingOverview\":{\"pageCounter\":\"2\",\"equipmentOutlines\":[{\"symbolCode\":\"EQ1\",\"name\":\"Unit1\",\"x\":40,\"y\":120,\"width\":80,\"height\":40}]},\"acFeeders\":{\"startPageCounter\":11,\"branches\":[{\"breakerTag\":\"11QF1\",\"breakerPart\":\"VND.BRK-VAR2\",\"articleVariant\":\"2\"}]},"
                + "\"interCabinetFeeders\":{\"sourcePageCounter\":\"12\",\"feeds\":[{\"feedId\":\"F1\",\"kind\":\"Power\",\"targetCabinet\":\"c02\",\"targetPageCounter\":\"10\"}]},"
                + "\"drives\":{\"startPageCounter\":50,\"feedTerminalPart\":\"VND.TERM\",\"earthTerminalPart\":\"VND.PE\",\"stripDescription\":\"Drive Strip\",\"entries\":["
                + "  {\"kind\":\"Reversing\",\"reversing\":{\"breakerTag\":\"51QF1\",\"stripTag\":\"51XT1\",\"motorTag\":\"51M1\"}},"
                + "  {\"kind\":\"StarDelta\",\"starDelta\":{\"breakerTag\":\"52QF1\",\"stripTag\":\"52XT1\",\"motorTag\":\"52M1\"}}"
                + "]},"
                + "\"network\":{\"startPageNumber\":105,\"cabinets\":[{\"location\":\"c01\",\"pageNumber\":105,\"switchTag\":\"105SW1\",\"switchPartNumber\":\"VND.SW105\"}]},"
                + "\"plcStations\":[{\"startPageNumber\":150,\"plcTag\":\"150PLC1\",\"channels\":[{\"role\":\"DigitalInput\",\"pin\":\"1\",\"address\":\"I0.0\"}],\"analogPageNumber\":155,\"analogChannels\":["
                + "  {\"deviceTag\":\"155B1\",\"signalKind\":\"TwoWire4To20mA\"},"
                + "  {\"deviceTag\":\"155B2\",\"signalKind\":\"TwoWire4To20mA\"},"
                + "  {\"deviceTag\":\"155B3\",\"signalKind\":\"TwoWire4To20mA\"},"
                + "  {\"deviceTag\":\"155B4\",\"signalKind\":\"TwoWire4To20mA\"},"
                + "  {\"deviceTag\":\"155B5\",\"signalKind\":\"TwoWire4To20mA\"},"
                + "  {\"deviceTag\":\"155B6\",\"signalKind\":\"TwoWire4To20mA\"}"
                + "]}],"
                + "\"fieldLoops\":{\"startPageCounter\":210,\"entries\":[{\"kind\":\"SingleSolenoidValve\",\"tag\":\"210YV1\"}]},"
                + "\"plcIpOverview\":{\"pageCounter\":\"100\",\"plcTag\":\"100PLC1\",\"plcIpAddress\":\"192.0.2.10\"},"
                + "\"panels\":{\"startPageNumber\":800,\"allowProceduralFallback\":true},"
                + "\"reports\":{\"deliveryMode\":\"design-review\",\"pruneUnusedArticles\":false}"
                + "}";

            D.BuilderCalls.Clear();
            D.CapturedConfigs.Clear();
            D.CapturedAnalogPlacements.Clear();
            var proj = new Project();
            var res = D.BuildProjectFromBlueprintJson(proj, fullV27Bp, new D.ProjectBlueprintBuildOptions
            {
                MacroDirectory = tmpDir,
                AllowProceduralFallback = false // Proves strict preflight passes with RT=1 + RT=6 dual macros + variant=2!
            });
            Check(res.Passed, "Full v2.7 blueprint build passed");
            Check(res.ExecutedStages.Contains("routingOverview"), "routingOverview stage executed");
            Check(res.ExecutedStages.Contains("interCabinetFeeders"), "interCabinetFeeders stage executed");
            Check(res.ExecutedStages.Contains("fieldLoops"), "fieldLoops stage executed");
            Check(res.ExecutedStages.Contains("plcIpOverview"), "plcIpOverview stage executed");

            // Verify SwitchTopology FallbackMacroPath auto-populated with healthy RT=1 SW105.ema!
            var netMulti = (D.MultiCabinetNetworkConfig)D.CapturedConfigs["networkMulti"];
            Check(String.Equals(netMulti.Cabinets[0].SwitchConfig.FallbackMacroPath, Path.GetFullPath(swRt1Path), StringComparison.OrdinalIgnoreCase),
                "SwitchTopology FallbackMacroPath must auto-populate from RT=1 macro, got: " + (netMulti.Cabinets[0].SwitchConfig.FallbackMacroPath ?? "<null>"));

            // Verify 6 analog channels paginated across 2 pages (/155 and /155.1) with max 4 per page and x <= 300!
            Check(D.CapturedAnalogPlacements.Count == 6, "Expected 6 analog placements");
            Check(D.CapturedAnalogPlacements.Count(p => p.Item1.EndsWith("/155", StringComparison.Ordinal)) == 4,
                "First analog page /155 must hold 4 channels");
            Check(D.CapturedAnalogPlacements.Count(p => p.Item1.EndsWith("/155.1", StringComparison.Ordinal)) == 2,
                "Continuation analog page /155.1 must hold 2 channels");
            Check(D.CapturedAnalogPlacements.All(p => p.Item2 >= 80.0 && p.Item2 <= 300.0),
                "All paginated analog channels must stay within X=80..300 mm");

            // Verify Reversing & StarDelta strips finalized on /50!
            var p50 = proj.PagesList.Single(p => p.Name.EndsWith("/50", StringComparison.Ordinal));
            Check(p50.Functions.OfType<TerminalStrip>().Any(ts => ts.Name == "=V27+c01-51XT1"),
                "Reversing drive strip 51XT1 must be finalized");
            Check(p50.Functions.OfType<TerminalStrip>().Any(ts => ts.Name == "=V27+c01-52XT1"),
                "StarDelta drive strip 52XT1 must be finalized");

            // Verify StandardReportsConfig.PruneUnusedArticles=false forwarded
            var repCfg = (D.StandardReportsConfig)D.CapturedConfigs["reports"];
            Check(!repCfg.PruneUnusedArticles, "reports.pruneUnusedArticles=false forwarded");
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    private static void TestDeferredStandardReportsPostCommit()
    {
        string tmpDir = Path.Combine(Path.GetTempPath(), "orch_defer_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmpDir);
        try
        {
            string bpWithReports = "{"
                + "\"schemaVersion\":1,"
                + "\"project\":{\"plant\":\"DEF1\",\"location\":\"c01\"},"
                + "\"acFeeders\":{\"startPageCounter\":11,\"branches\":[{\"breakerTag\":\"11QF1\"}]},"
                + "\"reports\":{\"deliveryMode\":\"full-release\",\"includeTableOfContents\":true}"
                + "}";
            string bpPath = Path.Combine(tmpDir, "defer.json");
            File.WriteAllText(bpPath, bpWithReports, System.Text.Encoding.UTF8);

            D.BuilderCalls.Clear();
            D.CapturedConfigs.Clear();
            var proj = new Project();
            var opts = new D.ProjectBlueprintBuildOptions
            {
                AllowProceduralFallback = true,
                DeferReportsToPostCommit = true
            };
            var res = D.BuildProjectFromBlueprintFile(proj, bpPath, opts);
            Check(res.Passed, "Deferred build phase must pass");
            Check(res.ExecutedStages.Contains("finish"), "finish stage must run during build");
            Check(!res.ExecutedStages.Contains("reports"), "reports stage must be deferred when DeferReportsToPostCommit=true");
            Check(res.ReportSummary == null, "ReportSummary must remain null before ExecuteDeferredStandardReports");
            Check(!D.BuilderCalls.Contains("reports"), "EnsureStandardReports must not execute inside deferred transaction");

            // Simulate post-commit Generate.Connections + deferred reports execution.
            var repSummary = D.ExecuteDeferredStandardReports(proj, bpPath, opts, res);
            Check(repSummary != null && repSummary.Passed, "ExecuteDeferredStandardReports must run and pass");
            Check(D.BuilderCalls.Contains("reports"), "ExecuteDeferredStandardReports must invoke EnsureStandardReports");
            Check(res.ReportSummary != null && res.ReportSummary.Passed, "Result.ReportSummary must be populated");
            Check(res.ExecutedStages.Contains("reports"), "Result.ExecutedStages must include reports after deferred run");
            Check(res.PagesCreated.Contains("=DEF1+c01/900"), "Result.PagesCreated must include newly generated report pages");

            // Blueprint with reports disabled and RunStandardReports=false must be a clean no-op.
            string bpNoReports = "{"
                + "\"schemaVersion\":1,"
                + "\"project\":{\"plant\":\"DEF2\",\"location\":\"c01\"},"
                + "\"acFeeders\":{\"startPageCounter\":11,\"branches\":[{\"breakerTag\":\"11QF1\"}]}"
                + "}";
            string noRepPath = Path.Combine(tmpDir, "norep.json");
            File.WriteAllText(noRepPath, bpNoReports, System.Text.Encoding.UTF8);
            D.BuilderCalls.Clear();
            var proj2 = new Project();
            var opts2 = new D.ProjectBlueprintBuildOptions { DeferReportsToPostCommit = true, RunStandardReports = false };
            var res2 = D.BuildProjectFromBlueprintFile(proj2, noRepPath, opts2);
            var rep2 = D.ExecuteDeferredStandardReports(proj2, noRepPath, opts2, res2);
            Check(rep2 == null, "Disabled reports must return null from ExecuteDeferredStandardReports");
            Check(!D.BuilderCalls.Contains("reports"), "Disabled reports must not invoke EnsureStandardReports");
            Check(!res2.ExecutedStages.Contains("reports"), "Disabled reports must not add reports to ExecutedStages");
        }
        finally
        {
            if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
        }
    }

    public static int Main(string[] args)
    {
        try
        {
            string mode = args.Length > 0 ? args[0] : "all";
            string extra = args.Length > 1 ? args[1] : "";
            if (mode == "validate_example") TestValidateExample(extra);
            else if (mode == "validate_file")
            {
                var res = D.ValidateBlueprintJson(File.ReadAllText(extra, System.Text.Encoding.UTF8));
                Check(res.Valid, "blueprint file invalid: " + String.Join("; ", res.Errors));
            }
            else if (mode == "validate_errors") TestValidateErrors();
            else if (mode == "auto_balance_hook") TestAutoBalanceHookInFinishProject();
            else if (mode == "orchestrate_example") TestOrchestrateExample(extra);
            else if (mode == "orchestrate_all17") TestOrchestrateAll17Stages();
            else if (mode == "strict_fallback_policy") TestStrictFallbackPolicy();
            else if (mode == "guards") TestGuards();
            else if (mode == "v27_upgrades") TestV27SemanticValidationAndUpgrades();
            else if (mode == "deferred_reports") TestDeferredStandardReportsPostCommit();
            else throw new ArgumentException("Unknown mode: " + mode);
            Console.WriteLine("OK:" + mode);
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


class ProjectOrchestratorHygieneTests(unittest.TestCase):
    def test_orchestrator_csharp5_and_brand_agnostic_hygiene(self):
        code = ORCHESTRATOR.read_text(encoding="utf-8")
        # Zero C# 6+ constructs
        self.assertNotRegex(code, r'\$"')
        self.assertNotRegex(code, r'\?\.')
        self.assertNotRegex(code, r'\?\?=')
        self.assertNotRegex(code, r'\bnameof\s*\(')
        self.assertNotRegex(code, r'\bout\s+var\b')
        # Zero bare catch (Exception)
        self.assertNotRegex(code, r'\bcatch\s*\(\s*Exception\b')
        # Zero local paths or hardcoded vendor models
        self.assertNotRegex(code, r"(?i)(?<![a-z])[a-z]:[\\/]")
        for forbidden in ("6GK5008", "6ES7288", "A9F74316", "GV2ME07", "XB008"):
            self.assertNotIn(forbidden, code)
        # Private helpers isolated inside ProjectOrchestratorCore
        marker = "private static class ProjectOrchestratorCore"
        self.assertIn(marker, code)
        before_core = code[:code.index(marker)]
        self.assertNotRegex(before_core, r'^\s+private\s+static\s+(?!class\s+ProjectOrchestratorCore\b)', re.M)

    def test_example_blueprint_is_clean_rfc5737_and_complete(self):
        data = json.loads(EXAMPLE_BLUEPRINT.read_text(encoding="utf-8"))
        self.assertEqual(data["schemaVersion"], 1)
        self.assertEqual(data["project"]["plant"], "LINE01")
        self.assertIs(data["project"]["allowProceduralFallback"], False)
        self.assertEqual(data["acInlets"][0]["layoutStyle"], "R05BottomUp")
        self.assertEqual(data["dcPowerTree"]["supplies"][0]["comb"]["layoutStyle"], "R05Industrial")
        self.assertTrue(data["dcPowerTree"]["supplies"][0]["comb"]["wireCrossSection"])
        self.assertTrue(data["dcPowerTree"]["supplies"][0]["comb"]["noteLines"])
        self.assertTrue(data["overview"]["summaryNotes"])
        self.assertTrue(data["safety"]["useR05CompactLayout"])
        self.assertEqual(data["safety"]["stripTagPrefix"], "=LINE01+c01-600XT1")
        self.assertTrue(data["panels"]["drawR05DuctDiagonals"])
        for section in (
            "overview", "acInlets", "dcPowerTree", "drives", "network",
            "plcStations", "fieldMechanisms", "safety", "operatorDoors", "panels", "finish"
        ):
            self.assertIn(section, data, f"Missing required example section: {section}")
        self.assertGreaterEqual(len(data["project"]["articles"]), 20)
        # All IP addresses in example blueprint must be RFC 5737 TEST-NET-1 (192.0.2.x)
        text = EXAMPLE_BLUEPRINT.read_text(encoding="utf-8")
        ips = re.findall(r"\b(?:\d{1,3}\.){3}\d{1,3}\b", text)
        self.assertGreaterEqual(len(ips), 3)
        for ip in ips:
            self.assertTrue(ip.startswith("192.0.2."), f"Non-RFC5737 IP found in example blueprint: {ip}")

    def test_launcher_help_lists_build_project_dsl(self):
        launcher = (KIT / "EplanApiLauncher.cs").read_text(encoding="utf-8")
        self.assertIn("build-project-dsl BLUEPRINT.json WORKING.elk REPORT.json", launcher)
        self.assertIn("[--allow-procedural-fallback]", launcher)
        self.assertIn("[--run-reports]", launcher)
        self.assertIn("[--throw-on-unpaired]", launcher)
        self.assertIn("DriveInfo.GetDrives()", launcher)
        self.assertIn('"CPM"', launcher)
        self.assertNotRegex(launcher, r"(?i)(?<![a-z])[a-z]:[\\/]")
        cli = (KIT / "EplanProjectCli.cs").read_text(encoding="utf-8")
        self.assertIn('command == "build-project-dsl"', cli)
        self.assertIn("BuildProjectDslHook", cli)
        dsl_cli = (KIT / "EplanProjectCli.BuildProjectDsl.cs").read_text(encoding="utf-8")
        self.assertIn("BuildProjectFromBlueprintFile", dsl_cli)
        self.assertIn("--allow-procedural-fallback", dsl_cli)
        self.assertIn("--run-reports", dsl_cli)
        self.assertIn("--throw-on-unpaired", dsl_cli)
        self.assertIn("AllowProceduralFallback", dsl_cli)
        self.assertIn("RunStandardReports", dsl_cli)
        self.assertIn("ThrowOnUnpairedInterruptions", dsl_cli)
        self.assertIn("SnapshotProjectPageNames", dsl_cli)
        self.assertIn("RollbackCreatedPages", dsl_cli)
        self.assertIn("DeferReportsToPostCommit = true", dsl_cli)
        self.assertIn("new Generate().Connections(project, true)", dsl_cli)
        self.assertIn("RestoreCableCoreColorsAfterGenerate(project)", dsl_cli)
        self.assertIn("ExecuteDeferredStandardReports", dsl_cli)
        self.assertNotIn("if (!finishAlreadyRan && !reportsAlreadyRan)", dsl_cli)

    @unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
    def test_build_project_dsl_hard_page_rollback_removes_leaked_pages(self):
        dsl_cli_text = (KIT / "EplanProjectCli.BuildProjectDsl.cs").read_text(encoding="utf-8-sig")
        start = dsl_cli_text.index("        internal static HashSet<string> SnapshotProjectPageNames")
        end = dsl_cli_text.rindex("    }")
        methods = dsl_cli_text[start:end]
        harness_src = (
            "using System;\n"
            "using System.Collections.Generic;\n"
            "using System.Linq;\n"
            "namespace Eplan.EplApi.DataModel {\n"
            "    public class Page {\n"
            "        public Project Project;\n"
            "        public string Name;\n"
            "        public bool IsValid = true;\n"
            "        public void Remove() { IsValid = false; if (Project != null) Project.PagesList.Remove(this); }\n"
            "    }\n"
            "    public class Project {\n"
            "        public bool IsValid = true;\n"
            "        public readonly List<Page> PagesList = new List<Page>();\n"
            "        public Page[] Pages { get { return PagesList.Where(p => p.IsValid).ToArray(); } }\n"
            "    }\n"
            "    public class Transaction : IDisposable {\n"
            "        public static int Commits;\n"
            "        public static int Disposals;\n"
            "        public void Commit() { Commits++; }\n"
            "        public void Dispose() { Disposals++; }\n"
            "    }\n"
            "    public class TransactionManager {\n"
            "        public Transaction CreateTransaction() { return new Transaction(); }\n"
            "    }\n"
            "}\n"
            "namespace EplanEngineering.Runtime {\n"
            "    using Eplan.EplApi.DataModel;\n"
            "    public static class RollbackTestHarness {\n"
            + methods +
            "\n        public static int Main() {\n"
            "            var project = new Project();\n"
            "            var existing = new Page { Project = project, Name = \"=LINE01+c01/1\" };\n"
            "            project.PagesList.Add(existing);\n"
            "            var snap = SnapshotProjectPageNames(project);\n"
            "            if (snap.Count != 1 || !snap.Contains(\"=LINE01+c01/1\")) throw new Exception(\"snapshot mismatch\");\n"
            "            foreach (string c in new[] { \"2\", \"10\", \"20\", \"50\", \"150\" })\n"
            "                project.PagesList.Add(new Page { Project = project, Name = \"=LINE01+c01/\" + c });\n"
            "            int removed = RollbackCreatedPages(project, snap);\n"
            "            if (removed != 5) throw new Exception(\"expected 5 rolled back pages, got \" + removed);\n"
            "            if (project.Pages.Length != 1 || project.Pages[0].Name != \"=LINE01+c01/1\")\n"
            "                throw new Exception(\"only pre-existing page must remain\");\n"
            "            if (Transaction.Commits != 1 || Transaction.Disposals != 1)\n"
            "                throw new Exception(\"rollback must commit deletion in a dedicated cleanup transaction\");\n"
            "            if (RollbackCreatedPages(project, snap) != 0 || Transaction.Commits != 1)\n"
            "                throw new Exception(\"idle rollback must not start another transaction\");\n"
            "            Console.WriteLine(\"OK:rollback\");\n"
            "            return 0;\n"
            "        }\n"
            "    }\n"
            "}\n"
        )
        with tempfile.TemporaryDirectory() as tmp:
            src = Path(tmp) / "RollbackTest.cs"
            exe = Path(tmp) / "RollbackTest.exe"
            src.write_text(harness_src, encoding="utf-8")
            comp = subprocess.run(
                [str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001", f"/out:{exe}", str(src)],
                capture_output=True, text=True, errors="replace", timeout=40,
            )
            self.assertEqual(comp.returncode, 0, comp.stdout + comp.stderr)
            run = subprocess.run([str(exe)], capture_output=True, text=True, errors="replace", timeout=30)
            self.assertEqual(run.returncode, 0, run.stdout + run.stderr)
            self.assertIn("OK:rollback", run.stdout)


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class ProjectOrchestratorRuntimeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.workdir = Path(tmp.name)
        harness = cls.workdir / "OrchestratorSmoke.cs"
        harness.write_text(STUBS_AND_HARNESS, encoding="utf-8")
        cls.exe = cls.workdir / "OrchestratorSmoke.exe"
        cmd = [
            str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001",
            "/target:exe", f"/out:{cls.exe}",
            "/reference:System.Web.Extensions.dll",
            str(ORCHESTRATOR),
            str(NETWORK_FINISH),
            str(AUTO_BALANCE),
            str(KIT / "CableTerminalRules.cs"),
            str(harness),
        ]
        res = subprocess.run(cmd, capture_output=True, text=True, errors="replace", timeout=60)
        if res.returncode != 0:
            raise AssertionError("Failed to compile orchestrator runtime test harness:\n" + res.stdout + res.stderr)

    def run_case(self, mode, extra=None):
        argv = [str(self.exe), mode]
        if extra is not None:
            argv.append(str(extra))
        res = subprocess.run(argv, capture_output=True, text=True, errors="replace", timeout=30)
        self.assertEqual(res.returncode, 0, f"Case '{mode}' failed:\n{res.stdout}\n{res.stderr}")
        self.assertIn(f"OK:{mode}", res.stdout)

    def test_validate_example_blueprint(self):
        self.run_case("validate_example", EXAMPLE_BLUEPRINT)

    def test_validate_rejects_malformed_and_invalid_schemas(self):
        self.run_case("validate_errors")

    def test_finish_project_auto_balance_hook_runs_before_generate_connections(self):
        self.run_case("auto_balance_hook")

    def test_orchestrate_example_blueprint_end_to_end(self):
        self.run_case("orchestrate_example", EXAMPLE_BLUEPRINT)

    def test_orchestrate_all_17_stages_in_canonical_order(self):
        self.run_case("orchestrate_all17")

    def test_strict_no_silent_procedural_fallback_policy(self):
        self.run_case("strict_fallback_policy")

    def test_orchestrator_input_guards(self):
        self.run_case("guards")

    def test_v27_semantic_validation_switch_rt1_and_new_stages(self):
        self.run_case("v27_upgrades")

    def test_deferred_standard_reports_post_commit(self):
        self.run_case("deferred_reports")


class R01ToBlueprintCompilerTests(unittest.TestCase):
    def _build_sample_r01(self, path: Path) -> None:
        generate_intake_template.generate(path, include_examples=False)
        book = openpyxl.load_workbook(path)

        def put(sheet, row, values):
            for col, val in values.items():
                book[sheet].cell(row, col + 1, val)

        put("设备工位", 7, {0: "正式", 1: "ST01", 2: "LINE01", 3: "Conveyor Station", 4: "Material transfer", 5: "LINE01", 6: "Cell A"})
        put("箱柜", 7, {0: "正式", 1: "c01", 2: "Main Control Cabinet", 3: "主电柜", 4: "ST01", 6: "Floor", 7: "无", 9: 700, 10: 700, 11: 300})
        for row, ident, cat, text, status, model, brand, face, net in [
            (7, "10QF1", "断路器", "总进线开关", "已确定", "A9F74316", "SE", "柜内", ""),
            (8, "20PS1", "电源", "24V控制电源", "已确定", "NDR-120-24", "MWP", "柜内", ""),
            (9, "105SW1", "交换机", "工业以太网交换机", "已确定", "6GK5008-0BA10-1AB2", "SIE", "柜内", ""),
            (10, "50KM1", "接触器", "输送电机接触器", "已确定", "LC1D09BD", "SE", "柜内", ""),
            (11, "50M1", "电机", "输送电机", "已确定", "1LE1043-0DB33-4AA4", "SIE", "设备现场", ""),
            (12, "150PLC1", "PLC", "工位CPU", "已确定", "6ES7288-1ST40-0AA1", "SIE", "柜内", "192.0.2.10"),
            (13, "200YV1", "电磁阀", "压装双电控阀", "待选型", "待定", "", "设备现场", ""),
            (14, "600KS1", "安全继电器", "急停安全继电器", "已确定", "774300", "PILZ", "柜内", ""),
            (15, "600ES1", "急停按钮", "工位急停", "已确定", "XB2BS542C", "SE", "设备现场", ""),
            (16, "700HMI1", "HMI", "柜门触摸屏", "已确定", "6AV2123-2GB03-0AX0", "SIE", "柜门", "192.0.2.30"),
        ]:
            put("器件", row, {
                0: "正式", 1: ident, 2: "ST01", 3: "c01", 4: face, 6: cat,
                7: text, 8: status, 9: model, 10: brand, 11: net,
            })

        put("电源分支", 7, {0: "正式", 1: "AC_IN", 2: "主电源进线", 5: "10X1:L1", 6: "c01", 7: "总进线", 8: 400, 9: "3P+N+PE", 11: "10QF1"})
        put("电源分支", 8, {0: "正式", 1: "DC_ROOT", 2: "24V电源输出", 5: "20PS1:+V", 6: "c01", 7: "24V总线", 8: 24, 9: "+/0V", 12: "0V不接地独立浮空", 17: "主干线采用 1.5mm² 蓝色导线"})
        put("电源分支", 9, {0: "正式", 1: "DC_PLC", 2: "24V支路", 3: "DC_ROOT", 5: "20XT1:1", 6: "c01", 7: "PLC供电", 8: 24, 9: "+/0V"})
        put("PLC与模块", 7, {0: "正式", 1: "150PLC1", 2: "CPU", 3: "150PLC1", 4: "1", 5: "CPU/DI/DO", 8: "浅色新电位组"})
        put("信号点位", 7, {0: "正式", 1: "SIG_START", 3: "启动按钮", 4: "DI", 7: "150PLC1", 8: "150PLC1", 9: "2", 10: "I0.0", 11: "实际使用"})
        put("信号点位", 8, {0: "正式", 1: "SIG_EXT", 3: "气缸伸出命令", 4: "DO", 7: "150PLC1", 8: "150PLC1", 9: "3", 10: "Q0.0", 11: "实际使用"})
        put("驱动电机", 7, {0: "正式", 1: "AX1", 2: "50KM1", 3: "50M1", 4: "直启", 5: "硬接线", 9: "AC_IN", 10: "无"})
        put("气缸阀组", 7, {0: "正式", 1: "CYL1", 2: "ST01", 3: "压装气缸", 4: "200YV1", 5: "双电控", 7: "SIG_EXT", 9: "无"})
        put("安全功能", 7, {0: "正式", 1: "SF1", 2: "急停切断", 3: "600ES1", 4: "急停", 5: "CH1", 6: "CH2", 7: "600KS1", 8: "AX1", 10: "手动复位", 13: "PL d / Cat. 3", 15: "DOC_SF1"})
        put("电缆网络", 7, {0: "正式", 1: "105W1", 2: "PROFINET", 3: "105SW1", 4: "P1", 5: "150PLC1", 6: "PROFINET", 7: 3, 8: "柜内", 9: "IE TP Cat 6A"})
        put("电缆网络", 8, {0: "正式", 1: "90W1", 2: "预制线束", 3: "150PLC1", 4: "X20", 5: "50M1", 6: "XS1", 7: 5, 8: "拖链", 9: "4x0.5", 10: 4})
        put("特殊接口", 7, {0: "正式", 1: "IF1", 2: "90W1", 3: "150PLC1", 4: "X20", 5: "1", 6: "50M1", 7: "XS1", 8: "1", 9: "ENC_A", 10: "BN", 13: "DOC_IF1"})
        book.save(path)
        book.close()

    def test_compile_r01_to_blueprint_merges_resolved_parts_and_validates(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            workbook = root / "intake.xlsx"
            self._build_sample_r01(workbook)

            resolved_parts = root / "resolved-parts.json"
            resolved_parts.write_text(json.dumps({
                "items": [
                    {
                        "query": "NDR-120-24",
                        "partNumber": "MWP.NDR-120-24",
                        "orderNumber": "NDR-120-24",
                        "typeNumber": "NDR-120-24",
                        "dimensionsMm": {"width": 40.0, "height": 125.2, "depth": 113.5},
                        "source": "local_catalog",
                    },
                    {
                        "query": "A9F74316",
                        "partNumber": "SE.A9F74316",
                        "orderNumber": "A9F74316",
                        "dimensionsMm": {"width": 54.0, "height": 85.0, "depth": 78.5},
                        "source": "local_catalog",
                    },
                    {
                        "query": "CUSTOM-NO-MACRO",
                        "partNumber": "GEN.CUSTOM-NO-MACRO",
                        "source": "needs_user_decision",
                        "requiresUserDecision": True,
                        "macroPath": None,
                    },
                ]
            }, ensure_ascii=False), encoding="utf-8")

            overrides = root / "overrides.json"
            overrides.write_text(json.dumps({
                "blueprint": {
                    "notes": "Engineer reviewed overrides"
                }
            }), encoding="utf-8")

            out_path = root / "project-blueprint.json"
            buf = StringIO()
            with redirect_stdout(buf):
                rc = r01_bp.main([
                    "--workbook", str(workbook),
                    "--output", str(out_path),
                    "--resolved-parts", str(resolved_parts),
                    "--plant", "LINE01",
                    "--frame", "STANDARD_IEC_A4_LANDSCAPE",
                    "--overrides", str(overrides),
                ])
            self.assertEqual(rc, 0)
            self.assertTrue(out_path.is_file())

            bp = json.loads(out_path.read_text(encoding="utf-8"))
            self.assertEqual(bp["schemaVersion"], 1)
            self.assertEqual(bp["project"]["plant"], "LINE01")
            self.assertEqual(bp["project"]["frame"], "STANDARD_IEC_A4_LANDSCAPE")
            self.assertEqual(bp["project"]["resolvedPartsPath"], "resolved-parts.json")
            self.assertIs(bp["project"]["allowProceduralFallback"], False)
            self.assertEqual(bp["notes"], "Engineer reviewed overrides")

            # R05 metadata propagated from R01
            self.assertEqual(bp["acInlets"][0]["layoutStyle"], "R05BottomUp")
            self.assertIn("400V", bp["acInlets"][0]["supplyCaption"])
            dc_comb = bp["dcPowerTree"]["supplies"][0]["comb"]
            self.assertEqual(dc_comb["layoutStyle"], "R05Industrial")
            self.assertEqual(dc_comb["wireCrossSection"], "1.5mm²")
            self.assertTrue(any("0V不接地" in line for line in dc_comb["noteLines"]))

            # Resolved part dimensions & needs_user_decision preserved
            by_part = {a["partNumber"]: a for a in bp["project"]["articles"]}
            self.assertIn("MWP.NDR-120-24", by_part)
            self.assertEqual(by_part["MWP.NDR-120-24"]["widthMm"], 40.0)
            self.assertIn("SE.A9F74316", by_part)
            self.assertIn("GEN.CUSTOM-NO-MACRO", by_part)
            self.assertEqual(by_part["GEN.CUSTOM-NO-MACRO"]["source"], "needs_user_decision")
            self.assertIs(by_part["GEN.CUSTOM-NO-MACRO"]["requiresUserDecision"], True)

            # Sections populated from R01
            for section in ("overview", "acInlets", "dcPowerTree", "drives", "harnesses",
                            "plcRacks", "network", "plcStations", "fieldMechanisms", "safety",
                            "operatorDoors", "panels", "finish"):
                self.assertIn(section, bp, f"Missing compiled section: {section}")

            # Explicit unresolved items emitted for unconfirmed model (200YV1), missing pin evidence, and needs_user_decision
            codes = {item["code"] for item in bp["unresolvedItems"]}
            self.assertIn("unconfirmed_part_model", codes)
            self.assertIn("drive_circuit_evidence_needed", codes)
            self.assertIn("switch_power_feeds_needed", codes)
            self.assertIn("resolved_part_needs_user_decision", codes)

            # Validate the compiled blueprint using the real C# ValidateBlueprintJson validator!
            if CSC.is_file():
                ProjectOrchestratorRuntimeTests.setUpClass()
                res = subprocess.run(
                    [str(ProjectOrchestratorRuntimeTests.exe), "validate_file", str(out_path)],
                    capture_output=True, text=True, errors="replace", timeout=30,
                )
                self.assertEqual(res.returncode, 0, f"Compiled R01 blueprint failed C# validator:\n{res.stdout}\n{res.stderr}")

            # Output colliding with input workbook must fail cleanly with exit code 2
            rc_dup = r01_bp.main(["--workbook", str(workbook), "--output", str(workbook)])
            self.assertEqual(rc_dup, 2)


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and .NET Framework C# compiler")
class ApiKitOrchestratorBuildTests(unittest.TestCase):
    def test_compile_kit_and_launcher_help_against_eplan_2025_and_2027(self):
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

                    # Verify EplanApiLauncher.exe --help outputs build-project-dsl
                    help_run = subprocess.run(
                        [str(out_dir / "EplanApiLauncher.exe"), "--help"],
                        capture_output=True, text=True, errors="replace", timeout=30,
                    )
                    self.assertEqual(help_run.returncode, 0, help_run.stderr)
                    self.assertIn("build-project-dsl BLUEPRINT.json WORKING.elk REPORT.json", help_run.stdout)

                    # Compile a strict /langversion:5 /warnaserror+ contract consumer against EplanApiRuntime.dll
                    contract = out_dir / "OrchestratorContract.cs"
                    contract.write_text(
                        "using Eplan.EplApi.DataModel;\n"
                        "using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
                        "public static class OrchestratorContract {\n"
                        "    public static D.BlueprintValidationResult Validate(string j) {\n"
                        "        return D.ValidateBlueprintJson(j);\n"
                        "    }\n"
                        "    public static D.ProjectBlueprintBuildResult BuildJson(Project p, string j, D.ProjectBlueprintBuildOptions o) {\n"
                        "        return D.BuildProjectFromBlueprintJson(p, j, o);\n"
                        "    }\n"
                        "    public static D.ProjectBlueprintBuildResult BuildFile(Project p, string f, D.ProjectBlueprintBuildOptions o) {\n"
                        "        return D.BuildProjectFromBlueprintFile(p, f, o);\n"
                        "    }\n"
                        "    public static D.ProjectBlueprintBuildOptions BuildOpts() {\n"
                        "        return new D.ProjectBlueprintBuildOptions { AllowProceduralFallback = false };\n"
                        "    }\n"
                        "    public static D.FinishProjectOptions FinishOpts() {\n"
                        "        return new D.FinishProjectOptions { AutoBalanceInterruptions = true, ThrowOnUnpairedInterruptions = false };\n"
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
