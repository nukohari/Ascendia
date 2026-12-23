using System;
using System.Collections.Concurrent;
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

        private static readonly ConcurrentDictionary<long, string> _difficulties = new();

        /// <summary>Creates the tables once. True when it did.</summary>
        internal static bool Migrate(SqliteConnection db)
        {
            using var transaction = db.BeginTransaction(deferred: false);
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$name", Migration);
            command.CommandText = "CREATE TABLE IF NOT EXISTS JondoMigrations (Name TEXT PRIMARY KEY, AppliedAt TEXT NOT NULL);";
            command.ExecuteNonQuery();
            command.CommandText = "SELECT 1 FROM JondoMigrations WHERE Name = $name;";
            if (command.ExecuteScalar() != null) return false;

            foreach (string sql in new[]
            {
                "CREATE TABLE CharacterAscendia (CharacterId INTEGER PRIMARY KEY, Difficulty TEXT NOT NULL DEFAULT '');",
                "CREATE TABLE AscendiaLevelHistory (Character INTEGER PRIMARY KEY, AccountId INTEGER NOT NULL, " +
                    "ServerId INTEGER, HighestLevel INTEGER NOT NULL);",
                "CREATE INDEX AscendiaLevelHistoryByAccount ON AscendiaLevelHistory (AccountId);",
                "INSERT INTO AscendiaLevelHistory SELECT Id, AccountId, ServerId, Level FROM Characters;",
                Trigger("AscendiaLevelOnCreation", "INSERT"),
                Trigger("AscendiaLevelOnChange", "UPDATE OF Level, AccountId, ServerId"),
                "INSERT INTO JondoMigrations (Name, AppliedAt) VALUES ($name, strftime('%Y-%m-%dT%H:%M:%fZ','now'));",
            })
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

        /// <summary>For the tests: reads the database again, as a restart does.</summary>
        internal static void ForgetCache() => _difficulties.Clear();

        private static SqliteConnection Open()
        {
            var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            return db;
        }
    }
}
