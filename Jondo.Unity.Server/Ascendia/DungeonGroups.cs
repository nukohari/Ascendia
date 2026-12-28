using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>What a dungeon's fights pay more from this many players on, in percent.</summary>
    public sealed record DungeonGroup(string Name, int Players, int Experience, int Drops);

    /// <summary>
    /// Solo, duo and team: a dungeon fight won by several players pays each of them more experience and better chances of
    /// drops, so that people play together (owner, 2026-12-28).
    /// </summary>
    /// <remarks>
    /// Nobody chooses it: it goes by who is still in the fight when it is won. A player counts once however many characters
    /// they bring. It comes on top of the challenges, the difficulty and the group's own share of experience. The kamas, the
    /// anomaly fragments and the Ascension Shards stay as they are, and a dream is no dungeon.
    /// </remarks>
    internal static class DungeonGroups
    {
        internal static readonly DungeonGroup None = new("", 1, 0, 0);

        internal static DungeonGroup For(int players)
            => AscendiaBalance.Current.DungeonGroups.LastOrDefault(g => players >= g.Players) ?? None;

        /// <summary>What a won fight pays more; nothing outside the dungeons.</summary>
        internal static DungeonGroup Of(FightInstance fight)
            => DungeonManager.IsRoom(fight.RoleplayMapId) && !Dreams.IsDreamMap(fight.RoleplayMapId) ? For(PlayersIn(fight)) : None;

        /// <summary>The players on the winning side who did not walk out, standing or not.</summary>
        internal static int PlayersIn(FightInstance fight)
            => Count(fight.Azul.Concat(fight.Rojo)
                .Where(f => !f.IsMonster && !f.EsInvocado && !f.EsIlusion && !f.IsBot && !fight.Gone.Contains(f.Id) && fight.HaGanado(f.Id))
                .Select(f => (f.Id, FightHandler.SessionToPay(f)?.AccountId ?? 0)));

        /// <summary>The players in a character's party, itself included.</summary>
        internal static int PlayersWith(GameSession me)
            => Count((Parties.Of(me.CharacterId) is { } party ? Parties.MembersOf(party) : []).Append(me.CharacterId).Distinct()
                .Select(id => (id, SessionRegistry.FindByCharacter(id)?.AccountId ?? 0)));

        /// <summary>One for each account; a character whose account is not known is somebody of its own.</summary>
        private static int Count(IEnumerable<(long Character, long Account)> characters)
            => characters.Select(c => c.Account != 0 ? c.Account : DatabaseManager.AccountIdOfCharacter(c.Character) is var known and not 0 ? known : -c.Character)
                .Distinct().Count();

        /// <summary>The challenges' percentage with the group's multiplied in, for whatever they raise.</summary>
        internal static int Raised(int percent, int more)
            => more <= 0 ? percent : (int)Math.Round((100.0 + Math.Max(0, percent)) * (100 + more) / 100) - 100;

        /// <summary>What the winners read in the chat; empty for no bonus.</summary>
        internal static string Say(DungeonGroup group)
            => group.Experience <= 0 && group.Drops <= 0 ? "" : $"{group.Name} bonus: +{group.Experience}% experience and +{group.Drops}% chance of drops.";
    }
}
