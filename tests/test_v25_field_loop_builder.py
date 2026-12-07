"""Offline C# 5 tests for EplanSchematicDsl.FieldLoopBuilder (pagination, native IEC symbols, and API builds)."""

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
BUILDER_CS = KIT / "EplanSchematicDsl.FieldLoopBuilder.cs"
LAYOUT_CS = KIT / "EplanSchematicDsl.Layout.cs"
CSC = Path(os.environ.get("WINDIR", "")) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
POWERSHELL = shutil.which("pwsh") or shutil.which("powershell")


def strip_csharp_comments_and_strings(text: str) -> str:
    """Remove C# comments, char literals, and string literals for static C# 5 syntax checks."""
    pattern = re.compile(
        r'//[^\n]*'
        r'|/\*.*?\*/'
        r'|@"(?:""|[^"])*"'
        r'|"(?:\\.|[^"\\])*"'
        r"|'(?:\\.|[^'\\])*'",
        re.S,
    )
    return pattern.sub(" ", text)


def extract_pure_pagination_source(full_text: str) -> str:
    """Extract the pure EPLAN-host-free pagination types and methods from FieldLoopBuilder.cs."""
    start = full_text.index("        public enum FieldLoopKind")
    end = full_text.index("        public sealed class FieldLoopBatchResult")
    plan_start = full_text.index("        private sealed class PreparedFieldLoopItem")
    build_marker = full_text.index("        public static FieldLoopBatchResult BuildFieldLoopPages(")
    doc_start = full_text.rindex("        /// <summary>", 0, build_marker)
    return (
        "using System;\n"
        "using System.Collections.Generic;\n"
        "using System.Globalization;\n"
        "using System.Linq;\n"
        "namespace EplanEngineering.Runtime\n"
        "{\n"
        "    public static partial class EplanSchematicDsl\n"
        "    {\n"
        + full_text[start:end]
        + full_text[plan_start:doc_start]
        + "    }\n"
        "}\n"
    )


PURE_PAGINATION_HARNESS = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Dsl = EplanEngineering.Runtime.EplanSchematicDsl;

namespace EplanEngineering.Runtime
{
    public struct PointD
    {
        public double X;
        public double Y;
        public PointD(double x, double y) { X = x; Y = y; }
    }

    public static class EplanApiToolkit
    {
        public sealed class CableCoreMap { }
    }

    public static partial class EplanSchematicDsl
    {
        public enum TerminalKind { FeedThrough, ProtectiveEarth, Neutral }
        public enum SensorOutput { Pnp, Npn }
        public enum ButtonDiContact { PushButton, Selector, DoorSwitch, EmergencyStop, EmergencyStopAuxiliary }
        public enum FieldOutputSide { HighSide, LowSide }

        public sealed class FieldCableConfig
        {
            public string Tag, Type, PartNumber;
            public double? LengthMeters;
            public int WireCount;
            public string[] CoreIds;
            public EplanApiToolkit.CableCoreMap CoreMap = new EplanApiToolkit.CableCoreMap();
        }

        public sealed class ActuatedContactConfig
        {
            public string Symbol, FunctionDefinitionName, Evidence;
            public int Variant;
            public ButtonDiContact Actuator;
            public bool NormallyClosed;
        }

        public sealed class ValveRelayConfig
        {
            public string Tag, PartNumber, CoilCommonNet, ValveFeedNet;
            public string[] CoilPins, ContactPins;
            public bool NormallyClosed;
        }
    }
}

