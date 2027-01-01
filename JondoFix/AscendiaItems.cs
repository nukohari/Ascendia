using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Il2CppAnkama.AddressableUtilities.Runtime;
using Il2CppCore.DataCenter.Metadata.Item;
using Il2CppCore.UI;
using MelonLoader;
using UnityEngine;

namespace JondoFix
{
    /// <summary>
    /// Ascendia's own items in the client: content/ascendia/items.json, which the server reads too, over the templates
    /// the game left unused.
    /// </summary>
    /// <remarks>
    /// The names go the way of every name the mod changes (JondoRenames). The pictures are ours: each item is given an
    /// icon number the client has no picture for, and that picture is put where the client keeps those it has loaded, so
    /// every window that shows an item finds it. Until that works the item keeps the picture of what it was.
    /// </remarks>
    internal static class AscendiaItems
    {
        /// <summary>Added to an item's id: an icon number no picture of the client's has.</summary>
        private const int OwnIcons = 990_000_000;

        private sealed class Own
        {
            public int Id, Type, Level;
            /// <summary>On a boss's card, whose picture goes on it (BossCardArt); 0 on any other item.</summary>
            public int Monster;
            /// <summary>Whether it is worn, with a look of ours (AscendiaWorn).</summary>
            public bool Worn;
            /// <summary>Whether it loses the effects of the template it took the place of.</summary>
            public bool Plain;
            public string Name, Description, Picture;
            public ItemData Item;
            public string Address;
            public Texture2D Shown;
            public Sprite Sprite;
        }

        private static List<Own> _items;
        private static bool _pictures = true, _told, _petPlaced, _levelsSet;

        /// <summary>From the mod's OnUpdate.</summary>
        internal static void Tick()
        {
            if (Time.frameCount % 30 != 0) return;
            if (!_petPlaced) PlaceStarterPet();
            if (!_levelsSet) SetLevels();
            if (_items != null && _items.Count == 0) return;
            _items ??= Read();
            foreach (var own in _items) if (own.Item == null) Place(own);
            if (_pictures && _items.Count > 0 && _items.All(o => o.Item != null)) KeepPictures();
        }

        /// <summary>The name of the picture of one of them; null for any other item.</summary>
        internal static string PictureOf(int item) => _items?.FirstOrDefault(o => o.Id == item)?.Picture;

        /// <summary>A boss's card with the boss on it, once it is drawn; null for any other item.</summary>
        internal static Texture2D CardOf(int item) => _items?.FirstOrDefault(o => o.Id == item && o.Monster > 0)?.Shown;

        private static List<Own> Read()
        {
            var items = new List<Own>();
            string file = JondoFixMod.DataFile(Path.Combine("content", "ascendia", "items.json"));
            if (!File.Exists(file)) return items;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var item in doc.RootElement.GetProperty("items").EnumerateArray())
                items.Add(new Own
                {
                    Id = item.GetProperty("id").GetInt32(), Type = item.GetProperty("type").GetInt32(), Level = item.GetProperty("level").GetInt32(),
                    Name = item.GetProperty("name").GetString(), Description = item.GetProperty("description").GetString(), Picture = item.GetProperty("picture").GetString(),
                    Monster = item.TryGetProperty("monster", out var monster) ? monster.GetInt32() : 0,
                    Worn = item.TryGetProperty("skin", out _), Plain = item.TryGetProperty("plain", out var plain) && plain.GetBoolean(),
                });
            return items;
        }

        /// <summary>
        /// The pet every character starts with (content/ascendia/starter_pet.json) is one of the game's own, and stays so but
        /// for the level it asks, as a new character that took it off could not put it on again, and for the list of what
        /// the game's gives: the tooltip shows every effect of that list which the item itself lacks, in grey and at 0.
        /// </summary>
        private static void PlaceStarterPet()
        {
            string file = JondoFixMod.DataFile(Path.Combine("content", "ascendia", "starter_pet.json"));
            if (!File.Exists(file)) { _petPlaced = true; return; }
            if (Il2CppCore.DataCenter.DataCenterModule.itemsDataRoot == null) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var item = ItemData.GetItemById(doc.RootElement.GetProperty("item").GetInt32());
            if (item == null) return;
            item.level = (byte)doc.RootElement.GetProperty("level").GetInt32();
            item.possibleEffects = new Il2CppSystem.Collections.Generic.List<Il2CppCore.DataCenter.Metadata.Effect.EffectInstanceData>();
            _petPlaced = true;
        }

