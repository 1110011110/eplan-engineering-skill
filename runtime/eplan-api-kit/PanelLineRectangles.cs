using System;
using System.Collections.Generic;

namespace EplanEngineering.Runtime
{
    internal static class PanelLineRectangles
    {
        // One invocation per drawing layer. Index equal spans so densely populated
        // panels do not require enumerating combinations of four unrelated lines.
        internal static IEnumerable<PanelShapeBounds> Find(IEnumerable<Tuple<double, double, double, double>> lines)
        {
            var horizontal = new Dictionary<Tuple<double, double>, HashSet<double>>();
            var vertical = new Dictionary<double, HashSet<Tuple<double, double>>>();
            foreach (var line in lines)
            {
                // Snapping to a hundredth of a drawing millimetre removes native float noise.
                double x0 = Math.Round(line.Item1, 2), y0 = Math.Round(line.Item2, 2);
                double x1 = Math.Round(line.Item3, 2), y1 = Math.Round(line.Item4, 2);
                if (x0 == x1 && y0 != y1)
                {
                    HashSet<Tuple<double, double>> spans;
                    if (!vertical.TryGetValue(x0, out spans)) vertical[x0] = spans = new HashSet<Tuple<double, double>>();
                    spans.Add(Tuple.Create(Math.Min(y0, y1), Math.Max(y0, y1)));
                }
                if (y0 == y1 && x0 != x1)
                {
                    var span = Tuple.Create(Math.Min(x0, x1), Math.Max(x0, x1));
                    HashSet<double> heights;
                    if (!horizontal.TryGetValue(span, out heights)) horizontal[span] = heights = new HashSet<double>();
                    heights.Add(y0);
                }
            }
            foreach (var pair in horizontal)
            {
                if (pair.Value.Count < 2) continue;
                HashSet<Tuple<double, double>> left, right;
                if (!vertical.TryGetValue(pair.Key.Item1, out left) || !vertical.TryGetValue(pair.Key.Item2, out right))
                    continue;
                var smaller = left.Count <= right.Count ? left : right;
                var other = smaller == left ? right : left;
                foreach (var span in smaller)
                    if (other.Contains(span) && pair.Value.Contains(span.Item1) && pair.Value.Contains(span.Item2))
                        yield return new PanelShapeBounds(pair.Key.Item1, span.Item1, pair.Key.Item2, span.Item2);
            }
        }
    }
}
