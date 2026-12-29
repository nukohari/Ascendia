using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>The level that wearing some of the game's own items asks in place of the game's: content/ascendia/item_levels.json, which JondoFix reads too.</summary>
    internal static class ItemLevels
    {
        internal const string File = "ascendia/item_levels.json";

        private sealed record Listed(IReadOnlyDictionary<int, int> Levels);

        private static readonly Lazy<IReadOnlyDictionary<int, int>> _levels = new(() => Parse(System.IO.File.ReadAllText(Paths.ContentFile(File))));

        /// <summary>The level of that template; null for one the file does not name, and on a server without Ascendia's items (AscendedMonsters).</summary>
        internal static int? Of(int item) => AscendedMonsters.Enabled && _levels.Value.TryGetValue(item, out int level) ? level : null;

        internal static IReadOnlyDictionary<int, int> Parse(string text)
        {
            var levels = JsonSerializer.Deserialize<Listed>(text, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })?.Levels;
            // The client keeps a level in a byte.
            if (levels is not { Count: > 0 } || levels.Any(l => l.Key <= 0 || l.Value is < 1 or > 200))
                throw new InvalidDataException("The items' levels have something missing or out of range.");
            return levels;
        }
    }
}
