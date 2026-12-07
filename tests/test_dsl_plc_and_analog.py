"""Offline C# 5 behavioral and dual-SDK compilation tests for PLC pagination and analog circuit blocks."""

import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import unittest

from scripts import preflight_env


KIT = Path(__file__).resolve().parents[1] / "runtime" / "eplan-api-kit"
PLC_SOURCE = KIT / "EplanSchematicDsl.PlcBuilder.cs"
LAYOUT_SOURCE = KIT / "EplanSchematicDsl.Layout.cs"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")


# Recording stubs allowing the entire unmodified EplanSchematicDsl.PlcBuilder.cs and
# EplanSchematicDsl.Layout.cs to compile and execute on a plain .NET CLR without EPLAN.
RECORDING_STUBS = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Eplan.EplApi.Base
{
    public struct PointD
    {
        public readonly double X;
        public readonly double Y;
        public PointD(double x, double y) { X = x; Y = y; }
    }

    public class BaseException : Exception
    {
        public BaseException(string message) : base(message) { }
    }

    namespace Enums
    {
        public enum FunctionCategory
        {
            Terminal = 100,
            PLCTerminal = 300
        }
    }
}

namespace Eplan.EplApi.DataModel
{
    using Eplan.EplApi.Base;
    using Eplan.EplApi.Base.Enums;
    using Eplan.EplApi.DataModel.Graphics;

    public class CannotAddArticleException : BaseException
    {
        public CannotAddArticleException(string message) : base(message) { }
    }

    public static class DocumentTypeManager
    {
        public enum DocumentType
        {
            Circuit = 1
        }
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
            public static readonly AnyPropertyId FUNC_PLCPLUG_DESIGNATION_MANUAL = new AnyPropertyId { AsInt = 20400 };
            public static readonly AnyPropertyId FUNC_PLCADDRESS = new AnyPropertyId { AsInt = 20401 };
            public static readonly AnyPropertyId FUNC_TEXT = new AnyPropertyId { AsInt = 20011 };
            public static readonly AnyPropertyId FUNC_ARTICLE_PARTNR = new AnyPropertyId { AsInt = 20100 };
            public static readonly AnyPropertyId FUNC_PINORTERMINALNUMBER = new AnyPropertyId { AsInt = 20020 };
        }
    }

    public class Project
    {
        public readonly List<Page> Pages = new List<Page>();
    }

    public class Page
    {
        public Project Project;
        public string Plant;
        public string Location;
        public string Counter;
        public string Title;
        public string Frame;
        public readonly List<SymbolReference> Placed = new List<SymbolReference>();
        public readonly List<string> Graphics = new List<string>();
        public readonly List<Graphics.Text> ZoneLabels = new List<Graphics.Text>();
        public int ArrangeContactImagesCalls;
        public readonly List<Function> ArrangedCoils = new List<Function>();
    }

    public class PinBase
    {
        public enum Directions { Up, Down, Left, Right }
        public PointD Location;
        public Directions Direction;
        public PinBase(double x, double y, Directions dir)
        {
            Location = new PointD(x, y);
            Direction = dir;
        }
    }

    public class FunctionDefinition
    {
        public FunctionCategory Category;
        public short Group;
        public short Id;
        public FunctionDefinition(Project project, FunctionCategory category, short group, short id)
        {
            Category = category;
            Group = group;
            Id = id;
        }
    }

    public class IndexedStringMap
    {
        private readonly Dictionary<int, string> map = new Dictionary<int, string>();
        public string this[int index]
        {
            get { string v; return map.TryGetValue(index, out v) ? v : ""; }
            set { map[index] = value; }
        }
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

    public class FunctionPropertyList
    {
        public string FUNC_PLCPLUG_DESIGNATION_MANUAL;
        public string FUNC_PLCADDRESS;
        public string FUNC_PLCDATATYPE;
        public string FUNC_TEXT;
        public string FUNC_CABLETYPE;
        public string FUNC_CABLEWIRECOUNT;
        public string FUNC_CABLELENGTH;
        public readonly IndexedStringMap FUNC_CONNECTIONDESIGNATION = new IndexedStringMap();
        public readonly IndexedStringMap FUNC_ARTICLE_PARTNR = new IndexedStringMap();
        public readonly IndexedStringMap FUNC_ARTICLE_VARIANT = new IndexedStringMap();
        public readonly IndexedIntMap FUNC_ARTICLE_COUNT = new IndexedIntMap();
    }

    public class SymbolReference
    {
        public Page Page;
        public string Library;
        public string Symbol;
        public int Variant;
        public string Name;
        public string VisibleName;
        public string Description;
        public string Color;
        public PointD Location;
        public bool UseLocalPropertyPlacements;
        public readonly List<PropertyPlacement> PropertyPlacements = new List<PropertyPlacement>();

        public void SwitchLocalPropertyPlacements(bool local)
        {
            UseLocalPropertyPlacements = local;
        }
    }

    public class Function : SymbolReference
    {
        public bool IsMainFunction;
        public bool IsValid = true;
        public bool IsPlaced = true;
        public string PartNumber;
        public PinBase[] Pins = new PinBase[0];
        public FunctionDefinition FunctionDefinition;
        public readonly FunctionPropertyList Properties = new FunctionPropertyList();
        public readonly List<string> Articles = new List<string>();
        public PointD? LeftLabelOffset;
        public PointD AreaBottomLeft;
        public PointD AreaTopRight;

        public void AddArticleReference(string partNumber, string variant, int count)
        {
            Articles.Add(partNumber + "/" + variant);
            Properties.FUNC_ARTICLE_PARTNR[1] = partNumber;
            Properties.FUNC_ARTICLE_VARIANT[1] = variant;
            Properties.FUNC_ARTICLE_COUNT[1] = count;
        }
    }

    public class InterruptionPoint : SymbolReference
    {
        public string Direction;
        public bool IsStarSource;
    }

    public class ConnectionDefinitionPoint : Function
    {
        public string WireDesignation;
        public string CoreId;
    }

    public class LocationBox : SymbolReference
    {
        public PointD BottomLeft;
        public PointD TopRight;
        public string Caption;
    }

    namespace Graphics
    {
        public static class TextBase
        {
            public enum JustificationType
            {
                TopLeft, TopCenter, TopRight,
                BottomLeft, BottomCenter, BottomRight,
                MiddleLeft, MiddleRight
            }
        }

        public class PropertyPlacement
        {
            public AnyPropertyId DisplayedProperty;
            public PointD Location;
            public double Height;
            public TextBase.JustificationType Justification;
            public bool IsVisible = true;
            public bool Removed;
            public void Remove() { Removed = true; IsVisible = false; }
        }

        public class Text
        {
            public string Value;
            public PointD Location;
            public double Height;
            public TextBase.JustificationType Justification;
        }

        public class Line
        {
            public PointD Start;
            public PointD End;
        }
    }

    namespace MasterData
    {
        public sealed class SymbolVariant { }
    }

    namespace EObjects
    {
        public class PLC : Function
        {
            public void SetLogicalArea(PointD bl, PointD tr)
            {
                AreaBottomLeft = bl;
                AreaTopRight = tr;
            }
        }

        public class BoxedDevice : Function
        {
            public void SetLogicalArea(PointD bl, PointD tr)
            {
                AreaBottomLeft = bl;
                AreaTopRight = tr;
            }
        }

        public class Terminal : Function
        {
            public bool IsProtectiveEarth;
        }

        public class TerminalStrip : Function { }

        public class Cable : Function
        {
            public PointD Start;
            public PointD End;
            public string CableType;
            public string CableLength;
            public int WireCount;
        }
    }
}

namespace EplanEngineering.Runtime
{
    using Eplan.EplApi.Base;
    using Eplan.EplApi.DataModel;
    using Eplan.EplApi.DataModel.EObjects;
    using G = Eplan.EplApi.DataModel.Graphics;

    public static class EplanApiToolkit
    {
        public sealed class CableCoreMap
        {
            public readonly Dictionary<string, List<string>> Recorded =
                new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            public void Add(ConnectionDefinitionPoint point, string core)
            {
                if (point == null || String.IsNullOrWhiteSpace(core))
                    throw new ArgumentException("Invalid cable core entry.");
                point.CoreId = core;
                List<string> cores;
                if (!Recorded.TryGetValue(point.Name ?? "", out cores))
                {
                    cores = new List<string>();
                    Recorded[point.Name ?? ""] = cores;
                }
                cores.Add(core);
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
                IsVisible = true
            };
            symbol.PropertyPlacements.Add(p);
            return p;
        }

        public static IList<G.Line> DashedLineC(Page page, PointD start, PointD end, short colorId,
            double width, double dash = 2.6, double gap = 1.6)
        {
            page.Graphics.Add(String.Format(CultureInfo.InvariantCulture,
                "DASH:{0:0.##},{1:0.##}->{2:0.##},{3:0.##}", start.X, start.Y, end.X, end.Y));
            return new List<G.Line> { new G.Line { Start = start, End = end } };
        }

        public static IList<G.Line> DashedRectC(Page page, PointD first, PointD opposite, short colorId,
            double width, double dash = 3.0, double gap = 1.8)
        {
            page.Graphics.Add(String.Format(CultureInfo.InvariantCulture,
                "RECT:{0:0.##},{1:0.##}->{2:0.##},{3:0.##}", first.X, first.Y, opposite.X, opposite.Y));
            return new List<G.Line>();
        }

        public static int ArrangeContactImages(IEnumerable<Function> functions, PointD firstOffset, PointD? alternateOffset = null)
        {
            var list = functions.ToList();
            if (list.Count > 0 && list[0].Page != null)
            {
                list[0].Page.ArrangeContactImagesCalls++;
                list[0].Page.ArrangedCoils.AddRange(list);
            }
            return list.Count;
        }
    }

    public static partial class EplanSchematicDsl
    {
        public enum TeeStem { Down, Right, Up, Left }
        public enum TerminalKind { FeedThrough, ProtectiveEarth, Neutral }
        public enum SensorOutput { Pnp, Npn }

        public sealed class CircuitBlockResult
        {
            public readonly List<Function> Functions = new List<Function>();
            public readonly List<Terminal> Terminals = new List<Terminal>();
            public readonly List<Cable> Cables = new List<Cable>();
            public readonly List<InterruptionPoint> Interruptions = new List<InterruptionPoint>();
            public readonly Dictionary<string, PointD> Ports = new Dictionary<string, PointD>(StringComparer.Ordinal);
        }

        public sealed class FieldCableConfig
        {
            public string Tag, Type, PartNumber;
            public double? LengthMeters;
            public int WireCount;
            public string[] CoreIds;
            public EplanApiToolkit.CableCoreMap CoreMap = new EplanApiToolkit.CableCoreMap();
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
                Frame = frame
            };
            project.Pages.Add(page);
            return page;
        }

        public static Function PlaceDevice(Page page, string fullTag, string library, string symbol, int variant,
            PointD origin, string description = null, string partNumber = null, string[] pins = null,
            bool main = true, string articleVariant = "1", bool pendingArticle = false)
        {
            Function f;
            if (symbol == "PLCC") f = new PLC();
            else if (symbol == "DC") f = new BoxedDevice();
            else f = new Function();

            f.Page = page;
            f.Library = library;
            f.Symbol = symbol;
            f.Variant = variant;
            f.Location = origin;
            f.Name = fullTag;
            f.IsMainFunction = main;
            f.Description = description;
            f.PartNumber = partNumber;
            if (symbol == "PLCCP" || symbol == "DCP")
            {
                var dir = variant == 0 ? PinBase.Directions.Up : PinBase.Directions.Down;
                // Deliberate non-zero local pin offset to prove production code aligns world pins accurately.
                f.Pins = new[] { new PinBase(0, variant == 0 ? 2 : -2, dir) };
            }
            else if (symbol == "SSLR" || symbol == "SOLR")
            {
                f.Pins = new[]
                {
                    new PinBase(-4, 4, PinBase.Directions.Up),
                    new PinBase(0, -4, PinBase.Directions.Down),
                    new PinBase(4, 4, PinBase.Directions.Up)
                };
            }
            else if (symbol == "PLCC" || symbol == "DC")
            {
                f.Pins = new PinBase[0];
            }
            else
            {
                f.Pins = new[]
                {
                    new PinBase(0, 4, PinBase.Directions.Up),
                    new PinBase(0, -4, PinBase.Directions.Down)
                };
            }
            if (pins != null)
            {
                for (int i = 0; i < pins.Length; i++)
                    f.Properties.FUNC_CONNECTIONDESIGNATION[i + 1] = pins[i];
            }
            if (main && !String.IsNullOrWhiteSpace(partNumber))
                f.AddArticleReference(partNumber, articleVariant, 1);
            page.Placed.Add(f);
            return f;
        }

        public static BoxedDevice AddDeviceBox(Page page, string fullTag, PointD bottomLeft, PointD topRight,
            string description = null, string partNumber = null, string articleVariant = "1")
        {
            var box = new BoxedDevice
            {
                Page = page,
                Library = "SPECIAL",
                Symbol = "DC",
                Location = new PointD(bottomLeft.X, topRight.Y),
                Name = fullTag,
                IsMainFunction = true,
                Description = description,
                PartNumber = partNumber
            };
            box.SetLogicalArea(bottomLeft, topRight);
            if (!String.IsNullOrWhiteSpace(partNumber))
                box.AddArticleReference(partNumber, articleVariant, 1);
            page.Placed.Add(box);
            return box;
        }