public static class FieldLoopPaginationSmoke
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("Assertion failed: " + message);
    }

    static void Near(double actual, double expected, string label)
    {
        Check(Math.Abs(actual - expected) < 1e-6,
            label + ": expected " + expected.ToString(CultureInfo.InvariantCulture) +
            " got " + actual.ToString(CultureInfo.InvariantCulture));
    }

    static void Reject<TException>(Action action, string reason) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new Exception("Expected " + typeof(TException).Name + " for: " + reason);
    }

    static Dsl.FieldLoopBatchConfig BaseConfig(Dsl.FieldLoopEntry[] entries)
    {
        return new Dsl.FieldLoopBatchConfig
        {
            Plant = "DEMO",
            Location = "C1",
            FieldLocation = "F1",
            Frame = "STANDARD_IEC_A4_LANDSCAPE",
            StartPageCounter = 200,
            PageTitlePrefix = "电磁阀回路",
            BottomLeft = new EplanEngineering.Runtime.PointD(16, 24),
            TopRight = new EplanEngineering.Runtime.PointD(360, 240),
            GridMm = 4,
            MaxColumnsPerPage = 8,
            MinColumnPitchMm = 32,
            Entries = entries
        };
    }

    static Dsl.FieldLoopEntry SingleValve(int idx, string locGroup = null, string desc = null)
    {
        string n = idx.ToString(CultureInfo.InvariantCulture);
        return new Dsl.FieldLoopEntry
        {
            Kind = Dsl.FieldLoopKind.SingleSolenoidValve,
            Tag = "-200YV" + n,
            Description = desc ?? ("夹紧阀" + n),
            PartNumber = "VALVE-32-24V",
            StripTag = "-200XT1",
            TerminalNumbers = new[] { (idx * 2 - 1).ToString(CultureInfo.InvariantCulture), (idx * 2).ToString(CultureInfo.InvariantCulture) },
            ControlNet = "DO_V" + n,
            CommonNet = "0V0101",
            LocationGroup = locGroup
        };
    }

    static Dsl.FieldLoopEntry DualCylinder(int idx, bool withFeedback = false, bool shared4Core = false, string locGroup = null)
    {
        string n = idx.ToString(CultureInfo.InvariantCulture);
        int baseTerm = (idx - 1) * 4 + 1;
        var entry = new Dsl.FieldLoopEntry
        {
            Kind = Dsl.FieldLoopKind.DualCoilCylinder,
            Tag = "-210YV" + n,
            Description = "推料气缸" + n,
            PartNumber = "VALVE-52-DOUBLE",
            StripTag = "-210XT1",
            TerminalNumbers = new[]
            {
                baseTerm.ToString(CultureInfo.InvariantCulture),
                (baseTerm + 1).ToString(CultureInfo.InvariantCulture),
                (baseTerm + 2).ToString(CultureInfo.InvariantCulture),
                (baseTerm + 3).ToString(CultureInfo.InvariantCulture)
            },
            ControlNet = "DO_CYL" + n + "_EXT",
            CoilBDoNet = "DO_CYL" + n + "_RET",
            CommonNet = "0V0101",
            SupplyNet = "24V0101",
            LocationGroup = locGroup
        };
        if (shared4Core)
        {
            entry.CableTag = "-210W" + n;
            entry.CableType = "4 x 0.5 mm²";
            entry.CableWireCount = 4;
            entry.CableCoreIds = new[] { "1", "2" };
            entry.CoilBCableCoreIds = new[] { "3", "4" };
        }
        if (withFeedback)
        {
            int fbTerm = (idx - 1) * 6 + 1;
            entry.FeedbackStripTag = "-211XT1";
            entry.ExtendFeedbackTag = "-210B" + n + "A";
            entry.ExtendFeedbackDiNet = "DI_CYL" + n + "_EXT";
            entry.ExtendFeedbackTerminalNumbers = new[]
            {
                fbTerm.ToString(CultureInfo.InvariantCulture),
                (fbTerm + 1).ToString(CultureInfo.InvariantCulture),
                (fbTerm + 2).ToString(CultureInfo.InvariantCulture)
            };
            entry.RetractFeedbackTag = "-210B" + n + "B";
            entry.RetractFeedbackDiNet = "DI_CYL" + n + "_RET";
            entry.RetractFeedbackTerminalNumbers = new[]
            {
                (fbTerm + 3).ToString(CultureInfo.InvariantCulture),
                (fbTerm + 4).ToString(CultureInfo.InvariantCulture),
                (fbTerm + 5).ToString(CultureInfo.InvariantCulture)
            };
        }
        return entry;
    }

    static void Test22SingleSolenoidValvesAutoSplit3Pages()
    {
        var entries = new Dsl.FieldLoopEntry[22];
        for (int i = 0; i < 22; i++)
            entries[i] = SingleValve(i + 1, "F1", i == 0 ? "超长描述用于触发九十度旋转标签测试电磁阀通道一号" : ("夹紧阀" + (i + 1).ToString(CultureInfo.InvariantCulture)));
        var pages = Dsl.PlanFieldLoopPagination(BaseConfig(entries));

        Check(pages.Length == 3, "22 single valves should split into 3 pages, got " + pages.Length);
        Check(pages[0].PageCounter == 200 && pages[0].PageCounterText == "200" && pages[0].Slots.Length == 8 && pages[0].TotalColumns == 8, "page 200 layout");
        Check(pages[1].PageCounter == 201 && pages[1].PageCounterText == "201" && pages[1].Slots.Length == 8 && pages[1].TotalColumns == 8, "page 201 layout");
        Check(pages[2].PageCounter == 202 && pages[2].PageCounterText == "202" && pages[2].Slots.Length == 6 && pages[2].TotalColumns == 6, "page 202 layout");
        Check(pages[0].PageTitle == "电磁阀回路 (1/3)", "page 1 title: " + pages[0].PageTitle);
        Check(pages[2].PageTitle == "电磁阀回路 (3/3)", "page 3 title: " + pages[2].PageTitle);

        var cableTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int p = 0; p < pages.Length; p++)
        {
            var page = pages[p];
            Check(page.ColumnPitchMm >= 32.0 && page.ColumnPitchMm <= 48.0, "pitch bounds");
            Check(page.LocationBoxes.Length == 1 && page.LocationBoxes[0].LocationGroup == "F1", "page F1 location box");
            Check(page.LocationBoxes[0].StartColumnIndex == 0 && page.LocationBoxes[0].EndColumnIndex == page.TotalColumns - 1, "box span");
            for (int i = 0; i < page.Slots.Length; i++)
            {
                var slot = page.Slots[i];
                Near(slot.ColumnX % 4.0, 0.0, "X on 4mm grid");
                if (i > 0) Near(slot.ColumnX - page.Slots[i - 1].ColumnX, page.ColumnPitchMm, "uniform column pitch");
                Check(!String.IsNullOrWhiteSpace(slot.ResolvedCableTag), "auto valve cable tag");
                Check(cableTags.Add(slot.ResolvedCableTag), "unique auto cable tag: " + slot.ResolvedCableTag);
            }
        }
        Check(cableTags.Count == 22, "22 unique valve cables");
        Check(pages[0].Slots[0].RotateLabel90, "long caption (>20 chars in 44mm pitch) should rotate 90 degrees");
        Check(!pages[0].Slots[1].RotateLabel90, "short caption in 44mm pitch should stay horizontal");

        // Narrow pitch (< 28mm threshold) rotates even short captions 90 degrees
        var narrowPitchCfg = BaseConfig(new[] { SingleValve(1, "F1", "阀1"), SingleValve(2, "F1", "阀2") });
        narrowPitchCfg.MinColumnPitchMm = 24;
        narrowPitchCfg.MaxColumnPitchMm = 24;
        var narrowPitchPages = Dsl.PlanFieldLoopPagination(narrowPitchCfg);
        Check(narrowPitchPages[0].ColumnPitchMm == 24.0 && narrowPitchPages[0].Slots[0].RotateLabel90,
            "narrow 24mm pitch (<28mm threshold) should rotate short caption 90 degrees");
    }

    static void Test6DualCoilCylindersNeverSplit()
    {
        var six = new Dsl.FieldLoopEntry[6];
        for (int i = 0; i < 6; i++) six[i] = DualCylinder(i + 1, withFeedback: true, shared4Core: true, locGroup: "ST01");

        // 1) MaxColumnsPerPage = 8 -> 4 cylinders (8 cols) on /200, 2 cylinders (4 cols) on /201
        var cfg8 = BaseConfig(six);
        cfg8.PageTitlePrefix = "双线圈气缸回路";
        var pages8 = Dsl.PlanFieldLoopPagination(cfg8);
        Check(pages8.Length == 2, "6 dual cylinders with 8 cols/page -> 2 pages");
        Check(pages8[0].Slots.Length == 4 && pages8[0].TotalColumns == 8, "page 0 has 4 dual cylinders");
        Check(pages8[1].Slots.Length == 2 && pages8[1].TotalColumns == 4, "page 1 has 2 dual cylinders");
        foreach (var page in pages8)
        {
            foreach (var slot in page.Slots)
            {
                Check(slot.ColumnSpan == 2, "dual cylinder span == 2");
                Check(slot.SecondaryColumnX.HasValue && slot.SecondaryColumnX.Value > slot.ColumnX, "left extend < right retract");
                Near(slot.SecondaryColumnX.Value - slot.ColumnX, page.ColumnPitchMm, "coil pair pitch");
                Check(slot.ResolvedCoilBTag == slot.ResolvedDeviceTag, "shared valve master DT");
                Check(slot.ResolvedCoilBCableTag == slot.ResolvedCableTag, "shared 4-core cable");
                Check(slot.FeedbackY.HasValue && slot.FeedbackY.Value < slot.DeviceY, "feedback tier below valves");
                Check(!String.IsNullOrWhiteSpace(slot.ResolvedExtendFeedbackTag) && !String.IsNullOrWhiteSpace(slot.ResolvedRetractFeedbackTag), "feedback tags resolved");
            }
        }

        // 2) Odd MaxColumnsPerPage = 5 -> 2 cylinders (4 cols) per page, 3 pages, zero split!
        var cfg5 = BaseConfig(six);
        cfg5.MaxColumnsPerPage = 5;
        var pages5 = Dsl.PlanFieldLoopPagination(cfg5);
        Check(pages5.Length == 3, "6 dual cylinders with 5 cols/page -> 3 pages");
        for (int p = 0; p < 3; p++)
            Check(pages5[p].Slots.Length == 2 && pages5[p].TotalColumns == 4, "odd max cols never splits cylinder on page " + p);

        // 3) Single valve (1 col) + Dual cylinder (2 cols) at MaxColumnsPerPage = 2 -> never splits cylinder!
        var mixed2 = BaseConfig(new[] { SingleValve(1, "F1"), DualCylinder(1, false, false, "F1") });
        mixed2.MaxColumnsPerPage = 2;
        var pages2 = Dsl.PlanFieldLoopPagination(mixed2);
        Check(pages2.Length == 2, "1-col valve then 2-col cylinder at max=2 -> 2 pages");
        Check(pages2[0].Slots.Length == 1 && pages2[0].TotalColumns == 1, "page 0 keeps single valve");
        Check(pages2[1].Slots.Length == 1 && pages2[1].TotalColumns == 2, "page 1 keeps intact dual cylinder");
    }

    static void TestMixedSensorsButtonsRelaysAndLocationGrouping()
    {
        var entries = new[]
        {
            new Dsl.FieldLoopEntry
            {
                Kind = Dsl.FieldLoopKind.Sensor3Wire,
                Tag = "-220B1", Description = "工件到位", StripTag = "-220XT1",
                TerminalNumbers = new[] { "1", "2", "3" },
                SupplyNet = "24V0101", ControlNet = "DI_PART1", CommonNet = "0V0101",
                SensorOutput = Dsl.SensorOutput.Pnp, LocationGroup = "ST02", LocationLabel = "二号工位"
            },
            new Dsl.FieldLoopEntry
            {
                Kind = Dsl.FieldLoopKind.ButtonOrLimit,
                Tag = "-220SB1", Description = "循环启动", StripTag = "-220XT1",
                TerminalNumbers = new[] { "4", "5" },
                SupplyNet = "24V0101", ControlNet = "DI_START",
                ButtonContact = Dsl.ButtonDiContact.PushButton, LocationGroup = "ST01", LocationLabel = "一号工位"
            },
            new Dsl.FieldLoopEntry
            {
                Kind = Dsl.FieldLoopKind.RelayCoil,
                Tag = "-220K1", Description = "运行中继",
                ControlNet = "DO_RUN_K1", CommonNet = "0V0101",
                RelayContactPins = new[] { "13", "14" },
                RelayContactFeedNet = "24V0201", RelayContactOutputNet = "RUN_OUT"
            },
            new Dsl.FieldLoopEntry
            {
                Kind = Dsl.FieldLoopKind.AlarmOrIndicator,
                Tag = "-220H1", Description = "运行指示灯", StripTag = "-220XT1",
                TerminalNumbers = new[] { "6", "7" },
                ControlNet = "DO_LAMP1", CommonNet = "0V0101",
                CableTag = "-220W1", CableType = "2 x 0.5 mm²", CableWireCount = 2,
                LocationGroup = "ST02"
            },
            SingleValve(9, "ST01"),
            new Dsl.FieldLoopEntry
            {
                Kind = Dsl.FieldLoopKind.RelayCoil,
                Tag = "-220K2", Description = "故障中继",
                ControlNet = "DO_ALM_K2", CommonNet = "0V0101"
            }
        };

        // GroupByLocation = true: ST02 (2 cols), ST01 (2 cols), cabinet "" (2+1=3 cols) -> all 7 cols fit on 1 page!
        var cfgGrouped = BaseConfig(entries);
        cfgGrouped.GroupByLocation = true;
        var groupedPages = Dsl.PlanFieldLoopPagination(cfgGrouped);
        Check(groupedPages.Length == 1, "7 total cols fit on 1 page");
        var p0 = groupedPages[0];
        Check(p0.TotalColumns == 7, "total columns = 7 (including 2-col RelayCoil+Contact)");
        Check(p0.Slots[0].LocationGroup == "ST02" && p0.Slots[1].LocationGroup == "ST02", "ST02 grouped together");
        Check(p0.Slots[2].LocationGroup == "ST01" && p0.Slots[3].LocationGroup == "ST01", "ST01 grouped together");
        Check(p0.Slots[4].LocationGroup == "" && p0.Slots[5].LocationGroup == "", "cabinet relays have no field group");
        Check(p0.LocationBoxes.Length == 2, "two contiguous field location boxes (ST02 and ST01)");
        Check(p0.LocationBoxes[0].LocationGroup == "ST02" && p0.LocationBoxes[0].Label == "二号工位", "ST02 box metadata");
        Check(p0.LocationBoxes[1].LocationGroup == "ST01" && p0.LocationBoxes[1].Label == "一号工位", "ST01 box metadata");
        Check(p0.Slots[4].ColumnSpan == 2 && p0.Slots[4].SecondaryColumnX.HasValue, "RelayCoil with contact spans 2 cols");
        Check(p0.Slots[5].ColumnSpan == 1 && !p0.Slots[5].SecondaryColumnX.HasValue, "RelayCoil coil-only spans 1 col");

        // GroupByLocation = false preserves input order
        var cfgUngrouped = BaseConfig(entries);
        cfgUngrouped.GroupByLocation = false;
        var ungroupedPages = Dsl.PlanFieldLoopPagination(cfgUngrouped);
        Check(ungroupedPages[0].Slots[0].EntryIndex == 0 && ungroupedPages[0].Slots[1].EntryIndex == 1 &&
              ungroupedPages[0].Slots[2].EntryIndex == 2 && ungroupedPages[0].Slots[3].EntryIndex == 3,
              "ungrouped preserves original order");
        Check(ungroupedPages[0].LocationBoxes.Length == 4, "interleaved groups form 4 separate boxes");

        // Narrow frames cap physical columns automatically without throwing AutoColumns error
        var narrowEntries = new Dsl.FieldLoopEntry[7];
        for (int i = 0; i < 7; i++) narrowEntries[i] = SingleValve(i + 1, "F1");
        var cfgNarrow100 = BaseConfig(narrowEntries);
        cfgNarrow100.BottomLeft = new EplanEngineering.Runtime.PointD(0, 0);
        cfgNarrow100.TopRight = new EplanEngineering.Runtime.PointD(100, 180);
        var narrowPages100 = Dsl.PlanFieldLoopPagination(cfgNarrow100);
        Check(narrowPages100.Length == 3 && narrowPages100[0].TotalColumns == 3 &&
              narrowPages100[1].TotalColumns == 3 && narrowPages100[2].TotalColumns == 1,
              "narrow 100mm frame caps to 3 cols/page");

        var cfgNarrow120 = BaseConfig(narrowEntries);
        cfgNarrow120.BottomLeft = new EplanEngineering.Runtime.PointD(0, 0);
        cfgNarrow120.TopRight = new EplanEngineering.Runtime.PointD(120, 180);
        var narrowPages120 = Dsl.PlanFieldLoopPagination(cfgNarrow120);
        Check(narrowPages120.Length == 2 && narrowPages120[0].TotalColumns == 4 &&
              narrowPages120[1].TotalColumns == 3,
              "narrow 120mm frame caps to 4 cols/page");
    }

    static void TestInvalidParameterRejections()
    {
        Reject<ArgumentNullException>(() => Dsl.PlanFieldLoopPagination(null), "null config");
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new Dsl.FieldLoopEntry[0])), "empty entries");
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new Dsl.FieldLoopEntry[] { null })), "null entry");

        var badKind = SingleValve(1);
        badKind.Kind = (Dsl.FieldLoopKind)99;
        Reject<ArgumentOutOfRangeException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { badKind })), "invalid enum kind");

        var badArea = BaseConfig(new[] { SingleValve(1) });
        badArea.TopRight = new EplanEngineering.Runtime.PointD(10, 240);
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(badArea), "inverted X area");

        var badHeight = BaseConfig(new[] { SingleValve(1) });
        badHeight.TopRight = new EplanEngineering.Runtime.PointD(360, 80);
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(badHeight), "height < 100mm");

        var badDualHeight = BaseConfig(new[] { DualCylinder(1, withFeedback: true) });
        badDualHeight.BottomLeft = new EplanEngineering.Runtime.PointD(16, 24);
        badDualHeight.TopRight = new EplanEngineering.Runtime.PointD(360, 160);
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(badDualHeight), "dual feedback height < 160mm");

        var badCols = BaseConfig(new[] { DualCylinder(1) });
        badCols.MaxColumnsPerPage = 1;
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(badCols), "dual cylinder with MaxColumnsPerPage=1");

        var badGrid = BaseConfig(new[] { SingleValve(1) });
        badGrid.GridMm = 0;
        Reject<ArgumentOutOfRangeException>(() => Dsl.PlanFieldLoopPagination(badGrid), "zero grid");

        var badPitch = BaseConfig(new[] { SingleValve(1) });
        badPitch.MaxColumnPitchMm = 20;
        Reject<ArgumentOutOfRangeException>(() => Dsl.PlanFieldLoopPagination(badPitch), "MaxColumnPitchMm < MinColumnPitchMm");

        var dupTagA = SingleValve(1);
        var dupTagB = SingleValve(2);
        dupTagB.Tag = dupTagA.Tag;
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { dupTagA, dupTagB })), "duplicate device tag");

        var dupTermA = SingleValve(1);
        var dupTermB = SingleValve(2);
        dupTermB.TerminalNumbers = new[] { "2", "99" };
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { dupTermA, dupTermB })), "duplicate terminal on same strip");

        var colonTerm = SingleValve(1);
        colonTerm.TerminalNumbers = new[] { "XT1:1", "2" };
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { colonTerm })), "colon in terminal number");

        var sameNetValve = SingleValve(1);
        sameNetValve.CommonNet = sameNetValve.ControlNet;
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { sameNetValve })), "valve ControlNet == CommonNet");

        var badValveCable = SingleValve(1);
        badValveCable.CableTag = "-200W1";
        badValveCable.CableWireCount = 4;
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { badValveCable })), "single valve cable WireCount != 2");

        var badDualNet = DualCylinder(1);
        badDualNet.CoilBDoNet = badDualNet.ControlNet;
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { badDualNet })), "dual cylinder CoilA == CoilB DO net");

        var badDualPins = DualCylinder(1);
        badDualPins.DevicePins = new[] { "1", "2" };
        badDualPins.CoilBPins = new[] { "2", "3" };
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { badDualPins })), "shared-tag dual cylinder overlapping pins");

        var badDualTerms = DualCylinder(1);
        badDualTerms.TerminalNumbers = new[] { "1", "2", "3" };
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { badDualTerms })), "dual cylinder 3 terminals");

        var badDualFb = DualCylinder(1, withFeedback: true);
        badDualFb.ExtendFeedbackDiNet = "";
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { badDualFb })), "feedback missing DI net");

        var badSensorPins = new Dsl.FieldLoopEntry
        {
            Kind = Dsl.FieldLoopKind.Sensor3Wire,
            Tag = "-220B9", Description = "传感器", StripTag = "-220XT1",
            TerminalNumbers = new[] { "1", "2", "3" },
            SupplyNet = "24V", ControlNet = "DI9", CommonNet = "0V",
            SensorNativePinIndices = new[] { 0, 0, 2 }
        };
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { badSensorPins })), "invalid sensor pin indices");

        var badEstop = new Dsl.FieldLoopEntry
        {
            Kind = Dsl.FieldLoopKind.ButtonOrLimit,
            Tag = "-220SB9", Description = "急停", StripTag = "-220XT1",
            TerminalNumbers = new[] { "1", "2" },
            SupplyNet = "24V", ControlNet = "DI_ESTOP",
            ButtonContact = Dsl.ButtonDiContact.EmergencyStop,
            NormallyClosed = false
        };
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { badEstop })), "NO emergency stop");

        var badDoor = new Dsl.FieldLoopEntry
        {
            Kind = Dsl.FieldLoopKind.ButtonOrLimit,
            Tag = "-220SQ1", Description = "安全门", StripTag = "-220XT1",
            TerminalNumbers = new[] { "1", "2" },
            SupplyNet = "24V", ControlNet = "DI_DOOR",
            ButtonContact = Dsl.ButtonDiContact.DoorSwitch
        };
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { badDoor })), "door switch without ActuatedContact");

        var badRelay = new Dsl.FieldLoopEntry
        {
            Kind = Dsl.FieldLoopKind.RelayCoil,
            Tag = "-220K9", Description = "中继",
            ControlNet = "DO_K9", CommonNet = "0V",
            DevicePins = new[] { "A1", "A2" },
            RelayContactPins = new[] { "A2", "14" },
            RelayContactFeedNet = "24V", RelayContactOutputNet = "OUT9"
        };
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { badRelay })), "relay coil and contact share pin");

        var badLength = SingleValve(1);
        badLength.CableTag = "-200W9";
        badLength.CableLengthMeters = -5;
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { badLength })), "negative cable length");

        var dupCableA = SingleValve(1);
        dupCableA.CableTag = "-200W1";
        var dupCableB = SingleValve(2);
        dupCableB.CableTag = "-200W1";
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { dupCableA, dupCableB })), "duplicate cable tag");
    }

    static void TestV270UniversalFieldLoopPagination()
    {
        // 1) CJK width 2.4 mm/char: 12 Chinese chars (28.8 mm + 4 = 32.8 mm) in 32 mm pitch MUST rotate 90 degrees!
        //    (Previously 2.0 * 12 + 4 = 28 <= 32 failed to rotate and overflowed horizontally.)
        var cjkEntries = new Dsl.FieldLoopEntry[8];
        for (int i = 0; i < 8; i++)
        {
            cjkEntries[i] = SingleValve(i + 1, "F1",
                i == 0 ? "十二个汉字标签用于测试旋转" : ("阀" + (i + 1).ToString(CultureInfo.InvariantCulture)));
        }
        var cjkCfg = BaseConfig(cjkEntries);
        cjkCfg.BottomLeft = new EplanEngineering.Runtime.PointD(0, 24);
        cjkCfg.TopRight = new EplanEngineering.Runtime.PointD(248, 240);
        cjkCfg.MarginMm = 4;
        cjkCfg.MinColumnPitchMm = 32;
        cjkCfg.MaxColumnPitchMm = 32;
        var cjkPages = Dsl.PlanFieldLoopPagination(cjkCfg);
        Check(cjkPages.Length == 1 && cjkPages[0].ColumnPitchMm == 32.0, "exact 32mm pitch page");
        Check(cjkPages[0].Slots[0].RotateLabel90, "12 CJK chars at 2.4mm/char in 32mm pitch must rotate 90 degrees");
        Check(!cjkPages[0].Slots[1].RotateLabel90, "short 2-char label in 32mm pitch stays horizontal");

        // 2) Rightmost 2-column relay check uses actual column pitch (32mm), NOT hardcoded 40mm!
        var relayEntries = new Dsl.FieldLoopEntry[4];
        for (int i = 0; i < 4; i++)
        {
            var rv = SingleValve(i + 1, "F1");
            rv.Relay = new Dsl.ValveRelayConfig
            {
                Tag = "-200KA" + (i + 1).ToString(CultureInfo.InvariantCulture),
                CoilCommonNet = "0V0101",
                ValveFeedNet = "24V0201",
                CoilPins = new[] { "A1", "A2" },
                ContactPins = new[] { "13", "14" }
            };
            relayEntries[i] = rv;
        }
        var relayCfg = BaseConfig(relayEntries);
        relayCfg.BottomLeft = new EplanEngineering.Runtime.PointD(0, 24);
        relayCfg.TopRight = new EplanEngineering.Runtime.PointD(236, 240);
        relayCfg.MarginMm = 4;
        relayCfg.GridMm = 4;
        relayCfg.MinColumnPitchMm = 32;
        relayCfg.MaxColumnPitchMm = 32;
        var relayPages = Dsl.PlanFieldLoopPagination(relayCfg);
        Check(relayPages.Length == 1 && relayPages[0].TotalColumns == 8, "4 x 2-col relay valves fit on 236mm frame at 32mm pitch");
        var lastRelaySlot = relayPages[0].Slots[3];
        Check(lastRelaySlot.SecondaryColumnX.HasValue && lastRelaySlot.SecondaryColumnX.Value <= relayCfg.TopRight.X - relayCfg.GridMm + 1e-6,
            "rightmost relay coil column stays within TopRight - GridMm");
        Check(lastRelaySlot.ColumnX + 40.0 > relayCfg.TopRight.X - relayCfg.GridMm,
            "test actually exercises primaryX + 40 > TopRight - GridMm regression case");

        // 3) Adjacent cyan LocationBoxes enforce >= 4.0 mm clearance even at narrow 24mm pitch!
        var boxEntries = new[]
        {
            SingleValve(1, "ST01", "阀1"),
            SingleValve(2, "ST02", "阀2"),
            SingleValve(3, "ST03", "阀3")
        };
        var boxCfg = BaseConfig(boxEntries);
        boxCfg.MinColumnPitchMm = 24;
        boxCfg.MaxColumnPitchMm = 24;
        var boxPages = Dsl.PlanFieldLoopPagination(boxCfg);
        Check(boxPages[0].LocationBoxes.Length == 3, "3 adjacent location boxes");
        for (int b = 1; b < boxPages[0].LocationBoxes.Length; b++)
        {
            double gap = boxPages[0].LocationBoxes[b].LeftX - boxPages[0].LocationBoxes[b - 1].RightX;
            Check(gap >= 4.0 - 1e-6, "adjacent planned LocationBoxes gap >= 4.0mm, got " + gap.ToString(CultureInfo.InvariantCulture));
        }

        // 4) AC 230V solenoid valve with NeutralNet + IncludePe validates cleanly and rejects PE in live nets
        var acValve = new Dsl.FieldLoopEntry
        {
            Kind = Dsl.FieldLoopKind.SingleSolenoidValve,
            Tag = "-205YV1",
            Description = "AC230V蒸汽电磁阀",
            StripTag = "-205XT1",
            TerminalNumbers = new[] { "1", "2", "PE1" },
            ControlNet = "DO_AC_V1",
            NeutralNet = "N",
            SupplyKind = "AC230V",
            IncludePe = true,
            EarthNet = "PE",
            CableTag = "-205W1",
            CableType = "3G0.75 mm²",
            CableWireCount = 3,
            CableCoreIds = new[] { "1", "2", "GNYE" },
            LocationGroup = "ST05"
        };
        var acPages = Dsl.PlanFieldLoopPagination(BaseConfig(new[] { acValve }));
        Check(acPages.Length == 1 && acPages[0].Slots[0].ResolvedCommonNet == "N" && acPages[0].Slots[0].ResolvedPeTerminal == "PE1",
            "AC 230V valve resolves NeutralNet and PE terminal");

        var badPeValve = new Dsl.FieldLoopEntry
        {
            Kind = Dsl.FieldLoopKind.SingleSolenoidValve,
            Tag = "-205YV2",
            Description = "错误PE接入阀",
            StripTag = "-205XT1",
            TerminalNumbers = new[] { "1", "2", "PE1" },
            ControlNet = "PE",
            NeutralNet = "N",
            SupplyKind = "AC230V",
            IncludePe = true
        };
        Reject<ArgumentException>(() => Dsl.PlanFieldLoopPagination(BaseConfig(new[] { badPeValve })), "PE in ControlNet rejected");
    }

    public static int Main()
    {
        try
        {
            Test22SingleSolenoidValvesAutoSplit3Pages();
            Test6DualCoilCylindersNeverSplit();
            TestMixedSensorsButtonsRelaysAndLocationGrouping();
            TestV270UniversalFieldLoopPagination();
            TestInvalidParameterRejections();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetType().FullName + ": " + ex.Message);
            Console.Error.WriteLine(ex.StackTrace);
            return 1;
        }
    }
}
"""


RECORDING_BUILDER_HARNESS = r"""
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using G = Eplan.EplApi.DataModel.Graphics;
using Dsl = EplanEngineering.Runtime.EplanSchematicDsl;

