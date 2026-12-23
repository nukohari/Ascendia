using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using MelonLoader;
using UnityEngine;

namespace JondoFix
{
    /// <summary>
    /// A glow in its rarity's colour at the feet of each Ascended Monster, on the map and in fights, and an emblem
    /// over each group of the map that has one, in the colour of its rarest.
    /// </summary>
    /// <remarks>
    /// Which monsters and which colours is the server's answer (<c>monsters/auras</c>), asked with the session's
    /// own token: again as soon as the actors on the scene change, and every couple of seconds besides. A group
    /// is one actor on the map, its leader, and the others follow it, so an aura names its place in the group.
    /// The pictures are AscendiaArt's, which the owner can replace; the glow is drawn just under the monster with the monster's own sorting.
    /// </remarks>
    internal static class AscendedAuras
    {
        private const float Again = 2f, AtLeast = 0.3f, WhenOff = 60f;
        /// <summary>How wide the glow is on the map: one cell and a half.</summary>
        private const float GlowWidth = 128f;
        /// <summary>The emblem: its size on the map, how far over the monsters' heads, and the heights a head is believed at.</summary>
        private const float EmblemSize = 56f, OverTheHead = 34f, LeastHeight = 40f, MostHeight = 260f;

        private sealed class Drawn
        {
            public GameObject Monster;
            public GameObject Holder;
            public SpriteRenderer Glow;
            public Renderer Model;
            public Color Colour;
        }

        private sealed class Emblem
        {
            public List<Drawn> Members = new List<Drawn>();
            public GameObject Holder;
            public SpriteRenderer Sign;
            public Color Colour;
        }

        private static readonly Dictionary<long, Emblem> Emblems = new Dictionary<long, Emblem>();
        private static volatile bool _fighting;
        private static readonly Dictionary<(long Actor, int Place), Drawn> Shown = new Dictionary<(long, int), Drawn>();
        private static volatile Dictionary<(long Actor, int Place), (string Colour, int Rank, string Rarity)> _wanted = new Dictionary<(long, int), (string, int, string)>();
        private static volatile bool _asking;
        private static volatile bool _off;
        private static float _askedAt = -WhenOff;
        private static HashSet<long> _present = new HashSet<long>();
        private static bool _changed;
        private static bool _told;

        /// <summary>Each frame after the client's.</summary>
        internal static void Tick()
        {
            if (MonsterGroupTooltip.Token.Length == 0) return;
            if (Time.frameCount % 15 == 0) Find();
            foreach (var drawn in Shown.Values) Follow(drawn);
            foreach (var emblem in Emblems.Values) Float(emblem);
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
                Dress(drawn.Glow, "aura", GlowWidth, wanted[pair.Key], ref drawn.Colour);
            }
            SetEmblems(wanted);
            if (!_told && Shown.Count > 0)
            {
                _told = true;
                MelonLogger.Msg($"[JondoFix] Ascended Monsters: {Shown.Count} of {wanted.Count} aura(s) drawn, {Shown.Keys.Count(k => k.Place > 0)} of them for followers.");
            }
        }

        /// <summary>One emblem for each group of the map with an aura; none in fights, where each monster stands alone.</summary>
        private static void SetEmblems(Dictionary<(long Actor, int Place), (string Colour, int Rank, string Rarity)> wanted)
        {
            var groups = _fighting ? new Dictionary<long, List<(long Actor, int Place)>>()
                : Shown.Keys.Where(wanted.ContainsKey).GroupBy(k => k.Actor).ToDictionary(g => g.Key, g => g.ToList());
            foreach (long id in Emblems.Keys.ToList())
            {
                if (Emblems[id].Holder != null && groups.ContainsKey(id)) continue;
                if (Emblems[id].Holder != null) UnityEngine.Object.Destroy(Emblems[id].Holder);
                Emblems.Remove(id);
            }
            foreach (var group in groups)
            {
                if (!Emblems.TryGetValue(group.Key, out var emblem))
                {
                    var holder = new GameObject("jondo_ascended_emblem");
                    var sign = holder.AddComponent<SpriteRenderer>();
                    sign.color = Color.clear;
                    Emblems[group.Key] = emblem = new Emblem { Holder = holder, Sign = sign };
                }
                emblem.Members = group.Value.Select(k => Shown[k]).ToList();
                Dress(emblem.Sign, "emblem", EmblemSize, wanted[group.Value.OrderByDescending(k => wanted[k].Rank).First()], ref emblem.Colour);
            }
        }

