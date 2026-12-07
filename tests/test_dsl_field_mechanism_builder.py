"""Offline C# 5 behavioral and EPLAN 2025/2027 SDK compilation tests for FieldMechanismBuilder."""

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
FIELD_CS = KIT / "EplanSchematicDsl.FieldMechanismBuilder.cs"
LAYOUT_CS = KIT / "EplanSchematicDsl.Layout.cs"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")


EPLAN_RECORDING_STUBS = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using G = Eplan.EplApi.DataModel.Graphics;

namespace Eplan.EplApi.Base
{
    public struct PointD
    {
        public double X;
        public double Y;
        public PointD(double x, double y) { X = x; Y = y; }
    }

    public static class Enums
    {
        public enum PinPotentialType { Undefined, PE, N, SH }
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

    public static class TextBase
    {
        public enum JustificationType { TopLeft, TopCenter, TopRight, BottomLeft, BottomRight, BottomCenter, MiddleLeft, MiddleRight }
    }

    public class PropertyPlacement
    {
        public AnyPropertyId DisplayedProperty;
        public PointD Location;
        public double Height;
        public TextBase.JustificationType Justification;
        public bool IsVisible = true;
        public void Remove() { IsVisible = false; }
    }

    public class Rectangle
    {
        public Pen Pen;
        public PointD BottomLeft, TopRight;
        public void Create(Page page) { page.NoteRects.Add(this); }
        public void SetArea(PointD bl, PointD tr) { BottomLeft = bl; TopRight = tr; }
    }

    public class Text
    {
        public Pen Pen;
        public string Content;
        public PointD Location;
        public double Height;
        public double Rotation;
        public TextBase.JustificationType Justification;
    }
}

namespace Eplan.EplApi.DataModel.MasterData
{
    public class FunctionDefinition { public string Name; }
    public class SymbolVariant { public string SymbolName; public int VariantNr; }
}

namespace Eplan.EplApi.DataModel
{
    public static class DocumentTypeManager
    {
        public enum DocumentType { Circuit, PanelLayout }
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
        }
    }

    public class PinBase
    {
        public enum Directions { Up, Down, Left, Right }
        public PointD Location;
        public Directions Direction;
        public Enums.PinPotentialType PinPotential { get; set; }
        public PinBase(double x, double y, Directions d)
        {
            Location = new PointD(x, y);
            Direction = d;
            PinPotential = Enums.PinPotentialType.Undefined;
        }
    }

    public class FunctionPropertyBag
    {
        public readonly Dictionary<int, string> FUNC_CONNECTIONDESIGNATION = new Dictionary<int, string>();
        public readonly Dictionary<int, string> FUNC_ARTICLE_PARTNR = new Dictionary<int, string>();
        public readonly Dictionary<int, string> FUNC_ARTICLE_VARIANT = new Dictionary<int, string>();
        public readonly Dictionary<int, int> FUNC_ARTICLE_COUNT = new Dictionary<int, int>();
        public string FUNC_TEXT;
    }

    public class SymbolReference
    {
        private static int nextId;
        public readonly int ObjectIdentifier = ++nextId;
        public Page Page;
        public string Name;
        public string VisibleName;
        public string Library;
        public string Symbol;
        public int Variant;
        public string Description;
        public string Color;
        public PointD Location;
        public SymbolVariant SymbolVariant = new SymbolVariant();
        public bool UseLocalPropertyPlacements;
        public readonly List<G.PropertyPlacement> PropertyPlacements = new List<G.PropertyPlacement>();
        public void SwitchLocalPropertyPlacements(bool local) { UseLocalPropertyPlacements = local; }
    }

    public class Function : SymbolReference
    {
        public PinBase[] Pins = new PinBase[0];
        public bool IsMainFunction;
        public bool IsValid = true;
        public string PartNumber;
        public readonly List<string> Articles = new List<string>();
        public readonly FunctionPropertyBag Properties = new FunctionPropertyBag();
        public void AddArticleReference(string part, string variant, int count)
        {
            PartNumber = part;
            Articles.Add(part);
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
        public readonly List<G.Text> Labels = new List<G.Text>();
        public readonly List<G.Rectangle> NoteRects = new List<G.Rectangle>();
        public readonly List<Tuple<PointD, PointD>> DashedLines = new List<Tuple<PointD, PointD>>();
        public readonly List<Tuple<PointD, PointD>> DashedRects = new List<Tuple<PointD, PointD>>();
    }

    public class Project
    {
        public readonly List<Page> Pages = new List<Page>();
        public readonly List<Tuple<string, string, PointD, string>> RegisteredCrossings =
            new List<Tuple<string, string, PointD, string>>();
        public readonly List<Tuple<string, string, int, string, string, string>> FinalizedStrips =
            new List<Tuple<string, string, int, string, string, string>>();
        public readonly List<Tuple<string, string, PointD, PointD, string>> FieldBoxes =
            new List<Tuple<string, string, PointD, PointD, string>>();
    }
}

namespace Eplan.EplApi.DataModel.EObjects
{
    public class Terminal : Function { public string KindName; }
    public class TerminalStrip : Function { }
    public class BoxedDevice : Function { public PointD BottomLeft, TopRight; }
    public class LocationBox : SymbolReference { public PointD BottomLeft, TopRight; }
    public class Cable : Function
    {
        public PointD Start, End;
        public string CableType;
        public int WireCount;
        public string Length;
    }
    public class InterruptionPoint : SymbolReference { public bool IsStarSource; }
    public class ConnectionDefinitionPoint : Function { }
}

namespace EplanEngineering.Runtime
{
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

        public static void DashedRectC(Page page, PointD bl, PointD tr, int color, double lw,
            double dashMm = 2.5, double gapMm = 1.5)
        {
            page.DashedRects.Add(Tuple.Create(bl, tr));
        }

        public static void DashedLineC(Page page, PointD a, PointD b, int color, double lw,
            double dashMm = 2.5, double gapMm = 1.5)
        {
            page.DashedLines.Add(Tuple.Create(a, b));
        }
    }

    public static partial class EplanSchematicDsl
    {
        public enum TeeStem { Down, Right, Up, Left }
        public enum TerminalKind { FeedThrough, ProtectiveEarth, Neutral }
        public enum SensorOutput { Pnp, Npn }
        public enum FieldOutputSide { HighSide, LowSide }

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

        public abstract class FieldLoopConfig
        {
            public PointD Origin;
            public string DeviceTag, Description, PartNumber, StripTag;
            public string[] DevicePins, TerminalNumbers;
            public FieldCableConfig Cable;
        }

        public sealed class ValveRelayConfig
        {
            public string Tag, PartNumber, CoilCommonNet, ValveFeedNet;
            public string[] CoilPins, ContactPins;
            public bool NormallyClosed;
        }

        public sealed class ValveDoLoopConfig : FieldLoopConfig
        {
            public FieldOutputSide OutputSide;
            public string DoNet, CommonNet;
            public ValveRelayConfig Relay;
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
            PinBase[] createdPins;
            if (symbol == "DCP")
            {
                var dir = variant == 0 ? PinBase.Directions.Up : PinBase.Directions.Down;
                createdPins = new[] { new PinBase(0, 0, dir) };
            }
            else if (symbol == "SSLR" || symbol == "SOLR")
            {
                createdPins = new[]
                {
                    new PinBase(-4, 4, PinBase.Directions.Up),
                    new PinBase(0, -4, PinBase.Directions.Down),
                    new PinBase(4, 4, PinBase.Directions.Up)
                };
            }
            else
            {
                createdPins = new[]
                {
                    new PinBase(0, 4, PinBase.Directions.Up),
                    new PinBase(0, -4, PinBase.Directions.Down)
                };
            }
            var f = new Function
            {
                Page = page,
                Name = fullTag,
                Library = library,
                Symbol = symbol,
                Variant = variant,
                Location = origin,
                Description = description,
                IsMainFunction = main,
                Pins = createdPins,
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
                Page = page,
                Name = fullTag,
                Library = "SPECIAL",
                Symbol = "DC",
                Location = bottomLeft,
                BottomLeft = bottomLeft,
                TopRight = topRight,
                Description = description,
                IsMainFunction = true,
                SymbolVariant = new SymbolVariant { SymbolName = "DC" }
            };
            if (!String.IsNullOrWhiteSpace(partNumber))
                box.AddArticleReference(partNumber, articleVariant, 1);
            page.AllPlacements.Add(box);
            return box;
        }

        public static void ArrangeLeftLabels(Function function, double left = -4, double top = 4, double spacing = 2.8, double height = 1.6) { }
        internal static void MarkPending(Function function, string description, PointD offset, double height = 1.6) { }

