using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using Eplan.EplApi.System;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        public static int Run(string platformBin, string variantBin, string[] arguments)
        {
            if (arguments.Length < 3)
                throw new ArgumentException("Supply a command, input and output. Run the launcher with --help.");
            string command = arguments[0];
            if (command == "run-builder")
                return RunBuilder(platformBin, variantBin, arguments);
            if (command == "build-project-dsl")
            {
                int dslExit = 2;
                bool handled = false;
                BuildProjectDslHook(platformBin, variantBin, arguments, ref dslExit, ref handled);
                if (!handled)
                    throw new NotSupportedException("The build-project-dsl orchestrator module is not compiled in this assembly.");
                return dslExit;
            }
            if (!new[] { "inspect", "audit", "probe-panel", "export-pdf", "verify-all", "create-seed",
                "verify-panel-form", "generate-pages", "build-reports", "render-dxf", "create-2d-macro",
                "probe-geometry", "sync-articles" }.Contains(command))
                throw new ArgumentException("Unknown command: " + command);
            if (command == "create-seed" && arguments[1] == "--from-eplan-base")
                arguments = new[] { command }.Concat(arguments.Skip(2)).Concat(new[] { "--from-eplan-base" }).ToArray();
            bool implicitSeedSource = command == "create-seed" &&
                (arguments.Length == 2 || arguments[2].StartsWith("--", StringComparison.Ordinal));
            int positionals = implicitSeedSource ? 2 : command == "generate-pages" ? 4 :
                command == "render-dxf" || command == "create-2d-macro" ? 5 : 3;
            if (arguments.Length < positionals)
                throw new ArgumentException("Missing input or output for " + command + ". Run the launcher with --help.");
            string[] permitted;
            switch (command)
            {
                case "export-pdf": permitted = new[] { "--scheme", "--pages" }; break;
                case "audit": permitted = new[] { "--delivery-mode", "--plan", "--expected-frame" }; break;
                case "verify-all": permitted = new[] { "--tasks", "--scheme", "--delivery-mode", "--plan", "--expected-frame" }; break;
                case "create-seed": permitted = new[] { "--keep-pages", "--empty-pages", "--forms", "--frame", "--apply-frame",
                    "--from-eplan-base", "--project-name", "--author", "--editor", "--company", "--project-description" }; break;
                case "generate-pages": permitted = new[] { "--pages", "--cabinet", "--no-backup", "--macro-cache",
                    "--catalog", "--macro-dir" }; break;
                case "sync-articles": permitted = new[] { "--spec", "--catalog", "--macro-dir" }; break;
                case "build-reports": permitted = new[] { "--forms", "--export-pdf", "--scheme", "--backup-zw1",
                    "--base-zw9", "--verify-restore", "--verify-base", "--allow-incomplete", "--plan" }; break;
                case "render-dxf": permitted = new[] { "--scale", "--offset", "--create-page", "--no-backup" }; break;
                case "create-2d-macro": permitted = new[] { "--style", "--category", "--representation" }; break;
                case "probe-geometry": permitted = new[] { "--page", "--library", "--symbol", "--variant" }; break;
                default: permitted = new string[0]; break;
            }
            var options = ParseOptions(arguments, positionals, permitted);

            string source = implicitSeedSource ? null : arguments[1];
            bool discoverSeed = command == "create-seed" && AutoSeedSource(source, options.ContainsKey("--from-eplan-base"));
            string input = discoverSeed ? null : Path.GetFullPath(source);
            string output = Path.GetFullPath(arguments[positionals - 1]);
            string extension = Path.GetExtension(input);
            bool projectPair = String.Equals(extension, ".elk", StringComparison.OrdinalIgnoreCase);
            bool seedArchive = command == "create-seed" && new[] { ".zw1", ".zw9" }.Contains(extension, StringComparer.OrdinalIgnoreCase);
            if (!discoverSeed && ((!projectPair && !seedArchive) || !File.Exists(input)))
                throw new FileNotFoundException(command == "create-seed"
                    ? "A readable .elk, .zw1 or .zw9 seed source is required." : "A readable EPLAN .elk project is required.", input);
            string database = Path.ChangeExtension(input, ".edb");
            if (projectPair && !Directory.Exists(database))
                throw new DirectoryNotFoundException("The companion EPLAN .edb project directory is missing.");
            string suffix = command == "export-pdf" ? ".pdf" : ".json";
            bool directoryOutput = command == "verify-all" || command == "create-seed" || command == "build-reports";
            string plan = Option(options, "--plan");
            if (plan != null)
            {
                plan = Path.GetFullPath(plan);
                string[] generated = command == "verify-all" ?
                    new[] { "audit.json", "inspect.json", "verify-all.json", "probe-panel.json", "project.pdf" } :
                    new[] { "build-reports.json", "project.pdf", "project.zw1", "project.zw9" };
                if (directoryOutput ? generated.Any(name => Path.Combine(output, name).Equals(plan, StringComparison.OrdinalIgnoreCase)) :
                    output.Equals(plan, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("The verification output must differ from the supplied page plan.");
            }
            if ((!directoryOutput && !String.Equals(Path.GetExtension(output), suffix, StringComparison.OrdinalIgnoreCase)) ||
                (projectPair && (output.Equals(database, StringComparison.OrdinalIgnoreCase) ||
                output.StartsWith(database + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))))
                throw new ArgumentException("Supply an output " + suffix + " path outside the project database.");
            EnsureOutputOutsideDatabase(directoryOutput ? Path.Combine(output, "output.json") : output);
            if (command == "create-seed")
                CheckSeedDestination(input, output);
            if (command == "sync-articles" || command == "generate-pages")
                CheckArticleReportPath(output, options);
            if (command == "generate-pages" || command == "build-reports" || command == "render-dxf" || command == "sync-articles")
                AuthorizeWorkingCopy(input, new JavaScriptSerializer());
            if (command == "create-2d-macro" || command == "probe-geometry")
            {
                EnsureOutputOutsideDatabase(input);
                if ((File.GetAttributes(database) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Supply a direct EPLAN seed project directory.");
            }

            MacroGeometry macroGeometry = null;
            if (command == "create-2d-macro")
            {
                string specification = Path.GetFullPath(arguments[2]), macro = Path.GetFullPath(arguments[3]);
                CheckMacroPaths(specification, macro, output);
                macroGeometry = ReadMacroGeometry(specification, Option(options, "--style"), Option(options, "--category"),
                                                  Option(options, "--representation"));
            }
            var application = new EplApplication { EplanBinFolder = variantBin, QuietMode = EplApplication.QuietModes.ShowNoDialogs };
            application.Init("Basic", false, false);
            try
            {
                using (var locking = new LockingStep())
                {
                    var manager = new ProjectManager();
                    string version = application.Version.ToString();
                    if (command == "create-seed")
                        return CreateSeed(manager, discoverSeed ? DiscoverEplanBase() : input, output, options, version);
                    if (command == "sync-articles")
                        return SyncArticles(manager, input, output, options, version);
                    if (command == "generate-pages")
                        return GeneratePages(manager, input, Path.GetFullPath(arguments[2]), output, options, version);
                    if (command == "build-reports")
                        return BuildReports(manager, input, output, options, version);
                    if (command == "render-dxf")
                        return RenderDxf(manager, input, arguments[2], Path.GetFullPath(arguments[3]), output, options, version);
                    if (command == "create-2d-macro")
                        return Create2dMacro(manager, input, Path.GetFullPath(arguments[3]), output, version, macroGeometry);
                    if (command == "probe-geometry")
                        return ProbeGeometry(manager, input, output, options, version);
                    var project = manager.OpenProject(input, ProjectManager.OpenMode.ReadOnly, false);
                    if (project == null || !project.IsValid)
                        throw new InvalidOperationException("EPLAN did not open the project.");
                    try
                    {
                        if (!project.IsReadOnly)
                            throw new InvalidOperationException("EPLAN did not open the project read-only.");
                        var pages = project.Pages.Where(page => page.IsValid).ToArray();
                        if (command == "export-pdf")
                        {
                            WritePdf(SelectPages(pages, ListOption(options, "--pages")), output, Option(options, "--scheme"));
                            Console.WriteLine(output);
                            return 0;
                        }
                        if (command == "verify-all")
                            return VerifyAll(project, pages, output, options, version);

                        int result = 0;
                        object data;
                        if (command == "probe-panel")
                            data = ProbePanel(project, pages);
                        else if (command == "verify-panel-form")
                            data = VerifyPanelForm(project, pages, out result);
                        else
                        {
                            var connections = new DMObjectsFinder(project).GetConnections(null).Where(connection => connection.IsValid).ToArray();
                            if (command == "audit")
                                data = Audit(project, pages, connections, options, out result);
                            else
                                data = Inspect(project, pages, connections);
                        }
                        WriteProjectReport(output, command, version, project.ProjectName, true, data);
                        return result;
                    }
                    finally { project.Close(); }
                }
            }
            finally { application.Exit(); }
        }

        private static void EnsureOutputOutsideDatabase(string path)
        {
            // Do not follow junctions or symlinks when output could resolve back into project storage.
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("Choose a regular output path instead of a symbolic link.");
            for (DirectoryInfo directory = new DirectoryInfo(Path.GetDirectoryName(path)); directory != null; directory = directory.Parent)
            {
                if (directory.Name.EndsWith(".edb", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException("Choose an output path outside the project database.");
                if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new ArgumentException("Use a direct output path outside directory junctions and symbolic links.");
            }
        }

        private static void WritePdf(Page[] pages, string destination, string scheme)
        {
            string directory = Path.Combine(Path.GetDirectoryName(destination), ".eplan-export-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string requested = Path.Combine(directory, Path.GetFileName(destination));
                EplanApiToolkit.ExportClickablePdf(pages, requested, scheme);
                string[] completed = Directory.GetFiles(directory, "*.pdf", SearchOption.AllDirectories);
                if (completed.Length != 1 || new FileInfo(completed[0]).Length == 0)
                    throw new InvalidOperationException("EPLAN did not produce exactly one complete PDF. Review the export scheme.");
                PublishFile(completed[0], destination);
            }
            finally { Directory.Delete(directory, true); }
        }

        private static void WriteJson(string output, object data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            string temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue, RecursionLimit = 192 };
                File.WriteAllText(temporary, serializer.Serialize(data) + Environment.NewLine, new UTF8Encoding(false));
                PublishFile(temporary, output);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static void PublishFile(string staged, string target)
        {
            if (File.Exists(target))
                File.Replace(staged, target, null);
            else
                File.Move(staged, target);
        }

        private static object Inspect(Project project, Page[] pages, Connection[] connections)
        {
            return new
            {
                reportQuality = ReadReportQuality(project, pages),
                pages = pages.Select(page => new
                {
                    page = page.Name,
                    type = page.PageType.ToString(),
                    title = Read(() => page.Properties.PAGE_NOMINATIOMN),
                    frame = ReadPageFrameName(page),
                    scale = Read(() => page.Properties.PAGE_SCALE),
                    size = Coordinates(page.Size),
                    drawingPlacementCount = page.AllPlacements.Count(item => item.IsValid &&
                        (item is G.Line || item is G.Rectangle || item is G.Arc || item is G.PolyLine)),
                    reportForm = page.ReportBlock == null ? null : Read(() => page.ReportBlock.FormName),
                    devices = page.Functions.Where(function => function.IsValid).Select(Device).ToArray(),
                    interruptionPoints = page.AllPlacements.OfType<InterruptionPoint>().Where(item => item.IsValid).Select(item => new
                    {
                        objectId = Id(item), name = item.Name, starSource = item.IsStarSource, location = Coordinates(item.Location)
                    }).ToArray()
                }).ToArray(),
                articles = project.Articles.Select(Article).ToArray(),
                connections = connections.Select(connection => new
                {
                    objectId = Id(connection),
                    kind = connection.KindOfWire.ToString(),
                    representation = Read(() => connection.RepresentationType),
                    cable = Read(() => connection.CableDefinitionLine.Name),
                    designation = Read(() => connection.Properties.CONNECTION_DESIGNATION),
                    core = Read(() => connection.Properties.CONNECTION_WIRENUMBER),
                    potential = Read(() => connection.Properties.POTENTIAL_NAME),
                    source = ReportEndpoint(connection.StartSymbolReference, connection.StartIndex, Read(() => connection.StartPin.Name)),
                    target = ReportEndpoint(connection.EndSymbolReference, connection.EndIndex, Read(() => connection.EndPin.Name))
                }).ToArray()
            };
        }

        private static object ProbePanel(Project project, Page[] pages)
        {
            var macroEvidence = new Dictionary<string, PanelMacroReadback>(StringComparer.OrdinalIgnoreCase);
            var panelPages = pages.Where(page => page.PageType == DocumentTypeManager.DocumentType.PanelLayout ||
                page.Functions.Any(function => Symbol(function) == "PAN" || Symbol(function) == "PANP")).ToArray();
            var panelPartNumbers = new HashSet<string>(panelPages.SelectMany(page => page.Functions)
                .Where(function => Symbol(function) == "PANP").SelectMany(function => function.ArticleReferences)
                .Select(reference => reference.PartNr), StringComparer.OrdinalIgnoreCase);
            var panelParts = project.Articles.Where(article => panelPartNumbers.Contains(article.PartNr)).ToArray();
            return new
            {
                pages = panelPages.Select(page => new
                {
                    page = page.Name, frame = ReadPageFrameName(page),
                    scale = Read(() => page.Properties.PAGE_SCALE),
                    panels = page.Functions.Where(item => Symbol(item) == "PAN").Select(PanelObject).ToArray(),
                    articlePlacements = page.Functions.Where(item => Symbol(item) == "PANP").Select(PanelObject).ToArray(),
                    panelOutlineEvidence = page.Functions.Where(item => Symbol(item) == "PANP")
                        .Select(item => PanelOutline(item, macroEvidence)).ToArray(),
                    macroBoxes = page.AllPlacements.OfType<MacroBox>().Where(item => item.IsValid).Select(
                        item => new { objectId = Id(item), location = Coordinates(item.Location) }).ToArray()
                }).ToArray(),
                articles = panelParts.Select(Article).ToArray(),
                macros = panelParts.SelectMany(item => new[] { Read(() => item.Properties.ARTICLE_MACRO),
                    Read(() => item.Properties.ARTICLE_GROUPSYMBOLMACRO) })
                    .Where(path => !String.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(path => ReadPanelMacro(project, path)).ToArray()
            };
        }

        private sealed class PanelMacroReadback
        {
            public string reference, status, detail;
            public int[] representationTypes = new int[0], articlePlacementVariants = new int[0];
        }

        private static PanelMacroReadback ReadPanelMacro(Project project, string reference)
        {
            var result = new PanelMacroReadback { reference = reference, status = "unsupportedLocalPath" };
            try
            {
                string installed = PathMap.SubstitutePath("$(MD_MACROS)");
                string path = PathMap.SubstitutePath(reference);
                if (!Path.IsPathRooted(path))
                    path = Path.Combine(installed, path);
                if (!Path.IsPathRooted(path) || path.StartsWith("\\\\", StringComparison.Ordinal) ||
                    !String.Equals(Path.GetExtension(path), ".ema", StringComparison.OrdinalIgnoreCase))
                    return result;
                path = Path.GetFullPath(path);
                if (new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Network)
                { result.status = "networkMacroNotRead"; return result; }
                string extra = Environment.GetEnvironmentVariable("EPLAN_PANEL_MACRO_ROOTS") ?? "";
                var localRoots = extra.Split(new[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries)
                    .Concat(new[] { installed, Path.GetDirectoryName(project.ProjectLinkFilePath) });
                if (!localRoots.Where(root => !String.IsNullOrWhiteSpace(root) && Path.IsPathRooted(root))
                    .Any(root => path.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) +
                        Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                { result.status = "externalLibraryNotRead"; return result; }
                if (!File.Exists(path)) { result.status = "missing"; return result; }
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return result;
                for (var folder = new DirectoryInfo(Path.GetDirectoryName(path)); folder != null; folder = folder.Parent)
                    if ((folder.Attributes & FileAttributes.ReparsePoint) != 0) return result;
                // Native read without placement works for a locally available macro under a read-only project.
                using (var macro = new WindowMacro())
                {
                    macro.Open(path, project, false);
                    var types = macro.RepresentationTypes;
                    var type2d = WindowMacro.Enums.RepresentationType.ArticlePlacement;
                    result.status = "read";
                    result.representationTypes = types.Select(type => (int)type).ToArray();
                    if (types.Contains(type2d)) result.articlePlacementVariants = macro.GetVariants(type2d);
                }
            }
            catch (ArgumentException ex) { result.status = "unreadable"; result.detail = ex.Message; }
            catch (IOException ex) { result.status = "unreadable"; result.detail = ex.Message; }
            catch (UnauthorizedAccessException ex) { result.status = "unreadable"; result.detail = ex.Message; }
            catch (BaseException ex) { result.status = "unreadable"; result.detail = ex.Message; }
            return result;
        }

        private static object Audit(Project project, Page[] pages, Connection[] connections,
            Dictionary<string, string> options, out int exit)
        {
            var functions = pages.SelectMany(page => page.Functions).Where(item => item.IsValid).ToArray();
            var wireConnections = connections.Where(connection => Read(() => connection.RepresentationType) == "Circuit" &&
                !connection.IsTemplate).ToArray();
            var cableSet = new HashSet<string>(wireConnections.Select(connection => Read(() => connection.CableDefinitionLine.Name))
                .Where(value => !String.IsNullOrEmpty(value)), StringComparer.Ordinal);
            var pinSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var connection in wireConnections)
            {
                if (connection.StartSymbolReference != null)
                    pinSet.Add(PinKey(connection.StartSymbolReference, connection.StartIndex));
                if (connection.EndSymbolReference != null)
                    pinSet.Add(PinKey(connection.EndSymbolReference, connection.EndIndex));
            }

            var geometry = AuditGeometry(pages, functions, wireConnections, pinSet);
            var deliverables = InspectDeliverables(project, pages, options, connections);
            var standards = AuditDrawingStandards(pages, functions, wireConnections,
                Option(options, "--expected-frame"), Option(options, "--delivery-mode") != null);
            var mainCables = functions.OfType<Cable>().Where(item => item.IsMainFunction).ToArray();
            var zeroCables = mainCables.Where(item => !cableSet.Contains(item.Name)).Select(Device).ToArray();
            var duplicateCables = mainCables.GroupBy(item => item.Name, StringComparer.Ordinal).Where(group => group.Count() > 1)
                .Select(group => new { name = group.Key, placements = group.Select(Device).ToArray() }).ToArray();
            var missingCableTypes = mainCables.Where(item => String.IsNullOrWhiteSpace(Read(() => item.Properties.FUNC_CABLETYPE)))
                .Select(Device).ToArray();
            var breakers = functions.Where(item => IsBreaker(item) && item.Page.PageType == DocumentTypeManager.DocumentType.Circuit);
            var openBreakers = breakers.SelectMany(item => item.Pins.Select((pin, index) =>
                new { item, index, pin = Read(() => pin.Name) }).Where(pin => !pinSet.Contains(PinKey(pin.item, pin.index)))
                .Select(pin => new { device = Device(pin.item), index = pin.index, pin = pin.pin })).ToArray();

            var terminals = functions.OfType<Terminal>().Where(item => IsNativePlacedFunction(item) && !IsSpare(item) &&
                ((Symbol(item) == "NWB1CPPO" && (NetworkRepresentation(item) == DocumentTypeManager.DocumentType.Circuit ||
                    NetworkRepresentation(item) == DocumentTypeManager.DocumentType.Overview)) ||
                 (item.Page.PageType == DocumentTypeManager.DocumentType.Circuit && !geometry.UnusedAuxiliaryObjectIds.Contains(Id(item)))));
            var incompleteTerminals = terminals.Select(item =>
                new { item, internalCount = item.InternalConnections.Length, externalCount = item.ExternalConnections.Length,
                    nativeBridges = CountTerminalJumpers(item) })
                .Where(item =>
                {
                    string symbol = Symbol(item.item);
                    if (item.item.Pins.Length == 1 && symbol == "NWB1CPPO")
                        return !HasCabledNetworkRepresentation(item.item);
                    if (item.item.Pins.Length == 1 && symbol == "PLCCP")
                        return !pinSet.Contains(PinKey(item.item, 0));
                    if (symbol == "X2_NB" && item.item.Pins.Length >= 2 && item.nativeBridges.GetValueOrDefault() > 0)
                        return !pinSet.Contains(PinKey(item.item, 0)) || !pinSet.Contains(PinKey(item.item, 1));
                    if (item.item.Pins.Any(pin => pin.PinPotential == Eplan.EplApi.Base.Enums.PinPotentialType.SH))
                        return item.internalCount + item.externalCount == 0;
                    return item.internalCount == 0 || item.externalCount == 0;
                })
                .Select(item => new { device = Device(item.item), item.internalCount, item.externalCount, item.nativeBridges }).ToArray();
            var ips = pages.SelectMany(page => page.AllPlacements.OfType<InterruptionPoint>()).Where(item => item.IsValid)
                .GroupBy(item => item.Name, StringComparer.Ordinal)
                .Select(group => new { name = group.Key, points = group.Count(), starSources = group.Count(item => item.IsStarSource),
                    pages = group.Select(item => item.Page.Name).Distinct().ToArray() }).ToArray();
            var unpaired = ips.Where(group => group.points < 2).ToArray();
            var wrongStar = ips.Where(group => (group.points == 2 && group.starSources != 0) ||
                                               (group.points >= 3 && group.starSources != 1)).ToArray();
            var macros = pages.Where(page => page.PageType == DocumentTypeManager.DocumentType.Circuit ||
                page.PageType == DocumentTypeManager.DocumentType.PanelLayout)
                .SelectMany(page => page.AllPlacements.OfType<MacroBox>()).Where(item => item.IsValid)
                .Select(item => new { objectId = Id(item), page = item.Page.Name, location = Coordinates(item.Location) }).ToArray();
            var missingParts = functions.Where(IsPhysicalMainFunction).Where(item =>
                String.IsNullOrWhiteSpace(Read(() => item.Properties.FUNC_ARTICLE_PARTNR[1])))
                .Select(Device).ToArray();
            var panels = functions.Where(item => Symbol(item) == "PAN").Select(PanelObject).ToArray();
            var articlePlacements = functions.Where(item => Symbol(item) == "PANP").Select(PanelObject).ToArray();

            bool emptySchematicGraph = pages.Any(page => page.PageType == DocumentTypeManager.DocumentType.Circuit) &&
                wireConnections.Length == 0;
            int findings = zeroCables.Length + duplicateCables.Length + missingCableTypes.Length + openBreakers.Length +
                incompleteTerminals.Length + unpaired.Length + wrongStar.Length + macros.Length + missingParts.Length +
                (emptySchematicGraph ? 1 : 0) + geometry.Findings + standards.Findings + deliverables.requiredFailures;
            exit = findings == 0 ? 0 : 2;
            return new
            {
                counts = new { pages = pages.Length, connections = connections.Length, circuitConnections = wireConnections.Length,
                    mainCables = mainCables.Length, findings,
                    openDevicePins = geometry.OpenDevicePins.Length, floatingFunctions = geometry.FloatingFunctions.Length,
                    outOfFramePlacements = geometry.OutOfFramePlacements.Length, nearMissPins = geometry.NearMissPins.Length,
                    missingPageTitles = geometry.MissingPageTitles.Length, multiplePowerSuppliesPerPage = geometry.Multiple24VSupplies.Length,
                    unavailablePageFrames = geometry.UnavailablePageFrames.Length,
                    unreadablePlacementBounds = geometry.UnreadablePlacementBounds.Length,
                    unusedAuxiliaryPins = geometry.UnusedAuxiliaryPins.Length,
                    inconsistentPlotFrames = standards.InconsistentPlotFrames.Length,
                    missingTitleBlockFields = standards.MissingTitleBlockFields.Length,
                    pageBandViolations = standards.PageBandViolations.Length,
                    visibleNamePrefixMismatches = standards.VisibleNamePrefixMismatches.Length,
                    wireColorMismatches = standards.WireColorMismatches.Length,
                    cableCoreOverrides = standards.CableCoreOverrides.Length },
                passed = findings == 0, zeroSchematicConnections = emptySchematicGraph,
                zeroConn = zeroCables, dupMainCables = duplicateCables, openBrkPins = openBreakers,
                singleSideTerms = incompleteTerminals, unpairedIP = unpaired, interruptionStarMismatch = wrongStar,
                MacroBox = macros, missingPartNr = missingParts, FUNC_CABLETYPE = missingCableTypes,
                PAN = panels, PANP = articlePlacements,
                openDevicePins = geometry.OpenDevicePins, floatingFunctions = geometry.FloatingFunctions,
                outOfFramePlacements = geometry.OutOfFramePlacements, nearMissPins = geometry.NearMissPins,
                missingPageTitles = geometry.MissingPageTitles, multiplePowerSuppliesPerPage = geometry.Multiple24VSupplies,
                unavailablePageFrames = geometry.UnavailablePageFrames, unreadablePlacementBounds = geometry.UnreadablePlacementBounds,
                unusedAuxiliaryPins = geometry.UnusedAuxiliaryPins,
                inconsistentPlotFrames = standards.InconsistentPlotFrames, missingTitleBlockFields = standards.MissingTitleBlockFields,
                pageBandViolations = standards.PageBandViolations, visibleNamePrefixMismatches = standards.VisibleNamePrefixMismatches,
                wireColorMismatches = standards.WireColorMismatches, cableCoreOverrides = standards.CableCoreOverrides,
                deliverables,
                scope = "Saved circuit connections and native placement geometry. Near misses are diagnostic, not inferred connections."
            };
        }

        private static bool IsBreaker(Function function)
        {
            string symbol = Symbol(function);
            return new[] { "FA1", "FA2", "FA3", "Q3", "Q_3LI" }.Contains(symbol) ||
                Read(() => function.FunctionCategory).IndexOf("CircuitBreaker", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static int? CountTerminalJumpers(Terminal terminal)
        {
            // Versions before the typed GetJumpers API cannot provide this optional evidence.
            var getJumpers = typeof(Terminal).GetMethod("GetJumpers", new[] { typeof(bool) });
            if (getJumpers == null)
                return null;
            return ((Array)getJumpers.Invoke(terminal, new object[] { true })).Length;
        }

        private static bool IsSpare(Function function)
        {
            string text = Read(() => function.Properties.FUNC_TEXT);
            return text.IndexOf("spare", StringComparison.OrdinalIgnoreCase) >= 0 || text.Contains("备用") || text.Contains("预留");
        }

        private static bool IsPhysicalMainFunction(Function function)
        {
            if (!function.IsMainFunction || !function.IsPlaced || String.IsNullOrWhiteSpace(function.Name))
                return false;
            if (function.Page.PageType != DocumentTypeManager.DocumentType.Circuit)
                return false;
            return !(function is ConnectionDefinitionPoint) && !(function is TerminalStrip) &&
                   !(function is PlugStrip) && !(function is Shield) && !IsSpare(function);
        }

        private static string ReadPageFrameName(Page page)
        {
            try { return Read(() => page.PlotFrame.Name); }
            catch (DataModelException) { return ""; }
        }

        private static string Read(Func<object> get)
        {
            try { return Convert.ToString(get(), CultureInfo.InvariantCulture) ?? ""; }
            catch (EmptyPropertyException) { return ""; }
            catch (PropertyNotFoundException) { return ""; }
            catch (NullReferenceException) { return ""; }
        }

        private static string Id(StorableObject item) { return item.ObjectIdentifier.ToString(); }
        private static string Symbol(Function item) { return Read(() => item.SymbolVariant.SymbolName); }

        private static object Coordinates(Eplan.EplApi.Base.PointD value) { return new { x = value.X, y = value.Y }; }

        private static object Device(Function item)
        {
            var articleReferences = item.ArticleReferences;
            bool mainCable = item is Cable && item.IsMainFunction;
            return new
            {
                objectId = Id(item), name = item.Name, visibleName = Read(() => item.VisibleName),
                page = item.Page.Name, symbol = Symbol(item), category = Read(() => item.FunctionCategory),
                main = item.IsMainFunction, placed = item.IsPlaced, template = item.IsTemplate,
                location = Coordinates(item.Location),
                articlePartNr = Read(() => item.Properties.FUNC_ARTICLE_PARTNR[1]),
                articleReferences = articleReferences.Select(article => article.PartNr).ToArray(),
                articleReferenceDetails = articleReferences.Select(article => new
                {
                    partNr = article.PartNr, variant = article.VariantNr, quantity = article.Count
                }).ToArray(),
                cableType = mainCable ? Read(() => item.Properties.FUNC_CABLETYPE) : null,
                cableLength = mainCable ? Read(() => item.Properties.FUNC_CABLELENGTH) : null,
                cableWireCount = mainCable ? Read(() => item.Properties.FUNC_CABLEWIRECOUNT) : null,
                functionText = Read(() => item.Properties.FUNC_TEXT), plcAddress = Read(() => item.Properties.FUNC_PLCADDRESS),
                busAddress = Read(() => item.Properties.FUNC_PLC_BUS_ADDRESS),
                pins = item.Pins.Select((pin, index) => new { index, name = Read(() => pin.Name) }).ToArray()
            };
        }

        private static object Article(Article item)
        {
            return new
            {
                partNr = item.PartNr,
                variant = item.VariantNr,
                typeNumber = Read(() => item.Properties.ARTICLE_TYPENR),
                orderNumber = Read(() => item.Properties.ARTICLE_ORDERNR),
                macro = Read(() => item.Properties.ARTICLE_MACRO),
                groupSymbolMacro = Read(() => item.Properties.ARTICLE_GROUPSYMBOLMACRO),
                width = Read(() => item.Properties.ARTICLE_WIDTH),
                height = Read(() => item.Properties.ARTICLE_HEIGHT),
                depth = Read(() => item.Properties.ARTICLE_DEPTH)
            };
        }

        private static object PanelObject(Function item)
        {
            var points = item.GetBoundingBox();
            var bounds = points == null ? new object[0] : points.Select(Coordinates).ToArray();
            return new { device = Device(item), bounds, legend = Read(() => item.Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID) };
        }

        private static string PinKey(SymbolReference endpoint, int index)
        {
            return Id(endpoint) + ":" + index.ToString(CultureInfo.InvariantCulture);
        }

        private static object ReportEndpoint(SymbolReference endpoint, int index, string pin)
        {
            if (endpoint == null)
                return null;
            var function = endpoint as Function;
            var interruption = endpoint as InterruptionPoint;
            return new { objectId = Id(endpoint), index, pin, page = endpoint.Page.Name, kind = endpoint.GetType().Name,
                name = function != null ? function.Name : interruption != null ? interruption.Name : null };
        }

        static partial void BuildProjectDslHook(string platformBin, string variantBin, string[] arguments,
            ref int exitCode, ref bool handled);
    }
}
