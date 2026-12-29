using System;
using System.IO;
using System.Linq;
using System.Text.Json;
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
        // Somebody else is on the island all the while, in a copy of their own: none of it reaches them, not even the fights.
        await using var bystander = await ClientPipe.OpenAsync(Account + 1, Account + 200_000, Island.Map, "Bystander");

        // Nobody else has anything to teach yet, and the way out is shut.
        await HearAsync(session, "dorrin", "before", "Goodbye.");
        await HearAsync(session, "brannik", "before", "Goodbye.");
        await Leave(session);
        Assert.Equal(Island.Map, session.MapId);
        Assert.Contains("Speak to Vaelor.", Shown(session));

        await HearAsync(session, "vaelor", "begin", "What is Ascension?", "Where do I begin?");
        Assert.Equal(AscendiaTutorial.FirstFight, AscendiaTutorial.Of(id).Step);
        Assert.Contains("Speak to Brannik.", Shown(session));
        int start = session.State.CharacterLevel;

        // Losing costs nothing and teaches nothing.
        await FightAsync(session, won: false, "I'm ready.");
        Assert.Equal((AscendiaTutorial.FirstFight, Island.Map), (AscendiaTutorial.Of(id).Step, session.MapId));
        // Asked again, he does not tell it all once more.
        await AscendiaTutorial.TalkAsync(session, Who("brannik"));
        Assert.StartsWith("Let's see which kind you are.", Page(session).Says);
        await FightAsync(session, won: true, "I'm ready.");
        Assert.Equal((AscendiaTutorial.AscendedFight, Island.Map), (AscendiaTutorial.Of(id).Step, session.MapId));
        Assert.Equal(1, Equipment.HowMany(session, 10784));

        Assert.True(await FightAsync(session, won: true, "What makes them different?", "Let's do it."));
        await AscendiaTutorial.OnMapLoadedAsync(session);
        await AscendiaTutorial.OnMapLoadedAsync(session);
        // Three shards, for the first unlock and the Spark Dofus, and they are the lesson's: they can be neither traded nor spent on anything else.
        Assert.Equal((AscendiaTutorial.AfterAscended, 3, 0), (AscendiaTutorial.Of(id).Step, Equipment.HowMany(session, Common), AscensionShards.Held(session, Common)));
        await HearAsync(session, "brannik", "ha");

        await HearAsync(session, "lysera", "shards", "What do you mean?", "How do I get one?");
        Assert.Equal(AscendiaTutorial.Unlock, AscendiaTutorial.Of(id).Step);
        Assert.Contains("\"highlight\":\"spells\"", Shown(session));
        await HearAsync(session, "lysera", "unlock", "Goodbye.");
        var damage = AscendiaBalance.Current.SpellAscension.Enhancement("damage5")!;
        int spell = SpellAscension.SpellsOf(session).First(s => SpellAscension.Refusal(damage, s, session.State.CharacterLevel) == null);
        // The window opens on a spell the gift is for, whose slot is free, and tells the first one's price before it is open.
        using (var window = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(SpellAscensionWindow.Of(session, 0, ""))))
        {
            var shown = window.RootElement.GetProperty("spell");
            Assert.Null(SpellAscension.Refusal(damage, shown.GetProperty("id").GetInt32(), session.State.CharacterLevel));
            Assert.True(shown.GetProperty("slots")[0].GetProperty("can").GetBoolean());
            Assert.Equal(0, shown.GetProperty("slots")[0].GetProperty("price").GetArrayLength());
            Assert.Equal(2, shown.GetProperty("enhancements").EnumerateArray().First(e => e.GetProperty("id").GetString() == "damage5").GetProperty("price")[0].GetProperty("count").GetInt32());
            Assert.Equal("", window.RootElement.GetProperty("note").GetString());
        }
        await SpellAscension.OpenSlotAsync(session, spell);
        await SpellAscension.UnlockAsync(session, spell, damage);
        await AscendiaTutorial.OnMapLoadedAsync(session);
        Assert.Equal(1, Equipment.HowMany(session, Common));
        await HearAsync(session, "lysera", "unlocked");
        Assert.Equal(AscendiaTutorial.Equip, AscendiaTutorial.Of(id).Step);
        await HearAsync(session, "lysera", "equip", "Goodbye.");
        SpellAscension.Equip(session, spell, damage, 1);
        await HearAsync(session, "lysera", "equipped", "What's next?");
        Assert.Contains("Return to Brannik.", Shown(session));

        await HearAsync(session, "brannik", "back", "Another fight?", "Increase the difficulty?");
        Assert.Contains("\"highlight\":\"difficulty\"", Shown(session));
        // Awakened it has to be, no more and no less.
        AscendiaStore.SaveDifficulty(id, "exalted");
        await HearAsync(session, "brannik", "choose", "Goodbye.");
        AscendiaStore.SaveDifficulty(id, "awakened");
        await FightAsync(session, won: true, "I'm ready.");
        // Coming back after a lost connection gives nothing twice, and what was lost comes back.
        AscendiaTutorial.ForgetCache();
        for (int i = 0; i < 3; i++) await AscendiaTutorial.OnMapLoadedAsync(session);
        Assert.Equal((AscendiaTutorial.AfterAwakened, 3, 1), (AscendiaTutorial.Of(id).Step, Equipment.HowMany(session, Fragment), Equipment.HowMany(session, Common)));
        // The materials are there, but Dorrin has not shown the forge yet.
        Assert.NotNull(AscendiaTutorial.ForgeNotice(session));
        Assert.False((await ForgeWindow.CraftAsync(session, "spark")).Done);
        await HearAsync(session, "brannik", "damned");

        await HearAsync(session, "dorrin", "materials", "Brannik sent me.", "What are we making?", "How do we make it?");
        // The marker is over Dorrin, whose talk opens the forge: for a client without JondoFix's window, the game's own.
        var dorrin = AscendiaCharacters.OnMap(Island.Map).Single(c => c.Role == "dorrin");
        Assert.Contains($"\"target\":{dorrin.ContextId}", Shown(session));
        string laying = $"Lay down {AscendedForge.Describe(AscendiaBalance.Current.Forge.Recipe("spark")!)}.\",\"done\":";
        Assert.Contains(laying + "false", Shown(session));
        await Counter.Of("forge")!.OpenAsync(session, dorrin);
        Assert.Equal(dorrin.ContextId, session.State.Barter!.ActorId);
        Assert.Contains("lays the materials out for you.\",\"done\":true", Shown(session));
        // Everything but one fragment is not enough, and nothing is lost by closing it.
        int[] parts = AscendiaBalance.Current.Forge.Recipe("spark")!.Needs.Select(n => n.Item).ToArray();
        foreach (int part in parts) await NpcBarterHandler.MoveAsync(session, part == Fragment ? 2 : 1, Equipment.All(session).Single(i => i.Template == part).Uid);
        Assert.Empty(session.State.Barter.Offer);
        await NpcBarterHandler.ReadyAsync(session, true);
        Assert.Equal(AscendiaTutorial.Craft, AscendiaTutorial.Of(id).Step);
        await NpcBarterHandler.CloseAsync(session);
        Assert.Equal(3, Equipment.HowMany(session, Fragment));
        // Dorrin lays all of it out.
        await HearAsync(session, "dorrin", "craft");
        Assert.Equal([(Spark, 1)], session.State.Barter!.Offer);
        Assert.Contains(laying + "true", Shown(session));
        await NpcBarterHandler.CloseAsync(session);
        // With the window he calls for that instead, and the menu's button is lit up.
        session.State.HasForgeWindow = true;
        await HearAsync(session, "dorrin", "craft");
        Assert.Null(session.State.Barter);
        Assert.Equal((1, "spark"), session.State.ForgeCalled);
        Assert.Contains("\"highlight\":\"forge\"", Shown(session));
        Assert.Contains("open the Forge from your menu.\",\"done\":false", Shown(session));
        Assert.Equal("spark", ForgeWindow.FirstOf(session));
        using (var window = JsonSerializer.SerializeToDocument(ForgeWindow.Of(session, new(true, ""), chosen: "spark")))
            Assert.True(window.RootElement.GetProperty("recipes")[0].GetProperty("can").GetBoolean());
        Assert.Contains("open the Forge from your menu.\",\"done\":true", Shown(session));
        Assert.True((await ForgeWindow.CraftAsync(session, "spark")).Done);
        // Nothing else can be made yet: every Dofus is shown, the one that was made too.
        Assert.Equal(ForgeWindow.Dofus, ForgeWindow.FirstOf(session));
        using (var window = JsonSerializer.SerializeToDocument(ForgeWindow.Of(session, new(true, ""))))
            Assert.Equal([true, false], window.RootElement.GetProperty("recipes").EnumerateArray().Select(r => r.GetProperty("made").GetBoolean()));
        Assert.Equal((AscendiaTutorial.Crafted, 1, 0), (AscendiaTutorial.Of(id).Step, Equipment.HowMany(session, Spark), Equipment.HowMany(session, Fragment)));
        await HearAsync(session, "dorrin", "crafted");
        await HearAsync(session, "dorrin", "wear", "Goodbye.");
        Equipment.All(session).Single(i => i.Template == Spark).Position = 9;
        await HearAsync(session, "dorrin", "worn");
        Assert.Contains("Return to Vaelor.", Shown(session));

        // It may stay a while, and is asked again.
        await HearAsync(session, "vaelor", "stay", "What happens now?", "I'd like to stay a little longer.");
        Assert.Equal(AscendiaTutorial.Staying, AscendiaTutorial.Of(id).Step);
        await Leave(session);
        Assert.Equal(Island.Map, session.MapId);
        // The home button does nothing on the island.
        Assert.NotEqual("", await AscendiaGrounds.HomeAsync(session));
        await HearAsync(session, "vaelor", "leave", "I'm ready to begin my adventure.");
        Assert.Contains("\"finished\":true", Shown(session));
        Assert.Contains("Crafted and equipped the Spark Dofus.", Shown(session));
        // Nobody is thrown into the world: it waits for the button.
        Assert.Equal(Island.Map, session.MapId);
        Assert.True(session.State.CharacterLevel >= start);

        Assert.True(await AscendiaTutorial.EnterAsync(session));
        Assert.Equal(AstrubZaap, session.MapId);
        // The game's own tutorial is behind it as well, with the quests that ask for it open.
        using (SessionContext.Push(session)) Assert.All(Jondo.Unity.Server.Managers.Quests.TutorialContent.Load()!.Quests, q => Assert.True(Jondo.Unity.Server.Managers.Quests.Log!.Finished(q)));
        Assert.False(await AscendiaTutorial.EnterAsync(session));

        // The home button brings it back, but not out of an exchange or a fight.
        session.State.Barter = new();
        Assert.Equal("Finish your exchange first.", await AscendiaGrounds.HomeAsync(session));
        session.State.Barter = null;
        session.State.IsInFight = true;
        Assert.Equal("You cannot leave during a fight.", await AscendiaGrounds.HomeAsync(session));
        session.State.IsInFight = false;
        Assert.Equal(AstrubZaap, session.MapId);
        Assert.Equal("", await AscendiaGrounds.HomeAsync(session));
        Assert.Equal((Island.Map, Island.Arrive), (session.MapId, session.State.CellId));
        Assert.Equal(0, ZaapTravelHandler.CostBetween(Island.Map, AstrubZaap));

        // There again: Vaelor tells it all again, and nothing is given again.
        await HearAsync(session, "vaelor", "spells", "The Ascended Forge", "Spell Ascension", "Goodbye.");
        await HearAsync(session, "dorrin", "after", "Goodbye.");
        // His forge for ordinary gear, in JondoFix's window or the game's own.
        await HearAsync(session, "dorrin", "gear", "Forge my gear.");
        Assert.Equal((2, "gear"), session.State.ForgeCalled);
        Assert.Null(session.State.Barter);
        session.State.HasForgeWindow = false;
        await HearAsync(session, "dorrin", "gear", "Forge my gear.");
        Assert.Equal("forge", session.State.Barter?.Counter?.Key);
        session.State.Barter = null;
        await AscendiaTutorial.OnMapLoadedAsync(session);
        Assert.Equal((1, 0, 0), (Equipment.HowMany(session, Spark), Equipment.HowMany(session, Common), Equipment.HowMany(session, Fragment)));
        Assert.Null(AscendiaTutorial.Hud(session));
        await bystander.Quiet();
    }

    [Fact]
    public async Task Only_a_later_character_may_skip_it()
    {
        long first = await CreateAsync("Skipone");
        await using (var me = await PlayAsync(first))
        {
            Assert.False(await AscendiaTutorial.SkipAsync(me.Session));
            Assert.Contains("\"skip\":false", Shown(me.Session));
        }
        long second = await CreateAsync("Skiptwo");
        // The first has not finished either.
        await using var other = await PlayAsync(second);
        Assert.False(AscendiaTutorial.MaySkip(other.Session));
        Sql($"UPDATE CharacterTutorial SET Step = {AscendiaTutorial.Over} WHERE CharacterId = {first};");
        Assert.Contains("\"skip\":true", Shown(other.Session));
        // It is a button of its own: nothing anybody says takes a player away.
        Assert.DoesNotContain(TutorialWords.All.Values.SelectMany(t => t).SelectMany(p => p.Answers), a => a.Text.Contains("skip", StringComparison.OrdinalIgnoreCase));
        Assert.True(await AscendiaTutorial.SkipAsync(other.Session));
        Assert.Equal(AstrubZaap, other.Session.MapId);
        Assert.Null(AscendiaTutorial.HoldNotice(other.Session));
        Assert.Equal(0, Equipment.HowMany(other.Session, Spark));
    }

    [Fact]
    public async Task A_double_click_on_the_world_map_is_no_way_round_the_tutorial()
    {
        long id = await CreateAsync("Runaway");
        await using var me = await PlayAsync(id);
        Assert.NotNull(AscendiaTutorial.HoldNotice(me.Session));
        Assert.Null(await AutoTravel.PlanAsync(me.Session));
        Assert.False(await AutoTravel.TakeZaapAsync(me.Session, Island.Map, AstrubZaap));
        Assert.Equal(Island.Map, me.Session.MapId);
        // Once it is over the island's zaap is one like the others, and free.
        Sql($"UPDATE CharacterTutorial SET Step = {AscendiaTutorial.Over} WHERE CharacterId = {id};");
        me.Session.State.Kamas = 0;
        var plan = (await AutoTravel.PlanAsync(me.Session))!;
        Assert.Contains(Island.Map, plan.From);
        ZaapDiscoveries.Discover(id, AstrubZaap);
        Assert.True(await AutoTravel.TakeZaapAsync(me.Session, Island.Map, AstrubZaap));
        Assert.Equal(AstrubZaap, me.Session.MapId);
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
        await TeleportHandler.ToMapAsync(me.Session, Island.Map, Island.Arrive);
        // Dorrin's forge is open to it without any lesson.
        await HearAsync(me.Session, "dorrin", "gear", "Forge my gear.");
        Assert.Equal("forge", me.Session.State.Barter?.Counter?.Key);
        me.Session.State.Barter = null;
        await TeleportHandler.ToMapAsync(me.Session, AstrubZaap, 260);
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
        Sql($"INSERT INTO CharacterTutorial (CharacterId, Step, Required) VALUES ({id}, {AscendiaTutorial.Shards}, 1);");
        await using var me = await PlayAsync(id);
        // A Rogue starts with bombs, none of which can take one: it goes on, and keeps the gift.
        if (breed == rogue) await HearAsync(me.Session, "lysera", "later", "What do you mean?", "How do I get one?", "What's next?");
        else await HearAsync(me.Session, "lysera", "shards", "What do you mean?", "How do I get one?");
        Assert.Equal(breed == rogue ? AscendiaTutorial.Back : AscendiaTutorial.Unlock, AscendiaTutorial.Of(id).Step);
        Assert.Equal((1, 1), (AscendedForge.FreeSlots(id), AscendedForge.FreeUnlocks(id, "common")));
    }

    [Fact]
    public void Every_talk_is_there_and_fits_its_character()
    {
        foreach (string role in new[] { "vaelor", "brannik", "lysera", "dorrin" })
        {
            var who = Who(role);
            var talks = TutorialWords.All.Where(t => t.Key.Role == role).ToList();
            Assert.NotEmpty(talks);
            Assert.All(talks.SelectMany(t => t.Value), p => Assert.InRange(p.Answers.Count, 1, who.Replies.Count));
            Assert.All(talks.SelectMany(t => t.Value).SelectMany(p => p.Answers.Select(a => a.Text).Append(p.Says)), t => Assert.False(string.IsNullOrWhiteSpace(t)));
        }
    }

    [Fact]
    public void The_words_travel_with_the_question()
    {
        var question = AscendiaCharacters.Question(38162, "Welcome.", [(49744, "What is Ascension?"), (49746, "1 = 1?")]);
        Assert.Equal(["Welcome.", "49744=What is Ascension?", "49746=1 = 1?"], question.DialogParams);
        Assert.Equal([49744, 49746], question.VisibleReplies.Select(r => r.ReplyId));
    }

    private static AscendiaCharacter Who(string role) => AscendiaCharacters.OnMap(Island.Map).Single(c => c.Role == role);

    private static string Shown(GameSession session)
        => System.Text.Json.JsonSerializer.Serialize(AscendiaTutorial.Hud(session), new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static TutorialPage Page(GameSession session) => session.State.Tutorial is { } at ? TutorialWords.Of(at.Role, at.Talk)[at.Page] : throw new InvalidOperationException("no talk");

    /// <summary>
    /// A click on one of them and all of what it has to say, to the end: Continue where nothing is asked, and these answers
    /// where something is, in this order.
    /// </summary>
    /// <param name="last">The talk it ends with.</param>
    private static async Task HearAsync(GameSession session, string role, string last, params string[] answers)
    {
        await AscendiaTutorial.TalkAsync(session, Who(role));
        int given = 0;
        string heard = "";
        for (int pages = 0; session.State.OpenActorDialogue != 0; pages++)
        {
            Assert.True(pages < 40, "the talk has no end");
            heard = session.State.Tutorial!.Talk;
            var offered = Page(session).Answers;
            Assert.Equal(offered.Count, session.State.LastNpcReplies.Count);
            string answer = offered[0].Text == TutorialWords.Continue ? TutorialWords.Continue : answers[given++];
            int nth = offered.ToList().FindIndex(a => a.Text == answer);
            Assert.True(nth >= 0, $"\"{answer}\" is not among {string.Join(", ", offered)}");
            long reply = session.State.LastNpcReplies[nth];
            Assert.True(await AscendiaTutorial.ReplyAsync(session, Who(role), reply));
            // A second click on the same answer does not answer the next page.
            if (offered.Count == 1 && session.State.LastNpcReplies.Count == 1) Assert.DoesNotContain(reply, session.State.LastNpcReplies);
        }
        Assert.Equal((last, answers.Length), (heard, given));
    }

    /// <summary>Brannik's fight, ended by the harness. Whether one of its monsters was Ascended.</summary>
    private static async Task<bool> FightAsync(GameSession session, bool won, params string[] answers)
    {
        using var scope = SessionContext.Push(session);
        await HearAsync(session, "brannik", AscendiaTutorial.Of(session.CharacterId).Step switch { AscendiaTutorial.FirstFight => "recruit", AscendiaTutorial.AscendedFight => "standing", _ => "awakened" }, answers);
        var fight = FightHandler.FightOf(session.CharacterId);
        Assert.NotNull(fight);
        Assert.Equal(AscendiaTutorial.Of(session.CharacterId).Step, fight.TutorialStep);
        Assert.Equal(fight.TutorialStep == AscendiaTutorial.FirstFight, Shown(session).Contains("Casting costs AP"));
        Assert.Equal([fight], FightHandler.FightsOnMap(Island.Map));
        var other = GameSession.SinSocket();
        other.State.CharacterId = Account + 200_000;
        using (SessionContext.Push(other)) Assert.Empty(FightHandler.FightsOnMap(Island.Map));
        bool ascended = fight.Todos.Any(f => f.Ascended != null);
        // The end screen shows what it leaves.
        var falls = AscendiaTutorial.Shown(fight, session).ToDictionary(f => f.Item, f => f.Count);
        Assert.Equal(fight.TutorialStep == AscendiaTutorial.AscendedFight ? 3 : 0, falls.GetValueOrDefault(Common));
        Assert.Equal(fight.TutorialStep == AscendiaTutorial.AwakenedFight ? 3 : 0, falls.GetValueOrDefault(Fragment));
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
