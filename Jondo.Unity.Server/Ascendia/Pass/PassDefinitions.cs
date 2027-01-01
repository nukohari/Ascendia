using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>What a tier of the Ascension Pass gives on one of its tracks.</summary>
    /// <param name="Type">"kamas", "item" (into the bag), "cosmetic" (into the account's collection), "title" or "emote" (every character of the account; an aura is an emote).</param>
    /// <param name="Id">The item's template, the title or the emote; 0 for kamas.</param>
    /// <param name="Name">What the chat calls it; without one, the game's own name.</param>
    /// <param name="Note">What the window adds under it, if anything.</param>
    /// <param name="Bound">Whether an item stays with the account, which cannot trade or sell it.</param>
    internal sealed record PassReward(string Type, int Id = 0, int Count = 1, string Name = "", string Note = "", bool Bound = false);

    /// <param name="Xp">What the tier takes, in place of the season's own figure; 0 for that.</param>
    internal sealed record PassTier(int Tier, List<PassReward>? Free = null, List<PassReward>? Premium = null, int Xp = 0);

    /// <summary>A part of the world a challenge can name.</summary>
    internal sealed record PassRegion(string Name, int[] Areas, int FromLevel);

    /// <summary>One challenge of a pool, and, with its words and figures settled, one an account has been given.</summary>
    /// <param name="Type">What counts: "monsters", "bosses", "ascended", "dungeons", "fights", "pvp", "crafts" or "dailies".</param>
    /// <param name="Text">What the player reads. {goal}, {region}, {difficulty}, {rounds} and {players} are filled in.</param>
    /// <param name="Goals">The goal from a level on, in place of <paramref name="Goal"/>: "100": 30.</param>
    /// <param name="Difficulty">The lowest world difficulty that counts.</param>
    /// <param name="Region">Whether it is for one of the pool's regions, chosen for the account's level.</param>
    /// <param name="Unharmed">Whether none of the account's characters may fall: for a dungeon, in its whole run.</param>
    /// <param name="Rounds">The last round it can be won in; 0 for any.</param>
    /// <param name="Solo">Whether nobody of another account may be on the same side.</param>
    /// <param name="Players">How many players the winning side needs at least.</param>
    /// <param name="Different">Whether the same dungeon counts once.</param>
    /// <param name="Bonus">Whether one of the fight's own challenges has to be met.</param>
    internal sealed record PassChallenge(string Id, string Type, string Text, int Goal = 1, Dictionary<string, int>? Goals = null, int FromLevel = 1, int ToLevel = int.MaxValue,
        int Weight = 10, string Difficulty = "", bool Region = false, int[]? Areas = null, bool Unharmed = false, int Rounds = 0, bool Solo = false, int Players = 0,
        bool Different = false, bool Bonus = false)
    {
        internal static readonly string[] Types = ["monsters", "bosses", "ascended", "dungeons", "fights", "pvp", "crafts", "dailies"];

        internal int GoalAt(int level)
            => Goals?.Select(g => (From: int.Parse(g.Key), g.Value)).Where(g => level >= g.From).OrderBy(g => g.From).Select(g => (int?)g.Value).LastOrDefault() ?? Goal;
    }

    /// <summary>The daily challenges of a season, or its weekly ones.</summary>
    /// <param name="Count">How many an account gets each time.</param>
    /// <param name="Bonus">The Pass XP for completing them all.</param>
    /// <param name="Pool">What they are drawn from; without one, that of challenge_pools.json when the season is made.</param>
    internal sealed record PassChallenges(int Count, int Xp, int Bonus, List<PassChallenge>? Pool = null);

    /// <param name="RestDays">For how many days a dungeon is not chosen again.</param>
    /// <param name="Reach">The share of the accounts, in percent, that has to be able to take part in it.</param>
    /// <param name="Dungeons">The only ones to choose among; all of them when empty.</param>
    internal sealed record PassFeatured(int Xp, int RestDays = 14, int Reach = 50, int[]? Dungeons = null);

    /// <summary>A season of the Ascension Pass: content/ascendia/seasons/&lt;id&gt;.json, and then its copy in the database, which is the one that counts.</summary>
    /// <param name="Artwork">A picture of content/ascendia/icons, without its ".png".</param>
    /// <param name="Accent">The season's own colour, "#RRGGBB".</param>
    internal sealed record PassSeason(string Id, string Name, string Tagline, int Days, string Artwork, string Accent, int TierXp, List<int> Milestones,
        PassChallenges Daily, PassChallenges Weekly, PassFeatured Featured, List<PassTier> Tiers, List<PassRegion>? Regions = null)
    {
        internal const int MostTiers = 200, MostChallenges = 10;
        internal const string Folder = "ascendia/seasons";

        internal static readonly JsonSerializerOptions Json = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };

        internal int XpOf(int tier) => Tiers[tier - 1].Xp is > 0 and var own ? own : TierXp;

        /// <summary>What it takes from nothing to have that tier.</summary>
        internal long XpTo(int tier) => Enumerable.Range(1, tier).Sum(t => (long)XpOf(t));

        /// <summary>The tier so much Pass XP reaches: 0 before the first, and never past the last.</summary>
        internal int TierAt(long xp)
        {
            int tier = 0;
            while (tier < Tiers.Count && xp >= XpOf(tier + 1)) xp -= XpOf(++tier);
            return tier;
        }

        internal List<PassReward> RewardsOf(int tier, string track)
            => tier < 1 || tier > Tiers.Count ? [] : (track == PassStore.Premium ? Tiers[tier - 1].Premium : Tiers[tier - 1].Free) ?? [];

        internal string Write() => JsonSerializer.Serialize(this, Json);

        internal static PassSeason Parse(string text, bool check = true)
        {
            PassSeason season;
            try
            {
                var root = JsonNode.Parse(text, documentOptions: new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject ?? throw new InvalidDataException("A season has to be an object.");
                root.Remove("comment");
                season = root.Deserialize<PassSeason>(Json)!;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { throw new InvalidDataException($"The season cannot be read: {ex.Message}"); }
            if (check) season.Check();
            return season;
        }

        /// <summary>The file of that name, with the pools and the regions all seasons share where it has none of its own.</summary>
        internal static PassSeason FromFile(string id)
        {
            if (!IsId(id)) throw new InvalidDataException("A season's id is made of small letters, digits and hyphens.");
            string path = Paths.ContentFile($"{Folder}/{id}.json");
            if (!File.Exists(path)) throw new InvalidDataException($"There is no {Folder}/{id}.json.");
            return Complete(Parse(File.ReadAllText(path), check: false) with { Id = id });
        }

        internal static PassSeason Complete(PassSeason season)
        {
            if (season.Daily?.Pool is null || season.Weekly?.Pool is null || season.Regions is null)
            {
                var shared = JsonSerializer.Deserialize<SharedPools>(File.ReadAllText(Paths.ContentFile("ascendia/challenge_pools.json")), Json)!;
                season = season with
                {
                    Daily = season.Daily! with { Pool = season.Daily.Pool ?? shared.Daily },
                    Weekly = season.Weekly! with { Pool = season.Weekly.Pool ?? shared.Weekly },
                    Regions = season.Regions ?? shared.Regions,
                };
            }
            season.Check();
            return season;
        }

        internal sealed record SharedPools(List<PassRegion> Regions, List<PassChallenge> Daily, List<PassChallenge> Weekly, string Comment = "");

        internal static bool IsId(string? id) => id is { Length: > 0 and <= 40 } && id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

        /// <summary>Refuses a season that makes no sense, and says why.</summary>
        internal void Check()
        {
            Require(IsId(Id), "its id is made of small letters, digits and hyphens");
            Require(Name?.Trim().Length is > 0 and <= 60, "it needs a name of up to 60 letters");
            Require(Days is >= 1 and <= 400, "days must be from 1 to 400");
            Require(Artwork is not null && Artwork.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'), "artwork is the name of a picture of content/ascendia/icons, without .png");
            Require(Accent is { Length: 7 } && Accent[0] == '#' && Accent.Skip(1).All(char.IsAsciiHexDigit), "accent is a colour such as #4FD1E0");
            Require(TierXp is >= 1 and <= 1_000_000, "tierXp must be from 1 to 1,000,000");
            Require(Tiers?.Count is >= 1 and <= MostTiers, $"it needs from 1 to {MostTiers} tiers");
            Require(Tiers!.Select((t, i) => t.Tier == i + 1).All(ok => ok), "its tiers go 1, 2, 3 and so on, each once");
            Require(Milestones is not null && Milestones.All(m => m >= 1 && m <= Tiers!.Count), "a milestone is not one of its tiers");
            foreach (var tier in Tiers!)
            {
                Require(tier.Xp is >= 0 and <= 1_000_000, $"tier {tier.Tier}'s xp must be from 1 to 1,000,000");
                foreach (var reward in tier.Free ?? []) CheckReward(reward, tier.Tier, PassStore.Free);
                foreach (var reward in tier.Premium ?? []) CheckReward(reward, tier.Tier, PassStore.Premium);
            }
            CheckSet(Daily, "daily");
            CheckSet(Weekly, "weekly");
            Require(Featured is { Xp: >= 0 and <= 1_000_000, RestDays: >= 0 and <= 60, Reach: >= 1 and <= 100 }, "featured needs an xp, restDays up to 60 and a reach from 1 to 100");
        }

        private static void CheckReward(PassReward reward, int tier, string track)
        {
            string where = $"tier {tier}, {track}";
            Require(reward is not null, $"{where}: an empty reward");
            Require(reward!.Type is "kamas" or "item" or "cosmetic" or "title" or "emote", $"{where}: \"{reward.Type}\" is not a kind of reward");
            Require(reward.Count is >= 1 and <= 100_000_000, $"{where}: count is out of range");
            // The owner's rule: the premium track gives looks, never anything that helps to play.
            Require(track == PassStore.Free || reward.Type is "cosmetic" or "title" or "emote", $"{where}: the premium track only gives cosmetics, titles and emotes");
            Require(reward.Type is "kamas" or "item" || reward.Count == 1, $"{where}: a {reward.Type} is given once");
            switch (reward.Type)
            {
                case "kamas": Require(reward.Id == 0, $"{where}: kamas have no id"); break;
                case "item":
                    Require(reward.Count <= 100_000 && DatabaseManager.GetItemTemplateType(reward.Id) > 0, $"{where}: there is no item {reward.Id}");
                    // A piece of gear has figures of its own to roll, which a reward does not.
                    Require(!RandomLoot.IsWorn(DatabaseManager.GetItemTemplateType(reward.Id)), $"{where}: item {reward.Id} is equipment, which the pass does not give");
                    break;
                case "cosmetic": Require(CosmeticCollection.Takes(reward.Id), $"{where}: item {reward.Id} is not worn in the appearance window"); break;
                case "title": Require(reward.Id > 0 && Titles.HasTitle(reward.Id), $"{where}: there is no title {reward.Id}"); break;
                case "emote": Require(Emotes.Exists(reward.Id), $"{where}: there is no emote {reward.Id}"); break;
            }
        }

        private void CheckSet(PassChallenges? set, string what)
        {
            Require(set is { Count: >= 0 and <= MostChallenges, Xp: >= 0 and <= 1_000_000, Bonus: >= 0 and <= 1_000_000 }, $"{what}: a figure is out of range");
            Require(set!.Pool?.Count >= set.Count, $"{what}: its pool has fewer challenges than it gives");
            Require(set.Pool!.Select(c => c.Id).Distinct().Count() == set.Pool!.Count, $"{what}: two challenges share an id");
            foreach (var c in set.Pool!)
            {
                string where = $"{what} challenge \"{c.Id}\"";
                Require(IsId(c.Id), $"{where}: an id is made of small letters, digits and hyphens");
                Require(PassChallenge.Types.Contains(c.Type), $"{where}: \"{c.Type}\" is not something that can be counted");
                Require(c.Text?.Length > 0, $"{where}: it has no text");
                Require(c.Goal is >= 1 and <= 100_000 && (c.Goals?.All(g => int.TryParse(g.Key, out int from) && from >= 1 && g.Value is >= 1 and <= 100_000) ?? true), $"{where}: a goal is out of range");
                Require(c.FromLevel >= 1 && c.ToLevel >= c.FromLevel && c.Weight >= 0, $"{where}: its levels or its weight make no sense");
                Require(c.Difficulty.Length == 0 || WorldDifficulty.Find(c.Difficulty) is not null, $"{where}: there is no difficulty \"{c.Difficulty}\"");
                Require(c.Rounds >= 0 && c.Players is >= 0 and <= 8 && !(c.Solo && c.Players > 1), $"{where}: a condition makes no sense");
                Require(!c.Region || Regions is { Count: > 0 }, $"{where}: the season has no regions");
                Require(!c.Different || c.Type == "dungeons", $"{where}: only dungeons can be different ones");
                Require(what != "daily" || c.Type != "dailies", $"{where}: a daily challenge cannot count the daily ones");
            }
        }

        private static void Require(bool holds, string what)
        {
            if (!holds) throw new InvalidDataException($"The season makes no sense: {what}.");
        }
    }
}
