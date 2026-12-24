using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The tutorial island's guide: a small box with the quest's chapter and objective, a marker over whoever is waiting for
    /// the player (AscendiaCharacters), the menu's button lit up when it is needed, the forge, and the last screen with its
    /// "Begin Your Adventure". In the first fight the box says how to fight.
    /// </summary>
    /// <remarks>The server says all of it, with the buttons' <c>ascendia/hud</c>; without a lesson there is nothing.</remarks>
    internal static partial class AscendiaHud
    {
        private const float GuideWidth = 340f, GuideLeft = 20f, GuideTop = 150f, SkipFor = 10f;

        private sealed class Guide
        {
            /// <summary>All of it as it was written, to know when it changed.</summary>
            public string Text = "";
            public string Quest = "", Title = "", Goal = "", Highlight = "";
            public int Chapter, Forge;
            public long Target;
            public bool Finished, Skip;
            public List<(string Text, bool Done)> Steps = new List<(string, bool)>();
            public List<string> Tips = new List<string>(), Done = new List<string>();
            public Recipe Recipe;
        }

        private sealed class Recipe
        {
            public int Makes;
            public string Name = "";
            public List<(int Item, string Name, int Have, int Need)> Needs = new List<(int, string, int, int)>();
        }

        private static VisualElement _guide;
        private static string _guideShown = "", _forgeShown = "";
        /// <summary>Whether the last screen has opened by itself, which it does once.</summary>
        private static bool _ended;
        /// <summary>The last time Dorrin asked for the forge that was answered.</summary>
        private static int _forgeSeen;
        private static float _skipAskedAt = -SkipFor;
        private static readonly Dictionary<string, VisualElement> Glows = new Dictionary<string, VisualElement>();
        private static readonly AscendiaWindow Ending = new AscendiaWindow("JondoAscendiaEnding", "Tutorial Complete", 560f, 600f);
        private static readonly AscendiaWindow Forge = new AscendiaWindow("JondoAscendiaForge", "Dorrin's Forge", 460f, 560f);

        private static Guide GuideOf(JsonElement root)
        {
            if (!root.TryGetProperty("tutorial", out var said) || said.ValueKind != JsonValueKind.Object) return null;
            List<string> All(string name) => said.GetProperty(name).EnumerateArray().Select(one => one.GetString()).ToList();
            var recipe = said.GetProperty("recipe");
            return new Guide
            {
                Text = said.GetRawText(),
                Quest = said.GetProperty("quest").GetString(),
                Title = said.GetProperty("title").GetString(),
                Goal = said.GetProperty("goal").GetString(),
                Chapter = said.GetProperty("chapter").GetInt32(),
                Target = said.GetProperty("target").GetInt64(),
                Highlight = said.GetProperty("highlight").GetString(),
                Forge = said.GetProperty("forge").GetInt32(),
                Finished = said.GetProperty("finished").GetBoolean(),
                Skip = said.GetProperty("skip").GetBoolean(),
                Steps = said.GetProperty("steps").EnumerateArray().Select(s => (s.GetProperty("text").GetString(), s.GetProperty("done").GetBoolean())).ToList(),
                Tips = All("tips"),
                Done = All("done"),
                Recipe = recipe.ValueKind != JsonValueKind.Object ? null : new Recipe
                {
                    Makes = recipe.GetProperty("makes").GetInt32(),
                    Name = recipe.GetProperty("name").GetString(),
                    Needs = recipe.GetProperty("needs").EnumerateArray().Select(n => (n.GetProperty("item").GetInt32(), n.GetProperty("name").GetString(),
                        n.GetProperty("have").GetInt32(), n.GetProperty("need").GetInt32())).ToList(),
                },
            };
        }

        /// <summary>With each look at the menu: the box is on its layer, and goes with it.</summary>
        private static void TickGuide(bool shown)
        {
            var guide = shown ? _state?.Guide : null;
            AscendiaCharacters.Marked = guide?.Target ?? 0;
            if (guide == null || !guide.Finished)
            {
                _ended = false;
                if (Ending.IsOpen) Ending.Close();
            }
            if (guide == null)
            {
                if (Forge.IsOpen) Forge.Close();
                _guide?.RemoveFromHierarchy();
                _guide = null;
                return;
            }
            if (guide.Finished && !_ended) _ended = OpenEnding(guide);
            if (guide.Forge < _forgeSeen) _forgeSeen = guide.Forge;
            if (guide.Forge > _forgeSeen && (guide.Recipe == null || OpenForge())) _forgeSeen = guide.Forge;

            var layer = Layer();
            bool asking = guide.Skip && Time.realtimeSinceStartup - _skipAskedAt < SkipFor;
            string now = $"{AscendiaArt.Version}|{asking}|{guide.Text}";
            if (_guide != null && _guide.panel != null && _guide.hierarchy.parent == layer && now == _guideShown) return;
            _guide?.RemoveFromHierarchy();
            _guideShown = now;
            _guide = new VisualElement();
            _guide.name = "JondoAscendiaGuide";
            _guide.style.position = new StyleEnum<Position>(Position.Absolute);
            _guide.style.left = new StyleLength(GuideLeft);
            _guide.style.top = new StyleLength(GuideTop);
            _guide.style.width = new StyleLength(GuideWidth);
            _guide.style.paddingLeft = _guide.style.paddingRight = new StyleLength(16f);
            _guide.style.paddingTop = _guide.style.paddingBottom = new StyleLength(12f);
            Round(_guide, 6f);
            AscendiaArt.Back(_guide, "panel", new Color(Dark.r, Dark.g, Dark.b, 0.9f));
            const float inside = GuideWidth - 32f;
            Lines(_guide, guide.Quest, 20f, Gold, inside, true);
            Lines(_guide, $"Chapter {guide.Chapter}: {guide.Title}", 14f, Faint, inside);
            Lines(_guide, guide.Goal, 17f, Color.white, inside, true, 6f);
            foreach (var (text, done) in guide.Steps) Lines(_guide, done ? $"Done: {text}" : $"- {text}", 15f, done ? Good : Faint, inside, false, 4f);
            foreach (string tip in guide.Tips) Lines(_guide, $"- {tip}", 15f, Faint, inside, false, 4f);

            bool pressed = false;
            void Button(string text, Action press)
            {
                pressed = true;
                var button = Press(text, true, press);
                button.style.marginTop = new StyleLength(8f);
                button.style.marginRight = new StyleLength(0f);
                _guide.Add(button);
            }
            if (guide.Finished) Button("Begin Your Adventure", Enter);
            if (guide.Recipe != null) Button("Open the forge", () => OpenForge());
            if (guide.Skip && !asking) Button("Skip tutorial", () => _skipAskedAt = Time.realtimeSinceStartup);
            if (asking)
            {
                Lines(_guide, "Skip it? You go straight to Astrub, without the rest of the lessons and their rewards.", 15f, Gold, inside, false, 8f);
                Button("Yes, skip the tutorial", () =>
                {
                    _skipAskedAt = -SkipFor;
                    if (!_choosing) Ask("ascendia/skip", "skip");
                });
                Button("No, keep playing", () => _skipAskedAt = -SkipFor);
            }
            if (pressed) AdminItemsUi.KeepEvents(_guide);
            // Without a button it lets the mouse through to the map.
            else
            {
                _guide.pickingMode = PickingMode.Ignore;
                for (int i = 0; i < _guide.hierarchy.childCount; i++) _guide.hierarchy[i].pickingMode = PickingMode.Ignore;
            }
            layer.hierarchy.Add(_guide);
        }

        /// <summary>
        /// A text of the box, each of its lines written apart. In the box a text that wraps was given one line's height,
        /// whatever its style said, and the next was drawn over it.
        /// </summary>
        private static void Lines(VisualElement into, string text, float size, Color colour, float width, bool bold = false, float above = 0f)
        {
            foreach (string words in Broken(text, size, width, bold))
            {
                var line = new VisualElement();
                line.pickingMode = PickingMode.Ignore;
                line.style.flexShrink = new StyleFloat(0f);
                line.style.height = new StyleLength(LineOf(size));
                line.style.marginTop = new StyleLength(above);
                above = 0f;
                into.Add(line);
                var label = Write(line, words, size, colour, bold);
                label.pickingMode = PickingMode.Ignore;
                label.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            }
        }

        // ─── What to press ──────────────────────────────────────────────────────────────

        /// <summary>Whether the tutorial is asking for one of the menu's windows.</summary>
        private static bool AskedFor(string button) => _state?.Guide?.Highlight == button;

        /// <summary>A gold ring that comes and goes round a button of the menu, while the tutorial asks for it and its window is closed.</summary>
        private static void Glow(string button, bool closed)
        {
            bool on = closed && AskedFor(button);
            if (!Glows.TryGetValue(button, out var ring))
            {
                if (!on) return;
                Glows[button] = ring = Ring(Tiles[button], 0f);
            }
            ring.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            if (!on) return;
            float strong = 0.65f + 0.35f * Mathf.Sin(Time.realtimeSinceStartup * 5f);
            ring.style.opacity = new StyleFloat(strong);
        }

        private static VisualElement _dim, _call;

        /// <summary>
        /// While the tutorial asks for one of the menu's buttons and its window is closed: everything else on the screen goes
        /// grey, but for the quest's box, and words beside the button say to click it. The mouse goes through all of it.
        /// </summary>
        private static void Spotlight(bool shown)
        {
            string button = shown ? _state?.Guide?.Highlight : null;
            // Not over a talk that is still on the screen, nor over a window of ours.
            bool on = !string.IsNullOrEmpty(button) && Windows.TryGetValue(button, out var opens) && !opens.IsOpen && !Ending.IsOpen && !Forge.IsOpen
                      && _bar?.panel != null && Tiles.ContainsKey(button);
            foreach (var pair in Tiles) pair.Value.style.opacity = new StyleFloat(on && pair.Key != button ? 0.3f : 1f);
            if (!on)
            {
                _dim?.RemoveFromHierarchy();
                _call?.RemoveFromHierarchy();
                _dim = _call = null;
                return;
            }
            var layer = _bar.hierarchy.parent;
            if (_dim == null || _dim.panel == null || _dim.hierarchy.parent != layer || _call.name != "JondoAscendiaCall_" + button)
            {
                _dim?.RemoveFromHierarchy();
                _call?.RemoveFromHierarchy();
                _dim = new VisualElement();
                _dim.name = "JondoAscendiaDim";
                _dim.pickingMode = PickingMode.Ignore;
                _dim.style.position = new StyleEnum<Position>(Position.Absolute);
                _dim.style.left = _dim.style.right = _dim.style.top = _dim.style.bottom = new StyleLength(0f);
                _dim.style.backgroundColor = new StyleColor(new Color(0.09f, 0.09f, 0.11f, 0.8f));
                layer.hierarchy.Add(_dim);

                _call = new VisualElement();
                _call.name = "JondoAscendiaCall_" + button;
                _call.pickingMode = PickingMode.Ignore;
                _call.style.position = new StyleEnum<Position>(Position.Absolute);
                _call.style.height = new StyleLength(CallHeight);
                _call.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                _call.style.paddingLeft = _call.style.paddingRight = new StyleLength(18f);
                Round(_call, 6f);
                _call.style.backgroundColor = new StyleColor(Gold);
                Centred(_call, $"Click here: {Windows[button].Title}", 20f, Dark, true);
                layer.hierarchy.Add(_call);
            }
            // Under the menu's box and the quest's, and over all the rest. It is the grey that moves: taking the button away and
            // back would lose a click on it.
            int First() => _guide?.hierarchy.parent == layer ? Math.Min(layer.hierarchy.IndexOf(_bar), layer.hierarchy.IndexOf(_guide)) : layer.hierarchy.IndexOf(_bar);
            if (layer.hierarchy.IndexOf(_dim) > First())
            {
                _dim.RemoveFromHierarchy();
                layer.hierarchy.Insert(First(), _dim);
            }

            // Beside the button, on the side of the screen that has room, and coming and going towards it.
            var tile = Tiles[button].worldBound;
            Vector2 from = layer.WorldToLocal(new Vector2(tile.xMin, tile.center.y)), to = layer.WorldToLocal(new Vector2(tile.xMax, tile.center.y));
            float away = 18f + 8f * Mathf.Sin(Time.realtimeSinceStartup * 5f);
            bool leftwards = from.x > layer.layout.width / 2f;
            _call.style.left = leftwards ? new StyleLength(StyleKeyword.Auto) : new StyleLength(to.x + away);
            _call.style.right = leftwards ? new StyleLength(layer.layout.width - from.x + away) : new StyleLength(StyleKeyword.Auto);
            _call.style.top = new StyleLength(from.y - CallHeight / 2f);
        }

        private const float CallHeight = 44f;

        private static VisualElement Ring(VisualElement on, float inset)
        {
            var ring = new VisualElement();
            ring.pickingMode = PickingMode.Ignore;
            ring.style.position = new StyleEnum<Position>(Position.Absolute);
            ring.style.left = ring.style.right = ring.style.top = ring.style.bottom = new StyleLength(inset);
            ring.style.borderLeftWidth = ring.style.borderRightWidth = ring.style.borderTopWidth = ring.style.borderBottomWidth = new StyleFloat(3f);
            ring.style.borderLeftColor = ring.style.borderRightColor = ring.style.borderTopColor = ring.style.borderBottomColor = new StyleColor(Gold);
            ring.style.backgroundColor = new StyleColor(new Color(Gold.r, Gold.g, Gold.b, 0.18f));
            Round(ring, 4f);
            on.Add(ring);
            return ring;
        }

        // ─── The forge ──────────────────────────────────────────────────────────────────

        private static bool OpenForge()
        {
            if (Forge.IsOpen) return true;
            if (_state?.Guide?.Recipe == null || !Forge.Open()) return false;
            _forgeShown = "";
            _state.Said = "";
            DrawForge();
            return true;
        }

        /// <summary>The recipe with what the player has of it, and once it is made, what to do with it.</summary>
        private static void DrawForge()
        {
            if (!Forge.IsOpen || _state?.Guide == null) return;
            var recipe = _state.Guide.Recipe;
            string said = SaidIn("forge"), now = $"{AscendiaArt.Version}|{said}|{(recipe == null ? "" : _state.Guide.Text)}";
            if (now == _forgeShown) return;
            _forgeShown = now;
            var into = Forge.Body;
            into.Clear();
            Ground(into, "forge");
            var middle = new VisualElement();
            middle.style.alignItems = new StyleEnum<Align>(Align.Center);
            middle.style.flexShrink = new StyleFloat(0f);
            into.Add(middle);
            AscendiaArt.Back(Picture(middle, 110f), "spark_dofus", Color.clear);
            if (recipe == null)
            {
                Centred(into, said, 20f, Good, true);
                Centred(into, "Now open your inventory and put it on.", 16f, Color.white);
                var close = Press("Close", true, Forge.Close);
                close.style.marginTop = new StyleLength(14f);
                close.style.marginRight = new StyleLength(0f);
                into.Add(close);
                return;
            }
            Centred(middle, recipe.Name, 24f, Gold, true);
            Divider(into);
            bool all = true;
            foreach (var (item, name, have, need) in recipe.Needs)
            {
                all &= have >= need;
                var line = Box(into, 48f);
                line.style.marginBottom = new StyleLength(6f);
                AscendiaArt.Back(line, "row", Tile);
                AscendiaArt.Back(Picture(line, 38f), AscendiaItems.PictureOf(item) ?? "", Color.clear);
                var called = Write(line, name, 17f, Color.white);
                called.style.marginLeft = new StyleLength(10f);
                called.style.flexGrow = new StyleFloat(1f);
                Write(line, $"{have} / {need}", 17f, have >= need ? Good : Gold, true).style.marginRight = new StyleLength(12f);
            }
            Centred(into, said, 15f, Gold);
            var craft = Press("Craft", all, () =>
            {
                if (!_choosing) Ask("ascendia/craft", "forge");
            });
            craft.style.marginRight = new StyleLength(0f);
            if (all) Ring(craft, 0f);
            into.Add(craft);
        }

        // ─── The end ────────────────────────────────────────────────────────────────────

        private static bool OpenEnding(Guide guide)
        {
            if (!Ending.Open()) return false;
            var into = Ending.Body;
            Ground(into, "ending");
            var middle = new VisualElement();
            middle.style.alignItems = new StyleEnum<Align>(Align.Center);
            middle.style.flexShrink = new StyleFloat(0f);
            into.Add(middle);
            AscendiaArt.Back(Picture(middle, 120f), "spark_dofus", Color.clear);
            Centred(middle, "TUTORIAL COMPLETE", 26f, Gold, true);
            Centred(middle, guide.Quest, 22f, Color.white, true);
            Centred(middle, "Your journey has only just begun.", 17f, Faint);
            Divider(into);
            foreach (string done in guide.Done) Centred(into, done, 17f, Good);
            Divider(into);
            var button = Press("Begin Your Adventure", true, Enter);
            button.style.marginTop = new StyleLength(10f);
            button.style.marginRight = new StyleLength(0f);
            button.style.alignSelf = new StyleEnum<Align>(Align.Center);
            into.Add(button);
            return true;
        }

        private static void Enter()
        {
            if (_choosing) return;
            Ask("ascendia/enter", "ending");
            Ending.Close();
        }
    }
}
