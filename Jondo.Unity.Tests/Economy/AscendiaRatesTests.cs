using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;
using JobExperience = Jondo.Unity.Server.Managers.JobExperience;

namespace Jondo.Unity.Tests.Economy;

[CollectionDefinition("server rates", DisableParallelization = true)]
public sealed class ServerRatesCollection;

/// <summary>Ascendia's rates, as ascendia/server_settings.example.json sets them. They run alone: the settings are the whole process's.</summary>
[Collection("server rates")]
public sealed class AscendiaRatesTests : IDisposable
{
    private const long Account = 8_900_000_301;
    private readonly ServerSettings _before = ServerSettings.Current;
    private readonly List<long> _characters = [];

    internal static ServerSettings Ascendia()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        {
            string file = Path.Combine(folder.FullName, "ascendia", "server_settings.example.json");
            if (File.Exists(file)) return ServerSettings.Read(File.ReadAllText(file));
        }
        throw new FileNotFoundException("ascendia/server_settings.example.json");
    }

    public AscendiaRatesTests() => ServerSettings.UseForTests(Ascendia());

    public void Dispose()
    {
        ServerSettings.UseForTests(_before);
        GearDrops.UseForTests(null);
        foreach (long id in _characters) DatabaseManager.DeleteCharacter(id, Account);
        ForgetLevels(Account);
    }

    /// <summary>An account's highest levels outlive its characters, so the next test would still earn with them.</summary>
    internal static void ForgetLevels(long account)
    {
        using var db = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM AscendiaLevelHistory WHERE AccountId = $account;";
        command.Parameters.AddWithValue("$account", account);
        command.ExecuteNonQuery();
    }

    private long Create(string name, int level, long account = Account)
    {
        Wardrobe.Initialize();
        long id = DatabaseManager.CreateCharacter(account, 1, name, 11, 0, 1, [-1, -1, -1, -1, -1], 191105026, level, 0, 0, []);
        Assert.True(id > 0);
        _characters.Add(id);
        return id;
    }

    private static (GameSession Session, Func<IEnumerable<GamePayload>> Sent) Playing(long id, int level)
    {
        var codec = new GameCodec();
        var packets = new List<byte[]>();
        var session = new GameSession(codec, packet => { packets.Add(packet); return Task.CompletedTask; });
        session.BindAccount(id, 1);
        session.State.CharacterId = id;
        session.State.CharacterLevel = level;
        session.State.Experience = ExperienceTable.LevelFloor(level);
        return (session, () => packets.Select(p => codec.Decode(p).Content));
    }

    [Fact]
    public void An_additional_character_earns_five_times_until_it_reaches_the_highest_one()
    {
        long main = Create("Rates-Main", 60), second = Create("Rates-Second", 10), third = Create("Rates-Third", 30);
        Assert.Equal(200, Rate(main, 60));
        Assert.Equal(400, Rate(second, 10));
        Assert.Equal(400, Rate(third, 59));
        Assert.Equal(200, Rate(third, 60));
        Assert.Equal(200, Rate(third, 61));

        static int Rate(long id, int level) => AccountCatchUp.ExperienceBonusPercent(new SessionState { CharacterId = id, CharacterLevel = level });
    }

    [Fact]
    public void The_only_character_of_an_account_earns_three_times()
        => Assert.Equal(200, AccountCatchUp.ExperienceBonusPercent(new SessionState { CharacterId = Create("Rates-Alone", 1), CharacterLevel = 1 }));

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 5)]
    public void A_fight_pays_the_character_s_rate_and_three_times_the_kamas(bool additional, int times)
    {
        long id = Create("Rates-Fighter", 100);
        if (additional) Create("Rates-Veteran", 150);
        var (session, _) = Playing(id, 100);
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        try
        {
            var fight = new FightInstance(id, 1);
            fight.AddPlayer(new Fighter { Id = id, Level = 100, MaxHP = 100, CurrentHP = 100 });
            fight.AddMonster(new Fighter { Id = -1, Level = 100, MaxHP = 100, CurrentHP = 0, IsMonster = true, XpReward = 10000 });
            FightHandler.PlanRewards(fight);
            var reward = FightHandler.RewardOf(fight, id);
            Assert.Equal(times * CombatExperience.WithCharacterBonus(10000, CombatExperience.CharacterBonusPercent), reward.Xp);
            Assert.Equal(3 * (10 + 100 * 5), reward.Kamas);
        }
        finally { SessionRegistry.Unregister(session); }
    }

    [Fact]
    public async Task Reaching_the_highest_character_ends_the_catch_up_and_tells_the_client()
    {
        Create("Rates-Goal", 3);
        long id = Create("Rates-Climber", 1);
        var (session, sent) = Playing(id, 1);
        using var context = SessionContext.Push(session);
        Assert.Equal(425, CombatExperience.ShownBonusPercent(session.State));   // × 1.05 × 5

        await CharacterRewards.GiveExperienceAsync(null!, 200);
        Assert.Equal(1000, session.State.Experience);
        Assert.Equal(3, session.State.CharacterLevel);
        Assert.Equal(315, Assert.Single(sent().OfType<ServerExperienceModifierEvent>()).ExperiencePercentage);   // × 1.05 × 3

        await CharacterRewards.GiveExperienceAsync(null!, 10);
        Assert.Equal(1030, session.State.Experience);
    }

    [Fact]
    public async Task Reward_kamas_are_tripled_and_a_purse_is_not()
    {
        var (session, _) = Playing(Create("Rates-Purse", 1), 1);
        using var context = SessionContext.Push(session);
        session.State.Kamas = 0;
        await CharacterRewards.GiveKamasAsync(null!, 100, serverBonus: true);
        Assert.Equal(300, session.State.Kamas);
        await CharacterRewards.GiveKamasAsync(null!, 100);
        Assert.Equal(400, session.State.Kamas);
    }

    /// <summary>
    /// Every achievement is looked at as a character enters: the ones for profession levels paid a new
    /// character enough experience for level 10 at once.
    /// </summary>
    [Fact]
    public async Task A_new_character_earns_no_achievement_for_the_professions_it_was_given()
    {
        MapManager.Initialize();
        Merkasako.Initialize();
        if (!SkillManager.TryGet(32, out _)) SkillManager.Initialize();
        if (RecipeManager.ForSkill(32).Count == 0) RecipeManager.Initialize();
        if (!JobManager.TryGet(24, out _)) JobManager.Initialize();
        Achievements.Load();
        long id = Create("Rates-Newcomer", 1);
        var (session, sent) = Playing(id, 1);
        using var context = SessionContext.Push(session);
        Assert.True(DatabaseManager.LoadCharacter(id));
        Achievements.LoadFrom(id);
        Assert.NotNull(session.State.Achievements);
        Assert.Equal(200, session.State.JobLevel(28));

        await Achievements.SendListAsync(session);
        await WorkshopHandler.GiveJobExperienceAsync(session, 28, 5000);
        await Achievements.AfterJobLevelAsync(session);
        await Achievements.AfterCraftAsync(session, 0, 1);

        // «Fabricar 1 objeto» is his own doing; 14, 15, 16, 766 and 767 are the professions'.
        Assert.Equal([120], sent().OfType<AchievementFinishedEvent>().Select(e => e.Achievement!.AchievementId));
        Assert.Equal([(120, false)], DatabaseManager.LoadAchievements(id));
        Assert.Equal((1, 0L), (session.State.CharacterLevel, session.State.Experience));
        Assert.Equal(200, session.State.JobLevel(28));
    }

    [Fact]
    public void What_a_character_was_paid_before_stays_his()
    {
        MapManager.Initialize();
        Achievements.Load();
        long id = Create("Rates-Settled", 10);
        DatabaseManager.SaveAchievement(id, 14, claimed: true, level: 1);
        var (session, _) = Playing(id, 10);
        using var context = SessionContext.Push(session);
        Achievements.LoadFrom(id);
        Assert.True(session.State.Achievements!.Has(14));
        Assert.True(session.State.Achievements.WasClaimed(14));
    }

    [Fact]
    public void Every_profession_is_at_its_highest_level_and_the_earned_one_is_kept()
    {
        if (!SkillManager.TryGet(32, out _)) SkillManager.Initialize();
        if (RecipeManager.ForSkill(32).Count == 0) RecipeManager.Initialize();
        if (!JobManager.TryGet(24, out _)) JobManager.Initialize();
        long id = Create("Rates-Artisan", 1);
        DatabaseManager.SaveJobExperience(id, 26, JobExperience.Floor(40));
        var jobs = DatabaseManager.LoadJobExperience(id);
        var expected = ArtisanHandler.Jobs().Where(job => job != WorkshopHandler.BaseJob).Order().ToList();
        Assert.True(expected.Count >= 15);
        Assert.Equal(expected, jobs.Keys.Order());
        Assert.All(jobs.Values, xp => Assert.Equal(JobExperience.MaxLevel, JobExperience.LevelOf(xp)));

        // Nothing was written: without the setting the character has what was earned.
        ServerSettings.UseForTests(new ServerSettings());
        Assert.Equal(new Dictionary<int, long> { [26] = JobExperience.Floor(40) }, DatabaseManager.LoadJobExperience(id));
    }

    [Theory]
    [InlineData(1, 25)]
    [InlineData(20, 25)]
    [InlineData(21, 15)]
    [InlineData(50, 15)]
    [InlineData(51, 10)]
    [InlineData(100, 10)]
    [InlineData(101, 5)]
    [InlineData(150, 5)]
    [InlineData(151, 2)]
    [InlineData(200, 2)]
    public void Each_level_of_gear_has_its_chance(int level, double percent)
    {
        Assert.Equal(percent, GearDrops.ChanceFor(level, ServerSettings.Current));

        GearDrops.UseForTests([new(900_201, level)]);
        const int rolls = 40_000;
        var dice = new Random(level);
        int dropped = Enumerable.Range(0, rolls).Count(_ => GearDrops.Roll(level, ServerSettings.Current, chance => chance, dice) != null);
        Assert.InRange(dropped * 100.0 / rolls, percent * 0.85, percent * 1.15);
    }

    [Fact]
    public void Gear_drops_within_ten_levels_and_from_monsters_past_the_last_level()
    {
        GearDrops.UseForTests([new(1, 89), new(2, 90), new(3, 110), new(4, 111), new(5, 200)]);
        HashSet<int?> At(int level)
        {
            var dice = new Random(5);
            return Enumerable.Range(0, 500).Select(_ => GearDrops.Roll(level, ServerSettings.Current, _ => 100, dice)).ToHashSet();
        }
        Assert.Equal([2, 3], At(100).Order());
        Assert.Equal([5], At(900));
        Assert.Equal([null], At(150));
    }

    [Fact]
    public void The_database_s_gear_covers_every_monster_level_and_nothing_reserved()
    {
        GearDrops.UseForTests(null);
        var pieces = GearDrops.Pieces;
        Assert.InRange(pieces.Count, 3000, 4000);
        for (int level = 1; level <= 200; level++)
            Assert.True(pieces.Count(p => Math.Abs(p.Level - level) <= GearDrops.LevelWindow) >= 20, $"level {level}");
        const int JambosRing = 9031, JivasAmulet = 2155, PointyHat = 629;
        Assert.DoesNotContain(pieces, p => p.Gid is JambosRing or JivasAmulet);
        Assert.Contains(pieces, p => p.Gid == PointyHat);
        // A hat, a dofus, a trophy and a pet; not a cosmetic hat, a tool, a bred mount or a potion.
        Assert.All(new[] { 16, 23, 151, 18 }, type => Assert.True(GearDrops.IsGear(type)));
        Assert.All(new[] { 246, 20, 331, 12 }, type => Assert.False(GearDrops.IsGear(type)));
    }
}
