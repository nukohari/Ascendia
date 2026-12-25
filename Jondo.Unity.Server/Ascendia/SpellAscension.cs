using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Client;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>What a character has made of one spell.</summary>
    /// <param name="Slots">How many slots are open.</param>
    /// <param name="Unlocked">Every enhancement unlocked for the spell, with the slot it is worn in or 0 for none.</param>
    public sealed record AscendedSpell(int Slots, IReadOnlyDictionary<string, int> Unlocked)
    {
        public static readonly AscendedSpell None = new(0, new Dictionary<string, int>());

        /// <summary>The enhancement in a slot; null for an empty one.</summary>
        public string? In(int slot) => Unlocked.FirstOrDefault(u => u.Value == slot).Key;
    }

    /// <summary>
    /// Spell Ascension: the slots of a character's spells, the enhancements they hold, and what those do in a fight.
    /// </summary>
    /// <remarks>
    /// Slots and unlocked enhancements belong to one spell of one character and are never lost. Enhancements are moved
    /// freely outside a fight. A fighter gets them with its sheet (<see cref="Enhance"/>), and they are read through
    /// <see cref="Fighter.AllSpellsModifier"/> with everything else that modifies a spell, so the range, the cost and the
    /// limits a cast is judged by are the enhanced ones wherever they are asked for.
    /// Only the character's own casts are enhanced: what a summon, a trap or a glyph then casts is another spell.
    /// </remarks>
    public static class SpellAscension
    {
        private static SpellAscensionFigures Figures => AscendiaBalance.Current.SpellAscension;

        public static bool Enabled => Figures.Slots.Count > 0;

        private static readonly Lazy<Dictionary<int, string>> _english = new(() =>
        {
            var texts = ClientText.Open(Paths.ClientTextFile(ClientText.TagOf(GameLanguage.English)), GameLanguage.English,
                why => Console.WriteLine($"[Ascendia] Spell names stay as numbers: {why}"));
            return texts == null ? [] : AscendedMonsters.NamesFrom(texts, "Spells");
        });

        internal static string NameOf(int spell) => _english.Value.TryGetValue(spell, out string? name) ? name : $"spell {spell}";

        // ─── Which spells ───────────────────────────────────────────────────────────────

        /// <summary>The spells a character can work on: both of each pair of its class and of the special ones it learnt, from the level it can cast them at.</summary>
        internal static List<int> SpellsOf(GameSession session)
        {
            var state = session.State;
            var learned = LearnedSpells.For(state.CharacterId, session.AccountId);
            return SpellTable.PairsOf(state.Breed)
                .Concat(SpellTable.CommonPairs.Where(p => learned.Contains(p.Base) || learned.Contains(p.Variant)))
                .SelectMany(p => new[] { p.Base, p.Variant })
                .Concat(learned.Where(s => SpellTable.PairOf(s) == null))
                .Where(s => s > 0 && SpellTable.GradeFor(s, state.CharacterLevel) > 0).Distinct().ToList();
        }

        // ─── Which enhancements each can take ───────────────────────────────────────────

        /// <summary>Why a spell cannot take an enhancement at a character's level; null when it can.</summary>
        internal static string? Refusal(SpellEnhancement enhancement, int spell, int level)
        {
            var limits = FightHandler.LimitesDe(spell, level);
            return limits.LevelId == 0 ? "This spell cannot be cast at this level." : Refusal(enhancement, limits, SpellEffects.De(spell, limits.Grade));
        }

        /// <summary>The same from the spell's own data, which is all it depends on: no spell is named anywhere.</summary>
        internal static string? Refusal(SpellEnhancement enhancement, FightHandler.LimitesDelHechizo spell, IReadOnlyList<SpellEffect> rows)
        {
            bool Has(int flag) => (spell.Flags & flag) != 0;
            return enhancement.Effect switch
            {
                SpellEnhancement.Damage => rows.Any(r => !r.ForClientOnly && EffectEngine.GrowsWithTheCaster(r.EffectId)) ? null : "This spell deals no damage of its own.",
                SpellEnhancement.Healing => rows.Any(r => !r.ForClientOnly && EffectEngine.Heals(r.EffectId)) ? null : "This spell does not heal by itself.",
                SpellEnhancement.Range => spell.AlcanceMaximo <= 0 ? "This spell is cast on yourself."
                    : Has(SpellLevelFlags.RangeCanBeBoosted) ? null : "This spell's range is fixed.",
                SpellEnhancement.CastsPerTarget => spell.PorObjetivo <= 0 ? "This spell has no limit per target."
                    : spell.Intervalo > 0 || spell.PorTurno > 0 && spell.PorTurno <= spell.PorObjetivo ? "This spell cannot be cast more often in a turn." : null,
                SpellEnhancement.Area => rows.Any(CanWiden) ? null : "This spell has no area that can grow.",
                SpellEnhancement.Cooldown => spell.Intervalo > 1 ? null : "This spell has no cooldown to shorten.",
                SpellEnhancement.ActionPoints => spell.Cost > 1 ? null : "This spell already costs 1 AP or less.",
                SpellEnhancement.LineOfSight => Has(SpellLevelFlags.CastTestLos) && spell.AlcanceMaximo > 1 ? null : "This spell needs no line of sight.",
                SpellEnhancement.Linear => Has(SpellLevelFlags.CastInLine | SpellLevelFlags.CastInDiagonal) ? null : "This spell is not cast in a line.",
                SpellEnhancement.Strike => rows.Any(r => !r.ForClientOnly && EffectEngine.GrowsWithTheCaster(r.EffectId) && r.RespondeA(EffectEngine.AlLanzar) && r.Delay == 0)
                    ? null : "This spell deals no damage of its own when it is cast.",
                _ => "The server does not know this enhancement.",
            };
        }

        // ─── What they do ───────────────────────────────────────────────────────────────

        internal static SpellAspect AspectOf(SpellEnhancement enhancement) => enhancement.Effect switch
        {
            SpellEnhancement.Damage => SpellAspect.BaseDamagePercent,
            SpellEnhancement.Healing => SpellAspect.HealingPercent,
            SpellEnhancement.Range => SpellAspect.AlcanceMaximo,
            SpellEnhancement.CastsPerTarget => SpellAspect.CastsPerTargetUp,
            SpellEnhancement.Area => SpellAspect.AreaUp,
            SpellEnhancement.Cooldown => SpellAspect.CastIntervalDown,
            SpellEnhancement.ActionPoints => SpellAspect.ApCostDown,
            SpellEnhancement.LineOfSight => SpellAspect.LineOfSightOff,
            SpellEnhancement.Linear => SpellAspect.LinearOff,
            _ => SpellAspect.Nada,
        };

        /// <summary>
        /// How the client is told of an enhancement (<see cref="SpellModifiers"/>); null for what only the server works out.
        /// </summary>
        /// <remarks>
        /// NOT MEASURED: 6 and 8. The protocol names them the cast interval and the cast in line (SpellModifierType), and no
        /// capture has either, so whether the client goes by them has to be seen in the game.
        /// </remarks>
        internal static (int Kind, int Action)? OnTheWire(SpellAspect aspect) => aspect switch
        {
            SpellAspect.CastIntervalDown => (6, SpellModifiers.Add),
            SpellAspect.LinearOff => (8, SpellModifiers.Subtract),
            _ => SpellModifiers.OnTheWire(aspect),
        };

        /// <summary>Gives a character's fighter the enhancements its spells wear.</summary>
        internal static void Enhance(Fighter fighter)
        {
            fighter.SpellEnhancements.Clear();
            fighter.AddedDamageLines.Clear();
            if (!Enabled) return;
            foreach (var (spell, made) in Load(fighter.Id))
                foreach (string id in made.Unlocked.Where(u => u.Value > 0 && u.Value <= made.Slots).Select(u => u.Key))
                    // One the figures no longer have, or that the spell's grade no longer takes, does nothing.
                    if (Figures.Enhancement(id) is { } worn && Refusal(worn, spell, fighter.Level) == null) Give(fighter, spell, worn);
        }

        internal static void Give(Fighter fighter, int spell, SpellEnhancement worn)
        {
            if (worn.Effect != SpellEnhancement.Strike) fighter.SpellEnhancements[(spell, AspectOf(worn))] = worn.Value;
            else (fighter.AddedDamageLines.TryGetValue(spell, out var lines) ? lines : fighter.AddedDamageLines[spell] = [])
                .Add(new(Array.IndexOf(SpellEnhancement.Elements, worn.Element), worn.Value, worn.Most));
        }

        /// <summary>The lines added to a spell, drawn for one cast of it: everybody it hits takes the same draw. Null without any.</summary>
        internal static FightInstance.CastStrikes? StrikesOf(Fighter caster, int spell)
            => caster.AddedDamageLines.TryGetValue(spell, out var lines)
                ? new(caster.Id, spell, lines.Select(l => (l, Random.Shared.Next(l.Min, l.Max + 1))).ToList()) : null;

        /// <summary>The effects that are plain damage of an element, by the element's number.</summary>
        private static readonly int[] PlainDamage = [100, 97, 99, 96, 98];

        /// <summary>An added line as a row of the spell, with the zone of the row it follows.</summary>
        internal static SpellEffect RowOf(AddedDamageLine line, SpellEffect follows)
        {
            var row = follows.ComoEfecto(PlainDamage[line.Element], line.Min, line.Max, 0);
            row.Element = line.Element;
            return row;
        }

        /// <summary>A figure with so many percent more, rounded up, so that it is one more at least.</summary>
        internal static int Grown(int figure, int percent)
            => percent <= 0 || figure <= 0 ? figure : checked((int)((figure * (100L + percent) + 99) / 100));

        /// <summary>The zones that grow evenly around their centre or along their line. A single cell, a ring and the whole map do not.</summary>
        private static readonly HashSet<int> Growing =
        [
            Zone.Circulo, Zone.Aspa, Zone.CruzRecta, Zone.DiagonalCross, Zone.DiagonalCrossWithoutCentre, Zone.Star, Zone.Square,
            Zone.Linea, Zone.Barra, Zone.MedioCirculo, Zone.LineaPerpendicular, Zone.DiagonalLine, Zone.Cone,
        ];

        /// <summary>From here on a zone is the whole map, written as a circle.</summary>
        private const int WholeMap = 50;

        /// <summary>
        /// Whether "+1 area" makes a row reach farther: a blow, a heal, a push or a change of a characteristic that a cast
        /// deals at once in one of the zones above. Not where the size means something else, such as how far a teleport
        /// goes or where summons and glyphs are put, nor a ring written as a circle or a cross, whose neighbours are other rows'.
        /// </summary>
        internal static bool CanWiden(SpellEffect row)
            => !row.ForClientOnly && row.RespondeA(EffectEngine.AlLanzar) && Growing.Contains(row.Forma)
               && row.Tamano is >= 1 and < WholeMap && row.TamanoMinimo < row.Tamano
               && (EffectEngine.EsDeDano(row.EffectId) || EffectEngine.Heals(row.EffectId) || row.EffectId is Push or Pull
                   || DatabaseManager.EffectMeta(row.EffectId).Characteristic != 0);

        private const int Push = 5, Pull = 6;

        /// <summary>A cast's rows with their zones that much larger.</summary>
        internal static IReadOnlyList<SpellEffect> Widened(IReadOnlyList<SpellEffect> rows, int by)
            => by <= 0 ? rows : rows.Select(r => CanWiden(r) ? r.WithSize(r.Tamano + by) : r).ToList();

        // ─── Slots and enhancements ─────────────────────────────────────────────────────

        /// <summary>Opens the next slot of a spell, and says what came of it. The session's turn must be held.</summary>
        internal static Task<string> OpenSlotAsync(GameSession session, int spell)
        {
            if (Hindrance(session, spell) is { } why) return Task.FromResult(why);
            int next = Of(session.CharacterId, spell).Slots + 1;
            if (next > Figures.Slots.Count) return Task.FromResult($"{NameOf(spell)} already has every slot.");
            bool free = SlotIsFree(session, spell, next);
            return BuyAsync(session, free ? Nothing : Figures.Slots[next - 1], $"Slot {next} of {NameOf(spell)} is open.",
                free ? transaction => AscendedForge.SpendFreeSlot(transaction, session.CharacterId) : null, command =>
            {
                command.CommandText = next == 1
                    ? "INSERT OR IGNORE INTO CharacterSpellSlots (CharacterId, SpellId, Slots) VALUES ($c, $s, 1);"
                    : "UPDATE CharacterSpellSlots SET Slots = $n WHERE CharacterId = $c AND SpellId = $s AND Slots = $n - 1;";
                command.Parameters.AddWithValue("$c", session.CharacterId);
                command.Parameters.AddWithValue("$s", spell);
                command.Parameters.AddWithValue("$n", next);
            });
        }

        /// <summary>Unlocks an enhancement for one spell for good.</summary>
        internal static Task<string> UnlockAsync(GameSession session, int spell, SpellEnhancement enhancement)
        {
            if (Hindrance(session, spell) is { } why) return Task.FromResult(why);
            if (Of(session.CharacterId, spell).Unlocked.ContainsKey(enhancement.Id)) return Task.FromResult($"{NameOf(spell)} already has {enhancement.Name}.");
            if (Refusal(enhancement, spell, session.State.CharacterLevel) is { } unfit) return Task.FromResult(unfit);
            bool first = UnlockIsFirst(session, spell, enhancement.Rarity);
            return BuyAsync(session, first ? Figures.FirstUnlock : Figures.Unlocks[enhancement.Rarity], $"{enhancement.Name} is unlocked for {NameOf(spell)}.",
                first ? transaction => AscendedForge.SpendFreeUnlock(transaction, session.CharacterId, enhancement.Rarity) : null, command =>
            {
                command.CommandText = "INSERT OR IGNORE INTO CharacterSpellEnhancements (CharacterId, SpellId, Enhancement) VALUES ($c, $s, $e);";
                command.Parameters.AddWithValue("$c", session.CharacterId);
                command.Parameters.AddWithValue("$s", spell);
                command.Parameters.AddWithValue("$e", enhancement.Id);
            });
        }

        private static readonly IReadOnlyDictionary<string, int> Nothing = new Dictionary<string, int>();

        /// <summary>
        /// Whether a gift pays a spell's next slot: a first one, of a spell that has a use for what was given with it, so
        /// that nobody spends the lesson's slot where its enhancement does not fit.
        /// </summary>
        internal static bool SlotIsFree(GameSession session, int spell, int slot)
            => slot == 1 && GiftFor(session) is { } fits && fits(spell);

        /// <summary>Which spells a gift's slot is for; null for a character with none to open.</summary>
        internal static Func<int, bool>? GiftFor(GameSession session)
        {
            if (AscendedForge.FreeSlots(session.CharacterId) == 0) return null;
            var rarities = Figures.Unlocks.Keys.Where(r => AscendedForge.FreeUnlocks(session.CharacterId, r) > 0).ToHashSet();
            var given = Figures.Enhancements.Where(e => rarities.Contains(e.Rarity)).ToList();
            return spell => given.Count == 0 || given.Any(e => Refusal(e, spell, session.State.CharacterLevel) == null);
        }

        /// <summary>Whether an enhancement has the first one's price, by a gift: only for a spell that has a slot to wear it in.</summary>
        internal static bool UnlockIsFirst(GameSession session, int spell, string rarity)
            => AscendedForge.FreeUnlocks(session.CharacterId, rarity) > 0 && Of(session.CharacterId, spell).Slots > 0;

        /// <summary>Whether any spell of a character wears an enhancement.</summary>
        public static bool WearsAny(long character) => Load(character).Values.Any(s => s.Unlocked.Values.Any(slot => slot > 0));

        /// <summary>Whether a character has unlocked an enhancement of any spell.</summary>
        internal static bool UnlockedAny(long character) => Load(character).Values.Any(s => s.Unlocked.Count > 0);

        /// <summary>Whether it has opened a slot of any spell.</summary>
        internal static bool OpenedAny(long character) => Load(character).Values.Any(s => s.Slots > 0);

        /// <summary>
        /// Puts an unlocked enhancement in a slot of its spell, in place of what is there; slot 0 is the first empty one.
        /// It moves when it is in another slot.
        /// </summary>
        internal static string Equip(GameSession session, int spell, SpellEnhancement enhancement, int slot)
        {
            if (Hindrance(session, spell) is { } why) return why;
            var made = Of(session.CharacterId, spell);
            if (!made.Unlocked.TryGetValue(enhancement.Id, out int from)) return $"{enhancement.Name} is not unlocked for {NameOf(spell)}.";
            if (made.Slots == 0) return $"{NameOf(spell)} has no slot yet.";
            if (slot == 0) slot = from > 0 ? from : Enumerable.Range(1, made.Slots).FirstOrDefault(n => made.In(n) == null);
            if (slot == 0) return "Every slot is taken. Say which one to use.";
            if (slot < 1 || slot > made.Slots) return $"{NameOf(spell)} has {made.Slots} slot(s).";
            if (Refusal(enhancement, spell, session.State.CharacterLevel) is { } unfit) return unfit;
            var alike = made.Unlocked.Where(u => u.Value > 0 && u.Value != slot && u.Key != enhancement.Id).Select(u => Figures.Enhancement(u.Key))
                .FirstOrDefault(e => e?.Family == enhancement.Family);
            if (alike != null) return $"{alike.Name} is in another slot, and a spell has one of a kind at a time.";

            using var db = AscendiaStore.Open();
            using var transaction = db.BeginTransaction(deferred: false);
            Wear(transaction, session.CharacterId, spell, null, slot);
            if (Wear(transaction, session.CharacterId, spell, enhancement.Id, slot) != 1) return "Your enhancements changed meanwhile. Try again.";
            transaction.Commit();
            return $"{enhancement.Name} is in slot {slot} of {NameOf(spell)}.";
        }

        /// <summary>Empties a slot. The enhancement stays unlocked.</summary>
        internal static string Remove(GameSession session, int spell, int slot)
        {
            if (Hindrance(session, spell) is { } why) return why;
            using var db = AscendiaStore.Open();
            using var transaction = db.BeginTransaction(deferred: false);
            int removed = slot > 0 ? Wear(transaction, session.CharacterId, spell, null, slot) : 0;
            transaction.Commit();
            return removed == 0 ? $"There is nothing in slot {slot} of {NameOf(spell)}." : $"Slot {slot} of {NameOf(spell)} is empty.";
        }

        /// <summary>Puts an enhancement in a slot, or with none named takes out whatever is in it.</summary>
        private static int Wear(SqliteTransaction transaction, long character, int spell, string? enhancement, int slot)
        {
            using var command = transaction.Connection!.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE CharacterSpellEnhancements SET Slot = " + (enhancement == null ? "0" : "$n") +
                                  " WHERE CharacterId = $c AND SpellId = $s AND " + (enhancement == null ? "Slot = $n;" : "Enhancement = $e;");
            command.Parameters.AddWithValue("$c", character);
            command.Parameters.AddWithValue("$s", spell);
            command.Parameters.AddWithValue("$n", slot);
            command.Parameters.AddWithValue("$e", enhancement ?? "");
            return command.ExecuteNonQuery();
        }

        private static string? Hindrance(GameSession session, int spell)
            => !Enabled ? "Spell Ascension is off on this server."
             : AscensionShards.Hindrance(session) ?? (SpellsOf(session).Contains(spell) ? null : "You do not have this spell.");

        /// <summary>Takes a cost and writes what it buys, both or neither.</summary>
        private static async Task<string> BuyAsync(GameSession session, IReadOnlyDictionary<string, int> cost, string bought,
            Func<SqliteTransaction, bool>? spendGift, Action<SqliteCommand> write)
        {
            var rarities = AscendiaBalance.Current.AscendedMonsters;
            // The tutorial's shards are bound: they pay for its gift and for nothing else here.
            Func<GameSession, int, int> held = spendGift != null ? AscendedForge.HeldForGift : AscensionShards.Held;
            var missing = cost.Select(c => (Rarity: rarities.Rarity(c.Key)!, Needs: c.Value))
                .Where(c => held(session, c.Rarity.Shard) < c.Needs).ToList();
            if (missing.Count > 0)
                return $"That costs {Describe(cost)} shards. You have " +
                       string.Join(" and ", missing.Select(c => $"{held(session, c.Rarity.Shard)} {c.Rarity.Name}")) + ".";

            var stacks = AscensionShards.Change(session.CharacterId, cost.SelectMany(c => rarities.Rarity(c.Key)!.Shard is var shard && spendGift != null
                ? AscendedForge.BoundFirst(session, shard, c.Value) : [new AscensionShards.Move(shard, -c.Value)]), transaction =>
            {
                if (spendGift?.Invoke(transaction) == false) return false;
                using var command = transaction.Connection!.CreateCommand();
                command.Transaction = transaction;
                write(command);
                return command.ExecuteNonQuery() == 1;
            });
            if (stacks == null) return "Your shards changed meanwhile. Try again.";
            await AscensionShards.ShowAsync(session, stacks);
            return bought;
        }

        internal static string Describe(IReadOnlyDictionary<string, int> cost)
            => string.Join(" and ", cost.Select(c => $"{c.Value} {AscendiaBalance.Current.AscendedMonsters.Rarity(c.Key)?.Name}"));

        // ─── What is kept ───────────────────────────────────────────────────────────────

        internal static AscendedSpell Of(long character, int spell) => Load(character).GetValueOrDefault(spell) ?? AscendedSpell.None;

        /// <summary>Every spell a character has a slot or an enhancement for.</summary>
        internal static Dictionary<int, AscendedSpell> Load(long character)
        {
            var slots = new Dictionary<int, int>();
            var unlocked = new Dictionary<int, Dictionary<string, int>>();
            using var db = AscendiaStore.Open();
            using var command = db.CreateCommand();
            // One statement, so that both are of the same moment.
            command.CommandText = "SELECT SpellId, NULL, Slots FROM CharacterSpellSlots WHERE CharacterId = $c " +
                                  "UNION ALL SELECT SpellId, Enhancement, Slot FROM CharacterSpellEnhancements WHERE CharacterId = $c;";
            command.Parameters.AddWithValue("$c", character);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                int spell = reader.GetInt32(0);
                if (reader.IsDBNull(1)) slots[spell] = reader.GetInt32(2);
                else (unlocked.TryGetValue(spell, out var of) ? of : unlocked[spell] = [])[reader.GetString(1)] = reader.GetInt32(2);
            }
            return slots.Keys.Union(unlocked.Keys).ToDictionary(s => s, s => new AscendedSpell(slots.GetValueOrDefault(s), unlocked.GetValueOrDefault(s) ?? []));
        }
    }
}
