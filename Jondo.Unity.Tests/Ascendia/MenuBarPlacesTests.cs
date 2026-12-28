using System.Linq;
using JondoFix;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia
{
    /// <summary>The menu bar: its buttons in two rows, and the bar always whole on the screen.</summary>
    public class MenuBarPlacesTests
    {
        [Theory]
        [InlineData(6, 25)]
        [InlineData(5, 24)]
        [InlineData(1, 0)]
        [InlineData(0, 7)]
        [InlineData(9, 26)]
        public void No_two_buttons_touch_and_all_are_in_the_bar(int own, int entries)
        {
            var (groups, width, height) = MenuBarPlaces.Lay(new[] { own, entries }, 36f, 3f);
            Assert.Equal(new[] { own, entries }, groups.Select(g => g.Count));
            var all = groups.SelectMany(g => g).Select(p => new CapsulePlaces.Box(p.Left, p.Top, 36f, 36f)).ToList();
            Assert.All(all, b => Assert.True(b.Left >= MenuBarPlaces.Handle && b.Top >= 3f && b.Right <= width - 3f + 0.01f && b.Bottom <= height - 3f + 0.01f));
            for (int i = 0; i < all.Count; i++)
                for (int j = i + 1; j < all.Count; j++) Assert.False(all[i].Over(all[j]));
        }

        [Fact]
        public void The_buttons_are_in_two_rows()
        {
            var (groups, _, _) = MenuBarPlaces.Lay(new[] { 6, 25 }, 36f, 3f);
            Assert.All(groups, g => Assert.Equal(2, g.Select(p => p.Top).Distinct().Count()));
            Assert.Equal(13, groups[1].Count(p => p.Top == 3f));
        }

        [Theory]
        [InlineData(-50f, -50f, 0f, 0f)]
        [InlineData(5000f, 5000f, 1500f, 1000f)]
        [InlineData(300f, 200f, 300f, 200f)]
        public void It_cannot_be_left_off_the_screen(float left, float top, float atLeft, float atTop)
            => Assert.Equal((atLeft, atTop), MenuBarPlaces.Inside(left, top, 500f, 80f, 2000f, 1080f));

        /// <summary>The owner's screen: the interface is 2283 across, and the client's corner buttons begin near 2110.</summary>
        [Fact]
        public void At_first_it_stands_clear_of_the_corner_buttons()
        {
            var (_, width, height) = MenuBarPlaces.Lay(new[] { 6, 25 }, 36f, 3f);
            var (left, top) = MenuBarPlaces.First(width, height, 2283f, 1200f);
            Assert.True(left > 0f && left + width <= 2110f);
            Assert.Equal(0f, top);
        }
    }
}
