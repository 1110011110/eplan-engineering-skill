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
            new PropertyPlacement(20010), new PropertyPlacement(20011), new PropertyPlacement(20022)
        };
        public bool LocalPlacements;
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

    public static partial class EplanSchematicDsl
    {
        public enum TeeStem { Down, Right, Up, Left }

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
                Branches = Enumerable.Range(1, 3).Select(i => new EplanSchematicDsl.PowerCombBranch {
                    Number = i, ReturnTerminal = (i * 2 - 1).ToString(), PositiveTerminal = (i * 2).ToString(),
                    Destination = "load " + i, Spare = i == 3, PositiveTargets = i == 2 ? 2 : 1 }).ToArray()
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
            Check(result.Terminals.Count == 6 && result.Interruptions.Count == poles + 1 + 4, "outlet counts");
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
                Check(result.Interruptions.Single(p => p.Name == c.AcNetworks[i]).Location.X == acPoles[i] &&
                      result.Ports["supply:" + c.AcSupplyPins[i]].X == acPoles[i], "AC pole crosses its neighbor");
            }

            double negativeX = result.Ports["supply:V-"].X, positiveX = result.Ports["supply:V+"].X;
            Check(negativeX < positiveX && dc.Location.X + dc.Pins[0].Location.X == positiveX, "positive protection");
            var joints = page.Placed.Where(s => s.Symbol == "TOUR" || s.Symbol == "TLRU" || s.Symbol == "CO").ToList();
            Check(joints.Count == 6 && joints.Select(j => j.Location.Y).Distinct().Count() == 1, "two combs on a rail");
            foreach (bool negative in new[] { true, false })
            {
                for (int i = 0; i < c.Branches.Length; i++)
                {
                    var b = c.Branches[i];
                    string number = (negative ? "0V01" : "24V01") + b.Number.ToString("00");
                    PointD port = result.Ports[number];
                    double feedX = negative ? negativeX : positiveX;
                    Check(i == 0 ? port.X == feedX : (negative ? port.X < feedX : port.X > feedX), "crossed DC rail");
                    var joint = joints.Single(s => s.Location.X == port.X);
                    string symbol = i == 0 ? "TOUR" : i == 1 ? "TLRU" : "CO";
                    int variant = i == 0 ? (negative ? 2 : 0) : i == 1 ? 0 : (negative ? 0 : 3);
                    Check(joint.Symbol == symbol && joint.Variant == variant, "incorrect tee or corner opening");
                    var wire = page.Placed.Single(s => s.Symbol == "CDPNG" && s.Name == number);
                    var terminal = result.Terminals.Single(t => t.Name == "X1:" + (negative ? b.ReturnTerminal : b.PositiveTerminal));
                    Check(terminal.Location.X + terminal.Pins[0].Location.X == port.X &&
                          joint.Location.Y > wire.Location.Y && wire.Location.Y > port.Y && wire.Location.X == port.X &&
                          wire.Color == (negative ? "BU" : "RD"), "terminal, label or wire-number alignment");
                    var exit = result.Interruptions.SingleOrDefault(p => p.Name == number);
                    if (b.Spare) Check(exit == null, "spare terminal has an outgoing feed");
                    else Check(exit != null && exit.Symbol == "down" && exit.Location.X == port.X && exit.Location.Y < port.Y &&
                               exit.IsStarSource == (!negative && i == 1), "active destination or cross reference");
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
