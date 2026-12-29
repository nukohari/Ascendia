using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// When the balance file gives an Ascended Dofus other figures, those that players already have take the new ones of the
    /// rank they are at. An item carries its own figures and its rank is read from them, so without this it would keep the old
    /// ones and count as another rank.
    /// </summary>
    /// <remarks>The world remembers the figures its Dofus were made with (AscendiaDofusFigures), so each change is made once.</remarks>
    public static class DofusRefit
    {
        /// <summary>At startup, before anybody plays.</summary>
        public static void Run()
        {
            using var db = AscendiaStore.Open();
            int changed = Run(db, AscendiaBalance.Current.Forge.Dofus);
            if (changed > 0) Console.WriteLine($"[Ascendia] {changed} Ascended Dofus brought to the present figures of their rank.");
        }

        internal static int Run(SqliteConnection db, IReadOnlyList<AscendedDofus> all)
        {
            using var transaction = db.BeginTransaction(deferred: false);
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            var item = command.Parameters.Add("$item", SqliteType.Integer);
            var text = command.Parameters.Add("$text", SqliteType.Text);
            var row = command.Parameters.Add("$row", SqliteType.Integer);
            text.Value = "";
            row.Value = 0;
            int changed = 0;
            foreach (var dofus in all)
            {
                item.Value = dofus.Item;
                string now = JsonSerializer.Serialize(dofus.Ranks.Select(r => r.Gives));
                command.CommandText = "SELECT Ranks FROM AscendiaDofusFigures WHERE Item = $item;";
                string? was = command.ExecuteScalar() as string;
                if (was == now) continue;
                if (was != null)
                {
                    var before = JsonSerializer.Deserialize<List<Dictionary<string, int>>>(was)!.Select(g => AscendedForge.Effects(new DofusRank(g))).ToList();
                    foreach (string table in Tables(command))
                    {
                        var found = new List<(long Row, string Effects)>();
                        command.CommandText = $"SELECT rowid, Effects FROM {table} WHERE Gid = $item AND Effects IS NOT NULL;";
                        using (var reader = command.ExecuteReader())
                            while (reader.Read()) found.Add((reader.GetInt64(0), reader.GetString(1)));
                        foreach (var (id, effects) in found)
                        {
                            if (Refitted(Equipment.ParseEffects(effects), before, dofus) is not { } made) continue;
                            row.Value = id;
                            text.Value = Forgemagic.Serialize(made);
                            command.CommandText = $"UPDATE {table} SET Effects = $text WHERE rowid = $row;";
                            changed += command.ExecuteNonQuery();
                        }
                    }
                }
                text.Value = now;
                command.CommandText = "INSERT INTO AscendiaDofusFigures (Item, Ranks) VALUES ($item, $text) ON CONFLICT (Item) DO UPDATE SET Ranks = excluded.Ranks;";
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            return changed;
        }

        /// <summary>An item's effects with the present figures of its rank; null when it had none. What is not the rank's, like the mark that binds it, stays.</summary>
        private static List<Equipment.ItemEffect>? Refitted(IReadOnlyList<Equipment.ItemEffect> effects, IReadOnlyList<List<Equipment.ItemEffect>> before, AscendedDofus dofus)
        {
            int rank = AscendedForge.RankIn(before, effects);
            if (rank == 0) return null;
            var gives = AscendedForge.Effects(dofus.Ranks[Math.Min(rank, dofus.Ranks.Count) - 1]);
            var ranks = before[rank - 1].Concat(gives).Select(e => e.Effect).ToHashSet();
            return gives.Concat(effects.Where(e => !ranks.Contains(e.Effect))).ToList();
        }

        /// <summary>Wherever this world keeps items: bags, banks, chests, the marketplace. Not what was sold long ago.</summary>
        private static List<string> Tables(SqliteCommand command)
        {
            var tables = new List<string>();
            command.CommandText = "SELECT m.name FROM sqlite_master m WHERE m.type = 'table' AND m.name <> 'MarketplaceHistory' " +
                "AND EXISTS (SELECT 1 FROM pragma_table_info(m.name) WHERE name = 'Gid') AND EXISTS (SELECT 1 FROM pragma_table_info(m.name) WHERE name = 'Effects');";
            using var reader = command.ExecuteReader();
            while (reader.Read()) tables.Add(reader.GetString(0));
            return tables;
        }
    }
}
