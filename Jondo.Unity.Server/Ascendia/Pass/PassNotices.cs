using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>Something of the pass a player is told.</summary>
    /// <param name="Kind">"daily", "weekly", "featured", "tier", "reward" or "season": which picture it has.</param>
    internal sealed record PassNews(string Kind, string Title, string Text);

    /// <summary>
    /// How the players hear of the pass: in the corner of JondoFix's screen, with its next look at the buttons, or in the chat of a
    /// client without that window.
    /// </summary>
    internal static class PassNotices
    {
        /// <summary>What a screen keeps waiting: older ones are in the window anyway.</summary>
        private const int MostWaiting = 12;

        private static readonly ConcurrentDictionary<long, int> Revisions = new();
        private static readonly ConcurrentDictionary<long, int> Waiting = new();
        private static int _all;

        /// <summary>Goes up with everything that changes what an account's window shows, so that an open one knows to ask again.</summary>
        internal static int RevisionOf(long account) => Revisions.GetValueOrDefault(account) + _all;

        internal static void Changed(long account)
        {
            Waiting.TryRemove(account, out _);
            Revisions.AddOrUpdate(account, 1, (_, n) => n + 1);
        }

        internal static void EverybodyChanged()
        {
            Waiting.Clear();
            System.Threading.Interlocked.Increment(ref _all);
        }

        /// <summary>How many rewards an account can claim, of every season.</summary>
        internal static int WaitingFor(long account) => Waiting.GetOrAdd(account, static a => PassRewards.CountWaiting(a));

        /// <summary>Tells the account's players, and has its window look again.</summary>
        internal static void Tell(long account, IReadOnlyCollection<PassNews> news)
        {
            Changed(account);
            if (news.Count == 0) return;
            foreach (var session in SessionRegistry.InWorld().Where(s => s.AccountId == account)) Tell(session, news);
        }

        internal static void Tell(GameSession session, IReadOnlyCollection<PassNews> news)
        {
            foreach (var one in news)
                if (session.State.HasPassWindow)
                {
                    session.State.PassNews.Enqueue(one);
                    while (session.State.PassNews.Count > MostWaiting) session.State.PassNews.TryDequeue(out _);
                }
                else _ = SayAsync(session, $"{one.Title}. {one.Text}");
        }

        private static async System.Threading.Tasks.Task SayAsync(GameSession session, string text)
        {
            try { await session.SendAsync(InfoMessages.Notice(text)); }
            catch (Exception ex) { Program.LogDebug($"[Ascendia] Could not tell {session.CharacterId}: {ex.Message}"); }
        }

        internal static List<PassNews> TakeFrom(GameSession session)
        {
            var taken = new List<PassNews>();
            while (session.State.PassNews.TryDequeue(out var one)) taken.Add(one);
            return taken;
        }

        /// <summary>
        /// Looks at the pass for a player who is there, when the day or the season is not the one of the last look: gives its
        /// challenges and tells what is new.
        /// </summary>
        internal static void Look(GameSession session)
        {
            var run = PassSeasons.Current;
            var now = PassSeasons.Now;
            string seen = $"{run?.Id}|{run?.Revision}|{PassStore.Day(now)}";
            if (session.State.PassSeen == seen || session.AccountId <= 0) return;
            session.State.PassSeen = seen;
            long account = session.AccountId;
            var news = PassStore.Within(t =>
            {
                var told = new List<PassNews>();
                foreach (var (id, name) in t.Rows("SELECT s.Id, json_extract(s.Definition, '$.name') FROM AscendiaSeasons s JOIN AscendiaPassAccounts a ON a.Season = s.Id " +
                             "WHERE s.State = 'completed' AND a.AccountId = $a ORDER BY s.EndsAt;", r => (r.GetString(0), r.GetString(1)), ("$a", account)))
                    if (t.Tell(account, $"ended:{id}"))
                        told.Add(new("season", $"{name} has ended", PassRewards.Waiting(t, PassSeasons.Find(t, id)!, account).Count > 0
                            ? "Rewards you earned and did not claim are kept for you." : "Thank you for climbing with us."));
                if (run != null) PassBoard.Prepare(t, run, account, now, told);
                return told;
            });
            Changed(account);
            int waiting = WaitingFor(account);
            if (waiting > 0) news.Add(new("reward", waiting == 1 ? "1 reward to claim" : $"{waiting} rewards to claim", "They are in the Challenge Center."));
            Tell(session, news);
        }
    }
}
