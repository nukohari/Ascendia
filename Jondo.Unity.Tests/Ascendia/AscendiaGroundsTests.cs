using System;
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
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Maps;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The maps whose ground is a picture of Ascendia's own (content/ascendia/grounds.json).</summary>
[Collection("MapManager")]
public sealed class AscendiaGroundsTests
{
    private const long AstrubZaap = 191105026;

    private static string Text => File.ReadAllText(Paths.ContentFile(AscendiaGrounds.File));

    [Fact]
    public void Each_has_a_picture_and_one_connected_ground_that_the_client_can_walk_on_too()
    {
        if (!MapManager.WalkableCells.ContainsKey(AstrubZaap)) MapManager.Initialize();
        var grounds = AscendiaGrounds.Parse(Text);
        Assert.NotEmpty(grounds);
        Assert.All(grounds, ground =>
        {
            Assert.True(File.Exists(Paths.ContentFile($"ascendia/icons/{ground.Picture}.png")));
            Assert.Empty(ground.Walk.Except(MapManager.WalkableCells[ground.Map]));
            var reached = new HashSet<int> { ground.Arrive };
            var next = new Queue<int>(reached);
            while (next.TryDequeue(out int cell))
                foreach (int other in ground.Walk.Where(c => !reached.Contains(c) && Touch(cell, c)).ToList())
                {
                    reached.Add(other);
                    next.Enqueue(other);
                }
            Assert.Empty(ground.Walk.Except(reached));
        });
        using var file = JsonDocument.Parse(Text);
        Assert.All(file.RootElement.GetProperty("grounds").EnumerateArray().Where(row => row.TryGetProperty("flat", out _)).SelectMany(row => row.GetProperty("flat").EnumerateArray()),
            flat =>
            {
                string picture = Paths.ContentFile($"ascendia/icons/{flat.GetProperty("picture").GetString()}.png");
                Assert.True(File.Exists(picture));
                if (!flat.TryGetProperty("frames", out var frames)) return;
                // One that moves: whole frames in the columns it names (a PNG has its size in bytes 16 to 23).
                var size = File.ReadAllBytes(picture).AsSpan(16, 8);
                int columns = flat.GetProperty("columns").GetInt32(), rows = (frames.GetInt32() + columns - 1) / columns;
                Assert.Equal(0, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(size) % columns);
                Assert.Equal(0, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(size[4..]) % rows);
                Assert.True(flat.GetProperty("seconds").GetSingle() > 0);
            });
    }

    /// <summary>JondoFix keeps the fountain and what else "stays" on the screen during the tutorial's fights: nobody may stand in it.</summary>
    [Fact]
    public void The_tutorials_fight_board_lies_on_the_ground_and_leaves_what_stays_there_alone()
    {
        if (!MapManager.WalkableCells.ContainsKey(AstrubZaap)) MapManager.Initialize();
        Assert.Equal(AscendiaTutorial.FoughtLike, MapManager.ResolveArenaMapId(AscendiaTutorial.FoughtLike));
        var board = MapManager.GetFightWalkable(AscendiaTutorial.FoughtLike);
        var island = AscendiaGrounds.Parse(Text)[0];
        using var file = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(AscendiaCharacters.File)));
        var here = file.RootElement.GetProperty("characters").EnumerateArray().Where(row => row.GetProperty("map").GetInt64() == island.Map).ToList();
        var stays = here.Where(row => row.TryGetProperty("stays", out var it) && it.GetBoolean()).Select(row => row.GetProperty("cell").GetInt32()).ToList();
        Assert.Equal(4, stays.Count);
        Assert.Empty(board.Intersect(stays));
        // The fountain's whole basin, not just its middle.
        Assert.Empty(board.Intersect([259, 272, 273, 286, 287, 288, 300, 301, 315]));
        // The other cells that are closed on the island are those of who goes away for the fight, and one of the paving.
        Assert.Subset(here.Select(row => row.GetProperty("cell").GetInt32()).Append(302).ToHashSet(), board.Except(island.Walk).ToHashSet());
    }

    private static bool Touch(int a, int b)
    {
        var (ax, ay) = MapGeometry.CellToPoint(a);
        var (bx, by) = MapGeometry.CellToPoint(b);
        return System.Math.Abs(ax - bx) + System.Math.Abs(ay - by) == 1;
    }

    [Fact]
    public void A_ground_whose_arrival_is_off_it_is_refused()
        => Assert.Throws<JsonException>(() => AscendiaGrounds.Parse("""{ "grounds": [ { "name": "x", "map": 1, "picture": "x", "arrive": 9, "walk": ["1-3"] } ] }"""));

    [Fact]
    public async Task The_command_leads_there_and_back_and_nobody_walks_off_the_ground()
    {
        if (!MapManager.WalkableCells.ContainsKey(AstrubZaap)) MapManager.Initialize();
        var island = AscendiaGrounds.Parse(Text)[0];
        const long account = 8_963_000_073;
        long id = DatabaseManager.CreateCharacter(account, 1, "Map-Island", 1, 0, 1, [-1, -1, -1, -1, -1], AstrubZaap, 260, 0, 0, []);
        Assert.True(id > 0);
        try
        {
            await using var me = await ClientPipe.OpenAsync(account, id, AstrubZaap);
            var state = me.Session.State;
            await RunAsync(id);
            Assert.Equal((island.Map, island.Arrive), (state.MapId, state.CellId));

            // One step on the ground, then one off it, which leaves the character where it was.
            int step = island.Walk.First(c => Touch(island.Arrive, c));
            await WalkAsync(me, island, island.Arrive, step);
            Assert.Equal(step, state.CellId);
            var (last, off) = island.Walk.SelectMany(c => Enumerable.Range(0, MapGeometry.MaxCells).Where(o => Touch(c, o) && !island.Walk.Contains(o)), (c, o) => (c, o)).First();
            await WalkAsync(me, island, last, off);
            Assert.Equal(step, state.CellId);

            // The map it is drawn over has neighbours; this one has none.
            await WorldMoveHandler.ChangeMapAsync(me.Session, new MapChangeRequest(237777423, false));
            Assert.Equal(island.Map, state.MapId);

            await RunAsync(id);
            Assert.Equal(AstrubZaap, state.MapId);
        }
        finally { DatabaseManager.DeleteCharacter(id, account); }
    }

    private static Task RunAsync(long id) => Task.Run(() => AscendiaGrounds.Island(new ModCommandRequest(id, id, 0, "", "en")));

    /// <summary>One step, as the client asks for it: the cell left with the way it goes, and the cell it ends on.</summary>
    private static Task WalkAsync(ClientPipe me, AscendiaGround island, int from, int to)
    {
        (int, int)[] ways = [(1, 1), (1, 0), (1, -1), (0, -1), (-1, -1), (-1, 0), (-1, 1), (0, 1)];
        var (fx, fy) = MapGeometry.CellToPoint(from);
        var (tx, ty) = MapGeometry.CellToPoint(to);
        int way = System.Array.IndexOf(ways, (tx - fx, ty - fy));
        Assert.True(way >= 0);
        return WorldMoveHandler.ConfirmMovementAsync(me.Session, new MapMovementRequest(island.Map, [from | way << 12, to], false));
    }
}
