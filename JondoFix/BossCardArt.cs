using System;
using System.Collections.Generic;
using Il2CppAnkama.AddressableUtilities.Runtime;
using Il2CppCore.DataCenter.Metadata.Monster;
using Il2CppCore.UI;
using Il2CppCore.UILogic.Admin;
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
        }

        private static readonly Dictionary<int, Boss> Bosses = new Dictionary<int, Boss>();

        /// <summary>The card with that monster on it, and the card alone until the client has given its picture.</summary>
        internal static Texture2D On(Texture2D card, int monster)
        {
            if (card == null) return null;
            if (!Bosses.TryGetValue(monster, out var boss)) Bosses[monster] = boss = new Boss();
            if (boss.Pixels == null) Ask(boss, monster);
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
                int width = (int)part.width, height = (int)part.height;
                var whole = sprite.texture;
                // The client's textures cannot be read directly: drawn on a canvas of ours, they can.
                var canvas = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var before = RenderTexture.active;
                Texture2D read = null;
                try
                {
                    Graphics.Blit(whole, canvas, new Vector2(part.width / whole.width, part.height / whole.height), new Vector2(part.x / whole.width, part.y / whole.height));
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
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.LoadRawTextureData(pixels);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.Apply(false);
            texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return texture;
        }
    }
}