        public static Function AddBreaker(Page page, string fullTag, PointD origin, int poles,
            string partNumber = null, string description = null, string[] pins = null, int variant = 0,
            string articleVariant = "1", bool pendingArticle = false)
        {
            double pitch = poles == 2 ? 16 : 8;
            var pinList = new List<PinBase>();
            for (int i = 0; i < poles; i++)
            {
                pinList.Add(new PinBase(i * pitch, 4, PinBase.Directions.Up));
                pinList.Add(new PinBase(i * pitch, -4, PinBase.Directions.Down));
            }
            var f = new Function
            {
                Page = page,
                Name = fullTag,
                Library = "IEC_symbol",
                Symbol = "FA" + poles,
                Variant = variant,
                Location = origin,
                Description = description,
                IsMainFunction = true,
                Pins = pinList.ToArray(),
                SymbolVariant = new SymbolVariant { SymbolName = "FA" + poles, VariantNr = variant }
            };
            if (!String.IsNullOrWhiteSpace(partNumber))
                f.AddArticleReference(partNumber, articleVariant, 1);
            page.AllPlacements.Add(f);
            return f;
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

        public static Function AddContactNC(Page page, string fullTag, PointD origin,
            string description = null, string[] pins = null, int variant = 0)
        {
            return PlaceDevice(page, fullTag, "IEC_symbol", "O", variant, origin, description, null,
                pins ?? new[] { "21", "22" }, false);
        }

        public static Function AddSensor3Wire(Page page, string fullTag, PointD origin,
            SensorOutput output = SensorOutput.Pnp, bool magnetic = false, bool normallyClosed = false,
            string description = null, string partNumber = null, string[] pins = null, int variant = 6,
            string articleVariant = "1")
        {
            string polarity = output == SensorOutput.Pnp ? "PNP" : "NPN";
            string text = String.IsNullOrWhiteSpace(description) ? polarity : description + " (" + polarity + ")";
            return PlaceDevice(page, fullTag, "IEC_symbol", normallyClosed ? "SOLR" : "SSLR", variant,
                origin, text, partNumber, pins ?? new[] { "1", "4", "3" }, true, articleVariant);
        }

        public static Terminal AddTerminal(Page page, string stripTag, string designation, PointD origin,
            TerminalKind kind = TerminalKind.FeedThrough, bool isMainTerminal = true, string description = null,
            FunctionDefinition functionDefinition = null, string symbol = null, int variant = 0)
        {
            var pUp = new PinBase(0, 2, PinBase.Directions.Up);
            var pDn = new PinBase(0, -2, PinBase.Directions.Down);
            if (kind == TerminalKind.ProtectiveEarth)
            {
                pUp.PinPotential = Enums.PinPotentialType.PE;
                pDn.PinPotential = Enums.PinPotentialType.PE;
            }
            var t = new Terminal
            {
                Page = page,
                Library = "IEC_symbol",
                Name = stripTag + ":" + designation,
                Symbol = kind == TerminalKind.ProtectiveEarth ? "X2_PE" : "X2_NB",
                Location = origin,
                Description = description,
                KindName = kind.ToString(),
                IsMainFunction = isMainTerminal,
                Pins = new[] { pUp, pDn },
                SymbolVariant = new SymbolVariant { SymbolName = kind == TerminalKind.ProtectiveEarth ? "X2_PE" : "X2_NB" }
            };
            page.AllPlacements.Add(t);
            return t;
        }

        public static ConnectionDefinitionPoint AddWireNumber(Page page, string designation, PointD origin,
            string color = null, bool visible = true, int variant = 0)
        {
            var cdp = new ConnectionDefinitionPoint
            {
                Page = page,
                Name = designation,
                Symbol = "CDPNG",
                Location = origin,
                Color = color ?? StandardWireColor(designation)
            };
            page.AllPlacements.Add(cdp);
            return cdp;
        }

        internal static string StandardWireColor(string designation)
        {
            if (Regex.IsMatch(designation, @"^(?:[A-Z][0-9]{2})?\d*PE$", RegexOptions.IgnoreCase)) return "GNYE";
            if (Regex.IsMatch(designation, @"^(?:[A-Z][0-9]{2})?N[0-9]*$", RegexOptions.IgnoreCase)) return "LBU";
            if (Regex.IsMatch(designation, @"^(?:[A-Z][0-9]{2})?(?:24|0)V[0-9]*$", RegexOptions.IgnoreCase)) return "BU";
            if (Regex.IsMatch(designation, @"^(?:[A-Z][0-9]{2})?[0-9]*L[1-3]$", RegexOptions.IgnoreCase)) return "BK";
            return null;
        }

        public static SymbolReference AddCorner(Page page, PointD origin, bool opensRight, bool opensUp)
        {
            var sr = new SymbolReference
            {
                Page = page,
                Library = "SPECIAL",
                Symbol = "CO",
                Variant = opensRight ? (opensUp ? 1 : 0) : (opensUp ? 2 : 3),
                Location = origin
            };
            page.AllPlacements.Add(sr);
            return sr;
        }

        public static InterruptionPoint AddInterruptionUp(Page page, string name, PointD origin, bool isStarSource = false)
        {
            var ip = new InterruptionPoint { Page = page, Name = name, Symbol = "BPIN", Variant = 1, Location = origin, IsStarSource = isStarSource };
            page.AllPlacements.Add(ip);
            return ip;
        }

        public static InterruptionPoint AddInterruptionDown(Page page, string name, PointD origin, bool isStarSource = false)
        {
            var ip = new InterruptionPoint { Page = page, Name = name, Symbol = "BPIN", Variant = 3, Location = origin, IsStarSource = isStarSource };
            page.AllPlacements.Add(ip);
            return ip;
        }

        public static Cable AddCableDefinition(Page page, string fullTag, PointD start, PointD end, bool main,
            string type = null, string length = null, int wireCount = 0, string description = null,
            string partNumber = null, string articleVariant = "1")
        {
            var c = new Cable
            {
                Page = page,
                Name = fullTag,
                Library = "SPECIAL",
                Symbol = "CABDL",
                Location = start,
                Start = start,
                End = end,
                IsMainFunction = main,
                CableType = type,
                Length = length,
                WireCount = wireCount,
                Description = description
            };
            if (main && !String.IsNullOrWhiteSpace(partNumber))
                c.AddArticleReference(partNumber, articleVariant, 1);
            page.AllPlacements.Add(c);
            return c;
        }

        public static G.Text AddZoneLabel(Page page, string text, PointD anchor, double height = 1.6)
        {
            var lbl = new G.Text { Content = text, Location = anchor, Height = height };
            page.Labels.Add(lbl);
            return lbl;
        }

        public static TerminalStrip FinalizeTerminalStrip(Page page, string stripTag, IEnumerable<Terminal> terminals,
            string feedPart, string neutralPart, string earthPart, string stripDescription)
        {
            var list = terminals.ToArray();
            var strip = new TerminalStrip
            {
                Page = page,
                Library = "SPECIAL",
                Symbol = "TDEF",
                Name = stripTag,
                Description = stripDescription,
                Location = new PointD(list.Min(t => t.Location.X) - 3.0, list[0].Location.Y)
            };
            page.AllPlacements.Add(strip);
            page.Project.FinalizedStrips.Add(Tuple.Create(page.Counter, stripTag, list.Length, feedPart ?? "", neutralPart ?? "", earthPart ?? ""));
            return strip;
        }

        public static LocationBox AddFieldLocationBox(Page page, string plant, string location,
            PointD bottomLeft, PointD topRight, string caption)
        {
            var box = new LocationBox
            {
                Page = page,
                Library = "SPECIAL",
                Symbol = "SC",
                Name = "=" + plant.Trim().TrimStart('=') + "+" + location.Trim().TrimStart('+'),
                VisibleName = "+" + location.Trim().TrimStart('+'),
                Location = new PointD(bottomLeft.X, topRight.Y),
                BottomLeft = bottomLeft,
                TopRight = topRight,
                Description = caption
            };
            page.AllPlacements.Add(box);
            page.Project.FieldBoxes.Add(Tuple.Create(page.Counter, box.Name, bottomLeft, topRight, caption ?? ""));
            return box;
        }

        private static class NetworkFinishCore
        {
            public static void RegisterPendingCrossing(Page page, Cable cable, PointD location,
                string coreId, EplanApiToolkit.CableCoreMap coreMap)
            {
                page.Project.RegisteredCrossings.Add(Tuple.Create(page.Counter, cable.Name, location, coreId ?? ""));
                if (coreMap != null && !String.IsNullOrWhiteSpace(coreId))
                {
                    var synthetic = new ConnectionDefinitionPoint { Name = cable.Name, Location = location };
                    coreMap.Add(synthetic, coreId);
                }
            }
        }
    }
}
"""


TEST_DRIVER = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using EplanEngineering.Runtime;
using D = EplanEngineering.Runtime.EplanSchematicDsl;

public static class Program
{
    private static D.DoubleCoilCylinderConfig MakeDoubleCylinder(string station, string valveTag, string cableTag,
        string tBase, bool withSensors, D.FieldOutputSide side, string part)
    {
        var cfg = new D.DoubleCoilCylinderConfig
        {
            StationName = station,
            ValveTag = valveTag,
            ValvePartNumber = part,
            ValveDescription = station + " 五通双控阀",
            ExtendDoNet = station + "_EXT_DO",
            RetractDoNet = station + "_RET_DO",
            CommonNet = side == D.FieldOutputSide.HighSide ? "0V0101" : "24V0101",
            OutputSide = side,
            ExtendTerminals = new[] { tBase + "1", tBase + "2" },
            RetractTerminals = new[] { tBase + "3", tBase + "4" },
            CableTag = cableTag,
            CableType = "4 x 0.5 mm²",
            CableLength = "5 m",
            CablePartNumber = "CABLE.4X05",
            ValveCores = new[] { "1", "2", "3", "4" },
            PinEvidence = "Valve datasheet A1/A2, B1/B2"
        };
        if (withSensors)
        {
            cfg.ExtendSensorTag = valveTag.Replace("YV", "BG") + "A";
            cfg.ExtendSensorPart = "SNS.MAG-PNP";
            cfg.ExtendSensorDiNet = station + "_EXT_DI";
            cfg.ExtendSensorTerminals = new[] { tBase + "5", tBase + "6", tBase + "7" };
            cfg.RetractSensorTag = valveTag.Replace("YV", "BG") + "B";
            cfg.RetractSensorPart = "SNS.MAG-PNP";
            cfg.RetractSensorDiNet = station + "_RET_DI";
            cfg.RetractSensorTerminals = new[] { tBase + "8", tBase + "9", tBase + "10" };
            cfg.SensorOutput = D.SensorOutput.Pnp;
            cfg.SensorPositiveNet = "24V0102";
            cfg.SensorZeroNet = "0V0102";
            cfg.SensorCableTag = cableTag + "S";
            cfg.SensorCableType = "6 x 0.34 mm²";
            cfg.SensorCableLength = "5 m";
            cfg.SensorCablePart = "CABLE.6X034";
        }
        return cfg;
    }

    private static D.SingleCoilValveMechanismConfig MakeSingleValve(string station, string valveTag, string cableTag,
        string tBase, bool withRelay, int feedbackCount)
    {
        var valve = new D.ValveDoLoopConfig
        {
            DeviceTag = valveTag,
            Description = station + " 单控阀",
            PartNumber = "VLV.SINGLE-24V",
            DevicePins = new[] { "1", "2" },
            TerminalNumbers = new[] { tBase + "1", tBase + "2" },
            OutputSide = D.FieldOutputSide.HighSide,
            DoNet = station + "_VLV_DO",
            CommonNet = "0V0101",
            Cable = new D.FieldCableConfig
            {
                Tag = cableTag,
                Type = "2 x 0.5 mm²",
                WireCount = 2,
                CoreIds = new[] { "1", "2" },
                LengthMeters = 4.0,
                PartNumber = "CABLE.2X05"
            }
        };
        if (withRelay)
        {
            valve.Relay = new D.ValveRelayConfig
            {
                Tag = "=LINE01+c01-" + station + "KA1",
                PartNumber = "RLY.24VDC",
                CoilCommonNet = "0V0101",
                ValveFeedNet = "24V0103",
                CoilPins = new[] { "A1", "A2" },
                ContactPins = new[] { "13", "14" }
            };
        }
        var sensors = new List<D.SensorFeedbackEntry>();
        for (int i = 0; i < feedbackCount; i++)
        {
            sensors.Add(new D.SensorFeedbackEntry
            {
                DeviceTag = valveTag.Replace("YV", "BG") + (i + 1).ToString(CultureInfo.InvariantCulture),
                Description = station + " 限位" + (i + 1).ToString(CultureInfo.InvariantCulture),
                PartNumber = "SNS.MAG-PNP",
                Output = D.SensorOutput.Pnp,
                TerminalNumbers = new[]
                {
                    tBase + (3 + i * 3).ToString(CultureInfo.InvariantCulture),
                    tBase + (4 + i * 3).ToString(CultureInfo.InvariantCulture),
                    tBase + (5 + i * 3).ToString(CultureInfo.InvariantCulture)
                },
                PositiveNet = "24V0102",
                DiNet = station + "_FB" + (i + 1).ToString(CultureInfo.InvariantCulture),
                ZeroNet = "0V0102",
                CableTag = cableTag + "FB",
                CableType = (feedbackCount * 3).ToString(CultureInfo.InvariantCulture) + " x 0.34 mm²",
                CableLength = "4 m",
                CablePartNumber = "CABLE.SNS"
            });
        }
        return new D.SingleCoilValveMechanismConfig
        {
            StationName = station,
            Valve = valve,
            FeedbackSensors = sensors.ToArray(),
            PinEvidence = "Single valve + feedback"
        };
    }

    private static D.SensorClusterConfig MakeSensorCluster(string name, int count, string cableTag)
    {
        var items = new D.SensorClusterItem[count];
        for (int i = 0; i < count; i++)
        {
            int n = i + 1;
            items[i] = new D.SensorClusterItem
            {
                DeviceTag = "=LINE01+f01-240B" + n.ToString(CultureInfo.InvariantCulture),
                Description = "物料检测 #" + n.ToString(CultureInfo.InvariantCulture),
                PartNumber = i % 2 == 0 ? "SNS.IND-PNP" : "SNS.IND-NPN",
                Output = i % 2 == 0 ? D.SensorOutput.Pnp : D.SensorOutput.Npn,
                NormallyClosed = (i == 2),
                TerminalNumbers = new[]
                {
                    (i * 3 + 1).ToString(CultureInfo.InvariantCulture),
                    (i * 3 + 2).ToString(CultureInfo.InvariantCulture),
                    (i * 3 + 3).ToString(CultureInfo.InvariantCulture)
                },
                DiNet = "MAT_DI_" + n.ToString(CultureInfo.InvariantCulture),
                PinEvidence = "1=+24V, 4=OUT, 3=0V"
            };
        }
        return new D.SensorClusterConfig
        {
            ClusterName = name,
            PositiveNet = "24V0201",
            ZeroNet = "0V0201",
            CableTag = cableTag,
            CableType = (count * 3).ToString(CultureInfo.InvariantCulture) + " x 0.34 mm²",
            CableLength = "6 m",
            CablePartNumber = "CABLE.CLUSTER",
            Sensors = items
        };
    }

    private static D.HeaterZoneConfig MakeHeaterZone(string zone, int poles, string[] acNets,
        string tempKind, string tagBase)
    {
        bool threePhase = acNets.Length == 3;
        var cfg = new D.HeaterZoneConfig
        {
            ZoneName = zone,
            BreakerTag = "=LINE01+c01-" + tagBase + "QF1",
            BreakerPart = "MCB." + poles.ToString(CultureInfo.InvariantCulture) + "P",
            BreakerPoles = poles,
            AcFeedNets = acNets,
            EarthNet = "PE",
            SsrTag = "=LINE01+c01-" + tagBase + "K1",
            SsrPart = "SSR.40A",
            SsrDescription = zone + " 固态继电器",
            SsrLoadPins = new[] { "1", "2" },
            SsrControlPins = new[] { "3+", "4-" },
            ControlDoNet = zone + "_PWM_DO",
            ControlReturnNet = "0V0104",
            HeaterTag = "=LINE01+f01-" + tagBase + "EH1",
            HeaterPart = "HTR.2KW",
            HeaterDescription = zone + " 加热管",
            HeaterPins = threePhase ? new[] { "U", "V", "W", "PE" } : new[] { "1", "2", "PE" },
            Terminals = threePhase ? new[] { "1", "2", "3", "PE1" } : new[] { "1", "2", "PE1" },
            CableTag = "=LINE01+c01-" + tagBase + "W1",
            CableType = threePhase ? "4G2.5" : "3G2.5",
            CableLength = "5 m",
            CablePartNumber = "CABLE.HTR",
            CableCores = threePhase ? new[] { "1", "2", "3", "GNYE" } : new[] { "BN", "BU", "GNYE" },
            PinEvidence = "SSR 1/2 load, 3+/4- ctrl; PE direct"
        };
        if (!String.IsNullOrWhiteSpace(tempKind))
        {
            bool pt100 = tempKind == "PT100";
            cfg.TempSensorTag = "=LINE01+f01-" + tagBase + "BT1";
            cfg.TempSensorPart = pt100 ? "SNS.PT100" : "SNS.TC-K";
            cfg.TempSensorDescription = zone + (pt100 ? " PT100" : " K型热电偶");
            cfg.TempSensorKind = tempKind;
            cfg.TempSensorPins = pt100 ? new[] { "A", "B", "b" } : new[] { "+", "-" };
            cfg.TempTerminals = pt100 ? new[] { "11", "12", "13" } : new[] { "11", "12" };
            cfg.TempSignalNets = pt100
                ? new[] { zone + "_RTD_A", zone + "_RTD_B", zone + "_RTD_COMP" }
                : new[] { zone + "_TC_P", zone + "_TC_N" };
            cfg.TempCableTag = "=LINE01+c01-" + tagBase + "W2";
            cfg.TempCableType = pt100 ? "LIYCY 3x0.5" : "KX-2x0.5";
            cfg.TempCableLength = "5 m";
            cfg.TempCablePart = "CABLE.TEMP";
            cfg.TempShieldTerminal = "SH1";
        }
        return cfg;
    }

    private static string ExpectException(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception ex)
        {
            return ex.GetType().Name + ": " + ex.Message;
        }
    }

    public static int Main(string[] args)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
        string mode = args.Length > 0 ? args[0] : "";

        if (mode == "pagination")
        {
            var batch = new D.FieldMechanismBatchConfig
            {
                Plant = "LINE01",
                Location = "c01",
                FieldLocation = "f01",
                StartPageNumber = 200,
                PageStep = 5,
                MaxColumnsPerPage = 4,
                StripTagPrefix = "=LINE01+c01-",
                Entries = new[]
                {
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.DoubleCoilCylinder, Label = "夹紧气缸", DoubleCoilCylinder = MakeDoubleCylinder("ST01", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", true, D.FieldOutputSide.HighSide, "VLV.53") },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.DoubleCoilCylinder, Label = "推料气缸", DoubleCoilCylinder = MakeDoubleCylinder("ST02", "=LINE01+f01-205YV1", "=LINE01+c01-205W1", "1", false, D.FieldOutputSide.HighSide, "VLV.52") },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "吹气阀", SingleCoilValve = MakeSingleValve("ST03", "=LINE01+f01-205YV2", "=LINE01+c01-205W2", "2", false, 1) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SensorCluster, Label = "入料检测簇", SensorCluster = MakeSensorCluster("入料检测簇", 6, "=LINE01+c01-210W1") },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.HeaterZone, Label = "温区1", HeaterZone = MakeHeaterZone("Z1", 1, new[] { "1L1", "N" }, "PT100", "220") },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "冷却阀", SingleCoilValve = MakeSingleValve("ST04", "=LINE01+f01-220YV1", "=LINE01+c01-220W3", "3", false, 0) }
                }
            };
            var plans = D.PlanFieldMechanismPagination(batch);

            // Narrow frame test (width 200 mm -> drops effective capacity below 4 without overflowing)
            var narrowBatch = new D.FieldMechanismBatchConfig
            {
                Plant = "LINE01",
                Location = "c01",
                BottomLeft = new PointD(40, 56),
                TopRight = new PointD(240, 268),
                StartPageNumber = 200,
                PageStep = 1,
                MaxColumnsPerPage = 4,
                Entries = new[]
                {
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = MakeSingleValve("N1", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, 0) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = MakeSingleValve("N2", "=LINE01+f01-200YV2", "=LINE01+c01-200W2", "2", false, 0) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = MakeSingleValve("N3", "=LINE01+f01-200YV3", "=LINE01+c01-200W3", "3", false, 0) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = MakeSingleValve("N4", "=LINE01+f01-200YV4", "=LINE01+c01-200W4", "4", false, 0) }
                }
            };
            var narrowPlans = D.PlanFieldMechanismPagination(narrowBatch);

            Console.WriteLine(json.Serialize(new
            {
                pageNumbers = plans.Select(p => p.PageNumber).ToArray(),
                totalColumns = plans.Select(p => p.TotalColumns).ToArray(),
                entryIndices = plans.Select(p => p.EntryIndices).ToArray(),
                columnSlots = plans.Select(p => p.ColumnSlots).ToArray(),
                titles = plans.Select(p => p.Title).ToArray(),
                narrowPageCount = narrowPlans.Length,
                narrowMaxCols = narrowPlans.Max(p => p.TotalColumns)
            }));
            return 0;
        }

        if (mode == "double-coil")
        {
            var project = new Project();
            var coreMap = new EplanApiToolkit.CableCoreMap();
            var batch = new D.FieldMechanismBatchConfig
            {
                Plant = "LINE01",
                Location = "c01",
                FieldLocation = "f01",
                Frame = "STANDARD_IEC_A4_LANDSCAPE",
                StartPageNumber = 200,
                PageStep = 5,
                StripTagPrefix = "=LINE01+c01-",
                FeedTerminalPart = "PXC.3031212",
                NeutralTerminalPart = "PXC.3031225",
                EarthTerminalPart = "PXC.3031238",
                CoreMap = coreMap,
                Entries = new[]
                {
                    new D.FieldMechanismEntry
                    {
                        Kind = D.FieldMechanismKind.DoubleCoilCylinder,
                        Label = "上料夹爪气缸",
                        DoubleCoilCylinder = MakeDoubleCylinder("ST01", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", true, D.FieldOutputSide.HighSide, "SMC.SY5320")
                    },
                    new D.FieldMechanismEntry
                    {
                        Kind = D.FieldMechanismKind.DoubleCoilCylinder,
                        Label = "下料推杆气缸",
                        DoubleCoilCylinder = MakeDoubleCylinder("ST02", "=LINE01+f01-205YV1", "=LINE01+c01-205W1", "2", false, D.FieldOutputSide.LowSide, "SMC.SY5220")
                    }
                }
            };
            var res = D.BuildFieldMechanismPages(project, batch);
            var p0 = res.Pages[0];
            var p1 = res.Pages[1];
            var yv1Funcs = p0.AllPlacements.OfType<Function>().Where(f => f.Name == "=LINE01+f01-200YV1").ToArray();
            var p0Terms = p0.AllPlacements.OfType<Terminal>().ToArray();
            var p0Sensors = p0.AllPlacements.OfType<Function>().Where(f => f.Symbol == "SSLR" || f.Symbol == "SOLR").ToArray();
            var p0Cables = p0.AllPlacements.OfType<Cable>().ToArray();
            var p0Corners = p0.AllPlacements.Where(s => s.Symbol == "CO").ToArray();

            // Check every placement lies inside [BottomLeft, TopRight]
            bool allInBounds = project.Pages.All(pg => pg.AllPlacements.All(s =>
                s.Location.X >= batch.BottomLeft.X && s.Location.X <= batch.TopRight.X &&
                s.Location.Y >= batch.BottomLeft.Y && s.Location.Y <= batch.TopRight.Y));

            Console.WriteLine(json.Serialize(new
            {
                pageCount = res.Pages.Length,
                pageCounters = res.Pages.Select(p => p.Counter).ToArray(),
                yv1Count = yv1Funcs.Length,
                yv1MainCount = yv1Funcs.Count(f => f.IsMainFunction),
                yv1AuxCount = yv1Funcs.Count(f => !f.IsMainFunction),
                yv1ArticleCount = yv1Funcs.Sum(f => f.Articles.Count),
                yv1ExtendPins = new[] { yv1Funcs[0].Properties.FUNC_CONNECTIONDESIGNATION[1], yv1Funcs[0].Properties.FUNC_CONNECTIONDESIGNATION[2] },
                yv1RetractPins = new[] { yv1Funcs[1].Properties.FUNC_CONNECTIONDESIGNATION[1], yv1Funcs[1].Properties.FUNC_CONNECTIONDESIGNATION[2] },
                p0TerminalCount = p0Terms.Length,
                p0TerminalDistinctYs = p0Terms.Select(t => t.Location.Y).Distinct().Count(),
                p0SensorCount = p0Sensors.Length,
                p0CableCount = p0Cables.Length,
                p0CableWireCounts = p0Cables.Select(c => c.WireCount).ToArray(),
                p0CornerCount = p0Corners.Length,
                registeredCrossingCount = project.RegisteredCrossings.Count,
                coreMapCount = coreMap.Recorded.Count,
                stripCount = res.TerminalStrips.Length,
                stripNames = res.TerminalStrips.Select(s => s.Name).ToArray(),
                fieldBoxCount = project.FieldBoxes.Count,
                fieldBoxTags = project.FieldBoxes.Select(b => b.Item2).ToArray(),
                crossPageNets = res.CrossPageNetNames,
                allInBounds = allInBounds,
                lowSideDoX = res.Blocks[1].Ports["valve.extend.do"].X,
                lowSideCommonX = res.Blocks[1].Ports["valve.extend.common"].X,
                highSideDoX = res.Blocks[0].Ports["valve.extend.do"].X,
                highSideCommonX = res.Blocks[0].Ports["valve.extend.common"].X,
                p0NoteRectCount = p0.NoteRects.Count,
                p1NoteRectCount = p1.NoteRects.Count,
                p1NoteRectColor = p1.NoteRects.Count > 0 ? p1.NoteRects[0].Pen.ColorId : -1,
                p1NoteRectWidth = p1.NoteRects.Count > 0 ? p1.NoteRects[0].Pen.Width : 0.0,
                p1NoteLeft = p1.NoteRects.Count > 0 ? p1.NoteRects[0].BottomLeft.X : 0.0,
                p1BlueLabelCount = p1.Labels.Count(l => l.Pen.ColorId == 5)
            }));
            return 0;
        }

        if (mode == "sparse-notes")
        {
            // Custom NoteLines on a 1-column sparse page + opt-out with empty NoteLines array
            var pCustom = new Project();
            var customBatch = new D.FieldMechanismBatchConfig
            {
                Plant = "LINE01",
                Location = "c01",
                FieldLocation = "f01",
                StartPageNumber = 200,
                NoteLines = new[]
                {
                    "气动电磁阀配电说明",
                    "支路 24V0203 / 0V0203 经 200XT1 出柜",
                    "预留扩展通道按需增配中继与电磁阀"
                },
                Entries = new[]
                {
                    new D.FieldMechanismEntry
                    {
                        Kind = D.FieldMechanismKind.SingleCoilValve,
                        Label = "定位气缸阀",
                        SingleCoilValve = MakeSingleValve("V1", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, 0)
                    }
                }
            };
            var resCustom = D.BuildFieldMechanismPages(pCustom, customBatch);
            var pgCustom = resCustom.Pages[0];
            var pgFieldBox = pCustom.FieldBoxes[0];

            var pDisabled = new Project();
            var disabledBatch = new D.FieldMechanismBatchConfig
            {
                Plant = "LINE01",
                Location = "c01",
                FieldLocation = "f01",
                StartPageNumber = 200,
                NoteLines = new string[0],
                Entries = new[]
                {
                    new D.FieldMechanismEntry
                    {
                        Kind = D.FieldMechanismKind.SingleCoilValve,
                        Label = "定位气缸阀",
                        SingleCoilValve = MakeSingleValve("V1", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, 0)
                    }
                }
            };
            var resDisabled = D.BuildFieldMechanismPages(pDisabled, disabledBatch);

            // Explicit NoteLines on a 4-column dense page must render a compact horizontal note band below cyan field boxes!
            var pDense = new Project();
            var denseBatch = new D.FieldMechanismBatchConfig
            {
                Plant = "LINE01",
                Location = "c01",
                FieldLocation = "f01",
                StartPageNumber = 200,
                NoteLines = new[]
                {
                    "四路电磁阀组配电说明",
                    "支路 24V0203 经 200XT1 分路出柜",
                    "现场阀组共地回线 0V0203"
                },
                Entries = new[]
                {
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "阀1", SingleCoilValve = MakeSingleValve("D1", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, 0) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "阀2", SingleCoilValve = MakeSingleValve("D2", "=LINE01+f01-200YV2", "=LINE01+c01-200W2", "2", false, 0) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "阀3", SingleCoilValve = MakeSingleValve("D3", "=LINE01+f01-200YV3", "=LINE01+c01-200W3", "3", false, 0) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "阀4", SingleCoilValve = MakeSingleValve("D4", "=LINE01+f01-200YV4", "=LINE01+c01-200W4", "4", false, 0) }
                }
            };
            var resDense = D.BuildFieldMechanismPages(pDense, denseBatch);
            var pgDense = resDense.Pages[0];
            var denseValves = pgDense.AllPlacements.OfType<Function>().Where(f => f.Symbol == "Y1").OrderBy(f => f.Location.X).ToArray();
            var firstDenseBox = pDense.FieldBoxes.OrderBy(b => b.Item3.X).First();
            double fieldBoxLeftClearance = denseValves[0].Location.X - firstDenseBox.Item3.X;
            var denseCaptionLbl = pgDense.Labels.FirstOrDefault(l => l.Content == "D1");
            bool denseCaptionClearOfWire = denseCaptionLbl != null && Math.Abs(denseCaptionLbl.Location.X - (firstDenseBox.Item3.X + 4.0)) < 0.01;
            var denseBand = pgDense.NoteRects.SingleOrDefault();

            // Also test 2-line NoteLines on a 4-column dense page (matching live /200): both lines MUST get uniform "· " bullets!
            var pDense2 = new Project();
            var dense2Batch = new D.FieldMechanismBatchConfig
            {
                Plant = "LINE01",
                Location = "c01",
                FieldLocation = "f01",
                StartPageNumber = 200,
                NoteLines = new[]
                {
                    "电磁阀与磁开关均经 200XT1 出柜",
                    "阀体电缆与传感器电缆分开敷设"
                },
                Entries = new[]
                {
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "阀1", SingleCoilValve = MakeSingleValve("E1", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, 0) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "阀2", SingleCoilValve = MakeSingleValve("E2", "=LINE01+f01-200YV2", "=LINE01+c01-200W2", "2", false, 0) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "阀3", SingleCoilValve = MakeSingleValve("E3", "=LINE01+f01-200YV3", "=LINE01+c01-200W3", "3", false, 0) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "阀4", SingleCoilValve = MakeSingleValve("E4", "=LINE01+f01-200YV4", "=LINE01+c01-200W4", "4", false, 0) }
                }
            };
            var resDense2 = D.BuildFieldMechanismPages(pDense2, dense2Batch);
            var pgDense2 = resDense2.Pages[0];

            Console.WriteLine(json.Serialize(new
            {
                customRectCount = pgCustom.NoteRects.Count,
                customRectColor = pgCustom.NoteRects.Count > 0 ? pgCustom.NoteRects[0].Pen.ColorId : -1,
                customRectWidth = pgCustom.NoteRects.Count > 0 ? pgCustom.NoteRects[0].Pen.Width : 0.0,
                customNoteLeft = pgCustom.NoteRects.Count > 0 ? pgCustom.NoteRects[0].BottomLeft.X : 0.0,
                customFieldBoxRight = pgFieldBox.Item4.X,
                customBlueLabels = pgCustom.Labels.Where(l => l.Pen.ColorId == 5).Select(l => l.Content).ToArray(),
                disabledRectCount = resDisabled.Pages[0].NoteRects.Count,
                fieldBoxLeftClearance = fieldBoxLeftClearance,
                denseCaptionClearOfWire = denseCaptionClearOfWire,
                densePageCols = resDense.PagePlans[0].TotalColumns,
                denseBandCount = pgDense.NoteRects.Count,
                denseBandWidth = denseBand != null ? denseBand.Pen.Width : 0.0,
                denseBandBelowFieldBox = denseBand != null && denseBand.TopRight.Y < firstDenseBox.Item3.Y,
                denseBandBlueLabels = pgDense.Labels.Where(l => l.Pen.ColorId == 5).Select(l => l.Content).ToArray(),
                dense2BandBlueLabels = pgDense2.Labels.Where(l => l.Pen.ColorId == 5).Select(l => l.Content).ToArray()
            }));
            return 0;
        }

        if (mode == "single-and-cluster")
        {
            var project = new Project();
            var coreMap = new EplanApiToolkit.CableCoreMap();
            var batch = new D.FieldMechanismBatchConfig
            {
                Plant = "LINE01",
                Location = "c01",
                FieldLocation = "f01",
                StartPageNumber = 210,
                PageStep = 1,
                MaxColumnsPerPage = 4,
                StripTagPrefix = "=LINE01+c01-",
                FeedTerminalPart = "PXC.3031212",
                CoreMap = coreMap,
                Entries = new[]
                {
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "直驱气阀", SingleCoilValve = MakeSingleValve("V1", "=LINE01+f01-210YV1", "=LINE01+c01-210W1", "1", false, 2) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "中继气阀", SingleCoilValve = MakeSingleValve("V2", "=LINE01+f01-211YV1", "=LINE01+c01-211W1", "1", true, 1) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SensorCluster, Label = "多工位传感簇", SensorCluster = MakeSensorCluster("多工位传感簇", 6, "=LINE01+c01-212W1") }
                }
            };
            var res = D.BuildFieldMechanismPages(project, batch);
            var relayFuncs = project.Pages.SelectMany(p => p.AllPlacements).OfType<Function>()
                .Where(f => f.Name == "=LINE01+c01-V2KA1").ToArray();
            var clusterCables = project.Pages.SelectMany(p => p.AllPlacements).OfType<Cable>()
                .Where(c => c.Name == "=LINE01+c01-212W1").ToArray();
            var clusterCrossings = project.RegisteredCrossings.Where(r => r.Item2 == "=LINE01+c01-212W1").ToArray();
            var sensorSymbols = project.Pages.SelectMany(p => p.AllPlacements).OfType<Function>()
                .Where(f => f.Name.StartsWith("=LINE01+f01-240B", StringComparison.Ordinal))
                .Select(f => f.Symbol).ToArray();

            Console.WriteLine(json.Serialize(new
            {
                pageCount = res.Pages.Length,
                pageNumbers = res.PagePlans.Select(p => p.PageNumber).ToArray(),
                relayFuncCount = relayFuncs.Length,
                relayMainCount = relayFuncs.Count(f => f.IsMainFunction),
                relayArticleCount = relayFuncs.Sum(f => f.Articles.Count),
                relaySymbols = relayFuncs.Select(f => f.Symbol).OrderBy(s => s).ToArray(),
                clusterCableSegments = clusterCables.Length,
                clusterCableMainCount = clusterCables.Count(c => c.IsMainFunction),
                clusterCableArticleCount = clusterCables.Sum(c => c.Articles.Count),
                clusterCrossingCount = clusterCrossings.Length,
                clusterCrossingCores = clusterCrossings.Select(r => r.Item4).ToArray(),
                sensorSymbols = sensorSymbols,
                stripCount = res.TerminalStrips.Length,
                fieldBoxCount = project.FieldBoxes.Count
            }));
            return 0;
        }

        if (mode == "heater-zones")
        {
            var project = new Project();
            var coreMap = new EplanApiToolkit.CableCoreMap();
            var batch = new D.FieldMechanismBatchConfig
            {
                Plant = "LINE01",
                Location = "c01",
                FieldLocation = "f01",
                StartPageNumber = 220,
                PageStep = 2,
                MaxColumnsPerPage = 4,
                StripTagPrefix = "=LINE01+c01-",
                FeedTerminalPart = "PXC.3031212",
                NeutralTerminalPart = "PXC.3031225",
                EarthTerminalPart = "PXC.3031238",
                CoreMap = coreMap,
                Entries = new[]
                {
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.HeaterZone, Label = "温区1", HeaterZone = MakeHeaterZone("Z1", 1, new[] { "1L1", "N" }, "PT100", "220") },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.HeaterZone, Label = "温区2", HeaterZone = MakeHeaterZone("Z2", 2, new[] { "1L1", "1L2" }, "TC", "222") },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.HeaterZone, Label = "温区3", HeaterZone = MakeHeaterZone("Z3", 3, new[] { "1L1", "1L2", "1L3" }, null, "224") }
                }
            };
            var res = D.BuildFieldMechanismPages(project, batch);

            // Inspect Zone 1 (1P+N+PE + SSR + R + PT100 + SH)
            var p0 = res.Pages[0];
            var b0 = res.Blocks[0];
            var z1Breaker = p0.AllPlacements.OfType<Function>().Single(f => f.Name == "=LINE01+c01-220QF1");
            var z1SsrFuncs = p0.AllPlacements.OfType<Function>().Where(f => f.Name == "=LINE01+c01-220K1").ToArray();
            var z1HeaterFuncs = p0.AllPlacements.OfType<Function>().Where(f => f.Name == "=LINE01+f01-220EH1").ToArray();
            var z1PeTerm = p0.AllPlacements.OfType<Terminal>().Single(t => t.Name.EndsWith(":PE1", StringComparison.Ordinal));
            var z1NeutralTerm = p0.AllPlacements.OfType<Terminal>().Single(t => t.Name.EndsWith(":2", StringComparison.Ordinal));
            var z1ShTerm = p0.AllPlacements.OfType<Terminal>().Single(t => t.Name.EndsWith(":SH1", StringComparison.Ordinal));
            double z1PeX = b0.Ports["terminal.pe"].X;
            double z1EarthRefX = b0.Ports["earth.ref"].X;
            double z1HeaterPeX = b0.Ports["heater.pe"].X;
            double z1BreakerX = b0.Ports["breaker.in.0"].X;
            double z1SsrLoadX = b0.Ports["ssr.load.0"].X;
            double z1SsrCtrlX = b0.Ports["ssr.ctrl.do"].X;

            // Inspect Zone 2 (2P FA2 16mm pitch + TC)
            var p1 = res.Pages[1];
            var b1 = res.Blocks[1];
            double z2BreakerPitch = b1.Ports["breaker.in.1"].X - b1.Ports["breaker.in.0"].X;
            double z2PeX = b1.Ports["terminal.pe"].X;
            double z2BreakerMaxX = Math.Max(b1.Ports["breaker.in.0"].X, b1.Ports["breaker.in.1"].X);

            // Inspect Zone 3 (3P FA3 8mm pitch + 4-pin heater, no temp)
            var p2 = res.Pages[2];
            var b2 = res.Blocks[2];
            double z3Pitch01 = b2.Ports["breaker.in.1"].X - b2.Ports["breaker.in.0"].X;
            double z3Pitch12 = b2.Ports["breaker.in.2"].X - b2.Ports["breaker.in.1"].X;
            double z3PeX = b2.Ports["terminal.pe"].X;

            Console.WriteLine(json.Serialize(new
            {
                pageCount = res.Pages.Length,
                pageNumbers = res.PagePlans.Select(p => p.PageNumber).ToArray(),
                z1BreakerSymbol = z1Breaker.Symbol,
                z1SsrCount = z1SsrFuncs.Length,
                z1SsrMainCount = z1SsrFuncs.Count(f => f.IsMainFunction),
                z1SsrArticleCount = z1SsrFuncs.Sum(f => f.Articles.Count),
                z1SsrSymbols = z1SsrFuncs.Select(f => f.Symbol).OrderBy(s => s).ToArray(),
                z1HeaterMainSymbols = z1HeaterFuncs.Where(f => f.IsMainFunction).Select(f => f.Symbol).ToArray(),
                z1HeaterAuxSymbols = z1HeaterFuncs.Where(f => !f.IsMainFunction).Select(f => f.Symbol).ToArray(),
                z1HeaterArticleCount = z1HeaterFuncs.Sum(f => f.Articles.Count),
                z1PeAligned = Math.Abs(z1PeX - z1EarthRefX) < 0.001 && Math.Abs(z1PeX - z1HeaterPeX) < 0.001,
                z1PeBypassesBreakerAndSsr = z1PeX > z1BreakerX && z1PeX > z1SsrLoadX && z1PeX < z1SsrCtrlX,
                z1PeTermSymbol = z1PeTerm.Symbol,
                z1NeutralPotential = z1NeutralTerm.Pins[0].PinPotential.ToString(),
                z1ShFieldPinPotential = z1ShTerm.Pins.Single(pin => pin.Direction == PinBase.Directions.Down).PinPotential.ToString(),
                z1DashedLineCount = p0.DashedLines.Count,
                z1DashedRectCount = p0.DashedRects.Count,
                z2BreakerPitch = z2BreakerPitch,
                z2PeOutsideBreaker = z2PeX > z2BreakerMaxX,
                z2DashedLineCount = p1.DashedLines.Count,
                z3Pitch01 = z3Pitch01,
                z3Pitch12 = z3Pitch12,
                z3PeOutsideBreaker = z3PeX > b2.Ports["breaker.in.2"].X,
                z3TerminalCount = p2.AllPlacements.OfType<Terminal>().Count(),
                finalizedStripCount = project.FinalizedStrips.Count,
                crossingCount = project.RegisteredCrossings.Count
            }));
            return 0;
        }

        if (mode == "negative")
        {
            var results = new Dictionary<string, string>();

            results["emptyEntries"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig { Entries = new D.FieldMechanismEntry[0] }));

            results["duplicateDeviceTag"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    Entries = new[]
                    {
                        new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = MakeSingleValve("A", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, 0) },
                        new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = MakeSingleValve("B", "=LINE01+f01-200YV1", "=LINE01+c01-200W2", "2", false, 0) }
                    }
                }));

            results["duplicateCableTag"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    Entries = new[]
                    {
                        new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = MakeSingleValve("A", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, 0) },
                        new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = MakeSingleValve("B", "=LINE01+f01-200YV2", "=LINE01+c01-200W1", "2", false, 0) }
                    }
                }));

            results["duplicateTerminalOnPage"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    StripTagPrefix = "=LINE01+c01-",
                    Entries = new[]
                    {
                        new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = MakeSingleValve("A", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, 0) },
                        new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = MakeSingleValve("B", "=LINE01+f01-200YV2", "=LINE01+c01-200W2", "1", false, 0) }
                    }
                }));

            var sameDoCyl = MakeDoubleCylinder("S1", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, D.FieldOutputSide.HighSide, "VLV");
            sameDoCyl.RetractDoNet = sameDoCyl.ExtendDoNet;
            results["doubleCoilSameDo"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    Entries = new[] { new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.DoubleCoilCylinder, DoubleCoilCylinder = sameDoCyl } }
                }));

            var badCoresCyl = MakeDoubleCylinder("S1", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, D.FieldOutputSide.HighSide, "VLV");
            badCoresCyl.ValveCores = new[] { "1", "2", "3" };
            results["doubleCoilBadCores"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    Entries = new[] { new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.DoubleCoilCylinder, DoubleCoilCylinder = badCoresCyl } }
                }));

            var tooManyFb = MakeSingleValve("V1", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, 2);
            var fb3 = tooManyFb.FeedbackSensors.ToList();
            fb3.Add(new D.SensorFeedbackEntry
            {
                DeviceTag = "=LINE01+f01-200BG3",
                TerminalNumbers = new[] { "91", "92", "93" },
                PositiveNet = "24V01",
                DiNet = "FB3",
                ZeroNet = "0V01"
            });
            tooManyFb.FeedbackSensors = fb3.ToArray();
            results["singleValveTooManyFeedbacks"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    Entries = new[] { new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = tooManyFb } }
                }));

            var peInAc = MakeHeaterZone("Z1", 2, new[] { "1L1", "PE" }, null, "220");
            results["heaterPeInAcFeed"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    Entries = new[] { new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.HeaterZone, HeaterZone = peInAc } }
                }));

            var missingPePin = MakeHeaterZone("Z1", 1, new[] { "1L1", "N" }, null, "220");
            missingPePin.HeaterPins = new[] { "1", "2", "3" };
            results["heaterMissingPePin"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    Entries = new[] { new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.HeaterZone, HeaterZone = missingPePin } }
                }));

            var mismatchPoles = MakeHeaterZone("Z1", 1, new[] { "1L1", "1L2", "1L3" }, null, "220");
            results["heater3Phase1Pole"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    Entries = new[] { new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.HeaterZone, HeaterZone = mismatchPoles } }
                }));

            var badTempKind = MakeHeaterZone("Z1", 1, new[] { "1L1", "N" }, "TC", "220");
            badTempKind.TempSensorKind = "NTC";
            results["heaterBadTempKind"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    Entries = new[] { new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.HeaterZone, HeaterZone = badTempKind } }
                }));

            results["indivisibleExceedsCap"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    MaxColumnsPerPage = 2,
                    Entries = new[] { new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.DoubleCoilCylinder, DoubleCoilCylinder = MakeDoubleCylinder("S1", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", true, D.FieldOutputSide.HighSide, "VLV") } }
                }));

            results["frameTooNarrow"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    BottomLeft = new PointD(40, 56),
                    TopRight = new PointD(90, 268),
                    Entries = new[] { new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = MakeSingleValve("V1", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, 0) } }
                }));

            results["zeroPageStep"] = ExpectException(() =>
                D.PlanFieldMechanismPagination(new D.FieldMechanismBatchConfig
                {
                    PageStep = 0,
                    Entries = new[] { new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = MakeSingleValve("V1", "=LINE01+f01-200YV1", "=LINE01+c01-200W1", "1", false, 0) } }
                }));

            Console.WriteLine(json.Serialize(results));
            return 0;
        }

        if (mode == "v270-generality")
        {
            // 1) 4 mechanisms packed at tight 64 mm slot pitch: adjacent cyan boxes MUST maintain >= 4.0 mm gap!
            var pTight = new Project();
            var tightBatch = new D.FieldMechanismBatchConfig
            {
                Plant = "LINE01", Location = "c01", FieldLocation = "f01",
                BottomLeft = new PointD(40, 56), TopRight = new PointD(304, 268),
                StartPageNumber = 230, MaxColumnsPerPage = 4,
                NoteLines = new string[0],
                Entries = new[]
                {
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SensorCluster, Label = "S1", SensorCluster = MakeSensorCluster("入料传感工位1", 1, "=LINE01+c01-230W1") },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "V1", SingleCoilValve = MakeSingleValve("超长工位名称视觉伺服压装定位夹紧电磁阀执行单元一号", "=LINE01+f01-230YV1", "=LINE01+c01-230W2", "2", false, 0) },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SensorCluster, Label = "S2", SensorCluster = new D.SensorClusterConfig
                        {
                            ClusterName = "中段检测工位2", PositiveNet = "24V0201", ZeroNet = "0V0201",
                            CableTag = "=LINE01+c01-230W3", CableType = "3x0.34", CableLength = "4m",
                            Sensors = new[]
                            {
                                new D.SensorClusterItem { DeviceTag = "=LINE01+f01-230B2", Description = "中段物料到位高精度光电检测开关超长描述测试自动换行", Output = D.SensorOutput.Pnp, TerminalNumbers = new[] { "31", "32", "33" }, DiNet = "MID_DI_1" }
                            }
                        }
                    },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, Label = "V2", SingleCoilValve = MakeSingleValve("出料阀", "=LINE01+f01-230YV2", "=LINE01+c01-230W4", "4", false, 0) }
                }
            };
            // Make valve description very long to test CJK wrapping too
            tightBatch.Entries[1].SingleCoilValve.Valve.Description = "高精度自动上料工位前段定位夹紧五通电磁阀超长中文说明测试换行";
            var tightRes = D.BuildFieldMechanismPages(pTight, tightBatch);
            var tightBoxes = pTight.FieldBoxes.OrderBy(b => b.Item3.X).ToArray();
            var boxGaps = new List<double>();
            for (int bi = 1; bi < tightBoxes.Length; bi++)
                boxGaps.Add(tightBoxes[bi].Item3.X - tightBoxes[bi - 1].Item4.X);
            double tightPitch = tightRes.PagePlans[0].SlotXs[1] - tightRes.PagePlans[0].SlotXs[0];
            var longValveFn = tightRes.Pages[0].AllPlacements.OfType<Function>().Single(f => f.Name == "=LINE01+f01-230YV1");
            var longSensorFn = tightRes.Pages[0].AllPlacements.OfType<Function>().Single(f => f.Name == "=LINE01+f01-230B2");
            var longCaptionLbl = tightRes.Pages[0].Labels.FirstOrDefault(l => l.Content != null && l.Content.Contains("视觉伺服"));

            // 2) AC 230V solenoid valve (SingleCoilValve + relay + IncludePe + NeutralNet + SupplyKind)
            //    and AC 230V DoubleCoilCylinder with IncludePe + NeutralNet
            var pAc = new Project();
            var acCoreMap = new EplanApiToolkit.CableCoreMap();
            var acSingle = MakeSingleValve("蒸汽阀", "=LINE01+f01-235YV1", "=LINE01+c01-235W1", "1", true, 0);
            acSingle.SupplyKind = "AC230V";
            acSingle.NeutralNet = "N";
            acSingle.IncludePe = true;
            acSingle.EarthNet = "PE";
            acSingle.PeTerminal = "PE1";
            acSingle.Valve.CommonNet = null;
            acSingle.Valve.Relay.ValveFeedNet = "230V_L1";
            acSingle.Valve.Cable.Type = "3G0.75 mm²";
            acSingle.Valve.Cable.WireCount = 3;
            acSingle.Valve.Cable.CoreIds = new[] { "1", "2", "GNYE" };
            acSingle.Valve.Cable.CoreMap = acCoreMap;

            var acDual = MakeDoubleCylinder("热风阀", "=LINE01+f01-236YV1", "=LINE01+c01-236W1", "2", false, D.FieldOutputSide.HighSide, "VLV.AC230-DUAL");
            acDual.SupplyKind = "AC230V";
            acDual.NeutralNet = "N";
            acDual.CommonNet = null;
            acDual.IncludePe = true;
            acDual.EarthNet = "PE";
            acDual.PeTerminal = "PE2";
            acDual.CableType = "5G0.75 mm²";
            acDual.ValveCores = new[] { "1", "2", "3", "4", "GNYE" };

            var acBatch = new D.FieldMechanismBatchConfig
            {
                Plant = "LINE01", Location = "c01", FieldLocation = "f01",
                StartPageNumber = 235, MaxColumnsPerPage = 2,
                CoreMap = acCoreMap,
                NoteLines = new[]
                {
                    "AC230V电磁阀配电说明",
                    "本页电磁阀采用AC230V独立供电回路并配保护接地PE直通阀体外壳且中继触点仅切换相线不切换保护接地导体同时现场电缆采用阻燃三芯护套线穿管敷设并做好防潮密封用于验证超长中文配电说明自动换行"
                },
                Entries = new[]
                {
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.SingleCoilValve, SingleCoilValve = acSingle },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.DoubleCoilCylinder, DoubleCoilCylinder = acDual }
                }
            };
            var acRes = D.BuildFieldMechanismPages(pAc, acBatch);
            var acP0 = acRes.Pages[0];
            var acP1 = acRes.Pages[1];
            var acPeTerm = acP0.AllPlacements.OfType<Terminal>().Single(t => t.Name.EndsWith(":PE1", StringComparison.Ordinal));
            var acNTerm = acP0.AllPlacements.OfType<Terminal>().Single(t => t.Name.EndsWith(":12", StringComparison.Ordinal));
            var acPeDcp = acP0.AllPlacements.OfType<Function>().Single(f => f.Name == "=LINE01+f01-235YV1" && f.Symbol == "DCP" && !f.IsMainFunction);
            var acW1Cores = acCoreMap.Recorded.Where(r => r.Item1 == "=LINE01+c01-235W1").Select(r => r.Item2).ToArray();
            var acW2Cores = acCoreMap.Recorded.Where(r => r.Item1 == "=LINE01+c01-236W1").Select(r => r.Item2).ToArray();
            var acDualPeTerm = acP1.AllPlacements.OfType<Terminal>().Single(t => t.Name.EndsWith(":PE2", StringComparison.Ordinal));
            var acBlueLabels = acP0.Labels.Where(l => l.Pen.ColorId == 5).Select(l => l.Content).ToArray();

            // 3) 3-phase HeaterZone (acCount == 3) switches ALL 3 phases (L1, L2, L3), single BOM article on SsrTag!
            var pHtr = new Project();
            var hz3Default = MakeHeaterZone("Z3A", 3, new[] { "1L1", "1L2", "1L3" }, null, "240");
            var hz3Explicit = MakeHeaterZone("Z3B", 3, new[] { "2L1", "2L2", "2L3" }, null, "242");
            hz3Explicit.SsrLoadPins = new[] { "1/L1", "2/T1", "3/L2", "4/T2", "5/L3", "6/T3" };
            var htrBatch = new D.FieldMechanismBatchConfig
            {
                Plant = "LINE01", Location = "c01", FieldLocation = "f01",
                StartPageNumber = 240, PageStep = 2, MaxColumnsPerPage = 2,
                Entries = new[]
                {
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.HeaterZone, HeaterZone = hz3Default },
                    new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.HeaterZone, HeaterZone = hz3Explicit }
                }
            };
            var htrRes = D.BuildFieldMechanismPages(pHtr, htrBatch);
            var hz3aSsr = htrRes.Pages[0].AllPlacements.OfType<Function>().Where(f => f.Name == "=LINE01+c01-240K1").ToArray();
            var hz3aContacts = hz3aSsr.Where(f => f.Symbol == "S").OrderBy(f => f.Location.X).ToArray();
            var hz3aBlk = htrRes.Blocks[0];
            bool hz3aAlignedToAll3Phases =
                hz3aContacts.Length == 3 &&
                Math.Abs(hz3aBlk.Ports["ssr.load.phase0.in"].X - hz3aBlk.Ports["breaker.out.0"].X) < 0.01 &&
                Math.Abs(hz3aBlk.Ports["ssr.load.phase1.in"].X - hz3aBlk.Ports["breaker.out.1"].X) < 0.01 &&
                Math.Abs(hz3aBlk.Ports["ssr.load.phase2.in"].X - hz3aBlk.Ports["breaker.out.2"].X) < 0.01 &&
                hz3aBlk.Ports["terminal.pe"].X > hz3aBlk.Ports["ssr.load.phase2.in"].X;
            var hz3bContacts = htrRes.Pages[1].AllPlacements.OfType<Function>()
                .Where(f => f.Name == "=LINE01+c01-242K1" && f.Symbol == "S")
                .OrderBy(f => f.Location.X).ToArray();
            var hz3bPins = hz3bContacts.SelectMany(c => new[] { c.Properties.FUNC_CONNECTIONDESIGNATION[1], c.Properties.FUNC_CONNECTIONDESIGNATION[2] }).ToArray();

            Console.WriteLine(json.Serialize(new
            {
                tightPitch = tightPitch,
                tightBoxCount = tightBoxes.Length,
                minTightBoxGap = boxGaps.Min(),
                valveDescWrapped = longValveFn.Description.Contains("\n"),
                sensorDescWrapped = longSensorFn.Description.Contains("\n"),
                captionWrapped = longCaptionLbl != null && longCaptionLbl.Content.Contains("\n"),
                acPeTermSymbol = acPeTerm.Symbol,
                acNeutralPotential = acNTerm.Pins[0].PinPotential.ToString(),
                acPeDcpPresent = acPeDcp != null,
                acW1Cores = acW1Cores,
                acW2Cores = acW2Cores,
                acDualPeTermSymbol = acDualPeTerm.Symbol,
                acNoteWrappedLineCount = acBlueLabels.Length,
                hz3aContactCount = hz3aContacts.Length,
                hz3aMainCount = hz3aSsr.Count(f => f.IsMainFunction),
                hz3aArticleCount = hz3aSsr.Sum(f => f.Articles.Count),
                hz3aAlignedToAll3Phases = hz3aAlignedToAll3Phases,
                hz3bPins = hz3bPins
            }));
            return 0;
        }

        Console.Error.WriteLine("Unknown mode: " + mode);
        return 2;
    }
}
"""


@unittest.skipUnless(CSC.is_file(), "Requires .NET Framework 4.x C# 5 compiler (csc.exe)")
class FieldMechanismBuilderOfflineTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls._tmp = tempfile.TemporaryDirectory()
        cls.workdir = Path(cls._tmp.name)
        stubs_cs = cls.workdir / "Stubs.cs"
        driver_cs = cls.workdir / "Driver.cs"
        cls.exe = cls.workdir / "FieldMechanismTestDriver.exe"
        stubs_cs.write_text(EPLAN_RECORDING_STUBS, encoding="utf-8")
        driver_cs.write_text(TEST_DRIVER, encoding="utf-8")

