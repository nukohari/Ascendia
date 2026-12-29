using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>The rooms of the dungeons' bosses, and where somebody of Ascendia's stands in each.</summary>
    internal static class BossRooms
    {
        /// <summary>How far from the monsters and from the others of the room, so that no click meant for one lands on another.</summary>
        private const int Clearance = 3;

        /// <summary>By the dungeons they were read from, which are published anew when they are read again.</summary>
        private sealed record Known(IReadOnlyDictionary<int, DungeonManager.Dungeon> Dungeons, HashSet<long> Rooms, ConcurrentDictionary<long, int> Cells);

        private static volatile Known? _known;

        private static Known Current
        {
            get
            {
                var dungeons = DungeonManager.All;
                if (_known is { } known && ReferenceEquals(known.Dungeons, dungeons)) return known;
                return _known = new(dungeons, dungeons.Values.SelectMany(Of).ToHashSet(), new());
            }
        }

        /// <summary>Every map a dungeon's boss is fought on.</summary>
        internal static IReadOnlyCollection<long> All => Current.Rooms;

        internal static bool Is(long map) => Current.Rooms.Contains(map);

        private static IEnumerable<long> Of(DungeonManager.Dungeon dungeon)
        {
            if (dungeon.Bosses.Count > 0 && dungeon.LastRoom != 0) yield return dungeon.LastRoom;
            if (dungeon.Colours is not { } colours) yield break;
            foreach (var (_, room) in colours.Royals) yield return room;
            if (colours.All != 0) yield return colours.All;
        }

        /// <summary>The cell to stand on in that boss's room, the same until the server stops; -1 where there is none.</summary>
        internal static int CellOf(long map)
        {
            var known = Current;
            if (known.Cells.TryGetValue(map, out int cell)) return cell;
            // Not kept while the maps are still to be read.
            if (!MapManager.WalkableCells.ContainsKey(map)) return -1;
            return known.Cells.GetOrAdd(map, Choose);
        }

        /// <summary>Near where one comes in, on open floor, and where nobody's way is closed by who stands there.</summary>
        private static int Choose(long map)
        {
            var floor = MapManager.WalkableCells[map].ToHashSet();
            int arrival = MapManager.GetNearestWalkableCell(map, TeleportHandler.MapCentre);
            var taken = Npcs.Of(map).Select(n => n.Cell).Concat(MobSpawnManager.GetMobsForMap(map).Select(g => g.CellId)).ToList();
            var things = Interactives.ElementsOf(map).Where(e => e.Cell != 0).Select(e => e.Cell).ToHashSet();
            var room = Room(floor, arrival);

            int Around(int cell) => MapGeometry.GetNeighbors(cell).Count(c => floor.Contains(c) && !things.Contains(c));
            int Nearest(int cell) => taken.Select(t => MapGeometry.Distance(cell, t)).DefaultIfEmpty(int.MaxValue).Min();
            bool LeavesTheWay(int cell)
            {
                var others = room.Where(c => c != cell).ToHashSet();
                return others.Count > 0 && Reached(others, others.First()).Count == others.Count;
            }
            return room.Where(c => c != arrival && !taken.Contains(c) && !things.Contains(c))
                .OrderByDescending(c => Math.Min(Nearest(c), Clearance))
                .ThenByDescending(Around)
                .ThenBy(c => Math.Abs(MapGeometry.Distance(c, arrival) - Clearance))
                .ThenBy(c => c)
                .Where(LeavesTheWay)
                .FirstOrDefault(-1);
        }

        /// <summary>The floor one comes in on, or the largest there is where that is a lone cell or two.</summary>
        private static HashSet<int> Room(HashSet<int> floor, int arrival)
        {
            var room = Reached(floor, arrival);
            for (var left = floor.Except(room).ToHashSet(); room.Count < 10 && left.Count > 0;)
            {
                var other = Reached(left, left.First());
                left.ExceptWith(other);
                if (other.Count > room.Count) room = other;
            }
            return room;
        }

        private static HashSet<int> Reached(HashSet<int> floor, int from)
        {
            var reached = new HashSet<int> { from };
            var next = new Queue<int>(reached);
            while (next.TryDequeue(out int cell))
                foreach (int beside in MapGeometry.GetNeighbors(cell))
                    if (floor.Contains(beside) && reached.Add(beside)) next.Enqueue(beside);
            return reached;
        }
    }
}