namespace Eplan.EplApi.Base
{
    public struct PointD
    {
        public double X;
        public double Y;
        public PointD(double x, double y) { X = x; Y = y; }
    }

    public struct RectangleD
    {
        public PointD LowerLeft;
        public PointD UpperRight;
        public RectangleD(PointD ll, PointD ur) { LowerLeft = ll; UpperRight = ur; }
    }
    public static class Enums
    {
        public enum PinPotentialType { Undefined, PE, N, SH }
    }
}

namespace Eplan.EplApi.DataModel
{
    public class Project { public readonly List<Page> Pages = new List<Page>(); }

    public static class DocumentTypeManager
    {
        public enum DocumentType { Circuit }
    }

    public class Page
    {
        public string Plant, Location, Counter, Title, Frame;
        public readonly List<Function> Functions = new List<Function>();
        public readonly List<G.Rectangle> NoteRectangles = new List<G.Rectangle>();
    }

    public class SymbolVariant
    {
        public int VariantNr;
        public string SymbolName;
    }

    public class PinBase
    {
        public enum Directions { Up, Down, Left, Right }
        public PointD Location;
        public Directions Direction;
        public Enums.PinPotentialType PinPotential { get; set; }
        public PinBase(double x, double y, Directions d) { Location = new PointD(x, y); Direction = d; }
    }