        fw = CSC.parent
        cmd = [
            str(CSC), "/nologo", "/noconfig", "/target:exe", "/langversion:5",
            "/warn:4", "/warnaserror+", "/codepage:65001",
            f"/out:{cls.exe}",
            "/nostdlib+",
            f"/reference:{fw / 'mscorlib.dll'}",
            f"/reference:{fw / 'System.dll'}",
            f"/reference:{fw / 'System.Core.dll'}",
            f"/reference:{fw / 'System.Web.Extensions.dll'}",
            str(stubs_cs),
            str(LAYOUT_CS),
            str(FIELD_CS),
            str(driver_cs),
        ]
        proc = subprocess.run(cmd, capture_output=True, text=True, errors="replace", timeout=60)
        if proc.returncode != 0:
            raise AssertionError(f"Offline C# 5 stub compilation failed:\n{proc.stdout}\n{proc.stderr}")

    @classmethod
    def tearDownClass(cls):
        cls._tmp.cleanup()

    def run_driver(self, mode):
        proc = subprocess.run([str(self.exe), mode], capture_output=True, text=True, errors="replace", timeout=30)
        self.assertEqual(proc.returncode, 0, f"mode={mode}\nstdout={proc.stdout}\nstderr={proc.stderr}")
        return json.loads(proc.stdout)

