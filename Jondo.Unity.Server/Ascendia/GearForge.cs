using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// Ascended gear: a normal piece forged with the shards of one rarity gives so many percent more, once and for good,
    /// and a buyer gives part of those shards back for it.
    /// </summary>
    /// <remarks>
    /// The piece stays the item it was, with its better figures and a line that names its rarity, which is how it is known
    /// wherever it goes: worn, traded, sold or stored. A trade is one transaction, both ways.
    /// </remarks>
    public static class GearForge
    {
        /// <summary>The game's effect that shows a text and nothing else.</summary>
        internal const int Mark = 990;

        private static IReadOnlyList<GearTier> Tiers => AscendiaBalance.Current.Forge.Gear;
        private static AscendedFigures Rarities => AscendiaBalance.Current.AscendedMonsters;

        public static bool Enabled => AscensionShards.Enabled && Tiers.Count > 0;

        internal static string Named(string rarity) => $"{Rarities.Rarity(rarity)!.Name} Ascended";

        // ─── Pieces ─────────────────────────────────────────────────────────────────────

        // Super types of the client's item types: amulets, weapons, rings, belts, boots, shields, hats and capes.
        // Dofus have the forge's ranks, and a pet's figures follow its level.
        private static readonly HashSet<int> Families = [1, 2, 3, 4, 5, 7, 10, 11];

        /// <summary>AP, range, MP and summons: one more of these is another piece, not a better one.</summary>
        private static readonly HashSet<int> Kept = [1, 19, 23, 26];

        /// <summary>The rarity a piece was forged at; null for one that was not.</summary>
        internal static GearTier? TierOf(IEnumerable<Equipment.ItemEffect> effects)
            => effects.FirstOrDefault(e => e.Effect == Mark && e.Text != null) is { Text: { } text } ? Tiers.FirstOrDefault(t => Named(t.Rarity) == text) : null;

        /// <summary>Whether a line of a piece grows: what helps its wearer, and the blows of a weapon.</summary>
        internal static bool Grows(Equipment.ItemEffect line)
            => DatabaseManager.IsWeaponDamageEffect(line.Effect)
               || DatabaseManager.EffectMeta(line.Effect) is { Sign: > 0 } what && what.Characteristic != 0 && !Kept.Contains(what.Characteristic);

        /// <summary>Whether a piece can be forged.</summary>
        internal static bool Fits(Equipment.Item piece)
        {
            int type = Forgemagic.TemplateOf(piece.Template)?.Type ?? 0;
            return GearDrops.IsGear(type) && Families.Contains(RandomLoot.FamilyOf(type) ?? 0) && TierOf(piece.Effects) == null && piece.Effects.Any(Grows);
        }

        /// <summary>A piece's lines at a rarity, each to the nearest whole number, with the one that names it first.</summary>
        internal static List<Equipment.ItemEffect> Forged(IEnumerable<Equipment.ItemEffect> effects, GearTier tier)
        {
            long More(long figure) => figure <= 0 ? figure : (figure * (100 + tier.Percent) + 50) / 100;
            return effects.Select(e => Grows(e) ? new Equipment.ItemEffect(e.Effect, More(e.Value), More(e.DiceNum), More(e.DiceSide), e.Text) : e)
                .Prepend(new Equipment.ItemEffect(Mark, 0, 0, 0, Named(tier.Rarity))).ToList();
        }

        private static AscensionShards.Move Taken(Equipment.Item piece, int count) => new(piece.Template, -count, Uid: piece.Uid);

        private static string? Shut() => Enabled ? null : "Ascended gear is off on this server.";

        // ─── Forging ────────────────────────────────────────────────────────────────────

        /// <summary>What is said beside every piece that can be forged.</summary>
        internal const string Rules = "AP, MP, range and summons stay as they are. A piece is ascended only once.";

        /// <summary>Whether a piece is where it can be forged from: in the bag, or worn.</summary>
        internal static bool IsAtHand(Equipment.Item piece) => piece.Position == Equipment.Bag || Equipment.IsWorn(piece.Position);

        /// <summary>
        /// Makes one piece Ascended for the shards of a rarity, and tells what came of it. One that is worn stays on. Of
        /// several alike in the bag, one is.
        /// </summary>
        internal static async Task<ForgeResult> ForgeAsync(GameSession session, long uid, string rarity)
        {
            if ((Shut() ?? AscendiaTutorial.ForgeNotice(session) ?? AscensionShards.Hindrance(session)) is { } why) return new(false, why);
            if (Equipment.ByUid(session, uid) is not { } piece || !IsAtHand(piece)) return new(false, "That piece is not in your bag any more.");
            if (TierOf(piece.Effects) != null) return new(false, "This piece is already Ascended.");
            if (!Fits(piece)) return new(false, "This piece has nothing that can grow.");
            if (Tiers.FirstOrDefault(t => t.Rarity == rarity) is not { } tier) return new(false, "There are no such shards.");
            var shards = Rarities.Rarity(rarity)!;
            if (AscensionShards.Held(session, shards.Shard) < tier.Cost) return new(false, $"That takes {tier.Cost} {shards.Name} Ascension Shards.");

            var better = Forged(piece.Effects, tier);
            var cost = new AscensionShards.Move(shards.Shard, -tier.Cost);
            bool done;
            if (Equipment.IsWorn(piece.Position)) done = await AscendedForge.ReplaceAsync(session, piece, better, [cost]);
            else
            {
                var stacks = AscensionShards.Change(session.CharacterId, [Taken(piece, 1), cost, new(piece.Template, 1, Forgemagic.Serialize(better), Apart: true)]);
                done = stacks != null;
                if (done) await AscensionShards.ShowAsync(session, stacks!);
            }
            return done ? new(true, $"Your piece is now {Named(rarity)}: +{tier.Percent}% for {tier.Cost} {shards.Name} shards.") : new(false, "Your bag changed meanwhile. Try again.");
        }

        /// <summary>
        /// Dorrin's table in the game's own window, for a client without JondoFix's (<see cref="ForgeWindow"/>):
        /// one piece and enough shards of one rarity become that piece Ascended, and the materials of a recipe its Ascended Dofus.
        /// </summary>
        internal sealed class Anvil : Counter
        {
            public override string Key => "forge";

            internal override string? Closed(GameSession session) => Shut() ?? AscendiaTutorial.ForgeNotice(session);

            internal override string Greeting(GameSession session, AscendiaCharacter who)
                => Next(session) is { } recipe
                 ? $"To make the {AscendedForge.NameOf(recipe.Makes)}, lay down {AscendedForge.Describe(recipe)}, then confirm."
                 : $"Lay down one piece of gear and the shards of one rarity: {string.Join(", ", Tiers.Select(t => $"{t.Cost} {Rarities.Rarity(t.Rarity)!.Name} for +{t.Percent}%"))}. "
                 + "AP, MP, range and summons stay as they are, and a piece is forged only once.";

            internal override string? Refuses(Equipment.Item item)
                => AscensionShards.IsPlain(item) || Fits(item) || AscendedForge.IsIngredient(item) ? null
                 : TierOf(item.Effects) != null ? "This piece is already Ascended." : "Only gear with figures that can grow, Ascension Shards and the materials of an Ascended Dofus.";

            /// <summary>The first recipe a character has everything for and may still make; null for none.</summary>
            internal static ForgeRecipe? Next(GameSession session)
                => AscendiaBalance.Current.Forge.Recipes.FirstOrDefault(r => !(r.Once && AscendedForge.HasMade(session.CharacterId, r.Id))
                    && r.Needs.All(n => AscendedForge.HeldForGift(session, n.Item) >= n.Count));

            /// <summary>The recipe whose materials lie there, all of them and nothing else; more of one than it takes stays with its owner.</summary>
            private static ForgeRecipe? Dofus(IReadOnlyList<(Equipment.Item Item, int Quantity)> laid)
            {
                if (!AscendedForge.Enabled || laid.Any(l => !AscendedForge.IsIngredient(l.Item))) return null;
                var by = laid.GroupBy(l => l.Item.Template).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
                // Of two with the same materials, the dearer one that is paid for.
                return AscendiaBalance.Current.Forge.Recipes.OrderByDescending(r => r.Needs.Sum(n => n.Count)).FirstOrDefault(r => r.Needs.Count == by.Count && r.Needs.All(n => by.GetValueOrDefault(n.Item) >= n.Count));
            }

            private static (Equipment.Item Piece, GearTier Tier)? Work(IReadOnlyList<(Equipment.Item Item, int Quantity)> laid)
            {
                var pieces = laid.Where(l => Fits(l.Item)).ToList();
                var shards = laid.Where(l => AscensionShards.IsPlain(l.Item)).GroupBy(l => l.Item.Template).ToList();
                if (pieces is not [{ Quantity: 1 } piece] || shards.Count != 1 || laid.Count != 1 + shards[0].Count()) return null;
                var tier = Tiers.FirstOrDefault(t => Rarities.Rarity(t.Rarity)!.Shard == shards[0].Key);
                return tier != null && shards[0].Sum(s => s.Quantity) >= tier.Cost ? (piece.Item, tier) : null;
            }

            internal override List<(int Item, int Count)> Offer(IReadOnlyList<(Equipment.Item Item, int Quantity)> laid)
                => Work(laid) is { } work ? [(work.Piece.Template, 1)] : Dofus(laid) is { } recipe ? [(recipe.Makes, 1)] : [];

            internal override IReadOnlyList<Equipment.ItemEffect>? Shown(IReadOnlyList<(Equipment.Item Item, int Quantity)> laid)
                => Work(laid) is { } work ? Forged(work.Piece.Effects, work.Tier) : Dofus(laid) is { } recipe ? AscendedForge.Made(recipe) : null;

            internal override async Task<string?> MakeAsync(GameSession session, IReadOnlyList<(Equipment.Item Item, int Quantity)> laid)
            {
                if (!Enabled || session.State.IsInFight) return null;
                if (Dofus(laid) is { } recipe)
                {
                    // The forge makes nothing while an exchange is open, and this one is over.
                    session.State.Barter = null;
                    var result = await AscendedForge.CraftAsync(session, recipe.Id);
                    if (result.Done) await AscendiaTutorial.MadeAsync(session, recipe.Id);
                    return result.Said;
                }
                if (Work(laid) is not { } work) return null;
                // As above, and it is open again should nothing come of it.
                var table = session.State.Barter;
                session.State.Barter = null;
                var forged = await ForgeAsync(session, work.Piece.Uid, work.Tier.Rarity);
                if (!forged.Done) session.State.Barter = table;
                return forged.Done ? forged.Said : null;
            }
        }

        // ─── Buying back ────────────────────────────────────────────────────────────────

        /// <summary>Any number of Ascended pieces for shards of their rarities.</summary>
        internal sealed class Buyer : Counter
        {
            public override string Key => "gear";

            internal override string? Closed(GameSession session) => Shut();

            internal override string Greeting(GameSession session, AscendiaCharacter who)
                => $"{who.Name} buys Ascended gear: {string.Join(", ", Tiers.Select(t => $"{t.Refund} {Rarities.Rarity(t.Rarity)!.Name}"))} shards for a piece of that rarity.";

            internal override string? Refuses(Equipment.Item item) => TierOf(item.Effects) != null ? null : "Only Ascended gear is bought here.";

            private static Dictionary<int, int> Pays(IReadOnlyList<(Equipment.Item Item, int Quantity)> laid)
                => laid.Select(l => (Tier: TierOf(l.Item.Effects), l.Quantity)).Where(l => l.Tier != null)
                    .GroupBy(l => Rarities.Rarity(l.Tier!.Rarity)!.Shard).ToDictionary(g => g.Key, g => g.Sum(l => checked(l.Tier!.Refund * l.Quantity)));

            internal override List<(int Item, int Count)> Offer(IReadOnlyList<(Equipment.Item Item, int Quantity)> laid)
                => laid.All(l => TierOf(l.Item.Effects) != null) ? Pays(laid).OrderBy(p => p.Key).Select(p => (p.Key, p.Value)).ToList() : [];

            internal override async Task<string?> MakeAsync(GameSession session, IReadOnlyList<(Equipment.Item Item, int Quantity)> laid)
            {
                if (!Enabled || session.State.IsInFight || Offer(laid) is not { Count: > 0 } offer) return null;
                var stacks = AscensionShards.Change(session.CharacterId, laid.Select(l => Taken(l.Item, l.Quantity)).Concat(offer.Select(o => new AscensionShards.Move(o.Item, o.Count))));
                if (stacks == null) return null;
                await AscensionShards.ShowAsync(session, stacks);
                return "You received " + string.Join(", ", offer.Select(o => $"{o.Count} {Rarities.Rarities.First(r => r.Shard == o.Item).Name}")) + " shards.";
            }
        }
    }
}
