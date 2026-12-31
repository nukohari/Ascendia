using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Il2CppAnkama.Animations;
using Il2CppAnkama.Animations.Rendering;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using UnityEngine;

namespace JondoFix
{
    /// <summary>
    /// Ascendia's own hats and capes, on the characters: content/ascendia/worn/&lt;skin&gt;.png and .json, which
    /// AssetImport/worn_drawings.py makes from the drawings, for each item of items.json that has a skin.
    /// </summary>
    /// <remarks>
    /// A garment of the game's is a SkinAsset: triangles over one picture, by the name of the part they are for. The
    /// client keeps those it has loaded by their number and looks there first, so one of ours put there under a number
    /// the game does not use is found like any other, wherever a character is drawn. One whose files cannot be read is
    /// put there empty: with a number the client finds nowhere, it could fail to dress the character at all.
    /// </remarks>
    internal static class AscendiaWorn
    {
        private sealed class Drawing
        {
            public short Skin;
            public SkinAsset Asset;
        }

        private static List<Drawing> _drawings;
        private static bool _told, _off;

        /// <summary>From the mod's OnUpdate: every frame until they are in place, as characters may be drawn from the first screen on.</summary>
        internal static void Tick()
        {
            if (_off || _told && Time.frameCount % 30 != 0) return;
            try
            {
                if (!ClientNames.LooksReady) return;
                _drawings ??= Read();
                foreach (var drawing in _drawings)
                {
                    // The client may have let go of it with a scene.
                    if (drawing.Asset == null) drawing.Asset = Make(drawing.Skin);
                    ClientNames.KeepLook(drawing.Skin, drawing.Asset);
                }
                if (_told) return;
                _told = true;
                foreach (var drawing in _drawings)
                    MelonLogger.Msg($"[JondoFix] Look {drawing.Skin} of Ascendia's own is in place, with {drawing.Asset.skinParts.Count} parts.");
            }
            catch (Exception ex)
            {
                _off = true;
                MelonLogger.Error($"[JondoFix] Ascendia's own hats and capes are not drawn: {ex}");
            }
        }

        private static List<Drawing> Read()
        {
            var drawings = new List<Drawing>();
            string file = JondoFixMod.DataFile(Path.Combine("content", "ascendia", "items.json"));
            if (!File.Exists(file)) return drawings;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var item in doc.RootElement.GetProperty("items").EnumerateArray())
                if (item.TryGetProperty("skin", out var skin)) drawings.Add(new Drawing { Skin = skin.GetInt16() });
            return drawings;
        }

