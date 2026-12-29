using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Maps;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The seller of empty soul stones in every boss's room.</summary>
[Collection("MapManager")]
public sealed class SoulStoneSellerTests
{
    private static readonly int[] Stones = [9686, 9687, 9688, 9689, 9690];
    private static readonly long[] Prices = [5000, 7500, 10000, 15000, 25000];

    private readonly ITestOutputHelper _output;

    public SoulStoneSellerTests(ITestOutputHelper output)
    {
        _output = output;
        if (MapManager.WalkableCells.Count == 0) MapManager.Initialize();
        if (!DungeonManager.IsLoaded) DungeonManager.Initialize();
        if (MobSpawnManager.RosterOfMap(121373185).Count == 0) MobSpawnManager.InitializeAndSpawnAll();
        NpcShops.Initialize();
    }

    private static AscendiaCharacter Seller => AscendiaCharacters.Parse(File.ReadAllText(Paths.ContentFile(AscendiaCharacters.File))).Single(c => c.Rooms == AscendiaCharacters.Bosses);

    [Fact]
    public void Every_dungeon_has_the_seller_in_its_boss_room_on_a_cell_one_can_walk_to_and_nobody_is_on()
    {
        var rooms = DungeonManager.All.Values.Where(d => d.Bosses.Count > 0 && d.LastRoom != 0).Select(d => (d.Id, d.Name, Room: d.LastRoom)).ToList();
        Assert.True(rooms.Count > 150, $"{rooms.Count} rooms");
        var bad = new List<string>();
        foreach (var (id, name, room) in rooms.DistinctBy(r => r.Room))
        {
            if (AscendiaCharacters.OnMap(room).SingleOrDefault(c => c.Rooms != null) is not { } seller) { bad.Add($"{id} {name} {room}: nobody"); continue; }
            var floor = MapManager.WalkableCells[room].ToHashSet();
            int arrival = MapManager.GetNearestWalkableCell(room, TeleportHandler.MapCentre);
            var groups = MobSpawnManager.GetMobsForMap(room).Select(g => g.CellId).ToList();
            var others = floor.Where(c => c != seller.Cell).ToHashSet();
            int near = groups.Concat(Npcs.Of(room).Select(n => n.Cell)).Select(c => MapGeometry.Distance(c, seller.Cell)).DefaultIfEmpty(99).Min();
            if (!floor.Contains(seller.Cell) || seller.Cell == arrival) bad.Add($"{id} {name} {room}: cell {seller.Cell}");
            if (near < 2) bad.Add($"{id} {name} {room}: {near} from somebody");
            // Whoever comes in still gets to the monsters.
            foreach (int group in groups.Where(floor.Contains))
                if (group != arrival && MapGeometry.FindShortestPath(arrival, group, floor) is { Count: > 0 } && MapGeometry.FindShortestPath(arrival, group, others) is not { Count: > 0 }) bad.Add($"{id} {name} {room}: in the way of {group}");
            if (near < 3) _output.WriteLine($"{id} {name} {room}: {near} away");
        }
        Assert.True(bad.Count == 0, string.Join('\n', bad));
    }

    [Fact]
    public void It_is_nowhere_else_and_a_cell_of_the_file_goes_first()
    {
        Assert.DoesNotContain(MapManager.Maps.Keys.Where(m => !DungeonManager.IsRoom(m) && !BossRooms.Is(m)), m => AscendiaCharacters.OnMap(m).Any(c => c.Rooms != null));
        long room = DungeonManager.Get(1)!.LastRoom;
        int other = MapManager.WalkableCells[room].First(c => c != BossRooms.CellOf(room));
        try
        {
            AscendiaCharacters.UseForTests([Seller with { Cells = new Dictionary<long, int> { [room] = other } }]);
            Assert.Equal(other, AscendiaCharacters.OnMap(room).Single().Cell);
        }
        finally { AscendiaCharacters.UseForTests(null); }
    }

