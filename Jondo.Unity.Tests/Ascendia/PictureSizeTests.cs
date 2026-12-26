using System.Linq;
using JondoFix;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

public class PictureSizeTests
{
    [Theory]
    [InlineData(600, 549, 250.4f, 228.2f, 250, 228)]
    [InlineData(256, 256, 30f, 30f, 30, 30)]
    [InlineData(600, 549, 540f, 493f, 600, 549)] // Shown well as it is.
    [InlineData(256, 256, 900f, 900f, 256, 256)] // Never larger than it is.
    [InlineData(256, 256, float.NaN, 30f, 256, 256)]
    [InlineData(256, 256, 0f, 0f, 256, 256)]
    public void A_picture_is_made_as_large_as_it_is_shown(int width, int height, float shownWidth, float shownHeight, int toWidth, int toHeight)
        => Assert.Equal((toWidth, toHeight), PictureSize.For(width, height, shownWidth, shownHeight));

    [Fact]
    public void Every_pixel_counts_as_much_as_its_neighbours()
    {
        // A black and white line in turn: taken here and there, it came out as stripes; as a mean it is an even grey.
        var lines = Enumerable.Range(0, 60 * 60).SelectMany(i => i % 60 % 2 == 0 ? new byte[] { 255, 255, 255, 255 } : [0, 0, 0, 255]).ToArray();
        var small = PictureSize.Smaller(lines, 60, 60, 15, 20);
        Assert.Equal(15 * 20 * 4, small.Length);
        for (int i = 0; i < small.Length; i += 4) Assert.Equal((128, 128, 128, 255), (small[i], small[i + 1], small[i + 2], small[i + 3]));
    }

    [Fact]
    public void What_cannot_be_seen_gives_no_colour_to_the_edge()
    {
        // Red beside a green nobody sees.
        byte[] pixels = [200, 10, 10, 255, 0, 255, 0, 0];
        Assert.Equal(new byte[] { 200, 10, 10, 128 }, PictureSize.Smaller(pixels, 2, 1, 1, 1));
    }

    [Fact]
    public void A_size_that_does_not_divide_evenly_keeps_the_whole_picture()
    {
        var even = Enumerable.Repeat(new byte[] { 90, 60, 30, 255 }, 7 * 5).SelectMany(p => p).ToArray();
        var small = PictureSize.Smaller(even, 7, 5, 3, 2);
        Assert.Equal(Enumerable.Repeat(new byte[] { 90, 60, 30, 255 }, 6).SelectMany(p => p), small);
    }
}
