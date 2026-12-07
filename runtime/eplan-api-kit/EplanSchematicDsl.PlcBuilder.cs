using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        public enum AnalogSignalKind
        {
            TwoWire4To20mA,
            FourWire4To20mA,
            Voltage0To10V,
            RtdPt100ThreeWire,
            AnalogOutput4To20mA
        }

        public sealed class AnalogChannelConfig
        {
            public PointD Origin;
            public string DeviceTag;
            public string Description;
            public string PartNumber;
            public AnalogSignalKind SignalKind;
            public string PlcTag;
            public string PlcPlug;
            public string PlcPositivePin;
            public string PlcNegativePin;
            public string PlcThirdPin;
            public string Address;
            public string StripTag;
            public string[] TerminalNumbers;
            public string ShieldTerminal;
            public string SupplyNet;
            public string ReturnNet;
            public FieldCableConfig Cable;
            public string FieldLocation;
            public string[] DevicePins;
            public string ShieldEarthNet = "PE";
            public bool UseCrossPageInterruptions;
            public string PositiveSignalNet;
            public string NegativeSignalNet;
            public string ThirdSignalNet;
            public string DataType = "INT";
            public string ArticleVariant = "1";
            public double GridMm = 4;
            public double LanePitchMm = 12;
        }

        public enum PlcChannelRole
        {
            DigitalInput,
            DigitalOutput,
            AnalogInput,
            AnalogOutput
        }

        public enum PlcFieldDeviceKind
        {
            CrossPageOnly,
            PushButtonNO,
            PushButtonNC,
            Sensor3WirePnp,
            Sensor3WireNpn,
            RelayCoil,
            SolenoidValve,
            PilotLamp,
            AnalogTransmitter
        }

        public sealed class PlcPowerPinSpec
        {
            public string Plug;
            public string Pin;
            public string Label;
            public string NetName;
            public bool UpperSide;
            public short Group = 2;
            public short Kind = 5;
        }

        public sealed class PlcChannelSpec
        {
            public PlcChannelRole Role;
            public string Plug;
            public string Pin;
            public string Address;
            public string Description;
            public PlcFieldDeviceKind FieldKind;
            public string FieldDeviceTag;
            public string FieldPartNumber;
            public string[] FieldPins;
            public string TerminalNumber;
            public string WireNumber;
            public string CommonNet;
            public string OutputContactPageNet;
            public string RelayContactTargetNet;
            public AnalogSignalKind? AnalogKind;
            public string CableGroup;
            public string FieldBoxCaption;
            public string SecondPin;
            public string ThirdPin;
            public string[] ExtraTerminalNumbers;
            public string ShieldTerminal;
            public string ShieldEarthNet;
            public string SensorPositiveNet;
            public string SensorZeroNet;
            public string[] RelayContactPins;
            public string DataType;
            public string FieldPartVariant = "1";
        }

        public sealed class PlcStationConfig
        {
            public PlcStationConfig()
            {
                PlacePowerPinsOnRight = true;
            }

            public string Plant;
            public string Location;
            public string FieldLocation;
            public string Frame;
            public int StartPageNumber = 150;
            public string PageTitlePrefix = "PLC I/O";
            public string PlcTag;
            public string PlcDescription;
            public string PlcPartNumber;
            public string PlcArticleVariant = "1";
            public string StripTag;
            public string StripDescription;
            public string TerminalPartNumber;
            public string CableTagPrefix;
            public string CableType;
            public string CableLength;
            public string CablePartNumber;
            public EplanApiToolkit.CableCoreMap CoreMap;
            public int MaxChannelsPerSide = 8;
            public double GridMm = 4;
            public double AreaLeft = 40;
            public double AreaRight = 400;
            public double AreaBottom = 44;
            public double AreaTop = 276;
            public double MinColumnPitchMm = 20;
            public double MaxColumnPitchMm = 40;
            public double PowerPinPitchMm = 16;
            public double BoxBottomY = 132;
            public double BoxTopY = 168;
            public bool RepeatPowerPinsOnAllPages;
            public bool PlacePowerPinsOnRight { get; set; }
            public string UpperZoneCaption { get; set; }
            public string LowerZoneCaption { get; set; }
            public PlcChannelRole[] AllowedRoles;
            public bool AllowMixedIoOverride;
            public PlcPowerPinSpec[] PowerPins;
            public PlcChannelSpec[] Channels;
        }

        public sealed class PlcPageSlice
        {
            public int PageIndex;
            public int PageNumber;
            public string PageCounter;
            public string PageTitle;
            public bool IsMainPlcPage;
            public PlcPowerPinSpec[] UpperPowerPins;
            public PlcPowerPinSpec[] LowerPowerPins;
            public double[] UpperPowerPinX;
            public double[] LowerPowerPinX;
            public PlcChannelSpec[] UpperChannels;
            public PlcChannelSpec[] LowerChannels;
            public double[] UpperChannelX;
            public double[] LowerChannelX;
            public double BoxLeft;
            public double BoxRight;
            public double BoxBottom;
            public double BoxTop;
            public double UpperPowerBusY;
            public double UpperTerminalY;
            public double UpperCableY;
            public double UpperFieldY;
            public double UpperBusY;
            public double LowerPowerBusY;
            public double LowerTerminalY;
            public double LowerCableY;
            public double LowerFieldY;
            public double LowerBusY;
            public double RelayContactAreaLeft;
            public double[] RelayContactX;
        }

        /// <summary>Draws an IEC analog channel loop with signal terminals, SH shield/PE-FE earthing, shielded cable and native PLCCP or cross-page endpoints.</summary>
        public static CircuitBlockResult AddAnalogChannelLoop(Page page, AnalogChannelConfig config)
        {
            if (page == null) throw new ArgumentNullException("page");
            if (config == null) throw new ArgumentNullException("config");
            return PlcBuilderCore.DrawAnalogChannelLoop(page, config);
        }

        /// <summary>Plans brand-agnostic multi-page PLC pagination, elastic PLCC bounds and grid-aligned column coordinates without requiring an active EPLAN project.</summary>
        public static IList<PlcPageSlice> PlanPlcPagination(PlcStationConfig config)
        {
            if (config == null) throw new ArgumentNullException("config");
            return PlcBuilderCore.PlanPagination(config);
        }

        /// <summary>Creates native multi-page PLC schematic pages driven by a brand-agnostic table of power pins and I/O channels.</summary>
        public static IList<CircuitBlockResult> BuildPlcPages(Project project, PlcStationConfig config)
        {
            if (project == null) throw new ArgumentNullException("project");
            if (config == null) throw new ArgumentNullException("config");
            return PlcBuilderCore.BuildPages(project, config);
        }

        private static class PlcBuilderCore
        {
            private const double Tolerance = 0.001;

            private sealed class AnalogLanePlan
            {
                public string RoleKey;
                public string DevicePin;
                public string TerminalNumber;
                public string LaneDescription;
                public string CabinetNet;
                public bool ConnectsToPlc;
                public string PlcPin;
                public bool CarriesAddress;
                public bool IsSignalConductor;
                public string SecondaryCabinetTapNet;
            }

            private sealed class AnalogPlan
            {
                public bool IsOutput;
                public bool UseNativePlc;
                public short PlcDefGroup;
                public short PlcDefKind;
                public string ShieldTerminal;
                public string ShieldEarthNet;
                public string SignalCaption;
                public AnalogLanePlan[] Lanes;
                public bool AddSeparatePlcReturnPin;
                public string SeparatePlcReturnPin;
                public string SeparatePlcReturnNet;
                public bool HasRtdBridge;
                public int CableStartLane;
                public int CableLaneCount;
            }

            private sealed class RailEntry
            {
                public double X;
                public string NetName;
            }

            private sealed class ContactGroupPlan
            {
                public string Key;
                public string FeedNet;
                public string TargetNet;
                public List<int> ChannelIndices = new List<int>();
                public double ColumnX;
            }

            private static bool IsFinite(double value)
            {
                return !Double.IsNaN(value) && !Double.IsInfinity(value);
            }

            private static double SnapToGrid(double value, double grid)
            {
                return Math.Round(value / grid, MidpointRounding.AwayFromZero) * grid;
            }

            private static double SnapFloor(double value, double grid)
            {
                return Math.Floor(value / grid + 1e-9) * grid;
            }

            private static double SnapCeiling(double value, double grid)
            {
                return Math.Ceiling(value / grid - 1e-9) * grid;
            }

            private static AnyPropertyId MakeProperty(int id, short index)
            {
                var property = new AnyPropertyId();
                property.AsInt = id;
                if (index > 0) property.Index = index;
                return property;
            }

            private static string TrimOrEmpty(string value)
            {
                return String.IsNullOrWhiteSpace(value) ? "" : value.Trim();
            }

            private static string RequireNonEmpty(string value, string paramName, string message)
            {
                if (String.IsNullOrWhiteSpace(value))
                    throw new ArgumentException(message, paramName);
                return value.Trim();
            }

            private static void RequireDistinct(IEnumerable<string> values, string message)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in values)
                {
                    if (String.IsNullOrWhiteSpace(raw))
                        throw new ArgumentException(message);
                    if (!seen.Add(raw.Trim()))
                        throw new ArgumentException(message);
                }
            }

            private static void RequireLocalTerminalNumber(string value, string paramName)
            {
                string trimmed = RequireNonEmpty(value, paramName, "Supply a valid local terminal designation.");
                if (trimmed.IndexOf(':') >= 0)
                    throw new ArgumentException("Terminal numbers must not contain a colon.", paramName);
            }

            private static string VisibleLocationTag(string fullTag)
            {
                int plus = fullTag.IndexOf('+');
                return plus >= 0 ? fullTag.Substring(plus) : fullTag;
            }

            private static bool TrySplitPlantLocation(string raw, out string plant, out string location)
            {
                plant = null;
                location = null;
                if (String.IsNullOrWhiteSpace(raw)) return false;
                string trimmed = raw.Trim();
                int eq = trimmed.IndexOf('=');
                int plus = trimmed.IndexOf('+');
                if (eq != 0 || plus <= 1 || plus >= trimmed.Length - 1) return false;
                plant = trimmed.Substring(1, plus - 1).Trim();
                location = trimmed.Substring(plus + 1).Trim();
                return plant.Length > 0 && location.Length > 0 && location.IndexOf('-') < 0;
            }

            private static string ResolveCrossPageNet(string explicitNet, string address, string suffix)
            {
                if (!String.IsNullOrWhiteSpace(explicitNet)) return explicitNet.Trim();
                if (!String.IsNullOrWhiteSpace(address)) return address.Trim() + suffix;
                throw new ArgumentException("Supply Address or explicit cross-page signal net names when operating in cross-page interruption mode.");
            }

            private static string[] ResolvePins(string[] supplied, string[] defaults, string purpose)
            {
                if (supplied == null || supplied.Length == 0) return defaults;
                if (supplied.Length != defaults.Length)
                    throw new ArgumentException("Expected " + defaults.Length.ToString(CultureInfo.InvariantCulture) + " " + purpose + ".");
                RequireDistinct(supplied, "Pin designations for " + purpose + " must be non-empty and distinct.");
                return supplied.Select(p => p.Trim()).ToArray();
            }

            private static PointD WorldPin(Function function, int index)
            {
                if (function == null || function.Pins == null || index < 0 || index >= function.Pins.Length)
                    throw new InvalidOperationException("The requested native symbol pin is unavailable.");
                PointD offset = function.Pins[index].Location;
                return new PointD(function.Location.X + offset.X, function.Location.Y + offset.Y);
            }

            private static void AlignPin(Function function, int pinIndex, PointD target)
            {
                PointD actual = WorldPin(function, pinIndex);
                function.Location = new PointD(
                    function.Location.X + target.X - actual.X,
                    function.Location.Y + target.Y - actual.Y);
            }

            private static void AlignVerticalTwoPin(Function function, double x, double upperPinY,
                string upperPinName, string lowerPinName, out PointD upperWorld, out PointD lowerWorld)
            {
                int pinLimit = function is Terminal ? Math.Min(2, function.Pins.Length) : function.Pins.Length;
                int upIndex = -1;
                int downIndex = -1;
                for (int i = 0; i < pinLimit; i++)
                {
                    if (function.Pins[i].Direction == PinBase.Directions.Up && upIndex < 0) upIndex = i;
                    else if (function.Pins[i].Direction == PinBase.Directions.Down && downIndex < 0) downIndex = i;
                }
                if (upIndex < 0 || downIndex < 0)
                    throw new InvalidOperationException("A vertical two-pin native symbol variant (Up/Down) is required.");
                if (Math.Abs(function.Pins[upIndex].Location.X - function.Pins[downIndex].Location.X) > Tolerance)
                    throw new InvalidOperationException("Vertical two-pin native symbol pins must share the same X axis.");
                AlignPin(function, upIndex, new PointD(x, upperPinY));
                if (!String.IsNullOrWhiteSpace(upperPinName))
                    function.Properties.FUNC_CONNECTIONDESIGNATION[upIndex + 1] = upperPinName;
                if (!String.IsNullOrWhiteSpace(lowerPinName))
                    function.Properties.FUNC_CONNECTIONDESIGNATION[downIndex + 1] = lowerPinName;
                if (!(function is Terminal) && (!String.IsNullOrWhiteSpace(upperPinName) || !String.IsNullOrWhiteSpace(lowerPinName)))
                {
                    foreach (var label in function.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray())
                        label.Remove();
                }
                upperWorld = WorldPin(function, upIndex);
                lowerWorld = WorldPin(function, downIndex);
            }

            private static void AttachOptionalArticle(Function function, string partNumber, string variant)
            {
                if (function == null || String.IsNullOrWhiteSpace(partNumber)) return;
                string part = partNumber.Trim();
                string ver = String.IsNullOrWhiteSpace(variant) ? "1" : variant.Trim();
                try { function.AddArticleReference(part, ver, 1); }
                catch (CannotAddArticleException)
                {
                    function.Properties.FUNC_ARTICLE_PARTNR[1] = part;
                    function.Properties.FUNC_ARTICLE_VARIANT[1] = ver;
                    function.Properties.FUNC_ARTICLE_COUNT[1] = 1;
                }
            }

            private static void FormatCompactTerminal(Terminal terminal)
            {
                terminal.SwitchLocalPropertyPlacements(true);
                foreach (var label in terminal.PropertyPlacements.ToArray())
                    label.Remove();
                EplanApiToolkit.AppendProperty(terminal, Properties.Function.FUNC_PINORTERMINALNUMBER,
                    new PointD(1.4, 1.6), 1.5, G.TextBase.JustificationType.TopLeft);
            }

            private static void PlaceStripHeader(Page page, string stripTag, IList<Terminal> terminals,
                string stripDescription = null)
            {
                if (String.IsNullOrWhiteSpace(stripTag) || terminals == null || terminals.Count == 0) return;
                var first = terminals.OrderBy(t => t.Location.X).First();
                var strip = AddTerminalStrip(page, stripTag, new PointD(first.Location.X - 4, first.Location.Y), stripDescription);
                strip.VisibleName = VisibleLocationTag(stripTag);
                strip.SwitchLocalPropertyPlacements(true);
                foreach (var old in strip.PropertyPlacements.ToArray())
                    old.Remove();
                EplanApiToolkit.AppendProperty(strip, MakeProperty(20010, 0),
                    new PointD(-1.2, 0), 1.6, G.TextBase.JustificationType.MiddleRight);
            }

            private static void PlaceContinuationStripLabel(Page page, string stripTag, IList<Terminal> terminals)
            {
                if (String.IsNullOrWhiteSpace(stripTag) || terminals == null || terminals.Count == 0) return;
                var first = terminals.OrderBy(t => t.Location.X).First();
                var label = AddZoneLabel(page, VisibleLocationTag(stripTag),
                    new PointD(first.Location.X - 4.0, first.Location.Y), 1.7);
                label.Justification = G.TextBase.JustificationType.MiddleRight;
            }

            private static Function PlaceDeviceBoundaryPin(Page page, string deviceTag, string pinName,
                PointD boundaryPoint, bool facesUp)
            {
                var port = PlaceDevice(page, deviceTag, "SPECIAL", "DCP", facesUp ? 0 : 2, boundaryPoint,
                    pins: new[] { pinName }, main: false);
                if (port.Pins == null || port.Pins.Length != 1 ||
                    port.Pins[0].Direction != (facesUp ? PinBase.Directions.Up : PinBase.Directions.Down))
                    throw new InvalidOperationException("DCP variant does not face the expected vertical lane.");
                AlignPin(port, 0, boundaryPoint);
                port.SwitchLocalPropertyPlacements(true);
                foreach (var label in port.PropertyPlacements.ToArray())
                    label.IsVisible = false;
                PointD offset = port.Pins[0].Location;
                EplanApiToolkit.AppendProperty(port, MakeProperty(20022, 1),
                    new PointD(offset.X, offset.Y + (facesUp ? -2.2 : 3.4)), 1.4,
                    G.TextBase.JustificationType.TopCenter);
                return port;
            }

            private static Function PlacePlcConnectionPoint(Page page, string plcTag, PointD pinAt, bool upper,
                string plug, string pin, short group, short kind, string address, string dataType, string description,
                double columnPitchMm = 28.0)
            {
                int variant = upper ? 0 : 2;
                var f = PlaceDevice(page, plcTag, "SPECIAL", "PLCCP", variant, pinAt, description, main: false);
                f.FunctionDefinition = new FunctionDefinition(page.Project,
                    Eplan.EplApi.Base.Enums.FunctionCategory.PLCTerminal, group, kind);
                if (f.Pins == null || f.Pins.Length != 1 ||
                    f.Pins[0].Direction != (upper ? PinBase.Directions.Up : PinBase.Directions.Down))
                    throw new InvalidOperationException("PLCCP variant must face its assigned wiring side.");
                PointD offset = f.Pins[0].Location;
                f.Location = new PointD(pinAt.X - offset.X, pinAt.Y - offset.Y);
                if (!String.IsNullOrWhiteSpace(plug))
                    f.Properties.FUNC_PLCPLUG_DESIGNATION_MANUAL = plug.Trim();
                f.Properties.FUNC_CONNECTIONDESIGNATION[1] = pin.Trim();
                if (!String.IsNullOrWhiteSpace(address))
                    f.Properties.FUNC_PLCADDRESS = address.Trim();
                if (!String.IsNullOrWhiteSpace(dataType))
                    f.Properties.FUNC_PLCDATATYPE = dataType;
                f.SwitchLocalPropertyPlacements(true);
                foreach (var existing in f.PropertyPlacements.ToArray())
                    existing.IsVisible = false;

                // Strictly inset inside the PLCC box away from the edge connection-point marker,
                // shrinking long symbolic/tag addresses to fit inside columnPitchMm so adjacent labels never collide.
                double maxLabelW = Math.Max(10.0, columnPitchMm - 3.0);
                double row1Y = offset.Y + (upper ? -5.0 : 11.0);
                double row2Y = offset.Y + (upper ? -8.5 : 7.5);
                double row1H = 1.4;
                if (!String.IsNullOrWhiteSpace(plug))
                {
                    double plugW = EstimateCaptionWidthMm(plug.Trim(), row1H);
                    double pinW = EstimateCaptionWidthMm(pin.Trim(), row1H);
                    double halfBudget = Math.Max(5.0, (maxLabelW - 2.4) / 2.0);
                    double maxHalf = Math.Max(plugW, pinW);
                    if (maxHalf > halfBudget && maxHalf > Tolerance)
                        row1H = Math.Max(0.95, Math.Min(1.4, row1H * (halfBudget / maxHalf)));
                    EplanApiToolkit.AppendProperty(f, Properties.Function.FUNC_PLCPLUG_DESIGNATION_MANUAL,
                        new PointD(offset.X - 1.2, row1Y), row1H, G.TextBase.JustificationType.TopRight);
                    EplanApiToolkit.AppendProperty(f, MakeProperty(20022, 1),
                        new PointD(offset.X + 1.2, row1Y), row1H, G.TextBase.JustificationType.TopLeft);
                }
                else
                {
                    double pinW = EstimateCaptionWidthMm(pin.Trim(), row1H);
                    if (pinW > maxLabelW && pinW > Tolerance)
                        row1H = Math.Max(0.95, Math.Min(1.4, row1H * (maxLabelW / pinW)));
                    EplanApiToolkit.AppendProperty(f, MakeProperty(20022, 1),
                        new PointD(offset.X, row1Y), row1H, G.TextBase.JustificationType.TopCenter);
                }
                AnyPropertyId secondProp = !String.IsNullOrWhiteSpace(address)
                    ? (AnyPropertyId)Properties.Function.FUNC_PLCADDRESS
                    : (AnyPropertyId)Properties.Function.FUNC_TEXT;
                string secondText = !String.IsNullOrWhiteSpace(address) ? address.Trim() : TrimOrEmpty(description);
                double row2H = 1.4;
                double secondW = EstimateCaptionWidthMm(secondText, row2H);
                if (secondW > maxLabelW && secondW > Tolerance)
                    row2H = Math.Max(0.85, Math.Min(1.4, row2H * (maxLabelW / secondW)));
                EplanApiToolkit.AppendProperty(f, secondProp,
                    new PointD(offset.X, row2Y), row2H, G.TextBase.JustificationType.TopCenter);
                return f;
            }

            private static AnalogPlan PlanAnalog(AnalogChannelConfig config)
            {
                if (!IsFinite(config.Origin.X) || !IsFinite(config.Origin.Y))
                    throw new ArgumentException("Supply a finite insertion Origin for the analog loop.", "Origin");
                if (!IsFinite(config.GridMm) || config.GridMm <= 0)
                    throw new ArgumentOutOfRangeException("GridMm");
                if (!IsFinite(config.LanePitchMm) || config.LanePitchMm < 8)
                    throw new ArgumentOutOfRangeException("LanePitchMm");
                if (!Enum.IsDefined(typeof(AnalogSignalKind), config.SignalKind))
                    throw new ArgumentOutOfRangeException("SignalKind");

                string deviceTag = RequireNonEmpty(config.DeviceTag, "DeviceTag", "Supply the field analog device tag.");
                string stripTag = RequireNonEmpty(config.StripTag, "StripTag", "Supply the terminal strip tag.");
                RequireNonEmpty(config.Description, "Description", "Supply the analog channel description.");
                RequireDistinct(new[] { deviceTag, stripTag }, "DeviceTag and StripTag must be distinct.");

                bool useNativePlc = !config.UseCrossPageInterruptions && !String.IsNullOrWhiteSpace(config.PlcTag);
                if (useNativePlc)
                    RequireDistinct(new[] { deviceTag, stripTag, config.PlcTag.Trim() },
                        "PlcTag must be distinct from DeviceTag and StripTag.");

                string shieldTerm = String.IsNullOrWhiteSpace(config.ShieldTerminal) ? "SH" : config.ShieldTerminal.Trim();
                RequireLocalTerminalNumber(shieldTerm, "ShieldTerminal");
                string shieldEarth = String.IsNullOrWhiteSpace(config.ShieldEarthNet) ? "PE" : config.ShieldEarthNet.Trim();

                string posPin = TrimOrEmpty(config.PlcPositivePin);
                string negPin = TrimOrEmpty(config.PlcNegativePin);
                string thirdPin = TrimOrEmpty(config.PlcThirdPin);
                string supplyNet = TrimOrEmpty(config.SupplyNet);
                string returnNet = TrimOrEmpty(config.ReturnNet);
                string address = TrimOrEmpty(config.Address);

                if (config.SignalKind != AnalogSignalKind.RtdPt100ThreeWire && thirdPin.Length > 0)
                    throw new ArgumentException("PlcThirdPin is only valid for RtdPt100ThreeWire.", "PlcThirdPin");

                var plan = new AnalogPlan
                {
                    IsOutput = config.SignalKind == AnalogSignalKind.AnalogOutput4To20mA,
                    UseNativePlc = useNativePlc,
                    PlcDefGroup = 1,
                    PlcDefKind = (short)(config.SignalKind == AnalogSignalKind.AnalogOutput4To20mA ? 5 : 4),
                    ShieldTerminal = shieldTerm,
                    ShieldEarthNet = shieldEarth
                };

                int expectedTerminals;
                string[] defaultDevicePins;
                var lanes = new List<AnalogLanePlan>();

                switch (config.SignalKind)
                {
                    case AnalogSignalKind.TwoWire4To20mA:
                        plan.SignalCaption = "4-20 mA (2W)";
                        expectedTerminals = 2;
                        defaultDevicePins = new[] { "+", "-" };
                        if (useNativePlc && posPin.Length == 0)
                            throw new ArgumentException("TwoWire4To20mA requires PlcPositivePin.", "PlcPositivePin");
                        if (supplyNet.Length > 0)
                        {
                            if (returnNet.Length > 0)
                                RequireDistinct(new[] { supplyNet, returnNet }, "SupplyNet and ReturnNet must be distinct.");
                            if (negPin.Length > 0)
                            {
                                if (posPin.Length > 0)
                                    RequireDistinct(new[] { posPin, negPin }, "PlcPositivePin and PlcNegativePin must be distinct.");
                                if (returnNet.Length == 0)
                                    throw new ArgumentException("Supply ReturnNet when wiring PlcNegativePin on an externally powered 2-wire loop.", "ReturnNet");
                                plan.AddSeparatePlcReturnPin = true;
                                plan.SeparatePlcReturnPin = negPin;
                                plan.SeparatePlcReturnNet = returnNet;
                            }
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "supply",
                                LaneDescription = "4-20mA 回路+",
                                CabinetNet = supplyNet,
                                ConnectsToPlc = false,
                                IsSignalConductor = true
                            });
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "plc:positive",
                                LaneDescription = "4-20mA 信号+",
                                PlcPin = posPin,
                                CarriesAddress = true,
                                ConnectsToPlc = true,
                                CabinetNet = useNativePlc ? null : ResolveCrossPageNet(config.PositiveSignalNet, address, "+"),
                                IsSignalConductor = true
                            });
                        }
                        else
                        {
                            if (useNativePlc)
                                RequireDistinct(new[] { posPin, negPin }, "Module-powered TwoWire4To20mA requires distinct PlcPositivePin and PlcNegativePin.");
                            string pNet = useNativePlc ? null : ResolveCrossPageNet(config.PositiveSignalNet, address, "+");
                            string nNet = useNativePlc ? null : ResolveCrossPageNet(config.NegativeSignalNet, address, "-");
                            if (!useNativePlc)
                                RequireDistinct(new[] { pNet, nNet }, "Cross-page positive and negative signal nets must be distinct.");
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "plc:positive",
                                LaneDescription = "4-20mA 信号+",
                                PlcPin = posPin,
                                CarriesAddress = true,
                                ConnectsToPlc = true,
                                CabinetNet = pNet,
                                IsSignalConductor = true
                            });
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "plc:negative",
                                LaneDescription = "4-20mA 信号-",
                                PlcPin = negPin,
                                CarriesAddress = false,
                                ConnectsToPlc = true,
                                CabinetNet = nNet,
                                IsSignalConductor = true
                            });
                        }
                        break;

                    case AnalogSignalKind.FourWire4To20mA:
                        plan.SignalCaption = "4-20 mA (4W)";
                        expectedTerminals = 4;
                        defaultDevicePins = new[] { "L+", "M", "S+", "S-" };
                        if (supplyNet.Length == 0 || returnNet.Length == 0)
                            throw new ArgumentException("FourWire4To20mA requires both SupplyNet and ReturnNet.");
                        RequireDistinct(new[] { supplyNet, returnNet }, "SupplyNet and ReturnNet must be distinct.");
                        if (useNativePlc)
                            RequireDistinct(new[] { posPin, negPin }, "FourWire4To20mA requires distinct PlcPositivePin and PlcNegativePin.");
                        {
                            string pNet = useNativePlc ? null : ResolveCrossPageNet(config.PositiveSignalNet, address, "+");
                            string nNet = useNativePlc ? null : ResolveCrossPageNet(config.NegativeSignalNet, address, "-");
                            if (!useNativePlc)
                                RequireDistinct(new[] { supplyNet, returnNet, pNet, nNet }, "FourWire4To20mA supply, return and signal nets must be distinct.");
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "supply",
                                LaneDescription = "变送器供电+",
                                CabinetNet = supplyNet,
                                ConnectsToPlc = false,
                                IsSignalConductor = false
                            });
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "return",
                                LaneDescription = "变送器供电-",
                                CabinetNet = returnNet,
                                ConnectsToPlc = false,
                                IsSignalConductor = false
                            });
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "plc:positive",
                                LaneDescription = "4-20mA 信号+",
                                PlcPin = posPin,
                                CarriesAddress = true,
                                ConnectsToPlc = true,
                                CabinetNet = pNet,
                                IsSignalConductor = true
                            });
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "plc:negative",
                                LaneDescription = "4-20mA 信号-",
                                PlcPin = negPin,
                                CarriesAddress = false,
                                ConnectsToPlc = true,
                                CabinetNet = nNet,
                                IsSignalConductor = true
                            });
                        }
                        break;

                    case AnalogSignalKind.Voltage0To10V:
                        plan.SignalCaption = "0-10 V";
                        if (useNativePlc)
                            RequireDistinct(new[] { posPin, negPin }, "Voltage0To10V requires distinct PlcPositivePin and PlcNegativePin.");
                        {
                            string pNet = useNativePlc ? null : ResolveCrossPageNet(config.PositiveSignalNet, address, "+");
                            string nNet = useNativePlc ? null : ResolveCrossPageNet(config.NegativeSignalNet, address, "-");
                            if (!useNativePlc)
                                RequireDistinct(new[] { pNet, nNet }, "Voltage0To10V signal nets must be distinct.");
                            if (supplyNet.Length > 0)
                            {
                                expectedTerminals = 3;
                                defaultDevicePins = new[] { "L+", "U+", "M" };
                                if (returnNet.Length > 0)
                                    RequireDistinct(new[] { supplyNet, returnNet }, "SupplyNet and ReturnNet must be distinct.");
                                lanes.Add(new AnalogLanePlan
                                {
                                    RoleKey = "supply",
                                    LaneDescription = "传感器供电+",
                                    CabinetNet = supplyNet,
                                    ConnectsToPlc = false,
                                    IsSignalConductor = false
                                });
                                lanes.Add(new AnalogLanePlan
                                {
                                    RoleKey = "plc:positive",
                                    LaneDescription = "0-10V 信号+",
                                    PlcPin = posPin,
                                    CarriesAddress = true,
                                    ConnectsToPlc = true,
                                    CabinetNet = pNet,
                                    IsSignalConductor = true
                                });
                                lanes.Add(new AnalogLanePlan
                                {
                                    RoleKey = "plc:negative",
                                    LaneDescription = "0-10V 公共-",
                                    PlcPin = negPin,
                                    CarriesAddress = false,
                                    ConnectsToPlc = true,
                                    CabinetNet = nNet,
                                    IsSignalConductor = true,
                                    SecondaryCabinetTapNet = returnNet.Length > 0 ? returnNet : null
                                });
                            }
                            else
                            {
                                expectedTerminals = 2;
                                defaultDevicePins = new[] { "U+", "U-" };
                                lanes.Add(new AnalogLanePlan
                                {
                                    RoleKey = "plc:positive",
                                    LaneDescription = "0-10V 信号+",
                                    PlcPin = posPin,
                                    CarriesAddress = true,
                                    ConnectsToPlc = true,
                                    CabinetNet = pNet,
                                    IsSignalConductor = true
                                });
                                lanes.Add(new AnalogLanePlan
                                {
                                    RoleKey = "plc:negative",
                                    LaneDescription = "0-10V 信号-",
                                    PlcPin = negPin,
                                    CarriesAddress = false,
                                    ConnectsToPlc = true,
                                    CabinetNet = nNet,
                                    IsSignalConductor = true
                                });
                            }
                        }
                        break;

                    case AnalogSignalKind.RtdPt100ThreeWire:
                        plan.SignalCaption = "PT100 (3W)";
                        plan.HasRtdBridge = true;
                        expectedTerminals = 3;
                        defaultDevicePins = new[] { "A", "B", "b" };
                        if (useNativePlc)
                            RequireDistinct(new[] { posPin, negPin, thirdPin },
                                "RtdPt100ThreeWire requires three distinct PLC pins (PlcPositivePin, PlcNegativePin, PlcThirdPin).");
                        else if (thirdPin.Length == 0 && String.IsNullOrWhiteSpace(config.ThirdSignalNet) && address.Length == 0)
                            throw new ArgumentException("RtdPt100ThreeWire requires PlcThirdPin, ThirdSignalNet or Address.", "PlcThirdPin");
                        {
                            string pNet = useNativePlc ? null : ResolveCrossPageNet(config.PositiveSignalNet, address, "_A");
                            string nNet = useNativePlc ? null : ResolveCrossPageNet(config.NegativeSignalNet, address, "_B");
                            string tNet = useNativePlc ? null : ResolveCrossPageNet(config.ThirdSignalNet, address, "_b");
                            if (!useNativePlc)
                                RequireDistinct(new[] { pNet, nNet, tNet }, "RtdPt100ThreeWire cross-page nets must be distinct.");
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "plc:positive",
                                LaneDescription = "PT100 线A",
                                PlcPin = posPin,
                                CarriesAddress = true,
                                ConnectsToPlc = true,
                                CabinetNet = pNet,
                                IsSignalConductor = true
                            });
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "plc:negative",
                                LaneDescription = "PT100 线B",
                                PlcPin = negPin,
                                CarriesAddress = false,
                                ConnectsToPlc = true,
                                CabinetNet = nNet,
                                IsSignalConductor = true
                            });
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "plc:third",
                                LaneDescription = "PT100 补偿线b",
                                PlcPin = thirdPin,
                                CarriesAddress = false,
                                ConnectsToPlc = true,
                                CabinetNet = tNet,
                                IsSignalConductor = true
                            });
                        }
                        break;

                    case AnalogSignalKind.AnalogOutput4To20mA:
                        plan.SignalCaption = "AO 4-20 mA";
                        expectedTerminals = 2;
                        defaultDevicePins = new[] { "+", "-" };
                        if (useNativePlc)
                            RequireDistinct(new[] { posPin, negPin }, "AnalogOutput4To20mA requires distinct PlcPositivePin and PlcNegativePin.");
                        {
                            string pNet = useNativePlc ? null : ResolveCrossPageNet(config.PositiveSignalNet, address, "+");
                            string nNet = useNativePlc ? null : ResolveCrossPageNet(config.NegativeSignalNet, address, "-");
                            if (!useNativePlc)
                                RequireDistinct(new[] { pNet, nNet }, "AnalogOutput4To20mA signal nets must be distinct.");
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "plc:positive",
                                LaneDescription = "AO 4-20mA+",
                                PlcPin = posPin,
                                CarriesAddress = true,
                                ConnectsToPlc = true,
                                CabinetNet = pNet,
                                IsSignalConductor = true
                            });
                            lanes.Add(new AnalogLanePlan
                            {
                                RoleKey = "plc:negative",
                                LaneDescription = "AO 4-20mA-",
                                PlcPin = negPin,
                                CarriesAddress = false,
                                ConnectsToPlc = true,
                                CabinetNet = nNet,
                                IsSignalConductor = true
                            });
                        }
                        break;

                    default:
                        throw new ArgumentOutOfRangeException("SignalKind");
                }

                if (config.TerminalNumbers == null || config.TerminalNumbers.Length != expectedTerminals)
                    throw new ArgumentException("Expected " + expectedTerminals.ToString(CultureInfo.InvariantCulture) +
                        " signal terminal numbers for " + config.SignalKind + ".", "TerminalNumbers");
                for (int i = 0; i < config.TerminalNumbers.Length; i++)
                    RequireLocalTerminalNumber(config.TerminalNumbers[i], "TerminalNumbers");
                RequireDistinct(config.TerminalNumbers.Concat(new[] { shieldTerm }),
                    "Signal terminal numbers and ShieldTerminal must be distinct on the strip.");

                string[] resolvedDevicePins = ResolvePins(config.DevicePins, defaultDevicePins, "analog device pins");
                for (int i = 0; i < lanes.Count; i++)
                {
                    lanes[i].DevicePin = resolvedDevicePins[i];
                    lanes[i].TerminalNumber = config.TerminalNumbers[i].Trim();
                }
                plan.Lanes = lanes.ToArray();

                if (config.Cable != null)
                {
                    var cable = config.Cable;
                    string cableTag = RequireNonEmpty(cable.Tag, "Cable.Tag", "Supply the shielded cable tag.");
                    RequireNonEmpty(cable.Type, "Cable.Type", "Supply the shielded cable type.");
                    var distinctTags = new List<string> { deviceTag, stripTag, cableTag };
                    if (useNativePlc) distinctTags.Add(config.PlcTag.Trim());
                    RequireDistinct(distinctTags, "Cable tag must be distinct from DeviceTag, StripTag and PlcTag.");
                    if (cable.CoreMap == null)
                        throw new ArgumentException("Supply a CableCoreMap on FieldCableConfig.", "Cable");
                    if (cable.LengthMeters.HasValue && (!IsFinite(cable.LengthMeters.Value) || cable.LengthMeters.Value <= 0))
                        throw new ArgumentException("Cable length must be positive and finite.", "Cable");
                    bool fourWireSignalOnly = config.SignalKind == AnalogSignalKind.FourWire4To20mA &&
                        cable.CoreIds != null && cable.CoreIds.Length == 2;
                    int requiredCores = fourWireSignalOnly ? 2 : expectedTerminals;
                    if (cable.CoreIds == null || cable.CoreIds.Length != requiredCores)
                        throw new ArgumentException("Expected " + requiredCores.ToString(CultureInfo.InvariantCulture) +
                            " physical cable core identifiers for " + config.SignalKind + ".", "Cable");
                    RequireDistinct(cable.CoreIds, "Cable core identifiers must be non-empty and distinct.");
                    if (cable.WireCount < requiredCores)
                        throw new ArgumentException("Cable WireCount must cover all signal cores.", "Cable");
                    plan.CableStartLane = fourWireSignalOnly ? 2 : 0;
                    plan.CableLaneCount = requiredCores;
                }

                return plan;
            }

            private static void BindCableCrossings(Page page, FieldCableConfig cable, double y, double[] laneXs,
                CircuitBlockResult result, string description)
            {
                if (cable == null || laneXs == null || laneXs.Length == 0) return;
                double leftX = laneXs.Min() - 4;
                double rightX = laneXs.Max() + 4;
                string length = cable.LengthMeters.HasValue
                    ? cable.LengthMeters.Value.ToString(CultureInfo.InvariantCulture)
                    : null;
                string cableCaption = String.IsNullOrWhiteSpace(length)
                    ? cable.Type.Trim()
                    : cable.Type.Trim() + " / " + length + " m";
                var mainCable = AddCableDefinition(page, cable.Tag.Trim(),
                    new PointD(leftX, y), new PointD(rightX, y), true,
                    cable.Type.Trim(), length, cable.WireCount, cableCaption, cable.PartNumber);
                mainCable.VisibleName = VisibleLocationTag(cable.Tag.Trim());
                mainCable.SwitchLocalPropertyPlacements(true);
                foreach (var old in mainCable.PropertyPlacements.ToArray())
                    old.Remove();
                EplanApiToolkit.AppendProperty(mainCable, MakeProperty(20010, 0),
                    new PointD(-3.0, 2.8), 1.55, G.TextBase.JustificationType.MiddleRight);
                EplanApiToolkit.AppendProperty(mainCable, Properties.Function.FUNC_TEXT,
                    new PointD(-3.0, -0.5), 1.4, G.TextBase.JustificationType.TopRight);
                if (!String.IsNullOrWhiteSpace(cable.PartNumber))
                {
                    AnyPropertyId cp = Properties.Function.FUNC_ARTICLE_PARTNR;
                    cp.Index = 1;
                    EplanApiToolkit.AppendProperty(mainCable, cp,
                        new PointD(-3.0, -3.5), 1.35, G.TextBase.JustificationType.TopRight);
                }
                result.Cables.Add(mainCable);
                for (int i = 0; i < laneXs.Length; i++)
                {
                    var at = new PointD(laneXs[i], y);
                    bool hooked = false;
                    PlcRegisterCableCrossingHook(page, mainCable, at, cable.CoreIds[i].Trim(), cable.CoreMap, ref hooked);
                    if (!hooked)
                    {
                        var cdp = (ConnectionDefinitionPoint)PlaceSymbol(page, "CDP", 0, at);
                        cdp.Name = cable.Tag.Trim();
                        cdp.IsMainFunction = false;
                        cable.CoreMap.Add(cdp, cable.CoreIds[i].Trim());
                    }
                }
            }

            internal static CircuitBlockResult DrawAnalogChannelLoop(Page page, AnalogChannelConfig config)
            {
                var plan = PlanAnalog(config);
                var result = new CircuitBlockResult();

                double x0 = config.Origin.X;
                double y0 = config.Origin.Y;
                double pitch = config.LanePitchMm;
                int laneCount = plan.Lanes.Length;
                double dir = plan.IsOutput ? 1.0 : -1.0;

                double boxLeft = x0 - 8;
                double boxRight = x0 + (laneCount - 1) * pitch + 8;
                double boxBottom = plan.IsOutput ? y0 - 22 : y0;
                double boxTop = plan.IsOutput ? y0 : y0 + 22;

                var deviceBox = AddDeviceBox(page, config.DeviceTag.Trim(),
                    new PointD(boxLeft, boxBottom), new PointD(boxRight, boxTop),
                    config.Description.Trim(), config.PartNumber, config.ArticleVariant);
                deviceBox.VisibleName = VisibleLocationTag(config.DeviceTag.Trim());
                if (String.IsNullOrWhiteSpace(config.PartNumber))
                {
                    MarkPending(deviceBox, config.Description.Trim(), new PointD(2, -5));
                }
                else
                {
                    deviceBox.SwitchLocalPropertyPlacements(true);
                    foreach (var old in deviceBox.PropertyPlacements.ToArray())
                        old.Remove();
                    double relLeft = boxLeft - deviceBox.Location.X;
                    double relTop = boxTop - deviceBox.Location.Y;
                    EplanApiToolkit.AppendProperty(deviceBox, MakeProperty(20010, 0),
                        new PointD(relLeft + 2.0, relTop - 1.5), 1.55, G.TextBase.JustificationType.TopLeft);
                    EplanApiToolkit.AppendProperty(deviceBox, Properties.Function.FUNC_TEXT,
                        new PointD(relLeft + 2.0, relTop - 5.2), 1.45, G.TextBase.JustificationType.TopLeft);
                    AnyPropertyId partProp = Properties.Function.FUNC_ARTICLE_PARTNR;
                    partProp.Index = 1;
                    EplanApiToolkit.AppendProperty(deviceBox, partProp,
                        new PointD(relLeft + 2.0, relTop - 9.0), 1.35, G.TextBase.JustificationType.TopLeft);
                }
                result.Functions.Add(deviceBox);
                AddZoneLabel(page, plan.SignalCaption, new PointD(boxLeft + 2, boxTop - 13.5), 1.35);

                if (plan.HasRtdBridge)
                {
                    // IEC 60751 3-wire PT100 compensation bridge between pins B (lane 1) and b (lane 2) inside sensor box.
                    double bX = x0 + pitch;
                    double bCompX = x0 + 2 * pitch;
                    double bridgeY = boxBottom + 5;
                    EplanApiToolkit.DashedLineC(page, new PointD(bX, boxBottom), new PointD(bX, bridgeY), 7, 0.18, 2.0, 0.8);
                    EplanApiToolkit.DashedLineC(page, new PointD(bCompX, boxBottom), new PointD(bCompX, bridgeY), 7, 0.18, 2.0, 0.8);
                    EplanApiToolkit.DashedLineC(page, new PointD(bX, bridgeY), new PointD(bCompX, bridgeY), 7, 0.18, 2.0, 0.8);
                }

                double shieldY = y0 + dir * 12;
                double cableY = y0 + dir * 18;
                double termY = y0 + dir * 28;
                double plcY = y0 + dir * 48;

                bool hasSeparateRef = plan.AddSeparatePlcReturnPin && plan.UseNativePlc;
                double refX = x0 + laneCount * pitch;
                double lastSignalOrRefX = hasSeparateRef ? refX : (x0 + (laneCount - 1) * pitch);
                double shieldGap = plan.UseNativePlc ? SnapCeiling(Math.Max(pitch, 16.0), config.GridMm) : pitch;
                double shieldX = lastSignalOrRefX + shieldGap;
                var stripTerminals = new List<Terminal>();

                for (int i = 0; i < laneCount; i++)
                {
                    var lane = plan.Lanes[i];
                    double laneX = x0 + i * pitch;
                    var devPin = PlaceDeviceBoundaryPin(page, config.DeviceTag.Trim(), lane.DevicePin,
                        new PointD(laneX, y0), plan.IsOutput);
                    result.Functions.Add(devPin);
                    result.Ports["device:" + lane.DevicePin] = WorldPin(devPin, 0);

                    var terminal = AddTerminal(page, config.StripTag.Trim(), lane.TerminalNumber,
                        new PointD(laneX, termY), TerminalKind.FeedThrough, description: lane.LaneDescription);
                    PointD upPin, downPin;
                    AlignVerticalTwoPin(terminal, laneX, termY, null, null, out upPin, out downPin);
                    FormatCompactTerminal(terminal);
                    stripTerminals.Add(terminal);
                    result.Terminals.Add(terminal);
                    result.Ports["terminal:" + lane.TerminalNumber] = plan.IsOutput ? upPin : downPin;

                    if (lane.ConnectsToPlc)
                    {
                        if (plan.UseNativePlc)
                        {
                            string analogDataType = String.IsNullOrWhiteSpace(config.DataType) ? "INT" : config.DataType.Trim();
                            var plccp = PlacePlcConnectionPoint(page, config.PlcTag.Trim(),
                                new PointD(laneX, plcY), !plan.IsOutput, config.PlcPlug, lane.PlcPin,
                                plan.PlcDefGroup, plan.PlcDefKind,
                                lane.CarriesAddress ? config.Address : null,
                                analogDataType,
                                lane.CarriesAddress ? config.Description : lane.LaneDescription,
                                pitch);
                            result.Functions.Add(plccp);
                            result.Ports[lane.RoleKey] = WorldPin(plccp, 0);
                        }
                        else
                        {
                            var ip = plan.IsOutput
                                ? AddInterruptionUp(page, lane.CabinetNet, new PointD(laneX, plcY))
                                : AddInterruptionDown(page, lane.CabinetNet, new PointD(laneX, plcY));
                            result.Interruptions.Add(ip);
                            result.Ports[lane.RoleKey] = ip.Location;
                        }
                        if (!String.IsNullOrWhiteSpace(lane.SecondaryCabinetTapNet))
                        {
                            double tapY = (termY + plcY) / 2;
                            AddTee(page, new PointD(laneX, tapY), TeeStem.Right);
                            var tapIp = AddInterruptionRight(page, lane.SecondaryCabinetTapNet, new PointD(laneX + 8, tapY));
                            result.Interruptions.Add(tapIp);
                            result.Ports["return"] = tapIp.Location;
                        }
                    }
                    else
                    {
                        var ip = plan.IsOutput
                            ? AddInterruptionUp(page, lane.CabinetNet, new PointD(laneX, plcY))
                            : AddInterruptionDown(page, lane.CabinetNet, new PointD(laneX, plcY));
                        result.Interruptions.Add(ip);
                        result.Ports[lane.RoleKey] = ip.Location;
                    }
                }

                // Optional separate PLC negative reference pin placed adjacent to PLC positive pin so SH/PE sits cleanly outside PLCC.
                if (hasSeparateRef)
                {
                    string analogRefDataType = String.IsNullOrWhiteSpace(config.DataType) ? "INT" : config.DataType.Trim();
                    var refPin = PlacePlcConnectionPoint(page, config.PlcTag.Trim(),
                        new PointD(refX, plcY), true, config.PlcPlug, plan.SeparatePlcReturnPin,
                        plan.PlcDefGroup, plan.PlcDefKind, null, analogRefDataType, "AI 参考负端", pitch);
                    result.Functions.Add(refPin);
                    result.Ports["plc:negative"] = WorldPin(refPin, 0);
                    var retIp = AddInterruptionUp(page, plan.SeparatePlcReturnNet, new PointD(refX, termY));
                    result.Interruptions.Add(retIp);
                    result.Ports["return"] = retIp.Location;
                }

                // Dedicated shield terminal SH (PE/FE single-ended grounding at cabinet per IEC 61000-5-2),
                // positioned strictly to the right of the PLCC frame so the PE interruption point never falls inside PLCC.
                var shieldTerminal = AddTerminal(page, config.StripTag.Trim(), plan.ShieldTerminal,
                    new PointD(shieldX, termY), TerminalKind.ProtectiveEarth, description: "屏蔽接地");
                PointD shUp, shDown;
                AlignVerticalTwoPin(shieldTerminal, shieldX, termY, null, null, out shUp, out shDown);
                // Mark the field-side clamp pin with native SH potential (single-ended shield drain per IEC 61000-5-2).
                SetShieldPinPotentialSafe(shieldTerminal, plan.IsOutput ? PinBase.Directions.Down : PinBase.Directions.Up);
                FormatCompactTerminal(shieldTerminal);
                stripTerminals.Add(shieldTerminal);
                result.Terminals.Add(shieldTerminal);
                result.Ports["shield:terminal"] = plan.IsOutput ? shUp : shDown;

                var earthIp = plan.IsOutput
                    ? AddInterruptionUp(page, plan.ShieldEarthNet, new PointD(shieldX, plcY))
                    : AddInterruptionDown(page, plan.ShieldEarthNet, new PointD(shieldX, plcY));
                result.Interruptions.Add(earthIp);
                result.Ports["shield:earth"] = earthIp.Location;
                AddWireNumber(page, plan.ShieldEarthNet, new PointD(shieldX, (termY + plcY) / 2), "GNYE");

                // Graphic dashed shield screen wrapping only the signal conductors and draining to the SH terminal.
                var signalIndices = Enumerable.Range(0, laneCount).Where(i => plan.Lanes[i].IsSignalConductor).ToArray();
                double screenLeft = x0 + signalIndices.First() * pitch - 3;
                double screenRight = x0 + signalIndices.Last() * pitch + 3;
                EplanApiToolkit.DashedRectC(page, new PointD(screenLeft, shieldY - 2), new PointD(screenRight, shieldY + 2), 4, 0.18, 2.0, 1.2);
                EplanApiToolkit.DashedLineC(page, new PointD(screenRight, shieldY), new PointD(shieldX, shieldY), 4, 0.18, 2.0, 1.2);
                PointD shFieldPin = plan.IsOutput ? shDown : shUp;
                EplanApiToolkit.DashedLineC(page, new PointD(shieldX, shieldY), shFieldPin, 4, 0.18, 2.0, 1.2);
                AddZoneLabel(page, plan.ShieldTerminal, new PointD(shieldX + 1.5, shieldY + 2), 1.4);

                if (plan.UseNativePlc)
                {
                    var placedPlcPoints = result.Functions
                        .Where(f => f != null && f.Pins != null && f.Pins.Length == 1 &&
                            String.Equals(f.Name.Split(':')[0], config.PlcTag.Trim(), StringComparison.OrdinalIgnoreCase) &&
                            Math.Abs(f.Location.Y - plcY) < 4.0)
                        .ToArray();
                    if (placedPlcPoints.Length > 0)
                    {
                        double minPlcX = placedPlcPoints.Min(f => f.Location.X);
                        double maxPlcX = placedPlcPoints.Max(f => f.Location.X);
                        bool hasLeftNonPlcLane = minPlcX > x0 + Tolerance;
                        double pMinX = minPlcX - (hasLeftNonPlcLane ? 6.5 : 8.0);
                        double pMaxX = maxPlcX + 8.0;
                        double pBoxBottom = plan.IsOutput ? plcY : plcY - 24.0;
                        double pBoxTop = plan.IsOutput ? plcY + 24.0 : plcY;
                        var plcBox = (PLC)PlaceDevice(page, config.PlcTag.Trim(), "SPECIAL", "PLCC", 0,
                            new PointD(pMinX, pBoxTop), "", main: false);
                        plcBox.SetLogicalArea(new PointD(pMinX, pBoxBottom), new PointD(pMaxX, pBoxTop));
                        plcBox.VisibleName = VisibleLocationTag(config.PlcTag.Trim());
                        plcBox.SwitchLocalPropertyPlacements(true);
                        foreach (var old in plcBox.PropertyPlacements.ToArray())
                            old.IsVisible = false;
                        EplanApiToolkit.AppendProperty(plcBox, MakeProperty(20010, 0),
                            new PointD((pMaxX - pMinX) / 2.0, -16.0), 1.65, G.TextBase.JustificationType.TopCenter);
                        result.Functions.Add(plcBox);
                    }
                }

                if (config.Cable != null)
                {
                    var cableXs = Enumerable.Range(plan.CableStartLane, plan.CableLaneCount)
                        .Select(i => x0 + i * pitch).ToArray();
                    BindCableCrossings(page, config.Cable, cableY, cableXs, result, config.Description.Trim());
                }

                TerminalStrip analogStrip = null;
                bool analogStripHandled = false;
                PlcFinalizeTerminalStripHook(page, config.StripTag.Trim(), stripTerminals,
                    null, null, null, config.Description.Trim() + "端子排",
                    ref analogStrip, ref analogStripHandled);
                if (!analogStripHandled)
                    PlaceStripHeader(page, config.StripTag.Trim(), stripTerminals);

                if (!String.IsNullOrWhiteSpace(config.FieldLocation))
                {
                    string plant, loc;
                    PointD locBl = new PointD(boxLeft - 6, boxBottom - 4);
                    PointD locTr = new PointD(boxRight + 6, boxTop + 12);
                    if (TrySplitPlantLocation(config.FieldLocation, out plant, out loc))
                    {
                        bool locHandled = false;
                        PlcAddFieldLocationBoxHook(page, plant, loc, locBl, locTr, config.Description.Trim(), ref locHandled);
                        if (!locHandled)
                            AddLocationBox(page, plant, loc, locBl, locTr, config.Description.Trim());
                    }
                    else
                    {
                        AddZoneLabel(page, config.FieldLocation.Trim(), new PointD(locBl.X, locTr.Y), 1.7);
                    }
                }

                return result;
            }

            private static System.Reflection.PropertyInfo FindScalarPropertySafe(Type type, string name)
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

            private static void SetShieldPinPotentialSafe(Terminal terminal, PinBase.Directions fieldDirection)
            {
                if (terminal == null || terminal.Pins == null) return;
                for (int i = 0; i < terminal.Pins.Length; i++)
                {
                    var pin = terminal.Pins[i];
                    if (pin == null || pin.Direction != fieldDirection) continue;
                    try
                    {
                        var prop = FindScalarPropertySafe(pin.GetType(), "PinPotential");
                        if (prop != null && prop.CanWrite && prop.PropertyType.IsEnum)
                        {
                            object shVal = Enum.Parse(prop.PropertyType, "SH");
                            prop.SetValue(pin, shVal, null);
                        }
                    }
                    catch (ArgumentException) { }
                    catch (System.Reflection.AmbiguousMatchException) { }
                    catch (System.Reflection.TargetInvocationException) { }
                }
            }

            private static bool IsUpperRole(PlcChannelRole role)
            {
                return role == PlcChannelRole.DigitalInput || role == PlcChannelRole.AnalogInput;
            }

            private static void ValidateRoleFieldKind(PlcChannelRole role, PlcFieldDeviceKind kind)
            {
                if (kind == PlcFieldDeviceKind.CrossPageOnly) return;
                switch (role)
                {
                    case PlcChannelRole.DigitalInput:
                        if (kind != PlcFieldDeviceKind.PushButtonNO &&
                            kind != PlcFieldDeviceKind.PushButtonNC &&
                            kind != PlcFieldDeviceKind.Sensor3WirePnp &&
                            kind != PlcFieldDeviceKind.Sensor3WireNpn)
                            throw new ArgumentException("DigitalInput channel cannot host field device kind " + kind + ".");
                        return;
                    case PlcChannelRole.DigitalOutput:
                        if (kind != PlcFieldDeviceKind.RelayCoil &&
                            kind != PlcFieldDeviceKind.SolenoidValve &&
                            kind != PlcFieldDeviceKind.PilotLamp)
                            throw new ArgumentException("DigitalOutput channel cannot host field device kind " + kind + ".");
                        return;
                    case PlcChannelRole.AnalogInput:
                    case PlcChannelRole.AnalogOutput:
                        if (kind != PlcFieldDeviceKind.AnalogTransmitter)
                            throw new ArgumentException(role + " channel requires CrossPageOnly or AnalogTransmitter.");
                        return;
                    default:
                        throw new ArgumentOutOfRangeException("Role");
                }
            }

            private static readonly System.Text.RegularExpressions.Regex DiOnlyDescPattern =
                new System.Text.RegularExpressions.Regex(@"\bDI\s*(?:\d+\s*X|\d+)\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

            private static readonly System.Text.RegularExpressions.Regex DoOnlyDescPattern =
                new System.Text.RegularExpressions.Regex(@"\bD[OQ]\s*(?:\d+\s*X|\d+)\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

            private static readonly System.Text.RegularExpressions.Regex AiOnlyDescPattern =
                new System.Text.RegularExpressions.Regex(@"\bAI\s*(?:\d+\s*X|\d+)\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

            private static readonly System.Text.RegularExpressions.Regex AoOnlyDescPattern =
                new System.Text.RegularExpressions.Regex(@"\bA[OQ]\s*(?:\d+\s*X|\d+)\b",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

            private static PlcChannelRole? InferSingleRoleModuleFromMetadata(PlcStationConfig config)
            {
                string part = TrimOrEmpty(config.PlcPartNumber).ToUpperInvariant();
                string desc = TrimOrEmpty(config.PlcDescription).ToUpperInvariant();
                string combined = (part + " " + desc).Trim();
                if (combined.Length == 0) return null;

                // Never restrict multi-function CPUs or combo/mixed I/O modules.
                bool looksLikeCpuOrCombo =
                    combined.IndexOf("CPU", StringComparison.Ordinal) >= 0 ||
                    combined.IndexOf("MIXED", StringComparison.Ordinal) >= 0 ||
                    combined.IndexOf("DI/DO", StringComparison.Ordinal) >= 0 ||
                    combined.IndexOf("DI/DQ", StringComparison.Ordinal) >= 0 ||
                    combined.IndexOf("DI/AI", StringComparison.Ordinal) >= 0 ||
                    combined.IndexOf("AI/AO", StringComparison.Ordinal) >= 0 ||
                    combined.IndexOf("AI/AQ", StringComparison.Ordinal) >= 0 ||
                    (combined.IndexOf("入", StringComparison.Ordinal) >= 0 && combined.IndexOf("出", StringComparison.Ordinal) >= 0);
                if (looksLikeCpuOrCombo) return null;

                // Deterministic part-number family heuristics for single-role I/O cards.
                if (part.IndexOf("6ES7131", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("6ES7221", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("6ES7321", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("6ES7521", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("1756-IB", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("1769-IQ", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("1734-IB", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("NX-ID", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("CJ1W-ID", StringComparison.Ordinal) >= 0)
                    return PlcChannelRole.DigitalInput;

                if (part.IndexOf("6ES7132", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("6ES7222", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("6ES7322", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("6ES7522", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("1756-OB", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("1769-OB", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("1734-OB", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("NX-OD", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("CJ1W-OD", StringComparison.Ordinal) >= 0)
                    return PlcChannelRole.DigitalOutput;

                if (part.IndexOf("6ES7134", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("6ES7231", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("6ES7331", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("6ES7531", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("1756-IF", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("1769-IF", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("1734-IE", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("NX-AD", StringComparison.Ordinal) >= 0)
                    return PlcChannelRole.AnalogInput;

                if (part.IndexOf("6ES7135", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("6ES7232", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("6ES7332", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("6ES7532", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("1756-OF", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("1769-OF", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("1734-OE", StringComparison.Ordinal) >= 0 ||
                    part.IndexOf("NX-DA", StringComparison.Ordinal) >= 0)
                    return PlcChannelRole.AnalogOutput;

                // Description-level single-role patterns (only when strictly one role token is present).
                bool hasDi = DiOnlyDescPattern.IsMatch(desc);
                bool hasDo = DoOnlyDescPattern.IsMatch(desc);
                bool hasAi = AiOnlyDescPattern.IsMatch(desc);
                bool hasAo = AoOnlyDescPattern.IsMatch(desc);
                int roleHits = (hasDi ? 1 : 0) + (hasDo ? 1 : 0) + (hasAi ? 1 : 0) + (hasAo ? 1 : 0);
                if (roleHits == 1)
                {
                    if (hasDi) return PlcChannelRole.DigitalInput;
                    if (hasDo) return PlcChannelRole.DigitalOutput;
                    if (hasAi) return PlcChannelRole.AnalogInput;
                    if (hasAo) return PlcChannelRole.AnalogOutput;
                }
                return null;
            }

            private static void ValidateModuleIoRoles(PlcStationConfig config)
            {
                if (config == null || config.Channels == null) return;
                if (config.AllowedRoles != null && config.AllowedRoles.Length > 0)
                {
                    var allowed = new HashSet<PlcChannelRole>(config.AllowedRoles);
                    for (int i = 0; i < config.Channels.Length; i++)
                    {
                        var ch = config.Channels[i];
                        if (ch == null) continue;
                        if (!allowed.Contains(ch.Role))
                            throw new ArgumentException("PLC channel role " + ch.Role + " (pin " + TrimOrEmpty(ch.Pin) +
                                ") is not permitted by AllowedRoles on module " + TrimOrEmpty(config.PlcTag) + ".");
                    }
                    return;
                }
                if (config.AllowMixedIoOverride) return;

                PlcChannelRole? inferred = InferSingleRoleModuleFromMetadata(config);
                if (!inferred.HasValue) return;
                string moduleId = !String.IsNullOrWhiteSpace(config.PlcPartNumber)
                    ? config.PlcPartNumber.Trim() : TrimOrEmpty(config.PlcDescription);
                for (int i = 0; i < config.Channels.Length; i++)
                {
                    var ch = config.Channels[i];
                    if (ch == null) continue;
                    if (ch.Role != inferred.Value)
                        throw new ArgumentException("PLC module '" + TrimOrEmpty(config.PlcTag) + "' (" + moduleId +
                            ") is a " + inferred.Value + "-only module, but channel pin '" + TrimOrEmpty(ch.Pin) +
                            "' declares role " + ch.Role + ". Move the channel to an appropriate module or set AllowMixedIoOverride = true.");
                }
            }

            private static void ValidateStationConfig(PlcStationConfig config,
                out PlcPowerPinSpec[] upperPowerAll, out PlcPowerPinSpec[] lowerPowerAll,
                out PlcChannelSpec[] upperChannelsAll, out PlcChannelSpec[] lowerChannelsAll)
            {
                RequireNonEmpty(config.PlcTag, "PlcTag", "Supply the PLC full device tag.");
                if (config.MaxChannelsPerSide < 1)
                    throw new ArgumentOutOfRangeException("MaxChannelsPerSide", "MaxChannelsPerSide must be at least 1.");
                if (!IsFinite(config.GridMm) || config.GridMm <= 0)
                    throw new ArgumentOutOfRangeException("GridMm");
                if (!IsFinite(config.AreaLeft) || !IsFinite(config.AreaRight) || config.AreaRight <= config.AreaLeft)
                    throw new ArgumentException("Supply a positive horizontal drawing area.", "AreaRight");
                if (!IsFinite(config.AreaBottom) || !IsFinite(config.AreaTop) || config.AreaTop <= config.AreaBottom)
                    throw new ArgumentException("Supply a positive vertical drawing area.", "AreaTop");
                if (!IsFinite(config.MinColumnPitchMm) || config.MinColumnPitchMm <= 0)
                    throw new ArgumentOutOfRangeException("MinColumnPitchMm");
                if (!IsFinite(config.MaxColumnPitchMm) || config.MaxColumnPitchMm < config.MinColumnPitchMm)
                    throw new ArgumentOutOfRangeException("MaxColumnPitchMm");
                if (!IsFinite(config.PowerPinPitchMm) || config.PowerPinPitchMm < 8)
                    throw new ArgumentOutOfRangeException("PowerPinPitchMm");
                if (!IsFinite(config.BoxBottomY) || !IsFinite(config.BoxTopY) || config.BoxTopY - config.BoxBottomY < 32)
                    throw new ArgumentException("PLCC box height must be at least 32 mm so inset PLCCP labels never collide with pins.");
                if (config.BoxBottomY < config.AreaBottom + 16 || config.BoxTopY > config.AreaTop - 16)
                    throw new ArgumentException("PLCC box must lie inside the vertical drawing area with margin.");
                if (config.Channels == null || config.Channels.Length == 0)
                    throw new ArgumentException("Supply at least one PLC channel in Channels.", "Channels");

                ValidateModuleIoRoles(config);

                var usedHardwarePins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var usedAddresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var usedTerminals = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                var upperPower = new List<PlcPowerPinSpec>();
                var lowerPower = new List<PlcPowerPinSpec>();
                if (config.PowerPins != null)
                {
                    foreach (var p in config.PowerPins)
                    {
                        if (p == null) throw new ArgumentException("PowerPins cannot contain null entries.", "PowerPins");
                        string pin = RequireNonEmpty(p.Pin, "PowerPins", "Every PlcPowerPinSpec requires a Pin designation.");
                        RequireNonEmpty(p.NetName, "PowerPins", "Every PlcPowerPinSpec requires a NetName.");
                        if (p.Group <= 0 || p.Kind <= 0)
                            throw new ArgumentException("PlcPowerPinSpec Group and Kind must be positive.");
                        string hwKey = TrimOrEmpty(p.Plug) + ":" + pin;
                        if (!usedHardwarePins.Add(hwKey))
                            throw new ArgumentException("Duplicate PLC hardware pin: " + hwKey);
                        if (p.UpperSide) upperPower.Add(p);
                        else lowerPower.Add(p);
                    }
                }

                var upperCh = new List<PlcChannelSpec>();
                var lowerCh = new List<PlcChannelSpec>();
                foreach (var ch in config.Channels)
                {
                    if (ch == null) throw new ArgumentException("Channels cannot contain null entries.", "Channels");
                    if (!Enum.IsDefined(typeof(PlcChannelRole), ch.Role))
                        throw new ArgumentOutOfRangeException("Role");
                    if (!Enum.IsDefined(typeof(PlcFieldDeviceKind), ch.FieldKind))
                        throw new ArgumentOutOfRangeException("FieldKind");
                    ValidateRoleFieldKind(ch.Role, ch.FieldKind);

                    string pin = RequireNonEmpty(ch.Pin, "Channels", "Every PlcChannelSpec requires a Pin designation.");
                    string plug = TrimOrEmpty(ch.Plug);
                    if (!usedHardwarePins.Add(plug + ":" + pin))
                        throw new ArgumentException("Duplicate PLC hardware pin: " + plug + ":" + pin);
                    if (!String.IsNullOrWhiteSpace(ch.SecondPin))
                    {
                        if (!usedHardwarePins.Add(plug + ":" + ch.SecondPin.Trim()))
                            throw new ArgumentException("Duplicate PLC hardware pin: " + plug + ":" + ch.SecondPin.Trim());
                    }
                    if (!String.IsNullOrWhiteSpace(ch.ThirdPin))
                    {
                        if (!usedHardwarePins.Add(plug + ":" + ch.ThirdPin.Trim()))
                            throw new ArgumentException("Duplicate PLC hardware pin: " + plug + ":" + ch.ThirdPin.Trim());
                    }

                    string address = TrimOrEmpty(ch.Address);
                    if (address.Length > 0 && !usedAddresses.Add(address))
                        throw new ArgumentException("Duplicate PLC address: " + address);

                    if (ch.FieldKind != PlcFieldDeviceKind.CrossPageOnly)
                    {
                        string devTag = RequireNonEmpty(ch.FieldDeviceTag, "FieldDeviceTag",
                            "Field device kind " + ch.FieldKind + " requires FieldDeviceTag.");
                        if (String.Equals(devTag, config.PlcTag.Trim(), StringComparison.OrdinalIgnoreCase))
                            throw new ArgumentException("FieldDeviceTag must be distinct from PlcTag.");
                    }

                    if (ch.FieldPins != null && ch.FieldPins.Length > 0)
                    {
                        int expectedFieldPins = (ch.FieldKind == PlcFieldDeviceKind.Sensor3WirePnp ||
                            ch.FieldKind == PlcFieldDeviceKind.Sensor3WireNpn) ? 3 : 2;
                        if (ch.FieldKind != PlcFieldDeviceKind.AnalogTransmitter &&
                            ch.FieldKind != PlcFieldDeviceKind.CrossPageOnly &&
                            ch.FieldPins.Length != expectedFieldPins)
                            throw new ArgumentException("FieldPins count does not match " + ch.FieldKind + ".");
                        RequireDistinct(ch.FieldPins, "FieldPins must be non-empty and distinct.");
                    }

                    if (!String.IsNullOrWhiteSpace(ch.TerminalNumber))
                    {
                        RequireLocalTerminalNumber(ch.TerminalNumber, "TerminalNumber");
                        if (String.IsNullOrWhiteSpace(config.StripTag))
                            throw new ArgumentException("Supply StripTag on PlcStationConfig when channels define TerminalNumber.");
                        if (!usedTerminals.Add(ch.TerminalNumber.Trim()))
                            throw new ArgumentException("Duplicate terminal designation on strip: " + ch.TerminalNumber.Trim());
                    }
                    if (ch.ExtraTerminalNumbers != null)
                    {
                        foreach (string extraTerm in ch.ExtraTerminalNumbers)
                        {
                            RequireLocalTerminalNumber(extraTerm, "ExtraTerminalNumbers");
                            if (String.IsNullOrWhiteSpace(config.StripTag))
                                throw new ArgumentException("Supply StripTag on PlcStationConfig when channels define ExtraTerminalNumbers.");
                            if (!usedTerminals.Add(extraTerm.Trim()))
                                throw new ArgumentException("Duplicate terminal designation on strip: " + extraTerm.Trim());
                        }
                    }

                    if (!String.IsNullOrWhiteSpace(ch.ShieldTerminal))
                    {
                        RequireLocalTerminalNumber(ch.ShieldTerminal, "ShieldTerminal");
                        if (String.IsNullOrWhiteSpace(config.StripTag))
                            throw new ArgumentException("Supply StripTag on PlcStationConfig when channels define ShieldTerminal.");
                        if (!usedTerminals.Add(ch.ShieldTerminal.Trim()))
                            throw new ArgumentException("Duplicate terminal designation on strip: " + ch.ShieldTerminal.Trim());
                    }

                    if (IsUpperRole(ch.Role)) upperCh.Add(ch);
                    else lowerCh.Add(ch);
                }

                upperPowerAll = upperPower.ToArray();
                lowerPowerAll = lowerPower.ToArray();
                upperChannelsAll = upperCh.ToArray();
                lowerChannelsAll = lowerCh.ToArray();
            }

            private static ContactGroupPlan[] PlanRelayContacts(PlcChannelSpec[] lowerChannels)
            {
                var groups = new List<ContactGroupPlan>();
                var map = new Dictionary<string, ContactGroupPlan>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < lowerChannels.Length; i++)
                {
                    var ch = lowerChannels[i];
                    if (ch.FieldKind != PlcFieldDeviceKind.RelayCoil) continue;
                    string feed = TrimOrEmpty(ch.OutputContactPageNet);
                    string target = TrimOrEmpty(ch.RelayContactTargetNet);
                    if (feed.Length == 0 && target.Length == 0) continue;
                    string key = feed + "\u001f" + target;
                    ContactGroupPlan group;
                    if (feed.Length > 0 && target.Length > 0 && map.TryGetValue(key, out group))
                    {
                        group.ChannelIndices.Add(i);
                    }
                    else
                    {
                        group = new ContactGroupPlan { Key = key, FeedNet = feed, TargetNet = target };
                        group.ChannelIndices.Add(i);
                        groups.Add(group);
                        if (feed.Length > 0 && target.Length > 0) map[key] = group;
                    }
                }
                return groups.ToArray();
            }

            private static double[] AssignPowerPinColumns(PlcPowerPinSpec[] pins, double[] nonFeCols, double[] rightFeCols)
            {
                var result = new double[pins.Length];
                int nonFeIdx = 0;
                int rightIdx = 0;
                for (int i = 0; i < pins.Length; i++)
                {
                    if (pins[i].Kind == 4) result[i] = rightFeCols[rightIdx++];
                    else result[i] = nonFeCols[nonFeIdx++];
                }
                return result;
            }

            private static double MaxChannelFootprintRight(PlcChannelSpec[] channels, double[] xs, double grid, double fallback)
            {
                double maxRight = fallback;
                double subStep = 2 * grid;
                for (int i = 0; i < channels.Length; i++)
                {
                    int extra = 0;
                    if (!String.IsNullOrWhiteSpace(channels[i].SecondPin)) extra++;
                    if (!String.IsNullOrWhiteSpace(channels[i].ThirdPin)) extra++;
                    if (channels[i].FieldKind == PlcFieldDeviceKind.AnalogTransmitter &&
                        !String.IsNullOrWhiteSpace(channels[i].ShieldTerminal)) extra++;
                    double right = xs[i] + extra * subStep;
                    if (right > maxRight) maxRight = right;
                }
                return maxRight;
            }

            private static void VerifySortedNoOverlap(double[] xs, double minGap, double boxLeft, double boxRight,
                double grid, string label)
            {
                if (xs.Length == 0) return;
                var sorted = xs.OrderBy(v => v).ToArray();
                for (int i = 0; i < sorted.Length; i++)
                {
                    if (Math.Abs(sorted[i] / grid - Math.Round(sorted[i] / grid)) > 1e-6)
                        throw new InvalidOperationException(label + " coordinate is not aligned to GridMm.");
                    if (sorted[i] < boxLeft + grid - Tolerance || sorted[i] > boxRight - grid + Tolerance)
                        throw new ArgumentException(label + " exceeds PLCC box bounds; reduce MaxChannelsPerSide or enlarge the frame.");
                    if (i > 0 && sorted[i] - sorted[i - 1] < minGap - Tolerance)
                        throw new ArgumentException(label + " columns overlap; reduce MaxChannelsPerSide or enlarge the frame.");
                }
            }

            internal static IList<PlcPageSlice> PlanPagination(PlcStationConfig config)
            {
                PlcPowerPinSpec[] upperPowerAll, lowerPowerAll;
                PlcChannelSpec[] upperChannelsAll, lowerChannelsAll;
                ValidateStationConfig(config, out upperPowerAll, out lowerPowerAll, out upperChannelsAll, out lowerChannelsAll);

                double grid = config.GridMm;
                double boxBottom = SnapToGrid(config.BoxBottomY, grid);
                double boxTop = SnapToGrid(config.BoxTopY, grid);
                if (boxTop - boxBottom < 32)
                    throw new ArgumentException("Grid-snapped PLCC box height must be at least 32 mm.");

                double upperRoom = config.AreaTop - boxTop;
                double lowerRoom = boxBottom - config.AreaBottom;
                if (upperChannelsAll.Length > 0 && upperRoom < 64)
                    throw new ArgumentException("Insufficient vertical clearance above PLCC box for input circuits.");
                if (upperChannelsAll.Length == 0 && upperPowerAll.Length > 0 && upperRoom < 24)
                    throw new ArgumentException("Insufficient vertical clearance above PLCC box for upper power pins.");
                if (lowerChannelsAll.Length > 0 && lowerRoom < 64)
                    throw new ArgumentException("Insufficient vertical clearance below PLCC box for output circuits.");
                if (lowerChannelsAll.Length == 0 && lowerPowerAll.Length > 0 && lowerRoom < 24)
                    throw new ArgumentException("Insufficient vertical clearance below PLCC box for lower power pins.");

                double upperPowerBusY, upperTerminalY, upperCableY, upperFieldY, upperBusY;
                if (upperRoom >= 100)
                {
                    upperPowerBusY = SnapToGrid(boxTop + 16, grid);
                    upperTerminalY = SnapToGrid(boxTop + 28, grid);
                    upperCableY = SnapToGrid(boxTop + 40, grid);
                    upperFieldY = SnapToGrid(boxTop + 68, grid);
                    upperBusY = SnapToGrid(boxTop + 88, grid);
                }
                else
                {
                    upperPowerBusY = SnapToGrid(boxTop + Math.Max(12, 3 * grid), grid);
                    upperTerminalY = SnapToGrid(boxTop + Math.Max(16, Math.Round(upperRoom * 0.25 / grid) * grid), grid);
                    upperCableY = SnapToGrid(boxTop + Math.Max(24, Math.Round(upperRoom * 0.40 / grid) * grid), grid);
                    upperFieldY = SnapToGrid(boxTop + Math.Max(40, Math.Round(upperRoom * 0.65 / grid) * grid), grid);
                    upperBusY = SnapToGrid(boxTop + Math.Max(52, Math.Round(upperRoom * 0.85 / grid) * grid), grid);
                }

                double lowerPowerBusY, lowerTerminalY, lowerCableY, lowerFieldY, lowerBusY;
                if (lowerRoom >= 80)
                {
                    lowerTerminalY = SnapToGrid(boxBottom - 24, grid);
                    lowerCableY = SnapToGrid(boxBottom - 36, grid);
                    lowerFieldY = SnapToGrid(boxBottom - 52, grid);
                    lowerBusY = SnapToGrid(boxBottom - 76, grid);
                    lowerPowerBusY = SnapToGrid(boxBottom - 68, grid);
                }
                else
                {
                    lowerTerminalY = SnapToGrid(boxBottom - Math.Max(16, Math.Round(lowerRoom * 0.28 / grid) * grid), grid);
                    lowerCableY = SnapToGrid(boxBottom - Math.Max(24, Math.Round(lowerRoom * 0.44 / grid) * grid), grid);
                    lowerFieldY = SnapToGrid(boxBottom - Math.Max(36, Math.Round(lowerRoom * 0.65 / grid) * grid), grid);
                    lowerBusY = SnapToGrid(boxBottom - Math.Max(52, Math.Round(lowerRoom * 0.88 / grid) * grid), grid);
                    lowerPowerBusY = SnapToGrid(lowerBusY + 2 * grid, grid);
                }

                if (upperChannelsAll.Length > 0 &&
                    !(boxTop < upperPowerBusY && upperPowerBusY < upperTerminalY && upperTerminalY < upperCableY &&
                      upperCableY < upperFieldY && upperFieldY < upperBusY && upperBusY <= config.AreaTop - grid))
                    throw new ArgumentException("Upper PLC schematic rows do not fit within the drawing area.");
                if (lowerChannelsAll.Length > 0 &&
                    !(config.AreaBottom + grid <= lowerBusY && lowerBusY < lowerFieldY && lowerFieldY < lowerCableY &&
                      lowerCableY < lowerTerminalY && lowerTerminalY < boxBottom))
                    throw new ArgumentException("Lower PLC schematic rows do not fit within the drawing area.");

                int maxPerSide = config.MaxChannelsPerSide;
                int upperPages = (upperChannelsAll.Length + maxPerSide - 1) / maxPerSide;
                int lowerPages = (lowerChannelsAll.Length + maxPerSide - 1) / maxPerSide;
                int pageCount = Math.Max(1, Math.Max(upperPages, lowerPages));
                string titlePrefix = String.IsNullOrWhiteSpace(config.PageTitlePrefix) ? "PLC I/O" : config.PageTitlePrefix.Trim();

                double powerPitch = SnapCeiling(config.PowerPinPitchMm, grid);
                double pad = SnapCeiling(Math.Max(8, 2 * grid), grid);
                double leftFeedMargin = SnapCeiling(Math.Max(20, 5 * grid), grid);

                var slices = new List<PlcPageSlice>(pageCount);
                for (int p = 0; p < pageCount; p++)
                {
                    var upperCh = upperChannelsAll.Skip(p * maxPerSide).Take(maxPerSide).ToArray();
                    var lowerCh = lowerChannelsAll.Skip(p * maxPerSide).Take(maxPerSide).ToArray();
                    bool includePower = p == 0 || config.RepeatPowerPinsOnAllPages;
                    var upperPow = includePower ? upperPowerAll : new PlcPowerPinSpec[0];
                    var lowerPow = includePower ? lowerPowerAll : new PlcPowerPinSpec[0];

                    int upperNonFePowCount = upperPow.Count(item => item.Kind != 4);
                    int lowerNonFePowCount = lowerPow.Count(item => item.Kind != 4);
                    int nonFePowerCount = Math.Max(upperNonFePowCount, lowerNonFePowCount);

                    int upperFeCount = upperPow.Count(item => item.Kind == 4);
                    int lowerFeCount = lowerPow.Count(item => item.Kind == 4);
                    int rightFeCount = Math.Max(upperFeCount, lowerFeCount);

                    var contactGroups = PlanRelayContacts(lowerCh);
                    double contactStep = SnapCeiling(24, grid);
                    double contactReserve = contactGroups.Length > 0
                        ? SnapCeiling(Math.Max(28, contactGroups.Length * contactStep + 8), grid)
                        : 0;
                    double rightMargin = contactGroups.Length > 0
                        ? contactReserve + pad
                        : SnapCeiling(Math.Max(12, 3 * grid), grid);

                    double plcAreaLeft = SnapCeiling(config.AreaLeft + leftFeedMargin, grid);
                    double plcAreaRight = SnapFloor(config.AreaRight - rightMargin, grid);
                    if (plcAreaRight - plcAreaLeft < 48)
                        throw new ArgumentException("Insufficient horizontal drawing area for PLC module; split the page or enlarge the frame.");

                    double[] nonFePowerCols;
                    double[] rightFeCols;
                    double[] upperChX;
                    double[] lowerChX;

                    if (config.PlacePowerPinsOnRight)
                    {
                        int totalRightPowCount = nonFePowerCount + rightFeCount;
                        double channelAreaLeft = plcAreaLeft;
                        double rightPowerReserve = totalRightPowCount > 0 ? totalRightPowCount * powerPitch + pad : 0;
                        double channelAreaRight = plcAreaRight - rightPowerReserve;

                        if ((upperCh.Length > 0 || lowerCh.Length > 0) && channelAreaRight <= channelAreaLeft)
                            throw new ArgumentException("No horizontal room remains for PLC channels beside power pins; split across pages or reduce MaxChannelsPerSide.");

                        upperChX = upperCh.Length > 0
                            ? AutoColumns(channelAreaLeft, channelAreaRight, upperCh.Length, grid,
                                config.MinColumnPitchMm, config.MaxColumnPitchMm, pad)
                            : new double[0];
                        lowerChX = lowerCh.Length > 0
                            ? AutoColumns(channelAreaLeft, channelAreaRight, lowerCh.Length, grid,
                                config.MinColumnPitchMm, config.MaxColumnPitchMm, pad)
                            : new double[0];

                        // Verify inline multi-pin analog sub-columns have clearance inside their pitch.
                        CheckSubPinClearance(upperCh, upperChX, channelAreaRight, grid);
                        CheckSubPinClearance(lowerCh, lowerChX, channelAreaRight, grid);

                        double rightmostChannel = MaxChannelFootprintRight(upperCh, upperChX, grid,
                            MaxChannelFootprintRight(lowerCh, lowerChX, grid, plcAreaLeft + pad - powerPitch));

                        nonFePowerCols = new double[nonFePowerCount];
                        for (int k = 0; k < nonFePowerCount; k++)
                        {
                            double px = SnapCeiling(rightmostChannel + (k + 1) * powerPitch, grid);
                            if (px > plcAreaRight - pad + Tolerance)
                                throw new ArgumentException("Right-side power pin exceeds PLC drawing width; split across pages or enlarge the frame.");
                            nonFePowerCols[k] = px;
                        }

                        double rightmostNonFe = nonFePowerCount > 0 ? nonFePowerCols[nonFePowerCount - 1] : rightmostChannel;
                        rightFeCols = new double[rightFeCount];
                        for (int k = 0; k < rightFeCount; k++)
                        {
                            double feX = SnapCeiling(rightmostNonFe + (k + 1) * powerPitch, grid);
                            if (feX > plcAreaRight - pad + Tolerance)
                                throw new ArgumentException("FE power pin exceeds PLC drawing width; split across pages or enlarge the frame.");
                            rightFeCols[k] = feX;
                        }
                    }
                    else
                    {
                        nonFePowerCols = new double[nonFePowerCount];
                        double firstPowerX = SnapCeiling(plcAreaLeft + pad, grid);
                        for (int k = 0; k < nonFePowerCount; k++)
                            nonFePowerCols[k] = firstPowerX + k * powerPitch;

                        double channelAreaLeft = nonFePowerCount > 0
                            ? nonFePowerCols[nonFePowerCount - 1] + powerPitch
                            : plcAreaLeft;
                        double feReserve = rightFeCount > 0 ? rightFeCount * powerPitch + pad : 0;
                        double channelAreaRight = plcAreaRight - feReserve;

                        if ((upperCh.Length > 0 || lowerCh.Length > 0) && channelAreaRight <= channelAreaLeft)
                            throw new ArgumentException("No horizontal room remains for PLC channels beside power pins; split across pages or reduce MaxChannelsPerSide.");

                        upperChX = upperCh.Length > 0
                            ? AutoColumns(channelAreaLeft, channelAreaRight, upperCh.Length, grid,
                                config.MinColumnPitchMm, config.MaxColumnPitchMm, pad)
                            : new double[0];
                        lowerChX = lowerCh.Length > 0
                            ? AutoColumns(channelAreaLeft, channelAreaRight, lowerCh.Length, grid,
                                config.MinColumnPitchMm, config.MaxColumnPitchMm, pad)
                            : new double[0];

                        // Verify inline multi-pin analog sub-columns have clearance inside their pitch.
                        CheckSubPinClearance(upperCh, upperChX, channelAreaRight, grid);
                        CheckSubPinClearance(lowerCh, lowerChX, channelAreaRight, grid);

                        double rightmostNonFe = nonFePowerCount > 0 ? nonFePowerCols[nonFePowerCount - 1] : plcAreaLeft + pad;
                        rightmostNonFe = MaxChannelFootprintRight(upperCh, upperChX, grid, rightmostNonFe);
                        rightmostNonFe = MaxChannelFootprintRight(lowerCh, lowerChX, grid, rightmostNonFe);

                        rightFeCols = new double[rightFeCount];
                        for (int k = 0; k < rightFeCount; k++)
                        {
                            double feX = SnapCeiling(rightmostNonFe + (k + 1) * powerPitch, grid);
                            if (feX > plcAreaRight - pad + Tolerance)
                                throw new ArgumentException("FE power pin exceeds PLC drawing width; split across pages or enlarge the frame.");
                            rightFeCols[k] = feX;
                        }
                    }

                    double[] upperPowX = AssignPowerPinColumns(upperPow, nonFePowerCols, rightFeCols);
                    double[] lowerPowX = AssignPowerPinColumns(lowerPow, nonFePowerCols, rightFeCols);

                    var allPinX = upperPowX.Concat(lowerPowX).Concat(upperChX).Concat(lowerChX).ToArray();
                    double boxLeft = SnapFloor(allPinX.Min() - pad, grid);
                    double boxRight = SnapCeiling(allPinX.Max() + pad, grid);
                    double minBoxWidth = Math.Min(80, plcAreaRight - plcAreaLeft);
                    if (boxRight - boxLeft < minBoxWidth)
                    {
                        double mid = (boxLeft + boxRight) / 2.0;
                        boxLeft = SnapFloor(mid - minBoxWidth / 2.0, grid);
                        boxRight = SnapCeiling(boxLeft + minBoxWidth, grid);
                        if (boxLeft < plcAreaLeft) { boxLeft = plcAreaLeft; boxRight = SnapCeiling(boxLeft + minBoxWidth, grid); }
                        if (boxRight > plcAreaRight) { boxRight = plcAreaRight; boxLeft = SnapFloor(boxRight - minBoxWidth, grid); }
                    }

                    if (boxLeft < config.AreaLeft + grid - Tolerance || boxRight > config.AreaRight - grid + Tolerance)
                        throw new ArgumentException("Elastic PLCC box exceeds drawing frame boundaries.");

                    // Horizontally center narrow PLC slices (<= 6 channels per side, no right-hand relay contacts)
                    // so the combined block + left labels/feed + right power pins balance around the sheet midpoint.
                    if (Math.Max(upperCh.Length, lowerCh.Length) <= 6 && contactGroups.Length == 0)
                    {
                        bool hasLeftCommonBus =
                            upperCh.Any(c => c.FieldKind != PlcFieldDeviceKind.CrossPageOnly && !String.IsNullOrWhiteSpace(c.CommonNet)) ||
                            lowerCh.Any(c => c.FieldKind != PlcFieldDeviceKind.CrossPageOnly && !String.IsNullOrWhiteSpace(c.CommonNet)) ||
                            (!config.PlacePowerPinsOnRight && nonFePowerCount > 0);
                        bool hasLeftFieldLabels =
                            upperCh.Any(c => c.FieldKind != PlcFieldDeviceKind.CrossPageOnly) ||
                            lowerCh.Any(c => c.FieldKind != PlcFieldDeviceKind.CrossPageOnly);
                        double leftExt = hasLeftCommonBus ? 46.0 : (hasLeftFieldLabels ? 30.0 : 0.0);
                        double estLeft = Math.Max(config.AreaLeft, boxLeft - leftExt);
                        double estRight = boxRight;
                        double targetCenterX = (config.AreaLeft + config.AreaRight) / 2.0 -
                            (config.AreaLeft >= 36.0 && config.AreaRight >= 390.0 ? 8.0 : 0.0);
                        double desiredShiftX = SnapToGrid(targetCenterX - (estLeft + estRight) / 2.0, grid);
                        double minShiftX = plcAreaLeft - boxLeft;
                        double maxShiftX = plcAreaRight - boxRight;
                        if (desiredShiftX < minShiftX) desiredShiftX = SnapCeiling(minShiftX, grid);
                        if (desiredShiftX > maxShiftX) desiredShiftX = SnapFloor(maxShiftX, grid);
                        if (Math.Abs(desiredShiftX) > Tolerance &&
                            boxLeft + desiredShiftX >= plcAreaLeft - Tolerance &&
                            boxRight + desiredShiftX <= plcAreaRight + Tolerance)
                        {
                            boxLeft += desiredShiftX;
                            boxRight += desiredShiftX;
                            for (int k = 0; k < upperChX.Length; k++) upperChX[k] += desiredShiftX;
                            for (int k = 0; k < lowerChX.Length; k++) lowerChX[k] += desiredShiftX;
                            for (int k = 0; k < upperPowX.Length; k++) upperPowX[k] += desiredShiftX;
                            for (int k = 0; k < lowerPowX.Length; k++) lowerPowX[k] += desiredShiftX;
                        }
                    }

                    VerifySortedNoOverlap(upperPowX.Concat(upperChX).ToArray(), Math.Min(powerPitch, config.MinColumnPitchMm),
                        boxLeft, boxRight, grid, "Upper PLC pins");
                    VerifySortedNoOverlap(lowerPowX.Concat(lowerChX).ToArray(), Math.Min(powerPitch, config.MinColumnPitchMm),
                        boxLeft, boxRight, grid, "Lower PLC pins");

                    double relayAreaLeft = 0;
                    var relayXs = new double[lowerCh.Length];
                    if (contactGroups.Length > 0)
                    {
                        relayAreaLeft = SnapCeiling(boxRight + Math.Max(16, 4 * grid), grid);
                        for (int g = 0; g < contactGroups.Length; g++)
                        {
                            double cx = relayAreaLeft + g * contactStep;
                            if (cx > config.AreaRight - pad + Tolerance)
                                throw new ArgumentException("Relay auxiliary contacts exceed drawing frame width; split the page.");
                            contactGroups[g].ColumnX = cx;
                            foreach (int chIdx in contactGroups[g].ChannelIndices)
                                relayXs[chIdx] = cx;
                        }
                    }

                    int pageNum = config.StartPageNumber + p;
                    string pageTitle = pageCount == 1
                        ? titlePrefix
                        : titlePrefix + " (" + (p + 1).ToString(CultureInfo.InvariantCulture) + "/" +
                          pageCount.ToString(CultureInfo.InvariantCulture) + ")";

                    // Center single-sided PLC slices vertically (even when opposite-side power pins exist)
                    // so DO-only or DI-only modules balance near the sheet vertical midpoint instead of drifting.
                    double sliceYShift = 0.0;
                    if (upperCh.Length > 0 && lowerCh.Length == 0)
                    {
                        bool upperHasCommon = upperCh.Any(c => c.FieldKind != PlcFieldDeviceKind.CrossPageOnly &&
                            !String.IsNullOrWhiteSpace(c.CommonNet));
                        double contentTop = upperHasCommon ? upperBusY : upperFieldY;
                        double contentBottom = lowerPow.Length > 0
                            ? Math.Min(boxBottom, lowerPowerBusY - 2 * grid)
                            : boxBottom;
                        double freeTop = config.AreaTop - contentTop;
                        double freeBottom = contentBottom - config.AreaBottom;
                        double desiredShift = SnapFloor((freeBottom - freeTop) / 2.0, grid);
                        if (desiredShift > 0.0 &&
                            contentBottom - desiredShift >= config.AreaBottom + 2 * grid &&
                            boxBottom - desiredShift >= config.AreaBottom + 2 * grid)
                            sliceYShift = -desiredShift;
                    }
                    else if (lowerCh.Length > 0 && upperCh.Length == 0)
                    {
                        var upperPowNetGroups = upperPow.Where(item => item.Kind != 4)
                            .GroupBy(item => TrimOrEmpty(item.NetName), StringComparer.OrdinalIgnoreCase)
                            .ToArray();
                        int upperPowTiers = Math.Max(1, upperPowNetGroups.Length);
                        bool upperMultiPin = upperPowNetGroups.Any(g => g.Count() > 1);
                        double contentTop = upperPow.Length > 0
                            ? Math.Max(boxTop, upperPowerBusY + (upperPowTiers - 1) * 2 * grid + (upperMultiPin ? 3 * grid : 0) + 2 * grid)
                            : boxTop;
                        bool lowerHasCommon = lowerCh.Any(c => c.FieldKind != PlcFieldDeviceKind.CrossPageOnly &&
                            !String.IsNullOrWhiteSpace(c.CommonNet));
                        double lowerChBot = lowerHasCommon ? lowerBusY : lowerFieldY;
                        double contentBottom = lowerPow.Length > 0 ? Math.Min(lowerChBot, lowerPowerBusY) : lowerChBot;
                        double freeTop = config.AreaTop - contentTop;
                        double freeBottom = contentBottom - config.AreaBottom;
                        double desiredShift = SnapFloor((freeTop - freeBottom) / 2.0, grid);
                        if (desiredShift > 0.0 &&
                            contentTop + desiredShift <= config.AreaTop - grid &&
                            boxTop + desiredShift <= config.AreaTop - 2 * grid)
                            sliceYShift = desiredShift;
                    }

                    slices.Add(new PlcPageSlice
                    {
                        PageIndex = p,
                        PageNumber = pageNum,
                        PageCounter = pageNum.ToString(CultureInfo.InvariantCulture),
                        PageTitle = pageTitle,
                        IsMainPlcPage = p == 0,
                        UpperPowerPins = upperPow,
                        LowerPowerPins = lowerPow,
                        UpperPowerPinX = upperPowX,
                        LowerPowerPinX = lowerPowX,
                        UpperChannels = upperCh,
                        LowerChannels = lowerCh,
                        UpperChannelX = upperChX,
                        LowerChannelX = lowerChX,
                        BoxLeft = boxLeft,
                        BoxRight = boxRight,
                        BoxBottom = boxBottom + sliceYShift,
                        BoxTop = boxTop + sliceYShift,
                        UpperPowerBusY = upperPowerBusY + sliceYShift,
                        UpperTerminalY = upperTerminalY + sliceYShift,
                        UpperCableY = upperCableY + sliceYShift,
                        UpperFieldY = upperFieldY + sliceYShift,
                        UpperBusY = upperBusY + sliceYShift,
                        LowerPowerBusY = lowerPowerBusY + sliceYShift,
                        LowerTerminalY = lowerTerminalY + sliceYShift,
                        LowerCableY = lowerCableY + sliceYShift,
                        LowerFieldY = lowerFieldY + sliceYShift,
                        LowerBusY = lowerBusY + sliceYShift,
                        RelayContactAreaLeft = relayAreaLeft,
                        RelayContactX = relayXs
                    });
                }

                return slices;
            }

            private static void CheckSubPinClearance(PlcChannelSpec[] channels, double[] xs, double areaRight, double grid)
            {
                double subStep = 2 * grid;
                for (int i = 0; i < channels.Length; i++)
                {
                    int extra = 0;
                    if (!String.IsNullOrWhiteSpace(channels[i].SecondPin)) extra++;
                    if (!String.IsNullOrWhiteSpace(channels[i].ThirdPin)) extra++;
                    if (channels[i].FieldKind == PlcFieldDeviceKind.AnalogTransmitter &&
                        !String.IsNullOrWhiteSpace(channels[i].ShieldTerminal)) extra++;
                    if (extra == 0) continue;
                    double rightmost = xs[i] + extra * subStep;
                    double limit = i + 1 < xs.Length ? xs[i + 1] - subStep : areaRight;
                    if (rightmost > limit + Tolerance)
                        throw new ArgumentException("Multi-pin analog channel requires wider column pitch; reduce MaxChannelsPerSide or split across pages.");
                }
            }

            private static void DrawHorizontalBus(Page page, CircuitBlockResult result, double feedX, double railY,
                string netName, double[] dropXs, bool stemsDown)
            {
                if (dropXs == null || dropXs.Length == 0) return;
                var ordered = dropXs.Distinct().OrderBy(x => x).ToArray();
                var feed = AddInterruptionLeft(page, netName, new PointD(feedX, railY));
                result.Interruptions.Add(feed);
                result.Ports["bus:" + netName + "@" + railY.ToString("0", CultureInfo.InvariantCulture)] = feed.Location;

                if (ordered[0] - feedX >= 12.0)
                {
                    var cdp = AddWireNumber(page, netName, new PointD((feedX + ordered[0]) / 2.0, railY), null, true, 0);
                    if (cdp != null)
                    {
                        cdp.SwitchLocalPropertyPlacements(true);
                        foreach (var old in cdp.PropertyPlacements.ToArray())
                            old.Remove();
                        EplanApiToolkit.AppendProperty(cdp, MakeProperty(31011, 0),
                            new PointD(0.0, 2.2), 1.45, G.TextBase.JustificationType.BottomCenter);
                    }
                }

                for (int i = 0; i < ordered.Length; i++)
                {
                    var joint = new PointD(ordered[i], railY);
                    if (i == ordered.Length - 1)
                        AddCorner(page, joint, false, !stemsDown);
                    else
                        AddTee(page, joint, stemsDown ? TeeStem.Down : TeeStem.Up);
                }
            }

            private static void DrawRightSidePowerGroup(Page page, CircuitBlockResult result, PlcStationConfig config,
                string netName, double[] pinXs, bool upper, double pinY, double railY, double grid)
            {
                var ordered = pinXs.Distinct().OrderBy(x => x).ToArray();
                if (ordered.Length == 0) return;
                if (ordered.Length == 1)
                {
                    double x = ordered[0];
                    var ip = upper
                        ? AddInterruptionUp(page, netName, new PointD(x, railY))
                        : AddInterruptionDown(page, netName, new PointD(x, railY));
                    result.Interruptions.Add(ip);
                    result.Ports["bus:" + netName + "@" + railY.ToString("0", CultureInfo.InvariantCulture)] = ip.Location;
                    AddWireNumber(page, netName, new PointD(x, (pinY + railY) / 2.0), null, true, 0);
                    return;
                }

                if (upper)
                {
                    double jumperY = Math.Min(config.AreaTop - 3 * grid, railY);
                    double ipY = Math.Min(config.AreaTop - grid, jumperY + 3 * grid);
                    AddTee(page, new PointD(ordered[0], jumperY), TeeStem.Right);
                    for (int k = 1; k < ordered.Length - 1; k++)
                        AddTee(page, new PointD(ordered[k], jumperY), TeeStem.Down);
                    AddCorner(page, new PointD(ordered[ordered.Length - 1], jumperY), false, false);
                    var ip = AddInterruptionUp(page, netName, new PointD(ordered[0], ipY));
                    result.Interruptions.Add(ip);
                    result.Ports["bus:" + netName + "@" + ipY.ToString("0", CultureInfo.InvariantCulture)] = ip.Location;
                    AddWireNumber(page, netName, new PointD(ordered[0], (pinY + jumperY) / 2.0), null, true, 0);
                }
                else
                {
                    double jumperY = Math.Max(railY + 2 * grid, Math.Min(pinY - 3 * grid, railY + 4 * grid));
                    double ipY = Math.Max(config.AreaBottom + grid, railY);
                    AddCorner(page, new PointD(ordered[0], jumperY), true, true);
                    for (int k = 1; k < ordered.Length - 1; k++)
                        AddTee(page, new PointD(ordered[k], jumperY), TeeStem.Up);
                    AddTee(page, new PointD(ordered[ordered.Length - 1], jumperY), TeeStem.Left);
                    var ip = AddInterruptionDown(page, netName, new PointD(ordered[ordered.Length - 1], ipY));
                    result.Interruptions.Add(ip);
                    result.Ports["bus:" + netName + "@" + ipY.ToString("0", CultureInfo.InvariantCulture)] = ip.Location;
                    AddWireNumber(page, netName, new PointD(ordered[ordered.Length - 1], (pinY + jumperY) / 2.0), null, true, 0);
                }
            }

            private static void DrawPowerSide(Page page, CircuitBlockResult result, PlcStationConfig config,
                PlcPowerPinSpec[] pins, double[] xs, bool upper, double pinY, double baseBusY,
                double feedX, double grid, string sharedCommonNet, double sharedCommonY)
            {
                if (pins.Length == 0) return;
                var railEntries = new List<RailEntry>();
                for (int i = 0; i < pins.Length; i++)
                {
                    var spec = pins[i];
                    var f = PlacePlcConnectionPoint(page, config.PlcTag.Trim(), new PointD(xs[i], pinY),
                        upper, spec.Plug, spec.Pin, spec.Group, spec.Kind, null, null,
                        String.IsNullOrWhiteSpace(spec.Label) ? spec.NetName : spec.Label);
                    result.Functions.Add(f);
                    result.Ports["power:" + TrimOrEmpty(spec.Plug) + ":" + spec.Pin.Trim()] = WorldPin(f, 0);

                    if (spec.Kind == 4)
                    {
                        // Functional/protective earth connects directly vertically to PE/FE interruption.
                        double earthY = upper ? baseBusY : sharedCommonY;
                        var earth = upper
                            ? AddInterruptionUp(page, spec.NetName.Trim(), new PointD(xs[i], earthY))
                            : AddInterruptionDown(page, spec.NetName.Trim(), new PointD(xs[i], earthY));
                        result.Interruptions.Add(earth);
                        result.Ports["power.earth:" + spec.Pin.Trim()] = earth.Location;
                        AddWireNumber(page, spec.NetName.Trim(), new PointD(xs[i], (pinY + earthY) / 2), "GNYE");
                    }
                    else
                    {
                        railEntries.Add(new RailEntry { X = xs[i], NetName = spec.NetName.Trim() });
                    }
                }

                // Group non-FE power pins by NetName; order spans so no vertical drop crosses another net's horizontal rail.
                // Upper pins rise from BoxTop -> shortest maxX on lowest Y (ascending maxX).
                // Lower pins drop from BoxBottom -> longest maxX on lowest Y (descending maxX).
                var groups = upper
                    ? railEntries.GroupBy(e => e.NetName, StringComparer.OrdinalIgnoreCase)
                        .OrderBy(g => g.Max(e => e.X)).ToArray()
                    : railEntries.GroupBy(e => e.NetName, StringComparer.OrdinalIgnoreCase)
                        .OrderByDescending(g => g.Max(e => e.X)).ToArray();
                int separateTier = 0;
                foreach (var grp in groups)
                {
                    if (!upper && !String.IsNullOrWhiteSpace(sharedCommonNet) &&
                        String.Equals(grp.Key, sharedCommonNet, StringComparison.OrdinalIgnoreCase))
                    {
                        // Handled together on the unified lower field bus at sharedCommonY.
                        continue;
                    }
                    double railY = baseBusY + separateTier * 2 * grid;
                    if (config.PlacePowerPinsOnRight)
                        DrawRightSidePowerGroup(page, result, config, grp.Key, grp.Select(e => e.X).ToArray(), upper, pinY, railY, grid);
                    else
                        DrawHorizontalBus(page, result, feedX, railY, grp.Key, grp.Select(e => e.X).ToArray(), upper);
                    separateTier++;
                }
            }

            private static void PlacePlugGroupHeaders(Page page, PlcPageSlice slice, double fallbackPitchMm)
            {
                // Place plug group captions cleanly INSIDE the top/bottom edges of the PLCC box,
                // strictly avoiding every vertical channel/power wire X coordinate (e.g., 3-channel midpoint).
                double[] upperSidePins = (slice.UpperChannelX ?? new double[0])
                    .Concat(slice.UpperPowerPinX ?? new double[0]).OrderBy(v => v).ToArray();
                double[] lowerSidePins = (slice.LowerChannelX ?? new double[0])
                    .Concat(slice.LowerPowerPinX ?? new double[0]).OrderBy(v => v).ToArray();
                PlaceSidePlugHeaders(page, slice.UpperChannels, slice.UpperChannelX, upperSidePins,
                    true, slice.BoxTop - 1.4, slice.BoxLeft, slice.BoxRight, slice.BoxBottom, slice.BoxTop, fallbackPitchMm);
                PlaceSidePlugHeaders(page, slice.LowerChannels, slice.LowerChannelX, lowerSidePins,
                    false, slice.BoxBottom + 1.4, slice.BoxLeft, slice.BoxRight, slice.BoxBottom, slice.BoxTop, fallbackPitchMm);
            }

            private static bool PlugHeaderClearsPins(double centerX, double halfWidthMm, double[] sidePinXs)
            {
                if (sidePinXs == null || sidePinXs.Length == 0) return true;
                double required = Math.Max(4.0, halfWidthMm + 2.0);
                for (int i = 0; i < sidePinXs.Length; i++)
                {
                    if (Math.Abs(sidePinXs[i] - centerX) < required - Tolerance)
                        return false;
                }
                return true;
            }

            private static void PlaceSidePlugHeaders(Page page, PlcChannelSpec[] channels, double[] xs, double[] allSidePinXs,
                bool upper, double labelY, double boxLeft, double boxRight, double boxBottom, double boxTop, double fallbackPitchMm)
            {
                if (channels == null || channels.Length == 0 || xs == null || xs.Length != channels.Length) return;
                int i = 0;
                while (i < channels.Length)
                {
                    string plug = TrimOrEmpty(channels[i].Plug);
                    if (plug.Length == 0) { i++; continue; }
                    int start = i;
                    while (i + 1 < channels.Length &&
                           String.Equals(TrimOrEmpty(channels[i + 1].Plug), plug, StringComparison.OrdinalIgnoreCase))
                        i++;

                    double nominalCenterX = (xs[start] + xs[i]) / 2.0;
                    string firstAddr = TrimOrEmpty(channels[start].Address);
                    string lastAddr = TrimOrEmpty(channels[i].Address);
                    string caption = plug;
                    if (firstAddr.Length > 0 && lastAddr.Length > 0 && start < i)
                        caption = plug + " (" + firstAddr + "-" + lastAddr + ")";
                    else if (firstAddr.Length > 0)
                        caption = plug + " (" + firstAddr + ")";

                    double groupSpanW = (xs[i] - xs[start]) + Math.Max(16.0, fallbackPitchMm) - 4.0;
                    double h = 1.35;
                    double estW = EstimateCaptionWidthMm(caption, h);
                    if (estW > groupSpanW && estW > Tolerance)
                    {
                        h = Math.Max(0.95, Math.Min(1.35, h * (groupSpanW / estW)));
                        estW = EstimateCaptionWidthMm(caption, h);
                    }

                    double chosenX = nominalCenterX;
                    double chosenY = labelY;
                    if (!PlugHeaderClearsPins(chosenX, estW / 2.0, allSidePinXs))
                    {
                        // Pick the widest wire-free gap between adjacent channel pins within [start..i]
                        // (e.g. for odd channel counts like 3 channels where nominalCenterX == xs[1]).
                        bool foundGap = false;
                        double bestGapW = -1.0;
                        double bestDistToMid = Double.PositiveInfinity;
                        double bestGapCenter = nominalCenterX;

                        for (int k = start; k < i; k++)
                        {
                            double gL = xs[k];
                            double gR = xs[k + 1];
                            if (gR - gL < 8.0) continue;
                            bool interrupted = false;
                            for (int p = 0; p < allSidePinXs.Length; p++)
                            {
                                if (allSidePinXs[p] > gL + Tolerance && allSidePinXs[p] < gR - Tolerance)
                                {
                                    interrupted = true;
                                    break;
                                }
                            }
                            if (interrupted) continue;
                            double gapW = gR - gL;
                            double gapMid = (gL + gR) / 2.0;
                            double dist = Math.Abs(gapMid - nominalCenterX);
                            if (gapW > bestGapW + Tolerance || (Math.Abs(gapW - bestGapW) <= Tolerance && dist < bestDistToMid))
                            {
                                bestGapW = gapW;
                                bestDistToMid = dist;
                                bestGapCenter = gapMid;
                                foundGap = true;
                            }
                        }

                        if (!foundGap)
                        {
                            // Single-channel plug group: search wire-free gaps inside [boxLeft+2..boxRight-2] adjacent to xs[start].
                            var edges = new List<double>();
                            edges.Add(boxLeft + 2.0);
                            if (allSidePinXs != null)
                            {
                                for (int p = 0; p < allSidePinXs.Length; p++)
                                {
                                    if (allSidePinXs[p] > boxLeft + 2.0 + Tolerance && allSidePinXs[p] < boxRight - 2.0 - Tolerance)
                                        edges.Add(allSidePinXs[p]);
                                }
                            }
                            edges.Add(boxRight - 2.0);
                            edges.Sort();
                            for (int e = 0; e + 1 < edges.Count; e++)
                            {
                                double gL = edges[e];
                                double gR = edges[e + 1];
                                if (Math.Abs(gL - xs[start]) > Tolerance && Math.Abs(gR - xs[start]) > Tolerance)
                                    continue;
                                double gapW = gR - gL;
                                if (gapW < 10.0) continue;
                                double gapMid = (gL + gR) / 2.0;
                                if (gapW > bestGapW + Tolerance)
                                {
                                    bestGapW = gapW;
                                    bestGapCenter = gapMid;
                                    foundGap = true;
                                }
                            }
                        }

                        if (foundGap)
                        {
                            chosenX = bestGapCenter;
                            double gapBudget = Math.Max(6.0, bestGapW - 8.0);
                            double baseW = EstimateCaptionWidthMm(caption, 1.35);
                            if (baseW > gapBudget && baseW > Tolerance)
                                h = Math.Max(0.95, Math.Min(1.35, 1.35 * (gapBudget / baseW)));
                            else
                                h = 1.35;
                        }
                        else
                        {
                            // Final fallback: nudge horizontally clear of pin X and inset slightly inside PLCC.
                            double altRight = xs[start] + Math.Max(6.0, estW / 2.0 + 3.0);
                            double altLeft = xs[start] - Math.Max(6.0, estW / 2.0 + 3.0);
                            chosenX = altRight + estW / 2.0 <= boxRight - 2.0 ? altRight : Math.Max(boxLeft + 2.0 + estW / 2.0, altLeft);
                            chosenY = upper ? Math.Max(boxBottom + 6.0, boxTop - 5.5) : Math.Min(boxTop - 6.0, boxBottom + 5.5);
                        }
                    }

                    var lbl = AddZoneLabel(page, caption, new PointD(chosenX, chosenY), h);
                    lbl.Justification = upper
                        ? G.TextBase.JustificationType.TopCenter
                        : G.TextBase.JustificationType.BottomCenter;
                    i++;
                }
            }

            private static int CountWrappedLines(string text)
            {
                if (String.IsNullOrEmpty(text)) return 1;
                string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
                int count = 1;
                for (int i = 0; i < normalized.Length; i++)
                    if (normalized[i] == '\n') count++;
                return count;
            }

            private static void ArrangeFieldLeftLabels(Function device, string wrappedDescription,
                double left, double top, double spacing, double height)
            {
                int extraLines = Math.Max(0, CountWrappedLines(wrappedDescription) - 1);
                double adjustedTop = top + (extraLines > 0 ? Math.Min(3.0, extraLines * 1.5) : 0.0);
                ArrangeLeftLabels(device, left, adjustedTop, spacing, height);
                if (extraLines > 0 && device != null && device.PropertyPlacements != null)
                {
                    double extraShiftDown = extraLines * Math.Max(3.4, height * 2.3);
                    foreach (var pp in device.PropertyPlacements)
                    {
                        if (pp == null || !pp.IsVisible) continue;
                        int pid = pp.DisplayedProperty.AsInt;
                        if (pid == 20100 || pid == 20101 || pid == 20106)
                            pp.Location = new PointD(pp.Location.X, pp.Location.Y - extraShiftDown);
                    }
                }
            }

            private static double ComputeChannelColumnPitch(double[] xs, int index, double fallbackPitchMm)
            {
                if (xs == null || xs.Length <= 1) return Math.Max(16.0, fallbackPitchMm);
                double nearest = Double.PositiveInfinity;
                if (index > 0) nearest = Math.Min(nearest, Math.Abs(xs[index] - xs[index - 1]));
                if (index + 1 < xs.Length) nearest = Math.Min(nearest, Math.Abs(xs[index + 1] - xs[index]));
                return Double.IsInfinity(nearest) ? Math.Max(16.0, fallbackPitchMm) : Math.Max(12.0, nearest);
            }

            private static string WrapChannelDescription(string description, double pitchMm, double textHeight)
            {
                if (String.IsNullOrWhiteSpace(description)) return description;
                string trimmed = description.Trim();
                double maxWidthMm = Math.Max(8.0, pitchMm - 10.0);
                if (EstimateCaptionWidthMm(trimmed, textHeight) <= maxWidthMm + Tolerance)
                    return trimmed;
                var lines = new List<string>();
                string remaining = trimmed;
                const int maxLines = 3;
                while (remaining.Length > 0 && lines.Count < maxLines)
                {
                    if (EstimateCaptionWidthMm(remaining, textHeight) <= maxWidthMm + Tolerance)
                    {
                        lines.Add(remaining);
                        remaining = "";
                        break;
                    }
                    double acc = 0.0;
                    int fitEnd = 0;
                    int lastBreak = -1;
                    for (int i = 0; i < remaining.Length; i++)
                    {
                        char ch = remaining[i];
                        double cw = ch > 0x7F ? textHeight * 1.52 : textHeight * 0.78;
                        if (acc + cw > maxWidthMm + Tolerance) break;
                        acc += cw;
                        fitEnd = i + 1;
                        if (ch == ' ' || ch == '/' || ch == '-' || ch == '_' || ch > 0x7F)
                            lastBreak = i + 1;
                    }
                    if (fitEnd <= 0) fitEnd = 1;
                    if (lines.Count == maxLines - 1)
                    {
                        lines.Add(remaining.Substring(0, fitEnd).TrimEnd());
                        remaining = "";
                        break;
                    }
                    int splitAt = (lastBreak > 0 && lastBreak >= fitEnd / 2) ? lastBreak : fitEnd;
                    string chunk = remaining.Substring(0, splitAt).Trim();
                    if (chunk.Length == 0) { chunk = remaining.Substring(0, fitEnd).Trim(); splitAt = fitEnd; }
                    lines.Add(chunk);
                    remaining = remaining.Substring(splitAt).TrimStart();
                }
                return String.Join("\n", lines.ToArray());
            }

            private static double EstimateCaptionWidthMm(string text, double textHeight)
            {
                if (String.IsNullOrWhiteSpace(text)) return 0.0;
                double maxW = 0.0;
                string[] lines = text.Split(new[] { '\n' });
                for (int l = 0; l < lines.Length; l++)
                {
                    double width = 0.0;
                    string line = lines[l];
                    for (int i = 0; i < line.Length; i++)
                    {
                        char c = line[i];
                        width += c > 0x7F ? textHeight * 1.52 : textHeight * 0.78;
                    }
                    if (width > maxW) maxW = width;
                }
                return maxW;
            }

            private sealed class CyanBoxRun
            {
                public bool IsFieldLocationBox;
                public string Caption;
                public int Start;
                public int End;
                public double Left;
                public double Right;
                public double Bottom;
                public double Top;
                public List<double> ActiveXs = new List<double>();
            }

            private static void PlaceSideFieldAndZoneBoxes(Page page, PlcStationConfig config,
                PlcChannelSpec[] channels, double[] xs, double[] powerPinXs, double[] relayContactXs,
                double fieldBoxBottom, double fieldBoxTop, double sideZoneBottom, double sideZoneTop,
                string sideCaption, bool isLower)
            {
                if (channels == null || channels.Length == 0 || xs == null || xs.Length != channels.Length) return;

                // 1. Partition channels on this side into maximal contiguous runs (captioned FieldBox vs uncaptioned SideZone).
                var runs = new List<CyanBoxRun>();
                string trimmedSideCaption = TrimOrEmpty(sideCaption);
                int idx = 0;
                while (idx < channels.Length)
                {
                    string fieldCap = TrimOrEmpty(channels[idx].FieldBoxCaption);
                    if (fieldCap.Length > 0)
                    {
                        int start = idx;
                        while (idx + 1 < channels.Length &&
                               String.Equals(TrimOrEmpty(channels[idx + 1].FieldBoxCaption), fieldCap, StringComparison.OrdinalIgnoreCase))
                            idx++;
                        var run = new CyanBoxRun
                        {
                            IsFieldLocationBox = true,
                            Caption = fieldCap,
                            Start = start,
                            End = idx,
                            Bottom = fieldBoxBottom,
                            Top = fieldBoxTop
                        };
                        for (int k = start; k <= idx; k++) run.ActiveXs.Add(xs[k]);
                        runs.Add(run);
                        idx++;
                        continue;
                    }

                    if (trimmedSideCaption.Length > 0 && channels[idx].FieldKind != PlcFieldDeviceKind.CrossPageOnly)
                    {
                        int start = idx;
                        while (idx + 1 < channels.Length &&
                               TrimOrEmpty(channels[idx + 1].FieldBoxCaption).Length == 0 &&
                               channels[idx + 1].FieldKind != PlcFieldDeviceKind.CrossPageOnly)
                            idx++;
                        var run = new CyanBoxRun
                        {
                            IsFieldLocationBox = false,
                            Caption = trimmedSideCaption,
                            Start = start,
                            End = idx,
                            Bottom = sideZoneBottom,
                            Top = sideZoneTop
                        };
                        for (int k = start; k <= idx; k++) run.ActiveXs.Add(xs[k]);
                        runs.Add(run);
                        idx++;
                        continue;
                    }

                    idx++;
                }

                if (runs.Count == 0) return;

                // 2. Compute desired horizontal bounds for each run while excluding neighboring wires, power pins, and RelayContactX.
                for (int r = 0; r < runs.Count; r++)
                {
                    var run = runs[r];
                    if (!(run.Top > run.Bottom + 6.0)) continue;
                    double minActiveX = run.ActiveXs.Min();
                    double maxActiveX = run.ActiveXs.Max();

                    double prevObstacleX = Double.NegativeInfinity;
                    double nextObstacleX = Double.PositiveInfinity;
                    double nextRelayContactX = Double.PositiveInfinity;

                    for (int k = 0; k < xs.Length; k++)
                    {
                        if (k >= run.Start && k <= run.End) continue;
                        if (xs[k] < minActiveX - Tolerance && xs[k] > prevObstacleX) prevObstacleX = xs[k];
                        if (xs[k] > maxActiveX + Tolerance && xs[k] < nextObstacleX) nextObstacleX = xs[k];
                    }
                    if (powerPinXs != null)
                    {
                        for (int k = 0; k < powerPinXs.Length; k++)
                        {
                            if (powerPinXs[k] < minActiveX - Tolerance && powerPinXs[k] > prevObstacleX) prevObstacleX = powerPinXs[k];
                            if (powerPinXs[k] > maxActiveX + Tolerance && powerPinXs[k] < nextObstacleX) nextObstacleX = powerPinXs[k];
                        }
                    }
                    if (relayContactXs != null)
                    {
                        for (int k = 0; k < relayContactXs.Length; k++)
                        {
                            double rcx = relayContactXs[k];
                            if (rcx <= Tolerance) continue;
                            if (rcx > maxActiveX + Tolerance && rcx < nextRelayContactX) nextRelayContactX = rcx;
                        }
                    }

                    double minAllowedLeft = config.AreaLeft + 2.0;
                    if (!Double.IsNegativeInfinity(prevObstacleX))
                        minAllowedLeft = Math.Max(minAllowedLeft, Math.Min(minActiveX - 10.0, prevObstacleX + 5.0));

                    double maxAllowedRight = config.AreaRight - config.GridMm;
                    if (!Double.IsInfinity(nextObstacleX))
                        maxAllowedRight = Math.Min(maxAllowedRight, Math.Max(maxActiveX + 12.0, nextObstacleX - 5.0));
                    if (!Double.IsInfinity(nextRelayContactX))
                        maxAllowedRight = Math.Min(maxAllowedRight, Math.Max(maxActiveX + 10.0, nextRelayContactX - 10.0));

                    double estCaptionWidth = EstimateCaptionWidthMm(run.Caption, 1.6);
                    double leftPad = run.IsFieldLocationBox ? 28.0 : (isLower ? 30.0 : 28.0);
                    double rightPad = run.IsFieldLocationBox ? 14.0 : (isLower ? 30.0 : 14.0);

                    double left = Math.Max(minAllowedLeft, minActiveX - leftPad);
                    double baseRight = Math.Max(maxActiveX + rightPad, left + estCaptionWidth + 10.0);
                    double right = Math.Min(maxAllowedRight, baseRight);

                    if (!run.IsFieldLocationBox)
                    {
                        double leftClearSpan = (minActiveX - 2.5) - (left + 2.5);
                        if (estCaptionWidth > leftClearSpan + 0.1)
                        {
                            double desiredRightForCaption = maxActiveX + 2.5 + estCaptionWidth + 2.5;
                            right = Math.Min(maxAllowedRight, Math.Max(right, desiredRightForCaption));
                        }
                    }

                    run.Left = left;
                    run.Right = right;
                }

                // 3. Clamp every adjacent box pair cleanly around their midpoint (prevRightX + nextLeftX)/2 +/- 2.0 mm.
                for (int r = 1; r < runs.Count; r++)
                {
                    var prev = runs[r - 1];
                    var curr = runs[r];
                    if (prev.Right > curr.Left - 4.0 + Tolerance)
                    {
                        double midX = (xs[prev.End] + xs[curr.Start]) / 2.0;
                        double prevCap = midX - 2.0;
                        double currFloor = midX + 2.0;
                        if (prev.Right > prevCap) prev.Right = prevCap;
                        if (curr.Left < currFloor) curr.Left = currFloor;
                        // Extra safeguard if channels were tighter than expected: enforce strict 4.0 mm separation.
                        if (prev.Right > curr.Left - 4.0 + Tolerance)
                        {
                            double split = (prev.Right + curr.Left) / 2.0;
                            prev.Right = split - 2.0;
                            curr.Left = split + 2.0;
                        }
                    }
                }

                // 4. Render every clamped cyan box with wire-free caption placement.
                for (int r = 0; r < runs.Count; r++)
                {
                    var run = runs[r];
                    if (!(run.Top > run.Bottom + 6.0) || !(run.Right > run.Left + 8.0)) continue;

                    if (run.IsFieldLocationBox)
                    {
                        var bl = new PointD(run.Left, run.Bottom);
                        var tr = new PointD(run.Right, run.Top);
                        if (!String.IsNullOrWhiteSpace(config.Plant) && !String.IsNullOrWhiteSpace(config.FieldLocation))
                        {
                            bool boxHooked = false;
                            PlcAddFieldLocationBoxHook(page, config.Plant.Trim(), config.FieldLocation.Trim(), bl, tr, run.Caption, ref boxHooked);
                            if (!boxHooked)
                                AddLocationBox(page, config.Plant.Trim(), config.FieldLocation.Trim(), bl, tr, run.Caption);
                        }
                        else
                        {
                            EplanApiToolkit.DashedRectC(page, bl, tr, 4, 0.18, 2.5, 1.5);
                            AddZoneLabel(page, run.Caption, new PointD(run.Left + 2.0, run.Top - 2.0), 1.6);
                        }
                    }
                    else
                    {
                        run.ActiveXs.Sort();
                        double minActiveX = run.ActiveXs[0];
                        double maxActiveX = run.ActiveXs[run.ActiveXs.Count - 1];
                        double baseHeight = 1.6;
                        double estCaptionWidth = EstimateCaptionWidthMm(run.Caption, baseHeight);
                        double leftCaptionX = run.Left + 2.5;
                        double leftClearSpan = (minActiveX - 2.5) - leftCaptionX;
                        bool fitsLeft = estCaptionWidth <= leftClearSpan + 0.1;

                        double captionX = leftCaptionX;
                        double captionHeight = baseHeight;
                        if (!fitsLeft)
                        {
                            double bestX = leftCaptionX;
                            double bestSpan = Math.Max(0.0, leftClearSpan);

                            for (int i = 0; i + 1 < run.ActiveXs.Count; i++)
                            {
                                double spanStart = run.ActiveXs[i] + 2.5;
                                double spanWidth = (run.ActiveXs[i + 1] - 2.5) - spanStart;
                                if (spanWidth > bestSpan)
                                {
                                    bestSpan = spanWidth;
                                    bestX = spanStart;
                                }
                            }

                            double rightStart = maxActiveX + 2.5;
                            double rightSpan = (run.Right - 2.0) - rightStart;
                            if (rightSpan > bestSpan)
                            {
                                bestSpan = rightSpan;
                                bestX = rightStart;
                            }

                            captionX = bestX;
                            if (bestSpan > 4.0 && estCaptionWidth > bestSpan)
                            {
                                double scaled = Math.Floor(baseHeight * (bestSpan / estCaptionWidth) * 20.0) / 20.0;
                                captionHeight = Math.Max(1.1, Math.Min(baseHeight, scaled));
                            }
                        }

                        EplanApiToolkit.DashedRectC(page, new PointD(run.Left, run.Bottom), new PointD(run.Right, run.Top), 134, 0.16, 3.0, 1.8);
                        var lbl = AddZoneLabel(page, run.Caption, new PointD(captionX, run.Top - 2.0), captionHeight);
                        lbl.Justification = G.TextBase.JustificationType.TopLeft;
                    }
                }
            }

            private static void PlacePlcBox(Page page, CircuitBlockResult result, PlcStationConfig config, PlcPageSlice slice)
            {
                var plc = (PLC)PlaceDevice(page, config.PlcTag.Trim(), "SPECIAL", "PLCC", 0,
                    new PointD(slice.BoxLeft, slice.BoxTop), config.PlcDescription,
                    slice.IsMainPlcPage ? config.PlcPartNumber : null,
                    main: slice.IsMainPlcPage,
                    articleVariant: config.PlcArticleVariant);
                plc.SetLogicalArea(new PointD(slice.BoxLeft, slice.BoxBottom), new PointD(slice.BoxRight, slice.BoxTop));
                plc.VisibleName = VisibleLocationTag(config.PlcTag.Trim());
                plc.SwitchLocalPropertyPlacements(true);
                foreach (var old in plc.PropertyPlacements.ToArray())
                    old.IsVisible = false;

                double centerRelX = (slice.BoxRight - slice.BoxLeft) / 2.0;
                double boxHeight = slice.BoxTop - slice.BoxBottom;
                double titleRelY = -(boxHeight / 2.0 - 2.0);
                double subRelY = -(boxHeight / 2.0 + 2.5);
                EplanApiToolkit.AppendProperty(plc, MakeProperty(20010, 0),
                    new PointD(centerRelX, titleRelY), 2.0, G.TextBase.JustificationType.TopCenter);
                if (slice.IsMainPlcPage && !String.IsNullOrWhiteSpace(config.PlcPartNumber))
                {
                    AnyPropertyId partProp = Properties.Function.FUNC_ARTICLE_PARTNR;
                    partProp.Index = 1;
                    EplanApiToolkit.AppendProperty(plc, partProp,
                        new PointD(centerRelX, subRelY), 1.6, G.TextBase.JustificationType.TopCenter);
                }
                else if (!String.IsNullOrWhiteSpace(config.PlcDescription))
                    EplanApiToolkit.AppendProperty(plc, Properties.Function.FUNC_TEXT,
                        new PointD(centerRelX, subRelY), 1.6, G.TextBase.JustificationType.TopCenter);

                result.Functions.Add(plc);
            }

            private static void PlaceCableGroups(Page page, CircuitBlockResult result, PlcStationConfig config,
                PlcChannelSpec[] channels, double[] xs, double cableY, HashSet<string> placedCableTags,
                Dictionary<string, string> cableTagByGroup, Dictionary<string, int> coreIndexByCableGroup,
                ref int autoCableSeq)
            {
                var groups = new List<Tuple<string, List<double>>>();
                var map = new Dictionary<string, List<double>>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < channels.Length; i++)
                {
                    string grp = TrimOrEmpty(channels[i].CableGroup);
                    if (grp.Length == 0) continue;
                    List<double> list;
                    if (!map.TryGetValue(grp, out list))
                    {
                        list = new List<double>();
                        map[grp] = list;
                        groups.Add(Tuple.Create(grp, list));
                    }
                    list.Add(xs[i]);
                }

                foreach (var entry in groups)
                {
                    var laneXs = entry.Item2.OrderBy(v => v).ToArray();
                    string rawGroup = entry.Item1;
                    string cableTag;
                    if (!cableTagByGroup.TryGetValue(rawGroup, out cableTag))
                    {
                        if (rawGroup.IndexOf('-') >= 0 || rawGroup.IndexOf('+') >= 0 || rawGroup.IndexOf('=') >= 0)
                            cableTag = rawGroup;
                        else
                        {
                            autoCableSeq++;
                            string prefix = !String.IsNullOrWhiteSpace(config.CableTagPrefix)
                                ? config.CableTagPrefix.Trim()
                                : (config.PlcTag.Trim().Substring(0, Math.Max(0, config.PlcTag.Trim().LastIndexOf('-') + 1)) +
                                   config.StartPageNumber.ToString(CultureInfo.InvariantCulture) + "W");
                            cableTag = prefix + autoCableSeq.ToString(CultureInfo.InvariantCulture);
                        }
                        cableTagByGroup[rawGroup] = cableTag;
                    }
                    bool isMain = placedCableTags.Add(cableTag);
                    string cableType = !String.IsNullOrWhiteSpace(config.CableType)
                        ? config.CableType.Trim()
                        : laneXs.Length.ToString(CultureInfo.InvariantCulture) + " x 0.75 mm²";
                    string cableDesc = isMain
                        ? (String.IsNullOrWhiteSpace(config.CableLength) ? cableType : cableType + " / " + config.CableLength)
                        : null;
                    var cable = AddCableDefinition(page, cableTag,
                        new PointD(laneXs[0] - 4, cableY), new PointD(laneXs[laneXs.Length - 1] + 4, cableY),
                        isMain, isMain ? cableType : null, isMain ? config.CableLength : null,
                        isMain ? laneXs.Length : 0, cableDesc,
                        isMain ? config.CablePartNumber : null);
                    if (isMain)
                    {
                        cable.VisibleName = VisibleLocationTag(cableTag);
                        cable.SwitchLocalPropertyPlacements(true);
                        foreach (var old in cable.PropertyPlacements.ToArray()) old.Remove();
                        EplanApiToolkit.AppendProperty(cable, MakeProperty(20010, 0),
                            new PointD(-3.0, 3.2), 1.6, G.TextBase.JustificationType.MiddleRight);
                        EplanApiToolkit.AppendProperty(cable, Properties.Function.FUNC_TEXT,
                            new PointD(-3.0, -0.4), 1.5, G.TextBase.JustificationType.TopRight);
                    }
                    result.Cables.Add(cable);
                    int startCore = 0;
                    coreIndexByCableGroup.TryGetValue(cableTag, out startCore);
                    if (config.CoreMap != null)
                    {
                        for (int k = 0; k < laneXs.Length; k++)
                        {
                            var at = new PointD(laneXs[k], cableY);
                            string coreId = (startCore + k + 1).ToString(CultureInfo.InvariantCulture);
                            bool hooked = false;
                            PlcRegisterCableCrossingHook(page, cable, at, coreId, config.CoreMap, ref hooked);
                            if (!hooked)
                            {
                                var cdp = (ConnectionDefinitionPoint)PlaceSymbol(page, "CDP", 0, at);
                                cdp.Name = cableTag;
                                cdp.IsMainFunction = false;
                                config.CoreMap.Add(cdp, coreId);
                            }
                        }
                    }
                    coreIndexByCableGroup[cableTag] = startCore + laneXs.Length;
                }
            }

            private static void PlaceSensorChannel(Page page, CircuitBlockResult result, PlcChannelSpec ch,
                double x, double fieldY, double busY, double pitchMm, List<RailEntry> commonRailEntries)
            {
                SensorOutput output = ch.FieldKind == PlcFieldDeviceKind.Sensor3WireNpn
                    ? SensorOutput.Npn
                    : SensorOutput.Pnp;
                string[] pins = ResolvePins(ch.FieldPins, new[] { "1", "4", "3" }, "3-wire sensor pins");
                string wrappedDesc = WrapChannelDescription(ch.Description, pitchMm, 1.5);
                var sensor = AddSensor3Wire(page, ch.FieldDeviceTag.Trim(), new PointD(x, fieldY),
                    output, false, false, wrappedDesc, ch.FieldPartNumber, pins, 6, ch.FieldPartVariant);
                // Align output signal pin (index 1, pin "4") directly on the PLC channel column X.
                AlignPin(sensor, 1, new PointD(x, fieldY));
                ArrangeFieldLeftLabels(sensor, wrappedDesc, -8, 4, 3.0, 1.5);
                result.Functions.Add(sensor);

                string posNet = !String.IsNullOrWhiteSpace(ch.SensorPositiveNet) ? ch.SensorPositiveNet.Trim() : TrimOrEmpty(ch.CommonNet);
                string zeroNet = TrimOrEmpty(ch.SensorZeroNet);
                PointD pinPos = WorldPin(sensor, 0);
                PointD pinZero = WorldPin(sensor, 2);
                if (posNet.Length > 0)
                {
                    if (Math.Abs(pinPos.X - x) < Tolerance && sensor.Pins[0].Direction == PinBase.Directions.Up)
                        commonRailEntries.Add(new RailEntry { X = pinPos.X, NetName = posNet });
                    else
                    {
                        var ip = AddInterruptionUp(page, posNet, new PointD(pinPos.X, Math.Min(busY, pinPos.Y + 12)));
                        result.Interruptions.Add(ip);
                    }
                }
                if (zeroNet.Length > 0)
                {
                    var ip = AddInterruptionDown(page, zeroNet, new PointD(pinZero.X, pinZero.Y - 8));
                    result.Interruptions.Add(ip);
                }
                result.Ports["field:" + ch.FieldDeviceTag.Trim()] = WorldPin(sensor, 1);
            }

            private static void PlaceInlineAnalogChannel(Page page, CircuitBlockResult result, PlcStationConfig config,
                PlcChannelSpec ch, double x, bool upper, double pinY, double termY, double fieldY, double pitchMm,
                List<Terminal> stripTerminals)
            {
                double subStep = 2 * config.GridMm;
                short defKind = (short)(ch.Role == PlcChannelRole.AnalogOutput ? 5 : 4);
                string analogDt = String.IsNullOrWhiteSpace(ch.DataType) ? "INT" : ch.DataType.Trim();
                var primary = PlacePlcConnectionPoint(page, config.PlcTag.Trim(), new PointD(x, pinY),
                    upper, ch.Plug, ch.Pin, 1, defKind, ch.Address, analogDt, ch.Description, pitchMm);
                result.Functions.Add(primary);
                result.Ports["channel:" + (TrimOrEmpty(ch.Address).Length > 0 ? ch.Address.Trim() : ch.Pin.Trim())] = WorldPin(primary, 0);

                var laneXs = new List<double> { x };
                if (!String.IsNullOrWhiteSpace(ch.SecondPin))
                {
                    double x2 = x + subStep;
                    var p2 = PlacePlcConnectionPoint(page, config.PlcTag.Trim(), new PointD(x2, pinY),
                        upper, ch.Plug, ch.SecondPin, 1, defKind, null, analogDt, ch.Description, subStep);
                    result.Functions.Add(p2);
                    laneXs.Add(x2);
                }
                if (!String.IsNullOrWhiteSpace(ch.ThirdPin))
                {
                    double x3 = x + 2 * subStep;
                    var p3 = PlacePlcConnectionPoint(page, config.PlcTag.Trim(), new PointD(x3, pinY),
                        upper, ch.Plug, ch.ThirdPin, 1, defKind, null, analogDt, ch.Description, subStep);
                    result.Functions.Add(p3);
                    laneXs.Add(x3);
                }

                if (!String.IsNullOrWhiteSpace(ch.WireNumber))
                    AddWireNumber(page, ch.WireNumber.Trim(), new PointD(x, upper ? pinY + 12 : pinY - 12));

                if (!String.IsNullOrWhiteSpace(ch.TerminalNumber))
                {
                    var t = AddTerminal(page, config.StripTag.Trim(), ch.TerminalNumber.Trim(),
                        new PointD(x, termY), TerminalKind.FeedThrough, description: ch.Description);
                    PointD up, down;
                    AlignVerticalTwoPin(t, x, termY, null, null, out up, out down);
                    FormatCompactTerminal(t);
                    AttachOptionalArticle(t, config.TerminalPartNumber, "1");
                    stripTerminals.Add(t);
                    result.Terminals.Add(t);
                }
                if (ch.ExtraTerminalNumbers != null)
                {
                    for (int k = 0; k < ch.ExtraTerminalNumbers.Length && k + 1 < laneXs.Count; k++)
                    {
                        var t = AddTerminal(page, config.StripTag.Trim(), ch.ExtraTerminalNumbers[k].Trim(),
                            new PointD(laneXs[k + 1], termY), TerminalKind.FeedThrough, description: ch.Description);
                        PointD up, down;
                        AlignVerticalTwoPin(t, laneXs[k + 1], termY, null, null, out up, out down);
                        FormatCompactTerminal(t);
                        AttachOptionalArticle(t, config.TerminalPartNumber, "1");
                        stripTerminals.Add(t);
                        result.Terminals.Add(t);
                    }
                }
                if (!String.IsNullOrWhiteSpace(ch.ShieldTerminal))
                {
                    double shieldX = laneXs.Last() + subStep;
                    string earthNet = String.IsNullOrWhiteSpace(ch.ShieldEarthNet) ? "PE" : ch.ShieldEarthNet.Trim();
                    var sh = AddTerminal(page, config.StripTag.Trim(), ch.ShieldTerminal.Trim(),
                        new PointD(shieldX, termY), TerminalKind.ProtectiveEarth, description: "屏蔽接地");
                    PointD up, down;
                    AlignVerticalTwoPin(sh, shieldX, termY, null, null, out up, out down);
                    FormatCompactTerminal(sh);
                    stripTerminals.Add(sh);
                    result.Terminals.Add(sh);
                    var earthIp = upper
                        ? AddInterruptionDown(page, earthNet, new PointD(shieldX, pinY + 8))
                        : AddInterruptionUp(page, earthNet, new PointD(shieldX, pinY - 8));
                    result.Interruptions.Add(earthIp);
                    result.Ports["shield:" + ch.ShieldTerminal.Trim()] = earthIp.Location;
                }

                double boxBottom = upper ? fieldY : fieldY - 12;
                double boxTop = upper ? fieldY + 12 : fieldY;
                var box = AddDeviceBox(page, ch.FieldDeviceTag.Trim(),
                    new PointD(laneXs.First() - 4, boxBottom), new PointD(laneXs.Last() + 4, boxTop),
                    ch.Description, ch.FieldPartNumber, ch.FieldPartVariant);
                result.Functions.Add(box);
                string[] defaultPins = laneXs.Count == 3 ? new[] { "A", "B", "b" } : (laneXs.Count == 2 ? new[] { "+", "-" } : new[] { "+" });
                string[] pins = ch.FieldPins != null && ch.FieldPins.Length == laneXs.Count ? ch.FieldPins : defaultPins;
                for (int k = 0; k < laneXs.Count; k++)
                {
                    var dcp = PlaceDeviceBoundaryPin(page, ch.FieldDeviceTag.Trim(), pins[k],
                        new PointD(laneXs[k], upper ? boxBottom : boxTop), !upper);
                    result.Functions.Add(dcp);
                }
                result.Ports["field:" + ch.FieldDeviceTag.Trim()] = new PointD(x, fieldY);
            }

            internal static IList<CircuitBlockResult> BuildPages(Project project, PlcStationConfig config)
            {
                var slices = PlanPagination(config);
                var results = new List<CircuitBlockResult>(slices.Count);
                var placedCableTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var cableTagByGroup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var coreIndexByCableGroup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                int autoCableSeq = 0;
                bool stripHeaderPlaced = false;

                double feedX = SnapCeiling(config.AreaLeft + 2 * config.GridMm, config.GridMm);

                foreach (var slice in slices)
                {
                    var page = CreatePage(project, config.Plant, config.Location, slice.PageCounter, slice.PageTitle,
                        DocumentTypeManager.DocumentType.Circuit, config.Frame);
                    var result = new CircuitBlockResult();

                    PlacePlcBox(page, result, config, slice);
                    PlacePlugGroupHeaders(page, slice, config.MinColumnPitchMm);

                    // Identify unified lower common net if lower field channels share a single primary CommonNet.
                    string primaryLowerCommon = slice.LowerChannels
                        .Where(c => c.FieldKind != PlcFieldDeviceKind.CrossPageOnly && !String.IsNullOrWhiteSpace(c.CommonNet))
                        .Select(c => c.CommonNet.Trim())
                        .FirstOrDefault();

                    var sliceContactGroups = PlanRelayContacts(slice.LowerChannels);
                    double sliceFeedX = (Math.Max(slice.UpperChannels.Length, slice.LowerChannels.Length) <= 6 &&
                        sliceContactGroups.Length == 0 && config.PlacePowerPinsOnRight &&
                        slice.BoxLeft - feedX > 44.0)
                        ? Math.Max(feedX, SnapFloor(slice.BoxLeft - 24.0, config.GridMm))
                        : feedX;

                    // Place upper & lower power pins on this page.
                    DrawPowerSide(page, result, config, slice.UpperPowerPins, slice.UpperPowerPinX,
                        true, slice.BoxTop, slice.UpperPowerBusY, sliceFeedX, config.GridMm, null, slice.UpperBusY);
                    DrawPowerSide(page, result, config, slice.LowerPowerPins, slice.LowerPowerPinX,
                        false, slice.BoxBottom, slice.LowerPowerBusY, sliceFeedX, config.GridMm, primaryLowerCommon, slice.LowerBusY);

                    var upperTerminals = new List<Terminal>();
                    var lowerTerminals = new List<Terminal>();
                    var upperCommonRails = new List<RailEntry>();
                    var lowerCommonRails = new List<RailEntry>();
                    var relayCoils = new List<Function>();

                    // Collect lower power pins sharing primaryLowerCommon onto the unified lower bus.
                    if (!String.IsNullOrWhiteSpace(primaryLowerCommon))
                    {
                        for (int i = 0; i < slice.LowerPowerPins.Length; i++)
                        {
                            if (slice.LowerPowerPins[i].Kind != 4 &&
                                String.Equals(slice.LowerPowerPins[i].NetName.Trim(), primaryLowerCommon, StringComparison.OrdinalIgnoreCase))
                                lowerCommonRails.Add(new RailEntry { X = slice.LowerPowerPinX[i], NetName = primaryLowerCommon });
                        }
                    }

                    // Build UPPER channels (DI / AI).
                    for (int i = 0; i < slice.UpperChannels.Length; i++)
                    {
                        var ch = slice.UpperChannels[i];
                        double x = slice.UpperChannelX[i];
                        double colPitch = ComputeChannelColumnPitch(slice.UpperChannelX, i, config.MinColumnPitchMm);
                        if (ch.FieldKind == PlcFieldDeviceKind.AnalogTransmitter)
                        {
                            PlaceInlineAnalogChannel(page, result, config, ch, x, true, slice.BoxTop,
                                slice.UpperTerminalY, slice.UpperFieldY, colPitch, upperTerminals);
                            continue;
                        }

                        short defKind = (short)(ch.Role == PlcChannelRole.AnalogInput ? 4 : 2);
                        string dataType = !String.IsNullOrWhiteSpace(ch.DataType)
                            ? ch.DataType.Trim()
                            : (ch.Role == PlcChannelRole.AnalogInput ? "INT" : "BOOL");
                        var plccp = PlacePlcConnectionPoint(page, config.PlcTag.Trim(), new PointD(x, slice.BoxTop),
                            true, ch.Plug, ch.Pin, 1, defKind, ch.Address, dataType, ch.Description, colPitch);
                        result.Functions.Add(plccp);
                        result.Ports["channel:" + (TrimOrEmpty(ch.Address).Length > 0 ? ch.Address.Trim() : ch.Pin.Trim())] = WorldPin(plccp, 0);

                        if (!String.IsNullOrWhiteSpace(ch.WireNumber))
                            AddWireNumber(page, ch.WireNumber.Trim(), new PointD(x, slice.BoxTop + 12));

                        if (!String.IsNullOrWhiteSpace(ch.TerminalNumber))
                        {
                            var terminal = AddTerminal(page, config.StripTag.Trim(), ch.TerminalNumber.Trim(),
                                new PointD(x, slice.UpperTerminalY), TerminalKind.FeedThrough, description: ch.Description);
                            PointD up, down;
                            AlignVerticalTwoPin(terminal, x, slice.UpperTerminalY, null, null, out up, out down);
                            FormatCompactTerminal(terminal);
                            AttachOptionalArticle(terminal, config.TerminalPartNumber, "1");
                            upperTerminals.Add(terminal);
                            result.Terminals.Add(terminal);
                            result.Ports["terminal:" + ch.TerminalNumber.Trim()] = up;
                        }

                        switch (ch.FieldKind)
                        {
                            case PlcFieldDeviceKind.CrossPageOnly:
                                {
                                    string net = TrimOrEmpty(ch.Address).Length > 0 ? ch.Address.Trim()
                                        : (TrimOrEmpty(ch.WireNumber).Length > 0 ? ch.WireNumber.Trim() : ch.Pin.Trim());
                                    var ip = AddInterruptionUp(page, net, new PointD(x, slice.UpperFieldY));
                                    result.Interruptions.Add(ip);
                                    result.Ports["field:" + net] = ip.Location;
                                }
                                break;
                            case PlcFieldDeviceKind.PushButtonNO:
                            case PlcFieldDeviceKind.PushButtonNC:
                                {
                                    bool nc = ch.FieldKind == PlcFieldDeviceKind.PushButtonNC;
                                    string[] pins = ResolvePins(ch.FieldPins, nc ? new[] { "21", "22" } : new[] { "13", "14" }, "push button pins");
                                    string wrappedBtnDesc = WrapChannelDescription(ch.Description, colPitch, 1.5);
                                    var btn = AddPushButton(page, ch.FieldDeviceTag.Trim(), new PointD(x, slice.UpperFieldY),
                                        nc, wrappedBtnDesc, ch.FieldPartNumber, pins, 0, ch.FieldPartVariant);
                                    PointD up, down;
                                    AlignVerticalTwoPin(btn, x, slice.UpperFieldY, pins[0], pins[1], out up, out down);
                                    ArrangeFieldLeftLabels(btn, wrappedBtnDesc, -8, 3, 3.2, 1.5);
                                    result.Functions.Add(btn);
                                    result.Ports["field:" + ch.FieldDeviceTag.Trim()] = up;
                                    if (!String.IsNullOrWhiteSpace(ch.CommonNet))
                                        upperCommonRails.Add(new RailEntry { X = x, NetName = ch.CommonNet.Trim() });
                                }
                                break;
                            case PlcFieldDeviceKind.Sensor3WirePnp:
                            case PlcFieldDeviceKind.Sensor3WireNpn:
                                PlaceSensorChannel(page, result, ch, x, slice.UpperFieldY, slice.UpperBusY, colPitch, upperCommonRails);
                                break;
                        }
                    }

                    // Build LOWER channels (DO / AO).
                    for (int i = 0; i < slice.LowerChannels.Length; i++)
                    {
                        var ch = slice.LowerChannels[i];
                        double x = slice.LowerChannelX[i];
                        double colPitch = ComputeChannelColumnPitch(slice.LowerChannelX, i, config.MinColumnPitchMm);
                        if (ch.FieldKind == PlcFieldDeviceKind.AnalogTransmitter)
                        {
                            PlaceInlineAnalogChannel(page, result, config, ch, x, false, slice.BoxBottom,
                                slice.LowerTerminalY, slice.LowerFieldY, colPitch, lowerTerminals);
                            continue;
                        }

                        short defKind = (short)(ch.Role == PlcChannelRole.AnalogOutput ? 5 : 3);
                        string dataType = !String.IsNullOrWhiteSpace(ch.DataType)
                            ? ch.DataType.Trim()
                            : (ch.Role == PlcChannelRole.AnalogOutput ? "INT" : "BOOL");
                        var plccp = PlacePlcConnectionPoint(page, config.PlcTag.Trim(), new PointD(x, slice.BoxBottom),
                            false, ch.Plug, ch.Pin, 1, defKind, ch.Address, dataType, ch.Description, colPitch);
                        result.Functions.Add(plccp);
                        result.Ports["channel:" + (TrimOrEmpty(ch.Address).Length > 0 ? ch.Address.Trim() : ch.Pin.Trim())] = WorldPin(plccp, 0);

                        if (!String.IsNullOrWhiteSpace(ch.WireNumber))
                            AddWireNumber(page, ch.WireNumber.Trim(), new PointD(x, slice.BoxBottom - 12));

                        if (!String.IsNullOrWhiteSpace(ch.TerminalNumber))
                        {
                            var terminal = AddTerminal(page, config.StripTag.Trim(), ch.TerminalNumber.Trim(),
                                new PointD(x, slice.LowerTerminalY), TerminalKind.FeedThrough, description: ch.Description);
                            PointD up, down;
                            AlignVerticalTwoPin(terminal, x, slice.LowerTerminalY, null, null, out up, out down);
                            FormatCompactTerminal(terminal);
                            AttachOptionalArticle(terminal, config.TerminalPartNumber, "1");
                            lowerTerminals.Add(terminal);
                            result.Terminals.Add(terminal);
                            result.Ports["terminal:" + ch.TerminalNumber.Trim()] = down;
                        }

                        string wrappedFieldDesc = WrapChannelDescription(ch.Description, colPitch, 1.5);
                        switch (ch.FieldKind)
                        {
                            case PlcFieldDeviceKind.CrossPageOnly:
                                {
                                    string net = TrimOrEmpty(ch.Address).Length > 0 ? ch.Address.Trim()
                                        : (TrimOrEmpty(ch.WireNumber).Length > 0 ? ch.WireNumber.Trim() : ch.Pin.Trim());
                                    var ip = AddInterruptionDown(page, net, new PointD(x, slice.LowerFieldY));
                                    result.Interruptions.Add(ip);
                                    result.Ports["field:" + net] = ip.Location;
                                }
                                break;
                            case PlcFieldDeviceKind.RelayCoil:
                                {
                                    string[] pins = ResolvePins(ch.FieldPins, new[] { "A1", "A2" }, "relay coil pins");
                                    var coil = AddCoil(page, ch.FieldDeviceTag.Trim(), new PointD(x, slice.LowerFieldY),
                                        wrappedFieldDesc, ch.FieldPartNumber, 0, ch.FieldPartVariant);
                                    PointD up, down;
                                    AlignVerticalTwoPin(coil, x, slice.LowerFieldY, pins[0], pins[1], out up, out down);
                                    ArrangeFieldLeftLabels(coil, wrappedFieldDesc, -7, 3, 3.2, 1.5);
                                    relayCoils.Add(coil);
                                    result.Functions.Add(coil);
                                    result.Ports["field:" + ch.FieldDeviceTag.Trim()] = down;
                                    if (!String.IsNullOrWhiteSpace(ch.CommonNet))
                                        lowerCommonRails.Add(new RailEntry { X = x, NetName = ch.CommonNet.Trim() });
                                }
                                break;
                            case PlcFieldDeviceKind.SolenoidValve:
                                {
                                    string[] pins = ResolvePins(ch.FieldPins, new[] { "1", "2" }, "solenoid valve pins");
                                    var valve = AddSolenoidValve(page, ch.FieldDeviceTag.Trim(), new PointD(x, slice.LowerFieldY),
                                        wrappedFieldDesc, ch.FieldPartNumber, 0, ch.FieldPartVariant);
                                    PointD up, down;
                                    AlignVerticalTwoPin(valve, x, slice.LowerFieldY, pins[0], pins[1], out up, out down);
                                    ArrangeFieldLeftLabels(valve, wrappedFieldDesc, -7, 3, 3.2, 1.5);
                                    result.Functions.Add(valve);
                                    result.Ports["field:" + ch.FieldDeviceTag.Trim()] = down;
                                    if (!String.IsNullOrWhiteSpace(ch.CommonNet))
                                        lowerCommonRails.Add(new RailEntry { X = x, NetName = ch.CommonNet.Trim() });
                                }
                                break;
                            case PlcFieldDeviceKind.PilotLamp:
                                {
                                    string[] pins = ResolvePins(ch.FieldPins, new[] { "X1", "X2" }, "pilot lamp pins");
                                    var lamp = AddPilotLamp(page, ch.FieldDeviceTag.Trim(), new PointD(x, slice.LowerFieldY),
                                        wrappedFieldDesc, ch.FieldPartNumber, pins, 0, true, ch.FieldPartVariant);
                                    PointD up, down;
                                    AlignVerticalTwoPin(lamp, x, slice.LowerFieldY, pins[0], pins[1], out up, out down);
                                    ArrangeFieldLeftLabels(lamp, wrappedFieldDesc, -7, 3, 3.2, 1.5);
                                    result.Functions.Add(lamp);
                                    result.Ports["field:" + ch.FieldDeviceTag.Trim()] = down;
                                    if (!String.IsNullOrWhiteSpace(ch.CommonNet))
                                        lowerCommonRails.Add(new RailEntry { X = x, NetName = ch.CommonNet.Trim() });
                                }
                                break;
                        }
                    }

                    // Place right-hand auxiliary NO contacts for RelayCoil channels that specify contact nets.
                    var contactGroups = PlanRelayContacts(slice.LowerChannels);
                    foreach (var grp in contactGroups)
                    {
                        double cx = slice.RelayContactX[grp.ChannelIndices[0]];
                        double topFeedY = slice.LowerTerminalY;
                        double stepY = 16;
                        double firstContactY = topFeedY - 12;
                        if (grp.FeedNet.Length > 0)
                        {
                            var feedIp = AddInterruptionUp(page, grp.FeedNet, new PointD(cx, topFeedY));
                            result.Interruptions.Add(feedIp);
                        }
                        double lastPinY = firstContactY;
                        for (int k = 0; k < grp.ChannelIndices.Count; k++)
                        {
                            var ch = slice.LowerChannels[grp.ChannelIndices[k]];
                            string[] contactPins = ResolvePins(ch.RelayContactPins, new[] { "11", "14" }, "relay contact pins");
                            double cy = firstContactY - k * stepY;
                            string wrappedContactDesc = WrapChannelDescription(ch.Description, 24.0, 1.45);
                            var contact = AddContactNO(page, ch.FieldDeviceTag.Trim(), new PointD(cx, cy), wrappedContactDesc, contactPins);
                            PointD up, down;
                            AlignVerticalTwoPin(contact, cx, cy, contactPins[0], contactPins[1], out up, out down);
                            ArrangeFieldLeftLabels(contact, wrappedContactDesc, -5.5, 5.5, 2.8, 1.45);
                            result.Functions.Add(contact);
                            result.Ports["contact:" + ch.FieldDeviceTag.Trim()] = down;
                            lastPinY = down.Y;
                        }
                        if (grp.TargetNet.Length > 0)
                        {
                            double targetY = Math.Max(config.AreaBottom + config.GridMm, lastPinY - 12);
                            var targetIp = AddInterruptionDown(page, grp.TargetNet, new PointD(cx, targetY));
                            result.Interruptions.Add(targetIp);
                        }
                    }

                    // Stagger relay contact images so adjacent coils never collide.
                    if (relayCoils.Count > 0)
                        EplanApiToolkit.ArrangeContactImages(relayCoils, new PointD(8, -10), new PointD(8, -16));

                    // Draw upper & lower common buses (TLRU / TLRO / CO), guaranteeing strictly distinct Y rails (zero short-circuit!).
                    var upperGroups = upperCommonRails.GroupBy(e => e.NetName, StringComparer.OrdinalIgnoreCase)
                        .OrderBy(g => g.Max(e => e.X)).ToArray();
                    double lowestUpperBusY = slice.UpperBusY;
                    if (upperGroups.Length > 0)
                    {
                        double maxUpperBusY = SnapFloor(config.AreaTop - config.GridMm, config.GridMm);
                        double minUpperBusY = SnapCeiling(slice.UpperFieldY + 3 * config.GridMm, config.GridMm);
                        double upperStep = 2 * config.GridMm;
                        if (upperGroups.Length > 1 && slice.UpperBusY + (upperGroups.Length - 1) * upperStep > maxUpperBusY + Tolerance)
                        {
                            if (maxUpperBusY - (upperGroups.Length - 1) * upperStep >= minUpperBusY - Tolerance)
                                lowestUpperBusY = maxUpperBusY - (upperGroups.Length - 1) * upperStep;
                            else
                            {
                                upperStep = config.GridMm;
                                lowestUpperBusY = maxUpperBusY - (upperGroups.Length - 1) * upperStep;
                                if (lowestUpperBusY < minUpperBusY - Tolerance)
                                    throw new ArgumentException("Too many distinct upper common nets on page /" + slice.PageCounter +
                                        " to allocate non-colliding horizontal rails.");
                            }
                        }
                        for (int idx = 0; idx < upperGroups.Length; idx++)
                        {
                            double railY = lowestUpperBusY + idx * upperStep;
                            DrawHorizontalBus(page, result, sliceFeedX, railY, upperGroups[idx].Key,
                                upperGroups[idx].Select(e => e.X).ToArray(), true);
                        }
                    }

                    // Allocate distinct lower common rails UPWARD from AreaBottom + GridMm (longest span outermost/lowest),
                    // NEVER clamping multiple nets onto the same Y line!
                    var lowerGroups = lowerCommonRails.GroupBy(e => e.NetName, StringComparer.OrdinalIgnoreCase)
                        .OrderByDescending(g => g.Max(e => e.X)).ToArray();
                    double highestLowerBusY = slice.LowerBusY;
                    if (lowerGroups.Length > 0)
                    {
                        double minLowerBusY = SnapCeiling(config.AreaBottom + config.GridMm, config.GridMm);
                        double maxLowerBusY = SnapFloor(slice.LowerFieldY - 3 * config.GridMm, config.GridMm);
                        double lowerStep = 2 * config.GridMm;
                        double baseBottomY;
                        if (lowerGroups.Length == 1)
                        {
                            baseBottomY = Math.Max(minLowerBusY, slice.LowerBusY);
                        }
                        else
                        {
                            double downwardStart = slice.LowerBusY - (lowerGroups.Length - 1) * lowerStep;
                            if (downwardStart >= minLowerBusY - Tolerance)
                            {
                                baseBottomY = downwardStart;
                            }
                            else if (minLowerBusY + (lowerGroups.Length - 1) * lowerStep <= maxLowerBusY + Tolerance)
                            {
                                baseBottomY = minLowerBusY;
                            }
                            else
                            {
                                lowerStep = config.GridMm;
                                baseBottomY = minLowerBusY;
                                if (baseBottomY + (lowerGroups.Length - 1) * lowerStep > maxLowerBusY + Tolerance)
                                    throw new ArgumentException("Too many distinct lower common nets on page /" + slice.PageCounter +
                                        " to allocate non-colliding horizontal rails.");
                            }
                        }
                        for (int idx = 0; idx < lowerGroups.Length; idx++)
                        {
                            double railY = baseBottomY + idx * lowerStep;
                            DrawHorizontalBus(page, result, sliceFeedX, railY, lowerGroups[idx].Key,
                                lowerGroups[idx].Select(e => e.X).ToArray(), false);
                            if (railY > highestLowerBusY) highestLowerBusY = railY;
                        }
                    }

                    // Multi-core CABDL grouped by CableGroup (continuing core index cleanly across continuation pages).
                    PlaceCableGroups(page, result, config, slice.UpperChannels, slice.UpperChannelX,
                        slice.UpperCableY, placedCableTags, cableTagByGroup, coreIndexByCableGroup, ref autoCableSeq);
                    PlaceCableGroups(page, result, config, slice.LowerChannels, slice.LowerChannelX,
                        slice.LowerCableY, placedCableTags, cableTagByGroup, coreIndexByCableGroup, ref autoCableSeq);

                    // Partitioned non-overlapping cyan LocationBox / side zone frames (excluding RelayContactX).
                    double upperZoneBottom = Math.Max(slice.UpperCableY + 6.0, slice.UpperFieldY - 12.0);
                    double upperZoneTop = Math.Min(config.AreaTop - 2.0, lowestUpperBusY - 4.0);
                    double lowerZoneBottom = Math.Max(config.AreaBottom + 2.0,
                        Math.Max(highestLowerBusY + 2.0, slice.LowerFieldY - 22.0));
                    double lowerFieldTop = Math.Min(slice.BoxBottom - 10.0, slice.LowerCableY - 4.0);
                    double lowerSideTop = Math.Min(slice.BoxBottom - 10.0, slice.LowerFieldY + 14.0);
                    PlaceSideFieldAndZoneBoxes(page, config, slice.UpperChannels, slice.UpperChannelX,
                        slice.UpperPowerPinX, null, upperZoneBottom, upperZoneTop, upperZoneBottom, upperZoneTop,
                        config.UpperZoneCaption, false);
                    PlaceSideFieldAndZoneBoxes(page, config, slice.LowerChannels, slice.LowerChannelX,
                        slice.LowerPowerPinX, slice.RelayContactX, lowerZoneBottom, lowerFieldTop, lowerZoneBottom, lowerSideTop,
                        config.LowerZoneCaption, true);

                    // Terminal strip main definition once on the first strip row created; continuation pages print clear strip tag labels.
                    if (!String.IsNullOrWhiteSpace(config.StripTag))
                    {
                        var pageTerminals = upperTerminals.Concat(lowerTerminals).ToList();
                        if (!stripHeaderPlaced && pageTerminals.Count > 0)
                        {
                            TerminalStrip created = null;
                            bool stripHooked = false;
                            PlcFinalizeTerminalStripHook(page, config.StripTag.Trim(), pageTerminals,
                                config.TerminalPartNumber, null, null, config.StripDescription, ref created, ref stripHooked);
                            if (!stripHooked)
                            {
                                var headerRow = upperTerminals.Count > 0 ? upperTerminals : lowerTerminals;
                                PlaceStripHeader(page, config.StripTag.Trim(), headerRow, config.StripDescription);
                            }
                            stripHeaderPlaced = true;
                        }
                        else if (stripHeaderPlaced && pageTerminals.Count > 0)
                        {
                            if (upperTerminals.Count > 0)
                                PlaceContinuationStripLabel(page, config.StripTag.Trim(), upperTerminals);
                            if (lowerTerminals.Count > 0)
                                PlaceContinuationStripLabel(page, config.StripTag.Trim(), lowerTerminals);
                        }
                    }

                    results.Add(result);
                }

                return results;
            }
        }

        static partial void PlcRegisterCableCrossingHook(Page page, Cable cable, PointD at,
            string coreId, EplanApiToolkit.CableCoreMap coreMap, ref bool handled);

        static partial void PlcFinalizeTerminalStripHook(Page page, string stripTag, IEnumerable<Terminal> terminals,
            string feedPart, string neutralPart, string earthPart, string stripDescription,
            ref TerminalStrip createdStrip, ref bool handled);

        static partial void PlcAddFieldLocationBoxHook(Page page, string plant, string location,
            PointD bottomLeft, PointD topRight, string caption, ref bool handled);
    }
}
