using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.HEServices;

namespace EplanEngineering.Runtime
{
    public static partial class EplanStandardGenerators
    {
        // All rectangles use page coordinates [left, bottom, right, top]. The middle candidate is
        // tried first, with side columns available near the page edge and around fixed annotations.
        private static double[] FindInterruptionLabelBox(PointD anchor, double width, double height, bool below,
            double[] frame, IList<double[]> occupied)
        {
            for (int level = 0; level <= occupied.Count + 1; level++)
            {
                foreach (bool down in new[] { below, !below })
                {
                    double gap = 3.5 + level * (height + 1.5);
                    double bottom = down ? anchor.Y - gap - height : anchor.Y + gap;
                    foreach (double left in new[] { anchor.X - width / 2, anchor.X + 2, anchor.X - 2 - width })
                    {
                        double[] box = { left, bottom, left + width, bottom + height };
                        if (frame != null && (box[0] < frame[0] || box[1] < frame[1] ||
                            box[2] > frame[2] || box[3] > frame[3])) continue;
                        if (!occupied.Any(other => box[0] < other[2] + 1 && box[2] > other[0] - 1 &&
                                                  box[1] < other[3] + 1 && box[3] > other[1] - 1)) return box;
                    }
                }
            }
            return null;
        }

        private static void FitInterruptionReferenceLabels(Drawing drawing)
        {
            var inputs = Table(drawing.Spec.Value, "placements").Where(r => drawing.Functions.ContainsKey(Name(r, "id")))
                .Select(r => new { Row = r, Point = drawing.Functions[Name(r, "id")] as InterruptionPoint })
                .Where(r => r.Point != null).ToArray();
            var candidates = inputs.Where(r => Name(r.Row, "labelStyle").Length == 0 &&
                (r.Point.IsStarSource || Integer(r.Row, "endpointCount", 0) >= 3 ||
                 inputs.Any(n => !n.Point.Equals(r.Point) && Math.Abs(n.Point.Location.X - r.Point.Location.X) < 24 &&
                                                          Math.Abs(n.Point.Location.Y - r.Point.Location.Y) < 12)))
                .OrderByDescending(r => Integer(r.Row, "endpointCount", 0))
                .ThenByDescending(r => r.Point.Location.Y).ThenBy(r => r.Point.Location.X).ToArray();
            if (candidates.Length == 0) return;
            var candidateIds = new HashSet<string>(candidates.Select(r => Id(r.Point)), StringComparer.Ordinal);
            var occupied = drawing.PathSegments.Select(s => new[] {
                Math.Min(s.Item1.X, s.Item2.X), Math.Min(s.Item1.Y, s.Item2.Y),
                Math.Max(s.Item1.X, s.Item2.X), Math.Max(s.Item1.Y, s.Item2.Y)
            }).ToList();
            // Preserve the specified locations of wires and neighboring devices, including authored labels.
            foreach (var item in drawing.Page.AllPlacements.OfType<SymbolReference>().Where(s => s.IsValid && s.IsPlaced))
            {
                if (item is LocationBox) continue; // a grouping boundary can legitimately contain the reference
                if (candidateIds.Contains(Id(item)))
                {
                    var p = item.Location;
                    occupied.Add(new[] { p.X - 1, p.Y - 1, p.X + 1, p.Y + 1 });
                    continue;
                }
                var bounds = item.GetBoundingBox();
                if (bounds != null && bounds.Length >= 2)
                    occupied.Add(new[] { bounds[0].X, bounds[0].Y, bounds[1].X, bounds[1].Y });
                // The 2025 property API has no absolute-bounds overload. The styled IP name and
                // cross-reference are undocked offsets, so use only the measured width and height
                // from the property box and translate its justified anchor from the owning symbol.
                if (!(item is InterruptionPoint)) continue;
                foreach (var label in item.PropertyPlacements.Where(p => p.IsVisible && !p.IsDocked))
                {
                    PointD[] extent;
                    try { extent = label.GetBoundingBox(); }
                    catch (InvalidOperationException) { continue; } // An ungenerated/empty cross-reference has no glyphs yet.
                    if (extent == null || extent.Length < 2) continue;
                    double w = extent[1].X - extent[0].X, h = extent[1].Y - extent[0].Y;
                    if (w <= 0 || h <= 0) continue;
                    double x = item.Location.X + label.Location.X, y = item.Location.Y + label.Location.Y;
                    if (!Near(label.Rotation, 0))
                    {
                        occupied.Add(new[] { x - w, y - h, x + w, y + h });
                        continue;
                    }
                    string justification = label.Justification.ToString();
                    if (justification.EndsWith("Right", StringComparison.Ordinal)) x -= w;
                    else if (justification.EndsWith("Center", StringComparison.Ordinal)) x -= w / 2;
                    if (justification.StartsWith("Top", StringComparison.Ordinal)) y -= h;
                    else if (justification.StartsWith("Middle", StringComparison.Ordinal) ||
                             justification.StartsWith("Center", StringComparison.Ordinal)) y -= h / 2;
                    occupied.Add(new[] { x, y, x + w, y + h });
                }
            }
            double[] frame = EplanProjectCli.VerifiedDrawingBounds(drawing.Page);
            foreach (var r in candidates)
            {
                var ip = r.Point;
                string tag = First(r.Row, "tag", "name");
                if (tag.Length == 0) tag = ip.Name;
                int endCount = Math.Max(2, Integer(r.Row, "endpointCount", 2));
                double width = Math.Max(24, Math.Max(tag.Length * 1.7, drawing.Spec.Name.Length * 1.5 + 5));
                // Star sources normally show one reference. Reserve multiple lines only when the
                // actual display property requests the whole list; do not clip a long native cross-reference.
                bool showAll = ip.Properties.INTERRUPTIONPOINT_SHOWALLCROSSREFERENCES;
                double height = 4 + 2.5 * (showAll ? endCount - 1 : 1);
                bool below = ip.SymbolVariant.ConnectionPoints[0].Direction == PinBase.Directions.Up;
                var box = FindInterruptionLabelBox(ip.Location, width, height, below, frame, occupied);
                if (box == null)
                    throw new ArgumentException("Reserve space beside the native interruption references or split the page: " + ip.Name);
                occupied.Add(box);
                // Keep the native tag and clickable cross-reference, including the original star-source settings.
                ApplyInterruptionLabelStyle(ip, "below");
                double dx = (box[0] + box[2]) / 2 - ip.Location.X, dy = box[3] - ip.Location.Y;
                foreach (var property in ip.PropertyPlacements)
                {
                    if (property.DisplayedProperty.AsInt == 20010)
                        property.Location = new PointD(dx, dy);
                    if (property.DisplayedProperty.AsInt == 24301)
                    {
                        property.Location = new PointD(dx, dy - 3.2);
                        property.AlignmentBoxFixedWidth = true;
                        property.AlignmentBoxWidth = width;
                        property.AlignmentBoxFixedHeight = false;
                    }
                }
            }
        }

