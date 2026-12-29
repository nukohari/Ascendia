using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>Ascended Dofus that players have follow the balance file when their figures change.</summary>
public sealed class DofusRefitTests
{
    private const int Infernal = 21840;

    [Fact]
    public void Those_made_before_take_the_new_figures_of_their_own_rank_once()
    {
        using var db = World();
        // Ranks I and II of the first figures, one bound, one in the bank; another item; and one that reaches no rank.
        Sql(db, $"INSERT INTO CharacterItems (Uid, Gid, Effects) VALUES (1, {Infernal}, '{Of(1)}'), (2, {Infernal}, '{Of(2, bound: true)}'), (3, 100, '{Of(1)}'), (4, {Infernal}, '[[125,5,0,0]]');");
        Sql(db, $"INSERT INTO BankItems (Uid, Gid, Effects) VALUES (5, {Infernal}, '{Of(5)}');");
        // Twice as much: what rank II was is now what rank I is, and it must not be taken for it.
        var twice = new[] { Dofus(2) };
        Assert.Equal(3, DofusRefit.Run(db, twice));
        Assert.Equal([Of(1, 2), Of(2, 2, true), Of(1), "[[125,5,0,0]]"], Kept(db, "CharacterItems"));
        Assert.Equal([Of(5, 2)], Kept(db, "BankItems"));
        Assert.Equal(0, DofusRefit.Run(db, twice));
        // Down again, and up to figures of another shape.
        Assert.Equal(3, DofusRefit.Run(db, [Dofus(1)]));
        Assert.Equal([Of(5)], Kept(db, "BankItems"));
        Assert.Equal(3, DofusRefit.Run(db, [new(Infernal, "Infernal Dofus", [new(new Dictionary<string, int> { ["vitality"] = 300 })])]));
        Assert.Equal(["[[125,300,0,0]]", "[[125,300,0,0],[981,0,0,0]]", Of(1), "[[125,5,0,0]]"], Kept(db, "CharacterItems"));
    }

    [Fact]
    public void Nothing_is_touched_while_the_figures_are_the_same()
    {
        using var db = World();
        Sql(db, $"INSERT INTO CharacterItems (Uid, Gid, Effects) VALUES (1, {Infernal}, '{Of(3)}');");
        Assert.Equal(0, DofusRefit.Run(db, [Dofus(1)]));
        Assert.Equal([Of(3)], Kept(db, "CharacterItems"));
    }

    [Fact]
    public void One_made_with_the_first_figures_has_the_present_ones_at_the_next_start()
    {
        using var db = World();
        Sql(db, $"INSERT INTO CharacterItems (Uid, Gid, Effects) VALUES (1, {Infernal}, '{Of(1)}'), (2, {Infernal}, '{Of(5)}');");
        Assert.Equal(2, DofusRefit.Run(db, AscendiaBalance.Current.Forge.Dofus));
        var kept = Kept(db, "CharacterItems").Select(e => Equipment.ParseEffects(e).ToDictionary(x => x.Effect, x => x.Value)).ToList();
        Assert.Equal([(10, 500, 100), (20, 1000, 200)], kept.Select(e => ((int)e[1171], (int)e[125], (int)e[124])));
    }

    private static AscendedDofus Dofus(int times) => new(Infernal, "Infernal Dofus", Enumerable.Range(1, 5).Select(r => Rank(r * times)).ToList());

    private static DofusRank Rank(int r) => new(new Dictionary<string, int>
    {
        ["finalDamage"] = 2 * r, ["vitality"] = 100 * r, ["strength"] = 20 * r, ["intelligence"] = 20 * r, ["chance"] = 20 * r, ["agility"] = 20 * r, ["prospecting"] = 20 * r, ["wisdom"] = 20 * r,
    });

    private static string Of(int rank, int times = 1, bool bound = false)
        => Forgemagic.Serialize(AscendedForge.Effects(Rank(rank * times)).Concat(bound ? [new Equipment.ItemEffect(981, 0, 0, 0)] : []));

    private static SqliteConnection World()
    {
        var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        Sql(db, "CREATE TABLE Characters (Id INTEGER PRIMARY KEY, AccountId INTEGER, ServerId INTEGER, Level INTEGER);" +
            "CREATE TABLE CharacterItems (Uid INTEGER, Gid INTEGER, Effects TEXT); CREATE TABLE BankItems (Uid INTEGER PRIMARY KEY, Gid INTEGER, Effects TEXT);");
        AscendiaStore.Migrate(db);
        return db;
    }

    private static List<string> Kept(SqliteConnection db, string table)
    {
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT Effects FROM {table} ORDER BY Uid;";
        using var reader = command.ExecuteReader();
        var kept = new List<string>();
        while (reader.Read()) kept.Add(reader.GetString(0));
        return kept;
    }

    private static void Sql(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
