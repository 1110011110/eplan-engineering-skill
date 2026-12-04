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
        /// <summary>Native objects and absolute page coordinates available to the calling builder.</summary>
        public sealed class CircuitBlockResult
        {
            public readonly List<Function> Functions = new List<Function>();
            public readonly List<Terminal> Terminals = new List<Terminal>();
            public readonly List<Cable> Cables = new List<Cable>();
            public readonly List<InterruptionPoint> Interruptions = new List<InterruptionPoint>();
            public readonly Dictionary<string, PointD> Ports = new Dictionary<string, PointD>(StringComparer.Ordinal);
        }

        private static void BlockNames(params string[] names)
        {
            if (names == null || names.Length == 0 || names.Any(String.IsNullOrWhiteSpace))
                throw new ArgumentException("Supply a nonempty identity for each required endpoint.");
        }

        private static void BlockDistinct(params string[] names)
        {
            BlockNames(names);
            if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
                throw new ArgumentException("Independent endpoints or devices must have different identities.");
        }

        // Includes local net names, full interruption names and standard protective core colours.
        private static bool BlockProtectiveMarker(string name)
        {
            if (String.IsNullOrWhiteSpace(name)) return false;
            return System.Text.RegularExpressions.Regex.IsMatch(name,
                @"(?:^|[^A-Z])(?:PEN|PE|GN[ /-]?YE|YE[ /-]?GN)(?:$|[^A-Z])|黄绿|绿黄|⏚",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        }

        private static PointD BlockPin(SymbolReference symbol, int index)
        {
            var function = symbol as Function;
            if (function == null && symbol is InterruptionPoint && index == 0) return symbol.Location;
            if (function == null || index < 0 || index >= function.Pins.Length)
                throw new ArgumentException("The selected native pin is unavailable.");
            var offset = function.Pins[index].Location;
            return new PointD(function.Location.X + offset.X, function.Location.Y + offset.Y);
        }

        private static void BlockCorner(Page page, PointD previous, PointD corner, PointD next)
        {
            const double tolerance = .001;
            bool firstVertical = Math.Abs(previous.X - corner.X) < tolerance;
            bool firstHorizontal = Math.Abs(previous.Y - corner.Y) < tolerance;
            bool secondVertical = Math.Abs(next.X - corner.X) < tolerance;
            bool secondHorizontal = Math.Abs(next.Y - corner.Y) < tolerance;
            if (firstVertical == firstHorizontal || secondVertical == secondHorizontal || firstVertical == secondVertical)
                throw new ArgumentException("A native corner needs two nonzero perpendicular legs.");
            AddCorner(page, corner, previous.X > corner.X + tolerance || next.X > corner.X + tolerance,
                previous.Y > corner.Y + tolerance || next.Y > corner.Y + tolerance);
        }

        public sealed class PowerCombBranch
        {
            public int Number;
            public string ReturnTerminal, PositiveTerminal, Destination;
            public bool Spare;
            // Number of destinations outside this block on each named interruption network.
            public int ReturnTargets = 1, PositiveTargets = 1;
        }

        public sealed class Power24VCombConfig
        {
            public PointD BottomLeft, TopRight;
            public double GridMm = 4;
            public int Group = 1;
            public string AcBreakerTag, SupplyTag, DcBreakerTag, StripTag;
            public string AcBreakerPart, SupplyPart, DcBreakerPart;
            public string[] AcNetworks, AcSupplyPins;
            // For each physical pole from left to right: input, output. Defaults to 1/2, 3/4, ...
            public string[] AcBreakerPins, DcBreakerPins;
            public string EarthNetwork, EarthPin, ReturnPin, PositivePin;
            public bool ClassII;
            public string PinEvidence, Note;
            public string ReturnColor = "BU", PositiveColor = "BU";
            public PowerCombBranch[] Branches;
        }

        private static void CheckPowerBreakerPins(string[] pins, int poles)
        {
            if (pins == null) return;
            if (pins.Length != 2 * poles)
                throw new ArgumentException("Specify one input and output designation for every physical breaker pole.");
            BlockDistinct(pins);
            if (pins.Any(pin => pin != pin.Trim() || BlockProtectiveMarker(pin)))
                throw new ArgumentException("Use distinct breaker pin designations without surrounding spaces or protective conductors.");
        }

        private static void CheckPowerComb(Power24VCombConfig config)
        {
            RequireArea(config.BottomLeft, config.TopRight);
            if (!(config.GridMm > 0) || Double.IsInfinity(config.GridMm) || config.Group < 1 || config.Group > 99)
                throw new ArgumentException("Supply a positive finite grid and a group in 1..99.");
            BlockDistinct(config.AcBreakerTag, config.SupplyTag, config.DcBreakerTag, config.StripTag);
            BlockNames(config.PinEvidence, config.Note, config.ReturnColor, config.PositiveColor);
            if (config.AcNetworks == null || config.AcSupplyPins == null ||
                (config.AcNetworks.Length != 2 && config.AcNetworks.Length != 3) ||
                config.AcSupplyPins.Length != config.AcNetworks.Length)
                throw new ArgumentException("Specify two or three AC conductors and their matching supply pins.");
            CheckPowerBreakerPins(config.AcBreakerPins, config.AcNetworks.Length);
            CheckPowerBreakerPins(config.DcBreakerPins, 1);
            if (String.IsNullOrWhiteSpace(config.EarthNetwork) != String.IsNullOrWhiteSpace(config.EarthPin))
                throw new ArgumentException("Specify both ends of the protective earth connection.");
            if (config.ClassII != String.IsNullOrWhiteSpace(config.EarthPin))
                throw new ArgumentException("Supply the protective earth pin and network, or identify a Class II supply.");
            if (config.AcNetworks.Concat(config.AcSupplyPins).Any(BlockProtectiveMarker))
                throw new ArgumentException("The protective conductor must bypass the breaker.");
            var supplyPins = config.AcSupplyPins.Concat(new[] { config.ReturnPin, config.PositivePin });
            var feedNames = config.AcNetworks.AsEnumerable();
            if (!String.IsNullOrWhiteSpace(config.EarthPin))
            {
                supplyPins = supplyPins.Concat(new[] { config.EarthPin });
                feedNames = feedNames.Concat(new[] { config.EarthNetwork });
            }
            BlockDistinct(supplyPins.ToArray());
            BlockDistinct(feedNames.ToArray());
            var branches = config.Branches;
            if (branches == null || branches.Any(b => b == null || b.Number < 1 || b.Number > 99) ||
                !branches.Any(b => b.Spare) || !branches.Any(b => !b.Spare) ||
                branches.Any(b => !b.Spare && (b.PositiveTargets < 1 || b.ReturnTargets < 1 || String.IsNullOrWhiteSpace(b.Destination))) ||
                branches.Select(b => b.Number).Distinct().Count() != branches.Length)
                throw new ArgumentException("Provide active and spare branches with distinct numbers; active branches need destinations.");
            var terminals = branches.SelectMany(b => new[] { b.ReturnTerminal, b.PositiveTerminal }).ToArray();
            BlockDistinct(terminals);
            if (terminals.Any(name => name.Contains(":"))) throw new ArgumentException("Use local terminal numbers.");
        }

        // A power supply is one native module with identified auxiliary pins on its actual boundary.
        private static void SupplyConnection(Page page, CircuitBlockResult result, string tag, string name,
            PointD boundary, bool facesUp)
        {
            var port = PlaceDevice(page, tag, "SPECIAL", "DCP", facesUp ? 0 : 2, boundary,
                pins: new[] { name }, main: false);
            var offset = port.Pins[0].Location;
            port.Location = new PointD(boundary.X - offset.X, boundary.Y - offset.Y);
            if (port.Pins[0].Direction != (facesUp ? PinBase.Directions.Up : PinBase.Directions.Down))
                throw new ArgumentException("The supply pin variant does not face the AC or DC lane.");
            port.SwitchLocalPropertyPlacements(true);
            foreach (var label in port.PropertyPlacements)
                label.IsVisible = label.DisplayedProperty.AsInt == 20022;
            result.Functions.Add(port);
            result.Ports.Add("supply:" + name, BlockPin(port, 0));
        }

        private static int[] PowerPolePins(Function device, PinBase.Directions direction, int count)
        {
            // X2_NB pins 0 and 1 are its through path; further pins belong to the bridge.
            int pinCount = device is Terminal ? Math.Min(2, device.Pins.Length) : device.Pins.Length;
            var indices = Enumerable.Range(0, pinCount).Where(i => device.Pins[i].Direction == direction)
                .OrderBy(i => BlockPin(device, i).X).ToArray();
            if (indices.Length != count) throw new ArgumentException("Unexpected native through-pin directions.");
            return indices;
        }

        private static void NamePowerBreakerPoles(Function breaker, int poles, string[] names,
            out int[] inputs, out int[] outputs)
        {
            inputs = PowerPolePins(breaker, PinBase.Directions.Up, poles);
            outputs = PowerPolePins(breaker, PinBase.Directions.Down, poles);
            if (breaker.Pins.Length != 2 * poles) throw new ArgumentException("Unexpected breaker pin count.");
            for (int i = 0; i < poles; i++)
            {
                var input = BlockPin(breaker, inputs[i]);
                var output = BlockPin(breaker, outputs[i]);
                if (Math.Abs(input.X - output.X) > .001 || input.Y <= output.Y ||
                    (i > 0 && input.X - BlockPin(breaker, inputs[i - 1]).X <= .001))
                    throw new ArgumentException("Each native breaker pole needs a separate, aligned input and output.");
                breaker.Properties.FUNC_CONNECTIONDESIGNATION[inputs[i] + 1] = names == null
                    ? (2 * i + 1).ToString(CultureInfo.InvariantCulture) : names[2 * i];
                breaker.Properties.FUNC_CONNECTIONDESIGNATION[outputs[i] + 1] = names == null
                    ? (2 * i + 2).ToString(CultureInfo.InvariantCulture) : names[2 * i + 1];
            }
        }

        // Keep each interruption on its actual pole's X. Its reference and phase name occupy
        // a separate vertical tier without introducing conductor crossings.
        private static PointD PhaseInfeedAnchor(PointD breakerPin, double firstY, double tierHeight, int phase)
        {
            double y = firstY - phase * tierHeight;
            if (y <= breakerPin.Y) throw new ArgumentException("A phase interruption needs free lead above its breaker pin.");
            return new PointD(breakerPin.X, y);
        }

        /// <summary>Draw a protected AC input and two mirror-image DC distribution combs in the measured area.</summary>
        public static CircuitBlockResult AddPower24VComb(Page page, Power24VCombConfig config)
        {
            if (page == null || config == null) throw new ArgumentNullException(page == null ? "page" : "config");
            CheckPowerComb(config);
            double grid = config.GridMm, left = config.BottomLeft.X, right = config.TopRight.X;
            double top = Math.Floor(config.TopRight.Y / grid) * grid;
            double bottom = Math.Ceiling(config.BottomLeft.Y / grid) * grid;
            if (top - bottom < 39 * grid) throw new ArgumentException("Increase the available height or split the page.");
            int count = config.Branches.Length, poles = config.AcNetworks.Length;
            var columns = AutoColumns(left, right - 10 * grid, count * 2, grid, 4 * grid, 7 * grid, 2 * grid);
            double minusX = columns[count - 1], plusX = columns[count];
            double sourceY = top - 3 * grid, breakerY = top - (poles == 3 ? 11 : 9) * grid;
            double supplyTop = top - 15 * grid, supplyBottom = top - 21 * grid, protectY = top - 25 * grid;
            double railY = top - 30 * grid, terminalY = top - 33 * grid, exitY = bottom + 2 * grid;
            var result = new CircuitBlockResult();
            var ac = AddBreaker(page, config.AcBreakerTag, new PointD(minusX, breakerY), poles,
                config.AcBreakerPart, "AC", pendingArticle: String.IsNullOrWhiteSpace(config.AcBreakerPart));
            result.Functions.Add(ac);
            int[] inputs, outputs;
            NamePowerBreakerPoles(ac, poles, config.AcBreakerPins, out inputs, out outputs);
            foreach (var pinLabel in ac.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray())
                pinLabel.Remove();
            ArrangeLeftLabels(ac, BlockPin(ac, inputs[0]).X - ac.Location.X - 10, 4);
            double lastX = BlockPin(ac, outputs[poles - 1]).X;
            double earthX = lastX + 3 * grid;
            bool hasEarth = !String.IsNullOrWhiteSpace(config.EarthPin);
            double bodyLeft = Math.Min(minusX, BlockPin(ac, outputs[0]).X) - 2 * grid;
            double bodyRight = Math.Max(plusX, hasEarth ? earthX : lastX) + 2 * grid;
            if (bodyRight >= right - 8 * grid || bodyLeft <= left)
                throw new ArgumentException("The measured native power supply layout needs more width; split the page.");
            var supply = AddDeviceBox(page, config.SupplyTag, new PointD(bodyLeft, supplyBottom),
                new PointD(bodyRight, supplyTop), "AC / 24 V DC", config.SupplyPart);
            result.Functions.Add(supply);
            if (String.IsNullOrWhiteSpace(config.SupplyPart)) MarkPending(supply, "AC / 24 V DC", new PointD(2, -3));
            ArrangeLeftLabels(supply, bodyLeft - supply.Location.X - 5, (supplyTop + supplyBottom) / 2 - supply.Location.Y + 3);

            for (int i = 0; i < poles; i++)
            {
                var input = BlockPin(ac, inputs[i]);
                var output = BlockPin(ac, outputs[i]);
                var infeed = PhaseInfeedAnchor(input, sourceY, 2 * grid, i);
                if (output.Y <= supplyTop)
                    throw new ArgumentException("The AC breaker pin pair does not fit its vertical lane.");
                result.Interruptions.Add(AddInterruptionUp(page, config.AcNetworks[i], infeed));
                AddWireNumber(page, config.AcNetworks[i], new PointD(input.X, (infeed.Y + input.Y) / 2));
                SupplyConnection(page, result, config.SupplyTag, config.AcSupplyPins[i], new PointD(output.X, supplyTop), true);
            }
            if (hasEarth)
            {
                SupplyConnection(page, result, config.SupplyTag, config.EarthPin, new PointD(earthX, supplyTop), true);
                result.Interruptions.Add(AddInterruptionUp(page, config.EarthNetwork, new PointD(earthX, sourceY)));
                AddWireNumber(page, config.EarthNetwork, new PointD(earthX, breakerY), "GNYE");
            }
            SupplyConnection(page, result, config.SupplyTag, config.ReturnPin, new PointD(minusX, supplyBottom), false);
            SupplyConnection(page, result, config.SupplyTag, config.PositivePin, new PointD(plusX, supplyBottom), false);
            var dc = AddBreaker(page, config.DcBreakerTag, new PointD(plusX, protectY), 1,
                config.DcBreakerPart, "+24 V", pendingArticle: String.IsNullOrWhiteSpace(config.DcBreakerPart));
            result.Functions.Add(dc);
            int[] dcInputs, dcOutputs;
            NamePowerBreakerPoles(dc, 1, config.DcBreakerPins, out dcInputs, out dcOutputs);
            foreach (var pinLabel in dc.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray())
                pinLabel.Remove();
            var dcInput = BlockPin(dc, dcInputs[0]);
            dc.Location = new PointD(dc.Location.X + plusX - dcInput.X, dc.Location.Y);
            dcInput = BlockPin(dc, dcInputs[0]);
            var dcOutput = BlockPin(dc, dcOutputs[0]);
            if (Math.Abs(dcOutput.X - plusX) > .001 || dcInput.Y >= supplyBottom || dcOutput.Y <= railY)
                throw new ArgumentException("The positive-side breaker does not fit between the supply and rail.");
            string group = config.Group.ToString("00", CultureInfo.InvariantCulture);
            // Label the two feed legs once. Individual destinations begin on the field side of the terminals.
            ArrangeLeftLabels(dc, minusX - dc.Location.X - 9, 7);
            AddWireNumber(page, "0V" + group, new PointD(minusX, (supplyBottom + railY) / 2), config.ReturnColor);
            AddWireNumber(page, "24V" + group, new PointD(plusX, (dcOutput.Y + railY) / 2), config.PositiveColor);

            for (int i = 0; i < count; i++)
            {
                var branch = config.Branches[i];
                string suffix = group + branch.Number.ToString("00", CultureInfo.InvariantCulture);
                DrawCombOutlet(page, result, config, branch, i, true, columns[count - 1 - i],
                    railY, terminalY, exitY, "0V" + suffix);
                DrawCombOutlet(page, result, config, branch, i, false, columns[count + i],
                    railY, terminalY, exitY, "24V" + suffix);
            }
            AddZoneLabel(page, config.Note, new PointD(columns[columns.Length - 1] + 3 * grid, railY));
            return result;
        }

        private static void DrawCombOutlet(Page page, CircuitBlockResult result, Power24VCombConfig config,
            PowerCombBranch branch, int index, bool negative, double x, double railY, double terminalY,
            double exitY, string number)
        {
            var joint = new PointD(x, railY);
            if (index == 0) AddTee(page, joint, negative ? TeeStem.Left : TeeStem.Right);
            else if (index == config.Branches.Length - 1) AddCorner(page, joint, negative, false);
            else AddTee(page, joint, TeeStem.Down);
            string caption = branch.Spare ? "备用" : branch.Destination;
            var terminal = AddTerminal(page, config.StripTag, negative ? branch.ReturnTerminal : branch.PositiveTerminal,
                new PointD(x, terminalY), description: caption);
            terminal.SwitchLocalPropertyPlacements(true);
            foreach (var property in terminal.PropertyPlacements.Where(p =>
                p.DisplayedProperty.AsInt == 20011 || p.DisplayedProperty.AsInt == 20031))
                property.IsVisible = false; // The vertical destination caption owns the only printed copy.
            int up = PowerPolePins(terminal, PinBase.Directions.Up, 1)[0];
            int down = PowerPolePins(terminal, PinBase.Directions.Down, 1)[0];
            terminal.Location = new PointD(terminal.Location.X + x - BlockPin(terminal, up).X, terminal.Location.Y);
            var input = BlockPin(terminal, up);
            var output = BlockPin(terminal, down);
            if (input.Y >= railY || output.Y <= exitY || Math.Abs(output.X - x) > .001)
                throw new ArgumentException("The through-terminal variant does not fit its vertical lane.");
            result.Terminals.Add(terminal);
            result.Ports.Add(number, output);
            if (!branch.Spare)
            {
                result.Interruptions.Add(AddInterruptionDown(page, number, new PointD(x, exitY),
                    (negative ? branch.ReturnTargets : branch.PositiveTargets) > 1));
                AddWireNumber(page, number, new PointD(x, (output.Y + exitY) / 2),
                    negative ? config.ReturnColor : config.PositiveColor);
            }
            var label = AddZoneLabel(page, caption, new PointD(x + 1.5, exitY));
            label.Rotation = Math.PI / 2;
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

        /// <summary>DevicePins, TerminalNumbers and cable CoreIds are ordered +24 V, OUT, 0 V.</summary>
        public sealed class Sensor3WireLoopConfig : FieldLoopConfig
        {
            public SensorOutput Output;
            public bool Magnetic, NormallyClosed;
            public int Variant = 6;
            public string PositiveNet, DiNet, ZeroNet;
            // +24 V, OUT, 0 V -> zero-based native symbol pin. The stock wrapper names them 1,4,3.
            public int[] NativePinIndices = new[] { 0, 1, 2 };
            public string PinEvidence;
        }

        public enum ButtonDiContact { PushButton, Selector, DoorSwitch, EmergencyStop, EmergencyStopAuxiliary }

        public sealed class ActuatedContactConfig
        {
            // Copy the exact name and variant from the approved selector/door symbol.
            public string Symbol, FunctionDefinitionName, Evidence;
            public int Variant;
            public ButtonDiContact Actuator;
            public bool NormallyClosed;
        }

        /// <summary>DevicePins, TerminalNumbers and optional cable CoreIds are ordered supply, DI.</summary>
        public sealed class ButtonDiLoopConfig : FieldLoopConfig
        {
            public ButtonDiContact Contact;
            public bool NormallyClosed;
            public string PositiveNet, DiNet;
            // Ordinary contact symbols can be auxiliary functions of a device already defined elsewhere.
            public bool MainContact = true;
            public ActuatedContactConfig ActuatedContact;
        }

        public enum FieldOutputSide { HighSide, LowSide }

        public sealed class ValveRelayConfig
        {
            public string Tag, PartNumber, CoilCommonNet, ValveFeedNet;
            public string[] CoilPins, ContactPins;
            public bool NormallyClosed;
        }

        /// <summary>DevicePins, TerminalNumbers and cable CoreIds follow valve coil polarity (+, -).
        /// Direct: CommonNet is 0 V for a high-side DO or protected +24 V for a low-side DO.
        /// With relay: OutputSide applies to its coil; its isolated contact switches ValveFeedNet,
        /// and CommonNet is the valve supply's 0 V. Each Net is the full matching interruption name.</summary>
        public sealed class ValveDoLoopConfig : FieldLoopConfig
        {
            public FieldOutputSide OutputSide;
            public string DoNet, CommonNet;
            public ValveRelayConfig Relay;
        }

        private static void FieldIds(string[] ids, int count, string purpose)
        {
            if (ids == null || ids.Length != count)
                throw new ArgumentException("Expected " + count + " approved " + purpose + ".");
            BlockDistinct(ids);
        }

        private static void CheckFieldLoop(Page page, FieldLoopConfig config, int pinCount)
        {
            if (page == null || config == null) throw new ArgumentNullException(page == null ? "page" : "config");
            if (Double.IsNaN(config.Origin.X) || Double.IsInfinity(config.Origin.X) ||
                Double.IsNaN(config.Origin.Y) || Double.IsInfinity(config.Origin.Y))
                throw new ArgumentException("A finite field device insertion point is required.");
            BlockNames(config.Description);
            BlockDistinct(config.DeviceTag, config.StripTag);
            FieldIds(config.DevicePins, pinCount, "device pin names");
            FieldIds(config.TerminalNumbers, pinCount, "cabinet terminal designations");
            if (config.TerminalNumbers.Any(number => number.Contains(":")))
                throw new ArgumentException("A terminal number cannot contain a colon.");
            var cable = config.Cable;
            if (cable == null) return;
            BlockDistinct(config.DeviceTag, config.StripTag, cable.Tag);
            BlockNames(cable.Type);
            FieldIds(cable.CoreIds, pinCount, "physical core identifiers");
            if (cable.CoreMap == null || cable.WireCount < pinCount || (cable.LengthMeters.HasValue &&
                (!(cable.LengthMeters.Value > 0) || Double.IsInfinity(cable.LengthMeters.Value))))
                throw new ArgumentException("Supply a cable core map, sufficient core count and a positive known length.");
        }

        private static PointD FieldStep(PointD start, PinBase.Directions direction, double length)
        {
            switch (direction)
            {
                case PinBase.Directions.Up: return new PointD(start.X, start.Y + length);
                case PinBase.Directions.Down: return new PointD(start.X, start.Y - length);
                case PinBase.Directions.Right: return new PointD(start.X + length, start.Y);
                case PinBase.Directions.Left: return new PointD(start.X - length, start.Y);
                default: throw new ArgumentException("The field symbol requires a cardinal native pin direction.");
            }
        }

        private static SymbolVariant FieldInlineVariant(Page page, string symbol, PinBase.Directions direction)
        {
            // Pin 1 faces the cabinet net and pin 2 faces the field device.
            var library = page.Project.SymbolLibraries.Single(item =>
                String.Equals(item.Name, "IEC_symbol", StringComparison.OrdinalIgnoreCase));
            var variants = library.Symbols.Single(item =>
                String.Equals(item.Name, symbol, StringComparison.OrdinalIgnoreCase)).Variants;
            foreach (var variant in variants.OrderBy(item => item.VariantNr))
            {
                var pins = variant.ConnectionPoints;
                if (pins.Length < 2 || pins[0].Direction != direction) continue;
                var forwards = FieldStep(new PointD(0, 0), direction, 1);
                var back = FieldStep(new PointD(0, 0), pins[1].Direction, 1);
                var a = pins[0].Location;
                var b = pins[1].Location;
                if (forwards.X + back.X == 0 && forwards.Y + back.Y == 0 &&
                    Math.Abs((a.X - b.X) * forwards.Y - (a.Y - b.Y) * forwards.X) < .001 &&
                    (a.X - b.X) * forwards.X + (a.Y - b.Y) * forwards.Y >= -.001)
                    return variant;
            }
            throw new ArgumentException("No inline native variant for " + symbol + " facing " + direction + ".");
        }

        private static PointD FieldPlacePin(Function function, int index, PointD target)
        {
            var pin = BlockPin(function, index);
            function.Location = new PointD(function.Location.X + target.X - pin.X, function.Location.Y + target.Y - pin.Y);
            return BlockPin(function, 0);
        }

        private static void FieldEnd(Page page, CircuitBlockResult result, string key, string net,
            PointD from, PinBase.Directions direction)
        {
            var target = FieldStep(from, direction, 12);
            InterruptionPoint point;
            switch (direction)
            {
                case PinBase.Directions.Up: point = AddInterruptionUp(page, net, target); break;
                case PinBase.Directions.Down: point = AddInterruptionDown(page, net, target); break;
                case PinBase.Directions.Right: point = AddInterruptionRight(page, net, target); break;
                case PinBase.Directions.Left: point = AddInterruptionLeft(page, net, target); break;
                default: throw new ArgumentException("Unsupported interruption direction.");
            }
            var pin = BlockPin(point, 0);
            point.Location = new PointD(point.Location.X + target.X - pin.X, point.Location.Y + target.Y - pin.Y);
            result.Interruptions.Add(point);
            result.Ports.Add(key, BlockPin(point, 0));
        }

        private static void FieldCableCore(Page page, CircuitBlockResult result, FieldCableConfig cable,
            int index, PointD at)
        {
            ConnectionDefinitionPoint core;
            var definition = EplanApiToolkit.CreateCableDefinitionWithCrossing(page.Project, page, cable.Tag,
                new PointD(at.X - 1.2, at.Y), new PointD(at.X + 1.2, at.Y), index == 0, out core);
            if (index == 0)
            {
                definition.Properties.FUNC_CABLETYPE = cable.Type;
                definition.Properties.FUNC_CABLEWIRECOUNT = cable.WireCount.ToString(CultureInfo.InvariantCulture);
                if (cable.LengthMeters.HasValue)
                    definition.Properties.FUNC_CABLELENGTH = cable.LengthMeters.Value.ToString(CultureInfo.InvariantCulture);
                else
                    definition.Properties.FUNC_TEXT = Localized("待核：电缆长度");
                if (!String.IsNullOrWhiteSpace(cable.PartNumber))
                    definition.AddArticleReference(cable.PartNumber, "1", 1);
            }
            if (core == null)
                core = (ConnectionDefinitionPoint)PlaceSymbol(page, "CDP", 0, at);
            core.Name = cable.Tag;
            core.IsMainFunction = false;
            cable.CoreMap.Add(core, cable.CoreIds[index]);
            result.Cables.Add(definition);
        }

        private static PointD FieldTerminal(Page page, CircuitBlockResult result, FieldLoopConfig config,
            int index, PointD from, PinBase.Directions direction)
        {
            var variant = FieldInlineVariant(page, "X2_NB", direction);
            // Stagger adjacent terminals and cable crossings, leaving the bridge pins clear.
            var near = FieldStep(from, direction, 20 + 8 * index);
            var term = AddTerminal(page, config.StripTag, config.TerminalNumbers[index], near,
                variant: variant.VariantNr);
            var cabinetSide = FieldPlacePin(term, 1, near);
            result.Terminals.Add(term);
            if (config.Cable != null)
                FieldCableCore(page, result, config.Cable, index, FieldStep(from, direction, 8 + 4 * index));
            return cabinetSide;
        }

        private static PointD FieldTerminal(Page page, CircuitBlockResult result, FieldLoopConfig config,
            Function device, int index)
        {
            return FieldTerminal(page, result, config, index, BlockPin(device, index), device.Pins[index].Direction);
        }

        private sealed class SensorFieldLead
        {
            public int Pin;
            public PointD Start, Corner, End;
            public bool Turn;
            public PinBase.Directions Direction;
        }

        private static bool FieldSegmentsTouch(PointD a, PointD b, PointD c, PointD d)
        {
            return Math.Max(Math.Min(a.X, b.X), Math.Min(c.X, d.X)) <=
                Math.Min(Math.Max(a.X, b.X), Math.Max(c.X, d.X)) + .001 &&
                Math.Max(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)) <=
                Math.Min(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)) + .001;
        }

        // Plan using master-data pin offsets before placing anything. Route horizontal exits outward
        // onto vertical lanes, so every physical core crosses its CABDL in the verified orientation.
        private static SensorFieldLead[] SensorLeads(Page page, Sensor3WireLoopConfig config)
        {
            BlockNames(config.PinEvidence);
            if (config.NativePinIndices == null || !config.NativePinIndices.OrderBy(i => i).SequenceEqual(new[] { 0, 1, 2 }))
                throw new ArgumentException("Map all three sensor roles to different zero-based native pins.");
            var native = Variant(page, "IEC_symbol", config.NormallyClosed ? "SOLR" : "SSLR", config.Variant);
            var pins = native.ConnectionPoints;
            if (pins.Length != 3) throw new ArgumentException("A verified three-pin sensor variant is required.");
            var leads = new SensorFieldLead[3];
            for (int role = 0; role < 3; role++)
            {
                int index = config.NativePinIndices[role];
                var pin = pins[index];
                var lead = new SensorFieldLead { Pin = index, Direction = pin.Direction,
                    Start = new PointD(config.Origin.X + pin.Location.X, config.Origin.Y + pin.Location.Y) };
                lead.Corner = lead.Start;
                if (pin.Direction == PinBase.Directions.Left || pin.Direction == PinBase.Directions.Right)
                {
                    int rank = pins.Count(p => p.Direction == pin.Direction && p.Location.Y > pin.Location.Y);
                    double outer = pin.Direction == PinBase.Directions.Right
                        ? pins.Max(p => p.Location.X) + 12 + 8 * rank
                        : pins.Min(p => p.Location.X) - 12 - 8 * rank;
                    lead.Corner = new PointD(config.Origin.X + outer, lead.Start.Y);
                    lead.Direction = PinBase.Directions.Up;
                    lead.Turn = true;
                }
                var terminal = FieldInlineVariant(page, "X2_NB", lead.Direction).ConnectionPoints;
                var end = FieldStep(lead.Corner, lead.Direction, 32 + 8 * role);
                lead.End = new PointD(end.X + terminal[0].Location.X - terminal[1].Location.X,
                    end.Y + terminal[0].Location.Y - terminal[1].Location.Y);
                for (int j = 0; j < role; j++)
                {
                    var other = leads[j];
                    if (FieldSegmentsTouch(lead.Start, lead.Corner, other.Start, other.Corner) ||
                        FieldSegmentsTouch(lead.Start, lead.Corner, other.Corner, other.End) ||
                        FieldSegmentsTouch(lead.Corner, lead.End, other.Start, other.Corner) ||
                        FieldSegmentsTouch(lead.Corner, lead.End, other.Corner, other.End))
                        throw new ArgumentException("Sensor leads would intersect. Supply a verified, separated native variant.");
                }
                leads[role] = lead;
            }
            return leads;
        }

        public static CircuitBlockResult AddSensor3WireLoop(Page page, Sensor3WireLoopConfig config)
        {
            CheckFieldLoop(page, config, 3);
            BlockDistinct(config.PositiveNet, config.DiNet, config.ZeroNet);
            var leads = SensorLeads(page, config);
            var pinNames = new string[3];
            for (int i = 0; i < leads.Length; i++) pinNames[leads[i].Pin] = config.DevicePins[i];
            var result = new CircuitBlockResult();
            var sensor = AddSensor3Wire(page, config.DeviceTag, config.Origin, config.Output, config.Magnetic,
                config.NormallyClosed, config.Description, config.PartNumber, pinNames, config.Variant);
            result.Functions.Add(sensor);
            var keys = new[] { "+24V", "OUT", "0V" };
            var nets = new[] { config.PositiveNet, config.DiNet, config.ZeroNet };
            for (int i = 0; i < nets.Length; i++)
            {
                var lead = leads[i];
                var actual = BlockPin(sensor, lead.Pin);
                if (Math.Abs(actual.X - lead.Start.X) > .001 || Math.Abs(actual.Y - lead.Start.Y) > .001)
                    throw new InvalidOperationException("Placed sensor pin differs from the selected master-data geometry.");
                if (lead.Turn) BlockCorner(page, actual, lead.Corner, lead.End);
                var terminal = FieldTerminal(page, result, config, i, lead.Corner, lead.Direction);
                FieldEnd(page, result, keys[i], nets[i], terminal, lead.Direction);
            }
            return result;
        }

        private static Function FieldButton(Page page, ButtonDiLoopConfig config)
        {
            if (!Enum.IsDefined(typeof(ButtonDiContact), config.Contact))
                throw new ArgumentOutOfRangeException("Contact");
            bool main = config.Contact != ButtonDiContact.EmergencyStopAuxiliary && config.MainContact;
            if (!main && !String.IsNullOrWhiteSpace(config.PartNumber))
                throw new ArgumentException("Attach the contact article to its actual main function.");
            if (config.Contact == ButtonDiContact.DoorSwitch || config.Contact == ButtonDiContact.Selector)
            {
                var approved = config.ActuatedContact;
                if (approved == null || approved.Actuator != config.Contact || approved.NormallyClosed != config.NormallyClosed)
                    throw new ArgumentException("Supply the verified door/selector actuation and contact state.");
                BlockNames(approved.Symbol, approved.Evidence, approved.FunctionDefinitionName);
                if (new[] { "S", "O", "SSD", "SOD", "SONOT2" }.Contains(approved.Symbol, StringComparer.OrdinalIgnoreCase))
                    throw new ArgumentException("The approved selector or door symbol must show its actuation.");
                var pins = Variant(page, "IEC_symbol", approved.Symbol, approved.Variant).ConnectionPoints;
                if (pins.Length != 2 || pins[0].Direction != PinBase.Directions.Up ||
                    pins[1].Direction != PinBase.Directions.Down ||
                    Math.Abs(pins[0].Location.X - pins[1].Location.X) > .001 || pins[0].Location.Y < pins[1].Location.Y)
                    throw new ArgumentException("Use a verified upright two-pin actuator symbol with a visible contact.");
                var contact = PlaceDevice(page, config.DeviceTag, "IEC_symbol", approved.Symbol, approved.Variant,
                    config.Origin, config.Description, config.PartNumber, config.DevicePins, main);
                var definitionName = contact.FunctionDefinition.Name;
                if (!new[] { definitionName.GetStringToDisplay(ISOCode.Language.L_en_US),
                        definitionName.GetStringToDisplay(ISOCode.Language.L_zh_CN), definitionName.ToString() }
                    .Contains(approved.FunctionDefinitionName, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The placed actuator's native function definition differs from the approved one.");
                return contact;
            }
            if (config.ActuatedContact != null)
                throw new ArgumentException("ActuatedContact applies only to a selector or door switch.");
            if (config.Contact == ButtonDiContact.EmergencyStop)
            {
                if (!config.NormallyClosed || !main)
                    throw new ArgumentException("Use the actual NC emergency-stop actuator; auxiliary contacts have their own mode.");
                return AddEmergencyStop(page, config.DeviceTag, config.Origin, config.Description, config.PartNumber,
                    config.DevicePins, FieldInlineVariant(page, "SONOT2", PinBase.Directions.Up).VariantNr);
            }
            if (config.Contact == ButtonDiContact.EmergencyStopAuxiliary)
            {
                var aux = FieldInlineVariant(page, config.NormallyClosed ? "O" : "S", PinBase.Directions.Up);
                return config.NormallyClosed
                    ? AddContactNC(page, config.DeviceTag, config.Origin, config.Description, config.DevicePins, aux.VariantNr)
                    : AddContactNO(page, config.DeviceTag, config.Origin, config.Description, config.DevicePins, aux.VariantNr);
            }
            string symbol = config.NormallyClosed ? "SOD" : "SSD";
            var variant = FieldInlineVariant(page, symbol, PinBase.Directions.Up);
            if (main)
                return AddPushButton(page, config.DeviceTag, config.Origin, config.NormallyClosed, config.Description,
                    config.PartNumber, config.DevicePins, variant.VariantNr);
            return PlaceDevice(page, config.DeviceTag, "IEC_symbol", symbol, variant.VariantNr, config.Origin,
                config.Description, config.PartNumber, config.DevicePins, false);
        }

        public static CircuitBlockResult AddButtonDiLoop(Page page, ButtonDiLoopConfig config)
        {
            CheckFieldLoop(page, config, 2);
            BlockDistinct(config.PositiveNet, config.DiNet);
            var result = new CircuitBlockResult();
            var button = FieldButton(page, config);
            result.Functions.Add(button);
            FieldEnd(page, result, "+24V", config.PositiveNet, FieldTerminal(page, result, config, button, 0),
                button.Pins[0].Direction);
            FieldEnd(page, result, "DI", config.DiNet, FieldTerminal(page, result, config, button, 1),
                button.Pins[1].Direction);
            return result;
        }

        private static void CheckRelayNetworks(bool lowSide, string output, string coilCommon, string valveFeed, string valveReturn)
        {
            BlockDistinct(output, valveFeed, valveReturn);
            // A low-side output needs positive on the other coil terminal; a high-side output needs 0 V.
            BlockDistinct(coilCommon, output, lowSide ? valveReturn : valveFeed);
        }

        public static CircuitBlockResult AddValveDoLoop(Page page, ValveDoLoopConfig config)
        {
            CheckFieldLoop(page, config, 2);
            if (config.Cable == null || config.Cable.WireCount != 2)
                throw new ArgumentException("A valve loop requires one physical two-core cable.");
            if (!Enum.IsDefined(typeof(FieldOutputSide), config.OutputSide))
                throw new ArgumentOutOfRangeException("OutputSide");
            BlockDistinct(config.DoNet, config.CommonNet);
            var relay = config.Relay;
            var valveVariant = FieldInlineVariant(page, "Y1", PinBase.Directions.Up);
            int coilVariant = 0, contactVariant = 0;
            if (relay != null)
            {
                BlockDistinct(config.DeviceTag, config.StripTag, config.Cable.Tag, relay.Tag);
                CheckRelayNetworks(config.OutputSide == FieldOutputSide.LowSide, config.DoNet,
                    relay.CoilCommonNet, relay.ValveFeedNet, config.CommonNet);
                FieldIds(relay.CoilPins, 2, "relay coil pin names");
                FieldIds(relay.ContactPins, 2, "relay contact pin names");
                BlockDistinct(relay.CoilPins.Concat(relay.ContactPins).ToArray());
                coilVariant = FieldInlineVariant(page, "K", PinBase.Directions.Up).VariantNr;
                contactVariant = FieldInlineVariant(page, relay.NormallyClosed ? "O" : "S", PinBase.Directions.Up).VariantNr;
            }
            var result = new CircuitBlockResult();
            var valve = AddSolenoidValve(page, config.DeviceTag, config.Origin, config.Description, config.PartNumber,
                valveVariant.VariantNr);
            valve.Properties.FUNC_CONNECTIONDESIGNATION[1] = config.DevicePins[0];
            valve.Properties.FUNC_CONNECTIONDESIGNATION[2] = config.DevicePins[1];
            result.Functions.Add(valve);
            var positive = FieldTerminal(page, result, config, valve, 0);
            var negative = FieldTerminal(page, result, config, valve, 1);
            bool high = config.OutputSide == FieldOutputSide.HighSide;
            if (relay == null)
            {
                FieldEnd(page, result, high ? "DO" : "+24V", high ? config.DoNet : config.CommonNet, positive,
                    PinBase.Directions.Up);
                FieldEnd(page, result, high ? "0V" : "DO", high ? config.CommonNet : config.DoNet, negative,
                    PinBase.Directions.Down);
            }
            else
            {
                var contactAt = FieldStep(positive, PinBase.Directions.Up, 12);
                var contact = relay.NormallyClosed
                    ? AddContactNC(page, relay.Tag, contactAt, config.Description, relay.ContactPins, contactVariant)
                    : AddContactNO(page, relay.Tag, contactAt, config.Description, relay.ContactPins, contactVariant);
                var feed = FieldPlacePin(contact, 1, contactAt);
                result.Functions.Add(contact);
                FieldEnd(page, result, "Valve+24V", relay.ValveFeedNet, feed, PinBase.Directions.Up);
                FieldEnd(page, result, "Valve0V", config.CommonNet, negative, PinBase.Directions.Down);
                var coil = AddCoil(page, relay.Tag, new PointD(config.Origin.X + 40, config.Origin.Y),
                    config.Description, relay.PartNumber, coilVariant);
                coil.Properties.FUNC_CONNECTIONDESIGNATION[1] = relay.CoilPins[0];
                coil.Properties.FUNC_CONNECTIONDESIGNATION[2] = relay.CoilPins[1];
                result.Functions.Add(coil);
                FieldEnd(page, result, high ? "DO" : "CoilCommon", high ? config.DoNet : relay.CoilCommonNet,
                    BlockPin(coil, 0), PinBase.Directions.Up);
                FieldEnd(page, result, high ? "CoilCommon" : "DO", high ? relay.CoilCommonNet : config.DoNet,
                    BlockPin(coil, 1), PinBase.Directions.Down);
            }
            return result;
        }

        public sealed class SafetyChannelConfig
        {
            public string RelayInputPin, RelayTestPin;
            // Dry contact: top and bottom pin. Light curtain: only the OSSD output pin.
            public string SourcePin, ReturnPin;
            public string[] SafetyOutputContactPins;
            public string OutputFeed, StoNet;
            public int StoTargets = 2; // Number of receiving interruption points, excluding this output.
        }

        public sealed class SafetySeriesStop
        {
            public string DeviceTag, Part, PinEvidence;
            public string[] ChannelAPins, ChannelBPins;
        }

        public sealed class SafetyLoopContact
        {
            public string DeviceTag;
            public string[] Pins;
            public bool ResetButton; // false = the reviewed NC mirror contact of an external device
        }

        public sealed class SafetyDualChannelConfig
        {
            // Left upper corner of the safety module; allow 204 mm right, 80 mm above and 78 mm below.
            public PointD Origin;
            public string RelayTag, RelayPart, InputDeviceTag, InputPart, PinEvidence;
            public string[] RelaySupplyPins, SupplyNets;
            public SafetyChannelConfig[] Channels;
            public SafetySeriesStop[] AdditionalStops = new SafetySeriesStop[0];
            // Free page area above Origin from the measured frame. Each extra series station needs 22 mm.
            public double ClearanceAbove = 84;
            // For an OSSD receiver, specify separate transmitter and receiver supply pins in + / 0 V order.
            public bool LightCurtain;
            public string TransmitterTag, TransmitterPart;
            public string[] ReceiverSupplyPins, TransmitterSupplyPins;
            public string[] FeedbackLoopPins, MonitorContactPins;
            public SafetyLoopContact[] FeedbackContacts;
            public string MonitorFeed, MonitorNet;
            public bool MonitorNormallyClosed;
            public string WarningText = "双通道分别核对。复位、反馈和 STO 按批准的安全回路验证。";
        }

        private static void SafetyMotorList(string[] values, int count, bool distinct = true)
        {
            if (values == null || values.Length != count)
                throw new ArgumentException("The reviewed pin or conductor list needs " + count + " entries.");
            if (distinct) BlockDistinct(values); else BlockNames(values);
        }

        private static void SafetyMotorOrigin(PointD origin)
        {
            if (Double.IsInfinity(origin.X) || Double.IsNaN(origin.X) ||
                Double.IsInfinity(origin.Y) || Double.IsNaN(origin.Y))
                throw new ArgumentException("Use a finite insertion point in measured page coordinates.");
        }

        private static int[] SafetyMotorDirectionPins(Function function, PinBase.Directions direction, int conductorPins)
        {
            if (function.Pins.Length < conductorPins)
                throw new InvalidOperationException("The symbol lacks the required physical conductor pins.");
            return Enumerable.Range(0, conductorPins)
                .Where(i => function.Pins[i].Direction == direction)
                .OrderBy(i => BlockPin(function, i).X).ToArray();
        }

        private static void SafetyMotorAlign(Function function, int index, PointD target)
        {
            PointD actual = BlockPin(function, index), origin = function.Location;
            function.Location = new PointD(origin.X + target.X - actual.X, origin.Y + target.Y - actual.Y);
        }

        private static void SafetyMotorVertical(Function contact, string[] pins, PointD upperPin)
        {
            int top = SafetyMotorDirectionPins(contact, PinBase.Directions.Up, 2).Single();
            int bottom = SafetyMotorDirectionPins(contact, PinBase.Directions.Down, 2).Single();
            contact.Properties.FUNC_CONNECTIONDESIGNATION[top + 1] = pins[0];
            contact.Properties.FUNC_CONNECTIONDESIGNATION[bottom + 1] = pins[1];
            SafetyMotorAlign(contact, top, upperPin);
            if (Math.Abs(BlockPin(contact, bottom).X - upperPin.X) > .001)
                throw new InvalidOperationException("The selected contact needs a vertical native pin pair.");
        }

        private static void SafetyMotorReference(Page page, CircuitBlockResult result, string role, string net,
            PointD position, bool upper, bool star = false)
        {
            var point = upper ? AddInterruptionUp(page, net, position, star) : AddInterruptionDown(page, net, position, star);
            result.Interruptions.Add(point);
            result.Ports.Add(role, point.Location);
        }

        private static Function SafetyBoxPin(Page page, CircuitBlockResult result, string tag, string pin,
            PointD point, bool top)
        {
            var item = PlaceDevice(page, tag, "SPECIAL", "DCP", top ? 0 : 2, point,
                pins: new[] { pin }, main: false);
            if (item.Pins[0].Direction != (top ? PinBase.Directions.Up : PinBase.Directions.Down))
                throw new InvalidOperationException("The native safety module pin faces away from its wiring lane.");
            SafetyMotorAlign(item, 0, point);
            item.SwitchLocalPropertyPlacements(true);
            foreach (var label in item.PropertyPlacements.Where(label => label.DisplayedProperty.AsInt != 20022))
                label.IsVisible = false;
            result.Functions.Add(item);
            return item;
        }

        private static SafetySeriesStop[] CheckSafetyDualChannel(SafetyDualChannelConfig c)
        {
            if (c == null) throw new ArgumentNullException("config");
            SafetyMotorOrigin(c.Origin);
            BlockDistinct(c.RelayTag, c.InputDeviceTag);
            BlockNames(c.PinEvidence, c.MonitorFeed, c.MonitorNet, c.WarningText);
            SafetyMotorList(c.SupplyNets, 2);
            SafetyMotorList(c.RelaySupplyPins, 2);
            SafetyMotorList(c.FeedbackLoopPins, 2);
            SafetyMotorList(c.MonitorContactPins, 2);
            if (c.Channels == null || c.Channels.Length != 2 || c.Channels.Any(ch => ch == null) ||
                c.FeedbackContacts == null || c.FeedbackContacts.Length < 1 || c.FeedbackContacts.Length > 3 ||
                c.FeedbackContacts.Any(contact => contact == null))
                throw new ArgumentException("Supply two reviewed safety channels and one to three series reset/EDM contacts.");
            var relayPins = c.RelaySupplyPins.Concat(c.FeedbackLoopPins).Concat(c.MonitorContactPins).ToList();
            var sourcePins = new List<string>();
            var additional = c.AdditionalStops ?? new SafetySeriesStop[0];
            if (c.LightCurtain && additional.Length != 0)
                throw new ArgumentException("Series dry contacts do not belong in an OSSD output circuit.");
            foreach (var stop in additional)
            {
                if (stop == null) throw new ArgumentException("Supply each additional physical E-stop.");
                BlockNames(stop.DeviceTag, stop.PinEvidence);
                SafetyMotorList(stop.ChannelAPins, 2);
                SafetyMotorList(stop.ChannelBPins, 2);
                BlockDistinct(stop.ChannelAPins.Concat(stop.ChannelBPins).ToArray());
            }
            BlockDistinct(new[] { c.RelayTag, c.InputDeviceTag }.Concat(additional.Select(stop => stop.DeviceTag)).ToArray());
            double highest = Math.Max(c.LightCurtain ? 71 : 48 + 22.0 * additional.Length, 19 * c.FeedbackContacts.Length + 12);
            if (Double.IsNaN(c.ClearanceAbove) || Double.IsInfinity(c.ClearanceAbove) || c.ClearanceAbove < highest + 5)
                throw new ArgumentException("Measure and reserve sufficient vertical space for the full dual-channel contact chain.");
            if (c.LightCurtain)
            {
                BlockDistinct(c.RelayTag, c.InputDeviceTag, c.TransmitterTag);
                SafetyMotorList(c.ReceiverSupplyPins, 2);
                SafetyMotorList(c.TransmitterSupplyPins, 2);
                sourcePins.AddRange(c.ReceiverSupplyPins);
            }
            foreach (var channel in c.Channels)
            {
                BlockNames(channel.OutputFeed, channel.StoNet);
                if (channel.StoTargets < 1) throw new ArgumentException("Each STO output needs a receiving peer.");
                SafetyMotorList(channel.SafetyOutputContactPins, 2);
                relayPins.Add(channel.RelayInputPin);
                relayPins.AddRange(channel.SafetyOutputContactPins);
                sourcePins.Add(channel.SourcePin);
                if (c.LightCurtain)
                {
                    if (!String.IsNullOrWhiteSpace(channel.RelayTestPin) || !String.IsNullOrWhiteSpace(channel.ReturnPin))
                        throw new ArgumentException("OSSD channels use separate receiver outputs and compatible safety inputs.");
                }
                else { relayPins.Add(channel.RelayTestPin); sourcePins.Add(channel.ReturnPin); }
            }
            BlockDistinct(relayPins.ToArray());
            BlockDistinct(sourcePins.ToArray());
            var targetNets = c.Channels.Select(ch => ch.StoNet).Concat(new[] { c.MonitorNet }).ToArray();
            BlockDistinct(targetNets);
            if (targetNets.Intersect(c.SupplyNets.Concat(c.Channels.Select(ch => ch.OutputFeed))
                    .Concat(new[] { c.MonitorFeed }), StringComparer.OrdinalIgnoreCase).Any())
                throw new ArgumentException("Keep safety outputs and the monitoring net independent of their feeds.");
            var safetyDevices = new HashSet<string>(additional.Select(stop => stop.DeviceTag),
                StringComparer.OrdinalIgnoreCase) { c.RelayTag, c.InputDeviceTag };
            if (c.LightCurtain) safetyDevices.Add(c.TransmitterTag);
            foreach (var contact in c.FeedbackContacts)
            {
                BlockNames(contact.DeviceTag);
                SafetyMotorList(contact.Pins, 2);
                if (safetyDevices.Contains(contact.DeviceTag))
                    throw new ArgumentException("Use a separate reset button or an external monitored device for the feedback contact.");
            }
            foreach (var device in c.FeedbackContacts.GroupBy(contact => contact.DeviceTag, StringComparer.OrdinalIgnoreCase))
                BlockDistinct(device.SelectMany(contact => contact.Pins).ToArray());
            if (c.FeedbackContacts.Count(contact => contact.ResetButton) > 1)
                throw new ArgumentException("Specify at most one manual reset pushbutton on the reviewed loop.");
            return additional;
        }

        public static CircuitBlockResult AddSafetyDualChannelBlock(Page page, SafetyDualChannelConfig config)
        {
            if (page == null) throw new ArgumentNullException("page");
            var c = config;
            var additional = CheckSafetyDualChannel(c);
            double x = c.Origin.X, y = c.Origin.Y;
            var result = new CircuitBlockResult();
            var relay = AddDeviceBox(page, c.RelayTag, new PointD(x, y - 18), new PointD(x + 198, y),
                "安全继电器", c.RelayPart);
            if (String.IsNullOrWhiteSpace(c.RelayPart)) MarkPending(relay, "安全继电器", new PointD(3, -7));
            result.Functions.Add(relay);
            for (int i = 0; i < 2; i++)
            {
                double lane = x + 93 + 22 * i;
                SafetyBoxPin(page, result, c.RelayTag, c.RelaySupplyPins[i], new PointD(lane, y), true);
                SafetyMotorReference(page, result, "relay.supply." + i, c.SupplyNets[i], new PointD(lane, y + 20), true);
            }
            if (c.LightCurtain)
            {
                // Boxes represent complex physical Tx/Rx units. All device connection points lie on their edges.
                for (int unit = 0; unit < 2; unit++)
                {
                    bool rx = unit == 0;
                    double left = x + (rx ? 2 : 90);
                    string tag = rx ? c.InputDeviceTag : c.TransmitterTag;
                    string part = rx ? c.InputPart : c.TransmitterPart;
                    string description = rx ? "安全光栅接收器" : "安全光栅发射器";
                    var body = AddDeviceBox(page, tag, new PointD(left, y + 35),
                        new PointD(left + (rx ? 75 : 43), y + 54), description, part);
                    if (String.IsNullOrWhiteSpace(part)) MarkPending(body, description, new PointD(3, -7));
                    result.Functions.Add(body);
                    for (int i = 0; i < 2; i++)
                    {
                        double lane = left + 8 + i * 24;
                        SafetyBoxPin(page, result, tag, (rx ? c.ReceiverSupplyPins : c.TransmitterSupplyPins)[i],
                            new PointD(lane, y + 54), true);
                        SafetyMotorReference(page, result, (rx ? "receiver.supply." : "transmitter.supply.") + i,
                            c.SupplyNets[i], new PointD(lane, y + 71), true);
                    }
                }
            }
            for (int i = 0; i < 2; i++)
            {
                var channel = c.Channels[i];
                double send = x + 8 + 42 * i, receive = send + 22;
                SafetyBoxPin(page, result, c.RelayTag, channel.RelayInputPin, new PointD(receive, y), true);
                if (c.LightCurtain)
                    SafetyBoxPin(page, result, c.InputDeviceTag, channel.SourcePin, new PointD(receive, y + 35), false);
                else
                {
                    SafetyBoxPin(page, result, c.RelayTag, channel.RelayTestPin, new PointD(send, y), true);
                    double firstContactY = y + 32 + 22.0 * additional.Length;
                    for (int station = 0; station <= additional.Length; station++)
                    {
                        var extra = station == 0 ? null : additional[station - 1];
                        string[] pins = extra == null ? new[] { channel.SourcePin, channel.ReturnPin }
                            : (i == 0 ? extra.ChannelAPins : extra.ChannelBPins);
                        string tag = extra == null ? c.InputDeviceTag : extra.DeviceTag;
                        string part = extra == null ? c.InputPart : extra.Part;
                        var pos = new PointD(receive, firstContactY - 22 * station);
                        var stop = AddEmergencyStop(page, tag, pos, "急停 CH" + (i + 1), i == 0 ? part : null, pins, main: i == 0);
                        SafetyMotorVertical(stop, pins, pos);
                        if (i == 0 && String.IsNullOrWhiteSpace(part)) MarkPending(stop, "急停 CH1", new PointD(3, -5));
                        result.Functions.Add(stop);
                    }
                    var a = new PointD(send, firstContactY + 16);
                    var b = new PointD(receive, firstContactY + 16);
                    BlockCorner(page, new PointD(send, y), a, b);
                    BlockCorner(page, a, b, new PointD(receive, firstContactY));
                }
            }
            double loopFeed = x + 146, loopReturn = x + 183;
            SafetyBoxPin(page, result, c.RelayTag, c.FeedbackLoopPins[0], new PointD(loopFeed, y), true);
            SafetyBoxPin(page, result, c.RelayTag, c.FeedbackLoopPins[1], new PointD(loopReturn, y), true);
            double loopTop = y + 19 * c.FeedbackContacts.Length + 12;
            var topLeft = new PointD(loopFeed, loopTop);
            var topRight = new PointD(loopReturn, loopTop);
            BlockCorner(page, new PointD(loopFeed, y), topLeft, topRight);
            BlockCorner(page, topLeft, topRight, new PointD(loopReturn, loopTop - 8));
            for (int i = 0; i < c.FeedbackContacts.Length; i++)
            {
                var contact = c.FeedbackContacts[i];
                var pos = new PointD(loopReturn, loopTop - 8 - 19 * i);
                var placed = contact.ResetButton
                    ? AddPushButton(page, contact.DeviceTag, pos, description: "手动复位", pins: contact.Pins)
                    : AddContactNC(page, contact.DeviceTag, pos, "外部设备监控反馈", contact.Pins);
                SafetyMotorVertical(placed, contact.Pins, pos);
                result.Functions.Add(placed);
            }
            // The two safety outputs and the auxiliary monitor are separate contacts of the physical relay.
            for (int i = 0; i < 3; i++)
            {
                bool safety = i < 2;
                string[] pins = safety ? c.Channels[i].SafetyOutputContactPins : c.MonitorContactPins;
                double lane = x + 22 + 44 * i;
                var pos = new PointD(lane, y - 47);
                var contact = !safety && c.MonitorNormallyClosed
                    ? AddContactNC(page, c.RelayTag, pos, "辅助监控", pins)
                    : AddContactNO(page, c.RelayTag, pos, safety ? "安全输出 CH" + (i + 1) : "辅助监控", pins);
                SafetyMotorVertical(contact, pins, pos);
                result.Functions.Add(contact);
                SafetyMotorReference(page, result, "output.feed." + i, safety ? c.Channels[i].OutputFeed : c.MonitorFeed,
                    new PointD(lane, y - 31), true);
                SafetyMotorReference(page, result, safety ? "STO." + (i + 1) : "monitor",
                    safety ? c.Channels[i].StoNet : c.MonitorNet, new PointD(lane, y - 74), false,
                    safety && c.Channels[i].StoTargets > 1);
            }
            AddWarningBox(page, new PointD(x + 128, y - 73), new PointD(x + 198, y - 39), c.WarningText);
            return result;
        }

        public sealed class MotorStarterColumnConfig
        {
            // Origin is the first phase feed at the top. The PE lane and coil need clearance on the sides.
            public PointD Origin;
            public string BreakerTag, ContactorTag, StripTag, CableTag, MotorTag;
            public string BreakerPart, ContactorPart, MotorPart, CablePart, CableType, CableLength;
            public string PinEvidence, ProtectionDescription, MotorDescription;
            // L1, L2, L3, PE and the corresponding four strip terminals / physical cores.
            public string[] Incoming, Terminals, Cores;
            // Interleaved phase input/output designations (L1-in, T1-out, L2-in, ...).
            public string[] BreakerPins, MainContactPins;
            public string[] MotorPins = { "U", "V", "W", "PE" };
            public string[] CoilPins = { "A1", "A2" };
            public string CoilCommand, CoilReturn;
            public EplanApiToolkit.CableCoreMap CoreMap = new EplanApiToolkit.CableCoreMap();
        }

        private static void MotorThreePole(Function item, PointD first, string[] pins, out int[] upper, out int[] lower)
        {
            upper = SafetyMotorDirectionPins(item, PinBase.Directions.Up, 6);
            lower = SafetyMotorDirectionPins(item, PinBase.Directions.Down, 6);
            if (item.Pins.Length != 6 || upper.Length != 3 || lower.Length != 3)
                throw new InvalidOperationException("A 3-pole power column needs three upward and three downward native pins.");
            SafetyMotorAlign(item, upper[0], first);
            for (int i = 0; i < 3; i++)
            {
                if (Math.Abs(BlockPin(item, upper[i]).X - BlockPin(item, lower[i]).X) > .001 ||
                    (i > 0 && BlockPin(item, upper[i]).X <= BlockPin(item, upper[i - 1]).X))
                    throw new InvalidOperationException("Three independent vertical native pole lanes are required.");
                item.Properties.FUNC_CONNECTIONDESIGNATION[upper[i] + 1] = pins[2 * i];
                item.Properties.FUNC_CONNECTIONDESIGNATION[lower[i] + 1] = pins[2 * i + 1];
            }
        }

        private static bool MotorProtectiveDesignation(string value)
        {
            return System.Text.RegularExpressions.Regex.IsMatch(value,
                @"(?:^|[^A-Z])PE(?:$|[^A-Z])|⏚|保护接地", System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        }

        private static bool MotorPhaseOrNeutralLabel(string name)
        {
            return System.Text.RegularExpressions.Regex.IsMatch(name, @"^(?:L[1-3]|[UVW][12]?|T[1-3]|N|PEN)$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        }

        // Preserve phase order when the pitch of a motor, contactor and breaker differs.
        private static void MotorPhaseFan(Page page, PointD[] from, PointD[] to)
        {
            double ceiling = from.Min(point => point.Y), floor = to.Max(point => point.Y);
            if (ceiling <= floor || from[0].X >= from[1].X || from[1].X >= from[2].X ||
                to[0].X >= to[1].X || to[1].X >= to[2].X)
                throw new InvalidOperationException("The measured phase lanes must stay in order with space between rows.");
            for (int i = 0; i < 3; i++)
            {
                if (Math.Abs(from[i].X - to[i].X) <= .001) continue;
                int level = to[i].X > from[i].X ? i + 1 : 3 - i;
                double y = floor + (ceiling - floor) * level / 4;
                var a = new PointD(from[i].X, y);
                var b = new PointD(to[i].X, y);
                BlockCorner(page, from[i], a, b);
                BlockCorner(page, a, b, to[i]);
            }
        }

        private static void CheckMotorStarter(MotorStarterColumnConfig c)
        {
            if (c == null) throw new ArgumentNullException("config");
            SafetyMotorOrigin(c.Origin);
            BlockDistinct(c.BreakerTag, c.ContactorTag, c.StripTag, c.CableTag, c.MotorTag);
            BlockNames(c.PinEvidence, c.ProtectionDescription, c.MotorDescription, c.CableType);
            SafetyMotorList(c.Incoming, 4);
            SafetyMotorList(c.Terminals, 4);
            SafetyMotorList(c.Cores, 4);
            SafetyMotorList(c.BreakerPins, 6);
            SafetyMotorList(c.MainContactPins, 6);
            SafetyMotorList(c.MotorPins, 4);
            SafetyMotorList(c.CoilPins, 2);
            BlockDistinct(c.CoilPins.Concat(c.MainContactPins).ToArray());
            BlockDistinct(c.CoilCommand, c.CoilReturn);
            if (c.Terminals.Any(id => id.IndexOfAny(new[] { ':', '+', '=', '/', '\\' }) >= 0))
                throw new ArgumentException("Supply four physical terminal numbers on the specified strip.");
            var livePins = c.Incoming.Take(3).Concat(c.MotorPins.Take(3)).Concat(c.Terminals.Take(3))
                .Concat(c.Cores.Take(3)).Concat(c.BreakerPins).Concat(c.MainContactPins)
                .Concat(c.CoilPins).Concat(new[] { c.CoilCommand, c.CoilReturn });
            if (livePins.Any(name => BlockProtectiveMarker(name) || MotorProtectiveDesignation(name)) ||
                !MotorProtectiveDesignation(c.Incoming[3]) ||
                !MotorProtectiveDesignation(c.MotorPins[3]) || MotorPhaseOrNeutralLabel(c.Terminals[3]) ||
                MotorPhaseOrNeutralLabel(c.Cores[3]))
                throw new ArgumentException("Keep PE on the fourth motor path only. Use a PE motor pin and a dedicated terminal and core.");
            if (c.Incoming.Take(3).Any(net =>
                    String.Equals(net, c.MotorTag, StringComparison.OrdinalIgnoreCase) ||
                    c.MotorPins.Contains(net, StringComparer.OrdinalIgnoreCase) ||
                    System.Text.RegularExpressions.Regex.IsMatch(net, @"(?:^|[^A-Z])[UVW][12]?(?:$|[^A-Z0-9])",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)))
                throw new ArgumentException("Use three verified incoming phase nets and an explicitly designated separate PE.");
            if (c.CoreMap == null) throw new ArgumentNullException("config.CoreMap");
        }

        private static void ShowMotorCableCores(IEnumerable<StrandConnector> connectors, EplanApiToolkit.Strand[] strands,
            double topY)
        {
            var cores = strands.ToDictionary(s => s.Designation, s => s.Core, StringComparer.Ordinal);
            foreach (var connector in connectors)
            {
                // 19070 identifies the pair of bundle ports, and 31004 on the CDPNG is the actual core.
                // Display that core once on the cabinet-side bundle description; preserve the pairing.
                string designation = connector.Properties.STRANDCONNECTOR_DESIGNATION;
                string core = cores[designation];
                if (!connector.UseLocalPropertyPlacements) connector.SwitchLocalPropertyPlacements(true);
                foreach (var label in connector.PropertyPlacements.ToArray()) label.Remove();
                if (Math.Abs(connector.Location.Y - topY) > .001) continue;
                connector.Properties.STRANDCONNECTOR_DESCRIPTION = core;
                EplanApiToolkit.AppendProperty(connector, Properties.StrandConnector.STRANDCONNECTOR_DESCRIPTION,
                    new PointD(1.2, 1.3), 1.45, G.TextBase.JustificationType.BottomLeft);
            }
        }

        private static void StripMotorNativePinPlacements(Function function)
        {
            if (function == null) return;
            foreach (var label in function.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray())
                label.Remove();
        }

        public static CircuitBlockResult AddMotorStarterColumn(Page page, MotorStarterColumnConfig config)
        {
            if (page == null) throw new ArgumentNullException("page");
            var c = config;
            CheckMotorStarter(c);
            var result = new CircuitBlockResult();
            double x = c.Origin.X, y = c.Origin.Y;
            // Three 8 mm reference tiers leave a 12 mm lead above the lowest breaker input.
            var breaker = AddBreaker(page, c.BreakerTag, new PointD(x, y - 28), 3, c.BreakerPart,
                c.ProtectionDescription, c.BreakerPins, pendingArticle: String.IsNullOrWhiteSpace(c.BreakerPart));
            int[] breakerIn, breakerOut, contactIn, contactOut;
            MotorThreePole(breaker, new PointD(x, y - 28), c.BreakerPins, out breakerIn, out breakerOut);
            StripMotorNativePinPlacements(breaker);
            var contact = PlaceDevice(page, c.ContactorTag, "IEC_symbol", "SL3", 0, new PointD(x, y - 54),
                "接触器三极主触点", pins: c.MainContactPins, main: false);
            MotorThreePole(contact, new PointD(x, y - 54), c.MainContactPins, out contactIn, out contactOut);
            StripMotorNativePinPlacements(contact);
            result.Functions.Add(breaker);
            result.Functions.Add(contact);
            MotorPhaseFan(page, breakerOut.Select(i => BlockPin(breaker, i)).ToArray(),
                contactIn.Select(i => BlockPin(contact, i)).ToArray());

            var motor = AddMotor3Phase(page, c.MotorTag, new PointD(x, y - 131), c.MotorDescription, c.MotorPart);
            if (String.IsNullOrWhiteSpace(c.MotorPart)) MarkPending(motor, c.MotorDescription, new PointD(6, -4));
            result.Functions.Add(motor);
            for (int i = 0; i < 4; i++) motor.Properties.FUNC_CONNECTIONDESIGNATION[i + 1] = c.MotorPins[i];
            StripMotorNativePinPlacements(motor);
            SafetyMotorAlign(motor, 0, new PointD(x, y - 131));
            if (motor.Pins.Take(3).Any(pin => pin.Direction != PinBase.Directions.Up))
                throw new InvalidOperationException("Use an M3_1 variant with upward U/V/W pins.");
            var motorEnds = Enumerable.Range(0, 4).Select(i => BlockPin(motor, i)).ToArray();
            var pe = motorEnds[3];
            var peDirection = motor.Pins[3].Direction;
            double minPhase = Math.Min(x, motorEnds.Take(3).Min(point => point.X));
            double maxPhase = Math.Max(motorEnds.Take(3).Max(point => point.X),
                Math.Max(BlockPin(breaker, breakerIn[2]).X, BlockPin(contact, contactIn[2]).X));
            bool goLeft = peDirection == PinBase.Directions.Left ||
                (peDirection == PinBase.Directions.Up && pe.X < motorEnds[0].X);
            double peX = goLeft ? Math.Min(minPhase, pe.X) - 14 : Math.Max(maxPhase, pe.X) + 14;
            var lanes = motorEnds.Take(3).Select(point => point.X).Concat(new[] { peX }).ToArray();
            double labelRight = Math.Min(minPhase, peX) - 7;
            ArrangeLeftLabels(breaker, labelRight - breaker.Location.X, 4);
            ArrangeLeftLabels(contact, labelRight - contact.Location.X, 4);
            ArrangeLeftLabels(motor, labelRight - motor.Location.X, 4);
            if (peDirection == PinBase.Directions.Up &&
                pe.X >= motorEnds[0].X - .001 && pe.X <= motorEnds[2].X + .001)
                throw new InvalidOperationException("The protective conductor needs a clear route outside the U/V/W lanes.");
            var upperTerminals = new PointD[4];
            for (int i = 0; i < 4; i++)
            {
                var infeed = i == 3 ? new PointD(peX, y - 8) :
                    PhaseInfeedAnchor(BlockPin(breaker, breakerIn[i]), y, 8, i);
                SafetyMotorReference(page, result, i == 3 ? "PE" : "L" + (i + 1), c.Incoming[i], infeed, true);
                var nominal = new PointD(lanes[i], y - 80);
                var terminal = AddTerminal(page, c.StripTag, c.Terminals[i], nominal,
                    i == 3 ? TerminalKind.ProtectiveEarth : TerminalKind.FeedThrough);
                // Only the physical conductor pair belongs to this cable. Other pins can serve bridges.
                int up = SafetyMotorDirectionPins(terminal, PinBase.Directions.Up, 2).Single();
                int down = SafetyMotorDirectionPins(terminal, PinBase.Directions.Down, 2).Single();
                SafetyMotorAlign(terminal, up, nominal);
                if (Math.Abs(BlockPin(terminal, down).X - nominal.X) > .001 ||
                    BlockPin(terminal, down).Y <= y - 92 + 6)
                    throw new InvalidOperationException("The field terminal needs two aligned sides and a free core label lane.");
                upperTerminals[i] = BlockPin(terminal, up);
                result.Terminals.Add(terminal);
                result.Ports.Add("terminal." + c.Terminals[i], upperTerminals[i]);
            }
            MotorPhaseFan(page, contactOut.Select(i => BlockPin(contact, i)).ToArray(), upperTerminals.Take(3).ToArray());
            var ordered = lanes.OrderBy(value => value).ToArray();
            double trunkX = (ordered[1] + ordered[2]) / 2;
            var strands = Enumerable.Range(0, 4).Select(i => new EplanApiToolkit.Strand(lanes[i],
                c.Terminals[i] + ":" + c.MotorPins[i], c.Cores[i])).ToArray();
            var existingStrands = new HashSet<string>(page.AllPlacements.OfType<StrandConnector>()
                .Select(s => s.ObjectIdentifier.ToString()), StringComparer.Ordinal);
            var cable = AddStrandCable(page, c.CableTag, y - 92, y - 109, trunkX, strands, c.CableType,
                4, c.CoreMap, c.CablePart, length: c.CableLength, description: c.MotorDescription);
            result.Cables.Add(cable);
            cable.SwitchLocalPropertyPlacements(true);
            foreach (var old in cable.PropertyPlacements.ToArray()) old.Remove();
            ArrangeLeftLabels(cable, labelRight - cable.Location.X, y - 97 - cable.Location.Y);
            var newStrands = page.AllPlacements.OfType<StrandConnector>().Where(s =>
                !existingStrands.Contains(s.ObjectIdentifier.ToString()) &&
                (s.SymbolVariant.SymbolName == "COST" || s.SymbolVariant.SymbolName == "TST")).ToArray();
            ShowMotorCableCores(newStrands, strands, y - 92);
            PointD onPeLane = new PointD(peX, y - 109);
            if (peDirection == PinBase.Directions.Left || peDirection == PinBase.Directions.Right)
                BlockCorner(page, onPeLane, new PointD(peX, pe.Y), pe);
            else if (peDirection == PinBase.Directions.Up || peDirection == PinBase.Directions.Down)
            {
                double bendY = pe.Y + (peDirection == PinBase.Directions.Up ? 7 : -9);
                var a = new PointD(peX, bendY);
                var b = new PointD(pe.X, bendY);
                BlockCorner(page, onPeLane, a, b);
                BlockCorner(page, a, b, pe);
            }
            else throw new InvalidOperationException("Unsupported native PE pin direction.");
            result.Ports.Add("motor.PE", pe);
            double coilX = Math.Max(peX, maxPhase) + 36;
            var coilPos = new PointD(coilX, y - 45);
            var coil = AddCoil(page, c.ContactorTag, coilPos, "电机接触器线圈", c.ContactorPart);
            if (String.IsNullOrWhiteSpace(c.ContactorPart)) MarkPending(coil, "电机接触器线圈", new PointD(6, -4));
            SafetyMotorVertical(coil, c.CoilPins, coilPos);
            StripMotorNativePinPlacements(coil);
            ArrangeLeftLabels(coil, -7, 4);
            result.Functions.Add(coil);
            SafetyMotorReference(page, result, "coil.command", c.CoilCommand, new PointD(coilX, y - 18), true);
            SafetyMotorReference(page, result, "coil.return", c.CoilReturn, new PointD(coilX, y - 73), false);
            return result;
        }
    }
}
