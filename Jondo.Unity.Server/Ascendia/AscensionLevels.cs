using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>What the Ascension levels cost, from content/ascendia/balance.json.</summary>
    /// <param name="MaximumLevel">The last Ascension level; 0 for as many as the game's own table has.</param>
    /// <param name="FirstLevelExperience">What the first one takes; 0 for the game's own table.</param>
    /// <param name="GrowthPercent">How much more each one takes than the one before.</param>
    public sealed record AscensionCurve(int MaximumLevel, long FirstLevelExperience, double GrowthPercent);

    /// <summary>
    /// The levels after the last regular one (<see cref="ServerSettings.AscensionLevels"/>).
    /// </summary>
    /// <remarks>
    /// They are the levels the game counts past 200 anyway: Ascension 5 is stored as level 205 with its
    /// experience, in the columns the character always had, and the client draws it beside the 200. They
    /// give no characteristics. What Ascendia adds is where the experience for them comes from -- only
    /// fights at a difficulty above the first -- and what they cost.
    /// </remarks>
    public static class AscensionLevels
    {
        public static bool Enabled => ServerSettings.Current.AscensionLevels;

        internal static int LastRegular => AscendiaBalance.Current.MaximumRegularLevel;

        /// <summary>The Ascension level inside a character's whole level.</summary>
        public static int Of(int level) => Math.Max(0, level - LastRegular);

        /// <summary>
        /// How much of a gain a character may keep. Without a right to Ascension experience it stops where
        /// the last regular level begins, and nothing earned past there is ever taken away.
        /// </summary>
        public static long Admit(long experience, long gain, bool ascension)
        {
            if (!Enabled || gain <= 0 || !ExperienceTable.IsLoaded) return gain;
            long top = ExperienceTable.LevelFloor(ascension ? ExperienceTable.MaxLevel : LastRegular);
            return Math.Min(gain, Math.Max(0, top - experience));
        }

        /// <summary>Whether a fight gives Ascension experience: it has a difficulty, and not the first.</summary>
        public static bool GivesExperience(FightInstance fight)
            => fight.WorldDifficulty.Length > 0 && WorldDifficulty.Of(fight) != WorldDifficulty.Default;

        /// <summary>Puts the configured curve over the game's table of experience by level.</summary>
        internal static void Shape(IDictionary<int, long> floors, int lastRegular, AscensionCurve curve)
        {
            if (!floors.TryGetValue(lastRegular, out long at)) return;
            int last = floors.Keys.Max();
            if (curve.MaximumLevel > 0)
            {
                foreach (int level in floors.Keys.Where(l => l > lastRegular + curve.MaximumLevel).ToList()) floors.Remove(level);
                last = Math.Min(last, lastRegular + curve.MaximumLevel);
            }
            if (curve.FirstLevelExperience <= 0) return;
            double step = curve.FirstLevelExperience;
            for (int level = lastRegular + 1; level <= last; level++, step *= 1 + curve.GrowthPercent / 100)
            {
                // Past what the number can hold there are no more levels.
                if (step >= long.MaxValue / 2 - at)
                {
                    for (int over = level; over <= last; over++) floors.Remove(over);
                    return;
                }
                floors[level] = at += (long)Math.Round(step);
            }
        }

        /// <summary>How much of its next Ascension level a character has, from 0 to 1; none before they begin, all at the last.</summary>
        internal static double Progress(int level, long experience)
        {
            if (level >= ExperienceTable.MaxLevel) return 1;
            var (gained, needed) = Towards(level, experience);
            return needed <= 0 ? 0 : Math.Clamp(gained / (double)needed, 0, 1);
        }

        /// <summary>The experience had since the Ascension level began, and what it takes in all: none before the first or at the last.</summary>
        internal static (long Gained, long Needed) Towards(int level, long experience)
        {
            if (level < LastRegular || level >= ExperienceTable.MaxLevel) return (0, 0);
            long from = ExperienceTable.LevelFloor(level);
            return (experience - from, ExperienceTable.NextLevelFloor(level) - from);
        }

        /// <summary>A character's Ascension in words.</summary>
        public static string Describe(int level, long experience)
        {
            if (level < LastRegular) return $"Ascension begins at level {LastRegular}.";
            string now = $"Ascension level {Of(level)}";
            if (level >= ExperienceTable.MaxLevel) return $"{now}, the last one.";
            var (gained, needed) = Towards(level, experience);
            return FormattableString.Invariant($"{now}: {gained:N0} of {needed:N0} experience to the next. ")
                   + $"Fights above {WorldDifficulty.Default.Name} difficulty give it.";
        }
    }
}