    public class SymbolReference
    {
        private static int nextId = 1;
        public readonly string Id;
        public Page Page;
        public PointD Location;
        public string Name;
        public bool IsMainFunction;
        public bool IsValid = true;
        public bool IsPlaced = true;
        public string ObjectIdentifier { get { return Id; } }
        public SymbolReference() { Id = "OBJ-" + (nextId++).ToString(CultureInfo.InvariantCulture); }
    }

    public class FunctionProperties
    {
        public readonly Dictionary<int, string> FUNC_CONNECTIONDESIGNATION = new Dictionary<int, string>();
    }

    public class Function : SymbolReference
    {
        public string Library, Symbol, Description, PartNumber;
        public bool PendingMarked;
        public PinBase[] Pins = new[] { new PinBase(0, 4, PinBase.Directions.Up), new PinBase(0, -4, PinBase.Directions.Down) };
        public readonly FunctionProperties Properties = new FunctionProperties();
        public PointD[] GetBoundingBox()
        {
            return new[] { new PointD(Location.X - 4, Location.Y - 4), new PointD(Location.X + 4, Location.Y + 4) };
        }
    }

    public class Terminal : Function { }

    public class ConnectionDefinitionPoint : Function { }

    public class Cable : Function
    {
        public PointD Start, End;
        public string CableType, CableLength;
        public int WireCount;
        public RectangleD GetLogicalArea()
        {
            return new RectangleD(
                new PointD(Math.Min(Start.X, End.X), Math.Min(Start.Y, End.Y)),
                new PointD(Math.Max(Start.X, End.X), Math.Max(Start.Y, End.Y)));
        }
    }

    public class InterruptionPoint : SymbolReference { }
}

namespace Eplan.EplApi.DataModel.Graphics
{
    public struct Pen
    {
        public short ColorId;
        public short StyleId;
        public double StyleFactor;
        public double Width;
        public sbyte LineEndType;
        public Pen(short colorId, short styleId, double styleFactor, double width, sbyte endType)
        {
            ColorId = colorId; StyleId = styleId; StyleFactor = styleFactor; Width = width; LineEndType = endType;
        }
    }

    public static class TextBase
    {
        public enum JustificationType { TopLeft, TopCenter, TopRight, BottomLeft, BottomRight, BottomCenter, MiddleLeft, MiddleRight }
    }

    public class GraphicalPlacement
    {
        public Pen Pen = new Pen(7, 0, 1.0, 0.18, 0);
    }

    public class Rectangle : GraphicalPlacement
    {
        public PointD BottomLeft, TopRight;
        public void Create(Page page) { page.NoteRectangles.Add(this); }
        public void SetArea(PointD bl, PointD tr) { BottomLeft = bl; TopRight = tr; }
    }

    public class Text : GraphicalPlacement
    {
        public string Value;
        public PointD Location;
        public double Height;
        public double Rotation;
        public TextBase.JustificationType Justification;
    }
}

