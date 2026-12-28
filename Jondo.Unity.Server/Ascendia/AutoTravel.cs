using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The server's part of running somewhere by a double click on the world map. JondoFix chooses the way, as the client is who
    /// knows the roads (AutoTravel.cs and TravelRoute.cs there); from here come the zaaps and their fares, and the trip.
    /// </summary>
    /// <remarks>The zaaps, their fares and who may take them are the zaap window's own: this only spares the player the window.</remarks>
    internal static class AutoTravel
    {
        /// <param name="From">The maps with a zaap to leave by.</param>
        /// <param name="To">The ones the character can arrive at.</param>
        /// <param name="Fares">For each of From, the fare to each of To; -1 for more kamas than the character has.</param>
        internal sealed record Plan(long Map, int Cell, long[] From, long[] To, long[][] Fares);

        /// <summary>Null when the character cannot leave, which it is told.</summary>
        internal static async Task<Plan?> PlanAsync(GameSession me)
        {
            using var scope = SessionContext.Push(me);
            if (await HeldAsync(me)) return null;
            long here = me.State.MapId, kamas = me.State.Kamas;
            long[] from = [.. Interactives.Waypoints.Where(w => w.Activated && ZaapDiscoveries.HasTravelZaap(w.MapId)).Select(w => w.MapId)];
            // The window lists the map it is opened on, known or not: that one is no place to arrive at.
            long[] to = [.. ZaapTravelHandler.Destinations(here).Where(d => d.Kind == 0 && d.MapId != here).Select(d => d.MapId)];
            return new Plan(here, me.State.CellId, from, to, [.. from.Select(f => to.Select(t => Fare(f, t, kamas)).ToArray())]);
        }

        private static long Fare(long from, long to, long kamas)
        {
            long fare = ZaapTravelHandler.FareOf(ZaapTravelHandler.CostBetween(from, to), GameVersion.Compiled);
            return fare <= kamas ? fare : -1;
        }

        /// <summary>From the zaap of the map the character is on, without its window. False when it stayed, which it is told.</summary>
        internal static async Task<bool> TakeZaapAsync(GameSession me, long from, long to)
        {
            using var scope = SessionContext.Push(me);
            if (await HeldAsync(me)) return false;
            // It has moved on since: nothing to say.
            if (me.State.MapId != from || from == to) return false;
            if (Interactives.WaypointOf(from) is not { Activated: true } || !ZaapDiscoveries.HasTravelZaap(from)) return false;
            if (ZaapTravelHandler.Destinations(from).FirstOrDefault(d => d.Kind == 0 && d.MapId == to) is not { } offer)
            {
                await Counter.SayAsync(me, "You do not know that zaap yet.");
                return false;
            }
            if (Fare(from, to, me.State.Kamas) < 0)
            {
                await Counter.SayAsync(me, "You do not have enough kamas for that zaap.");
                return false;
            }
            await ZaapTravelHandler.DiscoverAsync(me, from);
            await ZaapTravelHandler.TravelAsync(me, new TeleportRequest(to), () => { }, offer);
            return me.State.MapId == to;
        }

        private static async Task<bool> HeldAsync(GameSession me)
        {
            string? why = me.State.IsInFight || me.State.FightId != 0 || me.State.SpectatingFightId != 0 ? "You cannot travel during a fight."
                : Jail.HoldNotice(me) ?? AscensionShards.Hindrance(me);
            if (why == null) return false;
            await Counter.SayAsync(me, why);
            return true;
        }
    }
}
