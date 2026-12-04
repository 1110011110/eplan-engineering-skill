// Recording doubles for the native placement boundary. The test compiles the production
// comb, pin arithmetic, junction variants and geometry helpers into this plain CLR program.
using System;
using System.Collections.Generic;
using System.Linq;

namespace EplanEngineering.Runtime
{
    public struct PointD
    {
        public readonly double X, Y;
        public PointD(double x, double y) { X = x; Y = y; }
    }

    public class PinBase
    {
        public enum Directions { Up, Down }
        public PointD Location;
        public Directions Direction;
        public PinBase(double x, double y, Directions d) { Location = new PointD(x, y); Direction = d; }
    }
    public class SymbolReference
    {
        public string Name, Symbol, Color, Description;
        public int Variant;
        public double Rotation;
        public PointD Location;
    }
    public class DisplayedProperty { public int AsInt; }
    public class PropertyPlacement
    {
        public readonly DisplayedProperty DisplayedProperty;
        public bool IsVisible = true;
        public PropertyPlacement(int id) { DisplayedProperty = new DisplayedProperty { AsInt = id }; }
        public void Remove() { IsVisible = false; }
    }
    public class FunctionProperties
    {
        public readonly Dictionary<int, string> FUNC_CONNECTIONDESIGNATION = new Dictionary<int, string>();
    }
    public class Function : SymbolReference
    {
        public PinBase[] Pins;
        public readonly FunctionProperties Properties = new FunctionProperties();
        public readonly PropertyPlacement[] PropertyPlacements = {
            new PropertyPlacement(20010), new PropertyPlacement(20011), new PropertyPlacement(20031), new PropertyPlacement(20022)
        };
        public bool LocalPlacements;
        public PointD? CaptionAnchor;
        public void SwitchLocalPropertyPlacements(bool local) { LocalPlacements = local; }
    }
    public class Terminal : Function { }
    public class Cable : Function { }
    public class InterruptionPoint : SymbolReference { public bool IsStarSource; }
    public class Page
    {
        public readonly List<SymbolReference> Placed = new List<SymbolReference>();

        public T Place<T>(T item, string symbol, string name, PointD at) where T : SymbolReference
        {
            item.Symbol = symbol; item.Name = name; item.Location = at;
            Placed.Add(item);
            return item;
        }
    }

    public class StrandConnector : SymbolReference
    {
        public class StrandProperties { public string STRANDCONNECTOR_DESIGNATION, STRANDCONNECTOR_DESCRIPTION; }
        public readonly StrandProperties Properties = new StrandProperties();
        public readonly List<PropertyPlacement> PropertyPlacements = new List<PropertyPlacement> { new PropertyPlacement(19070) };
        public bool UseLocalPropertyPlacements;
        public void SwitchLocalPropertyPlacements(bool local) { UseLocalPropertyPlacements = local; }
    }
    public static class Properties { public enum StrandConnector { STRANDCONNECTOR_DESCRIPTION = 19071 } }
    public static class G { public static class TextBase { public enum JustificationType { BottomLeft } } }
    public static class EplanApiToolkit
    {
        public class Strand { public string Designation, Core; }
        public static void AppendProperty(StrandConnector connector, Properties.StrandConnector id, PointD offset,
                                          double height, G.TextBase.JustificationType align)
        { connector.PropertyPlacements.Add(new PropertyPlacement((int)id)); }
    }

    public static partial class EplanSchematicDsl
    {
        public enum TeeStem { Down, Right, Up, Left }

