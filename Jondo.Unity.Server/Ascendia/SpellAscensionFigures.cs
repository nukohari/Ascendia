using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>One enhancement a spell can carry in a slot.</summary>
    /// <param name="Rarity">The rarity it is, and whose cost unlocks it.</param>
    /// <param name="Family">A spell carries one of a family at a time: the ranks of one bonus share it.</param>
    /// <param name="Effect">What it does, one of <see cref="Known"/>. Which spells can take it follows from this.</param>
    /// <param name="Value">How much of it; 1 for what is only switched on; the least a damage line deals.</param>
    /// <param name="Most">The most a damage line deals.</param>
    /// <param name="Element">A damage line's element, one of <see cref="Elements"/>.</param>
    public sealed record SpellEnhancement(string Id, string Name, string Rarity, string Family, string Effect, int Value, int Most = 0, string Element = "")
    {
        public const string Damage = "damage", Healing = "healing", Range = "range", CastsPerTarget = "castsPerTarget", Area = "area",
                            Cooldown = "cooldown", ActionPoints = "actionPoints", LineOfSight = "lineOfSight", Linear = "linear",
                            Strike = "strike";

        internal static readonly string[] Known = [Damage, Healing, Range, CastsPerTarget, Area, Cooldown, ActionPoints, LineOfSight, Linear, Strike];

        /// <summary>The elements as the catalogue numbers them.</summary>
        internal static readonly string[] Elements = ["neutral", "earth", "fire", "water", "air"];
    }

    /// <summary>Spell Ascension's part of content/ascendia/balance.json. Every cost is so many shards of each rarity.</summary>
    public sealed class SpellAscensionFigures
    {
        /// <summary>The most slots a spell can have.</summary>
        public const int MostSlots = 3;

        /// <summary>What each slot of a spell costs, in order. None is a server without Spell Ascension.</summary>
        public IReadOnlyList<Dictionary<string, int>> Slots { get; init; } = [];

        /// <summary>What unlocking an enhancement of each rarity costs, for one spell.</summary>
        public Dictionary<string, Dictionary<string, int>> Unlocks { get; init; } = [];

        /// <summary>What a gift asks for an enhancement instead (ForgeGift.Unlocks). None is nothing at all.</summary>
        public Dictionary<string, int> FirstUnlock { get; init; } = [];

        public IReadOnlyList<SpellEnhancement> Enhancements { get; init; } = [];

        public SpellEnhancement? Enhancement(string? id) => Enhancements.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

        internal void Check(Action<bool, string> require, AscendedFigures shards)
        {
            require(Slots.Count <= MostSlots, $"a spell has {MostSlots} slots at most");
            require(Slots.Count == 0 || shards.Rarities.All(r => r.Shard > 0), "spell slots are paid in shards, so every rarity needs one");
            foreach (var cost in Slots.Concat(Unlocks.Values))
                require(cost.Count > 0 && cost.All(c => shards.Rarity(c.Key) != null && c.Value > 0),
                    "every cost of Spell Ascension must be of one or more shards of rarities that exist");
            require(FirstUnlock.All(c => shards.Rarity(c.Key) is { Shard: > 0 } && c.Value > 0), "the first unlock is paid in shards of rarities that exist");
            require(Enhancements.Select(e => e.Id.ToLowerInvariant()).Distinct().Count() == Enhancements.Count, "two enhancements share an id");
            foreach (var e in Enhancements)
            {
                require(e.Id.Length > 0 && !e.Id.Any(char.IsWhiteSpace) && e.Name.Length > 0 && e.Family.Length > 0, $"enhancement \"{e.Id}\" needs an id without spaces, a name and a family");
                require(SpellEnhancement.Known.Contains(e.Effect), $"enhancement \"{e.Id}\" does something the server does not know: \"{e.Effect}\"");
                require(e.Value is > 0 and <= 1000, $"enhancement \"{e.Id}\" has a value out of range");
                require(Unlocks.ContainsKey(e.Rarity), $"enhancement \"{e.Id}\" is of a rarity without an unlocking cost");
                require(e.Effect != SpellEnhancement.Strike || SpellEnhancement.Elements.Contains(e.Element) && e.Most >= e.Value && e.Most <= 1000,
                    $"enhancement \"{e.Id}\" is a damage line, and needs an element ({string.Join(", ", SpellEnhancement.Elements)}) and a most that is not under its value");
            }
        }
    }
}