    def test_strict_csharp5_syntax_compliance(self):
        source = FIELD_CS.read_text(encoding="utf-8")
        self.assertNotRegex(source, r'(?:^|[\s(,=:+])\$"', "C# 6 string interpolation is forbidden under /langversion:5")
        self.assertNotRegex(source, r"\?\.(?!\s*$)", "C# 6 null-conditional '?.' is forbidden under /langversion:5")
        self.assertNotIn("??=", source, "C# 8 null-coalescing assignment is forbidden")
        self.assertNotRegex(source, r"\bnameof\s*\(", "C# 6 nameof() is forbidden under /langversion:5")
        self.assertNotRegex(source, r"\bout\s+var\b", "C# 7 out var is forbidden under /langversion:5")

    def test_pagination_slot_packing_page_step_and_narrow_frame(self):
        data = self.run_driver("pagination")
        # Page 200: DoubleCoilCylinder(4)
        # Page 205: DoubleCoilCylinder(2) + SingleCoilValve+1FB(2) = 4
        # Page 210: SensorCluster slice 1/2 (4)
        # Page 215: SensorCluster slice 2/2 (2) -> note HeaterZone(3) cannot fit (2+3>4)
        # Page 220: HeaterZone+PT100(3) + SingleCoilValve(1) = 4
        self.assertEqual(data["pageNumbers"], [200, 205, 210, 215, 220])
        self.assertEqual(data["totalColumns"], [4, 4, 4, 2, 4])
        self.assertEqual(data["entryIndices"], [[0], [1, 2], [3], [3], [4, 5]])
        self.assertEqual(data["columnSlots"], [[4], [2, 2], [4], [2], [3, 1]])
        self.assertIn("(1/2)", data["titles"][2])
        self.assertIn("(2/2)", data["titles"][3])

