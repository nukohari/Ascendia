using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MelonLoader;
using UnityEngine;

namespace JondoFix
{
    /// <summary>
    /// The characters drawn for Ascendia (content/ascendia/characters.json, the file the server reads): the server
    /// puts an NPC actor on the map for each, and this draws its picture in place of the actor's look.
    /// </summary>
    /// <remarks>
    /// The picture stands on the actor's feet with the actor's own sorting, so the client puts it behind or before
    /// what is around it as it does the actor. The actor itself stays, unseen: it is what the mouse finds.
    /// </remarks>
    internal static class AscendiaCharacters
    {
        /// <summary>The server's AscendiaCharacters.ContextBase: the actors' ids go down from one below it.</summary>
        private const long ContextBase = -960000;

        private sealed class Character
        {
            public string Picture, Face;
            public float Height;
            public Vector2 Feet;
            public Texture2D Texture;
            public Sprite Sprite;
        }

        private sealed class Drawn
        {
            public GameObject Actor;
            public GameObject Holder;
            public SpriteRenderer Figure;
            public Character Character;
            public Renderer[] Own = Array.Empty<Renderer>();
        }

        private static Dictionary<long, Character> _characters = new Dictionary<long, Character>();
        private static readonly Dictionary<long, Drawn> Shown = new Dictionary<long, Drawn>();
        private static DateTime _readAt;
        private static int _errors;
        private static bool _told;

        /// <summary>Each frame after the client's.</summary>
        internal static void Tick()
        {
            try
            {
                if (Time.frameCount % 120 == 0) Read();
                if (_characters.Count == 0) return;
                if (Time.frameCount % 15 == 0) Find();
                foreach (var drawn in Shown.Values) Follow(drawn);
            }
            catch (Exception ex) { if (_errors++ < 5) MelonLogger.Warning($"[JondoFix] Ascendia characters: {ex.Message}"); }
        }

        private static void Read()
        {
            string path = JondoFixMod.DataFile(Path.Combine("content", "ascendia", "characters.json"));
            var written = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
            if (written == _readAt) return;
            var characters = new Dictionary<long, Character>();
            if (written != default)
            {
                string text;
                try { text = File.ReadAllText(path); }
                catch (IOException) { return; } // Being written now: the next look reads it.
                _readAt = written;
                using var doc = JsonDocument.Parse(text);
                int place = 0;
                foreach (var row in doc.RootElement.GetProperty("characters").EnumerateArray())
                {
                    var feet = row.GetProperty("feet");
                    characters[ContextBase - 1 - place++] = new Character
                    {
                        Picture = row.GetProperty("picture").GetString(),
                        Face = row.TryGetProperty("face", out var face) ? face.GetString() : null,
                        Height = row.GetProperty("height").GetSingle(),
                        Feet = new Vector2(feet[0].GetSingle(), feet[1].GetSingle()),
                    };
                    JondoRenames.AddName(row.GetProperty("nameId").GetInt32(), row.GetProperty("name").GetString());
                    if (!row.TryGetProperty("talk", out var talk)) continue;
                    // Its own words, in place of its template's.
                    AddText(talk);
                    foreach (var reply in talk.GetProperty("replies").EnumerateArray()) AddText(reply);
                }
            }
            _readAt = written;
            foreach (long id in Shown.Keys.ToList()) Remove(id);
            _characters = characters;
            MelonLogger.Msg($"[JondoFix] {characters.Count} character(s) of Ascendia's own.");
        }

        private static void AddText(JsonElement said)
        {
            if (said.TryGetProperty("textId", out var key) && said.TryGetProperty("text", out var text)) JondoRenames.AddName(key.GetInt32(), text.GetString());
        }

        /// <summary>The name of the picture of a character's face; null for anybody else, and for one without.</summary>
        internal static string FaceOf(long actor) => _characters.TryGetValue(-Math.Abs(actor), out var character) ? character.Face : null;

