using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server;
using Jondo.Unity.Tests.Quests;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>Dungeon keys drop from monsters of the open world, and never in a dungeon.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class KeyDropsTests : IDisposable
{
    private const long Character = 8_900_102_733, Open = 192415750;
    private const int Gobball = 101, GobballKey = 1568;
    // Kwismas and Al Howin: their monsters and their doors come with the season.
    private static readonly int[] Seasonal = [36, 37, 38, 66];

    public KeyDropsTests()
    {
        if (MapManager.GetMapInfo(Open) == null) MapManager.Initialize();
        DungeonManager.Initialize();
        KeyDrops.UseForTests(null);
    }

    public void Dispose() => KeyDrops.UseForTests(null);

    private static KeyDrops.Listing Shipped => KeyDrops.Parse(File.ReadAllText(Paths.ContentFile(KeyDrops.File)));

    [Fact]
    public void Every_dungeon_that_asks_for_a_key_has_monsters_in_the_open_that_drop_it()
    {
        if (MobSpawnManager.RosterOfMap(121373185).Count == 0) MobSpawnManager.InitializeAndSpawnAll();
        var where = new Dictionary<int, HashSet<long>>();
        foreach (long map in MapManager.Maps.Keys.Where(m => !DungeonManager.IsRoom(m)))
            foreach (int monster in MobSpawnManager.GetMobsForMap(map).SelectMany(g => g.Members).Select(m => m.Monster.Id))
                (where.TryGetValue(monster, out var maps) ? maps : where[monster] = []).Add(map);

        var listing = Shipped;
        Assert.Equal(5, listing.Percent);
        var bad = new List<string>();
        foreach (var dungeon in DungeonManager.All.Values.Where(d => d.Required.Count > 0))
        {
            var rows = listing.Keys.Where(r => r.Dungeon == dungeon.Id).ToList();
            if (rows.Count != 1 || dungeon.Required.All(k => k.Item != rows[0].Key)) { bad.Add($"{dungeon.Id} {dungeon.Name}: no key"); continue; }
            var all = rows[0].Monsters.Concat(rows[0].Also ?? []).ToList();
            if (all.Any(DungeonManager.IsBoss)) bad.Add($"{dungeon.Id} {dungeon.Name}: a boss");
            int maps = all.SelectMany(m => where.GetValueOrDefault(m) ?? []).Distinct().Count();
            if (maps < 9 && !Seasonal.Contains(dungeon.Id)) bad.Add($"{dungeon.Id} {dungeon.Name}: on {maps} maps");
        }
        Assert.Empty(bad);
    }

    [Fact]
    public void They_drop_at_their_rate_in_the_open_and_not_at_all_in_a_dungeon()
    {
        KeyDrops.UseForTests(new(5, [new(GobballKey, 1, [Gobball])]));
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        session.BindAccount(Character, 1);
        session.State.CharacterId = Character;
        session.State.CharacterLevel = 200;
        using var scope = SessionContext.Push(session);
        const int fights = 1500, monsters = 4;
        int Keys(long map) => Enumerable.Range(0, fights).Sum(_ => Loot(map, monsters).GetValueOrDefault(GobballKey));

        double expected = GroupPreview.Drops([new(Gobball, 1)], FightHandler.ProspectingOf(session), Open, (_, _) => false)
            .Single(d => d.Item == GobballKey).Percent;
        Assert.InRange(expected, 5, 10);
        Assert.InRange(Keys(Open) * 100.0 / (fights * monsters), expected * 0.75, expected * 1.25);

        long room = DungeonManager.Get(1)!.FirstRoom;
        Assert.Equal(0, Keys(room));
        Assert.DoesNotContain(GroupPreview.Drops([new(Gobball, 1)], 100, room, (_, _) => false), d => d.Item == GobballKey);
    }

    [Fact]
    public void A_line_can_have_its_own_rate_or_none()
    {
        KeyDrops.UseForTests(KeyDrops.Parse("""{ "percent": 5, "keys": [ {"key": 1, "dungeon": 1, "monsters": [7, 8], "also": [9, 7]}, {"key": 2, "dungeon": 2, "monsters": [7], "percent": 12.5}, {"key": 3, "dungeon": 3, "monsters": [7], "percent": 0} ] }"""));
        Assert.Equal([(1, 5.0), (2, 12.5)], KeyDrops.Of(7, Open));
        Assert.Equal([(1, 5.0)], KeyDrops.Of(9, Open));
        Assert.Empty(KeyDrops.Of(10, Open));
    }

    private static Dictionary<int, int> Loot(long map, int monsters)
    {
        var fight = new FightInstance(Character, map, 0);
        fight.AddPlayer(new Fighter { Id = Character, TeamId = 0, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
        for (int i = 1; i <= monsters; i++)
            fight.AddMonster(new Fighter { Id = -i, TeamId = 1, IsMonster = true, MonsterId = Gobball, Level = 10, MaxHP = 1, CurrentHP = 0 });
        return (Dictionary<int, int>)typeof(FightHandler).GetMethod("RollLoot", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [fight, 0, null, null])!;
    }
}
