using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Maps;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The characters drawn for Ascendia (content/ascendia/characters.json): where they stand, and that the client is told of them.</summary>
[Collection("MapManager")]
public sealed class AscendiaCharactersTests
{
    private const long AstrubZaap = 191105026;

    private static string Text => File.ReadAllText(Paths.ContentFile(AscendiaCharacters.File));

    [Fact]
    public void Each_stands_on_a_free_cell_with_a_silent_template_of_its_own_and_a_picture()
    {
        if (!MapManager.WalkableCells.ContainsKey(AstrubZaap)) MapManager.Initialize();
        if (Interactives.ZaapElements(AstrubZaap).Count == 0) Interactives.Initialize();
        var characters = AscendiaCharacters.Parse(Text);
        Assert.Equal(characters.Count, characters.Select(c => c.Npc).Distinct().Count());
        Assert.Equal(characters.Count, characters.Select(c => (c.Map, c.Cell)).Distinct().Count());
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        // The one of the bosses' rooms has its own tests (SoulStoneSellerTests).
        Assert.All(characters.Where(c => c.Rooms == null), c =>
        {
            Assert.Contains(c.Cell, MapManager.WalkableCells[c.Map]);
            Assert.DoesNotContain(Npcs.Of(c.Map), npc => npc.Cell == c.Cell);
            // The drawn zaap is its map's.
            Assert.Equal(c.Role == AscendiaTutorial.Zaap, Interactives.ZaapElements(c.Map).Any(zaap => zaap.Cell == c.Cell));
            Assert.Single(Npcs.Variantes(c.Look));

            using var command = db.CreateCommand();
            command.CommandText = $"SELECT Data FROM NpcTemplates WHERE Id = {c.Npc} AND NameId = {c.NameId}";
            using var template = JsonDocument.Parse((string)command.ExecuteScalar()!);
            int Length(string list) => template.RootElement.GetProperty(list).GetProperty("Array").GetArrayLength();
            IEnumerable<int> Ids(string list) => template.RootElement.GetProperty(list).GetProperty("Array").EnumerateArray()
                .Select(p => p.GetProperty("values").GetProperty("Array")).Select(p => p[0].GetInt32());
            // The client only shows what the template has; the words put in its place are the server's.
            if (c.Messages != null)
            {
                Assert.Equal([Npcs.Talk], template.RootElement.GetProperty("actions").GetProperty("Array").EnumerateArray().Select(a => a.GetInt32()));
                Assert.Subset(Ids("dialogMessages").ToHashSet(), c.Messages.ToHashSet());
                Assert.Subset(Ids("dialogReplies").ToHashSet(), c.Replies!.ToHashSet());
                Assert.Equal((c.Messages.Count, c.Replies!.Count), (c.Messages.Distinct().Count(), c.Replies.Distinct().Count()));
                return;
            }
            if (c.Talk == null && c.Role == null && c.Trades != null)
            {
                // Only the click that opens its trade.
                Assert.Equal([Npcs.Talk], template.RootElement.GetProperty("actions").GetProperty("Array").EnumerateArray().Select(a => a.GetInt32()));
                return;
            }
            if (c.Talk == null && c.Role == null)
            {
                Assert.Equal((0, 0, 0), (Length("actions"), Length("dialogMessages"), Length("dialogReplies")));
                return;
            }
            // The zaap: it is the click that opens the list, whatever the game's own would say.
            if (c.Talk == null) return;
            // One with nothing to trade yet only offers the talk.
            Assert.Equal(c.Trades == null ? [Npcs.Talk] : [Npcs.Exchange, Npcs.Talk], template.RootElement.GetProperty("actions").GetProperty("Array").EnumerateArray().Select(a => a.GetInt32()));
            Assert.Contains(c.Talk.Message, Ids("dialogMessages"));
            Assert.Subset(Ids("dialogReplies").ToHashSet(), c.Talk.Replies.Select(r => r.Id).ToHashSet());
        });

        using var file = JsonDocument.Parse(Text);
        Assert.All(file.RootElement.GetProperty("characters").EnumerateArray(), row =>
        {
            Assert.True(File.Exists(Paths.ContentFile($"ascendia/icons/{row.GetProperty("picture").GetString()}.png")));
            Assert.InRange(row.GetProperty("height").GetSingle(), 40f, 340f);
            if (row.TryGetProperty("loop", out var loop))
            {
                Assert.True(File.Exists(Paths.ContentFile($"ascendia/icons/{loop.GetProperty("picture").GetString()}.png")));
                Assert.True(loop.GetProperty("frames").GetInt32() >= loop.GetProperty("columns").GetInt32() && loop.GetProperty("columns").GetInt32() > 0 && loop.GetProperty("seconds").GetSingle() > 0);
            }
            Assert.All(row.GetProperty("feet").EnumerateArray(), at => Assert.InRange(at.GetSingle(), 0f, 1f));
        });
    }

    /// <summary>The client shows no name for a template whose tooltip is not visible, and nothing to do for one without actions.</summary>
    [Fact]
    public void The_islands_scenery_has_no_name_and_nothing_to_do_and_everybody_else_has_a_name()
    {
        using var file = JsonDocument.Parse(Text);
        var rows = file.RootElement.GetProperty("characters").EnumerateArray().ToList();
        bool Scenery(JsonElement row) => row.TryGetProperty("scenery", out var it) && it.GetBoolean();
        Assert.Equal(["Ascension Altar", "Broken pillar", "Pillar", "Training dummy", "Training dummy"], rows.Where(Scenery).Select(row => row.GetProperty("name").GetString()!).Order(System.StringComparer.Ordinal));
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        foreach (var (row, character) in rows.Zip(AscendiaCharacters.Parse(Text)))
        {
            using var command = db.CreateCommand();
            command.CommandText = $"SELECT Data FROM NpcTemplates WHERE Id = {character.Npc}";
            using var template = JsonDocument.Parse((string)command.ExecuteScalar()!);
            Assert.Equal(Scenery(row) ? 0 : 1, template.RootElement.GetProperty("tooltipVisible").GetInt32());
            if (!Scenery(row)) continue;
            Assert.Equal(0, template.RootElement.GetProperty("actions").GetProperty("Array").GetArrayLength());
            Assert.True(character is { Role: null, Trades: null, Talk: null });
        }
    }

