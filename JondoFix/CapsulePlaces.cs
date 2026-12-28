using System;
using System.Collections.Generic;
using System.Linq;

namespace JondoFix
{
    /// <summary>
    /// Where a panel goes in the second window, and by which of its sides it is taken hold of. Nothing of Unity's is in
    /// it, so that it can be tested without the game.
    /// </summary>
    internal static class CapsulePlaces
    {
        internal const int OnLeft = 1, OnTop = 2, OnRight = 4, OnBottom = 8;
        /// <summary>The rim round a panel, how far beside it a press still counts, how large its corner is, and the room between two.</summary>
        internal const float Rim = 6f, Around = 4f, Corner = 18f, Gap = 10f;

        internal readonly struct Box
        {
            public readonly float Left, Top, Width, Height;
            public Box(float left, float top, float width, float height) { Left = left; Top = top; Width = width; Height = height; }
            public float Right => Left + Width;
            public float Bottom => Top + Height;
            public bool Over(Box other) => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;
        }

        /// <summary>The sides a press takes hold of: 0 on the panel itself, -1 when it is not on it at all.</summary>
        internal static int SidesAt(Box box, float x, float y)
        {
            float left = x - box.Left, top = y - box.Top, right = box.Right - x, bottom = box.Bottom - y;
            if (left < -Around || top < -Around || right < -Around || bottom < -Around) return -1;
            if (right < Corner && bottom < Corner) return OnRight | OnBottom;
            // The buttons of the strip over it begin close under the upper side.
            int across = left < Rim ? OnLeft : right < Rim ? OnRight : 0, along = top < 2f ? OnTop : bottom < Rim ? OnBottom : 0;
            if (across != 0 && along == 0) along = top < Corner ? OnTop : bottom < Corner ? OnBottom : 0;
            if (along != 0 && across == 0) across = left < Corner ? OnLeft : right < Corner ? OnRight : 0;
            return across | along;
        }

        /// <summary>
        /// The highest place where a panel lies over no other. With none left it goes under them, and over them where
        /// that would be below the screen: it must never be put where it cannot be seen.
        /// </summary>
        /// <param name="most">How far down the window can reach on its screen.</param>
        internal static (float Left, float Top) Free(IReadOnlyList<Box> taken, float width, float height, float across, float along, float most)
        {
            foreach (float top in taken.Select(t => t.Bottom + Gap).Append(Gap).OrderBy(t => t))
                foreach (float left in taken.Select(t => t.Right + Gap).Append(Gap).OrderBy(t => t))
                {
                    var place = new Box(left, top, width, height);
                    if (place.Right <= across && place.Bottom <= along && !taken.Any(t => t.Over(place))) return (left, top);
                }
            float under = taken.Count == 0 ? Gap : taken.Max(t => t.Bottom) + Gap;
            return (Gap, most > 1f && under + height > most ? Math.Max(0f, most - height) : under);
        }

        /// <summary>What is round a panel: the rim at both sides, and the strip over it with the rim under it.</summary>
        internal const float Beside = 2f * Rim, Above = 24f + Rim;

        /// <summary>A panel of the first layout: its place, how large it is drawn, and the size its own frame is given, 0 for none.</summary>
        internal readonly struct First
        {
            public readonly string Name;
            public readonly float Left, Top, Scale, Width, Height;
            public First(string name, float left, float top, float scale, float width = 0f, float height = 0f) { Name = name; Left = left; Top = top; Scale = scale; Width = width; Height = height; }
        }

        /// <summary>
        /// The window as it is when it is opened for the first time: the owner's own layout of 2026-12-28. Along the lower
        /// side the bars with the health over them, the chat with the widgets over it, and the minimap in the corner; the
        /// map's name at the top. Reckoned from the sides, so that it holds on a screen of another size.
        /// </summary>
        /// <param name="sizeOf">How large a panel is in the game, by the name of its element.</param>
        internal static IReadOnlyList<First> FirstLayout(float across, float along, Func<string, (float Width, float Height)> sizeOf)
        {
            const float widgetsDrawn = 1.0637f, leastWide = 240f;
            float chatWide = 741f, chatHigh = 351f, mapWide = 788.5f, mapHigh = 418.6f;
            var bar = sizeOf("ActionBar1");
            var xp = sizeOf("GaugeCharacter");
            var health = sizeOf("CharacterInformations");
            var widgets = sizeOf("WidgetManager");
            var info = sizeOf("MapInfo");

            float bars = Math.Max(bar.Width, xp.Width) + Beside;
            // On a narrower screen the chat and the minimap share what the bars leave.
            float left = across - bars - 2f * Beside;
            if (left < chatWide + mapWide)
            {
                float part = Math.Max(0f, left) / (chatWide + mapWide);
                chatWide = Math.Max(leastWide, chatWide * part);
                mapWide = Math.Max(leastWide, mapWide * part);
            }
            float barTop = along - bar.Height - Above, xpTop = barTop - xp.Height - Above, chatTop = along - chatHigh - Above, mapTop = along - mapHigh - Above;
            // Over the chat; and over the minimap too, where the chat is too narrow for them.
            float widgetsUnder = bars + widgets.Width * widgetsDrawn + Beside > across - mapWide - Beside ? Math.Min(chatTop, mapTop) : chatTop;
            float Inside(float at, float size, float most) => Math.Max(0f, Math.Min(at, most - size));
            First Put(string name, float x, float y, float wide, float high, float scale = 1f, bool framed = false)
                => new First(name, Inside(x, wide * scale + Beside, across), Inside(y, high * scale + Above, along), scale, framed ? wide : 0f, framed ? high : 0f);
            return new[]
            {
                Put("MapInfo", across * 0.28f, 0f, info.Width, info.Height),
                Put("CharacterInformations", bars - Math.Max(health.Width, 172f) - Beside, xpTop - health.Height - Above, Math.Max(health.Width, 172f), health.Height),
                Put("GaugeCharacter", 0f, xpTop, xp.Width, xp.Height),
                Put("ActionBar1", 0f, barTop, bar.Width, bar.Height),
                Put("WidgetManager", bars, widgetsUnder - widgets.Height * widgetsDrawn - Above, widgets.Width, widgets.Height, widgetsDrawn),
                Put("Chat", bars, chatTop, chatWide, chatHigh, 1f, true),
                Put("CartographyBanner", across - mapWide - Beside, mapTop, mapWide, mapHigh, 1f, true),
            };
        }
    }
}
