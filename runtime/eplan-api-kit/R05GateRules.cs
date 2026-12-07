using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace EplanEngineering.Runtime
{
    internal sealed class PanelShapeBounds
    {
        internal readonly double Left, Bottom, Right, Top;
        internal PanelShapeBounds(double left, double bottom, double right, double top)
        {
            Left = left; Bottom = bottom; Right = right; Top = top;
        }
        internal double Width { get { return Right - Left; } }
        internal double Height { get { return Top - Bottom; } }
        internal bool Contains(double x, double y)
        {
            return x >= Left && x <= Right && y >= Bottom && y <= Top;
        }
    }

    internal sealed class PanelDeviceCoverage
    {
        public string cabinet { get; set; }
        public string[] schematicCabinetDevices { get; set; }
        public string[] placedPanelDevices { get; set; }
        public string[] missingPanelDevices { get; set; }
        public double coverageRatio { get; set; }
        public double minimumCoverageRatio { get; set; }
        public bool failed { get; set; }
        public string repairHint { get; set; }
    }

    // No EPLAN host dependency. These decisions can also be tested on compiled readback data.
    internal static class R05GateRules
    {
        internal const int FirstCircuitPage = 10;
        internal const int LastCircuitPage = 799;
        internal const double DefaultPanelCoverageRatio = 0.90;

        private static readonly Regex TruncatedPanelText = new Regex(
            @"其余[^;]*?件\s*详见|省略[^;]*?件|\bremaining\b[^;]*?\bitems?\b[^;]*?\bsee\b|\btruncated\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex DevicePrefix = new Regex(@"^\d*([A-Z]+)(?=[\d_-]|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly HashSet<string> StandardPrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Q", "QS", "QF", "QM", "QL", "FI", "FU", "K", "KM", "KA", "KT", "KR", "KSR", "G",
            "M", "Y", "YV", "YA", "SOL", "SB", "SA", "SE", "HL", "SQ", "BG", "B", "S", "H"
        };
        private static readonly HashSet<string> ModulePrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "PS", "SD", "UF", "VFD", "VF", "INV", "PLC", "IM", "IO", "SW", "GW", "HMI", "KAS",
            "R", "RB", "BR", "XS", "XP", "XJ", "XD", "XE", "A", "IPC", "FC",
            "PT", "TT", "LT", "FT", "BP", "BT", "BL", "BF",
            "QA", "QB", "KF", "KH", "PF", "PG", "TA", "TC", "FA", "FB", "ENC", "YB",
            "DI", "DO", "AI", "AO", "FDI", "FDO", "SSR", "FR", "HA", "FJ", "JR", "WK",
            "EL", "PA", "PV", "PM", "CPU", "PSU", "UPS", "DRV", "SRV", "SV", "VI", "VM",
            "LC", "CAM", "BCR", "U", "KSR"
        };
        private static readonly HashSet<string> StandardElectricalLibraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "IEC_symbol", "GB_symbol", "NFPA_symbol", "GOST_symbol", "IEC_single_symbol", "ESS_fluid"
        };
        private static readonly Regex CabinetLocationPattern = new Regex(
            @"^(?:[cb]\d+|E\d+|A\d+|MCC\d*|PCC\d*|CAB\d*|JB\d*|PLC\d*|PNL\d*|CP\d+|RIO\d*|CTRL\d*|SWG\d*|DB\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex FieldLocationPattern = new Regex(
            @"^(?:f\d+|FLD\d*|FIELD\d*|MACH\d*|MC\d+|ST\d+|LINE\d*|CELL\d*|ROBOT\d*|CONV\d*|EXT\d*|SITE\d*)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex NetworkProtocolPinPattern = new Regex(
            @"\b(PROFINET|PROFIBUS|ETHERNET|ETHERCAT|ETH|LAN|RJ45|BUS|CAN|RS[- ]?485|PN|DP|MODBUS|CC[- ]?LINK|SERCOS|IO[- ]?LINK|X\d+\s*P\d+|CN\d+)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex DoorPageTitlePattern = new Regex(
            @"柜门|门板|箱门|控制门|\bdoor\b|front\s*panel|tür|扉",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex DoorPageLocationPattern = new Regex(
            @"(?:^|[_+-])(?:door\d*|dr\d+)(?:$|[_/+-])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // Only the published R05 drawings keep these legacy pin interfaces. Each digest binds the
        // full tag, page, exact part and complete saved pin-to-peer topology. A plan cannot add to this set.
        private static readonly HashSet<string> ReferenceInterfaces = new HashSet<string>(StringComparer.Ordinal) {
            "653d7c34b7c4cb15323d33f1ef33dc0f2e0ab97274a3cf2e86cfc6d44e5cca94", // 50M1 · 10 native edges
            "465b6670a9d70492a4e0aa686af93aebe9dedc4de2334770cf7741b78ef12bb7", // 50KA1 · 2 native edges
            "74a3a1e713b135fde5248850908afd6725f0f7f1471e4db14609c36d5c9de475", // 50PS1 · remote negative tap, 2 native edges
            "70b83ca7d8ce239e835cf4e7adcb3494729031d2ee00d6811e337f11181e2a99", // 700SB1 · 1 native edges
            "f6a147da85b656cdc926db98f00c7e2f62b0a3cbd53b4f08bffcb725b6e4a802", // 150BG1 · 3 native edges
            "33751cea13343c1282ce08c3395c23084f5bd36c45ffb768b949140afb786048", // 150BG2 · 3 native edges
            "dcb8dbb13bf6e6d2d7b6a11837cc12697e0072a3ab8b9a3cfb194587244cdcaa", // 60M1 · 4 native edges
            "211334534803610834a2717cdb903e8bb8efbae47330264ac89aa792a9806e2a", // 200KA1 · 4 native edges
            "622a9aee2db60e8adb2da486fb0270bee1b698f551a8baf91f4943fde98a263e", // 200YV1 · 2 native edges
            "5df69d0d2de8693f903eb8f27a8ccf3a990a05326451cce26004c23d71b2a932", // 200KA2 · 4 native edges
            "a15c2154810c70b30f60023ce512edcad04d34ca7f98da5a287cff88090308df", // 200YV2 · 2 native edges
            "315ac7c75785003d3fe5ae3536179a6511bc4f99debc121bb1d8e189ec373670", // 200KA3 · 4 native edges
            "7c18501f129af1fed9f329565a1ea7072b1ff0301b5b16693f256940fffa5ff9", // 200YV3 · 2 native edges
            "38a5048c811fbe4e1cc519a72007fb8c085fb9dfafda19253cd16610ec11d479", // 200KA4 · 4 native edges
            "b7e108744c303fc24a67d1ff020802a8f38a7ebd62bda9d55f76a7b2ae58a07c", // 200YV4 · 2 native edges
        };

        internal static bool IsTruncatedPanelText(string text)
        {
            return TruncatedPanelText.IsMatch(text);
        }

        private static readonly Regex PanelDeviceLabel = new Regex(
            @"(?<![0-9A-Z])(?:\d*[A-Z]{1,6}\d+[A-Z]?|X(?:AC|PLC|PE|N))(?=$|[^0-9A-Z])|待核|待选|\b(?:TBD|pending)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex PanelEngineeringSpec = new Regex(
            @"^(?:\d+[x×*]\d+(?:[x×*]\d+)?|" +
            @"(?:AC|DC)?\d+(?:V(?:AC|DC)?|A|W|KW|HZ|KHZ|MM2?|CM|M)|" +
            @"IP\d{2}[A-Z]?|" +
            @"CAT\d[A-Z]?|" +
            @"M(?:[3-9]|[123]\d)|" +
            @"[BCD](?:6|10|13|16|20|25|32|40|50|63|80|100|125)|" +
            @"NEMA\d+[A-Z]?|" +
            @"AWG\d+|" +
            @"DIN\d+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex PanelFeatureLabel = new Regex(
            @"^(?:(?:I\s*/\s*O|IO)\s*)?(?:扩展|预留)|^(?:wire\s*duct|DIN\s*rail|线槽|导轨)(?:\s|$)|^I\s*/\s*O\s+(?:reserve|expansion)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool IsPanelDeviceLabel(string label)
        {
            // Match the text in each language independently, stripping EPLAN's language prefix.
            return (label ?? "").Split(';').Select(s => Regex.Replace(s.Trim(), @"^[a-z]{2}_[A-Z]{2}@", ""))
                .Any(s => !PanelFeatureLabel.IsMatch(s) &&
                    PanelDeviceLabel.Matches(s).Cast<Match>().Any(m => !PanelEngineeringSpec.IsMatch(m.Value)));
        }

        internal static string[] LabelledPanelReasons(int labelledShapes)
        {
            return labelledShapes >= 2 ? new[] { "handDrawnPanelDevices" } : new string[0];
        }

        internal static string[] HandDrawnLabels(IEnumerable<PanelShapeBounds> graphics, IEnumerable<PanelShapeBounds> panels,
            IEnumerable<Tuple<string, double, double>> labels)
        {
            var boards = panels.Where(b => b != null).ToArray();
            var shapes = graphics.Where(s => s != null && s.Width > 0 && s.Height > 0 &&
                !boards.Any(b => (s.Width >= .95 * b.Width && s.Height >= .95 * b.Height) ||
                    (s.Width >= .85 * b.Width && s.Height <= .1 * b.Height) ||
                    (s.Height >= .85 * b.Height && s.Width <= .1 * b.Width)))
                .OrderBy(s => s.Width * s.Height).ToArray();
            var found = new Dictionary<PanelShapeBounds, string>();
            foreach (var label in labels)
            {
                if (!IsPanelDeviceLabel(label.Item1)) continue;
                var shape = shapes.FirstOrDefault(s => s.Contains(label.Item2, label.Item3));
                if (shape != null) found[shape] = label.Item1;
            }
            return found.Values.ToArray();
        }

        internal static bool HasInteriorDetail(double left, double bottom, double right, double top,
            double x1, double y1, double x2, double y2)
        {
            const double tolerance = .01;
            if (x1 < left - tolerance || x2 > right + tolerance || y1 < bottom - tolerance || y2 > top + tolerance)
                return false;
            // Exclude a plain bounding rectangle and all four outer edge lines.
            return (x1 > left + tolerance || x2 < right - tolerance || y1 > bottom + tolerance || y2 < top - tolerance) &&
                x2 > left + tolerance && x1 < right - tolerance && y2 > bottom + tolerance && y1 < top - tolerance;
        }

        internal static string PanelOutlineFailure(bool bound, int details, bool shaped, int directions)
        {
            if (details < 2 || (!shaped && directions < 2)) return "barePanelArticlePlacement";
            return bound ? null : "unboundPanelMacro";
        }

        internal static string PanelMacroEvidence(string status, int sourceVariants, bool panelSpecific,
            int details, bool shaped, int directions)
        {
            if (status == "read") return sourceVariants > 0 ? "sourceRt6Variant" : null;
            if (status != "missing" && status != "externalLibraryNotRead" && status != "networkMacroNotRead") return null;
            return panelSpecific && details >= 3 && (shaped || directions >= 2) ? "embeddedArticlePlacementGeometry" : null;
        }

        internal static string[] FakePanelReasons(int panp, bool nativeLegend, int closedShapes,
            int lines, int texts, bool truncated)
        {
            var reasons = new List<string>();
            if (panp == 0 && closedShapes >= 4) reasons.Add("graphicPanelDevices");
            if (!nativeLegend && lines >= 15 && texts >= 12) reasons.Add("graphicEquipmentLegend");
            if (truncated) reasons.Add("truncatedEquipmentLegend");
            return reasons.ToArray();
        }

        internal static string BlackboxFailure(string name, int iec)
        {
            string tag = name.Substring(name.LastIndexOf('-') + 1).Split(':')[0];
            string prefix = DevicePrefix.Match(tag).Groups[1].Value;
            if (StandardPrefixes.Contains(prefix))
                return iec == 0 ? "standardDeviceOnBlackboxOnlyPage" : "standardDeviceInBlackbox";
            return iec == 0 && !ModulePrefixes.Contains(prefix) ? "unclassifiedBlackboxOnlyPage" : null;
        }

        internal static bool HasKnownModuleInterface(string name, int pins)
        {
            string tag = name.Substring(name.LastIndexOf('-') + 1).Split(':')[0];
            string prefix = DevicePrefix.Match(tag).Groups[1].Value;
            return prefix != "A" && ModulePrefixes.Contains(prefix) && pins >= 2;
        }

        internal static bool HasRemoteInterface(bool verifiedRemoteHost, IEnumerable<string> wiredCrossPagePins)
        {
            return verifiedRemoteHost && wiredCrossPagePins.Where(pin => !String.IsNullOrWhiteSpace(pin))
                .Distinct(StringComparer.Ordinal).Take(2).Count() == 2;
        }

        internal static IEnumerable<string> AcceptedInterfacePins(bool verifiedModule, bool exactReference,
            IEnumerable<string> ownedWired, IEnumerable<string> namedWired)
        {
            if (exactReference) return namedWired;
            return verifiedModule ? ownedWired : Enumerable.Empty<string>();
        }

        internal static bool IsCabinetLocation(string location)
        {
            return !String.IsNullOrWhiteSpace(location) && CabinetLocationPattern.IsMatch(location.Trim());
        }

        internal static bool IsFieldLocation(string location)
        {
            return !String.IsNullOrWhiteSpace(location) && FieldLocationPattern.IsMatch(location.Trim());
        }

        internal static bool IsNetworkProtocolPin(string pin)
        {
            return !String.IsNullOrWhiteSpace(pin) && NetworkProtocolPinPattern.IsMatch(pin);
        }

        internal static bool IsDoorPanelPage(int mainPageNumber, string pageName, string pageTitle)
        {
            if (mainPageNumber == 805) return true;
            if (mainPageNumber < 800 || mainPageNumber > 899) return false;
            if (!String.IsNullOrWhiteSpace(pageTitle) && DoorPageTitlePattern.IsMatch(pageTitle)) return true;
            var match = Regex.Match(pageName ?? "", @"\+([^+/&-]+)(?=[/&-]|$)");
            return match.Success && DoorPageLocationPattern.IsMatch(match.Groups[1].Value);
        }

        internal static bool IsCabinetPowerMain(string name, string location, string pageLocation)
        {
            if (String.IsNullOrWhiteSpace(location)) return false;
            string trimmed = location.Trim();
            if (IsFieldLocation(trimmed)) return false;
            // Cabinet/box location conventions also allow components drawn on another location's page.
            if (!IsCabinetLocation(trimmed) &&
                !String.Equals(trimmed, (pageLocation ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                return false;
            string tag = name.Substring(name.LastIndexOf('-') + 1).Split(':')[0];
            switch (DevicePrefix.Match(tag).Groups[1].Value.ToUpperInvariant()) {
                case "Q": case "QS": case "QF": case "QM": case "QA": case "QB":
                case "FI": case "FU": case "FA": case "FB":
                case "G": case "PS": case "PSU": case "UPS":
                case "KSR": case "KAS": case "KM": case "KA": case "KF": return true;
                default: return false;
            }
        }

        internal static bool IsElectricalIecFunction(string library, string category, string symbol, bool electricalPins)
        {
            if (!electricalPins || String.IsNullOrWhiteSpace(library)) return false;
            string lib = library.Trim();
            if (String.Equals(lib, "SPECIAL", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(lib, "GRAPHICS", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!StandardElectricalLibraries.Contains(lib) && String.IsNullOrWhiteSpace(category)) return false;
            switch (category ?? "") {
                case "Terminal": case "TerminalStrip": case "PlugStrip": case "Plug":
                case "DeviceEndTerminal": case "PLCTerminal": case "PLCBox": case "Wire": case "Cable":
                case "InterruptionPoint": case "Shield": case "Blackbox":
                case "Undefined": case "StructureBox": case "LocationBox": case "MountingPanel":
                case "PanelLayout": case "Graphics": case "MacroBox": case "ExternalDocument":
                    return false;
            }
            return symbol != "DC" && symbol != "PLCCP" && symbol != "DCP" && symbol != "BP" &&
                symbol != "BPIN" && symbol != "PAN" && symbol != "PANP" && symbol != "CABDL" && symbol != "CDP";
        }

        internal static string BlackboxEvidenceFailure(string name, int iec, bool circuit, int pins,
            int ownedEdges, bool reviewed, bool reference)
        {
            if (circuit && pins == 0 && ownedEdges == 0) return "floatingBlackboxDevice";
            return (reviewed || reference) ? null : BlackboxFailure(name, iec);
        }

        internal static bool IsStickFigureCircuit(bool accessoryOnly, int iec, int interfaceCount, int unverified)
        {
            return accessoryOnly && iec == 0 && interfaceCount > 0 && unverified > 0;
        }

        internal static bool IsVerifiedInterface(string role, IEnumerable<string> expectedPins, HashSet<string> actualPins)
        {
            return (role == "encoder-interface" || role == "multi-pin-interface") &&
                actualPins.Count >= 4 && actualPins.SetEquals(expectedPins);
        }

        internal static bool MatchesReferenceInterface(string page, string tag, string part, IEnumerable<string> edges)
        {
            var ordered = edges.Distinct(StringComparer.Ordinal).OrderBy(edge => edge, StringComparer.Ordinal).ToArray();
            if (ordered.Length == 0) return false;
            string payload = String.Join("\n", new[] { page, tag, part }.Concat(ordered));
            using (var sha = SHA256.Create())
                return ReferenceInterfaces.Contains(BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(payload)))
                    .Replace("-", "").ToLowerInvariant());
        }

        internal static bool IsSchematicType(string type)
        {
            return type == "Circuit" || type == "CircuitSingleLine" || type == "CircuitFluid";
        }

        internal static string CircuitPageFailure(int number, string type, bool hasElectricalContent)
        {
            if (number < FirstCircuitPage || number > LastCircuitPage) return null;
            if (type == "Graphics") return "graphicsPage";
            if (!IsSchematicType(type) && type != "Overview" && type != "Topology")
                return "nonElectricalPageType";
            return hasElectricalContent ? null : "noNativeElectricalContent";
        }

        internal static bool HasZeroTerminalConnections(bool spare, int internalConnections, int externalConnections)
        {
            return !spare && internalConnections == 0 && externalConnections == 0;
        }

        internal static PanelDeviceCoverage MeasurePlannedPanelCoverage(string cabinet, string[] native, IEnumerable<string> planned,
            string[] placed, double minimum)
        {
            var comparer = StringComparer.OrdinalIgnoreCase;
            var expected = new HashSet<string>(native, comparer);
            var known = native.Concat(placed).Distinct(comparer).ToLookup(tag => tag.Substring(Math.Max(0, tag.IndexOf('+'))), comparer);
            foreach (string tag in planned)
            {
                // A local plan tag inherits a higher-level function only when the native identity is unambiguous.
                var matches = known[tag].ToArray();
                expected.Add(tag.StartsWith("+", StringComparison.Ordinal) && matches.Length == 1 ? matches[0] : tag);
            }
            return MeasurePanelDeviceCoverage(cabinet, expected, placed, minimum);
        }

        internal static PanelDeviceCoverage MeasurePanelDeviceCoverage(string cabinet, IEnumerable<string> schematicTags,
            IEnumerable<string> placedTags, double minimum)
        {
            var comparer = StringComparer.OrdinalIgnoreCase;
            string[] expected = schematicTags.Distinct(comparer).OrderBy(tag => tag, comparer).ToArray();
            string[] placed = placedTags.Distinct(comparer).OrderBy(tag => tag, comparer).ToArray();
            string[] missing = expected.Except(placed, comparer).ToArray();
            double ratio = expected.Length == 0 ? 1 : (double)(expected.Length - missing.Length) / expected.Length;
            bool failed = ratio < minimum || (expected.Length >= 3 && missing.Length != 0);
            return new PanelDeviceCoverage {
                cabinet = cabinet, schematicCabinetDevices = expected, placedPanelDevices = placed,
                missingPanelDevices = missing, coverageRatio = ratio, minimumCoverageRatio = minimum, failed = failed,
                repairHint = missing.Length == 0 ? null :
                    "Place verified native PANP articles for every missing device on " +
                    (cabinet.Length == 0 ? "" : "+" + cabinet) + "/800 with the same full device tags."
            };
        }
    }
}
