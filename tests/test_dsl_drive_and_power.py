"""Offline C# 5 verification and EPLAN 2025/2027 build checks for DriveAndPowerBuilder."""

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
DRIVE_CS = KIT / "EplanSchematicDsl.DriveAndPowerBuilder.cs"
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
        public enum PinPotentialType { Undefined, PE, N }
    }
}

namespace Eplan.EplApi.DataModel.Graphics
{
    public static class TextBase
    {
        public enum JustificationType { TopLeft, TopCenter, TopRight, BottomLeft, BottomRight, BottomCenter, MiddleRight }
    }

    public class PropertyPlacement
    {
        public AnyPropertyId DisplayedProperty;
        public PointD Location;
        public double Height;
        public TextBase.JustificationType Justification;
        public bool IsVisible = true;
        public bool IsDocked;
        public void Remove() { IsVisible = false; }
    }

    public class Rectangle { public PointD BottomLeft, TopRight; public string Text; }
    public class Text { public string Content; public PointD Location; public double Rotation; }
}

namespace Eplan.EplApi.DataModel.MasterData
{
    public class FunctionDefinition { public string Name; }
    public class SymbolVariant { public string SymbolName; public int VariantNr; }
}

namespace Eplan.EplApi.DataModel
{
    public class CannotAddArticleException : Exception { }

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

        public static class StrandConnector
        {
            public static readonly AnyPropertyId STRANDCONNECTOR_DESCRIPTION = new AnyPropertyId { AsInt = 19071 };
        }
    }

    public class PinBase
    {
        public enum Directions { Up, Down, Left, Right }
        public PointD Location;
        public Directions Direction;
        public Enums.PinPotentialType PinPotential;
        public PinBase(double x, double y, Directions d) { Location = new PointD(x, y); Direction = d; }
    }

    public class FunctionPropertyBag
    {
        public readonly Dictionary<int, string> FUNC_CONNECTIONDESIGNATION = new Dictionary<int, string>();
        public readonly Dictionary<int, string> FUNC_ARTICLE_PARTNR = new Dictionary<int, string>();
        public readonly Dictionary<int, string> FUNC_ARTICLE_VARIANT = new Dictionary<int, string>();
        public readonly Dictionary<int, int> FUNC_ARTICLE_COUNT = new Dictionary<int, int>();
    }

    public class SymbolReference
    {
        private static int nextId;
        public readonly int ObjectIdentifier = ++nextId;
        public string Name;
        public string Symbol;
        public string Library;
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
        public string PartNumber;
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
        public readonly List<G.Rectangle> Warnings = new List<G.Rectangle>();
        public readonly List<G.Text> Labels = new List<G.Text>();
    }

    public class Project
    {
        public readonly List<Page> Pages = new List<Page>();
    }
}

namespace Eplan.EplApi.DataModel.EObjects
{
    public class Terminal : Function { public string KindName; }
    public class TerminalStrip : Function { }
    public class BoxedDevice : Function { public PointD BottomLeft, TopRight; }
    public class Cable : Function { public string CableType; public int WireCount; public string Length; }
    public class InterruptionPoint : SymbolReference { public bool IsStarSource; }
    public class ConnectionDefinitionPoint : Function { }
    public class StrandConnector : SymbolReference
    {
        public class StrandBag { public string STRANDCONNECTOR_DESIGNATION, STRANDCONNECTOR_DESCRIPTION; }
        public readonly StrandBag Properties = new StrandBag();
    }
}

namespace EplanEngineering.Runtime
{
    public static class EplanApiToolkit
    {
        public sealed class Strand
        {
            public double X { get; private set; }
            public string Designation { get; private set; }
            public string Core { get; private set; }
            public Strand(double x, string designation, string core) { X = x; Designation = designation; Core = core; }
        }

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

        public sealed class MotorStarterColumnConfig
        {
            public PointD Origin;
            public string BreakerTag, ContactorTag, StripTag, CableTag, MotorTag;
            public string BreakerPart, ContactorPart, MotorPart, CablePart, CableType, CableLength;
            public string PinEvidence, ProtectionDescription, MotorDescription;
            public string[] Incoming, Terminals, Cores, BreakerPins, MainContactPins;
            public string[] MotorPins = { "U", "V", "W", "PE" };
            public string[] CoilPins = { "A1", "A2" };
            public string CoilCommand, CoilReturn;
            public EplanApiToolkit.CableCoreMap CoreMap = new EplanApiToolkit.CableCoreMap();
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
            if (symbol == "DCP" || symbol == "NWB1CPPO")
            {
                var dir = variant == 0 ? PinBase.Directions.Up : (variant == 2 ? PinBase.Directions.Down :
                    (variant == 1 ? PinBase.Directions.Left : PinBase.Directions.Right));
                createdPins = new[] { new PinBase(0, 0, dir) };
            }
            else if (symbol == "SL3")
            {
                createdPins = new[]
                {
                    new PinBase(0, 4, PinBase.Directions.Up), new PinBase(0, -4, PinBase.Directions.Down),
                    new PinBase(8, 4, PinBase.Directions.Up), new PinBase(8, -4, PinBase.Directions.Down),
                    new PinBase(16, 4, PinBase.Directions.Up), new PinBase(16, -4, PinBase.Directions.Down)
                };
            }
            else
            {
                createdPins = new[] { new PinBase(0, 4, PinBase.Directions.Up), new PinBase(0, -4, PinBase.Directions.Down) };
            }
            var f = new Function
            {
                Name = fullTag, Library = library, Symbol = symbol, Variant = variant, Location = origin,
                Description = description, IsMainFunction = main, PartNumber = partNumber, Pins = createdPins,
                SymbolVariant = new SymbolVariant { SymbolName = symbol, VariantNr = variant }
            };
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
                Name = fullTag, Symbol = "DC", Location = bottomLeft, BottomLeft = bottomLeft, TopRight = topRight,
                Description = description, PartNumber = partNumber, IsMainFunction = true,
                SymbolVariant = new SymbolVariant { SymbolName = "DC" }
            };
            page.AllPlacements.Add(box);
            return box;
        }

