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
    }
}
