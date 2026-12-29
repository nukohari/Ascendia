using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// What JondoFix's window of the Ascended Forge shows (its AscendiaForge.cs): what each Ascended Dofus takes, how much of
    /// it the character has and what it gives at each rank; and the worn gear that can be made Ascended, with what the shards of
    /// each rarity would make of the chosen piece. Every word and figure is the server's, but for the names of the game's items.
    /// </summary>
    /// <remarks>
    /// It opens from Ascendia's menu, anywhere, and when Dorrin calls for it. A client without it has Dorrin's table in the
    /// game's own window instead (<see cref="GearForge.Anvil"/>).
    /// </remarks>
    internal static class ForgeWindow
    {
        /// <summary>What is chosen when it is not a recipe.</summary>
        internal const string Gear = "gear";
        /// <summary>The list of every Dofus the forge makes.</summary>
        internal const string Dofus = "dofus";

        /// <summary>How long after its last question the window counts as open. It asks every four seconds.</summary>
        private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(9);

        private static ForgeFigures Figures => AscendiaBalance.Current.Forge;
        private static AscendedFigures Rarities => AscendiaBalance.Current.AscendedMonsters;

        internal static bool Enabled => AscendedForge.Enabled || GearForge.Enabled;

        /// <summary>What a rank gives, in words.</summary>
        private static readonly IReadOnlyDictionary<string, string> Named = new Dictionary<string, string>
        {
            ["vitality"] = "Vitality", ["strength"] = "Strength", ["intelligence"] = "Intelligence", ["chance"] = "Chance", ["agility"] = "Agility",
            ["wisdom"] = "Wisdom", ["prospecting"] = "Prospecting", ["finalDamage"] = "Final damage",
        };

        /// <summary>Has the window opened on a recipe or on the gear. False for a client that has none.</summary>
        internal static bool Call(GameSession session, string what)
        {
            if (!session.State.HasForgeWindow || !Enabled) return false;
            session.State.ForgeCalled = (session.State.ForgeCalled.Times + 1, what);
            return true;
        }

        /// <summary>Whether the player has the window open.</summary>
        internal static bool IsOpen(GameSession session) => session.State.ForgeSeenAt is { } at && DateTime.UtcNow - at < Fresh;

        /// <summary>Makes a recipe from what is in the bag, and says what came of it.</summary>
        internal static async Task<ForgeResult> CraftAsync(GameSession session, string recipe)
        {
            if (AscendiaTutorial.ForgeNotice(session) is { } why) return new(false, why);
            var result = await AscendedForge.CraftAsync(session, recipe);
            if (result.Done) await AscendiaTutorial.MadeAsync(session, recipe);
            return result;
        }

        /// <summary>Makes a worn piece Ascended. One that was taken off meanwhile stays as it is.</summary>
        internal static async Task<ForgeResult> AscendAsync(GameSession session, long piece, string rarity)
            => Equipment.ByUid(session, piece) is { } worn && Equipment.IsWorn(worn.Position) ? await GearForge.ForgeAsync(session, piece, rarity)
                : new(false, "Put on the piece you want to ascend.");

        /// <summary>Each item the forge makes, with its recipe: the mod adds "Recipe" to what a right click on one offers.</summary>
        internal static IEnumerable<object> Makes => (AscendedForge.Enabled ? Figures.Recipes : []).Select(r => new { item = r.Makes, recipe = r.Id });

        /// <summary>What to open on: the first recipe that can be made, or the list of them all, or the gear.</summary>
        internal static string FirstOf(GameSession session)
            => !AscendedForge.Enabled ? Gear : GearForge.Anvil.Next(session)?.Id ?? Dofus;

        private static bool Made(GameSession session, ForgeRecipe recipe) => recipe.Once && AscendedForge.HasMade(session.CharacterId, recipe.Id);

        /// <param name="done">What was asked for, and what came of it.</param>
        /// <param name="piece">The piece of gear whose figures to tell; 0 for none.</param>
        /// <param name="chosen">What to show at first; empty to leave it as it is in the window.</param>
        internal static object Of(GameSession session, ForgeResult done, long piece = 0, string chosen = "")
        {
            session.State.ForgeSeenAt = DateTime.UtcNow;
            string? hindrance = AscendiaTutorial.ForgeNotice(session) ?? AscensionShards.Hindrance(session);
            // Only what is worn: a bag can hold hundreds of pieces.
            var pieces = !GearForge.Enabled ? [] : Equipment.All(session).Where(i => Equipment.IsWorn(i.Position) && GearForge.Fits(i)).OrderBy(i => i.Position).ToList();
            return new
            {
                done = done.Done,
                said = done.Said,
                chosen,
                recipes = (AscendedForge.Enabled ? Figures.Recipes : []).Select(r => About(session, r, hindrance)),
                gear = !GearForge.Enabled ? null : new
                {
                    note = hindrance ?? "",
                    rules = GearForge.Rules,
                    tiers = Figures.Gear.Select(t => (Tier: t, Rarity: Rarities.Rarity(t.Rarity)!)).Select(t => new
                    {
                        id = t.Tier.Rarity, name = t.Rarity.Name, percent = t.Tier.Percent, cost = t.Tier.Cost, held = AscensionShards.Held(session, t.Rarity.Shard),
                    }),
                    pieces = pieces.Select(p => new { uid = p.Uid, item = p.Template }),
                    piece = pieces.FirstOrDefault(p => p.Uid == piece) is { } one ? new { uid = one.Uid, lines = LinesOf(one) } : null,
                },
            };
        }

        /// <summary>What a piece gives now and with the shards of each rarity, in the order of the balance file. None of those for what stays.</summary>
        private static IEnumerable<object> LinesOf(Equipment.Item piece)
        {
            // The first is the line that names the rarity.
            var after = Figures.Gear.Select(t => GearForge.Forged(piece.Effects, t).Skip(1).ToList()).ToList();
            for (int i = 0; i < piece.Effects.Count; i++)
            {
                var line = piece.Effects[i];
                if (EffectWords.Of(line.Effect) is not { } words) continue;
                bool grows = GearForge.Grows(line);
                yield return new { name = words.Name, now = EffectWords.FigureOf(words, line), then = grows ? after.Select(a => EffectWords.FigureOf(words, a[i])).ToArray() : [] };
            }
        }

        private static object About(GameSession session, ForgeRecipe recipe, string? hindrance)
        {
            var dofus = Figures.DofusOf(recipe.Makes)!;
            bool made = Made(session, recipe);
            var needs = recipe.Needs.Select(n => (n.Item, n.Count, Held: AscendedForge.HeldForGift(session, n.Item))).ToList();
            var missing = needs.Where(n => n.Held < n.Count).ToList();
            return new
            {
                id = recipe.Id,
                item = recipe.Makes,
                name = dofus.Name,
                about = $"Level {DatabaseManager.ItemLevelRequirement(recipe.Makes)}. " + (recipe.Once ? "Each character makes one." : "You can make more than one.")
                    + (recipe.Bound ? " It cannot be traded." : ""),
                can = !made && missing.Count == 0 && hindrance == null,
                made,
                ready = !made && missing.Count == 0,
                status = made ? "Already made" : missing.Count == 0 ? "Ready to craft" : $"{needs.Count - missing.Count} of {needs.Count} materials",
                note = made ? $"You already made the {dofus.Name}."
                    : missing.Count > 0 ? "You still need " + string.Join(", ", missing.Select(m => Some(m.Count - m.Held, AscendedForge.NameOf(m.Item)))) + "."
                    : hindrance ?? (dofus.Ranks.Count > 1 ? "It is made at rank I. Shards raise it later." : ""),
                needs = needs.Select(n => new { item = n.Item, name = AscendedForge.NameOf(n.Item), from = SourceOf(recipe, n.Item), held = n.Held, count = n.Count }),
                ranks = dofus.Ranks.Select(r => new
                {
                    gives = r.Gives.Select(g => new { name = Named.GetValueOrDefault(g.Key, g.Key), value = g.Key == "finalDamage" ? $"+{g.Value}%" : $"+{g.Value}" }),
                    cost = (r.Cost ?? new Dictionary<string, int>()).Select(c => new { id = c.Key, count = c.Value }),
                }),
            };
        }

        private static string Some(int count, string what) => $"{count} {what}{(count > 1 ? "s" : "")}";

        /// <summary>Where a material comes from, in a few words; nothing when that is not known.</summary>
        internal static string SourceOf(ForgeRecipe recipe, int item)
        {
            if (Figures.Cards.FirstOrDefault(c => c.Item == item) is { } card)
                return FormattableString.Invariant($"From {string.Join(" or ", card.Bosses.Select(AscendedMonsters.NameOf).Distinct())}, {card.Percent:0.##}% base chance");
            // Before the shards: the lesson gives the one for its recipe.
            if (Figures.Gifts.Any(g => g.Until == recipe.Id && g.Items.Any(i => i.Item == item))) return "From the tutorial";
            return Rarities.Rarities.Any(r => r.Shard == item) ? "From Ascended Monsters" : "";
        }
    }
}
