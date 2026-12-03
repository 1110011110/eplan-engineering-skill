using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;
using Eplan.EplApi.HEServices;

namespace EplanEngineering.Runtime
{
    public static partial class EplanStandardGenerators
    {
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
