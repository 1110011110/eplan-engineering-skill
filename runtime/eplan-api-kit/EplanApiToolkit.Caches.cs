using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Web.Script.Serialization;
using Eplan.EplApi.Base;
using Eplan.EplApi.DataModel;
using Eplan.EplApi.DataModel.MasterData;

namespace EplanEngineering.Runtime
{
    public static partial class EplanApiToolkit
    {
        public static class SymbolVariantCache
        {
            private static readonly ConditionalWeakTable<Project, Dictionary<Tuple<string, string, int>, SymbolVariant>>
                Projects = new ConditionalWeakTable<Project, Dictionary<Tuple<string, string, int>, SymbolVariant>>();

            public static SymbolVariant Get(Project project, string library, string symbol, int variant)
            {
                if (project == null || !project.IsValid)
                    throw new ArgumentException("A live project is required.", "project");
                var variants = Projects.GetOrCreateValue(project);
                var key = Tuple.Create(library, symbol, variant);
                SymbolVariant result;
                if (variants.TryGetValue(key, out result) && result.IsValid)
                    return result;
                var libraryObject = project.SymbolLibraries.SingleOrDefault(item =>
                    String.Equals(item.Name, library, StringComparison.OrdinalIgnoreCase));
                if (libraryObject == null)
                    throw new ArgumentException("Symbol library is absent from the project: " + library, "library");
                var symbolObject = libraryObject.Symbols.SingleOrDefault(item =>
                    String.Equals(item.Name, symbol, StringComparison.OrdinalIgnoreCase));
                result = symbolObject == null ? null : symbolObject.Variants.SingleOrDefault(item => item.VariantNr == variant);
                if (result == null)
                    throw new ArgumentException("The requested symbol variant is absent: " + library + ":" + symbol + ":" + variant);
                variants[key] = result;
                return result;
            }

            public static void Clear(Project project)
            {
                Projects.Remove(project);
            }
        }

        public sealed class MacroOriginOffsetCache
        {
            private readonly Dictionary<MacroKey, PointD> values = new Dictionary<MacroKey, PointD>();

            public sealed class CacheFile
            {
                public int schemaVersion { get; set; }
                public CacheEntry[] entries { get; set; }
            }

            public sealed class CacheEntry
            {
                public string part { get; set; }
                public string variant { get; set; }
                public int macroVariant { get; set; }
                public bool alignToLeft { get; set; }
                public string macroSha256 { get; set; }
                public double offsetX { get; set; }
                public double offsetY { get; set; }
            }

            private sealed class MacroKey : IEquatable<MacroKey>
            {
                private readonly Tuple<string, string, int, bool, string> value;

                public MacroKey(string part, string variant, int macroVariant, bool alignToLeft, string macroSha256)
                {
                    if (String.IsNullOrWhiteSpace(part) || String.IsNullOrWhiteSpace(variant) || macroVariant < 0)
                        throw new ArgumentException("Part number, variant and a nonnegative macro variant are required.");
                    string hash = (macroSha256 ?? "").ToLowerInvariant();
                    if (hash.Length != 0 && (hash.Length != 64 || hash.Any(character => !Uri.IsHexDigit(character))))
                        throw new ArgumentException("Macro SHA-256 must be 64 hexadecimal characters.", "macroSha256");
                    value = Tuple.Create(part, variant, macroVariant, alignToLeft, hash);
                }

                public bool Equals(MacroKey other) { return other != null && value.Equals(other.value); }
                public override bool Equals(object other) { return Equals(other as MacroKey); }
                public override int GetHashCode() { return value.GetHashCode(); }

                public CacheEntry WithOffset(PointD offset)
                {
                    return new CacheEntry
                    {
                        part = value.Item1, variant = value.Item2, macroVariant = value.Item3,
                        alignToLeft = value.Item4, macroSha256 = value.Item5, offsetX = offset.X, offsetY = offset.Y
                    };
                }
            }

            public bool TryGet(string part, string variant, int macroVariant, bool alignToLeft, string macroSha256, out PointD value)
            {
                return values.TryGetValue(new MacroKey(part, variant, macroVariant, alignToLeft, macroSha256), out value);
            }

            public void Set(string part, string variant, int macroVariant, bool alignToLeft, string macroSha256, PointD value)
            {
                if (Double.IsInfinity(value.X) || Double.IsInfinity(value.Y) || Double.IsNaN(value.X) || Double.IsNaN(value.Y))
                    throw new ArgumentException("An offset must have finite coordinates.", "value");
                values[new MacroKey(part, variant, macroVariant, alignToLeft, macroSha256)] = value;
            }

            public static MacroOriginOffsetCache Load(string path)
            {
                var cache = new MacroOriginOffsetCache();
                if (!File.Exists(path))
                    return cache;
                var file = new JavaScriptSerializer().Deserialize<CacheFile>(File.ReadAllText(path, Encoding.UTF8));
                if (file == null || file.schemaVersion != 1 || file.entries == null)
                    throw new InvalidDataException("Unsupported macro offset cache format.");
                foreach (var entry in file.entries)
                {
                    PointD prior;
                    if (entry == null || cache.TryGet(entry.part, entry.variant, entry.macroVariant,
                        entry.alignToLeft, entry.macroSha256, out prior))
                        throw new InvalidDataException("An offset cache entry is missing or duplicated.");
                    cache.Set(entry.part, entry.variant, entry.macroVariant, entry.alignToLeft, entry.macroSha256,
                        new PointD(entry.offsetX, entry.offsetY));
                }
                return cache;
            }

            public void Save(string path)
            {
                path = Path.GetFullPath(path);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temporary = path + "." + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture) + ".tmp";
                try
                {
                    var entries = values.Select(item => item.Key.WithOffset(item.Value))
                        .OrderBy(item => item.part, StringComparer.Ordinal).ThenBy(item => item.variant, StringComparer.Ordinal)
                        .ThenBy(item => item.macroVariant).ThenBy(item => item.alignToLeft)
                        .ThenBy(item => item.macroSha256, StringComparer.Ordinal).ToArray();
                    var file = new CacheFile { schemaVersion = 1, entries = entries };
                    File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(file) + Environment.NewLine, new UTF8Encoding(false));
                    if (File.Exists(path))
                        File.Replace(temporary, path, null);
                    else
                        File.Move(temporary, path);
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
        }
    }
}
