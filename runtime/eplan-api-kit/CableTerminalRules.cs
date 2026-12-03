using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EplanEngineering.Runtime
{
    internal static class CableTerminalRules
    {
        private static readonly Regex Designation = new Regex(@"^(?:(?:[A-Z][A-Z0-9]*[_.-]|[A-Z]+[0-9]+))?[0-9]*(PEN|PE|N)(?:[.:-]?[0-9]+)?$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        internal static IEnumerable<KeyValuePair<string, string>> MissingCables(IEnumerable<KeyValuePair<string, string>> planned,
            IEnumerable<string> nativeMainCables)
        {
            var native = new HashSet<string>(nativeMainCables, StringComparer.OrdinalIgnoreCase);
            return planned.Where(row => !native.Contains(row.Value)).Distinct();
        }

        internal static string ConductorRole(string text)
        {
            var m = Designation.Match((text ?? "").Trim());
            if (!m.Success) return "";
            return m.Groups[1].Value.Equals("N", StringComparison.OrdinalIgnoreCase) ? "N" : "PE";
        }

        internal static string[] TerminalTextRoles(string text)
        {
            // Use an exact functional designation. Descriptions of adjacent terminals and free notes are not identity.
            return (text ?? "").Split(';').Select(v => Regex.Replace(v.Trim(), @"^[a-z]{2}_[A-Z]{2}@", ""))
                .Select(v => Regex.Replace(v, @"\s*(?:端子|terminal)$", "", RegexOptions.IgnoreCase).Trim())
                .Select(ConductorRole).Where(role => role.Length != 0).Distinct().ToArray();
        }

        internal static string RoleFailure(string expected, int? nativeStripCount)
        {
            if (expected != "PE" && expected != "N") return null;
            if (!nativeStripCount.HasValue) return "unreadableTerminalStripRoleCount";
            return nativeStripCount.Value > 0 ? null : "missingNativeTerminalRole";
        }

        internal static bool IsStripTerminal(string category)
        {
            return category == "Terminal";
        }
    }
}
