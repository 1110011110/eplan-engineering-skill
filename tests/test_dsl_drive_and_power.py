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
    public class BaseException : Exception { }
    public static class ISOCode { public enum Language { L___, L_en_US, L_zh_CN } }

    public class MultiLangString
    {
        public string Text;
        public string GetStringToDisplay(ISOCode.Language lang) { return Text ?? ""; }
        public static implicit operator MultiLangString(string s) { return new MultiLangString { Text = s }; }
        public override string ToString() { return Text ?? ""; }
    }

    public static class PathMap
    {
        public static string SubstitutePath(string raw) { return raw; }
    }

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

    public struct Pen
    {
        public short ColorId;
        public short StyleId;
        public double PatternLength;
        public double Width;
        public short LineEndType;
        public Pen(short colorId, short styleId, double patternLength, double width, short lineEndType)
        {
            ColorId = colorId; StyleId = styleId; PatternLength = patternLength; Width = width; LineEndType = lineEndType;
        }
    }

    public class GraphicalPlacement
    {
        public Pen Pen;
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

    public class Line : GraphicalPlacement
    {
        public PointD Start;
        public PointD End;
        public void Create(Page page, PointD start, PointD end)
        {
            Start = start; End = end;
            page.Lines.Add(this);
        }
    }

    public class Rectangle : GraphicalPlacement
    {
        public PointD BottomLeft, TopRight;
        public string Text;
        public void Create(Page page) { page.Rectangles.Add(this); }
        public void SetArea(PointD bl, PointD tr) { BottomLeft = bl; TopRight = tr; }
    }

    public class Text : GraphicalPlacement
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

    public class ArticlePropertyValue
    {
        public string Value;
        public bool IsEmpty { get { return String.IsNullOrWhiteSpace(Value); } }
        public static explicit operator string(ArticlePropertyValue v) { return v == null ? null : v.Value; }
    }

    public class ArticlePropertyBag
    {
        public ArticlePropertyValue ARTICLE_MACRO = new ArticlePropertyValue();
        public ArticlePropertyValue ARTICLE_GROUPSYMBOLMACRO = new ArticlePropertyValue();
    }

    public class Article
    {
        public bool IsValid = true;
        public string PartNr;
        public readonly ArticlePropertyBag Properties = new ArticlePropertyBag();
    }

    public class WindowMacro : IDisposable
    {
        public static class Enums
        {
            public enum RepresentationType { MultiLine = 1, Overview = 3 }
            public enum NumerationMode { None = 0 }
        }

        public Enums.RepresentationType RepresentationType;

        public void Open(string path, Project project, Enums.RepresentationType rep, int variant, bool readOnly)
        {
            if (String.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new IOException("Macro file not found: " + path);
            if (path.IndexOf("MOCK_CROSSBRAND_V4.ema", StringComparison.OrdinalIgnoreCase) >= 0 && variant != 4)
                throw new BaseException();
            RepresentationType = path.IndexOf("OVERVIEW_ONLY", StringComparison.OrdinalIgnoreCase) >= 0
                ? Enums.RepresentationType.Overview
                : Enums.RepresentationType.MultiLine;
        }

        public void Dispose() { }
    }
}

namespace Eplan.EplApi.HEServices
{
    public class Insert
    {
        public enum MoveKind { Absolute = 0, Relative = 1 }

        public void WindowMacro(string macroPath, WindowMacro.Enums.RepresentationType rep, int variant,
            Page page, PointD origin, MoveKind moveKind, WindowMacro.Enums.NumerationMode numeration)
        {
            if (macroPath.IndexOf("MOCK_CROSSBRAND_V4.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (variant != 4) throw new BaseException();
                // Variant 4 cross-brand drive macro:
                // - Top: R/S/T/PE; Left: 24V/0V control power; Right: Profinet P1/P2
                // - Bottom: X2:T1/X2:T2/X2:T3/X2:PE motor cluster, PG5V/PG0V/MR/MRR encoder cluster, STO_A/STO_B/SGND STO cluster
                var box = new BoxedDevice
                {
                    Name = "=MOCK-XBRAND", Symbol = "VENDOR_CROSSBRAND_V4", Location = origin,
                    BottomLeft = new PointD(origin.X - 88, origin.Y - 24),
                    TopRight = new PointD(origin.X + 88, origin.Y + 24),
                    IsMainFunction = true,
                    SymbolVariant = new SymbolVariant { SymbolName = "VENDOR_CROSSBRAND_V4" },
                    Pins = new[]
                    {
                        new PinBase(-68, 24, PinBase.Directions.Up) { Name = "X1:R" },
                        new PinBase(-60, 24, PinBase.Directions.Up) { Name = "X1:S" },
                        new PinBase(-52, 24, PinBase.Directions.Up) { Name = "X1:T" },
                        new PinBase(-40, 24, PinBase.Directions.Up) { Name = "X1:PE" },
                        new PinBase(-88, 12, PinBase.Directions.Left) { Name = "L1C" },
                        new PinBase(-88, 4, PinBase.Directions.Left) { Name = "L2C" },
                        new PinBase(88, 8, PinBase.Directions.Right) { Name = "P1" },
                        new PinBase(88, -4, PinBase.Directions.Right) { Name = "P2" },
                        new PinBase(-68, -24, PinBase.Directions.Down) { Name = "X2:T1" },
                        new PinBase(-60, -24, PinBase.Directions.Down) { Name = "X2:T2" },
                        new PinBase(-52, -24, PinBase.Directions.Down) { Name = "X2:T3" },
                        new PinBase(-40, -24, PinBase.Directions.Down) { Name = "X2:PE" },
                        new PinBase(-8, -24, PinBase.Directions.Down) { Name = "PG5V" },
                        new PinBase(0, -24, PinBase.Directions.Down) { Name = "PG0V" },
                        new PinBase(8, -24, PinBase.Directions.Down) { Name = "MR" },
                        new PinBase(16, -24, PinBase.Directions.Down) { Name = "MRR" },
                        new PinBase(48, -24, PinBase.Directions.Down) { Name = "STO_A" },
                        new PinBase(56, -24, PinBase.Directions.Down) { Name = "STO_B" },
                        new PinBase(64, -24, PinBase.Directions.Down) { Name = "SGND" }
                    }
                };
                page.AllPlacements.Add(box);
                return;
            }
            if (macroPath.IndexOf("MOCK_WIDE_VENDOR_SERVO.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Realistic 296 mm x 60 mm wide vendor servo drive macro with separate child pin functions:
                // - Main BoxedDevice at [origin.X - 148 .. origin.X + 148], [origin.Y - 30 .. origin.Y + 30]
                //   with an unpositioned default 20010 hanging slightly left (-1.5) before cleanup.
                // - Top pins at BoxTop - 4 with vendor-authored docked 20036/20039 placements (must NOT be reset
                //   by SwitchLocalPropertyPlacements(true)) PLUS one undocked stray 20039 on the top outline.
                // - 4 distinct bottom pin clusters (Motor, Encoder, DO, STO) with pins 1..4 repeating.
                double left = origin.X - 148.0;
                double right = origin.X + 148.0;
                double bot = origin.Y - 30.0;
                double top = origin.Y + 30.0;
                var box = new BoxedDevice
                {
                    Name = "=MOCK-SD-WIDE", Symbol = "VENDOR_WIDE_SERVO", Location = new PointD(left, top),
                    BottomLeft = new PointD(left, bot),
                    TopRight = new PointD(right, top),
                    IsMainFunction = true,
                    SymbolVariant = new SymbolVariant { SymbolName = "VENDOR_WIDE_SERVO" }
                };
                box.PropertyPlacements.Add(new G.PropertyPlacement
                {
                    DisplayedProperty = new AnyPropertyId { AsInt = 20010 },
                    Location = new PointD(-1.5, -0.5),
                    IsVisible = true
                });
                page.AllPlacements.Add(box);

                Action<double, double, PinBase.Directions, string, string, bool, bool> addChildPin =
                    delegate(double x, double y, PinBase.Directions dir, string desig, string desc, bool dockedInside, bool strayOutline)
                {
                    var fn = new Function
                    {
                        Name = "=MOCK-SD-WIDE", Symbol = "DCP", Location = new PointD(x, y),
                        IsMainFunction = false,
                        SymbolVariant = new SymbolVariant { SymbolName = "DCP" },
                        Pins = new[] { new PinBase(0, 0, dir) { Name = desig } }
                    };
                    fn.Properties.FUNC_CONNECTIONDESIGNATION[1] = desig;
                    if (!String.IsNullOrWhiteSpace(desc))
                        fn.Properties.FUNC_CONNECTIONDESCRIPTION[1] = "??_??@" + desc + ";";
                    if (dockedInside)
                    {
                        fn.PropertyPlacements.Add(new G.PropertyPlacement
                        {
                            DisplayedProperty = new AnyPropertyId { AsInt = 20036 },
                            Location = new PointD(0, -1.0), IsVisible = true, IsDocked = false
                        });
                        fn.PropertyPlacements.Add(new G.PropertyPlacement
                        {
                            DisplayedProperty = new AnyPropertyId { AsInt = 20039 },
                            Location = new PointD(0, -4.0), IsVisible = true, IsDocked = true
                        });
                    }
                    else if (strayOutline)
                    {
                        fn.PropertyPlacements.Add(new G.PropertyPlacement
                        {
                            DisplayedProperty = new AnyPropertyId { AsInt = 20039 },
                            Location = new PointD(0, 4.0), IsVisible = true, IsDocked = false
                        });
                    }
                    page.AllPlacements.Add(fn);
                };

                double topPinY = top - 4.0;
                double botPinY = bot + 4.0;
                // Top power + PE + control power + top control pins with docked descriptions
                addChildPin(left + 16, topPinY, PinBase.Directions.Up, "L1", "", false, false);
                addChildPin(left + 24, topPinY, PinBase.Directions.Up, "L2", "", false, false);
                addChildPin(left + 32, topPinY, PinBase.Directions.Up, "L3", "", false, false);
                addChildPin(left + 40, topPinY, PinBase.Directions.Up, "PE1", "", false, false);
                addChildPin(left + 124, topPinY, PinBase.Directions.Up, "15", "+24V", true, false);
                addChildPin(left + 136, topPinY, PinBase.Directions.Up, "13", "IN_COM+", true, false);
                addChildPin(left + 160, topPinY, PinBase.Directions.Up, "10", "IN1", true, false);
                addChildPin(left + 172, topPinY, PinBase.Directions.Up, "9", "IN2", false, true);
                addChildPin(left + 220, topPinY, PinBase.Directions.Up, "14", "IN_COM-", true, false);

                // Bottom cluster 0: Motor U/V/W/PE
                addChildPin(left + 16, botPinY, PinBase.Directions.Down, "U", "", false, false);
                addChildPin(left + 24, botPinY, PinBase.Directions.Down, "V", "", false, false);
                addChildPin(left + 32, botPinY, PinBase.Directions.Down, "W", "", false, false);
                addChildPin(left + 40, botPinY, PinBase.Directions.Down, "PE", "", false, false);
                // Bottom cluster 1: Encoder 1..6
                addChildPin(left + 60, botPinY, PinBase.Directions.Down, "1", "+5V", false, false);
                addChildPin(left + 68, botPinY, PinBase.Directions.Down, "2", "0V", false, false);
                addChildPin(left + 76, botPinY, PinBase.Directions.Down, "3", "", false, false);
                addChildPin(left + 84, botPinY, PinBase.Directions.Down, "4", "", false, false);
                addChildPin(left + 92, botPinY, PinBase.Directions.Down, "5", "PS+", false, false);
                addChildPin(left + 100, botPinY, PinBase.Directions.Down, "6", "PS-", false, false);
                // Bottom cluster 2: DO 1..6
                addChildPin(left + 120, botPinY, PinBase.Directions.Down, "1", "DO1+", false, false);
                addChildPin(left + 132, botPinY, PinBase.Directions.Down, "6", "DO1-", false, false);
                addChildPin(left + 144, botPinY, PinBase.Directions.Down, "3", "DO2+", false, false);
                addChildPin(left + 156, botPinY, PinBase.Directions.Down, "2", "DO2-", false, false);
                addChildPin(left + 168, botPinY, PinBase.Directions.Down, "5", "DO3+", false, false);
                addChildPin(left + 180, botPinY, PinBase.Directions.Down, "4", "DO3-", false, false);
                // Bottom cluster 3: STO 1..4
                addChildPin(left + 200, botPinY, PinBase.Directions.Down, "1", "COM-", false, false);
                addChildPin(left + 212, botPinY, PinBase.Directions.Down, "2", "24V", false, false);
                addChildPin(left + 224, botPinY, PinBase.Directions.Down, "3", "STO1", false, false);
                addChildPin(left + 236, botPinY, PinBase.Directions.Down, "4", "STO2", false, false);
                return;
            }
            if (macroPath.IndexOf("MOCK_MULTI_CLUSTER_SERVO.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Realistic 4-cluster bottom servo drive macro where bare pins "1".."4" repeat across Encoder, DO, and STO!
                var box = new BoxedDevice
                {
                    Name = "=MOCK-SD-MC", Symbol = "VENDOR_MULTI_CLUSTER_SERVO", Location = origin,
                    BottomLeft = new PointD(origin.X - 116, origin.Y - 24),
                    TopRight = new PointD(origin.X + 116, origin.Y + 24),
                    IsMainFunction = true,
                    SymbolVariant = new SymbolVariant { SymbolName = "VENDOR_MULTI_CLUSTER_SERVO" }
                };
                var pins = new List<PinBase>();
                var descs = new Dictionary<int, string>();
                Action<double, double, PinBase.Directions, string, string> addPin =
                    delegate(double rx, double ry, PinBase.Directions dir, string desig, string desc)
                {
                    pins.Add(new PinBase(rx, ry, dir) { Name = desig });
                    if (!String.IsNullOrWhiteSpace(desc)) descs[pins.Count] = desc;
                };
                // Top power + PE + control power + network
                addPin(-104, 24, PinBase.Directions.Up, "L1", "L1");
                addPin(-96, 24, PinBase.Directions.Up, "L2", "L2");
                addPin(-88, 24, PinBase.Directions.Up, "L3", "L3");
                addPin(-76, 24, PinBase.Directions.Up, "PE1", "PE");
                addPin(-52, 24, PinBase.Directions.Up, "24V", "24V");
                addPin(-44, 24, PinBase.Directions.Up, "0V", "0V");
                // Bottom Cluster 0: Motor (X = -104..-80)
                addPin(-104, -24, PinBase.Directions.Down, "U", "U");
                addPin(-96, -24, PinBase.Directions.Down, "V", "V");
                addPin(-88, -24, PinBase.Directions.Down, "W", "W");
                addPin(-80, -24, PinBase.Directions.Down, "PE2", "PE");
                // Gap = 28 mm -> Bottom Cluster 1: Encoder (X = -52..-12) with bare pins 1..6
                addPin(-52, -24, PinBase.Directions.Down, "1", "+5V");
                addPin(-44, -24, PinBase.Directions.Down, "2", "0V");
                addPin(-36, -24, PinBase.Directions.Down, "3", "NC");
                addPin(-28, -24, PinBase.Directions.Down, "4", "NC");
                addPin(-20, -24, PinBase.Directions.Down, "5", "PS+");
                addPin(-12, -24, PinBase.Directions.Down, "6", "PS-");
                // Gap = 28 mm -> Bottom Cluster 2: Digital Out (X = +16..+56) with bare pins 1..6
                addPin(16, -24, PinBase.Directions.Down, "1", "DO1+");
                addPin(24, -24, PinBase.Directions.Down, "2", "DO1-");
                addPin(32, -24, PinBase.Directions.Down, "3", "DO2+");
                addPin(40, -24, PinBase.Directions.Down, "4", "DO2-");
                addPin(48, -24, PinBase.Directions.Down, "5", "DO3+");
                addPin(56, -24, PinBase.Directions.Down, "6", "DO3-");
                // Gap = 28 mm -> Bottom Cluster 3: STO (X = +84..+108) with bare pins 1..4
                addPin(84, -24, PinBase.Directions.Down, "1", "COM-");
                addPin(92, -24, PinBase.Directions.Down, "2", "24V");
                addPin(100, -24, PinBase.Directions.Down, "3", "STO1");
                addPin(108, -24, PinBase.Directions.Down, "4", "STO2");

                box.Pins = pins.ToArray();
                foreach (var kv in descs) box.Properties.FUNC_CONNECTIONDESCRIPTION[kv.Key] = "??_??@" + kv.Value + ";";
                // Pre-populate a default 20100 placement so we can assert TryPlaceDriveVendorMacro removes duplicate ShowPart!
                box.PropertyPlacements.Add(new G.PropertyPlacement { DisplayedProperty = new AnyPropertyId { AsInt = 20100 }, IsVisible = true });
                page.AllPlacements.Add(box);
                return;
            }
            if (macroPath.IndexOf("MOCK_VALID_SERVO.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var box = new BoxedDevice
                {
                    Name = "=MOCK-SD1", Symbol = "VENDOR_SERVO_MACRO", Location = origin,
                    BottomLeft = new PointD(origin.X - 64, origin.Y - 16),
                    TopRight = new PointD(origin.X + 64, origin.Y + 16),
                    IsMainFunction = true,
                    SymbolVariant = new SymbolVariant { SymbolName = "VENDOR_SERVO_MACRO" }
                };
                var pins = new List<PinBase>();
                var topNames = new[] { "L1", "L2", "L3", "PE", "24V", "0V", "STO1", "STO2", "STO_COM" };
                for (int i = 0; i < topNames.Length; i++)
                    pins.Add(new PinBase(-56 + i * 12, 16, PinBase.Directions.Up) { Name = topNames[i] });
                var botNames = new[] { "BK+", "BK-", "U", "V", "W", "PE", "E1", "E2", "E3", "E4", "P1", "P2" };
                for (int i = 0; i < botNames.Length; i++)
                    pins.Add(new PinBase(-56 + i * 10, -16, PinBase.Directions.Down) { Name = botNames[i] });
                box.Pins = pins.ToArray();
                page.AllPlacements.Add(box);
                return;
            }
            if (macroPath.IndexOf("MOCK_VALID_VFD.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var box = new BoxedDevice
                {
                    Name = "=MOCK-VFD1", Symbol = "VENDOR_VFD_MACRO", Location = origin,
                    BottomLeft = new PointD(origin.X - 44, origin.Y - 14),
                    TopRight = new PointD(origin.X + 44, origin.Y + 14),
                    IsMainFunction = true,
                    SymbolVariant = new SymbolVariant { SymbolName = "VENDOR_VFD_MACRO" }
                };
                var pins = new List<PinBase>();
                var topNames = new[] { "R", "S", "T", "PE", "DI1", "COM" };
                for (int i = 0; i < topNames.Length; i++)
                    pins.Add(new PinBase(-36 + i * 12, 14, PinBase.Directions.Up) { Name = topNames[i] });
                var botNames = new[] { "U", "V", "W", "PE" };
                for (int i = 0; i < botNames.Length; i++)
                    pins.Add(new PinBase(-36 + i * 12, -14, PinBase.Directions.Down) { Name = botNames[i] });
                box.Pins = pins.ToArray();
                page.AllPlacements.Add(box);
                return;
            }
            if (macroPath.IndexOf("MOCK_BAD_MACRO.ema", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var box = new BoxedDevice
                {
                    Name = "=MOCK-BAD", Symbol = "VENDOR_BAD_MACRO", Location = origin,
                    BottomLeft = new PointD(origin.X - 20, origin.Y - 10),
                    TopRight = new PointD(origin.X + 20, origin.Y + 10),
                    IsMainFunction = true,
                    Pins = new[] { new PinBase(0, 10, PinBase.Directions.Up) { Name = "ONLY_ONE" } }
                };
                page.AllPlacements.Add(box);
            }
        }
    }
}

namespace Eplan.EplApi.DataModel
{
    public class CannotAddArticleException : Exception { }
    public class PagePropertyList { }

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
        public string Name;
        public PointD Location;
        public Directions Direction;
        public Enums.PinPotentialType PinPotential;
        public PinBase(double x, double y, Directions d) { Location = new PointD(x, y); Direction = d; }
    }

    public class IndexedStringProperty
    {
        private readonly Dictionary<int, string> map = new Dictionary<int, string>();
        public string this[int index]
        {
            get { string v; return map.TryGetValue(index, out v) ? v : null; }
            set { map[index] = value; }
        }
        public bool ContainsKey(int index) { return map.ContainsKey(index); }
    }

    public class FunctionPropertyValue
    {
        public string Text;
        public bool IsEmpty { get { return String.IsNullOrWhiteSpace(Text); } }
        public MultiLangString ToMultiLangString() { return new MultiLangString { Text = Text }; }
        public static implicit operator FunctionPropertyValue(string s) { return new FunctionPropertyValue { Text = s }; }
        public static explicit operator string(FunctionPropertyValue v) { return v == null ? null : v.Text; }
        public override string ToString() { return Text ?? ""; }
    }

    public class FunctionConnectionDesignationMap
    {
        private readonly Dictionary<int, FunctionPropertyValue> map = new Dictionary<int, FunctionPropertyValue>();
        public FunctionPropertyValue this[int index]
        {
            get
            {
                FunctionPropertyValue v;
                return map.TryGetValue(index, out v) ? v : new FunctionPropertyValue();
            }
            set { map[index] = value; }
        }
    }

    public class FunctionPropertyBag
    {
        public MultiLangString FUNC_TEXT;
        public readonly FunctionConnectionDesignationMap FUNC_CONNECTIONDESIGNATION = new FunctionConnectionDesignationMap();
        public readonly FunctionConnectionDesignationMap FUNC_CONNECTIONDESCRIPTION = new FunctionConnectionDesignationMap();
        public readonly Dictionary<int, string> FUNC_ARTICLE_PARTNR = new Dictionary<int, string>();
        public readonly Dictionary<int, string> FUNC_ARTICLE_VARIANT = new Dictionary<int, string>();
        public readonly Dictionary<int, int> FUNC_ARTICLE_COUNT = new Dictionary<int, int>();
    }

    public class ArticleReference
    {
        public string PartNr;
        public string Variant;
        public int Count;
    }

    public class SymbolReference
    {
        private static int nextId;
        public readonly int ObjectIdentifier = ++nextId;
        public bool IsValid = true;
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
        public readonly List<G.PropertyPlacement> PropertyPlacements = new List<G.PropertyPlacement>();
        public void SwitchLocalPropertyPlacements(bool local) { UseLocalPropertyPlacements = local; }
        public void Remove() { IsValid = false; }
    }

    public class Group : SymbolReference
    {
        public void DeepUnGroup() { }
    }

    public class Function : SymbolReference
    {
        public PinBase[] Pins = new PinBase[0];
        public bool IsMainFunction;
        public string PartNumber;
        public readonly List<ArticleReference> ArticleReferences = new List<ArticleReference>();
        public readonly FunctionPropertyBag Properties = new FunctionPropertyBag();
        public void AddArticleReference(string part, string variant, int count)
        {
            PartNumber = part;
            ArticleReferences.Add(new ArticleReference { PartNr = part, Variant = variant, Count = count });
            Properties.FUNC_ARTICLE_PARTNR[1] = part;
            Properties.FUNC_ARTICLE_VARIANT[1] = variant;
            Properties.FUNC_ARTICLE_COUNT[1] = count;
        }
        public void RemoveArticleReference(ArticleReference ar) { ArticleReferences.Remove(ar); }
        public virtual PointD[] GetBoundingBox() { return new[] { Location, Location }; }
    }

    public class LocationBox : Function
    {
        public string Plant;
        public string LocationName;
        public PointD BottomLeft;
        public PointD TopRight;
        public readonly G.GraphicalPlacement BorderGraphics = new G.GraphicalPlacement();
        public G.GraphicalPlacement GetGraphics() { return BorderGraphics; }
    }

    public class Page
    {
        public bool IsValid = true;
        public Project Project;
        public string Plant, Location, Counter, Title, Frame;
        public readonly List<SymbolReference> AllPlacements = new List<SymbolReference>();
        public IEnumerable<SymbolReference> AllFirstLevelPlacements { get { return AllPlacements.Where(p => p.IsValid); } }
        public IEnumerable<Function> Functions { get { return AllPlacements.OfType<Function>().Where(f => f.IsValid); } }
        public readonly List<G.Rectangle> Warnings = new List<G.Rectangle>();
        public readonly List<G.Rectangle> Rectangles = new List<G.Rectangle>();
        public readonly List<G.Line> Lines = new List<G.Line>();
        public readonly List<G.Text> Labels = new List<G.Text>();
        public readonly List<LocationBox> LocationBoxes = new List<LocationBox>();
        public readonly List<Tuple<PointD, PointD, short>> DashedRects = new List<Tuple<PointD, PointD, short>>();
        public readonly List<EplanEngineering.Runtime.EplanSchematicDsl.MotorStarterColumnConfig> RecordedDolConfigs =
            new List<EplanEngineering.Runtime.EplanSchematicDsl.MotorStarterColumnConfig>();
        public readonly List<string> FinalizedStrips = new List<string>();
        public readonly List<EplanEngineering.Runtime.EplanSchematicDsl.CableCrossingSpec> CableWithCoresSpecs =
            new List<EplanEngineering.Runtime.EplanSchematicDsl.CableCrossingSpec>();

        public void Create(Project project, DocumentTypeManager.DocumentType type, PagePropertyList props)
        {
            Project = project;
            IsValid = true;
        }

        public void Remove()
        {
            IsValid = false;
            AllPlacements.Clear();
        }
    }

    public class Project
    {
        public readonly List<Page> Pages = new List<Page>();
        public readonly List<Article> Articles = new List<Article>();
    }
}

namespace Eplan.EplApi.DataModel.EObjects
{
    public class Terminal : Function { public string KindName; }
    public class TerminalStrip : Function { }
    public class BoxedDevice : Function
    {
        public PointD BottomLeft, TopRight;
        public override PointD[] GetBoundingBox() { return new[] { BottomLeft, TopRight }; }
    }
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
    public static class EplanProjectCli
    {
        public static IEnumerable<Article> SafeProjectArticles(Project project)
        {
            return project == null ? new Article[0] : project.Articles.ToArray();
        }
    }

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

        public static void DashedRectC(Page page, PointD bl, PointD tr, short colorId, double width, double dash, double gap)
        {
            page.DashedRects.Add(Tuple.Create(bl, tr, colorId));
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
            public string FieldLocationCaption;
            public string[] NoteLines;
        }

        internal static MultiLangString Localized(string text) { return new MultiLangString { Text = text }; }

        public static LocationBox AddLocationBox(Page page, string plant, string location, PointD bottomLeft, PointD topRight)
        {
            var box = new LocationBox
            {
                Name = "=" + plant + "+" + location, Plant = plant, LocationName = location,
                BottomLeft = bottomLeft, TopRight = topRight, Location = bottomLeft
            };
            page.LocationBoxes.Add(box);
            page.AllPlacements.Add(box);
            return box;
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
            ip.PropertyPlacements.Add(new G.PropertyPlacement { DisplayedProperty = new AnyPropertyId { AsInt = 24301 }, Location = new PointD(2.0, 0), IsVisible = true });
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
            var t = new G.Text { Content = text, Location = anchor, Height = height };
            page.Labels.Add(t);
            return t;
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
            public CableCrossingSpec() { IsMain = true; ArticleVariant = "1"; Crossings = new List<CableCoreCrossing>(); }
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

        public static Cable AddCableWithCores(Page page, CableCrossingSpec spec)
        {
            page.CableWithCoresSpecs.Add(spec);
            var c = AddCableDefinition(page, spec.FullTag, spec.Start, spec.End, spec.IsMain,
                spec.CableType, spec.Length, spec.WireCount, spec.Description, spec.PartNumber, spec.ArticleVariant);
            if (spec.Crossings != null && spec.CoreMap != null)
            {
                foreach (var cr in spec.Crossings)
                    spec.CoreMap.Add(new ConnectionDefinitionPoint { Name = spec.FullTag, Location = cr.Location }, cr.CoreId);
            }
            return c;
        }

        public static TerminalStrip FinalizeTerminalStrip(Page page, string stripTag, IEnumerable<Terminal> terminals,
            string feedPart = null, string neutralPart = null, string earthPart = null, string stripDescription = null)
        {
            page.FinalizedStrips.Add(stripTag);
            var list = terminals.ToArray();
            var anchor = list.Length > 0 ? new PointD(list[0].Location.X - 4, list[0].Location.Y) : new PointD(0, 0);
            return AddTerminalStrip(page, stripTag, anchor, stripDescription);
        }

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

        internal static string WrapTextToWidth(string text, double maxWidthMm, double heightMm, int maxLines = 3)
        {
            if (String.IsNullOrEmpty(text) || !(maxWidthMm > 0) || !(heightMm > 0) || maxLines <= 1) return text ?? "";
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            if (EstimateTextWidthMm(normalized, heightMm) <= maxWidthMm) return normalized;
            var lines = new List<string>();
            foreach (string para in normalized.Split('\n'))
            {
                string cur = "";
                double curW = 0.0;
                for (int i = 0; i < para.Length; i++)
                {
                    char ch = para[i];
                    double cw = (IsWideCjkChar(ch) ? 1.45 : 0.78) * heightMm;
                    if (cur.Length > 0 && curW + cw > maxWidthMm && lines.Count < maxLines - 1)
                    {
                        lines.Add(cur.TrimEnd());
                        cur = "";
                        curW = 0.0;
                        if (ch == ' ') continue;
                    }
                    cur += ch;
                    curW += cw;
                }
                if (cur.Length > 0) lines.Add(cur.TrimEnd());
            }
            return String.Join("\n", lines.ToArray());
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

        public static CircuitBlockResult AddMotorStarterColumn(Page page, MotorStarterColumnConfig config)
        {
            page.RecordedDolConfigs.Add(config);
            var r = new CircuitBlockResult();
            r.Functions.Add(AddBreaker(page, config.BreakerTag, config.Origin, 3, config.BreakerPart, config.ProtectionDescription));
            for (int i = 0; i < 4; i++)
            {
                string tn = (config.Terminals != null && i < config.Terminals.Length) ? config.Terminals[i] : (i + 1).ToString(CultureInfo.InvariantCulture);
                r.Terminals.Add(AddTerminal(page, config.StripTag, tn, new PointD(config.Origin.X + i * 8, config.Origin.Y - 80),
                    i == 3 ? TerminalKind.ProtectiveEarth : TerminalKind.FeedThrough));
            }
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
            // 3-column DOL page leaves FieldLocationCaption/NoteLines unset; standalone 1-column DOL page auto-populates them!
            Check(built.Pages[0].RecordedDolConfigs.Count == 3, "3 DOL columns on page 0");
            Check(built.Pages[0].RecordedDolConfigs.All(c => String.IsNullOrWhiteSpace(c.FieldLocationCaption)), "multi-column DOL keeps compact layout");
            Check(built.Pages[1].RecordedDolConfigs.Count == 1, "1 standalone DOL column on page 1");
            Check(!String.IsNullOrWhiteSpace(built.Pages[1].RecordedDolConfigs[0].FieldLocationCaption), "standalone DOL gets default FieldLocationCaption");
            Check(built.Pages[1].RecordedDolConfigs[0].NoteLines != null && built.Pages[1].RecordedDolConfigs[0].NoteLines.Length >= 3, "standalone DOL gets default spec NoteLines");
            // Standalone DOL visual center (locLeft = x-53, noteRight = x+176 -> visual mid = x+61.5) must be within 8 mm of page center!
            double dolX = built.Pages[1].RecordedDolConfigs[0].Origin.X;
            double batchMidX = (batch.BottomLeft.X + batch.TopRight.X) / 2.0;
            Check(Math.Abs((dolX + 76.0) - batchMidX) <= 4.0,
                "Standalone DOL + note box must shift left (-16 mm) so visual assembly centers within 4 mm of page center");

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
            var srvCfg = MakeServo(1, true);
            srvCfg.KitNote = "配套套件: 驱动 + 1.5kW 电机 + 5m 预制线束";
            var pSrv = D.CreatePage(proj, "P1", "c01", "55", "Servo");
            var rSrv = D.AddServoDrivePage(pSrv, srvCfg);
            Check(rSrv.Ports.ContainsKey("servo.sto:STO1") && rSrv.Ports.ContainsKey("servo.sto:STO2") &&
                  rSrv.Ports.ContainsKey("servo.enc.drv:E1") && rSrv.Ports.ContainsKey("motor.brake:0") &&
                  rSrv.Cables.Count == 2, "Servo composite power + encoder harness");
            // Verify dynamic elastic servo partitions for MakeServo(1, true):
            // 3 active top groups (POWER, Control Power, STO Function Terminal) + 4 active bottom groups
            // (Brake Cmd, MOTOR, Encoder, EtherCAT derived from ECAT_IN/OUT) — ZERO fake Profinet or blank Digital Out!
            var srvLabels = pSrv.Labels.Select(l => l.Content).ToArray();
            foreach (string section in new[]
            {
                "POWER", "Control Power", "STO Function Terminal",
                "Brake Cmd", "MOTOR", "Encoder", "EtherCAT"
            })
            {
                Check(srvLabels.Contains(section), "Missing dynamic servo partition section label: " + section);
            }
            Check(!srvLabels.Contains("Profinet") && !srvLabels.Contains("Digital Out") && !srvLabels.Contains("Control / Pulse IN"),
                "Unconfigured partitions must NOT appear as empty blank boxes on partial servo");
            Check(srvLabels.Contains(srvCfg.KitNote), "Servo KitNote must be rendered");
            Check(pSrv.Rectangles.Count >= 8, "7 active inner partition sub-frames + 1 bottom-right engineering note card");

            // Verify FULL R05 8-partition servo (4 top + 4 bottom groups -> full >= 232 mm chassis & 8 sub-frames)
            var fullR05Srv = MakeServo(1, false);
            fullR05Srv.DriveTag = "=P1+c01-56SD9";
            fullR05Srv.Sto.Side = D.PinEdgeSide.Bottom;
            fullR05Srv.AuxControlPins = new[]
            {
                new D.VfdControlPin { Pin = "DI1", SignalNet = "SRV_EN", Side = D.PinEdgeSide.Top },
                new D.VfdControlPin { Pin = "DO1", SignalNet = "SRV_RDY", Side = D.PinEdgeSide.Bottom }
            };
            fullR05Srv.NetworkPorts = new[]
            {
                new D.DriveNetworkPort { PortPin = "X150P1", PeerNet = "PN_SRV_P1", Side = D.PinEdgeSide.Top },
                new D.DriveNetworkPort { PortPin = "X150P2", PeerNet = "PN_SRV_P2", Side = D.PinEdgeSide.Top }
            };
            var pFullR05 = D.CreatePage(proj, "P1", "c01", "55F", "Servo Full 8-Partition");
            var rFullR05 = D.AddServoDrivePage(pFullR05, fullR05Srv);
            Check(rFullR05.Ports["drive.box.right"].X - rFullR05.Ports["drive.box.left"].X >= 232.0 - 0.01,
                "Full 4+4 R05 servo must preserve >= 232 mm partitioned chassis width");
            var fullLabels = pFullR05.Labels.Select(l => l.Content).ToArray();
            foreach (string sec in new[] { "POWER", "Control Power", "Control / Pulse IN", "Profinet", "MOTOR", "Encoder", "Digital Out", "STO Function Terminal" })
                Check(fullLabels.Contains(sec), "Full R05 servo missing partition: " + sec);

            // Verify minimal V90/ASDA elastic servo (Power + Motor + Encoder only -> compact width < 140 mm, 3 active partitions)
            var minSrv = new D.ServoDriveConfig
            {
                BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260), GridMm = 4,
                PowerSupply = D.DrivePowerSupplyKind.ThreePhase,
                DriveTag = "=P1+c01-59SD1", DriveDescription = "紧凑型脉冲伺服",
                BreakerTag = "=P1+c01-59QF1",
                PowerIncomingNets = new[] { "1L1", "1L2", "1L3" }, EarthIncomingNet = "PE",
                PowerInputPins = new[] { "L1", "L2", "L3" }, InputEarthPin = "PE",
                MotorTag = "=P1+f01-59M1", MotorDescription = "紧凑伺服电机",
                PowerCableTag = "=P1+c01-59W1", PowerCableType = "4G1.5",
                PowerCableCores = new[] { "U", "V", "W", "GNYE" },
                Encoder = new D.ServoEncoderConfig
                {
                    CableTag = "=P1+c01-59W2", CableType = "ENC 4x0.25",
                    DrivePins = new[] { "E1", "E2", "E3", "E4" },
                    MotorEncoderPins = new[] { "1", "2", "3", "4" },
                    CoreIds = new[] { "5V", "0V", "SD+", "SD-" }
                }
            };
            var pMinSrv = D.CreatePage(proj, "P1", "c01", "55M", "Minimal Servo");
            var rMinSrv = D.AddServoDrivePage(pMinSrv, minSrv);
            double minSrvW = rMinSrv.Ports["drive.box.right"].X - rMinSrv.Ports["drive.box.left"].X;
            Check(minSrvW < 140.0, "Minimal servo without Brake/STO/ControlPower/Network must stay elastic (<140 mm), got " + minSrvW);
            var minLabels = pMinSrv.Labels.Select(l => l.Content).ToArray();
            Check(minLabels.Contains("POWER") && minLabels.Contains("MOTOR") && minLabels.Contains("Encoder"),
                "Minimal servo renders only its 3 active partitions");
            Check(!minLabels.Contains("STO Function Terminal") && !minLabels.Contains("Profinet") && !minLabels.Contains("Digital Out"),
                "Minimal servo must eliminate empty blank partitions");

            // [MAJOR #12] + [MINOR #16] Regression: Pure power-only minimal servo (no Brake, no Encoder, no STO)
            // with long Chinese DriveDescription must:
            // (1) wrap DriveDescription strictly inside box width and shift PartNumber (20100) below wrapped lines,
            // (2) recenter the collapsed [drive..noteCard] layout horizontally near sheet midpoint (~210 mm),
            // (3) omit stale Encoder & STO lines from default HarnessCheckNotes!
            var bareSrv = new D.ServoDriveConfig
            {
                BottomLeft = new PointD(40, 56), TopRight = new PointD(402, 268), GridMm = 4,
                PowerSupply = D.DrivePowerSupplyKind.ThreePhase,
                DriveTag = "=CELL01+MCC1-50SD1",
                DrivePart = "INO.SV660FS5R5I-FS",
                DriveDescription = "高精度单轴伺服驱动器纯动力主控模块（一号工位极简配置）",
                BreakerTag = "=CELL01+MCC1-50QF1",
                BreakerPart = "SE.GV2ME10",
                BreakerDescription = "一号伺服驱动器前端三相热磁式动力保护断路器开关",
                PowerIncomingNets = new[] { "1L1", "1L2", "1L3" }, EarthIncomingNet = "PE",
                PowerInputPins = new[] { "L1", "L2", "L3" }, InputEarthPin = "PE1",
                MotorTag = "=CELL01+ST01-50M1",
                MotorPart = "INO.MS1H4-75B30CB",
                MotorDescription = "一号工位高精度交流永磁同步伺服驱动执行电机（无抱闸）",
                PowerCableTag = "=CELL01+MCC1-50W1",
                PowerCableType = "4G1.5 屏蔽动力缆",
                PowerCableCores = new[] { "1", "2", "3", "GNYE" }
            };
            var pBareSrv = D.CreatePage(proj, "CELL01", "MCC1", "50B", "Bare Minimal Servo");
            var rBareSrv = D.AddServoDrivePage(pBareSrv, bareSrv);
            var bareBox = rBareSrv.Functions.OfType<BoxedDevice>().Single(b => b.Name == bareSrv.DriveTag);
            Check(bareBox.Description != null && bareBox.Description.Contains("\n"),
                "Long DriveDescription on narrow 48 mm bare servo must wrap onto multiple lines");
            var bareDescPp = bareBox.PropertyPlacements.Single(p => p.IsVisible && p.DisplayedProperty.AsInt == 20011);
            var barePartPp = bareBox.PropertyPlacements.Single(p => p.IsVisible && p.DisplayedProperty.AsInt == 20100);
            int bareDescLineCount = bareBox.Description.Split('\n').Length;
            Check(bareDescPp.Location.Y - barePartPp.Location.Y >= bareDescLineCount * 2.4,
                "Wrapped DriveDescription must push PartNumber (20100) cleanly below all wrapped lines");
            double bareBoxLeft = rBareSrv.Ports["drive.box.left"].X;
            Check(bareBoxLeft < 192.0,
                "Collapsed bare servo must shift left to recenter combined drive+noteCard layout, got drawLeft=" +
                bareBoxLeft.ToString("0.0", CultureInfo.InvariantCulture));
            var bareNoteRect = pBareSrv.Rectangles.OrderByDescending(r => r.TopRight.X).First();
            double bareMidX = ((bareBoxLeft - 68.0) + bareNoteRect.TopRight.X) / 2.0;
            Check(Math.Abs(bareMidX - 210.0) <= 15.0,
                "Collapsed bare servo combined horizontal center must stay within +/-15 mm of 210 mm, got " +
                bareMidX.ToString("0.0", CultureInfo.InvariantCulture));
            var bareNoteTexts = pBareSrv.Labels.Select(l => l.Content).ToArray();
            Check(!bareNoteTexts.Any(t => t.Contains("编码器") || t.Contains("STO") || t.Contains("安全与使能联锁")),
                "Default note card for bare servo without Encoder/STO must omit stale Encoder and STO lines");
            Check(bareNoteTexts.Any(t => t.Contains("1. 主电源与电机动力")) &&
                  bareNoteTexts.Any(t => t.Contains("2. 屏蔽与接地")),
                "Default note card for bare servo must keep sequential 1. power and 2. shielding notes");

            // Verify narrow-frame coilOnRight == false brake coil NEVER collides with left-side brake contact
            var narrowBrkSrv = MakeServo(2, true);
            narrowBrkSrv.BottomLeft = new PointD(20, 40);
            narrowBrkSrv.TopRight = new PointD(276, 260);
            narrowBrkSrv.DriveTag = "=P1+c01-59SD2";
            narrowBrkSrv.BreakerTag = "=P1+c01-59QF2";
            narrowBrkSrv.PowerCableTag = "=P1+c01-59W3";
            narrowBrkSrv.MotorTag = "=P1+f01-59M2";
            narrowBrkSrv.Encoder.CableTag = "=P1+c01-59W4";
            narrowBrkSrv.Brake.RelayTag = "=P1+c01-59KA2";
            var pNarrowBrk = D.CreatePage(proj, "P1", "c01", "55N", "Narrow Brake Servo");
            var rNarrowBrk = D.AddServoDrivePage(pNarrowBrk, narrowBrkSrv);
            var nCoil = rNarrowBrk.Functions.Single(f => f.Symbol == "K");
            var nContact = rNarrowBrk.Functions.Single(f => f.Symbol == "S");
            bool hSep = nCoil.Location.X <= nContact.Location.X - 24.0 + 0.01 || nCoil.Location.X >= rNarrowBrk.Ports["drive.box.right"].X;
            bool vSep = Math.Abs(nCoil.Location.Y - nContact.Location.Y) >= 40.0;
            Check(hSep || vSep, "When coilOnRight==false, brake coil must stay >= 6*grid left of contact or on a separate Y tier");

            // Verify DrivePowerSupplyKind.DcBus on both VFD (without breaker) and Servo (with 2P breaker)
            var dcVfd = MakeSinglePhase220Vfd(true);
            dcVfd.PowerSupply = D.DrivePowerSupplyKind.DcBus;
            dcVfd.DriveTag = "=P1+c01-58DCVFD";
            dcVfd.BreakerTag = null;
            dcVfd.BreakerDescription = null;
            dcVfd.PowerIncomingNets = new[] { "DC+", "DC-" };
            dcVfd.PowerInputPins = new[] { "DC+", "DC-" };
            dcVfd.ControlPins = new[] { new D.VfdControlPin { Pin = "DI1", SignalNet = "PE_SENSOR", Description = "光电传感器使能输入", Side = D.PinEdgeSide.Top } };
            var pDcVfd = D.CreatePage(proj, "P1", "c01", "53D", "DC Bus VFD");
            var rDcVfd = D.AddVfdDrivePage(pDcVfd, dcVfd);
            Check(!rDcVfd.Functions.Any(f => f.Symbol.StartsWith("FA", StringComparison.Ordinal)), "DC-bus VFD works without upstream breaker");
            Check(rDcVfd.Ports.ContainsKey("in.phase.1") && rDcVfd.Ports.ContainsKey("in.phase.2"), "DC-bus VFD wires DC+/DC- directly");

            var dcSrv = MakeServo(4, false);
            dcSrv.PowerSupply = D.DrivePowerSupplyKind.DcBus;
            dcSrv.DriveTag = "=P1+c01-58DCSRV";
            dcSrv.BreakerTag = null;
            dcSrv.BreakerDescription = null;
            dcSrv.PowerIncomingNets = new[] { "UD+", "UD-" };
            dcSrv.PowerInputPins = new[] { "UD+", "UD-" };
            var pDcSrv = D.CreatePage(proj, "P1", "c01", "55D", "DC Bus Servo");
            var rDcSrv = D.AddServoDrivePage(pDcSrv, dcSrv);
            Check(!rDcSrv.Functions.Any(f => f.Symbol.StartsWith("FA", StringComparison.Ordinal)), "DC-bus Servo works without upstream breaker");
            Check(rDcSrv.Ports.ContainsKey("servo.in.1") && rDcSrv.Ports.ContainsKey("servo.in.2"), "DC-bus Servo wires UD+/UD- directly");
            Check(pSrv.Lines.Count >= 2, "Diagonal core-count slash lines on power & encoder trunks");
            Check(pSrv.LocationBoxes.Count == 1 && pSrv.LocationBoxes[0].BorderGraphics.Pen.ColorId == 134 &&
                  pSrv.LocationBoxes[0].BorderGraphics.Pen.StyleId == 1, "Cyan dashed field LocationBox around servo motor");
            Check(srvLabels.Any(t => t.Contains("伺服线束与接线核对说明")), "Auto-populated bottom-right HarnessCheckNotes card");
            // Verify zero-overlap servo layout fixes:
            // (a) Motor tag/desc centered BELOW M3~ circle (never colliding with left brake box)
            var srvMotor = rSrv.Functions.Single(f => f.Symbol == "M3_1");
            var motorTagProp = srvMotor.PropertyPlacements.Single(p => p.IsVisible && p.DisplayedProperty.AsInt == 20010);
            Check(motorTagProp.Location.Y <= -12.0 && motorTagProp.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.TopCenter,
                "Servo motor tag must sit centered BELOW M3~ circle");
            // (b) Brake relay coil moved to RIGHT of drive away from left-side NO contact 11/14
            var brkCoil = rSrv.Functions.Single(f => f.Symbol == "K");
            var brkContact = rSrv.Functions.Single(f => f.Symbol == "S");
            Check(brkCoil.Location.X > rSrv.Ports["drive.box.right"].X && brkContact.Location.X < rSrv.Ports["drive.box.left"].X,
                "Brake relay coil must sit on RIGHT of drive separated from left-side 11/14 contact");

            // Verify custom HarnessCheckNotes + FieldLocationCaption + VFD NoteLines
            var customSrvCfg = MakeServo(4, false);
            customSrvCfg.Encoder.EncoderPart = "CAT.ENC.V3";
            customSrvCfg.FieldLocationCaption = "现场工位A（轴4执行单元）";
            customSrvCfg.HarnessCheckNotes = new[] { "核对项A: 屏蔽层压接", "核对项B: 编码器插头锁紧" };
            var pSrvCustom = D.CreatePage(proj, "P1", "c01", "56", "Servo Custom");
            var rSrvCustom = D.AddServoDrivePage(pSrvCustom, customSrvCfg);
            Check(pSrvCustom.Labels.Any(l => l.Content == "现场工位A（轴4执行单元）"), "Custom FieldLocationCaption rendered");
            Check(pSrvCustom.Labels.Any(l => l.Content == "核对项A: 屏蔽层压接"), "Custom HarnessCheckNotes rendered");
            var encBoxObj = rSrvCustom.Functions.OfType<BoxedDevice>().Single(b => b.Description == customSrvCfg.Encoder.EncoderDescription);
            var encPartProp = encBoxObj.PropertyPlacements.Single(p => p.IsVisible && p.DisplayedProperty.AsInt == 20100);
            Check(encPartProp.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.BottomCenter &&
                  encPartProp.Location.Y <= 9.0, "Encoder part number must sit centered in lower half of encoder box below top pins");

            var vfdWithNotes = MakeMd500Vfd(4, 0);
            vfdWithNotes.NoteLines = new[] { "载波频率: 8kHz", "加速时间: 3.0s" };
            var pVfdNotes = D.CreatePage(proj, "P1", "c01", "54", "VFD Notes");
            D.AddVfdDrivePage(pVfdNotes, vfdWithNotes);
            Check(pVfdNotes.Rectangles.Count >= 1 && pVfdNotes.Labels.Any(l => l.Content == "载波频率: 8kHz"), "VFD NoteLines card rendered");

            // Verify real vendor RT=1 macro priority + multi-cluster section-aware pin disambiguation + fallback
            string tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "eplan_drive_macro_test_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            try
            {
                string wideServoMacro = System.IO.Path.Combine(tmpDir, "MOCK_WIDE_VENDOR_SERVO.ema");
                string multiClusterServo = System.IO.Path.Combine(tmpDir, "MOCK_MULTI_CLUSTER_SERVO.ema");
                string validServoMacro = System.IO.Path.Combine(tmpDir, "MOCK_VALID_SERVO.ema");
                string validVfdMacro = System.IO.Path.Combine(tmpDir, "MOCK_VALID_VFD.ema");
                string badMacro = System.IO.Path.Combine(tmpDir, "MOCK_BAD_MACRO.ema");
                System.IO.File.WriteAllText(wideServoMacro, "stub");
                System.IO.File.WriteAllText(multiClusterServo, "stub");
                System.IO.File.WriteAllText(validServoMacro, "stub");
                System.IO.File.WriteAllText(validVfdMacro, "stub");
                System.IO.File.WriteAllText(badMacro, "stub");

                // Wide 296 mm vendor servo macro on default orchestrator frame (40,56)-(402,268) with Brake + Encoder + STO:
                // Verify (1) KA1 coil stays on RIGHT of drive, (2) left margin stays clear, (3) motor lowest label sits
                // comfortably INSIDE cyan LocationBox above bottom border, (4) docked top child pin labels are NOT reset
                // by SwitchLocalPropertyPlacements(true) while undocked stray outline-crossing labels are moved inside!
                var wideCfg = MakeServo(8, true);
                wideCfg.BottomLeft = new PointD(40, 56);
                wideCfg.TopRight = new PointD(402, 268);
                wideCfg.DrivePart = "CAT.SRV.WIDE";
                wideCfg.DriveMacroPath = wideServoMacro;
                wideCfg.ControlPowerPins = null;
                wideCfg.ControlPowerNets = null;
                wideCfg.NetworkPorts = null;
                wideCfg.Brake.DriveBrakeCommandPins = null;
                wideCfg.Brake.CoilCommandNet = "24V0106";
                wideCfg.Brake.CoilReturnNet = "0V0106";
                wideCfg.Encoder.DrivePins = new[] { "1", "2", "5", "6" };
                wideCfg.Sto = new D.ServoStoConfig
                {
                    Channel1Pin = "STO1", Channel1Net = "STO01",
                    Channel2Pin = "STO2", Channel2Net = "STO02",
                    CommonPins = new[] { "1" }, CommonNets = new[] { "0V0106" },
                    Side = D.PinEdgeSide.Bottom
                };
                var pWide = D.CreatePage(proj, "P1", "c01", "57W", "Servo Wide Vendor Macro");
                var rWide = D.AddServoDrivePage(pWide, wideCfg);
                Check(rWide.Functions.Any(f => f.Symbol == "VENDOR_WIDE_SERVO"), "296 mm wide vendor servo macro must fit & insert");
                var wideBox = rWide.Functions.OfType<BoxedDevice>().Single(b => b.Symbol == "VENDOR_WIDE_SERVO");
                var wideCoil = rWide.Functions.Single(f => f.Symbol == "K");
                var wideContact = rWide.Functions.Single(f => f.Symbol == "S");
                Check(wideCoil.Location.X > rWide.Ports["drive.box.right"].X && wideCoil.Location.X <= wideCfg.TopRight.X - 6.0,
                    "Brake relay coil must sit cleanly on RIGHT of 296 mm wide vendor servo drive");
                Check(wideContact.Location.X >= wideCfg.BottomLeft.X + 8.0 && wideContact.Location.X < rWide.Ports["drive.box.left"].X,
                    "Brake NO contact must stay inside left boundary and clear of wide drive box");
                var wideMotor = rWide.Functions.Single(f => f.Symbol == "M3_1");
                var wideLocBox = pWide.LocationBoxes.Single();
                double wideLowestMotorPropY = wideMotor.PropertyPlacements.Where(p => p.IsVisible)
                    .Min(p => wideMotor.Location.Y + p.Location.Y - p.Height);
                Check(wideLowestMotorPropY >= wideLocBox.BottomLeft.Y + 4.0,
                    "Motor tag/description/part must sit strictly INSIDE cyan field LocationBox with >= 4 mm bottom padding");
                Check(wideLocBox.BottomLeft.Y >= wideCfg.BottomLeft.Y + 4.0,
                    "Cyan field LocationBox bottom must stay inside frame margin");
                // Child DCP pins with vendor-authored docked placements must NOT have SwitchLocalPropertyPlacements(true) called!
                var dockedPin10 = rWide.Functions.Single(f => f.Symbol == "DCP" && f.Pins.Length == 1 && f.Pins[0].Name == "10");
                Check(!dockedPin10.UseLocalPropertyPlacements,
                    "Vendor child DCP pin with docked 20036/20039 must NOT call SwitchLocalPropertyPlacements(true)");
                var strayPin9 = rWide.Functions.Single(f => f.Symbol == "DCP" && f.Pins.Length == 1 && f.Pins[0].Name == "9");
                var strayDesc = strayPin9.PropertyPlacements.Single(p => p.DisplayedProperty.AsInt == 20039);
                Check(strayPin9.Location.Y + strayDesc.Location.Y < wideBox.TopRight.Y - 2.0,
                    "Stray undocked top-pin 20039 crossing drive top outline must be moved cleanly inside drive box");
                // Built-in servo holding brake (no separate BrakePart) must be IsMainFunction = false (0 missingPartNr)
                var wideBrakeBox = rWide.Functions.OfType<BoxedDevice>().Single(b => b.Description == wideCfg.Brake.BrakeDescription);
                Check(!wideBrakeBox.IsMainFunction && String.IsNullOrEmpty(wideBrakeBox.PartNumber),
                    "Built-in servo brake without BrakePart must be IsMainFunction=false to avoid missingPartNr & BOM double-count");
                // Far-left BrakeSupplyNet and BrakeReturnNet IPs must be vertically staggered by 8 mm and clear of drive left wall
                var brkSupPt = rWide.Ports["brake.supply"];
                var brkRetPt = rWide.Ports["brake.return"];
                Check(Math.Abs((brkSupPt.Y - brkRetPt.Y) - 8.0) < 0.01,
                    "BrakeReturnNet IP must stagger -8 mm vertically below BrakeSupplyNet IP");
                Check(rWide.Ports["drive.box.left"].X - brkRetPt.X >= 8.0 - 0.01,
                    "BrakeReturnNet IP must sit >= 8 mm left of drive box left wall");

                // Multi-cluster servo macro where bare pins "1" and "2" repeat in BOTH Encoder AND STO clusters!
                var mcCfg = MakeServo(7, false);
                mcCfg.DrivePart = "CAT.SRV.DEMO";
                mcCfg.DriveMacroPath = multiClusterServo;
                mcCfg.NetworkPorts = null;
                mcCfg.Encoder.DrivePins = new[] { "1", "2", "5", "6" };
                mcCfg.Sto = new D.ServoStoConfig
                {
                    Channel1Pin = "STO1", Channel1Net = "STO_CH1",
                    Channel2Pin = "STO2", Channel2Net = "STO_CH2",
                    CommonPins = new[] { "1", "2" }, CommonNets = new[] { "0V_STO", "24V_STO" },
                    Side = D.PinEdgeSide.Bottom
                };
                var pMc = D.CreatePage(proj, "P1", "c01", "57M", "Servo Multi-Cluster Macro");
                var rMc = D.AddServoDrivePage(pMc, mcCfg);
                var mcMacroBox = rMc.Functions.Single(f => f.Symbol == "VENDOR_MULTI_CLUSTER_SERVO");
                Check(!mcMacroBox.PropertyPlacements.Any(p => p.IsVisible && p.DisplayedProperty.AsInt == 20100),
                    "Duplicate ShowPart (20100) must be suppressed on real vendor drive macro");
                Check(rMc.Ports["servo.out:PE"].X < rMc.Ports["servo.enc.drv:1"].X,
                    "Encoder pin 1 (+5V) must sit strictly right of Motor PE cluster");
                Check(rMc.Ports["servo.enc.drv:6"].X < rMc.Ports["servo.sto:1"].X,
                    "Encoder pin 6 (PS-) must sit strictly LEFT of STO pin 1 (COM-) — never cross-wired onto STO!");
                Check(Math.Abs(rMc.Ports["servo.enc.drv:1"].X - rMc.Ports["servo.sto:1"].X) >= 80.0,
                    "Encoder bare pin 1 and STO bare pin 1 must resolve to completely separate physical X-clusters");

                var srvMacroCfg = MakeServo(5, true);
                srvMacroCfg.DriveMacroPath = validServoMacro;
                srvMacroCfg.Brake.BrakePart = "CAT.BRK.EXT";
                var pSrvMacro = D.CreatePage(proj, "P1", "c01", "57", "Servo Macro");
                var rSrvMacro = D.AddServoDrivePage(pSrvMacro, srvMacroCfg);
                Check(rSrvMacro.Functions.Any(f => f.Symbol == "VENDOR_SERVO_MACRO"), "Vendor RT=1 servo macro prioritized");
                Check(!pSrvMacro.Labels.Any(l => l.Content == "STO Function Terminal"), "Parametric partition skipped when vendor macro succeeds");
                Check(rSrvMacro.Ports.ContainsKey("servo.in:L1") && rSrvMacro.Ports.ContainsKey("servo.out:U") && rSrvMacro.Ports.ContainsKey("servo.enc.drv:E1"),
                    "Vendor servo macro pins discovered and wired");
                var extBrakeBox = rSrvMacro.Functions.OfType<BoxedDevice>().Single(b => b.Description == srvMacroCfg.Brake.BrakeDescription);
                Check(extBrakeBox.IsMainFunction && extBrakeBox.PartNumber == "CAT.BRK.EXT",
                    "Separate external BrakePart must keep brakeBox IsMainFunction=true and bind BrakePart");

                var srvFallbackCfg = MakeServo(6, false);
                srvFallbackCfg.DriveMacroPath = badMacro;
                var pSrvFallback = D.CreatePage(proj, "P1", "c01", "59", "Servo Fallback");
                var rSrvFallback = D.AddServoDrivePage(pSrvFallback, srvFallbackCfg);
                Check(!rSrvFallback.Functions.Any(f => f.Symbol == "VENDOR_BAD_MACRO"), "Bad macro rolled back");
                Check(pSrvFallback.Labels.Any(l => l.Content == "POWER"), "Fallback renders R05 partitioned servo");

                var vfdMacroCfg = MakeMd500Vfd(5, 0);
                vfdMacroCfg.DriveMacroPath = validVfdMacro;
                var pVfdMacro = D.CreatePage(proj, "P1", "c01", "50", "VFD Macro");
                var rVfdMacro = D.AddVfdDrivePage(pVfdMacro, vfdMacroCfg);
                Check(rVfdMacro.Functions.Any(f => f.Symbol == "VENDOR_VFD_MACRO"), "Vendor RT=1 VFD macro prioritized");
                Check(rVfdMacro.Ports.ContainsKey("vfd.in:R") && rVfdMacro.Ports.ContainsKey("vfd.out:U"), "Vendor VFD macro pins wired");

                // Cross-brand RT=1 macro: variant 4 probing, connector-prefixed X2:T1/T2/T3 motor pins,
                // Yaskawa/Mitsubishi encoder aliases, Schneider/ABB STO aliases, and Left/Right side edge pins!
                string xbrandMacro = System.IO.Path.Combine(tmpDir, "MOCK_CROSSBRAND_V4.ema");
                System.IO.File.WriteAllText(xbrandMacro, "stub");
                var xbCfg = MakeServo(9, false);
                xbCfg.DriveTag = "=P1+c01-59XB1";
                xbCfg.DriveMacroPath = xbrandMacro;
                xbCfg.DriveMacroVariant = 0; // must probe 0..15 to discover variant 4
                xbCfg.PowerInputPins = new[] { "L1", "L2", "L3" };
                xbCfg.ControlPowerPins = new[] { "24V", "0V" };
                xbCfg.MotorOutputPins = new[] { "U", "V", "W", "PE" };
                xbCfg.Encoder.DrivePins = new[] { "+5V", "0V", "PS+", "PS-" };
                xbCfg.Sto = new D.ServoStoConfig
                {
                    Channel1Pin = "STO1", Channel1Net = "XB_STO1",
                    Channel2Pin = "STO2", Channel2Net = "XB_STO2",
                    CommonPins = new[] { "SCOM" }, CommonNets = new[] { "0V_STO" },
                    Side = D.PinEdgeSide.Bottom
                };
                xbCfg.NetworkPorts = new[]
                {
                    new D.DriveNetworkPort { PortPin = "P1", PeerNet = "PN_XB_P1", Side = D.PinEdgeSide.Bottom },
                    new D.DriveNetworkPort { PortPin = "P2", PeerNet = "PN_XB_P2", Side = D.PinEdgeSide.Bottom }
                };
                var pXb = D.CreatePage(proj, "P1", "c01", "57X", "Cross-Brand Macro V4");
                var rXb = D.AddServoDrivePage(pXb, xbCfg);
                Check(rXb.Functions.Any(f => f.Symbol == "VENDOR_CROSSBRAND_V4"), "Cross-brand variant 4 macro resolved via 0..15 probe");
                Check(rXb.Interruptions.Any(ip => ip.Name == "24V0103" && ip.Symbol == "BPIN" && ip.Variant == 2),
                    "Left-edge control power macro pin wired with Left interruption");
                Check(rXb.Interruptions.Any(ip => ip.Name == "PN_XB_P1" && ip.Symbol == "BP" && ip.Variant == 0),
                    "Right-edge network port macro pin wired with Right interruption");
            }
            finally
            {
                try { System.IO.Directory.Delete(tmpDir, true); } catch (System.IO.IOException) { }
            }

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

            // 5-wire inlet with SPD — default R05BottomUp layout
            var in5 = MakeInlet5Wire(true);
            Check(in5.LayoutStyle == D.AcInletLayoutStyle.R05BottomUp, "default LayoutStyle is R05BottomUp");
            D.ValidateMainAcInletConfig(in5);
            var p5 = D.CreatePage(proj, "P1", "c01", "10", "5-wire inlet");
            var res5 = D.AddMainAcInlet(p5, in5);
            Check(res5.Terminals.Count == 5, "5-wire terminals");
            Check(res5.Terminals[4].KindName == "ProtectiveEarth", "5th terminal is PE");
            Check(res5.Interruptions.Count == 5, "5 outgoing interruptions");
            Check(res5.Interruptions.Count(ip => ip.IsStarSource) == 2, "2 star sources (1L1, PE)");
            Check(p5.Rectangles.Count >= 1 && p5.Lines.Count >= 3, "R05 warning box rectangle + 3-segment lightning bolt");
            Check(p5.Labels.Any(l => l.Content == "小心!"), "R05 warning box title");
            Check(p5.Labels.Any(l => l.Content == "3/N/PE AC380V 50Hz  TN-S"), "Auto-defaulted 3-phase SupplyCaption");
            var fa3 = res5.Functions.First(f => f.Symbol == "FA3");
            Check(res5.Terminals[0].Location.Y < fa3.Location.Y, "R05BottomUp places incoming terminals BELOW main breaker");
            Check(res5.Interruptions.All(ip => ip.Location.Y > fa3.Location.Y && ip.Location.X <= in5.TopRight.X - 18 + 0.01),
                "R05BottomUp runs top staggered busbars ABOVE breaker to right-facing interruptions");
            Check(res5.Ports["out:N"].Y - res5.Ports["out:PE"].Y >= 16.0 - 0.01,
                "R05BottomUp maintains >= 16 mm vertical gap between N and PE busbars for star-source cross-refs");
            var peExitIp = res5.Interruptions.Single(ip => ip.Name == "PE");
            var peXrefProp = peExitIp.PropertyPlacements.Single(p => p.DisplayedProperty.AsInt == 24301);
            Check(peXrefProp.Location.Y < 0 && peXrefProp.Justification == Eplan.EplApi.DataModel.Graphics.TextBase.JustificationType.TopLeft,
                "Star-source PE cross-ref grows downward below PE busbar away from N");
            Check(p5.AllPlacements.Any(s => s.Symbol == "CO" && s.Variant == 0), "Top busbars use native right-turning CO corners");
            Check(res5.Ports.ContainsKey("spd:PE") && res5.Ports.ContainsKey("spd:L1"), "SPD placed");

            // R05BottomUp without optional UpstreamTag / CableTag (pure cabinet bottom terminals -> breaker -> top busbars)
            var in5NoUpstream = MakeInlet5Wire(false);
            in5NoUpstream.UpstreamTag = null;
            in5NoUpstream.CableTag = null;
            in5NoUpstream.SupplyCaption = "3/N/PE AC400V 50Hz TN-S 客户进线";
            var p5NoUp = D.CreatePage(proj, "P1", "c01", "10B", "5-wire R05 minimal");
            var res5NoUp = D.AddMainAcInlet(p5NoUp, in5NoUpstream);
            Check(res5NoUp.Terminals.Count == 5 && res5NoUp.Cables.Count == 0 && res5NoUp.Interruptions.Count == 5,
                "R05BottomUp works cleanly without optional UpstreamTag/CableTag");
            Check(p5NoUp.Labels.Any(l => l.Content == "3/N/PE AC400V 50Hz TN-S 客户进线"), "Custom SupplyCaption rendered");

            // Explicit legacy TopDown layout still works identically
            var in5TopDown = MakeInlet5Wire(true);
            in5TopDown.LayoutStyle = D.AcInletLayoutStyle.TopDown;
            var p5TopDown = D.CreatePage(proj, "P1", "c01", "10C", "5-wire TopDown");
            var res5TopDown = D.AddMainAcInlet(p5TopDown, in5TopDown);
            Check(p5TopDown.Warnings.Count == 1, "TopDown warning box created");
            var fa3TopDown = res5TopDown.Functions.First(f => f.Symbol == "FA3");
            Check(res5TopDown.Terminals[0].Location.Y > fa3TopDown.Location.Y, "TopDown places terminals ABOVE main breaker");

            // 3-wire inlet (default FA2 and explicit FA1)
            var in3 = MakeInlet3Wire();
            D.ValidateMainAcInletConfig(in3);
            var p3 = D.CreatePage(proj, "P1", "c01", "11", "3-wire inlet");
            var res3 = D.AddMainAcInlet(p3, in3);
            Check(res3.Terminals.Count == 3, "3-wire terminals");
            Check(res3.Terminals[2].KindName == "ProtectiveEarth", "3rd terminal is PE");
            Check(res3.Interruptions.Count(ip => ip.IsStarSource) == 3, "3 star sources");
            Check(res3.Functions.Any(f => f.Symbol == "FA2"), "FA2 main breaker");
            Check(p3.Labels.Any(l => l.Content == "1/N/PE AC220V 50Hz  TN-S"), "Auto-defaulted 1-phase SupplyCaption");

            var in3SinglePole = MakeInlet3Wire();
            in3SinglePole.BreakerPoles = 1;
            D.ValidateMainAcInletConfig(in3SinglePole);

            // 4-wire 3P+PE inlet (AcInletSystem.ThreePhaseFourWire — no Neutral)
            var in4 = new D.MainAcInletConfig
            {
                BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260), GridMm = 4,
                System = D.AcInletSystem.ThreePhaseFourWire,
                StripTag = "=P1+c01-10XT4", Terminals = new[] { "L1", "L2", "L3", "PE" },
                BreakerTag = "=P1+c01-10QF4",
                OutgoingNets = new[] { "1L1", "1L2", "1L3", "PE" },
                StarSourceNets = new[] { "PE" },
                WarningText = "超长高压危险安全警告提示文字断开总进线断路器后进线端子侧仍然存在三相交流危险电压请勿触碰"
            };
            D.ValidateMainAcInletConfig(in4);
            var p4 = D.CreatePage(proj, "P1", "c01", "10D", "4-wire 3P+PE inlet");
            var res4 = D.AddMainAcInlet(p4, in4);
            Check(res4.Terminals.Count == 4 && res4.Terminals[3].KindName == "ProtectiveEarth" &&
                  !res4.Terminals.Any(t => t.KindName == "Neutral"),
                "ThreePhaseFourWire places 3 FeedThrough + 1 PE terminals with zero Neutral");
            Check(res4.Functions.Any(f => f.Symbol == "FA3"), "ThreePhaseFourWire uses 3P FA3 breaker");
            Check(p4.Labels.Any(l => l.Content == "3/PE AC380V 50Hz"), "ThreePhaseFourWire default caption");

            // Verify PlanAcFeederPagination reserves 8*grid right margin when splitting across multiple pages
            var tightFeeder = MakeFeederComb(5);
            tightFeeder.BottomLeft = new PointD(20, 40);
            tightFeeder.TopRight = new PointD(232, 260); // right - left = 212 mm
            tightFeeder.ContinueBusRight = false;
            var tightPlan = D.PlanAcFeederPagination(tightFeeder);
            Check(tightPlan.Length >= 2, "Tight feeder splits into >= 2 pages");
            var tightBuilt = D.BuildAcFeederPages(proj, tightFeeder);
            Check(tightBuilt.Pages.Count == tightPlan.Length, "Multi-page BuildAcFeederPages succeeds with 8*grid right margin reserved");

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
            Check(pRev.FinalizedStrips.Contains(revCfg.StripTag), "Reversing starter calls FinalizeTerminalStrip");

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
            Check(pSd.FinalizedStrips.Contains(sdCfg.StripTag), "Star-Delta starter calls FinalizeTerminalStrip");

            // DOL batch BuildDrivePages also calls FinalizeTerminalStrip
            var dolBatchRes = D.BuildDrivePages(proj, new D.DriveBatchConfig
            {
                Plant = "P1", Location = "c01", StartPageCounter = 70,
                BottomLeft = new PointD(20, 40), TopRight = new PointD(380, 260),
                Entries = new[] { new D.DriveBatchEntry { Kind = D.DriveKind.DirectOnLine, Label = "输送1", DirectOnLine = MakeDol(1) } }
            });
            Check(dolBatchRes.Pages.Count == 1 && dolBatchRes.Pages[0].FinalizedStrips.Contains("=P1+c01-50XT1"),
                "DOL BuildDrivePages calls FinalizeTerminalStrip");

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
            Check(pSrv1p.CableWithCoresSpecs.Count == 1 && pSrv1p.CableWithCoresSpecs[0].FullTag == srv1p.Encoder.CableTag &&
                  pSrv1p.CableWithCoresSpecs[0].Crossings.Count == 4,
                "Encoder with UseStrandHarness==false must route through AddCableWithCores with 4 crossings");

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
            "AcInletLayoutStyle", "SupplyCaption", "MainAcInletConfig", "AddMainAcInlet", "StarSourceNets",
            "AcFeederBranch", "AcFeederCombConfig", "AddAcFeederComb", "BuildAcFeederPages",
            "VfdControlPin", "VfdDriveConfig", "AddVfdDrivePage", "ComputeVfdBoxLayout",
            "DriveMacroPath", "DriveMacroVariant", "NoteLines",
            "ServoDriveConfig", "AddServoDrivePage", "ComputeServoBoxLayout", "BrakePart",
            "KitNote", "FieldLocationCaption", "HarnessCheckNotes",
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