        public static void ArrangeLeftLabels(Function function, double left = -4, double top = 4,
            double spacing = 2.8, double height = 1.6)
        {
            function.LeftLabelOffset = new PointD(left, top);
            foreach (var old in function.PropertyPlacements.Where(p =>
                p.DisplayedProperty.AsInt == 20010 || p.DisplayedProperty.AsInt == 20011 || p.DisplayedProperty.AsInt == 20100).ToArray())
                old.Remove();
            EplanApiToolkit.AppendProperty(function, new AnyPropertyId { AsInt = 20010 }, new PointD(left, top), height, G.TextBase.JustificationType.TopRight);
            EplanApiToolkit.AppendProperty(function, Properties.Function.FUNC_TEXT, new PointD(left, top - spacing), height, G.TextBase.JustificationType.TopRight);
            if (!String.IsNullOrWhiteSpace(function.PartNumber))
                EplanApiToolkit.AppendProperty(function, new AnyPropertyId { AsInt = 20100, Index = 1 }, new PointD(left, top - 2 * spacing), height, G.TextBase.JustificationType.TopRight);
        }

        public static Function AddSolenoidValve(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, int variant = 0, string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "Y1", variant, origin, description, partNumber,
                new[] { "1", "2" }, true, articleVariant);
        }

        public static Function AddCoil(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, int variant = 0, string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "K", variant, origin, description, partNumber,
                new[] { "A1", "A2" }, true, articleVariant);
        }

        public static Function AddContactNO(Page page, string fullTag, PointD origin,
            string description = null, string[] pins = null, int variant = 0)
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "S", variant, origin, description, null,
                pins ?? new[] { "13", "14" }, false);
        }

        public static Function AddPushButton(Page page, string fullTag, PointD origin, bool normallyClosed = false,
            string description = null, string partNumber = null, string[] pins = null, int variant = 0,
            string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", normallyClosed ? "SOD" : "SSD", variant, origin,
                description, partNumber, pins ?? (normallyClosed ? new[] { "21", "22" } : new[] { "13", "14" }),
                true, articleVariant);
        }

        public static Function AddPilotLamp(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, string[] pins = null, int variant = 0,
            bool main = true, string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "H", variant, origin, description, partNumber,
                pins ?? new[] { "X1", "X2" }, main, articleVariant);
        }

        public static Function AddSensor3Wire(Page page, string fullTag, PointD origin,
            SensorOutput output = SensorOutput.Pnp, bool magnetic = false, bool normallyClosed = false,
            string description = null, string partNumber = null, string[] pins = null, int variant = 6,
            string articleVariant = "1")
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", normallyClosed ? "SOLR" : "SSLR", variant, origin,
                (description ?? "") + " (" + (output == SensorOutput.Pnp ? "PNP" : "NPN") + ")",
                partNumber, pins ?? new[] { "1", "4", "3" }, true, articleVariant);
        }

        public static TerminalStrip AddTerminalStrip(Page page, string fullTag, PointD origin, string description = null)
        {
            var strip = new TerminalStrip
            {
                Page = page,
                Library = "SPECIAL",
                Symbol = "TDEF",
                Name = fullTag,
                Location = origin,
                Description = description
            };
            page.Placed.Add(strip);
            return strip;
        }

        public static Terminal AddTerminal(Page page, string stripTag, string designation, PointD origin,
            TerminalKind kind = TerminalKind.FeedThrough, bool isMainTerminal = true, string description = null,
            FunctionDefinition functionDefinition = null, string symbol = null, int variant = 0)
        {
            var t = new Terminal
            {
                Page = page,
                Library = "IEC_symbol",
                Symbol = kind == TerminalKind.ProtectiveEarth ? "X2_PE" : "X2_NB",
                Variant = variant,
                Name = stripTag + ":" + designation,
                Location = origin,
                Description = description,
                IsProtectiveEarth = kind == TerminalKind.ProtectiveEarth,
                Pins = new[]
                {
                    new PinBase(0, 2, PinBase.Directions.Up),
                    new PinBase(0, -2, PinBase.Directions.Down)
                }
            };
            page.Placed.Add(t);
            return t;
        }

        public static ConnectionDefinitionPoint AddWireNumber(Page page, string designation, PointD origin,
            string color = null, bool visible = true, int variant = 0)
        {
            var pt = new ConnectionDefinitionPoint
            {
                Page = page,
                Library = "SPECIAL",
                Symbol = "CDPNG",
                Name = designation,
                WireDesignation = designation,
                Color = color,
                Location = origin
            };
            page.Placed.Add(pt);
            return pt;
        }

        public static SymbolReference AddCorner(Page page, PointD origin, bool opensRight, bool opensUp)
        {
            var co = new SymbolReference
            {
                Page = page,
                Library = "SPECIAL",
                Symbol = "CO",
                Variant = opensRight ? (opensUp ? 1 : 0) : (opensUp ? 2 : 3),
                Location = origin
            };
            page.Placed.Add(co);
            return co;
        }

        public static SymbolReference AddTee(Page page, PointD origin, TeeStem stem)
        {
            string sym = stem == TeeStem.Down ? "TLRU"
                : (stem == TeeStem.Right ? "TOUR" : (stem == TeeStem.Up ? "TLRO" : "TOUL"));
            var t = new SymbolReference
            {
                Page = page,
                Library = "SPECIAL",
                Symbol = sym,
                Variant = 0,
                Location = origin
            };
            page.Placed.Add(t);
            return t;
        }

        public static InterruptionPoint AddInterruptionUp(Page page, string name, PointD origin, bool isStarSource = false)
        {
            var ip = new InterruptionPoint { Page = page, Symbol = "BPIN", Variant = 1, Direction = "Up", Name = name, Location = origin, IsStarSource = isStarSource };
            page.Placed.Add(ip);
            return ip;
        }

        public static InterruptionPoint AddInterruptionDown(Page page, string name, PointD origin, bool isStarSource = false)
        {
            var ip = new InterruptionPoint { Page = page, Symbol = "BPIN", Variant = 3, Direction = "Down", Name = name, Location = origin, IsStarSource = isStarSource };
            page.Placed.Add(ip);
            return ip;
        }

        public static InterruptionPoint AddInterruptionLeft(Page page, string name, PointD origin, bool isStarSource = false)
        {
            var ip = new InterruptionPoint { Page = page, Symbol = "BPIN", Variant = 2, Direction = "Left", Name = name, Location = origin, IsStarSource = isStarSource };
            page.Placed.Add(ip);
            return ip;
        }

        public static InterruptionPoint AddInterruptionRight(Page page, string name, PointD origin, bool isStarSource = false)
        {
            var ip = new InterruptionPoint { Page = page, Symbol = "BP", Variant = 0, Direction = "Right", Name = name, Location = origin, IsStarSource = isStarSource };
            page.Placed.Add(ip);
            return ip;
        }

        public static Cable AddCableDefinition(Page page, string fullTag, PointD start, PointD end, bool main,
            string type = null, string length = null, int wireCount = 0, string description = null,
            string partNumber = null, string articleVariant = "1")
        {
            if (main && (String.IsNullOrWhiteSpace(type) || wireCount < 1))
                throw new ArgumentException("Main cable definition needs type and positive wire count.");
            var c = new Cable
            {
                Page = page,
                Library = "SPECIAL",
                Symbol = "CABDL",
                Name = fullTag,
                IsMainFunction = main,
                Start = start,
                End = end,
                Location = start,
                CableType = type,
                CableLength = length,
                WireCount = wireCount,
                Description = description,
                PartNumber = partNumber
            };
            page.Placed.Add(c);
            return c;
        }

        public static LocationBox AddLocationBox(Page page, string plant, string location, PointD bottomLeft, PointD topRight,
            string label = null)
        {
            var box = new LocationBox
            {
                Page = page,
                Library = "SPECIAL",
                Symbol = "SC",
                Name = "=" + plant + "+" + location,
                BottomLeft = bottomLeft,
                TopRight = topRight,
                Location = new PointD(bottomLeft.X, topRight.Y),
                Caption = label
            };
            page.Placed.Add(box);
            return box;
        }

        public static G.Text AddZoneLabel(Page page, string text, PointD anchor, double height = 1.6)
        {
            page.Graphics.Add("TEXT:" + text);
            var lbl = new G.Text { Value = text, Location = anchor, Height = height };
            page.ZoneLabels.Add(lbl);
            return lbl;
        }

        internal static void MarkPending(Function function, string description, PointD offset, double height = 1.6)
        {
            function.Description = "待核 · " + description;
        }

        private static SymbolReference PlaceSymbol(Page page, string symbol, int variant, PointD origin)
        {
            if (symbol == "CDP")
            {
                var cdp = new ConnectionDefinitionPoint
                {
                    Page = page,
                    Library = "SPECIAL",
                    Symbol = symbol,
                    Variant = variant,
                    Location = origin
                };
                page.Placed.Add(cdp);
                return cdp;
            }
            var s = new SymbolReference { Page = page, Library = "SPECIAL", Symbol = symbol, Variant = variant, Location = origin };
            page.Placed.Add(s);
            return s;
        }
    }
}
"""


BEHAVIOR_DRIVER = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.Base.Enums;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using D = EplanEngineering.Runtime.EplanSchematicDsl;
using K = EplanEngineering.Runtime.EplanApiToolkit;

public static class PlcAndAnalogTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("ASSERT FAILED: " + message);
    }

    private static void OnGrid(double value, double grid, string label)
    {
        double ticks = value / grid;
        Check(Math.Abs(ticks - Math.Round(ticks)) < 1e-6,
            label + " (" + value.ToString(CultureInfo.InvariantCulture) + ") is not on " +
            grid.ToString(CultureInfo.InvariantCulture) + " mm grid");
    }

    private static void ExpectArgumentFailure(Action action, string label)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new Exception("Expected ArgumentException for: " + label);
    }

    private static void VerifySliceGeometry(D.PlcPageSlice slice, D.PlcStationConfig cfg)
    {
        double g = cfg.GridMm;
        OnGrid(slice.BoxLeft, g, "BoxLeft");
        OnGrid(slice.BoxRight, g, "BoxRight");
        OnGrid(slice.BoxBottom, g, "BoxBottom");
        OnGrid(slice.BoxTop, g, "BoxTop");
        Check(slice.BoxLeft >= cfg.AreaLeft + g - 1e-6 && slice.BoxRight <= cfg.AreaRight - g + 1e-6, "PLCC X within area");
        Check(slice.BoxBottom >= cfg.AreaBottom + g - 1e-6 && slice.BoxTop <= cfg.AreaTop - g + 1e-6, "PLCC Y within area");
        Check(slice.BoxTop - slice.BoxBottom >= 32, "PLCC height >= 32 mm");

        double[] upperAll = slice.UpperPowerPinX.Concat(slice.UpperChannelX).OrderBy(x => x).ToArray();
        double[] lowerAll = slice.LowerPowerPinX.Concat(slice.LowerChannelX).OrderBy(x => x).ToArray();
        foreach (double x in upperAll)
        {
            OnGrid(x, g, "UpperPinX");
            Check(x > slice.BoxLeft + g - 1e-6 && x < slice.BoxRight - g + 1e-6, "Upper pin inside PLCC");
        }
        for (int i = 1; i < upperAll.Length; i++)
            Check(upperAll[i] - upperAll[i - 1] >= Math.Min(cfg.PowerPinPitchMm, cfg.MinColumnPitchMm) - 1e-6,
                "Upper pin overlap on page " + slice.PageCounter);

        foreach (double x in lowerAll)
        {
            OnGrid(x, g, "LowerPinX");
            Check(x > slice.BoxLeft + g - 1e-6 && x < slice.BoxRight - g + 1e-6, "Lower pin inside PLCC");
        }
        for (int i = 1; i < lowerAll.Length; i++)
            Check(lowerAll[i] - lowerAll[i - 1] >= Math.Min(cfg.PowerPinPitchMm, cfg.MinColumnPitchMm) - 1e-6,
                "Lower pin overlap on page " + slice.PageCounter);
    }

    private static void VerifyPlccpLabelsInset(Page page, D.PlcPageSlice slice)
    {
        var plccps = page.Placed.OfType<Function>().Where(f => f.Symbol == "PLCCP").ToArray();
        Check(plccps.Length > 0, "Expected PLCCP placements on page " + slice.PageCounter);
        foreach (var pin in plccps)
        {
            bool upper = pin.Variant == 0;
            var visible = pin.PropertyPlacements.Where(p => p.IsVisible && !p.Removed).ToArray();
            Check(visible.Length >= 2, "PLCCP must display pin and address/label");
            foreach (var label in visible)
            {
                double worldY = pin.Location.Y + label.Location.Y;
                if (upper)
                    Check(worldY <= slice.BoxTop - 4.5 && worldY > slice.BoxBottom + 10,
                        "Upper PLCCP label encroaches edge pin circle or lower zone: worldY=" + worldY);
                else
                    Check(worldY >= slice.BoxBottom + 7.0 && worldY < slice.BoxTop - 10,
                        "Lower PLCCP label encroaches edge pin circle or upper zone: worldY=" + worldY);
            }
        }
    }

    // Scenario 1: 12 DI + 10 DO auto-pagination into 2 pages (/150, /151), grid alignment,
    // elastic PLCC width, PLCCP inset labels, buses (TLRU/TLRO/CO), ArrangeContactImages, CABDL, TDEF.
    private static void TestPagination12Di10Do()
    {
        var channels = new List<D.PlcChannelSpec>();
        for (int i = 0; i < 12; i++)
        {
            channels.Add(new D.PlcChannelSpec
            {
                Role = D.PlcChannelRole.DigitalInput,
                Plug = "X10",
                Pin = (i + 2).ToString(CultureInfo.InvariantCulture),
                Address = "I" + (i / 8).ToString(CultureInfo.InvariantCulture) + "." + (i % 8).ToString(CultureInfo.InvariantCulture),
                Description = "DI-" + (i + 1).ToString(CultureInfo.InvariantCulture),
                FieldKind = i % 3 == 0 ? D.PlcFieldDeviceKind.PushButtonNC
                    : (i % 3 == 1 ? D.PlcFieldDeviceKind.PushButtonNO : D.PlcFieldDeviceKind.Sensor3WirePnp),
                FieldDeviceTag = "=LINE01+f01-150B" + (i + 1).ToString(CultureInfo.InvariantCulture),
                TerminalNumber = (i + 1).ToString(CultureInfo.InvariantCulture),
                WireNumber = "1501" + (i + 1).ToString("00", CultureInfo.InvariantCulture),
                CommonNet = "24V0101",
                SensorZeroNet = "0V0101",
                CableGroup = i < 8 ? "DI-GRP1" : "DI-GRP2",
                FieldBoxCaption = "现场检测区"
            });
        }
        for (int i = 0; i < 10; i++)
        {
            bool isRelay = i < 4;
            channels.Add(new D.PlcChannelSpec
            {
                Role = D.PlcChannelRole.DigitalOutput,
                Plug = "X12",
                Pin = (i + 3).ToString(CultureInfo.InvariantCulture),
                Address = "Q" + (i / 8).ToString(CultureInfo.InvariantCulture) + "." + (i % 8).ToString(CultureInfo.InvariantCulture),
                Description = "DO-" + (i + 1).ToString(CultureInfo.InvariantCulture),
                FieldKind = isRelay ? D.PlcFieldDeviceKind.RelayCoil
                    : (i < 8 ? D.PlcFieldDeviceKind.SolenoidValve : D.PlcFieldDeviceKind.PilotLamp),
                FieldDeviceTag = "=LINE01+c01-150K" + (i + 1).ToString(CultureInfo.InvariantCulture),
                TerminalNumber = isRelay ? null : (20 + i).ToString(CultureInfo.InvariantCulture),
                WireNumber = "1502" + (i + 1).ToString("00", CultureInfo.InvariantCulture),
                CommonNet = "0V0101",
                OutputContactPageNet = i < 2 ? "24V0103" : null,
                RelayContactTargetNet = i < 2 ? "DRIVE_RUN" : null,
                CableGroup = isRelay ? null : "DO-GRP1"
            });
        }

        var cfg = new D.PlcStationConfig
        {
            Plant = "LINE01",
            Location = "c01",
            FieldLocation = "f01",
            Frame = "STANDARD_IEC_A4_LANDSCAPE",
            StartPageNumber = 150,
            PageTitlePrefix = "主站 PLC I/O",
            PlcTag = "=LINE01+c01-150PLC1",
            PlcDescription = "主控 PLC",
            PlcPartNumber = "SAMPLE.PLC-CPU-01",
            StripTag = "=LINE01+c01-150XT1",
            StripDescription = "PLC 集中输入输出端子排",
            TerminalPartNumber = "SAMPLE.TERM-25",
            CoreMap = new K.CableCoreMap(),
            MaxChannelsPerSide = 8,
            PowerPins = new[]
            {
                new D.PlcPowerPinSpec { Plug = "X11", Pin = "18", Label = "L+", NetName = "24V0101", UpperSide = true, Group = 2, Kind = 5 },
                new D.PlcPowerPinSpec { Plug = "X11", Pin = "19", Label = "M", NetName = "0V0101", UpperSide = false, Group = 2, Kind = 6 },
                new D.PlcPowerPinSpec { Plug = "X10", Pin = "1", Label = "1M", NetName = "0V0101", UpperSide = false, Group = 2, Kind = 6 },
                new D.PlcPowerPinSpec { Plug = "X11", Pin = "20", Label = "FE", NetName = "PE", UpperSide = false, Group = 2, Kind = 4 }
            },
            Channels = channels.ToArray()
        };

        var slices = D.PlanPlcPagination(cfg);
        Check(cfg.PlacePowerPinsOnRight, "PlacePowerPinsOnRight must default to true");
        Check(slices.Count == 2, "12 DI + 10 DO with MaxChannelsPerSide=8 must split into 2 pages, got " + slices.Count);
        Check(slices[0].UpperPowerPinX.All(px => px > slices[0].UpperChannelX.Max()),
            "Default PlacePowerPinsOnRight=true places upper power pins strictly to the right of DI channels");
        Check(slices[0].LowerPowerPinX.All(px => px > slices[0].LowerChannelX.Max()),
            "Default PlacePowerPinsOnRight=true places lower power pins strictly to the right of DO channels");
        Check(slices[0].PageCounter == "150" && slices[0].PageNumber == 150 && slices[0].IsMainPlcPage, "First page /150");
        Check(slices[1].PageCounter == "151" && slices[1].PageNumber == 151 && !slices[1].IsMainPlcPage, "Second page /151");
        Check(slices[0].UpperChannels.Length == 8 && slices[0].LowerChannels.Length == 8, "Page 1 counts 8 DI + 8 DO");
        Check(slices[1].UpperChannels.Length == 4 && slices[1].LowerChannels.Length == 2, "Page 2 counts 4 DI + 2 DO");
        Check(slices[0].UpperPowerPins.Length == 1 && slices[0].LowerPowerPins.Length == 3, "Power pins on page 1");
        Check(slices[1].UpperPowerPins.Length == 0 && slices[1].LowerPowerPins.Length == 0, "No repeated power pins on page 2");
        Check((slices[1].BoxRight - slices[1].BoxLeft) < (slices[0].BoxRight - slices[0].BoxLeft),
            "Elastic PLCC width should shrink on sparse continuation page");

        VerifySliceGeometry(slices[0], cfg);
        VerifySliceGeometry(slices[1], cfg);

        var project = new Project();
        var built = D.BuildPlcPages(project, cfg);
        Check(built.Count == 2 && project.Pages.Count == 2, "Built 2 native pages");
        Check(project.Pages[0].Counter == "150" && project.Pages[1].Counter == "151", "Page counters /150 and /151");

        var plc0 = project.Pages[0].Placed.OfType<PLC>().Single();
        var plc1 = project.Pages[1].Placed.OfType<PLC>().Single();
        Check(plc0.IsMainFunction && plc0.Articles.Count == 1, "Main PLCC owns article on /150");
        Check(!plc1.IsMainFunction && plc1.Articles.Count == 0, "Continuation PLCC does not duplicate BOM on /151");

        VerifyPlccpLabelsInset(project.Pages[0], slices[0]);
        VerifyPlccpLabelsInset(project.Pages[1], slices[1]);

        Check(project.Pages[0].ArrangeContactImagesCalls == 1 && project.Pages[0].ArrangedCoils.Count == 4,
            "ArrangeContactImages called for all 4 relay coils on /150");
        var auxContacts = project.Pages[0].Placed.OfType<Function>().Where(f => f.Symbol == "S").ToArray();
        Check(auxContacts.Length == 2, "Two auxiliary NO contacts placed in right contact column");
        Check(auxContacts.All(c => c.LeftLabelOffset.HasValue),
            "Auxiliary NO contacts must arrange left 20010 device tag & description labels");
        Check(project.Pages[0].Placed.Any(s => s.Symbol == "TLRU") &&
              project.Pages[0].Placed.Any(s => s.Symbol == "TLRO") &&
              project.Pages[0].Placed.Any(s => s.Symbol == "CO"),
            "Upper/lower buses use TLRU, TLRO and CO junctions");
        var mainStrip = project.Pages[0].Placed.OfType<TerminalStrip>().Single();
        Check(mainStrip.Description == "PLC 集中输入输出端子排", "Main terminal strip receives StripDescription");
        Check(project.Pages[1].Placed.OfType<TerminalStrip>().Count() == 0,
            "Continuation page must not duplicate main TDEF TerminalStrip");
        Check(project.Pages[1].Graphics.Contains("TEXT:+c01-150XT1"),
            "Continuation page must print clear strip designation label (+c01-150XT1)");
        Check(project.Pages[0].Placed.OfType<Cable>().Count() >= 2, "Multi-core CABDL created on /150");
        Check(project.Pages[0].Placed.OfType<LocationBox>().Count() >= 1, "Field LocationBox placed on /150");
        Check(cfg.CoreMap.Recorded.Count >= 2, "CableCoreMap recorded crossings");

        // Also check 3-page split (20 DI + 4 DO -> /150, /151, /152).
        var twentyDi = Enumerable.Range(0, 20).Select(i => new D.PlcChannelSpec
        {
            Role = D.PlcChannelRole.DigitalInput,
            Plug = "X1",
            Pin = (i + 1).ToString(CultureInfo.InvariantCulture),
            Address = "DI" + i.ToString(CultureInfo.InvariantCulture),
            Description = "Input " + i.ToString(CultureInfo.InvariantCulture),
            FieldKind = D.PlcFieldDeviceKind.CrossPageOnly
        }).Concat(Enumerable.Range(0, 4).Select(i => new D.PlcChannelSpec
        {
            Role = D.PlcChannelRole.DigitalOutput,
            Plug = "X2",
            Pin = (i + 1).ToString(CultureInfo.InvariantCulture),
            Address = "DO" + i.ToString(CultureInfo.InvariantCulture),
            Description = "Output " + i.ToString(CultureInfo.InvariantCulture),
            FieldKind = D.PlcFieldDeviceKind.CrossPageOnly
        })).ToArray();
        var threePageSlices = D.PlanPlcPagination(new D.PlcStationConfig
        {
            PlcTag = "=P1+C1-150PLC2",
            StartPageNumber = 150,
            MaxChannelsPerSide = 8,
            Channels = twentyDi
        });
        Check(threePageSlices.Count == 3 &&
              threePageSlices[0].PageCounter == "150" &&
              threePageSlices[1].PageCounter == "151" &&
              threePageSlices[2].PageCounter == "152" &&
              threePageSlices[2].UpperChannels.Length == 4 &&
              threePageSlices[2].LowerChannels.Length == 0,
            "20 DI + 4 DO must split cleanly into /150, /151, /152");
    }

    // Scenario 2: Brand-agnostic planning & building:
    // (a) European source/PNP (I0.0/Q0.0, 1M=0V),
    // (b) Japanese/Asian sink/NPN (X0/Y0, S/S=+24V, DI common=0V, DO common=+24V),
    // (c) Backplane-powered blade/slice module (0 power pins).
    private static void TestBrandAgnosticTopologies()
    {
        // (a) European style: I0.0 / Q0.0, 1M = 0V
        var euroCfg = new D.PlcStationConfig
        {
            Plant = "P1", Location = "C1", StartPageNumber = 150,
            PlcTag = "=P1+C1-150PLC1", PlcDescription = "Euro Controller",
            StripTag = "=P1+C1-150XT1",
            PowerPins = new[]
            {
                new D.PlcPowerPinSpec { Plug = "X11", Pin = "L+", Label = "L+", NetName = "24V01", UpperSide = true, Group = 2, Kind = 5 },
                new D.PlcPowerPinSpec { Plug = "X10", Pin = "1M", Label = "1M", NetName = "0V01", UpperSide = false, Group = 2, Kind = 6 },
                new D.PlcPowerPinSpec { Plug = "X11", Pin = "FE", Label = "FE", NetName = "PE", UpperSide = false, Group = 2, Kind = 4 }
            },
            Channels = new[]
            {
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalInput, Plug = "X10", Pin = "2", Address = "I0.0", Description = "Start",
                    FieldKind = D.PlcFieldDeviceKind.PushButtonNO, FieldDeviceTag = "=P1+F1-150SB1", TerminalNumber = "1", CommonNet = "24V01" },
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalOutput, Plug = "X12", Pin = "3", Address = "Q0.0", Description = "Run Relay",
                    FieldKind = D.PlcFieldDeviceKind.RelayCoil, FieldDeviceTag = "=P1+C1-150KA1", CommonNet = "0V01" }
            }
        };
        var euroSlices = D.PlanPlcPagination(euroCfg);
        Check(euroSlices.Count == 1, "Euro single page");
        VerifySliceGeometry(euroSlices[0], euroCfg);
        var euroProj = new Project();
        D.BuildPlcPages(euroProj, euroCfg);
        var euroPlccps = euroProj.Pages[0].Placed.OfType<Function>().Where(f => f.Symbol == "PLCCP").ToArray();
        Check(euroPlccps.Single(p => p.Properties.FUNC_PLCADDRESS == "I0.0").FunctionDefinition.Id == 2, "Euro DI def 1/2");
        Check(euroPlccps.Single(p => p.Properties.FUNC_PLCADDRESS == "Q0.0").FunctionDefinition.Id == 3, "Euro DO def 1/3");
        Check(euroPlccps.Single(p => p.Properties.FUNC_CONNECTIONDESIGNATION[1] == "1M").FunctionDefinition.Id == 6, "Euro 1M def 2/6");

        // (b) Japanese sink style: X0 / Y0, S/S = +24V, DI switches 0V, DO sinks 0V (load common +24V)
        var jpCfg = new D.PlcStationConfig
        {
            Plant = "P2", Location = "C1", StartPageNumber = 160,
            PlcTag = "=P2+C1-160PLC1", PlcDescription = "Sink Controller",
            StripTag = "=P2+C1-160XT1",
            PowerPins = new[]
            {
                new D.PlcPowerPinSpec { Plug = "TB1", Pin = "S/S", Label = "S/S", NetName = "+24V", UpperSide = true, Group = 2, Kind = 5 },
                new D.PlcPowerPinSpec { Plug = "TB2", Pin = "COM0", Label = "COM0", NetName = "0V", UpperSide = false, Group = 2, Kind = 6 }
            },
            Channels = new[]
            {
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalInput, Plug = "TB1", Pin = "X0", Address = "X0", Description = "Limit Switch",
                    FieldKind = D.PlcFieldDeviceKind.PushButtonNO, FieldDeviceTag = "=P2+F1-160SQ1", TerminalNumber = "1", CommonNet = "0V" },
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalInput, Plug = "TB1", Pin = "X1", Address = "X1", Description = "NPN Sensor",
                    FieldKind = D.PlcFieldDeviceKind.Sensor3WireNpn, FieldDeviceTag = "=P2+F1-160B1", TerminalNumber = "2",
                    CommonNet = "0V", SensorPositiveNet = "+24V", SensorZeroNet = "0V" },
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalOutput, Plug = "TB2", Pin = "Y0", Address = "Y0", Description = "Valve Sink",
                    FieldKind = D.PlcFieldDeviceKind.SolenoidValve, FieldDeviceTag = "=P2+F1-160YV1", TerminalNumber = "3", CommonNet = "+24V" }
            }
        };
        var jpSlices = D.PlanPlcPagination(jpCfg);
        Check(jpSlices.Count == 1 && jpSlices[0].UpperPowerPins[0].Pin == "S/S", "Sink S/S power pin planned");
        VerifySliceGeometry(jpSlices[0], jpCfg);
        var jpProj = new Project();
        D.BuildPlcPages(jpProj, jpCfg);
        var jpPage = jpProj.Pages[0];
        Check(jpPage.Placed.OfType<Function>().Any(f => f.Symbol == "PLCCP" && f.Properties.FUNC_CONNECTIONDESIGNATION[1] == "S/S"),
            "S/S non-numeric pin placed");
        Check(jpPage.Placed.OfType<Function>().Any(f => f.Symbol == "PLCCP" && f.Properties.FUNC_PLCADDRESS == "X0"), "X0 placed");
        Check(jpPage.Placed.OfType<Function>().Any(f => f.Symbol == "PLCCP" && f.Properties.FUNC_PLCADDRESS == "Y0"), "Y0 placed");
        Check(jpPage.Placed.OfType<InterruptionPoint>().Any(ip => ip.Name == "+24V" && ip.Direction == "Left"),
            "Sink +24V common/S/S bus created");
        Check(jpPage.Placed.OfType<InterruptionPoint>().Any(ip => ip.Name == "0V" && ip.Direction == "Left"),
            "Sink 0V DI common/COM0 bus created");

        // (c) Backplane-powered blade/slice module: 0 PowerPins (both empty array and null)
        foreach (var emptyPower in new[] { new D.PlcPowerPinSpec[0], null })
        {
            var bladeCfg = new D.PlcStationConfig
            {
                Plant = "P3", Location = "F1", StartPageNumber = 170,
                PlcTag = "=P3+F1-170IO1", PlcDescription = "Backplane Blade DI/AI",
                PowerPins = emptyPower,
                Channels = new[]
                {
                    new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalInput, Pin = "1", Address = "%IX0.0", Description = "Blade DI0",
                        FieldKind = D.PlcFieldDeviceKind.CrossPageOnly },
                    new D.PlcChannelSpec { Role = D.PlcChannelRole.AnalogInput, Pin = "2", Address = "AI0", Description = "Blade AI0",
                        FieldKind = D.PlcFieldDeviceKind.CrossPageOnly },
                    new D.PlcChannelSpec { Role = D.PlcChannelRole.AnalogOutput, Pin = "3", Address = "AO0", Description = "Blade AO0",
                        FieldKind = D.PlcFieldDeviceKind.CrossPageOnly }
                }
            };
            var bladeSlices = D.PlanPlcPagination(bladeCfg);
            Check(bladeSlices.Count == 1 && bladeSlices[0].UpperPowerPins.Length == 0 && bladeSlices[0].LowerPowerPins.Length == 0,
                "Blade module plans with 0 power pins");
            VerifySliceGeometry(bladeSlices[0], bladeCfg);
            var bladeProj = new Project();
            D.BuildPlcPages(bladeProj, bladeCfg);
            var plccps = bladeProj.Pages[0].Placed.OfType<Function>().Where(f => f.Symbol == "PLCCP").ToArray();
            Check(plccps.Length == 3, "Blade module creates only channel PLCCPs");
            Check(plccps.Single(p => p.Properties.FUNC_PLCADDRESS == "AI0").FunctionDefinition.Id == 4, "AI def 1/4");
            Check(plccps.Single(p => p.Properties.FUNC_PLCADDRESS == "AO0").FunctionDefinition.Id == 5, "AO def 1/5");
        }

        // Negative station validation tests
        ExpectArgumentFailure(() => D.PlanPlcPagination(new D.PlcStationConfig
        {
            PlcTag = "=P1+C1-PLC",
            Channels = new[]
            {
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalInput, Plug = "X1", Pin = "1", Address = "I0.0", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly },
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalInput, Plug = "X1", Pin = "1", Address = "I0.1", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly }
            }
        }), "duplicate PLC pin");

        ExpectArgumentFailure(() => D.PlanPlcPagination(new D.PlcStationConfig
        {
            PlcTag = "=P1+C1-PLC",
            Channels = new[]
            {
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalInput, Pin = "1", Address = "I0.0", FieldKind = D.PlcFieldDeviceKind.RelayCoil, FieldDeviceTag = "=P1+C1-KA1" }
            }
        }), "mismatched RelayCoil on DigitalInput");

        ExpectArgumentFailure(() => D.PlanPlcPagination(new D.PlcStationConfig
        {
            PlcTag = "=P1+C1-PLC",
            AreaLeft = 40, AreaRight = 140, MaxChannelsPerSide = 8,
            Channels = Enumerable.Range(0, 8).Select(i => new D.PlcChannelSpec
            {
                Role = D.PlcChannelRole.DigitalInput, Pin = (i + 1).ToString(CultureInfo.InvariantCulture),
                Address = "I0." + i.ToString(CultureInfo.InvariantCulture), FieldKind = D.PlcFieldDeviceKind.CrossPageOnly
            }).ToArray()
        }), "overflowing narrow frame must reject");
    }

    // Scenario 3: All 5 AnalogSignalKind parameter checks and wiring topologies (native PLCCP & cross-page)
    private static void TestAllFiveAnalogSignalKinds()
    {
        // 1a. TwoWire4To20mA (external loop 24V supply + PlcNegativePin -> ReturnNet + shielded cable + LocationBox)
        {
            var page = new Page { Project = new Project() };
            var coreMap = new K.CableCoreMap();
            var res = D.AddAnalogChannelLoop(page, new D.AnalogChannelConfig
            {
                Origin = new PointD(120, 180),
                DeviceTag = "=P1+F1-160PT1",
                Description = "系统压力变送器",
                PartNumber = "SAMPLE.PT-420",
                SignalKind = D.AnalogSignalKind.TwoWire4To20mA,
                PlcTag = "=P1+C1-150PLC1",
                PlcPlug = "X20",
                PlcPositivePin = "1",
                PlcNegativePin = "2",
                Address = "IW64",
                StripTag = "=P1+C1-160XT1",
                TerminalNumbers = new[] { "1", "2" },
                ShieldTerminal = "SH1",
                SupplyNet = "24V0102",
                ReturnNet = "0V0102",
                FieldLocation = "=P1+F1",
                Cable = new D.FieldCableConfig
                {
                    Tag = "=P1+C1-160W1",
                    Type = "LIYCY 2 x 0.5 mm²",
                    LengthMeters = 12,
                    WireCount = 2,
                    CoreIds = new[] { "WH", "BN" },
                    CoreMap = coreMap
                }
            });
            Check(res.Terminals.Count == 3, "2W4-20mA: 2 signal + 1 SH terminal");
            Check(res.Terminals.Count(t => t.IsProtectiveEarth && t.Name.EndsWith(":SH1")) == 1, "2W4-20mA SH1 PE terminal");
            Check(res.Cables.Count == 1 && coreMap.Recorded["=P1+C1-160W1"].SequenceEqual(new[] { "WH", "BN" }), "2W4-20mA cable cores");
            var plccps = res.Functions.Where(f => f.Symbol == "PLCCP").ToArray();
            Check(plccps.Length == 2 && plccps.All(p => p.FunctionDefinition.Group == 1 && p.FunctionDefinition.Id == 4),
                "2W4-20mA native AI PLCCPs (1/4)");
            Check(plccps.All(p => p.Properties.FUNC_PLCDATATYPE == "INT"),
                "All 2W4-20mA analog PLCCPs (including reference negative pin) must carry default INT data type");
            Check(plccps.Single(p => p.Properties.FUNC_CONNECTIONDESIGNATION[1] == "1").Properties.FUNC_PLCADDRESS == "IW64",
                "2W4-20mA primary pin carries IW64");
            var plcBox = res.Functions.OfType<PLC>().Single();
            Check(res.Ports["shield:earth"].X > plcBox.AreaTopRight.X + 3.0,
                "2W4-20mA PE shield interruption must sit strictly outside the PLCC frame");
            Check(res.Interruptions.Any(ip => ip.Name == "24V0102") &&
                  res.Interruptions.Any(ip => ip.Name == "0V0102") &&
                  res.Interruptions.Any(ip => ip.Name == "PE"), "2W4-20mA supply, return and PE interruptions");
            Check(page.Placed.OfType<LocationBox>().Any(b => b.Name == "=P1+F1"), "2W4-20mA FieldLocation box");
        }

        // 1b. TwoWire4To20mA (module-powered, no SupplyNet, cross-page mode, FE earthing)
        {
            var page = new Page { Project = new Project() };
            var res = D.AddAnalogChannelLoop(page, new D.AnalogChannelConfig
            {
                Origin = new PointD(120, 180),
                DeviceTag = "=P1+F1-160LT1",
                Description = "液位变送器",
                SignalKind = D.AnalogSignalKind.TwoWire4To20mA,
                UseCrossPageInterruptions = true,
                Address = "AI0",
                StripTag = "=P1+C1-160XT2",
                TerminalNumbers = new[] { "1", "2" },
                ShieldEarthNet = "FE"
            });
            Check(res.Functions.Count(f => f.Symbol == "PLCCP") == 0, "Cross-page mode places 0 PLCCPs");
            Check(res.Interruptions.Any(ip => ip.Name == "AI0+") &&
                  res.Interruptions.Any(ip => ip.Name == "AI0-") &&
                  res.Interruptions.Any(ip => ip.Name == "FE"), "Cross-page AI0+/AI0-/FE interruptions");
            Check(res.Terminals.Single(t => t.IsProtectiveEarth).Name.EndsWith(":SH"), "Default SH terminal name");
        }

        // 2. FourWire4To20mA (4 signal/power terminals + SH, 2-core signal-only shielded twisted pair)
        {
            var page = new Page { Project = new Project() };
            var coreMap = new K.CableCoreMap();
            var res = D.AddAnalogChannelLoop(page, new D.AnalogChannelConfig
            {
                Origin = new PointD(100, 180),
                DeviceTag = "=P1+F1-161FT1",
                Description = "电磁流量计",
                SignalKind = D.AnalogSignalKind.FourWire4To20mA,
                PlcTag = "=P1+C1-150PLC1",
                PlcPlug = "X20",
                PlcPositivePin = "3",
                PlcNegativePin = "4",
                Address = "IW66",
                StripTag = "=P1+C1-161XT1",
                TerminalNumbers = new[] { "1", "2", "3", "4" },
                SupplyNet = "24V0103",
                ReturnNet = "0V0103",
                Cable = new D.FieldCableConfig
                {
                    Tag = "=P1+C1-161W1",
                    Type = "RVVP 2 x 0.5 mm²",
                    WireCount = 2,
                    CoreIds = new[] { "1", "2" },
                    CoreMap = coreMap
                }
            });
            Check(res.Terminals.Count == 5, "4W4-20mA: 4 terminals + 1 SH");
            Check(res.Functions.Where(f => f.Symbol == "PLCCP").All(p => p.Properties.FUNC_PLCDATATYPE == "INT"),
                "4W4-20mA all PLCCPs carry INT data type");
            Check(res.Ports["shield:earth"].X > res.Functions.OfType<PLC>().Single().AreaTopRight.X + 3.0,
                "4W4-20mA PE shield interruption strictly outside PLCC");
            Check(res.Ports.ContainsKey("supply") && res.Ports.ContainsKey("return") &&
                  res.Ports.ContainsKey("plc:positive") && res.Ports.ContainsKey("plc:negative") &&
                  res.Ports.ContainsKey("shield:earth"), "4W4-20mA exposes all 5 ports");
            Check(res.Cables.Count == 1 && coreMap.Recorded["=P1+C1-161W1"].Count == 2, "4W4-20mA signal-pair shielded cable");
        }

        // 3. Voltage0To10V (both 2-wire and 3-wire powered variants)
        {
            var p2w = new Page { Project = new Project() };
            var r2w = D.AddAnalogChannelLoop(p2w, new D.AnalogChannelConfig
            {
                Origin = new PointD(120, 180),
                DeviceTag = "=P1+F1-162BT1",
                Description = "位移传感器 0-10V",
                SignalKind = D.AnalogSignalKind.Voltage0To10V,
                PlcTag = "=P1+C1-150PLC1",
                PlcPositivePin = "U0+",
                PlcNegativePin = "U0-",
                Address = "AI2",
                StripTag = "=P1+C1-162XT1",
                TerminalNumbers = new[] { "1", "2" }
            });
            Check(r2w.Terminals.Count == 3, "0-10V 2-wire: 2 signal + SH");
            Check(r2w.Functions.Count(f => f.Symbol == "PLCCP" && f.FunctionDefinition.Id == 4) == 2, "0-10V AI PLCCPs");

            var p3w = new Page { Project = new Project() };
            var r3w = D.AddAnalogChannelLoop(p3w, new D.AnalogChannelConfig
            {
                Origin = new PointD(120, 180),
                DeviceTag = "=P1+F1-162BT2",
                Description = "三线位移传感器 0-10V",
                SignalKind = D.AnalogSignalKind.Voltage0To10V,
                PlcTag = "=P1+C1-150PLC1",
                PlcPositivePin = "U1+",
                PlcNegativePin = "U1-",
                Address = "AI3",
                StripTag = "=P1+C1-162XT2",
                TerminalNumbers = new[] { "1", "2", "3" },
                SupplyNet = "24V0104",
                ReturnNet = "0V0104"
            });
            Check(r3w.Terminals.Count == 4, "0-10V 3-wire: 3 terminals + SH");
            Check(p3w.Placed.Any(s => s.Symbol == "TOUR") && r3w.Interruptions.Any(ip => ip.Name == "0V0104"),
                "0-10V 3-wire ties common return to 0V0104");
        }

        // 4. RtdPt100ThreeWire (3 PLC pins + 3 signal terminals + SH + internal B-b bridge)
        {
            var page = new Page { Project = new Project() };
            var coreMap = new K.CableCoreMap();
            var res = D.AddAnalogChannelLoop(page, new D.AnalogChannelConfig
            {
                Origin = new PointD(120, 180),
                DeviceTag = "=P1+F1-163TT1",
                Description = "烘箱温度 PT100",
                SignalKind = D.AnalogSignalKind.RtdPt100ThreeWire,
                PlcTag = "=P1+C1-150PLC1",
                PlcPlug = "X21",
                PlcPositivePin = "1",
                PlcNegativePin = "2",
                PlcThirdPin = "3",
                Address = "IW70",
                StripTag = "=P1+C1-163XT1",
                TerminalNumbers = new[] { "1", "2", "3" },
                Cable = new D.FieldCableConfig
                {
                    Tag = "=P1+C1-163W1",
                    Type = "RVVP 3 x 0.5 mm²",
                    WireCount = 3,
                    CoreIds = new[] { "RD", "WH", "WH2" },
                    CoreMap = coreMap
                }
            });
            Check(res.Terminals.Count == 4, "PT100 3-wire: 3 signal + SH");
            Check(res.Functions.Count(f => f.Symbol == "PLCCP" && f.FunctionDefinition.Id == 4) == 3, "PT100 3 AI PLCCPs");
            Check(res.Functions.Where(f => f.Symbol == "PLCCP").All(p => p.Properties.FUNC_PLCDATATYPE == "INT"),
                "PT100 all 3 PLCCPs carry INT data type");
            Check(res.Ports["shield:earth"].X > res.Functions.OfType<PLC>().Single().AreaTopRight.X + 3.0,
                "PT100 PE shield interruption strictly outside PLCC");
            Check(res.Ports.ContainsKey("plc:positive") && res.Ports.ContainsKey("plc:negative") && res.Ports.ContainsKey("plc:third"),
                "PT100 exposes all 3 PLC ports");
            Check(page.Graphics.Count(g => g.StartsWith("DASH:")) >= 5, "PT100 draws B-b compensation bridge + shield drain");
            Check(coreMap.Recorded["=P1+C1-163W1"].Count == 3, "PT100 3 cable cores recorded");
        }

        // 5. AnalogOutput4To20mA (output orientation: PLCCP variant 2 facing Down, def 1/5 AO, field actuator below)
        {
            var page = new Page { Project = new Project() };
            var res = D.AddAnalogChannelLoop(page, new D.AnalogChannelConfig
            {
                Origin = new PointD(120, 100),
                DeviceTag = "=P1+F1-164YV1",
                Description = "比例调节阀",
                SignalKind = D.AnalogSignalKind.AnalogOutput4To20mA,
                PlcTag = "=P1+C1-150PLC1",
                PlcPlug = "X22",
                PlcPositivePin = "AQ0+",
                PlcNegativePin = "AQ0-",
                Address = "QW64",
                StripTag = "=P1+C1-164XT1",
                TerminalNumbers = new[] { "1", "2" },
                ShieldEarthNet = "FE"
            });
            Check(res.Terminals.Count == 3, "AO 4-20mA: 2 signal + SH");
            var aoPins = res.Functions.Where(f => f.Symbol == "PLCCP").ToArray();
            Check(aoPins.Length == 2 && aoPins.All(p => p.Variant == 2 && p.FunctionDefinition.Id == 5),
                "AO uses PLCCP v2 (Down) and FunctionDefinition 1/5");
            Check(aoPins.All(p => p.Properties.FUNC_PLCDATATYPE == "INT"),
                "AO all PLCCPs carry INT data type");
            Check(res.Ports["shield:earth"].X > res.Functions.OfType<PLC>().Single().AreaTopRight.X + 3.0,
                "AO FE shield interruption strictly outside PLCC");
            Check(res.Ports["plc:positive"].Y > res.Ports["device:+"].Y, "AO PLC sits above field actuator");
            Check(res.Interruptions.Single(ip => ip.Name == "FE").Direction == "Up", "AO shield earth points Up toward cabinet bus");
        }
    }

    private static void TestInlineAnalogAndMultiRailOrdering()
    {
        var cfg = new D.PlcStationConfig
        {
            Plant = "P4", Location = "C1", StartPageNumber = 180,
            PlcTag = "=P4+C1-180PLC1", PlcDescription = "Mixed IO + Analog",
            StripTag = "=P4+C1-180XT1",
            MaxChannelsPerSide = 4,
            MinColumnPitchMm = 32,
            MaxColumnPitchMm = 48,
            PowerPins = new[]
            {
                new D.PlcPowerPinSpec { Plug = "X1", Pin = "1", Label = "L1+", NetName = "24V_CPU", UpperSide = true, Group = 2, Kind = 5 },
                new D.PlcPowerPinSpec { Plug = "X1", Pin = "2", Label = "L2+", NetName = "24V_IO", UpperSide = true, Group = 2, Kind = 5 },
                new D.PlcPowerPinSpec { Plug = "X1", Pin = "3", Label = "M1", NetName = "0V_CPU", UpperSide = false, Group = 2, Kind = 6 },
                new D.PlcPowerPinSpec { Plug = "X1", Pin = "4", Label = "M2", NetName = "0V_IO", UpperSide = false, Group = 2, Kind = 6 }
            },
            Channels = new[]
            {
                new D.PlcChannelSpec
                {
                    Role = D.PlcChannelRole.AnalogInput, Plug = "X2", Pin = "1", SecondPin = "2",
                    Address = "IW64", Description = "Pressure",
                    FieldKind = D.PlcFieldDeviceKind.AnalogTransmitter,
                    FieldDeviceTag = "=P4+F1-180PT1",
                    TerminalNumber = "1", ExtraTerminalNumbers = new[] { "2" }, ShieldTerminal = "SH1",
                    AnalogKind = D.AnalogSignalKind.TwoWire4To20mA
                },
                new D.PlcChannelSpec
                {
                    Role = D.PlcChannelRole.AnalogOutput, Plug = "X3", Pin = "1", SecondPin = "2",
                    Address = "QW64", Description = "Valve Cmd",
                    FieldKind = D.PlcFieldDeviceKind.AnalogTransmitter,
                    FieldDeviceTag = "=P4+F1-180YV1",
                    TerminalNumber = "3", ExtraTerminalNumbers = new[] { "4" }, ShieldTerminal = "SH2",
                    ShieldEarthNet = "FE",
                    AnalogKind = D.AnalogSignalKind.AnalogOutput4To20mA
                }
            }
        };
        var slices = D.PlanPlcPagination(cfg);
        Check(slices.Count == 1, "Mixed inline analog station fits on 1 page");
        VerifySliceGeometry(slices[0], cfg);
        var proj = new Project();
        var built = D.BuildPlcPages(proj, cfg);
        var page = proj.Pages[0];
        // Verify upper power rail non-crossing order: 24V_CPU (shorter maxX) has LOWER Y than 24V_IO (longer maxX).
        var ipCpu = page.Placed.OfType<InterruptionPoint>().Single(ip => ip.Name == "24V_CPU");
        var ipIo = page.Placed.OfType<InterruptionPoint>().Single(ip => ip.Name == "24V_IO");
        Check(ipCpu.Location.Y < ipIo.Location.Y, "Upper multi-rail ordering must put shorter span below longer span");
        // Verify lower power rail non-crossing order: 0V_IO (longer maxX) has LOWER Y than 0V_CPU (shorter maxX).
        var ip0Cpu = page.Placed.OfType<InterruptionPoint>().Single(ip => ip.Name == "0V_CPU");
        var ip0Io = page.Placed.OfType<InterruptionPoint>().Single(ip => ip.Name == "0V_IO");
        Check(ip0Io.Location.Y < ip0Cpu.Location.Y, "Lower multi-rail ordering must put longer span below shorter span");
        // Verify inline analog terminals + SH1/SH2 shield terminals placed and all analog PLCCPs have INT data type.
        Check(built[0].Terminals.Count == 6, "4 signal + 2 shield terminals placed inline");
        Check(built[0].Terminals.Count(t => t.IsProtectiveEarth) == 2, "Both SH1 and SH2 are PE shield terminals");
        var inlineAnalogPlccps = page.Placed.OfType<Function>().Where(f => f.Symbol == "PLCCP" &&
            f.FunctionDefinition != null && f.FunctionDefinition.Group == 1).ToArray();
        Check(inlineAnalogPlccps.Length == 4 && inlineAnalogPlccps.All(p => p.Properties.FUNC_PLCDATATYPE == "INT"),
            "Inline analog primary and secondary PLCCPs must all carry INT data type");
    }

    private static void TestAnalogValidationFailures()
    {
        // Fail-fast parameter validation tests (must throw ArgumentException and leave page untouched!)
        Action<Action<D.AnalogChannelConfig>, string> rejectAnalog = (mutate, why) =>
        {
            var page = new Page { Project = new Project() };
            var cfg = new D.AnalogChannelConfig
            {
                Origin = new PointD(120, 180),
                DeviceTag = "=P1+F1-160PT1",
                Description = "Test Analog",
                SignalKind = D.AnalogSignalKind.RtdPt100ThreeWire,
                PlcTag = "=P1+C1-150PLC1",
                PlcPositivePin = "1",
                PlcNegativePin = "2",
                PlcThirdPin = "3",
                Address = "IW70",
                StripTag = "=P1+C1-160XT1",
                TerminalNumbers = new[] { "1", "2", "3" }
            };
            mutate(cfg);
            ExpectArgumentFailure(() => D.AddAnalogChannelLoop(page, cfg), why);
            Check(page.Placed.Count == 0 && page.Graphics.Count == 0, "Fail-fast left objects on page for: " + why);
        };

        rejectAnalog(c => c.PlcThirdPin = null, "RTD missing PlcThirdPin");
        rejectAnalog(c => c.PlcThirdPin = "2", "RTD duplicate PlcThirdPin");
        rejectAnalog(c => { c.SignalKind = D.AnalogSignalKind.TwoWire4To20mA; c.TerminalNumbers = new[] { "1", "2" }; }, "Non-RTD supplied PlcThirdPin");
        rejectAnalog(c => { c.SignalKind = D.AnalogSignalKind.FourWire4To20mA; c.PlcThirdPin = null; c.TerminalNumbers = new[] { "1", "2", "3", "4" }; c.SupplyNet = "24V"; c.ReturnNet = null; }, "4W missing ReturnNet");
        rejectAnalog(c => { c.SignalKind = D.AnalogSignalKind.FourWire4To20mA; c.PlcThirdPin = null; c.TerminalNumbers = new[] { "1", "2" }; c.SupplyNet = "24V"; c.ReturnNet = "0V"; }, "4W wrong terminal count");
        rejectAnalog(c => { c.SignalKind = D.AnalogSignalKind.TwoWire4To20mA; c.PlcThirdPin = null; c.TerminalNumbers = new[] { "1", "2" }; c.SupplyNet = "24V"; c.ReturnNet = null; }, "2W external SupplyNet + PlcNegativePin without ReturnNet");
        rejectAnalog(c => { c.SignalKind = D.AnalogSignalKind.Voltage0To10V; c.PlcThirdPin = null; c.TerminalNumbers = new[] { "1", "2", "3" }; c.SupplyNet = null; }, "0-10V 3 terminals without SupplyNet");
        rejectAnalog(c => { c.SignalKind = D.AnalogSignalKind.AnalogOutput4To20mA; c.PlcThirdPin = null; c.TerminalNumbers = new[] { "1", "2" }; c.ShieldTerminal = "2"; }, "ShieldTerminal collides with signal terminal");
        rejectAnalog(c => { c.SignalKind = D.AnalogSignalKind.AnalogOutput4To20mA; c.PlcThirdPin = null; c.TerminalNumbers = new[] { "1:1", "2" }; }, "Colon in terminal number");
        rejectAnalog(c => { c.SignalKind = (D.AnalogSignalKind)99; }, "Invalid AnalogSignalKind enum");
        rejectAnalog(c =>
        {
            c.SignalKind = D.AnalogSignalKind.TwoWire4To20mA;
            c.PlcThirdPin = null;
            c.TerminalNumbers = new[] { "1", "2" };
            c.Cable = new D.FieldCableConfig { Tag = "=P1+C1-160W1", Type = "2x0.5", WireCount = 1, CoreIds = new[] { "1", "2" } };
        }, "Cable WireCount smaller than signal core count");
    }

    private static void TestR05RightPowerConnectorsAndZoneBoxes()
    {
        var channels = new List<D.PlcChannelSpec>();
        for (int i = 0; i < 8; i++)
        {
            channels.Add(new D.PlcChannelSpec
            {
                Role = D.PlcChannelRole.DigitalInput,
                Plug = i < 4 ? "X10" : "X11",
                Pin = (4 + (i % 4)).ToString(CultureInfo.InvariantCulture),
                Address = "I0." + i.ToString(CultureInfo.InvariantCulture),
                Description = "DI-" + i.ToString(CultureInfo.InvariantCulture),
                FieldKind = D.PlcFieldDeviceKind.PushButtonNO,
                FieldDeviceTag = "=P5+F1-150SB" + (i + 1).ToString(CultureInfo.InvariantCulture),
                TerminalNumber = (i + 1).ToString(CultureInfo.InvariantCulture),
                CommonNet = "24V0102"
            });
            channels.Add(new D.PlcChannelSpec
            {
                Role = D.PlcChannelRole.DigitalOutput,
                Plug = i < 4 ? "X12" : "X13",
                Pin = (4 + (i % 4)).ToString(CultureInfo.InvariantCulture),
                Address = "Q0." + i.ToString(CultureInfo.InvariantCulture),
                Description = "DO-" + i.ToString(CultureInfo.InvariantCulture),
                FieldKind = i < 4 ? D.PlcFieldDeviceKind.RelayCoil : D.PlcFieldDeviceKind.PilotLamp,
                FieldDeviceTag = "=P5+C1-150OUT" + (i + 1).ToString(CultureInfo.InvariantCulture),
                CommonNet = "0V0102"
            });
        }

        var cfg = new D.PlcStationConfig
        {
            Plant = "P5",
            Location = "C1",
            FieldLocation = "F1",
            StartPageNumber = 150,
            PlcTag = "=P5+C1-150IO1",
            PlcDescription = "8入8出集中I/O模块",
            StripTag = "=P5+C1-150XT1",
            UpperZoneCaption = "柜门操作按钮与现场输入区",
            LowerZoneCaption = "指示灯与中间继电器输出区",
            PowerPins = new[]
            {
                new D.PlcPowerPinSpec { Plug = "X10", Pin = "3", Label = "1M", NetName = "0V0102", UpperSide = true, Group = 2, Kind = 6 },
                new D.PlcPowerPinSpec { Plug = "X11", Pin = "3", Label = "2M", NetName = "0V0102", UpperSide = true, Group = 2, Kind = 6 },
                new D.PlcPowerPinSpec { Plug = "X12", Pin = "2", Label = "3L+", NetName = "24V0102", UpperSide = false, Group = 2, Kind = 5 },
                new D.PlcPowerPinSpec { Plug = "X13", Pin = "2", Label = "4L+", NetName = "24V0102", UpperSide = false, Group = 2, Kind = 5 },
                new D.PlcPowerPinSpec { Plug = "X12", Pin = "3", Label = "3M", NetName = "0V0102", UpperSide = false, Group = 2, Kind = 6 },
                new D.PlcPowerPinSpec { Plug = "X13", Pin = "3", Label = "4M", NetName = "0V0102", UpperSide = false, Group = 2, Kind = 6 }
            },
            Channels = channels.ToArray()
        };

        var slices = D.PlanPlcPagination(cfg);
        Check(slices.Count == 1, "R05 8DI+8DO fits on 1 page");
        VerifySliceGeometry(slices[0], cfg);
        Check(slices[0].UpperPowerPinX.Min() > slices[0].UpperChannelX.Max(),
            "1M/2M must sit strictly on right side of PLCC frame");
        Check(slices[0].LowerPowerPinX.Min() > slices[0].LowerChannelX.Max(),
            "3L+/4L+/3M/4M must sit strictly on right side of PLCC frame");

        var proj = new Project();
        D.BuildPlcPages(proj, cfg);
        var page = proj.Pages[0];
        VerifyPlccpLabelsInset(page, slices[0]);

        // Connector group headers X10/X11/X12/X13
        Check(page.Graphics.Any(g => g.StartsWith("TEXT:X10 (I0.0-I0.3)")), "X10 connector group caption missing");
        Check(page.Graphics.Any(g => g.StartsWith("TEXT:X11 (I0.4-I0.7)")), "X11 connector group caption missing");
        Check(page.Graphics.Any(g => g.StartsWith("TEXT:X12 (Q0.0-Q0.3)")), "X12 connector group caption missing");
        Check(page.Graphics.Any(g => g.StartsWith("TEXT:X13 (Q0.4-Q0.7)")), "X13 connector group caption missing");

        // Cyan dashed upper & lower zone boxes + non-overlapping bounds
        Check(page.Graphics.Contains("TEXT:柜门操作按钮与现场输入区"), "UpperZoneCaption missing");
        Check(page.Graphics.Contains("TEXT:指示灯与中间继电器输出区"), "LowerZoneCaption missing");
        var rectEntries = page.Graphics.Where(g => g.StartsWith("RECT:")).ToArray();
        Check(rectEntries.Length == 2, "Expected exactly 2 cyan dashed zone rectangles (upper + lower)");
        Func<string, double[]> parseRect = s =>
        {
            var body = s.Substring("RECT:".Length);
            var parts = body.Split(new[] { "->" }, StringSplitOptions.None);
            var p1 = parts[0].Split(',');
            var p2 = parts[1].Split(',');
            return new[]
            {
                Double.Parse(p1[0], CultureInfo.InvariantCulture),
                Double.Parse(p1[1], CultureInfo.InvariantCulture),
                Double.Parse(p2[0], CultureInfo.InvariantCulture),
                Double.Parse(p2[1], CultureInfo.InvariantCulture)
            };
        };
        var upperRect = parseRect(rectEntries[0]);
        var lowerRect = parseRect(rectEntries[1]);
        Check(upperRect[3] <= slices[0].UpperBusY - 3.9,
            "Upper cyan zone box top must sit strictly below top +24V horizontal busbar");
        Check(lowerRect[0] <= slices[0].LowerChannelX.Min() - 28.0 || Math.Abs(lowerRect[0] - (cfg.AreaLeft + 2.0)) < 0.01,
            "Lower DO cyan box left edge must expand left to enclose relay labels");
        Check(lowerRect[1] > slices[0].LowerBusY && lowerRect[1] <= slices[0].LowerFieldY - 20.0,
            "Lower DO cyan box bottom must drop below relay contact mirror while staying above 0V rail");

        // Horizontal 24V / 0V busbar wire numbers offset +2.2 mm ABOVE the horizontal rail
        var busCdps = page.Placed.OfType<ConnectionDefinitionPoint>()
            .Where(c => Math.Abs(c.Location.Y - slices[0].UpperBusY) < 0.01 || Math.Abs(c.Location.Y - slices[0].LowerBusY) < 0.01)
            .ToArray();
        Check(busCdps.Length >= 2, "Expected horizontal 24V and 0V busbar wire number CDPs");
        foreach (var cdp in busCdps)
        {
            var activeLbl = cdp.PropertyPlacements.SingleOrDefault(p => !p.Removed && p.IsVisible && p.DisplayedProperty.AsInt == 31011);
            Check(activeLbl != null && activeLbl.Location.Y >= 2.0 &&
                  activeLbl.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.BottomCenter,
                "Horizontal busbar wire label must sit >= 2.0 mm ABOVE rail (BottomCenter)");
        }

        // No double-nested cyan boxes when FieldBoxCaption already encloses upper DI buttons AND long DO caption expands boxRight!
        var cfgNoDouble = new D.PlcStationConfig
        {
            Plant = "P5", Location = "C1", FieldLocation = "F1", StartPageNumber = 151,
            PlcTag = "=P5+C1-151IO1", PlcDescription = "NoDoubleBoxCheck",
            StripTag = "=P5+C1-151XT1",
            UpperZoneCaption = "冗余上区标题",
            LowerZoneCaption = "主控柜下排超长中文描述中间继电器与现场指示灯输出控制分区",
            Channels = new[]
            {
                new D.PlcChannelSpec
                {
                    Role = D.PlcChannelRole.DigitalInput, Plug = "X10", Pin = "4", Address = "I0.0",
                    Description = "启动按钮", FieldKind = D.PlcFieldDeviceKind.PushButtonNO,
                    FieldDeviceTag = "=P5+F1-151SB1", TerminalNumber = "1", CommonNet = "24V0101",
                    FieldBoxCaption = "柜门按钮盒"
                },
                new D.PlcChannelSpec
                {
                    Role = D.PlcChannelRole.DigitalOutput, Plug = "X12", Pin = "4", Address = "Q0.0",
                    Description = "继电器1", FieldKind = D.PlcFieldDeviceKind.RelayCoil,
                    FieldDeviceTag = "=P5+C1-151KA1", CommonNet = "0V0101"
                }
            }
        };
        var projNoDouble = new Project();
        D.BuildPlcPages(projNoDouble, cfgNoDouble);
        var pgNoDouble = projNoDouble.Pages[0];
        var ndSlices = D.PlanPlcPagination(cfgNoDouble);
        Check(pgNoDouble.Placed.OfType<LocationBox>().Count() == 1, "Upper FieldBoxCaption draws 1 LocationBox");
        Check(pgNoDouble.Placed.OfType<LocationBox>().Single().TopRight.Y <= ndSlices[0].UpperBusY - 3.9,
            "Upper FieldLocationBox must sit strictly below top +24V busbar");
        Check(!pgNoDouble.Graphics.Contains("TEXT:冗余上区标题"),
            "UpperZoneCaption must not draw a second colliding cyan box over channels covered by FieldBoxCaption");
        var ndRects = pgNoDouble.Graphics.Where(g => g.StartsWith("RECT:")).ToArray();
        Check(ndRects.Length == 1, "Only lower DO cyan box drawn (no double-nested upper cyan rect)");
        var wideLower = parseRect(ndRects[0]);
        Check(wideLower[2] - wideLower[0] >= 70.0,
            "Lower DO cyan box must expand right to contain long LowerZoneCaption without overflow");

        // Single-relay DO zone + neighboring CrossPageOnly Q0.1: DO box expands >= maxRelayX + 26 mm for contact mirror
        // without swallowing Q0.1, and DO caption sits in a vertical-wire-free span clear of Q0.0 wire!
        var cfgSingleDo = new D.PlcStationConfig
        {
            Plant = "P5", Location = "C1", FieldLocation = "F1", StartPageNumber = 152,
            PlcTag = "=P5+C1-152IO1", PlcDescription = "SingleRelayDoZoneCheck",
            StripTag = "=P5+C1-152XT1",
            LowerZoneCaption = "数字量输出与中间继电器驱动区 (DO)",
            Channels = new[]
            {
                new D.PlcChannelSpec
                {
                    Role = D.PlcChannelRole.DigitalOutput, Plug = "X12", Pin = "4", Address = "Q0.0",
                    Description = "伺服运行使能", FieldKind = D.PlcFieldDeviceKind.RelayCoil,
                    FieldDeviceTag = "=P5+C1-152KA1", CommonNet = "0V0101", WireNumber = "15221"
                },
                new D.PlcChannelSpec
                {
                    Role = D.PlcChannelRole.DigitalOutput, Plug = "X12", Pin = "5", Address = "Q0.1",
                    Description = "压装伸出电磁阀", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly
                },
                new D.PlcChannelSpec
                {
                    Role = D.PlcChannelRole.DigitalOutput, Plug = "X12", Pin = "6", Address = "Q0.2",
                    Description = "压装回退电磁阀", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly
                }
            }
        };
        var projSingleDo = new Project();
        D.BuildPlcPages(projSingleDo, cfgSingleDo);
        var pgSingleDo = projSingleDo.Pages[0];
        var sdSlices = D.PlanPlcPagination(cfgSingleDo);
        double relayX = sdSlices[0].LowerChannelX[0];
        double nextDoX = sdSlices[0].LowerChannelX[1];
        var sdRects = pgSingleDo.Graphics.Where(g => g.StartsWith("RECT:")).ToArray();
        Check(sdRects.Length == 1, "Expected 1 lower DO cyan dashed box");
        var sdLower = parseRect(sdRects[0]);
        Check(sdLower[2] >= relayX + 26.0,
            "Lower DO cyan box right edge must extend >= maxRelayX + 26 mm so contact mirror stays inside border");
        Check(sdLower[2] <= nextDoX - 4.9,
            "Lower DO cyan box right edge must stay strictly clear of neighboring CrossPageOnly wire Q0.1");
        var doCap = pgSingleDo.ZoneLabels.Single(t => t.Value == "数字量输出与中间继电器驱动区 (DO)");
        Check(doCap.Location.X >= relayX + 2.0 && doCap.Location.X < sdLower[2] - 4.0,
            "DO cyan zone caption must avoid vertical wire 15221 by sitting in wire-free span right of relay wire");

        // Right-side multi-pin jumpers (TOUR for upper 1M/2M, TOUL for lower 3L+/4L+)
        Check(page.Placed.Any(s => s.Symbol == "TOUR"), "Upper right 1M/2M jumper should use TOUR");
        Check(page.Placed.Any(s => s.Symbol == "TOUL"), "Lower right 3L+/4L+ jumper should use TOUL");

        // Legacy opt-out: PlacePowerPinsOnRight = false puts non-FE power pins on left of channels
        cfg.PlacePowerPinsOnRight = false;
        var leftSlices = D.PlanPlcPagination(cfg);
        VerifySliceGeometry(leftSlices[0], cfg);
        Check(leftSlices[0].UpperPowerPinX.Max() < leftSlices[0].UpperChannelX.Min(),
            "PlacePowerPinsOnRight=false must place non-FE power pins on left");
    }

    private static void TestV270PlcUniversalGenerality()
    {
        // 1. Long Chinese descriptions wrap + long Rockwell PLCCP addresses shrink + PlacePlugGroupHeaders sit INSIDE PLCC!
        //    Also interleaved captioned/uncaptioned cyan boxes NEVER overlap and exclude RelayContactX,
        //    and 3 distinct lower common nets allocate 3 strictly distinct Y rails (zero short-circuit!).
        var channels = new List<D.PlcChannelSpec>();
        for (int i = 0; i < 6; i++)
        {
            channels.Add(new D.PlcChannelSpec
            {
                Role = D.PlcChannelRole.DigitalInput,
                Plug = "X10",
                Pin = (i + 1).ToString(CultureInfo.InvariantCulture),
                Address = "Local:1:I.Pt0" + i.ToString(CultureInfo.InvariantCulture) + "_Input_Data",
                Description = "自动生产线主上料光电开关到位检测信号" + (i + 1).ToString(CultureInfo.InvariantCulture),
                FieldKind = D.PlcFieldDeviceKind.PushButtonNO,
                FieldDeviceTag = "=V27+F1-150SB" + (i + 1).ToString(CultureInfo.InvariantCulture),
                TerminalNumber = (i + 1).ToString(CultureInfo.InvariantCulture),
                CommonNet = "24V01",
                FieldBoxCaption = (i == 2 || i == 3) ? "中段按钮盒" : null
            });
        }
        // 4 lower DO channels with 3 distinct common nets (0V01, 0V02, 24VAC_N) + 1 RelayCoil auxiliary contact!
        string[] lowerCommons = { "0V01", "0V02", "24VAC_N", "0V01" };
        for (int i = 0; i < 4; i++)
        {
            channels.Add(new D.PlcChannelSpec
            {
                Role = D.PlcChannelRole.DigitalOutput,
                Plug = "X20",
                Pin = (i + 1).ToString(CultureInfo.InvariantCulture),
                Address = "Local:2:O.Pt0" + i.ToString(CultureInfo.InvariantCulture) + "_Output_Data",
                Description = "高密度多工位气动电磁阀输出驱动回路" + (i + 1).ToString(CultureInfo.InvariantCulture),
                FieldKind = i == 3 ? D.PlcFieldDeviceKind.RelayCoil : D.PlcFieldDeviceKind.SolenoidValve,
                FieldDeviceTag = "=V27+C1-150KA" + (i + 1).ToString(CultureInfo.InvariantCulture),
                TerminalNumber = (10 + i).ToString(CultureInfo.InvariantCulture),
                CommonNet = lowerCommons[i],
                OutputContactPageNet = i == 3 ? "24V03" : null,
                RelayContactTargetNet = i == 3 ? "RUN_CMD" : null
            });
        }

        var cfg = new D.PlcStationConfig
        {
            Plant = "V27",
            Location = "C1",
            FieldLocation = "F1",
            StartPageNumber = 150,
            PlcTag = "=V27+C1-150PLC1",
            PlcDescription = "Mixed Controller",
            StripTag = "=V27+C1-150XT1",
            MaxColumnPitchMm = 24,
            UpperZoneCaption = "通用输入区",
            LowerZoneCaption = "长中文下排输出驱动区域说明用于验证不吞并右侧继电器触点列",
            Channels = channels.ToArray()
        };
        var slices = D.PlanPlcPagination(cfg);
        var proj = new Project();
        D.BuildPlcPages(proj, cfg);
        var pg = proj.Pages[0];
        var sl = slices[0];
        VerifyPlccpLabelsInset(pg, sl);

        // Verify long Chinese descriptions wrapped with newline on field devices
        var fieldBtns = pg.Placed.OfType<Function>().Where(f => f.Symbol == "SSD").ToArray();
        Check(fieldBtns.Length == 6 && fieldBtns.All(b => b.Description != null && b.Description.Contains("\n")),
            "Long Chinese DI descriptions must wrap cleanly inside column pitch");

        // Verify long Rockwell PLCCP addresses shrank font height below nominal 1.4 mm
        var addrLbls = pg.Placed.OfType<Function>().Where(f => f.Symbol == "PLCCP")
            .SelectMany(f => f.PropertyPlacements.Where(p => p.IsVisible && !p.Removed && p.DisplayedProperty.AsInt == 20401))
            .ToArray();
        Check(addrLbls.Length == 10 && addrLbls.All(p => p.Height < 1.39),
            "Long Rockwell PLCCP addresses must auto-shrink height below 1.4 mm to prevent wire/column collisions");

        // Verify PlacePlugGroupHeaders sit strictly INSIDE PLCC [BoxBottom, BoxTop] clear of external channel wires!
        var plugHdrs = pg.ZoneLabels.Where(t => t.Value.StartsWith("X10") || t.Value.StartsWith("X20")).ToArray();
        Check(plugHdrs.Length == 2 && plugHdrs.All(t => t.Location.Y > sl.BoxBottom && t.Location.Y < sl.BoxTop),
            "PlacePlugGroupHeaders must sit strictly inside PLCC top/bottom edges clear of vertical channel wires");

        // Verify 3 distinct lower common nets got 3 strictly distinct Y coordinates (zero short-circuit!)
        var lowerRailIps = pg.Placed.OfType<InterruptionPoint>()
            .Where(ip => ip.Direction == "Left" && (ip.Name == "0V01" || ip.Name == "0V02" || ip.Name == "24VAC_N"))
            .ToArray();
        Check(lowerRailIps.Length == 3 && lowerRailIps.Select(ip => Math.Round(ip.Location.Y, 2)).Distinct().Count() == 3,
            "3 distinct lower common nets must occupy 3 strictly distinct Y rails (zero short-circuit)");
        Check(lowerRailIps.All(ip => ip.Location.Y >= cfg.AreaBottom + cfg.GridMm - 0.01),
            "All lower common rails must stay >= AreaBottom + GridMm");

        // Verify interleaved upper cyan boxes (SIDE [0..1], FIELD [2..3], SIDE [4..5]) are strictly non-overlapping (>= 4 mm aisle)!
        Func<string, double[]> parseRect = s =>
        {
            var body = s.Substring("RECT:".Length);
            var parts = body.Split(new[] { "->" }, StringSplitOptions.None);
            var p1 = parts[0].Split(',');
            var p2 = parts[1].Split(',');
            return new[]
            {
                Double.Parse(p1[0], CultureInfo.InvariantCulture),
                Double.Parse(p1[1], CultureInfo.InvariantCulture),
                Double.Parse(p2[0], CultureInfo.InvariantCulture),
                Double.Parse(p2[1], CultureInfo.InvariantCulture)
            };
        };
        var upperBoxes = new List<Tuple<double, double>>();
        foreach (var lb in pg.Placed.OfType<LocationBox>())
            if (lb.BottomLeft.Y > sl.BoxTop) upperBoxes.Add(Tuple.Create(lb.BottomLeft.X, lb.TopRight.X));
        foreach (var g in pg.Graphics.Where(s => s.StartsWith("RECT:")))
        {
            var r = parseRect(g);
            if (r[1] > sl.BoxTop) upperBoxes.Add(Tuple.Create(r[0], r[2]));
        }
        upperBoxes = upperBoxes.OrderBy(b => b.Item1).ToList();
        Check(upperBoxes.Count == 3, "Interleaved uncaptioned/captioned/uncaptioned channels must partition into 3 cyan boxes, got " + upperBoxes.Count);
        for (int b = 1; b < upperBoxes.Count; b++)
            Check(upperBoxes[b].Item1 >= upperBoxes[b - 1].Item2 + 3.9,
                "Adjacent cyan boxes must maintain >= 4 mm clearance without overlap");

        // Verify lower cyan box excludes RelayContactX!
        double relayContactX = sl.RelayContactX.First(x => x > 0.0);
        var lowerRects = pg.Graphics.Where(s => s.StartsWith("RECT:")).Select(parseRect).Where(r => r[3] < sl.BoxBottom).ToArray();
        Check(lowerRects.Length == 1 && lowerRects[0][2] <= relayContactX - 9.9,
            "Lower cyan zone box must exclude RelayContactX");

        // 2. PLC module I/O role validation (heuristic DI-only + explicit AllowedRoles + AllowMixedIoOverride)
        ExpectArgumentFailure(() => D.PlanPlcPagination(new D.PlcStationConfig
        {
            PlcTag = "=V27+C1-151DI1",
            PlcPartNumber = "6ES7131-6BH01-0BA0",
            PlcDescription = "DI 16x 24VDC",
            Channels = new[]
            {
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalOutput, Pin = "1", Address = "Q0.0", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly }
            }
        }), "DigitalOutput on 6ES7131 DI-only module must throw");

        ExpectArgumentFailure(() => D.PlanPlcPagination(new D.PlcStationConfig
        {
            PlcTag = "=V27+C1-151DI2",
            PlcPartNumber = "6ES7221-1BH32-0XB0",
            PlcDescription = "SM1221 DI 16x",
            Channels = new[]
            {
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalOutput, Pin = "1", Address = "Q0.0", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly }
            }
        }), "DigitalOutput on 6ES7221 DI-only module must throw");

        ExpectArgumentFailure(() => D.PlanPlcPagination(new D.PlcStationConfig
        {
            PlcTag = "=V27+C1-151DI3",
            AllowedRoles = new[] { D.PlcChannelRole.DigitalInput },
            Channels = new[]
            {
                new D.PlcChannelSpec { Role = D.PlcChannelRole.AnalogInput, Pin = "1", Address = "IW0", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly }
            }
        }), "Disallowed role under explicit AllowedRoles must throw");

        // AllowMixedIoOverride = true bypasses heuristic cleanly
        var overrideSlices = D.PlanPlcPagination(new D.PlcStationConfig
        {
            PlcTag = "=V27+C1-151DI4",
            PlcPartNumber = "6ES7131-6BH01-0BA0",
            AllowMixedIoOverride = true,
            Channels = new[]
            {
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalOutput, Pin = "1", Address = "Q0.0", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly }
            }
        });
        Check(overrideSlices.Count == 1, "AllowMixedIoOverride=true permits override");

        // 3. Continuation-page CableGroup core tracking (cores 1..8 on page 1, 9..12 on page 2 -> zero duplicate cores!)
        var coreMapCont = new K.CableCoreMap();
        var contChs = Enumerable.Range(0, 12).Select(i => new D.PlcChannelSpec
        {
            Role = D.PlcChannelRole.DigitalInput,
            Plug = "X1",
            Pin = (i + 1).ToString(CultureInfo.InvariantCulture),
            Address = "I0." + i.ToString(CultureInfo.InvariantCulture),
            Description = "S" + i.ToString(CultureInfo.InvariantCulture),
            FieldKind = D.PlcFieldDeviceKind.CrossPageOnly,
            CableGroup = "SHARED_DI_CABLE"
        }).ToArray();
        D.BuildPlcPages(new Project(), new D.PlcStationConfig
        {
            Plant = "V27", Location = "C1", StartPageNumber = 160,
            PlcTag = "=V27+C1-160PLC1", MaxChannelsPerSide = 8,
            CoreMap = coreMapCont,
            Channels = contChs
        });
        Check(coreMapCont.Recorded.Count == 1, "Continuation CableGroup must share one cable tag across pages");
        var contCores = coreMapCont.Recorded.Values.Single();
        Check(contCores.SequenceEqual(Enumerable.Range(1, 12).Select(n => n.ToString(CultureInfo.InvariantCulture))),
            "Continuation CableGroup cores must run continuously 1..12 across pages, got: " + String.Join(",", contCores.ToArray()));

        // 4. Optional AnalogChannelConfig.DataType (e.g. REAL instead of hardcoded INT)
        var realPage = new Page { Project = new Project() };
        var realRes = D.AddAnalogChannelLoop(realPage, new D.AnalogChannelConfig
        {
            Origin = new PointD(120, 180),
            DeviceTag = "=V27+F1-170TT1",
            Description = "温度变送器",
            SignalKind = D.AnalogSignalKind.TwoWire4To20mA,
            PlcTag = "=V27+C1-170PLC1",
            PlcPositivePin = "1",
            PlcNegativePin = "2",
            Address = "ID100",
            DataType = "REAL",
            StripTag = "=V27+C1-170XT1",
            TerminalNumbers = new[] { "1", "2" }
        });
        Check(realRes.Functions.Where(f => f.Symbol == "PLCCP").All(p => p.Properties.FUNC_PLCDATATYPE == "REAL"),
            "AnalogChannelConfig.DataType='REAL' must propagate to all PLCCPs");

        // 5. [MAJOR #11] Regression: wrapped 2-line DI button shifts PartNumber (20100) clear of line 2,
        //    3-channel DO plug header X11 avoids Q0.1 vertical wire X, and narrow single-sided DI/DO pages center cleanly!
        var narrowDiCfg = new D.PlcStationConfig
        {
            Plant = "CELL01", Location = "MCC1", FieldLocation = "ST01", StartPageNumber = 150,
            PlcTag = "=CELL01+MCC1-150PLC1", PlcPartNumber = "SIE.6ES7131-6BH01-0BA0",
            StripTag = "=CELL01+MCC1-150XT1", TerminalPartNumber = "PXC.3031212",
            PlacePowerPinsOnRight = true,
            PowerPins = new[]
            {
                new D.PlcPowerPinSpec { Plug = "X10", Pin = "17", Label = "L+", NetName = "24V0101", UpperSide = true, Group = 1, Kind = 5 },
                new D.PlcPowerPinSpec { Plug = "X10", Pin = "18", Label = "M", NetName = "0V0101", UpperSide = false, Group = 1, Kind = 6 }
            },
            Channels = new[]
            {
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalInput, Plug = "X10", Pin = "1", Address = "I0.0", Description = "一号自动化加工工位现场循环启动请求信号", FieldKind = D.PlcFieldDeviceKind.PushButtonNO, FieldDeviceTag = "=CELL01+ST01-150SB1", FieldPartNumber = "SE.XB2BA31C", TerminalNumber = "1", WireNumber = "15011", CommonNet = "24V0101" },
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalInput, Plug = "X10", Pin = "2", Address = "I0.1", Description = "一号自动化加工工位现场停机联锁正常信号", FieldKind = D.PlcFieldDeviceKind.PushButtonNC, FieldDeviceTag = "=CELL01+ST01-150SB2", FieldPartNumber = "SE.XB2BA42C", TerminalNumber = "2", WireNumber = "15012", CommonNet = "24V0101" },
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalInput, Plug = "X10", Pin = "3", Address = "I0.2", Description = "急停反馈", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly, WireNumber = "I0.2" },
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalInput, Plug = "X10", Pin = "4", Address = "I0.3", Description = "门锁反馈", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly, WireNumber = "I0.3" }
            }
        };
        var narrowDiProj = new Project();
        var narrowDiSlices = D.PlanPlcPagination(narrowDiCfg);
        D.BuildPlcPages(narrowDiProj, narrowDiCfg);
        var diPg = narrowDiProj.Pages[0];
        var diBtn1 = diPg.Placed.OfType<Function>().Single(f => f.Name == "=CELL01+ST01-150SB1");
        Check(diBtn1.Description != null && diBtn1.Description.Contains("\n"), "Long DI button description must wrap onto 2+ lines");
        var diDescPp = diBtn1.PropertyPlacements.Single(p => p.IsVisible && !p.Removed && p.DisplayedProperty.AsInt == 20011);
        var diPartPp = diBtn1.PropertyPlacements.Single(p => p.IsVisible && !p.Removed && p.DisplayedProperty.AsInt == 20100);
        Check(diDescPp.Location.Y - diPartPp.Location.Y >= 6.5,
            "Wrapped 2-line DI description must push PartNumber (20100) down >= 6.5 mm below FUNC_TEXT top, got " +
            (diDescPp.Location.Y - diPartPp.Location.Y).ToString("0.00", CultureInfo.InvariantCulture));
        var diFeedIp = diPg.Placed.OfType<InterruptionPoint>().Single(ip => ip.Direction == "Left" && ip.Name == "24V0101");
        Check(diFeedIp.Location.X >= 100.0 && diFeedIp.Location.X <= narrowDiSlices[0].BoxLeft - 20.0,
            "Narrow 4-channel DI feed IP must sit cleanly near BoxLeft instead of far-left AreaLeft+8, got X=" +
            diFeedIp.Location.X.ToString("0.0", CultureInfo.InvariantCulture));
        double diCenterX = ((diFeedIp.Location.X - 16.0) + narrowDiSlices[0].BoxRight) / 2.0;
        Check(Math.Abs(diCenterX - 210.0) <= 18.0,
            "Narrow 4-channel DI page combined horizontal center must stay within +/-18 mm of 210 mm, got " +
            diCenterX.ToString("0.0", CultureInfo.InvariantCulture));

        // 3-channel DO-only module (/151) with 1 upper L+ power pin and 1 lower M power pin
        var narrowDoCfg = new D.PlcStationConfig
        {
            Plant = "CELL01", Location = "MCC1", FieldLocation = "ST01", StartPageNumber = 151,
            PlcTag = "=CELL01+MCC1-151PLC1", PlcPartNumber = "SIE.6ES7132-6BH01-0BA0",
            PlacePowerPinsOnRight = true,
            PowerPins = new[]
            {
                new D.PlcPowerPinSpec { Plug = "X11", Pin = "17", Label = "L+", NetName = "24V0103", UpperSide = true, Group = 1, Kind = 5 },
                new D.PlcPowerPinSpec { Plug = "X11", Pin = "18", Label = "M", NetName = "0V0103", UpperSide = false, Group = 1, Kind = 6 }
            },
            Channels = new[]
            {
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalOutput, Plug = "X11", Pin = "1", Address = "Q0.0", Description = "运行灯", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly, WireNumber = "Q0.0" },
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalOutput, Plug = "X11", Pin = "2", Address = "Q0.1", Description = "报警灯", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly, WireNumber = "Q0.1" },
                new D.PlcChannelSpec { Role = D.PlcChannelRole.DigitalOutput, Plug = "X11", Pin = "3", Address = "Q0.2", Description = "电磁阀", FieldKind = D.PlcFieldDeviceKind.CrossPageOnly, WireNumber = "Q0.2" }
            }
        };
        var narrowDoProj = new Project();
        var narrowDoSlices = D.PlanPlcPagination(narrowDoCfg);
        VerifySliceGeometry(narrowDoSlices[0], narrowDoCfg);
        D.BuildPlcPages(narrowDoProj, narrowDoCfg);
        var doPg = narrowDoProj.Pages[0];
        var x11Hdr = doPg.ZoneLabels.Single(t => t.Value.StartsWith("X11"));
        double[] doLowerPinXs = narrowDoSlices[0].LowerChannelX.Concat(narrowDoSlices[0].LowerPowerPinX).ToArray();
        Check(doLowerPinXs.All(px => Math.Abs(px - x11Hdr.Location.X) >= 4.0),
            "3-channel plug header X11 (Q0.0-Q0.2) must maintain >= 4 mm clearance from EVERY lower vertical wire X, got X=" +
            x11Hdr.Location.X.ToString("0.0", CultureInfo.InvariantCulture));
        Check(x11Hdr.Location.Y > narrowDoSlices[0].BoxBottom && x11Hdr.Location.Y < narrowDoSlices[0].BoxTop,
            "X11 plug header must stay strictly inside PLCC box");
        Check(narrowDoSlices[0].BoxBottom >= 156.0,
            "DO-only single-sided PLC module with 1 upper L+ pin must shift upward to center vertically, got BoxBottom=" +
            narrowDoSlices[0].BoxBottom.ToString("0.0", CultureInfo.InvariantCulture));
        double doBoxMidX = (narrowDoSlices[0].BoxLeft + narrowDoSlices[0].BoxRight) / 2.0;
        Check(Math.Abs(doBoxMidX - 210.0) <= 15.0,
            "Narrow 3-channel DO box must center horizontally near 210 mm, got " +
            doBoxMidX.ToString("0.0", CultureInfo.InvariantCulture));
    }

    public static int Main(string[] args)
    {
        try
        {
            string mode = args != null && args.Length > 0 ? args[0] : "all";
            switch (mode)
            {
                case "pagination":
                    TestPagination12Di10Do();
                    break;
                case "brands":
                    TestBrandAgnosticTopologies();
                    break;
                case "analog-valid":
                    TestAllFiveAnalogSignalKinds();
                    break;
                case "analog-invalid":
                    TestAnalogValidationFailures();
                    break;
                case "inline-analog":
                    TestInlineAnalogAndMultiRailOrdering();
                    break;
                case "r05-layout":
                    TestR05RightPowerConnectorsAndZoneBoxes();
                    break;
                case "v270-plc":
                    TestV270PlcUniversalGenerality();
                    break;
                case "all":
                    TestPagination12Di10Do();
                    TestBrandAgnosticTopologies();
                    TestAllFiveAnalogSignalKinds();
                    TestAnalogValidationFailures();
                    TestInlineAnalogAndMultiRailOrdering();
                    TestR05RightPowerConnectorsAndZoneBoxes();
                    TestV270PlcUniversalGenerality();
                    break;
                default:
                    throw new ArgumentException("Unknown test mode: " + mode);
            }
            Console.WriteLine("PASS:" + mode);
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

public static class PlcAndAnalogSdkContract
{
    public static D.CircuitBlockResult Analog(Page page, D.AnalogChannelConfig config)
    {
        return D.AddAnalogChannelLoop(page, config);
    }

    public static IList<D.PlcPageSlice> Plan(D.PlcStationConfig config)
    {
        return D.PlanPlcPagination(config);
    }

    public static IList<D.CircuitBlockResult> Build(Project project, D.PlcStationConfig config)
    {
        config.PlacePowerPinsOnRight = true;
        config.UpperZoneCaption = "Field Inputs";
        config.LowerZoneCaption = "Indicators";
        return D.BuildPlcPages(project, config);
    }

    public static int EnumCoverage()
    {
        return (int)D.AnalogSignalKind.TwoWire4To20mA
            + (int)D.AnalogSignalKind.FourWire4To20mA
            + (int)D.AnalogSignalKind.Voltage0To10V
            + (int)D.AnalogSignalKind.RtdPt100ThreeWire
            + (int)D.AnalogSignalKind.AnalogOutput4To20mA
            + (int)D.PlcChannelRole.DigitalInput
            + (int)D.PlcChannelRole.DigitalOutput
            + (int)D.PlcChannelRole.AnalogInput
            + (int)D.PlcChannelRole.AnalogOutput
            + (int)D.PlcFieldDeviceKind.CrossPageOnly
            + (int)D.PlcFieldDeviceKind.PushButtonNO
            + (int)D.PlcFieldDeviceKind.PushButtonNC
            + (int)D.PlcFieldDeviceKind.Sensor3WirePnp
            + (int)D.PlcFieldDeviceKind.Sensor3WireNpn
            + (int)D.PlcFieldDeviceKind.RelayCoil
            + (int)D.PlcFieldDeviceKind.SolenoidValve
            + (int)D.PlcFieldDeviceKind.PilotLamp
            + (int)D.PlcFieldDeviceKind.AnalogTransmitter;
    }
}
"""


