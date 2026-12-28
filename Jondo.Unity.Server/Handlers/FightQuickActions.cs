using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>What the switches of Ascendia's quick-action bar (QuickActions) do inside a fight.</summary>
    public static partial class FightHandler
    {
        /// <summary>
        /// How long a skipped turn is seen, and how long the placement: the client is still drawing them. Never at once: a fight
        /// where everybody passes would hold its own lock for good, and the switch could not be turned off.
        /// </summary>
        internal const int SkipAfterMs = 600, ReadyAfterMs = 1_200;

        /// <summary>The longer wait where somebody of the party stands by and could still come in: once it starts, nobody can.</summary>
        internal const int ReadyWithPartyMs = 8_000;

        /// <summary>The turn of a person, neither a summon's nor that of anybody he plays besides himself.</summary>
        private static bool IsAPlayersOwn(Fighter fighter)
            => !fighter.IsMonster && !fighter.IsBot && !fighter.EsInvocado && !fighter.IsPlayedAlly;

        private static void SkipTurnSoon(GameSession session, FightInstance fight, int afterMs)
        {
            int round = fight.RoundNumber, slot = fight.TurnSlot;
            Later(session, fight, afterMs, async () =>
            {
                if (fight.State != FightState.Ongoing || fight.TurnAwaitingConfirmation || fight.RoundNumber != round || fight.TurnSlot != slot
                    || fight.CurrentFighter?.Id != session.CharacterId || !QuickActions.IsOn(session.CharacterId, QuickActions.Skip)) return;
                Program.LogDebug($"[Fight] {session.CharacterId} has the turn skipped.");
                await PassTurnOfAsync(session.Stream, fight);
            });
        }

        /// <summary>Ready by itself, for whoever has it switched on.</summary>
        private static void ReadySoon(GameSession session, FightInstance fight)
        {
            if (!QuickActions.IsOn(session.CharacterId, QuickActions.Ready)) return;
            Later(session, fight, PartyStandsBy(session, fight) ? ReadyWithPartyMs : ReadyAfterMs, async () =>
            {
                if (fight.State != FightState.Placement || fight.Buscar(session.CharacterId) is not { IsReady: false }
                    || !QuickActions.IsOn(session.CharacterId, QuickActions.Ready)) return;
                await DeclareReadyAsync(fight, session.CharacterId);
            });
        }

        private static bool PartyStandsBy(GameSession session, FightInstance fight)
            => Parties.Of(session.CharacterId) is { } party && Parties.MembersOf(party).Any(id => id != session.CharacterId
                && SessionRegistry.FindByCharacter(id) is { } other && !other.State.IsInFight && other.MapId == fight.RoleplayMapId);

        /// <summary>A switch has changed while its character fights: it counts from now on.</summary>
        internal static void QuickActionChanged(GameSession session, string which, bool on)
        {
            if (!session.State.IsInFight || FightOf(session.CharacterId) is not { } fight) return;
            if (which == QuickActions.Ready && on) ReadySoon(session, fight);
            if (which == QuickActions.Skip && on) SkipTurnSoon(session, fight, 0);
            if (which == QuickActions.Summons) Later(session, fight, 0, () => SwitchSummonsAsync(session, fight));
        }

        private static async Task SwitchSummonsAsync(GameSession session, FightInstance fight)
        {
            // Read again: it may have been switched back while this waited.
            bool left = !QuickActions.IsOn(session.CharacterId, QuickActions.Summons);
            foreach (var summon in TodosLosCombatientes(fight).Where(f => f is { EsInvocado: true }).ToList())
            {
                if (summon.LeftToItself == left || fight.Buscar(summon.Invocador) is not { IsMonster: false, IsBot: false } summoner
                    || PlayerOf(summoner) != session.CharacterId) continue;
                summon.LeftToItself = left;
            }
            if (fight.State != FightState.Ongoing) return;
            // The one whose turn he was playing goes on alone. Back to him, it is from its next turn: AbrirElTurno hands over its bar.
            if (left && !fight.TurnAwaitingConfirmation && fight.CurrentFighter is { EsInvocado: true, IsAlive: true, LeftToItself: true } playing
                && fight.LastAnnouncedTurn.FighterId == playing.Id && fight.LastAnnouncedTurn.Round == fight.RoundNumber)
                await MonsterTurnAsync(session.Stream, fight, playing);
        }

        /// <summary>Under the same locks, and in the same order, as what comes from the client.</summary>
        private static void Later(GameSession session, FightInstance fight, int afterMs, Func<Task> act)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(afterMs);
                    using var turn = await session.EnterTurnAsync();
                    await InParticipantTurnAsync(session, async now =>
                    {
                        if (now == fight && fight.FinPendiente == 0) await act();
                    });
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Ascendia] A quick action of {session.CharacterId} failed in fight #{fight.FightId}: {ex.Message}");
                }
            });
        }
    }
}
