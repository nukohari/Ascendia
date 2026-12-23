using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The original game's NPCs that Ascendia does not show (content/ascendia/hidden_npcs.json).</summary>
[Collection("Action 11 shops")]
public sealed class HiddenNpcsTests
{
    private const long AstrubZaap = 191105026;

    [Fact]
    public void Every_line_names_an_npc_that_is_placed_there()
    {
        Npcs.Initialize();
        var hidden = HiddenNpcs.Parse(System.IO.File.ReadAllText(Paths.ContentFile(HiddenNpcs.File)));
        Assert.NotEmpty(hidden);
        Assert.All(hidden, row => Assert.Contains(Npcs.Of(row.Map), npc => npc.NpcId == row.Npc));
    }

    [Fact]
    public async Task At_the_Astrub_zaap_only_Ascendia_s_own_stand_and_an_empty_list_brings_the_others_back()
    {
        if (!MapManager.WalkableCells.ContainsKey(AstrubZaap)) MapManager.Initialize();
        Npcs.Initialize();
        const long account = 8_963_000_072;
        long id = DatabaseManager.CreateCharacter(account, 1, "Map-Hidden", 1, 0, 1, [-1, -1, -1, -1, -1], AstrubZaap, 260, 0, 0, []);
        Assert.True(id > 0);
        try
        {
            await using var me = await ClientPipe.OpenAsync(account, id, AstrubZaap);
            using var context = SessionContext.Push(me.Session);
            long[] Shown() => MapInformationMessages.Live.Snapshot(me.Session, DatabaseManager.GetCharacterById(id)!).Actors
                .Where(a => Npcs.Of(AstrubZaap).Any(npc => npc.ContextualId == a.ActorId) || a.ActorId is < AscendiaCharacters.ContextBase and > AscendiaCharacters.ContextBase - 1000)
                .Select(a => a.ActorId).ToArray();

            var tokageko = Npcs.Of(AstrubZaap).Single(npc => npc.NpcId == 6831);
            Assert.Equal(AscendiaCharacters.OnMap(AstrubZaap).Select(c => c.ContextId), Shown());
            Assert.DoesNotContain(Npcs.OnMap(AstrubZaap), npc => npc.NpcId is 6831 or 4962);
            Assert.Null(Npcs.Find(AstrubZaap, tokageko.ContextualId));

            HiddenNpcs.UseForTests([]);
            Assert.Contains(tokageko.ContextualId, Shown());
            Assert.NotNull(Npcs.Find(AstrubZaap, tokageko.ContextualId));
        }
        finally
        {
            HiddenNpcs.Load();
            DatabaseManager.DeleteCharacter(id, account);
        }
    }
}
