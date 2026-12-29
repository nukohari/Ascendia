using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia
{
    /// <summary>The quick-action bar: what its switches keep, loot mode, the trip to the saved zaap, the bank and the summons.</summary>
    [Collection("MapManager")]
    public sealed class QuickActionsTests : IDisposable
    {
        private const long Character = 8_862_100_077, Other = 8_862_100_078;

        /// <summary>The Gobball Amulet, with characteristics that are rolled, and the Gobball Ring.</summary>
        private const int Amulet = 2422, Ring = 2475;

        private readonly bool _discovery = ServerSettings.Current.RequireZaapDiscovery;

        public QuickActionsTests()
        {
            MapManager.Initialize();
            Interactives.Initialize();
            // Without the houses' own doors, whatever another test had read before them.
            TeleportManager.Initialize();
            InteractiveRegistry.Initialize();
            Forgemagic.Initialize();
            using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString))
            {
                db.Open();
                ZaapDiscoveries.EnsureTable(db);
            }
            ServerSettings.Current.RequireZaapDiscovery = false;
            Clean();
        }

        public void Dispose()
        {
            ServerSettings.Current.RequireZaapDiscovery = _discovery;
            Clean();
        }

        private static void Clean()
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            foreach (string table in new[] { "CharacterAscendiaMarks", "CharacterItems" })
            {
                using var command = db.CreateCommand();
                command.CommandText = $"DELETE FROM {table} WHERE CharacterId IN ({Character}, {Other});";
                command.ExecuteNonQuery();
            }
            SavedPositions.Forget(Character);
            QuickActions.Forget();
        }

        private static Task<ClientPipe> PlayAsync(long map) => ClientPipe.OpenAsync(Character, Character, map, "QuickActions");

        [Fact]
        public void Only_the_summons_are_on_until_a_switch_is_pressed_and_each_character_has_its_own()
        {
            Assert.Equal(new[] { QuickActions.Summons }, QuickActions.Switches.Where(s => QuickActions.IsOn(Character, s)));
            foreach (string which in QuickActions.Switches) QuickActions.Set(Character, which, which != QuickActions.Summons);
            // As after a restart.
            QuickActions.Forget();
            Assert.Equal(QuickActions.Switches.Where(s => s != QuickActions.Summons), QuickActions.Switches.Where(s => QuickActions.IsOn(Character, s)));
            Assert.Equal(new[] { QuickActions.Summons }, QuickActions.Switches.Where(s => QuickActions.IsOn(Other, s)));

            QuickActions.Set(Character, QuickActions.Loot, false);
            Assert.False(QuickActions.IsOn(Character, QuickActions.Loot));
            QuickActions.Forget();
            Assert.False(QuickActions.IsOn(Character, QuickActions.Loot));
            Assert.True(QuickActions.IsOn(Character, QuickActions.Souls));
        }

        // ─── Loot mode ──────────────────────────────────────────────────────────────────

        private static List<PlayerItem> Drop(params (int Gid, int Count)[] loot)
        {
            object?[] given = [loot.ToDictionary(l => l.Gid, l => l.Count), null, null, null];
            typeof(FightHandler).GetMethod("EntregarBotin", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, given);
            return (List<PlayerItem>)given[1]!;
        }

        private static List<(int Gid, int Quantity, string Effects)> Bag()
            => DatabaseManager.LoadInventory(Character).Select(i => (i.ItemId, i.Quantity, i.RawEffects ?? "")).OrderBy(i => i.ItemId).ToList();

        [Fact]
        public async Task Loot_mode_drops_gear_at_its_lowest_onto_one_stack()
        {
            await using var pipe = await PlayAsync(CharacterCreationHandler.StartingMap);
            using var context = SessionContext.Push(pipe.Session);
            QuickActions.Set(Character, QuickActions.Loot, true);
            var template = Forgemagic.TemplateOf(Amulet)!;
            string lowest = Forgemagic.Serialize(Forgemagic.Lowest(template));
            Assert.NotEqual(Forgemagic.Serialize(Forgemagic.Perfect(template)), lowest);
            Assert.All(Forgemagic.Lowest(template), e => Assert.Equal(template.Lines.First(l => l.Effect == e.Effect).Min, (int)e.Value));

            // Two in one fight, and another kind beside them.
            Assert.Equal(2, Assert.Single(Drop((Amulet, 2), (Ring, 1)), p => p.ItemId == Amulet).Quantity);
            Assert.Equal((Amulet, 2, lowest), Bag().Single(i => i.Gid == Amulet));
            // And the next fight's go onto it.
            Assert.Equal(3, Assert.Single(Drop((Amulet, 1))).Quantity);
            Assert.Equal((Amulet, 3, lowest), Bag().Single(i => i.Gid == Amulet));
            Assert.Equal(3, Assert.Single(Equipment.All(pipe.Session), i => i.Template == Amulet).Quantity);
            Assert.Equal(1, Bag().Single(i => i.Gid == Ring).Quantity);

            // Off again, each is a piece of its own.
            QuickActions.Set(Character, QuickActions.Loot, false);
            Drop((Amulet, 2));
            Assert.Equal(new[] { 1, 1, 3 }, Bag().Where(i => i.Gid == Amulet).Select(i => i.Quantity).Order());
        }

        // ─── The two buttons ────────────────────────────────────────────────────────────

        private static long[] Zaaps() => ZaapDiscoveries.KnownMaps(Character)
            .Where(m => MapManager.GetMapInfo(m) is { } info && Interactives.AreaOfSubArea(info.SubAreaId) is not (45 or 48) && AscendiaGrounds.Of(m) == null)
            .Take(2).ToArray();

        [Fact]
        public async Task The_zaap_button_leads_to_the_saved_zaap_for_nothing_but_not_out_of_a_fight()
        {
            var zaaps = Zaaps();
            await using var pipe = await PlayAsync(zaaps[0]);
            using var context = SessionContext.Push(pipe.Session);
            var state = pipe.Session.State;
            state.CharacterLevel = 200;
            state.Kamas = 10;
            SavedPositions.Save(Character, zaaps[1]);

            state.IsInFight = true;
            await QuickActions.ToSavedZaapAsync(pipe.Session);
            Assert.Equal(zaaps[0], state.MapId);
            state.IsInFight = false;
            await QuickActions.ToSavedZaapAsync(pipe.Session);
            Assert.Equal((zaaps[1], 10L), (state.MapId, state.Kamas));
            Assert.Contains(state.CellId, MapManager.WalkableCells[zaaps[1]]);

            // None saved: the one it started beside.
            SavedPositions.Forget(Character);
            await QuickActions.ToSavedZaapAsync(pipe.Session);
            Assert.Equal(CharacterCreationHandler.StartingMap, state.MapId);
        }

        [Fact]
        public async Task The_bank_button_opens_the_bank_anywhere_and_closes_it_but_not_in_a_fight_nor_below_its_level()
        {
            await using var pipe = await PlayAsync(Zaaps()[0]);
            using var context = SessionContext.Push(pipe.Session);
            var state = pipe.Session.State;
            state.Kamas = 10_000;

            state.CharacterLevel = Bankers.MinimumLevel - 1;
            await QuickActions.BankAsync(pipe.Session);
            Assert.False(BankHandler.IsOpenFor(pipe.Session));
            state.CharacterLevel = 200;
            state.IsInFight = true;
            await QuickActions.BankAsync(pipe.Session);
            Assert.False(BankHandler.IsOpenFor(pipe.Session));
            state.IsInFight = false;
            await QuickActions.BankAsync(pipe.Session);
            Assert.True(BankHandler.IsOpenFor(pipe.Session));
            await QuickActions.BankAsync(pipe.Session);
            Assert.False(BankHandler.IsOpenFor(pipe.Session));
        }

        // ─── The summons ────────────────────────────────────────────────────────────────

        [Fact]
        public void With_summon_control_off_an_arakne_plays_by_itself()
        {
            var owner = new Fighter { Id = Character, Level = 200, MaxHP = 3000, CurrentHP = 3000 };
            var recipe = Summons.De(246, 3);
            Assert.NotNull(recipe);
            Fighter Born()
            {
                var summon = new Fighter { Id = -1, IsMonster = true, MonsterId = 246, Invocador = owner.Id };
                Summons.Characteristics(summon, recipe, owner);
                return summon;
            }

            var his = Born();
            Assert.True(his.ControlledBy(Character) && !his.OwnerSwitches);
            QuickActions.Set(Character, QuickActions.Summons, false);
            var free = Born();
            Assert.True(free.PlaysOnItsOwn);
            Assert.False(free.ControlledBy(Character));
            // Taken back in the middle of the fight.
            free.LeftToItself = false;
            Assert.True(free.ControlledBy(Character) && free.OwnerSwitches);
        }
    }
}
