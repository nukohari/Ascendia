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
    /// Ascension Shards: what each Ascended Monster defeated gives every winner, and enough of one rarity made
    /// into one of the next.
    /// </summary>
    /// <remarks>
    /// They are ordinary items (<see cref="AscendiaItems"/>), so the bag, the bank, trades and the marketplace treat them as
    /// any resource. A winner's are rolled with the rest of the loot, once per fight, and handed over in one
    /// transaction. The rates of the server do not multiply them. Only plain ones are converted: a shard with an effect
    /// on it, such as being bound to its character, stays as it is.
    /// </remarks>
    public static class AscensionShards
    {
        private static AscendedFigures Figures => AscendiaBalance.Current.AscendedMonsters;

        public static bool Enabled => AscendedMonsters.Enabled && Figures.ShardsForNext > 0;

        /// <summary>One stack of the bag as a transaction left it. None left is a stack that is gone.</summary>
        internal sealed record Stack(long Uid, int Gid, int Quantity, bool IsNew);

        internal static bool IsShard(int item) => Figures.Rarities.Any(r => r.Shard == item && item != 0);

        // ─── The reward ─────────────────────────────────────────────────────────────────

        /// <summary>
        /// One winner's shards: one of its rarity for each Ascended Monster, and more by the chance of the difficulty the fight
        /// was at. Above 100% each whole hundred is a sure one and the rest a chance.
        /// </summary>
        internal static Dictionary<int, int> Roll(FightInstance fight, Func<double> percent)
        {
            var shards = new Dictionary<int, int>();
            if (!Enabled) return shards;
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

        // ─── The conversion ─────────────────────────────────────────────────────────────

        /// <summary>The rarity after this one; null for the last.</summary>
        internal static MonsterRarity? Next(MonsterRarity rarity) => Figures.Rarities.SkipWhile(r => r.Id != rarity.Id).Skip(1).FirstOrDefault();

        /// <summary>How many plain ones of an item are in the bag.</summary>
        internal static int Held(GameSession session, int item)
            => Equipment.All(session).Where(i => i.Template == item && i.Position == Equipment.Bag && i.Effects.Count == 0).Sum(i => i.Quantity);

        /// <summary>
        /// Makes shards into as many of the next rarity, <paramref name="times"/> times over, and says what came of it.
        /// The session's turn must be held.
        /// </summary>
        internal static async Task<string> ConvertAsync(GameSession session, MonsterRarity rarity, int times)
        {
            if (!Enabled) return "Ascension Shards are off on this server.";
            if (Next(rarity) is not { } next) return $"{rarity.Name} shards are the last ones.";
            if (Hindrance(session) is { } why) return why;
            int held = Held(session, rarity.Shard), each = Figures.ShardsForNext;
            times = Math.Min(times, held / each);
            if (times <= 0) return $"It takes {each} {rarity.Name} shards to make one {next.Name} shard. You have {held}.";

            var stacks = Change(session.CharacterId, new Dictionary<int, int> { [rarity.Shard] = -each * times, [next.Shard] = times });
            if (stacks == null) return "Your shards changed meanwhile. Try again.";
            await ShowAsync(session, stacks);
            return $"{each * times} {rarity.Name} shards became {times} {next.Name}.";
        }

        /// <summary>Why a character cannot spend shards just now; null when it can.</summary>
        internal static string? Hindrance(GameSession session)
            => session.State.IsInFight ? "Not during a fight."
             : session.State.Trade != null || session.State.Commission != null || session.State.Workshop != null || session.State.TaxCollectorExchange != null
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
                if (stack.Quantity > 0) Equipment.Add(session, stack.Uid, stack.Gid, stack.Quantity, Equipment.Bag, "[]");
            }
        }

        // ─── The bag ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Adds and takes plain items of a character's bag in one transaction. Null, with nothing changed, when there is not enough to take.
        /// </summary>
        /// <param name="also">What else the transaction writes. When it says no, nothing is changed and the answer is null.</param>
        internal static IReadOnlyList<Stack>? Change(long characterId, IReadOnlyDictionary<int, int> by, Func<SqliteTransaction, bool>? also = null)
        {
            var stacks = new List<Stack>();
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var transaction = db.BeginTransaction(deferred: false);
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            foreach (var (gid, quantity) in by)
            {
                var held = new List<(long Uid, int Quantity)>();
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$gid", gid);
                command.Parameters.AddWithValue("$bag", Equipment.Bag);
                command.CommandText = "SELECT Uid, Quantity FROM CharacterItems WHERE CharacterId = $c AND Gid = $gid AND Position = $bag " +
                                      "AND COALESCE(Effects, '') IN ('', '[]') ORDER BY Uid;";
                using (var reader = command.ExecuteReader())
                    while (reader.Read()) held.Add((reader.GetInt64(0), reader.GetInt32(1)));

                command.Parameters.AddWithValue("$uid", 0L);
                command.Parameters.AddWithValue("$n", 0);
                void Write(string sql, long uid, int left, bool isNew = false)
                {
                    command.CommandText = sql;
                    command.Parameters["$uid"].Value = uid;
                    command.Parameters["$n"].Value = left;
                    if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException($"[Ascendia] Stack {uid} of {characterId} could not be written.");
                    stacks.Add(new Stack(uid, gid, left, isNew));
                }
                const string update = "UPDATE CharacterItems SET Quantity = $n WHERE CharacterId = $c AND Uid = $uid;";

                if (quantity > 0)
                {
                    if (held.Count > 0) Write(update, held[0].Uid, checked(held[0].Quantity + quantity));
                    else Write("INSERT INTO CharacterItems (CharacterId, Uid, Gid, Quantity, Position, Effects) VALUES ($c, $uid, $gid, $n, $bag, '[]');",
                               DatabaseManager.NextItemUid(), quantity, isNew: true);
                    continue;
                }
                int owed = -quantity;
                if (held.Sum(h => (long)h.Quantity) < owed) return null;
                foreach (var stack in held)
                {
                    if (owed == 0) break;
                    int taken = Math.Min(owed, stack.Quantity);
                    owed -= taken;
                    if (taken == stack.Quantity) Write("DELETE FROM CharacterItems WHERE CharacterId = $c AND Uid = $uid;", stack.Uid, 0);
                    else Write(update, stack.Uid, stack.Quantity - taken);
                }
            }
            if (also?.Invoke(transaction) == false) return null;
            transaction.Commit();
            return stacks;
        }
    }
}
