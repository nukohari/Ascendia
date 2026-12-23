using System;
using System.Collections.Generic;
using System.IO;
using MelonLoader;
using UnityEngine;
using UnityEngine.UIElements;

namespace JondoFix
{
    /// <summary>
    /// Ascendia's pictures. Each is a PNG in content/ascendia/icons, read again when the file changes, so putting another
    /// in its place is enough. The names and sizes are in the README beside them. Without a file there is the mod's own
    /// picture, for those it carries, or a plain colour.
    /// </summary>
    internal static class AscendiaArt
    {
        private const float LookAgain = 2f;

        private sealed class Kept
        {
            public float LookedAt = float.MinValue;
            public DateTime Written;
            public Texture2D Picture;
            public Sprite Sprite;
        }

        private static readonly Dictionary<string, Kept> Files = new Dictionary<string, Kept>(), Own = new Dictionary<string, Kept>();

        /// <summary>One more each time a file came, changed or went: what was drawn before is out of date.</summary>
        internal static int Version { get; private set; }

        /// <summary>The picture in the file of that name, or null without one that can be read.</summary>
        internal static Texture2D Picture(string name) => Look(name).Picture;

        /// <summary>
        /// The pictures whose corners and edges are drawn as they are and only the middle stretched, with how many of the
        /// picture's pixels an edge is. They are drawn at twice the size they are shown at.
        /// </summary>
        private static readonly Dictionary<string, int> Edges = new Dictionary<string, int>
        {
            ["row"] = 28, ["row_current"] = 28, ["row_hover"] = 28, ["row_off"] = 28, ["shard_row"] = 28,
            ["button"] = 30, ["button_hover"] = 30, ["button_off"] = 30,
            ["panel"] = 36, ["slot"] = 36, ["slot_chosen"] = 36, ["slot_closed"] = 36,
            ["bar"] = 20, ["bar_full"] = 20,
        };

        /// <summary>A background: its picture, stretched over the element, or the colour.</summary>
        internal static void Back(VisualElement element, string name, Color colour)
        {
            var picture = Picture(name);
            element.style.backgroundImage = picture != null ? new StyleBackground(picture) : new StyleBackground(StyleKeyword.None);
            element.style.backgroundColor = new StyleColor(picture != null ? Color.clear : colour);
            int edge = picture != null && Edges.TryGetValue(name, out int pixels) ? pixels : name.StartsWith("card_") ? 36 : name.StartsWith("shard_row_") ? 28 : 0;
            element.style.unitySliceLeft = element.style.unitySliceRight = element.style.unitySliceTop = element.style.unitySliceBottom = new StyleInt(edge);
            if (edge > 0) element.style.unitySliceScale = new StyleFloat(0.5f);
        }

        /// <summary>
        /// A picture for the map, so many of the map's units wide. One made for the rarity (name_rarity) is drawn as it is;
        /// the one for them all is drawn in the rarity's colour.
        /// </summary>
        internal static (Sprite Sprite, bool Tinted) OnMap(string name, string rarity, float width)
        {
            var own = Look(name + "_" + rarity);
            if (own.Picture != null) return (SpriteOf(own, width), false);
            var all = Look(name);
            return (SpriteOf(all.Picture != null ? all : Carried(name), width), true);
        }

        private static Kept Look(string name)
        {
            if (!Files.TryGetValue(name, out var kept)) Files[name] = kept = new Kept();
            if (Time.realtimeSinceStartup - kept.LookedAt < LookAgain) return kept;
            kept.LookedAt = Time.realtimeSinceStartup;

            string file = JondoFixMod.DataFile(Path.Combine("content", "ascendia", "icons", name + ".png"));
            var written = File.Exists(file) ? File.GetLastWriteTimeUtc(file) : default;
            if (written == kept.Written) return kept;
            Texture2D picture = null;
            if (written != default)
            {
                try { picture = Read(File.ReadAllBytes(file)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return kept; } // Being written now: the next look reads it.
                if (picture == null) MelonLogger.Warning($"[JondoFix] {file} is not a picture this can read: use a PNG.");
            }
            kept.Written = written;
            kept.Picture = picture;
            kept.Sprite = null;
            Version++;
            return kept;
        }

        /// <summary>One the mod carries in itself.</summary>
        private static Kept Carried(string name)
        {
            if (!Own.TryGetValue(name, out var kept)) Own[name] = kept = new Kept();
            if (kept.Picture != null) return kept;
            using var stream = typeof(AscendiaArt).Assembly.GetManifestResourceStream("ascended_" + name + ".png");
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            kept.Picture = Read(bytes.ToArray()) ?? throw new InvalidDataException($"{name} could not be read");
            kept.Sprite = null;
            return kept;
        }

        private static Texture2D Read(byte[] bytes)
        {
            var texture = new Texture2D(2, 2);
            if (!ImageConversion.LoadImage(texture, bytes)) return null;
            texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return texture;
        }

        private static Sprite SpriteOf(Kept kept, float width)
        {
            if (kept.Sprite != null) return kept.Sprite;
            var texture = kept.Picture;
            kept.Sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), texture.width / width);
            kept.Sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return kept.Sprite;
        }
    }
}