        # Narrow frame (width 200 mm) automatically reduces capacity below 4 without overflowing
        self.assertGreaterEqual(data["narrowPageCount"], 2)
        self.assertLessEqual(data["narrowMaxCols"], 3)

    def test_double_coil_cylinder_single_bom_rule_and_wiring(self):
        data = self.run_driver("double-coil")
        self.assertEqual(data["pageCount"], 2)
        self.assertEqual(data["pageCounters"], ["200", "205"])
        # CRITICAL BOM RULE: two Y1 functions share ValveTag, ONLY ONE is main & carries PartNumber!
        self.assertEqual(data["yv1Count"], 2)
        self.assertEqual(data["yv1MainCount"], 1)
        self.assertEqual(data["yv1AuxCount"], 1)
        self.assertEqual(data["yv1ArticleCount"], 1)
        self.assertEqual(data["yv1ExtendPins"], ["A1", "A2"])
        self.assertEqual(data["yv1RetractPins"], ["B1", "B2"])

        # 4 valve terminals + 6 sensor terminals = 10 terminals all on ONE horizontal strip row
        self.assertEqual(data["p0TerminalCount"], 10)
        self.assertEqual(data["p0TerminalDistinctYs"], 1)
        self.assertEqual(data["p0SensorCount"], 2)
        self.assertEqual(data["p0CableCount"], 2)
        self.assertEqual(data["p0CableWireCounts"], [4, 6])
        self.assertGreaterEqual(data["p0CornerCount"], 8)

