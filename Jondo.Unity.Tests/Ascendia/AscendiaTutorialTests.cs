using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The tutorial on the island, from the creation of a character to its first step in Astrub, against the real server code.</summary>
[Collection("MapManager")]
public sealed class AscendiaTutorialTests : IDisposable
{
    private const long Account = 8_963_000_081, AstrubZaap = CharacterCreationHandler.StartingMap;
    private const int Common = 21829, Spark = 21834, Fragment = 21835;

    private readonly ServerSettings _before = ServerSettings.Current;
    private static AscendiaGround Island => AscendiaGrounds.WithZaap.Single();

    public AscendiaTutorialTests()
    {
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = true, RequireZaapDiscovery = true });
        if (!MapManager.WalkableCells.ContainsKey(AstrubZaap)) MapManager.Initialize();
        Interactives.Initialize();
        if (MobSpawnManager.GetMonsterData(972) == null) MobSpawnManager.InitializeAndSpawnAll();
        Clean();
    }

    public void Dispose()
    {
        Clean();
        ServerSettings.UseForTests(_before);
    }

    private static void Clean()
    {
        foreach (var character in DatabaseManager.GetCharactersByAccountId(Account, 1)) DatabaseManager.DeleteCharacter(character.Id, Account);
    }

    [Fact]
    public async Task A_new_character_is_led_through_every_lesson_and_out_into_Astrub()
    {
        long id = await CreateAsync("Firstborn");
        Assert.Equal((Island.Map, Island.Arrive), PlaceOf(id));
        Assert.Equal(new TutorialProgress(0, true), AscendiaTutorial.Of(id));
        await using var me = await PlayAsync(id);
        var session = me.Session;

        // Nobody else has anything to teach yet, and the way out is shut.
        await SayAsync(session, "dorrin");
        await SayAsync(session, "brannik");
        Assert.DoesNotContain(Id("brannik", "fight"), session.State.LastNpcReplies);
        await Leave(session);
        Assert.Equal(Island.Map, session.MapId);

        await SayAsync(session, "vaelor", "about", "begin");
        Assert.Equal(1, AscendiaTutorial.Of(id).Step);
        int start = session.State.CharacterLevel;

        // Losing costs nothing and teaches nothing.
        await FightAsync(session, won: false);
        Assert.Equal((1, Island.Map), (AscendiaTutorial.Of(id).Step, session.MapId));
        await FightAsync(session, won: true);
        Assert.Equal((2, Island.Map), (AscendiaTutorial.Of(id).Step, session.MapId));
        Assert.Equal(1, Equipment.HowMany(session, 10784));

        var ascended = await FightAsync(session, won: true);
        Assert.True(ascended);
        await AscendiaTutorial.OnMapLoadedAsync(session);
        await AscendiaTutorial.OnMapLoadedAsync(session);
        // One shard, and it is the lesson's: it can be neither traded nor spent.
        Assert.Equal((3, 1, 0), (AscendiaTutorial.Of(id).Step, Equipment.HowMany(session, Common), AscensionShards.Held(session, Common)));

        await SayAsync(session, "lysera", "accept");
        await SayAsync(session, "lysera");
        Assert.DoesNotContain(Id("lysera", "next"), session.State.LastNpcReplies);
        var damage = AscendiaBalance.Current.SpellAscension.Enhancement("damage5")!;
        int spell = SpellAscension.SpellsOf(session).First(s => SpellAscension.Refusal(damage, s, session.State.CharacterLevel) == null);
        await SpellAscension.OpenSlotAsync(session, spell);
        await SpellAscension.UnlockAsync(session, spell, damage);
        SpellAscension.Equip(session, spell, damage, 1);
        await SayAsync(session, "lysera", "next");
        Assert.Equal(5, AscendiaTutorial.Of(id).Step);

        await SayAsync(session, "brannik");
        Assert.DoesNotContain(Id("brannik", "fight"), session.State.LastNpcReplies);
        AscendiaStore.SaveDifficulty(id, "awakened");
        await FightAsync(session, won: true);
        // Coming back after a lost connection gives nothing twice, and what was lost comes back.
        AscendiaTutorial.ForgetCache();
        for (int i = 0; i < 3; i++) await AscendiaTutorial.OnMapLoadedAsync(session);
        Assert.Equal((6, 3, 1), (AscendiaTutorial.Of(id).Step, Equipment.HowMany(session, Fragment), Equipment.HowMany(session, Common)));

        await SayAsync(session, "dorrin", "craft");
        Assert.Equal((7, 1, 0), (AscendiaTutorial.Of(id).Step, Equipment.HowMany(session, Spark), Equipment.HowMany(session, Fragment)));
        await SayAsync(session, "vaelor", "finish");
        Assert.Contains("\"finished\":true", System.Text.Json.JsonSerializer.Serialize(AscendiaTutorial.Hud(session)));
        // Nobody is thrown into the world: it waits for the button.
        Assert.Equal(Island.Map, session.MapId);
        Assert.True(session.State.CharacterLevel >= start);

        Assert.True(await AscendiaTutorial.EnterAsync(session));
        Assert.Equal(AstrubZaap, session.MapId);
        // The game's own tutorial is behind it as well, with the quests that ask for it open.
        using (SessionContext.Push(session)) Assert.All(Jondo.Unity.Server.Managers.Quests.TutorialContent.Load()!.Quests, q => Assert.True(Jondo.Unity.Server.Managers.Quests.Log!.Finished(q)));
        Assert.False(await AscendiaTutorial.EnterAsync(session));

        // Back by the zaap: Vaelor tells it all again, and nothing is given again.
        await TeleportHandler.ToMapAsync(session, Island.Map, Island.Arrive);
        await SayAsync(session, "vaelor", "forge", "spells");
        await SayAsync(session, "dorrin");
        Assert.DoesNotContain(Id("dorrin", "craft"), session.State.LastNpcReplies);
        await AscendiaTutorial.OnMapLoadedAsync(session);
        Assert.Equal((1, 0, 0), (Equipment.HowMany(session, Spark), Equipment.HowMany(session, Common), Equipment.HowMany(session, Fragment)));
        Assert.Null(AscendiaTutorial.Hud(session));
    }

    [Fact]
    public async Task Only_a_later_character_may_skip_it()
    {
        long first = await CreateAsync("Skipone");
        await using (var me = await PlayAsync(first))
        {
            await SayAsync(me.Session, "vaelor");
            Assert.DoesNotContain(Id("vaelor", "skip"), me.Session.State.LastNpcReplies);
        }
        long second = await CreateAsync("Skiptwo");
        // The first has not finished either.
        await using var other = await PlayAsync(second);
        Assert.False(AscendiaTutorial.MaySkip(other.Session));
        Sql($"UPDATE CharacterTutorial SET Step = 9 WHERE CharacterId = {first};");
        // It is asked first: one answer alone takes nobody away.
        await SayAsync(other.Session, "vaelor", "skip", "bye");
        Assert.Equal(Island.Map, other.Session.MapId);
        await SayAsync(other.Session, "vaelor", "skip", "leave");
        Assert.Equal(AstrubZaap, other.Session.MapId);
        Assert.Null(AscendiaTutorial.HoldNotice(other.Session));
        Assert.Equal(0, Equipment.HowMany(other.Session, Spark));
    }

    [Fact]
    public async Task The_island_is_in_the_list_of_zaaps_both_ways_and_free()
    {
        // One from before the tutorial: it was never held, and knows the island all the same.
        long id = DatabaseManager.CreateCharacter(Account, 1, "Oldtimer", 1, 0, 1, [-1, -1, -1, -1, -1], AstrubZaap, 200, 0, 0, [], 260);
        await using var me = await PlayAsync(id);
        Assert.Contains(Island.Map, ZaapDiscoveries.KnownMaps(id));
        Assert.False(Dreams.IsDreamMap(Island.Map));
        Assert.Contains(FightHandler.ZaapArrivalCell(Island.Map), Island.Walk);
        ZaapDiscoveries.Discover(id, AstrubZaap);
        me.Session.State.Kamas = 0;
        foreach (var (from, to) in new[] { (AstrubZaap, Island.Map), (Island.Map, AstrubZaap) })
        {
            Assert.Equal(from, me.Session.MapId);
            using var scope = SessionContext.Push(me.Session);
            await ZaapTravelHandler.OpenDrawnAsync(me.Session);
            var offer = Assert.Single(me.Session.State.TravelWindow!.Destinations, d => d.MapId == to);
            Assert.Equal(0, offer.Cost);
            await ZaapTravelHandler.TravelAsync(me.Session, new TeleportRequest(to), () => { });
            Assert.Equal(to, me.Session.MapId);
        }
    }

    [Theory]
    [InlineData(1), InlineData(2), InlineData(3), InlineData(4), InlineData(5), InlineData(6), InlineData(7), InlineData(8), InlineData(9), InlineData(10)]
    [InlineData(11), InlineData(12), InlineData(13), InlineData(14), InlineData(15), InlineData(16), InlineData(17), InlineData(18), InlineData(20)]
    public async Task No_breed_is_stuck_at_the_enhancement_at_level_1(int breed)
    {
        const int rogue = 13;
        long id = DatabaseManager.CreateCharacter(Account, 1, "Breedling", breed, 0, 1, [-1, -1, -1, -1, -1], Island.Map, 1, 0, 0, [], Island.Arrive);
        Sql($"INSERT INTO CharacterTutorial (CharacterId, Step, Required) VALUES ({id}, {AscendiaTutorial.PowerWithin}, 1);");
        await using var me = await PlayAsync(id);
        await SayAsync(me.Session, "lysera", "accept");
        await SayAsync(me.Session, "lysera");
        // A Rogue starts with bombs, none of which can take one: it goes on, and keeps the gift.
        Assert.Equal(breed == rogue, me.Session.State.LastNpcReplies.Contains(Id("lysera", "next")));
        if (breed == rogue) await SayAsync(me.Session, "lysera", "next");
        Assert.Equal(breed == rogue ? AscendiaTutorial.Challenge : AscendiaTutorial.Enhance, AscendiaTutorial.Of(id).Step);
        Assert.Equal((1, 1), (AscendedForge.FreeSlots(id), AscendedForge.FreeUnlocks(id, "common")));
    }

    private static AscendiaCharacter Who(string role) => AscendiaCharacters.OnMap(Island.Map).Single(c => c.Role == role);

    private static long Id(string role, string answer) => Who(role).Answers![answer].Id;

    /// <summary>A click on one of them and the answers picked, each of which has to be offered.</summary>
    private static async Task SayAsync(GameSession session, string role, params string[] answers)
    {
        await AscendiaTutorial.TalkAsync(session, Who(role));
        foreach (string answer in answers)
        {
            Assert.Contains(Id(role, answer), session.State.LastNpcReplies);
            Assert.True(await AscendiaTutorial.ReplyAsync(session, Who(role), Id(role, answer)));
        }
    }

    /// <summary>Brannik's fight, ended by the harness. Whether one of its monsters was Ascended.</summary>
    private static async Task<bool> FightAsync(GameSession session, bool won)
    {
        using var scope = SessionContext.Push(session);
        await SayAsync(session, "brannik", "fight");
        var fight = FightHandler.FightOf(session.CharacterId);
        Assert.NotNull(fight);
        Assert.Equal(AscendiaTutorial.Of(session.CharacterId).Step, fight.TutorialStep);
        bool ascended = fight.Todos.Any(f => f.Ascended != null);
        int mine = fight.EquipoDe(session.CharacterId);
        await FightHandler.TestFinishAsync(session.Stream, fight, won ? mine : 1 - mine);
        for (int i = 0; i < 100 && (session.State.IsInFight || FightHandler.FightOf(session.CharacterId) != null); i++) await Task.Delay(100);
        Assert.False(session.State.IsInFight);
        return ascended;
    }

    private static Task Leave(GameSession session) => TeleportHandler.ToMapAsync(session, AstrubZaap, 260);

    private static async Task<long> CreateAsync(string name)
    {
        await using var pipe = await ClientPipe.OpenAsync(Account, Account + 100_000, 990_000_081);
        pipe.Session.LeaveWorld();
        _ = pipe.FromServer.CopyToAsync(Stream.Null);
        using var scope = SessionContext.Push(pipe.Session);
        await CharacterCreationHandler.CreateAsync(pipe.Session, new(new(name, 1, [-1, -1, -1, -1, -1], null, 42, Gender.Male, 9)));
        return Assert.Single(DatabaseManager.GetCharactersByAccountId(Account, 1), c => c.Name == name).Id;
    }

    private static async Task<ClientPipe> PlayAsync(long id)
    {
        var character = DatabaseManager.GetCharacterById(id)!;
        var (map, cell) = PlaceOf(id);
        var pipe = await ClientPipe.OpenAsync(Account, id, map, character.Name);
        _ = pipe.FromServer.CopyToAsync(Stream.Null);
        pipe.Session.State.CharacterLevel = character.Level;
        pipe.Session.State.Breed = character.Breed;
        pipe.Session.State.CellId = cell;
        Equipment.LoadFrom(pipe.Session);
        Jondo.Unity.Server.Managers.Quests.Load();
        using (SessionContext.Push(pipe.Session)) Jondo.Unity.Server.Managers.Quests.LoadFrom(id);
        return pipe;
    }

    /// <summary>Where the next login finds it.</summary>
    private static (long Map, int Cell) PlaceOf(long id)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT MapId, CellId FROM Characters WHERE Id = {id};";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        return (reader.GetInt64(0), reader.GetInt32(1));
    }

    private static void Sql(string sql)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
        AscendiaTutorial.ForgetCache();
    }
}
