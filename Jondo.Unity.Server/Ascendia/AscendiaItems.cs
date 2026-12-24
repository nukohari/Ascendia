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
    /// <param name="Gives">What one given to a character carries: "ap", or what a rank of an Ascended Dofus can give.</param>
    /// <param name="Starter">Whether every character is given one (StarterPet).</param>
    public sealed record AscendiaItem(int Id, string Name, string Description, int Type, int Level, string Picture,
        IReadOnlyDictionary<string, int>? Gives = null, bool Starter = false)
    {
        /// <summary>The game's effect for each thing it gives.</summary>
        internal IEnumerable<(int Effect, int Value)> Effects()
            => (Gives ?? new Dictionary<string, int>()).Select(g => (g.Key == "ap" ? ActionPoints : ForgeFigures.Effects[g.Key], g.Value));

        internal const int ActionPoints = 111;
    }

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

        private sealed record Catalogue(List<AscendiaItem> Items);

        private static IReadOnlyDictionary<int, string> _names = new Dictionary<int, string>();

        /// <summary>One of Ascendia's items by its id, as the client shows it; null for any other.</summary>
        internal static string? NameOf(int id) => _names.GetValueOrDefault(id);

        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

        /// <summary>The file's items, whatever the server's settings.</summary>
        internal static IReadOnlyList<AscendiaItem> Read() => Parse(System.IO.File.ReadAllText(Paths.ContentFile(File)));

        internal static IReadOnlyList<AscendiaItem> Parse(string text)
        {
            var items = JsonSerializer.Deserialize<Catalogue>(text, Json)!.Items;
            if (items.Select(i => i.Id).Distinct().Count() != items.Count) throw new InvalidDataException("Ascendia's items: two share an id.");
            foreach (var item in items)
                if (item.Id <= 0 || item.Type <= 0 || item.Level < 1 || string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(item.Description))
                    throw new InvalidDataException($"Ascendia's items: {item.Id} has something missing or out of range.");
            foreach (var item in items)
                if (item.Gives?.Any(g => g.Value < 1 || g.Key != "ap" && !ForgeFigures.Effects.ContainsKey(g.Key)) == true)
                    throw new InvalidDataException($"Ascendia's items: {item.Id} gives something unknown, or none of it.");
            if (items.Count(i => i.Starter) > 1) throw new InvalidDataException("Ascendia's items: a character starts with one pet, and two are marked.");
            return items;
        }

        /// <summary>At startup, after the database and before anything reads a template.</summary>
        public static void Initialize()
        {
            var items = AscendedMonsters.Enabled ? Read() : [];
            _names = items.ToDictionary(i => i.Id, i => i.Name);
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            Apply(db, items);
            if (items.Count > 0) Console.WriteLine($"[Ascendia] {items.Count} items of its own in place.");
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
                command.Parameters.AddWithValue("$type", item.Type);
                command.Parameters.AddWithValue("$data", template.ToJsonString());
                command.Parameters.AddWithValue("$called", item.Name);
                command.Parameters.AddWithValue("$told", item.Description);
                command.CommandText =
                    "UPDATE ItemTemplates SET Type = $type, Data = $data WHERE Id = $id;" +
                    "UPDATE Translations SET Text = $called WHERE Key = CAST($name AS TEXT);" +
                    "UPDATE Translations SET Text = $told WHERE Key = CAST($description AS TEXT);";
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
    }
}
