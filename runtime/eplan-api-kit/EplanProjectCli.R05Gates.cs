using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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

        private static DocumentType NetworkRepresentation(Function port)
        {
            var type = port.ManualPlacementType;
            return type == DocumentType.Undefined ? port.Page.PageType : type;
        }

        private static Cable NetworkCable(Connection wire)
        {
            try
            {
                if (wire == null || !wire.IsValid || wire.IsTemplate || wire.KindOfWire != Connection.Enums.KindOfWire.Cable ||
                    Read(() => wire.RepresentationType) != "Circuit") return null;
                var points = wire.ConnectionDefPoints;
                Cable fromPoint = null;
                foreach (var point in points)
                {
                    if (point == null || !IsNativePlacedFunction(point)) continue;
                    var assigned = point.CableDefinitionLine;
                    if (assigned == null) continue;
                    if (!IsNativePlacedFunction(assigned) || Symbol(assigned) != "CABDL" || String.IsNullOrWhiteSpace(assigned.Name) ||
                        (fromPoint != null && !fromPoint.Equals(assigned))) return null;
                    fromPoint = assigned;
                }
                if (fromPoint == null) return null;
                try { return fromPoint.Equals(wire.CableDefinitionLine) ? fromPoint : null; }
                catch (Eplan.EplApi.Base.BaseException)
                {
                    // The SDK explicitly requires resolving ConnectionDefPoints for a multi-CDP wire.
                    // Every live assignment above must refer to one native object, including across wrappers.
                    return points.Length > 1 ? fromPoint : null;
                }
            }
            catch (Eplan.EplApi.Base.BaseException) { return null; }
        }

        private static bool IsNetworkEndpoint(Function function, int index)
        {
            if (function == null || !IsNativePlacedFunction(function) || NetworkRepresentation(function) != DocumentType.Circuit)
                return false;
            var pins = function.Pins;
            if (index < 0 || index >= pins.Length) return false;
            string pin = Read(() => pins[index].Name);
            if (String.IsNullOrWhiteSpace(pin)) return false;
            string symbol = Symbol(function);
            var definition = function.FunctionDefinition;
            bool bus = function is BusTerminal || symbol.StartsWith("NWB", StringComparison.OrdinalIgnoreCase) ||
                (definition != null && definition.FunctionCategory == Eplan.EplApi.Base.Enums.FunctionCategory.PLCTerminal &&
                 definition.Group == 4 && definition.Id == 1); // Native BusTerminal definition.
            if (bus && pins.Length == 1) return true;
            const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
            bool protocolPin = R05GateRules.IsNetworkProtocolPin(pin);
            if (bus) return protocolPin || Regex.IsMatch(pin, @"\bP\d+\b", options);
            if (!(function is PLC || function is BoxedDevice || symbol == "PLCCP" ||
                ((symbol == "DCP" || symbol == "DCPP3") && (function.ParentFunction is PLC || function.ParentFunction is BoxedDevice))))
                return false;
            // A generic PLC pin's designation is editable. Its function must also carry native bus data.
            // Function-wide metadata cannot identify a specific numbered or digital pin on a mixed device.
            string interfaceName = Read(() => function.Properties.FUNC_PLC_BUS_INTERFACENAME);
            string busAddress = Read(() => function.Properties.FUNC_PLC_BUS_ADDRESS);
            bool busData = Regex.IsMatch(interfaceName + " " + busAddress, @"[\p{L}\p{N}]");
            return (pins.Length == 1 && busData) || (protocolPin && (symbol != "PLCCP" || busData));
        }

        private static bool NetworkContinuation(InterruptionPoint point, Cable cable, Function port)
        {
            if (point == null || !point.IsValid || !point.IsPlaced || point.Page == null || point.IsStarSource ||
                point.SymbolVariant == null || point.SymbolVariant.SymbolName != "BPIN" || String.IsNullOrWhiteSpace(point.Name))
                return false;
            var peers = point.CrossReferencedObjectsAll.OfType<InterruptionPoint>()
                .Where(p => p.IsValid && !p.Equals(point) && p.Name == point.Name).ToArray();
            if (peers.Length != 1) return false;
            var peer = peers[0];
            if (!peer.IsPlaced || peer.Page == null || peer.IsStarSource || peer.SymbolVariant == null ||
                peer.SymbolVariant.SymbolName != "BPIN") return false;
            var returning = peer.CrossReferencedObjectsAll.OfType<InterruptionPoint>()
                .Where(p => p.IsValid && !p.Equals(peer) && p.Name == peer.Name).ToArray();
            if (returning.Length != 1 || !returning[0].Equals(point)) return false;
            // Native logical connections usually skip BPIN and expose both device pins directly.
            // The two page designations may share a cabinet. Follow the paired point and the same native cable.
            return peer.Page.Functions.Where(device => IsNativePlacedFunction(device) && !device.Equals(port))
                .Any(device => device.Connections.Any(wire =>
                wire.IsValid && !wire.IsTemplate && ((peer.Equals(wire.StartSymbolReference) && wire.StartIndex == 0 &&
                    device.Equals(wire.EndSymbolReference) && IsNetworkEndpoint(device, wire.EndIndex)) ||
                    (peer.Equals(wire.EndSymbolReference) && wire.EndIndex == 0 &&
                    device.Equals(wire.StartSymbolReference) && IsNetworkEndpoint(device, wire.StartIndex))) &&
                cable.Equals(NetworkCable(wire))));
        }

        private static bool HasNativeNetworkCable(Function port)
        {
            return port.Connections.Any(wire => {
                var cable = NetworkCable(wire);
                if (cable == null) return false;
                bool starts = port.Equals(wire.StartSymbolReference) && wire.StartIndex == 0;
                if (!starts && !(port.Equals(wire.EndSymbolReference) && wire.EndIndex == 0)) return false;
                var other = starts ? wire.EndSymbolReference : wire.StartSymbolReference;
                int index = starts ? wire.EndIndex : wire.StartIndex;
                return other != null && !port.Equals(other) && (IsNetworkEndpoint(other as Function, index) ||
                    (index == 0 && NetworkContinuation(other as InterruptionPoint, cable, port)));
            });
        }

        private static bool HasCabledNetworkRepresentation(Function port)
        {
            if (!IsNativePlacedFunction(port) || Symbol(port) != "NWB1CPPO" || port.Pins.Length != 1) return false;
            var type = NetworkRepresentation(port);
            if (type == DocumentType.Circuit) return HasNativeNetworkCable(port);
            if (type != DocumentType.Overview) return false;
            string pin = Read(() => port.Pins[0].Name), owner = PhysicalDeviceName(port, true);
            if (String.IsNullOrWhiteSpace(pin) || String.IsNullOrWhiteSpace(owner) || String.IsNullOrWhiteSpace(port.Name)) return false;
            return port.CrossReferencedObjectsAll.OfType<Function>().Any(peer => IsNativePlacedFunction(peer) &&
                NetworkRepresentation(peer) == DocumentType.Circuit && Symbol(peer) == "NWB1CPPO" && peer.Pins.Length == 1 &&
                peer.Name == port.Name && Read(() => peer.Pins[0].Name) == pin && PhysicalDeviceName(peer, true) == owner &&
                HasNativeNetworkCable(peer));
        }

        private static object[] ZeroConnectionTerminalsGate(IEnumerable<Function> functions)
        {
            return functions.OfType<Terminal>()
                .Where(t => IsNativePlacedFunction(t) &&
                    (t.Page == null || t.Page.PageType == DocumentType.Circuit || t.Page.PageType == DocumentType.Overview))
                .Select(ReadTerminalConnectionEvidence)
                .Where(row => !row.Spare && Symbol(row.Terminal) == "NWB1CPPO" && row.Terminal.Pins.Length == 1
                    ? !HasCabledNetworkRepresentation(row.Terminal)
                    : R05GateRules.HasZeroTerminalConnections(row.Spare, row.Internal, row.External))
                .Select(row => (object)new {
                    device = Device(row.Terminal), internalConnections = row.Internal, externalConnections = row.External,
                    repairHint = "Connect this terminal to its actual circuit and field endpoints. Set the spare designation only for an approved spare."
                }).ToArray();
        }

        private static bool IsPanelDrawing(Page page)
        {
            return page.PageType == DocumentType.PanelLayout || IsMountingPlatePage(page.Name);
        }

        private static Function[] PanpFunctionsInGroup(Group group)
        {
            var found = new List<Function>();
            if (group == null || !group.IsValid) return new Function[0];
            foreach (var child in group.SubPlacements)
            {
                if (child == null || !child.IsValid) continue;
                var nested = child as Group;
                if (nested != null) found.AddRange(PanpFunctionsInGroup(nested));
                else
                {
                    var fn = child as Function;
                    if (fn != null && Symbol(fn) == "PANP") found.Add(fn);
                }
            }
            return found.ToArray();
        }

        private static IEnumerable<Placement> OrdinaryPanelGraphics(IEnumerable<Placement> placements, bool skipArticles)
        {
            foreach (var item in placements)
            {
                if (!item.IsValid || !item.IsPlaced || item is ReportBlockReference || item is MacroBox)
                    continue;
                var group = item as Group;
                if (group == null) yield return item;
                else
                {
                    var children = group.SubPlacements;
                    var articles = skipArticles ? PanpFunctionsInGroup(group) : new Function[0];
                    var article = articles.Length == 1 ? Bounds.Of(articles[0].GetBoundingBox()) : null;
                    foreach (var nested in OrdinaryPanelGraphics(children, skipArticles))
                    {
                        var b = article == null ? null : Bounds.Of(nested.GetBoundingBox());
                        if (b == null || b.Left < article.Left - .01 || b.Bottom < article.Bottom - .01 ||
                            b.Right > article.Right + .01 || b.Top > article.Top + .01) yield return nested;
                    }
                }
            }
        }

        private static bool IsClosedPanelShape(Placement item)
        {
            return item is G.Rectangle || (item is G.PolyLine && ((G.PolyLine)item).Closed);
        }

        private static string[] HandDrawnPanelLabels(Placement[] graphics, Function[] plates)
        {
            Func<Placement, PanelShapeBounds> bounds = p => {
                var b = Bounds.Of(p.GetBoundingBox());
                return b == null ? null : new PanelShapeBounds(b.Left, b.Bottom, b.Right, b.Top);
            };
            var labels = graphics.OfType<G.Text>().Select(t => Tuple.Create(Read(() => t.Contents), t.Location.X, t.Location.Y));
            var lineRectangles = graphics.OfType<G.Line>().GroupBy(line => line.LayerId).SelectMany(layer =>
                PanelLineRectangles.Find(layer.Select(line =>
                    Tuple.Create(line.StartPoint.X, line.StartPoint.Y, line.EndPoint.X, line.EndPoint.Y))));
            var closed = graphics.Where(IsClosedPanelShape).Select(bounds).Concat(lineRectangles);
            return R05GateRules.HandDrawnLabels(closed, plates.Select(bounds), labels);
        }

        private sealed class PanelOutlineReadback
        {
            public string deviceTag, reason, macroSourceStatus, outlineEvidence;
            public int interiorGraphics;
            public int[] sourceRt6Variants = new int[0];
        }

        private static PanelOutlineReadback PanelOutline(Function placement, Dictionary<string, PanelMacroReadback> macros)
        {
            // A mounted article saves its RT=6 graphics in the same group (or an enclosing single-PANP
            // outer group in official vendor CAD macros) as its PANP.
            // The PANP's own GetGraphics() is always a rectangle, even on a correct detailed placement.
            var group = placement.Group;
            while (group != null && group.IsValid && group.Group != null && group.Group.IsValid &&
                PanpFunctionsInGroup(group.Group).Length == 1)
                group = group.Group;
            var outline = Bounds.Of(placement.GetBoundingBox());
            int details = 0;
            var directions = new HashSet<string>(StringComparer.Ordinal);
            bool shaped = false;
            if (group != null && group.IsValid && outline != null &&
                PanpFunctionsInGroup(group).Length == 1)
            {
                Action<G.GraphicalPlacement, Bounds, double, double> countGraphic = (gItem, b, dx, dy) =>
                {
                    if (gItem is G.TextBase || b == null) return;
                    double l = b.Left + dx, bot = b.Bottom + dy, r = b.Right + dx, t = b.Top + dy;
                    if (R05GateRules.HasInteriorDetail(outline.Left, outline.Bottom, outline.Right, outline.Top, l, bot, r, t))
                    {
                        details++;
                        var line = gItem as G.Line;
                        if (line == null) shaped = true;
                        else directions.Add(b.Width < .01 ? "vertical" : b.Height < .01 ? "horizontal" : "diagonal");
                    }
                    else if (gItem is G.PolyLine && ((G.PolyLine)gItem).NumberOfPoints > 4 &&
                        Enumerable.Range(0, ((G.PolyLine)gItem).NumberOfPoints).Select(((G.PolyLine)gItem).GetPointAt)
                        .Any(p => R05GateRules.HasInteriorDetail(outline.Left, outline.Bottom,
                            outline.Right, outline.Top, p.X + dx, p.Y + dy, p.X + dx, p.Y + dy)))
                    {
                        details++;
                        shaped = true;
                    }
                };
                foreach (var item in OrdinaryPanelGraphics(group.SubPlacements, false))
                {
                    var block = item as Block;
                    if (block != null)
                    {
                        // Vendor Data Portal 2D macros often embed a DXF/DWG drawing as a CAD Block whose
                        // sub-placements carry block-local coordinates and IsPlaced == false.
                        var blockBounds = Bounds.Of(block.GetBoundingBox());
                        if (blockBounds == null ||
                            blockBounds.Left < outline.Left - 1.0 || blockBounds.Right > outline.Right + 1.0 ||
                            blockBounds.Bottom < outline.Bottom - 1.0 || blockBounds.Top > outline.Top + 1.0)
                            continue;
                        var subs = block.SubPlacements.Where(s => s.IsValid).OfType<G.GraphicalPlacement>()
                            .Where(s => !(s is G.TextBase))
                            .Select(s => Tuple.Create(s, Bounds.Of(s.GetBoundingBox())))
                            .Where(pair => pair.Item2 != null).ToArray();
                        if (subs.Length == 0) continue;
                        double minX = subs.Min(pair => pair.Item2.Left);
                        double minY = subs.Min(pair => pair.Item2.Bottom);
                        double dx = blockBounds.Left - minX;
                        double dy = blockBounds.Bottom - minY;
                        foreach (var pair in subs) countGraphic(pair.Item1, pair.Item2, dx, dy);
                        continue;
                    }
                    var gItem = item as G.GraphicalPlacement;
                    if (gItem != null) countGraphic(gItem, Bounds.Of(gItem.GetBoundingBox()), 0, 0);
                }
            }
            // Bind the saved geometry to the exact native article variant; portable projects can
            // retain the embedded graphics after the authoring workstation's macro library is moved.
            var evidence = new PanelOutlineReadback { deviceTag = placement.Name, interiorGraphics = details,
                macroSourceStatus = "none", outlineEvidence = "unverified" };
            bool bound = false;
            foreach (var reference in placement.ArticleReferences)
            {
                var article = reference.Article;
                if (article == null || !article.IsValid || String.IsNullOrWhiteSpace(reference.PartNr)) continue;
                var candidates = new[] {
                    Tuple.Create(Read(() => article.Properties.ARTICLE_GROUPSYMBOLMACRO), true),
                    Tuple.Create(Read(() => article.Properties.ARTICLE_MACRO), false)
                };
                foreach (var candidate in candidates)
                {
                    string macro = candidate.Item1;
                    if (String.IsNullOrWhiteSpace(macro) || !macro.EndsWith(".ema", StringComparison.OrdinalIgnoreCase)) continue;
                    PanelMacroReadback source;
                    if (!macros.TryGetValue(macro, out source))
                        macros[macro] = source = ReadPanelMacro(placement.Page.Project, macro);
                    evidence.macroSourceStatus = source.status;
                    evidence.sourceRt6Variants = source.articlePlacementVariants;
                    string kind = R05GateRules.PanelMacroEvidence(source.status, source.articlePlacementVariants.Length,
                        candidate.Item2, details, shaped, directions.Count);
                    if (kind != null) { evidence.outlineEvidence = kind; bound = true; break; }
                }
                if (bound) break;
            }
            evidence.reason = R05GateRules.PanelOutlineFailure(bound, details, shaped, directions.Count);
            return evidence;
        }

        private static object[] FakeGraphicPanelOrLegendGate(Page[] pages)
        {
            var findings = new List<object>();
            var macros = new Dictionary<string, PanelMacroReadback>(StringComparer.OrdinalIgnoreCase);
            foreach (var page in pages.Where(IsPanelDrawing))
            {
                var graphics = OrdinaryPanelGraphics(page.AllFirstLevelPlacements, true).ToArray();
                int closedShapes = graphics.Count(IsClosedPanelShape);
                int lines = graphics.Count(item => item is G.Line);
                var texts = graphics.OfType<G.Text>().Select(item => Read(() => item.Contents)).ToArray();
                var truncated = texts.Where(R05GateRules.IsTruncatedPanelText).Distinct().ToArray();
                var articles = page.Functions.Where(item => IsNativePlacedFunction(item) && Symbol(item) == "PANP").ToArray();
                int panp = articles.Length;
                var labelled = HandDrawnPanelLabels(graphics, page.Functions.Where(f => Symbol(f) == "PAN").ToArray());
                bool nativeLegend = PanelLegendReferences(page).Any();
                foreach (var reason in R05GateRules.FakePanelReasons(panp, nativeLegend, closedShapes,
                    lines, texts.Length, truncated.Length != 0).Concat(R05GateRules.LabelledPanelReasons(labelled.Length)))
                    findings.Add(new {
                        page = page.Name, reason, panp, nativeLegend, closedShapes, lines, freeTexts = texts.Length,
                        truncatedText = truncated, handDrawnDeviceLabels = labelled,
                        repairHint = "Place native PANP, insert the native four-column enclosure legend, and split crowded layouts across cabinets or continuation pages."
                    });
                foreach (var placement in articles)
                {
                    var shape = PanelOutline(placement, macros);
                    if (shape.reason != null) findings.Add(new { page = page.Name, shape.deviceTag, shape.reason,
                        shape.interiorGraphics, shape.macroSourceStatus, shape.sourceRt6Variants, shape.outlineEvidence,
                        repairHint = "Bind the exact native article variant and place its detailed RT=6 macro; verify its saved interior graphics." });
                }
            }
            return findings.ToArray();
        }

        private sealed class BlackboxConnection
        {
            public string Page, Name, Pin, Local, Peer, ObjectId, PeerPage;
        }

        private static BlackboxConnection ReadBlackboxConnection(SymbolReference local, int localIndex, string localPin,
            SymbolReference peer, int peerIndex, string peerPin)
        {
            if (local == null || peer == null || !local.IsValid || !peer.IsValid || !local.IsPlaced ||
                !peer.IsPlaced || local.Equals(peer)) return null;
            var function = local as Function;
            if (function == null) return null;
            var peerFunction = peer as Function;
            var interruption = peer as InterruptionPoint;
            string peerName = peerFunction != null ? peerFunction.Name : interruption == null ? "" : interruption.Name;
            if (String.IsNullOrWhiteSpace(function.Name) || String.IsNullOrWhiteSpace(peerName)) return null;
            return new BlackboxConnection {
                Page = local.Page.Name, Name = function.Name, Pin = localPin, ObjectId = Id(local), PeerPage = peer.Page.Name,
                Local = String.Join("|", local.Page.Name, function.Name, localIndex.ToString(CultureInfo.InvariantCulture), localPin),
                Peer = String.Join("|", peer.Page.Name, peerName, peerIndex.ToString(CultureInfo.InvariantCulture), peerPin)
            };
        }

        private static bool IsInterfacePin(Function item)
        {
            string category = Read(() => item.FunctionCategory);
            return category == "DeviceEndTerminal" || category == "PLCTerminal";
        }

        private static bool IsElectricalIecFunction(Function item)
        {
            if (item is Terminal || item is TerminalStrip || item is PlugStrip || item is Cable ||
                item is ConnectionDefinitionPoint || item is Shield) return false;
            return R05GateRules.IsElectricalIecFunction(Read(() => item.SymbolVariant.SymbolLibraryName),
                Read(() => item.FunctionCategory), Symbol(item), item.Pins.Any(pin => pin.Type != Pin.ConnPointType.NonElectrical));
        }

        private static HashSet<string> OwnedPinIds(Function owner)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal) { Id(owner) };
            var box = owner as BoxedDevice;
            if (box != null)
                foreach (var pin in box.FunctionsInside.Where(f => IsNativePlacedFunction(f) && IsInterfacePin(f) &&
                    (f.Name == owner.Name || f.Name.StartsWith(owner.Name + ":", StringComparison.Ordinal))))
                    ids.Add(Id(pin));
            return ids;
        }

        private static object[] BlackboxStandardDeviceAbuseGate(Page[] pages, Connection[] wires,
            IDictionary<string, object> spec)
        {
            var projectOptions = spec == null ? null : MarkerValue(spec, "project") as IDictionary<string, object>;
            bool legacyInterfaces = projectOptions == null || !Object.Equals(MarkerValue(projectOptions, "allowLegacyReferenceInterfaces"), false);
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
            var circuitPages = pages.Where(item => IsNativeSchematic(item.PageType) &&
                CircuitPages.Contains(ReadMainPageNumber(item))).ToArray();
            // Multiple representations of a PLC may put the separately wired power connector on another page.
            // Index native PLC hosts and physically owned, live bus interfaces from the reopened model.
            var plcHosts = circuitPages.SelectMany(p => p.Functions.Where(f => IsNativePlacedFunction(f) &&
                f.IsMainFunction && !String.IsNullOrWhiteSpace(Read(() => f.Properties.FUNC_ARTICLE_PARTNR[1])) &&
                (f is PLC || (f is BoxedDevice && ((BoxedDevice)f).FunctionsInside.Any(pin =>
                    Symbol(pin) == "NWB1CPPO" && pin.Name.StartsWith(f.Name + ":", StringComparison.Ordinal) &&
                    linked[p.Name].Any(edge => edge.ObjectId == Id(pin))))))).ToLookup(f => f.Name, StringComparer.Ordinal);
            foreach (var page in circuitPages)
            {
                var devices = page.Functions.Where(IsNativePlacedFunction).ToArray();
                var boxes = devices.Where(item => Symbol(item) == "DC" &&
                    (item is BoxedDevice || Read(() => item.FunctionCategory) == "Blackbox")).ToArray();
                int iec = devices.Count(IsElectricalIecFunction);
                bool circuit = ReadMainPageNumber(page) <= 749;
                var interfaces = devices.Where(IsInterfacePin).ToArray();
                var pageEdges = linked[page.Name].ToArray();
                var accepted = new HashSet<string>(StringComparer.Ordinal);
                foreach (var box in boxes)
                {
                    string part = Read(() => box.Properties.FUNC_ARTICLE_PARTNR[1]);
                    var edges = pageEdges.Where(row => row.Name == box.Name ||
                        row.Name.StartsWith(box.Name + ":", StringComparison.Ordinal)).ToArray();
                    var owned = OwnedPinIds(box);
                    var wired = edges.Where(row => owned.Contains(row.ObjectId)).ToArray();
                    var pins = new HashSet<string>(wired.Where(row => !String.IsNullOrWhiteSpace(row.Pin))
                        .Select(row => row.Pin), StringComparer.Ordinal);
                    bool reviewedModule = !String.IsNullOrWhiteSpace(part) && reviewed[page.Name].Any(row =>
                        ArticleText(row, "tag", "deviceTag") == box.Name &&
                        ArticleText(row, "partNumber") == part &&
                        R05GateRules.IsVerifiedInterface(ArticleText(row, "role"),
                            ValuesFromInterface(row), pins));
                    bool servoEncoderInterface = !reviewedModule && iec >= 2 && !String.IsNullOrWhiteSpace(part) &&
                        pins.Count >= 4 && wired.Length >= 4 && wired.All(row => row.PeerPage == page.Name) &&
                        devices.Any(f => IsElectricalIecFunction(f) && Read(() => f.FunctionCategory) == "Motor") &&
                        (devices.Any(f => IsElectricalIecFunction(f) && Read(() => f.FunctionCategory) == "Motor" &&
                            String.Equals(f.Name, box.Name, StringComparison.OrdinalIgnoreCase)) ||
                         Read(() => box.Properties.FUNC_TEXT).IndexOf("编码器", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         Read(() => box.Properties.FUNC_TEXT).IndexOf("encoder", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         Read(() => box.Properties.FUNC_TEXT).IndexOf("geber", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         Read(() => box.Properties.FUNC_TEXT).IndexOf("エンコーダ", StringComparison.OrdinalIgnoreCase) >= 0);
                    bool verifiedInterface = reviewedModule || servoEncoderInterface;
                    bool reference = legacyInterfaces && R05GateRules.MatchesReferenceInterface(page.Name, box.Name, part,
                        edges.Select(row => row.Local + " > " + row.Peer));
                    bool network = interfaces.Any(pin => owned.Contains(Id(pin)) && Symbol(pin) == "NWB1CPPO" &&
                        wired.Any(row => row.ObjectId == Id(pin)));
                    string reason = R05GateRules.BlackboxEvidenceFailure(box.Name, iec, circuit,
                        box.Pins.Length, wired.Length, verifiedInterface, reference);
                    if (reason == null)
                    {
                        bool verified = verifiedInterface || network || (!String.IsNullOrWhiteSpace(part) &&
                            R05GateRules.HasKnownModuleInterface(box.Name, pins.Count));
                        accepted.UnionWith(R05GateRules.AcceptedInterfacePins(verified, reference,
                            wired.Select(row => row.ObjectId), edges.Select(row => row.ObjectId)));
                        continue;
                    }
                    findings.Add(new {
                        page = page.Name, deviceTag = box.Name, partNumber = part, reason,
                        symbol = "DC", standardIecSymbols = iec, ownedConnectedPins = pins.ToArray(),
                        repairHint = reason == "floatingBlackboxDevice" ?
                            "Connect the device's own native pins on this page, including required feed and return, and use the correct IEC function." :
                            "Use the native IEC schematic DSL: AddBreaker, AddMotor3Phase, AddSolenoidValve, AddCoil, AddContactNO/NC, AddPushButton, AddEmergencyStop, AddPilotLamp or AddSensor3Wire."
                    });
                }
                if (!circuit || iec != 0 || interfaces.Length == 0) continue;
                // A real PLC may also have deliberately unused ports; only its native owned connection points qualify.
                foreach (var plc in devices.OfType<PLC>().Where(f => plcHosts[f.Name].Any()))
                {
                    var owned = new HashSet<string>(plc.PLCTerminals.Where(IsNativePlacedFunction).Select(Id), StringComparer.Ordinal);
                    var ports = interfaces.Where(pin => Read(() => pin.FunctionCategory) == "PLCTerminal" &&
                        (owned.Contains(Id(pin)) || (pin.Name.StartsWith(plc.Name + ":", StringComparison.Ordinal) &&
                        (Read(() => Id(pin.ParentFunction)) == Id(plc) || plc.IsPointInsideLogicalArea(pin.Location))))).ToArray();
                    if (ports.Any(pin => pageEdges.Any(row => row.ObjectId == Id(pin))))
                        accepted.UnionWith(ports.Select(Id));
                }
                var crossPage = interfaces.Where(pin => !accepted.Contains(Id(pin)) && Symbol(pin) == "DCP")
                    .GroupBy(pin => PhysicalDeviceName(pin, true), StringComparer.Ordinal);
                foreach (var group in crossPage)
                {
                    bool remoteHost = plcHosts[group.Key].Any(f => f.Page.Name != page.Name);
                    var ports = new HashSet<string>(group.Select(Id), StringComparer.Ordinal);
                    var feeds = pageEdges.Where(e => ports.Contains(e.ObjectId) && e.PeerPage != page.Name).ToArray();
                    if (R05GateRules.HasRemoteInterface(remoteHost, feeds.Select(e => e.Pin)))
                        accepted.UnionWith(feeds.Select(e => e.ObjectId));
                }
                var orphan = interfaces.Where(pin => !accepted.Contains(Id(pin))).Select(pin => pin.Name).Distinct().ToArray();
                bool accessoryOnly = devices.All(f => boxes.Contains(f) || f is PLC || f is Terminal ||
                    f is TerminalStrip || f is PlugStrip || f is Shield || f is ConnectionDefinitionPoint ||
                    f is Cable || IsInterfacePin(f));
                if (R05GateRules.IsStickFigureCircuit(accessoryOnly, iec, interfaces.Length, orphan.Length))
                    findings.Add(new { page = page.Name, reason = "stickFigureOnlyCircuitPage", standardIecSymbols = iec,
                        unverifiedEndpoints = orphan, repairHint = "Draw the real IEC devices and their complete circuits, or bind verified native pins to a reviewed module, PLC or network interface." });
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
                string face = ArticleText(device, "mountingFace", "mounting");
                bool external = new[] { "柜门", "设备现场", "door", "field", "enclosure-wall" }.Contains(face,
                    StringComparer.OrdinalIgnoreCase);
                if (panel ? !IsInCabinetFace(face) : !external) continue;
                string tag = (MarkerValue(device, "tag") as string ?? "").Trim();
                if (tag.Length == 0)
                    tag = (MarkerValue(device, "deviceTag") as string ?? "").Trim();
                if (tag.StartsWith("=", StringComparison.Ordinal) || tag.StartsWith("+", StringComparison.Ordinal))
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
            bool physicalStrip = item is TerminalStrip && IsNativePlacedFunction(item);
            return item.IsMainFunction && (IsNativeElectricalContent(item) || physicalStrip) && !IsSpare(item) &&
                !(item is Cable) && !(item is Terminal) && CircuitPages.Contains(ReadMainPageNumber(item.Page)) &&
                (IsNativeSchematic(item.Page.PageType) || item.Page.PageType == DocumentType.Overview ||
                    item.Page.PageType == DocumentType.Topology);
        }

        private static string LocalCabinetTag(string tag)
        {
            return "+" + NativeCabinet(tag) + "-" + DeviceTagWithinCabinet(tag);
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
            cabinets.UnionWith(installed.Select(NativeCabinet).Where(c => c.Length != 0));
            var doorTags = new HashSet<string>(functions.Where(item =>
                item.Page != null &&
                R05GateRules.IsDoorPanelPage(ReadMainPageNumber(item.Page), item.Page.Name,
                    Read(() => item.Page.Properties.PAGE_NOMINATIOMN)) &&
                IsNativePanelDevice(item)).Select(item => item.Name), comparer);
            var mains = functions.Where(IsSchematicCabinetDevice).ToArray();
            var additionalCabinets = mains.Where(f => !doorTags.Contains(f.Name) && !excluded.Contains(f.Name) &&
                !excluded.Contains(LocalCabinetTag(f.Name)) && R05GateRules.IsCabinetPowerMain(f.Name,
                    NativeCabinet(f.Name), NativeCabinet(f.Page.Name))).Select(f => NativeCabinet(f.Name));
            cabinets.UnionWith(additionalCabinets);
            // A strip can be unplaced itself while its real terminals are distributed across schematic pages.
            var strips = functions.OfType<Terminal>().Where(t => IsNativeSchematic(t.Page.PageType) &&
                CircuitPages.Contains(ReadMainPageNumber(t.Page)) && !IsSpare(t)).Select(t => t.TerminalStrip)
                .Where(s => s != null && s.IsValid).Select(s => s.Name)
                .Concat(functions.OfType<TerminalStrip>().Where(IsSchematicCabinetDevice).Select(s => s.Name))
                .Where(tag => !String.IsNullOrWhiteSpace(tag) && !excluded.Contains(tag) &&
                    !excluded.Contains(LocalCabinetTag(tag))).Distinct(comparer).ToArray();
            cabinets.UnionWith(strips.Select(NativeCabinet).Where(c => c.Length != 0));
            var schematic = new HashSet<string>(mains.Select(f => f.Name)
                .Concat(strips).Where(tag => cabinets.Contains(NativeCabinet(tag)) &&
                    (installed.Contains(tag) || installed.Contains(LocalCabinetTag(tag)) ||
                     (!doorTags.Contains(tag) && !excluded.Contains(tag) && !excluded.Contains(LocalCabinetTag(tag))))), comparer);
            return cabinets.OrderBy(cabinet => cabinet, comparer).Select(cabinet => {
                Page[] pages;
                var placed = panels.TryGetValue(cabinet, out pages) ? pages.SelectMany(page => page.Functions)
                    .Where(IsNativePanelDevice).Select(item => item.Name).ToArray() : new string[0];
                var native = schematic.Where(tag => comparer.Equals(NativeCabinet(tag), cabinet)).ToArray();
                var planned = installed.Where(tag => comparer.Equals(NativeCabinet(tag), cabinet));
                return R05GateRules.MeasurePlannedPanelCoverage(cabinet, native, planned, placed, minimum);
            }).ToArray();
        }
    }
}
