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
using Il2CppCore.UILogic.Components;
using Il2CppCore.UILogic.Components.Slots;

namespace JondoFix
{
    /// <summary>
    /// The game's panels on another screen: a window of Windows' own (CapsuleHost.cs) that the player moves the minimap,
    /// the chat and the rest into, places as they like, and sends back.
    /// </summary>
    /// <remarks>
    /// A panel is not copied: the client's own element is taken out of the interface and put in a second one, drawn into
    /// a picture that the window shows. So it goes on living, and the client goes on writing in it. What the mouse does
    /// on the window is told to that interface here, element by element: Unity takes a mouse on another screen for one
    /// of another display and tells nobody. The game's own mouse is switched off meanwhile. The keyboard stays with the game's window, so what is typed reaches the chat wherever it stands.
    /// Where everything was is kept in UserData/AscendiaCapsule.json and taken up again at the next start.
    /// </remarks>
    internal static class AscendiaCapsule
    {
        private const float HeaderHeight = 34f, GripHeight = 24f, Gap = CapsulePlaces.Gap, Rim = CapsulePlaces.Rim, NarrowestStrip = 172f, Smallest = 0.5f, Largest = 4f, FramesPerSecond = 30f;
        private const int MinWidth = 360, MinHeight = 220, MostTrouble = 5, NoDisplay = 7;
        private const string Mine = "JondoCapsule:";

        /// <summary>The client's panels, by the names of their elements, and what the player reads.</summary>
        private static readonly (string Name, string Said)[] Known =
        {
            ("CartographyBanner", "Minimap"), ("Chat", "Chat"), ("ActionBar1", "Action bar"), ("GaugeCharacter", "XP bar"),
            ("CharacterInformations", "Health"), ("MapInfo", "Map info"), ("WidgetManager", "Widgets"), ("timeline", "Turn order"),
        };
        /// <summary>The client's layers they are on; its windows are on the last.</summary>
        private static readonly string[] Layers = { "RootLow", "RootMedium", "RootHigh" };
        /// <summary>The client's layers that follow the mouse to the window: what it says of a thing under the mouse, and its menus.</summary>
        private static readonly string[] Following = { "RootTooltip", "RootMenu" };
        /// <summary>Of the panels above, those that show more when they are made larger. The others are drawn larger.</summary>
        private static readonly string[] ShowingMore = { "CartographyBanner", "Chat" };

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
                Stage.style.transformOrigin = new StyleTransformOrigin(new TransformOrigin(new Length(0f), new Length(0f), 0f));
                Stage.style.width = new StyleLength(_layer.layout.width);
                Stage.style.height = new StyleLength(_layer.layout.height);
                Put(0f, 0f);
                to.Add(Stage);
                Stage.Add(element);
            }

            /// <summary>Whether it is still where it was put: the client takes a window out when it is closed.</summary>
            public bool Here => Element.hierarchy.parent != null && Element.hierarchy.parent.Pointer == Stage.Pointer;

            public void Put(float left, float top, float scale = 1f)
            {
                Stage.style.scale = new StyleScale(new Vector2(scale, scale));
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
            /// <summary>How large it is drawn; and the client's own frame in it that can be made larger, with the size it had.</summary>
            public float Scale = 1f;
            public ResizableWindow Window;
            public StyleLength Width, Height, Left, Top, Right, Bottom, LeastWide, MostWide, LeastHigh, MostHigh;
            public StyleEnum<DisplayStyle> Handles;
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
            public bool Maximized { get; set; }
            /// <summary>The panels that are in it: where, how large they are drawn, and the size given to those that have one.</summary>
            public Dictionary<string, float[]> Panels { get; set; } = new Dictionary<string, float[]>();
            /// <summary>The same of those that were sent back, for when they are moved in again.</summary>
            public Dictionary<string, float[]> Places { get; set; } = new Dictionary<string, float[]>();
            /// <summary>Whether it has been opened before: only the first time are the panels put in it by themselves.</summary>
            public bool Arranged { get; set; }
        }

        private static Kept _kept;
        private static readonly Dictionary<string, Cell> Cells = new Dictionary<string, Cell>();
        private static readonly Dictionary<string, Away> Followers = new Dictionary<string, Away>();
        private static CapsuleHost _host;
        private static IntPtr _game;
        private static GameObject _object;
        private static UIDocument _document;
        private static PanelSettings _settings;
        private static VisualElement _root, _layer, _frame, _tray, _area, _buttons;
        private static RenderTexture _picture, _older;
        private static Texture2D _read;
        private static float _scale = 1f, _drawnAt, _focusAsked;
        private static int _pictures, _trouble;
        private static bool _olderReady, _off, _told;
        private static double _cost;
        private static float _took;
        private static string _chips = "";
        private static Cell _dragged, _stretched;
        private static Vector2 _stretchedFrom, _sizeFrom, _farFrom;
        private static float _scaleFrom;
        /// <summary>The sides of a panel that are pulled, for how many pictures its frame did not follow, and the panel whose rim is lit.</summary>
        private static int _sides, _refused;
        private static Cell _lit;
        private static Vector2 _grip, _mouseAt;
        private static int _clicks;
        private static float _pressedAt, _openedAt;

