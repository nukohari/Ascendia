using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using JondoFix;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The bosses' cards drop from their boss in its dungeon and nowhere else.</summary>
[Collection("server rates")]
public sealed class BossCardsTests : IDisposable
{
    private const long Character = 8_900_102_734, Open = 192415750;
    private const int Crocabulia = 854, War = 6014, Kabaal = 6654, CrocabuliaCard = 21841, WarCard = 21842, KabaalCard = 21843;

    private readonly ServerSettings _before = ServerSettings.Current;

    public BossCardsTests()
    {
        // The drop bonus is there to see that it changes nothing.
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = true, DropBonusPercent = 200 });
        if (MapManager.GetMapInfo(Open) == null) MapManager.Initialize();
        DungeonManager.Initialize();
    }

    public void Dispose() => ServerSettings.UseForTests(_before);

    [Theory]
    [InlineData(7, Crocabulia, CrocabuliaCard, 20)]
    [InlineData(120, War, WarCard, 1)]
    [InlineData(121, War, WarCard, 1)]
    [InlineData(135, Kabaal, KabaalCard, 5)]
    public void Each_drops_from_its_boss_in_the_last_room_only(int dungeon, int boss, int card, double percent)
    {
        var run = DungeonManager.Get(dungeon)!;
        Assert.Contains(boss, run.Bosses);
        Assert.Equal([(card, percent)], BossCards.Of(boss, run.LastRoom));
        Assert.Empty(BossCards.Of(boss, run.FirstRoom));
        Assert.Empty(BossCards.Of(boss, Open));
        Assert.Empty(BossCards.Of(101, run.LastRoom));
    }

    [Fact]
    public void One_win_in_five_gives_a_card_and_never_two()
    {
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        session.BindAccount(Character, 1);
        session.State.CharacterId = Character;
        session.State.CharacterLevel = 200;
        using var scope = SessionContext.Push(session);
        long room = DungeonManager.Get(7)!.LastRoom;
        const int fights = 4000;
        var won = Enumerable.Range(0, fights).Select(_ => Loot(room, Crocabulia).GetValueOrDefault(CrocabuliaCard)).ToList();
        double expected = GroupPreview.Drops([new(Crocabulia, 1)], FightHandler.ProspectingOf(session), room, (_, _) => false).Single(d => d.Item == CrocabuliaCard).Percent;
        Assert.InRange(expected, 19, 30);
        Assert.InRange(won.Sum() * 100.0 / fights, expected * 0.85, expected * 1.15);
        Assert.True(won.Max() == 1);
        // The rarest is in the preview too, at its own chance.
        double war = GroupPreview.Drops([new(War, 1)], FightHandler.ProspectingOf(session), DungeonManager.Get(120)!.LastRoom, (_, _) => false).Single(d => d.Item == WarCard).Percent;
        Assert.Equal(expected / 20, war, 6);
    }

    [Fact]
    public void The_boss_is_drawn_in_the_middle_of_the_card_and_tilted_as_it_is()
    {
        // A white card of 40 by 40, and a red boss with nothing round it.
        var card = Enumerable.Repeat((byte)255, 40 * 40 * 4).ToArray();
        var boss = new byte[10 * 10 * 4];
        for (int y = 3; y < 7; y++) for (int x = 3; x < 7; x++) { boss[(y * 10 + x) * 4] = 255; boss[(y * 10 + x) * 4 + 3] = 255; }
        var made = CardPicture.With(card, 40, 40, boss, 10, 10);
        byte[] At(int x, int y) => made.Skip((y * 40 + x) * 4).Take(4).ToArray();
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, At(20, 20));
        // The card leans: its right side is lower than its left one. Rows are counted from the bottom.
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, At(28, 17));
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, At(31, 25));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, At(12, 23));
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, At(9, 14));
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, At(1, 1));
        Assert.Equal(card, CardPicture.With(card, 40, 40, new byte[400], 10, 10));
    }

    [Fact]
    public void A_card_comes_with_its_smaller_versions()
    {
        // Four by two: red, and see-through on the right half. Then 2 by 1 and 1 by 1, where red stays red and only fades.
        var card = Enumerable.Range(0, 8).SelectMany(i => i % 4 < 2 ? new byte[] { 255, 0, 0, 255 } : new byte[4]).ToArray();
        var made = CardPicture.WithSmaller(card, 4, 2, 3);
        Assert.Equal(card, made.Take(32));
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 0, 0, 0, 255, 0, 0, 128 }, made.Skip(32));
        Assert.Equal(made.Take(40), CardPicture.WithSmaller(card, 4, 2, 2));
    }

    private static Dictionary<int, int> Loot(long map, int boss)
    {
        var fight = new FightInstance(Character, map, 0);
        fight.AddPlayer(new Fighter { Id = Character, TeamId = 0, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
        fight.AddMonster(new Fighter { Id = -1, TeamId = 1, IsMonster = true, MonsterId = boss, Level = 220, MaxHP = 1, CurrentHP = 0 });
        return (Dictionary<int, int>)typeof(FightHandler).GetMethod("RollLoot", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [fight, 0, null, null])!;
    }
}
