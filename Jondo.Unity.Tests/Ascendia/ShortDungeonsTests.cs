using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Tests.World;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>Every dungeon in four rooms, and nothing a quest needs left behind.</summary>
[Collection("MapManager")]
public sealed class ShortDungeonsTests
{
    public ShortDungeonsTests()
    {
        if (MapManager.GetMapInfo(121373185) == null) MapManager.Initialize();
        DungeonManager.Initialize();
        if (MobSpawnManager.RosterOfMap(121373185).Count == 0) MobSpawnManager.InitializeAndSpawnAll();
    }

    private static IEnumerable<DungeonManager.Dungeon> Shortened => DungeonManager.All.Values.Where(d => d.ShortRun != null);

    /// <summary>The rooms won from the door to the way out, as a player is moved through them.</summary>
    private static List<long> Walk(DungeonManager.Dungeon dungeon)
    {
        var walked = new List<long>();
        for (long at = dungeon.FirstRoom; at != 0 && dungeon.Rooms.Contains(at) && walked.Count < 40;
             at = at == dungeon.LastRoom ? 0 : DungeonHandler.AfterAWinIn(0, at).Map)
            walked.Add(at);
        return walked;
    }

    [Fact]
    public void No_dungeon_is_longer_than_four_rooms_and_the_boss_is_the_last()
    {
        Assert.True(Shortened.Count() > 90);
        foreach (var dungeon in Shortened)
        {
            var walked = Walk(dungeon);
            bool chosen = dungeon.Colours != null || DungeonManager.ChoiceRoom(dungeon) != 0;
            Assert.Equal(dungeon.ShortRun!.Rooms, walked);
            Assert.True(walked.Count == (chosen ? 3 : 4), $"{dungeon.Id} {dungeon.Name}: {walked.Count}");
            Assert.Equal(dungeon.LastRoom, walked[^1]);
            Assert.DoesNotContain(walked, dungeon.EmptyRooms.Contains);
            Assert.All(walked, room => Assert.NotNull(MapManager.GetMapInfo(room)));
        }
        Assert.All(DungeonManager.All.Values.Where(d => d.ShortRun == null),
                   d => Assert.True(ShortDungeons.PathOf(d).Count <= 4, $"{d.Id} {d.Name}"));
    }

    [Fact]
    public void Every_room_of_a_run_has_somebody_to_fight_and_the_grades_rise_to_the_top()
    {
        foreach (var dungeon in Shortened.Where(d => d.Colours == null))
            foreach (long room in dungeon.ShortRun!.Rooms)
                Assert.True(MobSpawnManager.RecomposeDungeonRoom(room)?.Members.Count > 0, $"{dungeon.Id} {dungeon.Name}: {room}");

        var court = DungeonManager.Get(1)!;
        Assert.Equal([(0, 4), (1, 4), (2, 4), (3, 4)], court.ShortRun!.Rooms.Select(r => court.PlaceInRun(court.Rooms.IndexOf(r))));
    }

