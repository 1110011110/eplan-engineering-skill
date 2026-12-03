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
                Action<double, double, double, double, short, double> rect = (rx, ry, rw, rh, col, lw) =>
                {
                    var pts = new[] { new PointD(rx, ry), new PointD(rx + rw, ry), new PointD(rx + rw, ry + rh), new PointD(rx, ry + rh) };
                    for (int k = 0; k < 4; k++)
                        entities.Add(new EplanApiToolkit.DxfEntity { Type = "LINE", Points = new[] { pts[k], pts[(k + 1) % 4] }, LineWidth = lw, ColorId = col });
                };
                Action<double, double, double, double, short, double> seg = (x1, y1, x2, y2, col, lw) =>
                    entities.Add(new EplanApiToolkit.DxfEntity { Type = "LINE", Points = new[] { new PointD(x1, y1), new PointD(x2, y2) }, LineWidth = lw, ColorId = col });
                Action<double, double, double, short, double> circ = (cx, cy, r, col, lw) =>
                    entities.Add(new EplanApiToolkit.DxfEntity { Type = "CIRCLE", Points = new[] { new PointD(cx, cy) }, Radius = r, LineWidth = lw, ColorId = col });
                Action<string, double, double, double, short> txt = (s, tx, ty, th, col) =>
                {
                    if (!String.IsNullOrWhiteSpace(s))
                        entities.Add(new EplanApiToolkit.DxfEntity { Type = "TEXT", Text = s, TextHeight = th, Points = new[] { new PointD(tx, ty) }, LineWidth = .18, ColorId = col });
                };

                // Crisp industrial switch chassis inset bezel + top/bottom DIN mounting slots
                rect(.035 * w, .02 * h, .93 * w, .96 * h, 7, .18);
                rect(.43 * w, .955 * h, .14 * w, .022 * h, 7, .18);
                rect(.43 * w, .023 * h, .14 * w, .022 * h, 7, .18);

                // Top industrial nameplate header band (crisp blue brand/model styling)
                rect(.08 * w, .82 * h, .84 * w, .115 * h, 5, .18);
                seg(.08 * w, .878 * h, .92 * w, .878 * h, 7, .18);
                double labelH = Math.Min(2.4, Math.Min(.042 * h, (.80 * w) / Math.Max(8, Label.Length + 2)));
                txt(Label, .11 * w, .892 * h, labelH, 5);
                txt("INDUSTRIAL ETHERNET SWITCH", .11 * w, .838 * h, Math.Min(1.55, labelH * .72), 7);

                // Status LED strip (L1 / L2 / F) — exact 3 indicator circles
                for (int i = 0; i < 3; i++)
                    circ(w * (.15 + .10 * i), h * .775, Math.Min(1.05, Math.Min(w * .022, h * .022)), 5, .18);
                txt("L   LINK   ACT", .44 * w, .765 * h, Math.Min(1.6, h * .018), 7);

                if (Category == "switch")
                {
                    // Center industrial chassis ribs and port-bank divider
                    rect(.33 * w, .24 * h, .34 * w, .49 * h, 7, .18);
                    seg(.50 * w, .24 * h, .50 * w, .73 * h, 7, .18);
                    for (int vent = 0; vent < 9; vent++)
                        rect(.36 * w, (.29 + .042 * vent) * h, .11 * w, .012 * h, 7, .18);
                    for (int vent = 0; vent < 9; vent++)
                        rect(.53 * w, (.29 + .042 * vent) * h, .11 * w, .012 * h, 7, .18);
                }

                int rows = (PortCount + 1) / 2;
                double pitch = h * (IncludeX80 ? .49 : .63) / rows;
                double socketWidth = Math.Min(13.5, w * .28), socketHeight = Math.Min(11.5, pitch * .74);
                foreach (var anchor in SwitchPortAnchors)
                {
                    bool isLeft = anchor.side == "left";
                    double x = isLeft ? anchor.x : anchor.x - socketWidth;
                    double y = anchor.y - socketHeight / 2;
                    // Stepped metallic RJ45 outer shield + inner cavity + latch cutout + port LED square
                    rect(x, y, socketWidth, socketHeight, 7, .18);
                    rect(x + socketWidth * .10, y + socketHeight * .10, socketWidth * .80, socketHeight * .80, 7, .18);
                    rect(x + socketWidth * .28, y + socketHeight * .68, socketWidth * .44, socketHeight * .26, 7, .18);
                    double ledX = isLeft ? x + socketWidth * .72 : x + socketWidth * .12;
                    rect(ledX, y + socketHeight * .74, socketWidth * .16, socketHeight * .16, 5, .18);
                    if (Category == "switch")
                    {
                        for (int contact = 0; contact < 8; contact++)
                        {
                            double cx = x + (.16 + .095 * contact) * socketWidth;
                            seg(cx, y + .16 * socketHeight, cx, y + .38 * socketHeight, 7, .18);
                        }
                    }
                    double textX = Category == "switch" ? (isLeft ? x + socketWidth + 1.4 : x - 6.8) : x + 1.2;
                    txt(anchor.port, textX, anchor.y - 1.0, Math.Min(2.0, socketHeight * .22), 5);
                }
                if (IncludeX80)
                {
                    double left = w * .26, cell = w * .16, height = h * .115;
                    rect(left - 1.5, 0, 3 * cell + 3.0, height + 2.5, 7, .18);
                    string[] terminals = { EarthTerminalLabel, "M", "L+" };
                    for (int i = 0; i < terminals.Length; i++)
                    {
                        double x = left + i * cell;
                        rect(x, 0, cell, height, 7, .18);
                        double sr = Math.Min(1.2, cell * .16);
                        rect(x + cell / 2 - sr, height * .30 - sr, 2 * sr, 2 * sr, 7, .18);
                        seg(x + cell / 2 - sr, height * .30, x + cell / 2 + sr, height * .30, 7, .18);
                        txt(terminals[i], x + cell * .22, height * .62, Math.Min(1.8, height * .26), 5);
                    }
                    txt(PowerConnectorLabel, left + 1.0, h * .165, Math.Min(2.0, h * .022), 5);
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
                    // Authentic industrial MCB/MCCB front silhouette: recessed terminal cages, slotted screws, phase dividers, raised toggle & trip indicator
                    line(.02, .22, .98, .22);
                    line(.02, .78, .98, .78);
                    line(.02, .29, .98, .29);
                    line(.02, .71, .98, .71);
                    double pitch = 1.0 / geometry.Poles;
                    for (int pole = 0; pole < geometry.Poles; pole++)
                    {
                        double leftP = pole * pitch;
                        double center = (pole + .5) * pitch;
                        if (pole != 0) line(leftP, .02, leftP, .98);
                        // Top & bottom terminal cages with slotted screw heads
                        box(leftP + pitch * .16, .04, pitch * .68, .16);
                        box(leftP + pitch * .16, .80, pitch * .68, .16);
                        double sr = Math.Min(.11, pitch * .18 * w / Math.Min(w, h));
                        hole(center, .12, sr);
                        hole(center, .88, sr);
                        line(center - pitch * .12, .12, center + pitch * .12, .12);
                        line(center - pitch * .12, .88, center + pitch * .12, .88);
                        // Trip window + DIN clip outline + recessed toggle pocket
                        box(leftP + pitch * .22, .62, pitch * .56, .06);
                        box(leftP + pitch * .14, .34, pitch * .72, .24);
                        box(leftP + pitch * .20, .43, pitch * .60, .10);
                    }
                    // Ganged multi-pole handle tie bar across all poles
                    if (geometry.Poles > 1)
                        box(.08, .45, .84, .06);
                    break;
                case "psu":
                    // Industrial DIN PSU (NDR/EDR style): recessed upper/lower terminal cages, dense louver grilles, LED & V-ADJ trimpot
                    box(.04, .04, .92, .18);
                    box(.04, .78, .92, .18);
                    line(.04, .22, .96, .22);
                    line(.04, .78, .96, .78);
                    for (int i = 0; i < 5; i++)
                    {
                        double sx = .14 + i * .18;
                        if (i > 0) line(sx - .09, .04, sx - .09, .22);
                        hole(sx, .13, .055);
                    }
                    for (int i = 0; i < 4; i++)
                    {
                        double sx = .18 + i * .21;
                        if (i > 0) line(sx - .105, .78, sx - .105, .96);
                        hole(sx, .87, .055);
                    }
                    // Upper & lower dense metallic louver grilles
                    for (int i = 0; i < 9; i++) line(.10, .28 + i * .032, .90, .28 + i * .032);
                    for (int i = 0; i < 5; i++) line(.10, .61 + i * .028, .62, .61 + i * .028);
                    // Nameplate bezel, DC-OK LED, V-ADJ trimpot
                    box(.66, .59, .26, .15);
                    hole(.74, .67, .035);
                    hole(.85, .67, .050);
                    line(.82, .67, .88, .67);
                    break;
                case "plc":
                    // Industrial PLC/IO front silhouette: top/bottom screw-terminal flaps, status LED column, recessed PROFINET RJ45 bay
                    box(.04, .76, .92, .20);
                    box(.04, .04, .92, .20);
                    int pins = Math.Max(6, Math.Min(12, geometry.PortCount * 3));
                    for (int i = 0; i < pins; i++)
                    {
                        double px = .08 + (i + .5) * (.84 / pins);
                        hole(px, .86, .016);
                        hole(px, .14, .016);
                    }
                    box(.06, .28, .88, .44);
                    // Left vertical LED status array (RUN/STOP/ERROR/MAINT)
                    box(.10, .34, .18, .32);
                    for (int i = 0; i < 4; i++)
                    {
                        box(.13, .37 + i * .072, .05, .038);
                        line(.20, .39 + i * .072, .26, .39 + i * .072);
                    }
                    // Center display/model plate + right dual RJ45 / port bays
                    box(.32, .52, .56, .14);
                    AddMacroPortGrid(box, Math.Max(2, Math.Min(4, geometry.PortCount)), .34, .31, .52, .18);
                    break;
                case "switch":
                    // Industrial DIN Ethernet switch front silhouette: nameplate, status LEDs, dual RJ45 columns, bottom X80 plug
                    box(.06, .82, .88, .13);
                    for (int i = 0; i < 4; i++) hole(.16 + i * .16, .76, .025);
                    box(.08, .22, .84, .50);
                    AddMacroPortGrid(box, geometry.PortCount, .11, .25, .78, .44);
                    box(.22, .04, .56, .13);
                    for (int i = 0; i < 3; i++) hole(.32 + i * .18, .105, .035);
                    break;
                case "servo":
                case "vfd":
                    // Tall industrial servo/VFD drive: heatsink louver stack, 5-digit LED & keypad, CN1..CN4 connectors, bottom power terminals
                    box(.05, .86, .90, .11);
                    for (int i = 0; i < 5; i++) line(.09, .88 + i * .018, .91, .88 + i * .018);
                    // LED display bezel + 4 keypad buttons
                    box(.08, .66, .84, .16);
                    box(.14, .72, .72, .07);
                    for (int i = 0; i < 4; i++) box(.15 + i * .18, .675, .12, .03);
                    // Middle: left cooling louvers + right vertical CN connector stack
                    for (int i = 0; i < 10; i++) line(.08, .26 + i * .036, .48, .26 + i * .036);
                    if (geometry.Category == "servo")
                    {
                        box(.54, .47, .36, .15);
                        box(.59, .50, .26, .09);
                        box(.54, .32, .36, .12);
                        box(.54, .22, .36, .08);
                        hole(.72, .26, .028);
                    }
                    else
                    {
                        box(.54, .44, .36, .18);
                        hole(.72, .53, .085);
                        hole(.72, .53, .042);
                        box(.54, .24, .36, .16);
                        for (int i = 0; i < 4; i++) hole(.60 + i * .08, .32, .018);
                    }
                    // Bottom power terminal cage with screw array
                    box(.05, .03, .90, .16);
                    for (int i = 0; i < 6; i++)
                    {
                        double tx = .12 + i * .152;
                        if (i > 0) line(tx - .076, .03, tx - .076, .19);
                        hole(tx, .11, .035);
                    }
                    break;
                case "relay":
                    // Plug-in DIN relay / safety relay: upper & lower stepped screw decks, transparent cube housing, test lever & LED
                    box(.04, .03, .92, .19);
                    box(.04, .78, .92, .19);
                    int rPins = Math.Max(3, Math.Min(6, (int)Math.Round(w / 6.0)));
                    for (int i = 0; i < rPins; i++)
                    {
                        double rx = .12 + (i + .5) * (.76 / rPins);
                        hole(rx, .125, .045);
                        hole(rx, .875, .045);
                    }
                    box(.10, .25, .80, .50);
                    box(.18, .33, .64, .34);
                    // Side retaining clip ears + center test button/LED
                    line(.04, .42, .10, .42); line(.04, .58, .10, .58);
                    line(.90, .42, .96, .42); line(.90, .58, .96, .58);
                    box(.34, .54, .32, .09);
                    hole(.50, .43, .045);
                    break;
                case "terminal":
                    box(.14, .05, .72, .90);
                    box(.20, .09, .60, .18);
                    box(.20, .73, .60, .18);
                    hole(.5, .18, .11);
                    hole(.5, .82, .11);
                    box(.22, .42, .56, .16);
                    line(.20, .34, .80, .34);
                    line(.20, .66, .80, .66);
                    break;
                case "terminal-strip":
                    // Modular DIN terminal strip with end clamps, individual slice walls, upper/lower funnel entries, and center jumper bar
                    line(.01, .35, .99, .35);
                    line(.01, .65, .99, .65);
                    for (int i = 0; i < geometry.PortCount; i++)
                    {
                        double span = 1.0 / geometry.PortCount;
                        double leftT = i * span;
                        double center = (i + .5) * span;
                        if (i > 0) line(leftT, .02, leftT, .98);
                        foreach (double y in new[] { .18, .82 })
                            hole(center, y, .24 * span * w / Math.Min(w, h));
                        box(leftT + .18 * span, .41, .64 * span, .18);
                    }
                    break;
                case "earth-bar":
                    // Copper PE busbar with end mounting brackets, beveled edges & uniform screw array
                    box(.01, .08, .04, .84);
                    box(.95, .08, .04, .84);
                    line(.05, .16, .95, .16);
                    line(.05, .84, .95, .84);
                    for (int i = 0; i < geometry.PortCount; i++)
                    {
                        double cx = .07 + (i + .5) * (.86 / geometry.PortCount);
                        hole(cx, .50, .22);
                    }
                    break;
                case "distribution":
                    // 4-pole Linergy distribution block with individual transparent bay outlines and stepped bus screws
                    box(.03, .03, .94, .94);
                    for (int pole = 0; pole < 4; pole++)
                    {
                        double px = .06 + pole * .225;
                        box(px, .06, .195, .88);
                        line(px + .097, .08, px + .097, .92);
                        for (int i = 0; i < 7; i++) hole(px + .097, .12 + i * .126, .042);
                    }
                    break;
                case "hmi":
                    box(.035, .05, .93, .90);
                    box(.075, .105, .85, .76);
                    box(.095, .13, .81, .71);
                    hole(.92, .05, .012);
                    break;
                case "socket":
                    box(.06, .06, .88, .88);
                    hole(.5, .52, .36);
                    hole(.5, .52, .30);
                    hole(.33, .52, .055);
                    hole(.67, .52, .055);
                    box(.44, .21, .12, .07);
                    box(.44, .76, .12, .07);
                    break;
                case "gateway":
                    box(.05, .05, .90, .18);
                    box(.05, .77, .90, .18);
                    box(.10, .54, .80, .20);
                    AddMacroPortGrid(box, 2, .12, .27, .76, .22);
                    for (int i = 0; i < 4; i++) hole(.20 + i * .20, .86, .032);
                    for (int i = 0; i < 4; i++) hole(.20 + i * .20, .14, .032);
                    break;
                default:
                    box(.06, .08, .88, .18);
                    box(.10, .34, .80, .44);
                    hole(.16, .17, .04);
                    hole(.84, .17, .04);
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
