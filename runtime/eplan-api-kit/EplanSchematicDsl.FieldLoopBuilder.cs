using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        public enum FieldLoopKind
        {
            SingleSolenoidValve,
            DualCoilCylinder,
            Sensor3Wire,
            ButtonOrLimit,
            RelayCoil,
            AlarmOrIndicator
        }

        public sealed class FieldLoopEntry
        {
            public FieldLoopKind Kind;
            public string Tag;
            public string Description;
            public string PartNumber;
            public string ArticleVariant = "1";
            public string[] DevicePins;
            public string StripTag;
            public string[] TerminalNumbers;
            public string ControlNet;
            public string CommonNet;
            public string SupplyNet;
            public FieldOutputSide OutputSide = FieldOutputSide.HighSide;

            // Optional relay driving (for valves) or associated auxiliary contact (for RelayCoil).
            public ValveRelayConfig Relay;
            public string[] RelayContactPins;
            public bool RelayContactNormallyClosed;
            public string RelayContactFeedNet;
            public string RelayContactOutputNet;

            // Dual-coil cylinder B-side (retract) and optional dual magnetic feedback switches.
            public string CoilBTag;
            public string CoilBDescription;
            public string CoilBDoNet;
            public string[] CoilBPins;
            public string[] CoilBTerminalNumbers;
            public ValveRelayConfig CoilBRelay;
            public string CoilBCableTag;
            public string[] CoilBCableCoreIds;

            public string ExtendFeedbackTag;
            public string ExtendFeedbackDescription;
            public string ExtendFeedbackPartNumber;
            public string ExtendFeedbackDiNet;
            public string[] ExtendFeedbackPins;
            public string[] ExtendFeedbackTerminalNumbers;

            public string RetractFeedbackTag;
            public string RetractFeedbackDescription;
            public string RetractFeedbackPartNumber;
            public string RetractFeedbackDiNet;
            public string[] RetractFeedbackPins;
            public string[] RetractFeedbackTerminalNumbers;

            public string FeedbackPositiveNet;
            public string FeedbackZeroNet;
            public string FeedbackStripTag;
            public SensorOutput FeedbackSensorOutput = SensorOutput.Pnp;
            public string FeedbackPinEvidence;

            // Three-wire sensor options.
            public SensorOutput SensorOutput = SensorOutput.Pnp;
            public bool MagneticSensor;
            public bool NormallyClosed;
            public int SensorVariant = 6;
            public int[] SensorNativePinIndices;
            public string PinEvidence;

            // Button / limit switch options.
            public ButtonDiContact ButtonContact = ButtonDiContact.PushButton;
            public bool MainContact = true;
            public ActuatedContactConfig ActuatedContact;

            // Field cable specification (either direct FieldCableConfig or flat business fields).
            public FieldCableConfig Cable;
            public string CableTag;
            public string CableType;
            public string CablePartNumber;
            public double? CableLengthMeters;
            public int CableWireCount;
            public string[] CableCoreIds;

            // Optional AC supply / protective earth support for solenoid valves (default DC 24V, no PE).
            public string SupplyKind;
            public string NeutralNet;
            public bool IncludePe;
            public string EarthNet = "PE";
            public string PeTerminalNumber;
            public string PePin = "PE";
            public string PeCoreId = "GNYE";

            // Field location grouping for cyan dashed native LocationBox.
            public string LocationGroup;
            public string LocationLabel;
        }

        public sealed class FieldLoopBatchConfig
        {
            public string Plant;
            public string Location;
            public string FieldLocation;
            public string Frame;
            public int StartPageCounter = 200;
            public string PageTitlePrefix;
            public PointD BottomLeft;
            public PointD TopRight;
            public double GridMm = 4;
            public int MaxColumnsPerPage = 8;
            public double MinColumnPitchMm = 32;
            public double MaxColumnPitchMm = 48;
            public double MarginMm = 8;
            public double LabelRotateThresholdMm = 28;
            public bool GroupByLocation;
            public string[] NoteLines;
            public EplanApiToolkit.CableCoreMap CoreMap = new EplanApiToolkit.CableCoreMap();
            public FieldLoopEntry[] Entries;
        }

        public sealed class PlannedFieldLoopSlot
        {
            public int EntryIndex;
            public FieldLoopEntry Entry;
            public int ColumnIndex;
            public int ColumnSpan;
            public double ColumnX;
            public double? SecondaryColumnX;
            public double[] SlotColumnXs;
            public double DeviceY;
            public double? FeedbackY;
            public double ColumnPitchMm;
            public bool RotateLabel90;
            public double LabelOffsetXMm;
            public double LabelOffsetYMm;
            public string LocationGroup;
            public string ResolvedDeviceTag;
            public string ResolvedCoilBTag;
            public string ResolvedStripTag;
            public string ResolvedFeedbackStripTag;
            public string ResolvedExtendFeedbackTag;
            public string ResolvedRetractFeedbackTag;
            public string ResolvedCableTag;
            public string ResolvedCoilBCableTag;
            public string ResolvedCommonNet;
            public string ResolvedPeTerminal;
        }

        public sealed class PlannedFieldLoopLocationBox
        {
            public string LocationGroup;
            public string Label;
            public int StartColumnIndex;
            public int EndColumnIndex;
            public double LeftX;
            public double RightX;
            public int[] SlotIndices;
        }

        public sealed class PlannedFieldLoopPage
        {
            public int PageIndex;
            public int PageCounter;
            public string PageCounterText;
            public string PageTitle;
            public int TotalColumns;
            public double ColumnPitchMm;
            public double[] ColumnXs;
            public PlannedFieldLoopSlot[] Slots;
            public PlannedFieldLoopLocationBox[] LocationBoxes;
        }

        public sealed class FieldLoopBatchResult
        {
            public readonly List<Page> Pages = new List<Page>();
            public readonly List<PlannedFieldLoopPage> Plan = new List<PlannedFieldLoopPage>();
            public readonly List<CircuitBlockResult> Blocks = new List<CircuitBlockResult>();
            public readonly List<Function> Functions = new List<Function>();
            public readonly List<Terminal> Terminals = new List<Terminal>();
            public readonly List<Cable> Cables = new List<Cable>();
            public readonly List<InterruptionPoint> Interruptions = new List<InterruptionPoint>();
            public readonly List<LocationBox> LocationBoxes = new List<LocationBox>();
            public EplanApiToolkit.CableCoreMap CoreMap;
        }

        private sealed class PreparedFieldLoopItem
        {
            public int EntryIndex;
            public FieldLoopEntry Entry;
            public int ColumnSpan;
            public bool HasDualFeedback;
            public string LocationGroup;
            public string ResolvedDeviceTag;
            public string ResolvedCoilBTag;
            public string ResolvedStripTag;
            public string ResolvedFeedbackStripTag;
            public string ResolvedExtendFeedbackTag;
            public string ResolvedRetractFeedbackTag;
            public string ResolvedCableTag;
            public string ResolvedCoilBCableTag;
            public string ResolvedCommonNet;
            public string ResolvedPeTerminal;
            public bool UsesSharedDualCable;
        }

        private sealed class PendingFieldPage
        {
            public readonly List<PreparedFieldLoopItem> Items = new List<PreparedFieldLoopItem>();
            public int UsedColumns;
            public bool HasDualFeedback;
        }

        private const string DefaultValveCableType = "2 x 0.5 mm²";
        private const string DefaultAcValveCableType = "3G0.75 mm²";
        private const string DefaultDualValveCableType = "4 x 0.5 mm²";
        private const string DefaultDualPeValveCableType = "5G0.75 mm²";
        private const string DefaultSensorPinEvidence = "IEC SSLR/SOLR 1(+24V)/4(OUT)/3(0V)";
        private const short FieldLocationBoxCyanColorId = 134;
        private const short FieldLocationBoxDashedStyleId = 1;
        private const string SpecialSymbolLibraryName = "SPECIAL";
        private const string DeviceBoundaryPinSymbol = "DCP";

        /// <summary>
        /// Pure geometric pagination planner with zero EPLAN host dependencies.
        /// Validates configuration, keeps multi-column entries (such as dual-coil cylinders)
        /// unsplit across pages, computes grid-aligned X columns via AutoColumns, and decides
        /// 90-degree label rotation via ShouldRotateLabel90.
        /// </summary>
        public static PlannedFieldLoopPage[] PlanFieldLoopPagination(FieldLoopBatchConfig config)
        {
            if (config == null)
                throw new ArgumentNullException("config");
            ValidateFieldBatchFrameAndLimits(config);

            string plant = NormalizeDesignationPart(config.Plant, '=');
            string cabinetLoc = NormalizeDesignationPart(config.Location, '+');
            string defaultFieldLoc = NormalizeDesignationPart(config.FieldLocation, '+');

            int physicalMaxColumns = ComputePhysicalMaxColumns(config);
            int effectiveMaxColumns = Math.Min(config.MaxColumnsPerPage, physicalMaxColumns);

            var prepared = PrepareAndValidateFieldEntries(config, plant, cabinetLoc, defaultFieldLoc, effectiveMaxColumns);
            var ordered = OrderPreparedEntries(prepared, config.GroupByLocation);
            var pages = PackPreparedEntriesIntoPages(ordered, effectiveMaxColumns);

            double snappedBottom = Math.Ceiling(LayoutGridTicks(config.BottomLeft.Y, config.GridMm)) * config.GridMm;
            double snappedTop = Math.Floor(LayoutGridTicks(config.TopRight.Y, config.GridMm)) * config.GridMm;
            double usableHeight = snappedTop - snappedBottom;

            string titlePrefix = String.IsNullOrWhiteSpace(config.PageTitlePrefix)
                ? "现场执行器回路" : config.PageTitlePrefix.Trim();

            var result = new PlannedFieldLoopPage[pages.Count];
            var autoCableTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in ordered)
            {
                if (!String.IsNullOrWhiteSpace(item.ResolvedDeviceTag))
                    autoCableTags.Add(item.ResolvedDeviceTag);
                if (!String.IsNullOrWhiteSpace(item.ResolvedCoilBTag))
                    autoCableTags.Add(item.ResolvedCoilBTag);
                if (!String.IsNullOrWhiteSpace(item.ResolvedStripTag))
                    autoCableTags.Add(item.ResolvedStripTag);
                if (!String.IsNullOrWhiteSpace(item.ResolvedFeedbackStripTag))
                    autoCableTags.Add(item.ResolvedFeedbackStripTag);
                if (!String.IsNullOrWhiteSpace(item.ResolvedExtendFeedbackTag))
                    autoCableTags.Add(item.ResolvedExtendFeedbackTag);
                if (!String.IsNullOrWhiteSpace(item.ResolvedRetractFeedbackTag))
                    autoCableTags.Add(item.ResolvedRetractFeedbackTag);
                if (!String.IsNullOrWhiteSpace(item.ResolvedCableTag))
                    autoCableTags.Add(item.ResolvedCableTag);
                if (!String.IsNullOrWhiteSpace(item.ResolvedCoilBCableTag))
                    autoCableTags.Add(item.ResolvedCoilBCableTag);
            }

            double areaWidth = config.TopRight.X - config.BottomLeft.X;
            bool notesEnabled = config.NoteLines == null ||
                config.NoteLines.Any(line => !String.IsNullOrWhiteSpace(line));

            for (int pageIdx = 0; pageIdx < pages.Count; pageIdx++)
            {
                var pending = pages[pageIdx];
                double requiredHeight = pending.HasDualFeedback ? 160.0 : 100.0;
                if (usableHeight < requiredHeight)
                    throw new ArgumentException("Usable page height (" + usableHeight.ToString(CultureInfo.InvariantCulture) +
                        " mm) is insufficient for this field loop tier; at least " +
                        requiredHeight.ToString(CultureInfo.InvariantCulture) + " mm is required.");

                int pageCounter = config.StartPageCounter + pageIdx;
                string counterText = pageCounter.ToString(CultureInfo.InvariantCulture);
                string pageTitle = pages.Count == 1
                    ? titlePrefix
                    : titlePrefix + " (" + (pageIdx + 1).ToString(CultureInfo.InvariantCulture) + "/" +
                      pages.Count.ToString(CultureInfo.InvariantCulture) + ")";

                double columnRight = config.TopRight.X;
                if (notesEnabled && pending.UsedColumns <= 2 && areaWidth >= 240.0)
                {
                    double minLeftSpan = (pending.UsedColumns > 1 ? config.MinColumnPitchMm : 0.0) +
                        2.0 * config.MarginMm + 8.0;
                    double candidateRight = Math.Floor(LayoutGridTicks(
                        config.BottomLeft.X + Math.Max(areaWidth * 0.48, minLeftSpan), config.GridMm)) * config.GridMm;
                    if (config.TopRight.X - candidateRight >= 120.0)
                        columnRight = candidateRight;
                }

                double[] columnXs = AutoColumns(config.BottomLeft.X, columnRight, pending.UsedColumns,
                    config.GridMm, config.MinColumnPitchMm, config.MaxColumnPitchMm, config.MarginMm);
                double pitch = pending.UsedColumns > 1
                    ? columnXs[1] - columnXs[0]
                    : Math.Min(config.MaxColumnPitchMm, Math.Max(config.MinColumnPitchMm,
                        (config.TopRight.X - config.BottomLeft.X) - 2 * config.MarginMm));

                double singleTierY = SnapToGrid(snappedBottom + usableHeight * 0.50, config.GridMm);
                double sensorTierY = SnapToGrid(Math.Min(singleTierY, snappedTop - 72.0), config.GridMm);
                if (sensorTierY < snappedBottom + 16.0)
                    sensorTierY = SnapToGrid(snappedBottom + 16.0, config.GridMm);
                double dualValveY = SnapToGrid(snappedTop - Math.Max(44.0, usableHeight * 0.28), config.GridMm);
                double dualFeedbackY = SnapToGrid(snappedBottom + Math.Max(16.0, usableHeight * 0.14), config.GridMm);

                var slots = new PlannedFieldLoopSlot[pending.Items.Count];
                int colCursor = 0;
                int valveCableSeq = 1;

                for (int i = 0; i < pending.Items.Count; i++)
                {
                    var item = pending.Items[i];
                    var slotCols = new double[item.ColumnSpan];
                    for (int c = 0; c < item.ColumnSpan; c++)
                        slotCols[c] = columnXs[colCursor + c];

                    double primaryX = slotCols[0];
                    double? secondaryX = ResolveSecondaryColumnX(item, slotCols);

                    if (item.Entry.Kind == FieldLoopKind.SingleSolenoidValve && item.Entry.Relay != null)
                    {
                        double relayCoilX = secondaryX.HasValue ? secondaryX.Value : primaryX + pitch;
                        if (relayCoilX > config.TopRight.X - config.GridMm)
                            throw new ArgumentException("Valve relay coil exceeds the right frame boundary for " + item.ResolvedDeviceTag +
                                ". Split the page or widen the usable frame.");
                    }

                    double deviceY;
                    double? feedbackY = null;
                    if (item.HasDualFeedback)
                    {
                        deviceY = dualValveY;
                        feedbackY = dualFeedbackY;
                    }
                    else if (item.Entry.Kind == FieldLoopKind.Sensor3Wire)
                    {
                        deviceY = sensorTierY;
                    }
                    else if (pending.HasDualFeedback)
                    {
                        deviceY = dualValveY;
                    }
                    else
                    {
                        deviceY = singleTierY;
                    }

                    string cableTag = item.ResolvedCableTag;
                    string coilBCableTag = item.ResolvedCoilBCableTag;
                    if (item.Entry.Kind == FieldLoopKind.SingleSolenoidValve && String.IsNullOrWhiteSpace(cableTag))
                    {
                        cableTag = NextUniqueAutoCableTag(plant, cabinetLoc, counterText, ref valveCableSeq, null, autoCableTags);
                    }
                    else if (item.Entry.Kind == FieldLoopKind.DualCoilCylinder)
                    {
                        if (String.IsNullOrWhiteSpace(cableTag))
                        {
                            if (item.UsesSharedDualCable)
                            {
                                cableTag = NextUniqueAutoCableTag(plant, cabinetLoc, counterText, ref valveCableSeq, null, autoCableTags);
                                coilBCableTag = cableTag;
                            }
                            else
                            {
                                int pairSeq = valveCableSeq;
                                cableTag = NextUniqueAutoCableTag(plant, cabinetLoc, counterText, ref pairSeq, "A", autoCableTags);
                                int bSeq = pairSeq - 1;
                                coilBCableTag = NextUniqueAutoCableTag(plant, cabinetLoc, counterText, ref bSeq, "B", autoCableTags);
                                valveCableSeq = Math.Max(pairSeq, bSeq);
                            }
                        }
                        else if (String.IsNullOrWhiteSpace(coilBCableTag))
                        {
                            coilBCableTag = item.UsesSharedDualCable
                                ? cableTag
                                : ReserveDerivedCableTag(cableTag + "B", autoCableTags);
                        }
                    }

                    int labelChars = ComputeSlotLabelEffectiveChars(item, pitch);
                    var rotation = ShouldRotateLabel90(pitch, labelChars, config.LabelRotateThresholdMm);

                    slots[i] = new PlannedFieldLoopSlot
                    {
                        EntryIndex = item.EntryIndex,
                        Entry = item.Entry,
                        ColumnIndex = colCursor,
                        ColumnSpan = item.ColumnSpan,
                        ColumnX = primaryX,
                        SecondaryColumnX = secondaryX,
                        SlotColumnXs = slotCols,
                        DeviceY = deviceY,
                        FeedbackY = feedbackY,
                        ColumnPitchMm = pitch,
                        RotateLabel90 = rotation.Rotate90,
                        LabelOffsetXMm = rotation.OffsetXMm,
                        LabelOffsetYMm = rotation.OffsetYMm,
                        LocationGroup = item.LocationGroup,
                        ResolvedDeviceTag = item.ResolvedDeviceTag,
                        ResolvedCoilBTag = item.ResolvedCoilBTag,
                        ResolvedStripTag = item.ResolvedStripTag,
                        ResolvedFeedbackStripTag = item.ResolvedFeedbackStripTag,
                        ResolvedExtendFeedbackTag = item.ResolvedExtendFeedbackTag,
                        ResolvedRetractFeedbackTag = item.ResolvedRetractFeedbackTag,
                        ResolvedCableTag = cableTag,
                        ResolvedCoilBCableTag = coilBCableTag,
                        ResolvedCommonNet = item.ResolvedCommonNet,
                        ResolvedPeTerminal = item.ResolvedPeTerminal
                    };
                    colCursor += item.ColumnSpan;
                }

                var boxes = PlanPageLocationBoxes(slots, columnXs, pitch, config.BottomLeft.X, config.TopRight.X, config.MarginMm);
                result[pageIdx] = new PlannedFieldLoopPage
                {
                    PageIndex = pageIdx,
                    PageCounter = pageCounter,
                    PageCounterText = counterText,
                    PageTitle = pageTitle,
                    TotalColumns = pending.UsedColumns,
                    ColumnPitchMm = pitch,
                    ColumnXs = columnXs,
                    Slots = slots,
                    LocationBoxes = boxes
                };
            }

            return result;
        }

        private static void ValidateFieldBatchFrameAndLimits(FieldLoopBatchConfig config)
        {
            if (config.Entries == null || config.Entries.Length == 0)
                throw new ArgumentException("Supply at least one field loop entry.", "config");
            if (!FiniteLayoutValue(config.BottomLeft.X) || !FiniteLayoutValue(config.BottomLeft.Y) ||
                !FiniteLayoutValue(config.TopRight.X) || !FiniteLayoutValue(config.TopRight.Y) ||
                !(config.TopRight.X > config.BottomLeft.X && config.TopRight.Y > config.BottomLeft.Y))
                throw new ArgumentException("Supply a finite positive drawing area.", "config");
            RequireLayoutLength(config.GridMm, "GridMm");
            RequireLayoutLength(config.MinColumnPitchMm, "MinColumnPitchMm");
            RequireLayoutLength(config.MaxColumnPitchMm, "MaxColumnPitchMm");
            RequireLayoutLength(config.MarginMm, "MarginMm", true);
            RequireLayoutLength(config.LabelRotateThresholdMm, "LabelRotateThresholdMm");
            if (config.MaxColumnPitchMm < config.MinColumnPitchMm)
                throw new ArgumentOutOfRangeException("MaxColumnPitchMm", "MaxColumnPitchMm cannot be smaller than MinColumnPitchMm.");
            if (config.MaxColumnsPerPage < 1)
                throw new ArgumentOutOfRangeException("MaxColumnsPerPage", "MaxColumnsPerPage must be at least 1.");
            if (config.StartPageCounter < 1)
                throw new ArgumentOutOfRangeException("StartPageCounter", "StartPageCounter must be positive.");
        }

        private static int ComputePhysicalMaxColumns(FieldLoopBatchConfig config)
        {
            double usableLeft = LayoutGridTicks(config.BottomLeft.X + config.MarginMm, config.GridMm);
            double usableRight = LayoutGridTicks(config.TopRight.X - config.MarginMm, config.GridMm);
            double left = Math.Ceiling(usableLeft);
            double right = Math.Floor(usableRight);
            if (right < left)
                throw new ArgumentException("No grid column fits inside the frame margins. Enlarge the frame or reduce MarginMm.");
            double minSteps = Math.Ceiling(LayoutGridTicks(config.MinColumnPitchMm, config.GridMm));
            if (!(minSteps > 0))
                throw new ArgumentOutOfRangeException("MinColumnPitchMm");
            return 1 + (int)Math.Floor((right - left) / minSteps);
        }

        private static List<PreparedFieldLoopItem> PrepareAndValidateFieldEntries(
            FieldLoopBatchConfig config, string plant, string cabinetLoc, string defaultFieldLoc, int effectiveMaxColumns)
        {
            var prepared = new List<PreparedFieldLoopItem>(config.Entries.Length);
            var primaryMainTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var feedbackTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedTerminals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedCableTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int index = 0; index < config.Entries.Length; index++)
            {
                var entry = config.Entries[index];
                if (entry == null)
                    throw new ArgumentException("FieldLoopEntry at index " + index.ToString(CultureInfo.InvariantCulture) + " is null.");
                if (!Enum.IsDefined(typeof(FieldLoopKind), entry.Kind))
                    throw new ArgumentOutOfRangeException("Kind", "Unsupported FieldLoopKind at index " + index.ToString(CultureInfo.InvariantCulture) + ".");
                RequireNonEmptyText(entry.Tag, "Entry Tag at index " + index.ToString(CultureInfo.InvariantCulture));
                RequireNonEmptyText(entry.Description, "Entry Description for " + entry.Tag);

                string locationGroup = ResolveEntryLocationGroup(entry, cabinetLoc, defaultFieldLoc);
                string deviceLocation = locationGroup.Length > 0 ? locationGroup : cabinetLoc;
                string resolvedTag = QualifyDesignation(entry.Tag, plant, deviceLocation);
                string resolvedStrip = String.IsNullOrWhiteSpace(entry.StripTag)
                    ? null : QualifyDesignation(entry.StripTag, plant, cabinetLoc);

                bool isAuxiliaryButton = entry.Kind == FieldLoopKind.ButtonOrLimit &&
                    (!entry.MainContact || entry.ButtonContact == ButtonDiContact.EmergencyStopAuxiliary);
                if (!isAuxiliaryButton && !primaryMainTags.Add(resolvedTag))
                    throw new ArgumentException("Duplicate device tag in field loop batch: " + resolvedTag);

                int span = CalculateColumnSpan(entry);
                if (span > effectiveMaxColumns)
                    throw new ArgumentException("Entry " + resolvedTag + " requires " + span.ToString(CultureInfo.InvariantCulture) +
                        " columns, exceeding the maximum " + effectiveMaxColumns.ToString(CultureInfo.InvariantCulture) +
                        " columns per page. Increase MaxColumnsPerPage or widen the frame.");

                string resolvedCoilBTag = null;
                string resolvedFeedbackStrip = null;
                string resolvedExtendFeedbackTag = null;
                string resolvedRetractFeedbackTag = null;
                string resolvedCableTag = null;
                string resolvedCoilBCableTag = null;
                string resolvedCommonNet = ResolveValveEffectiveCommonNet(entry);
                string resolvedPeTerminal = null;
                bool usesSharedDualCable = false;
                bool hasDualFeedback = false;

                switch (entry.Kind)
                {
                    case FieldLoopKind.SingleSolenoidValve:
                        ValidateSingleValveEntry(entry, index, resolvedTag, resolvedStrip, plant, cabinetLoc,
                            usedTerminals, usedCableTags, out resolvedCableTag, out resolvedCommonNet, out resolvedPeTerminal);
                        break;

                    case FieldLoopKind.DualCoilCylinder:
                        ValidateDualCoilCylinderEntry(entry, index, resolvedTag, resolvedStrip, plant, cabinetLoc, deviceLocation,
                            primaryMainTags, feedbackTags, usedTerminals, usedCableTags,
                            out resolvedCoilBTag, out resolvedFeedbackStrip, out resolvedExtendFeedbackTag,
                            out resolvedRetractFeedbackTag, out resolvedCableTag, out resolvedCoilBCableTag,
                            out resolvedCommonNet, out resolvedPeTerminal,
                            out usesSharedDualCable, out hasDualFeedback);
                        break;

                    case FieldLoopKind.Sensor3Wire:
                        ValidateSensor3WireEntry(entry, resolvedTag, resolvedStrip, plant, cabinetLoc,
                            usedTerminals, usedCableTags, out resolvedCableTag);
                        break;

                    case FieldLoopKind.ButtonOrLimit:
                        ValidateButtonOrLimitEntry(entry, resolvedTag, resolvedStrip, plant, cabinetLoc,
                            usedTerminals, usedCableTags, out resolvedCableTag);
                        break;

                    case FieldLoopKind.RelayCoil:
                        ValidateRelayCoilEntry(entry, resolvedTag, resolvedStrip, usedTerminals);
                        break;

                    case FieldLoopKind.AlarmOrIndicator:
                        ValidateAlarmOrIndicatorEntry(entry, resolvedTag, resolvedStrip, plant, cabinetLoc,
                            usedTerminals, usedCableTags, out resolvedCableTag);
                        break;

                    default:
                        throw new ArgumentOutOfRangeException("Kind");
                }

                prepared.Add(new PreparedFieldLoopItem
                {
                    EntryIndex = index,
                    Entry = entry,
                    ColumnSpan = span,
                    HasDualFeedback = hasDualFeedback,
                    LocationGroup = locationGroup,
                    ResolvedDeviceTag = resolvedTag,
                    ResolvedCoilBTag = resolvedCoilBTag,
                    ResolvedStripTag = resolvedStrip,
                    ResolvedFeedbackStripTag = resolvedFeedbackStrip,
                    ResolvedExtendFeedbackTag = resolvedExtendFeedbackTag,
                    ResolvedRetractFeedbackTag = resolvedRetractFeedbackTag,
                    ResolvedCableTag = resolvedCableTag,
                    ResolvedCoilBCableTag = resolvedCoilBCableTag,
                    ResolvedCommonNet = resolvedCommonNet,
                    ResolvedPeTerminal = resolvedPeTerminal,
                    UsesSharedDualCable = usesSharedDualCable
                });
            }

            foreach (string fbTag in feedbackTags)
            {
                if (primaryMainTags.Contains(fbTag))
                    throw new ArgumentException("Feedback sensor tag collides with a primary device tag: " + fbTag);
            }

            return prepared;
        }

        private static int CalculateColumnSpan(FieldLoopEntry entry)
        {
            switch (entry.Kind)
            {
                case FieldLoopKind.DualCoilCylinder:
                    return 2 + (entry.Relay != null ? 1 : 0) + (entry.CoilBRelay != null ? 1 : 0);
                case FieldLoopKind.SingleSolenoidValve:
                    return entry.Relay != null ? 2 : 1;
                case FieldLoopKind.RelayCoil:
                    return entry.RelayContactPins != null ? 2 : 1;
                default:
                    return 1;
            }
        }

        private static double? ResolveSecondaryColumnX(PreparedFieldLoopItem item, double[] slotCols)
        {
            if (slotCols.Length < 2) return null;
            if (item.Entry.Kind == FieldLoopKind.DualCoilCylinder)
                return item.Entry.Relay != null ? slotCols[2] : slotCols[1];
            return slotCols[1];
        }

        private static void ValidateSingleValveEntry(FieldLoopEntry entry, int entryIndex, string resolvedTag, string resolvedStrip,
            string plant, string cabinetLoc, HashSet<string> usedTerminals, HashSet<string> usedCableTags,
            out string resolvedCableTag, out string resolvedCommonNet, out string resolvedPeTerminal)
        {
            if (!Enum.IsDefined(typeof(FieldOutputSide), entry.OutputSide))
                throw new ArgumentOutOfRangeException("OutputSide");
            resolvedCommonNet = ResolveValveEffectiveCommonNet(entry);
            resolvedPeTerminal = null;
            RequireDistinctStrings(new[] { entry.ControlNet, resolvedCommonNet }, "valve DO and common nets for " + resolvedTag);
            RequireNonEmptyText(resolvedStrip, "StripTag for " + resolvedTag);
            RequireDistinctStrings(new[] { resolvedTag, resolvedStrip }, "device and strip tags for " + resolvedTag);
            if (entry.DevicePins != null)
                RequireExactDistinctIds(entry.DevicePins, 2, "valve pins for " + resolvedTag);

            if (entry.IncludePe)
            {
                string earthNet = String.IsNullOrWhiteSpace(entry.EarthNet) ? "PE" : entry.EarthNet.Trim();
                if (!IsFieldLoopProtective(earthNet))
                    throw new ArgumentException("EarthNet must designate a protective earth conductor (PE) for " + resolvedTag);
                if (IsFieldLoopProtective(entry.ControlNet) || IsFieldLoopProtective(resolvedCommonNet))
                    throw new ArgumentException("Protective earth must bypass solenoid coil, not appear in ControlNet/CommonNet for " + resolvedTag);
                if (entry.TerminalNumbers != null && entry.TerminalNumbers.Length == 3)
                {
                    RequireAndRegisterTerminals(resolvedStrip, entry.TerminalNumbers, 3, usedTerminals, resolvedTag);
                    resolvedPeTerminal = entry.TerminalNumbers[2].Trim();
                }
                else
                {
                    RequireAndRegisterTerminals(resolvedStrip, entry.TerminalNumbers, 2, usedTerminals, resolvedTag);
                    resolvedPeTerminal = !String.IsNullOrWhiteSpace(entry.PeTerminalNumber)
                        ? entry.PeTerminalNumber.Trim()
                        : "PE" + (entryIndex + 1).ToString(CultureInfo.InvariantCulture);
                    RequireAndRegisterTerminals(resolvedStrip, new[] { resolvedPeTerminal }, 1, usedTerminals, resolvedTag + " (PE)");
                }
                resolvedCableTag = ValidateOptionalCableSpec(entry, resolvedTag, resolvedStrip, plant, cabinetLoc,
                    3, false, usedCableTags);
            }
            else
            {
                RequireAndRegisterTerminals(resolvedStrip, entry.TerminalNumbers, 2, usedTerminals, resolvedTag);
                resolvedCableTag = ValidateOptionalCableSpec(entry, resolvedTag, resolvedStrip, plant, cabinetLoc,
                    2, true, usedCableTags);
            }

            if (entry.Relay != null)
            {
                if (entry.IncludePe && (IsFieldLoopProtective(entry.Relay.ValveFeedNet) || IsFieldLoopProtective(entry.Relay.CoilCommonNet)))
                    throw new ArgumentException("Protective earth must never route through relay contacts or coil for " + resolvedTag);
                ValidateValveRelaySpec(entry.Relay, entry.OutputSide, entry.ControlNet, resolvedCommonNet,
                    resolvedTag, resolvedStrip, resolvedCableTag, plant, cabinetLoc);
            }
        }

        private static void ValidateDualCoilCylinderEntry(FieldLoopEntry entry, int entryIndex, string resolvedTag, string resolvedStrip,
            string plant, string cabinetLoc, string deviceLocation,
            HashSet<string> primaryMainTags, HashSet<string> feedbackTags, HashSet<string> usedTerminals,
            HashSet<string> usedCableTags, out string resolvedCoilBTag, out string resolvedFeedbackStrip,
            out string resolvedExtendFeedbackTag, out string resolvedRetractFeedbackTag, out string resolvedCableTag,
            out string resolvedCoilBCableTag, out string resolvedCommonNet, out string resolvedPeTerminal,
            out bool usesSharedDualCable, out bool hasDualFeedback)
        {
            resolvedFeedbackStrip = null;
            resolvedExtendFeedbackTag = null;
            resolvedRetractFeedbackTag = null;
            resolvedCommonNet = ResolveValveEffectiveCommonNet(entry);
            resolvedPeTerminal = null;
            if (!Enum.IsDefined(typeof(FieldOutputSide), entry.OutputSide))
                throw new ArgumentOutOfRangeException("OutputSide");
            RequireDistinctStrings(new[] { entry.ControlNet, entry.CoilBDoNet, resolvedCommonNet },
                "dual-coil DO A, DO B and common nets for " + resolvedTag);
            RequireNonEmptyText(resolvedStrip, "StripTag for " + resolvedTag);
            RequireDistinctStrings(new[] { resolvedTag, resolvedStrip }, "device and strip tags for " + resolvedTag);

            resolvedCoilBTag = String.IsNullOrWhiteSpace(entry.CoilBTag)
                ? resolvedTag : QualifyDesignation(entry.CoilBTag, plant, deviceLocation);
            bool sameTag = String.Equals(resolvedCoilBTag, resolvedTag, StringComparison.OrdinalIgnoreCase);
            if (!sameTag)
            {
                RequireDistinctStrings(new[] { resolvedCoilBTag, resolvedStrip }, "Coil B and strip tags for " + resolvedTag);
                if (!primaryMainTags.Add(resolvedCoilBTag))
                    throw new ArgumentException("Duplicate device tag for Coil B: " + resolvedCoilBTag);
            }

            string[] pinsA = entry.DevicePins ?? new[] { "1", "2" };
            string[] pinsB = entry.CoilBPins ?? (sameTag ? new[] { "3", "4" } : new[] { "1", "2" });
            RequireExactDistinctIds(pinsA, 2, "Coil A pins for " + resolvedTag);
            RequireExactDistinctIds(pinsB, 2, "Coil B pins for " + resolvedTag);
            if (sameTag)
                RequireDistinctStrings(pinsA.Concat(pinsB).ToArray(), "combined Coil A/B pins on shared tag " + resolvedTag);

            string[] termA, termB;
            ResolveDualCoilTerminals(entry, resolvedTag, out termA, out termB);
            RequireAndRegisterTerminals(resolvedStrip, termA, 2, usedTerminals, resolvedTag + " (Coil A)");
            RequireAndRegisterTerminals(resolvedStrip, termB, 2, usedTerminals, resolvedTag + " (Coil B)");
            if (entry.IncludePe)
            {
                string earthNet = String.IsNullOrWhiteSpace(entry.EarthNet) ? "PE" : entry.EarthNet.Trim();
                if (!IsFieldLoopProtective(earthNet))
                    throw new ArgumentException("EarthNet must designate a protective earth conductor (PE) for " + resolvedTag);
                if (IsFieldLoopProtective(entry.ControlNet) || IsFieldLoopProtective(entry.CoilBDoNet) || IsFieldLoopProtective(resolvedCommonNet))
                    throw new ArgumentException("Protective earth must bypass solenoid coils for " + resolvedTag);
                resolvedPeTerminal = !String.IsNullOrWhiteSpace(entry.PeTerminalNumber)
                    ? entry.PeTerminalNumber.Trim()
                    : (entry.TerminalNumbers != null && entry.TerminalNumbers.Length == 5
                        ? entry.TerminalNumbers[4].Trim()
                        : "PE" + (entryIndex + 1).ToString(CultureInfo.InvariantCulture));
                RequireAndRegisterTerminals(resolvedStrip, new[] { resolvedPeTerminal }, 1, usedTerminals, resolvedTag + " (PE)");
            }

            int declaredWires = entry.Cable != null ? entry.Cable.WireCount : entry.CableWireCount;
            bool explicitBTag = !String.IsNullOrWhiteSpace(entry.CoilBCableTag);
            int sharedMinWires = entry.IncludePe ? 5 : 4;
            usesSharedDualCable = !explicitBTag && declaredWires >= sharedMinWires;

            resolvedCableTag = ValidateOptionalCableSpec(entry, resolvedTag, resolvedStrip, plant, cabinetLoc,
                2, false, usedCableTags);

            if (explicitBTag)
            {
                resolvedCoilBCableTag = QualifyDesignation(entry.CoilBCableTag, plant, cabinetLoc);
                if (String.Equals(resolvedCoilBCableTag, resolvedCableTag, StringComparison.OrdinalIgnoreCase))
                {
                    if (declaredWires > 0 && declaredWires < sharedMinWires)
                        throw new ArgumentException("Shared dual-coil cable " + resolvedCableTag + " needs at least " +
                            sharedMinWires.ToString(CultureInfo.InvariantCulture) + " cores.");
                    usesSharedDualCable = true;
                }
                else
                {
                    RequireDistinctStrings(new[] { resolvedTag, resolvedCoilBTag, resolvedStrip, resolvedCoilBCableTag },
                        "Coil B cable tag for " + resolvedTag);
                    if (!usedCableTags.Add(resolvedCoilBCableTag))
                        throw new ArgumentException("Duplicate cable tag in field loop batch: " + resolvedCoilBCableTag);
                }
            }
            else if (usesSharedDualCable && !String.IsNullOrWhiteSpace(resolvedCableTag))
            {
                resolvedCoilBCableTag = resolvedCableTag;
            }
            else
            {
                resolvedCoilBCableTag = null;
            }

            if (entry.CoilBCableCoreIds != null)
            {
                RequireExactDistinctIds(entry.CoilBCableCoreIds, 2, "Coil B cable core IDs for " + resolvedTag);
                if (usesSharedDualCable)
                {
                    string[] coresA = (entry.Cable != null ? entry.Cable.CoreIds : entry.CableCoreIds) ?? new[] { "1", "2" };
                    RequireDistinctStrings(coresA.Concat(entry.CoilBCableCoreIds).ToArray(),
                        "shared 4-core cable core IDs for " + resolvedTag);
                }
            }

            if (entry.Relay != null)
                ValidateValveRelaySpec(entry.Relay, entry.OutputSide, entry.ControlNet, resolvedCommonNet,
                    resolvedTag, resolvedStrip, resolvedCableTag, plant, cabinetLoc);
            if (entry.CoilBRelay != null)
            {
                ValidateValveRelaySpec(entry.CoilBRelay, entry.OutputSide, entry.CoilBDoNet, resolvedCommonNet,
                    resolvedCoilBTag, resolvedStrip, resolvedCoilBCableTag, plant, cabinetLoc);
                if (entry.Relay != null && String.Equals(
                    QualifyDesignation(entry.Relay.Tag, plant, cabinetLoc),
                    QualifyDesignation(entry.CoilBRelay.Tag, plant, cabinetLoc), StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Coil A and Coil B relays must have distinct tags for " + resolvedTag);
            }

            hasDualFeedback = !String.IsNullOrWhiteSpace(entry.ExtendFeedbackTag) ||
                !String.IsNullOrWhiteSpace(entry.RetractFeedbackTag);
            if (hasDualFeedback)
            {
                if (!Enum.IsDefined(typeof(SensorOutput), entry.FeedbackSensorOutput))
                    throw new ArgumentOutOfRangeException("FeedbackSensorOutput");
                resolvedFeedbackStrip = String.IsNullOrWhiteSpace(entry.FeedbackStripTag)
                    ? resolvedStrip : QualifyDesignation(entry.FeedbackStripTag, plant, cabinetLoc);
                string fbPos = ResolveFeedbackPositiveNet(entry);
                string fbZero = ResolveFeedbackZeroNet(entry);
                if (!String.IsNullOrWhiteSpace(entry.ExtendFeedbackTag))
                {
                    resolvedExtendFeedbackTag = QualifyDesignation(entry.ExtendFeedbackTag, plant, deviceLocation);
                    if (!feedbackTags.Add(resolvedExtendFeedbackTag))
                        throw new ArgumentException("Duplicate feedback sensor tag: " + resolvedExtendFeedbackTag);
                    RequireDistinctStrings(new[] { resolvedExtendFeedbackTag, resolvedFeedbackStrip },
                        "extend feedback sensor and strip tags for " + resolvedExtendFeedbackTag);
                    RequireDistinctStrings(new[] { fbPos, entry.ExtendFeedbackDiNet, fbZero },
                        "extend feedback sensor nets for " + resolvedExtendFeedbackTag);
                    if (entry.ExtendFeedbackPins != null)
                        RequireExactDistinctIds(entry.ExtendFeedbackPins, 3, "extend feedback pins for " + resolvedExtendFeedbackTag);
                    RequireAndRegisterTerminals(resolvedFeedbackStrip, entry.ExtendFeedbackTerminalNumbers, 3,
                        usedTerminals, resolvedExtendFeedbackTag);
                }
                if (!String.IsNullOrWhiteSpace(entry.RetractFeedbackTag))
                {
                    resolvedRetractFeedbackTag = QualifyDesignation(entry.RetractFeedbackTag, plant, deviceLocation);
                    if (!feedbackTags.Add(resolvedRetractFeedbackTag))
                        throw new ArgumentException("Duplicate feedback sensor tag: " + resolvedRetractFeedbackTag);
                    RequireDistinctStrings(new[] { resolvedRetractFeedbackTag, resolvedFeedbackStrip },
                        "retract feedback sensor and strip tags for " + resolvedRetractFeedbackTag);
                    RequireDistinctStrings(new[] { fbPos, entry.RetractFeedbackDiNet, fbZero },
                        "retract feedback sensor nets for " + resolvedRetractFeedbackTag);
                    if (entry.RetractFeedbackPins != null)
                        RequireExactDistinctIds(entry.RetractFeedbackPins, 3, "retract feedback pins for " + resolvedRetractFeedbackTag);
                    RequireAndRegisterTerminals(resolvedFeedbackStrip, entry.RetractFeedbackTerminalNumbers, 3,
                        usedTerminals, resolvedRetractFeedbackTag);
                }
            }
        }

        private static void ValidateSensor3WireEntry(FieldLoopEntry entry, string resolvedTag, string resolvedStrip,
            string plant, string cabinetLoc, HashSet<string> usedTerminals, HashSet<string> usedCableTags,
            out string resolvedCableTag)
        {
            if (entry.SensorOutput != SensorOutput.Pnp && entry.SensorOutput != SensorOutput.Npn)
                throw new ArgumentOutOfRangeException("SensorOutput");
            RequireNonEmptyText(resolvedStrip, "StripTag for " + resolvedTag);
            RequireDistinctStrings(new[] { resolvedTag, resolvedStrip }, "sensor and strip tags for " + resolvedTag);
            RequireDistinctStrings(new[] { entry.SupplyNet, entry.ControlNet, entry.CommonNet },
                "3-wire sensor +24V/DI/0V nets for " + resolvedTag);
            if (entry.DevicePins != null)
                RequireExactDistinctIds(entry.DevicePins, 3, "3-wire sensor pins for " + resolvedTag);
            if (entry.SensorNativePinIndices != null &&
                !entry.SensorNativePinIndices.OrderBy(i => i).SequenceEqual(new[] { 0, 1, 2 }))
                throw new ArgumentException("SensorNativePinIndices must be a permutation of { 0, 1, 2 } for " + resolvedTag);
            RequireAndRegisterTerminals(resolvedStrip, entry.TerminalNumbers, 3, usedTerminals, resolvedTag);
            resolvedCableTag = ValidateOptionalCableSpec(entry, resolvedTag, resolvedStrip, plant, cabinetLoc,
                3, false, usedCableTags);
        }

        private static void ValidateButtonOrLimitEntry(FieldLoopEntry entry, string resolvedTag, string resolvedStrip,
            string plant, string cabinetLoc, HashSet<string> usedTerminals, HashSet<string> usedCableTags,
            out string resolvedCableTag)
        {
            if (!Enum.IsDefined(typeof(ButtonDiContact), entry.ButtonContact))
                throw new ArgumentOutOfRangeException("ButtonContact");
            RequireNonEmptyText(resolvedStrip, "StripTag for " + resolvedTag);
            RequireDistinctStrings(new[] { resolvedTag, resolvedStrip }, "button and strip tags for " + resolvedTag);
            string positiveNet = ResolveButtonPositiveNet(entry);
            RequireDistinctStrings(new[] { positiveNet, entry.ControlNet }, "button supply and DI nets for " + resolvedTag);
            if (entry.DevicePins != null)
                RequireExactDistinctIds(entry.DevicePins, 2, "button/limit pins for " + resolvedTag);
            bool main = entry.ButtonContact != ButtonDiContact.EmergencyStopAuxiliary && entry.MainContact;
            if (!main && !String.IsNullOrWhiteSpace(entry.PartNumber))
                throw new ArgumentException("Attach the contact article to its main function only: " + resolvedTag);
            if (entry.ButtonContact == ButtonDiContact.EmergencyStop && (!entry.NormallyClosed || !main))
                throw new ArgumentException("EmergencyStop requires an NC main contact: " + resolvedTag);
            if (entry.ButtonContact == ButtonDiContact.DoorSwitch || entry.ButtonContact == ButtonDiContact.Selector)
            {
                var approved = entry.ActuatedContact;
                if (approved == null || approved.Actuator != entry.ButtonContact || approved.NormallyClosed != entry.NormallyClosed)
                    throw new ArgumentException("Supply a matching ActuatedContact for door/selector switch " + resolvedTag);
                RequireNonEmptyText(approved.Symbol, "ActuatedContact.Symbol for " + resolvedTag);
                RequireNonEmptyText(approved.Evidence, "ActuatedContact.Evidence for " + resolvedTag);
                RequireNonEmptyText(approved.FunctionDefinitionName, "ActuatedContact.FunctionDefinitionName for " + resolvedTag);
            }
            else if (entry.ActuatedContact != null)
            {
                throw new ArgumentException("ActuatedContact applies only to DoorSwitch or Selector: " + resolvedTag);
            }

            RequireAndRegisterTerminals(resolvedStrip, entry.TerminalNumbers, 2, usedTerminals, resolvedTag);
            resolvedCableTag = ValidateOptionalCableSpec(entry, resolvedTag, resolvedStrip, plant, cabinetLoc,
                2, false, usedCableTags);
        }

        private static void ValidateRelayCoilEntry(FieldLoopEntry entry, string resolvedTag, string resolvedStrip,
            HashSet<string> usedTerminals)
        {
            if (!Enum.IsDefined(typeof(FieldOutputSide), entry.OutputSide))
                throw new ArgumentOutOfRangeException("OutputSide");
            RequireDistinctStrings(new[] { entry.ControlNet, entry.CommonNet }, "relay coil control/common nets for " + resolvedTag);
            string[] coilPins = entry.DevicePins ?? new[] { "A1", "A2" };
            RequireExactDistinctIds(coilPins, 2, "relay coil pins for " + resolvedTag);
            if (entry.TerminalNumbers != null)
            {
                RequireNonEmptyText(resolvedStrip, "StripTag when TerminalNumbers are supplied for " + resolvedTag);
                RequireDistinctStrings(new[] { resolvedTag, resolvedStrip }, "relay and strip tags for " + resolvedTag);
                RequireAndRegisterTerminals(resolvedStrip, entry.TerminalNumbers, 2, usedTerminals, resolvedTag);
            }
            if (entry.RelayContactPins != null)
            {
                RequireExactDistinctIds(entry.RelayContactPins, 2, "relay contact pins for " + resolvedTag);
                RequireDistinctStrings(coilPins.Concat(entry.RelayContactPins).ToArray(),
                    "relay coil and contact pins for " + resolvedTag);
                RequireDistinctStrings(new[] { entry.RelayContactFeedNet, entry.RelayContactOutputNet },
                    "relay contact feed/output nets for " + resolvedTag);
            }
        }

        private static void ValidateAlarmOrIndicatorEntry(FieldLoopEntry entry, string resolvedTag, string resolvedStrip,
            string plant, string cabinetLoc, HashSet<string> usedTerminals, HashSet<string> usedCableTags,
            out string resolvedCableTag)
        {
            if (!Enum.IsDefined(typeof(FieldOutputSide), entry.OutputSide))
                throw new ArgumentOutOfRangeException("OutputSide");
            RequireDistinctStrings(new[] { entry.ControlNet, entry.CommonNet }, "indicator control/common nets for " + resolvedTag);
            if (entry.DevicePins != null)
                RequireExactDistinctIds(entry.DevicePins, 2, "indicator pins for " + resolvedTag);
            bool hasCable = entry.Cable != null || !String.IsNullOrWhiteSpace(entry.CableTag);
            if (entry.TerminalNumbers != null || hasCable)
            {
                RequireNonEmptyText(resolvedStrip, "StripTag for field-wired indicator " + resolvedTag);
                RequireDistinctStrings(new[] { resolvedTag, resolvedStrip }, "indicator and strip tags for " + resolvedTag);
                RequireAndRegisterTerminals(resolvedStrip, entry.TerminalNumbers, 2, usedTerminals, resolvedTag);
            }
            resolvedCableTag = ValidateOptionalCableSpec(entry, resolvedTag, resolvedStrip, plant, cabinetLoc,
                2, false, usedCableTags);
        }

        private static string ValidateOptionalCableSpec(FieldLoopEntry entry, string resolvedTag, string resolvedStrip,
            string plant, string cabinetLoc, int minCores, bool exactTwoCoreForSingleValve, HashSet<string> usedCableTags)
        {
            if (entry.Cable != null)
            {
                RequireNonEmptyText(entry.Cable.Tag, "Cable.Tag for " + resolvedTag);
                RequireNonEmptyText(entry.Cable.Type, "Cable.Type for " + resolvedTag);
                string qualifiedCable = QualifyDesignation(entry.Cable.Tag, plant, cabinetLoc);
                RequireDistinctStrings(new[] { resolvedTag, resolvedStrip, qualifiedCable }, "cable tag for " + resolvedTag);
                if (exactTwoCoreForSingleValve && entry.Cable.WireCount != 2)
                    throw new ArgumentException("Single-solenoid valve cable must have WireCount == 2: " + qualifiedCable);
                if (entry.Cable.WireCount < minCores)
                    throw new ArgumentException("Cable wire count must be at least " + minCores.ToString(CultureInfo.InvariantCulture) + ": " + qualifiedCable);
                RequireExactDistinctIds(entry.Cable.CoreIds, minCores, "cable CoreIds for " + qualifiedCable);
                if (entry.Cable.LengthMeters.HasValue &&
                    (!FiniteLayoutValue(entry.Cable.LengthMeters.Value) || !(entry.Cable.LengthMeters.Value > 0)))
                    throw new ArgumentException("Cable length must be finite and positive: " + qualifiedCable);
                if (!usedCableTags.Add(qualifiedCable))
                    throw new ArgumentException("Duplicate cable tag in field loop batch: " + qualifiedCable);
                return qualifiedCable;
            }

            if (entry.CableLengthMeters.HasValue &&
                (!FiniteLayoutValue(entry.CableLengthMeters.Value) || !(entry.CableLengthMeters.Value > 0)))
                throw new ArgumentException("CableLengthMeters must be finite and positive for " + resolvedTag);

            if (String.IsNullOrWhiteSpace(entry.CableTag))
            {
                if (entry.CableCoreIds != null)
                    RequireExactDistinctIds(entry.CableCoreIds, minCores, "CableCoreIds for " + resolvedTag);
                if (exactTwoCoreForSingleValve && entry.CableWireCount != 0 && entry.CableWireCount != 2)
                    throw new ArgumentException("Single-solenoid valve cable must have CableWireCount == 2 for " + resolvedTag);
                if (!exactTwoCoreForSingleValve && entry.CableWireCount != 0 && entry.CableWireCount < minCores)
                    throw new ArgumentException("CableWireCount is smaller than required core count for " + resolvedTag);
                return null;
            }

            string tag = QualifyDesignation(entry.CableTag, plant, cabinetLoc);
            RequireDistinctStrings(new[] { resolvedTag, resolvedStrip, tag }, "CableTag for " + resolvedTag);
            int wireCount = entry.CableWireCount > 0 ? entry.CableWireCount : minCores;
            if (exactTwoCoreForSingleValve && wireCount != 2)
                throw new ArgumentException("Single-solenoid valve cable must have CableWireCount == 2: " + tag);
            if (wireCount < minCores)
                throw new ArgumentException("CableWireCount must be at least " + minCores.ToString(CultureInfo.InvariantCulture) + ": " + tag);
            if (entry.CableCoreIds != null)
                RequireExactDistinctIds(entry.CableCoreIds, minCores, "CableCoreIds for " + tag);
            if (!usedCableTags.Add(tag))
                throw new ArgumentException("Duplicate cable tag in field loop batch: " + tag);
            return tag;
        }

        private static void ValidateValveRelaySpec(ValveRelayConfig relay, FieldOutputSide outputSide,
            string doNet, string commonNet, string resolvedTag, string resolvedStrip, string resolvedCableTag,
            string plant, string cabinetLoc)
        {
            RequireNonEmptyText(relay.Tag, "Relay.Tag for " + resolvedTag);
            string relayTag = QualifyDesignation(relay.Tag, plant, cabinetLoc);
            var ids = new List<string> { resolvedTag, resolvedStrip, relayTag };
            if (!String.IsNullOrWhiteSpace(resolvedCableTag)) ids.Add(resolvedCableTag);
            RequireDistinctStrings(ids.ToArray(), "relay tag for " + resolvedTag);
            RequireExactDistinctIds(relay.CoilPins, 2, "relay coil pins for " + relayTag);
            RequireExactDistinctIds(relay.ContactPins, 2, "relay contact pins for " + relayTag);
            RequireDistinctStrings(relay.CoilPins.Concat(relay.ContactPins).ToArray(),
                "combined relay pins for " + relayTag);
            bool lowSide = outputSide == FieldOutputSide.LowSide;
            RequireDistinctStrings(new[] { doNet, relay.ValveFeedNet, commonNet },
                "relay output/feed/return nets for " + relayTag);
            RequireDistinctStrings(new[] { relay.CoilCommonNet, doNet, lowSide ? commonNet : relay.ValveFeedNet },
                "relay coil common net for " + relayTag);
        }

        private static void ResolveDualCoilTerminals(FieldLoopEntry entry, string resolvedTag,
            out string[] termA, out string[] termB)
        {
            if (entry.TerminalNumbers == null)
                throw new ArgumentException("Supply TerminalNumbers for dual-coil cylinder " + resolvedTag);
            if (entry.CoilBTerminalNumbers != null)
            {
                if (entry.TerminalNumbers.Length != 2 || entry.CoilBTerminalNumbers.Length != 2)
                    throw new ArgumentException("Supply 2 TerminalNumbers and 2 CoilBTerminalNumbers for " + resolvedTag);
                termA = entry.TerminalNumbers;
                termB = entry.CoilBTerminalNumbers;
                return;
            }
            if (entry.TerminalNumbers.Length == 4 || (entry.IncludePe && entry.TerminalNumbers.Length == 5))
            {
                termA = new[] { entry.TerminalNumbers[0], entry.TerminalNumbers[1] };
                termB = new[] { entry.TerminalNumbers[2], entry.TerminalNumbers[3] };
                return;
            }
            throw new ArgumentException("Supply 4 TerminalNumbers (or 2 + 2 CoilBTerminalNumbers) for dual-coil cylinder " + resolvedTag);
        }

        private static void RequireAndRegisterTerminals(string stripTag, string[] terminals, int count,
            HashSet<string> usedTerminals, string owner)
        {
            RequireExactDistinctIds(terminals, count, "terminal numbers for " + owner);
            foreach (string number in terminals)
            {
                if (number.Contains(":"))
                    throw new ArgumentException("Terminal number cannot contain a colon (" + number + ") for " + owner);
                string full = stripTag + ":" + number.Trim();
                if (!usedTerminals.Add(full))
                    throw new ArgumentException("Duplicate terminal assignment in batch: " + full);
            }
        }

        private static List<PreparedFieldLoopItem> OrderPreparedEntries(List<PreparedFieldLoopItem> prepared, bool groupByLocation)
        {
            if (!groupByLocation)
                return prepared;
            var groupOrder = new List<string>();
            var buckets = new Dictionary<string, List<PreparedFieldLoopItem>>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in prepared)
            {
                string key = item.LocationGroup ?? "";
                List<PreparedFieldLoopItem> list;
                if (!buckets.TryGetValue(key, out list))
                {
                    list = new List<PreparedFieldLoopItem>();
                    buckets.Add(key, list);
                    groupOrder.Add(key);
                }
                list.Add(item);
            }
            var ordered = new List<PreparedFieldLoopItem>(prepared.Count);
            foreach (string key in groupOrder)
                ordered.AddRange(buckets[key]);
            return ordered;
        }

        private static List<PendingFieldPage> PackPreparedEntriesIntoPages(
            List<PreparedFieldLoopItem> ordered, int effectiveMaxColumns)
        {
            var pages = new List<PendingFieldPage>();
            PendingFieldPage current = null;
            foreach (var item in ordered)
            {
                if (current == null || current.UsedColumns + item.ColumnSpan > effectiveMaxColumns)
                {
                    current = new PendingFieldPage();
                    pages.Add(current);
                }
                current.Items.Add(item);
                current.UsedColumns += item.ColumnSpan;
                if (item.HasDualFeedback)
                    current.HasDualFeedback = true;
            }
            return pages;
        }

        private static PlannedFieldLoopLocationBox[] PlanPageLocationBoxes(PlannedFieldLoopSlot[] slots,
            double[] columnXs, double pitch, double areaLeft, double areaRight, double marginMm)
        {
            var boxes = new List<PlannedFieldLoopLocationBox>();
            double halfPad = Math.Min(pitch * 0.42, 12.0);
            int i = 0;
            while (i < slots.Length)
            {
                string group = slots[i].LocationGroup;
                if (String.IsNullOrWhiteSpace(group))
                {
                    i++;
                    continue;
                }
                int startSlot = i;
                string label = slots[i].Entry.LocationLabel;
                while (i + 1 < slots.Length &&
                    String.Equals(slots[i + 1].LocationGroup, group, StringComparison.OrdinalIgnoreCase))
                {
                    i++;
                    if (String.IsNullOrWhiteSpace(label) && !String.IsNullOrWhiteSpace(slots[i].Entry.LocationLabel))
                        label = slots[i].Entry.LocationLabel;
                }
                int endSlot = i;
                int startCol = slots[startSlot].ColumnIndex;
                int endCol = slots[endSlot].ColumnIndex + slots[endSlot].ColumnSpan - 1;
                double leftX = Math.Max(areaLeft + Math.Min(2.0, marginMm), columnXs[startCol] - halfPad);
                double rightX = Math.Min(areaRight - Math.Min(2.0, marginMm), columnXs[endCol] + halfPad);
                if (boxes.Count > 0)
                {
                    var prev = boxes[boxes.Count - 1];
                    if (leftX < prev.RightX + 4.0)
                    {
                        double mid = (columnXs[prev.EndColumnIndex] + columnXs[startCol]) / 2.0;
                        double cappedPrevRight = Math.Min(prev.RightX, mid - 2.0);
                        if (cappedPrevRight > prev.LeftX + 2.0)
                            prev.RightX = cappedPrevRight;
                        leftX = Math.Max(leftX, prev.RightX + 4.0);
                    }
                }
                var indices = new int[endSlot - startSlot + 1];
                for (int k = 0; k < indices.Length; k++)
                    indices[k] = startSlot + k;
                boxes.Add(new PlannedFieldLoopLocationBox
                {
                    LocationGroup = group,
                    Label = String.IsNullOrWhiteSpace(label) ? null : label.Trim(),
                    StartColumnIndex = startCol,
                    EndColumnIndex = endCol,
                    LeftX = leftX,
                    RightX = rightX,
                    SlotIndices = indices
                });
                i++;
            }
            return boxes.ToArray();
        }

        private static string ResolveEntryLocationGroup(FieldLoopEntry entry, string cabinetLoc, string defaultFieldLoc)
        {
            if (!String.IsNullOrWhiteSpace(entry.LocationGroup))
                return NormalizeDesignationPart(entry.LocationGroup, '+');
            string tagLoc = ExtractLocationFromFullTag(entry.Tag);
            if (tagLoc.Length > 0)
            {
                if (entry.Kind == FieldLoopKind.RelayCoil)
                    return "";
                if (!String.Equals(tagLoc, cabinetLoc, StringComparison.OrdinalIgnoreCase))
                    return tagLoc;
                return "";
            }
            if (entry.Kind == FieldLoopKind.RelayCoil)
                return "";
            return defaultFieldLoc;
        }

        private static string ExtractLocationFromFullTag(string tag)
        {
            if (String.IsNullOrWhiteSpace(tag)) return "";
            int plus = tag.IndexOf('+');
            if (plus < 0) return "";
            int dash = tag.IndexOf('-', plus + 1);
            if (dash <= plus + 1) return "";
            return tag.Substring(plus + 1, dash - plus - 1).Trim();
        }

        private static string NormalizeDesignationPart(string value, char leadingMarker)
        {
            if (String.IsNullOrWhiteSpace(value)) return "";
            string trimmed = value.Trim();
            while (trimmed.Length > 0 && trimmed[0] == leadingMarker)
                trimmed = trimmed.Substring(1).Trim();
            return trimmed;
        }

        private static string QualifyDesignation(string raw, string plant, string location)
        {
            string trimmed = raw.Trim();
            if (trimmed.IndexOf('=') >= 0)
                return trimmed;
            if (trimmed.StartsWith("+", StringComparison.Ordinal))
                return plant.Length > 0 ? "=" + plant + trimmed : trimmed;
            string device = trimmed.StartsWith("-", StringComparison.Ordinal) ? trimmed : "-" + trimmed;
            string prefix = (plant.Length > 0 ? "=" + plant : "") + (location.Length > 0 ? "+" + location : "");
            return prefix + device;
        }

        private static string NextUniqueAutoCableTag(string plant, string cabinetLoc, string pageCounterText,
            ref int seq, string suffix, HashSet<string> reserved)
        {
            while (true)
            {
                string local = "-" + pageCounterText + "W" + seq.ToString(CultureInfo.InvariantCulture) + (suffix ?? "");
                seq++;
                string candidate = QualifyDesignation(local, plant, cabinetLoc);
                if (reserved.Add(candidate))
                    return candidate;
            }
        }

        private static string ReserveDerivedCableTag(string preferred, HashSet<string> reserved)
        {
            string candidate = preferred;
            int attempt = 2;
            while (!reserved.Add(candidate))
            {
                candidate = preferred + attempt.ToString(CultureInfo.InvariantCulture);
                attempt++;
            }
            return candidate;
        }

        private static string ResolveButtonPositiveNet(FieldLoopEntry entry)
        {
            return !String.IsNullOrWhiteSpace(entry.SupplyNet) ? entry.SupplyNet : entry.CommonNet;
        }

        private static string ResolveFeedbackPositiveNet(FieldLoopEntry entry)
        {
            return !String.IsNullOrWhiteSpace(entry.FeedbackPositiveNet) ? entry.FeedbackPositiveNet : entry.SupplyNet;
        }

        private static string ResolveFeedbackZeroNet(FieldLoopEntry entry)
        {
            return !String.IsNullOrWhiteSpace(entry.FeedbackZeroNet) ? entry.FeedbackZeroNet : entry.CommonNet;
        }

        private static bool IsFieldLoopAcSupply(string supplyKind)
        {
            if (String.IsNullOrWhiteSpace(supplyKind)) return false;
            string s = supplyKind.Trim();
            return s.IndexOf("AC", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("230", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("220", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("110", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("120", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("380", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("400", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsFieldLoopProtective(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return false;
            string s = value.Trim();
            if (String.Equals(s, "PE", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(s, "PEN", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(s, "GNYE", StringComparison.OrdinalIgnoreCase))
                return true;
            if (s.IndexOf("黄绿", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("绿黄", StringComparison.Ordinal) >= 0 ||
                s.IndexOf("保护接地", StringComparison.Ordinal) >= 0)
                return true;
            int idx = s.IndexOf("PE", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                bool leftOk = idx == 0 || !Char.IsLetter(s[idx - 1]);
                int after = idx + 2;
                bool rightOk = after >= s.Length || !Char.IsLetter(s[after]);
                if (leftOk && rightOk) return true;
            }
            return false;
        }

        private static bool IsFieldLoopNeutral(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return false;
            string s = value.Trim();
            if (String.Equals(s, "N", StringComparison.OrdinalIgnoreCase)) return true;
            if (s.Length >= 2 && (s[0] == 'N' || s[0] == 'n'))
            {
                for (int i = 1; i < s.Length; i++)
                {
                    if (!Char.IsDigit(s[i])) return false;
                }
                return true;
            }
            return false;
        }

        private static string ResolveValveEffectiveCommonNet(FieldLoopEntry entry)
        {
            if (entry == null) return null;
            if (!String.IsNullOrWhiteSpace(entry.NeutralNet))
                return entry.NeutralNet.Trim();
            return String.IsNullOrWhiteSpace(entry.CommonNet) ? null : entry.CommonNet.Trim();
        }

        private static double EstimateFieldLoopTextWidthMm(string text, double cjkCharWidthMm, double asciiCharWidthMm)
        {
            if (String.IsNullOrWhiteSpace(text)) return 0.0;
            double maxLine = 0.0;
            string[] lines = text.Split('\n');
            for (int l = 0; l < lines.Length; l++)
            {
                string line = lines[l];
                double w = 0.0;
                for (int i = 0; i < line.Length; i++)
                    w += line[i] > 0x7F ? cjkCharWidthMm : asciiCharWidthMm;
                if (w > maxLine) maxLine = w;
            }
            return maxLine;
        }

        private static string WrapFieldLoopText(string text, double maxWidthMm, double fontHeightMm, int maxLines)
        {
            if (String.IsNullOrWhiteSpace(text)) return "";
            string normalized = text.Trim().Replace("\r\n", "\n").Replace('\r', '\n');
            double cjkW = fontHeightMm * 1.5;     // 2.4 mm/char at 1.6 mm height
            double asciiW = fontHeightMm * 0.875; // 1.4 mm/char at 1.6 mm height
            if (maxWidthMm <= 0 || EstimateFieldLoopTextWidthMm(normalized, cjkW, asciiW) <= maxWidthMm)
                return normalized;

            var lines = new List<string>();
            string[] paragraphs = normalized.Split('\n');
            for (int p = 0; p < paragraphs.Length; p++)
            {
                string para = paragraphs[p].Trim();
                if (para.Length == 0) continue;
                int pos = 0;
                while (pos < para.Length && lines.Count < maxLines)
                {
                    double w = 0.0;
                    int end = pos;
                    int lastBreak = -1;
                    while (end < para.Length)
                    {
                        char ch = para[end];
                        double cw = ch > 0x7F ? cjkW : asciiW;
                        if (end > pos && w + cw > maxWidthMm)
                            break;
                        w += cw;
                        if (ch == ' ' || ch == '/' || ch == '-' || ch == '、' || ch == '，' || ch == ',' || ch == ')' || ch == '）')
                            lastBreak = end + 1;
                        end++;
                    }
                    if (end < para.Length && lastBreak > pos && (end - lastBreak) <= 6)
                        end = lastBreak;
                    if (end <= pos) end = pos + 1;
                    string chunk = para.Substring(pos, end - pos).Trim();
                    if (lines.Count == maxLines - 1 && (end < para.Length || p < paragraphs.Length - 1))
                    {
                        double ellipsisW = cjkW;
                        while (chunk.Length > 1 && EstimateFieldLoopTextWidthMm(chunk, cjkW, asciiW) + ellipsisW > maxWidthMm)
                            chunk = chunk.Substring(0, chunk.Length - 1).TrimEnd();
                        chunk = chunk + "…";
                        lines.Add(chunk);
                        return String.Join("\n", lines.ToArray());
                    }
                    if (chunk.Length > 0)
                        lines.Add(chunk);
                    pos = end;
                    while (pos < para.Length && para[pos] == ' ') pos++;
                }
            }
            return lines.Count > 0 ? String.Join("\n", lines.ToArray()) : normalized;
        }

        private static int ComputeSlotLabelEffectiveChars(PreparedFieldLoopItem item, double pitchMm)
        {
            string displayTag = item.ResolvedDeviceTag ?? "";
            int plus = displayTag.IndexOf('+');
            if (plus >= 0) displayTag = displayTag.Substring(plus);
            string desc = item.Entry.Description ?? "";
            // CJK characters at 1.6 mm text height measure 2.4 mm/char; ASCII measures 1.4 mm/char.
            double tagWidth = EstimateFieldLoopTextWidthMm(displayTag, 2.4, 1.4);
            double descWidth = EstimateFieldLoopTextWidthMm(desc, 2.4, 1.4);
            double widthMm = Math.Max(tagWidth, descWidth);
            // Convert mm width into equivalent 2.0 mm/char units for ShouldRotateLabel90(pitch, chars, threshold)
            // so CJK labels rotate whenever widthMm + 4.0 > pitchMm.
            if (widthMm + 4.0 > pitchMm)
                return (int)Math.Ceiling(widthMm / 2.0);
            return (int)Math.Floor(widthMm / 2.0);
        }

        private static double SnapToGrid(double value, double gridMm)
        {
            return Math.Round(LayoutGridTicks(value, gridMm), MidpointRounding.AwayFromZero) * gridMm;
        }

        private static void RequireNonEmptyText(string value, string purpose)
        {
            if (String.IsNullOrWhiteSpace(value))
                throw new ArgumentException("Supply a non-empty value for " + purpose + ".");
        }

        private static void RequireDistinctStrings(string[] values, string purpose)
        {
            if (values == null || values.Length == 0 || values.Any(String.IsNullOrWhiteSpace))
                throw new ArgumentException("Supply non-empty values for " + purpose + ".");
            if (values.Select(v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Length)
                throw new ArgumentException("Values must be distinct for " + purpose + ".");
        }

        private static void RequireExactDistinctIds(string[] values, int count, string purpose)
        {
            if (values == null || values.Length != count)
                throw new ArgumentException("Expected exactly " + count.ToString(CultureInfo.InvariantCulture) + " items for " + purpose + ".");
            RequireDistinctStrings(values, purpose);
        }

        /// <summary>
        /// Builds paginated native EPLAN schematic pages for field actuators, dual-coil cylinders,
        /// 3-wire sensors, buttons/limit switches, relay coils, and alarms/indicators.
        /// Uses native IEC symbols only (never replaces real components with blank black boxes).
        /// </summary>
        public static FieldLoopBatchResult BuildFieldLoopPages(Project project, FieldLoopBatchConfig config)
        {
            if (project == null)
                throw new ArgumentNullException("project");
            var plan = PlanFieldLoopPagination(config);
            var coreMap = config.CoreMap ?? new EplanApiToolkit.CableCoreMap();
            var result = new FieldLoopBatchResult { CoreMap = coreMap };
            result.Plan.AddRange(plan);

            string plant = NormalizeDesignationPart(config.Plant, '=');
            string cabinetLoc = NormalizeDesignationPart(config.Location, '+');

            for (int pageIdx = 0; pageIdx < plan.Length; pageIdx++)
            {
                var plannedPage = plan[pageIdx];
                var page = CreatePage(project, plant, cabinetLoc, plannedPage.PageCounterText,
                    plannedPage.PageTitle, DocumentTypeManager.DocumentType.Circuit, config.Frame);
                result.Pages.Add(page);

                var slotFieldFunctions = new List<Function>[plannedPage.Slots.Length];
                var pageCables = new List<Cable>();
                var pageTerminals = new List<Terminal>();

                for (int slotIdx = 0; slotIdx < plannedPage.Slots.Length; slotIdx++)
                {
                    var slot = plannedPage.Slots[slotIdx];
                    List<Function> fieldFunctions;
                    CircuitBlockResult block = BuildSingleFieldSlot(page, slot, plant, cabinetLoc,
                        coreMap, out fieldFunctions);

                    slotFieldFunctions[slotIdx] = fieldFunctions;
                    result.Blocks.Add(block);
                    result.Functions.AddRange(block.Functions);
                    result.Terminals.AddRange(block.Terminals);
                    result.Cables.AddRange(block.Cables);
                    result.Interruptions.AddRange(block.Interruptions);
                    pageCables.AddRange(block.Cables);
                    pageTerminals.AddRange(block.Terminals);

                    PlaceColumnCaption(page, config, slot, block);
                }

                BuildPageFieldLocationBoxes(page, config, plannedPage, plant, slotFieldFunctions,
                    pageCables, pageTerminals, result.LocationBoxes);
                DrawSparseFieldLoopNoteBox(page, config, plannedPage);
            }

            return result;
        }

        private static CircuitBlockResult BuildSingleFieldSlot(Page page,
            PlannedFieldLoopSlot slot, string plant, string cabinetLoc,
            EplanApiToolkit.CableCoreMap coreMap, out List<Function> fieldFunctions)
        {
            var entry = slot.Entry;
            fieldFunctions = new List<Function>();

            switch (entry.Kind)
            {
                case FieldLoopKind.SingleSolenoidValve:
                    return BuildSingleSolenoidValveSlot(page, slot, plant, cabinetLoc, coreMap, fieldFunctions);

                case FieldLoopKind.DualCoilCylinder:
                    return BuildDualCoilCylinderSlot(page, slot, plant, cabinetLoc, coreMap, fieldFunctions);

                case FieldLoopKind.Sensor3Wire:
                    return BuildSensor3WireSlot(page, slot, coreMap, fieldFunctions);

                case FieldLoopKind.ButtonOrLimit:
                    return BuildButtonOrLimitSlot(page, slot, coreMap, fieldFunctions);

                case FieldLoopKind.RelayCoil:
                    return BuildRelayCoilSlot(page, slot, fieldFunctions);

                case FieldLoopKind.AlarmOrIndicator:
                    return BuildAlarmOrIndicatorSlot(page, slot, coreMap, fieldFunctions);

                default:
                    throw new ArgumentOutOfRangeException("Kind");
            }
        }

        private static CircuitBlockResult BuildSingleSolenoidValveSlot(Page page, PlannedFieldLoopSlot slot,
            string plant, string cabinetLoc, EplanApiToolkit.CableCoreMap coreMap, List<Function> fieldFunctions)
        {
            var entry = slot.Entry;
            string effectiveCommon = !String.IsNullOrWhiteSpace(slot.ResolvedCommonNet)
                ? slot.ResolvedCommonNet : ResolveValveEffectiveCommonNet(entry);
            bool isAc = IsFieldLoopAcSupply(entry.SupplyKind) || !String.IsNullOrWhiteSpace(entry.NeutralNet);
            string wrappedDesc = WrapFieldLoopText(entry.Description, Math.Max(18.0, slot.ColumnPitchMm - 6.0), 1.5, 3);

            if (!entry.IncludePe && !isAc)
            {
                var cable = BuildResolvedFieldCableConfig(entry, slot.ResolvedCableTag, 2,
                    DefaultValveCableType, new[] { "1", "2" }, coreMap);

                var valveConfig = new ValveDoLoopConfig
                {
                    Origin = new PointD(slot.ColumnX, slot.DeviceY),
                    DeviceTag = slot.ResolvedDeviceTag,
                    Description = wrappedDesc,
                    PartNumber = entry.PartNumber,
                    DevicePins = ResolvePins(entry.DevicePins, new[] { "1", "2" }),
                    StripTag = slot.ResolvedStripTag,
                    TerminalNumbers = entry.TerminalNumbers,
                    OutputSide = entry.OutputSide,
                    DoNet = entry.ControlNet,
                    CommonNet = effectiveCommon,
                    Relay = QualifyRelayConfig(entry.Relay, plant, cabinetLoc),
                    Cable = cable
                };

                var block = AddValveDoLoop(page, valveConfig);
                if (entry.Relay != null && slot.SecondaryColumnX.HasValue &&
                    Math.Abs(slot.SecondaryColumnX.Value - (slot.ColumnX + 40.0)) > 0.001)
                {
                    ShiftValveRelayColumn(block, slot.ColumnX + 40.0, slot.SecondaryColumnX.Value);
                }
                if (block.Functions.Count > 0)
                {
                    var valve = block.Functions[0];
                    if (String.IsNullOrWhiteSpace(entry.PartNumber))
                        MarkPending(valve, entry.Description, new PointD(6, -4));
                    ArrangeLeftLabels(valve, -4, 4);
                    if (!String.IsNullOrWhiteSpace(slot.LocationGroup))
                        fieldFunctions.Add(valve);
                }
                return block;
            }

            // AC solenoid valve (e.g. AC 230V with NeutralNet) and/or protective earth (IncludePe) path.
            var acResult = new CircuitBlockResult();
            var valveVariant = FieldInlineVariant(page, "Y1", PinBase.Directions.Up);
            string articleVariant = ResolveArticleVariant(entry.ArticleVariant);
            string[] pins = ResolvePins(entry.DevicePins, new[] { "1", "2" });

            var acValve = AddSolenoidValve(page, slot.ResolvedDeviceTag, new PointD(slot.ColumnX, slot.DeviceY),
                wrappedDesc, entry.PartNumber, valveVariant.VariantNr, articleVariant);
            acValve.Properties.FUNC_CONNECTIONDESIGNATION[1] = pins[0];
            acValve.Properties.FUNC_CONNECTIONDESIGNATION[2] = pins[1];
            if (String.IsNullOrWhiteSpace(entry.PartNumber))
                MarkPending(acValve, entry.Description, new PointD(6, -4));
            ArrangeLeftLabels(acValve, -4, 4);
            acResult.Functions.Add(acValve);
            if (!String.IsNullOrWhiteSpace(slot.LocationGroup))
                fieldFunctions.Add(acValve);

            string[] liveTerms = new[] { entry.TerminalNumbers[0].Trim(), entry.TerminalNumbers[1].Trim() };
            int defaultWires = entry.IncludePe ? 3 : 2;
            string defaultCabType = entry.IncludePe ? DefaultAcValveCableType : DefaultValveCableType;
            string cableType = ResolveCableType(entry, defaultCabType);
            int wireCount = Math.Max(defaultWires, ResolveCableWireCount(entry, defaultWires));
            double? length = entry.Cable != null ? entry.Cable.LengthMeters : entry.CableLengthMeters;
            string cablePart = entry.Cable != null ? entry.Cable.PartNumber : entry.CablePartNumber;
            string[] suppliedCores = entry.Cable != null ? entry.Cable.CoreIds : entry.CableCoreIds;
            string[] liveCores = (suppliedCores != null && suppliedCores.Length >= 2)
                ? new[] { suppliedCores[0], suppliedCores[1] }
                : new[] { "1", "2" };
            bool neutralReturn = !String.IsNullOrWhiteSpace(entry.NeutralNet) || IsFieldLoopNeutral(effectiveCommon);

            WireSolenoidCoilChannel(page, acResult, acValve, slot.ResolvedStripTag, liveTerms,
                slot.ResolvedCableTag, true, cableType, length, wireCount, wrappedDesc, cablePart, articleVariant,
                liveCores, coreMap, entry.OutputSide, entry.ControlNet, effectiveCommon,
                QualifyRelayConfig(entry.Relay, plant, cabinetLoc), slot.SecondaryColumnX, slot.DeviceY, "",
                neutralReturn, isAc);

            if (entry.IncludePe)
            {
                string peCore = (suppliedCores != null && suppliedCores.Length >= 3 && !String.IsNullOrWhiteSpace(suppliedCores[2]))
                    ? suppliedCores[2].Trim()
                    : (String.IsNullOrWhiteSpace(entry.PeCoreId) ? "GNYE" : entry.PeCoreId.Trim());
                PlaceValvePeBypassLane(page, acResult, slot.ResolvedDeviceTag, slot.ColumnX + 8.0, slot.DeviceY,
                    slot.ResolvedStripTag, slot.ResolvedPeTerminal, entry.EarthNet, entry.PePin,
                    slot.ResolvedCableTag, cableType, length, wireCount, wrappedDesc, articleVariant,
                    peCore, coreMap, !String.IsNullOrWhiteSpace(slot.LocationGroup) ? fieldFunctions : null);
            }

            return acResult;
        }

        private static void ShiftValveRelayColumn(CircuitBlockResult block, double oldX, double newX)
        {
            if (block == null) return;
            double dx = newX - oldX;
            if (Math.Abs(dx) <= 0.001) return;
            for (int i = 0; i < block.Functions.Count; i++)
            {
                var fn = block.Functions[i];
                if (Math.Abs(fn.Location.X - oldX) <= 0.01)
                    fn.Location = new PointD(fn.Location.X + dx, fn.Location.Y);
            }
            for (int i = 0; i < block.Interruptions.Count; i++)
            {
                var ip = block.Interruptions[i];
                if (Math.Abs(ip.Location.X - oldX) <= 0.01)
                    ip.Location = new PointD(ip.Location.X + dx, ip.Location.Y);
            }
            var portKeys = block.Ports.Keys.ToArray();
            for (int i = 0; i < portKeys.Length; i++)
            {
                var pt = block.Ports[portKeys[i]];
                if (Math.Abs(pt.X - oldX) <= 0.01)
                    block.Ports[portKeys[i]] = new PointD(pt.X + dx, pt.Y);
            }
        }

        private static void PlaceValvePeBypassLane(Page page, CircuitBlockResult result, string deviceTag,
            double peX, double valveY, string stripTag, string peTerminal, string rawEarthNet, string rawPePin,
            string cableTag, string cableType, double? cableLength, int wireCount, string description,
            string articleVariant, string peCoreId, EplanApiToolkit.CableCoreMap coreMap, List<Function> fieldFunctions)
        {
            string earthNet = String.IsNullOrWhiteSpace(rawEarthNet) ? "PE" : rawEarthNet.Trim();
            string pePinName = String.IsNullOrWhiteSpace(rawPePin) ? "PE" : rawPePin.Trim();
            string peTerm = String.IsNullOrWhiteSpace(peTerminal) ? "PE1" : peTerminal.Trim();

            var peBoundary = PlaceDevice(page, deviceTag, SpecialSymbolLibraryName, DeviceBoundaryPinSymbol, 0,
                new PointD(peX, valveY), null, null, new[] { pePinName }, false, articleVariant);
            result.Functions.Add(peBoundary);
            if (fieldFunctions != null)
                fieldFunctions.Add(peBoundary);

            var termVariant = FieldInlineVariant(page, "X2_NB", PinBase.Directions.Up);
            PointD peTermPos = new PointD(peX, valveY + 24.0);
            var peTermObj = AddTerminal(page, stripTag, peTerm, peTermPos, TerminalKind.ProtectiveEarth,
                variant: termVariant.VariantNr);
            PointD cabinetSide = FieldPlacePin(peTermObj, 1, peTermPos);
            result.Terminals.Add(peTermObj);

            if (!String.IsNullOrWhiteSpace(cableTag))
            {
                PointD cableAt = new PointD(peX, valveY + 12.0);
                PlaceFieldCableSegment(page, result, cableTag, cableAt, false, cableType, cableLength,
                    wireCount, description, null, articleVariant, peCoreId, coreMap);
            }

            FieldEnd(page, result, "PE", earthNet, cabinetSide, PinBase.Directions.Up);
        }

        private static CircuitBlockResult BuildDualCoilCylinderSlot(Page page, PlannedFieldLoopSlot slot,
            string plant, string cabinetLoc, EplanApiToolkit.CableCoreMap coreMap,
            List<Function> fieldFunctions)
        {
            var entry = slot.Entry;
            var result = new CircuitBlockResult();
            var valveVariant = FieldInlineVariant(page, "Y1", PinBase.Directions.Up);
            string articleVariant = ResolveArticleVariant(entry.ArticleVariant);

            double leftX = slot.ColumnX;
            double rightX = slot.SecondaryColumnX.Value;
            double? relayAX = entry.Relay != null ? (double?)slot.SlotColumnXs[1] : null;
            double? relayBX = entry.CoilBRelay != null
                ? (double?)slot.SlotColumnXs[slot.SlotColumnXs.Length - 1] : null;
            double valveY = slot.DeviceY;

            bool sameTag = String.Equals(slot.ResolvedCoilBTag, slot.ResolvedDeviceTag, StringComparison.OrdinalIgnoreCase);
            double wrapW = Math.Max(18.0, slot.ColumnPitchMm - 6.0);
            string descA = WrapFieldLoopText(
                String.IsNullOrWhiteSpace(entry.CoilBDescription) ? entry.Description + " (动)" : entry.Description,
                wrapW, 1.5, 3);
            string descB = WrapFieldLoopText(
                String.IsNullOrWhiteSpace(entry.CoilBDescription) ? entry.Description + " (原)" : entry.CoilBDescription,
                wrapW, 1.5, 3);
            string[] pinsA = ResolvePins(entry.DevicePins, new[] { "1", "2" });
            string[] pinsB = ResolvePins(entry.CoilBPins, sameTag ? new[] { "3", "4" } : new[] { "1", "2" });
            string effectiveCommon = !String.IsNullOrWhiteSpace(slot.ResolvedCommonNet)
                ? slot.ResolvedCommonNet : ResolveValveEffectiveCommonNet(entry);
            bool isAc = IsFieldLoopAcSupply(entry.SupplyKind) || !String.IsNullOrWhiteSpace(entry.NeutralNet);
            bool neutralReturn = !String.IsNullOrWhiteSpace(entry.NeutralNet) || IsFieldLoopNeutral(effectiveCommon);

            string[] termA, termB;
            ResolveDualCoilTerminals(entry, slot.ResolvedDeviceTag, out termA, out termB);

            bool sharedCable = String.Equals(slot.ResolvedCoilBCableTag, slot.ResolvedCableTag, StringComparison.OrdinalIgnoreCase);
            string defaultSharedType = entry.IncludePe ? DefaultDualPeValveCableType : DefaultDualValveCableType;
            int defaultSharedWires = entry.IncludePe ? 5 : 4;
            string cableTypeA = ResolveCableType(entry, sharedCable ? defaultSharedType : (entry.IncludePe ? DefaultAcValveCableType : DefaultValveCableType));
            int wireCountA = ResolveCableWireCount(entry, sharedCable ? defaultSharedWires : (entry.IncludePe ? 3 : 2));
            double? lengthA = entry.Cable != null ? entry.Cable.LengthMeters : entry.CableLengthMeters;
            string cablePartA = entry.Cable != null ? entry.Cable.PartNumber : entry.CablePartNumber;
            string[] coresA = ResolvePins(entry.Cable != null ? entry.Cable.CoreIds : entry.CableCoreIds, new[] { "1", "2" });
            string[] coresB = ResolvePins(entry.CoilBCableCoreIds, sharedCable ? new[] { "3", "4" } : new[] { "1", "2" });

            // Left coil (Extend / 动侧): Main function owning the single master valve PartNumber.
            var valveA = AddSolenoidValve(page, slot.ResolvedDeviceTag, new PointD(leftX, valveY),
                descA, entry.PartNumber, valveVariant.VariantNr, articleVariant);
            valveA.Properties.FUNC_CONNECTIONDESIGNATION[1] = pinsA[0];
            valveA.Properties.FUNC_CONNECTIONDESIGNATION[2] = pinsA[1];
            if (String.IsNullOrWhiteSpace(entry.PartNumber))
                MarkPending(valveA, descA, new PointD(6, -4));
            ArrangeLeftLabels(valveA, -4, 4);
            result.Functions.Add(valveA);
            if (!String.IsNullOrWhiteSpace(slot.LocationGroup))
                fieldFunctions.Add(valveA);

            WireSolenoidCoilChannel(page, result, valveA, slot.ResolvedStripTag, termA,
                slot.ResolvedCableTag, true, cableTypeA, lengthA, wireCountA, descA, cablePartA, articleVariant,
                coresA, coreMap, entry.OutputSide, entry.ControlNet, effectiveCommon,
                QualifyRelayConfig(entry.Relay, plant, cabinetLoc), relayAX, valveY, "A.",
                neutralReturn, isAc);

            // Right coil (Retract / 原侧): Auxiliary function (main: false, partNumber: null) to avoid BOM double-counting.
            var valveB = PlaceDevice(page, slot.ResolvedCoilBTag, "IEC_symbol", "Y1", valveVariant.VariantNr,
                new PointD(rightX, valveY), descB, null, pinsB, false, articleVariant);
            ArrangeLeftLabels(valveB, -4, 4);
            result.Functions.Add(valveB);
            if (!String.IsNullOrWhiteSpace(slot.LocationGroup))
                fieldFunctions.Add(valveB);

            string cableTypeB = sharedCable ? cableTypeA : ResolveCableType(entry, DefaultValveCableType);
            int wireCountB = sharedCable ? wireCountA : 2;
            WireSolenoidCoilChannel(page, result, valveB, slot.ResolvedStripTag, termB,
                slot.ResolvedCoilBCableTag, !sharedCable, cableTypeB, lengthA, wireCountB, descB,
                sharedCable ? null : cablePartA, articleVariant, coresB, coreMap,
                entry.OutputSide, entry.CoilBDoNet, effectiveCommon,
                QualifyRelayConfig(entry.CoilBRelay, plant, cabinetLoc), relayBX, valveY, "B.",
                neutralReturn, isAc);

            if (entry.IncludePe)
            {
                string peCore = String.IsNullOrWhiteSpace(entry.PeCoreId) ? "GNYE" : entry.PeCoreId.Trim();
                PlaceValvePeBypassLane(page, result, slot.ResolvedDeviceTag, rightX + 8.0, valveY,
                    slot.ResolvedStripTag, slot.ResolvedPeTerminal, entry.EarthNet, entry.PePin,
                    slot.ResolvedCableTag, cableTypeA, lengthA, wireCountA, descA, articleVariant,
                    peCore, coreMap, !String.IsNullOrWhiteSpace(slot.LocationGroup) ? fieldFunctions : null);
            }

            // Optional dual magnetic feedback switches aligned beneath left (Extend) and right (Retract) coils.
            if (slot.FeedbackY.HasValue)
            {
                string fbStrip = !String.IsNullOrWhiteSpace(slot.ResolvedFeedbackStripTag)
                    ? slot.ResolvedFeedbackStripTag : slot.ResolvedStripTag;
                string fbPos = ResolveFeedbackPositiveNet(entry);
                string fbZero = ResolveFeedbackZeroNet(entry);
                string fbEvidence = String.IsNullOrWhiteSpace(entry.FeedbackPinEvidence)
                    ? DefaultSensorPinEvidence : entry.FeedbackPinEvidence;

                if (!String.IsNullOrWhiteSpace(slot.ResolvedExtendFeedbackTag))
                {
                    var extBlock = AddSensor3WireLoop(page, new Sensor3WireLoopConfig
                    {
                        Origin = new PointD(leftX, slot.FeedbackY.Value),
                        DeviceTag = slot.ResolvedExtendFeedbackTag,
                        Description = String.IsNullOrWhiteSpace(entry.ExtendFeedbackDescription)
                            ? entry.Description + " 动到位" : entry.ExtendFeedbackDescription,
                        PartNumber = entry.ExtendFeedbackPartNumber,
                        StripTag = fbStrip,
                        DevicePins = ResolvePins(entry.ExtendFeedbackPins, new[] { "1", "4", "3" }),
                        TerminalNumbers = entry.ExtendFeedbackTerminalNumbers,
                        Output = entry.FeedbackSensorOutput,
                        Magnetic = true,
                        PositiveNet = fbPos,
                        DiNet = entry.ExtendFeedbackDiNet,
                        ZeroNet = fbZero,
                        PinEvidence = fbEvidence
                    });
                    MergeBlockResult(result, extBlock, "ExtendFeedback.");
                    if (extBlock.Functions.Count > 0)
                    {
                        if (String.IsNullOrWhiteSpace(entry.ExtendFeedbackPartNumber))
                            MarkPending(extBlock.Functions[0], entry.Description + " 动到位", new PointD(6, -4));
                        if (!String.IsNullOrWhiteSpace(slot.LocationGroup))
                            fieldFunctions.Add(extBlock.Functions[0]);
                    }
                }

                if (!String.IsNullOrWhiteSpace(slot.ResolvedRetractFeedbackTag))
                {
                    var retBlock = AddSensor3WireLoop(page, new Sensor3WireLoopConfig
                    {
                        Origin = new PointD(rightX, slot.FeedbackY.Value),
                        DeviceTag = slot.ResolvedRetractFeedbackTag,
                        Description = String.IsNullOrWhiteSpace(entry.RetractFeedbackDescription)
                            ? entry.Description + " 原到位" : entry.RetractFeedbackDescription,
                        PartNumber = entry.RetractFeedbackPartNumber,
                        StripTag = fbStrip,
                        DevicePins = ResolvePins(entry.RetractFeedbackPins, new[] { "1", "4", "3" }),
                        TerminalNumbers = entry.RetractFeedbackTerminalNumbers,
                        Output = entry.FeedbackSensorOutput,
                        Magnetic = true,
                        PositiveNet = fbPos,
                        DiNet = entry.RetractFeedbackDiNet,
                        ZeroNet = fbZero,
                        PinEvidence = fbEvidence
                    });
                    MergeBlockResult(result, retBlock, "RetractFeedback.");
                    if (retBlock.Functions.Count > 0)
                    {
                        if (String.IsNullOrWhiteSpace(entry.RetractFeedbackPartNumber))
                            MarkPending(retBlock.Functions[0], entry.Description + " 原到位", new PointD(6, -4));
                        if (!String.IsNullOrWhiteSpace(slot.LocationGroup))
                            fieldFunctions.Add(retBlock.Functions[0]);
                    }
                }
            }

            return result;
        }

        private static void WireSolenoidCoilChannel(Page page, CircuitBlockResult result, Function valve,
            string stripTag, string[] terminals, string cableTag, bool upperCableIsMain, string cableType,
            double? cableLength, int cableWireCount, string cableDescription, string cablePartNumber,
            string articleVariant, string[] coreIds, EplanApiToolkit.CableCoreMap coreMap,
            FieldOutputSide outputSide, string doNet, string commonNet, ValveRelayConfig relay,
            double? relayColumnX, double valveY, string portPrefix,
            bool neutralReturn = false, bool isAcSupply = false)
        {
            bool high = outputSide == FieldOutputSide.HighSide;
            bool upperNeutral = neutralReturn && !high && relay == null;
            bool lowerNeutral = neutralReturn && (high || relay != null);
            PointD positive = PlaceInlineTerminalAndCable(page, result, valve, 0, stripTag, terminals[0],
                cableTag, upperCableIsMain, cableType, cableLength, cableWireCount, cableDescription,
                cablePartNumber, articleVariant, coreIds[0], coreMap, upperNeutral);
            PointD negative = PlaceInlineTerminalAndCable(page, result, valve, 1, stripTag, terminals[1],
                cableTag, false, cableType, cableLength, cableWireCount, cableDescription,
                null, articleVariant, coreIds[1], coreMap, lowerNeutral);

            if (relay == null)
            {
                string posKey = isAcSupply ? (high ? "L" : "N") : (high ? "DO" : "+24V");
                string negKey = isAcSupply ? (high ? "N" : "L") : (high ? "0V" : "DO");
                FieldEnd(page, result, portPrefix + posKey, high ? doNet : commonNet,
                    positive, PinBase.Directions.Up);
                FieldEnd(page, result, portPrefix + negKey, high ? commonNet : doNet,
                    negative, PinBase.Directions.Down);
                return;
            }

            var coilVariant = FieldInlineVariant(page, "K", PinBase.Directions.Up);
            var contactVariant = FieldInlineVariant(page, relay.NormallyClosed ? "O" : "S", PinBase.Directions.Up);
            var contactAt = FieldStep(positive, PinBase.Directions.Up, 12);
            var contact = relay.NormallyClosed
                ? AddContactNC(page, relay.Tag, contactAt, cableDescription, relay.ContactPins, contactVariant.VariantNr)
                : AddContactNO(page, relay.Tag, contactAt, cableDescription, relay.ContactPins, contactVariant.VariantNr);
            var feed = FieldPlacePin(contact, 1, contactAt);
            result.Functions.Add(contact);
            FieldEnd(page, result, portPrefix + (isAcSupply ? "ValveL" : "Valve+24V"), relay.ValveFeedNet, feed, PinBase.Directions.Up);
            FieldEnd(page, result, portPrefix + (isAcSupply ? "ValveN" : "Valve0V"), commonNet, negative, PinBase.Directions.Down);

            double coilX = relayColumnX.HasValue ? relayColumnX.Value : valve.Location.X + 40;
            var coil = AddCoil(page, relay.Tag, new PointD(coilX, valveY), cableDescription,
                relay.PartNumber, coilVariant.VariantNr);
            coil.Properties.FUNC_CONNECTIONDESIGNATION[1] = relay.CoilPins[0];
            coil.Properties.FUNC_CONNECTIONDESIGNATION[2] = relay.CoilPins[1];
            if (String.IsNullOrWhiteSpace(relay.PartNumber))
                MarkPending(coil, cableDescription, new PointD(6, -4));
            ArrangeLeftLabels(coil, -4, 4);
            result.Functions.Add(coil);
            FieldEnd(page, result, portPrefix + (high ? "DO" : "CoilCommon"),
                high ? doNet : relay.CoilCommonNet, BlockPin(coil, 0), PinBase.Directions.Up);
            FieldEnd(page, result, portPrefix + (high ? "CoilCommon" : "DO"),
                high ? relay.CoilCommonNet : doNet, BlockPin(coil, 1), PinBase.Directions.Down);
        }

        private static CircuitBlockResult BuildSensor3WireSlot(Page page, PlannedFieldLoopSlot slot,
            EplanApiToolkit.CableCoreMap coreMap, List<Function> fieldFunctions)
        {
            var entry = slot.Entry;
            FieldCableConfig cable = !String.IsNullOrWhiteSpace(slot.ResolvedCableTag)
                ? BuildResolvedFieldCableConfig(entry, slot.ResolvedCableTag, 3,
                    "3 x 0.34 mm²", new[] { "BN", "BK", "BU" }, coreMap)
                : null;

            var sensorConfig = new Sensor3WireLoopConfig
            {
                Origin = new PointD(slot.ColumnX, slot.DeviceY),
                DeviceTag = slot.ResolvedDeviceTag,
                Description = entry.Description,
                PartNumber = entry.PartNumber,
                StripTag = slot.ResolvedStripTag,
                DevicePins = ResolvePins(entry.DevicePins, new[] { "1", "4", "3" }),
                TerminalNumbers = entry.TerminalNumbers,
                Output = entry.SensorOutput,
                Magnetic = entry.MagneticSensor,
                NormallyClosed = entry.NormallyClosed,
                Variant = entry.SensorVariant,
                NativePinIndices = entry.SensorNativePinIndices ?? new[] { 0, 1, 2 },
                PositiveNet = entry.SupplyNet,
                DiNet = entry.ControlNet,
                ZeroNet = entry.CommonNet,
                PinEvidence = String.IsNullOrWhiteSpace(entry.PinEvidence) ? DefaultSensorPinEvidence : entry.PinEvidence,
                Cable = cable
            };

            var block = AddSensor3WireLoop(page, sensorConfig);
            if (block.Functions.Count > 0)
            {
                var sensor = block.Functions[0];
                if (String.IsNullOrWhiteSpace(entry.PartNumber))
                    MarkPending(sensor, entry.Description, new PointD(6, -4));
                if (!String.IsNullOrWhiteSpace(slot.LocationGroup))
                    fieldFunctions.Add(sensor);
            }
            return block;
        }

        private static CircuitBlockResult BuildButtonOrLimitSlot(Page page, PlannedFieldLoopSlot slot,
            EplanApiToolkit.CableCoreMap coreMap, List<Function> fieldFunctions)
        {
            var entry = slot.Entry;
            FieldCableConfig cable = !String.IsNullOrWhiteSpace(slot.ResolvedCableTag)
                ? BuildResolvedFieldCableConfig(entry, slot.ResolvedCableTag, 2,
                    DefaultValveCableType, new[] { "1", "2" }, coreMap)
                : null;
            string[] defaultPins = entry.NormallyClosed ? new[] { "21", "22" } : new[] { "13", "14" };

            var buttonConfig = new ButtonDiLoopConfig
            {
                Origin = new PointD(slot.ColumnX, slot.DeviceY),
                DeviceTag = slot.ResolvedDeviceTag,
                Description = entry.Description,
                PartNumber = entry.PartNumber,
                StripTag = slot.ResolvedStripTag,
                DevicePins = ResolvePins(entry.DevicePins, defaultPins),
                TerminalNumbers = entry.TerminalNumbers,
                Contact = entry.ButtonContact,
                NormallyClosed = entry.NormallyClosed,
                MainContact = entry.MainContact,
                ActuatedContact = entry.ActuatedContact,
                PositiveNet = ResolveButtonPositiveNet(entry),
                DiNet = entry.ControlNet,
                Cable = cable
            };

            var block = AddButtonDiLoop(page, buttonConfig);
            if (block.Functions.Count > 0)
            {
                var button = block.Functions[0];
                bool isMain = entry.MainContact && entry.ButtonContact != ButtonDiContact.EmergencyStopAuxiliary;
                if (isMain && String.IsNullOrWhiteSpace(entry.PartNumber))
                    MarkPending(button, entry.Description, new PointD(6, -4));
                ArrangeLeftLabels(button, -4, 4);
                if (!String.IsNullOrWhiteSpace(slot.LocationGroup))
                    fieldFunctions.Add(button);
            }
            return block;
        }

        private static CircuitBlockResult BuildRelayCoilSlot(Page page, PlannedFieldLoopSlot slot,
            List<Function> fieldFunctions)
        {
            var entry = slot.Entry;
            var result = new CircuitBlockResult();
            var coilVariant = FieldInlineVariant(page, "K", PinBase.Directions.Up);
            string[] coilPins = ResolvePins(entry.DevicePins, new[] { "A1", "A2" });

            var coil = AddCoil(page, slot.ResolvedDeviceTag, new PointD(slot.ColumnX, slot.DeviceY),
                entry.Description, entry.PartNumber, coilVariant.VariantNr, ResolveArticleVariant(entry.ArticleVariant));
            coil.Properties.FUNC_CONNECTIONDESIGNATION[1] = coilPins[0];
            coil.Properties.FUNC_CONNECTIONDESIGNATION[2] = coilPins[1];
            if (String.IsNullOrWhiteSpace(entry.PartNumber))
                MarkPending(coil, entry.Description, new PointD(6, -4));
            ArrangeLeftLabels(coil, -4, 4);
            result.Functions.Add(coil);
            if (!String.IsNullOrWhiteSpace(slot.LocationGroup))
                fieldFunctions.Add(coil);

            PointD upperEnd = BlockPin(coil, 0);
            PointD lowerEnd = BlockPin(coil, 1);
            if (entry.TerminalNumbers != null && entry.TerminalNumbers.Length == 2)
            {
                upperEnd = PlaceInlineTerminalOnly(page, result, coil, 0, slot.ResolvedStripTag, entry.TerminalNumbers[0]);
                lowerEnd = PlaceInlineTerminalOnly(page, result, coil, 1, slot.ResolvedStripTag, entry.TerminalNumbers[1]);
            }

            bool high = entry.OutputSide == FieldOutputSide.HighSide;
            FieldEnd(page, result, high ? "CMD" : "+24V", high ? entry.ControlNet : entry.CommonNet,
                upperEnd, PinBase.Directions.Up);
            FieldEnd(page, result, high ? "0V" : "CMD", high ? entry.CommonNet : entry.ControlNet,
                lowerEnd, PinBase.Directions.Down);

            if (entry.RelayContactPins != null && slot.SecondaryColumnX.HasValue)
            {
                var contactVariant = FieldInlineVariant(page, entry.RelayContactNormallyClosed ? "O" : "S", PinBase.Directions.Up);
                var contactPos = new PointD(slot.SecondaryColumnX.Value, slot.DeviceY);
                var contact = entry.RelayContactNormallyClosed
                    ? AddContactNC(page, slot.ResolvedDeviceTag, contactPos, entry.Description,
                        entry.RelayContactPins, contactVariant.VariantNr)
                    : AddContactNO(page, slot.ResolvedDeviceTag, contactPos, entry.Description,
                        entry.RelayContactPins, contactVariant.VariantNr);
                ArrangeLeftLabels(contact, -4, 4);
                result.Functions.Add(contact);
                FieldEnd(page, result, "ContactFeed", entry.RelayContactFeedNet,
                    BlockPin(contact, 0), PinBase.Directions.Up);
                FieldEnd(page, result, "ContactOut", entry.RelayContactOutputNet,
                    BlockPin(contact, 1), PinBase.Directions.Down);
            }

            return result;
        }

        private static CircuitBlockResult BuildAlarmOrIndicatorSlot(Page page, PlannedFieldLoopSlot slot,
            EplanApiToolkit.CableCoreMap coreMap, List<Function> fieldFunctions)
        {
            var entry = slot.Entry;
            var result = new CircuitBlockResult();
            var lampVariant = FieldInlineVariant(page, "H", PinBase.Directions.Up);
            string[] lampPins = ResolvePins(entry.DevicePins, new[] { "X1", "X2" });
            string articleVariant = ResolveArticleVariant(entry.ArticleVariant);

            var lamp = AddPilotLamp(page, slot.ResolvedDeviceTag, new PointD(slot.ColumnX, slot.DeviceY),
                entry.Description, entry.PartNumber, lampPins, lampVariant.VariantNr, true, articleVariant);
            if (String.IsNullOrWhiteSpace(entry.PartNumber))
                MarkPending(lamp, entry.Description, new PointD(6, -4));
            ArrangeLeftLabels(lamp, -4, 4);
            result.Functions.Add(lamp);
            if (!String.IsNullOrWhiteSpace(slot.LocationGroup))
                fieldFunctions.Add(lamp);

            PointD upperEnd = BlockPin(lamp, 0);
            PointD lowerEnd = BlockPin(lamp, 1);
            if (entry.TerminalNumbers != null && entry.TerminalNumbers.Length == 2)
            {
                if (!String.IsNullOrWhiteSpace(slot.ResolvedCableTag))
                {
                    string cableType = ResolveCableType(entry, DefaultValveCableType);
                    int wireCount = ResolveCableWireCount(entry, 2);
                    double? length = entry.Cable != null ? entry.Cable.LengthMeters : entry.CableLengthMeters;
                    string cablePart = entry.Cable != null ? entry.Cable.PartNumber : entry.CablePartNumber;
                    string[] cores = ResolvePins(entry.Cable != null ? entry.Cable.CoreIds : entry.CableCoreIds,
                        new[] { "1", "2" });

                    upperEnd = PlaceInlineTerminalAndCable(page, result, lamp, 0, slot.ResolvedStripTag,
                        entry.TerminalNumbers[0], slot.ResolvedCableTag, true, cableType, length, wireCount,
                        entry.Description, cablePart, articleVariant, cores[0], coreMap);
                    lowerEnd = PlaceInlineTerminalAndCable(page, result, lamp, 1, slot.ResolvedStripTag,
                        entry.TerminalNumbers[1], slot.ResolvedCableTag, false, cableType, length, wireCount,
                        entry.Description, null, articleVariant, cores[1], coreMap);
                }
                else
                {
                    upperEnd = PlaceInlineTerminalOnly(page, result, lamp, 0, slot.ResolvedStripTag, entry.TerminalNumbers[0]);
                    lowerEnd = PlaceInlineTerminalOnly(page, result, lamp, 1, slot.ResolvedStripTag, entry.TerminalNumbers[1]);
                }
            }

            bool high = entry.OutputSide == FieldOutputSide.HighSide;
            FieldEnd(page, result, high ? "DO" : "+24V", high ? entry.ControlNet : entry.CommonNet,
                upperEnd, PinBase.Directions.Up);
            FieldEnd(page, result, high ? "0V" : "DO", high ? entry.CommonNet : entry.ControlNet,
                lowerEnd, PinBase.Directions.Down);
            return result;
        }

        private static System.Reflection.PropertyInfo FindFieldLoopScalarPropertySafe(Type type, string name)
        {
            if (type == null || String.IsNullOrEmpty(name)) return null;
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.DeclaredOnly;
            for (Type t = type; t != null; t = t.BaseType)
            {
                var props = t.GetProperties(flags);
                for (int i = 0; i < props.Length; i++)
                {
                    if (String.Equals(props[i].Name, name, StringComparison.Ordinal) &&
                        props[i].GetIndexParameters().Length == 0)
                        return props[i];
                }
            }
            var allProps = type.GetProperties(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            for (int i = 0; i < allProps.Length; i++)
            {
                if (String.Equals(allProps[i].Name, name, StringComparison.Ordinal) &&
                    allProps[i].GetIndexParameters().Length == 0)
                    return allProps[i];
            }
            return null;
        }

        private static void SetFieldLoopNeutralPotentialSafe(Terminal terminal)
        {
            if (terminal == null || terminal.Pins == null) return;
            int limit = Math.Min(2, terminal.Pins.Length);
            for (int i = 0; i < limit; i++)
            {
                var pin = terminal.Pins[i];
                if (pin == null) continue;
                try
                {
                    var prop = FindFieldLoopScalarPropertySafe(pin.GetType(), "PinPotential");
                    if (prop != null && prop.CanWrite && prop.PropertyType.IsEnum)
                    {
                        object nVal = Enum.Parse(prop.PropertyType, "N");
                        prop.SetValue(pin, nVal, null);
                    }
                }
                catch (ArgumentException) { }
                catch (System.Reflection.AmbiguousMatchException) { }
                catch (System.Reflection.TargetInvocationException) { }
            }
        }

        private static PointD PlaceInlineTerminalOnly(Page page, CircuitBlockResult result, Function device,
            int pinIndex, string stripTag, string terminalNumber, bool neutralPotential = false)
        {
            PointD from = BlockPin(device, pinIndex);
            var direction = device.Pins[pinIndex].Direction;
            var variant = FieldInlineVariant(page, "X2_NB", direction);
            PointD near = FieldStep(from, direction, 20 + 8 * pinIndex);
            var term = AddTerminal(page, stripTag, terminalNumber, near, variant: variant.VariantNr);
            if (neutralPotential)
                SetFieldLoopNeutralPotentialSafe(term);
            PointD cabinetSide = FieldPlacePin(term, 1, near);
            result.Terminals.Add(term);
            return cabinetSide;
        }

        private static PointD PlaceInlineTerminalAndCable(Page page, CircuitBlockResult result, Function device,
            int pinIndex, string stripTag, string terminalNumber, string cableTag, bool isMainCable,
            string cableType, double? lengthMeters, int wireCount, string description, string partNumber,
            string articleVariant, string coreId, EplanApiToolkit.CableCoreMap coreMap,
            bool neutralPotential = false)
        {
            PointD from = BlockPin(device, pinIndex);
            var direction = device.Pins[pinIndex].Direction;
            PointD cabinetSide = PlaceInlineTerminalOnly(page, result, device, pinIndex, stripTag, terminalNumber, neutralPotential);
            PointD cableAt = FieldStep(from, direction, 8 + 4 * pinIndex);
            PlaceFieldCableSegment(page, result, cableTag, cableAt, isMainCable, cableType, lengthMeters,
                wireCount, description, partNumber, articleVariant, coreId, coreMap);
            return cabinetSide;
        }

        private static Cable PlaceFieldCableSegment(Page page, CircuitBlockResult result, string cableTag,
            PointD at, bool isMain, string cableType, double? lengthMeters, int wireCount, string description,
            string partNumber, string articleVariant, string coreId, EplanApiToolkit.CableCoreMap coreMap)
        {
            var before = new HashSet<string>(page.Functions.OfType<ConnectionDefinitionPoint>()
                .Where(point => point.IsValid && point.IsPlaced &&
                    Math.Abs(point.Location.X - at.X) < .001 && Math.Abs(point.Location.Y - at.Y) < .001)
                .Select(point => point.ObjectIdentifier.ToString()), StringComparer.Ordinal);

            string lengthText = lengthMeters.HasValue
                ? lengthMeters.Value.ToString(CultureInfo.InvariantCulture) : null;
            string descText = isMain && !lengthMeters.HasValue && String.IsNullOrWhiteSpace(description)
                ? "待核：电缆长度" : description;

            var cable = AddCableDefinition(page, cableTag, new PointD(at.X - 1.2, at.Y), new PointD(at.X + 1.2, at.Y),
                isMain, cableType, lengthText, wireCount, descText, partNumber, articleVariant);

            var core = page.Functions.OfType<ConnectionDefinitionPoint>()
                .Where(point => point.IsValid && point.IsPlaced &&
                    Math.Abs(point.Location.X - at.X) < .001 && Math.Abs(point.Location.Y - at.Y) < .001)
                .SingleOrDefault(point => !before.Contains(point.ObjectIdentifier.ToString()));
            if (core == null)
                core = (ConnectionDefinitionPoint)PlaceSymbol(page, "CDP", 0, at);
            core.Name = cableTag;
            core.IsMainFunction = false;
            coreMap.Add(core, coreId);
            result.Cables.Add(cable);
            return cable;
        }

        private static void PlaceColumnCaption(Page page, FieldLoopBatchConfig config, PlannedFieldLoopSlot slot,
            CircuitBlockResult block)
        {
            double anchorX = slot.ColumnX + slot.LabelOffsetXMm;
            double anchorY = config.BottomLeft.Y + config.GridMm + (slot.RotateLabel90 ? 0 : slot.LabelOffsetYMm);
            if (anchorX < config.BottomLeft.X + 1.0) anchorX = config.BottomLeft.X + 1.0;
            if (anchorX > config.TopRight.X - 2.0) anchorX = config.TopRight.X - 2.0;
            if (anchorY < config.BottomLeft.Y + 1.0) anchorY = config.BottomLeft.Y + 1.0;
            if (anchorY > config.TopRight.Y - 2.0) anchorY = config.TopRight.Y - 2.0;

            string rawText = slot.Entry.Description ?? "";
            double fontHeight = 1.6;
            string fittedText = rawText;

            if (slot.RotateLabel90)
            {
                // Compute strict ceiling below FeedbackY / devices / lower field components so 90-deg vertical
                // bottom text NEVER rises into FeedbackY or device symbols.
                double lowestY = slot.FeedbackY.HasValue ? Math.Min(slot.DeviceY, slot.FeedbackY.Value) : slot.DeviceY;
                if (block != null)
                {
                    for (int i = 0; i < block.Functions.Count; i++)
                    {
                        if (block.Functions[i].Location.Y < lowestY)
                            lowestY = block.Functions[i].Location.Y;
                    }
                }
                double ceilingY = lowestY - 8.0;
                if (block != null)
                {
                    for (int i = 0; i < block.Terminals.Count; i++)
                    {
                        double ty = block.Terminals[i].Location.Y;
                        if (ty > config.BottomLeft.Y + 12.0 && ty - 6.0 < ceilingY)
                            ceilingY = ty - 6.0;
                    }
                    for (int i = 0; i < block.Interruptions.Count; i++)
                    {
                        double iy = block.Interruptions[i].Location.Y;
                        if (iy > config.BottomLeft.Y + 12.0 && iy - 6.0 < ceilingY)
                            ceilingY = iy - 6.0;
                    }
                }
                if (ceilingY - anchorY < 18.0)
                    anchorY = Math.Max(config.BottomLeft.Y + 1.5, Math.Min(anchorY, config.BottomLeft.Y + 2.0));

                double maxVerticalMm = Math.Max(4.0, ceilingY - anchorY);
                double[] candidateHeights = new[] { 1.6, 1.4, 1.2, 1.05 };
                bool fitted = false;
                for (int hIdx = 0; hIdx < candidateHeights.Length; hIdx++)
                {
                    double h = candidateHeights[hIdx];
                    int maxLines = Math.Max(1, Math.Min(4, (int)Math.Floor((slot.ColumnPitchMm - 4.0) / (h * 1.8))));
                    string wrapped = WrapFieldLoopText(rawText, maxVerticalMm, h, maxLines);
                    double lenMm = EstimateFieldLoopTextWidthMm(wrapped, h * 1.5, h * 0.875);
                    if (lenMm <= maxVerticalMm + 0.01 && !wrapped.EndsWith("…", StringComparison.Ordinal))
                    {
                        fontHeight = h;
                        fittedText = wrapped;
                        fitted = true;
                        break;
                    }
                    fontHeight = h;
                    fittedText = wrapped;
                }
                if (!fitted)
                {
                    // Final safety guarantee: enforce anchorY + renderedVerticalLen <= ceilingY.
                    double cjkW = fontHeight * 1.5;
                    double asciiW = fontHeight * 0.875;
                    int maxLines = Math.Max(1, Math.Min(4, (int)Math.Floor((slot.ColumnPitchMm - 4.0) / (fontHeight * 1.8))));
                    fittedText = WrapFieldLoopText(rawText, maxVerticalMm, fontHeight, maxLines);
                    if (EstimateFieldLoopTextWidthMm(fittedText, cjkW, asciiW) > maxVerticalMm)
                    {
                        double w = EstimateFieldLoopTextWidthMm(fittedText, cjkW, asciiW);
                        if (w > 0.001)
                            fontHeight = Math.Max(0.9, fontHeight * (maxVerticalMm / w));
                    }
                }
            }
            else
            {
                double maxHorizMm = Math.Max(12.0, slot.ColumnPitchMm - 4.0);
                fittedText = WrapFieldLoopText(rawText, maxHorizMm, fontHeight, 2);
                double renderedW = EstimateFieldLoopTextWidthMm(fittedText, fontHeight * 1.5, fontHeight * 0.875);
                if (renderedW > maxHorizMm && renderedW > 0.001)
                    fontHeight = Math.Max(1.15, fontHeight * (maxHorizMm / renderedW));
            }

            var caption = AddZoneLabel(page, fittedText, new PointD(anchorX, anchorY), fontHeight);
            if (slot.RotateLabel90)
                caption.Rotation = Math.PI / 2;
        }

        private static void BuildPageFieldLocationBoxes(Page page, FieldLoopBatchConfig config,
            PlannedFieldLoopPage plannedPage, string plant, List<Function>[] slotFieldFunctions,
            List<Cable> pageCables, List<Terminal> pageTerminals, List<LocationBox> targetBoxes)
        {
            var pagePlacedBoxes = new List<Tuple<double, double, double, double>>();
            foreach (var plannedBox in plannedPage.LocationBoxes)
            {
                var members = new List<Function>();
                foreach (int slotIndex in plannedBox.SlotIndices)
                {
                    if (slotIndex >= 0 && slotIndex < slotFieldFunctions.Length && slotFieldFunctions[slotIndex] != null)
                        members.AddRange(slotFieldFunctions[slotIndex]);
                }
                if (members.Count == 0) continue;

                var bands = ClusterFieldFunctionsByVerticalBand(members, pageCables, pageTerminals,
                    plannedBox.LeftX, plannedBox.RightX);
                for (int b = 0; b < bands.Count; b++)
                {
                    var band = bands[b];
                    double minX, minY, maxX, maxY;
                    MeasureFunctionGroupBounds(band, out minX, out minY, out maxX, out maxY);

                    double boxLeft = Math.Max(config.BottomLeft.X + 2.0, Math.Min(plannedBox.LeftX, minX - 3.5));
                    double boxRight = Math.Min(config.TopRight.X - 2.0, Math.Max(plannedBox.RightX, maxX + 3.5));
                    double boxBottom = Math.Max(config.BottomLeft.Y + 2.0, minY - 3.0);
                    double boxTop = Math.Min(config.TopRight.Y - 2.0, maxY + 3.0);

                    ClampLocationBoxAwayFromObstacles(ref boxBottom, ref boxTop, boxLeft, boxRight,
                        minY, maxY, pageCables, pageTerminals);

                    // Enforce >= 4.0 mm horizontal clearance from any previous vertically overlapping cyan box on this page.
                    for (int pIdx = 0; pIdx < pagePlacedBoxes.Count; pIdx++)
                    {
                        var prev = pagePlacedBoxes[pIdx];
                        bool yOverlap = prev.Item2 < boxTop && prev.Item4 > boxBottom;
                        if (yOverlap && prev.Item3 <= boxRight && boxLeft < prev.Item3 + 4.0)
                            boxLeft = prev.Item3 + 4.0;
                    }

                    if (!(boxRight > boxLeft && boxTop > boxBottom))
                        continue;

                    string label = b == 0 ? plannedBox.Label : null;
                    var box = AddLocationBox(page, plant, plannedBox.LocationGroup,
                        new PointD(boxLeft, boxBottom), new PointD(boxRight, boxTop), label);
                    StyleFieldLocationBoxCyanDashed(box);
                    targetBoxes.Add(box);
                    pagePlacedBoxes.Add(Tuple.Create(boxLeft, boxBottom, boxRight, boxTop));
                }
            }
        }

        private static List<List<Function>> ClusterFieldFunctionsByVerticalBand(List<Function> members,
            List<Cable> cables, List<Terminal> terminals, double leftX, double rightX)
        {
            var ordered = members.OrderByDescending(f => f.Location.Y).ToList();
            var bands = new List<List<Function>>();
            foreach (var item in ordered)
            {
                if (bands.Count == 0)
                {
                    bands.Add(new List<Function> { item });
                    continue;
                }
                var currentBand = bands[bands.Count - 1];
                double currentMinY = currentBand.Min(f => f.Location.Y);
                if (Math.Abs(currentMinY - item.Location.Y) > 30.0 ||
                    HasObstacleBetweenY(item.Location.Y, currentMinY, leftX, rightX, cables, terminals))
                {
                    bands.Add(new List<Function> { item });
                }
                else
                {
                    currentBand.Add(item);
                }
            }
            return bands;
        }

        private static bool HasObstacleBetweenY(double lowY, double highY, double leftX, double rightX,
            List<Cable> cables, List<Terminal> terminals)
        {
            if (highY <= lowY) return false;
            foreach (var cable in cables)
            {
                var area = cable.GetLogicalArea();
                double cx0 = Math.Min(area.LowerLeft.X, area.UpperRight.X);
                double cx1 = Math.Max(area.LowerLeft.X, area.UpperRight.X);
                double cy = (area.LowerLeft.Y + area.UpperRight.Y) / 2.0;
                if (cx1 >= leftX && cx0 <= rightX && cy > lowY && cy < highY)
                    return true;
            }
            foreach (var term in terminals)
            {
                double tx = term.Location.X;
                double ty = term.Location.Y;
                if (tx >= leftX && tx <= rightX && ty > lowY && ty < highY)
                    return true;
            }
            return false;
        }

        private static void MeasureFunctionGroupBounds(List<Function> functions,
            out double minX, out double minY, out double maxX, out double maxY)
        {
            minX = Double.PositiveInfinity;
            minY = Double.PositiveInfinity;
            maxX = Double.NegativeInfinity;
            maxY = Double.NegativeInfinity;
            foreach (var f in functions)
            {
                var box = f.GetBoundingBox();
                if (box != null && box.Length >= 2)
                {
                    foreach (var pt in box)
                    {
                        if (pt.X < minX) minX = pt.X;
                        if (pt.X > maxX) maxX = pt.X;
                        if (pt.Y < minY) minY = pt.Y;
                        if (pt.Y > maxY) maxY = pt.Y;
                    }
                }
                else
                {
                    if (f.Location.X - 4 < minX) minX = f.Location.X - 4;
                    if (f.Location.X + 4 > maxX) maxX = f.Location.X + 4;
                    if (f.Location.Y - 4 < minY) minY = f.Location.Y - 4;
                    if (f.Location.Y + 4 > maxY) maxY = f.Location.Y + 4;
                }
            }
        }

        private static void ClampLocationBoxAwayFromObstacles(ref double boxBottom, ref double boxTop,
            double boxLeft, double boxRight, double bodyMinY, double bodyMaxY,
            List<Cable> cables, List<Terminal> terminals)
        {
            foreach (var cable in cables)
            {
                var area = cable.GetLogicalArea();
                double cx0 = Math.Min(area.LowerLeft.X, area.UpperRight.X);
                double cx1 = Math.Max(area.LowerLeft.X, area.UpperRight.X);
                if (cx1 < boxLeft || cx0 > boxRight) continue;
                double cy0 = Math.Min(area.LowerLeft.Y, area.UpperRight.Y);
                double cy1 = Math.Max(area.LowerLeft.Y, area.UpperRight.Y);
                if (cy0 > bodyMaxY)
                    boxTop = Math.Min(boxTop, Math.Max(bodyMaxY + 0.5, cy0 - 1.0));
                else if (cy1 < bodyMinY)
                    boxBottom = Math.Max(boxBottom, Math.Min(bodyMinY - 0.5, cy1 + 1.0));
            }
            foreach (var term in terminals)
            {
                var box = term.GetBoundingBox();
                double tx0 = box != null && box.Length >= 2 ? box.Min(p => p.X) : term.Location.X - 2;
                double tx1 = box != null && box.Length >= 2 ? box.Max(p => p.X) : term.Location.X + 2;
                if (tx1 < boxLeft || tx0 > boxRight) continue;
                double ty0 = box != null && box.Length >= 2 ? box.Min(p => p.Y) : term.Location.Y - 2;
                double ty1 = box != null && box.Length >= 2 ? box.Max(p => p.Y) : term.Location.Y + 2;
                if (ty0 > bodyMaxY)
                    boxTop = Math.Min(boxTop, Math.Max(bodyMaxY + 0.5, ty0 - 1.0));
                else if (ty1 < bodyMinY)
                    boxBottom = Math.Max(boxBottom, Math.Min(bodyMinY - 0.5, ty1 + 1.0));
            }
        }

        private static void SetFieldLoopTextColor(G.Text text, short colorId)
        {
            if (text == null) return;
            var current = text.Pen;
            text.Pen = new G.Pen(colorId, current.StyleId, 1.0, current.Width, current.LineEndType);
        }

        private static string ShortFieldLoopVisibleTag(string fullTag)
        {
            if (String.IsNullOrWhiteSpace(fullTag)) return "";
            string trimmed = fullTag.Trim();
            int plus = trimmed.IndexOf('+');
            return plus >= 0 ? trimmed.Substring(plus) : trimmed;
        }

        private static string[] BuildAutoFieldLoopNoteLines(PlannedFieldLoopPage plannedPage, out string title)
        {
            title = plannedPage.PageTitle + " 配电说明";
            var bullets = new List<string>();
            var strips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < plannedPage.Slots.Length; i++)
            {
                var slot = plannedPage.Slots[i];
                var entry = slot.Entry;
                string shortTag = ShortFieldLoopVisibleTag(slot.ResolvedDeviceTag);
                if (!String.IsNullOrWhiteSpace(slot.ResolvedStripTag))
                    strips.Add(ShortFieldLoopVisibleTag(slot.ResolvedStripTag));
                if (!String.IsNullOrWhiteSpace(slot.ResolvedFeedbackStripTag))
                    strips.Add(ShortFieldLoopVisibleTag(slot.ResolvedFeedbackStripTag));

                string nets = "";
                if (!String.IsNullOrWhiteSpace(entry.ControlNet))
                    nets = entry.ControlNet.Trim();
                if (!String.IsNullOrWhiteSpace(entry.CoilBDoNet))
                    nets += " / " + entry.CoilBDoNet.Trim();
                string effectiveCommon = ResolveValveEffectiveCommonNet(entry);
                if (!String.IsNullOrWhiteSpace(effectiveCommon))
                    nets += (nets.Length > 0 ? "，公共端 " : "公共端 ") + effectiveCommon;
                else if (!String.IsNullOrWhiteSpace(entry.SupplyNet))
                    nets += (nets.Length > 0 ? "，电源 " : "电源 ") + entry.SupplyNet.Trim();
                if (entry.IncludePe)
                    nets += " + " + (String.IsNullOrWhiteSpace(entry.EarthNet) ? "PE" : entry.EarthNet.Trim());
                string supplySuffix = String.IsNullOrWhiteSpace(entry.SupplyKind) ? "" : " [" + entry.SupplyKind.Trim() + "]";

                bullets.Add(shortTag + " " + entry.Description.Trim() + supplySuffix + (nets.Length > 0 ? " (" + nets + ")" : ""));

                if (!String.IsNullOrWhiteSpace(slot.ResolvedCableTag))
                {
                    string cableType = ResolveCableType(entry,
                        entry.Kind == FieldLoopKind.DualCoilCylinder ? DefaultDualValveCableType : DefaultValveCableType);
                    double? len = entry.Cable != null ? entry.Cable.LengthMeters : entry.CableLengthMeters;
                    string lenText = len.HasValue
                        ? " (" + len.Value.ToString("0.#", CultureInfo.InvariantCulture) + " m)"
                        : "";
                    bullets.Add("现场电缆 " + ShortFieldLoopVisibleTag(slot.ResolvedCableTag) + ": " + cableType + lenText);
                }
            }
            if (strips.Count > 0)
                bullets.Add("端子排: " + String.Join(" / ", strips.ToArray()) + "，按图纸线号及芯序接线。");
            return bullets.ToArray();
        }

        private static void DrawSparseFieldLoopNoteBox(Page page, FieldLoopBatchConfig config,
            PlannedFieldLoopPage plannedPage)
        {
            if (plannedPage.TotalColumns > 2 || plannedPage.ColumnXs == null || plannedPage.ColumnXs.Length == 0)
                return;
            double areaWidth = config.TopRight.X - config.BottomLeft.X;
            if (areaWidth < 240.0) return;

            string title;
            string[] bullets;
            if (config.NoteLines != null)
            {
                var cleaned = config.NoteLines
                    .Where(l => !String.IsNullOrWhiteSpace(l))
                    .Select(l => l.Trim())
                    .ToArray();
                if (cleaned.Length == 0) return;
                if (cleaned.Length >= 2 && !cleaned[0].StartsWith("·", StringComparison.Ordinal) &&
                    !cleaned[0].StartsWith("-", StringComparison.Ordinal))
                {
                    title = cleaned[0];
                    bullets = cleaned.Skip(1).ToArray();
                }
                else
                {
                    title = plannedPage.PageTitle + " 配电说明";
                    bullets = cleaned;
                }
            }
            else
            {
                bullets = BuildAutoFieldLoopNoteLines(plannedPage, out title);
            }
            if (bullets.Length == 0) return;

            double contentRight = plannedPage.ColumnXs.Max() + 20.0;
            if (plannedPage.LocationBoxes != null && plannedPage.LocationBoxes.Length > 0)
                contentRight = Math.Max(contentRight, plannedPage.LocationBoxes.Max(b => b.RightX) + 6.0);
            double noteLeft = Math.Max(contentRight + 12.0, (config.BottomLeft.X + config.TopRight.X) / 2.0 - 4.0);
            double noteRight = config.TopRight.X - 6.0;
            if (noteRight - noteLeft < 100.0) return;

            double noteInnerW = Math.Max(40.0, (noteRight - noteLeft) - 10.0);
            var wrappedBullets = new List<string>();
            for (int i = 0; i < bullets.Length; i++)
            {
                string rawLine = bullets[i];
                if (!rawLine.StartsWith("·", StringComparison.Ordinal) && !rawLine.StartsWith("-", StringComparison.Ordinal))
                    rawLine = "· " + rawLine;
                string wrapped = WrapFieldLoopText(rawLine, noteInnerW, 1.55, 3);
                foreach (string sub in wrapped.Split('\n'))
                {
                    if (!String.IsNullOrWhiteSpace(sub))
                        wrappedBullets.Add(sub.Trim());
                }
            }
            if (wrappedBullets.Count == 0) return;

            double lineStep = 8.5;
            double boxHeight = Math.Max(46.0, 15.0 + wrappedBullets.Count * lineStep);
            double centerY = (config.BottomLeft.Y + config.TopRight.Y) / 2.0 + 12.0;
            double noteBottom = Math.Max(config.BottomLeft.Y + 8.0, centerY - boxHeight / 2.0);
            double noteTop = noteBottom + boxHeight;
            if (noteTop > config.TopRight.Y - 8.0)
            {
                noteTop = config.TopRight.Y - 8.0;
                noteBottom = Math.Max(config.BottomLeft.Y + 8.0, noteTop - boxHeight);
            }
            if (noteTop - noteBottom < 30.0) return;

            var border = new G.Rectangle();
            border.Create(page);
            border.SetArea(new PointD(noteLeft, noteBottom), new PointD(noteRight, noteTop));
            border.Pen = new G.Pen(0, 0, 1.0, 0.25, border.Pen.LineEndType);

            double titleW = EstimateFieldLoopTextWidthMm(title, 1.9 * 1.5, 1.9 * 0.875);
            double titleH = (titleW > noteInnerW && titleW > 0.001) ? Math.Max(1.3, 1.9 * (noteInnerW / titleW)) : 1.9;
            var titleLabel = AddZoneLabel(page, title, new PointD(noteLeft + 5.0, noteTop - 4.0), titleH);
            titleLabel.Justification = G.TextBase.JustificationType.TopLeft;
            SetFieldLoopTextColor(titleLabel, 5);

            for (int i = 0; i < wrappedBullets.Count; i++)
            {
                double y = noteTop - 13.0 - i * lineStep;
                if (y < noteBottom + 4.0) break;
                string line = wrappedBullets[i];
                double rowW = EstimateFieldLoopTextWidthMm(line, 1.55 * 1.5, 1.55 * 0.875);
                double rowH = (rowW > noteInnerW && rowW > 0.001) ? Math.Max(1.15, 1.55 * (noteInnerW / rowW)) : 1.55;
                var rowLabel = AddZoneLabel(page, line, new PointD(noteLeft + 5.0, y), rowH);
                rowLabel.Justification = G.TextBase.JustificationType.TopLeft;
                SetFieldLoopTextColor(rowLabel, 5);
            }
        }

        private static void StyleFieldLocationBoxCyanDashed(LocationBox box)
        {
            var border = box.GetGraphics() as G.GraphicalPlacement;
            if (border != null)
            {
                var current = border.Pen;
                double width = current.Width > 0 ? current.Width : 0.18;
                border.Pen = new G.Pen(FieldLocationBoxCyanColorId, FieldLocationBoxDashedStyleId,
                    1.0, width, current.LineEndType);
            }
        }

        private static FieldCableConfig BuildResolvedFieldCableConfig(FieldLoopEntry entry, string resolvedCableTag,
            int defaultWireCount, string defaultCableType, string[] defaultCores, EplanApiToolkit.CableCoreMap coreMap)
        {
            if (entry.Cable != null)
            {
                return new FieldCableConfig
                {
                    Tag = resolvedCableTag,
                    Type = entry.Cable.Type,
                    PartNumber = entry.Cable.PartNumber,
                    LengthMeters = entry.Cable.LengthMeters,
                    WireCount = entry.Cable.WireCount,
                    CoreIds = entry.Cable.CoreIds,
                    CoreMap = coreMap
                };
            }
            return new FieldCableConfig
            {
                Tag = resolvedCableTag,
                Type = ResolveCableType(entry, defaultCableType),
                PartNumber = entry.CablePartNumber,
                LengthMeters = entry.CableLengthMeters,
                WireCount = ResolveCableWireCount(entry, defaultWireCount),
                CoreIds = ResolvePins(entry.CableCoreIds, defaultCores),
                CoreMap = coreMap
            };
        }

        private static ValveRelayConfig QualifyRelayConfig(ValveRelayConfig relay, string plant, string cabinetLoc)
        {
            if (relay == null) return null;
            return new ValveRelayConfig
            {
                Tag = QualifyDesignation(relay.Tag, plant, cabinetLoc),
                PartNumber = relay.PartNumber,
                CoilCommonNet = relay.CoilCommonNet,
                ValveFeedNet = relay.ValveFeedNet,
                CoilPins = relay.CoilPins,
                ContactPins = relay.ContactPins,
                NormallyClosed = relay.NormallyClosed
            };
        }

        private static void MergeBlockResult(CircuitBlockResult target, CircuitBlockResult source, string portPrefix)
        {
            target.Functions.AddRange(source.Functions);
            target.Terminals.AddRange(source.Terminals);
            target.Cables.AddRange(source.Cables);
            target.Interruptions.AddRange(source.Interruptions);
            foreach (var pair in source.Ports)
                target.Ports[portPrefix + pair.Key] = pair.Value;
        }

        private static string[] ResolvePins(string[] supplied, string[] fallback)
        {
            return supplied != null && supplied.Length > 0 ? supplied : fallback;
        }

        private static string ResolveArticleVariant(string variant)
        {
            return String.IsNullOrWhiteSpace(variant) ? "1" : variant.Trim();
        }

        private static string ResolveCableType(FieldLoopEntry entry, string fallback)
        {
            if (entry.Cable != null && !String.IsNullOrWhiteSpace(entry.Cable.Type))
                return entry.Cable.Type;
            if (!String.IsNullOrWhiteSpace(entry.CableType))
                return entry.CableType;
            return fallback;
        }

        private static int ResolveCableWireCount(FieldLoopEntry entry, int fallback)
        {
            if (entry.Cable != null && entry.Cable.WireCount > 0)
                return entry.Cable.WireCount;
            if (entry.CableWireCount > 0)
                return entry.CableWireCount;
            return fallback;
        }
    }
}
