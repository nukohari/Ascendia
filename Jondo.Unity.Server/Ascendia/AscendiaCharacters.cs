using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// What a character says when it is talked to: one of its template's messages, and its replies, with the words shown in
    /// their place.
    /// </summary>
    public sealed record CharacterTalk(int Message, string Text, IReadOnlyList<CharacterReply> Replies);

    /// <param name="Trade">Whether it opens the character's trade; otherwise it only ends the talk.</param>
    public sealed record CharacterReply(int Id, string Text, bool Trade = false);

    /// <summary>A character drawn for Ascendia: the NPC that stands for it. Its picture is JondoFix's affair.</summary>
    /// <param name="Role">Its part in the tutorial (AscendiaTutorial), whose words (TutorialWords) are shown in place of its template's Messages and Replies.</param>
    /// <param name="Rooms"><see cref="AscendiaCharacters.Bosses"/> for one that stands in every boss's room, instead of on its Map.</param>
    /// <param name="Cells">For one with Rooms: the cell on a map where the one chosen for it (<see cref="BossRooms"/>) does not suit.</param>
    public sealed record AscendiaCharacter(string Name, long Map, int Cell, int Orientation, int Npc, int NameId, string Look, string? Trades = null, CharacterTalk? Talk = null,
        string? Role = null, IReadOnlyList<int>? Messages = null, IReadOnlyList<int>? Replies = null,
        string? Rooms = null, IReadOnlyDictionary<long, int>? Cells = null)
    {
        /// <summary>Its actor's id, by its place in the file, as JondoFix counts it.</summary>
        public long ContextId { get; init; }

        /// <summary>Whether it trades Ascension Shards for the next ones.</summary>
        public bool TradesShards => Trades == ShardTrade.Key;

        /// <summary>Whether it sells for kamas what content/npcs/shops.json has for its template, in the game's own shop.</summary>
        public bool Sells => Trades == AscendiaCharacters.Shop;
    }

    /// <summary>
    /// The characters drawn for Ascendia (content/ascendia/characters.json), each an NPC actor on its map that JondoFix
    /// draws the picture of (AscendiaCharacters.cs there). What one trades is a Counter, and who has a talk can be talked to; the others only stand.
    /// </summary>
    public static class AscendiaCharacters
    {
        public const string File = "ascendia/characters.json";

        /// <summary>Their actor ids go down from one below it, apart from the statues' (-970000) and the prisms' (-900000).</summary>
        public const long ContextBase = -960000;

        /// <summary>What "trades" says of one with a shop, and "rooms" of one in every boss's room.</summary>
        public const string Shop = "kamas", Bosses = "bosses";

        private sealed record Cast(List<AscendiaCharacter> Characters);

        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
        private static readonly object Gate = new();
        private static IReadOnlyList<AscendiaCharacter> _characters = [];
        private static DateTime _readAt;

        private static IReadOnlyList<AscendiaCharacter>? _forTests;

        /// <summary>These in place of the file's; null gives the file's back.</summary>
        internal static void UseForTests(IReadOnlyList<AscendiaCharacter>? characters) { lock (Gate) _forTests = characters; }

        public static IEnumerable<AscendiaCharacter> OnMap(long map)
            => Current.Select(c => c.Rooms == null ? c : InRoom(c, map)).OfType<AscendiaCharacter>().Where(c => c.Map == map);

        /// <summary>One of every boss's room as it stands in that one; null anywhere else. Its actor's id is the same in all of them.</summary>
        private static AscendiaCharacter? InRoom(AscendiaCharacter character, long map)
            => !BossRooms.Is(map) ? null
             : (character.Cells?.TryGetValue(map, out int own) == true ? own : BossRooms.CellOf(map)) is >= 0 and var cell ? character with { Map = map, Cell = cell } : null;

        /// <summary>The one a click is on; null when it is none of them.</summary>
        public static AscendiaCharacter? Find(long map, long contextId) => OnMap(map).FirstOrDefault(c => c.ContextId == contextId);

        /// <summary>One of its actions chosen: its trade, or the talk that leads to it.</summary>
        internal static async Task InteractAsync(GameSession session, AscendiaCharacter character, int action)
        {
            if (character.Role != null) await AscendiaTutorial.TalkAsync(session, character);
            else if (action == Npcs.Talk && character.Talk is { } talk)
            {
                if (session.State.IsInFight) return;
                session.State.OpenActorDialogue = character.ContextId;
                await session.SendAsync(new NpcDialogCreationEvent(character.Map, checked((int)character.ContextId)));
                await session.SendAsync(Question(talk.Message, talk.Text, talk.Replies.Select(r => (r.Id, r.Text)).ToList()));
            }
            else if (character.Sells)
            {
                if (!session.State.IsInFight) await NpcHandler.OpenShopAsync(session, character.ContextId, character.Npc);
            }
            else if (Counter.Of(character.Trades) is { } counter) await counter.OpenAsync(session, character);
        }

        /// <summary>
        /// Something said and its replies. The client only has its templates' words, so the ones to show go as the question's
        /// parameters: what is said, and "id=words" for each reply. JondoFix puts them in the window (AscendiaTalk.cs).
        /// </summary>
        internal static NpcDialogQuestionEvent Question(int message, string says, IReadOnlyList<(int Id, string Text)> replies)
            => new(message, replies.Select(r => new VisibleReply(r.Id, [])).ToArray(), [says, .. replies.Select(r => $"{r.Id}={r.Text}")]);

        /// <summary>A reply to the character being talked to: the talk ends, and its trade opens if that was the reply. False when it is none of these.</summary>
        internal static async Task<bool> ReplyAsync(GameSession session, long reply)
        {
            if (session.State.OpenActorDialogue != 0 && Find(session.State.MapId, session.State.OpenActorDialogue) is { Role: not null } guide)
                return await AscendiaTutorial.ReplyAsync(session, guide, reply);
            if (session.State.OpenActorDialogue == 0 || Find(session.State.MapId, session.State.OpenActorDialogue) is not { Talk: { } talk } character
                || talk.Replies.FirstOrDefault(r => r.Id == reply) is not { } chosen) return false;
            session.State.OpenActorDialogue = 0;
            await NpcHandler.CloseAsync(session);
            if (chosen.Trade && character.Sells) await NpcHandler.OpenShopAsync(session, character.ContextId, character.Npc);
            else if (chosen.Trade && Counter.Of(character.Trades) is { } counter) await counter.OpenAsync(session, character);
            return true;
        }

        /// <summary>The first of them that trades Ascension Shards; null without one.</summary>
        public static AscendiaCharacter? ShardTrader => Current.FirstOrDefault(c => c.TradesShards);

        /// <summary>The file as it is now; none without it, and the last good ones while it cannot be read.</summary>
        private static IReadOnlyList<AscendiaCharacter> Current
        {
            get
            {
                string path = Paths.ContentFile(File);
                var written = System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTimeUtc(path) : default;
                lock (Gate)
                {
                    if (_forTests != null) return _forTests;
                    if (written == _readAt) return _characters;
                    _readAt = written;
                    try { _characters = written == default ? [] : Parse(System.IO.File.ReadAllText(path)); }
                    catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                    {
                        Console.WriteLine($"[Ascendia] {File} could not be read: {ex.Message}");
                    }
                    return _characters;
                }
            }
        }

        internal static IReadOnlyList<AscendiaCharacter> Parse(string text)
        {
            var characters = JsonSerializer.Deserialize<Cast>(text, Json)?.Characters ?? [];
            // One that could not be sent would keep its whole map from loading.
            foreach (var c in characters)
                if (string.IsNullOrWhiteSpace(c.Name) || c.Cell is < 0 or > 559 || c.Orientation is < 0 or > 7 || c.Npc <= 0 || c.Trades != null && !c.Sells && Counter.Of(c.Trades) == null
                    || c.Rooms is not (null or Bosses) || c.Cells?.Values.Any(cell => cell is < 0 or > 559) == true)
                    throw new JsonException($"{c.Name} has something missing or out of range.");
                else if (c.Talk is { } talk && (talk.Message <= 0 || talk.Replies is not { Count: > 0 } || string.IsNullOrWhiteSpace(talk.Text) || talk.Replies.Any(r => r.Id <= 0 || string.IsNullOrWhiteSpace(r.Text) || r.Trade && c.Trades == null)))
                    throw new JsonException($"{c.Name} has a talk that cannot be had.");
                else if (c.Role is not (null or AscendiaTutorial.Zaap) && (c.Messages is not { Count: > 1 } || c.Replies is not { Count: > 1 } || c.Messages.Concat(c.Replies).Any(id => id <= 0)))
                    throw new JsonException($"{c.Name} has a part in the tutorial and nothing to say.");
            return characters.Select((c, place) => c with { ContextId = ContextBase - 1 - place }).ToList();
        }
    }
}