        public static void SmokeMotorDisplay()
        {
            var names = new[] { "1:U", "2:V", "3:W", "PE:PE" };
            var values = new[] { "7", "8", "9", "GNYE" };
            var strands = names.Select((name, i) => new EplanApiToolkit.Strand { Designation = name, Core = values[i] }).ToArray();
            var connectors = names.SelectMany(name => new[] { 100, 83 }.Select(y => {
                var connector = new StrandConnector { Location = new PointD(0, y) };
                connector.Properties.STRANDCONNECTOR_DESIGNATION = name;
                return connector;
            })).Reverse().ToArray();
            ShowMotorCableCores(connectors, strands, 100);
            foreach (var connector in connectors)
            {
                int i = Array.IndexOf(names, connector.Properties.STRANDCONNECTOR_DESIGNATION);
                var visible = connector.PropertyPlacements.Where(p => p.IsVisible).ToArray();
                if (i < 0 || (connector.Location.Y == 100
                    ? visible.Length != 1 || visible[0].DisplayedProperty.AsInt != 19071 ||
                      connector.Properties.STRANDCONNECTOR_DESCRIPTION != values[i]
                    : visible.Length != 0)) throw new Exception("bundle pairing or physical core display changed");
            }
            for (int i = 0; i < 3; i++)
            {
                var pin = new PointD(176 + i * 8, 240 - 28);
                var feed = PhaseInfeedAnchor(pin, 240, 8, i);
                if (feed.X != pin.X || feed.Y != 240 - i * 8 || feed.Y - pin.Y < 12)
                    throw new Exception("motor phase references collided or lost the breaker lead");
            }
        }

        static Function AddBreaker(Page p, string tag, PointD at, int poles, string part,
                                   string description, bool pendingArticle)
        {
            var pins = new List<PinBase>();
            for (int i = poles - 1; i >= 0; i--)
            {
                // Nonzero offsets, reverse pole order; the builder has to use actual pins.
                pins.Add(new PinBase(1 + 4 * i, -2, PinBase.Directions.Down));
                pins.Add(new PinBase(1 + 4 * i, 2, PinBase.Directions.Up));
            }
            var breaker = p.Place(new Function { Pins = pins.ToArray() }, "breaker", tag, at);
            for (int i = 0; i < pins.Count; i++) breaker.Properties.FUNC_CONNECTIONDESIGNATION[i + 1] = (i + 1).ToString();
            return breaker;
        }

        static Function AddDeviceBox(Page p, string tag, PointD bottom, PointD top, string text, string part)
        { return p.Place(new Function(), "module", tag, bottom); }

        static void ArrangeLeftLabels(Function f, double left, double top)
        { f.CaptionAnchor = new PointD(f.Location.X + left, f.Location.Y + top); }

        static void MarkPending(Function f, string text, PointD hint) { f.Description = text; }

        static Function PlaceDevice(Page p, string tag, string library, string symbol, int variant, PointD at,
                                    string[] pins, bool main)
        {
            if (library != "SPECIAL" || symbol != "DCP" || main || pins.Length != 1)
                throw new Exception("Unexpected module-pin placement.");
            var dir = variant == 0 ? PinBase.Directions.Up : PinBase.Directions.Down;
            return p.Place(new Function { Pins = new[] { new PinBase(1, 1, dir) } }, symbol, tag, at);
        }

        static Terminal AddTerminal(Page p, string strip, string number, PointD at, string description)
        {
            var terminal = new Terminal { Description = description,
                Pins = new[] { new PinBase(-1, -1, PinBase.Directions.Down), new PinBase(-1, 1, PinBase.Directions.Up) } };
            return p.Place(terminal, "terminal", strip + ":" + number, at);
        }

        static SymbolReference PlaceSymbol(Page p, string name, int variant, PointD at)
        { return p.Place(new SymbolReference { Variant = variant }, name, null, at); }
        static SymbolReference AddTee(Page p, PointD at, string symbol, int variant)
        { return PlaceSymbol(p, symbol, variant, at); }

