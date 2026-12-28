using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The dungeons whose way in asked for more than their key: their guardian also stands where anybody gets to
    /// (content/ascendia/open_dungeons.json; owner, 2026-12-28).
    /// </summary>
    public static class OpenDungeons
    {
        public const string File = "ascendia/open_dungeons.json";

        internal sealed record Doorstep(int Dungeon, int Npc, long Map, int Cell, int Orientation, bool OwnExit = false, int[]? ExitFor = null);
        private sealed record Listing(List<Doorstep> Doorsteps);

        private static readonly JsonSerializerOptions Json = new()
        {
            PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        };

        private static Lazy<IReadOnlyList<Doorstep>> _all = new(Read);

        internal static IReadOnlyList<Doorstep> All => _all.Value;

        /// <summary>The dungeons that NPC keeps on that map, away from their own door.</summary>
        internal static IEnumerable<int> KeptBy(int npc, long map) => All.Where(d => d.Map == map && d.Npc == npc).Select(d => d.Dungeon);

        /// <summary>The map that dungeon's guardian also stands on, or 0.</summary>
        internal static long MapOf(int dungeon) => All.FirstOrDefault(d => d.Dungeon == dungeon)?.Map ?? 0;

        /// <summary>Where that dungeon lets out: before its guardian's second place, or 0 for its own way out.</summary>
        internal static long WayOut(int dungeon)
            => All.FirstOrDefault(d => d.Dungeon == dungeon) is { OwnExit: false } row && MapManager.GetMapInfo(row.Map) != null ? row.Map : 0;

        /// <summary>The room past the boss that a quest of somebody in the winning team needs, or 0.</summary>
        internal static long QuestExit(DungeonManager.Dungeon dungeon, FightInstance? fight)
            => fight != null && All.FirstOrDefault(d => d.Dungeon == dungeon.Id)?.ExitFor is { } quests
               && ShortDungeons.QuestsOf(fight, quests).Count > 0 ? dungeon.ExitMapId : 0;

        /// <summary>The guardians to place beside the original game's, one for all the dungeons he keeps on a map.</summary>
        internal static IEnumerable<Doorstep> Guardians => All.DistinctBy(d => (d.Npc, d.Map));

        private static IReadOnlyList<Doorstep> Read()
        {
            string path = Paths.ContentFile(File);
            try { return System.IO.File.Exists(path) ? Parse(System.IO.File.ReadAllText(path)) : []; }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[Ascendia] {File} could not be read, so those dungeons keep only their own door: {ex.Message}");
                return [];
            }
        }

        internal static IReadOnlyList<Doorstep> Parse(string text) => JsonSerializer.Deserialize<Listing>(text, Json)?.Doorsteps ?? [];

        internal static void UseForTests(IReadOnlyList<Doorstep>? rows)
            => _all = rows == null ? new(Read) : new(() => rows);
    }
}
