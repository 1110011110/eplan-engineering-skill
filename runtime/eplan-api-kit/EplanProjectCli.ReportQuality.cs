using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.HEServices;
using DocumentType = Eplan.EplApi.DataModel.DocumentTypeManager.DocumentType;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        private static string ReportTypeTitle(DocumentType type)
        {
            switch (type)
            {
                case DocumentType.TableOfContents: return "目录";
                case DocumentType.PartsSumList: return "部件汇总表";
                case DocumentType.PartsList: return "部件明细表";
                case DocumentType.InterconnectDiagram: return "电缆连接图";
                case DocumentType.CableOverview: return "电缆总览";
                case DocumentType.TerminalConnectiondiagram: return "端子接线图";
                case DocumentType.TerminalLineupDiagram: return "端子排图";
                case DocumentType.TerminalStripOverview: return "端子排总览";
                case DocumentType.PLCDiagram: return "PLC 图表";
                case DocumentType.PLCCardOverview: return "PLC 卡总览";
                default: return type.ToString();
            }
        }

        private static bool FillReportTitles(Project project)
        {
            bool changed = false;
            string frame = null;
            foreach (var page in project.Pages.Where(p => p.IsValid))
            {
                var block = page.ReportBlock;
                if (block == null || !block.IsValid || page.PageType == DocumentType.TitlePage) continue;
                if (ReadPageFrameName(page).Length == 0)
                {
                    frame = frame ?? ReadDefaultPlotFrame(project);
                    if (!String.IsNullOrWhiteSpace(frame))
                        page.Properties.PAGE_FORMPLOT = Path.GetFileNameWithoutExtension(frame);
                }
                if (ReportTextVariants(Read(() => page.Properties.PAGE_NOMINATIOMN)).Length > 0) continue;
                var title = EplanSchematicDsl.Localized(ReportTypeTitle(block.Type));
                block.ManualPageDescription = title;
                page.Properties.PAGE_NOMINATIOMN = title;
                changed = true;
            }
            return changed;
        }

        private sealed class ReportQuantity
        {
            public string page { get; set; }
            public string objectId { get; set; }
            public double y { get; set; }
            public double quantity { get; set; }
        }

        private sealed class ReportQuality
        {
            public bool passed { get { return issues.Count == 0; } }
            public List<ReportQuantity> quantities { get; private set; }
            public List<object> issues { get; private set; }
            public ReportQuality() { quantities = new List<ReportQuantity>(); issues = new List<object>(); }
        }

        private static ReportQuality ReadReportQuality(Project project, Page[] pages)
        {
            var result = new ReportQuality();
            int lastDesign = Array.FindLastIndex(pages, IsDeliveryDesignPage);
            var compositeColumns = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < pages.Length; ++i)
            {
                var page = pages[i];
                var block = page.ReportBlock;
                if (block == null || !block.IsValid || page.PageType == DocumentType.TitlePage) continue;
                if (ReportTextVariants(Read(() => page.Properties.PAGE_NOMINATIOMN)).Length == 0)
                    result.issues.Add(new { page = page.Name, code = "emptyReportTitle",
                        repairHint = "Set the report block description and regenerate the native table of contents." });
                if (i < lastDesign)
                    result.issues.Add(new { page = page.Name, code = "interleavedReport", pdfPageIndex = i + 1,
                        lastDesignPage = pages[lastDesign].Name, repairHint = "Set the report template start structure after all design pages and regenerate." });
                if (block.Type != DocumentType.PartsSumList && block.Type != DocumentType.PartsList) continue;
                int before = result.quantities.Count;
                var cells = page.AllPlacements.OfType<PlaceHolderText>().Where(cell => cell.IsValid).ToArray();
                foreach (var cell in cells)
                {
                    int property = cell.PropDescr.AsInt;
                    if (property == 0)
                    {
                        string formKey = block.FormName + (block.Type == DocumentType.PartsList ? ".f01" : ".f02");
                        double[] columns;
                        if (!compositeColumns.TryGetValue(formKey, out columns))
                            compositeColumns[formKey] = columns = ReadQuantityColumns(project, formKey);
                        if (!columns.Any(x => Math.Abs(x - cell.Location.X) < 0.05)) continue;
                    }
                    else if (!IsQuantityProperty(property)) continue;
                    double number;
                    string raw = Read(() => cell.Contents);
                    var variants = ReportTextVariants(raw);
                    if (variants.Length == 0 || !ParseReportQuantity(variants[0], out number))
                    {
                        result.issues.Add(new { page = page.Name, code = "unreadableBomQuantity", objectId = Id(cell), value = raw });
                        continue;
                    }
                    result.quantities.Add(new ReportQuantity { page = page.Name, objectId = Id(cell), y = cell.Location.Y, quantity = number });
                    if (number <= 0)
                        result.issues.Add(new { page = page.Name, code = "nonPositiveBomQuantity",
                            objectId = Id(cell), quantity = number, repairHint = "Remove the ghost part reference or correct its native count and regenerate the parts summary." });
                }
                if (result.quantities.Count == before)
                    result.issues.Add(new { page = page.Name, code = "missingBomQuantityColumn",
                        repairHint = "Use an evaluated summarized-parts form with a native total quantity column." });
            }
            return result;
        }

        private static bool IsQuantityProperty(int id)
        {
            return id == 20499 || id == 20482 || id == 20102;
        }

        private static bool ParseReportQuantity(string cell, out double number)
        {
            var value = Regex.Match(cell ?? "", @"^\s*([+-]?\d+(?:[.,]\d+)?)\s*(?:[a-zA-Zµ]+(?:[²³23])?|个|件|米|套|根|台|支|卷|盒|组|块)?\s*$");
            number = 0;
            return value.Success && Double.TryParse(value.Groups[1].Value.Replace(',', '.'), NumberStyles.AllowLeadingSign |
                NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number) && !Double.IsInfinity(number);
        }

        // A calculated field loses its source-property ID in the evaluated page. Identify
        // the official length/count expression using the form actually stored in this project.
        // Price formulas can also mention count. Their arithmetic is not a quantity column.
        private static double[] CompositeQuantityColumns(XmlDocument form)
        {
            var columns = new HashSet<double>();
            foreach (XmlElement node in form.SelectNodes("//O52[@A941='0']"))
            {
                if (!Regex.IsMatch(node.GetAttribute("A950"),
                    @"^(?:\[10001<(?:20499|20500|20482|20102)(?:,[^<>\[\]]*)?>\])+$")) continue;
                double x;
                if (Double.TryParse(node.GetAttribute("A501").Split('/')[0], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out x)) columns.Add(x);
            }
            return columns.ToArray();
        }

        private static double[] ReadQuantityColumns(Project project, string form)
        {
            string name = (form.EndsWith(".f01", StringComparison.OrdinalIgnoreCase) ||
                form.EndsWith(".f02", StringComparison.OrdinalIgnoreCase)) ? form : form + ".f02";
            ValidateReportFormNames(new[] { name });
            string scratch = Path.Combine(Path.GetTempPath(), "eplan-report-form-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                var errors = InMasterDataDirectory("Forms", scratch,
                    () => new Masterdata().AddToSystemEx(project, new StringCollection { name }));
                if (errors.Count != 0) throw new IOException("Could not read the embedded BOM form " + name + ".");
                var xml = new XmlDocument { XmlResolver = null };
                using (var reader = XmlReader.Create(Path.Combine(scratch, name),
                    new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                    xml.Load(reader);
                return CompositeQuantityColumns(xml);
            }
            finally { Directory.Delete(scratch, true); }
        }
    }
}
