using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// Ascension Shards: what each Ascended Monster defeated gives every winner. <see cref="ShardTrade"/> makes enough of
    /// one rarity into one of the next.
    /// </summary>
    /// <remarks>
    /// They are ordinary items (<see cref="AscendiaItems"/>), so the bag, the bank, trades and the marketplace treat them as
    /// any resource. A winner's are rolled with the rest of the loot, once per fight, and handed over in one
    /// transaction. The rates of the server do not multiply them. Only plain ones are spent: a shard with an effect
    /// on it, such as being bound to its character, stays as it is.
    /// </remarks>
    public static class AscensionShards
    {
        private static AscendedFigures Figures => AscendiaBalance.Current.AscendedMonsters;

        public static bool Enabled => AscendedMonsters.Enabled && Figures.ShardsForNext > 0;

        /// <summary>One stack of the bag as a transaction left it. None left is a stack that is gone.</summary>
        internal sealed record Stack(long Uid, int Gid, int Quantity, bool IsNew, string Effects = "[]");

        /// <summary>So many of an item with exactly these effects, to add to a bag or, under 0, to take from it.</summary>
        /// <param name="Apart">Whether what is added gets a place of its own, as equipment does, instead of joining what is alike.</param>
        /// <param name="Uid">The stack to take from, whatever is on it; 0 for any with those effects.</param>
        internal sealed record Move(int Gid, int Quantity, string Effects = "[]", bool Apart = false, long Uid = 0);

        internal static bool IsShard(int item) => Figures.Rarities.Any(r => r.Shard == item && item != 0);

        // ─── The reward ─────────────────────────────────────────────────────────────────

        /// <summary>
        /// One winner's shards: one of its rarity for each Ascended Monster, and more by the chance of the difficulty the fight
        /// was at. Above 100% each whole hundred is a sure one and the rest a chance.
        /// </summary>
        internal static Dictionary<int, int> Roll(FightInstance fight, Func<double> percent)
        {
            var shards = new Dictionary<int, int>();
            if (!Enabled || fight.TutorialStep != 0) return shards;
            double chance = WorldDifficulty.Of(fight).ExtraShardChance;
            foreach (var monster in FightHandler.PayingMonsters(fight))
            {
                if (AscendedMonsters.RarityOf(monster) is not { Shard: > 0 } rarity) continue;
                int count = 1 + (int)(chance / 100) + (percent() < chance % 100 ? 1 : 0);
                shards[rarity.Shard] = shards.GetValueOrDefault(rarity.Shard) + count;
            }
            return shards;
        }

        /// <summary>
        /// A winner whose connection was lost, and who has no session to be paid in: the shards go to the bag
        /// that is read when he comes back.
        /// </summary>
        internal static void PayAbsent(FightInstance fight, long characterId, Func<double> percent)
        {
            var shards = Roll(fight, percent);
            if (shards.Count == 0) return;
            if (PayLoot(fight, characterId, shards).Count > 0) Console.WriteLine($"[Ascendia] {characterId} was away when fight {fight.FightId} was won: {shards.Values.Sum()} shard(s) wait in the bag.");
        }

        /// <summary>Puts a winner's shards of a fight into the bag: all of them or none, and once however often it is asked.</summary>
        internal static IReadOnlyList<Stack> Pay(FightInstance fight, long characterId, IReadOnlyDictionary<int, int> shards)
        {
            if (shards.Count == 0 || !fight.ShardsPaid.TryAdd(characterId, 0)) return [];
            try { return Change(characterId, shards.ToDictionary(s => s.Key, s => s.Value)) ?? []; }
            catch
            {
                // Nothing was written: the next try may still pay.
                fight.ShardsPaid.TryRemove(characterId, out _);
                throw;
            }
        }

        /// <summary>The same for the loot of a fight, which goes on without them, and says so, when they could not be written.</summary>
        internal static List<PlayerItem> PayLoot(FightInstance fight, long characterId, IReadOnlyDictionary<int, int> shards)
        {
            try
            {
                return Pay(fight, characterId, shards).Select(s => new PlayerItem { Uid = s.Uid, ItemId = s.Gid, Quantity = s.Quantity, Position = Equipment.Bag, RawEffects = "[]" }).ToList();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Ascendia] {characterId} could NOT be paid {shards.Values.Sum()} shard(s) of fight {fight.FightId}: {ex.Message}");
                return [];
            }
        }

        // ─── What is held ──────────────────────────────────────────────────────────────

        /// <summary>The rarity after this one; null for the last.</summary>
        internal static MonsterRarity? Next(MonsterRarity rarity) => Figures.Rarities.SkipWhile(r => r.Id != rarity.Id).Skip(1).FirstOrDefault();

        /// <summary>Whether it is a plain shard of the bag, which can be spent.</summary>
        internal static bool IsPlain(Equipment.Item item) => IsShard(item.Template) && item.Position == Equipment.Bag && item.Effects.Count == 0;

        /// <summary>How many plain ones of an item are in the bag.</summary>
        internal static int Held(GameSession session, int item)
            => Equipment.All(session).Where(i => i.Template == item && i.Position == Equipment.Bag && i.Effects.Count == 0).Sum(i => i.Quantity);

        /// <summary>Why a character cannot spend shards just now; null when it can.</summary>
        internal static string? Hindrance(GameSession session)
            => session.State.IsInFight ? "Not during a fight."
             : session.State.Trade != null || session.State.Commission != null || session.State.Barter != null || session.State.Workshop != null || session.State.TaxCollectorExchange != null
                ? "Finish your exchange first." : null;

        /// <summary>What a transaction did to the bag, in the session and on the player's screen.</summary>
        internal static async Task ShowAsync(GameSession session, IReadOnlyList<Stack> stacks)
        {
            Remember(session, stacks);
            foreach (var stack in stacks)
                await session.SendAsync(stack.IsNew
                    ? new ObjectAddedEvent(ObjectOrigin.OriginUndefined, InventoryMessages.FromCatalogue.InventoryItem(session.State.EquipmentItems[stack.Uid], session.State.Language))
                    : InventoryMessages.StackRemaining(stack.Uid, stack.Quantity));
            await InventoryMessages.WeighAsync(session);
        }

        /// <summary>What a transaction did to the bag, in the session's two views of it.</summary>
        internal static void Remember(GameSession session, IReadOnlyList<Stack> stacks)
        {
            if (stacks.Count == 0) return;
            session.State.SetInventory(DatabaseManager.LoadInventory(session.CharacterId));
            foreach (var stack in stacks)
            {
                Equipment.Remove(session, stack.Uid, int.MaxValue);
                if (stack.Quantity > 0) Equipment.Add(session, stack.Uid, stack.Gid, stack.Quantity, Equipment.Bag, stack.Effects);
            }
        }

        // ─── The bag ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Adds and takes plain items of a character's bag in one transaction. Null, with nothing changed, when there is not enough to take.
        /// </summary>
        /// <param name="also">What else the transaction writes. When it says no, nothing is changed and the answer is null.</param>
        internal static IReadOnlyList<Stack>? Change(long characterId, IReadOnlyDictionary<int, int> by, Func<SqliteTransaction, bool>? also = null)
            => Change(characterId, by.Select(b => new Move(b.Key, b.Value)), also);

        /// <summary>The same for items that carry something, such as being bound to their character.</summary>
        internal static IReadOnlyList<Stack>? Change(long characterId, IEnumerable<Move> by, Func<SqliteTransaction, bool>? also = null)
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var transaction = db.BeginTransaction(deferred: false);
            if (Change(transaction, characterId, by) is not { } stacks || also?.Invoke(transaction) == false) return null;
            transaction.Commit();
            return stacks;
        }

        /// <summary>The same inside somebody else's transaction, which has to be given up when the answer is null.</summary>
        internal static IReadOnlyList<Stack>? Change(SqliteTransaction transaction, long characterId, IEnumerable<Move> by)
        {
            var stacks = new List<Stack>();
            using var command = transaction.Connection!.CreateCommand();
            command.Transaction = transaction;
            foreach (var (gid, quantity, effects, apart, only) in by)
            {
                var held = new List<(long Uid, int Quantity, string Effects)>();
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$gid", gid);
                command.Parameters.AddWithValue("$bag", Equipment.Bag);
                command.Parameters.AddWithValue("$effects", effects);
                command.Parameters.AddWithValue("$only", only);
                command.CommandText = "SELECT Uid, Quantity, COALESCE(Effects, '[]') FROM CharacterItems WHERE CharacterId = $c AND Gid = $gid AND Position = $bag " +
                                      "AND CASE WHEN $only > 0 THEN Uid = $only ELSE COALESCE(NULLIF(REPLACE(Effects, ' ', ''), ''), '[]') = REPLACE($effects, ' ', '') END ORDER BY Uid;";
                using (var reader = command.ExecuteReader())
                    while (reader.Read()) held.Add((reader.GetInt64(0), reader.GetInt32(1), reader.GetString(2)));

                command.Parameters.AddWithValue("$uid", 0L);
                command.Parameters.AddWithValue("$n", 0);
                void Write(string sql, long uid, int left, string on, bool isNew = false)
                {
                    command.CommandText = sql;
                    command.Parameters["$uid"].Value = uid;
                    command.Parameters["$n"].Value = left;
                    if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException($"[Ascendia] Stack {uid} of {characterId} could not be written.");
                    stacks.Add(new Stack(uid, gid, left, isNew, on));
                }
                const string update = "UPDATE CharacterItems SET Quantity = $n WHERE CharacterId = $c AND Uid = $uid;";

                if (quantity > 0)
                {
                    if (held.Count > 0 && !apart) Write(update, held[0].Uid, checked(held[0].Quantity + quantity), held[0].Effects);
                    else Write("INSERT INTO CharacterItems (CharacterId, Uid, Gid, Quantity, Position, Effects) VALUES ($c, $uid, $gid, $n, $bag, $effects);",
                               DatabaseManager.NextItemUid(), quantity, effects, isNew: true);
                    continue;
                }
                int owed = -quantity;
                if (held.Sum(h => (long)h.Quantity) < owed) return null;
                foreach (var stack in held)
                {
                    if (owed == 0) break;
                    int taken = Math.Min(owed, stack.Quantity);
                    owed -= taken;
                    if (taken == stack.Quantity) Write("DELETE FROM CharacterItems WHERE CharacterId = $c AND Uid = $uid;", stack.Uid, 0, stack.Effects);
                    else Write(update, stack.Uid, stack.Quantity - taken, stack.Effects);
                }
            }
            return stacks;
        }
    }
}
