using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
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
        Assert.All(characters, c =>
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
            IEnumerable<(int, int)> Pairs(string list) => template.RootElement.GetProperty(list).GetProperty("Array").EnumerateArray()
                .Select(p => p.GetProperty("values").GetProperty("Array")).Select(p => (p[0].GetInt32(), p[1].GetInt32()));
            if (c.Lines != null)
            {
                Assert.Equal([Npcs.Talk], template.RootElement.GetProperty("actions").GetProperty("Array").EnumerateArray().Select(a => a.GetInt32()));
                using var part = JsonDocument.Parse(Text);
                var row = part.RootElement.GetProperty("characters").EnumerateArray().First(r => r.GetProperty("npc").GetInt32() == c.Npc);
                Assert.All(row.GetProperty("lines").EnumerateObject(), l => Assert.Contains((l.Value.GetProperty("id").GetInt32(), l.Value.GetProperty("textId").GetInt32()), Pairs("dialogMessages")));
                Assert.All(row.GetProperty("answers").EnumerateObject(), l => Assert.Contains((l.Value.GetProperty("id").GetInt32(), l.Value.GetProperty("textId").GetInt32()), Pairs("dialogReplies")));
                return;
            }
            if (c.Talk == null && c.Role == null)
            {
                Assert.Equal((0, 0, 0), (Length("actions"), Length("dialogMessages"), Length("dialogReplies")));
                return;
            }
            // The zaap: it is the click that opens the list, whatever the game's own would say.
            if (c.Talk == null) return;
            // The client offers what the template says and takes the words from it: they have to be there, under the keys the file gives.
            Assert.Equal([Npcs.Exchange, Npcs.Talk], template.RootElement.GetProperty("actions").GetProperty("Array").EnumerateArray().Select(a => a.GetInt32()));
            using var words = JsonDocument.Parse(Text);
            var talk = words.RootElement.GetProperty("characters").EnumerateArray().First(r => r.GetProperty("npc").GetInt32() == c.Npc).GetProperty("talk");
            Assert.Contains((c.Talk.Message, talk.GetProperty("textId").GetInt32()), Pairs("dialogMessages"));
            Assert.All(talk.GetProperty("replies").EnumerateArray(), r => Assert.Contains((r.GetProperty("id").GetInt32(), r.GetProperty("textId").GetInt32()), Pairs("dialogReplies")));
        });

        using var file = JsonDocument.Parse(Text);
        // JondoFix writes each text over one of the game's: two under one key would both read as the last.
        var keys = file.RootElement.GetProperty("characters").EnumerateArray().SelectMany(r => new[] { "lines", "answers" }
            .Where(part => r.TryGetProperty(part, out _)).SelectMany(part => r.GetProperty(part).EnumerateObject().Select(w => w.Value.GetProperty("textId").GetInt32()))).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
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
