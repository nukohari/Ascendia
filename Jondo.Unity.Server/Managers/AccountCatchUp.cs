using System;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The server's experience bonus for one character: the ordinary one, or the higher one the operator
    /// gives a character while another of the same account is above its level
    /// (<see cref="ServerSettings.AlternateExperienceBonusPercent"/>).
    /// </summary>
    /// <remarks>
    /// The two are not added: the higher takes the ordinary one's place, and it ends at the level of the
    /// account's highest other character. Judged when the experience is paid, so the fight that reaches
    /// that level is paid whole at the higher rate.
    /// </remarks>
    public static class AccountCatchUp
    {
        /// <summary>The server's experience bonus this character earns with now, in percent.</summary>
        public static int ExperienceBonusPercent(SessionState state)
        {
            var settings = ServerSettings.Current;
            // The database is only asked where the setting makes a difference.
            return settings.AlternateExperienceBonusPercent <= settings.ExperienceBonusPercent
                ? settings.ExperienceBonusPercent
                : BonusFor(settings, state.CharacterLevel, HighestOther(state.CharacterId));
        }

        internal static int BonusFor(ServerSettings settings, int level, int highestOther)
            => level < highestOther
                ? Math.Max(settings.ExperienceBonusPercent, settings.AlternateExperienceBonusPercent)
                : settings.ExperienceBonusPercent;

        /// <summary>The level of the highest other character of the same account and server; 0 without one.</summary>
        internal static int HighestOther(long characterId)
        {
            if (characterId == 0) return 0;
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT COALESCE(MAX(other.Level), 0) FROM Characters me " +
                                      "JOIN Characters other ON other.AccountId = me.AccountId AND other.Id <> me.Id " +
                                      "AND COALESCE(other.ServerId, $server) = COALESCE(me.ServerId, $server) WHERE me.Id = $id;";
                command.Parameters.AddWithValue("$id", characterId);
                command.Parameters.AddWithValue("$server", DatabaseManager.DefaultServerId);
                return Convert.ToInt32(command.ExecuteScalar());
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"[Experience] Could not read the account's other characters: {ex.Message}");
                return 0;
            }
        }
    }
}