        # Page 200: 4 valve cores + 6 sensor cores = 10; Page 205: 4 valve cores = 14 total crossings
        self.assertEqual(data["registeredCrossingCount"], 14)
        self.assertEqual(data["coreMapCount"], 14)
        self.assertEqual(data["stripCount"], 2)
        self.assertEqual(data["stripNames"], ["=LINE01+c01-200XT1", "=LINE01+c01-205XT1"])
        self.assertEqual(data["fieldBoxCount"], 2)
        self.assertEqual(data["fieldBoxTags"], ["=LINE01+f01", "=LINE01+f01"])
        self.assertTrue(data["allInBounds"])

        # HighSide vs LowSide swaps DO and Common lane placement
        self.assertLess(data["highSideDoX"], data["highSideCommonX"])
        self.assertGreater(data["lowSideDoX"], data["lowSideCommonX"])
        for net in ("ST01_EXT_DO", "ST01_RET_DO", "0V0101", "24V0102", "0V0102", "ST01_EXT_DI", "ST01_RET_DI"):
            self.assertIn(net, data["crossPageNets"])
        # Dense 4-col page 200 has no right note box; sparse 2-col page 205 auto-generates R05 0.25 mm bordered note box
        self.assertEqual(data["p0NoteRectCount"], 0)
        self.assertEqual(data["p1NoteRectCount"], 1)
        self.assertEqual(data["p1NoteRectColor"], 0)
        self.assertAlmostEqual(data["p1NoteRectWidth"], 0.25, places=3)
        self.assertGreaterEqual(data["p1BlueLabelCount"], 3)

