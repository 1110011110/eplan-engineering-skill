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
            public string Style, Category, PowerConnectorLabel, EarthTerminalLabel;
            public int Poles, PortCount;
            public bool Schematic, IncludeX80;
            public PortAnchor[] SwitchPortAnchors = new PortAnchor[0];

            public sealed class PortAnchor
            {
                public string port { get; set; }
                public string side { get; set; }
                public double x { get; set; }
                public double y { get; set; }
                public string evidence { get; set; }
            }

            public void PlanSchematicPorts()
            {
                int leftCount = (PortCount + 1) / 2;
                double top = Height * .72, bottom = Height * (IncludeX80 ? .23 : .09);
                double pitch = (top - bottom) / leftCount;
                if (Width < 18 || pitch < 3)
                    throw new InvalidDataException("The physical outline has insufficient room for the schematic RJ45 ports.");
                SwitchPortAnchors = Enumerable.Range(0, PortCount).Select(index =>
                {
                    bool left = index < leftCount;
                    int row = left ? index : index - leftCount;
                    return new PortAnchor
                    {
                        port = "P" + (index + 1).ToString(CultureInfo.InvariantCulture),
                        side = left ? "left" : "right",
                        x = left ? 0 : Width,
                        y = top - (row + .5) * pitch,
                        evidence = "Generated RT=1 RJ45 edge"
                    };
                }).ToArray();
            }

            public void DrawSchematicDetails(List<EplanApiToolkit.DxfEntity> entities)
            {
                double w = Width, h = Height;
                AddMacroOutline(entities, .08 * w, .86 * h, .84 * w, .11 * h);
                AddMacroLabel(entities, Label, .08 * w, .97 * h, .84 * w, .11 * h);
                for (int i = 0; i < 3; i++)
                    entities.Add(new EplanApiToolkit.DxfEntity
                    {
                        Type = "CIRCLE", Points = new[] { new PointD(w * (.14 + .08 * i), h * .79) },
                        Radius = Math.Min(1, Math.Min(w * .023, h * .027)), LineWidth = .18, ColorId = 7
                    });
                if (Category == "switch")
                {
                    AddMacroLabel(entities, "L   LINK   ACT", .08 * w, .766 * h, .48 * w, .06 * h);
                    // Separate recessed jack banks and individual spring contacts from the outer enclosure.
                    AddMacroOutline(entities, .24 * w, .27 * h, .52 * w, .45 * h);
                    for (int vent = 0; vent < 7; vent++)
                        AddMacroOutline(entities, .35 * w, (.37 + .035 * vent) * h, .30 * w, .009 * h);
                }

                int rows = (PortCount + 1) / 2;
                double pitch = h * (IncludeX80 ? .49 : .63) / rows;
                double socketWidth = Math.Min(14, w * .34), socketHeight = Math.Min(12, pitch * .76);
                foreach (var anchor in SwitchPortAnchors)
                {
                    double x = anchor.side == "left" ? anchor.x : anchor.x - socketWidth;
                    double y = anchor.y - socketHeight / 2;
                    AddMacroOutline(entities, x, y, socketWidth, socketHeight);
                    AddMacroOutline(entities, x + socketWidth * .28, y + socketHeight * .68,
                        socketWidth * .44, socketHeight * .32);
                    if (Category == "switch")
                    {
                        for (int contact = 0; contact < 8; contact++)
                        {
                            double cx = x + (.16 + .095 * contact) * socketWidth;
                            entities.Add(new EplanApiToolkit.DxfEntity { Type = "LINE",
                                Points = new[] { new PointD(cx, y + .15 * socketHeight), new PointD(cx, y + .35 * socketHeight) },
                                LineWidth = .18, ColorId = 7 });
                        }
                    }
                    double textX = Category == "switch" ? (anchor.side == "left" ? x + socketWidth + .015 * w :
                        x - .14 * w) : x;
                    AddMacroLabel(entities, anchor.port, textX, y + socketHeight * .68, socketWidth, socketHeight * .68);
                }
                if (IncludeX80)
                {
                    double left = w * .29, cell = w * .14, height = h * .12;
                    string[] terminals = { EarthTerminalLabel, "M", "L+" };
                    for (int i = 0; i < terminals.Length; i++)
                    {
                        double x = left + i * cell;
                        AddMacroOutline(entities, x, 0, cell, height);
                        AddMacroLabel(entities, terminals[i], x, height, cell, height);
                    }
                    AddMacroLabel(entities, PowerConnectorLabel, left, h * .21, 3 * cell, h * .09);
                }
            }
        }

        private static void CheckMacroPaths(string specification, string output, string report)
        {
            if (!String.Equals(Path.GetExtension(specification), ".json", StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(Path.GetExtension(output), ".ema", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(specification, report, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Supply a macro specification .json, an output .ema and a separate report .json.");
            EnsureOutputOutsideDatabase(output);
        }

        private static int Create2dMacro(ProjectManager manager, string seed, string output,
            string report, string version, MacroGeometry geometry)
        {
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
                    page.Create(project, geometry.Schematic ? DocumentTypeManager.DocumentType.Circuit :
                        DocumentTypeManager.DocumentType.PanelLayout, new PagePropertyList());
                    page.Properties.PAGE_SCALE = 1;
                    var source = MacroEntities(geometry);
                    var placements = EplanApiToolkit.RenderDxfGeometry(page, source, new PointD(0, 0), 1);
                    if (geometry.Schematic)
                    {
                        // The outline is drawn above. A hidden native host carries the device identity and article.
                        var host = EplanSchematicDsl.AddDeviceBox(page, "-A1", new PointD(0, 0),
                            new PointD(geometry.Width, geometry.Height));
                        host.SwitchLocalPropertyPlacements(true);
                        foreach (var label in host.PropertyPlacements.ToArray()) label.Remove();
                        host.IsVisible = false;
                        placements.Add(host);
                    }
                    var description = new MultiLangString();
                    description.AddString(ISOCode.Language.L___, geometry.Label);
                    var type = geometry.Schematic ? WindowMacro.Enums.RepresentationType.MultiLine :
                        WindowMacro.Enums.RepresentationType.ArticlePlacement;
                    using (var macro = new WindowMacro())
                        macro.Create(stageFile, type, geometry.Variant, placements.ToArray(), description, new PointD(0, 0));
                    normalized = CleanGeneratedMacro(stageFile, (int)type);
                    using (var reopened = new WindowMacro())
                    {
                        reopened.Open(stageFile, project, type, geometry.Variant, false);
                        count = reopened.Objects.Length;
                        nativeSize = reopened.Size;
                        if (reopened.RepresentationType != type || count != placements.Count ||
                            reopened.Objects.OfType<MacroBox>().Any() ||
                            reopened.Objects.OfType<BoxedDevice>().Count(item => item.IsMainFunction) != (geometry.Schematic ? 1 : 0) ||
                            Math.Abs(nativeSize.X - geometry.Width) > .01 || Math.Abs(nativeSize.Y - geometry.Height) > .01)
                            throw new InvalidDataException("The normalized macro did not match the native geometry on reopen.");
                    }
                }
                finally { project.Close(); }
                PublishFile(stageFile, output);
                WriteProjectReport(report, "create-2d-macro", version, null, true, new
                {
                    passed = true, representationType = geometry.Schematic ? 1 : 6, variant = geometry.Variant,
                    normalizedGraphics = normalized, switchPortAnchors = geometry.SwitchPortAnchors, includeX80 = geometry.IncludeX80,
                    nativePlacements = count, widthMm = geometry.Width, heightMm = geometry.Height,
                    nativeWidthMm = nativeSize.X, nativeHeightMm = nativeSize.Y,
                    ports = geometry.Ports.Length, style = geometry.Style, category = geometry.Category, sourceProjectCleared = true, macroBoxes = 0, nativeReopenPassed = true,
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

        private static MacroGeometry ReadMacroGeometry(string path, string style, string category, string representation = null)
        {
            var source = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as IDictionary<string, object>;
            if (source == null || (source.ContainsKey("schemaVersion") && !Object.Equals(source["schemaVersion"], 1)))
                throw new InvalidDataException("Supply a macro specification JSON object with schemaVersion 1.");
            category = MacroOption(source, "category", category);
            representation = MacroOption(source, "representation", representation) ?? "panel";
            if (representation != "panel" && representation != "schematic")
                throw new ArgumentException("Macro representation must be panel or schematic.");
            bool schematic = representation == "schematic";
            if (schematic && category != "switch" && category != "plc")
                throw new ArgumentException("Schematic outlines support switch and PLC categories.");
            style = MacroOption(source, "style", style) ?? (category == null ? "box" : "detailed");
            if (schematic && style != "detailed")
                throw new ArgumentException("Schematic outlines require detailed style.");
            object includeX80 = schematic ? MarkerValue(source, "includeX80") : null;
            if (includeX80 != null && !(includeX80 is bool))
                throw new InvalidDataException("includeX80 must be a boolean.");
            if (style != "box" && style != "detailed")
                throw new ArgumentException("Macro style must be box or detailed.");
            if (category != null && !new[] { "breaker", "psu", "plc", "switch", "servo", "vfd", "relay",
                "terminal", "terminal-strip", "earth-bar", "distribution", "socket", "hmi", "gateway" }.Contains(category))
                throw new ArgumentException("Unknown detailed macro category.");
            var dimensions = MarkerValue(source, "dimensionsMm") as IDictionary<string, object>;
            object width = MarkerValue(source, "widthMm") ?? (dimensions == null ? null : MarkerValue(dimensions, "width"));
            object height = MarkerValue(source, "heightMm") ?? (dimensions == null ? null : MarkerValue(dimensions, "height"));
            var geometry = new MacroGeometry
            {
                Width = GeometryNumber(width, "widthMm"), Height = GeometryNumber(height, "heightMm"),
                Label = (MarkerValue(source, "label") ?? MarkerValue(source, "orderNumber")) as string,
                Ports = new MacroPort[0],
                Style = style, Category = category, Schematic = schematic,
                IncludeX80 = includeX80 != null && (bool)includeX80,
                PowerConnectorLabel = MarkerValue(source, "powerConnectorLabel") as string ?? "X80",
                EarthTerminalLabel = MarkerValue(source, "earthTerminalLabel") as string ?? "PE",
                Poles = MacroCount(source, "poles", 3, 1, 3),
                PortCount = MacroCount(source, "portCount", category == "switch" ? 8 : 1, 1, 24)
            };
            object variant = MarkerValue(source, "variant");
            if (variant != null && (!(variant is int) || (int)variant < 0 || (int)variant > 15))
                throw new InvalidDataException("variant must be an integer between 0 and 15.");
            if (variant != null) geometry.Variant = (int)variant;
            if (geometry.Width <= 0 || geometry.Height <= 0 || String.IsNullOrWhiteSpace(geometry.Label))
                throw new InvalidDataException("Macro width, height and a description are required.");
            ValidateMacroLabel(geometry.Label);
            ValidateMacroLabel(geometry.PowerConnectorLabel);
            ValidateMacroLabel(geometry.EarthTerminalLabel);
            if (schematic)
                geometry.PlanSchematicPorts();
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

        private static string MacroOption(IDictionary<string, object> source, string key, string option)
        {
            object value = option ?? MarkerValue(source, key);
            if (value == null) return null;
            var text = value as string;
            if (String.IsNullOrWhiteSpace(text))
                throw new InvalidDataException(key + " must be a non-empty string.");
            return text.Trim().ToLowerInvariant();
        }

        private static int MacroCount(IDictionary<string, object> source, string key, int fallback, int min, int max)
        {
            var value = MarkerValue(source, key);
            if (value == null) return fallback;
            if (!(value is int) || (int)value < min || (int)value > max)
                throw new InvalidDataException(key + " is outside the supported integer range.");
            return (int)value;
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
            if (geometry.Schematic)
                geometry.DrawSchematicDetails(result);
            else if (geometry.Style == "detailed")
                AddMacroDetails(geometry, result);
            else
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

        private static void AddMacroDetails(MacroGeometry geometry, List<EplanApiToolkit.DxfEntity> entities)
        {
            // Interior features use fractions of the supplied physical envelope, without scaling the outline.
            double w = geometry.Width, h = geometry.Height;
            Action<double, double, double, double> box = (x, y, width, height) =>
                AddMacroOutline(entities, x * w, y * h, width * w, height * h);
            Action<double, double, double, double> line = (x, y, toX, toY) =>
                entities.Add(new EplanApiToolkit.DxfEntity {
                    Type = "LINE", Points = new[] { new PointD(x * w, y * h), new PointD(toX * w, toY * h) },
                    LineWidth = .18, ColorId = 7
                });
            Action<double, double, double> hole = (x, y, size) =>
                entities.Add(new EplanApiToolkit.DxfEntity {
                    Type = "CIRCLE", Points = new[] { new PointD(x * w, y * h) },
                    Radius = size * Math.Min(w, h), LineWidth = .18, ColorId = 7
                });
            switch (geometry.Category)
            {
                case "breaker":
                    double pitch = 1.0 / geometry.Poles;
                    for (int pole = 0; pole < geometry.Poles; pole++)
                    {
                        double center = (pole + .5) * pitch;
                        if (pole != 0) line(pole * pitch, .04, pole * pitch, .83);
                        hole(center, .12, pitch * .12);
                        hole(center, .75, pitch * .12);
                        box(center - pitch * .22, .32, pitch * .44, .22);
                        box(center - pitch * .14, .43, pitch * .28, .08);
                    }
                    break;
                case "psu":
                    box(.07, .08, .86, .18);
                    for (int i = 0; i < 6; i++) hole(.16 + i * .136, .17, .035);
                    for (int i = 0; i < 7; i++) line(.13, .35 + i * .067, .87, .35 + i * .067);
                    break;
                case "plc":
                    box(.08, .64, .84, .16);
                    box(.08, .10, .84, .17);
                    for (int i = 0; i < 4; i++) hole(.16 + i * .15, .56, .024);
                    AddMacroPortGrid(box, geometry.PortCount, .50, .31, .40, .18);
                    break;
                case "switch":
                    AddMacroPortGrid(box, geometry.PortCount, .08, .15, .84, .58);
                    break;
                case "servo":
                case "vfd":
                    for (int i = 0; i < 7; i++) line(.12, .35 + i * .065, .54, .35 + i * .065);
                    box(.07, .08, .86, .17);
                    if (geometry.Category == "servo")
                    {
                        hole(.74, .52, .11);
                        hole(.74, .52, .075);
                        hole(.74, .52, .018);
                    }
                    else
                    {
                        box(.62, .58, .25, .15);
                        hole(.68, .48, .026);
                        hole(.81, .48, .026);
                    }
                    break;
                case "relay":
                    box(.07, .07, .86, .22);
                    box(.19, .29, .62, .48);
                    box(.38, .55, .24, .13);
                    for (int i = 0; i < 3; i++) hole(.26 + i * .24, .17, .045);
                    break;
                case "terminal":
                    box(.16, .08, .68, .71);
                    hole(.5, .21, .13);
                    hole(.5, .66, .13);
                    line(.22, .43, .78, .43);
                    break;
                case "terminal-strip":
                    for (int i = 0; i < geometry.PortCount; i++)
                    {
                        double span = 1.0 / geometry.PortCount;
                        double center = (i + .5) * span;
                        if (i > 0) line(i * span, .03, i * span, .97);
                        foreach (double y in new[] { .24, .76 })
                            hole(center, y, .25 * span * w / Math.Min(w, h));
                        box(center - .34 * span, .43, .68 * span, .14);
                    }
                    break;
                case "earth-bar":
                    line(.02, .12, .98, .12);
                    line(.02, .88, .98, .88);
                    for (int i = 0; i < geometry.PortCount; i++)
                        hole((i + .5) / geometry.PortCount, .5, .22);
                    break;
                case "distribution":
                    for (int pole = 0; pole < 4; pole++)
                    {
                        box(.05 + pole * .23, .05, .20, .90);
                        for (int i = 0; i < 7; i++) hole(.15 + pole * .23, .12 + i * .126, .044);
                    }
                    break;
                case "hmi":
                    box(.045, .065, .91, .87);
                    box(.08, .115, .84, .75);
                    hole(.92, .039, .012);
                    break;
                case "socket":
                    hole(.5, .53, .38);
                    hole(.33, .53, .055);
                    hole(.67, .53, .055);
                    box(.43, .31, .14, .06);
                    break;
                case "gateway":
                    box(.08, .10, .84, .18);
                    box(.12, .60, .76, .25);
                    AddMacroPortGrid(box, 1, .13, .32, .74, .21);
                    for (int i = 0; i < 3; i++) hole(.25 + i * .25, .92, .035);
                    break;
                default:
                    box(.08, .10, .84, .18);
                    box(.12, .36, .76, .40);
                    hole(.16, .19, .04);
                    hole(.84, .19, .04);
                    break;
            }
        }

        private static void AddMacroPortGrid(Action<double, double, double, double> box, int count,
            double left, double bottom, double width, double height)
        {
            int columns = Math.Min(6, count);
            int rows = (count + columns - 1) / columns;
            double dx = width / columns, dy = height / rows;
            for (int index = 0; index < count; index++)
            {
                double x = left + index % columns * dx, y = bottom + (rows - 1 - index / columns) * dy;
                box(x + .09 * dx, y + .15 * dy, .82 * dx, .69 * dy);
                box(x + .32 * dx, y + .63 * dy, .36 * dx, .21 * dy);
            }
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

        private static int CleanGeneratedMacro(string path, int representation = 6)
        {
            var document = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
            using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                document.Load(reader);
            var root = document.DocumentElement;
            if (root == null || root.Name != "EplanPxfRoot" || root.GetAttribute("Type") != "WindowMacro")
                throw new InvalidDataException("EPLAN did not write a window macro XML document.");
            var variants = root.SelectNodes(".//*[@MacroFuncType]").Cast<XmlElement>().ToArray();
            string type = representation.ToString(CultureInfo.InvariantCulture);
            if (variants.Length == 0 || variants.Any(element => element.GetAttribute("MacroFuncType") != type))
                throw new InvalidDataException("Native window macro does not exclusively declare RT=" + type + ".");
            foreach (XmlElement element in root.SelectNodes("self::*|.//*"))
            {
                if (element.HasAttribute("SourceProject")) element.SetAttribute("SourceProject", "");
                if (element.HasAttribute("Source")) element.SetAttribute("Source", "");
            }
            // These temporary project and page property branches can carry source names, paths, and operator IDs.
            string metadata = ".//MacroVariant/O14|.//MacroVariant/O4/P11|.//MacroVariant/O4/P49";
            if (representation == 6)
                metadata += "|.//MacroVariant/ESymLib";
            foreach (XmlNode node in root.SelectNodes(metadata).Cast<XmlNode>().ToArray())
                node.ParentNode.RemoveChild(node);
            var objects = root.SelectNodes(".//MacroVariant/O4/*").Cast<XmlElement>().ToArray();
            var graphics = objects.Where(element => element.Name == "O30" || element.Name == "O31" || element.Name == "O32").ToArray();
            int nativeHosts = representation == 1 ? 1 : 0;
            if (graphics.Length == 0 || objects.Length != graphics.Length + nativeHosts)
                throw new InvalidDataException("Unexpected objects in generated RT=" + type + " macro.");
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
