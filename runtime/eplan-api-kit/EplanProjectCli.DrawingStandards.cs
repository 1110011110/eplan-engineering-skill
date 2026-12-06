using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Eplan.EplApi.Base.Enums;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        private sealed class DrawingStandardsAudit
        {
            public object[] InconsistentPlotFrames, MissingTitleBlockFields, PageBandViolations,
                VisibleNamePrefixMismatches, WireColorMismatches, CableCoreOverrides;

            public int Findings
            {
                get { return InconsistentPlotFrames.Length + MissingTitleBlockFields.Length + PageBandViolations.Length +
                    VisibleNamePrefixMismatches.Length + WireColorMismatches.Length + CableCoreOverrides.Length; }
            }
        }

        private sealed class StandardPageBand
        {
            public readonly int First, Last;
            public StandardPageBand(int first, int last) { First = first; Last = last; }
            public bool Contains(int number) { return number >= First && number <= Last; }
        }

        private static readonly Regex LocalPageNumber = new Regex(
            @"^(?<number>[0-9]+)(?:\.[0-9]+)*$", RegexOptions.CultureInvariant);
        private static readonly Regex LocationPrefix = new Regex(
            @"\+(?<location>[^+:&/=-]+)(?=-[^+:&/=]|$)", RegexOptions.CultureInvariant);
        private static readonly Regex NeutralDesignation = new Regex(
            @"^(?:(?:[A-Z][A-Z0-9]*[_.-]|[A-Z]+[0-9]+))?N[0-9]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex EarthDesignation = new Regex(
            @"^(?:(?:[A-Z][A-Z0-9]*[_.-]|[A-Z]+[0-9]+))?[0-9]*PE[0-9]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly HashSet<string> WireColorCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "BK", "BN", "RD", "OG", "YE", "GN", "BU", "LBU", "DBU", "VT", "GY", "WH", "PK", "TQ",
            "GNYE", "YEGN", "GN/YE", "YE/GN", "GN-YE", "YE-GN", "CA", "SR"
        };
        private static readonly StandardPageBand IntroPages = new StandardPageBand(1, 9);
        private static readonly StandardPageBand CircuitPages =
            new StandardPageBand(R05GateRules.FirstCircuitPage, R05GateRules.LastCircuitPage);
        private static readonly StandardPageBand NetworkOverviewPages = new StandardPageBand(100, 149);
        private static readonly StandardPageBand PanelPages = new StandardPageBand(800, 899);
        private static readonly StandardPageBand ReportPages = new StandardPageBand(900, Int32.MaxValue);

        private static bool IsReportPageType(DocumentTypeManager.DocumentType type)
        {
            switch (type)
            {
                case DocumentTypeManager.DocumentType.FormOverview:
                case DocumentTypeManager.DocumentType.StructIdentifierOverview:
                case DocumentTypeManager.DocumentType.PartsSumList:
                case DocumentTypeManager.DocumentType.PanelLayoutCaption:
                case DocumentTypeManager.DocumentType.PlugDiagram:
                case DocumentTypeManager.DocumentType.PlugConnectionDiagram:
                case DocumentTypeManager.DocumentType.CableConnectionDiagram:
                case DocumentTypeManager.DocumentType.DeviceConnectionDiagram:
                case DocumentTypeManager.DocumentType.PLCDiagram:
                case DocumentTypeManager.DocumentType.PlugOverview:
                case DocumentTypeManager.DocumentType.PartsList:
                case DocumentTypeManager.DocumentType.CableOverview:
                case DocumentTypeManager.DocumentType.PotentialOverview:
                case DocumentTypeManager.DocumentType.ConnectionList:
                case DocumentTypeManager.DocumentType.SymbolOverview:
                case DocumentTypeManager.DocumentType.PLCCardOverview:
                case DocumentTypeManager.DocumentType.TerminalStripOverview:
                case DocumentTypeManager.DocumentType.TableOfContents:
                case DocumentTypeManager.DocumentType.DeviceList:
                case DocumentTypeManager.DocumentType.TerminalLineupDiagram:
                case DocumentTypeManager.DocumentType.InterconnectDiagram:
                case DocumentTypeManager.DocumentType.TerminalConnectiondiagram:
                case DocumentTypeManager.DocumentType.TerminalDiagram:
                    return true;
                default:
                    return false;
            }
        }

        private static StandardPageBand[] DrawingPageBands(DocumentTypeManager.DocumentType type, bool report)
        {
            if (report || IsReportPageType(type)) return new[] { ReportPages };
            switch (type)
            {
                case DocumentTypeManager.DocumentType.PanelLayout:
                case DocumentTypeManager.DocumentType.PanelLayoutDetail:
                case DocumentTypeManager.DocumentType.PanelLayout3D:
                case DocumentTypeManager.DocumentType.ModelView:
                    return new[] { PanelPages };
                case DocumentTypeManager.DocumentType.Circuit:
                case DocumentTypeManager.DocumentType.CircuitSingleLine:
                case DocumentTypeManager.DocumentType.CircuitFluid:
                    // Imported construction and routing diagrams may retain the native circuit page type.
                    return new[] { IntroPages, CircuitPages };
                case DocumentTypeManager.DocumentType.Overview:
                case DocumentTypeManager.DocumentType.Topology:
                    return new[] { IntroPages, NetworkOverviewPages };
                case DocumentTypeManager.DocumentType.Graphics:
                    return new[] { IntroPages, PanelPages };
                default:
                    return new StandardPageBand[0];
            }
        }

        private static int ParseMainPageNumber(string counter)
        {
            var match = LocalPageNumber.Match(counter.Trim());
            int number;
            return match.Success && Int32.TryParse(match.Groups["number"].Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out number) ? number : -1;
        }

        private static string ReadPageCounter(Page page)
        {
            string counter = Read(() => page.Properties.PAGE_COUNTER);
            return String.IsNullOrWhiteSpace(counter) ? page.Name.Substring(page.Name.LastIndexOf('/') + 1) : counter;
        }

        private static int ReadMainPageNumber(Page page)
        {
            int number = ParseMainPageNumber(page.Name.Substring(page.Name.LastIndexOf('/') + 1));
            return number >= 0 ? number : ParseMainPageNumber(ReadPageCounter(page));
        }

        private static string StandardFrameName(string value)
        {
            return Regex.Replace(Path.GetFileName(value ?? "").Trim(), @"\.fn1$", "", RegexOptions.IgnoreCase);
        }

        private static string ReadLocationPrefix(string fullName)
        {
            var match = LocationPrefix.Match(fullName);
            return match.Success ? match.Groups["location"].Value : "";
        }

        private static bool MismatchedLocationPrefix(string nativeName, string visibleName, bool requirePrefix)
        {
            string actual = ReadLocationPrefix(nativeName), shown = ReadLocationPrefix(visibleName);
            return actual.Length != 0 && (shown.Length != 0 || requirePrefix) &&
                !String.Equals(actual, shown, StringComparison.OrdinalIgnoreCase);
        }

        private static string SafetyPotential(string value)
        {
            value = value.Trim();
            return EarthDesignation.IsMatch(value) ? "PE" : NeutralDesignation.IsMatch(value) ? "N" : "";
        }

        private static string RequiredWireColor(string potential)
        {
            return potential == "PE" ? "GNYE" : potential == "N" ? "LBU" : "";
        }

        private static string NormalizeWireColor(string value)
        {
            string result = value.Trim().ToUpperInvariant();
            if (result == "YEGN" || result == "GN/YE" || result == "YE/GN" || result == "GN-YE" || result == "YE-GN")
                return "GNYE";
            return result;
        }

        private static string SafetyPotential(Connection wire, string name, string designation)
        {
            string explicitPotential = SafetyPotential(name);
            if (explicitPotential.Length == 0) explicitPotential = SafetyPotential(designation);
            if (explicitPotential.Length != 0) return explicitPotential;
            var candidates = new[] { wire.StartPin, wire.EndPin }.Where(pin => pin != null)
                .Select(pin => pin.PinPotential)
                .Where(type => type == PinPotentialType.PE || type == PinPotentialType.N).Distinct().ToArray();
            return candidates.Length == 1 ? candidates[0].ToString() : "";
        }

        private static string ReplacedCableCore(string actual, IEnumerable<string> declared)
        {
            if (!WireColorCodes.Contains(actual.Trim()))
                return "";
            var candidates = declared.Select(core => core.Trim()).Where(core => core.Length != 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (candidates.Any(core => String.Equals(NormalizeWireColor(core), NormalizeWireColor(actual), StringComparison.Ordinal)))
                return "";
            return candidates.Length == 1 && !WireColorCodes.Contains(candidates[0]) ? candidates[0] : "";
        }

        private static DrawingStandardsAudit AuditDrawingStandards(Page[] pages, Function[] functions,
            Connection[] wires, string expectedFrame, bool strictDelivery)
        {
            var drawings = pages.Where(page => !IsCoverOrIndex(page) && page.ReportBlock == null &&
                !IsReportPageType(page.PageType) && DrawingPageBands(page.PageType, false).Length != 0).ToArray();
            string expected = StandardFrameName(expectedFrame);
            var frames = drawings.Select(page => new {
                page = page.Name, frame = StandardFrameName(ReadPageFrameName(page))
            }).ToArray();
            string[] installed = frames.Select(row => row.frame).Where(frame => frame.Length != 0)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(frame => frame, StringComparer.OrdinalIgnoreCase).ToArray();
            var invalidFrames = frames.Where(row => expected.Length != 0
                ? !String.Equals(expected, row.frame, StringComparison.OrdinalIgnoreCase)
                : installed.Length > 1 || (strictDelivery && row.frame.Length == 0))
                .Select(row => new { row.page, actualFrame = row.frame, expectedFrame = expected,
                    reason = expected.Length != 0 ? "unexpectedFrame" : row.frame.Length == 0 ? "missingFrame" : "mixedFrames",
                    availableFrames = installed }).ToArray();

            var titleBlock = new List<object>();
            var pageBands = new List<object>();
            foreach (var page in pages)
            {
                string counter = ReadPageCounter(page);
                int mainNumber = ReadMainPageNumber(page);
                var bounds = DrawingPageBands(page.PageType, page.ReportBlock != null);
                if (bounds.Length != 0 && !bounds.Any(band => band.Contains(mainNumber)) &&
                    (mainNumber >= 0 || strictDelivery))
                    pageBands.Add(new { page = page.Name, type = page.PageType.ToString(), number = counter,
                        expected = bounds.Select(band => new { from = band.First, to = band.Last }).ToArray() });

                if (!strictDelivery || !drawings.Contains(page))
                    continue;
                var missing = new List<string>();
                if (String.IsNullOrWhiteSpace(Read(() => page.Properties.PAGE_NOMINATIOMN))) missing.Add("PAGE_NOMINATIOMN");
                if (mainNumber <= 0) missing.Add("PAGE_COUNTER");
                if (String.IsNullOrWhiteSpace(Read(() => page.Properties.PAGE_CREATOR))) missing.Add("PAGE_CREATOR");
                if (String.IsNullOrWhiteSpace(Read(() => page.Properties.PAGE_CREATIONDATE))) missing.Add("PAGE_CREATIONDATE");
                if (missing.Count != 0) titleBlock.Add(new { page = page.Name, requiredFields = missing.ToArray() });
            }

            var prefixes = new List<object>();
            foreach (var item in functions.Where(function => IsElectricalCircuitFunction(function) && !(function is Terminal)))
            {
                string visible = Read(() => item.VisibleName).Trim();
                if (!String.IsNullOrWhiteSpace(visible) && MismatchedLocationPrefix(item.Name, visible,
                    strictDelivery && item.IsMainFunction))
                    prefixes.Add(new { page = item.Page.Name, objectId = Id(item), name = item.Name, visibleName = visible,
                        expectedPrefix = ReadLocationPrefix(item.Name), actualPrefix = ReadLocationPrefix(visible) });
            }

            var colors = new List<object>();
            var overrides = new List<object>();
            foreach (var wire in wires)
            {
                string designation = Read(() => wire.Properties.CONNECTION_DESIGNATION);
                string potentialName = Read(() => wire.Properties.POTENTIAL_NAME);
                string actual = Read(() => wire.Properties.CONNECTION_WIRENUMBER).Trim();
                string cable = Read(() => wire.CableDefinitionLine.Name);
                if (cable.Length != 0 || Read(() => wire.KindOfWire) == "Cable")
                {
                    // Colored conductors are valid native cores unless a different saved strand designation proves replacement.
                    var points = wire.ConnectionDefPoints.Where(point => point != null && point.IsValid &&
                        (cable.Length == 0 || String.Equals(cable, point.Name, StringComparison.Ordinal))).ToArray();
                    string original = ReplacedCableCore(actual,
                        points.Select(point => Read(() => point.Properties.CONNECTION_WIRENUMBER)));
                    if (original.Length != 0)
                        overrides.Add(new { objectId = Id(wire), cable, wireNumber = designation, color = actual, expectedCore = original });
                    continue;
                }
                string potential = SafetyPotential(wire, potentialName, designation);
                string color = RequiredWireColor(potential);
                if (color.Length != 0 && !String.Equals(color, NormalizeWireColor(actual), StringComparison.Ordinal) &&
                    (strictDelivery || actual.Length != 0))
                    colors.Add(new { objectId = Id(wire), designation, potential, potentialName, expectedColor = color,
                        actualColor = actual, source = ReportEndpoint(wire.StartSymbolReference, wire.StartIndex, ""),
                        target = ReportEndpoint(wire.EndSymbolReference, wire.EndIndex, "") });
            }
            return new DrawingStandardsAudit {
                InconsistentPlotFrames = invalidFrames, MissingTitleBlockFields = titleBlock.ToArray(),
                PageBandViolations = pageBands.ToArray(), VisibleNamePrefixMismatches = prefixes.ToArray(),
                WireColorMismatches = colors.ToArray(), CableCoreOverrides = overrides.ToArray()
            };
        }

        static partial void RestoreCableCoreColorsAfterGenerate(Project project)
        {
            if (project == null || !project.IsValid) return;
            var finder = new DMObjectsFinder(project);
            var connections = finder.GetConnections(null);
            if (connections == null || connections.Length == 0) return;
            int restored = 0;
            using (var tx = new TransactionManager().CreateTransaction())
            {
                foreach (var wire in connections)
                {
                    if (wire == null || !wire.IsValid || wire.IsTemplate) continue;
                    string cable = Read(() => wire.CableDefinitionLine.Name);
                    if (cable.Length == 0 && Read(() => wire.KindOfWire) != "Cable") continue;
                    string actual = Read(() => wire.Properties.CONNECTION_WIRENUMBER).Trim();
                    var defPoints = wire.ConnectionDefPoints == null
                        ? new ConnectionDefinitionPoint[0]
                        : wire.ConnectionDefPoints.Where(p => p != null && p.IsValid).ToArray();
                    var cablePoints = defPoints.Where(point =>
                        cable.Length == 0 || String.Equals(cable, point.Name, StringComparison.Ordinal)).ToArray();
                    string expectedCore = ReplacedCableCore(actual,
                        cablePoints.Select(point => Read(() => point.Properties.CONNECTION_WIRENUMBER)));
                    if (expectedCore.Length == 0) continue;

                    wire.Properties.CONNECTION_WIRENUMBER = expectedCore;
                    foreach (var other in defPoints)
                    {
                        if (cable.Length != 0 && String.Equals(cable, other.Name, StringComparison.Ordinal)) continue;
                        string otherColor = Read(() => other.Properties.CONNECTION_WIRENUMBER).Trim();
                        if (otherColor.Length != 0 && !String.Equals(otherColor, expectedCore, StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                other.Properties.CONNECTION_WIRENUMBER = "";
                                other.Properties.CDP_CON_WIRENUMBER = "";
                            }
                            catch (Eplan.EplApi.Base.BaseException) { }
                        }
                    }
                    restored++;
                }
                if (restored > 0) tx.Commit();
            }
        }
    }
}
