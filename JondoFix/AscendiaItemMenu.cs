using System;
using HarmonyLib;
using Il2CppCore.UILogic.Components.ContextMenu;
using Il2CppCore.UILogic.Components.ContextMenu.ContextMenuFactory;
using Il2CppInterop.Runtime;
using MelonLoader;

namespace JondoFix
{
    /// <summary>
    /// "Recipe" in what a right click on an item offers, for the Dofus the Ascended Forge makes: it opens the forge's window
    /// on that Dofus (AscendiaForge.cs).
    /// </summary>
    /// <remarks>
    /// The client builds that menu in one place for the bag, the worn gear and wherever else an item stands
    /// (<c>ItemMenuMaker.CreateMenu</c>). Ours is put second, after "Equip": the last is "Destroy the item". Its icon is a struct
    /// of the client's: left out it is null here, and the call fails before it reaches the client.
    /// </remarks>
    internal static class AscendiaItemMenu
    {
        private static bool _patched, _said;
        private static int _failed;

        internal static void Tick()
        {
            if (_patched) return;
            _patched = true;
            try
            {
                new HarmonyLib.Harmony("jondo.itemmenu").Patch(
                    AccessTools.Method(typeof(ItemMenuMaker), nameof(ItemMenuMaker.CreateMenu)),
                    postfix: new HarmonyMethod(typeof(AscendiaItemMenu).GetMethod(nameof(AfterMenu))));
            }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Item menu: no recipes in it: {ex.Message}"); }
        }

        public static void AfterMenu(ItemMenuMaker __instance, DofusContextualMenu __result)
        {
            int id = 0;
            try
            {
                var item = __result == null || __instance?.m_item == null ? null : __instance.m_data;
                if (item == null) return;
                id = (int)item.id;
                string recipe = AscendiaHud.RecipeOf(id);
                if (recipe == null) return;
                int before = __result.menuItems?.Count ?? 0;
                __result.AppendDefaultItem("Recipe", DelegateSupport.ConvertDelegate<ContextMenuItem.ClickCallbackHandler.ClickCallback>(
                    new Action<ContextMenuItem.ContextMenuItemView>(_ => AscendiaHud.ShowRecipe(recipe))), asset: AdminItemsUi.NoIcon());
                if (!_said) MelonLogger.Msg($"[JondoFix] Item menu: a recipe was added for item {id}.");
                _said = true;
                // Where the list is not as expected it stays last.
                var items = __result.menuItems;
                if (items == null || before < 2 || items.Count != before + 1) return;
                var ours = items[before];
                items.Insert(1, ours);
                items.RemoveAt(before + 1);
            }
            catch (Exception ex)
            {
                // The client's own menu opens all the same.
                if (_failed++ < 5) MelonLogger.Warning($"[JondoFix] Item menu: the recipe was not added for item {id}: {ex}");
            }
        }
    }
}
