using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Ascendia
{
    /// <summary>The bosses' mechanics that are off or changed for everybody, and a dungeon run with the rest of them off.</summary>
    [Collection("MapManager")]
    public sealed class BossRulesTests(ITestOutputHelper output)
    {
        private const long Me = 8_862_100_071, Friend = 8_862_100_072;
        private const int Nagate = 6256, Dazahk = 5319, Kabaal = 6654, TalKasha = 4744, Harebourg = 3416, Invulnerable = 56;

        /// <summary>A rule that names no row would leave its mechanic as it was, and nobody would know.</summary>
        [Fact]
        public void Every_rule_names_a_row_the_catalogue_has()
        {
            var bosses = BossMechanics.Current.Bosses;
            Assert.NotEmpty(bosses);
            MobSpawnManager.EnsureMonsterData();
            var wrong = new List<string>();
            void Check(string boss, string text)
            {
                var name = BossMechanics.RowName.Parse(text);
                bool found = false;
                for (int grade = 1; grade <= 30 && !found; grade++) found = SpellEffects.De(name.Spell, grade).Any(r => name.Names(grade, r));
                if (!found) wrong.Add($"{boss}: {text}");
            }
            foreach (var boss in bosses)
            {
                Assert.All(boss.Monsters, m => Assert.NotNull(MobSpawnManager.GetMonsterData(m)));
                foreach (var row in boss.AllOff ?? []) Check(boss.Name, row);
                foreach (var m in boss.Mechanics)
                {
                    foreach (var row in (m.Skip ?? []).Concat(m.Change?.Skip ?? []).Concat((m.Change?.Rows ?? []).Select(r => r.Row))) Check(boss.Name, row);
                    if (m.Skip == null && m.Open == null && !m.Bare) wrong.Add($"{boss.Name}: {m.Id} turns nothing off");
                }
            }
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
            Assert.Equal(bosses.Sum(b => b.Monsters.Length), bosses.SelectMany(b => b.Monsters).Distinct().Count());
        }

        /// <summary>Every listed boss, fought where it lives for a few rounds, as everybody finds it and with everything off.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public Task What_is_off_shields_no_boss(bool allOff) => InTheWorldAsync(async pipe =>
        {
            var wrong = new List<string>();
            foreach (var boss in BossMechanics.Current.Bosses)
                foreach (int monster in boss.Monsters)
                {
                    if (RoomOf(monster) == 0) { output.WriteLine($"{boss.Name} {monster}: no dungeon"); continue; }
                    var fight = await FightAsync(pipe, monster, allOff);
                    var it = fight.Rojo.First(m => m.MonsterId == monster);
                    bool open = boss.Mechanics.Any(m => m.Open != null && (allOff || !m.On)), bare = boss.Mechanics.Any(m => m.Bare && (allOff || !m.On));
                    int[] resistances = [it.NeutralResPct, it.EarthResPct, it.FireResPct, it.WaterResPct, it.AirResPct];
                    if (bare && resistances.Any(r => r >= 100)) wrong.Add($"{boss.Name} {monster}: resists {string.Join("/", resistances)}");
                    for (int turn = 0; turn < 10 && it.IsAlive; turn++)
                    {
                        if (open && Shielded(it)) { wrong.Add($"{boss.Name} {monster}: shielded at turn {turn} by {string.Join(",", it.Buffs.Estados)}"); break; }
                        await TurnAsync(fight);
                        if (!fight.Azul.Any(p => p.IsAlive)) break;
                    }
                    if (!it.IsAlive) wrong.Add($"{boss.Name} {monster}: died by itself");
                    if (allOff && !fight.Azul.Any(p => p.IsAlive)) wrong.Add($"{boss.Name} {monster}: killed the player");
                }
            Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        });

        [Fact]
        public Task Nagate_starts_where_the_players_can_walk_to_her() => InTheWorldAsync(async pipe =>
        {
            for (int i = 0; i < 5; i++)
            {
                var fight = await FightAsync(pipe, Nagate, false, start: false);
                var her = fight.Rojo.First(m => m.MonsterId == Nagate);
                Assert.True(Reached(fight).Contains(her.CellId), $"starts at {her.CellId}");
                Assert.Single(fight.Todos, f => f.CellId == her.CellId);
                await StartAsync(fight);
                for (int turn = 0; turn < 6; turn++) await TurnAsync(fight);
                Assert.True(Reached(fight).Contains(her.CellId), $"is at {her.CellId}");
                Assert.True(Shielded(her));   // From range, still.
            }
        });

        [Fact]
        public Task A_push_takes_fifteen_off_Dazahk() => InTheWorldAsync(async pipe =>
        {
            const int Stubbygerness = 10347, EveryElementResistance = 101;
            var fight = await FightAsync(pipe, Dazahk, false);
            var him = fight.Rojo.First(m => m.MonsterId == Dazahk);
            int Lost() => Math.Abs(him.Buffs.De(EveryElementResistance, fight.RoundNumber));
            int before = Lost();
            await FightHandler.AplicarEfectosAsync(null, fight, him, Stubbygerness, 1, him, EffectEngine.AlLanzar, him.CellId);
            Assert.Equal(before + 15, Lost());
        });

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public Task One_glyph_opens_Tal_Kasha(bool untouched, bool opens) => InTheWorldAsync(async pipe =>
        {
            var fight = await FightAsync(pipe, TalKasha, false, start: false, beside: 4741);
            if (untouched) fight.BossRules = null;
            await StartAsync(fight);
            var her = fight.Rojo.First(m => m.MonsterId == TalKasha);
            Assert.True(her.Buffs.TieneEstado(Invulnerable));
            var ally = fight.Rojo.First(m => m.MonsterId == 4741);   // The glyphs belong to the monsters who came back.
            await FightHandler.AplicarEfectosAsync(null, fight, ally, 7868, 5, ally, EffectEngine.AlLanzar, ally.CellId);
            Assert.Equal(opens, !her.Buffs.TieneEstado(Invulnerable));
        });

        [Fact]
        public void The_third_arm_is_what_transforms_Kabaal()
        {
            var rules = new BossMechanics.Rules([BossMechanics.Of(Kabaal)!], allOff: false);
            var rows = rules.Rows(19798, 5, SpellEffects.De(19798, 5));
            Assert.Contains(rows, r => r.EffectId == 950 && (r.Value == 2354 || r.DiceNum == 2354));
            Assert.Contains(rows, r => r.EffectId == 1160 && r.DiceSide == 10);
        }

        // ─── The choice in the window ───────────────────────────────────────────────────

        [Fact]
        public Task Beating_it_with_the_mechanics_on_unlocks_that_difficulty_alone() => InTheWorldAsync(async pipe =>
        {
            int dungeon = DungeonMechanics.DungeonAt(RoomOf(TalKasha));
            var entry = DungeonTravel.All().Single(e => e.Id == dungeon);
            JsonElement Shown() => JsonSerializer.SerializeToElement(DungeonMechanics.InWindow(pipe.Session, entry));

            Assert.False(Shown().GetProperty("unlocked").GetBoolean());
            Assert.Contains("Beat it on Normal", DungeonMechanics.Choose(pipe.Session, dungeon, true));

            var fight = await FightAsync(pipe, TalKasha, null);
            Assert.False(fight.MechanicsOff);
            await DungeonMechanics.FightEndedAsync(pipe.Session, fight, won: false);
            Assert.False(Shown().GetProperty("unlocked").GetBoolean());
            await DungeonMechanics.FightEndedAsync(pipe.Session, fight, won: true);
            Assert.True(Shown().GetProperty("unlocked").GetBoolean());
            Assert.False(Shown().GetProperty("off").GetBoolean());

            Assert.Equal("", DungeonMechanics.Choose(pipe.Session, dungeon, true));
            Assert.True(Shown().GetProperty("off").GetBoolean());
            Assert.True((await FightAsync(pipe, TalKasha, null)).MechanicsOff);

            // Another difficulty is another win, and one with the mechanics off is none.
            AscendiaStore.SaveDifficulty(Me, "mythic");
            Assert.False(Shown().GetProperty("unlocked").GetBoolean());
            Assert.False((await FightAsync(pipe, TalKasha, null)).MechanicsOff);
            var off = await FightAsync(pipe, TalKasha, true);
            await DungeonMechanics.FightEndedAsync(pipe.Session, off, won: true);
            Assert.False(Shown().GetProperty("unlocked").GetBoolean());
        });

        [Fact]
        public Task In_a_group_the_leader_s_win_and_choice_count() => InTheWorldAsync(async pipe =>
        {
            await using var friend = await ClientPipe.OpenAsync(Friend, Friend, pipe.Session.State.MapId, "Leader");
            int dungeon = DungeonMechanics.DungeonAt(RoomOf(TalKasha));
            AscendiaStore.SaveMechanicsBeaten(Me, dungeon, "normal");
            AscendiaStore.SaveMechanicsOff(Me, dungeon, "normal", true);
            var party = Parties.Create(Friend);
            Assert.True(Parties.Invite(party, Me, Friend) && Parties.Accept(party, Me));
            try
            {
                Assert.Same(party, Parties.Of(Me));
                Assert.False((await FightAsync(pipe, TalKasha, null)).MechanicsOff);
                Assert.Contains("Leader leads your group", DungeonMechanics.Choose(pipe.Session, dungeon, false));
                AscendiaStore.SaveMechanicsBeaten(Friend, dungeon, "normal");
                AscendiaStore.SaveMechanicsOff(Me, dungeon, "normal", false);
                AscendiaStore.SaveMechanicsOff(Friend, dungeon, "normal", true);
                Assert.True((await FightAsync(pipe, TalKasha, null)).MechanicsOff);
            }
            finally { Parties.Dissolve(party); }
        });

        /// <summary>A choice shown on a dungeon whose fights would never look at it is a broken promise.</summary>
        [Fact]
        public Task Every_choice_shown_is_the_one_its_boss_fight_reads() => InTheWorldAsync(pipe =>
        {
            foreach (var e in DungeonTravel.All().Where(e => DungeonMechanics.LeftOf(e.Beaten).Count > 0))
            {
                output.WriteLine($"{e.Id} {e.Name}: {string.Join(" / ", DungeonMechanics.LeftOf(e.Beaten).Select(l => l.Boss + ": " + l.Mechanic.Text))}");
                foreach (int boss in e.Beaten.Where(b => BossMechanics.Of(b)?.Mechanics.Any(m => m.On) == true))
                    Assert.Contains(DungeonManager.All.Values, d => d.Bosses.Contains(boss) && DungeonMechanics.DungeonAt(d.LastRoom) == e.Id);
            }
            foreach (var b in BossMechanics.Current.Bosses.Where(b => b.Mechanics.Any(m => m.On)))
                if (!DungeonTravel.All().Any(e => e.Beaten.Intersect(b.Monsters).Any())) output.WriteLine($"NOT IN THE WINDOW: {b.Name}");
            return Task.CompletedTask;
        });

        // ─── Playing them ───────────────────────────────────────────────────────────────

        private static long RoomOf(int monster)
            => DungeonManager.All.Values.Where(d => d.Bosses.Contains(monster)).Select(d => d.LastRoom).FirstOrDefault(r => r > 0);

        private static bool Shielded(Fighter who)
            => who.Buffs.Estados.Any(s => SpellStates.Of(s) is { } f && (f.Invulnerable || f.InvulnerableMelee || f.InvulnerableRange));

        private static HashSet<int> Reached(FightInstance fight)
        {
            var floor = MapManager.GetFightWalkable(fight.MapId)!;
            var reached = new HashSet<int>(fight.BluePlacementCells.Where(floor.Contains));
            var next = new Queue<int>(reached);
            while (next.TryDequeue(out int cell))
                foreach (int beside in MapGeometry.GetNeighbors(cell))
                    if (floor.Contains(beside) && reached.Add(beside)) next.Enqueue(beside);
            return reached;
        }

        /// <param name="off">Null leaves it to what the characters chose.</param>
        private static async Task<FightInstance> FightAsync(ClientPipe pipe, int monster, bool? off, bool start = true, int beside = 0)
        {
            long room = RoomOf(monster);
            var group = MobSpawnManager.ComposeOffMap(beside == 0 ? [(monster, 1)] : [(monster, 1), (beside, 1)])!;
            pipe.Session.State.MapId = room;
            await FightHandler.InitiateFightFromMobCollision(pipe.ToClient, group, room);
            var fight = FightHandler.FightOf(pipe.Session.State.CharacterId)!;
            Assert.NotNull(fight);
            if (off is { } all && all != fight.MechanicsOff) { fight.MechanicsOff = all; BossMechanics.Prepare(fight); }
            foreach (var player in fight.Azul) player.MaxHP = player.CurrentHP = 5_000_000;
            if (start) await StartAsync(fight);
            return fight;
        }

        private static async Task StartAsync(FightInstance fight)
        {
            fight.StartFight();
            foreach (var m in fight.Todos.Where(f => f.IsMonster).ToList()) await FightHandler.LanzarLaConductaAsync(null, fight, m);
            fight.CloseTheStart();
        }

        private static async Task TurnAsync(FightInstance fight)
        {
            var who = fight.CurrentFighter;
            await FightHandler.ApplyDuePendingAsync(null, fight);
            FightHandler.TurnStartSweep(fight, who);
            who.StartTurn(fight.RoundNumber);
            await FightHandler.QuitarLosGlifosCaducadosAsync(fight, who);
            await FightHandler.DispararLosGlifosAsync(null, fight, who, alPisar: false);
            await FightHandler.DispararAsync(null, fight, who, EffectEngine.AlEmpezarElTurno);
            await FightHandler.DispararAsync(null, fight, who, EffectEngine.AlAcabarElTurno);
            fight.CloseTheTurn();
            fight.NextTurn();
        }

        private static void Forget()
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = $"DELETE FROM CharacterDungeonMechanics WHERE CharacterId IN ({Me}, {Friend});";
            command.ExecuteNonQuery();
            AscendiaStore.SaveDifficulty(Me, "normal");
            AscendiaStore.SaveDifficulty(Friend, "normal");
        }

        private static async Task InTheWorldAsync(Func<ClientPipe, Task> body)
        {
            MapManager.Initialize();
            Interactives.Initialize();
            DungeonManager.Initialize();
            Npcs.Initialize();
            DungeonDoor.Initialize();
            MobSpawnManager.EnsureMonsterData();
            Forget();
            await using var pipe = await ClientPipe.OpenAsync(Me, Me, 191105026, "BossRules");
            var drain = pipe.FromServer.CopyToAsync(Stream.Null);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            try { await body(pipe); }
            finally { Forget(); }
        }
    }
}
