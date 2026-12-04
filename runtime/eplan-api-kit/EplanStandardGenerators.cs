using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    /// <summary>Builds selected standard pages in a caller-authorized, exclusively opened working project.</summary>
    public static partial class EplanStandardGenerators
    {
        public sealed class GenerationResult
        {
            public bool passed { get; set; }
            public List<PageOutcome> pages { get; set; }
            public List<string> unresolvedItems { get; set; }
            public int macroCacheHits { get; set; }
            public int macroCacheMisses { get; set; }
        }

        public sealed class PageOutcome
        {
            public string page { get; set; }
            public string kind { get; set; }
            public string state { get; set; }
            public int nativeFunctions { get; set; }
            public int nativeConnections { get; set; }
            public object layoutEvidence { get; set; }
            public string failedStage { get; set; }
            public List<string> unresolvedItems { get; set; }
        }

        private static readonly string[] Sections = {
            "powerPages", "networkPages", "servoPages", "plcModulePages", "panelPages",
            "acPowerPages", "motorPages", "fieldPages", "safetyPages", "operatorPages", "overviewPages", "doorPages"
        };
        private static readonly Regex LocalPage = new Regex(@"^\d+(?:\.\d+)*$");
        private static readonly Regex Structure = new Regex(@"^[A-Za-z0-9_][A-Za-z0-9_.]*$");
        private static readonly Regex FullPage = new Regex(@"^=([A-Za-z0-9_.]+)\+([A-Za-z0-9_.]+)/(\d+(?:\.\d+)*)$");
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        private sealed class SpecPage
        {
            public IDictionary<string, object> Value;
            public string Name;
            public string Function;
            public string Cabinet;
            public string Counter;
            public string Section;
        }

        private sealed class Drawing
        {
            public Project Project;
            public Page Page;
            public SpecPage Spec;
            public IDictionary<string, IDictionary<string, object>> Devices;
            public readonly Dictionary<string, SymbolReference> Functions = new Dictionary<string, SymbolReference>(StringComparer.Ordinal);
            public readonly HashSet<string> InsertedMacros = new HashSet<string>(StringComparer.Ordinal);
            public readonly List<string> Missing = new List<string>();
            public readonly EplanApiToolkit.CableCoreMap Cores = new EplanApiToolkit.CableCoreMap();
            public readonly List<Cable> Cables = new List<Cable>();
            public readonly List<Tuple<string, string>> ExpectedConnections = new List<Tuple<string, string>>();
            public readonly List<Tuple<string, string, Cable, string>> ExpectedCableConnections =
                new List<Tuple<string, string, Cable, string>>();
            public readonly Dictionary<string, string> WireNumbers = new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly List<Tuple<PointD, PointD>> PathSegments = new List<Tuple<PointD, PointD>>();
            public readonly Dictionary<string, string> AutoNets = new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly Dictionary<string, Dictionary<string, PointD>> VendorPortAnchors =
                new Dictionary<string, Dictionary<string, PointD>>(StringComparer.Ordinal);
            public readonly Dictionary<string, Tuple<double, double>> VendorSwitchEdges =
                new Dictionary<string, Tuple<double, double>>(StringComparer.Ordinal);
            public object LayoutEvidence;
            public string Stage;
            public int NativeConnectionCount;
            public int MacroCacheHits;
            public int MacroCacheMisses;

            public string Tag(string name)
            {
                return name.StartsWith("=", StringComparison.Ordinal) ? name :
                    "=" + Spec.Function + "+" + Spec.Cabinet + "-" + name.TrimStart('-');
            }
        }

        public static GenerationResult Generate(Project project, IDictionary<string, object> specification,
            string[] pages, string[] cabinets, EplanApiToolkit.MacroOriginOffsetCache cache)
        {
            if (project == null || !project.IsValid || project.IsReadOnly)
                throw new InvalidOperationException("Open the authorized working project for exclusive writing.");
            if (specification == null)
                throw new ArgumentNullException("specification");
            if (Integer(specification, "schemaVersion", 0) != 1)
                throw new ArgumentException("Expected project specification schemaVersion 1.");

            var projectOptions = Object(specification, "project");
            var deviceList = Table(specification, "devices").ToArray();
            var devices = deviceList.ToDictionary(device => Required(device, "id"), StringComparer.Ordinal);
            var cabinetMap = Table(specification, "cabinets").ToDictionary(
                row => First(row, "id", "cabinet", "location"), StringComparer.OrdinalIgnoreCase);
            var candidates = Sections.SelectMany(section => Table(specification, section)
                .Select(item => ReadPage(item, section, projectOptions, cabinetMap))).ToArray();
            var selected = candidates.Where(row => Match(pages, row.Name, row.Counter) &&
                Match(cabinets, row.Cabinet)).ToArray();
            if (selected.Length == 0)
                throw new ArgumentException("No standard pages match the project specification and requested filters.");
            if (selected.Select(row => row.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != selected.Length)
                throw new ArgumentException("Selected page names must be unique.");
            foreach (string filter in pages ?? new string[0])
                if (!selected.Any(row => Match(new[] { filter }, row.Name, row.Counter)))
                    throw new ArgumentException("No selected standard page matches " + filter + ".");
            foreach (string filter in cabinets ?? new string[0])
                if (!selected.Any(row => Match(new[] { filter }, row.Cabinet)))
                    throw new ArgumentException("No selected standard page belongs to " + filter + ".");

            var outcomes = new List<PageOutcome>();
            var result = new GenerationResult {
                pages = outcomes,
                unresolvedItems = Values(specification, "unresolvedItems").Select(Describe).ToList()
            };
            foreach (SpecPage spec in selected)
            {
                var outcome = new PageOutcome {
                    page = spec.Name, kind = spec.Section, state = "skipped",
                    unresolvedItems = Values(spec.Value, "unresolvedItems").Select(Describe).ToList()
                };
                outcomes.Add(outcome);
                if (Name(spec.Value, "layoutMode") == "auto" &&
                    (outcome.unresolvedItems.Count != 0 || result.unresolvedItems.Count != 0))
                {
                    outcome.unresolvedItems.Add("Resolve the review items in the compiled specification before automatic generation.");
                    continue;
                }
                if (!HasDrawingInput(spec))
                {
                    outcome.unresolvedItems.Add("Supply checked native placements and connections or measured layout dimensions.");
                    continue;
                }
                var drawing = new Drawing { Project = project, Spec = spec, Devices = devices, Stage = "open-transaction" };
                try
                {
                    var existing = project.Pages.SingleOrDefault(page => String.Equals(page.Name, spec.Name,
                        StringComparison.OrdinalIgnoreCase));
                    var counter = spec.Counter;
                    if (existing != null)
                    {
                        EnsureCompatiblePage(existing, spec);
                        counter = UnusedCounter(project, spec);
                    }
                    drawing.Stage = "create-page";
                    drawing.Page = CreatePage(drawing, projectOptions, counter);
                    {
                        string layoutMode = Name(spec.Value, "layoutMode");
                        bool auto = layoutMode == "auto";
                        if (layoutMode.Length != 0 && layoutMode != "explicit" && !auto)
                            throw new ArgumentException("layoutMode must be auto or explicit.");
                        if (spec.Section == "overviewPages")
                        {
                            drawing.Stage = auto ? "auto-overview-layout" : "place-overview";
                            Overview(drawing, auto);
                        }
                        else if (PanelSection(spec.Section))
                        {
                            drawing.Stage = auto ? "auto-panel-layout" : "place-panel";
                            if (auto) AutoPanel(drawing, cache);
                            else Panel(drawing, cache);
                            if (spec.Section == "doorPages") PlaceDoorCutouts(drawing);
                        }
                        else
                        {
                            if (auto)
                            {
                                drawing.Stage = "auto-layout-" + spec.Section;
                                switch (spec.Section)
                                {
                                    case "powerPages": AutoPower(drawing); break;
                                    case "servoPages": AutoServo(drawing); break;
                                    case "plcModulePages": AutoPlc(drawing); break;
                                    case "networkPages": AutoNetwork(drawing); break;
                                    case "acPowerPages":
                                    case "motorPages":
                                    case "fieldPages":
                                    case "safetyPages":
                                    case "operatorPages": AutoCircuit(drawing); break;
                                    default: throw new ArgumentException("This page family requires a verified explicit layout.");
                                }
                            }
                            else
                            {
                                foreach (var placement in Table(spec.Value, "placements"))
                                {
                                    drawing.Stage = "place-" + Name(placement, "id");
                                    Place(drawing, placement);
                                }
                                drawing.Stage = spec.Section;
                                switch (spec.Section)
                                {
                                    case "powerPages": Power(drawing); break;
                                    case "networkPages": Network(drawing); break;
                                    case "servoPages": Servo(drawing); break;
                                    case "plcModulePages": Plc(drawing); break;
                                }
                                foreach (var route in Table(spec.Value, "wireRoutes"))
                                    Route(drawing, route);
                            }
                            drawing.Stage = "place-valve-cables";
                            foreach (var valve in Table(spec.Value, "valveCables"))
                                PlaceValveCable(drawing, valve);
                            PlaceDrawingDetails(drawing);
                            EplanApiToolkit.ApplyLocationPrefixToVisibleNames(drawing.Page);
                            drawing.Stage = "generate-native-connections";
                            new Generate().Connections(new[] { drawing.Page }, true);
                            drawing.Stage = "normalize-native-wire-labels-and-colors";
                            using (var locking = new LockingStep())
                            {
                                drawing.Page.SmartLock();
                                SetWireNumbers(drawing);
                                EplanApiToolkit.NormalizeWireLabelsAndColors(project, drawing.Cores, drawing.Page, null, null);
                            }
                            drawing.Stage = "readback-native-connections";
                            InspectConnections(drawing);
                        }
                        if (auto && drawing.Missing.Count != 0)
                            throw new InvalidOperationException("Automatic layout failed native validation: " +
                                String.Join("; ", drawing.Missing));

                        outcome.layoutEvidence = drawing.LayoutEvidence;
                        outcome.nativeFunctions = drawing.Page.Functions.Concat(drawing.Page.AllPlacements.OfType<Function>())
                            .Where(function => function.IsValid).Select(Id).Distinct().Count();
                        if (outcome.nativeFunctions == 0 && !PanelSection(spec.Section) && spec.Section != "overviewPages")
                            throw new InvalidOperationException("No native functions could be placed.");
                        outcome.nativeConnections = drawing.NativeConnectionCount;
                        if (existing != null)
                        {
                            if (drawing.Missing.Count != 0 || outcome.unresolvedItems.Count != 0)
                                throw new InvalidOperationException("Existing page retained because required evidence or connectivity is unresolved.");
                            drawing.Stage = "publish-replacement";
                            ReplacePage(project, existing, drawing);
                            outcome.nativeConnections = drawing.NativeConnectionCount;
                        }
                    }
                    outcome.state = outcome.unresolvedItems.Count != 0 || drawing.Missing.Count != 0
                        ? "generated-with-unresolved-items" : "generated";
                }
                catch (Exception error)
                {
                    outcome.state = "failed";
                    outcome.failedStage = drawing.Stage;
                    outcome.nativeFunctions = 0;
                    outcome.nativeConnections = 0;
                    outcome.unresolvedItems.Add(error.Message);
                    if (drawing.Page != null && drawing.Page.IsValid)
                    {
                        try { drawing.Page.Remove(); }
                        catch (BaseException rollback)
                        {
                            outcome.state = "cleanup-required";
                            outcome.unresolvedItems.Add("Unable to remove the staged page " + drawing.Page.Name + ": " + rollback.Message);
                        }
                    }
                    if (Environment.GetEnvironmentVariable("EPLAN_API_DIAGNOSTICS") == "1")
                        Console.Error.WriteLine(error);
                }
                outcome.unresolvedItems.AddRange(drawing.Missing);
                result.macroCacheHits += drawing.MacroCacheHits;
                result.macroCacheMisses += drawing.MacroCacheMisses;
            }
            VerifyPublishedInterruptionRoutes(project, outcomes);
            result.passed = result.unresolvedItems.Count == 0 && outcomes.All(row => row.state == "generated");
            return result;
        }

        private static string UnusedCounter(Project project, SpecPage spec)
        {
            var prefix = "=" + spec.Function + "+" + spec.Cabinet + "/";
            var names = new HashSet<string>(project.Pages.Select(page => page.Name), StringComparer.OrdinalIgnoreCase);
            for (int counter = 9999; counter >= 9000; counter--)
                if (!names.Contains(prefix + counter.ToString(Invariant)))
                    return counter.ToString(Invariant);
            throw new InvalidOperationException("No unused temporary page counter is available for staged replacement.");
        }

        private static void ReplacePage(Project project, Page original, Drawing drawing)
        {
            var replacement = drawing.Page;
            var spec = drawing.Spec;
            string prior = original.Name;
            string staged = replacement.Name;
            string spare = "=" + spec.Function + "+" + spec.Cabinet + "/" + UnusedCounter(project, spec);
            original.Name = spare;
            try
            {
                replacement.Name = prior;
                if (replacement.Name != prior)
                    throw new InvalidOperationException("Native page rename did not preserve the requested identity.");
                if (!PanelSection(spec.Section) && spec.Section != "overviewPages")
                {
                    InspectConnections(drawing);
                    if (drawing.Missing.Count != 0)
                        throw new InvalidOperationException("Native connections changed after the staged page rename.");
                }
                original.Remove();
            }
            catch
            {
                if (replacement.IsValid && replacement.Name == prior) replacement.Name = staged;
                if (original.IsValid) original.Name = prior;
                throw;
            }
        }

        private static void EnsureCompatiblePage(Page existing, SpecPage spec)
        {
            var expected = StandardPageType(spec.Section);
            if (existing.PageType != expected)
                throw new InvalidOperationException("Refusing to replace a selected page of a different document type.");
            if (!Boolean(spec.Value, "replaceExisting", false))
                throw new InvalidOperationException("Existing page retained. Set replaceExisting on the reviewed page specification to replace it.");
        }

        private static SpecPage ReadPage(IDictionary<string, object> item, string section,
            IDictionary<string, object> options, IDictionary<string, IDictionary<string, object>> cabinets)
        {
            string name = First(item, "page", "pageName", "pageNumber");
            var full = FullPage.Match(name);
            string cabinet = First(item, "cabinet", "location", "cabinetId").TrimStart('+');
            string function = First(item, "function", "functionId").TrimStart('=');
            if (full.Success)
            {
                if ((!String.IsNullOrEmpty(cabinet) && cabinet != full.Groups[2].Value) ||
                    (!String.IsNullOrEmpty(function) && function != full.Groups[1].Value))
                    throw new ArgumentException("The page and structure fields disagree for " + name + ".");
                return new SpecPage { Value = item, Name = name, Function = full.Groups[1].Value,
                    Cabinet = full.Groups[2].Value, Counter = full.Groups[3].Value, Section = section };
            }
            IDictionary<string, object> cabinetRecord;
            if (function.Length == 0 && cabinets.TryGetValue(cabinet, out cabinetRecord))
                function = First(cabinetRecord, "function", "functionId").TrimStart('=');
            if (function.Length == 0)
                function = First(options, "function", "functionId").TrimStart('=');
            if (!LocalPage.IsMatch(name) || !Structure.IsMatch(cabinet) || !Structure.IsMatch(function))
                throw new ArgumentException("Use =Function+Location/Page or supply separate function, cabinet, and page number: " + name);
            return new SpecPage { Value = item, Name = "=" + function + "+" + cabinet + "/" + name,
                Function = function, Cabinet = cabinet, Counter = name, Section = section };
        }

        private static bool Match(string[] filter, params string[] names)
        {
            return filter == null || filter.Length == 0 || filter.Any(value =>
                names.Any(name => String.Equals(value.Trim().TrimStart('+'), name, StringComparison.OrdinalIgnoreCase)));
        }

        private static bool HasDrawingInput(SpecPage page)
        {
            return Name(page.Value, "layoutMode") != "" || Table(page.Value, "placements").Any() ||
                (page.Section == "plcModulePages" && Table(page.Value, "points").Any()) ||
                (page.Section == "networkPages" && Table(page.Value, "links").Any()) ||
                (PanelSection(page.Section) && Number(page.Value, "widthMm", 0) > 0 &&
                Number(page.Value, "heightMm", 0) > 0) ||
                (page.Section == "overviewPages" && (Has(page.Value, "dxfPath") || Object(page.Value, "overviewTopology").Count != 0));
        }

        private static Page CreatePage(Drawing drawing, IDictionary<string, object> options, string counter)
        {
            var spec = drawing.Spec;
            var properties = new PagePropertyList();
            properties.DESIGNATION_PLANT = spec.Function;
            properties.DESIGNATION_LOCATION = spec.Cabinet;
            properties.PAGE_COUNTER = counter;
            var page = new Page();
            page.Create(drawing.Project, StandardPageType(spec.Section), properties);
            string expected = "=" + spec.Function + "+" + spec.Cabinet + "/" + counter;
            if (!String.Equals(page.Name, expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The host page structure generated a different page name: " + page.Name);
            string title = First(spec.Value, "title", "description");
            if (title.Length != 0)
                page.Properties.PAGE_NOMINATIOMN = Text(title);
            string frame = First(spec.Value, "frame", "plotFrame");
            if (frame.Length == 0)
                frame = First(options, "frame", "plotFrame");
            if (frame.Length != 0)
                page.Properties.PAGE_FORMPLOT = Path.GetFileNameWithoutExtension(frame);
            return page;
        }

        private static bool PanelSection(string section)
        {
            return section == "panelPages" || section == "doorPages";
        }

        private static DocumentTypeManager.DocumentType StandardPageType(string section)
        {
            if (PanelSection(section)) return DocumentTypeManager.DocumentType.PanelLayout;
            return section == "overviewPages" ? DocumentTypeManager.DocumentType.Graphics : DocumentTypeManager.DocumentType.Circuit;
        }

        private static void Place(Drawing drawing, IDictionary<string, object> row)
        {
            string id = Required(row, "id");
            if (drawing.Functions.ContainsKey(id))
                return;
            string deviceId = Name(row, "deviceId");
            var device = deviceId.Length == 0 ? row : Device(drawing, deviceId);
            string role = Name(row, "role");
            string tag = First(row, "tag", "name");
            if (tag.Length == 0)
                tag = First(device, "tag", "deviceTag");
            if (tag.Length == 0)
                throw new ArgumentException("Supply the actual device tag for " + id + ".");
            var origin = Point(row);
            int macroVariant;
            bool fromArticle;
            string macro = ResolveSchematicMacro(drawing.Project, row, device, out macroVariant, out fromArticle);
            if (role != "interruption" && role != "terminal" && macro.Length != 0 && File.Exists(macro))
            {
                PlaceSchematicMacro(drawing, row, device, id, tag, origin, macro, macroVariant, fromArticle);
                return;
            }
            if (macro.Length != 0 || Boolean(row, "macroFromArticle", false))
                drawing.Missing.Add(id + ": approved local macro unavailable. Verify fallback representation.");

            string library = Name(row, "library");
            string symbol = Name(row, "symbol");
            int variant = Integer(row, "variant", 0);
            if (role == "interruption")
            {
                if (symbol.Length == 0) { library = "SPECIAL"; symbol = "BPIN"; }
            }
            else if (role == "terminal" && symbol.Length == 0) { library = "IEC_symbol"; symbol = "X2_NB"; }
            if (symbol.Length == 0)
            {
                drawing.Missing.Add(id + ": no native symbol or locally approved macro supplied.");
                return;
            }
            if (library.Length == 0)
                library = "IEC_symbol";
            var reference = SymbolReference.Create(Variant(drawing, library, symbol, variant), drawing.Page);
            reference.Location = origin;
            var interruption = reference as InterruptionPoint;
            if (interruption != null)
            {
                interruption.Name = drawing.Tag(tag);
                int endpointCount = Integer(row, "endpointCount", 0);
                if (Boolean(row, "starSource", false) && endpointCount < 3)
                    throw new ArgumentException("A star source needs at least three verified endpoints.");
                if (endpointCount < 2)
                    drawing.Missing.Add(id + ": interruption endpoint count is unverified.");
                interruption.IsStarSource = Boolean(row, "starSource", false);
                if (interruption.IsStarSource)
                    interruption.Properties.INTERRUPTIONPOINT_SHOWALLCROSSREFERENCES = false;
                ApplyInterruptionLabelStyle(interruption, Name(row, "labelStyle"));
                drawing.Functions.Add(id, interruption);
                return;
            }
            var item = reference as Function;
            if (item == null)
                throw new InvalidOperationException("The selected symbol is not an electrical function: " + symbol);
            item.Name = drawing.Tag(tag);
            if (item is Terminal)
            {
                string terminal = Required(row, "number");
                if (!item.Name.EndsWith(":" + terminal, StringComparison.Ordinal))
                    item.Name += ":" + terminal;
            }
            else
                item.IsMainFunction = Boolean(row, "main", role != "auxiliary");
            Function partHost = item;
            var box = Object(row, "box");
            if (String.Equals(symbol, "DCP", StringComparison.Ordinal) && item.IsMainFunction)
            {
                item.IsMainFunction = false;
                if (box.Count == 0)
                    drawing.Missing.Add(id + ": provide verified macro or explicit schematic box dimensions for the physical main function.");
                else
                    partHost = DeviceBox(drawing, item.Name, box, true);
            }

            var pins = Values(row, "pins").Select(Describe).ToArray();
            if (pins.Length != 0)
            {
                if (Name(row, "pinEvidence").Length == 0 || pins.Length != item.Pins.Length || pins.Any(String.IsNullOrWhiteSpace))
                    throw new ArgumentException("Each supplied pin needs a designation and exact checked pin evidence for " + id + ".");
                for (int index = 0; index < pins.Length; index++)
                    item.Properties.FUNC_CONNECTIONDESIGNATION[index + 1] = pins[index];
                var label = Object(row, "pinLabel");
                if (label.Count != 0)
                {
                    if (pins.Length != 1)
                        throw new ArgumentException("A custom pin-label position needs a single-pin symbol: " + id);
                    item.SwitchLocalPropertyPlacements(true);
                    foreach (var placement in item.PropertyPlacements.Where(value => value.DisplayedProperty.AsInt == 20022).ToArray())
                        placement.Remove();
                    EplanApiToolkit.ShowProperty(item, Property(20022, 1), Point(label), Number(label, "height", 1.5),
                        G.TextBase.JustificationType.TopLeft);
                }
            }
            ConfigureDevice(drawing, partHost, row, device, id, deviceId.Length != 0);
            drawing.Functions.Add(id, item);
        }

        private static BoxedDevice DeviceBox(Drawing drawing, string name, IDictionary<string, object> box, bool main)
        {
            var origin = Point(box);
            var edge = new PointD(origin.X + Positive(box, "width"), origin.Y + Positive(box, "height"));
            var result = new BoxedDevice();
            result.Create(drawing.Page, Variant(drawing, "SPECIAL", "DC", 0), origin, edge);
            result.Name = name;
            result.IsMainFunction = main;
            return result;
        }

        private static void ConfigureDevice(Drawing drawing, Function item, IDictionary<string, object> row,
            IDictionary<string, object> device, string id, bool catalogDevice)
        {
            string description = First(row, "description", "functionText");
            if (description.Length == 0 && Boolean(row, "inheritDescription", true))
                description = First(device, "description", "functionText", "name");
            if (description.Length != 0)
                item.Properties.FUNC_TEXT = Text(description);
            if (!item.IsMainFunction || item is Terminal)
            {
                if (Boolean(row, "fixedLabels", false))
                    FixedDeviceLabels(item, row);
                return;
            }
            string part = First(device, "partNumber", "partNr", "model");
            if (part.Length == 0)
            {
                drawing.Missing.Add(id + ": exact article number missing.");
                return;
            }
            string variant = ArticleVariant(device, catalogDevice);
            foreach (var reference in item.ArticleReferences
                .Where(reference => reference.PartNr != part || reference.VariantNr != variant).ToArray())
                item.RemoveArticleReference(reference);
            if (!item.ArticleReferences.Any(reference => reference.PartNr == part && reference.VariantNr == variant))
                item.AddArticleReference(part, variant, 1);
            if (Boolean(row, "fixedLabels", false))
            {
                FixedDeviceLabels(item, row);
                return;
            }
            var tagLabel = Object(row, "tagLabel");
            if ((Name(drawing.Spec.Value, "layoutMode") == "auto" || tagLabel.Count != 0) && item.VisibleName.Length == 0)
            {
                string fullName = item.Name;
                int location = fullName.IndexOf('+');
                item.VisibleName = location >= 0 ? fullName.Substring(location) : fullName;
                if (!String.Equals(fullName, item.Name, StringComparison.Ordinal))
                    item.Name = fullName;
                item.SwitchLocalPropertyPlacements(true);
                foreach (var placement in item.PropertyPlacements.Where(value => value.DisplayedProperty.AsInt == 20010).ToArray())
                    placement.Remove();
                var tagOffset = tagLabel.Count != 0 ? Point(tagLabel) :
                    item is BoxedDevice ? new PointD(4, -3) : new PointD(6, 1);
                EplanApiToolkit.ShowProperty(item, Property(20010), tagOffset, Number(tagLabel, "height", 1.6),
                    G.TextBase.JustificationType.TopLeft);
            }
            var partLabel = Object(row, "partLabel");
            var partOffset = partLabel.Count == 0 ? new PointD(6, -4) : Point(partLabel);
            var partHeight = Number(partLabel, "height", 1.6);
            if (item is BoxedDevice && drawing.Spec.Section == "powerPages" &&
                Name(drawing.Spec.Value, "layoutMode") == "auto")
            {
                // EPLAN does not render the indexed article placement on this black-box variant.
                // Read the actual article assignment when adding the automatic display label.
                string assignedPart = item.Properties.FUNC_ARTICLE_PARTNR[1];
                if (assignedPart != part)
                    throw new InvalidOperationException("The native box article differs from the verified part: " + id + ".");
                Label(drawing.Page, assignedPart, new PointD(item.Location.X + partOffset.X,
                    item.Location.Y + partOffset.Y), partHeight);
            }
            else EplanApiToolkit.ShowPart(item, partOffset, partHeight);
            var functionLabel = Object(row, "functionLabel");
            if (description.Length != 0 && functionLabel.Count != 0)
            {
                item.SwitchLocalPropertyPlacements(true);
                foreach (var placement in item.PropertyPlacements.Where(value => value.DisplayedProperty.AsInt == 20011).ToArray())
                    placement.Remove();
                EplanApiToolkit.ShowProperty(item, Properties.Function.FUNC_TEXT, Point(functionLabel),
                    Number(functionLabel, "height", 1.55), G.TextBase.JustificationType.TopLeft);
            }
        }

        private static void FixedDeviceLabels(Function item, IDictionary<string, object> row)
        {
            string name = item.Name;
            int location = name.IndexOf('+');
            if (location >= 0)
            {
                item.VisibleName = name.Substring(location);
                if (item.Name != name) item.Name = name;
            }
            item.SwitchLocalPropertyPlacements(true);
            AnyPropertyId article = Properties.Function.FUNC_ARTICLE_PARTNR;
            article.Index = 1;
            if (Boolean(row, "clearDefaultLabels", false))
            {
                foreach (var old in item.PropertyPlacements.Where(p =>
                    p.DisplayedProperty.AsInt == 20010 || p.DisplayedProperty.AsInt == 20011 ||
                    p.DisplayedProperty.AsInt == article.AsInt || p.DisplayedProperty.AsInt == 20100 ||
                    p.DisplayedProperty.AsInt == 20101).ToArray())
                    old.Remove();
            }
            var fields = new[] { Tuple.Create("tagLabel", Property(20010)), Tuple.Create("partLabel", article),
                Tuple.Create("functionLabel", (AnyPropertyId)Properties.Function.FUNC_TEXT) };
            foreach (var field in fields)
            {
                var layout = Object(row, field.Item1);
                if (layout.Count == 0) continue;
                foreach (var old in item.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == field.Item2.AsInt).ToArray())
                    old.Remove();
                var align = Name(layout, "align");
                EplanApiToolkit.AppendProperty(item, field.Item2, Point(layout), Number(layout, "height", 1.7),
                    align.Length != 0 ? ParseTextJustification(align) : G.TextBase.JustificationType.TopLeft);
            }
            var xrefLayout = Object(row, "xrefLabel");
            if (xrefLayout.Count != 0)
            {
                var xrefPos = Point(xrefLayout);
                double xrefH = Number(xrefLayout, "height", 1.45);
                var xrefAlign = Name(xrefLayout, "align");
                var xrefJust = xrefAlign.Length != 0 ? ParseTextJustification(xrefAlign) : G.TextBase.JustificationType.TopRight;
                foreach (var p in item.PropertyPlacements.ToArray())
                {
                    int pid = p.DisplayedProperty.AsInt;
                    if (pid == 20017 || pid == 20018 || pid == 20039 || pid == 20300 || pid == 20301 || pid == 20302 || pid == 20303)
                    {
                        p.Location = xrefPos;
                        p.Height = xrefH;
                        p.Justification = xrefJust;
                    }
                }
            }
        }

        private static void PlaceSchematicMacro(Drawing drawing, IDictionary<string, object> row,
            IDictionary<string, object> device, string id, string tag, PointD origin, string macro,
            int macroVariant, bool fromArticle)
        {
            var before = new HashSet<string>(drawing.Page.Functions.Select(Id));
            var existingPlacements = new HashSet<string>(drawing.Page.AllFirstLevelPlacements.Select(Id));
            int representation = Integer(row, "representationType", 1);
            PointD insertAt = fromArticle && Has(row, "vendorMacroOrigin") ? Point(Object(row, "vendorMacroOrigin")) : origin;
            new Insert().WindowMacro(Path.GetFullPath(macro), (WindowMacro.Enums.RepresentationType)representation,
                macroVariant, drawing.Page, insertAt, Insert.MoveKind.Absolute,
                WindowMacro.Enums.NumerationMode.None);
            foreach (var group in drawing.Page.AllFirstLevelPlacements.OfType<Eplan.EplApi.DataModel.Group>()
                .Where(group => !existingPlacements.Contains(Id(group))).ToArray())
                group.DeepUnGroup();
            var added = drawing.Page.Functions.Where(function => !before.Contains(Id(function)) &&
                !(function is ConnectionDefinitionPoint)).ToArray();
            var mains = added.Where(function => function.IsMainFunction).ToArray();
            if (mains.Length == 0)
                mains = added.Where(function => function is BoxedDevice || function is PLC).ToArray();
            if (mains.Length != 1)
                throw new InvalidOperationException("The approved macro must have one physical main function: " + id);
            var main = mains[0];
            string oldName = main.Name;
            string newName = drawing.Tag(tag);
            main.IsMainFunction = true;
            foreach (Function function in added)
            {
                string name = function.Name;
                if (name == oldName)
                    function.Name = newName;
                else if (function is Terminal && name.StartsWith(oldName + ":", StringComparison.Ordinal))
                    function.Name = newName + name.Substring(oldName.Length);
                else if (drawing.Spec.Section == "networkPages" &&
                    (fromArticle || Name(drawing.Spec.Value, "layoutMode") == "auto") &&
                    (IsSwitchAuxiliaryPin(function) || function.Pins.Length == 1) &&
                    (String.IsNullOrEmpty(name) || name == oldName ||
                     name.StartsWith(oldName + ":", StringComparison.OrdinalIgnoreCase) ||
                     name.StartsWith(oldName + "-", StringComparison.OrdinalIgnoreCase) ||
                     fromArticle))
                {
                    function.Name = newName;
                }
                else
                    drawing.Missing.Add(id + ": macro contains additional identities requiring review.");

                if (fromArticle && !System.Object.ReferenceEquals(function, main))
                {
                    function.IsMainFunction = false;
                    function.SwitchLocalPropertyPlacements(true);
                    foreach (var label in function.PropertyPlacements.ToArray()) label.Remove();
                    var descProp = function.Properties.FUNC_CONNECTIONDESCRIPTION[1];
                    if (!descProp.IsEmpty)
                    {
                        string descText = descProp.ToString().Trim();
                        if (descText.Length != 0)
                        {
                            function.Properties.FUNC_CONNECTIONDESCRIPTION[1] = "";
                            var tDesc = EplanSchematicDsl.AddZoneLabel(drawing.Page, descText,
                                new PointD(function.Location.X + 1.5, function.Location.Y - 3.8), 1.2);
                            tDesc.Justification = G.TextBase.JustificationType.TopCenter;
                            tDesc.TextColorId = 5;
                        }
                    }
                }
            }
            var suppressed = new HashSet<string>(Values(row, "omitMacroText").Select(Describe), StringComparer.Ordinal);
            EplanApiToolkit.CleanMacroMetadata(drawing.Page.AllFirstLevelPlacements
                .Where(item => !existingPlacements.Contains(Id(item))), text =>
                    !(text is G.PropertyPlacement) && suppressed.Contains(MacroLabel(text)));
            if (fromArticle)
                DeoverlapVendorMacroTexts(drawing.Page.AllFirstLevelPlacements
                    .Where(item => !existingPlacements.Contains(Id(item))).ToArray());
            IDictionary<string, object> effectiveRow = row;
            if (fromArticle && Has(row, "vendorMacroLabels"))
            {
                var merged = new Dictionary<string, object>(row, StringComparer.Ordinal);
                foreach (var kv in Object(row, "vendorMacroLabels"))
                    merged[kv.Key] = kv.Value;
                effectiveRow = merged;
            }
            ConfigureDevice(drawing, main, effectiveRow, device, id, !System.Object.ReferenceEquals(row, device));
            drawing.Functions.Add(id, main);
            drawing.InsertedMacros.Add(id);
            if (fromArticle)
            {
                var powerMap = Object(row, "vendorMacroPowerIds");
                if (powerMap.Count != 0)
                {
                    foreach (var kv in powerMap)
                    {
                        string wantedPin = kv.Key;
                        string mappedId = Describe(kv.Value);
                        var hit = added.FirstOrDefault(fn => !System.Object.ReferenceEquals(fn, main) && fn.Pins.Length == 1 &&
                            String.Equals(fn.Pins[0].Name, wantedPin, StringComparison.OrdinalIgnoreCase));
                        if (hit != null && mappedId.Length != 0 && !drawing.Functions.ContainsKey(mappedId))
                            drawing.Functions.Add(mappedId, hit);
                    }
                }
                var anchorMap = Object(row, "vendorMacroPortAnchors");
                if (anchorMap.Count != 0)
                {
                    var pts = new Dictionary<string, PointD>(StringComparer.Ordinal);
                    foreach (var kv in anchorMap)
                    {
                        var ptObj = kv.Value as IDictionary<string, object>;
                        if (ptObj != null) pts[kv.Key] = Point(ptObj);
                    }
                    drawing.VendorPortAnchors[id] = pts;
                }
                var edgeObj = Object(row, "vendorMacroPortLabelX");
                if (edgeObj.Count != 0)
                    drawing.VendorSwitchEdges[id] = Tuple.Create(Number(edgeObj, "left"), Number(edgeObj, "right"));
            }
            foreach (var component in Table(row, "macroPorts"))
            {
                string symbol = Required(component, "symbol");
                string pin = Required(component, "pin");
                var resolved = added.Where(function => function.SymbolVariant.SymbolName == symbol &&
                    function.Pins.Any(candidate => candidate.Name == pin)).ToArray();
                if (resolved.Length != 1)
                    drawing.Missing.Add(id + ": ambiguous macro port " + symbol + "/" + pin + ".");
                else
                {
                    var annotation = Object(component, "annotationOffset");
                    if (annotation.Count != 0)
                    {
                        var terminal = resolved[0];
                        terminal.SwitchLocalPropertyPlacements(true);
                        foreach (var placement in terminal.PropertyPlacements.Where(value =>
                            value.DisplayedProperty.AsInt == 20038 || value.DisplayedProperty.AsInt == 20039))
                        {
                            placement.LockObject();
                            if (placement.IsDocked) placement.IsDocked = false;
                            placement.Rotation = 0;
                            if (placement.DisplayedProperty.AsInt == 20039)
                                placement.Location = Point(annotation);
                        }
                    }
                    drawing.Functions.Add(Required(component, "id"), resolved[0]);
                }
            }
        }

        private static void Power(Drawing drawing, IDictionary<string, object> generatedDistribution = null,
            IDictionary<string, object>[] generatedCombBranches = null)
        {
            string supplyId = Name(drawing.Spec.Value, "supplyId");
            var sources = Table(drawing.Spec.Value, "placements").Where(row => Name(row, "role") == "supply").ToArray();
            if (sources.Length > 1)
                throw new ArgumentException("One 24 V power source is allowed per page.");
            if (supplyId.Length == 0 && sources.Length == 1)
                supplyId = Name(sources[0], "id");
            if (supplyId.Length == 0 || !drawing.Functions.ContainsKey(supplyId))
                drawing.Missing.Add("A verified native power source is required.");
            int group = Integer(drawing.Spec.Value, "group", 0);
            if (group < 1 || group > 99)
            {
                drawing.Missing.Add("Supply group must explicitly be 01–99.");
                return;
            }
            var branches = Table(drawing.Spec.Value, "branches").ToArray();
            if (branches.Length == 0)
                drawing.Missing.Add("Supply has no documented physical branch terminals and downstream groups.");
            var distribution = generatedDistribution ?? Object(drawing.Spec.Value, "distribution");
            if (distribution.Count != 0 && branches.Length != 0)
            {
                double y = Number(distribution, "railY");
                var negative = PlaceComb(drawing, generatedCombBranches ?? branches, Object(distribution, "returnFeed"), "return", y);
                var positive = PlaceComb(drawing, generatedCombBranches ?? branches, Object(distribution, "positiveFeed"), "positive", y);
                if (negative != null && positive != null && negative.Item2 >= positive.Item1)
                    throw new ArgumentException("Keep the two comb rails disjoint, with 0 V entirely left of +24 V.");
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var branch in branches)
            {
                string suffix = PowerBranchSuffix(branch, group);
                if (!seen.Add(suffix))
                    throw new ArgumentException("Duplicate 24 V branch or transfer segment: " + suffix);
                string positive = Name(branch, "positive");
                string negative = Name(branch, "return");
                SymbolReference positiveFunction;
                SymbolReference negativeFunction;
                if (!drawing.Functions.TryGetValue(positive, out positiveFunction) ||
                    !drawing.Functions.TryGetValue(negative, out negativeFunction))
                {
                    drawing.Missing.Add("Branch " + suffix + ": both actual terminal or interruption placements are required.");
                    continue;
                }
                if (negativeFunction.Location.X >= positiveFunction.Location.X)
                    throw new ArgumentException("Branch " + suffix + ": return must lie left of positive rail.");
                ValidateSupplyLabel(drawing, positiveFunction, "24V" + suffix);
                ValidateSupplyLabel(drawing, negativeFunction, "0V" + suffix);
                if (distribution.Count == 0 && (!Table(drawing.Spec.Value, "wireRoutes").Any(route =>
                    Name(Object(route, "to"), "id") == positive || Name(Object(route, "from"), "id") == positive) ||
                    !Table(drawing.Spec.Value, "wireRoutes").Any(route =>
                    Name(Object(route, "to"), "id") == negative || Name(Object(route, "from"), "id") == negative)))
                    drawing.Missing.Add("Branch " + suffix + ": missing verified path for one or both rails.");
            }
        }

        private static string PowerBranchSuffix(IDictionary<string, object> branch, int group)
        {
            int number = Integer(branch, "number", 0);
            int segment = Integer(branch, "segment", 0);
            if (number < 1 || number > 99 || segment < 0 || segment > 99)
                throw new ArgumentException("Branch and optional transfer segment must be two-digit values.");
            return group.ToString("00", Invariant) + number.ToString("00", Invariant) +
                (segment == 0 ? "" : segment.ToString("00", Invariant));
        }

        private static Tuple<double, double> PlaceComb(Drawing drawing, IEnumerable<IDictionary<string, object>> branches,
            IDictionary<string, object> source, string field, double railY)
        {
            SymbolReference feed;
            if (!drawing.Functions.TryGetValue(Required(source, "id"), out feed))
            {
                drawing.Missing.Add(field + " distribution feed placement unavailable.");
                return null;
            }
            int inputIndex = PinIndex(feed, source);
            var incoming = AbsolutePin(feed, inputIndex);
            var exits = new List<Tuple<SymbolReference, int, PointD>>();
            foreach (var branch in branches)
            {
                SymbolReference endpoint;
                if (!drawing.Functions.TryGetValue(Required(branch, field), out endpoint))
                {
                    drawing.Missing.Add(field + " distribution terminal unavailable.");
                    return null;
                }
                var target = new Dictionary<string, object> { { "pin", Name(branch, field + "Pin") } };
                if (Has(branch, field + "PinIndex"))
                    target["pinIndex"] = branch[field + "PinIndex"];
                int index = PinIndex(endpoint, target);
                exits.Add(Tuple.Create(endpoint, index, AbsolutePin(endpoint, index)));
            }
            exits.Sort((left, right) => left.Item3.X.CompareTo(right.Item3.X));
            if (incoming.Y <= railY ||
                exits.Any(exit => exit.Item3.Y >= railY) ||
                exits.Select(exit => exit.Item3.X).Distinct().Count() != exits.Count)
                throw new ArgumentException(field + " comb requires one top feed above distinct downward terminals.");
            // P8 represents a bridged strip as consecutive terminal-to-terminal edges.
            // Register only the measured pin on each tap, so the same native graph
            // can prove either a direct feed or a chain of saved bridges.
            string feedKey = Id(feed) + ":" + inputIndex.ToString(Invariant);
            string net;
            if (!drawing.AutoNets.TryGetValue(feedKey, out net))
                drawing.AutoNets.Add(feedKey, net = "comb:" + feedKey);
            foreach (var exit in exits)
            {
                string key = Id(exit.Item1) + ":" + exit.Item2.ToString(Invariant);
                string existing;
                if (drawing.AutoNets.TryGetValue(key, out existing) && existing != net)
                    throw new ArgumentException("A distribution terminal is assigned to different supplies: " + key);
                drawing.AutoNets[key] = net;
            }
            double firstX = exits[0].Item3.X;
            double lastX = exits.Last().Item3.X;
            double minX = Math.Min(incoming.X, firstX);
            double maxX = Math.Max(incoming.X, lastX);
            if (incoming.X > firstX + .001)
            {
                double elbowY = Number(source, "elbowY", railY + Math.Min(14.0, (incoming.Y - railY) / 2.0));
                if (elbowY <= railY + 2.0 || elbowY >= incoming.Y - 2.0)
                    throw new ArgumentException(field + " comb elbowY must lie strictly between railY and incoming feed.");
                SymbolReference.Create(Variant(drawing, "SPECIAL", "CO", 2), drawing.Page).Location = new PointD(incoming.X, elbowY);
                SymbolReference.Create(Variant(drawing, "SPECIAL", "CO", 0), drawing.Page).Location = new PointD(firstX, elbowY);
                string wireNo = Name(source, "wireNumber");
                if (wireNo.Length != 0)
                    PlaceWireNumber(drawing, feed, inputIndex, exits[0].Item1, exits[0].Item2, wireNo,
                        new PointD((incoming.X + firstX) / 2.0, elbowY), Name(source, "color"), null, true, false);
                for (int i = 0; i < exits.Count; i++)
                {
                    var exit = exits[i];
                    double x = exit.Item3.X;
                    if (exits.Count > 1)
                    {
                        string symbol = i == 0 ? "TOUR" : i == exits.Count - 1 ? "CO" : "TLRU";
                        int variant = symbol == "CO" ? 3 : 0;
                        SymbolReference.Create(Variant(drawing, "SPECIAL", symbol, variant), drawing.Page).Location =
                            new PointD(x, railY);
                    }
                    Expect(drawing, feed, inputIndex, exit.Item1, exit.Item2);
                }
                return Tuple.Create(minX, maxX);
            }
            double begin = incoming.X;
            double end = lastX;
            bool straight = Near(begin, end) && exits.Count == 1;
            if (!straight && !Near(begin, firstX))
                SymbolReference.Create(Variant(drawing, "SPECIAL", "CO", 1), drawing.Page).Location = new PointD(begin, railY);
            for (int i = 0; i < exits.Count; i++)
            {
                var exit = exits[i];
                double x = exit.Item3.X;
                if (!straight)
                {
                    string symbol = i == exits.Count - 1 ? "CO" : i == 0 && Near(begin, x) ? "TOUR" : "TLRU";
                    int variant = symbol == "CO" ? 3 : 0;
                    SymbolReference.Create(Variant(drawing, "SPECIAL", symbol, variant), drawing.Page).Location =
                        new PointD(x, railY);
                }
                Expect(drawing, feed, inputIndex, exit.Item1, exit.Item2);
            }
            return Tuple.Create(begin, end);
        }

        private static void ValidateSupplyLabel(Drawing drawing, SymbolReference endpoint, string designation)
        {
            var point = endpoint as InterruptionPoint;
            if (point != null && !point.Name.EndsWith("-" + designation, StringComparison.Ordinal))
                drawing.Missing.Add("Branch numbering mismatch on " + point.Name + " (expected " + designation + ").");
        }

        private static void Network(Drawing drawing)
        {
            string switchId = Name(drawing.Spec.Value, "switchId");
            if (switchId.Length != 0 && !drawing.Functions.ContainsKey(switchId))
                drawing.Missing.Add("Switch must have an approved physical placement.");
            else if (switchId.Length != 0 && !drawing.InsertedMacros.Contains(switchId))
                drawing.Missing.Add("Switch shown as a schematic box. Verify the actual 2D macro and port locations before release.");
            var links = Table(drawing.Spec.Value, "links").ToArray();
            if (links.Length == 0)
                drawing.Missing.Add("No checked physical network links supplied.");
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var link in links)
            {
                string sourceId = Required(link, "sourceDeviceId");
                string targetId = Required(link, "targetDeviceId");
                string sourcePort = Required(link, "sourcePort");
                string targetPort = Required(link, "targetPort");
                if (Name(link, "portEvidence").Length == 0 ||
                    !Has(link, "sourceX", "sourceY", "targetX", "targetY", "sourceVariant", "targetVariant"))
                {
                    drawing.Missing.Add(sourceId + "/" + targetId + ": missing checked port identities and edge coordinates.");
                    continue;
                }
                if (!used.Add(sourceId + ":" + sourcePort) || !used.Add(targetId + ":" + targetPort))
                    throw new ArgumentException("A physical network port is assigned to multiple links.");
                bool sourcePlacementExists = drawing.Functions.ContainsKey(sourceId);
                bool targetPlacementExists = drawing.Functions.ContainsKey(targetId);
                if (!sourcePlacementExists && !Has(link, "sourceCard")) drawing.Missing.Add("Source device card unavailable: " + sourceId);
                if (!targetPlacementExists && !Has(link, "targetCard")) drawing.Missing.Add("Target device card unavailable: " + targetId);
                var effectiveLink = link;
                Dictionary<string, PointD> vendorAnchors;
                PointD vendorAnchor;
                if (drawing.VendorPortAnchors.TryGetValue(sourceId, out vendorAnchors) &&
                    vendorAnchors.TryGetValue(sourcePort, out vendorAnchor))
                {
                    var cloned = new Dictionary<string, object>(link, StringComparer.Ordinal);
                    cloned["sourceX"] = vendorAnchor.X;
                    cloned["sourceY"] = vendorAnchor.Y;
                    var origCorners = Table(link, "corners").ToArray();
                    if (origCorners.Length > 0)
                    {
                        var updatedCorners = new List<object>();
                        for (int ci = 0; ci < origCorners.Length; ci++)
                        {
                            var c = new Dictionary<string, object>(origCorners[ci], StringComparer.Ordinal);
                            if (ci == 0) c["y"] = vendorAnchor.Y;
                            updatedCorners.Add(c);
                        }
                        cloned["corners"] = updatedCorners;
                    }
                    effectiveLink = cloned;
                    Tuple<double, double> labelX;
                    if (drawing.VendorSwitchEdges.TryGetValue(sourceId, out labelX))
                    {
                        bool leftSide = Integer(link, "sourceVariant", 1) == 1;
                        var badge = EplanSchematicDsl.AddZoneLabel(drawing.Page, sourcePort,
                            new PointD(leftSide ? labelX.Item1 : labelX.Item2, vendorAnchor.Y + 0.9), 1.65);
                        badge.Justification = leftSide ? G.TextBase.JustificationType.BottomRight : G.TextBase.JustificationType.BottomLeft;
                        badge.TextColorId = 5;
                    }
                }
                var source = Port(drawing, effectiveLink, sourceId, sourcePort, "source");
                SymbolReference target, cableTarget;
                if (Has(effectiveLink, "trunkTag"))
                    cableTarget = NetworkPageContinuation(drawing, effectiveLink, targetId, targetPort, out target);
                else
                    cableTarget = target = Port(drawing, effectiveLink, targetId, targetPort, "target");
                var vertices = new[] { AbsolutePin(source, 0) }.Concat(Table(effectiveLink, "corners").Select(Point))
                    .Concat(new[] { AbsolutePin(target, 0) }).ToArray();
                NativePath(drawing, vertices);
                string type = Required(effectiveLink, "cableType");
                string tag = Name(effectiveLink, "cableTag");
                if (tag.Length == 0)
                    tag = drawing.Spec.Counter + "W_" + PortName(drawing, sourceId, sourcePort) + "_" +
                        PortName(drawing, targetId, targetPort);
                NativeNetworkCable(drawing, effectiveLink, drawing.Tag(tag), type, vertices);
                Expect(drawing, source, 0, target, 0);
                drawing.ExpectedCableConnections.Add(Tuple.Create(Id(source) + ":0", Id(cableTarget) + ":0",
                    drawing.Cables.Last(), First(link, "core").Length == 0 ? "ETH" : Required(link, "core")));
            }
            DrawNetworkAddressTable(drawing);
            HideRepeatedNetworkBusCaptions(drawing);
        }

        private static Function Port(Drawing drawing, IDictionary<string, object> link, string id, string pin, string side)
        {
            var device = Device(drawing, id);
            string tag = drawing.Tag(Required(device, "tag", "deviceTag"));
            var card = Object(link, side + "Card");
            if (card.Count != 0 && !drawing.Functions.ContainsKey(id))
            {
                bool main = Boolean(card, "main", false);
                var box = DeviceBox(drawing, tag, card, main);
                if (main)
                    ConfigureDevice(drawing, box, card, device, id, true);
                else
                    box.Properties.FUNC_TEXT = Text(First(device, "name", "description"));
                if (Has(card, "detailPage"))
                {
                    box.SwitchLocalPropertyPlacements(true);
                    foreach (var label in box.PropertyPlacements.ToArray()) label.Remove();
                    DrawEndpointCard(drawing, box.Name, device, card, First(link, side + "Ip"), pin);
                }
                drawing.Functions.Add(id, box);
            }
            var port = (Function)SymbolReference.Create(Variant(drawing, "SPECIAL", "NWB1CPPO",
                Integer(link, side + "Variant", -1)), drawing.Page);
            PlacePinAt(port, new PointD(Number(link, side + "X"), Number(link, side + "Y")));
            port.Name = tag;
            port.IsMainFunction = false;
            port.ManualPlacementType = DocumentTypeManager.DocumentType.Circuit;
            port.Properties.FUNC_CONNECTIONDESIGNATION[1] = pin;
            string ip = First(link, side + "Ip");
            if (ip.Length != 0) port.Properties.FUNC_PLC_BUS_ADDRESS = ip;
            if (Has(link, "busSystem")) port.Properties.FUNC_PLC_BUSSYSTEM = Integer(link, "busSystem", 0);
            if (Boolean(link, side + "CaptionInCard", false))
            {
                port.SwitchLocalPropertyPlacements(true);
                foreach (var label in port.PropertyPlacements.ToArray()) label.Remove();
            }
            else if (Boolean(link, side + "IndustrialLabels", false))
            {
                int variant = Integer(link, side + "Variant", -1);
                bool facesLeft = variant == 1;
                double dx = facesLeft ? -6.0 : 6.0;
                var pinJust = facesLeft ? G.TextBase.JustificationType.BottomRight : G.TextBase.JustificationType.BottomLeft;
                var xrefJust = facesLeft ? G.TextBase.JustificationType.TopRight : G.TextBase.JustificationType.TopLeft;
                port.SwitchLocalPropertyPlacements(true);
                foreach (var label in port.PropertyPlacements.ToArray()) label.Remove();
                EplanApiToolkit.AppendProperty(port, Property(20022, 1), new PointD(dx, 1.5), 1.5, pinJust);
                EplanApiToolkit.AppendProperty(port, Property(20301), new PointD(dx, -1.6), 1.4, xrefJust);
            }
            else
                EplanApiToolkit.ShowProperty(port, Property(20301), new PointD(4, -2), 1.4,
                    G.TextBase.JustificationType.TopLeft);
            return port;
        }

        private static void NativeNetworkCable(Drawing drawing, IDictionary<string, object> link, string fullTag,
            string type, PointD[] vertices)
        {
            if (drawing.Cables.Any(existing => existing.Name == fullTag))
                throw new ArgumentException("A physical cable tag is repeated: " + fullTag);
            int segment = Integer(link, "cableSegment", 0);
            if (segment < 0 || segment >= vertices.Length - 1)
                throw new ArgumentException("The selected network cable segment does not exist.");
            PointD first = vertices[segment];
            PointD last = vertices[segment + 1];
            var middle = new PointD((first.X + last.X) / 2, (first.Y + last.Y) / 2);
            bool horizontal = Near(first.Y, last.Y);
            var a = new PointD(middle.X - (horizontal ? 0 : 1.6), middle.Y - (horizontal ? 1.6 : 0));
            var b = new PointD(middle.X + (horizontal ? 0 : 1.6), middle.Y + (horizontal ? 1.6 : 0));
            ConnectionDefinitionPoint point;
            var cable = EplanApiToolkit.CreateCableDefinitionWithCrossing(drawing.Project, drawing.Page, fullTag,
                a, b, true, out point);
            cable.Properties.FUNC_CABLETYPE = type;
            cable.Properties.FUNC_CABLEWIRECOUNT = Integer(link, "wireCount", 1).ToString(Invariant);
            if (Has(link, "lengthMeters")) cable.Properties.FUNC_CABLELENGTH = Positive(link, "lengthMeters").ToString(Invariant);
            string part = First(link, "partNumber", "partNr");
            if (part.Length != 0)
                cable.AddArticleReference(part, ArticleVariant(link), 1);
            cable.SwitchLocalPropertyPlacements(true);
            if (Boolean(link, "compactCableLabel", false))
            {
                foreach (var placement in cable.PropertyPlacements.ToArray())
                    placement.Remove();
                string shortCable = fullTag.IndexOf('-') >= 0 ? fullTag.Substring(fullTag.IndexOf('-')) : fullTag;
                cable.VisibleName = shortCable;
                if (cable.Name != fullTag) cable.Name = fullTag;
                EplanApiToolkit.AppendProperty(cable, Property(20010), new PointD(0, 3.8), 1.5,
                    G.TextBase.JustificationType.BottomCenter);
                string note = Name(link, "cableNote");
                if (note.Length != 0)
                {
                    var noteText = EplanSchematicDsl.AddZoneLabel(drawing.Page, note, new PointD(middle.X, middle.Y - 2.3), 1.45);
                    noteText.Justification = G.TextBase.JustificationType.TopCenter;
                    noteText.TextColorId = 5;
                }
            }
            else
            {
                foreach (var placement in cable.PropertyPlacements.Where(value => value.DisplayedProperty.AsInt == 20010).ToArray())
                    placement.Remove();
                EplanApiToolkit.ShowProperty(cable, Property(20010), new PointD(3.6, 2.1), 1.5,
                    G.TextBase.JustificationType.BottomLeft);
            }
            if (point == null)
            {
                point = (ConnectionDefinitionPoint)SymbolReference.Create(Variant(drawing, "SPECIAL", "CDP", 0), drawing.Page);
                point.Location = middle;
                point.Name = fullTag;
                point.IsMainFunction = false;
            }
            string core = Name(link, "core");
            drawing.Cores.Add(point, core.Length == 0 ? "ETH" : core);
            drawing.Cables.Add(cable);
        }

        private static string PortName(Drawing drawing, string id, string pin)
        {
            var tag = Required(Device(drawing, id), "tag", "deviceTag");
            string suffix = tag.Contains("-") ? tag.Substring(tag.LastIndexOf('-') + 1) : tag;
            string location = Name(Device(drawing, id), "cabinet");
            return (location.Length != 0 && location != drawing.Spec.Cabinet ? location + "_" : "") +
                Regex.Replace(suffix + pin, @"[^\p{L}\p{Nd}_]", "");
        }

        private static void Servo(Drawing drawing)
        {
            var spec = drawing.Spec.Value;
            foreach (string key in new[] { "driveId", "motorId" })
                if (!drawing.Functions.ContainsKey(Name(spec, key)))
                    drawing.Missing.Add("Verified servo " + key + " placement is required.");
            string brakeId = Name(spec, "brakeId");
            SymbolReference brake, drive;
            if (brakeId.Length != 0 && drawing.Functions.TryGetValue(brakeId, out brake) &&
                drawing.Functions.TryGetValue(Name(spec, "driveId"), out drive) && brake.Location.X >= drive.Location.X)
                throw new ArgumentException("The holding brake contact must be left of the drive.");
            var layers = Table(spec, "harnesses").ToArray();
            if (layers.Length == 0)
                drawing.Missing.Add("No checked harness and actual strand identities supplied.");
            foreach (var harness in layers)
            {
                if (Name(harness, "pinEvidence").Length == 0)
                {
                    drawing.Missing.Add("Harness pin evidence missing for " + Name(harness, "tag") + ".");
                    continue;
                }
                var inputStrands = Table(harness, "strands").ToArray();
                var strands = inputStrands.Select(s => new EplanApiToolkit.Strand(Number(s, "x"),
                    Required(s, "designation"), Required(s, "core"))).ToArray();
                double top = Number(harness, "topY");
                double bottom = Number(harness, "bottomY");
                var expectedStrands = new List<Tuple<string, string, string>>();
                foreach (var strand in inputStrands)
                {
                    var from = Object(strand, "from");
                    var to = Object(strand, "to");
                    SymbolReference a, b;
                    if (!drawing.Functions.TryGetValue(Name(from, "id"), out a) ||
                        !drawing.Functions.TryGetValue(Name(to, "id"), out b))
                    {
                        drawing.Missing.Add(Required(strand, "core") + ": both verified harness endpoints are required.");
                        continue;
                    }
                    int p = PinIndex(a, from), q = PinIndex(b, to);
                    var above = AbsolutePin(a, p);
                    var below = AbsolutePin(b, q);
                    double x = Number(strand, "x");
                    if (!Near(above.X, x) || !Near(below.X, x) || above.Y <= top || below.Y >= bottom)
                        throw new ArgumentException("Align the verified harness endpoints vertically outside the two strand rows.");
                    expectedStrands.Add(Tuple.Create(Id(a) + ":" + p.ToString(Invariant),
                        Id(b) + ":" + q.ToString(Invariant), Required(strand, "core")));
                }
                var cable = EplanApiToolkit.NativeStrandCable(drawing.Project, drawing.Page,
                    drawing.Tag(Required(harness, "tag")), top, bottom,
                    Number(harness, "trunkX"), strands, Required(harness, "cableType", "type"),
                    Required(harness, "partNumber", "partNr"), ArticleVariant(harness),
                    Name(harness, "lengthMeters"), Integer(harness, "wireCount", strands.Length),
                    Text(Name(harness, "functionText")), drawing.Cores);
                drawing.Cables.Add(cable);
                foreach (var expected in expectedStrands)
                    drawing.ExpectedCableConnections.Add(Tuple.Create(expected.Item1, expected.Item2, cable, expected.Item3));
                if (Integer(harness, "wireCount", strands.Length) > strands.Length &&
                    !Boolean(harness, "unusedCoresVerified", false))
                    drawing.Missing.Add(cable.Name + ": unused or pending harness conductors require pin evidence.");
            }
            var channels = Table(spec, "stoChannels").ToArray();
            if (channels.Length == 0 && Name(spec, "stoEvidence").Length != 0 &&
                !Boolean(spec, "stoApplicable", true))
                return;
            if (channels.Length != 2 || Name(spec, "stoEvidence").Length == 0)
            {
                drawing.Missing.Add("Two independently verified STO routes or documented non-applicability required.");
                return;
            }
            var endpoints = new HashSet<string>(StringComparer.Ordinal);
            foreach (var channel in channels)
            {
                var from = Object(channel, "from");
                var to = Object(channel, "to");
                string fromId = Required(from, "id"), toId = Required(to, "id");
                SymbolReference fromSymbol, toSymbol;
                if (!drawing.Functions.TryGetValue(fromId, out fromSymbol) ||
                    !drawing.Functions.TryGetValue(toId, out toSymbol))
                    throw new ArgumentException("Both STO endpoints must resolve to placed native functions.");
                if (!endpoints.Add(Id(fromSymbol) + ":" + PinIndex(fromSymbol, from)) ||
                    !endpoints.Add(Id(toSymbol) + ":" + PinIndex(toSymbol, to)))
                    throw new ArgumentException("The two STO channels must use independent physical terminals.");
                if (!Table(spec, "wireRoutes").Any(route => SameTerminal(Object(route, "from"), from) &&
                    SameTerminal(Object(route, "to"), to)))
                    Route(drawing, channel);
            }
        }

        private static bool SameTerminal(IDictionary<string, object> a, IDictionary<string, object> b)
        {
            return Name(a, "id") == Name(b, "id") && Name(a, "pin") == Name(b, "pin");
        }

        private static void Plc(Drawing drawing)
        {
            var spec = drawing.Spec.Value;
            string moduleId = Required(spec, "moduleId");
            var device = Device(drawing, moduleId);
            var points = Table(spec, "points").ToArray();
            if (points.Length == 0)
            {
                drawing.Missing.Add("No actual PLC or safety module connection points supplied.");
                return;
            }
            string fullTag = drawing.Tag(Required(device, "tag", "deviceTag"));
            double left = Number(spec, "left", 36);
            double right = Number(spec, "right", 250);
            double bottom = Number(spec, "bottom", 90);
            double top = Number(spec, "top", 112);
            if (left >= right || bottom >= top || points.Length > 64)
                throw new ArgumentException("Invalid PLC box extents or oversized terminal list.");
            SymbolReference box;
            if (!drawing.Functions.TryGetValue(moduleId, out box))
            {
                var plc = SymbolReference.Create(Variant(drawing, "SPECIAL", "PLCC", 0), drawing.Page) as PLC;
                if (plc == null)
                    throw new InvalidOperationException("The native PLCC variant does not create a PLC box.");
                plc.Location = new PointD(left, top);
                plc.SetLogicalArea(new PointD(left, bottom), new PointD(right, top));
                plc.Name = fullTag;
                plc.IsMainFunction = true;
                var display = Object(spec, "moduleDisplay");
                ConfigureDevice(drawing, plc, display.Count == 0 ? device : display, device, moduleId, true);
                drawing.Functions.Add(moduleId, plc);
            }
            var pins = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in points.GroupBy(point => IsOutput(point)))
            {
                var ordered = group.ToArray();
                for (int index = 0; index < ordered.Length; index++)
                {
                    var point = ordered[index];
                    string pin = Required(point, "pin", "terminal");
                    if (!pins.Add(pin))
                        throw new ArgumentException("Duplicate module terminal: " + pin);
                    if (Name(point, "pinEvidence").Length == 0 || !Has(point, "definitionGroup", "definitionId"))
                    {
                        drawing.Missing.Add("PLC " + pin + ": approved pin mapping and function definition required.");
                        continue;
                    }
                    var position = new PointD(Number(point, "x", left + (right - left) / (ordered.Length + 1) * (index + 1)),
                        Number(point, "y", group.Key ? top + 3 : bottom - 3));
                    var terminal = (Function)SymbolReference.Create(Variant(drawing, "SPECIAL", "PLCCP",
                        Integer(point, "variant", group.Key ? 0 : 2)),
                        drawing.Page);
                    terminal.FunctionDefinition = new FunctionDefinition(drawing.Project, Eplan.EplApi.Base.Enums.FunctionCategory.PLCTerminal,
                        checked((short)Integer(point, "definitionGroup", 0)), checked((short)Integer(point, "definitionId", 0)));
                    PlacePinAt(terminal, position);
                    terminal.Name = fullTag;
                    terminal.IsMainFunction = false;
                    var split = pin.Split(new[] { ':' }, 2);
                    terminal.Properties.FUNC_CONNECTIONDESIGNATION[1] = split.Last();
                    if (split.Length == 2) terminal.Properties.FUNC_PLCPLUG_DESIGNATION_MANUAL = split[0];
                    string address = Name(point, "address");
                    if (address.Length != 0) terminal.Properties.FUNC_PLCADDRESS = address;
                    string text = First(point, "functionText", "description");
                    string polarity = Name(point, "polarity");
                    if (polarity.Length != 0) text += " [" + polarity + "]";
                    if (text.Length != 0) terminal.Properties.FUNC_TEXT = Text(text);
                    terminal.SwitchLocalPropertyPlacements(true);
                    foreach (var property in terminal.PropertyPlacements.ToArray()) property.Remove();
                    var justify = group.Key ? G.TextBase.JustificationType.BottomLeft : G.TextBase.JustificationType.TopLeft;
                    EplanApiToolkit.ShowProperty(terminal, Property(20022, 1), new PointD(1.0, group.Key ? 1.6 : -1.6), 1.5, justify);
                    EplanApiToolkit.ShowProperty(terminal, Properties.Function.FUNC_PLCADDRESS, new PointD(1.0, group.Key ? 4.0 : -4.0), 1.5, justify);
                    EplanApiToolkit.ShowProperty(terminal, Property(20301), new PointD(1.0, group.Key ? 6.4 : -6.4), 1.5, justify);
                    EplanApiToolkit.ShowProperty(terminal, Properties.Function.FUNC_TEXT, new PointD(1.0, group.Key ? 8.8 : -8.8), 1.5, justify);
                    string id = Name(point, "id");
                    drawing.Functions.Add(id.Length == 0 ? moduleId + ":" + pin : id, terminal);
                }
            }
        }

        private static bool IsOutput(IDictionary<string, object> point)
        {
            if (Name(point, "moduleSide") == "top" &&
                (Name(point, "direction").Equals("POWER", StringComparison.OrdinalIgnoreCase) ||
                 Name(point, "direction").Equals("COMMON", StringComparison.OrdinalIgnoreCase)))
                return true;
            switch (Required(point, "direction").ToUpperInvariant())
            {
                case "DO": case "AO": case "FDO": case "OUTPUT": return true;
                case "DI": case "AI": case "FDI": case "INPUT": case "POWER": case "COMMON": return false;
                default: throw new ArgumentException("Unknown PLC terminal direction: " + Name(point, "direction"));
            }
        }

        private static void Panel(Drawing drawing, EplanApiToolkit.MacroOriginOffsetCache cache, bool auto = false)
        {
            var spec = drawing.Spec.Value;
            double width = Positive(spec, "widthMm");
            double height = Positive(spec, "heightMm");
            double scale = Positive(spec, "scale");
            var origin = new PointD(Number(spec, "x", 10 * scale), Number(spec, "y", 12 * scale));
            var edge = new PointD(origin.X + width, origin.Y + height);
            if (!auto && (edge.X / scale > 297 || edge.Y / scale > 210 || origin.X < 0 || origin.Y < 0))
                throw new ArgumentException("Measured panel and chosen scale must fit A4 landscape.");
            drawing.Page.Properties.PAGE_SCALE = scale;
            string panelTag = Name(spec, "panelTag");
            var panel = new Function();
            panel.Create(drawing.Page, Variant(drawing, "SPECIAL", "PAN", 0), origin, edge);
            panel.Name = drawing.Tag(panelTag.Length == 0 ? drawing.Spec.Counter + "UE1" : panelTag);
            if (!auto)
                panel.Properties.FUNC_TEXT = Text(Name(spec, "title"));
            var placed = new List<Function>();
            var zones = Table(spec, "expansionZones").ToArray();
            double? networkY = null;
            foreach (var row in Table(spec, "placements"))
            {
                string id = Required(row, "deviceId");
                var device = Device(drawing, id);
                double x = Number(row, "x");
                double y = Number(row, "y");
                double partWidth = PanelDimension(row, device, "width");
                double partHeight = PanelDimension(row, device, "height");
                if (partWidth <= 0 || partHeight <= 0)
                {
                    drawing.Missing.Add(id + ": exact measured dimensions are required.");
                    continue;
                }
                if (x < 0 || y - partHeight / 2 < 0 || x + partWidth > width || y + partHeight / 2 > height)
                    throw new ArgumentException("Panel placement falls outside the measured plate: " + id);
                if (zones.Any(zone => IntersectsZone(zone, x, y, partWidth, partHeight)))
                    throw new ArgumentException("Panel placement intrudes into the expansion reserve: " + id);
                if (Boolean(row, "networkDevice", Boolean(device, "networkDevice", false)))
                {
                    if (networkY.HasValue && Math.Abs(networkY.Value - y) > 4)
                        drawing.Missing.Add(id + ": confirmed network devices occupy different rows. Review actual rail capacity.");
                    else
                        networkY = y;
                }
                string macro = MacroPath(drawing.Project, row, device, "panelMacroPath");
                string name = drawing.Tag(Required(device, "tag", "deviceTag"));
                var anchor = new PointD(origin.X + x, origin.Y + y);
                if (macro.Length == 0 || !File.Exists(macro))
                {
                    DrawRectangle(drawing.Page, new PointD(anchor.X, anchor.Y - partHeight / 2),
                        new PointD(anchor.X + partWidth, anchor.Y + partHeight / 2));
                    Label(drawing.Page, name, anchor, 1.4 * scale);
                    drawing.Missing.Add(id + ": native RT=6 macro unavailable. Drawing uses verified outline dimensions.");
                    continue;
                }
                string partNr = Required(device, "partNumber", "partNr", "model");
                string articleVariant = ArticleVariant(device, true);
                var article = EplanProjectCli.SafeProjectArticles(drawing.Project)
                    .SingleOrDefault(item => item.PartNr == partNr && item.VariantNr == articleVariant);
                if (article == null)
                {
                    drawing.Missing.Add(id + ": the exact article and variant need importing before native placement.");
                    continue;
                }
                int macroVariant = Integer(row, "macroVariant", 0);
                if (!ValidatePanelMacro(drawing.Project, article, macro, macroVariant))
                {
                    drawing.Missing.Add(id + ": article macro binding does not match the verified local RT=6 file.");
                    continue;
                }
                string checksum = Sha256(macro);
                PointD cachedOffset;
                bool cacheHit = cache != null && cache.TryGet(partNr, articleVariant, macroVariant, true, checksum, out cachedOffset);
                var ap = EplanApiToolkit.PlaceAlignedArticle(panel, drawing.Page, partNr, articleVariant,
                    macroVariant, anchor, anchor, true, .01, cache, checksum);
                if (cacheHit) drawing.MacroCacheHits++;
                else if (cache != null) drawing.MacroCacheMisses++;
                ap.Name = name;
                ap.IsMainFunction = false;
                if (ap.FunctionDefinition != null &&
                    ap.FunctionDefinition.FunctionCategory == Eplan.EplApi.Base.Enums.FunctionCategory.ArticlePlacement &&
                    ap.FunctionDefinition.Group == 1 && ap.FunctionDefinition.Id == 3 &&
                    !name.Contains(":"))
                {
                    ap.FunctionDefinition = new FunctionDefinition(drawing.Project,
                        Eplan.EplApi.Base.Enums.FunctionCategory.ArticlePlacement, 1, 1);
                }
                if (!ap.ArticleReferences.Any(reference => reference.PartNr == partNr && reference.VariantNr == articleVariant))
                    ap.AddArticleReference(partNr, articleVariant, 1);
                ap.Properties.FUNC_TEXT = Text(First(device, "name", "description", "functionText"));
                var bb = ap.GetBoundingBox();
                double actualWidth = Math.Abs(bb[1].X - bb[0].X);
                double actualHeight = Math.Abs(bb[1].Y - bb[0].Y);
                if (bb.Any(point => point.X < origin.X - .01 || point.X > origin.X + width + .01 ||
                    point.Y < origin.Y - .01 || point.Y > origin.Y + height + .01))
                    throw new InvalidOperationException("Saved article outline extends beyond its mounting plate: " + id);
                string mdMacros = PathMap.SubstitutePath("$(MD_MACROS)");
                bool vendorLibraryMacro = !String.IsNullOrEmpty(mdMacros) &&
                    (Path.GetFullPath(macro).StartsWith(Path.GetFullPath(mdMacros), StringComparison.OrdinalIgnoreCase) ||
                     (Boolean(row, "macroFromArticle", false) && EplanProjectCli.SafeProjectArticles(drawing.Project).Any(art =>
                         art.PartNr == partNr && art.VariantNr == articleVariant &&
                         ((!art.Properties.ARTICLE_MACRO.IsEmpty &&
                           PathMap.SubstitutePath((string)art.Properties.ARTICLE_MACRO).IndexOf(mdMacros, StringComparison.OrdinalIgnoreCase) >= 0) ||
                          (!art.Properties.ARTICLE_GROUPSYMBOLMACRO.IsEmpty &&
                           PathMap.SubstitutePath((string)art.Properties.ARTICLE_GROUPSYMBOLMACRO).IndexOf(mdMacros, StringComparison.OrdinalIgnoreCase) >= 0)))));
                bool widthMismatch = Math.Abs(actualWidth - partWidth) > 1;
                bool heightMismatch = vendorLibraryMacro
                    ? (actualHeight < partHeight * .90 - 1 || actualHeight > partHeight + 22)
                    : Math.Abs(actualHeight - partHeight) > 1;
                if (widthMismatch || heightMismatch)
                    drawing.Missing.Add(String.Format(Invariant,
                        "{0}: native placement is {1:0.##} x {2:0.##} mm; specified envelope is {3:0.##} x {4:0.##} mm.",
                        id, actualWidth, actualHeight, partWidth, partHeight));
                if (zones.Any(zone => IntersectsZone(zone, Math.Min(bb[0].X, bb[1].X) - origin.X,
                    (bb[0].Y + bb[1].Y) / 2 - origin.Y, actualWidth, actualHeight)))
                    throw new InvalidOperationException("Placed macro intrudes into the expansion reserve: " + id);
                placed.Add(ap);
            }
            if (Boolean(spec, "railSpaceAvailable", false) && zones.Length == 0)
                drawing.Missing.Add("The available rail requires a measured continuous expansion zone to the right.");
            foreach (var zone in zones)
            {
                double x = Number(zone, "x"), y = Number(zone, "y");
                double zoneWidth = Positive(zone, "width"), zoneHeight = Positive(zone, "height");
                if (x < 0 || y < 0 || x + zoneWidth > width || y + zoneHeight > height)
                    throw new ArgumentException("Expansion zone falls outside the measured plate.");
                string deviceId = Name(zone, "deviceId");
                if (deviceId.Length != 0)
                {
                    var host = Table(spec, "placements").SingleOrDefault(row => Name(row, "deviceId") == deviceId);
                    if (host == null || x < Number(host, "x") + PanelDimension(host, Device(drawing, deviceId), "width") ||
                        Number(host, "y") < y || Number(host, "y") > y + zoneHeight)
                        throw new ArgumentException("Expansion zone must be right of its module in the same rail.");
                }
                var point = new PointD(origin.X + x, origin.Y + y);
                EplanApiToolkit.DashedRectC(drawing.Page, point, new PointD(point.X + zoneWidth, point.Y + zoneHeight),
                    7, .14, 2.5 * scale, 1.5 * scale);
                string label = Name(zone, "label");
                Label(drawing.Page, label.Length == 0 ? "I/O expansion reserve" : label,
                    new PointD(point.X + scale, point.Y + scale), 1.4 * scale);
            }
            var articleLabels = new HashSet<string>(placed.SelectMany(article => article.ArticleReferences).Select(item => item.PartNr),
                StringComparer.Ordinal);
            if (auto)
                articleLabels.UnionWith(Table(spec, "placements")
                    .Select(row => Name(Device(drawing, Required(row, "deviceId")), "orderNumber"))
                    .Where(number => number.Length != 0));
            EplanApiToolkit.CleanMacroMetadata(drawing.Page.AllFirstLevelPlacements,
                text => !(text is G.PropertyPlacement) &&
                    (Regex.IsMatch(MacroLabel(text), @"(?i)\.(?:ema|emp)\b|\bpanel layout\b|^\s*variant [A-H]\s*$") ||
                        (auto && articleLabels.Contains(MacroLabel(text)))));
            if (placed.Count != 0)
            {
                EplanApiToolkit.NumberPanelRows(panel, placed, 4);
                if (auto)
                    PositionAutomaticPanelLegends(placed, scale, Boolean(spec, "alternateLegendSide", false));
            }
            string form = Name(spec, "embeddedForm");
            if (form.Length != 0)
            {
                if (placed.Count == 0 || !Has(spec, "legendX", "legendY"))
                    drawing.Missing.Add("Embedded legend requires native placements and a reviewed insertion point.");
                else
                    EplanApiToolkit.EmbedPanelLegend(drawing.Project, drawing.Page, panel, form,
                        new PointD(Number(spec, "legendX") * scale, Number(spec, "legendY") * scale));
            }
        }

        private static double PanelDimension(IDictionary<string, object> row, IDictionary<string, object> device, string key)
        {
            return Number(row, key + "Mm", Number(Object(device, "dimensionsMm"), key, 0));
        }

        private static bool ValidatePanelMacro(Project project, Article article, string macro, int variant)
        {
            if (String.IsNullOrEmpty(macro) || !String.Equals(Path.GetExtension(macro), ".ema", StringComparison.OrdinalIgnoreCase))
                return false;
            string fullMacro = Path.GetFullPath(macro);
            string[] candidates = {
                article.Properties.ARTICLE_GROUPSYMBOLMACRO.IsEmpty ? "" : (string)article.Properties.ARTICLE_GROUPSYMBOLMACRO,
                article.Properties.ARTICLE_MACRO.IsEmpty ? "" : (string)article.Properties.ARTICLE_MACRO
            };
            foreach (string raw in candidates)
            {
                if (String.IsNullOrEmpty(raw)) continue;
                string actual = PathMap.SubstitutePath(raw);
                if (!Path.IsPathRooted(actual)) actual = Path.Combine(PathMap.SubstitutePath("$(MD_MACROS)"), actual);
                if (!File.Exists(actual) ||
                    !String.Equals(Path.GetFullPath(actual), fullMacro, StringComparison.OrdinalIgnoreCase))
                    continue;
                using (var nativeMacro = new WindowMacro())
                {
                    nativeMacro.Open(actual, project, false);
                    var type = WindowMacro.Enums.RepresentationType.ArticlePlacement;
                    if (nativeMacro.RepresentationTypes.Contains(type) && nativeMacro.GetVariants(type).Contains(variant))
                        return true;
                }
            }
            return false;
        }

        private static string ResolveSchematicMacro(Project project, IDictionary<string, object> row,
            IDictionary<string, object> device, out int macroVariant, out bool fromArticle)
        {
            macroVariant = Integer(row, "macroVariant", 0);
            fromArticle = false;
            if (Boolean(row, "nativeSymbolOnly", false))
                return "";
            int representation = Integer(row, "representationType", 1);
            if (Boolean(row, "macroFromArticle", false))
            {
                string number = First(device, "partNumber", "partNr", "model");
                string artVariant = ArticleVariant(device, !System.Object.ReferenceEquals(row, device));
                var article = EplanProjectCli.SafeProjectArticles(project)
                    .SingleOrDefault(item => item.PartNr == number && item.VariantNr == artVariant);
                if (article != null)
                {
                    int wantedVariant = Integer(row, "articleMacroVariant", macroVariant);
                    string[] candidates = {
                        article.Properties.ARTICLE_MACRO.IsEmpty ? "" : (string)article.Properties.ARTICLE_MACRO,
                        article.Properties.ARTICLE_GROUPSYMBOLMACRO.IsEmpty ? "" : (string)article.Properties.ARTICLE_GROUPSYMBOLMACRO
                    };
                    foreach (string raw in candidates)
                    {
                        if (String.IsNullOrEmpty(raw)) continue;
                        string resolved = PathMap.SubstitutePath(raw);
                        if (!Path.IsPathRooted(resolved))
                            resolved = Path.Combine(PathMap.SubstitutePath("$(MD_MACROS)"), resolved);
                        if (EplanProjectCli.HasMacroVariant(resolved, representation.ToString(Invariant), wantedVariant))
                        {
                            macroVariant = wantedVariant;
                            fromArticle = true;
                            return resolved;
                        }
                    }
                }
            }
            string fallback = First(row, "schematicMacroPath", "macroPath");
            if (fallback.Length == 0)
                fallback = First(device, "schematicMacroPath", "macroPath");
            return fallback;
        }

        private static string MacroPath(Project project, IDictionary<string, object> row,
            IDictionary<string, object> device, string specificKey)
        {
            if (specificKey == "schematicMacroPath" && Boolean(row, "nativeSymbolOnly", false))
                return "";
            string macro = First(row, specificKey, "macroPath");
            if (macro.Length == 0)
                macro = First(device, specificKey, "macroPath");
            if (macro.Length != 0 || !Boolean(row, "macroFromArticle", false))
                return macro;
            string number = First(device, "partNumber", "partNr", "model");
            string variant = ArticleVariant(device, !System.Object.ReferenceEquals(row, device));
            var article = EplanProjectCli.SafeProjectArticles(project)
                .SingleOrDefault(item => item.PartNr == number && item.VariantNr == variant);
            if (article == null)
                return "";
            int mv = Integer(row, "macroVariant", 0);
            string[] candidates = specificKey == "schematicMacroPath"
                ? new[] {
                    article.Properties.ARTICLE_MACRO.IsEmpty ? "" : (string)article.Properties.ARTICLE_MACRO,
                    article.Properties.ARTICLE_GROUPSYMBOLMACRO.IsEmpty ? "" : (string)article.Properties.ARTICLE_GROUPSYMBOLMACRO
                }
                : new[] {
                    article.Properties.ARTICLE_GROUPSYMBOLMACRO.IsEmpty ? "" : (string)article.Properties.ARTICLE_GROUPSYMBOLMACRO,
                    article.Properties.ARTICLE_MACRO.IsEmpty ? "" : (string)article.Properties.ARTICLE_MACRO
                };
            string wantedRt = specificKey == "panelMacroPath" ? "6" : null;
            string firstResolved = "";
            foreach (string raw in candidates)
            {
                if (String.IsNullOrEmpty(raw)) continue;
                string resolved = PathMap.SubstitutePath(raw);
                if (!Path.IsPathRooted(resolved)) resolved = Path.Combine(PathMap.SubstitutePath("$(MD_MACROS)"), resolved);
                if (firstResolved.Length == 0) firstResolved = resolved;
                if (wantedRt == null || EplanProjectCli.HasMacroVariant(resolved, wantedRt, mv))
                    return resolved;
            }
            return firstResolved;
        }

        private static void DeoverlapVendorMacroTexts(Placement[] addedPlacements)
        {
            var texts = addedPlacements.OfType<G.Text>()
                .Where(t => t.IsValid && !String.IsNullOrWhiteSpace(MacroLabel(t)))
                .OrderByDescending(t => t.Location.Y)
                .ThenBy(t => t.Location.X)
                .ToArray();
            // Separate tightly packed silkscreen labels inside vendor Data Portal macros (e.g. brand/model
            // two-line titles, clustered power-LED glyphs, or terminal captions touching pin numbers).
            var pinLocations = addedPlacements.OfType<Function>()
                .Where(f => f.IsValid && !f.IsMainFunction && f.Pins.Length == 1)
                .Select(f => f.Location).ToArray();
            foreach (var t in texts)
            {
                string lbl = MacroLabel(t).Trim();
                if ((lbl == "PE" || lbl == "M" || lbl == "L+" || lbl == "FE") &&
                    pinLocations.Any(p => Math.Abs(p.X - t.Location.X) < 3.0 && p.Y > t.Location.Y && p.Y - t.Location.Y < 4.5))
                {
                    t.Location = new PointD(t.Location.X, t.Location.Y - 1.1);
                }
            }
            for (int pass = 0; pass < 3; pass++)
            {
                bool moved = false;
                for (int i = 0; i < texts.Length; i++)
                {
                    var a = texts[i];
                    if (!a.IsValid) continue;
                    string la = MacroLabel(a).Trim();
                    double wa = Math.Max(1.2, la.Length * a.Height * 0.65);
                    for (int j = i + 1; j < texts.Length; j++)
                    {
                        var b = texts[j];
                        if (!b.IsValid) continue;
                        string lb = MacroLabel(b).Trim();
                        double wb = Math.Max(1.2, lb.Length * b.Height * 0.65);
                        double dx = Math.Abs(a.Location.X - b.Location.X);
                        double dy = Math.Abs(a.Location.Y - b.Location.Y);
                        double maxH = Math.Max(a.Height, b.Height);
                        if (dx < Math.Max(wa, wb) * 0.85 && dy < maxH * 1.38)
                        {
                            if (la.Length <= 2 && lb.Length <= 2 && dx < 2.2)
                            {
                                // Clustered micro-glyphs like L / + / M next to a vendor LED
                                if (lb == "+")
                                    b.Location = new PointD(a.Location.X + a.Height * 0.85, a.Location.Y);
                                else if (b.Location.Y <= a.Location.Y)
                                    b.Location = new PointD(b.Location.X, a.Location.Y - maxH * 1.45);
                                else
                                    a.Location = new PointD(a.Location.X, b.Location.Y - maxH * 1.45);
                            }
                            else
                            {
                                double shift = (maxH * 1.45 - dy) / 2.0 + 0.15;
                                if (a.Location.Y >= b.Location.Y)
                                {
                                    a.Location = new PointD(a.Location.X, a.Location.Y + shift);
                                    b.Location = new PointD(b.Location.X, b.Location.Y - shift);
                                }
                                else
                                {
                                    b.Location = new PointD(b.Location.X, b.Location.Y + shift);
                                    a.Location = new PointD(a.Location.X, a.Location.Y - shift);
                                }
                            }
                            moved = true;
                        }
                    }
                }
                if (!moved) break;
            }
        }

        private static string MacroLabel(G.TextBase text)
        {
            var contents = text.Contents;
            string english = contents.GetStringToDisplay(ISOCode.Language.L_en_US);
            return (String.IsNullOrWhiteSpace(english) ? contents.ToString() : english).Trim();
        }

        private static bool IntersectsZone(IDictionary<string, object> zone, double x, double y, double width, double height)
        {
            double left = Number(zone, "x");
            double bottom = Number(zone, "y");
            return x < left + Positive(zone, "width") && x + width > left &&
                y - height / 2 < bottom + Positive(zone, "height") && y + height / 2 > bottom;
        }

        private static void Route(Drawing drawing, IDictionary<string, object> route)
        {
            var from = Object(route, "from");
            var to = Object(route, "to");
            SymbolReference a, b;
            string source = Required(from, "id");
            string target = Required(to, "id");
            if (!drawing.Functions.TryGetValue(source, out a) || !drawing.Functions.TryGetValue(target, out b))
            {
                drawing.Missing.Add("Route " + source + " to " + target + ": native endpoint unavailable.");
                return;
            }
            int p = PinIndex(a, from), q = PinIndex(b, to);
            PointD startPt = AbsolutePin(a, p), endPt = AbsolutePin(b, q);
            PointD[] vertices;
            if (Boolean(route, "autoFanFromStart", false))
            {
                if (Near(startPt.X, endPt.X))
                    vertices = new[] { startPt, endPt };
                else
                {
                    double elbowY = Number(route, "fanElbowY", Math.Round((startPt.Y + endPt.Y) / 2.0));
                    vertices = new[] { startPt, new PointD(startPt.X, elbowY), new PointD(endPt.X, elbowY), endPt };
                }
            }
            else
                vertices = new[] { startPt }.Concat(Table(route, "corners").Select(Point)).Concat(new[] { endPt }).ToArray();
            NativePath(drawing, vertices);
            string number = Name(route, "number");
            if (number.Length != 0)
            {
                int segIndex = Math.Max(0, Math.Min(vertices.Length - 2, Integer(route, "labelSegment", 0)));
                PointD s0 = vertices[segIndex], s1 = vertices[segIndex + 1];
                bool horizontal = Near(s0.Y, s1.Y);
                PlaceWireNumber(drawing, a, p, b, q, number,
                    new PointD((s0.X + s1.X) / 2, (s0.Y + s1.Y) / 2),
                    Name(route, "color"), Has(route, "crossSectionMm2") ? (double?)Positive(route, "crossSectionMm2") : null,
                    horizontal, Boolean(route, "showGaugeTick", false));
            }
            Expect(drawing, a, p, b, q);
            var branches = Table(route, "branches").ToArray();
            if (branches.Length != 0)
                WireBranches(drawing, vertices, a, p, b, q, branches);
        }

        // A physical pin is placed once. Native tees fan a routed conductor out to
        // additional terminals. EPLAN may choose either ordering of the net targets.
        private static void WireBranches(Drawing drawing, PointD[] trunk, SymbolReference start,
            int startIndex, SymbolReference end, int endIndex, IDictionary<string, object>[] branches)
        {
            string net = Id(start) + ":" + startIndex.ToString(Invariant);
            drawing.AutoNets.Add(net, net);
            drawing.AutoNets.Add(Id(end) + ":" + endIndex.ToString(Invariant), net);
            var taps = new List<PointD>();
            foreach (var branch in branches)
            {
                var terminal = Object(branch, "to");
                var target = drawing.Functions[Required(terminal, "id")];
                int pin = PinIndex(target, terminal);
                PointD tap = Point(Object(branch, "tap"));
                var path = new[] { tap }.Concat(Table(branch, "corners").Select(Point))
                    .Concat(new[] { AbsolutePin(target, pin) }).ToArray();
                bool vertical = Near(tap.X, path[1].X);
                int hits = 0;
                for (int i = 1; i < trunk.Length; i++)
                {
                    PointD u = trunk[i - 1], v = trunk[i];
                    if (vertical ? Near(u.Y, v.Y) && Near(tap.Y, u.Y) &&
                        tap.X > Math.Min(u.X, v.X) + .001 && tap.X < Math.Max(u.X, v.X) - .001 :
                        Near(u.X, v.X) && Near(tap.X, u.X) &&
                        tap.Y > Math.Min(u.Y, v.Y) + .001 && tap.Y < Math.Max(u.Y, v.Y) - .001) hits++;
                }
                if (hits != 1 || taps.Any(t => Near(t.X, tap.X) && Near(t.Y, tap.Y)))
                    throw new ArgumentException("Each tee must be a distinct perpendicular tap inside one trunk segment.");
                taps.Add(tap);
                NativePath(drawing, path);
                EplanSchematicDsl.AddTee(drawing.Page, tap, vertical
                    ? (path[1].Y > tap.Y ? EplanSchematicDsl.TeeStem.Up : EplanSchematicDsl.TeeStem.Down)
                    : (path[1].X > tap.X ? EplanSchematicDsl.TeeStem.Right : EplanSchematicDsl.TeeStem.Left));
                drawing.AutoNets.Add(Id(target) + ":" + pin.ToString(Invariant), net);
                Expect(drawing, start, startIndex, target, pin);
            }
        }

        private static void PlaceWireNumber(Drawing drawing, SymbolReference a, int p, SymbolReference b, int q,
            string number, PointD point, string color = "", double? crossSectionMm2 = null,
            bool horizontal = false, bool showGaugeTick = false)
        {
            var definition = (ConnectionDefinitionPoint)SymbolReference.Create(Variant(drawing, "SPECIAL", "CDPNG", 0), drawing.Page);
            definition.Location = point;
            if (color.Length != 0)
                definition.Properties.CONNECTION_WIRENUMBER = color;
            if (crossSectionMm2.HasValue)
            {
                definition.Properties.CONNECTION_WIRECROSSSECTION = crossSectionMm2.Value.ToString(Invariant);
                definition.Properties.CONNECTION_WIRECROSSSECTION_UNIT = 1;
            }
            bool assigned = false;
            try { definition.Properties.CDP_CON_DESIGNATION = number; assigned = true; }
            catch (BaseException) { }
            if (!assigned)
                try { definition.Properties.CONNECTION_DESIGNATION = number; assigned = true; }
                catch (BaseException) { }
            definition.SwitchLocalPropertyPlacements(true);
            foreach (var existing in definition.PropertyPlacements.ToArray())
                existing.Remove();
            if (showGaugeTick && !horizontal)
            {
                var tick = new G.Line();
                tick.Create(drawing.Page, new PointD(point.X - 1.5, point.Y + 1.5), new PointD(point.X + 1.5, point.Y - 1.5));
                tick.Pen = new G.Pen(0, 0, 1, .28, tick.Pen.LineEndType);
                if (color.Length != 0)
                {
                    var cTxt = EplanSchematicDsl.AddZoneLabel(drawing.Page, color, new PointD(point.X + 1.8, point.Y + 0.5), 1.3);
                    cTxt.Justification = G.TextBase.JustificationType.BottomLeft;
                    cTxt.TextColorId = 5;
                }
                if (crossSectionMm2.HasValue)
                {
                    var gTxt = EplanSchematicDsl.AddZoneLabel(drawing.Page, crossSectionMm2.Value.ToString(Invariant) + "mm²",
                        new PointD(point.X + 1.8, point.Y - 0.5), 1.25);
                    gTxt.Justification = G.TextBase.JustificationType.TopLeft;
                    gTxt.TextColorId = 5;
                }
            }
            else if (assigned)
                EplanApiToolkit.AppendProperty(definition, Property(31011),
                    horizontal ? new PointD(0, 1.5) : new PointD(-1.1, 0), 1.45,
                    horizontal ? G.TextBase.JustificationType.BottomCenter : G.TextBase.JustificationType.MiddleRight);
            else
                drawing.Missing.Add("Wire designation " + number + " requires the host's native label property.");
            string key = Id(a) + ":" + p.ToString(Invariant) + "|" + Id(b) + ":" + q.ToString(Invariant);
            if (!drawing.WireNumbers.ContainsKey(key))
                drawing.WireNumbers.Add(key, number);
        }

        private static void ApplyInterruptionLabelStyle(InterruptionPoint ip, string style)
        {
            if (String.IsNullOrEmpty(style)) return;
            string full = ip.Name;
            int plus = full.IndexOf('+');
            int dash = full.IndexOf('-', plus >= 0 ? plus : 0);
            if (dash >= 0 && dash + 1 < full.Length)
            {
                ip.VisibleName = full.Substring(dash + 1);
                if (ip.Name != full) ip.Name = full;
            }
            ip.SwitchLocalPropertyPlacements(true);
            foreach (var p in ip.PropertyPlacements.ToArray()) p.Remove();
            string s = style.Trim().ToLowerInvariant();
            if (s == "vertical" || s == "verticallabelonly")
            {
                var pName = EplanApiToolkit.AppendProperty(ip, Property(20010), new PointD(-1.6, -3.2), 1.65,
                    G.TextBase.JustificationType.BottomRight);
                pName.Rotation = Math.PI / 2.0;
                if (s == "vertical")
                {
                    var pXref = EplanApiToolkit.AppendProperty(ip, Property(24301), new PointD(1.8, -3.2), 1.45,
                        G.TextBase.JustificationType.TopRight);
                    pXref.Rotation = Math.PI / 2.0;
                }
            }
            else if (s == "below" || s == "belowlabelonly")
            {
                EplanApiToolkit.AppendProperty(ip, Property(20010), new PointD(0, -4.2), 1.7,
                    G.TextBase.JustificationType.TopCenter);
                if (s == "below")
                    EplanApiToolkit.AppendProperty(ip, Property(24301), new PointD(0, -7.4), 1.4,
                        G.TextBase.JustificationType.TopCenter);
            }
            else if (s == "above" || s == "abovelabelonly")
            {
                EplanApiToolkit.AppendProperty(ip, Property(20010), new PointD(0, 4.4), 1.7,
                    G.TextBase.JustificationType.BottomCenter);
                if (s == "above")
                    EplanApiToolkit.AppendProperty(ip, Property(24301), new PointD(0, 7.6), 1.4,
                        G.TextBase.JustificationType.BottomCenter);
            }
            else if (s == "horizontalright" || s == "horizontalrightlabelonly")
            {
                EplanApiToolkit.AppendProperty(ip, Property(20010), new PointD(3.2, 3.6), 1.7,
                    G.TextBase.JustificationType.TopLeft);
                if (s == "horizontalright")
                    EplanApiToolkit.AppendProperty(ip, Property(24301), new PointD(3.2, -1.5), 1.4,
                        G.TextBase.JustificationType.TopLeft);
            }
            else if (s == "horizontalleft" || s == "horizontalleftlabelonly")
            {
                EplanApiToolkit.AppendProperty(ip, Property(20010), new PointD(-3.2, 3.6), 1.7,
                    G.TextBase.JustificationType.TopRight);
                if (s == "horizontalleft")
                    EplanApiToolkit.AppendProperty(ip, Property(24301), new PointD(-3.2, -1.5), 1.4,
                        G.TextBase.JustificationType.TopRight);
            }
        }

        private static void PlaceValveCable(Drawing drawing, IDictionary<string, object> spec)
        {
            string tag = drawing.Tag(Required(spec, "tag"));
            if (drawing.Cables.Any(item => item.Name == tag))
                throw new ArgumentException("A physical cable tag is repeated: " + tag);
            double x = Number(spec, "x");
            double top = Number(spec, "topY");
            double bottom = Number(spec, "bottomY");
            var upper = ValveSegment(drawing, Object(spec, "upper"), x, top);
            var lower = ValveSegment(drawing, Object(spec, "lower"), x, bottom);
            if (upper.Item2 == lower.Item1 || upper.Item1 == lower.Item2)
                throw new ArgumentException("Valve cable segments must use separate physical connection points.");
            double? length = Has(spec, "lengthMeters") ? (double?)Positive(spec, "lengthMeters") : null;
            var cable = EplanApiToolkit.ValveCable(drawing.Project, drawing.Page, tag, x, top, bottom,
                Required(spec, "cableType"), length, Integer(spec, "wireCount", 2), drawing.Cores,
                First(spec, "partNumber", "partNr"), ArticleVariant(spec));
            drawing.Cables.Add(cable);
            drawing.ExpectedCableConnections.Add(Tuple.Create(upper.Item1, upper.Item2, cable, "1"));
            drawing.ExpectedCableConnections.Add(Tuple.Create(lower.Item1, lower.Item2, cable, "2"));
        }

        private static Tuple<string, string> ValveSegment(Drawing drawing, IDictionary<string, object> route,
            double x, double y)
        {
            var from = Object(route, "from");
            var to = Object(route, "to");
            var a = drawing.Functions[Required(from, "id")];
            var b = drawing.Functions[Required(to, "id")];
            int p = PinIndex(a, from), q = PinIndex(b, to);
            PointD first = AbsolutePin(a, p), last = AbsolutePin(b, q);
            if (!Near(first.X, x) || !Near(last.X, x) || first.Y <= y || last.Y >= y)
                throw new ArgumentException("Each valve cable definition must cross a vertical, downward route between its verified terminals.");
            NativePath(drawing, new[] { first, last });
            return Tuple.Create(Id(a) + ":" + p.ToString(Invariant), Id(b) + ":" + q.ToString(Invariant));
        }

        private static void NativePath(Drawing drawing, PointD[] vertices)
        {
            for (int index = 1; index < vertices.Length; index++)
            {
                bool dx = Near(vertices[index].X, vertices[index - 1].X);
                bool dy = Near(vertices[index].Y, vertices[index - 1].Y);
                if (dx == dy)
                    throw new ArgumentException("Native routes require nonzero orthogonal segments at verified pins.");
                PointD first = vertices[index - 1], last = vertices[index];
                if (drawing.PathSegments.Any(other => InteriorCrosses(first, last, other.Item1, other.Item2)))
                    throw new ArgumentException("Two explicit conductors cross. Prepare an orthogonal route with separated signal groups.");
                drawing.PathSegments.Add(Tuple.Create(first, last));
            }
            for (int index = 1; index < vertices.Length - 1; index++)
            {
                var node = vertices[index];
                var before = vertices[index - 1];
                var next = vertices[index + 1];
                if (Near(before.X, node.X) == Near(next.X, node.X))
                    throw new ArgumentException("Only genuine right-angle corners belong in the route.");
                bool right = before.X > node.X + .001 || next.X > node.X + .001;
                bool above = before.Y > node.Y + .001 || next.Y > node.Y + .001;
                int corner = right ? (above ? 1 : 0) : (above ? 2 : 3);
                var connectionSymbol = SymbolReference.Create(Variant(drawing, "SPECIAL", "CO", corner), drawing.Page);
                connectionSymbol.Location = node;
            }
        }

        private static bool InteriorCrosses(PointD a, PointD b, PointD c, PointD d)
        {
            bool firstVertical = Near(a.X, b.X);
            if (firstVertical == Near(c.X, d.X)) return false;
            if (!firstVertical) return InteriorCrosses(c, d, a, b);
            return a.X > Math.Min(c.X, d.X) + .001 && a.X < Math.Max(c.X, d.X) - .001 &&
                c.Y > Math.Min(a.Y, b.Y) + .001 && c.Y < Math.Max(a.Y, b.Y) - .001;
        }

        private static void Expect(Drawing drawing, SymbolReference a, int p, SymbolReference b, int q)
        {
            drawing.ExpectedConnections.Add(Tuple.Create(Id(a) + ":" + p.ToString(Invariant),
                Id(b) + ":" + q.ToString(Invariant)));
        }

        private static Connection[] Connections(Drawing drawing)
        {
            // The native page filter omits cable strands even when both endpoints are on the page.
            return new DMObjectsFinder(drawing.Project).GetConnections(null)
                .Where(connection => connection.IsValid &&
                    (drawing.Page.Equals(connection.Page) ||
                     (connection.StartSymbolReference != null && drawing.Page.Equals(connection.StartSymbolReference.Page)) ||
                     (connection.EndSymbolReference != null && drawing.Page.Equals(connection.EndSymbolReference.Page))))
                .ToArray();
        }

        private static void SetWireNumbers(Drawing drawing)
        {
            if (drawing.WireNumbers.Count == 0)
                return;
            foreach (var connection in Connections(drawing))
            {
                if (connection.StartSymbolReference == null || connection.EndSymbolReference == null)
                    continue;
                string a = Id(connection.StartSymbolReference) + ":" + connection.StartIndex.ToString(Invariant);
                string b = Id(connection.EndSymbolReference) + ":" + connection.EndIndex.ToString(Invariant);
                string requested;
                if (drawing.WireNumbers.TryGetValue(a + "|" + b, out requested) ||
                    drawing.WireNumbers.TryGetValue(b + "|" + a, out requested))
                    connection.Properties.CONNECTION_DESIGNATION = requested;
            }
        }

        private static void InspectConnections(Drawing drawing)
        {
            var connections = Connections(drawing);
            drawing.NativeConnectionCount = connections.Length;
            var pairs = new HashSet<string>(StringComparer.Ordinal);
            var nativeNets = new EplanProjectCli.ConnectedGroups();
            var local = new LocalWireGraph(drawing.Page);
            var cablePairs = new HashSet<Tuple<string, string, string, string>>();
            var cableTally = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var connection in connections)
            {
                if (connection.StartSymbolReference != null && connection.EndSymbolReference != null)
                {
                    string a = Id(connection.StartSymbolReference) + ":" + connection.StartIndex.ToString(Invariant);
                    string b = Id(connection.EndSymbolReference) + ":" + connection.EndIndex.ToString(Invariant);
                    pairs.Add(a + "|" + b);
                    pairs.Add(b + "|" + a);
                    string netA, netB;
                    if (drawing.AutoNets.TryGetValue(a, out netA) && drawing.AutoNets.TryGetValue(b, out netB))
                    {
                        if (netA == netB) nativeNets.Join(a, b);
                        else drawing.Missing.Add("Native auto layout joined distinct declared nets: " + a + " to " + b + ".");
                    }
                    var routedCable = connection.CableDefinitionLine;
                    if (routedCable != null && routedCable.IsValid)
                    {
                        string core = "";
                        try { core = (string)connection.Properties.CONNECTION_WIRENUMBER; }
                        catch (EmptyPropertyException) { }
                        catch (PropertyNotFoundException) { }
                        cablePairs.Add(Tuple.Create(a, b, routedCable.Name, core));
                        cablePairs.Add(Tuple.Create(b, a, routedCable.Name, core));
                    }
                }
                var cable = connection.CableDefinitionLine;
                if (cable != null && cable.IsValid)
                {
                    int count;
                    cableTally.TryGetValue(Id(cable), out count);
                    cableTally[Id(cable)] = count + 1;
                }
            }
            foreach (var expected in drawing.ExpectedConnections)
                if (!pairs.Contains(expected.Item1 + "|" + expected.Item2) &&
                    nativeNets.Root(expected.Item1) != nativeNets.Root(expected.Item2) &&
                    !local.RoutedInterruption(expected.Item1, expected.Item2))
                    drawing.Missing.Add("Native readback did not resolve " + expected.Item1 + " to " + expected.Item2 + ".");
            foreach (var expected in drawing.ExpectedCableConnections)
                if (!cablePairs.Contains(Tuple.Create(expected.Item1, expected.Item2, expected.Item3.Name, expected.Item4)))
                    drawing.Missing.Add("Native readback did not resolve " + expected.Item3.Name + " core " + expected.Item4 +
                        " from " + expected.Item1 + " to " + expected.Item2 + ".");
            foreach (var cable in drawing.Cables)
            {
                int count;
                if (!cableTally.TryGetValue(Id(cable), out count) || count == 0)
                    drawing.Missing.Add("Native cable has no attached connection: " + cable.Name + ".");
            }
        }

        private static int PinIndex(SymbolReference symbol, IDictionary<string, object> field)
        {
            string pin = Name(field, "pin");
            var function = symbol as Function;
            if (function == null && symbol is InterruptionPoint) return 0;
            if (function == null) throw new ArgumentException("The native symbol has no supported electrical pin.");
            if (Has(field, "pinIndex"))
            {
                int index = Integer(field, "pinIndex", -1);
                if (index < 0 || index >= function.Pins.Length || (pin.Length != 0 && function.Pins[index].Name != pin))
                    throw new ArgumentException("The pin index does not match the checked terminal on " + function.Name + ".");
                return index;
            }
            if (pin.Length == 0 && function.Pins.Length == 1) return 0;
            var matches = Enumerable.Range(0, function.Pins.Length).Where(index => function.Pins[index].Name == pin).ToArray();
            if (matches.Length != 1)
                throw new ArgumentException("Pin is missing or ambiguous on " + function.Name + ": " + pin);
            return matches[0];
        }

        private static PointD AbsolutePin(SymbolReference symbol, int index)
        {
            var function = symbol as Function;
            if (function == null && symbol is InterruptionPoint) return symbol.Location;
            if (function == null) throw new ArgumentException("The native symbol has no supported electrical pin.");
            var pin = function.Pins[index].Location;
            return new PointD(function.Location.X + pin.X, function.Location.Y + pin.Y);
        }

        private static void PlacePinAt(Function item, PointD destination)
        {
            var offset = item.Pins[0].Location;
            item.Location = new PointD(destination.X - offset.X, destination.Y - offset.Y);
        }

        private static SymbolVariant Variant(Drawing drawing, string library, string symbol, int number)
        {
            return EplanApiToolkit.SymbolVariantCache.Get(drawing.Project, library, symbol, number);
        }

        private static IDictionary<string, object> Device(Drawing drawing, string id)
        {
            IDictionary<string, object> row;
            if (!drawing.Devices.TryGetValue(id, out row))
                throw new ArgumentException("Unknown device ID: " + id);
            return row;
        }

        private static AnyPropertyId Property(int id, short index = 0)
        {
            var result = new AnyPropertyId();
            result.AsInt = id;
            if (index != 0) result.Index = index;
            return result;
        }

        private static MultiLangString Text(string value)
        {
            var text = new MultiLangString();
            if (!String.IsNullOrEmpty(value))
            {
                text.AddString(ISOCode.Language.L_en_US, value);
                text.AddString(ISOCode.Language.L_zh_CN, value);
            }
            return text;
        }

        private static void Label(Page page, string value, PointD point, double height)
        {
            var label = new G.Text();
            label.Create(page, Text(value), height);
            label.Location = point;
            label.Justification = G.TextBase.JustificationType.BottomLeft;
        }

        private static void DrawRectangle(Page page, PointD first, PointD last)
        {
            var rectangle = new G.Rectangle();
            rectangle.Create(page);
            rectangle.SetArea(first, last);
        }

        private static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        private static bool Near(double a, double b) { return Math.Abs(a - b) < .001; }
        private static string Id(StorableObject item)
        {
            return item.TypeIdentifier.ToString(Invariant) + "/" + item.ObjectIdentifier.ToString(Invariant);
        }
        private static string ArticleVariant(IDictionary<string, object> row, bool acceptDeviceAlias = false)
        {
            string result = acceptDeviceAlias ? First(row, "articleVariant", "variant") : Name(row, "articleVariant");
            return result.Length == 0 ? "1" : result;
        }
        private static PointD Point(IDictionary<string, object> row)
        {
            return new PointD(Number(row, "x"), Number(row, "y"));
        }
        private static string Describe(object value)
        {
            var map = value as IDictionary<string, object>;
            if (map != null) return First(map, "message", "reason", "field", "id");
            return Convert.ToString(value, Invariant) ?? "";
        }
        private static bool Has(IDictionary<string, object> row, params string[] keys)
        {
            return keys.All(key => row.ContainsKey(key) && row[key] != null);
        }
        private static string Name(IDictionary<string, object> row, string key)
        {
            object value;
            return row.TryGetValue(key, out value) && value != null ? Describe(value).Trim() : "";
        }
        private static string First(IDictionary<string, object> row, params string[] keys)
        {
            return keys.Select(key => Name(row, key)).FirstOrDefault(value => value.Length > 0) ?? "";
        }
        private static string Required(IDictionary<string, object> row, params string[] keys)
        {
            string result = First(row, keys);
            if (result.Length == 0) throw new ArgumentException("Missing required project-spec field: " + keys[0]);
            return result;
        }
        private static bool Boolean(IDictionary<string, object> row, string key, bool fallback)
        {
            return Has(row, key) ? Convert.ToBoolean(row[key], Invariant) : fallback;
        }
        private static double Number(IDictionary<string, object> row, string key, double fallback = Double.NaN)
        {
            double value = Has(row, key) ? Convert.ToDouble(row[key], Invariant) : fallback;
            if (Double.IsNaN(value) || Double.IsInfinity(value))
                throw new ArgumentException("Supply a finite number for " + key + ".");
            return value;
        }
        private static double Positive(IDictionary<string, object> row, string key)
        {
            double value = Number(row, key);
            if (value <= 0) throw new ArgumentException(key + " must be positive.");
            return value;
        }
        private static int Integer(IDictionary<string, object> row, string key, int fallback)
        {
            double value = Number(row, key, fallback);
            if (value != Math.Floor(value))
                throw new ArgumentException(key + " must be an integer.");
            return checked((int)value);
        }
        private static IDictionary<string, object> Object(IDictionary<string, object> row, string key)
        {
            if (!Has(row, key)) return new Dictionary<string, object>();
            var map = row[key] as IDictionary<string, object>;
            if (map == null) throw new ArgumentException("Expected an object for " + key + ".");
            return map;
        }
        private static IEnumerable<object> Values(IDictionary<string, object> row, string key)
        {
            if (!Has(row, key)) return new object[0];
            var list = row[key] as IList;
            if (list == null) throw new ArgumentException("Expected an array for " + key + ".");
            return list.Cast<object>();
        }
        private static IEnumerable<IDictionary<string, object>> Table(IDictionary<string, object> row, string key)
        {
            return Values(row, key).Select(value => {
                var map = value as IDictionary<string, object>;
                if (map == null) throw new ArgumentException("Expected an object in " + key + ".");
                return map;
            });
        }
    }
}
