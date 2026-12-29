using System;
using HarmonyLib;
using Il2CppCore.UILogic.Components.Figma;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The face of a character drawn for Ascendia in the trade window and in the shop for kamas. The client draws one from the look of the NPC's
    /// template, which is somebody else: the character's picture ("face" in characters.json) takes its place.
    /// </summary>
    /// <remarks>
    /// The client's own figure is only made invisible, since it is drawn a moment after this. The window can be used again for
    /// somebody else, so what was done to a portrait is undone each time one is prepared.
    /// </remarks>
    [HarmonyPatch(typeof(Il2CppCore.UILogic.ExchangeUI.ExchangeUI), "InitPortrait")]
    internal static class AscendiaFaces
    {
        private const string Mine = "JondoAscendiaFace";

        private static int _errors;

        private static void Postfix(long actorId, EntityPortrait portrait) => Dress(actorId, portrait, "trade window");

        // ─── The shop ───

        private static long _seller;

        /// <summary>The shop opens on a seller, or shows itself again (null).</summary>
        internal static void ShopShown(long? seller, VisualElement window)
        {
            try
            {
                if (seller != null) _seller = seller.Value;
                var portrait = NativeShop.FindNode(window, "ed_npc", 0)?.TryCast<EntityPortrait>();
                if (portrait != null) Dress(_seller, portrait, "shop");
                else if (seller != null && AscendiaCharacters.FaceOf(_seller) != null) MelonLogger.Msg("[JondoFix] The shop has no portrait yet.");
            }
            catch (Exception ex) { if (_errors++ < 5) MelonLogger.Warning($"[JondoFix] Ascendia faces: {ex.Message}"); }
        }

        private static void Dress(long actorId, EntityPortrait portrait, string where)
        {
            try
            {
                if (portrait == null) return;
                NativeShop.FindNode(portrait, Mine, 0)?.RemoveFromHierarchy();
                VisualElement figure = NativeShop.FindNode(portrait, "ed_entity", 0), flat = NativeShop.FindNode(portrait, "entityImage", 0);
                string name = AscendiaCharacters.FaceOf(actorId);
                bool ours = name != null && AscendiaArt.Picture(name) != null;
                foreach (var own in new[] { figure, flat })
                    if (own != null) own.style.visibility = ours ? new StyleEnum<Visibility>(Visibility.Hidden) : new StyleEnum<Visibility>(StyleKeyword.Null);
                if (!ours) return;

                var face = new VisualElement();
                face.name = Mine;
                face.pickingMode = PickingMode.Ignore;
                face.style.position = new StyleEnum<Position>(Position.Absolute);
                face.style.left = face.style.right = face.style.top = face.style.bottom = new StyleLength(0f);
                AscendiaArt.Back(face, name, Color.clear);
                // Beside the figure, so that the portrait's frame stays over it.
                var place = figure?.parent;
                if (place != null) place.Insert(place.IndexOf(figure) + 1, face);
                else
                {
                    // Over whatever is there, which was not found to be hidden.
                    face.style.backgroundColor = new StyleColor(new Color(0.09f, 0.10f, 0.16f, 1f));
                    portrait.Add(face);
                }
                MelonLogger.Msg($"[JondoFix] {name} in the {where}, {(place != null ? "beside " + figure.name + " in " + place.name : "over the portrait")}.");
            }
            catch (Exception ex) { if (_errors++ < 5) MelonLogger.Warning($"[JondoFix] Ascendia faces: {ex.Message}"); }
        }
    }
}
