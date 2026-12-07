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

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        public enum FieldMechanismKind
        {
            DoubleCoilCylinder,
            SingleCoilValve,
            SensorCluster,
            HeaterZone
        }

        public sealed class DoubleCoilCylinderConfig
        {
            public string StationName;
            public string ValveTag;
            public string ValvePartNumber;
            public string ValveDescription;
            public string ExtendCoilLabel = "动点/伸出";
            public string RetractCoilLabel = "原点/缩回";
            public string ExtendDoNet;
            public string RetractDoNet;
            public string CommonNet;
            public FieldOutputSide OutputSide = FieldOutputSide.HighSide;
            public string[] ExtendCoilPins = new[] { "A1", "A2" };
            public string[] RetractCoilPins = new[] { "B1", "B2" };
            public string[] ExtendTerminals;
            public string[] RetractTerminals;
            public string CableTag;
            public string CableType;
            public string CableLength;
            public string CablePartNumber;
            public string[] ValveCores;
            // Optional limit feedback sensors
            public string ExtendSensorTag;
            public string ExtendSensorPart;
            public string ExtendSensorDiNet;
            public string[] ExtendSensorPins = new[] { "1", "4", "3" };
            public string[] ExtendSensorTerminals;
            public string RetractSensorTag;
            public string RetractSensorPart;
            public string RetractSensorDiNet;
            public string[] RetractSensorPins = new[] { "1", "4", "3" };
            public string[] RetractSensorTerminals;
            public SensorOutput SensorOutput = SensorOutput.Pnp;
            public string SensorPositiveNet;
            public string SensorZeroNet;
            public string SensorCableTag;
            public string SensorCableType;
            public string SensorCableLength;
            public string SensorCablePart;
            public string[] SensorCableCores;
            public int[] SensorNativePinIndices = new[] { 0, 1, 2 };
            public bool SensorMagnetic = true;
            public int SensorVariant = 6;
            public string StripTag;
            public string PinEvidence;
            // Optional AC solenoid valve / protective earth support (default DC 24V, no PE).
            public string SupplyKind;
            public string NeutralNet;
            public bool IncludePe;
            public string EarthNet = "PE";
            public string PeTerminal;
            public string PePin = "PE";
            public string PeCoreId = "GNYE";
        }

        public sealed class SensorFeedbackEntry
        {
            public string DeviceTag;
            public string Description;
            public string PartNumber;
            public SensorOutput Output = SensorOutput.Pnp;
            public bool Magnetic = true;
            public bool NormallyClosed;
            public int Variant = 6;
            public string[] DevicePins = new[] { "1", "4", "3" };
            public int[] NativePinIndices = new[] { 0, 1, 2 };
            public string[] TerminalNumbers;
            public string PositiveNet;
            public string DiNet;
            public string ZeroNet;
            public string CableTag;
            public string CableType;
            public string CableLength;
            public string CablePartNumber;
            public string[] CableCores;
            public string PinEvidence;
        }

        public sealed class SingleCoilValveMechanismConfig
        {
            public string StationName;
            public ValveDoLoopConfig Valve;
            public SensorFeedbackEntry[] FeedbackSensors;
            public string PinEvidence;
            // Optional AC solenoid valve / protective earth support (default DC 24V, no PE).
            public string SupplyKind;
            public string NeutralNet;
            public bool IncludePe;
            public string EarthNet = "PE";
            public string PeTerminal;
            public string PePin = "PE";
            public string PeCoreId = "GNYE";
        }

        public sealed class SensorClusterItem
        {
            public string DeviceTag;
            public string Description;
            public string PartNumber;
            public SensorOutput Output = SensorOutput.Pnp;
            public bool Magnetic;
            public bool NormallyClosed;
            public int Variant = 6;
            public string[] DevicePins = new[] { "1", "4", "3" };
            public int[] NativePinIndices = new[] { 0, 1, 2 };
            public string[] TerminalNumbers;
            public string DiNet;
            public string PinEvidence;
        }

        public sealed class SensorClusterConfig
        {
            public string ClusterName;
            public string PositiveNet;
            public string ZeroNet;
            public string CableTag;
            public string CableType;
            public string CableLength;
            public string CablePartNumber;
            public string[] CableCores;
            public string StripTag;
            public SensorClusterItem[] Sensors;
        }

        public sealed class HeaterZoneConfig
        {
            public string ZoneName;
            public string BreakerTag;
            public string BreakerPart;
            public int BreakerPoles = 1;
            public string[] BreakerPins;
            public string[] AcFeedNets;
            public string EarthNet = "PE";
            public string SsrTag;
            public string SsrPart;
            public string SsrDescription = "固态继电器 SSR";
            public string[] SsrLoadPins = new[] { "1", "2" };
            public string[] SsrControlPins = new[] { "3+", "4-" };
            public string ControlDoNet;
            public string ControlReturnNet;
            public string HeaterTag;
            public string HeaterPart;
            public string HeaterDescription = "加热器";
            public string[] HeaterPins = new[] { "1", "2", "PE" };
            public string[] Terminals;
            public string CableTag;
            public string CableType;
            public string CableLength;
            public string CablePartNumber;
            public string[] CableCores;
            // Optional temperature sensor (TC or PT100)
            public string TempSensorTag;
            public string TempSensorPart;
            public string TempSensorDescription;
            public string TempSensorKind;
            public string[] TempSensorPins;
            public string[] TempTerminals;
            public string[] TempSignalNets;
            public string TempCableTag;
            public string TempCableType;
            public string TempCableLength;
            public string TempCablePart;
            public string[] TempCableCores;
            public string TempShieldTerminal;
            public string StripTag;
            public string PinEvidence;
        }

        public sealed class FieldMechanismEntry
        {
            public FieldMechanismKind Kind;
            public string Label;
            public DoubleCoilCylinderConfig DoubleCoilCylinder;
            public SingleCoilValveMechanismConfig SingleCoilValve;
            public SensorClusterConfig SensorCluster;
            public HeaterZoneConfig HeaterZone;
        }

        public sealed class FieldMechanismBatchConfig
        {
            public string Plant;
            public string Location;
            public string FieldLocation = "f01";
            public string Frame;
            public int StartPageNumber = 200;
            public int PageStep = 1;
            public string PageTitlePrefix = "现场机构与检测回路";
            public string StripTagPrefix;
            public string FeedTerminalPart;
            public string NeutralTerminalPart;
            public string EarthTerminalPart;
            public PointD BottomLeft = new PointD(40, 56);
            public PointD TopRight = new PointD(402, 268);
            public double GridMm = 4;
            public int MaxColumnsPerPage = 4;
            public string[] NoteLines;
            public EplanApiToolkit.CableCoreMap CoreMap = new EplanApiToolkit.CableCoreMap();
            public FieldMechanismEntry[] Entries;
        }

        public sealed class FieldMechanismPagePlan
        {
            public int PageNumber;
            public string Title;
            public int TotalColumns;
            public int[] EntryIndices;
            public int[] ColumnSlots;
            internal double[] SlotXs;
            internal int[] SubStart;
            internal int[] SubCount;
            internal bool[] IsClusterContinuation;
        }

        public sealed class FieldMechanismBatchResult
        {
            public Page[] Pages;
            public CircuitBlockResult[] Blocks;
            public FieldMechanismPagePlan[] PagePlans;
            public TerminalStrip[] TerminalStrips;
            public string[] CrossPageNetNames;
        }

        public static FieldMechanismPagePlan[] PlanFieldMechanismPagination(FieldMechanismBatchConfig config)
        {
            return FieldMechanismCore.PlanPagination(config);
        }

        public static FieldMechanismBatchResult BuildFieldMechanismPages(Project project, FieldMechanismBatchConfig config)
        {
            return FieldMechanismCore.BuildPages(project, config);
        }

        private static class FieldMechanismCore
        {
            private const double Tolerance = 0.001;
            private const double MinSlotPitchMm = 64.0;
            private const double MaxSlotPitchMm = 84.0;
            private const double FrameMarginMm = 32.0;

            private sealed class VerticalBands
            {
                public double Grid;
                public double RefTopY;
                public double CabTopY;
                public double CabMidY;
                public double TermY;
                public double ShieldY;
                public double CableY;
                public double FieldBoxTop;
                public double FieldDevY;
                public double FieldTurnY;
                public double FieldBoxBottom;
            }

            private sealed class PlannedSlice
            {
                public int EntryIndex;
                public int Slots;
                public int SubStart;
                public int SubCount;
                public bool IsContinuation;
                public string DisplayLabel;
            }

            private sealed class SensorSpec
            {
                public string DeviceTag;
                public string Description;
                public string PartNumber;
                public SensorOutput Output;
                public bool Magnetic;
                public bool NormallyClosed;
                public int Variant;
                public string[] DevicePins;
                public int[] NativePinIndices;
                public string[] TerminalNumbers;
                public string PositiveNet;
                public string DiNet;
                public string ZeroNet;
                public string PortPrefix;
            }

            private static bool IsFinite(double value)
            {
                return !Double.IsNaN(value) && !Double.IsInfinity(value);
            }

            private static double SnapDown(double value, double grid)
            {
                return Math.Floor(value / grid + 1e-9) * grid;
            }

            private static double SnapUp(double value, double grid)
            {
                return Math.Ceiling(value / grid - 1e-9) * grid;
            }

            private static double SnapNearest(double value, double grid)
            {
                return Math.Round(value / grid, MidpointRounding.AwayFromZero) * grid;
            }

            private static void RequireValidArea(PointD bottomLeft, PointD topRight)
            {
                if (!IsFinite(bottomLeft.X) || !IsFinite(bottomLeft.Y) ||
                    !IsFinite(topRight.X) || !IsFinite(topRight.Y) ||
                    !(topRight.X > bottomLeft.X && topRight.Y > bottomLeft.Y))
                    throw new ArgumentException("Supply a finite positive drawing area (BottomLeft < TopRight).");
            }

            private static string RequireNonEmpty(string value, string fieldName)
            {
                if (String.IsNullOrWhiteSpace(value))
                    throw new ArgumentException("Supply a non-empty value for " + fieldName + ".", fieldName);
                return value.Trim();
            }

            private static void RequireDistinct(IEnumerable<string> values, string purpose, bool caseSensitive = false)
            {
                if (values == null)
                    throw new ArgumentException("Supply required values for " + purpose + ".");
                var list = values.ToArray();
                if (list.Length == 0 || list.Any(String.IsNullOrWhiteSpace))
                    throw new ArgumentException("Supply non-empty values for " + purpose + ".");
                var trimmed = list.Select(v => v.Trim()).ToArray();
                var comparer = caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
                if (trimmed.Distinct(comparer).Count() != trimmed.Length)
                    throw new ArgumentException("Values must be distinct for " + purpose + ".");
            }

            private static string[] RequireExactList(string[] values, int expectedCount, string purpose, bool caseSensitive = false)
            {
                if (values == null || values.Length != expectedCount)
                    throw new ArgumentException("Expected " + expectedCount.ToString(CultureInfo.InvariantCulture) +
                        " entries for " + purpose + ".");
                RequireDistinct(values, purpose, caseSensitive);
                return values.Select(v => v.Trim()).ToArray();
            }

            private static string[] ResolvePins(string[] supplied, string[] defaults, string purpose)
            {
                string[] active = supplied ?? defaults;
                return RequireExactList(active, defaults.Length, purpose, true);
            }

            private static void RequireLocalTerminals(string[] terminals, int expectedCount, string purpose)
            {
                var cleaned = RequireExactList(terminals, expectedCount, purpose);
                if (cleaned.Any(t => t.IndexOfAny(new[] { ':', '+', '=', '/', '\\' }) >= 0))
                    throw new ArgumentException("Use local terminal designations without ':', '+', '=', '/' or '\\' for " + purpose + ".");
            }

            private static int[] ValidatePinPermutation(int[] supplied, string purpose)
            {
                int[] active = supplied ?? new[] { 0, 1, 2 };
                if (active.Length != 3 || !active.OrderBy(i => i).SequenceEqual(new[] { 0, 1, 2 }))
                    throw new ArgumentException("NativePinIndices must map all three sensor roles to {0, 1, 2} for " + purpose + ".");
                return active;
            }

            private static bool IsProtective(string value)
            {
                if (String.IsNullOrWhiteSpace(value)) return false;
                return Regex.IsMatch(value,
                    @"(?:^|[^A-Z])(?:PEN|PE|GN[ /-]?YE|YE[ /-]?GN)(?:$|[^A-Z])|黄绿|绿黄|⏚|保护接地",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }

            private static bool IsNeutralNet(string value)
            {
                if (String.IsNullOrWhiteSpace(value)) return false;
                return Regex.IsMatch(value.Trim(), @"^(?:[A-Z][0-9]{2})?N[0-9]*$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }

            private static bool IsPhaseOrNeutralLabel(string value)
            {
                if (String.IsNullOrWhiteSpace(value)) return false;
                return Regex.IsMatch(value.Trim(), @"^(?:L[1-3]|[UVW][12]?|T[1-3]|N|PEN)$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }

            private static bool IsAcSupplyKind(string supplyKind)
            {
                if (String.IsNullOrWhiteSpace(supplyKind)) return false;
                return Regex.IsMatch(supplyKind.Trim(), @"AC|220|230|110|120|380|400",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }

            private static string ResolveValveReturnNet(string commonNet, string neutralNet)
            {
                if (!String.IsNullOrWhiteSpace(neutralNet)) return neutralNet.Trim();
                return String.IsNullOrWhiteSpace(commonNet) ? null : commonNet.Trim();
            }

            private static string ResolveOptionalPeTerminal(string explicitPeTerm, string[] terminals,
                int liveCount, int entryIndex)
            {
                if (!String.IsNullOrWhiteSpace(explicitPeTerm))
                    return explicitPeTerm.Trim();
                if (terminals != null && terminals.Length == liveCount + 1 && !String.IsNullOrWhiteSpace(terminals[liveCount]))
                    return terminals[liveCount].Trim();
                return "PE" + (entryIndex + 1).ToString(CultureInfo.InvariantCulture);
            }

            private static string[] ResolveHeaterSsrLoadPins(HeaterZoneConfig c, int acCount,
                string[] ssrControlPins, string prefix)
            {
                var ctrlSet = new HashSet<string>(ssrControlPins, StringComparer.OrdinalIgnoreCase);
                if (acCount == 3)
                {
                    if (c.SsrLoadPins != null && c.SsrLoadPins.Length == 6)
                        return RequireExactList(c.SsrLoadPins, 6, prefix + ".SsrLoadPins", true);
                    if (c.SsrLoadPins == null || c.SsrLoadPins.Length == 2)
                    {
                        string[] basePair = c.SsrLoadPins == null
                            ? new[] { "1", "2" }
                            : RequireExactList(c.SsrLoadPins, 2, prefix + ".SsrLoadPins", true);
                        string[] standardRest = new[] { "3", "4", "5", "6" };
                        bool canUseStandard = !standardRest.Any(p =>
                            ctrlSet.Contains(p) ||
                            String.Equals(p, basePair[0], StringComparison.OrdinalIgnoreCase) ||
                            String.Equals(p, basePair[1], StringComparison.OrdinalIgnoreCase));
                        if (canUseStandard)
                            return new[] { basePair[0], basePair[1], "3", "4", "5", "6" };
                        return new[] { basePair[0], basePair[1], "3/L2", "4/T2", "5/L3", "6/T3" };
                    }
                    throw new ArgumentException("Expected 6 (or legacy 2) entries for 3-phase " + prefix + ".SsrLoadPins.");
                }

                if (c.SsrLoadPins != null && c.SsrLoadPins.Length == 4 && !IsNeutralNet(c.AcFeedNets[1]))
                    return RequireExactList(c.SsrLoadPins, 4, prefix + ".SsrLoadPins", true);
                return ResolvePins(c.SsrLoadPins, new[] { "1", "2" }, prefix + ".SsrLoadPins");
            }

            private static string VisibleTag(string fullTag)
            {
                if (String.IsNullOrWhiteSpace(fullTag)) return "";
                string trimmed = fullTag.Trim();
                int plus = trimmed.IndexOf('+');
                if (plus >= 0) return trimmed.Substring(plus);
                return trimmed;
            }

            private static string ResolvePageStripTag(FieldMechanismBatchConfig config, int pageNumber, int pageIndex)
            {
                if (!String.IsNullOrWhiteSpace(config.StripTagPrefix))
                {
                    string prefix = config.StripTagPrefix.Trim();
                    if (prefix.EndsWith("-", StringComparison.Ordinal))
                        return prefix + pageNumber.ToString(CultureInfo.InvariantCulture) + "XT1";
                    if (Regex.IsMatch(prefix, @"\d+XT$", RegexOptions.IgnoreCase))
                        return prefix + (pageIndex + 1).ToString(CultureInfo.InvariantCulture);
                    if (prefix.EndsWith("XT", StringComparison.OrdinalIgnoreCase))
                        return prefix + pageNumber.ToString(CultureInfo.InvariantCulture);
                    return prefix + pageNumber.ToString(CultureInfo.InvariantCulture) + "XT1";
                }
                string cleanPlant = String.IsNullOrWhiteSpace(config.Plant) ? "" : config.Plant.Trim().TrimStart('=');
                string cleanLoc = String.IsNullOrWhiteSpace(config.Location) ? "" : config.Location.Trim().TrimStart('+');
                string head = "";
                if (cleanPlant.Length > 0) head += "=" + cleanPlant;
                if (cleanLoc.Length > 0) head += "+" + cleanLoc;
                return head + "-" + pageNumber.ToString(CultureInfo.InvariantCulture) + "XT1";
            }

            private static void RegisterUniqueTag(HashSet<string> registry, string tag, string role)
            {
                string cleaned = RequireNonEmpty(tag, role);
                if (!registry.Add(cleaned))
                    throw new ArgumentException("Duplicate device or cable tag detected across batch: '" + cleaned + "' (" + role + ").");
            }

            private static VerticalBands ComputeVerticalBands(PointD bottomLeft, PointD topRight, double grid)
            {
                double top = SnapDown(topRight.Y, grid);
                double bottom = SnapUp(bottomLeft.Y, grid);
                double height = top - bottom;
                if (height < 46.0 * grid - Tolerance)
                    throw new ArgumentException("Drawing area height is too small for cabinet, terminal, cable and field zones. Supply at least " +
                        (46.0 * grid).ToString(CultureInfo.InvariantCulture) + " mm height.");

                double extra = height - 46.0 * grid;
                double extraCab = SnapDown(extra * 0.4, grid);
                double extraField = extra - extraCab;
                double extraCabUpper = SnapDown(extraCab * 0.4, grid);
                double extraCabLower = extraCab - extraCabUpper;
                double extraFieldUpper = SnapDown(extraField * 0.5, grid);
                double extraFieldLower = SnapDown((extraField - extraFieldUpper) * 0.5, grid);

                double refTopY = top - 3.0 * grid;
                double cabTopY = refTopY - 8.0 * grid;
                double cabMidY = cabTopY - 6.0 * grid - extraCabUpper;
                double termY = cabMidY - 5.0 * grid - extraCabLower;
                double shieldY = termY - 3.0 * grid;
                double cableY = termY - 6.0 * grid;
                double fieldBoxTop = cableY - 4.0 * grid;
                double fieldDevY = fieldBoxTop - 5.0 * grid - extraFieldUpper;
                double fieldTurnY = fieldDevY - 4.0 * grid - extraFieldLower;
                double fieldBoxBottom = bottom + 2.0 * grid;

                return new VerticalBands
                {
                    Grid = grid,
                    RefTopY = refTopY,
                    CabTopY = cabTopY,
                    CabMidY = cabMidY,
                    TermY = termY,
                    ShieldY = shieldY,
                    CableY = cableY,
                    FieldBoxTop = fieldBoxTop,
                    FieldDevY = fieldDevY,
                    FieldTurnY = fieldTurnY,
                    FieldBoxBottom = fieldBoxBottom
                };
            }

            private static int ComputeEffectivePageCapacity(FieldMechanismBatchConfig config)
            {
                int requested = config.MaxColumnsPerPage;
                for (int cap = requested; cap >= 1; cap--)
                {
                    try
                    {
                        AutoColumns(config.BottomLeft.X, config.TopRight.X, cap, config.GridMm,
                            MinSlotPitchMm, MaxSlotPitchMm, FrameMarginMm);
                        return cap;
                    }
                    catch (ArgumentException)
                    {
                    }
                }
                throw new ArgumentException("Drawing area width cannot fit even one field mechanism column inside the frame.");
            }

            private static void CheckRelayNetworks(bool lowSide, string output, string coilCommon,
                string valveFeed, string valveReturn)
            {
                RequireDistinct(new[] { output, valveFeed, valveReturn }, "relay valve networks");
                RequireDistinct(new[] { coilCommon, output, lowSide ? valveReturn : valveFeed }, "relay coil networks");
            }

            private static int ValidateDoubleCoilCylinder(DoubleCoilCylinderConfig c, int entryIndex,
                HashSet<string> usedTags)
            {
                if (c == null)
                    throw new ArgumentException("DoubleCoilCylinder config is required for entry " + entryIndex + ".");
                string prefix = "Entry[" + entryIndex + "].DoubleCoilCylinder";
                if (!Enum.IsDefined(typeof(FieldOutputSide), c.OutputSide))
                    throw new ArgumentOutOfRangeException("OutputSide", prefix + ": invalid OutputSide.");

                RegisterUniqueTag(usedTags, c.ValveTag, prefix + ".ValveTag");
                RegisterUniqueTag(usedTags, c.CableTag, prefix + ".CableTag");
                RequireNonEmpty(c.CableType, prefix + ".CableType");
                string effectiveCommon = ResolveValveReturnNet(c.CommonNet, c.NeutralNet);
                RequireDistinct(new[] { c.ExtendDoNet, c.RetractDoNet, effectiveCommon }, prefix + " valve nets");
                ResolvePins(c.ExtendCoilPins, new[] { "A1", "A2" }, prefix + ".ExtendCoilPins");
                ResolvePins(c.RetractCoilPins, new[] { "B1", "B2" }, prefix + ".RetractCoilPins");
                RequireLocalTerminals(c.ExtendTerminals, 2, prefix + ".ExtendTerminals");
                RequireLocalTerminals(c.RetractTerminals, 2, prefix + ".RetractTerminals");
                if (c.IncludePe)
                {
                    string earthNet = RequireNonEmpty(String.IsNullOrWhiteSpace(c.EarthNet) ? "PE" : c.EarthNet, prefix + ".EarthNet");
                    if (!IsProtective(earthNet))
                        throw new ArgumentException(prefix + ".EarthNet must designate a protective earth conductor (PE).");
                    if (IsProtective(c.ExtendDoNet) || IsProtective(c.RetractDoNet) || IsProtective(effectiveCommon))
                        throw new ArgumentException(prefix + ": protective earth must bypass solenoid coils, not appear in control/return nets.");
                    if (c.ValveCores == null || (c.ValveCores.Length != 4 && c.ValveCores.Length != 5))
                        throw new ArgumentException("Expected 4 or 5 entries for " + prefix + ".ValveCores when IncludePe is enabled.");
                    RequireDistinct(c.ValveCores, prefix + ".ValveCores");
                }
                else
                {
                    RequireExactList(c.ValveCores, 4, prefix + ".ValveCores");
                }

                var allTerminals = new List<string>();
                allTerminals.AddRange(c.ExtendTerminals);
                allTerminals.AddRange(c.RetractTerminals);
                if (c.IncludePe)
                {
                    string peTerm = ResolveOptionalPeTerminal(c.PeTerminal, null, 4, entryIndex);
                    RequireLocalTerminals(new[] { peTerm }, 1, prefix + ".PeTerminal");
                    allTerminals.Add(peTerm);
                }

                bool hasExt = !String.IsNullOrWhiteSpace(c.ExtendSensorTag);
                bool hasRet = !String.IsNullOrWhiteSpace(c.RetractSensorTag);
                int sensorCount = (hasExt ? 1 : 0) + (hasRet ? 1 : 0);
                if (sensorCount > 0)
                {
                    if (!Enum.IsDefined(typeof(SensorOutput), c.SensorOutput))
                        throw new ArgumentOutOfRangeException("SensorOutput", prefix + ": invalid SensorOutput.");
                    RequireDistinct(new[] { c.SensorPositiveNet, c.SensorZeroNet }, prefix + " sensor power nets");
                    ValidatePinPermutation(c.SensorNativePinIndices, prefix + ".SensorNativePinIndices");

                    var diNets = new List<string>();
                    if (hasExt)
                    {
                        RegisterUniqueTag(usedTags, c.ExtendSensorTag, prefix + ".ExtendSensorTag");
                        RequireDistinct(new[] { c.SensorPositiveNet, c.ExtendSensorDiNet, c.SensorZeroNet }, prefix + " extend sensor nets");
                        diNets.Add(c.ExtendSensorDiNet.Trim());
                        ResolvePins(c.ExtendSensorPins, new[] { "1", "4", "3" }, prefix + ".ExtendSensorPins");
                        RequireLocalTerminals(c.ExtendSensorTerminals, 3, prefix + ".ExtendSensorTerminals");
                        allTerminals.AddRange(c.ExtendSensorTerminals);
                    }
                    if (hasRet)
                    {
                        RegisterUniqueTag(usedTags, c.RetractSensorTag, prefix + ".RetractSensorTag");
                        RequireDistinct(new[] { c.SensorPositiveNet, c.RetractSensorDiNet, c.SensorZeroNet }, prefix + " retract sensor nets");
                        diNets.Add(c.RetractSensorDiNet.Trim());
                        ResolvePins(c.RetractSensorPins, new[] { "1", "4", "3" }, prefix + ".RetractSensorPins");
                        RequireLocalTerminals(c.RetractSensorTerminals, 3, prefix + ".RetractSensorTerminals");
                        allTerminals.AddRange(c.RetractSensorTerminals);
                    }
                    if (diNets.Count > 1)
                        RequireDistinct(diNets, prefix + " sensor DI nets");

                    if (!String.IsNullOrWhiteSpace(c.SensorCableTag))
                    {
                        RegisterUniqueTag(usedTags, c.SensorCableTag, prefix + ".SensorCableTag");
                        RequireNonEmpty(c.SensorCableType, prefix + ".SensorCableType");
                        if (c.SensorCableCores != null)
                            RequireExactList(c.SensorCableCores, sensorCount * 3, prefix + ".SensorCableCores");
                    }
                }

                RequireDistinct(allTerminals, prefix + " terminal numbers");
                return 2 + sensorCount;
            }

            private static int ValidateSingleCoilValve(SingleCoilValveMechanismConfig c, int entryIndex,
                HashSet<string> usedTags)
            {
                if (c == null)
                    throw new ArgumentException("SingleCoilValve config is required for entry " + entryIndex + ".");
                string prefix = "Entry[" + entryIndex + "].SingleCoilValve";
                if (c.Valve == null)
                    throw new ArgumentException(prefix + ".Valve is required.");

                var v = c.Valve;
                if (!Enum.IsDefined(typeof(FieldOutputSide), v.OutputSide))
                    throw new ArgumentOutOfRangeException("OutputSide", prefix + ": invalid OutputSide.");
                RegisterUniqueTag(usedTags, v.DeviceTag, prefix + ".Valve.DeviceTag");
                string effectiveCommon = ResolveValveReturnNet(v.CommonNet, c.NeutralNet);
                RequireDistinct(new[] { v.DoNet, effectiveCommon }, prefix + ".Valve nets");
                ResolvePins(v.DevicePins, new[] { "1", "2" }, prefix + ".Valve.DevicePins");

                string[] liveTerminals;
                string peTerm = null;
                if (c.IncludePe)
                {
                    string earthNet = RequireNonEmpty(String.IsNullOrWhiteSpace(c.EarthNet) ? "PE" : c.EarthNet, prefix + ".EarthNet");
                    if (!IsProtective(earthNet))
                        throw new ArgumentException(prefix + ".EarthNet must designate a protective earth conductor (PE).");
                    if (IsProtective(v.DoNet) || IsProtective(effectiveCommon))
                        throw new ArgumentException(prefix + ": protective earth must bypass valve coil and relay.");
                    if (v.TerminalNumbers != null && v.TerminalNumbers.Length == 3)
                    {
                        RequireLocalTerminals(v.TerminalNumbers, 3, prefix + ".Valve.TerminalNumbers");
                        liveTerminals = new[] { v.TerminalNumbers[0].Trim(), v.TerminalNumbers[1].Trim() };
                        peTerm = v.TerminalNumbers[2].Trim();
                    }
                    else
                    {
                        RequireLocalTerminals(v.TerminalNumbers, 2, prefix + ".Valve.TerminalNumbers");
                        liveTerminals = new[] { v.TerminalNumbers[0].Trim(), v.TerminalNumbers[1].Trim() };
                        peTerm = ResolveOptionalPeTerminal(c.PeTerminal, null, 2, entryIndex);
                        RequireLocalTerminals(new[] { peTerm }, 1, prefix + ".PeTerminal");
                    }
                }
                else
                {
                    RequireLocalTerminals(v.TerminalNumbers, 2, prefix + ".Valve.TerminalNumbers");
                    liveTerminals = new[] { v.TerminalNumbers[0].Trim(), v.TerminalNumbers[1].Trim() };
                }

                if (v.Cable != null)
                {
                    RegisterUniqueTag(usedTags, v.Cable.Tag, prefix + ".Valve.Cable.Tag");
                    RequireNonEmpty(v.Cable.Type, prefix + ".Valve.Cable.Type");
                    if (c.IncludePe)
                    {
                        if (v.Cable.CoreIds == null || (v.Cable.CoreIds.Length != 2 && v.Cable.CoreIds.Length != 3))
                            throw new ArgumentException("Expected 2 or 3 entries for " + prefix + ".Valve.Cable.CoreIds when IncludePe is enabled.");
                        RequireDistinct(v.Cable.CoreIds, prefix + ".Valve.Cable.CoreIds");
                        if (v.Cable.WireCount < 2)
                            throw new ArgumentException(prefix + ".Valve.Cable.WireCount must be at least 2.");
                    }
                    else
                    {
                        RequireExactList(v.Cable.CoreIds, 2, prefix + ".Valve.Cable.CoreIds");
                        if (v.Cable.WireCount < 2)
                            throw new ArgumentException(prefix + ".Valve.Cable.WireCount must be at least 2.");
                    }
                    if (v.Cable.LengthMeters.HasValue && (!IsFinite(v.Cable.LengthMeters.Value) || v.Cable.LengthMeters.Value <= 0))
                        throw new ArgumentException(prefix + ".Valve.Cable.LengthMeters must be positive and finite.");
                }

                int slots = 1;
                if (v.Relay != null)
                {
                    slots = 2;
                    RegisterUniqueTag(usedTags, v.Relay.Tag, prefix + ".Valve.Relay.Tag");
                    var coilPins = ResolvePins(v.Relay.CoilPins, new[] { "A1", "A2" }, prefix + ".Valve.Relay.CoilPins");
                    var contactPins = ResolvePins(v.Relay.ContactPins, v.Relay.NormallyClosed ? new[] { "21", "22" } : new[] { "13", "14" },
                        prefix + ".Valve.Relay.ContactPins");
                    RequireDistinct(coilPins.Concat(contactPins), prefix + ".Valve.Relay pins");
                    if (c.IncludePe && (IsProtective(v.Relay.ValveFeedNet) || IsProtective(v.Relay.CoilCommonNet)))
                        throw new ArgumentException(prefix + ": protective earth must never be routed through relay contacts or coil.");
                    CheckRelayNetworks(v.OutputSide == FieldOutputSide.LowSide, v.DoNet,
                        v.Relay.CoilCommonNet, v.Relay.ValveFeedNet, effectiveCommon);
                }

                var allTerminals = new List<string>(liveTerminals);
                if (!String.IsNullOrWhiteSpace(peTerm))
                    allTerminals.Add(peTerm);
                var sensors = c.FeedbackSensors ?? new SensorFeedbackEntry[0];
                if (sensors.Length > 2)
                    throw new ArgumentException(prefix + ".FeedbackSensors supports at most 2 position feedback sensors.");
                var diNets = new List<string>();
                var localSensorCables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < sensors.Length; i++)
                {
                    var s = sensors[i];
                    if (s == null)
                        throw new ArgumentException(prefix + ".FeedbackSensors[" + i + "] cannot be null.");
                    string sp = prefix + ".FeedbackSensors[" + i + "]";
                    if (!Enum.IsDefined(typeof(SensorOutput), s.Output))
                        throw new ArgumentOutOfRangeException("Output", sp + ": invalid SensorOutput.");
                    RegisterUniqueTag(usedTags, s.DeviceTag, sp + ".DeviceTag");
                    RequireDistinct(new[] { s.PositiveNet, s.DiNet, s.ZeroNet }, sp + " nets");
                    diNets.Add(s.DiNet.Trim());
                    ResolvePins(s.DevicePins, new[] { "1", "4", "3" }, sp + ".DevicePins");
                    ValidatePinPermutation(s.NativePinIndices, sp + ".NativePinIndices");
                    RequireLocalTerminals(s.TerminalNumbers, 3, sp + ".TerminalNumbers");
                    allTerminals.AddRange(s.TerminalNumbers);
                    if (!String.IsNullOrWhiteSpace(s.CableTag))
                    {
                        string ct = s.CableTag.Trim();
                        if (localSensorCables.Add(ct))
                            RegisterUniqueTag(usedTags, ct, sp + ".CableTag");
                        RequireNonEmpty(s.CableType, sp + ".CableType");
                        if (s.CableCores != null)
                            RequireExactList(s.CableCores, 3, sp + ".CableCores");
                    }
                }
                if (diNets.Count > 1)
                    RequireDistinct(diNets, prefix + " feedback sensor DI nets");
                RequireDistinct(allTerminals, prefix + " terminal numbers");
                return slots + sensors.Length;
            }

            private static int ValidateSensorCluster(SensorClusterConfig c, int entryIndex,
                HashSet<string> usedTags)
            {
                if (c == null)
                    throw new ArgumentException("SensorCluster config is required for entry " + entryIndex + ".");
                string prefix = "Entry[" + entryIndex + "].SensorCluster";
                if (c.Sensors == null || c.Sensors.Length == 0)
                    throw new ArgumentException(prefix + ".Sensors must contain at least one sensor.");
                RequireDistinct(new[] { c.PositiveNet, c.ZeroNet }, prefix + " power nets");

                if (!String.IsNullOrWhiteSpace(c.CableTag))
                {
                    RegisterUniqueTag(usedTags, c.CableTag, prefix + ".CableTag");
                    RequireNonEmpty(c.CableType, prefix + ".CableType");
                    if (c.CableCores != null)
                        RequireExactList(c.CableCores, c.Sensors.Length * 3, prefix + ".CableCores");
                }

                var allTerminals = new List<string>();
                var allDiNets = new List<string>();
                for (int i = 0; i < c.Sensors.Length; i++)
                {
                    var item = c.Sensors[i];
                    if (item == null)
                        throw new ArgumentException(prefix + ".Sensors[" + i + "] cannot be null.");
                    string sp = prefix + ".Sensors[" + i + "]";
                    if (!Enum.IsDefined(typeof(SensorOutput), item.Output))
                        throw new ArgumentOutOfRangeException("Output", sp + ": invalid SensorOutput.");
                    RegisterUniqueTag(usedTags, item.DeviceTag, sp + ".DeviceTag");
                    RequireDistinct(new[] { c.PositiveNet, item.DiNet, c.ZeroNet }, sp + " nets");
                    allDiNets.Add(item.DiNet.Trim());
                    ResolvePins(item.DevicePins, new[] { "1", "4", "3" }, sp + ".DevicePins");
                    ValidatePinPermutation(item.NativePinIndices, sp + ".NativePinIndices");
                    RequireLocalTerminals(item.TerminalNumbers, 3, sp + ".TerminalNumbers");
                    allTerminals.AddRange(item.TerminalNumbers);
                }
                RequireDistinct(allDiNets, prefix + " DI nets");
                RequireDistinct(allTerminals, prefix + " terminal numbers");
                return c.Sensors.Length;
            }

            private static int ValidateHeaterZone(HeaterZoneConfig c, int entryIndex,
                HashSet<string> usedTags)
            {
                if (c == null)
                    throw new ArgumentException("HeaterZone config is required for entry " + entryIndex + ".");
                string prefix = "Entry[" + entryIndex + "].HeaterZone";
                if (c.BreakerPoles < 1 || c.BreakerPoles > 3)
                    throw new ArgumentException(prefix + ".BreakerPoles must be 1, 2, or 3.");
                if (c.AcFeedNets == null || (c.AcFeedNets.Length != 2 && c.AcFeedNets.Length != 3))
                    throw new ArgumentException(prefix + ".AcFeedNets must contain 2 (single/two-phase) or 3 (three-phase) AC nets.");
                RequireDistinct(c.AcFeedNets, prefix + ".AcFeedNets");
                if (c.AcFeedNets.Length == 2 && c.BreakerPoles > 2)
                    throw new ArgumentException(prefix + ": 3-pole breaker requires 3 AC feed nets.");
                if (c.AcFeedNets.Length == 3 && c.BreakerPoles != 3)
                    throw new ArgumentException(prefix + ": 3-phase heater requires a 3-pole breaker.");

                string earthNet = RequireNonEmpty(c.EarthNet, prefix + ".EarthNet");
                if (!IsProtective(earthNet))
                    throw new ArgumentException(prefix + ".EarthNet must designate a protective earth conductor (PE).");
                if (c.AcFeedNets.Any(IsProtective))
                    throw new ArgumentException(prefix + ": protective earth must bypass the breaker and SSR, not appear in AcFeedNets.");

                RegisterUniqueTag(usedTags, c.BreakerTag, prefix + ".BreakerTag");
                RegisterUniqueTag(usedTags, c.SsrTag, prefix + ".SsrTag");
                RegisterUniqueTag(usedTags, c.HeaterTag, prefix + ".HeaterTag");
                RegisterUniqueTag(usedTags, c.CableTag, prefix + ".CableTag");
                RequireNonEmpty(c.CableType, prefix + ".CableType");

                if (c.BreakerPins != null)
                {
                    var bp = RequireExactList(c.BreakerPins, 2 * c.BreakerPoles, prefix + ".BreakerPins");
                    if (bp.Any(IsProtective))
                        throw new ArgumentException(prefix + ".BreakerPins must never carry protective earth.");
                }

                var ssrControlPins = ResolvePins(c.SsrControlPins, new[] { "3+", "4-" }, prefix + ".SsrControlPins");
                var ssrLoadPins = ResolveHeaterSsrLoadPins(c, c.AcFeedNets.Length, ssrControlPins, prefix);
                RequireDistinct(ssrLoadPins.Concat(ssrControlPins), prefix + " SSR load and control pins");
                if (ssrLoadPins.Concat(ssrControlPins).Any(IsProtective))
                    throw new ArgumentException(prefix + ": SSR pins must never carry protective earth.");

                RequireDistinct(new[] { c.ControlDoNet, c.ControlReturnNet }, prefix + " SSR control nets");
                if (IsProtective(c.ControlDoNet) || IsProtective(c.ControlReturnNet))
                    throw new ArgumentException(prefix + ": SSR control nets must never carry protective earth.");
                RequireDistinct(c.AcFeedNets.Concat(new[] { earthNet, c.ControlDoNet, c.ControlReturnNet }),
                    prefix + " AC, earth and SSR control nets");

                int expectedConductors = c.AcFeedNets.Length + 1;
                string[] defaultHeaterPins = c.AcFeedNets.Length == 3
                    ? new[] { "U", "V", "W", "PE" }
                    : new[] { "1", "2", "PE" };
                var heaterPins = ResolvePins(c.HeaterPins, defaultHeaterPins, prefix + ".HeaterPins");
                if (heaterPins.Take(c.AcFeedNets.Length).Any(IsProtective) || !IsProtective(heaterPins[c.AcFeedNets.Length]))
                    throw new ArgumentException(prefix + ".HeaterPins must place the PE pin last and keep live pins free of PE.");

                RequireLocalTerminals(c.Terminals, expectedConductors, prefix + ".Terminals");
                if (c.Terminals.Take(c.AcFeedNets.Length).Any(IsProtective) || IsPhaseOrNeutralLabel(c.Terminals[c.AcFeedNets.Length]))
                    throw new ArgumentException(prefix + ".Terminals must dedicate the last terminal to protective earth (PE).");

                var cores = RequireExactList(c.CableCores, expectedConductors, prefix + ".CableCores");
                if (cores.Take(c.AcFeedNets.Length).Any(IsProtective) || IsPhaseOrNeutralLabel(cores[c.AcFeedNets.Length]))
                    throw new ArgumentException(prefix + ".CableCores must dedicate the last core to protective earth (PE).");

                var allTerminals = new List<string>(c.Terminals);
                int slots = 2;

                if (!String.IsNullOrWhiteSpace(c.TempSensorTag))
                {
                    slots = 3;
                    RegisterUniqueTag(usedTags, c.TempSensorTag, prefix + ".TempSensorTag");
                    string kind = RequireNonEmpty(c.TempSensorKind, prefix + ".TempSensorKind").ToUpperInvariant();
                    if (kind != "TC" && kind != "PT100")
                        throw new ArgumentException(prefix + ".TempSensorKind must be 'TC' or 'PT100'.");
                    int sigCount = kind == "PT100" ? 3 : 2;
                    string[] defaultTempPins = kind == "PT100" ? new[] { "A", "B", "b" } : new[] { "+", "-" };
                    var tempPins = ResolvePins(c.TempSensorPins, defaultTempPins, prefix + ".TempSensorPins");
                    if (tempPins.Any(IsProtective))
                        throw new ArgumentException(prefix + ".TempSensorPins must not contain PE.");

                    RequireLocalTerminals(c.TempTerminals, sigCount, prefix + ".TempTerminals");
                    allTerminals.AddRange(c.TempTerminals);

                    string shieldTerm = String.IsNullOrWhiteSpace(c.TempShieldTerminal) ? "SH" : c.TempShieldTerminal.Trim();
                    RequireLocalTerminals(new[] { shieldTerm }, 1, prefix + ".TempShieldTerminal");
                    allTerminals.Add(shieldTerm);

                    var sigNets = RequireExactList(c.TempSignalNets, sigCount, prefix + ".TempSignalNets");
                    if (sigNets.Any(IsProtective))
                        throw new ArgumentException(prefix + ".TempSignalNets must not contain PE.");
                    RequireDistinct(c.AcFeedNets.Concat(new[] { earthNet, c.ControlDoNet, c.ControlReturnNet }).Concat(sigNets),
                        prefix + " heater and temperature sensor nets");

                    if (!String.IsNullOrWhiteSpace(c.TempCableTag))
                    {
                        RegisterUniqueTag(usedTags, c.TempCableTag, prefix + ".TempCableTag");
                        RequireNonEmpty(c.TempCableType, prefix + ".TempCableType");
                        if (c.TempCableCores != null)
                            RequireExactList(c.TempCableCores, sigCount, prefix + ".TempCableCores");
                    }
                }

                RequireDistinct(allTerminals, prefix + " terminal numbers");
                return slots;
            }

            private static string EntryDisplayLabel(FieldMechanismEntry entry, int index)
            {
                if (!String.IsNullOrWhiteSpace(entry.Label)) return entry.Label.Trim();
                switch (entry.Kind)
                {
                    case FieldMechanismKind.DoubleCoilCylinder:
                        if (!String.IsNullOrWhiteSpace(entry.DoubleCoilCylinder.StationName))
                            return entry.DoubleCoilCylinder.StationName.Trim();
                        return VisibleTag(entry.DoubleCoilCylinder.ValveTag);
                    case FieldMechanismKind.SingleCoilValve:
                        if (!String.IsNullOrWhiteSpace(entry.SingleCoilValve.StationName))
                            return entry.SingleCoilValve.StationName.Trim();
                        return VisibleTag(entry.SingleCoilValve.Valve.DeviceTag);
                    case FieldMechanismKind.SensorCluster:
                        if (!String.IsNullOrWhiteSpace(entry.SensorCluster.ClusterName))
                            return entry.SensorCluster.ClusterName.Trim();
                        return "检测簇 #" + (index + 1).ToString(CultureInfo.InvariantCulture);
                    case FieldMechanismKind.HeaterZone:
                        if (!String.IsNullOrWhiteSpace(entry.HeaterZone.ZoneName))
                            return entry.HeaterZone.ZoneName.Trim();
                        return VisibleTag(entry.HeaterZone.HeaterTag);
                    default:
                        return "机构 #" + (index + 1).ToString(CultureInfo.InvariantCulture);
                }
            }

            private static void CollectSliceTerminals(FieldMechanismBatchConfig config, FieldMechanismEntry entry,
                PlannedSlice slice, string defaultStripTag, Dictionary<string, HashSet<string>> stripToTerms, int pageNumber)
            {
                string strip;
                IEnumerable<string> terms;
                switch (entry.Kind)
                {
                    case FieldMechanismKind.DoubleCoilCylinder:
                        {
                            var c = entry.DoubleCoilCylinder;
                            strip = String.IsNullOrWhiteSpace(c.StripTag) ? defaultStripTag : c.StripTag.Trim();
                            var list = new List<string>();
                            list.AddRange(c.ExtendTerminals);
                            list.AddRange(c.RetractTerminals);
                            if (c.IncludePe)
                                list.Add(ResolveOptionalPeTerminal(c.PeTerminal, null, 4, slice.EntryIndex));
                            if (!String.IsNullOrWhiteSpace(c.ExtendSensorTag)) list.AddRange(c.ExtendSensorTerminals);
                            if (!String.IsNullOrWhiteSpace(c.RetractSensorTag)) list.AddRange(c.RetractSensorTerminals);
                            terms = list;
                        }
                        break;
                    case FieldMechanismKind.SingleCoilValve:
                        {
                            var c = entry.SingleCoilValve;
                            strip = String.IsNullOrWhiteSpace(c.Valve.StripTag) ? defaultStripTag : c.Valve.StripTag.Trim();
                            var list = new List<string>(c.Valve.TerminalNumbers);
                            if (c.IncludePe && c.Valve.TerminalNumbers.Length == 2)
                                list.Add(ResolveOptionalPeTerminal(c.PeTerminal, null, 2, slice.EntryIndex));
                            if (c.FeedbackSensors != null)
                            {
                                for (int i = 0; i < c.FeedbackSensors.Length; i++)
                                    list.AddRange(c.FeedbackSensors[i].TerminalNumbers);
                            }
                            terms = list;
                        }
                        break;
                    case FieldMechanismKind.SensorCluster:
                        {
                            var c = entry.SensorCluster;
                            strip = String.IsNullOrWhiteSpace(c.StripTag) ? defaultStripTag : c.StripTag.Trim();
                            var list = new List<string>();
                            for (int i = slice.SubStart; i < slice.SubStart + slice.SubCount; i++)
                                list.AddRange(c.Sensors[i].TerminalNumbers);
                            terms = list;
                        }
                        break;
                    case FieldMechanismKind.HeaterZone:
                        {
                            var c = entry.HeaterZone;
                            strip = String.IsNullOrWhiteSpace(c.StripTag) ? defaultStripTag : c.StripTag.Trim();
                            var list = new List<string>(c.Terminals);
                            if (!String.IsNullOrWhiteSpace(c.TempSensorTag))
                            {
                                list.AddRange(c.TempTerminals);
                                list.Add(String.IsNullOrWhiteSpace(c.TempShieldTerminal) ? "SH" : c.TempShieldTerminal.Trim());
                            }
                            terms = list;
                        }
                        break;
                    default:
                        return;
                }

                HashSet<string> set;
                if (!stripToTerms.TryGetValue(strip, out set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    stripToTerms[strip] = set;
                }
                foreach (var t in terms)
                {
                    string clean = t.Trim();
                    if (!set.Add(clean))
                        throw new ArgumentException("Duplicate terminal number '" + clean + "' on strip '" + strip +
                            "' (page " + pageNumber.ToString(CultureInfo.InvariantCulture) + ").");
                }
            }

            internal static FieldMechanismPagePlan[] PlanPagination(FieldMechanismBatchConfig config)
            {
                if (config == null) throw new ArgumentNullException("config");
                if (config.Entries == null || config.Entries.Length == 0)
                    throw new ArgumentException("Supply at least one field mechanism entry.", "config");
                if (!IsFinite(config.GridMm) || config.GridMm <= 0)
                    throw new ArgumentOutOfRangeException("GridMm", "Supply a finite positive grid pitch.");
                if (config.StartPageNumber < 1)
                    throw new ArgumentOutOfRangeException("StartPageNumber", "StartPageNumber must be >= 1.");
                if (config.PageStep < 1)
                    throw new ArgumentOutOfRangeException("PageStep", "PageStep must be >= 1.");
                if (config.MaxColumnsPerPage < 1)
                    throw new ArgumentOutOfRangeException("MaxColumnsPerPage", "MaxColumnsPerPage must be >= 1.");
                RequireValidArea(config.BottomLeft, config.TopRight);
                ComputeVerticalBands(config.BottomLeft, config.TopRight, config.GridMm);

                int pageCapacity = ComputeEffectivePageCapacity(config);
                var usedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var slices = new List<PlannedSlice>();

                for (int i = 0; i < config.Entries.Length; i++)
                {
                    var entry = config.Entries[i];
                    if (entry == null)
                        throw new ArgumentException("Field mechanism entry " + i + " cannot be null.");
                    if (!Enum.IsDefined(typeof(FieldMechanismKind), entry.Kind))
                        throw new ArgumentOutOfRangeException("Kind", "Unsupported FieldMechanismKind at entry " + i + ".");

                    int requiredSlots;
                    switch (entry.Kind)
                    {
                        case FieldMechanismKind.DoubleCoilCylinder:
                            requiredSlots = ValidateDoubleCoilCylinder(entry.DoubleCoilCylinder, i, usedTags);
                            break;
                        case FieldMechanismKind.SingleCoilValve:
                            requiredSlots = ValidateSingleCoilValve(entry.SingleCoilValve, i, usedTags);
                            break;
                        case FieldMechanismKind.SensorCluster:
                            requiredSlots = ValidateSensorCluster(entry.SensorCluster, i, usedTags);
                            break;
                        case FieldMechanismKind.HeaterZone:
                            requiredSlots = ValidateHeaterZone(entry.HeaterZone, i, usedTags);
                            break;
                        default:
                            throw new ArgumentOutOfRangeException("Kind");
                    }

                    string label = EntryDisplayLabel(entry, i);
                    if (entry.Kind == FieldMechanismKind.SensorCluster && requiredSlots > pageCapacity)
                    {
                        int total = entry.SensorCluster.Sensors.Length;
                        int sliceTotal = (total + pageCapacity - 1) / pageCapacity;
                        int offset = 0;
                        int part = 1;
                        while (offset < total)
                        {
                            int count = Math.Min(pageCapacity, total - offset);
                            slices.Add(new PlannedSlice
                            {
                                EntryIndex = i,
                                Slots = count,
                                SubStart = offset,
                                SubCount = count,
                                IsContinuation = offset > 0,
                                DisplayLabel = label + " (" + part.ToString(CultureInfo.InvariantCulture) + "/" +
                                    sliceTotal.ToString(CultureInfo.InvariantCulture) + ")"
                            });
                            offset += count;
                            part++;
                        }
                    }
                    else
                    {
                        if (requiredSlots > pageCapacity)
                            throw new ArgumentException("Entry " + i + " ('" + label + "') requires " +
                                requiredSlots.ToString(CultureInfo.InvariantCulture) +
                                " column slots, exceeding page capacity of " +
                                pageCapacity.ToString(CultureInfo.InvariantCulture) + ".");
                        slices.Add(new PlannedSlice
                        {
                            EntryIndex = i,
                            Slots = requiredSlots,
                            SubStart = 0,
                            SubCount = entry.Kind == FieldMechanismKind.SensorCluster ? entry.SensorCluster.Sensors.Length : 0,
                            IsContinuation = false,
                            DisplayLabel = label
                        });
                    }
                }

                // Greedy order-preserving bin packing by column slots
                var pages = new List<List<PlannedSlice>>();
                var current = new List<PlannedSlice>();
                int currentUsed = 0;
                for (int i = 0; i < slices.Count; i++)
                {
                    var sl = slices[i];
                    if (current.Count > 0 && currentUsed + sl.Slots > pageCapacity)
                    {
                        pages.Add(current);
                        current = new List<PlannedSlice>();
                        currentUsed = 0;
                    }
                    current.Add(sl);
                    currentUsed += sl.Slots;
                }
                if (current.Count > 0) pages.Add(current);

                string titlePrefix = String.IsNullOrWhiteSpace(config.PageTitlePrefix)
                    ? "现场机构与检测回路"
                    : config.PageTitlePrefix.Trim();

                var plans = new FieldMechanismPagePlan[pages.Count];
                double areaWidth = config.TopRight.X - config.BottomLeft.X;
                bool notesEnabled = config.NoteLines == null ||
                    config.NoteLines.Any(line => !String.IsNullOrWhiteSpace(line));
                for (int p = 0; p < pages.Count; p++)
                {
                    var group = pages[p];
                    int pageNumber = config.StartPageNumber + p * config.PageStep;
                    int totalCols = group.Sum(s => s.Slots);
                    double columnRight = config.TopRight.X;
                    if (notesEnabled && totalCols <= 2 && areaWidth >= 240.0)
                    {
                        double minLeftSpan = (totalCols > 1 ? MinSlotPitchMm : 0.0) + 2.0 * FrameMarginMm + 8.0;
                        double candidateRight = SnapDown(config.BottomLeft.X + Math.Max(areaWidth * 0.50, minLeftSpan), config.GridMm);
                        if (config.TopRight.X - candidateRight >= 120.0)
                            columnRight = candidateRight;
                    }
                    double[] slotXs = AutoColumns(config.BottomLeft.X, columnRight, totalCols,
                        config.GridMm, MinSlotPitchMm, MaxSlotPitchMm, FrameMarginMm);

                    string defaultStrip = ResolvePageStripTag(config, pageNumber, p);
                    var stripTerms = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                    for (int k = 0; k < group.Count; k++)
                    {
                        CollectSliceTerminals(config, config.Entries[group[k].EntryIndex], group[k],
                            defaultStrip, stripTerms, pageNumber);
                    }

                    var labels = group.Select(s => s.DisplayLabel).Where(l => !String.IsNullOrWhiteSpace(l)).ToArray();
                    string title = labels.Length == 0
                        ? titlePrefix
                        : (labels.Length == 1 ? titlePrefix + " - " + labels[0] : titlePrefix + " (" + String.Join(" / ", labels) + ")");

                    plans[p] = new FieldMechanismPagePlan
                    {
                        PageNumber = pageNumber,
                        Title = title,
                        TotalColumns = totalCols,
                        EntryIndices = group.Select(s => s.EntryIndex).ToArray(),
                        ColumnSlots = group.Select(s => s.Slots).ToArray(),
                        SlotXs = slotXs,
                        SubStart = group.Select(s => s.SubStart).ToArray(),
                        SubCount = group.Select(s => s.SubCount).ToArray(),
                        IsClusterContinuation = group.Select(s => s.IsContinuation).ToArray()
                    };
                }
                return plans;
            }

            // =========================================================================
            // Drawing primitives & alignment helpers
            // =========================================================================

            private static PointD PinPoint(Function function, int index)
            {
                var offset = function.Pins[index].Location;
                return new PointD(function.Location.X + offset.X, function.Location.Y + offset.Y);
            }

            private static int[] DirectionPins(Function function, PinBase.Directions direction, int maxCount)
            {
                int limit = Math.Min(maxCount, function.Pins.Length);
                return Enumerable.Range(0, limit)
                    .Where(i => function.Pins[i].Direction == direction)
                    .OrderBy(i => PinPoint(function, i).X)
                    .ToArray();
            }

            private static void AlignPin(Function function, int pinIndex, PointD target)
            {
                var actual = PinPoint(function, pinIndex);
                function.Location = new PointD(
                    function.Location.X + target.X - actual.X,
                    function.Location.Y + target.Y - actual.Y);
            }

            private static void PlaceCorner(Page page, PointD previous, PointD corner, PointD next)
            {
                bool firstVertical = Math.Abs(previous.X - corner.X) < Tolerance;
                bool firstHorizontal = Math.Abs(previous.Y - corner.Y) < Tolerance;
                bool secondVertical = Math.Abs(next.X - corner.X) < Tolerance;
                bool secondHorizontal = Math.Abs(next.Y - corner.Y) < Tolerance;
                if (firstVertical == firstHorizontal || secondVertical == secondHorizontal || firstVertical == secondVertical)
                    throw new ArgumentException("Orthogonal corner requires two nonzero perpendicular legs.");
                AddCorner(page, corner,
                    previous.X > corner.X + Tolerance || next.X > corner.X + Tolerance,
                    previous.Y > corner.Y + Tolerance || next.Y > corner.Y + Tolerance);
            }

            private static void SetShieldPinPotentialSafe(Terminal terminal, PinBase.Directions fieldDirection)
            {
                if (terminal == null || terminal.Pins == null) return;
                for (int i = 0; i < terminal.Pins.Length; i++)
                {
                    var pin = terminal.Pins[i];
                    if (pin.Direction != fieldDirection) continue;
                    var prop = pin.GetType().GetProperty("PinPotential");
                    if (prop != null && prop.CanWrite && prop.PropertyType.IsEnum)
                    {
                        try
                        {
                            object shVal = Enum.Parse(prop.PropertyType, "SH");
                            prop.SetValue(pin, shVal, null);
                        }
                        catch (ArgumentException) { }
                    }
                }
            }

            private static void SetNeutralPinPotentialSafe(Terminal terminal, int upIdx, int downIdx)
            {
                if (terminal == null || terminal.Pins == null) return;
                var indices = new[] { upIdx, downIdx };
                for (int k = 0; k < indices.Length; k++)
                {
                    var pin = terminal.Pins[indices[k]];
                    var prop = pin.GetType().GetProperty("PinPotential");
                    if (prop != null && prop.CanWrite && prop.PropertyType.IsEnum)
                    {
                        try
                        {
                            object nVal = Enum.Parse(prop.PropertyType, "N");
                            prop.SetValue(pin, nVal, null);
                        }
                        catch (ArgumentException) { }
                    }
                }
            }

            private static Terminal PlaceGridTerminal(Page page, CircuitBlockResult result,
                Dictionary<string, List<Terminal>> pageStrips, string stripTag, string designation,
                double x, double termY, TerminalKind kind, string description, out PointD upPin, out PointD downPin)
            {
                TerminalKind createKind = kind == TerminalKind.Neutral ? TerminalKind.FeedThrough : kind;
                var term = AddTerminal(page, stripTag, designation, new PointD(x, termY), createKind,
                    description: description);
                var ups = DirectionPins(term, PinBase.Directions.Up, 2);
                var downs = DirectionPins(term, PinBase.Directions.Down, 2);
                int upIdx = ups.Length > 0 ? ups[0] : 0;
                int downIdx = downs.Length > 0 ? downs[0] : Math.Min(1, term.Pins.Length - 1);
                AlignPin(term, upIdx, new PointD(x, termY));
                if (kind == TerminalKind.Neutral)
                    SetNeutralPinPotentialSafe(term, upIdx, downIdx);
                upPin = PinPoint(term, upIdx);
                downPin = PinPoint(term, downIdx);

                result.Terminals.Add(term);
                List<Terminal> bucket;
                if (!pageStrips.TryGetValue(stripTag, out bucket))
                {
                    bucket = new List<Terminal>();
                    pageStrips[stripTag] = bucket;
                }
                bucket.Add(term);
                return term;
            }

            private static InterruptionPoint PlaceCrossPageRef(Page page, CircuitBlockResult result,
                List<string> crossNets, HashSet<string> crossNetSet, string portKey, string netName,
                PointD at, bool arrowUp)
            {
                string clean = netName.Trim();
                var ip = arrowUp ? AddInterruptionUp(page, clean, at) : AddInterruptionDown(page, clean, at);
                result.Interruptions.Add(ip);
                if (!String.IsNullOrWhiteSpace(portKey))
                    result.Ports[portKey] = ip.Location;
                if (crossNetSet.Add(clean))
                    crossNets.Add(clean);
                return ip;
            }

            private static void StripDuplicatePinLabels(Function fn)
            {
                if (fn == null || fn is Terminal) return;
                if (!fn.UseLocalPropertyPlacements) fn.SwitchLocalPropertyPlacements(true);
                foreach (var label in fn.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray())
                    label.Remove();
            }

            private static void PlaceVerticalTwoPin(Function fn, double x, double centerY, string[] pinNames,
                out PointD upPin, out PointD downPin)
            {
                var ups = DirectionPins(fn, PinBase.Directions.Up, 2);
                var downs = DirectionPins(fn, PinBase.Directions.Down, 2);
                int upIdx = ups.Length > 0 ? ups[0] : 0;
                int downIdx = downs.Length > 0 ? downs[0] : 1;
                if (pinNames != null && pinNames.Length == 2)
                {
                    fn.Properties.FUNC_CONNECTIONDESIGNATION[upIdx + 1] = pinNames[0];
                    fn.Properties.FUNC_CONNECTIONDESIGNATION[downIdx + 1] = pinNames[1];
                }
                StripDuplicatePinLabels(fn);
                var u0 = PinPoint(fn, upIdx);
                var d0 = PinPoint(fn, downIdx);
                double midX = (u0.X + d0.X) / 2.0;
                double midY = (u0.Y + d0.Y) / 2.0;
                fn.Location = new PointD(fn.Location.X + x - midX, fn.Location.Y + centerY - midY);
                upPin = PinPoint(fn, upIdx);
                downPin = PinPoint(fn, downIdx);
            }

            private static Function PlaceDeviceBoundaryPin(Page page, CircuitBlockResult result, string deviceTag,
                string pinName, PointD at, bool facesUp)
            {
                var pin = PlaceDevice(page, deviceTag, "SPECIAL", "DCP", facesUp ? 0 : 2, at,
                    pins: new[] { pinName }, main: false);
                AlignPin(pin, 0, at);
                pin.SwitchLocalPropertyPlacements(true);
                foreach (var label in pin.PropertyPlacements)
                    label.IsVisible = label.DisplayedProperty.AsInt == 20022;
                result.Functions.Add(pin);
                return pin;
            }

            private static Cable PlaceCableSpan(Page page, CircuitBlockResult result, string cableTag,
                string cableType, string cableLength, int wireCount, string cablePart, string description,
                bool isMain, double cableY, double[] laneXs, string[] coreIds, EplanApiToolkit.CableCoreMap coreMap)
            {
                if (String.IsNullOrWhiteSpace(cableTag) || laneXs == null || laneXs.Length == 0)
                    return null;
                double minX = laneXs.Min() - 4.0;
                double maxX = laneXs.Max() + 4.0;
                string caption = isMain
                    ? (String.IsNullOrWhiteSpace(cableType)
                        ? (description ?? "")
                        : (String.IsNullOrWhiteSpace(cableLength)
                            ? cableType.Trim()
                            : cableType.Trim() + " / " + cableLength.Trim() + " m"))
                    : null;
                var cable = AddCableDefinition(page, cableTag.Trim(),
                    new PointD(minX, cableY), new PointD(maxX, cableY),
                    isMain, isMain ? cableType.Trim() : null, isMain ? cableLength : null,
                    isMain ? wireCount : 0, caption, isMain ? cablePart : null);
                if (isMain)
                {
                    cable.SwitchLocalPropertyPlacements(true);
                    foreach (var old in cable.PropertyPlacements.ToArray())
                        old.Remove();
                    ArrangeLeftLabels(cable, -3.5, 4.4, 2.8, 1.45);
                }
                else
                {
                    cable.VisibleName = VisibleTag(cableTag.Trim());
                    if (cable.Name != cableTag.Trim()) cable.Name = cableTag.Trim();
                }
                result.Cables.Add(cable);

                for (int i = 0; i < laneXs.Length; i++)
                {
                    string coreId = (coreIds != null && i < coreIds.Length && !String.IsNullOrWhiteSpace(coreIds[i]))
                        ? coreIds[i].Trim()
                        : (i + 1).ToString(CultureInfo.InvariantCulture);
                    NetworkFinishCore.RegisterPendingCrossing(page, cable, new PointD(laneXs[i], cableY), coreId, coreMap);
                }
                return cable;
            }

            private static double EstimateCaptionWidthMm(string text, double textHeight)
            {
                if (String.IsNullOrWhiteSpace(text)) return 0.0;
                double maxLine = 0.0;
                string[] lines = text.Split('\n');
                for (int l = 0; l < lines.Length; l++)
                {
                    string line = lines[l];
                    double width = 0.0;
                    for (int i = 0; i < line.Length; i++)
                    {
                        char c = line[i];
                        // CJK glyphs at 1.6 mm height measure 2.4 mm/char (1.5 * height).
                        width += c > 0x7F ? textHeight * 1.5 : textHeight * 0.85;
                    }
                    if (width > maxLine) maxLine = width;
                }
                return maxLine;
            }

            private static string WrapFieldLabel(string text, double maxWidthMm, double textHeight, int maxLines)
            {
                if (String.IsNullOrWhiteSpace(text)) return "";
                string normalized = text.Trim().Replace("\r\n", "\n").Replace('\r', '\n');
                if (maxWidthMm <= 0 || EstimateCaptionWidthMm(normalized, textHeight) <= maxWidthMm)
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
                            double cw = ch > 0x7F ? textHeight * 1.5 : textHeight * 0.85;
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
                            double ellipsisW = textHeight * 1.5;
                            while (chunk.Length > 1 && EstimateCaptionWidthMm(chunk, textHeight) + ellipsisW > maxWidthMm)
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

            private static double FitFieldLabelHeight(string text, double maxWidthMm, double preferredHeight, double minHeight)
            {
                if (String.IsNullOrWhiteSpace(text) || maxWidthMm <= 0) return preferredHeight;
                double w = EstimateCaptionWidthMm(text, preferredHeight);
                if (w <= maxWidthMm || w <= Tolerance) return preferredHeight;
                double scaled = preferredHeight * (maxWidthMm / w);
                return Math.Max(minHeight, Math.Min(preferredHeight, scaled));
            }

            private static void PlaceFieldBox(Page page, FieldMechanismBatchConfig config,
                double minFieldX, double bottomY, double maxFieldX, double topY, string caption,
                ref double prevBoxRight)
            {
                // Expand left edge -43 mm left of leftmost device (clamped to areaLeft + 2 mm AND prevBoxRight + 4 mm)
                // so long Chinese device tags stay inside the cyan border while adjacent boxes at 64 mm pitch never overlap.
                double leftX = minFieldX - 43.0;
                double rightX = maxFieldX + 8.0;
                double minAllowedLeft = Double.IsNegativeInfinity(prevBoxRight)
                    ? config.BottomLeft.X + 2.0
                    : Math.Max(config.BottomLeft.X + 2.0, prevBoxRight + 4.0);
                double clampedLeft = Math.Max(minAllowedLeft, leftX);
                double clampedRight = Math.Min(config.TopRight.X - config.GridMm, rightX);
                if (clampedRight <= clampedLeft + config.GridMm)
                {
                    clampedLeft = Math.Max(minAllowedLeft, minFieldX - 4.0);
                    clampedRight = Math.Max(clampedLeft + config.GridMm, rightX);
                }
                prevBoxRight = clampedRight;
                var bl = new PointD(clampedLeft, bottomY);
                var tr = new PointD(clampedRight, topY);
                if (!String.IsNullOrWhiteSpace(config.Plant) && !String.IsNullOrWhiteSpace(config.FieldLocation))
                {
                    // Pass null caption to AddFieldLocationBox so we place the caption strictly clear of vertical wires.
                    AddFieldLocationBox(page, config.Plant.Trim(), config.FieldLocation.Trim(), bl, tr, null);
                }
                else
                {
                    EplanApiToolkit.DashedRectC(page, bl, tr, 4, 0.18, 2.5, 1.5);
                }

                if (!String.IsNullOrWhiteSpace(caption))
                {
                    string cleanCap = caption.Trim();
                    double estWidth = EstimateCaptionWidthMm(cleanCap, 1.55);
                    double leftClearSpan = minFieldX - (clampedLeft + 4.0) - 1.5;
                    double rightClearSpan = (clampedRight - 4.0) - maxFieldX - 1.5;
                    double boxInnerW = Math.Max(16.0, (clampedRight - clampedLeft) - 8.0);
                    G.Text lbl;
                    if (estWidth <= leftClearSpan)
                    {
                        lbl = AddZoneLabel(page, cleanCap, new PointD(clampedLeft + 4.0, tr.Y - 5.5), 1.55);
                        lbl.Justification = G.TextBase.JustificationType.TopLeft;
                    }
                    else if (estWidth <= rightClearSpan)
                    {
                        lbl = AddZoneLabel(page, cleanCap, new PointD(clampedRight - 4.0, tr.Y - 2.0), 1.55);
                        lbl.Justification = G.TextBase.JustificationType.TopRight;
                    }
                    else if (leftClearSpan >= 18.0 && estWidth <= leftClearSpan * 2.0)
                    {
                        string wrappedLeft = WrapFieldLabel(cleanCap, leftClearSpan, 1.5, 2);
                        double hLeft = FitFieldLabelHeight(wrappedLeft, leftClearSpan, 1.5, 1.15);
                        lbl = AddZoneLabel(page, wrappedLeft, new PointD(clampedLeft + 4.0, tr.Y - 5.5), hLeft);
                        lbl.Justification = G.TextBase.JustificationType.TopLeft;
                    }
                    else
                    {
                        // Bottom wire-free margin inside cyan box strictly below FieldTurnY; wrap to box width so it never overflows.
                        string wrappedBottom = WrapFieldLabel(cleanCap, boxInnerW, 1.55, 2);
                        double hBot = FitFieldLabelHeight(wrappedBottom, boxInnerW, 1.55, 1.15);
                        lbl = AddZoneLabel(page, wrappedBottom, new PointD(clampedLeft + 4.0, bl.Y + 2.0), hBot);
                        lbl.Justification = G.TextBase.JustificationType.BottomLeft;
                    }
                }
            }

            // =========================================================================
            // Shared 3-wire sensor slot drawer (handles Up, Down, Left, Right native pins)
            // =========================================================================

            private static double[] Draw3WireSensorSlot(Page page, CircuitBlockResult result,
                Dictionary<string, List<Terminal>> pageStrips, List<string> crossNets, HashSet<string> crossNetSet,
                string stripTag, double slotX, VerticalBands bands, SensorSpec spec,
                out double minFieldX, out double maxFieldX)
            {
                var nativePins = new string[3];
                for (int role = 0; role < 3; role++)
                    nativePins[spec.NativePinIndices[role]] = spec.DevicePins[role];

                string wrappedSensorDesc = WrapFieldLabel(spec.Description, 34.0, 1.55, 3);
                var sensor = AddSensor3Wire(page, spec.DeviceTag, new PointD(slotX, bands.FieldDevY),
                    spec.Output, spec.Magnetic, spec.NormallyClosed, wrappedSensorDesc,
                    spec.PartNumber, nativePins, spec.Variant);
                if (String.IsNullOrWhiteSpace(spec.PartNumber))
                    MarkPending(sensor, spec.Description, new PointD(4, -4));
                StripDuplicatePinLabels(sensor);
                ArrangeLeftLabels(sensor, -12, 4);
                result.Functions.Add(sensor);

                var worldPins = new PointD[3];
                var dirs = new PinBase.Directions[3];
                for (int role = 0; role < 3; role++)
                {
                    int nativeIdx = spec.NativePinIndices[role];
                    worldPins[role] = PinPoint(sensor, nativeIdx);
                    dirs[role] = sensor.Pins[nativeIdx].Direction;
                }

                // Assign non-overlapping vertical grid lanes (12 mm uniform pitch) for roles: +24V (0), OUT (1), 0V (2).
                double[] lanes = new double[3];
                bool anyDown = dirs[0] == PinBase.Directions.Down || dirs[1] == PinBase.Directions.Down || dirs[2] == PinBase.Directions.Down;
                if (anyDown && dirs[1] == PinBase.Directions.Down && dirs[0] != PinBase.Directions.Down && dirs[2] != PinBase.Directions.Down)
                {
                    // Typical IEC SSLR/SOLR v6: pin0 (+24V, Up left), pin2 (0V, Up right), pin1 (OUT, Down center -> turns right outside body).
                    lanes[0] = slotX - 8.0;
                    lanes[2] = slotX + 4.0;
                    lanes[1] = slotX + 16.0;
                }
                else
                {
                    // Order roles left-to-right by their native pin X so upward leads never cross.
                    var order = Enumerable.Range(0, 3).OrderBy(r => worldPins[r].X).ThenBy(r => r).ToArray();
                    double[] candidates = anyDown
                        ? new[] { slotX - 8.0, slotX + 4.0, slotX + 16.0 }
                        : new[] { slotX - 12.0, slotX, slotX + 12.0 };
                    for (int k = 0; k < 3; k++)
                        lanes[order[k]] = candidates[k];
                }

                // Rank lanes left-to-right (0, 1, 2) so the middle top interruption staggers down 8 mm,
                // preventing adjacent cross-page references (e.g. 150.4:B vs 20.3:E) from colliding.
                var sortedLaneOrder = Enumerable.Range(0, 3).OrderBy(r => lanes[r]).ThenBy(r => r).ToArray();
                int[] laneRankByRole = new int[3];
                for (int k = 0; k < 3; k++)
                    laneRankByRole[sortedLaneOrder[k]] = k;
                double wireLabelY = (bands.TermY + (bands.RefTopY - 2.0 * bands.Grid)) / 2.0;

                string[] roleKeys = new[] { "+24V", "OUT", "0V" };
                string[] roleNets = new[] { spec.PositiveNet, spec.DiNet, spec.ZeroNet };
                int downTurnRank = 0;
                int upJogRank = 0;

                for (int role = 0; role < 3; role++)
                {
                    var p = worldPins[role];
                    var d = dirs[role];
                    double laneX = lanes[role];
                    PointD termUp, termDown;
                    PlaceGridTerminal(page, result, pageStrips, stripTag, spec.TerminalNumbers[role],
                        laneX, bands.TermY, TerminalKind.FeedThrough, spec.Description + " " + roleKeys[role],
                        out termUp, out termDown);

                    if (d == PinBase.Directions.Up)
                    {
                        if (Math.Abs(p.X - laneX) > Tolerance)
                        {
                            double jogY = bands.FieldDevY + (2.0 + upJogRank) * bands.Grid;
                            upJogRank++;
                            var c1 = new PointD(p.X, jogY);
                            var c2 = new PointD(laneX, jogY);
                            PlaceCorner(page, p, c1, c2);
                            PlaceCorner(page, c1, c2, termDown);
                        }
                    }
                    else if (d == PinBase.Directions.Down)
                    {
                        double turnY = bands.FieldTurnY - downTurnRank * bands.Grid;
                        downTurnRank++;
                        var c1 = new PointD(p.X, turnY);
                        var c2 = new PointD(laneX, turnY);
                        PlaceCorner(page, p, c1, c2);
                        PlaceCorner(page, c1, c2, termDown);
                    }
                    else if (d == PinBase.Directions.Left || d == PinBase.Directions.Right)
                    {
                        var corner = new PointD(laneX, p.Y);
                        if (Math.Abs(p.X - laneX) > Tolerance)
                            PlaceCorner(page, p, corner, termDown);
                    }

                    double refY = laneRankByRole[role] == 1
                        ? bands.RefTopY - 2.0 * bands.Grid
                        : bands.RefTopY;
                    PlaceCrossPageRef(page, result, crossNets, crossNetSet,
                        spec.PortPrefix + "." + roleKeys[role], roleNets[role],
                        new PointD(laneX, refY), true);
                    AddWireNumber(page, roleNets[role], new PointD(laneX, wireLabelY));
                }

                minFieldX = Math.Min(lanes.Min(), worldPins.Min(p => p.X));
                maxFieldX = Math.Max(lanes.Max(), worldPins.Max(p => p.X));
                return lanes;
            }

            // =========================================================================
            // 1. Double-coil cylinder (2-4 slots, strict single BOM item on ValveTag!)
            // =========================================================================

            private static CircuitBlockResult DrawDoubleCoilCylinder(Page page, FieldMechanismBatchConfig config,
                DoubleCoilCylinderConfig c, int entryIndex, double[] slotXs, VerticalBands bands, string defaultStripTag,
                Dictionary<string, List<Terminal>> pageStrips, List<string> crossNets, HashSet<string> crossNetSet,
                ref double prevBoxRight)
            {
                var result = new CircuitBlockResult();
                string stripTag = String.IsNullOrWhiteSpace(c.StripTag) ? defaultStripTag : c.StripTag.Trim();
                string valveTag = c.ValveTag.Trim();
                string baseDesc = String.IsNullOrWhiteSpace(c.ValveDescription)
                    ? (String.IsNullOrWhiteSpace(c.StationName) ? "双控电磁阀" : c.StationName.Trim() + " 双控电磁阀")
                    : c.ValveDescription.Trim();
                string extLabel = String.IsNullOrWhiteSpace(c.ExtendCoilLabel) ? "动点/伸出" : c.ExtendCoilLabel.Trim();
                string retLabel = String.IsNullOrWhiteSpace(c.RetractCoilLabel) ? "原点/缩回" : c.RetractCoilLabel.Trim();
                var extPins = ResolvePins(c.ExtendCoilPins, new[] { "A1", "A2" }, "ExtendCoilPins");
                var retPins = ResolvePins(c.RetractCoilPins, new[] { "B1", "B2" }, "RetractCoilPins");
                bool highSide = c.OutputSide == FieldOutputSide.HighSide;
                string effectiveCommon = ResolveValveReturnNet(c.CommonNet, c.NeutralNet);
                bool isNeutralReturn = !String.IsNullOrWhiteSpace(c.NeutralNet) || IsNeutralNet(effectiveCommon);
                TerminalKind returnTermKind = isNeutralReturn ? TerminalKind.Neutral : TerminalKind.FeedThrough;

                // Extend coil (YV_A): main = true, carries ValvePartNumber (single BOM entry!)
                double x0 = slotXs[0];
                double x1 = x0 + 12.0;
                string extDesc = WrapFieldLabel(baseDesc + " (" + extLabel + ")", 36.0, 1.5, 3);
                var extendValve = PlaceDevice(page, valveTag, "IEC_symbol", "Y1", 0,
                    new PointD(x0, bands.FieldDevY), extDesc,
                    c.ValvePartNumber, extPins, main: true);
                if (String.IsNullOrWhiteSpace(c.ValvePartNumber))
                    MarkPending(extendValve, baseDesc + " (" + extLabel + ")", new PointD(4, -4));
                PointD extUp, extDown;
                PlaceVerticalTwoPin(extendValve, x0, bands.FieldDevY, extPins, out extUp, out extDown);
                ArrangeLeftLabels(extendValve, -8, 8.0, 2.8, 1.5);
                result.Functions.Add(extendValve);
                result.Ports["valve.extend.pin0"] = extUp;
                result.Ports["valve.extend.pin1"] = extDown;

                PointD tExt0Up, tExt0Down, tExt1Up, tExt1Down;
                PlaceGridTerminal(page, result, pageStrips, stripTag, c.ExtendTerminals[0].Trim(), x0, bands.TermY,
                    highSide ? TerminalKind.FeedThrough : returnTermKind, extLabel + " +", out tExt0Up, out tExt0Down);
                PlaceGridTerminal(page, result, pageStrips, stripTag, c.ExtendTerminals[1].Trim(), x1, bands.TermY,
                    highSide ? returnTermKind : TerminalKind.FeedThrough, extLabel + " -", out tExt1Up, out tExt1Down);

                var extTurnA = new PointD(x0, bands.FieldTurnY);
                var extTurnB = new PointD(x1, bands.FieldTurnY);
                PlaceCorner(page, extDown, extTurnA, extTurnB);
                PlaceCorner(page, extTurnA, extTurnB, tExt1Down);

                string extNet0 = highSide ? c.ExtendDoNet : effectiveCommon;
                string extNet1 = highSide ? effectiveCommon : c.ExtendDoNet;
                PlaceCrossPageRef(page, result, crossNets, crossNetSet, "valve.extend.do",
                    c.ExtendDoNet, new PointD(highSide ? x0 : x1, bands.RefTopY), true);
                PlaceCrossPageRef(page, result, crossNets, crossNetSet, "valve.extend.common",
                    effectiveCommon, new PointD(highSide ? x1 : x0, bands.RefTopY), true);
                AddWireNumber(page, extNet0, new PointD(x0, (tExt0Up.Y + bands.RefTopY) / 2.0));
                AddWireNumber(page, extNet1, new PointD(x1, (tExt1Up.Y + bands.RefTopY) / 2.0));

                // Retract coil (YV_B): main = false, partNumber = null under SAME ValveTag (NEVER double-counted in BOM!)
                double x2 = slotXs[1];
                double x3 = x2 + 12.0;
                string retDesc = WrapFieldLabel(baseDesc + " (" + retLabel + ")", 36.0, 1.5, 3);
                var retractValve = PlaceDevice(page, valveTag, "IEC_symbol", "Y1", 0,
                    new PointD(x2, bands.FieldDevY), retDesc,
                    null, retPins, main: false);
                PointD retUp, retDown;
                PlaceVerticalTwoPin(retractValve, x2, bands.FieldDevY, retPins, out retUp, out retDown);
                ArrangeLeftLabels(retractValve, -8, 6.0, 2.8, 1.5);
                result.Functions.Add(retractValve);
                result.Ports["valve.retract.pin0"] = retUp;
                result.Ports["valve.retract.pin1"] = retDown;

                PointD tRet0Up, tRet0Down, tRet1Up, tRet1Down;
                PlaceGridTerminal(page, result, pageStrips, stripTag, c.RetractTerminals[0].Trim(), x2, bands.TermY,
                    highSide ? TerminalKind.FeedThrough : returnTermKind, retLabel + " +", out tRet0Up, out tRet0Down);
                PlaceGridTerminal(page, result, pageStrips, stripTag, c.RetractTerminals[1].Trim(), x3, bands.TermY,
                    highSide ? returnTermKind : TerminalKind.FeedThrough, retLabel + " -", out tRet1Up, out tRet1Down);

                var retTurnA = new PointD(x2, bands.FieldTurnY);
                var retTurnB = new PointD(x3, bands.FieldTurnY);
                PlaceCorner(page, retDown, retTurnA, retTurnB);
                PlaceCorner(page, retTurnA, retTurnB, tRet1Down);

                string retNet0 = highSide ? c.RetractDoNet : effectiveCommon;
                string retNet1 = highSide ? effectiveCommon : c.RetractDoNet;
                PlaceCrossPageRef(page, result, crossNets, crossNetSet, "valve.retract.do",
                    c.RetractDoNet, new PointD(highSide ? x2 : x3, bands.RefTopY), true);
                PlaceCrossPageRef(page, result, crossNets, crossNetSet, "valve.retract.common",
                    effectiveCommon, new PointD(highSide ? x3 : x2, bands.RefTopY), true);
                AddWireNumber(page, retNet0, new PointD(x2, (tRet0Up.Y + bands.RefTopY) / 2.0));
                AddWireNumber(page, retNet1, new PointD(x3, (tRet1Up.Y + bands.RefTopY) / 2.0));

                double minFieldX = x0;
                double maxFieldX = x3;
                var valveLanes = new List<double> { x0, x1, x2, x3 };
                var valveCores = new List<string>(c.ValveCores.Take(4).Select(x => x.Trim()));
                if (c.IncludePe)
                {
                    double peX = x3 + 12.0;
                    string earthNet = String.IsNullOrWhiteSpace(c.EarthNet) ? "PE" : c.EarthNet.Trim();
                    string peTerm = ResolveOptionalPeTerminal(c.PeTerminal, null, 4, entryIndex);
                    string pePinName = String.IsNullOrWhiteSpace(c.PePin) ? "PE" : c.PePin.Trim();
                    string peCore = c.ValveCores.Length >= 5
                        ? c.ValveCores[4].Trim()
                        : (String.IsNullOrWhiteSpace(c.PeCoreId) ? "GNYE" : c.PeCoreId.Trim());

                    PointD tPeUp, tPeDown;
                    PlaceGridTerminal(page, result, pageStrips, stripTag, peTerm, peX, bands.TermY,
                        TerminalKind.ProtectiveEarth, baseDesc + " PE", out tPeUp, out tPeDown);
                    PlaceCrossPageRef(page, result, crossNets, crossNetSet, "valve.pe.ref",
                        earthNet, new PointD(peX, bands.RefTopY), true);
                    AddWireNumber(page, earthNet, new PointD(peX, (tPeUp.Y + bands.RefTopY) / 2.0), "GNYE");
                    var pePin = PlaceDeviceBoundaryPin(page, result, valveTag, pePinName,
                        new PointD(peX, bands.FieldDevY), true);
                    result.Ports["valve.pe"] = PinPoint(pePin, 0);
                    valveLanes.Add(peX);
                    valveCores.Add(peCore);
                    maxFieldX = Math.Max(maxFieldX, peX);
                }

                // Single 4-core (or 5-core with PE) valve cable spanning both coils
                PlaceCableSpan(page, result, c.CableTag, c.CableType, c.CableLength, valveLanes.Count,
                    c.CablePartNumber, baseDesc + (c.IncludePe ? " 5芯阀缆" : " 4芯阀缆"), true, bands.CableY,
                    valveLanes.ToArray(), valveCores.ToArray(), config.CoreMap);

                // Optional limit feedback sensors
                var sensorLaneXs = new List<double>();
                int nextSlot = 2;
                var nativeOrder = ValidatePinPermutation(c.SensorNativePinIndices, "SensorNativePinIndices");
                if (!String.IsNullOrWhiteSpace(c.ExtendSensorTag))
                {
                    double sMin, sMax;
                    var lanes = Draw3WireSensorSlot(page, result, pageStrips, crossNets, crossNetSet,
                        stripTag, slotXs[nextSlot], bands, new SensorSpec
                        {
                            DeviceTag = c.ExtendSensorTag.Trim(),
                            Description = extLabel + "到位检测",
                            PartNumber = c.ExtendSensorPart,
                            Output = c.SensorOutput,
                            Magnetic = c.SensorMagnetic,
                            NormallyClosed = false,
                            Variant = c.SensorVariant,
                            DevicePins = ResolvePins(c.ExtendSensorPins, new[] { "1", "4", "3" }, "ExtendSensorPins"),
                            NativePinIndices = nativeOrder,
                            TerminalNumbers = c.ExtendSensorTerminals.Select(t => t.Trim()).ToArray(),
                            PositiveNet = c.SensorPositiveNet,
                            DiNet = c.ExtendSensorDiNet,
                            ZeroNet = c.SensorZeroNet,
                            PortPrefix = "sensor.extend"
                        }, out sMin, out sMax);
                    sensorLaneXs.AddRange(lanes);
                    minFieldX = Math.Min(minFieldX, sMin);
                    maxFieldX = Math.Max(maxFieldX, sMax);
                    nextSlot++;
                }
                if (!String.IsNullOrWhiteSpace(c.RetractSensorTag))
                {
                    double sMin, sMax;
                    var lanes = Draw3WireSensorSlot(page, result, pageStrips, crossNets, crossNetSet,
                        stripTag, slotXs[nextSlot], bands, new SensorSpec
                        {
                            DeviceTag = c.RetractSensorTag.Trim(),
                            Description = retLabel + "到位检测",
                            PartNumber = c.RetractSensorPart,
                            Output = c.SensorOutput,
                            Magnetic = c.SensorMagnetic,
                            NormallyClosed = false,
                            Variant = c.SensorVariant,
                            DevicePins = ResolvePins(c.RetractSensorPins, new[] { "1", "4", "3" }, "RetractSensorPins"),
                            NativePinIndices = nativeOrder,
                            TerminalNumbers = c.RetractSensorTerminals.Select(t => t.Trim()).ToArray(),
                            PositiveNet = c.SensorPositiveNet,
                            DiNet = c.RetractSensorDiNet,
                            ZeroNet = c.SensorZeroNet,
                            PortPrefix = "sensor.retract"
                        }, out sMin, out sMax);
                    sensorLaneXs.AddRange(lanes);
                    minFieldX = Math.Min(minFieldX, sMin);
                    maxFieldX = Math.Max(maxFieldX, sMax);
                }

                if (sensorLaneXs.Count > 0 && !String.IsNullOrWhiteSpace(c.SensorCableTag))
                {
                    PlaceCableSpan(page, result, c.SensorCableTag, c.SensorCableType, c.SensorCableLength,
                        sensorLaneXs.Count, c.SensorCablePart, baseDesc + " 限位传感器电缆", true, bands.CableY,
                        sensorLaneXs.ToArray(), c.SensorCableCores, config.CoreMap);
                }

                string boxCaption = String.IsNullOrWhiteSpace(c.StationName) ? baseDesc : c.StationName.Trim();
                PlaceFieldBox(page, config, minFieldX, bands.FieldBoxBottom, maxFieldX,
                    bands.FieldBoxTop, boxCaption, ref prevBoxRight);
                return result;
            }

            // =========================================================================
            // 2. Single-coil valve mechanism (+ optional relay + 0..2 feedback sensors)
            // =========================================================================

            private static CircuitBlockResult DrawSingleCoilValve(Page page, FieldMechanismBatchConfig config,
                SingleCoilValveMechanismConfig c, int entryIndex, double[] slotXs, VerticalBands bands, string defaultStripTag,
                Dictionary<string, List<Terminal>> pageStrips, List<string> crossNets, HashSet<string> crossNetSet,
                ref double prevBoxRight)
            {
                var result = new CircuitBlockResult();
                var v = c.Valve;
                string stripTag = String.IsNullOrWhiteSpace(v.StripTag) ? defaultStripTag : v.StripTag.Trim();
                string valveTag = v.DeviceTag.Trim();
                string valveDesc = String.IsNullOrWhiteSpace(v.Description)
                    ? (String.IsNullOrWhiteSpace(c.StationName) ? "单控电磁阀" : c.StationName.Trim() + " 电磁阀")
                    : v.Description.Trim();
                string wrappedValveDesc = WrapFieldLabel(valveDesc, 36.0, 1.5, 3);
                var valvePins = ResolvePins(v.DevicePins, new[] { "1", "2" }, "Valve.DevicePins");
                bool highSide = v.OutputSide == FieldOutputSide.HighSide;
                string effectiveCommon = ResolveValveReturnNet(v.CommonNet, c.NeutralNet);
                bool isNeutralReturn = !String.IsNullOrWhiteSpace(c.NeutralNet) || IsNeutralNet(effectiveCommon);
                TerminalKind returnTermKind = isNeutralReturn ? TerminalKind.Neutral : TerminalKind.FeedThrough;

                double x0 = slotXs[0];
                double x1 = x0 + 12.0;
                var valve = PlaceDevice(page, valveTag, "IEC_symbol", "Y1", 0,
                    new PointD(x0, bands.FieldDevY), wrappedValveDesc, v.PartNumber, valvePins, main: true);
                if (String.IsNullOrWhiteSpace(v.PartNumber))
                    MarkPending(valve, valveDesc, new PointD(4, -4));
                PointD vUp, vDown;
                PlaceVerticalTwoPin(valve, x0, bands.FieldDevY, valvePins, out vUp, out vDown);
                ArrangeLeftLabels(valve, -8, 4);
                result.Functions.Add(valve);
                result.Ports["valve.pin0"] = vUp;
                result.Ports["valve.pin1"] = vDown;

                PointD t0Up, t0Down, t1Up, t1Down;
                PlaceGridTerminal(page, result, pageStrips, stripTag, v.TerminalNumbers[0].Trim(), x0, bands.TermY,
                    highSide || v.Relay != null ? TerminalKind.FeedThrough : returnTermKind, valveDesc + " +", out t0Up, out t0Down);
                PlaceGridTerminal(page, result, pageStrips, stripTag, v.TerminalNumbers[1].Trim(), x1, bands.TermY,
                    highSide || v.Relay != null ? returnTermKind : TerminalKind.FeedThrough, valveDesc + " -", out t1Up, out t1Down);

                var turnA = new PointD(x0, bands.FieldTurnY);
                var turnB = new PointD(x1, bands.FieldTurnY);
                PlaceCorner(page, vDown, turnA, turnB);
                PlaceCorner(page, turnA, turnB, t1Down);

                double minFieldX = x0;
                double maxFieldX = x1;
                var cableLanes = new List<double> { x0, x1 };
                string[] baseCores = (v.Cable != null && v.Cable.CoreIds != null)
                    ? v.Cable.CoreIds.Take(2).Select(x => x.Trim()).ToArray()
                    : new[] { "1", "2" };
                var cableCores = new List<string>(baseCores);

                if (c.IncludePe)
                {
                    double peX = x1 + 12.0;
                    string earthNet = String.IsNullOrWhiteSpace(c.EarthNet) ? "PE" : c.EarthNet.Trim();
                    string peTerm = ResolveOptionalPeTerminal(c.PeTerminal, v.TerminalNumbers, 2, entryIndex);
                    string pePinName = String.IsNullOrWhiteSpace(c.PePin) ? "PE" : c.PePin.Trim();
                    string peCore = (v.Cable != null && v.Cable.CoreIds != null && v.Cable.CoreIds.Length >= 3)
                        ? v.Cable.CoreIds[2].Trim()
                        : (String.IsNullOrWhiteSpace(c.PeCoreId) ? "GNYE" : c.PeCoreId.Trim());

                    PointD tPeUp, tPeDown;
                    PlaceGridTerminal(page, result, pageStrips, stripTag, peTerm, peX, bands.TermY,
                        TerminalKind.ProtectiveEarth, valveDesc + " PE", out tPeUp, out tPeDown);
                    PlaceCrossPageRef(page, result, crossNets, crossNetSet, "valve.pe.ref",
                        earthNet, new PointD(peX, bands.RefTopY), true);
                    AddWireNumber(page, earthNet, new PointD(peX, (tPeUp.Y + bands.RefTopY) / 2.0), "GNYE");
                    var pePin = PlaceDeviceBoundaryPin(page, result, valveTag, pePinName,
                        new PointD(peX, bands.FieldDevY), true);
                    result.Ports["valve.pe"] = PinPoint(pePin, 0);
                    cableLanes.Add(peX);
                    cableCores.Add(peCore);
                    maxFieldX = Math.Max(maxFieldX, peX);
                }

                if (v.Cable != null)
                {
                    var coreMap = v.Cable.CoreMap ?? config.CoreMap;
                    string len = v.Cable.LengthMeters.HasValue
                        ? v.Cable.LengthMeters.Value.ToString(CultureInfo.InvariantCulture)
                        : null;
                    int wireCount = Math.Max(v.Cable.WireCount, cableLanes.Count);
                    PlaceCableSpan(page, result, v.Cable.Tag, v.Cable.Type, len, wireCount,
                        v.Cable.PartNumber, valveDesc + " 电缆", true, bands.CableY,
                        cableLanes.ToArray(), cableCores.ToArray(), coreMap);
                }

                int nextSlot = 1;
                if (v.Relay == null)
                {
                    string net0 = highSide ? v.DoNet : effectiveCommon;
                    string net1 = highSide ? effectiveCommon : v.DoNet;
                    PlaceCrossPageRef(page, result, crossNets, crossNetSet, "valve.do",
                        v.DoNet, new PointD(highSide ? x0 : x1, bands.RefTopY), true);
                    PlaceCrossPageRef(page, result, crossNets, crossNetSet, "valve.common",
                        effectiveCommon, new PointD(highSide ? x1 : x0, bands.RefTopY), true);
                    AddWireNumber(page, net0, new PointD(x0, (t0Up.Y + bands.RefTopY) / 2.0));
                    AddWireNumber(page, net1, new PointD(x1, (t1Up.Y + bands.RefTopY) / 2.0));
                }
                else
                {
                    var relay = v.Relay;
                    var coilPins = ResolvePins(relay.CoilPins, new[] { "A1", "A2" }, "Relay.CoilPins");
                    var contactPins = ResolvePins(relay.ContactPins,
                        relay.NormallyClosed ? new[] { "21", "22" } : new[] { "13", "14" }, "Relay.ContactPins");

                    var contact = relay.NormallyClosed
                        ? AddContactNC(page, relay.Tag.Trim(), new PointD(x0, bands.CabMidY), wrappedValveDesc, contactPins)
                        : AddContactNO(page, relay.Tag.Trim(), new PointD(x0, bands.CabMidY), wrappedValveDesc, contactPins);
                    PointD cUp, cDown;
                    PlaceVerticalTwoPin(contact, x0, bands.CabMidY, contactPins, out cUp, out cDown);
                    ArrangeLeftLabels(contact, -8, 4);
                    result.Functions.Add(contact);

                    PlaceCrossPageRef(page, result, crossNets, crossNetSet, "relay.feed",
                        relay.ValveFeedNet, new PointD(x0, bands.RefTopY), true);
                    PlaceCrossPageRef(page, result, crossNets, crossNetSet, "valve.common",
                        effectiveCommon, new PointD(x1, bands.RefTopY), true);
                    AddWireNumber(page, relay.ValveFeedNet, new PointD(x0, (cUp.Y + bands.RefTopY) / 2.0));
                    AddWireNumber(page, effectiveCommon, new PointD(x1, (t1Up.Y + bands.RefTopY) / 2.0));

                    double coilX = slotXs[1];
                    string wrappedCoilDesc = WrapFieldLabel(valveDesc + " 中继线圈", 36.0, 1.5, 3);
                    var coil = AddCoil(page, relay.Tag.Trim(), new PointD(coilX, bands.CabTopY),
                        wrappedCoilDesc, relay.PartNumber);
                    if (String.IsNullOrWhiteSpace(relay.PartNumber))
                        MarkPending(coil, valveDesc + " 中继线圈", new PointD(4, -4));
                    PointD kUp, kDown;
                    PlaceVerticalTwoPin(coil, coilX, bands.CabTopY, coilPins, out kUp, out kDown);
                    ArrangeLeftLabels(coil, -8, 4);
                    result.Functions.Add(coil);
                    result.Ports["relay.coil.0"] = kUp;
                    result.Ports["relay.coil.1"] = kDown;

                    string topCoilNet = highSide ? v.DoNet : relay.CoilCommonNet;
                    string botCoilNet = highSide ? relay.CoilCommonNet : v.DoNet;
                    PlaceCrossPageRef(page, result, crossNets, crossNetSet, "valve.do",
                        v.DoNet, new PointD(coilX, highSide ? bands.RefTopY : bands.CabMidY), highSide);
                    PlaceCrossPageRef(page, result, crossNets, crossNetSet, "relay.coil.common",
                        relay.CoilCommonNet, new PointD(coilX, highSide ? bands.CabMidY : bands.RefTopY), !highSide);
                    AddWireNumber(page, topCoilNet, new PointD(coilX, (kUp.Y + bands.RefTopY) / 2.0));
                    AddWireNumber(page, botCoilNet, new PointD(coilX, (kDown.Y + bands.CabMidY) / 2.0));
                    nextSlot = 2;
                }

                var sensors = c.FeedbackSensors ?? new SensorFeedbackEntry[0];
                var sharedCables = new Dictionary<string, Tuple<SensorFeedbackEntry, List<double>, List<string>>>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < sensors.Length; i++)
                {
                    var s = sensors[i];
                    double sMin, sMax;
                    var lanes = Draw3WireSensorSlot(page, result, pageStrips, crossNets, crossNetSet,
                        stripTag, slotXs[nextSlot + i], bands, new SensorSpec
                        {
                            DeviceTag = s.DeviceTag.Trim(),
                            Description = String.IsNullOrWhiteSpace(s.Description) ? "位置反馈 #" + (i + 1).ToString(CultureInfo.InvariantCulture) : s.Description.Trim(),
                            PartNumber = s.PartNumber,
                            Output = s.Output,
                            Magnetic = s.Magnetic,
                            NormallyClosed = s.NormallyClosed,
                            Variant = s.Variant,
                            DevicePins = ResolvePins(s.DevicePins, new[] { "1", "4", "3" }, "FeedbackSensor.DevicePins"),
                            NativePinIndices = ValidatePinPermutation(s.NativePinIndices, "FeedbackSensor.NativePinIndices"),
                            TerminalNumbers = s.TerminalNumbers.Select(t => t.Trim()).ToArray(),
                            PositiveNet = s.PositiveNet,
                            DiNet = s.DiNet,
                            ZeroNet = s.ZeroNet,
                            PortPrefix = "feedback." + i.ToString(CultureInfo.InvariantCulture)
                        }, out sMin, out sMax);
                    minFieldX = Math.Min(minFieldX, sMin);
                    maxFieldX = Math.Max(maxFieldX, sMax);

                    if (!String.IsNullOrWhiteSpace(s.CableTag))
                    {
                        string ct = s.CableTag.Trim();
                        Tuple<SensorFeedbackEntry, List<double>, List<string>> group;
                        if (!sharedCables.TryGetValue(ct, out group))
                        {
                            group = Tuple.Create(s, new List<double>(), new List<string>());
                            sharedCables[ct] = group;
                        }
                        group.Item2.AddRange(lanes);
                        if (s.CableCores != null && s.CableCores.Length == 3)
                            group.Item3.AddRange(s.CableCores.Select(x => x.Trim()));
                        else
                        {
                            int baseCore = group.Item3.Count;
                            for (int k = 0; k < 3; k++)
                                group.Item3.Add((baseCore + k + 1).ToString(CultureInfo.InvariantCulture));
                        }
                    }
                }

                foreach (var kv in sharedCables)
                {
                    var s = kv.Value.Item1;
                    var lanes = kv.Value.Item2.ToArray();
                    var cores = kv.Value.Item3.ToArray();
                    PlaceCableSpan(page, result, kv.Key, s.CableType, s.CableLength, lanes.Length,
                        s.CablePartNumber, null, true, bands.CableY, lanes, cores, config.CoreMap);
                }

                string boxCaption = String.IsNullOrWhiteSpace(c.StationName) ? valveDesc : c.StationName.Trim();
                PlaceFieldBox(page, config, minFieldX, bands.FieldBoxBottom, maxFieldX,
                    bands.FieldBoxTop, boxCaption, ref prevBoxRight);
                return result;
            }

            // =========================================================================
            // 3. Sensor cluster slice (1..N 3-wire sensors sharing +24V / 0V & cable)
            // =========================================================================

            private static CircuitBlockResult DrawSensorClusterSlice(Page page, FieldMechanismBatchConfig config,
                SensorClusterConfig c, int subStart, int subCount, bool isContinuation, double[] slotXs,
                VerticalBands bands, string defaultStripTag, Dictionary<string, List<Terminal>> pageStrips,
                List<string> crossNets, HashSet<string> crossNetSet, ref double prevBoxRight)
            {
                var result = new CircuitBlockResult();
                string stripTag = String.IsNullOrWhiteSpace(c.StripTag) ? defaultStripTag : c.StripTag.Trim();
                var allLanes = new List<double>();
                var sliceCores = new List<string>();
                double minFieldX = Double.MaxValue;
                double maxFieldX = Double.MinValue;

                for (int k = 0; k < subCount; k++)
                {
                    int idx = subStart + k;
                    var item = c.Sensors[idx];
                    double sMin, sMax;
                    var lanes = Draw3WireSensorSlot(page, result, pageStrips, crossNets, crossNetSet,
                        stripTag, slotXs[k], bands, new SensorSpec
                        {
                            DeviceTag = item.DeviceTag.Trim(),
                            Description = String.IsNullOrWhiteSpace(item.Description)
                                ? "检测传感器 #" + (idx + 1).ToString(CultureInfo.InvariantCulture)
                                : item.Description.Trim(),
                            PartNumber = item.PartNumber,
                            Output = item.Output,
                            Magnetic = item.Magnetic,
                            NormallyClosed = item.NormallyClosed,
                            Variant = item.Variant,
                            DevicePins = ResolvePins(item.DevicePins, new[] { "1", "4", "3" }, "SensorClusterItem.DevicePins"),
                            NativePinIndices = ValidatePinPermutation(item.NativePinIndices, "SensorClusterItem.NativePinIndices"),
                            TerminalNumbers = item.TerminalNumbers.Select(t => t.Trim()).ToArray(),
                            PositiveNet = c.PositiveNet,
                            DiNet = item.DiNet,
                            ZeroNet = c.ZeroNet,
                            PortPrefix = "sensor." + idx.ToString(CultureInfo.InvariantCulture)
                        }, out sMin, out sMax);
                    allLanes.AddRange(lanes);
                    minFieldX = Math.Min(minFieldX, sMin);
                    maxFieldX = Math.Max(maxFieldX, sMax);
                    for (int coreOffset = 0; coreOffset < 3; coreOffset++)
                    {
                        int globalCore = idx * 3 + coreOffset;
                        string cid = (c.CableCores != null && globalCore < c.CableCores.Length)
                            ? c.CableCores[globalCore].Trim()
                            : (globalCore + 1).ToString(CultureInfo.InvariantCulture);
                        sliceCores.Add(cid);
                    }
                }

                if (!String.IsNullOrWhiteSpace(c.CableTag))
                {
                    PlaceCableSpan(page, result, c.CableTag, c.CableType, c.CableLength,
                        c.Sensors.Length * 3, c.CablePartNumber,
                        String.IsNullOrWhiteSpace(c.ClusterName) ? null : c.ClusterName.Trim() + " 传感器电缆",
                        !isContinuation, bands.CableY, allLanes.ToArray(), sliceCores.ToArray(), config.CoreMap);
                }

                string caption = String.IsNullOrWhiteSpace(c.ClusterName) ? "现场检测传感器簇" : c.ClusterName.Trim();
                PlaceFieldBox(page, config, minFieldX, bands.FieldBoxBottom, maxFieldX,
                    bands.FieldBoxTop, caption, ref prevBoxRight);
                return result;
            }

            // =========================================================================
            // 4. Heater zone (FA1/2/3 + SSR K/S + strict PE bypass + R/DC + optional TC/PT100)
            // =========================================================================

            private static CircuitBlockResult DrawHeaterZone(Page page, FieldMechanismBatchConfig config,
                HeaterZoneConfig c, double[] slotXs, VerticalBands bands, string defaultStripTag,
                Dictionary<string, List<Terminal>> pageStrips, List<string> crossNets, HashSet<string> crossNetSet,
                ref double prevBoxRight)
            {
                var result = new CircuitBlockResult();
                string stripTag = String.IsNullOrWhiteSpace(c.StripTag) ? defaultStripTag : c.StripTag.Trim();
                int poles = c.BreakerPoles;
                int acCount = c.AcFeedNets.Length;
                string earthNet = c.EarthNet.Trim();
                string zoneLabel = String.IsNullOrWhiteSpace(c.ZoneName) ? "加热区" : c.ZoneName.Trim();
                string ssrDesc = String.IsNullOrWhiteSpace(c.SsrDescription) ? "固态继电器 SSR" : c.SsrDescription.Trim();
                string heaterDesc = String.IsNullOrWhiteSpace(c.HeaterDescription) ? zoneLabel + " 加热器" : c.HeaterDescription.Trim();
                var ssrCtrlPins = ResolvePins(c.SsrControlPins, new[] { "3+", "4-" }, "SsrControlPins");
                var ssrLoadPins = ResolveHeaterSsrLoadPins(c, acCount, ssrCtrlPins, "HeaterZone");
                string[] defaultHeaterPins = acCount == 3 ? new[] { "U", "V", "W", "PE" } : new[] { "1", "2", "PE" };
                var heaterPins = ResolvePins(c.HeaterPins, defaultHeaterPins, "HeaterPins");

                // Slot 0: Breaker + SSR load switching element + PE bypass + heater power
                double baseX = slotXs[0];
                string wrappedBreakerDesc = WrapFieldLabel(zoneLabel + " 加热保护", 34.0, 1.5, 3);
                var breaker = AddBreaker(page, c.BreakerTag.Trim(), new PointD(baseX, bands.CabTopY), poles,
                    c.BreakerPart, wrappedBreakerDesc, c.BreakerPins,
                    pendingArticle: String.IsNullOrWhiteSpace(c.BreakerPart));
                var brUps = DirectionPins(breaker, PinBase.Directions.Up, 2 * poles);
                var brDowns = DirectionPins(breaker, PinBase.Directions.Down, 2 * poles);
                if (brUps.Length != poles || brDowns.Length != poles)
                    throw new InvalidOperationException("Breaker symbol '" + c.BreakerTag + "' requires " + poles + " vertical pole pairs.");
                AlignPin(breaker, brUps[0], new PointD(baseX, bands.CabTopY + bands.Grid));
                for (int i = 0; i < poles; i++)
                {
                    breaker.Properties.FUNC_CONNECTIONDESIGNATION[brUps[i] + 1] = c.BreakerPins != null
                        ? c.BreakerPins[2 * i].Trim()
                        : (2 * i + 1).ToString(CultureInfo.InvariantCulture);
                    breaker.Properties.FUNC_CONNECTIONDESIGNATION[brDowns[i] + 1] = c.BreakerPins != null
                        ? c.BreakerPins[2 * i + 1].Trim()
                        : (2 * i + 2).ToString(CultureInfo.InvariantCulture);
                }
                ArrangeLeftLabels(breaker, -10, 4);
                result.Functions.Add(breaker);

                // Compute AC vertical lanes directly from native breaker pole X (respecting FA2 16 mm & FA3 8 mm pitches!)
                var acXs = new double[acCount];
                for (int i = 0; i < acCount; i++)
                {
                    if (i < poles)
                        acXs[i] = SnapNearest(PinPoint(breaker, brDowns[i]).X, bands.Grid);
                    else
                        acXs[i] = acXs[i - 1] + 12.0;
                }
                double peX = acXs[acCount - 1] + 12.0;

                // Top AC feeds (staggered tiers so multi-phase names never overlap)
                for (int i = 0; i < acCount; i++)
                {
                    double infeedY = bands.RefTopY - i * 2.0 * bands.Grid;
                    if (i < poles)
                    {
                        var pinIn = PinPoint(breaker, brUps[i]);
                        var pinOut = PinPoint(breaker, brDowns[i]);
                        result.Ports["breaker.in." + i.ToString(CultureInfo.InvariantCulture)] = pinIn;
                        result.Ports["breaker.out." + i.ToString(CultureInfo.InvariantCulture)] = pinOut;
                        if (infeedY <= pinIn.Y + bands.Grid)
                            infeedY = pinIn.Y + 2.0 * bands.Grid;
                    }
                    PlaceCrossPageRef(page, result, crossNets, crossNetSet,
                        "ac.feed." + i.ToString(CultureInfo.InvariantCulture),
                        c.AcFeedNets[i], new PointD(acXs[i], infeedY), true);
                    double wireMidY = i < poles
                        ? (infeedY + PinPoint(breaker, brUps[i]).Y) / 2.0
                        : (infeedY + bands.TermY) / 2.0;
                    AddWireNumber(page, c.AcFeedNets[i], new PointD(acXs[i], wireMidY));
                }

                // SSR load switching element(s) (IEC_symbol:S, main = false, SAME SsrTag):
                // Single-phase (acCount == 2) switches live phase 0 (or 2 phases if 4 pins supplied);
                // Three-phase (acCount == 3) switches ALL 3 phases (L1, L2, L3) so no phase stays permanently live!
                int ssrPoleCount = Math.Min(acCount, ssrLoadPins.Length / 2);
                string wrappedSsrDesc = WrapFieldLabel(ssrDesc, 34.0, 1.5, 3);
                for (int sp = 0; sp < ssrPoleCount; sp++)
                {
                    var polePins = new[] { ssrLoadPins[2 * sp], ssrLoadPins[2 * sp + 1] };
                    var ssrLoad = AddContactNO(page, c.SsrTag.Trim(), new PointD(acXs[sp], bands.CabMidY),
                        sp == 0 ? wrappedSsrDesc : null, polePins);
                    PointD ssrLoadUp, ssrLoadDown;
                    PlaceVerticalTwoPin(ssrLoad, acXs[sp], bands.CabMidY, polePins, out ssrLoadUp, out ssrLoadDown);
                    if (sp == 0)
                    {
                        ArrangeLeftLabels(ssrLoad, -8, 4);
                        result.Ports["ssr.load.0"] = ssrLoadUp;
                        result.Ports["ssr.load.1"] = ssrLoadDown;
                    }
                    else
                    {
                        if (!ssrLoad.UseLocalPropertyPlacements) ssrLoad.SwitchLocalPropertyPlacements(true);
                        foreach (var propLbl in ssrLoad.PropertyPlacements)
                        {
                            if (propLbl.DisplayedProperty.AsInt != 20022)
                                propLbl.IsVisible = false;
                        }
                    }
                    result.Ports["ssr.load.phase" + sp.ToString(CultureInfo.InvariantCulture) + ".in"] = ssrLoadUp;
                    result.Ports["ssr.load.phase" + sp.ToString(CultureInfo.InvariantCulture) + ".out"] = ssrLoadDown;
                    result.Functions.Add(ssrLoad);
                }

                // CRITICAL ELECTRICAL RULE: PE bypasses breaker & SSR directly to PE terminal and heater PE pin!
                PlaceCrossPageRef(page, result, crossNets, crossNetSet, "earth.ref",
                    earthNet, new PointD(peX, bands.RefTopY), true);
                AddWireNumber(page, earthNet, new PointD(peX, bands.CabTopY), "GNYE");

                // Unified terminal row: AC conductors + PE terminal
                var allHeaterLaneXs = new double[acCount + 1];
                var termDowns = new PointD[acCount + 1];
                for (int i = 0; i < acCount; i++)
                {
                    allHeaterLaneXs[i] = acXs[i];
                    TerminalKind tKind = IsNeutralNet(c.AcFeedNets[i]) ? TerminalKind.Neutral : TerminalKind.FeedThrough;
                    PointD tu, td;
                    PlaceGridTerminal(page, result, pageStrips, stripTag, c.Terminals[i].Trim(),
                        acXs[i], bands.TermY, tKind, heaterDesc + " " + c.AcFeedNets[i].Trim(), out tu, out td);
                    termDowns[i] = td;
                    result.Ports["terminal.ac." + i.ToString(CultureInfo.InvariantCulture)] = tu;
                }
                allHeaterLaneXs[acCount] = peX;
                PointD peTermUp, peTermDown;
                PlaceGridTerminal(page, result, pageStrips, stripTag, c.Terminals[acCount].Trim(),
                    peX, bands.TermY, TerminalKind.ProtectiveEarth, heaterDesc + " PE", out peTermUp, out peTermDown);
                termDowns[acCount] = peTermDown;
                result.Ports["terminal.pe"] = peTermUp;

                // Heater power cable spanning all AC lanes + PE
                PlaceCableSpan(page, result, c.CableTag, c.CableType, c.CableLength, acCount + 1,
                    c.CablePartNumber, heaterDesc + " 动力电缆", true, bands.CableY,
                    allHeaterLaneXs, c.CableCores, config.CoreMap);

                // Field heater element inside +f01 LocationBox
                string wrappedHeaterDesc = WrapFieldLabel(heaterDesc, 34.0, 1.5, 3);
                if (acCount == 2)
                {
                    // Native 2-pin IEC heating resistor R (main = true) + PE boundary pin (main = false, SAME HeaterTag)
                    var heater = PlaceDevice(page, c.HeaterTag.Trim(), "IEC_symbol", "R", 0,
                        new PointD(acXs[0], bands.FieldDevY), wrappedHeaterDesc, c.HeaterPart,
                        new[] { heaterPins[0], heaterPins[1] }, main: true);
                    if (String.IsNullOrWhiteSpace(c.HeaterPart))
                        MarkPending(heater, heaterDesc, new PointD(4, -4));
                    var hUps = DirectionPins(heater, PinBase.Directions.Up, 2);
                    var hDowns = DirectionPins(heater, PinBase.Directions.Down, 2);
                    if (hUps.Length == 1 && hDowns.Length == 1)
                    {
                        PointD hUp, hDown;
                        PlaceVerticalTwoPin(heater, acXs[0], bands.FieldDevY, new[] { heaterPins[0], heaterPins[1] },
                            out hUp, out hDown);
                        var turnA = new PointD(acXs[0], bands.FieldTurnY);
                        var turnB = new PointD(acXs[1], bands.FieldTurnY);
                        PlaceCorner(page, hDown, turnA, turnB);
                        PlaceCorner(page, turnA, turnB, termDowns[1]);
                        result.Ports["heater.pin0"] = hUp;
                        result.Ports["heater.pin1"] = hDown;
                    }
                    else
                    {
                        // Horizontal R fallback: pin 0 left -> acXs[0], pin 1 right -> acXs[1]
                        var p0 = PinPoint(heater, 0);
                        var p1 = PinPoint(heater, 1);
                        if (Math.Abs(p0.X - acXs[0]) > Tolerance)
                            PlaceCorner(page, p0, new PointD(acXs[0], p0.Y), termDowns[0]);
                        if (Math.Abs(p1.X - acXs[1]) > Tolerance)
                            PlaceCorner(page, p1, new PointD(acXs[1], p1.Y), termDowns[1]);
                        result.Ports["heater.pin0"] = p0;
                        result.Ports["heater.pin1"] = p1;
                    }
                    ArrangeLeftLabels(heater, -8, 4);
                    result.Functions.Add(heater);

                    var pePin = PlaceDeviceBoundaryPin(page, result, c.HeaterTag.Trim(), heaterPins[2],
                        new PointD(peX, bands.FieldDevY), true);
                    result.Ports["heater.pe"] = PinPoint(pePin, 0);
                }
                else
                {
                    // Three-phase heater bank: boxed device (main = true) + 4 upward DCP pins (U, V, W, PE)
                    double hbBottom = bands.FieldDevY - 8.0;
                    double hbTop = bands.FieldDevY + 8.0;
                    var heaterBox = AddDeviceBox(page, c.HeaterTag.Trim(),
                        new PointD(acXs[0] - 4.0, hbBottom), new PointD(peX + 4.0, hbTop),
                        wrappedHeaterDesc, c.HeaterPart);
                    if (String.IsNullOrWhiteSpace(c.HeaterPart))
                        MarkPending(heaterBox, heaterDesc, new PointD(2, -4));
                    ArrangeLeftLabels(heaterBox, -8, 4);
                    result.Functions.Add(heaterBox);
                    for (int i = 0; i < acCount; i++)
                    {
                        var hp = PlaceDeviceBoundaryPin(page, result, c.HeaterTag.Trim(), heaterPins[i],
                            new PointD(acXs[i], hbTop), true);
                        result.Ports["heater.pin" + i.ToString(CultureInfo.InvariantCulture)] = PinPoint(hp, 0);
                    }
                    var pePin = PlaceDeviceBoundaryPin(page, result, c.HeaterTag.Trim(), heaterPins[acCount],
                        new PointD(peX, hbTop), true);
                    result.Ports["heater.pe"] = PinPoint(pePin, 0);
                }

                // Slot 1: SSR Control Input Coil (IEC_symbol:K, main = true, carries SsrPart!)
                double ssrCtrlX = slotXs[1];
                var ssrCoil = AddCoil(page, c.SsrTag.Trim(), new PointD(ssrCtrlX, bands.CabTopY),
                    wrappedSsrDesc, c.SsrPart);
                if (String.IsNullOrWhiteSpace(c.SsrPart))
                    MarkPending(ssrCoil, ssrDesc, new PointD(4, -4));
                PointD kUp, kDown;
                PlaceVerticalTwoPin(ssrCoil, ssrCtrlX, bands.CabTopY, ssrCtrlPins, out kUp, out kDown);
                ArrangeLeftLabels(ssrCoil, -8, 4);
                result.Functions.Add(ssrCoil);
                PlaceCrossPageRef(page, result, crossNets, crossNetSet, "ssr.ctrl.do",
                    c.ControlDoNet, new PointD(ssrCtrlX, bands.RefTopY), true);
                PlaceCrossPageRef(page, result, crossNets, crossNetSet, "ssr.ctrl.return",
                    c.ControlReturnNet, new PointD(ssrCtrlX, bands.CabMidY), false);
                AddWireNumber(page, c.ControlDoNet, new PointD(ssrCtrlX, (kUp.Y + bands.RefTopY) / 2.0));
                AddWireNumber(page, c.ControlReturnNet, new PointD(ssrCtrlX, (kDown.Y + bands.CabMidY) / 2.0));

                double minFieldX = acXs[0];
                double maxFieldX = peX;

                // Optional Slot 2: Temperature Sensor (TC 2-wire or PT100 3-wire + SH shield)
                if (!String.IsNullOrWhiteSpace(c.TempSensorTag))
                {
                    string tempTag = c.TempSensorTag.Trim();
                    bool isPt100 = String.Equals(c.TempSensorKind.Trim(), "PT100", StringComparison.OrdinalIgnoreCase);
                    int sigCount = isPt100 ? 3 : 2;
                    string[] defaultTempPins = isPt100 ? new[] { "A", "B", "b" } : new[] { "+", "-" };
                    var tempPins = ResolvePins(c.TempSensorPins, defaultTempPins, "TempSensorPins");
                    string tempDesc = String.IsNullOrWhiteSpace(c.TempSensorDescription)
                        ? (isPt100 ? zoneLabel + " PT100 测温" : zoneLabel + " 热电偶测温")
                        : c.TempSensorDescription.Trim();
                    string shieldTerm = String.IsNullOrWhiteSpace(c.TempShieldTerminal) ? "SH" : c.TempShieldTerminal.Trim();

                    double sx = slotXs[2];
                    double[] sigXs = isPt100
                        ? new[] { sx - 8.0, sx, sx + 8.0 }
                        : new[] { sx - 8.0, sx };
                    double shX = sigXs[sigCount - 1] + 12.0;

                    double tbBottom = bands.FieldDevY - 8.0;
                    double tbTop = bands.FieldDevY + 8.0;
                    var tempBox = AddDeviceBox(page, tempTag,
                        new PointD(sigXs[0] - 4.0, tbBottom), new PointD(sigXs[sigCount - 1] + 4.0, tbTop),
                        WrapFieldLabel(tempDesc, 34.0, 1.5, 3), c.TempSensorPart);
                    if (String.IsNullOrWhiteSpace(c.TempSensorPart))
                        MarkPending(tempBox, tempDesc, new PointD(2, -4));
                    ArrangeLeftLabels(tempBox, -8, 4);
                    result.Functions.Add(tempBox);
                    AddZoneLabel(page, isPt100 ? "PT100 (3W)" : "TC", new PointD(sigXs[0] - 2.0, tbBottom + 4.0), 1.4);

                    if (isPt100)
                    {
                        // IEC 60751 3-wire PT100 compensation bridge between B (lane 1) and b (lane 2)
                        double bridgeY = tbTop - 4.0;
                        EplanApiToolkit.DashedLineC(page, new PointD(sigXs[1], tbTop), new PointD(sigXs[1], bridgeY), 7, 0.18, 2.0, 0.8);
                        EplanApiToolkit.DashedLineC(page, new PointD(sigXs[2], tbTop), new PointD(sigXs[2], bridgeY), 7, 0.18, 2.0, 0.8);
                        EplanApiToolkit.DashedLineC(page, new PointD(sigXs[1], bridgeY), new PointD(sigXs[2], bridgeY), 7, 0.18, 2.0, 0.8);
                    }

                    for (int i = 0; i < sigCount; i++)
                    {
                        var tp = PlaceDeviceBoundaryPin(page, result, tempTag, tempPins[i], new PointD(sigXs[i], tbTop), true);
                        result.Ports["temp.pin." + i.ToString(CultureInfo.InvariantCulture)] = PinPoint(tp, 0);

                        PointD tu, td;
                        PlaceGridTerminal(page, result, pageStrips, stripTag, c.TempTerminals[i].Trim(),
                            sigXs[i], bands.TermY, TerminalKind.FeedThrough, tempDesc + " " + tempPins[i], out tu, out td);
                        PlaceCrossPageRef(page, result, crossNets, crossNetSet,
                            "temp.sig." + i.ToString(CultureInfo.InvariantCulture),
                            c.TempSignalNets[i], new PointD(sigXs[i], bands.RefTopY), true);
                        AddWireNumber(page, c.TempSignalNets[i], new PointD(sigXs[i], (tu.Y + bands.RefTopY) / 2.0));
                    }

                    // Single-ended shield terminal SH (PE/FE grounding at cabinet per IEC 61000-5-2)
                    PointD shUp, shDown;
                    var shTerminal = PlaceGridTerminal(page, result, pageStrips, stripTag, shieldTerm,
                        shX, bands.TermY, TerminalKind.ProtectiveEarth, tempDesc + " 屏蔽接地", out shUp, out shDown);
                    SetShieldPinPotentialSafe(shTerminal, PinBase.Directions.Down);
                    result.Ports["temp.shield.terminal"] = shUp;

                    PlaceCrossPageRef(page, result, crossNets, crossNetSet, "temp.shield.earth",
                        earthNet, new PointD(shX, bands.RefTopY), true);
                    AddWireNumber(page, earthNet, new PointD(shX, (shUp.Y + bands.RefTopY) / 2.0), "GNYE");

                    // Dashed shield screen around signal wires draining to SH terminal
                    double scrLeft = sigXs[0] - 3.0;
                    double scrRight = sigXs[sigCount - 1] + 3.0;
                    EplanApiToolkit.DashedRectC(page, new PointD(scrLeft, bands.ShieldY - 2.0),
                        new PointD(scrRight, bands.ShieldY + 2.0), 4, 0.18, 2.0, 1.2);
                    EplanApiToolkit.DashedLineC(page, new PointD(scrRight, bands.ShieldY),
                        new PointD(shX, bands.ShieldY), 4, 0.18, 2.0, 1.2);
                    EplanApiToolkit.DashedLineC(page, new PointD(shX, bands.ShieldY), shDown, 4, 0.18, 2.0, 1.2);
                    AddZoneLabel(page, shieldTerm, new PointD(shX + 1.5, bands.ShieldY + 2.0), 1.4);

                    if (!String.IsNullOrWhiteSpace(c.TempCableTag))
                    {
                        PlaceCableSpan(page, result, c.TempCableTag, c.TempCableType, c.TempCableLength, sigCount,
                            c.TempCablePart, tempDesc + " 屏蔽测温电缆", true, bands.CableY,
                            sigXs, c.TempCableCores, config.CoreMap);
                    }

                    maxFieldX = Math.Max(maxFieldX, sigXs[sigCount - 1] + 4.0);
                }

                PlaceFieldBox(page, config, minFieldX, bands.FieldBoxBottom, maxFieldX,
                    bands.FieldBoxTop, zoneLabel, ref prevBoxRight);
                return result;
            }

            private static void SetTextColor(G.Text text, short colorId)
            {
                if (text == null) return;
                var p = text.Pen;
                text.Pen = new G.Pen(colorId, p.StyleId, 1.0, p.Width, p.LineEndType);
            }

            private static string[] BuildAutoSparseNoteLines(FieldMechanismBatchConfig config,
                FieldMechanismPagePlan plan, string defaultStripTag, out string title)
            {
                title = plan.Title + " 配电说明";
                var bullets = new List<string>();
                for (int k = 0; k < plan.EntryIndices.Length; k++)
                {
                    var entry = config.Entries[plan.EntryIndices[k]];
                    switch (entry.Kind)
                    {
                        case FieldMechanismKind.DoubleCoilCylinder:
                            {
                                var c = entry.DoubleCoilCylinder;
                                string name = String.IsNullOrWhiteSpace(c.StationName) ? VisibleTag(c.ValveTag) : c.StationName.Trim();
                                string commonText = ResolveValveReturnNet(c.CommonNet, c.NeutralNet) ?? "";
                                string supplySuffix = String.IsNullOrWhiteSpace(c.SupplyKind) ? "" : " [" + c.SupplyKind.Trim() + "]";
                                string peSuffix = c.IncludePe ? " + " + (String.IsNullOrWhiteSpace(c.EarthNet) ? "PE" : c.EarthNet.Trim()) : "";
                                bullets.Add(name + " (" + VisibleTag(c.ValveTag) + ")" + supplySuffix + ": " +
                                    c.ExtendDoNet.Trim() + " / " + c.RetractDoNet.Trim() + "，公共端 " + commonText + peSuffix);
                                string len = String.IsNullOrWhiteSpace(c.CableLength) ? "" : " (" + c.CableLength.Trim() + ")";
                                bullets.Add("阀电缆 " + VisibleTag(c.CableTag) + ": " + c.CableType.Trim() + len);
                            }
                            break;
                        case FieldMechanismKind.SingleCoilValve:
                            {
                                var c = entry.SingleCoilValve;
                                var v = c.Valve;
                                string name = String.IsNullOrWhiteSpace(c.StationName) ? VisibleTag(v.DeviceTag) : c.StationName.Trim();
                                string commonText = ResolveValveReturnNet(v.CommonNet, c.NeutralNet) ?? "";
                                string supplySuffix = String.IsNullOrWhiteSpace(c.SupplyKind) ? "" : " [" + c.SupplyKind.Trim() + "]";
                                string peSuffix = c.IncludePe ? " + " + (String.IsNullOrWhiteSpace(c.EarthNet) ? "PE" : c.EarthNet.Trim()) : "";
                                string relayPart = v.Relay != null ? "，中继 " + VisibleTag(v.Relay.Tag) : "";
                                bullets.Add(name + " (" + VisibleTag(v.DeviceTag) + ")" + supplySuffix + ": " +
                                    v.DoNet.Trim() + " / " + commonText + peSuffix + relayPart);
                                if (v.Cable != null)
                                {
                                    string len = v.Cable.LengthMeters.HasValue
                                        ? " (" + v.Cable.LengthMeters.Value.ToString("0.#", CultureInfo.InvariantCulture) + " m)"
                                        : "";
                                    bullets.Add("阀电缆 " + VisibleTag(v.Cable.Tag) + ": " + v.Cable.Type.Trim() + len);
                                }
                            }
                            break;
                        case FieldMechanismKind.SensorCluster:
                            {
                                var c = entry.SensorCluster;
                                string name = String.IsNullOrWhiteSpace(c.ClusterName) ? "现场传感器簇" : c.ClusterName.Trim();
                                bullets.Add(name + " (" + plan.SubCount[k].ToString(CultureInfo.InvariantCulture) +
                                    " 路检测): 供电 " + c.PositiveNet.Trim() + " / " + c.ZeroNet.Trim());
                                if (!String.IsNullOrWhiteSpace(c.CableTag))
                                {
                                    string len = String.IsNullOrWhiteSpace(c.CableLength) ? "" : " (" + c.CableLength.Trim() + ")";
                                    bullets.Add("传感电缆 " + VisibleTag(c.CableTag) + ": " + c.CableType.Trim() + len);
                                }
                            }
                            break;
                        case FieldMechanismKind.HeaterZone:
                            {
                                var c = entry.HeaterZone;
                                string name = String.IsNullOrWhiteSpace(c.ZoneName) ? VisibleTag(c.HeaterTag) : c.ZoneName.Trim();
                                bullets.Add(name + " (" + VisibleTag(c.HeaterTag) + "): " +
                                    String.Join("/", c.AcFeedNets.Select(n => n.Trim()).ToArray()) + " + " +
                                    c.EarthNet.Trim() + " 直通保护接地，SSR " + VisibleTag(c.SsrTag));
                                string len = String.IsNullOrWhiteSpace(c.CableLength) ? "" : " (" + c.CableLength.Trim() + ")";
                                bullets.Add("加热电缆 " + VisibleTag(c.CableTag) + ": " + c.CableType.Trim() + len);
                            }
                            break;
                    }
                }
                if (!String.IsNullOrWhiteSpace(defaultStripTag))
                    bullets.Add("本页端子排: " + VisibleTag(defaultStripTag) + "，按图纸线号与端子序号就近接线。");
                return bullets.ToArray();
            }

            private static bool HasExplicitNoteLines(FieldMechanismBatchConfig config)
            {
                return config != null && config.NoteLines != null &&
                    config.NoteLines.Any(l => !String.IsNullOrWhiteSpace(l));
            }

            private static void DrawDensePageHorizontalNoteBand(Page page, FieldMechanismBatchConfig config,
                FieldMechanismPagePlan plan, VerticalBands bands)
            {
                if (!HasExplicitNoteLines(config)) return;
                var cleaned = config.NoteLines
                    .Where(l => !String.IsNullOrWhiteSpace(l))
                    .Select(l => l.Trim())
                    .ToArray();
                if (cleaned.Length == 0) return;

                double bandBottom = config.BottomLeft.Y + 2.0;
                double bandTop = bands.FieldBoxBottom - 2.0;
                if (bandTop - bandBottom < 9.0) return;

                double bandLeft = config.BottomLeft.X + bands.Grid;
                double bandRight = config.TopRight.X - bands.Grid;
                if (bandRight - bandLeft < 80.0) return;

                var border = new G.Rectangle();
                border.Create(page);
                border.SetArea(new PointD(bandLeft, bandBottom), new PointD(bandRight, bandTop));
                border.Pen = new G.Pen(0, 0, 1.0, 0.25, border.Pen.LineEndType);

                var formattedBullets = cleaned.Select(b =>
                    (b.StartsWith("·", StringComparison.Ordinal) || b.StartsWith("-", StringComparison.Ordinal))
                        ? b : "· " + b).ToArray();

                double bandH = bandTop - bandBottom;
                if (bandH >= 13.0)
                {
                    if (formattedBullets.Length == 1)
                    {
                        var row = AddZoneLabel(page, formattedBullets[0],
                            new PointD(bandLeft + 4.0, (bandBottom + bandTop) / 2.0), 1.45);
                        row.Justification = G.TextBase.JustificationType.MiddleLeft;
                        SetTextColor(row, 5);
                    }
                    else if (formattedBullets.Length == 2)
                    {
                        var row1 = AddZoneLabel(page, formattedBullets[0],
                            new PointD(bandLeft + 4.0, bandTop - 3.0), 1.45);
                        row1.Justification = G.TextBase.JustificationType.TopLeft;
                        SetTextColor(row1, 5);
                        var row2 = AddZoneLabel(page, formattedBullets[1],
                            new PointD(bandLeft + 4.0, bandTop - 9.0), 1.45);
                        row2.Justification = G.TextBase.JustificationType.TopLeft;
                        SetTextColor(row2, 5);
                    }
                    else
                    {
                        int split = (formattedBullets.Length + 1) / 2;
                        var row1 = AddZoneLabel(page, String.Join("    ", formattedBullets.Take(split).ToArray()),
                            new PointD(bandLeft + 4.0, bandTop - 3.0), 1.4);
                        row1.Justification = G.TextBase.JustificationType.TopLeft;
                        SetTextColor(row1, 5);
                        var row2 = AddZoneLabel(page, String.Join("    ", formattedBullets.Skip(split).ToArray()),
                            new PointD(bandLeft + 4.0, bandTop - 9.0), 1.4);
                        row2.Justification = G.TextBase.JustificationType.TopLeft;
                        SetTextColor(row2, 5);
                    }
                }
                else
                {
                    string single = String.Join("    ", formattedBullets);
                    var row = AddZoneLabel(page, single, new PointD(bandLeft + 4.0, (bandBottom + bandTop) / 2.0), 1.4);
                    row.Justification = G.TextBase.JustificationType.MiddleLeft;
                    SetTextColor(row, 5);
                }
            }

            private static void DrawSparsePageNoteBox(Page page, FieldMechanismBatchConfig config,
                FieldMechanismPagePlan plan, VerticalBands bands, string defaultStripTag)
            {
                if (plan.SlotXs == null || plan.SlotXs.Length == 0) return;
                if (plan.TotalColumns > 2)
                {
                    DrawDensePageHorizontalNoteBand(page, config, plan, bands);
                    return;
                }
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
                        title = plan.Title + " 配电说明";
                        bullets = cleaned;
                    }
                }
                else
                {
                    bullets = BuildAutoSparseNoteLines(config, plan, defaultStripTag, out title);
                }
                if (bullets.Length == 0) return;

                double contentRight = plan.SlotXs.Max() + 26.0;
                double noteLeft = Math.Max(contentRight + 14.0, (config.BottomLeft.X + config.TopRight.X) / 2.0 - 4.0);
                double noteRight = config.TopRight.X - 6.0;
                if (noteRight - noteLeft < 100.0) return;

                double noteInnerW = Math.Max(40.0, (noteRight - noteLeft) - 10.0);
                var wrappedBullets = new List<string>();
                for (int i = 0; i < bullets.Length; i++)
                {
                    string rawLine = bullets[i];
                    if (!rawLine.StartsWith("·", StringComparison.Ordinal) && !rawLine.StartsWith("-", StringComparison.Ordinal))
                        rawLine = "· " + rawLine;
                    string wrapped = WrapFieldLabel(rawLine, noteInnerW, 1.55, 3);
                    foreach (string sub in wrapped.Split('\n'))
                    {
                        if (!String.IsNullOrWhiteSpace(sub))
                            wrappedBullets.Add(sub.Trim());
                    }
                }
                if (wrappedBullets.Count == 0) return;

                double lineStep = 8.5;
                double boxHeight = Math.Max(48.0, 15.0 + wrappedBullets.Count * lineStep);
                double centerY = (bands.TermY + bands.FieldBoxTop) / 2.0 + 16.0;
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

                double titleH = FitFieldLabelHeight(title, noteInnerW, 1.9, 1.3);
                var titleLabel = AddZoneLabel(page, title, new PointD(noteLeft + 5.0, noteTop - 4.0), titleH);
                titleLabel.Justification = G.TextBase.JustificationType.TopLeft;
                SetTextColor(titleLabel, 5);

                for (int i = 0; i < wrappedBullets.Count; i++)
                {
                    double y = noteTop - 13.0 - i * lineStep;
                    if (y < noteBottom + 4.0) break;
                    string line = wrappedBullets[i];
                    double rowH = FitFieldLabelHeight(line, noteInnerW, 1.55, 1.15);
                    var rowLabel = AddZoneLabel(page, line, new PointD(noteLeft + 5.0, y), rowH);
                    rowLabel.Justification = G.TextBase.JustificationType.TopLeft;
                    SetTextColor(rowLabel, 5);
                }
            }

            // =========================================================================
            // Top-level multi-page orchestrator
            // =========================================================================

            internal static FieldMechanismBatchResult BuildPages(Project project, FieldMechanismBatchConfig config)
            {
                if (project == null) throw new ArgumentNullException("project");
                var plans = PlanPagination(config);
                if (config.CoreMap == null)
                    config.CoreMap = new EplanApiToolkit.CableCoreMap();

                var bands = ComputeVerticalBands(config.BottomLeft, config.TopRight, config.GridMm);
                var pages = new List<Page>();
                var blocks = new List<CircuitBlockResult>();
                var strips = new List<TerminalStrip>();
                var crossNets = new List<string>();
                var crossNetSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int p = 0; p < plans.Length; p++)
                {
                    var plan = plans[p];
                    var pageBands = bands;
                    if (plan.TotalColumns > 2 && HasExplicitNoteLines(config) &&
                        bands.FieldTurnY - config.BottomLeft.Y >= 24.0)
                    {
                        double reservedFieldBottom = SnapUp(config.BottomLeft.Y + 18.0, bands.Grid);
                        if (reservedFieldBottom <= bands.FieldTurnY - 6.0)
                        {
                            pageBands = new VerticalBands
                            {
                                Grid = bands.Grid,
                                RefTopY = bands.RefTopY,
                                CabTopY = bands.CabTopY,
                                CabMidY = bands.CabMidY,
                                TermY = bands.TermY,
                                ShieldY = bands.ShieldY,
                                CableY = bands.CableY,
                                FieldBoxTop = bands.FieldBoxTop,
                                FieldDevY = bands.FieldDevY,
                                FieldTurnY = bands.FieldTurnY,
                                FieldBoxBottom = reservedFieldBottom
                            };
                        }
                    }
                    string counter = plan.PageNumber.ToString(CultureInfo.InvariantCulture);
                    var page = CreatePage(project, config.Plant, config.Location, counter, plan.Title, frame: config.Frame);
                    pages.Add(page);

                    string defaultStripTag = ResolvePageStripTag(config, plan.PageNumber, p);
                    var pageStrips = new Dictionary<string, List<Terminal>>(StringComparer.OrdinalIgnoreCase);
                    int slotCursor = 0;
                    double prevBoxRight = Double.NegativeInfinity;

                    for (int k = 0; k < plan.EntryIndices.Length; k++)
                    {
                        int entryIndex = plan.EntryIndices[k];
                        int slotCount = plan.ColumnSlots[k];
                        var entry = config.Entries[entryIndex];
                        var sliceXs = new double[slotCount];
                        Array.Copy(plan.SlotXs, slotCursor, sliceXs, 0, slotCount);
                        slotCursor += slotCount;

                        CircuitBlockResult block;
                        switch (entry.Kind)
                        {
                            case FieldMechanismKind.DoubleCoilCylinder:
                                block = DrawDoubleCoilCylinder(page, config, entry.DoubleCoilCylinder, entryIndex,
                                    sliceXs, pageBands, defaultStripTag, pageStrips, crossNets, crossNetSet, ref prevBoxRight);
                                break;
                            case FieldMechanismKind.SingleCoilValve:
                                block = DrawSingleCoilValve(page, config, entry.SingleCoilValve, entryIndex,
                                    sliceXs, pageBands, defaultStripTag, pageStrips, crossNets, crossNetSet, ref prevBoxRight);
                                break;
                            case FieldMechanismKind.SensorCluster:
                                block = DrawSensorClusterSlice(page, config, entry.SensorCluster,
                                    plan.SubStart[k], plan.SubCount[k], plan.IsClusterContinuation[k],
                                    sliceXs, pageBands, defaultStripTag, pageStrips, crossNets, crossNetSet, ref prevBoxRight);
                                break;
                            case FieldMechanismKind.HeaterZone:
                                block = DrawHeaterZone(page, config, entry.HeaterZone,
                                    sliceXs, pageBands, defaultStripTag, pageStrips, crossNets, crossNetSet, ref prevBoxRight);
                                break;
                            default:
                                throw new ArgumentOutOfRangeException("Kind");
                        }
                        blocks.Add(block);
                    }

                    foreach (var kv in pageStrips)
                    {
                        if (kv.Value.Count == 0) continue;
                        var strip = FinalizeTerminalStrip(page, kv.Key, kv.Value,
                            config.FeedTerminalPart, config.NeutralTerminalPart, config.EarthTerminalPart,
                            plan.Title + "端子排");
                        if (strip != null) strips.Add(strip);
                    }

                    DrawSparsePageNoteBox(page, config, plan, pageBands, defaultStripTag);
                }

                return new FieldMechanismBatchResult
                {
                    Pages = pages.ToArray(),
                    Blocks = blocks.ToArray(),
                    PagePlans = plans,
                    TerminalStrips = strips.ToArray(),
                    CrossPageNetNames = crossNets.ToArray()
                };
            }
        }
    }
}
