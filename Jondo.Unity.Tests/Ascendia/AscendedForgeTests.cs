using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The Ascended Forge: the tutorial's gifts, the Spark Dofus made from them, and its ranks.</summary>
[Collection("server rates")]
public sealed class AscendedForgeTests : IDisposable
{
    private const long Me = 8_900_000_840;
    private const int Common = 21829, Uncommon = 21830, Spark = 21834, Fragment = 21835, Core = 21836, Egg = 21837, Cra = 9, Vitality = 11;

    private readonly ServerSettings _before = ServerSettings.Current;
    private readonly List<GameSession> _sessions = [];

    public AscendedForgeTests()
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
        foreach (string table in new[] { "CharacterItems", "CharacterSpellSlots", "CharacterSpellEnhancements", "CharacterAscendiaMarks" })
            Sql($"DELETE FROM {table} WHERE CharacterId = {Me};");
    }

    [Fact]
    public async Task The_gift_is_given_once_and_bound()
    {
        var me = Playing();
        var given = await AtOnce(me, () => AscendedForge.GiveAsync(me, "tutorial-materials"));
        Assert.All(given, g => Assert.True(g.Done));
        Assert.True(AscendedForge.HasHad(Me, "tutorial-materials"));
        Assert.False(AscendedForge.HasHad(Me, "tutorial-shard"));
        await Lesson(me);
        Assert.Equal([1, 3, 1, 1], new[] { Common, Fragment, Core, Egg }.Select(InBag));
        Assert.All(Equipment.All(me), i => Assert.True(ItemBinding.CharacterOnly(i.Effects) && ItemBinding.BlocksTransfer(i.Effects, DateTimeOffset.UtcNow)));
        // A bound shard is not money: it does not count towards what shards buy.
        Assert.Equal(0, AscensionShards.Held(me, Common));
    }

    [Fact]
    public async Task What_was_lost_of_it_is_given_again_until_the_Dofus_is_made()
    {
        var me = Playing();
        await Lesson(me);
        Sql($"DELETE FROM CharacterItems WHERE CharacterId = {Me} AND Gid = {Egg};");
        Equipment.LoadFrom(me);
        await AtOnce(me, () => AscendedForge.GiveAsync(me, "tutorial-materials"));
        Assert.Equal((3, 1, 1), (InBag(Fragment), InBag(Core), InBag(Egg)));
        Assert.True((await AscendedForge.CraftAsync(me, "spark")).Done);
        await Lesson(me);
        Assert.Equal((0, 0, 0, 0), (InBag(Fragment), InBag(Core), InBag(Egg), InBag(Common)));
    }

    [Fact]
    public async Task The_Spark_Dofus_is_made_once_from_the_gift_and_bound()
    {
        var me = Playing();
        Assert.Contains("3 ", (await AscendedForge.CraftAsync(me, "spark")).Said);
        Give(me, Common, 5);
        await Lesson(me);
        var made = await AtOnce(me, () => AscendedForge.CraftAsync(me, "spark"));
        Assert.Contains(made, m => m.Said.StartsWith("You made"));
        // The bound shard went, not one that could be traded.
        Assert.Equal([5, 0, 0, 0, 1], new[] { Common, Fragment, Core, Egg, Spark }.Select(InBag));
        Assert.Equal(5, AscensionShards.Held(me, Common));

        var dofus = Assert.Single(AscendedForge.Carried(me));
        Assert.Equal(1, AscendedForge.RankOf(dofus));
        Assert.True(ItemBinding.CharacterOnly(dofus.Effects));
        Assert.Equal((25, 5, 5), (Gives(dofus, 125), Gives(dofus, 118), Gives(dofus, 176)));

        // Even with everything it takes, there is no second.
        foreach (var (item, count) in new[] { (Fragment, 3), (Core, 1), (Egg, 1) }) Give(me, item, count);
        Assert.Contains("already made", (await AscendedForge.CraftAsync(me, "spark")).Said);
        Assert.Equal(3, InBag(Fragment));
    }

    [Fact]
    public async Task Shards_raise_it_in_place_to_its_last_rank_and_it_stays_bound()
    {
        var me = Playing();
        me.State.CharacterLevel = 1;
        await Lesson(me);
        await AscendedForge.CraftAsync(me, "spark");
        long uid = AscendedForge.Carried(me).Single().Uid;
        Give(me, Common, 199);
        Assert.Contains("200 Common", (await AscendedForge.UpgradeAsync(me, uid)).Said);
        Give(me, Common, 201);
        Give(me, Uncommon, 500);

        // Asked at once, each rank is paid once: those that come too late change nothing.
        var raised = (await AtOnce(me, () => AscendedForge.UpgradeAsync(me, uid))).Count(r => r.Done);
        Assert.Equal(2, raised);
        Assert.Equal((200, 300), (InBag(Common), InBag(Uncommon)));
        Assert.Contains("highest", (await AscendedForge.UpgradeAsync(me, uid)).Said);

        // As the next login reads it.
        Equipment.LoadFrom(me);
        var dofus = Assert.Single(AscendedForge.Carried(me));
        Assert.Equal((uid, 3, 75, 15), (dofus.Uid, AscendedForge.RankOf(dofus), Gives(dofus, 125), Gives(dofus, 126)));
        Assert.True(ItemBinding.CharacterOnly(dofus.Effects));
        Assert.Null(AscendedForge.NextCost(dofus));
    }

    [Fact]
    public async Task Worn_it_can_be_raised_too_and_the_character_has_the_new_figures()
    {
        var me = Playing();
        await Lesson(me);
        await AscendedForge.CraftAsync(me, "spark");
        var dofus = AscendedForge.Carried(me).Single();
        Assert.True(Equipment.MayGoIn(Spark, 9), "the Spark Dofus does not go where Dofus go");
        Sql($"UPDATE CharacterItems SET Position = 9 WHERE CharacterId = {Me} AND Uid = {dofus.Uid};");
        Equipment.Move(me, dofus.Uid, 9);
        Give(me, Common, 200);
        Assert.True((await AscendedForge.UpgradeAsync(me, dofus.Uid)).Done);
        Assert.Equal(50, Equipment.Bonuses(me)[Vitality]);
        Assert.Equal(9, AscendedForge.Carried(me).Single().Position);
    }

    [Fact]
    public async Task The_Infernal_Dofus_is_made_from_the_bosses_cards_and_raised_to_its_fifth_rank()
    {
        const int infernal = 21840, finalDamage = 107;
        var me = Playing();
        int[] cards = [21841, 21842, 21843];
        foreach (int card in cards) Give(me, card, 3);
        Give(me, Common, 199);
        Assert.Contains("you still need 1 ", (await AscendedForge.CraftAsync(me, "infernal")).Said);
        Give(me, Common, 201);
        // Not once: each set of cards makes another, and it can be traded.
        Assert.True((await AscendedForge.CraftAsync(me, "infernal")).Done);
        Assert.True((await AscendedForge.CraftAsync(me, "infernal")).Done);
        Assert.False((await AscendedForge.CraftAsync(me, "infernal")).Done);
        Assert.Equal([1, 1, 1, 0], cards.Append(Common).Select(InBag));
        Assert.Equal(2, AscendedForge.Carried(me).Count);
        var dofus = AscendedForge.Carried(me)[0];
        Assert.False(ItemBinding.BlocksTransfer(dofus.Effects, DateTimeOffset.UtcNow));
        Assert.Equal(200, DatabaseManager.ItemLevelRequirement(infernal));
        Assert.True(Equipment.MayGoIn(infernal, 9));

        Sql($"UPDATE CharacterItems SET Position = 9 WHERE CharacterId = {Me} AND Uid = {dofus.Uid};");
        Equipment.Move(me, dofus.Uid, 9);
        Assert.Equal((10, 500), (Equipment.Bonuses(me)[finalDamage], Equipment.Bonuses(me)[Vitality]));
        var raised = new List<(long, long)>();
        foreach (var (shard, count) in new[] { (Uncommon, 200), (21831, 200), (21832, 100), (21833, 30) })
        {
            Give(me, shard, count - 1);
            Assert.False((await AscendedForge.UpgradeAsync(me, dofus.Uid)).Done);
            Give(me, shard, 1);
            Assert.True((await AscendedForge.UpgradeAsync(me, dofus.Uid)).Done);
            Assert.Equal(0, InBag(shard));
            raised.Add((Equipment.Bonuses(me)[finalDamage], Equipment.Bonuses(me)[Vitality]));
        }
        Assert.Equal([(12, 625), (15, 750), (17, 875), (20, 1000)], raised);
        dofus = AscendedForge.Carried(me).Single(d => d.Uid == dofus.Uid);
        Assert.Equal((5, 20, 1000), (AscendedForge.RankOf(dofus), Equipment.Bonuses(me)[finalDamage], Equipment.Bonuses(me)[Vitality]));
        Assert.All(new[] { 118, 126, 123, 119, 176, 124 }, e => Assert.Equal(200, Gives(dofus, e)));
    }

    [Fact]
    public async Task Nothing_is_made_or_raised_during_a_fight()
    {
        var me = Playing();
        await Lesson(me);
        me.State.IsInFight = true;
        Assert.False((await AscendedForge.CraftAsync(me, "spark")).Done);
        Assert.Equal(3, InBag(Fragment));
    }

    [Fact]
    public async Task The_lesson_pays_one_first_slot_and_one_Common_enhancement_where_it_can_be_worn()
    {
        var me = Playing();
        var figures = AscendiaBalance.Current.SpellAscension;
        var damage = figures.Enhancement("damage5")!;
        bool Takes(int spell) => figures.Enhancements.Any(e => e.Rarity == "common" && SpellAscension.Refusal(e, spell, 200) == null);
        var spells = SpellAscension.SpellsOf(me);
        int unfit = spells.First(s => !Takes(s)), one = spells.First(s => SpellAscension.Refusal(damage, s, 200) == null), two = spells.Last(s => SpellAscension.Refusal(damage, s, 200) == null);

        Assert.Contains("You have", await SpellAscension.OpenSlotAsync(me, one));
        Assert.True((await AscendedForge.GiveAsync(me, "tutorial-spell")).Done);
        Assert.Contains("You have", await SpellAscension.OpenSlotAsync(me, unfit));
        Assert.Contains("You have", await SpellAscension.UnlockAsync(me, one, damage));

        var opened = await Task.WhenAll(new[] { one, two }.Select(s => Task.Run(() => SpellAscension.OpenSlotAsync(me, s))));
        Assert.Single(opened, o => o.Contains("is open"));
        int spell = SpellAscension.Of(Me, one).Slots == 1 ? one : two;
        Assert.Contains("You have", await SpellAscension.OpenSlotAsync(me, spell));
        Assert.False(SpellAscension.WearsAny(Me));
        // The first enhancement costs a couple of shards, those the tutorial binds to the character among them.
        Assert.Contains("That costs 2 Common", await SpellAscension.UnlockAsync(me, spell, damage));
        Assert.True((await AscendedForge.GiveAsync(me, "tutorial-shard")).Done);
        Assert.True((await AscendedForge.GiveAsync(me, "tutorial-unlock")).Done);
        Assert.Equal((3, 0), (Equipment.HowMany(me, Common), AscensionShards.Held(me, Common)));
        Assert.Contains("is unlocked", await SpellAscension.UnlockAsync(me, spell, damage));
        Assert.Equal(1, Equipment.HowMany(me, Common));
        // Once spent they do not come back, and the next one has its own price.
        Assert.True((await AscendedForge.GiveAsync(me, "tutorial-unlock")).Done);
        Assert.Equal(1, Equipment.HowMany(me, Common));
        int next = spells.First(s => s != spell && SpellAscension.Refusal(damage, s, 200) == null);
        Assert.Contains("That costs 500 Common", await SpellAscension.UnlockAsync(me, next, damage));
        Assert.Contains("in slot 1", SpellAscension.Equip(me, spell, damage, 1));
        Assert.True(SpellAscension.WearsAny(Me));
        Assert.Equal((0, 0), (AscendedForge.FreeSlots(Me), AscendedForge.FreeUnlocks(Me, "common")));
    }

    [Fact]
    public void Its_items_have_their_pictures_and_places()
    {
        var items = AscendiaItems.Parse(File.ReadAllText(Paths.ContentFile(AscendiaItems.File))).ToDictionary(i => i.Id);
        var forge = AscendiaBalance.Current.Forge;
        foreach (int id in forge.Recipes.SelectMany(r => r.Needs.Select(n => n.Item).Append(r.Makes)).Concat(forge.Gifts.SelectMany(g => g.Items.Select(i => i.Item))).Distinct())
            Assert.True(File.Exists(Paths.ContentFile($"ascendia/icons/{items[id].Picture}.png")), $"{items[id].Name} has no picture");
        Assert.Equal(forge.DofusOf(Spark)!.Name, items[Spark].Name);
        // What the lesson gives is what its recipe takes.
        Assert.Equal(forge.Recipe("spark")!.Needs.OrderBy(n => n.Item), forge.Gifts.Where(g => g.Until == "spark").SelectMany(g => g.Items).OrderBy(n => n.Item));
    }

    private static async Task Lesson(GameSession session)
    {
        foreach (string gift in new[] { "tutorial-shard", "tutorial-materials" }) Assert.True((await AscendedForge.GiveAsync(session, gift)).Done);
    }

    private static long Gives(Equipment.Item item, int effect) => item.Effects.Where(e => e.Effect == effect).Sum(e => e.Value);

    /// <summary>Six requests at the same moment, which the server takes one after another: each holds its session's turn.</summary>
    private static Task<ForgeResult[]> AtOnce(GameSession session, Func<Task<ForgeResult>> ask)
        => Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
        {
            using var turn = await session.EnterTurnAsync();
            return await ask();
        })));

    private GameSession Playing()
    {
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        session.BindAccount(Me, 1);
        session.State.CharacterId = Me;
        session.State.CharacterLevel = 200;
        session.State.Breed = Cra;
        session.State.MapId = 191105026;
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        _sessions.Add(session);
        return session;
    }

    private static void Give(GameSession session, int item, int quantity)
        => AscensionShards.Remember(session, AscensionShards.Change(Me, new Dictionary<int, int> { [item] = quantity })!);

    private static int InBag(int item) => (int)Sql($"SELECT COALESCE(SUM(Quantity), 0) FROM CharacterItems WHERE CharacterId = {Me} AND Gid = {item}");

    private static long Sql(string sql)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar() is long count ? count : 0;
    }
}
