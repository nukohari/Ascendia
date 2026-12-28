using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// Ascendia's buttons, in a box attached to the game's menu bar, each with its window: the world difficulty, the
    /// character's Ascension, its spells' (AscendiaSpells.cs) and the dungeons (AscendiaDungeons.cs). With them, the tutorial's guide (AscendiaGuide.cs).
    /// </summary>
    /// <remarks>
    /// The server decides and words everything (<c>ascendia/hud</c>, <c>ascendia/difficulty</c>); this asks as the
    /// session's own account, draws the answer and sends the choice. The box is one more piece of the client's own menu, in its colours and with tiles of its size: it goes where the player puts the
    /// menu, upright or lying, and is there while it is. The pictures are files that can be replaced: see AscendiaArt.
    /// </remarks>
    internal static partial class AscendiaHud
    {
        /// <summary>How much larger than its grid of buttons the menu's own frame can be, with its handle.</summary>
        private const float FrameMargin = 60f;
        /// <summary>The menu's colours: its frame and its tiles, as they are on the screen.</summary>
        private static readonly Color Frame = new Color(0.243f, 0.251f, 0.329f, 1f), Tile = new Color(0.302f, 0.314f, 0.463f, 1f), TileLit = new Color(0.40f, 0.42f, 0.60f, 1f), TileUnder = new Color(0.47f, 0.49f, 0.70f, 1f);
        private static readonly Color Gold = new Color(0.94f, 0.72f, 0.24f), Sapphire = new Color(0.27f, 0.51f, 0.94f), Faint = new Color(0.78f, 0.79f, 0.88f);
        private const float Again = 2f, WhenOff = 60f;
        private static readonly string[] Buttons = { "difficulty", "ascension", "spells", Dungeons, Home, Screens };
        /// <summary>The one without a window: it takes the character to the island.</summary>
        private const string Home = "home";
        /// <summary>The one whose window is Windows' own: the game's panels on another screen (AscendiaCapsule.cs).</summary>
        private const string Screens = "screens";

        private sealed class State
        {
            public string Said = "", Difficulty = "", Leaders = "", Ascension = "";
            public bool Fighting, AscensionOn, SpellsOn, DungeonsOn;
            public int Level = -1;
            public float Progress;
            public Guide Guide;
            public long Gained, Needed;
            public List<(string Id, string Name, double Life, double Damage, double Experience)> Difficulties = new List<(string, string, double, double, double)>();
        }

        private static readonly ConcurrentQueue<Action> ToUnity = new ConcurrentQueue<Action>();
        private static readonly Dictionary<string, VisualElement> Tiles = new Dictionary<string, VisualElement>();
        private static readonly Dictionary<string, VisualElement> Icons = new Dictionary<string, VisualElement>();
        /// <summary>Under each icon, the same picture in black, a little lower: the shadow the game's own icons have.</summary>
        private static readonly Dictionary<string, VisualElement[]> Shadows = new Dictionary<string, VisualElement[]>();
        private static readonly (float Lower, float Dark)[] ShadowLayers = { (3f, 0.28f), (1.5f, 0.45f) };
        private static VisualElement _menu, _bar;
        private static State _state;
        private static readonly Dictionary<string, AscendiaWindow> Windows = new Dictionary<string, AscendiaWindow>
        {
            ["difficulty"] = new AscendiaWindow("JondoAscendiaDifficulty", "World difficulty", 976f, 730f),
            ["ascension"] = new AscendiaWindow("JondoAscendiaAscension", "Ascension", 520f, 494f),
            ["spells"] = new AscendiaWindow("JondoAscendiaSpells", "Spell Ascension", 1080f, 820f),
            [Dungeons] = new AscendiaWindow("JondoAscendiaDungeons", "Dungeons", 780f, 760f),
        };
        /// <summary>What each window shows, to draw it again only when that changes.</summary>
        private static readonly Dictionary<string, string> Drawn = new Dictionary<string, string>();
        /// <summary>The window whose button the server's words answer.</summary>
        private static string _saidIn = "";
        private static string _told = "";
        private static int _tellings;
        private static bool _asking, _choosing, _off;
        private static float _askedAt = -WhenOff;

        /// <summary>From the mod's OnUpdate.</summary>
        internal static void Tick()
        {
            while (ToUnity.TryDequeue(out var action)) action();
            AscendiaWindow.Tick();
            AscendiaArt.Tick();
            TickLights();
            if (MonsterGroupTooltip.Token.Length == 0 || Time.frameCount % 6 != 0) return;

            bool shown = MenuShown();
            if (_menu == null)
            {
                foreach (var window in Windows.Values) if (window.IsOpen) window.Close();
                TickGuide(false);
                Spotlight(false);
                return;
            }
            TickSpells();
            TickDungeons();
            if (!_asking && Time.realtimeSinceStartup - _askedAt >= (_off ? WhenOff : Again)) Ask("ascendia/hud");
            TickGuide(shown);
            if (!shown)
            {
                if (_bar != null) _bar.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                Spotlight(false);
                return;
            }
            if (_state == null) return;
            Place();
            Spotlight(true);
            if (Time.frameCount % 120 == 0) foreach (string name in Buttons) Dress(name);
        }

        // ─── Where they stand ───────────────────────────────────────────────────────────

        /// <summary>Whether a character is in the world, with the game's menu there.</summary>
        internal static bool InWorld => _menu != null && _menu.panel != null;

        /// <summary>The client's grid of menu buttons, looked up again only once it is gone.</summary>
        private static bool MenuShown()
        {
            if ((_menu == null || _menu.panel == null) && Time.frameCount % 60 == 0)
            {
                _menu = null;
                var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
                for (int i = 0; i < documents.Length && _menu == null; i++)
                {
                    var root = documents[i]?.TryCast<UIDocument>()?.rootVisualElement;
                    if (root != null) _menu = UQueryExtensions.Q(root, "gd_btnUis", (string)null);
                }
            }
            return _menu != null && _menu.panel != null && _menu.resolvedStyle.display != DisplayStyle.None
                   && _menu.resolvedStyle.visibility == Visibility.Visible && _menu.worldBound.width > 4f;
        }

        /// <summary>The layer of the interface that holds the grid: two under the top of its panel.</summary>
        private static VisualElement Layer()
        {
            var layer = _menu;
            while (layer.hierarchy.parent != null && layer.hierarchy.parent.hierarchy.parent != null
                   && layer.hierarchy.parent.hierarchy.parent.hierarchy.parent != null) layer = layer.hierarchy.parent;
            return layer;
        }

        /// <summary>
        /// The frame drawn round the grid: the outermost element over it that is hardly larger than it is.
        /// </summary>
        private static Rect MenuFrame()
        {
            var grid = _menu.worldBound;
            var frame = grid;
            for (var e = _menu.hierarchy.parent; e != null; e = e.hierarchy.parent)
            {
                var bound = e.worldBound;
                if (bound.width > grid.width + FrameMargin || bound.height > grid.height + FrameMargin) break;
                if (bound.width >= frame.width && bound.height >= frame.height) frame = bound;
            }
            return frame;
        }

        /// <summary>The client's buttons in the grid that can be seen.</summary>
        private static void Slots(VisualElement element, List<Rect> into)
        {
            for (int i = 0; i < element.hierarchy.childCount; i++)
            {
                var child = element.hierarchy[i];
                if (child.resolvedStyle.display == DisplayStyle.None) continue;
                if (child.TryCast<Il2CppCore.UILogic.Components.Slots.Slot>() == null) Slots(child, into);
                else if (child.worldBound.width > 4f) into.Add(child.worldBound);
            }
        }

        /// <summary>The box against the menu's frame, on the layer of the interface that holds the menu: under the client's windows.</summary>
        private static void Place()
        {
            var layer = Layer();
            if (_bar == null || _bar.panel == null || _bar.hierarchy.parent != layer)
            {
                _bar?.RemoveFromHierarchy();
                _bar = new VisualElement();
                _bar.name = "JondoAscendiaHud";
                _bar.style.position = new StyleEnum<Position>(Position.Absolute);
                Round(_bar, 4f);
                Tiles.Clear();
                Icons.Clear();
                Shadows.Clear();
                Glows.Clear();
                foreach (string name in Buttons)
                {
                    var tile = new VisualElement();
                    tile.name = "JondoAscendia_" + name;
                    tile.style.position = new StyleEnum<Position>(Position.Absolute);
                    Round(tile, 3f);
                    VisualElement Sheet(float lower)
                    {
                        var sheet = new VisualElement();
                        sheet.pickingMode = PickingMode.Ignore;
                        sheet.style.position = new StyleEnum<Position>(Position.Absolute);
                        sheet.style.left = sheet.style.right = new StyleLength(2f);
                        sheet.style.top = new StyleLength(2f + lower);
                        sheet.style.bottom = new StyleLength(2f - lower);
                        tile.Add(sheet);
                        return sheet;
                    }
                    Shadows[name] = ShadowLayers.Select(s =>
                    {
                        var shadow = Sheet(s.Lower);
                        shadow.style.unityBackgroundImageTintColor = new StyleColor(new Color(0f, 0f, 0f, s.Dark));
                        return shadow;
                    }).ToArray();
                    var icon = Sheet(0f);
                    tile.AddManipulator(new Clickable(AdminItemsUi.Do(() => Toggle(name))).Cast<IManipulator>());
                    Tiles[name] = tile;
                    Icons[name] = icon;
                    _bar.Add(tile);
                    Dress(name);
                }
                AdminItemsUi.KeepEvents(_bar);
                layer.hierarchy.Add(_bar);
            }

            var frame = MenuFrame();
            var corner = layer.WorldToLocal(new Vector2(frame.xMin, frame.yMin));
            var slots = new List<Rect>();
            Slots(_menu, slots);
            float size = slots.Count > 0 ? slots[0].width : 32f;
            // The menu's buttons one under another or side by side: the box goes on with them.
            bool upright = slots.Count > 1 ? Math.Abs(slots[0].center.x - slots[1].center.x) < Math.Abs(slots[0].center.y - slots[1].center.y)
                : frame.height > frame.width;
            float between = 4f;
            if (slots.Count > 1) between = Mathf.Clamp(upright ? slots[1].yMin - slots[0].yMax : slots[1].xMin - slots[0].xMax, 2f, 12f);

            var names = Buttons.Where(n => n switch { "ascension" => _state.AscensionOn, "spells" => _state.SpellsOn, Dungeons => _state.DungeonsOn, _ => true }).ToList();
            float along = names.Count * size + (names.Count + 1) * between, across = upright ? frame.width : frame.height;
            // Across, where the menu has its own: so the tiles stay in line with its buttons.
            float inset = slots.Count == 0 ? (across - size) / 2f : upright ? slots[0].xMin - frame.xMin : slots[0].yMin - frame.yMin;
            if (inset < 0f || inset + size > across) inset = Math.Max(0f, (across - size) / 2f);
            foreach (string name in Buttons)
            {
                int nth = names.IndexOf(name);
                var tile = Tiles[name];
                tile.style.display = new StyleEnum<DisplayStyle>(nth < 0 ? DisplayStyle.None : DisplayStyle.Flex);
                float step = between + Math.Max(0, nth) * (size + between);
                tile.style.left = new StyleLength(upright ? inset : step);
                tile.style.top = new StyleLength(upright ? step : inset);
                tile.style.width = tile.style.height = new StyleLength(size);
                bool lit = name == Screens ? AscendiaCapsule.IsOpen : Windows.TryGetValue(name, out var window) && window.IsOpen;
                Light(tile, lit ? "menu_tile_open" : "menu_tile", lit ? TileLit : Tile, "menu_tile_hover", TileUnder);
                Glow(name, !lit);
            }

            AscendiaArt.Back(_bar, upright ? "menu_box" : "menu_box_lying", Frame);

            // Before the menu, or after it where there is no room.
            float left = corner.x, top = corner.y;
            if (upright) top += top >= along ? -along : frame.height;
            else left += left >= along ? -along : frame.width;
            _bar.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            _bar.style.left = new StyleLength(left);
            _bar.style.top = new StyleLength(top);
            float width = upright ? across : along, height = upright ? along : across;
            _bar.style.width = new StyleLength(width);
            _bar.style.height = new StyleLength(height);

            string told = $"{(upright ? "upright" : "lying")} menu {frame}, {slots.Count} button(s) of {size:0}, box at {left:0},{top:0} of {width:0} x {height:0} on {layer.name} of {layer.layout.width:0} x {layer.layout.height:0}";
            if (told == _told || _tellings >= 10) return;
            _told = told;
            _tellings++;
            MelonLogger.Msg($"[JondoFix] Ascendia buttons: {told}.");
        }

        private static void Round(VisualElement element, float radius)
            => element.style.borderTopLeftRadius = element.style.borderTopRightRadius = element.style.borderBottomLeftRadius =
                element.style.borderBottomRightRadius = new StyleLength(radius);

        /// <summary>A button's picture. Without it the button is still there to press.</summary>
        private static void Dress(string name)
        {
            if (Shadows.TryGetValue(name, out var shadows))
                foreach (var shadow in shadows) AscendiaArt.Back(shadow, name, Color.clear);
            if (Icons.TryGetValue(name, out var icon))
                AscendiaArt.Back(icon, name, name == "difficulty" ? new Color(0.80f, 0.58f, 0.14f) : name == "spells" ? new Color(0.45f, 0.24f, 0.72f) : name == Dungeons ? new Color(0.60f, 0.27f, 0.20f) : name == Home ? new Color(0.22f, 0.55f, 0.36f) : name == Screens ? new Color(0.20f, 0.45f, 0.55f) : new Color(0.16f, 0.36f, 0.80f));
        }

        // ─── What lights up under the mouse ─────────────────────────────────────────────

        private sealed class Lit
        {
            /// <summary>What the mouse is looked for on, and what gets the background.</summary>
            public VisualElement Element, Drawn;
            public string Plain, Under;
            public Color PlainColour, UnderColour;
        }

        private static readonly Dictionary<IntPtr, Lit> Lights = new Dictionary<IntPtr, Lit>();
        private static IntPtr _under;

        /// <summary>Gives an element, or one drawn over it, its background, and another while the mouse is on it.</summary>
        private static void Light(VisualElement element, string plain, Color colour, string under, Color underColour, VisualElement drawn = null)
        {
            var lit = new Lit { Element = element, Drawn = drawn ?? element, Plain = plain, PlainColour = colour, Under = AscendiaArt.Picture(under) != null || AscendiaArt.Picture(plain) == null ? under : plain, UnderColour = underColour };
            Lights[element.Pointer] = lit;
            Show(lit);
        }

        private static void Show(Lit lit)
        {
            bool under = lit.Element.Pointer == _under;
            AscendiaArt.Back(lit.Drawn, under ? lit.Under : lit.Plain, under ? lit.UnderColour : lit.PlainColour);
        }

        /// <summary>Every frame: the mouse is read here, as the windows' dragging does.</summary>
        private static void TickLights()
        {
            if (Lights.Count == 0) return;
            var now = IntPtr.Zero;
            foreach (var on in Windows.Values.Append(Ending).Where(w => w.IsOpen).Select(w => w.Body).Append(_bar).Append(_guide))
            {
                if (on?.panel == null || !AdminItemsUi.PanelPointer(on, out var at)) continue;
                for (var hit = on.panel.Pick(at); hit != null && now == IntPtr.Zero; hit = hit.hierarchy.parent)
                    if (Lights.ContainsKey(hit.Pointer)) now = hit.Pointer;
                if (now != IntPtr.Zero) break;
            }
            if (now != _under)
            {
                Tip(Tiles.Where(t => t.Value.Pointer == now).Select(t => t.Key).FirstOrDefault());
                var before = _under;
                _under = now;
                foreach (var pointer in new[] { before, now })
                    if (Lights.TryGetValue(pointer, out var lit) && lit.Element.panel != null) Show(lit);
            }
            // What a window drew before and has replaced since.
            if (Time.frameCount % 300 == 0)
                foreach (var gone in Lights.Where(l => l.Value.Element.panel == null).Select(l => l.Key).ToList()) Lights.Remove(gone);
        }

        private static VisualElement _tip;

        /// <summary>The box with a button's name, as the game's own buttons have: beside the menu, towards the middle of the screen, since the buttons can be drawn over it.</summary>
        /// <param name="button">The button the mouse is on; null takes the box away.</param>
        private static void Tip(string button)
        {
            _tip?.RemoveFromHierarchy();
            _tip = null;
            if (button == null) return;
            var layer = AdminItemsUi.FindLayer() ?? Layer();
            Rect tile = Tiles[button].worldBound, bar = _bar.worldBound;
            bool upright = bar.height > bar.width;
            // What it keeps clear of: across the menu the whole box, along it the button alone.
            Vector2 from = layer.WorldToLocal(new Vector2(upright ? bar.xMin : tile.xMin, upright ? tile.yMin : bar.yMin)),
                to = layer.WorldToLocal(new Vector2(upright ? bar.xMax : tile.xMax, upright ? tile.yMax : bar.yMax));
            _tip = new VisualElement();
            _tip.name = "JondoAscendiaTip";
            _tip.pickingMode = PickingMode.Ignore;
            _tip.style.position = new StyleEnum<Position>(Position.Absolute);
            _tip.style.height = new StyleLength(TipHeight);
            _tip.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            _tip.style.paddingLeft = _tip.style.paddingRight = new StyleLength(11f);
            _tip.style.backgroundColor = new StyleColor(new Color(0.047f, 0.047f, 0.07f, 0.96f));
            Round(_tip, 5f);
            Centred(_tip, button == Home ? "Return to the island" : button == Screens ? "Panels on another screen" : Windows[button].Title, 16f, Color.white);
            bool right = from.x > layer.layout.width / 2f;
            if (right) _tip.style.right = new StyleLength(layer.layout.width - (upright ? from.x - TipGap : to.x));
            else _tip.style.left = new StyleLength(upright ? to.x + TipGap : from.x);
            _tip.style.top = new StyleLength(upright ? (from.y + to.y - TipHeight) / 2f
                : to.y + TipHeight + 2f * TipGap > layer.layout.height ? from.y - TipHeight - TipGap : to.y + TipGap);
            layer.Add(_tip);
            _tip.BringToFront();
        }

        private const float TipHeight = 32f, TipGap = 4f;

        // ─── The windows ────────────────────────────────────────────────────────────────

        /// <summary>A window's own background, or the one they share.</summary>
        private static void Ground(VisualElement body, string window)
            => AscendiaArt.Back(body, AscendiaArt.Picture("window_" + window) != null ? "window_" + window : "window", Color.clear);

        private static void Toggle(string which)
        {
            if (which == Home)
            {
                if (!_choosing) Ask("ascendia/home", Home);
                return;
            }
            if (which == Screens)
            {
                AscendiaCapsule.Toggle();
                Place();
                return;
            }
            var window = Windows[which];
            if (window.IsOpen) window.Close();
            else if (_state != null && window.Open())
            {
                if (which == "spells")
                {
                    OpenSpells();
                    Place();
                    return;
                }
                if (which == Dungeons)
                {
                    OpenDungeons();
                    Place();
                    return;
                }
                Drawn.Remove(which);
                _state.Said = "";
                Draw();
                Ask("ascendia/hud");
            }
            Place();
        }

        /// <summary>What is in the open windows, again only when it changed: a row replaced while pressed would lose the click.</summary>
        private static void Draw()
        {
            foreach (var pair in Windows)
            {
                if (!pair.Value.IsOpen || pair.Key == "spells" || pair.Key == Dungeons) continue;
                string now = AscendiaArt.Version + "|" + (pair.Key == "difficulty"
                    ? string.Join("|", SaidIn("difficulty"), _state.Difficulty, _state.Leaders, _state.Fighting, AskedFor("difficulty"), string.Join(",", _state.Difficulties))
                    : string.Join("|", _state.Level, _state.Gained, _state.Needed, _state.Ascension));
                Ground(pair.Value.Body, pair.Key);
                if (Drawn.TryGetValue(pair.Key, out string had) && had == now) continue;
                Drawn[pair.Key] = now;
                pair.Value.Body.Clear();
                if (pair.Key == "difficulty") DrawDifficulties(pair.Value.Body);
                else DrawAscension(pair.Value.Body);
            }
        }

        private static string SaidIn(string window) => _saidIn == window ? _state.Said : "";

        private const float CardWidth = 300f, CardHeight = 274f, CardGap = 10f;
        private const int CardsAcross = 3;

        private static void DrawDifficulties(VisualElement into)
        {
            Centred(into, "Harder monsters give more experience. Pick the one your fights start at.", 16f, Faint);
            Divider(into);
            // Row by row: left to wrap, they went two and two at the interface sizes where three are a hair wider than the window.
            VisualElement cards = null;
            for (int i = 0; i < _state.Difficulties.Count; i++)
            {
                if (i % CardsAcross == 0)
                {
                    cards = AdminItemsUi.Row();
                    cards.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                    cards.style.flexShrink = new StyleFloat(0f);
                    into.Add(cards);
                }
                var one = _state.Difficulties[i];
                cards.Add(DifficultyCard(one.Id, one.Name, one.Life, one.Damage, one.Experience, (i + 1) % CardsAcross == 0));
            }

            string note = _state.Fighting ? "It cannot be changed during a fight."
                : _state.Leaders.Length > 0 ? $"Your party fights at its leader's difficulty: {_state.Leaders}." : SaidIn("difficulty");
            Centred(into, note, 16f, _state.Fighting || _state.Leaders.Length > 0 ? Gold : Good);
        }

        /// <summary>
        /// A difficulty: the owner's picture of it, which has its name, its figures and its button painted in, in a frame
        /// that shows the chosen one and the one under the mouse. One without a picture is written out.
        /// </summary>
        private static VisualElement DifficultyCard(string id, string name, double life, double damage, double experience, bool last)
        {
            bool current = id == _state.Difficulty, can = !current && !_state.Fighting;
            var card = new VisualElement();
            card.style.width = new StyleLength(CardWidth);
            card.style.height = new StyleLength(CardHeight);
            card.style.flexShrink = new StyleFloat(0f);
            card.style.marginRight = new StyleLength(last ? 0f : CardGap);
            card.style.marginBottom = new StyleLength(CardGap);
            card.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Round(card, 7f);
            AscendiaArt.Back(card, "card_" + id, Tile);
            if (!current && !can || id != "awakened" && AskedFor("difficulty")) card.style.opacity = new StyleFloat(0.35f);

            if (AscendiaArt.Picture("card_" + id) == null)
            {
                Centred(card, name, 24f, Color.white, true);
                foreach (var (times, called) in new[] { (life, "Health"), (damage, "Damage"), (experience, "XP") })
                    Centred(card, $"{called} x{times.ToString(CultureInfo.InvariantCulture)}", 16f, Faint);
                Centred(card, current ? "" : "Choose", 18f, Gold, true);
            }

            var frame = new VisualElement();
            frame.pickingMode = PickingMode.Ignore;
            frame.style.position = new StyleEnum<Position>(Position.Absolute);
            frame.style.left = frame.style.right = frame.style.top = frame.style.bottom = new StyleLength(0f);
            card.Add(frame);
            if (can && id == "awakened" && AskedFor("difficulty")) Ring(card, 1f);
            if (can)
            {
                Light(card, "cardframe", Color.clear, "cardframe_hover", new Color(1f, 1f, 1f, 0.12f), frame);
                OnPress(card, () =>
                {
                    if (!_choosing) Ask("ascendia/difficulty", "difficulty", ("difficulty", id));
                });
                return card;
            }
            AscendiaArt.Back(frame, current ? "cardframe_current" : "cardframe", Color.clear);
            if (!current) return card;

            // Over the painted button, which says "choose".
            var chosen = new VisualElement();
            chosen.pickingMode = PickingMode.Ignore;
            chosen.style.position = new StyleEnum<Position>(Position.Absolute);
            chosen.style.left = new StyleLength(86f);
            chosen.style.top = new StyleLength(225f);
            chosen.style.width = new StyleLength(128f);
            chosen.style.height = new StyleLength(35f);
            chosen.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            Round(chosen, 4f);
            AscendiaArt.Back(chosen, "card_chosen", Chosen);
            Centred(chosen, "CURRENT", 16f, new Color(1f, 0.89f, 0.59f), true);
            card.Add(chosen);
            return card;
        }

        /// <summary>One line of text in the middle of what it is in.</summary>
        private static VisualElement Centred(VisualElement into, string text, float size, Color colour, bool bold = false)
        {
            var line = Line(into, text, size, colour, bold);
            line.style.alignItems = new StyleEnum<Align>(Align.Center);
            return line;
        }

        /// <summary>How far the character's Ascension is: its level in the medallion's light, and the way to the next.</summary>
        private static void DrawAscension(VisualElement into)
        {
            const float width = 432f;
            var middle = new VisualElement();
            middle.style.alignItems = new StyleEnum<Align>(Align.Center);
            middle.style.flexShrink = new StyleFloat(0f);
            into.Add(middle);
            var ring = Picture(middle, 200f);
            AscendiaArt.Back(ring, "medallion", Color.clear);
            var crystal = Picture(ring, 114f);
            crystal.style.position = new StyleEnum<Position>(Position.Absolute);
            crystal.style.left = crystal.style.top = new StyleLength(43f);
            AscendiaArt.Back(crystal, "ascension", Color.clear);

            bool begun = _state.Level >= 0, going = begun && _state.Needed > 0;
            Centred(middle, "Ascension level", 18f, Gold).style.marginTop = new StyleLength(6f);
            Centred(middle, begun ? _state.Level.ToString(CultureInfo.InvariantCulture) : "Not begun", begun ? 46f : 30f, Color.white, true);
            if (!going)
            {
                foreach (string words in Broken(_state.Ascension, 15f, width, false)) Centred(middle, words, 15f, Faint);
                return;
            }

            var track = new VisualElement();
            track.style.width = new StyleLength(width);
            track.style.height = new StyleLength(30f);
            track.style.flexShrink = new StyleFloat(0f);
            track.style.marginTop = new StyleLength(6f);
            track.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            AscendiaArt.Back(track, "bar", Dark);
            Round(track, 4f);
            var done = new VisualElement();
            done.style.position = new StyleEnum<Position>(Position.Absolute);
            done.style.left = done.style.top = new StyleLength(0f);
            done.style.height = new StyleLength(30f);
            // Its rounded ends need some room, so the least progress shows as a drop.
            done.style.width = new StyleLength(Mathf.Clamp(width * _state.Progress, _state.Gained > 0 ? 20f : 0f, width));
            AscendiaArt.Back(done, "bar_full", Sapphire);
            Round(done, 4f);
            track.Add(done);
            Centred(track, string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0} ({2:0.#}%)", _state.Gained, _state.Needed, _state.Progress * 100f), 16f, Color.white);
            middle.Add(track);
            Centred(middle, string.Format(CultureInfo.InvariantCulture, "{0:N0} more experience to level {1}", _state.Needed - _state.Gained, _state.Level + 1), 16f, Color.white)
                .style.marginTop = new StyleLength(8f);
            Divider(into);
            Centred(into, $"Fights above {(_state.Difficulties.Count > 0 ? _state.Difficulties[0].Name : "Normal")} difficulty give Ascension experience.", 14f, Faint);
        }

        private static VisualElement Press(string text, bool can, Action press)
        {
            var button = new VisualElement();
            button.style.height = new StyleLength(34f);
            button.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            button.style.paddingLeft = button.style.paddingRight = new StyleLength(16f);
            button.style.marginRight = new StyleLength(8f);
            button.style.flexShrink = new StyleFloat(0f);
            button.style.alignItems = new StyleEnum<Align>(Align.Center);
            if (can) Light(button, "button", new Color(0.42f, 0.33f, 0.14f, 1f), "button_hover", new Color(0.56f, 0.44f, 0.18f, 1f));
            else AscendiaArt.Back(button, "button_off", new Color(0.23f, 0.24f, 0.33f, 1f));
            Round(button, 4f);
            Write(button, text, 17f, can ? Color.white : new Color(0.5f, 0.51f, 0.6f)).pickingMode = PickingMode.Ignore;
            if (can) OnPress(button, press);
            return button;
        }

        private static VisualElement Write(VisualElement into, string text, float size, Color colour, bool bold = false)
        {
            var label = AdminItemsUi.Label(text, bold);
            label.style.color = new StyleColor(colour);
            label.style.fontSize = new StyleLength(size);
            label.style.flexShrink = new StyleFloat(0f);
            into.Add(label);
            return label;
        }

        // ─── The server ─────────────────────────────────────────────────────────────────

        /// <param name="window">The window whose button was pressed; null to only look.</param>
        private static void Ask(string route, string window = null, params (string Key, object Value)[] choice)
        {
            _asking = true;
            if (window != null) _choosing = true;
            _askedAt = Time.realtimeSinceStartup;
            var request = new Dictionary<string, object> { ["token"] = MonsterGroupTooltip.Token };
            foreach (var (key, value) in choice) request[key] = value;
            Task.Run(async () =>
            {
                var (code, body) = await AdminItemsUi.PostAsync(route, request);
                State state = null;
                string trouble = null;
                try { if (code == 200) state = Read(body); }
                catch (Exception ex) { trouble = ex.Message; }
                ToUnity.Enqueue(() =>
                {
                    _asking = false;
                    if (window != null) { _choosing = false; _saidIn = window; }
                    if (trouble != null) MelonLogger.Warning($"[JondoFix] Ascendia buttons: {trouble}");
                    // A server from before the buttons has none; 409 is a character not in the world yet.
                    _off = code == 404;
                    if (state != null)
                    {
                        // What the choice was answered stays until the window is opened again.
                        if (state.Said.Length == 0 && _state != null) state.Said = _state.Said;
                        _state = state;
                    }
                    else if (window != null && _state != null) _state.Said = "The server did not answer. Try again.";
                    if (_state != null) Draw();
                });
            });
        }

        private static State Read(string body)
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var ascension = root.GetProperty("ascension");
            // A server from before the shards sends none.
            return new State
            {
                SpellsOn = root.TryGetProperty("spells", out var spells) && spells.GetBoolean(),
                DungeonsOn = root.TryGetProperty(Dungeons, out var dungeons) && dungeons.GetBoolean(),
                Guide = GuideOf(root),
                Said = root.GetProperty("said").GetString() ?? "",
                Fighting = root.GetProperty("fighting").GetBoolean(),
                Difficulty = root.GetProperty("difficulty").GetString() ?? "",
                Leaders = root.GetProperty("leaders").GetString() ?? "",
                Difficulties = root.GetProperty("difficulties").EnumerateArray().Select(d => (d.GetProperty("id").GetString(), d.GetProperty("name").GetString(),
                    d.GetProperty("life").GetDouble(), d.GetProperty("damage").GetDouble(), d.GetProperty("experience").GetDouble())).ToList(),
                AscensionOn = ascension.GetProperty("on").GetBoolean(),
                Level = ascension.GetProperty("level").GetInt32(),
                Gained = ascension.TryGetProperty("gained", out var gained) ? gained.GetInt64() : 0,
                Needed = ascension.TryGetProperty("needed", out var needed) ? needed.GetInt64() : 0,
                Progress = (float)ascension.GetProperty("progress").GetDouble(),
                Ascension = ascension.GetProperty("text").GetString() ?? "",
            };
        }
    }
}