        internal static bool IsOpen => _host != null;

        /// <summary>Whether the mouse is on the window, and so not on the game.</summary>
        internal static bool PointerOver => _host != null && _host.Inside;

        internal static bool Owns(UIDocument document) => _document != null && document != null && document.Pointer == _document.Pointer;

        internal static void Toggle()
        {
            Load();
            _off = false;
            _trouble = 0;
            if (IsOpen && _host.Minimized) { _host.Restore(); return; }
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
            try { if (_host != null) Remember(); }
            catch { }
            var host = _host;
            _host = null;
            try { Mouse(true); host?.Close(); }
            catch { }
        }

        /// <summary>From the mod's OnUpdate, every frame.</summary>
        internal static void Tick()
        {
            if (_off && _emptied.Count == 0) return;
            try
            {
                Refill();
                if (_off) return;
                Load();
                if (_host == null)
                {
                    if (_kept.Open && AscendiaHud.InWorld && Time.frameCount % 30 == 0) Open();
                    return;
                }
                // Back to the choice of a character: the panels go with their interface, the choice of them stays.
                if (!AscendiaHud.InWorld || _layer.panel == null) { Close(); return; }
                // On the taskbar nothing is on it, and the game has its mouse.
                Input();
                if (_host == null || _host.Minimized) return;
                if (_upKnown && Time.frameCount % 10 == 0) Gather();
                Follow();
                Keys();
                Draw();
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
                // The first layout takes a whole screen. On the game's own it would cover the game: there it opens small and empty.
                if (!_kept.Arranged && !place.Another) (_kept.Arranged, _kept.Maximized) = (true, false);
                MelonLogger.Msg($"[JondoFix] Panels on another screen: placed at {place.X},{place.Y}, {(place.Another ? "on another screen" : "on the only screen")}.");
            }

            _object = new GameObject("JondoAscendiaCapsule");
            UnityEngine.Object.DontDestroyOnLoad(_object);
            _object.SetActive(false);
            _settings = UnityEngine.Object.Instantiate(its.Cast<UnityEngine.Object>()).Cast<PanelSettings>();
            _settings.name = "JondoAscendiaCapsule";
            _settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            _settings.scale = _scale;
            // A display that is not there: Unity must not bring it a mouse of its own as well.
            _settings.targetDisplay = NoDisplay;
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
            _pictures = _clicks = 0;
            if (_kept.Maximized) _host.Maximize();
            Keyboard();
            _cost = 0;
            _told = _upKnown = false;
            _openedAt = Time.unscaledTime;
            _chips = "";
            _mouseAt = Outside;
            MelonLogger.Msg($"[JondoFix] Panels on another screen: open, {width} x {height} pixels at {_scale:0.###} a unit; the game's interface is {layer.layout.width:0} x {layer.layout.height:0}, colours {QualitySettings.activeColorSpace}.");
        }

        /// <summary>Everything back in the game, and the window gone. What was in it is remembered.</summary>
        private static void Close()
        {
            if (_host != null) Remember();
            foreach (var cell in Cells.Values.ToList()) Release(cell);
            Cells.Clear();
            ReturnFollowers();
            _dragged = _stretched = _lit = null;
            _down.Clear();
            Mouse(true);
            _typedIn = IntPtr.Zero;
            _host?.Close();
            _host = null;
            if (_object != null) UnityEngine.Object.Destroy(_object);
            if (_settings != null) UnityEngine.Object.Destroy(_settings);
            _object = null;
            _document = null;
            _settings = null;
            _root = _layer = _frame = _tray = _area = _buttons = null;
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
            _buttons = Box(header, Color.clear);
            _buttons.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            // Drawn rather than written: the client's letters have no such signs.
            Line(Button(_buttons, null, "minimize", false), 0f, 12f, 4f);
            var square = Box(Button(_buttons, null, "maximize", false), Color.clear);
            square.pickingMode = PickingMode.Ignore;
            square.style.width = square.style.height = new StyleLength(12f);
            Edge(square, 2f, Color.white);
            var cross = Button(_buttons, null, "close", false);
            Line(cross, 45f, 15f, 0f);
            Line(cross, -45f, 15f, 0f);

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
            if (text != null) { Write(button, text, 14f, lit ? Dark : Color.white); return button; }
            button.style.width = new StyleLength(32f);
            button.style.alignItems = new StyleEnum<Align>(Align.Center);
            button.style.marginLeft = new StyleLength(4f);
            return button;
        }

