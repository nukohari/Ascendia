using System;
using System.Collections.Generic;
using System.IO;
using Il2CppAnkama.AddressableUtilities.Runtime;
using Il2CppCore.DataCenter.Metadata.Monster;
using Il2CppCore.UI;
using Il2CppCore.UILogic.Admin;
using Il2CppInterop.Runtime;
using MelonLoader;
using UnityEngine;

namespace JondoFix
{
    /// <summary>
    /// The pictures of the bosses' cards: the card is ours (content/ascendia/icons) and the boss on it is the client's own
    /// picture, asked of it and drawn over the card here. Nothing of the game's is copied into Ascendia.
    /// </summary>
    internal static class BossCardArt
    {
        private const int Tries = 5;
        private const float Between = 10f;

        private sealed class Boss
        {
            public byte[] Pixels;
            public int Width, Height, Asked;
            public float AskedAt = float.MinValue;
            /// <summary>Held here for as long as the client may call it.</summary>
            public Il2CppSystem.Action<Sprite> Came;
            public Il2CppSystem.Action Failed;
            public Il2CppSystem.Threading.CancellationTokenSource Call;
            public Texture2D Card, Made;
            /// <summary>The large picture being read, and whether that is over, with it or without.</summary>
            public AssetBundleRequest Large;
            public bool LargeOver;
        }

        /// <summary>
        /// The client keeps each monster twice, 64 pixels wide and 128, and gives the size its settings ask for: usually the
        /// small one, which is blurred on a card. The large one is read out of its file here, as ContributorStatues does.
        /// </summary>
        private const string LargeFile = "monster_assets_2x.bundle";
        private static AssetBundleCreateRequest _opening;
        private static AssetBundle _large;
        private static bool _largeOver;

        private static readonly Dictionary<int, Boss> Bosses = new Dictionary<int, Boss>();

        /// <summary>The card with that monster on it, and the card alone until the client has given its picture.</summary>
        internal static Texture2D On(Texture2D card, int monster)
        {
            if (card == null) return null;
            if (!Bosses.TryGetValue(monster, out var boss)) Bosses[monster] = boss = new Boss();
            if (boss.Pixels == null && ReadLarge(boss, monster)) Ask(boss, monster);
            LetGo();
            if (boss.Pixels == null) return card;
            if (boss.Made != null && boss.Card == card) return boss.Made;
            try
            {
                var made = Texture(CardPicture.With(Bytes(card), card.width, card.height, boss.Pixels, boss.Width, boss.Height), card.width, card.height);
                boss.Card = card;
                return boss.Made = made;
            }
            catch (Exception ex)
            {
                MelonLogger.Warning($"[JondoFix] The card of monster {monster} stays without its picture: {ex.Message}");
                boss.Card = card;
                return boss.Made = card;
            }
        }

        /// <summary>The large picture out of the client's file. True once there is none to wait for, so that the client is asked.</summary>
        private static bool ReadLarge(Boss boss, int monster)
        {
            if (boss.LargeOver) return true;
            try
            {
                int picture = MonsterData.GetById(monster)?.gfxId ?? 0;
                if (picture <= 0) return false;
                if (_large == null && !_largeOver)
                {
                    _opening ??= AssetBundle.LoadFromFileAsync(Path.Combine(Application.streamingAssetsPath, "Content", "Picto", "Monsters", LargeFile));
                    if (!_opening.isDone) return false;
                    _large = _opening.assetBundle;
                    _opening = null;
                    // Unity opens a file once: nothing comes when the client has it open, and then it gives the large ones itself.
                    _largeOver = _large == null;
                    if (_largeOver) MelonLogger.Msg("[JondoFix] The large monster pictures are not to be had from their file: the cards ask the client.");
                }
                if (_large != null)
                {
                    boss.Large ??= _large.LoadAssetAsync($"Assets/BuiltAssets/monsters/2x/{picture}.png", Il2CppType.Of<Sprite>());
                    if (!boss.Large.isDone) return false;
                    Keep(boss, monster, boss.Large.asset != null ? boss.Large.asset.TryCast<Sprite>() : null);
                }
            }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] No large picture of monster {monster} for its card: {ex.Message}"); }
            boss.Large = null;
            boss.LargeOver = true;
            return boss.Pixels == null;
        }

