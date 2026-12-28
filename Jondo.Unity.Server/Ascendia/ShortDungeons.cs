using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>The rooms of a dungeon that is walked shorter than the game has it.</summary>
    /// <param name="Rooms">The rooms of the run, the last one the boss's or the one he is chosen after.</param>
    /// <param name="Path">Every room of the original way through, in its order.</param>
    /// <param name="Detours">Room of <paramref name="Path"/> to the quest that still needs it.</param>
    internal sealed record ShortRun(IReadOnlyList<long> Rooms, IReadOnlyList<long> Path, IReadOnlyDictionary<long, int> Detours)
    {
        public bool Holds(long room) => PlaceOf(room) >= 0;

        public int PlaceOf(long room)
        {
            for (int i = 0; i < Rooms.Count; i++) if (Rooms[i] == room) return i;
            return -1;
        }

        /// <summary>
        /// The room after that one: 0 after the last, null for a room off the original way, which leads where it always did.
        /// From a room that was passed over, reached by a door or saved before, the run goes on at its next room.
        /// </summary>
        public long? After(long room, Func<int, bool>? questUnderWay = null)
        {
            int at = Path.ToList().IndexOf(room);
            if (at < 0) return null;
            return Path.Skip(at + 1).FirstOrDefault(r => Holds(r) || (Detours.TryGetValue(r, out int quest) && questUnderWay?.Invoke(quest) == true));
        }
    }

    /// <summary>Every dungeon in four rooms, three fights and the boss: content/ascendia/dungeons.json (owner, 2026-12-28).</summary>
    public static class ShortDungeons
    {
        public const string File = "ascendia/dungeons.json";

        internal sealed record Kept(long[] Rooms);
        internal sealed record Detour(int Quest, int Dungeon, long Room);
        internal sealed record Figures(int Rooms, Dictionary<int, Kept> Keep, Detour[] Detours);

        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

        /// <summary>The quests of a won fight's team that need a detour, the same answer for all of them.</summary>
        private static readonly ConditionalWeakTable<FightInstance, HashSet<int>> UnderWay = new();

        internal static Figures Read() => JsonSerializer.Deserialize<Figures>(System.IO.File.ReadAllText(Paths.ContentFile(File)), Json)!;

        internal static void Shorten(IReadOnlyCollection<DungeonManager.Dungeon> dungeons)
        {
            var figures = Read();
            if (figures.Rooms == 0) return;
            if (figures.Rooms < 2) throw new InvalidDataException($"{File}: «rooms» must be 0, or 2 or more.");

            int shortened = 0;
            foreach (var dungeon in dungeons)
                if ((dungeon.ShortRun = RunOf(dungeon, figures)) != null) shortened++;
            Console.WriteLine($"[Ascendia] {shortened} dungeons shortened to {figures.Rooms} rooms.");
        }

        private static ShortRun? RunOf(DungeonManager.Dungeon dungeon, Figures figures)
        {
            var path = PathOf(dungeon);
            // The boss chosen after the last fight is a room of the run too, in a dungeon of his own.
            int most = figures.Rooms - (dungeon.Colours != null || DungeonManager.ChoiceRoom(dungeon) != 0 ? 1 : 0);
            if (path.Count <= most) return null;

            var kept = figures.Keep.TryGetValue(dungeon.Id, out var keep) ? keep.Rooms : [];
            long last = path[^1];
            if (kept.Length > most - 1 || kept.Any(r => r == last || !path.Contains(r)))
                throw new InvalidDataException($"{File}: the rooms to keep of dungeon {dungeon.Id} must be rooms of it before the last, {most - 1} at most.");

            var chosen = kept.Concat(path.Where(r => r != last && !dungeon.EmptyRooms.Contains(r)).Except(kept)).Take(most - 1).Append(last).ToHashSet();
            return new ShortRun(path.Where(chosen.Contains).ToList(), path,
                figures.Detours.Where(d => d.Dungeon == dungeon.Id).ToDictionary(d => d.Room, d => d.Quest));
        }

        /// <summary>The rooms a run goes through as the game has it, those around a lobby in the place of the lobby.</summary>
        internal static List<long> PathOf(DungeonManager.Dungeon dungeon)
        {
            var path = new List<long>();
            var hub = dungeon.Hub;
            for (long at = dungeon.Rooms.FirstOrDefault(); at != 0 && !path.Contains(at);)
            {
                if (hub != null && at == hub.Room && hub.Then != at)
                {
                    path.AddRange(hub.Rooms.Keys);
                    at = hub.Then;
                    continue;
                }
                // A side room that only leads back to its lobby is off the way.
                if (hub == null || !hub.Rooms.ContainsKey(at)) path.Add(at);
                at = DungeonManager.NextRoom(dungeon, at);
            }
            return path;
        }

        /// <summary>The room after a won fight, by way of the rooms a quest of its team needs.</summary>
        internal static long Next(DungeonManager.Dungeon dungeon, long room, FightInstance? fight)
        {
            if (fight == null || dungeon.ShortRun is not { Detours.Count: > 0 } run) return DungeonManager.NextRoom(dungeon, room);
            var quests = UnderWay.GetValue(fight, f => QuestsOf(f, run.Detours.Values));
            return run.After(room, quests.Contains) ?? DungeonManager.NextRoom(dungeon, room);
        }

        internal static HashSet<int> QuestsOf(FightInstance fight, IEnumerable<int> wanted)
        {
            var logs = fight.Azul.Concat(fight.Rojo).Where(f => !f.IsMonster)
                .Select(f => FightHandler.SessionToPay(f)?.State.Quests).OfType<World.Quests.QuestLog>().ToList();
            return wanted.Where(quest => logs.Any(log => log.Active(quest))).ToHashSet();
        }
    }
}
