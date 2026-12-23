using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using MelonLoader;
using UnityEngine;

namespace JondoFix
{
    /// <summary>
    /// A glow in its rarity's colour at the feet of each Ascended Monster, on the map and in fights.
    /// </summary>
    /// <remarks>
    /// Which monsters and which colours is the server's answer (<c>monsters/auras</c>), asked with the session's
    /// own token: again as soon as the actors on the scene change, and every couple of seconds besides. A group
    /// is one actor on the map, its leader, and the others follow it, so an aura names its place in the group.
    /// The glow is this mod's own picture, drawn just under the monster with the monster's own sorting.
    /// </remarks>
    internal static class AscendedAuras
    {
        private const float Again = 2f, AtLeast = 0.3f, WhenOff = 60f;
        /// <summary>The picture's pixels to one of the map's: 256 x 128 drawn over one cell and a half.</summary>
        private const float PixelsPerUnit = 2f;

        private sealed class Drawn
        {
            public GameObject Monster;
            public GameObject Holder;
            public SpriteRenderer Glow;
            public Renderer Model;
            public Color Colour;
        }

        private static readonly Dictionary<(long Actor, int Place), Drawn> Shown = new Dictionary<(long, int), Drawn>();
        private static volatile Dictionary<(long Actor, int Place), string> _wanted = new Dictionary<(long, int), string>();
        private static volatile bool _asking;
        private static volatile bool _off;
        private static float _askedAt = -WhenOff;
        private static HashSet<long> _present = new HashSet<long>();
        private static bool _changed;
        private static Sprite _sprite;
        private static bool _told;

        /// <summary>Each frame after the client's.</summary>
        internal static void Tick()
        {
            if (MonsterGroupTooltip.Token.Length == 0) return;
            if (Time.frameCount % 15 == 0) Find();
            foreach (var drawn in Shown.Values) Follow(drawn);
        }

        /// <summary>The actors on the scene: asks about them when it is time, and draws and removes what the last answer says.</summary>
        private static void Find()
        {
            var actors = new Dictionary<long, GameObject>();
            var entities = GameObject.Find("entities");
            if (entities != null)
            {
                var t = entities.transform;
                for (int i = 0; i < t.childCount; i++)
                {
                    var child = t.GetChild(i);
                    string name = child.name;
                    if (!name.StartsWith(ClientNames.ActorPrefix, StringComparison.Ordinal)) continue;
                    int cut = name.LastIndexOf(ClientNames.BeforeActorId);
                    // A monster's id is negative, whether the name says so or not.
                    if (cut >= 0 && long.TryParse(name.Substring(cut + 1), out long id) && child.gameObject.activeInHierarchy)
                        actors[-Math.Abs(id)] = child.gameObject;
                }
            }
            if (!_present.SetEquals(actors.Keys))
            {
                _present = new HashSet<long>(actors.Keys);
                _changed = true;
            }
            if (actors.Count > 0) Ask();

            var wanted = _wanted;
            var targets = new Dictionary<(long, int), GameObject>();
            foreach (var group in wanted.Keys.GroupBy(k => k.Actor))
            {
                if (!actors.TryGetValue(group.Key, out var actor)) continue;
                List<GameObject> followers = null;
                foreach (var key in group)
                {
                    if (key.Place > 0) followers ??= ClientNames.Followers(actor);
                    var monster = key.Place == 0 ? actor : key.Place <= followers.Count ? followers[key.Place - 1] : null;
                    if (monster != null && monster.activeInHierarchy) targets[key] = monster;
                }
            }

            foreach (var key in Shown.Keys.ToList())
            {
                var drawn = Shown[key];
                if (drawn.Holder != null && targets.TryGetValue(key, out var monster) && drawn.Monster == monster) continue;
                if (drawn.Holder != null) UnityEngine.Object.Destroy(drawn.Holder);
                Shown.Remove(key);
            }
            foreach (var pair in targets)
            {
                if (!Shown.TryGetValue(pair.Key, out var drawn)) Shown[pair.Key] = drawn = Draw(pair.Value);
                if (drawn.Model == null) drawn.Model = pair.Value.GetComponentInChildren<Renderer>();
                if (ColorUtility.TryParseHtmlString(wanted[pair.Key], out var colour)) drawn.Colour = colour;
            }
            if (!_told && Shown.Count > 0)
            {
                _told = true;
                MelonLogger.Msg($"[JondoFix] Ascended Monsters: {Shown.Count} of {wanted.Count} aura(s) drawn, {wanted.Keys.Count(k => k.Place > 0)} of them for followers.");
            }
        }

