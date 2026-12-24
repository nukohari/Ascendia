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

        internal static async Task OpenAsync(GameSession session, AscendiaCharacter trader)
        {
            if ((AscensionShards.Enabled ? AscensionShards.Hindrance(session) : "Ascension Shards are off on this server.") is { } why)
            {
                await SayAsync(session, why);
                return;
            }
            session.State.Barter = new() { NpcId = trader.Npc, ActorId = trader.ContextId, Shards = true };
            await session.SendAsync(new ExchangeNpcTradeStartedEvent(trader.ContextId));
            await SayAsync(session, $"{trader.Name} gives 1 Ascension Shard of the next rarity for {Figures.ShardsForNext} of one.");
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

        internal static Task SayAsync(GameSession session, string text)
            => session.SendAsync(InfoMessages.Notice(text));

        private static IEnumerable<(MonsterRarity From, MonsterRarity To, int Times)> Trades(IReadOnlyDictionary<int, int> laid)
            => !AscensionShards.Enabled ? []
             : from rarity in Figures.Rarities
               let times = laid.GetValueOrDefault(rarity.Shard) / Figures.ShardsForNext
               let next = AscensionShards.Next(rarity)
               where times > 0 && next != null
               select (rarity, next, times);
    }
}
