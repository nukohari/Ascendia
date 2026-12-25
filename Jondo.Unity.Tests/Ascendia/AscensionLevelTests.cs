using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The levels past 200: who gives experience for them, and what they cost.</summary>
[Collection("server rates")]
public sealed class AscensionLevelTests : IDisposable
{
    private static long _next = 7_800_000_000;
    private readonly ServerSettings _before = ServerSettings.Current;
    private readonly GameSession _session = new(new GameCodec(), _ => Task.CompletedTask);

    public AscensionLevelTests() => ServerSettings.UseForTests(new ServerSettings { AscensionLevels = true });

    public void Dispose()
    {
        SessionRegistry.Unregister(_session);
        ServerSettings.UseForTests(_before);
    }

    private static long Start => ExperienceTable.LevelFloor(200);

    /// <summary>What a won fight at a difficulty pays a character with this experience.</summary>
    private long Paid(string difficulty, long experience, int monster = 10_000)
    {
        long id = ++_next;
        SessionRegistry.Unregister(_session);
        if (!_session.IsAuthenticated) _session.BindAccount(id, 290);
        _session.State.CharacterId = id;
        _session.State.Experience = experience;
        _session.State.CharacterLevel = ExperienceTable.LevelForXp(experience);
        if (!_session.IsInWorld) _session.EnterWorld();
        Assert.True(SessionRegistry.Register(_session));
        var fight = new FightInstance(id, 1) { WorldDifficulty = difficulty };
        fight.AddPlayer(new Fighter { Id = id, Level = 200, MaxHP = 100, CurrentHP = 100 });
        fight.AddMonster(new Fighter { Id = -1, Level = 200, MaxHP = 100, CurrentHP = 0, IsMonster = true, XpReward = monster });
        FightHandler.PlanRewards(fight);
        return FightHandler.RewardOf(fight, id).Xp;
    }

    [Fact]
    public void Normal_gives_no_ascension_experience_and_every_other_difficulty_does()
    {
        Assert.Equal(0, Paid("normal", Start));
        Assert.Equal(0, Paid("normal", ExperienceTable.LevelFloor(250)));
        foreach (var difficulty in AscendiaBalance.Current.Difficulties.Skip(1))
        {
            Assert.True(Paid(difficulty.Id, Start) > 0, difficulty.Name);
            Assert.True(Paid(difficulty.Id, ExperienceTable.LevelFloor(1000)) > 0, difficulty.Name);
        }
    }

    [Fact]
    public void On_Normal_a_character_reaches_level_200_and_stops_there()
    {
        Assert.Equal(5, Paid("normal", Start - 5));
        Assert.True(Paid("awakened", Start - 5) > 5);
        Assert.True(Paid("normal", ExperienceTable.LevelFloor(150)) > 5);
    }

    [Fact]
    public async Task Rewards_outside_fights_end_at_level_200_too()
    {
        _session.State.CharacterLevel = 199;
        _session.State.Experience = Start - 5;
        using var context = SessionContext.Push(_session);
        Assert.True(await CharacterRewards.GiveExperienceAsync(null!, 1000));
        Assert.Equal((200, Start), (_session.State.CharacterLevel, _session.State.Experience));
        Assert.False(await CharacterRewards.GiveExperienceAsync(null!, 1000));
        Assert.Equal(Start, _session.State.Experience);
    }

    [Fact]
    public void Without_the_setting_nothing_changes()
    {
        ServerSettings.UseForTests(new ServerSettings());
        Assert.True(Paid("normal", Start) > 0);
    }

    private static SortedDictionary<int, long> Table() => new() { [199] = 900, [200] = 1000, [201] = 1500, [202] = 2500, [203] = 4000 };

    [Fact]
    public void The_curve_is_the_game_s_until_one_is_configured()
    {
        Assert.Equal([900, 1000, 1500, 2500, 4000], Shaped(new(0, 0, 0)));
        Assert.Equal([900, 1000, 1500, 2500], Shaped(new(2, 0, 0)));
        Assert.Equal([900, 1000, 1100, 1210, 1331], Shaped(new(0, 100, 10)));
        Assert.Equal([900, 1000, 1100, 1200], Shaped(new(2, 100, 0)));
        // More than a number can hold: the levels end before it.
        Assert.Equal([900, 1000, 1100], Shaped(new(0, 100, 1e19)));

        static IEnumerable<long> Shaped(AscensionCurve curve)
        {
            var table = Table();
            AscensionLevels.Shape(table, 200, curve);
            return table.Values;
        }
    }

    [Fact]
    public void Experience_stops_at_the_last_level()
    {
        long top = ExperienceTable.LevelFloor(ExperienceTable.MaxLevel);
        Assert.Equal(7, AscensionLevels.Admit(top - 7, 1000, ascension: true));
        Assert.Equal(0, AscensionLevels.Admit(top, 1000, ascension: true));
    }

    [Fact]
    public void The_bar_shows_how_much_of_the_next_level_is_done()
    {
        long from = ExperienceTable.LevelFloor(205), to = ExperienceTable.NextLevelFloor(205);
        Assert.Equal(0, AscensionLevels.Progress(150, ExperienceTable.LevelFloor(150)));
        Assert.Equal(0, AscensionLevels.Progress(205, from));
        Assert.Equal(.5, AscensionLevels.Progress(205, from + (to - from) / 2), 3);
        Assert.Equal((7, to - from), AscensionLevels.Towards(205, from + 7));
        Assert.Equal((0, 0), AscensionLevels.Towards(150, ExperienceTable.LevelFloor(150)));
        Assert.Equal(1, AscensionLevels.Progress(ExperienceTable.MaxLevel, ExperienceTable.LevelFloor(ExperienceTable.MaxLevel)));
    }

    [Theory]
    [InlineData(150, "begins at level 200")]
    [InlineData(200, "Ascension level 0: 0 of 50,000,000")]
    [InlineData(205, "Ascension level 5: 0 of")]
    public void The_command_tells_the_level_and_what_is_left(int level, string expected)
        => Assert.Contains(expected, AscensionLevels.Describe(level, ExperienceTable.LevelFloor(level)));

    [Fact]
    public void Negative_figures_are_refused()
        => Assert.Throws<InvalidDataException>(() => AscendiaBalance.Parse(
            File.ReadAllText(Jondo.Unity.Launcher.Paths.ContentFile(AscendiaBalance.File)), """{ "ascension": { "growthPercent": -1 } }"""));
}
