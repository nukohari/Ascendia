using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jondo.Unity.Launcher;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>One of Ascendia's own items, in the place of a template the game left unused.</summary>
    /// <param name="Id">The unused template's.</param>
    /// <param name="Type">The client's item type: what shelf of the bag and which marketplace it goes to.</param>
    /// <param name="Picture">Its PNG in content/ascendia/icons, without the extension, for the client mod.</param>
    /// <param name="Skin">What wearing it in the appearance window draws, from content/ascendia/worn; 0 for what is not worn there.</param>
    /// <param name="WholeHead">A mask with a face of its own: the wearer's head is hidden under it.</param>
    /// <param name="Plain">Whether it loses the effects its template came with, which would be told in its tooltip and happen when it is used.</param>
    public sealed record AscendiaItem(int Id, string Name, string Description, int Type, int Level, string Picture, int Skin = 0, bool WholeHead = false, bool Plain = false);

    /// <summary>
    /// Ascendia's items: content/ascendia/items.json put into world.db's templates at each start.
    /// </summary>
    /// <remarks>
    /// What a template was is kept in AscendiaReplacedItems and put back first, so an item taken out of the file, or
    /// Ascended Monsters switched off, leaves the game's data as it came.
    /// </remarks>
    public static class AscendiaItems
    {
        public const string File = "ascendia/items.json";

        private sealed record Catalogue(List<AscendiaItem> Items, List<Gone>? Became = null);

        /// <summary>An item of ours that is no more, and the one its owners have now.</summary>
        internal sealed record Gone(int Id, int Now);

        /// <summary>The skins of ours start here: far over the game's own, and the most the client can count to is 32767.</summary>
        internal const int FirstSkin = 32_000;

        /// <summary>The appearance window's types: hat, cape and shield, costume, shoulder pads and wings.</summary>
        private static readonly int[] WornTypes = [246, 247, 248, 199, 299, 300];

        private static IReadOnlyDictionary<int, string> _names = new Dictionary<int, string>();
        private static IReadOnlyDictionary<int, AscendiaItem> _worn = new Dictionary<int, AscendiaItem>();
        private static IReadOnlySet<int> _masks = new HashSet<int>();

        /// <summary>One of Ascendia's items by its id, as the client shows it; null for any other.</summary>
        internal static string? NameOf(int id) => _names.GetValueOrDefault(id);

        /// <summary>The look of ours that a garment of the appearance window has; 0 for one that looks as the game made it.</summary>
        internal static int SkinOf(int id) => _worn.GetValueOrDefault(id)?.Skin ?? 0;

        /// <summary>The type of a garment with a look of ours, which need not be the one its template came with; 0 for any other item.</summary>
        internal static int WornTypeOf(int id) => _worn.GetValueOrDefault(id)?.Type ?? 0;

        /// <summary>Whether a look of ours stands in for the wearer's whole head.</summary>
        internal static bool HidesHead(int skin) => _masks.Contains(skin);

        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

        internal static IReadOnlyList<AscendiaItem> Parse(string text)
        {
            var items = JsonSerializer.Deserialize<Catalogue>(text, Json)!.Items;
            if (items.Select(i => i.Id).Distinct().Count() != items.Count) throw new InvalidDataException("Ascendia's items: two share an id.");
            foreach (var item in items)
                if (item.Id <= 0 || item.Type <= 0 || item.Level < 1 || string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(item.Description))
                    throw new InvalidDataException($"Ascendia's items: {item.Id} has something missing or out of range.");
            var worn = items.Where(i => i.Skin != 0).ToList();
            if (worn.Select(i => i.Skin).Distinct().Count() != worn.Count) throw new InvalidDataException("Ascendia's items: two share a skin.");
            foreach (var item in worn)
                if (item.Skin is < FirstSkin or > short.MaxValue || !WornTypes.Contains(item.Type))
                    throw new InvalidDataException($"Ascendia's items: {item.Id} has a skin out of range, or is not of a type the appearance window takes.");
            if (items.Any(i => i.WholeHead && (i.Skin == 0 || i.Type != 246))) throw new InvalidDataException("Ascendia's items: only a hat with a look of its own hides the head.");
            return items;
        }

        internal static IReadOnlyList<Gone> ParseGone(string text, IReadOnlyList<AscendiaItem> items)
        {
            var gone = JsonSerializer.Deserialize<Catalogue>(text, Json)!.Became ?? [];
            foreach (var each in gone)
                if (items.Any(i => i.Id == each.Id) || items.All(i => i.Id != each.Now))
                    throw new InvalidDataException($"Ascendia's items: {each.Id} is still there, or became {each.Now}, which is not.");
            return gone;
        }

        /// <summary>At startup, after the database and before anything reads a template.</summary>
        public static void Initialize()
        {
            string text = AscendedMonsters.Enabled ? System.IO.File.ReadAllText(Paths.ContentFile(File)) : """{"items":[]}""";
            var items = Parse(text);
            Remember(items);
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            Apply(db, items);
            foreach (var gone in ParseGone(text, items)) Replace(db, gone);
            if (items.Count > 0) Console.WriteLine($"[Ascendia] {items.Count} items of its own in place.");
        }

        internal static void Remember(IReadOnlyList<AscendiaItem> items)
        {
            _names = items.ToDictionary(i => i.Id, i => i.Name);
            _worn = items.Where(i => i.Skin != 0).ToDictionary(i => i.Id);
            _masks = items.Where(i => i.WholeHead).Select(i => i.Skin).ToHashSet();
        }

        /// <summary>Wherever somebody has or wears an item that is gone, the one it became takes its place.</summary>
        internal static void Replace(SqliteConnection db, Gone gone)
        {
            using var transaction = db.BeginTransaction(deferred: false);
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$old", gone.Id);
            command.Parameters.AddWithValue("$new", gone.Now);
            int changed = 0;
            // The collection keeps one of each.
            Run("AccountCosmetics", "DELETE FROM AccountCosmetics WHERE Gid = $old AND AccountId IN (SELECT AccountId FROM AccountCosmetics WHERE Gid = $new);");
            foreach (string table in new[] { "AccountCosmetics", "CharacterItems", "BankItems", "HavenBagChest", "StorageItems", "MarketplaceListings", "AccountGifts" })
                Run(table, $"UPDATE {table} SET Gid = $new WHERE Gid = $old;");
            Run("CharacterItemShortcuts", "UPDATE CharacterItemShortcuts SET ItemGid = $new WHERE ItemGid = $old; UPDATE CharacterItemShortcuts SET ObjectGid = $new WHERE ObjectGid = $old;");
            // Worn, and in the outfits somebody saved: a garment's uid there is its id times 1000 and its variant (AppearanceHandler).
            Run("CharacterAppearance", "UPDATE CharacterAppearance SET Gid = $new, Uid = Uid + ($new - $old) * 1000 WHERE Gid = $old;");
            Run("CharacterOutfits", "UPDATE CharacterOutfits SET Look = REPLACE(REPLACE(Look, '\"Uid\":' || $old || '000,', '\"Uid\":' || $new || '000,'), '\"Gid\":' || $old || ',', '\"Gid\":' || $new || ',') " +
                "WHERE Look LIKE '%\"Gid\":' || $old || ',%';");
            transaction.Commit();
            if (changed > 0) Console.WriteLine($"[Ascendia] {gone.Id} is gone: {changed} of them are {gone.Now} now.");

            // On a database that was never played on, some of these are not there yet.
            void Run(string table, string sql)
            {
                command.CommandText = $"SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '{table}';";
                if ((long)command.ExecuteScalar()! == 0) return;
                command.CommandText = sql;
                changed += command.ExecuteNonQuery();
            }
        }

        internal static void Apply(SqliteConnection db, IReadOnlyList<AscendiaItem> items)
        {
            using var transaction = db.BeginTransaction(deferred: false);
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                "UPDATE ItemTemplates SET Type = was.Type, Data = was.Data FROM AscendiaReplacedItems was WHERE was.Id = ItemTemplates.Id;" +
                "UPDATE Translations SET Text = was.Name FROM AscendiaReplacedItems was WHERE Translations.Key = CAST(was.NameId AS TEXT);" +
                "UPDATE Translations SET Text = was.Description FROM AscendiaReplacedItems was WHERE Translations.Key = CAST(was.DescriptionId AS TEXT);" +
                // Some templates of the game's have no name at all: that is what they go back to.
                "DELETE FROM Translations WHERE Text = '' AND Key IN (SELECT CAST(NameId AS TEXT) FROM AscendiaReplacedItems UNION SELECT CAST(DescriptionId AS TEXT) FROM AscendiaReplacedItems);" +
                "DELETE FROM AscendiaReplacedItems;";
            command.ExecuteNonQuery();

            foreach (var item in items)
            {
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$id", item.Id);
                command.CommandText = "SELECT Data FROM ItemTemplates WHERE Id = $id;";
                if (command.ExecuteScalar() is not string data) throw new InvalidDataException($"Ascendia's items: there is no template {item.Id} to take the place of.");
                var template = JsonNode.Parse(data)!.AsObject();
                command.Parameters.AddWithValue("$name", (long)template["nameId"]!);
                command.Parameters.AddWithValue("$description", (long)template["descriptionId"]!);
                command.CommandText =
                    "INSERT INTO AscendiaReplacedItems (Id, Type, Data, NameId, Name, DescriptionId, Description) " +
                    "SELECT Id, Type, Data, $name, COALESCE((SELECT Text FROM Translations WHERE Key = CAST($name AS TEXT)), ''), " +
                    "$description, COALESCE((SELECT Text FROM Translations WHERE Key = CAST($description AS TEXT)), '') FROM ItemTemplates WHERE Id = $id;";
                command.ExecuteNonQuery();

                template["typeId"] = item.Type;
                template["level"] = item.Level;
                // None of ours belongs to a set of the game's, and some came as pets, whose look is a creature.
                if (item.Skin != 0) (template["itemSetId"], template["appearanceId"]) = (-1, 0);
                if (item.Plain) (template["possibleEffects"], template["criterions"]) = (new JsonObject { ["Array"] = new JsonArray() }, "");
                command.Parameters.AddWithValue("$type", item.Type);
                command.Parameters.AddWithValue("$data", template.ToJsonString());
                command.Parameters.AddWithValue("$called", item.Name);
                command.Parameters.AddWithValue("$told", item.Description);
                command.CommandText =
                    "UPDATE ItemTemplates SET Type = $type, Data = $data WHERE Id = $id;" +
                    "INSERT INTO Translations (Key, Text) VALUES (CAST($name AS TEXT), $called), (CAST($description AS TEXT), $told) " +
                    "ON CONFLICT (Key) DO UPDATE SET Text = excluded.Text;";
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
    }
}
