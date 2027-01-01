using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>One thing an account did that a challenge can count, already judged by the server.</summary>
    /// <param name="Dungeon">The dungeon window's number of the dungeon whose boss fell in it; 0 for none.</param>
    /// <param name="Fell">Whether a character of the account fell or left; <paramref name="FellInRun"/>, whether one did anywhere in the dungeon's run.</param>
    /// <param name="Difficulty">The place of the world difficulty it was fought at, from 0.</param>
    /// <param name="Players">How many accounts were on its side.</param>
    internal sealed record PassDeed(string Kind, bool Won = true, int Count = 1, int Monsters = 0, int Bosses = 0, int Ascended = 0, int Dungeon = 0, int Area = -1,
        bool Fell = false, bool FellInRun = false, int Difficulty = 0, int Rounds = 0, int Players = 1, bool Bonus = false)
    {
        internal const string Fight = "fight", Pvp = "pvp", Craft = "craft", Daily = "daily";
    }

    /// <summary>A challenge an account has been given, and how far it is.</summary>
    internal sealed record PassTask(string Kind, string Period, int Slot, PassChallenge Challenge, int Goal, int Progress, string Seen, bool Done);

    /// <summary>
    /// The daily and weekly challenges of every account: which ones it is given, and what it has done of them.
    /// </summary>
    /// <remarks>
    /// An account's challenges of a day are drawn when it is first seen that day, and those of every week of the season up to
    /// the present one, so that nobody who comes late misses any. They are written down with their words and figures settled:
    /// a pool that changes touches the next ones only. What is done counts for every open challenge it fits, those of earlier
    /// weeks too.
    /// </remarks>
    internal static class PassBoard
    {
        internal const string Daily = "daily", Weekly = "weekly";

        // ─── What is given ──────────────────────────────────────────────────────────────

        /// <summary>Gives the account what it has not been given yet. The news of it: that it joined, or that a week is new.</summary>
        internal static void Prepare(SqliteTransaction within, PassRun run, long account, DateTime now, List<PassNews> news)
        {
            if (within.Join(run.Id, account, now)) news.Add(new("season", $"{run.Season.Name} has begun", "A new season of the Ascension Pass is open."));
            int level = 0;
            int Level() => level > 0 ? level : level = within.LevelOf(account);

            Give(within, run, account, Daily, PassStore.Day(now), run.Season.Daily, Level, [PassStore.Day(now.AddDays(-1))]);
            int week = run.WeekAt(now);
            bool fresh = false;
            for (int w = 1; w <= week; w++) fresh = Give(within, run, account, Weekly, w.ToString(), run.Season.Weekly, Level, [.. Enumerable.Range(1, w - 1).Select(e => e.ToString())]) && w == week || fresh;
            if (fresh && week > 1 && within.Tell(account, $"week:{run.Id}:{week}")) news.Add(new("weekly", "New weekly challenges", $"The challenges of week {week} are here. Earlier weeks stay open."));
            if (run.EndsAt is { } end && (end - now).TotalDays <= PassSeasons.Figures.EndingDays && within.Tell(account, $"ending:{run.Id}:{PassStore.Day(end)}"))
                news.Add(new("season", $"{run.Season.Name} ends soon", $"The season ends on {end.AddSeconds(-1):MMMM d} at midnight.".Replace("  ", " ")));
        }

        /// <summary>Draws the challenges of a day or a week, unless the account has them. True when it did.</summary>
        private static bool Give(SqliteTransaction within, PassRun run, long account, string kind, string period, PassChallenges set, Func<int> level, string[] earlier)
        {
            if (set.Count == 0 || within.One<long>("SELECT 1 FROM AscendiaPassChallenges WHERE Season = $s AND AccountId = $a AND Kind = $k AND Period = $p LIMIT 1;",
                    ("$s", run.Id), ("$a", account), ("$k", kind), ("$p", period)) == 1) return false;
            var had = within.Rows("SELECT json_extract(Challenge, '$.id') FROM AscendiaPassChallenges WHERE Season = $s AND AccountId = $a AND Kind = $k AND Period IN (SELECT value FROM json_each($e));",
                r => r.GetString(0), ("$s", run.Id), ("$a", account), ("$k", kind), ("$e", JsonSerializer.Serialize(earlier)));
            int slot = 0;
            // Everybody has the same draw of a week, each at their own level; a day's is the account's own.
            var draw = new Random(SeedOf($"{run.Id}|{kind}|{period}|{(kind == Daily ? account : 0)}"));
            foreach (var challenge in Draw(set.Pool!, set.Count, level(), had, draw, PvpPossible(account)))
            {
                var settled = Settle(challenge, level(), run.Season, draw);
                within.Do("INSERT INTO AscendiaPassChallenges (Season, AccountId, Kind, Period, Slot, Challenge, Goal) VALUES ($s, $a, $k, $p, $slot, $c, $g);",
                    ("$s", run.Id), ("$a", account), ("$k", kind), ("$p", period), ("$slot", ++slot), ("$c", JsonSerializer.Serialize(settled, PassSeason.Json)), ("$g", settled.Goal));
            }
            return true;
        }

        private static int SeedOf(string text) => BitConverter.ToInt32(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        private static bool PvpPossible(long account)
            => SessionRegistry.InWorld().Select(s => s.AccountId).Append(account).Where(a => a > 0).Distinct().Count() >= PassSeasons.Figures.PvpPlayers;

        /// <summary>
        /// So many challenges of a pool that suit a level, by their weight: not the ones of before, and no two that count the same
        /// thing, for as long as there are others.
        /// </summary>
        internal static List<PassChallenge> Draw(IReadOnlyList<PassChallenge> pool, int count, int level, IReadOnlyCollection<string> before, Random draw, bool pvp)
        {
            var suited = pool.Where(c => c.Weight > 0 && level >= c.FromLevel && level <= c.ToLevel && (pvp || c.Type != "pvp"))
                .Select(c => (Challenge: c, Order: Math.Pow(draw.NextDouble(), 1.0 / c.Weight))).OrderByDescending(c => c.Order).Select(c => c.Challenge).ToList();
            // Too few for the level: whatever the pool has, its easiest first.
            if (suited.Count < count) suited.AddRange(pool.Where(c => c.Type != "pvp" && !suited.Contains(c)).OrderBy(c => c.FromLevel));
            var chosen = new List<PassChallenge>();
            foreach (var fits in new Func<PassChallenge, bool>[] { c => !before.Contains(c.Id) && chosen.All(o => o.Type != c.Type), c => !before.Contains(c.Id), _ => true })
                foreach (var challenge in suited)
                    if (chosen.Count < count && !chosen.Contains(challenge) && fits(challenge)) chosen.Add(challenge);
            return chosen;
        }

        /// <summary>A challenge with its goal, its region and its words as the account gets them.</summary>
        internal static PassChallenge Settle(PassChallenge challenge, int level, PassSeason season, Random draw)
        {
            int goal = challenge.GoalAt(level);
            var region = challenge.Region ? Near(season.Regions!, level, draw) : null;
            string text = challenge.Text.Replace("{goal}", goal.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)).Replace("{region}", region?.Name)
                .Replace("{difficulty}", WorldDifficulty.Find(challenge.Difficulty)?.Name ?? "").Replace("{rounds}", challenge.Rounds.ToString()).Replace("{players}", challenge.Players.ToString());
            return challenge with { Goal = goal, Goals = null, Text = text, Areas = region?.Areas ?? challenge.Areas };
        }

        /// <summary>One of the four regions nearest under a level.</summary>
        private static PassRegion Near(IReadOnlyList<PassRegion> regions, int level, Random draw)
        {
            var open = regions.Where(r => r.FromLevel <= level).OrderByDescending(r => r.FromLevel).Take(4).ToList();
            return open.Count > 0 ? open[draw.Next(open.Count)] : regions.MinBy(r => r.FromLevel)!;
        }

        // ─── What is done ───────────────────────────────────────────────────────────────

        /// <summary>How much of a challenge a deed is; 0 where it does not fit. A dungeon that counted and may not again is in <paramref name="seen"/>.</summary>
        internal static int Counts(PassChallenge challenge, PassDeed deed, string seen)
        {
            if (challenge.Type == "dailies") return deed.Kind == PassDeed.Daily ? deed.Count : 0;
            if (challenge.Type == "crafts") return deed.Kind == PassDeed.Craft ? deed.Count : 0;
            if (challenge.Type == "pvp") return deed.Kind == PassDeed.Pvp ? 1 : 0;
            if (deed.Kind != PassDeed.Fight || !deed.Won) return 0;
            if (challenge.Areas is { Length: > 0 } areas && !areas.Contains(deed.Area)) return 0;
            if (challenge.Difficulty.Length > 0 && deed.Difficulty < RankOf(challenge.Difficulty)) return 0;
            if (challenge.Rounds > 0 && deed.Rounds > challenge.Rounds) return 0;
            if (challenge.Solo && deed.Players > 1 || challenge.Players > deed.Players) return 0;
            if (challenge.Unharmed && (challenge.Type == "dungeons" ? deed.FellInRun : deed.Fell)) return 0;
            if (challenge.Bonus && !deed.Bonus) return 0;
            return challenge.Type switch
            {
                "monsters" => deed.Monsters,
                "bosses" => deed.Bosses,
                "ascended" => deed.Ascended,
                "fights" => 1,
                "dungeons" => deed.Dungeon == 0 || challenge.Different && SeenIn(seen).Contains(deed.Dungeon) ? 0 : 1,
                _ => 0,
            };
        }

        internal static IEnumerable<int> SeenIn(string seen) => seen.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse);

        /// <summary>A world difficulty's place, from the weakest; past them all for one that is gone, which nothing reaches.</summary>
        internal static int RankOf(string difficulty)
            => AscendiaBalance.Current.Difficulties.TakeWhile(d => !d.Id.Equals(difficulty, StringComparison.OrdinalIgnoreCase)).Count() is var at
                && at < AscendiaBalance.Current.Difficulties.Count ? at : int.MaxValue;

        internal static PassTask ReadTask(SqliteDataReader r)
            => new(r.GetString(0), r.GetString(1), r.GetInt32(2), JsonSerializer.Deserialize<PassChallenge>(r.GetString(3), PassSeason.Json)!, r.GetInt32(4), r.GetInt32(5), r.GetString(6), !r.IsDBNull(7));

        internal const string TaskColumns = "SELECT Kind, Period, Slot, Challenge, Goal, Progress, Seen, CompletedAt FROM AscendiaPassChallenges ";

        /// <summary>
        /// Counts what an account did for its open challenges and the featured dungeon, and pays what that completes, all in one
        /// transaction. The news are told after it.
        /// </summary>
        internal static void Record(long account, PassDeed deed)
        {
            if (account <= 0 || PassSeasons.Current is not { } run) return;
            var now = PassSeasons.Now;
            var news = PassStore.Within(t =>
            {
                var told = new List<PassNews>();
                // It can have ended between the look and the transaction: an ended season gives nothing more.
                if (t.One<long>("SELECT 1 FROM AscendiaSeasons WHERE Id = $s AND State = 'active' AND EndsAt > $now;", ("$s", run.Id), ("$now", PassStore.Write(now))) != 1) return told;
                Prepare(t, run, account, now, told);
                int before = t.Standing(run.Id, account).Tier;
                Count(t, run, account, deed, now, told);
                if (deed is { Kind: PassDeed.Fight, Won: true, Dungeon: > 0 } && FeaturedDungeon.Of(t, run, now) is { } featured && featured == deed.Dungeon && run.Season.Featured.Xp > 0
                    && t.Award(run.Season, account, $"featured:{PassStore.Day(now)}", run.Season.Featured.Xp, now) != null)
                    told.Add(new("featured", "Featured dungeon completed", $"{DungeonTravel.NameOf(DungeonManager.Get(featured)!)}: +{run.Season.Featured.Xp:N0} Pass XP"));
                AddTiers(t, run.Season, account, before, told);
                return told;
            });
            PassNotices.Tell(account, news);
        }

        /// <summary>The news of the tiers reached since.</summary>
        internal static void AddTiers(SqliteTransaction within, PassSeason season, long account, int before, List<PassNews> told)
        {
            int after = within.Standing(season.Id, account).Tier;
            if (after <= before) return;
            bool premium = within.HasPremium(season.Id, account);
            bool gives = Enumerable.Range(before + 1, after - before).Any(t => season.RewardsOf(t, PassStore.Free).Count > 0 || premium && season.RewardsOf(t, PassStore.Premium).Count > 0);
            told.Add(new("tier", $"Ascension Pass tier {after}", gives ? "New rewards are waiting for you." : "You have reached a new tier."));
        }

        private static void Count(SqliteTransaction within, PassRun run, long account, PassDeed deed, DateTime now, List<PassNews> told)
        {
            var open = within.Rows(TaskColumns + "WHERE Season = $s AND AccountId = $a AND CompletedAt IS NULL AND (Kind = 'weekly' AND CAST(Period AS INTEGER) <= $week OR Kind = 'daily' AND Period = $day) " +
                "ORDER BY Kind, CAST(Period AS INTEGER), Slot;", ReadTask, ("$s", run.Id), ("$a", account), ("$day", PassStore.Day(now)), ("$week", run.WeekAt(now)));
            int dailies = 0;
            foreach (var task in open)
            {
                int more = Counts(task.Challenge, deed, task.Seen);
                if (more <= 0) continue;
                int progress = (int)Math.Min(task.Goal, (long)task.Progress + more);
                bool done = progress >= task.Goal;
                string seen = task.Challenge.Different ? task.Seen + (task.Seen.Length > 0 ? "," : "") + deed.Dungeon : task.Seen;
                within.Do("UPDATE AscendiaPassChallenges SET Progress = $n, Seen = $seen, CompletedAt = $done WHERE Season = $s AND AccountId = $a AND Kind = $k AND Period = $p AND Slot = $slot;",
                    ("$n", progress), ("$seen", seen), ("$done", done ? PassStore.Write(now) : null), ("$s", run.Id), ("$a", account), ("$k", task.Kind), ("$p", task.Period), ("$slot", task.Slot));
                if (!done) continue;

                bool daily = task.Kind == Daily;
                var set = daily ? run.Season.Daily : run.Season.Weekly;
                within.Award(run.Season, account, $"{task.Kind}:{task.Period}:{task.Slot}", set.Xp, now);
                told.Add(new(task.Kind, daily ? "Daily challenge completed" : "Weekly challenge completed", $"{task.Challenge.Text}: +{set.Xp:N0} Pass XP"));
                if (daily) dailies++;
                if (within.One<long>("SELECT COUNT(*) FROM AscendiaPassChallenges WHERE Season = $s AND AccountId = $a AND Kind = $k AND Period = $p AND CompletedAt IS NULL;",
                        ("$s", run.Id), ("$a", account), ("$k", task.Kind), ("$p", task.Period)) > 0 || set.Bonus == 0) continue;
                within.Award(run.Season, account, $"{task.Kind}:{task.Period}:all", set.Bonus, now);
                told.Add(new(task.Kind, daily ? "All daily challenges completed" : $"All challenges of week {task.Period} completed", $"+{set.Bonus:N0} Pass XP more"));
            }
            if (dailies > 0) Count(within, run, account, new PassDeed(PassDeed.Daily, Count: dailies), now, told);
        }
    }
}