        static void AddWireNumber(Page p, string number, PointD at, string color = null)
        { p.Place(new SymbolReference { Color = color ?? StandardWireColor(number) }, "CDPNG", number, at); }
        static SymbolReference AddZoneLabel(Page p, string text, PointD at)
        { return p.Place(new SymbolReference(), "text", text, at); }
        static InterruptionPoint AddInterruptionUp(Page p, string name, PointD at)
        { return p.Place(new InterruptionPoint(), "up", name, at); }
        static InterruptionPoint AddInterruptionDown(Page p, string name, PointD at, bool star)
        { return p.Place(new InterruptionPoint { IsStarSource = star }, "down", name, at); }
    }

    public static class PowerCombSmoke
    {
        static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

        static EplanSchematicDsl.Power24VCombConfig Config(int poles)
        {
            return new EplanSchematicDsl.Power24VCombConfig {
                BottomLeft = new PointD(0, 0), TopRight = new PointD(300, 188),
                AcBreakerTag = "Q1", SupplyTag = "G1", DcBreakerTag = "Q2", StripTag = "X1",
                AcNetworks = poles == 2 ? new[] { "L1", "N" } : new[] { "L1", "L2", "L3" },
                AcSupplyPins = poles == 2 ? new[] { "L", "N" } : new[] { "R", "S", "T" },
                EarthPin = "PE", EarthNetwork = "PE", ReturnPin = "V-", PositivePin = "V+",
                PinEvidence = "sample pin table", Note = "DC distribution", PositiveColor = "RD",
                Branches = Enumerable.Range(1, 4).Select(i => new EplanSchematicDsl.PowerCombBranch {
                    Number = i, ReturnTerminal = i.ToString(), PositiveTerminal = (4 + i).ToString(),
                    Destination = "load " + i, Spare = i == 4, PositiveTargets = i == 2 ? 2 : 1 }).ToArray()
            };
        }

        static void CheckBreakerPinNumbers(Function breaker, string[] names)
        {
            // Read actual pin slots back in physical left-to-right, upper-then-lower order.
            var ordered = Enumerable.Range(0, breaker.Pins.Length)
                .OrderBy(index => breaker.Pins[index].Location.X)
                .ThenByDescending(index => breaker.Pins[index].Location.Y)
                .Select(index => breaker.Properties.FUNC_CONNECTIONDESIGNATION[index + 1]);
            Check(ordered.SequenceEqual(names), "breaker designations do not follow physical poles");
        }

