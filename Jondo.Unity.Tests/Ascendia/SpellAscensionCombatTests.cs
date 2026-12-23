using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>What an enhancement changes in real casts of the classes' spells, each against the same cast without it.</summary>
[Collection("MapManager")]
public sealed class SpellAscensionCombatTests
{
    private const long Map = 191105026;
    private static long _next = 8_997_100_000;

    private static readonly ConcurrentDictionary<long, FightInstance> Active =
        (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler).GetField("_activeFights", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    // ─── Blows and heals ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(5, 97, 105), InlineData(10, 97, 110), InlineData(10, 1064, 100)]
    public async Task Base_damage_grows_and_a_fixed_amount_does_not(int percent, int effect, int taken)
    {
        Assert.Equal(100, await Blow(0, 1));
        Assert.Equal(taken, await Blow(percent, 1));
        Assert.Equal(100, await Blow(percent, 2));    // another spell's enhancement

        async Task<int> Blow(int by, int enhanced)
        {
            var fight = new FightInstance(1, 1);
            var (caster, target) = (Player(1, 300), Monster(-1, 301));
            caster.SpellEnhancements[(enhanced, SpellAspect.BaseDamagePercent)] = by;
            fight.AddPlayer(caster);
            fight.AddMonster(target);
            await FightHandler.HurtAsync(null, fight, caster, 1, 1, target, target.CellId,
                tirada: [new() { EffectId = effect, EffectUid = 900301, DiceNum = 100, DiceSide = 100, Element = 1, TargetMask = "A" }]);
            return target.MaxHP - target.CurrentHP;
        }
    }

    [Fact]
    public void Healing_grows_for_that_spell()
    {
        Assert.Equal((100, 105, 100), (Heal(0, 1), Heal(5, 1), Heal(5, 2)));

        static int Heal(int by, int enhanced)
        {
            var fight = new FightInstance(1, 1);
            var (caster, target) = (Player(1, 300), Player(2, 301));
            target.CurrentHP = 100;
            caster.SpellEnhancements[(enhanced, SpellAspect.HealingPercent)] = by;
            fight.AddPlayer(caster);
            fight.AddPlayer(target);
            return Assert.Single(EffectEngine.ResolveEffects(fight, caster, 1, 1, target, EffectEngine.AlLanzar, 1,
                new SpellEffect[] { new() { EffectId = 108, EffectUid = 1, DiceNum = 100, DiceSide = 100, Triggers = EffectEngine.AlLanzar, TargetMask = "", Element = 2 } })).Cura;
        }
    }

    // ─── Whole casts ────────────────────────────────────────────────────────────

    [Fact]
    public Task One_more_range_reaches_the_next_cell_and_no_farther()
        => OnlyWith("range", spell => spell.AlcanceMaximo is > 2 and < 6, (spell, from, to) => SpellLevelFlags.OnItsLines(spell.Flags, from, to) && Reach(spell, from, to) == spell.AlcanceMaximo + 1,
            never: (spell, from, to) => SpellLevelFlags.OnItsLines(spell.Flags, from, to) && Reach(spell, from, to) == spell.AlcanceMaximo + 2);

    [Fact]
    public Task No_linear_restriction_aims_anywhere_and_keeps_the_range()
        => OnlyWith("linear", spell => spell.AlcanceMaximo is > 2 and < 7 && !Diagonal(spell),
            (spell, from, to) => !SpellLevelFlags.OnItsLines(spell.Flags, from, to) && Reach(spell, from, to) >= Math.Max(2, spell.AlcanceMinimo) && Reach(spell, from, to) <= spell.AlcanceMaximo,
            never: (spell, from, to) => !SpellLevelFlags.OnItsLines(spell.Flags, from, to) && Reach(spell, from, to) == spell.AlcanceMaximo + 1);

    [Fact]
    public Task No_line_of_sight_casts_past_whoever_stands_between_and_keeps_the_line()
        => OnlyWith("sight", spell => spell.AlcanceMaximo is >= 2 and < 7 && spell.AlcanceMinimo <= 2 && (spell.Flags & SpellLevelFlags.CastInLine) != 0 && !Diagonal(spell),
            (_, from, to) => MapGeometry.Distance(from, to) == 2 && Straight(from, to), between: true,
            never: (_, from, to) => MapGeometry.Distance(from, to) == 2 && !Straight(from, to));

    [Fact]
    public async Task One_AP_less_is_paid()
    {
        var spell = Pick("ap", s => s.Cost is > 1 and < 6 && s.AlcanceMinimo <= 1 && s.AlcanceMaximo >= 1);
        var (from, to) = Cells((f, t) => MapGeometry.Distance(f, t) == 1 && Straight(f, t));
        Assert.Equal(spell.Limits.Cost, (await Cast(spell.Id, from, to, null)).Spent);
        Assert.Equal(spell.Limits.Cost - 1, (await Cast(spell.Id, from, to, "ap")).Spent);
        // With just that much left it is cast, and with one less it is not.
        Assert.Equal((1, 0), ((await Cast(spell.Id, from, to, "ap", ap: spell.Limits.Cost - 1)).Casts, (await Cast(spell.Id, from, to, "ap", ap: spell.Limits.Cost - 2)).Casts));
    }

    [Fact]
    public async Task One_turn_less_is_waited()
    {
        var spell = Pick("cooldown", s => s.AlcanceMinimo <= 1 && s.AlcanceMaximo >= 1 && s.Cost < 8);
        var (from, to) = Cells((f, t) => MapGeometry.Distance(f, t) == 1 && Straight(f, t));
        Assert.Equal(spell.Limits.Intervalo, (await Cast(spell.Id, from, to, null)).Wait);
        var enhanced = await Cast(spell.Id, from, to, "cooldown", times: 2);
        Assert.Equal((spell.Limits.Intervalo - 1, 1), (enhanced.Wait, enhanced.Casts));
    }

    [Fact]
    public async Task One_more_cast_on_the_same_target()
    {
        var spell = Pick("casts", s => s.AlcanceMinimo <= 1 && s.AlcanceMaximo >= 1);
        var (from, to) = Cells((f, t) => MapGeometry.Distance(f, t) == 1 && Straight(f, t));
        int cap = spell.Limits.PorObjetivo;
        Assert.Equal(cap, (await Cast(spell.Id, from, to, null, ap: 200, times: cap + 2)).Casts);
        Assert.Equal(cap + 1, (await Cast(spell.Id, from, to, "casts", ap: 200, times: cap + 2)).Casts);
    }

    [Fact]
    public async Task One_more_area_hits_who_stands_a_cell_farther()
    {
        var spell = Pick("area", s => s.AlcanceMinimo <= 1 && s.AlcanceMaximo >= 1 && s.Cost < 12, rows =>
            rows.Count(r => EffectEngine.EsDeDano(r.EffectId)) == 1 && rows.Any(r => EffectEngine.EsDeDano(r.EffectId) && SpellAscension.CanWiden(r) && r.Forma == Zone.Circulo && r.TamanoMinimo == 0 && r.TargetMask.Split(',').Contains("A")));
        int radius = SpellEffects.De(spell.Id, spell.Limits.Grade).First(r => EffectEngine.EsDeDano(r.EffectId)).Tamano;
        var (from, to) = Cells((f, t) => MapGeometry.Distance(f, t) == 1 && Straight(f, t));
        int far = Walk.First(c => MapGeometry.Distance(to, c) == radius + 1 && MapGeometry.Distance(from, c) > radius + 1), farther = Walk.First(c => MapGeometry.Distance(to, c) == radius + 2 && MapGeometry.Distance(from, c) > radius + 2);
        var plain = await Cast(spell.Id, from, to, null, others: [far, farther]);
        var wide = await Cast(spell.Id, from, to, "area", others: [far, farther]);
        Assert.Equal((true, false, false), (plain.Hurt[0], plain.Hurt[1], plain.Hurt[2]));
        Assert.Equal((true, true, false), (wide.Hurt[0], wide.Hurt[1], wide.Hurt[2]));
    }

    // ─── The scene ──────────────────────────────────────────────────────────────

    private sealed record Chosen(int Id, FightHandler.LimitesDelHechizo Limits);

    private static readonly Lazy<List<int>> _walk = new(() =>
    {
        if (!MapManager.WalkableCells.ContainsKey(Map)) MapManager.Initialize();
        return MapManager.WalkableCells[Map].Order().ToList();
    });

    private static List<int> Walk => _walk.Value;

    /// <summary>The first class spell that takes an enhancement and is of use for the test: aimed at anybody, with no condition.</summary>
    private static Chosen Pick(string enhancement, Func<FightHandler.LimitesDelHechizo, bool> wanted, Func<IReadOnlyList<SpellEffect>, bool>? rows = null)
    {
        _ = Walk;
        return SpellTable.ClassBreeds.SelectMany(b => SpellTable.PairsOf(b)).SelectMany(p => new[] { p.Base, p.Variant })
            .Where(s => SpellTable.GradeFor(s, 200) > 0).Select(s => new Chosen(s, FightHandler.LimitesDe(s, 200)))
            .First(s => SpellAscension.Refusal(Enhancement(enhancement), s.Id, 200) == null && !s.Limits.NeedFreeCell && SpellCriteria.Of(s.Id, s.Limits.Grade) is null or ""
                && SpellEffects.De(s.Id, s.Limits.Grade) is var of && of.Any(r => EffectEngine.EsDeDano(r.EffectId) && r.RespondeA(EffectEngine.AlLanzar) && r.TargetMask.Split(',').Contains("A"))
                && of.All(r => r.EffectId is not (4 or 5 or 6 or 1160 or 792 or 2160)) && wanted(s.Limits) && rows?.Invoke(of) != false);
    }

    private static SpellEnhancement Enhancement(string id) => AscendiaBalance.Current.SpellAscension.Enhancement(id)!;

    private static bool Diagonal(FightHandler.LimitesDelHechizo spell) => (spell.Flags & SpellLevelFlags.CastInDiagonal) != 0;

    private static int Reach(FightHandler.LimitesDelHechizo spell, int from, int to)
        => MapGeometry.CastDistance(from, to, Diagonal(spell), (spell.Flags & SpellLevelFlags.ProportionalDiagonal) != 0);

    private static bool Straight(int from, int to)
    {
        var ((ax, ay), (bx, by)) = (MapGeometry.CellToPoint(from), MapGeometry.CellToPoint(to));
        return ax == bx || ay == by;
    }

    private static (int From, int To) Cells(Func<int, int, bool> wanted)
        => Walk.SelectMany(f => Walk.Where(t => t != f && wanted(f, t)).Select(t => (f, t))).First();

    /// <summary>A cast that goes out with an enhancement and not without it, and another that it does not help.</summary>
    private static async Task OnlyWith(string enhancement, Func<FightHandler.LimitesDelHechizo, bool> spells,
        Func<FightHandler.LimitesDelHechizo, int, int, bool> cells, Func<FightHandler.LimitesDelHechizo, int, int, bool> never, bool between = false)
    {
        var spell = Pick(enhancement, spells);
        // Some pairs have a wall between them: one is taken that the enhanced cast reaches.
        var pairs = Walk.SelectMany(f => Walk.Where(t => t != f && cells(spell.Limits, f, t)).Select(t => (From: f, To: t))).Where((_, i) => i % 17 == 0).Take(12).ToList();
        int reached = 0;
        foreach (var (from, to) in pairs)
        {
            int[] others = between ? [Walk.FirstOrDefault(c => MapGeometry.Distance(from, c) == 1 && MapGeometry.Distance(c, to) == 1)] : [];
            if (others.Contains(0)) continue;
            Assert.Equal(0, (await Cast(spell.Id, from, to, null, others: others)).Casts);
            reached += (await Cast(spell.Id, from, to, enhancement, others: others)).Casts;
        }
        Assert.True(reached > 0, $"spell {spell.Id} was never cast over {pairs.Count} pairs of cells");
        foreach (var (from, to) in Walk.SelectMany(f => Walk.Where(t => t != f && never(spell.Limits, f, t)).Select(t => (f, t))).Where((_, i) => i % 17 == 0).Take(6))
            Assert.Equal(0, (await Cast(spell.Id, from, to, enhancement)).Casts);
    }

    private sealed record Result(int Casts, int Spent, int Wait, bool[] Hurt);

    /// <summary>A level 200 character casts at a monster on a cell, some times over in one turn.</summary>
    private static async Task<Result> Cast(int spell, int from, int to, string? enhancement, int ap = 12, int times = 1, int[]? others = null)
    {
        long me = ++_next;
        await using var pipe = await ClientPipe.OpenAsync(me, me, Map, "Ascended");
        pipe.Session.State.CharacterLevel = 200;
        var fight = new FightInstance(me, Map);
        var caster = Player(me, from);
        caster.MaxAP = caster.CurrentAP = ap;
        if (enhancement != null)
        {
            var worn = Enhancement(enhancement);
            caster.SpellEnhancements[(spell, SpellAscension.AspectOf(worn))] = worn.Value;
        }
        fight.AddPlayer(caster);
        var monsters = (others ?? []).Prepend(to).Select((cell, i) => Monster(-1 - i, cell)).ToList();
        foreach (var monster in monsters) fight.AddMonster(monster);
        Active[fight.FightId] = fight;
        fight.StartFight();
        int before = caster.CurrentAP;
        try
        {
            using (SessionContext.Push(pipe.Session))
                for (int n = 0; n < times; n++) await FightHandler.CastAsync(pipe.ToClient, fight, to, spell);
        }
        finally { Active.TryRemove(fight.FightId, out _); }
        return new(caster.LanzadosEsteTurno.GetValueOrDefault(spell), before - caster.CurrentAP, caster.Recarga.GetValueOrDefault(spell),
                   monsters.Select(m => m.CurrentHP < m.MaxHP).ToArray());
    }

    private static Fighter Player(long id, int cell) => new()
    {
        Id = id, TeamId = 0, CellId = cell, MaxHP = 100_000, CurrentHP = 100_000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Level = 200, Initiative = 9999,
    };

    private static Fighter Monster(long id, int cell) => new()
    {
        Id = id, TeamId = 1, CellId = cell, MaxHP = 100_000, CurrentHP = 100_000, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, Level = 100, Initiative = 1, IsMonster = true, MonsterId = 31,
    };
}
