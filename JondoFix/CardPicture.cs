using System;

namespace JondoFix
{
    /// <summary>
    /// A boss drawn on the picture of a card, tilted as the card is and inside its frame. Four bytes a pixel, the last one how
    /// opaque it is, and the lowest row first, as Unity has them.
    /// </summary>
    public static class CardPicture
    {
        // The corners of the window inside the frame of the owner's card, in parts of the picture's side, from its top left.
        private static readonly (float X, float Y) TopLeft = (0.134f, 0.256f), TopRight = (0.600f, 0.101f), BottomLeft = (0.418f, 0.878f), BottomRight = (0.879f, 0.730f);

        /// <summary>How much of the window the boss takes at most.</summary>
        private const float Share = 0.98f;

        /// <summary>The card with the boss on it, as large as the card; the card alone when nothing of the boss can be seen.</summary>
        public static byte[] With(byte[] card, int width, int height, byte[] boss, int bossWidth, int bossHeight)
        {
            var made = (byte[])card.Clone();
            int left = bossWidth, right = -1, low = bossHeight, high = -1;
            for (int y = 0; y < bossHeight; y++)
                for (int x = 0; x < bossWidth; x++)
                {
                    if (boss[(y * bossWidth + x) * 4 + 3] == 0) continue;
                    left = Math.Min(left, x); right = Math.Max(right, x);
                    low = Math.Min(low, y); high = Math.Max(high, y);
                }
            if (right < 0) return made;

            // Along the window's top edge and down its side, in pixels of the card.
            float acrossX = (TopRight.X - TopLeft.X) * width, acrossY = (TopRight.Y - TopLeft.Y) * height;
            float downX = (BottomLeft.X - TopLeft.X) * width, downY = (BottomLeft.Y - TopLeft.Y) * height;
            float acrossLength = MathF.Sqrt(acrossX * acrossX + acrossY * acrossY), downLength = MathF.Sqrt(downX * downX + downY * downY);
            (acrossX, acrossY, downX, downY) = (acrossX / acrossLength, acrossY / acrossLength, downX / downLength, downY / downLength);
            float turn = acrossX * downY - acrossY * downX;
            float middleX = (TopLeft.X + TopRight.X + BottomLeft.X + BottomRight.X) / 4f * width, middleY = (TopLeft.Y + TopRight.Y + BottomLeft.Y + BottomRight.Y) / 4f * height;

            float seenWidth = right - left + 1, seenHeight = high - low + 1;
            float scale = Math.Min(acrossLength * Share / seenWidth, downLength * Share / seenHeight);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    float fromMiddleX = x + 0.5f - middleX, fromMiddleY = height - y - 0.5f - middleY;
                    float across = (fromMiddleX * downY - fromMiddleY * downX) / turn / scale, down = (fromMiddleY * acrossX - fromMiddleX * acrossY) / turn / scale;
                    if (Math.Abs(across) > seenWidth / 2f + 1f || Math.Abs(down) > seenHeight / 2f + 1f) continue;
                    float fromX = left + seenWidth / 2f + across - 0.5f, fromY = low + seenHeight / 2f - down - 0.5f;
                    int x0 = (int)Math.Floor(fromX), y0 = (int)Math.Floor(fromY);
                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    for (int i = 0; i < 4; i++)
                    {
                        int px = x0 + (i & 1), py = y0 + (i >> 1);
                        if (px < 0 || py < 0 || px >= bossWidth || py >= bossHeight) continue;
                        int from = (py * bossWidth + px) * 4;
                        float part = ((i & 1) == 0 ? 1f - (fromX - x0) : fromX - x0) * ((i >> 1) == 0 ? 1f - (fromY - y0) : fromY - y0) * boss[from + 3] / 255f;
                        r += part * boss[from];
                        g += part * boss[from + 1];
                        b += part * boss[from + 2];
                        a += part;
                    }
                    if (a <= 0f) continue;
                    int to = (y * width + x) * 4;
                    float under = made[to + 3] / 255f * (1f - a), all = a + under;
                    made[to] = Whole((r + made[to] * under) / all);
                    made[to + 1] = Whole((g + made[to + 1] * under) / all);
                    made[to + 2] = Whole((b + made[to + 2] * under) / all);
                    made[to + 3] = Whole(all * 255f);
                }
            return made;
        }

        /// <summary>The picture followed by itself at half the size, a quarter and so on down to one pixel, as Unity wants a texture's mipmaps.</summary>
        public static byte[] WithSmaller(byte[] picture, int width, int height)
        {
            int all = 0;
            for (int w = width, h = height; ; w = Math.Max(1, w / 2), h = Math.Max(1, h / 2))
            {
                all += w * h * 4;
                if (w == 1 && h == 1) break;
            }
            var made = new byte[all];
            Array.Copy(picture, made, width * height * 4);
            int from = 0, to = width * height * 4;
            while (width > 1 || height > 1)
            {
                int w = Math.Max(1, width / 2), h = Math.Max(1, height / 2);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++, to += 4)
                    {
                        float r = 0f, g = 0f, b = 0f, a = 0f;
                        for (int i = 0; i < 4; i++)
                        {
                            int at = from + (Math.Min(height - 1, y * 2 + (i >> 1)) * width + Math.Min(width - 1, x * 2 + (i & 1))) * 4;
                            float part = made[at + 3];
                            r += part * made[at];
                            g += part * made[at + 1];
                            b += part * made[at + 2];
                            a += part;
                        }
                        if (a <= 0f) continue;
                        made[to] = Whole(r / a);
                        made[to + 1] = Whole(g / a);
                        made[to + 2] = Whole(b / a);
                        made[to + 3] = Whole(a / 4f);
                    }
                from += width * height * 4;
                (width, height) = (w, h);
            }
            return made;
        }

        private static byte Whole(float value) => (byte)Math.Clamp((int)(value + 0.5f), 0, 255);
    }
}
