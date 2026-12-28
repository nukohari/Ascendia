using System;
using System.Collections.Generic;

namespace JondoFix
{
    /// <summary>
    /// The quickest way from one map to another, on foot or by one zaap. Nothing of Unity's is in it, so that it can be
    /// tested without the game: AutoTravel.cs fills it from the client's own graph of the world.
    /// </summary>
    internal sealed class TravelRoute
    {
        /// <summary>What going through a zaap counts for, in maps: a map to load and the errand. A shorter saving is not worth the kamas.</summary>
        internal const int ZaapMaps = 2;

        /// <summary>The zaaps to leave by and to arrive at, and each pair's fare: negative where it cannot be taken.</summary>
        internal sealed class Zaaps
        {
            public long[] From = Array.Empty<long>(), To = Array.Empty<long>();
            public long[][] Fares = Array.Empty<long[]>();
        }

        /// <param name="FromZaap">0 to go the whole way on foot.</param>
        internal sealed record Way(long Destination, long FromZaap, long ToZaap, long Fare, int Maps);

        private readonly struct Road
        {
            public readonly int To, Id;
            public Road(int to, int id) { To = to; Id = id; }
        }

        // One place for each part of a map that cannot be walked to from the others: its "zone" in the client's graph.
        private readonly List<long> _maps = new List<long>();
        private readonly List<List<Road>> _out = new List<List<Road>>(), _in = new List<List<Road>>();
        private readonly Dictionary<(long, int), int> _places = new Dictionary<(long, int), int>();
        private readonly Dictionary<long, List<int>> _placesOf = new Dictionary<long, List<int>>();

        internal int Places => _maps.Count;

        /// <param name="id">What the road is asked about by, when it is not always open; negative for one that is.</param>
        internal void Add(long fromMap, int fromZone, long toMap, int toZone, int id = -1)
        {
            int from = Place(fromMap, fromZone), to = Place(toMap, toZone);
            _out[from].Add(new Road(to, id));
            _in[to].Add(new Road(from, id));
        }

        private int Place(long map, int zone)
        {
            if (_places.TryGetValue((map, zone), out int place)) return place;
            place = _maps.Count;
            _places[(map, zone)] = place;
            _maps.Add(map);
            _out.Add(new List<Road>());
            _in.Add(new List<Road>());
            if (!_placesOf.TryGetValue(map, out var parts)) _placesOf[map] = parts = new List<int>();
            parts.Add(place);
            return place;
        }

        /// <summary>The quickest way to the first of those maps that can be reached at all; null when none can.</summary>
        /// <param name="zone">The part of the map the character is in; one the map does not have stands for any.</param>
        /// <param name="open">Whether a road with an id can be taken now.</param>
        /// <param name="barred">Whether the client refuses to run through that map by itself.</param>
        internal Way Find(long start, int zone, IReadOnlyList<long> destinations, Zaaps zaaps, Func<int, bool> open, Func<long, bool> barred)
        {
            var asked = new Dictionary<int, bool>();
            bool Open(int id)
            {
                if (id < 0) return true;
                if (!asked.TryGetValue(id, out bool yes)) asked[id] = yes = open(id);
                return yes;
            }
            var here = _places.TryGetValue((start, zone), out int place) ? new List<int> { place } : Parts(start);
            var fromHere = barred(start) ? new int[0] : Spread(here, _out, Open, barred);
            foreach (long destination in destinations)
            {
                if (destination == start) return new Way(start, 0, 0, 0, 0);
                if (barred(destination)) continue;
                var toThere = Spread(Parts(destination), _in, Open, barred);
                Way best = null;
                int walk = Nearest(fromHere, destination);
                if (walk >= 0) best = new Way(destination, 0, 0, 0, walk);
                for (int f = 0; f < zaaps.From.Length; f++)
                {
                    int before = zaaps.From[f] == start ? 0 : Nearest(fromHere, zaaps.From[f]);
                    if (before < 0) continue;
                    for (int t = 0; t < zaaps.To.Length; t++)
                    {
                        long fare = zaaps.Fares[f][t];
                        if (fare < 0 || zaaps.To[t] == zaaps.From[f]) continue;
                        int after = zaaps.To[t] == destination ? 0 : Nearest(toThere, zaaps.To[t]);
                        if (after < 0) continue;
                        int maps = before + ZaapMaps + after;
                        if (best == null || maps < best.Maps || maps == best.Maps && fare < best.Fare)
                            best = new Way(destination, zaaps.From[f], zaaps.To[t], fare, maps);
                    }
                }
                if (best != null) return best;
            }
            return null;
        }

        private List<int> Parts(long map) => _placesOf.TryGetValue(map, out var parts) ? parts : new List<int>();

        /// <summary>How many maps away the nearest part of that one is; -1 when none is reached.</summary>
        private int Nearest(int[] maps, long map)
        {
            int best = -1;
            if (maps.Length == 0) return best;
            foreach (int part in Parts(map))
                if (maps[part] >= 0 && (best < 0 || maps[part] < best)) best = maps[part];
            return best;
        }

        /// <summary>How many maps away each place is, along those roads; -1 where they do not lead.</summary>
        private int[] Spread(List<int> from, List<List<Road>> roads, Func<int, bool> open, Func<long, bool> barred)
        {
            var maps = new int[_maps.Count];
            Array.Fill(maps, -1);
            var next = new Queue<int>();
            foreach (int place in from) { maps[place] = 0; next.Enqueue(place); }
            while (next.Count > 0)
            {
                int place = next.Dequeue();
                foreach (var road in roads[place])
                {
                    if (maps[road.To] >= 0 || !open(road.Id) || barred(_maps[road.To])) continue;
                    maps[road.To] = maps[place] + 1;
                    next.Enqueue(road.To);
                }
            }
            return maps;
        }
    }
}
