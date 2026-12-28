using System;
using System.Collections.Generic;
using JondoFix;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia
{
    /// <summary>The way a double click on the world map takes: on foot, or by a zaap when that is quicker.</summary>
    public class TravelRouteTests
    {
        private const int Closed = 7;

        /// <summary>A street of maps 1 to 20, both ways, and a map 50 that no road leads to.</summary>
        private static TravelRoute Street()
        {
            var world = new TravelRoute();
            for (int map = 1; map < 20; map++) Both(world, map, map + 1);
            Both(world, 50, 51);
            return world;
        }

        private static void Both(TravelRoute world, long a, long b, int id = -1)
        {
            world.Add(a, 1, b, 1, id);
            world.Add(b, 1, a, 1, id);
        }

        private static TravelRoute.Zaaps Zaaps(long[] from, long[] to, params long[][] fares) => new() { From = from, To = to, Fares = fares };

        private static TravelRoute.Way Find(TravelRoute world, long start, long destination, TravelRoute.Zaaps zaaps = null, Func<int, bool> open = null, Func<long, bool> barred = null, int zone = 1)
            => world.Find(start, zone, new[] { destination }, zaaps ?? new TravelRoute.Zaaps(), open ?? (_ => true), barred ?? (_ => false));

        [Fact]
        public void Without_zaaps_it_goes_on_foot()
            => Assert.Equal(new TravelRoute.Way(12, 0, 0, 0, 10), Find(Street(), 2, 12));

        [Fact]
        public void A_zaap_is_taken_when_it_saves_maps()
            => Assert.Equal(new TravelRoute.Way(17, 3, 18, 120, 1 + TravelRoute.ZaapMaps + 1), Find(Street(), 2, 17, Zaaps([3], [18], [120])));

        [Fact]
        public void A_zaap_that_saves_nothing_is_not_paid_for()
            => Assert.Equal(0, Find(Street(), 5, 9, Zaaps([4], [8], [10])).FromZaap);

        [Fact]
        public void A_zaap_too_dear_is_left_for_the_next_best()
        {
            var way = Find(Street(), 2, 17, Zaaps([2], [17, 14], [-1, 90]));
            Assert.Equal((2L, 14L, 90L, TravelRoute.ZaapMaps + 3), (way.FromZaap, way.ToZaap, way.Fare, way.Maps));
        }

        [Fact]
        public void Of_two_as_quick_the_cheaper_is_taken()
            => Assert.Equal(40, Find(Street(), 2, 15, Zaaps([2], [14, 16], [70, 40])).Fare);

        [Fact]
        public void Where_no_road_leads_a_zaap_still_does()
        {
            Assert.Null(Find(Street(), 2, 50));
            Assert.Equal(51, Find(Street(), 2, 50, Zaaps([4], [51], [10])).ToZaap);
            // From a map the client's graph does not have, such as the tutorial island: its own zaap is the way out.
            Assert.Null(Find(Street(), 99, 3));
            Assert.Equal(new TravelRoute.Way(3, 99, 1, 0, TravelRoute.ZaapMaps + 2), Find(Street(), 99, 3, Zaaps([99], [1], [0]), zone: -1));
        }

        [Fact]
        public void A_road_closed_to_the_character_is_gone_round()
        {
            var world = Street();
            Both(world, 2, 12, Closed);
            Assert.Equal(1, Find(world, 2, 12, open: id => id == Closed).Maps);
            Assert.Equal(10, Find(world, 2, 12, open: _ => false).Maps);
        }

        [Fact]
        public void A_map_not_run_through_is_neither_crossed_nor_a_destination()
        {
            Assert.Null(Find(Street(), 2, 12, barred: map => map == 6));
            Assert.Null(Find(Street(), 2, 6, barred: map => map == 6));
            // Nor left on foot, but its own zaap can be taken.
            Assert.Null(Find(Street(), 2, 12, barred: map => map == 2));
            Assert.Equal(2, Find(Street(), 2, 12, Zaaps([2], [11], [10]), barred: map => map == 2).FromZaap);
        }

        [Fact]
        public void The_part_of_the_map_one_stands_in_counts()
        {
            var world = Street();
            // The far bank of map 2, from where only map 30 is reached.
            world.Add(2, 2, 30, 1);
            world.Add(30, 1, 31, 1);
            Assert.Null(Find(world, 2, 31, zone: 1));
            Assert.Equal(2, Find(world, 2, 31, zone: 2).Maps);
            Assert.Equal(2, Find(world, 2, 31, zone: 9).Maps);
        }

        [Fact]
        public void Of_the_maps_at_a_place_the_first_that_can_be_reached_is_taken()
        {
            var way = Street().Find(2, 1, new List<long> { 50, 12, 3 }, new TravelRoute.Zaaps(), _ => true, _ => false);
            Assert.Equal(12, way.Destination);
            Assert.Equal(0, Find(Street(), 5, 5).Maps);
        }
    }
}