        static void Exercise(int poles, bool customPins)
        {
            var c = Config(poles);
            c.Group = customPins ? 27 : 1;
            string[] expectedAc = Enumerable.Range(1, 2 * poles).Select(i => i.ToString()).ToArray();
            string[] expectedDc = { "1", "2" };
            if (customPins)
            {
                expectedAc = Enumerable.Range(1, poles).SelectMany(i => new[] { "L" + i, "T" + i }).ToArray();
                expectedDc = new[] { "IN+", "OUT+" };
                c.AcBreakerPins = expectedAc; c.DcBreakerPins = expectedDc;
            }
            var page = new Page();
            var result = EplanSchematicDsl.AddPower24VComb(page, c);
            Check(result.Terminals.Count == 8 && result.Interruptions.Count == poles + 1 + 6, "outlet counts");
            var breakers = result.Functions.Where(f => f.Symbol == "breaker").ToList();
            var ac = breakers.Single(f => f.Name == "Q1"); var dc = breakers.Single(f => f.Name == "Q2");
            CheckBreakerPinNumbers(ac, expectedAc);
            CheckBreakerPinNumbers(dc, expectedDc);
            var dcp = result.Functions.Where(f => f.Symbol == "DCP").ToArray();
            Check(dcp.Length == poles + 3 && dcp.All(f => f.LocalPlacements &&
                  f.PropertyPlacements.Where(p => p.IsVisible).Select(p => p.DisplayedProperty.AsInt)
                    .SequenceEqual(new[] { 20022 })), "supply pin repeats device labels");
            var acPoles = ac.Pins.Where(pin => pin.Direction == PinBase.Directions.Up)
                                 .Select(pin => ac.Location.X + pin.Location.X).OrderBy(x => x).ToArray();
            var earth = result.Ports["supply:PE"];
            var earthSource = result.Interruptions.Single(p => p.Name == c.EarthNetwork);
            Check(earthSource.Location.X == earth.X && earthSource.Location.Y > earth.Y, "open PE feed");
            Check(!acPoles.Contains(earth.X) && dc.Location.X + dc.Pins[0].Location.X != earth.X, "switched PE");
            Check(page.Placed.Single(s => s.Symbol == "CDPNG" && s.Name == "PE").Color == "GNYE", "PE color");
            Check(acPoles.Length == poles && acPoles.Distinct().Count() == poles, "separate AC poles");
            for (int i = 0; i < poles; i++)
            {
                var phase = result.Interruptions.Single(p => p.Name == c.AcNetworks[i]);
                var top = ac.Pins.Single(pin => pin.Direction == PinBase.Directions.Up && ac.Location.X + pin.Location.X == acPoles[i]);
                var marker = page.Placed.Single(s => s.Symbol == "CDPNG" && s.Name == c.AcNetworks[i]);
                Check(phase.Location.X == acPoles[i] && result.Ports["supply:" + c.AcSupplyPins[i]].X == acPoles[i] &&
                      phase.Location.Y - (ac.Location.Y + top.Location.Y) >= 12 &&
                      phase.Location.Y > marker.Location.Y && marker.Location.Y > ac.Location.Y + top.Location.Y &&
                      marker.Location.X == acPoles[i], "AC pole or wire marker left its own conductor");
                if (i > 0)
                    Check(result.Interruptions.Single(p => p.Name == c.AcNetworks[i - 1]).Location.Y - phase.Location.Y == 8,
                          "adjacent phase interruption references overlap");
            }

            double negativeX = result.Ports["supply:V-"].X, positiveX = result.Ports["supply:V+"].X;
            Check(negativeX < positiveX && dc.Location.X + dc.Pins[0].Location.X == positiveX, "positive protection");
            var joints = page.Placed.Where(s => s.Symbol == "TOUL" || s.Symbol == "TOUR" || s.Symbol == "TLRU" || s.Symbol == "CO").ToList();
            Check(joints.Count == 8 && joints.Select(j => j.Location.Y).Distinct().Count() == 1, "two combs on a rail");
            var ps = result.Functions.Single(f => f.Symbol == "module");
            Check(ac.CaptionAnchor.Value.X < acPoles.Min() && ps.CaptionAnchor.Value.X < ps.Location.X &&
                  dc.CaptionAnchor.Value.X < negativeX, "device tags or parts cross a vertical feed");
            var numbers = page.Placed.Where(s => s.Symbol == "CDPNG").ToArray();
            Check(numbers.Length == poles + 1 + 2 + 6, "unexpected duplicate or disconnected wire designation");
            foreach (bool negative in new[] { true, false })
            {
                string rail = (negative ? "0V" : "24V") + c.Group.ToString("00");
                var feedNumber = numbers.Single(s => s.Name == rail);
                double sourceY = negative ? result.Ports["supply:V-"].Y : dc.Location.Y +
                    dc.Pins.Single(pin => pin.Direction == PinBase.Directions.Down).Location.Y;
                Check(feedNumber.Location.X == (negative ? negativeX : positiveX) &&
                      sourceY > feedNumber.Location.Y && feedNumber.Location.Y > joints[0].Location.Y &&
                      feedNumber.Color == (negative ? "BU" : "RD"), "wrong group designation on the physical comb feed");
                for (int i = 0; i < c.Branches.Length; i++)
                {
                    var b = c.Branches[i];
                    string number = rail + b.Number.ToString("00");
                    PointD port = result.Ports[number];
                    double feedX = negative ? negativeX : positiveX;
                    Check(i == 0 ? port.X == feedX : (negative ? port.X < feedX : port.X > feedX), "crossed DC rail");
                    var joint = joints.Single(s => s.Location.X == port.X);
                    string symbol = i == 0 ? (negative ? "TOUL" : "TOUR") : i == c.Branches.Length - 1 ? "CO" : "TLRU";
                    int variant = symbol == "CO" && !negative ? 3 : 0;
                    Check(joint.Symbol == symbol && joint.Variant == variant, "incorrect tee or corner opening");
                    var wire = numbers.SingleOrDefault(s => s.Name == number);
                    var terminal = result.Terminals.Single(t => t.Name == "X1:" + (negative ? b.ReturnTerminal : b.PositiveTerminal));
                    Check(terminal.Location.X + terminal.Pins[0].Location.X == port.X &&
                          terminal.Location.Y + terminal.Pins[0].Location.Y == port.Y, "wrong outgoing terminal pin");
                    Check(terminal.PropertyPlacements.Where(p => p.IsVisible)
                          .All(p => p.DisplayedProperty.AsInt != 20011 && p.DisplayedProperty.AsInt != 20031) &&
                          terminal.PropertyPlacements.Any(p => p.IsVisible && p.DisplayedProperty.AsInt == 20022),
                          "duplicate terminal description or hidden pin designation");
                    var exit = result.Interruptions.SingleOrDefault(p => p.Name == number);
                    if (b.Spare) Check(exit == null && wire == null && terminal.Description == "备用", "energized spare outlet");
                    else
                    {
                        Check(exit != null && exit.Symbol == "down" && exit.Location.X == port.X &&
                              exit.IsStarSource == (!negative && i == 1), "active destination or cross reference");
                        Check(wire != null && port.Y > wire.Location.Y && wire.Location.Y > exit.Location.Y &&
                              wire.Location.X == port.X && wire.Color == (negative ? "BU" : "RD"),
                              "wire designation must be on the dedicated terminal-to-exit connection");
                    }
                    Check(page.Placed.Count(s => s.Symbol == "text" && s.Name == terminal.Description &&
                          s.Location.X > port.X && s.Location.X < port.X + c.GridMm && s.Rotation == Math.PI / 2) == 1,
                          "vertical destination label");
                }
            }
        }

