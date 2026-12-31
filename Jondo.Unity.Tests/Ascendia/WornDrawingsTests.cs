using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Ascendia;

/// <summary>Ascendia's own hat, cape and costume: worn in the appearance window over the real ones, for their looks alone.</summary>
[Collection("Character look configurations")]
public sealed class WornDrawingsTests : IDisposable
{
    private const long Account = 8_963_000_141;
    private const int Helm = 34590, Cape = 34560, Armor = 34559, JadeHelm = 34558, JadeArmor = 34536, TideHelm = 21852, TideCape = 21853, TideArmor = 21851, TideHelmSkin = 32008, TideCapeSkin = 32009, TideArmorSkin = 32007, MothArmor = 21848, MothHood = 21849, MothCape = 21850, MothArmorSkin = 32010, MothHoodSkin = 32011, MothCapeSkin = 32012, AstralRobe = 21844, AstralHat = 21845, AstralCape = 21846, AstralShield = 21847, AstralRobeSkin = 32013, AstralHatSkin = 32014, AstralCapeSkin = 32015, AstralShieldSkin = 32016, HelmSkin = 32004, CapeSkin = 32002, ArmorSkin = 32003, JadeHelmSkin = 32006, JadeArmorSkin = 32005, RealCape = 958, RealCapeSkin = 2004, RealCapeSlot = 7;

    /// <summary>What a costume has to cover, seen from every side. Thorax is the chest and the neck as one, which most poses draw instead of Torse.</summary>
    private static readonly string[] Body =
        ["Thorax", "Torse", "Abdomen", "Ceinture", "Jupe", "Bassin", "EpauleD", "EpauleG", "BrasD", "BrasG", "CuisseD", "CuisseG", "JambeD", "JambeG", "PiedD", "PiedG"];

    private readonly ServerSettings _before = ServerSettings.Current;
    private readonly IReadOnlyList<AscendiaItem> _items = AscendiaItems.Parse(File.ReadAllText(Paths.ContentFile(AscendiaItems.File)));

    public WornDrawingsTests()
    {
        ServerSettings.UseForTests(new ServerSettings { AscendedMonsters = true });
        AscendiaItems.Remember(_items);
        Wardrobe.Initialize();
    }

    public void Dispose()
    {
        foreach (var character in DatabaseManager.GetCharactersByAccountId(Account)) DatabaseManager.DeleteCharacter(character.Id, Account);
        CosmeticCollection.Forget(Account);
        AscendiaItems.Remember([]);
        ServerSettings.UseForTests(_before);
    }

