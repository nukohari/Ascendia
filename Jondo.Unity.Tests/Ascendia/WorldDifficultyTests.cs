using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The six difficulties: what they multiply, what they leave alone, and whose choice counts.</summary>
[Collection("server rates")]
public sealed class WorldDifficultyTests : IDisposable
{
    private static long _next = 8_900_000_500;
    /// <summary>Apart from the characters: rewards are kept by fight, and other tests number theirs by character.</summary>
    private static long _nextFight = 7_700_000_000;
    private readonly ServerSettings _before = ServerSettings.Current;
    private readonly List<GameSession> _sessions = [];
    private readonly List<Parties.Party> _parties = [];
    private readonly long _me = ++_next;

    public WorldDifficultyTests() => ServerSettings.UseForTests(new ServerSettings());

    public void Dispose()
    {
        foreach (var session in _sessions) SessionRegistry.Unregister(session);
        foreach (var party in _parties) Parties.Dissolve(party);
        ServerSettings.UseForTests(_before);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM CharacterAscendia WHERE CharacterId > 8900000500 AND CharacterId < 8900000600;";
        command.ExecuteNonQuery();
    }

    public static TheoryData<string, int, int, int> Tiers => new()
    {
        // 1000 life, a blow of 100, 1000 experience.
        { "normal", 1000, 100, 1000 }, { "awakened", 1500, 125, 1500 }, { "exalted", 2000, 150, 2000 },
        { "mythic", 3000, 200, 3000 }, { "ascendant", 4000, 250, 4000 }, { "transcendent", 5000, 300, 5000 },
    };

    private static Fighter Player(long id, int cell = 100) => new()
    {
        Id = id, Level = 100, MaxHP = 5000, CurrentHP = 5000, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, CellId = cell,
    };

    private static Fighter Monster(int id = -1, int cell = 300) => new()
    {
        Id = id, Level = 100, MaxHP = 1000, CurrentHP = 1000, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3,
        IsMonster = true, MonsterId = 31, CellId = cell, XpReward = 1000,
    };

    private FightInstance Fight(string difficulty, long? opener = null)
    {
        AscendiaStore.SaveDifficulty(_me, difficulty);
        var fight = new FightInstance(++_nextFight, 1);
        fight.AddPlayer(Player(_me));
        fight.AddMonster(Monster());
        fight.Azul[0].CellId = 100;
        fight.Rojo[0].CellId = 300;
        WorldDifficulty.OnFightCreated(fight, opener ?? _me);
        return fight;
    }

    private static Task Strike(FightInstance fight, Fighter from, Fighter on, int damage, int effect = 100)
        => FightHandler.UnGolpeAsync(null, fight, from, 1,
            new SpellEffect { EffectId = effect, DiceNum = damage, DiceSide = damage, TargetMask = "A" }, 0, on, damage, 0, false);

    [Theory]
    [MemberData(nameof(Tiers))]
    public async Task Each_difficulty_multiplies_monsters_and_experience_and_nothing_of_the_player(string id, int life, int blow, int experience)
    {
        var fight = Fight(id);
        var (player, monster) = (fight.Azul[0], fight.Rojo[0]);
        Assert.Equal((life, life), (monster.MaxHP, monster.CurrentHP));
        Assert.Equal((5000, 5000), (player.MaxHP, player.CurrentHP));

        await Strike(fight, monster, player, 100);
        Assert.Equal(5000 - blow, player.CurrentHP);
        await Strike(fight, player, monster, 100);
        Assert.Equal(life - 100, monster.CurrentHP);

        Assert.Equal(experience, WorldDifficulty.Experience(fight, 1000));
    }

    [Theory]
    [MemberData(nameof(Tiers))]
    public void A_won_fight_pays_the_difficulty_s_experience_on_top_of_everything_else(string id, int _, int __, int experience)
    {
        long normal = Paid("normal"), here = Paid(id);
        Assert.True(normal > 0);
        Assert.Equal(normal * experience / 1000, here);

        long Paid(string difficulty)
        {
            var fight = Fight(difficulty);
            var session = Playing(_me);
            try
            {
                fight.Rojo[0].CurrentHP = 0;
                FightHandler.PlanRewards(fight);
                return FightHandler.RewardOf(fight, _me).Xp;
            }
            finally { SessionRegistry.Unregister(session); }
        }
    }

    [Fact]
    public void Nothing_is_multiplied_twice()
    {
        var fight = Fight("transcendent");
        WorldDifficulty.ScaleMonsters(fight);
        WorldDifficulty.ScaleArrival(fight, fight.Rojo[0]);
        Assert.Equal(5000, fight.Rojo[0].MaxHP);

        // A monster that comes later is brought to the same difficulty, once.
        var late = Monster(-2, 310);
        WorldDifficulty.ScaleArrival(fight, late);
        fight.AddMonster(late);
        WorldDifficulty.ScaleMonsters(fight);
        Assert.Equal(5000, late.MaxHP);
    }

