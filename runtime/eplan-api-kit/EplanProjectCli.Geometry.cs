using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.MasterData;

namespace EplanEngineering.Runtime
{
    public static partial class EplanProjectCli
    {
        private static int RenderDxf(ProjectManager manager, string input, string pageName, string dxfPath,
            string report, Dictionary<string, string> options, string version)
        {
            if (String.IsNullOrWhiteSpace(pageName) || !String.Equals(Path.GetExtension(dxfPath), ".dxf", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Supply a page name and an ASCII .dxf.");
            double scale = ParseDxfScale(Option(options, "--scale"));
            PointD offset = ParseDxfOffset(Option(options, "--offset"));
            IList<EplanApiToolkit.DxfEntity> entities;
            using (var reader = new StreamReader(dxfPath, new UTF8Encoding(false, true), true))
                entities = EplanApiToolkit.ReadDxfGeometry(reader);
            if (entities.Count == 0)
                throw new InvalidDataException("The DXF contains no supported model-space geometry.");

            bool create = options.ContainsKey("--create-page");
            string backup = null;
            var project = OpenWritableProject(manager, input);
            string name = project.ProjectName;
            bool created;
            Dictionary<string, int> rendered;
            try
            {
                Page page = FindDxfPage(project, pageName, create);
                if (!options.ContainsKey("--no-backup"))
                {
                    project.Close();
                    project = null;
                    string archiveName = Path.GetFileNameWithoutExtension(input) + "-before-dxf-" + Guid.NewGuid().ToString("N");
                    backup = WriteProjectArchive(input, Path.GetDirectoryName(input), archiveName, false, "Before DXF rendering");
                    project = OpenWritableProject(manager, input);
                    page = FindDxfPage(project, pageName, create);
                }
                created = page == null;
                using (Transaction transaction = new TransactionManager().CreateTransaction())
                {
                    if (created)
                        page = CreateDxfPage(project, pageName);
                    rendered = EplanApiToolkit.RenderDxfGeometry(page, entities, offset, scale)
                        .GroupBy(placement => placement.GetType().Name)
                        .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
                    transaction.Commit();
                }
                pageName = page.Name;
            }
            finally { if (project != null && project.IsValid) project.Close(); }
            WriteProjectReport(report, "render-dxf", version, name, false, new
            {
                passed = true, page = pageName, pageCreated = created, scale, offset = Coordinates(offset), backup,
                entityCount = entities.Count, nativePlacementCount = rendered.Values.Sum(),
                entities = entities.GroupBy(entity => entity.Type).ToDictionary(group => group.Key, group => group.Count()),
                nativePlacements = rendered
            });
            Console.WriteLine(report);
            return 0;
        }

        private static Page FindDxfPage(Project project, string name, bool allowCreate)
        {
            Page page = project.Pages.SingleOrDefault(item => item.IsValid &&
                String.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
            if (page != null)
            {
                if (!DocumentTypeManager.IsInteractivePage(page.PageType))
                    throw new InvalidOperationException("DXF geometry requires an interactive drawing page: " + name);
            }
            else if (!allowCreate)
                throw new ArgumentException("Target page not found. To create it, supply --create-page.");
            else
                DxfPageProperties(name);
            return page;
        }

        private static PagePropertyList DxfPageProperties(string name)
        {
            var match = Regex.Match(name, @"\A(?:(?:=(?<function>[^+=/&\s]+))?(?:\+(?<location>[^+=/&\s]+))?/)?(?<counter>[1-9]\d*(?:\.\d+)?)\z");
            if (!match.Success || name.StartsWith("/", StringComparison.Ordinal))
                throw new ArgumentException("Create a drawing page with a number or a name like =FUNCTION+LOCATION/805.");
            var properties = new PagePropertyList { PAGE_COUNTER = match.Groups["counter"].Value };
            if (match.Groups["function"].Success) properties.DESIGNATION_PLANT = match.Groups["function"].Value;
            if (match.Groups["location"].Success) properties.DESIGNATION_LOCATION = match.Groups["location"].Value;
            return properties;
        }

        private static Page CreateDxfPage(Project project, string name)
        {
            var page = new Page();
            page.Create(project, DocumentTypeManager.DocumentType.Graphics, DxfPageProperties(name));
            if (!String.Equals(page.Name, name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The project's page structure generated a different page name: " + page.Name);
            return page;
        }

        private static double ParseDxfScale(string value)
        {
            if (value == null)
                return 1;
            string[] pieces = value.Split(':');
            if (pieces.Length != 1 && pieces.Length != 2)
                throw new ArgumentException("Use a positive decimal or a scale such as 1:10.");
            double numerator = GeometryNumber(pieces[0], "--scale");
            double denominator = pieces.Length == 2 ? GeometryNumber(pieces[1], "--scale") : 1;
            double scale = numerator / denominator;
            if (!(numerator > 0 && denominator > 0 && scale > 0) || Double.IsInfinity(scale))
                throw new ArgumentException("DXF scale must be positive and finite.");
            return scale;
        }

        private static PointD ParseDxfOffset(string value)
        {
            if (value == null)
                return new PointD(0, 0);
            string[] pieces = value.Split(',');
            if (pieces.Length != 2)
                throw new ArgumentException("Use --offset x,y with decimal millimeter coordinates.");
            return new PointD(GeometryNumber(pieces[0], "--offset"), GeometryNumber(pieces[1], "--offset"));
        }

        private static double GeometryNumber(object value, string field)
        {
            double result;
            if (!Double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float,
                CultureInfo.InvariantCulture, out result) || Double.IsNaN(result) || Double.IsInfinity(result))
                throw new InvalidDataException(field + " must be a finite decimal number.");
            return result;
        }

        private sealed class MacroPort
        {
            public string Kind;
            public double X, Y, Width, Height;
            public string Label;
        }

        private sealed class MacroGeometry
        {
            public double Width, Height;
            public int Variant;
            public string Label;
            public MacroPort[] Ports;
        }

        private static int Create2dMacro(ProjectManager manager, string seed, string specification, string output,
            string report, string version)
        {
            if (!String.Equals(Path.GetExtension(specification), ".json", StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Path.GetExtension(output), ".ema", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(specification, report, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Supply a macro specification .json, an output .ema and a separate report .json.");
            EnsureOutputOutsideDatabase(output);
            var geometry = ReadMacroGeometry(specification);
            string scratch = Path.Combine(Path.GetTempPath(), "eplan-macro-" + Guid.NewGuid().ToString("N"));
            string stage = Path.Combine(Path.GetDirectoryName(output), ".eplan-macro-" + Guid.NewGuid().ToString("N"));
            EnsureOutputOutsideDatabase(Path.Combine(scratch, "macro.elk"));
            Directory.CreateDirectory(scratch);
            try
            {
                Directory.CreateDirectory(stage);
                string stageFile = Path.Combine(stage, Path.GetFileName(output));
                string scratchProject = Path.Combine(scratch, "macro.elk");
                manager.CopyProject(seed, scratchProject, ProjectManager.CopyMode.All);
                var project = OpenWritableProject(manager, scratchProject);
                int count;
                int normalized;
                PointD nativeSize;
                try
                {
                    var page = new Page();
                    page.Create(project, DocumentTypeManager.DocumentType.PanelLayout, new PagePropertyList());
                    page.Properties.PAGE_SCALE = 1;
                    var source = MacroEntities(geometry);
                    var placements = EplanApiToolkit.RenderDxfGeometry(page, source, new PointD(0, 0), 1);
                    var description = new MultiLangString();
                    description.AddString(ISOCode.Language.L___, geometry.Label);
                    var type = WindowMacro.Enums.RepresentationType.ArticlePlacement;
                    using (var macro = new WindowMacro())
                        macro.Create(stageFile, type, geometry.Variant, placements.ToArray(), description, new PointD(0, 0));
                    normalized = CleanGeneratedMacro(stageFile);
                    using (var reopened = new WindowMacro())
                    {
                        reopened.Open(stageFile, project, type, geometry.Variant, false);
                        count = reopened.Objects.Length;
                        nativeSize = reopened.Size;
                        if (reopened.RepresentationType != type || count != placements.Count ||
                            reopened.Objects.OfType<MacroBox>().Any() ||
                            Math.Abs(nativeSize.X - geometry.Width) > .01 || Math.Abs(nativeSize.Y - geometry.Height) > .01)
                            throw new InvalidDataException("The normalized RT=6 macro did not match the native geometry on reopen.");
                    }
                }
                finally { project.Close(); }
                PublishFile(stageFile, output);
                WriteProjectReport(report, "create-2d-macro", version, null, true, new
                {
                    passed = true, representationType = 6, variant = geometry.Variant, normalizedGraphics = normalized,
                    nativePlacements = count, widthMm = geometry.Width, heightMm = geometry.Height,
                    nativeWidthMm = nativeSize.X, nativeHeightMm = nativeSize.Y,
                    ports = geometry.Ports.Length, sourceProjectCleared = true, macroBoxes = 0, nativeReopenPassed = true,
                    macro = Path.GetFileName(output)
                });
                Console.WriteLine(report);
                return 0;
            }
            finally
            {
                if (Directory.Exists(stage)) Directory.Delete(stage, true);
                Directory.Delete(scratch, true);
            }
        }

        private static MacroGeometry ReadMacroGeometry(string path)
        {
            var source = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as IDictionary<string, object>;
            if (source == null || (source.ContainsKey("schemaVersion") && !Object.Equals(source["schemaVersion"], 1)))
                throw new InvalidDataException("Supply a macro specification JSON object with schemaVersion 1.");
            var dimensions = MarkerValue(source, "dimensionsMm") as IDictionary<string, object>;
            object width = MarkerValue(source, "widthMm") ?? (dimensions == null ? null : MarkerValue(dimensions, "width"));
            object height = MarkerValue(source, "heightMm") ?? (dimensions == null ? null : MarkerValue(dimensions, "height"));
            var geometry = new MacroGeometry
            {
                Width = GeometryNumber(width, "widthMm"), Height = GeometryNumber(height, "heightMm"),
                Label = (MarkerValue(source, "label") ?? MarkerValue(source, "orderNumber")) as string,
                Ports = new MacroPort[0]
            };
            object variant = MarkerValue(source, "variant");
            if (variant != null && (!(variant is int) || (int)variant < 0 || (int)variant > 15))
                throw new InvalidDataException("variant must be an integer between 0 and 15.");
            if (variant != null) geometry.Variant = (int)variant;
            if (geometry.Width <= 0 || geometry.Height <= 0 || String.IsNullOrWhiteSpace(geometry.Label))
                throw new InvalidDataException("Macro width, height and a visible label are required.");
            ValidateMacroLabel(geometry.Label);
            var ports = MarkerValue(source, "ports");
            if (ports == null)
                return geometry;
            var rows = ports as IList;
            if (rows == null)
                throw new InvalidDataException("ports must be an array.");
            geometry.Ports = rows.Cast<object>().Select(value =>
            {
                var row = value as IDictionary<string, object>;
                if (row == null)
                    throw new InvalidDataException("Macro port rows must be objects.");
                var port = new MacroPort
                {
                    Kind = (MarkerValue(row, "kind") as string ?? "").ToLowerInvariant(),
                    X = GeometryNumber(MarkerValue(row, "x"), "port.x"), Y = GeometryNumber(MarkerValue(row, "y"), "port.y"),
                    Width = GeometryNumber(MarkerValue(row, "widthMm"), "port.widthMm"),
                    Height = GeometryNumber(MarkerValue(row, "heightMm"), "port.heightMm"),
                    Label = MarkerValue(row, "label") as string
                };
                if (!new[] { "terminal", "indicator", "rj45" }.Contains(port.Kind) ||
                    port.Width <= 0 || port.Height <= 0 || port.X < 0 || port.Y < 0 ||
                    port.X + port.Width > geometry.Width || port.Y + port.Height > geometry.Height)
                    throw new InvalidDataException("Every terminal, indicator and RJ45 region must fit inside the macro outline.");
                ValidateMacroLabel(port.Label);
                return port;
            }).ToArray();
            return geometry;
        }

        private static void ValidateMacroLabel(string label)
        {
            if (label != null && (label.Any(Char.IsControl) || Regex.IsMatch(label, @"(?:[A-Za-z]:[\\/]|\\\\)")))
                throw new InvalidDataException("Macro labels must be single-line text without local paths.");
        }

        private static List<EplanApiToolkit.DxfEntity> MacroEntities(MacroGeometry geometry)
        {
            var result = new List<EplanApiToolkit.DxfEntity>();
            AddMacroOutline(result, 0, 0, geometry.Width, geometry.Height);
            AddMacroLabel(result, geometry.Label, 0, geometry.Height, geometry.Width, geometry.Height / 5);
            foreach (var port in geometry.Ports)
            {
                if (port.Kind == "indicator")
                    result.Add(new EplanApiToolkit.DxfEntity
                    {
                        Type = "CIRCLE", Points = new[] { new PointD(port.X + port.Width / 2, port.Y + port.Height / 2) },
                        Radius = Math.Min(port.Width, port.Height) / 2, LineWidth = .18, ColorId = 7
                    });
                else
                {
                    AddMacroOutline(result, port.X, port.Y, port.Width, port.Height);
                    if (port.Kind == "rj45")
                        AddMacroOutline(result, port.X + port.Width * .2, port.Y + port.Height * .6, port.Width * .6, port.Height * .4);
                }
                AddMacroLabel(result, port.Label, port.X, port.Y + port.Height, port.Width, port.Height);
            }
            return result;
        }

        private static void AddMacroOutline(List<EplanApiToolkit.DxfEntity> result, double x, double y, double width, double height)
        {
            var corners = new[] { new PointD(x, y), new PointD(x + width, y), new PointD(x + width, y + height), new PointD(x, y + height) };
            for (int index = 0; index < corners.Length; ++index)
                result.Add(new EplanApiToolkit.DxfEntity
                {
                    Type = "LINE", Points = new[] { corners[index], corners[(index + 1) % corners.Length] },
                    LineWidth = .18, ColorId = 7
                });
        }

        private static void AddMacroLabel(List<EplanApiToolkit.DxfEntity> result, string text, double left, double top,
            double availableWidth, double availableHeight)
        {
            if (String.IsNullOrWhiteSpace(text))
                return;
            double size = Math.Min(2.5, Math.Min(availableHeight / 3, availableWidth / (text.Length + 2)));
            result.Add(new EplanApiToolkit.DxfEntity
            {
                Type = "TEXT", Text = text, TextHeight = size,
                Points = new[] { new PointD(left + size / 2, top - 2 * size) },
                LineWidth = .18, ColorId = 7
            });
        }

        private static int CleanGeneratedMacro(string path)
        {
            var document = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
            using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                document.Load(reader);
            var root = document.DocumentElement;
            if (root == null || root.Name != "EplanPxfRoot" || root.GetAttribute("Type") != "WindowMacro")
                throw new InvalidDataException("EPLAN did not write a window macro XML document.");
            var variants = root.SelectNodes(".//*[@MacroFuncType]").Cast<XmlElement>().ToArray();
            if (variants.Length == 0 || variants.Any(element => element.GetAttribute("MacroFuncType") != "6"))
                throw new InvalidDataException("Native window macro does not exclusively declare RT=6.");
            foreach (XmlElement element in root.SelectNodes("self::*|.//*"))
            {
                if (element.HasAttribute("SourceProject")) element.SetAttribute("SourceProject", "");
                if (element.HasAttribute("Source")) element.SetAttribute("Source", "");
            }
            // These temporary project and page property branches can carry source names, paths, and operator IDs.
            foreach (XmlNode node in root.SelectNodes(".//MacroVariant/O14|.//MacroVariant/ESymLib|.//MacroVariant/O4/P11|.//MacroVariant/O4/P49")
                .Cast<XmlNode>().ToArray())
                node.ParentNode.RemoveChild(node);
            var graphics = root.SelectNodes(".//MacroVariant/O4/*").Cast<XmlElement>().ToArray();
            if (graphics.Length == 0 || graphics.Any(element => element.Name != "O30" && element.Name != "O31" && element.Name != "O32"))
                throw new InvalidDataException("Only generated line, circle and text geometry belongs in an RT=6 graphics macro.");
            foreach (var element in graphics)
            {
                element.SetAttribute("A414", "0");
                element.SetAttribute("A415", "L");
                element.SetAttribute("A416", "0");
            }
            document.Save(path);
            return graphics.Length;
        }
    }
}
