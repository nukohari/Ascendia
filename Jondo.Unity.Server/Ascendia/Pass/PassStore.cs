using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>What the Ascension Pass keeps in world.db.</summary>
    /// <remarks>
    /// Everything belongs to the account and to a season, and a season that ends keeps its rows: they are its archive, and what
    /// was earned in it can still be claimed. No table has a CharacterId column on purpose, so that deleting a character takes
    /// nothing with it (DatabaseManager.OwnedTables). Every moment is the server's own time, written so that it sorts.
    /// </remarks>
    internal static class PassStore
    {
        internal const string Free = "free", Premium = "premium";

        internal static readonly string[] Tables =
        [
            // State: draft, scheduled, active or completed. Revision goes up with each change of the definition.
            "CREATE TABLE AscendiaSeasons (Id TEXT PRIMARY KEY, Definition TEXT NOT NULL, Revision INTEGER NOT NULL DEFAULT 1, State TEXT NOT NULL DEFAULT 'draft', " +
                "StartsAt TEXT, EndsAt TEXT, EndedAt TEXT, CreatedAt TEXT NOT NULL);",
            "CREATE UNIQUE INDEX AscendiaSeasonsOneActive ON AscendiaSeasons (State) WHERE State = 'active';",
            // Tier is the highest ever reached: what was earned stays so when the figures change.
            "CREATE TABLE AscendiaPassAccounts (Season TEXT NOT NULL, AccountId INTEGER NOT NULL, Xp INTEGER NOT NULL DEFAULT 0, Tier INTEGER NOT NULL DEFAULT 0, " +
                "JoinedAt TEXT NOT NULL, PRIMARY KEY (Season, AccountId));",
            // Each thing that ever gave Pass XP, once: the source's own name is the key.
            "CREATE TABLE AscendiaPassLedger (Season TEXT NOT NULL, AccountId INTEGER NOT NULL, Source TEXT NOT NULL, Xp INTEGER NOT NULL, At TEXT NOT NULL, " +
                "PRIMARY KEY (Season, AccountId, Source));",
            // Kind is daily or weekly, and Period its day (2027-01-31) or the week of the season (1, 2...). Challenge is what was given, settled.
            "CREATE TABLE AscendiaPassChallenges (Season TEXT NOT NULL, AccountId INTEGER NOT NULL, Kind TEXT NOT NULL, Period TEXT NOT NULL, Slot INTEGER NOT NULL, " +
                "Challenge TEXT NOT NULL, Goal INTEGER NOT NULL, Progress INTEGER NOT NULL DEFAULT 0, Seen TEXT NOT NULL DEFAULT '', CompletedAt TEXT, " +
                "PRIMARY KEY (Season, AccountId, Kind, Period, Slot));",
            // Reward is what was given, as it was then; Character the one whose bag it went to.
            "CREATE TABLE AscendiaPassClaims (Season TEXT NOT NULL, AccountId INTEGER NOT NULL, Tier INTEGER NOT NULL, Track TEXT NOT NULL, Reward TEXT NOT NULL, " +
                "Character INTEGER NOT NULL, At TEXT NOT NULL, PRIMARY KEY (Season, AccountId, Tier, Track));",
            "CREATE TABLE AscendiaPassPremium (Season TEXT NOT NULL, AccountId INTEGER NOT NULL, GrantedBy INTEGER NOT NULL, GrantedAt TEXT NOT NULL, " +
                "PRIMARY KEY (Season, AccountId));",
            // The titles and emotes that every character of the account has, those still to be made too.
            "CREATE TABLE AscendiaAccountUnlocks (AccountId INTEGER NOT NULL, Kind TEXT NOT NULL, Id INTEGER NOT NULL, Season TEXT NOT NULL, At TEXT NOT NULL, " +
                "PRIMARY KEY (AccountId, Kind, Id));",
            "CREATE TABLE AscendiaFeaturedDungeons (Day TEXT PRIMARY KEY, Dungeon INTEGER NOT NULL, Forced INTEGER NOT NULL DEFAULT 0);",
            // Whether somebody of the account fell in the run of a dungeon it is in, and the place of the last room it fought in.
            "CREATE TABLE AscendiaDungeonRuns (AccountId INTEGER NOT NULL, Dungeon INTEGER NOT NULL, Room INTEGER NOT NULL, Fell INTEGER NOT NULL, " +
                "PRIMARY KEY (AccountId, Dungeon));",
            // What an account was already told, so that it is told once.
            "CREATE TABLE AscendiaPassTold (AccountId INTEGER NOT NULL, What TEXT NOT NULL, PRIMARY KEY (AccountId, What));",
        ];

        internal const string Stamp = "yyyy-MM-ddTHH:mm:ss";

        internal static string Write(DateTime at) => at.ToString(Stamp, System.Globalization.CultureInfo.InvariantCulture);
        internal static DateTime Read(string at) => DateTime.ParseExact(at, Stamp, System.Globalization.CultureInfo.InvariantCulture);
        internal static string Day(DateTime at) => at.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        // ─── SQL, in few words ─────────────────────────────────────────────────────────

        /// <summary>Does something in one transaction that nobody else can write during. What it answers is given back; when it throws, nothing is changed.</summary>
        internal static T Within<T>(Func<SqliteTransaction, T> act)
        {
            using var db = AscendiaStore.Open();
            using var transaction = db.BeginTransaction(deferred: false);
            var result = act(transaction);
            transaction.Commit();
            return result;
        }

        private static SqliteCommand Command(SqliteTransaction within, string sql, (string Name, object? Value)[] with)
        {
            var command = within.Connection!.CreateCommand();
            command.Transaction = within;
            command.CommandText = sql;
            foreach (var (name, value) in with) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
            return command;
        }

        internal static int Do(this SqliteTransaction within, string sql, params (string, object?)[] with)
        {
            using var command = Command(within, sql, with);
            return command.ExecuteNonQuery();
        }

        /// <summary>The first column of the first row, or what a type without one is.</summary>
        internal static T? One<T>(this SqliteTransaction within, string sql, params (string, object?)[] with)
        {
            using var command = Command(within, sql, with);
            return command.ExecuteScalar() is { } value and not DBNull ? (T)Convert.ChangeType(value, typeof(T), System.Globalization.CultureInfo.InvariantCulture) : default;
        }

        internal static List<T> Rows<T>(this SqliteTransaction within, string sql, Func<SqliteDataReader, T> read, params (string, object?)[] with)
        {
            using var command = Command(within, sql, with);
            using var reader = command.ExecuteReader();
            var rows = new List<T>();
            while (reader.Read()) rows.Add(read(reader));
            return rows;
        }

        // ─── What an account has ────────────────────────────────────────────────────────

        internal static (long Xp, int Tier) Standing(this SqliteTransaction within, string season, long account)
            => within.Rows("SELECT Xp, Tier FROM AscendiaPassAccounts WHERE Season = $s AND AccountId = $a;", r => (r.GetInt64(0), r.GetInt32(1)), ("$s", season), ("$a", account)).FirstOrDefault();

        internal static bool HasPremium(this SqliteTransaction within, string season, long account)
            => within.One<long>("SELECT 1 FROM AscendiaPassPremium WHERE Season = $s AND AccountId = $a;", ("$s", season), ("$a", account)) == 1;

        internal static HashSet<(int Tier, string Track)> Claimed(this SqliteTransaction within, string season, long account)
            => [.. within.Rows("SELECT Tier, Track FROM AscendiaPassClaims WHERE Season = $s AND AccountId = $a;", r => (r.GetInt32(0), r.GetString(1)), ("$s", season), ("$a", account))];

        /// <summary>Gives Pass XP for something, once however often it is asked. The tiers it took the account through; null when that had been paid.</summary>
        internal static (int Before, int After)? Award(this SqliteTransaction within, PassSeason season, long account, string source, int xp, DateTime at)
        {
            if (within.Do("INSERT OR IGNORE INTO AscendiaPassLedger (Season, AccountId, Source, Xp, At) VALUES ($s, $a, $source, $xp, $at);",
                    ("$s", season.Id), ("$a", account), ("$source", source), ("$xp", xp), ("$at", Write(at))) == 0) return null;
            within.Join(season.Id, account, at);
            var (had, before) = within.Standing(season.Id, account);
            long now = Math.Max(0, had + xp);
            int after = Math.Max(before, season.TierAt(now));
            within.Do("UPDATE AscendiaPassAccounts SET Xp = $xp, Tier = $tier WHERE Season = $s AND AccountId = $a;", ("$xp", now), ("$tier", after), ("$s", season.Id), ("$a", account));
            return (before, after);
        }

        /// <summary>Whether the account was not in the season yet.</summary>
        internal static bool Join(this SqliteTransaction within, string season, long account, DateTime at)
            => within.Do("INSERT OR IGNORE INTO AscendiaPassAccounts (Season, AccountId, JoinedAt) VALUES ($s, $a, $at);", ("$s", season), ("$a", account), ("$at", Write(at))) > 0;

        /// <summary>Whether the account had not been told that yet; from now on it has.</summary>
        internal static bool Tell(this SqliteTransaction within, long account, string what)
            => within.Do("INSERT OR IGNORE INTO AscendiaPassTold (AccountId, What) VALUES ($a, $w);", ("$a", account), ("$w", what)) > 0;

        /// <summary>The level of the account's highest character; 1 for one without any.</summary>
        internal static int LevelOf(this SqliteTransaction within, long account)
            => (int)Math.Max(1, within.One<long>("SELECT MAX(Level) FROM Characters WHERE AccountId = $a;", ("$a", account)));
    }
}
