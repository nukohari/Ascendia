using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The Spell Ascension window: the character's spells with their slots on the left; on the right one of them, with its
    /// figures as it is and as enhanced, its three slots and every enhancement with what it costs or why it does not fit.
    /// </summary>
    /// <remarks>
    /// The server says all of it and does all of it (<c>ascendia/spells</c>). What spends shards is asked twice: the first
    /// press turns the button into its own question.
    /// </remarks>
    internal static partial class AscendiaHud
    {
        private const float SpellsAgain = 4f, ConfirmFor = 5f;
        private static readonly Color Dark = new Color(0.08f, 0.09f, 0.14f, 1f), Good = new Color(0.6f, 0.95f, 0.6f), Off = new Color(0.55f, 0.56f, 0.65f);

        /// <summary>A line of the list: its background and its three marks.</summary>
        private sealed class SpellRow
        {
            public VisualElement Line;
            public List<VisualElement> Marks;
        }

        private static readonly Dictionary<int, SpellRow> SpellRows = new Dictionary<int, SpellRow>();
        /// <summary>The server's last answer, whole, and as it was written, to know when it changed.</summary>
        private static JsonElement? _spells;
        private static string _spellsText = "", _spellsSaid = "", _spellsDrawn = "", _confirm = "";
        private static int _spell, _slot;
        private static float _spellsAskedAt, _confirmedAt;
        private static bool _spellsAsking, _spellsChoosing;
        private static ScrollView _spellList, _spellAbout;

        private static void OpenSpells()
        {
            SpellRows.Clear();
            _spellList = _spellAbout = null;
            _spellsSaid = _spellsDrawn = _confirm = "";
            _slot = 0;
            DrawSpells();
            AskSpells("");
        }

        private static void TickSpells()
        {
            if (!Windows["spells"].IsOpen) return;
            if (_confirm.Length > 0 && Time.realtimeSinceStartup - _confirmedAt > ConfirmFor)
            {
                _confirm = "";
                DrawSpells();
            }
            if (!_spellsAsking && Time.realtimeSinceStartup - _spellsAskedAt >= SpellsAgain) AskSpells("");
        }

        /// <param name="what">What to do to the spell shown, or nothing to only look.</param>
        private static void AskSpells(string what, string enhancement = "", int slot = 0)
        {
            // One press, one purchase: the next waits for the server's answer.
            if (what.Length > 0 && _spellsChoosing) return;
            _spellsAsking = true;
            _spellsChoosing |= what.Length > 0;
            _spellsAskedAt = Time.realtimeSinceStartup;
            _confirm = "";
            int spell = _spell;
            var request = new Dictionary<string, object> { ["token"] = MonsterGroupTooltip.Token, ["spell"] = spell, ["do"] = what, ["enhancement"] = enhancement, ["slot"] = slot };
            Task.Run(async () =>
            {
                var (code, body) = await AdminItemsUi.PostAsync("ascendia/spells", request);
                JsonElement? answer = null;
                try
                {
                    if (code == 200) using (var doc = JsonDocument.Parse(body)) answer = doc.RootElement.Clone();
                }
                catch (Exception ex) { ToUnity.Enqueue(() => MelonLogger.Warning($"[JondoFix] Spell Ascension: {ex.Message}")); }
                ToUnity.Enqueue(() =>
                {
                    _spellsAsking = false;
                    if (what.Length > 0) _spellsChoosing = false;
                    // Another spell was picked meanwhile: its own answer is on its way.
                    bool late = spell != _spell;
                    if (answer != null && (!late || what.Length > 0))
                    {
                        string said = answer.Value.GetProperty("said").GetString() ?? "";
                        if (what.Length > 0) _spellsSaid = said;
                        if (!late)
                        {
                            _spells = answer;
                            _spellsText = body;
                            var about = answer.Value.GetProperty("spell");
                            if (about.ValueKind == JsonValueKind.Object) _spell = about.GetProperty("id").GetInt32();
                        }
                    }
                    else if (answer == null) _spellsSaid = code == 409 ? "Try again in a moment." : "The server did not answer. Try again.";
                    DrawSpells();
                });
            });
        }

        private static void DrawSpells()
        {
            var window = Windows["spells"];
            if (!window.IsOpen) return;
            AscendiaArt.Back(window.Body, "window_spells", Color.clear);
            if (_spells == null)
            {
                if (window.Body.childCount == 0 || _spellsSaid.Length > 0)
                {
                    window.Body.Clear();
                    Write(window.Body, _spellsSaid.Length > 0 ? _spellsSaid : "One moment...", 20f, Faint);
                }
                return;
            }
            string now = string.Join("|", AscendiaArt.Version, _spell, _slot, _confirm, _spellsSaid, _spellsText);
            if (now == _spellsDrawn) return;
            _spellsDrawn = now;

            var all = _spells.Value;
            if (_spellList == null) LayOutSpells(window.Body);
            DrawSpellList(all.GetProperty("spells").EnumerateArray().ToList());
            var one = all.GetProperty("spell");
            // Where it was scrolled to stays, but for another spell's.
            var at = _spellAbout.scrollOffset;
            bool same = _spellAbout.name == "spell" + _spell;
            _spellAbout.Clear();
            if (one.ValueKind == JsonValueKind.Object && one.GetProperty("id").GetInt32() == _spell) DrawSpell(_spellAbout, all, one);
            _spellAbout.name = "spell" + _spell;
            _spellAbout.scrollOffset = same ? at : Vector2.zero;
        }

        private static void LayOutSpells(VisualElement into)
        {
            into.Clear();
            var halves = AdminItemsUi.Row();
            halves.style.flexGrow = new StyleFloat(1f);
            halves.style.alignItems = new StyleEnum<Align>(Align.Stretch);
            // Without it the lists would push the window's bottom down instead of scrolling.
            halves.style.minHeight = new StyleLength(0f);
            into.Add(halves);
            _spellList = new ScrollView(ScrollViewMode.Vertical);
            _spellList.style.width = new StyleLength(330f);
            _spellList.style.flexShrink = new StyleFloat(0f);
            _spellList.style.marginRight = new StyleLength(18f);
            halves.Add(_spellList);
            _spellAbout = new ScrollView(ScrollViewMode.Vertical);
            _spellAbout.style.flexGrow = new StyleFloat(1f);
            _spellAbout.style.flexBasis = new StyleLength(0f);
            halves.Add(_spellAbout);
        }

        /// <summary>The lines are made once and then only coloured: one replaced while pressed would lose the click.</summary>
        private static void DrawSpellList(List<JsonElement> spells)
        {
            if (spells.Count != SpellRows.Count || spells.Any(s => !SpellRows.ContainsKey(s.GetProperty("id").GetInt32())))
            {
                SpellRows.Clear();
                _spellList.Clear();
                foreach (var spell in spells)
                {
                    int id = spell.GetProperty("id").GetInt32();
                    var line = Box(_spellList, 46f);
                    line.style.marginBottom = new StyleLength(4f);
                    line.Add(MonsterGroupTooltip.SpellIcon(spell.GetProperty("icon").GetInt32(), 38f));
                    var name = Write(line, spell.GetProperty("name").GetString(), 17f, Color.white);
                    name.style.flexGrow = name.style.flexShrink = new StyleFloat(1f);
                    name.style.flexBasis = new StyleLength(0f);
                    name.style.marginLeft = new StyleLength(8f);
                    name.pickingMode = PickingMode.Ignore;
                    var marks = new List<VisualElement>();
                    for (int i = 0; i < spell.GetProperty("slots").GetArrayLength(); i++)
                    {
                        var mark = new VisualElement();
                        mark.pickingMode = PickingMode.Ignore;
                        mark.style.width = mark.style.height = new StyleLength(14f);
                        mark.style.marginRight = new StyleLength(5f);
                        mark.style.flexShrink = new StyleFloat(0f);
                        Round(mark, 3f);
                        line.Add(mark);
                        marks.Add(mark);
                    }
                    OnPress(line, () =>
                    {
                        if (_spell == id) return;
                        _spell = id;
                        _slot = 0;
                        _spellsSaid = "";
                        AskSpells("");
                        DrawSpells();
                    });
                    SpellRows[id] = new SpellRow { Line = line, Marks = marks };
                }
            }
            foreach (var spell in spells)
            {
                int id = spell.GetProperty("id").GetInt32();
                AscendiaArt.Back(SpellRows[id].Line, id == _spell ? "row_current" : "row", id == _spell ? new Color(0.42f, 0.33f, 0.14f, 1f) : Tile);
                int i = 0;
                foreach (var slot in spell.GetProperty("slots").EnumerateArray())
                {
                    string holds = slot.GetString();
                    // Closed: a dark square. Open and empty: an outline. Taken: the colour of what is in it.
                    var mark = SpellRows[id].Marks[i++];
                    mark.style.backgroundColor = new StyleColor(holds.Length > 1 ? Parsed(holds) : Dark);
                    Outline(mark, 2f, holds.Length > 0 ? Color.white : Dark);
                }
            }
        }

        private static void DrawSpell(VisualElement into, JsonElement all, JsonElement spell)
        {
            bool fighting = all.GetProperty("fighting").GetBoolean();
            var head = AdminItemsUi.Row();
            head.style.alignItems = new StyleEnum<Align>(Align.Center);
            head.style.flexShrink = new StyleFloat(0f);
            into.Add(head);
            head.Add(MonsterGroupTooltip.SpellIcon(spell.GetProperty("icon").GetInt32(), 56f));
            Write(head, spell.GetProperty("name").GetString(), 26f, Color.white, true).style.marginLeft = new StyleLength(12f);

            string note = fighting ? "Nothing can be changed during a fight." : _spellsSaid;
            var told = Write(into, note.Length > 0 ? note : "Open a slot, unlock an enhancement and put it in. What you unlock stays yours.", 17f, fighting ? Gold : note.Length > 0 ? Good : Faint);
            told.style.marginTop = told.style.marginBottom = new StyleLength(8f);

            // ─── The slots ───
            var slots = AdminItemsUi.Row();
            slots.style.alignItems = new StyleEnum<Align>(Align.Stretch);
            slots.style.flexShrink = new StyleFloat(0f);
            into.Add(slots);
            int nth = 0;
            foreach (var slot in spell.GetProperty("slots").EnumerateArray())
            {
                int number = ++nth;
                bool open = slot.GetProperty("open").GetBoolean();
                var worn = slot.GetProperty("worn");
                var box = new VisualElement();
                box.style.flexGrow = new StyleFloat(1f);
                box.style.flexBasis = new StyleLength(0f);
                box.style.minHeight = new StyleLength(112f);
                box.style.marginRight = new StyleLength(nth < 3 ? 8f : 0f);
                box.style.paddingLeft = box.style.paddingRight = box.style.paddingTop = box.style.paddingBottom = new StyleLength(8f);
                box.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                AscendiaArt.Back(box, open ? "slot" : "slot_closed", open ? Tile : Dark);
                Round(box, 4f);
                Outline(box, 2f, open && _slot == number ? Gold : worn.ValueKind == JsonValueKind.Object ? Parsed(worn.GetProperty("colour").GetString()) : Color.clear);
                slots.Add(box);
                Write(box, $"Slot {number}", 15f, Faint).pickingMode = PickingMode.Ignore;
                if (worn.ValueKind == JsonValueKind.Object)
                {
                    Write(box, worn.GetProperty("name").GetString(), 18f, Parsed(worn.GetProperty("colour").GetString()), true).pickingMode = PickingMode.Ignore;
                    box.Add(Press("Take out", !fighting, () => AskSpells("remove", slot: number)));
                }
                else if (open) Write(box, "Empty", 18f, Color.white).pickingMode = PickingMode.Ignore;
                else if (slot.GetProperty("next").GetBoolean())
                {
                    string cost = slot.GetProperty("cost").GetString();
                    Write(box, cost, 15f, slot.GetProperty("can").GetBoolean() ? Color.white : Off).pickingMode = PickingMode.Ignore;
                    box.Add(Spend("slot", "Open", !fighting && slot.GetProperty("can").GetBoolean(), () => AskSpells("slot")));
                }
                else Write(box, "Closed", 18f, Off).pickingMode = PickingMode.Ignore;
                if (open) OnPress(box, () =>
                {
                    _slot = _slot == number ? 0 : number;
                    DrawSpells();
                });
            }

            var held = AdminItemsUi.Row();
            held.style.alignItems = new StyleEnum<Align>(Align.Center);
            held.style.flexShrink = new StyleFloat(0f);
            held.style.marginTop = new StyleLength(10f);
            into.Add(held);
            Write(held, "Your shards", 16f, Faint).style.marginRight = new StyleLength(6f);
            foreach (var shard in all.GetProperty("shards").EnumerateArray())
            {
                var picture = new VisualElement();
                picture.style.width = picture.style.height = new StyleLength(28f);
                picture.style.flexShrink = new StyleFloat(0f);
                picture.style.marginLeft = new StyleLength(12f);
                picture.style.marginRight = new StyleLength(4f);
                AscendiaArt.Back(picture, "shard_" + shard.GetProperty("id").GetString(), Color.clear);
                held.Add(picture);
                Write(held, shard.GetProperty("held").GetInt32().ToString("N0", System.Globalization.CultureInfo.InvariantCulture), 16f, Parsed(shard.GetProperty("colour").GetString()), true);
            }

            // ─── The figures ───
            into.Add(Figures("", "Base", "Now", Faint, 15f, 14f));
            foreach (var figure in spell.GetProperty("figures").EnumerateArray())
            {
                string plain = figure.GetProperty("plain").GetString(), now = figure.GetProperty("now").GetString();
                into.Add(Figures(figure.GetProperty("name").GetString(), plain, now, plain == now ? Color.white : Good, 16f, 3f));
            }

            // ─── The enhancements ───
            Write(into, "Enhancements", 20f, Color.white, true).style.marginTop = new StyleLength(14f);
            Write(into, _slot > 0 ? $"The next one you put in goes in slot {_slot}." : "Click an open slot to choose where the next one goes.", 15f, Faint);
            foreach (var one in spell.GetProperty("enhancements").EnumerateArray().OrderBy(e => e.GetProperty("refusal").GetString().Length > 0))
            {
                string id = one.GetProperty("id").GetString(), refusal = one.GetProperty("refusal").GetString();
                bool fits = refusal.Length == 0, unlocked = one.GetProperty("unlocked").GetBoolean(), can = one.GetProperty("can").GetBoolean();
                int slot = one.GetProperty("slot").GetInt32();
                var line = Box(into, 0f);
                line.style.minHeight = new StyleLength(50f);
                line.style.marginTop = new StyleLength(5f);
                line.style.paddingTop = line.style.paddingBottom = new StyleLength(5f);
                AscendiaArt.Back(line, "row", fits ? Tile : Dark);
                var words = new VisualElement();
                words.style.flexGrow = words.style.flexShrink = new StyleFloat(1f);
                words.style.flexBasis = new StyleLength(0f);
                words.style.marginRight = new StyleLength(8f);
                line.Add(words);
                Write(words, one.GetProperty("name").GetString(), 17f, fits ? Parsed(one.GetProperty("colour").GetString()) : Off, true);
                Write(words, fits ? one.GetProperty("about").GetString() : refusal, 14f, fits ? Faint : Off);
                if (slot > 0) Write(line, $"In slot {slot}", 16f, Good).style.marginRight = new StyleLength(8f);
                else if (unlocked && fits) line.Add(Press("Put in", !fighting, () => AskSpells("equip", id, _slot)));
                else if (unlocked) Write(line, "Unlocked", 16f, Off).style.marginRight = new StyleLength(8f);
                else if (fits)
                {
                    Write(line, one.GetProperty("cost").GetString(), 15f, can ? Color.white : Off).style.marginRight = new StyleLength(8f);
                    line.Add(Spend("unlock " + id, "Unlock", can && !fighting, () => AskSpells("unlock", id)));
                }
            }
        }

        /// <summary>A button that spends shards: it asks before it does.</summary>
        private static VisualElement Spend(string key, string text, bool can, Action spend)
            => Press(_confirm == key ? "Sure?" : text, can, () =>
            {
                if (_confirm == key) { spend(); return; }
                _confirm = key;
                _confirmedAt = Time.realtimeSinceStartup;
                DrawSpells();
            });

        private static VisualElement Figures(string name, string plain, string now, Color colour, float size, float above)
        {
            var line = AdminItemsUi.Row();
            line.style.flexShrink = new StyleFloat(0f);
            line.style.marginTop = new StyleLength(above);
            foreach (var (text, width, shade) in new[] { (name, 24f, Faint), (plain, 38f, name.Length == 0 ? Faint : Color.white), (now, 38f, colour) })
                Write(line, text, size, shade).style.width = new StyleLength(new Length(width, LengthUnit.Percent));
            return line;
        }

        /// <summary>A line with rounded corners to put things side by side in.</summary>
        private static VisualElement Box(VisualElement into, float height)
        {
            var line = AdminItemsUi.Row();
            line.style.alignItems = new StyleEnum<Align>(Align.Center);
            line.style.flexShrink = new StyleFloat(0f);
            if (height > 0f) line.style.height = new StyleLength(height);
            line.style.paddingLeft = new StyleLength(8f);
            Round(line, 4f);
            into.Add(line);
            return line;
        }

        private static void Outline(VisualElement element, float width, Color colour)
        {
            element.style.borderLeftWidth = element.style.borderRightWidth = element.style.borderTopWidth = element.style.borderBottomWidth = new StyleFloat(width);
            element.style.borderLeftColor = element.style.borderRightColor = element.style.borderTopColor = element.style.borderBottomColor = new StyleColor(colour);
        }

        private static Color Parsed(string colour) => ColorUtility.TryParseHtmlString(colour, out var parsed) ? parsed : Color.white;

        private static void OnPress(VisualElement element, Action press)
            => element.AddManipulator(new Clickable(AdminItemsUi.Do(press)).Cast<IManipulator>());
    }
}
