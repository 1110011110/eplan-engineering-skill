using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.HEServices;
using DocumentType = Eplan.EplApi.DataModel.DocumentTypeManager.DocumentType;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        private sealed class DeliverySummary
        {
            public string mode { get; set; }
            public bool planChecked { get; set; }
            public string[] plannedDesignPages { get; set; }
            public string[] missingPlannedPages { get; set; }
            public string[] cabinetsRequiringPanelLayout { get; set; }
            public string[] cabinetsWithoutPanelLayout { get; set; }
            public string[] invalidPanelLayouts { get; set; }
            public string[] presentReportTypes { get; set; }
            public string[] missingRequiredReports { get; set; }
            public bool reportReady { get; set; }
            public bool designReviewReady { get; set; }
            public bool fullReleaseReady { get; set; }
            public object[] designPages { get; set; }
            public int[] designPdfPageIndexes { get; set; }
            public int[] panelPdfPageIndexes { get; set; }
            public int[] schematicPdfPageIndexes { get; set; }
            public object[] graphicsPagesInCircuitRange { get; set; }
            public object[] zeroConnectionTerminals { get; set; }
            public object[] fakeGraphicPanelOrLegend { get; set; }
            public object[] blackboxStandardDeviceAbuse { get; set; }
            public object[] topologyFailures { get; set; }
            public object[] safetyCircuitFailures { get; set; }
            public object[] malformedDeviceTags { get; set; }
            public object[] missingPlannedCables { get; set; }
            public object[] terminalRoleFailures { get; set; }
            public PanelDeviceCoverage[] panelDeviceCoverage { get; set; }
            public PanelDeviceCoverage[] panelCoverageFailures { get; set; }
            public string[] repairActions { get; set; }
            public int requiredFailures { get; set; }
        }

        // build-reports reaches this overload after EPLAN has generated any missing
        // embedded legends. Audit / verify-all use the read-only four-argument path.
        private static DeliverySummary InspectDeliverables(Project project, Page[] pages, Dictionary<string, string> options)
        {
            if (!project.IsReadOnly)
            {
                using (var transaction = new TransactionManager().CreateTransaction())
                {
                    foreach (var panel in pages.Where(page => page.PageType == DocumentType.PanelLayout &&
                        (IsMountingPlatePage(page.Name) || page.Functions.Any(f => f.IsValid && Symbol(f) == "PAN"))))
                        EplanStandardGenerators.FitEmbeddedPanelLegends(panel);
                    transaction.Commit();
                }
            }
            return InspectDeliverables(project, pages, options, null);
        }

        private static DeliverySummary InspectDeliverables(Project project, Page[] pages, Dictionary<string, string> options,
            Connection[] connections)
        {
            string mode = Option(options, "--delivery-mode");
            if (mode != null && mode != "design-review" && mode != "full-release")
                throw new ArgumentException("--delivery-mode must be design-review or full-release.");
            string planPath = Option(options, "--plan");
            var cabinetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] planned = new string[0];
            var plannedDevices = new List<IDictionary<string, object>>();
            IDictionary<string, object> spec = null;
            if (planPath != null)
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue, RecursionLimit = 192 };
                spec = serializer.DeserializeObject(File.ReadAllText(planPath, Encoding.UTF8)) as IDictionary<string, object>;
                if (spec == null)
                    throw new InvalidDataException("--plan requires an approved project-spec JSON object.");
                planned = EplanStandardGenerators.PlannedDeliveryPages(spec);
                foreach (var cabinet in planned.Where(IsMountingPlatePage).Select(NativeCabinet).Where(id => id.Length != 0))
                    cabinetIds.Add(cabinet);
                object devices;
                if (spec.TryGetValue("devices", out devices))
                {
                    var rows = devices as IList;
                    if (rows == null)
                        throw new InvalidDataException("The plan devices field must be an array of objects.");
                    foreach (var row in rows)
                    {
                        var device = row as IDictionary<string, object>;
                        if (device == null)
                            throw new InvalidDataException("The plan devices field must contain objects.");
                        string face = MarkerValue(device, "mountingFace") as string;
                        if (!IsInCabinetFace(face))
                        {
                            plannedDevices.Add(device);
                            continue;
                        }
                        // The coverage gate consumes the canonical plan value.
                        var inCabinet = new Dictionary<string, object>(device);
                        inCabinet["mountingFace"] = "柜内";
                        plannedDevices.Add(inCabinet);
                        string cabinet = MarkerValue(device, "cabinet") as string;
                        if (String.IsNullOrWhiteSpace(cabinet))
                            throw new InvalidDataException("An in-cabinet device is missing its plan cabinet ID.");
                        cabinetIds.Add(cabinet.TrimStart('+'));
                    }
                }
            }

            var functions = pages.SelectMany(page => page.Functions)
                .Where(IsNativePlacedFunction).ToArray();
            if (planPath == null)
                foreach (var item in functions.Where(item => IsDeliveryDesignPage(item.Page) && RequiresCabinetLayout(item)))
                {
                    string cabinet = NativeCabinet(item.Name);
                    if (cabinet.Length != 0 && !IsFieldLocation(cabinet))
                        cabinetIds.Add(cabinet);
                }

            var panels = pages.Where(page => page.PageType == DocumentType.PanelLayout &&
                    (IsMountingPlatePage(page.Name) || page.Functions.Any(f => f.IsValid && Symbol(f) == "PAN")))
                .GroupBy(page => NativeCabinet(page.Name), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);
            cabinetIds.UnionWith(panels.Keys);
            var graphics = NoGraphicsInCircuitRange(project, pages);
            var zeroTerminals = ZeroConnectionTerminalsGate(functions);
            var fakePanels = FakeGraphicPanelOrLegendGate(pages);
            var wires = connections ?? new DMObjectsFinder(project).GetConnections(null);
            var blackboxes = BlackboxStandardDeviceAbuseGate(pages, wires, spec);
            var topology = CrossPageTopologyGate(pages);
            var safety = SafetyCircuitGate(pages, wires, spec);
            var malformed = MalformedDeviceTagsGate(functions);
            var cables = MissingPlannedCablesGate(spec, functions);
            var terminalRoles = TerminalRoleGate(functions, wires);
            var coverage = PanelDeviceCoverageGate(cabinetIds, panels, functions, plannedDevices,
                ReadMinimumPanelCoverage(spec));
            var coverageFailures = coverage.Where(row => row.failed).ToArray();
            int substanceFailures = graphics.Length + zeroTerminals.Length + coverageFailures.Length +
                fakePanels.Length + blackboxes.Length + topology.Length + safety.Length + malformed.Length +
                cables.Length + terminalRoles.Length;
            var missingPanels = cabinetIds.Where(cabinet => !panels.ContainsKey(cabinet))
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToArray();
            var installedPanels = cabinetIds.Where(panels.ContainsKey).SelectMany(cabinet => panels[cabinet]).ToArray();
            var invalidPanels = new List<string>();
            if (installedPanels.Length != 0)
            {
                var types = PanelLegendArticleTypes(project);
                foreach (var page in installedPanels)
                {
                    bool valid;
                    ReadPanelFormPage(page, types, out valid);
                    if (!valid || page.Name.StartsWith("=COMMON+", StringComparison.OrdinalIgnoreCase))
                        invalidPanels.Add(page.Name);
                }
            }

            var reports = PresentReportTypes(pages);
            var missingReports = RequiredReportTypes(ReportableFunctions(project)).Select(report => report.Type)
                .Where(type => !reports.Contains(type)).Select(type => type.ToString()).ToArray();
            var allDesign = pages.Select((page, index) => new { native = page, pdfPageIndex = index + 1 })
                .Where(row => IsDeliveryDesignPage(row.native)).ToArray();
            var actual = new HashSet<string>(allDesign.Select(row => row.native.Name), StringComparer.OrdinalIgnoreCase);
            var missingPlanned = planned.Where(name => !actual.Contains(name)).ToArray();
            int designFailures = substanceFailures + missingPanels.Length + invalidPanels.Count + missingPlanned.Length + (allDesign.Length == 0 ? 1 : 0);
            var actions = missingPlanned.Select(name => "Generate and verify planned design page " + name + ".")
                .Concat(missingPanels.Select(cabinet => "Generate native /800 with PAN, PANP, and a verified four-column embedded legend for " + cabinet + "."))
                .Concat(invalidPanels.Select(name => "Complete PAN, PANP and the four-column embedded legend on " + name + "."))
                .Concat(coverageFailures.Select(row => row.repairHint))
                .Concat(missingReports.Select(type => "Add the approved " + type + " report template or supply its matching installed form with --forms."))
                .ToList();
            if (graphics.Length != 0) actions.Add("Build the flagged /10–/799 pages as native electrical designs.");
            if (zeroTerminals.Length != 0) actions.Add("Wire each flagged non-spare terminal to its actual endpoints.");
            if (fakePanels.Length != 0) actions.Add("Replace graphic devices and legends with native PANP and four-column report blocks.");
            if (blackboxes.Length != 0) actions.Add("Use standard IEC symbols for the flagged discrete devices.");
            if (allDesign.Length == 0) actions.Add("Generate the project design pages before delivery.");
            if (topology.Length != 0) actions.Add("Complete the native cross-page power and signal references.");
            if (safety.Length != 0) actions.Add("Connect the two safety channels to their approved endpoints.");
            if (malformed.Length != 0) actions.Add("Correct the empty location identifier in each flagged device tag.");
            if (cables.Length != 0) actions.Add("Place the missing planned cable definitions under their exact project device tags.");
            if (terminalRoles.Length != 0) actions.Add("Verify the physical N/PE terminal roles and their native terminal-strip counts.");
            return new DeliverySummary {
                mode = mode, planChecked = planPath != null, plannedDesignPages = planned, missingPlannedPages = missingPlanned,
                cabinetsRequiringPanelLayout = cabinetIds.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToArray(),
                cabinetsWithoutPanelLayout = missingPanels, invalidPanelLayouts = invalidPanels.ToArray(),
                presentReportTypes = reports.Select(type => type.ToString()).OrderBy(item => item, StringComparer.Ordinal).ToArray(),
                missingRequiredReports = missingReports, reportReady = missingReports.Length == 0,
                designReviewReady = designFailures == 0, fullReleaseReady = designFailures == 0 && missingReports.Length == 0,
                designPages = allDesign.Select(row => (object)new { page = row.native.Name, type = row.native.PageType.ToString(), row.pdfPageIndex }).ToArray(),
                designPdfPageIndexes = allDesign.Select(row => row.pdfPageIndex).ToArray(),
                panelPdfPageIndexes = allDesign.Where(row => row.native.PageType == DocumentType.PanelLayout).Select(row => row.pdfPageIndex).ToArray(),
                schematicPdfPageIndexes = allDesign.Where(row => IsNativeSchematic(row.native.PageType))
                    .Select(row => row.pdfPageIndex).ToArray(),
                graphicsPagesInCircuitRange = graphics, zeroConnectionTerminals = zeroTerminals,
                fakeGraphicPanelOrLegend = fakePanels, blackboxStandardDeviceAbuse = blackboxes,
                topologyFailures = topology, safetyCircuitFailures = safety, malformedDeviceTags = malformed,
                missingPlannedCables = cables, terminalRoleFailures = terminalRoles,
                panelDeviceCoverage = coverage, panelCoverageFailures = coverageFailures,
                repairActions = actions.ToArray(),
                requiredFailures = mode == null ? substanceFailures : designFailures + (mode == "full-release" ? missingReports.Length : 0)
            };
        }

        internal static bool IsMountingPlatePage(string name)
        {
            return Regex.IsMatch(name ?? "", @"(?:^|/)0*800(?:\.\d+)*$");
        }

        private static bool IsInCabinetFace(string value)
        {
            return value != null && new[] { "柜内", "in-cabinet", "inside", "panel", "cabinet" }
                .Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);
        }

        private static bool IsFieldLocation(string location)
        {
            return !String.IsNullOrWhiteSpace(location) &&
                Regex.IsMatch(location.Trim(), @"^[fe]\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static string NativeCabinet(string name)
        {
            var match = Regex.Match(name ?? "", @"\+([^+/&-]+)(?=[/&-]|$)");
            return match.Success ? match.Groups[1].Value : "";
        }

        private static bool IsDeliveryDesignPage(Page page)
        {
            return page.IsValid && (page.ReportBlock == null || !page.ReportBlock.IsValid) &&
                page.PageType != DocumentType.TitlePage && page.PageType != DocumentType.TableOfContents &&
                page.PageType != DocumentType.ExternalDocument && !DocumentTypeManager.IsEvaluationPage(page.PageType);
        }

        private static bool RequiresCabinetLayout(Function item)
        {
            if (item.Page.PageType == DocumentType.PanelLayout && IsMountingPlatePage(item.Page.Name))
                return Symbol(item) == "PANP";
            if (item.Page.PageType != DocumentType.Circuit || item is Cable || item is ConnectionDefinitionPoint)
                return false;
            if (item is Terminal || item is TerminalStrip)
                return true;
            string category = Read(() => item.FunctionCategory);
            return item.IsMainFunction && category.IndexOf("motor", StringComparison.OrdinalIgnoreCase) < 0 &&
                item.ArticleReferences.Any(reference => !String.IsNullOrWhiteSpace(reference.PartNr));
        }

        private static Function[] ReportableFunctions(Project project)
        {
            return new DMObjectsFinder(project).GetFunctions(null)
                .Where(item => item.IsValid && !item.IsTemplate && (item is Terminal || item is TerminalStrip ||
                    item is Cable || item is PLC || Symbol(item) == "PLCCP")).ToArray();
        }

        private static HashSet<DocumentType> PresentReportTypes(IEnumerable<Page> pages)
        {
            var result = new HashSet<DocumentType>();
            foreach (var page in pages.Where(p => p.IsValid))
            {
                var block = page.ReportBlock;
                if (block != null && block.IsValid && !String.IsNullOrWhiteSpace(block.FormName))
                    result.Add(block.Type);
                // Stock seed covers use a native TitlePage with an assigned F26 form.
                // Data reports still require an actual native evaluation block.
                if (page.PageType == DocumentType.TitlePage && !page.Properties.PAGE_FORMULAR.IsEmpty &&
                    !String.IsNullOrWhiteSpace((string)page.Properties.PAGE_FORMULAR))
                    result.Add(DocumentType.TitlePage);
            }
            return result;
        }

        private sealed class RequiredReport
        {
            public readonly DocumentType Type;
            public readonly string Extension;

            public RequiredReport(DocumentType type, string extension)
            {
                Type = type;
                Extension = extension;
            }

            public static implicit operator DocumentType(RequiredReport report) { return report.Type; }
        }

        private static IEnumerable<RequiredReport> RequiredReportTypes(Function[] functions)
        {
            yield return new RequiredReport(DocumentType.TitlePage, ".f26");
            foreach (var type in DataReportTypes(functions))
                yield return new RequiredReport(type, ReportFormExtensions.Single(entry => entry.Key == type).Value);
        }

        private static IEnumerable<DocumentType> DataReportTypes(Function[] functions)
        {
            if (functions.Any(item => item is Terminal || item is TerminalStrip))
            {
                yield return DocumentType.TerminalLineupDiagram;
                yield return DocumentType.TerminalConnectiondiagram;
                yield return DocumentType.TerminalStripOverview;
            }
            if (functions.Any(item => item is Cable))
            {
                yield return DocumentType.CableOverview;
                yield return DocumentType.InterconnectDiagram;
            }
            if (functions.Any(item => item is PLC || Symbol(item) == "PLCCP"))
            {
                yield return DocumentType.PLCDiagram;
                yield return DocumentType.PLCCardOverview;
            }
            yield return DocumentType.PartsSumList;
            yield return DocumentType.TableOfContents;
        }

        // Templates are tried before choosing a fallback form. Pass native document
        // types to EPLAN and retain their form extensions for the second stage.
        private static void CreateReportsFromTemplates(this Reports reports, Project project, RequiredReport[] missing)
        {
            reports.CreateReportsFromTemplates(project, missing.Select(report => report.Type).ToArray());
        }

        private static string DefaultReportForm(string extension, string[] requested, IEnumerable<string> embedded,
            IEnumerable<string> installed)
        {
            Func<string, bool> matches = name => String.Equals(Path.GetExtension(name), extension, StringComparison.OrdinalIgnoreCase);
            var explicitForms = requested.Where(matches).ToArray();
            if (explicitForms.Length > 1)
                throw new ArgumentException("Choose one " + extension + " form for this report type.");
            if (explicitForms.Length == 1) return explicitForms[0];
            string stock = extension.Substring(1).ToUpperInvariant() + "_001" + extension;
            foreach (var source in new[] { embedded, installed })
            {
                var available = source.Where(matches).Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
                if (available.Length != 0)
                    return available.FirstOrDefault(name => String.Equals(name, stock, StringComparison.OrdinalIgnoreCase))
                        ?? available[0];
            }
            return null;
        }

        private static string[] FillMissingReportBlocks(Project project, Reports reports, string[] forms,
            RequiredReport[] required, List<string> errors)
        {
            var present = PresentReportTypes(project.Pages);
            var missing = required.Where(report => !present.Contains(report.Type)).ToArray();
            if (missing.Length == 0) return new string[0];
            var created = new List<string>();
            using (var masterdata = new Masterdata())
            {
                var embedded = ProjectFormNames(masterdata, project);
                string[] installed = null;
                foreach (var report in missing)
                {
                    try
                    {
                        string form = DefaultReportForm(report.Extension, forms, embedded, new string[0]);
                        if (form == null)
                        {
                            installed = installed ?? masterdata.SystemEntries.Cast<string>().Select(Path.GetFileName).ToArray();
                            form = DefaultReportForm(report.Extension, forms, embedded, installed);
                        }
                        if (form == null)
                        {
                            errors.Add("No " + report.Extension + " form for " + report.Type +
                                ". Supply it with --forms.");
                            continue;
                        }
                        if (!embedded.Contains(form))
                        {
                            ImportProjectMasterData(project, new[] { form });
                            embedded.Add(form);
                        }
                        if (report.Type == DocumentType.TitlePage)
                        {
                            CreateDefaultCover(project, reports, form);
                            created.Add(report.Type.ToString());
                        }
                        else
                        {
                            created.AddRange(FillMissingReportBlocks(project, reports, new[] { form },
                                new[] { report.Type }, errors));
                        }
                    }
                    catch (BaseException error) { errors.Add(report.Type + ": " + error.Message); }
                    catch (ApplicationException error) { errors.Add(report.Type + ": " + error.Message); }
                    catch (ArgumentException error) { errors.Add(report.Type + ": " + error.Message); }
                    catch (InvalidOperationException error) { errors.Add(report.Type + ": " + error.Message); }
                }
            }
            return created.ToArray();
        }

        private static void CreateDefaultCover(Project project, Reports reports, string form)
        {
            var pages = project.Pages.Where(page => page.IsValid).ToArray();
            var first = pages.FirstOrDefault(IsDeliveryDesignPage);
            string prefix = first == null ? "/" : first.Name.Substring(0, first.Name.LastIndexOf('/') + 1);
            var used = new HashSet<string>(pages.Select(page => page.Name), StringComparer.OrdinalIgnoreCase);
            var counters = Enumerable.Range(1, 9).Select(i => i.ToString(CultureInfo.InvariantCulture))
                .Concat(Enumerable.Range(1, pages.Length + 1).Select(i => "1." + i.ToString(CultureInfo.InvariantCulture)));
            string name = counters.Select(counter => prefix + counter)
                .First(candidate => !used.Any(page => page.Equals(candidate, StringComparison.OrdinalIgnoreCase)
                    || page.StartsWith(candidate + ".", StringComparison.OrdinalIgnoreCase)));
            using (var transaction = new TransactionManager().CreateTransaction())
            {
                var block = new ReportBlock();
                block.Create(project);
                block.Type = DocumentType.TitlePage;
                block.FormName = Path.GetFileNameWithoutExtension(form);
                block.ManualPageDescription = EplanSchematicDsl.Localized("封面");
                if (!reports.CreateReport(block, name) || !PresentReportTypes(project.Pages).Contains(DocumentType.TitlePage))
                    throw new InvalidOperationException("No native title page was generated from " + form);
                transaction.Commit();
            }
        }
    }

    public static partial class EplanStandardGenerators
    {
        // Both standard generation and plan readback start with a concrete cabinet
        // index. Resolve the panel's structure before page filtering or creation.
        private static SpecPage ReadPage(IDictionary<string, object> item, string section,
            IDictionary<string, object> options, Dictionary<string, IDictionary<string, object>> cabinets)
        {
            if (PanelSection(section))
            {
                item = section == "panelPages" ? PanelPageStructure(item, options, cabinets) :
                    new Dictionary<string, object>(item, StringComparer.Ordinal);
                item["usePlannedPanelMacros"] = Boolean(options, "usePlannedPanelMacros", false);
            }
            return ReadPage(item, section, options, (IDictionary<string, IDictionary<string, object>>)cabinets);
        }

        private static IDictionary<string, object> PanelPageStructure(IDictionary<string, object> page,
            IDictionary<string, object> options, IDictionary<string, IDictionary<string, object>> cabinets)
        {
            string name = First(page, "page", "pageName", "pageNumber");
            var full = FullPage.Match(name);
            string cabinet = First(page, "cabinet", "location", "cabinetId").TrimStart('+');
            if (full.Success)
            {
                if (cabinet.Length != 0 && cabinet != full.Groups[2].Value)
                    throw new ArgumentException("The panel page and cabinet disagree for " + name);
                cabinet = full.Groups[2].Value;
            }
            string declared = First(page, "function", "functionId").TrimStart('=');
            string inName = full.Success ? full.Groups[1].Value : "";
            Func<string, bool> specific = value => value.Length != 0 && !value.Equals("COMMON", StringComparison.OrdinalIgnoreCase);
            if (specific(declared) && specific(inName) && declared != inName)
                throw new ArgumentException("The panel page and function disagree for " + name);
            IDictionary<string, object> owner;
            string cabinetFunction = cabinets.TryGetValue(cabinet, out owner) ? First(owner, "function", "functionId").TrimStart('=') : "";
            string chosen = new[] { declared, inName, cabinetFunction, First(options, "function", "functionId").TrimStart('=') }
                .FirstOrDefault(specific);
            if (chosen == null || !Structure.IsMatch(chosen))
                throw new ArgumentException("Supply the actual cabinet function for panel " + cabinet + "/" + name);
            if (specific(cabinetFunction) && !String.Equals(chosen, cabinetFunction, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Panel " + name + " belongs to cabinet function " + cabinetFunction);
            var result = new Dictionary<string, object>(page, StringComparer.Ordinal);
            result["function"] = chosen;
            if (full.Success) result["page"] = "=" + chosen + "+" + cabinet + "/" + full.Groups[3].Value;
            return result;
        }

        private static SpecPage[] ApprovedSpecPages(IDictionary<string, object> specification)
        {
            if (Integer(specification, "schemaVersion", 0) != 1)
                throw new InvalidDataException("--plan requires project-spec schema version 1.");
            var options = Object(specification, "project");
            var cabinets = Table(specification, "cabinets").ToDictionary(
                row => First(row, "id", "cabinet", "location"), StringComparer.OrdinalIgnoreCase);
            return Sections.SelectMany(section => Table(specification, section)
                .Select(page => ReadPage(page, section, options, cabinets))).ToArray();
        }

        internal static string[] PlannedDeliveryPages(IDictionary<string, object> specification)
        {
            var names = ApprovedSpecPages(specification).Select(page => page.Name).ToArray();
            if (names.Length == 0 || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
                throw new InvalidDataException("--plan must identify a nonempty set of unique design pages.");
            return names;
        }
    }
}
