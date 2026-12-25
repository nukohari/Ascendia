using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The game's panels on another screen: a window of Windows' own (CapsuleHost.cs) that the player moves the minimap,
    /// the chat and the rest into, places as they like, and sends back.
    /// </summary>
    /// <remarks>
    /// A panel is not copied: the client's own element is taken out of the interface and put in a second one, drawn into
    /// a picture that the window shows. So it goes on living, and the client goes on writing in it. The mouse on the
    /// window is handed to the Input System as the game's own; the second interface alone answers for where it is.
    /// The keyboard stays with the game's window, so what is typed reaches the chat wherever it stands.
    /// Where everything was is kept in UserData/AscendiaCapsule.json and taken up again at the next start.
    /// </remarks>
    internal static class AscendiaCapsule
    {
        private const float HeaderHeight = 34f, GripHeight = 24f, Gap = 10f, FramesPerSecond = 30f;
        private const int MinWidth = 360, MinHeight = 220, MostTrouble = 5;
        private const string Mine = "JondoCapsule:";

        /// <summary>The client's panels, by the names of their elements, and what the player reads.</summary>
        private static readonly (string Name, string Said)[] Known =
        {
            ("CartographyBanner", "Minimap"), ("Chat", "Chat"), ("ActionBar1", "Action bar"), ("GaugeCharacter", "Health"),
            ("CharacterInformations", "Character"), ("MapInfo", "Map info"), ("WidgetManager", "Widgets"), ("timeline", "Turn order"),
        };
        /// <summary>The client's layers they are on; its windows are on the last.</summary>
        private static readonly string[] Layers = { "RootLow", "RootMedium", "RootHigh" };
        /// <summary>The client's layers that follow the mouse to the window: what it says of a thing under the mouse, and its menus.</summary>
        private static readonly string[] Following = { "RootTooltip", "RootMenu" };

        private static readonly Color Ground = new Color(0.10f, 0.10f, 0.14f, 1f), Bar = new Color(0.243f, 0.251f, 0.329f, 1f), Tile = new Color(0.302f, 0.314f, 0.463f, 1f),
            Gold = new Color(0.94f, 0.72f, 0.24f, 1f), Faint = new Color(0.78f, 0.79f, 0.88f, 1f), Dark = new Color(0.12f, 0.09f, 0.03f, 1f);

        /// <summary>
        /// An element of the client's, away from its place: on a stage as large as the layer it came from, so that nothing
        /// in it is laid out anew. Its own styles are not touched; the stage is what is moved.
        /// </summary>
        private sealed class Away
        {
            public readonly VisualElement Element, Stage;
            private readonly VisualElement _from, _next;

            public Away(VisualElement element, VisualElement to)
            {
                Element = element;
                _from = element.hierarchy.parent;
                int at = _from.hierarchy.IndexOf(element);
                _next = at + 1 < _from.hierarchy.childCount ? _from.hierarchy[at + 1] : null;
                Stage = new VisualElement();
                Stage.pickingMode = PickingMode.Ignore;
                Stage.style.position = new StyleEnum<Position>(Position.Absolute);
                Stage.style.width = new StyleLength(_layer.layout.width);
                Stage.style.height = new StyleLength(_layer.layout.height);
                Put(0f, 0f);
                to.Add(Stage);
                Stage.Add(element);
            }

            /// <summary>Whether it is still where it was put: the client takes a window out when it is closed.</summary>
            public bool Here => Element.hierarchy.parent != null && Element.hierarchy.parent.Pointer == Stage.Pointer;

            public void Put(float left, float top)
            {
                Stage.style.left = new StyleLength(left);
                Stage.style.top = new StyleLength(top);
            }

            /// <summary>Back where it was, unless the client has taken it itself or its layer is gone.</summary>
            public void Return()
            {
                if (Here)
                {
                    Element.RemoveFromHierarchy();
                    if (_from.panel != null)
                    {
                        bool before = _next != null && _next.hierarchy.parent != null && _next.hierarchy.parent.Pointer == _from.Pointer;
                        _from.hierarchy.Insert(before ? _from.hierarchy.IndexOf(_next) : _from.hierarchy.childCount, Element);
                    }
                }
                Stage.RemoveFromHierarchy();
            }
        }

        private sealed class Cell
        {
            public string Name;
            public VisualElement Box, Inner;
            public Away Panel;
            public Rect Bounds;
            /// <summary>Not shown by the client for now, as the turn order is outside fights.</summary>
            public bool Hidden;
        }

        private sealed class Kept
        {
            public bool Open { get; set; }
            public int X { get; set; } = int.MinValue;
            public int Y { get; set; }
            public int Width { get; set; } = 560;
            public int Height { get; set; } = 620;
            /// <summary>The panels that are in it, and where.</summary>
            public Dictionary<string, float[]> Panels { get; set; } = new Dictionary<string, float[]>();
        }

        private static Kept _kept;
        private static readonly Dictionary<string, Cell> Cells = new Dictionary<string, Cell>();
        private static readonly Dictionary<string, Away> Followers = new Dictionary<string, Away>();
        private static CapsuleHost _host;
        private static IntPtr _game;
        private static GameObject _object;
        private static UIDocument _document;
        private static PanelSettings _settings;
        private static VisualElement _root, _layer, _frame, _tray, _area, _close;
        private static RenderTexture _picture, _older;
        private static Texture2D _read;
        private static float _scale = 1f, _drawnAt, _focusAsked, _wheel;
        private static int _wheelSince = -1, _pictures, _trouble;
        private static bool _olderReady, _off, _wheelIsNative, _focused = true, _told, _dirty;
        private static double _cost;
        private static string _chips = "";
        private static Cell _dragged;
        private static Vector2 _grip, _mouseAt;
        private static ushort _clicks;
        private static float _pressedAt;

        internal static bool IsOpen => _host != null;

        /// <summary>Whether the mouse is on the window, and so not on the game.</summary>
        internal static bool PointerOver => _host != null && _host.Inside;

        internal static bool Owns(UIDocument document) => _document != null && document != null && document.Pointer == _document.Pointer;

        internal static void Toggle()
        {
            Load();
            _off = false;
            _trouble = 0;
            _kept.Open = !IsOpen;
            if (IsOpen) Close();
            Save();
        }

        /// <summary>
        /// The game is closing: only the window is taken away, so that it does not stay on its screen should the game be
        /// slow to go. The interface is left alone, and it opens again at the next login.
        /// </summary>
        internal static void Quit()
        {
            _off = true;
            var host = _host;
            _host = null;
            try { host?.Close(); }
            catch { }
        }

        /// <summary>From the mod's OnUpdate, every frame.</summary>
        internal static void Tick()
        {
            if (_off) return;
            try
            {
                Load();
                if (_host == null)
                {
                    if (_kept.Open && AscendiaHud.InWorld && Time.frameCount % 30 == 0) Open();
                    return;
                }
                // Back to the choice of a character: the panels go with their interface, the choice of them stays.
                if (!AscendiaHud.InWorld || _layer.panel == null) { Close(); return; }
                Input();
                if (_host == null) return;
                if (_upKnown && Time.frameCount % 10 == 0) Gather();
                Follow();
                Keys();
                Draw();
                bool focused = Application.isFocused;
                if (focused && !_focused) _host.Raise();
                _focused = focused;
                if (Time.frameCount % 120 == 0) Remember();
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"[JondoFix] Panels on another screen: {ex}");
                if (++_trouble < MostTrouble) return;
                // The panels must not be lost with it.
                _off = true;
                try { Close(); }
                catch (Exception again) { MelonLogger.Warning($"[JondoFix] Panels on another screen, closing: {again.Message}"); }
                MelonLogger.Warning("[JondoFix] Panels on another screen: closed after repeated trouble; its button opens it again.");
            }
        }

        // ─── Opening and closing ────────────────────────────────────────────────────────

        private static void Open()
        {
            VisualElement layer = null;
            PanelSettings its = null;
            var documents = UnityEngine.Object.FindObjectsOfType(Il2CppType.Of<UIDocument>());
            for (int i = 0; i < documents.Length && layer == null; i++)
            {
                var document = documents[i]?.TryCast<UIDocument>();
                var root = document?.rootVisualElement;
                if (root == null) continue;
                layer = UQueryExtensions.Q(root, "RootLayer", (string)null);
                its = document.panelSettings;
            }
            if (layer == null || its == null || !(layer.layout.width > 100f)) return;

            _game = CapsuleHost.GameWindow();
            if (_game == IntPtr.Zero) throw new InvalidOperationException("the game's window was not found");
            _layer = layer;
            _scale = Screen.width / layer.layout.width;
            int width = Math.Clamp(_kept.Width, MinWidth, 4000), height = Math.Clamp(_kept.Height, MinHeight, 3000);
            if (_kept.X == int.MinValue || !CapsuleHost.OnAScreen(_kept.X, _kept.Y, width))
            {
                var place = CapsuleHost.Place(_game, width, height);
                (_kept.X, _kept.Y) = (place.X, place.Y);
                MelonLogger.Msg($"[JondoFix] Panels on another screen: placed at {place.X},{place.Y}, {(place.Another ? "on another screen" : "on the only screen")}.");
            }

            _object = new GameObject("JondoAscendiaCapsule");
            UnityEngine.Object.DontDestroyOnLoad(_object);
            _object.SetActive(false);
            _settings = UnityEngine.Object.Instantiate(its.Cast<UnityEngine.Object>()).Cast<PanelSettings>();
            _settings.name = "JondoAscendiaCapsule";
            _settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            _settings.scale = _scale;
            _settings.targetDisplay = 0;
            _settings.sortingOrder = 1000f;
            _settings.clearColor = true;
            _settings.colorClearValue = new Color(0f, 0f, 0f, 0f);
            Pictures(width, height);
            _settings.SetScreenToPanelSpaceFunction(DelegateSupport.ConvertDelegate<Il2CppSystem.Func<Vector2, Vector2>>(new Func<Vector2, Vector2>(ToPanel)));
            _document = _object.AddComponent(Il2CppType.Of<UIDocument>()).Cast<UIDocument>();
            _document.panelSettings = _settings;
            _object.SetActive(true);
            _root = _document.rootVisualElement;
            if (_root == null) throw new InvalidOperationException("the second interface was not made");
            Build();

            _host = new CapsuleHost(_game, _kept.X, _kept.Y, width, height, MinWidth, MinHeight);
            if (!_host.Open())
            {
                string trouble = _host.Trouble;
                Close();
                throw new InvalidOperationException(trouble);
            }
            AdminItemsUi.InstallInputGuard();
            _pictures = _held = _clicks = 0;
            _cost = 0;
            _told = _upKnown = false;
            _chips = "";
            _wheelSince = -1;
            MelonLogger.Msg($"[JondoFix] Panels on another screen: open, {width} x {height} pixels at {_scale:0.###} a unit; the game's interface is {layer.layout.width:0} x {layer.layout.height:0}, colours {QualitySettings.activeColorSpace}.");
        }

        /// <summary>Everything back in the game, and the window gone. What was in it is remembered.</summary>
        private static void Close()
        {
            if (_host != null) Remember();
            foreach (var cell in Cells.Values.ToList()) Release(cell);
            Cells.Clear();
            ReturnFollowers();
            _dragged = null;
            _held = 0;
            _typedIn = IntPtr.Zero;
            _host?.Close();
            _host = null;
            if (_object != null) UnityEngine.Object.Destroy(_object);
            if (_settings != null) UnityEngine.Object.Destroy(_settings);
            _object = null;
            _document = null;
            _settings = null;
            _root = _layer = _frame = _tray = _area = _close = null;
            DropPictures();
        }

        /// <summary>
        /// Where the mouse is on the window, in its pixels, whatever place on the game's own is asked about: the client is
        /// told of a mouse outside its window, and may be told twice. Nowhere while it is not on the window.
        /// </summary>
        private static Vector2 ToPanel(Vector2 asked)
        {
            var host = _host;
            return host != null && host.Inside ? new Vector2(host.LocalX, host.LocalY) : new Vector2(float.NaN, float.NaN);
        }

        // ─── What it looks like ─────────────────────────────────────────────────────────

        private static void Build()
        {
            _root.style.position = new StyleEnum<Position>(Position.Absolute);
            _root.style.left = _root.style.top = _root.style.right = _root.style.bottom = new StyleLength(0f);
            // The client's styles are on the elements over its layers: without them its panels would be bare.
            for (var over = _layer; over != null; over = over.hierarchy.parent)
            {
                var sheets = over.styleSheets;
                for (int i = 0; i < sheets.count; i++) if (!_root.styleSheets.Contains(sheets[i])) _root.styleSheets.Add(sheets[i]);
            }
            var classes = _layer.GetClassesForIteration();
            for (int i = 0; i < classes.Count; i++) _root.AddToClassList(classes[i]);

            _frame = Box(_root, Ground);
            _frame.style.position = new StyleEnum<Position>(Position.Absolute);
            _frame.style.left = _frame.style.top = _frame.style.right = _frame.style.bottom = new StyleLength(0f);
            _frame.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            Round(_frame, 16f);
            Edge(_frame, 2f, Gold);

            var header = Box(_frame, Bar);
            header.style.height = new StyleLength(HeaderHeight);
            header.style.flexShrink = new StyleFloat(0f);
            header.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            header.style.alignItems = new StyleEnum<Align>(Align.Center);
            header.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            header.style.paddingLeft = new StyleLength(16f);
            header.style.paddingRight = new StyleLength(6f);
            Write(header, "Ascendia", 16f, Gold, true);
            _close = Button(header, "Close", "close", false);

            _tray = Box(_frame, Color.clear);
            _tray.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _tray.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _tray.style.flexShrink = new StyleFloat(0f);
            _tray.style.paddingLeft = _tray.style.paddingRight = new StyleLength(10f);
            _tray.style.paddingTop = new StyleLength(8f);
            _tray.style.paddingBottom = new StyleLength(2f);

            _area = Box(_frame, Color.clear);
            _area.style.flexGrow = new StyleFloat(1f);

            // The corner it is resized by.
            foreach (float size in new[] { 13f, 7f })
            {
                var corner = Box(_frame, Color.clear);
                corner.pickingMode = PickingMode.Ignore;
                corner.style.position = new StyleEnum<Position>(Position.Absolute);
                corner.style.right = corner.style.bottom = new StyleLength(5f);
                corner.style.width = corner.style.height = new StyleLength(size);
                corner.style.borderRightWidth = corner.style.borderBottomWidth = new StyleFloat(2f);
                corner.style.borderRightColor = corner.style.borderBottomColor = new StyleColor(Faint);
            }
        }

        private static VisualElement Box(VisualElement into, Color colour)
        {
            var box = new VisualElement();
            box.style.backgroundColor = new StyleColor(colour);
            into.Add(box);
            return box;
        }

        private static void Round(VisualElement element, float radius)
            => element.style.borderTopLeftRadius = element.style.borderTopRightRadius = element.style.borderBottomLeftRadius = element.style.borderBottomRightRadius = new StyleLength(radius);

        private static void Edge(VisualElement element, float width, Color colour)
        {
            element.style.borderLeftWidth = element.style.borderRightWidth = element.style.borderTopWidth = element.style.borderBottomWidth = new StyleFloat(width);
            element.style.borderLeftColor = element.style.borderRightColor = element.style.borderTopColor = element.style.borderBottomColor = new StyleColor(colour);
        }

        private static void Write(VisualElement into, string text, float size, Color colour, bool bold = false)
        {
            var label = AdminItemsUi.Label(text, bold);
            label.style.color = new StyleColor(colour);
            label.style.fontSize = new StyleLength(size);
            label.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            label.style.flexShrink = new StyleFloat(0f);
            label.pickingMode = PickingMode.Ignore;
            into.Add(label);
        }

        /// <summary>A button of the window's own: its name says what a press on it does (<see cref="Press"/>).</summary>
        private static VisualElement Button(VisualElement into, string text, string does, bool lit)
        {
            var button = Box(into, lit ? Gold : Tile);
            button.name = Mine + does;
            button.style.height = new StyleLength(24f);
            button.style.paddingLeft = button.style.paddingRight = new StyleLength(10f);
            button.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            button.style.flexShrink = new StyleFloat(0f);
            Round(button, 5f);
            Write(button, text, 14f, lit ? Dark : Color.white);
            return button;
        }

        // ─── What is in it ──────────────────────────────────────────────────────────────

        private static string Said(string name)
        {
            foreach (var one in Known) if (one.Name == name) return one.Said;
            // A window goes by the name of its element: "CharacterSheetUI" is read "Character Sheet".
            string plain = name.EndsWith("UI", StringComparison.OrdinalIgnoreCase) && name.Length > 4 ? name.Substring(0, name.Length - 2) : name;
            var said = new System.Text.StringBuilder();
            for (int i = 0; i < plain.Length && said.Length < 28; i++)
            {
                if (i > 0 && char.IsUpper(plain[i]) && char.IsLower(plain[i - 1])) said.Append(' ');
                said.Append(i == 0 ? char.ToUpperInvariant(plain[i]) : plain[i]);
            }
            return said.ToString();
        }

        /// <summary>The panels the player can move, those in the game now and those in the window.</summary>
        private static List<(string Name, VisualElement Element)> Offered()
        {
            var offered = new List<(string, VisualElement)>();
            foreach (string name in Layers)
            {
                var layer = UQueryExtensions.Q(_layer, name, (string)null);
                if (layer == null) continue;
                bool windows = name == "RootHigh";
                for (int i = 0; i < layer.hierarchy.childCount; i++)
                {
                    var child = layer.hierarchy[i];
                    string its = child?.name ?? "";
                    if (its.Length == 0 || offered.Any(o => o.Item1 == its) || windows && its.StartsWith("Jondo", StringComparison.Ordinal)) continue;
                    if (!windows && Known.All(k => k.Name != its)) continue;
                    var bounds = Bounds(child, layer);
                    if (bounds.width < 8f || bounds.height < 8f) continue;
                    offered.Add((its, child));
                }
            }
            return offered;
        }

        /// <summary>
        /// What is really seen of a panel, and where on its layer: the client's elements are as large as the screen, with
        /// the panel somewhere in them.
        /// </summary>
        private static Rect Bounds(VisualElement panel, VisualElement layer)
        {
            float width = _layer.layout.width, height = _layer.layout.height;
            float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
            void Look(VisualElement element, int depth)
            {
                var style = element.resolvedStyle;
                if (style.display == DisplayStyle.None || style.visibility == Visibility.Hidden || style.opacity <= 0f) return;
                var at = element.worldBound;
                if (depth < 8 && element.hierarchy.childCount > 0 && (at.width >= width * 0.95f && at.height >= height * 0.95f || at.width < 1f || at.height < 1f))
                {
                    for (int i = 0; i < element.hierarchy.childCount; i++) Look(element.hierarchy[i], depth + 1);
                    return;
                }
                if (float.IsNaN(at.width) || at.width < 1f || at.height < 1f) return;
                left = Math.Min(left, at.xMin); top = Math.Min(top, at.yMin); right = Math.Max(right, at.xMax); bottom = Math.Max(bottom, at.yMax);
            }
            Look(panel, 0);
            if (right <= left || bottom <= top) return default;
            var origin = layer.worldBound.position;
            return new Rect(left - origin.x, top - origin.y, right - left, bottom - top);
        }

        /// <summary>Takes in the panels that belong in it as the client makes them, follows their sizes, and lists what there is.</summary>
        private static void Gather()
        {
            var offered = Offered();
            foreach (var (name, element) in offered)
            {
                if (!_kept.Panels.ContainsKey(name)) continue;
                // The client has made the panel anew: the one here is an old one.
                if (Cells.TryGetValue(name, out var old))
                {
                    if (old.Panel.Element.Pointer == element.Pointer) continue;
                    old.Panel.Element.RemoveFromHierarchy();
                    Forget(old);
                }
                Take(name, element);
            }

            foreach (var cell in Cells.Values.ToList())
            {
                // Taken out by the client: a window that was closed.
                if (!cell.Panel.Here) { Forget(cell); continue; }
                Fit(cell);
            }

            var shown = Cells.Keys.Concat(offered.Select(o => o.Name)).Distinct()
                .OrderBy(n => { int at = Array.FindIndex(Known, k => k.Name == n); return at < 0 ? 99 : at; }).ThenBy(n => n, StringComparer.Ordinal).ToList();
            string now = string.Join("|", shown.Select(n => n + (Cells.ContainsKey(n) ? "+" : "")));
            if (now != _chips)
            {
                _chips = now;
                _tray.Clear();
                foreach (string name in shown)
                {
                    var chip = Button(_tray, Said(name), "toggle:" + name, Cells.ContainsKey(name));
                    chip.style.marginRight = chip.style.marginBottom = new StyleLength(6f);
                }
            }
            var close = _close.worldBound;
            _host.DragBy((int)(HeaderHeight * _scale), new[] { new CapsuleHost.Area { Left = (int)(close.xMin * _scale), Top = (int)(close.yMin * _scale), Right = (int)(close.xMax * _scale), Bottom = (int)(close.yMax * _scale) } });
        }

        private static void Take(string name, VisualElement element)
        {
            var bounds = Bounds(element, element.hierarchy.parent);
            float[] at = _kept.Panels[name];
            if (at == null || at.Length < 2) at = _kept.Panels[name] = Free(bounds);
            var cell = new Cell { Name = name, Bounds = bounds };
            cell.Box = Box(_area, Bar);
            cell.Box.style.position = new StyleEnum<Position>(Position.Absolute);
            cell.Box.style.left = new StyleLength(at[0]);
            cell.Box.style.top = new StyleLength(at[1]);
            Round(cell.Box, 6f);
            var grip = Box(cell.Box, Color.clear);
            grip.name = Mine + "grip:" + name;
            grip.style.height = new StyleLength(GripHeight);
            grip.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            grip.style.alignItems = new StyleEnum<Align>(Align.Center);
            grip.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            grip.style.paddingLeft = new StyleLength(8f);
            grip.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            Write(grip, Said(name), 13f, Faint);
            var back = Button(grip, "Send back", "back:" + name, false);
            back.style.height = new StyleLength(20f);
            back.style.marginRight = new StyleLength(2f);
            cell.Inner = Box(cell.Box, Color.clear);
            cell.Panel = new Away(element, cell.Inner);
            Cells[name] = cell;
            Sized(cell);
            Room(cell, at);
            MelonLogger.Msg($"[JondoFix] Panels on another screen: {name} moved in, {bounds.width:0} x {bounds.height:0} from {bounds.x:0},{bounds.y:0}.");
        }

        /// <summary>A place under the panels that are there.</summary>
        private static float[] Free(Rect bounds)
        {
            float top = Gap;
            foreach (var cell in Cells.Values) top = Math.Max(top, _kept.Panels[cell.Name][1] + GripHeight + cell.Bounds.height + Gap);
            return new[] { Gap, top };
        }

        /// <summary>The window made larger for a panel that does not fit, as far as its screen goes.</summary>
        private static void Room(Cell cell, float[] at)
        {
            if (_host == null) return;
            float over = _area.worldBound.yMin > 1f ? _area.worldBound.yMin : HeaderHeight + 48f;
            int width = (int)((at[0] + cell.Bounds.width + Gap) * _scale), height = (int)((over + at[1] + GripHeight + cell.Bounds.height + Gap) * _scale);
            height = Math.Min(height, Math.Max(MinHeight, CapsuleHost.RoomUnder(_host.X + 60, _host.Y + 20)));
            if (width > _host.Width || height > _host.Height) _host.Resize(Math.Max(width, _host.Width), Math.Max(height, _host.Height));
        }

        private static void Fit(Cell cell)
        {
            var bounds = Bounds(cell.Panel.Element, cell.Panel.Stage);
            cell.Hidden = bounds.width < 8f || bounds.height < 8f;
            // By its opacity: the panel would take over being hidden, and never be seen to come back.
            cell.Box.style.opacity = new StyleFloat(cell.Hidden ? 0f : 1f);
            if (cell.Hidden || Same(bounds, cell.Bounds)) return;
            cell.Bounds = bounds;
            Sized(cell);
        }

        private static bool Same(Rect one, Rect other)
            => Math.Abs(one.x - other.x) < 0.5f && Math.Abs(one.y - other.y) < 0.5f && Math.Abs(one.width - other.width) < 0.5f && Math.Abs(one.height - other.height) < 0.5f;

        private static void Sized(Cell cell)
        {
            cell.Box.style.width = new StyleLength(cell.Bounds.width);
            cell.Inner.style.height = new StyleLength(cell.Bounds.height);
            cell.Panel.Put(-cell.Bounds.x, -cell.Bounds.y);
        }

        private static void Release(Cell cell)
        {
            cell.Panel.Return();
            Forget(cell);
        }

        private static void Forget(Cell cell)
        {
            if (_dragged == cell) _dragged = null;
            cell.Box.RemoveFromHierarchy();
            Cells.Remove(cell.Name);
        }

        // ─── What the client says of a thing under the mouse ────────────────────────────

        private static void Follow()
        {
            bool here = _host.Inside && !_host.Moving;
            if (!here)
            {
                if (Followers.Count > 0) ReturnFollowers();
                return;
            }
            foreach (string name in Following)
            {
                if (!Followers.TryGetValue(name, out var layer))
                {
                    var element = UQueryExtensions.Q(_layer, name, (string)null);
                    if (element == null) continue;
                    Followers[name] = layer = new Away(element, _root);
                }
                // The client keeps them on its own screen, which is larger than the window.
                var bounds = Bounds(layer.Element, layer.Stage);
                if (bounds.width < 1f) continue;
                float width = _root.layout.width, height = _root.layout.height;
                layer.Put(Math.Min(0f, Math.Max(width - bounds.xMax, -bounds.xMin)), Math.Min(0f, Math.Max(height - bounds.yMax, -bounds.yMin)));
            }
        }

        private static void ReturnFollowers()
        {
            // The last first: each is put before the one that followed it.
            foreach (string name in Following.Reverse())
                if (Followers.TryGetValue(name, out var layer)) layer.Return();
            Followers.Clear();
        }

        // ─── The mouse ──────────────────────────────────────────────────────────────────

        private static void Input()
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            // A press brought the game forward; the Input System drops what it is told before that is done.
            if (!Application.isFocused && _host.Buttons != 0)
            {
                if (_focusAsked == 0f) _focusAsked = Time.unscaledTime;
                if (Time.unscaledTime - _focusAsked < 0.5f) return;
            }
            else _focusAsked = 0f;

            var at = new Vector2(_host.LocalX, _host.LocalY) / _scale;
            if (_dragged != null) Drag(at);

            int screen = mouse == null ? 0 : mouse.displayIndex.ReadValue();
            if (_host.Inside && _settings.targetDisplay != screen) _settings.targetDisplay = screen;

            bool any = false;
            while (_host.TryTake(out var happened))
            {
                var point = new Vector2(happened.X, happened.Y) / _scale;
                if (happened.What == CapsuleHost.Kind.Wheel) { _wheel += happened.Notches; if (_wheelSince < 0) _wheelSince = Time.frameCount; continue; }
                if (happened.What == CapsuleHost.Kind.Up && happened.Button == 1 && _dragged != null) { _dragged = null; _dirty = true; continue; }
                if (happened.What == CapsuleHost.Kind.Down && happened.Button == 1)
                {
                    if (Press(point)) { if (_host == null) return; continue; }
                    _clicks = (ushort)(Time.unscaledTime - _pressedAt < 0.4f ? _clicks + 1 : 1);
                    _pressedAt = Time.unscaledTime;
                }
                _held = (ushort)(happened.What == CapsuleHost.Kind.Down ? _held | happened.Button : _held & ~happened.Button);
                Queue(mouse, screen, 0f);
                any = true;
            }

            // The wheel turns the window under the mouse, but the game may be told of it as well: only one of the two counts.
            if (_wheelSince >= 0)
            {
                if (mouse != null && Time.frameCount - _wheelSentAt > 2 && Math.Abs(mouse.scroll.ReadValue().y) > 0.01f) _wheelIsNative = true;
                if (_wheelIsNative || Time.frameCount - _wheelSince >= 2)
                {
                    if (!_wheelIsNative) { Queue(mouse, screen, _wheel * 120f); _wheelSentAt = Time.frameCount; any = true; }
                    _wheel = 0f;
                    _wheelSince = -1;
                }
            }

            if (!any && _host.Inside && !_host.Moving)
            {
                var now = new Vector2(_host.LocalX, _host.LocalY);
                if (now != _mouseAt) Queue(mouse, screen, 0f);
                _mouseAt = now;
            }
        }

        private static IntPtr _typedIn;

        /// <summary>
        /// The keys go to the interface that was last pressed on. The client puts the cursor in the chat's line by itself
        /// too, when Enter is pressed: then they have to follow it here.
        /// </summary>
        private static void Keys()
        {
            var typedIn = _root.panel.focusController?.focusedElement?.Pointer ?? IntPtr.Zero;
            if (typedIn == _typedIn) return;
            _typedIn = typedIn;
            var system = UIElementsRuntimeUtility.defaultEventSystem;
            var panel = _root.panel.TryCast<RuntimePanel>();
            if (typedIn != IntPtr.Zero && system != null && panel != null && system.focusedPanel?.Pointer != panel.Pointer) system.focusedPanel = panel;
        }

        private static ushort _held;
        private static int _wheelSentAt = -10;
        private static Vector2 _queuedAt;

        /// <summary>The mouse as the game's own would say it: where it is on the game's window, which is outside it.</summary>
        private static void Queue(UnityEngine.InputSystem.Mouse mouse, int screen, float scroll)
        {
            if (mouse == null || !CapsuleHost.PointerIn(_game, out int x, out int y)) return;
            var position = new Vector2(x, Screen.height - y);
            TestInput.QueueMouse(mouse, position, position - _queuedAt, scroll, _held, _clicks, (ushort)screen);
            _queuedAt = position;
        }

        /// <summary>A press on the window's own buttons and handles. False when it is for the game's panels.</summary>
        private static bool Press(Vector2 at)
        {
            string does = null;
            for (var hit = _root.panel.Pick(at); hit != null && does == null; hit = hit.hierarchy.parent)
                if (hit.name != null && hit.name.StartsWith(Mine, StringComparison.Ordinal)) does = hit.name.Substring(Mine.Length);
            if (does == null) return false;
            string on = does.Contains(':') ? does.Substring(does.IndexOf(':') + 1) : "";
            if (does == "close") Toggle();
            else if (does.StartsWith("grip:", StringComparison.Ordinal) && Cells.TryGetValue(on, out var cell))
            {
                if (cell.Hidden) return true;
                _dragged = cell;
                _grip = at - cell.Box.worldBound.position;
                cell.Box.BringToFront();
            }
            else if (does.StartsWith("toggle:", StringComparison.Ordinal) || does.StartsWith("back:", StringComparison.Ordinal))
            {
                if (does[0] == 'b' && Cells.TryGetValue(on, out var unseen) && unseen.Hidden) return true;
                if (Cells.TryGetValue(on, out var its))
                {
                    Release(its);
                    _kept.Panels.Remove(on);
                }
                else _kept.Panels[on] = null;
                Gather();
                Save();
            }
            return true;
        }

        private static void Drag(Vector2 at)
        {
            var to = _area.WorldToLocal(at - _grip);
            float left = Mathf.Clamp(to.x, 0f, Math.Max(0f, _area.layout.width - 60f)), top = Mathf.Clamp(to.y, 0f, Math.Max(0f, _area.layout.height - GripHeight));
            _dragged.Box.style.left = new StyleLength(left);
            _dragged.Box.style.top = new StyleLength(top);
            _kept.Panels[_dragged.Name] = new[] { left, top };
        }

        // ─── The picture ────────────────────────────────────────────────────────────────

        private static void Pictures(int width, int height)
        {
            var before = (_picture, _older, _read);
            _picture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default) { name = "JondoAscendiaCapsule" };
            _older = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default) { name = "JondoAscendiaCapsuleOlder" };
            _picture.Create();
            _older.Create();
            _read = new Texture2D(width, height, TextureFormat.BGRA32, false);
            _olderReady = false;
            _settings.targetTexture = _picture;
            foreach (var old in new Texture[] { before._picture, before._older, before._read }) if (old != null) UnityEngine.Object.Destroy(old);
        }

        private static void DropPictures()
        {
            foreach (var old in new Texture[] { _picture, _older, _read }) if (old != null) UnityEngine.Object.Destroy(old);
            _picture = _older = null;
            _read = null;
        }

        /// <summary>
        /// The picture drawn last time is read and shown, and the present one put aside for the next: by then the
        /// graphics card is done with it, and the game does not wait.
        /// </summary>
        private static void Draw()
        {
            if (Time.unscaledTime - _drawnAt < 1f / FramesPerSecond) return;
            _drawnAt = Time.unscaledTime;
            float scale = Screen.width / _layer.layout.width;
            if (Math.Abs(scale - _scale) > 0.001f && scale > 0.1f && scale < 10f) _settings.scale = _scale = scale;
            if (_host.Width != _picture.width || _host.Height != _picture.height)
            {
                Pictures(_host.Width, _host.Height);
                return;
            }

            var watch = Stopwatch.StartNew();
            if (_olderReady)
            {
                var active = RenderTexture.active;
                RenderTexture.active = _older;
                _read.ReadPixels(new Rect(0f, 0f, _older.width, _older.height), 0, 0, false);
                RenderTexture.active = active;
                var pixels = _read.GetWritableImageData(0);
                if (pixels == IntPtr.Zero) throw new InvalidOperationException("the picture cannot be read");
                _host.Show(pixels, _older.width, _older.height, TopFirst(pixels, _older.width, _older.height));
            }
            var held = RenderTexture.active;
            Graphics.Blit(_picture, _older);
            RenderTexture.active = held;
            _olderReady = true;

            _cost += watch.Elapsed.TotalMilliseconds;
            if (++_pictures != 300 || _told) return;
            _told = true;
            MelonLogger.Msg($"[JondoFix] Panels on another screen: {_cost / 300:0.0} ms a picture of {_older.width} x {_older.height}; wheel {(_wheelIsNative ? "from the game" : "from the window")}.");
        }

        /// <summary>
        /// Whether the first row is the highest, which depends on the graphics the game runs on. Found on the first
        /// picture, before any panel is in it: the header is lighter than the ground at the bottom.
        /// </summary>
        private static bool TopFirst(IntPtr pixels, int width, int height)
        {
            if (_upKnown) return _topFirst;
            int inside = (int)(8f * _scale);
            int Light(int y)
            {
                int pixel = System.Runtime.InteropServices.Marshal.ReadInt32(pixels, (y * width + width / 2) * 4);
                return (pixel & 0xff) + ((pixel >> 8) & 0xff) + ((pixel >> 16) & 0xff);
            }
            int first = Light(inside), last = Light(height - 1 - inside);
            _topFirst = first > last;
            _upKnown = first != last || _pictures > 90;
            if (_upKnown) MelonLogger.Msg($"[JondoFix] Panels on another screen: drawn, {(_topFirst ? "highest" : "lowest")} row first ({first}, {last}).");
            return _topFirst;
        }

        private static bool _topFirst, _upKnown;

        // ─── What is remembered ─────────────────────────────────────────────────────────

        private static string KeptFile => Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "AscendiaCapsule.json");

        private static void Load()
        {
            if (_kept != null) return;
            _kept = new Kept();
            try { if (File.Exists(KeptFile)) _kept = JsonSerializer.Deserialize<Kept>(File.ReadAllText(KeptFile)) ?? new Kept(); }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Panels on another screen: {KeptFile} was not read: {ex.Message}"); }
            _kept.Panels ??= new Dictionary<string, float[]>();
        }

        private static void Remember()
        {
            if (!_dirty && _kept.X == _host.X && _kept.Y == _host.Y && _kept.Width == _host.Width && _kept.Height == _host.Height) return;
            _dirty = false;
            (_kept.X, _kept.Y, _kept.Width, _kept.Height) = (_host.X, _host.Y, _host.Width, _host.Height);
            Save();
        }

        private static void Save()
        {
            try { File.WriteAllText(KeptFile, JsonSerializer.Serialize(_kept)); }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Panels on another screen: not remembered: {ex.Message}"); }
        }
    }
}
