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

        /// <summary>
        /// The highest regular level any other character of the same account and server ever reached, deleted
        /// ones included (Ascendia.AscendiaStore); 0 without one.
        /// </summary>
        internal static int HighestOther(long characterId)
        {
            if (characterId == 0) return 0;
            try
            {
                return Math.Min(Ascendia.AscendiaStore.HighestOther(characterId),
                                Ascendia.AscendiaBalance.Current.MaximumRegularLevel);
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"[Experience] Could not read the account's other characters: {ex.Message}");
                return 0;
            }
        }
    }
}