namespace Eplan.EplApi.DataModel.EObjects
{
    public class LocationBox : SymbolReference
    {
        public PointD BottomLeft, TopRight;
        public string Label;
        public readonly G.GraphicalPlacement Border = new G.GraphicalPlacement();
        public object GetGraphics() { return Border; }
    }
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
    }

    public static partial class EplanSchematicDsl
    {
        public enum TerminalKind { FeedThrough, ProtectiveEarth, Neutral }
        public enum SensorOutput { Pnp, Npn }
        public enum ButtonDiContact { PushButton, Selector, DoorSwitch, EmergencyStop, EmergencyStopAuxiliary }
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

        public sealed class Sensor3WireLoopConfig : FieldLoopConfig
        {
            public SensorOutput Output;
            public bool Magnetic, NormallyClosed;
            public int Variant = 6;
            public string PositiveNet, DiNet, ZeroNet;
            public int[] NativePinIndices = new[] { 0, 1, 2 };
            public string PinEvidence;
        }

        public sealed class ActuatedContactConfig
        {
            public string Symbol, FunctionDefinitionName, Evidence;
            public int Variant;
            public ButtonDiContact Actuator;
            public bool NormallyClosed;
        }

        public sealed class ButtonDiLoopConfig : FieldLoopConfig
        {
            public ButtonDiContact Contact;
            public bool NormallyClosed;
            public string PositiveNet, DiNet;
            public bool MainContact = true;
            public ActuatedContactConfig ActuatedContact;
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

        public static readonly List<string> RecordedCalls = new List<string>();
        public static readonly List<G.Text> RecordedZoneLabels = new List<G.Text>();

        public static Page CreatePage(Project project, string plant, string location, string counter, string title,
            DocumentTypeManager.DocumentType type = DocumentTypeManager.DocumentType.Circuit, string frame = null, double scale = 1)
        {
            var page = new Page { Plant = plant, Location = location, Counter = counter, Title = title, Frame = frame };
            project.Pages.Add(page);
            RecordedCalls.Add("CreatePage:" + counter);
            return page;
        }

        public static Function PlaceDevice(Page page, string fullTag, string library, string symbol, int variant,
            PointD origin, string description = null, string partNumber = null, string[] pins = null,
            bool main = true, string articleVariant = "1", bool pendingArticle = false)
        {
            var fn = new Function
            {
                Page = page, Name = fullTag, Library = library, Symbol = symbol, Location = origin,
                Description = description, PartNumber = main ? partNumber : null, IsMainFunction = main
            };
            if (pins != null)
                for (int i = 0; i < pins.Length; i++) fn.Properties.FUNC_CONNECTIONDESIGNATION[i + 1] = pins[i];
            page.Functions.Add(fn);
            RecordedCalls.Add("PlaceDevice:" + library + "/" + symbol + ":" + fullTag + ":main=" + main + ":part=" + (fn.PartNumber ?? ""));
            return fn;
        }

        public static Function AddSolenoidValve(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, int variant = 0, string articleVariant = "1")
        {
            RecordedCalls.Add("AddSolenoidValve:" + fullTag);
            return PlaceDevice(page, fullTag, "IEC_symbol", "Y1", variant, origin, description, partNumber,
                new[] { "1", "2" }, true, articleVariant);
        }

        public static Function AddCoil(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, int variant = 0, string articleVariant = "1")
        {
            RecordedCalls.Add("AddCoil:" + fullTag);
            return PlaceDevice(page, fullTag, "IEC_symbol", "K", variant, origin, description, partNumber,
                new[] { "A1", "A2" }, true, articleVariant);
        }

        public static Function AddContactNO(Page page, string fullTag, PointD origin,
            string description = null, string[] pins = null, int variant = 0)
        {
            RecordedCalls.Add("AddContactNO:" + fullTag);
            return PlaceDevice(page, fullTag, "IEC_symbol", "S", variant, origin, description, null, pins ?? new[] { "13", "14" }, false);
        }

        public static Function AddContactNC(Page page, string fullTag, PointD origin,
            string description = null, string[] pins = null, int variant = 0)
        {
            RecordedCalls.Add("AddContactNC:" + fullTag);
            return PlaceDevice(page, fullTag, "IEC_symbol", "O", variant, origin, description, null, pins ?? new[] { "21", "22" }, false);
        }

        public static Function AddPilotLamp(Page page, string fullTag, PointD origin,
            string description = null, string partNumber = null, string[] pins = null, int variant = 0,
            bool main = true, string articleVariant = "1")
        {
            RecordedCalls.Add("AddPilotLamp:" + fullTag);
            return PlaceDevice(page, fullTag, "IEC_symbol", "H", variant, origin, description, partNumber,
                pins ?? new[] { "X1", "X2" }, main, articleVariant);
        }

        public static Terminal AddTerminal(Page page, string stripTag, string designation, PointD origin,
            TerminalKind kind = TerminalKind.FeedThrough, bool isMainTerminal = true, string description = null,
            string symbol = null, int variant = 0)
        {
            var term = new Terminal
            {
                Page = page,
                Name = stripTag + ":" + designation,
                Location = origin,
                Symbol = kind == TerminalKind.ProtectiveEarth ? "X2_PE" : "X2_NB",
                IsMainFunction = isMainTerminal
            };
            if (kind == TerminalKind.ProtectiveEarth)
            {
                term.Pins[0].PinPotential = Enums.PinPotentialType.PE;
                term.Pins[1].PinPotential = Enums.PinPotentialType.PE;
            }
            page.Functions.Add(term);
            return term;
        }

        public static Cable AddCableDefinition(Page page, string fullTag, PointD start, PointD end, bool main,
            string type = null, string length = null, int wireCount = 0, string description = null,
            string partNumber = null, string articleVariant = "1")
        {
            if (main && (String.IsNullOrWhiteSpace(type) || wireCount < 1))
                throw new ArgumentException("Main cable requires type and wireCount.");
            var cable = new Cable
            {
                Page = page, Name = fullTag, Start = start, End = end,
                Location = new PointD((start.X + end.X) / 2.0, (start.Y + end.Y) / 2.0),
                IsMainFunction = main, CableType = type, CableLength = length, WireCount = wireCount,
                PartNumber = main ? partNumber : null, Symbol = "CABDL"
            };
            page.Functions.Add(cable);
            RecordedCalls.Add("AddCableDefinition:" + fullTag + ":main=" + main + ":wires=" + wireCount);
            return cable;
        }

        public static LocationBox AddLocationBox(Page page, string plant, string location, PointD bottomLeft, PointD topRight, string label = null)
        {
            if (!(topRight.X > bottomLeft.X && topRight.Y > bottomLeft.Y))
                throw new ArgumentException("Invalid location box area.");
            var box = new LocationBox
            {
                Page = page, Name = "=" + plant + "+" + location, BottomLeft = bottomLeft, TopRight = topRight,
                Location = new PointD(bottomLeft.X, topRight.Y), Label = label
            };
            RecordedCalls.Add("AddLocationBox:" + box.Name);
            return box;
        }

        public static G.Text AddZoneLabel(Page page, string text, PointD anchor, double height = 1.6)
        {
            var label = new G.Text { Value = text, Location = anchor, Height = height };
            RecordedZoneLabels.Add(label);
            return label;
        }

        public static void ArrangeLeftLabels(Function function, double left = -4, double top = 4, double spacing = 2.8, double height = 1.6) { }
        internal static void MarkPending(Function function, string description, PointD offset, double height = 1.6) { function.PendingMarked = true; }

        private static SymbolReference PlaceSymbol(Page page, string symbol, int variant, PointD origin)
        {
            if (symbol == "CDP")
            {
                var cdp = new ConnectionDefinitionPoint { Page = page, Symbol = symbol, Location = origin };
                page.Functions.Add(cdp);
                return cdp;
            }
            return new SymbolReference { Page = page, Location = origin };
        }

        private static SymbolVariant FieldInlineVariant(Page page, string symbol, PinBase.Directions direction)
        {
            return new SymbolVariant { VariantNr = 0, SymbolName = symbol };
        }

        private static PointD BlockPin(SymbolReference symbol, int index)
        {
            var fn = symbol as Function;
            if (fn == null) return symbol.Location;
            var offset = fn.Pins[index].Location;
            return new PointD(fn.Location.X + offset.X, fn.Location.Y + offset.Y);
        }

        private static PointD FieldStep(PointD start, PinBase.Directions direction, double length)
        {
            switch (direction)
            {
                case PinBase.Directions.Up: return new PointD(start.X, start.Y + length);
                case PinBase.Directions.Down: return new PointD(start.X, start.Y - length);
                case PinBase.Directions.Right: return new PointD(start.X + length, start.Y);
                default: return new PointD(start.X - length, start.Y);
            }
        }

        private static PointD FieldPlacePin(Function function, int index, PointD target)
        {
            var pin = BlockPin(function, index);
            function.Location = new PointD(function.Location.X + target.X - pin.X, function.Location.Y + target.Y - pin.Y);
            return BlockPin(function, 0);
        }

        private static void FieldEnd(Page page, CircuitBlockResult result, string key, string net, PointD from, PinBase.Directions direction)
        {
            var ip = new InterruptionPoint { Page = page, Name = net, Location = FieldStep(from, direction, 12) };
            result.Interruptions.Add(ip);
            result.Ports[key] = ip.Location;
        }

        public static CircuitBlockResult AddValveDoLoop(Page page, ValveDoLoopConfig config)
        {
            RecordedCalls.Add("AddValveDoLoop:" + config.DeviceTag);
            var res = new CircuitBlockResult();
            var valve = AddSolenoidValve(page, config.DeviceTag, config.Origin, config.Description, config.PartNumber);
            res.Functions.Add(valve);
            for (int i = 0; i < 2; i++)
            {
                var dir = valve.Pins[i].Direction;
                var from = BlockPin(valve, i);
                var termPos = FieldStep(from, dir, 20 + 8 * i);
                res.Terminals.Add(AddTerminal(page, config.StripTag, config.TerminalNumbers[i], termPos));
                var cabAt = FieldStep(from, dir, 8 + 4 * i);
                var cab = AddCableDefinition(page, config.Cable.Tag, new PointD(cabAt.X - 1.2, cabAt.Y),
                    new PointD(cabAt.X + 1.2, cabAt.Y), i == 0, config.Cable.Type, null, config.Cable.WireCount);
                res.Cables.Add(cab);
                var cdp = new ConnectionDefinitionPoint { Page = page, Name = config.Cable.Tag, Location = cabAt };
                config.Cable.CoreMap.Add(cdp, config.Cable.CoreIds[i]);
                FieldEnd(page, res, i == 0 ? "DO" : "0V", i == 0 ? config.DoNet : config.CommonNet, termPos, dir);
            }
            if (config.Relay != null)
            {
                res.Functions.Add(AddContactNO(page, config.Relay.Tag, new PointD(config.Origin.X, config.Origin.Y + 36)));
                res.Functions.Add(AddCoil(page, config.Relay.Tag, new PointD(config.Origin.X + 40, config.Origin.Y), config.Description, config.Relay.PartNumber));
            }
            return res;
        }

        public static CircuitBlockResult AddSensor3WireLoop(Page page, Sensor3WireLoopConfig config)
        {
            RecordedCalls.Add("AddSensor3WireLoop:" + config.DeviceTag + ":mag=" + config.Magnetic);
            var res = new CircuitBlockResult();
            var sensor = PlaceDevice(page, config.DeviceTag, "IEC_symbol", config.NormallyClosed ? "SOLR" : "SSLR",
                config.Variant, config.Origin, config.Description, config.PartNumber, config.DevicePins, true);
            res.Functions.Add(sensor);
            for (int i = 0; i < 3; i++)
            {
                var termPos = new PointD(config.Origin.X + (i - 1) * 4, config.Origin.Y + 24 + i * 4);
                res.Terminals.Add(AddTerminal(page, config.StripTag, config.TerminalNumbers[i], termPos));
                if (config.Cable != null)
                {
                    var cabAt = new PointD(termPos.X, config.Origin.Y + 12 + i * 2);
                    res.Cables.Add(AddCableDefinition(page, config.Cable.Tag, new PointD(cabAt.X - 1.2, cabAt.Y),
                        new PointD(cabAt.X + 1.2, cabAt.Y), i == 0, config.Cable.Type, null, config.Cable.WireCount));
                    var cdp = new ConnectionDefinitionPoint { Page = page, Name = config.Cable.Tag, Location = cabAt };
                    config.Cable.CoreMap.Add(cdp, config.Cable.CoreIds[i]);
                }
            }
            return res;
        }

        public static CircuitBlockResult AddButtonDiLoop(Page page, ButtonDiLoopConfig config)
        {
            RecordedCalls.Add("AddButtonDiLoop:" + config.DeviceTag);
            var res = new CircuitBlockResult();
            var btn = PlaceDevice(page, config.DeviceTag, "IEC_symbol", config.NormallyClosed ? "SOD" : "SSD",
                0, config.Origin, config.Description, config.PartNumber, config.DevicePins, config.MainContact);
            res.Functions.Add(btn);
            for (int i = 0; i < 2; i++)
            {
                var dir = btn.Pins[i].Direction;
                var termPos = FieldStep(BlockPin(btn, i), dir, 20 + 8 * i);
                res.Terminals.Add(AddTerminal(page, config.StripTag, config.TerminalNumbers[i], termPos));
            }
            return res;
        }
    }
}

public static class FieldLoopBuilderRecordingSmoke
{
    static void Check(bool ok, string msg)
    {
        if (!ok) throw new Exception("Assertion failed: " + msg);
    }

    static bool BoxContainsPoint(LocationBox box, double x, double y)
    {
        return x >= box.BottomLeft.X - 0.001 && x <= box.TopRight.X + 0.001 &&
               y >= box.BottomLeft.Y - 0.001 && y <= box.TopRight.Y + 0.001;
    }

