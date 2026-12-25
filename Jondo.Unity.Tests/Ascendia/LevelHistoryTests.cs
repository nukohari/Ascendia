using System;
using System.Collections.Generic;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The highest level an account ever reached, which its other characters catch up with.</summary>
[Collection("server rates")]
public sealed class LevelHistoryTests : IDisposable
{
    private const long Account = 8_900_000_451;
    private readonly List<long> _characters = [];

    public void Dispose()
    {
        foreach (long id in _characters) DatabaseManager.DeleteCharacter(id, Account);
        AscendiaRatesTests.ForgetLevels(Account);
    }

    private long Create(string name, int level)
    {
        Wardrobe.Initialize();
        long id = DatabaseManager.CreateCharacter(Account, 1, name, 11, 0, 1, [-1, -1, -1, -1, -1], 191105026, level, 0, 0, []);
        Assert.True(id > 0);
        _characters.Add(id);
        return id;
    }

    private static void SetLevel(long id, int level)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "UPDATE Characters SET Level = $level WHERE Id = $id;";
        command.Parameters.AddWithValue("$level", level);
        command.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    [Fact]
    public void The_highest_level_is_kept_when_the_character_loses_it_or_is_deleted()
    {
        long main = Create("Hist-Main", 60), other = Create("Hist-Other", 1);
        Assert.Equal(60, AscendiaStore.HighestOther(other));
        SetLevel(main, 80);
        SetLevel(main, 70);
        Assert.Equal(80, AscendiaStore.HighestOther(other));
        Assert.Equal(1, AscendiaStore.HighestOther(main));

        DatabaseManager.DeleteCharacter(main, Account);
        Assert.Equal(80, AscendiaStore.HighestOther(other));
    }

    [Fact]
    public void Levels_past_the_last_regular_one_do_not_count()
    {
        long main = Create("Hist-Omega", 200), other = Create("Hist-Late", 200);
        SetLevel(main, 350);
        Assert.Equal(350, AscendiaStore.HighestOther(other));
        Assert.Equal(200, AccountCatchUp.HighestOther(other));
    }

    [Fact]
    public void The_migration_runs_once()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        Assert.False(AscendiaStore.Migrate(db));
    }
}
