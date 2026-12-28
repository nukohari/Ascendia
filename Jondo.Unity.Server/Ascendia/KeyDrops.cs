using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The dungeon keys that the monsters of the open world drop (content/ascendia/key_drops.json; owner, 2026-12-28). None drops in a
    /// dungeon, so a key is never needed to look for it.
    /// </summary>
    public static class KeyDrops
    {
        public const string File = "ascendia/key_drops.json";

        internal sealed record Row(int Key, int Dungeon, int[] Monsters, int[]? Also = null, double? Percent = null);
        internal sealed record Listing(double Percent, List<Row> Keys);

        private static readonly JsonSerializerOptions Json = new()
        {
            PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        };

        private static readonly object Gate = new();
        private static ILookup<int, (int Key, double Percent)> _byMonster = Index(new(0, []));
        private static DateTime _readAt;
        private static bool _forTests;

        /// <summary>The keys that monster drops on that map, with their chance in percent before what the fight adds.</summary>
        internal static IEnumerable<(int Key, double Percent)> Of(int monster, long map)
            => DungeonManager.IsRoom(map) || Dreams.IsDreamMap(map) ? [] : Current[monster];

        /// <summary>The chance of that key for each of its monsters; 0 for one that does not drop.</summary>
        internal static double PercentOf(int key) => Current.SelectMany(monster => monster).FirstOrDefault(d => d.Key == key).Percent;

        internal static ILookup<int, (int Key, double Percent)> Index(Listing listing)
            => listing.Keys.SelectMany(row => row.Monsters.Concat(row.Also ?? []).Distinct().Select(m => (Monster: m, row.Key, Percent: row.Percent ?? listing.Percent)))
                .Where(d => d.Percent > 0).ToLookup(d => d.Monster, d => (d.Key, d.Percent));

        internal static Listing Parse(string text) => JsonSerializer.Deserialize<Listing>(text, Json) is { Keys: not null } listing ? listing : new(0, []);

        internal static void UseForTests(Listing? listing)
        {
            lock (Gate)
            {
                _forTests = listing != null;
                _readAt = default;
                if (listing != null) _byMonster = Index(listing);
            }
        }

        /// <summary>The file as it is now, and the last good one while it cannot be read.</summary>
        private static ILookup<int, (int Key, double Percent)> Current
        {
            get
            {
                lock (Gate)
                {
                    if (_forTests) return _byMonster;
                    string path = Paths.ContentFile(File);
                    var written = System.IO.File.GetLastWriteTimeUtc(path);
                    if (written == _readAt) return _byMonster;
                    _readAt = written;
                    try { _byMonster = Index(Parse(System.IO.File.ReadAllText(path))); }
                    catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                    {
                        Console.WriteLine($"[Ascendia] {File} could not be read: {ex.Message}");
                    }
                    return _byMonster;
                }
            }
        }
    }
}
