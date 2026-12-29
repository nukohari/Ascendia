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
    /// What one of <see cref="AscendiaCharacters"/> trades, in the game's own window for bartering with an NPC
    /// (<see cref="NpcBarterHandler"/>). Its line in characters.json says which by its "trades".
    /// </summary>
    public abstract class Counter
    {
        private static readonly IReadOnlyList<Counter> All = [new ShardTrade.Table(), new GearForge.Anvil(), new GearForge.Buyer()];

        /// <summary>The one a character's "trades" names; null for none.</summary>
        public static Counter? Of(string? trades) => trades == null ? null : All.FirstOrDefault(c => c.Key == trades);

        public abstract string Key { get; }

        /// <summary>Why nothing can be traded here just now; null when it can.</summary>
        internal abstract string? Closed(GameSession session);

        /// <summary>What the character says as the window opens.</summary>
        internal abstract string Greeting(GameSession session, AscendiaCharacter who);

        /// <summary>Why something cannot be laid on the table; null when it can.</summary>
        internal abstract string? Refuses(Equipment.Item item);

        /// <summary>What the character gives for what lies there; nothing while it is not enough.</summary>
        internal abstract List<(int Item, int Count)> Offer(IReadOnlyList<(Equipment.Item Item, int Quantity)> laid);

        /// <summary>The effects to show on what is offered, when they are not its template's.</summary>
        internal virtual IReadOnlyList<Equipment.ItemEffect>? Shown(IReadOnlyList<(Equipment.Item Item, int Quantity)> laid) => null;

        /// <summary>Makes the trade, all of it or nothing, and says what came of it. Null, with nothing changed, when it cannot be made.</summary>
        internal abstract Task<string?> MakeAsync(GameSession session, IReadOnlyList<(Equipment.Item Item, int Quantity)> laid);

        internal async Task OpenAsync(GameSession session, AscendiaCharacter who)
        {
            if ((Closed(session) ?? AscensionShards.Hindrance(session)) is { } why)
            {
                await SayAsync(session, why);
                return;
            }
            session.State.Barter = new() { NpcId = who.Npc, ActorId = who.ContextId, Counter = this };
            await session.SendAsync(new ExchangeNpcTradeStartedEvent(who.ContextId));
            await SayAsync(session, Greeting(session, who));
        }

        internal static Task SayAsync(GameSession session, string text) => session.SendAsync(InfoMessages.Notice(text));
    }
}
