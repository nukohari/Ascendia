using System.Collections.Generic;
using JondoFix;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia
{
    /// <summary>The second window's panels: where a new one goes, and by which sides one is taken hold of.</summary>
    public class CapsulePlacesTests
    {
        private static readonly CapsulePlaces.Box Panel = new(100f, 100f, 300f, 200f);

        [Theory]
        [InlineData(98f, 200f, CapsulePlaces.OnLeft)]
        [InlineData(103f, 200f, CapsulePlaces.OnLeft)]
        [InlineData(402f, 200f, CapsulePlaces.OnRight)]
        [InlineData(250f, 99f, CapsulePlaces.OnTop)]
        [InlineData(250f, 298f, CapsulePlaces.OnBottom)]
        [InlineData(101f, 101f, CapsulePlaces.OnLeft | CapsulePlaces.OnTop)]
        [InlineData(399f, 110f, CapsulePlaces.OnRight | CapsulePlaces.OnTop)]
        [InlineData(110f, 299f, CapsulePlaces.OnLeft | CapsulePlaces.OnBottom)]
        [InlineData(385f, 285f, CapsulePlaces.OnRight | CapsulePlaces.OnBottom)]
        [InlineData(250f, 105f, 0)]   // the strip it is moved by
        [InlineData(250f, 200f, 0)]   // the panel itself
        [InlineData(90f, 200f, -1)]
        [InlineData(250f, 310f, -1)]
        public void A_panel_is_taken_hold_of_by_every_side_and_corner(float x, float y, int sides)
            => Assert.Equal(sides, CapsulePlaces.SidesAt(Panel, x, y));

        [Fact]
        public void The_first_panel_goes_in_the_corner()
            => Assert.Equal((10f, 10f), CapsulePlaces.Free(new List<CapsulePlaces.Box>(), 300f, 200f, 1000f, 800f, 800f));

        /// <summary>The owner's screen of 2026-12-27: under the minimap and the chat, the action bar was put below the screen.</summary>
        [Fact]
        public void A_panel_is_never_put_below_the_screen()
        {
            const float across = 2283f, along = 1147f;
            var taken = new List<CapsulePlaces.Box> { new(10f, 10f, 799f, 819f) };
            var chat = CapsulePlaces.Free(taken, 393f, 381f, across, along, along);
            taken.Add(new(chat.Left, chat.Top, 393f, 381f));
            var bar = CapsulePlaces.Free(taken, 718f, 139f, across, along, along);
            var placed = new CapsulePlaces.Box(bar.Left, bar.Top, 718f, 139f);
            Assert.True(placed.Bottom <= along);
            Assert.True(placed.Right <= across);
            Assert.All(taken, t => Assert.False(t.Over(placed)));
        }

        [Fact]
        public void With_no_place_left_it_lies_over_the_others_rather_than_out_of_sight()
        {
            var place = CapsulePlaces.Free(new List<CapsulePlaces.Box> { new(10f, 10f, 980f, 700f) }, 300f, 200f, 1000f, 800f, 800f);
            Assert.Equal((10f, 600f), place);
        }

        [Fact]
        public void A_window_that_can_grow_takes_it_underneath()
        {
            var place = CapsulePlaces.Free(new List<CapsulePlaces.Box> { new(10f, 10f, 500f, 500f) }, 300f, 200f, 520f, 560f, 1000f);
            Assert.Equal((10f, 520f), place);
        }
    }
}