    public static int Main()
    {
        try
        {
            RunAll();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetType().FullName + ": " + ex.Message);
            Console.Error.WriteLine(ex.StackTrace);
            return 1;
        }
    }

    static void RunAll()
    {
        // Null project must throw ArgumentNullException
        bool threw = false;
        try { Dsl.BuildFieldLoopPages(null, new Dsl.FieldLoopBatchConfig()); }
        catch (ArgumentNullException) { threw = true; }
        Check(threw, "BuildFieldLoopPages(null, ...) must throw ArgumentNullException");

        var entries = new[]
        {
            new Dsl.FieldLoopEntry
            {
                Kind = Dsl.FieldLoopKind.SingleSolenoidValve,
                Tag = "-200YV1", Description = "夹具夹紧阀", PartNumber = "VALVE-32",
                StripTag = "-200XT1", TerminalNumbers = new[] { "1", "2" },
                ControlNet = "DO_01", CommonNet = "0V0101",
                LocationGroup = "ST01", LocationLabel = "一号工位阀岛"
            },
            new Dsl.FieldLoopEntry
            {
                Kind = Dsl.FieldLoopKind.DualCoilCylinder,
                Tag = "-200YV2", Description = "顶升气缸", PartNumber = "VALVE-52-MASTER",
                StripTag = "-200XT1", TerminalNumbers = new[] { "3", "4", "5", "6" },
                ControlNet = "DO_02A", CoilBDoNet = "DO_02B", CommonNet = "0V0101", SupplyNet = "24V0101",
                CableTag = "-200W2", CableType = "4 x 0.5 mm²", CableWireCount = 4,
                CableCoreIds = new[] { "1", "2" }, CoilBCableCoreIds = new[] { "3", "4" },
                FeedbackStripTag = "-201XT1",
                ExtendFeedbackTag = "-200B2A", ExtendFeedbackDiNet = "DI_02A", ExtendFeedbackTerminalNumbers = new[] { "1", "2", "3" },
                RetractFeedbackTag = "-200B2B", RetractFeedbackDiNet = "DI_02B", RetractFeedbackTerminalNumbers = new[] { "4", "5", "6" },
                LocationGroup = "ST01"
            },
            new Dsl.FieldLoopEntry
            {
                Kind = Dsl.FieldLoopKind.Sensor3Wire,
                Tag = "-200B3", Description = "到位检测", StripTag = "-201XT1",
                TerminalNumbers = new[] { "7", "8", "9" },
                SupplyNet = "24V0101", ControlNet = "DI_03", CommonNet = "0V0101",
                LocationGroup = "ST02", LocationLabel = "二号工位"
            },
            new Dsl.FieldLoopEntry
            {
                Kind = Dsl.FieldLoopKind.ButtonOrLimit,
                Tag = "-200SB1", Description = "启动按钮", StripTag = "-201XT1",
                TerminalNumbers = new[] { "10", "11" },
                SupplyNet = "24V0101", ControlNet = "DI_START",
                LocationGroup = "D1", LocationLabel = "操作面板"
            },
            new Dsl.FieldLoopEntry
            {
                Kind = Dsl.FieldLoopKind.RelayCoil,
                Tag = "-200K1", Description = "允许运行中继", PartNumber = "RELAY-24V",
                ControlNet = "DO_K1", CommonNet = "0V0101",
                RelayContactPins = new[] { "13", "14" },
                RelayContactFeedNet = "24V0201", RelayContactOutputNet = "ENABLE_OUT"
            },
            new Dsl.FieldLoopEntry
            {
                Kind = Dsl.FieldLoopKind.AlarmOrIndicator,
                Tag = "-200H1", Description = "三色警示灯", PartNumber = "LAMP-24V",
                StripTag = "-200XT1", TerminalNumbers = new[] { "12", "13" },
                ControlNet = "DO_LAMP", CommonNet = "0V0101",
                CableTag = "-200W5", CableType = "2 x 0.5 mm²", CableWireCount = 2,
                LocationGroup = "D1"
            }
        };

        var project = new Project();
        var config = new Dsl.FieldLoopBatchConfig
        {
            Plant = "DEMO", Location = "C1", FieldLocation = "F1",
            Frame = "STANDARD_IEC_A4_LANDSCAPE", StartPageCounter = 200,
            PageTitlePrefix = "现场执行器与中继",
            BottomLeft = new PointD(16, 24), TopRight = new PointD(360, 240),
            GridMm = 4, MaxColumnsPerPage = 8, MinColumnPitchMm = 32,
            GroupByLocation = true,
            Entries = entries
        };

        var result = Dsl.BuildFieldLoopPages(project, config);

        // Total columns = 1 (YV1) + 2 (YV2) + 1 (B3) + 1 (SB1) + 1 (H1) + 2 (K1+contact) = 8 -> 1 page /200!
        Check(result.Pages.Count == 1 && project.Pages.Count == 1, "single 8-col page created");
        Check(project.Pages[0].Counter == "200" && project.Pages[0].Frame == "STANDARD_IEC_A4_LANDSCAPE", "page counter & frame");

        // Verify native IEC primitives were called
        Check(Dsl.RecordedCalls.Any(c => c.StartsWith("AddValveDoLoop:=DEMO+ST01-200YV1")), "AddValveDoLoop invoked");
        Check(Dsl.RecordedCalls.Any(c => c.StartsWith("AddSolenoidValve:=DEMO+ST01-200YV2")), "AddSolenoidValve invoked for dual Coil A");
        Check(Dsl.RecordedCalls.Any(c => c.StartsWith("AddSensor3WireLoop:=DEMO+ST01-200B2A:mag=True")), "Extend magnetic feedback placed");
        Check(Dsl.RecordedCalls.Any(c => c.StartsWith("AddSensor3WireLoop:=DEMO+ST01-200B2B:mag=True")), "Retract magnetic feedback placed");
        Check(Dsl.RecordedCalls.Any(c => c.StartsWith("AddSensor3WireLoop:=DEMO+ST02-200B3:mag=False")), "3-wire sensor placed");
        Check(Dsl.RecordedCalls.Any(c => c.StartsWith("AddButtonDiLoop:=DEMO+D1-200SB1")), "Button placed");
        Check(Dsl.RecordedCalls.Any(c => c.StartsWith("AddCoil:=DEMO+C1-200K1")), "Relay coil placed");
        Check(Dsl.RecordedCalls.Any(c => c.StartsWith("AddContactNO:=DEMO+C1-200K1")), "Relay contact placed");
        Check(Dsl.RecordedCalls.Any(c => c.StartsWith("AddPilotLamp:=DEMO+D1-200H1")), "Pilot lamp placed");

        // BOM invariant for DualCoilCylinder: exactly ONE main valve function carries VALVE-52-MASTER
        var yv2Functions = result.Functions.Where(f => f.Name == "=DEMO+ST01-200YV2" && f.Symbol == "Y1").ToArray();
        Check(yv2Functions.Length == 2, "dual cylinder placed both Y1 coils");
        Check(yv2Functions.Count(f => f.IsMainFunction && f.PartNumber == "VALVE-52-MASTER") == 1, "single master BOM part on Coil A");
        Check(yv2Functions.Count(f => !f.IsMainFunction && String.IsNullOrEmpty(f.PartNumber)) == 1, "Coil B is auxiliary without duplicate part");
        Check(yv2Functions[0].Location.X < yv2Functions[1].Location.X, "Coil A left (extend), Coil B right (retract)");

        // Cable & CoreMap invariant: YV1 (2 cores), YV2 (4 cores on shared -200W2: 1 main + 3 aux), H1 (2 cores)
        var yv2Cables = result.Cables.Where(c => c.Name == "=DEMO+C1-200W2").ToArray();
        Check(yv2Cables.Length == 4, "shared 4-core dual cylinder cable has 4 CABDL segments");
        Check(yv2Cables.Count(c => c.IsMainFunction) == 1 && yv2Cables.Count(c => !c.IsMainFunction) == 3, "1 main + 3 auxiliary CABDL segments");
        var yv2Cores = result.CoreMap.Recorded.Where(r => r.Item1 == "=DEMO+C1-200W2").Select(r => r.Item2).ToArray();
        Check(yv2Cores.SequenceEqual(new[] { "1", "2", "3", "4" }), "4 cores registered in CoreMap");
        Check(result.CoreMap.Recorded.Count == 8, "all 8 field cable cores registered (2+4+2)");

        // Cyan dashed LocationBoxes: ST01 gets 2 vertical bands (upper valves + lower magnetic sensors), ST02 gets 1, D1 gets 1!
        Check(result.LocationBoxes.Count == 4, "expected 4 field location boxes (ST01 valve band + ST01 feedback band + ST02 + D1), got " + result.LocationBoxes.Count);
        foreach (var box in result.LocationBoxes)
        {
            Check(box.Border.Pen.ColorId == 134 && box.Border.Pen.StyleId == 1,
                "location box must be cyan (134) dashed (1): " + box.Name);
            foreach (var cable in result.Cables)
            {
                Check(!BoxContainsPoint(box, cable.Location.X, cable.Location.Y),
                    "CABDL " + cable.Name + " must lie outside location box " + box.Name);
            }
        }
        // Dense 8-column page must NOT draw a sparse right-side note box
        Check(project.Pages[0].NoteRectangles.Count == 0, "dense 8-col page should not draw a right-side note box");

        // Sparse 1-column page with NoteLines == null auto-generates an R05 0.25 mm bordered right-side note box
        var sparseProj = new Project();
        var sparseCfg = new Dsl.FieldLoopBatchConfig
        {
            Plant = "DEMO", Location = "C1", FieldLocation = "F1",
            Frame = "STANDARD_IEC_A4_LANDSCAPE", StartPageCounter = 200,
            PageTitlePrefix = "气缸电磁阀",
            BottomLeft = new PointD(16, 24), TopRight = new PointD(360, 240),
            GridMm = 4, MaxColumnsPerPage = 8, MinColumnPitchMm = 32,
            Entries = new[]
            {
                new Dsl.FieldLoopEntry
                {
                    Kind = Dsl.FieldLoopKind.SingleSolenoidValve,
                    Tag = "-200YV1", Description = "定位气缸电磁阀", PartNumber = "VALVE-32",
                    StripTag = "-200XT1", TerminalNumbers = new[] { "1", "2" },
                    ControlNet = "DO_01", CommonNet = "0V0203",
                    CableTag = "-200W1", CableType = "RVVP 3x0.5", CableLengthMeters = 8, CableWireCount = 2,
                    LocationGroup = "F1", LocationLabel = "现场阀岛"
                }
            }
        };
        var sparseRes = Dsl.BuildFieldLoopPages(sparseProj, sparseCfg);
        Check(sparseProj.Pages[0].NoteRectangles.Count == 1, "sparse 1-col page must auto-draw R05 note box");
        var autoRect = sparseProj.Pages[0].NoteRectangles[0];
        Check(autoRect.Pen.ColorId == 0 && Math.Abs(autoRect.Pen.Width - 0.25) < 0.001, "note box border must be 0.25 mm black");
        Check(autoRect.BottomLeft.X > sparseRes.LocationBoxes[0].TopRight.X, "note box must sit strictly right of field LocationBox");
        Check(Dsl.RecordedZoneLabels.Any(l => l.Value.Contains("气缸电磁阀 配电说明") && l.Pen.ColorId == 5),
            "auto note box must display blue title");

        // Custom NoteLines on sparse page + explicit empty NoteLines opt-out
        var customProj = new Project();
        sparseCfg.NoteLines = new[] { "气动电磁阀配电说明", "支路 24V0203 / 0V0203", "预留通道扩展" };
        Dsl.BuildFieldLoopPages(customProj, sparseCfg);
        Check(customProj.Pages[0].NoteRectangles.Count == 1, "custom NoteLines draws R05 note box");
        Check(Dsl.RecordedZoneLabels.Any(l => l.Value == "气动电磁阀配电说明" && l.Pen.ColorId == 5), "custom blue note title rendered");
        Check(Dsl.RecordedZoneLabels.Any(l => l.Value == "· 支路 24V0203 / 0V0203" && l.Pen.ColorId == 5), "custom bullet rendered");

        var optOutProj = new Project();
        sparseCfg.NoteLines = new string[0];
        Dsl.BuildFieldLoopPages(optOutProj, sparseCfg);
        Check(optOutProj.Pages[0].NoteRectangles.Count == 0, "empty NoteLines array suppresses note box");

        // === v2.7.0 FieldLoopBuilder universal generality checks ===
        // 1) 90-degree vertical bottom caption NEVER rises into FeedbackY or devices!
        Dsl.RecordedZoneLabels.Clear();
        var vertProj = new Project();
        var longFbCyl = new Dsl.FieldLoopEntry
        {
            Kind = Dsl.FieldLoopKind.DualCoilCylinder,
            Tag = "-210YV1",
            Description = "高精度自动上料工位双控推料定位夹紧气缸超长中文说明用于验证垂直文字防撞",
            PartNumber = "VALVE-52",
            StripTag = "-210XT1",
            TerminalNumbers = new[] { "1", "2", "3", "4" },
            ControlNet = "DO_FB_EXT",
            CoilBDoNet = "DO_FB_RET",
            CommonNet = "0V0101",
            SupplyNet = "24V0101",
            FeedbackStripTag = "-211XT1",
            ExtendFeedbackTag = "-210B1A", ExtendFeedbackDiNet = "DI_FB_EXT", ExtendFeedbackTerminalNumbers = new[] { "1", "2", "3" },
            RetractFeedbackTag = "-210B1B", RetractFeedbackDiNet = "DI_FB_RET", RetractFeedbackTerminalNumbers = new[] { "4", "5", "6" },
            LocationGroup = "ST10"
        };
        var vertCfg = new Dsl.FieldLoopBatchConfig
        {
            Plant = "DEMO", Location = "C1", FieldLocation = "F1",
            Frame = "STANDARD_IEC_A4_LANDSCAPE", StartPageCounter = 210,
            BottomLeft = new PointD(16, 24), TopRight = new PointD(360, 212),
            GridMm = 4, MaxColumnsPerPage = 8, MinColumnPitchMm = 32, MaxColumnPitchMm = 32,
            NoteLines = new string[0],
            Entries = new[] { longFbCyl }
        };
        var vertRes = Dsl.BuildFieldLoopPages(vertProj, vertCfg);
        double feedbackY = vertRes.Plan[0].Slots[0].FeedbackY.Value;
        Check(vertRes.Plan[0].Slots[0].RotateLabel90, "long Chinese dual cylinder caption must rotate 90 degrees");
        var rotCaption = Dsl.RecordedZoneLabels.FirstOrDefault(l => Math.Abs(l.Rotation - Math.PI / 2) < 0.01);
        Check(rotCaption != null, "rotated vertical caption recorded");
        double maxRenderedLineMm = 0.0;
        foreach (string line in rotCaption.Value.Split('\n'))
        {
            double w = 0.0;
            for (int ci = 0; ci < line.Length; ci++)
                w += line[ci] > 0x7F ? rotCaption.Height * 1.5 : rotCaption.Height * 0.875;
            if (w > maxRenderedLineMm) maxRenderedLineMm = w;
        }
        double verticalTextTopY = rotCaption.Location.Y + maxRenderedLineMm;
        Check(verticalTextTopY <= feedbackY - 6.0,
            "90-deg vertical bottom caption top (" + verticalTextTopY.ToString("0.0", CultureInfo.InvariantCulture) +
            ") must stay strictly below FeedbackY (" + feedbackY.ToString("0.0", CultureInfo.InvariantCulture) + ")");

        // 2) Rightmost 2-column relay coil placed at actual column pitch (32mm), not hardcoded +40mm
        var tightRelayProj = new Project();
        var tightRelayEntries = new Dsl.FieldLoopEntry[4];
        for (int i = 0; i < 4; i++)
        {
            string idx = (i + 1).ToString(CultureInfo.InvariantCulture);
            tightRelayEntries[i] = new Dsl.FieldLoopEntry
            {
                Kind = Dsl.FieldLoopKind.SingleSolenoidValve,
                Tag = "-215YV" + idx, Description = "中继阀" + idx, PartNumber = "VLV-24",
                StripTag = "-215XT1", TerminalNumbers = new[] { (i * 2 + 1).ToString(CultureInfo.InvariantCulture), (i * 2 + 2).ToString(CultureInfo.InvariantCulture) },
                ControlNet = "DO_TR" + idx, CommonNet = "0V0101",
                Relay = new Dsl.ValveRelayConfig
                {
                    Tag = "-215KA" + idx, PartNumber = "RLY-24",
                    CoilCommonNet = "0V0101", ValveFeedNet = "24V0201",
                    CoilPins = new[] { "A1", "A2" }, ContactPins = new[] { "13", "14" }
                },
                LocationGroup = "ST" + idx
            };
        }
        var tightRelayCfg = new Dsl.FieldLoopBatchConfig
        {
            Plant = "DEMO", Location = "C1", FieldLocation = "F1",
            Frame = "STANDARD_IEC_A4_LANDSCAPE", StartPageCounter = 215,
            BottomLeft = new PointD(0, 24), TopRight = new PointD(236, 240),
            GridMm = 4, MarginMm = 4, MaxColumnsPerPage = 8, MinColumnPitchMm = 32, MaxColumnPitchMm = 32,
            Entries = tightRelayEntries
        };
        var tightRelayRes = Dsl.BuildFieldLoopPages(tightRelayProj, tightRelayCfg);
        var lastRelayCoil = tightRelayRes.Functions.Single(f => f.Name == "=DEMO+C1-215KA4" && f.Symbol == "K");
        Check(Math.Abs(lastRelayCoil.Location.X - tightRelayRes.Plan[0].Slots[3].SecondaryColumnX.Value) < 0.01,
            "rightmost relay coil shifted to actual pitch SecondaryColumnX (" + tightRelayRes.Plan[0].Slots[3].SecondaryColumnX.Value + "), got " + lastRelayCoil.Location.X);
        Check(lastRelayCoil.Location.X <= tightRelayCfg.TopRight.X - tightRelayCfg.GridMm + 0.01,
            "rightmost relay coil stays inside right frame bound");

        // 3) Adjacent cyan LocationBoxes at narrow 24mm pitch enforce >= 4.0mm separation
        var adjProj = new Project();
        var adjCfg = new Dsl.FieldLoopBatchConfig
        {
            Plant = "DEMO", Location = "C1", FieldLocation = "F1",
            Frame = "STANDARD_IEC_A4_LANDSCAPE", StartPageCounter = 218,
            BottomLeft = new PointD(16, 24), TopRight = new PointD(360, 240),
            GridMm = 4, MaxColumnsPerPage = 8, MinColumnPitchMm = 24, MaxColumnPitchMm = 24,
            NoteLines = new string[0],
            Entries = new[]
            {
                new Dsl.FieldLoopEntry { Kind = Dsl.FieldLoopKind.SingleSolenoidValve, Tag = "-218YV1", Description = "阀1", StripTag = "-218XT1", TerminalNumbers = new[] { "1", "2" }, ControlNet = "DO_A1", CommonNet = "0V", LocationGroup = "Z1" },
                new Dsl.FieldLoopEntry { Kind = Dsl.FieldLoopKind.SingleSolenoidValve, Tag = "-218YV2", Description = "阀2", StripTag = "-218XT1", TerminalNumbers = new[] { "3", "4" }, ControlNet = "DO_A2", CommonNet = "0V", LocationGroup = "Z2" },
                new Dsl.FieldLoopEntry { Kind = Dsl.FieldLoopKind.SingleSolenoidValve, Tag = "-218YV3", Description = "阀3", StripTag = "-218XT1", TerminalNumbers = new[] { "5", "6" }, ControlNet = "DO_A3", CommonNet = "0V", LocationGroup = "Z3" }
            }
        };
        var adjRes = Dsl.BuildFieldLoopPages(adjProj, adjCfg);
        Check(adjRes.LocationBoxes.Count == 3, "3 built adjacent location boxes");
        for (int bi = 1; bi < adjRes.LocationBoxes.Count; bi++)
        {
            double gap = adjRes.LocationBoxes[bi].BottomLeft.X - adjRes.LocationBoxes[bi - 1].TopRight.X;
            Check(gap >= 4.0 - 0.001, "built adjacent LocationBox gap >= 4.0mm, got " + gap.ToString(CultureInfo.InvariantCulture));
        }

        // 4) AC 230V solenoid valve with NeutralNet + IncludePe + interposing DC24V relay
        var acProj = new Project();
        var acCfg = new Dsl.FieldLoopBatchConfig
        {
            Plant = "DEMO", Location = "C1", FieldLocation = "F1",
            Frame = "STANDARD_IEC_A4_LANDSCAPE", StartPageCounter = 220,
            BottomLeft = new PointD(16, 24), TopRight = new PointD(360, 240),
            GridMm = 4, MaxColumnsPerPage = 8, MinColumnPitchMm = 32,
            NoteLines = new string[0],
            Entries = new[]
            {
                new Dsl.FieldLoopEntry
                {
                    Kind = Dsl.FieldLoopKind.SingleSolenoidValve,
                    Tag = "-220YV1", Description = "AC230V高温蒸汽电磁阀", PartNumber = "VLV-AC230",
                    StripTag = "-220XT1", TerminalNumbers = new[] { "1", "2", "PE1" },
                    ControlNet = "DO_AC_V1", NeutralNet = "N", SupplyKind = "AC230V",
                    IncludePe = true, EarthNet = "PE",
                    Relay = new Dsl.ValveRelayConfig
                    {
                        Tag = "-220KA1", PartNumber = "RLY-24-AC230",
                        CoilCommonNet = "0V0101", ValveFeedNet = "230V_L1",
                        CoilPins = new[] { "A1", "A2" }, ContactPins = new[] { "13", "14" }
                    },
                    CableTag = "-220W1", CableType = "3G0.75 mm²", CableWireCount = 3,
                    CableCoreIds = new[] { "1", "2", "GNYE" },
                    LocationGroup = "ST20"
                }
            }
        };
        var acRes = Dsl.BuildFieldLoopPages(acProj, acCfg);
        Check(acRes.Terminals.Any(t => t.Name == "=DEMO+C1-220XT1:PE1" && t.Symbol == "X2_PE"), "AC 230V valve creates native X2_PE terminal");
        var acNeutralTerm = acRes.Terminals.Single(t => t.Name == "=DEMO+C1-220XT1:2");
        Check(acNeutralTerm.Pins[0].PinPotential == Enums.PinPotentialType.N, "AC 230V valve return terminal has N potential");
        Check(acRes.Functions.Any(f => f.Name == "=DEMO+ST20-220YV1" && f.Symbol == "Y1" && f.IsMainFunction), "AC valve main Y1 placed");
        Check(acRes.Functions.Any(f => f.Name == "=DEMO+ST20-220YV1" && f.Symbol == "DCP" && !f.IsMainFunction), "AC valve auxiliary PE boundary pin placed");
        Check(acRes.Interruptions.Any(ip => ip.Name == "PE"), "AC valve PE bypass interruption created");
        Check(acRes.Interruptions.Any(ip => ip.Name == "N"), "AC valve Neutral interruption created");
        var acCores = acRes.CoreMap.Recorded.Where(r => r.Item1 == "=DEMO+C1-220W1").Select(r => r.Item2).ToArray();
        Check(acCores.SequenceEqual(new[] { "1", "2", "GNYE" }), "AC 230V valve 3 cable cores including GNYE registered");
    }
}
"""


class FieldLoopBuilderStaticAuditTests(unittest.TestCase):
    def test_csharp5_syntax_and_native_iec_contract(self):
        raw = BUILDER_CS.read_text(encoding="utf-8")
        self.assertIn("namespace EplanEngineering.Runtime", raw)
        self.assertIn("public static partial class EplanSchematicDsl", raw)

        # Required enums, types, fields, and public entry points
        for token in (
            "public enum FieldLoopKind",
            "SingleSolenoidValve",
            "DualCoilCylinder",
            "Sensor3Wire",
            "ButtonOrLimit",
            "RelayCoil",
            "AlarmOrIndicator",
            "public sealed class FieldLoopEntry",
            "CoilBTag",
            "CoilBDoNet",
            "ExtendFeedbackTag",
            "RetractFeedbackTag",
            "LocationGroup",
            "public sealed class FieldLoopBatchConfig",
            "StartPageCounter = 200",
            "MaxColumnsPerPage = 8",
            "MinColumnPitchMm = 32",
            "GroupByLocation",
            "CoreMap",
            "public sealed class PlannedFieldLoopPage",
            "public sealed class FieldLoopBatchResult",
            "public static PlannedFieldLoopPage[] PlanFieldLoopPagination(FieldLoopBatchConfig config)",
            "public static FieldLoopBatchResult BuildFieldLoopPages(Project project, FieldLoopBatchConfig config)",
        ):
            self.assertIn(token, raw, f"Missing required API token: {token}")

        # Must reuse native IEC DSL primitives and NEVER use blank black boxes
        for primitive in (
            "AutoColumns(",
            "ShouldRotateLabel90(",
            "AddValveDoLoop(",
            "AddSensor3WireLoop(",
            "AddButtonDiLoop(",
            "AddCoil(",
            "AddPilotLamp(",
            "AddSolenoidValve(",
            "AddCableDefinition(",
            "AddLocationBox(",
        ):
            self.assertIn(primitive, raw, f"Missing native primitive call: {primitive}")

        for forbidden in ("AddDeviceBox", "BoxedDevice", "Blackbox", '"SPECIAL", "DC"'):
            self.assertNotIn(forbidden, raw, f"Forbidden blackbox primitive found: {forbidden}")

        # Strict C# 5 syntax check (no C# 6+ interpolation, ?., nameof, ??, => members, etc.)
        self.assertNotRegex(raw, r'\$@"|\$"', "C# 6 string interpolation is forbidden under /langversion:5")
        stripped = strip_csharp_comments_and_strings(raw)
        self.assertNotRegex(stripped, r"\?\.", "C# 6 null-conditional ?. is forbidden")
        self.assertNotRegex(stripped, r"\?\[", "C# 6 null-conditional ?[ is forbidden")
        self.assertNotRegex(stripped, r"\bnameof\s*\(", "C# 6 nameof() is forbidden")
        self.assertNotRegex(stripped, r"\?\?=", "C# 8 ??= is forbidden")
        self.assertNotRegex(stripped, r"\busing\s+static\b", "C# 6 using static is forbidden")
        self.assertNotRegex(stripped, r"\bout\s+var\b", "C# 7 out var is forbidden")
        self.assertNotRegex(stripped, r"\{\s*get;\s*(?:private\s+)?set;\s*\}\s*=", "C# 6 auto-property initializer is forbidden")
        self.assertNotRegex(
            stripped,
            r"(?:public|private|internal|protected)\s+[^;{=]+?\)\s*=>",
            "C# 6 expression-bodied method is forbidden",
        )

        # Pure planner section must have zero EPLAN host object dependencies
        pure_section = strip_csharp_comments_and_strings(extract_pure_pagination_source(raw))
        for host_type in (r"\bProject\b", r"\bPage\b", r"\bLocationBox\b", r"\bSymbolReference\b",
                          r"\bCreatePage\s*\(", r"\bPlaceDevice\s*\("):
            self.assertNotRegex(pure_section, host_type, f"Pure pagination depends on host symbol: {host_type}")


@unittest.skipUnless(CSC.is_file(), "Requires the Windows .NET Framework C# 5 compiler")
class FieldLoopOfflineClrTests(unittest.TestCase):
    def test_compiled_pure_pagination_scenarios(self):
        pure_cs = extract_pure_pagination_source(BUILDER_CS.read_text(encoding="utf-8"))
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            pure_file = directory / "PureFieldLoopPlanner.cs"
            harness_file = directory / "FieldLoopPaginationSmoke.cs"
            exe_file = directory / "FieldLoopPaginationSmoke.exe"
            pure_file.write_text(pure_cs, encoding="utf-8")
            harness_file.write_text(PURE_PAGINATION_HARNESS, encoding="utf-8")

            compile_res = subprocess.run(
                [
                    str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001",
                    "/target:exe", f"/out:{exe_file}",
                    str(LAYOUT_CS), str(pure_file), str(harness_file),
                ],
                capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=60,
            )
            self.assertEqual(compile_res.returncode, 0, compile_res.stdout + compile_res.stderr)
            self.assertNotRegex(compile_res.stdout + compile_res.stderr, r"\bCS\d{4,}\s*:")

            run_res = subprocess.run(
                [str(exe_file)], capture_output=True, text=True, encoding="utf-8", errors="replace",
                cwd=directory, timeout=30,
            )
            self.assertEqual(run_res.returncode, 0, run_res.stdout + run_res.stderr)

    def test_compiled_full_builder_with_recording_stubs(self):
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            harness_file = directory / "FieldLoopBuilderRecordingSmoke.cs"
            exe_file = directory / "FieldLoopBuilderRecordingSmoke.exe"
            harness_file.write_text(RECORDING_BUILDER_HARNESS, encoding="utf-8")

            compile_res = subprocess.run(
                [
                    str(CSC), "/nologo", "/langversion:5", "/warnaserror+", "/codepage:65001",
                    "/target:exe", f"/out:{exe_file}",
                    str(LAYOUT_CS), str(BUILDER_CS), str(harness_file),
                ],
                capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=60,
            )
            self.assertEqual(compile_res.returncode, 0, compile_res.stdout + compile_res.stderr)
            self.assertNotRegex(compile_res.stdout + compile_res.stderr, r"\bCS\d{4,}\s*:")

            run_res = subprocess.run(
                [str(exe_file)], capture_output=True, text=True, encoding="utf-8", errors="replace",
                cwd=directory, timeout=30,
            )
            self.assertEqual(run_res.returncode, 0, run_res.stdout + run_res.stderr)


@unittest.skipUnless(POWERSHELL and CSC.is_file(), "Requires PowerShell and the .NET Framework C# 5 compiler")
class FieldLoopApiKitBuildTests(unittest.TestCase):
    def test_compile_against_installed_eplan_versions(self):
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

                    contract = out_dir / "FieldLoopContract.cs"
                    contract.write_text(
                        "using Eplan.EplApi.DataModel;\n"
                        "using D = EplanEngineering.Runtime.EplanSchematicDsl;\n"
                        "public static class FieldLoopContract\n"
                        "{\n"
                        "    public static D.PlannedFieldLoopPage[] Plan(D.FieldLoopBatchConfig cfg)\n"
                        "    { return D.PlanFieldLoopPagination(cfg); }\n"
                        "    public static D.FieldLoopBatchResult Build(Project project, D.FieldLoopBatchConfig cfg)\n"
                        "    { cfg.NoteLines = new[] { \"Notes\", \"Line 1\" }; return D.BuildFieldLoopPages(project, cfg); }\n"
                        "}\n",
                        encoding="utf-8",
                    )
                    refs = [
                        out_dir / "EplanApiRuntime.dll",
                        platform_bin / "Eplan.EplApi.Baseu.dll",
                        platform_bin / "Eplan.EplApi.DataModelu.dll",
                    ]
                    check_contract = subprocess.run(
                        [
                            str(CSC), "/nologo", "/target:library", "/langversion:5", "/warnaserror+",
                            "/codepage:65001", f"/out:{out_dir / 'FieldLoopContract.dll'}",
                            *(f"/reference:{r}" for r in refs), str(contract),
                        ],
                        capture_output=True, text=True, errors="replace", timeout=45,
                    )
                    self.assertEqual(check_contract.returncode, 0, check_contract.stdout + check_contract.stderr)


if __name__ == "__main__":
    unittest.main()
