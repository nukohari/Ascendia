using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <param name="Done">Whether what was asked for is there now, by this call or by an earlier one.</param>
    /// <param name="Said">What to tell the player, whether it was done or not.</param>
    public sealed record ForgeResult(bool Done, string Said);

    /// <summary>
    /// The Ascended Forge: Ascended Dofus made from their recipes and raised rank by rank with shards, and the gifts that
    /// teach it. Who offers it, and when, is the callers' affair.
    /// </summary>
    /// <remarks>
    /// Everything is taken and given in one transaction. An upgrade never fails and changes the item in place, worn or not.
    /// The rank of an item is the highest whose figures it reaches, so nothing has to be kept beside it when it changes hands.
    /// </remarks>
    public static class AscendedForge
    {
        private static ForgeFigures Figures => AscendiaBalance.Current.Forge;

        public static bool Enabled => AscensionShards.Enabled && Figures.Dofus.Count > 0;

        private static readonly Equipment.ItemEffect Bound = new(ItemBinding.Character, 0, 0, 0);
        private static readonly string BoundOnly = Forgemagic.Serialize([Bound]);

        private const string SlotGift = "free:slot", GiftMark = "gift:", MadeMark = "made:";
        private static string UnlockGift(string rarity) => "free:unlock:" + rarity;

        // ─── Gifts ──────────────────────────────────────────────────────────────────────

        /// <summary>Whether a character has had a gift.</summary>
        public static bool HasHad(long character, string gift) => Mark(character, GiftMark + gift) != null;

        /// <summary>
        /// Gives a character a gift of the balance file, all of it or nothing, and once however often it is asked. Its items
        /// are bound to the character, so they can be neither traded, sold nor stored. Those lost before the recipe they are
        /// for was made are given again, so that nobody is stuck in the lesson.
        /// </summary>
        internal static async Task<ForgeResult> GiveAsync(GameSession session, string id)
        {
            if (Hindrance(session) is { } why) return new(false, why);
            if (Figures.Gift(id) is not { } gift) return new(false, "There is no such gift.");
            var had = Mark(session.CharacterId, GiftMark + gift.Id);
            bool replaces = gift.Until != null && !HasMade(session.CharacterId, gift.Until) || gift.ForUnlock && AwaitsUnlock(session.CharacterId);
            var items = had == null ? gift.Items
                : replaces ? gift.Items.Select(i => i with { Count = i.Count - Held(session, i.Item, BoundOnly) }).Where(i => i.Count > 0).ToList() : [];
            if (had != null && items.Count == 0) return new(true, "You already have this.");
            var stacks = AscensionShards.Change(session.CharacterId, items.Select(i => new AscensionShards.Move(i.Item, i.Count, BoundOnly)), transaction =>
            {
                // The mark counts the times items were given again, so that two calls at once cannot both do it.
                if (had is { } times) return Again(transaction, session.CharacterId, GiftMark + gift.Id, times);
                if (!Put(transaction, session.CharacterId, GiftMark + gift.Id, 0)) return false;
                if (gift.Slots > 0) Add(transaction, session.CharacterId, SlotGift, gift.Slots);
                foreach (var (rarity, count) in gift.Unlocks ?? new Dictionary<string, int>()) Add(transaction, session.CharacterId, UnlockGift(rarity), count);
                return true;
            });
            if (stacks == null) return new(HasHad(session.CharacterId, gift.Id), "You already have this.");
            await AscensionShards.ShowAsync(session, stacks);
            return new(true, "You received: " + string.Join(", ", items.Select(i => $"{i.Count} {NameOf(i.Item)}")
                .Concat(gift.Slots > 0 && had == null ? ["a first spell slot, and your first enhancement at a special price"] : [])) + ".");
        }

        /// <summary>How many first slots of a spell a character can still open for free.</summary>
        internal static int FreeSlots(long character) => Mark(character, SlotGift) ?? 0;

        /// <summary>Whether a character has an enhancement at the first one's price still to come, or to be given.</summary>
        internal static bool AwaitsUnlock(long character)
            => Figures.Gifts.Where(g => g.Unlocks is { Count: > 0 }).Any(g => !HasHad(character, g.Id) || g.Unlocks!.Keys.Any(r => FreeUnlocks(character, r) > 0));

        /// <summary>How many of an item can pay a gift's price: the plain ones, and those bound to the character.</summary>
        internal static int HeldForGift(GameSession session, int item) => Held(session, item, "[]") + Held(session, item, BoundOnly);

        /// <summary>What takes so many of an item from the bag, those bound to the character first.</summary>
        internal static IEnumerable<AscensionShards.Move> BoundFirst(GameSession session, int item, int count)
        {
            int bound = Math.Min(count, Held(session, item, BoundOnly));
            if (bound > 0) yield return new(item, -bound, BoundOnly);
            if (bound < count) yield return new(item, bound - count);
        }

        /// <summary>How many enhancements of a rarity it can still unlock for the first one's price.</summary>
        internal static int FreeUnlocks(long character, string rarity) => Mark(character, UnlockGift(rarity)) ?? 0;

        internal static bool SpendFreeSlot(SqliteTransaction transaction, long character) => Spend(transaction, character, SlotGift);

        internal static bool SpendFreeUnlock(SqliteTransaction transaction, long character, string rarity) => Spend(transaction, character, UnlockGift(rarity));

        // ─── Making ─────────────────────────────────────────────────────────────────────

        /// <summary>Whether a character has made something that is made once.</summary>
        public static bool HasMade(long character, string recipe) => Mark(character, MadeMark + recipe) != null;

        /// <summary>Makes a recipe's item from what is in the bag. Bound ingredients are used before those that could be traded.</summary>
        internal static async Task<ForgeResult> CraftAsync(GameSession session, string id)
        {
            if (Hindrance(session) is { } why) return new(false, why);
            if (Figures.Recipe(id) is not { } recipe || Figures.DofusOf(recipe.Makes) is not { } dofus) return new(false, "There is no such recipe.");
            if (recipe.Once && HasMade(session.CharacterId, id)) return new(true, $"You already made the {dofus.Name}.");

            var missing = recipe.Needs.Select(n => (n.Item, Count: n.Count - HeldForGift(session, n.Item))).Where(n => n.Count > 0).ToList();
            if (missing.Count > 0) return new(false, $"For the {dofus.Name} you still need " + string.Join(", ", missing.Select(m => $"{m.Count} {NameOf(m.Item)}")) + ".");

            var moves = recipe.Needs.SelectMany(n => BoundFirst(session, n.Item, n.Count)).ToList();
            moves.Add(new(dofus.Item, 1, Forgemagic.Serialize(Made(recipe)), Apart: true));

            var stacks = AscensionShards.Change(session.CharacterId, moves, transaction => !recipe.Once || Put(transaction, session.CharacterId, MadeMark + id, 0));
            if (stacks == null) return new(recipe.Once && HasMade(session.CharacterId, id), "Your bag changed meanwhile. Try again.");
            await AscensionShards.ShowAsync(session, stacks);
            return new(true, $"You made the {dofus.Name}.");
        }

        /// <summary>The effects of what a recipe makes: its first rank's, and its owner's if it is bound.</summary>
        internal static List<Equipment.ItemEffect> Made(ForgeRecipe recipe)
        {
            var gives = Effects(Figures.DofusOf(recipe.Makes)!.Ranks[0]);
            if (recipe.Bound) gives.Add(Bound);
            return gives;
        }

        /// <summary>Whether an item of the bag can go into a recipe: one it asks for, plain or bound to the character.</summary>
        internal static bool IsIngredient(Equipment.Item item)
            => item.Position == Equipment.Bag && Figures.Recipes.Any(r => r.Needs.Any(n => n.Item == item.Template)) && Forgemagic.Serialize(item.Effects) is var effects && (effects == "[]" || effects == BoundOnly);

        /// <summary>What a recipe takes, in words.</summary>
        internal static string Describe(ForgeRecipe recipe) => string.Join(", ", recipe.Needs.Select(n => $"{n.Count} {NameOf(n.Item)}{(n.Count > 1 ? "s" : "")}"));

        // ─── Raising ────────────────────────────────────────────────────────────────────

        /// <summary>The Ascended Dofus a character carries or wears.</summary>
        internal static List<Equipment.Item> Carried(GameSession session)
            => Equipment.All(session).Where(i => Figures.DofusOf(i.Template) != null).OrderBy(i => i.Uid).ToList();

        /// <summary>An item's rank, from 1; 0 for one that reaches none.</summary>
        internal static int RankOf(Equipment.Item item)
            => RankIn((Figures.DofusOf(item.Template)?.Ranks ?? []).Select(Effects).ToList(), item.Effects);

        /// <summary>The highest of these ranks that the effects reach, from 1; 0 for none.</summary>
        internal static int RankIn(IReadOnlyList<List<Equipment.ItemEffect>> ranks, IReadOnlyList<Equipment.ItemEffect> effects)
        {
            for (int rank = ranks.Count; rank > 0; rank--)
                if (ranks[rank - 1].All(e => effects.Where(i => i.Effect == e.Effect).Sum(i => i.Value) >= e.Value)) return rank;
            return 0;
        }

        /// <summary>What raises an item to its next rank; null for one that has the last.</summary>
        internal static IReadOnlyDictionary<string, int>? NextCost(Equipment.Item item)
            => Figures.DofusOf(item.Template) is { } dofus && RankOf(item) is var rank && rank < dofus.Ranks.Count ? dofus.Ranks[rank].Cost : null;

        /// <summary>Raises an Ascended Dofus by one rank for its shards. Always works, whatever the character's level.</summary>
        internal static async Task<ForgeResult> UpgradeAsync(GameSession session, long uid)
        {
            if (Hindrance(session) is { } why) return new(false, why);
            if (Equipment.ByUid(session, uid) is not { } item || Figures.DofusOf(item.Template) is not { } dofus) return new(false, "That is not an Ascended Dofus of yours.");
            int rank = RankOf(item);
            if (rank == dofus.Ranks.Count) return new(false, $"Your {dofus.Name} already has its highest rank.");
            var cost = dofus.Ranks[rank].Cost ?? new Dictionary<string, int>();
            if (item.Quantity != 1) return new(false, "Take one of them apart first.");
            var rarities = AscendiaBalance.Current.AscendedMonsters;
            if (cost.Any(c => AscensionShards.Held(session, rarities.Rarity(c.Key)!.Shard) < c.Value))
                return new(false, $"Rank {rank + 1} of your {dofus.Name} costs {SpellAscension.Describe(cost)} shards.");

            var gives = Effects(dofus.Ranks[rank]);
            gives.AddRange(item.Effects.Where(e => gives.All(g => g.Effect != e.Effect)).ToList());
            if (!await ReplaceAsync(session, item, gives, cost.Select(c => new AscensionShards.Move(rarities.Rarity(c.Key)!.Shard, -c.Value))))
                return new(false, "Your bag changed meanwhile. Try again.");
            return new(true, $"Your {dofus.Name} is now rank {rank + 1}.");
        }

        /// <summary>
        /// Gives an item other effects where it is, worn or not, and takes the price, in one transaction. False, with nothing
        /// changed, when there is not enough to pay or the item is no longer what the session took it for.
        /// </summary>
        internal static async Task<bool> ReplaceAsync(GameSession session, Equipment.Item item, List<Equipment.ItemEffect> gives, IEnumerable<AscensionShards.Move> price)
        {
            string was = Forgemagic.Serialize(item.Effects);
            var stacks = AscensionShards.Change(session.CharacterId, price, transaction =>
            {
                using var command = transaction.Connection!.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "SELECT Effects FROM CharacterItems WHERE CharacterId = $c AND Uid = $uid AND Quantity = 1;";
                command.Parameters.AddWithValue("$c", session.CharacterId);
                command.Parameters.AddWithValue("$uid", item.Uid);
                // Read as the session read it: the same effects can be written in more than one way.
                if (command.ExecuteScalar() is not string kept || Forgemagic.Serialize(Equipment.ParseEffects(kept)) != was) return false;
                command.CommandText = "UPDATE CharacterItems SET Effects = $new WHERE CharacterId = $c AND Uid = $uid;";
                command.Parameters.AddWithValue("$new", Forgemagic.Serialize(gives));
                return command.ExecuteNonQuery() == 1;
            });
            if (stacks == null) return false;

            item.Effects.Clear();
            item.Effects.AddRange(gives);
            await AscensionShards.ShowAsync(session, stacks);
            await session.SendAsync(new ObjectModifiedEvent(InventoryMessages.FromCatalogue.InventoryItem(item, session.State.Language)));
            if (Equipment.IsWorn(item.Position))
            {
                Equipment.RememberWorn(session, item.Uid, item.Position, item.Effects);
                await CharacteristicsMessages.Live.SendAsync(session);
            }
            return true;
        }

        internal static List<Equipment.ItemEffect> Effects(DofusRank rank)
            => rank.Gives.Select(g => new Equipment.ItemEffect(ForgeFigures.Effects[g.Key], g.Value, 0, 0)).ToList();

        private static int Held(GameSession session, int item, string effects)
            => Equipment.All(session).Where(i => i.Template == item && i.Position == Equipment.Bag && Forgemagic.Serialize(i.Effects) == effects).Sum(i => i.Quantity);

        internal static string NameOf(int item) => AscendiaItems.NameOf(item) ?? $"item {item}";

        private static string? Hindrance(GameSession session) => !Enabled ? "The Ascended Forge is off on this server." : AscensionShards.Hindrance(session);

        // ─── What is kept ───────────────────────────────────────────────────────────────

        private static int? Mark(long character, string mark)
        {
            using var db = AscendiaStore.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT Remaining FROM CharacterAscendiaMarks WHERE CharacterId = $c AND Mark = $m;";
            command.Parameters.AddWithValue("$c", character);
            command.Parameters.AddWithValue("$m", mark);
            return command.ExecuteScalar() is long left ? checked((int)left) : null;
        }

        private static bool Put(SqliteTransaction transaction, long character, string mark, int count)
            => Write(transaction, character, mark, count, "INSERT OR IGNORE INTO CharacterAscendiaMarks (CharacterId, Mark, Remaining) VALUES ($c, $m, $n);");

        private static bool Add(SqliteTransaction transaction, long character, string mark, int count)
            => Write(transaction, character, mark, count, "INSERT INTO CharacterAscendiaMarks (CharacterId, Mark, Remaining) VALUES ($c, $m, $n) " +
                "ON CONFLICT (CharacterId, Mark) DO UPDATE SET Remaining = Remaining + excluded.Remaining;");

        private static bool Again(SqliteTransaction transaction, long character, string mark, int seen)
            => Write(transaction, character, mark, seen, "UPDATE CharacterAscendiaMarks SET Remaining = $n + 1 WHERE CharacterId = $c AND Mark = $m AND Remaining = $n;");

        private static bool Spend(SqliteTransaction transaction, long character, string mark)
            => Write(transaction, character, mark, 1, "UPDATE CharacterAscendiaMarks SET Remaining = Remaining - $n WHERE CharacterId = $c AND Mark = $m AND Remaining >= $n;");

        private static bool Write(SqliteTransaction transaction, long character, string mark, int count, string sql)
        {
            using var command = transaction.Connection!.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.Parameters.AddWithValue("$c", character);
            command.Parameters.AddWithValue("$m", mark);
            command.Parameters.AddWithValue("$n", count);
            return command.ExecuteNonQuery() == 1;
        }
    }
}
