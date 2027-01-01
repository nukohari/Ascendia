using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>A season as the database has it.</summary>
    internal sealed record PassRun(PassSeason Season, string State, DateTime? StartsAt, DateTime? EndsAt, int Revision)
    {
        internal string Id => Season.Id;

        /// <summary>The week of the season a moment is in: the first goes from its start to the next Monday at midnight.</summary>
        internal int WeekAt(DateTime at) => StartsAt is not { } from ? 1 : Math.Max(1, 1 + (MondayOf(at) - MondayOf(from)).Days / 7);

        internal DateTime WeekStart(int week) => StartsAt is { } from ? week <= 1 ? from : MondayOf(from).AddDays(7 * (week - 1)) : default;

        /// <summary>How many weeks it has from its start to its end.</summary>
        internal int Weeks => EndsAt is { } to ? WeekAt(to.AddSeconds(-1)) : 1;

        internal static DateTime MondayOf(DateTime at) => at.Date.AddDays(-(((int)at.DayOfWeek + 6) % 7));
    }

    /// <summary>
    /// The seasons of the Ascension Pass: which one is on, and how one begins, changes and ends. One is on at a time.
    /// </summary>
    /// <remarks>
    /// A season is made from its file and from then on is the one of the database, so a file changed or lost takes nothing from
    /// anybody. One that ends keeps all it had: its rewards that were earned and not claimed can be claimed for as long as the
    /// server lives (<see cref="PassRewards"/>).
    /// </remarks>
    internal static class PassSeasons
    {
        internal const string Draft = "draft", Scheduled = "scheduled", Active = "active", Completed = "completed";
        internal const string SettingsFile = "ascendia/pass.json";

        /// <param name="FirstSeason">The season that begins by itself on a server that never had one; empty for none.</param>
        /// <param name="EndingDays">From how many days before its end the players are told that a season is ending.</param>
        /// <param name="PvpPlayers">How many accounts have to be connected for a challenge against other players to be given.</param>
        internal sealed record Settings(bool Enabled = true, string FirstSeason = "", int EndingDays = 3, int PvpPlayers = 4);

        private static readonly Lazy<Settings> FromFile = new(() =>
        {
            string path = Paths.ContentFile(SettingsFile);
            return File.Exists(path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })! : new Settings(false);
        });

        private static Settings? _forTests;
        internal static Settings Figures => _forTests ?? FromFile.Value;
        internal static void UseForTests(Settings? settings, Func<DateTime>? clock = null)
        {
            _forTests = settings;
            _clock = clock ?? (static () => DateTime.Now);
            _shift = TimeSpan.Zero;
            Forget();
        }

        private static Func<DateTime> _clock = static () => DateTime.Now;
        private static TimeSpan _shift;
        private static readonly object Gate = new();
        private static (PassRun? Run, bool Known) _active;
        private static Timer? _timer;

        /// <summary>The server's time, as the pass takes it: an administrator can push it on to try the resets (<see cref="Shift"/>).</summary>
        internal static DateTime Now => _clock() + _shift;
        internal static TimeSpan Shifted => _shift;

        /// <summary>Pushes the pass's own clock, until the server is restarted. Nothing else of the server moves.</summary>
        internal static void Shift(TimeSpan by) { _shift = by; Forget(); }

        internal static void Forget()
        {
            lock (Gate) _active = default;
            PassRewards.ForgetReserved();
            PassNotices.EverybodyChanged();
        }

        // ─── At the server's start ──────────────────────────────────────────────────────

        public static void Initialize()
        {
            if (!Figures.Enabled) return;
            try
            {
                if (Figures.FirstSeason.Length > 0 && List().Count == 0)
                {
                    Create(Figures.FirstSeason);
                    Begin(Figures.FirstSeason, Now);
                    Console.WriteLine($"[Ascendia] The first season of the Ascension Pass begins: {Figures.FirstSeason}.");
                }
                Turn();
            }
            // The server goes on without its pass rather than not at all.
            catch (Exception ex) { Console.WriteLine($"[Ascendia] The Ascension Pass could not begin: {ex.Message}"); }
            _timer ??= new Timer(_ =>
            {
                try { Turn(); }
                catch (Exception ex) { Console.WriteLine($"[Ascendia] The seasons could not be looked at: {ex.Message}"); }
            }, null, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20));
        }

        // ─── What there is ──────────────────────────────────────────────────────────────

        private const string Columns = "SELECT Definition, State, StartsAt, EndsAt, Revision FROM AscendiaSeasons ";

        private static PassRun ReadRun(SqliteDataReader r)
            => new(PassSeason.Parse(r.GetString(0), check: false), r.GetString(1), r.IsDBNull(2) ? null : PassStore.Read(r.GetString(2)), r.IsDBNull(3) ? null : PassStore.Read(r.GetString(3)), r.GetInt32(4));

        internal static List<PassRun> List() => PassStore.Within(t => t.Rows(Columns + "ORDER BY COALESCE(StartsAt, '9999'), CreatedAt;", ReadRun));

        internal static PassRun? Find(SqliteTransaction within, string id) => within.Rows(Columns + "WHERE Id = $id;", ReadRun, ("$id", id)).FirstOrDefault();

        /// <summary>The season that is on now; null without one.</summary>
        internal static PassRun? Current
        {
            get
            {
                if (!Figures.Enabled) return null;
                lock (Gate) if (_active.Known && (_active.Run == null || _active.Run.EndsAt > Now)) return _active.Run;
                return Turn();
            }
        }

        /// <summary>Ends the season whose time is over and begins the one whose time has come. The one that is on after that.</summary>
        internal static PassRun? Turn()
        {
            if (!Figures.Enabled) return null;
            var now = Now;
            var (run, ended, begun) = PassStore.Within(t =>
            {
                string at = PassStore.Write(now);
                var over = t.Rows(Columns + "WHERE State = 'active' AND EndsAt <= $at;", ReadRun, ("$at", at)).FirstOrDefault();
                if (over != null) Close(t, over.Id, now);
                var on = t.Rows(Columns + "WHERE State = 'active';", ReadRun).FirstOrDefault();
                if (on != null) return (on, over, false);
                // One whose whole time went by while the server was off never was.
                t.Do("UPDATE AscendiaSeasons SET State = 'completed', EndedAt = EndsAt WHERE State = 'scheduled' AND EndsAt <= $at;", ("$at", at));
                var due = t.Rows(Columns + "WHERE State = 'scheduled' AND StartsAt <= $at ORDER BY StartsAt LIMIT 1;", ReadRun, ("$at", at)).FirstOrDefault();
                if (due == null) return ((PassRun?)null, over, false);
                t.Do("UPDATE AscendiaSeasons SET State = 'active' WHERE Id = $id;", ("$id", due.Id));
                return (due with { State = Active }, over, true);
            });
            lock (Gate) _active = (run, true);
            if (ended != null || begun)
            {
                PassRewards.ForgetReserved();
                PassNotices.EverybodyChanged();
            }
            if (ended != null) Console.WriteLine($"[Ascendia] The season {ended.Season.Name} ({ended.Id}) has ended. What was earned in it can still be claimed.");
            if (begun) Console.WriteLine($"[Ascendia] The season {run!.Season.Name} ({run.Id}) has begun, until {PassStore.Write(run.EndsAt!.Value)}.");
            return run;
        }

        private static void Close(SqliteTransaction within, string id, DateTime at)
            => within.Do("UPDATE AscendiaSeasons SET State = 'completed', EndedAt = $at WHERE Id = $id AND State = 'active';", ("$at", PassStore.Write(at)), ("$id", id));

        // ─── What an administrator does ─────────────────────────────────────────────────

        /// <summary>Makes a season out of a file, or out of another season under a new id. Throws with the reason when it cannot.</summary>
        internal static PassRun Create(string id, string? from = null, string? name = null)
        {
            if (!PassSeason.IsId(id)) throw new InvalidDataException("A season's id is made of small letters, digits and hyphens.");
            string source = from ?? id;
            var copied = PassStore.Within(t => Find(t, source))?.Season;
            if (from == null && copied != null) throw new InvalidDataException($"There is already a season {id}.");
            var season = PassSeason.Complete((copied ?? PassSeason.FromFile(source)) with { Id = id });
            if (name is { Length: > 0 }) season = season with { Name = name };
            season.Check();
            return PassStore.Within(t =>
            {
                if (Find(t, id) != null) throw new InvalidDataException($"There is already a season {id}.");
                t.Do("INSERT INTO AscendiaSeasons (Id, Definition, CreatedAt) VALUES ($id, $d, $at);", ("$id", id), ("$d", season.Write()), ("$at", PassStore.Write(Now)));
                return Find(t, id)!;
            });
        }

        /// <summary>Begins a season now, or at a later moment. It ends at midnight, after its days.</summary>
        internal static PassRun Begin(string id, DateTime at, int? days = null)
        {
            var now = Now;
            var run = PassStore.Within(t =>
            {
                var it = Find(t, id) ?? throw new InvalidDataException($"There is no season {id}.");
                if (it.State == Completed) throw new InvalidDataException($"{id} is over. Make a new season from it: .season create <new id> {id}");
                if (it.State == Active) throw new InvalidDataException($"{id} is already on.");
                int length = days ?? it.Season.Days;
                if (length is < 1 or > 400) throw new InvalidDataException("A season has from 1 to 400 days.");
                bool later = at > now;
                if (!later && t.One<string>("SELECT Id FROM AscendiaSeasons WHERE State = 'active';") is { } on) throw new InvalidDataException($"{on} is on. End it first: .season end");
                t.Do("UPDATE AscendiaSeasons SET State = $state, StartsAt = $from, EndsAt = $to WHERE Id = $id;",
                    ("$state", later ? Scheduled : Active), ("$from", PassStore.Write(at)), ("$to", PassStore.Write(at.Date.AddDays(length))), ("$id", id));
                return Find(t, id)!;
            });
            Forget();
            return run;
        }

        /// <summary>Ends the season that is on, before its time.</summary>
        internal static PassRun End()
        {
            var run = PassStore.Within(t =>
            {
                var it = t.Rows(Columns + "WHERE State = 'active';", ReadRun).FirstOrDefault() ?? throw new InvalidDataException("No season is on.");
                Close(t, it.Id, Now);
                return it;
            });
            Forget();
            Turn();
            return run;
        }

        /// <summary>Another end for a season that is on or to come.</summary>
        internal static PassRun EndsOn(string id, DateTime at)
        {
            var run = PassStore.Within(t =>
            {
                var it = Find(t, id) ?? throw new InvalidDataException($"There is no season {id}.");
                if (it.State is not (Active or Scheduled)) throw new InvalidDataException($"{id} is not on nor to come.");
                if (at <= Now || at <= it.StartsAt) throw new InvalidDataException("It has to end later than now and than its start.");
                t.Do("UPDATE AscendiaSeasons SET EndsAt = $to WHERE Id = $id;", ("$to", PassStore.Write(at)), ("$id", id));
                return Find(t, id)!;
            });
            Forget();
            return run;
        }

        /// <summary>Changes a season's definition. What was already earned, given and claimed stays as it was.</summary>
        internal static PassRun Change(string id, Func<PassSeason, PassSeason> how)
        {
            // The rewards are looked up in the same database, so the new definition is checked before it is written.
            var before = PassStore.Within(t => Find(t, id)) ?? throw new InvalidDataException($"There is no season {id}.");
            var changed = PassSeason.Complete(how(before.Season) with { Id = id });
            var run = PassStore.Within(t =>
            {
                var it = Find(t, id)!;
                if (it.State == Completed) throw new InvalidDataException($"{id} is over: it is kept as it was.");
                if (it.Revision != before.Revision) throw new InvalidDataException("Somebody else has just changed it. Try again.");
                int reached = (int)t.One<long>("SELECT MAX(Tier) FROM AscendiaPassAccounts WHERE Season = $id;", ("$id", id));
                if (changed.Tiers.Count < reached) throw new InvalidDataException($"Somebody has already reached tier {reached}: it cannot have fewer.");
                t.Do("UPDATE AscendiaSeasons SET Definition = $d, Revision = Revision + 1 WHERE Id = $id;", ("$d", changed.Write()), ("$id", id));
                // A tier can take less than it did: who has the experience for it has the tier.
                foreach (var (account, xp, tier) in t.Rows("SELECT AccountId, Xp, Tier FROM AscendiaPassAccounts WHERE Season = $id;", r => (r.GetInt64(0), r.GetInt64(1), r.GetInt32(2)), ("$id", id)))
                    if (changed.TierAt(xp) > tier) t.Do("UPDATE AscendiaPassAccounts SET Tier = $t WHERE Season = $id AND AccountId = $a;", ("$t", changed.TierAt(xp)), ("$id", id), ("$a", account));
                return Find(t, id)!;
            });
            Forget();
            return run;
        }

        // ─── What counts while it is tried out ──────────────────────────────────────────

        private const string TestingKey = "PassTesting";
        private static bool? _testing;

        /// <summary>Whether what an administrator's powers won counts as well. Off but on a test server.</summary>
        internal static bool Testing
        {
            get => _testing ??= PassStore.Within(t => t.One<long>("SELECT Value FROM AscendiaWorld WHERE Key = $k;", ("$k", TestingKey))) == 1;
            set
            {
                PassStore.Within(t => t.Do("INSERT INTO AscendiaWorld (Key, Value) VALUES ($k, $v) ON CONFLICT (Key) DO UPDATE SET Value = excluded.Value;", ("$k", TestingKey), ("$v", value ? 1 : 0)));
                _testing = value;
            }
        }
    }
}
