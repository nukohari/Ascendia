using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>One rarity of the Ascended Monsters.</summary>
    /// <param name="Modifiers">How many different modifiers a monster of it has.</param>
    /// <param name="LookScale">The size it is drawn at, in percent of the monster's own.</param>
    /// <param name="Shard">The item a defeated one gives (content/ascendia/items.json); 0 for none.</param>
    public sealed record MonsterRarity(string Id, string Name, string Colour, double Life, double Damage, int Modifiers, int LookScale = 100, int Shard = 0);

    /// <summary>Each rarity's chance in percent for a monster of this level or more. Whatever is left is an ordinary monster.</summary>
    public sealed record AscendedChances(int FromLevel, Dictionary<string, double> Percent);

    /// <summary>What one modifier does. Each reads the figures its description names.</summary>
    /// <param name="Strength">In percent: of damage, of health or of the damage dealt, by modifier.</param>
    /// <param name="Duration">How many of its own turns what it leaves lasts.</param>
    /// <param name="Cooldown">Every how many of its own turns it works, starting with the first.</param>
    /// <param name="Range">In cells, for the targets other than itself.</param>
    /// <param name="Limit">In percent of its health, the most it heals between two of its turns.</param>
    /// <param name="Targets">self, allies (its side without itself), enemies or all.</param>
    public sealed record MonsterModifier(string Id, string Name, string Description, double Strength = 0, int Duration = 1,
                                         int Cooldown = 1, int Range = 0, double Limit = 0, string Targets = MonsterModifier.Self)
    {
        public const string Self = "self", Allies = "allies", Enemies = "enemies", All = "all";

        /// <summary>The seven the server knows how to run.</summary>
        public const string Berserker = "berserker", Vampiric = "vampiric", Armored = "armored", Regenerator = "regenerator",
                            Volatile = "volatile", Commander = "commander", Phantom = "phantom";

        internal static readonly string[] Known = [Berserker, Vampiric, Armored, Regenerator, Volatile, Commander, Phantom];

        /// <summary>Its description with its figures in place.</summary>
        public string Explained => Description
            .Replace("{strength}", Text(Strength)).Replace("{limit}", Text(Limit))
            .Replace("{duration}", Text(Duration)).Replace("{cooldown}", Text(Cooldown)).Replace("{range}", Text(Range));

        private static string Text(double figure) => FormattableString.Invariant($"{figure}");
    }

    /// <summary>The Ascended Monsters' part of content/ascendia/balance.json.</summary>
    public sealed class AscendedFigures
    {
        /// <summary>Weakest first.</summary>
        public IReadOnlyList<MonsterRarity> Rarities { get; init; } = [];

        /// <summary>By level, lowest first.</summary>
        public IReadOnlyList<AscendedChances> Chances { get; init; } = [];

        public IReadOnlyList<MonsterModifier> Modifiers { get; init; } = [];

        /// <summary>How many shards of a rarity make one of the next; 0 for a server without shards.</summary>
        public int ShardsForNext { get; init; }

        public MonsterRarity? Rarity(string? id) => Rarities.FirstOrDefault(r => r.Id == id);

        public MonsterModifier? Modifier(string id) => Modifiers.FirstOrDefault(m => m.Id == id);

        public AscendedChances? ChancesAt(int level) => Chances.LastOrDefault(c => c.FromLevel <= level);

        internal void Check(Action<bool, string> require)
        {
            require(Rarities.Select(r => r.Id).Distinct().Count() == Rarities.Count, "two rarities share an id");
            foreach (var r in Rarities)
                require(r.Life > 0 && r.Damage > 0 && r.Modifiers >= 0 && r.Modifiers <= Modifiers.Count && r.LookScale is >= 10 and <= 400,
                    $"rarity \"{r.Id}\" has a figure out of range");
            require(ShardsForNext >= 0, "shardsForNext cannot be negative");
            require(ShardsForNext == 0 || Rarities.All(r => r.Shard > 0) && Rarities.Select(r => r.Shard).Distinct().Count() == Rarities.Count,
                "with shards, each rarity needs its own");
            require(Chances.Zip(Chances.Skip(1)).All(pair => pair.First.FromLevel < pair.Second.FromLevel),
                "the chances of Ascended Monsters must go from the lowest level to the highest");
            foreach (var c in Chances)
            {
                require(c.Percent.Keys.All(id => Rarity(id) != null), $"the chances from level {c.FromLevel} name a rarity that does not exist");
                require(c.Percent.Values.All(p => p >= 0) && c.Percent.Values.Sum() <= 100,
                    $"the chances from level {c.FromLevel} must be positive and add up to 100 at most");
            }
            require(Modifiers.Select(m => m.Id).Distinct().Count() == Modifiers.Count, "two modifiers share an id");
            foreach (var m in Modifiers)
            {
                require(MonsterModifier.Known.Contains(m.Id), $"there is no modifier \"{m.Id}\"");
                require(m is { Strength: >= 0, Duration: >= 1, Cooldown: >= 1, Range: >= 0, Limit: >= 0 }, $"modifier \"{m.Id}\" has a figure out of range");
                require(m.Targets is MonsterModifier.Self or MonsterModifier.Allies or MonsterModifier.Enemies or MonsterModifier.All,
                    $"modifier \"{m.Id}\" has targets other than self, allies, enemies or all");
                require(m.Id != MonsterModifier.Berserker || m.Targets == MonsterModifier.Self, "the berserker's only target is itself");
            }
        }
    }
}