    [Fact]
    public void They_go_over_the_real_ones_in_the_look_and_give_nothing()
    {
        long id = DatabaseManager.CreateCharacter(Account, 1, "Worndrawings", 8, 0, HeadTable.DefaultHeadId(8, 0), [-1, -1, -1, -1, -1], 191105026, 50, 0, 0, []);
        var session = GameSession.SinSocket();
        session.State.CharacterId = id;
        using var context = SessionContext.Push(session);
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, id, RealCape, 1, RealCapeSlot, "[]"));
        Equipment.Add(session, uid, RealCape, 1, RealCapeSlot, "[]");
        var character = DatabaseManager.GetCharacterById(id)!;
        Assert.Contains(RealCapeSkin, CharacterLookBuilder.SemanticMapLook(session, character).Skins);
        var bonuses = Equipment.Bonuses(session).OrderBy(b => b.Key).ToList();

        foreach (int gid in new[] { Helm, Cape, Armor, JadeHelm, JadeArmor, TideHelm, TideCape, TideArmor, MothHood, MothCape, MothArmor, AstralHat, AstralCape, AstralRobe, AstralShield })
        {
            Assert.True(CosmeticCollection.Takes(gid));
            Assert.NotNull(CosmeticCollection.Add(Account, gid, ""));
        }
        // Tidewarden's templates, Twilight Monarch's and Astral Weaver's were markers of an event, in no list of garments.
        Assert.Equal((Cosmetics.SlotHat, Cosmetics.SlotCape, Cosmetics.SlotCostume), (Cosmetics.SlotOf(TideHelm), Cosmetics.SlotOf(TideCape), Cosmetics.SlotOf(TideArmor)));
        Assert.Equal((Cosmetics.SlotHat, Cosmetics.SlotCape, Cosmetics.SlotCostume), (Cosmetics.SlotOf(MothHood), Cosmetics.SlotOf(MothCape), Cosmetics.SlotOf(MothArmor)));
        Assert.Equal((Cosmetics.SlotHat, Cosmetics.SlotCape, Cosmetics.SlotCostume, Cosmetics.SlotShield), (Cosmetics.SlotOf(AstralHat), Cosmetics.SlotOf(AstralCape), Cosmetics.SlotOf(AstralRobe), Cosmetics.SlotOf(AstralShield)));
        // The armor's template and the helm's came as shields, and the dragon's as pets: they go where their own type says.
        Assert.Equal((Cosmetics.SlotHat, Cosmetics.SlotCostume), (Cosmetics.SlotOf(JadeHelm), Cosmetics.SlotOf(JadeArmor)));
        Assert.Equal((Cosmetics.SlotHat, Cosmetics.SlotCape, Cosmetics.SlotCostume), (Cosmetics.SlotOf(Helm), Cosmetics.SlotOf(Cape), Cosmetics.SlotOf(Armor)));
        Wardrobe.Wear(id, Cosmetics.SlotHat, Helm * 1000L, Helm);
        Wardrobe.Wear(id, Cosmetics.SlotCape, Cape * 1000L, Cape);
        Wardrobe.Wear(id, Cosmetics.SlotCostume, Armor * 1000L, Armor);

        var skins = CharacterLookBuilder.SemanticMapLook(session, character).Skins;
        Assert.Contains(HelmSkin, skins);
        Assert.Contains(CapeSkin, skins);
        Assert.Contains(ArmorSkin, skins);
        Assert.DoesNotContain(RealCapeSkin, skins);
        Wardrobe.Wear(id, Cosmetics.SlotHat, JadeHelm * 1000L, JadeHelm);
        Wardrobe.Wear(id, Cosmetics.SlotCostume, JadeArmor * 1000L, JadeArmor);
        skins = CharacterLookBuilder.SemanticMapLook(session, character).Skins;
        Assert.Contains(JadeHelmSkin, skins);
        Assert.Contains(JadeArmorSkin, skins);
        Assert.DoesNotContain(HelmSkin, skins);
        Assert.DoesNotContain(ArmorSkin, skins);
        // The cape after the armor, or the armor would take the clasp away from it.
        Wardrobe.Wear(id, Cosmetics.SlotHat, TideHelm * 1000L, TideHelm);
        Wardrobe.Wear(id, Cosmetics.SlotCape, TideCape * 1000L, TideCape);
        Wardrobe.Wear(id, Cosmetics.SlotCostume, TideArmor * 1000L, TideArmor);
        skins = CharacterLookBuilder.SemanticMapLook(session, character).Skins;
        Assert.Equal([TideHelmSkin, TideArmorSkin, TideCapeSkin], skins.Where(s => s >= 32_000));
        Wardrobe.Wear(id, Cosmetics.SlotHat, MothHood * 1000L, MothHood);
        Wardrobe.Wear(id, Cosmetics.SlotCape, MothCape * 1000L, MothCape);
        Wardrobe.Wear(id, Cosmetics.SlotCostume, MothArmor * 1000L, MothArmor);
        skins = CharacterLookBuilder.SemanticMapLook(session, character).Skins;
        Assert.Equal([MothHoodSkin, MothArmorSkin, MothCapeSkin], skins.Where(s => s >= 32_000));
        Wardrobe.Wear(id, Cosmetics.SlotHat, AstralHat * 1000L, AstralHat);
        Wardrobe.Wear(id, Cosmetics.SlotCape, AstralCape * 1000L, AstralCape);
        Wardrobe.Wear(id, Cosmetics.SlotCostume, AstralRobe * 1000L, AstralRobe);
        Wardrobe.Wear(id, Cosmetics.SlotShield, AstralShield * 1000L, AstralShield);
        skins = CharacterLookBuilder.SemanticMapLook(session, character).Skins;
        Assert.Equal(AstralCapeSkin, skins.Last(s => s >= 32_000));
        Assert.Equal([AstralRobeSkin, AstralHatSkin, AstralCapeSkin, AstralShieldSkin], skins.Where(s => s >= 32_000).Order());
        Assert.Equal(bonuses, Equipment.Bonuses(session).OrderBy(b => b.Key).ToList());
    }

    [Fact]
    public void Each_has_its_drawings_for_the_client_with_every_part_on_the_picture()
    {
        var worn = _items.Where(i => i.Skin != 0).ToList();
        Assert.NotEmpty(worn);
        foreach (var item in worn)
        {
            string files = Paths.ContentFile($"ascendia/worn/{item.Skin}");
            Assert.True(File.Exists(files + ".png"), $"{item.Name} has no picture.");
            Assert.True(File.Exists(Paths.ContentFile($"ascendia/icons/{item.Picture}.png")), $"{item.Name} has no icon.");
            using var drawn = JsonDocument.Parse(File.ReadAllText(files + ".json"));
            var parts = drawn.RootElement.GetProperty("parts").EnumerateArray().ToList();
            string[] prefixes = item.Type switch { 246 => ["Chapeau"], 247 => ["Cape", "CapeBas"], 248 => ["Bouclier"], _ => Body };
            var expected = from prefix in prefixes from view in new[] { 0, 1, 2, 5, 6 } select $"{prefix}_{view}";
            var names = parts.Select(p => p.GetProperty("name").GetString()!).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
            Assert.Empty(expected.Except(names));
            // Some poses of the body have a drawing of their own (BrasD_B, PiedGC): a costume may have those too.
            // An open helm has its dark inside as well, which the game draws behind the face,
            // and a cape may have a wrap and a clasp before the chest, and cloth in place of the shoulder pads, which the game draws on top of it.
            if (item.Type != 199) Assert.Equal(expected.Count(), names.Count(n => !n.StartsWith("ChapeauB_") && !(item.Type == 247 && (n.StartsWith("Cole_") || n.StartsWith("Epaulette")))));
            // The bare skin under a part, which the client colours as the wearer's.
            foreach (var part in parts.Concat(parts.Where(p => p.TryGetProperty("skin", out _)).Select(p => p.GetProperty("skin"))))
            {
                var at = part.GetProperty("at").EnumerateArray().Select(n => n.GetDouble()).ToArray();
                var on = part.GetProperty("on").EnumerateArray().Select(n => n.GetDouble()).ToArray();
                Assert.True(at.Length == 4 && at[0] < at[2] && at[1] < at[3]);
                Assert.True(on.Length == 4 && on[0] < on[2] && on[1] < on[3] && on.All(n => n is >= 0 and <= 1));
            }
        }
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public void Only_a_mask_changes_the_head_under_it_and_only_a_male_Rogues(bool mask)
    {
        AscendiaItems.Remember([.. _items.Select(i => i.Id == Helm ? i with { WholeHead = mask } : i)]);
        foreach (int breed in new[] { 8, 13 })
        {
            int own = HeadTable.SkinFor(0, breed, 0), other = HeadTable.SkinFor(0, 13, 1);
            long id = DatabaseManager.CreateCharacter(Account, 1, $"Masked{(char)('a' + breed)}", breed, 0, HeadTable.DefaultHeadId(breed, 0), [-1, -1, -1, -1, -1], 191105026, 50, 0, 0, []);
            var character = DatabaseManager.GetCharacterById(id)!;
            Assert.Contains(own, CharacterLookBuilder.SemanticMapLook(null, character).Skins);
            Wardrobe.Wear(id, Cosmetics.SlotHat, Helm * 1000L, Helm);
            var skins = CharacterLookBuilder.SemanticMapLook(null, character).Skins;
            bool changed = mask && breed == 13;
            Assert.Equal((!changed, changed), (skins.Contains(own), skins.Contains(other)));
        }
    }

    [Fact]
    public void None_takes_the_place_of_what_a_shop_pack_gives()
    {
        using var shop = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("shop/catalogue.json")));
        var given = new HashSet<int>();
        Collect(shop.RootElement);
        Assert.NotEmpty(given);
        Assert.Empty(_items.Where(i => i.Skin != 0 && given.Contains(i.Id)).Select(i => i.Name));

        void Collect(JsonElement at)
        {
            if (at.ValueKind == JsonValueKind.Array) foreach (var each in at.EnumerateArray()) Collect(each);
            if (at.ValueKind != JsonValueKind.Object) return;
            foreach (var each in at.EnumerateObject())
                if (each.NameEquals("gid") && each.Value.ValueKind == JsonValueKind.Number) given.Add(each.Value.GetInt32());
                else Collect(each.Value);
        }
    }

    [Fact]
    public void Only_a_hat_hides_the_head()
        => Assert.Throws<InvalidDataException>(() => AscendiaItems.Parse(
            """{"items":[{"id":1,"name":"a","description":"b","type":247,"level":1,"picture":"c","skin":32001,"wholeHead":true}]}"""));

    [Theory]
    [InlineData(246, 31_999), InlineData(246, 32_768), InlineData(15, 32_001)]
    public void A_skin_the_client_cannot_have_is_refused(int type, int skin)
        => Assert.Throws<InvalidDataException>(() => AscendiaItems.Parse(
            $$"""{"items":[{"id":1,"name":"a","description":"b","type":{{type}},"level":1,"picture":"c","skin":{{skin}}}]}"""));

    [Fact]
    public void Whoever_has_or_wears_one_that_is_gone_gets_what_it_became()
    {
        string text = File.ReadAllText(Paths.ContentFile(AscendiaItems.File));
        var gone = Assert.Single(AscendiaItems.ParseGone(text, _items));
        Assert.Equal(Helm, gone.Now);
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        const string garment = """{"Garments":[{"Slot":10,"Uid":@000,"Gid":@,"Hidden":false}]}""";
        Run("CREATE TABLE CharacterItems (Uid INTEGER, Gid INTEGER); CREATE TABLE AccountCosmetics (AccountId INTEGER, Uid INTEGER, Gid INTEGER);" +
            "CREATE TABLE CharacterAppearance (CharacterId INTEGER, Slot INTEGER, Uid INTEGER, Gid INTEGER); CREATE TABLE CharacterOutfits (Look TEXT);" +
            $"INSERT INTO CharacterItems VALUES (1, {gone.Id}), (2, {Helm}), (3, {Armor});" +
            $"INSERT INTO AccountCosmetics VALUES (1, 4, {gone.Id}), (1, 5, {Helm}), (2, 6, {gone.Id});" +
            $"INSERT INTO CharacterAppearance VALUES (1, 10, {gone.Id}000, {gone.Id}), (1, 23, {Armor}000, {Armor});" +
            $"INSERT INTO CharacterOutfits VALUES ('{garment.Replace("@", gone.Id.ToString())}');");
        for (int start = 0; start < 2; start++) AscendiaItems.Replace(db, gone);
        Assert.Equal($"1:{Helm},2:{Helm},3:{Armor}", Run("SELECT group_concat(Uid || ':' || Gid) FROM CharacterItems;"));
        Assert.Equal($"5:{Helm},6:{Helm}", Run("SELECT group_concat(Uid || ':' || Gid) FROM AccountCosmetics;"));
        Assert.Equal($"{Helm}000:{Helm},{Armor}000:{Armor}", Run("SELECT group_concat(Uid || ':' || Gid) FROM CharacterAppearance;"));
        Assert.Equal(garment.Replace("@", Helm.ToString()), Run("SELECT Look FROM CharacterOutfits;"));

        object? Run(string sql) { using var c = db.CreateCommand(); c.CommandText = sql; return c.ExecuteScalar(); }
    }

    [Fact]
    public void A_template_without_a_name_gets_one_and_loses_it_again()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        Run("CREATE TABLE ItemTemplates (Id INTEGER PRIMARY KEY, Type INTEGER, Data TEXT); CREATE TABLE Translations (Key TEXT PRIMARY KEY, Text TEXT);" +
            "CREATE TABLE AscendiaReplacedItems (Id INTEGER PRIMARY KEY, Type INTEGER, Data TEXT, NameId INTEGER, Name TEXT, DescriptionId INTEGER, Description TEXT);" +
            "INSERT INTO ItemTemplates VALUES (7, 246, '{\"id\":7,\"typeId\":246,\"level\":1,\"nameId\":70,\"descriptionId\":71,\"itemSetId\":1104,\"appearanceId\":3487}');");
        AscendiaItems.Apply(db, [new(7, "Named", "Told", 246, 1, "", HelmSkin)]);
        Assert.Equal("Named", Run("SELECT Text FROM Translations WHERE Key = '70';"));
        Assert.Contains("\"itemSetId\":-1,\"appearanceId\":0", (string)Run("SELECT Data FROM ItemTemplates;")!);
        AscendiaItems.Apply(db, []);
        Assert.Equal(0L, Run("SELECT COUNT(*) FROM Translations;"));
        Assert.Contains("\"itemSetId\":1104", (string)Run("SELECT Data FROM ItemTemplates;")!);

        object? Run(string sql) { using var c = db.CreateCommand(); c.CommandText = sql; return c.ExecuteScalar(); }
    }
}
