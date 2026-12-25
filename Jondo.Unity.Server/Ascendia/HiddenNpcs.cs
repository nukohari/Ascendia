using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The original game's NPCs that Ascendia does not show (content/ascendia/hidden_npcs.json). What they do stays in
    /// place: a line taken out of the file brings its NPC back at the next start.
    /// </summary>
    public static class HiddenNpcs
    {
        public const string File = "ascendia/hidden_npcs.json";

        internal sealed record Row(long Map, int Npc);
        private sealed record Listing(List<Row> Hidden);

        private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
        private static HashSet<Row> _rows = [];

        public static bool Hides(long map, int npc) => _rows.Contains(new Row(map, npc));

        /// <summary>With the NPCs' placements, at startup. Without the file, or with one that cannot be read, all are shown.</summary>
        public static void Load()
        {
            string path = Paths.ContentFile(File);
            try { _rows = System.IO.File.Exists(path) ? Parse(System.IO.File.ReadAllText(path)) : []; }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                _rows = [];
                Console.WriteLine($"[Ascendia] {File} could not be read, so no NPC is hidden: {ex.Message}");
            }
            if (_rows.Count > 0) Console.WriteLine($"[Ascendia] {_rows.Count} NPC(s) of the original game hidden.");
        }

        internal static HashSet<Row> Parse(string text) => (JsonSerializer.Deserialize<Listing>(text, Json)?.Hidden ?? []).ToHashSet();

        internal static void UseForTests(IEnumerable<Row> rows) => _rows = rows.ToHashSet();
    }
}
