using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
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
                @"(?:^|[^A-Z])(?:(?:PEN|PE|GN[ /-]?YE|YE[ /-]?GN)(?:[0-9]*$|(?:_|-)[0-9]+$|(?=[/\s,;:)\]]|$)))|黄绿|绿黄|⏚",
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

        public enum PowerCombLayoutStyle
        {
            R05Industrial = 0,
            ClassicMirror = 1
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
            public PowerCombLayoutStyle LayoutStyle = PowerCombLayoutStyle.R05Industrial;
            public string AcBreakerTag, SupplyTag, DcBreakerTag, StripTag;
            public string AcBreakerPart, SupplyPart, DcBreakerPart;
            public string SupplyMacroPath;
            public int SupplyMacroVariant = 0;
            public string[] AcNetworks, AcSupplyPins;
            // For each physical pole from left to right: input, output. Defaults to 1/2, 3/4, ...
            public string[] AcBreakerPins, DcBreakerPins;
            public string EarthNetwork, EarthPin, ReturnPin, PositivePin;
            public bool ClassII;
            public string PinEvidence, Note;
            public string WireCrossSection = "1.5mm²";
            public string[] NoteLines;
            public string ReturnGroupCaption;
            public string PositiveGroupCaption;
            public string ReturnColor = "BU", PositiveColor = "BU";
            public bool AllowZeroSpareBranches;
            public string InputBlockLabel = "TB1";
            public string OutputBlockLabel = "TB2";
            public string NetPrefix;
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
            if (!Enum.IsDefined(typeof(PowerCombLayoutStyle), config.LayoutStyle))
                throw new ArgumentOutOfRangeException("LayoutStyle");
            var deviceTags = new List<string> { config.AcBreakerTag, config.SupplyTag, config.StripTag };
            if (!String.IsNullOrWhiteSpace(config.DcBreakerTag))
                deviceTags.Add(config.DcBreakerTag);
            BlockDistinct(deviceTags.ToArray());
            bool hasNoteLines = config.NoteLines != null && config.NoteLines.Any(line => !String.IsNullOrWhiteSpace(line));
            if (hasNoteLines)
                BlockNames(config.PinEvidence, config.ReturnColor, config.PositiveColor);
            else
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
                (!config.AllowZeroSpareBranches && !branches.Any(b => b.Spare)) || !branches.Any(b => !b.Spare) ||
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

        private static Function PlacePowerSupplyModuleBox(Page page, Power24VCombConfig config,
            PointD bottomLeft, PointD topRight)
        {
            var supply = AddDeviceBox(page, config.SupplyTag, bottomLeft, topRight, "AC / 24 V DC", config.SupplyPart);
            if (String.IsNullOrWhiteSpace(config.SupplyPart)) MarkPending(supply, "AC / 24 V DC", new PointD(2, -3));
            return supply;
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

        private static string FormatPowerWireCrossSection(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return "1.5mm²";
            string trimmed = raw.Trim();
            if (trimmed.IndexOf("mm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                trimmed.IndexOf("AWG", StringComparison.OrdinalIgnoreCase) >= 0)
                return trimmed;
            return trimmed + "mm²";
        }

        private static string ResolvePowerMacroFilePath(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            try
            {
                string expanded = PathMap.SubstitutePath(raw.Trim());
                if (String.IsNullOrWhiteSpace(expanded)) return null;
                if (!Path.IsPathRooted(expanded))
                {
                    string root = PathMap.SubstitutePath("$(MD_MACROS)");
                    if (!String.IsNullOrWhiteSpace(root))
                        expanded = Path.Combine(root, expanded);
                }
                return Path.GetFullPath(expanded);
            }
            catch (BaseException) { return null; }
            catch (ArgumentException) { return null; }
            catch (IOException) { return null; }
        }

        private static string[] CollectPowerSupplyMacroCandidates(Project project, Power24VCombConfig config)
        {
            var candidates = new List<string>();
            Action<string> addCandidate = delegate(string raw)
            {
                if (String.IsNullOrWhiteSpace(raw)) return;
                string resolved = ResolvePowerMacroFilePath(raw);
                if (!String.IsNullOrWhiteSpace(resolved) && File.Exists(resolved) &&
                    !candidates.Contains(resolved, StringComparer.OrdinalIgnoreCase))
                    candidates.Add(resolved);
            };

            addCandidate(config.SupplyMacroPath);

            if (project != null && !String.IsNullOrWhiteSpace(config.SupplyPart))
            {
                var article = EplanProjectCli.SafeProjectArticles(project).FirstOrDefault(a =>
                    a != null && a.IsValid &&
                    String.Equals(a.PartNr, config.SupplyPart, StringComparison.OrdinalIgnoreCase));
                if (article != null)
                {
                    try { addCandidate(article.Properties.ARTICLE_MACRO.IsEmpty ? null : (string)article.Properties.ARTICLE_MACRO); }
                    catch (BaseException) { }
                    try { addCandidate(article.Properties.ARTICLE_GROUPSYMBOLMACRO.IsEmpty ? null : (string)article.Properties.ARTICLE_GROUPSYMBOLMACRO); }
                    catch (BaseException) { }
                }
            }
            return candidates.ToArray();
        }

        private static string CleanPowerMultiLangText(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim();
            int semi = s.IndexOf(';');
            if (semi > 0) s = s.Substring(0, semi).Trim();
            int at = s.IndexOf('@');
            if (at >= 0 && at <= 8) s = s.Substring(at + 1).Trim();
            return s;
        }

        private static string ReadPowerPinDescription(Function fn, int pinIndex)
        {
            try
            {
                var prop = fn.Properties.FUNC_CONNECTIONDESCRIPTION[pinIndex + 1];
                if (!prop.IsEmpty)
                {
                    try
                    {
                        var ml = prop.ToMultiLangString();
                        string[] langs =
                        {
                            ml.GetStringToDisplay(ISOCode.Language.L___),
                            ml.GetStringToDisplay(ISOCode.Language.L_en_US),
                            ml.GetStringToDisplay(ISOCode.Language.L_zh_CN)
                        };
                        foreach (string candidate in langs)
                        {
                            string cleaned = CleanPowerMultiLangText(candidate);
                            if (cleaned.Length > 0) return cleaned;
                        }
                    }
                    catch (BaseException) { }
                    string fallback = CleanPowerMultiLangText(Convert.ToString((object)prop, CultureInfo.InvariantCulture));
                    if (fallback.Length > 0) return fallback;
                }
            }
            catch (BaseException) { }
            return "";
        }

        private static string ReadPowerPinName(Function fn, int pinIndex)
        {
            try
            {
                string direct = fn.Pins[pinIndex].Name;
                if (!String.IsNullOrWhiteSpace(direct)) return direct.Trim();
            }
            catch (BaseException) { }
            try
            {
                var prop = fn.Properties.FUNC_CONNECTIONDESIGNATION[pinIndex + 1];
                if (!prop.IsEmpty)
                {
                    string val = CleanPowerMultiLangText(Convert.ToString((object)prop, CultureInfo.InvariantCulture));
                    if (!String.IsNullOrWhiteSpace(val)) return val;
                }
            }
            catch (BaseException) { }
            return "";
        }

        private static bool PowerPinAliasMatches(string actual, string requested, bool isEarth, bool isReturn, bool isPositive,
            bool threePhase = false)
        {
            if (String.IsNullOrWhiteSpace(actual) || String.IsNullOrWhiteSpace(requested)) return false;
            if (String.Equals(actual.Trim(), requested.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            string a = actual.Trim().ToUpperInvariant();
            string r = requested.Trim().ToUpperInvariant();
            if (isEarth)
                return a == "PE" || a == "FG" || a == "GND" || a == "EARTH" || a == "PE1" || a == "PE2" ||
                    a == "G" || a == "FE" || a == "SL" || a == "⏚" || a.Contains("EARTH");
            if (isReturn)
                return a == "-V" || a == "V-" || a == "-" || a == "0V" || a == "0VDC" || a == "M" ||
                    a == "M1" || a == "M2" || a == "L-" || a == "L-1" || a == "L-2" || a == "-24V" ||
                    a == "24V-" || a == "DC-" || a == "DC24V-" || a == "OUT-" || a == "OUTPUT-" ||
                    a == "-V1" || a == "-V2" || a == "V-1" || a == "V-2" || a == "(-)" ||
                    a.EndsWith("(-)", StringComparison.Ordinal);
            if (isPositive)
                return a == "+V" || a == "V+" || a == "+" || a == "24V" || a == "+24V" || a == "24V+" ||
                    a == "24VDC" || a == "+24VDC" || a == "L+" || a == "L+1" || a == "L+2" ||
                    a == "DC+" || a == "DC24V+" || a == "OUT+" || a == "OUTPUT+" ||
                    a == "+V1" || a == "+V2" || a == "V+1" || a == "V+2" || a == "(+)" ||
                    a.EndsWith("(+)", StringComparison.Ordinal);
            if (r == "L" || r == "L1" || r == "AC/L" || r == "R")
                return a == "L" || a == "L1" || a == "AC/L" || a == "L(AC)" || a == "L(+)" || a == "AC1" || a == "R" || a == "L1/R";
            if (threePhase)
            {
                if (r == "L2" || r == "S")
                    return a == "L2" || a == "AC2" || a == "S" || a == "L2/S";
                if (r == "L3" || r == "T")
                    return a == "L3" || a == "T" || a == "AC3" || a == "L3/T";
                if (r == "N" || r == "AC/N")
                    return a == "N" || a == "AC/N" || a == "N(AC)" || a == "N(-)";
                return false;
            }
            if (r == "N" || r == "L2" || r == "AC/N" || r == "S")
                return a == "N" || a == "L2" || a == "AC/N" || a == "N(AC)" || a == "N(-)" || a == "AC2" || a == "S";
            if (r == "L3" || r == "T")
                return a == "L3" || a == "T" || a == "AC3";
            return false;
        }

        private static bool TryMapPowerPinPools(List<Tuple<string, string, PointD, PinBase.Directions>> allPins,
            List<int> acPool, List<int> dcPool, Power24VCombConfig config, bool threePhase,
            out PointD[] acPoints, out PinBase.Directions[] acDirs,
            out PointD earthPoint, out PinBase.Directions earthDir, out bool hasEarthFound,
            out PointD returnPoint, out PinBase.Directions returnDir,
            out PointD positivePoint, out PinBase.Directions positiveDir)
        {
            acPoints = new PointD[config.AcSupplyPins.Length];
            acDirs = new PinBase.Directions[config.AcSupplyPins.Length];
            earthPoint = new PointD(0, 0);
            earthDir = PinBase.Directions.Up;
            hasEarthFound = false;
            returnPoint = new PointD(0, 0);
            returnDir = PinBase.Directions.Down;
            positivePoint = new PointD(0, 0);
            positiveDir = PinBase.Directions.Down;

            if (acPool == null || dcPool == null || acPool.Count == 0 || dcPool.Count < 2)
                return false;

            var used = new HashSet<int>();
            Func<List<int>, string, bool, bool, bool, bool, int> claim = delegate(
                List<int> pool, string req, bool isEarth, bool isRet, bool isPos, bool preferLast)
            {
                var orderedPool = preferLast ? pool.AsEnumerable().Reverse().ToList() : pool;
                for (int pass = 0; pass < 4; pass++)
                {
                    foreach (int idx in orderedPool)
                    {
                        if (used.Contains(idx)) continue;
                        var item = allPins[idx];
                        bool matched;
                        if (pass == 0) matched = String.Equals(item.Item2, req, StringComparison.OrdinalIgnoreCase);
                        else if (pass == 1) matched = String.Equals(item.Item1, req, StringComparison.OrdinalIgnoreCase);
                        else if (pass == 2) matched = PowerPinAliasMatches(item.Item2, req, isEarth, isRet, isPos, threePhase);
                        else matched = PowerPinAliasMatches(item.Item1, req, isEarth, isRet, isPos, threePhase);
                        if (matched)
                        {
                            used.Add(idx);
                            return idx;
                        }
                    }
                }
                return -1;
            };

            bool needEarth = !String.IsNullOrWhiteSpace(config.EarthPin);
            if (needEarth)
            {
                int idx = claim(acPool, config.EarthPin, true, false, false, false);
                if (idx < 0) return false;
                earthPoint = allPins[idx].Item3;
                earthDir = allPins[idx].Item4;
                hasEarthFound = true;
            }
            for (int i = 0; i < config.AcSupplyPins.Length; i++)
            {
                int idx = claim(acPool, config.AcSupplyPins[i], false, false, false, false);
                if (idx < 0) return false;
                acPoints[i] = allPins[idx].Item3;
                acDirs[i] = allPins[idx].Item4;
            }
            int retIdx = claim(dcPool, config.ReturnPin, false, true, false, false);
            int posIdx = claim(dcPool, config.PositivePin, false, false, true, true);
            if (retIdx < 0 || posIdx < 0) return false;
            returnPoint = allPins[retIdx].Item3;
            returnDir = allPins[retIdx].Item4;
            positivePoint = allPins[posIdx].Item3;
            positiveDir = allPins[posIdx].Item4;
            return true;
        }

        private static bool MapPowerMacroPins(Function[] addedFunctions, Power24VCombConfig config,
            out PointD[] acPoints, out PinBase.Directions[] acDirs,
            out PointD earthPoint, out PinBase.Directions earthDir, out bool hasEarthFound,
            out PointD returnPoint, out PinBase.Directions returnDir,
            out PointD positivePoint, out PinBase.Directions positiveDir,
            out double minX, out double maxX, out double minY, out double maxY,
            out double pinMinY, out double pinMaxY, out string diagnostics)
        {
            acPoints = new PointD[config.AcSupplyPins.Length];
            acDirs = new PinBase.Directions[config.AcSupplyPins.Length];
            earthPoint = new PointD(0, 0);
            earthDir = PinBase.Directions.Up;
            hasEarthFound = false;
            returnPoint = new PointD(0, 0);
            returnDir = PinBase.Directions.Down;
            positivePoint = new PointD(0, 0);
            positiveDir = PinBase.Directions.Down;
            minX = Double.MaxValue; maxX = Double.MinValue;
            minY = Double.MaxValue; maxY = Double.MinValue;
            pinMinY = Double.MaxValue; pinMaxY = Double.MinValue;
            diagnostics = "";

            // Item1=Designation(A185), Item2=Description(A186), Item3=Point, Item4=Direction
            var allPins = new List<Tuple<string, string, PointD, PinBase.Directions>>();
            foreach (var fn in addedFunctions)
            {
                if (fn == null || !fn.IsValid || fn is ConnectionDefinitionPoint) continue;
                try
                {
                    var bb = fn.GetBoundingBox();
                    if (bb != null && bb.Length >= 2)
                    {
                        minX = Math.Min(minX, Math.Min(bb[0].X, bb[1].X));
                        maxX = Math.Max(maxX, Math.Max(bb[0].X, bb[1].X));
                        minY = Math.Min(minY, Math.Min(bb[0].Y, bb[1].Y));
                        maxY = Math.Max(maxY, Math.Max(bb[0].Y, bb[1].Y));
                    }
                }
                catch (BaseException) { }
                if (fn.Pins == null) continue;
                for (int i = 0; i < fn.Pins.Length; i++)
                {
                    PointD abs = BlockPin(fn, i);
                    string desig = ReadPowerPinName(fn, i);
                    string desc = ReadPowerPinDescription(fn, i);
                    allPins.Add(Tuple.Create(desig, desc, abs, fn.Pins[i].Direction));
                    minX = Math.Min(minX, abs.X); maxX = Math.Max(maxX, abs.X);
                    minY = Math.Min(minY, abs.Y); maxY = Math.Max(maxY, abs.Y);
                    pinMinY = Math.Min(pinMinY, abs.Y); pinMaxY = Math.Max(pinMaxY, abs.Y);
                }
            }
            if (allPins.Count < config.AcSupplyPins.Length + 2 || minX >= maxX || minY >= maxY)
            {
                diagnostics = "insufficient pins (" + allPins.Count + ")";
                return false;
            }

            // Sort pins left-to-right then top-to-bottom so leftmost return (-V) and rightmost positive (+V) pick clean non-crossing legs.
            allPins.Sort(delegate(Tuple<string, string, PointD, PinBase.Directions> a, Tuple<string, string, PointD, PinBase.Directions> b)
            {
                int cmp = a.Item3.X.CompareTo(b.Item3.X);
                return cmp != 0 ? cmp : b.Item3.Y.CompareTo(a.Item3.Y);
            });

            var topIndices = new List<int>();
            var botIndices = new List<int>();
            var leftIndices = new List<int>();
            var rightIndices = new List<int>();
            var allIndices = new List<int>();
            for (int i = 0; i < allPins.Count; i++)
            {
                allIndices.Add(i);
                var dir = allPins[i].Item4;
                if (dir == PinBase.Directions.Up) topIndices.Add(i);
                else if (dir == PinBase.Directions.Down) botIndices.Add(i);
                else if (dir == PinBase.Directions.Left) leftIndices.Add(i);
                else if (dir == PinBase.Directions.Right) rightIndices.Add(i);
            }
            diagnostics = "top=[" + String.Join(", ", topIndices.Select(i => allPins[i].Item1 + "(" + allPins[i].Item2 + ")").ToArray()) +
                "], bottom=[" + String.Join(", ", botIndices.Select(i => allPins[i].Item1 + "(" + allPins[i].Item2 + ")").ToArray()) +
                "], left=[" + String.Join(", ", leftIndices.Select(i => allPins[i].Item1 + "(" + allPins[i].Item2 + ")").ToArray()) +
                "], right=[" + String.Join(", ", rightIndices.Select(i => allPins[i].Item1 + "(" + allPins[i].Item2 + ")").ToArray()) + "]";

            bool threePhase = config.AcNetworks != null && config.AcNetworks.Length == 3;
            // Priority order: (1) AC-top/DC-bottom (R05/MeanWell), (2) AC-bottom/DC-top (SITOP/QUINT4/CliQ),
            // (3) AC-left/DC-right (side-pin PSU), (4) general mixed-edge fallback across all pins.
            // Blind numeric 4-pin polarity fallback is intentionally prohibited to prevent reversing SITOP polarity.
            var attempts = new List<Tuple<List<int>, List<int>>>
            {
                Tuple.Create(topIndices, botIndices),
                Tuple.Create(botIndices, topIndices),
                Tuple.Create(leftIndices, rightIndices),
                Tuple.Create(allIndices, allIndices)
            };
            foreach (var attempt in attempts)
            {
                if (TryMapPowerPinPools(allPins, attempt.Item1, attempt.Item2, config, threePhase,
                    out acPoints, out acDirs, out earthPoint, out earthDir, out hasEarthFound,
                    out returnPoint, out returnDir, out positivePoint, out positiveDir))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TryPlacePowerSupplyVendorMacro(Page page, CircuitBlockResult result, Power24VCombConfig config,
            double targetCenterX, double targetCenterY, double minAllowedLeft, double maxAllowedRight,
            double maxTopPinY, double minBottomPinY, double minAdaptBottomY, double maxAdaptTopY, double grid,
            out PointD[] acPoints, out PinBase.Directions[] acDirs,
            out PointD earthPoint, out PinBase.Directions earthDir,
            out PointD returnPoint, out PinBase.Directions returnDir,
            out PointD positivePoint, out PinBase.Directions positiveDir,
            out double boxLeft, out double boxRight, out double boxBottom, out double boxTop)
        {
            acPoints = null;
            acDirs = null;
            earthPoint = new PointD(0, 0);
            earthDir = PinBase.Directions.Up;
            returnPoint = new PointD(0, 0);
            returnDir = PinBase.Directions.Down;
            positivePoint = new PointD(0, 0);
            positiveDir = PinBase.Directions.Down;
            boxLeft = boxRight = boxBottom = boxTop = 0;

            if (page == null || page.Project == null) return false;
            string explicitResolved = ResolvePowerMacroFilePath(config.SupplyMacroPath);
            bool explicitMacroExists = !String.IsNullOrWhiteSpace(explicitResolved) && File.Exists(explicitResolved);
            var candidates = CollectPowerSupplyMacroCandidates(page.Project, config);
            if (candidates.Length == 0) return false;

            var variants = new List<int>();
            if (config.SupplyMacroVariant >= 0) variants.Add(config.SupplyMacroVariant);
            for (int v = 0; v <= 15; v++)
            {
                if (!variants.Contains(v)) variants.Add(v);
            }
            string lastFailureReason = "no RT=1 variant matched";

            foreach (string macroPath in candidates)
            {
                bool isExplicit = explicitMacroExists &&
                    String.Equals(macroPath, explicitResolved, StringComparison.OrdinalIgnoreCase);
                foreach (int variant in variants)
                {
                    try
                    {
                        using (var probeMacro = new WindowMacro())
                        {
                            probeMacro.Open(macroPath, page.Project, WindowMacro.Enums.RepresentationType.MultiLine, variant, false);
                            if (probeMacro.RepresentationType != WindowMacro.Enums.RepresentationType.MultiLine)
                            {
                                lastFailureReason = "macro variant " + variant + " is not MultiLine (RT=1)";
                                continue;
                            }
                        }
                    }
                    catch (BaseException ex) { lastFailureReason = ex.Message; continue; }
                    catch (ApplicationException ex) { lastFailureReason = ex.Message; continue; }
                    catch (IOException ex) { lastFailureReason = ex.Message; continue; }

                    PointD probeOrigin = new PointD(Math.Round(targetCenterX / grid) * grid, Math.Round(targetCenterY / grid) * grid);
                    PointD finalOrigin = probeOrigin;
                    bool probeOk = false;
                    var probePage = new Page();
                    try
                    {
                        probePage.Create(page.Project, DocumentTypeManager.DocumentType.Circuit, new PagePropertyList());
                        new Insert().WindowMacro(macroPath, WindowMacro.Enums.RepresentationType.MultiLine, variant,
                            probePage, probeOrigin, Insert.MoveKind.Absolute, WindowMacro.Enums.NumerationMode.None);
                        foreach (var g in probePage.AllFirstLevelPlacements.OfType<Eplan.EplApi.DataModel.Group>().ToArray())
                        {
                            try { if (g.IsValid) g.DeepUnGroup(); }
                            catch (BaseException) { }
                        }
                        var probeFuncs = probePage.Functions.Where(f => f != null && f.IsValid).ToArray();
                        PointD[] pAc; PinBase.Directions[] pAcDirs;
                        PointD pEarth, pRet, pPos;
                        PinBase.Directions pEarthDir, pRetDir, pPosDir;
                        bool pHasEarth;
                        double pMinX, pMaxX, pMinY, pMaxY, pPinMinY, pPinMaxY;
                        string diag;
                        if (MapPowerMacroPins(probeFuncs, config,
                            out pAc, out pAcDirs, out pEarth, out pEarthDir, out pHasEarth,
                            out pRet, out pRetDir, out pPos, out pPosDir,
                            out pMinX, out pMaxX, out pMinY, out pMaxY,
                            out pPinMinY, out pPinMaxY, out diag))
                        {
                            double dx = Math.Round((targetCenterX - (pMinX + pMaxX) / 2.0) / grid) * grid;
                            double effMinLeft = minAllowedLeft;
                            double effMaxRight = maxAllowedRight;
                            if (pRetDir == PinBase.Directions.Right || pPosDir == PinBase.Directions.Right ||
                                pRetDir == PinBase.Directions.Up || pPosDir == PinBase.Directions.Up)
                            {
                                effMaxRight = Math.Min(effMaxRight, maxAllowedRight - 4 * grid);
                            }
                            if (pMinX + dx < effMinLeft)
                                dx = Math.Ceiling((effMinLeft - pMinX) / grid) * grid;
                            if (pMaxX + dx > effMaxRight)
                                dx = Math.Floor((effMaxRight - pMaxX) / grid) * grid;

                            bool acOnTop = pAcDirs.Any(d => d == PinBase.Directions.Up);
                            bool dcOnTop = pRetDir == PinBase.Directions.Up || pPosDir == PinBase.Directions.Up;
                            bool acOnBottom = pAcDirs.Any(d => d == PinBase.Directions.Down);
                            double envTop = acOnTop ? maxTopPinY : (dcOnTop ? Math.Min(maxAdaptTopY, maxTopPinY - 2 * grid) : maxAdaptTopY);
                            double envBot = acOnBottom ? Math.Max(minAdaptBottomY, minAdaptBottomY + (config.AcNetworks.Length + 1) * grid) : minAdaptBottomY;
                            double macroBot = Math.Min(pMinY, pPinMinY);
                            double macroTop = Math.Max(pMaxY, pPinMaxY);
                            double dy = Math.Round((targetCenterY - (macroBot + macroTop) / 2.0) / grid) * grid;

                            // First try preferred R05 vertical band [minBottomPinY, maxTopPinY] for zero R05 drift.
                            if (macroTop + dy > maxTopPinY)
                                dy = Math.Floor((maxTopPinY - macroTop) / grid) * grid;
                            if (macroBot + dy < minBottomPinY)
                                dy = Math.Ceiling((minBottomPinY - macroBot) / grid) * grid;

                            // If taller vendor macro exceeds preferred band, adapt smoothly into [envBot, envTop].
                            if (macroTop + dy > envTop + 0.01 || macroBot + dy < envBot - 0.01)
                            {
                                dy = Math.Floor((envTop - macroTop) / grid) * grid;
                                if (macroBot + dy < envBot)
                                    dy = Math.Ceiling((envBot - macroBot) / grid) * grid;
                            }

                            double shiftedLeft = pMinX + dx, shiftedRight = pMaxX + dx;
                            double shiftedTopPin = macroTop + dy, shiftedBotPin = macroBot + dy;
                            if (shiftedLeft >= effMinLeft - 0.01 && shiftedRight <= effMaxRight + 0.01 &&
                                shiftedTopPin <= envTop + 0.01 && shiftedBotPin >= envBot - 0.01)
                            {
                                finalOrigin = new PointD(probeOrigin.X + dx, probeOrigin.Y + dy);
                                probeOk = true;
                            }
                            else
                            {
                                lastFailureReason = "bounds check failed: X=[" + shiftedLeft.ToString("0.#", CultureInfo.InvariantCulture) + ".." +
                                    shiftedRight.ToString("0.#", CultureInfo.InvariantCulture) + "] allowed=[" + effMinLeft.ToString("0.#", CultureInfo.InvariantCulture) +
                                    ".." + effMaxRight.ToString("0.#", CultureInfo.InvariantCulture) + "], pinY=[" +
                                    shiftedBotPin.ToString("0.#", CultureInfo.InvariantCulture) + ".." + shiftedTopPin.ToString("0.#", CultureInfo.InvariantCulture) +
                                    "] allowed=[" + envBot.ToString("0.#", CultureInfo.InvariantCulture) + ".." + envTop.ToString("0.#", CultureInfo.InvariantCulture) + "]";
                            }
                        }
                        else
                        {
                            lastFailureReason = "pin mapping failed (" + diag + ")";
                        }
                    }
                    catch (BaseException ex) { probeOk = false; lastFailureReason = ex.Message; }
                    catch (InvalidOperationException ex) { probeOk = false; lastFailureReason = ex.Message; }
                    finally
                    {
                        try { if (probePage.IsValid) probePage.Remove(); }
                        catch (BaseException) { }
                    }

                    if (!probeOk) continue;

                    var priorIds = new HashSet<string>(page.AllFirstLevelPlacements
                        .Where(p => p != null && p.IsValid)
                        .Select(p => p.ObjectIdentifier.ToString()), StringComparer.Ordinal);
                    var priorFuncIds = new HashSet<string>(page.Functions
                        .Where(f => f != null && f.IsValid)
                        .Select(f => f.ObjectIdentifier.ToString()), StringComparer.Ordinal);
                    var priorIpNames = new List<Tuple<InterruptionPoint, string>>();
                    foreach (var ip in page.AllFirstLevelPlacements.OfType<InterruptionPoint>().Where(x => x != null && x.IsValid))
                        priorIpNames.Add(Tuple.Create(ip, ip.Name));
                    try
                    {
                        new Insert().WindowMacro(macroPath, WindowMacro.Enums.RepresentationType.MultiLine, variant,
                            page, finalOrigin, Insert.MoveKind.Absolute, WindowMacro.Enums.NumerationMode.None);
                        foreach (var g in page.AllFirstLevelPlacements.OfType<Eplan.EplApi.DataModel.Group>()
                            .Where(g => g.IsValid && !priorIds.Contains(g.ObjectIdentifier.ToString())).ToArray())
                        {
                            try { g.DeepUnGroup(); }
                            catch (BaseException) { }
                        }
                        foreach (var snap in priorIpNames)
                        {
                            if (snap.Item1 != null && snap.Item1.IsValid && !String.IsNullOrEmpty(snap.Item2)
                                && !String.Equals(snap.Item1.Name, snap.Item2, StringComparison.Ordinal))
                            {
                                try { snap.Item1.Name = snap.Item2; } catch (BaseException) { }
                            }
                        }
                        var addedFuncs = page.Functions
                            .Where(f => f != null && f.IsValid && !priorFuncIds.Contains(f.ObjectIdentifier.ToString()))
                            .ToArray();
                        bool hasEarthFound;
                        double rawMinY, rawMaxY, actualPinMinY, actualPinMaxY;
                        string actualDiag;
                        if (!MapPowerMacroPins(addedFuncs, config,
                            out acPoints, out acDirs, out earthPoint, out earthDir, out hasEarthFound,
                            out returnPoint, out returnDir, out positivePoint, out positiveDir,
                            out boxLeft, out boxRight, out rawMinY, out rawMaxY,
                            out actualPinMinY, out actualPinMaxY, out actualDiag))
                        {
                            lastFailureReason = "post-insert pin mapping failed (" + actualDiag + ")";
                            foreach (var p in page.AllFirstLevelPlacements
                                .Where(item => item != null && item.IsValid && !priorIds.Contains(item.ObjectIdentifier.ToString())).ToArray())
                                try { p.Remove(); } catch (BaseException) { }
                            continue;
                        }
                        boxBottom = Math.Min(rawMinY, actualPinMinY);
                        boxTop = Math.Max(rawMaxY, actualPinMaxY);

                        var mainFn = addedFuncs.FirstOrDefault(f => f is BoxedDevice)
                            ?? addedFuncs.FirstOrDefault(f => f.IsMainFunction)
                            ?? addedFuncs.FirstOrDefault();
                        if (mainFn != null)
                        {
                            mainFn.IsMainFunction = true;
                            mainFn.Name = config.SupplyTag;
                            mainFn.Properties.FUNC_TEXT = Localized("AC / 24 V DC");
                            if (!String.IsNullOrWhiteSpace(config.SupplyPart))
                            {
                                foreach (var ar in mainFn.ArticleReferences.ToArray())
                                {
                                    if (!String.Equals(ar.PartNr, config.SupplyPart, StringComparison.OrdinalIgnoreCase))
                                        try { mainFn.RemoveArticleReference(ar); } catch (BaseException) { }
                                }
                                if (!mainFn.ArticleReferences.Any(ar => String.Equals(ar.PartNr, config.SupplyPart, StringComparison.OrdinalIgnoreCase)))
                                {
                                    try { mainFn.AddArticleReference(config.SupplyPart, "1", 1); }
                                    catch (CannotAddArticleException)
                                    {
                                        mainFn.Properties.FUNC_ARTICLE_PARTNR[1] = config.SupplyPart;
                                        mainFn.Properties.FUNC_ARTICLE_VARIANT[1] = "1";
                                        mainFn.Properties.FUNC_ARTICLE_COUNT[1] = 1;
                                    }
                                }
                            }
                            ArrangeLeftLabels(mainFn, boxLeft - mainFn.Location.X - 6,
                                (boxTop + boxBottom) / 2.0 - mainFn.Location.Y + 4);
                        }
                        foreach (var child in addedFuncs)
                        {
                            if (child == null || child == mainFn || child is ConnectionDefinitionPoint) continue;
                            try
                            {
                                child.IsMainFunction = false;
                                child.VisibleName = "";
                                child.Name = config.SupplyTag;
                            }
                            catch (BaseException) { }
                        }
                        foreach (var fn in addedFuncs)
                            if (fn != null && !(fn is ConnectionDefinitionPoint)) result.Functions.Add(fn);
                        for (int i = 0; i < config.AcSupplyPins.Length; i++)
                            result.Ports["supply:" + config.AcSupplyPins[i]] = acPoints[i];
                        if (hasEarthFound && !String.IsNullOrWhiteSpace(config.EarthPin))
                            result.Ports["supply:" + config.EarthPin] = earthPoint;
                        result.Ports["supply:" + config.ReturnPin] = returnPoint;
                        result.Ports["supply:" + config.PositivePin] = positivePoint;
                        return true;
                    }
                    catch (BaseException ex)
                    {
                        lastFailureReason = ex.Message;
                        foreach (var p in page.AllFirstLevelPlacements
                            .Where(item => item != null && item.IsValid && !priorIds.Contains(item.ObjectIdentifier.ToString())).ToArray())
                            try { p.Remove(); } catch (BaseException) { }
                    }
                }
                if (isExplicit)
                {
                    throw new InvalidOperationException("Explicit SupplyMacroPath '" + macroPath +
                        "' could not be mapped or placed onto /20 power comb: " + lastFailureReason + ".");
                }
            }
            return false;
        }

        private static void DrawPowerHorizontalWire(Page page, string designation, PointD at, string color)
        {
            var cdp = AddWireNumber(page, designation, at, color);
            foreach (var placement in cdp.PropertyPlacements.Where(p => p.IsVisible && p.DisplayedProperty.AsInt == 31011))
            {
                placement.Location = new PointD(0, 0.8);
                placement.Justification = G.TextBase.JustificationType.BottomCenter;
            }
        }

        private static void DrawPowerSlashMarker(Page page, double x, double slashY, string color, string crossSection)
        {
            var slash = new G.Line();
            slash.Create(page, new PointD(x - 1.4, slashY + 1.4), new PointD(x + 1.4, slashY - 1.4));
            var colLabel = AddZoneLabel(page, color, new PointD(x + 2.0, slashY + 0.4), 1.45);
            colLabel.Justification = G.TextBase.JustificationType.BottomLeft;
            var specLabel = AddZoneLabel(page, crossSection, new PointD(x + 2.0, slashY - 1.8), 1.35);
            specLabel.Justification = G.TextBase.JustificationType.BottomLeft;
        }

        private static void DrawPowerFeedElbow(Page page, PointD start, double elbowY, double targetX,
            string wireDesignation, string color)
        {
            const double tol = 0.001;
            if (Math.Abs(targetX - start.X) <= tol)
            {
                AddWireNumber(page, wireDesignation, new PointD(start.X, (start.Y + elbowY) / 2.0), color);
                return;
            }
            bool goRight = targetX > start.X;
            AddCorner(page, new PointD(start.X, elbowY), goRight, true);
            AddCorner(page, new PointD(targetX, elbowY), !goRight, false);
            DrawPowerHorizontalWire(page, wireDesignation, new PointD((start.X + targetX) / 2.0, elbowY), color);
        }

        /// <summary>Draw a protected AC input and dual DC distribution combs in the measured area.</summary>
        public static CircuitBlockResult AddPower24VComb(Page page, Power24VCombConfig config)
        {
            if (page == null || config == null) throw new ArgumentNullException(page == null ? "page" : "config");
            CheckPowerComb(config);
            if (config.LayoutStyle == PowerCombLayoutStyle.ClassicMirror)
                return AddPower24VCombClassic(page, config);
            return AddPower24VCombR05(page, config);
        }

        private static CircuitBlockResult AddPower24VCombR05(Page page, Power24VCombConfig config)
        {
            double grid = config.GridMm;
            double left = Math.Ceiling(config.BottomLeft.X / grid) * grid;
            double right = Math.Floor(config.TopRight.X / grid) * grid;
            double top = Math.Floor(config.TopRight.Y / grid) * grid;
            double bottom = Math.Ceiling(config.BottomLeft.Y / grid) * grid;
            double height = top - bottom;
            if (height < 39 * grid) throw new ArgumentException("Increase the available height or split the page.");

            int count = config.Branches.Length;
            int poles = config.AcNetworks.Length;
            bool hasEarth = !String.IsNullOrWhiteSpace(config.EarthPin);
            bool hasDcBreaker = !String.IsNullOrWhiteSpace(config.DcBreakerTag);

            // Compute dual left-to-right sequential comb columns centered symmetrically on pageCenterX.
            double pageCenterX = (left + right) / 2.0;
            double combLeft = left + 5 * grid;
            double combRight = right - 5 * grid;
            double usableW = combRight - combLeft;
            if (usableW < 24 * grid)
                throw new ArgumentException("The measured native power supply layout needs more width; split the page.");

            double centerGap = usableW >= 60 * grid ? (count <= 4 ? 10 * grid : 8 * grid)
                : (usableW >= 44 * grid ? 6 * grid : 4 * grid);
            double maxPitch = count <= 4 ? 8 * grid : 7 * grid;
            double pitch = 0;
            if (count > 1)
            {
                double rawPitch = (usableW - centerGap) / (2 * (count - 1));
                pitch = Math.Min(maxPitch, Math.Floor(rawPitch / grid + 1e-9) * grid);
                if (pitch < 3 * grid)
                {
                    centerGap = 4 * grid;
                    rawPitch = (usableW - centerGap) / (2 * (count - 1));
                    pitch = Math.Min(maxPitch, Math.Floor(rawPitch / grid + 1e-9) * grid);
                }
                if (pitch < 3 * grid)
                    throw new ArgumentException("The measured native power supply layout needs more width; split the page.");
            }
            double totalSpan = 2 * Math.Max(0, count - 1) * pitch + centerGap;
            double startX = Math.Round((pageCenterX - totalSpan / 2.0) / grid, MidpointRounding.AwayFromZero) * grid;
            if (startX < combLeft) startX = combLeft;
            if (startX + totalSpan > combRight)
                startX = Math.Floor((combRight - totalSpan) / grid) * grid;

            var negCols = new double[count];
            var posCols = new double[count];
            for (int i = 0; i < count; i++)
            {
                negCols[i] = startX + i * pitch;
                posCols[i] = startX + Math.Max(0, count - 1) * pitch + centerGap + i * pitch;
            }

            // Vertical band allocation matching R05 page-020 proportions while accommodating real 44mm vendor PSU macros.
            bool tallFrame = height >= 48 * grid;
            double sourceY = top - 2 * grid;
            double breakerY = top - (poles <= 2 ? 7 : 8) * grid;
            double supplyTop = top - (tallFrame ? 13 : 12) * grid;
            double supplyBottom = top - (tallFrame ? 23 : 19) * grid;
            double dcBreakerY = supplyBottom - (tallFrame ? 4 : 3) * grid;
            double elbowY = hasDcBreaker
                ? supplyBottom - (tallFrame ? 7 : 6) * grid
                : supplyBottom - (tallFrame ? 5 : 4) * grid;
            double railY = elbowY - (tallFrame ? 4 : 3) * grid;
            double terminalY = railY - 2 * grid;
            double exitY = tallFrame ? (terminalY - 8 * grid) : (bottom + 4 * grid);
            if (exitY < bottom + 4 * grid) exitY = bottom + 4 * grid;
            double slashY = Math.Round(((terminalY - 2.0) + exitY) / 2.0);

            var result = new CircuitBlockResult();

            // Center PSU + right-side blue spec notes + upper-left AC breaker symmetrically around pageCenterX.
            int topPinCount = poles + (hasEarth ? 1 : 0);
            double psuWidth = Math.Max(10 * grid, (topPinCount + 1) * 2 * grid);
            double desiredPsuLeft = Math.Round((pageCenterX - psuWidth / 2.0 - 4 * grid) / grid, MidpointRounding.AwayFromZero) * grid;
            if (desiredPsuLeft + psuWidth > right - 12 * grid)
                desiredPsuLeft = Math.Floor((right - 12 * grid - psuWidth) / grid) * grid;
            if (desiredPsuLeft < left + 16 * grid)
                desiredPsuLeft = left + 16 * grid;

            double estAcSpan = (poles - 1) * (poles == 2 ? 4 : 2) * grid;
            double acBreakerX = Math.Round((desiredPsuLeft - 12 * grid - estAcSpan) / grid, MidpointRounding.AwayFromZero) * grid;
            string acVisTag = config.AcBreakerTag;
            int acPlusIdx = acVisTag.IndexOf('+');
            if (acPlusIdx >= 0) acVisTag = acVisTag.Substring(acPlusIdx);
            double estAcLabelW = Math.Max(
                EstimateTextWidthMm(acVisTag, 1.6),
                Math.Max(EstimateTextWidthMm("AC", 1.6), EstimateTextWidthMm(config.AcBreakerPart, 1.6)));
            double minAcBreakerX = Math.Max(left + 7 * grid, Math.Ceiling((left + estAcLabelW + 10.0) / grid) * grid);
            double maxSafeAcX = Math.Floor((desiredPsuLeft - 6 * grid - estAcSpan) / grid) * grid;
            if (minAcBreakerX > maxSafeAcX) minAcBreakerX = Math.Max(left + 7 * grid, maxSafeAcX);
            if (acBreakerX < minAcBreakerX) acBreakerX = minAcBreakerX;

            var ac = AddBreaker(page, config.AcBreakerTag, new PointD(acBreakerX, breakerY), poles,
                config.AcBreakerPart, "AC", pendingArticle: String.IsNullOrWhiteSpace(config.AcBreakerPart));
            result.Functions.Add(ac);
            int[] acInputs, acOutputs;
            NamePowerBreakerPoles(ac, poles, config.AcBreakerPins, out acInputs, out acOutputs);
            foreach (var pinLabel in ac.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray())
                pinLabel.Remove();
            double acFirstInX = BlockPin(ac, acInputs[0]).X;
            double acLabelOffset = Math.Min(-4.0, Math.Max(-(acFirstInX - left - 2.0), -8.0));
            ArrangeLeftLabels(ac, acFirstInX - ac.Location.X + acLabelOffset, 4);

            double acRightX = BlockPin(ac, acOutputs[poles - 1]).X;
            double acLowestOutY = acOutputs.Select(idx => BlockPin(ac, idx).Y).Min();

            if (desiredPsuLeft <= acRightX + 4 * grid)
                desiredPsuLeft = Math.Ceiling((acRightX + 6 * grid) / grid) * grid;
            if (desiredPsuLeft + psuWidth >= right - 4 * grid)
                throw new ArgumentException("The measured native power supply layout needs more width; split the page.");

            double psuLeft = desiredPsuLeft;
            double psuRight = psuLeft + psuWidth;
            double psuBottomActual = supplyBottom;
            double psuTopActual = supplyTop;

            PointD[] acTargetPins;
            PinBase.Directions[] acTargetDirs = Enumerable.Repeat(PinBase.Directions.Up, poles).ToArray();
            PointD earthTargetPin;
            PinBase.Directions earthTargetDir = PinBase.Directions.Up;
            PointD returnPinPt;
            PinBase.Directions returnPinDir = PinBase.Directions.Down;
            PointD positivePinPt;
            PinBase.Directions positivePinDir = PinBase.Directions.Down;

            double minAdaptBottomY = bottom + (hasDcBreaker ? 19 * grid : 15 * grid);
            double maxAdaptTopY = Math.Min(top - 6 * grid, acLowestOutY - 2 * grid);
            double macroLeft, macroRight, macroBottom, macroTop;
            bool usedVendorMacro = TryPlacePowerSupplyVendorMacro(page, result, config,
                (psuLeft + psuRight) / 2.0, (supplyTop + supplyBottom) / 2.0,
                acRightX + 6 * grid, right - 12 * grid,
                acLowestOutY - (poles + 1) * grid, hasDcBreaker ? (dcBreakerY + 2 * grid) : (elbowY + 2 * grid),
                minAdaptBottomY, maxAdaptTopY, grid,
                out acTargetPins, out acTargetDirs, out earthTargetPin, out earthTargetDir,
                out returnPinPt, out returnPinDir, out positivePinPt, out positivePinDir,
                out macroLeft, out macroRight, out macroBottom, out macroTop);

            if (usedVendorMacro)
            {
                psuLeft = macroLeft;
                psuRight = macroRight;
                psuBottomActual = macroBottom;
                psuTopActual = macroTop;

                // Adapt lower vertical band coordinates smoothly when a tall or AC-bottom vendor PSU macro extends lower.
                bool acAnyBottom = acTargetDirs.Any(d => d == PinBase.Directions.Down);
                double clearBelowPsu = psuBottomActual - (acAnyBottom ? (poles + 2) * grid : 0.0);
                double requiredPsuBot = hasDcBreaker ? (dcBreakerY + 2 * grid) : (elbowY + 2 * grid);
                if (clearBelowPsu < requiredPsuBot - 0.01)
                {
                    if (hasDcBreaker)
                    {
                        dcBreakerY = Math.Floor((clearBelowPsu - 2 * grid) / grid) * grid;
                        elbowY = dcBreakerY - 3 * grid;
                    }
                    else
                    {
                        elbowY = Math.Floor((clearBelowPsu - 2 * grid) / grid) * grid;
                    }
                    railY = elbowY - 3 * grid;
                    terminalY = railY - 2 * grid;
                    exitY = Math.Max(bottom + 4 * grid, Math.Min(exitY, terminalY - 4 * grid));
                    if (terminalY - exitY < 4 * grid)
                    {
                        exitY = bottom + 4 * grid;
                        if (terminalY < exitY + 4 * grid)
                            throw new ArgumentException("The measured vendor power supply macro does not leave enough vertical space for the lower DC comb.");
                    }
                    slashY = Math.Round(((terminalY - 2.0) + exitY) / 2.0);
                }
            }
            else
            {
                var supply = PlacePowerSupplyModuleBox(page, config,
                    new PointD(psuLeft, supplyBottom), new PointD(psuRight, supplyTop));
                result.Functions.Add(supply);
                ArrangeLeftLabels(supply, psuLeft - supply.Location.X - 6,
                    (supplyTop + supplyBottom) / 2.0 - supply.Location.Y + 4);

                // R05 internal PSU box labels: optional InputBlockLabel (TB1) / Input / Output / optional OutputBlockLabel (TB2)
                double psuCenterX = (psuLeft + psuRight) / 2.0;
                double psuHeight = supplyTop - supplyBottom;
                if (!String.IsNullOrWhiteSpace(config.InputBlockLabel))
                {
                    var tb1 = AddZoneLabel(page, config.InputBlockLabel.Trim(), new PointD(psuLeft + 2.0, supplyTop - 2.0), 1.55);
                    tb1.Justification = G.TextBase.JustificationType.TopLeft;
                }
                var inp = AddZoneLabel(page, "Input", new PointD(psuCenterX, supplyTop - psuHeight * 0.28), 1.8);
                inp.Justification = G.TextBase.JustificationType.TopCenter;
                var outp = AddZoneLabel(page, "Output", new PointD(psuCenterX, supplyBottom + psuHeight * 0.34), 1.8);
                outp.Justification = G.TextBase.JustificationType.BottomCenter;
                if (!String.IsNullOrWhiteSpace(config.OutputBlockLabel))
                {
                    var tb2 = AddZoneLabel(page, config.OutputBlockLabel.Trim(), new PointD(psuLeft + 2.0, supplyBottom + 2.0), 1.55);
                    tb2.Justification = G.TextBase.JustificationType.BottomLeft;
                }

                // Top input pins: AC pins left-to-right, optional PE on rightmost top pin for zero crossings.
                acTargetPins = new PointD[poles];
                acTargetDirs = Enumerable.Repeat(PinBase.Directions.Up, poles).ToArray();
                earthTargetDir = PinBase.Directions.Up;
                returnPinDir = PinBase.Directions.Down;
                positivePinDir = PinBase.Directions.Down;
                double pinStartX = psuLeft + 2 * grid;
                for (int i = 0; i < poles; i++)
                {
                    var pt = new PointD(pinStartX + i * 2 * grid, supplyTop);
                    SupplyConnection(page, result, config.SupplyTag, config.AcSupplyPins[i], pt, true);
                    acTargetPins[i] = result.Ports["supply:" + config.AcSupplyPins[i]];
                }
                earthTargetPin = new PointD(pinStartX + poles * 2 * grid, supplyTop);
                if (hasEarth)
                {
                    SupplyConnection(page, result, config.SupplyTag, config.EarthPin, earthTargetPin, true);
                    earthTargetPin = result.Ports["supply:" + config.EarthPin];
                }

                // Bottom output pins: -V (left) and +V (right)
                var retBoundary = new PointD(psuLeft + 2 * grid, supplyBottom);
                var posBoundary = new PointD(psuRight - 2 * grid, supplyBottom);
                SupplyConnection(page, result, config.SupplyTag, config.ReturnPin, retBoundary, false);
                SupplyConnection(page, result, config.SupplyTag, config.PositivePin, posBoundary, false);
                returnPinPt = result.Ports["supply:" + config.ReturnPin];
                positivePinPt = result.Ports["supply:" + config.PositivePin];
            }

            // Route AC breaker outputs cleanly to PSU AC input pins according to actual pin edge directions.
            bool anyAcUp = acTargetDirs.Any(d => d == PinBase.Directions.Up);
            double tierAvail = acLowestOutY - psuTopActual;
            if (anyAcUp && tierAvail <= grid)
                throw new ArgumentException("The AC breaker pin pair does not fit above the power supply.");
            double tierStep = anyAcUp
                ? Math.Min(2 * grid, Math.Max(2.0, Math.Floor((tierAvail - 2.0) / (poles + 1) / grid) * grid))
                : grid;
            if (anyAcUp && tierStep < 2.0) tierStep = tierAvail / (poles + 1);
            for (int i = 0; i < poles; i++)
            {
                var brkOut = BlockPin(ac, acOutputs[i]);
                var psuIn = acTargetPins[i];
                var dir = acTargetDirs[i];
                if (dir == PinBase.Directions.Up)
                {
                    if (Math.Abs(brkOut.X - psuIn.X) > 0.001)
                    {
                        double tierY = psuTopActual + (i + 1) * tierStep;
                        if (tierY >= brkOut.Y - 0.5) tierY = psuTopActual + tierAvail * (i + 1.0) / (poles + 1.0);
                        var c1 = new PointD(brkOut.X, tierY);
                        var c2 = new PointD(psuIn.X, tierY);
                        BlockCorner(page, brkOut, c1, c2);
                        BlockCorner(page, c1, c2, psuIn);
                        DrawPowerHorizontalWire(page, config.AcNetworks[i],
                            new PointD((brkOut.X + psuIn.X) / 2.0, tierY), StandardWireColor(config.AcNetworks[i]));
                    }
                }
                else if (dir == PinBase.Directions.Left)
                {
                    var corner = new PointD(brkOut.X, psuIn.Y);
                    BlockCorner(page, brkOut, corner, psuIn);
                    DrawPowerHorizontalWire(page, config.AcNetworks[i],
                        new PointD((brkOut.X + psuIn.X) / 2.0, psuIn.Y), StandardWireColor(config.AcNetworks[i]));
                }
                else if (dir == PinBase.Directions.Down)
                {
                    // AC-bottom PSU (SITOP/QUINT4/CliQ): drop left of PSU body to staggered tier below PSU, then rise into bottom pin.
                    double tierY = Math.Floor((psuBottomActual - (poles - i) * grid) / grid) * grid;
                    var c1 = new PointD(brkOut.X, tierY);
                    var c2 = new PointD(psuIn.X, tierY);
                    BlockCorner(page, brkOut, c1, c2);
                    BlockCorner(page, c1, c2, psuIn);
                    DrawPowerHorizontalWire(page, config.AcNetworks[i],
                        new PointD((brkOut.X + psuIn.X) / 2.0, tierY), StandardWireColor(config.AcNetworks[i]));
                }
                else
                {
                    double sideX = Math.Ceiling((psuRight + (i + 2) * grid) / grid) * grid;
                    double tierY = Math.Floor((psuBottomActual - (poles - i) * grid) / grid) * grid;
                    var c1 = new PointD(brkOut.X, tierY);
                    var c2 = new PointD(sideX, tierY);
                    var c3 = new PointD(sideX, psuIn.Y);
                    BlockCorner(page, brkOut, c1, c2);
                    BlockCorner(page, c1, c2, c3);
                    BlockCorner(page, c2, c3, psuIn);
                    DrawPowerHorizontalWire(page, config.AcNetworks[i],
                        new PointD((brkOut.X + sideX) / 2.0, tierY), StandardWireColor(config.AcNetworks[i]));
                }
            }

            // Place AC incoming interruption points AFTER any WindowMacro insertion so EPLAN never mutates
            // pre-existing global "=+-..." interruption points into page-scoped "=plant+loc-..." names.
            for (int i = 0; i < poles; i++)
            {
                var input = BlockPin(ac, acInputs[i]);
                var infeed = PhaseInfeedAnchor(input, sourceY, 2 * grid, i);
                result.Interruptions.Add(AddInterruptionUp(page, config.AcNetworks[i], infeed));
                AddWireNumber(page, config.AcNetworks[i], new PointD(input.X, (infeed.Y + input.Y) / 2.0));
            }

            // Protective earth drops cleanly from top interruption to PSU PE pin without crossing AC wires.
            if (hasEarth)
            {
                if (earthTargetDir == PinBase.Directions.Up)
                {
                    result.Interruptions.Add(AddInterruptionUp(page, config.EarthNetwork, new PointD(earthTargetPin.X, sourceY)));
                    AddWireNumber(page, config.EarthNetwork, new PointD(earthTargetPin.X, (sourceY + earthTargetPin.Y) / 2.0), "GNYE");
                }
                else if (earthTargetDir == PinBase.Directions.Left)
                {
                    double peLaneX = Math.Floor((psuLeft - 2 * grid) / grid) * grid;
                    if (peLaneX <= acRightX + grid) peLaneX = Math.Ceiling((acRightX + 2 * grid) / grid) * grid;
                    var peSrc = new PointD(peLaneX, sourceY);
                    result.Interruptions.Add(AddInterruptionUp(page, config.EarthNetwork, peSrc));
                    var peCorner = new PointD(peLaneX, earthTargetPin.Y);
                    BlockCorner(page, peSrc, peCorner, earthTargetPin);
                    AddWireNumber(page, config.EarthNetwork, new PointD(peLaneX, (sourceY + earthTargetPin.Y) / 2.0), "GNYE");
                }
                else if (earthTargetDir == PinBase.Directions.Down)
                {
                    double peLaneX = Math.Floor((psuLeft - 2 * grid) / grid) * grid;
                    if (peLaneX <= acRightX + grid) peLaneX = Math.Ceiling((acRightX + 2 * grid) / grid) * grid;
                    double peTierY = Math.Floor((psuBottomActual - (poles + 1) * grid) / grid) * grid;
                    var peSrc = new PointD(peLaneX, sourceY);
                    result.Interruptions.Add(AddInterruptionUp(page, config.EarthNetwork, peSrc));
                    var c1 = new PointD(peLaneX, peTierY);
                    var c2 = new PointD(earthTargetPin.X, peTierY);
                    BlockCorner(page, peSrc, c1, c2);
                    BlockCorner(page, c1, c2, earthTargetPin);
                    AddWireNumber(page, config.EarthNetwork, new PointD(peLaneX, (sourceY + peTierY) / 2.0), "GNYE");
                }
                else
                {
                    double peLaneX = Math.Ceiling((psuRight + 2 * grid) / grid) * grid;
                    var peSrc = new PointD(peLaneX, sourceY);
                    result.Interruptions.Add(AddInterruptionUp(page, config.EarthNetwork, peSrc));
                    var peCorner = new PointD(peLaneX, earthTargetPin.Y);
                    BlockCorner(page, peSrc, peCorner, earthTargetPin);
                    AddWireNumber(page, config.EarthNetwork, new PointD(peLaneX, (sourceY + earthTargetPin.Y) / 2.0), "GNYE");
                }
            }

            string group = config.Group.ToString("00", CultureInfo.InvariantCulture);
            string negRail = "0V" + group;
            string posRail = "24V" + group;

            // Route DC outputs (support Down, Up/DC-top, Right/side-pin, and Left orientations cleanly).
            PointD retFeedStart = returnPinPt;
            PointD posFeedStart = positivePinPt;
            double dcSideRightX = psuRight;
            bool nonStandardDc = returnPinDir != PinBase.Directions.Down || positivePinDir != PinBase.Directions.Down;
            if (nonStandardDc)
            {
                double retDropX = Math.Ceiling((psuRight + 2 * grid) / grid) * grid;
                double posDropX = retDropX + 2 * grid;
                dcSideRightX = posDropX;

                if (returnPinDir == PinBase.Directions.Up)
                {
                    double retTurnY = Math.Ceiling((psuTopActual + 2 * grid) / grid) * grid;
                    var r1 = new PointD(returnPinPt.X, retTurnY);
                    var r2 = new PointD(retDropX, retTurnY);
                    BlockCorner(page, returnPinPt, r1, r2);
                    BlockCorner(page, r1, r2, new PointD(retDropX, elbowY));
                    retFeedStart = new PointD(retDropX, psuBottomActual);
                }
                else if (returnPinDir == PinBase.Directions.Right)
                {
                    var r1 = new PointD(retDropX, returnPinPt.Y);
                    BlockCorner(page, returnPinPt, r1, new PointD(retDropX, elbowY));
                    retFeedStart = new PointD(retDropX, returnPinPt.Y);
                }
                else if (returnPinDir == PinBase.Directions.Left)
                {
                    double leftDropX = Math.Floor((psuLeft - 2 * grid) / grid) * grid;
                    var r1 = new PointD(leftDropX, returnPinPt.Y);
                    BlockCorner(page, returnPinPt, r1, new PointD(leftDropX, elbowY));
                    retFeedStart = new PointD(leftDropX, returnPinPt.Y);
                }

                if (positivePinDir == PinBase.Directions.Up)
                {
                    double posTurnY = Math.Ceiling((psuTopActual + 4 * grid) / grid) * grid;
                    var p1 = new PointD(positivePinPt.X, posTurnY);
                    var p2 = new PointD(posDropX, posTurnY);
                    BlockCorner(page, positivePinPt, p1, p2);
                    BlockCorner(page, p1, p2, new PointD(posDropX, hasDcBreaker ? dcBreakerY : elbowY));
                    posFeedStart = new PointD(posDropX, psuBottomActual);
                }
                else if (positivePinDir == PinBase.Directions.Right)
                {
                    var p1 = new PointD(posDropX, positivePinPt.Y);
                    BlockCorner(page, positivePinPt, p1, new PointD(posDropX, hasDcBreaker ? dcBreakerY : elbowY));
                    posFeedStart = new PointD(posDropX, positivePinPt.Y);
                }
                else if (positivePinDir == PinBase.Directions.Left)
                {
                    double leftDropX = Math.Floor((psuLeft - 4 * grid) / grid) * grid;
                    var p1 = new PointD(leftDropX, positivePinPt.Y);
                    BlockCorner(page, positivePinPt, p1, new PointD(leftDropX, hasDcBreaker ? dcBreakerY : elbowY));
                    posFeedStart = new PointD(leftDropX, positivePinPt.Y);
                }
            }

            // Multi-line engineering spec note block to the right of the PSU (CJK-aware wrapping & width fitting).
            var rawSpecLines = new List<string>();
            if (config.NoteLines != null)
            {
                foreach (string rawLine in config.NoteLines)
                {
                    if (!String.IsNullOrWhiteSpace(rawLine))
                        rawSpecLines.Add(rawLine.Trim());
                }
            }
            if (rawSpecLines.Count == 0)
            {
                rawSpecLines.Add(!String.IsNullOrWhiteSpace(config.SupplyPart)
                    ? (config.SupplyPart + "  ·  DC24V 控制电源")
                    : ("DC24V 开关电源 (" + posRail + "/" + negRail + ")"));
                if (!String.IsNullOrWhiteSpace(config.Note))
                    rawSpecLines.Add(config.Note.Trim());
                rawSpecLines.Add("分路编排：" + posRail + "01–" + posRail + count.ToString("00", CultureInfo.InvariantCulture) + " / " + negRail + " 就近配电");
            }
            double noteX = dcSideRightX + 3 * grid;
            if (noteX < right - 24.0)
            {
                double noteAvailW = right - noteX - 2.0;
                var specLines = new List<Tuple<string, bool>>();
                for (int i = 0; i < rawSpecLines.Count; i++)
                {
                    double prefH = i == 0 ? 1.9 : 1.65;
                    string wrapped = WrapTextToWidth(rawSpecLines[i], noteAvailW, prefH, 3);
                    foreach (string sub in wrapped.Split('\n'))
                    {
                        string trimmed = sub.Trim();
                        if (trimmed.Length > 0)
                            specLines.Add(Tuple.Create(trimmed, i == 0 && specLines.Count == 0));
                    }
                }
                double noteStartY = psuTopActual - 2 * grid;
                double availNoteH = Math.Max(12.0, noteStartY - (elbowY + 2.0));
                double lineGap = Math.Min(7.5, Math.Max(3.6, Math.Min(
                    (psuTopActual - psuBottomActual) / Math.Max(3, specLines.Count + 1),
                    availNoteH / Math.Max(1, specLines.Count))));
                for (int i = 0; i < specLines.Count; i++)
                {
                    double ny = noteStartY - i * lineGap;
                    if (ny <= elbowY + 2.0) break;
                    double prefH = specLines[i].Item2 ? 1.9 : 1.65;
                    double fittedH = FitTextHeightMm(specLines[i].Item1, noteAvailW, prefH, 1.15);
                    var noteText = AddZoneLabel(page, specLines[i].Item1, new PointD(noteX, ny), fittedH);
                    noteText.Justification = G.TextBase.JustificationType.BottomLeft;
                    var np = noteText.Pen;
                    noteText.Pen = new G.Pen(5, np.StyleId, 1.0, np.Width, np.LineEndType);
                }
            }

            // Optional DC main breaker placed inline on the positive drop from PSU +V.
            if (hasDcBreaker)
            {
                var dc = AddBreaker(page, config.DcBreakerTag, new PointD(posFeedStart.X, dcBreakerY), 1,
                    config.DcBreakerPart, "+24 V", pendingArticle: String.IsNullOrWhiteSpace(config.DcBreakerPart));
                result.Functions.Add(dc);
                int[] dcInputs, dcOutputs;
                NamePowerBreakerPoles(dc, 1, config.DcBreakerPins, out dcInputs, out dcOutputs);
                foreach (var pinLabel in dc.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray())
                    pinLabel.Remove();
                var dcInput = BlockPin(dc, dcInputs[0]);
                dc.Location = new PointD(dc.Location.X + posFeedStart.X - dcInput.X, dc.Location.Y);
                dcInput = BlockPin(dc, dcInputs[0]);
                var dcOutput = BlockPin(dc, dcOutputs[0]);
                if (Math.Abs(dcOutput.X - posFeedStart.X) > 0.001 || dcInput.Y >= posFeedStart.Y || dcOutput.Y <= elbowY)
                    throw new ArgumentException("The positive-side breaker does not fit between the supply and rail.");
                double dcLabelLeftX = nonStandardDc ? (retFeedStart.X - 4.0) : (returnPinPt.X - 6.0);
                ArrangeLeftLabels(dc, dcLabelLeftX - dc.Location.X, 4);
                posFeedStart = dcOutput;
            }

            // Horizontal 0V left elbow and 24V right elbow feeds into the first terminal of each comb.
            double retElbowY = elbowY;
            double posElbowY = elbowY;
            if (nonStandardDc)
            {
                double retMin = Math.Min(retFeedStart.X, negCols[0]), retMax = Math.Max(retFeedStart.X, negCols[0]);
                double posMin = Math.Min(posFeedStart.X, posCols[0]), posMax = Math.Max(posFeedStart.X, posCols[0]);
                if (Math.Max(retMin, posMin) <= Math.Min(retMax, posMax) + 0.01)
                    retElbowY = elbowY + grid;
            }
            DrawPowerFeedElbow(page, retFeedStart, retElbowY, negCols[0], negRail, config.ReturnColor);
            DrawPowerFeedElbow(page, posFeedStart, posElbowY, posCols[0], posRail, config.PositiveColor);

            // Group header captions above each comb (fit width so captions never collide across the center gap).
            string retCaption = String.IsNullOrWhiteSpace(config.ReturnGroupCaption)
                ? (negRail + " 就近分路回线（负极）") : config.ReturnGroupCaption.Trim();
            string posCaption = String.IsNullOrWhiteSpace(config.PositiveGroupCaption)
                ? (posRail + " 就近分路配电（正极）") : config.PositiveGroupCaption.Trim();
            double retHdrAvailW = Math.Max(20.0, (posCols[0] - negCols[0]) - 4.0);
            double posHdrAvailW = Math.Max(20.0, (right - posCols[0]) - 4.0);
            var retHdr = AddZoneLabel(page, retCaption, new PointD(negCols[0] + 2.0, railY + 3.0),
                FitTextHeightMm(retCaption, retHdrAvailW, 1.85, 1.15));
            retHdr.Justification = G.TextBase.JustificationType.BottomLeft;
            var posHdr = AddZoneLabel(page, posCaption, new PointD(posCols[0] + 2.0, railY + 3.0),
                FitTextHeightMm(posCaption, posHdrAvailW, 1.85, 1.15));
            posHdr.Justification = G.TextBase.JustificationType.BottomLeft;

            string wireSpec = FormatPowerWireCrossSection(config.WireCrossSection);

            // Lower dual comb: left-to-right sequential numbering on BOTH combs (0V left half, 24V right half).
            for (int i = 0; i < count; i++)
            {
                var branch = config.Branches[i];
                string suffix = group + branch.Number.ToString("00", CultureInfo.InvariantCulture);
                DrawR05CombOutlet(page, result, config, branch, i, true, negCols[i],
                    railY, terminalY, slashY, exitY, bottom, negRail, "0V" + suffix, wireSpec);
                DrawR05CombOutlet(page, result, config, branch, i, false, posCols[i],
                    railY, terminalY, slashY, exitY, bottom, posRail, "24V" + suffix, wireSpec);
            }

            return result;
        }

        private static void DrawR05CombOutlet(Page page, CircuitBlockResult result, Power24VCombConfig config,
            PowerCombBranch branch, int index, bool negative, double x, double railY, double terminalY,
            double slashY, double exitY, double bottomY, string railNet, string number, string wireSpec)
        {
            int total = config.Branches.Length;
            if (total > 1)
            {
                var joint = new PointD(x, railY);
                if (index == 0) AddTee(page, joint, TeeStem.Right);
                else if (index == total - 1) AddCorner(page, joint, false, false);
                else AddTee(page, joint, TeeStem.Down);
            }

            string caption = branch.Spare
                ? (String.IsNullOrWhiteSpace(branch.Destination) ? "备用" : branch.Destination)
                : branch.Destination;
            var terminal = AddTerminal(page, config.StripTag, negative ? branch.ReturnTerminal : branch.PositiveTerminal,
                new PointD(x, terminalY), description: caption);
            terminal.SwitchLocalPropertyPlacements(true);
            foreach (var property in terminal.PropertyPlacements.Where(p =>
                p.DisplayedProperty.AsInt == 20011 || p.DisplayedProperty.AsInt == 20031))
                property.IsVisible = false;
            int up = PowerPolePins(terminal, PinBase.Directions.Up, 1)[0];
            int down = PowerPolePins(terminal, PinBase.Directions.Down, 1)[0];
            terminal.Location = new PointD(terminal.Location.X + x - BlockPin(terminal, up).X, terminal.Location.Y);
            var input = BlockPin(terminal, up);
            var output = BlockPin(terminal, down);
            if (input.Y >= railY || output.Y <= exitY || Math.Abs(output.X - x) > .001)
                throw new ArgumentException("The through-terminal variant does not fit its vertical lane.");

            string netPrefix = String.IsNullOrWhiteSpace(config.NetPrefix) ? "" : config.NetPrefix.Trim();
            string ipName = netPrefix + number;
            result.Terminals.Add(terminal);
            result.Ports.Add(number, output);

            string color = negative ? config.ReturnColor : config.PositiveColor;
            if (!branch.Spare)
            {
                AddWireNumber(page, number, new PointD(x, slashY), color, visible: false);
                DrawPowerSlashMarker(page, x, slashY, color, wireSpec);
                var ip = AddInterruptionDown(page, ipName, new PointD(x, exitY),
                    (negative ? branch.ReturnTargets : branch.PositiveTargets) > 1);
                ip.SwitchLocalPropertyPlacements(true);
                foreach (var existingProp in ip.PropertyPlacements.ToArray())
                    existingProp.Remove();
                var xrefId = new AnyPropertyId();
                xrefId.AsInt = 24301;
                var pXref = EplanApiToolkit.AppendProperty(ip, xrefId, new PointD(2.4, -4.8), 1.45,
                    G.TextBase.JustificationType.TopRight);
                pXref.Rotation = Math.PI / 2.0;
                result.Interruptions.Add(ip);

                string fullCaption = number + "  " + caption;
                double availBelow = Math.Max(14.0, (exitY - 4.8) - (bottomY + 2.0));
                double fontH = FitTextHeightMm(fullCaption, availBelow, 1.75, 1.15);
                if (EstimateTextWidthMm(fullCaption, fontH) > availBelow)
                    fullCaption = WrapTextToWidth(fullCaption, availBelow, fontH, 2);
                var label = AddZoneLabel(page, fullCaption, new PointD(x - 1.4, exitY - 4.8), fontH);
                label.Justification = G.TextBase.JustificationType.BottomRight;
                label.Rotation = Math.PI / 2.0;
            }
            else
            {
                string spareCaption = railNet + "  " + caption;
                double spareAvail = Math.Max(14.0, (terminalY - 10.0) - (bottomY + 2.0));
                double spareH = FitTextHeightMm(spareCaption, spareAvail, 1.65, 1.15);
                var spareLabel = AddZoneLabel(page, spareCaption, new PointD(x - 0.8, terminalY - 10.0), spareH);
                spareLabel.Justification = G.TextBase.JustificationType.BottomRight;
                spareLabel.Rotation = Math.PI / 2.0;
            }
        }

        private static CircuitBlockResult AddPower24VCombClassic(Page page, Power24VCombConfig config)
        {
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
            var supply = PlacePowerSupplyModuleBox(page, config, new PointD(bodyLeft, supplyBottom),
                new PointD(bodyRight, supplyTop));
            result.Functions.Add(supply);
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

            string group = config.Group.ToString("00", CultureInfo.InvariantCulture);
            double posWireTopY = supplyBottom;
            if (!String.IsNullOrWhiteSpace(config.DcBreakerTag))
            {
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
                ArrangeLeftLabels(dc, minusX - dc.Location.X - 9, 7);
                posWireTopY = dcOutput.Y;
            }
            // Label the two feed legs once. Individual destinations begin on the field side of the terminals.
            AddWireNumber(page, "0V" + group, new PointD(minusX, (supplyBottom + railY) / 2), config.ReturnColor);
            AddWireNumber(page, "24V" + group, new PointD(plusX, (posWireTopY + railY) / 2), config.PositiveColor);

            for (int i = 0; i < count; i++)
            {
                var branch = config.Branches[i];
                string suffix = group + branch.Number.ToString("00", CultureInfo.InvariantCulture);
                DrawCombOutlet(page, result, config, branch, i, true, columns[count - 1 - i],
                    railY, terminalY, exitY, "0V" + suffix);
                DrawCombOutlet(page, result, config, branch, i, false, columns[count + i],
                    railY, terminalY, exitY, "24V" + suffix);
            }
            string classicNote = String.IsNullOrWhiteSpace(config.Note)
                ? (config.NoteLines != null ? config.NoteLines.FirstOrDefault(l => !String.IsNullOrWhiteSpace(l)) : "")
                : config.Note;
            if (!String.IsNullOrWhiteSpace(classicNote))
                AddZoneLabel(page, classicNote, new PointD(columns[columns.Length - 1] + 3 * grid, railY));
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
            string netPrefix = String.IsNullOrWhiteSpace(config.NetPrefix) ? "" : config.NetPrefix.Trim();
            if (!branch.Spare)
            {
                result.Interruptions.Add(AddInterruptionDown(page, netPrefix + number, new PointD(x, exitY),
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
            public string FieldLocationCaption;
            public string[] NoteLines;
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
            if (String.IsNullOrWhiteSpace(value)) return false;
            return System.Text.RegularExpressions.Regex.IsMatch(value,
                @"(?:^|[^A-Z])PE(?:[0-9]*$|(?:_|-)[0-9]+$|(?=[/\s,;:)\]]|$))|⏚|保护接地",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase |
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
                    System.Text.RegularExpressions.Regex.IsMatch(net, @"(?:^|[^A-Z0-9])[UVW][12]?(?:$|[^A-Z0-9])",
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

            // Optional cyan dashed field location box around motor when FieldLocationCaption is provided.
            if (!String.IsNullOrWhiteSpace(c.FieldLocationCaption))
            {
                double locLeft = labelRight - 46.0;
                double motorRightEdge = Math.Max(maxPhase, peX);
                double locRight = motorRightEdge + 46.0;
                double locTop = y - 115.0;
                double locBottom = y - 148.0;
                DrawMotorFieldLocationBox(page, c.MotorTag, new PointD(locLeft, locBottom),
                    new PointD(locRight, locTop), c.FieldLocationCaption, locRight - motorRightEdge - 6.0);
            }

            // Optional right-side engineering spec note box when NoteLines is explicitly supplied.
            if (c.NoteLines != null && c.NoteLines.Any(line => !String.IsNullOrWhiteSpace(line)))
            {
                double noteLeft = coilX + 18.0;
                double noteRight = noteLeft + 92.0;
                double noteTop = y - 24.0;
                double noteBottom = y - 76.0;
                DrawMotorSpecNoteBox(page, new PointD(noteLeft, noteBottom), new PointD(noteRight, noteTop), c.NoteLines);
            }
            return result;
        }

        private static void DrawMotorFieldLocationBox(Page page, string deviceTag, PointD bottomLeft, PointD topRight,
            string caption, double captionMaxWidth = 0)
        {
            string plant = null;
            string loc = null;
            if (!String.IsNullOrWhiteSpace(deviceTag))
            {
                var match = System.Text.RegularExpressions.Regex.Match(deviceTag.Trim(), @"^=(?<plant>[^+=:-]+)\+(?<loc>[^+=:-]+)");
                if (match.Success)
                {
                    plant = match.Groups["plant"].Value;
                    loc = match.Groups["loc"].Value;
                }
            }
            if (!String.IsNullOrWhiteSpace(plant) && !String.IsNullOrWhiteSpace(loc))
            {
                var box = AddLocationBox(page, plant, loc, bottomLeft, topRight);
                var border = box.GetGraphics() as G.GraphicalPlacement;
                if (border != null)
                {
                    var current = border.Pen;
                    double width = current.Width > 0 ? current.Width : 0.18;
                    border.Pen = new G.Pen(134, 1, 1.0, width, current.LineEndType);
                }
            }
            else
            {
                EplanApiToolkit.DashedRectC(page, bottomLeft, topRight, 134, 0.18, 2.6, 1.6);
            }
            if (!String.IsNullOrWhiteSpace(caption))
            {
                double availW = captionMaxWidth > 12.0 ? captionMaxWidth : Math.Max(26.0, (topRight.X - bottomLeft.X) * 0.42);
                double fontH = FitTextHeightMm(caption.Trim(), availW, 1.75, 1.15);
                var lbl = AddZoneLabel(page, caption, new PointD(topRight.X - 3.0, topRight.Y - 1.8), fontH);
                lbl.Justification = G.TextBase.JustificationType.TopRight;
            }
        }

        private static void DrawMotorSpecNoteBox(Page page, PointD bottomLeft, PointD topRight, string[] rawLines)
        {
            var sourceLines = rawLines.Where(l => !String.IsNullOrWhiteSpace(l)).Select(l => l.Trim()).ToArray();
            if (sourceLines.Length == 0) return;
            var frame = new G.Rectangle();
            frame.Create(page);
            frame.SetArea(bottomLeft, topRight);
            frame.Pen = new G.Pen(0, 0, 1.0, 0.22, frame.Pen.LineEndType);
            double width = topRight.X - bottomLeft.X;
            double height = topRight.Y - bottomLeft.Y;
            double innerW = Math.Max(12.0, width - 7.0);
            var lines = new List<Tuple<string, bool>>();
            for (int i = 0; i < sourceLines.Length; i++)
            {
                string wrapped = WrapTextToWidth(sourceLines[i], innerW, 1.6, 3);
                foreach (string sub in wrapped.Split('\n'))
                {
                    string trimmed = sub.Trim();
                    if (trimmed.Length > 0)
                        lines.Add(Tuple.Create(trimmed, i == 0 && lines.Count == 0));
                }
            }
            if (lines.Count == 0) return;
            double fontH = 1.75;
            for (int i = 0; i < lines.Count; i++)
                fontH = Math.Min(fontH, FitTextHeightMm(lines[i].Item1, innerW, 1.75, 1.15));
            fontH = Math.Min(fontH, Math.Max(1.15, (height - 6.0) / Math.Max(2.0, lines.Count * 1.85)));
            double stepY = Math.Min(6.5, (height - 6.0) / Math.Max(1, lines.Count));
            double curY = topRight.Y - 3.5;
            for (int i = 0; i < lines.Count; i++)
            {
                double h = lines[i].Item2 ? FitTextHeightMm(lines[i].Item1, innerW, Math.Min(1.9, fontH + 0.15), 1.15) : fontH;
                var lbl = AddZoneLabel(page, lines[i].Item1, new PointD(bottomLeft.X + 3.5, curY - i * stepY), h);
                lbl.Justification = G.TextBase.JustificationType.TopLeft;
            }
        }
    }
}
