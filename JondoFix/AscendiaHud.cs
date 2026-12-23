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
    /// Ascendia's two buttons over the game's menu bar: the world difficulty, chosen in the panel it opens, and
    /// the character's Ascension.
    /// </summary>
    /// <remarks>
    /// The server decides and words everything (<c>ascendia/hud</c>, <c>ascendia/difficulty</c>); this asks as the
    /// session's own account, draws the answer and sends the choice. What the server tells the player on its own
    /// comes with the answer and is shown for a while at the top of the screen. The buttons stand above the client's own grid
    /// of menu buttons and are there while it is. Their pictures are content/ascendia/icons/difficulty.png and
    /// ascension.png, square with a transparent background: put others in their place and they are read again.
    /// </remarks>
    internal static class AscendiaHud
    {
        private const float Size = 48f, Gap = 8f, PanelWidth = 400f;
        private const float NoticeWidth = 640f, NoticeSeconds = 7f;
        private const float Again = 2f, WhenOff = 60f;
        private static readonly string[] Buttons = { "difficulty", "ascension" };

        private sealed class State
        {
            public string Said = "", Difficulty = "", Leaders = "", Ascension = "";
            public bool Fighting, AscensionOn;
            public int Level = -1;
            public float Progress;
            public List<string> Notices = new List<string>();
            public List<(string Id, string Name, double Life, double Damage, double Experience)> Difficulties = new List<(string, string, double, double, double)>();
        }

        private static readonly ConcurrentQueue<Action> ToUnity = new ConcurrentQueue<Action>();
        private static readonly Dictionary<string, VisualElement> Icons = new Dictionary<string, VisualElement>();
        private static readonly Dictionary<string, (DateTime At, Texture2D Picture)> Pictures = new Dictionary<string, (DateTime, Texture2D)>();
        private static readonly Queue<string> Notices = new Queue<string>();
        private static VisualElement _menu, _bar, _panel, _notice;
        private static float _noticeUntil;
        private static State _state;
        private static string _open = "";
        private static string _drawn = "";
        private static bool _asking, _off, _told;
        private static float _askedAt = -WhenOff;

        /// <summary>From the mod's OnUpdate.</summary>
        internal static void Tick()
        {
            while (ToUnity.TryDequeue(out var action)) action();
            if (MonsterGroupTooltip.Token.Length == 0 || Time.frameCount % 15 != 0) return;

            bool shown = MenuShown();
            if (_menu == null) return;
            if (!_asking && Time.realtimeSinceStartup - _askedAt >= (_off ? WhenOff : Again)) Ask("ascendia/hud");
            ShowNotices();
            if (!shown)
            {
                if (_bar != null) _bar.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                ClosePanel();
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

        /// <summary>The bar just above the grid, on the layer of the interface that holds the grid: under the client's windows.</summary>
        private static void Place()
        {
            var layer = Layer();
            if (_bar == null || _bar.panel == null || _bar.hierarchy.parent != layer)
            {
                _bar?.RemoveFromHierarchy();
                _bar = AdminItemsUi.Row();
                _bar.name = "JondoAscendiaHud";
                _bar.style.position = new StyleEnum<Position>(Position.Absolute);
                Icons.Clear();
                foreach (string name in Buttons)
                {
                    var icon = new VisualElement();
                    icon.name = "JondoAscendia_" + name;
                    icon.style.width = new StyleLength(Size);
                    icon.style.height = new StyleLength(Size);
                    icon.style.marginRight = new StyleLength(Gap);
                    icon.style.flexShrink = new StyleFloat(0f);
                    icon.AddManipulator(new Clickable(AdminItemsUi.Do(() => Toggle(name))).Cast<IManipulator>());
                    Icons[name] = icon;
                    _bar.Add(icon);
                    Dress(name);
                }
                AdminItemsUi.KeepEvents(_bar);
                layer.hierarchy.Add(_bar);
            }

            var grid = _menu.worldBound;
            var at = layer.WorldToLocal(new Vector2(grid.xMin, grid.yMin));
            _bar.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            _bar.style.left = new StyleLength(at.x);
            _bar.style.top = new StyleLength(at.y - Size - Gap);
            Icons["ascension"].style.display = new StyleEnum<DisplayStyle>(_state.AscensionOn ? DisplayStyle.Flex : DisplayStyle.None);
            if (_panel != null)
            {
                // Its right edge kept inside the layer: the menu stands on the right of the screen.
                _panel.style.left = new StyleLength(Math.Max(0f, Math.Min(at.x, layer.layout.width - PanelWidth - Gap)));
                _panel.style.bottom = new StyleLength(layer.layout.height - at.y + Size + 2 * Gap);
            }
            if (_told) return;
            _told = true;
            MelonLogger.Msg($"[JondoFix] Ascendia buttons above the menu, at {at.x:0},{at.y - Size - Gap:0} of a layer {layer.name} of {layer.layout.width:0} x {layer.layout.height:0}.");
        }

        /// <summary>A button's picture, read again when its file changes.</summary>
        private static void Dress(string name)
        {
            if (!Icons.TryGetValue(name, out var icon)) return;
            string file = JondoFixMod.DataFile(Path.Combine("content", "ascendia", "icons", name + ".png"));
            if (!File.Exists(file)) { Plain(icon, name); return; }
            var written = File.GetLastWriteTimeUtc(file);
            bool known = Pictures.TryGetValue(name, out var had);
            if (!known || had.At != written)
            {
                var texture = new Texture2D(2, 2);
                try { if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(file))) texture = null; }
                catch (IOException) { return; } // Being written now: the next look reads it.
                if (texture != null) texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
                else MelonLogger.Warning($"[JondoFix] {file} is not a picture this can read: use a PNG.");
                if (known && had.Picture != null) UnityEngine.Object.Destroy(had.Picture);
                Pictures[name] = had = (written, texture);
            }
            if (had.Picture == null) Plain(icon, name);
            else icon.style.backgroundImage = new StyleBackground(had.Picture);
        }

        /// <summary>Without its picture a button is still there to press.</summary>
        private static void Plain(VisualElement icon, string name)
            => icon.style.backgroundColor = new StyleColor(name == "difficulty" ? new Color(0.80f, 0.58f, 0.14f) : new Color(0.16f, 0.36f, 0.80f));

        // ─── The panels ─────────────────────────────────────────────────────────────────

        private static void Toggle(string which)
        {
            bool shut = _open == which;
            ClosePanel();
            if (shut || _state == null) return;
            _open = which;
            _state.Said = "";
            Draw();
            Place();
            Ask("ascendia/hud");
        }

        private static void ClosePanel()
        {
            _panel?.RemoveFromHierarchy();
            _panel = null;
            _open = "";
            _drawn = "";
        }

        /// <summary>The open panel, drawn again only when what it says changed: a button replaced while pressed would lose the click.</summary>
        private static void Draw()
        {
            if (_open.Length == 0 || _bar == null) return;
            string now = string.Join("|", _open, _state.Said, _state.Difficulty, _state.Leaders, _state.Fighting, _state.Ascension,
                                     string.Join(",", _state.Difficulties));
            if (now == _drawn && _panel != null) return;
            _drawn = now;

            _panel?.RemoveFromHierarchy();
            var rim = _open == "difficulty" ? new Color(0.94f, 0.72f, 0.24f) : new Color(0.27f, 0.51f, 0.94f);
            _panel = Box(rim, PanelWidth);
            _panel.name = "JondoAscendiaPanel";

            Say(_open == "difficulty" ? "World difficulty" : "Ascension", rim, true);
            if (_open == "difficulty") DrawDifficulties();
            else DrawAscension(rim);
            AdminItemsUi.KeepEvents(_panel);
            _bar.hierarchy.parent.hierarchy.Add(_panel);
        }

        private static void DrawDifficulties()
        {
            foreach (var one in _state.Difficulties)
            {
                string text = string.Format(CultureInfo.InvariantCulture, "{0}: monsters x{1} health, x{2} damage; experience x{3}", one.Name, one.Life, one.Damage, one.Experience);
                string id = one.Id;
                _panel.Add(AdminItemsUi.FilterButton(text, id == _state.Difficulty, false, () => Ask("ascendia/difficulty", id)));
            }
            if (_state.Leaders.Length > 0) Say($"Your party fights at its leader's difficulty: {_state.Leaders}.", Color.white);
            if (_state.Fighting) Say("It cannot be changed during a fight.", Color.white);
            else if (_state.Said.Length > 0) Say(_state.Said, new Color(0.6f, 0.95f, 0.6f));
        }

        private static void DrawAscension(Color colour)
        {
            Say(_state.Ascension, Color.white);
            if (_state.Level < 0) return;
            var track = new VisualElement();
            track.style.height = new StyleLength(12f);
            track.style.marginTop = new StyleLength(8f);
            track.style.backgroundColor = new StyleColor(new Color(1f, 1f, 1f, 0.15f));
            var done = new VisualElement();
            done.style.height = new StyleLength(12f);
            done.style.width = new StyleLength(new Length(_state.Progress * 100f, LengthUnit.Percent));
            done.style.backgroundColor = new StyleColor(colour);
            track.Add(done);
            _panel.Add(track);
        }

        private static void Say(string text, Color colour, bool title = false) => Write(_panel, text, colour, title);

        private static void Write(VisualElement into, string text, Color colour, bool title = false)
        {
            var label = AdminItemsUi.Label(text, title);
            label.style.color = new StyleColor(colour);
            label.style.marginBottom = new StyleLength(title ? 10f : 4f);
            into.Add(label);
        }

        /// <summary>
        /// What the server told the player, one text at a time, longer the longer it is. A press closes it. Not
        /// over the menu but on its layer, so that it shows in fights too.
        /// </summary>
        private static void ShowNotices()
        {
            if (_notice != null && Time.realtimeSinceStartup < _noticeUntil && _notice.panel != null) return;
            _notice?.RemoveFromHierarchy();
            _notice = null;
            if (Notices.Count == 0) return;

            string text = Notices.Dequeue();
            var layer = Layer();
            _notice = Box(new Color(0.94f, 0.72f, 0.24f), NoticeWidth);
            _notice.name = "JondoAscendiaNotice";
            _notice.style.left = new StyleLength(Math.Max(0f, (layer.layout.width - NoticeWidth) / 2f));
            _notice.style.top = new StyleLength(layer.layout.height * 0.1f);
            Write(_notice, text, Color.white);
            _notice.AddManipulator(new Clickable(AdminItemsUi.Do(() => _noticeUntil = 0f)).Cast<IManipulator>());
            AdminItemsUi.KeepEvents(_notice);
            layer.hierarchy.Add(_notice);
            _noticeUntil = Time.realtimeSinceStartup + NoticeSeconds + text.Length / 40f;
        }

        private static VisualElement Box(Color rim, float width)
        {
            var box = new VisualElement();
            var style = box.style;
            style.position = new StyleEnum<Position>(Position.Absolute);
            style.width = new StyleLength(width);
            style.paddingLeft = style.paddingRight = style.paddingTop = style.paddingBottom = new StyleLength(16f);
            style.backgroundColor = new StyleColor(new Color(0.07f, 0.08f, 0.11f, 0.96f));
            style.borderTopLeftRadius = style.borderTopRightRadius = style.borderBottomLeftRadius = style.borderBottomRightRadius = new StyleLength(8f);
            style.borderLeftWidth = style.borderRightWidth = style.borderTopWidth = style.borderBottomWidth = new StyleFloat(2f);
            style.borderLeftColor = style.borderRightColor = style.borderTopColor = style.borderBottomColor = new StyleColor(rim);
            return box;
        }

        // ─── The server ─────────────────────────────────────────────────────────────────

        private static void Ask(string route, string difficulty = null)
        {
            _asking = true;
            _askedAt = Time.realtimeSinceStartup;
            var request = new Dictionary<string, object> { ["token"] = MonsterGroupTooltip.Token };
            if (difficulty != null) request["difficulty"] = difficulty;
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
                    if (trouble != null) MelonLogger.Warning($"[JondoFix] Ascendia buttons: {trouble}");
                    // A server from before the buttons has none; 409 is a character not in the world yet.
                    _off = code == 404;
                    if (state != null)
                    {
                        foreach (string text in state.Notices) Notices.Enqueue(text);
                        // What the choice was answered stays until the panel is closed.
                        if (state.Said.Length == 0 && _state != null) state.Said = _state.Said;
                        _state = state;
                    }
                    else if (difficulty != null && _state != null) _state.Said = "The server did not answer. Try again.";
                    if (_state != null) Draw();
                });
            });
        }

        private static State Read(string body)
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var ascension = root.GetProperty("ascension");
            return new State
            {
                Said = root.GetProperty("said").GetString() ?? "",
                Notices = root.GetProperty("notices").EnumerateArray().Select(n => n.GetString() ?? "").Where(n => n.Length > 0).ToList(),
                Fighting = root.GetProperty("fighting").GetBoolean(),
                Difficulty = root.GetProperty("difficulty").GetString() ?? "",
                Leaders = root.GetProperty("leaders").GetString() ?? "",
                Difficulties = root.GetProperty("difficulties").EnumerateArray().Select(d => (d.GetProperty("id").GetString(), d.GetProperty("name").GetString(),
                    d.GetProperty("life").GetDouble(), d.GetProperty("damage").GetDouble(), d.GetProperty("experience").GetDouble())).ToList(),
                AscensionOn = ascension.GetProperty("on").GetBoolean(),
                Level = ascension.GetProperty("level").GetInt32(),
                Progress = (float)ascension.GetProperty("progress").GetDouble(),
                Ascension = ascension.GetProperty("text").GetString() ?? "",
            };
        }
    }
}