        static void RejectBeforePlacement(Action<EplanSchematicDsl.Power24VCombConfig> change)
        {
            var c = Config(3); change(c);
            var page = new Page();
            try { EplanSchematicDsl.AddPower24VComb(page, c); }
            catch (ArgumentException) { Check(page.Placed.Count == 0, "invalid specification created objects"); return; }
            throw new Exception("Invalid power comb accepted.");
        }

        static void Run()
        {
            Exercise(2, false); Exercise(3, false); Exercise(2, true); Exercise(3, true);
            EplanSchematicDsl.SmokeMotorDisplay();
            RejectBeforePlacement(c => c.TopRight = new PointD(60, 188));
            RejectBeforePlacement(c => c.TopRight = new PointD(300, 90));
            RejectBeforePlacement(c => c.AcNetworks[2] = c.AcNetworks[0]);
            RejectBeforePlacement(c => c.AcSupplyPins[2] = c.AcSupplyPins[0]);
            RejectBeforePlacement(c => c.AcNetworks[2] = "PE");
            RejectBeforePlacement(c => c.AcBreakerPins = new[] { "1", "2", "3", "4" });
            RejectBeforePlacement(c => c.AcBreakerPins = new[] { "a", "b", "c", "d", "e", "A" });
            RejectBeforePlacement(c => c.AcBreakerPins = new[] { "1", "2", "3", "4", "PE", "6" });
            RejectBeforePlacement(c => c.DcBreakerPins = new[] { "1", "GN/YE" });
            RejectBeforePlacement(c => c.DcBreakerPins = new[] { "1", "1 " });
        }

        public static int Main()
        {
            try { Run(); return 0; }
            catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
        }
    }
}
