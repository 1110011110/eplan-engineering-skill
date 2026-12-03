using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EplanEngineering.Runtime
{
    internal sealed class SafetyPin
    {
        internal string Page, Owner, Name, Peer;
    }

    internal sealed class SafetyRoute
    {
        internal string Channel, From, To;
    }

    internal static class TopologyRules
    {
        internal static bool InCircuitBand(int number) { return number >= 10 && number <= 749; }

        internal static string CrossPageFailure(int circuits, int points, bool crossPage)
        {
            if (circuits < 3 || crossPage) return null;
            return points == 0 ? "missingInterruptionPoints" : "noCrossPageInterruptionGroup";
        }

        internal static bool MalformedTag(string tag) { return tag != null && tag.Contains("+-"); }

        internal static bool IsSafetyPage(int number, string title, bool planned)
        {
            return planned || (number >= 600 && number <= 699) || Regex.IsMatch(title ?? "",
                @"安全|急停|緊急停止|emergency[ -]?stop|\be[ -]?stop\b|\bsafety\b|sicherheits|not[- ]?halt",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        // Each row describes the two channels of one device. Contact paths need both
        // native pins per channel. Active outputs have a single signal pin per channel.
        private static readonly string[][] Channels = {
            new[] { "S11", "S12", "S21", "S22" }, new[] { "11", "12", "21", "22" },
            new[] { "13", "14", "23", "24" }, new[] { "13", "14", "33", "34" },
            new[] { "OSSD1", "OSSD2" }, new[] { "STO1", "STO2" }, new[] { "STOA", "STOB" },
            new[] { "CH1", "CH2" }
        };

        internal static bool HasIndependentChannels(IEnumerable<SafetyPin> pins)
        {
            foreach (var device in pins.GroupBy(p => p.Owner, StringComparer.OrdinalIgnoreCase))
            {
                var peers = device.ToLookup(p => p.Name, p => p.Peer, StringComparer.OrdinalIgnoreCase);
                foreach (var pattern in Channels)
                {
                    if (pattern.Any(name => !peers.Contains(name))) continue;
                    // All named pins must reach different physical peer pins. Branches are
                    // allowed, but a shared target pin shorts the channels or bridges a contact.
                    var visited = new HashSet<string>(StringComparer.Ordinal);
                    if (pattern.All(name => peers[name].Distinct(StringComparer.Ordinal).All(visited.Add)))
                        return true;
                }
            }
            return false;
        }

        internal static bool MatchesReviewedChannels(SafetyPin[] pins, IEnumerable<SafetyRoute> routes)
        {
            var channels = routes.GroupBy(r => r.Channel, StringComparer.OrdinalIgnoreCase).ToArray();
            if (channels.Length < 2) return false;
            var edges = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pins)
            {
                string local = p.Owner + "|" + p.Name;
                edges.Add(local + ">" + p.Peer);
                edges.Add(p.Peer + ">" + local);
            }
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> sharedDevice = null;
            foreach (var channel in channels)
            {
                if (channel.Any(r => r.From == null || r.To == null || !edges.Contains(r.From + ">" + r.To))) return false;
                var ends = channel.SelectMany(r => new[] { r.From, r.To }).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (!ends.All(used.Add)) return false;
                var signalOwners = new HashSet<string>(pins.Where(p => ends.Contains(p.Owner + "|" + p.Name,
                    StringComparer.OrdinalIgnoreCase) && !Regex.IsMatch(p.Name.Trim(),
                    @"^(?:[+-]|[+-]?24V(?:DC)?|0V(?:DC)?|A[12]|L[+-]?|N|PE|COM|GND|VCC|M)$", RegexOptions.IgnoreCase))
                    .Select(p => p.Owner), StringComparer.OrdinalIgnoreCase);
                if (sharedDevice == null) sharedDevice = signalOwners;
                else sharedDevice.IntersectWith(signalOwners);
            }
            return sharedDevice != null && sharedDevice.Count != 0;
        }
    }
}
