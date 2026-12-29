using System;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>What JondoEmu adds to the original game, on by default and off as Ascendia sets it. They run alone: the settings are the whole process's.</summary>
[Collection("server rates")]
public sealed class JondoAdditionsTests : IDisposable
{
    private const int Hats = 5548, Thief = 2170;
    private readonly ServerSettings _before = ServerSettings.Current;

    public void Dispose()
    {
        ServerSettings.UseForTests(_before);
        Npcs.Initialize();
    }

    private static void Use(bool additions)
    {
        ServerSettings.UseForTests(new ServerSettings { JondoAdditions = additions });
        Npcs.Initialize();
    }

    [Fact]
    public void They_are_there_unless_switched_off()
    {
        Use(additions: true);
        Assert.Equal(1, JondoCoin.RewardFor(1));
        Assert.Equal(4, DimensionPortals.OnMap(DimensionPortals.VillageMap).Count());
        Assert.Contains(Npcs.Of(DimensionPortals.VillageMap), npc => npc.NpcId == Hats);
        Assert.Equal(4, KoliseoHandler.CountOpen());
    }

    [Fact]
    public void Switched_off_none_is_and_the_original_content_stays()
    {
        Use(additions: true);
        int elsewhere = Npcs.Maps.Where(map => map != DimensionPortals.VillageMap).Sum(map => Npcs.Of(map).Count);

        Use(additions: false);
        Assert.Equal(0, JondoCoin.RewardFor(200));
        Assert.Empty(DimensionPortals.All);
        Assert.Null(DimensionPortals.OfType(1));
        Assert.Null(DimensionPortals.ByContext(DimensionPortals.ContextBase - 1));
        Assert.False(ArenaMessages.Modes().Modes.Last().Enabled);
        Assert.Equal(3, KoliseoHandler.CountOpen());
        // The village keeps its quest's thief, and every other map all of its NPCs.
        Assert.Equal([Thief], Npcs.Of(DimensionPortals.VillageMap).Select(npc => npc.NpcId));
        Assert.Equal(elsewhere, Npcs.Maps.Where(map => map != DimensionPortals.VillageMap).Sum(map => Npcs.Of(map).Count));
    }

    [Fact]
    public void Ascendia_switches_them_off_and_of_the_starting_kit_keeps_the_set()
    {
        var settings = AscendiaRatesTests.Ascendia();
        Assert.False(settings.JondoAdditions || settings.SimulatedPlayers || settings.EnableLobbyBots || settings.RandomLoot
            || settings.Hardcore || settings.OpenWorld || settings.HavenBagLottery);
        Assert.True(settings.StartingAdventurerSet);
        Assert.Equal((0L, 0), (settings.StartingKamas, settings.StartingScrollStats));
    }
}
