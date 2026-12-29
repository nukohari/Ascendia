using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>Each player has the tutorial island alone (owner, 2026-12-28), and only the island.</summary>
[Collection("MapManager")]
public sealed class PrivateIslandTests : IAsyncLifetime
{
    private const long Account = 8_970_000_101, Street = 191106050;
    private readonly long _island = AscendiaGrounds.WithZaap.First().Map;
    private long _anna, _ben;
    private ClientPipe _one = null!, _two = null!;

    public async Task InitializeAsync()
    {
        _anna = Create(Account, "Island-Anna");
        _ben = Create(Account + 1, "Island-Ben");
        _one = await ClientPipe.OpenAsync(Account, _anna, _island, "Island-Anna");
        _two = await ClientPipe.OpenAsync(Account + 1, _ben, _island, "Island-Ben");
    }

    public async Task DisposeAsync()
    {
        await _one.DisposeAsync();
        await _two.DisposeAsync();
        DatabaseManager.DeleteCharacter(_anna, Account);
        DatabaseManager.DeleteCharacter(_ben, Account + 1);
    }

    private static long Create(long account, string name)
        => DatabaseManager.CreateCharacter(account, 1, name, 8, 0, 1, [-1, -1, -1, -1, -1], Street, 300, 0, 0, Array.Empty<(int, int)>());

    private void Both(long map) => _one.Session.State.MapId = _two.Session.State.MapId = map;

    [Fact]
    public void Two_players_on_the_island_neither_see_nor_hear_each_other_and_on_a_street_they_do()
    {
        using var scope = SessionContext.Push(_one.Session);
        Assert.Empty(MapInformationMessages.OtherPlayers(_one.Session, _anna));
        Assert.Equal([_one.Session], _one.Session.Map.Recipients());
        Assert.Equal([_one.Session], SessionRegistry.OnMap(_island));
        Assert.False(_one.Session.Map.Plain);
        Assert.False(_one.Session.Map.SameInstance(_two.Session.Map));

        Both(Street);
        Assert.Contains(_two.Session, MapInformationMessages.OtherPlayers(_one.Session, _anna));
        Assert.Contains(_two.Session, _one.Session.Map.Recipients());
        Assert.Contains(_two.Session, SessionRegistry.OnMap(Street));
        Assert.True(_one.Session.Map.SameInstance(_two.Session.Map));
    }

    [Fact]
    public async Task Coming_and_going_is_told_to_nobody_on_the_island_and_to_the_street()
    {
        _one.Session.State.MapId = Street;
        var street = _one.Session.Map;
        _one.Session.State.MapId = _island;
        Assert.Equal((0, 0), await MapPresenceService.Live.TravelAsync(_one.Session, street));
        await _two.Quiet();

        // Back out, where the other one is by now.
        var island = _one.Session.Map;
        Both(Street);
        Assert.Equal(1, (await MapPresenceService.Live.TravelAsync(_one.Session, island)).llega);
    }

    [Fact]
    public async Task A_player_cannot_be_challenged_or_asked_to_trade_from_another_island()
    {
        using var scope = SessionContext.Push(_one.Session);
        await TradeHandler.RequestAsync(_one.Session, _ben);
        await ChallengeDuelHandler.OfferAsync(_one.Session, new(_ben, true, 300));
        await _two.Quiet();
        Assert.False(Duels.Busy(_ben));
        Assert.True(AscendiaGrounds.Apart(_one.Session.State, _two.Session.State));
        Both(Street);
        Assert.False(AscendiaGrounds.Apart(_one.Session.State, _two.Session.State));
    }
}