    /// <summary>The client only offers what the template can do, and only has its template's messages and replies.</summary>
    [Fact]
    public void Its_template_sells_and_talks_and_has_every_size_of_empty_stone()
    {
        var seller = Seller;
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT Data FROM NpcTemplates WHERE Id = {seller.Npc} AND NameId = {seller.NameId}";
        using var template = JsonDocument.Parse((string)command.ExecuteScalar()!);
        Assert.Equal([Npcs.Trade, Npcs.Talk], template.RootElement.GetProperty("actions").GetProperty("Array").EnumerateArray().Select(a => a.GetInt32()));
        Assert.Equal(1, template.RootElement.GetProperty("tooltipVisible").GetInt32());
        Assert.Single(Npcs.Variantes(seller.Look));
        IEnumerable<int> Ids(string list) => template.RootElement.GetProperty(list).GetProperty("Array").EnumerateArray().Select(p => p.GetProperty("values").GetProperty("Array")[0].GetInt32());
        Assert.Contains(seller.Talk!.Message, Ids("dialogMessages"));
        Assert.Subset(Ids("dialogReplies").ToHashSet(), seller.Talk.Replies.Select(r => r.Id).ToHashSet());
        Assert.True(File.Exists(Paths.ContentFile("ascendia/icons/revoke_face.png")));

        Assert.Equal(Stones, NpcShops.CatalogueOf(seller.Npc));
        Assert.Equal(Prices, Stones.Select(s => NpcShops.PriceOf(seller.Npc, s)));
        Assert.Null(TokenShops.Of(seller.Npc) is { TokenGid: > 0 } tokens ? tokens : null);
        Assert.All(Stones, s => Assert.True(NpcShops.UnitBuyBackOf(s) < NpcShops.PriceOf(seller.Npc, s)));
        Assert.Equal([50L, 100, 150, 190, 1000], Stones.Select(s => (long)SoulCapture.PowerOf(Equipment.ParseEffects(NpcShops.EffectsOf(s))).MaxLevel));
        // The owner wants the perfect ones only: those that never fail.
        Assert.All(Stones, s => Assert.Equal(100, SoulCapture.PowerOf(Equipment.ParseEffects(NpcShops.EffectsOf(s))).Chance));
    }

    [Fact]
    public async Task A_click_opens_the_shop_and_a_stone_is_paid_in_kamas_only_in_that_room()
    {
        long room = DungeonManager.Get(1)!.LastRoom;
        const long account = 8_963_000_079;
        long id = DatabaseManager.CreateCharacter(account, 1, "Soul-Buyer", 1, 0, 1, [-1, -1, -1, -1, -1], room, 260, 0, 0, []);
        Assert.True(id > 0);
        try
        {
            await using var me = await ClientPipe.OpenAsync(account, id, room);
            using var scope = SessionContext.Push(me.Session);
            me.Session.State.Kamas = 26_000;
            var seller = AscendiaCharacters.OnMap(room).Single(c => c.Rooms != null);
            Assert.Contains(MapInformationMessages.Live.Snapshot(me.Session, DatabaseManager.GetCharacterById(id)!).Actors, a => a.ActorId == seller.ContextId && a.Disposition.CellId == seller.Cell);

            await AscendiaCharacters.InteractAsync(me.Session, seller, Npcs.Trade);
            Assert.True(NpcHandler.IsShopOpen);
            await NpcHandler.BuyAsync(me.Session, new ExchangeBuyRequest(9690, 1));
            Assert.Equal((1, 1_000L), (Equipment.HowMany(me.Session, 9690), me.Session.State.Kamas));
            // Not enough for another, nor for what it does not sell.
            await NpcHandler.BuyAsync(me.Session, new ExchangeBuyRequest(9690, 1));
            await NpcHandler.BuyAsync(me.Session, new ExchangeBuyRequest(31518, 1));
            Assert.Equal((1, 0, 1_000L), (Equipment.HowMany(me.Session, 9690), Equipment.HowMany(me.Session, 31518), me.Session.State.Kamas));

            // His greeting leads there too.
            await NpcHandler.CloseShopAsync(me.Session);
            await AscendiaCharacters.InteractAsync(me.Session, seller, Npcs.Talk);
            Assert.False(NpcHandler.IsShopOpen);
            Assert.True(await AscendiaCharacters.ReplyAsync(me.Session, seller.Talk!.Replies.Single(r => r.Trade).Id));
            Assert.True(NpcHandler.IsShopOpen);

            // Away from there the shop is shut.
            me.Session.State.MapId = 191105026;
            await NpcHandler.BuyAsync(me.Session, new ExchangeBuyRequest(9686, 1));
            Assert.Equal((0, 1_000L), (Equipment.HowMany(me.Session, 9686), me.Session.State.Kamas));
            Assert.False(NpcHandler.IsShopOpen);
        }
        finally { DatabaseManager.DeleteCharacter(id, account); }
    }
}
