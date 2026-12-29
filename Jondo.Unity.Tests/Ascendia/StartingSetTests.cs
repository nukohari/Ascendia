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

/// <summary>The Adventurer's Set every new character of Ascendia has on from the start, as its settings file and item_levels.json ask.</summary>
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
    public async Task A_new_character_wears_the_whole_set_with_its_bonus_and_can_put_it_on_again()
    {
        long id = CharacterCreationHandler.Make(Account, 1, "Setowner", 1, 0, 0, [-1, -1, -1, -1, -1]).Id;
        Assert.NotEqual(0, id);
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        session.BindAccount(Account, 1);
        session.State.CharacterId = id;
        session.State.CharacterLevel = 1;
        session.State.MapId = CharacterCreationHandler.StartingMap;
        Equipment.LoadFrom(session);

        Assert.True(ItemSets.TryGetItems(AdventurerSet, out var whole));
        var pieces = Equipment.All(session).Where(i => whole.Contains(i.Template)).ToList();
        Assert.Equal(whole.Order(), pieces.Select(p => p.Template).Order());
        Assert.All(pieces, p => Assert.Equal((true, 1, 1), (Equipment.IsWorn(p.Position), p.Quantity, DatabaseManager.ItemLevelRequirement(p.Template))));
        Assert.All(pieces, p => Assert.NotEmpty(p.Effects));

        // Each in a slot of its kind and of its own, taken off and put on again as a player does it, at level 1.
        Assert.All(pieces, p => Assert.True(Equipment.MayGoIn(p.Template, p.Position)));
        foreach (var (uid, slot) in pieces.Select(p => (p.Uid, p.Position)).ToList())
            foreach (int position in new[] { Equipment.Bag, slot })
            {
                await EquipmentHandler.MoveItemAsync(session, uid, position);
                Assert.Equal(position, Equipment.ByUid(session, uid)!.Position);
            }
        var (worn, bonus) = ItemSets.Standing(AdventurerSet, Equipment.WornTemplates(session));
        Assert.Equal(whole.Count, worn.Count);
        Assert.NotEmpty(bonus);
    }

    [Fact]
    public void Without_Ascendias_items_the_pieces_keep_the_games_levels_and_wait_in_the_bag()
    {
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = false, StartingAdventurerSet = true });
        Assert.Equal(9, DatabaseManager.ItemLevelRequirement(2474));
        Assert.All(CharacterCreationHandler.StarterItems, i => Assert.Equal(Equipment.Bag, i.Slot));
    }
}
