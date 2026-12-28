using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>A map whose ground is a picture of Ascendia's own, and the cells that can be walked on there.</summary>
    /// <param name="ZaapCell">Where its zaap stands; 0 for a map without one.</param>
    /// <param name="ZaapSubArea">The subarea the list of zaaps names it by, whose name JondoFix writes.</param>
    /// <param name="Private">Whether each player is alone there, in a copy of their own.</param>
    public sealed record AscendiaGround(string Name, long Map, string Picture, int Arrive, IReadOnlySet<int> Walk, int ZaapCell = 0, int ZaapSubArea = 0, bool Private = false);

    /// <summary>
    /// The maps drawn for Ascendia (content/ascendia/grounds.json). JondoFix draws their pictures (AscendiaGrounds.cs there).
    /// The client still has the cells of its own map, so a walk that leaves the picture's ground is refused here.
    /// </summary>
    public static class AscendiaGrounds
    {
        public const string File = "ascendia/grounds.json";

        /// <summary>Where .island is written from, and where it leads back to.</summary>
        internal const long Zaap = 191105026;
        private const int BesideZaap = 260;

        private static readonly object Gate = new();
        private static IReadOnlyList<AscendiaGround> _grounds = [];
        private static DateTime _readAt;

        public static AscendiaGround? Of(long map) => Current.FirstOrDefault(g => g.Map == map);

        /// <summary>Whether that cell is off the ground of a map that has one of these.</summary>
        public static bool IsOff(long map, int cell) => Of(map) is { } ground && !ground.Walk.Contains(cell);

        /// <summary>Whether each player has that map alone (owner, 2026-12-28): nobody else is seen, heard, or reached there.</summary>
        internal static bool IsPrivate(long map) => Of(map) is { Private: true };

        /// <summary>Whose copy of a private map a character stands in: its own, or that of the player it follows as a hero.</summary>
        internal static long OwnerOf(SessionState state) => CompanionSessions.Policy?.Find(state.CharacterId)?.ControllerId ?? state.CharacterId;

        /// <summary>Whether two characters on the same map are in two copies of it, so that neither can reach the other.</summary>
        internal static bool Apart(SessionState one, SessionState other)
            => one.MapId == other.MapId && OwnerOf(one) != OwnerOf(other) && IsPrivate(one.MapId);

        /// <summary>The ones with a zaap, which every character knows.</summary>
        internal static IEnumerable<AscendiaGround> WithZaap => Current.Where(g => g.ZaapCell > 0);

        /// <summary>
        /// A ground's zaap for whoever asks what zaap a map has. It is one of Ascendia's characters and no element of the client's
        /// map, so it is never declared to the client: a click on it comes to AscendiaCharacters.
        /// </summary>
        internal static Interactives.Element ZaapOf(long map) => Of(map) is { ZaapCell: > 0 } ground ? new Interactives.Element(ZaapElement, ground.ZaapCell, 0) : default;

        private const int ZaapElement = 960_000_000;

        /// <summary>.island: from the Astrub zaap to the tutorial island, and back.</summary>
        internal static string Island(ModCommandRequest request)
        {
            if (Current.FirstOrDefault() is not { } island) return "There is no island on this server.";
            if (SessionRegistry.FindByCharacter(request.CharacterId) is not { } me) return "";
            if (me.State.IsInFight) return "You cannot leave during a fight.";
            if (AscendiaTutorial.HoldNotice(me) is { } hold) return hold;
            bool there = me.State.MapId == island.Map;
            if (!there && me.State.MapId != Zaap) return "Go to the Astrub zaap first, then write .island.";
            // A command runs in its character's own turn.
            int landed = TeleportHandler.ToMapAsync(me, there ? Zaap : island.Map, there ? BesideZaap : island.Arrive).GetAwaiter().GetResult();
            if (landed < 0) return "The map could not be loaded.";
            return there ? "" : "Write .island again to go back to the Astrub zaap.";
        }

        /// <summary>
        /// The home button: to the island from wherever the character is. It goes back out by the island's zaap, which is free.
        /// Not out of a fight, an exchange or a conquest war, nor for a prisoner; why is told in the chat.
        /// </summary>
        /// <returns>What to tell the player as well; empty when there is nothing.</returns>
        internal static async Task<string> HomeAsync(GameSession me)
        {
            using var scope = SessionContext.Push(me);
            var island = WithZaap.FirstOrDefault();
            string? why = island == null ? "There is no island on this server."
                : me.State.IsInFight || me.State.FightId != 0 || me.State.SpectatingFightId != 0 ? "You cannot leave during a fight."
                : me.State.MapId == island.Map ? AscendiaTutorial.HoldNotice(me) ?? "You are on the island. Its zaap takes you back out into the world, for free."
                : AscensionShards.Hindrance(me);
            if (why != null)
            {
                await Counter.SayAsync(me, why);
                return why;
            }
            if (await ConquestHandler.HoldsInAsync(me, ConquestHandler.NoTeleportInAWar)) return "";
            if (me.State.OpenActorDialogue != 0 || me.State.LastNpcReplies.Count > 0)
            {
                me.State.OpenActorDialogue = 0;
                me.State.LastNpcReplies = [];
                await NpcHandler.CloseAsync(me);
            }
            await TeleportHandler.ToMapAsync(me, island!.Map, island.Arrive);
            return "";
        }

        /// <summary>The file as it is now; none without it, and the last good ones while it cannot be read.</summary>
        private static IReadOnlyList<AscendiaGround> Current
        {
            get
            {
                string path = Paths.ContentFile(File);
                var written = System.IO.File.Exists(path) ? System.IO.File.GetLastWriteTimeUtc(path) : default;
                lock (Gate)
                {
                    if (written == _readAt) return _grounds;
                    _readAt = written;
                    try { _grounds = written == default ? [] : Parse(System.IO.File.ReadAllText(path)); }
                    catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException or FormatException)
                    {
                        Console.WriteLine($"[Ascendia] {File} could not be read: {ex.Message}");
                    }
                    return _grounds;
                }
            }
        }

        internal static IReadOnlyList<AscendiaGround> Parse(string text)
        {
            using var doc = JsonDocument.Parse(text);
            var grounds = new List<AscendiaGround>();
            foreach (var row in doc.RootElement.GetProperty("grounds").EnumerateArray())
            {
                var walk = row.GetProperty("walk").EnumerateArray().SelectMany(Cells).ToHashSet();
                var ground = new AscendiaGround(row.GetProperty("name").GetString()!, row.GetProperty("map").GetInt64(),
                    row.GetProperty("picture").GetString()!, row.GetProperty("arrive").GetInt32(), walk,
                    row.TryGetProperty("zaap", out var zaap) ? zaap.GetProperty("cell").GetInt32() : 0,
                    row.TryGetProperty("zaap", out zaap) ? zaap.GetProperty("subArea").GetInt32() : 0,
                    row.TryGetProperty("private", out var own) && own.GetBoolean());
                if (walk.Any(cell => cell is < 0 or > 559) || !walk.Contains(ground.Arrive))
                    throw new JsonException($"{ground.Name} has a cell out of range, or its arrival is not on its ground.");
                grounds.Add(ground);
            }
            return grounds;
        }

        /// <summary>A cell, or "a-b" for every cell from a to b.</summary>
        private static IEnumerable<int> Cells(JsonElement entry)
        {
            if (entry.ValueKind == JsonValueKind.Number) return [entry.GetInt32()];
            var ends = entry.GetString()!.Split('-').Select(int.Parse).ToArray();
            if (ends.Length != 2 || ends[1] < ends[0]) throw new JsonException($"\"{entry}\" is not a range of cells.");
            return Enumerable.Range(ends[0], ends[1] - ends[0] + 1);
        }
    }
}
