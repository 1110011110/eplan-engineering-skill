// Compile as a standalone .NET Framework console example. EPLAN is invoked by
// generate-pages after the caller reviews the emitted specification.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

internal static class R05BuilderExample
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static int Main(string[] args)
    {
        if (args.Length != 2 || (args[0] != "--assets" && args[0] != "--builder"))
        {
            Console.Error.WriteLine("Usage: R05BuilderExample --assets DIRECTORY | --builder OUTPUT.json");
            return 2;
        }

        if (args[0] == "--assets")
        {
            WriteAssets(args[1]);
            return 0;
        }

        var page = new EplanSchematicDsl("=LINE01+c01/205", "Auxiliary three-valve service manifold");
        page.Device("terminal-strip", "205XT1", "PXC.3031212", "Manifold return terminals");
        for (int lane = 1; lane <= 3; lane++)
        {
            int x = 68 + (lane - 1) * 66;
            string valve = "valve-" + lane;
            string positive = valve + "-positive";
            string negative = valve + "-negative";
            string terminal = "return-" + lane;
            string source = "feed-" + lane;
            string sink = "sink-" + lane;

            page.Device(valve, "205YV" + lane, "SMC.SY3120-5LZ-M5", "Service valve " + lane);
            page.Interruption(source, "205-FEED-" + lane, x, 171, true);
            page.Pin(positive, valve, "+", x, 121, false, true);
            page.Pin(negative, valve, "-", x, 101, true, false);
            page.Terminal(terminal, "terminal-strip", lane, x, 59);
            page.Interruption(sink, "205-RETURN-" + lane, x, 34, false);

            page.ValveCable("205W" + lane, x, 149, 81,
                source, positive, negative, terminal);
            page.ConnectTerminalReturn(terminal, sink, "205-0V-" + lane);
        }

        var serializer = new JavaScriptSerializer();
        WriteNewOrIdentical(args[1], serializer.Serialize(page.Build()) + Environment.NewLine);
        return 0;
    }

    private static void WriteAssets(string directory)
    {
        Directory.CreateDirectory(directory);
        var layout = new Dxf();
        layout.Rectangle(0, 0, 3000, 1750);          // Machine footprint
        layout.Rectangle(540, 240, 1580, 1480);      // Guarded press cell
        layout.Rectangle(110, 700, 2650, 1020);      // Infeed and discharge
        layout.Rectangle(1810, 230, 2220, 610);      // Main cabinet
        layout.Rectangle(2300, 230, 2550, 500);      // Remote I/O box
        layout.Rectangle(2300, 1210, 2550, 1460);    // Valve junction box
        layout.Circle(1080, 860, 210);               // Press axis

        var door = new Dxf();
        door.Rectangle(160, 311.5, 424, 500.5);       // 264 x 189 panel opening
        door.Circle(238, 205, 11.25);
        door.Circle(348, 205, 11.25);
        WriteNewOrIdentical(Path.Combine(directory, "mechanical-layout.dxf"), layout.Finish());
        WriteNewOrIdentical(Path.Combine(directory, "door-cutouts.dxf"), door.Finish());
    }

    private static void WriteNewOrIdentical(string file, string content)
    {
        if (File.Exists(file))
        {
            if (File.ReadAllText(file, Encoding.UTF8) != content)
                throw new IOException("Output already exists with different content: " + file);
            return;
        }

        using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            writer.Write(content);
    }

    private sealed class Dxf
    {
        private readonly StringBuilder text = new StringBuilder("0\nSECTION\n2\nENTITIES\n");

        private void Pair(int code, object value)
        {
            text.Append(code).Append('\n')
                .Append(Convert.ToString(value, Invariant)).Append('\n');
        }

        private void Line(double x1, double y1, double x2, double y2)
        {
            Pair(0, "LINE");
            Pair(8, "0");
            Pair(10, x1);
            Pair(20, y1);
            Pair(11, x2);
            Pair(21, y2);
        }

        public void Rectangle(double left, double bottom, double right, double top)
        {
            Line(left, bottom, right, bottom);
            Line(right, bottom, right, top);
            Line(right, top, left, top);
            Line(left, top, left, bottom);
        }

        public void Circle(double x, double y, double radius)
        {
            Pair(0, "CIRCLE");
            Pair(8, "0");
            Pair(10, x);
            Pair(20, y);
            Pair(40, radius);
        }

        public string Finish()
        {
            return text.ToString() + "0\nENDSEC\n0\nEOF\n";
        }
    }
}