    /// <summary>A room only one quest objective names, by the client's data or by ours, is on the run or has its detour.</summary>
    [Fact]
    public void Every_room_a_quest_needs_is_still_reached()
    {
        var needed = new List<(long Room, int Quest, string What)>();
        using var client = JsonDocument.Parse(File.ReadAllText(Paths.QuestsJson));
        var questOf = new Dictionary<int, int>();
        foreach (var quest in client.RootElement.GetProperty("quests").EnumerateObject())
            if (quest.Value.TryGetProperty("steps", out var steps))
                foreach (var step in steps.EnumerateArray()) questOf[step.GetInt32()] = int.Parse(quest.Name);
        foreach (var o in client.RootElement.GetProperty("objectives").EnumerateObject())
            if (o.Value.TryGetProperty("map", out var map) && o.Value.TryGetProperty("step", out var step))
                needed.Add((map.GetInt64(), questOf.GetValueOrDefault(step.GetInt32()), $"objective {o.Name}"));

        using var ours = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("quests/objectives.json")));
        foreach (var binding in ours.RootElement.GetProperty("bindings").EnumerateArray())
        {
            int quest = binding.TryGetProperty("quest", out var q) ? q.GetInt32() : 0;
            string what = $"binding of quest {quest}";
            if (binding.TryGetProperty("map", out var map)) needed.Add((map.GetInt64(), quest, what));
            if (binding.TryGetProperty("elements", out var elements))
                foreach (var element in elements.EnumerateArray())
                    if (element.TryGetProperty("map", out var at)) needed.Add((at.GetInt64(), quest, what));
        }

        var lost = from dungeon in Shortened
                   from need in needed
                   where dungeon.ShortRun!.Path.Contains(need.Room) && !dungeon.ShortRun.Holds(need.Room)
                         && !(dungeon.ShortRun.Detours.TryGetValue(need.Room, out int quest) && quest == need.Quest)
                   select $"{dungeon.Id} {dungeon.Name}: room {need.Room}, {need.What}";
        Assert.Empty(lost);

        // And the monsters a quest wants beaten in one room.
        Assert.All(Shortened, d => Assert.All(d.Quarry.Keys.Where(d.ShortRun!.Path.Contains), r => Assert.True(d.ShortRun!.Holds(r), $"{d.Id} {r}")));
    }

    [Fact]
    public void A_detour_is_only_for_the_quest_that_needs_it()
    {
        const long third = 176949248, fourth = 176950272, boss = 176951296;
        var laboratory = DungeonManager.Get(35)!.ShortRun!;
        Assert.Equal(boss, laboratory.After(third));
        Assert.Equal(boss, laboratory.After(third, quest => quest == 1));
        Assert.Equal(fourth, laboratory.After(third, quest => quest == 1861));
        Assert.Equal(boss, laboratory.After(fourth));
        Assert.Equal(0, laboratory.After(boss));
    }

    [Fact]
    public void One_member_with_the_quest_takes_the_whole_team_by_its_room()
    {
        const long third = 176949248, fourth = 176950272, boss = 176951296;
        using var one = new MatchmakingClient(190);
        using var other = new MatchmakingClient(191);
        foreach (var player in new[] { one, other }) player.Session.State.Quests = new QuestLog(new QuestCatalogue(), () => 200, () => third);
        FightInstance Won()
        {
            var fight = new FightInstance(7_800_000_190, third);
            foreach (var player in new[] { one, other }) fight.Azul.Add(new Fighter { Id = player.Id });
            return fight;
        }

        var before = Won();
        Assert.All(new[] { one, other }, p => Assert.Equal(boss, DungeonHandler.AfterAWinIn(p.Id, third, before).Map));

        other.Session.State.Quests!.Restore(1861, 2501, null, finished: false);
        var during = Won();
        Assert.Equal(fourth, DungeonHandler.AfterAWinIn(one.Id, third, during).Map);
        other.Session.State.Quests.Forget(1861);
        // Decided once for the fight: whoever is moved last goes where the first went.
        Assert.Equal(fourth, DungeonHandler.AfterAWinIn(other.Id, third, during).Map);
    }

    [Fact]
    public void A_relic_room_of_the_caverns_leads_on_and_not_back_to_the_lobby()
    {
        var caverns = DungeonManager.Get(60)!;
        Assert.Equal([61998084, 61998338, 61998340, 61868036], caverns.ShortRun!.Rooms);
        Assert.Equal(61998338, DungeonHandler.AfterAWinIn(0, 61998084).Map);
        // Saved before the dungeon was shortened, in the relic room now passed over: it goes on.
        Assert.Equal(61998338, DungeonManager.NextRoom(caverns, 61998082));
    }

    [Fact]
    public void Three_different_puddles_open_the_four_royal_jellies()
    {
        var jellies = DungeonManager.Get(24)!;
        var rule = jellies.Colours!;
        Assert.Contains(rule.All, DungeonPuddles.Choice(rule, new Dictionary<int, int> { [55] = 1, [56] = 1, [57] = 1 }, jellies.RunLength));
        Assert.DoesNotContain(rule.All, DungeonPuddles.Choice(rule, new Dictionary<int, int> { [55] = 2, [56] = 1 }, jellies.RunLength));
    }

    /// <summary>
    /// No kind of monster is met only in the rooms passed over, not even by a player alone, who fights the first four of a room's
    /// eight. One that lives in another part of the world too does not count.
    /// </summary>
    [Fact]
    public void Every_kind_of_monster_is_still_met()
    {
        static HashSet<int> Alone(IEnumerable<long> rooms) => rooms.Select(MobSpawnManager.RecomposeDungeonRoom).OfType<MobSpawnManager.MobGroup>()
            .SelectMany(g => MobSpawnManager.MembersFor(g, 1)).Select(m => m.Monster.Id).ToHashSet();
        var zones = MapManager.Maps.Values.GroupBy(m => m.SubAreaId).ToDictionary(g => g.Key, g => MobSpawnManager.RosterOfMap(g.First().MapId).ToHashSet());
        bool LivesElsewhere(int monster, DungeonManager.Dungeon dungeon)
        {
            var own = dungeon.Rooms.Select(r => MapManager.GetMapInfo(r)!.SubAreaId).ToHashSet();
            return zones.Any(z => !own.Contains(z.Key) && z.Value.Contains(monster));
        }
        var lost = Shortened.Where(d => d.Colours == null)
            .Select(d => (d.Id, d.Name, Gone: Alone(d.ShortRun!.Path).Except(Alone(d.ShortRun.Rooms)).Where(m => !LivesElsewhere(m, d)).ToList()))
            .Where(x => x.Gone.Count > 0).Select(x => $"{x.Id} {x.Name}: {string.Join(",", x.Gone)}");
        Assert.Empty(lost);
    }
}
