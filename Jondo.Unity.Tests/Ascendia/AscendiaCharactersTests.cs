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
            Assert.DoesNotContain(Interactives.ZaapElements(c.Map), zaap => zaap.Cell == c.Cell);
            Assert.Single(Npcs.Variantes(c.Look));

            using var command = db.CreateCommand();
            command.CommandText = $"SELECT Data FROM NpcTemplates WHERE Id = {c.Npc} AND NameId = {c.NameId}";
            using var template = JsonDocument.Parse((string)command.ExecuteScalar()!);
            int Length(string list) => template.RootElement.GetProperty(list).GetProperty("Array").GetArrayLength();
            Assert.Equal(0, Length("dialogReplies"));
            if (c.TradesShards)
                // The client offers what the template says, so it has to say "trade".
                Assert.Contains(Npcs.Exchange, template.RootElement.GetProperty("actions").GetProperty("Array").EnumerateArray().Select(a => a.GetInt32()));
            else Assert.Equal((0, 0), (Length("actions"), Length("dialogMessages")));
        });

        using var file = JsonDocument.Parse(Text);
        Assert.All(file.RootElement.GetProperty("characters").EnumerateArray(), row =>
        {
            Assert.True(File.Exists(Paths.ContentFile($"ascendia/icons/{row.GetProperty("picture").GetString()}.png")));
            Assert.InRange(row.GetProperty("height").GetSingle(), 40f, 340f);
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
    public void One_that_would_keep_its_map_from_loading_is_refused(string row)
        => Assert.Throws<JsonException>(() => AscendiaCharacters.Parse($$"""{ "characters": [{{row}}] }"""));

    /// <summary>The template kept for whoever trades shards: the client offers what the template says.</summary>
    [Fact]
    public void The_trader_s_template_offers_a_trade_and_has_no_place_in_the_game()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT Data FROM NpcTemplates WHERE Id = 1423 AND NameId = 7663 AND NOT EXISTS (SELECT 1 FROM NpcSpawns WHERE NpcId = 1423)";
        using var template = JsonDocument.Parse((string)command.ExecuteScalar()!);
        Assert.Contains(Npcs.Exchange, template.RootElement.GetProperty("actions").GetProperty("Array").EnumerateArray().Select(a => a.GetInt32()));
    }

    [Fact]
    public void An_empty_list_takes_them_all_away() => Assert.Empty(AscendiaCharacters.Parse("""{ "characters": [] }"""));
}
