using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using G = Eplan.EplApi.DataModel.Graphics;

namespace EplanEngineering.Runtime
{
    public static partial class EplanStandardGenerators
    {
        private static void PlaceDrawingDetails(Drawing drawing)
        {
            foreach (var rail in Table(drawing.Spec.Value, "commonRails"))
                PlaceCommonRail(drawing, rail);
            foreach (var annotation in Table(drawing.Spec.Value, "annotations"))
            {
                var anchor = Point(annotation);
                if (Has(annotation, "width", "heightMm"))
                {
                    var frame = new G.Rectangle();
                    frame.Create(drawing.Page);
                    frame.SetArea(anchor, new PointD(anchor.X + Positive(annotation, "width"),
                        anchor.Y + Positive(annotation, "heightMm")));
                    frame.Pen = new G.Pen(7, 0, 1, .18, frame.Pen.LineEndType);
                }
                if (!Has(annotation, "text")) continue;
                var label = EplanSchematicDsl.AddZoneLabel(drawing.Page, Required(annotation, "text"), anchor,
                    Positive(annotation, "height"));
                label.Rotation = Number(annotation, "rotationDegrees", 0) * Math.PI / 180;
                label.TextColorId = 7;
            }
        }

        // A left-hand supply with physical vertical branches on one side of a horizontal rail.
        // Bind the entire net for readback: EPLAN may resolve bus connections between adjacent pins.
        private static void PlaceCommonRail(Drawing drawing, IDictionary<string, object> rail)
        {
            string name = Required(rail, "net");
            var feed = RailPin(drawing, Object(rail, "feed"));
            var taps = Table(rail, "branches").Select(row => RailPin(drawing, row))
                .OrderBy(pin => pin.Point.X).ToArray();
            if (taps.Length < 2 || PinDirection(feed) != PinBase.Directions.Right ||
                taps[0].Point.X <= feed.Point.X ||
                taps.Select(pin => pin.Point.X).Distinct().Count() != taps.Length)
                throw new ArgumentException("A common rail needs a left-hand horizontal feed and distinct branch columns: " + name);
            bool above = taps[0].Point.Y > feed.Point.Y;
            if (taps.Any(pin => InvalidRailBranch(pin, feed, above)))
                throw new ArgumentException("Common-rail branches must all face the rail from the same side: " + name);
            NativePath(drawing, new[] { feed.Point, new PointD(taps.Last().Point.X, feed.Point.Y) });
            TrackAutoNet(drawing, feed, name);
            for (int index = 0; index < taps.Length; index++)
            {
                var pin = taps[index];
                var tap = new PointD(pin.Point.X, feed.Point.Y);
                NativePath(drawing, new[] { tap, pin.Point });
                bool last = index == taps.Length - 1;
                var symbol = last ? "CO" : above ? "TLRO" : "TLRU";
                int variant = last ? (above ? 2 : 3) : 0;
                SymbolReference.Create(Variant(drawing, "SPECIAL", symbol, variant), drawing.Page)
                    .Location = tap;
                TrackAutoNet(drawing, pin, name);
                Expect(drawing, feed.Symbol, feed.Index, pin.Symbol, pin.Index);
            }
        }

        private static bool InvalidRailBranch(PowerPin pin, PowerPin feed, bool above)
        {
            return above ? pin.Point.Y <= feed.Point.Y || PinDirection(pin) != PinBase.Directions.Down :
                pin.Point.Y >= feed.Point.Y || PinDirection(pin) != PinBase.Directions.Up;
        }

        private static PowerPin RailPin(Drawing drawing, IDictionary<string, object> endpoint)
        {
            var symbol = drawing.Functions[Required(endpoint, "id")];
            int index = PinIndex(symbol, endpoint);
            return new PowerPin { Symbol = symbol, Index = index, Point = AbsolutePin(symbol, index) };
        }
    }
}
