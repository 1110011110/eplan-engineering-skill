using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.DataModel.MasterData;
using Eplan.EplApi.HEServices;
using EplanEngineering.Runtime;
using D = EplanEngineering.Runtime.EplanSchematicDsl;
using K = EplanEngineering.Runtime.EplanApiToolkit;
using G = Eplan.EplApi.DataModel.Graphics;

// Six coordinated native pages for the fictitious LINE01 station. All distances are in mm.
public static class R05FullReferenceBuilder
{
    const string Cabinet = "=LINE01+c01-", Field = "=LINE01+f01-";
    static PointD P(double x, double y) { return new PointD(x, y); }

    const string Frame = "STANDARD_IEC_A4_LANDSCAPE", Feed = "PXC.3031212", Neutral = "PXC.3031225", Earth = "PXC.3031238";
    public static void Build(Project project, string args)
    {
        if (String.IsNullOrWhiteSpace(args)) throw new ArgumentException("Pass the prepared reference-assets directory.");
        string assets = Path.GetFullPath(args);
        if (project.Pages.Length != 0) throw new InvalidOperationException("Choose a fresh empty-page seed for the six-page drawing.");
        string spec = Path.Combine(Directory.GetParent(assets).FullName, "project-spec.r05-reference.json");
        // The 17-page reference supplies article metadata. Only the actual six-page panel selects RT=6 views.
        var json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
        var catalogue = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(spec));
        string articleInput = Path.GetTempFileName();
        try {
            File.WriteAllText(articleInput, json.Serialize(new { devices = catalogue["devices"] }));
            EplanProjectCli.HydrateProjectArticles(project, articleInput, macroDirectory: assets);
        }
        finally { File.Delete(articleInput); }
        Stock(project, Feed, 5.2, 48.5, 36.5); Stock(project, Neutral, 5.2, 48.5, 36.5);
        Stock(project, Earth, 5.2, 48.5, 36.5); Stock(project, "SE.LC1D09BD", 45, 77, 93);
        Stock(project, "SE.GV2ME07", 45, 89, 78.2); Stock(project, PatchArticle); Stock(project, "SE.XB2BA42C");
        Stock(project, "SIE.1LE1043-0DB33-4AA4"); // Field motor has no panel placement.
        var cores = new K.CableCoreMap();
        BeginCableCrossings();
        var inlet = Sheet(project, "10", "三相五线进线与总开关");
        var power = Sheet(project, "20", "控制电源与直流分配");
        var motor = Sheet(project, "50", "输送电机直接启动与保护");
        var network = Sheet(project, "105", "控制网络与现场站接口");
        var io = Sheet(project, "150", "操作输入与中间继电器输出");
        var panel = D.CreatePage(project, "LINE01", "c01", "800", "主控柜安装板与设备清单",
            DocumentTypeManager.DocumentType.PanelLayout, Frame);
        Incoming(inlet, cores); Power(power); Motor(motor, cores);
        InputsOutputs(io, cores); Network(network, io, assets, cores);
        var sheets = new[] { inlet, power, motor, network, io };
        K.ApplyLocationPrefixToVisibleNames(sheets);
        var parts = sheets.SelectMany(p => p.Functions).Where(f => f.IsValid && f.IsPlaced &&
            (f.IsMainFunction || f is Terminal) && f.Name.StartsWith(Cabinet, StringComparison.Ordinal) &&
            !(f is Cable || f is TerminalStrip || f is ConnectionDefinitionPoint) &&
            (f.ArticleReferences.Length > 0 || !f.Properties.FUNC_ARTICLE_PARTNR[1].IsEmpty));
        Panel(panel, assets, parts.ToArray());
        new Generate().Connections(project, true);
        FinishCableCrossings(project);
        K.NormalizeWireLabelsAndColors(project, cores);
    }

    static Page Sheet(Project project, string number, string title)
    { return D.CreatePage(project, "LINE01", "c01", number, title, frame: Frame); }
    static string PropStr(PropertyValue v) { return v == null || v.IsEmpty ? "" : v.ToString(); }
    static double PropNum(PropertyValue v) { return v == null || v.IsEmpty ? 0 : v.ToDouble(); }
    static void AttachPart(Function f, string part, string variant = "1")
    {
        try { f.AddArticleReference(part, variant, 1); }
        catch (CannotAddArticleException)
        {
            f.Properties.FUNC_ARTICLE_PARTNR[1] = part;
            f.Properties.FUNC_ARTICLE_VARIANT[1] = variant;
            f.Properties.FUNC_ARTICLE_COUNT[1] = 1;
        }
        var terminal = f as Terminal;
        if (terminal == null || (part != Feed && part != Neutral)) return;
        // ST 2,5 has two wire connections and two saddle-jumper positions. X2_NB alone
        // starts as generic 100/5/0 and cannot cover the installed 3031212 template (100/6/1).
        short id = (short)(part == Feed ? 1 : 2);
        terminal.FunctionDefinition = new FunctionDefinition(f.Page.Project,
            Eplan.EplApi.Base.Enums.FunctionCategory.Terminal, 6, id);
        if (part == Neutral)
            foreach (var pin in terminal.Pins) pin.PinPotential = Eplan.EplApi.Base.Enums.PinPotentialType.N;
    }
    static void Stock(Project project, string part, double w = 0, double h = 0, double depth = 0)
    {
        var article = EplanProjectCli.GetOrCreateProjectArticle(project, part, "1");
        if (w > 0) { article.Properties.ARTICLE_WIDTH = w; article.Properties.ARTICLE_HEIGHT = h; article.Properties.ARTICLE_DEPTH = depth; }
        if (String.IsNullOrWhiteSpace(PropStr(article.Properties.ARTICLE_ORDERNR))) article.Properties.ARTICLE_ORDERNR = part.Substring(part.IndexOf('.') + 1);
        if (String.IsNullOrWhiteSpace(PropStr(article.Properties.ARTICLE_TYPENR)))
            article.Properties.ARTICLE_TYPENR = part == Feed ? "ST 2,5" : part == Neutral ? "ST 2,5 BU" :
                part == Earth ? "ST 2,5-PE" : part.Substring(part.IndexOf('.') + 1);
    }

    // Display just one DT on a strip/cable. Each terminal still owns its core number and article.
    static void SingleTag(Function f, PointD offset)
    {
        f.SwitchLocalPropertyPlacements(true);
        foreach (var old in f.PropertyPlacements.ToArray()) if (old.IsValid) old.Remove();
        var text = new G.PropertyPlacement(); text.Create(f, new AnyPropertyId { AsInt = 20010 });
        text.IsDocked = false; text.Location = offset; text.Height = 1.7;
        text.Justification = G.TextBase.JustificationType.MiddleRight; text.IsVisible = true;
    }
    static void LabelAt(SymbolReference item, AnyPropertyId property, PointD offset, double height,
        G.TextBase.JustificationType align = G.TextBase.JustificationType.TopLeft)
    {
        var label = new G.PropertyPlacement();
        label.Create(item, property); label.IsDocked = false; label.Location = offset;
        label.Height = height; label.Justification = align; label.IsVisible = true;
    }
    static void Strip(Page page, string tag, IEnumerable<Terminal> terminals)
    {
        var first = terminals.OrderBy(t => t.Location.X).First();
        foreach (var terminal in terminals) {
            terminal.SwitchLocalPropertyPlacements(true);
            foreach (var label in terminal.PropertyPlacements.ToArray()) if (label.IsValid) label.Remove();
            LabelAt(terminal, Properties.Function.FUNC_PINORTERMINALNUMBER, P(1.4, 1.7), 1.5);
        }
        var strip = D.AddTerminalStrip(page, tag, P(first.Location.X - 3, first.Location.Y));
        strip.VisibleName = tag.Substring(tag.IndexOf('+')); SingleTag(strip, P(-1, 0));
    }
    static void FieldBox(Page page, PointD lower, PointD upper, string caption)
    {
        var box = D.AddLocationBox(page, "LINE01", "f01", lower, upper, caption); box.VisibleName = "+f01";
        box.SwitchLocalPropertyPlacements(true);
        foreach (var old in box.PropertyPlacements.ToArray()) if (old.IsValid) old.Remove();
        LabelAt(box, new AnyPropertyId { AsInt = 20010 }, P(3,-1.5), 1.8);
        var border = box.GetGraphics() as G.GraphicalPlacement;
        if (border == null) K.DashedRectC(page, lower, upper, 4, .18);
        else { var pen = border.Pen; pen.StyleId = 1; pen.ColorId = 4; border.Pen = pen; }
    }
    static void Wire(Page page, string name, PointD at, bool horizontal)
    {
        var point = D.AddWireNumber(page, name, at);
        var text = point.PropertyPlacements.Single(t => t.IsVisible && t.DisplayedProperty.AsInt == 31011);
        text.Location = horizontal ? P(0, 1) : P(-1, 0);
        text.Justification = horizontal ? G.TextBase.JustificationType.BottomCenter : G.TextBase.JustificationType.MiddleRight;
    }

    // Project-owned specification items for the example BOM; their manufacturer/order number stays unassigned.
    static void SpecificationPart(Function f, string number, string type)
    {
        var article = EplanProjectCli.GetOrCreateProjectArticle(f.Page.Project, number, "1");
        article.Properties.ARTICLE_TYPENR = type;
        AttachPart(f, number);
    }

    static void Incoming(Page page, K.CableCoreMap cores)
    {
        var nets = new[] { "1L1", "1L2", "1L3", "N", "PE" };
        var pins = new[] { "L1", "L2", "L3", "N", "PE" };
        var colors = new[] { "BN", "BK", "GY", "BU", "GNYE" };
        var breaker = D.AddBreaker(page, Cabinet + "10QF1", P(156,154), 3, "SE.A9F74316", "总进线 3P / C16");
        // Activate the local arrangement once. Reactivating for each label restores the FA3 defaults.
        breaker.VisibleName = "+c01-10QF1";
        breaker.SwitchLocalPropertyPlacements(true);
        foreach (var old in breaker.PropertyPlacements.ToArray())
            if (old.IsValid) old.Remove();
        AnyPropertyId part = Properties.Function.FUNC_ARTICLE_PARTNR; part.Index = 1;
        var labels = new AnyPropertyId[] { new AnyPropertyId { AsInt = 20010 }, Properties.Function.FUNC_TEXT, part };
        for (int i = 0; i < labels.Length; i++)
            LabelAt(breaker, labels[i], P(-12, 6 - 3.5 * i), 1.6, G.TextBase.JustificationType.TopRight);
        var allPins = breaker.Pins;
        for (short i = 0; i < allPins.Length; i++) {
            var pin = allPins[i]; bool above = pin.Direction == PinBase.Directions.Up;
            var property = new AnyPropertyId { AsInt = 20022, Index = (short)(i + 1) };
            LabelAt(breaker, property, P(pin.Location.X - 1, pin.Location.Y + (above ? .5 : -.5)), 1.5,
                above ? G.TextBase.JustificationType.BottomRight : G.TextBase.JustificationType.TopRight);
        }
        var up = Enumerable.Range(0, allPins.Length).Where(i => allPins[i].Direction == PinBase.Directions.Up).OrderBy(i => allPins[i].Location.X).ToArray();
        var down = Enumerable.Range(0, allPins.Length).Where(i => allPins[i].Direction == PinBase.Directions.Down).OrderBy(i => allPins[i].Location.X).ToArray();
        if (up.Length != 3 || down.Length != 3) throw new InvalidDataException("Verify FA3 variant and pole axes.");
        var xs = up.Select(i => breaker.Location.X + allPins[i].Location.X).Concat(new[] { 200.0, 224.0 }).ToArray();
        var supply = D.AddDeviceBox(page, Field + "10X1", P(xs[0]-8,228), P(xs[4]+12,252), "上游配电接口");
        SpecificationPart(supply, "R05.INTERFACE-3P-N-PE", "上游五极配电接口 L1/L2/L3/N/PE");
        supply.VisibleName = "+f01-10X1";
        supply.SwitchLocalPropertyPlacements(true);
        foreach (var label in supply.PropertyPlacements.ToArray()) if (label.IsValid) label.Remove();
        LabelAt(supply, new AnyPropertyId { AsInt=20010 }, P(xs[0]-5-supply.Location.X,249-supply.Location.Y), 1.8);
        LabelAt(supply, Properties.Function.FUNC_TEXT, P(xs[0]-5-supply.Location.X,244-supply.Location.Y), 1.7);
        var terminals = new List<Terminal>(); string strip = Cabinet + "10XT1";
        for (int i = 0; i < nets.Length; i++)
        {
            // The five supply pins belong to the actual upstream interface; EPLAN autoconnects on their axes.
            var source = AuxPin(page, Field+"10X1", "DCP", 2, pins[i], P(xs[i],228));
            source.SwitchLocalPropertyPlacements(true);
            foreach (var label in source.PropertyPlacements.ToArray()) if (label.IsValid) label.Remove();
            LabelAt(source, new AnyPropertyId { AsInt=20022, Index=1 }, P(0,2.5), 1.7, G.TextBase.JustificationType.BottomCenter);
            var t = D.AddTerminal(page, strip, pins[i], P(xs[i],184),
                i == 4 ? D.TerminalKind.ProtectiveEarth : D.TerminalKind.FeedThrough);
            t.Location = P(t.Location.X-t.Pins[0].Location.X, t.Location.Y);
            AttachPart(t, i == 4 ? Earth : i == 3 ? Neutral : Feed, "1");
            if (i == 3) foreach (var pin in t.Pins.Take(2)) pin.PinPotential = Eplan.EplApi.Base.Enums.PinPotentialType.N;
            terminals.Add(t);
            if (i < 3)
            {
                if (Math.Abs(allPins[up[i]].Location.X - allPins[down[i]].Location.X) > .001) throw new InvalidDataException("Unaligned phase poles.");
                breaker.Properties.FUNC_CONNECTIONDESIGNATION[up[i]+1] = (2*i+1).ToString();
                breaker.Properties.FUNC_CONNECTIONDESIGNATION[down[i]+1] = (2*i+2).ToString();
            }
            double y = 68 + 13*i;
            D.AddCorner(page, P(xs[i],y), true, true); Wire(page, nets[i], P(276,y), true);
            D.AddInterruptionRight(page, nets[i], P(320,y), i == 0 || i == 4);
        }
        Strip(page, strip, terminals);
        const string cableType = "5G2.5", cableLength = "4";
        var cable = D.AddCableDefinition(page, Cabinet+"10W1", P(xs[0]-5,208), P(xs[4]+5,208), true,
            cableType, cableLength, xs.Length, cableType + " / " + cableLength + " m");
        SpecificationPart(cable, "R05.CABLE-5G2.5-4M", "5G2.5 / 4 m");
        cable.VisibleName = "+c01-10W1"; SingleTag(cable, P(-4,4));
        LabelAt(cable, Properties.Function.FUNC_TEXT, P(-4,-.3), 1.6, G.TextBase.JustificationType.TopRight);
        for (int i = 0; i < xs.Length; i++)
            BindCableCrossing(page, cable, P(xs[i],208), colors[i], cores);
        D.AddWarningBox(page, P(85,78), P(148,115), "进线侧带电\n\n检修前隔离上游电源并验电", 2.1);
    }

    static void Power(Page page)
    {
        string[] loads = { "集中 I/O", "交换机", "接触器线圈", "备用" };
        var branches = loads.Select((load, i) => new D.PowerCombBranch { Number = i+1,
            ReturnTerminal = (i+1).ToString(), PositiveTerminal = (i+5).ToString(),
            Destination = load, Spare = i == 3 }).ToArray();
        var c = new D.Power24VCombConfig { BottomLeft = P(40,56), TopRight = P(402,268),
            AcBreakerTag = Cabinet+"20QF1", SupplyTag = Cabinet+"20PS1", DcBreakerTag = Cabinet+"20QF2",
            StripTag = Cabinet+"20XT1", AcBreakerPart = "SE.A9F74206", SupplyPart = "MWP.NDR-120-24",
            DcBreakerPart = "SE.A9F74106", AcNetworks = new[] { "1L1","N" }, AcSupplyPins = new[] { "L","N" },
            EarthNetwork = "PE", EarthPin = "PE", ReturnPin = "-V", PositivePin = "+V", Branches = branches,
            PinEvidence = "NDR-120-24: L/N/FG, -V/+V", Note = "左 0 V / 右 +24 V" };
        var comb = D.AddPower24VComb(page, c);
        // Each physical jumper is a distinct EPLAN connection. Print the bus name once at the feed.
        double busY = comb.Terminals[0].Location.Y + 3 * c.GridMm;
        foreach (var rail in new[] { "0V01", "24V01" }) {
            var xs = comb.Ports.Where(p => p.Key.StartsWith(rail, StringComparison.Ordinal))
                               .Select(p => p.Value.X).OrderBy(x => x).ToArray();
            for (int i = 1; i < xs.Length; ++i)
                D.AddWireNumber(page, rail, P((xs[i-1]+xs[i])/2, busY), visible:false);
        }
        foreach (var breaker in comb.Functions.Where(f => f.Name == c.AcBreakerTag || f.Name == c.DcBreakerTag)) {
            // FA1/FA2 already print the native pin legend in this IEC variant.
            foreach (var pinLabel in breaker.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray())
                pinLabel.Remove();
            D.ArrangeLeftLabels(breaker, -12, breaker.Name == c.DcBreakerTag ? 7 : 4);
        }
        foreach (var port in comb.Functions.Where(f => f.SymbolVariant.SymbolName == "DCP")) {
            port.SwitchLocalPropertyPlacements(true);
            foreach (var old in port.PropertyPlacements.ToArray()) if (old.IsValid) old.Remove();
            bool ac = port.Pins[0].Direction == PinBase.Directions.Up;
            LabelAt(port, new AnyPropertyId { AsInt = 20022, Index = 1 }, P(1.8, ac ? -1.7 : 2.6), 1.55);
        }
        foreach (var terminal in comb.Terminals) AttachPart(terminal, Feed, "1");
        Strip(page, c.StripTag, comb.Terminals);
    }

    static void Motor(Page page, K.CableCoreMap cores)
    {
        var c = new D.MotorStarterColumnConfig { Origin = P(207,249), BreakerTag = Cabinet+"50QF1",
            ContactorTag = Cabinet+"50KM1", StripTag = Cabinet+"50XT1", CableTag = Cabinet+"50W1", MotorTag = Field+"50M1",
            Incoming = new[] { "1L1","1L2","1L3","PE" }, CoilCommand = "MOTOR_RUN", CoilReturn = "0V0103",
            BreakerPart = "SE.GV2ME07", ContactorPart = "SE.LC1D09BD", MotorPart = "SIE.1LE1043-0DB33-4AA4",
            BreakerPins = new[] { "1/L1","2/T1","3/L2","4/T2","5/L3","6/T3" },
            MainContactPins = new[] { "1/L1","2/T1","3/L2","4/T2","5/L3","6/T3" },
            Terminals = new[] { "1","2","3","PE" }, Cores = new[] { "1","2","3","GNYE" },
            CableType = "4G1.5", CableLength = "8", CoreMap = cores, MotorDescription = "输送电机 / 0.75 kW / 400 V Δ",
            ProtectionDescription = "GV2ME07 / 1.6–2.5 A，按铭牌整定", PinEvidence = "GV2ME07 / LC1D09BD / M3_1" };
        FieldBox(page, P(119,75), P(261,129), "输送段");
        var run = D.AddMotorStarterColumn(page, c);
        foreach (var terminal in run.Terminals) AttachPart(terminal, terminal.Name.EndsWith(":PE") ? Earth : Feed, "1");
        Strip(page, c.StripTag, run.Terminals);
        // Keep the three native cross references on separate rows without moving their conductor axes.
        for (int i = 0; i < 3; i++) {
            var endpoint = run.Ports["L" + (i+1)];
            var arrow = run.Interruptions.Single(f => Math.Abs(f.Location.X-endpoint.X)<.001 && Math.Abs(f.Location.Y-endpoint.Y)<.001);
            arrow.Location = P(arrow.Location.X, c.Origin.Y + 8 * (1-i));
        }
        foreach (var device in run.Functions) MotorLabels(device);
        var cable = run.Cables.Single(); cable.VisibleName = "+c01-50W1";
        SpecificationPart(cable, "R05.CABLE-4G1.5-8M", "4G1.5 / 8 m");
        SingleTag(cable, P(-20, 2));
        var strands = page.AllPlacements.OfType<StrandConnector>().ToArray();
        foreach (var strand in strands) {
            strand.SwitchLocalPropertyPlacements(true);
            foreach (var label in strand.PropertyPlacements.ToArray()) if (label.IsValid) label.Remove();
        }
        // Use the very same X lanes and approved core identifiers as the four native strand connections.
        double top = strands.Max(s => s.Location.Y);
        double[] lanes = strands.Where(s => Math.Abs(s.Location.Y-top)<.001).Select(s => s.Location.X).OrderBy(x => x).ToArray();
        var crossing = P((lanes[1]+lanes[2])/2, cable.Location.Y);
        // This CDP identifies the whole bundle. The four branch CDPs carry their individual core numbers.
        BindCableCrossing(page, cable, crossing, null, cores);
        for (int i = 0; i < run.Terminals.Count; i++) {
            double x = run.Ports["terminal." + c.Terminals[i]].X;
            var strand = strands.Single(s => Math.Abs(s.Location.Y-top)<.001 && Math.Abs(s.Location.X-x)<.001);
            strand.Properties.STRANDCONNECTOR_DESCRIPTION = c.Cores[i];
            D.AddZoneLabel(page, c.Cores[i], P(x+1.4,top+4), 1.55);
        }
    }

    static void MotorLabels(Function f)
    {
        string tag = f.Name; f.VisibleName = tag.Substring(tag.IndexOf('+'));
        if (f.Name != tag) f.Name = tag;
        f.SwitchLocalPropertyPlacements(true);
        foreach (var old in f.PropertyPlacements.ToArray()) if (old.IsValid) old.Remove();
        double left = f.Pins.Min(p => p.Location.X) - 12;
        LabelAt(f, new AnyPropertyId { AsInt = 20010 }, P(left,7), 1.8, G.TextBase.JustificationType.TopRight);
        LabelAt(f, Properties.Function.FUNC_TEXT, P(left,2.8), 1.55, G.TextBase.JustificationType.TopRight);
        if (f.IsMainFunction) {
            AnyPropertyId part = Properties.Function.FUNC_ARTICLE_PARTNR; part.Index = 1;
            LabelAt(f, part, P(left,-1.2), 1.55, G.TextBase.JustificationType.TopRight);
        }
        for (short i=0; i<f.Pins.Length; i++) {
            var pin = f.Pins[i]; bool above = pin.Direction == PinBase.Directions.Up;
            LabelAt(f, new AnyPropertyId { AsInt=20022, Index=(short)(i+1) },
                P(pin.Location.X-1,pin.Location.Y+(above ? 1.1 : -1.1)), 1.3,
                above ? G.TextBase.JustificationType.BottomRight : G.TextBase.JustificationType.TopRight);
        }
    }

    const string SwitchArticle = "SIE.6GK5008-0BA10-1AB2", PatchArticle = "SIE.6XV1870-4BH30";
    public sealed class SwitchAnchor { public string port, side; public double x, y; }
    public sealed class SwitchReport { public SwitchGeometry result; }
    public sealed class SwitchGeometry { public bool nativeReopenPassed, includeX80; public int representationType, variant; public double widthMm, heightMm; public SwitchAnchor[] switchPortAnchors; }
    static PointD NetPin(Function f) { return P(f.Location.X + f.Pins[0].Location.X, f.Location.Y + f.Pins[0].Location.Y); }
    [ThreadStatic] static List<Action<ConnectionDefinitionPoint[]>> pendingCrossings;
    static void BeginCableCrossings() { pendingCrossings = new List<Action<ConnectionDefinitionPoint[]>>(); }
    static void FinishCableCrossings(Project project)
    {
        var finder = new DMObjectsFinder(project);
        var all = finder.GetConnections(null).SelectMany(c => c.ConnectionDefPoints)
            .Concat(finder.GetFunctions(null).OfType<ConnectionDefinitionPoint>())
            .Concat(project.Pages.SelectMany(p => p.AllPlacements.OfType<ConnectionDefinitionPoint>()))
            .Where(p => p.IsValid && p.IsPlaced).GroupBy(p => p.ObjectIdentifier.ToString()).Select(g => g.First()).ToArray();
        foreach (var apply in pendingCrossings) apply(all);
        pendingCrossings = null;
    }
    static void BindCableCrossing(Page page, Cable cable, PointD at, string core, K.CableCoreMap cores)
    {
        // CABDL crossings are native CDPs. Bind them once all schematic wires have been generated.
        pendingCrossings.Add(all => {
            var points = all.Where(p => p.Page.Equals(page) && Math.Abs(p.Location.X-at.X) < .001 &&
                Math.Abs(p.Location.Y-at.Y) < .001).ToArray();
            if (points.Length != 1) throw new InvalidDataException("Expected one native CDP for " + cable.Name +
                " at " + at.X + "," + at.Y + ", found " + points.Length + "; page CDPs: " +
                String.Join(" ",all.Where(p => p.Page.Equals(page)).Select(p => p.Name + "@" + p.Location.X + "," + p.Location.Y)));
            var point = points[0];
            point.VisibleName = cable.VisibleName; point.Name = cable.Name; point.IsMainFunction = false;
            if (core != null) cores.Add(point,core);
            else {
                point.Properties.CONNECTION_DESIGNATION = cable.Name;
                point.SwitchLocalPropertyPlacements(true);
                foreach (var label in point.PropertyPlacements.ToArray()) if (label.IsValid) label.Remove();
            }
        });
    }
    static Function AuxPin(Page page, string tag, string symbol, int variant, string pin, PointD at)
    {
        var f = D.PlaceDevice(page, tag, "SPECIAL", symbol, variant, at, pins: new[] { pin }, main: false);
        f.Location = P(at.X - f.Pins[0].Location.X, at.Y - f.Pins[0].Location.Y);
        return f;
    }
    static Function NetPort(Page page, string tag, string pin, string ip, int variant, PointD at, bool overview, Function existing = null)
    {
        var f = existing ?? AuxPin(page, tag, "NWB1CPPO", variant, pin, at);
        f.ManualPlacementType = overview ? DocumentTypeManager.DocumentType.Overview : DocumentTypeManager.DocumentType.Circuit;
        f.VisibleName = ""; if (f.Name != tag) f.Name = tag;
        f.IsMainFunction = false; f.Properties.FUNC_CONNECTIONDESIGNATION[1] = pin;
        if (ip != null) f.Properties.FUNC_PLC_BUS_ADDRESS = ip;
        // The faceplate owns the P1/P5 captions. Only the station endpoints have an overview peer.
        f.SwitchLocalPropertyPlacements(true);
        foreach (var label in f.PropertyPlacements.ToArray()) if (label.IsValid) label.Remove();
        if (ip != null) LabelAt(f, new AnyPropertyId { AsInt = 20301 }, P(variant == 1 ? 6 : -6, 5), 1.5,
            variant == 1 ? G.TextBase.JustificationType.TopLeft : G.TextBase.JustificationType.TopRight);
        return f;
    }
    static void NetMacro(Page page, string path, bool vendor, PointD[] sockets, Function[] ports, Function[] power, string assets)
    {
        var project = page.Project; var origin = vendor ? P(188, 248) : P(174, 88); string tag = Cabinet + "105SW1";
        using (var m = new WindowMacro()) m.Open(path, project, WindowMacro.Enums.RepresentationType.MultiLine, vendor ? 5 : 0, false);
        var prior = new HashSet<string>(page.AllFirstLevelPlacements.Select(p => p.ObjectIdentifier.ToString()));
        var priorFunctions = new HashSet<string>(page.Functions.Select(p => p.ObjectIdentifier.ToString()));
        try
        {
            new Insert().WindowMacro(path, WindowMacro.Enums.RepresentationType.MultiLine, vendor ? 5 : 0, page,
                origin, Insert.MoveKind.Absolute, WindowMacro.Enums.NumerationMode.None);
            foreach (var group in page.AllFirstLevelPlacements.OfType<Eplan.EplApi.DataModel.Group>().Where(g => !prior.Contains(g.ObjectIdentifier.ToString())).ToArray()) group.DeepUnGroup();
            var added = page.Functions.Where(f => !priorFunctions.Contains(f.ObjectIdentifier.ToString()) && !(f is ConnectionDefinitionPoint)).ToArray();
            var host = added.Any(f => f.IsMainFunction) ? added.Single(f => f.IsMainFunction) : added.Single(f => f is BoxedDevice || f is PLC);
            host.Name = tag; host.VisibleName = "+c01-105SW1"; host.IsMainFunction = true;
            if (host.Name != tag) throw new InvalidDataException("XB008 identifying device tag changed.");
            var description = new MultiLangString();
            description.AddString(ISOCode.Language.L_zh_CN, "工业以太网交换机");
            description.AddString(ISOCode.Language.L_en_US, "工业以太网交换机");
            host.Properties.FUNC_TEXT = description;
            host.SwitchLocalPropertyPlacements(true);
            foreach (var label in host.PropertyPlacements.ToArray()) if (label.IsValid) label.Remove();
            LabelAt(host, new AnyPropertyId { AsInt = 20010 }, P(174-host.Location.X,256-host.Location.Y), 2.1);
            foreach (var a in host.ArticleReferences.Where(a => a.PartNr != SwitchArticle || a.VariantNr != "1").ToArray()) host.RemoveArticleReference(a);
            if (!host.ArticleReferences.Any(a => a.PartNr == SwitchArticle && a.VariantNr == "1")) AttachPart(host, SwitchArticle, "1");
            var children = added.Where(f => !f.Equals(host)).ToArray();
            foreach (var f in children) { if (f.Pins.Length != 1) throw new InvalidDataException("Unexpected XB008 child function."); f.Name = tag; }
            var names = new[] { "FE", "M", "L+" };
            if (vendor)
            {
                // Keep the vendor silkscreen legible at A4 scale, including the small raised plus in L+.
                foreach (var text in page.AllFirstLevelPlacements.OfType<G.Text>().Where(t => !prior.Contains(t.ObjectIdentifier.ToString()))) {
                    var caption = text.Contents.GetStringToDisplay(ISOCode.Language.L_en_US).Trim();
                    var p = text.Location;
                    if (caption == "XB008") text.Location = P(p.X,p.Y-1.6);
                    if (caption == "P1" || caption == "P5") text.Location = P(p.X,p.Y+3);
                    if (caption == "M" && p.X < 218) text.Location = P(p.X-4,p.Y+1.8);
                    if (caption == "+" && p.X < 218) text.Location = P(p.X+1,p.Y);
                }
                // R05 verifies XB008 MultiLine F at (188,248), including its X80 and RJ45 positions.
                for (int i = 0; i < 3; i++) power[i] = children.Single(f => f.Pins[0].Name == (i + 1).ToString() && f.Pins[0].Direction == PinBase.Directions.Down);
                var bounds = host.GetBoundingBox();
                if (bounds == null || bounds.Length < 2 || !new[] { P(198,222), P(223,222) }.All(p =>
                    bounds.Min(b => b.X) <= p.X && p.X <= bounds.Max(b => b.X) && bounds.Min(b => b.Y) <= p.Y && p.Y <= bounds.Max(b => b.Y)))
                    throw new InvalidDataException("Incompatible XB008 F body or handle.");
                sockets[0] = P(198,222); sockets[1] = P(223,222);
                for (int i = 0; i < 2; i++)
                {
                    string pin = i == 0 ? "P1" : "P5";
                    ports[i] = children.SingleOrDefault(f => f.SymbolVariant.SymbolName == "NWB1CPPO" && f.Pins[0].Name == pin);
                    if (ports[i] != null) { if (ports[i].Pins[0].Direction != (i == 0 ? PinBase.Directions.Left : PinBase.Directions.Right)) throw new InvalidDataException("Incompatible RJ45 direction."); sockets[i] = NetPin(ports[i]); }
                }
            }
            else
            {
                var report = new JavaScriptSerializer().Deserialize<SwitchReport>(File.ReadAllText(Path.Combine(assets, "xb008-anchors.json"))).result;
                if (!report.nativeReopenPassed || report.representationType != 1 || report.variant != 0 || !report.includeX80 ||
                    report.widthMm != 72 || report.heightMm != 160 || report.switchPortAnchors.Length != 8) throw new InvalidDataException("XB008 macro/anchor mismatch.");
                for (int i = 0; i < 2; i++)
                {
                    var a = report.switchPortAnchors.Single(p => p.port == (i == 0 ? "P1" : "P5") && p.side == (i == 0 ? "left" : "right"));
                    if (a.x != (i == 0 ? 0 : report.widthMm) || !(a.y > 0 && a.y < report.heightMm)) throw new InvalidDataException("Invalid RJ45 anchor.");
                    sockets[i] = P(origin.X + a.x, origin.Y + a.y);
                }
                for (int i = 0; i < 3; i++) power[i] = AuxPin(page, tag, "DCP", 2, names[i], P(origin.X + report.widthMm * (.26 + (i + .5) * .16), origin.Y));
            }
            D.AddZoneLabel(page, "SCALANCE XB008", P(199,256), 2.1);
        }
        catch
        {
            foreach (var p in page.AllFirstLevelPlacements.Where(p => !prior.Contains(p.ObjectIdentifier.ToString())).ToArray()) if (p.IsValid) p.Remove();
            throw;
        }
    }
    static void Network(Page page, Page ioPage, string assets, K.CableCoreMap cores)
    {
        var sockets = new PointD[2]; var ports = new Function[2]; var power = new Function[3]; bool loaded = false;
        var article = EplanProjectCli.GetOrCreateProjectArticle(page.Project, SwitchArticle, "1");
        foreach (string raw in new string[] { PropStr(article.Properties.ARTICLE_MACRO), PropStr(article.Properties.ARTICLE_GROUPSYMBOLMACRO) }.Where(s => !String.IsNullOrWhiteSpace(s)).Distinct())
        {
            try
            {
                string path = PathMap.SubstitutePath(raw);
                if (!Path.IsPathRooted(path)) path = Path.Combine(PathMap.SubstitutePath("$(MD_MACROS)"), path);
                if (!File.Exists(path)) continue;
                NetMacro(page, path, true, sockets, ports, power, assets); loaded = true; break;
            }
            catch (Exception e) { Console.WriteLine("XB008 RT=1 F rejected: " + e.Message); Array.Clear(ports, 0, ports.Length); }
        }
        if (!loaded) NetMacro(page, Path.Combine(assets, "xb008-schematic.ema"), false, sockets, ports, power, assets);
        var feeds = new[] { "PE", "0V0102", "24V0102" };
        for (int i = 0; i < 3; i++) {
            var f = power[i]; var pin = NetPin(f); double x = pin.X;
            string role = i == 0 ? "PE" : i == 1 ? "M" : "L+";
            f.SwitchLocalPropertyPlacements(true);
            foreach (var label in f.PropertyPlacements.ToArray()) if (label.IsValid) label.Remove();
            if (loaded) {
                LabelAt(f,new AnyPropertyId { AsInt = 20022, Index = 1 },P(1.5,4),1.3);
                D.AddZoneLabel(page,role,P(x+1.5,pin.Y+.1),1.3);
                if (i == 0) D.AddZoneLabel(page,"X80",P(x-8,pin.Y+4),1.4);
            } else LabelAt(f,new AnyPropertyId { AsInt = 20022, Index = 1 },P(1.5,4),1.3);
            if (i != 1) {
                bool right = i == 2; x += right ? 14 : -14;
                D.AddCorner(page,P(pin.X,pin.Y-12),right,true);
                D.AddCorner(page,P(x,pin.Y-12),!right,false);
            }
            D.AddInterruptionDown(page,feeds[i],P(x,pin.Y-20-10*i));
        }
        for (int i = 0; i < 2; i++)
        {
            bool cpu = i == 0; string tag = cpu ? Cabinet + "150PLC1" : Field + "105IO1", ip = cpu ? "192.0.2.10" : "192.0.2.20";
            string pin = cpu ? "PROFINET" : "X1 P1 R", socket = cpu ? "P1" : "P5"; var from = sockets[i]; var end = P(cpu ? 106 : 314, from.Y);
            NetPort(page, Cabinet + "105SW1", socket, null, cpu ? 1 : 3, from, false, ports[i]);
            var box = D.AddDeviceBox(page, tag, P(cpu ? 24 : 314, end.Y - 12), P(cpu ? 106 : 396, end.Y + 12),
                cpu ? "工位顺控 CPU" : "ET 200SP IM155-6 PN ST", cpu ? null : "SIE.6ES7155-6AA01-0BN0");
            box.IsMainFunction = !cpu;
            box.VisibleName = cpu ? "+c01-150PLC1" : "+f01-105IO1";
            box.SwitchLocalPropertyPlacements(true);
            foreach (var label in box.PropertyPlacements.ToArray()) if (label.IsValid) label.Remove();
            LabelAt(box,new AnyPropertyId { AsInt = 20010 },P((cpu ? 31 : 322)-box.Location.X,end.Y+10-box.Location.Y),1.65);
            LabelAt(box,Properties.Function.FUNC_TEXT,P((cpu ? 98 : 389)-box.Location.X,end.Y+10-box.Location.Y),1.65,
                G.TextBase.JustificationType.TopRight);
            if (!cpu) {
                AnyPropertyId part = Properties.Function.FUNC_ARTICLE_PARTNR; part.Index = 1;
                LabelAt(box,part,P(389-box.Location.X,end.Y+5-box.Location.Y),1.5,G.TextBase.JustificationType.TopRight);
            }
            D.AddZoneLabel(page, pin + "   " + ip, P(cpu ? 31 : 322, end.Y - 4), 1.8);
            if (!cpu) D.AddZoneLabel(page, "+f01 现场配电供给站电源", P(322, end.Y - 9), 1.5);
            NetPort(page, tag, pin, ip, cpu ? 3 : 1, end, false);
            NetPort(ioPage, tag, pin, ip, 1, cpu ? IoAt(72,124) : IoAt(350,130), true);
            if (!cpu) D.AddZoneLabel(ioPage, "+f01-105IO1  ET 200SP  " + ip, IoAt(330,140), 1.7);
            double x = (from.X + end.X) / 2;
            var cable = D.AddCableDefinition(page, Cabinet + "105W" + (i + 1), P(x,end.Y-2.4), P(x,end.Y+2.4), true, "IE TP Cat 6A", "3", 8, "PROFINET", PatchArticle);
            BindCableCrossing(page,cable,P(x,end.Y),"ETH",cores);
        }
    }

    // ST40 DC/DC/DC, Siemens S7-200 SMART V2.8, table A-51. X11:18/19 is the CPU supply.
    static PointD IoAt(double x, double y) { return P(x,y+16); }
    static void IoPin(Page page, double x, bool upper, string plug, int pin, short group, short kind, string address, string task)
    {
        double y = upper ? 142 : 104;
        var f = D.PlaceDevice(page, Cabinet + "150PLC1", "SPECIAL", "PLCCP", upper ? 0 : 2, IoAt(x, y), task, main: false);
        f.FunctionDefinition = new FunctionDefinition(page.Project, Eplan.EplApi.Base.Enums.FunctionCategory.PLCTerminal, group, kind);
        if (f.Pins.Length != 1 || f.Pins[0].Direction != (upper ? PinBase.Directions.Up : PinBase.Directions.Down))
            throw new InvalidOperationException("The PLC connection variant must face its assigned wiring lane.");
        var offset = f.Pins[0].Location; f.Location = IoAt(x - offset.X, y - offset.Y);
        f.Properties.FUNC_PLCPLUG_DESIGNATION_MANUAL = plug;
        f.Properties.FUNC_CONNECTIONDESIGNATION[1] = pin.ToString(CultureInfo.InvariantCulture);
        if (address != null) { f.Properties.FUNC_PLCADDRESS = address; f.Properties.FUNC_PLCDATATYPE = "BOOL"; }
        f.SwitchLocalPropertyPlacements(true);
        foreach (var label in f.PropertyPlacements) label.IsVisible = false;
        // Put both rows inside the CPU, away from the electrical pin marker on its edge.
        double row = offset.Y + (upper ? -5 : 12);
        LabelAt(f, Properties.Function.FUNC_PLCPLUG_DESIGNATION_MANUAL, P(offset.X - 1.5, row), 1.4, G.TextBase.JustificationType.TopRight);
        LabelAt(f, new AnyPropertyId { AsInt = 20022, Index = 1 }, P(offset.X + 1.5, row), 1.4);
        LabelAt(f, address == null ? Properties.Function.FUNC_TEXT : Properties.Function.FUNC_PLCADDRESS,
            P(offset.X - 4, row - 3), 1.4);
    }

    static void IoVertical(Function f, double x, double top, string upper = null, string lower = null)
    {
        // Only the conductor pair participates in X2_NB; the other two pins serve terminal bridges.
        int u = Enumerable.Range(0, 2).Single(i => f.Pins[i].Direction == PinBase.Directions.Up);
        int d = Enumerable.Range(0, 2).Single(i => f.Pins[i].Direction == PinBase.Directions.Down);
        if (Math.Abs(f.Pins[u].Location.X - f.Pins[d].Location.X) > .001) throw new InvalidOperationException("Vertical pin pair required.");
        f.Location = IoAt(x - f.Pins[u].Location.X, top - f.Pins[u].Location.Y);
        if (upper != null) {
            f.Properties.FUNC_CONNECTIONDESIGNATION[u+1] = upper; f.Properties.FUNC_CONNECTIONDESIGNATION[d+1] = lower;
            // The IEC graphic already prints both native pin numbers next to its contacts.
            foreach (var label in f.PropertyPlacements.Where(p => p.DisplayedProperty.AsInt == 20022).ToArray()) label.Remove();
        }
    }

    static void InputsOutputs(Page page, K.CableCoreMap cores)
    {
        string cpu = Cabinet + "150PLC1", strip = Cabinet + "150XT1";
        var plc = (PLC)D.PlaceDevice(page, cpu, "SPECIAL", "PLCC", 0, IoAt(72,142), "工位顺控 CPU", "SIE.6ES7288-1ST40-0AA1");
        plc.SetLogicalArea(IoAt(72,104), IoAt(300,142)); plc.VisibleName = "+c01-150PLC1"; plc.SwitchLocalPropertyPlacements(true);
        foreach (var label in plc.PropertyPlacements) label.IsVisible = false;
        LabelAt(plc, new AnyPropertyId { AsInt = 20010 }, P(65,-13), 2.2);
        AnyPropertyId article = Properties.Function.FUNC_ARTICLE_PARTNR; article.Index = 1;
        LabelAt(plc, article, P(65,-18), 1.8);
        IoPin(page, 92,true,"X11",18,2,5,null,"CPU L+"); IoPin(page,108,true,"X12",1,2,5,null,"2L+");
        IoPin(page, 92,false,"X11",19,2,6,null,"CPU M"); IoPin(page,108,false,"X10",1,2,6,null,"1M");
        IoPin(page,124,false,"X12",2,2,6,null,"2M"); IoPin(page,280,false,"X11",20,2,4,null,"FE");
        D.AddInterruptionDown(page,"PE",IoAt(280,72));
        D.AddInterruptionLeft(page,"24V0101",IoAt(64,160));
        foreach (double x in new[] {92,108}) D.AddTee(page,IoAt(x,160),D.TeeStem.Down);
        D.AddCorner(page,IoAt(122,160),false,true); D.AddCorner(page,IoAt(122,236),true,false);
        FieldBox(page,IoAt(116,196),IoAt(295,254),"操作站按钮");
        string[] actions = { "输送启动请求", "输送停止回路正常", "故障复位请求", "输送点动请求" };
        var terminals = new List<Terminal>();
        for (int i = 0; i <= actions.Length; i++)
        {
            double x = i == 0 ? 122 : 152 + 36 * (i-1);
            var t = D.AddTerminal(page,strip,(i+1).ToString(),IoAt(x,178),description: i == 0 ? "按钮公共电源" : actions[i-1]);
            IoVertical(t,x,178); AttachPart(t, "PXC.3031212", "1"); terminals.Add(t);
            if (i == 0) continue;
            if (i == actions.Length) D.AddCorner(page,IoAt(x,236),false,false); else D.AddTee(page,IoAt(x,236),D.TeeStem.Down);
            bool nc = i == 2; string a = nc ? "21" : "13", b = nc ? "22" : "14";
            var button = D.AddPushButton(page,Field+"150SB"+i,IoAt(x,220),nc,actions[i-1],nc ? "SE.XB2BA42C" : "SE.XB2BA31C");
            IoVertical(button,x,220,a,b); D.ArrangeLeftLabels(button,-11,3,3.4,1.5);
            IoPin(page,x,true,"X10",i+1,1,2,"I0."+(i-1),actions[i-1]);
            D.AddWireNumber(page,"1501"+i,IoAt(x,158),"BU");
        }
        Strip(page,strip,terminals);
        string cableTag = Cabinet + "150W1";
        Stock(page.Project,"LAPP.1119807");
        var cable = D.AddCableDefinition(page,cableTag,IoAt(112,188),IoAt(264,188),true,"7 × 0.75 mm²","3 m",7,"操作站公共线及四路输入，备二芯");
        AttachPart(cable,"LAPP.1119807","1");
        for (int i = 0; i < terminals.Count; i++)
        {
            double x = terminals[i].Location.X + terminals[i].Pins[0].Location.X;
            BindCableCrossing(page,cable,IoAt(x,188),(i+1).ToString(CultureInfo.InvariantCulture),cores);
        }
        var coils = new List<Function>();
        foreach (int i in new[] {0,1})
        {
            double x = 152 + i*68; string tag = Cabinet+"150KA"+(i+1), action = i == 0 ? "输送运行命令" : "输送工艺准许";
            IoPin(page,x,false,"X12",i+3,1,3,"Q0."+i,action);
            D.AddWireNumber(page,"1502"+(i+1),IoAt(x,94),"BU");
            var coil = D.AddCoil(page,tag,IoAt(x,82),action,"SE.RXG12BD");
            IoVertical(coil,x,82,"A1","A2"); D.ArrangeLeftLabels(coil,-7,3,3.4,1.5); coils.Add(coil);
            double y = 85 - 19*i;
            IoVertical(D.AddContactNO(page,tag,IoAt(326,y),action),326,y,"11","14");
        }
        D.AddInterruptionLeft(page,"0V0101",IoAt(65,46));
        foreach (double x in new[] {92,108,124,152}) D.AddTee(page,IoAt(x,46),D.TeeStem.Up);
        D.AddCorner(page,IoAt(220,46),false,true);
        D.AddInterruptionUp(page,"24V0103",IoAt(326,100)); D.AddInterruptionDown(page,"MOTOR_RUN",IoAt(326,45));
        K.ArrangeContactImages(coils,P(10,-14),P(10,-20));
    }

    static IEnumerable<Placement> PanelContents(IEnumerable<Placement> items)
    {
        foreach (var item in items) {
            var group = item as Group;
            if (group == null) yield return item;
            else foreach (var child in PanelContents(group.SubPlacements)) yield return child;
        }
    }
    static bool BadPanelImage(G.Image image, Project project, string macroFolder)
    {
        try {
            string raw = image.FileName;
            if (String.IsNullOrWhiteSpace(raw)) return true;
            string path = PathMap.SubstitutePath(raw), edb = project.ProjectDirectoryPath;
            var sources = Path.IsPathRooted(path) ? new[] { path } : new[] { Path.Combine(macroFolder, path),
                Path.Combine(edb, path), Path.Combine(edb, "Images", path), Path.Combine(edb, "DOC", path) };
            string actual = sources.FirstOrDefault(File.Exists);
            if (actual == null || new FileInfo(actual).Length == 0) return true;
            var pixels = image.GetPhysicalDimensionOfImage(actual); // Reopen file pixels, including the project copy.
            return !(pixels.X > 0 && pixels.Y > 0 && image.PhysicalDimension.X > 0 && image.PhysicalDimension.Y > 0);
        }
        catch (BaseException) { return true; }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
        catch (ArgumentException) { return true; }
        catch (NotSupportedException) { return true; }
    }
    static bool PanelInterior(IEnumerable<Placement> placements)
    {
        var items = PanelContents(placements).ToArray();
        if (items.OfType<Block>().Any(b => PanelInterior(b.SubPlacements))) return true;
        var vectors = items.OfType<G.GraphicalPlacement>().Where(g => !(g is G.TextBase || g is G.Image))
            .Select(g => new { Graphic = g, Box = g.GetBoundingBox() }).Where(v => v.Box != null && v.Box.Length >= 2).ToArray();
        if (vectors.Length < 2) return false;
        var corners = vectors.SelectMany(v => v.Box).ToArray();
        double left = corners.Min(p => p.X), right = corners.Max(p => p.X);
        double bottom = corners.Min(p => p.Y), top = corners.Max(p => p.Y);
        Func<double, double, double, double, bool> interior = (l, b, r, t) =>
            r > left + .01 && l < right - .01 && t > bottom + .01 && b < top - .01 &&
            (l > left + .01 || r < right - .01 || b > bottom + .01 || t < top - .01);
        var detail = vectors.Where(v => interior(v.Box.Min(p => p.X), v.Box.Min(p => p.Y),
            v.Box.Max(p => p.X), v.Box.Max(p => p.Y)) || (v.Graphic is G.PolyLine &&
            Enumerable.Range(0, ((G.PolyLine)v.Graphic).NumberOfPoints).Select(((G.PolyLine)v.Graphic).GetPointAt)
                .Any(p => interior(p.X, p.Y, p.X, p.Y)))).ToArray();
        return detail.Length >= 2 && (detail.Any(v => !(v.Graphic is G.Line)) || detail.Select(v => {
            var line = (G.Line)v.Graphic; return Math.Abs(line.StartPoint.X - line.EndPoint.X) < .01 ? 0 :
                Math.Abs(line.StartPoint.Y - line.EndPoint.Y) < .01 ? 1 : 2;
        }).Distinct().Count() >= 2);
    }
    static string PanelMacro(Project project, Article article, string assets, bool terminal)
    {
        string backup = Path.Combine(assets, (terminal ? "single-" : "") + article.PartNr + ".ema");
        var candidates = terminal ? new[] { backup } : new[] { PropStr(article.Properties.ARTICLE_GROUPSYMBOLMACRO),
            PropStr(article.Properties.ARTICLE_MACRO), backup };
        foreach (string raw in candidates.Where(s => !String.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase)) {
            string path = PathMap.SubstitutePath(raw);
            if (!Path.IsPathRooted(path)) path = Path.Combine(PathMap.SubstitutePath("$(MD_MACROS)"), path);
            if (!File.Exists(path)) continue;
            try {
                using (var macro = new WindowMacro()) {
                    macro.Open(path, project, WindowMacro.Enums.RepresentationType.ArticlePlacement, 0, false);
                    var shape = PanelContents(macro.Objects).ToArray();
                    // A historical multi-position strip is not a single 5.2 mm terminal.
                    double width = terminal ? 5.2 : PropNum(article.Properties.ARTICLE_WIDTH);
                    double height = terminal ? 48.5 : PropNum(article.Properties.ARTICLE_HEIGHT);
                    if (Math.Abs(macro.Size.X - width) > 1 || macro.Size.Y < height * .9 - 1 || macro.Size.Y > height + 22 ||
                        shape.OfType<G.Image>().Any(image => BadPanelImage(image, project, Path.GetDirectoryName(path)))) continue;
                    if (PanelInterior(shape)) return path;
                }
            } catch (BaseException) { /* Try the next verified RT=6 source for the same article. */ }
        }
        throw new InvalidDataException("No usable RT=6 A macro for " + article.PartNr + "; prepare " + backup);
    }
    static int PanelRow(Function device)
    {
        if (device is Terminal) return 4;
        string dt = device.Name.Substring(Cabinet.Length);
        if (dt.Contains("QF") || dt.Contains("QS")) return 0;
        if (dt.Contains("PS") || dt.Contains("KM")) return 1;
        return dt.Contains("PLC") || dt.Contains("SW") || dt.Contains("IO") ? 2 : 3;
    }
    static readonly Dictionary<string, string> PanelDescriptions = new Dictionary<string, string> {
        { "20QF1", "交流进线保护" }, { "20QF2", "直流支路保护" }, { "20PS1", "24 V 控制电源" },
        { "10XT1", "总进线五线端子排" }, { "150XT1", "操作按钮输入端子排" },
        { "20XT1", "直流控制电源分配端子排" }, { "50XT1", "输送电机出线端子排" }
    };
    static void Panel(Page page, string assets, IEnumerable<Function> devices)
    {
        const double width = 600, height = 620, shellWidth = 700, shellHeight = 700;
        var paper = page.PlotFrame.Size; // The supplied LINE01 frame reserves 16 mm left and 38 mm below.
        var fit = D.SelectOptimalPanelScale(shellWidth, shellHeight, paper.X - 32, paper.Y - 50, 162, 24);
        int scale = fit.Scale; page.Properties.PAGE_SCALE = scale;
        double cabinetX = fit.OriginX + 16 * scale, cabinetY = fit.OriginY + 38 * scale;
        var shell = new G.Rectangle(); shell.Create(page);
        shell.SetArea(P(cabinetX, cabinetY), P(cabinetX + shellWidth, cabinetY + shellHeight));
        shell.Pen = new G.Pen(7, 0, 1, .18, shell.Pen.LineEndType);
        double ox = cabinetX + (shellWidth - width) / 2, oy = cabinetY + (shellHeight - height) / 2;
        var plate = D.AddPanelPlate(page, Cabinet + "800MP1", P(ox, oy), P(ox + width, oy + height), "主柜安装板");
        double[] rows = { 555, 417, 263, 141, 60 };
        string[] zones = { "进线与支路保护", "电源与动力", "PLC 与通信", "控制继电器", "现场接线端子" };
        var byName = devices.Where(f => f.IsValid && f.IsPlaced && f.Name.StartsWith(Cabinet, StringComparison.Ordinal) &&
            !(f is Cable) && !(f is TerminalStrip) && (f is Terminal || f.IsMainFunction))
            .GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.Single()).ToArray();
        var placed = new List<Function>();
        var representatives = new List<Function>();
        var rowsOfArticles = Enumerable.Range(0, rows.Length).Select(i => new List<Function>()).ToArray();
        var bound = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        double reserveX = 0;
        foreach (var group in byName.GroupBy(PanelRow).OrderBy(g => g.Key)) {
            double x = ox + 24, y = oy + rows[group.Key]; string lastStrip = null;
            var sorted = group.OrderBy(f => f.Name.Split(':')[0], StringComparer.OrdinalIgnoreCase)
                .ThenBy(f => { int n; return Int32.TryParse(f.Name.Split(':').Last(), out n) ? n : Int32.MaxValue; })
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var source in sorted) {
                var partRef = source.ArticleReferences.FirstOrDefault(a => !String.IsNullOrWhiteSpace(a.PartNr));
                string partNr = partRef != null ? partRef.PartNr : PropStr(source.Properties.FUNC_ARTICLE_PARTNR[1]);
                string partVar = partRef != null && !String.IsNullOrWhiteSpace(partRef.VariantNr)
                    ? partRef.VariantNr : (PropStr(source.Properties.FUNC_ARTICLE_VARIANT[1]).Length > 0 ? PropStr(source.Properties.FUNC_ARTICLE_VARIANT[1]) : "1");
                var article = EplanProjectCli.GetOrCreateProjectArticle(page.Project, partNr, partVar);
                bool terminal = source is Terminal; string strip = terminal ? source.Name.Split(':')[0] : "";
                string key = partNr + "|" + partVar; string macro;
                if (!bound.TryGetValue(key, out macro)) {
                    macro = PanelMacro(page.Project, article, assets, terminal); bound.Add(key, macro);
                }
                article.Properties.ARTICLE_GROUPSYMBOLMACRO = macro;
                if (terminal || String.IsNullOrWhiteSpace(PropStr(article.Properties.ARTICLE_MACRO)))
                    article.Properties.ARTICLE_MACRO = macro;
                if (terminal && lastStrip != null && lastStrip != strip) x += 16;
                var old = new HashSet<string>(page.AllFirstLevelPlacements.Select(p => p.ObjectIdentifier.ToString()));
                // This article already owns the verified RT=6 view. Use native aligned insertion directly:
                // the shorter convenience overload would reselect a master macro and import its unrelated views.
                var ap = K.PlaceAlignedArticle(plate, page, partNr, partVar, 0, P(x, y), P(x, y), true, .01, null, null);
                bool representative = !terminal || lastStrip != strip;
                var fd = ap.FunctionDefinition; short kind = (short)(representative ? 1 : 3);
                if (fd.Group != 1 || fd.Id != kind) ap.FunctionDefinition = new FunctionDefinition(page.Project,
                    Eplan.EplApi.Base.Enums.FunctionCategory.ArticlePlacement, 1, kind);
                ap.Name = terminal ? strip : source.Name; ap.IsMainFunction = false;
                if (terminal && !representative)
                    ap.Properties.FUNC_PINORTERMINALNUMBER = source.Properties.FUNC_PINORTERMINALNUMBER;
                if (representative) {
                    string description;
                    if (PanelDescriptions.TryGetValue(ap.Name.Substring(Cabinet.Length), out description)) {
                        var text = new MultiLangString();
                        text.AddString(ISOCode.Language.L_zh_CN, description);
                        text.AddString(ISOCode.Language.L_en_US, description);
                        if (terminal) ap.Properties.FUNC_TEXT = text;
                        else source.Properties.FUNC_TEXT = text;
                    }
                    if (!terminal) ap.Properties.FUNC_TEXT = source.Properties.FUNC_TEXT;
                    representatives.Add(ap);
                }
                if (!ap.ArticleReferences.Any(a => a.PartNr == partNr && a.VariantNr == partVar))
                    AttachPart(ap, partNr, partVar);
                K.CleanMacroMetadata(page.AllFirstLevelPlacements.Where(p => !old.Contains(p.ObjectIdentifier.ToString())),
                    t => { string s = t.Contents.ToString().Trim(); return s.IndexOf(".ema", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (s.Length > 6 && t.Height > 0 && t.Height < .8 * scale); },
                    image => BadPanelImage(image, page.Project, Path.GetDirectoryName(macro)));
                var box = ap.GetBoundingBox(); double right = box.Max(p => p.X);
                string expectedName = terminal ? strip : source.Name;
                if (ap.Name.Split(':')[0] != expectedName || right > ox + width - 16)
                    throw new InvalidDataException("Placement outside its rail or DT mismatch: " + source.Name + " (got " + ap.Name + ", right=" + right + ", limit=" + (ox + width - 16) + ")");
                placed.Add(ap); rowsOfArticles[group.Key].Add(ap); lastStrip = strip; x = right + (terminal ? 0 : 18);
            }
            if (group.Key == 2) reserveX = x;
        }
        // Anchor rail and duct geometry to the installed PANPs, after all native macro insertions and reindexing.
        var boxes = rowsOfArticles.Select(row => row.Select(ap => ap.GetBoundingBox()).ToArray()).ToArray();
        for (int i = 0; i < boxes.Length; i++) {
            double center = boxes[i].Average(b => (b[0].Y + b[1].Y) / 2);
            if (boxes[i].Any(b => Math.Abs((b[0].Y + b[1].Y) / 2 - center) > .05)) throw new InvalidDataException("Misaligned DIN rail.");
            D.AddDinRail(page, P(ox + 14, center), width - 28);
            var label = D.AddZoneLabel(page, zones[i], P(cabinetX - 3 * scale, center), 1.6 * scale);
            label.Justification = G.TextBase.JustificationType.MiddleRight;
            if (i == 0) continue;
            double upper = boxes[i - 1].SelectMany(b => b).Min(p => p.Y);
            double lower = boxes[i].SelectMany(b => b).Max(p => p.Y) + 3.2 * scale;
            if (upper - lower < 14) throw new InvalidDataException("Insufficient wiring duct clearance.");
            double middle = (upper + lower) / 2;
            D.AddWireDuct(page, P(ox + 14, middle - 6), P(ox + width - 14, middle + 6), null);
        }
        if (reserveX <= 0 || reserveX + 88 > ox + width - 16) throw new InvalidDataException("Missing continuous I/O expansion rail.");
        K.DashedRectC(page, P(reserveX, oy + rows[2] - 40), P(reserveX + 88, oy + rows[2] + 40), 7, .14, 2.5 * scale, 1.5 * scale);
        D.AddZoneLabel(page, "I/O 扩展预留区", P(reserveX + 3, oy + rows[2] + 34), 1.5 * scale);
        K.NumberPanelRows(plate, representatives, 4);
        foreach (var ap in placed) {
            ap.SwitchLocalPropertyPlacements(true);
            foreach (var label in ap.PropertyPlacements.ToArray()) { if (!label.IsValid) continue; label.LockObject(); label.IsDocked = false; label.Remove(); }
            if (!representatives.Contains(ap)) { ap.Properties.FUNC_ARTICLEPLACEMENT_CAPTIONID = ""; continue; }
            var bounds = placed.Where(f => f.Name.Split(':')[0] == ap.Name).SelectMany(f => f.GetBoundingBox()).ToArray();
            var number = new G.PropertyPlacement(); number.Create(ap, Properties.Function.FUNC_ARTICLEPLACEMENT_CAPTIONID);
            number.IsDocked = false; number.IsVisible = true; number.Height = 1.5;
            number.Justification = G.TextBase.JustificationType.BottomCenter;
            number.Location = P((bounds.Min(p => p.X) + bounds.Max(p => p.X)) / 2 - ap.Location.X,
                bounds.Max(p => p.Y) + .6 * scale - ap.Location.Y);
        }
        // STANDARD_PANEL_4COL measures 154 mm wide, with 4 mm data rows. Allow 18 mm for header/footer.
        // The form header extends about 10 plotting mm above its report-block insertion point.
        double legendTop = (cabinetY + shellHeight) / scale - 10;
        if (legendTop - (18 + 4 * representatives.Count) < 42) throw new InvalidDataException("Split the enclosure legend above the title block.");
        K.EmbedPanelLegend(page.Project, page, plate, "STANDARD_PANEL_4COL", P(fit.LegendX + 16 * scale, legendTop * scale));
        foreach (var report in page.AllFirstLevelPlacements.OfType<ReportBlockReference>())
            if (report.GetBoundingBox().Any(p => p.Y < 38 * scale || p.X > (paper.X - 12) * scale))
                throw new InvalidDataException("Native enclosure legend exceeds the measured drawing area.");
    }
}
