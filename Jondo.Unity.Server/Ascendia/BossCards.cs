using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The cards that some dungeons' bosses drop, which the Ascended Forge combines into Ascended Dofus (owner, 2026-12-29):
    /// «cards» under «forge» in the balance file.
    /// </summary>
    /// <remarks>
    /// Only the boss in the last room of a dungeon gives one, so neither a stray one in the open nor a quest's does. Each
    /// winner rolls his own, and like the keys the server's drop bonus does not raise it.
    /// </remarks>
    public static class BossCards
    {
        /// <summary>The cards that monster gives on that map, with their chance in percent before what the fight adds.</summary>
        internal static IEnumerable<(int Card, double Percent)> Of(int monster, long map)
        {
            if (!AscendedForge.Enabled) return [];
            var cards = AscendiaBalance.Current.Forge.Cards.Where(c => c.Percent > 0 && c.Bosses.Contains(monster)).Select(c => (c.Item, c.Percent)).ToList();
            return cards.Count > 0 && BossRooms.Is(map) ? cards : [];
        }
    }
}
