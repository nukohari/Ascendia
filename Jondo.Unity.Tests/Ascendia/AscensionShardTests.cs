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
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>Ascension Shards: what a fight pays, to whom and how often, ten into one, and that they are goods like any other.</summary>
[Collection("server rates")]
public sealed class AscensionShardTests : IDisposable
{
    private const long Me = 8_900_000_810, Partner = 8_900_000_811;
    private const int Common = 21829, Uncommon = 21830, Rare = 21831, Epic = 21832, Legendary = 21833;
    private static int Each => AscendiaBalance.Current.AscendedMonsters.ShardsForNext;
    private static long _nextFight = 7_720_000_000;

    private readonly ServerSettings _before = ServerSettings.Current;
    private readonly List<GameSession> _sessions = [];
    private readonly List<GameEvent> _sent = [];

    public AscensionShardTests()
    {
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = true });
        Clean();
    }

    public void Dispose()
    {
        ServerSettings.UseForTests(_before);
        foreach (var session in _sessions) SessionRegistry.Unregister(session);
        Clean();
    }

    private static void Clean()
    {
        Bank.Initialize();
        Sql($"DELETE FROM CharacterItems WHERE CharacterId IN ({Me}, {Partner}); DELETE FROM CharacterAscendia WHERE CharacterId IN ({Me}, {Partner});" +
            $"DELETE FROM BankItems WHERE AccountId IN ({Me}, {Partner}); DELETE FROM BankAccounts WHERE AccountId IN ({Me}, {Partner});");
    }

    // ─── The items ──────────────────────────────────────────────────────────────

    [Fact]
    public void Every_rarity_has_its_own_shard_and_every_shard_its_name()
    {
        var items = AscendiaItems.Parse(System.IO.File.ReadAllText(Paths.ContentFile(AscendiaItems.File))).ToDictionary(i => i.Id);
        var rarities = AscendiaBalance.Current.AscendedMonsters.Rarities;
        Assert.Equal([Common, Uncommon, Rare, Epic, Legendary], rarities.Select(r => r.Shard));
        Assert.All(rarities, r => Assert.Equal($"{r.Name} Ascension Shard", items[r.Shard].Name));
    }

    [Fact]
    public void An_item_takes_its_template_s_place_and_gives_it_back()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        Run("CREATE TABLE ItemTemplates (Id INTEGER PRIMARY KEY, NameId INTEGER, Type INTEGER, Data TEXT); CREATE TABLE Translations (Key TEXT PRIMARY KEY, Text TEXT);" +
            "CREATE TABLE AscendiaReplacedItems (Id INTEGER PRIMARY KEY, Type INTEGER, Data TEXT, NameId INTEGER, Name TEXT, DescriptionId INTEGER, Description TEXT);" +
            "INSERT INTO ItemTemplates VALUES (7, 70, 203, '{\"id\":7,\"typeId\":203,\"level\":1,\"nameId\":70,\"descriptionId\":71,\"m_flags\":1092}');" +
            "INSERT INTO Translations VALUES ('70', 'Old'), ('71', 'Older');");
        string before = Everything();

        AscendiaItems.Apply(db, [new(7, "New", "Newer", 15, 3, "")]);
        AscendiaItems.Apply(db, [new(7, "Newest", "Newer", 15, 4, "")]);
        Assert.Contains("15|", Everything());
        Assert.Contains("\"typeId\":15,\"level\":4,", Everything());
        Assert.Contains("\"m_flags\":1092", Everything());
        Assert.Contains("70=Newest;71=Newer", Everything());

        AscendiaItems.Apply(db, []);
        Assert.Equal(before, Everything());

        void Run(string sql) { using var c = db.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }
        string Everything()
        {
            using var c = db.CreateCommand();
            c.CommandText = "SELECT (SELECT group_concat(Id || '|' || Type || '|' || Data) FROM ItemTemplates) || (SELECT group_concat(Key || '=' || Text, ';') FROM Translations);";
            return (string)c.ExecuteScalar()!;
        }
    }

    // ─── The reward ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("normal", 1, 1), InlineData("awakened", 1, 2), InlineData("exalted", 1, 2), InlineData("mythic", 1, 2)]
    [InlineData("ascendant", 2, 2), InlineData("transcendent", 2, 3)]
    public void One_is_sure_and_the_difficulty_can_give_more(string difficulty, int unlucky, int lucky)
    {
        foreach (var (rarity, shard) in new[] { ("common", Common), ("uncommon", Uncommon), ("rare", Rare), ("epic", Epic), ("legendary", Legendary) })
        {
            var fight = Fight(difficulty, [rarity]);
            Assert.Equal([(shard, unlucky)], AscensionShards.Roll(fight, () => 99.999).Select(s => (s.Key, s.Value)));
            Assert.Equal([(shard, lucky)], AscensionShards.Roll(fight, () => 0).Select(s => (s.Key, s.Value)));
        }
    }

    [Theory]
    [InlineData("normal", 0), InlineData("awakened", .25), InlineData("exalted", .5), InlineData("mythic", .75), InlineData("ascendant", 1), InlineData("transcendent", 1.5)]
    public void The_extra_ones_come_as_often_as_the_difficulty_says(string difficulty, double extra)
    {
        const int rolls = 20_000;
        var fight = Fight(difficulty, ["common"]);
        var dice = new Random(4711);
        double average = Enumerable.Range(0, rolls).Average(_ => AscensionShards.Roll(fight, () => dice.NextDouble() * 100)[Common]);
        Assert.InRange(average, 1 + extra - .02, 1 + extra + .02);
    }

    [Fact]
    public void Every_Ascended_Monster_of_a_group_counts_and_the_ordinary_ones_do_not()
    {
        var fight = Fight("normal", ["common", "", "common", "legendary"]);
        Assert.Equal([(Common, 2), (Legendary, 1)], AscensionShards.Roll(fight, () => 0).Select(s => (s.Key, s.Value)).Order());
        Assert.Empty(AscensionShards.Roll(Fight("transcendent", [""]), () => 0));

        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = false });
        Assert.Empty(AscensionShards.Roll(fight, () => 0));
    }

    [Fact]
    public void Each_winner_has_his_own_and_whoever_left_has_none()
    {
        var (mine, theirs) = (Playing(Me), Playing(Partner));
        var fight = Fight("normal", ["rare"], Partner);
        FightHandler.PlanRewards(fight);
        Assert.Equal(1, FightHandler.RewardOf(fight, Me)!.Loot[Rare]);
        Assert.Equal(1, FightHandler.RewardOf(fight, Partner)!.Loot[Rare]);

        var left = Fight("normal", ["rare"], Partner);
        left.Gone.Add(Partner);
        FightHandler.PlanRewards(left);
        Assert.Equal(1, FightHandler.RewardOf(left, Me)!.Loot[Rare]);
        Assert.Null(FightHandler.RewardOf(left, Partner));
        Assert.Equal(0, InBag(Partner, Rare));
    }

    [Fact]
    public void A_level_1_character_gets_a_Legendary_one()
    {
        var me = Playing(Me);
        me.State.CharacterLevel = 1;
        var fight = Fight("normal", ["legendary"]);
        FightHandler.PlanRewards(fight);
        Assert.Equal(1, FightHandler.RewardOf(fight, Me)!.Loot[Legendary]);
    }

    [Fact]
    public void A_winner_whose_connection_is_lost_is_paid_in_his_bag_once()
    {
        Playing(Me);
        var fight = Fight("ascendant", ["epic"], Partner);
        FightHandler.PlanRewards(fight);
        Assert.Equal(2, InBag(Partner, Epic));

        // He is back while the fight still ends, and it is asked for him again.
        FightHandler.PlanRewards(fight);
        AscensionShards.PayAbsent(fight, Partner, () => 0);
        Assert.Empty(AscensionShards.PayLoot(fight, Partner, new Dictionary<int, int> { [Epic] = 2 }));
        Assert.Equal(2, InBag(Partner, Epic));
    }

    [Fact]
    public async Task However_often_and_from_wherever_it_is_asked_a_fight_pays_once()
    {
        var fight = Fight("normal", ["common"]);
        var shards = new Dictionary<int, int> { [Common] = 3, [Rare] = 1 };
        var answers = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => AscensionShards.PayLoot(fight, Me, shards))));
        Assert.Single(answers, a => a.Count > 0);
        Assert.Equal((3, 1), (InBag(Me, Common), InBag(Me, Rare)));

        // Another fight pays, onto the same stack.
        AscensionShards.PayLoot(Fight("normal", ["common"]), Me, shards);
        Assert.Equal((6, 2, 2L), (InBag(Me, Common), InBag(Me, Rare), Count($"SELECT COUNT(*) FROM CharacterItems WHERE CharacterId = {Me}")));
    }

    [Fact]
    public void A_payment_that_fails_leaves_nothing_and_can_be_tried_again()
    {
        var fight = Fight("normal", ["common"]);
        var shards = new Dictionary<int, int> { [Common] = 1, [Rare] = 1 };
        Sql($"CREATE TRIGGER ShardsFail BEFORE INSERT ON CharacterItems WHEN NEW.CharacterId = {Me} AND NEW.Gid = {Rare} BEGIN SELECT RAISE(ABORT, 'full'); END;");
        try { Assert.Empty(AscensionShards.PayLoot(fight, Me, shards)); }
        finally { Sql("DROP TRIGGER ShardsFail;"); }
        Assert.Equal((0, 0), (InBag(Me, Common), InBag(Me, Rare)));

        Assert.Equal(2, AscensionShards.PayLoot(fight, Me, shards).Count);
        Assert.Equal((1, 1), (InBag(Me, Common), InBag(Me, Rare)));
    }

    // ─── Ten into one ───────────────────────────────────────────────────────────

    [Fact]
    public void Enough_of_a_rarity_always_make_one_of_the_next()
    {
        var me = Playing(Me);
        Give(me, Common, Each * Each * Each * Each);
        foreach (string name in new[] { "Common", "uncommon", "RARE", "epic" }) Assert.Contains("became", Say(name));
        Assert.Equal([0, 0, 0, 0, 1], Held(me));
        Assert.Contains("the last ones", Say("legendary"));
        Assert.Equal([0, 0, 0, 0, 1], Held(me));
    }

    [Fact]
    public void As_many_as_asked_are_made_and_the_rest_stays()
    {
        var me = Playing(Me);
        Give(me, Common, 3 * Each - 3);
        Give(me, Common, 8);
        Assert.Equal($"{Each} Common shards became 1 Uncommon.", Say("common 1"));
        Assert.Equal([2 * Each + 5, 1, 0, 0, 0], Held(me));
        Assert.Contains(_sent, e => e is ObjectAddedEvent);
        Assert.Equal($"{2 * Each} Common shards became 2 Uncommon.", Say("common"));
        Assert.Equal([5, 3, 0, 0, 0], Held(me));
        Assert.Equal($"It takes {Each} Common shards to make one Uncommon shard. You have 5.", Say("common"));
        Assert.Contains("whole number", Say("common 0"));
        Assert.Contains("no \"golden\" shards", Say("golden"));
        Assert.StartsWith("Your Ascension Shards: 5 Common, 3 Uncommon, 0 Rare", Say(""));
        Assert.Equal([5, 3, 0, 0, 0], Held(me));
    }

    [Fact]
    public void Shards_with_an_effect_on_them_stay_as_they_are()
    {
        var me = Playing(Me);
        Give(me, Common, Each - 1);
        Give(me, Common, 500, "[[981,0,0,0]]");
        Assert.Contains($"You have {Each - 1}", Say("common"));
        AscensionShards.PayLoot(Fight("normal", ["common"]), Me, new Dictionary<int, int> { [Common] = 1 });
        Assert.Equal(1L, Count($"SELECT COUNT(*) FROM CharacterItems WHERE CharacterId = {Me} AND Quantity = 500"));
        Assert.Equal(1L, Count($"SELECT COUNT(*) FROM CharacterItems WHERE CharacterId = {Me} AND Quantity = {Each}"));
    }

    [Fact]
    public void Nothing_is_made_during_a_fight_or_an_exchange_nor_from_what_is_no_longer_there()
    {
        var me = Playing(Me);
        Give(me, Common, Each);
        me.State.IsInFight = true;
        Assert.Contains("during a fight", Say("common"));
        me.State.IsInFight = false;
        me.State.TaxCollectorExchange = "open";
        Assert.Contains("Finish your exchange", Say("common"));
        me.State.TaxCollectorExchange = null;

        Sql($"UPDATE CharacterItems SET Quantity = 4 WHERE CharacterId = {Me};");
        Assert.Contains("Try again", Say("common"));
        Assert.Equal((4, 0), (InBag(Me, Common), InBag(Me, Uncommon)));
    }

    [Fact]
    public async Task Pressing_twice_at_once_makes_one()
    {
        var me = Playing(Me);
        Give(me, Common, Each);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => AscensionShards.Change(Me, new Dictionary<int, int> { [Common] = -Each, [Uncommon] = 1 }))));
        Assert.Equal((0, 1), (InBag(Me, Common), InBag(Me, Uncommon)));
    }

    [Fact]
    public void The_window_is_told_what_he_has()
    {
        var me = Playing(Me);
        Give(me, Rare, 12);
        var shards = JsonSerializer.SerializeToElement(ControlApi.HudOf(me, "")).GetProperty("shards");
        Assert.Equal(Each, shards.GetProperty("each").GetInt32());
        Assert.Equal([("common", 0, "Uncommon"), ("uncommon", 0, "Rare"), ("rare", 12, "Epic"), ("epic", 0, "Legendary"), ("legendary", 0, "")],
            shards.GetProperty("list").EnumerateArray().Select(s => (s.GetProperty("id").GetString()!, s.GetProperty("held").GetInt32(), s.GetProperty("next").GetString()!)));
    }

    // ─── Goods like any other ───────────────────────────────────────────────────

    [Fact]
    public async Task They_are_traded_to_another_player()
    {
        var (me, other) = (Playing(Me), Playing(Partner));
        long uid = Give(me, Rare, 12);
        await TradeHandler.RequestAsync(me, Partner);
        using (SessionContext.Push(other)) await TradeHandler.AcceptAsync();
        Assert.Contains("Finish your exchange", Say("rare"));
        await TradeHandler.MoveAsync(me, 5, uid);
        await TradeHandler.ReadyAsync(me, true);
        await TradeHandler.ReadyAsync(other, true);
        Assert.Equal((7, 5), (InBag(Me, Rare), InBag(Partner, Rare)));
        Assert.Equal((7, 5), (AscensionShards.Held(me, Rare), AscensionShards.Held(other, Rare)));
    }

    [Fact]
    public async Task They_go_into_the_bank_and_come_back_as_they_were()
    {
        var me = Playing(Me);
        long uid = Give(me, Common, 25);
        var stored = await Bank.DepositAsync(Me, Me, uid, 20);
        Assert.Equal((20, 5), (stored!.InBank.Quantity, InBag(Me, Common)));
        await Bank.WithdrawAsync(Me, Me, stored.InBank.Uid, 20);
        Assert.Equal(25, InBag(Me, Common));
        // Still plain, so still good for the next rarity.
        Assert.NotNull(AscensionShards.Change(Me, new Dictionary<int, int> { [Common] = -20, [Uncommon] = 2 }));
    }

    [Fact]
    public async Task They_are_sold_on_the_resources_marketplace()
    {
        Marketplaces.Initialize();
        MarketplaceListings.Initialize();
        MarketplaceListings.EraseAccount(Me);
        var me = Playing(Me);
        me.State.MapId = 191104004;
        me.State.Kamas = 10_000;
        using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString)) { db.Open(); DatabaseManager.MoveScrollsOutOfTheBase(db); }
        long uid = Give(me, Legendary, 11);
        try
        {
            Assert.True(Marketplaces.TryGet(ResourcesHouse, out var house));
            Assert.Contains(DatabaseManager.GetItemTemplateType(Legendary), house.ItemTypes);
            await MarketplaceHandler.OpenAsync(me, Counter, Marketplaces.Skill);
            using (SessionContext.Push(me))
                Assert.True(await MarketplaceHandler.ModeAsync(me, new(MarketplaceProtocol.SellAction, 191104004, (int)MarketplaceProtocol.NoNpc)));
            var result = await GameNodeProxy.DispatchPacketAsync(me, new GameCodec().Encode(new(new ExchangeObjectMovePricedRequest(5_000, checked((int)uid), 10), 1)),
                new GameEntryService(me, new GameEntryBackend()), () => throw new InvalidOperationException());
            Assert.Equal(GameEntryResult.Handled, result);
            var lot = Assert.Single(MarketplaceListings.OfAccount(ResourcesHouse, Me));
            Assert.Equal((Legendary, 10, 5_000L), (lot.Gid, lot.Quantity, lot.Price));
            Assert.Equal(1, InBag(Me, Legendary));
        }
        finally { MarketplaceListings.EraseAccount(Me); }
    }

    private const int ResourcesHouse = 1261, Counter = 515220;

    // ─── The scene ──────────────────────────────────────────────────────────────

    private static FightInstance Fight(string difficulty, string[] monsters, params long[] partners)
    {
        AscendiaStore.SaveDifficulty(Me, difficulty);
        var fight = new FightInstance(++_nextFight, 1);
        foreach (long id in partners.Prepend(Me)) fight.AddPlayer(new Fighter { Id = id, Level = 100, MaxHP = 1000, CurrentHP = 1000 });
        for (int i = 0; i < monsters.Length; i++)
            fight.AddMonster(new Fighter
            {
                Id = -1 - i, Level = 10, MaxHP = 100, CurrentHP = 100, IsMonster = true, MonsterId = 31, GradeIndex = 0, XpReward = 10,
                Ascended = monsters[i].Length == 0 ? null : new(monsters[i], 1, 1, []),
            });
        WorldDifficulty.OnFightCreated(fight, Me);
        foreach (var monster in fight.Rojo) monster.CurrentHP = 0;
        return fight;
    }

    private GameSession Playing(long id)
    {
        var codec = new GameCodec();
        var session = new GameSession(codec, packet => { lock (_sent) _sent.Add((GameEvent)codec.Decode(packet).Content); return Task.CompletedTask; });
        session.BindAccount(id, 1);
        session.State.CharacterId = id;
        session.State.CharacterLevel = 100;
        session.State.MapId = 191105026;
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        _sessions.Add(session);
        return session;
    }

    private static long Give(GameSession session, int gid, int quantity, string effects = "[]")
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, session.CharacterId, gid, quantity, Equipment.Bag, effects));
        Equipment.Add(session, uid, gid, quantity, Equipment.Bag, effects);
        return uid;
    }

    private static string Say(string text) => AscendiaCommands.Shards(new ModCommandRequest(Me, Me, 0, text, "en"));

    /// <summary>What he holds of each, which must be the same in his session and in the database.</summary>
    private static int[] Held(GameSession session)
    {
        int[] all = [Common, Uncommon, Rare, Epic, Legendary];
        var held = all.Select(s => AscensionShards.Held(session, s)).ToArray();
        Assert.Equal(all.Select(s => InBag(session.CharacterId, s)), held);
        return held;
    }

    private static int InBag(long character, int gid)
        => (int)Count($"SELECT COALESCE(SUM(Quantity), 0) FROM CharacterItems WHERE CharacterId = {character} AND Gid = {gid} AND Position = {Equipment.Bag}");

    private static long Count(string sql)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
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