    def test_sparse_page_r05_custom_and_disabled_note_box(self):
        data = self.run_driver("sparse-notes")
        self.assertEqual(data["customRectCount"], 1)
        self.assertEqual(data["customRectColor"], 0)
        self.assertAlmostEqual(data["customRectWidth"], 0.25, places=3)
        self.assertGreater(data["customNoteLeft"], data["customFieldBoxRight"])
        self.assertIn("气动电磁阀配电说明", data["customBlueLabels"])
        self.assertTrue(any("24V0203" in s for s in data["customBlueLabels"]))
        self.assertEqual(data["disabledRectCount"], 0)
        # Cyan field box left margin >= 43 mm left of leftmost device (clamped to areaLeft + 2) + caption clear of vertical wires
        self.assertGreaterEqual(data["fieldBoxLeftClearance"], 42.99)
        self.assertTrue(data["denseCaptionClearOfWire"])
        # Explicit NoteLines on a 4-column dense page renders compact horizontal 0.25 mm note band below cyan boxes with uniform "· " bullets
        self.assertEqual(data["densePageCols"], 4)
        self.assertEqual(data["denseBandCount"], 1)
        self.assertAlmostEqual(data["denseBandWidth"], 0.25, places=3)
        self.assertTrue(data["denseBandBelowFieldBox"])
        self.assertTrue(any("四路电磁阀组配电说明" in s for s in data["denseBandBlueLabels"]))
        self.assertTrue(any("24V0203" in s for s in data["denseBandBlueLabels"]))
        self.assertTrue(all(s.startswith("· ") for s in data["denseBandBlueLabels"]))
        self.assertEqual(len(data["dense2BandBlueLabels"]), 2)
        self.assertTrue(all(s.startswith("· ") for s in data["dense2BandBlueLabels"]))

