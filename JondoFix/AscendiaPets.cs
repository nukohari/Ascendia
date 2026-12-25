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
    /// The pets of Ascendia's own (those of content/ascendia/items.json with a "pet") beside their owners on the map.
    /// </summary>
    /// <remarks>
    /// The client's own pets are moved by skeletons, which one drawing does not have, so these are frames of the drawing,
    /// drawn here and flown by <see cref="PetSteps"/>. Who has one is the server's answer (<c>ascendia/pets</c>), asked
    /// with the session's own token: again as soon as the actors on the map change, and every couple of seconds besides.
    /// </remarks>
    internal static class AscendiaPets
    {
        private const float Again = 2f, AtLeast = 0.3f, WhenOff = 60f;

        private sealed class Loop
        {
            public string Picture;
            public int Frames, Columns;
            public float Seconds;
            public Texture2D Texture;
            public Sprite[] Sprites = Array.Empty<Sprite>();
        }

        private sealed class Kind
        {
            public float Height;
            public Vector2 Feet;
            public Loop Hover, Fly;
        }

        private sealed class Drawn
        {
            public int Item;
            public GameObject Owner, Holder;
            public Renderer Model;
            public SpriteRenderer Figure;
            public readonly PetSteps Steps = new PetSteps();
        }

        private static Dictionary<int, Kind> _kinds;
        private static readonly Dictionary<long, Drawn> Shown = new Dictionary<long, Drawn>();
        private static volatile Dictionary<long, int> _wanted = new Dictionary<long, int>();
        private static volatile bool _asking, _off;
        private static float _askedAt = -WhenOff;
        private static HashSet<long> _present = new HashSet<long>();
        private static bool _changed, _told;

        /// <summary>Each frame after the client's.</summary>
        internal static void Tick()
        {
            if (MonsterGroupTooltip.Token.Length == 0) return;
            _kinds ??= Read();
            if (_kinds.Count == 0) return;
            if (Time.frameCount % 15 == 0) Find();
            foreach (var drawn in Shown.Values) Follow(drawn);
        }

        private static Dictionary<int, Kind> Read()
        {
            var kinds = new Dictionary<int, Kind>();
            string file = JondoFixMod.DataFile(Path.Combine("content", "ascendia", "items.json"));
            if (!File.Exists(file)) return kinds;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var item in doc.RootElement.GetProperty("items").EnumerateArray())
            {
                if (!item.TryGetProperty("pet", out var pet)) continue;
                var feet = pet.GetProperty("feet");
                kinds[item.GetProperty("id").GetInt32()] = new Kind
                {
                    Height = pet.GetProperty("height").GetSingle(),
                    Feet = new Vector2(feet[0].GetSingle(), feet[1].GetSingle()),
                    Hover = LoopOf(pet.GetProperty("hover")),
                    Fly = LoopOf(pet.GetProperty("fly")),
                };
            }
            return kinds;
        }

        private static Loop LoopOf(JsonElement row) => new Loop
        {
            Picture = row.GetProperty("picture").GetString(),
            Frames = row.GetProperty("frames").GetInt32(),
            Columns = row.GetProperty("columns").GetInt32(),
            Seconds = row.GetProperty("seconds").GetSingle(),
        };

        /// <summary>The players on the map: asks about them when it is time, and gives and takes away what the last answer says.</summary>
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
                    // A player's id is positive; monsters and NPCs have none of these.
                    if (cut >= 0 && long.TryParse(name.Substring(cut + 1), out long id) && id > 0 && child.gameObject.activeInHierarchy)
                        actors[id] = child.gameObject;
                }
            }
            if (!_present.SetEquals(actors.Keys))
            {
                _present = new HashSet<long>(actors.Keys);
                _changed = true;
            }
            if (actors.Count > 0) Ask();

            var wanted = _wanted;
            foreach (long id in Shown.Keys.ToList())
            {
                var drawn = Shown[id];
                if (drawn.Holder != null && actors.ContainsKey(id) && wanted.TryGetValue(id, out int item) && item == drawn.Item) continue;
                if (drawn.Holder != null) UnityEngine.Object.Destroy(drawn.Holder);
                Shown.Remove(id);
            }
            foreach (var pair in wanted)
            {
                if (!actors.TryGetValue(pair.Key, out var owner) || !_kinds.TryGetValue(pair.Value, out var kind)) continue;
                Refresh(kind.Hover, kind);
                Refresh(kind.Fly, kind);
                if (kind.Hover.Sprites.Length == 0 || kind.Fly.Sprites.Length == 0) continue;
                if (!Shown.TryGetValue(pair.Key, out var drawn))
                {
                    var holder = new GameObject("jondo_pet_" + kind.Hover.Picture);
                    Shown[pair.Key] = drawn = new Drawn { Item = pair.Value, Holder = holder, Figure = holder.AddComponent<SpriteRenderer>() };
                    // Nothing to see until its owner is.
                    drawn.Figure.enabled = false;
                }
                // The client may make its actor anew, on the same map: the pet stays where it was.
                drawn.Owner = owner;
                if (drawn.Model == null || !drawn.Model.transform.IsChildOf(owner.transform)) drawn.Model = owner.GetComponentInChildren<Renderer>();
            }
            if (_told || Shown.Count == 0) return;
            _told = true;
            MelonLogger.Msg($"[JondoFix] Ascendia pets: {Shown.Count} of {wanted.Count} drawn beside their owners.");
        }

        /// <summary>A step after its owner, with its owner's depth; hidden while its owner is.</summary>
        private static void Follow(Drawn drawn)
        {
            if (drawn.Holder == null) return;
            bool visible = drawn.Owner != null && drawn.Owner.activeInHierarchy && drawn.Model != null && drawn.Model.enabled;
            if (drawn.Figure.enabled != visible) drawn.Figure.enabled = visible;
            if (!visible) return;

            var kind = _kinds[drawn.Item];
            var at = drawn.Owner.transform.position;
            var steps = drawn.Steps;
            steps.Step(at.x, at.y, Time.deltaTime, kind.Hover.Seconds, kind.Fly.Seconds);
            if (kind.Hover.Sprites.Length == 0 || kind.Fly.Sprites.Length == 0) return;
            var (flies, frame) = steps.Shows(kind.Hover.Sprites.Length, kind.Fly.Sprites.Length);
            drawn.Figure.sprite = (flies ? kind.Fly : kind.Hover).Sprites[frame];
            drawn.Holder.transform.position = new Vector3(steps.X, steps.Y, at.z);
            // It turns round as a sheet of paper does, never quite edge on.
            float width = Math.Max(0.12f, Math.Abs(steps.Turn));
            drawn.Holder.transform.localScale = new Vector3(steps.Turn < 0f ? -width : width, 1f, 1f);

            if (drawn.Figure.sortingLayerID != drawn.Model.sortingLayerID) drawn.Figure.sortingLayerID = drawn.Model.sortingLayerID;
            if (drawn.Figure.sortingOrder != drawn.Model.sortingOrder) drawn.Figure.sortingOrder = drawn.Model.sortingOrder;
            var material = drawn.Model.sharedMaterial;
            if (material == null || material.renderQueue <= 0) return;
            // Behind its owner always: it never covers them, and where they do not touch it makes no difference.
            int queue = material.renderQueue - 1;
            if (drawn.Figure.material.renderQueue != queue) drawn.Figure.material.renderQueue = queue;
        }

        /// <summary>A loop's picture cut into its frames, again when the file changed.</summary>
        private static void Refresh(Loop loop, Kind kind)
        {
            var texture = AscendiaArt.Picture(loop.Picture);
            if (texture == loop.Texture) return;
            foreach (var old in loop.Sprites) if (old != null) UnityEngine.Object.Destroy(old);
            loop.Texture = texture;
            loop.Sprites = Array.Empty<Sprite>();
            if (texture == null) return;
            int rows = (loop.Frames + loop.Columns - 1) / loop.Columns;
            float width = texture.width / loop.Columns, height = texture.height / rows;
            var sprites = new Sprite[loop.Frames];
            for (int i = 0; i < sprites.Length; i++)
            {
                // The first row is the top one, and a texture is measured from its bottom.
                var place = new Rect(i % loop.Columns * width, texture.height - (i / loop.Columns + 1) * height, width, height);
                sprites[i] = Sprite.Create(texture, place, kind.Feet, height / kind.Height);
                sprites[i].hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            loop.Sprites = sprites;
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
                    var (code, body) = await AdminItemsUi.PostAsync("ascendia/pets", request);
                    // A server without them, or from before them, is asked once a minute.
                    if (code == 404) { _off = true; return; }
                    if (code != 200) return;
                    using var doc = JsonDocument.Parse(body);
                    var wanted = new Dictionary<long, int>();
                    foreach (var pet in doc.RootElement.GetProperty("pets").EnumerateArray())
                        wanted[pet.GetProperty("actor").GetInt64()] = pet.GetProperty("item").GetInt32();
                    _wanted = wanted;
                    _off = !doc.RootElement.GetProperty("on").GetBoolean();
                }
                catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Pets: {ex.Message}"); }
                finally { _asking = false; }
            });
        }
    }
}
