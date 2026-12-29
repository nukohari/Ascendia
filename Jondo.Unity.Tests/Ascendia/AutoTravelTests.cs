using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia
{
    /// <summary>The server's part of the double click on the world map: the zaaps offered, and the trip without the window.</summary>
    [Collection("MapManager")]
    public sealed class AutoTravelTests
    {
        private const long Character = 8_862_100_051;

        [Fact]
        public Task The_plan_offers_the_zaaps_the_window_would() => InTheWorldAsync(async (zaaps, pipe) =>
        {
            var plan = (await AutoTravel.PlanAsync(pipe.Session))!;
            Assert.Equal((zaaps[0], pipe.Session.State.CellId), (plan.Map, plan.Cell));
            Assert.Contains(zaaps[0], plan.From);
            Assert.DoesNotContain(zaaps[0], plan.To);
            Assert.Contains(zaaps[1], plan.To);
            Assert.Equal(plan.From.Length, plan.Fares.Length);
            Assert.All(plan.Fares, f => Assert.Equal(plan.To.Length, f.Length));
            Assert.Equal(Fare(zaaps[0], zaaps[1]), plan.Fares[Array.IndexOf(plan.From, zaaps[0])][Array.IndexOf(plan.To, zaaps[1])]);

            pipe.Session.State.Kamas = 0;
            plan = (await AutoTravel.PlanAsync(pipe.Session))!;
            Assert.Equal(GameVersion.Compiled.FreeTravel ? 0 : -1, plan.Fares[Array.IndexOf(plan.From, zaaps[0])][Array.IndexOf(plan.To, zaaps[1])]);
        });

        [Fact]
        public Task A_zaap_not_found_yet_can_be_left_by_but_not_arrived_at() => InTheWorldAsync(async (zaaps, pipe) =>
        {
            ServerSettings.Current.RequireZaapDiscovery = true;
            var plan = (await AutoTravel.PlanAsync(pipe.Session))!;
            Assert.Contains(zaaps[0], plan.From);
            Assert.DoesNotContain(zaaps[1], plan.To);
            Assert.False(await AutoTravel.TakeZaapAsync(pipe.Session, zaaps[0], zaaps[1]));
            Assert.Equal((zaaps[0], 10_000L), (pipe.Session.State.MapId, pipe.Session.State.Kamas));
        });

        [Fact]
        public Task The_trip_is_made_and_paid_for_with_no_window() => InTheWorldAsync(async (zaaps, pipe) =>
        {
            Assert.True(await AutoTravel.TakeZaapAsync(pipe.Session, zaaps[0], zaaps[1]));
            Assert.Equal((zaaps[1], 10_000 - Fare(zaaps[0], zaaps[1])), (pipe.Session.State.MapId, pipe.Session.State.Kamas));
            Assert.Contains(pipe.Session.State.CellId, MapManager.WalkableCells[zaaps[1]]);
            var sent = await EventsAsync(pipe);
            Assert.Contains(sent, e => e is MapCurrentEvent { MapId: var map } && map == zaaps[1]);
            Assert.DoesNotContain(sent, e => e is TeleportDestinationsEvent or DialogLeaveEvent);
        });

        [Fact]
        public Task Nobody_leaves_a_fight_nor_a_map_that_is_not_the_zaaps_nor_without_the_kamas() => InTheWorldAsync(async (zaaps, pipe) =>
        {
            var state = pipe.Session.State;
            state.IsInFight = true;
            Assert.Null(await AutoTravel.PlanAsync(pipe.Session));
            Assert.False(await AutoTravel.TakeZaapAsync(pipe.Session, zaaps[0], zaaps[1]));
            state.IsInFight = false;

            Assert.False(await AutoTravel.TakeZaapAsync(pipe.Session, zaaps[1], zaaps[0]));
            Assert.False(await AutoTravel.TakeZaapAsync(pipe.Session, zaaps[0], zaaps[0]));
            // Any map asked for that has no zaap.
            Assert.False(await AutoTravel.TakeZaapAsync(pipe.Session, zaaps[0], WithoutZaap()));
            Assert.Equal((zaaps[0], 10_000L), (state.MapId, state.Kamas));

            state.MapId = WithoutZaap();
            Assert.False(await AutoTravel.TakeZaapAsync(pipe.Session, state.MapId, zaaps[1]));
            Assert.Equal(WithoutZaap(), state.MapId);

            state.MapId = zaaps[0];
            state.Kamas = 0;
            Assert.Equal(GameVersion.Compiled.FreeTravel, await AutoTravel.TakeZaapAsync(pipe.Session, zaaps[0], zaaps[1]));
        });

        private static long Fare(long from, long to) => ZaapTravelHandler.FareOf(ZaapTravelHandler.CostBetween(from, to), GameVersion.Compiled);

        private static long WithoutZaap() => Interactives.Waypoints.Select(w => w.MapId)
            .SelectMany(m => new[] { m + 1, m - 1, m + 256, m - 256 })
            .First(m => MapManager.GetMapInfo(m) != null && Interactives.ZaapElements(m).Count == 0);

        private static async Task<List<GameEvent>> EventsAsync(ClientPipe pipe)
        {
            var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
            var events = new List<GameEvent>();
            while (true)
            {
                var read = Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer);
                if (await Task.WhenAny(read, Task.Delay(300)) != read) return events;
                try { if (codec.Decode(await read).Content is GameEvent e) events.Add(e); }
                catch (Exception) { } // a frame still written in raw letters
            }
        }

        private static async Task InTheWorldAsync(Func<long[], ClientPipe, Task> body)
        {
            MapManager.Initialize();
            Interactives.Initialize();
            // Without the houses' own doors, whatever another test had read before them.
            TeleportManager.Initialize();
            InteractiveRegistry.Initialize();
            using var database = new SqliteConnection(DatabaseManager.WorldConnectionString);
            database.Open();
            ZaapDiscoveries.EnsureTable(database);
            var settings = ServerSettings.Current;
            bool previous = settings.RequireZaapDiscovery;
            try
            {
                settings.RequireZaapDiscovery = false;
                // Two zaaps outside Incarnam and Frigost.
                var zaaps = ZaapDiscoveries.KnownMaps(Character)
                    .Where(m => MapManager.GetMapInfo(m) is { } info && Interactives.AreaOfSubArea(info.SubAreaId) is not (45 or 48) && AscendiaGrounds.Of(m) == null)
                    .Take(2).ToArray();
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, zaaps[0], "AutoTravel");
                using var context = SessionContext.Push(pipe.Session);
                pipe.Session.State.Kamas = 10_000;
                pipe.Session.State.CharacterLevel = 200;
                await body(zaaps, pipe);
            }
            finally
            {
                settings.RequireZaapDiscovery = previous;
                using var delete = database.CreateCommand();
                delete.CommandText = "DELETE FROM CharacterZaapDiscoveries WHERE CharacterId = $character;";
                delete.Parameters.AddWithValue("$character", Character);
                delete.ExecuteNonQuery();
            }
        }
    }
}
