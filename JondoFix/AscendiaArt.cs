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
            /// <summary>The picture made smaller, by the size it was made for.</summary>
            public readonly Dictionary<(int, int), Texture2D> Smaller = new Dictionary<(int, int), Texture2D>();
        }

        /// <summary>An element with one of the pictures as its background, and what it was given.</summary>
        private sealed class Shown
        {
            public VisualElement Element;
            public string Name;
            public Texture2D Given;
            public int Since;
        }

        private static readonly Dictionary<IntPtr, Shown> OnScreen = new Dictionary<IntPtr, Shown>(), Unfitted = new Dictionary<IntPtr, Shown>();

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
            ["row"] = 28, ["row_current"] = 28, ["row_hover"] = 28, ["row_off"] = 28,
            ["button"] = 30, ["button_hover"] = 30, ["button_off"] = 30, ["card_chosen"] = 30,
            ["panel"] = 36, ["slot"] = 36, ["slot_chosen"] = 36, ["slot_closed"] = 36,
            ["bar"] = 20, ["bar_full"] = 20,
            ["pass_panel"] = 34, ["pass_panel_gold"] = 34, ["pass_row"] = 34, ["pass_row_over"] = 34, ["pass_row_done"] = 34, ["pass_row_gold"] = 34,
            ["pass_tab_on"] = 34, ["pass_tab_off"] = 34, ["pass_lane"] = 34, ["pass_lane_premium"] = 34, ["pass_claim"] = 24, ["pass_claim_over"] = 24, ["pass_bar"] = 14, ["pass_fill"] = 14,
        };

        /// <summary>A background: its picture, stretched over the element, or the colour.</summary>
        internal static void Back(VisualElement element, string name, Color colour)
        {
            var picture = Picture(name);
            bool whole = picture != null && !Edges.ContainsKey(name);
            if (whole)
            {
                var shown = new Shown { Element = element, Name = name, Since = Time.frameCount };
                OnScreen[element.Pointer] = shown;
                // How large it is, is only known once it is laid out: Tick sees to it then.
                var fitted = Fitted(element, name, picture);
                if (fitted == null) Unfitted[element.Pointer] = shown;
                else
                {
                    Unfitted.Remove(element.Pointer);
                    picture = fitted;
                }
                shown.Given = picture;
            }
            else
            {
                OnScreen.Remove(element.Pointer);
                Unfitted.Remove(element.Pointer);
            }
            element.style.backgroundImage = picture != null ? new StyleBackground(picture) : new StyleBackground(StyleKeyword.None);
            element.style.backgroundColor = new StyleColor(picture != null ? Color.clear : colour);
            int edge = picture != null && Edges.TryGetValue(name, out int pixels) ? pixels : 0;
            element.style.unitySliceLeft = element.style.unitySliceRight = element.style.unitySliceTop = element.style.unitySliceBottom = new StyleInt(edge);
            if (edge > 0) element.style.unitySliceScale = new StyleFloat(0.5f);
        }

        /// <summary>From the mod's OnUpdate, every frame: the pictures at the size they are shown at, a few at a time.</summary>
        internal static void Tick()
        {
            // The interface's size can change under them.
            if (Time.frameCount % 60 == 0)
                foreach (var pair in new List<KeyValuePair<IntPtr, Shown>>(OnScreen))
                {
                    if (pair.Value.Element.panel != null) Unfitted[pair.Key] = pair.Value;
                    else if (Time.frameCount - pair.Value.Since > 600) OnScreen.Remove(pair.Key);
                }
            if (Unfitted.Count == 0) return;

            int made = 0;
            foreach (var pair in new List<KeyValuePair<IntPtr, Shown>>(Unfitted))
            {
                var shown = pair.Value;
                var whole = Look(shown.Name).Picture;
                if (whole == null || shown.Element.panel == null && Time.frameCount - shown.Since > 600)
                {
                    Unfitted.Remove(pair.Key);
                    continue;
                }
                int before = _made;
                var fitted = Fitted(shown.Element, shown.Name, whole);
                if (fitted == null) continue;
                Unfitted.Remove(pair.Key);
                if (fitted != shown.Given)
                {
                    shown.Element.style.backgroundImage = new StyleBackground(fitted);
                    shown.Given = fitted;
                }
                if (_made != before && ++made >= 2) return;
            }
        }

        private static int _made;

        /// <summary>The picture for an element as large as it is on the screen; null while that is not known.</summary>
        private static Texture2D Fitted(VisualElement element, string name, Texture2D whole)
        {
            if (element.panel == null) return null;
            float width = element.layout.width, height = element.layout.height;
            if (!(width > 0f) || !(height > 0f)) return null;
            Vector2 zero = RuntimePanelUtils.ScreenToPanel(element.panel, new Vector2(0f, 0f)), end = RuntimePanelUtils.ScreenToPanel(element.panel, new Vector2(Screen.width, 0f));
            float units = Math.Abs(end.x - zero.x);
            if (!(units > 1f)) return null;
            float pixels = Screen.width / units;
            var size = PictureSize.For(whole.width, whole.height, width * pixels, height * pixels);
            if (size == (whole.width, whole.height)) return whole;

            var kept = Look(name);
            if (kept.Smaller.TryGetValue(size, out var had) && had != null) return had;
            // A window dragged to another size leaves the earlier ones behind.
            if (kept.Smaller.Count >= 8) Forget(kept);
            return kept.Smaller[size] = Smaller(whole, size.Width, size.Height);
        }

        private static Texture2D Smaller(Texture2D whole, int width, int height)
        {
            _made++;
            var from = whole.GetPixels32();
            var pixels = new byte[from.Length * 4];
            for (int i = 0, to = 0; i < from.Length; i++)
            {
                var one = from[i];
                pixels[to++] = one.r;
                pixels[to++] = one.g;
                pixels[to++] = one.b;
                pixels[to++] = one.a;
            }
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.LoadRawTextureData(PictureSize.Smaller(pixels, whole.width, whole.height, width, height));
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.Apply(false);
            texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return texture;
        }

        private static void Forget(Kept kept)
        {
            foreach (var texture in kept.Smaller.Values)
            {
                bool used = false;
                foreach (var shown in OnScreen.Values) used |= shown.Given == texture;
                if (texture != null && !used) UnityEngine.Object.Destroy(texture);
            }
            kept.Smaller.Clear();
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
            Forget(kept);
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
