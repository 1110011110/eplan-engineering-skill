using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanStandardGenerators
    {
        private sealed class AutoNetworkLink
        {
            public IDictionary<string, object> Input;
            public string SwitchSide, SwitchPort, RemoteId, RemotePort;
            public Function SwitchFunction;
            public PointD SwitchPoint, RemotePoint;
            public double CardWidth, CardHeight, CaptionWidth;
            public bool Right;
            public PointD[] Route;
        }

        private static void AutoNetwork(Drawing drawing)
        {
            var spec = drawing.Spec.Value;
            if (Values(spec, "wireRoutes").Any() || Values(spec, "valveCables").Any())
                throw new ArgumentException("Network auto layout takes reviewed topology only. Use explicit layout for other wiring.");
            string switchId = Name(spec, "switchId");
            if (switchId.Length == 0)
            {
                AutoDirectNetwork(drawing);
                return;
            }
            var placement = Table(spec, "placements").SingleOrDefault();
            if (placement == null || Required(placement, "id") != switchId ||
                Required(placement, "deviceId") != switchId ||
                new[] { "x", "y", "box" }.Any(key => Has(placement, key)))
                throw new ArgumentException("Network auto layout requires one reviewed switch macro placement without page coordinates.");
            var links = ReadAutoNetworkLinks(drawing, switchId);
            var anchors = ReadSwitchAnchors(spec).ToDictionary(item => Required(item, "port"), StringComparer.Ordinal);
            var mappedPorts = Table(placement, "macroPorts").Where(row => Name(row, "symbol") == "NWB1CPPO")
                .ToDictionary(row => Required(row, "pin"), row => Required(row, "id"), StringComparer.Ordinal);
            bool localOffsets = anchors.Values.Any(anchor => Boolean(anchor, "local", false));
            if (anchors.Values.Any(anchor => Boolean(anchor, "local", false) != localOffsets) ||
                anchors.Keys.Any(mappedPorts.ContainsKey) ||
                (!localOffsets && anchors.Keys.Any(key => links.All(link => link.SwitchPort != key))))
                throw new ArgumentException("Use one anchor convention and one physical location for each linked switch port.");

            var area = ReadPowerArea(drawing.Page);
            var origin = NetworkMacroOrigin(drawing, placement, area, switchId, localOffsets);
            var placedRow = new Dictionary<string, object>(placement, StringComparer.Ordinal) { { "x", origin.X }, { "y", origin.Y } };
            var prior = new HashSet<string>(drawing.Page.AllFirstLevelPlacements.Select(Id), StringComparer.Ordinal);
            var existingFunctions = new HashSet<string>(drawing.Page.Functions.Select(Id), StringComparer.Ordinal);
            Place(drawing, placedRow);
            var macroFunctions = drawing.Page.Functions.Where(item => !existingFunctions.Contains(Id(item)) &&
                !(item is ConnectionDefinitionPoint)).ToArray();
            if (!drawing.InsertedMacros.Contains(switchId))
                throw new InvalidOperationException("Network auto layout requires an approved native physical switch macro.");
            if (links.Any(link => drawing.Functions.ContainsKey(link.RemoteId)))
                throw new ArgumentException("A remote device ID conflicts with a native switch macro placement alias.");
            var placed = drawing.Page.AllFirstLevelPlacements.Where(item => !prior.Contains(Id(item))).ToArray();
            var body = placed.Where(item => !(item is G.TextBase) &&
                (!(item is Function) || item.Equals(drawing.Functions[switchId])))
                .SelectMany(item => item.GetBoundingBox() ?? new PointD[0]).ToArray();
            if (body.Length < 2)
                throw new InvalidOperationException("The physical switch macro must have readable drawing bounds.");
            double xmin = body.Min(point => point.X), xmax = body.Max(point => point.X);
            if (xmax - xmin <= area.Grid)
                throw new InvalidOperationException("The physical switch macro must have a measurable body.");

            foreach (var link in links)
            {
                string mappedId;
                Dictionary<string, object> anchor;
                if (mappedPorts.TryGetValue(link.SwitchPort, out mappedId))
                {
                    SymbolReference embedded;
                    if (!drawing.Functions.TryGetValue(mappedId, out embedded) || !(embedded is Function))
                        throw new InvalidOperationException("The reviewed macro port could not be read: " + link.SwitchPort + ".");
                    link.SwitchFunction = (Function)embedded;
                    link.SwitchPoint = AbsolutePin(link.SwitchFunction, 0);
                }
                else if (anchors.TryGetValue(link.SwitchPort, out anchor))
                {
                    var direction = Required(anchor, "side") == "left" ? PinBase.Directions.Left : PinBase.Directions.Right;
                    link.SwitchPoint = new PointD(origin.X + Number(anchor, "dx"), origin.Y + Number(anchor, "dy"));
                    link.SwitchFunction = CreateAutoNetworkPort(drawing, link.Input, switchId, link.SwitchPort,
                        link.SwitchSide, link.SwitchPoint, direction, null);
                }
                else
                    throw new ArgumentException("Supply a reviewed native or asset-local switch port anchor: " + link.SwitchPort + ".");
                var function = link.SwitchFunction;
                if (function.Pins.Length != 1 || function.Pins[0].Name != link.SwitchPort)
                    throw new InvalidOperationException("Native port identity is incomplete or ambiguous: " + link.SwitchPort + ".");
                if (mappedId != null)
                    ConfigureAutoNetworkEmbeddedPort(drawing, link, switchId);
                var facing = function.Pins[0].Direction;
                if (facing != PinBase.Directions.Left && facing != PinBase.Directions.Right)
                    throw new ArgumentException("Network auto layout requires exposed horizontal switch ports.");
                link.Right = facing == PinBase.Directions.Right;
                RequireNetworkPoint(area, link.SwitchPoint);
                if (Math.Abs(link.SwitchPoint.X - (link.Right ? xmax : xmin)) > Math.Max(.5, .5 * area.Grid))
                    throw new ArgumentException("The reviewed switch port must lie at the exposed macro edge: " + link.SwitchPort + ".");
                if (link.SwitchPoint.Y < body.Min(point => point.Y) || link.SwitchPoint.Y > body.Max(point => point.Y))
                    throw new ArgumentException("The reviewed switch port lies outside the macro body: " + link.SwitchPort + ".");
                if (!Near(AbsolutePin(function, 0).X, link.SwitchPoint.X) ||
                    !Near(AbsolutePin(function, 0).Y, link.SwitchPoint.Y))
                    throw new InvalidOperationException("EPLAN adjusted the switch port away from its checked anchor: " + link.SwitchPort + ".");
            }

            var usedPins = new HashSet<string>(links.Select(link => Id(link.SwitchFunction)), StringComparer.Ordinal);
            if (usedPins.Count != links.Length ||
                links.Any(link => links.Any(other => other != link && Near(other.SwitchPoint.X, link.SwitchPoint.X) &&
                    Near(other.SwitchPoint.Y, link.SwitchPoint.Y))) || macroFunctions.Any(item =>
                !item.Equals(drawing.Functions[switchId]) && !usedPins.Contains(Id(item)) &&
                (!IsSwitchAuxiliaryPin(item) || !BelongsToSwitch(item, (Function)drawing.Functions[switchId]))))
                throw new ArgumentException("The switch macro contains a separate electrical device not represented by the local network topology.");
            // The generic macro importer cannot identify an RJ45 child tag before the reviewed port mapping.
            drawing.Missing.RemoveAll(message => message == switchId + ": macro contains additional identities requiring review.");
            foreach (bool right in new[] { false, true })
            {
                var side = links.Where(link => link.Right == right).OrderBy(link => link.SwitchPoint.Y).ToArray();
                if (side.Length != 0)
                    PlanNetworkSide(side, area, right ? xmax : xmin);
            }

            foreach (var link in links)
            {
                string remoteSide = link.SwitchSide == "source" ? "target" : "source";
                var card = new Dictionary<string, object> {
                    { "x", link.Right ? link.RemotePoint.X : link.RemotePoint.X - link.CardWidth },
                    { "y", link.RemotePoint.Y - link.CardHeight / 2 },
                    { "width", link.CardWidth }, { "height", link.CardHeight }
                };
                var facing = link.Right ? PinBase.Directions.Left : PinBase.Directions.Right;
                var peer = Name(link.Input, "trunkTag").Length == 0
                    ? (SymbolReference)CreateAutoNetworkPort(drawing, link.Input, link.RemoteId, link.RemotePort,
                        remoteSide, link.RemotePoint, facing, card)
                    : PlaceNetworkTrunk(drawing, link.Input, link.RemotePoint, facing);
                var source = link.SwitchSide == "source" ? link.SwitchFunction : peer;
                var target = link.SwitchSide == "source" ? peer : link.SwitchFunction;
                var vertices = link.SwitchSide == "source" ? link.Route : link.Route.Reverse().ToArray();
                var a = AbsolutePin(source, 0); var b = AbsolutePin(target, 0);
                if (!Near(a.X, vertices[0].X) || !Near(a.Y, vertices[0].Y) ||
                    !Near(b.X, vertices[vertices.Length - 1].X) || !Near(b.Y, vertices[vertices.Length - 1].Y))
                    throw new InvalidOperationException("Native port readback disagrees with the planned orthogonal route.");
                NativePath(drawing, vertices);
                var cableInput = new Dictionary<string, object>(link.Input, StringComparer.Ordinal);
                cableInput["cableSegment"] = Enumerable.Range(0, vertices.Length - 1)
                    .Where(i => Near(vertices[i].Y, vertices[i + 1].Y))
                    .OrderByDescending(i => Math.Abs(vertices[i + 1].X - vertices[i].X)).First();
                string tag = Name(link.Input, "cableTag");
                if (tag.Length == 0)
                    tag = drawing.Spec.Counter + "W_" +
                        PortName(drawing, Required(link.Input, "sourceDeviceId"), Required(link.Input, "sourcePort")) + "_" +
                        PortName(drawing, Required(link.Input, "targetDeviceId"), Required(link.Input, "targetPort"));
                NativeNetworkCable(drawing, cableInput, drawing.Tag(tag), Required(link.Input, "cableType"), vertices);
                Expect(drawing, source, 0, target, 0);
                string core = Name(link.Input, "core");
                string sourceKey = Id(source) + ":0", targetKey = Id(target) + ":0";
                drawing.ExpectedCableConnections.Add(Tuple.Create(sourceKey, targetKey, drawing.Cables.Last(),
                    core.Length == 0 ? "ETH" : core));
            }
            HideRepeatedNetworkBusCaptions(drawing);
            foreach (var placementObject in drawing.Page.AllFirstLevelPlacements)
                foreach (var point in placementObject.GetBoundingBox() ?? new PointD[0])
                    RequireNetworkPoint(area, point);
            drawing.LayoutEvidence = new { mode = "auto", frame = area.Frame, grid = area.Grid,
                workingArea = new { left = area.Left, right = area.Right, bottom = area.Bottom, top = area.Top },
                links = links.Select(link => new { switchPort = link.SwitchPort, endpoint = link.RemoteId,
                    endpointPort = link.RemotePort, nativeSwitchPin = new { x = link.SwitchPoint.X, y = link.SwitchPoint.Y },
                    nativeEndpointPin = new { x = link.RemotePoint.X, y = link.RemotePoint.Y },
                    route = link.Route.Select(point => new { x = point.X, y = point.Y }).ToArray() }).ToArray(),
                unusedNativeMacroPins = macroFunctions.Where(item => !item.Equals(drawing.Functions[switchId]) &&
                    !usedPins.Contains(Id(item))).Sum(item => item.Pins.Length),
                expectedConnections = drawing.ExpectedConnections.Count };
        }

        private static Dictionary<string, object>[] ReadSwitchAnchors(IDictionary<string, object> spec)
        {
            return Table(spec, "switchPortAnchors").Select(row =>
            {
                bool local = Has(row, "x") || Has(row, "y");
                if (local && (!Has(row, "x") || !Has(row, "y") || Has(row, "dx") || Has(row, "dy")))
                    throw new ArgumentException("Use either x/y or dx/dy for each switch port anchor.");
                string side = Required(row, "side");
                if (side != "left" && side != "right")
                    throw new ArgumentException("Switch port anchors require a verified left or right macro edge.");
                return new Dictionary<string, object>
                {
                    { "port", Required(row, "port") }, { "side", side }, { "evidence", Required(row, "evidence") },
                    { "dx", Number(row, local ? "x" : "dx") }, { "dy", Number(row, local ? "y" : "dy") },
                    { "local", local }
                };
            }).ToArray();
        }

        private static PointD NetworkMacroOrigin(Drawing drawing, IDictionary<string, object> placement, PowerArea area,
            string switchId, bool localOffsets)
        {
            double centerX = (area.Left + area.Right) / 2, centerY = (area.Bottom + area.Top) / 2;
            if (!localOffsets)
                return new PointD(area.Snap(centerX), area.Snap(centerY));

            // Generated anchors use the physical lower-left macro handle at (0,0).
            string path = MacroPath(drawing.Project, placement, Device(drawing, switchId), "schematicMacroPath");
            if (path.Length == 0 || !File.Exists(path) || Integer(placement, "representationType", 1) != 1)
                throw new ArgumentException("Macro-local x/y anchors require a local MultiLine switch macro.");
            using (var macro = new WindowMacro())
            {
                macro.Open(Path.GetFullPath(path), drawing.Project, WindowMacro.Enums.RepresentationType.MultiLine,
                    Integer(placement, "macroVariant", 0), false);
                PointD size = macro.Size;
                double x = area.Snap(centerX - size.X / 2);
                double y = area.Snap(centerY - size.Y / 2);
                double powerClearance = Math.Max(16, 4 * area.Grid);
                y = Math.Max(y, area.Grid * Math.Ceiling((area.Bottom + powerClearance) / area.Grid));
                area.RequireInside(new PointD(x, y));
                area.RequireInside(new PointD(x + size.X, y + size.Y));
                return new PointD(x, y);
            }
        }

        private static AutoNetworkLink[] ReadAutoNetworkLinks(Drawing drawing, string switchId)
        {
            var spec = drawing.Spec.Value;
            var cards = Table(spec, "endpointCards").ToDictionary(item => Required(item, "deviceId"), StringComparer.Ordinal);
            if (cards.Values.Any(item => Has(item, "x") || Has(item, "y")))
                throw new ArgumentException("Endpoint cards take display dimensions without coordinates.");
            var ports = new HashSet<string>(StringComparer.Ordinal);
            var remotes = new HashSet<string>(StringComparer.Ordinal);
            var links = new List<AutoNetworkLink>();
            foreach (var link in Table(spec, "links"))
            {
                string source = Required(link, "sourceDeviceId"), target = Required(link, "targetDeviceId");
                if ((source == switchId) == (target == switchId))
                    throw new ArgumentException("Network auto layout supports a single switch star with one link per endpoint card.");
                if (new[] { "sourceX", "sourceY", "targetX", "targetY", "sourceCard", "targetCard",
                    "sourceVariant", "targetVariant", "corners", "cableSegment" }.Any(key => Has(link, key)))
                    throw new ArgumentException("Remove manual network port coordinates, variants, cards and route corners in auto mode.");
                Required(link, "portEvidence");
                Required(link, "cableType");
                string side = source == switchId ? "source" : "target";
                string remoteId = source == switchId ? target : source;
                string remotePin = Required(link, source == switchId ? "targetPort" : "sourcePort");
                string port = Required(link, side + "Port");
                var remote = Device(drawing, remoteId);
                string location = Name(remote, "cabinet");
                string tag = Required(remote, "tag", "deviceTag");
                bool crossCabinet = location.Length != 0 && !String.Equals(location, drawing.Spec.Cabinet, StringComparison.OrdinalIgnoreCase);
                if (Name(link, "trunkTag").Length != 0 && !crossCabinet)
                    throw new ArgumentException("A paired network trunk must identify the actual remote cabinet: " + remoteId + ".");
                if (Name(link, "trunkTag").Length == 0 && crossCabinet &&
                    (!tag.StartsWith("=", StringComparison.Ordinal) || tag.IndexOf("+" + location + "-", StringComparison.OrdinalIgnoreCase) < 0))
                    throw new ArgumentException("Provide the reviewed full device tag for a network endpoint in another cabinet: " + remoteId + ".");
                if (!ports.Add(port) || !remotes.Add(remoteId))
                    throw new ArgumentException("Each physical switch port and endpoint card must appear once.");
                IDictionary<string, object> card;
                cards.TryGetValue(remoteId, out card);
                links.Add(new AutoNetworkLink { Input = link, SwitchSide = side, SwitchPort = port, RemoteId = remoteId,
                    RemotePort = remotePin, CardWidth = card == null ? 40 : Positive(card, "widthMm"),
                    CardHeight = card == null ? 18 : Positive(card, "heightMm"),
                    CaptionWidth = 1.7 * First(remote, "name", "description").Length });
            }
            if (links.Count == 0 || links.Count > 16 || cards.Keys.Any(id => !remotes.Contains(id)))
                throw new ArgumentException("Supply one to sixteen reviewed switch links and optional cards only for those endpoints.");
            return links.ToArray();
        }

        private static bool IsSwitchAuxiliaryPin(Function item)
        {
            string symbol = item.SymbolVariant.SymbolName;
            return !item.IsMainFunction && item.Pins.Length == 1 &&
                (symbol == "NWB1CPPO" || symbol == "DCP" || symbol == "DCPP3");
        }

        private static bool BelongsToSwitch(Function item, Function main)
        {
            return item.Name == main.Name || item.Name.StartsWith(main.Name + ":", StringComparison.OrdinalIgnoreCase);
        }

        private static void AutoDirectNetwork(Drawing drawing)
        {
            var spec = drawing.Spec.Value;
            if (Table(spec, "placements").Any())
                throw new ArgumentException("A coordinate-free direct network uses actual connection records and endpoint cards.");
            var links = Table(spec, "links").ToArray();
            if (links.Length == 0 || links.Length > 16)
                throw new ArgumentException("Direct network auto layout supports one to sixteen checked links per page.");
            var cards = Table(spec, "endpointCards").ToDictionary(row => Required(row, "deviceId"), StringComparer.Ordinal);
            var placed = new HashSet<string>(StringComparer.Ordinal);
            var area = ReadPowerArea(drawing.Page);
            double rowHeight = cards.Count == 0 ? 18 : Math.Max(18, cards.Values.Max(card => Positive(card, "heightMm")));
            double pitch = area.Grid * Math.Ceiling((rowHeight + 2 * area.Grid) / area.Grid);
            double y = area.Snap((area.Bottom + area.Top + (links.Length - 1) * pitch) / 2);
            double firstX = area.Snap(area.Left + (area.Right - area.Left) * .36);
            double lastX = area.Snap(area.Right - (area.Right - area.Left) * .36);
            var routes = new List<object>();
            foreach (var link in links)
            {
                Required(link, "portEvidence");
                string type = Required(link, "cableType");
                string sourceId = Required(link, "sourceDeviceId"), targetId = Required(link, "targetDeviceId");
                string sourcePort = Required(link, "sourcePort"), targetPort = Required(link, "targetPort");
                bool hasTrunk = Name(link, "trunkTag").Length != 0;
                bool sourceLocal = InNetworkCabinet(drawing, sourceId), targetLocal = InNetworkCabinet(drawing, targetId);
                if (sourceId == targetId || (hasTrunk ? sourceLocal == targetLocal : !sourceLocal || !targetLocal))
                    throw new ArgumentException("A direct link needs two local devices or a local device and its verified cross-cabinet interruption.");
                var sourcePoint = new PointD(firstX, y);
                var targetPoint = new PointD(lastX, y);
                SymbolReference source = sourceLocal
                    ? PlaceDirectNetworkCard(drawing, link, cards, placed, sourceId, sourcePort, "source", sourcePoint)
                    : PlaceNetworkTrunk(drawing, link, sourcePoint, PinBase.Directions.Right);
                SymbolReference target = targetLocal
                    ? PlaceDirectNetworkCard(drawing, link, cards, placed, targetId, targetPort, "target", targetPoint)
                    : PlaceNetworkTrunk(drawing, link, targetPoint, PinBase.Directions.Left);
                var vertices = new[] { AbsolutePin(source, 0), AbsolutePin(target, 0) };
                NativePath(drawing, vertices);
                string tag = Name(link, "cableTag");
                if (tag.Length == 0)
                    tag = drawing.Spec.Counter + "W_" + PortName(drawing, sourceId, sourcePort) + "_" + PortName(drawing, targetId, targetPort);
                NativeNetworkCable(drawing, link, drawing.Tag(tag), type, vertices);
                Expect(drawing, source, 0, target, 0);
                string core = Name(link, "core");
                drawing.ExpectedCableConnections.Add(Tuple.Create(Id(source) + ":0", Id(target) + ":0",
                    drawing.Cables.Last(), core.Length == 0 ? "ETH" : core));
                routes.Add(new { source = sourceId, sourcePort = sourcePort, target = targetId, targetPort = targetPort,
                    trunk = hasTrunk ? Required(link, "trunkTag") : null, y = y });
                y -= pitch;
            }
            if (cards.Keys.Any(id => !placed.Contains(id)))
                throw new ArgumentException("A direct network card must identify a physical local endpoint.");
            HideRepeatedNetworkBusCaptions(drawing);
            foreach (var placement in drawing.Page.AllFirstLevelPlacements)
                foreach (var point in placement.GetBoundingBox())
                    area.RequireInside(point);
            drawing.LayoutEvidence = new { mode = "auto", topology = "direct-network", frame = area.Frame, links = routes.ToArray(),
                expectedConnections = drawing.ExpectedConnections.Count };
        }

        private static bool InNetworkCabinet(Drawing drawing, string id)
        {
            string location = Name(Device(drawing, id), "cabinet");
            return location.Length == 0 || String.Equals(location, drawing.Spec.Cabinet, StringComparison.OrdinalIgnoreCase);
        }

        private static void HideRepeatedNetworkBusCaptions(Drawing drawing)
        {
            foreach (var port in drawing.Page.Functions.Where(item => item.SymbolVariant.SymbolName == "NWB1CPPO"))
            {
                var unwanted = port.PropertyPlacements.Where(item => item.DisplayedProperty.AsInt == 20308 ||
                    item.DisplayedProperty.AsInt == 20338).ToArray();
                if (unwanted.Length == 0) continue;
                port.SwitchLocalPropertyPlacements(true);
                foreach (var label in port.PropertyPlacements.Where(item => item.DisplayedProperty.AsInt == 20308 ||
                    item.DisplayedProperty.AsInt == 20338).ToArray())
                    label.Remove();
            }
            EplanApiToolkit.CleanMacroMetadata(drawing.Page.AllFirstLevelPlacements, text =>
                text is G.Text && new[] { MacroLabel(text), text.Contents.GetStringToDisplay(ISOCode.Language.L_zh_CN) }
                    .Select(value => (value ?? "").Trim()).Any(value => String.Equals(value, "其它总线系统", StringComparison.Ordinal) ||
                        String.Equals(value, "其他总线系统", StringComparison.Ordinal) ||
                        String.Equals(value, "Other bus systems", StringComparison.OrdinalIgnoreCase)));
        }

        private static SymbolReference PlaceDirectNetworkCard(Drawing drawing, IDictionary<string, object> link,
            IDictionary<string, IDictionary<string, object>> cards, HashSet<string> placed, string id, string pin, string side, PointD anchor)
        {
            if (!placed.Add(id))
                throw new ArgumentException("A direct network page must present one peer per physical endpoint card. Split the repeated endpoint into distinct pages.");
            IDictionary<string, object> dimensions;
            cards.TryGetValue(id, out dimensions);
            double width = dimensions == null ? 40 : Positive(dimensions, "widthMm");
            double height = dimensions == null ? 18 : Positive(dimensions, "heightMm");
            bool left = side == "source";
            return CreateAutoNetworkPort(drawing, link, id, pin, side, anchor,
                left ? PinBase.Directions.Right : PinBase.Directions.Left, new Dictionary<string, object> {
                    { "x", left ? anchor.X - width : anchor.X }, { "y", anchor.Y - height / 2 },
                    { "width", width }, { "height", height },
                    { "main", dimensions != null && Boolean(dimensions, "main", false) }
                });
        }

        private static SymbolReference PlaceNetworkTrunk(Drawing drawing, IDictionary<string, object> link,
            PointD anchor, PinBase.Directions facing)
        {
            string tag = Required(link, "trunkTag");
            if (!Regex.IsMatch(tag, @"^=[^+/]+\+[^-/]+-[^/]+$"))
                throw new ArgumentException("A cross-cabinet trunk needs a shared complete native interruption tag.");
            int variant = Enumerable.Range(0, 8).First(index => {
                var pins = Variant(drawing, "SPECIAL", "BPIN", index).ConnectionPoints;
                return pins.Length == 1 && pins[0].Direction == facing;
            });
            var point = SymbolReference.Create(Variant(drawing, "SPECIAL", "BPIN", variant), drawing.Page) as InterruptionPoint;
            if (point == null)
                throw new InvalidOperationException("The selected symbol does not create a native interruption point.");
            point.Location = anchor;
            point.Name = tag;
            point.IsStarSource = false;
            var read = AbsolutePin(point, 0);
            point.Location = new PointD(anchor.X + anchor.X - read.X, anchor.Y + anchor.Y - read.Y);
            if (Boolean(link, "targetIndustrialLabels", false) || Name(Object(link, "targetCard"), "cardStyle") == "industrial")
                ApplyInterruptionLabelStyle(point, facing == PinBase.Directions.Right ? "horizontalRight" : "horizontalLeft");
            return point;
        }

        private static void ConfigureAutoNetworkEmbeddedPort(Drawing drawing, AutoNetworkLink link, string switchId)
        {
            var port = link.SwitchFunction;
            if (port.SymbolVariant.SymbolName != "NWB1CPPO")
                throw new InvalidOperationException("The selected native macro endpoint is not an RJ45 port.");
            port.Name = drawing.Tag(Required(Device(drawing, switchId), "tag", "deviceTag"));
            port.IsMainFunction = false;
            port.ManualPlacementType = DocumentTypeManager.DocumentType.Circuit;
            port.Properties.FUNC_CONNECTIONDESIGNATION[1] = link.SwitchPort;
            string ip = Name(link.Input, link.SwitchSide + "Ip");
            if (ip.Length != 0) port.Properties.FUNC_PLC_BUS_ADDRESS = ip;
            if (Has(link.Input, "busSystem")) port.Properties.FUNC_PLC_BUSSYSTEM = Integer(link.Input, "busSystem", 0);
            if (!port.PropertyPlacements.Any(item => item.DisplayedProperty.AsInt == 20301))
                EplanApiToolkit.ShowProperty(port, Property(20301), new PointD(4, -2), 1.4,
                    G.TextBase.JustificationType.TopLeft);
        }

        private static Function CreateAutoNetworkPort(Drawing drawing, IDictionary<string, object> input, string id,
            string pin, string side, PointD point, PinBase.Directions facing, IDictionary<string, object> card)
        {
            int variant = Enumerable.Range(0, 4).Single(index => {
                var points = Variant(drawing, "SPECIAL", "NWB1CPPO", index).ConnectionPoints;
                return points.Length == 1 && points[0].Direction == facing;
            });
            var link = new Dictionary<string, object>(input, StringComparer.Ordinal) {
                { side + "X", point.X }, { side + "Y", point.Y }, { side + "Variant", variant }
            };
            if (card != null)
                link.Add(side + "Card", card);
            return Port(drawing, link, id, pin, side);
        }

        private static void PlanNetworkSide(AutoNetworkLink[] links, PowerArea area, double switchEdge)
        {
            double grid = area.Grid, gap = 2 * grid;
            double stack = gap * (links.Length - 1);
            foreach (var link in links)
            {
                link.CardHeight = 2 * grid * Math.Ceiling(link.CardHeight / (2 * grid));
                link.CardWidth = grid * Math.Ceiling(link.CardWidth / grid);
                stack += link.CardHeight;
            }
            double lowest = grid * Math.Ceiling((area.Bottom + grid) / grid);
            double highest = grid * Math.Floor((area.Top - grid - stack) / grid);
            if (lowest > highest)
                throw new ArgumentException("Network endpoint cards exceed the fitted frame height. Split the switch across pages.");
            double y = Math.Max(lowest, Math.Min(highest, area.Snap(links.Average(link => link.SwitchPoint.Y) - stack / 2)));
            bool right = links[0].Right;
            // Native device-box captions extend left of their origin, outside the symbol bounding box.
            double outer = right ? grid * Math.Floor(area.Right / grid) - grid :
                grid * Math.Ceiling((area.Left + links.Max(link => link.CaptionWidth)) / grid) + grid;
            foreach (var link in links)
            {
                double edge = right ? outer - link.CardWidth : outer + link.CardWidth;
                link.RemotePoint = new PointD(edge, y + link.CardHeight / 2);
                y += link.CardHeight + gap;
                if (right ? edge - switchEdge < 4 * grid : switchEdge - edge < 4 * grid)
                    throw new ArgumentException("The fitted frame has no clear corridor between the switch and endpoint cards.");
                RequireNetworkPoint(area, link.RemotePoint);
            }
            double corridorEdge = right ? links.Min(link => link.RemotePoint.X) : links.Max(link => link.RemotePoint.X);
            var candidates = new List<PointD[]>[links.Length];
            for (int index = 0; index < links.Length; index++)
                candidates[index] = NetworkRoutes(links[index], switchEdge, corridorEdge, grid).ToList();
            int attempts = 0;
            if (!ChooseNetworkRoutes(links, candidates, 0, ref attempts))
                throw new ArgumentException("The verified switch port geometry cannot be routed without crossing. Split the links across pages.");
        }

        private static IEnumerable<PointD[]> NetworkRoutes(AutoNetworkLink link, double switchEdge, double corridorEdge, double grid)
        {
            PointD a = link.SwitchPoint, b = link.RemotePoint;
            if (Near(a.Y, b.Y))
            {
                yield return new[] { a, b };
                yield break;
            }
            int direction = link.Right ? 1 : -1;
            double outer = link.Right ? Math.Max(a.X, switchEdge) : Math.Min(a.X, switchEdge);
            double first = grid * (link.Right ? Math.Ceiling(outer / grid) : Math.Floor(outer / grid)) + direction * grid;
            for (double x = first; direction * (corridorEdge - x) >= grid; x += direction * grid)
                yield return new[] { a, new PointD(x, a.Y), new PointD(x, b.Y), b };
        }

        private static bool ChooseNetworkRoutes(AutoNetworkLink[] links, List<PointD[]>[] candidates, int index, ref int attempts)
        {
            if (index == links.Length)
                return true;
            foreach (var route in candidates[index])
            {
                if (++attempts > 20000)
                    return false;
                if (links.Take(index).Any(link => NetworkRoutesTouch(link.Route, route)))
                    continue;
                links[index].Route = route;
                if (ChooseNetworkRoutes(links, candidates, index + 1, ref attempts))
                    return true;
            }
            return false;
        }

        private static bool NetworkRoutesTouch(PointD[] a, PointD[] b)
        {
            for (int i = 1; i < a.Length; i++)
                for (int j = 1; j < b.Length; j++)
                {
                    var x = a[i - 1]; var y = a[i]; var u = b[j - 1]; var v = b[j];
                    if (Math.Max(Math.Min(x.X, y.X), Math.Min(u.X, v.X)) <= Math.Min(Math.Max(x.X, y.X), Math.Max(u.X, v.X)) + .001 &&
                        Math.Max(Math.Min(x.Y, y.Y), Math.Min(u.Y, v.Y)) <= Math.Min(Math.Max(x.Y, y.Y), Math.Max(u.Y, v.Y)) + .001)
                        return true;
                }
            return false;
        }

        private static void RequireNetworkPoint(PowerArea area, PointD point)
        {
            if (Double.IsNaN(point.X) || Double.IsNaN(point.Y) ||
                point.X < area.Left || point.X > area.Right || point.Y < area.Bottom || point.Y > area.Top)
                throw new ArgumentException("A network placement exceeds the fitted plot-frame working area. Use a larger approved frame or split the links.");
        }
    }
}