        private static SkinAsset Make(short skin)
        {
            string file = JondoFixMod.DataFile(Path.Combine("content", "ascendia", "worn", skin.ToString()));
            try
            {
                var picture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!ImageConversion.LoadImage(picture, File.ReadAllBytes(file + ".png"))) throw new InvalidDataException("the picture is not a PNG");
                picture.name = skin + "-0";
                picture.wrapMode = TextureWrapMode.Clamp;
                picture.filterMode = FilterMode.Trilinear;
                picture.hideFlags = HideFlags.DontUnloadUnusedAsset;
                using var doc = JsonDocument.Parse(File.ReadAllText(file + ".json"));
                return Make(skin, doc.RootElement, picture);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is InvalidDataException
                || ex is KeyNotFoundException || ex is InvalidOperationException)
            {
                MelonLogger.Warning($"[JondoFix] Look {skin} shows nothing: {ex.Message}");
                using var none = JsonDocument.Parse("{\"parts\":[],\"empty\":[]}");
                return Make(skin, none.RootElement, null);
            }
        }

        /// <summary>
        /// One look, laid out as the game's files are: a rectangle of the picture for each part. A part that shows bare
        /// skin has a second one under it, "skin", drawn in greys: the game gives it the wearer's own colour.
        /// </summary>
        private static SkinAsset Make(short skin, JsonElement drawn, Texture2D picture)
        {
            var parts = drawn.GetProperty("parts");
            int count = parts.GetArrayLength(), skins = 0;
            foreach (var part in parts.EnumerateArray())
                if (part.TryGetProperty("skin", out _)) skins++;
            int quads = count + skins, quad = 0, symbol = count;
            var vertices = new Il2CppStructArray<AnimationGeometryVertex>(quads * 4);
            var triangles = new Il2CppStructArray<ushort>(quads * 6);
            var names = new string[quads];
            var byName = new Il2CppSystem.Collections.Generic.Dictionary<string, SkinAssetPart>();
            int n = 0;
            foreach (var part in parts.EnumerateArray())
            {
                bool bare = part.TryGetProperty("skin", out var under);
                string name = part.GetProperty("name").GetString();
                var shown = new Il2CppStructArray<DisplayListEntry>(bare ? 4 : 2);
                var chunks = new Il2CppStructArray<SkinChunk>(bare ? 2 : 1);
                if (bare)
                {
                    names[symbol] = SkinColour + name;
                    shown[0] = new DisplayListEntry { symbolId = (short)symbol++, entries = 1, transform = AsItIs };
                    shown[1] = new DisplayListEntry { symbolId = -1, entries = -1, transform = AsItIs };
                    chunks[0] = Rectangle(under, quad++, 1f, vertices, triangles);
                }
                shown[shown.Length - 2] = new DisplayListEntry { symbolId = (short)n, entries = 1, transform = AsItIs };
                shown[shown.Length - 1] = new DisplayListEntry { symbolId = -1, entries = -1, transform = AsItIs };
                chunks[chunks.Length - 1] = Rectangle(part, quad++, 0f, vertices, triangles);

                names[n] = name;
                byName[names[n]] = new SkinAssetPart { name = names[n], DisplayListEntry = shown, skinChunks = chunks };
                n++;
            }

            var empty = new List<string>();
            foreach (var name in drawn.GetProperty("empty").EnumerateArray()) empty.Add(name.GetString());

            var asset = ScriptableObject.CreateInstance(Il2CppType.Of<SkinAsset>()).Cast<SkinAsset>();
            asset.name = skin.ToString();
            asset.hideFlags = HideFlags.DontUnloadUnusedAsset;
            asset.vertices = vertices;
            asset.triangles = triangles;
            asset.referencedSymbols = new Il2CppStringArray(names);
            asset.emptyCustomisations = new Il2CppStringArray(empty.ToArray());
            asset.skinParts = byName;
            var pictures = new Il2CppSystem.Collections.Generic.List<Texture2D>();
            if (picture != null) pictures.Add(picture);
            asset.textures = pictures;
            return asset;
        }

        /// <summary>What the game calls a drawing in greys that takes the first of the character's colours, the skin's.</summary>
        private const string SkinColour = "ColorGray_1_Ascendia_";

        /// <summary>
        /// A rectangle of the picture: where it is ("at") and what is on it ("on"). In the game's files the third
        /// coordinate of a corner is the number of the character's colour the drawing takes, and 0 for its own colours.
        /// </summary>
        private static SkinChunk Rectangle(JsonElement drawn, int quad, float colour, Il2CppStructArray<AnimationGeometryVertex> vertices, Il2CppStructArray<ushort> triangles)
        {
            float[] at = Four(drawn.GetProperty("at")), on = Four(drawn.GetProperty("on"));
            int first = quad * 4;
            vertices[first] = Corner(at[0], at[3], on[0], on[3], colour);
            vertices[first + 1] = Corner(at[2], at[3], on[2], on[3], colour);
            vertices[first + 2] = Corner(at[2], at[1], on[2], on[1], colour);
            vertices[first + 3] = Corner(at[0], at[1], on[0], on[1], colour);
            // Counted from the rectangle's own first corner.
            int[] corners = { 0, 1, 2, 0, 2, 3 };
            for (int i = 0; i < 6; i++) triangles[quad * 6 + i] = (ushort)corners[i];
            return new SkinChunk { startVertexIndex = first, vertexCount = 4, startIndexIndex = quad * 6, indexCount = 6, textureIndex = 0, maskState = FlashMaskState.None };
        }

        private static AnimTransform AsItIs => new AnimTransform { rX = 1f, uY = 1f };

        private static AnimationGeometryVertex Corner(float x, float y, float u, float v, float colour) => new AnimationGeometryVertex
        {
            pos = new Vector3(x, y, colour), uv = new Vector2(u, v),
            // The game's own for a drawing in its own colours.
            multiplicativeColor = 0x7F7F7F7F, additiveColor = 0,
        };

        private static float[] Four(JsonElement numbers)
        {
            var four = new float[4];
            for (int i = 0; i < 4; i++) four[i] = numbers[i].GetSingle();
            return four;
        }
    }
}
