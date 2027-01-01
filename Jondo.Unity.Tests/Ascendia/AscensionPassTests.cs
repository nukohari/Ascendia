using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The Ascension Pass from a season's file to the bag: what counts and for whom, the resets, the claims, and how a season ends.</summary>
[Collection("MapManager")]
public sealed class AscensionPassTests : IDisposable
{
    private const long Ann = 8_900_001_100, Ben = 8_900_001_200, Cat = 8_900_001_300;
    private const int Potion = 21167, Hat = 9418, Title = 288, Emote = 248;
    private const string Season = "pass-under-test";
    /// <summary>A Wednesday, at noon.</summary>
    private static readonly DateTime Start = new(2027, 3, 3, 12, 0, 0);
    private static long _nextFight = 7_740_000_000;

    private readonly ServerSettings _before = ServerSettings.Current;
    private readonly List<GameSession> _sessions = [];
    private readonly Dictionary<long, List<GameEvent>> _sent = [];
    private DateTime _now = Start;

    public AscensionPassTests()
    {
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = true, DropBonusPercent = 0, RandomLoot = false, GearDrops = false });
        MapManager.Initialize();
        Interactives.Initialize();
        DungeonManager.Initialize();
        Titles.Initialize();
        Cosmetics.Initialize();
        CosmeticCollection.Initialize();
        Emotes.LoadFrom(Ann);
        // A season of the players' own, on a database that was played on, waits for the tests to be over.
        Sql("UPDATE AscendiaSeasons SET State = 'set-aside' WHERE State = 'active';");
        Clean();
        PassSeasons.UseForTests(new PassSeasons.Settings(), () => _now);
        PassSeasons.Testing = false;
    }

    public void Dispose()
    {
        foreach (var session in _sessions) SessionRegistry.Unregister(session);
        Clean();
        Sql("UPDATE AscendiaSeasons SET State = 'active' WHERE State = 'set-aside';");
        AscendiaBoosts.Clock = static () => DateTimeOffset.UtcNow;
        PassSeasons.UseForTests(null);
        ServerSettings.UseForTests(_before);
    }

    private static void Sql(string sql) => PassStore.Within(t => t.Do(sql));
    private static long Count(string sql) => PassStore.Within(t => t.One<long>(sql));

    private static void Clean()
    {
        string accounts = $"({Ann}, {Ben}, {Cat})", characters = $"SELECT Id FROM Characters WHERE AccountId IN {accounts}";
        foreach (string table in new[] { "AscendiaPassAccounts", "AscendiaPassLedger", "AscendiaPassChallenges", "AscendiaPassClaims", "AscendiaPassPremium" })
            Sql($"DELETE FROM {table} WHERE Season LIKE 'pass-under-test%' OR AccountId IN {accounts};");
        foreach (string table in new[] { "AscendiaAccountUnlocks", "AscendiaDungeonRuns", "AscendiaPassTold", "AccountCosmetics" }) Sql($"DELETE FROM {table} WHERE AccountId IN {accounts};");
        foreach (string table in new[] { "CharacterItems", "CharacterTitles", "CharacterEmotes", "CharacterBoosts" }) Sql($"DELETE FROM {table} WHERE CharacterId IN ({characters});");
        Sql($"DELETE FROM Characters WHERE AccountId IN {accounts}; DELETE FROM AscendiaSeasons WHERE Id LIKE 'pass-under-test%'; DELETE FROM AscendiaFeaturedDungeons WHERE Day LIKE '2027-0_-%';");
    }

    // ─── A season and its players ───────────────────────────────────────────────────────

    private static PassChallenge Asks(string type, int goal, string id = "") => new(id.Length > 0 ? id : type, type, $"{type} {{goal}}", goal);

    private static PassSeason Made(Func<PassSeason, PassSeason>? how = null)
    {
        var season = new PassSeason(Season, "Season under test", "", 30, "season_trials", "#4FD1E0", 1000, [10],
            new PassChallenges(2, 100, 200, [Asks("monsters", 4), Asks("fights", 2)]),
            new PassChallenges(1, 500, 500, [Asks("dungeons", 1)]),
            new PassFeatured(250), [.. Enumerable.Range(1, 10).Select(t => new PassTier(t, [new PassReward("kamas", 0, 100 * t)], [new PassReward("cosmetic", 30816 + Math.Min(t, 3))]))], []);
        season = (how?.Invoke(season) ?? season) with { Id = Season };
        PassStore.Within(t => t.Do("INSERT INTO AscendiaSeasons (Id, Definition, CreatedAt) VALUES ($id, $d, $at);", ("$id", Season), ("$d", season.Write()), ("$at", PassStore.Write(Start))));
        PassSeasons.Change(Season, s => s);
        return PassSeasons.Begin(Season, PassSeasons.Now).Season;
    }

    private GameSession Plays(long account, int number = 0, int level = 100)
    {
        long id = account + number;
        Sql($"INSERT OR IGNORE INTO Characters (Id, AccountId, Name, Breed, Sex, Level, Kamas) VALUES ({id}, {account}, 'Pass{id}', 8, 0, {level}, 1000);");
        List<GameEvent> sent = _sent[id] = [];
        var codec = new GameCodec();
        var session = new GameSession(codec, packet => { lock (sent) if (codec.Decode(packet).Content is GameEvent told) sent.Add(told); return Task.CompletedTask; });
        session.BindAccount(account, 1);
        session.State.CharacterId = id;
        session.State.CharacterLevel = level;
        session.State.Experience = ExperienceTable.LevelFloor(level);
        session.State.Kamas = 1000;
        session.State.HasPassWindow = true;
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        _sessions.Add(session);
        return session;
    }

    private static readonly DungeonManager.Dungeon Dungeon = Ready();
    private static DungeonManager.Dungeon Ready() { DungeonManager.Initialize(); return DungeonManager.Get(1)!; }
    private const long Outside = 191105026;

    private static FightInstance Won(long map, IEnumerable<GameSession> people, int monsters = 1, int monster = 31, int difficulty = 0, Action<FightInstance>? how = null)
    {
        var fight = new FightInstance(++_nextFight, 1) { RoleplayMapId = map, WorldDifficulty = AscendiaBalance.Current.Difficulties[difficulty].Id };
        foreach (var session in people) fight.AddPlayer(new Fighter { Id = session.CharacterId, Level = 100, MaxHP = 1000, CurrentHP = 1000 });
        for (int i = 0; i < monsters; i++)
            fight.AddMonster(new Fighter { Id = -1 - i, Level = 100, MaxHP = 100, CurrentHP = 0, IsMonster = true, MonsterId = monster, GradeIndex = 0, XpReward = 1000 });
        how?.Invoke(fight);
        PassTracker.FightEnded(fight);
        return fight;
    }

    private static (long Xp, int Tier) Has(long account) => PassStore.Within(t => t.Standing(Season, account));
    private static List<PassTask> TasksOf(long account, string kind) => PassStore.Within(t => t.Rows(PassBoard.TaskColumns + $"WHERE Season = '{Season}' AND AccountId = {account} AND Kind = '{kind}' ORDER BY Period, Slot;", PassBoard.ReadTask));
    private static void Give(long account, int xp, string source)
    {
        var season = PassSeasons.Current!.Season;
        PassStore.Within(t => t.Award(season, account, source, xp, PassSeasons.Now));
        PassNotices.Changed(account);
    }

    // ─── What counts ────────────────────────────────────────────────────────────────────

    [Fact]
    public void Fights_won_fill_the_challenges_and_pay_each_once_and_the_bonus_for_them_all()
    {
        Made();
        var ann = Plays(Ann);
        Won(Outside, [ann], monsters: 3);
        Assert.Equal((0, 0), Has(Ann));
        Assert.Equal([3, 1], TasksOf(Ann, "daily").OrderByDescending(t => t.Goal).Select(t => t.Progress));
        Won(Outside, [ann], monsters: 3);
        Assert.Equal(400, Has(Ann).Xp);
        Won(Outside, [ann], monsters: 30);
        Assert.Equal(400, Has(Ann).Xp);
        Assert.All(TasksOf(Ann, "daily"), t => Assert.Equal((t.Goal, true), (t.Progress, t.Done)));
        Assert.Equal(["Daily challenge completed", "Daily challenge completed", "All daily challenges completed"], PassNotices.TakeFrom(ann).Where(n => n.Kind == "daily").Select(n => n.Title));
    }

    [Fact]
    public void A_lost_fight_counts_for_nothing()
    {
        Made();
        var ann = Plays(Ann);
        Won(Outside, [ann], 5, how: f => f.Azul.Single().CurrentHP = 0);
        Assert.All(TasksOf(Ann, "daily"), t => Assert.Equal(0, t.Progress));
    }

    [Fact]
    public void Several_characters_of_one_account_count_as_one_and_everybody_in_the_group_gets_it_whole()
    {
        Made(s => s with { Daily = new(1, 100, 0, [Asks("monsters", 50)]) });
        var (ann, twin, ben, cat) = (Plays(Ann), Plays(Ann, 1), Plays(Ben), Plays(Cat));
        Won(Outside, [ann, twin, ben, cat], monsters: 5, how: f => f.Gone.Add(cat.CharacterId));
        Assert.Equal((5, 5), (TasksOf(Ann, "daily").Single().Progress, TasksOf(Ben, "daily").Single().Progress));
        Assert.Empty(TasksOf(Cat, "daily"));
        // And what another character does later goes on from there.
        Won(Outside, [twin], monsters: 2);
        Assert.Equal(7, TasksOf(Ann, "daily").Single().Progress);
    }

    [Fact]
    public void The_experience_multipliers_of_the_characters_do_not_touch_the_Pass_XP()
    {
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = true, ExperienceBonusPercent = 900, DropBonusPercent = 900 });
        Made();
        var ann = Plays(Ann);
        AscendiaBoosts.Add(ann.CharacterId, AscendiaBoosts.Experience, 60);
        long before = ann.State.Experience;
        Won(Outside, [ann], 4);
        Won(Outside, [ann], 4);
        Assert.Equal(400, Has(Ann).Xp);
        Assert.Equal(before, ann.State.Experience);
    }

    [Fact]
    public void A_dungeon_is_done_when_its_boss_falls_and_the_difficulty_asked_for_is_the_least()
    {
        Made(s => s with { Daily = new(0, 0, 0, []), Weekly = new(2, 500, 0, [Asks("dungeons", 2), Asks("bosses", 2) with { Difficulty = AscendiaBalance.Current.Difficulties[2].Id }]), Featured = new(0) });
        var ann = Plays(Ann);
        int boss = Dungeon.Bosses[0];
        int Progress(string type) => TasksOf(Ann, "weekly").Single(t => t.Challenge.Type == type).Progress;
        Won(Dungeon.FirstRoom, [ann]);
        Assert.Equal((0, 0), (Progress("dungeons"), Progress("bosses")));
        Won(Dungeon.LastRoom, [ann], monster: boss, difficulty: 1);
        Assert.Equal((1, 0), (Progress("dungeons"), Progress("bosses")));
        Won(Dungeon.LastRoom, [ann], monster: boss, difficulty: 3);
        Assert.Equal((2, 1), (Progress("dungeons"), Progress("bosses")));
        // The same boss met outside is no dungeon.
        Won(Outside, [ann], monster: boss, difficulty: 3);
        Assert.Equal(1, Progress("bosses"));
    }

    [Fact]
    public void Only_ascended_monsters_are_ascended_monsters()
    {
        Made(s => s with { Daily = new(1, 100, 0, [Asks("ascended", 5)]) });
        var ann = Plays(Ann);
        Won(Outside, [ann], 3, how: f => f.Rojo.First().Ascended = new AscendedState(AscendiaBalance.Current.AscendedMonsters.Rarities[1].Id, 1, 1, []));
        Assert.Equal(1, TasksOf(Ann, "daily").Single().Progress);
    }

    [Fact]
    public void A_dungeon_without_falling_is_its_whole_run()
    {
        Made(s => s with { Daily = new(0, 0, 0, []), Featured = new(0), Weekly = new(1, 500, 0, [Asks("dungeons", 3) with { Unharmed = true }]) });
        var ann = Plays(Ann);
        void Fell(FightInstance f) => f.Muertos.Add(f.Azul.Single());
        int Progress() => TasksOf(Ann, "weekly").Single().Progress;
        Won(Dungeon.FirstRoom, [ann], how: Fell);
        Won(Dungeon.LastRoom, [ann], monster: Dungeon.Bosses[0]);
        Assert.Equal(0, Progress());
        // Won all the same: the next run is another one.
        Won(Dungeon.LastRoom, [ann], monster: Dungeon.Bosses[0]);
        Assert.Equal(1, Progress());
        Won(Dungeon.FirstRoom, [ann], how: Fell);
        Won(Dungeon.FirstRoom, [ann]);
        Won(Dungeon.LastRoom, [ann], monster: Dungeon.Bosses[0]);
        Assert.Equal(2, Progress());
    }

    [Fact]
    public void Each_condition_of_a_challenge_is_kept_to()
    {
        var deed = new PassDeed(PassDeed.Fight, Monsters: 3, Area: 18, Rounds: 4, Players: 2, Dungeon: 7);
        var fights = Asks("fights", 9);
        int Of(PassChallenge c, PassDeed? d = null, string seen = "") => PassBoard.Counts(c, d ?? deed, seen);
        Assert.Equal((1, 0), (Of(fights with { Rounds = 4 }), Of(fights with { Rounds = 3 })));
        Assert.Equal((0, 1), (Of(fights with { Solo = true }), Of(fights with { Solo = true }, deed with { Players = 1 })));
        Assert.Equal((1, 0), (Of(fights with { Players = 2 }), Of(fights with { Players = 3 })));
        Assert.Equal((1, 0), (Of(fights with { Unharmed = true }), Of(fights with { Unharmed = true }, deed with { Fell = true })));
        Assert.Equal((0, 1), (Of(fights with { Bonus = true }), Of(fights with { Bonus = true }, deed with { Bonus = true })));
        Assert.Equal((3, 0), (Of(Asks("monsters", 9) with { Areas = [18] }), Of(Asks("monsters", 9) with { Areas = [45] })));
        var different = Asks("dungeons", 3) with { Different = true };
        Assert.Equal((1, 0), (Of(different, seen: "5,6"), Of(different, seen: "5,7")));
        Assert.Equal((0, 2), (Of(Asks("crafts", 9)), Of(Asks("crafts", 9), new PassDeed(PassDeed.Craft, Count: 2))));
    }

    [Fact]
    public void A_fight_between_players_counts_for_both_sides_and_not_against_ones_own_account()
    {
        Made(s => s with { Daily = new(1, 100, 0, [Asks("pvp", 2)]) });
        PassSeasons.UseForTests(new PassSeasons.Settings(PvpPlayers: 1), () => _now);
        var (ann, twin, ben) = (Plays(Ann), Plays(Ann, 1), Plays(Ben));
        FightInstance Duel(GameSession one, GameSession other, int rounds)
        {
            var fight = new FightInstance(++_nextFight, 1) { RoleplayMapId = Outside, Reglas = FightRules.Desafio };
            fight.AddPlayer(new Fighter { Id = one.CharacterId, Level = 100, MaxHP = 10, CurrentHP = 10 });
            fight.AddOpponent(new Fighter { Id = other.CharacterId, Level = 100, MaxHP = 10, CurrentHP = 0 });
            typeof(FightInstance).GetProperty(nameof(FightInstance.RoundNumber))!.SetValue(fight, rounds);
            PassTracker.FightEnded(fight);
            return fight;
        }
        Duel(ann, twin, 5);
        Duel(ann, ben, 1);
        Assert.Empty(TasksOf(Ann, "daily"));
        Duel(ann, ben, 3);
        Assert.Equal((1, 1), (TasksOf(Ann, "daily").Single().Progress, TasksOf(Ben, "daily").Single().Progress));
    }

    [Fact]
    public void What_an_administrators_powers_win_does_not_count_unless_it_is_being_tested()
    {
        Made();
        var ann = Plays(Ann);
        Won(Outside, [ann], 9, how: f => f.Arranged = true);
        Assert.Empty(TasksOf(Ann, "daily"));
        PassSeasons.Testing = true;
        Won(Outside, [ann], 9, how: f => f.Arranged = true);
        Assert.Equal(100, Has(Ann).Xp);
        PassSeasons.Testing = false;
    }

    [Fact]
    public void Equipment_crafted_counts_and_nothing_else_does()
    {
        Made(s => s with { Daily = new(1, 100, 0, [Asks("crafts", 5)]) });
        var ann = Plays(Ann);
        PassTracker.Crafted(ann, 16, 2);
        PassTracker.Crafted(ann, 12, 2);
        ann.State.ForgeGod = true;
        PassTracker.Crafted(ann, 16, 2);
        Assert.Equal(2, TasksOf(Ann, "daily").Single().Progress);
    }

    // ─── Experience and tiers ───────────────────────────────────────────────────────────

    [Fact]
    public void One_award_can_take_an_account_through_several_tiers_and_is_never_given_twice()
    {
        Made(s => s with { Tiers = [.. s.Tiers.Select(t => t.Tier == 3 ? t with { Xp = 2000 } : t)] });
        Give(Ann, 3999, "one");
        Assert.Equal((3999, 2), Has(Ann));
        Give(Ann, 1, "two");
        Assert.Equal((4000, 3), Has(Ann));
        Give(Ann, 1, "two");
        Assert.Equal((4000, 3), Has(Ann));
        Give(Ann, 500_000, "three");
        Assert.Equal(10, Has(Ann).Tier);
    }

    [Fact]
    public async Task The_same_award_asked_for_at_once_from_everywhere_is_paid_once()
    {
        var season = Made();
        await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => Task.Run(() => PassStore.Within(t => t.Award(season, Ann, "once", 700, _now)))));
        Assert.Equal(700, Has(Ann).Xp);
    }

    // ─── The resets ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_new_day_brings_new_daily_challenges_at_midnight_and_the_old_ones_are_over()
    {
        Made(s => s with { Daily = new(1, 100, 0, [Asks("monsters", 4, "a"), Asks("monsters", 4, "b")]) });
        var ann = Plays(Ann);
        _now = Start.Date.AddHours(23).AddMinutes(59);
        Won(Outside, [ann], 2);
        _now = Start.Date.AddDays(1);
        Won(Outside, [ann], 3);
        var days = TasksOf(Ann, "daily");
        Assert.Equal([(2, false), (3, false)], days.Select(t => (t.Progress, t.Done)));
        // And not the same one two days running.
        Assert.NotEqual(days[0].Challenge.Id, days[1].Challenge.Id);
    }

    [Fact]
    public void A_week_begins_on_Monday_and_the_earlier_ones_stay_open()
    {
        Made();
        var ann = Plays(Ann);
        PassNotices.Look(ann);
        Assert.Equal(["1"], TasksOf(Ann, "weekly").Select(t => t.Period));
        _now = new DateTime(2027, 3, 7, 23, 59, 59);
        PassNotices.Look(ann);
        Assert.Single(TasksOf(Ann, "weekly"));
        PassNotices.TakeFrom(ann);
        _now = new DateTime(2027, 3, 8);
        PassNotices.Look(ann);
        Assert.Equal(["1", "2"], TasksOf(Ann, "weekly").Select(t => t.Period));
        Assert.Contains(PassNotices.TakeFrom(ann), n => n.Title == "New weekly challenges");
        // One dungeon is one of each of the two weeks.
        FeaturedDungeon.Force(DungeonTravel.All().First(e => e.Id != Dungeon.Id).Id, _now);
        Won(Dungeon.LastRoom, [ann], monster: Dungeon.Bosses[0]);
        Assert.All(TasksOf(Ann, "weekly"), t => Assert.True(t.Done));
        Assert.Equal(2000, Has(Ann).Xp);
    }

    [Fact]
    public void Who_comes_late_has_the_challenges_of_every_week_so_far_and_everybody_has_the_same_ones()
    {
        Made(s => s with { Weekly = new(2, 500, 500, [.. Enumerable.Range(1, 9).Select(i => Asks("monsters", 10 * i, $"w{i}"))]) });
        PassNotices.Look(Plays(Ann));
        _now = Start.AddDays(21);
        PassNotices.Look(Plays(Cat));
        PassNotices.Look(_sessions[0]);
        Assert.Equal(["1", "1", "2", "2", "3", "3", "4", "4"], TasksOf(Cat, "weekly").Select(t => t.Period));
        Assert.Equal(TasksOf(Ann, "weekly").Select(t => t.Challenge.Id), TasksOf(Cat, "weekly").Select(t => t.Challenge.Id));
    }

    [Fact]
    public void All_is_as_it_was_after_a_restart()
    {
        Made();
        var ann = Plays(Ann);
        Won(Outside, [ann], 3);
        var before = TasksOf(Ann, "daily");
        PassSeasons.UseForTests(new PassSeasons.Settings(), () => _now);
        PassNotices.EverybodyChanged();
        ann.State.PassSeen = "";
        PassNotices.Look(ann);
        Assert.Equal(before.Select(t => (t.Challenge.Id, t.Progress)), TasksOf(Ann, "daily").Select(t => (t.Challenge.Id, t.Progress)));
        Assert.Equal(Season, PassSeasons.Current!.Id);
    }

    // ─── The featured dungeon ───────────────────────────────────────────────────────────

    [Fact]
    public void The_featured_dungeon_pays_an_account_once_a_day()
    {
        Made(s => s with { Daily = new(0, 0, 0, []), Weekly = new(0, 0, 0, []) });
        var (ann, twin) = (Plays(Ann), Plays(Ann, 1));
        FeaturedDungeon.Force(Dungeon.Id, _now);
        Won(Dungeon.LastRoom, [ann], monster: Dungeon.Bosses[0]);
        Won(Dungeon.LastRoom, [ann, twin], monster: Dungeon.Bosses[0]);
        Won(Dungeon.LastRoom, [twin], monster: Dungeon.Bosses[0]);
        Assert.Equal(250, Has(Ann).Xp);
        _now = _now.AddDays(1);
        FeaturedDungeon.Force(Dungeon.Id, _now);
        Won(Dungeon.LastRoom, [twin], monster: Dungeon.Bosses[0]);
        Assert.Equal(500, Has(Ann).Xp);
    }

    [Fact]
    public void The_featured_dungeon_is_one_most_can_enter_and_not_one_of_the_last_days()
    {
        Made();
        var run = PassSeasons.Current!;
        Plays(Ann, level: 60); Plays(Ben, level: 50); Plays(Cat, level: 200);
        PassStore.Within(t => t.Join(Season, Ann, _now) | t.Join(Season, Ben, _now) | t.Join(Season, Cat, _now));
        var chosen = new List<int>();
        for (int day = 0; day < 10; day++) chosen.Add(PassStore.Within(t => FeaturedDungeon.Of(t, run, Start.AddDays(day)))!.Value);
        Assert.Equal(10, chosen.Distinct().Count());
        Assert.All(chosen, d => Assert.InRange(DungeonTravel.All().Single(e => e.Id == d).Level, 1, 60));
        Assert.Equal(chosen[3], PassStore.Within(t => FeaturedDungeon.Of(t, run, Start.AddDays(3))));
        Assert.Equal((60, 200, 50, int.MaxValue), (FeaturedDungeon.ReachedBy([200, 50, 60], 50), FeaturedDungeon.ReachedBy([200, 50, 60], 1), FeaturedDungeon.ReachedBy([200, 50, 60], 100), FeaturedDungeon.ReachedBy([], 50)));
    }

    // ─── The claims ─────────────────────────────────────────────────────────────────────

    private static PassSeason Gifts(PassSeason s) => s with
    {
        Tiers =
        [
            new(1, [new("kamas", 0, 500), new("item", 303, 10)], [new("cosmetic", 30817)]), new(2, [new("item", Potion, 1, Bound: true)], [new("emote", Emote)]),
            new(3, [new("cosmetic", Hat), new("title", Title)]), new(4, [new("item", 303, 5)], [new("cosmetic", 30818)]), new(5),
        ], Milestones = [5],
    };

    private static long Bag(long character, int item) => Count($"SELECT COALESCE(SUM(Quantity), 0) FROM CharacterItems WHERE CharacterId = {character} AND Gid = {item};");

    [Fact]
    public async Task A_reward_is_claimed_by_hand_once_and_only_when_it_is_earned()
    {
        Made(Gifts);
        var ann = Plays(Ann);
        Give(Ann, 1500, "x");
        Assert.Contains("not yours", await PassRewards.ClaimAsync(ann, Season, 2, "free"));
        Assert.Contains("not yours", await PassRewards.ClaimAsync(ann, Season, 1, "premium"));
        Assert.Contains("500 kamas", await PassRewards.ClaimAsync(ann, Season, 1, "free"));
        Assert.Contains("already", await PassRewards.ClaimAsync(ann, Season, 1, "free"));
        Assert.Equal((1500, 1500, 10), (ann.State.Kamas, Count($"SELECT Kamas FROM Characters WHERE Id = {Ann};"), Bag(Ann, 303)));
        Assert.Contains(_sent[Ann], e => e is KamasUpdateEvent);
        // Not by another character of the account either.
        Assert.Contains("already", await PassRewards.ClaimAsync(Plays(Ann, 1), Season, 1, "free"));
    }

    [Fact]
    public async Task Claims_made_at_once_give_everything_once()
    {
        Made(Gifts);
        Give(Ann, 5000, "x");
        var said = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => (i, me: Plays(Ann, i))).ToList()
            .Select(p => Task.Run(() => p.i % 2 == 0 ? PassRewards.ClaimAllAsync(p.me, Season) : PassRewards.ClaimAsync(p.me, Season, 1 + p.i % 4, "free"))));
        Assert.Equal(4, Count($"SELECT COUNT(*) FROM AscendiaPassClaims WHERE AccountId = {Ann};"));
        Assert.Equal(15, Count($"SELECT SUM(Quantity) FROM CharacterItems WHERE Gid = 303 AND CharacterId BETWEEN {Ann} AND {Ann + 99};"));
        Assert.Equal(12 * 1000 + 500, Count($"SELECT SUM(Kamas) FROM Characters WHERE AccountId = {Ann};"));
        Assert.Equal(1, Count($"SELECT COUNT(*) FROM AccountCosmetics WHERE AccountId = {Ann};"));
        Assert.Contains(said, s => s.StartsWith("You have received"));
    }

    [Fact]
    public async Task Premium_unlocked_late_gives_all_that_was_earned_on_it()
    {
        Made(Gifts);
        var ann = Plays(Ann);
        Give(Ann, 4000, "x");
        Assert.Equal(4, PassRewards.CountWaiting(Ann));
        await PassRewards.ClaimAllAsync(ann, Season);
        Assert.Equal("There is nothing to claim.", await PassRewards.ClaimAllAsync(ann, Season));
        PassAdmin.Premium(1, Ann, Season, true);
        Assert.Equal(3, PassNotices.WaitingFor(Ann));
        await PassRewards.ClaimAllAsync(ann, Season);
        Assert.Equal([Hat, 30817, 30818], CosmeticCollection.Of(Ann).Select(e => e.Gid));
        Assert.Contains(Emote, ann.State.Emotes);
        Assert.Equal(0, PassNotices.WaitingFor(Ann));
        // Taken back, it gives no more, and takes nothing.
        PassAdmin.Premium(1, Ann, Season, false);
        Assert.Equal(3, CosmeticCollection.Of(Ann).Count);
    }

    [Fact]
    public async Task A_full_bag_keeps_the_reward_in_the_pass_and_takes_what_fits()
    {
        Made(s => Gifts(s) with { Tiers = [new(1, [new("item", 303, 100)]), new(2, [new("item", 303, 90_000), new("kamas", 0, 7)]), new(3, [new("kamas", 0, 50)])] , Milestones = [] });
        var ann = Plays(Ann);
        Give(Ann, 3000, "x");
        Assert.Contains("too full", await PassRewards.ClaimAsync(ann, Season, 2, "free"));
        Assert.Equal((1000, 0), (ann.State.Kamas, Bag(Ann, 303)));
        Assert.Contains("Your bag is full", await PassRewards.ClaimAllAsync(ann, Season));
        Assert.Equal((1050, 100, 1), (ann.State.Kamas, Bag(Ann, 303), PassRewards.CountWaiting(Ann)));
    }

    [Fact]
    public async Task Nothing_is_claimed_during_a_fight()
    {
        Made(Gifts);
        var ann = Plays(Ann);
        Give(Ann, 1000, "x");
        ann.State.IsInFight = true;
        Assert.Equal("Not during a fight.", await PassRewards.ClaimAllAsync(ann, Season));
        Assert.Equal(1, PassRewards.CountWaiting(Ann));
    }

    [Fact]
    public async Task Titles_and_emotes_are_the_accounts_and_reach_characters_made_later()
    {
        Made(s => Gifts(s) with { Tiers = [new(1, [new("title", Title), new("emote", Emote)])], Milestones = [] });
        var (ann, twin) = (Plays(Ann), Plays(Ann, 1));
        Assert.False(PassRewards.MayWear(Ann, Title));
        Assert.DoesNotContain(Title, WardrobeStateService.OwnedBy(Ann).Titles);
        await WardrobeHandler.ChooseTitleAsync(ann, new OutfitEquipTitleRequest(Title), 1);
        Assert.NotEqual(Title, ann.State.WardrobeDraftTitle);
        Give(Ann, 1000, "x");
        await PassRewards.ClaimAllAsync(twin, Season);
        Assert.Contains(Title, WardrobeStateService.OwnedBy(Ann).Titles);
        await WardrobeHandler.ChooseTitleAsync(ann, new OutfitEquipTitleRequest(Title), 1);
        Assert.Equal(Title, ann.State.WardrobeDraftTitle);
        Plays(Ann, 2);
        Assert.False(PassRewards.MayWear(Ann + 2, Title));
        PassRewards.GiveTo(Ann, Ann + 2);
        Assert.True(PassRewards.MayWear(Ann + 2, Title));
        Assert.Equal(1, Count($"SELECT COUNT(*) FROM CharacterEmotes WHERE CharacterId = {Ann + 2} AND EmoteId = {Emote};"));
        Assert.False(PassRewards.MayWear(Ben, Title));
        // A title no season gives is everybody's, as it was.
        Assert.True(PassRewards.MayWear(Ben, 1));
    }

    [Fact]
    public async Task A_cosmetic_the_account_has_goes_into_the_bag_instead()
    {
        Made(s => Gifts(s) with { Tiers = [new(1, [new("cosmetic", Hat)])], Milestones = [] });
        Assert.NotNull(CosmeticCollection.Add(Ann, Hat, ""));
        Give(Ann, 1000, "x");
        await PassRewards.ClaimAllAsync(Plays(Ann), Season);
        Assert.Equal((1, 1), (CosmeticCollection.Of(Ann).Count, Bag(Ann, Hat)));
        Assert.True(ItemBinding.BlocksTransfer(Equipment.All(_sessions[0]).Single(i => i.Template == Hat).Effects, DateTimeOffset.UtcNow));
    }

    // ─── From one season to the next ────────────────────────────────────────────────────

    [Fact]
    public async Task A_season_that_ends_gives_no_more_and_keeps_what_was_earned_for_ever()
    {
        Made(Gifts);
        var ann = Plays(Ann);
        PassNotices.Look(ann);
        Give(Ann, 1000, "x");
        PassSeasons.Create(Season + "-two", Season);
        PassSeasons.Begin(Season + "-two", new DateTime(2027, 4, 2));
        _now = new DateTime(2027, 4, 1, 23, 59, 58);
        Assert.Equal(Season, PassSeasons.Current!.Id);
        _now = new DateTime(2027, 4, 2);
        Assert.Equal(Season + "-two", PassSeasons.Current!.Id);
        PassNotices.TakeFrom(ann);
        Won(Outside, [ann], 9);
        PassNotices.Look(ann);
        var news = PassNotices.TakeFrom(ann).Select(n => n.Title).ToList();
        Assert.Contains("Season under test has ended", news);
        Assert.Contains("1 reward to claim", news);
        Assert.Equal((1000, 1), Has(Ann));
        Assert.Equal(100, PassStore.Within(t => t.Standing(Season + "-two", Ann)).Xp);
        _now = _now.AddDays(400);
        Assert.Contains("500 kamas", await PassRewards.ClaimAllAsync(ann, Season));
        Assert.Equal(("completed", 1), (PassSeasons.List().Single(r => r.Id == Season).State, Count($"SELECT COUNT(*) FROM AscendiaPassClaims WHERE Season = '{Season}';")));
    }

    [Fact]
    public void A_server_that_never_had_a_season_begins_the_first_and_only_one_is_ever_on()
    {
        Made();
        PassSeasons.Create(Season + "-two", Season);
        Assert.Throws<InvalidDataException>(() => PassSeasons.Begin(Season + "-two", _now));
        PassSeasons.End();
        Assert.Null(PassSeasons.Current);
        Assert.Throws<InvalidDataException>(() => PassSeasons.Begin(Season, _now));
        PassSeasons.Begin(Season + "-two", _now);
        Assert.Equal(Season + "-two", PassSeasons.Current!.Id);
    }

    [Fact]
    public void A_season_changed_while_it_is_on_takes_nothing_from_anybody()
    {
        Made();
        Give(Ann, 3000, "x");
        PassSeasons.Change(Season, s => s with { TierXp = 2000 });
        Assert.Equal((3000, 3), Has(Ann));
        PassSeasons.Change(Season, s => s with { TierXp = 500 });
        Assert.Equal((3000, 6), Has(Ann));
        Assert.Throws<InvalidDataException>(() => PassSeasons.Change(Season, s => s with { Tiers = s.Tiers[..5], Milestones = [] }));
    }

    // ─── The files ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_seasons_of_the_content_folder_make_sense_and_the_test_season_is_what_was_asked_for()
    {
        foreach (string file in Directory.GetFiles(Paths.ContentFile(PassSeason.Folder), "*.json")) PassSeason.FromFile(Path.GetFileNameWithoutExtension(file));
        var season = PassSeason.FromFile("test-season");
        Assert.Equal((60, 50, 1000), (season.Days, season.Tiers.Count, season.TierXp));
        Assert.Equal((5, 100, 200, 3, 500, 500, 250), (season.Daily.Count, season.Daily.Xp, season.Daily.Bonus, season.Weekly.Count, season.Weekly.Xp, season.Weekly.Bonus, season.Featured.Xp));
        Assert.Equal([10, 20, 30, 40, 50], season.Milestones);
        Assert.All(season.Tiers, t => Assert.NotEmpty(t.Free!));
        var free = season.Tiers.SelectMany(t => t.Free!).Where(r => r.Type == "item").Select(r => r.Id).ToHashSet();
        Assert.All(new[] { ("experience", 30), ("experience", 60), ("drops", 30), ("drops", 60) }, p => Assert.Contains(free, id => AscendiaBoosts.Of(id) is { } potion && (potion.Kind, potion.Minutes) == p));
        // None of Ascendia's own costumes, which are not given to a season without the owner's word.
        Assert.All(season.Tiers.SelectMany(t => t.Free!.Concat(t.Premium ?? [])).Where(r => r.Type == "cosmetic"), r => Assert.Null(AscendiaItems.NameOf(r.Id)));
        foreach (int level in new[] { 1, 15, 30, 60, 120, 200 })
        {
            var daily = PassBoard.Draw(season.Daily.Pool!, 5, level, [], new Random(level), pvp: false);
            Assert.Equal((5, true, true), (daily.Distinct().Count(), daily.All(c => level >= c.FromLevel), daily.Select(c => c.Type).Distinct().Count() >= (level < 20 ? 3 : 4)));
            Assert.Equal(3, PassBoard.Draw(season.Weekly.Pool!, 3, level, [], new Random(level), pvp: false).Count);
        }
    }

    [Theory]
    [InlineData("""{ "type": "item", "id": 21167 }"""), InlineData("""{ "type": "kamas", "count": 10 }""")]
    public void The_premium_track_takes_nothing_that_helps_to_play(string reward)
    {
        var season = PassSeason.FromFile("test-season");
        var root = JsonNode.Parse(season.Write())!;
        root["tiers"]![0]!["premium"] = new JsonArray(JsonNode.Parse(reward));
        Assert.Contains("premium track", Assert.Throws<InvalidDataException>(() => PassSeason.Parse(root.ToJsonString())).Message);
    }

    // ─── The window and the commands ────────────────────────────────────────────────────

    [Fact]
    public async Task The_window_says_what_each_reward_is_at()
    {
        Made(Gifts);
        var ann = Plays(Ann);
        Give(Ann, 2500, "x");
        await PassRewards.ClaimAsync(ann, Season, 1, "free");
        var window = JsonSerializer.SerializeToNode(PassWindow.Of(ann))!;
        Assert.Equal((2, 500, 1000, 1), ((int)window["tier"]!, (int)window["into"]!, (int)window["need"]!, (int)window["waiting"]!));
        string States(string track) => string.Join(" ", window["tiers"]!.AsArray().Select(t => (string)t![track + "State"]!));
        Assert.Equal(("claimed open locked locked none", "premium premium none premium none"), (States("free"), States("premium")));
        Assert.Equal(12 * 3600, (int)window["daily"]!["resetIn"]!);
        Assert.Equal(4 * 86400 + 12 * 3600, (int)window["weekly"]!["resetIn"]!);
        Assert.NotNull(window["featured"]!["name"]);
        PassAdmin.Premium(1, Ann, Season, true);
        window = JsonSerializer.SerializeToNode(PassWindow.Of(ann))!;
        Assert.Equal("open open none locked none", States("premium"));
    }

    [Fact]
    public void An_administrator_configures_a_season_with_words()
    {
        Made();
        string Run(string line) => PassAdmin.Run(1, 0, line)!;
        Assert.Contains("1,500", Run($".season set {Season} tierXp 1500"));
        Assert.Contains("Free: 5,000 kamas, 10 x", Run($".season tier {Season} 2 free kamas 5000, item 303 10"));
        Assert.Contains("premium track", Run($".season tier {Season} 2 premium item 303 10"));
        Assert.Contains("3 challenges", Run($$""".season challenge {{Season}} daily add { "id": "more", "type": "fights", "text": "Win {goal} fights", "goal": 9 }"""));
        Assert.Contains("2 challenges", Run($".season challenge {Season} daily remove more"));
        Run($".season set {Season} daily.count 1");
        Assert.Equal((1, 1500), (PassSeasons.Current!.Season.Daily.Count, PassSeasons.Current!.Season.TierXp));
        Plays(Ann);
        Assert.Contains("tier 2", Run($".pass xp #{Ann} 3000"));
        Run($".pass premium grant #{Ann}");
        Assert.Contains("premium yes", Run($".pass inspect #{Ann}"));
        Assert.Contains("testing on", Run(".pass clock +1d"));
        Run(".pass testing on");
        Assert.Contains("2027-03-04", Run(".pass clock +1d"));
        Assert.Contains("There is no season", Run(".season show nothing"));
        Assert.Null(PassAdmin.Run(1, 0, ".kick somebody"));
    }

    // ─── The potions ────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_potion_doubles_what_a_fight_gives_for_its_time_and_another_adds_to_it()
    {
        var clock = DateTimeOffset.UtcNow;
        AscendiaBoosts.Clock = () => clock;
        var ann = Plays(Ann);
        long Xp()
        {
            var fight = new FightInstance(++_nextFight, 1) { RoleplayMapId = Outside };
            fight.AddPlayer(new Fighter { Id = Ann, Level = 100, MaxHP = 1000, CurrentHP = 1000 });
            for (int i = 0; i < 4; i++) fight.AddMonster(new Fighter { Id = -1 - i, Level = 100, MaxHP = 100, CurrentHP = 0, IsMonster = true, MonsterId = 31, XpReward = 1000 });
            FightHandler.PlanRewards(fight);
            return FightHandler.RewardOf(fight, Ann)!.Xp;
        }
        long plain = Xp();
        Assert.True(plain > 0);
        var stack = AscensionShards.Change(Ann, new Dictionary<int, int> { [Potion] = 2 })!.Single();
        await AscensionShards.ShowAsync(ann, [stack]);
        await ItemUseHandler.UseAsync(ann, new ObjectUseRequest((int)stack.Uid));
        Assert.Equal((1, 1800), (Bag(Ann, Potion), AscendiaBoosts.On(Ann).Single().Left));
        Assert.InRange(Xp(), 2 * plain - 1, 2 * plain + 1);
        await ItemUseHandler.UseAsync(ann, new ObjectUseRequest((int)stack.Uid));
        Assert.Equal((0, 3600), (Bag(Ann, Potion), AscendiaBoosts.On(Ann).Single().Left));
        clock = clock.AddSeconds(3599);
        Assert.Equal((100, 0), (AscendiaBoosts.PercentOf(Ann, AscendiaBoosts.Experience), AscendiaBoosts.PercentOf(Ann, AscendiaBoosts.Drops)));
        clock = clock.AddSeconds(1);
        Assert.Equal(plain, Xp());
    }
}
