using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The dungeons whose way in asked for more than their key: their guardian also stands where anybody gets to
    /// (content/ascendia/open_dungeons.json; owner, 2026-12-28).
    /// </summary>
    public static class OpenDungeons
    {
        public const string File = "ascendia/open_dungeons.json";

        internal sealed record Doorstep(int Dungeon, int Npc, long Map, int Cell, int Orientation, bool OwnExit = false, int[]? ExitFor = null);
        /// <summary>What a guardian says on a map, by the message's id, what he can be answered, by the reply's, and the dungeon whose shut door a reply is for.</summary>
        internal sealed record Talk(int Npc, long Map, Dictionary<long, string> Says, Dictionary<long, string> Answers, Dictionary<long, int>? Shut = null);
        private sealed record Listing(List<Doorstep> Doorsteps, List<Talk>? Talks = null);

        private static readonly JsonSerializerOptions Json = new()
        {
            PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        };

        private static Lazy<IReadOnlyList<Doorstep>> _all = new(() => Read().Doorsteps);
        private static readonly Lazy<IReadOnlyList<Talk>> Talks = new(() => Read().Talks ?? []);

        internal static IReadOnlyList<Doorstep> All => _all.Value;

        /// <summary>The dungeons that NPC keeps on that map, away from their own door.</summary>
        internal static IEnumerable<int> KeptBy(int npc, long map) => All.Where(d => d.Map == map && d.Npc == npc).Select(d => d.Dungeon);

        /// <summary>The map that dungeon's guardian also stands on, or 0.</summary>
        internal static long MapOf(int dungeon) => All.FirstOrDefault(d => d.Dungeon == dungeon)?.Map ?? 0;

        /// <summary>Where that dungeon lets out: before its guardian's second place, or 0 for its own way out.</summary>
        internal static long WayOut(int dungeon)
            => All.FirstOrDefault(d => d.Dungeon == dungeon) is { OwnExit: false } row && MapManager.GetMapInfo(row.Map) != null ? row.Map : 0;

        /// <summary>The room past the boss that a quest of somebody in the winning team needs, or 0.</summary>
        internal static long QuestExit(DungeonManager.Dungeon dungeon, FightInstance? fight)
            => fight != null && All.FirstOrDefault(d => d.Dungeon == dungeon.Id)?.ExitFor is { } quests
               && ShortDungeons.QuestsOf(fight, quests).Count > 0 ? dungeon.ExitMapId : 0;

        /// <summary>The guardians to place beside the original game's, one for all the dungeons he keeps on a map.</summary>
        internal static IEnumerable<Doorstep> Guardians => All.DistinctBy(d => (d.Npc, d.Map));

        /// <summary>That question as the guardian puts it, for AscendiaTalk.cs of JondoFix; a reply without words of ours keeps the client's.</summary>
        internal static Protocol.Game.NpcDialogQuestionEvent InHisWords(int npc, long map, Protocol.Game.NpcDialogQuestionEvent question)
            => Talks.Value.FirstOrDefault(t => t.Npc == npc && t.Map == map) is { } talk && talk.Says.TryGetValue(question.MessageId, out string? says)
                ? question with { DialogParams = [says, .. question.VisibleReplies.Where(r => talk.Answers.ContainsKey(r.ReplyId)).Select(r => $"{r.ReplyId}={talk.Answers[r.ReplyId]}")] }
                : question;

        /// <summary>Whether that reply of his is only for who cannot open its dungeon, and the character of the session can. By the map: his replies are worked out before he counts as the one spoken to.</summary>
        internal static bool OpensInstead(Network.GameSession session, long map, long reply)
            => Talks.Value.FirstOrDefault(t => t.Map == map && t.Shut?.ContainsKey(reply) == true)?.Shut is { } shut && shut.TryGetValue(reply, out int dungeon)
               && !Handlers.DungeonHandler.NeitherKeyNorKeyring(session, dungeon);

        private static Listing Read()
        {
            string path = Paths.ContentFile(File);
            try { return System.IO.File.Exists(path) ? ParseAll(System.IO.File.ReadAllText(path)) : new([]); }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[Ascendia] {File} could not be read, so those dungeons keep only their own door: {ex.Message}");
                return new([]);
            }
        }

        internal static IReadOnlyList<Doorstep> Parse(string text) => ParseAll(text).Doorsteps;

        private static Listing ParseAll(string text) => JsonSerializer.Deserialize<Listing>(text, Json) is { Doorsteps: not null } listing ? listing : new([]);

        internal static void UseForTests(IReadOnlyList<Doorstep>? rows)
            => _all = rows == null ? new(() => Read().Doorsteps) : new(() => rows);
    }
}