        /// <summary>The emblem over the heads of its group's Ascended Monsters, in front of the whole map, rising and falling a little.</summary>
        private static void Float(Emblem emblem)
        {
            if (emblem.Holder == null) return;
            float left = float.MaxValue, right = float.MinValue, top = float.MinValue, z = 0f;
            Renderer model = null;
            foreach (var member in emblem.Members)
            {
                if (member.Monster == null || member.Model == null || !member.Model.enabled || !member.Monster.activeInHierarchy) continue;
                var feet = member.Monster.transform.position;
                left = Math.Min(left, feet.x);
                right = Math.Max(right, feet.x);
                top = Math.Max(top, feet.y + Mathf.Clamp(member.Model.bounds.max.y - feet.y, LeastHeight, MostHeight));
                z = feet.z;
                model = member.Model;
            }
            if (emblem.Sign.enabled != (model != null)) emblem.Sign.enabled = model != null;
            if (model == null) return;

            emblem.Holder.transform.position = new Vector3((left + right) / 2f, top + OverTheHead + 3f * Mathf.Sin(Time.time * 2f), z);
            emblem.Sign.color = emblem.Colour;
            if (emblem.Sign.sortingLayerID != model.sortingLayerID) emblem.Sign.sortingLayerID = model.sortingLayerID;
            // The last of all: neither a tree nor another monster hides it.
            if (emblem.Sign.sortingOrder != short.MaxValue) emblem.Sign.sortingOrder = short.MaxValue;
            if (emblem.Sign.material.renderQueue != 4999) emblem.Sign.material.renderQueue = 4999;
        }

        private static Drawn Draw(GameObject monster)
        {
            var holder = new GameObject("jondo_ascended_aura");
            var glow = holder.AddComponent<SpriteRenderer>();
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
            colour.a = 0.9f + 0.1f * Mathf.Sin(Time.time * 2.5f);
            drawn.Glow.color = colour;
            if (drawn.Glow.sortingLayerID != drawn.Model.sortingLayerID) drawn.Glow.sortingLayerID = drawn.Model.sortingLayerID;
            if (drawn.Glow.sortingOrder != drawn.Model.sortingOrder) drawn.Glow.sortingOrder = drawn.Model.sortingOrder;
            var material = drawn.Model.sharedMaterial;
            if (material == null) return;
            int queue = material.renderQueue - 1;
            if (queue > 0 && drawn.Glow.material.renderQueue != queue) drawn.Glow.material.renderQueue = queue;
        }

        /// <summary>The rarity's picture, and the colour to draw it in: its own as they are, or the rarity's.</summary>
        private static void Dress(SpriteRenderer renderer, string name, float width, (string Colour, int Rank, string Rarity) of, ref Color colour)
        {
            var (sprite, tinted) = AscendiaArt.OnMap(name, of.Rarity, width);
            if (renderer.sprite != sprite) renderer.sprite = sprite;
            if (!tinted) colour = Color.white;
            else if (ColorUtility.TryParseHtmlString(of.Colour, out var its)) colour = its;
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
                    var wanted = new Dictionary<(long, int), (string, int, string)>();
                    foreach (var aura in doc.RootElement.GetProperty("auras").EnumerateArray())
                        wanted[(aura.GetProperty("actor").GetInt64(), aura.GetProperty("place").GetInt32())] = (aura.GetProperty("colour").GetString(), aura.GetProperty("rank").GetInt32(), aura.GetProperty("rarity").GetString());
                    _fighting = doc.RootElement.GetProperty("fighting").GetBoolean();
                    _wanted = wanted;
                    _off = !doc.RootElement.GetProperty("on").GetBoolean();
                }
                catch (Exception ex) { MelonLogger.Warning($"[JondoFix] Auras: {ex.Message}"); }
                finally { _asking = false; }
            });
        }
    }
}
