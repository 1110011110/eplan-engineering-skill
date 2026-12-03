using System;
using System.Collections.Generic;
using System.Linq;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.EObjects;

namespace EplanEngineering.Runtime
{
    public static partial class EplanStandardGenerators
    {
        internal static IEnumerable<KeyValuePair<string, string>> PlannedCableTags(IDictionary<string, object> spec)
        {
            if (spec == null) yield break;
            foreach (var page in ApprovedSpecPages(spec))
            {
                var value = page.Value;
                var bundles = Table(value, "harnesses").Concat(Table(value, "valveCables"))
                    .Concat(Table(Object(value, "circuitTopology"), "valveCables"));
                var networks = Table(value, "links").Concat(OptionalRoutes(value, "networkPorts"));
                var drawing = new Drawing { Spec = page };
                foreach (string tag in bundles.Select(row => Name(row, "tag"))
                    .Concat(networks.Select(row => Name(row, "cableTag"))).Where(t => !String.IsNullOrWhiteSpace(t)))
                    yield return new KeyValuePair<string, string>(page.Name, drawing.Tag(tag));
            }
        }
    }

    public static partial class EplanProjectCli
    {
        private static object[] MissingPlannedCablesGate(IDictionary<string, object> spec, Function[] functions)
        {
            var actual = functions.OfType<Cable>().Where(c => c.IsMainFunction && Symbol(c) == "CABDL")
                .Select(c => c.Name);
            return CableTerminalRules.MissingCables(EplanStandardGenerators.PlannedCableTags(spec), actual).Select(row =>
                (object)new { page = row.Key, cableTag = row.Value, reason = "missingPlannedNativeCable",
                    repairHint = "Place the planned native CABDL main cable under its exact structured device tag and assign its conductors." })
                .ToArray();
        }

        private static object[] TerminalRoleGate(Function[] functions, Connection[] wires)
        {
            var direct = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var wire in wires.Where(w => w.IsValid && !w.IsTemplate &&
                R05GateRules.IsSchematicType(Read(() => w.RepresentationType))))
            {
                var ends = new[] { wire.StartSymbolReference, wire.EndSymbolReference };
                if (ends.Any(e => e == null || !e.IsValid || !e.IsPlaced)) continue;
                var terminals = ends.OfType<Terminal>().ToArray();
                if (terminals.Length == 0) continue;
                var roles = new[] { CableTerminalRules.ConductorRole(Read(() => wire.Properties.POTENTIAL_NAME)),
                    CableTerminalRules.ConductorRole(Read(() => wire.StartPin.PinPotential)),
                    CableTerminalRules.ConductorRole(Read(() => wire.EndPin.PinPotential)) };
                foreach (var term in terminals)
                {
                    HashSet<string> found;
                    if (!direct.TryGetValue(Id(term), out found)) direct[Id(term)] = found = new HashSet<string>();
                    found.UnionWith(roles.Where(role => role.Length != 0));
                }
            }
            var findings = new List<object>();
            // EPLAN exposes PLC/network connection points through Terminal too; strip totals apply only to
            // functions with the electrical Terminal category, including genuine terminals with a missing strip.
            var placed = functions.OfType<Terminal>().Where(t => IsNativeSchematic(t.Page.PageType) && !IsSpare(t) &&
                CableTerminalRules.IsStripTerminal(Read(() => t.FunctionCategory)));
            foreach (var terminal in placed)
            {
                string designation = Read(() => terminal.Properties.FUNC_PINORTERMINALNUMBER);
                var nameRole = CableTerminalRules.ConductorRole(designation);
                var textRole = CableTerminalRules.TerminalTextRoles(Read(() => terminal.Properties.FUNC_TEXT));
                HashSet<string> connected;
                if (!direct.TryGetValue(Id(terminal), out connected)) connected = new HashSet<string>();
                var required = new HashSet<string>(connected.Concat(textRole));
                if (nameRole.Length != 0) required.Add(nameRole);
                if (required.Count == 0) continue;
                // EPLAN's own strip counters handle distributed and multi-level terminals, and count PEN under PE.
                var strip = terminal.TerminalStrip;
                bool known = strip != null && strip.IsValid;
                foreach (var role in required)
                {
                    string value = !known ? "" : role == "N" ? Read(() => strip.Properties.TERMINALSTRIP_COUNTOFN) :
                        Read(() => strip.Properties.TERMINALSTRIP_COUNTOFPE);
                    int count;
                    int? native = Int32.TryParse(value, out count) ? (int?)count : null;
                    string reason = CableTerminalRules.RoleFailure(role, native);
                    if (reason == null) continue;
                    findings.Add(new { page = terminal.Page.Name, terminal = terminal.Name, strip = known ? strip.Name : "",
                        designation, expectedRole = role, nativeStripCount = native, nativeCountProperty = role == "PE" ? 35004 : 35003,
                        nativeDefinition = Read(() => terminal.FunctionDefinition.Name), mainTerminal = terminal.IsMainTerminal,
                        nativePinRoles = terminal.Pins.Select(p => Read(() => p.PinPotential)).Distinct().ToArray(),
                        roleFromDesignation = nameRole == role, roleFromText = textRole.Contains(role), roleFromConnection = connected.Contains(role),
                        reason, repairHint = "Verify the physical terminal role and assign its correct native function definition; regenerate and read the strip's N/PE count." });
                }
            }
            return findings.ToArray();
        }
    }
}
