using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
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
