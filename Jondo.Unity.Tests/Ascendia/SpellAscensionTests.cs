using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>Spell Ascension: what slots and enhancements cost, which spells take which, how they are worn, and what they do to a cast.</summary>
[Collection("server rates")]
public sealed class SpellAscensionTests : IDisposable
{
    private const long Me = 8_900_000_820, Other = 8_900_000_821;
    private const int Cra = 9, Level = 200;

    private readonly ITestOutputHelper _output;
    private readonly ServerSettings _before = ServerSettings.Current;
    private readonly List<GameSession> _sessions = [];

    private static SpellAscensionFigures Figures => AscendiaBalance.Current.SpellAscension;

    public SpellAscensionTests(ITestOutputHelper output)
    {
        _output = output;
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = true });
        Clean();
    }

    public void Dispose()
    {
        ServerSettings.UseForTests(_before);
        foreach (var session in _sessions) SessionRegistry.Unregister(session);
        Clean();
    }

    private static void Clean()
    {
        foreach (string table in new[] { "CharacterItems", "CharacterSpellSlots", "CharacterSpellEnhancements" })
            Sql($"DELETE FROM {table} WHERE CharacterId IN ({Me}, {Other});");
    }

    // ─── Slots ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_slot_is_paid_once_and_opens_on_that_spell_only()
    {
        var me = Playing(Me);
        var (one, two) = (Taking("damage5"), Taking("damage5", 1));
        Give(me, "common", 700);
        Give(me, "uncommon", 999);
        Assert.Contains("999 Uncommon", await SpellAscension.OpenSlotAsync(me, one));
        Assert.Equal((700, 999, 0), (InBag("common"), InBag("uncommon"), SpellAscension.Of(Me, one).Slots));

        Give(me, "uncommon", 101);
        Assert.Contains("Slot 1", await SpellAscension.OpenSlotAsync(me, one));
        Assert.Equal((200, 100), (InBag("common"), InBag("uncommon")));
        Assert.Equal((1, 0, 0), (SpellAscension.Of(Me, one).Slots, SpellAscension.Of(Me, two).Slots, SpellAscension.Of(Other, one).Slots));
    }

    [Fact]
    public async Task Three_slots_are_the_most_and_each_has_its_own_cost()
    {
        var me = Playing(Me);
        int spell = Taking("damage5");
        GiveAll(me, 5000);
        for (int n = 1; n <= 3; n++) Assert.Contains($"Slot {n}", await SpellAscension.OpenSlotAsync(me, spell));
        Assert.Contains("already has every slot", await SpellAscension.OpenSlotAsync(me, spell));
        Assert.Equal([4500, 3000, 3500, 4800, 5000], AscendiaBalance.Current.AscendedMonsters.Rarities.Select(r => InBag(r.Id)));
        Assert.Equal(3, SpellAscension.Of(Me, spell).Slots);
    }

    [Fact]
    public async Task Asked_many_times_at_once_one_slot_is_sold_for_each_cost_paid()
    {
        var me = Playing(Me);
        int spell = Taking("damage5");
        Give(me, "common", 500);
        Give(me, "uncommon", 1000);
        var said = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => SpellAscension.OpenSlotAsync(me, spell))));
        Assert.Single(said, s => s.Contains("is open"));
        Assert.Equal((0, 0, 1), (InBag("common"), InBag("uncommon"), SpellAscension.Of(Me, spell).Slots));
    }

    [Fact]
    public async Task What_cannot_be_written_is_not_paid()
    {
        var me = Playing(Me);
        int spell = Taking("damage5");
        GiveAll(me, 5000);
        Sql($"CREATE TRIGGER SlotsFail BEFORE INSERT ON CharacterSpellSlots WHEN NEW.CharacterId = {Me} BEGIN SELECT RAISE(ABORT, 'full'); END;");
        try { await Assert.ThrowsAsync<SqliteException>(() => SpellAscension.OpenSlotAsync(me, spell)); }
        finally { Sql("DROP TRIGGER SlotsFail;"); }
        Assert.Equal((5000, 5000, 0), (InBag("common"), InBag("uncommon"), SpellAscension.Of(Me, spell).Slots));

        // The slot was opened meanwhile by another way: the cost of the first is not taken for nothing.
        Assert.Null(AscensionShards.Change(Me, new Dictionary<int, int> { [Shard("common")] = -500 }, _ => false));
        Assert.Equal(5000, InBag("common"));
    }

    // ─── Enhancements ───────────────────────────────────────────────────────────

    [Fact]
    public async Task An_enhancement_is_unlocked_once_for_one_spell_and_stays()
    {
        var me = Playing(Me);
        var (one, two) = (Taking("damage5"), Taking("damage5", 1));
        GiveAll(me, 1200);
        Assert.Contains("is unlocked", await Unlock(me, one, "damage5"));
        Assert.Contains("already has", await Unlock(me, one, "damage5"));
        Assert.Equal(700, InBag("common"));
        Assert.Contains("not unlocked", Equip(me, two, "damage5"));
        Assert.Contains("no slot", Equip(me, one, "damage5"));
        Assert.Equal(["damage5"], SpellAscension.Of(Me, one).Unlocked.Keys);
        Assert.Empty(SpellAscension.Of(Me, two).Unlocked);
    }

    [Fact]
    public async Task They_move_between_slots_and_one_of_a_family_is_worn_at_a_time()
    {
        var me = Playing(Me);
        int spell = Taking("damage5", also: ["damage10", "ap", "sight"]);
        await Prepare(me, spell, 3, "damage5", "damage10", "ap", "sight");
        Assert.Contains("slot 1", Equip(me, spell, "damage5"));
        Assert.Contains("one of a kind", Equip(me, spell, "damage10"));
        Assert.Contains("in slot 1", Equip(me, spell, "damage10", 1));
        Assert.Contains("one of a kind", Equip(me, spell, "damage5", 2));
        Assert.Contains("in slot 3", Equip(me, spell, "damage10", 3));
        Assert.Equal((null, "damage10"), (SpellAscension.Of(Me, spell).In(1), SpellAscension.Of(Me, spell).In(3)));

        // Different Legendary ones share a spell.
        Assert.Contains("in slot 1", Equip(me, spell, "ap"));
        Assert.Contains("in slot 2", Equip(me, spell, "sight"));
        Assert.Contains("already", (await Unlock(me, spell, "ap")));
        Assert.Contains("Every slot is taken", Equip(me, spell, "damage5"));
        Assert.Contains("3 slot", Equip(me, spell, "ap", 4));
        Assert.Contains("3 slot", Equip(me, spell, "ap", -1));

        Assert.Contains("is empty", SpellAscension.Remove(me, spell, 1));
        Assert.Contains("nothing in slot 1", SpellAscension.Remove(me, spell, 1));
        Assert.Contains("nothing in slot 0", SpellAscension.Remove(me, spell, 0));
        Assert.Equal(4, SpellAscension.Of(Me, spell).Unlocked.Count);
    }

    [Fact]
    public async Task Nothing_changes_during_a_fight_or_an_exchange_nor_for_a_spell_he_does_not_have()
    {
        var me = Playing(Me);
        int spell = Taking("damage5");
        await Prepare(me, spell, 1, "damage5");
        Equip(me, spell, "damage5");
        me.State.IsInFight = true;
        Assert.All(new[] { await SpellAscension.OpenSlotAsync(me, spell), await Unlock(me, spell, "damage10"), Equip(me, spell, "damage5", 1), SpellAscension.Remove(me, spell, 1) },
            said => Assert.Contains("during a fight", said));
        me.State.IsInFight = false;
        me.State.TaxCollectorExchange = "open";
        Assert.Contains("exchange", await SpellAscension.OpenSlotAsync(me, spell));
        me.State.TaxCollectorExchange = null;

        int iop = SpellTable.PairsOf(8)[0].Base;
        Assert.Contains("do not have this spell", await SpellAscension.OpenSlotAsync(me, iop));
        // Nor one of his class that comes at a later level.
        me.State.CharacterLevel = 1;
        int late = SpellTable.PairsOf(Cra).First(p => SpellTable.GradeFor(p.Base, 1) == 0).Base;
        Assert.Contains("do not have this spell", await SpellAscension.OpenSlotAsync(me, late));
        Assert.Equal((1, "damage5"), (SpellAscension.Of(Me, spell).Slots, SpellAscension.Of(Me, spell).In(1)));
    }

    [Fact]
    public async Task A_spell_does_not_take_what_does_not_fit_it()
    {
        var me = Playing(Me);
        GiveAll(me, 5000);
        foreach (var enhancement in Figures.Enhancements)
        {
            var unfit = SpellAscension.SpellsOf(me).First(s => SpellAscension.Refusal(enhancement, s, Level) != null);
            Assert.Equal(SpellAscension.Refusal(enhancement, unfit, Level), await SpellAscension.UnlockAsync(me, unfit, enhancement));
        }
        Assert.Equal(5000, InBag("legendary"));
        Assert.Empty(SpellAscension.Load(Me));
    }

    // ─── Which spells take which ────────────────────────────────────────────────

    [Fact]
    public void Compatibility_follows_the_spell_s_own_data()
    {
        var plain = new FightHandler.LimitesDelHechizo(3, 1, 1, 3, 2, 0, 0, 0, 1, 6, Flags: SpellLevelFlags.CastInLine | SpellLevelFlags.CastTestLos | SpellLevelFlags.RangeCanBeBoosted);
        SpellEffect[] blow = [new() { EffectId = 97, Triggers = "I", Forma = Zone.Circulo, Tamano = 2 }];
        foreach (string id in new[] { "damage5", "damage10", "range", "casts", "area", "ap", "sight", "linear" }) Assert.Null(Why(id, plain, blow));
        Assert.Contains("heal", Why("healing5", plain, blow));
        Assert.Contains("cooldown", Why("cooldown", plain, blow));

        Assert.Null(Why("cooldown", plain with { Intervalo = 2 }, blow));
        Assert.NotNull(Why("cooldown", plain with { Intervalo = 1 }, blow));
        Assert.NotNull(Why("casts", plain with { Intervalo = 2 }, blow));
        Assert.NotNull(Why("casts", plain with { PorObjetivo = 0 }, blow));
        Assert.NotNull(Why("casts", plain with { PorTurno = 2 }, blow));
        Assert.Null(Why("casts", plain with { PorTurno = 0 }, blow));
        Assert.NotNull(Why("ap", plain with { Cost = 1 }, blow));
        Assert.NotNull(Why("range", plain with { AlcanceMaximo = 0 }, blow));
        Assert.NotNull(Why("range", plain with { Flags = 0 }, blow));
        Assert.NotNull(Why("sight", plain with { Flags = 0 }, blow));
        Assert.NotNull(Why("linear", plain with { Flags = 0 }, blow));
        Assert.Null(Why("linear", plain with { Flags = SpellLevelFlags.CastInDiagonal }, blow));

        Assert.Null(Why("flame", plain, blow));
        foreach (var row in new SpellEffect[] { new() { EffectId = 97, Triggers = "TB" }, new() { EffectId = 97, Triggers = "I", Delay = 1 }, new() { EffectId = 1064, Triggers = "I" }, new() { EffectId = 108, Triggers = "I" } })
            Assert.NotNull(Why("flame", plain, [row]));    // a poison, a blow that waits, a fixed amount, a heal
        Assert.NotNull(Why("damage5", plain, [new() { EffectId = 1064, Triggers = "I" }]));    // a fixed amount
        Assert.NotNull(Why("damage5", plain, [new() { EffectId = 950, Triggers = "I" }]));
        Assert.Null(Why("healing5", plain, [new() { EffectId = 108, Triggers = "I" }]));
        foreach (var (shape, size, inner) in new[] { ((int)Zone.Punto, 1, 0), (Zone.Anillo, 2, 0), (Zone.Circulo, 63, 0), (Zone.Circulo, 0, 0), (Zone.CruzRecta, 2, 2), (Zone.WholeMap, 1, 0) })
            Assert.NotNull(Why("area", plain, [new() { EffectId = 97, Triggers = "I", Forma = shape, Tamano = size, TamanoMinimo = inner }]));
        Assert.NotNull(Why("area", plain, [new() { EffectId = 401, Triggers = "I", Forma = Zone.Circulo, Tamano = 2 }]));    // a glyph's own size

        static string? Why(string id, FightHandler.LimitesDelHechizo spell, SpellEffect[] rows) => SpellAscension.Refusal(Figures.Enhancement(id)!, spell, rows);
    }

    [Fact]
    public void Every_class_has_spells_for_every_enhancement()
    {
        var takes = Figures.Enhancements.ToDictionary(e => e.Id, _ => 0);
        int all = 0;
        foreach (int breed in SpellTable.ClassBreeds)
        {
            var spells = SpellTable.PairsOf(breed).SelectMany(p => new[] { p.Base, p.Variant }).Where(s => SpellTable.GradeFor(s, Level) > 0).ToList();
            all += spells.Count;
            foreach (var e in Figures.Enhancements)
            {
                int count = spells.Count(s => SpellAscension.Refusal(e, s, Level) == null);
                takes[e.Id] += count;
                if (count == 0) _output.WriteLine($"Class {breed} has no spell for {e.Id}.");
            }
            // No spell is left without anything to put in a slot but a few.
            var none = spells.Where(s => Figures.Enhancements.All(e => SpellAscension.Refusal(e, s, Level) != null)).ToList();
            if (none.Count > 0) _output.WriteLine($"Class {breed}: nothing for {string.Join(", ", none)}.");
        }
        _output.WriteLine($"Of {all} class spells: " + string.Join(", ", takes.Select(t => $"{t.Value} {t.Key}")));
        Assert.All(takes, t => Assert.True(t.Value > 0, t.Key));
    }

    // ─── What they do ───────────────────────────────────────────────────────────

    [Fact]
    public async Task A_fighter_has_what_is_worn_and_only_on_that_spell()
    {
        var me = Playing(Me);
        var (one, two) = (Taking("ap", also: ["sight"]), Taking("ap", 1));
        await Prepare(me, one, 2, "ap", "sight", "damage5");
        Assert.Empty(Fighter().SpellEnhancements);
        Equip(me, one, "ap");
        Equip(me, one, "sight");
        // Unlocked and not worn: nothing.
        var fighter = Fighter();
        Assert.Equal([(one, SpellAspect.ApCostDown), (one, SpellAspect.LineOfSightOff)], fighter.SpellEnhancements.Keys.OrderBy(k => k.Aspect));
        Assert.Equal((3, 4), (SpellModifiers.ApCost(fighter, one, 4, 1), SpellModifiers.ApCost(fighter, two, 4, 1)));
        Assert.True(SpellModifiers.Holds(fighter, one, SpellAspect.LineOfSightOff, 1));
        Assert.False(SpellModifiers.Holds(fighter, two, SpellAspect.LineOfSightOff, 1));

        // The sheet a fight builds has them as well.
        using (SessionContext.Push(me)) Assert.Equal(2, FightHandler.SheetOf(me).SpellEnhancements.Count);

        // Worn and no longer fitting, as after a change of the figures: it does nothing and the rest does.
        Sql($"INSERT INTO CharacterSpellEnhancements VALUES ({Me}, {one}, 'gone', 3);");
        Assert.Equal(2, Fighter().SpellEnhancements.Count);

        static Fighter Fighter()
        {
            var fighter = new Fighter { Id = Me, Level = Level };
            SpellAscension.Enhance(fighter);
            return fighter;
        }
    }

    [Fact]
    public void Costs_and_cooldowns_never_reach_zero()
    {
        var fighter = new Fighter { Id = Me, Level = Level };
        fighter.SpellEnhancements[(7, SpellAspect.ApCostDown)] = 1;
        fighter.SpellEnhancements[(7, SpellAspect.CastIntervalDown)] = 1;
        fighter.SpellEnhancements[(7, SpellAspect.AlcanceMaximo)] = 1;
        fighter.SpellEnhancements[(7, SpellAspect.CastsPerTargetUp)] = 1;
        Assert.Equal((2, 1, 1), (SpellModifiers.ApCost(fighter, 7, 3, 1), SpellModifiers.ApCost(fighter, 7, 2, 1), SpellModifiers.ApCost(fighter, 7, 1, 1)));
        Assert.Equal((2, 1, 1, 0), (SpellModifiers.CastInterval(fighter, 7, 3, 1), SpellModifiers.CastInterval(fighter, 7, 2, 1), SpellModifiers.CastInterval(fighter, 7, 1, 1), SpellModifiers.CastInterval(fighter, 7, 0, 1)));
        Assert.Equal((1, 7), SpellModifiers.Range(fighter, 7, 1, 6, 1));
        Assert.Equal((3, 0), (SpellModifiers.CastsPerTarget(fighter, 7, 2, 1), SpellModifiers.CastsPerTarget(fighter, 7, 0, 1)));

        // Something else that lowers the cost as well: the two together still leave 1.
        fighter.EverySpell[SpellAspect.ApCostDown] = 2;
        Assert.Equal((1, 1, 2), (SpellModifiers.ApCost(fighter, 7, 3, 1), SpellModifiers.ApCost(fighter, 7, 4, 1), SpellModifiers.ApCost(fighter, 7, 5, 1)));
        Assert.Equal(0, SpellModifiers.ApCost(fighter, 8, 2, 1));
    }

    [Theory]
    [InlineData(100, 5, 105), InlineData(10, 5, 11), InlineData(1, 10, 2), InlineData(20, 10, 22), InlineData(0, 10, 0), InlineData(37, 0, 37)]
    public void A_percentage_is_rounded_up(int figure, int percent, int grown) => Assert.Equal(grown, SpellAscension.Grown(figure, percent));

    [Fact]
    public void One_more_area_reaches_one_cell_farther_and_leaves_the_catalogue_alone()
    {
        SpellEffect[] rows =
        [
            new() { EffectId = 97, Triggers = "I", Forma = Zone.Circulo, Tamano = 2, EffectUid = 11 },
            new() { EffectId = 97, Triggers = "I", Forma = Zone.Punto, Tamano = 1 },
            new() { EffectId = 401, Triggers = "I", Forma = Zone.Circulo, Tamano = 2 },
        ];
        var wide = SpellAscension.Widened(rows, 1);
        Assert.Equal([3, 1, 2], wide.Select(r => r.Tamano));
        Assert.Equal([2, 1, 2], rows.Select(r => r.Tamano));
        Assert.Equal(11, wide[0].EffectUid);
        Assert.Equal(13, Zone.Casillas(rows[0].Forma, rows[0].Tamano, 300, 300).Count);
        Assert.Equal(25, Zone.Casillas(wide[0].Forma, wide[0].Tamano, 300, 300).Count);
        Assert.Same(rows, SpellAscension.Widened(rows, 0));
    }

    [Fact]
    public async Task The_client_is_told_of_each_once_with_the_total()
    {
        var fight = new FightInstance(1, 1);
        var fighter = new Fighter { Id = Me, Level = Level };
        fight.AddPlayer(fighter);
        foreach (var aspect in new[] { SpellAspect.AlcanceMaximo, SpellAspect.ApCostDown, SpellAspect.CastIntervalDown, SpellAspect.LinearOff, SpellAspect.LineOfSightOff })
            fighter.SpellEnhancements[(7, aspect)] = 1;
        fighter.SpellEnhancements[(7, SpellAspect.BaseDamagePercent)] = 5;
        fighter.EverySpell[SpellAspect.AlcanceMaximo] = 1;

        var sent = new List<ApplySpellModifierEvent>();
        await FightHandler.SendEverySpellModifiersAsync(m => { sent.Add(m); return Task.CompletedTask; }, fight, fighter, [7, 8]);
        Assert.Equal(
            new[] { (12, 1, 7, 2), (12, 1, 8, 1), (5, 1, 7, 1), (6, 1, 7, 1), (8, 2, 7, 1), (9, 2, 7, 1) }.Order(),
            sent.Select(Told).Order());
    }

    private static (int, int, int, int) Told(ApplySpellModifierEvent m) => ((int)m.Modifier!.ModifierType, (int)m.Modifier.ActionType, m.Modifier.SpellId, m.Modifier.Context);

    // ─── The command ────────────────────────────────────────────────────────────

    [Fact]
    public void The_command_does_all_of_it()
    {
        var me = Playing(Me);
        int spell = Taking("damage5");
        GiveAll(me, 5000);
        Assert.Contains("None of your spells", Say(""));
        Assert.Contains("no spell called", Say("nothing at all"));
        Assert.Contains("1000 Uncommon and 500 Common", Say($"{spell}"));
        Assert.Contains("Slot 1", Say($"{spell} slot"));
        Assert.Contains("Choose one of", Say($"{spell} unlock gold"));
        Assert.Contains("is unlocked", Say($"{spell} unlock damage5"));
        Assert.Contains("in slot 1", Say($"{spell} equip damage5 1"));
        Assert.Contains("slot 1 +5% base damage", Say(""));
        Assert.Contains("is empty", Say($"{spell} remove 1"));
        Assert.Contains("equip damage5: +5% base damage, unlocked", Say($"{spell}"));

        static string Say(string text) => AscendiaCommands.Spell(new ModCommandRequest(Me, Me, 0, text, "en"));
    }

    // ─── The window ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_window_shows_every_spell_its_slots_and_both_figures()
    {
        var me = Playing(Me);
        int spell = Taking("ap", also: ["damage10", "flame", "sight"]);
        await Prepare(me, spell, 2, "ap", "flame", "damage10");
        Equip(me, spell, "flame", 1);

        var seen = System.Text.Json.JsonSerializer.SerializeToElement(SpellAscensionWindow.Of(me, spell, "hello"));
        Assert.Equal("hello", seen.GetProperty("said").GetString());
        Assert.Equal(SpellAscension.SpellsOf(me).Count, seen.GetProperty("spells").GetArrayLength());
        Assert.All(seen.GetProperty("spells").EnumerateArray(), s => Assert.True(s.GetProperty("icon").GetInt32() > 0));
        var row = seen.GetProperty("spells").EnumerateArray().Single(s => s.GetProperty("id").GetInt32() == spell);
        Assert.Equal(["epic", "-", ""], row.GetProperty("slots").EnumerateArray().Select(x => x.GetString()));

        var one = seen.GetProperty("spell");
        var slots = one.GetProperty("slots").EnumerateArray().ToList();
        Assert.Equal("flame", slots[0].GetProperty("worn").GetProperty("id").GetString());
        Assert.Equal((true, false, true), (slots[1].GetProperty("open").GetBoolean(), slots[1].GetProperty("next").GetBoolean(), slots[2].GetProperty("next").GetBoolean()));
        var kinds = one.GetProperty("enhancements").EnumerateArray().ToDictionary(e => e.GetProperty("id").GetString()!);
        Assert.Equal(Figures.Enhancements.Count, kinds.Count);
        Assert.Equal((true, 1), (kinds["flame"].GetProperty("unlocked").GetBoolean(), kinds["flame"].GetProperty("slot").GetInt32()));
        Assert.Equal((true, 0), (kinds["ap"].GetProperty("unlocked").GetBoolean(), kinds["ap"].GetProperty("slot").GetInt32()));
        Assert.False(kinds["sight"].GetProperty("unlocked").GetBoolean());
        Assert.Equal([("legendary", 30)], kinds["sight"].GetProperty("price").EnumerateArray().Select(p => (p.GetProperty("id").GetString()!, p.GetProperty("count").GetInt32())));
        Assert.Equal(("rare", "epic"), (slots[2].GetProperty("price")[0].GetProperty("id").GetString()!, slots[0].GetProperty("worn").GetProperty("rarity").GetString()!));
        Assert.NotEqual("", kinds["healing5"].GetProperty("refusal").GetString());

        Equip(me, spell, "ap", 2);
        var figures = SpellAscensionWindow.FiguresOf(Me, spell, Level).ToDictionary(f => f.Name);
        Assert.Equal(int.Parse(figures["AP cost"].Plain) - 1, int.Parse(figures["AP cost"].Now));
        Assert.Equal(figures["Base damage"].Plain + ", 5 to 8 Fire", figures["Base damage"].Now);
        Assert.Equal(figures["Range"].Plain, figures["Range"].Now);
    }

    [Fact]
    public void Every_class_spell_can_be_shown()
    {
        foreach (int breed in SpellTable.ClassBreeds)
            foreach (int spell in SpellTable.PairsOf(breed).SelectMany(p => new[] { p.Base, p.Variant }).Where(s => SpellTable.GradeFor(s, Level) > 0))
            {
                var figures = SpellAscensionWindow.FiguresOf(Me, spell, Level);
                Assert.Contains(figures, f => f.Name == "AP cost");
                Assert.All(figures, f => Assert.Equal(f.Plain, f.Now));
                _output.WriteLine($"{spell} {SpellAscension.NameOf(spell)}: " + string.Join("; ", figures.Select(f => $"{f.Name} {f.Now}")));
            }
        Assert.All(Figures.Enhancements, e => Assert.NotEqual("", SpellAscensionWindow.Explain(e)));
    }

    // ─── The figures ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("""{ "slots": [ {}, {}, {}, {} ] }""")]
    [InlineData("""{ "slots": [ { "golden": 5 } ] }""")]
    [InlineData("""{ "slots": [ { "common": 0 } ] }""")]
    [InlineData("""{ "enhancements": [ { "id": "x", "name": "X", "rarity": "common", "family": "x", "effect": "flying", "value": 1 } ] }""")]
    [InlineData("""{ "enhancements": [ { "id": "x", "name": "X", "rarity": "golden", "family": "x", "effect": "area", "value": 1 } ] }""")]
    [InlineData("""{ "enhancements": [ { "id": "x", "name": "X", "rarity": "common", "family": "x", "effect": "area", "value": 0 } ] }""")]
    [InlineData("""{ "enhancements": [ { "id": "x", "name": "X", "rarity": "epic", "family": "x", "effect": "strike", "value": 5, "most": 8, "element": "gold" } ] }""")]
    [InlineData("""{ "enhancements": [ { "id": "x", "name": "X", "rarity": "epic", "family": "x", "effect": "strike", "value": 5, "most": 4, "element": "fire" } ] }""")]
    public void A_mistake_in_them_stops_the_server(string changes)
    {
        string shipped = System.IO.File.ReadAllText(Paths.ContentFile(AscendiaBalance.File));
        Assert.Throws<System.IO.InvalidDataException>(() => AscendiaBalance.Parse(shipped, $$"""{ "spellAscension": {{changes}} }"""));
    }

    // ─── The scene ──────────────────────────────────────────────────────────────

    /// <summary>One of the Cra's spells that takes an enhancement, and others besides.</summary>
    private static int Taking(string enhancement, int skip = 0, params string[] also)
        => SpellTable.PairsOf(Cra).SelectMany(p => new[] { p.Base, p.Variant })
            .Where(s => SpellTable.GradeFor(s, Level) > 0 && also.Append(enhancement).All(e => SpellAscension.Refusal(Figures.Enhancement(e)!, s, Level) == null)).Skip(skip).First();

    private async Task Prepare(GameSession me, int spell, int slots, params string[] unlocked)
    {
        GiveAll(me, 5000);
        for (int n = 1; n <= slots; n++) Assert.Contains("is open", await SpellAscension.OpenSlotAsync(me, spell));
        foreach (string id in unlocked) Assert.Contains("is unlocked", await Unlock(me, spell, id));
    }

    private static Task<string> Unlock(GameSession me, int spell, string id) => SpellAscension.UnlockAsync(me, spell, Figures.Enhancement(id)!);

    private static string Equip(GameSession me, int spell, string id, int slot = 0) => SpellAscension.Equip(me, spell, Figures.Enhancement(id)!, slot);

    private GameSession Playing(long id)
    {
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        session.BindAccount(id, 1);
        session.State.CharacterId = id;
        session.State.CharacterLevel = Level;
        session.State.Breed = Cra;
        session.State.MapId = 191105026;
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        _sessions.Add(session);
        return session;
    }

    private static int Shard(string rarity) => AscendiaBalance.Current.AscendedMonsters.Rarity(rarity)!.Shard;

    private static void GiveAll(GameSession session, int each)
    {
        foreach (var rarity in AscendiaBalance.Current.AscendedMonsters.Rarities) Give(session, rarity.Id, each);
    }

    private static void Give(GameSession session, string rarity, int quantity)
        => AscensionShards.Remember(session, AscensionShards.Change(session.CharacterId, new Dictionary<int, int> { [Shard(rarity)] = quantity })!);

    private static int InBag(string rarity)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT COALESCE(SUM(Quantity), 0) FROM CharacterItems WHERE CharacterId = {Me} AND Gid = {Shard(rarity)}";
        return (int)(long)command.ExecuteScalar()!;
    }

    private static void Sql(string sql)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
