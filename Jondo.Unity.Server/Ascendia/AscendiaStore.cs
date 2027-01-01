using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>What Ascendia keeps of its own in world.db.</summary>
    /// <remarks>
    /// CharacterAscendia goes with its character: its name and its CharacterId column put it among the
    /// tables a deletion empties and a restoration brings back (DatabaseManager.OwnedTables).
    /// AscendiaLevelHistory outlives it on purpose: the highest level each character ever reached.
    /// Triggers write it, so no path that changes a level can forget to.
    /// </remarks>
    public static class AscendiaStore
    {
        internal const string Migration = "20261223-ascendia-progress";

        internal const string AscendedMigration = "20261224-ascended-monsters";

        internal const string ItemsMigration = "20261225-ascendia-items";

        internal const string SpellsMigration = "20261226-spell-ascension";

        internal const string ForgeMigration = "20261227-ascended-forge";

        internal const string TutorialMigration = "20261227-ascendia-tutorial";

        internal const string ScriptMigration = "20261228-tutorial-script";

        internal const string MechanicsMigration = "20261229-dungeon-mechanics";

        internal const string FiguresMigration = "20261229-dofus-figures";

        internal const string PassMigration = "20270101-ascension-pass";

        internal const string BoostsMigration = "20270101-ascendia-boosts";

        private static readonly ConcurrentDictionary<long, string> _difficulties = new();

        /// <summary>Creates the tables once. True when it did.</summary>
        internal static bool Migrate(SqliteConnection db)
            => Apply(db, Migration,
                "CREATE TABLE CharacterAscendia (CharacterId INTEGER PRIMARY KEY, Difficulty TEXT NOT NULL DEFAULT '');",
                "CREATE TABLE AscendiaLevelHistory (Character INTEGER PRIMARY KEY, AccountId INTEGER NOT NULL, " +
                    "ServerId INTEGER, HighestLevel INTEGER NOT NULL);",
                "CREATE INDEX AscendiaLevelHistoryByAccount ON AscendiaLevelHistory (AccountId);",
                "INSERT INTO AscendiaLevelHistory SELECT Id, AccountId, ServerId, Level FROM Characters;",
                Trigger("AscendiaLevelOnCreation", "INSERT"),
                Trigger("AscendiaLevelOnChange", "UPDATE OF Level, AccountId, ServerId"))
             | Apply(db, AscendedMigration,
                "CREATE TABLE AscendiaWorld (Key TEXT PRIMARY KEY, Value INTEGER NOT NULL);",
                "INSERT INTO AscendiaWorld (Key, Value) VALUES ('AscendedSeed', random());",
                "CREATE TABLE AscendedDefeats (GroupId INTEGER PRIMARY KEY, Times INTEGER NOT NULL);")
             | Apply(db, ItemsMigration,
                "CREATE TABLE AscendiaReplacedItems (Id INTEGER PRIMARY KEY, Type INTEGER, Data TEXT, NameId INTEGER, Name TEXT, " +
                    "DescriptionId INTEGER, Description TEXT);")
             | Apply(db, SpellsMigration,
                "CREATE TABLE CharacterSpellSlots (CharacterId INTEGER NOT NULL, SpellId INTEGER NOT NULL, Slots INTEGER NOT NULL, " +
                    "PRIMARY KEY (CharacterId, SpellId));",
                // Slot is the one it is worn in, 0 for none.
                "CREATE TABLE CharacterSpellEnhancements (CharacterId INTEGER NOT NULL, SpellId INTEGER NOT NULL, Enhancement TEXT NOT NULL, " +
                    "Slot INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (CharacterId, SpellId, Enhancement));",
                "CREATE UNIQUE INDEX CharacterSpellEnhancementsWorn ON CharacterSpellEnhancements (CharacterId, SpellId, Slot) WHERE Slot > 0;")
             | Apply(db, ForgeMigration,
                // What happens once for a character, or so many times: Remaining is how many are left.
                "CREATE TABLE CharacterAscendiaMarks (CharacterId INTEGER NOT NULL, Mark TEXT NOT NULL, Remaining INTEGER NOT NULL, " +
                    "PRIMARY KEY (CharacterId, Mark));")
             | Apply(db, TutorialMigration,
                // Step only goes up. Required is 1 while a new character may not leave the island.
                "CREATE TABLE CharacterTutorial (CharacterId INTEGER PRIMARY KEY, Step INTEGER NOT NULL DEFAULT 0, Required INTEGER NOT NULL DEFAULT 0);")
             | Apply(db, ScriptMigration,
                // The ten steps of the first tutorial, on those of the owner's script.
                "UPDATE CharacterTutorial SET Step = CASE Step WHEN 3 THEN 4 WHEN 4 THEN 5 WHEN 5 THEN 7 WHEN 6 THEN 10 WHEN 7 THEN 14 " +
                    "WHEN 8 THEN 16 WHEN 9 THEN 17 ELSE Step END;")
             | Apply(db, MechanicsMigration,
                // A row is a dungeon beaten with its boss's mechanics on, at a difficulty. Off is whether the character turned them off there.
                "CREATE TABLE CharacterDungeonMechanics (CharacterId INTEGER NOT NULL, Dungeon INTEGER NOT NULL, Difficulty TEXT NOT NULL, " +
                    "Off INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (CharacterId, Dungeon, Difficulty));")
             | Apply(db, FiguresMigration,
                // The figures each Ascended Dofus of this world was made with (DofusRefit). The Infernal Dofus's first ones, which
                // some were made with before anything kept them.
                "CREATE TABLE AscendiaDofusFigures (Item INTEGER PRIMARY KEY, Ranks TEXT NOT NULL);",
                $"INSERT INTO AscendiaDofusFigures (Item, Ranks) VALUES (21840, '[{string.Join(",", Enumerable.Range(1, 5).Select(FirstInfernal))}]');")
             | Apply(db, PassMigration, PassStore.Tables)
             | Apply(db, BoostsMigration,
                // EndsAt in seconds since 1970.
                "CREATE TABLE CharacterBoosts (CharacterId INTEGER NOT NULL, Kind TEXT NOT NULL, EndsAt INTEGER NOT NULL, PRIMARY KEY (CharacterId, Kind));");

        private static string FirstInfernal(int rank) => $"{{\"finalDamage\":{2 * rank},\"vitality\":{100 * rank}," +
            string.Join(",", new[] { "strength", "intelligence", "chance", "agility", "prospecting", "wisdom" }.Select(f => $"\"{f}\":{20 * rank}")) + "}";

        private static bool Apply(SqliteConnection db, string name, params string[] statements)
        {
            using var transaction = db.BeginTransaction(deferred: false);
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$name", name);
            command.CommandText = "CREATE TABLE IF NOT EXISTS JondoMigrations (Name TEXT PRIMARY KEY, AppliedAt TEXT NOT NULL);";
            command.ExecuteNonQuery();
            command.CommandText = "SELECT 1 FROM JondoMigrations WHERE Name = $name;";
            if (command.ExecuteScalar() != null) return false;

            foreach (string sql in statements.Append("INSERT INTO JondoMigrations (Name, AppliedAt) VALUES ($name, strftime('%Y-%m-%dT%H:%M:%fZ','now'));"))
            {
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            return true;
        }

        private static string Trigger(string name, string on)
            => $"CREATE TRIGGER {name} AFTER {on} ON Characters BEGIN " +
               "INSERT INTO AscendiaLevelHistory (Character, AccountId, ServerId, HighestLevel) " +
               "VALUES (NEW.Id, NEW.AccountId, NEW.ServerId, NEW.Level) " +
               "ON CONFLICT (Character) DO UPDATE SET AccountId = excluded.AccountId, ServerId = excluded.ServerId, " +
               "HighestLevel = MAX(HighestLevel, excluded.HighestLevel); END;";

        /// <summary>The highest level any other character of the same account and server ever reached; 0 without one.</summary>
        public static int HighestOther(long characterId)
        {
            using var db = Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT COALESCE(MAX(other.HighestLevel), 0) FROM Characters me " +
                                  "JOIN AscendiaLevelHistory other ON other.AccountId = me.AccountId AND other.Character <> me.Id " +
                                  "AND COALESCE(other.ServerId, $server) = COALESCE(me.ServerId, $server) WHERE me.Id = $id;";
            command.Parameters.AddWithValue("$id", characterId);
            command.Parameters.AddWithValue("$server", DatabaseManager.DefaultServerId);
            return Convert.ToInt32(command.ExecuteScalar());
        }

        /// <summary>The id of the difficulty a character chose; empty when it never did.</summary>
        public static string DifficultyOf(long characterId) => _difficulties.GetOrAdd(characterId, id =>
        {
            using var db = Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT Difficulty FROM CharacterAscendia WHERE CharacterId = $id;";
            command.Parameters.AddWithValue("$id", id);
            return command.ExecuteScalar() as string ?? "";
        });

        public static void SaveDifficulty(long characterId, string difficulty)
        {
            using var db = Open();
            using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO CharacterAscendia (CharacterId, Difficulty) VALUES ($id, $difficulty) " +
                                  "ON CONFLICT (CharacterId) DO UPDATE SET Difficulty = excluded.Difficulty;";
            command.Parameters.AddWithValue("$id", characterId);
            command.Parameters.AddWithValue("$difficulty", difficulty);
            command.ExecuteNonQuery();
            _difficulties[characterId] = difficulty;
        }

        /// <summary>Whether a character turned a dungeon's mechanics off at a difficulty; null while it has not beaten it there with them on.</summary>
        public static bool? MechanicsOff(long characterId, int dungeon, string difficulty)
        {
            using var db = Open();
            using var command = MechanicsCommand(db, "SELECT Off FROM CharacterDungeonMechanics WHERE CharacterId = $id AND Dungeon = $dungeon AND Difficulty = $difficulty;",
                characterId, dungeon, difficulty);
            return command.ExecuteScalar() is long off ? off != 0 : null;
        }

        /// <summary>Remembers a dungeon beaten with its mechanics on. Whether it is the first time.</summary>
        public static bool SaveMechanicsBeaten(long characterId, int dungeon, string difficulty)
        {
            using var db = Open();
            using var command = MechanicsCommand(db, "INSERT OR IGNORE INTO CharacterDungeonMechanics (CharacterId, Dungeon, Difficulty) VALUES ($id, $dungeon, $difficulty);",
                characterId, dungeon, difficulty);
            return command.ExecuteNonQuery() > 0;
        }

        /// <summary>Keeps a character's choice there; false while it has not beaten it.</summary>
        public static bool SaveMechanicsOff(long characterId, int dungeon, string difficulty, bool off)
        {
            using var db = Open();
            using var command = MechanicsCommand(db, "UPDATE CharacterDungeonMechanics SET Off = $off WHERE CharacterId = $id AND Dungeon = $dungeon AND Difficulty = $difficulty;",
                characterId, dungeon, difficulty);
            command.Parameters.AddWithValue("$off", off ? 1 : 0);
            return command.ExecuteNonQuery() > 0;
        }

        private static SqliteCommand MechanicsCommand(SqliteConnection db, string text, long characterId, int dungeon, string difficulty)
        {
            var command = db.CreateCommand();
            command.CommandText = text;
            command.Parameters.AddWithValue("$id", characterId);
            command.Parameters.AddWithValue("$dungeon", dungeon);
            command.Parameters.AddWithValue("$difficulty", difficulty);
            return command;
        }

        /// <summary>This world's own number, which its loaded groups' rarities are drawn from.</summary>
        public static long AscendedSeed()
        {
            using var db = Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT Value FROM AscendiaWorld WHERE Key = 'AscendedSeed';";
            return Convert.ToInt64(command.ExecuteScalar());
        }

        /// <summary>How many times each of the world's loaded groups has been defeated.</summary>
        public static Dictionary<long, long> AscendedDefeats()
        {
            using var db = Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT GroupId, Times FROM AscendedDefeats;";
            using var reader = command.ExecuteReader();
            var defeats = new Dictionary<long, long>();
            while (reader.Read()) defeats[reader.GetInt64(0)] = reader.GetInt64(1);
            return defeats;
        }

        public static void SaveAscendedDefeat(long groupId)
        {
            using var db = Open();
            using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO AscendedDefeats (GroupId, Times) VALUES ($id, 1) ON CONFLICT (GroupId) DO UPDATE SET Times = Times + 1;";
            command.Parameters.AddWithValue("$id", groupId);
            command.ExecuteNonQuery();
        }

        /// <summary>For the tests: reads the database again, as a restart does.</summary>
        internal static void ForgetCache() => _difficulties.Clear();

        internal static SqliteConnection Open()
        {
            var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            return db;
        }
    }
}
