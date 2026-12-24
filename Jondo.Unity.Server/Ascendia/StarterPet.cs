using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The pet every character starts with: the item of content/ascendia/items.json marked as "starter".
    /// </summary>
    /// <remarks>
    /// A character is given it once in its life, bound to it: at its creation, or at the server's next start for one that
    /// was there before. It is worn at once unless something is already in the pet's slot. The client has no look for it:
    /// the server draws nothing, and JondoFix (AscendiaPets.cs) puts its picture beside whoever <see cref="ShownBy"/> says.
    /// </remarks>
    public static class StarterPet
    {
        private const string Mark = "gift:starter-pet";

        private static readonly Lazy<AscendiaItem?> _item = new(() => AscendiaItems.Read().FirstOrDefault(i => i.Starter));

        /// <summary>The pet; null on a server without one, or without Ascendia's items.</summary>
        internal static AscendiaItem? Item => AscendedMonsters.Enabled ? _item.Value : null;

        /// <summary>Gives it to a character that has never had it. False when it had, or there is no pet.</summary>
        internal static bool Give(long character) => GiveTo([character]) > 0;

        /// <summary>At startup: to every character that has never had it.</summary>
        public static void GiveToAll()
        {
            if (Item is not { } pet) return;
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
            if (given > 0) Console.WriteLine($"[Ascendia] {pet.Name} given to {given} character(s) that had none.");
        }

        private static int GiveTo(IReadOnlyList<long> characters)
        {
            if (Item is not { } pet || characters.Count == 0) return 0;
            string effects = Forgemagic.Serialize([.. pet.Effects().Select(e => new Equipment.ItemEffect(e.Effect, e.Value, 0, 0)), new(ItemBinding.Character, 0, 0, 0)]);
            // Before the transaction: the first of them reads the database by itself.
            var uids = characters.Select(_ => DatabaseManager.NextItemUid()).ToList();

            using var db = AscendiaStore.Open();
            using var transaction = db.BeginTransaction(deferred: false);
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$mark", Mark);
            command.Parameters.AddWithValue("$gid", pet.Id);
            command.Parameters.AddWithValue("$effects", effects);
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

        /// <summary>
        /// Whether a player walks the map with it: worn, on foot, out of a fight, and with no other pet chosen, nor its own
        /// hidden, in the appearance window.
        /// </summary>
        internal static bool ShownBy(GameSession session)
            => Item is { } pet && !session.State.IsInFight
               && Equipment.InSlot(session, LegendaryPets.PetSlot)?.Template == pet.Id
               && Mounts.Ridden(session) == null
               && Wardrobe.AppearanceOf(session.CharacterId).All(w => w.Slot != Cosmetics.SlotPet);
    }
}
