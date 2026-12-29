using System.IO;
using System.Linq;
using Jondo.Unity.Server.Ascendia;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The balance file as shipped, and the operator's own changes on top of it.</summary>
public sealed class AscendiaBalanceTests
{
    private static string Shipped => File.ReadAllText(Jondo.Unity.Launcher.Paths.ContentFile(AscendiaBalance.File));

    [Fact]
    public void The_shipped_difficulties_are_the_six_of_the_design()
        => Assert.Equal(
        [
            new Difficulty("normal", "Normal", 1, 1, 1, 0),
            new Difficulty("awakened", "Awakened", 1.5, 1.25, 1.5, 25),
            new Difficulty("exalted", "Exalted", 2, 1.5, 2, 50),
            new Difficulty("mythic", "Mythic", 3, 2, 3, 75),
            new Difficulty("ascendant", "Ascendant", 4, 2.5, 4, 100),
            new Difficulty("transcendent", "Transcendent", 5, 3, 5, 150),
        ], AscendiaBalance.Parse(Shipped).Difficulties);

    [Fact]
    public void The_operator_s_file_changes_only_what_it_names()
    {
        var one = AscendiaBalance.Parse(Shipped, """{ "maximumRegularLevel": 150, /* a note */ }""");
        Assert.Equal(150, one.MaximumRegularLevel);
        Assert.Equal(6, one.Difficulties.Count);

        var list = AscendiaBalance.Parse(Shipped,
            """{ "difficulties": [ { "id": "easy", "name": "Easy", "life": 0.5, "damage": 0.5, "experience": 1, "extraShardChance": 0 } ] }""");
        Assert.Equal("easy", Assert.Single(list.Difficulties).Id);
        Assert.Equal(200, list.MaximumRegularLevel);
    }

    [Theory]
    [InlineData("""{ "maximumRegularLevel": 0 }""")]
    [InlineData("""{ "maximumRegularLevel": 201 }""")]
    [InlineData("""{ "difficulties": [] }""")]
    [InlineData("""{ "difficulties": [ { "id": "a", "name": "A", "life": 0, "damage": 1, "experience": 1 } ] }""")]
    [InlineData("""{ "difficulties": [ { "id": "a", "name": "A", "life": 1, "damage": 1, "experience": 1 }, { "id": "A", "name": "B", "life": 1, "damage": 1, "experience": 1 } ] }""")]
    [InlineData("""{ "dungeonGroups": [ { "name": "Duo", "players": 2, "experience": -5, "drops": 0 } ] }""")]
    [InlineData("""{ "dungeonGroups": [ { "name": "Duo", "players": 2 }, { "name": "Solo", "players": 1 } ] }""")]
    public void A_figure_that_makes_no_sense_is_refused(string changes)
        => Assert.Throws<InvalidDataException>(() => AscendiaBalance.Parse(Shipped, changes));
}
