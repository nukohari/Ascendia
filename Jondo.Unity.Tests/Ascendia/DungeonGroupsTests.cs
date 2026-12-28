using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>What a dungeon pays more to those who win it together, and what it does not.</summary>
[Collection("MapManager")]
public sealed class DungeonGroupsTests : IDisposable
{
    private const long First = 8_900_000_910;
    private const long Outside = 191105026;
    private static long _nextFight = 7_730_000_000;
    private readonly ServerSettings _before = ServerSettings.Current;
    private readonly List<GameSession> _sessions = [];
    private readonly ITestOutputHelper _output;

    public DungeonGroupsTests(ITestOutputHelper output)
    {
        _output = output;
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = false, DropBonusPercent = 0, RandomLoot = false, GearDrops = false });
        DungeonManager.Initialize();
    }

    public void Dispose()
    {
        ServerSettings.UseForTests(_before);
        AscendiaBalance.UseForTests(null);
        foreach (var session in _sessions) SessionRegistry.Unregister(session);
    }

    private static long Room => DungeonManager.Get(1)!.FirstRoom;

    /// <param name="accounts">The account of each character on the winning side.</param>
    private FightInstance Won(long map, int monsters, params long[] accounts)
    {
        foreach (var session in _sessions) SessionRegistry.Unregister(session);
        _sessions.Clear();
        var fight = new FightInstance(++_nextFight, 1) { RoleplayMapId = map };
        for (int i = 0; i < accounts.Length; i++)
        {
            var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
            session.BindAccount(accounts[i], 1);
            session.State.CharacterId = First + i;
            session.State.CharacterLevel = 100;
            session.State.Experience = ExperienceTable.LevelFloor(100);
            session.EnterWorld();
            Assert.True(SessionRegistry.Register(session));
            _sessions.Add(session);
            fight.AddPlayer(new Fighter { Id = First + i, Level = 100, MaxHP = 1000, CurrentHP = 1000 });
        }
        for (int i = 0; i < monsters; i++)
            fight.AddMonster(new Fighter { Id = -1 - i, Level = 100, MaxHP = 100, CurrentHP = 0, IsMonster = true, MonsterId = 31, GradeIndex = 0, XpReward = 1000 });
        return fight;
    }

    private static FightHandler.Reward Paid(FightInstance fight)
    {
        FightHandler.PlanRewards(fight);
        return FightHandler.RewardOf(fight, First)!;
    }

    private static void Off() => AscendiaBalance.UseForTests(AscendiaBalance.Parse(File.ReadAllText(Paths.ContentFile(AscendiaBalance.File)), """{ "dungeonGroups": [] }"""));

    [Theory]
    [InlineData(1, "Solo", 0), InlineData(2, "Duo", 25), InlineData(3, "Team", 50), InlineData(8, "Team", 50)]
    public void A_dungeon_pays_more_experience_the_more_win_it(int players, string name, int percent)
    {
        long[] accounts = [.. Enumerable.Range(0, players).Select(i => First + i)];
        int monsters = Math.Clamp(players, 4, 8);
        var with = Paid(Won(Room, monsters, accounts));
        Assert.Equal((name, percent, percent), (with.Group.Name, with.Group.Experience, with.Group.Drops));
        Off();
        var without = Paid(Won(Room, monsters, accounts));
        _output.WriteLine($"{players} players, {monsters} monsters: {without.Xp} -> {with.Xp} each");
        Assert.True(without.Xp > 0);
        Assert.InRange(with.Xp, without.Xp * (100 + percent) / 100 - 1, without.Xp * (100 + percent) / 100 + 1);
        Assert.Equal(without.Kamas, with.Kamas);
    }

    [Fact]
    public void Nothing_more_outside_nor_for_who_left_nor_for_ones_own_characters()
    {
        Assert.Equal(0, Paid(Won(Outside, 4, First, First + 1, First + 2)).Group.Experience);
        Assert.Equal("Solo", Paid(Won(Room, 4, First, First, First)).Group.Name);
        Assert.Equal("Duo", Paid(Won(Room, 4, First, First, First + 1)).Group.Name);
        var left = Won(Room, 4, First, First + 1);
        left.Gone.Add(First + 1);
        Assert.Equal("Solo", Paid(left).Group.Name);
    }

    [Fact]
    public void The_chances_of_drops_grow_by_as_much()
    {
        Assert.Equal((0, 40, 25, 75, 110), (DungeonGroups.Raised(0, 0), DungeonGroups.Raised(40, 0), DungeonGroups.Raised(0, 25), DungeonGroups.Raised(40, 25), DungeonGroups.Raised(40, 50)));
        var row = DatabaseManager.GetMonsterDrops(31, 0).First(d => d.PercentDrop is > 5 and < 30 && string.IsNullOrEmpty(d.ReceiverCriterion));
        const int monsters = 6000;
        double team = Paid(Won(Room, monsters, First, First + 1, First + 2)).Loot.GetValueOrDefault(row.ObjectId);
        Off();
        double alone = Paid(Won(Room, monsters, First, First + 1, First + 2)).Loot.GetValueOrDefault(row.ObjectId);
        _output.WriteLine($"item {row.ObjectId}, {row.PercentDrop}%: {alone} -> {team}");
        Assert.InRange(team / alone, 1.3, 1.7);
    }

    [Fact]
    public void The_window_counts_the_players_of_the_party_once_each()
    {
        Won(Room, 1, First, First, First + 1);
        Assert.Equal(1, DungeonGroups.PlayersWith(_sessions[0]));
        var party = Parties.Create(First);
        try
        {
            foreach (long guest in new[] { First + 1, First + 2 })
            {
                Assert.True(Parties.Invite(party, guest, First));
                Assert.True(Parties.Accept(party, guest));
            }
            Assert.Equal(2, DungeonGroups.PlayersWith(_sessions[0]));
        }
        finally { Parties.Dissolve(party); }
    }
}