        /// <summary>The characters' actors among the scene's entities, named by their id: drawn as they come, gone as they leave.</summary>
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
                    // Its id is negative, whether the name says so or not.
                    if (cut >= 0 && long.TryParse(name.Substring(cut + 1), out long id) && _characters.ContainsKey(-Math.Abs(id)) && child.gameObject.activeInHierarchy)
                        actors[-Math.Abs(id)] = child.gameObject;
                }
            }

            foreach (long id in Shown.Keys.ToList())
                if (Shown[id].Holder == null || !actors.TryGetValue(id, out var actor) || Shown[id].Actor != actor) Remove(id);
            foreach (var pair in actors)
            {
                var character = _characters[pair.Key];
                var sprite = SpriteOf(character);
                // Without its picture the actor keeps its own look.
                if (sprite == null) { if (Shown.ContainsKey(pair.Key)) Remove(pair.Key); continue; }
                if (!Shown.TryGetValue(pair.Key, out var drawn))
                {
                    var holder = new GameObject("jondo_character_" + character.Picture);
                    drawn = new Drawn { Actor = pair.Value, Holder = holder, Figure = holder.AddComponent<SpriteRenderer>(), Character = character };
                    // Nothing to see until the actor's look has come, which has its depth.
                    drawn.Figure.enabled = false;
                    Shown[pair.Key] = drawn;
                }
                if (drawn.Figure.sprite != sprite) drawn.Figure.sprite = sprite;
                // Asked again each time: the look comes a moment after its actor.
                drawn.Own = pair.Value.GetComponentsInChildren<Renderer>(true).ToArray();
            }
            if (_told || Shown.Count == 0) return;
            _told = true;
            MelonLogger.Msg($"[JondoFix] Ascendia characters: {Shown.Count} of {actors.Count} drawn, over {Shown.Values.Sum(d => d.Own.Length)} renderer(s) of their actors'.");
        }

        /// <summary>The picture on its actor's feet, with its depth; the actor's own look hidden.</summary>
        private static void Follow(Drawn drawn)
        {
            if (drawn.Holder == null) return;
            Renderer model = null;
            if (drawn.Actor != null)
                foreach (var own in drawn.Own)
                {
                    if (own == null) continue;
                    model ??= own;
                    if (own.enabled) own.enabled = false;
                }
            if (drawn.Figure.enabled != (model != null)) drawn.Figure.enabled = model != null;
            if (model == null) return;

            drawn.Holder.transform.position = drawn.Actor.transform.position;
            if (drawn.Figure.sortingLayerID != model.sortingLayerID) drawn.Figure.sortingLayerID = model.sortingLayerID;
            if (drawn.Figure.sortingOrder != model.sortingOrder) drawn.Figure.sortingOrder = model.sortingOrder;
            var material = model.sharedMaterial;
            if (material == null) return;
            int queue = material.renderQueue;
            if (queue > 0 && drawn.Figure.material.renderQueue != queue) drawn.Figure.material.renderQueue = queue;
        }

        /// <summary>Its picture as tall as the file says, held by its feet; null without one.</summary>
        private static Sprite SpriteOf(Character character)
        {
            var texture = AscendiaArt.Picture(character.Picture);
            if (texture == null) return null;
            if (character.Sprite != null && character.Texture == texture) return character.Sprite;
            character.Texture = texture;
            character.Sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), character.Feet, texture.height / character.Height);
            character.Sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return character.Sprite;
        }

        /// <summary>The picture taken away, and the actor given its own look back if it is still there.</summary>
        private static void Remove(long id)
        {
            var drawn = Shown[id];
            Shown.Remove(id);
            if (drawn.Holder != null) UnityEngine.Object.Destroy(drawn.Holder);
            if (drawn.Actor == null) return;
            foreach (var own in drawn.Own)
                if (own != null) own.enabled = true;
        }
    }
}