    [Fact]
    public async Task The_client_is_told_of_them_at_the_Astrub_zaap_and_nowhere_else()
    {
        if (!MapManager.WalkableCells.ContainsKey(AstrubZaap)) MapManager.Initialize();
        const long account = 8_963_000_071;
        long id = DatabaseManager.CreateCharacter(account, 1, "Map-Characters", 1, 0, 1, [-1, -1, -1, -1, -1], AstrubZaap, 260, 0, 0, []);
        Assert.True(id > 0);
        try
        {
            await using var me = await ClientPipe.OpenAsync(account, id, AstrubZaap);
            (long, int?)[] Shown(long map)
            {
                me.Session.State.MapId = map;
                return MapInformationMessages.Live.Snapshot(me.Session, DatabaseManager.GetCharacterById(id)!).Actors
                    .Where(a => a.ActorId is < AscendiaCharacters.ContextBase and > AscendiaCharacters.ContextBase - 1000)
                    .Select(a => (a.ActorId, a.Disposition.CellId)).ToArray();
            }
            var expected = AscendiaCharacters.Parse(Text).Where(c => c.Map == AstrubZaap).Select(c => (c.ContextId, (int?)c.Cell)).ToArray();
            Assert.NotEmpty(expected);
            Assert.Equal(expected, Shown(AstrubZaap));
            Assert.Empty(Shown(191104002));
        }
        finally { DatabaseManager.DeleteCharacter(id, account); }
    }

    /// <summary>The owner's row by the Astrub zaap, along one line of floor tiles with a cell between them, and nothing for sale from Jitsuma until his goods are chosen.</summary>
    [Fact]
    public async Task Aguria_Jitsuma_and_Seva_stand_in_a_row_and_Jitsuma_only_talks()
    {
        if (!MapManager.WalkableCells.ContainsKey(AstrubZaap)) MapManager.Initialize();
        var row = AscendiaCharacters.Parse(Text).Where(c => c.Map == AstrubZaap).OrderByDescending(c => c.Cell).ToList();
        Assert.Equal([("Aguria", 283, "gear"), ("Jitsuma", 256, null), ("Seva", 229, "shards")], row.Select(c => (c.Name, c.Cell, c.Trades)));
        // One line of tiles goes up to the right by one step of the grid at a time: the same x or y for all, and room to walk between them.
        Assert.Single(row.Select(c => MapGeometry.CellToPoint(c.Cell).X).Distinct());
        Assert.All(row.Zip(row.Skip(1)), pair => Assert.Equal(2, MapGeometry.Distance(pair.First.Cell, pair.Second.Cell)));
        Assert.All(new[] { 269, 242 }, cell => Assert.Contains(cell, MapManager.WalkableCells[AstrubZaap]));

        const long account = 8_963_000_081;
        long id = DatabaseManager.CreateCharacter(account, 1, "Row-Visitor", 1, 0, 1, [-1, -1, -1, -1, -1], AstrubZaap, 260, 0, 0, []);
        Assert.True(id > 0);
        try
        {
            await using var me = await ClientPipe.OpenAsync(account, id, AstrubZaap);
            using var scope = SessionContext.Push(me.Session);
            foreach (var reply in row[1].Talk!.Replies)
            {
                await AscendiaCharacters.InteractAsync(me.Session, row[1], Npcs.Talk);
                Assert.Equal(row[1].ContextId, me.Session.State.OpenActorDialogue);
                Assert.True(await AscendiaCharacters.ReplyAsync(me.Session, reply.Id));
                Assert.Equal(0, me.Session.State.OpenActorDialogue);
                Assert.False(NpcHandler.IsShopOpen);
            }
        }
        finally { DatabaseManager.DeleteCharacter(id, account); }
    }

    [Theory]
    [InlineData("""{ "name": "X", "map": 1, "cell": 560, "orientation": 1, "npc": 5, "look": "{1}" }""")]
    [InlineData("""{ "name": "X", "map": 1, "cell": 5, "orientation": 8, "npc": 5, "look": "{1}" }""")]
    [InlineData("""{ "name": "", "map": 1, "cell": 5, "orientation": 1, "npc": 5, "look": "{1}" }""")]
    [InlineData("""{ "name": "X", "map": 1, "cell": 5, "orientation": 1, "npc": 5, "look": "{1}", "trades": "hats" }""")]
    [InlineData("""{ "name": "X", "map": 1, "cell": 5, "orientation": 1, "npc": 5, "look": "{1}", "talk": { "message": 3, "replies": [ { "id": 4, "trade": true } ] } }""")]
    public void One_that_would_keep_its_map_from_loading_is_refused(string row)
        => Assert.Throws<JsonException>(() => AscendiaCharacters.Parse($$"""{ "characters": [{{row}}] }"""));

    [Fact]
    public void An_empty_list_takes_them_all_away() => Assert.Empty(AscendiaCharacters.Parse("""{ "characters": [] }"""));
}
