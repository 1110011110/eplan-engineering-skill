using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using G = Eplan.EplApi.DataModel.Graphics;
using Group = Eplan.EplApi.DataModel.Group;
using DocumentType = Eplan.EplApi.DataModel.DocumentTypeManager.DocumentType;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        private static bool IsNativeSchematic(DocumentType type)
        {
            return R05GateRules.IsSchematicType(type.ToString());
        }

        private static bool IsNativePlacedFunction(Function item)
        {
            return item.IsValid && item.IsPlaced && !item.IsTemplate;
        }

        private static bool IsNativeElectricalContent(Function item)
        {
            if (!IsNativePlacedFunction(item) || String.IsNullOrWhiteSpace(item.Name) ||
                item is ConnectionDefinitionPoint || item is TerminalStrip || item is PlugStrip || item is Shield)
                return false;
            string symbol = Symbol(item);
            return symbol != "PAN" && symbol != "PANP" && (item is Cable || item.IsMainFunction ||
                item.Pins.Any(pin => pin.Type != Pin.ConnPointType.NonElectrical));
        }

        private static object[] NoGraphicsInCircuitRange(Project project, Page[] pages)
        {
            var circuitPages = pages.Select(page => new { page, number = ReadMainPageNumber(page) })
                .Where(row => CircuitPages.Contains(row.number)).ToArray();
            var withoutFunctions = new HashSet<string>(circuitPages.Where(row =>
                R05GateRules.CircuitPageFailure(row.number, row.page.PageType.ToString(), true) == null &&
                !row.page.Functions.Any(IsNativeElectricalContent)).Select(row => row.page.Name),
                StringComparer.OrdinalIgnoreCase);
            var connected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (withoutFunctions.Count != 0)
            {
                foreach (var wire in new DMObjectsFinder(project).GetConnections(null))
                {
                    if (!wire.IsValid || wire.IsTemplate) continue;
                    var source = wire.StartSymbolReference;
                    var target = wire.EndSymbolReference;
                    if (source == null || target == null || !source.IsValid || !target.IsValid ||
                        !source.IsPlaced || !target.IsPlaced) continue;
                    connected.Add(source.Page.Name);
                    connected.Add(target.Page.Name);
                }
            }
            return circuitPages.Select(row => new {
                page = row.page.Name, type = row.page.PageType.ToString(),
                reason = R05GateRules.CircuitPageFailure(row.number, row.page.PageType.ToString(),
                    !withoutFunctions.Contains(row.page.Name) || connected.Contains(row.page.Name)),
                repairHint = "Recreate this page as a native Circuit or Overview with electrical functions and connections, then audit it again."
            }).Where(row => row.reason != null).Cast<object>().ToArray();
        }

        private static object[] ZeroConnectionTerminalsGate(IEnumerable<Function> functions)
        {
            return functions.OfType<Terminal>().Where(IsNativePlacedFunction)
                .Select(ReadTerminalConnectionEvidence)
                .Where(row => R05GateRules.HasZeroTerminalConnections(row.Spare, row.Internal, row.External))
                .Select(row => (object)new {
                    device = Device(row.Terminal), internalConnections = row.Internal, externalConnections = row.External,
                    repairHint = "Connect this terminal to its actual circuit and field endpoints. Set the spare designation only for an approved spare."
                }).ToArray();
        }

        private static bool IsPanelDrawing(Page page)
        {
            return page.PageType == DocumentType.PanelLayout || IsMountingPlatePage(page.Name);
        }

        private static IEnumerable<Placement> OrdinaryPanelGraphics(IEnumerable<Placement> placements)
        {
            foreach (var item in placements)
            {
                if (!item.IsValid || !item.IsPlaced || item is ReportBlockReference || item is MacroBox)
                    continue;
                var group = item as Group;
                if (group == null) yield return item;
                else
                    foreach (var nested in OrdinaryPanelGraphics(group.SubPlacements))
                        yield return nested;
            }
        }

        private static object[] FakeGraphicPanelOrLegendGate(Page[] pages)
        {
            var findings = new List<object>();
            foreach (var page in pages.Where(IsPanelDrawing))
            {
                var graphics = OrdinaryPanelGraphics(page.AllFirstLevelPlacements).ToArray();
                int closedShapes = graphics.Count(item => item is G.Rectangle ||
                    (item is G.PolyLine && ((G.PolyLine)item).Closed));
                int lines = graphics.Count(item => item is G.Line);
                var texts = graphics.OfType<G.Text>().Select(item => Read(() => item.Contents)).ToArray();
                var truncated = texts.Where(R05GateRules.IsTruncatedPanelText).Distinct().ToArray();
                int panp = page.Functions.Count(item => IsNativePlacedFunction(item) && Symbol(item) == "PANP");
                bool nativeLegend = PanelLegendReferences(page).Any();
                foreach (var reason in R05GateRules.FakePanelReasons(panp, nativeLegend, closedShapes,
                    lines, texts.Length, truncated.Length != 0))
                    findings.Add(new {
                        page = page.Name, reason, panp, nativeLegend, closedShapes, lines, freeTexts = texts.Length,
                        truncatedText = truncated,
                        repairHint = "Place native PANP, insert the native four-column enclosure legend, and split crowded layouts across cabinets or continuation pages."
                    });
            }
            return findings.ToArray();
        }

        private sealed class BlackboxConnection
        {
            public string Page, Name, Pin, Local, Peer;
        }

        private static BlackboxConnection ReadBlackboxConnection(SymbolReference local, int localIndex, string localPin,
            SymbolReference peer, int peerIndex, string peerPin)
        {
            if (local == null || peer == null || !local.IsValid || !peer.IsValid) return null;
            var function = local as Function;
            if (function == null) return null;
            var peerFunction = peer as Function;
            var interruption = peer as InterruptionPoint;
            string peerName = peerFunction != null ? peerFunction.Name : interruption == null ? "" : interruption.Name;
            if (String.IsNullOrWhiteSpace(function.Name) || String.IsNullOrWhiteSpace(peerName)) return null;
            return new BlackboxConnection {
                Page = local.Page.Name, Name = function.Name, Pin = localPin,
                Local = String.Join("|", local.Page.Name, function.Name, localIndex.ToString(CultureInfo.InvariantCulture), localPin),
                Peer = String.Join("|", peer.Page.Name, peerName, peerIndex.ToString(CultureInfo.InvariantCulture), peerPin)
            };
        }

        private static object[] BlackboxStandardDeviceAbuseGate(Page[] pages, Connection[] wires,
            IDictionary<string, object> spec)
        {
            var reviewed = ArticleRows(spec, "blackboxInterfaces").ToLookup(row => ArticleText(row, "page", "pageName"),
                StringComparer.Ordinal);
            var linked = wires.Where(wire => wire.IsValid && !wire.IsTemplate &&
                R05GateRules.IsSchematicType(Read(() => wire.RepresentationType))).SelectMany(wire => new[] {
                ReadBlackboxConnection(wire.StartSymbolReference, wire.StartIndex, Read(() => wire.StartPin.Name),
                    wire.EndSymbolReference, wire.EndIndex, Read(() => wire.EndPin.Name)),
                ReadBlackboxConnection(wire.EndSymbolReference, wire.EndIndex, Read(() => wire.EndPin.Name),
                    wire.StartSymbolReference, wire.StartIndex, Read(() => wire.StartPin.Name))
            }).Where(row => row != null).ToLookup(row => row.Page, StringComparer.Ordinal);
            var findings = new List<object>();
            foreach (var page in pages.Where(item => IsNativeSchematic(item.PageType) &&
                CircuitPages.Contains(ReadMainPageNumber(item))))
            {
                var devices = page.Functions.Where(IsNativePlacedFunction).ToArray();
                var boxes = devices.Where(item => Symbol(item) == "DC" &&
                    (item is BoxedDevice || Read(() => item.FunctionCategory) == "Blackbox")).ToArray();
                if (boxes.Length == 0) continue;
                int iec = devices.Count(item => item.Pins.Length != 0 &&
                    String.Equals(Read(() => item.SymbolVariant.SymbolLibraryName), "IEC_symbol", StringComparison.OrdinalIgnoreCase));
                foreach (var box in boxes)
                {
                    string reason = R05GateRules.BlackboxFailure(box.Name, iec);
                    if (reason == null) continue;
                    string part = Read(() => box.Properties.FUNC_ARTICLE_PARTNR[1]);
                    var edges = linked[page.Name].Where(row => row.Name == box.Name ||
                        row.Name.StartsWith(box.Name + ":", StringComparison.Ordinal)).ToArray();
                    var pins = new HashSet<string>(edges.Where(row => !String.IsNullOrWhiteSpace(row.Pin))
                        .Select(row => row.Pin), StringComparer.Ordinal);
                    bool reviewedModule = !String.IsNullOrWhiteSpace(part) && reviewed[page.Name].Any(row =>
                        ArticleText(row, "tag", "deviceTag") == box.Name &&
                        ArticleText(row, "partNumber") == part &&
                        R05GateRules.IsVerifiedInterface(ArticleText(row, "role"),
                            ValuesFromInterface(row), pins));
                    if (reviewedModule || R05GateRules.MatchesReferenceInterface(page.Name, box.Name, part,
                        edges.Select(row => row.Local + " > " + row.Peer)))
                        continue;
                    findings.Add(new {
                        page = page.Name, deviceTag = box.Name, partNumber = part, reason,
                        symbol = "DC", standardIecSymbols = iec,
                        repairHint = "Use the native IEC schematic DSL: AddBreaker, AddMotor3Phase, AddSolenoidValve, AddCoil, AddContactNO/NC, AddPushButton, AddEmergencyStop, AddPilotLamp or AddSensor3Wire."
                    });
                }
            }
            return findings.ToArray();
        }

        private static IEnumerable<string> ValuesFromInterface(IDictionary<string, object> row)
        {
            var pins = MarkerValue(row, "pins") as System.Collections.IList;
            return pins == null ? Enumerable.Empty<string>() : pins.OfType<string>();
        }

        private static double ReadMinimumPanelCoverage(IDictionary<string, object> spec)
        {
            if (spec == null) return R05GateRules.DefaultPanelCoverageRatio;
            object value;
            if (!spec.TryGetValue("minPanelCoverageRatio", out value)) return R05GateRules.DefaultPanelCoverageRatio;
            double threshold;
            if (value == null || value is bool || value is string ||
                !Double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out threshold) ||
                !IsFiniteGeometry(threshold) || threshold <= 0 || threshold > 1)
                throw new InvalidDataException("--plan minPanelCoverageRatio must be a number in (0, 1].");
            return threshold;
        }

        private static string DeviceTagWithinCabinet(string name)
        {
            int index = name.IndexOf('-', name.IndexOf('+') + 1);
            return index >= 0 ? name.Substring(index + 1) : name;
        }

        private static HashSet<string> PlannedDeviceTags(IEnumerable<IDictionary<string, object>> devices, bool panel)
        {
            var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var device in devices)
            {
                string face = MarkerValue(device, "mountingFace") as string;
                if (panel ? face != "柜内" : face != "柜门" && face != "设备现场") continue;
                string tag = (MarkerValue(device, "tag") as string ?? "").Trim();
                if (tag.Length == 0)
                    tag = (MarkerValue(device, "deviceTag") as string ?? "").Trim();
                if (tag.StartsWith("=", StringComparison.Ordinal))
                    excluded.Add(tag);
                else
                {
                    string cabinet = (MarkerValue(device, "cabinet") as string ?? "").TrimStart('+');
                    string function = (MarkerValue(device, "function") as string ?? "").TrimStart('=');
                    if (tag.Length != 0 && cabinet.Length != 0)
                        excluded.Add((function.Length == 0 ? "" : "=" + function) + "+" + cabinet + "-" + tag.TrimStart('-'));
                }
            }
            return excluded;
        }

        private static bool IsSchematicCabinetDevice(Function item)
        {
            bool physicalStrip = item is TerminalStrip && IsNativePlacedFunction(item) &&
                item.ArticleReferences.Any(reference => !String.IsNullOrWhiteSpace(reference.PartNr));
            return item.IsMainFunction && (IsNativeElectricalContent(item) || physicalStrip) && !IsSpare(item) &&
                !(item is Cable) && !(item is Terminal) && CircuitPages.Contains(ReadMainPageNumber(item.Page)) &&
                (IsNativeSchematic(item.Page.PageType) || item.Page.PageType == DocumentType.Overview ||
                    item.Page.PageType == DocumentType.Topology);
        }

        private static bool IsNativePanelDevice(Function item)
        {
            return IsNativePlacedFunction(item) && Symbol(item) == "PANP" &&
                !String.IsNullOrWhiteSpace(item.Name) &&
                item.ArticleReferences.Any(reference => !String.IsNullOrWhiteSpace(reference.PartNr));
        }

        private static PanelDeviceCoverage[] PanelDeviceCoverageGate(HashSet<string> cabinets,
            Dictionary<string, Page[]> panels, Function[] functions, IEnumerable<IDictionary<string, object>> plannedDevices,
            double minimum)
        {
            var comparer = StringComparer.OrdinalIgnoreCase;
            var excluded = PlannedDeviceTags(plannedDevices, false);
            var installed = PlannedDeviceTags(plannedDevices, true);
            var doorTags = new HashSet<string>(functions.Where(item => ReadMainPageNumber(item.Page) == 805 &&
                IsNativePanelDevice(item)).Select(item => item.Name), comparer);
            var schematic = functions.Where(IsSchematicCabinetDevice).Where(item => {
                string cabinet = NativeCabinet(item.Name);
                string localTag = "+" + cabinet + "-" + DeviceTagWithinCabinet(item.Name);
                bool plannedPanel = installed.Contains(item.Name) || installed.Contains(localTag);
                return cabinets.Contains(cabinet) && (plannedPanel ||
                    (!doorTags.Contains(item.Name) && !excluded.Contains(item.Name) && !excluded.Contains(localTag)));
            }).ToLookup(item => NativeCabinet(item.Name), item => item.Name, comparer);
            return cabinets.OrderBy(cabinet => cabinet, comparer).Select(cabinet => {
                Page[] pages;
                var placed = panels.TryGetValue(cabinet, out pages) ? pages.SelectMany(page => page.Functions)
                    .Where(IsNativePanelDevice).Select(item => item.Name) : Enumerable.Empty<string>();
                return R05GateRules.MeasurePanelDeviceCoverage(cabinet, schematic[cabinet], placed, minimum);
            }).ToArray();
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
        private static readonly Regex DevicePrefix = new Regex(@"^\d*([A-Z]+)(?:\d|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly HashSet<string> StandardPrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "QF", "QM", "FU", "KM", "KA", "M", "YV", "SB", "HL", "SQ", "BG", "B", "S", "H"
        };
        private static readonly HashSet<string> ModulePrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "PS", "SD", "UF", "VFD", "PLC", "IM", "IO", "SW", "GW", "HMI", "KAS",
            "R", "RB", "BR", "XS", "XP", "XJ", "XD", "XE", "A", "IPC", "FC"
        };
        // Only the published R05 drawings keep these legacy pin interfaces. Each digest binds the
        // full tag, page, exact part and complete saved pin-to-peer topology. A plan cannot add to this set.
        private static readonly HashSet<string> ReferenceInterfaces = new HashSet<string>(StringComparer.Ordinal) {
            "653d7c34b7c4cb15323d33f1ef33dc0f2e0ab97274a3cf2e86cfc6d44e5cca94", // 50M1 · 10 native edges
            "465b6670a9d70492a4e0aa686af93aebe9dedc4de2334770cf7741b78ef12bb7", // 50KA1 · 2 native edges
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
