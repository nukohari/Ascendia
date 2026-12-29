using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>So many of one item.</summary>
    public sealed record ForgePart(int Item, int Count);

    /// <summary>Something the Ascended Forge makes.</summary>
    /// <param name="Makes">The item: one of <see cref="ForgeFigures.Dofus"/>, made at its first rank.</param>
    /// <param name="Bound">Whether it belongs for good to the character that makes it.</param>
    /// <param name="Once">Whether a character can make it a single time.</param>
    public sealed record ForgeRecipe(string Id, int Makes, IReadOnlyList<ForgePart> Needs, bool Bound = false, bool Once = false);

    /// <summary>One rank of an Ascended Dofus: what it gives, all of it, and the shards that raise it here from the rank before.</summary>
    public sealed record DofusRank(IReadOnlyDictionary<string, int> Gives, IReadOnlyDictionary<string, int>? Cost = null);

    public sealed record AscendedDofus(int Item, string Name, IReadOnlyList<DofusRank> Ranks);

    /// <summary>A card that a dungeon's boss gives now and then, for the recipe of an Ascended Dofus.</summary>
    /// <param name="Percent">The chance for each winner, before his prospecting and what the fight adds.</param>
    /// <param name="Bosses">The monsters that give it, each in the last room of its dungeon.</param>
    public sealed record BossCard(int Item, double Percent, IReadOnlyList<int> Bosses);

    /// <summary>What a character is given a single time: bound items, spell slots and enhancements.</summary>
    /// <param name="Slots">How many first slots of a spell it opens for free.</param>
    /// <param name="Unlocks">How many enhancements of each rarity it unlocks for SpellAscensionFigures.FirstUnlock instead of their price.</param>
    /// <param name="Until">The recipe its items are for: until that is made, asking again replaces those that were lost.</param>
    /// <param name="ForUnlock">Whether its items are for such an enhancement: they are replaced until it is unlocked.</param>
    public sealed record ForgeGift(string Id, IReadOnlyList<ForgePart> Items, int Slots = 0, IReadOnlyDictionary<string, int>? Unlocks = null, string? Until = null, bool ForUnlock = false);

    /// <summary>What gear forged with the shards of a rarity becomes.</summary>
    /// <param name="Percent">How much more its figures are.</param>
    /// <param name="Cost">The shards it takes.</param>
    /// <param name="Refund">Those the buyer of Ascended gear gives for it, always fewer.</param>
    public sealed record GearTier(string Rarity, int Percent, int Cost, int Refund);

    /// <summary>The Ascended Forge's part of content/ascendia/balance.json.</summary>
    public sealed class ForgeFigures
    {
        public IReadOnlyList<ForgeRecipe> Recipes { get; init; } = [];
        public IReadOnlyList<AscendedDofus> Dofus { get; init; } = [];
        public IReadOnlyList<ForgeGift> Gifts { get; init; } = [];

        /// <summary>The bosses' cards. None is a server without them.</summary>
        public IReadOnlyList<BossCard> Cards { get; init; } = [];

        /// <summary>Ascended gear, by rarity. None is a server without it.</summary>
        public IReadOnlyList<GearTier> Gear { get; init; } = [];

        /// <summary>What a rank can give, and the game's effect for it.</summary>
        internal static readonly IReadOnlyDictionary<string, int> Effects = new Dictionary<string, int>
        {
            ["vitality"] = 125, ["strength"] = 118, ["intelligence"] = 126, ["chance"] = 123, ["agility"] = 119, ["wisdom"] = 124, ["prospecting"] = 176,
            ["finalDamage"] = 1171,
        };

        public ForgeRecipe? Recipe(string id) => Recipes.FirstOrDefault(r => r.Id == id);
        public AscendedDofus? DofusOf(int item) => Dofus.FirstOrDefault(d => d.Item == item);
        public ForgeGift? Gift(string id) => Gifts.FirstOrDefault(g => g.Id == id);

        internal void Check(Action<bool, string> require, AscendedFigures shards, SpellAscensionFigures spells)
        {
            static bool Apart<T>(IEnumerable<T> keys) => keys.GroupBy(k => k).All(g => g.Count() == 1);
            bool Counted(IReadOnlyList<ForgePart>? parts) => parts != null && parts.All(p => p.Item > 0 && p.Count > 0) && Apart(parts.Select(p => p.Item));

            require(Apart(Recipes.Select(r => r.Id)) && Apart(Dofus.Select(d => d.Item)) && Apart(Gifts.Select(g => g.Id)), "two recipes, Dofus or gifts of the forge share an id");
            foreach (var d in Dofus)
            {
                require(d.Name is { Length: > 0 } && d.Ranks is { Count: > 0 }, $"Dofus {d.Item} needs a name and a rank");
                for (int i = 0; i < d.Ranks.Count; i++)
                {
                    var (rank, before) = (d.Ranks[i], i == 0 ? null : d.Ranks[i - 1]);
                    require(rank.Gives is { Count: > 0 } && rank.Gives.All(g => Effects.ContainsKey(g.Key) && g.Value > 0),
                        $"rank {i + 1} of {d.Name} gives something the server does not know ({string.Join(", ", Effects.Keys)})");
                    // An item's rank is read from what it gives, so each has to give more than the one before.
                    require(before == null || before.Gives.All(g => rank.Gives.GetValueOrDefault(g.Key) >= g.Value) && rank.Gives.Any(g => g.Value > before.Gives.GetValueOrDefault(g.Key)),
                        $"rank {i + 1} of {d.Name} must give no less than the one before, and more of something");
                    require(before == null || rank.Cost is { Count: > 0 } && rank.Cost.All(c => shards.Rarity(c.Key) is { Shard: > 0 } && c.Value > 0),
                        $"rank {i + 1} of {d.Name} needs a cost in shards");
                }
            }
            require(Apart(Gear.Select(t => t.Rarity)), "two kinds of Ascended gear share a rarity");
            foreach (var t in Gear)
                require(shards.Rarity(t.Rarity) is { Shard: > 0 } && t.Percent is > 0 and <= 1000 && t.Refund > 0 && t.Refund < t.Cost,
                    $"the {t.Rarity} Ascended gear needs a rarity with a shard, a percentage, and a refund under its cost");
            foreach (var r in Recipes)
                require(r.Id is { Length: > 0 } && DofusOf(r.Makes) != null && r.Needs is { Count: > 0 } && Counted(r.Needs), $"the recipe \"{r.Id}\" has something missing or out of range");
            require(Apart(Cards.Select(c => c.Item)), "two cards of the forge are the same item");
            foreach (var c in Cards)
                require(c.Item > 0 && c.Percent is >= 0 and <= 100 && c.Bosses is { Count: > 0 } && c.Bosses.All(b => b > 0) && Apart(c.Bosses), $"the card {c.Item} needs a chance of 0 to 100 and its bosses");
            foreach (var g in Gifts)
                require(g.Id is { Length: > 0 } && Counted(g.Items) && g.Slots >= 0 && (g.Until == null || Recipe(g.Until) is { Once: true }) && (g.Unlocks ?? new Dictionary<string, int>()).All(u => spells.Unlocks.ContainsKey(u.Key) && u.Value > 0),
                    $"the gift \"{g.Id}\" has something missing or out of range");
        }
    }
}