        /// <summary>The file closed once every card has what it wanted of it, for the client to open when it likes.</summary>
        private static void LetGo()
        {
            if (_large == null) return;
            foreach (var boss in Bosses.Values) if (!boss.LargeOver) return;
            try { _large.Unload(false); }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] The file of the large monster pictures stays open: {ex.Message}"); }
            _large = null;
        }

        private static void Ask(Boss boss, int monster)
        {
            if (boss.Asked >= Tries || Time.realtimeSinceStartup - boss.AskedAt < Between) return;
            boss.AskedAt = Time.realtimeSinceStartup;
            try
            {
                int picture = MonsterData.GetById(monster)?.gfxId ?? 0;
                if (picture <= 0) return;
                boss.Asked++;
                boss.Came ??= new Action<Sprite>(sprite => Keep(boss, monster, sprite));
                boss.Failed ??= new Action(() => MelonLogger.Warning($"[JondoFix] The client gave no picture of monster {monster} for its card."));
                boss.Call ??= new Il2CppSystem.Threading.CancellationTokenSource();
                var address = new AddressableEntry(AdminSelectItemUI.FindIconAddressableEntryType(AdminSelectItemUI.ResourceType.Monster), picture);
                // True with the picture when the client has it already; otherwise it calls back.
                if (UIUtils.pan(address, out var had, boss.Came, boss.Call, boss.Failed, false, false)) Keep(boss, monster, had);
            }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] No picture of monster {monster} for its card: {ex.Message}"); }
        }

        private static void Keep(Boss boss, int monster, Sprite sprite)
        {
            if (boss.Pixels != null || sprite == null) return;
            try
            {
                var part = sprite.textureRect;
                var whole = sprite.texture;
                // Whole pixels, so that nothing is blurred on the way.
                int left = Mathf.Max(0, Mathf.FloorToInt(part.x)), low = Mathf.Max(0, Mathf.FloorToInt(part.y));
                int width = Mathf.Min(whole.width, Mathf.CeilToInt(part.x + part.width)) - left, height = Mathf.Min(whole.height, Mathf.CeilToInt(part.y + part.height)) - low;
                // The client's textures cannot be read directly: drawn on a canvas of ours, they can.
                var canvas = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var before = RenderTexture.active;
                Texture2D read = null;
                try
                {
                    Graphics.Blit(whole, canvas, new Vector2((float)width / whole.width, (float)height / whole.height), new Vector2((float)left / whole.width, (float)low / whole.height));
                    RenderTexture.active = canvas;
                    read = new Texture2D(width, height, TextureFormat.RGBA32, false);
                    read.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
                    read.Apply(false);
                    var pixels = Bytes(read);
                    (boss.Width, boss.Height, boss.Pixels) = (width, height, pixels);
                }
                finally
                {
                    RenderTexture.active = before;
                    RenderTexture.ReleaseTemporary(canvas);
                    if (read != null) UnityEngine.Object.Destroy(read);
                }
                MelonLogger.Msg($"[JondoFix] The card of monster {monster} has its picture, {width} x {height}.");
            }
            catch (Exception ex) { MelonLogger.Warning($"[JondoFix] The picture of monster {monster} could not be read for its card: {ex.Message}"); }
        }

        private static byte[] Bytes(Texture2D texture)
        {
            var from = texture.GetPixels32();
            var pixels = new byte[from.Length * 4];
            for (int i = 0, to = 0; i < from.Length; i++)
            {
                var one = from[i];
                pixels[to++] = one.r;
                pixels[to++] = one.g;
                pixels[to++] = one.b;
                pixels[to++] = one.a;
            }
            return pixels;
        }

        private static Texture2D Texture(byte[] pixels, int width, int height)
        {
            // With itself at half the size, without which it is jagged when shown small, and nothing smaller: the tooltip and
            // the bag show it at 60 to 90 pixels, where the graphics card would take the quarter, and that is blurred.
            const int sizes = 2;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, sizes, false);
            texture.LoadRawTextureData(CardPicture.WithSmaller(pixels, width, height, sizes));
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.Apply(false);
            texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return texture;
        }
    }
}
