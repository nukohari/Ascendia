using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Diagnostics;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// What the tiers give, and the claiming of it: everything a claim gives and the note that it was given are one transaction, so
    /// it happens once and whole however often and from wherever it is asked.
    /// </summary>
    /// <remarks>
    /// Kamas and items go to the character that claims, and wait while its bag has no room. Cosmetics go to the account's
    /// collection, titles and emotes to all its characters, those made later too. A season that is over can still be claimed from.
    /// </remarks>
    internal static class PassRewards
    {
        internal sealed record Claimable(int Tier, string Track, List<PassReward> Rewards);

        // ─── What waits ─────────────────────────────────────────────────────────────────

        /// <summary>What an account has earned in a season and not claimed, from the lowest tier.</summary>
        internal static List<Claimable> Waiting(SqliteTransaction within, PassRun run, long account)
        {
            int tier = Math.Min(within.Standing(run.Id, account).Tier, run.Season.Tiers.Count);
            if (tier == 0) return [];
            bool premium = within.HasPremium(run.Id, account);
            var claimed = within.Claimed(run.Id, account);
            return [.. Enumerable.Range(1, tier).SelectMany(t => new[] { PassStore.Free, PassStore.Premium }.Select(track => new Claimable(t, track, run.Season.RewardsOf(t, track))))
                .Where(c => c.Rewards.Count > 0 && (c.Track == PassStore.Free || premium) && !claimed.Contains((c.Tier, c.Track)))];
        }

        /// <summary>The seasons an account has something to claim from, the one that is on last.</summary>
        internal static List<(PassRun Run, int Count)> WaitingIn(SqliteTransaction within, long account)
            => [.. within.Rows("SELECT a.Season FROM AscendiaPassAccounts a JOIN AscendiaSeasons s ON s.Id = a.Season WHERE a.AccountId = $a AND a.Tier > 0 AND s.State IN ('active', 'completed') ORDER BY s.StartsAt;",
                    r => r.GetString(0), ("$a", account))
                .Select(id => PassSeasons.Find(within, id)!).Select(run => (run, Waiting(within, run, account).Count)).Where(w => w.Count > 0)];

        internal static int CountWaiting(long account) => account <= 0 ? 0 : PassStore.Within(t => WaitingIn(t, account).Sum(w => w.Count));

        // ─── The claim ──────────────────────────────────────────────────────────────────

        internal static Task<string> ClaimAsync(GameSession me, string season, int tier, string track) => ClaimAsync(me, season, c => c.Tier == tier && c.Track == track, one: true);

        internal static Task<string> ClaimAllAsync(GameSession me, string season) => ClaimAsync(me, season, _ => true, one: false);

        private sealed record Given(List<AscensionShards.Move> Items, long Kamas, List<int> Titles, List<int> Emotes, List<CosmeticCollection.Entry> Cosmetics, List<Claimable> Claims, bool Full);

        private static async Task<string> ClaimAsync(GameSession me, string season, Func<Claimable, bool> wanted, bool one)
        {
            using var scope = SessionContext.Push(me);
            if (AscensionShards.Hindrance(me) is { } why) return why;
            if (me.AccountId <= 0) return "";
            long account = me.AccountId, character = me.CharacterId, kamas = me.State.Kamas;
            long room = ConnectionProtocol.Capacity(me.State) - ConnectionProtocol.Carried(me.State);
            var now = PassSeasons.Now;

            Given? given = null;
            string refused = "";
            // What is in the bag and what is given are written together: when one fails, neither happened.
            var stacks = Within(character, t =>
            {
                if (PassSeasons.Find(t, season) is not { State: PassSeasons.Active or PassSeasons.Completed } run) { refused = "There is no such season."; return null; }
                var waiting = Waiting(t, run, account).Where(wanted).ToList();
                if (waiting.Count == 0) { refused = one ? "This reward is not yours to claim, or you already have it." : "There is nothing to claim."; return null; }
                given = Plan(t, waiting, account, kamas, room);
                if (given.Claims.Count == 0) { refused = "Your bag is too full. The reward stays here until you have room for it."; return null; }
                foreach (var claim in given.Claims)
                    t.Do("INSERT INTO AscendiaPassClaims (Season, AccountId, Tier, Track, Reward, Character, At) VALUES ($s, $a, $t, $k, $r, $c, $at);", ("$s", season), ("$a", account),
                        ("$t", claim.Tier), ("$k", claim.Track), ("$r", JsonSerializer.Serialize(claim.Rewards, PassSeason.Json)), ("$c", character), ("$at", PassStore.Write(now)));
                if (given.Kamas > 0 && t.Do("UPDATE Characters SET Kamas = $k WHERE Id = $c;", ("$k", kamas + given.Kamas), ("$c", character)) != 1) throw new InvalidOperationException($"{character} has no row.");
                foreach (var entry in given.Cosmetics)
                    t.Do("INSERT INTO AccountCosmetics (AccountId, Uid, Gid, Quantity, Effects) VALUES ($a, $u, $g, 1, $e);", ("$a", account), ("$u", entry.Uid), ("$g", entry.Gid), ("$e", entry.Effects));
                foreach (int title in given.Titles) Unlock(t, account, "title", title, season, now);
                foreach (int emote in given.Emotes) Unlock(t, account, "emote", emote, season, now);
                return given.Items;
            });
            if (stacks == null || given == null) return refused;

            // From here on it is given: what follows only shows it, and a client that misses it sees it all when it comes back.
            me.State.Kamas += given.Kamas;
            PassNotices.Changed(account);
            ActivityJournal.Current.Write("pass.claim", account, character, new { season, claims = given.Claims.Select(c => $"{c.Tier}/{c.Track}"), kamas = given.Kamas, items = given.Items.Select(i => $"{i.Gid}x{i.Quantity}") });
            try { await ShowAsync(me, given, stacks); }
            catch (Exception ex) { Console.WriteLine($"[Ascendia] {character} was given its rewards and could not be shown them: {ex.Message}"); }

            // The server's names of the game's items are in Spanish, and the window puts the client's own in place of {item:id}.
            var each = given.Claims.SelectMany(c => c.Rewards).GroupBy(r => (r.Type, r.Id, r.Bound)).Select(g => g.First() with { Count = g.Sum(r => r.Count) })
                .Select(r => Say(r.Type is "item" or "cosmetic" && r.Name.Length == 0 && AscendiaItems.NameOf(r.Id) == null ? r with { Name = $"{{item:{r.Id}}}" } : r)).ToList();
            string what = each.Count <= ToldAtOnce ? string.Join(", ", each) : $"{string.Join(", ", each.Take(ToldAtOnce - 1))} and {each.Count - ToldAtOnce + 1} more rewards";
            return $"You have received {what}." + (given.Full ? " Your bag is full: the rest stays here until you have room for it." : "");
        }

        /// <summary>How many rewards of a claim are named in the one line the window has for it.</summary>
        private const int ToldAtOnce = 4;

        /// <summary>The bag's changes of a transaction whose first part says what they are; null, with nothing changed, when it says none can be.</summary>
        private static IReadOnlyList<AscensionShards.Stack>? Within(long character, Func<SqliteTransaction, List<AscensionShards.Move>?> first)
        {
            IReadOnlyList<AscensionShards.Stack>? stacks = null;
            using var db = AscendiaStore.Open();
            using var transaction = db.BeginTransaction(deferred: false);
            if (first(transaction) is not { } items) return null;
            stacks = AscensionShards.Change(transaction, character, items);
            if (stacks == null) return null;
            transaction.Commit();
            return stacks;
        }

        /// <summary>As many of the claims as the bag has room for, in their order, and what they give in all.</summary>
        private static Given Plan(SqliteTransaction within, List<Claimable> waiting, long account, long kamas, long room)
        {
            var items = new Dictionary<(int Gid, string Effects), int>();
            var (titles, emotes, cosmetics, claims) = (new List<int>(), new List<int>(), new List<CosmeticCollection.Entry>(), new List<Claimable>());
            long more = 0;
            bool full = false;
            var had = within.Rows("SELECT Gid FROM AccountCosmetics WHERE AccountId = $a;", r => r.GetInt32(0), ("$a", account)).ToHashSet();
            string bound = Forgemagic.Serialize([new Equipment.ItemEffect(ItemBinding.Account, 0, 0, 0)]);
            foreach (var claim in waiting)
            {
                // A cosmetic the account's collection already has goes into the bag, as one cannot be in it twice.
                var toBag = claim.Rewards.Where(r => r.Type == "item" || r.Type == "cosmetic" && had.Contains(r.Id)).ToList();
                long weight = toBag.Sum(r => (long)DatabaseManager.GetItemRealWeight(r.Id) * r.Count);
                // Who is over the limit already can still have what weighs nothing.
                if (weight > 0 && weight > room) { full = true; continue; }
                room -= weight;
                foreach (var r in toBag)
                {
                    var key = (r.Id, r.Bound || r.Type == "cosmetic" ? bound : "[]");
                    items[key] = checked(items.GetValueOrDefault(key) + r.Count);
                }
                foreach (var r in claim.Rewards.Where(r => r.Type == "cosmetic"))
                    if (had.Add(r.Id)) cosmetics.Add(new CosmeticCollection.Entry { Uid = DatabaseManager.NextItemUid(), Gid = r.Id, Quantity = 1, Effects = "" });
                more = checked(more + claim.Rewards.Where(r => r.Type == "kamas").Sum(r => (long)r.Count));
                titles.AddRange(claim.Rewards.Where(r => r.Type == "title").Select(r => r.Id));
                emotes.AddRange(claim.Rewards.Where(r => r.Type == "emote").Select(r => r.Id));
                claims.Add(claim);
            }
            return new(items.Select(i => new AscensionShards.Move(i.Key.Gid, i.Value, i.Key.Effects)).ToList(), more, titles, emotes, cosmetics, claims, full);
        }

        private static async Task ShowAsync(GameSession me, Given given, IReadOnlyList<AscensionShards.Stack> stacks)
        {
            if (stacks.Count > 0) await AscensionShards.ShowAsync(me, stacks);
            if (given.Kamas > 0) await me.SendAsync(new KamasUpdateEvent(me.State.Kamas));
            foreach (var entry in given.Cosmetics) await me.SendAsync(CosmeticCollectionMessages.Live.Added(entry));
            foreach (int emote in given.Emotes)
                if (me.State.Emotes.Add(emote)) await me.SendAsync(new EmoteAddedEvent(emote));
            if (given.Titles.Count > 0) await me.SendAsync(WardrobeStateService.OwnedBy(me.CharacterId));
        }

        // ─── What the whole account has ─────────────────────────────────────────────────

        private static void Unlock(SqliteTransaction within, long account, string kind, int id, string season, DateTime at)
        {
            within.Do("INSERT OR IGNORE INTO AscendiaAccountUnlocks (AccountId, Kind, Id, Season, At) VALUES ($a, $k, $i, $s, $at);", ("$a", account), ("$k", kind), ("$i", id), ("$s", season), ("$at", PassStore.Write(at)));
            within.Do(kind == "title" ? "INSERT OR IGNORE INTO CharacterTitles (CharacterId, TitleId) SELECT Id, $i FROM Characters WHERE AccountId = $a;"
                                      : "INSERT OR IGNORE INTO CharacterEmotes (CharacterId, EmoteId) SELECT Id, $i FROM Characters WHERE AccountId = $a;", ("$a", account), ("$i", id));
        }

        /// <summary>Gives a character that comes in what its account has: one made since has none of it yet.</summary>
        internal static void GiveTo(long account, long character)
        {
            try
            {
                if (account <= 0 || PassStore.Within(t => t.One<long>("SELECT 1 FROM AscendiaAccountUnlocks WHERE AccountId = $a LIMIT 1;", ("$a", account))) != 1) return;
                PassStore.Within(t => t.Do("INSERT OR IGNORE INTO CharacterTitles (CharacterId, TitleId) SELECT $c, Id FROM AscendiaAccountUnlocks WHERE AccountId = $a AND Kind = 'title';", ("$a", account), ("$c", character))
                                    + t.Do("INSERT OR IGNORE INTO CharacterEmotes (CharacterId, EmoteId) SELECT $c, Id FROM AscendiaAccountUnlocks WHERE AccountId = $a AND Kind = 'emote';", ("$a", account), ("$c", character)));
            }
            catch (Exception ex) { Console.WriteLine($"[Ascendia] {character} did not get the titles and emotes of its account: {ex.Message}"); }
        }

        // ─── The titles that have to be earned ──────────────────────────────────────────

        private static IReadOnlySet<int>? _reserved;

        internal static void ForgetReserved() => _reserved = null;

        /// <summary>The titles the seasons give. This server offers every title to everybody, which would make these worth nothing, so they are not offered until they are earned.</summary>
        internal static IReadOnlySet<int> Reserved
            => _reserved ??= !PassSeasons.Figures.Enabled ? new HashSet<int>() : PassSeasons.List().Where(r => r.State != PassSeasons.Draft).SelectMany(r => r.Season.Tiers)
                .SelectMany(t => (t.Free ?? []).Concat(t.Premium ?? [])).Where(r => r.Type == "title").Select(r => r.Id).ToHashSet();

        /// <summary>Whether a character may wear a title, or see it offered.</summary>
        internal static bool MayWear(long character, int title)
        {
            try { return title <= 0 || !Reserved.Contains(title) || Titles.Knows(character, title) != false; }
            catch (Exception ex) when (ex is SqliteException or InvalidDataException) { return true; }
        }

        // ─── In words ───────────────────────────────────────────────────────────────────

        internal static string Say(PassReward reward)
        {
            string count = reward.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            return reward.Type switch
            {
                "kamas" => $"{count} kamas",
                "title" => $"the title \"{NameOf(reward)}\"",
                "emote" => $"the emote {NameOf(reward)}",
                _ => reward.Count == 1 ? NameOf(reward) : $"{count} x {NameOf(reward)}",
            };
        }

        internal static string NameOf(PassReward reward)
            => reward.Name.Length > 0 ? reward.Name : reward.Type switch
            {
                "kamas" => "Kamas",
                "title" => $"Title {reward.Id}",
                "emote" => $"Emote {reward.Id}",
                _ => AscendiaItems.NameOf(reward.Id) ?? DungeonTravel.ItemNameOf(reward.Id),
            };
    }
}
