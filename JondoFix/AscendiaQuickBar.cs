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
    /// The quick-action bar (owner, 2026-12-28): a slim row of flat symbols on dark tiles, light blue while what they
    /// switch is on. It takes the character to its saved zaap, opens its bank, and switches loot mode, summon control,
    /// soul capture, the skipping of its turns and its readiness in fights. The server does it all and keeps what is on
    /// for each character (ControlApiQuickActions).
    /// </summary>
    internal static class AscendiaQuickBar
    {
        private sealed class One
        {
            public string Do, Name, Tells;
            public bool Switch;
            public VisualElement Tile;
        }

        private static readonly One[] Buttons =
        {
            new One { Do = "zaap", Name = "Go to your saved zaap", Tells = "Free, outside a fight" },
            new One { Do = "bank", Name = "Open your bank", Tells = "From anywhere, outside a fight" },
            new One { Do = "loot", Name = "Loot mode", Tells = "Gear drops at its lowest stats, so that it stacks", Switch = true },
            new One { Do = "summons", Name = "Summon control", Tells = "You play your summons' turns yourself", Switch = true },
            new One { Do = "souls", Name = "Automatic soul capture", Tells = "Souls are captured when you win, without the spell", Switch = true },
            new One { Do = "skip", Name = "Skip your turns", Tells = "Your turns in fights end by themselves", Switch = true },
            new One { Do = "ready", Name = "Automatic ready", Tells = "You are ready in fights without pressing it", Switch = true },
        };

        private static readonly Color Frame = new Color(0.086f, 0.094f, 0.114f, 0.96f), Dots = new Color(0.55f, 0.54f, 0.62f, 1f),
            Off = new Color(0.27f, 0.25f, 0.31f, 1f), Under = new Color(0.35f, 0.33f, 0.41f, 1f),
            On = new Color(0.20f, 0.65f, 0.95f, 1f), OnUnder = new Color(0.36f, 0.75f, 1f, 1f),
            Lit = new Color(0.49f, 0.84f, 1f, 1f), Faint = new Color(0.72f, 0.72f, 0.78f, 1f);
        private const float Between = 3f, Handle = 12f, Again = 5f, WhenOff = 60f, TipGap = 5f, TipHeight = 48f;

        private static readonly MovableBar Mover = new MovableBar("AscendiaQuickBar.json", First);
        /// <summary>What the server said is on; null until it has answered.</summary>
        private static HashSet<string> _on;
        private static VisualElement _bar, _tip;
        private static float _size, _askedAt = -WhenOff;
        private static bool _asking, _off;
        private static One _under;

        /// <summary>Until the player moves it: under the menu bar's own first place, whose two rows are above it.</summary>
        private static (float Left, float Top) First(float width, float height, float across, float along)
            => MenuBarPlaces.Inside(across - 180f - width, 2f * height + 14f, width, height, across, along);

        /// <summary>From the mod's OnUpdate, after the menu bar's.</summary>
        internal static void Tick()
        {
            Mover.Tick();
            if (_bar?.panel != null) Hover();
            if (Time.frameCount % 6 != 3) return;
            if (!AscendiaHud.InWorld || MonsterGroupTooltip.Token.Length == 0)
            {
                // The next character's switches are its own.
                _on = null;
                _askedAt = -WhenOff;
                Hide();
                return;
            }
            if (!_asking && Time.realtimeSinceStartup - _askedAt >= (_off ? WhenOff : Again)) Ask(null, false);
            if (_on == null || !AscendiaHud.Shown)
            {
                Hide();
                return;
            }
            var layer = AscendiaHud.Layer();
            float size = Mathf.Round(AscendiaHud.ButtonSize() * 0.88f);
            if (_bar == null || _bar.panel == null || _bar.hierarchy.parent != layer || _size != size)
            {
                // Not under the mouse that is pressing it.
                if (Mover.Held && _bar?.panel != null) return;
                Build(layer, size);
            }
            _bar.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            Mover.Stand();
        }

        private static void Hide()
        {
            if (_bar != null) _bar.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            Tip(null);
            _under = null;
        }

        private static void Build(VisualElement layer, float size)
        {
            Tip(null);
            _bar?.RemoveFromHierarchy();
            _size = size;
            float width = Handle + Buttons.Length * (size + Between), height = size + 2f * Between;
            _bar = new VisualElement();
            _bar.name = "JondoAscendiaQuickBar";
            _bar.style.position = new StyleEnum<Position>(Position.Absolute);
            _bar.style.width = new StyleLength(width);
            _bar.style.height = new StyleLength(height);
            _bar.style.backgroundColor = new StyleColor(Frame);
            AscendiaHud.Round(_bar, 5f);
            for (int i = 0; i < 6; i++)
                AscendiaHud.Piece(_bar, 3f + i % 2 * 4f, height / 2f - 7f + i / 2 * 6f, 2f, 2f).style.backgroundColor = new StyleColor(Dots);
            for (int i = 0; i < Buttons.Length; i++)
            {
                var one = Buttons[i];
                one.Tile = AscendiaHud.Piece(_bar, Handle + i * (size + Between), Between, size, size);
                one.Tile.name = "JondoQuick_" + one.Do;
                one.Tile.pickingMode = PickingMode.Position;
                AscendiaHud.Round(one.Tile, 4f);
                float edge = Mathf.Round(size * 0.14f);
                AscendiaArt.Back(AscendiaHud.Piece(one.Tile, edge, edge, size - 2f * edge, size - 2f * edge), "quick_" + one.Do, Faint);
                one.Tile.AddManipulator(new Clickable(AdminItemsUi.Do(() => { if (!Mover.Dragged) Press(one); })).Cast<IManipulator>());
                Dress(one);
            }
            AdminItemsUi.KeepEvents(_bar);
            layer.hierarchy.Add(_bar);
            Mover.Hold(_bar, width, height);
            MelonLogger.Msg($"[JondoFix] Quick-action bar: {Buttons.Length} buttons of {size:0} on {layer.name}.");
        }

        private static bool IsOn(One one) => one.Switch && _on?.Contains(one.Do) == true;

        private static void Dress(One one)
        {
            bool on = IsOn(one), under = one == _under;
            AscendiaArt.Back(one.Tile, on ? under ? "quick_tile_on_hover" : "quick_tile_on" : under ? "quick_tile_hover" : "quick_tile",
                on ? under ? OnUnder : On : under ? Under : Off);
        }

        private static void Press(One one)
        {
            if (_asking && _pressed || _on == null) return;
            bool on = one.Switch && !IsOn(one);
            if (one.Switch)
            {
                // Lit at once; the server's answer says how it really is.
                if (on) _on.Add(one.Do);
                else _on.Remove(one.Do);
                Dress(one);
                if (_under == one) Tip(one);
            }
            Ask(one.Do, on);
        }

        /// <summary>Whether what is being asked is a press, not the look every few seconds.</summary>
        private static bool _pressed;
        /// <summary>One more for each question: an answer to an earlier one is out of date.</summary>
        private static int _question;

        private static void Ask(string what, bool on)
        {
            int question = ++_question;
            _asking = true;
            _pressed = what != null;
            _askedAt = Time.realtimeSinceStartup;
            var request = new Dictionary<string, object> { ["token"] = MonsterGroupTooltip.Token };
            if (what != null) (request["do"], request["on"]) = (what, on ? 1 : 0);
            Task.Run(async () =>
            {
                var (code, body) = await AdminItemsUi.PostAsync("ascendia/quick", request);
                HashSet<string> now = null;
                try
                {
                    if (code == 200)
                    {
                        using var answer = JsonDocument.Parse(body);
                        now = answer.RootElement.GetProperty("on").EnumerateArray().Select(s => s.GetString()).ToHashSet();
                    }
                }
                catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Quick-action bar: {ex.Message}"); }
                AscendiaHud.ToUnity.Enqueue(() =>
                {
                    if (question != _question) return;
                    _asking = _pressed = false;
                    // A server from before the bar has none.
                    _off = code == 404;
                    if (_off) _on = null;
                    if (what != null && now == null)
                    {
                        MelonLogger.Warning($"[JondoFix] Quick-action bar: \"{what}\" was answered {code}.");
                        // How it really is, at the next look.
                        _askedAt = -WhenOff;
                    }
                    if (now == null || _on != null && _on.SetEquals(now)) return;
                    _on = now;
                    if (_bar?.panel == null) return;
                    foreach (var one in Buttons) Dress(one);
                    if (_under != null) Tip(_under);
                });
            });
        }

        // ─── Under the mouse ────────────────────────────────────────────────────────────

        /// <summary>The button the mouse is on lights up and says what it does.</summary>
        private static void Hover()
        {
            One now = null;
            if (!Mover.Dragging && _bar.resolvedStyle.display != DisplayStyle.None && AdminItemsUi.PanelPointer(_bar, out var at) && _bar.worldBound.Contains(at))
                for (var hit = _bar.panel.Pick(at); hit != null && now == null; hit = hit.hierarchy.parent)
                    now = Buttons.FirstOrDefault(b => b.Tile != null && b.Tile.Pointer == hit.Pointer);
            if (now == _under) return;
            var before = _under;
            _under = now;
            if (before != null) Dress(before);
            if (now != null) Dress(now);
            Tip(now);
        }

        private static void Tip(One one)
        {
            _tip?.RemoveFromHierarchy();
            _tip = null;
            if (one == null || _bar?.panel == null) return;
            var layer = AdminItemsUi.FindLayer() ?? AscendiaHud.Layer();
            Rect tile = one.Tile.worldBound, bar = _bar.worldBound;
            Vector2 from = layer.WorldToLocal(new Vector2(tile.xMin, bar.yMin)), to = layer.WorldToLocal(new Vector2(tile.xMax, bar.yMax));
            _tip = new VisualElement();
            _tip.name = "JondoQuickTip";
            _tip.pickingMode = PickingMode.Ignore;
            _tip.style.position = new StyleEnum<Position>(Position.Absolute);
            _tip.style.height = new StyleLength(TipHeight);
            _tip.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            _tip.style.paddingLeft = _tip.style.paddingRight = new StyleLength(11f);
            _tip.style.backgroundColor = new StyleColor(new Color(0.047f, 0.047f, 0.07f, 0.96f));
            AscendiaHud.Round(_tip, 5f);
            AscendiaHud.Line(_tip, one.Switch ? $"{one.Name}: {(IsOn(one) ? "on" : "off")}" : one.Name, 16f, IsOn(one) ? Lit : Color.white);
            AscendiaHud.Line(_tip, one.Tells, 13f, Faint);
            if (from.x > layer.layout.width / 2f) _tip.style.right = new StyleLength(layer.layout.width - to.x);
            else _tip.style.left = new StyleLength(from.x);
            _tip.style.top = new StyleLength(to.y + TipHeight + 2f * TipGap > layer.layout.height ? from.y - TipHeight - TipGap : to.y + TipGap);
            layer.Add(_tip);
            _tip.BringToFront();
        }
    }
}
