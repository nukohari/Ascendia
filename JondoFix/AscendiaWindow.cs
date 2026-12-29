using System;
using System.Collections.Generic;
using Il2CppCore.UILogic.Components.Figma;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// One of Ascendia's windows: the client's own window, with its frame, its title bar and its close button,
    /// on the layer the client opens its windows on. What is in it is its owner's, in <see cref="Body"/>.
    /// </summary>
    /// <remarks>
    /// It is dragged by its title bar and stays where it was left until the game is closed. A press on it is not
    /// also one on the map: the mouse guard of the admin's window (AdminItemsUi) counts these too.
    /// </remarks>
    internal sealed class AscendiaWindow
    {
        /// <summary>How much of a window stays on the screen, wherever it is dragged.</summary>
        private const float Kept = 80f;
        /// <summary>The height taken for the title bar should the client's not say its own.</summary>
        private const float BarHeight = 44f;

        private static readonly List<AscendiaWindow> Opened = new List<AscendiaWindow>();
        private static AscendiaWindow _dragged;
        /// <summary>Where on the window it was taken.</summary>
        private static Vector2 _grip;

        private readonly string _name, _title;
        private readonly float _width, _height;
        private WindowFigma _window;
        private Vector2? _left;

        internal AscendiaWindow(string name, string title, float width, float height)
        {
            _name = name;
            _title = title;
            _width = width;
            _height = height;
        }

        internal string Title => _title;

        internal VisualElement Body { get; private set; }

        internal bool IsOpen => _window != null && _window.panel != null;

        /// <summary>Opens it, empty. False where the client has no layer to open it on.</summary>
        internal bool Open()
        {
            Close();
            AdminItemsUi.InstallInputGuard();
            var layer = AdminItemsUi.FindLayer();
            if (layer == null) return false;

            var window = new WindowFigma(true, _title, "", true);
            window.showCloseButton = true;
            window.name = _name;
            window.style.position = new StyleEnum<Position>(Position.Absolute);
            window.style.width = new StyleLength(_width);
            window.style.height = new StyleLength(_height);
            float width = layer.resolvedStyle.width, height = layer.resolvedStyle.height;
            var at = _left ?? new Vector2(float.IsNaN(width) ? 600f : Math.Max(0f, (width - _width) / 2f),
                                          float.IsNaN(height) ? 240f : Math.Max(0f, (height - _height) / 2f));
            window.style.left = new StyleLength(at.x);
            window.style.top = new StyleLength(at.y);

            Body = new VisualElement();
            Body.style.flexGrow = new StyleFloat(1f);
            Body.style.paddingLeft = Body.style.paddingRight = new StyleLength(24f);
            Body.style.paddingTop = Body.style.paddingBottom = new StyleLength(18f);
            window.Add(Body);

            layer.Add(window);
            window.BringToFront();
            AdminItemsUi.KeepEvents(window);
            var close = window.header?.rightButton;
            if (close != null) close.add_Clicked(AdminItemsUi.Do(Close));
            _window = window;
            Opened.Add(this);
            return true;
        }

        internal void Close()
        {
            if (_dragged == this) _dragged = null;
            Opened.Remove(this);
            var window = _window;
            _window = null;
            Body = null;
            try { window?.RemoveFromHierarchy(); }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Closing the window {_name}: {ex.Message}"); }
        }

        /// <summary>Whether the pointer is on one of them.</summary>
        internal static bool PointerOver
        {
            get
            {
                foreach (var one in Opened)
                    if (one._window != null && AdminItemsUi.PanelPointer(one._window, out var at) && one._window.worldBound.Contains(at)) return true;
                return false;
            }
        }

        /// <summary>
        /// The dragging, every frame. The mouse is read here rather than from the title bar's events, which end at the
        /// window, and the window is put where it should be from where it is drawn: should the client move it too, it
        /// is not moved twice.
        /// </summary>
        internal static void Tick()
        {
            if (Opened.Count == 0) return;
            var button = UnityEngine.InputSystem.Mouse.current?.leftButton;
            if (button == null) return;
            if (button.wasPressedThisFrame) Take();
            if (_dragged == null) return;
            if (!button.isPressed || !_dragged.IsOpen) _dragged = null;
            else _dragged.Follow();
        }

        private static void Take()
        {
            _dragged = null;
            foreach (var one in Opened)
            {
                if (!one.IsOpen || !AdminItemsUi.PanelPointer(one._window, out var at)) continue;
                var bound = one._window.worldBound;
                if (!bound.Contains(at)) continue;
                // Of two under the pointer, the one that is drawn over the other.
                var hit = one._window.panel.Pick(at);
                while (hit != null && hit.Pointer != one._window.Pointer) hit = hit.hierarchy.parent;
                if (hit == null) continue;

                one._window.BringToFront();
                var header = one._window.header;
                float bar = header != null && header.worldBound.height > 4f ? header.worldBound.yMax : bound.yMin + BarHeight;
                var close = header?.rightButton;
                if (at.y > bar || (close != null && close.worldBound.Contains(at))) return;
                _grip = at - bound.position;
                _dragged = one;
                return;
            }
        }

        private void Follow()
        {
            var layer = _window.hierarchy.parent;
            if (layer == null || !AdminItemsUi.PanelPointer(_window, out var at)) return;
            var now = layer.WorldToLocal(_window.worldBound.position);
            var wanted = layer.WorldToLocal(at - _grip);
            wanted = new Vector2(Mathf.Clamp(wanted.x, Kept - _width, layer.layout.width - Kept), Mathf.Clamp(wanted.y, 0f, layer.layout.height - Kept));
            var left = new Vector2(_window.resolvedStyle.left, _window.resolvedStyle.top) + wanted - now;
            _window.style.left = new StyleLength(left.x);
            _window.style.top = new StyleLength(left.y);
            _left = wanted;
        }
    }
}
