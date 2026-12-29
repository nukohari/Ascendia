using System;
using System.Collections.Generic;
using Il2CppCore.UILogic.Components.Figma;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The client's widget bar in the look of the menu bar: dark tiles, and a coloured picture over each flat symbol. The
    /// buttons stay the client's own. Without its picture (widget_*.png, see AscendiaArt) one keeps its symbol.
    /// </summary>
    internal static class AscendiaWidgets
    {
        private const string Mine = "JondoWidgetPicture";
        /// <summary>The client's buttons, by the names of their elements; the picture's name follows from it.</summary>
        private static readonly string[] Names = { "treasureHunt", "breach", "party", "alteration", "xp", "quests", "map", "emote", "chat", "player", "spells", "modules", "items" };
        private static readonly Color Frame = new Color(0.086f, 0.094f, 0.114f, 0.96f), On = new Color(0.165f, 0.145f, 0.231f, 1f), Off = new Color(0.125f, 0.115f, 0.165f, 1f);

        private sealed class One
        {
            public DofusToggleButtonCustom Button;
            public VisualElement Picture;
            public string Name;
        }

        private static readonly List<One> Found = new List<One>();
        private static VisualElement _bar;
        private static int _art = -1;
        private static bool _off;

        /// <summary>From the mod's OnUpdate.</summary>
        internal static void Tick()
        {
            if (_off || Time.frameCount % 10 != 5) return;
            try
            {
                if (_bar == null || _bar.panel == null)
                {
                    if (Time.frameCount % 60 != 5) return;
                    Find();
                    if (_bar == null) return;
                }
                bool drawn = _art != AscendiaArt.Version;
                _art = AscendiaArt.Version;
                foreach (var one in Found) Show(one, drawn);
            }
            catch (Exception ex)
            {
                _off = true;
                MelonLogger.Warning($"[JondoFix] Widget bar: it keeps the client's look: {ex.Message}");
            }
        }

        private static void Find()
        {
            _bar = null;
            Found.Clear();
            _art = -1;
            var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
            for (int i = 0; i < documents.Length && _bar == null; i++)
            {
                var root = documents[i]?.TryCast<UIDocument>()?.rootVisualElement;
                if (root != null) _bar = UQueryExtensions.Q(root, "ctr_widgetMenu", (string)null);
            }
            if (_bar == null) return;
            _bar.style.backgroundColor = new StyleColor(Frame);
            foreach (string name in Names)
            {
                var button = UQueryExtensions.Q(_bar, "tg_" + name, (string)null)?.TryCast<DofusToggleButtonCustom>();
                if (button == null) continue;
                // It may be the same bar, back from another screen.
                UQueryExtensions.Q(button, Mine, (string)null)?.RemoveFromHierarchy();
                var picture = new VisualElement();
                picture.name = Mine;
                picture.pickingMode = PickingMode.Ignore;
                picture.style.position = new StyleEnum<Position>(Position.Absolute);
                picture.style.left = picture.style.right = picture.style.top = picture.style.bottom = new StyleLength(3f);
                button.hierarchy.Add(picture);
                Found.Add(new One { Button = button, Picture = picture, Name = "widget_" + name.ToLowerInvariant() });
            }
            MelonLogger.Msg($"[JondoFix] Widget bar: {Found.Count} button(s) in the menu bar's look.");
        }

        private static void Show(One one, bool drawn)
        {
            bool has = AscendiaArt.Picture(one.Name) != null, on = one.Button.isOn, enabled = one.Button.enabledInHierarchy;
            if (drawn && has) AscendiaArt.Back(one.Picture, one.Name, Color.clear);
            one.Picture.style.display = new StyleEnum<DisplayStyle>(has ? DisplayStyle.Flex : DisplayStyle.None);
            one.Picture.style.opacity = new StyleFloat(!enabled ? 0.25f : on ? 1f : 0.5f);
            // The client's symbol under it, and the tile it is on. They are made anew when the button changes.
            var tile = new StyleColor(on ? On : Off);
            one.Button.style.backgroundColor = tile;
            var inner = one.Button.m_container;
            if (inner != null) inner.style.backgroundColor = tile;
            var symbol = one.Button.m_iconContent;
            if (symbol != null) symbol.style.opacity = has ? new StyleFloat(0f) : new StyleFloat(StyleKeyword.Null);
        }
    }
}
