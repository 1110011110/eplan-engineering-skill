using System;

namespace EplanEngineering.Runtime
{
    public static partial class EplanSchematicDsl
    {
        public sealed class LabelRotation
        {
            public readonly bool Rotate90;
            // Paper millimetres relative to the label's conductor or device anchor.
            public readonly double OffsetXMm, OffsetYMm;

            internal LabelRotation(bool rotate90, double x, double y)
            {
                Rotate90 = rotate90;
                OffsetXMm = x;
                OffsetYMm = y;
            }
        }

        public sealed class PanelScaleLayout
        {
            // Set PAGE_SCALE to Scale. All four coordinates below are already in model mm,
            // measured from the lower-left corner of the usable drawing frame.
            public readonly int Scale;
            public readonly double OriginX, OriginY;  // Bottom-left of the 1:1 mounting plate.
            public readonly double LegendX, LegendY;  // Top-left anchor of the reserved legend column.

            internal PanelScaleLayout(int scale, double x, double y, double legendX, double legendY)
            {
                Scale = scale;
                OriginX = x;
                OriginY = y;
                LegendX = legendX;
                LegendY = legendY;
            }
        }

        private static bool FiniteLayoutValue(double value)
        {
            return !Double.IsNaN(value) && !Double.IsInfinity(value);
        }

        private static void RequireLayoutLength(double value, string name, bool allowZero = false)
        {
            if (!FiniteLayoutValue(value) || (allowZero ? value < 0 : value <= 0))
                throw new ArgumentOutOfRangeException(name);
        }

        // Avoid losing an exact grid step to binary roundoff (e.g. 0.3 / 0.1).
        private static double LayoutGridTicks(double mm, double gridMm)
        {
            double ticks = mm / gridMm;
            if (!FiniteLayoutValue(ticks) || Math.Abs(ticks) > 4503599627370495.0)
                throw new ArgumentOutOfRangeException("gridMm", "The requested grid is too fine for the coordinates.");
            double nearest = Math.Round(ticks);
            return Math.Abs(ticks - nearest) <= Math.Min(1e-9, 8e-16 * Math.Max(1, Math.Abs(ticks)))
                ? nearest : ticks;
        }

        /// <summary>Return centred, equally spaced X coordinates on the page grid (grid origin X = 0).</summary>
        public static double[] AutoColumns(double areaLeft, double areaRight, int count,
            double gridMm = 4, double minPitchMm = 20, double maxPitchMm = 48, double marginMm = 8)
        {
            if (!FiniteLayoutValue(areaLeft)) throw new ArgumentOutOfRangeException("areaLeft");
            if (!FiniteLayoutValue(areaRight) || areaRight <= areaLeft)
                throw new ArgumentOutOfRangeException("areaRight");
            if (count < 1) throw new ArgumentOutOfRangeException("count");
            RequireLayoutLength(gridMm, "gridMm");
            RequireLayoutLength(minPitchMm, "minPitchMm");
            RequireLayoutLength(maxPitchMm, "maxPitchMm");
            RequireLayoutLength(marginMm, "marginMm", true);
            if (maxPitchMm < minPitchMm) throw new ArgumentOutOfRangeException("maxPitchMm");

            double usableLeft = LayoutGridTicks(areaLeft + marginMm, gridMm);
            double usableRight = LayoutGridTicks(areaRight - marginMm, gridMm);
            double left = Math.Ceiling(usableLeft), right = Math.Floor(usableRight);
            if (right < left) throw new ArgumentException("No grid column fits the margins. Split the page or enlarge the frame.");
            double steps = 0;
            if (count > 1)
            {
                steps = Math.Min(Math.Floor(LayoutGridTicks(maxPitchMm, gridMm)),
                                 Math.Floor((right - left) / (count - 1)));
                if (steps < Math.Ceiling(LayoutGridTicks(minPitchMm, gridMm)))
                    throw new ArgumentException("The minimum grid pitch does not fit. Split the columns across pages or enlarge the frame.");
            }
            double span = (count - 1) * steps;
            double centred = Math.Round((usableLeft + usableRight - span) / 2, MidpointRounding.AwayFromZero);
            double start = Math.Max(left, Math.Min(right - span, centred));
            var columns = new double[count];
            for (int i = 0; i < count; i++) columns[i] = (start + i * steps) * gridMm;
            return columns;
        }

        /// <summary>Suggest label orientation and offset in paper mm. Estimate two mm per glyph with side clearance.</summary>
        public static LabelRotation ShouldRotateLabel90(double pitchMm, int labelChars, double thresholdMm = 28)
        {
            RequireLayoutLength(pitchMm, "pitchMm");
            RequireLayoutLength(thresholdMm, "thresholdMm");
            if (labelChars < 0) throw new ArgumentOutOfRangeException("labelChars");
            bool rotate = pitchMm < thresholdMm || 2.0 * labelChars + 4.0 > pitchMm;
            return rotate ? new LabelRotation(true, -2, 0) : new LabelRotation(false, 2, 2);
        }

        /// <summary>
        /// Plate dimensions are physical model mm. Frame dimensions, reservations and outside margins
        /// are paper mm. Add the measured frame's lower-left model coordinates once to the result.
        /// </summary>
        public static PanelScaleLayout SelectOptimalPanelScale(double plateWidthMm, double plateHeightMm,
            double frameWidthMm, double frameHeightMm, double legendPaperWidthMm = 110,
            double leftLabelPaperMm = 24, double marginPaperMm = 8)
        {
            RequireLayoutLength(plateWidthMm, "plateWidthMm");
            RequireLayoutLength(plateHeightMm, "plateHeightMm");
            RequireLayoutLength(frameWidthMm, "frameWidthMm");
            RequireLayoutLength(frameHeightMm, "frameHeightMm");
            RequireLayoutLength(legendPaperWidthMm, "legendPaperWidthMm", true);
            RequireLayoutLength(leftLabelPaperMm, "leftLabelPaperMm", true);
            RequireLayoutLength(marginPaperMm, "marginPaperMm", true);
            double width = frameWidthMm - 2 * marginPaperMm - leftLabelPaperMm - legendPaperWidthMm;
            double height = frameHeightMm - 2 * marginPaperMm;
            foreach (int scale in new[] { 1, 2, 4, 5, 6, 8, 10, 12, 15, 20 })
            {
                double widthOnPaper = plateWidthMm / scale, heightOnPaper = plateHeightMm / scale;
                if (widthOnPaper > width || heightOnPaper > height) continue;
                double x = (marginPaperMm + leftLabelPaperMm + (width - widthOnPaper) / 2) * scale;
                double y = (marginPaperMm + (height - heightOnPaper) / 2) * scale;
                double legendX = (frameWidthMm - marginPaperMm - legendPaperWidthMm) * scale;
                double legendY = y + plateHeightMm;
                if (!FiniteLayoutValue(x) || !FiniteLayoutValue(y) ||
                    !FiniteLayoutValue(legendX) || !FiniteLayoutValue(legendY))
                    throw new ArgumentException("The frame coordinates exceed the range of model millimetres.");
                return new PanelScaleLayout(scale, x, y, legendX, legendY);
            }
            throw new ArgumentException("No standard panel scale fits the plate, labels and legend. Use a larger frame or split the layout.");
        }
    }
}