    def test_single_coil_valve_relay_feedback_and_sensor_cluster_continuation(self):
        data = self.run_driver("single-and-cluster")
        # Page 210: V1(3 slots); Page 211: V2+Relay+1FB(3 slots); Page 212: Cluster(4); Page 213: Cluster(2)
        self.assertEqual(data["pageCount"], 4)
        self.assertEqual(data["pageNumbers"], [210, 211, 212, 213])

        # Relay single BOM rule (K main: true, S main: false under same Relay.Tag)
        self.assertEqual(data["relayFuncCount"], 2)
        self.assertEqual(data["relayMainCount"], 1)
        self.assertEqual(data["relayArticleCount"], 1)
        self.assertEqual(data["relaySymbols"], ["K", "S"])

        # Sensor cluster cable spans 2 pages: 1 main CABDL + 1 aux CABDL, 18 core crossings ("1".."18")
        self.assertEqual(data["clusterCableSegments"], 2)
        self.assertEqual(data["clusterCableMainCount"], 1)
        self.assertEqual(data["clusterCableArticleCount"], 1)
        self.assertEqual(data["clusterCrossingCount"], 18)
        self.assertEqual(data["clusterCrossingCores"], [str(i) for i in range(1, 19)])
        # Sensor #3 (index 2) is NormallyClosed -> SOLR, others SSLR
        self.assertEqual(data["sensorSymbols"], ["SSLR", "SSLR", "SOLR", "SSLR", "SSLR", "SSLR"])
        self.assertEqual(data["stripCount"], 4)
        self.assertEqual(data["fieldBoxCount"], 4)

    def test_heater_zone_ssr_pe_bypass_and_pt100_tc_temp_sensors(self):
        data = self.run_driver("heater-zones")
        self.assertEqual(data["pageCount"], 3)
        self.assertEqual(data["pageNumbers"], [220, 222, 224])

        # Zone 1: FA1 + SSR (K main + S aux, single BOM) + R heater + PE bypass + PT100 3-wire + SH
        self.assertEqual(data["z1BreakerSymbol"], "FA1")
        self.assertEqual(data["z1SsrCount"], 2)
        self.assertEqual(data["z1SsrMainCount"], 1)
        self.assertEqual(data["z1SsrArticleCount"], 1)
        self.assertEqual(data["z1SsrSymbols"], ["K", "S"])
        self.assertEqual(data["z1HeaterMainSymbols"], ["R"])
        self.assertEqual(data["z1HeaterAuxSymbols"], ["DCP"])
        self.assertEqual(data["z1HeaterArticleCount"], 1)
        self.assertTrue(data["z1PeAligned"], "PE ref, PE terminal, and heater PE pin must share one vertical bypass lane")
        self.assertTrue(data["z1PeBypassesBreakerAndSsr"], "PE lane must sit strictly outside breaker and SSR")
        self.assertEqual(data["z1PeTermSymbol"], "X2_PE")
        self.assertEqual(data["z1NeutralPotential"], "N")
        self.assertEqual(data["z1ShFieldPinPotential"], "SH")
        # PT100 has 3 dashed IEC 60751 bridge lines + 2 dashed shield drain lines = 5 dashed lines, 1 shield rect
        self.assertEqual(data["z1DashedLineCount"], 5)
        self.assertEqual(data["z1DashedRectCount"], 1)

        # Zone 2: FA2 respects 16 mm native pole pitch, PE outside breaker, TC has NO PT100 bridge (only 2 shield drain lines)
        self.assertAlmostEqual(data["z2BreakerPitch"], 16.0, places=3)
        self.assertTrue(data["z2PeOutsideBreaker"])
        self.assertEqual(data["z2DashedLineCount"], 2)

        # Zone 3: FA3 respects 8 mm native pole pitch, PE outside breaker, 4 power/PE terminals
        self.assertAlmostEqual(data["z3Pitch01"], 8.0, places=3)
        self.assertAlmostEqual(data["z3Pitch12"], 8.0, places=3)
        self.assertTrue(data["z3PeOutsideBreaker"])
        self.assertEqual(data["z3TerminalCount"], 4)
        self.assertEqual(data["finalizedStripCount"], 3)
        # Crossings: Z1(3 power + 3 PT100) + Z2(3 power + 2 TC) + Z3(4 power) = 15
        self.assertEqual(data["crossingCount"], 15)

    def test_negative_validation_cases(self):
        data = self.run_driver("negative")
        expected_arg_exceptions = (
            "emptyEntries",
            "duplicateDeviceTag",
            "duplicateCableTag",
            "duplicateTerminalOnPage",
            "doubleCoilSameDo",
            "doubleCoilBadCores",
            "singleValveTooManyFeedbacks",
            "heaterPeInAcFeed",
            "heaterMissingPePin",
            "heater3Phase1Pole",
            "heaterBadTempKind",
            "indivisibleExceedsCap",
            "frameTooNarrow",
        )
        for key in expected_arg_exceptions:
            self.assertIsNotNone(data[key], f"Expected exception for {key}")
            self.assertTrue(
                data[key].startswith("ArgumentException:"),
                f"{key} should throw ArgumentException, got: {data[key]}",
            )
        self.assertIsNotNone(data["zeroPageStep"])
        self.assertTrue(
            data["zeroPageStep"].startswith("ArgumentOutOfRangeException:"),
            f"zeroPageStep should throw ArgumentOutOfRangeException, got: {data['zeroPageStep']}",
        )

    def test_v270_generality_cyan_clamping_cjk_wrapping_ac_valves_and_3phase_heater_ssr(self):
        data = self.run_driver("v270-generality")
        # 1) 4 mechanisms at exact 64 mm slot pitch: adjacent cyan boxes maintain >= 4.0 mm clearance!
        self.assertAlmostEqual(data["tightPitch"], 64.0, places=3)
        self.assertEqual(data["tightBoxCount"], 4)
        self.assertGreaterEqual(data["minTightBoxGap"], 4.0 - 1e-6)
        # 2) Long Chinese descriptions, captions, and note bullets auto-wrap cleanly!
        self.assertTrue(data["valveDescWrapped"])
        self.assertTrue(data["sensorDescWrapped"])
        self.assertTrue(data["captionWrapped"])
        self.assertGreaterEqual(data["acNoteWrappedLineCount"], 3)
        # 3) AC 230V solenoid valves support SupplyKind / NeutralNet / IncludePe cleanly!
        self.assertEqual(data["acPeTermSymbol"], "X2_PE")
        self.assertEqual(data["acNeutralPotential"], "N")
        self.assertTrue(data["acPeDcpPresent"])
        self.assertEqual(data["acW1Cores"], ["1", "2", "GNYE"])
        self.assertEqual(data["acW2Cores"], ["1", "2", "3", "4", "GNYE"])
        self.assertEqual(data["acDualPeTermSymbol"], "X2_PE")
        # 4) 3-phase HeaterZone (acCount == 3) switches ALL 3 phases (L1, L2, L3) with single BOM article!
        self.assertEqual(data["hz3aContactCount"], 3)
        self.assertEqual(data["hz3aMainCount"], 1)
        self.assertEqual(data["hz3aArticleCount"], 1)
        self.assertTrue(data["hz3aAlignedToAll3Phases"])
        self.assertEqual(data["hz3bPins"], ["1/L1", "2/T1", "3/L2", "4/T2", "5/L3", "6/T3"])


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and .NET Framework C# 5 compiler")
class ApiKitFieldMechanismBuildTests(unittest.TestCase):
    def test_compile_full_kit_and_csharp5_contract_against_eplan_2025_and_2027(self):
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
                            "-File", str(KIT / "build.ps1"),
                            "-PlatformBin", str(platform_bin),
                            "-OutputDir", str(out),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=120,
                    )
                    log = result.stdout + result.stderr
                    self.assertEqual(result.returncode, 0, f"{version}: {log}")
                    self.assertNotRegex(log, r"\bCS\d{4,}\s*:", f"{version}: {log}")
                    self.assertGreater((out / "EplanApiRuntime.dll").stat().st_size, 0)

                    # Strict C# 5 consumer binding every public type and method of FieldMechanismBuilder.
                    contract = out / "FieldMechanismContract.cs"
                    contract.write_text(
                        "using Eplan.EplApi.DataModel;\n"
                        "using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
                        "public static class FieldMechanismContract {\n"
                        "    public static D.FieldMechanismPagePlan[] Plan(D.FieldMechanismBatchConfig c) {\n"
                        "        return D.PlanFieldMechanismPagination(c);\n"
                        "    }\n"
                        "    public static D.FieldMechanismBatchResult Build(Project p, D.FieldMechanismBatchConfig c) {\n"
                        "        c.NoteLines = new[] { \"Distribution Notes\", \"Line 1\" };\n"
                        "        return D.BuildFieldMechanismPages(p, c);\n"
                        "    }\n"
                        "    public static D.FieldMechanismEntry SampleEntries() {\n"
                        "        var cyl = new D.DoubleCoilCylinderConfig { StationName = \"S1\" };\n"
                        "        var sv = new D.SingleCoilValveMechanismConfig { StationName = \"S2\", FeedbackSensors = new[] { new D.SensorFeedbackEntry() } };\n"
                        "        var sc = new D.SensorClusterConfig { ClusterName = \"C1\", Sensors = new[] { new D.SensorClusterItem() } };\n"
                        "        var hz = new D.HeaterZoneConfig { ZoneName = \"Z1\" };\n"
                        "        return new D.FieldMechanismEntry { Kind = D.FieldMechanismKind.DoubleCoilCylinder, DoubleCoilCylinder = cyl, SingleCoilValve = sv, SensorCluster = sc, HeaterZone = hz };\n"
                        "    }\n"
                        "}\n",
                        encoding="utf-8",
                    )
                    refs = [out / "EplanApiRuntime.dll"]
                    refs.extend(platform_bin / f"Eplan.EplApi.{name}.dll" for name in ("Baseu", "DataModelu"))
                    check = subprocess.run(
                        [
                            str(CSC), "/nologo", "/target:library", "/langversion:5", "/warn:4", "/warnaserror+",
                            "/codepage:65001", f"/out:{out / 'FieldMechanismContract.dll'}",
                            *(f"/reference:{r}" for r in refs), str(contract),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=45,
                    )
                    self.assertEqual(check.returncode, 0, check.stdout + check.stderr)


if __name__ == "__main__":
    unittest.main()