        /// <summary>A white line in the middle of a button, turned.</summary>
        private static void Line(VisualElement button, float turned, float length, float lower)
        {
            var line = Box(button, Color.white);
            line.pickingMode = PickingMode.Ignore;
            line.style.position = new StyleEnum<Position>(Position.Absolute);
            line.style.width = new StyleLength(length);
            line.style.height = new StyleLength(2f);
            line.style.left = new StyleLength((32f - length) / 2f);
            line.style.top = new StyleLength(11f + lower);
            line.style.rotate = new StyleRotate(new Rotate(new Angle(turned)));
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
            // In the layer's own units, however large it is drawn.
            float drawn = layer.layout.width > 1f ? layer.worldBound.width / layer.layout.width : 1f;
            var origin = layer.worldBound.position;
            float left = float.MaxValue, top = float.MaxValue, right = float.MinValue, bottom = float.MinValue;
            void Look(VisualElement element, int depth)
            {
                var style = element.resolvedStyle;
                if (style.display == DisplayStyle.None || style.visibility == Visibility.Hidden || style.opacity <= 0f) return;
                var world = element.worldBound;
                var at = new Rect((world.x - origin.x) / drawn, (world.y - origin.y) / drawn, world.width / drawn, world.height / drawn);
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
            return new Rect(left, top, right - left, bottom - top);
        }

        /// <summary>Takes in the panels that belong in it as the client makes them, follows their sizes, and lists what there is.</summary>
        private static void Gather()
        {
            var offered = Offered();
            if (!_kept.Arranged) Arrange(offered);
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
                if (!cell.Panel.Here) { Release(cell); continue; }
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
            var buttons = _buttons.worldBound;
            _host.DragBy((int)(HeaderHeight * _scale), new[] { new CapsuleHost.Area { Left = (int)(buttons.xMin * _scale), Top = (int)(buttons.yMin * _scale), Right = (int)(buttons.xMax * _scale), Bottom = (int)(buttons.yMax * _scale) } });
        }

        /// <summary>The first time it is opened: the panels put in it as the owner wants them, once it fills its screen.</summary>
        private static void Arrange(List<(string Name, VisualElement Element)> offered)
        {
            float across = _area.layout.width, along = _area.layout.height;
            bool whole = _host.Maximized && _picture.width == _host.Width && Math.Abs(across * _scale - _host.Width) < 20f;
            if (!whole && Time.unscaledTime - _openedAt < 3f || !(across > 1f) || !(along > 1f)) return;
            (float, float) SizeOf(string name)
            {
                foreach (var (its, element) in offered)
                    if (its == name) { var bounds = Bounds(element, element.hierarchy.parent); return (bounds.width, bounds.height); }
                // Not made by the client yet: as large as the owner's.
                return name switch { "ActionBar1" => (706f, 109f), "GaugeCharacter" => (708f, 36f), "CharacterInformations" => (164f, 144f), "WidgetManager" => (373f, 40f), _ => (1142f, 106f) };
            }
            foreach (var one in CapsulePlaces.FirstLayout(across, along, SizeOf)) _kept.Panels[one.Name] = new[] { one.Left, one.Top, one.Scale, one.Width, one.Height };
            _kept.Arranged = true;
            Save();
            MelonLogger.Msg($"[JondoFix] Panels on another screen: opened for the first time, laid out on {across:0} x {along:0}.");
        }

        /// <summary>Where a panel was when it was sent back, unless that cannot be reached in the window as it is now.</summary>
        private static float[] Before(string name)
            => _kept.Places.TryGetValue(name, out var at) && at != null && at.Length > 1 && at[0] < _area.layout.width - 60f && at[1] < _area.layout.height - GripHeight ? at : null;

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
            var tools = Box(grip, Color.clear);
            tools.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            tools.style.flexShrink = new StyleFloat(0f);
            foreach (var (sign, does) in new[] { ("-", "smaller:"), ("+", "larger:") })
            {
                var zoom = Button(tools, sign, does + name, false);
                zoom.style.height = new StyleLength(20f);
                zoom.style.marginRight = new StyleLength(2f);
            }
            var back = Button(tools, "Back", "back:" + name, false);
            back.style.height = new StyleLength(20f);
            back.style.marginRight = new StyleLength(2f);
            // The rim it is made larger by, on every side.
            Edge(cell.Box, Rim, Bar);
            cell.Box.style.borderTopWidth = new StyleFloat(0f);
            cell.Inner = Box(cell.Box, Color.clear);
            cell.Panel = new Away(element, cell.Inner);
            // Known from here on: whatever goes wrong after this, it can be sent back.
            Cells[name] = cell;
            cell.Window = Known.Any(k => k.Name == name) && !ShowingMore.Contains(name) ? null : Resizable(element, 0);
            if (cell.Window != null) Hold(cell);
            if (at.Length > 2) cell.Scale = Mathf.Clamp(at[2], Smallest, Largest);
            if (at.Length > 4 && at[3] > 1f && cell.Window != null) Stretch(cell, new Vector2(at[3], at[4]));
            // Its corner, the easiest to take hold of (SidesAt).
            var pull = Box(cell.Box, Color.clear);
            pull.pickingMode = PickingMode.Ignore;
            pull.style.position = new StyleEnum<Position>(Position.Absolute);
            pull.style.right = pull.style.bottom = new StyleLength(-Rim);
            pull.style.width = pull.style.height = new StyleLength(CapsulePlaces.Corner);
            pull.style.borderRightWidth = pull.style.borderBottomWidth = new StyleFloat(4f);
            pull.style.borderRightColor = pull.style.borderBottomColor = new StyleColor(Gold);
            pull.style.borderBottomRightRadius = new StyleLength(6f);
            Sized(cell);
            Room(cell, at);
            Emptied(name, element);
            MelonLogger.Msg($"[JondoFix] Panels on another screen: {name} moved in, {bounds.width:0} x {bounds.height:0} from {bounds.x:0},{bounds.y:0}, {(cell.Window == null ? "drawn larger or smaller" : "with a frame of its own to resize")}.");
        }

