using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// Enough Ascension Shards of one rarity traded for one of the next, with the character of <see cref="AscendiaCharacters"/>
    /// whose line says <c>"trades": "shards"</c>. The window is the game's own for bartering with an NPC (<see cref="NpcBarterHandler"/>).
    /// </summary>
    /// <remarks>
    /// Several rarities can lie on the table at once, each for its next. What is over a whole number of trades is not taken.
    /// </remarks>
    public static class ShardTrade
    {
        /// <summary>What a character's "trades" says.</summary>
        public const string Key = "shards";

        private static AscendedFigures Figures => AscendiaBalance.Current.AscendedMonsters;

        internal static Task OpenAsync(GameSession session, AscendiaCharacter trader) => Counter.Of(Key)!.OpenAsync(session, trader);

        /// <summary>The trade as the window goes about it.</summary>
        internal sealed class Table : Counter
        {
            public override string Key => ShardTrade.Key;

            internal override string? Closed(GameSession session) => AscensionShards.Enabled ? null : "Ascension Shards are off on this server.";

            internal override string Greeting(GameSession session, AscendiaCharacter who) => $"{who.Name} gives 1 Ascension Shard of the next rarity for {Figures.ShardsForNext} of one.";

            internal override string? Refuses(Equipment.Item item) => AscensionShards.IsPlain(item) ? null : "Only Ascension Shards can be traded here.";

            internal override List<(int Item, int Count)> Offer(IReadOnlyList<(Equipment.Item Item, int Quantity)> laid) => ShardTrade.Offer(ByItem(laid));

            internal override Task<string?> MakeAsync(GameSession session, IReadOnlyList<(Equipment.Item Item, int Quantity)> laid) => ShardTrade.MakeAsync(session, ByItem(laid));

            private static Dictionary<int, int> ByItem(IReadOnlyList<(Equipment.Item Item, int Quantity)> laid)
                => laid.GroupBy(l => l.Item.Template).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        }

        /// <summary>What the trader gives for what lies on the table; nothing while there is not enough of any.</summary>
        internal static List<(int Item, int Count)> Offer(IReadOnlyDictionary<int, int> laid)
            => Trades(laid).Select(t => (t.To.Shard, t.Times)).ToList();

        /// <summary>
        /// Makes the trade, all of it or nothing, and says what came of it. Null, with nothing changed, when it cannot be made.
        /// </summary>
        internal static async Task<string?> MakeAsync(GameSession session, IReadOnlyDictionary<int, int> laid)
        {
            var trades = Trades(laid).ToList();
            if (trades.Count == 0 || session.State.IsInFight) return null;
            var by = new Dictionary<int, int>();
            foreach (var (from, to, times) in trades)
            {
                by[from.Shard] = by.GetValueOrDefault(from.Shard) - times * Figures.ShardsForNext;
                by[to.Shard] = by.GetValueOrDefault(to.Shard) + times;
            }
            var stacks = AscensionShards.Change(session.CharacterId, by.Where(b => b.Value != 0).ToDictionary());
            if (stacks == null) return null;
            await AscensionShards.ShowAsync(session, stacks);
            return string.Join("\n", trades.Select(t => $"{t.Times * Figures.ShardsForNext} {t.From.Name} shards became {t.Times} {t.To.Name}."));
        }

        private static IEnumerable<(MonsterRarity From, MonsterRarity To, int Times)> Trades(IReadOnlyDictionary<int, int> laid)
            => !AscensionShards.Enabled ? []
             : from rarity in Figures.Rarities
               let times = laid.GetValueOrDefault(rarity.Shard) / Figures.ShardsForNext
               let next = AscensionShards.Next(rarity)
               where times > 0 && next != null
               select (rarity, next, times);
    }
}
