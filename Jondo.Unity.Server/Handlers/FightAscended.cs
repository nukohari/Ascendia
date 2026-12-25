using System;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The Ascended Monsters' modifiers at work (<see cref="AscendedMonsters"/>). The two that only make a blow
    /// stronger, Berserker and Commander, are in <see cref="AscendedMonsters.DamageFactor"/>.
    /// </summary>
    /// <remarks>
    /// None can feed itself. A heal is no damage, so it heals nobody else; what a Vampiric one heals has a limit
    /// between two of its turns; and each Volatile one explodes once, whoever its explosion defeats.
    /// </remarks>
    public static partial class FightHandler
    {
        /// <summary>«-# neutral damage», the plain blow an explosion is told as.</summary>
        private const int ExplosionEffect = 100;

        private static bool ItsTurnFor(Fighter bearer, MonsterModifier modifier)
            => (bearer.Ascended!.Turns - 1) % modifier.Cooldown == 0;

        /// <summary>Armored and Regenerator, as their bearer's turn starts.</summary>
        internal static async Task AscendedTurnStartAsync(FightInstance fight, Fighter fighter)
        {
            if (fighter.Ascended == null || !fighter.IsAlive) return;
            fighter.Ascended.Turns++;
            fighter.Ascended.Healed = 0;

            if (AscendedMonsters.Has(fighter, MonsterModifier.Regenerator) is { } regenerator && ItsTurnFor(fighter, regenerator))
                await InASequenceAsync(fight, fighter.Id, async () =>
                {
                    foreach (var target in AscendedMonsters.TargetsOf(fight, fighter, regenerator))
                        await AscendedHealAsync(fight, fighter, target, WorldDifficulty.Times(target.MaxHP, regenerator.Strength / 100));
                });

            if (AscendedMonsters.Has(fighter, MonsterModifier.Armored) is { } armored && ItsTurnFor(fighter, armored))
                await InASequenceAsync(fight, fighter.Id, async () =>
                {
                    foreach (var target in AscendedMonsters.TargetsOf(fight, fighter, armored))
                    {
                        int points = WorldDifficulty.Times(target.MaxHP, armored.Strength / 100);
                        int until = fight.RoundNumber + armored.Duration;
                        await AscendedRowAsync(fight, fighter, target, EffectEngine.ShieldPanelEffect, points, until);
                        target.Escudar(points, until);
                        await FichaATodosAsync(fight, target.Id, Refresco(target, EffectEngine.ShieldCharacteristic, fight.RoundNumber));
                    }
                });
        }

        /// <summary>Phantom, as its bearer's turn ends. Before the turn is closed, so that the row is of this turn.</summary>
        internal static async Task AscendedTurnEndAsync(FightInstance fight, Fighter fighter)
        {
            if (!fighter.IsAlive || AscendedMonsters.Has(fighter, MonsterModifier.Phantom) is not { } phantom || !ItsTurnFor(fighter, phantom)) return;
            await InASequenceAsync(fight, fighter.Id, async () =>
            {
                foreach (var target in AscendedMonsters.TargetsOf(fight, fighter, phantom).Where(t => !MonsterTactics.IsInvisible(t)))
                {
                    await AscendedRowAsync(fight, fighter, target, EffectSupport.Visibility, 1, fight.RoundNumber + phantom.Duration);
                    target.LastSeenCell = target.HeldByFoesAt = target.CellId;
                    target.ToldInvisible = true;
                    await ASuBandoAsync(fight, target.TeamId, CombatActions.Visibility(fighter.Id, target.Id, Game.FightInvisibilityState.Detected));
                    await SalvoASuBandoAsync(fight, target.TeamId, CombatActions.Visibility(fighter.Id, target.Id, Game.FightInvisibilityState.Invisible));
                }
            });
        }

        /// <summary>Vampiric: a share of what its bearer took from the other side.</summary>
        internal static async Task AscendedLeechAsync(FightInstance fight, Fighter dealer, Fighter target, int dealt)
        {
            if (dealt <= 0 || dealer is not { IsAlive: true } || dealer.TeamId == target.TeamId
                || AscendedMonsters.Has(dealer, MonsterModifier.Vampiric) is not { } vampiric) return;
            int left = WorldDifficulty.Times(dealer.MaxHP, vampiric.Limit / 100) - dealer.Ascended!.Healed;
            int heal = Math.Min((int)(dealt * vampiric.Strength / 100), left);
            if (heal <= 0) return;
            int healed = 0;
            foreach (var who in AscendedMonsters.TargetsOf(fight, dealer, vampiric))
                healed = Math.Max(healed, await AscendedHealAsync(fight, dealer, who, heal));
            dealer.Ascended.Healed += healed;
        }

        /// <summary>
        /// Volatile: the explosion of a defeated one. It never turns a victory into a defeat: with nobody of its
        /// side left standing, it leaves whoever it reaches with a point of life.
        /// </summary>
        internal static async Task AscendedExplosionAsync(NetworkStream stream, FightInstance fight, Fighter dead)
        {
            if (dead is not { IsAlive: false, Ascended.Exploded: false } || AscendedMonsters.Has(dead, MonsterModifier.Volatile) is not { } explosion) return;
            dead.Ascended.Exploded = true;
            foreach (var target in AscendedMonsters.TargetsOf(fight, dead, explosion))
            {
                int damage = WorldDifficulty.Times(target.MaxHP, explosion.Strength / 100);
                if (target.TeamId != dead.TeamId && !fight.SigueVivo(dead.TeamId))
                    damage = Math.Min(damage, target.PuntosDeEscudo + target.CurrentHP - 1);
                await UnaParteDelGolpeAsync(stream, fight, dead, ExplosionEffect, 0, target, damage);
            }
            Program.LogDebug($"[Ascended] {dead.Id} explodes.");
        }

        /// <summary>Life given back, as a heal of the author's. How much it was.</summary>
        private static async Task<int> AscendedHealAsync(FightInstance fight, Fighter author, Fighter target, int amount)
        {
            int healed = SpellStates.IsIncurable(target) ? 0 : Math.Min(amount, target.MaxHP - target.CurrentHP);
            if (healed <= 0) return 0;
            target.CurrentHP += healed;
            await ATodosAsync(fight, CombatActions.Heal(author.Id, healed, target.Id));
            AnotarLaCura(fight, author, target, healed);
            await ChallengeWatcher.HealedAsync(fight, author, target);
            await RefrescarLaVidaAsync(null, fight, target, author);
            return healed;
        }

        /// <summary>A row of a modifier's on somebody, told to the board. It falls as its author's turn starts in that round.</summary>
        private static async Task AscendedRowAsync(FightInstance fight, Fighter author, Fighter target, int effect, int amount, int until)
        {
            var row = target.Buffs.Poner(new Buff
            {
                EffectId = effect, Cuanto = amount, Quien = author.Id, Disparador = EffectEngine.AlLanzar,
                CaducaEnRonda = until, EmpiezaEnRonda = fight.RoundNumber, MaxStacks = 1, Dispellable = 1,
            }, fight.SiguienteEmbrujo);
            foreach (var old in target.Buffs.Relevados.ToList())
                await ATodosAsync(fight, new Game.FightEffectRemovedEvent(target.Id, old.Numero));
            var (category, boost) = DatabaseManager.EffectFamily(effect);
            await ATodosAsync(fight, CombatActions.Buff(target.Id, author.Id, row.Numero, effect, 0, 0, amount, 0, 0,
                row.Disparador, until, row.Dispellable, FightProtocol.FamiliaDelEmbrujo(effect, category, boost)));
        }
    }
}
