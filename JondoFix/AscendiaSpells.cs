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
        private static readonly Color Dark = new Color(0.08f, 0.09f, 0.14f, 1f), Good = new Color(0.6f, 0.95f, 0.6f), Off = new Color(0.55f, 0.56f, 0.65f),
                                      Chosen = new Color(0.42f, 0.33f, 0.14f, 1f);

        /// <summary>How wide the right half is, beside its scroll bar.</summary>
        private const float AboutWidth = 650f;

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
            Ground(window.Body, "spells");
            if (_spells == null)
            {
                if (window.Body.childCount == 0 || _spellsSaid.Length > 0)
                {
                    window.Body.Clear();
                    Write(window.Body, _spellsSaid.Length > 0 ? _spellsSaid : "One moment...", 20f, Faint);
                }
                return;
            }
            string now = string.Join("|", AscendiaArt.Version, AskedFor("spells"), _spell, _slot, _confirm, _spellsSaid, _spellsText);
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
            var well = new VisualElement();
            well.style.width = new StyleLength(338f);
            well.style.flexShrink = new StyleFloat(0f);
            well.style.marginRight = new StyleLength(16f);
            well.style.paddingLeft = well.style.paddingTop = well.style.paddingBottom = new StyleLength(9f);
            well.style.paddingRight = new StyleLength(5f);
            AscendiaArt.Back(well, "panel", Dark);
            halves.Add(well);
            _spellList = new ScrollView(ScrollViewMode.Vertical);
            _spellList.style.flexGrow = new StyleFloat(1f);
            _spellList.style.flexBasis = new StyleLength(0f);
            well.Add(_spellList);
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
                    line.style.marginRight = new StyleLength(4f);
                    line.Add(Framed(spell.GetProperty("icon").GetInt32(), 38f));
                    string called = spell.GetProperty("name").GetString();
                    var name = Write(line, called, called.Length > 19 ? 15f : 17f, Color.white);
                    name.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
                    name.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
                    name.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
                    name.style.flexGrow = name.style.flexShrink = new StyleFloat(1f);
                    name.style.flexBasis = new StyleLength(0f);
                    name.style.marginLeft = new StyleLength(8f);
                    name.pickingMode = PickingMode.Ignore;
                    var marks = new List<VisualElement>();
                    for (int i = 0; i < spell.GetProperty("slots").GetArrayLength(); i++)
                    {
                        var mark = new VisualElement();
                        mark.pickingMode = PickingMode.Ignore;
                        mark.style.width = mark.style.height = new StyleLength(22f);
                        mark.style.marginRight = new StyleLength(2f);
                        mark.style.flexShrink = new StyleFloat(0f);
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
                if (id == _spell) Light(SpellRows[id].Line, "row_current", Chosen, "row_current", Chosen);
                else Light(SpellRows[id].Line, "row", Tile, "row_hover", TileLit);
                // Dark while the tutorial's gift waits for another one.
                SpellRows[id].Line.style.opacity = new StyleFloat(!spell.TryGetProperty("fits", out var fits) || fits.GetBoolean() ? 1f : 0.35f);
                int i = 0;
                foreach (var slot in spell.GetProperty("slots").EnumerateArray()) Socket(SpellRows[id].Marks[i++], slot.GetString());
            }
        }

        /// <summary>A slot as a gem: a lock for a closed one, a plus for an empty one, or what is in it by its rarity.</summary>
        private static void Socket(VisualElement mark, string holds)
            => AscendiaArt.Back(mark, holds.Length == 0 ? "socket_closed" : holds == "-" ? "socket_open" : "socket_" + holds, holds.Length == 0 ? Dark : holds == "-" ? TileLit : Gold);

        private static VisualElement Socket(VisualElement into, string holds, float size)
        {
            var mark = Picture(into, size);
            Socket(mark, holds);
            return mark;
        }

        private static VisualElement Picture(VisualElement into, float size)
        {
            var picture = new VisualElement();
            picture.pickingMode = PickingMode.Ignore;
            picture.style.width = picture.style.height = new StyleLength(size);
            picture.style.flexShrink = new StyleFloat(0f);
            into.Add(picture);
            return picture;
        }

        /// <summary>A spell's picture in its gold frame.</summary>
        private static VisualElement Framed(int icon, float size)
        {
            var place = new VisualElement();
            place.pickingMode = PickingMode.Ignore;
            place.style.width = place.style.height = new StyleLength(size);
            place.style.flexShrink = new StyleFloat(0f);
            var spell = MonsterGroupTooltip.SpellIcon(icon, size * 0.84f);
            spell.style.position = new StyleEnum<Position>(Position.Absolute);
            spell.style.left = spell.style.top = new StyleLength(size * 0.08f);
            place.Add(spell);
            var frame = Picture(place, size);
            frame.style.position = new StyleEnum<Position>(Position.Absolute);
            frame.style.left = frame.style.top = new StyleLength(0f);
            AscendiaArt.Back(frame, "frame", Color.clear);
            return place;
        }

        /// <summary>
        /// A text of as many lines as it needs in a width, each written apart: where to cut it is worked out here, with
        /// letters taken a little wider than they are.
        /// </summary>
        private static VisualElement Words(VisualElement into, string text, float size, Color colour, float width, bool bold = false)
        {
            var block = new VisualElement();
            block.pickingMode = PickingMode.Ignore;
            block.style.flexShrink = new StyleFloat(0f);
            block.style.width = new StyleLength(width);
            foreach (string words in Broken(text, size, width, bold)) Line(block, words, size, colour, bold);
            into.Add(block);
            return block;
        }

        /// <summary>
        /// One line of text, as high as its letters. The client gives a text the height of its own small ones, whatever its
        /// style says, and a larger one was drawn over the lines around it: so the height is that of what holds the text.
        /// </summary>
        internal static VisualElement Line(VisualElement into, string text, float size, Color colour, bool bold = false)
        {
            var line = new VisualElement();
            line.pickingMode = PickingMode.Ignore;
            line.style.flexShrink = new StyleFloat(0f);
            line.style.height = new StyleLength(LineOf(size));
            line.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            into.Add(line);
            var label = Write(line, text, size, colour, bold);
            label.pickingMode = PickingMode.Ignore;
            label.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            label.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleLeft);
            return line;
        }

        private static float LineOf(float size) => Mathf.Ceil(size * 1.32f);

        private static int Lines(string text, float size, float width, bool bold) => Broken(text, size, width, bold).Count;

        /// <summary>A text cut where it has to go on to the next line.</summary>
        private static List<string> Broken(string text, float size, float width, bool bold)
        {
            float letter = size * (bold ? 0.62f : 0.57f), at = 0f;
            var lines = new List<string> { "" };
            foreach (string word in text.Split(' '))
            {
                float length = word.Length * letter;
                if (at > 0f && at + letter + length > width)
                {
                    lines.Add(word);
                    at = length;
                    continue;
                }
                lines[lines.Count - 1] += (at > 0f ? " " : "") + word;
                at += (at > 0f ? letter : 0f) + length;
            }
            return lines;
        }

        /// <summary>A cost: each shard's picture and how many, in the rarity's colour, or all grey when there are too few.</summary>
        private static void Price(VisualElement into, JsonElement price, JsonElement shards, bool can)
        {
            // The server sends no price for what a gift pays.
            if (price.GetArrayLength() == 0) Write(into, "Free", 15f, Gold, true).pickingMode = PickingMode.Ignore;
            foreach (var part in price.EnumerateArray())
            {
                string id = part.GetProperty("id").GetString();
                var picture = Picture(into, 24f);
                picture.style.marginRight = new StyleLength(4f);
                AscendiaArt.Back(picture, "shard_" + id, Color.clear);
                string colour = shards.EnumerateArray().First(s => s.GetProperty("id").GetString() == id).GetProperty("colour").GetString();
                var count = Write(into, Number(part.GetProperty("count").GetInt32()), 15f, can ? Parsed(colour) : Off, true);
                count.pickingMode = PickingMode.Ignore;
                count.style.marginRight = new StyleLength(10f);
            }
        }

        private static string Number(int count) => count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);

        private static void Divider(VisualElement into)
        {
            var line = new VisualElement();
            line.style.height = new StyleLength(12f);
            line.style.flexShrink = new StyleFloat(0f);
            line.style.marginTop = line.style.marginBottom = new StyleLength(8f);
            AscendiaArt.Back(line, "divider", Color.clear);
            into.Add(line);
        }

        /// <summary>A sunken panel.</summary>
        private static VisualElement Well(VisualElement into)
        {
            var well = new VisualElement();
            well.style.flexShrink = new StyleFloat(0f);
            well.style.marginTop = new StyleLength(8f);
            well.style.paddingLeft = well.style.paddingRight = well.style.paddingTop = well.style.paddingBottom = new StyleLength(8f);
            AscendiaArt.Back(well, "panel", Dark);
            into.Add(well);
            return well;
        }

        private static void DrawSpell(VisualElement into, JsonElement all, JsonElement spell)
        {
            bool fighting = all.GetProperty("fighting").GetBoolean();
            var shards = all.GetProperty("shards");
            var head = AdminItemsUi.Row();
            head.style.alignItems = new StyleEnum<Align>(Align.Center);
            head.style.flexShrink = new StyleFloat(0f);
            head.style.height = new StyleLength(76f);
            into.Add(head);
            head.Add(Framed(spell.GetProperty("icon").GetInt32(), 64f));
            var title = new VisualElement();
            title.style.marginLeft = new StyleLength(14f);
            head.Add(title);
            Words(title, spell.GetProperty("name").GetString(), 26f, Color.white, AboutWidth - 80f, true);
            string unfit = all.TryGetProperty("note", out var told) ? told.GetString() ?? "" : "";
            string note = fighting ? "Nothing can be changed during a fight." : unfit.Length > 0 ? unfit : _spellsSaid;
            Words(title, note.Length > 0 ? note : "What you unlock stays yours.", 15f, fighting || unfit.Length > 0 ? Gold : note.Length > 0 ? Good : Faint, AboutWidth - 80f);
            Divider(into);

            // ─── The slots ───
            var slots = AdminItemsUi.Row();
            slots.style.alignItems = new StyleEnum<Align>(Align.Stretch);
            slots.style.flexShrink = new StyleFloat(0f);
            into.Add(slots);
            int count = spell.GetProperty("slots").GetArrayLength(), nth = 0;
            float cardWidth = (AboutWidth - 8f * (count - 1)) / count, inside = cardWidth - 24f;
            foreach (var slot in spell.GetProperty("slots").EnumerateArray())
            {
                int number = ++nth;
                bool open = slot.GetProperty("open").GetBoolean(), chosen = open && _slot == number, can = slot.GetProperty("can").GetBoolean();
                var worn = slot.GetProperty("worn");
                bool taken = worn.ValueKind == JsonValueKind.Object;
                var card = new VisualElement();
                card.style.width = new StyleLength(cardWidth);
                card.style.height = new StyleLength(150f);
                card.style.flexShrink = new StyleFloat(0f);
                card.style.marginRight = new StyleLength(nth < count ? 8f : 0f);
                card.style.paddingLeft = card.style.paddingRight = new StyleLength(12f);
                card.style.paddingTop = card.style.paddingBottom = new StyleLength(9f);
                Round(card, 6f);
                if (!open) AscendiaArt.Back(card, "slot_closed", Dark);
                else Light(card, chosen ? "slot_chosen" : "slot", chosen ? Chosen : Tile, "slot_chosen", TileLit);
                slots.Add(card);

                var top = AdminItemsUi.Row();
                top.style.height = new StyleLength(66f);
                top.style.alignItems = new StyleEnum<Align>(Align.Center);
                top.pickingMode = PickingMode.Ignore;
                card.Add(top);
                Socket(top, !open ? "" : taken ? worn.GetProperty("rarity").GetString() : "-", 56f);
                var said = new VisualElement();
                said.pickingMode = PickingMode.Ignore;
                said.style.marginLeft = new StyleLength(10f);
                top.Add(said);
                Words(said, $"Slot {number}", 14f, Faint, inside - 66f);
                Words(said, taken ? worn.GetProperty("name").GetString() : open ? "Empty" : "Closed", 16f,
                    taken ? Parsed(worn.GetProperty("colour").GetString()) : open ? Color.white : Faint, inside - 66f, true);

                var middle = AdminItemsUi.Row();
                middle.style.height = new StyleLength(28f);
                middle.style.alignItems = new StyleEnum<Align>(Align.Center);
                middle.pickingMode = PickingMode.Ignore;
                card.Add(middle);
                if (chosen) Write(middle, "The next one goes here", 14f, Gold).pickingMode = PickingMode.Ignore;
                else if (!open) Price(middle, slot.GetProperty("price"), shards, can || !slot.GetProperty("next").GetBoolean());

                VisualElement button = null;
                if (taken) button = Press("Take out", !fighting, () => AskSpells("remove", slot: number));
                else if (slot.GetProperty("next").GetBoolean()) button = Spend("slot", "Open", !fighting && can, () => AskSpells("slot"));
                if (button != null)
                {
                    button.style.marginRight = new StyleLength(0f);
                    button.style.marginTop = new StyleLength(4f);
                    card.Add(button);
                    // The tutorial's first thing to press here.
                    if (!taken && can && number == 1 && AskedFor("spells")) Ring(button, 0f);
                }
                if (open) OnPress(card, () =>
                {
                    _slot = _slot == number ? 0 : number;
                    DrawSpells();
                });
            }

            var held = Well(into);
            held.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            held.style.alignItems = new StyleEnum<Align>(Align.Center);
            held.style.height = new StyleLength(42f);
            held.style.paddingLeft = new StyleLength(14f);
            Write(held, "Your shards", 15f, Faint).style.marginRight = new StyleLength(8f);
            foreach (var shard in shards.EnumerateArray())
            {
                var picture = Picture(held, 28f);
                picture.style.marginLeft = new StyleLength(10f);
                picture.style.marginRight = new StyleLength(6f);
                AscendiaArt.Back(picture, "shard_" + shard.GetProperty("id").GetString(), Color.clear);
                Write(held, Number(shard.GetProperty("held").GetInt32()), 16f, Parsed(shard.GetProperty("colour").GetString()), true);
            }

            // ─── The figures ───
            // While the tutorial asks for an enhancement they come first, so that nobody has to look for them.
            var figures = new VisualElement();
            figures.style.flexShrink = new StyleFloat(0f);
            if (!AskedFor("spells")) into.Add(figures);
            var table = Well(figures);
            Figures(table, "", "Base", "Now", false, true);
            int line = 0;
            foreach (var figure in spell.GetProperty("figures").EnumerateArray())
                Figures(table, figure.GetProperty("name").GetString(), figure.GetProperty("plain").GetString(), figure.GetProperty("now").GetString(), line++ % 2 == 0, false);
            Divider(figures);

            // ─── The enhancements ───
            Words(into, "Enhancements", 20f, Color.white, AboutWidth, true);
            Words(into, _slot > 0 ? $"The next one you put in goes in slot {_slot}." : "Click an open slot to choose where the next one goes.", 14f, Faint, AboutWidth);
            foreach (var one in spell.GetProperty("enhancements").EnumerateArray().OrderBy(e => e.GetProperty("refusal").GetString().Length > 0))
            {
                string id = one.GetProperty("id").GetString(), refusal = one.GetProperty("refusal").GetString();
                bool fits = refusal.Length == 0, unlocked = one.GetProperty("unlocked").GetBoolean(), can = one.GetProperty("can").GetBoolean();
                int slot = one.GetProperty("slot").GetInt32();
                // What stands on its right: a price and a button, one of them, or nothing.
                float width = AboutWidth - 66f - (!fits && !unlocked ? 0f : fits && !unlocked ? 200f : 110f);
                string about = fits ? one.GetProperty("about").GetString() : refusal;
                var row = Box(into, 36f + Lines(about, 14f, width, false) * LineOf(14f));
                row.style.marginTop = new StyleLength(5f);
                AscendiaArt.Back(row, fits ? "row" : "row_off", fits ? Tile : Dark);
                Socket(row, fits ? one.GetProperty("rarity").GetString() : "", 34f);
                var words = new VisualElement();
                words.style.flexGrow = new StyleFloat(1f);
                words.style.marginLeft = new StyleLength(10f);
                row.Add(words);
                Words(words, one.GetProperty("name").GetString(), 17f, fits ? Parsed(one.GetProperty("colour").GetString()) : Off, width, true);
                Words(words, about, 14f, fits ? Faint : Off, width);
                if (slot > 0) Write(row, $"In slot {slot}", 16f, Good, true).style.marginRight = new StyleLength(14f);
                else if (unlocked && fits) {
                    var put = Press("Put in", !fighting, () => AskSpells("equip", id, _slot));
                    if (AskedFor("spells")) Ring(put, 0f);
                    row.Add(put);
                }
                else if (unlocked) Write(row, "Unlocked", 16f, Off).style.marginRight = new StyleLength(14f);
                else if (fits)
                {
                    Price(row, one.GetProperty("price"), shards, can);
                    var unlock = Spend("unlock " + id, "Unlock", can && !fighting, () => AskSpells("unlock", id));
                    if (can && AskedFor("spells") && one.TryGetProperty("gift", out var gift) && gift.GetBoolean()) Ring(unlock, 0f);
                    row.Add(unlock);
                }
            }
            if (AskedFor("spells")) into.Add(figures);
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

        /// <summary>A line of the figures: what it is, the spell's own, and what the slots make of it.</summary>
        private static void Figures(VisualElement into, string name, string plain, string now, bool shaded, bool heading)
        {
            float size = heading ? 14f : 16f, first = 160f, width = (AboutWidth - 36f - first) / 2f;
            var line = AdminItemsUi.Row();
            line.style.flexShrink = new StyleFloat(0f);
            line.style.alignItems = new StyleEnum<Align>(Align.Center);
            line.style.paddingLeft = new StyleLength(10f);
            line.style.height = new StyleLength(4f + LineOf(size) * Math.Max(Lines(plain, size, width - 10f, false), Lines(now, size, width - 10f, plain != now)));
            if (shaded) line.style.backgroundColor = new StyleColor(new Color(0.59f, 0.65f, 1f, 0.07f));
            Round(line, 3f);
            into.Add(line);
            Words(line, name, size, Faint, first);
            Words(line, plain, size, heading ? Gold : Color.white, width - 10f).style.marginRight = new StyleLength(10f);
            Words(line, now, size, heading ? Gold : plain == now ? Color.white : Good, width - 10f, plain != now && !heading);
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

        private static Color Parsed(string colour) => ColorUtility.TryParseHtmlString(colour, out var parsed) ? parsed : Color.white;

        private static void OnPress(VisualElement element, Action press)
            => element.AddManipulator(new Clickable(AdminItemsUi.Do(press)).Cast<IManipulator>());
    }
}
