using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using HarmonyLib;
using Il2CppCore.UILogic.GameUICore;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// The maps whose ground is a picture of Ascendia's own (content/ascendia/grounds.json, the file the server reads):
    /// it is drawn under everything on the map, and what the client draws of that map itself is hidden meanwhile.
    /// </summary>
    [HarmonyPatch(typeof(MapInfoUI), nameof(MapInfoUI.OnMapComplementaryInformationsData))]
    internal static class AscendiaGrounds
    {
        /// <summary>Under the characters and whatever the client marks on the cells, which are at 0.</summary>
        private const int Order = -990;

        /// <summary>The client's own pictures of a map, and the black at the sides of the screen.</summary>
        private static readonly string[] MapLayers = { "MergedBackground", "MergedForeground", "Layer_" };
        private static readonly string[] Masks = { "WorldMaskContainer", "FrustumContainer" };

        /// <summary>A picture where the file puts it, and what draws it while its map is shown.</summary>
        private sealed class Piece
        {
            public string Picture;
            public float Width, X, Top;
            public GameObject Holder;
            public SpriteRenderer Figure;
            public Texture2D Texture;
            /// <summary>One that moves has all its frames in the one picture, row by row; 1 stands still.</summary>
            public int Frames = 1, Columns = 1;
            public float Seconds = 1f;
            public readonly List<Sprite> Sprites = new List<Sprite>();
        }

        private sealed class Ground
        {
            public string Name;
            public Piece Whole;
            public List<Piece> Flat = new List<Piece>();
            public HashSet<int> Walk = new HashSet<int>();
        }

        private static Dictionary<long, Ground> _grounds = new Dictionary<long, Ground>();
        private static readonly List<Renderer> Hidden = new List<Renderer>();
        private static DateTime _readAt;
        private static long _map, _shownMap;
        private static int _arrivedAt, _errors;
        private static bool _told, _hooked, _closed;

        /// <summary>The map whose ground is on the screen; 0 for none. In a fight that began there it is still that one.</summary>
        internal static long ShownMap => _shownMap;
        private static Ground _shown;

        /// <summary>The corner of the screen that names the map, and its line of coordinates, level and bonus.</summary>
        private static readonly string[] MapsOwnLines = { "ctr_mapCoordsLevel", "ctr_mapReward" };
        private static MapInfoUI _corner;
        private static TextElement _nameLabel;
        private static readonly List<VisualElement> Unseen = new List<VisualElement>();

        private static void Postfix(MapInfoUI __instance, MapComplementaryInfo message)
        {
            try
            {
                if (message == null) return;
                _map = message.MapId();
                _arrivedAt = Time.frameCount;
                _corner = __instance;
                _nameLabel = null;
            }
            catch (Exception ex) { Warn(ex); }
        }

        /// <summary>
        /// The client's own map can be walked on everywhere: it drew its grid over the sky, and its ways led through the fountain,
        /// where the server refuses them. The cells off the ground are closed as the map arrives.
        /// </summary>
        private static void Close(long map, Il2CppSystem.Collections.Generic.List<Il2CppEditor.AleCore.Data.ClientCellData> cells)
        {
            try
            {
                if (cells == null || !_grounds.TryGetValue(map, out var ground) || ground.Walk.Count == 0) return;
                int closed = 0;
                for (int cell = 0; cell < cells.Count; cell++)
                {
                    var data = cells[cell];
                    if (data == null) continue;
                    data.mov = ground.Walk.Contains(cell);
                    if (!data.mov) closed++;
                }
                if (_closed) return;
                _closed = true;
                MelonLogger.Msg($"[JondoFix] Ground of map {map}: {closed} of {cells.Count} cells closed.");
            }
            catch (Exception ex) { Warn(ex); }
        }

        /// <summary>Each frame after the client's.</summary>
        internal static void Tick()
        {
            try
            {
                if (!_hooked)
                {
                    _hooked = true;
                    Read();
                    ClientNames.HookMapCells(new HarmonyLib.Harmony("jondo.ascendiagrounds"), (map, cells) => { AutoTravel.MapArrives(map, cells); Close(map, cells); });
                }
                if (Time.frameCount % 120 == 0) Read();
                if (_shownMap != 0 && (_shownMap != _map || !_grounds.ContainsKey(_map))) Leave();
                if (!_grounds.TryGetValue(_map, out var ground)) return;
                // Often while the map is still coming, then now and then for what the client adds later.
                int since = Time.frameCount - _arrivedAt;
                if (_shownMap == _map) Move(ground);
                if (_shownMap == _map) NameIt(ground.Name, since);
                if (since % (since < 300 ? 5 : 60) != 0) return;
                var entities = GameObject.Find("entities");
                // Without them the client is not on a map any more: the login, or the choice of a character.
                if (entities == null) { Leave(); return; }
                // Without its picture the map keeps its own look.
                if (!Draw(ground, entities)) { Leave(); return; }
                Hide();
                if (since >= 300 && !_told) Tell(entities);
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static bool Draw(Ground ground, GameObject entities)
        {
            if (!Draw(ground.Whole, entities, Order)) return false;
            _shownMap = _map;
            _shown = ground;
            // What lies on it, over it and still under everything else.
            for (int i = 0; i < ground.Flat.Count; i++) Draw(ground.Flat[i], entities, Order + 1 + i);
            return true;
        }

        private static bool Draw(Piece piece, GameObject entities, int order)
        {
            var texture = AscendiaArt.Picture(piece.Picture);
            if (texture == null) { Remove(piece); return false; }
            if (piece.Holder == null)
            {
                piece.Holder = new GameObject("jondo_ground_" + piece.Picture);
                piece.Figure = piece.Holder.AddComponent<SpriteRenderer>();
                piece.Figure.sortingOrder = order;
                piece.Texture = null;
            }
            if (piece.Texture != texture)
            {
                // Otherwise its last line of pixels shows again at the opposite edge.
                texture.wrapMode = TextureWrapMode.Clamp;
                Forget(piece);
                int rows = (piece.Frames + piece.Columns - 1) / piece.Columns;
                float width = texture.width / piece.Columns, height = texture.height / rows;
                for (int i = 0; i < piece.Frames; i++)
                {
                    // The first row is the top one, and a texture is measured from its bottom.
                    var place = new Rect(i % piece.Columns * width, texture.height - (i / piece.Columns + 1) * height, width, height);
                    var sprite = Sprite.Create(texture, place, new Vector2(0.5f, 1f), width / piece.Width);
                    sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    piece.Sprites.Add(sprite);
                }
                piece.Figure.sprite = piece.Sprites[0];
                piece.Texture = texture;
            }
            var at = new Vector3(piece.X, piece.Top, entities.transform.position.z);
            if (piece.Holder.transform.position != at) piece.Holder.transform.position = at;
            var actor = entities.GetComponentInChildren<Renderer>();
            if (actor != null && piece.Figure.sortingLayerID != actor.sortingLayerID) piece.Figure.sortingLayerID = actor.sortingLayerID;
            return true;
        }

        /// <summary>What lies on the ground and moves, at its frame of this moment.</summary>
        private static void Move(Ground ground)
        {
            foreach (var piece in ground.Flat)
                if (piece.Sprites.Count > 1 && piece.Figure != null)
                    piece.Figure.sprite = piece.Sprites[(int)(Time.time / piece.Seconds * piece.Frames) % piece.Frames];
        }

        private static void Forget(Piece piece)
        {
            foreach (var sprite in piece.Sprites)
                if (sprite != null) UnityEngine.Object.Destroy(sprite);
            piece.Sprites.Clear();
        }

        private static void Remove(Piece piece)
        {
            Forget(piece);
            if (piece.Holder != null) UnityEngine.Object.Destroy(piece.Holder);
            piece.Holder = null;
            piece.Figure = null;
            piece.Texture = null;
        }

        /// <summary>
        /// The map's name in the corner, written again whenever the client writes its own. While the world map is open
        /// the corner names what the mouse is on there, so it is left alone.
        /// </summary>
        private static void NameIt(string name, int since)
        {
            if (_corner == null) return;
            if (_nameLabel == null || since % 60 == 0)
            {
                var root = _corner.Root();
                _nameLabel = NativeShop.FindNode(root, "lbl_mapName", 0)?.TryCast<TextElement>();
                foreach (string line in MapsOwnLines)
                {
                    var element = NativeShop.FindNode(root, line, 0);
                    if (element == null || Unseen.Any(e => e.Pointer == element.Pointer)) continue;
                    element.style.visibility = new StyleEnum<Visibility>(Visibility.Hidden);
                    Unseen.Add(element);
                }
            }
            if (_nameLabel != null && !_corner.m_isMapOpened && _nameLabel.text != name) _nameLabel.text = name;
        }

        private static void Hide()
        {
            foreach (var renderer in UnityEngine.Object.FindObjectsOfType<Renderer>())
                if (renderer.enabled && IsTheMaps(renderer))
                {
                    renderer.enabled = false;
                    Hidden.Add(renderer);
                }
        }

        private static bool IsTheMaps(Renderer renderer)
        {
            string name = renderer.gameObject.name;
            if (MapLayers.Any(layer => name.StartsWith(layer, StringComparison.Ordinal))) return true;
            for (var t = renderer.transform; t != null; t = t.parent)
                if (Masks.Contains(t.name)) return true;
            return false;
        }

        /// <summary>The picture taken away, and what was hidden shown again if it is still there.</summary>
        private static void Leave()
        {
            _shownMap = 0;
            if (_shown != null)
            {
                Remove(_shown.Whole);
                foreach (var piece in _shown.Flat) Remove(piece);
                _shown = null;
            }
            foreach (var renderer in Hidden)
                if (renderer != null) renderer.enabled = true;
            Hidden.Clear();
            // The name is the client's to write: it did when the next map came.
            _nameLabel = null;
            foreach (var element in Unseen) element.style.visibility = new StyleEnum<Visibility>(StyleKeyword.Null);
            Unseen.Clear();
        }

        /// <summary>Once, for the log: where the picture is, what sees it, and what else is drawn there.</summary>
        private static void Tell(GameObject entities)
        {
            _told = true;
            var b = _shown.Whole.Figure.bounds;
            MelonLogger.Msg($"[JondoFix] Ground of map {_map}: x {b.min.x:0}..{b.max.x:0}, y {b.min.y:0}..{b.max.y:0}, layer {_shown.Whole.Figure.sortingLayerName}, {Hidden.Count} renderer(s) hidden.");
            foreach (var camera in Camera.allCameras)
                MelonLogger.Msg($"[JondoFix]   camera {camera.name} at {camera.transform.position.x:0},{camera.transform.position.y:0} size {camera.orthographicSize:0} aspect {camera.aspect:0.00}");
            for (int i = 0; i < Math.Min(entities.transform.childCount, 5); i++)
            {
                var child = entities.transform.GetChild(i);
                MelonLogger.Msg($"[JondoFix]   actor {child.name} at {child.position.x:0.#},{child.position.y:0.#}");
            }
            foreach (var other in UnityEngine.Object.FindObjectsOfType<Renderer>().Where(r => r.enabled).Take(40))
                MelonLogger.Msg($"[JondoFix]   drawn: {other.gameObject.name} under {other.transform.root.name}, {other.sortingLayerName}/{other.sortingOrder}");
        }

        private static void Read()
        {
            string path = JondoFixMod.DataFile(Path.Combine("content", "ascendia", "grounds.json"));
            var written = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
            if (written == _readAt) return;
            var grounds = new Dictionary<long, Ground>();
            if (written != default)
            {
                string text;
                try { text = File.ReadAllText(path); }
                catch (IOException) { return; } // Being written now: the next look reads it.
                _readAt = written;
                using var doc = JsonDocument.Parse(text);
                foreach (var row in doc.RootElement.GetProperty("grounds").EnumerateArray())
                {
                    var ground = new Ground { Name = row.GetProperty("name").GetString(), Whole = PieceOf(row) };
                    // What the list of zaaps calls it.
                    if (row.TryGetProperty("zaap", out var zaap)) JondoRenames.AddName(zaap.GetProperty("nameId").GetInt32(), ground.Name);
                    if (row.TryGetProperty("walk", out var walk)) ground.Walk.UnionWith(walk.EnumerateArray().SelectMany(Cells));
                    if (row.TryGetProperty("flat", out var flat)) ground.Flat.AddRange(flat.EnumerateArray().Select(PieceOf));
                    grounds[row.GetProperty("map").GetInt64()] = ground;
                }
            }
            _readAt = written;
            if (_shownMap != 0) Leave();
            _grounds = grounds;
        }

        /// <summary>A cell, or "a-b" for every cell from a to b.</summary>
        private static IEnumerable<int> Cells(JsonElement entry)
        {
            if (entry.ValueKind == JsonValueKind.Number) return new[] { entry.GetInt32() };
            var ends = entry.GetString().Split('-').Select(int.Parse).ToArray();
            return Enumerable.Range(ends[0], ends[1] - ends[0] + 1);
        }

        private static Piece PieceOf(JsonElement row) => new Piece
        {
            Picture = row.GetProperty("picture").GetString(),
            Width = row.GetProperty("width").GetSingle(),
            X = row.GetProperty("x").GetSingle(),
            Top = row.GetProperty("top").GetSingle(),
            Frames = row.TryGetProperty("frames", out var frames) ? frames.GetInt32() : 1,
            Columns = row.TryGetProperty("columns", out var columns) ? columns.GetInt32() : 1,
            Seconds = row.TryGetProperty("seconds", out var seconds) ? seconds.GetSingle() : 1f,
        };

        private static void Warn(Exception ex)
        {
            if (_errors++ < 5) MelonLogger.Warning($"[JondoFix] Ascendia grounds: {ex.Message}");
        }
    }
}
