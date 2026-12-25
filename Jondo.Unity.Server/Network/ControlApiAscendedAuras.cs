using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Network
{
    /// <summary>
    /// JondoFix's auras (AscendedAuras.cs): the Ascended Monsters that the account's character has before it,
    /// on its map or in its fight, each with the colour of its rarity.
    /// </summary>
    public static partial class ControlApi
    {
        /// <param name="Actor">The id the client knows it by: its group's on the map, its own in a fight.</param>
        /// <param name="Place">Its place in its group, 0 for the leader; the client draws the others as followers.</param>
        /// <param name="Rank">How rare, 0 for the most common: a group's emblem is its rarest member's.</param>
        /// <param name="Rarity">Its id, which names the pictures made for it alone.</param>
        internal sealed record Aura(long Actor, int Place, string Colour, int Rank, string Rarity);

        private static Respuesta AscendedAuras(long account)
        {
            var me = InTheWorld(account);
            if (me == null) return Mal(409, "world");
            var fight = FightHandler.FightOf(me.State.CharacterId);
            bool fighting = fight is { State: not FightState.Ended };
            var auras = !AscendedMonsters.Enabled ? []
                : fighting ? AurasIn(fight!)
                : MobSpawnManager.GetMobsForMap(me.State.MapId)
                    .Where(group => !FightHandler.IsGroupFighting(group.MobId) && MobSpawnManager.SeenBy(me, group, me.State.MapId))
                    .SelectMany(AurasOf).ToList();
            return Bien(new
            {
                on = AscendedMonsters.Enabled, fighting,
                auras = auras.Select(a => new { actor = a.Actor, place = a.Place, colour = a.Colour, rank = a.Rank, rarity = a.Rarity }),
            });
        }

        internal static List<Aura> AurasOf(MobSpawnManager.MobGroup group)
            => group.Members.Select((member, place) => (member.Ascended, place)).Where(m => m.Ascended != null)
                .Select(m => new Aura(group.MobId, m.place, m.Ascended!.Rarity.Colour, AscendedMonsters.RankOf(m.Ascended.Rarity), m.Ascended.Rarity.Id)).ToList();

        /// <summary>One that the clients were told is invisible has no aura: it would show where it stands.</summary>
        internal static List<Aura> AurasIn(FightInstance fight)
            => fight.Rojo.ToArray().Where(f => f.IsAlive && !f.ToldInvisible && f.DifficultyLife != 0)
                .Select(f => (f.Id, Rarity: AscendedMonsters.RarityOf(f))).Where(f => f.Rarity != null)
                .Select(f => new Aura(f.Id, 0, f.Rarity!.Colour, AscendedMonsters.RankOf(f.Rarity), f.Rarity.Id)).ToList();
    }
}
