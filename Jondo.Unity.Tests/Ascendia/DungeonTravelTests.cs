using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Ascendia
{
    /// <summary>The dungeon window: what it lists, and the trip to a dungeon's door.</summary>
    [Collection("MapManager")]
    public sealed class DungeonTravelTests(ITestOutputHelper output)
    {
        private const long Character = 8_862_100_061;
        private const int Court = 1, BlopFields = 11, RoyalBlops = 9003, Jellith = 24, Kwismas = 36;

        [Fact]
        public Task Every_dungeon_with_a_door_is_listed_once_by_level() => InTheWorldAsync(pipe =>
        {
            var all = DungeonTravel.All();
            foreach (var e in all) output.WriteLine($"{e.Level} {e.Name} [{e.X},{e.Y}] {e.Area} / {string.Join(", ", e.Bosses)} -> {DungeonTravel.DoorFor(pipe.Session, e).Said}, "
                + $"keeper {DungeonTravel.KeeperOf(DungeonManager.Get(e.Id)!, e.Map)?.NpcId}, id {e.Id}, portrait {e.Portrait}");
            Assert.Equal(all.Select(e => e.Level).Order(), all.Select(e => e.Level));
            Assert.Equal(all.Count, all.Select(e => e.Id).Distinct().Count());
            var left = DungeonManager.All.Values.Where(d => all.All(e => e.Id != d.Id)).ToList();
            Assert.All(left, d => Assert.True(Expeditions.CatalogueKey(d.Name) != null || DungeonTravel.Current.Hidden.Contains(d.Id) || DungeonTravel.ParentOf(d) != null, $"{d.Id} {d.Name}"));
            Assert.Contains(all, e => e.Id == Court);
            Assert.True(all.Count > 120, $"{all.Count}");
            Assert.All(all, e => Assert.Equal(e.Bosses.Count > 0 || DungeonTravel.Current.Portraits.ContainsKey(e.Id), e.Portrait > 0));
            return Task.CompletedTask;
        });

        [Fact]
        public Task A_boss_chosen_at_the_end_of_a_dungeon_is_on_that_ones_line() => InTheWorldAsync(pipe =>
        {
            var all = DungeonTravel.All();
            Assert.DoesNotContain(all, e => e.Id == RoyalBlops);
            foreach (int parent in new[] { BlopFields, Jellith }) Assert.True(all.Single(e => e.Id == parent).Bosses.Count >= 4);
            return Task.CompletedTask;
        });

        [Fact]
        public Task A_click_lands_beside_the_keeper_of_every_door_and_costs_nothing() => InTheWorldAsync(async pipe =>
        {
            var state = pipe.Session.State;
            long start = state.MapId;
            foreach (var to in DungeonTravel.All())
            {
                state.MapId = start;
                Assert.Equal(("", true), await DungeonTravel.GoAsync(pipe.Session, to.Id));
                Assert.Equal((to.Map, 10_000L), (state.MapId, state.Kamas));
                Assert.True(MapManager.IsCellWalkable(to.Map, state.CellId), $"{to.Id} {to.Name}: cell {state.CellId}");
                var keeper = DungeonTravel.KeeperOf(DungeonManager.Get(to.Id)!, to.Map);
                output.WriteLine($"{to.Id} {to.Name}: {string.Join(' ', (await DungeonTravel.GoAsync(pipe.Session, to.Id)).Said)} open {OpenDungeons.MapOf(to.Id)}");
                Assert.False((await DungeonTravel.GoAsync(pipe.Session, to.Id)).Gone);
                Assert.DoesNotContain(Npcs.OnMap(to.Map), n => n.Cell == state.CellId);
            }
        });

        [Fact]
        public Task A_dungeon_whose_guardian_also_stands_in_the_open_is_reached_there_beside_its_own() => InTheWorldAsync(pipe =>
        {
            var all = DungeonTravel.All();
            Assert.NotEmpty(OpenDungeons.All);
            foreach (var step in OpenDungeons.All)
            {
                var to = all.Single(e => e.Id == step.Dungeon);
                Assert.Equal(step.Map, to.Map);
                var keeper = DungeonTravel.KeeperOf(DungeonManager.Get(step.Dungeon)!, to.Map);
                output.WriteLine($"{step.Dungeon} {to.Name} {step.Npc} {keeper?.NpcId} here {string.Join(',', Npcs.OnMap(to.Map).Select(n => n.NpcId))}");
                Assert.Equal(step.Npc, keeper?.NpcId);
            }
            return Task.CompletedTask;
        });

        [Fact]
        public Task The_window_tells_the_key_the_guardian_and_the_achievements_of_each() => InTheWorldAsync(pipe =>
        {
            Achievements.Load();
            Challenges.Initialize();
            var seen = JsonSerializer.SerializeToElement(DungeonTravel.Window(pipe.Session, ""));
            if (Environment.GetEnvironmentVariable("ASCENDIA_WINDOW_JSON") is { Length: > 0 } file) System.IO.File.WriteAllText(file, seen.ToString());
            var rows = seen.GetProperty("dungeons").EnumerateArray().ToList();
            Assert.All(rows, r => Assert.InRange(r.GetProperty("stars").GetInt32(), 0, 5));
            var court = rows.Single(r => r.GetProperty("id").GetInt32() == Court);
            Assert.Equal(1568, court.GetProperty("key").GetInt32());
            Assert.True(court.GetProperty("percent").GetDouble() > 0);
            Assert.NotEqual("", court.GetProperty("keeper").GetString());
            var achievements = court.GetProperty("achievements").EnumerateArray().ToList();
            Assert.NotEmpty(achievements);
            Assert.All(achievements, a => Assert.False(a.GetProperty("had").GetBoolean()));
            Assert.Equal(achievements.Count, achievements.Select(a => a.GetProperty("id").GetInt32()).Distinct().Count());
            return Task.CompletedTask;
        });

        [Fact]
        public Task Nobody_leaves_a_fight_or_an_exchange_nor_for_a_dungeon_that_is_not_there() => InTheWorldAsync(async pipe =>
        {
            var state = pipe.Session.State;
            long start = state.MapId;
            state.IsInFight = true;
            Assert.False((await DungeonTravel.GoAsync(pipe.Session, Court)).Gone);
            state.IsInFight = false;
            state.SpectatingFightId = 7;
            Assert.False((await DungeonTravel.GoAsync(pipe.Session, Court)).Gone);
            state.SpectatingFightId = 0;
            foreach (int id in new[] { -1, 999_999, RoyalBlops, DungeonManager.All.Values.First(d => Expeditions.CatalogueKey(d.Name) != null).Id })
                Assert.False((await DungeonTravel.GoAsync(pipe.Session, id)).Gone, $"{id}");
            Assert.Equal(start, state.MapId);
        });

        [Theory]
        [InlineData(53, "Lorkos also stands here")]
        [InlineData(Court, null)]
        public Task Who_arrives_is_told_whom_to_talk_to(int id, string? besides) => InTheWorldAsync(async pipe =>
        {
            Assert.True((await DungeonTravel.GoAsync(pipe.Session, id)).Gone);
            string told = "";
            var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
            while (!told.Contains("to go in."))
            {
                byte[] frame = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(10));
                if (codec.Decode(frame).Content is Jondo.Unity.Protocol.Game.TextInformationEvent text) told = string.Join(' ', text.Parameters);
            }
            output.WriteLine(told);
            Assert.Equal(besides != null, told.Contains(besides ?? "also stands here"));
        });

        [Fact]
        public Task The_line_tells_whether_the_door_would_open() => InTheWorldAsync(pipe =>
        {
            var court = DungeonTravel.All().Single(e => e.Id == Court);
            var state = pipe.Session.State;
            Assert.Equal(("You need its key", false), DungeonTravel.DoorFor(pipe.Session, court));
            state.CharacterLevel = 5;
            Assert.Equal(("From level 20", false), DungeonTravel.DoorFor(pipe.Session, court));

            state.CharacterLevel = 200;
            var kwismas = DungeonTravel.All().Single(e => e.Id == Kwismas);
            var (said, _) = DungeonTravel.DoorFor(pipe.Session, kwismas);
            Assert.Equal(!SeasonalEvents.IsOn(SeasonalEvents.Kwismas, DateTime.Now), said == "Only during Kwismas");
            return Task.CompletedTask;
        });

        [Fact]
        public void The_file_names_only_dungeons_and_events_there_are()
        {
            DungeonManager.Initialize();
            var figures = DungeonTravel.Current;
            Assert.All(figures.Hidden.Concat(figures.Names.Keys).Concat(figures.Notes.Keys).Concat(figures.Seasons.SelectMany(s => s.Dungeons)), id => Assert.NotNull(DungeonManager.Get(id)));
            Assert.All(figures.Seasons, s => Assert.True(SeasonalEvents.IsEvent(s.Event)));
        }

        private static async Task InTheWorldAsync(Func<ClientPipe, Task> body)
        {
            MapManager.Initialize();
            Interactives.Initialize();
            DungeonManager.Initialize();
            Npcs.Initialize();
            DungeonDoor.Initialize();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, 191105026, "DungeonTravel");
            using var context = SessionContext.Push(pipe.Session);
            // Off the tutorial island, whose rules are its own.
            pipe.Session.State.MapId = Interactives.Waypoints.First(w => w.Activated && AscendiaGrounds.Of(w.MapId) == null).MapId;
            pipe.Session.State.Kamas = 10_000;
            pipe.Session.State.CharacterLevel = 200;
            await body(pipe);
        }
    }
}
