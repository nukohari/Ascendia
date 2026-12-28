using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>One world difficulty: what it multiplies, and its chance of extra shards in percent.</summary>
    public sealed record Difficulty(string Id, string Name, double Life, double Damage, double Experience, double ExtraShardChance);

    /// <summary>
    /// Ascendia's balance figures: content/ascendia/balance.json, with the operator's own
    /// config/ascendia_balance.json on top. The second only holds what it changes: objects are merged
    /// key by key, and a list replaces the whole list. Read once per run; see BALANCE_CONFIG.md.
    /// </summary>
    public sealed class AscendiaBalance
    {
        public const string File = "ascendia/balance.json";
        public const string OverrideFile = "ascendia_balance.json";

        /// <summary>The level a character's ordinary progression ends at.</summary>
        public int MaximumRegularLevel { get; init; } = 200;

        /// <summary>What the levels after that one cost.</summary>
        public AscensionCurve Ascension { get; init; } = new(0, 0, 0);

        /// <summary>The world difficulties, weakest first. The first is where everybody starts.</summary>
        public IReadOnlyList<Difficulty> Difficulties { get; init; } = [];

        /// <summary>What the dungeons pay more to those who play them together, fewest players first.</summary>
        public IReadOnlyList<DungeonGroup> DungeonGroups { get; init; } = [];

        /// <summary>The Ascended Monsters: rarities, how often each appears, and what their modifiers do.</summary>
        public AscendedFigures AscendedMonsters { get; init; } = new();

        /// <summary>Spell Ascension: the slots of a spell, the enhancements and what they cost.</summary>
        public SpellAscensionFigures SpellAscension { get; init; } = new();

        /// <summary>The Ascended Forge: recipes, Ascended Dofus and their ranks, and the gifts of the tutorial.</summary>
        public ForgeFigures Forge { get; init; } = new();

        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
        private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        private static AscendiaBalance? _current;

        public static AscendiaBalance Current => _current ??= Load();

        /// <summary>For the tests: the figures to run with, or null for the files'.</summary>
        internal static void UseForTests(AscendiaBalance? balance) => _current = balance;

        /// <summary>Reads the files at startup, so a mistake in them stops the server instead of the first fight.</summary>
        public static void Initialize()
        {
            _current = Load();
            Console.WriteLine($"[Ascendia] Balance read: {_current.Difficulties.Count} world difficulties.");
        }

        private static AscendiaBalance Load()
        {
            string changes = Path.Combine(Path.GetDirectoryName(Paths.ServerSettingsFile)!, OverrideFile);
            return Parse(System.IO.File.ReadAllText(Paths.ContentFile(File)),
                         System.IO.File.Exists(changes) ? System.IO.File.ReadAllText(changes) : null);
        }

        internal static AscendiaBalance Parse(string shipped, string? changes = null)
        {
            var root = JsonNode.Parse(shipped, documentOptions: Lenient)!.AsObject();
            if (changes != null) Merge(root, JsonNode.Parse(changes, documentOptions: Lenient)!.AsObject());
            var balance = root.Deserialize<AscendiaBalance>(Json)!;
            balance.Check();
            return balance;
        }

        private static void Merge(JsonObject into, JsonObject changes)
        {
            foreach (var (key, value) in changes)
            {
                if (into[key] is JsonObject inner && value is JsonObject more) Merge(inner, more);
                else into[key] = value?.DeepClone();
            }
        }

        private void Check()
        {
            Require(MaximumRegularLevel is >= 1 and <= 200, "maximumRegularLevel must be from 1 to 200");
            Require(Difficulties.Count > 0, "there must be at least one difficulty");
            Require(Difficulties.Select(d => d.Id.ToLowerInvariant()).Distinct().Count() == Difficulties.Count, "two difficulties share an id");
            Require(Ascension is { MaximumLevel: >= 0, FirstLevelExperience: >= 0, GrowthPercent: >= 0 }, "the ascension figures cannot be negative");
            foreach (var d in Difficulties)
                Require(d.Id.Length > 0 && d.Name.Length > 0 && d.Life > 0 && d.Damage > 0 && d.Experience >= 0 && d.ExtraShardChance >= 0,
                    $"difficulty \"{d.Id}\" has a figure out of range");
            Require(DungeonGroups.Zip(DungeonGroups.Skip(1)).All(p => p.First.Players < p.Second.Players), "dungeonGroups must go from fewest players to most");
            foreach (var g in DungeonGroups)
                Require(g.Name?.Length > 0 && g.Players >= 1 && g.Experience is >= 0 and <= 1000 && g.Drops is >= 0 and <= 1000, $"dungeon group \"{g.Name}\" has a figure out of range");
            AscendedMonsters.Check(Require);
            SpellAscension.Check(Require, AscendedMonsters);
            Forge.Check(Require, AscendedMonsters, SpellAscension);
        }

        private static void Require(bool holds, string what)
        {
            if (!holds) throw new InvalidDataException($"Ascendia's balance files: {what}.");
        }
    }
}