        private static Drawn Draw(GameObject monster)
        {
            var holder = new GameObject("jondo_ascended_aura");
            var glow = holder.AddComponent<SpriteRenderer>();
            glow.sprite = Picture();
            // Nothing to see until it has its place, its colour and its depth.
            glow.color = Color.clear;
            return new Drawn { Monster = monster, Holder = holder, Glow = glow };
        }

        /// <summary>The glow at its monster's feet, under it, breathing slowly; hidden while the monster itself is.</summary>
        private static void Follow(Drawn drawn)
        {
            if (drawn.Holder == null) return;
            bool visible = drawn.Monster != null && drawn.Monster.activeInHierarchy && drawn.Model != null && drawn.Model.enabled;
            if (drawn.Glow.enabled != visible) drawn.Glow.enabled = visible;
            if (!visible) return;

            drawn.Holder.transform.position = drawn.Monster.transform.position;
            var colour = drawn.Colour;
            colour.a = 0.8f + 0.2f * Mathf.Sin(Time.time * 2.5f);
            drawn.Glow.color = colour;
            if (drawn.Glow.sortingLayerID != drawn.Model.sortingLayerID) drawn.Glow.sortingLayerID = drawn.Model.sortingLayerID;
            if (drawn.Glow.sortingOrder != drawn.Model.sortingOrder) drawn.Glow.sortingOrder = drawn.Model.sortingOrder;
            var material = drawn.Model.sharedMaterial;
            if (material == null) return;
            int queue = material.renderQueue - 1;
            if (queue > 0 && drawn.Glow.material.renderQueue != queue) drawn.Glow.material.renderQueue = queue;
        }

        private static Sprite Picture()
        {
            if (_sprite != null) return _sprite;
            using var stream = typeof(AscendedAuras).Assembly.GetManifestResourceStream("ascended_aura.png");
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            var texture = new Texture2D(2, 2);
            if (!ImageConversion.LoadImage(texture, bytes.ToArray())) throw new InvalidDataException("the glow's picture could not be read");
            texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
            _sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), PixelsPerUnit);
            _sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return _sprite;
        }

        private static void Ask()
        {
            float since = Time.realtimeSinceStartup - _askedAt;
            if (_asking || since < (_off ? WhenOff : _changed ? AtLeast : Again)) return;
            _asking = true;
            _changed = false;
            _askedAt = Time.realtimeSinceStartup;
            var request = new Dictionary<string, object> { ["token"] = MonsterGroupTooltip.Token };
            Task.Run(async () =>
            {
                try
                {
                    var (code, body) = await AdminItemsUi.PostAsync("monsters/auras", request);
                    // A server without Ascended Monsters, or from before them, is asked once a minute.
                    if (code == 404) { _off = true; return; }
                    if (code != 200) return;
                    using var doc = JsonDocument.Parse(body);
                    var wanted = new Dictionary<(long, int), string>();
                    foreach (var aura in doc.RootElement.GetProperty("auras").EnumerateArray())
                        wanted[(aura.GetProperty("actor").GetInt64(), aura.GetProperty("place").GetInt32())] = aura.GetProperty("colour").GetString();
                    _wanted = wanted;
                    _off = !doc.RootElement.GetProperty("on").GetBoolean();
                }
                catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Auras: {ex.Message}"); }
                finally { _asking = false; }
            });
        }
    }
}
