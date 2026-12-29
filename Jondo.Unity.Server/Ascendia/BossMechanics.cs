using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// What the bosses' special rules are, which of them play, and how a few play differently (owner's list, 2026-12-29):
    /// content/ascendia/boss_mechanics.json.
    /// </summary>
    /// <remarks>
    /// A mechanic is a handful of the catalogue's spell rows, and every row the engine runs in a fight goes through
    /// <see cref="Rows"/>. A fight settles its rules from its bosses as it is made and keeps them to its end.
    /// </remarks>
    internal static class BossMechanics
    {
        public const string File = "ascendia/boss_mechanics.json";

        internal sealed record Changed(string Row, int? Value, int? Grade, string? Mask);
        internal sealed record Change(string[]? Skip, Changed[]? Rows, string Note);

        /// <param name="Open">"boss" or "team": what can always be hurt once it is off.</param>
        /// <param name="Bare">Its resistances of 100% and more fall to nothing once it is off.</param>
        /// <param name="Ashore">It starts where the characters can walk to, on or off.</param>
        /// <param name="Change">What is played differently while it is on.</param>
        internal sealed record Mechanic(string Id, bool On, string Text, string? Open, bool Bare, bool Ashore, string[]? Skip, Change? Change);
        internal sealed record Boss(string Name, int[] Monsters, Mechanic[] Mechanics, string[]? AllOff);
        internal sealed record Figures(Boss[] Bosses);

        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
        private static readonly object Gate = new();
        private static Figures _figures = new([]);
        private static DateTime _readAt;

        /// <summary>The file as it is now, and the last good one while it cannot be read.</summary>
        internal static Figures Current
        {
            get
            {
                string path = Paths.ContentFile(File);
                var written = System.IO.File.GetLastWriteTimeUtc(path);
                lock (Gate)
                {
                    if (written == _readAt) return _figures;
                    _readAt = written;
                    try
                    {
                        var read = JsonSerializer.Deserialize<Figures>(System.IO.File.ReadAllText(path), Json)!;
                        foreach (var boss in read.Bosses) _ = new Rules([boss], allOff: true).IsEmpty | new Rules([boss], allOff: false).IsEmpty;
                        _figures = read;
                    }
                    catch (Exception ex) when (ex is JsonException or FormatException or NullReferenceException or IOException or UnauthorizedAccessException)
                    {
                        Console.WriteLine($"[Ascendia] {File} could not be read: {ex.Message}");
                    }
                    return _figures;
                }
            }
        }

        internal static Boss? Of(int monster) => Current.Bosses.FirstOrDefault(b => b.Monsters.Contains(monster));

        // ─── The rules of a fight ───────────────────────────────────────────────────────

        /// <summary>A row of the catalogue as the file names it: spell[:grade[:effect[:value]]][@mask], a star for any.</summary>
        internal readonly record struct RowName(int Spell, int Grade, int Effect, int Value, string? Mask)
        {
            internal static RowName Parse(string text)
            {
                var halves = text.Split('@', 2);
                var parts = halves[0].Split(':');
                if (parts.Length > 4) throw new FormatException($"«{text}» is no row.");
                int At(int i) => i >= parts.Length || parts[i] == "*" ? 0 : int.Parse(parts[i]);
                return new(int.Parse(parts[0]), At(1), At(2), At(3), halves.Length > 1 ? halves[1] : null);
            }

            internal bool Whole => Effect == 0 && Value == 0 && Mask == null;

            internal bool Names(int grade, SpellEffect row)
                => (Grade == 0 || Grade == grade) && (Effect == 0 || Effect == row.EffectId)
                   && (Value == 0 || Value == row.Value || row.Value == 0 && Value == row.DiceNum || row.DiceNum == Value)
                   && (Mask == null || Mask == row.TargetMask);
        }

        internal sealed class Rules
        {
            private readonly Dictionary<int, List<RowName>> _out = [];
            private readonly Dictionary<int, List<(RowName Name, Changed To)>> _changed = [];
            /// <summary>The changed rows by their own number, so that one already changed is known when it comes again.</summary>
            private readonly ConcurrentDictionary<int, SpellEffect> _made = new();
            private readonly HashSet<int> _open = [], _bare = [], _ashore = [];
            private readonly bool _teamOpen;

            internal Rules(IEnumerable<Boss> bosses, bool allOff)
            {
                foreach (var boss in bosses)
                {
                    foreach (var mechanic in boss.Mechanics)
                    {
                        if (mechanic.Ashore) _ashore.UnionWith(boss.Monsters);
                        if (mechanic.On && !allOff)
                        {
                            Leave(mechanic.Change?.Skip);
                            foreach (var to in mechanic.Change?.Rows ?? [])
                            {
                                var name = RowName.Parse(to.Row);
                                if (!_changed.TryGetValue(name.Spell, out var list)) _changed[name.Spell] = list = [];
                                list.Add((name, to));
                            }
                            continue;
                        }
                        Leave(mechanic.Skip);
                        if (mechanic.Bare) _bare.UnionWith(boss.Monsters);
                        if (mechanic.Open != null) _open.UnionWith(boss.Monsters);
                        _teamOpen |= mechanic.Open == "team";
                    }
                    if (allOff || boss.Mechanics.All(m => !m.On)) Leave(boss.AllOff);
                }
            }

            private void Leave(string[]? rows)
            {
                foreach (string row in rows ?? [])
                {
                    var name = RowName.Parse(row);
                    if (!_out.TryGetValue(name.Spell, out var list)) _out[name.Spell] = list = [];
                    list.Add(name);
                }
            }

            internal bool IsEmpty => _out.Count + _changed.Count + _open.Count + _bare.Count + _ashore.Count == 0;
            internal bool Opens(Fighter who) => _open.Contains(who.MonsterId) || _teamOpen && !who.EsInvocado;
            internal bool Bares(Fighter who) => _bare.Contains(who.MonsterId);
            internal bool StartsAshore(Fighter who) => _ashore.Contains(who.MonsterId);
            internal bool IsOut(int spell, int grade)
                => _out.TryGetValue(spell, out var names) && names.Any(n => n.Whole && (n.Grade == 0 || n.Grade == grade));

            internal IReadOnlyList<SpellEffect> Rows(int spell, int grade, IReadOnlyList<SpellEffect> rows)
            {
                _out.TryGetValue(spell, out var leaves);
                _changed.TryGetValue(spell, out var changes);
                if (leaves == null && changes == null) return rows;
                var kept = new List<SpellEffect>(rows.Count);
                bool same = true;
                foreach (var row in rows)
                {
                    if (leaves != null && leaves.Any(n => n.Names(grade, row))) { same = false; continue; }
                    var now = changes == null ? row : ChangedRow(changes, grade, row);
                    same &= ReferenceEquals(now, row);
                    kept.Add(now);
                }
                return same ? rows : kept;
            }

            private SpellEffect ChangedRow(List<(RowName Name, Changed To)> changes, int grade, SpellEffect row)
            {
                if (_made.TryGetValue(row.EffectUid, out var made)) return made;
                foreach (var (name, to) in changes)
                {
                    if (!name.Names(grade, row)) continue;
                    var copy = row.Copia();
                    if (to.Value is { } value) { if (row.Value != 0) copy.Value = value; else copy.DiceNum = value; }
                    if (to.Grade is { } side) copy.DiceSide = side;
                    if (to.Mask is { } mask) copy.TargetMask = mask;
                    return _made.GetOrAdd(row.EffectUid, copy);
                }
                return row;
            }
        }

        private static Rules? In(FightInstance? fight) => fight?.BossRules as Rules;

        /// <summary>A spell's rows as this fight plays them.</summary>
        internal static IReadOnlyList<SpellEffect> Rows(FightInstance? fight, int spell, int grade, IReadOnlyList<SpellEffect> rows)
            => In(fight)?.Rows(spell, grade, rows) ?? rows;

        /// <summary>Whether nothing is left of a spell in this fight, so that no monster spends its turn on it.</summary>
        internal static bool IsOut(FightInstance? fight, int spell, int grade) => In(fight)?.IsOut(spell, grade) == true;

        /// <summary>Whether this state would shield somebody this fight lets anybody hurt.</summary>
        internal static bool KeepsOpen(FightInstance? fight, Fighter who, int state)
            => In(fight) is { } rules && who.IsMonster && who.TeamId == 1 && rules.Opens(who)
               && SpellStates.Of(state) is { } flags && (flags.Invulnerable || flags.InvulnerableMelee || flags.InvulnerableRange);

        // ─── As the fight is made ───────────────────────────────────────────────────────

        /// <summary>Settles which of its bosses' mechanics a new fight plays, and whether its opener's leader had them all turned off.</summary>
        internal static void OnFightCreated(FightInstance fight, long opener)
        {
            if (!WorldDifficulty.Applies(fight)) return;
            fight.MechanicsOff = DungeonMechanics.OffFor(fight, opener);
            Prepare(fight);
        }

        /// <summary>Its rules for the monsters it has now, which a dungeon grows again as people join, and what they do to those monsters.</summary>
        internal static void Prepare(FightInstance fight)
        {
            if (!WorldDifficulty.Applies(fight)) return;
            var bosses = fight.Rojo.Where(m => m.IsMonster && !m.EsInvocado).Select(m => Of(m.MonsterId)).OfType<Boss>().Distinct().ToList();
            var rules = new Rules(bosses, fight.MechanicsOff);
            fight.BossRules = rules.IsEmpty ? null : rules;
            foreach (var monster in fight.Rojo) LayBare(fight, monster);
        }

        /// <summary>The same for a monster about to come in with a later wave.</summary>
        internal static void Prepare(FightInstance fight, Fighter arrival)
        {
            if (!WorldDifficulty.Applies(fight) || Of(arrival.MonsterId) is not { } boss) return;
            var bosses = fight.Rojo.Where(m => m.IsMonster && !m.EsInvocado).Select(m => Of(m.MonsterId)).OfType<Boss>().Append(boss).Distinct();
            var rules = new Rules(bosses, fight.MechanicsOff);
            fight.BossRules = rules.IsEmpty ? null : rules;
            LayBare(fight, arrival);
        }

        private static void LayBare(FightInstance fight, Fighter monster)
        {
            if (In(fight)?.Bares(monster) != true) return;
            static int Left(int resistance) => resistance >= 100 ? 0 : resistance;
            monster.NeutralResPct = Left(monster.NeutralResPct);
            monster.EarthResPct = Left(monster.EarthResPct);
            monster.FireResPct = Left(monster.FireResPct);
            monster.WaterResPct = Left(monster.WaterResPct);
            monster.AirResPct = Left(monster.AirResPct);
        }

        /// <summary>A boss that must not start on its islet, on its side's cell the characters can walk to that is furthest from them.</summary>
        internal static void BringAshore(FightInstance fight, HashSet<int>? floor)
        {
            if (In(fight) is not { } rules || floor == null) return;
            foreach (var boss in fight.Rojo.Where(rules.StartsAshore))
            {
                var reached = new HashSet<int>(fight.BluePlacementCells.Where(floor.Contains));
                var next = new Queue<int>(reached);
                while (next.TryDequeue(out int cell))
                    foreach (int beside in MapGeometry.GetNeighbors(cell))
                        if (floor.Contains(beside) && reached.Add(beside)) next.Enqueue(beside);
                if (reached.Count == 0 || reached.Contains(boss.CellId)) continue;
                var taken = fight.Todos.Where(f => f != boss).Select(f => f.CellId).Concat(fight.BluePlacementCells).ToHashSet();
                int Away(int cell) => fight.BluePlacementCells.Min(c => MapGeometry.Distance(c, cell));
                int ashore = reached.Where(c => !taken.Contains(c)).OrderByDescending(c => fight.RedPlacementCells.Contains(c))
                    .ThenByDescending(Away).ThenBy(c => c).FirstOrDefault(-1);
                if (ashore >= 0) boss.CellId = ashore;
            }
        }

        /// <summary>Tells somebody who came into a fight that its mechanics are off.</summary>
        internal static async Task TellAsync(GameSession? session, FightInstance fight)
        {
            if (session == null || !fight.MechanicsOff) return;
            await session.SendAsync(InfoMessages.Notice("The boss mechanics are off in this fight."));
        }
    }
}
