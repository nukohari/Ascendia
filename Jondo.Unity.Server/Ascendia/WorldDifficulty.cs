using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The world difficulties: each player chooses one, everybody shares the same world, and a fight keeps
    /// the one it was opened with.
    /// </summary>
    /// <remarks>
    /// In a party the leader's choice counts, whoever of it opens the fight. The fight's monsters are
    /// multiplied when they come onto the board -- at the opening, when a dungeon regrows them for the people
    /// who join, and wave by wave -- and what a monster summons takes its summoner's. Each fighter carries
    /// what it was multiplied by (Fighter.DifficultyLife), which is what keeps it from happening twice.
    /// An Ascended Monster's rarity multiplies in the same step; what it summons takes only the difficulty.
    /// Only fights that pay for beating monsters: not duels, the koliseo, prisms, tax collectors or training.
    /// </remarks>
    public static class WorldDifficulty
    {
        public static Difficulty Default => AscendiaBalance.Current.Difficulties[0];

        public static Difficulty? Find(string? text)
            => AscendiaBalance.Current.Difficulties.FirstOrDefault(d =>
                string.Equals(d.Id, text?.Trim(), StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.Name, text?.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>What a character chose for itself.</summary>
        public static Difficulty ChosenBy(long characterId) => Find(AscendiaStore.DifficultyOf(characterId)) ?? Default;

        /// <summary>What a fight this character opens is fought at: its own choice, or its party leader's.</summary>
        public static Difficulty For(long characterId) => ChosenBy(Parties.Of(characterId)?.LeaderId ?? characterId);

        /// <summary>The difficulty a fight was opened at.</summary>
        public static Difficulty Of(FightInstance fight) => Find(fight.WorldDifficulty) ?? Default;

        internal static bool Applies(FightInstance fight)
            => fight.Reglas.EnfrenteHayMonstruos && fight.Reglas.ReparteBotin && fight.DefendingAllianceId == 0;

        /// <summary>Settles a new fight's difficulty and brings its monsters to it.</summary>
        public static void OnFightCreated(FightInstance fight, long opener)
        {
            if (!Applies(fight)) return;
            fight.WorldDifficulty = For(opener).Id;
            ScaleMonsters(fight);
        }

        /// <summary>Every monster in front that has not been multiplied yet.</summary>
        public static void ScaleMonsters(FightInstance fight)
        {
            if (fight.WorldDifficulty.Length == 0) return;
            foreach (var monster in fight.Rojo.Where(m => m.IsMonster && !m.EsInvocado && !m.EsIlusion).ToList())
                ScaleArrival(fight, monster);
        }

        /// <summary>A monster about to join the fight, once its life is settled.</summary>
        public static void ScaleArrival(FightInstance fight, Fighter monster)
        {
            if (fight.WorldDifficulty.Length == 0 || monster.DifficultyLife != 0) return;
            var difficulty = Of(fight);
            Scale(monster, difficulty.Life, difficulty.Damage);
        }

        /// <summary>A creature a monster summons fights at its summoner's difficulty.</summary>
        public static void InheritFrom(Fighter summoner, Fighter summoned)
        {
            if (summoner.DifficultyLife == 0 || summoned.DifficultyLife != 0) return;
            Scale(summoned, summoner.DifficultyLife, summoner.DifficultyDamage);
        }

        /// <summary>A monster whose sheet was built again from its grade: the new life, multiplied as the old was.</summary>
        public static void AfterRebuild(Fighter monster)
        {
            if (monster.DifficultyLife == 0) return;
            monster.MaxHP = monster.CurrentHP = Times(monster.MaxHP, LifeOf(monster));
        }

        private static void Scale(Fighter monster, double life, double damage)
        {
            monster.DifficultyLife = life;
            monster.DifficultyDamage = damage;
            monster.CurrentHP = Times(monster.CurrentHP, LifeOf(monster));
            monster.MaxHP = Times(monster.MaxHP, LifeOf(monster));
        }

        /// <summary>What a monster's life was multiplied by: the difficulty, and its rarity if it is Ascended.</summary>
        internal static double LifeOf(Fighter monster) => monster.DifficultyLife * (monster.Ascended?.Life ?? 1);

        /// <summary>What a monster's blows are multiplied by, before what its modifiers add.</summary>
        internal static double DamageOf(Fighter monster) => monster.DifficultyDamage * (monster.Ascended?.Damage ?? 1);

        internal static int Times(int value, double factor)
            => value <= 0 ? value : (int)Math.Clamp(Math.Round((double)value * factor), 1, int.MaxValue);

        /// <summary>Which number a blow starts from, as far as the difficulty is concerned.</summary>
        internal enum BlowFrom
        {
            /// <summary>The attacker's own dice and characteristics.</summary>
            Attacker,
            /// <summary>A share of the attacker's life, which the difficulty has already multiplied.</summary>
            AttackerLife,
            /// <summary>A share of the target's life, or of the blow it answers: nothing of the monster's own.</summary>
            Target,
        }

        /// <summary>
        /// A blow of the monster's on the other side. One on its own side, or on itself, is left as it is:
        /// those are how a monster's own mechanics spend its life.
        /// </summary>
        internal static int Blow(Fighter attacker, Fighter target, int damage, BlowFrom from = BlowFrom.Attacker, FightInstance? fight = null)
        {
            if (damage <= 0 || attacker == null || attacker.DifficultyDamage == 0 || attacker.TeamId == target.TeamId
                || from == BlowFrom.Target) return damage;
            double factor = DamageOf(attacker) * AscendedMonsters.DamageFactor(fight, attacker);
            return Times(damage, from == BlowFrom.AttackerLife ? factor / LifeOf(attacker) : factor);
        }

        /// <summary>A fight's experience at its difficulty, after everything else.</summary>
        public static long Experience(FightInstance fight, long experience)
            => (long)Math.Floor(experience * Of(fight).Experience + 1e-6);

        /// <summary>Tells somebody who came into a fight what it is fought at, unless it is Normal and so is his own choice.</summary>
        public static async Task TellAsync(GameSession? session, FightInstance fight)
        {
            if (session == null || fight.WorldDifficulty.Length == 0) return;
            var difficulty = Of(fight);
            // Somebody past the last regular level is told, because on Normal he earns nothing.
            bool earnsNothing = difficulty == Default && AscensionLevels.Enabled
                && session.State.CharacterLevel >= AscendiaBalance.Current.MaximumRegularLevel;
            if (difficulty == Default && ChosenBy(session.CharacterId) == Default && !earnsNothing) return;
            await session.SendAsync(InfoMessages.Notice($"World difficulty of this fight: {Describe(difficulty)}"
                + (earnsNothing ? $". {difficulty.Name} gives no Ascension experience." : "")));
        }

        public static string Describe(Difficulty d)
            => FormattableString.Invariant($"{d.Name} (monsters x{d.Life} health, x{d.Damage} damage; experience x{d.Experience})");
    }
}