// A small example-local authoring DSL. These declarations go through the
// repository's stock field-page generator and its native connection readback.
internal sealed class EplanSchematicDsl
{
    private readonly string name;
    private readonly string title;
    private readonly Dictionary<string, Dictionary<string, object>> endpoints =
        new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
    private readonly HashSet<string> deviceIds = new HashSet<string>(StringComparer.Ordinal);
    private readonly HashSet<string> cableTags = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<Dictionary<string, object>> devices = new List<Dictionary<string, object>>();
    private readonly List<Dictionary<string, object>> placements = new List<Dictionary<string, object>>();
    private readonly List<Dictionary<string, object>> routes = new List<Dictionary<string, object>>();
    private readonly List<Dictionary<string, object>> cables = new List<Dictionary<string, object>>();

    public EplanSchematicDsl(string name, string title)
    {
        this.name = name;
        this.title = title;
    }

    public void Device(string id, string tag, string article, string functionText)
    {
        if (!deviceIds.Add(id))
            throw new ArgumentException("Duplicate device " + id);
        devices.Add(Row("id", id, "tag", tag, "partNumber", article, "variant", "1", "name", functionText));
    }

    public void Interruption(string id, string tag, double x, double y, bool facesDown)
    {
        Place(Row("id", id, "role", "interruption", "tag", tag, "endpointCount", 2,
            "library", "SPECIAL", "symbol", "BPIN", "variant", facesDown ? 2 : 0, "x", x, "y", y));
    }

    public void Pin(string id, string device, string pin, double x, double y, bool facesDown, bool main)
    {
        var row = Row("id", id, "deviceId", device, "role", main ? "main" : "auxiliary",
            "library", "SPECIAL", "symbol", "DCP", "variant", facesDown ? 2 : 0, "x", x, "y", y,
            "nativeSymbolOnly", true, "pins", new[] { pin }, "inheritDescription", main,
            "pinEvidence", "SMC SY3000 L plug with Z suppression; identify DC polarity on the connector.");
        if (main)
            row.Add("box", Row("x", x - 9, "y", y - 20, "width", 30, "height", 20));
        Place(row);
    }

    public void Terminal(string id, string strip, int number, double x, double y)
    {
        Place(Row("id", id, "deviceId", strip, "role", "terminal", "number", number.ToString(),
            "library", "IEC_symbol", "symbol", "X2_NB", "variant", 0, "nativeSymbolOnly", true, "x", x, "y", y));
    }

    public void ValveCable(string tag, double x, double upperY, double lowerY,
        string source, string positive, string negative, string terminal)
    {
        if (!cableTags.Add(tag))
            throw new ArgumentException("Duplicate cable " + tag);
        var upper = VerticalLeg(source, positive, x, upperY);
        var lower = VerticalLeg(negative, terminal, x, lowerY, 0);
        cables.Add(Row("tag", tag, "x", x, "topY", upperY, "bottomY", lowerY,
            "cableType", "2 x 0.5 mm² control cable", "lengthMeters", 3, "wireCount", 2,
            "pinEvidence", "Verify the SMC L-plug markings before transferring polarity and core assignments.",
            "upper", upper, "lower", lower));
    }

    public void ConnectTerminalReturn(string terminal, string sink, string number)
    {
        routes.Add(Row("from", End(terminal, 1), "to", End(sink), "number", number));
    }

    public Dictionary<string, object> Build()
    {
        var page = Row("page", name, "title", title, "layoutMode", "explicit",
            "placements", placements, "wireRoutes", routes, "valveCables", cables);
        return Row("schemaVersion", 1, "project", Row("name", "LINE01 R05 service manifold example"),
            "cabinets", new[] { Row("id", "c01", "function", "LINE01") }, "devices", devices,
            "fieldPages", new[] { page });
    }

    private void Place(Dictionary<string, object> row)
    {
        object device;
        if (row.TryGetValue("deviceId", out device) && !deviceIds.Contains((string)device))
            throw new ArgumentException("Unknown device " + device);
        endpoints.Add((string)row["id"], row);
        placements.Add(row);
    }

    private Dictionary<string, object> VerticalLeg(string from, string to, double x, double y, int? toPin = null)
    {
        var first = endpoints[from];
        var last = endpoints[to];
        if ((double)first["x"] != x || (double)last["x"] != x ||
            (double)first["y"] <= y || (double)last["y"] >= y)
            throw new ArgumentException("Cable definition needs a vertical wire with a crossing between its endpoints.");
        return Row("from", End(from), "to", End(to, toPin));
    }

    private Dictionary<string, object> End(string id, int? pinIndex = null)
    {
        var row = endpoints[id];
        if (pinIndex.HasValue)
            return Row("id", id, "pinIndex", pinIndex.Value);
        object pins;
        return row.TryGetValue("pins", out pins) ? Row("id", id, "pin", ((string[])pins).Single()) : Row("id", id);
    }

    private static Dictionary<string, object> Row(params object[] fields)
    {
        var row = new Dictionary<string, object>(StringComparer.Ordinal);
        for (int i = 0; i < fields.Length; i += 2)
            row.Add((string)fields[i], fields[i + 1]);
        return row;
    }
}
