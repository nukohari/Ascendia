using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Gear from any monster, one of the server's settings (off by default): every monster beaten gets
    /// one roll for one piece picked at random around its level, at the chance of the piece's own level.
    /// </summary>
    /// <remarks>
    /// Gear is what gives characteristics when worn: equipment and weapons, trophies, dofus,
    /// prysmaradites, pets and petsmounts. Not cosmetics, not the mounts that are bred, not the tools and
    /// toys worn for a quest, and nothing kept for somebody in particular (ItemCriteria.IsReserved).
    /// The server's drop bonus does not multiply these chances; prospecting, the challenges and the
    /// Almanax raise them as they do any drop.
    /// </remarks>
    public static class GearDrops
    {
        /// <summary>How far a piece's level may be from the monster's.</summary>
        public const int LevelWindow = 10;

        // Super types of the client's item types: the equipment slots, pets and mounts, dofus and trophies.
        private static readonly HashSet<int> Families = new() { 1, 2, 3, 4, 5, 7, 10, 11, 12, 13 };
        // Tools, pickaxes and the capture toys; then the three kinds of mount that are bred.
        private static readonly HashSet<int> NotGear = new() { 20, 21, 114, 331, 332, 333 };
        private const int Etheral = 16;

        /// <summary>A piece that can drop.</summary>
        public readonly record struct Piece(int Gid, int Level);

        private static readonly object _lock = new();
        private static List<Piece>? _pieces;

        internal static IReadOnlyList<Piece> Pieces
        {
            get { lock (_lock) return _pieces ??= Read(); }
        }

        /// <summary>For the tests: the pieces to drop from, or null for the database's.</summary>
        internal static void UseForTests(IEnumerable<Piece>? pieces)
        {
            lock (_lock) _pieces = pieces?.ToList();
        }

        /// <summary>The chance set for a piece of this level, in percent.</summary>
        public static double ChanceFor(int itemLevel, ServerSettings settings) => itemLevel switch
        {
            <= 20 => settings.GearDropPercentTo20,
            <= 50 => settings.GearDropPercentTo50,
            <= 100 => settings.GearDropPercentTo100,
            <= 150 => settings.GearDropPercentTo150,
            _ => settings.GearDropPercentTo200,
        };

        /// <summary>
        /// One monster's roll: the piece it drops, or null. <paramref name="raised"/> puts on the chance
        /// what the fight adds to it (prospecting, challenges, Almanax).
        /// </summary>
        public static int? Roll(int monsterLevel, ServerSettings settings, Func<double, double> raised, Random dice)
        {
            var pieces = Pieces;
            if (pieces.Count == 0) return null;
            // Monsters past the last item level drop the last level's pieces.
            int level = Math.Min(monsterLevel, pieces.Max(p => p.Level));
            var near = pieces.Where(p => Math.Abs(p.Level - level) <= LevelWindow).ToList();
            if (near.Count == 0) return null;
            var piece = near[dice.Next(near.Count)];
            return dice.NextDouble() * 100.0 < raised(ChanceFor(piece.Level, settings)) ? piece.Gid : null;
        }

        /// <summary>Whether an item type is gear.</summary>
        internal static bool IsGear(int type)
            => !NotGear.Contains(type) && RandomLoot.FamilyOf(type) is int family && Families.Contains(family)
               && RandomLoot.RarityOf(type, 0) != RandomLoot.Rarity.Cosmetic;

        private static List<Piece> Read()
        {
            var pieces = new List<Piece>();
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                // Only items with a name: a nameless one is a leftover the client cannot show.
                command.CommandText = "SELECT it.Id, it.Type, it.Data FROM ItemTemplates it " +
                                      "WHERE EXISTS (SELECT 1 FROM Translations t WHERE t.Key = CAST(it.NameId AS TEXT));";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    if (!IsGear(reader.GetInt32(1))) continue;
                    using var doc = JsonDocument.Parse(reader.GetString(2));
                    var data = doc.RootElement;
                    if (data.TryGetProperty("m_flags", out var flags) && (flags.GetInt32() & Etheral) != 0) continue;
                    string criterion = data.TryGetProperty("criterions", out var c) && c.ValueKind == JsonValueKind.String
                        ? c.GetString() ?? "" : "";
                    if (ItemCriteria.IsReserved(criterion)) continue;
                    // A piece with no line gives nothing: worn-out props and wedding clothes.
                    if (!HasEffects(data)) continue;
                    pieces.Add(new Piece(reader.GetInt32(0), data.TryGetProperty("level", out var l) ? l.GetInt32() : 1));
                }
                Console.WriteLine($"[GearDrops] {pieces.Count} pieces of gear can drop.");
            }
            catch (Exception ex) when (ex is SqliteException or JsonException)
            {
                Console.WriteLine($"[GearDrops] Could not read the gear: {ex.Message}");
            }
            return pieces;
        }

        private static bool HasEffects(JsonElement data)
        {
            if (!data.TryGetProperty("possibleEffects", out var effects)) return false;
            if (effects.ValueKind == JsonValueKind.Object && effects.TryGetProperty("Array", out var array)) effects = array;
            return effects.ValueKind == JsonValueKind.Array && effects.GetArrayLength() > 0;
        }
    }
}
