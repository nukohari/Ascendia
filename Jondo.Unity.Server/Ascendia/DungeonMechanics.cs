using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The dungeon window's choice of a run with the boss's mechanics off: a character who beat a dungeon with them on, at a
    /// difficulty, may turn off what is left of them there at that difficulty (owner, 2026-12-29).
    /// </summary>
    /// <remarks>
    /// In a party the leader's choice counts, as the difficulty does, and only the leader needs to have won it. Each difficulty
    /// is won apart. The dungeon is the one of the window's line, so a boss chosen at the end of another counts for that line.
    /// </remarks>
    internal static class DungeonMechanics
    {
        /// <summary>The window's dungeon a map is a room of; 0 for none, and in a dream.</summary>
        internal static int DungeonAt(long map)
        {
            if (Dreams.IsDreamMap(map) || DungeonManager.OfRoom(map) is not { } dungeon) return 0;
            return (DungeonTravel.ParentOf(dungeon) ?? dungeon).Id;
        }

        /// <summary>What a run with the mechanics off would still turn off for these bosses.</summary>
        internal static List<(string Boss, BossMechanics.Mechanic Mechanic)> LeftOf(IEnumerable<int> bosses)
            => [.. bosses.Select(BossMechanics.Of).OfType<BossMechanics.Boss>().Distinct()
                .SelectMany(b => b.Mechanics.Where(m => m.On).Select(m => (b.Name, m)))];

        /// <summary>Whether a fight this character opens there is played with every mechanic off.</summary>
        internal static bool OffFor(FightInstance fight, long opener)
        {
            int dungeon = DungeonAt(fight.RoleplayMapId);
            if (dungeon == 0 || LeftOf(BossesOf(fight)).Count == 0) return false;
            long leader = Parties.Of(opener)?.LeaderId ?? opener;
            return AscendiaStore.MechanicsOff(leader, dungeon, WorldDifficulty.ChosenBy(leader).Id) == true;
        }

        private static IEnumerable<int> BossesOf(FightInstance fight)
            => fight.Rojo.Concat(fight.Muertos).Where(m => m.IsMonster && !m.EsInvocado).Select(m => m.MonsterId);

        /// <summary>Remembers for a winner that the dungeon was beaten with its mechanics on.</summary>
        internal static async Task FightEndedAsync(GameSession session, FightInstance fight, bool won)
        {
            if (!won || fight.MechanicsOff || fight.WorldDifficulty.Length == 0) return;
            int dungeon = DungeonAt(fight.RoleplayMapId);
            if (dungeon == 0 || LeftOf(BossesOf(fight)).Count == 0) return;
            var difficulty = WorldDifficulty.Of(fight);
            if (!AscendiaStore.SaveMechanicsBeaten(session.CharacterId, dungeon, difficulty.Id)) return;
            await session.SendAsync(InfoMessages.Notice($"{DungeonTravel.NameOf(DungeonManager.Get(dungeon)!)} beaten on {difficulty.Name}: "
                + "you can now turn its boss mechanics off at that difficulty, in the dungeon window."));
        }

        /// <summary>What the player chose in the window, and what to say if it cannot be.</summary>
        internal static string Choose(GameSession me, int id, bool off)
        {
            if (DungeonTravel.All().FirstOrDefault(e => e.Id == id) is not { } entry || LeftOf(entry.Beaten).Count == 0) return "This dungeon has nothing to turn off.";
            if (LeaderOver(me) is { Length: > 0 } leader) return $"{leader} leads your group, so their choice counts.";
            var difficulty = WorldDifficulty.ChosenBy(me.CharacterId);
            return AscendiaStore.SaveMechanicsOff(me.CharacterId, id, difficulty.Id, off) ? "" : LockedAt(difficulty);
        }

        private static string LockedAt(Difficulty difficulty) => $"Beat it on {difficulty.Name} with them on to unlock Off.";

        /// <summary>The name of whoever leads the character's party; empty where it leads itself.</summary>
        private static string LeaderOver(GameSession me)
            => Parties.Of(me.CharacterId)?.LeaderId is { } leader && leader != me.CharacterId
                ? SessionRegistry.FindByCharacter(leader)?.State.CharacterName is { Length: > 0 } name ? name : "Somebody else" : "";

        /// <summary>What the window shows of it for one of its dungeons; null for one whose boss has no mechanic on the list.</summary>
        internal static object? InWindow(GameSession me, DungeonTravel.Entry entry)
        {
            var listed = entry.Beaten.Select(BossMechanics.Of).OfType<BossMechanics.Boss>().Distinct().ToList();
            if (listed.Count == 0) return null;
            var left = LeftOf(entry.Beaten);
            string leader = LeaderOver(me);
            long chooser = Parties.Of(me.CharacterId)?.LeaderId ?? me.CharacterId;
            var difficulty = WorldDifficulty.ChosenBy(chooser);
            bool? off = left.Count == 0 ? null : AscendiaStore.MechanicsOff(chooser, entry.Id, difficulty.Id);
            bool several = listed.Count > 1;
            return new
            {
                left = left.Select(l => (several ? $"{l.Boss}: " : "") + l.Mechanic.Text),
                unlocked = off != null,
                off = off == true,
                mine = leader.Length == 0,
                note = left.Count == 0 ? "Its mechanics are already off for everybody." : off == null
                    ? leader.Length > 0 ? $"{leader}, your leader, has not beaten it on {difficulty.Name} yet." : LockedAt(difficulty)
                    : leader.Length > 0 ? $"{leader} leads your group: {(off == true ? "off" : "on")} on {difficulty.Name}."
                    : off == true ? $"Off in your fights on {difficulty.Name}." : $"On. You beat it on {difficulty.Name}, so you can turn them off.",
            };
        }
    }
}