        /// <summary>A place for a panel that has none yet.</summary>
        private static float[] Free(Rect bounds)
        {
            var taken = Cells.Values.Select(c => new CapsulePlaces.Box(_kept.Panels[c.Name][0], _kept.Panels[c.Name][1], Wide(c), High(c))).ToList();
            float along = _area.layout.height, most = _host == null || _host.Maximized ? along : CapsuleHost.RoomUnder(_host.X + 60, _host.Y + 20) / _scale - Over;
            var (left, top) = CapsulePlaces.Free(taken, Math.Max(bounds.width, NarrowestStrip) + 2f * Rim, GripHeight + bounds.height + Rim, _area.layout.width, along, most);
            return new[] { left, top, 1f, 0f, 0f };
        }

        /// <summary>How much of the window is above the place for the panels.</summary>
        private static float Over => _area.worldBound.yMin > 1f ? _area.worldBound.yMin : HeaderHeight + 48f;

        /// <summary>The window made larger for a panel that does not fit, as far as its screen goes.</summary>
        private static void Room(Cell cell, float[] at)
        {
            if (_host == null || _host.Maximized) return;
            int width = (int)((at[0] + cell.Bounds.width * cell.Scale + 2f * Rim + Gap) * _scale), height = (int)((Over + at[1] + GripHeight + cell.Bounds.height * cell.Scale + Rim + Gap) * _scale);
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

        private static float Wide(Cell cell) => Math.Max(cell.Bounds.width * cell.Scale, NarrowestStrip) + 2f * Rim;

        private static float High(Cell cell) => GripHeight + cell.Bounds.height * cell.Scale + Rim;

        private static void Sized(Cell cell)
        {
            cell.Box.style.width = new StyleLength(Wide(cell));
            cell.Inner.style.height = new StyleLength(cell.Bounds.height * cell.Scale);
            cell.Panel.Put(-cell.Bounds.x * cell.Scale, -cell.Bounds.y * cell.Scale, cell.Scale);
        }

        /// <summary>The client's own frame in a panel, which lays out more when it is larger: more lines of chat, more of the map.</summary>
        private static ResizableWindow Resizable(VisualElement element, int depth)
        {
            var window = element.TryCast<ResizableWindow>();
            if (window != null) return window.cornerResizable || window.horizontalResizable || window.verticalResizable ? window : null;
            for (int i = 0; depth < 8 && window == null && i < element.hierarchy.childCount; i++) window = Resizable(element.hierarchy[i], depth + 1);
            return window;
        }

        /// <summary>The client told that a frame of its own has another size: it draws the map again for it.</summary>
        private static void Redrawn(Cell cell)
        {
            try { cell.Window.OnResizeStepApplied(); }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Panels on another screen: {cell.Name} was not drawn again for its size: {ex.Message}"); }
        }

        /// <summary>
        /// What the client's frame was, for when it goes back. The client's own handles on its sides are taken away
        /// meanwhile: they lie where this window's are, and reckon with the edges of the game's screen.
        /// </summary>
        private static void Hold(Cell cell)
        {
            var style = cell.Window.style;
            (cell.Width, cell.Height, cell.Left, cell.Top, cell.Right, cell.Bottom) = (style.width, style.height, style.left, style.top, style.right, style.bottom);
            (cell.LeastWide, cell.MostWide, cell.LeastHigh, cell.MostHigh) = (style.minWidth, style.maxWidth, style.minHeight, style.maxHeight);
            var handles = HandlesOf(cell);
            if (handles == null) return;
            cell.Handles = handles.style.display;
            handles.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
        }

        /// <summary>What holds the client's own handles; none if what the frame shows were in it as well.</summary>
        private static VisualElement HandlesOf(Cell cell)
        {
            var handles = cell.Window.resizeHandlesContainer;
            if (handles == null) return null;
            for (var over = cell.Window.content; over != null; over = over.hierarchy.parent) if (over.Pointer == handles.Pointer) return null;
            return handles;
        }

        private static void LetGo(Cell cell)
        {
            var style = cell.Window.style;
            (style.width, style.height, style.left, style.top, style.right, style.bottom) = (cell.Width, cell.Height, cell.Left, cell.Top, cell.Right, cell.Bottom);
            (style.minWidth, style.maxWidth, style.minHeight, style.maxHeight) = (cell.LeastWide, cell.MostWide, cell.LeastHigh, cell.MostHigh);
            var handles = HandlesOf(cell);
            if (handles != null) handles.style.display = cell.Handles;
            if (cell.Panel.Here) Redrawn(cell);
        }

        private static Vector2 Allowed(Vector2 size)
            => new Vector2(Mathf.Clamp(size.x, 100f, _layer.layout.width), Mathf.Clamp(size.y, 60f, _layer.layout.height));

        private static void Stretch(Cell cell, Vector2 size)
        {
            size = Allowed(size);
            var style = cell.Window.style;
            // The minimap stands in the corner of the client's screen: made larger from there it would be cut off.
            var over = cell.Window.hierarchy.parent;
            if (over != null && cell.Window.resolvedStyle.position == Position.Absolute && over.layout.width >= _layer.layout.width * 0.95f && over.layout.height >= _layer.layout.height * 0.95f)
            {
                var at = cell.Window.layout;
                style.left = new StyleLength(Mathf.Clamp(at.x, 0f, Math.Max(0f, over.layout.width - size.x)));
                style.top = new StyleLength(Mathf.Clamp(at.y, 0f, Math.Max(0f, over.layout.height - size.y)));
                style.right = style.bottom = new StyleLength(StyleKeyword.Auto);
            }
            // The client gives the chat and the minimap the size it has kept for them again, soon after. Between these
            // limits that changes nothing.
            style.width = style.minWidth = style.maxWidth = new StyleLength(size.x);
            style.height = style.minHeight = style.maxHeight = new StyleLength(size.y);
            Redrawn(cell);
        }

        /// <summary>What is remembered of a panel, in full: an earlier version kept its place alone.</summary>
        private static float[] Of(Cell cell)
        {
            float[] at = _kept.Panels[cell.Name];
            if (at.Length < 5) { Array.Resize(ref at, 5); at[2] = cell.Scale; _kept.Panels[cell.Name] = at; }
            return at;
        }

        private static void Release(Cell cell)
        {
            // In the game it has its own size again.
            if (cell.Window != null) LetGo(cell);
            cell.Panel.Return();
            Emptied(cell.Name, cell.Panel.Element);
            Forget(cell);
        }

        private static void Forget(Cell cell)
        {
            if (_dragged == cell) _dragged = null;
            if (_stretched == cell) _stretched = null;
            if (_lit == cell) _lit = null;
            cell.Panel.Stage.RemoveFromHierarchy();
            cell.Box.RemoveFromHierarchy();
            Cells.Remove(cell.Name);
        }

        // ─── Slots ──────────────────────────────────────────────────────────────────────

        private const int FramesToSettle = 4;
        private static readonly List<(string Name, SlotGrid Grid, int At, Action Then)> _emptied = new List<(string, SlotGrid, int, Action)>();

        /// <summary>
        /// The client's slots leave their grid when it is taken out of an interface, as every panel is on its way to the
        /// window and back: the action bar came back without any. They are made again once the panel stands.
        /// </summary>
        private static void Emptied(string name, VisualElement panel)
        {
            if (panel.panel == null) return;
            void Look(VisualElement element, int depth)
            {
                var grid = element.TryCast<SlotGrid>();
                if (grid != null) { _emptied.Add((name, grid, Time.frameCount + FramesToSettle, null)); return; }
                for (int i = 0; depth < 24 && i < element.hierarchy.childCount; i++) Look(element.hierarchy[i], depth + 1);
            }
            Look(panel, 0);
        }

        private static void Refill()
        {
            for (int i = _emptied.Count - 1; i >= 0; i--)
            {
                var (name, grid, at, then) = _emptied[i];
                if (Time.frameCount < at) continue;
                _emptied.RemoveAt(i);
                if (grid.panel == null) continue;
                try
                {
                    if (then != null) { then(); continue; }
                    var data = grid.slotDataList;
                    if (data == null || data.Count == 0)
                    {
                        grid.Refresh();
                        MelonLogger.Msg($"[JondoFix] Panels on another screen: {name} has {Slots(grid, 0)} slots again, and the client's list for them is empty.");
                        continue;
                    }
                    // Clearing the grid empties the client's own list with it, so what was in the slots is put back.
                    var copy = Copied(data);
                    grid.ClearGrid();
                    // Those put by for later use may be in it twice by now, once for each time they left.
                    grid.m_slotPool?.Clear();
                    if (data.Count == 0) for (int n = 0; n < copy.Count; n++) data.Add(copy[n]);
                    if ((grid.slotDataList?.Count ?? 0) != copy.Count) grid.slotDataList = data;
                    grid.Refresh();
                    _emptied.Add((name, grid, Time.frameCount + FramesToSettle, () =>
                    {
                        bool missing = (grid.slotDataList?.Count ?? 0) == 0 || Slots(grid, 0) == 0;
                        if (missing)
                        {
                            grid.slotDataList = copy;
                            grid.RefreshSlots();
                        }
                        int filled = 0;
                        for (int n = 0; n < copy.Count; n++) if (copy[n] != null) filled++;
                        MelonLogger.Msg($"[JondoFix] Panels on another screen: {name} has {Slots(grid, 0)} slots again, {filled} of {copy.Count} with something in them{(missing ? ", when told twice" : "")}.");
                    }));
                }
                catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Panels on another screen: the slots of {name} were not made again: {ex.Message}"); }
            }
        }

        /// <summary>A list of the client's with the same in it, whatever its scrambled name for that is.</summary>
        private static Il2CppSystem.Collections.Generic.List<T> Copied<T>(Il2CppSystem.Collections.Generic.List<T> list)
        {
            var copy = new Il2CppSystem.Collections.Generic.List<T>();
            for (int i = 0; i < list.Count; i++) copy.Add(list[i]);
            return copy;
        }

        private static int Slots(VisualElement element, int depth)
        {
            if (element.TryCast<Slot>() != null) return 1;
            int found = 0;
            for (int i = 0; depth < 12 && i < element.hierarchy.childCount; i++) found += Slots(element.hierarchy[i], depth + 1);
            return found;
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

        private static readonly Vector2 Outside = new Vector2(-10000f, -10000f);

        private static void Input()
        {
            Mouse(!_host.Inside);
            // A press brought the game forward, and with it the keyboard: a line to type in is only told once that is done.
            if (!Application.isFocused && _host.Buttons != 0)
            {
                if (_focusAsked == 0f) _focusAsked = Time.unscaledTime;
                if (Time.unscaledTime - _focusAsked < 0.5f) return;
            }
            else _focusAsked = 0f;

            var at = new Vector2(_host.LocalX, _host.LocalY) / _scale;
            if (_dragged != null) Drag(at);
            if (_stretched != null) Pull(at);

            while (_host.TryTake(out var happened))
            {
                var point = new Vector2(happened.X, happened.Y) / _scale;
                int button = happened.Button == 1 ? 0 : happened.Button == 2 ? 1 : 2;
                switch (happened.What)
                {
                    case CapsuleHost.Kind.Wheel:
                        Tell(point, WheelEvent.GetPooled(new Vector3(0f, -3f * happened.Notches, 0f), point, Held()));
                        break;
                    case CapsuleHost.Kind.Up:
                        if (button == 0 && (_dragged != null || _stretched != null)) { Dropped(); break; }
                        // One that began on the window's own buttons is not the panels' affair.
                        if (!_down.Remove(button)) break;
                        Tell(point, PointerEventBase<PointerUpEvent>.GetPooled(EventType.MouseUp, point, Vector2.zero, button, _clicks, Held(), 0));
                        break;
                    default:
                        if (button == 0 && Press(point)) { if (_host == null) return; break; }
                        _clicks = Time.unscaledTime - _pressedAt < 0.4f ? _clicks + 1 : 1;
                        _pressedAt = Time.unscaledTime;
                        _down.Add(button);
                        Move(point);
                        Tell(point, PointerEventBase<PointerDownEvent>.GetPooled(EventType.MouseDown, point, Vector2.zero, button, _clicks, Held(), 0));
                        _keysUntil = Time.frameCount + 3;
                        break;
                }
            }
            var over = _stretched;
            int sides = _sides;
            if (over == null && (_dragged != null || _down.Count > 0 || !_host.Inside || _host.Moving || !SidesAt(at, out over, out sides))) (over, sides) = (null, 0);
            _host.Over(sides);
            Light(over);
            // On a rim the mouse is not on the panel in it.
            Move(over == null && _host.Inside && !_host.Moving ? at : Outside);
        }

        /// <summary>The panel whose rim is there, and the sides of it that a press takes hold of. What lies under another panel is not there.</summary>
        private static bool SidesAt(Vector2 at, out Cell cell, out int sides)
        {
            (cell, sides) = (null, 0);
            for (int i = _area.hierarchy.childCount - 1; i >= 0; i--)
            {
                var box = _area.hierarchy[i];
                cell = Cells.Values.FirstOrDefault(c => c.Box.Pointer == box.Pointer);
                if (cell == null || cell.Hidden) continue;
                var its = box.worldBound;
                sides = CapsulePlaces.SidesAt(new CapsulePlaces.Box(its.x, its.y, its.width, its.height), at.x, at.y);
                if (sides < 0) continue;
                return sides != 0;
            }
            return false;
        }

        /// <summary>The rim under the mouse in another colour, so that it is seen to be one.</summary>
        private static void Light(Cell cell)
        {
            if (_lit == cell) return;
            if (_lit != null) Coloured(_lit, Bar);
            _lit = cell;
            if (cell != null) Coloured(cell, Gold);
        }

        private static void Coloured(Cell cell, Color colour)
            => cell.Box.style.borderLeftColor = cell.Box.style.borderRightColor = cell.Box.style.borderBottomColor = new StyleColor(colour);

        private static readonly HashSet<int> _down = new HashSet<int>();

        private static void Move(Vector2 to)
        {
            if (to == _mouseAt) return;
            var by = _mouseAt == Outside || to == Outside ? Vector2.zero : to - _mouseAt;
            _mouseAt = to;
            Tell(to, PointerEventBase<PointerMoveEvent>.GetPooled(EventType.MouseMove, to, by, 0, 0, Held(), 0));
        }

        /// <summary>One thing the mouse did, told to the second interface as Unity would.</summary>
        private static void Tell(Vector2 at, EventBase told)
        {
            var panel = _root.panel;
            PointerDeviceState.SavePointerPosition(PointerId.mousePointerId, new Vector3(at.x, at.y, 0f), panel, ContextType.Player);
            panel.visualTree.SendEvent(told);
            told.Dispose();
        }

        /// <summary>Ctrl, Shift and Alt, as they are held.</summary>
        private static EventModifiers Held()
        {
            var keys = UnityEngine.InputSystem.Keyboard.current;
            var held = EventModifiers.None;
            if (keys == null) return held;
            if (keys.shiftKey.isPressed) held |= EventModifiers.Shift;
            if (keys.ctrlKey.isPressed) held |= EventModifiers.Control;
            if (keys.altKey.isPressed) held |= EventModifiers.Alt;
            return held;
        }

        private static UnityEngine.InputSystem.Mouse _offMouse;

        /// <summary>
        /// The game's own mouse, off while the pointer is on the window: the game would take a press there for one beside
        /// its interface, walk, and take the keyboard from the chat.
        /// </summary>
        private static void Mouse(bool on)
        {
            if (on == (_offMouse == null)) return;
            if (on)
            {
                var mouse = _offMouse;
                _offMouse = null;
                UnityEngine.InputSystem.InputSystem.EnableDevice(mouse);
                return;
            }
            var its = UnityEngine.InputSystem.Mouse.current;
            // Not in the middle of something held in the game.
            if (its == null || its.leftButton.isPressed || its.rightButton.isPressed) return;
            UnityEngine.InputSystem.InputSystem.DisableDevice(its, false);
            _offMouse = its;
        }

        private static IntPtr _typedIn;
        private static int _keysUntil;
        private static GameObject _keyboard;

        /// <summary>
        /// The client's event system gives the keys to an object that stands for the interface being typed in. Unity makes
        /// one for each interface; should this one have none, it gets it here.
        /// </summary>
        private static void Keyboard()
        {
            var panel = _root.panel.Cast<BaseRuntimePanel>();
            _keyboard = panel.selectableGameObject;
            bool had = _keyboard != null;
            if (!had)
            {
                _keyboard = new GameObject("JondoAscendiaCapsuleKeys");
                _keyboard.transform.SetParent(_object.transform);
                _keyboard.AddComponent(Il2CppType.Of<PanelEventHandler>()).Cast<PanelEventHandler>().panel = panel.Cast<IPanel>();
                panel.selectableGameObject = _keyboard;
            }
            MelonLogger.Msg($"[JondoFix] Panels on another screen: keys by {(had ? "Unity's own object" : "an object made here")}, event system {(UnityEngine.EventSystems.EventSystem.current != null ? UnityEngine.EventSystems.EventSystem.current.name : "none")}.");
        }

        /// <summary>
        /// The keys go to the interface that was last pressed on. The client puts the cursor in the chat's line by itself
        /// too, when Enter is pressed: then they have to follow it here.
        /// </summary>
        private static void Keys()
        {
            var typedIn = _root.panel.focusController?.focusedElement?.Pointer ?? IntPtr.Zero;
            bool changed = typedIn != _typedIn;
            _typedIn = typedIn;
            if (typedIn == IntPtr.Zero || !changed && Time.frameCount > _keysUntil) return;
            if (changed && _keysTold++ < 5) MelonLogger.Msg($"[JondoFix] Panels on another screen: typing in {_root.panel.focusController.focusedElement.TryCast<VisualElement>()?.name}.");
            var events = UnityEngine.EventSystems.EventSystem.current;
            if (events != null && _keyboard != null)
            {
                if (events.currentSelectedGameObject != _keyboard) events.SetSelectedGameObject(_keyboard);
                return;
            }
            var system = UIElementsRuntimeUtility.defaultEventSystem;
            var panel = _root.panel.TryCast<RuntimePanel>();
            if (system != null && panel != null && system.focusedPanel?.Pointer != panel.Pointer) system.focusedPanel = panel;
        }

        private static int _keysTold;

        /// <summary>A press on the window's own buttons and handles. False when it is for the game's panels.</summary>
        private static bool Press(Vector2 at)
        {
            if (SidesAt(at, out var pulled, out int sides) && at.y > _area.worldBound.yMin)
            {
                _stretched = pulled;
                _stretchedFrom = at;
                _sides = sides;
                _refused = 0;
                _scaleFrom = pulled.Scale;
                _sizeFrom = pulled.Window != null ? new Vector2(pulled.Window.layout.width, pulled.Window.layout.height) : pulled.Bounds.size;
                _farFrom = new Vector2(Of(pulled)[0] + Wide(pulled), Of(pulled)[1] + High(pulled));
                pulled.Box.BringToFront();
                return true;
            }
            string does = null;
            for (var hit = _root.panel.Pick(at); hit != null && does == null; hit = hit.hierarchy.parent)
                if (hit.name != null && hit.name.StartsWith(Mine, StringComparison.Ordinal)) does = hit.name.Substring(Mine.Length);
            if (does == null) return false;
            string on = does.Contains(':') ? does.Substring(does.IndexOf(':') + 1) : "";
            if (does == "close") Toggle();
            else if (does == "minimize") _host.Minimize();
            else if (does == "maximize") _host.Maximize();
            else if ((does.StartsWith("smaller:", StringComparison.Ordinal) || does.StartsWith("larger:", StringComparison.Ordinal)) && Cells.TryGetValue(on, out var zoomed))
            {
                if (zoomed.Hidden) return true;
                Zoom(zoomed, zoomed.Scale * (does[0] == 'l' ? 1.2f : 1f / 1.2f));
                Room(zoomed, _kept.Panels[on]);
                Save();
            }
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
                    _kept.Places[on] = _kept.Panels[on];
                    _kept.Panels.Remove(on);
                }
                else _kept.Panels[on] = Before(on);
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
            float[] kept = Of(_dragged);
            (kept[0], kept[1]) = (left, top);
        }

        /// <summary>A panel pulled by its rim: made larger by its own frame where it has one, else drawn larger.</summary>
        private static void Pull(Vector2 at)
        {
            var cell = _stretched;
            var by = at - _stretchedFrom;
            by.x = (_sides & CapsulePlaces.OnRight) != 0 ? by.x : (_sides & CapsulePlaces.OnLeft) != 0 ? -by.x : 0f;
            by.y = (_sides & CapsulePlaces.OnBottom) != 0 ? by.y : (_sides & CapsulePlaces.OnTop) != 0 ? -by.y : 0f;
            if (cell.Window != null)
            {
                var size = Allowed(_sizeFrom + by / cell.Scale);
                Stretch(cell, size);
                float[] kept = Of(cell);
                (kept[3], kept[4]) = (size.x, size.y);
                var now = cell.Window.layout;
                bool grown = Math.Abs(now.width - _sizeFrom.x) > 2f || Math.Abs(now.height - _sizeFrom.y) > 2f;
                // A frame that stays as it is, whatever it is told: then the panel is drawn larger instead.
                if (grown || size.x - _sizeFrom.x < 24f && size.y - _sizeFrom.y < 24f) _refused = 0;
                else if (++_refused > 10)
                {
                    MelonLogger.Msg($"[JondoFix] Panels on another screen: {cell.Name} keeps its {now.width:0} x {now.height:0} when told {size.x:0} x {size.y:0}; drawn larger instead.");
                    LetGo(cell);
                    cell.Window = null;
                    kept[3] = kept[4] = 0f;
                    _sizeFrom = cell.Bounds.size;
                }
            }
            else
            {
                float across = by.x / Math.Max(1f, _sizeFrom.x * _scaleFrom), along = by.y / Math.Max(1f, _sizeFrom.y * _scaleFrom);
                // By a corner the wider way leads: a low, wide panel would leap with every pixel down.
                bool wide = (_sides & (CapsulePlaces.OnLeft | CapsulePlaces.OnRight)) != 0 && ((_sides & (CapsulePlaces.OnTop | CapsulePlaces.OnBottom)) == 0 || _sizeFrom.x >= _sizeFrom.y);
                Zoom(cell, _scaleFrom * Math.Max(0.1f, 1f + (wide ? across : along)));
            }
            Fit(cell);
            // The side that is not pulled stays where it is.
            float[] place = Of(cell);
            if ((_sides & CapsulePlaces.OnLeft) != 0) cell.Box.style.left = new StyleLength(place[0] = Math.Max(0f, _farFrom.x - Wide(cell)));
            if ((_sides & CapsulePlaces.OnTop) != 0) cell.Box.style.top = new StyleLength(place[1] = Math.Max(0f, _farFrom.y - High(cell)));
        }

        /// <summary>The panel that was moved or pulled let go of.</summary>
        private static void Dropped()
        {
            if (_stretched != null)
                MelonLogger.Msg($"[JondoFix] Panels on another screen: {_stretched.Name} pulled from {_sizeFrom.x * _scaleFrom:0} x {_sizeFrom.y * _scaleFrom:0} to {_stretched.Bounds.width * _stretched.Scale:0} x {_stretched.Bounds.height * _stretched.Scale:0}, {(_stretched.Window != null ? "by its own frame" : $"drawn {_stretched.Scale:0.##} times as large")}.");
            _dragged = _stretched = null;
            // At once: a game that is closed or stops in the next moment must not lose it.
            Save();
        }

        private static void Zoom(Cell cell, float scale)
        {
            cell.Scale = Mathf.Clamp(scale, Smallest, Largest);
            Of(cell)[2] = cell.Scale;
            Sized(cell);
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
            // A large window takes longer to read: fewer pictures then, so that the game is not slowed.
            if (Time.unscaledTime - _drawnAt < Math.Max(1f / FramesPerSecond, _took * 0.006f)) return;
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

            _took = (float)watch.Elapsed.TotalMilliseconds;
            _cost += _took;
            if (++_pictures != 300 || _told) return;
            _told = true;
            MelonLogger.Msg($"[JondoFix] Panels on another screen: {_cost / 300:0.0} ms a picture of {_older.width} x {_older.height}.");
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
            _kept.Places ??= new Dictionary<string, float[]>();
            // A file from before the first layout has the player's own.
            if (_kept.Panels.Count > 0) _kept.Arranged = true;
            if (!_kept.Arranged) (_kept.X, _kept.Maximized) = (int.MinValue, true);
        }

        private static void Remember()
        {
            var at = _host.Normal;
            int width = at.Right - at.Left, height = at.Bottom - at.Top;
            if (_kept.X == at.Left && _kept.Y == at.Top && _kept.Width == width && _kept.Height == height && _kept.Maximized == _host.Maximized) return;
            (_kept.X, _kept.Y, _kept.Width, _kept.Height, _kept.Maximized) = (at.Left, at.Top, width, height, _host.Maximized);
            Save();
        }

        private static void Save()
        {
            try { File.WriteAllText(KeptFile, JsonSerializer.Serialize(_kept)); }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Panels on another screen: not remembered: {ex.Message}"); }
        }
    }
}
