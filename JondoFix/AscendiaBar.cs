using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using HarmonyLib;
using Il2CppCore.Services.UI.MainMenu;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The menu bar: Ascendia's buttons and all those of the client's own menu, in two rows on dark tiles, where the
    /// player drags it.
    /// </summary>
    /// <remarks>
    /// The client's menu shows few of its buttons and lays them out itself, so it is not bent into this shape: it goes on
    /// living beside the screen, and each of its entries is drawn here with the client's own picture and does what the
    /// client has it do. Where its entries are not known, it stays as it is and the bar has Ascendia's buttons alone.
    /// The place is kept in UserData/AscendiaBar.json.
    /// </remarks>
    internal static partial class AscendiaHud
    {
        private static readonly Color Frame = new Color(0.086f, 0.094f, 0.114f, 0.96f), Tile = new Color(0.165f, 0.145f, 0.231f, 1f),
            TileLit = new Color(0.30f, 0.26f, 0.44f, 1f), TileUnder = new Color(0.24f, 0.21f, 0.35f, 1f), Dots = new Color(0.55f, 0.54f, 0.62f, 1f);
        /// <summary>How far beside the screen the client's own menu stands, and how far the mouse goes before a press is a drag.</summary>
        private const float Beside = 20000f, Still = 6f;
        /// <summary>Before the number of an entry of the client's menu, in the names of the buttons.</summary>
        private const string Native = "menu:";

        private sealed class Kept
        {
            public float? Left { get; set; }
            public float? Top { get; set; }
        }

        private static Kept _kept;
        private static BannerMenu _banner;
        private static VisualElement _putAway;
        private static readonly Dictionary<string, Il2Cpp.lr> Entries = new Dictionary<string, Il2Cpp.lr>();
        /// <summary>The buttons there are, as they were last built.</summary>
        private static string _built = "";
        private static bool _held, _dragging, _dragged, _entriesOff;
        private static Vector2 _pressedAt, _grip;

        internal static void Banner(BannerMenu menu) => _banner = menu;

        internal static void NoBanner(BannerMenu menu)
        {
            if (_banner != null && menu != null && _banner.Pointer == menu.Pointer) _banner = null;
        }

        // ─── The client's own entries ───────────────────────────────────────────────────

        /// <summary>The entries the client's menu has now, in the player's order. None where they cannot be read.</summary>
        private static List<string> ReadEntries()
        {
            Entries.Clear();
            var names = new List<string>();
            if (_entriesOff || _banner == null) return names;
            try
            {
                var found = new List<Il2Cpp.lr>();
                var list = _banner.ShownEntries();
                for (int i = 0; list != null && i < list.Count; i++)
                    if (list[i] != null) found.Add(list[i]);
                foreach (var entry in found.OrderBy(e => e.Order()))
                {
                    string name = Native + entry.Id();
                    if (Entries.TryAdd(name, entry)) names.Add(name);
                }
            }
            catch (Exception ex)
            {
                _entriesOff = true;
                Entries.Clear();
                names.Clear();
                MelonLogger.Warning($"[JondoFix] Menu bar: the client's entries cannot be read, its own menu stays: {ex.Message}");
            }
            return names;
        }

        /// <summary>The client's menu beside the screen while its entries are here, and back when they are not.</summary>
        private static void PutAway(bool away)
        {
            var window = away ? _banner?.MenuWindow() : null;
            if (_putAway != null && (window == null || window.Pointer != _putAway.Pointer))
            {
                try { _putAway.style.translate = new StyleTranslate(StyleKeyword.Null); }
                catch { }
                _putAway = null;
            }
            if (window == null || _putAway != null) return;
            // Moved in the drawing alone: the client still finds it shown, and where it left it.
            window.style.translate = new StyleTranslate(new Translate(new Length(-Beside), new Length(0f), 0f));
            _putAway = window;
        }

        private static void PressEntry(string name)
        {
            if (!Entries.TryGetValue(name, out var entry) || !entry.IsOn()) return;
            if (entry.Flashes()) _banner?.StopFlash(entry);
            entry.Press();
        }

        /// <summary>The client's picture of an entry, in a tile of the client's own that loads it.</summary>
        private static VisualElement EntryPicture(Il2Cpp.lr entry, float size)
        {
            var tile = new Il2CppCore.UILogic.Components.Slots.Tile();
            tile.pickingMode = PickingMode.Ignore;
            tile.style.position = new StyleEnum<Position>(Position.Absolute);
            tile.style.left = tile.style.top = new StyleLength(size * 0.07f);
            tile.style.width = tile.style.height = new StyleLength(size * 0.86f);
            tile.imgAddress = entry.PictureAddress();
            return tile;
        }

        // ─── The bar ────────────────────────────────────────────────────────────────────

        /// <summary>The size of the client's buttons, which has an option for larger ones.</summary>
        private static float ButtonSize()
        {
            var slots = new List<Rect>();
            Slots(_menu, slots);
            return slots.Count > 0 ? Mathf.Clamp(slots[0].width, 28f, 64f) : 36f;
        }

        private static void Build(VisualElement layer, List<List<string>> groups, float size)
        {
            _bar?.RemoveFromHierarchy();
            _bar = new VisualElement();
            _bar.name = "JondoAscendiaHud";
            _bar.style.position = new StyleEnum<Position>(Position.Absolute);
            Round(_bar, 5f);
            AscendiaArt.Back(_bar, "menu_box", Frame);
            Tiles.Clear();
            Icons.Clear();
            Shadows.Clear();
            Glows.Clear();

            const float between = 3f;
            var (places, width, height) = MenuBarPlaces.Lay(groups.Select(g => g.Count).ToList(), size, between);
            _bar.style.width = new StyleLength(width);
            _bar.style.height = new StyleLength(height);
            for (int i = 0; i < 8; i++)
            {
                var dot = Piece(_bar, 4f + i % 2 * 4f, height / 2f - 11f + i / 2 * 6f, 2f, 2f);
                dot.style.backgroundColor = new StyleColor(Dots);
            }

            for (int g = 0; g < groups.Count; g++)
                for (int i = 0; i < groups[g].Count; i++)
                {
                    string name = groups[g][i];
                    var tile = Piece(_bar, places[g][i].Left, places[g][i].Top, size, size);
                    tile.pickingMode = PickingMode.Position;
                    tile.name = "JondoAscendia_" + name;
                    Round(tile, 4f);
                    Tiles[name] = tile;
                    if (Entries.TryGetValue(name, out var entry))
                    {
                        tile.Add(EntryPicture(entry, size));
                        tile.AddManipulator(new Clickable(AdminItemsUi.Do(() => { if (!_dragged) PressEntry(name); })).Cast<IManipulator>());
                        continue;
                    }
                    Shadows[name] = ShadowLayers.Select(s =>
                    {
                        var shadow = Piece(tile, 2f, 2f + s.Lower, size - 4f, size - 4f);
                        shadow.style.unityBackgroundImageTintColor = new StyleColor(new Color(0f, 0f, 0f, s.Dark));
                        return shadow;
                    }).ToArray();
                    Icons[name] = Piece(tile, 2f, 2f, size - 4f, size - 4f);
                    tile.AddManipulator(new Clickable(AdminItemsUi.Do(() => { if (!_dragged) Toggle(name); })).Cast<IManipulator>());
                    Dress(name);
                }
            AdminItemsUi.KeepEvents(_bar);
            layer.hierarchy.Add(_bar);
            MelonLogger.Msg($"[JondoFix] Menu bar: {string.Join(" + ", groups.Select(g => g.Count))} buttons of {size:0}, {width:0} x {height:0} on {layer.name} of {layer.layout.width:0} x {layer.layout.height:0}.");
        }

        private static VisualElement Piece(VisualElement into, float left, float top, float width, float height)
        {
            var piece = new VisualElement();
            piece.pickingMode = PickingMode.Ignore;
            piece.style.position = new StyleEnum<Position>(Position.Absolute);
            piece.style.left = new StyleLength(left);
            piece.style.top = new StyleLength(top);
            piece.style.width = new StyleLength(width);
            piece.style.height = new StyleLength(height);
            into.Add(piece);
            return piece;
        }

        /// <summary>The bar on the layer of the interface that holds the client's menu, under its windows, with the buttons there are now.</summary>
        private static void Place()
        {
            var layer = Layer();
            var own = Buttons.Where(n => n switch { "ascension" => _state.AscensionOn, "spells" => _state.SpellsOn, Dungeons => _state.DungeonsOn, _ => true }).ToList();
            var groups = new List<List<string>> { own, ReadEntries() };
            float size = ButtonSize();
            string wanted = size + "|" + string.Join(",", groups.SelectMany(g => g));
            if (_bar == null || _bar.panel == null || _bar.hierarchy.parent != layer || _built != wanted)
            {
                // Not under the mouse that is pressing it.
                if (_held && _bar?.panel != null) return;
                Build(layer, groups, size);
                _built = wanted;
            }
            PutAway(Entries.Count > 0);

            foreach (string name in groups.SelectMany(g => g))
            {
                bool lit = name == Screens ? AscendiaCapsule.IsOpen : Windows.TryGetValue(name, out var window) && window.IsOpen;
                Light(Tiles[name], lit ? "menu_tile_open" : "menu_tile", lit ? TileLit : Tile, "menu_tile_hover", TileUnder);
                if (Entries.TryGetValue(name, out var entry)) Flash(Tiles[name], entry.Flashes());
                else Glow(name, !lit);
            }
            _bar.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            if (!_dragging) Stand(null);
        }

        /// <summary>The gold edge of a button the client has something new behind.</summary>
        private static void Flash(VisualElement tile, bool on)
        {
            var edge = new StyleColor(new Color(Gold.r, Gold.g, Gold.b, 0.6f + 0.4f * Mathf.Sin(Time.realtimeSinceStartup * 4f)));
            tile.style.borderLeftWidth = tile.style.borderRightWidth = tile.style.borderTopWidth = tile.style.borderBottomWidth = new StyleFloat(on ? 2f : 0f);
            tile.style.borderLeftColor = tile.style.borderRightColor = tile.style.borderTopColor = tile.style.borderBottomColor = edge;
        }

        /// <summary>How well a button is seen, when the tutorial does not dim it: less when it cannot be pressed.</summary>
        private static float Seen(string name)
            => name == Home && _state?.Fighting == true || Entries.TryGetValue(name, out var entry) && !entry.IsOn() ? 0.4f : 1f;

        // ─── Dragging it ────────────────────────────────────────────────────────────────

        /// <summary>Puts the bar where it is asked, or where it was left, and always whole on the screen.</summary>
        private static void Stand(Vector2? at)
        {
            var layer = _bar.hierarchy.parent;
            float across = layer.layout.width, along = layer.layout.height, width = _bar.style.width.value.value, height = _bar.style.height.value.value;
            if (!(across > 100f) || !(along > 100f)) return;
            LoadPlace();
            var (left, top) = at != null ? MenuBarPlaces.Inside(at.Value.x, at.Value.y, width, height, across, along)
                : _kept.Left != null && _kept.Top != null ? MenuBarPlaces.Inside(_kept.Left.Value, _kept.Top.Value, width, height, across, along)
                : MenuBarPlaces.First(width, height, across, along);
            _bar.style.left = new StyleLength(left);
            _bar.style.top = new StyleLength(top);
            // Kept as it was asked for by the hand alone: a smaller window for a while does not move it for good.
            if (at != null) (_kept.Left, _kept.Top) = (left, top);
        }

        /// <summary>
        /// Every frame. The bar is taken by its handle, by the room between the buttons or by a button; the mouse is read
        /// here, since its events end at the button it was pressed on.
        /// </summary>
        private static void TickBar()
        {
            var button = UnityEngine.InputSystem.Mouse.current?.leftButton;
            if (button == null || _bar?.panel == null) { _held = _dragging = false; return; }
            if (button.wasPressedThisFrame)
            {
                _held = _dragging = _dragged = false;
                if (_bar.style.display.value != DisplayStyle.None && AdminItemsUi.PanelPointer(_bar, out var at) && _bar.worldBound.Contains(at))
                {
                    var hit = _bar.panel.Pick(at);
                    while (hit != null && hit.Pointer != _bar.Pointer) hit = hit.hierarchy.parent;
                    if (hit != null) (_held, _pressedAt, _grip) = (true, at, at - _bar.worldBound.position);
                }
            }
            if (!_held) return;
            if (!button.isPressed)
            {
                if (_dragging) SavePlace();
                _held = _dragging = false;
                return;
            }
            if (!AdminItemsUi.PanelPointer(_bar, out var now)) return;
            if (!_dragging && (now - _pressedAt).magnitude < Still) return;
            if (!_dragging) Tip(null);
            _dragging = _dragged = true;
            Stand(_bar.hierarchy.parent.WorldToLocal(now - _grip));
        }

        private static string PlaceFile => Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "AscendiaBar.json");

        private static void LoadPlace()
        {
            if (_kept != null) return;
            _kept = new Kept();
            try { if (File.Exists(PlaceFile)) _kept = JsonSerializer.Deserialize<Kept>(File.ReadAllText(PlaceFile)) ?? _kept; }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Menu bar: its place could not be read: {ex.Message}"); }
        }

        private static void SavePlace()
        {
            try { File.WriteAllText(PlaceFile, JsonSerializer.Serialize(_kept)); }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Menu bar: its place could not be kept: {ex.Message}"); }
        }
    }

    [HarmonyPatch(typeof(BannerMenu), nameof(BannerMenu.OnEnable))]
    internal static class MenuBarEnters
    {
        private static void Postfix(BannerMenu __instance) => AscendiaHud.Banner(__instance);
    }

    [HarmonyPatch(typeof(BannerMenu), nameof(BannerMenu.OnDisable))]
    internal static class MenuBarLeaves
    {
        private static void Prefix(BannerMenu __instance) => AscendiaHud.NoBanner(__instance);
    }
}