    [Fact]
    public void A_monster_s_creature_is_multiplied_and_a_player_s_is_not()
    {
        var fight = Fight("mythic");
        var theirs = new Fighter { Id = -5, MaxHP = 200, CurrentHP = 200, Invocador = 1 };
        WorldDifficulty.InheritFrom(fight.Rojo[0], theirs);
        WorldDifficulty.InheritFrom(fight.Rojo[0], theirs);
        Assert.Equal((600, 2.0), (theirs.MaxHP, theirs.DifficultyDamage));

        var mine = new Fighter { Id = -6, MaxHP = 200, CurrentHP = 200, Invocador = 1 };
        WorldDifficulty.InheritFrom(fight.Azul[0], mine);
        Assert.Equal((200, 0.0), (mine.MaxHP, mine.DifficultyDamage));
    }

    [Fact]
    public void A_share_of_life_is_not_multiplied_by_the_life_and_again_by_the_damage()
    {
        var fight = Fight("ascendant");
        var (player, monster) = (fight.Azul[0], fight.Rojo[0]);
        // A tenth of its own life: 400 of 4000 where Normal has 100 of 1000, so x2.5 is 250.
        Assert.Equal(250, WorldDifficulty.Blow(monster, player, 400, WorldDifficulty.BlowFrom.AttackerLife));
        Assert.Equal(400, WorldDifficulty.Blow(monster, player, 400, WorldDifficulty.BlowFrom.Target));
        Assert.Equal(400, WorldDifficulty.Blow(monster, monster, 400));
        Assert.Equal(400, WorldDifficulty.Blow(player, monster, 400));
    }

    [Fact]
    public void Only_fights_that_pay_for_monsters_have_a_difficulty()
    {
        AscendiaStore.SaveDifficulty(_me, "transcendent");
        var duel = new FightInstance(++_nextFight, 1) { Reglas = FightRules.Desafio };
        duel.AddPlayer(Player(_me));
        duel.AddMonster(Monster());
        WorldDifficulty.OnFightCreated(duel, _me);
        Assert.Equal("", duel.WorldDifficulty);
        Assert.Equal(1000, duel.Rojo[0].MaxHP);
    }

    [Fact]
    public void The_party_leader_s_choice_counts_and_the_member_s_own_comes_back_on_leaving()
    {
        long leader = ++_next;
        AscendiaStore.SaveDifficulty(leader, "exalted");
        AscendiaStore.SaveDifficulty(_me, "mythic");
        var party = Parties.Create(leader);
        _parties.Add(party);
        Assert.True(Parties.Invite(party, _me, leader));
        Assert.True(Parties.Accept(party, _me));
        Assert.Equal("exalted", WorldDifficulty.For(_me).Id);
        Assert.Equal("exalted", WorldDifficulty.For(leader).Id);

        Assert.True(Parties.Promote(party, _me));
        Assert.Equal("mythic", WorldDifficulty.For(leader).Id);

        Parties.Leave(party, _me);
        Assert.Equal("mythic", WorldDifficulty.For(_me).Id);
        Assert.Equal("exalted", WorldDifficulty.For(leader).Id);
    }

    [Fact]
    public void The_choice_survives_a_restart_and_a_name_no_longer_offered_is_the_first()
    {
        AscendiaStore.SaveDifficulty(_me, "ascendant");
        AscendiaStore.ForgetCache();
        Assert.Equal("Ascendant", WorldDifficulty.ChosenBy(_me).Name);
        AscendiaStore.SaveDifficulty(_me, "withdrawn");
        Assert.Equal("Normal", WorldDifficulty.ChosenBy(_me).Name);
    }

    [Fact]
    public void The_command_changes_it_except_in_a_fight_and_an_open_fight_keeps_its_own()
    {
        var session = Playing(_me);
        Assert.Contains("Mythic", Say("MYTHIC"));
        Assert.Equal("mythic", WorldDifficulty.ChosenBy(_me).Id);
        Assert.Contains("no difficulty called", Say("impossible"));
        Assert.Contains("Transcendent", Say(""));

        var fight = Fight("mythic");
        session.State.IsInFight = true;
        Assert.Contains("cannot be changed during a fight", Say("normal"));
        Assert.Equal("mythic", WorldDifficulty.ChosenBy(_me).Id);

        // Even changed elsewhere, as a party leader outside the fight may.
        AscendiaStore.SaveDifficulty(_me, "normal");
        Assert.Equal("mythic", WorldDifficulty.Of(fight).Id);

        string Say(string text) => AscendiaCommands.Difficulty(new ModCommandRequest(_me, _me, 0, text, "en"));
    }

    private GameSession Playing(long id)
    {
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        session.BindAccount(id, 290);
        session.State.CharacterId = id;
        session.State.CharacterLevel = 100;
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        _sessions.Add(session);
        return session;
    }
}
