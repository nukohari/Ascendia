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
    /// character's Ascension and its spells' (AscendiaSpells.cs).
    /// </summary>
    /// <remarks>
    /// The server decides and words everything (<c>ascendia/hud</c>, <c>ascendia/difficulty</c>, <c>ascendia/shards</c>); this asks as the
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
        private static readonly string[] Buttons = { "difficulty", "ascension", "spells" };

        private sealed class State
        {
            public string Said = "", Difficulty = "", Leaders = "", Ascension = "";
            public bool Fighting, AscensionOn, SpellsOn;
            public int Level = -1;
            public float Progress;
            public long Gained, Needed;
            public int Each;
            public List<(string Id, string Name, string Colour, int Held, string Next)> Shards = new List<(string, string, string, int, string)>();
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
            ["difficulty"] = new AscendiaWindow("JondoAscendiaDifficulty", "World difficulty", 760f, 620f),
            ["ascension"] = new AscendiaWindow("JondoAscendiaAscension", "Ascension", 620f, 650f),
            ["spells"] = new AscendiaWindow("JondoAscendiaSpells", "Spell Ascension", 1080f, 820f),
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
            TickLights();
            if (MonsterGroupTooltip.Token.Length == 0 || Time.frameCount % 6 != 0) return;

            bool shown = MenuShown();
            if (_menu == null)
            {
                foreach (var window in Windows.Values) if (window.IsOpen) window.Close();
                return;
            }
            TickSpells();
            if (!_asking && Time.realtimeSinceStartup - _askedAt >= (_off ? WhenOff : Again)) Ask("ascendia/hud");
            if (!shown)
            {
                if (_bar != null) _bar.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                return;
            }
            if (_state == null) return;
            Place();
            if (Time.frameCount % 120 == 0) foreach (string name in Buttons) Dress(name);
        }

        // ─── Where they stand ───────────────────────────────────────────────────────────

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

            var names = Buttons.Where(n => n switch { "ascension" => _state.AscensionOn || _state.Shards.Count > 0, "spells" => _state.SpellsOn, _ => true }).ToList();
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
                bool lit = Windows[name].IsOpen;
                Light(tile, lit ? "menu_tile_open" : "menu_tile", lit ? TileLit : Tile, "menu_tile_hover", TileUnder);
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
                AscendiaArt.Back(icon, name, name == "difficulty" ? new Color(0.80f, 0.58f, 0.14f) : name == "spells" ? new Color(0.45f, 0.24f, 0.72f) : new Color(0.16f, 0.36f, 0.80f));
        }

        // ─── What lights up under the mouse ─────────────────────────────────────────────

        private sealed class Lit
        {
            public VisualElement Element;
            public string Plain, Under;
            public Color PlainColour, UnderColour;
        }

        private static readonly Dictionary<IntPtr, Lit> Lights = new Dictionary<IntPtr, Lit>();
        private static IntPtr _under;

        /// <summary>Gives an element its background, and another while the mouse is on it.</summary>
        private static void Light(VisualElement element, string plain, Color colour, string under, Color underColour)
        {
            var lit = new Lit { Element = element, Plain = plain, PlainColour = colour, Under = AscendiaArt.Picture(under) != null || AscendiaArt.Picture(plain) == null ? under : plain, UnderColour = underColour };
            Lights[element.Pointer] = lit;
            Show(lit);
        }

        private static void Show(Lit lit)
        {
            bool under = lit.Element.Pointer == _under;
            AscendiaArt.Back(lit.Element, under ? lit.Under : lit.Plain, under ? lit.UnderColour : lit.PlainColour);
        }

        /// <summary>Every frame: the mouse is read here, as the windows' dragging does.</summary>
        private static void TickLights()
        {
            if (Lights.Count == 0) return;
            var now = IntPtr.Zero;
            foreach (var on in Windows.Values.Where(w => w.IsOpen).Select(w => w.Body).Append(_bar))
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

        /// <summary>The box with a button's name, as the game's own buttons have: under it, against the same side of the screen.</summary>
        /// <param name="button">The button the mouse is on; null takes the box away.</param>
        private static void Tip(string button)
        {
            _tip?.RemoveFromHierarchy();
            _tip = null;
            if (button == null) return;
            var layer = AdminItemsUi.FindLayer() ?? Layer();
            var tile = Tiles[button].worldBound;
            Vector2 from = layer.WorldToLocal(new Vector2(_bar.worldBound.xMin, tile.yMin)), to = layer.WorldToLocal(new Vector2(_bar.worldBound.xMax, tile.yMax));
            _tip = new VisualElement();
            _tip.name = "JondoAscendiaTip";
            _tip.pickingMode = PickingMode.Ignore;
            _tip.style.position = new StyleEnum<Position>(Position.Absolute);
            _tip.style.height = new StyleLength(TipHeight);
            _tip.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            _tip.style.paddingLeft = _tip.style.paddingRight = new StyleLength(11f);
            _tip.style.backgroundColor = new StyleColor(new Color(0.047f, 0.047f, 0.07f, 0.96f));
            Round(_tip, 5f);
            Centred(_tip, Windows[button].Title, 16f, Color.white);
            if (from.x > layer.layout.width / 2f) _tip.style.right = new StyleLength(layer.layout.width - to.x);
            else _tip.style.left = new StyleLength(from.x);
            _tip.style.top = new StyleLength(to.y + TipHeight + 8f > layer.layout.height ? from.y - TipHeight - 4f : to.y + 4f);
            layer.Add(_tip);
            _tip.BringToFront();
        }

        private const float TipHeight = 32f;

        // ─── The windows ────────────────────────────────────────────────────────────────

        /// <summary>A window's own background, or the one they share.</summary>
        private static void Ground(VisualElement body, string window)
            => AscendiaArt.Back(body, AscendiaArt.Picture("window_" + window) != null ? "window_" + window : "window", Color.clear);

        private static void Toggle(string which)
        {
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
                if (!pair.Value.IsOpen || pair.Key == "spells") continue;
                string now = AscendiaArt.Version + "|" + (pair.Key == "difficulty"
                    ? string.Join("|", SaidIn("difficulty"), _state.Difficulty, _state.Leaders, _state.Fighting, string.Join(",", _state.Difficulties))
                    : string.Join("|", _state.Level, _state.Gained, _state.Needed, _state.Ascension, _state.Fighting, SaidIn("ascension"), string.Join(",", _state.Shards)));
                Ground(pair.Value.Body, pair.Key);
                if (Drawn.TryGetValue(pair.Key, out string had) && had == now) continue;
                Drawn[pair.Key] = now;
                pair.Value.Body.Clear();
                if (pair.Key == "difficulty") DrawDifficulties(pair.Value.Body);
                else DrawAscension(pair.Value.Body);
            }
        }

        private static string SaidIn(string window) => _saidIn == window ? _state.Said : "";

        /// <summary>The colour of each difficulty's name. Its card and its crest are pictures of its own.</summary>
        private static readonly Dictionary<string, Color> TierColours = new Dictionary<string, Color>
        {
            ["normal"] = new Color(0.73f, 0.76f, 0.85f), ["awakened"] = new Color(0.44f, 0.86f, 0.51f), ["exalted"] = new Color(0.49f, 0.70f, 1f),
            ["mythic"] = new Color(0.75f, 0.55f, 1f), ["ascendant"] = new Color(1f, 0.75f, 0.30f), ["transcendent"] = new Color(1f, 0.49f, 0.58f),
        };

        private const float CardWidth = 230f, CardGap = 10f;
        private const int CardsAcross = 3;

        private static void DrawDifficulties(VisualElement into)
        {
            Centred(into, "Harder monsters give more experience. Pick the one your fights start at.", 16f, Faint);
            Divider(into);
            var cards = AdminItemsUi.Row();
            cards.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            cards.style.flexShrink = new StyleFloat(0f);
            into.Add(cards);
            int nth = 0;
            foreach (var one in _state.Difficulties) cards.Add(DifficultyCard(one.Id, one.Name, one.Life, one.Damage, one.Experience, ++nth % CardsAcross == 0));

            string note = _state.Fighting ? "It cannot be changed during a fight."
                : _state.Leaders.Length > 0 ? $"Your party fights at its leader's difficulty: {_state.Leaders}." : SaidIn("difficulty");
            Centred(into, note, 16f, _state.Fighting || _state.Leaders.Length > 0 ? Gold : Good);
        }

        private static VisualElement DifficultyCard(string id, string name, double life, double damage, double experience, bool last)
        {
            bool current = id == _state.Difficulty, can = !current && !_state.Fighting;
            var card = new VisualElement();
            card.style.width = new StyleLength(CardWidth);
            card.style.height = new StyleLength(228f);
            card.style.flexShrink = new StyleFloat(0f);
            card.style.marginRight = new StyleLength(last ? 0f : CardGap);
            card.style.marginBottom = new StyleLength(CardGap);
            card.style.paddingLeft = card.style.paddingRight = card.style.paddingBottom = new StyleLength(12f);
            card.style.paddingTop = new StyleLength(8f);
            Round(card, 6f);
            string back = AscendiaArt.Picture("card_" + id) != null ? "card_" + id : "slot";
            if (can) Light(card, back, Tile, back == "slot" ? "slot_chosen" : back + "_hover", TileLit);
            else AscendiaArt.Back(card, current && back != "slot" ? back + "_hover" : back, current ? Chosen : Tile);

            var crest = Picture(card, 92f);
            crest.style.alignSelf = new StyleEnum<Align>(Align.Center);
            AscendiaArt.Back(crest, "crest_" + id, Color.clear);
            Centred(card, name, 20f, TierColours.TryGetValue(id, out var colour) ? colour : Color.white, true);

            var figures = AdminItemsUi.Row();
            figures.style.flexShrink = new StyleFloat(0f);
            figures.style.marginTop = new StyleLength(6f);
            figures.style.marginBottom = new StyleLength(9f);
            figures.pickingMode = PickingMode.Ignore;
            card.Add(figures);
            foreach (var (sign, times, called) in new[] { ("health", life, "Health"), ("damage", damage, "Damage"), ("experience", experience, "XP") })
            {
                var figure = new VisualElement();
                figure.style.width = new StyleLength((CardWidth - 24f) / 3f);
                figure.style.alignItems = new StyleEnum<Align>(Align.Center);
                figure.pickingMode = PickingMode.Ignore;
                figures.Add(figure);
                var top = AdminItemsUi.Row();
                top.style.height = new StyleLength(24f);
                top.style.alignItems = new StyleEnum<Align>(Align.Center);
                top.pickingMode = PickingMode.Ignore;
                figure.Add(top);
                var picture = Picture(top, 20f);
                picture.style.marginRight = new StyleLength(4f);
                AscendiaArt.Back(picture, "sign_" + sign, Color.clear);
                Write(top, "x" + times.ToString(CultureInfo.InvariantCulture), 16f, Color.white, true).pickingMode = PickingMode.Ignore;
                Centred(figure, called, 12f, Faint);
            }

            VisualElement button;
            if (current)
            {
                button = Press("Current", false, null);
                AscendiaArt.Back(button, "row_current", Chosen);
            }
            else button = Press("Choose", can, () =>
            {
                if (!_choosing) Ask("ascendia/difficulty", "difficulty", ("difficulty", id));
            });
            button.style.marginRight = new StyleLength(0f);
            card.Add(button);
            return card;
        }

        /// <summary>One line of text in the middle of what it is in.</summary>
        private static VisualElement Centred(VisualElement into, string text, float size, Color colour, bool bold = false)
        {
            var label = Write(into, text, size, colour, bold);
            label.style.height = new StyleLength(LineOf(size));
            label.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            label.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            label.pickingMode = PickingMode.Ignore;
            return label;
        }

        private static void DrawAscension(VisualElement into)
        {
            if (_state.AscensionOn) DrawLevel(into);
            if (_state.Shards.Count > 0) DrawShards(into);
        }

        private static void DrawLevel(VisualElement into)
        {
            var head = Well(into);
            head.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            head.style.alignItems = new StyleEnum<Align>(Align.Center);
            head.style.height = new StyleLength(148f);
            head.style.marginTop = new StyleLength(0f);
            head.style.paddingLeft = new StyleLength(12f);
            var ring = Picture(head, 128f);
            AscendiaArt.Back(ring, "medallion", Color.clear);
            var crystal = Picture(ring, 72f);
            crystal.style.position = new StyleEnum<Position>(Position.Absolute);
            crystal.style.left = crystal.style.top = new StyleLength(28f);
            AscendiaArt.Back(crystal, "ascension", Color.clear);

            const float width = 396f;
            var words = new VisualElement();
            words.style.marginLeft = new StyleLength(16f);
            head.Add(words);
            bool going = _state.Level >= 0 && _state.Needed > 0;
            Words(words, "Ascension level", 15f, Gold, width);
            Words(words, _state.Level < 0 ? "Not begun" : _state.Level.ToString(CultureInfo.InvariantCulture), _state.Level < 0 ? 28f : 36f, Color.white, width, true);
            if (going)
            {
                var track = new VisualElement();
                track.style.width = new StyleLength(width);
                track.style.height = new StyleLength(24f);
                track.style.flexShrink = new StyleFloat(0f);
                track.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                AscendiaArt.Back(track, "bar", Dark);
                Round(track, 4f);
                var done = new VisualElement();
                done.style.position = new StyleEnum<Position>(Position.Absolute);
                done.style.left = done.style.top = new StyleLength(0f);
                done.style.height = new StyleLength(24f);
                // Its rounded ends need some room, so the least progress shows as a drop.
                done.style.width = new StyleLength(Mathf.Clamp(width * _state.Progress, _state.Gained > 0 ? 20f : 0f, width));
                AscendiaArt.Back(done, "bar_full", Sapphire);
                Round(done, 4f);
                track.Add(done);
                Centred(track, string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0} ({2:0.#}%)", _state.Gained, _state.Needed, _state.Progress * 100f), 14f, Color.white);
                words.Add(track);
            }
            Words(words, going ? $"Fights above {(_state.Difficulties.Count > 0 ? _state.Difficulties[0].Name : "Normal")} difficulty give Ascension experience." : _state.Ascension, 13f, Faint, width)
                .style.marginTop = new StyleLength(5f);
        }

        /// <summary>The five kinds of shards: how many he has, and the buttons that make them into the next.</summary>
        private static void DrawShards(VisualElement into)
        {
            if (_state.AscensionOn) Divider(into);
            Centred(into, "Ascension Shards", 21f, Color.white, true);
            Centred(into, $"Every Ascended Monster gives one of its rarity. {_state.Each} make 1 of the next.", 14f, Faint);
            foreach (var one in _state.Shards)
            {
                var row = Box(into, 56f);
                row.style.marginTop = new StyleLength(5f);
                row.style.paddingLeft = new StyleLength(12f);
                AscendiaArt.Back(row, AscendiaArt.Picture("shard_row_" + one.Id) != null ? "shard_row_" + one.Id : "shard_row", Tile);
                AscendiaArt.Back(Picture(row, 46f), "shard_" + one.Id, Color.clear);
                var name = Write(row, one.Name, 19f, Parsed(one.Colour), true);
                name.style.width = new StyleLength(118f);
                name.style.marginLeft = new StyleLength(12f);
                var held = Write(row, Number(one.Held), 20f, Color.white, true);
                held.style.flexGrow = new StyleFloat(1f);
                if (one.Next.Length == 0)
                {
                    Write(row, "The highest there is", 15f, Gold).style.marginRight = new StyleLength(14f);
                    continue;
                }
                int all = one.Held / _state.Each;
                row.Add(Combine(one.Id, $"Make 1 {one.Next}", 1, all >= 1));
                row.Add(Combine(one.Id, "All", Math.Max(1, all), all >= 2));
            }
            Centred(into, SaidIn("ascension"), 16f, Good).style.marginTop = new StyleLength(6f);
        }

        private static VisualElement Combine(string rarity, string text, int times, bool can)
        {
            return Press(text, can && !_state.Fighting, () =>
            {
                // One press, one combination: the next waits for the server's answer.
                if (!_choosing) Ask("ascendia/shards", "ascension", ("rarity", rarity), ("times", times));
            });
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
            bool shards = root.TryGetProperty("shards", out var purse) && purse.GetProperty("on").GetBoolean();
            return new State
            {
                Each = shards ? purse.GetProperty("each").GetInt32() : 0,
                Shards = !shards ? new List<(string, string, string, int, string)>() : purse.GetProperty("list").EnumerateArray().Select(s => (s.GetProperty("id").GetString(),
                    s.GetProperty("name").GetString(), s.GetProperty("colour").GetString(), s.GetProperty("held").GetInt32(), s.GetProperty("next").GetString())).ToList(),
                SpellsOn = root.TryGetProperty("spells", out var spells) && spells.GetBoolean(),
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