        // Logical Connection endpoints stop at physical functions, skipping BP/BPIN.
        // GraphicalConnections returns native pin-to-pin auto-connecting segments,
        // including those through EPLAN corner and tee symbols.
        private sealed class LocalWireGraph
        {
            private readonly EplanProjectCli.ConnectedGroups groups = new EplanProjectCli.ConnectedGroups();
            private readonly HashSet<string> interruptions = new HashSet<string>(StringComparer.Ordinal);
            private readonly HashSet<string> physical = new HashSet<string>(StringComparer.Ordinal);

            internal LocalWireGraph(Page page)
            {
                var symbols = page.AllPlacements.OfType<SymbolReference>().Where(s => s.IsValid).ToArray();
                foreach (var point in symbols.OfType<InterruptionPoint>())
                    interruptions.Add(Key(point, 0));
                if (interruptions.Count == 0) return;
                foreach (var symbol in symbols)
                {
                    string first = null;
                    var variant = symbol.SymbolVariant;
                    string name = variant == null ? "" : variant.SymbolName;
                    bool junction = name == "CO" || (symbol.GetType() == typeof(SymbolReference) &&
                        name.Length == 4 && name[0] == 'T' && name.Skip(1).All(c => "LROU".Contains(c)));
                    foreach (var segment in symbol.GraphicalConnections)
                    {
                        var start = segment.StartSymbolRef;
                        var end = segment.EndSymbolRef;
                        if (start == null || end == null) continue;
                        string a = Key(start, segment.StartConnectionPoint.Index);
                        string b = Key(end, segment.EndConnectionPoint.Index);
                        groups.Join(a, b);
                        if (start is Function && !(start is ConnectionDefinitionPoint) && !(start is Cable)) physical.Add(a);
                        if (end is Function && !(end is ConnectionDefinitionPoint) && !(end is Cable)) physical.Add(b);
                        if (!junction) continue;
                        string port = start.Equals(symbol) ? a : end.Equals(symbol) ? b : null;
                        if (port == null) continue;
                        if (first == null) first = port;
                        else groups.Join(first, port);
                    }
                }
            }

