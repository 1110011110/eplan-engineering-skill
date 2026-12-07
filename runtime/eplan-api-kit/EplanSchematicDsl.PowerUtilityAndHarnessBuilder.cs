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
        // =========================================================================
        // 1. Multi-PSU 24V DC Power Tree & 3-Level Numbering Types
        // =========================================================================

        public sealed class Power24VSubBranchSpec
        {
            public int SubNumber;
            public string ReturnTerminal;
            public string PositiveTerminal;
            public string Destination;
            public bool Spare;
            public int PositiveTargets = 1;
            public int ReturnTargets = 1;
        }

        public sealed class Power24VSubDistributionSpec
        {
            public int ParentBranchNumber;
            public int PageNumber;
            public string TargetLocation;
            public string SubStripTag;
            public string SubPageTitle;
            public Power24VSubBranchSpec[] SubBranches;
            public string FeedTerminalPart;
            public string StripDescription;
            public string PositiveColor = "BU";
            public string ReturnColor = "BU";
            public string Note;
        }

        public sealed class Power24VSupplyUnitConfig
        {
            public int PageNumber;
            public string Location;
            public string Title;
            public int Group;
            // Optional global DC net prefix (e.g. "=P1+c02-" or "C02_"). When omitted and multiple cabinets
            // share the same Group, subsequent cabinets are auto-qualified to prevent global net shorts.
            public string NetPrefix;
            public Power24VCombConfig Comb;
            public string FeedTerminalPart;
            public string NeutralTerminalPart;
            public string EarthTerminalPart;
            public string StripDescription;
            public Power24VSubDistributionSpec[] SubDistributions;
        }

        public sealed class Power24VTreeConfig
        {
            public string Plant;
            public string Frame;
            public int StartPageNumber = 20;
            public PointD BottomLeft;
            public PointD TopRight;
            public double GridMm = 4;
            public Power24VSupplyUnitConfig[] Supplies;
        }

        public sealed class Power24VTreeResult
        {
            public Page[] Pages;
            public CircuitBlockResult[] Blocks;
            public TerminalStrip[] TerminalStrips;
            public string[] AllocatedDesignations;
        }

        // =========================================================================
        // 2. Cabinet Auxiliary / Utility 220V/230V Page Types
        // =========================================================================

        public sealed class CabinetUtilityConfig
        {
            public PointD BottomLeft;
            public PointD TopRight;
            public double GridMm = 4;
            public string IncomingPhaseNet = "1L1";
            public string IncomingNeutralNet = "N";
            public string EarthNet = "PE";
            public string MainBreakerTag;
            public string MainBreakerPart;
            public int MainBreakerPoles = 2;
            public string[] MainBreakerPins;
            public string MainBreakerDescription = "辅助总断路器";
            public string StripTag;
            public string StripDescription = "柜内辅助端子排";
            public string FeedTerminalPart;
            public string NeutralTerminalPart;
            public string EarthTerminalPart;
            public FunctionDefinition NeutralFunctionDefinition;
            public FunctionDefinition EarthFunctionDefinition;

            // Optional Control Transformer
            public bool HasTransformer;
            public string TransformerTag;
            public string TransformerPart;
            public string TransformerDescription = "控制变压器";
            public string[] PrimaryPins;
            public string[] SecondaryPins;
            public string[] PrimaryFeedNets;
            public string SecondaryPhaseNet;
            public string SecondaryNeutralNet;

            // Optional Door-Switched Cabinet Light
            public bool HasCabinetLight;
            public string LightBreakerTag;
            public string LightBreakerPart;
            public int LightBreakerPoles = 1;
            public string[] LightBreakerPins;
            public string DoorSwitchTag;
            public string DoorSwitchPart;
            public string[] DoorSwitchPins;
            public bool DoorSwitchNormallyClosed = true;
            public string LightTag;
            public string LightPart;
            public string[] LightPins;
            public string LightDescription = "柜内照明灯";

            // Optional Maintenance Socket (L / N / PE with PE bypassing breaker)
            public bool HasServiceSocket;
            public string SocketBreakerTag;
            public string SocketBreakerPart;
            public int SocketBreakerPoles = 1;
            public string[] SocketBreakerPins;
            public string SocketTag;
            public string SocketPart;
            public string[] SocketPins;
            public string SocketDescription = "维护插座";

            // Optional Thermostat-Controlled Cooling Fan
            public bool HasCoolingFan;
            public string FanBreakerTag;
            public string FanBreakerPart;
            public int FanBreakerPoles = 1;
            public string[] FanBreakerPins;
            public string FanThermostatTag;
            public string FanThermostatPart;
            public string[] FanThermostatPins;
            public bool FanThermostatNormallyClosed;
            public string FanTag;
            public string FanPart;
            public string[] FanPins;
            public string FanDescription = "柜体散热风扇";

            // Optional Thermostat / Hygrostat-Controlled Cabinet Heater
            public bool HasCabinetHeater;
            public string HeaterBreakerTag;
            public string HeaterBreakerPart;
            public int HeaterBreakerPoles = 1;
            public string[] HeaterBreakerPins;
            public string HeaterThermostatTag;
            public string HeaterThermostatPart;
            public string[] HeaterThermostatPins;
            public bool HeaterThermostatNormallyClosed = true;
            public string HeaterTag;
            public string HeaterPart;
            public string[] HeaterPins;
            public string HeaterDescription = "柜内防凝露加热器";

            public string PinEvidence;
        }

        public sealed class CabinetUtilityPageSpec
        {
            public int PageNumber;
            public string Location;
            public string Title = "柜内辅助及维护电源";
            public CabinetUtilityConfig Utility;
        }

        public sealed class CabinetUtilityBatchConfig
        {
            public string Plant;
            public string Frame;
            public int StartPageNumber = 15;
            public PointD BottomLeft;
            public PointD TopRight;
            public double GridMm = 4;
            public CabinetUtilityPageSpec[] Pages;
        }

        public sealed class CabinetUtilityPagesResult
        {
            public Page[] Pages;
            public CircuitBlockResult[] Blocks;
            public TerminalStrip[] TerminalStrips;
        }

        // =========================================================================
        // 3. Generic Multi-Pin Aviation Plug / Prefab Harness Types
        // =========================================================================

        public sealed class HarnessStrandSpec
        {
            public string SourcePin;
            public string TargetPin;
            public string SignalName;
            public string CoreId;
            public string CoreColor;
            public string WireCrossSection;
            public bool IsShield;
            public bool IsProtectiveEarth;
        }

        public sealed class MultiPinHarnessConfig
        {
            public PointD BottomLeft;
            public PointD TopRight;
            public double GridMm = 4;
            public string SourceDeviceTag;
            public string SourceDevicePart;
            public string SourceDeviceDescription;
            public string SourceConnectorTag;
            public string SourceConnectorPart;
            public string TargetDeviceTag;
            public string TargetDevicePart;
            public string TargetDeviceDescription;
            public string TargetConnectorTag;
            public string TargetConnectorPart;
            public string CableTag;
            public string CableType;
            public string CableLength;
            public string CablePartNumber;
            public string CableDescription;
            public int WireCount;
            public EplanApiToolkit.CableCoreMap CoreMap = new EplanApiToolkit.CableCoreMap();
            public bool IncludeShield;
            public string ShieldEarthNet = "PE";
            public bool UseCoreIdInDesignation;
            public string PinEvidence;
            public HarnessStrandSpec[] Strands;
        }

        public sealed class MultiPinHarnessPageSpec
        {
            public int PageNumber;
            public string Location;
            public string Title;
            public MultiPinHarnessConfig Harness;
        }

        public sealed class MultiPinHarnessBatchConfig
        {
            public string Plant;
            public string Frame;
            public int StartPageNumber = 220;
            public PointD BottomLeft;
            public PointD TopRight;
            public double GridMm = 4;
            public MultiPinHarnessPageSpec[] Pages;
        }

        public sealed class MultiPinHarnessPagesResult
        {
            public Page[] Pages;
            public CircuitBlockResult[] Blocks;
            public Cable[] Cables;
        }

        // =========================================================================
        // Public Entry Points
        // =========================================================================

        public static string FormatThreeLevelDcNet(bool positive, int group, int branch, int subBranch = 0)
        {
            return PowerUtilityHarnessCore.FormatThreeLevelDcNet(positive, group, branch, subBranch);
        }

        public static void ValidatePower24VTreeConfig(Power24VTreeConfig config)
        {
            PowerUtilityHarnessCore.ValidatePowerTreeConfig(config);
        }

        public static Power24VTreeResult BuildPower24VPages(Project project, Power24VTreeConfig config)
        {
            return PowerUtilityHarnessCore.BuildPowerTree(project, config);
        }

        public static void ValidateCabinetUtilityConfig(CabinetUtilityConfig config)
        {
            PowerUtilityHarnessCore.ValidateUtility(config);
        }

        public static CircuitBlockResult AddCabinetUtilityPage(Page page, CabinetUtilityConfig config)
        {
            return PowerUtilityHarnessCore.BuildUtilityPage(page, config);
        }

        public static CabinetUtilityPagesResult BuildCabinetUtilityPages(Project project, CabinetUtilityBatchConfig config)
        {
            return PowerUtilityHarnessCore.BuildUtilityPageSet(project, config);
        }

        public static string FormatHarnessStrandDesignation(HarnessStrandSpec strand, bool useCoreId = false)
        {
            return PowerUtilityHarnessCore.FormatStrandDesignation(strand, useCoreId);
        }

        public static void ValidateMultiPinHarnessConfig(MultiPinHarnessConfig config)
        {
            PowerUtilityHarnessCore.ValidateHarness(config);
        }

        public static CircuitBlockResult AddMultiPinHarness(Page page, MultiPinHarnessConfig config)
        {
            return PowerUtilityHarnessCore.BuildHarness(page, config);
        }

        public static MultiPinHarnessPagesResult BuildMultiPinHarnessPages(Project project, MultiPinHarnessBatchConfig config)
        {
            return PowerUtilityHarnessCore.BuildHarnessPageSet(project, config);
        }

        // =========================================================================
        // Encapsulated Implementation Core
        // =========================================================================

        private static class PowerUtilityHarnessCore
        {
            private const double Tolerance = 0.001;

            private static bool IsFinite(double value)
            {
                return !Double.IsNaN(value) && !Double.IsInfinity(value);
            }

            private static void RequirePositive(double value, string paramName)
            {
                if (!IsFinite(value) || value <= 0)
                    throw new ArgumentOutOfRangeException(paramName, "Supply a finite positive dimension.");
            }

            private static void RequireValidArea(PointD bottomLeft, PointD topRight)
            {
                if (!IsFinite(bottomLeft.X) || !IsFinite(bottomLeft.Y) ||
                    !IsFinite(topRight.X) || !IsFinite(topRight.Y) ||
                    !(topRight.X > bottomLeft.X && topRight.Y > bottomLeft.Y))
                    throw new ArgumentException("Supply a finite positive drawing area (BottomLeft < TopRight).");
            }

            private static bool HasArea(PointD bottomLeft, PointD topRight)
            {
                return IsFinite(bottomLeft.X) && IsFinite(bottomLeft.Y) &&
                    IsFinite(topRight.X) && IsFinite(topRight.Y) &&
                    topRight.X > bottomLeft.X && topRight.Y > bottomLeft.Y;
            }

            private static void RequireNames(params string[] values)
            {
                if (values == null || values.Length == 0 || values.Any(String.IsNullOrWhiteSpace))
                    throw new ArgumentException("Supply a non-empty identifier for each required field.");
            }

            private static void RequireDistinct(params string[] values)
            {
                RequireNames(values);
                if (values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Length)
                    throw new ArgumentException("Independent identifiers, pins, terminals, or nets must be distinct.");
            }

            private static void RequireList(string[] values, int expectedCount, string purpose)
            {
                if (values == null || values.Length != expectedCount)
                    throw new ArgumentException("Expected " + expectedCount.ToString(CultureInfo.InvariantCulture) +
                        " entries for " + purpose + ".");
                RequireDistinct(values);
            }

            private static bool IsProtective(string value)
            {
                if (String.IsNullOrWhiteSpace(value)) return false;
                return Regex.IsMatch(value,
                    @"(?:^|[^A-Z])(?:(?:PEN|PE|GN[ /-]?YE|YE[ /-]?GN)(?:[0-9]*$|(?:_|-)[0-9]+$|(?=[/\s,;:)\]]|$)))|黄绿|绿黄|⏚|保护接地",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }

            private static bool IsPhaseOrNeutral(string value)
            {
                if (String.IsNullOrWhiteSpace(value)) return false;
                return Regex.IsMatch(value.Trim(), @"^(?:[0-9]*L[1-3]?|[UVW][12]?|T[1-3]|N[0-9]*|PEN)$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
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

            private static PointD PinPoint(SymbolReference symbol, int index)
            {
                var function = symbol as Function;
                if (function == null && symbol is InterruptionPoint && index == 0) return symbol.Location;
                if (function == null || index < 0 || index >= function.Pins.Length)
                    throw new ArgumentException("Requested native symbol pin is unavailable.");
                var offset = function.Pins[index].Location;
                return new PointD(function.Location.X + offset.X, function.Location.Y + offset.Y);
            }

            private static int[] DirectionPins(Function function, PinBase.Directions direction, int conductorPinCount)
            {
                if (function.Pins.Length < conductorPinCount)
                    throw new InvalidOperationException("Native symbol lacks the required physical pins.");
                return Enumerable.Range(0, conductorPinCount)
                    .Where(i => function.Pins[i].Direction == direction)
                    .OrderBy(i => PinPoint(function, i).X)
                    .ToArray();
            }

            private static void AlignPin(Function function, int index, PointD target)
            {
                var actual = PinPoint(function, index);
                var origin = function.Location;
                function.Location = new PointD(origin.X + target.X - actual.X, origin.Y + target.Y - actual.Y);
            }

            private static void StripDuplicatePinLabels(Function device)
            {
                if (device == null) return;
                foreach (var label in device.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray())
                    label.Remove();
            }

            private static void PlaceCornerBetween(Page page, PointD previous, PointD corner, PointD next)
            {
                bool firstVertical = Math.Abs(previous.X - corner.X) < Tolerance;
                bool firstHorizontal = Math.Abs(previous.Y - corner.Y) < Tolerance;
                bool secondVertical = Math.Abs(next.X - corner.X) < Tolerance;
                bool secondHorizontal = Math.Abs(next.Y - corner.Y) < Tolerance;
                if (firstVertical == firstHorizontal || secondVertical == secondHorizontal || firstVertical == secondVertical)
                    throw new ArgumentException("A native corner requires two non-zero perpendicular segments.");
                AddCorner(page, corner,
                    previous.X > corner.X + Tolerance || next.X > corner.X + Tolerance,
                    previous.Y > corner.Y + Tolerance || next.Y > corner.Y + Tolerance);
            }

            private static void FanLanes(Page page, PointD[] from, PointD[] to)
            {
                if (from.Length != to.Length || from.Length == 0)
                    throw new ArgumentException("Lane fan-out requires equal non-empty endpoint arrays.");
                int count = from.Length;
                double ceiling = from.Min(p => p.Y);
                double floor = to.Max(p => p.Y);
                if (ceiling <= floor + Tolerance)
                    throw new InvalidOperationException("Insufficient vertical clearance between connected rows.");
                for (int i = 1; i < count; i++)
                {
                    if (from[i].X <= from[i - 1].X + Tolerance || to[i].X <= to[i - 1].X + Tolerance)
                        throw new InvalidOperationException("Conductor lanes must stay strictly ordered left-to-right.");
                }
                for (int i = 0; i < count; i++)
                {
                    if (Math.Abs(from[i].X - to[i].X) <= Tolerance) continue;
                    int level = to[i].X > from[i].X ? i + 1 : count - i;
                    double y = floor + (ceiling - floor) * level / (count + 1);
                    var a = new PointD(from[i].X, y);
                    var b = new PointD(to[i].X, y);
                    PlaceCornerBetween(page, from[i], a, b);
                    PlaceCornerBetween(page, a, b, to[i]);
                }
            }

            private static void CheckBreakerPins(string[] pins, int poles)
            {
                if (pins == null) return;
                if (pins.Length != 2 * poles)
                    throw new ArgumentException("Supply one input and one output pin designation for each breaker pole.");
                RequireDistinct(pins);
                if (pins.Any(pin => pin != pin.Trim() || IsProtective(pin)))
                    throw new ArgumentException("Breaker pins must be trimmed, distinct, and never carry PE.");
            }

            private static void ConfigurePoleDevice(Function device, int poles, PointD firstUpperPin, string[] pinNames,
                out int[] upper, out int[] lower)
            {
                int count = 2 * poles;
                upper = DirectionPins(device, PinBase.Directions.Up, count);
                lower = DirectionPins(device, PinBase.Directions.Down, count);
                if (device.Pins.Length != count || upper.Length != poles || lower.Length != poles)
                    throw new InvalidOperationException("Multi-pole power symbol requires matching upward and downward pins.");
                AlignPin(device, upper[0], firstUpperPin);
                for (int i = 0; i < poles; i++)
                {
                    var topPin = PinPoint(device, upper[i]);
                    var botPin = PinPoint(device, lower[i]);
                    if (Math.Abs(topPin.X - botPin.X) > Tolerance || topPin.Y <= botPin.Y ||
                        (i > 0 && topPin.X <= PinPoint(device, upper[i - 1]).X + Tolerance))
                        throw new InvalidOperationException("Multi-pole power device requires separated vertical pole lanes.");
                    device.Properties.FUNC_CONNECTIONDESIGNATION[upper[i] + 1] = pinNames == null
                        ? (2 * i + 1).ToString(CultureInfo.InvariantCulture) : pinNames[2 * i];
                    device.Properties.FUNC_CONNECTIONDESIGNATION[lower[i] + 1] = pinNames == null
                        ? (2 * i + 2).ToString(CultureInfo.InvariantCulture) : pinNames[2 * i + 1];
                }
                StripDuplicatePinLabels(device);
            }

            private static void ConfigureVerticalTwoPin(Function device, string[] pins, PointD upperPinTarget)
            {
                int top = DirectionPins(device, PinBase.Directions.Up, 2).Single();
                int bottom = DirectionPins(device, PinBase.Directions.Down, 2).Single();
                device.Properties.FUNC_CONNECTIONDESIGNATION[top + 1] = pins[0];
                device.Properties.FUNC_CONNECTIONDESIGNATION[bottom + 1] = pins[1];
                AlignPin(device, top, upperPinTarget);
                if (Math.Abs(PinPoint(device, bottom).X - upperPinTarget.X) > Tolerance)
                    throw new InvalidOperationException("Selected two-pin symbol requires a vertical native pin pair.");
                StripDuplicatePinLabels(device);
            }

            private static Function PlaceBoxPin(Page page, CircuitBlockResult result, string deviceTag, string pinName,
                PointD boundaryPoint, bool facesUp, string portKey)
            {
                var pin = PlaceDevice(page, deviceTag, "SPECIAL", "DCP", facesUp ? 0 : 2, boundaryPoint,
                    pins: new[] { pinName }, main: false);
                if (pin.Pins[0].Direction != (facesUp ? PinBase.Directions.Up : PinBase.Directions.Down))
                    throw new InvalidOperationException("Native DCP pin variant does not face the expected lane.");
                AlignPin(pin, 0, boundaryPoint);
                pin.SwitchLocalPropertyPlacements(true);
                foreach (var label in pin.PropertyPlacements.ToArray())
                    label.Remove();
                PointD pinOffset = pin.Pins[0].Location;
                var pinProp = new AnyPropertyId { AsInt = 20022, Index = 1 };
                EplanApiToolkit.AppendProperty(pin, pinProp,
                    new PointD(pinOffset.X, pinOffset.Y + (facesUp ? -4.2 : 6.2)), 1.5,
                    facesUp ? G.TextBase.JustificationType.TopCenter : G.TextBase.JustificationType.BottomCenter);
                result.Functions.Add(pin);
                if (!String.IsNullOrWhiteSpace(portKey))
                    result.Ports[portKey] = PinPoint(pin, 0);
                return pin;
            }

            private static void AttachAccessoryPartSafe(Function host, string partNumber, int slotIndex)
            {
                if (host == null || String.IsNullOrWhiteSpace(partNumber)) return;
                try
                {
                    host.AddArticleReference(partNumber, "1", 1);
                }
                catch (CannotAddArticleException)
                {
                    host.Properties.FUNC_ARTICLE_PARTNR[slotIndex] = partNumber;
                    host.Properties.FUNC_ARTICLE_VARIANT[slotIndex] = "1";
                    host.Properties.FUNC_ARTICLE_COUNT[slotIndex] = 1;
                }
            }

            private static Terminal PlaceAlignedTerminal(Page page, CircuitBlockResult result, string stripTag,
                string designation, PointD topPinTarget, TerminalKind kind, string description,
                FunctionDefinition functionDefinition)
            {
                TerminalKind effectiveKind = kind == TerminalKind.Neutral && functionDefinition == null
                    ? TerminalKind.FeedThrough : kind;
                var terminal = AddTerminal(page, stripTag, designation, topPinTarget, effectiveKind,
                    description: description, functionDefinition: functionDefinition);
                int up = DirectionPins(terminal, PinBase.Directions.Up, Math.Min(2, terminal.Pins.Length)).Single();
                int down = DirectionPins(terminal, PinBase.Directions.Down, Math.Min(2, terminal.Pins.Length)).Single();
                AlignPin(terminal, up, topPinTarget);
                if (Math.Abs(PinPoint(terminal, down).X - topPinTarget.X) > Tolerance)
                    throw new InvalidOperationException("Terminal symbol requires vertically aligned through-pins.");
                if (kind == TerminalKind.Neutral && functionDefinition == null)
                {
                    terminal.Pins[up].PinPotential = Eplan.EplApi.Base.Enums.PinPotentialType.N;
                    terminal.Pins[down].PinPotential = Eplan.EplApi.Base.Enums.PinPotentialType.N;
                }
                result.Terminals.Add(terminal);
                return terminal;
            }

            private static void RemoveOrphanSafe(Function fn)
            {
                if (fn != null && fn.IsValid) fn.Remove();
            }

            private static Function TryPlaceIecSymbol(Page page, string fullTag, string[] candidateSymbols,
                int variant, PointD origin, string description, string partNumber, string[] pins,
                bool main, bool pendingArticle)
            {
                for (int i = 0; i < candidateSymbols.Length; i++)
                {
                    try
                    {
                        return PlaceDevice(page, fullTag, "IEC_symbol", candidateSymbols[i], variant, origin,
                            description, partNumber, pins, main, "1", pendingArticle);
                    }
                    catch (ArgumentException) { }
                    catch (InvalidOperationException) { }
                    catch (KeyNotFoundException) { }
                }
                return null;
            }

            private static void PlaceHorizontalBusFromTrunk(Page page, double trunkX, double busY,
                IList<double> tapXs, bool trunkContinuesBelow, bool tapsGoUp)
            {
                if (tapXs == null || tapXs.Count == 0) return;
                var ordered = tapXs.OrderBy(v => v).ToArray();
                if (ordered[0] <= trunkX + Tolerance)
                    throw new InvalidOperationException("Horizontal bus taps must lie strictly to the right of the vertical trunk.");
                if (trunkContinuesBelow)
                    AddTee(page, new PointD(trunkX, busY), TeeStem.Right);
                else
                    AddCorner(page, new PointD(trunkX, busY), true, true);

                for (int i = 0; i < ordered.Length; i++)
                {
                    var joint = new PointD(ordered[i], busY);
                    if (i < ordered.Length - 1)
                        AddTee(page, joint, tapsGoUp ? TeeStem.Up : TeeStem.Down);
                    else
                        AddCorner(page, joint, false, tapsGoUp);
                }
            }

            // =========================================================================
            // 1. Multi-PSU 24V DC Power Tree & 3-Level Numbering Implementation
            // =========================================================================

            internal static string FormatThreeLevelDcNet(bool positive, int group, int branch, int subBranch = 0)
            {
                if (group < 1 || group > 99)
                    throw new ArgumentOutOfRangeException("group", "Power supply group must be in 1..99.");
                if (branch < 0 || branch > 99)
                    throw new ArgumentOutOfRangeException("branch", "Second-level branch number must be in 0..99.");
                if (subBranch < 0 || subBranch > 99)
                    throw new ArgumentOutOfRangeException("subBranch", "Third-level sub-branch number must be in 0..99.");
                if (branch == 0 && subBranch > 0)
                    throw new ArgumentException("Cannot specify a third-level sub-branch when the second-level branch is 0.", "subBranch");

                string prefix = positive ? "24V" : "0V";
                string g = group.ToString("00", CultureInfo.InvariantCulture);
                if (branch == 0) return prefix + g;
                string b = branch.ToString("00", CultureInfo.InvariantCulture);
                if (subBranch == 0) return prefix + g + b;
                string s = subBranch.ToString("00", CultureInfo.InvariantCulture);
                return prefix + g + b + s;
            }

            private sealed class PlannedPowerPageAllocation
            {
                public Power24VSupplyUnitConfig SupplyUnit;
                public Power24VCombConfig EffectiveComb;
                public string EffectiveNetPrefix;
                public int SupplyPageNumber;
                public readonly List<Tuple<Power24VSubDistributionSpec, int, string>> SubPages =
                    new List<Tuple<Power24VSubDistributionSpec, int, string>>();
            }

            private static Power24VCombConfig CloneAndNormalizeComb(Power24VTreeConfig tree, Power24VSupplyUnitConfig unit,
                string effectiveNetPrefix)
            {
                var src = unit.Comb;
                if (src == null)
                    throw new ArgumentException("Each 24V supply unit requires a Power24VCombConfig.", "config");
                if (src.Group > 0 && src.Group != 1 && src.Group != unit.Group)
                    throw new ArgumentException("Supply unit Group (" + unit.Group.ToString(CultureInfo.InvariantCulture) +
                        ") disagrees with Comb.Group (" + src.Group.ToString(CultureInfo.InvariantCulture) + ").");

                PointD bl = HasArea(src.BottomLeft, src.TopRight) ? src.BottomLeft : tree.BottomLeft;
                PointD tr = HasArea(src.BottomLeft, src.TopRight) ? src.TopRight : tree.TopRight;
                RequireValidArea(bl, tr);
                double grid = src.GridMm > 0 ? src.GridMm : tree.GridMm;
                RequirePositive(grid, "GridMm");

                return new Power24VCombConfig
                {
                    BottomLeft = bl,
                    TopRight = tr,
                    GridMm = grid,
                    Group = unit.Group,
                    NetPrefix = String.IsNullOrWhiteSpace(effectiveNetPrefix) ? null : effectiveNetPrefix,
                    AllowZeroSpareBranches = src.AllowZeroSpareBranches,
                    InputBlockLabel = src.InputBlockLabel,
                    OutputBlockLabel = src.OutputBlockLabel,
                    LayoutStyle = src.LayoutStyle,
                    AcBreakerTag = src.AcBreakerTag,
                    SupplyTag = src.SupplyTag,
                    DcBreakerTag = src.DcBreakerTag,
                    StripTag = src.StripTag,
                    AcBreakerPart = src.AcBreakerPart,
                    SupplyPart = src.SupplyPart,
                    DcBreakerPart = src.DcBreakerPart,
                    SupplyMacroPath = src.SupplyMacroPath,
                    SupplyMacroVariant = src.SupplyMacroVariant,
                    AcNetworks = src.AcNetworks == null ? null : (string[])src.AcNetworks.Clone(),
                    AcSupplyPins = src.AcSupplyPins == null ? null : (string[])src.AcSupplyPins.Clone(),
                    AcBreakerPins = src.AcBreakerPins == null ? null : (string[])src.AcBreakerPins.Clone(),
                    DcBreakerPins = src.DcBreakerPins == null ? null : (string[])src.DcBreakerPins.Clone(),
                    EarthNetwork = src.EarthNetwork,
                    EarthPin = src.EarthPin,
                    ReturnPin = src.ReturnPin,
                    PositivePin = src.PositivePin,
                    ClassII = src.ClassII,
                    PinEvidence = src.PinEvidence,
                    Note = src.Note,
                    WireCrossSection = String.IsNullOrWhiteSpace(src.WireCrossSection) ? "1.5mm²" : src.WireCrossSection,
                    NoteLines = src.NoteLines == null ? null : (string[])src.NoteLines.Clone(),
                    ReturnGroupCaption = src.ReturnGroupCaption,
                    PositiveGroupCaption = src.PositiveGroupCaption,
                    ReturnColor = String.IsNullOrWhiteSpace(src.ReturnColor) ? "BU" : src.ReturnColor,
                    PositiveColor = String.IsNullOrWhiteSpace(src.PositiveColor) ? "BU" : src.PositiveColor,
                    Branches = src.Branches == null ? null : (PowerCombBranch[])src.Branches.Clone()
                };
            }

            internal static void ValidatePowerTreeConfig(Power24VTreeConfig config)
            {
                ValidatePowerTree(config);
            }

            private static List<PlannedPowerPageAllocation> ValidatePowerTree(Power24VTreeConfig config)
            {
                if (config == null) throw new ArgumentNullException("config");
                RequireNames(config.Plant);
                RequirePositive(config.GridMm, "GridMm");
                if (config.StartPageNumber < 1)
                    throw new ArgumentOutOfRangeException("StartPageNumber", "StartPageNumber must be >= 1.");
                if (config.Supplies == null || config.Supplies.Length == 0)
                    throw new ArgumentException("Provide at least one 24V power supply unit.", "config");

                var cabinetGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var supplyTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var stripTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var explicitPages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // Pass 1: validate explicit page numbers upfront so auto-numbering never collides.
                foreach (var unit in config.Supplies)
                {
                    if (unit == null)
                        throw new ArgumentException("Supplies array must not contain null entries.", "config");
                    RequireNames(unit.Location, unit.Title);
                    if (unit.Group < 1 || unit.Group > 99)
                        throw new ArgumentOutOfRangeException("Group", "Each 24V power supply Group must be in 1..99.");
                    string cabGroupKey = unit.Location.Trim() + "|" + unit.Group.ToString(CultureInfo.InvariantCulture);
                    if (!cabinetGroups.Add(cabGroupKey))
                        throw new ArgumentException("Duplicate 24V supply Group " + unit.Group.ToString(CultureInfo.InvariantCulture) +
                            " in cabinet " + unit.Location + ". Each PSU in a cabinet must have a unique Group.");

                    if (unit.PageNumber > 0)
                    {
                        string pageKey = unit.Location.Trim() + "|" + unit.PageNumber.ToString(CultureInfo.InvariantCulture);
                        if (!explicitPages.Add(pageKey))
                            throw new ArgumentException("Duplicate page number " + unit.PageNumber.ToString(CultureInfo.InvariantCulture) +
                                " in location " + unit.Location + ". Enforce strict 1 PSU per page.");
                    }

                    if (unit.SubDistributions != null)
                    {
                        foreach (var sub in unit.SubDistributions)
                        {
                            if (sub == null)
                                throw new ArgumentException("SubDistributions must not contain null entries.", "config");
                            if (sub.PageNumber > 0)
                            {
                                string targetLoc = String.IsNullOrWhiteSpace(sub.TargetLocation) ? unit.Location : sub.TargetLocation;
                                string subPageKey = targetLoc.Trim() + "|" + sub.PageNumber.ToString(CultureInfo.InvariantCulture);
                                if (!explicitPages.Add(subPageKey))
                                    throw new ArgumentException("Duplicate page number " + sub.PageNumber.ToString(CultureInfo.InvariantCulture) +
                                        " in location " + targetLoc + ".");
                            }
                        }
                    }
                }

                var nextByLocation = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var usedPages = new HashSet<string>(explicitPages, StringComparer.OrdinalIgnoreCase);
                Func<string, int, int> allocatePage = delegate(string loc, int requested)
                {
                    if (requested > 0) return requested;
                    string keyLoc = loc.Trim();
                    int candidate;
                    if (!nextByLocation.TryGetValue(keyLoc, out candidate))
                        candidate = config.StartPageNumber;
                    while (usedPages.Contains(keyLoc + "|" + candidate.ToString(CultureInfo.InvariantCulture)))
                        candidate++;
                    usedPages.Add(keyLoc + "|" + candidate.ToString(CultureInfo.InvariantCulture));
                    nextByLocation[keyLoc] = candidate + 1;
                    return candidate;
                };

                var plans = new List<PlannedPowerPageAllocation>();
                var subNetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var claimedBareGroups = new HashSet<int>();
                var globalNetScopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var unit in config.Supplies)
                {
                    string explicitPrefix = !String.IsNullOrWhiteSpace(unit.NetPrefix)
                        ? unit.NetPrefix.Trim()
                        : (unit.Comb != null && !String.IsNullOrWhiteSpace(unit.Comb.NetPrefix) ? unit.Comb.NetPrefix.Trim() : "");
                    string effectivePrefix;
                    if (explicitPrefix.Length > 0)
                    {
                        effectivePrefix = explicitPrefix;
                    }
                    else if (claimedBareGroups.Add(unit.Group))
                    {
                        effectivePrefix = "";
                    }
                    else
                    {
                        // Auto-qualify subsequent cabinets sharing the same Group to prevent global 24V net shorts.
                        string cleanPlant = config.Plant.Trim().TrimStart('=');
                        string cleanLoc = unit.Location.Trim().TrimStart('+');
                        effectivePrefix = "=" + cleanPlant + "+" + cleanLoc + "-";
                    }
                    string globalScopeKey = effectivePrefix + "|" + unit.Group.ToString(CultureInfo.InvariantCulture);
                    if (!globalNetScopes.Add(globalScopeKey))
                        throw new ArgumentException("Global 24V DC net collision on Group " +
                            unit.Group.ToString(CultureInfo.InvariantCulture) + " with prefix '" + effectivePrefix +
                            "'. Assign unique Group numbers or distinct NetPrefix per cabinet.");

                    var effectiveComb = CloneAndNormalizeComb(config, unit, effectivePrefix);
                    RequireNames(effectiveComb.SupplyTag, effectiveComb.StripTag);
                    if (!supplyTags.Add(effectiveComb.SupplyTag.Trim()))
                        throw new ArgumentException("Duplicate 24V power supply tag: " + effectiveComb.SupplyTag + ".");
                    if (!stripTags.Add(effectiveComb.StripTag.Trim()))
                        throw new ArgumentException("Duplicate 24V terminal strip tag: " + effectiveComb.StripTag + ".");
                    if (effectiveComb.Branches == null || effectiveComb.Branches.Length == 0)
                        throw new ArgumentException("Supply " + effectiveComb.SupplyTag + " must define Branches.");

                    var activeParentBranches = new HashSet<int>();
                    foreach (var b in effectiveComb.Branches)
                    {
                        if (b == null)
                            throw new ArgumentException("Branches must not contain null entries.");
                        if (b.Number < 1 || b.Number > 99)
                            throw new ArgumentOutOfRangeException("Number", "Branch number must be in 1..99.");
                        if (!b.Spare) activeParentBranches.Add(b.Number);
                    }

                    var plan = new PlannedPowerPageAllocation
                    {
                        SupplyUnit = unit,
                        EffectiveComb = effectiveComb,
                        EffectiveNetPrefix = effectivePrefix,
                        SupplyPageNumber = allocatePage(unit.Location, unit.PageNumber)
                    };

                    if (unit.SubDistributions != null)
                    {
                        foreach (var sub in unit.SubDistributions)
                        {
                            if (sub.ParentBranchNumber < 1 || sub.ParentBranchNumber > 99)
                                throw new ArgumentOutOfRangeException("ParentBranchNumber", "ParentBranchNumber must be in 1..99.");
                            if (!activeParentBranches.Contains(sub.ParentBranchNumber))
                                throw new ArgumentException("Sub-distribution ParentBranchNumber " +
                                    sub.ParentBranchNumber.ToString(CultureInfo.InvariantCulture) +
                                    " must reference an active (non-spare) branch on supply " + effectiveComb.SupplyTag + ".");
                            RequireNames(sub.SubStripTag);
                            if (!stripTags.Add(sub.SubStripTag.Trim()))
                                throw new ArgumentException("Duplicate terminal strip tag in sub-distribution: " + sub.SubStripTag + ".");
                            if (sub.SubBranches == null || sub.SubBranches.Length == 0)
                                throw new ArgumentException("Sub-distribution " + sub.SubStripTag + " requires at least one SubBranch.");

                            string targetLoc = String.IsNullOrWhiteSpace(sub.TargetLocation) ? unit.Location : sub.TargetLocation;
                            var localSubNumbers = new HashSet<int>();
                            var localTerminals = new List<string>();
                            foreach (var sb in sub.SubBranches)
                            {
                                if (sb == null)
                                    throw new ArgumentException("SubBranches must not contain null entries.");
                                if (sb.SubNumber < 1 || sb.SubNumber > 99)
                                    throw new ArgumentOutOfRangeException("SubNumber", "Third-level SubNumber must be in 1..99.");
                                if (!localSubNumbers.Add(sb.SubNumber))
                                    throw new ArgumentException("Duplicate SubNumber " + sb.SubNumber.ToString(CultureInfo.InvariantCulture) +
                                        " in sub-distribution " + sub.SubStripTag + ".");
                                RequireNames(sb.ReturnTerminal, sb.PositiveTerminal);
                                if (sb.ReturnTerminal.Contains(":") || sb.PositiveTerminal.Contains(":"))
                                    throw new ArgumentException("Sub-distribution terminal numbers must be local (no ':').");
                                localTerminals.Add(sb.ReturnTerminal);
                                localTerminals.Add(sb.PositiveTerminal);
                                if (!sb.Spare && (String.IsNullOrWhiteSpace(sb.Destination) || sb.PositiveTargets < 1 || sb.ReturnTargets < 1))
                                    throw new ArgumentException("Active 3rd-level sub-branches require a Destination and positive target counts.");

                                string net3 = effectivePrefix + FormatThreeLevelDcNet(true, unit.Group, sub.ParentBranchNumber, sb.SubNumber);
                                string scopeKey = targetLoc.Trim() + "|" + net3;
                                if (!subNetKeys.Add(scopeKey))
                                    throw new ArgumentException("Duplicate 3rd-level DC net " + net3 + " in location " + targetLoc + ".");
                            }
                            RequireDistinct(localTerminals.ToArray());

                            int subPageNum = allocatePage(targetLoc, sub.PageNumber);
                            plan.SubPages.Add(Tuple.Create(sub, subPageNum, targetLoc));
                        }
                    }

                    plans.Add(plan);
                }

                return plans;
            }

            private static CircuitBlockResult DrawSubDistributionComb(Page page, Power24VCombConfig parentComb,
                int group, Power24VSubDistributionSpec sub, out List<string> allocated)
            {
                double grid = parentComb.GridMm;
                double left = parentComb.BottomLeft.X;
                double right = parentComb.TopRight.X;
                double top = SnapDown(parentComb.TopRight.Y, grid);
                double bottom = SnapUp(parentComb.BottomLeft.Y, grid);
                if (top - bottom < 26 * grid)
                    throw new ArgumentException("Insufficient vertical height for 3rd-level 24V sub-distribution comb.");

                int count = sub.SubBranches.Length;
                var columns = AutoColumns(left, right - 10 * grid, count * 2, grid, 4 * grid, 7 * grid, 2 * grid);
                double minusX = columns[count - 1];
                double plusX = columns[count];
                double sourceY = top - 4 * grid;
                double railY = top - 14 * grid;
                double terminalY = top - 18 * grid;
                double exitY = bottom + 4 * grid;

                string netPrefix = String.IsNullOrWhiteSpace(parentComb.NetPrefix) ? "" : parentComb.NetPrefix.Trim();
                string retColor = String.IsNullOrWhiteSpace(sub.ReturnColor) ? "BU" : sub.ReturnColor;
                string posColor = String.IsNullOrWhiteSpace(sub.PositiveColor) ? "BU" : sub.PositiveColor;
                string parentNeg = netPrefix + FormatThreeLevelDcNet(false, group, sub.ParentBranchNumber);
                string parentPos = netPrefix + FormatThreeLevelDcNet(true, group, sub.ParentBranchNumber);

                var result = new CircuitBlockResult();
                allocated = new List<string>();

                var inNeg = AddInterruptionUp(page, parentNeg, new PointD(minusX, sourceY));
                var inPos = AddInterruptionUp(page, parentPos, new PointD(plusX, sourceY));
                result.Interruptions.Add(inNeg);
                result.Interruptions.Add(inPos);
                result.Ports["in:" + parentNeg] = inNeg.Location;
                result.Ports["in:" + parentPos] = inPos.Location;
                AddWireNumber(page, parentNeg, new PointD(minusX, (sourceY + railY) / 2.0), retColor);
                AddWireNumber(page, parentPos, new PointD(plusX, (sourceY + railY) / 2.0), posColor);

                for (int i = 0; i < count; i++)
                {
                    var branch = sub.SubBranches[i];
                    string negNet3 = netPrefix + FormatThreeLevelDcNet(false, group, sub.ParentBranchNumber, branch.SubNumber);
                    string posNet3 = netPrefix + FormatThreeLevelDcNet(true, group, sub.ParentBranchNumber, branch.SubNumber);
                    allocated.Add(posNet3);
                    allocated.Add(negNet3);

                    DrawSubCombOutlet(page, result, sub, branch, i, count, true, columns[count - 1 - i],
                        railY, terminalY, exitY, negNet3, retColor);
                    DrawSubCombOutlet(page, result, sub, branch, i, count, false, columns[count + i],
                        railY, terminalY, exitY, posNet3, posColor);
                }

                string noteText = String.IsNullOrWhiteSpace(sub.Note)
                    ? ("二级来电 " + parentPos + " / " + parentNeg + " → 三级分配")
                    : sub.Note;
                AddZoneLabel(page, noteText, new PointD(columns[columns.Length - 1] + 3 * grid, railY));
                return result;
            }

            private static void DrawSubCombOutlet(Page page, CircuitBlockResult result, Power24VSubDistributionSpec sub,
                Power24VSubBranchSpec branch, int index, int totalCount, bool negative, double x, double railY,
                double terminalY, double exitY, string net3, string color)
            {
                if (totalCount > 1)
                {
                    var joint = new PointD(x, railY);
                    if (index == 0) AddTee(page, joint, negative ? TeeStem.Left : TeeStem.Right);
                    else if (index == totalCount - 1) AddCorner(page, joint, negative, false);
                    else AddTee(page, joint, TeeStem.Down);
                }

                string caption = branch.Spare ? "备用" : branch.Destination;
                var terminal = AddTerminal(page, sub.SubStripTag, negative ? branch.ReturnTerminal : branch.PositiveTerminal,
                    new PointD(x, terminalY), description: caption);
                terminal.SwitchLocalPropertyPlacements(true);
                foreach (var property in terminal.PropertyPlacements.Where(p =>
                    p.DisplayedProperty.AsInt == 20011 || p.DisplayedProperty.AsInt == 20031))
                    property.IsVisible = false;

                int up = DirectionPins(terminal, PinBase.Directions.Up, Math.Min(2, terminal.Pins.Length)).Single();
                int down = DirectionPins(terminal, PinBase.Directions.Down, Math.Min(2, terminal.Pins.Length)).Single();
                terminal.Location = new PointD(terminal.Location.X + x - PinPoint(terminal, up).X, terminal.Location.Y);
                var input = PinPoint(terminal, up);
                var output = PinPoint(terminal, down);
                if (input.Y >= railY || output.Y <= exitY || Math.Abs(output.X - x) > Tolerance)
                    throw new ArgumentException("The 3rd-level sub-distribution terminal does not fit its vertical lane.");

                result.Terminals.Add(terminal);
                result.Ports[net3] = output;
                if (!branch.Spare)
                {
                    int targets = negative ? branch.ReturnTargets : branch.PositiveTargets;
                    result.Interruptions.Add(AddInterruptionDown(page, net3, new PointD(x, exitY), targets > 1));
                    AddWireNumber(page, net3, new PointD(x, (output.Y + exitY) / 2.0), color);
                }
                var label = AddZoneLabel(page, caption, new PointD(x + 1.5, exitY));
                label.Rotation = Math.PI / 2;
            }

            internal static Power24VTreeResult BuildPowerTree(Project project, Power24VTreeConfig config)
            {
                if (project == null) throw new ArgumentNullException("project");
                var plans = ValidatePowerTree(config);

                var pages = new List<Page>();
                var blocks = new List<CircuitBlockResult>();
                var strips = new List<TerminalStrip>();
                var allocated = new List<string>();
                var allocatedSeen = new HashSet<string>(StringComparer.Ordinal);
                Action<string> recordNet = delegate(string net)
                {
                    if (allocatedSeen.Add(net)) allocated.Add(net);
                };

                foreach (var plan in plans)
                {
                    var unit = plan.SupplyUnit;
                    var comb = plan.EffectiveComb;
                    string counter = plan.SupplyPageNumber.ToString(CultureInfo.InvariantCulture);
                    var page = CreatePage(project, config.Plant, unit.Location, counter, unit.Title,
                        DocumentTypeManager.DocumentType.Circuit, config.Frame);
                    var block = AddPower24VComb(page, comb);
                    string stripDesc = String.IsNullOrWhiteSpace(unit.StripDescription) ? unit.Title : unit.StripDescription;
                    var strip = FinalizeTerminalStrip(page, comb.StripTag, block.Terminals,
                        unit.FeedTerminalPart, unit.NeutralTerminalPart, unit.EarthTerminalPart, stripDesc);

                    pages.Add(page);
                    blocks.Add(block);
                    strips.Add(strip);

                    string netPrefix = String.IsNullOrWhiteSpace(plan.EffectiveNetPrefix) ? "" : plan.EffectiveNetPrefix;
                    recordNet(netPrefix + FormatThreeLevelDcNet(true, unit.Group, 0));
                    recordNet(netPrefix + FormatThreeLevelDcNet(false, unit.Group, 0));
                    foreach (var b in comb.Branches)
                    {
                        recordNet(netPrefix + FormatThreeLevelDcNet(true, unit.Group, b.Number));
                        recordNet(netPrefix + FormatThreeLevelDcNet(false, unit.Group, b.Number));
                    }

                    foreach (var subEntry in plan.SubPages)
                    {
                        var sub = subEntry.Item1;
                        int subPageNumber = subEntry.Item2;
                        string targetLoc = subEntry.Item3;
                        string parentPos = netPrefix + FormatThreeLevelDcNet(true, unit.Group, sub.ParentBranchNumber);
                        string subTitle = String.IsNullOrWhiteSpace(sub.SubPageTitle)
                            ? ("24V 三级分支分配 (" + parentPos + ")") : sub.SubPageTitle;
                        var subPage = CreatePage(project, config.Plant, targetLoc,
                            subPageNumber.ToString(CultureInfo.InvariantCulture), subTitle,
                            DocumentTypeManager.DocumentType.Circuit, config.Frame);
                        List<string> subNets;
                        var subBlock = DrawSubDistributionComb(subPage, comb, unit.Group, sub, out subNets);
                        string subFeedPart = String.IsNullOrWhiteSpace(sub.FeedTerminalPart)
                            ? unit.FeedTerminalPart : sub.FeedTerminalPart;
                        string subStripDesc = String.IsNullOrWhiteSpace(sub.StripDescription) ? subTitle : sub.StripDescription;
                        var subStrip = FinalizeTerminalStrip(subPage, sub.SubStripTag, subBlock.Terminals,
                            subFeedPart, null, null, subStripDesc);

                        pages.Add(subPage);
                        blocks.Add(subBlock);
                        strips.Add(subStrip);
                        foreach (var net3 in subNets) recordNet(net3);
                    }
                }

                return new Power24VTreeResult
                {
                    Pages = pages.ToArray(),
                    Blocks = blocks.ToArray(),
                    TerminalStrips = strips.ToArray(),
                    AllocatedDesignations = allocated.ToArray()
                };
            }

            // =========================================================================
            // 2. Cabinet Auxiliary / Utility 220V/230V Page Implementation
            // =========================================================================

            private static void CheckUtilityTwoPin(string[] pins, string purpose)
            {
                if (pins == null) return;
                RequireList(pins, 2, purpose);
                if (pins.Any(IsProtective))
                    throw new ArgumentException(purpose + " must not include protective earth (PE).");
            }

            private static void CheckUtilityLoadPins(string[] pins, bool requireThree, string purpose)
            {
                if (pins == null) return;
                if (requireThree)
                {
                    RequireList(pins, 3, purpose);
                }
                else
                {
                    if (pins.Length != 2 && pins.Length != 3)
                        throw new ArgumentException(purpose + " must supply 2 (L, N) or 3 (L, N, PE) pin designations.");
                    RequireDistinct(pins);
                }
                if (IsProtective(pins[0]) || IsProtective(pins[1]))
                    throw new ArgumentException("Live/neutral pins of " + purpose + " must not carry PE.");
                if (pins.Length == 3 && IsPhaseOrNeutral(pins[2]))
                    throw new ArgumentException("Reserve the 3rd pin of " + purpose + " for protective earth (PE).");
            }

            internal static void ValidateUtility(CabinetUtilityConfig c)
            {
                if (c == null) throw new ArgumentNullException("config");
                RequireValidArea(c.BottomLeft, c.TopRight);
                RequirePositive(c.GridMm, "GridMm");
                RequireNames(c.PinEvidence, c.MainBreakerTag, c.MainBreakerDescription);
                RequireDistinct(c.IncomingPhaseNet, c.IncomingNeutralNet, c.EarthNet);
                if (!IsProtective(c.EarthNet))
                    throw new ArgumentException("CabinetUtilityConfig.EarthNet must designate protective earth (PE).");
                if (IsProtective(c.IncomingPhaseNet) || IsProtective(c.IncomingNeutralNet))
                    throw new ArgumentException("IncomingPhaseNet and IncomingNeutralNet must not carry PE.");
                if (c.MainBreakerPoles < 1 || c.MainBreakerPoles > 2)
                    throw new ArgumentOutOfRangeException("MainBreakerPoles", "MainBreakerPoles must be 1 or 2.");
                CheckBreakerPins(c.MainBreakerPins, c.MainBreakerPoles);

                if (!c.HasTransformer && !c.HasCabinetLight && !c.HasServiceSocket &&
                    !c.HasCoolingFan && !c.HasCabinetHeater)
                    throw new ArgumentException("Enable at least one cabinet utility circuit (transformer, light, socket, fan, or heater).");

                var tags = new List<string> { c.MainBreakerTag };
                if (!String.IsNullOrWhiteSpace(c.StripTag)) tags.Add(c.StripTag);

                if (c.HasTransformer)
                {
                    RequireNames(c.TransformerTag, c.TransformerDescription);
                    tags.Add(c.TransformerTag);
                    string[] pri = c.PrimaryPins ?? new[] { "1", "2" };
                    string[] sec = c.SecondaryPins ?? new[] { "3", "4" };
                    CheckUtilityTwoPin(pri, "PrimaryPins");
                    CheckUtilityTwoPin(sec, "SecondaryPins");
                    RequireDistinct(pri.Concat(sec).ToArray());
                    if (c.PrimaryFeedNets != null && c.PrimaryFeedNets.Length > 0)
                    {
                        RequireList(c.PrimaryFeedNets, 2, "PrimaryFeedNets");
                        if (c.PrimaryFeedNets.Any(IsProtective))
                            throw new ArgumentException("PrimaryFeedNets must not carry PE (PE must bypass the breaker and transformer).");
                    }
                }

                if (c.HasCabinetLight)
                {
                    RequireNames(c.DoorSwitchTag, c.LightTag, c.LightDescription);
                    tags.Add(c.DoorSwitchTag);
                    tags.Add(c.LightTag);
                    if (!String.IsNullOrWhiteSpace(c.LightBreakerTag))
                    {
                        tags.Add(c.LightBreakerTag);
                        if (c.LightBreakerPoles < 1 || c.LightBreakerPoles > 2)
                            throw new ArgumentOutOfRangeException("LightBreakerPoles", "LightBreakerPoles must be 1 or 2.");
                        CheckBreakerPins(c.LightBreakerPins, c.LightBreakerPoles);
                    }
                    CheckUtilityTwoPin(c.DoorSwitchPins, "DoorSwitchPins");
                    CheckUtilityTwoPin(c.LightPins, "LightPins");
                }

                if (c.HasServiceSocket)
                {
                    RequireNames(c.SocketTag, c.SocketDescription);
                    tags.Add(c.SocketTag);
                    if (!String.IsNullOrWhiteSpace(c.SocketBreakerTag))
                    {
                        tags.Add(c.SocketBreakerTag);
                        if (c.SocketBreakerPoles < 1 || c.SocketBreakerPoles > 2)
                            throw new ArgumentOutOfRangeException("SocketBreakerPoles", "SocketBreakerPoles must be 1 or 2.");
                        CheckBreakerPins(c.SocketBreakerPins, c.SocketBreakerPoles);
                    }
                    CheckUtilityLoadPins(c.SocketPins, true, "SocketPins");
                }

                if (c.HasCoolingFan)
                {
                    RequireNames(c.FanThermostatTag, c.FanTag, c.FanDescription);
                    tags.Add(c.FanThermostatTag);
                    tags.Add(c.FanTag);
                    if (!String.IsNullOrWhiteSpace(c.FanBreakerTag))
                    {
                        tags.Add(c.FanBreakerTag);
                        if (c.FanBreakerPoles < 1 || c.FanBreakerPoles > 2)
                            throw new ArgumentOutOfRangeException("FanBreakerPoles", "FanBreakerPoles must be 1 or 2.");
                        CheckBreakerPins(c.FanBreakerPins, c.FanBreakerPoles);
                    }
                    CheckUtilityTwoPin(c.FanThermostatPins, "FanThermostatPins");
                    CheckUtilityLoadPins(c.FanPins, false, "FanPins");
                }

                if (c.HasCabinetHeater)
                {
                    RequireNames(c.HeaterThermostatTag, c.HeaterTag, c.HeaterDescription);
                    tags.Add(c.HeaterThermostatTag);
                    tags.Add(c.HeaterTag);
                    if (!String.IsNullOrWhiteSpace(c.HeaterBreakerTag))
                    {
                        tags.Add(c.HeaterBreakerTag);
                        if (c.HeaterBreakerPoles < 1 || c.HeaterBreakerPoles > 2)
                            throw new ArgumentOutOfRangeException("HeaterBreakerPoles", "HeaterBreakerPoles must be 1 or 2.");
                        CheckBreakerPins(c.HeaterBreakerPins, c.HeaterBreakerPoles);
                    }
                    CheckUtilityTwoPin(c.HeaterThermostatPins, "HeaterThermostatPins");
                    CheckUtilityLoadPins(c.HeaterPins, false, "HeaterPins");
                }

                RequireDistinct(tags.ToArray());
            }

            private static Function PlaceControlTransformer(Page page, CircuitBlockResult result,
                CabinetUtilityConfig c, double xL, double xN, double topY, double grid,
                out PointD[] priPts, out PointD[] secPts)
            {
                string[] priPins = c.PrimaryPins ?? new[] { "1", "2" };
                string[] secPins = c.SecondaryPins ?? new[] { "3", "4" };
                string[] allPins = priPins.Concat(secPins).ToArray();

                var tx = TryPlaceIecSymbol(page, c.TransformerTag, new[] { "T", "T1", "T1_1" }, 0,
                    new PointD(xL, topY - 2 * grid), c.TransformerDescription, c.TransformerPart,
                    allPins, true, String.IsNullOrWhiteSpace(c.TransformerPart));

                if (tx != null && tx.Pins.Length == 4)
                {
                    var up = DirectionPins(tx, PinBase.Directions.Up, 4);
                    var down = DirectionPins(tx, PinBase.Directions.Down, 4);
                    if (up.Length == 2 && down.Length == 2)
                    {
                        AlignPin(tx, up[0], new PointD(xL, topY));
                        tx.Properties.FUNC_CONNECTIONDESIGNATION[up[0] + 1] = priPins[0];
                        tx.Properties.FUNC_CONNECTIONDESIGNATION[up[1] + 1] = priPins[1];
                        tx.Properties.FUNC_CONNECTIONDESIGNATION[down[0] + 1] = secPins[0];
                        tx.Properties.FUNC_CONNECTIONDESIGNATION[down[1] + 1] = secPins[1];
                        StripDuplicatePinLabels(tx);
                        ArrangeLeftLabels(tx, xL - tx.Location.X - 6, 4);
                        result.Functions.Add(tx);
                        priPts = new[] { PinPoint(tx, up[0]), PinPoint(tx, up[1]) };
                        secPts = new[] { PinPoint(tx, down[0]), PinPoint(tx, down[1]) };
                        result.Ports["transformer.pri.0"] = priPts[0];
                        result.Ports["transformer.pri.1"] = priPts[1];
                        result.Ports["transformer.sec.0"] = secPts[0];
                        result.Ports["transformer.sec.1"] = secPts[1];
                        return tx;
                    }
                }
                RemoveOrphanSafe(tx);

                // Fallback: native device box with 2 top primary DCP pins and 2 bottom secondary DCP pins.
                double boxBottom = topY - 4 * grid;
                var box = AddDeviceBox(page, c.TransformerTag,
                    new PointD(xL - grid, boxBottom), new PointD(xN + grid, topY),
                    c.TransformerDescription, c.TransformerPart);
                if (String.IsNullOrWhiteSpace(c.TransformerPart))
                    MarkPending(box, c.TransformerDescription, new PointD(2, -3));
                ArrangeLeftLabels(box, xL - grid - box.Location.X - 4, 2 * grid);
                result.Functions.Add(box);

                var p0 = PlaceBoxPin(page, result, c.TransformerTag, priPins[0], new PointD(xL, topY), true, "transformer.pri.0");
                var p1 = PlaceBoxPin(page, result, c.TransformerTag, priPins[1], new PointD(xN, topY), true, "transformer.pri.1");
                var s0 = PlaceBoxPin(page, result, c.TransformerTag, secPins[0], new PointD(xL, boxBottom), false, "transformer.sec.0");
                var s1 = PlaceBoxPin(page, result, c.TransformerTag, secPins[1], new PointD(xN, boxBottom), false, "transformer.sec.1");
                priPts = new[] { PinPoint(p0, 0), PinPoint(p1, 0) };
                secPts = new[] { PinPoint(s0, 0), PinPoint(s1, 0) };
                return box;
            }

            private static Function PlaceMaintenanceSocket(Page page, CircuitBlockResult result,
                CabinetUtilityConfig c, double xL, double xN, double xPe, double topY, double grid,
                out PointD pinL, out PointD pinN, out PointD pinPe)
            {
                string[] pins = c.SocketPins ?? new[] { "L", "N", "PE" };
                var sock = TryPlaceIecSymbol(page, c.SocketTag, new[] { "XU", "X" }, 0,
                    new PointD(xL, topY), c.SocketDescription, c.SocketPart,
                    pins, true, String.IsNullOrWhiteSpace(c.SocketPart));

                if (sock != null && sock.Pins.Length == 3)
                {
                    var up = DirectionPins(sock, PinBase.Directions.Up, 3);
                    if (up.Length == 3)
                    {
                        AlignPin(sock, up[0], new PointD(xL, topY));
                        sock.Properties.FUNC_CONNECTIONDESIGNATION[up[0] + 1] = pins[0];
                        sock.Properties.FUNC_CONNECTIONDESIGNATION[up[1] + 1] = pins[1];
                        sock.Properties.FUNC_CONNECTIONDESIGNATION[up[2] + 1] = pins[2];
                        StripDuplicatePinLabels(sock);
                        ArrangeLeftLabels(sock, xL - sock.Location.X - 6, 4);
                        result.Functions.Add(sock);
                        pinL = PinPoint(sock, up[0]);
                        pinN = PinPoint(sock, up[1]);
                        pinPe = PinPoint(sock, up[2]);
                        result.Ports["socket.L"] = pinL;
                        result.Ports["socket.N"] = pinN;
                        result.Ports["socket.PE"] = pinPe;
                        return sock;
                    }
                }
                RemoveOrphanSafe(sock);

                // Fallback: native device box with 3 upward DCP pins (L, N, PE).
                double boxBottom = topY - 4 * grid;
                var box = AddDeviceBox(page, c.SocketTag,
                    new PointD(xL - grid, boxBottom), new PointD(xPe + grid, topY),
                    c.SocketDescription, c.SocketPart);
                if (String.IsNullOrWhiteSpace(c.SocketPart))
                    MarkPending(box, c.SocketDescription, new PointD(2, -3));
                ArrangeLeftLabels(box, xL - grid - box.Location.X - 4, 2 * grid);
                result.Functions.Add(box);

                var pL = PlaceBoxPin(page, result, c.SocketTag, pins[0], new PointD(xL, topY), true, "socket.L");
                var pN = PlaceBoxPin(page, result, c.SocketTag, pins[1], new PointD(xN, topY), true, "socket.N");
                var pPe = PlaceBoxPin(page, result, c.SocketTag, pins[2], new PointD(xPe, topY), true, "socket.PE");
                pinL = PinPoint(pL, 0);
                pinN = PinPoint(pN, 0);
                pinPe = PinPoint(pPe, 0);
                return box;
            }

            private static Function PlaceTwoOrThreePinLoad(Page page, CircuitBlockResult result,
                string tag, string[] symbolCandidates, string description, string partNumber,
                string[] pins, double xL, double topY, double grid, string portPrefix,
                out PointD pinL, out PointD pinN, out bool neutralExitsDown, out PointD? pinPe)
            {
                bool hasPe = pins.Length == 3;
                var device = TryPlaceIecSymbol(page, tag, symbolCandidates, 0,
                    new PointD(xL, topY), description, partNumber, pins, true, String.IsNullOrWhiteSpace(partNumber));

                if (device != null && device.Pins.Length == pins.Length)
                {
                    var up = DirectionPins(device, PinBase.Directions.Up, device.Pins.Length);
                    var down = DirectionPins(device, PinBase.Directions.Down, device.Pins.Length);
                    if (up.Length >= 1 && down.Length >= 1)
                    {
                        AlignPin(device, up[0], new PointD(xL, topY));
                        device.Properties.FUNC_CONNECTIONDESIGNATION[up[0] + 1] = pins[0];
                        device.Properties.FUNC_CONNECTIONDESIGNATION[down[0] + 1] = pins[1];
                        pinL = PinPoint(device, up[0]);
                        pinN = PinPoint(device, down[0]);
                        neutralExitsDown = true;
                        pinPe = null;
                        if (hasPe)
                        {
                            int peIdx = Enumerable.Range(0, device.Pins.Length)
                                .First(i => i != up[0] && i != down[0]);
                            device.Properties.FUNC_CONNECTIONDESIGNATION[peIdx + 1] = pins[2];
                            pinPe = PinPoint(device, peIdx);
                        }
                        StripDuplicatePinLabels(device);
                        ArrangeLeftLabels(device, xL - device.Location.X - 6, 4);
                        result.Functions.Add(device);
                        result.Ports[portPrefix + ".L"] = pinL;
                        result.Ports[portPrefix + ".N"] = pinN;
                        if (pinPe.HasValue) result.Ports[portPrefix + ".PE"] = pinPe.Value;
                        return device;
                    }
                }
                RemoveOrphanSafe(device);

                // Fallback: 2-pin symbol + optional separate PE DCP pin, or native device box.
                if (hasPe)
                {
                    var twoPin = TryPlaceIecSymbol(page, tag, symbolCandidates, 0,
                        new PointD(xL, topY), description, partNumber, new[] { pins[0], pins[1] },
                        true, String.IsNullOrWhiteSpace(partNumber));
                    if (twoPin != null && twoPin.Pins.Length == 2)
                    {
                        var up2 = DirectionPins(twoPin, PinBase.Directions.Up, 2);
                        var down2 = DirectionPins(twoPin, PinBase.Directions.Down, 2);
                        if (up2.Length == 1 && down2.Length == 1)
                        {
                            try
                            {
                                ConfigureVerticalTwoPin(twoPin, new[] { pins[0], pins[1] }, new PointD(xL, topY));
                                ArrangeLeftLabels(twoPin, xL - twoPin.Location.X - 6, 4);
                                result.Functions.Add(twoPin);
                                pinL = PinPoint(twoPin, up2[0]);
                                pinN = PinPoint(twoPin, down2[0]);
                                neutralExitsDown = true;
                                var peDcp = PlaceBoxPin(page, result, tag, pins[2], new PointD(xL + 2 * grid, topY), true, portPrefix + ".PE");
                                pinPe = PinPoint(peDcp, 0);
                                result.Ports[portPrefix + ".L"] = pinL;
                                result.Ports[portPrefix + ".N"] = pinN;
                                return twoPin;
                            }
                            catch (InvalidOperationException) { }
                        }
                    }
                    RemoveOrphanSafe(twoPin);
                }

                double boxBottom = topY - 4 * grid;
                var box = AddDeviceBox(page, tag,
                    new PointD(xL - grid, boxBottom), new PointD(xL + (hasPe ? 3 : 1) * grid, topY),
                    description, partNumber);
                if (String.IsNullOrWhiteSpace(partNumber))
                    MarkPending(box, description, new PointD(2, -3));
                ArrangeLeftLabels(box, xL - grid - box.Location.X - 4, 2 * grid);
                result.Functions.Add(box);

                var bL = PlaceBoxPin(page, result, tag, pins[0], new PointD(xL, topY), true, portPrefix + ".L");
                var bN = PlaceBoxPin(page, result, tag, pins[1], new PointD(xL, boxBottom), false, portPrefix + ".N");
                pinL = PinPoint(bL, 0);
                pinN = PinPoint(bN, 0);
                neutralExitsDown = true;
                pinPe = null;
                if (hasPe)
                {
                    var bPe = PlaceBoxPin(page, result, tag, pins[2], new PointD(xL + 2 * grid, topY), true, portPrefix + ".PE");
                    pinPe = PinPoint(bPe, 0);
                }
                return box;
            }

            private static void RouteTwoPoleReturn(Page page, double nColX, double stripY, bool hasStrip,
                CabinetUtilityConfig c, ref int neutralTermSeq, string loadDescription, PointD loadNeutralPin,
                double grid, CircuitBlockResult result, string utilNeutralNet)
            {
                if (hasStrip)
                {
                    PlaceAlignedTerminal(page, result, c.StripTag,
                        "N" + (neutralTermSeq++).ToString(CultureInfo.InvariantCulture), new PointD(nColX, stripY),
                        TerminalKind.Neutral, loadDescription + " N", c.NeutralFunctionDefinition);
                }
                double turnY = loadNeutralPin.Y - 2 * grid;
                AddCorner(page, new PointD(nColX, turnY), false, true);
                AddCorner(page, new PointD(loadNeutralPin.X, turnY), true, true);
                AddWireNumber(page, utilNeutralNet, new PointD(nColX, (stripY + turnY) / 2.0), "LBU");
            }

            internal static CircuitBlockResult BuildUtilityPage(Page page, CabinetUtilityConfig c)
            {
                TerminalStrip ignored;
                return BuildUtilityPageInternal(page, c, out ignored);
            }

            private static CircuitBlockResult BuildUtilityPageInternal(Page page, CabinetUtilityConfig c,
                out TerminalStrip finalizedStrip)
            {
                if (page == null) throw new ArgumentNullException("page");
                ValidateUtility(c);
                finalizedStrip = null;

                double grid = c.GridMm;
                double left = c.BottomLeft.X;
                double right = c.TopRight.X;
                double top = SnapDown(c.TopRight.Y, grid);
                double bottom = SnapUp(c.BottomLeft.Y, grid);
                if (top - bottom < 44 * grid)
                    throw new ArgumentException("Insufficient vertical frame height for cabinet utility page.");

                // Identify enabled downstream utility branches (left-to-right order).
                var branchKinds = new List<string>();
                if (c.HasCabinetLight) branchKinds.Add("light");
                if (c.HasServiceSocket) branchKinds.Add("socket");
                if (c.HasCoolingFan) branchKinds.Add("fan");
                if (c.HasCabinetHeater) branchKinds.Add("heater");

                int totalSlots = 1 + branchKinds.Count;
                double usableLeft = SnapUp(left + 8 * grid, grid);
                double usableRight = SnapDown(right - 4 * grid, grid);
                if (usableRight - usableLeft < 16 * grid)
                    throw new ArgumentException("Insufficient horizontal frame width for cabinet utility page.");

                // Compute clean grid-snapped column origins for Main Infeed + enabled branches.
                double[] slotXs = new double[totalSlots];
                if (totalSlots == 1)
                {
                    slotXs[0] = SnapNearest((usableLeft + usableRight) / 2.0 - 2 * grid, grid);
                }
                else
                {
                    double minSpan = 0;
                    var widths = new double[totalSlots];
                    widths[0] = 6 * grid;
                    for (int i = 0; i < branchKinds.Count; i++)
                    {
                        string k = branchKinds[i];
                        bool twoPole = (k == "light" && !String.IsNullOrWhiteSpace(c.LightBreakerTag) && c.LightBreakerPoles == 2) ||
                            (k == "socket" && !String.IsNullOrWhiteSpace(c.SocketBreakerTag) && c.SocketBreakerPoles == 2) ||
                            (k == "fan" && !String.IsNullOrWhiteSpace(c.FanBreakerTag) && c.FanBreakerPoles == 2) ||
                            (k == "heater" && !String.IsNullOrWhiteSpace(c.HeaterBreakerTag) && c.HeaterBreakerPoles == 2);
                        bool hasPePin = k == "socket" ||
                            (k == "fan" && c.FanPins != null && c.FanPins.Length == 3) ||
                            (k == "heater" && c.HeaterPins != null && c.HeaterPins.Length == 3);
                        if (twoPole && hasPePin) widths[i + 1] = 8 * grid;
                        else if (twoPole || k == "socket") widths[i + 1] = 6 * grid;
                        else if (hasPePin) widths[i + 1] = 4 * grid;
                        else widths[i + 1] = 2 * grid;
                    }
                    double minGap = 9 * grid;
                    for (int i = 0; i < totalSlots; i++) minSpan += widths[i];
                    minSpan += (totalSlots - 1) * minGap;
                    if (minSpan > usableRight - usableLeft + Tolerance)
                        throw new ArgumentException("Cabinet utility page width is too narrow for all selected circuits.");

                    double gap = Math.Min(15 * grid,
                        SnapDown((usableRight - usableLeft - widths.Sum()) / (totalSlots - 1), grid));
                    if (gap < minGap) gap = minGap;
                    double totalWidth = widths.Sum() + (totalSlots - 1) * gap;
                    double startX = SnapNearest(usableLeft + (usableRight - usableLeft - totalWidth) / 2.0, grid);
                    startX = Math.Max(usableLeft, Math.Min(usableRight - totalWidth, startX));
                    double cursor = startX;
                    for (int i = 0; i < totalSlots; i++)
                    {
                        slotXs[i] = SnapNearest(cursor, grid);
                        cursor += widths[i] + gap;
                    }
                }

                // Vertical tiers (grid-snapped, zero overlap).
                double topRefY = top - 2 * grid;
                double mainBrkY = top - 8 * grid;
                double txTopY = top - 13 * grid;
                double busLY = c.HasTransformer ? top - 20 * grid : top - 15 * grid;
                double busNY = busLY - 2 * grid;
                double busPeY = busNY - 2 * grid;
                double branchBrkY = busPeY - 5 * grid;
                double stripY = branchBrkY - 5 * grid;
                double switchY = stripY - 5 * grid;
                double loadY = switchY - 6 * grid;
                double returnNY = bottom + 3 * grid;

                bool hasStrip = !String.IsNullOrWhiteSpace(c.StripTag);
                var result = new CircuitBlockResult();

                // ---------------------------------------------------------------------
                // Column 0: Incoming L / N / PE -> Main Breaker -> Optional Transformer
                // ---------------------------------------------------------------------
                double mainX = slotXs[0];
                string inPhase = c.HasTransformer && c.PrimaryFeedNets != null && c.PrimaryFeedNets.Length == 2
                    ? c.PrimaryFeedNets[0] : c.IncomingPhaseNet;
                string inNeutral = c.HasTransformer && c.PrimaryFeedNets != null && c.PrimaryFeedNets.Length == 2
                    ? c.PrimaryFeedNets[1] : c.IncomingNeutralNet;
                string utilPhaseNet = c.HasTransformer
                    ? (String.IsNullOrWhiteSpace(c.SecondaryPhaseNet) ? "220L" : c.SecondaryPhaseNet)
                    : c.IncomingPhaseNet;
                string utilNeutralNet = c.HasTransformer
                    ? (String.IsNullOrWhiteSpace(c.SecondaryNeutralNet) ? c.IncomingNeutralNet : c.SecondaryNeutralNet)
                    : c.IncomingNeutralNet;

                var mainBreaker = AddBreaker(page, c.MainBreakerTag, new PointD(mainX, mainBrkY),
                    c.MainBreakerPoles, c.MainBreakerPart, c.MainBreakerDescription, c.MainBreakerPins,
                    pendingArticle: String.IsNullOrWhiteSpace(c.MainBreakerPart));
                int[] mainUp, mainDown;
                ConfigurePoleDevice(mainBreaker, c.MainBreakerPoles, new PointD(mainX, mainBrkY),
                    c.MainBreakerPins, out mainUp, out mainDown);
                ArrangeLeftLabels(mainBreaker, mainX - mainBreaker.Location.X - 6, 4);
                result.Functions.Add(mainBreaker);

                double inLX = PinPoint(mainBreaker, mainUp[0]).X;
                double inNX = c.MainBreakerPoles == 2
                    ? PinPoint(mainBreaker, mainUp[1]).X
                    : inLX + 2 * grid;
                double inPeX = inNX + 2 * grid;

                // Incoming interruption points (PE ALWAYS bypasses MainBreaker!)
                var ipL = AddInterruptionUp(page, inPhase, new PointD(inLX, topRefY));
                var ipN = AddInterruptionUp(page, inNeutral, new PointD(inNX, topRefY - 2 * grid));
                var ipPe = AddInterruptionUp(page, c.EarthNet, new PointD(inPeX, topRefY));
                result.Interruptions.Add(ipL);
                result.Interruptions.Add(ipN);
                result.Interruptions.Add(ipPe);
                result.Ports["in.L"] = ipL.Location;
                result.Ports["in.N"] = ipN.Location;
                result.Ports["in.PE"] = ipPe.Location;

                AddWireNumber(page, inPhase, new PointD(inLX, (topRefY + PinPoint(mainBreaker, mainUp[0]).Y) / 2.0), "BK");
                string inNeutralColor = c.HasTransformer && c.PrimaryFeedNets != null && c.PrimaryFeedNets.Length == 2
                    ? (StandardWireColor(inNeutral) ?? "BK") : "LBU";
                double nLabelY = c.MainBreakerPoles == 2
                    ? (topRefY - 2 * grid + PinPoint(mainBreaker, mainUp[1]).Y) / 2.0
                    : mainBrkY;
                AddWireNumber(page, inNeutral, new PointD(inNX, nLabelY), inNeutralColor);
                AddWireNumber(page, c.EarthNet, new PointD(inPeX, mainBrkY), "GNYE");

                double trunkLX = inLX;
                double trunkNX = inNX;
                double trunkPeX = inPeX;

                if (c.HasTransformer)
                {
                    PointD[] priPts, secPts;
                    PlaceControlTransformer(page, result, c, inLX, inNX, txTopY, grid, out priPts, out secPts);
                    PointD[] feedPts = c.MainBreakerPoles == 2
                        ? new[] { PinPoint(mainBreaker, mainDown[0]), PinPoint(mainBreaker, mainDown[1]) }
                        : new[] { PinPoint(mainBreaker, mainDown[0]), new PointD(inNX, PinPoint(mainBreaker, mainDown[0]).Y) };
                    FanLanes(page, feedPts, priPts);
                    trunkLX = secPts[0].X;
                    trunkNX = secPts[1].X;
                    if (branchKinds.Count == 0)
                    {
                        var outL = AddInterruptionDown(page, utilPhaseNet, new PointD(trunkLX, returnNY));
                        var outN = AddInterruptionDown(page, utilNeutralNet, new PointD(trunkNX, returnNY));
                        var outPe = AddInterruptionDown(page, c.EarthNet, new PointD(trunkPeX, returnNY));
                        result.Interruptions.Add(outL);
                        result.Interruptions.Add(outN);
                        result.Interruptions.Add(outPe);
                        AddWireNumber(page, utilPhaseNet, new PointD(trunkLX, (secPts[0].Y + returnNY) / 2.0), "BK");
                        AddWireNumber(page, utilNeutralNet, new PointD(trunkNX, (secPts[1].Y + returnNY) / 2.0), "LBU");
                        AddWireNumber(page, c.EarthNet, new PointD(trunkPeX, (busPeY + returnNY) / 2.0), "GNYE");
                        result.Ports["transformer.out.L"] = outL.Location;
                        result.Ports["transformer.out.N"] = outN.Location;
                        result.Ports["transformer.out.PE"] = outPe.Location;
                        return result;
                    }
                }

                // Track horizontal bus taps across all downstream columns.
                var topLTaps = new List<double>();
                var topNTaps = new List<double>();
                var topPeTaps = new List<double>();
                var bottomNReturns = new List<double>();
                int feedTermSeq = 1;
                int neutralTermSeq = 1;
                int peTermSeq = 1;

                for (int bIdx = 0; bIdx < branchKinds.Count; bIdx++)
                {
                    string kind = branchKinds[bIdx];
                    double colX = slotXs[bIdx + 1];

                    if (kind == "light")
                    {
                        double lX = colX;
                        double? twoPoleNX = null;
                        topLTaps.Add(lX);
                        if (!String.IsNullOrWhiteSpace(c.LightBreakerTag))
                        {
                            var brk = AddBreaker(page, c.LightBreakerTag, new PointD(lX, branchBrkY),
                                c.LightBreakerPoles, c.LightBreakerPart, "照明支路断路器", c.LightBreakerPins,
                                pendingArticle: String.IsNullOrWhiteSpace(c.LightBreakerPart));
                            int[] bUp, bDown;
                            ConfigurePoleDevice(brk, c.LightBreakerPoles, new PointD(lX, branchBrkY),
                                c.LightBreakerPins, out bUp, out bDown);
                            ArrangeLeftLabels(brk, lX - brk.Location.X - 6, 4);
                            result.Functions.Add(brk);
                            result.Ports["light.breaker"] = PinPoint(brk, bUp[0]);
                            if (c.LightBreakerPoles == 2)
                            {
                                twoPoleNX = PinPoint(brk, bUp[1]).X;
                                topNTaps.Add(twoPoleNX.Value);
                            }
                        }
                        if (hasStrip)
                        {
                            string tNum = (feedTermSeq++).ToString(CultureInfo.InvariantCulture);
                            PlaceAlignedTerminal(page, result, c.StripTag, tNum, new PointD(lX, stripY),
                                TerminalKind.FeedThrough, c.LightDescription + " L", null);
                        }

                        string[] swPins = c.DoorSwitchPins ?? (c.DoorSwitchNormallyClosed ? new[] { "11", "12" } : new[] { "13", "14" });
                        var doorSw = PlaceDevice(page, c.DoorSwitchTag, "IEC_symbol",
                            c.DoorSwitchNormallyClosed ? "O" : "S", 0, new PointD(lX, switchY),
                            "柜门行程开关", c.DoorSwitchPart, swPins, true, "1", String.IsNullOrWhiteSpace(c.DoorSwitchPart));
                        ConfigureVerticalTwoPin(doorSw, swPins, new PointD(lX, switchY));
                        ArrangeLeftLabels(doorSw, lX - doorSw.Location.X - 6, 4);
                        result.Functions.Add(doorSw);
                        result.Ports["light.switch"] = PinPoint(doorSw, 0);

                        string[] lampPins = c.LightPins ?? new[] { "X1", "X2" };
                        PointD pL, pN;
                        bool nDown;
                        PointD? pPe;
                        PlaceTwoOrThreePinLoad(page, result, c.LightTag, new[] { "H", "EL" },
                            c.LightDescription, c.LightPart, lampPins, lX, loadY, grid, "light",
                            out pL, out pN, out nDown, out pPe);
                        if (twoPoleNX.HasValue)
                        {
                            RouteTwoPoleReturn(page, twoPoleNX.Value, stripY, hasStrip, c, ref neutralTermSeq,
                                c.LightDescription, pN, grid, result, utilNeutralNet);
                        }
                        else
                        {
                            AddWireNumber(page, utilNeutralNet, new PointD(pN.X, (pN.Y + returnNY) / 2.0), "LBU");
                            bottomNReturns.Add(pN.X);
                        }
                    }
                    else if (kind == "socket")
                    {
                        double sockLX = colX;
                        double sockNX = colX + 2 * grid;
                        double sockPeX = colX + 4 * grid;
                        double laneLX = sockLX;
                        double laneNX = sockNX;
                        double lanePeX = sockPeX;

                        if (!String.IsNullOrWhiteSpace(c.SocketBreakerTag))
                        {
                            var sBrk = AddBreaker(page, c.SocketBreakerTag, new PointD(sockLX, branchBrkY),
                                c.SocketBreakerPoles, c.SocketBreakerPart, "插座支路断路器", c.SocketBreakerPins,
                                pendingArticle: String.IsNullOrWhiteSpace(c.SocketBreakerPart));
                            int[] sUp, sDown;
                            ConfigurePoleDevice(sBrk, c.SocketBreakerPoles, new PointD(sockLX, branchBrkY),
                                c.SocketBreakerPins, out sUp, out sDown);
                            ArrangeLeftLabels(sBrk, sockLX - sBrk.Location.X - 6, 4);
                            result.Functions.Add(sBrk);
                            result.Ports["socket.breaker"] = PinPoint(sBrk, sUp[0]);
                            laneLX = PinPoint(sBrk, sUp[0]).X;
                            if (c.SocketBreakerPoles == 2)
                            {
                                laneNX = PinPoint(sBrk, sUp[1]).X;
                                lanePeX = laneNX + 2 * grid;
                            }
                        }

                        // Socket L & N tap top buses; PE taps busPeY directly, ALWAYS bypassing SocketBreaker!
                        topLTaps.Add(laneLX);
                        topNTaps.Add(laneNX);
                        topPeTaps.Add(lanePeX);

                        if (hasStrip)
                        {
                            PlaceAlignedTerminal(page, result, c.StripTag,
                                (feedTermSeq++).ToString(CultureInfo.InvariantCulture), new PointD(laneLX, stripY),
                                TerminalKind.FeedThrough, c.SocketDescription + " L", null);
                            PlaceAlignedTerminal(page, result, c.StripTag,
                                "N" + (neutralTermSeq++).ToString(CultureInfo.InvariantCulture), new PointD(laneNX, stripY),
                                TerminalKind.Neutral, c.SocketDescription + " N", c.NeutralFunctionDefinition);
                            PlaceAlignedTerminal(page, result, c.StripTag,
                                "PE" + (peTermSeq++).ToString(CultureInfo.InvariantCulture), new PointD(lanePeX, stripY),
                                TerminalKind.ProtectiveEarth, c.SocketDescription + " PE", c.EarthFunctionDefinition);
                        }

                        PointD sPinL, sPinN, sPinPe;
                        PlaceMaintenanceSocket(page, result, c, laneLX, laneLX + 2 * grid, laneLX + 4 * grid,
                            loadY, grid, out sPinL, out sPinN, out sPinPe);

                        double fanStartY = hasStrip ? stripY - 2 * grid : branchBrkY - 3 * grid;
                        FanLanes(page,
                            new[] { new PointD(laneLX, fanStartY), new PointD(laneNX, fanStartY), new PointD(lanePeX, fanStartY) },
                            new[] { sPinL, sPinN, sPinPe });

                        AddWireNumber(page, utilPhaseNet, new PointD(laneLX, (busLY + branchBrkY) / 2.0), "BK");
                        AddWireNumber(page, utilNeutralNet, new PointD(laneNX, (busNY + branchBrkY) / 2.0), "LBU");
                        AddWireNumber(page, c.EarthNet, new PointD(lanePeX, branchBrkY), "GNYE");
                    }
                    else if (kind == "fan")
                    {
                        double lX = colX;
                        double? twoPoleNX = null;
                        topLTaps.Add(lX);
                        if (!String.IsNullOrWhiteSpace(c.FanBreakerTag))
                        {
                            var fBrk = AddBreaker(page, c.FanBreakerTag, new PointD(lX, branchBrkY),
                                c.FanBreakerPoles, c.FanBreakerPart, "风扇支路断路器", c.FanBreakerPins,
                                pendingArticle: String.IsNullOrWhiteSpace(c.FanBreakerPart));
                            int[] fUp, fDown;
                            ConfigurePoleDevice(fBrk, c.FanBreakerPoles, new PointD(lX, branchBrkY),
                                c.FanBreakerPins, out fUp, out fDown);
                            ArrangeLeftLabels(fBrk, lX - fBrk.Location.X - 6, 4);
                            result.Functions.Add(fBrk);
                            result.Ports["fan.breaker"] = PinPoint(fBrk, fUp[0]);
                            if (c.FanBreakerPoles == 2)
                            {
                                twoPoleNX = PinPoint(fBrk, fUp[1]).X;
                                topNTaps.Add(twoPoleNX.Value);
                            }
                        }
                        if (hasStrip)
                        {
                            PlaceAlignedTerminal(page, result, c.StripTag,
                                (feedTermSeq++).ToString(CultureInfo.InvariantCulture), new PointD(lX, stripY),
                                TerminalKind.FeedThrough, c.FanDescription + " L", null);
                        }

                        string[] thPins = c.FanThermostatPins ?? (c.FanThermostatNormallyClosed ? new[] { "11", "12" } : new[] { "13", "14" });
                        var thermo = PlaceDevice(page, c.FanThermostatTag, "IEC_symbol",
                            c.FanThermostatNormallyClosed ? "O" : "S", 0, new PointD(lX, switchY),
                            "散热温控开关", c.FanThermostatPart, thPins, true, "1", String.IsNullOrWhiteSpace(c.FanThermostatPart));
                        ConfigureVerticalTwoPin(thermo, thPins, new PointD(lX, switchY));
                        ArrangeLeftLabels(thermo, lX - thermo.Location.X - 6, 4);
                        result.Functions.Add(thermo);
                        result.Ports["fan.thermostat"] = PinPoint(thermo, 0);

                        string[] fanPins = c.FanPins ?? new[] { "1", "2" };
                        string[] fanSyms = fanPins.Length == 3 ? new[] { "M1_1", "M1" } : new[] { "M1", "M1_1" };
                        PointD pL, pN;
                        bool nDown;
                        PointD? pPe;
                        PlaceTwoOrThreePinLoad(page, result, c.FanTag, fanSyms,
                            c.FanDescription, c.FanPart, fanPins, lX, loadY, grid, "fan",
                            out pL, out pN, out nDown, out pPe);
                        if (twoPoleNX.HasValue)
                        {
                            RouteTwoPoleReturn(page, twoPoleNX.Value, stripY, hasStrip, c, ref neutralTermSeq,
                                c.FanDescription, pN, grid, result, utilNeutralNet);
                        }
                        else
                        {
                            AddWireNumber(page, utilNeutralNet, new PointD(pN.X, (pN.Y + returnNY) / 2.0), "LBU");
                            bottomNReturns.Add(pN.X);
                        }

                        if (pPe.HasValue)
                        {
                            double minPeX = twoPoleNX.HasValue ? twoPoleNX.Value + 2 * grid : lX + 2 * grid;
                            double fanPeX = pPe.Value.X >= minPeX - Tolerance ? pPe.Value.X : minPeX;
                            topPeTaps.Add(fanPeX);
                            if (hasStrip)
                            {
                                PlaceAlignedTerminal(page, result, c.StripTag,
                                    "PE" + (peTermSeq++).ToString(CultureInfo.InvariantCulture), new PointD(fanPeX, stripY),
                                    TerminalKind.ProtectiveEarth, c.FanDescription + " PE", c.EarthFunctionDefinition);
                            }
                            AddWireNumber(page, c.EarthNet, new PointD(fanPeX, switchY), "GNYE");
                            if (Math.Abs(pPe.Value.X - fanPeX) > Tolerance)
                            {
                                double bendY = pPe.Value.Y + grid;
                                PlaceCornerBetween(page, new PointD(fanPeX, busPeY), new PointD(fanPeX, bendY), new PointD(pPe.Value.X, bendY));
                                PlaceCornerBetween(page, new PointD(fanPeX, bendY), new PointD(pPe.Value.X, bendY), pPe.Value);
                            }
                        }
                    }
                    else if (kind == "heater")
                    {
                        double lX = colX;
                        double? twoPoleNX = null;
                        topLTaps.Add(lX);
                        if (!String.IsNullOrWhiteSpace(c.HeaterBreakerTag))
                        {
                            var hBrk = AddBreaker(page, c.HeaterBreakerTag, new PointD(lX, branchBrkY),
                                c.HeaterBreakerPoles, c.HeaterBreakerPart, "加热支路断路器", c.HeaterBreakerPins,
                                pendingArticle: String.IsNullOrWhiteSpace(c.HeaterBreakerPart));
                            int[] hUp, hDown;
                            ConfigurePoleDevice(hBrk, c.HeaterBreakerPoles, new PointD(lX, branchBrkY),
                                c.HeaterBreakerPins, out hUp, out hDown);
                            ArrangeLeftLabels(hBrk, lX - hBrk.Location.X - 6, 4);
                            result.Functions.Add(hBrk);
                            result.Ports["heater.breaker"] = PinPoint(hBrk, hUp[0]);
                            if (c.HeaterBreakerPoles == 2)
                            {
                                twoPoleNX = PinPoint(hBrk, hUp[1]).X;
                                topNTaps.Add(twoPoleNX.Value);
                            }
                        }
                        if (hasStrip)
                        {
                            PlaceAlignedTerminal(page, result, c.StripTag,
                                (feedTermSeq++).ToString(CultureInfo.InvariantCulture), new PointD(lX, stripY),
                                TerminalKind.FeedThrough, c.HeaterDescription + " L", null);
                        }

                        string[] thPins = c.HeaterThermostatPins ?? (c.HeaterThermostatNormallyClosed ? new[] { "11", "12" } : new[] { "13", "14" });
                        var hThermo = PlaceDevice(page, c.HeaterThermostatTag, "IEC_symbol",
                            c.HeaterThermostatNormallyClosed ? "O" : "S", 0, new PointD(lX, switchY),
                            "防凝露温湿度开关", c.HeaterThermostatPart, thPins, true, "1", String.IsNullOrWhiteSpace(c.HeaterThermostatPart));
                        ConfigureVerticalTwoPin(hThermo, thPins, new PointD(lX, switchY));
                        ArrangeLeftLabels(hThermo, lX - hThermo.Location.X - 6, 4);
                        result.Functions.Add(hThermo);
                        result.Ports["heater.thermostat"] = PinPoint(hThermo, 0);

                        string[] heaterPins = c.HeaterPins ?? new[] { "1", "2" };
                        PointD pL, pN;
                        bool nDown;
                        PointD? pPe;
                        PlaceTwoOrThreePinLoad(page, result, c.HeaterTag, new[] { "R", "R1" },
                            c.HeaterDescription, c.HeaterPart, heaterPins, lX, loadY, grid, "heater",
                            out pL, out pN, out nDown, out pPe);
                        if (twoPoleNX.HasValue)
                        {
                            RouteTwoPoleReturn(page, twoPoleNX.Value, stripY, hasStrip, c, ref neutralTermSeq,
                                c.HeaterDescription, pN, grid, result, utilNeutralNet);
                        }
                        else
                        {
                            AddWireNumber(page, utilNeutralNet, new PointD(pN.X, (pN.Y + returnNY) / 2.0), "LBU");
                            bottomNReturns.Add(pN.X);
                        }

                        if (pPe.HasValue)
                        {
                            double minPeX = twoPoleNX.HasValue ? twoPoleNX.Value + 2 * grid : lX + 2 * grid;
                            double hPeX = pPe.Value.X >= minPeX - Tolerance ? pPe.Value.X : minPeX;
                            topPeTaps.Add(hPeX);
                            if (hasStrip)
                            {
                                PlaceAlignedTerminal(page, result, c.StripTag,
                                    "PE" + (peTermSeq++).ToString(CultureInfo.InvariantCulture), new PointD(hPeX, stripY),
                                    TerminalKind.ProtectiveEarth, c.HeaterDescription + " PE", c.EarthFunctionDefinition);
                            }
                            AddWireNumber(page, c.EarthNet, new PointD(hPeX, switchY), "GNYE");
                            if (Math.Abs(pPe.Value.X - hPeX) > Tolerance)
                            {
                                double bendY = pPe.Value.Y + grid;
                                PlaceCornerBetween(page, new PointD(hPeX, busPeY), new PointD(hPeX, bendY), new PointD(pPe.Value.X, bendY));
                                PlaceCornerBetween(page, new PointD(hPeX, bendY), new PointD(pPe.Value.X, bendY), pPe.Value);
                            }
                        }
                    }
                }

                // Route horizontal distribution rails (L, N, PE, and bottom N return) cleanly with zero dangling stubs.
                PlaceHorizontalBusFromTrunk(page, trunkLX, busLY, topLTaps, false, false);
                result.Ports["bus.L"] = new PointD(trunkLX, busLY);
                AddWireNumber(page, utilPhaseNet, new PointD((trunkLX + topLTaps.Min()) / 2.0, busLY), "BK");

                bool hasBottomN = bottomNReturns.Count > 0;
                if (topNTaps.Count > 0)
                {
                    PlaceHorizontalBusFromTrunk(page, trunkNX, busNY, topNTaps, hasBottomN, false);
                    AddWireNumber(page, utilNeutralNet, new PointD((trunkNX + topNTaps.Min()) / 2.0, busNY), "LBU");
                }
                if (hasBottomN)
                {
                    PlaceHorizontalBusFromTrunk(page, trunkNX, returnNY, bottomNReturns, false, true);
                    AddWireNumber(page, utilNeutralNet, new PointD((trunkNX + bottomNReturns.Min()) / 2.0, returnNY), "LBU");
                }
                result.Ports["bus.N"] = new PointD(trunkNX, hasBottomN ? returnNY : busNY);

                if (topPeTaps.Count > 0)
                {
                    PlaceHorizontalBusFromTrunk(page, trunkPeX, busPeY, topPeTaps, false, false);
                    AddWireNumber(page, c.EarthNet, new PointD((trunkPeX + topPeTaps.Min()) / 2.0, busPeY), "GNYE");
                }
                else if (hasStrip)
                {
                    PlaceAlignedTerminal(page, result, c.StripTag,
                        "PE" + (peTermSeq++).ToString(CultureInfo.InvariantCulture), new PointD(trunkPeX, stripY),
                        TerminalKind.ProtectiveEarth, "柜内保护接地", c.EarthFunctionDefinition);
                    var peOut = AddInterruptionDown(page, c.EarthNet, new PointD(trunkPeX, returnNY));
                    result.Interruptions.Add(peOut);
                }
                else
                {
                    var peOut = AddInterruptionDown(page, c.EarthNet, new PointD(trunkPeX, returnNY));
                    result.Interruptions.Add(peOut);
                }
                result.Ports["bus.PE"] = new PointD(trunkPeX, busPeY);

                // Finalize terminal strip only when terminals were actually placed.
                if (hasStrip && result.Terminals.Count > 0)
                {
                    string stripDesc = String.IsNullOrWhiteSpace(c.StripDescription) ? "柜内辅助端子排" : c.StripDescription;
                    finalizedStrip = FinalizeTerminalStrip(page, c.StripTag, result.Terminals,
                        c.FeedTerminalPart, c.NeutralTerminalPart, c.EarthTerminalPart, stripDesc);
                    result.Ports["strip"] = finalizedStrip.Location;
                }

                return result;
            }

            internal static CabinetUtilityPagesResult BuildUtilityPageSet(Project project, CabinetUtilityBatchConfig config)
            {
                if (project == null) throw new ArgumentNullException("project");
                if (config == null) throw new ArgumentNullException("config");
                RequireNames(config.Plant);
                RequirePositive(config.GridMm, "GridMm");
                if (config.StartPageNumber < 1)
                    throw new ArgumentOutOfRangeException("StartPageNumber", "StartPageNumber must be >= 1.");
                if (config.Pages == null || config.Pages.Length == 0)
                    throw new ArgumentException("Supply at least one cabinet utility page specification.", "config");

                var explicitPages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var spec in config.Pages)
                {
                    if (spec == null || spec.Utility == null)
                        throw new ArgumentException("Each CabinetUtilityPageSpec requires a non-null Utility configuration.");
                    RequireNames(spec.Location, spec.Title);
                    if (spec.PageNumber > 0)
                    {
                        string key = spec.Location.Trim() + "|" + spec.PageNumber.ToString(CultureInfo.InvariantCulture);
                        if (!explicitPages.Add(key))
                            throw new ArgumentException("Duplicate cabinet utility page number " +
                                spec.PageNumber.ToString(CultureInfo.InvariantCulture) + " in location " + spec.Location + ".");
                    }
                }

                // Pre-validate every normalized utility configuration before creating pages.
                var normalized = new List<Tuple<CabinetUtilityPageSpec, CabinetUtilityConfig, int>>();
                var nextByLoc = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var usedPages = new HashSet<string>(explicitPages, StringComparer.OrdinalIgnoreCase);
                foreach (var spec in config.Pages)
                {
                    var eff = CloneUtilityWithArea(spec.Utility, config.BottomLeft, config.TopRight, config.GridMm);
                    ValidateUtility(eff);
                    int pageNum = spec.PageNumber;
                    if (pageNum <= 0)
                    {
                        string locKey = spec.Location.Trim();
                        if (!nextByLoc.TryGetValue(locKey, out pageNum)) pageNum = config.StartPageNumber;
                        while (usedPages.Contains(locKey + "|" + pageNum.ToString(CultureInfo.InvariantCulture)))
                            pageNum++;
                        usedPages.Add(locKey + "|" + pageNum.ToString(CultureInfo.InvariantCulture));
                        nextByLoc[locKey] = pageNum + 1;
                    }
                    normalized.Add(Tuple.Create(spec, eff, pageNum));
                }

                var pages = new List<Page>();
                var blocks = new List<CircuitBlockResult>();
                var strips = new List<TerminalStrip>();
                foreach (var item in normalized)
                {
                    var spec = item.Item1;
                    var eff = item.Item2;
                    int pageNum = item.Item3;
                    var page = CreatePage(project, config.Plant, spec.Location,
                        pageNum.ToString(CultureInfo.InvariantCulture), spec.Title,
                        DocumentTypeManager.DocumentType.Circuit, config.Frame);
                    TerminalStrip strip;
                    var block = BuildUtilityPageInternal(page, eff, out strip);
                    pages.Add(page);
                    blocks.Add(block);
                    if (strip != null) strips.Add(strip);
                }

                return new CabinetUtilityPagesResult
                {
                    Pages = pages.ToArray(),
                    Blocks = blocks.ToArray(),
                    TerminalStrips = strips.ToArray()
                };
            }

            private static CabinetUtilityConfig CloneUtilityWithArea(CabinetUtilityConfig src,
                PointD fallbackBl, PointD fallbackTr, double fallbackGrid)
            {
                if (HasArea(src.BottomLeft, src.TopRight) && src.GridMm > 0) return src;
                return new CabinetUtilityConfig
                {
                    BottomLeft = HasArea(src.BottomLeft, src.TopRight) ? src.BottomLeft : fallbackBl,
                    TopRight = HasArea(src.BottomLeft, src.TopRight) ? src.TopRight : fallbackTr,
                    GridMm = src.GridMm > 0 ? src.GridMm : fallbackGrid,
                    IncomingPhaseNet = src.IncomingPhaseNet,
                    IncomingNeutralNet = src.IncomingNeutralNet,
                    EarthNet = src.EarthNet,
                    MainBreakerTag = src.MainBreakerTag,
                    MainBreakerPart = src.MainBreakerPart,
                    MainBreakerPoles = src.MainBreakerPoles,
                    MainBreakerPins = src.MainBreakerPins,
                    MainBreakerDescription = src.MainBreakerDescription,
                    StripTag = src.StripTag,
                    StripDescription = src.StripDescription,
                    FeedTerminalPart = src.FeedTerminalPart,
                    NeutralTerminalPart = src.NeutralTerminalPart,
                    EarthTerminalPart = src.EarthTerminalPart,
                    NeutralFunctionDefinition = src.NeutralFunctionDefinition,
                    EarthFunctionDefinition = src.EarthFunctionDefinition,
                    HasTransformer = src.HasTransformer,
                    TransformerTag = src.TransformerTag,
                    TransformerPart = src.TransformerPart,
                    TransformerDescription = src.TransformerDescription,
                    PrimaryPins = src.PrimaryPins,
                    SecondaryPins = src.SecondaryPins,
                    PrimaryFeedNets = src.PrimaryFeedNets,
                    SecondaryPhaseNet = src.SecondaryPhaseNet,
                    SecondaryNeutralNet = src.SecondaryNeutralNet,
                    HasCabinetLight = src.HasCabinetLight,
                    LightBreakerTag = src.LightBreakerTag,
                    LightBreakerPart = src.LightBreakerPart,
                    LightBreakerPoles = src.LightBreakerPoles,
                    LightBreakerPins = src.LightBreakerPins,
                    DoorSwitchTag = src.DoorSwitchTag,
                    DoorSwitchPart = src.DoorSwitchPart,
                    DoorSwitchPins = src.DoorSwitchPins,
                    DoorSwitchNormallyClosed = src.DoorSwitchNormallyClosed,
                    LightTag = src.LightTag,
                    LightPart = src.LightPart,
                    LightPins = src.LightPins,
                    LightDescription = src.LightDescription,
                    HasServiceSocket = src.HasServiceSocket,
                    SocketBreakerTag = src.SocketBreakerTag,
                    SocketBreakerPart = src.SocketBreakerPart,
                    SocketBreakerPoles = src.SocketBreakerPoles,
                    SocketBreakerPins = src.SocketBreakerPins,
                    SocketTag = src.SocketTag,
                    SocketPart = src.SocketPart,
                    SocketPins = src.SocketPins,
                    SocketDescription = src.SocketDescription,
                    HasCoolingFan = src.HasCoolingFan,
                    FanBreakerTag = src.FanBreakerTag,
                    FanBreakerPart = src.FanBreakerPart,
                    FanBreakerPoles = src.FanBreakerPoles,
                    FanBreakerPins = src.FanBreakerPins,
                    FanThermostatTag = src.FanThermostatTag,
                    FanThermostatPart = src.FanThermostatPart,
                    FanThermostatPins = src.FanThermostatPins,
                    FanThermostatNormallyClosed = src.FanThermostatNormallyClosed,
                    FanTag = src.FanTag,
                    FanPart = src.FanPart,
                    FanPins = src.FanPins,
                    FanDescription = src.FanDescription,
                    HasCabinetHeater = src.HasCabinetHeater,
                    HeaterBreakerTag = src.HeaterBreakerTag,
                    HeaterBreakerPart = src.HeaterBreakerPart,
                    HeaterBreakerPoles = src.HeaterBreakerPoles,
                    HeaterBreakerPins = src.HeaterBreakerPins,
                    HeaterThermostatTag = src.HeaterThermostatTag,
                    HeaterThermostatPart = src.HeaterThermostatPart,
                    HeaterThermostatPins = src.HeaterThermostatPins,
                    HeaterThermostatNormallyClosed = src.HeaterThermostatNormallyClosed,
                    HeaterTag = src.HeaterTag,
                    HeaterPart = src.HeaterPart,
                    HeaterPins = src.HeaterPins,
                    HeaterDescription = src.HeaterDescription,
                    PinEvidence = src.PinEvidence
                };
            }

            // =========================================================================
            // 3. Generic Multi-Pin Aviation Plug / Prefab Harness Implementation
            // =========================================================================

            internal static string FormatStrandDesignation(HarnessStrandSpec strand, bool useCoreId)
            {
                if (strand == null) throw new ArgumentNullException("strand");
                string lead = useCoreId ? strand.CoreId : strand.SourcePin;
                if (String.IsNullOrWhiteSpace(lead) || String.IsNullOrWhiteSpace(strand.SignalName))
                    throw new ArgumentException("Strand designation requires non-empty pin/core ID and SignalName.", "strand");
                return lead.Trim() + ":" + strand.SignalName.Trim();
            }

            internal static void ValidateHarness(MultiPinHarnessConfig c)
            {
                if (c == null) throw new ArgumentNullException("config");
                RequireValidArea(c.BottomLeft, c.TopRight);
                RequirePositive(c.GridMm, "GridMm");
                RequireDistinct(c.SourceDeviceTag, c.TargetDeviceTag, c.CableTag);
                RequireNames(c.CableType, c.PinEvidence);
                if (c.CoreMap == null) throw new ArgumentNullException("config.CoreMap");
                if (c.Strands == null || c.Strands.Length < 2)
                    throw new ArgumentException("A multi-pin harness requires at least 2 strands.", "config");
                if (c.WireCount > 0 && c.WireCount < c.Strands.Length)
                    throw new ArgumentException("WireCount cannot be smaller than Strands.Length.", "config");

                var sourcePins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var targetPins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var coreIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var designations = new HashSet<string>(StringComparer.Ordinal);

                foreach (var strand in c.Strands)
                {
                    if (strand == null)
                        throw new ArgumentException("Strands array must not contain null entries.", "config");
                    RequireNames(strand.SourcePin, strand.TargetPin, strand.SignalName, strand.CoreId);
                    if (strand.IsShield && strand.IsProtectiveEarth)
                        throw new ArgumentException("A strand cannot be marked both IsShield and IsProtectiveEarth: " + strand.SourcePin + ".");
                    if (!sourcePins.Add(strand.SourcePin.Trim()))
                        throw new ArgumentException("Duplicate SourcePin in harness: " + strand.SourcePin + ".");
                    if (!targetPins.Add(strand.TargetPin.Trim()))
                        throw new ArgumentException("Duplicate TargetPin in harness: " + strand.TargetPin + ".");
                    if (!coreIds.Add(strand.CoreId.Trim()))
                        throw new ArgumentException("Duplicate CoreId in harness: " + strand.CoreId + ".");
                    string desig = FormatStrandDesignation(strand, c.UseCoreIdInDesignation);
                    if (!designations.Add(desig))
                        throw new ArgumentException("Duplicate StrandConnector designation in harness: " + desig + ".");
                }

                if (c.IncludeShield)
                {
                    RequireNames(c.ShieldEarthNet);
                    if (!IsProtective(c.ShieldEarthNet))
                        throw new ArgumentException("ShieldEarthNet must designate protective earth (PE) when IncludeShield is enabled.");
                }
            }

            private static string FormatStrandMetadata(HarnessStrandSpec strand)
            {
                var parts = new List<string> { strand.CoreId.Trim() };
                string color = !String.IsNullOrWhiteSpace(strand.CoreColor)
                    ? strand.CoreColor.Trim()
                    : (strand.IsProtectiveEarth ? "GNYE" : null);
                if (!String.IsNullOrWhiteSpace(color)) parts.Add(color);
                if (!String.IsNullOrWhiteSpace(strand.WireCrossSection)) parts.Add(strand.WireCrossSection.Trim());
                return String.Join(" ", parts.ToArray());
            }

            internal static CircuitBlockResult BuildHarness(Page page, MultiPinHarnessConfig c)
            {
                if (page == null) throw new ArgumentNullException("page");
                ValidateHarness(c);

                double grid = c.GridMm;
                double left = c.BottomLeft.X;
                double right = c.TopRight.X;
                double top = SnapDown(c.TopRight.Y, grid);
                double bottom = SnapUp(c.BottomLeft.Y, grid);
                if (top - bottom < 26 * grid)
                    throw new ArgumentException("Insufficient vertical height for multi-pin StrandConnector harness.");

                int count = c.Strands.Length;
                int shieldStrandIdx = -1;
                for (int i = 0; i < count; i++)
                {
                    if (c.Strands[i].IsShield)
                    {
                        shieldStrandIdx = i;
                        break;
                    }
                }
                bool needsExternalShieldPin = c.IncludeShield && shieldStrandIdx < 0;
                bool interiorShieldStrand = c.IncludeShield && shieldStrandIdx > 0 && shieldStrandIdx < count - 1;

                double leftMargin = 8 * grid;
                double rightMargin = c.IncludeShield ? 10 * grid : 4 * grid;
                double usableLeft = left + leftMargin;
                double usableRight = right - rightMargin;
                if (usableRight <= usableLeft)
                    throw new ArgumentException("Insufficient horizontal width for multi-pin StrandConnector harness.");

                var strandXs = AutoColumns(usableLeft, usableRight, count, grid, 2 * grid, 5 * grid, 2 * grid);
                double strandPitch = count > 1 ? Math.Abs(strandXs[1] - strandXs[0]) : 20.0;
                int mid = count / 2;
                double trunkX = (strandXs[mid - 1] + strandXs[mid]) / 2.0;
                if (strandXs.Any(v => Math.Abs(v - trunkX) < Tolerance))
                    trunkX = (strandXs[0] + strandXs[1]) / 2.0;

                double boxHeight = 6 * grid;
                double srcBoxTop = (interiorShieldStrand && top - bottom >= 30 * grid) ? (top - 4 * grid) : (top - 2 * grid);
                double srcBoxBottom = srcBoxTop - boxHeight;
                double tgtBoxBottom = bottom + 2 * grid;
                double tgtBoxTop = tgtBoxBottom + boxHeight;
                double strandTopY = SnapDown(srcBoxBottom - 4 * grid, grid);
                double strandBottomY = SnapUp(tgtBoxTop + 4 * grid, grid);
                if (strandTopY - strandBottomY < 4 * grid)
                    throw new ArgumentException("Insufficient vertical trunk clearance between top and bottom strand banks.");

                double sidePad = 2 * grid;
                double shieldDrainX = strandXs[count - 1] + 2 * grid;
                double boxLeft = strandXs[0] - sidePad;
                double srcBoxRight = (needsExternalShieldPin ? shieldDrainX : strandXs[count - 1]) + sidePad;
                double tgtBoxRight = strandXs[count - 1] + sidePad;

                var result = new CircuitBlockResult();

                // Top (source) device box & bottom (target) device box
                string srcDesc = String.IsNullOrWhiteSpace(c.SourceDeviceDescription) ? "源端设备" : c.SourceDeviceDescription;
                var srcBox = AddDeviceBox(page, c.SourceDeviceTag,
                    new PointD(boxLeft, srcBoxBottom), new PointD(srcBoxRight, srcBoxTop),
                    srcDesc, c.SourceDevicePart);
                if (String.IsNullOrWhiteSpace(c.SourceDevicePart))
                    MarkPending(srcBox, srcDesc, new PointD(2, -3));
                if (!String.IsNullOrWhiteSpace(c.SourceConnectorPart) &&
                    !String.Equals(c.SourceConnectorPart, c.SourceDevicePart, StringComparison.OrdinalIgnoreCase))
                    AttachAccessoryPartSafe(srcBox, c.SourceConnectorPart, 2);
                ArrangeLeftLabels(srcBox, boxLeft - srcBox.Location.X - 5, boxHeight / 2.0 + 3);
                result.Functions.Add(srcBox);

                string tgtDesc = String.IsNullOrWhiteSpace(c.TargetDeviceDescription) ? "目标设备" : c.TargetDeviceDescription;
                var tgtBox = AddDeviceBox(page, c.TargetDeviceTag,
                    new PointD(boxLeft, tgtBoxBottom), new PointD(tgtBoxRight, tgtBoxTop),
                    tgtDesc, c.TargetDevicePart);
                if (String.IsNullOrWhiteSpace(c.TargetDevicePart))
                    MarkPending(tgtBox, tgtDesc, new PointD(2, -3));
                if (!String.IsNullOrWhiteSpace(c.TargetConnectorPart) &&
                    !String.Equals(c.TargetConnectorPart, c.TargetDevicePart, StringComparison.OrdinalIgnoreCase))
                    AttachAccessoryPartSafe(tgtBox, c.TargetConnectorPart, 2);
                ArrangeLeftLabels(tgtBox, boxLeft - tgtBox.Location.X - 5, boxHeight / 2.0 + 3);
                result.Functions.Add(tgtBox);

                // Top & bottom DCP pins matching each strand 1:1
                var apiStrands = new EplanApiToolkit.Strand[count];
                var strandByDesignation = new Dictionary<string, HarnessStrandSpec>(StringComparer.Ordinal);
                for (int i = 0; i < count; i++)
                {
                    var s = c.Strands[i];
                    double x = strandXs[i];
                    PlaceBoxPin(page, result, c.SourceDeviceTag, s.SourcePin.Trim(),
                        new PointD(x, srcBoxBottom), false, "source:" + s.SourcePin.Trim());
                    PlaceBoxPin(page, result, c.TargetDeviceTag, s.TargetPin.Trim(),
                        new PointD(x, tgtBoxTop), true, "target:" + s.TargetPin.Trim());

                    string designation = FormatStrandDesignation(s, c.UseCoreIdInDesignation);
                    apiStrands[i] = new EplanApiToolkit.Strand(x, designation, s.CoreId.Trim());
                    strandByDesignation[designation] = s;
                    result.Ports["strand.top:" + s.SourcePin.Trim()] = new PointD(x, strandTopY);
                    result.Ports["strand.bottom:" + s.TargetPin.Trim()] = new PointD(x, strandBottomY);
                }

                // Snapshot existing StrandConnectors before creating this harness bundle.
                var existingIds = new HashSet<string>(page.AllPlacements.OfType<StrandConnector>()
                    .Select(sc => sc.ObjectIdentifier.ToString()), StringComparer.Ordinal);

                int wireCount = c.WireCount > 0 ? c.WireCount : count;
                string cableDesc = String.IsNullOrWhiteSpace(c.CableDescription)
                    ? (count.ToString(CultureInfo.InvariantCulture) + "Pin 预制线束") : c.CableDescription;
                var cable = AddStrandCable(page, c.CableTag, strandTopY, strandBottomY, trunkX,
                    apiStrands, c.CableType, wireCount, c.CoreMap, c.CablePartNumber,
                    length: c.CableLength, description: cableDesc);
                result.Cables.Add(cable);

                double middleY = (strandTopY + strandBottomY) / 2.0;
                result.Ports["trunk"] = new PointD(trunkX, middleY);
                cable.SwitchLocalPropertyPlacements(true);
                foreach (var old in cable.PropertyPlacements.ToArray()) old.Remove();
                ArrangeLeftLabels(cable, boxLeft - cable.Location.X - 5, middleY - cable.Location.Y);

                // Verify & synchronize STRANDCONNECTOR_DESIGNATION on BOTH top and bottom ends.
                var createdStrands = page.AllPlacements.OfType<StrandConnector>()
                    .Where(sc => !existingIds.Contains(sc.ObjectIdentifier.ToString()) &&
                                 (sc.SymbolVariant.SymbolName == "COST" || sc.SymbolVariant.SymbolName == "TST"))
                    .ToArray();

                for (int i = 0; i < count; i++)
                {
                    var expected = apiStrands[i];
                    var spec = strandByDesignation[expected.Designation];
                    string meta = FormatStrandMetadata(spec);
                    var topConn = createdStrands.FirstOrDefault(sc =>
                        Math.Abs(sc.Location.X - expected.X) < Tolerance &&
                        Math.Abs(sc.Location.Y - strandTopY) < Tolerance);
                    var botConn = createdStrands.FirstOrDefault(sc =>
                        Math.Abs(sc.Location.X - expected.X) < Tolerance &&
                        Math.Abs(sc.Location.Y - strandBottomY) < Tolerance);
                    if (topConn == null || botConn == null)
                        throw new InvalidOperationException("Native StrandConnector end-pair missing for strand " + expected.Designation + ".");

                    SynchronizeStrandConnector(topConn, expected.Designation, meta, true, strandPitch);
                    SynchronizeStrandConnector(botConn, expected.Designation, meta, false, strandPitch);
                }

                // Trunk core count annotation and top/bottom connector captions
                AddZoneLabel(page, count.ToString(CultureInfo.InvariantCulture) + "/",
                    new PointD(trunkX + 1.5, middleY + 3.0), 1.5);
                if (!String.IsNullOrWhiteSpace(c.SourceConnectorTag))
                {
                    var srcConnLbl = AddZoneLabel(page, c.SourceConnectorTag.Trim(),
                        new PointD(boxLeft - 2.0, strandTopY + 3.0), 1.5);
                    srcConnLbl.Justification = G.TextBase.JustificationType.MiddleRight;
                }
                if (!String.IsNullOrWhiteSpace(c.TargetConnectorTag))
                {
                    var tgtConnLbl = AddZoneLabel(page, c.TargetConnectorTag.Trim(),
                        new PointD(boxLeft - 2.0, strandBottomY - 1.5), 1.5);
                    tgtConnLbl.Justification = G.TextBase.JustificationType.MiddleRight;
                }

                // Optional shield drain bonding to PE (grid-snapped, NEVER cutting across other vertical strands)
                if (c.IncludeShield)
                {
                    if (shieldStrandIdx >= 0)
                    {
                        double tapX = strandXs[shieldStrandIdx];
                        if (interiorShieldStrand)
                        {
                            // Interior shield strand: exit upward through top of source box to a dedicated
                            // grid-snapped outer lane above srcBoxTop so no horizontal wire crosses adjacent strands.
                            string drainPinName = c.Strands.Any(s =>
                                String.Equals(s.SourcePin.Trim(), "SH_PE", StringComparison.OrdinalIgnoreCase))
                                ? "SH_DRAIN" : "SH_PE";
                            PlaceBoxPin(page, result, c.SourceDeviceTag, drainPinName,
                                new PointD(tapX, srcBoxTop), true, "shield.pin");
                            double outerLaneY = SnapUp(srcBoxTop + 2 * grid, grid);
                            bool routeLeft = shieldStrandIdx < count / 2;
                            AddCorner(page, new PointD(tapX, outerLaneY), !routeLeft, false);
                            double peEndX = routeLeft
                                ? SnapDown(boxLeft - 4 * grid, grid)
                                : SnapUp(srcBoxRight + 4 * grid, grid);
                            double wireX = SnapNearest((tapX + peEndX) / 2.0, grid);
                            AddWireNumber(page, c.ShieldEarthNet, new PointD(wireX, outerLaneY), "GNYE");
                            var peIp = routeLeft
                                ? AddInterruptionLeft(page, c.ShieldEarthNet, new PointD(peEndX, outerLaneY))
                                : AddInterruptionRight(page, c.ShieldEarthNet, new PointD(peEndX, outerLaneY));
                            result.Interruptions.Add(peIp);
                            result.Ports["shield.drain"] = new PointD(tapX, outerLaneY);
                            result.Ports["shield.pe"] = peIp.Location;
                        }
                        else
                        {
                            // Outermost shield strand (index 0 or count - 1): tee outward on grid-snapped tapY.
                            double tapY = SnapNearest(strandTopY + 2 * grid, grid);
                            bool tapLeft = shieldStrandIdx == 0;
                            AddTee(page, new PointD(tapX, tapY), tapLeft ? TeeStem.Left : TeeStem.Right);
                            double peEndX = tapLeft
                                ? SnapDown(strandXs[0] - 4 * grid, grid)
                                : SnapUp(strandXs[count - 1] + 4 * grid, grid);
                            double wireX = (tapX + peEndX) / 2.0;
                            AddWireNumber(page, c.ShieldEarthNet, new PointD(wireX, tapY), "GNYE");
                            var peIp = tapLeft
                                ? AddInterruptionLeft(page, c.ShieldEarthNet, new PointD(peEndX, tapY))
                                : AddInterruptionRight(page, c.ShieldEarthNet, new PointD(peEndX, tapY));
                            result.Interruptions.Add(peIp);
                            result.Ports["shield.drain"] = new PointD(tapX, tapY);
                            result.Ports["shield.pe"] = peIp.Location;
                        }
                    }
                    else
                    {
                        string shieldPinName = c.Strands.Any(s =>
                            String.Equals(s.SourcePin.Trim(), "SH", StringComparison.OrdinalIgnoreCase))
                            ? "SH_PE" : "SH";
                        var shPin = PlaceBoxPin(page, result, c.SourceDeviceTag, shieldPinName,
                            new PointD(shieldDrainX, srcBoxBottom), false, "shield.drain");
                        AddCorner(page, new PointD(shieldDrainX, strandTopY), true, true);
                        double peEndX = SnapUp(shieldDrainX + 4 * grid, grid);
                        AddWireNumber(page, c.ShieldEarthNet, new PointD((shieldDrainX + peEndX) / 2.0, strandTopY), "GNYE");
                        var peIp = AddInterruptionRight(page, c.ShieldEarthNet, new PointD(peEndX, strandTopY));
                        result.Interruptions.Add(peIp);
                        result.Ports["shield.pin"] = PinPoint(shPin, 0);
                        result.Ports["shield.pe"] = peIp.Location;
                    }
                }

                return result;
            }

            private static void SynchronizeStrandConnector(StrandConnector connector, string designation,
                string metadata, bool upper, double strandPitch)
            {
                connector.Properties.STRANDCONNECTOR_DESIGNATION = designation;
                if (!String.IsNullOrWhiteSpace(metadata))
                    connector.Properties.STRANDCONNECTOR_DESCRIPTION = metadata;
                if (!connector.UseLocalPropertyPlacements)
                    connector.SwitchLocalPropertyPlacements(true);
                foreach (var old in connector.PropertyPlacements.ToArray())
                    old.Remove();
                bool rotate90 = strandPitch < 16.0 || EstimateTextWidthMm(designation, 1.4) + 1.5 > strandPitch;
                double fontH = rotate90
                    ? FitTextHeightMm(designation, 14.0, 1.35, 1.0)
                    : FitTextHeightMm(designation, Math.Max(6.0, strandPitch - 1.5), 1.4, 1.0);
                var prop = EplanApiToolkit.AppendProperty(connector, Properties.StrandConnector.STRANDCONNECTOR_DESIGNATION,
                    rotate90 ? new PointD(1.1, upper ? 1.5 : -1.5) : new PointD(0.7, upper ? 1.8 : -1.8),
                    fontH,
                    upper ? G.TextBase.JustificationType.BottomLeft : G.TextBase.JustificationType.TopLeft);
                if (rotate90 && prop != null)
                    prop.Rotation = Math.PI / 2.0;
            }

            internal static MultiPinHarnessPagesResult BuildHarnessPageSet(Project project, MultiPinHarnessBatchConfig config)
            {
                if (project == null) throw new ArgumentNullException("project");
                if (config == null) throw new ArgumentNullException("config");
                RequireNames(config.Plant);
                RequirePositive(config.GridMm, "GridMm");
                if (config.StartPageNumber < 1)
                    throw new ArgumentOutOfRangeException("StartPageNumber", "StartPageNumber must be >= 1.");
                if (config.Pages == null || config.Pages.Length == 0)
                    throw new ArgumentException("Supply at least one multi-pin harness page specification.", "config");

                var explicitPages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var cableTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var spec in config.Pages)
                {
                    if (spec == null || spec.Harness == null)
                        throw new ArgumentException("Each MultiPinHarnessPageSpec requires a non-null Harness configuration.");
                    RequireNames(spec.Location, spec.Title);
                    if (spec.PageNumber > 0)
                    {
                        string key = spec.Location.Trim() + "|" + spec.PageNumber.ToString(CultureInfo.InvariantCulture);
                        if (!explicitPages.Add(key))
                            throw new ArgumentException("Duplicate harness page number " +
                                spec.PageNumber.ToString(CultureInfo.InvariantCulture) + " in location " + spec.Location + ".");
                    }
                    RequireNames(spec.Harness.CableTag);
                    if (!cableTags.Add(spec.Harness.CableTag.Trim()))
                        throw new ArgumentException("Duplicate harness CableTag across batch: " + spec.Harness.CableTag + ".");
                }

                var normalized = new List<Tuple<MultiPinHarnessPageSpec, MultiPinHarnessConfig, int>>();
                var nextByLoc = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                var usedPages = new HashSet<string>(explicitPages, StringComparer.OrdinalIgnoreCase);
                foreach (var spec in config.Pages)
                {
                    var eff = CloneHarnessWithArea(spec.Harness, config.BottomLeft, config.TopRight, config.GridMm);
                    ValidateHarness(eff);
                    int pageNum = spec.PageNumber;
                    if (pageNum <= 0)
                    {
                        string locKey = spec.Location.Trim();
                        if (!nextByLoc.TryGetValue(locKey, out pageNum)) pageNum = config.StartPageNumber;
                        while (usedPages.Contains(locKey + "|" + pageNum.ToString(CultureInfo.InvariantCulture)))
                            pageNum++;
                        usedPages.Add(locKey + "|" + pageNum.ToString(CultureInfo.InvariantCulture));
                        nextByLoc[locKey] = pageNum + 1;
                    }
                    normalized.Add(Tuple.Create(spec, eff, pageNum));
                }

                var pages = new List<Page>();
                var blocks = new List<CircuitBlockResult>();
                var cables = new List<Cable>();
                foreach (var item in normalized)
                {
                    var spec = item.Item1;
                    var eff = item.Item2;
                    int pageNum = item.Item3;
                    var page = CreatePage(project, config.Plant, spec.Location,
                        pageNum.ToString(CultureInfo.InvariantCulture), spec.Title,
                        DocumentTypeManager.DocumentType.Circuit, config.Frame);
                    var block = BuildHarness(page, eff);
                    pages.Add(page);
                    blocks.Add(block);
                    cables.AddRange(block.Cables);
                }

                return new MultiPinHarnessPagesResult
                {
                    Pages = pages.ToArray(),
                    Blocks = blocks.ToArray(),
                    Cables = cables.ToArray()
                };
            }

            private static MultiPinHarnessConfig CloneHarnessWithArea(MultiPinHarnessConfig src,
                PointD fallbackBl, PointD fallbackTr, double fallbackGrid)
            {
                if (HasArea(src.BottomLeft, src.TopRight) && src.GridMm > 0) return src;
                return new MultiPinHarnessConfig
                {
                    BottomLeft = HasArea(src.BottomLeft, src.TopRight) ? src.BottomLeft : fallbackBl,
                    TopRight = HasArea(src.BottomLeft, src.TopRight) ? src.TopRight : fallbackTr,
                    GridMm = src.GridMm > 0 ? src.GridMm : fallbackGrid,
                    SourceDeviceTag = src.SourceDeviceTag,
                    SourceDevicePart = src.SourceDevicePart,
                    SourceDeviceDescription = src.SourceDeviceDescription,
                    SourceConnectorTag = src.SourceConnectorTag,
                    SourceConnectorPart = src.SourceConnectorPart,
                    TargetDeviceTag = src.TargetDeviceTag,
                    TargetDevicePart = src.TargetDevicePart,
                    TargetDeviceDescription = src.TargetDeviceDescription,
                    TargetConnectorTag = src.TargetConnectorTag,
                    TargetConnectorPart = src.TargetConnectorPart,
                    CableTag = src.CableTag,
                    CableType = src.CableType,
                    CableLength = src.CableLength,
                    CablePartNumber = src.CablePartNumber,
                    CableDescription = src.CableDescription,
                    WireCount = src.WireCount,
                    CoreMap = src.CoreMap,
                    IncludeShield = src.IncludeShield,
                    ShieldEarthNet = src.ShieldEarthNet,
                    UseCoreIdInDesignation = src.UseCoreIdInDesignation,
                    PinEvidence = src.PinEvidence,
                    Strands = src.Strands
                };
            }
        }
    }
}
