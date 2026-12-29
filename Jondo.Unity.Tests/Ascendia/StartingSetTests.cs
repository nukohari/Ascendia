using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The Adventurer's Set every new character of Ascendia has in the bag, as its settings file asks.</summary>
[Collection("MapManager")]
public sealed class StartingSetTests : IDisposable
{
    private const long Account = 8_963_000_141;
    private const int AdventurerSet = 5;
    private readonly ServerSettings _before = ServerSettings.Current;

    public StartingSetTests()
    {
        ServerSettings.UseForTests(AscendiaRatesTests.Ascendia());
        if (!MapManager.WalkableCells.ContainsKey(CharacterCreationHandler.StartingMap)) MapManager.Initialize();
        Clean();
    }

    public void Dispose()
    {
        Clean();
        ServerSettings.UseForTests(_before);
    }

    private static void Clean()
    {
        foreach (var character in DatabaseManager.GetCharactersByAccountId(Account)) DatabaseManager.DeleteCharacter(character.Id, Account);
    }

    [Fact]
    public void A_new_character_has_the_whole_set_in_the_bag_and_gets_its_bonus_once_worn()
    {
        long id = CharacterCreationHandler.Make(Account, 1, "Setowner", 1, 0, 0, [-1, -1, -1, -1, -1]).Id;
        Assert.NotEqual(0, id);
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        session.BindAccount(Account, 1);
        session.State.CharacterId = id;
        session.State.MapId = CharacterCreationHandler.StartingMap;
        Equipment.LoadFrom(session);

        Assert.True(ItemSets.TryGetItems(AdventurerSet, out var whole));
        var pieces = Equipment.All(session).Where(i => whole.Contains(i.Template)).ToList();
        Assert.Equal(whole.Order(), pieces.Select(p => p.Template).Order());
        Assert.All(pieces, p => Assert.Equal((Equipment.Bag, 1), (p.Position, p.Quantity)));
        Assert.All(pieces, p => Assert.NotEmpty(p.Effects));

        // Each has a place of its own, so all six go on together.
        foreach (var piece in pieces)
        {
            int slot = Enumerable.Range(0, 8).First(s => Equipment.MayGoIn(piece.Template, s) && Equipment.InSlot(session, s) is null);
            Assert.True(Equipment.Move(session, piece.Uid, slot));
        }
        var (worn, bonus) = ItemSets.Standing(AdventurerSet, Equipment.WornTemplates(session));
        Assert.Equal(whole.Count, worn.Count);
        Assert.NotEmpty(bonus);
    }
}
