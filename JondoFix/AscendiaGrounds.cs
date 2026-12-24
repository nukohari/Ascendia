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

        private sealed class Ground
        {
            public string Name, Picture;
            public float Width, X, Top;
        }

        private static Dictionary<long, Ground> _grounds = new Dictionary<long, Ground>();
        private static readonly List<Renderer> Hidden = new List<Renderer>();
        private static DateTime _readAt;
        private static long _map, _shownMap;
        private static int _arrivedAt, _errors;
        private static bool _told;
        private static GameObject _holder;
        private static SpriteRenderer _figure;
        private static Texture2D _texture;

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

        /// <summary>Each frame after the client's.</summary>
        internal static void Tick()
        {
            try
            {
                if (Time.frameCount % 120 == 0) Read();
                if (_shownMap != 0 && (_shownMap != _map || !_grounds.ContainsKey(_map))) Leave();
                if (!_grounds.TryGetValue(_map, out var ground)) return;
                // Often while the map is still coming, then now and then for what the client adds later.
                int since = Time.frameCount - _arrivedAt;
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
            var texture = AscendiaArt.Picture(ground.Picture);
            if (texture == null) return false;
            if (_holder == null)
            {
                _holder = new GameObject("jondo_ground");
                _figure = _holder.AddComponent<SpriteRenderer>();
                _figure.sortingOrder = Order;
                _texture = null;
            }
            if (_texture != texture)
            {
                // Otherwise its last line of pixels shows again at the opposite edge.
                texture.wrapMode = TextureWrapMode.Clamp;
                if (_figure.sprite != null) UnityEngine.Object.Destroy(_figure.sprite);
                var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 1f), texture.width / ground.Width);
                sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
                _figure.sprite = sprite;
                _texture = texture;
            }
            _shownMap = _map;
            var at = new Vector3(ground.X, ground.Top, entities.transform.position.z);
            if (_holder.transform.position != at) _holder.transform.position = at;
            var actor = entities.GetComponentInChildren<Renderer>();
            if (actor != null && _figure.sortingLayerID != actor.sortingLayerID) _figure.sortingLayerID = actor.sortingLayerID;
            return true;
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
            if (_figure != null && _figure.sprite != null) UnityEngine.Object.Destroy(_figure.sprite);
            if (_holder != null) UnityEngine.Object.Destroy(_holder);
            _holder = null;
            _figure = null;
            _texture = null;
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
            var b = _figure.bounds;
            MelonLogger.Msg($"[JondoFix] Ground of map {_map}: x {b.min.x:0}..{b.max.x:0}, y {b.min.y:0}..{b.max.y:0}, layer {_figure.sortingLayerName}, {Hidden.Count} renderer(s) hidden.");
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
                    grounds[row.GetProperty("map").GetInt64()] = new Ground
                    {
                        Name = row.GetProperty("name").GetString(),
                        Picture = row.GetProperty("picture").GetString(),
                        Width = row.GetProperty("width").GetSingle(),
                        X = row.GetProperty("x").GetSingle(),
                        Top = row.GetProperty("top").GetSingle(),
                    };
            }
            _readAt = written;
            if (_shownMap != 0) Leave();
            _grounds = grounds;
        }

        private static void Warn(Exception ex)
        {
            if (_errors++ < 5) MelonLogger.Warning($"[JondoFix] Ascendia grounds: {ex.Message}");
        }
    }
}
