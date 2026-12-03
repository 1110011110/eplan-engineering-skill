using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanStandardGenerators
    {
        private static void DrawEndpointCard(Drawing drawing, string tag, IDictionary<string, object> device,
            IDictionary<string, object> card, string address, string port, bool continuation = false)
        {
            // Preserve electrical identity and main/auxiliary assignments. Lay out the device data inside its box.
            var origin = Point(card);
            double width = Positive(card, "width"), height = Positive(card, "height");
            double top = origin.Y + height - Number(card, "headerClearanceMm", 0);
            string role = Required(card, "role");
            string model = Required(device, "orderNumber");
            string page = Required(card, "detailPage");
            if (Name(card, "cardStyle") == "industrial")
            {
                var frame = new G.Rectangle();
                frame.Create(drawing.Page);
                frame.SetArea(origin, new PointD(origin.X + width, origin.Y + height));
                frame.Pen = new G.Pen(0, 0, 1.0, .32, frame.Pen.LineEndType);
                string badge = Name(card, "locationBadge");
                string shortTag = tag.IndexOf('+') >= 0 ? tag.Substring(tag.IndexOf('+')) : tag;
                string line1 = (badge.Length != 0 ? badge + " " : "") + shortTag + " " + role;
                string brand = Name(device, "brand");
                string line2 = (brand.Length != 0 ? brand + ". " : "") + model;
                string line3 = "IP: " + address + "   (" + page + ")";
                var t1 = EplanSchematicDsl.AddZoneLabel(drawing.Page, line1, new PointD(origin.X + 3.2, top - 3.6), 2.0);
                t1.TextColorId = 5;
                var t2 = EplanSchematicDsl.AddZoneLabel(drawing.Page, line2, new PointD(origin.X + 3.2, top - 11.4), 1.8);
                t2.TextColorId = 5;
                var t3 = EplanSchematicDsl.AddZoneLabel(drawing.Page, line3, new PointD(origin.X + 3.2, top - 19.2), 1.75);
                t3.TextColorId = 5;
                return;
            }
            Label(drawing.Page, tag + "   " + role, new PointD(origin.X + 3, top - 6), 2.3);
            Label(drawing.Page, model, new PointD(origin.X + 3, top - 12), 2);
            Label(drawing.Page, address + "    " + port, new PointD(origin.X + 3, top - (continuation ? 20.5 : 18)), 2);
            Label(drawing.Page, "详见 " + page, new PointD(origin.X + 3, top - (continuation ? 25.5 : 24)), 1.8);
        }

        private static SymbolReference NetworkPageContinuation(Drawing drawing, IDictionary<string, object> link,
            string remoteId, string pin, out SymbolReference interruption)
        {
            var device = Device(drawing, remoteId);
            var card = Object(link, "targetCard");
            string tag = drawing.Tag(Required(device, "tag"));
            var realPort = drawing.Project.Pages.Where(p => p.Name == drawing.Spec.Name.Substring(0, drawing.Spec.Name.LastIndexOf('/')) +
                Required(card, "detailPage")).SelectMany(p => p.Functions)
                .SingleOrDefault(p => p.SymbolVariant.SymbolName == "NWB1CPPO" && p.Name == tag + ":" + pin);
            if (realPort == null)
                throw new ArgumentException("Generate the reviewed network endpoint on its detail page before this trunk: " + tag + ":" + pin);
            var a = Point(card);
            if (Name(card, "cardStyle") != "industrial")
            {
                var outline = new G.Rectangle();
                outline.Create(drawing.Page);
                outline.SetArea(a, new PointD(a.X + Positive(card, "width"), a.Y + Positive(card, "height")));
                outline.Pen = new G.Pen(5, 0, 1.0, .18, outline.Pen.LineEndType);
            }
            DrawEndpointCard(drawing, tag, device, card, Required(link, "targetIp"), pin, true);
            var at = new PointD(Number(link, "targetX"), Number(link, "targetY"));
            interruption = PlaceNetworkTrunk(drawing, link, at, at.X > Number(link, "sourceX") ?
                PinBase.Directions.Left : PinBase.Directions.Right);
            return realPort;
        }

        private static void DrawNetworkAddressTable(Drawing drawing)
        {
            foreach (var row in Table(drawing.Spec.Value, "networkNotes"))
                Label(drawing.Page, Required(row, "text"), Point(row), Positive(row, "heightMm"));
            var table = Object(drawing.Spec.Value, "addressTableLayout");
            if (table.Count == 0) return;
            var origin = Point(table);
            var rows = Table(drawing.Spec.Value, "ipTable").ToArray();
            string[] headings = { "设备与安装位置", "节点功能", "设备接口", "IP 地址 / 前缀", "网络端口", "图页" };
            double[] columns = { 0, 70, 130, 174, 226, 270, 357 };
            double pitch = 9;
            Label(drawing.Page, Required(table, "heading"), new PointD(origin.X, origin.Y + 7), 3);
            DrawRectangle(drawing.Page, new PointD(origin.X, origin.Y - (rows.Length + 1) * pitch),
                new PointD(origin.X + columns.Last(), origin.Y));
            var entries = new List<string[]> { headings };
            foreach (var row in rows)
            {
                var device = Device(drawing, Required(row, "deviceId"));
                entries.Add(new[] { drawing.Tag(Required(device, "tag")), Required(row, "role"), Required(row, "interface"),
                    Required(row, "address") + "/" + Integer(row, "prefixLength", 24), Required(row, "peerPort"), Required(row, "detailPage") });
                if (Has(row, "trunkTag"))
                {
                    double cy = origin.Y - (entries.Count - .5) * pitch, x = origin.X + 317;
                    string id = Required(row, "deviceId"), pin = Required(row, "interface");
                    var box = new Dictionary<string, object> { { "x", x - 25 }, { "y", cy - 3.5 },
                        { "width", 25 }, { "height", 7 }, { "main", true } };
                    var input = new Dictionary<string, object> { { "sourceX", x }, { "sourceY", cy },
                        { "sourceVariant", 3 }, { "sourceIp", Required(row, "address") }, { "sourceCard", box } };
                    var port = Port(drawing, input, id, pin, "source");
                    var host = drawing.Functions[id] as Function;
                    host.SwitchLocalPropertyPlacements(true);
                    foreach (var label in host.PropertyPlacements.ToArray()) label.Remove();
                    Label(drawing.Page, pin, new PointD(x - 22, cy - 1.4), 1.8);
                    var continuation = PlaceNetworkTrunk(drawing, row, new PointD(origin.X + 334, cy), PinBase.Directions.Left);
                    Expect(drawing, port, 0, continuation, 0);
                }
            }
            for (int i = 0; i < entries.Count; ++i)
            {
                double y = origin.Y - i * pitch;
                if (i == 1)
                {
                    var divider = new G.Line();
                    divider.Create(drawing.Page, new PointD(origin.X, y), new PointD(origin.X + columns.Last(), y));
                }
                for (int j = 0; j < headings.Length; ++j)
                    Label(drawing.Page, entries[i][j], new PointD(origin.X + columns[j] + 3, y - 6), 2.1);
            }
        }
    }
}