            internal bool RoutedInterruption(string a, string b)
            {
                return (interruptions.Contains(a) || interruptions.Contains(b)) && groups.Root(a) == groups.Root(b);
            }

            internal IEnumerable<string> PhysicalPins(InterruptionPoint point)
            {
                string root = groups.Root(Key(point, 0));
                return physical.Where(pin => groups.Root(pin) == root);
            }
        }

        private static string Key(SymbolReference item, int index)
        {
            return Id(item) + ":" + index.ToString(Invariant);
        }

        private static void VerifyPublishedInterruptionRoutes(Project project, List<PageOutcome> pages)
        {
            var requested = pages.Where(row => row.state.StartsWith("generated", StringComparison.Ordinal))
                .ToDictionary(row => row.page, StringComparer.OrdinalIgnoreCase);
            if (requested.Count == 0) return;
            var points = project.Pages.SelectMany(page => page.AllPlacements.OfType<InterruptionPoint>())
                .Where(ip => ip.IsValid && ip.IsPlaced).ToArray();
            var examined = new HashSet<string>(points.Where(ip => requested.ContainsKey(ip.Page.Name)).Select(ip => ip.Name),
                StringComparer.Ordinal);
            if (examined.Count == 0) return;
            new Generate().Connections(project);
            var participants = points.Where(ip => examined.Contains(ip.Name)).ToArray();
            var graphs = participants.Select(ip => ip.Page).GroupBy(p => p.Name)
                .ToDictionary(g => g.Key, g => new LocalWireGraph(g.First()), StringComparer.Ordinal);
            var wires = new DMObjectsFinder(project).GetConnections(null)
                .Where(c => c.IsValid && !c.IsTemplate && c.StartSymbolReference != null && c.EndSymbolReference != null &&
                    c.StartSymbolReference.Page != null && c.EndSymbolReference.Page != null &&
                    (c.RepresentationType.ToString() == "Circuit" || c.RepresentationType.ToString() == "CircuitSingleLine"))
                .SelectMany(c => {
                    string a = Key(c.StartSymbolReference, c.StartIndex), b = Key(c.EndSymbolReference, c.EndIndex);
                    return new[] { Tuple.Create(a, b), Tuple.Create(b, a) };
                }).ToLookup(wire => wire.Item1, wire => wire.Item2, StringComparer.Ordinal);
            foreach (var group in participants.GroupBy(ip => ip.Name))
            {
                var localPins = group.Select(ip => new HashSet<string>(graphs[ip.Page.Name].PhysicalPins(ip), StringComparer.Ordinal))
                    .ToArray();
                // Same-sheet continuations are legitimate too. Project-level topology
                // validation separately requires a true cross-sheet group on multi-page designs.
                if (TopologyRules.ConnectedInterruptionGroup(localPins, wires))
                    continue;
                foreach (string name in group.Select(ip => ip.Page.Name).Distinct())
                {
                    PageOutcome row;
                    if (!requested.TryGetValue(name, out row)) continue;
                    row.unresolvedItems.Add("Interruption " + group.Key +
                        " needs live conductors on every participating page and a native logical connection between the remote physical pins.");
                    row.state = "generated-with-unresolved-items";
                }
            }
        }
    }
}
