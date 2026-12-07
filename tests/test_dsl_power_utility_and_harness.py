"""Offline C# 5 verification and EPLAN 2025/2027 build checks for PowerUtilityAndHarnessBuilder."""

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
BUILDER_CS = KIT / "EplanSchematicDsl.PowerUtilityAndHarnessBuilder.cs"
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
    public static class TextBase
    {
        public enum JustificationType
        {
            TopLeft, TopCenter, TopRight, BottomLeft, BottomRight, BottomCenter, MiddleRight
        }
    }

    public class PropertyPlacement
    {
        public AnyPropertyId DisplayedProperty;
        public PointD Location;
        public double Height;
        public double Rotation;
        public TextBase.JustificationType Justification;
        public bool IsVisible = true;
        public bool IsDocked;
        public void Remove() { IsVisible = false; }
    }

    public class Text
    {
        public string Content;
        public PointD Location;
        public double Rotation;
        public double Height;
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
            public static readonly AnyPropertyId FUNC_PINORTERMINALNUMBER = new AnyPropertyId { AsInt = 20030 };
        }

        public static class StrandConnector
        {
            public static readonly AnyPropertyId STRANDCONNECTOR_DESIGNATION = new AnyPropertyId { AsInt = 19070 };
            public static readonly AnyPropertyId STRANDCONNECTOR_DESCRIPTION = new AnyPropertyId { AsInt = 19071 };
            public static readonly AnyPropertyId STRANDCONNECTOR_DATA_AUTOMATIC = new AnyPropertyId { AsInt = 19072 };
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
        public bool IsValid = true;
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
        public void Remove() { IsValid = false; }
    }

    public class Function : SymbolReference
    {
        public PinBase[] Pins = new PinBase[0];
        public bool IsMainFunction;
        public string PartNumber;
        public readonly List<string> AttachedParts = new List<string>();
        public readonly FunctionPropertyBag Properties = new FunctionPropertyBag();

        public void AddArticleReference(string part, string variant, int count)
        {
            if (String.IsNullOrWhiteSpace(PartNumber)) PartNumber = part;
            AttachedParts.Add(part);
            int slot = AttachedParts.Count;
            Properties.FUNC_ARTICLE_PARTNR[slot] = part;
            Properties.FUNC_ARTICLE_VARIANT[slot] = variant;
            Properties.FUNC_ARTICLE_COUNT[slot] = count;
        }
    }

    public class Page
    {
        public Project Project;
        public string Plant, Location, Counter, Title, Frame;
        public readonly List<SymbolReference> AllPlacements = new List<SymbolReference>();
        public readonly List<G.Text> Labels = new List<G.Text>();
        public readonly List<Tuple<string, string, string, string, string>> FinalizedStrips =
            new List<Tuple<string, string, string, string, string>>();
        public int PowerCombCallCount;
        public EplanEngineering.Runtime.EplanSchematicDsl.Power24VCombConfig LastCombConfig;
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
        public class StrandBag
        {
            public string STRANDCONNECTOR_DESIGNATION;
            public string STRANDCONNECTOR_DESCRIPTION;
        }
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
            public Strand(double x, string designation, string core)
            {
                X = x;
                Designation = designation;
                Core = core;
            }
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
            var p = new G.PropertyPlacement
            {
                DisplayedProperty = prop,
                Location = offset,
                Height = height,
                Justification = align,
                IsVisible = true
            };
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

        public sealed class PowerCombBranch
        {
            public int Number;
            public string ReturnTerminal, PositiveTerminal, Destination;
            public bool Spare;
            public int ReturnTargets = 1, PositiveTargets = 1;
        }

        public enum PowerCombLayoutStyle { R05Industrial = 0, ClassicMirror = 1 }

        public sealed class Power24VCombConfig
        {
            public PointD BottomLeft, TopRight;
            public double GridMm = 4;
            public int Group = 1;
            public string NetPrefix;
            public bool AllowZeroSpareBranches;
            public string InputBlockLabel = "TB1";
            public string OutputBlockLabel = "TB2";
            public PowerCombLayoutStyle LayoutStyle = PowerCombLayoutStyle.R05Industrial;
            public string AcBreakerTag, SupplyTag, DcBreakerTag, StripTag;
            public string AcBreakerPart, SupplyPart, DcBreakerPart;
            public string SupplyMacroPath;
            public int SupplyMacroVariant = 0;
            public string[] AcNetworks, AcSupplyPins;
            public string[] AcBreakerPins, DcBreakerPins;
            public string EarthNetwork, EarthPin, ReturnPin, PositivePin;
            public bool ClassII;
            public string PinEvidence, Note;
            public string ReturnColor = "BU", PositiveColor = "BU";
            public string WireCrossSection = "1.5mm²";
            public string[] NoteLines;
            public string ReturnGroupCaption, PositiveGroupCaption;
            public PowerCombBranch[] Branches;
        }

        public static bool StubBadIecPinGeometry;

        private static bool IsWideCjkChar(char ch)
        {
            return (ch >= '\u4E00' && ch <= '\u9FFF') || (ch >= '\u3400' && ch <= '\u4DBF') ||
                   (ch >= '\u3000' && ch <= '\u303F') || (ch >= '\uFF00' && ch <= '\uFFEF');
        }

        internal static double EstimateTextWidthMm(string text, double heightMm)
        {
            if (String.IsNullOrEmpty(text) || !(heightMm > 0)) return 0.0;
            double maxW = 0.0;
            foreach (string rawLine in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                double lineW = 0.0;
                for (int i = 0; i < rawLine.Length; i++)
                    lineW += (IsWideCjkChar(rawLine[i]) ? 1.45 : 0.78) * heightMm;
                if (lineW > maxW) maxW = lineW;
            }
            return maxW;
        }

        internal static double FitTextHeightMm(string text, double maxWidthMm, double preferredHeightMm, double minHeightMm = 1.2)
        {
            if (!(preferredHeightMm > 0)) return minHeightMm > 0 ? minHeightMm : 1.2;
            double floor = minHeightMm > 0 ? Math.Min(minHeightMm, preferredHeightMm) : 1.0;
            if (String.IsNullOrWhiteSpace(text) || !(maxWidthMm > 0)) return preferredHeightMm;
            double w = EstimateTextWidthMm(text, preferredHeightMm);
            if (w <= maxWidthMm || w <= 0) return preferredHeightMm;
            return Math.Max(floor, Math.Min(preferredHeightMm, preferredHeightMm * (maxWidthMm / w)));
        }

        public static Page CreatePage(Project project, string plant, string location, string counter, string title,
            DocumentTypeManager.DocumentType type = DocumentTypeManager.DocumentType.Circuit,
            string frame = null, double scale = 1)
        {
            var page = new Page
            {
                Project = project, Plant = plant, Location = location,
                Counter = counter, Title = title, Frame = frame
            };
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
                var dir = variant == 0 ? PinBase.Directions.Up : (variant == 2 ? PinBase.Directions.Down :
                    (variant == 1 ? PinBase.Directions.Left : PinBase.Directions.Right));
                createdPins = new[] { new PinBase(0, 0, dir) };
            }
            else if (symbol == "T")
            {
                createdPins = StubBadIecPinGeometry
                    ? new[] { new PinBase(0, 8, PinBase.Directions.Left), new PinBase(16, 8, PinBase.Directions.Right), new PinBase(0, -8, PinBase.Directions.Left), new PinBase(16, -8, PinBase.Directions.Right) }
                    : new[]
                    {
                        new PinBase(0, 8, PinBase.Directions.Up), new PinBase(16, 8, PinBase.Directions.Up),
                        new PinBase(0, -8, PinBase.Directions.Down), new PinBase(16, -8, PinBase.Directions.Down)
                    };
            }
            else if (symbol == "XU")
            {
                createdPins = StubBadIecPinGeometry
                    ? new[] { new PinBase(0, 4, PinBase.Directions.Left), new PinBase(8, 4, PinBase.Directions.Right), new PinBase(16, 4, PinBase.Directions.Down) }
                    : new[]
                    {
                        new PinBase(0, 4, PinBase.Directions.Up),
                        new PinBase(8, 4, PinBase.Directions.Up),
                        new PinBase(16, 4, PinBase.Directions.Up)
                    };
            }
            else if (symbol == "M1_1")
            {
                createdPins = StubBadIecPinGeometry
                    ? new[] { new PinBase(0, 4, PinBase.Directions.Left), new PinBase(0, -4, PinBase.Directions.Right), new PinBase(8, 0, PinBase.Directions.Right) }
                    : new[]
                    {
                        new PinBase(0, 4, PinBase.Directions.Up),
                        new PinBase(0, -4, PinBase.Directions.Down),
                        new PinBase(8, 0, PinBase.Directions.Up)
                    };
            }
            else if (symbol == "M1" || symbol == "H" || symbol == "R")
            {
                createdPins = StubBadIecPinGeometry
                    ? new[] { new PinBase(0, 4, PinBase.Directions.Left), new PinBase(0, -4, PinBase.Directions.Right) }
                    : new[]
                    {
                        new PinBase(0, 4, PinBase.Directions.Up),
                        new PinBase(0, -4, PinBase.Directions.Down)
                    };
            }
            else if (symbol == "S" || symbol == "O")
            {
                createdPins = new[]
                {
                    new PinBase(0, 4, PinBase.Directions.Up),
                    new PinBase(0, -4, PinBase.Directions.Down)
                };
            }
            else
            {
                throw new ArgumentException("Unknown stub symbol: " + symbol);
            }

            if (pins != null && pins.Length != createdPins.Length)
                throw new ArgumentException("Pin count mismatch for symbol " + symbol);

            var f = new Function
            {
                Name = fullTag, Library = library, Symbol = symbol, Variant = variant, Location = origin,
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
                Name = fullTag, Symbol = "DC", Location = bottomLeft, BottomLeft = bottomLeft, TopRight = topRight,
                Description = description, IsMainFunction = true,
                SymbolVariant = new SymbolVariant { SymbolName = "DC" }
            };
            if (!String.IsNullOrWhiteSpace(partNumber))
                box.AddArticleReference(partNumber, articleVariant, 1);
            page.AllPlacements.Add(box);
            return box;
        }

        public static Function AddBreaker(Page page, string fullTag, PointD origin, int poles,
            string partNumber = null, string description = null, string[] pins = null, int variant = 0,
            string articleVariant = "1", bool pendingArticle = false)
        {
            if (poles < 1 || poles > 3) throw new ArgumentOutOfRangeException("poles");
            double pitch = poles == 2 ? 16 : 8;
            var pinList = new List<PinBase>();
            for (int i = 0; i < poles; i++)
            {
                pinList.Add(new PinBase(i * pitch, 4, PinBase.Directions.Up));
                pinList.Add(new PinBase(i * pitch, -4, PinBase.Directions.Down));
            }
            var f = new Function
            {
                Name = fullTag, Library = "IEC_symbol", Symbol = "FA" + poles, Variant = variant, Location = origin,
                Description = description, IsMainFunction = true, Pins = pinList.ToArray(),
                SymbolVariant = new SymbolVariant { SymbolName = "FA" + poles, VariantNr = variant }
            };
            if (!String.IsNullOrWhiteSpace(partNumber))
                f.AddArticleReference(partNumber, articleVariant, 1);
            page.AllPlacements.Add(f);
            return f;
        }

        public static void ArrangeLeftLabels(Function function, double left = -4, double top = 4,
            double spacing = 2.8, double height = 1.6) { }
        internal static void MarkPending(Function function, string description, PointD offset, double height = 1.6) { }

        public static Terminal AddTerminal(Page page, string stripTag, string designation, PointD origin,
            TerminalKind kind = TerminalKind.FeedThrough, bool isMainTerminal = true, string description = null,
            FunctionDefinition functionDefinition = null, string symbol = null, int variant = 0)
        {
            var pins = new[]
            {
                new PinBase(0, 2, PinBase.Directions.Up),
                new PinBase(0, -2, PinBase.Directions.Down)
            };
            if (kind == TerminalKind.ProtectiveEarth)
            {
                pins[0].PinPotential = Enums.PinPotentialType.PE;
                pins[1].PinPotential = Enums.PinPotentialType.PE;
            }
            else if (kind == TerminalKind.Neutral)
            {
                pins[0].PinPotential = Enums.PinPotentialType.N;
                pins[1].PinPotential = Enums.PinPotentialType.N;
            }
            var t = new Terminal
            {
                Name = stripTag + ":" + designation,
                Symbol = kind == TerminalKind.ProtectiveEarth ? "X2_PE" : "X2_NB",
                Location = origin, Description = description, KindName = kind.ToString(),
                Pins = pins,
                SymbolVariant = new SymbolVariant { SymbolName = kind == TerminalKind.ProtectiveEarth ? "X2_PE" : "X2_NB" }
            };
            page.AllPlacements.Add(t);
            return t;
        }

        public static TerminalStrip FinalizeTerminalStrip(Page page, string stripTag, IEnumerable<Terminal> terminals,
            string feedPart, string neutralPart, string earthPart, string stripDescription)
        {
            var list = terminals.ToArray();
            if (list.Length == 0) throw new ArgumentException("Empty terminal strip");
            var strip = new TerminalStrip
            {
                Name = stripTag, Symbol = "TDEF", Location = new PointD(list[0].Location.X - 3, list[0].Location.Y),
                Description = stripDescription,
                SymbolVariant = new SymbolVariant { SymbolName = "TDEF" }
            };
            page.AllPlacements.Add(strip);
            page.FinalizedStrips.Add(Tuple.Create(stripTag, feedPart ?? "", neutralPart ?? "", earthPart ?? "", stripDescription ?? ""));
            return strip;
        }

        public static CircuitBlockResult AddPower24VComb(Page page, Power24VCombConfig config)
        {
            page.PowerCombCallCount++;
            page.LastCombConfig = config;
            var res = new CircuitBlockResult();
            res.Functions.Add(AddDeviceBox(page, config.SupplyTag, new PointD(100, 180), new PointD(140, 200),
                "AC / 24 V DC", config.SupplyPart));
            string grp = config.Group.ToString("00", CultureInfo.InvariantCulture);
            for (int i = 0; i < config.Branches.Length; i++)
            {
                var b = config.Branches[i];
                string suf = grp + b.Number.ToString("00", CultureInfo.InvariantCulture);
                var tRet = AddTerminal(page, config.StripTag, b.ReturnTerminal, new PointD(60 + i * 8, 120), description: b.Destination);
                var tPos = AddTerminal(page, config.StripTag, b.PositiveTerminal, new PointD(180 + i * 8, 120), description: b.Destination);
                res.Terminals.Add(tRet);
                res.Terminals.Add(tPos);
                if (!b.Spare)
                {
                    res.Interruptions.Add(AddInterruptionDown(page, "0V" + suf, new PointD(60 + i * 8, 60), b.ReturnTargets > 1));
                    res.Interruptions.Add(AddInterruptionDown(page, "24V" + suf, new PointD(180 + i * 8, 60), b.PositiveTargets > 1));
                }
            }
            return res;
        }

        public static ConnectionDefinitionPoint AddWireNumber(Page page, string designation, PointD origin,
            string color = null, bool visible = true, int variant = 0)
        {
            var cdp = new ConnectionDefinitionPoint
            {
                Name = designation, Symbol = "CDPNG", Location = origin,
                Color = color ?? StandardWireColor(designation),
                SymbolVariant = new SymbolVariant { SymbolName = "CDPNG", VariantNr = variant }
            };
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
        {
            return PlaceSymbol(page, "CO", opensRight ? (opensUp ? 1 : 0) : (opensUp ? 2 : 3), origin);
        }

        public static SymbolReference AddTee(Page page, PointD origin, TeeStem stem)
        {
            string sym = stem == TeeStem.Down ? "TLRU" : (stem == TeeStem.Right ? "TOUR" : (stem == TeeStem.Up ? "TLRO" : "TOUL"));
            return PlaceSymbol(page, sym, 0, origin);
        }

        private static SymbolReference PlaceSymbol(Page page, string symbol, int variant, PointD origin)
        {
            var item = new SymbolReference
            {
                Symbol = symbol, Variant = variant, Location = origin,
                SymbolVariant = new SymbolVariant { SymbolName = symbol, VariantNr = variant }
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
            var ip = new InterruptionPoint
            {
                Symbol = sym, Variant = v, Name = name, Location = origin, IsStarSource = star,
                SymbolVariant = new SymbolVariant { SymbolName = sym, VariantNr = v }
            };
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
                WireCount = wireCount, Description = description, IsMainFunction = main,
                SymbolVariant = new SymbolVariant { SymbolName = "CABDL" }
            };
            if (main && !String.IsNullOrWhiteSpace(partNumber))
                c.AddArticleReference(partNumber, articleVariant, 1);
            page.AllPlacements.Add(c);
            return c;
        }

        public static Cable AddStrandCable(Page page, string fullTag, double top, double bottom, double trunkX,
            IEnumerable<EplanApiToolkit.Strand> strands, string type, int wireCount, EplanApiToolkit.CableCoreMap cores,
            string partNumber = null, string articleVariant = "1", string length = null, string description = null)
        {
            var ordered = strands.OrderBy(s => s.X).ToArray();
            if (ordered.Length < 2 || trunkX <= ordered[0].X || trunkX >= ordered[ordered.Length - 1].X ||
                ordered.Any(s => Math.Abs(s.X - trunkX) < 0.001) || top <= bottom)
                throw new ArgumentException("Invalid native strand geometry");
            for (int i = 0; i < ordered.Length; i++)
            {
                bool first = i == 0;
                bool last = i == ordered.Length - 1;
                string sym = first || last ? "COST" : "TST";
                var up = new StrandConnector
                {
                    Symbol = sym, Variant = last ? 4 : 0, Location = new PointD(ordered[i].X, top),
                    SymbolVariant = new SymbolVariant { SymbolName = sym, VariantNr = last ? 4 : 0 }
                };
                up.Properties.STRANDCONNECTOR_DESIGNATION = ordered[i].Designation;
                var dn = new StrandConnector
                {
                    Symbol = sym, Variant = first ? 6 : 2, Location = new PointD(ordered[i].X, bottom),
                    SymbolVariant = new SymbolVariant { SymbolName = sym, VariantNr = first ? 6 : 2 }
                };
                dn.Properties.STRANDCONNECTOR_DESIGNATION = ordered[i].Designation;
                page.AllPlacements.Add(up);
                page.AllPlacements.Add(dn);
                cores.Add(new ConnectionDefinitionPoint { Name = fullTag, Location = new PointD(ordered[i].X, top + 6) },
                    ordered[i].Core);
            }
            page.AllPlacements.Add(new SymbolReference
            {
                Symbol = "TS", Variant = 0, Location = new PointD(trunkX, top),
                SymbolVariant = new SymbolVariant { SymbolName = "TS", VariantNr = 0 }
            });
            page.AllPlacements.Add(new SymbolReference
            {
                Symbol = "TS", Variant = 2, Location = new PointD(trunkX, bottom),
                SymbolVariant = new SymbolVariant { SymbolName = "TS", VariantNr = 2 }
            });
            return AddCableDefinition(page, fullTag, new PointD(trunkX - 4, (top + bottom) / 2.0),
                new PointD(trunkX + 4, (top + bottom) / 2.0), true, type, length, wireCount, description, partNumber, articleVariant);
        }

        public static G.Text AddZoneLabel(Page page, string text, PointD anchor, double height = 1.6)
        {
            var t = new G.Text { Content = text, Location = anchor, Height = height };
            page.Labels.Add(t);
            return t;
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

public static class PowerUtilityHarnessDriver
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

    private static D.Power24VCombConfig MakeComb(string cab, int group, int pageTag, string stripSuffix)
    {
        string prefix = "=P1+" + cab + "-" + pageTag.ToString(CultureInfo.InvariantCulture);
        return new D.Power24VCombConfig
        {
            Group = group,
            AcBreakerTag = prefix + "QF1",
            SupplyTag = prefix + "PS1",
            DcBreakerTag = prefix + "QF2",
            StripTag = prefix + "XT" + stripSuffix,
            AcNetworks = new[] { "1L1", "N" },
            AcSupplyPins = new[] { "L", "N" },
            EarthNetwork = "PE",
            EarthPin = "PE",
            ReturnPin = "-",
            PositivePin = "+",
            PinEvidence = "Manufacturer datasheet",
            Note = "24V DC Group " + group,
            Branches = new[]
            {
                new D.PowerCombBranch { Number = 1, ReturnTerminal = "1", PositiveTerminal = "11", Destination = "PLC CPU", PositiveTargets = 1, ReturnTargets = 1 },
                new D.PowerCombBranch { Number = 2, ReturnTerminal = "2", PositiveTerminal = "12", Destination = "Safety Relay", PositiveTargets = 1, ReturnTargets = 1 },
                new D.PowerCombBranch { Number = 3, ReturnTerminal = "3", PositiveTerminal = "13", Destination = "Field Box Distribution", PositiveTargets = 1, ReturnTargets = 1 },
                new D.PowerCombBranch { Number = 4, ReturnTerminal = "4", PositiveTerminal = "14", Spare = true }
            }
        };
    }

    private static D.CabinetUtilityConfig MakeFullUtility()
    {
        return new D.CabinetUtilityConfig
        {
            BottomLeft = new PointD(20, 40),
            TopRight = new PointD(380, 260),
            GridMm = 4,
            IncomingPhaseNet = "1L1",
            IncomingNeutralNet = "N",
            EarthNet = "PE",
            MainBreakerTag = "=P1+c01-15QF1",
            MainBreakerPart = "CAT.MCB.2P10A",
            MainBreakerPoles = 2,
            StripTag = "=P1+c01-15XT1",
            FeedTerminalPart = "CAT.TERM.FEED",
            NeutralTerminalPart = "CAT.TERM.N",
            EarthTerminalPart = "CAT.TERM.PE",
            HasTransformer = true,
            TransformerTag = "=P1+c01-15TC1",
            TransformerPart = "CAT.TX.400_230",
            TransformerDescription = "400V/230V 控制变压器",
            PrimaryPins = new[] { "0", "400" },
            SecondaryPins = new[] { "0S", "230S" },
            PrimaryFeedNets = new[] { "1L1", "1L2" },
            HasCabinetLight = true,
            LightBreakerTag = "=P1+c01-15QF2",
            LightBreakerPart = "CAT.MCB.1P6A",
            DoorSwitchTag = "=P1+c01-15SQ1",
            DoorSwitchPart = "CAT.DOORSW",
            DoorSwitchPins = new[] { "11", "12" },
            LightTag = "=P1+c01-15EL1",
            LightPart = "CAT.LED.230V",
            LightPins = new[] { "L", "N" },
            LightDescription = "柜内LED照明灯",
            HasServiceSocket = true,
            SocketBreakerTag = "=P1+c01-15QF3",
            SocketBreakerPart = "CAT.MCB.2P10A",
            SocketBreakerPoles = 2,
            SocketTag = "=P1+c01-15XS1",
            SocketPart = "CAT.SOCKET.DIN",
            SocketPins = new[] { "L", "N", "PE" },
            SocketDescription = "柜内五孔维护插座",
            HasCoolingFan = true,
            FanBreakerTag = "=P1+c01-15QF4",
            FanBreakerPart = "CAT.MCB.1P6A",
            FanThermostatTag = "=P1+c01-15WK1",
            FanThermostatPart = "CAT.THERMO.NO",
            FanThermostatPins = new[] { "1", "2" },
            FanTag = "=P1+c01-15FJ1",
            FanPart = "CAT.FAN.230V",
            FanPins = new[] { "L", "N", "PE" },
            FanDescription = "柜顶散热风扇",
            HasCabinetHeater = true,
            HeaterBreakerTag = "=P1+c01-15QF5",
            HeaterBreakerPart = "CAT.MCB.1P6A",
            HeaterThermostatTag = "=P1+c01-15WK2",
            HeaterThermostatPart = "CAT.THERMO.NC",
            HeaterThermostatPins = new[] { "11", "12" },
            HeaterTag = "=P1+c01-15JR1",
            HeaterPart = "CAT.HEATER.100W",
            HeaterPins = new[] { "1", "2" },
            HeaterDescription = "防凝露加热器",
            PinEvidence = "IEC 60617 & component datasheets"
        };
    }

    private static D.MultiPinHarnessConfig MakeSixPinAviationHarness(bool includeShield, bool withShieldStrand)
    {
        var strands = new List<D.HarnessStrandSpec>
        {
            new D.HarnessStrandSpec { SourcePin = "1", TargetPin = "A", SignalName = "+24V", CoreId = "1", CoreColor = "BN", WireCrossSection = "0.5" },
            new D.HarnessStrandSpec { SourcePin = "2", TargetPin = "B", SignalName = "0V", CoreId = "2", CoreColor = "BU", WireCrossSection = "0.5" },
            new D.HarnessStrandSpec { SourcePin = "3", TargetPin = "C", SignalName = "TX+", CoreId = "3", CoreColor = "WH", WireCrossSection = "0.25" },
            new D.HarnessStrandSpec { SourcePin = "4", TargetPin = "D", SignalName = "TX-", CoreId = "4", CoreColor = "GN", WireCrossSection = "0.25" },
            new D.HarnessStrandSpec { SourcePin = "5", TargetPin = "E", SignalName = "PE", CoreId = "GNYE", CoreColor = "GNYE", WireCrossSection = "0.5", IsProtectiveEarth = true }
        };
        if (withShieldStrand)
        {
            strands.Add(new D.HarnessStrandSpec
            {
                SourcePin = "6", TargetPin = "F", SignalName = "SH", CoreId = "SH", IsShield = true
            });
        }
        else
        {
            strands.Add(new D.HarnessStrandSpec
            {
                SourcePin = "6", TargetPin = "F", SignalName = "RX+", CoreId = "6", CoreColor = "YE", WireCrossSection = "0.25"
            });
        }

        return new D.MultiPinHarnessConfig
        {
            BottomLeft = new PointD(20, 40),
            TopRight = new PointD(380, 260),
            GridMm = 4,
            SourceDeviceTag = "=P1+c01-220U1",
            SourceDevicePart = "CAT.CTRL.UNIT",
            SourceDeviceDescription = "柜内控制单元",
            SourceConnectorTag = "XS1",
            SourceConnectorPart = "CAT.PLUG.6P.F",
            TargetDeviceTag = "=P1+f01-220B1",
            TargetDevicePart = "CAT.FIELD.HEAD",
            TargetDeviceDescription = "现场测量头",
            TargetConnectorTag = "XP1",
            TargetConnectorPart = "CAT.PLUG.6P.M",
            CableTag = "=P1+c01-220W1",
            CableType = "LIYCY 6x0.5",
            CableLength = "5",
            CablePartNumber = "CAT.HARNESS.6P5M",
            CableDescription = "6针航插预制线束",
            IncludeShield = includeShield,
            ShieldEarthNet = "PE",
            PinEvidence = "Connector pinout table Rev.1",
            Strands = strands.ToArray()
        };
    }

    public static int Main(string[] args)
    {
        var json = new JavaScriptSerializer();
        string cmd = args.Length > 0 ? args[0] : "";

        if (cmd == "three-level-net")
        {
            string l1Pos = D.FormatThreeLevelDcNet(true, 1, 0);
            string l1Neg = D.FormatThreeLevelDcNet(false, 1, 0);
            string l2Pos = D.FormatThreeLevelDcNet(true, 1, 3);
            string l2Neg = D.FormatThreeLevelDcNet(false, 2, 12);
            string l3Pos = D.FormatThreeLevelDcNet(true, 1, 3, 1);
            string l3Neg = D.FormatThreeLevelDcNet(false, 1, 3, 1);
            string l3Max = D.FormatThreeLevelDcNet(true, 99, 99, 99);

            Check(l1Pos == "24V01", "L1 pos");
            Check(l1Neg == "0V01", "L1 neg");
            Check(l2Pos == "24V0103", "L2 pos");
            Check(l2Neg == "0V0212", "L2 neg");
            Check(l3Pos == "24V010301", "L3 pos");
            Check(l3Neg == "0V010301", "L3 neg");
            Check(l3Max == "24V999999", "L3 max");

            Reject(() => D.FormatThreeLevelDcNet(true, 0, 1), "group 0");
            Reject(() => D.FormatThreeLevelDcNet(true, 100, 1), "group 100");
            Reject(() => D.FormatThreeLevelDcNet(true, 1, -1), "branch -1");
            Reject(() => D.FormatThreeLevelDcNet(true, 1, 100), "branch 100");
            Reject(() => D.FormatThreeLevelDcNet(true, 1, 1, -1), "subBranch -1");
            Reject(() => D.FormatThreeLevelDcNet(true, 1, 1, 100), "subBranch 100");
            Reject(() => D.FormatThreeLevelDcNet(true, 1, 0, 1), "subBranch without branch");

            Console.WriteLine(json.Serialize(new
            {
                l1Pos = l1Pos, l1Neg = l1Neg, l2Pos = l2Pos, l2Neg = l2Neg,
                l3Pos = l3Pos, l3Neg = l3Neg, l3Max = l3Max
            }));
            return 0;
        }

        if (cmd == "power-tree")
        {
            var proj = new Project();
            var tree = new D.Power24VTreeConfig
            {
                Plant = "P1",
                Frame = "STANDARD_IEC_A4_LANDSCAPE",
                StartPageNumber = 20,
                BottomLeft = new PointD(20, 40),
                TopRight = new PointD(380, 260),
                GridMm = 4,
                Supplies = new[]
                {
                    new D.Power24VSupplyUnitConfig
                    {
                        Location = "c01",
                        Title = "24V 控制电源 1",
                        Group = 1,
                        Comb = MakeComb("c01", 1, 20, "1"),
                        FeedTerminalPart = "CAT.TERM.FEED",
                        StripDescription = "24V01 分配端子排",
                        SubDistributions = new[]
                        {
                            new D.Power24VSubDistributionSpec
                            {
                                ParentBranchNumber = 3,
                                TargetLocation = "b01",
                                SubStripTag = "=P1+b01-20XT1",
                                SubPageTitle = "现场箱 24V0103 三级分配",
                                FeedTerminalPart = "CAT.TERM.FEED",
                                SubBranches = new[]
                                {
                                    new D.Power24VSubBranchSpec { SubNumber = 1, ReturnTerminal = "1", PositiveTerminal = "11", Destination = "视觉相机电源", PositiveTargets = 1, ReturnTargets = 1 },
                                    new D.Power24VSubBranchSpec { SubNumber = 2, ReturnTerminal = "2", PositiveTerminal = "12", Destination = "传感器汇流排", PositiveTargets = 3, ReturnTargets = 3 },
                                    new D.Power24VSubBranchSpec { SubNumber = 3, ReturnTerminal = "3", PositiveTerminal = "13", Spare = true }
                                }
                            }
                        }
                    },
                    new D.Power24VSupplyUnitConfig
                    {
                        Location = "c01",
                        Title = "24V 阀与执行器隔离电源 2",
                        Group = 2,
                        Comb = MakeComb("c01", 2, 21, "1"),
                        FeedTerminalPart = "CAT.TERM.FEED",
                        StripDescription = "24V02 分配端子排"
                    },
                    new D.Power24VSupplyUnitConfig
                    {
                        Location = "c02",
                        Title = "远程柜 24V 电源 1",
                        Group = 1,
                        Comb = MakeComb("c02", 1, 20, "1"),
                        FeedTerminalPart = "CAT.TERM.FEED",
                        StripDescription = "c02 24V01 分配端子排"
                    }
                }
            };

            var res = D.BuildPower24VPages(proj, tree);
            Check(res.Pages.Length == 4, "3 PSUs + 1 sub-distribution = 4 pages");
            Check(res.Blocks.Length == 4, "4 blocks");
            Check(res.TerminalStrips.Length == 4, "4 finalized strips");
            Check(res.Pages[0].Location == "c01" && res.Pages[0].Counter == "20" && res.Pages[0].PowerCombCallCount == 1, "PSU1 page");
            Check(res.Pages[1].Location == "b01" && res.Pages[1].Counter == "20" && res.Pages[1].PowerCombCallCount == 0, "SubDist dedicated page");
            Check(res.Pages[2].Location == "c01" && res.Pages[2].Counter == "21" && res.Pages[2].PowerCombCallCount == 1, "PSU2 page");
            Check(res.Pages[3].Location == "c02" && res.Pages[3].Counter == "20" && res.Pages[3].PowerCombCallCount == 1, "PSU3 page in c02");
            // Multi-cabinet Group=1 auto-qualification: c01 stays unqualified, c02 auto-qualifies "=P1+c02-" preventing global net shorts!
            Check(String.IsNullOrEmpty(res.Pages[0].LastCombConfig.NetPrefix), "First cabinet c01 Group=1 stays unqualified");
            Check(res.Pages[3].LastCombConfig.NetPrefix == "=P1+c02-", "Second cabinet c02 sharing Group=1 auto-qualifies NetPrefix");
            Check(res.AllocatedDesignations.Contains("=P1+c02-24V01") && res.AllocatedDesignations.Contains("=P1+c02-24V0101"),
                "c02 allocated 24V nets qualified with =P1+c02- to prevent cross-cabinet shorts");

            // Negative validation: explicit duplicate (NetPrefix, Group) across two cabinets must be rejected.
            Reject(() => D.ValidatePower24VTreeConfig(new D.Power24VTreeConfig
            {
                Plant = "P1", BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260),
                Supplies = new[]
                {
                    new D.Power24VSupplyUnitConfig { Location = "c01", Title = "PSU1", Group = 1, NetPrefix = "SHARED_", Comb = MakeComb("c01", 1, 20, "1") },
                    new D.Power24VSupplyUnitConfig { Location = "c02", Title = "PSU2", Group = 1, NetPrefix = "SHARED_", Comb = MakeComb("c02", 1, 20, "1") }
                }
            }), "explicit duplicate global (NetPrefix, Group) across cabinets");

            // Check 3rd-level sub-distribution page interruptions and star flags.
            var subPage = res.Pages[1];
            var subIps = subPage.AllPlacements.OfType<InterruptionPoint>().ToArray();
            Check(subIps.Any(ip => ip.Name == "24V0103" && ip.Variant == 1), "Sub page receives 24V0103 up");
            Check(subIps.Any(ip => ip.Name == "0V0103" && ip.Variant == 1), "Sub page receives 0V0103 up");
            Check(subIps.Any(ip => ip.Name == "24V010301" && ip.Variant == 3 && !ip.IsStarSource), "24V010301 point-to-point");
            Check(subIps.Any(ip => ip.Name == "0V010301" && ip.Variant == 3 && !ip.IsStarSource), "0V010301 point-to-point");
            Check(subIps.Any(ip => ip.Name == "24V010302" && ip.Variant == 3 && ip.IsStarSource), "24V010302 star source");
            Check(subIps.Any(ip => ip.Name == "0V010302" && ip.Variant == 3 && ip.IsStarSource), "0V010302 star source");
            Check(!subIps.Any(ip => ip.Name == "24V010303"), "Spare 3rd-level branch omits exit interruption");
            Check(subPage.FinalizedStrips.Count == 1 && subPage.FinalizedStrips[0].Item1 == "=P1+b01-20XT1", "Sub strip finalized");
            Check(res.AllocatedDesignations.Contains("24V010301") && res.AllocatedDesignations.Contains("0V010301"), "L3 designations tracked");

            // Negative validation: duplicate Group in same cabinet.
            Reject(() => D.ValidatePower24VTreeConfig(new D.Power24VTreeConfig
            {
                Plant = "P1", BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260),
                Supplies = new[]
                {
                    new D.Power24VSupplyUnitConfig { Location = "c01", Title = "PSU1", Group = 1, Comb = MakeComb("c01", 1, 20, "1") },
                    new D.Power24VSupplyUnitConfig { Location = "c01", Title = "PSU2", Group = 1, Comb = MakeComb("c01", 1, 21, "2") }
                }
            }), "duplicate group in same cabinet");

            // Negative validation: duplicate PageNumber in same cabinet (violates 1 PSU per page).
            Reject(() => D.ValidatePower24VTreeConfig(new D.Power24VTreeConfig
            {
                Plant = "P1", BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260),
                Supplies = new[]
                {
                    new D.Power24VSupplyUnitConfig { PageNumber = 20, Location = "c01", Title = "PSU1", Group = 1, Comb = MakeComb("c01", 1, 20, "1") },
                    new D.Power24VSupplyUnitConfig { PageNumber = 20, Location = "c01", Title = "PSU2", Group = 2, Comb = MakeComb("c01", 2, 21, "2") }
                }
            }), "duplicate page number in same cabinet");

            // Negative validation: SubDistribution pointing to spare branch 4.
            Reject(() => D.ValidatePower24VTreeConfig(new D.Power24VTreeConfig
            {
                Plant = "P1", BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260),
                Supplies = new[]
                {
                    new D.Power24VSupplyUnitConfig
                    {
                        Location = "c01", Title = "PSU1", Group = 1, Comb = MakeComb("c01", 1, 20, "1"),
                        SubDistributions = new[]
                        {
                            new D.Power24VSubDistributionSpec
                            {
                                ParentBranchNumber = 4, SubStripTag = "=P1+b01-20XT9",
                                SubBranches = new[] { new D.Power24VSubBranchSpec { SubNumber = 1, ReturnTerminal = "1", PositiveTerminal = "2", Destination = "Load" } }
                            }
                        }
                    }
                }
            }), "sub-distribution on spare branch");

            // Negative validation: duplicate SubNumber in SubBranches.
            Reject(() => D.ValidatePower24VTreeConfig(new D.Power24VTreeConfig
            {
                Plant = "P1", BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260),
                Supplies = new[]
                {
                    new D.Power24VSupplyUnitConfig
                    {
                        Location = "c01", Title = "PSU1", Group = 1, Comb = MakeComb("c01", 1, 20, "1"),
                        SubDistributions = new[]
                        {
                            new D.Power24VSubDistributionSpec
                            {
                                ParentBranchNumber = 3, SubStripTag = "=P1+b01-20XT8",
                                SubBranches = new[]
                                {
                                    new D.Power24VSubBranchSpec { SubNumber = 1, ReturnTerminal = "1", PositiveTerminal = "2", Destination = "Load A" },
                                    new D.Power24VSubBranchSpec { SubNumber = 1, ReturnTerminal = "3", PositiveTerminal = "4", Destination = "Load B" }
                                }
                            }
                        }
                    }
                }
            }), "duplicate third-level subNumber");

            // Verify R05 Power24V pass-through fields and optional DcBreakerTag = null.
            var r05Comb = MakeComb("c03", 1, 20, "1");
            r05Comb.DcBreakerTag = null;
            r05Comb.LayoutStyle = D.PowerCombLayoutStyle.R05Industrial;
            r05Comb.SupplyMacroPath = "$(MD_MACROS)\\PSU_24V_10A.ema";
            r05Comb.SupplyMacroVariant = 2;
            r05Comb.WireCrossSection = "2.5mm²";
            r05Comb.NoteLines = new[] { "输入: AC220V 50Hz", "输出: DC24V 10A / 240W" };
            r05Comb.ReturnGroupCaption = "0V01 负极分路";
            r05Comb.PositiveGroupCaption = "24V01 正极分路";
            var r05Res = D.BuildPower24VPages(proj, new D.Power24VTreeConfig
            {
                Plant = "P1",
                BottomLeft = new PointD(20, 40),
                TopRight = new PointD(380, 260),
                Supplies = new[]
                {
                    new D.Power24VSupplyUnitConfig
                    {
                        Location = "c03",
                        Title = "R05 无DC开关 24V电源",
                        Group = 1,
                        Comb = r05Comb
                    }
                }
            });
            Check(r05Res.Pages.Length == 1, "R05 single PSU page built");
            var forwarded = r05Res.Pages[0].LastCombConfig;
            Check(forwarded != null, "LastCombConfig recorded");
            Check(forwarded.DcBreakerTag == null, "Optional DcBreakerTag preserved as null");
            Check(forwarded.LayoutStyle == D.PowerCombLayoutStyle.R05Industrial, "LayoutStyle forwarded");
            Check(forwarded.SupplyMacroPath == "$(MD_MACROS)\\PSU_24V_10A.ema", "SupplyMacroPath forwarded");
            Check(forwarded.SupplyMacroVariant == 2, "SupplyMacroVariant forwarded");
            Check(forwarded.WireCrossSection == "2.5mm²", "WireCrossSection forwarded");
            Check(forwarded.NoteLines != null && forwarded.NoteLines.Length == 2, "NoteLines forwarded");
            Check(forwarded.ReturnGroupCaption == "0V01 负极分路", "ReturnGroupCaption forwarded");
            Check(forwarded.PositiveGroupCaption == "24V01 正极分路", "PositiveGroupCaption forwarded");

            Console.WriteLine(json.Serialize(new
            {
                pageCount = res.Pages.Length,
                pages = res.Pages.Select(p => p.Location + "/" + p.Counter).ToArray(),
                stripCount = res.TerminalStrips.Length,
                subInterruptions = subIps.Select(ip => ip.Name).ToArray(),
                allocatedCount = res.AllocatedDesignations.Length,
                r05ForwardedWireSection = forwarded.WireCrossSection,
                r05OptionalDcBreaker = forwarded.DcBreakerTag == null
            }));
            return 0;
        }

        if (cmd == "cabinet-utility")
        {
            var proj = new Project();
            var fullCfg = MakeFullUtility();
            var page = D.CreatePage(proj, "P1", "c01", "15", "柜内辅助电源");
            var res = D.AddCabinetUtilityPage(page, fullCfg);

            var symbols = res.Functions.Select(f => f.Symbol).ToArray();
            Check(symbols.Contains("FA2"), "Main breaker & 2P socket breaker use FA2");
            Check(symbols.Contains("FA1"), "1P branch breakers use FA1");
            Check(symbols.Contains("T"), "Control transformer uses T");
            Check(symbols.Contains("O"), "Door switch & heater thermostat use O");
            Check(symbols.Contains("S"), "Fan thermostat uses S");
            Check(symbols.Contains("H"), "Cabinet light uses H");
            Check(symbols.Contains("XU"), "Maintenance socket uses XU");
            Check(symbols.Contains("M1_1"), "3-pin cooling fan uses M1_1");
            Check(symbols.Contains("R"), "Cabinet heater uses R");

            // PE bypass invariant: NO breaker or switch carries PE on any pin designation.
            foreach (var fn in res.Functions.Where(f => f.Symbol == "FA1" || f.Symbol == "FA2" || f.Symbol == "S" || f.Symbol == "O"))
            {
                foreach (var kv in fn.Properties.FUNC_CONNECTIONDESIGNATION)
                    Check(!kv.Value.Equals("PE", StringComparison.OrdinalIgnoreCase), "Breaker/switch pin must never carry PE: " + fn.Name);
            }
            Check(res.Ports.ContainsKey("socket.PE"), "Socket PE port connected");
            Check(res.Ports.ContainsKey("fan.PE"), "Fan PE port connected");
            Check(res.Ports["in.PE"].X > res.Ports["in.N"].X, "Incoming PE bypasses MainBreaker to the right");

            // Neutral wire color LBU and PE wire color GNYE.
            var wires = page.AllPlacements.OfType<ConnectionDefinitionPoint>().ToArray();
            var lbuWires = wires.Where(w => w.Color == "LBU").ToArray();
            var peWires = wires.Where(w => w.Color == "GNYE").ToArray();
            Check(lbuWires.Length >= 5, "Neutral wires colored LBU (found " + lbuWires.Length + ")");
            Check(peWires.Length >= 4, "PE wires colored GNYE (found " + peWires.Length + ")");

            // Strip finalized with feed, neutral, and PE terminals.
            Check(page.FinalizedStrips.Count == 1, "StripTag finalized once");
            Check(page.FinalizedStrips[0].Item1 == "=P1+c01-15XT1", "StripTag name");
            Check(page.FinalizedStrips[0].Item2 == "CAT.TERM.FEED", "Feed part passed");
            Check(page.FinalizedStrips[0].Item3 == "CAT.TERM.N", "Neutral part passed");
            Check(page.FinalizedStrips[0].Item4 == "CAT.TERM.PE", "Earth part passed");
            Check(res.Terminals.Any(t => t.KindName == "FeedThrough"), "Has FeedThrough terminal");
            Check(res.Terminals.Any(t => t.Pins.Any(p => p.PinPotential == Enums.PinPotentialType.N)), "Has Neutral potential terminal");
            Check(res.Terminals.Any(t => t.Symbol == "X2_PE"), "Has X2_PE terminal");

            // Batch multi-cabinet utility builder including a strip-less minimal page.
            var minCfg = new D.CabinetUtilityConfig
            {
                MainBreakerTag = "=P1+c02-15QF1",
                MainBreakerPoles = 1,
                HasCabinetLight = true,
                DoorSwitchTag = "=P1+c02-15SQ1",
                LightTag = "=P1+c02-15EL1",
                HasServiceSocket = true,
                SocketTag = "=P1+c02-15XS1",
                PinEvidence = "Standard 230V"
            };
            var batchRes = D.BuildCabinetUtilityPages(proj, new D.CabinetUtilityBatchConfig
            {
                Plant = "P1",
                StartPageNumber = 15,
                BottomLeft = new PointD(20, 40),
                TopRight = new PointD(380, 260),
                GridMm = 4,
                Pages = new[]
                {
                    new D.CabinetUtilityPageSpec { Location = "c02", Title = "远程柜辅助电源", Utility = minCfg }
                }
            });
            Check(batchRes.Pages.Length == 1 && batchRes.Pages[0].FinalizedStrips.Count == 0, "No strip finalized when StripTag omitted");
            Check(batchRes.TerminalStrips.Length == 0, "Zero TerminalStrips when StripTag omitted");

            // Verify orphaned IEC symbols are removed (IsValid == false) before fallback boxes in Transformer/Socket/Load!
            D.StubBadIecPinGeometry = true;
            try
            {
                var fbCfg = MakeFullUtility();
                fbCfg.FanBreakerPoles = 2;
                fbCfg.HeaterBreakerPoles = 2;
                fbCfg.HeaterPins = new[] { "1", "2", "PE" };
                var fbPage = D.CreatePage(proj, "P1", "c01", "16", "Fallback Orphan Guard");
                var fbRes = D.AddCabinetUtilityPage(fbPage, fbCfg);
                Check(fbRes.Functions.OfType<BoxedDevice>().Count() >= 4, "Fallback boxes placed for transformer, light, socket, fan, heater");
                // Zero orphaned valid T, XU, H, M1_1, M1, R symbols left on page underneath fallback boxes!
                var orphaned = fbPage.AllPlacements.Where(p => p.IsValid &&
                    (p.Symbol == "T" || p.Symbol == "XU" || p.Symbol == "H" || p.Symbol == "M1_1" || p.Symbol == "M1" || p.Symbol == "R")).ToArray();
                Check(orphaned.Length == 0, "Orphaned IEC symbols must be removed before placing fallback boxes, found: " + orphaned.Length);
                // 3-pin Fan & 3-pin Heater with 2P breaker must have clean horizontal separation (no overlap).
                Check(fbRes.Ports["heater.L"].X > fbRes.Ports["fan.PE"].X + 16.0,
                    "3-pin 2P fan slot width must keep heater column strictly clear of fan PE lane");
            }
            finally
            {
                D.StubBadIecPinGeometry = false;
            }

            // Negative validations.
            Reject(() => { var bad = MakeFullUtility(); bad.IncomingPhaseNet = "PE"; D.ValidateCabinetUtilityConfig(bad); }, "PE on phase net");
            Reject(() => { var bad = MakeFullUtility(); bad.EarthNet = "N2"; D.ValidateCabinetUtilityConfig(bad); }, "Non-PE on EarthNet");
            Reject(() => { var bad = MakeFullUtility(); bad.MainBreakerPoles = 3; D.ValidateCabinetUtilityConfig(bad); }, "3P utility main breaker");
            Reject(() => { var bad = MakeFullUtility(); bad.PrimaryFeedNets = new[] { "1L1", "PE" }; D.ValidateCabinetUtilityConfig(bad); }, "PE in transformer primary");
            Reject(() => { var bad = MakeFullUtility(); bad.SocketPins = new[] { "PE", "N", "L" }; D.ValidateCabinetUtilityConfig(bad); }, "PE on live socket pin");
            Reject(() => { var bad = MakeFullUtility(); bad.LightTag = bad.FanTag; D.ValidateCabinetUtilityConfig(bad); }, "Duplicate utility device tags");
            Reject(() => { var bad = MakeFullUtility(); bad.PinEvidence = ""; D.ValidateCabinetUtilityConfig(bad); }, "Missing PinEvidence");
            Reject(() =>
            {
                D.ValidateCabinetUtilityConfig(new D.CabinetUtilityConfig
                {
                    BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260),
                    MainBreakerTag = "=P1+c01-15QF1", PinEvidence = "Test"
                });
            }, "No utility load enabled");

            Console.WriteLine(json.Serialize(new
            {
                functionCount = res.Functions.Count,
                terminalCount = res.Terminals.Count,
                lbuCount = lbuWires.Length,
                peWireCount = peWires.Length,
                symbols = symbols.Distinct().OrderBy(s => s).ToArray(),
                minimalStripCount = batchRes.TerminalStrips.Length
            }));
            return 0;
        }

        if (cmd == "multi-pin-harness")
        {
            var proj = new Project();
            var cfg = MakeSixPinAviationHarness(true, true);
            var page = D.CreatePage(proj, "P1", "c01", "220", "6针航插预制线束");
            var res = D.AddMultiPinHarness(page, cfg);

            var strands = page.AllPlacements.OfType<StrandConnector>().ToArray();
            var cost = strands.Where(s => s.Symbol == "COST").ToArray();
            var tst = strands.Where(s => s.Symbol == "TST").ToArray();
            var ts = page.AllPlacements.Where(s => s.Symbol == "TS").ToArray();
            var mainCables = res.Cables.Where(c => c.IsMainFunction).ToArray();
            var dcpPins = res.Functions.Where(f => f.Symbol == "DCP").ToArray();
            var boxes = res.Functions.OfType<BoxedDevice>().ToArray();

            Check(boxes.Length == 2, "Top and bottom BoxedDevice");
            Check(boxes[0].AttachedParts.Contains("CAT.PLUG.6P.F"), "Source connector accessory part attached");
            Check(boxes[1].AttachedParts.Contains("CAT.PLUG.6P.M"), "Target connector accessory part attached");
            Check(dcpPins.Length == 12, "6 top + 6 bottom DCP pins");
            Check(cost.Length == 4, "4 COST end-caps (first & last on top and bottom)");
            Check(tst.Length == 8, "8 TST intermediate tees (4 intermediate x 2 ends)");
            Check(ts.Length == 2, "2 TS vertical trunk nodes (v0 & v2)");
            Check(mainCables.Length == 1 && mainCables[0].WireCount == 6, "Single main CABDL with 6 cores");
            Check(cfg.CoreMap.Recorded.Count == 6, "All 6 cores registered in CoreMap");

            // Verify synchronized STRANDCONNECTOR_DESIGNATION on BOTH top and bottom ends!
            var grouped = strands.GroupBy(s => s.Properties.STRANDCONNECTOR_DESIGNATION).ToArray();
            Check(grouped.Length == 6, "6 distinct strand designations");
            var expectedDesignations = new[] { "1:+24V", "2:0V", "3:TX+", "4:TX-", "5:PE", "6:SH" };
            foreach (string exp in expectedDesignations)
            {
                var pair = strands.Where(s => s.Properties.STRANDCONNECTOR_DESIGNATION == exp).ToArray();
                Check(pair.Length == 2, "Exactly 2 matched endpoints for " + exp);
                Check(Math.Abs(pair[0].Location.X - pair[1].Location.X) < 0.001, "Aligned X for " + exp);
                Check(Math.Abs(pair[0].Location.Y - pair[1].Location.Y) > 10.0, "Separate top/bottom Y for " + exp);
                foreach (var sc in pair)
                {
                    Check(sc.PropertyPlacements.Any(p => p.IsVisible && p.DisplayedProperty.AsInt == 19070),
                        "Visible STRANDCONNECTOR_DESIGNATION on both ends for " + exp);
                }
            }

            // Shield drain to PE verified (outermost shield strand snapped to grid).
            Check(res.Ports.ContainsKey("shield.drain") && res.Ports.ContainsKey("shield.pe"), "Shield drain ports recorded");
            Check(Math.Abs(res.Ports["shield.drain"].Y % 4.0) < 0.001 && Math.Abs(res.Ports["shield.pe"].Y % 4.0) < 0.001,
                "Outermost shield drain Y must be snapped to 4 mm grid");
            Check(res.Interruptions.Any(ip => ip.Name == "PE"), "Shield PE interruption placed");
            Check(page.AllPlacements.OfType<ConnectionDefinitionPoint>().Any(w => w.Name == "PE" && w.Color == "GNYE"),
                "Shield drain wire colored GNYE");
            // Connector captions must use MiddleRight justification.
            var srcConnLbl = page.Labels.Single(l => l.Content == cfg.SourceConnectorTag);
            var tgtConnLbl = page.Labels.Single(l => l.Content == cfg.TargetConnectorTag);
            Check(srcConnLbl.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.MiddleRight &&
                  tgtConnLbl.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.MiddleRight,
                "SourceConnectorTag and TargetConnectorTag labels must use MiddleRight justification");

            // Interior shield strand (index 2 of 6) + narrow pitch (12 strands on narrow frame):
            // (a) STRANDCONNECTOR_DESIGNATION rotated 90 degrees when pitch < 16 mm
            // (b) Interior shield drain routes via top outer lane strictly ABOVE srcBoxTop on 4 mm grid (never cutting across strands!)
            var interiorCfg = MakeSixPinAviationHarness(true, false);
            interiorCfg.CableTag = "=P1+c01-222W1";
            interiorCfg.BottomLeft = new PointD(20, 40);
            interiorCfg.TopRight = new PointD(180, 260); // usable width 88 mm -> strandPitch = 12 mm < 16 mm
            interiorCfg.Strands[2].IsShield = true;
            interiorCfg.Strands[2].SignalName = "SH_INT";
            var pInterior = D.CreatePage(proj, "P1", "c01", "222", "Interior Shield & Narrow Pitch");
            var rInterior = D.AddMultiPinHarness(pInterior, interiorCfg);
            var intSrcBox = rInterior.Functions.OfType<BoxedDevice>().First();
            Check(rInterior.Ports["shield.drain"].Y > intSrcBox.TopRight.Y && Math.Abs(rInterior.Ports["shield.drain"].Y % 4.0) < 0.001,
                "Interior shield drain must route on grid-snapped top outer lane ABOVE srcBoxTop, never cutting across strands");
            Check(rInterior.Ports.ContainsKey("shield.pin"), "Interior shield places upward SH_PE DCP pin on top of source box");
            var intStrands = pInterior.AllPlacements.OfType<StrandConnector>().ToArray();
            Check(intStrands.All(sc => sc.PropertyPlacements.Any(p => p.IsVisible && p.DisplayedProperty.AsInt == 19070 && Math.Abs(p.Rotation - Math.PI / 2.0) < 0.001)),
                "Narrow-pitch harness must rotate STRANDCONNECTOR_DESIGNATION by 90 degrees");

            // External shield drain (IncludeShield=true without an IsShield strand) + UseCoreIdInDesignation=true.
            var cfgExt = MakeSixPinAviationHarness(true, false);
            cfgExt.CableTag = "=P1+c01-221W1";
            cfgExt.UseCoreIdInDesignation = true;
            var batch = D.BuildMultiPinHarnessPages(proj, new D.MultiPinHarnessBatchConfig
            {
                Plant = "P1",
                StartPageNumber = 221,
                BottomLeft = new PointD(20, 40),
                TopRight = new PointD(380, 260),
                Pages = new[]
                {
                    new D.MultiPinHarnessPageSpec { Location = "c01", Title = "外部屏蔽接地航插线束", Harness = cfgExt }
                }
            });
            Check(batch.Pages.Length == 1 && batch.Cables.Length == 1, "Batch harness page built");
            Check(batch.Blocks[0].Ports.ContainsKey("shield.pin"), "External SH DCP pin placed when no strand has IsShield");
            var extStrands = batch.Pages[0].AllPlacements.OfType<StrandConnector>().ToArray();
            Check(extStrands.Any(s => s.Properties.STRANDCONNECTOR_DESIGNATION == "GNYE:PE"), "UseCoreIdInDesignation respected");

            // Negative validations.
            Reject(() =>
            {
                var bad = MakeSixPinAviationHarness(false, false);
                bad.Strands = new[] { bad.Strands[0] };
                D.ValidateMultiPinHarnessConfig(bad);
            }, "fewer than 2 strands");

            Reject(() =>
            {
                var bad = MakeSixPinAviationHarness(false, false);
                bad.Strands[1].SourcePin = bad.Strands[0].SourcePin;
                D.ValidateMultiPinHarnessConfig(bad);
            }, "duplicate SourcePin");

            Reject(() =>
            {
                var bad = MakeSixPinAviationHarness(false, false);
                bad.Strands[1].TargetPin = bad.Strands[0].TargetPin;
                D.ValidateMultiPinHarnessConfig(bad);
            }, "duplicate TargetPin");

            Reject(() =>
            {
                var bad = MakeSixPinAviationHarness(false, false);
                bad.Strands[1].CoreId = bad.Strands[0].CoreId;
                D.ValidateMultiPinHarnessConfig(bad);
            }, "duplicate CoreId");

            Reject(() =>
            {
                var bad = MakeSixPinAviationHarness(false, false);
                bad.Strands[0].SignalName = "";
                D.ValidateMultiPinHarnessConfig(bad);
            }, "empty SignalName");

            Reject(() =>
            {
                var bad = MakeSixPinAviationHarness(false, false);
                bad.PinEvidence = "   ";
                D.ValidateMultiPinHarnessConfig(bad);
            }, "empty PinEvidence");

            Reject(() =>
            {
                var bad = MakeSixPinAviationHarness(true, true);
                bad.ShieldEarthNet = "24V01";
                D.ValidateMultiPinHarnessConfig(bad);
            }, "non-PE ShieldEarthNet");

            Reject(() =>
            {
                var bad = MakeSixPinAviationHarness(false, true);
                bad.Strands[5].IsProtectiveEarth = true;
                D.ValidateMultiPinHarnessConfig(bad);
            }, "strand both IsShield and IsProtectiveEarth");

            Console.WriteLine(json.Serialize(new
            {
                costCount = cost.Length,
                tstCount = tst.Length,
                tsCount = ts.Length,
                mainCables = mainCables.Length,
                dcpCount = dcpPins.Length,
                syncedDesignations = grouped.Select(g => g.Key).OrderBy(k => k).ToArray(),
                extShieldPin = batch.Blocks[0].Ports.ContainsKey("shield.pin")
            }));
            return 0;
        }

        throw new ArgumentException("Unknown command: " + cmd);
    }
}
"""


class PowerUtilityAndHarnessContractTests(unittest.TestCase):
    def test_csharp5_hygiene_encapsulation_and_public_api(self):
        code = BUILDER_CS.read_text(encoding="utf-8-sig")
        self.assertIsNone(re.search(r'(?:^|[\s(=,+\[?:])\$@?"', code), "C# 6 string interpolation is forbidden under /langversion:5")
        self.assertNotIn("?.", code, "C# 6 null-conditional operator is forbidden under /langversion:5")
        self.assertNotIn("??=", code, "C# 8 null-coalescing assignment is forbidden under /langversion:5")
        self.assertIsNone(re.search(r"\bnameof\s*\(", code), "C# 6 nameof is forbidden under /langversion:5")
        self.assertIsNone(re.search(r"\bout\s+var\b", code), "C# 7 out var is forbidden under /langversion:5")
        self.assertIn("private static class PowerUtilityHarnessCore", code)

        # Ensure all private helpers stay encapsulated inside PowerUtilityHarnessCore.
        before_core = code[:code.index("private static class PowerUtilityHarnessCore")]
        self.assertIsNone(
            re.search(r"^\s{8}private\s+static\s+(?!class\s+PowerUtilityHarnessCore\b)", before_core, re.M),
            "All private helpers must be encapsulated inside PowerUtilityHarnessCore",
        )

        # Verify all required public types and entrypoints exist.
        for symbol in (
            "Power24VSubBranchSpec", "Power24VSubDistributionSpec", "Power24VSupplyUnitConfig",
            "Power24VTreeConfig", "Power24VTreeResult", "FormatThreeLevelDcNet",
            "ValidatePower24VTreeConfig", "BuildPower24VPages",
            "CabinetUtilityConfig", "CabinetUtilityPageSpec", "CabinetUtilityBatchConfig",
            "CabinetUtilityPagesResult", "ValidateCabinetUtilityConfig",
            "AddCabinetUtilityPage", "BuildCabinetUtilityPages",
            "HarnessStrandSpec", "MultiPinHarnessConfig", "MultiPinHarnessPageSpec",
            "MultiPinHarnessBatchConfig", "MultiPinHarnessPagesResult",
            "FormatHarnessStrandDesignation", "ValidateMultiPinHarnessConfig",
            "AddMultiPinHarness", "BuildMultiPinHarnessPages",
        ):
            self.assertIn(symbol, code, f"Missing required public API symbol: {symbol}")


@unittest.skipUnless(CSC.is_file(), "Requires Windows .NET Framework C# 5 compiler")
class PowerUtilityAndHarnessCompiledTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp = tempfile.TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.workdir = Path(tmp.name)
        stubs_cs = cls.workdir / "Stubs.cs"
        driver_cs = cls.workdir / "Driver.cs"
        cls.exe = cls.workdir / "PowerUtilityHarnessSmoke.exe"
        stubs_cs.write_text(EPLAN_RECORDING_STUBS, encoding="utf-8")
        driver_cs.write_text(TEST_DRIVER_CS, encoding="utf-8")
        cmd = [
            str(CSC), "/nologo", "/codepage:65001", "/langversion:5", "/warn:4", "/warnaserror+",
            "/reference:System.Web.Extensions.dll", "/target:exe", f"/out:{cls.exe}",
            str(stubs_cs), str(LAYOUT_CS), str(BUILDER_CS), str(driver_cs),
        ]
        result = subprocess.run(cmd, capture_output=True, text=True, errors="replace", timeout=60)
        if result.returncode != 0:
            raise AssertionError(f"Offline C# 5 compilation failed:\n{result.stdout}\n{result.stderr}")

    def run_driver(self, command):
        res = subprocess.run([str(self.exe), command], capture_output=True, text=True, errors="replace", timeout=30)
        self.assertEqual(res.returncode, 0, res.stdout + res.stderr)
        return json.loads(res.stdout)

    def test_three_level_dc_net_formatting_and_validation(self):
        data = self.run_driver("three-level-net")
        self.assertEqual(data["l1Pos"], "24V01")
        self.assertEqual(data["l1Neg"], "0V01")
        self.assertEqual(data["l2Pos"], "24V0103")
        self.assertEqual(data["l2Neg"], "0V0212")
        self.assertEqual(data["l3Pos"], "24V010301")
        self.assertEqual(data["l3Neg"], "0V010301")
        self.assertEqual(data["l3Max"], "24V999999")

    def test_multi_psu_power_tree_one_psu_per_page_and_third_level_subdistribution(self):
        data = self.run_driver("power-tree")
        self.assertEqual(data["pageCount"], 4)
        self.assertEqual(data["pages"], ["c01/20", "b01/20", "c01/21", "c02/20"])
        self.assertEqual(data["stripCount"], 4)
        self.assertIn("24V0103", data["subInterruptions"])
        self.assertIn("0V0103", data["subInterruptions"])
        self.assertIn("24V010301", data["subInterruptions"])
        self.assertIn("0V010301", data["subInterruptions"])
        self.assertIn("24V010302", data["subInterruptions"])
        self.assertIn("0V010302", data["subInterruptions"])
        self.assertEqual(data["r05ForwardedWireSection"], "2.5mm²")
        self.assertTrue(data["r05OptionalDcBreaker"])

    def test_cabinet_utility_full_page_iec_symbols_pe_bypass_lbu_and_strip(self):
        data = self.run_driver("cabinet-utility")
        for sym in ("FA1", "FA2", "H", "M1_1", "O", "R", "S", "T", "XU"):
            self.assertIn(sym, data["symbols"], f"Expected IEC symbol {sym} on cabinet utility page")
        self.assertGreaterEqual(data["lbuCount"], 5)
        self.assertGreaterEqual(data["peWireCount"], 4)
        self.assertGreaterEqual(data["terminalCount"], 6)
        self.assertEqual(data["minimalStripCount"], 0)

    def test_multi_pin_aviation_harness_strand_connectors_19072_sync_and_shield(self):
        data = self.run_driver("multi-pin-harness")
        self.assertEqual(data["costCount"], 4)
        self.assertEqual(data["tstCount"], 8)
        self.assertEqual(data["tsCount"], 2)
        self.assertEqual(data["mainCables"], 1)
        self.assertEqual(data["dcpCount"], 12)
        self.assertEqual(
            data["syncedDesignations"],
            ["1:+24V", "2:0V", "3:TX+", "4:TX-", "5:PE", "6:SH"],
        )
        self.assertTrue(data["extShieldPin"])


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and .NET Framework C# 5 compiler")
class ApiKitPowerUtilityBuildTests(unittest.TestCase):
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
                    contract = out / "PowerUtilityHarnessContract.cs"
                    contract.write_text(
                        "using Eplan.EplApi.DataModel;\n"
                        "using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
                        "public static class PowerUtilityHarnessContract {\n"
                        "    public static string Net3(bool pos, int g, int b, int s) { return D.FormatThreeLevelDcNet(pos, g, b, s); }\n"
                        "    public static D.Power24VTreeResult Tree(Project prj, D.Power24VTreeConfig c) { return D.BuildPower24VPages(prj, c); }\n"
                        "    public static D.CircuitBlockResult Util(Page p, D.CabinetUtilityConfig c) { return D.AddCabinetUtilityPage(p, c); }\n"
                        "    public static D.CabinetUtilityPagesResult UtilPages(Project prj, D.CabinetUtilityBatchConfig c) { return D.BuildCabinetUtilityPages(prj, c); }\n"
                        "    public static string StrandTag(D.HarnessStrandSpec s) { return D.FormatHarnessStrandDesignation(s); }\n"
                        "    public static D.CircuitBlockResult Harness(Page p, D.MultiPinHarnessConfig c) { return D.AddMultiPinHarness(p, c); }\n"
                        "    public static D.MultiPinHarnessPagesResult HarnessPages(Project prj, D.MultiPinHarnessBatchConfig c) { return D.BuildMultiPinHarnessPages(prj, c); }\n"
                        "}\n",
                        encoding="utf-8",
                    )
                    refs = [out / "EplanApiRuntime.dll"]
                    refs.extend(platform_bin / f"Eplan.EplApi.{name}.dll" for name in ("Baseu", "DataModelu"))
                    check = subprocess.run(
                        [
                            str(CSC), "/nologo", "/target:library", "/langversion:5", "/warn:4", "/warnaserror+",
                            "/codepage:65001", f"/out:{out / 'PowerUtilityHarnessContract.dll'}",
                            *(f"/reference:{r}" for r in refs), str(contract),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=45,
                    )
                    self.assertEqual(check.returncode, 0, check.stdout + check.stderr)


if __name__ == "__main__":
    unittest.main()