        public static G.PropertyPlacement ShowArticlePartNr(SymbolReference symbol, PointD offset, double height = 1.6,
            G.TextBase.JustificationType justification = G.TextBase.JustificationType.TopLeft)
        {
            return EplanApiToolkit.AppendProperty(symbol, Properties.Function.FUNC_ARTICLE_PARTNR, offset, height, justification);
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
                Name = fullTag, Symbol = "FA" + poles, Variant = variant, Location = origin,
                Description = description, PartNumber = partNumber, IsMainFunction = true,
                Pins = pinList.ToArray(), SymbolVariant = new SymbolVariant { SymbolName = "FA" + poles }
            };
            page.AllPlacements.Add(f);
            return f;
        }

        public static Function AddMotor3Phase(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, int variant = 0, string articleVariant = "1")
        {
            var f = new Function
            {
                Name = fullTag, Symbol = "M3_1", Location = origin, Description = description, PartNumber = partNumber,
                IsMainFunction = true, SymbolVariant = new SymbolVariant { SymbolName = "M3_1" },
                Pins = new[]
                {
                    new PinBase(0, 6, PinBase.Directions.Up),
                    new PinBase(8, 6, PinBase.Directions.Up),
                    new PinBase(16, 6, PinBase.Directions.Up),
                    new PinBase(24, 0, PinBase.Directions.Right)
                }
            };
            page.AllPlacements.Add(f);
            return f;
        }

        public static Function AddCoil(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, int variant = 0, string articleVariant = "1")
        { return PlaceDevice(page, fullTag, "IEC_symbol", "K", variant, origin, description, partNumber, main: true); }

        public static Function AddContactNO(Page page, string fullTag, PointD origin,
            string description = null, string[] pins = null, int variant = 0)
        { return PlaceDevice(page, fullTag, "IEC_symbol", "S", variant, origin, description, pins: pins, main: false); }

        public static Function AddContactNC(Page page, string fullTag, PointD origin,
            string description = null, string[] pins = null, int variant = 0)
        { return PlaceDevice(page, fullTag, "IEC_symbol", "O", variant, origin, description, pins: pins, main: false); }

        public static G.Rectangle AddWarningBox(Page page, PointD bottomLeft, PointD topRight, string text, double textHeight = 2.5)
        {
            var rect = new G.Rectangle { BottomLeft = bottomLeft, TopRight = topRight, Text = text };
            page.Warnings.Add(rect);
            return rect;
        }

        public static TerminalStrip AddTerminalStrip(Page page, string fullTag, PointD origin, string description = null)
        {
            var s = new TerminalStrip { Name = fullTag, Symbol = "TDEF", Location = origin, Description = description };
            page.AllPlacements.Add(s);
            return s;
        }

        public static Terminal AddTerminal(Page page, string stripTag, string designation, PointD origin,
            TerminalKind kind = TerminalKind.FeedThrough, bool isMainTerminal = true, string description = null,
            FunctionDefinition functionDefinition = null, string symbol = null, int variant = 0)
        {
            var t = new Terminal
            {
                Name = stripTag + ":" + designation, Symbol = kind == TerminalKind.ProtectiveEarth ? "X2_PE" : "X2_NB",
                Location = origin, Description = description, KindName = kind.ToString(),
                Pins = new[] { new PinBase(0, 2, PinBase.Directions.Up), new PinBase(0, -2, PinBase.Directions.Down) }
            };
            page.AllPlacements.Add(t);
            return t;
        }

        public static ConnectionDefinitionPoint AddWireNumber(Page page, string designation, PointD origin,
            string color = null, bool visible = true, int variant = 0)
        {
            var cdp = new ConnectionDefinitionPoint { Name = designation, Symbol = "CDPNG", Location = origin, Color = color ?? StandardWireColor(designation) };
            cdp.PropertyPlacements.Add(new G.PropertyPlacement { DisplayedProperty = new AnyPropertyId { AsInt = 31011 }, IsVisible = visible });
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
        { return PlaceSymbol(page, "CO", opensRight ? (opensUp ? 1 : 0) : (opensUp ? 2 : 3), origin); }

        public static SymbolReference AddTee(Page page, PointD origin, TeeStem stem)
        {
            string sym = stem == TeeStem.Down ? "TLRU" : (stem == TeeStem.Right ? "TOUR" : (stem == TeeStem.Up ? "TLRO" : "TOUL"));
            return PlaceSymbol(page, sym, 0, origin);
        }

        private static SymbolReference PlaceSymbol(Page page, string symbol, int variant, PointD origin)
        {
            SymbolReference item = symbol == "CDPNG"
                ? (SymbolReference)new ConnectionDefinitionPoint { Symbol = symbol, Variant = variant, Location = origin }
                : new SymbolReference { Symbol = symbol, Variant = variant, Location = origin };
            item.SymbolVariant = new SymbolVariant { SymbolName = symbol, VariantNr = variant };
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
            var ip = new InterruptionPoint { Symbol = sym, Variant = v, Name = name, Location = origin, IsStarSource = star };
            page.AllPlacements.Add(ip);
            return ip;
        }

        public static Cable AddCableDefinition(Page page, string fullTag, PointD start, PointD end, bool main,
            string type = null, string length = null, int wireCount = 0, string description = null,
            string partNumber = null, string articleVariant = "1")
        {
            var c = new Cable
            {
                Name = fullTag, Symbol = "CABDL", Location = start, CableType = type, Length = length,
                WireCount = wireCount, Description = description, PartNumber = partNumber, IsMainFunction = main
            };
            page.AllPlacements.Add(c);
            return c;
        }

        public static Cable AddStrandCable(Page page, string fullTag, double top, double bottom, double trunkX,
            IEnumerable<EplanApiToolkit.Strand> strands, string type, int wireCount, EplanApiToolkit.CableCoreMap cores,
            string partNumber = null, string articleVariant = "1", string length = null, string description = null)
        {
            var ordered = strands.OrderBy(s => s.X).ToArray();
            for (int i = 0; i < ordered.Length; i++)
            {
                string sym = (i == 0 || i == ordered.Length - 1) ? "COST" : "TST";
                var up = new StrandConnector { Symbol = sym, Location = new PointD(ordered[i].X, top), SymbolVariant = new SymbolVariant { SymbolName = sym } };
                up.Properties.STRANDCONNECTOR_DESIGNATION = ordered[i].Designation;
                var dn = new StrandConnector { Symbol = sym, Location = new PointD(ordered[i].X, bottom), SymbolVariant = new SymbolVariant { SymbolName = sym } };
                dn.Properties.STRANDCONNECTOR_DESIGNATION = ordered[i].Designation;
                page.AllPlacements.Add(up);
                page.AllPlacements.Add(dn);
                cores.Add(new ConnectionDefinitionPoint { Name = fullTag }, ordered[i].Core);
            }
            return AddCableDefinition(page, fullTag, new PointD(trunkX - 4, (top + bottom) / 2.0),
                new PointD(trunkX + 4, (top + bottom) / 2.0), true, type, length, wireCount, description, partNumber, articleVariant);
        }

        public static G.Text AddZoneLabel(Page page, string text, PointD anchor, double height = 1.6)
        {
            var t = new G.Text { Content = text, Location = anchor };
            page.Labels.Add(t);
            return t;
        }

        public static CircuitBlockResult AddMotorStarterColumn(Page page, MotorStarterColumnConfig config)
        {
            var r = new CircuitBlockResult();
            r.Functions.Add(AddBreaker(page, config.BreakerTag, config.Origin, 3, config.BreakerPart, config.ProtectionDescription));
            r.Functions.Add(AddMotor3Phase(page, config.MotorTag, new PointD(config.Origin.X, config.Origin.Y - 120), config.MotorDescription, config.MotorPart));
            return r;
        }
    }
}
"""


TEST_DRIVER_CS = r"""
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

public static class DriveAndPowerDriver
{
    private static void Check(bool cond, string message)
    {
        if (!cond) throw new Exception("Assertion failed: " + message);
    }

