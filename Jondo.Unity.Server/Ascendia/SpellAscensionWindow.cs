using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// What JondoFix's Spell Ascension window shows: the character's spells with what is in their slots, and all there is
    /// to know and to do about one of them. Every word and figure is the server's; the window only draws them.
    /// </summary>
    internal static class SpellAscensionWindow
    {
        private static SpellAscensionFigures Figures => AscendiaBalance.Current.SpellAscension;

        /// <param name="chosen">The spell to tell all about; the first of the character's when it has no such spell.</param>
        internal static object Of(GameSession session, int chosen, string said)
        {
            var spells = SpellAscension.SpellsOf(session);
            var made = SpellAscension.Load(session.CharacterId);
            var gift = SpellAscension.GiftFor(session);
            // It opens on one that the gift is for.
            if (!spells.Contains(chosen)) chosen = spells.FirstOrDefault(gift ?? (_ => true), spells.FirstOrDefault());
            bool first = Figures.Unlocks.Keys.Any(r => AscendedForge.FreeUnlocks(session.CharacterId, r) > 0);
            return new
            {
                said,
                fighting = session.State.IsInFight,
                shards = AscendiaBalance.Current.AscendedMonsters.Rarities.Select(r => new { id = r.Id, name = r.Name, colour = r.Colour, held = first ? AscendedForge.HeldForGift(session, r.Shard) : AscensionShards.Held(session, r.Shard) }),
                // Said of the spell shown while a gift waits for another.
                note = gift != null && !gift(chosen) && (made.GetValueOrDefault(chosen)?.Slots ?? 0) == 0 ? "Lysera's gift is not for this spell. Pick one of the bright ones on the left." : "",
                spells = spells.Select(s => new
                {
                    id = s,
                    name = SpellAscension.NameOf(s),
                    icon = DreamSpells.IconOf(s),
                    // Those a waiting gift cannot be used on are drawn dark.
                    fits = gift == null || gift(s),
                    // What each slot holds, by its rarity: "" for a closed one, "-" for an empty one.
                    slots = Enumerable.Range(1, Figures.Slots.Count).Select(n => made.GetValueOrDefault(s) is not { } of || n > of.Slots ? ""
                        : Figures.Enhancement(of.In(n)) is { } worn ? worn.Rarity : "-"),
                }),
                spell = chosen == 0 ? null : About(session, chosen, made.GetValueOrDefault(chosen) ?? AscendedSpell.None),
            };
        }

        private static object About(GameSession session, int spell, AscendedSpell made)
        {
            int level = session.State.CharacterLevel;
            // The first one's price is told before its slot is open, and can be paid once it is.
            bool opens = made.Slots > 0 || SpellAscension.SlotIsFree(session, spell, 1);
            var first = Figures.Unlocks.Keys.ToDictionary(r => r, r => opens && AscendedForge.FreeUnlocks(session.CharacterId, r) > 0);
            return new
            {
                id = spell,
                name = SpellAscension.NameOf(spell),
                icon = DreamSpells.IconOf(spell),
                figures = FiguresOf(session.CharacterId, spell, level).Select(f => new { name = f.Name, plain = f.Plain, now = f.Now }),
                slots = Figures.Slots.Select((cost, i) => new
                {
                    open = i < made.Slots,
                    // Only the next one can be opened.
                    next = i == made.Slots,
                    price = i == made.Slots && SpellAscension.SlotIsFree(session, spell, i + 1) ? Price(Nothing) : Price(cost),
                    can = i == made.Slots && (SpellAscension.SlotIsFree(session, spell, i + 1) || Affords(session, cost)),
                    worn = Figures.Enhancement(made.In(i + 1)) is { } worn ? new { id = worn.Id, name = worn.Name, rarity = worn.Rarity, colour = Colour(worn.Rarity) } : null,
                }),
                enhancements = Figures.Enhancements.Select(e => new
                {
                    id = e.Id,
                    name = e.Name,
                    rarity = e.Rarity,
                    colour = Colour(e.Rarity),
                    about = Explain(e),
                    refusal = SpellAscension.Refusal(e, spell, level) ?? "",
                    unlocked = made.Unlocked.ContainsKey(e.Id),
                    slot = made.Unlocked.GetValueOrDefault(e.Id),
                    // An empty price is a gift's, which the window calls free.
                    price = Price(first[e.Rarity] ? Figures.FirstUnlock : Figures.Unlocks[e.Rarity]),
                    can = first[e.Rarity] ? made.Slots > 0 && Affords(session, Figures.FirstUnlock, AscendedForge.HeldForGift) : Affords(session, Figures.Unlocks[e.Rarity]),
                    // What the tutorial's player is looking for.
                    gift = first[e.Rarity],
                }),
            };
        }

        private static readonly IReadOnlyDictionary<string, int> Nothing = new Dictionary<string, int>();

        private static string Colour(string rarity) => AscendiaBalance.Current.AscendedMonsters.Rarity(rarity)?.Colour ?? "#ffffff";

        private static object Price(IReadOnlyDictionary<string, int> cost) => cost.Select(c => new { id = c.Key, count = c.Value });

        private static string Some(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";

        private static bool Affords(GameSession session, IReadOnlyDictionary<string, int> cost, Func<GameSession, int, int>? held = null)
            => cost.All(c => (held ?? AscensionShards.Held)(session, AscendiaBalance.Current.AscendedMonsters.Rarity(c.Key)!.Shard) >= c.Value);

        internal static string Explain(SpellEnhancement e) => e.Effect switch
        {
            SpellEnhancement.Damage => $"{e.Value}% more of the spell's own damage.",
            SpellEnhancement.Healing => $"Heals {e.Value}% more.",
            SpellEnhancement.Range => $"Reaches {Some(e.Value, "cell")} farther.",
            SpellEnhancement.CastsPerTarget => $"{Some(e.Value, "more cast")} on the same target each turn.",
            SpellEnhancement.Area => $"The area reaches {Some(e.Value, "cell")} farther.",
            SpellEnhancement.Cooldown => $"Ready again {Some(e.Value, "turn")} sooner, at best every turn.",
            SpellEnhancement.ActionPoints => $"Costs {e.Value} AP less, never under 1.",
            SpellEnhancement.LineOfSight => "Can be cast past obstacles and other fighters.",
            SpellEnhancement.Linear => "Can be cast in any direction, not only in a line.",
            SpellEnhancement.Strike => $"Adds {e.Value} to {e.Most} {ElementName(e.Element)} damage, once on each target.",
            _ => "",
        };

        /// <summary>A spell's figures as it is and as its slots make it, those it has.</summary>
        internal static List<(string Name, string Plain, string Now)> FiguresOf(long character, int spell, int level)
        {
            var limits = FightHandler.LimitesDe(spell, level);
            Fighter plain = new() { Id = character, Level = level }, now = new() { Id = character, Level = level };
            SpellAscension.Enhance(now);
            var told = new List<(string, string, string)>();
            void Tell(string name, Func<Fighter, string> of)
            {
                var (was, become) = (of(plain), of(now));
                if (was.Length > 0 || become.Length > 0) told.Add((name, was, become));
            }

            var rows = SpellEffects.De(spell, limits.Grade).Where(r => !r.ForClientOnly).ToList();
            Tell("AP cost", f => SpellModifiers.ApCost(f, spell, limits.Cost, 0).ToString());
            Tell("Range", f => SpellModifiers.Range(f, spell, limits.AlcanceMinimo, limits.AlcanceMaximo, 0) is var (min, max) && max == 0 ? "On yourself" : min == max ? $"{max}" : $"{min} to {max}");
            Tell("Base damage", f => string.Join(", ", rows.Where(r => EffectEngine.GrowsWithTheCaster(r.EffectId))
                .Select(r => Dice(r, f.Enhancement(spell, SpellAspect.BaseDamagePercent)) + " " + ElementOf(r)).Distinct()
                .Concat((f.AddedDamageLines.GetValueOrDefault(spell) ?? []).Select(l => $"{l.Min} to {l.Max} {ElementName(SpellEnhancement.Elements[l.Element])}"))));
            Tell("Base healing", f => string.Join(", ", rows.Where(r => EffectEngine.Heals(r.EffectId))
                .Select(r => Dice(r, f.Enhancement(spell, SpellAspect.HealingPercent)) + (EffectEngine.EsCuraFija(r.EffectId) ? "" : "%")).Distinct()));
            Tell("Area", f => rows.Where(SpellAscension.CanWiden).Select(r => r.Tamano).DefaultIfEmpty(0).Max() is var size && size > 0
                ? Some(size + f.Enhancement(spell, SpellAspect.AreaUp), "cell") : "");
            Tell("Casts per turn", f => Count(SpellModifiers.CastsPerTurn(f, spell, limits.PorTurno, 0)));
            Tell("Casts per target", f => Count(SpellModifiers.CastsPerTarget(f, spell, limits.PorObjetivo, 0)));
            Tell("Cooldown", f => SpellModifiers.CastInterval(f, spell, limits.Intervalo, 0) is > 0 and var turns ? Some(turns, "turn") : "");
            if (limits.AlcanceMaximo > 0)
            {
                Tell("Line of sight", f => (limits.Flags & SpellLevelFlags.CastTestLos) != 0 && !SpellModifiers.Holds(f, spell, SpellAspect.LineOfSightOff, 0) ? "Needed" : "Not needed");
                Tell("Cast in a line", f => (limits.Flags & (SpellLevelFlags.CastInLine | SpellLevelFlags.CastInDiagonal)) != 0
                    && !SpellModifiers.Holds(f, spell, SpellAspect.LinearOff, 0) ? "Yes" : "No");
            }
            return told;

            static string Count(int cap) => cap > 0 ? $"{cap}" : "";
            static string Dice(SpellEffect row, int percent)
            {
                int least = SpellAscension.Grown(row.DiceNum, percent), most = SpellAscension.Grown(Math.Max(row.DiceNum, row.DiceSide), percent);
                return least == most ? $"{least}" : $"{least} to {most}";
            }
        }

        private static string ElementOf(SpellEffect row)
        {
            int element = row.Element >= 0 ? row.Element : DatabaseManager.EffectElement(row.EffectId);
            return element >= 0 && element < SpellEnhancement.Elements.Length ? ElementName(SpellEnhancement.Elements[element]) : "best element";
        }

        private static string ElementName(string element) => char.ToUpperInvariant(element[0]) + element[1..];
    }
}
