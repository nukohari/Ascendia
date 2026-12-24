using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>A map whose ground is a picture of Ascendia's own, and the cells that can be walked on there.</summary>
    public sealed record AscendiaGround(string Name, long Map, string Picture, int Arrive, IReadOnlySet<int> Walk);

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

        /// <summary>.island: from the Astrub zaap to the tutorial island, and back.</summary>
        internal static string Island(ModCommandRequest request)
        {
            if (Current.FirstOrDefault() is not { } island) return "There is no island on this server.";
            if (SessionRegistry.FindByCharacter(request.CharacterId) is not { } me) return "";
            if (me.State.IsInFight) return "You cannot leave during a fight.";
            bool there = me.State.MapId == island.Map;
            if (!there && me.State.MapId != Zaap) return "Go to the Astrub zaap first, then write .island.";
            // A command runs in its character's own turn.
            int landed = TeleportHandler.ToMapAsync(me, there ? Zaap : island.Map, there ? BesideZaap : island.Arrive).GetAwaiter().GetResult();
            if (landed < 0) return "The map could not be loaded.";
            return there ? "" : "Write .island again to go back to the Astrub zaap.";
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
                    row.GetProperty("picture").GetString()!, row.GetProperty("arrive").GetInt32(), walk);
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
