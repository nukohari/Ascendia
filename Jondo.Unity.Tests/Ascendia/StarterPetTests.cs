using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>The pet every character starts with: one of the game's, given once and worth one AP and no more.</summary>
[Collection("MapManager")]
public sealed class StarterPetTests : IDisposable
{
    private const long Account = 8_963_000_140, AstrubZaap = CharacterCreationHandler.StartingMap;
    private const int Snaggleflame = 21838, Pet = 16122, ActionPoints = 1, ActionPointsEffect = 111, RealPet = 7519;

    private readonly ServerSettings _before = ServerSettings.Current;

    public StarterPetTests()
    {
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = true });
        if (!MapManager.WalkableCells.ContainsKey(AstrubZaap)) MapManager.Initialize();
        Clean();
    }

    public void Dispose()
    {
        Clean();
        ServerSettings.UseForTests(_before);
    }

    private static void Clean()
    {
        foreach (var character in DatabaseManager.GetCharactersByAccountId(Account)) DatabaseManager.DeleteCharacter(character.Id, Account);
    }

    [Theory, InlineData(true), InlineData(false)]
    public void A_new_character_wears_it_from_the_start_whatever_else_it_starts_with(bool startingSet)
    {
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = true, StartingAdventurerSet = startingSet });
        long id = CharacterCreationHandler.Make(Account, 1, "Petowner", 1, 0, 0, [-1, -1, -1, -1, -1]).Id;
        Assert.NotEqual(0, id);
        var session = Playing(id);
        var pet = Assert.Single(Equipment.All(session), i => i.Template == Pet);
        Assert.Equal((LegendaryPets.PetSlot, 1), (pet.Position, pet.Quantity));
        Assert.True(Equipment.MayGoIn(Pet, LegendaryPets.PetSlot));
        Assert.True(ItemBinding.CharacterOnly(pet.Effects) && ItemBinding.BlocksTransfer(pet.Effects, DateTimeOffset.UtcNow));
        Assert.Equal(1, Equipment.Bonuses(session)[ActionPoints]);
        Assert.Equal(1, DatabaseManager.ItemLevelRequirement(Pet));
        Equipment.Move(session, pet.Uid, Equipment.Bag);
        Assert.Equal(0, Equipment.Bonuses(session).GetValueOrDefault(ActionPoints));
    }

    [Fact]
    public void Characters_from_before_get_one_each_and_never_a_second()
    {
        long bare = Old("Oldbare"), petted = Old("Oldpetted");
        Sql($"INSERT INTO CharacterItems (CharacterId, Uid, Gid, Quantity, Position, Effects) VALUES ({petted}, {DatabaseManager.NextItemUid()}, {RealPet}, 1, {LegendaryPets.PetSlot}, '[]');");
        StarterPet.GiveToAll();
        Assert.Equal(LegendaryPets.PetSlot, Sql($"SELECT Position FROM CharacterItems WHERE CharacterId = {bare} AND Gid = {Pet};"));
        // The pet it wore stays on.
        Assert.Equal(Equipment.Bag, Sql($"SELECT Position FROM CharacterItems WHERE CharacterId = {petted} AND Gid = {Pet};"));

        // Thrown away, it does not come back.
        Sql($"DELETE FROM CharacterItems WHERE CharacterId = {bare} AND Gid = {Pet};");
        StarterPet.GiveToAll();
        Assert.False(StarterPet.Give(bare));
        Assert.Equal(1, Sql($"SELECT COUNT(*) FROM CharacterItems WHERE Gid = {Pet} AND CharacterId IN ({bare}, {petted});"));
    }

    [Fact]
    public void Without_Ascendias_items_there_is_none()
    {
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = false });
        Assert.False(StarterPet.Give(Old("Oldplain")));
        StarterPet.GiveToAll();
        Assert.Equal(0, Sql($"SELECT COUNT(*) FROM CharacterItems i JOIN Characters c ON c.Id = i.CharacterId WHERE c.AccountId = {Account} AND i.Gid = {Pet};"));
        Assert.Equal(20, DatabaseManager.ItemLevelRequirement(Pet));
    }

    [Fact]
    public void Those_who_had_Snaggleflame_have_it_instead_where_it_was()
    {
        long wore = Old("Oldwore"), kept = Old("Oldkept");
        foreach (var (id, position) in new[] { (wore, LegendaryPets.PetSlot), (kept, Equipment.Bag) })
        {
            Assert.True(StarterPet.Give(id));
            Sql($"UPDATE CharacterItems SET Gid = {Snaggleflame}, Position = {position} WHERE CharacterId = {id} AND Gid = {Pet};");
        }
        StarterPet.GiveToAll();
        foreach (var (id, position) in new[] { (wore, LegendaryPets.PetSlot), (kept, Equipment.Bag) })
        {
            var session = Playing(id);
            var pet = Assert.Single(Equipment.All(session), i => i.Template is Pet or Snaggleflame);
            Assert.Equal((Pet, position), (pet.Template, pet.Position));
            Assert.Equal(position == LegendaryPets.PetSlot ? 1 : 0, Equipment.Bonuses(session).GetValueOrDefault(ActionPoints));
        }
    }

    [Fact]
    public void It_is_a_pet_of_the_games_that_the_client_draws_and_it_does_not_grow()
    {
        Assert.True(Pets.IsPet(Pet));
        using var looks = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Paths.EquipmentSkinsJson));
        Assert.True(looks.RootElement.GetProperty("pets").GetProperty(Pet.ToString()).GetProperty("b").GetInt32() > 0);
        long id = Old("Oldfeeder");
        Assert.True(StarterPet.Give(id));
        var pet = Equipment.All(Playing(id)).Single(i => i.Template == Pet);
        Assert.Equal(Pets.TopLevel, Pets.LevelOf(pet.Effects));
        Assert.Equal([ActionPointsEffect, ItemBinding.Character], pet.Effects.Select(e => e.Effect).Order());
    }

    private static long Old(string name)
        => DatabaseManager.CreateCharacter(Account, 1, name, 1, 0, 1, [-1, -1, -1, -1, -1], AstrubZaap, 200, 0, 0, [], 260);

    private static GameSession Playing(long id)
    {
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        session.BindAccount(Account, 1);
        session.State.CharacterId = id;
        session.State.CharacterLevel = 1;
        session.State.MapId = AstrubZaap;
        Equipment.LoadFrom(session);
        return session;
    }

    private static long Sql(string sql)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar() is long count ? count : 0;
    }
}
