using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// What players do that the Ascension Pass counts: the fights that end, from <see cref="FightHandler"/>, and what is crafted,
    /// from <see cref="WorkshopHandler"/>. The client is never asked.
    /// </summary>
    /// <remarks>
    /// A fight counts once for each account on its winning side, however many characters it brought, and as much for everybody in the
    /// group; whoever walked out has nothing. What an administrator's powers touched (<see cref="FightInstance.Arranged"/>) counts
    /// only while <see cref="PassSeasons.Testing"/> is on. Nothing here can hold a fight back: whatever fails is only logged.
    /// </remarks>
    internal static class PassTracker
    {
        /// <summary>The rounds a fight between players has to go on for.</summary>
        internal const int PvpRounds = 2;

        internal static void FightEnded(FightInstance fight)
        {
            try
            {
                if (PassSeasons.Current == null) return;
                var deeds = DeedsOf(fight);
                if (deeds.Count == 0) return;
                if (fight.Arranged && !PassSeasons.Testing)
                {
                    foreach (long account in deeds.Keys)
                        foreach (var session in SessionRegistry.InWorld().Where(s => s.AccountId == account))
                            _ = session.SendAsync(InfoMessages.Notice("Administrator powers were used: this fight does not count for the Ascension Pass."));
                    return;
                }
                foreach (var (account, deed) in deeds)
                {
                    try { PassBoard.Record(account, InRun(account, fight, deed)); }
                    catch (Exception ex) { Console.WriteLine($"[Ascendia] Fight {fight.FightId} was not counted for account {account}: {ex.Message}"); }
                }
            }
            catch (Exception ex) { Console.WriteLine($"[Ascendia] Fight {fight.FightId} was not counted for the pass: {ex.Message}"); }
        }

        internal static void Crafted(GameSession session, int type, int count)
        {
            try
            {
                if (count <= 0 || session.AccountId <= 0 || PassSeasons.Current == null || !RandomLoot.IsWorn(type)) return;
                // The command that lets an administrator make anything.
                if (session.State.ForgeGod && !PassSeasons.Testing) return;
                PassBoard.Record(session.AccountId, new PassDeed(PassDeed.Craft, Count: count));
            }
            catch (Exception ex) { Console.WriteLine($"[Ascendia] A craft of account {session.AccountId} was not counted: {ex.Message}"); }
        }

        /// <summary>What a fight that has ended is for each account that was in it to its end, won or lost; empty for one that is nothing to count.</summary>
        internal static Dictionary<long, PassDeed> DeedsOf(FightInstance fight)
        {
            if (fight.TutorialStep != 0 || fight.DefendingAllianceId != 0) return [];
            var people = fight.Azul.Concat(fight.Rojo).Where(f => !f.IsMonster && !f.EsInvocado && !f.EsIlusion && !f.IsBot && !f.IsCompanion)
                .Select(f => (Fighter: f, Account: AccountOf(f), Side: fight.EquipoDe(f.Id), Left: fight.Gone.Contains(f.Id))).Where(p => p.Account > 0).ToList();
            var accounts = people.GroupBy(p => p.Account).Where(g => g.Any(p => !p.Left)).ToList();
            bool Fell(IEnumerable<(Fighter Fighter, long Account, int Side, bool Left)> own) => own.Any(p => p.Left || !p.Fighter.IsAlive || fight.Muertos.Contains(p.Fighter));
            int Together(int side) => people.Where(p => p.Side == side && !p.Left).Select(p => p.Account).Distinct().Count();

            if (fight.EsPvp)
                return fight.RoundNumber < PvpRounds ? [] : accounts
                    .Where(g => people.Any(p => p.Account != g.Key && g.Any(own => own.Side != p.Side) && !g.Any(own => own.Side == p.Side)))
                    .ToDictionary(g => g.Key, g => new PassDeed(PassDeed.Pvp, Won: g.Any(p => !p.Left && fight.HaGanado(p.Fighter.Id)), Rounds: fight.RoundNumber));

            if (!fight.Reglas.ReparteBotin) return [];
            var paying = FightHandler.PayingMonsters(fight).ToList();
            if (paying.Count == 0) return [];
            long map = fight.RoleplayMapId;
            int dungeon = DungeonMechanics.DungeonAt(map);
            var room = dungeon == 0 ? null : DungeonManager.OfRoom(map);
            int bosses = room == null ? 0 : paying.Count(m => room.Bosses.Contains(m.MonsterId));
            bool finished = room != null && (bosses > 0 || room.Bosses.Count == 0 && map == room.LastRoom);
            return accounts.ToDictionary(g => g.Key, g => new PassDeed(PassDeed.Fight, Won: g.Any(p => !p.Left && fight.HaGanado(p.Fighter.Id)), Monsters: paying.Count, Bosses: bosses,
                Ascended: paying.Count(m => AscendedMonsters.RarityOf(m) != null), Dungeon: finished ? dungeon : 0, Area: Interactives.AreaOfSubArea(DatabaseManager.SubAreaOfMap(map)),
                Fell: Fell(g), Difficulty: PassBoard.RankOf(WorldDifficulty.Of(fight).Id), Rounds: fight.RoundNumber, Players: Together(g.First(p => !p.Left).Side), Bonus: fight.ChallengesMet.Count > 0));
        }

        private static long AccountOf(Fighter fighter)
            => FightHandler.SessionToPay(fighter)?.AccountId is > 0 and var account ? account : DatabaseManager.AccountIdOfCharacter(fighter.Id);

        /// <summary>
        /// The deed with what happened in the rest of the dungeon's run, which is kept for the next room. A run begins in the first
        /// room, or in any that comes before the last one fought in, and is over once the dungeon is won.
        /// </summary>
        private static PassDeed InRun(long account, FightInstance fight, PassDeed deed)
        {
            int dungeon = deed.Kind == PassDeed.Fight ? DungeonMechanics.DungeonAt(fight.RoleplayMapId) : 0;
            if (dungeon == 0) return deed with { FellInRun = deed.Fell };
            int place = PlaceOf(DungeonManager.OfRoom(fight.RoleplayMapId)!, dungeon, fight.RoleplayMapId);
            bool fell = PassStore.Within(t =>
            {
                var run = t.Rows("SELECT Room, Fell FROM AscendiaDungeonRuns WHERE AccountId = $a AND Dungeon = $d;", r => (Room: r.GetInt32(0), Fell: r.GetInt32(1) == 1), ("$a", account), ("$d", dungeon));
                bool so = deed.Fell || !deed.Won || place > 0 && run.Count > 0 && run[0].Fell && place >= run[0].Room;
                if (deed.Won && deed.Dungeon != 0) t.Do("DELETE FROM AscendiaDungeonRuns WHERE AccountId = $a AND Dungeon = $d;", ("$a", account), ("$d", dungeon));
                else t.Do("INSERT OR REPLACE INTO AscendiaDungeonRuns (AccountId, Dungeon, Room, Fell) VALUES ($a, $d, $r, $f);", ("$a", account), ("$d", dungeon), ("$r", place), ("$f", so ? 1 : 0));
                return so;
            });
            return deed with { FellInRun = fell };
        }

        /// <summary>Which room of the way it is. The one a boss chosen at the end is fought in comes after them all.</summary>
        internal static int PlaceOf(DungeonManager.Dungeon room, int dungeon, long map)
        {
            if (room.Id != dungeon) return int.MaxValue;
            int place = room.ShortRun?.PlaceOf(map) ?? -1;
            return place >= 0 ? place : Math.Max(0, room.Rooms.ToList().IndexOf(map));
        }
    }
}
