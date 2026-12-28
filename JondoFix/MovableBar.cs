using System;
using System.IO;
using System.Text.Json;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// A bar of buttons the player drags by any part of it, whole on the screen always, whose place is kept in a file of
    /// UserData. Its owner builds the element, gives it with <see cref="Hold"/>, and calls <see cref="Tick"/> every frame.
    /// </summary>
    /// <remarks>
    /// A press that became a drag must press no button: the buttons ask <see cref="Dragged"/> first. The mouse is read
    /// here, since its events end at the button it was pressed on.
    /// </remarks>
    internal sealed class MovableBar
    {
        /// <summary>How far the mouse goes before a press is a drag.</summary>
        private const float Still = 6f;

        private sealed class Kept
        {
            public float? Left { get; set; }
            public float? Top { get; set; }
        }

        private readonly string _file;
        private readonly Func<float, float, float, float, (float Left, float Top)> _first;
        private Kept _kept;
        private VisualElement _bar;
        private float _width, _height;
        private Vector2 _pressedAt, _grip;

        /// <param name="file">The name of its file in UserData.</param>
        /// <param name="first">Where it stands until it is moved: from its width and height, and those of the interface.</param>
        internal MovableBar(string file, Func<float, float, float, float, (float Left, float Top)> first)
        {
            _file = file;
            _first = first;
        }

        /// <summary>Whether the mouse is pressed on it, whether it is being moved, and whether the last press moved it.</summary>
        internal bool Held { get; private set; }
        internal bool Dragging { get; private set; }
        internal bool Dragged { get; private set; }

        /// <summary>The element it is now, already on its layer, absolute, and how large it is.</summary>
        internal void Hold(VisualElement bar, float width, float height)
        {
            (_bar, _width, _height) = (bar, width, height);
            Held = Dragging = false;
            Stand();
        }

        /// <summary>Puts it where it was left; again now and then, since the interface's size can change.</summary>
        internal void Stand()
        {
            if (!Dragging) Put(null);
        }

        private void Put(Vector2? at)
        {
            var layer = _bar?.hierarchy.parent;
            if (layer == null) return;
            float across = layer.layout.width, along = layer.layout.height;
            if (!(across > 100f) || !(along > 100f)) return;
            Load();
            var (left, top) = at != null ? MenuBarPlaces.Inside(at.Value.x, at.Value.y, _width, _height, across, along)
                : _kept.Left != null && _kept.Top != null ? MenuBarPlaces.Inside(_kept.Left.Value, _kept.Top.Value, _width, _height, across, along)
                : _first(_width, _height, across, along);
            _bar.style.left = new StyleLength(left);
            _bar.style.top = new StyleLength(top);
            // Kept as the hand left it alone: a smaller window for a while does not move it for good.
            if (at != null) (_kept.Left, _kept.Top) = (left, top);
        }

        internal void Tick()
        {
            var button = UnityEngine.InputSystem.Mouse.current?.leftButton;
            if (button == null || _bar?.panel == null)
            {
                Held = Dragging = false;
                return;
            }
            if (button.wasPressedThisFrame)
            {
                Held = Dragging = Dragged = false;
                if (_bar.resolvedStyle.display != DisplayStyle.None && AdminItemsUi.PanelPointer(_bar, out var at) && _bar.worldBound.Contains(at))
                {
                    var hit = _bar.panel.Pick(at);
                    while (hit != null && hit.Pointer != _bar.Pointer) hit = hit.hierarchy.parent;
                    if (hit != null) (Held, _pressedAt, _grip) = (true, at, at - _bar.worldBound.position);
                }
            }
            if (!Held) return;
            if (!button.isPressed)
            {
                if (Dragging) Save();
                Held = Dragging = false;
                return;
            }
            if (!AdminItemsUi.PanelPointer(_bar, out var now) || !Dragging && (now - _pressedAt).magnitude < Still) return;
            Dragging = Dragged = true;
            Put(_bar.hierarchy.parent.WorldToLocal(now - _grip));
        }

        private string FilePath => Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, _file);

        private void Load()
        {
            if (_kept != null) return;
            _kept = new Kept();
            try { if (File.Exists(FilePath)) _kept = JsonSerializer.Deserialize<Kept>(File.ReadAllText(FilePath)) ?? _kept; }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] {_file} could not be read: {ex.Message}"); }
        }

        private void Save()
        {
            try { File.WriteAllText(FilePath, JsonSerializer.Serialize(_kept)); }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] {_file} could not be kept: {ex.Message}"); }
        }
    }
}
