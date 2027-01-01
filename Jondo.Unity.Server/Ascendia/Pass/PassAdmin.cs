using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jondo.Unity.Server.Diagnostics;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// What administrators do with the Ascension Pass: .season for the seasons and what they hold, .pass for the players and for
    /// trying things out. The same lines work in the chat and on the control route ascendia/pass/admin, and all that change
    /// something are in the activity journal.
    /// </summary>
    internal static class PassAdmin
    {
        private const string SeasonHelp =
            ".season list\n" +
            ".season show <id> [tier]\n" +
            ".season create <id> [from] [name...]: from content/ascendia/seasons/<id>.json, or as a copy of another season\n" +
            ".season start <id> [days]   .season schedule <id> <yyyy-mm-dd> [days]\n" +
            ".season end   .season ends <id> <yyyy-mm-dd>\n" +
            ".season reload <id>: takes its file again\n" +
            ".season set <id> <what> <value>: name, tagline, artwork, accent, days, tierXp, milestones, daily.count, daily.xp, daily.bonus, weekly.count, weekly.xp, weekly.bonus, featured.xp, featured.restDays, featured.reach, featured.dungeons\n" +
            ".season tier <id> <tier> xp <value>   .season tiers <id> <how many>\n" +
            ".season tier <id> <tier> free|premium <rewards>: none, or for instance: kamas 5000, item 303 10, cosmetic 9418, title 288 Dungeon Runner, emote 22 Aura\n" +
            ".season challenge <id> daily|weekly list, add {json}, or remove <challenge>";

        private const string PassHelp =
            "A player is the name of a character, or # and the number of the account.\n" +
            ".pass inspect <player> [season]   .pass claims <player>\n" +
            ".pass premium grant|revoke <player> [season]\n" +
            ".pass xp <player> <amount>: test Pass XP\n" +
            ".pass featured [dungeon id]: today's, or another one for today\n" +
            ".pass testing on|off: whether what administrator powers win counts\n" +
            ".pass clock +1d, +1w, +3h or off: moves the pass's own clock to try the resets, while testing is on";

        /// <summary>Does one line. What to answer; null for something that is not one of these commands.</summary>
        internal static string? Run(long by, long character, string line)
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words[0] is not (".season" or ".pass")) return null;
            if (!PassSeasons.Figures.Enabled) return "The Ascension Pass is off on this server (content/ascendia/pass.json).";
            bool season = words[0] == ".season";
            if (words.Length == 1) return season ? SeasonHelp : PassHelp;
            try
            {
                var (said, changed) = season ? Season(words[1].ToLowerInvariant(), words[2..]) : Pass(by, words[1].ToLowerInvariant(), words[2..]);
                if (changed)
                {
                    PassNotices.EverybodyChanged();
                    ActivityJournal.Current.Write("pass.admin", by, character, new { command = line });
                    Console.WriteLine($"[Ascendia] Account {by}: {line}");
                }
                return said;
            }
            // Whatever the figures or the words had wrong is told to whoever wrote them.
            catch (Exception ex) when (ex is InvalidDataException or JsonException or FormatException or OverflowException or ArgumentException or InvalidOperationException or KeyNotFoundException) { return ex.Message; }
        }

        private static string Word(string[] words, int at, string what) => at < words.Length ? words[at] : throw new ArgumentException($"Say {what}.");

        private static int Number(string text) => int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) ? n : throw new ArgumentException($"\"{text}\" is not a number.");

        private static DateTime Date(string text)
            => DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : throw new ArgumentException("Write the day as 2027-03-01.");

        private static PassRun Known(string id) => PassStore.Within(t => PassSeasons.Find(t, id)) ?? throw new InvalidDataException($"There is no season {id}.");

        // ─── The seasons ────────────────────────────────────────────────────────────────

        private static (string, bool) Season(string verb, string[] words)
        {
            switch (verb)
            {
                case "list":
                    var all = PassSeasons.List();
                    return (all.Count == 0 ? "There are no seasons yet." : string.Join("\n", all.Select(Line)), false);
                case "show":
                    var shown = Known(Word(words, 0, "which season"));
                    return (words.Length > 1 ? Tier(shown.Season, Number(words[1])) : About(shown), false);
                case "create":
                    return ($"Made: {Line(PassSeasons.Create(Word(words, 0, "its id"), words.Length > 1 ? words[1] : null, words.Length > 2 ? string.Join(' ', words[2..]) : null))}", true);
                case "start":
                    return ($"Begun: {Line(PassSeasons.Begin(Word(words, 0, "which season"), PassSeasons.Now, words.Length > 1 ? Number(words[1]) : null))}", true);
                case "schedule":
                    return ($"To come: {Line(PassSeasons.Begin(Word(words, 0, "which season"), Date(Word(words, 1, "on what day")), words.Length > 2 ? Number(words[2]) : null))}", true);
                case "end":
                    return ($"{PassSeasons.End().Season.Name} has ended. What was earned in it can still be claimed.", true);
                case "ends":
                    return (Line(PassSeasons.EndsOn(Word(words, 0, "which season"), Date(Word(words, 1, "on what day")))), true);
                case "reload":
                    string file = Word(words, 0, "which season");
                    return ($"Read again: {Line(PassSeasons.Change(file, _ => PassSeason.FromFile(file)))}", true);
                case "set":
                    return (Line(Set(Word(words, 0, "which season"), Word(words, 1, "what to change"), string.Join(' ', words.Skip(2)))), true);
                case "tiers":
                    int count = Number(Word(words, 1, "how many"));
                    if (count is < 1 or > PassSeason.MostTiers) throw new ArgumentException($"From 1 to {PassSeason.MostTiers}.");
                    return (Line(PassSeasons.Change(words[0], s => s with
                    {
                        Tiers = [.. Enumerable.Range(1, count).Select(n => n <= s.Tiers.Count ? s.Tiers[n - 1] : new PassTier(n))], Milestones = [.. s.Milestones.Where(m => m <= count)],
                    })), true);
                case "tier":
                    int tier = Number(Word(words, 1, "which tier"));
                    string what = Word(words, 2, "xp, free or premium").ToLowerInvariant(), value = string.Join(' ', words.Skip(3));
                    if (what is not ("xp" or PassStore.Free or PassStore.Premium) || value.Length == 0) throw new ArgumentException("Say xp, free or premium, and then what it is.");
                    return (Tier(PassSeasons.Change(words[0], s =>
                    {
                        if (tier < 1 || tier > s.Tiers.Count) throw new ArgumentException($"{s.Id} has tiers 1 to {s.Tiers.Count}.");
                        var tiers = s.Tiers.ToList();
                        tiers[tier - 1] = what switch { "xp" => tiers[tier - 1] with { Xp = Number(value) }, PassStore.Free => tiers[tier - 1] with { Free = Rewards(value) }, _ => tiers[tier - 1] with { Premium = Rewards(value) } };
                        return s with { Tiers = tiers };
                    }).Season, tier), true);
                case "challenge" or "challenges":
                    return Challenge(Word(words, 0, "which season"), Word(words, 1, "daily or weekly").ToLowerInvariant(), Word(words, 2, "list, add or remove").ToLowerInvariant(), string.Join(' ', words.Skip(3)));
                default: return (SeasonHelp, false);
            }
        }

        private static string Line(PassRun run)
            => $"{run.Id} ({run.State}): {run.Season.Name}, {run.Season.Tiers.Count} tiers of {run.Season.TierXp:N0}" + (run.StartsAt is { } from ? $", {from:yyyy-MM-dd HH:mm} to {run.EndsAt:yyyy-MM-dd HH:mm}" : $", {run.Season.Days} days");

        private static string About(PassRun run)
        {
            var s = run.Season;
            long players = PassStore.Within(t => t.One<long>("SELECT COUNT(*) FROM AscendiaPassAccounts WHERE Season = $s;", ("$s", run.Id)));
            return $"{Line(run)}\n{s.Tagline}\nArtwork {s.Artwork}, accent {s.Accent}, milestones {string.Join(", ", s.Milestones)}, {s.XpTo(s.Tiers.Count):N0} Pass XP in all\n"
                + $"Daily: {s.Daily.Count} of {s.Daily.Pool!.Count}, {s.Daily.Xp} each and {s.Daily.Bonus} for all. Weekly: {s.Weekly.Count} of {s.Weekly.Pool!.Count}, {s.Weekly.Xp} each and {s.Weekly.Bonus} for all\n"
                + $"Featured dungeon: {s.Featured.Xp}. {players} accounts have taken part. Changed {run.Revision - 1} times.";
        }

        private static string Tier(PassSeason season, int tier)
            => tier < 1 || tier > season.Tiers.Count ? throw new ArgumentException($"{season.Id} has tiers 1 to {season.Tiers.Count}.")
             : $"Tier {tier} of {season.Id}, {season.XpOf(tier):N0} Pass XP. Free: {Say(season.RewardsOf(tier, PassStore.Free))}. Premium: {Say(season.RewardsOf(tier, PassStore.Premium))}.";

        private static string Say(List<PassReward> rewards) => rewards.Count == 0 ? "nothing" : string.Join(", ", rewards.Select(PassRewards.Say));

        private static readonly string[] Settable = ["name", "tagline", "artwork", "accent", "days", "tierXp", "milestones", "daily.count", "daily.xp", "daily.bonus", "weekly.count", "weekly.xp", "weekly.bonus",
            "featured.xp", "featured.restDays", "featured.reach", "featured.dungeons"];

        private static PassRun Set(string id, string what, string value)
        {
            string path = Settable.FirstOrDefault(s => s.Equals(what, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"What can be set: {string.Join(", ", Settable)}.");
            if (value.Length == 0) throw new ArgumentException($"Say what {path} is to be.");
            return PassSeasons.Change(id, season =>
            {
                var root = JsonNode.Parse(season.Write())!.AsObject();
                var names = path.Split('.');
                var holder = names.Length == 1 ? root : root[names[0]]!.AsObject();
                holder[names[^1]] = path is "name" or "tagline" or "artwork" or "accent" ? value
                    : path is "milestones" or "featured.dungeons" ? new JsonArray([.. value.Split([',', ' ', '[', ']'], StringSplitOptions.RemoveEmptyEntries).Select(n => (JsonNode)Number(n))])
                    : Number(value);
                return PassSeason.Parse(root.ToJsonString(), check: false);
            });
        }

        /// <summary>"kamas 5000, item 303 10, title 288 Dungeon Runner": what a tier gives.</summary>
        internal static List<PassReward>? Rewards(string text)
        {
            if (text.Trim().Equals("none", StringComparison.OrdinalIgnoreCase)) return null;
            return [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(each =>
            {
                var words = each.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                string type = words[0].ToLowerInvariant();
                if (words.Length < 2) throw new ArgumentException($"\"{each}\" does not say what it gives.");
                int first = Number(words[1]);
                if (type == "kamas") return new PassReward(type, 0, first);
                if (type != "item") return new PassReward(type, first, 1, string.Join(' ', words[2..]));
                int count = words.Length > 2 ? Number(words[2]) : 1;
                bool bound = words.Length > 3 && words[3].Equals("bound", StringComparison.OrdinalIgnoreCase);
                return new PassReward(type, first, count, string.Join(' ', words.Skip(bound ? 4 : 3)), Bound: bound);
            })];
        }

        private static (string, bool) Challenge(string id, string kind, string verb, string rest)
        {
            if (kind is not (PassBoard.Daily or PassBoard.Weekly)) throw new ArgumentException("Say daily or weekly.");
            PassChallenges Set(PassSeason s) => kind == PassBoard.Daily ? s.Daily : s.Weekly;
            PassSeason With(PassSeason s, List<PassChallenge> pool) => kind == PassBoard.Daily ? s with { Daily = s.Daily with { Pool = pool } } : s with { Weekly = s.Weekly with { Pool = pool } };
            switch (verb)
            {
                case "list":
                    return (string.Join("\n", Set(Known(id).Season).Pool!.Select(c => $"{c.Id} ({c.Type}, level {c.FromLevel}{(c.ToLevel == int.MaxValue ? "+" : $" to {c.ToLevel}")}): {c.Text} [{c.Goal}]")), false);
                case "add":
                    var added = JsonSerializer.Deserialize<PassChallenge>(rest, PassSeason.Json) ?? throw new ArgumentException("Write the challenge as in challenge_pools.json.");
                    // One with the id of another takes its place.
                    return ($"{kind}: {Set(PassSeasons.Change(id, s => With(s, [.. Set(s).Pool!.Where(c => c.Id != added.Id), added])).Season).Pool!.Count} challenges, with {added.Id}.", true);
                case "remove":
                    string gone = rest.Trim();
                    return ($"{kind}: {Set(PassSeasons.Change(id, s => Set(s).Pool!.Any(c => c.Id == gone) ? With(s, [.. Set(s).Pool!.Where(c => c.Id != gone)]) : throw new ArgumentException($"There is no {kind} challenge {gone}.")).Season).Pool!.Count} challenges, without {gone}.", true);
                default: throw new ArgumentException("Say list, add or remove.");
            }
        }

        // ─── The players ────────────────────────────────────────────────────────────────

        private static long Account(string player)
        {
            long account = player.StartsWith('#') && long.TryParse(player[1..], out long number) ? number : DatabaseManager.AccountIdOfCharacterName(player);
            return account > 0 ? account : throw new ArgumentException($"There is no character called {player}.");
        }

        private static PassRun On(string[] words, int at) => at < words.Length ? Known(words[at]) : PassSeasons.Current ?? throw new InvalidDataException("No season is on. Say which one.");

        private static (string, bool) Pass(long by, string verb, string[] words)
        {
            var now = PassSeasons.Now;
            switch (verb)
            {
                case "inspect":
                    return (Inspect(Account(Word(words, 0, "whose")), On(words, 1)), false);
                case "claims":
                    long whose = Account(Word(words, 0, "whose"));
                    var claims = PassStore.Within(t => t.Rows("SELECT At, Season, Tier, Track, Character, Reward FROM AscendiaPassClaims WHERE AccountId = $a ORDER BY At DESC, Tier DESC LIMIT 40;",
                        r => $"{r.GetString(0).Replace('T', ' ')} {r.GetString(1)} tier {r.GetInt32(2)} {r.GetString(3)}, character {r.GetInt64(4)}: {Say(JsonSerializer.Deserialize<List<PassReward>>(r.GetString(5), PassSeason.Json)!)}", ("$a", whose)));
                    return (claims.Count == 0 ? $"Account {whose} has claimed nothing." : string.Join("\n", claims), false);
                case "premium":
                {
                    string what = Word(words, 0, "grant or revoke").ToLowerInvariant();
                    if (what is not ("grant" or "revoke")) throw new ArgumentException("Say grant or revoke.");
                    long account = Account(Word(words, 1, "to whom"));
                    var run = On(words, 2);
                    Premium(by, account, run.Id, what == "grant");
                    return ($"Account {account} {(what == "grant" ? "has" : "no longer has")} the premium track of {run.Season.Name}. {(what == "grant" ? "It can claim all it has earned on it." : "What it has claimed stays its own.")}", true);
                }
                case "xp":
                {
                    long account = Account(Word(words, 0, "to whom"));
                    int amount = Number(Word(words, 1, "how much"));
                    if (amount is < 1 or > 1_000_000) throw new ArgumentException("From 1 to 1,000,000.");
                    var run = On([], 0);
                    var news = PassStore.Within(t =>
                    {
                        var told = new List<PassNews>();
                        PassBoard.Prepare(t, run, account, now, told);
                        int before = t.Standing(run.Id, account).Tier;
                        t.Award(run.Season, account, $"admin:{by}:{Guid.NewGuid():N}", amount, now);
                        PassBoard.AddTiers(t, run.Season, account, before, told);
                        return told;
                    });
                    PassNotices.Tell(account, news);
                    return (Inspect(account, run), true);
                }
                case "featured":
                {
                    if (words.Length > 0) return ($"Today's featured dungeon is {FeaturedDungeon.Force(Number(words[0]), now).Name}.", true);
                    var run = On([], 0);
                    return (PassStore.Within(t => FeaturedDungeon.Of(t, run, now)) is { } id ? $"Today's featured dungeon is {DungeonTravel.NameOf(DungeonManager.Get(id)!)} ({id})." : "There is no featured dungeon today.", false);
                }
                case "testing":
                    PassSeasons.Testing = Word(words, 0, "on or off").ToLowerInvariant() switch { "on" => true, "off" => false, _ => throw new ArgumentException("Say on or off.") };
                    if (!PassSeasons.Testing) PassSeasons.Shift(TimeSpan.Zero);
                    return (PassSeasons.Testing ? "What administrator powers win counts for the pass from now on." : "What administrator powers win counts for nothing, and the pass's clock is right.", true);
                case "clock":
                    return Clock(words);
                default: return (PassHelp, false);
            }
        }

        private static (string, bool) Clock(string[] words)
        {
            if (words.Length == 0) return ($"The pass's clock says {PassSeasons.Now:yyyy-MM-dd HH:mm}{(PassSeasons.Shifted == TimeSpan.Zero ? "" : $", moved by {PassSeasons.Shifted.TotalHours:N0} hours")}.", false);
            if (words[0].Equals("off", StringComparison.OrdinalIgnoreCase)) PassSeasons.Shift(TimeSpan.Zero);
            else
            {
                if (!PassSeasons.Testing) throw new InvalidOperationException("It moves for every player, and a season it passes the end of is over for good. Turn testing on first: .pass testing on");
                string by = words[0];
                if (by.Length < 3 || by[0] != '+') throw new ArgumentException("Write +1d, +1w, +3h or off.");
                int n = Number(by[1..^1]);
                if (n is < 1 or > 400) throw new ArgumentException("From 1 to 400.");
                PassSeasons.Shift(PassSeasons.Shifted + char.ToLowerInvariant(by[^1]) switch { 'h' => TimeSpan.FromHours(n), 'd' => TimeSpan.FromDays(n), 'w' => TimeSpan.FromDays(7 * n), _ => throw new ArgumentException("Write +1d, +1w, +3h or off.") });
            }
            PassSeasons.Turn();
            return ($"The pass's clock says {PassSeasons.Now:yyyy-MM-dd HH:mm}. It is right again after a restart.", true);
        }

        internal static void Premium(long by, long account, string season, bool has)
        {
            PassStore.Within(t => has
                ? t.Do("INSERT OR IGNORE INTO AscendiaPassPremium (Season, AccountId, GrantedBy, GrantedAt) VALUES ($s, $a, $b, $at);", ("$s", season), ("$a", account), ("$b", by), ("$at", PassStore.Write(PassSeasons.Now)))
                : t.Do("DELETE FROM AscendiaPassPremium WHERE Season = $s AND AccountId = $a;", ("$s", season), ("$a", account)));
            PassNotices.Changed(account);
        }

        private static string Inspect(long account, PassRun run) => PassStore.Within(t =>
        {
            var (xp, tier) = t.Standing(run.Id, account);
            var tasks = t.Rows(PassBoard.TaskColumns + "WHERE Season = $s AND AccountId = $a ORDER BY Kind, CASE Kind WHEN 'weekly' THEN CAST(Period AS INTEGER) ELSE Period END DESC, Slot;", PassBoard.ReadTask, ("$s", run.Id), ("$a", account));
            var lately = tasks.Where(task => task.Kind == PassBoard.Weekly || task.Period == PassStore.Day(PassSeasons.Now)).ToList();
            var sources = t.Rows("SELECT CASE WHEN instr(Source, ':') > 0 THEN substr(Source, 1, instr(Source, ':') - 1) ELSE Source END AS Kind, SUM(Xp) FROM AscendiaPassLedger WHERE Season = $s AND AccountId = $a GROUP BY 1;",
                r => $"{r.GetString(0)} {r.GetInt64(1):N0}", ("$s", run.Id), ("$a", account));
            return $"Account {account} in {run.Season.Name}: tier {tier}, {xp:N0} Pass XP ({(sources.Count == 0 ? "none yet" : string.Join(", ", sources))}), premium {(t.HasPremium(run.Id, account) ? "yes" : "no")}, "
                + $"{t.Claimed(run.Id, account).Count} claimed, {PassRewards.Waiting(t, run, account).Count} to claim"
                + string.Concat(lately.Select(task => $"\n{(task.Kind == PassBoard.Daily ? "Today" : $"Week {task.Period}")}: {task.Challenge.Text} {task.Progress}/{task.Goal}{(task.Done ? ", done" : "")}"));
        });
    }
}
