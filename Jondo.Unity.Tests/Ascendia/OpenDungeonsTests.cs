using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.Tests.Quests;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The dungeons that asked for more than their key are entered with the key alone.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class OpenDungeonsTests : IDisposable
{
    private const long Character = 8_900_102_731;

    public OpenDungeonsTests()
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        if (MapManager.GetMapInfo(121373185) == null) MapManager.Initialize();
        DungeonManager.Initialize();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Npcs.Initialize();
        // The guardians' own replies: without them any answer at all would open a door.
        DungeonDoor.Initialize();
        NpcFights.Forget();
    }

    public void Dispose() => Clean();

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        foreach (string table in new[] { "CharacterQuests", "CharacterItems", "CharacterElements", "CharacterAchievementCounters", "CharacterDungeonProgress", "CharacterKeyring" })
        {
            using var c = db.CreateCommand();
            c.CommandText = $"DELETE FROM {table} WHERE CharacterId = {Character};";
            try { c.ExecuteNonQuery(); } catch (SqliteException) { }
        }
    }

    private static void GiveKey(ClientPipe p, DungeonManager.Dungeon dungeon) => GiveItem(p, dungeon.Required[^1].Item);

    private static void GiveItem(ClientPipe p, int item)
    {
        Assert.True(DatabaseManager.InsertCharacterItem(DatabaseManager.NextItemUid(), Character, item, 1, Equipment.Bag, null));
        Equipment.LoadFrom(p.Session);
    }

    private static async Task TalkAsync(ClientPipe p, int npc, long map)
    {
        p.Session.State.MapId = map;
        var spawn = Assert.Single(Npcs.OnMap(map), s => s.NpcId == npc);
        await NpcHandler.InteractAsync(p.Session, new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)spawn.ContextualId));
    }

    /// <summary>Every reply of the conversation tried, one path at a time, until one leads into a room of the dungeon.</summary>
    private static async Task<bool> GetsInAsync(ClientPipe p, int npc, long map, long room, int[] path, int depth = 0)
    {
        await NpcHandler.CloseAsync(p.Session);
        await TalkAsync(p, npc, map);
        foreach (int reply in path) await NpcHandler.ReplyAsync(p.Session, new(reply));
        if (p.Session.MapId == room) return true;
        if (p.Session.MapId != map || depth == 3) return false;
        foreach (long reply in p.Session.State.LastNpcReplies.ToArray())
            if (!path.Contains((int)reply) && await GetsInAsync(p, npc, map, room, [.. path, (int)reply], depth + 1)) return true;
        return false;
    }

    public static TheoryData<int> Dungeons() => new(OpenDungeons.All.Select(d => d.Dungeon));

    [Theory]
    [MemberData(nameof(Dungeons))]
    public async Task Its_key_and_nothing_else_opens_it_at_the_doorstep(int id)
    {
        var row = OpenDungeons.All.Single(d => d.Dungeon == id);
        var dungeon = DungeonManager.Get(id)!;
        await using var p = await ClientPipe.OpenAsync(Character, Character, row.Map);
        using var scope = SessionContext.Push(p.Session);
        p.Session.State.CharacterLevel = 200;
        QuestEngine.LoadFrom(Character);

        if (dungeon.Required.Count > 0)
        {
            Assert.False(await GetsInAsync(p, row.Npc, row.Map, dungeon.FirstRoom, []), "in without the key");
            // Martalo also takes people to the Sanctuary, which is no room of his dungeon.
            if (id == 121) p.Session.State.MapId = row.Map;
            Assert.Equal(row.Map, p.Session.MapId);
            GiveKey(p, dungeon);
        }
        Assert.True(await GetsInAsync(p, row.Npc, row.Map, dungeon.FirstRoom, []), $"{id} {dungeon.Name}");
        if (dungeon.Required.Count > 0) Assert.Equal(0, Equipment.HowMany(p.Session, dungeon.Required[^1].Item));
    }

    /// <summary>The Gelexta is entered by using a Multijely, and the Trankitronko's keeper only speaks to whoever stands in front of him.</summary>
    private static readonly int[] NotByTalkingFromAfar = [24, 30];

    [Fact]
    public async Task Every_dungeon_with_a_key_has_a_guardian_who_takes_it()
    {
        var shut = new List<string>();
        foreach (var dungeon in DungeonManager.All.Values.Where(d => d.Required.Count > 0 && OpenDungeons.MapOf(d.Id) == 0 && !NotByTalkingFromAfar.Contains(d.Id)))
        {
            long map = dungeon.EntranceMapId;
            Clean();
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            GiveKey(p, dungeon);
            bool open = false;
            foreach (int npc in Npcs.OnMap(map).GroupBy(n => n.NpcId).Where(g => g.Count() == 1).Select(g => g.Key).ToList())
            {
                if (open = await GetsInAsync(p, npc, map, dungeon.FirstRoom, [])) break;
                p.Session.State.MapId = map;
            }
            if (!open) shut.Add($"{dungeon.Id} {dungeon.Name}");
        }
        Assert.Empty(shut);
    }

    [Fact]
    public void Everybody_who_leaves_is_let_out_where_they_can_walk_on()
    {
        foreach (var row in OpenDungeons.All)
        {
            var dungeon = DungeonManager.Get(row.Dungeon)!;
            long expected = row.OwnExit ? dungeon.ExitMapId : row.Map;
            Assert.Equal(expected, DungeonManager.WayOut(dungeon));
            if (!dungeon.Authored) Assert.Equal(expected, DungeonHandler.RecordFightProgress(0, dungeon.FirstRoom, won: false));
            Assert.True(DungeonHandler.AfterAWinIn(0, dungeon.LastRoom).Map is var after
                        && (after == expected || after == DungeonExitRooms.AfterBoss(dungeon.LastRoom)?.MapId), $"{row.Dungeon}: {after}");
            Assert.NotEqual(0, dungeon.EntranceMapId);
            Assert.NotEqual(row.Map, dungeon.EntranceMapId);
        }
    }

    [Fact]
    public async Task A_quest_that_needs_the_room_after_the_boss_still_gets_it()
    {
        foreach (var row in OpenDungeons.All.Where(d => d.ExitFor != null))
        {
            var dungeon = DungeonManager.Get(row.Dungeon)!;
            Assert.NotNull(MapManager.GetMapInfo(dungeon.ExitMapId));
            foreach (int quest in row.ExitFor!)
            {
                Clean();
                await using var p = await ClientPipe.OpenAsync(Character, Character, dungeon.LastRoom);
                using var scope = SessionContext.Push(p.Session);
                QuestEngine.LoadFrom(Character);
                FightInstance Fight()
                {
                    var fight = new FightInstance(Character, dungeon.LastRoom, 0);
                    fight.AddPlayer(new Fighter { Id = Character, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
                    return fight;
                }
                Assert.Equal(row.Map, DungeonHandler.AfterAWinIn(Character, dungeon.LastRoom, Fight()).Map);
                await QuestEngine.StartAsync(p.Session, quest, ignoreCriteria: true);
                Assert.Equal(dungeon.ExitMapId, DungeonHandler.AfterAWinIn(Character, dungeon.LastRoom, Fight()).Map);
            }
        }
    }

    [Fact]
    public async Task Lorkos_asks_which_of_the_two_and_each_needs_its_own_key()
    {
        const int lorkos = 783;
        long map = OpenDungeons.MapOf(4);
        Assert.Equal(map, OpenDungeons.MapOf(53));
        Assert.Equal((-42, -17), (MapManager.GetMapInfo(map)!.PosX, MapManager.GetMapInfo(map)!.PosY));
        await using var p = await ClientPipe.OpenAsync(Character, Character, map);
        using var scope = SessionContext.Push(p.Session);
        p.Session.State.CharacterLevel = 200;
        QuestEngine.LoadFrom(Character);

        await TalkAsync(p, lorkos, map);
        Assert.Equal([2842, 2840, 2835], p.Session.State.LastNpcReplies);
        await NpcHandler.ReplyAsync(p.Session, new(2840));
        Assert.Equal((3211L, map), (p.Session.State.LastNpcQuestion, p.Session.MapId));
        await NpcHandler.ReplyAsync(p.Session, new(2831));
        Assert.Equal(3204, p.Session.State.LastNpcQuestion);
        var asked = new Game.NpcDialogQuestionEvent(3204, p.Session.State.LastNpcReplies.Select(id => new Game.VisibleReply((int)id, [])).ToArray(), []);
        Assert.Equal(["2842=The Minotoror.", "2840=The Minotot.", "2835=Not now, thank you."], OpenDungeons.InHisWords(lorkos, map, asked).DialogParams.Skip(1));
        Assert.Same(asked, OpenDungeons.InHisWords(lorkos, map + 1, asked));

        // The Minotot's key opens the Minotot's room and not the other.
        GiveKey(p, DungeonManager.Get(53)!);
        await NpcHandler.CloseAsync(p.Session);
        await TalkAsync(p, lorkos, map);
        Assert.Equal([2842, 2841, 2835], p.Session.State.LastNpcReplies);
        await NpcHandler.ReplyAsync(p.Session, new(2841));
        Assert.Equal(DungeonManager.Get(53)!.FirstRoom, p.Session.MapId);
    }

    [Fact]
    public async Task Lorkos_offers_the_keyring_only_where_it_still_opens_this_week()
    {
        const int lorkos = 783;
        long map = OpenDungeons.MapOf(4);
        try
        {
            foreach (int spent in new[] { 0, 53, 4 })
            {
                Clean();
                await using var p = await ClientPipe.OpenAsync(Character, Character, map);
                using var scope = SessionContext.Push(p.Session);
                p.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                foreach (int id in new[] { 4, 53 }) DungeonKeyring.RestoreFreeEntry(Character, id);
                GiveItem(p, DungeonHandler.Keyring);
                if (spent != 0) DungeonKeyring.SpendFreeEntry(Character, spent, DateTime.Now);
                await TalkAsync(p, lorkos, map);
                long[] offered = spent switch { 0 => [6610, 6625, 2835], 53 => [6610, 2840, 2835], _ => [2842, 6625, 2835] };
                Assert.Equal(offered, p.Session.State.LastNpcReplies);
            }
        }
        finally { foreach (int id in new[] { 4, 53 }) DungeonKeyring.RestoreFreeEntry(Character, id); }
    }

    /// <summary>Otomai's Ark, [-55,-4]: its guardian only stands at his own door in there, which is walked to from outside (owner, 2026-12-29).</summary>
    [Fact]
    public async Task Captain_Flams_keeps_the_ark_at_its_own_door_only()
    {
        const int ark = 39, flams = 942;
        const long outside = 159492, door = 22546944, coast = 154642;
        var dungeon = DungeonManager.Get(ark)!;
        Assert.DoesNotContain(Npcs.OnMap(coast), n => n.NpcId == flams);
        Assert.Equal((-55, -4), (MapManager.GetMapInfo(door)!.PosX, MapManager.GetMapInfo(door)!.PosY));
        Assert.Equal(door, DungeonTravel.DoorOf(dungeon));
        Assert.Equal(door, DungeonManager.WayOut(dungeon));

        Interactives.Initialize();
        TeleportManager.Initialize();
        await using var p = await ClientPipe.OpenAsync(Character, Character, outside);
        using var scope = SessionContext.Push(p.Session);
        p.Session.State.CharacterLevel = 200;
        QuestEngine.LoadFrom(Character);
        foreach (int passage in new[] { 435652, 503678, 433979 })
            await TeleportHandler.UseAsync(p.Session, passage, TeleportManager.UseSkill);
        Assert.Equal(door, p.Session.MapId);
        GiveKey(p, dungeon);
        Assert.True(await GetsInAsync(p, flams, door, dungeon.FirstRoom, []));
    }

    /// <summary>No guardian anywhere offers the keyring to who has none, nor to who has spent its week there.</summary>
    [Fact]
    public async Task No_guardian_offers_a_keyring_that_would_not_open()
    {
        var wrong = new List<string>();
        int asked = 0;
        foreach (var dungeon in DungeonManager.All.Values.Where(d => d.OnKeyring && d.FirstRoom != 0))
        {
            long map = OpenDungeons.MapOf(dungeon.Id) is var open and not 0 ? open : dungeon.EntranceMapId;
            foreach (int npc in Npcs.OnMap(map).Select(n => n.NpcId).Distinct().Where(n => DungeonDoor.For(n).Keyring != 0 && DungeonManager.AtEntrance(map, n)?.Id == dungeon.Id))
            {
                long reply = DungeonDoor.For(npc).Keyring;
                foreach (bool owned in new[] { false, true })
                {
                    Clean();
                    await using var p = await ClientPipe.OpenAsync(Character, Character, map);
                    using var scope = SessionContext.Push(p.Session);
                    p.Session.State.CharacterLevel = 200;
                    QuestEngine.LoadFrom(Character);
                    if (owned)
                    {
                        GiveItem(p, DungeonHandler.Keyring);
                        DungeonKeyring.SpendFreeEntry(Character, dungeon.Id, DateTime.Now);
                    }
                    if (Npcs.OnMap(map).Count(n => n.NpcId == npc) != 1) continue;
                    await TalkAsync(p, npc, map);
                    asked++;
                    if (p.Session.State.LastNpcReplies.Contains(reply)) wrong.Add($"{dungeon.Id} {dungeon.Name}, {npc}, owned {owned}");
                }
                DungeonKeyring.RestoreFreeEntry(Character, dungeon.Id);
            }
        }
        Assert.True(asked > 100, $"{asked}");
        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData(3, 774)]   // Lord Crow, without the three feathers
    [InlineData(4, 783)]   // the Minotoror, without the two relics
    [InlineData(53, 783)]  // the Minotot
    public async Task The_own_door_asks_only_for_the_key(int id, int npc)
    {
        var dungeon = DungeonManager.Get(id)!;
        await using var p = await ClientPipe.OpenAsync(Character, Character, dungeon.EntranceMapId);
        using var scope = SessionContext.Push(p.Session);
        p.Session.State.CharacterLevel = 200;
        QuestEngine.LoadFrom(Character);
        Assert.False(await GetsInAsync(p, npc, dungeon.EntranceMapId, dungeon.FirstRoom, []));
        GiveKey(p, dungeon);
        Assert.True(await GetsInAsync(p, npc, dungeon.EntranceMapId, dungeon.FirstRoom, []));
    }

    [Fact]
    public void The_guardians_stand_on_free_ground_apart_from_each_other_and_only_a_season_shuts_Vulkania()
    {
        foreach (var guardian in OpenDungeons.Guardians)
        {
            Assert.Contains(guardian.Cell, MapManager.WalkableCells[guardian.Map]);
            Assert.Single(Npcs.Of(guardian.Map), s => s.Cell == guardian.Cell);
            Assert.DoesNotContain(Interactives.ElementsOf(guardian.Map), e => e.Cell == guardian.Cell);
        }
        foreach (string file in new[] { "interactives/teleports.json", "interactives/floor_passages.json", "npcs/dialogues.json" })
            Assert.DoesNotContain("Sc=979&Qf=741", File.ReadAllText(Paths.ContentFile(file)));
    }
}