        /// <summary>The game's own items that ask for another level here: content/ascendia/item_levels.json, which the server goes by too.</summary>
        private static void SetLevels()
        {
            string file = JondoFixMod.DataFile(Path.Combine("content", "ascendia", "item_levels.json"));
            if (!File.Exists(file)) { _levelsSet = true; return; }
            if (Il2CppCore.DataCenter.DataCenterModule.itemsDataRoot == null) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var entry in doc.RootElement.GetProperty("levels").EnumerateObject())
            {
                var item = ItemData.GetItemById(int.Parse(entry.Name));
                if (item == null) return;
                item.level = (byte)entry.Value.GetInt32();
            }
            _levelsSet = true;
        }

        /// <summary>The template made into ours, once the client has its items.</summary>
        private static void Place(Own own)
        {
            if (Il2CppCore.DataCenter.DataCenterModule.itemsDataRoot == null) return;
            var item = ItemData.GetItemById(own.Id);
            if (item == null) return;
            own.Item = item;
            JondoRenames.Add(own.Id, new JondoRenames.Rename
            {
                Name = own.Name, NameId = (int)item.nameId, DescriptionId = (int)item.descriptionId,
                Description = new Dictionary<string, string> { [JondoLanguage.Fallback] = own.Description },
            });
            item.typeId = (ushort)own.Type;
            item.level = (byte)own.Level;
            // Worn in the appearance window: none of ours belongs to a set of the game's.
            if (own.Worn)
            {
                item.itemSetId = -1;
                // Some came as pets, whose look is a creature.
                item.appearanceId = 0;
            }
            // What the template gave when it was used: the tooltip would go on telling it.
            if (own.Plain) item.possibleEffects = new Il2CppSystem.Collections.Generic.List<Il2CppCore.DataCenter.Metadata.Effect.EffectInstanceData>();
            var remembered = item.m_memoizedValues;
            if (remembered != null) remembered.type = ItemTypeData.GetItemTypeById((uint)own.Type);
        }

        private static void KeepPictures()
        {
            try
            {
                var loaded = UIUtils.ddmq;
                if (loaded == null) return;
                foreach (var own in _items)
                {
                    var picture = AscendiaArt.Picture(own.Picture);
                    if (picture == null) continue;
                    if (own.Monster > 0) picture = BossCardArt.On(picture, own.Monster);
                    own.Address ??= new AddressableEntry(
                        Il2CppCore.UILogic.Admin.AdminSelectItemUI.FindIconAddressableEntryType(Il2CppCore.UILogic.Admin.AdminSelectItemUI.ResourceType.Item),
                        OwnIcons + own.Id).address;
                    if (own.Shown != picture || own.Sprite == null)
                    {
                        own.Shown = picture;
                        own.Sprite = Sprite.Create(picture, new Rect(0f, 0f, picture.width, picture.height), new Vector2(0.5f, 0.5f), 100f);
                        own.Sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    }
                    // Again whenever the client let go of it.
                    foreach (QualityModifier size in Enum.GetValues(typeof(QualityModifier)))
                    {
                        var key = new Il2CppSystem.ValueTuple<string, QualityModifier>(own.Address, size);
                        if (!loaded.ContainsKey(key) || loaded[key] != own.Sprite) loaded[key] = own.Sprite;
                    }
                    own.Item.iconId = OwnIcons + own.Id;
                }
                if (_told) return;
                _told = true;
                string some = "";
                foreach (var entry in loaded)
                {
                    if (some.Length > 300) break;
                    if (entry.Key.Item1 != null && !entry.Key.Item1.Contains("99002")) some += $" {entry.Key.Item1} ({entry.Key.Item2})";
                }
                MelonLogger.Msg($"[JondoFix] {_items.Count} items of Ascendia's own, the first at {_items[0].Address}. The client's pictures are kept as:{some}");
            }
            catch (Exception ex)
            {
                _pictures = false;
                foreach (var own in _items) MelonLogger.Warning($"[JondoFix] {own.Name} keeps the client's picture: {ex.Message}");
            }
        }
    }
}
