using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>The dungeon of the day: the same for everybody, from midnight to midnight.</summary>
    internal static class FeaturedDungeon
    {
        /// <summary>Today's dungeon, which is chosen the first time anybody asks; null where there is none to choose.</summary>
        internal static int? Of(SqliteTransaction within, PassRun run, DateTime now)
        {
            string day = PassStore.Day(now);
            int set = within.One<int>("SELECT Dungeon FROM AscendiaFeaturedDungeons WHERE Day = $d;", ("$d", day));
            if (set != 0) return set;
            var open = DungeonTravel.All().Where(e => IsOpen(e, now)).ToList();
            if (run.Season.Featured.Dungeons is { Length: > 0 } only) open = [.. open.Where(e => only.Contains(e.Id))];
            var lately = within.Rows("SELECT Dungeon FROM AscendiaFeaturedDungeons WHERE Day < $d ORDER BY Day DESC LIMIT $n;", r => r.GetInt32(0), ("$d", day), ("$n", run.Season.Featured.RestDays));
            var levels = within.Rows("SELECT MAX(c.Level) FROM Characters c JOIN AscendiaPassAccounts a ON a.AccountId = c.AccountId AND a.Season = $s GROUP BY c.AccountId;", r => r.GetInt32(0), ("$s", run.Id));
            if (Choose(open, lately, ReachedBy(levels, run.Season.Featured.Reach), new Random()) is not { } chosen) return null;
            within.Do("INSERT INTO AscendiaFeaturedDungeons (Day, Dungeon) VALUES ($d, $n);", ("$d", day), ("$n", chosen.Id));
            Console.WriteLine($"[Ascendia] The featured dungeon of {day} is {chosen.Name} ({chosen.Id}).");
            return chosen.Id;
        }

        /// <summary>The highest level that share of the accounts has; with no account yet, any.</summary>
        internal static int ReachedBy(IReadOnlyCollection<int> levels, int percent)
            => levels.Count == 0 ? int.MaxValue : levels.OrderByDescending(l => l).ElementAt(Math.Clamp((int)Math.Ceiling(levels.Count * percent / 100.0), 1, levels.Count) - 1);

        /// <summary>One of those made for that level or less that was not chosen lately; the longest rested when they all were, and the easiest when all are too hard.</summary>
        internal static DungeonTravel.Entry? Choose(IReadOnlyList<DungeonTravel.Entry> open, IReadOnlyList<int> lately, int level, Random draw)
        {
            var fit = open.Where(e => e.From <= level && e.Level <= level).ToList();
            if (fit.Count == 0) fit = [.. open.OrderBy(e => e.Level).Take(3)];
            if (fit.Count == 0) return null;
            var rested = fit.Where(e => !lately.Contains(e.Id)).ToList();
            return rested.Count > 0 ? rested[draw.Next(rested.Count)] : fit.MaxBy(e => lately.ToList().IndexOf(e.Id));
        }

        private static bool IsOpen(DungeonTravel.Entry entry, DateTime now)
            => DungeonTravel.Current.Seasons.FirstOrDefault(s => s.Dungeons.Contains(entry.Id)) is not { } season || SeasonalEvents.IsOn(season.Event, now);

        /// <summary>An administrator's choice for today. Whoever has already had today's Pass XP does not get it again.</summary>
        internal static DungeonTravel.Entry Force(int dungeon, DateTime now)
        {
            var entry = DungeonTravel.All().FirstOrDefault(e => e.Id == dungeon) ?? throw new InvalidDataException($"The dungeon window has no dungeon {dungeon}.");
            PassStore.Within(t => t.Do("INSERT INTO AscendiaFeaturedDungeons (Day, Dungeon, Forced) VALUES ($d, $n, 1) ON CONFLICT (Day) DO UPDATE SET Dungeon = excluded.Dungeon, Forced = 1;",
                ("$d", PassStore.Day(now)), ("$n", dungeon)));
            return entry;
        }
    }
}
