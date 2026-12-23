using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Client;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>What a monster of the world was drawn as.</summary>
    public sealed record Ascended(MonsterRarity Rarity, IReadOnlyList<MonsterModifier> Modifiers);

    /// <summary>
    /// The Ascended Monsters (<see cref="ServerSettings.AscendedMonsters"/>): which of the world's monsters
    /// are, and what their modifiers add. What the modifiers do in a fight is in Handlers/FightAscended.cs.
    /// </summary>
    /// <remarks>
    /// Each monster of a group is drawn once, when somebody first sees the group, and stays as drawn until
    /// the group is defeated: looking again, losing to it or leaving the fight changes nothing. A group that
    /// the server loads at every start is drawn from its number, this world's seed and how often it has been
    /// defeated, so a restart gives the same answer and a victory a new one. The other groups are made up
    /// while the server runs and go with it. A dungeon's bosses are not regular monsters and are never drawn.
    /// </remarks>
    public static class AscendedMonsters
    {
        private static readonly object _gate = new();
        private static readonly ConcurrentDictionary<int, string> _names = new();
        private static readonly Lazy<Dictionary<int, string>> _english = new(ReadEnglish);
        private static long? _seed;
        private static Dictionary<long, long> _defeats = [];

        public static bool Enabled => ServerSettings.Current.AscendedMonsters;

        private static AscendedFigures Figures => AscendiaBalance.Current.AscendedMonsters;

        /// <summary>Settles the members of a group that have not been drawn yet.</summary>
        internal static void Settle(MobSpawnManager.MobGroup group, bool comesBackAfterARestart)
        {
            if (group.Members.All(m => m.AscendedDrawn)) return;
            ulong from = comesBackAfterARestart ? SeedOf(group.MobId) : (ulong)Random.Shared.NextInt64();
            var met = new Dictionary<int, int>();
            foreach (var member in group.Members)
            {
                if (member.Monster == null) continue;
                // By monster and not by place in the group: a rare member that stays away one day would move the others.
                int nth = met[member.Monster.Id] = met.GetValueOrDefault(member.Monster.Id) + 1;
                if (member.AscendedDrawn) continue;
                if (!Dreams.IsBoss(member.Monster.Id) && !MobSpawnManager.IsTrainingBag(member.Monster.Id))
                    member.Ascended = Draw(MonsterMessages.LevelOf(member), new Dice(Mix(Mix(from + (ulong)member.Monster.Id) + (ulong)nth)));
                member.AscendedDrawn = true;
            }
        }

        /// <summary>One monster's draw: a single roll over the chances of its level, then its modifiers, all different.</summary>
        internal static Ascended? Draw(int level, Dice dice)
        {
            if (Figures.ChancesAt(level) is not { } chances) return null;
            double roll = dice.Next() * 100;
            foreach (var rarity in Figures.Rarities)
            {
                roll -= chances.Percent.GetValueOrDefault(rarity.Id);
                if (roll >= 0) continue;
                var left = Figures.Modifiers.ToList();
                var modifiers = new List<MonsterModifier>();
                while (modifiers.Count < rarity.Modifiers && left.Count > 0)
                {
                    int pick = (int)(dice.Next() * left.Count);
                    modifiers.Add(left[pick]);
                    left.RemoveAt(pick);
                }
                return new Ascended(rarity, modifiers);
            }
            return null;
        }

        /// <summary>A group that the server loads at every start was defeated: the next time it is drawn anew.</summary>
        internal static void Defeated(long groupId)
        {
            if (!Enabled) return;
            lock (_gate)
            {
                Load();
                AscendiaStore.SaveAscendedDefeat(groupId);
                _defeats[groupId] = _defeats.GetValueOrDefault(groupId) + 1;
            }
        }

        private static ulong SeedOf(long groupId)
        {
            lock (_gate)
            {
                Load();
                return Mix(Mix((ulong)_seed!.Value + (ulong)groupId) + (ulong)_defeats.GetValueOrDefault(groupId));
            }
        }

        private static void Load()
        {
            if (_seed != null) return;
            _defeats = AscendiaStore.AscendedDefeats();
            _seed = AscendiaStore.AscendedSeed();
        }

        /// <summary>For the tests: reads the database again, as a restart does.</summary>
        internal static void ForgetCache() { lock (_gate) _seed = null; }

        /// <summary>SplitMix64: the same numbers from the same seed on every machine and version of .NET.</summary>
        internal sealed class Dice(ulong state)
        {
            /// <summary>From 0 up to, and without, 1.</summary>
            public double Next() => (Mix(state += 0x9E3779B97F4A7C15) >> 11) * (1.0 / (1UL << 53));
        }

        private static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
            return z ^ (z >> 31);
        }

        // ─── In a fight ─────────────────────────────────────────────────────────────

        /// <summary>What a member of a group is in its fight. It counts once the difficulty is applied (WorldDifficulty).</summary>
        internal static AscendedState? InFight(MobSpawnManager.MobMember member)
            => member.Ascended is { } a ? new(a.Rarity.Id, a.Rarity.Life, a.Rarity.Damage, a.Modifiers.Select(m => m.Id).ToList()) : null;

        /// <summary>One of a fighter's modifiers, with today's figures; null when it does not have it.</summary>
        internal static MonsterModifier? Has(Fighter fighter, string modifier)
            => fighter.Ascended is { } a && fighter.DifficultyLife != 0 && a.Modifiers.Contains(modifier) ? Figures.Modifier(modifier) : null;

        /// <summary>Who a modifier reaches from where its bearer stands.</summary>
        internal static List<Fighter> TargetsOf(FightInstance fight, Fighter bearer, MonsterModifier modifier)
            => fight.Todos.Where(f => f.IsAlive && !f.EsIlusion && (f == bearer
                    ? modifier.Targets is MonsterModifier.Self or MonsterModifier.All
                    : modifier.Targets != MonsterModifier.Self
                      && (modifier.Targets == MonsterModifier.All || modifier.Targets == MonsterModifier.Allies == (f.TeamId == bearer.TeamId))
                      && MapGeometry.Distance(f.CellId, bearer.CellId) <= modifier.Range)).ToList();

        /// <summary>
        /// What the modifiers multiply a monster's blows by now: its own Berserker, by the health it lacks, and
        /// a Commander near it. Two Commanders are worth one.
        /// </summary>
        internal static double DamageFactor(FightInstance? fight, Fighter attacker)
        {
            double more = 0;
            if (Has(attacker, MonsterModifier.Berserker) is { } berserker && attacker.MaxHP > 0)
                more += berserker.Strength * Math.Clamp(1 - (double)attacker.CurrentHP / attacker.MaxHP, 0, 1);
            if (fight != null)
                more += fight.Todos.Where(f => f.IsAlive)
                    .Select(f => Has(f, MonsterModifier.Commander) is { } commander && TargetsOf(fight, f, commander).Contains(attacker) ? commander.Strength : 0)
                    .DefaultIfEmpty(0).Max();
            return 1 + more / 100;
        }

        // ─── What the players are told ──────────────────────────────────────────────

        /// <summary>The size a rarity is drawn at, in percent.</summary>
        internal static int LookScale(string? rarity) => Figures.Rarity(rarity)?.LookScale ?? 100;

        /// <summary>A fighter's rarity, with today's figures; null when it is not Ascended.</summary>
        internal static MonsterRarity? RarityOf(Fighter fighter) => Figures.Rarity(fighter.Ascended?.Rarity);

        /// <summary>A rarity's place among them all, from the most common.</summary>
        internal static int RankOf(MonsterRarity rarity) => Figures.Rarities.TakeWhile(r => r.Id != rarity.Id).Count();

        /// <summary>The Ascended Monsters standing in a fight, one to a line; empty without any.</summary>
        internal static string Describe(FightInstance fight, bool explained = false)
            => Lines(fight.Rojo.Where(m => m.IsAlive && m.Ascended != null && m.DifficultyLife != 0)
                .Select(m => (m.MonsterId, m.Level, Figures.Rarity(m.Ascended!.Rarity), m.Ascended.Modifiers.Select(Figures.Modifier).OfType<MonsterModifier>())), explained);

        /// <summary>The Ascended Monsters of a map's group.</summary>
        internal static string Describe(MobSpawnManager.MobGroup group, bool explained = false)
            => Lines(group.Members.Where(m => m.Ascended != null)
                .Select(m => (m.Monster.Id, MonsterMessages.LevelOf(m), (MonsterRarity?)m.Ascended!.Rarity, m.Ascended.Modifiers.AsEnumerable())), explained);

        private static string Lines(IEnumerable<(int Monster, int Level, MonsterRarity? Rarity, IEnumerable<MonsterModifier> Modifiers)> monsters, bool explained)
            => string.Join("\n", monsters.Where(m => m.Rarity != null).Select(m =>
            {
                string line = $"<color={m.Rarity!.Colour}><b>{m.Rarity.Name}</b></color> {NameOf(m.Monster)} (level {m.Level})";
                var modifiers = m.Modifiers.Select(x => explained ? $"\n   {x.Name}: {x.Explained}" : x.Name).ToList();
                return modifiers.Count == 0 ? line : line + ": " + string.Join(explained ? "" : ", ", modifiers);
            }));

        /// <summary>Tells somebody who came into a fight which Ascended Monsters are in it.</summary>
        public static async Task TellAsync(GameSession? session, FightInstance fight)
        {
            string monsters = Describe(fight);
            if (session == null || monsters.Length == 0) return;
            await session.SendAsync(InfoMessages.Notice($"Ascended Monsters in this fight (.ascended explains them):\n{monsters}"));
        }

        /// <summary>
        /// A monster's name in English, the language of Ascendia's messages, read from the installed client. Without one it
        /// is the server's own data's, which is in Spanish.
        /// </summary>
        internal static string NameOf(int monster) => _names.GetOrAdd(monster, id =>
        {
            if (_english.Value.TryGetValue(id, out string? english)) return english;
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = DungeonManager.ExpeditionBossNameLookupSql;
            command.Parameters.AddWithValue("$id", id);
            return command.ExecuteScalar() as string ?? $"monster {id}";
        });

        /// <summary>All of them at once, so as not to keep the client's whole table of texts.</summary>
        internal static Dictionary<int, string> NamesFrom(ClientText texts, string table = "Monsters")
        {
            var names = new Dictionary<int, string>();
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = $"SELECT Id, NameId FROM {table} WHERE NameId IS NOT NULL;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                if (texts.Of(reader.GetInt64(1)) is { Length: > 0 } name) names[reader.GetInt32(0)] = name;
            return names;
        }

        private static Dictionary<int, string> ReadEnglish()
        {
            var texts = ClientText.Open(Paths.ClientTextFile(ClientText.TagOf(GameLanguage.English)), GameLanguage.English,
                why => Console.WriteLine($"[Ascendia] Monster names stay in Spanish: {why}"));
            return texts == null ? [] : NamesFrom(texts);
        }
    }
}
