using System;

namespace JondoFix
{
    /// <summary>
    /// Pictures made smaller: every pixel of the small one is the mean of all it stands for. The client's interface takes
    /// four of them whatever the size, so a picture shown at less than about half its own came out jagged.
    /// </summary>
    public static class PictureSize
    {
        /// <summary>Above this part of its own size a picture is left as it is: the interface shows it well.</summary>
        public const float WellShown = 0.7f;

        /// <summary>The size to make a picture for so many pixels of the screen; its own when that shows well.</summary>
        public static (int Width, int Height) For(int width, int height, float shownWidth, float shownHeight)
        {
            if (!(shownWidth >= 1f) || !(shownHeight >= 1f)) return (width, height);
            if (shownWidth > width * WellShown && shownHeight > height * WellShown) return (width, height);
            return (Math.Min(width, (int)Math.Round(shownWidth)), Math.Min(height, (int)Math.Round(shownHeight)));
        }

        /// <param name="pixels">Four bytes a pixel, the last one how opaque it is. What cannot be seen gives no colour.</param>
        public static byte[] Smaller(byte[] pixels, int width, int height, int toWidth, int toHeight)
        {
            var across = Shares(width, toWidth);
            var down = Shares(height, toHeight);
            // First each row, then the columns of what came of it.
            var rows = new float[toWidth * height * 4];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < toWidth; x++)
                {
                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    var (first, share) = across[x];
                    for (int i = 0; i < share.Length; i++)
                    {
                        int from = (y * width + first + i) * 4;
                        float opaque = share[i] * pixels[from + 3];
                        r += opaque * pixels[from];
                        g += opaque * pixels[from + 1];
                        b += opaque * pixels[from + 2];
                        a += opaque;
                    }
                    int to = (y * toWidth + x) * 4;
                    rows[to] = r;
                    rows[to + 1] = g;
                    rows[to + 2] = b;
                    rows[to + 3] = a;
                }

            var small = new byte[toWidth * toHeight * 4];
            for (int y = 0; y < toHeight; y++)
                for (int x = 0; x < toWidth; x++)
                {
                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    var (first, share) = down[y];
                    for (int i = 0; i < share.Length; i++)
                    {
                        int from = ((first + i) * toWidth + x) * 4;
                        r += share[i] * rows[from];
                        g += share[i] * rows[from + 1];
                        b += share[i] * rows[from + 2];
                        a += share[i] * rows[from + 3];
                    }
                    if (a <= 0f) continue;
                    int to = (y * toWidth + x) * 4;
                    small[to] = Whole(r / a);
                    small[to + 1] = Whole(g / a);
                    small[to + 2] = Whole(b / a);
                    small[to + 3] = Whole(a);
                }
            return small;
        }

        private static byte Whole(float value) => (byte)Math.Clamp((int)(value + 0.5f), 0, 255);

        /// <summary>For each new pixel, the first old one it covers and how much of it each one makes.</summary>
        private static (int First, float[] Share)[] Shares(int from, int to)
        {
            var shares = new (int, float[])[to];
            double step = (double)from / to;
            for (int i = 0; i < to; i++)
            {
                double begin = i * step, end = Math.Min(from, begin + step);
                int first = (int)begin, last = Math.Min(from - 1, (int)Math.Ceiling(end) - 1);
                var share = new float[Math.Max(1, last - first + 1)];
                for (int k = 0; k < share.Length; k++)
                    share[k] = (float)((Math.Min(end, first + k + 1) - Math.Max(begin, first + k)) / (end - begin));
                shares[i] = (first, share);
            }
            return shares;
        }
    }
}
