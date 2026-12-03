using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        private static object[] CrossPageTopologyGate(Page[] pages)
        {
            var circuits = pages.Where(p => IsNativeSchematic(p.PageType) &&
                TopologyRules.InCircuitBand(ReadMainPageNumber(p))).ToArray();
            if (circuits.Length < 3) return new object[0];
            var points = pages.SelectMany(p => p.AllPlacements.OfType<InterruptionPoint>())
                .Where(p => p.IsValid && p.IsPlaced).ToArray();
            var circuitNames = new HashSet<string>(circuits.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
            bool crossPage = points.Where(p => !String.IsNullOrWhiteSpace(p.Name))
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Any(group => group.Any(p => circuitNames.Contains(p.Page.Name)) &&
                    group.Select(p => p.Page.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1);
            string reason = TopologyRules.CrossPageFailure(circuits.Length, points.Length, crossPage);
            return reason == null ? new object[0] : new object[] { new {
                reason, circuitPages = circuitNames.OrderBy(p => p, StringComparer.Ordinal).ToArray(),
                interruptionPoints = points.Length,
                repairHint = "Connect the real upstream and downstream pages using paired point-to-point or single-source star interruption points."
            } };
        }

        private static object[] MalformedDeviceTagsGate(Function[] functions)
        {
            return functions.Where(f => TopologyRules.MalformedTag(f.Name) || TopologyRules.MalformedTag(f.VisibleName))
                .Select(f => new { page = f.Page.Name, deviceTag = f.Name, visibleName = f.VisibleName })
                .Distinct().Select(row => (object)new { row.page, row.deviceTag, row.visibleName,
                    reason = "emptyLocationIdentifier", repairHint = "Set the actual installation location or remove the empty location identifier from this device tag." }).ToArray();
        }

        private static object[] SafetyCircuitGate(Page[] pages, Connection[] connections, IDictionary<string, object> spec)
        {
            var planned = ArticleRows(spec, "safetyPages").ToLookup(r => ArticleText(r, "page"), StringComparer.OrdinalIgnoreCase);
            var safetyPages = pages.Where(p => IsNativeSchematic(p.PageType) && TopologyRules.IsSafetyPage(
                ReadMainPageNumber(p), Read(() => p.Properties.PAGE_NOMINATIOMN), planned.Contains(p.Name))).ToArray();
            if (safetyPages.Length == 0) return new object[0];
            var owners = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var page in safetyPages)
                foreach (var device in page.Functions.Where(f => IsNativePlacedFunction(f) &&
                    (f is BoxedDevice || IsElectricalIecFunction(f))))
                    foreach (var nativeId in OwnedPinIds(device))
                        owners[page.Name + "|" + nativeId] = device.Name;
            var pins = new List<SafetyPin>();
            foreach (var wire in connections.Where(c => c.IsValid && !c.IsTemplate && Read(() => c.RepresentationType) == "Circuit"))
            {
                var start = wire.StartSymbolReference;
                var end = wire.EndSymbolReference;
                if (start == null || end == null || !start.IsValid || !end.IsValid || !start.IsPlaced || !end.IsPlaced) continue;
                string startPin = Read(() => wire.StartPin.Name), endPin = Read(() => wire.EndPin.Name);
                AddSafetyPin(pins, owners, start as Function, startPin, end, endPin, wire.EndIndex);
                AddSafetyPin(pins, owners, end as Function, endPin, start, startPin, wire.StartIndex);
            }
            return safetyPages.Where(p => {
                var actual = pins.Where(pin => pin.Page == p.Name).ToArray();
                return !TopologyRules.HasIndependentChannels(actual) && !planned[p.Name].Any(row =>
                    TopologyRules.MatchesReviewedChannels(actual, ReviewedSafetyRoutes(row, p.Name, spec)));
            })
                .Select(p => (object)new { page = p.Name, reason = "missingConnectedSafetyChannels",
                    connectedPins = pins.Where(pin => pin.Page == p.Name).Select(pin => new { device = pin.Owner, pin = pin.Name, peer = pin.Peer }).ToArray(),
                    repairHint = "Wire both safety channels to distinct native endpoint pins using the approved safety device pinout and verify the saved connections."
                }).ToArray();
        }

        // Manufacturers also use device-specific channel pin names. Reuse the approved
        // route endpoints from explicit and auto layout, with independent saved wire evidence.
        private static IEnumerable<SafetyRoute> ReviewedSafetyRoutes(IDictionary<string, object> page,
            string pageName, IDictionary<string, object> spec)
        {
            var topology = MarkerValue(page, "circuitTopology") as IDictionary<string, object>;
            if (ArticleText(page, "safetyEvidence") == null && ArticleText(topology, "safetyEvidence") == null) yield break;
            var devices = ArticleRows(spec, "devices").ToLookup(row => ArticleText(row, "id"));
            var placements = new Dictionary<string, string>(StringComparer.Ordinal);
            string function = ArticleText(page, "function"), cabinet = ArticleText(page, "cabinet");
            string prefix = function != null && cabinet != null ? "=" + function.TrimStart('=') + "+" + cabinet.TrimStart('+') :
                pageName.Substring(0, pageName.LastIndexOf('/'));
            foreach (var row in ArticleRows(page, "placements"))
            {
                string id = ArticleText(row, "id"), deviceId = ArticleText(row, "deviceId");
                var device = devices[deviceId].FirstOrDefault();
                string tag = ArticleText(device, "tag", "deviceTag") ?? ArticleText(row, "tag");
                if (id != null && tag != null)
                    placements[id] = tag.StartsWith("=", StringComparison.Ordinal) ? tag : prefix + "-" + tag.TrimStart('-');
            }
            foreach (var route in ArticleRows(page, "wireRoutes").Concat(ArticleRows(topology, "routes")))
            {
                string channel = ArticleText(route, "channel");
                if (channel == null) continue;
                var from = MarkerValue(route, "from") as IDictionary<string, object>;
                var to = MarkerValue(route, "to") as IDictionary<string, object>;
                string a, b;
                string fromPin = ArticleText(from, "pin"), toPin = ArticleText(to, "pin");
                if (fromPin == null || toPin == null ||
                    !placements.TryGetValue(ArticleText(from, "id") ?? "", out a) ||
                    !placements.TryGetValue(ArticleText(to, "id") ?? "", out b))
                    yield return new SafetyRoute { Channel = channel }; // Incomplete declared evidence fails closed.
                else yield return new SafetyRoute { Channel = channel, From = a + "|" + fromPin, To = b + "|" + toPin };
            }
        }

        private static void AddSafetyPin(List<SafetyPin> pins, Dictionary<string, string> owners,
            Function local, string pin, SymbolReference remote, string remotePin, int remoteIndex)
        {
            string owner;
            if (local == null || String.IsNullOrWhiteSpace(pin) ||
                !owners.TryGetValue(local.Page.Name + "|" + Id(local), out owner)) return;
            var peer = remote as Function;
            if (peer != null && String.Equals(owner, (peer.Name ?? "").Split(':')[0], StringComparison.OrdinalIgnoreCase)) return;
            // The same physical connection point can have more than one placed representation.
            string peerTag = peer == null ? null : peer.Name;
            if (peerTag != null && IsInterfacePin(peer)) peerTag = peerTag.Split(':')[0];
            string target = String.IsNullOrWhiteSpace(peerTag) ? PinKey(remote, remoteIndex) :
                peerTag + "|" + (String.IsNullOrWhiteSpace(remotePin) ? "#" + remoteIndex : remotePin.Trim());
            pins.Add(new SafetyPin { Page = local.Page.Name, Owner = owner, Name = pin.Trim(),
                Peer = target });
        }
    }
}
