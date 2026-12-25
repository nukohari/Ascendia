using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The pet every character starts with: one of the game's own, giving what content/ascendia/starter_pet.json says.
    /// </summary>
    /// <remarks>
    /// A character is given it once in its life, bound to it: at its creation, or at the server's next start for one that
    /// was there before. It is worn at once unless something is already in the pet's slot. It carries no level of its own
    /// (<see cref="Pets.LevelOf"/>), which is a full-grown pet: it eats nothing, so it never gives more.
    /// </remarks>
    public static class StarterPet
    {
        internal const string File = "ascendia/starter_pet.json";
        private const string Mark = "gift:starter-pet";

        /// <param name="Item">The template of the game's pet.</param>
        /// <param name="Level">The level wearing it asks, in place of the template's: here, and in the client by JondoFix.</param>
        /// <param name="Gives">The game's effects it carries, with their values.</param>
        /// <param name="Replaces">Items turned into it, wherever a character has one.</param>
        internal sealed record Pet(int Item, int Level, IReadOnlyDictionary<int, int> Gives, IReadOnlyList<int> Replaces)
        {
            internal string Effects() => Forgemagic.Serialize([.. Gives.Select(g => new Equipment.ItemEffect(g.Key, g.Value, 0, 0)), new(ItemBinding.Character, 0, 0, 0)]);
        }

        private static readonly Lazy<Pet> _pet = new(() => Parse(System.IO.File.ReadAllText(Paths.ContentFile(File))));

        /// <summary>The pet; null on a server without Ascended Monsters, which is what switches Ascendia's items on.</summary>
        internal static Pet? Current => AscendedMonsters.Enabled ? _pet.Value : null;

        internal static Pet Parse(string text)
        {
            var pet = JsonSerializer.Deserialize<Pet>(text, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            if (pet.Item <= 0 || pet.Level < 1 || pet.Gives is not { Count: > 0 } || pet.Gives.Any(g => g.Key <= 0 || g.Value < 1))
                throw new InvalidDataException("The starter pet has something missing or out of range.");
            if (pet.Replaces?.Contains(pet.Item) == true) throw new InvalidDataException("The starter pet cannot replace itself.");
            return pet with { Replaces = pet.Replaces ?? [] };
        }

        /// <summary>Gives it to a character that has never had it. False when it had, or there is no pet.</summary>
        internal static bool Give(long character) => GiveTo([character]) > 0;

        /// <summary>At startup: in place of what it replaces, and to every character that has never been given one.</summary>
        public static void GiveToAll()
        {
            if (Current is not { } pet) return;
            int replaced = Replace(pet);
            if (replaced > 0) Console.WriteLine($"[Ascendia] {replaced} earlier starter pet(s) turned into item {pet.Item}.");
            var without = new List<long>();
            using (var db = AscendiaStore.Open())
            using (var command = db.CreateCommand())
            {
                // Those of Dofus 2.07 play another client, which knows nothing of Ascendia's items.
                command.CommandText = "SELECT Id FROM Characters c WHERE COALESCE(ServerId, 0) <> $old " +
                    "AND NOT EXISTS (SELECT 1 FROM CharacterAscendiaMarks m WHERE m.CharacterId = c.Id AND m.Mark = $mark);";
                command.Parameters.AddWithValue("$old", Dofus2Settings.CharacterServerId);
                command.Parameters.AddWithValue("$mark", Mark);
                using var reader = command.ExecuteReader();
                while (reader.Read()) without.Add(reader.GetInt64(0));
            }
            int given = GiveTo(without);
            if (given > 0) Console.WriteLine($"[Ascendia] The starter pet given to {given} character(s) that had none.");
        }

        /// <summary>The earlier ones become this one where they are: worn stays worn, in the bag stays in the bag or the bank.</summary>
        private static int Replace(Pet pet)
        {
            using var db = AscendiaStore.Open();
            using var transaction = db.BeginTransaction(deferred: false);
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$gid", pet.Item);
            command.Parameters.AddWithValue("$effects", pet.Effects());
            var old = command.Parameters.Add("$old", SqliteType.Integer);
            int replaced = 0;
            foreach (int item in pet.Replaces)
                foreach (string where in new[] { "CharacterItems", "BankItems", "StorageItems" })
                {
                    old.Value = item;
                    command.CommandText = $"UPDATE {where} SET Gid = $gid, Effects = $effects WHERE Gid = $old;";
                    replaced += command.ExecuteNonQuery();
                }
            transaction.Commit();
            return replaced;
        }

        private static int GiveTo(IReadOnlyList<long> characters)
        {
            if (Current is not { } pet || characters.Count == 0) return 0;
            // Before the transaction: the first of them reads the database by itself.
            var uids = characters.Select(_ => DatabaseManager.NextItemUid()).ToList();

            using var db = AscendiaStore.Open();
            using var transaction = db.BeginTransaction(deferred: false);
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$mark", Mark);
            command.Parameters.AddWithValue("$gid", pet.Item);
            command.Parameters.AddWithValue("$effects", pet.Effects());
            command.Parameters.AddWithValue("$slot", LegendaryPets.PetSlot);
            command.Parameters.AddWithValue("$bag", Equipment.Bag);
            var character = command.Parameters.Add("$c", SqliteType.Integer);
            var uid = command.Parameters.Add("$uid", SqliteType.Integer);
            int given = 0;
            foreach (var (id, itemUid) in characters.Zip(uids))
            {
                character.Value = id;
                uid.Value = itemUid;
                command.CommandText = "INSERT OR IGNORE INTO CharacterAscendiaMarks (CharacterId, Mark, Remaining) VALUES ($c, $mark, 0);";
                if (command.ExecuteNonQuery() == 0) continue;
                command.CommandText = "INSERT INTO CharacterItems (CharacterId, Uid, Gid, Quantity, Position, Effects) VALUES ($c, $uid, $gid, 1, " +
                    "CASE WHEN EXISTS (SELECT 1 FROM CharacterItems WHERE CharacterId = $c AND Position = $slot) THEN $bag ELSE $slot END, $effects);";
                command.ExecuteNonQuery();
                given++;
            }
            transaction.Commit();
            return given;
        }
    }
}
