using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2CppCore.UILogic.NpcDialog;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The portrait of a character drawn for Ascendia over the client's own talk window, which has none: "talkFace" in
    /// characters.json. It stands on the box's top edge, on the left, and beside the box where the screen has no room above.
    /// </summary>
    /// <remarks>
    /// The bubble's own ancestors clip what leaves them, so the picture goes next to the bubble, in what the bubble moves in,
    /// and follows the box from there each frame. Where to put it was found by the NpcPortraits mod (ModSources).
    /// </remarks>
    internal static class AscendiaTalkFaces
    {
        private const string Mine = "JondoAscendiaTalkFace";
        /// <summary>In the window's own units; Tucked is what goes behind the box's top edge.</summary>
        private const float Side = 190f, Tucked = 6f, FromLeft = 12f, Apart = 8f;

        private static VisualElement _picture, _box, _bubble;
        private static string _name;
        /// <summary>The window may be laid out a little after its words are set.</summary>
        private static float _until;
        private static int _errors, _told;

        /// <summary>Each frame, after the client's.</summary>
        internal static void Tick()
        {
            if (_name == null) return;
            try
            {
                if (_picture == null)
                {
                    if (!Put() && Time.realtimeSinceStartup > _until)
                    {
                        Warn($"no talk window was found for {_name}");
                        Clear();
                    }
                    return;
                }
                // The window went, or another took its place.
                if (_box.panel == null || _picture.panel == null) Clear();
                else Place();
            }
            catch (Exception ex)
            {
                Warn(ex.Message);
                Clear();
            }
        }

        private static void Clear()
        {
            var picture = _picture;
            _picture = _box = _bubble = null;
            _name = null;
            try { picture?.RemoveFromHierarchy(); }
            catch (Exception ex) { Warn(ex.Message); }
        }

        private static bool Put()
        {
            var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
            for (int i = 0; i < documents.Length; i++)
            {
                var root = documents[i]?.TryCast<UIDocument>()?.rootVisualElement;
                var bubble = root == null ? null : UQueryExtensions.Q(root, "npcDialogBubble", (string)null);
                var box = bubble?.panel == null ? null : UQueryExtensions.Q(bubble, "ctr_dialog", (string)null);
                var host = bubble?.hierarchy.parent;
                if (box == null || host == null) continue;

                var picture = new VisualElement();
                picture.name = Mine;
                picture.pickingMode = PickingMode.Ignore;
                picture.style.position = new StyleEnum<Position>(Position.Absolute);
                picture.style.width = picture.style.height = new StyleLength(Side);
                // Behind the bubble, so that the box covers the foot of the picture. Unseen until it has its place.
                picture.style.visibility = new StyleEnum<Visibility>(Visibility.Hidden);
                host.Insert(Math.Max(0, host.IndexOf(bubble)), picture);
                AscendiaArt.Back(picture, _name, Color.clear);
                _picture = picture;
                _box = box;
                _bubble = bubble;
                Place();
                if (_told++ < 20) MelonLogger.Msg($"[JondoFix] {_name} over the talk window, in {host.name}.");
                return true;
            }
            return false;
        }

        private static void Place()
        {
            var host = _picture.hierarchy.parent;
            float wide = _box.resolvedStyle.width;
            var box = _box.worldBound;
            bool shown = host != null && wide > 1f && box.width > 1f && _bubble.resolvedStyle.display != DisplayStyle.None
                && _bubble.resolvedStyle.visibility == Visibility.Visible && _bubble.resolvedStyle.opacity > 0.5f;
            _picture.style.visibility = new StyleEnum<Visibility>(shown ? Visibility.Visible : Visibility.Hidden);
            if (!shown) return;

            float scale = box.width / wide;
            var screen = _box.panel.visualTree.worldBound;
            float x = box.xMin + FromLeft * scale, y = box.yMin - (Side - Tucked) * scale;
            if (y < screen.yMin)
            {
                y = box.yMin;
                x = box.xMin - (Side + Apart) * scale;
                if (x < screen.xMin) x = box.xMax + Apart * scale;
            }
            var at = host.WorldToLocal(new Vector2(x, y));
            _picture.style.left = new StyleLength(at.x);
            _picture.style.top = new StyleLength(at.y);
        }

        private static void Warn(string what)
        {
            if (_errors++ < 5) MelonLogger.Warning($"[JondoFix] Ascendia talk portrait: {what}");
        }

        /// <summary>Each line an NPC says; npcId is its actor's id.</summary>
        [HarmonyPatch(typeof(NpcDialog), "DisplayBubbleOnNpc")]
        internal static class LinePatch
        {
            private static void Postfix(long npcId)
            {
                try
                {
                    string name = AscendiaCharacters.TalkFaceOf(npcId);
                    if (name != null && name == _name && _picture?.panel != null) return;
                    Clear();
                    if (name == null || AscendiaArt.Picture(name) == null) return;
                    _name = name;
                    _until = Time.realtimeSinceStartup + 3f;
                }
                catch (Exception ex) { Warn(ex.Message); }
            }
        }

        [HarmonyPatch]
        internal static class ClosePatch
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                foreach (string name in new[] { "OnClose", "OnDisable", "Unload" })
                    if (AccessTools.DeclaredMethod(typeof(NpcDialog), name) is { } method) yield return method;
            }

            private static void Postfix()
            {
                Clear();
                AscendiaHud.TalkEnded();
            }
        }
    }
}
