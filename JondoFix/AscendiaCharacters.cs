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
            public string Picture, Face, TalkFace;
            public float Height;
            public Vector2 Feet;
            public Texture2D Texture;
            public Sprite Sprite;
            public Loop Loop;
            /// <summary>The map where it stays while its actor is away, as during a fight there; 0 for one that goes with it.</summary>
            public long StaysOn;
            public int Cell;
            /// <summary>Only looked at: the mouse goes through it to the ground.</summary>
            public bool Scenery;
            /// <summary>Where its actor last stood and how it was drawn there; null before it was seen.</summary>
            public Stand Stood;
        }

        private sealed class Stand
        {
            public Vector3 At;
            public int Layer, Order, Queue;
        }

        /// <summary>The frames of one that moves, all in one picture, row by row.</summary>
        private sealed class Loop
        {
            public string Picture;
            public int Frames, Columns;
            public float Seconds;
            public Texture2D Texture;
            public Sprite[] Sprites = Array.Empty<Sprite>();
        }

        private sealed class Drawn
        {
            public GameObject Actor;
            /// <summary>Without an actor: it stays where that one stood.</summary>
            public bool Alone;
            public GameObject Holder;
            public SpriteRenderer Figure;
            public Character Character;
            public Renderer[] Own = Array.Empty<Renderer>();
        }

        private static Dictionary<long, Character> _characters = new Dictionary<long, Character>();
        private static readonly Dictionary<long, Drawn> Shown = new Dictionary<long, Drawn>();
        /// <summary>The one the tutorial's marker is over (AscendiaHud); 0 for none.</summary>
        internal static long Marked;
        private const float MarkHeight = 44f, MarkAbove = 4f, MarkSway = 5f;
        private static SpriteRenderer _mark;
        private static Texture2D _markTexture;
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
                Mark();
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
                        StaysOn = row.TryGetProperty("stays", out var stays) && stays.GetBoolean() ? row.GetProperty("map").GetInt64() : 0,
                        Cell = row.GetProperty("cell").GetInt32(),
                        Scenery = row.TryGetProperty("scenery", out var scenery) && scenery.GetBoolean(),
                        Picture = row.GetProperty("picture").GetString(),
                        Face = row.TryGetProperty("face", out var face) ? face.GetString() : null,
                        TalkFace = row.TryGetProperty("talkFace", out var talkFace) ? talkFace.GetString() : null,
                        Height = row.GetProperty("height").GetSingle(),
                        Feet = new Vector2(feet[0].GetSingle(), feet[1].GetSingle()),
                        Loop = row.TryGetProperty("loop", out var loop) ? LoopOf(loop) : null,
                    };
                    JondoRenames.AddName(row.GetProperty("nameId").GetInt32(), row.GetProperty("name").GetString());
                }
            }
            _readAt = written;
            foreach (long id in Shown.Keys.ToList()) Remove(id);
            _characters = characters;
            MelonLogger.Msg($"[JondoFix] {characters.Count} character(s) of Ascendia's own.");
        }

        private static Loop LoopOf(JsonElement row) => new Loop
        {
            Picture = row.GetProperty("picture").GetString(),
            Frames = row.GetProperty("frames").GetInt32(),
            Columns = row.GetProperty("columns").GetInt32(),
            Seconds = row.GetProperty("seconds").GetSingle(),
        };

        /// <summary>The name of the picture of a character's face; null for anybody else, and for one without.</summary>
        internal static string FaceOf(long actor) => _characters.TryGetValue(-Math.Abs(actor), out var character) ? character.Face : null;

        /// <summary>The same for the picture over the talk window.</summary>
        internal static string TalkFaceOf(long actor) => _characters.TryGetValue(-Math.Abs(actor), out var character) ? character.TalkFace : null;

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

            bool Stays(long id) => _characters[id].StaysOn != 0 && _characters[id].StaysOn == AscendiaGrounds.ShownMap && !actors.ContainsKey(id);
            foreach (long id in Shown.Keys.ToList())
            {
                var drawn = Shown[id];
                bool same = drawn.Alone ? Stays(id) : actors.TryGetValue(id, out var actor) && drawn.Actor == actor;
                if (drawn.Holder == null || !same) Remove(id);
            }
            foreach (var pair in _characters)
            {
                if (Shown.ContainsKey(pair.Key) || !Stays(pair.Key)) continue;
                var sprite = SpriteOf(pair.Value);
                if (sprite == null) continue;
                var holder = new GameObject("jondo_character_" + pair.Value.Picture);
                var figure = holder.AddComponent<SpriteRenderer>();
                figure.sprite = sprite;
                // One that was never seen here, after a connection lost in the fight, is put where its cell is.
                pair.Value.Stood ??= StandOn(pair.Value.Cell, entities);
                Shown[pair.Key] = new Drawn { Alone = true, Holder = holder, Figure = figure, Character = pair.Value };
            }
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
                if (character.Scenery) ClientNames.LetTheMouseThrough(pair.Value);
            }
            if (_told || Shown.Count == 0) return;
            _told = true;
            MelonLogger.Msg($"[JondoFix] Ascendia characters: {Shown.Count} of {actors.Count} drawn, over {Shown.Values.Sum(d => d.Own.Length)} renderer(s) of their actors'.");
        }

        /// <summary>The middle of a cell in the map's units, with the depth of whoever is on the map.</summary>
        private static Stand StandOn(int cell, GameObject entities)
        {
            int row = cell / 14;
            var other = entities == null ? null : entities.GetComponentInChildren<Renderer>();
            var material = other == null ? null : other.sharedMaterial;
            return new Stand
            {
                At = new Vector3(-580.5f + cell % 14 * 86f + row % 2 * 43f, 483.8f - row * 21.5f, other == null ? 0f : other.transform.position.z),
                Layer = other == null ? 0 : other.sortingLayerID,
                Order = other == null ? 0 : other.sortingOrder,
                Queue = material == null ? 0 : material.renderQueue,
            };
        }

        /// <summary>The picture on its actor's feet, with its depth; the actor's own look hidden.</summary>
        private static void Follow(Drawn drawn)
        {
            if (drawn.Holder == null) return;
            if (drawn.Alone)
            {
                var moving = FrameOf(drawn.Character);
                if (moving != null) drawn.Figure.sprite = moving;
                Put(drawn, drawn.Character.Stood);
                return;
            }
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
            var frame = FrameOf(drawn.Character);
            if (frame != null) drawn.Figure.sprite = frame;

            var stood = drawn.Character.Stood ??= new Stand();
            stood.At = drawn.Actor.transform.position;
            stood.Layer = model.sortingLayerID;
            stood.Order = model.sortingOrder;
            var material = model.sharedMaterial;
            stood.Queue = material == null ? 0 : material.renderQueue;
            Put(drawn, stood);
        }

        private static void Put(Drawn drawn, Stand stood)
        {
            drawn.Holder.transform.position = stood.At;
            if (drawn.Figure.sortingLayerID != stood.Layer) drawn.Figure.sortingLayerID = stood.Layer;
            if (drawn.Figure.sortingOrder != stood.Order) drawn.Figure.sortingOrder = stood.Order;
            if (stood.Queue > 0 && drawn.Figure.material.renderQueue != stood.Queue) drawn.Figure.material.renderQueue = stood.Queue;
        }

        /// <summary>The marker over whoever is waiting for the player, swaying a little, before everything on the map.</summary>
        private static void Mark()
        {
            var texture = Marked == 0 ? null : AscendiaArt.Picture("guide_marker");
            bool on = texture != null && Shown.TryGetValue(Marked, out var over) && over.Holder != null && over.Figure.enabled && over.Figure.sprite != null;
            if (!on)
            {
                if (_mark != null) _mark.enabled = false;
                return;
            }
            if (_mark == null)
            {
                _mark = new GameObject("jondo_guide_marker").AddComponent<SpriteRenderer>();
                _markTexture = null;
            }
            if (_markTexture != texture)
            {
                _markTexture = texture;
                _mark.sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0f), texture.height / MarkHeight);
                _mark.sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            var figure = Shown[Marked].Figure;
            var bounds = figure.bounds;
            _mark.enabled = true;
            _mark.transform.position = new Vector3(bounds.center.x, bounds.max.y + MarkAbove + MarkSway * (1f + Mathf.Sin(Time.time * 3f)), figure.transform.position.z);
            _mark.sortingLayerID = figure.sortingLayerID;
            _mark.sortingOrder = figure.sortingOrder + 1;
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

        /// <summary>What one that moves looks like now; null for one that does not, or without its frames.</summary>
        private static Sprite FrameOf(Character character)
        {
            var loop = character.Loop;
            if (loop == null) return null;
            // The file is only looked at now and then.
            if (loop.Texture == null || Time.frameCount % 60 == 0)
            {
                var texture = AscendiaArt.Picture(loop.Picture);
                if (texture != loop.Texture)
                {
                    foreach (var old in loop.Sprites) if (old != null) UnityEngine.Object.Destroy(old);
                    loop.Texture = texture;
                    loop.Sprites = texture == null ? Array.Empty<Sprite>() : Cut(texture, loop, character);
                }
            }
            if (loop.Sprites.Length == 0) return null;
            return loop.Sprites[(int)(Time.time / loop.Seconds * loop.Frames) % loop.Frames];
        }

        private static Sprite[] Cut(Texture2D texture, Loop loop, Character character)
        {
            int rows = (loop.Frames + loop.Columns - 1) / loop.Columns;
            float width = texture.width / loop.Columns, height = texture.height / rows;
            var sprites = new Sprite[loop.Frames];
            for (int i = 0; i < sprites.Length; i++)
            {
                // The first row is the top one, and a texture is measured from its bottom.
                var place = new Rect(i % loop.Columns * width, texture.height - (i / loop.Columns + 1) * height, width, height);
                sprites[i] = Sprite.Create(texture, place, character.Feet, height / character.Height);
                sprites[i].hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            return sprites;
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
