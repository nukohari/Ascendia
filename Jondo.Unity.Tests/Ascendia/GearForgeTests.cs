using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>Ascended gear: forged from a normal piece at one character's table, and sold for shards at another's.</summary>
[Collection("server rates")]
public sealed class GearForgeTests : IDisposable
{
    private const long Me = 8_900_000_850, Map = 191105026;
    private const int Common = 21829, Rare = 21831, Legendary = 21833, SmallRing = 787, Resource = 303;
    private const int Vitality = 125, Strength = 118, ActionPoints = 111, LessStrength = 157, FireDamage = 99;

    private readonly ServerSettings _before = ServerSettings.Current;
    private readonly List<GameSession> _sessions = [];
    private readonly List<GameEvent> _sent = [];

    private static readonly AscendiaCharacter Smith = new("Smith", Map, 258, 1, 4235, 740943, "{1}", "forge") { ContextId = -960001 },
        Aguria = new("Aguria", Map, 259, 1, 4235, 740943, "{1}", "gear") { ContextId = -960002 };

    public GearForgeTests()
    {
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = true });
        AscendiaCharacters.UseForTests([Smith, Aguria]);
        Sql($"DELETE FROM CharacterItems WHERE CharacterId = {Me};");
    }

    public void Dispose()
    {
        ServerSettings.UseForTests(_before);
        AscendiaCharacters.UseForTests(null);
        foreach (var session in _sessions) SessionRegistry.Unregister(session);
        Sql($"DELETE FROM CharacterItems WHERE CharacterId = {Me};");
    }

    [Fact]
    public async Task Any_recipe_of_the_balance_file_is_made_there_from_plain_materials()
    {
        var before = AscendiaBalance.Current;
        var spark = before.Forge.Recipes.Single(r => r.Id == "spark");
        AscendiaBalance.UseForTests(new AscendiaBalance
        {
            AscendedMonsters = before.AscendedMonsters,
            Forge = new ForgeFigures { Dofus = before.Forge.Dofus, Gear = before.Forge.Gear, Recipes = [spark, new ForgeRecipe("later", spark.Makes, [new(Resource, 4), new(Rare, 10)])] },
        });
        try
        {
            var me = Playing();
            Give(me, Rare, 25);
            Give(me, Resource, 9);
            for (int made = 1; made <= 2; made++)
            {
                await Counter.Of("forge")!.OpenAsync(me, Smith);
                await NpcBarterHandler.MoveAsync(me, 4, Uid(me, Resource));
                Assert.Empty(me.State.Barter!.Offer);
                await NpcBarterHandler.MoveAsync(me, 10, Uid(me, Rare));
                Assert.Equal([(spark.Makes, 1)], me.State.Barter.Offer);
                await NpcBarterHandler.ReadyAsync(me, true);
                Assert.Equal((made, 9 - 4 * made, 25 - 10 * made), (Equipment.HowMany(me, spark.Makes), Equipment.HowMany(me, Resource), Equipment.HowMany(me, Rare)));
            }
        }
        finally { AscendiaBalance.UseForTests(before); }
    }

    [Fact]
    public async Task A_piece_and_its_shards_become_the_piece_Ascended_as_the_table_showed_it()
    {
        var me = Playing();
        var ring = Piece(me, "[[125,40,0,0],[118,10,0,0],[111,1,0,0],[157,5,0,0]]");
        Give(me, Rare, 230);
        await Counter.Of("forge")!.OpenAsync(me, Smith);
        await NpcBarterHandler.MoveAsync(me, 1, ring);
        await NpcBarterHandler.MoveAsync(me, 199, Uid(me, Rare));
        Assert.Empty(me.State.Barter!.Offer);
        await NpcBarterHandler.MoveAsync(me, 31, Uid(me, Rare));
        Assert.Equal([(SmallRing, 1)], me.State.Barter.Offer);
        var shown = _sent.OfType<ExchangeObjectsAddedEvent>().Last(e => e.Remote).Objects.Single().Item;
        Assert.Contains(shown.Effects, e => e.EffectCase is ObjectEffectCaseValueString { Value: "Rare Ascended" });
        await NpcBarterHandler.ReadyAsync(me, true);

        Assert.Null(me.State.Barter);
        Equipment.LoadFrom(me);
        var piece = Equipment.All(me).Single(i => i.Template == SmallRing);
        // 40 and 10 with 15% more; the AP and what it takes away are as they were.
        Assert.Equal((46, 12, 1, 5), (Gives(piece, Vitality), Gives(piece, Strength), Gives(piece, ActionPoints), Gives(piece, LessStrength)));
        Assert.Equal("rare", GearForge.TierOf(piece.Effects)!.Rarity);
        Assert.Equal(30, Held(me, Rare));
        Assert.Equal((46, 15), (piece.Effects.Single(e => e.Effect == Vitality).Sheet, Percent("rare")));
    }

    [Fact]
    public async Task A_piece_is_forged_once_and_only_gear_with_shards_goes_on_the_table()
    {
        var me = Playing();
        var ring = Piece(me, "[[125,40,0,0]]");
        Give(me, Common, 400);
        await Forge(me, ring, Common, 200);
        long forged = Uid(me, SmallRing);
        await Counter.Of("forge")!.OpenAsync(me, Smith);
        await NpcBarterHandler.MoveAsync(me, 1, forged);
        Give(me, Resource, 1);
        await NpcBarterHandler.MoveAsync(me, 1, Uid(me, Resource));
        await NpcBarterHandler.MoveAsync(me, 1, Piece(me, "[]"));
        Assert.Empty(me.State.Barter!.Laid);
        await NpcBarterHandler.CloseAsync(me);
        Assert.Equal(200, Held(me, Common));
    }

    [Fact]
    public async Task Two_pieces_or_two_rarities_at_once_are_not_forged()
    {
        var me = Playing();
        var (one, two) = (Piece(me, "[[125,40,0,0]]"), Piece(me, "[[125,30,0,0]]"));
        Give(me, Common, 200);
        Give(me, Rare, 200);
        await Counter.Of("forge")!.OpenAsync(me, Smith);
        await NpcBarterHandler.MoveAsync(me, 1, one);
        await NpcBarterHandler.MoveAsync(me, 200, Uid(me, Common));
        Assert.Single(me.State.Barter!.Offer);
        await NpcBarterHandler.MoveAsync(me, 200, Uid(me, Rare));
        Assert.Empty(me.State.Barter.Offer);
        await NpcBarterHandler.MoveAsync(me, -200, Uid(me, Rare));
        await NpcBarterHandler.MoveAsync(me, 1, two);
        Assert.Empty(me.State.Barter.Offer);
    }

    [Fact]
    public async Task One_of_a_stack_is_forged_and_the_others_stay_as_they_were()
    {
        var me = Playing();
        var ring = Piece(me, "[[125,40,0,0]]", 3);
        Give(me, Legendary, 50);
        await Forge(me, ring, Legendary, 50);
        Equipment.LoadFrom(me);
        var rings = Equipment.All(me).Where(i => i.Template == SmallRing).OrderBy(i => i.Quantity).ToList();
        Assert.Equal([(1, 52L), (2, 40L)], rings.Select(r => (r.Quantity, Gives(r, Vitality))));
        Assert.Equal(0, Held(me, Legendary));
    }

    [Fact]
    public async Task Aguria_gives_less_than_every_piece_cost_and_takes_only_Ascended_ones()
    {
        var me = Playing();
        Give(me, Common, 400);
        Give(me, Legendary, 50);
        foreach (var (shard, count) in new[] { (Common, 200), (Common, 200), (Legendary, 50) }) await Forge(me, Piece(me, "[[125,40,0,0]]"), shard, count);
        long plain = Piece(me, "[[125,40,0,0]]");

        await Counter.Of("gear")!.OpenAsync(me, Aguria);
        await NpcBarterHandler.MoveAsync(me, 1, plain);
        Assert.Empty(me.State.Barter!.Laid);
        foreach (var piece in Equipment.All(me).Where(i => GearForge.TierOf(i.Effects) != null).ToList()) await NpcBarterHandler.MoveAsync(me, 1, piece.Uid);
        Assert.Equal([(Common, 200), (Legendary, 25)], me.State.Barter.Offer);
        await NpcBarterHandler.ReadyAsync(me, true);
        Equipment.LoadFrom(me);
        Assert.Equal((200, 25, plain), (Held(me, Common), Held(me, Legendary), Equipment.All(me).Single(i => i.Template == SmallRing).Uid));
        Assert.All(AscendiaBalance.Current.Forge.Gear, t => Assert.True(t.Refund < t.Cost));
    }

    [Fact]
    public async Task Shards_laid_in_two_goes_are_one_stack_and_just_the_cost_is_taken()
    {
        var me = Playing();
        long ring = Piece(me, "[[125,40,0,0]]");
        Give(me, Common, 500);
        long shards = Uid(me, Common);
        await Counter.Of("forge")!.OpenAsync(me, Smith);
        await NpcBarterHandler.MoveAsync(me, 20, shards);
        await NpcBarterHandler.MoveAsync(me, 1, ring);
        await NpcBarterHandler.MoveAsync(me, 180, shards);
        await NpcBarterHandler.MoveAsync(me, -5, shards);
        await NpcBarterHandler.MoveAsync(me, 5, shards);
        // Added once; from then on the stack that is there changes.
        Assert.Equal([20], _sent.OfType<ExchangeObjectsAddedEvent>().Where(e => !e.Remote).SelectMany(e => e.Objects).Where(o => o.Item.Gid == Common).Select(o => o.Item.Quantity));
        Assert.Equal([200, 195, 200], _sent.OfType<ExchangeObjectsModifiedEvent>().Where(e => !e.Remote).Select(e => e.Objects.Single().Item.Quantity));
        Assert.All(_sent.OfType<ExchangeObjectsModifiedEvent>(), e => Assert.Equal(shards, e.Objects.Single().Item.Uid));
        await NpcBarterHandler.ReadyAsync(me, true);
        Equipment.LoadFrom(me);
        Assert.Equal((300, "common"), (Held(me, Common), GearForge.TierOf(Equipment.All(me).Single(i => i.Template == SmallRing).Effects)!.Rarity));
    }

    [Fact]
    public async Task Asked_many_times_at_once_a_piece_is_paid_once()
    {
        var me = Playing();
        Give(me, Common, 200);
        await Forge(me, Piece(me, "[[125,40,0,0]]"), Common, 200);
        var piece = Equipment.All(me).Single(i => i.Template == SmallRing);
        var made = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Counter.Of("gear")!.MakeAsync(me, [(piece, 1)]))));
        Assert.Single(made, m => m != null);
        Equipment.LoadFrom(me);
        Assert.Equal(100, Held(me, Common));
    }

    [Fact]
    public async Task A_piece_put_on_meanwhile_is_not_forged()
    {
        var me = Playing();
        var ring = Piece(me, "[[125,40,0,0]]");
        Give(me, Common, 200);
        await Counter.Of("forge")!.OpenAsync(me, Smith);
        await NpcBarterHandler.MoveAsync(me, 1, ring);
        await NpcBarterHandler.MoveAsync(me, 200, Uid(me, Common));
        Sql($"UPDATE CharacterItems SET Position = 2 WHERE CharacterId = {Me} AND Uid = {ring};");
        await NpcBarterHandler.ReadyAsync(me, true);
        Equipment.LoadFrom(me);
        Assert.Equal((200, 40), (Held(me, Common), Gives(Equipment.All(me).Single(i => i.Template == SmallRing), Vitality)));
    }

    [Fact]
    public void A_weapon_strikes_harder_and_a_bound_piece_stays_bound()
    {
        var tier = AscendiaBalance.Current.Forge.Gear.Single(t => t.Rarity == "epic");
        var forged = GearForge.Forged(Equipment.ParseEffects("[[99,0,20,31],[981,0,0,0]]"), tier);
        var blow = forged.Single(e => e.Effect == FireDamage);
        Assert.Equal((24, 37), (blow.DiceNum, blow.DiceSide));
        Assert.True(ItemBinding.CharacterOnly(forged));
    }

    [Fact]
    public async Task The_window_ascends_a_worn_piece_where_it_is_and_one_of_the_bag_apart()
    {
        var me = Playing();
        long worn = Piece(me, "[[125,40,0,0],[111,1,0,0]]"), stack = Piece(me, "[[118,10,0,0]]", 2);
        Give(me, Common, 450);
        Sql($"UPDATE CharacterItems SET Position = 2 WHERE CharacterId = {Me} AND Uid = {worn};");
        Equipment.LoadFrom(me);
        var gear = Window(me, worn).GetProperty("gear");
        Assert.Equal([(worn, true, 1), (stack, false, 2)], gear.GetProperty("pieces").EnumerateArray()
            .Select(p => (p.GetProperty("uid").GetInt64(), p.GetProperty("worn").GetBoolean(), p.GetProperty("count").GetInt32())));
        var lines = gear.GetProperty("piece").GetProperty("lines").EnumerateArray().ToList();
        // What it would be is what it becomes, and the AP is not among what grows.
        Assert.Equal(("40", "42", 5), (lines[0].GetProperty("now").GetString(), lines[0].GetProperty("then")[0].GetString(), lines[0].GetProperty("then").GetArrayLength()));
        Assert.Equal(("1", 0), (lines[1].GetProperty("now").GetString(), lines[1].GetProperty("then").GetArrayLength()));

        Assert.True((await GearForge.ForgeAsync(me, worn, "common")).Done);
        Assert.True((await GearForge.ForgeAsync(me, stack, "common")).Done);
        Equipment.LoadFrom(me);
        var piece = Equipment.ByUid(me, worn)!;
        Assert.Equal((2, 42L, "common", 50), (piece.Position, Gives(piece, Vitality), GearForge.TierOf(piece.Effects)!.Rarity, Held(me, Common)));
        Assert.Equal([(1, 10L), (1, 11L)], Equipment.All(me).Where(i => i.Template == SmallRing && i.Uid != worn).Select(i => (i.Quantity, Gives(i, Strength))).Order());
        // Ascended ones can't be chosen any more.
        Assert.Equal(stack, Window(me, worn).GetProperty("gear").GetProperty("pieces").EnumerateArray().Single().GetProperty("uid").GetInt64());
    }

    [Fact]
    public async Task The_window_takes_nothing_for_a_piece_it_does_not_ascend()
    {
        var me = Playing();
        long ring = Piece(me, "[[125,40,0,0]]"), plain = Piece(me, "[]");
        Give(me, Common, 400);
        Give(me, Rare, 199);
        foreach (var (uid, rarity) in new[] { (ring, "rare"), (ring, "wrong"), (plain, "common"), (12345L, "common") }) Assert.False((await GearForge.ForgeAsync(me, uid, rarity)).Done);
        me.State.IsInFight = true;
        Assert.False((await GearForge.ForgeAsync(me, ring, "common")).Done);
        me.State.IsInFight = false;
        // Worn, and changed meanwhile by somebody else's hand.
        Equipment.ByUid(me, ring)!.Position = 2;
        Sql($"UPDATE CharacterItems SET Position = 2, Effects = '[[125,1,0,0]]' WHERE CharacterId = {Me} AND Uid = {ring};");
        Assert.False((await GearForge.ForgeAsync(me, ring, "common")).Done);
        Equipment.LoadFrom(me);
        Assert.Equal((400, 199, 1L), (Held(me, Common), Held(me, Rare), Gives(Equipment.ByUid(me, ring)!, Vitality)));
        Sql($"UPDATE CharacterItems SET Effects = '[ [125, 40, 0, 0] ]' WHERE CharacterId = {Me} AND Uid = {ring};");
        Equipment.LoadFrom(me);
        Assert.True((await GearForge.ForgeAsync(me, ring, "common")).Done);
        Assert.False((await GearForge.ForgeAsync(me, ring, "common")).Done);
        Assert.Equal(200, Held(me, Common));
    }

    [Theory]
    [InlineData("#1{{~1~2 to }}#2 Vitality", "Vitality", "12", "7 to 12")]
    [InlineData("-#1{{~1~2 to }}#2 AP", "AP", "-12", "-7 to -12")]
    [InlineData("-#1{{~1~2 a -}}#2% resistencia al fuego", "Resistencia al fuego", "-12%", "-7 a -12%")]
    [InlineData("#1{{~1~2 to }}#2% Critical", "Critical", "12%", "7 to 12%")]
    [InlineData("#1{{~1~2 to }}#2 Heal{{~ps}}{{~zs}}", "Heals", "12", "7 to 12")]
    [InlineData("#1{{~1~2 to }}#2 Fire damage", "Fire damage", "12", "7 to 12")]
    public void A_line_is_named_and_figured_by_the_games_own_text(string text, string name, string rolled, string blow)
    {
        var words = EffectWords.From(text)!;
        Assert.Equal((name, rolled, blow), (words.Name, EffectWords.FigureOf(words, new(1, 12, 0, 0)), EffectWords.FigureOf(words, new(1, 0, 7, 12))));
    }

    [Theory]
    [InlineData("#4")]
    [InlineData("#3 (#2)")]
    [InlineData("#2% #1 Damage")]
    [InlineData("Teleports")]
    [InlineData("")]
    public void A_text_that_is_no_figure_has_no_words(string text) => Assert.Null(EffectWords.From(text));

    private static JsonElement Window(GameSession me, long piece) => JsonSerializer.SerializeToElement(ForgeWindow.Of(me, new(true, ""), piece));

    private static int Percent(string rarity) => AscendiaBalance.Current.Forge.Gear.Single(t => t.Rarity == rarity).Percent;

    private static async Task Forge(GameSession me, long piece, int shard, int count)
    {
        await Counter.Of("forge")!.OpenAsync(me, Smith);
        await NpcBarterHandler.MoveAsync(me, 1, piece);
        await NpcBarterHandler.MoveAsync(me, count, Uid(me, shard));
        await NpcBarterHandler.ReadyAsync(me, true);
        Assert.Null(me.State.Barter);
        Equipment.LoadFrom(me);
    }

    private static long Gives(Equipment.Item item, int effect) => item.Effects.Where(e => e.Effect == effect).Sum(e => e.Value);
    private static long Uid(GameSession me, int template) => Equipment.All(me).First(i => i.Template == template).Uid;
    private static int Held(GameSession me, int shard) => AscensionShards.Held(me, shard);

    private static long Piece(GameSession me, string effects, int count = 1)
    {
        var stacks = AscensionShards.Change(Me, [new AscensionShards.Move(SmallRing, count, effects, Apart: true)])!;
        AscensionShards.Remember(me, stacks);
        return stacks[0].Uid;
    }

    private static void Give(GameSession me, int item, int quantity) => AscensionShards.Remember(me, AscensionShards.Change(Me, new Dictionary<int, int> { [item] = quantity })!);

    private GameSession Playing()
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, packet => { lock (_sent) _sent.Add((GameEvent)codec.Decode(packet).Content); return Task.CompletedTask; });
        session.BindAccount(Me, 1);
        session.State.CharacterId = Me;
        session.State.CharacterLevel = 200;
        session.State.MapId = Map;
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        _sessions.Add(session);
        return session;
    }

    private static void Sql(string sql)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