    private static void Reject(Action action, string reason)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new Exception("Expected ArgumentException for: " + reason);
    }

    private static D.MotorStarterColumnConfig MakeDol(int idx)
    {
        return new D.MotorStarterColumnConfig
        {
            BreakerTag = "=P1+c01-50QF" + idx,
            ContactorTag = "=P1+c01-50KM" + idx,
            StripTag = "=P1+c01-50XT" + idx,
            CableTag = "=P1+c01-50W" + idx,
            MotorTag = "=P1+f01-50M" + idx,
            CableType = "4G1.5",
            ProtectionDescription = "DOL protection " + idx,
            MotorDescription = "Conveyor motor " + idx,
            PinEvidence = "IEC standard",
            Incoming = new[] { "1L1", "1L2", "1L3", "PE" },
            BreakerPins = new[] { "1", "2", "3", "4", "5", "6" },
            MainContactPins = new[] { "1", "2", "3", "4", "5", "6" },
            Terminals = new[] { "1", "2", "3", "PE" },
            Cores = new[] { "1", "2", "3", "GNYE" },
            CoilCommand = "DOL_CMD_" + idx,
            CoilReturn = "0V0101"
        };
    }

    private static D.VfdDriveConfig MakeMd500Vfd(int idx, int extraControls)
    {
        var ctrls = new List<D.VfdControlPin>
        {
            new D.VfdControlPin { Pin = "DI1", SignalNet = "VFD" + idx + "_RUN", Description = "正转运行", Side = D.PinEdgeSide.Top },
            new D.VfdControlPin { Pin = "COM", SignalNet = "0V0102", Description = "数字公共端", Side = D.PinEdgeSide.Top }
        };
        for (int k = 0; k < extraControls; k++)
        {
            ctrls.Add(new D.VfdControlPin
            {
                Pin = "DI" + (k + 2),
                SignalNet = "VFD" + idx + "_AUX" + (k + 2),
                Description = "扩展控制" + (k + 2),
                Side = D.PinEdgeSide.Top
            });
        }
        return new D.VfdDriveConfig
        {
            BottomLeft = new PointD(20, 40),
            TopRight = new PointD(380, 260),
            GridMm = 4,
            PowerSupply = D.DrivePowerSupplyKind.ThreePhase,
            DriveTag = "=P1+c01-5" + idx + "VFD1",
            DriveDescription = "MD500 变频器",
            BreakerTag = "=P1+c01-5" + idx + "QF1",
            PowerIncomingNets = new[] { "1L1", "1L2", "1L3" },
            EarthIncomingNet = "PE",
            PowerInputPins = new[] { "R", "S", "T" },
            InputEarthPin = "PE",
            PowerOutputPins = new[] { "U", "V", "W", "PE" },
            ControlPins = ctrls.ToArray(),
            CableTag = "=P1+c01-5" + idx + "W1",
            CableType = "CY 4G2.5",
            CableCores = new[] { "1", "2", "3", "GNYE" },
            MotorTag = "=P1+f01-5" + idx + "M1",
            MotorDescription = "变频电机 " + idx
        };
    }

    private static D.VfdDriveConfig MakeAcs580Vfd(int idx)
    {
        return new D.VfdDriveConfig
        {
            BottomLeft = new PointD(20, 40),
            TopRight = new PointD(380, 260),
            GridMm = 4,
            PowerSupply = D.DrivePowerSupplyKind.ThreePhase,
            DriveTag = "=P1+c01-5" + idx + "VFD2",
            DriveDescription = "ACS580 变频器",
            BreakerTag = "=P1+c01-5" + idx + "QF2",
            PowerIncomingNets = new[] { "1L1", "1L2", "1L3" },
            EarthIncomingNet = "PE",
            PowerInputPins = new[] { "L1", "L2", "L3" },
            InputEarthPin = "PE",
            PowerOutputPins = new[] { "U", "V", "W", "PE" },
            BrakeResistor = new D.VfdBrakeResistorConfig
            {
                Tag = "=P1+c01-5" + idx + "R1",
                DrivePins = new[] { "R+", "R-" },
                ResistorPins = new[] { "1", "2" }
            },
            ControlPins = new[]
            {
                new D.VfdControlPin { Pin = "DI1", SignalNet = "ACS" + idx + "_START", Description = "启动", Side = D.PinEdgeSide.Top },
                new D.VfdControlPin { Pin = "+24V", SignalNet = "24V0102", Description = "辅助电源", Side = D.PinEdgeSide.Top },
                new D.VfdControlPin { Pin = "DCOM", SignalNet = "0V0102", Description = "数字公共端", Side = D.PinEdgeSide.Top },
                new D.VfdControlPin { Pin = "RO1C", SignalNet = "ACS" + idx + "_FLT_C", Description = "故障继电器C", Side = D.PinEdgeSide.Bottom },
                new D.VfdControlPin { Pin = "RO1NO", SignalNet = "ACS" + idx + "_FLT_NO", Description = "故障继电器NO", Side = D.PinEdgeSide.Bottom }
            },
            NetworkPorts = new[]
            {
                new D.DriveNetworkPort { PortPin = "X1", PeerNet = "PN_ACS" + idx + "_P1", Side = D.PinEdgeSide.Bottom }
            },
            CableTag = "=P1+c01-5" + idx + "W2",
            CableType = "CY 4G4",
            CableCores = new[] { "1", "2", "3", "GNYE" },
            MotorTag = "=P1+f01-5" + idx + "M2",
            MotorDescription = "风机电机 " + idx
        };
    }

    private static D.VfdDriveConfig MakeSinglePhase220Vfd(bool withControls)
    {
        return new D.VfdDriveConfig
        {
            BottomLeft = new PointD(20, 40),
            TopRight = new PointD(380, 260),
            GridMm = 4,
            PowerSupply = D.DrivePowerSupplyKind.SinglePhase,
            DriveTag = "=P1+c01-58VFD1",
            DriveDescription = "单相 220V 变频器",
            BreakerTag = "=P1+c01-58QF1",
            PowerIncomingNets = new[] { "1L1", "N" },
            EarthIncomingNet = "PE",
            PowerInputPins = new[] { "L", "N" },
            InputEarthPin = "PE",
            PowerOutputPins = new[] { "U", "V", "W", "PE" },
            ControlPins = withControls ? new[]
            {
                new D.VfdControlPin { Pin = "DI1", SignalNet = "VFD1P_RUN", Side = D.PinEdgeSide.Top },
                new D.VfdControlPin { Pin = "COM", SignalNet = "0V0102", Side = D.PinEdgeSide.Top }
            } : new D.VfdControlPin[0],
            CableTag = "=P1+c01-58W1",
            CableType = "CY 4G1.5",
            CableCores = new[] { "1", "2", "3", "GNYE" },
            MotorTag = "=P1+f01-58M1",
            MotorDescription = "小功率变频电机"
        };
    }

    private static D.StarDeltaStarterConfig MakeStarDelta()
    {
        return new D.StarDeltaStarterConfig
        {
            BottomLeft = new PointD(20, 40),
            TopRight = new PointD(380, 260),
            GridMm = 4,
            BreakerTag = "=P1+c01-54QF1",
            MainContactorTag = "=P1+c01-54KM1",
            DeltaContactorTag = "=P1+c01-54KM2",
            StarContactorTag = "=P1+c01-54KM3",
            TimerTag = "=P1+c01-54KT1",
            StripTag = "=P1+c01-54XT1",
            CableTag = "=P1+c01-54W1",
            CableType = "7G4",
            MotorTag = "=P1+f01-54M1",
            MotorDescription = "液压站主泵 15 kW",
            Incoming = new[] { "1L1", "1L2", "1L3", "PE" },
            MainContactorPins = new[] { "1", "2", "3", "4", "5", "6" },
            DeltaContactorPins = new[] { "1", "2", "3", "4", "5", "6" },
            StarContactorPins = new[] { "1", "2", "3", "4", "5", "6" },
            StartCommandNet = "PUMP_START",
            CoilReturnNet = "0V0101",
            Terminals = new[] { "1", "2", "3", "4", "5", "6", "PE" },
            Cores = new[] { "1", "2", "3", "4", "5", "6", "GNYE" }
        };
    }

    private static D.ReversingStarterConfig MakeReversing(int idx)
    {
        return new D.ReversingStarterConfig
        {
            Origin = new PointD(60, 240),
            GridMm = 4,
            BreakerTag = "=P1+c01-6" + idx + "QF1",
            ForwardContactorTag = "=P1+c01-6" + idx + "KM1",
            ReverseContactorTag = "=P1+c01-6" + idx + "KM2",
            StripTag = "=P1+c01-6" + idx + "XT1",
            CableTag = "=P1+c01-6" + idx + "W1",
            CableType = "4G1.5",
            MotorTag = "=P1+f01-6" + idx + "M1",
            MotorDescription = "双向移栽电机 " + idx,
            Incoming = new[] { "1L1", "1L2", "1L3", "PE" },
            ForwardMainPins = new[] { "1", "2", "3", "4", "5", "6" },
            ReverseMainPins = new[] { "1", "2", "3", "4", "5", "6" },
            ForwardCommandNet = "REV" + idx + "_FWD",
            ReverseCommandNet = "REV" + idx + "_REV",
            CoilReturnNet = "0V0101",
            Terminals = new[] { "1", "2", "3", "PE" },
            Cores = new[] { "1", "2", "3", "GNYE" }
        };
    }

    private static D.ServoDriveConfig MakeServo(int idx, bool withBrake)
    {
        return new D.ServoDriveConfig
        {
            BottomLeft = new PointD(20, 40),
            TopRight = new PointD(380, 260),
            GridMm = 4,
            PowerSupply = D.DrivePowerSupplyKind.ThreePhase,
            DriveTag = "=P1+c01-5" + (5 + idx) + "SD1",
            DriveDescription = "伺服驱动 轴" + idx,
            BreakerTag = "=P1+c01-5" + (5 + idx) + "QF1",
            PowerIncomingNets = new[] { "1L1", "1L2", "1L3" },
            EarthIncomingNet = "PE",
            PowerInputPins = new[] { "L1", "L2", "L3" },
            InputEarthPin = "PE",
            ControlPowerNets = new[] { "24V0103", "0V0103" },
            ControlPowerPins = new[] { "24V", "0V" },
            MotorOutputPins = new[] { "U", "V", "W", "PE" },
            MotorTag = "=P1+f01-5" + (5 + idx) + "M1",
            MotorDescription = "伺服电机 轴" + idx,
            PowerCableTag = "=P1+c01-5" + (5 + idx) + "W1",
            PowerCableType = withBrake ? "6G1.5" : "4G1.5",
            PowerCableCores = withBrake
                ? new[] { "BR+", "BR-", "U", "V", "W", "GNYE" }
                : new[] { "U", "V", "W", "GNYE" },
            Brake = withBrake ? new D.ServoBrakeConfig
            {
                RelayTag = "=P1+c01-5" + (5 + idx) + "KA1",
                DriveBrakeCommandPins = new[] { "BK+", "BK-" },
                BrakeSupplyNet = "24V0104",
                BrakeReturnNet = "0V0104",
                MotorBrakePins = new[] { "5", "6" },
                CompositePowerCable = true
            } : null,
            Encoder = new D.ServoEncoderConfig
            {
                CableTag = "=P1+c01-5" + (5 + idx) + "W2",
                CableType = "ENC 4x2x0.25",
                DrivePins = new[] { "E1", "E2", "E3", "E4" },
                MotorEncoderPins = new[] { "1", "2", "3", "4" },
                CoreIds = new[] { "5V", "0V", "SD+", "SD-" },
                UseStrandHarness = true
            },
            Sto = new D.ServoStoConfig
            {
                Channel1Pin = "STO1",
                Channel1Net = "STO_CH1",
                Channel2Pin = "STO2",
                Channel2Net = "STO_CH2",
                CommonPins = new[] { "STO_COM" },
                CommonNets = new[] { "0V_STO" },
                Side = D.PinEdgeSide.Top
            },
            NetworkPorts = new[]
            {
                new D.DriveNetworkPort { PortPin = "P1", PeerNet = "ECAT_IN_" + idx, Side = D.PinEdgeSide.Bottom },
                new D.DriveNetworkPort { PortPin = "P2", PeerNet = "ECAT_OUT_" + idx, Side = D.PinEdgeSide.Bottom }
            }
        };
    }

    private static D.MainAcInletConfig MakeInlet5Wire(bool withSpd)
    {
        return new D.MainAcInletConfig
        {
            BottomLeft = new PointD(20, 40),
            TopRight = new PointD(380, 260),
            GridMm = 4,
            System = D.AcInletSystem.ThreePhaseFiveWire,
            UpstreamTag = "=P1+f01-10X1",
            UpstreamPins = new[] { "L1", "L2", "L3", "N", "PE" },
            CableTag = "=P1+c01-10W1",
            CableType = "5G6",
            CableLength = "5",
            CableCores = new[] { "BN", "BK", "GY", "BU", "GNYE" },
            StripTag = "=P1+c01-10XT1",
            Terminals = new[] { "L1", "L2", "L3", "N", "PE" },
            BreakerTag = "=P1+c01-10QF1",
            OutgoingNets = new[] { "1L1", "1L2", "1L3", "N", "PE" },
            StarSourceNets = new[] { "1L1", "PE" },
            Spd = withSpd ? new D.MainAcSpdConfig
            {
                Tag = "=P1+c01-10F1",
                InputPins = new[] { "L1", "L2", "L3", "N" },
                EarthPin = "PE",
                BackupBreakerTag = "=P1+c01-10QF2",
                BackupBreakerPoles = 3
            } : null
        };
    }

    private static D.MainAcInletConfig MakeInlet3Wire()
    {
        return new D.MainAcInletConfig
        {
            BottomLeft = new PointD(20, 40),
            TopRight = new PointD(380, 260),
            GridMm = 4,
            System = D.AcInletSystem.SinglePhaseThreeWire,
            UpstreamTag = "=P1+f01-10X1",
            UpstreamPins = new[] { "L", "N", "PE" },
            CableTag = "=P1+c01-10W1",
            CableType = "3G2.5",
            CableLength = "3",
            CableCores = new[] { "BN", "BU", "GNYE" },
            StripTag = "=P1+c01-10XT1",
            Terminals = new[] { "L", "N", "PE" },
            BreakerTag = "=P1+c01-10QF1",
            OutgoingNets = new[] { "1L1", "N", "PE" },
            StarSourceNets = new[] { "1L1", "N", "PE" }
        };
    }

    private static D.AcFeederCombConfig MakeFeederComb(int branchCount)
    {
        var branches = new List<D.AcFeederBranch>();
        for (int i = 0; i < branchCount; i++)
        {
            int mod = i % 3;
            if (mod == 0)
            {
                branches.Add(new D.AcFeederBranch
                {
                    BreakerTag = "=P1+c01-12QF" + (i + 1),
                    Poles = 3,
                    Description = "动力支路 " + (i + 1),
                    SourceNets = new[] { "1L1", "1L2", "1L3" },
                    OutgoingNets = new[] { (i + 2) + "L1", (i + 2) + "L2", (i + 2) + "L3" },
                    IncludePe = true,
                    PeSourceNet = "PE",
                    PeOutgoingNet = "PE"
                });
            }
            else if (mod == 1)
            {
                branches.Add(new D.AcFeederBranch
                {
                    BreakerTag = "=P1+c01-12QF" + (i + 1),
                    Poles = 2,
                    Description = "24V电源 " + (i + 1),
                    SourceNets = new[] { "1L1", "N" },
                    OutgoingNets = new[] { (i + 2) + "L1", (i + 2) + "N" }
                });
            }
            else
            {
                branches.Add(new D.AcFeederBranch
                {
                    BreakerTag = "=P1+c01-12QF" + (i + 1),
                    Poles = 1,
                    Description = "照明插座 " + (i + 1),
                    SourceNets = new[] { "1L2" },
                    OutgoingNets = new[] { (i + 2) + "L2" },
                    IncludeNeutralBypass = true,
                    NeutralSourceNet = "N",
                    NeutralOutgoingNet = (i + 2) + "N"
                });
            }
        }
        return new D.AcFeederCombConfig
        {
            BottomLeft = new PointD(20, 40),
            TopRight = new PointD(380, 260),
            GridMm = 4,
            BusNets = new[] { "1L1", "1L2", "1L3", "N", "PE" },
            Branches = branches.ToArray(),
            Plant = "P1",
            Location = "c01",
            StartPageCounter = 12
        };
    }

    public static int Main(string[] args)
    {
        var json = new JavaScriptSerializer();
        string cmd = args[0];
        if (cmd == "pagination")
        {
            // 4 DOL + 2 VFD + 1 StarDelta + 2 Servo (interleaved input order!)
            var entries = new[]
            {
                new D.DriveBatchEntry { Kind = D.DriveKind.DirectOnLine, Label = "DOL-1", DirectOnLine = MakeDol(1) },
                new D.DriveBatchEntry { Kind = D.DriveKind.Vfd, Label = "VFD-1", Vfd = MakeMd500Vfd(1, 0) },
                new D.DriveBatchEntry { Kind = D.DriveKind.DirectOnLine, Label = "DOL-2", DirectOnLine = MakeDol(2) },
                new D.DriveBatchEntry { Kind = D.DriveKind.StarDelta, Label = "SD-1", StarDelta = MakeStarDelta() },
                new D.DriveBatchEntry { Kind = D.DriveKind.DirectOnLine, Label = "DOL-3", DirectOnLine = MakeDol(3) },
                new D.DriveBatchEntry { Kind = D.DriveKind.Servo, Label = "SRV-1", Servo = MakeServo(1, true) },
                new D.DriveBatchEntry { Kind = D.DriveKind.Vfd, Label = "VFD-2", Vfd = MakeAcs580Vfd(2) },
                new D.DriveBatchEntry { Kind = D.DriveKind.DirectOnLine, Label = "DOL-4", DirectOnLine = MakeDol(4) },
                new D.DriveBatchEntry { Kind = D.DriveKind.Servo, Label = "SRV-2", Servo = MakeServo(2, false) }
            };
            var batch = new D.DriveBatchConfig
            {
                Plant = "P1", Location = "c01", StartPageCounter = 50, PageStep = 1,
                BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260), GridMm = 4,
                GroupByKind = true, Entries = entries
            };
            var plan = D.PlanDrivePagination(batch);
            var project = new Project();
            var built = D.BuildDrivePages(project, batch);
            Check(built.Pages.Count == plan.Length, "built page count");
            Check(built.Blocks.Count == 9, "built block count");

            // Also verify Reversing max 2 per page (3 reversing -> 2 pages: 2 + 1)
            var revBatch = new D.DriveBatchConfig
            {
                Plant = "P1", Location = "c01", StartPageCounter = 60, PageStep = 1,
                BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260), GridMm = 4,
                Entries = new[]
                {
                    new D.DriveBatchEntry { Kind = D.DriveKind.Reversing, Label = "REV-1", Reversing = MakeReversing(1) },
                    new D.DriveBatchEntry { Kind = D.DriveKind.Reversing, Label = "REV-2", Reversing = MakeReversing(2) },
                    new D.DriveBatchEntry { Kind = D.DriveKind.Reversing, Label = "REV-3", Reversing = MakeReversing(3) }
                }
            };
            var revPlan = D.PlanDrivePagination(revBatch);
            var revBuilt = D.BuildDrivePages(new Project(), revBatch);
            Check(revPlan.Length == 2 && revPlan[0].Slots.Length == 2 && revPlan[1].Slots.Length == 1, "reversing 2+1");
            Check(revBuilt.Blocks.Count == 3, "reversing blocks");

            // Sequential mode (GroupByKind = false)
            var seqBatch = new D.DriveBatchConfig
            {
                BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260), GridMm = 4,
                StartPageCounter = 50, GroupByKind = false,
                Entries = new[]
                {
                    new D.DriveBatchEntry { Kind = D.DriveKind.DirectOnLine, Label = "A" },
                    new D.DriveBatchEntry { Kind = D.DriveKind.Vfd, Label = "B" },
                    new D.DriveBatchEntry { Kind = D.DriveKind.DirectOnLine, Label = "C" },
                    new D.DriveBatchEntry { Kind = D.DriveKind.DirectOnLine, Label = "D" }
                }
            };
            var seqPlan = D.PlanDrivePagination(seqBatch);
            Check(seqPlan.Length == 3 && seqPlan[0].Slots.Length == 1 && seqPlan[1].Kind == D.DriveKind.Vfd && seqPlan[2].Slots.Length == 2, "sequential grouping");

            // Invalid pagination configs
            Reject(() => D.PlanDrivePagination(new D.DriveBatchConfig { BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260), Entries = new D.DriveBatchEntry[0] }), "empty entries");
            Reject(() => D.PlanDrivePagination(new D.DriveBatchConfig { BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260), MaxDirectOnLinePerPage = 4, Entries = new[] { new D.DriveBatchEntry { Kind = D.DriveKind.DirectOnLine } } }), "DOL > 3");
            Reject(() => D.PlanDrivePagination(new D.DriveBatchConfig { BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260), MaxReversingPerPage = 3, Entries = new[] { new D.DriveBatchEntry { Kind = D.DriveKind.Reversing } } }), "Reversing > 2");
            Reject(() => D.PlanDrivePagination(new D.DriveBatchConfig { BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260), Entries = new[] { new D.DriveBatchEntry { Kind = D.DriveKind.Vfd, Servo = MakeServo(1, false) } } }), "kind mismatch");

            var summary = plan.Select(p => new
            {
                counter = p.CounterText,
                kind = p.Kind.ToString(),
                slots = p.Slots.Length,
                labels = p.Slots.Select(s => s.Entry.Label).ToArray(),
                columnXs = p.ColumnXs
            }).ToArray();
            Console.WriteLine(json.Serialize(new { pages = summary, revPageSlots = revPlan.Select(p => p.Slots.Length).ToArray() }));
            return 0;
        }

        if (cmd == "vfd-servo-box")
        {
            var singleBare = D.ComputeVfdBoxLayout(MakeSinglePhase220Vfd(false));
            var single2Ctrl = D.ComputeVfdBoxLayout(MakeSinglePhase220Vfd(true));
            var md500Base = D.ComputeVfdBoxLayout(MakeMd500Vfd(1, 0));
            var md500Expanded = D.ComputeVfdBoxLayout(MakeMd500Vfd(1, 3));
            var acs580 = D.ComputeVfdBoxLayout(MakeAcs580Vfd(2));

            // Add 3-pin brake resistor (PB/+/-) to MD500 and verify expansion
            var md500BrakeCfg = MakeMd500Vfd(3, 0);
            md500BrakeCfg.BrakeResistor = new D.VfdBrakeResistorConfig
            {
                Tag = "=P1+c01-53R1",
                DrivePins = new[] { "PB", "+", "-" },
                ResistorPins = new[] { "1", "2", "3" }
            };
            var md500Brake = D.ComputeVfdBoxLayout(md500BrakeCfg);

            // Also execute recording placements for MD500, ACS580, SinglePhase220V, and Servo (with & without brake)
            var proj = new Project();
            var rMd = D.AddVfdDrivePage(D.CreatePage(proj, "P1", "c01", "51", "MD500"), md500BrakeCfg);
            Check(rMd.Cables.Count == 1 && rMd.Ports.ContainsKey("vfd.in:R") && rMd.Ports.ContainsKey("vfd.brake:PB"), "MD500 placement");
            var bottomVfdPins = rMd.Functions.Where(f => f.Symbol == "DCP" && f.Variant == 2).ToArray();
            Check(bottomVfdPins.Length >= 4, "VFD must place bottom output DCP pins");
            foreach (var bp in bottomVfdPins)
            {
                var lbl = bp.PropertyPlacements.SingleOrDefault(p => p.IsVisible && p.DisplayedProperty.AsInt == 20022);
                Check(lbl != null && lbl.Location.Y >= bp.Pins[0].Location.Y + 5.8 &&
                      lbl.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.BottomCenter,
                    "Bottom VFD DCP pin label must sit cleanly above the 5 mm DCP circle inside the box");
            }
            var rAcs = D.AddVfdDrivePage(D.CreatePage(proj, "P1", "c01", "52", "ACS580"), MakeAcs580Vfd(2));
            Check(rAcs.Ports.ContainsKey("vfd.in:L1") && rAcs.Ports.ContainsKey("ctrl:+24V") && rAcs.Ports.ContainsKey("vfd.net.bot:X1"), "ACS580 placement");
            var r1p = D.AddVfdDrivePage(D.CreatePage(proj, "P1", "c01", "53", "1P220V"), MakeSinglePhase220Vfd(true));
            Check(r1p.Ports.ContainsKey("vfd.in:L") && r1p.Ports.ContainsKey("vfd.in:N"), "1P VFD placement");

            var srvNoBrake = D.ComputeServoBoxLayout(MakeServo(1, false));
            var srvWithBrake = D.ComputeServoBoxLayout(MakeServo(2, true));
            var rSrv = D.AddServoDrivePage(D.CreatePage(proj, "P1", "c01", "55", "Servo"), MakeServo(1, true));
            Check(rSrv.Ports.ContainsKey("servo.sto:STO1") && rSrv.Ports.ContainsKey("servo.sto:STO2") &&
                  rSrv.Ports.ContainsKey("servo.enc.drv:E1") && rSrv.Ports.ContainsKey("motor.brake:0") &&
                  rSrv.Cables.Count == 2, "Servo composite power + encoder harness");

            // Invalid VFD & Servo checks
            var badVfd = MakeMd500Vfd(9, 0);
            badVfd.PowerInputPins = new[] { "R", "S" };
            Reject(() => D.ComputeVfdBoxLayout(badVfd), "3-phase VFD with 2 input pins");

            var badVfdPe = MakeSinglePhase220Vfd(false);
            badVfdPe.PowerIncomingNets = new[] { "1L1", "PE" };
            Reject(() => D.ComputeVfdBoxLayout(badVfdPe), "PE in VFD live incoming net");

            var narrowVfd = MakeAcs580Vfd(9);
            narrowVfd.TopRight = new PointD(100, 260);
            Reject(() => D.ComputeVfdBoxLayout(narrowVfd), "VFD wider than frame");

            var badSto = MakeServo(9, false);
            badSto.Sto.Channel2Net = badSto.Sto.Channel1Net;
            Reject(() => D.ComputeServoBoxLayout(badSto), "merged STO channels");

            Console.WriteLine(json.Serialize(new
            {
                singleBareWidth = singleBare.BoxWidth,
                single2CtrlWidth = single2Ctrl.BoxWidth,
                md500BaseWidth = md500Base.BoxWidth,
                md500ExpandedWidth = md500Expanded.BoxWidth,
                md500BrakeWidth = md500Brake.BoxWidth,
                md500BrakePinCount = md500Brake.TopBrakePinXs.Length,
                acs580Width = acs580.BoxWidth,
                srvNoBrakeWidth = srvNoBrake.BoxWidth,
                srvWithBrakeWidth = srvWithBrake.BoxWidth
            }));
            return 0;
        }

        if (cmd == "inlet-and-feeder")
        {
            var proj = new Project();

            // 5-wire inlet with SPD
            var in5 = MakeInlet5Wire(true);
            D.ValidateMainAcInletConfig(in5);
            var p5 = D.CreatePage(proj, "P1", "c01", "10", "5-wire inlet");
            var res5 = D.AddMainAcInlet(p5, in5);
            Check(res5.Terminals.Count == 5, "5-wire terminals");
            Check(res5.Terminals[4].KindName == "ProtectiveEarth", "5th terminal is PE");
            Check(res5.Interruptions.Count == 5, "5 outgoing interruptions");
            Check(res5.Interruptions.Count(ip => ip.IsStarSource) == 2, "2 star sources (1L1, PE)");
            Check(p5.Warnings.Count == 1, "warning box created");
            Check(res5.Functions.Any(f => f.Symbol == "FA3"), "FA3 main breaker");
            Check(res5.Ports.ContainsKey("spd:PE") && res5.Ports.ContainsKey("spd:L1"), "SPD placed");

            // 3-wire inlet (default FA2 and explicit FA1)
            var in3 = MakeInlet3Wire();
            D.ValidateMainAcInletConfig(in3);
            var p3 = D.CreatePage(proj, "P1", "c01", "11", "3-wire inlet");
            var res3 = D.AddMainAcInlet(p3, in3);
            Check(res3.Terminals.Count == 3, "3-wire terminals");
            Check(res3.Terminals[2].KindName == "ProtectiveEarth", "3rd terminal is PE");
            Check(res3.Interruptions.Count(ip => ip.IsStarSource) == 3, "3 star sources");
            Check(res3.Functions.Any(f => f.Symbol == "FA2"), "FA2 main breaker");

            var in3SinglePole = MakeInlet3Wire();
            in3SinglePole.BreakerPoles = 1;
            D.ValidateMainAcInletConfig(in3SinglePole);

            // Invalid MainAcInletConfig rejections
            var bad5Poles = MakeInlet5Wire(false); bad5Poles.BreakerPoles = 2;
            Reject(() => D.ValidateMainAcInletConfig(bad5Poles), "5-wire with 2P breaker");
            var bad3Poles = MakeInlet3Wire(); bad3Poles.BreakerPoles = 3;
            Reject(() => D.ValidateMainAcInletConfig(bad3Poles), "3-wire with 3P breaker");
            var bad5Count = MakeInlet5Wire(false); bad5Count.OutgoingNets = new[] { "1L1", "N", "PE" };
            Reject(() => D.ValidateMainAcInletConfig(bad5Count), "5-wire with 3 outgoing nets");
            var bad3Pe = MakeInlet3Wire(); bad3Pe.OutgoingNets = new[] { "PE", "1L1", "N" };
            Reject(() => D.ValidateMainAcInletConfig(bad3Pe), "PE not last in 3-wire");
            var badStar = MakeInlet5Wire(false); badStar.StarSourceNets = new[] { "UNKNOWN" };
            Reject(() => D.ValidateMainAcInletConfig(badStar), "unknown star source net");
            var badSpdPe = MakeInlet5Wire(true); badSpdPe.Spd.InputPins = new[] { "L1", "PE" };
            Reject(() => D.ValidateMainAcInletConfig(badSpdPe), "PE in SPD input pins");

            // AC Feeder Comb mixed 3P/2P/1P + auto pagination across multiple pages
            var feeder8 = MakeFeederComb(8);
            D.ValidateAcFeederCombConfig(feeder8);
            var feederPlan = D.PlanAcFeederPagination(feeder8);
            Check(feederPlan.Length >= 2, "8 mixed branches should split across >=2 pages");
            Check(feederPlan.Sum(p => p.Branches.Length) == 8, "all 8 branches planned");
            var feederBuilt = D.BuildAcFeederPages(proj, feeder8);
            Check(feederBuilt.Pages.Count == feederPlan.Length, "built feeder page count");

            // Invalid AC Feeder Comb rejections
            var badFeederPe = MakeFeederComb(2); badFeederPe.Branches[0].SourceNets[0] = "PE";
            Reject(() => D.ValidateAcFeederCombConfig(badFeederPe), "PE switched by feeder breaker");
            var badFeederMissing = MakeFeederComb(2); badFeederMissing.Branches[0].SourceNets[0] = "9L1";
            Reject(() => D.ValidateAcFeederCombConfig(badFeederMissing), "SourceNet missing from BusNets");
            var badFeederDupTag = MakeFeederComb(2); badFeederDupTag.Branches[1].BreakerTag = badFeederDupTag.Branches[0].BreakerTag;
            Reject(() => D.ValidateAcFeederCombConfig(badFeederDupTag), "duplicate feeder breaker tag");
            var badFeederPoles = MakeFeederComb(1); badFeederPoles.Branches[0].Poles = 4;
            Reject(() => D.ValidateAcFeederCombConfig(badFeederPoles), "4-pole breaker unsupported");
            var badFeederMismatch = MakeFeederComb(1); badFeederMismatch.Branches[0].OutgoingNets = new[] { "2L1" };
            Reject(() => D.ValidateAcFeederCombConfig(badFeederMismatch), "OutgoingNets length != Poles");

            // Reversing & Star-Delta validation rejections
            var badRev = MakeReversing(1); badRev.ForwardInterlockPins = new[] { "A1", "A2" };
            Reject(() => D.ValidateReversingStarterConfig(badRev), "reversing coil/interlock pin collision");
            var badSd = MakeStarDelta(); badSd.Terminals = new[] { "1", "2", "3", "PE" };
            Reject(() => D.ValidateStarDeltaStarterConfig(badSd), "star-delta needs 7 terminals");

            Console.WriteLine(json.Serialize(new
            {
                inlet5Terminals = res5.Terminals.Count,
                inlet3Terminals = res3.Terminals.Count,
                feederPages = feederPlan.Length,
                feederBranchesPerPage = feederPlan.Select(p => p.Branches.Length).ToArray(),
                feederCounters = feederPlan.Select(p => p.CounterText).ToArray()
            }));
            return 0;
        }

        if (cmd == "starters-and-servo-modes")
        {
            var proj = new Project();

            // Reversing starter placement: check both contactors, both NC interlocks, 4 terminals, 1 strand cable
            var revCfg = MakeReversing(1);
            var pRev = D.CreatePage(proj, "P1", "c01", "60", "Reversing");
            var rRev = D.AddReversingStarterColumn(pRev, revCfg);
            Check(rRev.Terminals.Count == 4, "reversing 4 terminals");
            Check(rRev.Cables.Count == 1, "reversing 1 strand cable");
            Check(rRev.Functions.Count(f => f.Symbol == "SL3") == 2, "2x SL3 main contactors");
            Check(rRev.Functions.Count(f => f.Symbol == "O") == 2, "2x NC electrical interlocks");
            Check(rRev.Functions.Count(f => f.Symbol == "K") == 2, "2x contactor coils");

            // Star-Delta starter placement: check 3x SL3, 1x timer + 3x contactor coils, 7 terminals, 7-core strand cable
            var sdCfg = MakeStarDelta();
            var pSd = D.CreatePage(proj, "P1", "c01", "62", "Star-Delta");
            var rSd = D.AddStarDeltaStarter(pSd, sdCfg);
            Check(rSd.Terminals.Count == 7, "star-delta 7 terminals");
            Check(rSd.Cables.Count == 1 && rSd.Cables[0].WireCount == 7, "star-delta 7-core strand cable");
            Check(rSd.Functions.Count(f => f.Symbol == "SL3") == 3, "3x SL3 (KM_M, KM_D, KM_Y)");
            Check(rSd.Functions.Count(f => f.Symbol == "K") == 4, "4x coils (KM_M, KT, KM_Y, KM_D)");
            Check(rSd.Functions.Count(f => f.Symbol == "O") == 3, "3x NC contacts (KT star + 2x mutual interlock)");
            Check(rSd.Functions.Count(f => f.Symbol == "S") == 1, "1x NO contact (KT delta)");

            // Single-phase 220V servo with separate brake cable and non-strand dedicated encoder CABDL
            var srv1p = MakeServo(3, true);
            srv1p.PowerSupply = D.DrivePowerSupplyKind.SinglePhase;
            srv1p.PowerIncomingNets = new[] { "1L1", "N" };
            srv1p.PowerInputPins = new[] { "L", "N" };
            srv1p.Brake.CompositePowerCable = false;
            srv1p.Brake.DriveBrakeCommandPins = null;
            srv1p.Brake.CoilCommandNet = "SRV3_BRK_CMD";
            srv1p.Brake.CoilReturnNet = "0V0104";
            srv1p.Brake.BrakeCableTag = "=P1+c01-58W3";
            srv1p.Brake.BrakeCableType = "2x0.75";
            srv1p.Brake.BrakeCableCores = new[] { "1", "2" };
            srv1p.PowerCableType = "4G1.5";
            srv1p.PowerCableCores = new[] { "U", "V", "W", "GNYE" };
            srv1p.Encoder.UseStrandHarness = false;

            var pSrv1p = D.CreatePage(proj, "P1", "c01", "58", "Servo 1P");
            var rSrv1p = D.AddServoDrivePage(pSrv1p, srv1p);
            Check(rSrv1p.Functions.Any(f => f.Symbol == "FA2"), "1P servo uses FA2");
            Check(rSrv1p.Cables.Count == 3, "1P servo separate power + brake + encoder cables");

            Console.WriteLine(json.Serialize(new
            {
                revSl3 = rRev.Functions.Count(f => f.Symbol == "SL3"),
                revInterlocks = rRev.Functions.Count(f => f.Symbol == "O"),
                sdSl3 = rSd.Functions.Count(f => f.Symbol == "SL3"),
                sdTerminals = rSd.Terminals.Count,
                srv1pCables = rSrv1p.Cables.Count
            }));
            return 0;
        }

        throw new ArgumentException("Unknown command: " + cmd);
    }
}
"""


class DriveAndPowerContractTests(unittest.TestCase):
    def test_csharp5_syntax_and_private_core_encapsulation(self):
        code = DRIVE_CS.read_text(encoding="utf-8-sig")
        self.assertIsNone(re.search(r'(?:^|[\s(=,+\[?:])\$@?"', code), "C# 6 string interpolation is forbidden under /langversion:5")
        self.assertNotIn("?.", code, "C# 6 null-conditional operator is forbidden under /langversion:5")
        self.assertIsNone(re.search(r"\bnameof\s*\(", code), "C# 6 nameof is forbidden under /langversion:5")
        self.assertIsNone(re.search(r"\bout\s+var\b", code), "C# 7 out var is forbidden under /langversion:5")
        self.assertIn("private static class DrivePowerCore", code)

        # Ensure no stray top-level private static methods exist outside DrivePowerCore.
        before_core = code[:code.index("private static class DrivePowerCore")]
        self.assertIsNone(
            re.search(r"^\s{8}private\s+static\s+(?!class\s+DrivePowerCore\b)", before_core, re.M),
            "All private helpers must be encapsulated inside private static class DrivePowerCore",
        )

        # Ensure brand-specific model or terminal designations are never hardcoded in production DSL.
        for forbidden in ("MD500", "ACS580", "G120", "SV660", '"DI1"', '"COM"', '"PB"', '"R+"', '"R-"', '"CN1"', '"CN2"'):
            self.assertNotIn(forbidden, code, f"Brand-specific identifier must not be hardcoded: {forbidden}")

        # Verify all required public types and entrypoints are declared.
        for symbol in (
            "MainAcInletConfig", "AddMainAcInlet", "StarSourceNets",
            "AcFeederBranch", "AcFeederCombConfig", "AddAcFeederComb", "BuildAcFeederPages",
            "VfdControlPin", "VfdDriveConfig", "AddVfdDrivePage", "ComputeVfdBoxLayout",
            "ServoDriveConfig", "AddServoDrivePage", "ComputeServoBoxLayout",
            "ReversingStarterConfig", "AddReversingStarterColumn",
            "StarDeltaStarterConfig", "AddStarDeltaStarter",
            "DriveBatchEntry", "DriveBatchConfig", "PlannedDrivePage",
            "PlanDrivePagination", "BuildDrivePages",
        ):
            self.assertIn(symbol, code, f"Missing required public API symbol: {symbol}")


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class DriveAndPowerCompiledTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.workdir = Path(tmp.name)
        stubs_cs = cls.workdir / "Stubs.cs"
        driver_cs = cls.workdir / "Driver.cs"
        cls.exe = cls.workdir / "DriveAndPowerSmoke.exe"
        stubs_cs.write_text(EPLAN_RECORDING_STUBS, encoding="utf-8")
        driver_cs.write_text(TEST_DRIVER_CS, encoding="utf-8")
        cmd = [
            str(CSC), "/nologo", "/codepage:65001", "/langversion:5", "/warn:4", "/warnaserror+",
            "/reference:System.Web.Extensions.dll", "/target:exe", f"/out:{cls.exe}",
            str(stubs_cs), str(LAYOUT_CS), str(DRIVE_CS), str(driver_cs),
        ]
        result = subprocess.run(cmd, capture_output=True, text=True, errors="replace", timeout=60)
        if result.returncode != 0:
            raise AssertionError(f"Offline C# 5 compilation failed:\n{result.stdout}\n{result.stderr}")

    def run_driver(self, command):
        res = subprocess.run([str(self.exe), command], capture_output=True, text=True, errors="replace", timeout=30)
        self.assertEqual(res.returncode, 0, res.stdout + res.stderr)
        return json.loads(res.stdout)

    def test_plan_drive_pagination_mixed_4dol_2vfd_1stardelta_2servo(self):
        data = self.run_driver("pagination")
        pages = data["pages"]
        self.assertEqual(len(pages), 7)
        self.assertEqual([p["counter"] for p in pages], ["50", "51", "52", "53", "54", "55", "56"])
        self.assertEqual(
            [(p["kind"], p["slots"]) for p in pages],
            [
                ("DirectOnLine", 3),
                ("DirectOnLine", 1),
                ("Vfd", 1),
                ("Vfd", 1),
                ("StarDelta", 1),
                ("Servo", 1),
                ("Servo", 1),
            ],
        )
        # Verify DOL 3-column AutoColumns coordinates are strictly ascending, equal-pitch, grid-snapped.
        dol3_xs = pages[0]["columnXs"]
        self.assertEqual(len(dol3_xs), 3)
        self.assertTrue(dol3_xs[0] < dol3_xs[1] < dol3_xs[2])
        self.assertAlmostEqual(dol3_xs[1] - dol3_xs[0], dol3_xs[2] - dol3_xs[1], places=6)
        self.assertGreaterEqual(dol3_xs[1] - dol3_xs[0], 80.0)
        self.assertLessEqual(dol3_xs[1] - dol3_xs[0], 124.0)
        for page in pages:
            for x in page["columnXs"]:
                self.assertEqual(x % 4, 0, f"Column X {x} must lie on 4 mm grid")
        self.assertEqual(data["revPageSlots"], [2, 1])

    def test_vfd_elastic_box_width_md500_acs580_and_single_phase_220v(self):
        data = self.run_driver("vfd-servo-box")
        self.assertEqual(data["singleBareWidth"] % 4, 0)
        self.assertEqual(data["single2CtrlWidth"] % 4, 0)
        self.assertEqual(data["md500BaseWidth"] % 4, 0)
        self.assertEqual(data["md500ExpandedWidth"] % 4, 0)
        self.assertEqual(data["acs580Width"] % 4, 0)

        # Single-phase 220V (L/N + PE + 2 controls) is narrower than 3-phase MD500 (R/S/T + PE + 2 controls).
        self.assertLess(data["singleBareWidth"], data["single2CtrlWidth"])
        self.assertLess(data["single2CtrlWidth"], data["md500BaseWidth"])
        # Adding 3 extra control pins expands MD500 box width by 3 * 12 mm = 36 mm.
        self.assertEqual(data["md500ExpandedWidth"] - data["md500BaseWidth"], 36)
        # Adding 3-pin braking resistor (PB/+/-) expands MD500 box width and yields 3 top brake pins.
        self.assertGreater(data["md500BrakeWidth"], data["md500BaseWidth"])
        self.assertEqual(data["md500BrakePinCount"], 3)
        # ACS580 (L1/L2/L3 + brake + 3 top controls + 2 bottom controls + RJ45) expands strictly wider than base MD500.
        self.assertGreater(data["acs580Width"], data["md500BaseWidth"])
        # Servo with brake command pins expands wider than servo without brake command pins.
        self.assertGreater(data["srvWithBrakeWidth"], data["srvNoBrakeWidth"])

    def test_main_ac_inlet_5wire_3wire_and_ac_feeder_comb_validation(self):
        data = self.run_driver("inlet-and-feeder")
        self.assertEqual(data["inlet5Terminals"], 5)
        self.assertEqual(data["inlet3Terminals"], 3)
        self.assertGreaterEqual(data["feederPages"], 2)
        self.assertEqual(sum(data["feederBranchesPerPage"]), 8)
        self.assertEqual(data["feederCounters"][0], "12")

    def test_reversing_star_delta_and_single_phase_servo_modes(self):
        data = self.run_driver("starters-and-servo-modes")
        self.assertEqual(data["revSl3"], 2)
        self.assertEqual(data["revInterlocks"], 2)
        self.assertEqual(data["sdSl3"], 3)
        self.assertEqual(data["sdTerminals"], 7)
        self.assertEqual(data["srv1pCables"], 3)


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and .NET Framework C# 5 compiler")
class ApiKitDriveBuildTests(unittest.TestCase):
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

                    # Compile a strict C# 5 consumer binding every newly added public method signature.
                    contract = out / "DriveContract.cs"
                    contract.write_text(
                        "using Eplan.EplApi.DataModel;\n"
                        "using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
                        "public static class DriveContract {\n"
                        "    public static D.CircuitBlockResult Inlet(Page p, D.MainAcInletConfig c) { return D.AddMainAcInlet(p, c); }\n"
                        "    public static D.CircuitBlockResult Feeder(Page p, D.AcFeederCombConfig c) { return D.AddAcFeederComb(p, c); }\n"
                        "    public static D.AcFeederPagesResult FeederPages(Project prj, D.AcFeederCombConfig c) { return D.BuildAcFeederPages(prj, c); }\n"
                        "    public static D.DriveBoxGeometry VfdBox(D.VfdDriveConfig c) { return D.ComputeVfdBoxLayout(c); }\n"
                        "    public static D.CircuitBlockResult Vfd(Page p, D.VfdDriveConfig c) { return D.AddVfdDrivePage(p, c); }\n"
                        "    public static D.DriveBoxGeometry ServoBox(D.ServoDriveConfig c) { return D.ComputeServoBoxLayout(c); }\n"
                        "    public static D.CircuitBlockResult Servo(Page p, D.ServoDriveConfig c) { return D.AddServoDrivePage(p, c); }\n"
                        "    public static D.CircuitBlockResult Rev(Page p, D.ReversingStarterConfig c) { return D.AddReversingStarterColumn(p, c); }\n"
                        "    public static D.CircuitBlockResult YD(Page p, D.StarDeltaStarterConfig c) { return D.AddStarDeltaStarter(p, c); }\n"
                        "    public static D.PlannedDrivePage[] Plan(D.DriveBatchConfig c) { return D.PlanDrivePagination(c); }\n"
                        "    public static D.DriveBatchBuildResult Build(Project prj, D.DriveBatchConfig c) { return D.BuildDrivePages(prj, c); }\n"
                        "}\n",
                        encoding="utf-8",
                    )
                    refs = [out / "EplanApiRuntime.dll"]
                    refs.extend(platform_bin / f"Eplan.EplApi.{name}.dll" for name in ("Baseu", "DataModelu"))
                    check = subprocess.run(
                        [
                            str(CSC), "/nologo", "/target:library", "/langversion:5", "/warn:4", "/warnaserror+",
                            "/codepage:65001", f"/out:{out / 'DriveContract.dll'}",
                            *(f"/reference:{r}" for r in refs), str(contract),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=45,
                    )
                    self.assertEqual(check.returncode, 0, check.stdout + check.stderr)


if __name__ == "__main__":
    unittest.main()
