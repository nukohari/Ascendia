using System;
using System.Collections.Generic;
using System.Linq;

namespace JondoFix
{
    /// <summary>
    /// Where the buttons of the menu bar go. Nothing of Unity's is in it, so that it can be tested without the game.
    /// </summary>
    internal static class MenuBarPlaces
    {
        internal const int Rows = 2;
        /// <summary>What the bar is held by, at its left, and the room between two groups of buttons.</summary>
        internal const float Handle = 14f, Apart = 10f;

        /// <summary>
        /// Groups of buttons one beside the other, each in two rows, filled row by row. An empty group takes no room.
        /// </summary>
        /// <param name="groups">How many buttons each has.</param>
        internal static (IReadOnlyList<IReadOnlyList<(float Left, float Top)>> Places, float Width, float Height) Lay(IReadOnlyList<int> groups, float size, float between)
        {
            var places = new List<IReadOnlyList<(float, float)>>();
            float left = Handle, step = size + between;
            foreach (int count in groups)
            {
                int across = (count + Rows - 1) / Rows;
                float from = left;
                places.Add(Enumerable.Range(0, count).Select(i => (from + i % across * step, between + i / across * step)).ToList());
                if (count > 0) left += across * step - between + Apart;
            }
            return (places, Math.Max(Handle, left - Apart) + between, between + Rows * step);
        }

        /// <summary>The place asked for, or the nearest where the whole bar is on the screen.</summary>
        internal static (float Left, float Top) Inside(float left, float top, float width, float height, float across, float along)
            => (Math.Max(0f, Math.Min(left, across - width)), Math.Max(0f, Math.Min(top, along - height)));

        /// <summary>Where it stands until the player moves it: at the top, left of the client's own buttons in the corner.</summary>
        internal static (float Left, float Top) First(float width, float height, float across, float along)
            => Inside(across - 180f - width, 0f, width, height, across, along);
    }
}
