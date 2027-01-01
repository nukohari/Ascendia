using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The Challenge Center, JondoFix's window of the pass, the challenges and the featured dungeon (AscendiaChallenges.cs): all it
    /// shows, words and figures alike, comes from here, and the season's definition is the only place they are written. It is
    /// read in one transaction, so nothing in the answer may be left to be read later.
    /// </summary>
    internal static class PassWindow
    {
        internal const string Locked = "locked", Open = "open", Claimed = "claimed", NeedsPremium = "premium", Nothing = "none";

        /// <summary>{ do, season, tier, track }: what the player asks, and then the window.</summary>
        internal static async Task<object> AnswerAsync(GameSession me, string what, string season, int tier, string track)
        {
            PassNotices.Look(me);
            string said = "";
            bool gone = false;
            switch (what)
            {
                case "claim": said = await PassRewards.ClaimAsync(me, season, tier, track); break;
                case "claimall": said = await PassRewards.ClaimAllAsync(me, season); break;
                case "travel":
                    var now = PassSeasons.Now;
                    if (PassSeasons.Current is { } on && PassStore.Within(t => FeaturedDungeon.Of(t, on, now)) is { } dungeon) (said, gone) = await DungeonTravel.GoAsync(me, dungeon);
                    break;
            }
            return Of(me, said, gone);
        }

        internal static object Of(GameSession me, string said = "", bool gone = false)
        {
            long account = me.AccountId;
            var now = PassSeasons.Now;
            var current = PassSeasons.Current;
            return PassStore.Within<object>(t =>
            {
                var waiting = PassRewards.WaitingIn(t, account);
                // Between two seasons the last one the account was in is still there to be claimed from.
                var run = current ?? t.Rows("SELECT Season FROM AscendiaPassAccounts a JOIN AscendiaSeasons s ON s.Id = a.Season WHERE a.AccountId = $a AND s.State = 'completed' ORDER BY s.EndsAt DESC LIMIT 1;",
                    r => r.GetString(0), ("$a", account)).Select(id => PassSeasons.Find(t, id)).FirstOrDefault();
                var earlier = waiting.Where(w => w.Run.Id != run?.Id).Select(w => new { id = w.Run.Id, name = w.Run.Season.Name, count = w.Count }).ToList();
                var boosts = Boosts(me);
                int revision = PassNotices.RevisionOf(account);
                if (run == null) return new { said, gone, revision, on = false, earlier, boosts };

                var season = run.Season;
                var (xp, tier) = t.Standing(run.Id, account);
                int reached = Math.Min(tier, season.Tiers.Count);
                long into = reached >= season.Tiers.Count ? 0 : Math.Max(0, xp - season.XpTo(reached));
                bool premium = t.HasPremium(run.Id, account);
                var claimed = t.Claimed(run.Id, account);
                return new
                {
                    said,
                    gone,
                    revision,
                    on = current != null,
                    season = new
                    {
                        id = run.Id, name = season.Name, tagline = season.Tagline, artwork = season.Artwork, accent = season.Accent, endsIn = current == null ? 0 : Left(run.EndsAt, now),
                        part = run is { StartsAt: { } from, EndsAt: { } to } ? Math.Round(Math.Clamp((now - from) / (to - from), 0, 1), 4) : 0,
                    },
                    xp,
                    tier = reached,
                    into,
                    need = reached >= season.Tiers.Count ? 0 : season.XpOf(reached + 1),
                    total = season.XpTo(season.Tiers.Count),
                    premium,
                    waiting = waiting.Where(w => w.Run.Id == run.Id).Sum(w => w.Count),
                    tiers = season.Tiers.Select(each => new
                    {
                        tier = each.Tier, xp = season.XpOf(each.Tier), milestone = season.Milestones.Contains(each.Tier),
                        free = Shown(season, each.Tier, PassStore.Free), freeState = StateOf(season, each.Tier, PassStore.Free, reached, premium, claimed),
                        premium = Shown(season, each.Tier, PassStore.Premium), premiumState = StateOf(season, each.Tier, PassStore.Premium, reached, premium, claimed),
                    }).ToList(),
                    daily = current == null ? null : new
                    {
                        resetIn = Left(now.Date.AddDays(1), now), xp = season.Daily.Xp, bonus = season.Daily.Bonus, tasks = Tasks(t, run, account, PassBoard.Daily, PassStore.Day(now)),
                    },
                    weekly = current == null ? null : new
                    {
                        // The week after the last one never comes.
                        resetIn = run.WeekAt(now) < run.Weeks ? Left(run.WeekStart(run.WeekAt(now) + 1), now) : 0, xp = season.Weekly.Xp, bonus = season.Weekly.Bonus, last = run.Weeks,
                        weeks = Enumerable.Range(1, run.WeekAt(now)).Reverse().Select(w => new { week = w, tasks = Tasks(t, run, account, PassBoard.Weekly, w.ToString()) }).ToList(),
                    },
                    featured = current == null ? null : Featured(t, me, run, now),
                    earlier,
                    boosts,
                };
            });
        }

        /// <summary>What JondoFix's look at the buttons says of the pass: whether there is one, what waits, and the news to show.</summary>
        internal static object? Hud(GameSession me)
        {
            if (!PassSeasons.Figures.Enabled) return null;
            try
            {
                PassNotices.Look(me);
                return new
                {
                    on = PassSeasons.Current != null, waiting = PassNotices.WaitingFor(me.AccountId), revision = PassNotices.RevisionOf(me.AccountId),
                    news = PassNotices.TakeFrom(me).Select(n => new { kind = n.Kind, title = n.Title, text = n.Text }), boosts = Boosts(me),
                };
            }
            catch (Exception ex)
            {
                // The other buttons do not depend on the pass.
                Program.LogDebug($"[Ascendia] The pass of account {me.AccountId} could not be looked at: {ex.Message}");
                return null;
            }
        }

        private static object Boosts(GameSession me) => AscendiaBoosts.On(me.CharacterId).Select(b => new { kind = b.Kind, name = AscendiaBoosts.NameOf(b.Kind), left = b.Left }).ToList();

        private static long Left(DateTime? until, DateTime now) => until is { } at ? Math.Max(0, (long)Math.Ceiling((at - now).TotalSeconds)) : 0;

        private static IEnumerable<object> Shown(PassSeason season, int tier, string track)
            => season.RewardsOf(tier, track).Select(r => new { type = r.Type, id = r.Id, count = r.Count, name = r.Type == "kamas" ? PassRewards.Say(r) : r.Name, note = r.Note, bound = r.Bound });

        internal static string StateOf(PassSeason season, int tier, string track, int reached, bool premium, HashSet<(int, string)> claimed)
            => season.RewardsOf(tier, track).Count == 0 ? Nothing : claimed.Contains((tier, track)) ? Claimed
             : track == PassStore.Premium && !premium ? NeedsPremium : tier <= reached ? Open : Locked;

        private static List<object> Tasks(Microsoft.Data.Sqlite.SqliteTransaction within, PassRun run, long account, string kind, string period)
            => [.. within.Rows(PassBoard.TaskColumns + "WHERE Season = $s AND AccountId = $a AND Kind = $k AND Period = $p ORDER BY Slot;", PassBoard.ReadTask,
                    ("$s", run.Id), ("$a", account), ("$k", kind), ("$p", period))
                .Select(task => new { type = task.Challenge.Type, text = task.Challenge.Text, progress = task.Progress, goal = task.Goal, done = task.Done })];

        private static object? Featured(Microsoft.Data.Sqlite.SqliteTransaction within, GameSession me, PassRun run, DateTime now)
        {
            if (run.Season.Featured.Xp == 0 || FeaturedDungeon.Of(within, run, now) is not { } id || DungeonTravel.All().FirstOrDefault(e => e.Id == id) is not { } entry) return null;
            using var scope = SessionContext.Push(me);
            var (door, open) = DungeonTravel.DoorFor(me, entry);
            return new
            {
                id, name = entry.Name, level = entry.Level, from = entry.From, area = entry.Area, x = entry.X, y = entry.Y, bosses = string.Join(", ", entry.Bosses), portrait = entry.Portrait, door, open,
                stars = Math.Clamp(DungeonManager.Get(id)!.Difficulty, 0, 5), keeper = DungeonTravel.KeeperOfEntry(entry), xp = run.Season.Featured.Xp, resetIn = Left(now.Date.AddDays(1), now),
                difficulty = WorldDifficulty.For(me.CharacterId).Name,
                done = within.One<long>("SELECT 1 FROM AscendiaPassLedger WHERE Season = $s AND AccountId = $a AND Source = $f;", ("$s", run.Id), ("$a", me.AccountId), ("$f", $"featured:{PassStore.Day(now)}")) == 1,
            };
        }
    }
}