class PlcBuilderStructureTests(unittest.TestCase):
    def test_private_helpers_encapsulated_and_brand_agnostic(self):
        code = PLC_SOURCE.read_text(encoding="utf-8-sig")
        self.assertIn("private static class PlcBuilderCore", code)
        # No private static methods declared directly on EplanSchematicDsl outside PlcBuilderCore.
        before_core = code[:code.index("private static class PlcBuilderCore")]
        self.assertIsNone(re.search(r"^\s{8}private\s+static\s+\S+\s+\w+\s*\(", before_core, re.M))
        # Brand-agnostic: no Siemens/Mitsubishi hardcoded assumptions in production code.
        for forbidden in ("Siemens", "SIEMENS", "Mitsubishi", "MITSUBISHI", "S7-200", "FX5U"):
            self.assertNotIn(forbidden, code)
        # Strict C# 5: no string interpolation, nameof, or null-conditional operator.
        self.assertNotIn('$"', code)
        self.assertNotIn("nameof(", code)
        self.assertNotIn("?.", code)


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class PlcPaginationAndAnalogBehaviorTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.folder = Path(tmp.name)
        stubs = cls.folder / "RecordingStubs.cs"
        driver = cls.folder / "BehaviorDriver.cs"
        cls.exe = cls.folder / "PlcAnalogSmoke.exe"
        stubs.write_text(RECORDING_STUBS, encoding="utf-8")
        driver.write_text(BEHAVIOR_DRIVER, encoding="utf-8")
        compile_res = subprocess.run(
            [
                str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001",
                "/target:exe", f"/out:{cls.exe}",
                str(stubs), str(LAYOUT_SOURCE), str(PLC_SOURCE), str(driver),
            ],
            capture_output=True, text=True, errors="replace", timeout=60,
        )
        if compile_res.returncode != 0:
            raise AssertionError(compile_res.stdout + compile_res.stderr)

    def run_mode(self, mode):
        res = subprocess.run(
            [str(self.exe), mode], capture_output=True, text=True, errors="replace", cwd=self.folder, timeout=30,
        )
        self.assertEqual(res.returncode, 0, res.stdout + res.stderr)
        self.assertIn("PASS:" + mode, res.stdout)

    def test_12_di_10_do_pagination_grid_and_elastic_box(self):
        self.run_mode("pagination")

    def test_euro_sink_and_blade_brand_agnostic_planning(self):
        self.run_mode("brands")

    def test_all_five_analog_signal_kinds_topologies(self):
        self.run_mode("analog-valid")

    def test_analog_parameter_validation_fail_fast(self):
        self.run_mode("analog-invalid")

    def test_inline_analog_and_non_crossing_multi_power_rails(self):
        self.run_mode("inline-analog")

    def test_r05_right_power_connectors_and_zone_boxes(self):
        self.run_mode("r05-layout")

    def test_v270_plc_universal_generality(self):
        self.run_mode("v270-plc")


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and .NET Framework C# 5 compiler")
class DualSdkCompilationTests(unittest.TestCase):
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
                        [
                            POWERSHELL, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                            "-File", str(KIT / "build.ps1"),
                            "-PlatformBin", str(platform_bin),
                            "-OutputDir", str(out_dir),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=120,
                    )
                    log = build.stdout + build.stderr
                    self.assertEqual(build.returncode, 0, f"{version}: {log}")
                    self.assertNotRegex(log, r"\bCS\d{4,}\s*:", f"{version}: {log}")

                    contract = out_dir / "PlcAnalogContract.cs"
                    contract.write_text(SDK_CONTRACT, encoding="utf-8")
                    refs = [
                        out_dir / "EplanApiRuntime.dll",
                        platform_bin / "Eplan.EplApi.Baseu.dll",
                        platform_bin / "Eplan.EplApi.DataModelu.dll",
                    ]
                    check = subprocess.run(
                        [
                            str(CSC), "/nologo", "/target:library", "/langversion:5", "/warnaserror+",
                            "/codepage:65001", f"/out:{out_dir / 'PlcAnalogContract.dll'}",
                            *(f"/reference:{ref}" for ref in refs),
                            str(contract),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=60,
                    )
                    self.assertEqual(check.returncode, 0, f"{version}: {check.stdout}{check.stderr}")


if __name__ == "__main__":
    unittest.main()
