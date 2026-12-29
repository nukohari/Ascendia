using System;
using HarmonyLib;
using Il2CppCore.UILogic.Components.ContextMenu;
using MelonLoader;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JondoFix
{
    /// <summary>
    /// The mouse on the map: no mark on the cell clicked to walk to, and a right click that never walks.
    /// </summary>
    /// <remarks>
    /// The client walks when the left button is let go over a cell, and opens the map's own menu (zoom,
    /// names, display) when the right one is. The owner's right clicks walked, which the client only does
    /// when it is told of a left button too: while the right one is down, or was let go a moment ago, the
    /// left one is not listened to. The first clicks are written to the log, to see what the client is told.
    /// </remarks>
    internal static class MapMouse
    {
        /// <summary>For how long after a right click a left one is taken for the same press, in seconds.</summary>
        private const float SamePress = 0.25f;
        private const int LoggedClicks = 200;

        private static bool _patched, _markHidden, _markFailed;
        private static float _rightAt = -10f;
        private static int _logged, _leftLogged;

        internal static void Tick()
        {
            if (!_patched) { _patched = true; Patch(); }

            try
            {
                // Put out of the scene rather than made invisible: Renderer.forceRenderingOff is not in this client.
                var mark = ClientNames.ClickMark();
                if (mark != null && mark.gameObject.activeSelf)
                {
                    mark.gameObject.SetActive(false);
                    if (!_markHidden) MelonLogger.Msg("[JondoFix] Map: the mark on the cell walked to is hidden.");
                    _markHidden = true;
                }
            }
            catch (Exception ex)
            {
                if (!_markFailed) MelonLogger.Warning($"[JondoFix] Map: the mark on the cell walked to is not hidden: {ex.Message}");
                _markFailed = true;
            }

            var mouse = Mouse.current;
            if (mouse == null) return;
            if (mouse.rightButton.isPressed || mouse.rightButton.wasReleasedThisFrame) _rightAt = Time.unscaledTime;
            // Left clicks alone are many: a few of them are enough, and they leave room for the right ones.
            bool rightLetGo = mouse.rightButton.wasReleasedThisFrame;
            if (rightLetGo || mouse.leftButton.wasReleasedThisFrame && _leftLogged++ < 40)
                Log($"let go: left {mouse.leftButton.wasReleasedThisFrame}, right {mouse.rightButton.wasReleasedThisFrame}, by {mouse.name}");
        }

        private static void Patch()
        {
            var harmony = new HarmonyLib.Harmony("jondo.mapmouse");
            if (ClientNames.CellUnderPointer.Length > 0)
            {
                try
                {
                    harmony.Patch(AccessTools.Method(typeof(Il2CppCore.World.InteractiveCellManager), ClientNames.CellUnderPointer),
                                  prefix: new HarmonyMethod(typeof(MapMouse).GetMethod(nameof(BeforeCell))));
                }
                catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Map: right clicks not guarded: {ex.Message}"); }
            }
            try
            {
                harmony.Patch(AccessTools.Method(typeof(DofusContextualMenuService), nameof(DofusContextualMenuService.DisplayMenu), new[] { typeof(DofusContextualMenu), typeof(Vector2) }),
                              prefix: new HarmonyMethod(typeof(MapMouse).GetMethod(nameof(BeforeMenu))));
            }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Map: menus not followed: {ex.Message}"); }
        }

        /// <summary>Whether the client may look at the cell under the pointer this frame: not when a right click is let go as a left one, nor while the mouse is on the window of another screen.</summary>
        public static bool BeforeCell()
        {
            if (AscendiaCapsule.PointerOver) return false;
            try
            {
                var mouse = Mouse.current;
                if (mouse == null || !mouse.leftButton.wasReleasedThisFrame) return true;
                bool right = mouse.rightButton.isPressed || mouse.rightButton.wasReleasedThisFrame || Time.unscaledTime - _rightAt < SamePress;
                if (right) Log("a left click that came with a right one was kept from walking");
                return !right;
            }
            catch { return true; }
        }

        public static void BeforeMenu() => Log("a menu opens");

        private static void Log(string what)
        {
            if (_logged++ < LoggedClicks) MelonLogger.Msg($"[JondoFix] Map mouse: {what}.");
        }
    }
}
