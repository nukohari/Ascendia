using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Client;
using Jondo.Unity.World.Maps;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// JondoFix's dungeon window (AscendiaDungeons.cs): every dungeon of the game, and the trip to the door of one, free and from
    /// anywhere (owner, 2026-12-28). It only leads to the door: the key and the level are asked there as ever.
    /// </summary>
    internal static class DungeonTravel
    {
        public const string File = "ascendia/dungeon_window.json";

        internal sealed record Season(int Event, string Said, int[] Dungeons);
        internal sealed record Figures(int[] Hidden, Dictionary<int, string> Names, Season[] Seasons, Dictionary<int, string> Notes, Dictionary<int, int> Portraits);

        /// <param name="Level">The one it is made for; <paramref name="From"/> is the one its door asks.</param>
        /// <param name="Bosses">Its own, and those it lets one choose.</param>
        /// <param name="Portrait">The monster whose picture stands for it: the file's, or the first of its bosses; 0 for one without any.</param>
        /// <param name="Beaten">The monsters of <paramref name="Bosses"/>.</param>
        internal sealed record Entry(int Id, string Name, int Level, int From, long Map, int X, int Y, string Area, IReadOnlyList<string> Bosses, int Portrait, IReadOnlyList<int> Beaten);

        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
        private static readonly object Gate = new();
        private static Figures _figures = new([], [], [], [], []);
        private static DateTime _readAt;

        private static readonly Lazy<(Dictionary<string, string> Dungeons, Dictionary<int, string> Areas)> English = new(ReadEnglish);
        private static readonly Lazy<ClientText?> Texts = new(() => ClientText.Open(Paths.ClientTextFile(ClientText.TagOf(GameLanguage.English)), GameLanguage.English,
            why => Console.WriteLine($"[Ascendia] Dungeon names stay in Spanish: {why}")));

        /// <summary>The file as it is now, and the last good one while it cannot be read.</summary>
        internal static Figures Current
        {
            get
            {
                string path = Paths.ContentFile(File);
                var written = System.IO.File.GetLastWriteTimeUtc(path);
                lock (Gate)
                {
                    if (written == _readAt) return _figures;
                    _readAt = written;
                    try { _figures = JsonSerializer.Deserialize<Figures>(System.IO.File.ReadAllText(path), Json)!; }
                    catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                    {
                        Console.WriteLine($"[Ascendia] {File} could not be read: {ex.Message}");
                    }
                    return _figures;
                }
            }
        }

        // ─── The list ───────────────────────────────────────────────────────────────────

        /// <summary>
        /// Every dungeon with a door in the world, by level. Not the guild's expeditions, which are begun in its hall, nor the
        /// bosses chosen at the end of another dungeon, which are on that one's line.
        /// </summary>
        internal static List<Entry> All()
        {
            var figures = Current;
            var chosen = DungeonManager.All.Values.Select(d => (Dungeon: d, Within: ParentOf(d))).Where(p => p.Within != null)
                .ToLookup(p => p.Within!.Id, p => p.Dungeon);
            return [.. DungeonManager.All.Values
                .Where(d => !figures.Hidden.Contains(d.Id) && Expeditions.CatalogueKey(d.Name) == null && ParentOf(d) == null)
                .Select(d => (Dungeon: d, Map: MapManager.GetMapInfo(DoorOf(d))))
                .Where(d => d.Map != null)
                .Select(d => new Entry(d.Dungeon.Id, NameOf(d.Dungeon), Math.Max(1, Math.Max(d.Dungeon.OptimalLevel, d.Dungeon.MinLevel)), d.Dungeon.MinLevel,
                    d.Map!.MapId, d.Map.PosX, d.Map.PosY, English.Value.Areas.GetValueOrDefault(d.Map.SubAreaId, ""),
                    [.. d.Dungeon.Bosses.Concat(chosen[d.Dungeon.Id].SelectMany(c => c.Bosses)).Distinct().Select(AscendedMonsters.NameOf).Distinct()],
                    figures.Portraits.TryGetValue(d.Dungeon.Id, out int own) ? own : d.Dungeon.Bosses.Concat(chosen[d.Dungeon.Id].SelectMany(c => c.Bosses)).FirstOrDefault(),
                    [.. d.Dungeon.Bosses.Concat(chosen[d.Dungeon.Id].SelectMany(c => c.Bosses)).Distinct()]))
                .OrderBy(e => e.Level).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)];
        }

        /// <summary>The dungeon at whose end this one is chosen, when that is the only way into it; null for one with a door of its own.</summary>
        internal static DungeonManager.Dungeon? ParentOf(DungeonManager.Dungeon dungeon)
            => dungeon.Required.Count > 0 ? null
             : (DungeonManager.ChosenFrom(dungeon) ?? DungeonManager.ColouredTo(dungeon.FirstRoom)) is { } within && within.Id != dungeon.Id ? within : null;

        /// <summary>The map its keeper is on: the one anybody gets to, where he has two.</summary>
        internal static long DoorOf(DungeonManager.Dungeon dungeon)
            => OpenDungeons.MapOf(dungeon.Id) is var open and not 0 && MapManager.GetMapInfo(open) != null ? open : dungeon.EntranceMapId;

        internal static object Window(GameSession me, string said, bool gone = false)
        {
            using var scope = SessionContext.Push(me);
            return new
            {
                said,
                gone,
                level = me.State.CharacterLevel,
                together = DungeonGroups.PlayersWith(me),
                groups = AscendiaBalance.Current.DungeonGroups.Select(g => new { name = g.Name, players = g.Players, experience = g.Experience, drops = g.Drops }),
                dungeons = All().Select(e =>
                {
                    var (door, open) = DoorFor(me, e);
                    var dungeon = DungeonManager.Get(e.Id)!;
                    int key = dungeon.Required.Select(r => r.Item).FirstOrDefault();
                    return new
                    {
                        id = e.Id, name = e.Name, level = e.Level, area = e.Area, x = e.X, y = e.Y, bosses = string.Join(", ", e.Bosses), portrait = e.Portrait, door, open,
                        stars = Math.Clamp(dungeon.Difficulty, 0, 5), keeper = KeeperNameOf(GuardianOf(dungeon, e.Map)), key, percent = key == 0 ? 0 : KeyDrops.PercentOf(key),
                        achievements = GroupPreview.About(e.Beaten, Achievements.Book)
                            .Select(a => new { id = a.Achievement, points = a.Points, monster = a.Monster, had = me.State.Achievements?.Has(a.Achievement) == true }),
                        mechanics = DungeonMechanics.InWindow(me, e),
                    };
                }),
            };
        }

        /// <summary>Whether its door would open for the character now, in a few words.</summary>
        internal static (string Said, bool Open) DoorFor(GameSession me, Entry entry)
        {
            if (Current.Seasons.FirstOrDefault(s => s.Dungeons.Contains(entry.Id)) is { } season && !SeasonalEvents.IsOn(season.Event, DateTime.Now))
                return (season.Said, false);
            if (me.State.CharacterLevel < entry.From) return ($"From level {entry.From}", false);
            var dungeon = DungeonManager.Get(entry.Id);
            bool open = DungeonHandler.CanEnterByMatch(me, dungeon);
            if (Current.Notes.TryGetValue(entry.Id, out string? note)) return (note, open);
            return dungeon?.Required.Count == 0 ? ("No key needed", true) : open ? ("You have the key", true) : ("You need its key", false);
        }

        // ─── The trip ───────────────────────────────────────────────────────────────────

        /// <summary>To the door of that dungeon. What to tell the player, and whether it left.</summary>
        internal static async Task<(string Said, bool Gone)> GoAsync(GameSession me, int id)
        {
            using var scope = SessionContext.Push(me);
            if (All().FirstOrDefault(e => e.Id == id) is not { } to) return ("There is no such dungeon.", false);
            string? why = me.State.IsInFight || me.State.FightId != 0 || me.State.SpectatingFightId != 0 ? "You cannot travel during a fight."
                : Jail.HoldNotice(me) ?? AscensionShards.Hindrance(me);
            if (why != null) return (why, false);
            string keeper = KeeperNameOf(GuardianOf(DungeonManager.Get(id)!, to.Map));
            if (me.State.MapId == to.Map) return (keeper.Length > 0 ? $"You are already there: talk to {keeper}." : "You are already at its door.", false);
            // As the zaaps: what they are not free for is closed to them too.
            if (!ServerSettings.Current.FreeZaaps && ZaapTravelHandler.ClosedToLevel(DatabaseManager.SubAreaOfMap(to.Map), me.State.CharacterLevel))
                return ($"Frigost opens at level {ZaapTravelHandler.FrigostLevel}.", false);
            if (await ConquestHandler.HoldsInAsync(me, ConquestHandler.NoTeleportInAWar)) return ("You cannot leave now.", false);
            if (me.State.OpenActorDialogue != 0 || me.State.LastNpcReplies.Count > 0)
            {
                me.State.OpenActorDialogue = 0;
                me.State.LastNpcReplies = [];
                await NpcHandler.CloseAsync(me);
            }
            // Its map is the one left behind: nothing in it can be answered from the door.
            if (me.State.TravelWindow != null) await ZaapTravelHandler.CloseAsync(me);
            int landed = await TeleportHandler.ToMapAsync(me, to.Map, CellAt(DungeonManager.Get(id)!, to.Map));
            if (landed < 0) return ("That place cannot be reached.", false);
            Console.WriteLine($"[Ascendia] {me.State.CharacterName} goes to the door of {to.Name} ({id}), map {to.Map}, cell {landed}.");
            // Always said: some of them share a zaap's map, and one who stands far from his own door explains nothing by being there.
            if (keeper.Length > 0)
                await me.SendAsync(InfoMessages.Notice($"{to.Name}: talk to {keeper} to go in."
                    + (OpenDungeons.MapOf(id) == to.Map ? $" {keeper} also stands here, so you can skip the way to the dungeon's own door." : "")));
            return ("", true);
        }

        /// <summary>In front of whoever keeps the door, or in the middle of the map.</summary>
        internal static int CellAt(DungeonManager.Dungeon dungeon, long map)
        {
            if (KeeperOf(dungeon, map) is not { } keeper) return TeleportHandler.MapCentre;
            int beside = FightHandler.CellBeside(map, keeper.Cell);
            // Where they stand close together that cell can be another one's.
            var taken = Npcs.OnMap(map).Select(n => n.Cell).ToHashSet();
            if (!taken.Contains(beside)) return beside;
            return Enumerable.Range(0, 560).Where(c => !taken.Contains(c) && MapManager.IsCellWalkable(map, c)).DefaultIfEmpty(beside).MinBy(c => MapGeometry.Distance(c, keeper.Cell));
        }

        internal static Npcs.Spawn? KeeperOf(DungeonManager.Dungeon dungeon, long map) => GuardianOf(dungeon, map) ?? Npcs.OnMap(map).FirstOrDefault();

        /// <summary>Who lets one in there; null where nobody of that map is known to.</summary>
        private static Npcs.Spawn? GuardianOf(DungeonManager.Dungeon dungeon, long map)
        {
            var here = Npcs.OnMap(map);
            return here.FirstOrDefault(n => OpenDungeons.KeptBy(n.NpcId, map).Contains(dungeon.Id))
                ?? here.FirstOrDefault(n => DungeonDoor.For(n.NpcId).Asks && DungeonManager.AtEntrance(map, n.NpcId)?.Id == dungeon.Id)
                ?? here.FirstOrDefault(n => DungeonDoor.For(n.NpcId).Asks || DungeonHandler.NamesItsDoors(n.NpcId, map));
        }

        /// <summary>Who lets one into a dungeon of the list, by the name over them; empty when nobody is known to.</summary>
        internal static string KeeperOfEntry(Entry entry) => KeeperNameOf(GuardianOf(DungeonManager.Get(entry.Id)!, entry.Map));

        /// <summary>The name the player reads over that keeper; empty for none.</summary>
        private static string KeeperNameOf(Npcs.Spawn? keeper)
        {
            return keeper == null ? "" : KeeperNames.GetOrAdd(keeper.NpcId, ReadKeeperName);
        }

        private static readonly ConcurrentDictionary<int, string> KeeperNames = new();

        private static string ReadKeeperName(int npc)
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT n.NameId, t.Text FROM NpcTemplates n LEFT JOIN Translations t ON t.Key = CAST(n.NameId AS TEXT) WHERE n.Id = $id;";
            command.Parameters.AddWithValue("$id", npc);
            using var reader = command.ExecuteReader();
            if (!reader.Read() || reader.IsDBNull(0)) return "";
            return Texts.Value?.Of(reader.GetInt64(0)) is { Length: > 0 } english ? english : reader.IsDBNull(1) ? "" : reader.GetString(1);
        }

        // ─── The names ──────────────────────────────────────────────────────────────────

        internal static string NameOf(DungeonManager.Dungeon dungeon)
            => Current.Names.TryGetValue(dungeon.Id, out string? own) ? own : English.Value.Dungeons.GetValueOrDefault(dungeon.Name, dungeon.Name);

        /// <summary>An item's name in English, or as the game's data has it.</summary>
        internal static string ItemNameOf(int item)
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT i.NameId, t.Text FROM ItemTemplates i LEFT JOIN Translations t ON t.Key = CAST(i.NameId AS TEXT) WHERE i.Id = $id;";
            command.Parameters.AddWithValue("$id", item);
            using var reader = command.ExecuteReader();
            if (!reader.Read() || reader.IsDBNull(0)) return $"Item {item}";
            return Texts.Value?.Of(reader.GetInt64(0)) is { Length: > 0 } english ? english : reader.IsDBNull(1) ? $"Item {item}" : reader.GetString(1);
        }

        /// <summary>
        /// The dungeons' data has their names in Spanish without the number of the text, so the number is found by the text. Some are
        /// written in several places, not all worded alike: the wording most of them have is the name.
        /// </summary>
        private static (Dictionary<string, string>, Dictionary<int, string>) ReadEnglish()
        {
            var names = new Dictionary<string, string>();
            var areas = new Dictionary<int, string>();
            var texts = Texts.Value;
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using (var command = db.CreateCommand())
            {
                command.CommandText = "SELECT s.Id, json_extract(s.Data, '$.nameId'), t.Text FROM SubAreaTemplates s "
                    + "LEFT JOIN Translations t ON t.Key = CAST(json_extract(s.Data, '$.nameId') AS TEXT);";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    if (!reader.IsDBNull(1))
                        areas[reader.GetInt32(0)] = texts?.Of(reader.GetInt64(1)) is { Length: > 0 } text ? text : reader.IsDBNull(2) ? "" : reader.GetString(2);
            }
            if (texts == null) return (names, areas);
            using (var command = db.CreateCommand())
            {
                command.CommandText = "SELECT Text, Key FROM Translations WHERE Text IN (SELECT value FROM json_each($names)) ORDER BY CAST(Key AS INTEGER);";
                command.Parameters.AddWithValue("$names", JsonSerializer.Serialize(DungeonManager.All.Values.Select(d => d.Name).Distinct()));
                var found = new List<(string Spanish, string English)>();
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    if (long.TryParse(reader.GetString(1), out long key) && texts.Of(key) is { Length: > 0 } english) found.Add((reader.GetString(0), english));
                foreach (var one in found.GroupBy(f => f.Spanish)) names[one.Key] = one.GroupBy(f => f.English).MaxBy(g => g.Count())!.Key;
            }
            return (names, areas);
        }
    }
}
