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
using JondoFix;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>Snaggleflame: given once to every character, worth one AP, and following its owner.</summary>
[Collection("MapManager")]
public sealed class StarterPetTests : IDisposable
{
    private const long Account = 8_963_000_140, AstrubZaap = CharacterCreationHandler.StartingMap;
    private const int Snaggleflame = 21838, ActionPoints = 1, RealPet = 7519;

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
        var pet = Assert.Single(Equipment.All(session), i => i.Template == Snaggleflame);
        Assert.Equal((LegendaryPets.PetSlot, 1), (pet.Position, pet.Quantity));
        Assert.True(Equipment.MayGoIn(Snaggleflame, LegendaryPets.PetSlot));
        Assert.True(ItemBinding.CharacterOnly(pet.Effects) && ItemBinding.BlocksTransfer(pet.Effects, DateTimeOffset.UtcNow));
        Assert.Equal(1, Equipment.Bonuses(session)[ActionPoints]);
        Equipment.Move(session, pet.Uid, Equipment.Bag);
        Assert.Equal(0, Equipment.Bonuses(session).GetValueOrDefault(ActionPoints));
    }

    [Fact]
    public void Characters_from_before_get_one_each_and_never_a_second()
    {
        long bare = Old("Oldbare"), petted = Old("Oldpetted");
        Sql($"INSERT INTO CharacterItems (CharacterId, Uid, Gid, Quantity, Position, Effects) VALUES ({petted}, {DatabaseManager.NextItemUid()}, {RealPet}, 1, {LegendaryPets.PetSlot}, '[]');");
        StarterPet.GiveToAll();
        Assert.Equal(LegendaryPets.PetSlot, Sql($"SELECT Position FROM CharacterItems WHERE CharacterId = {bare} AND Gid = {Snaggleflame};"));
        // The pet it wore stays on.
        Assert.Equal(Equipment.Bag, Sql($"SELECT Position FROM CharacterItems WHERE CharacterId = {petted} AND Gid = {Snaggleflame};"));

        // Thrown away, it does not come back.
        Sql($"DELETE FROM CharacterItems WHERE CharacterId = {bare} AND Gid = {Snaggleflame};");
        StarterPet.GiveToAll();
        Assert.False(StarterPet.Give(bare));
        Assert.Equal(1, Sql($"SELECT COUNT(*) FROM CharacterItems WHERE Gid = {Snaggleflame} AND CharacterId IN ({bare}, {petted});"));
    }

    [Fact]
    public void Without_Ascendias_items_there_is_none()
    {
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = false });
        Assert.False(StarterPet.Give(Old("Oldplain")));
        StarterPet.GiveToAll();
        Assert.Equal(0, Sql($"SELECT COUNT(*) FROM CharacterItems i JOIN Characters c ON c.Id = i.CharacterId WHERE c.AccountId = {Account} AND i.Gid = {Snaggleflame};"));
    }

    [Fact]
    public void It_is_beside_its_owner_on_the_map_while_worn_and_out_of_fights()
    {
        long id = Old("Oldwalker");
        Assert.False(StarterPet.ShownBy(Playing(id)));
        Assert.True(StarterPet.Give(id));
        var session = Playing(id);
        Assert.True(StarterPet.ShownBy(session));
        session.State.IsInFight = true;
        Assert.False(StarterPet.ShownBy(session));
        session.State.IsInFight = false;
        Equipment.Move(session, Equipment.All(session).Single(i => i.Template == Snaggleflame).Uid, Equipment.Bag);
        Assert.False(StarterPet.ShownBy(session));
    }

    [Fact]
    public void Its_pictures_are_there_and_hold_the_frames_the_file_says()
    {
        using var file = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(AscendiaItems.File)));
        var item = file.RootElement.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetInt32() == Snaggleflame);
        Assert.True(File.Exists(Picture(item.GetProperty("picture").GetString()!)));
        foreach (string loop in new[] { "hover", "fly" })
        {
            var row = item.GetProperty("pet").GetProperty(loop);
            byte[] png = File.ReadAllBytes(Picture(row.GetProperty("picture").GetString()!));
            int Side(int at) => png[at] << 24 | png[at + 1] << 16 | png[at + 2] << 8 | png[at + 3];
            int frames = row.GetProperty("frames").GetInt32(), columns = row.GetProperty("columns").GetInt32();
            Assert.Equal((216 * columns, 222 * (frames / columns)), (Side(16), Side(20)));
            Assert.Equal(0, frames % (loop == "fly" ? PetSteps.Leans : PetSteps.Beats));
        }
        static string Picture(string name) => Paths.ContentFile($"ascendia/icons/{name}.png");
    }

    // ─── Its steps, as the client mod takes them ────────────────────────────────────

    [Fact]
    public void It_flies_beside_its_owner_at_any_pace_and_hovers_when_it_stands()
    {
        var pet = new PetSteps();
        var at = Walk(pet, (0, 0), 0, 0, 0.5f);
        Assert.False(pet.Shows(72, 96).Flies);

        foreach (float pace in new[] { 120f, 370f, 600f })
        {
            at = Walk(pet, at, pace, 0, 2f);
            Assert.True(pet.Shows(72, 96).Flies && !pet.FacesLeft);
            // On foot the fastest is about 370.
            Assert.InRange(at.X - pet.X, PetSteps.Aside, (pace < 400 ? 1.6f : 2f) * PetSteps.Aside);
        }
        Assert.Equal(1f, pet.Lean, 2);

        at = Walk(pet, at, 0, 0, 2f);
        Assert.False(pet.Shows(72, 96).Flies);
        Assert.InRange(at.X - pet.X, PetSteps.Aside - 2, PetSteps.Aside + 2);
    }

    [Fact]
    public void It_goes_round_to_its_owners_other_side_when_it_turns_back()
    {
        var pet = new PetSteps();
        var at = Walk(pet, (0, 0), 240, 120, 1.5f);
        Assert.True(pet.X < at.X - 40 && !pet.FacesLeft && pet.Turn == 1f);
        at = Walk(pet, at, -240, 120, 1.5f);
        Assert.True(pet.X > at.X + 40 && pet.FacesLeft);
        Assert.Equal(-1f, pet.Turn);
        // Straight up it stays on that side, looking the same way.
        at = Walk(pet, at, 0, 150, 1.5f);
        Assert.True(pet.X > at.X + 40 && pet.FacesLeft);
    }

    [Fact]
    public void It_neither_changes_sides_nor_swerves_when_its_owner_zigzags_down()
    {
        var pet = new PetSteps();
        var at = Walk(pet, (0, 0), 0, 0, 0.1f);
        for (int i = 0; i < 10; i++)
        {
            at = Walk(pet, at, i % 2 == 0 ? 287 : -287, -143, 0.15f);
            Assert.True(!pet.FacesLeft && pet.X < at.X, $"step {i}");
        }
    }

    [Theory, InlineData(287f), InlineData(90f)]
    public void It_does_not_run_into_its_owner_who_stops(float pace)
    {
        var pet = new PetSteps();
        var at = Walk(pet, (0, 0), pace, 0, 1f);
        for (int i = 0; i < 120; i++)
        {
            pet.Step(at.X, at.Y, 1 / 60f, 2.4f, 0.5f);
            Assert.True(at.X - pet.X > PetSteps.Aside - 3, $"{at.X - pet.X} from its owner");
        }
    }

    [Fact]
    public void It_is_put_beside_its_owner_after_a_jump()
    {
        var pet = new PetSteps();
        pet.Place(0, 0);
        pet.Step(800, -300, 1 / 60f, 2.4f, 0.5f);
        Assert.Equal((800 - PetSteps.Aside, 0f, false), (pet.X, pet.Lean, pet.FacesLeft));
    }

    [Theory, InlineData(1 / 240f), InlineData(1 / 60f), InlineData(1 / 10f), InlineData(1 / 2f)]
    public void It_keeps_up_whatever_the_frame_rate_and_shows_only_frames_it_has(float frame)
    {
        var pet = new PetSteps();
        float x = 0;
        pet.Place(0, 0);
        for (float t = 0; t < 4; t += frame)
        {
            if (t < 2) x += 280 * frame;
            pet.Step(x, 0, frame, 2.4f, 0.5f);
            Assert.InRange(pet.Shows(72, 96).Frame, 0, 95);
            Assert.InRange(Math.Abs(pet.X - x), 0, 2.5f * PetSteps.Aside);
        }
        Assert.InRange(x - pet.X, PetSteps.Aside - 4, PetSteps.Aside + 4);
    }

    /// <summary>The owner walks for a while at a speed; where it ends. The pet never jumps meanwhile.</summary>
    private static (float X, float Y) Walk(PetSteps pet, (float X, float Y) at, float paceX, float paceY, float seconds)
    {
        pet.Step(at.X, at.Y, 1 / 60f, 2.4f, 0.5f);
        for (float t = 0; t < seconds; t += 1 / 60f)
        {
            float before = pet.X;
            at = (at.X + paceX / 60f, at.Y + paceY / 60f);
            pet.Step(at.X, at.Y, 1 / 60f, 2.4f, 0.5f);
            Assert.InRange(pet.Phase, 0f, 1f);
            Assert.True(Math.Abs(pet.X - before) < 20, $"a step of {pet.X - before}");
        }
        return at;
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
