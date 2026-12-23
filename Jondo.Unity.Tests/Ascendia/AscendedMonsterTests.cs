using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The Ascended Monsters: how often each rarity appears, that it stays, what it multiplies and what each modifier does.</summary>
[Collection("server rates")]
public sealed class AscendedMonsterTests : IDisposable
{
    private const long Group = -1_999_999_001;
    private static long _nextFight = 7_710_000_000;
    private readonly ServerSettings _before = ServerSettings.Current;
    private const long Me = 8_900_000_700;

    public AscendedMonsterTests()
    {
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = true });
        AscendiaStore.SaveDifficulty(Me, "normal");
    }

    public void Dispose()
    {
        ServerSettings.UseForTests(_before);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = $"DELETE FROM CharacterAscendia WHERE CharacterId = {Me}; DELETE FROM AscendedDefeats WHERE GroupId = {Group};";
        command.ExecuteNonQuery();
        AscendedMonsters.ForgetCache();
    }

    private static AscendedFigures Figures => AscendiaBalance.Current.AscendedMonsters;

    // ─── The draw ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(1, 10, 1, .25, .05, .01), InlineData(49, 10, 1, .25, .05, .01), InlineData(50, 10, 2, .5, .1, .025), InlineData(99, 10, 2, .5, .1, .025)]
    [InlineData(100, 10, 3, 1, .2, .05), InlineData(149, 10, 3, 1, .2, .05), InlineData(150, 10, 4, 1.5, .35, .075), InlineData(199, 10, 4, 1.5, .35, .075)]
    [InlineData(200, 10, 5, 2, .5, .1), InlineData(230, 10, 5, 2, .5, .1)]
    public void Each_rarity_appears_as_often_as_the_design_says(int level, double common, double uncommon, double rare, double epic, double legendary)
    {
        const int draws = 1_000_000;
        var dice = new AscendedMonsters.Dice((ulong)level * 7919);
        var seen = Enumerable.Range(0, draws).Select(_ => AscendedMonsters.Draw(level, dice)?.Rarity.Id ?? "").GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());

        foreach (var (id, percent) in new[] { ("common", common), ("uncommon", uncommon), ("rare", rare), ("epic", epic), ("legendary", legendary),
                                              ("", 100 - common - uncommon - rare - epic - legendary) })
        {
            double p = percent / 100, expected = draws * p, deviation = Math.Sqrt(draws * p * (1 - p));
            Assert.InRange(seen.GetValueOrDefault(id), expected - 5 * deviation, expected + 5 * deviation);
        }
    }

    [Theory]
    [InlineData("common", 1.25, 1.1, 0), InlineData("uncommon", 1.5, 1.2, 1), InlineData("rare", 2, 1.35, 1), InlineData("epic", 3, 1.5, 2), InlineData("legendary", 4, 2, 3)]
    public void Each_rarity_has_the_design_s_strength_and_different_modifiers(string id, double life, double damage, int modifiers)
    {
        var rarity = Figures.Rarity(id)!;
        Assert.Equal((life, damage, modifiers), (rarity.Life, rarity.Damage, rarity.Modifiers));

        var dice = new AscendedMonsters.Dice(5);
        var drawn = Enumerable.Range(0, 400_000).Select(_ => AscendedMonsters.Draw(200, dice)).OfType<Ascended>().Where(a => a.Rarity.Id == id).ToList();
        Assert.NotEmpty(drawn);
        Assert.All(drawn, a => Assert.Equal(modifiers, a.Modifiers.Distinct().Count()));
        if (modifiers > 0) Assert.Equal(7, drawn.SelectMany(a => a.Modifiers).Distinct().Count());
    }

    private static MobSpawnManager.MobGroup Mobs(int count = 200, long id = Group)
    {
        var data = new MobSpawnManager.MonsterData { Id = 31, Look = "{1}", Grades = [new() { Level = 200 }] };
        return new() { MobId = id, Members = Enumerable.Range(0, count).Select(_ => new MobSpawnManager.MobMember { Monster = data, Level = 200 }).ToList() };
    }

    private static List<string> Drawn(MobSpawnManager.MobGroup group)
        => group.Members.Select(m => m.Ascended == null ? "" : $"{m.Ascended.Rarity.Id}:{string.Join(',', m.Ascended.Modifiers.Select(x => x.Id))}").ToList();

    [Fact]
    public void A_group_stays_as_it_was_drawn_until_it_is_defeated_and_through_a_restart()
    {
        var group = Mobs();
        AscendedMonsters.Settle(group, comesBackAfterARestart: true);
        var first = Drawn(group);
        Assert.True(first.Count(d => d.Length > 0) > 1);
        AscendedMonsters.Settle(group, comesBackAfterARestart: true);
        Assert.Equal(first, Drawn(group));

        AscendedMonsters.ForgetCache();
        var restarted = Mobs();
        AscendedMonsters.Settle(restarted, comesBackAfterARestart: true);
        Assert.Equal(first, Drawn(restarted));

        AscendedMonsters.Defeated(Group);
        AscendedMonsters.ForgetCache();
        var next = Mobs();
        AscendedMonsters.Settle(next, comesBackAfterARestart: true);
        Assert.NotEqual(first, Drawn(next));
    }

    [Theory]
    [InlineData(3590)]  // a training bag
    [InlineData(147)]   // the Royal Gobball, a dungeon's boss
    public void Training_bags_and_bosses_are_never_drawn(int monster)
    {
        var data = new MobSpawnManager.MonsterData { Id = monster, Look = "{1}", Grades = [new() { Level = 200 }] };
        var group = new MobSpawnManager.MobGroup { MobId = Group, Members = Enumerable.Range(0, 300).Select(_ => new MobSpawnManager.MobMember { Monster = data, Level = 200 }).ToList() };
        AscendedMonsters.Settle(group, comesBackAfterARestart: false);
        Assert.All(group.Members, m => Assert.Null(m.Ascended));
    }

    [Fact]
    public void A_group_keeps_its_ascended_monsters_whatever_the_size_of_the_party()
    {
        var group = Mobs(8);
        group.Modular = true;
        group.Members[0].Ascended = new(Figures.Rarity("epic")!, []);
        Assert.Equal("epic", MobSpawnManager.MembersFor(group, 1)[0].Ascended?.Rarity.Id);
        Assert.Equal("epic", MobSpawnManager.MembersFor(group, 8)[0].Ascended?.Rarity.Id);
    }

    [Fact]
    public void The_map_draws_each_ascended_monster_larger_and_the_others_as_ever()
    {
        var group = Mobs(3);
        group.Members[0].Ascended = new(Figures.Rarity("legendary")!, []);
        group.Members[1].Ascended = new(Figures.Rarity("common")!, []);
        var actor = MapActorMessages.MonsterGroup(group, hardcore: false);
        Assert.Equal([130], actor.ActorInformation!.Look!.Scales);
        var members = ((RolePlayActorCaseMonsterGroupActor)((ActorInformationCaseRolePlayActor)actor.ActorInformation.ActorCase!).Value.ActorCase!).Value.Identification;
        Assert.Equal([106], members.Underlings[0].Look!.Scales);
        Assert.Empty(members.Underlings[1].Look!.Scales);
    }

    // ─── The fight ──────────────────────────────────────────────────────────────

    private static Fighter Player(int cell = 300) => new()
    {
        Id = Me, Level = 100, MaxHP = 10_000, CurrentHP = 10_000, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, CellId = cell,
    };

    private static Fighter Monster(string rarity, params string[] modifiers) => new()
    {
        Id = -1, Level = 100, MaxHP = 1000, CurrentHP = 1000, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, IsMonster = true, MonsterId = 31, CellId = 301,
        Ascended = rarity.Length == 0 ? null : new(rarity, Figures.Rarity(rarity)!.Life, Figures.Rarity(rarity)!.Damage, modifiers),
    };

    private static FightInstance Fight(string difficulty, params Fighter[] monsters)
    {
        AscendiaStore.SaveDifficulty(Me, difficulty);
        var fight = new FightInstance(++_nextFight, 1);
        fight.AddPlayer(Player());
        fight.Azul[0].CellId = 300;
        for (int i = 0; i < monsters.Length; i++)
        {
            int cell = monsters[i].CellId;
            monsters[i].Id = -1 - i;
            fight.AddMonster(monsters[i]);
            monsters[i].CellId = cell;
        }
        WorldDifficulty.OnFightCreated(fight, Me);
        return fight;
    }

    private static Task Strike(FightInstance fight, Fighter from, Fighter on, int damage)
        => FightHandler.UnGolpeAsync(null, fight, from, 1,
            new SpellEffect { EffectId = 100, DiceNum = damage, DiceSide = damage, TargetMask = "A" }, 0, on, damage, 0, false);

    [Fact]
    public async Task The_rarity_multiplies_with_the_difficulty_once()
    {
        // The design's own example: 1,000 x 5 x 4.
        var fight = Fight("transcendent", Monster("legendary"));
        var (player, monster) = (fight.Azul[0], fight.Rojo[0]);
        Assert.Equal((20_000, 20_000), (monster.MaxHP, monster.CurrentHP));
        WorldDifficulty.ScaleMonsters(fight);
        WorldDifficulty.ScaleArrival(fight, monster);
        Assert.Equal(20_000, monster.MaxHP);

        await Strike(fight, monster, player, 100);
        Assert.Equal(10_000 - 100 * 3 * 2, player.CurrentHP);
        await Strike(fight, player, monster, 100);
        Assert.Equal(19_900, monster.CurrentHP);

        // A share of its own life is of the multiplied life already: 10 % of 20,000 counts as 10 % of 1,000, x3 x2.
        Assert.Equal(600, WorldDifficulty.Blow(monster, player, 2000, WorldDifficulty.BlowFrom.AttackerLife));

        // What it summons has the difficulty and not the rarity.
        var creature = new Fighter { Id = -9, MaxHP = 200, CurrentHP = 200, Invocador = monster.Id };
        WorldDifficulty.InheritFrom(monster, creature);
        Assert.Equal((1000, null), (creature.MaxHP, creature.Ascended));
    }

    [Fact]
    public void Built_for_a_fight_a_monster_brings_its_rarity_and_modifiers()
    {
        var member = Mobs(1).Members[0];
        member.Ascended = new(Figures.Rarity("epic")!, [Figures.Modifier("armored")!, Figures.Modifier("phantom")!]);
        var fighter = FightHandler.BuildMonsterFighter(member, -1, 100);
        Assert.Equal("epic", fighter.Ascended!.Rarity);
        Assert.Equal(["armored", "phantom"], fighter.Ascended.Modifiers);
    }

    [Fact]
    public async Task Berserker_hits_harder_as_it_loses_health()
    {
        var fight = Fight("normal", Monster("common", "berserker"));
        var (player, monster) = (fight.Azul[0], fight.Rojo[0]);
        await Strike(fight, monster, player, 100);
        Assert.Equal(10_000 - 110, player.CurrentHP);
        monster.CurrentHP = monster.MaxHP / 5;
        player.CurrentHP = 10_000;
        await Strike(fight, monster, player, 100);
        Assert.Equal(10_000 - 154, player.CurrentHP);   // 100 x 1.1 x (1 + 50 % of the 80 % it lacks)
    }

    [Fact]
    public async Task Vampiric_heals_a_share_of_its_damage_up_to_its_limit()
    {
        var fight = Fight("normal", Monster("common", "vampiric"));
        var (player, monster) = (fight.Azul[0], fight.Rojo[0]);   // 1,250 life
        monster.CurrentHP = 500;
        await Strike(fight, monster, player, 100);
        Assert.Equal(522, monster.CurrentHP);                     // 20 % of 110
        await Strike(fight, monster, player, 2000);
        Assert.Equal(625, monster.CurrentHP);                     // no more than 10 % of 1,250 in all
        await Strike(fight, monster, player, 2000);
        Assert.Equal(625, monster.CurrentHP);
        await FightHandler.AscendedTurnStartAsync(fight, monster);
        await Strike(fight, monster, player, 100);
        Assert.Equal(647, monster.CurrentHP);
    }

    [Fact]
    public async Task Regenerator_heals_at_the_start_of_its_turn_and_never_past_its_health()
    {
        var fight = Fight("normal", Monster("rare", "regenerator"));
        var monster = fight.Rojo[0];                              // 2,000 life
        monster.CurrentHP = 1850;
        await FightHandler.AscendedTurnStartAsync(fight, monster);
        Assert.Equal(1950, monster.CurrentHP);
        await FightHandler.AscendedTurnStartAsync(fight, monster);
        Assert.Equal(2000, monster.CurrentHP);
        monster.CurrentHP = 0;
        await FightHandler.AscendedTurnStartAsync(fight, monster);
        Assert.Equal(0, monster.CurrentHP);
    }

    [Fact]
    public async Task Armored_has_one_shield_that_is_renewed_each_turn_and_takes_the_blow_first()
    {
        var fight = Fight("normal", Monster("rare", "armored"));
        var (player, monster) = (fight.Azul[0], fight.Rojo[0]);
        await FightHandler.AscendedTurnStartAsync(fight, monster);
        Assert.Equal(160, monster.PuntosDeEscudo);                // 8 % of 2,000
        await FightHandler.AscendedTurnStartAsync(fight, monster);
        Assert.Equal(160, monster.PuntosDeEscudo);
        await Strike(fight, player, monster, 200);
        Assert.Equal((0, 1960), (monster.PuntosDeEscudo, monster.CurrentHP));
    }

    [Fact]
    public async Task Volatile_explodes_once_on_the_players_near_it()
    {
        var bomb = Monster("uncommon", "volatile");
        var far = Monster("");
        far.CellId = 500;
        var fight = Fight("normal", bomb, far);
        var player = fight.Azul[0];
        await Strike(fight, player, bomb, 5000);
        Assert.False(bomb.IsAlive);
        Assert.Equal(8500, player.CurrentHP);                     // 15 % of 10,000
        await FightHandler.AscendedExplosionAsync(null, fight, bomb);
        Assert.Equal(8500, player.CurrentHP);

        var second = Monster("uncommon", "volatile");
        second.CellId = 500;
        var apart = Fight("normal", second, Monster(""));
        await Strike(apart, apart.Azul[0], apart.Rojo[0], 5000);
        Assert.Equal(10_000, apart.Azul[0].CurrentHP);
    }

    [Fact]
    public async Task The_last_explosion_does_not_take_a_victory_away()
    {
        var fight = Fight("normal", Monster("uncommon", "volatile"));
        var player = fight.Azul[0];
        player.CurrentHP = 100;
        await Strike(fight, player, fight.Rojo[0], 5000);
        Assert.Equal(1, player.CurrentHP);
    }

    [Fact]
    public async Task Explosions_that_reach_each_other_end()
    {
        var balance = AscendiaBalance.Current;
        try
        {
            AscendiaBalance.UseForTests(new AscendiaBalance
            {
                Difficulties = balance.Difficulties,
                AscendedMonsters = new()
                {
                    Rarities = balance.AscendedMonsters.Rarities, Chances = balance.AscendedMonsters.Chances,
                    Modifiers = [new("volatile", "Volatile", "", Strength: 100, Range: 5, Targets: "all")],
                },
            });
            var fight = Fight("normal", Monster("uncommon", "volatile"), Monster("uncommon", "volatile"), Monster("uncommon", "volatile"));
            await Strike(fight, fight.Azul[0], fight.Rojo[0], 5000);
            Assert.All(fight.Rojo, m => Assert.False(m.IsAlive));
        }
        finally { AscendiaBalance.UseForTests(balance); }
    }

    [Fact]
    public async Task Commander_strengthens_the_monsters_near_it_and_not_itself()
    {
        var ally = Monster("");
        var fight = Fight("normal", Monster("common", "commander"), Monster("common", "commander"), ally);
        fight.Rojo[1].CellId = 302;
        var player = fight.Azul[0];
        await Strike(fight, ally, player, 100);
        Assert.Equal(10_000 - 115, player.CurrentHP);             // two are worth one
        ally.CellId = 500;
        await Strike(fight, ally, player, 100);
        Assert.Equal(10_000 - 215, player.CurrentHP);
        ally.CellId = 301;
        fight.Rojo[0].CurrentHP = fight.Rojo[1].CurrentHP = 0;
        await Strike(fight, ally, player, 100);
        Assert.Equal(10_000 - 315, player.CurrentHP);
        Assert.Equal(1, AscendedMonsters.DamageFactor(Fight("normal", Monster("common", "commander")), fight.Rojo[0]));
    }

    [Fact]
    public async Task Phantom_hides_after_its_turn_until_the_next_one_every_three_turns()
    {
        var fight = Fight("normal", Monster("uncommon", "phantom"));
        var monster = fight.Rojo[0];
        var hidden = new List<bool>();
        fight.StartFight();
        for (int turn = 0; turn < 6; turn++)
        {
            while (fight.CurrentFighter != monster) fight.NextTurn();
            FightHandler.TurnStartSweep(fight, monster);
            Assert.False(MonsterTactics.IsInvisible(monster));
            await FightHandler.AscendedTurnStartAsync(fight, monster);
            await FightHandler.AscendedTurnEndAsync(fight, monster);
            hidden.Add(MonsterTactics.IsInvisible(monster));
            fight.CloseTheTurn();
            fight.NextTurn();
            // On the player's own turn it stays hidden.
            FightHandler.TurnStartSweep(fight, fight.Azul[0]);
            Assert.Equal(hidden[^1], MonsterTactics.IsInvisible(monster));
        }
        Assert.Equal([true, false, false, true, false, false], hidden);
    }

    [Fact]
    public void A_fight_tells_its_ascended_monsters_and_their_modifiers()
    {
        var fight = Fight("normal", Monster("epic", "berserker", "volatile"), Monster(""));
        string told = AscendedMonsters.Describe(fight);
        Assert.Single(told.Split('\n'));
        Assert.Contains("Epic", told);
        Assert.EndsWith("Berserker, Volatile", told);
        Assert.Contains("15% of their health to those within 2 cells", AscendedMonsters.Describe(fight, explained: true));
        fight.Rojo[0].CurrentHP = 0;
        Assert.Equal("", AscendedMonsters.Describe(fight));
    }

    [Fact]
    public void The_client_mod_is_told_the_colour_of_each_ascended_monster_of_a_group()
    {
        var group = Mobs(3);
        group.Members[0].Ascended = new(Figures.Rarity("rare")!, []);
        group.Members[2].Ascended = new(Figures.Rarity("legendary")!, []);
        Assert.Equal([new(Group, 0, "#3D8BFF", 2, "rare"), new(Group, 2, "#FFB81C", 4, "legendary")], ControlApi.AurasOf(group));
        Assert.Empty(ControlApi.AurasOf(Mobs(3)));
    }

    [Fact]
    public void An_aura_never_gives_away_a_hidden_or_dead_monster()
    {
        var fight = Fight("normal", Monster("epic"), Monster(""), Monster("common"));
        Assert.Equal([new(fight.Rojo[0].Id, 0, "#A64DFF", 3, "epic"), new(fight.Rojo[2].Id, 0, "#D9D9D9", 0, "common")], ControlApi.AurasIn(fight));
        fight.Rojo[0].ToldInvisible = true;
        fight.Rojo[2].CurrentHP = 0;
        Assert.Empty(ControlApi.AurasIn(fight));
    }

    [Theory]
    [InlineData("""{ "chances": [ { "fromLevel": 1, "percent": { "common": 101 } } ] }""")]
    [InlineData("""{ "chances": [ { "fromLevel": 1, "percent": { "mythical": 1 } } ] }""")]
    [InlineData("""{ "chances": [ { "fromLevel": 50, "percent": {} }, { "fromLevel": 1, "percent": {} } ] }""")]
    [InlineData("""{ "modifiers": [ { "id": "flying", "name": "Flying", "description": "" } ] }""")]
    [InlineData("""{ "rarities": [ { "id": "common", "name": "Common", "colour": "", "life": 0, "damage": 1, "modifiers": 0 } ] }""")]
    public void Figures_that_make_no_sense_are_refused(string changes)
        => Assert.ThrowsAny<Exception>(() => AscendiaBalance.Parse(System.IO.File.ReadAllText(Jondo.Unity.Launcher.Paths.ContentFile(AscendiaBalance.File)),
            $$"""{ "ascendedMonsters": {{changes}} }"""));
}
