using System.Net;
using System.Text.Json;
using Ascendia.Smoke;
using Jondo.Unity.Protocol.Game;

// Ascendia's baseline run. Every line it prints as PASS was observed over the server's real sockets or
// read back from its database; it says nothing about how the Dofus client draws any of it.
const int Iop = 8, IopHead = 113, IopSpell = 13110, Bag = 63, RingSlot = 2, LevelOneRing = 787, LevelledAmulet = 2422;

string repository = Option("--root") ?? FindRepository();
string binary = Option("--server") ?? Host.FindBinary(repository);
bool keepLog = args.Contains("--log");
int passed = 0, failed = 0, skipped = 0;
bool broken = false;

Console.WriteLine($"Server: {binary}");
using var host = new Host(repository, binary);
Player ana = new(), bea = new(Host.OtherHome);
string anaToken = "", beaToken = "", carlToken = "";
long anaId = 0, beaId = 0;
List<object?[]> before = [], bagBefore = [], barBefore = [];
long keptMap = 0;
string keptAscended = "";

await Step("server starts on an empty data root", async () => $"ready in {(await host.StartAsync()).TotalSeconds:0} s", vital: true);
await Step("server is called Ascendia", () =>
{
    string name = (string)host.Query("world.db", "SELECT Name FROM Servers WHERE Id = 290")[0][0]!;
    Failure.Unless(name == "Ascendia", $"it is called {name}");
    return Task.FromResult("game server 290 is named Ascendia in the database");
});
await Step("server answers this computer only", async () =>
{
    int addresses = await Host.KnockFromTheNetworkAsync();
    Failure.Unless(addresses > 0, "this computer has no network address to try");
    return $"refused on every port of {addresses} network address(es)";
});
await Step("accounts: create", async () =>
{
    foreach (string login in new[] { "smokeana", "smokebea" })
    {
        var (_, body) = await Host.PostAsync("crear-cuenta", new { usuario = login, clave = "Smoke-pass-1", apodo = login + "nick" });
        Failure.Unless(Host.Accepted(body), $"{login}: {body}");
    }
    return "two accounts";
}, vital: true);
await Step("accounts: duplicate and wrong password refused", async () =>
{
    var (_, twice) = await Host.PostAsync("crear-cuenta", new { usuario = "smokeana", clave = "Smoke-pass-1", apodo = "other" });
    var (_, wrong) = await Host.PostAsync("entrar", new { usuario = "smokeana", clave = "not-it" });
    Failure.Unless(!Host.Accepted(twice) && !Host.Accepted(wrong), $"answered {twice} and {wrong}");
    return $"{twice.GetProperty("motivo")} and {wrong.GetProperty("motivo")}";
});
await Step("accounts: log in and reach the character list", async () =>
{
    // Staff rights are test setup, for the .teleport that reaches a monster map. Bea stays an ordinary player.
    host.Query("auth.db", "UPDATE Accounts SET Role = 5 WHERE Login = 'smokeana'");
    anaToken = await Host.LoginAsync("smokeana", "Smoke-pass-1");
    beaToken = await Host.LoginAsync("smokebea", "Smoke-pass-1");
    int a = (await ana.ConnectAsync("smokeana", await Host.GameTokenAsync(anaToken))).Count;
    int b = (await bea.ConnectAsync("smokebea", await Host.GameTokenAsync(beaToken, Host.OtherHome))).Count;
    Failure.Unless(a == 0 && b == 0, $"{a} and {b} characters on new accounts");
    return $"server {ana.ServerId}, both lists empty";
}, vital: true);
await Step("one account per address: a second one is refused at its launch", async () =>
{
    // Bea's own client counts at the other address, so a third account asks from Ana's.
    var (_, made) = await Host.PostAsync("crear-cuenta", new { usuario = "smokecarl", clave = "Smoke-pass-1", apodo = "smokecarlnick" });
    Failure.Unless(Host.Accepted(made), $"smokecarl: {made}");
    carlToken = await Host.LoginAsync("smokecarl", "Smoke-pass-1");
    var (_, launch) = await Host.PostAsync("lanzamiento", new { token = carlToken, idioma = "en" });
    Failure.Unless(!Host.Accepted(launch), "a second account was launched from the same address");
    string reason = launch.GetProperty("motivo").GetString()!;
    Failure.Unless(reason == "other-account-at-address", $"refused for {reason}");
    return $"{reason}, which the launcher explains in words";
});
await Step("one account per address: refused at the server too, without the launcher's check", async () =>
{
    // Launched from a free address and played from Ana's: what a modified launcher could try.
    string token = await Host.GameTokenAsync(carlToken, Host.ThirdHome);
    using var carl = new Player();
    try { await carl.ConnectAsync("smokecarl", token); }
    catch (Failure refusal) { return $"no way in: {refusal.Message}"; }
    throw new Failure("a second account reached its character list from the same address");
});
await Step("characters: create one on each account", async () =>
{
    anaId = (await ana.CreateAsync("Smokeana", Iop, IopHead)).Single().Id;
    beaId = (await bea.CreateAsync("Smokebea", Iop, IopHead)).Single().Id;
    return $"ids {anaId} and {beaId}";
}, vital: true);
const long TutorialIsland = 237776911;
await Step("tutorial: a new character wakes up on the island, and is held there", () =>
{
    foreach (long id in new[] { anaId, beaId })
    {
        long map = (long)host.Query("world.db", "SELECT MapId FROM Characters WHERE Id = $i", ("$i", id))[0][0]!;
        long held = (long)host.Query("world.db", "SELECT Required FROM CharacterTutorial WHERE CharacterId = $i AND Step = 0", ("$i", id))[0][0]!;
        Failure.Unless(map == TutorialIsland && held == 1, $"it is on map {map}, held: {held}");
        // Test setup: the rest of this run is about the world, so it goes on where the game itself starts, with the lessons skipped.
        host.Query("world.db", "UPDATE Characters SET MapId = 241437185, CellId = 329 WHERE Id = $i", ("$i", id));
        host.Query("world.db", "UPDATE CharacterTutorial SET Required = 0 WHERE CharacterId = $i", ("$i", id));
    }
    return Task.FromResult("both");
}, vital: true);
await Step("world: both enter", async () =>
{
    await ana.EnterAsync(anaId);
    await bea.EnterAsync(beaId);
    return $"map {ana.Map}, cells {ana.Cell} and {bea.Cell}";
}, vital: true);
await Step("rates: professions at max and 3x experience", async () =>
{
    var jobs = (await ana.ExpectAsync<JobExperiencesUpdateEvent>()).Experiences;
    Failure.Unless(jobs.Count > 0 && jobs.All(j => j.JobLevel == 200), "a profession is below level 200");
    int shown = (await ana.ExpectAsync<ServerExperienceModifierEvent>()).ExperiencePercentage;
    Failure.Unless(shown == 315, $"the client was told {shown} %");
    await ana.ExpectAsync<AchievementsEvent>();
    await Task.Delay(500);
    long given = (long)host.Query("world.db", "SELECT COUNT(*) FROM CharacterAchievements WHERE CharacterId = $i AND AchievementId IN (14, 15, 16, 766, 767)", ("$i", anaId))[0][0]!;
    Failure.Unless(given == 0, $"a new character was given {given} achievements for its professions");
    return $"{jobs.Count} professions at level 200, and the client is told {shown} % (the game's own 105 %, three times)";
});
await Step("multiplayer: each sees the other", async () =>
{
    Failure.Unless(ana.Map == bea.Map, "they start on different maps");
    await Player.UntilAsync(() => ana.Actors.ContainsKey(beaId) && bea.Actors.ContainsKey(anaId), "each other");
    return $"on map {ana.Map}";
});
await Step("multiplayer: chat crosses", async () =>
{
    int mark = ana.Mark;
    await bea.SayAsync("hello from bea");
    var line = await ana.ExpectAsync<ChatChannelMessageEvent>(m => m.Content == "hello from bea", mark);
    Failure.Unless(line.SenderCharacterId == beaId, "wrong sender");
    return "\"hello from bea\" heard by the other player";
});
const int StarterPet = 16122, Snaggleflame = 21838, PetSlot = 8;
await Step("pet: each new character wears the starter pet, which gives 1 AP and nothing else", async () =>
{
    foreach (long id in new[] { anaId, beaId })
    {
        var rows = host.Query("world.db", "SELECT Position, Effects FROM CharacterItems WHERE CharacterId = $i AND Gid = $g", ("$i", id), ("$g", StarterPet));
        Failure.Unless(rows.Count == 1 && (long)rows[0][0]! == PetSlot && ((string)rows[0][1]!).Contains("111"), $"{id} has {rows.Count}");
    }
    await Player.UntilAsync(() => ana.Bag.Any(o => o.Value.Gid == StarterPet && o.Value.Position == PetSlot), "the pet in the client's inventory");
    int uid = ana.Bag.First(o => o.Value.Gid == StarterPet).Key;
    foreach (int position in new[] { Bag, PetSlot })
    {
        await ana.SendAsync(new ObjectSetPositionRequest(1, uid, position));
        await Player.UntilAsync(() => ana.Bag[uid].Position == position && Stored(uid) == position, $"position {position}");
    }
    return "worn, bound, told to the client; taken off and put on again";
});
await Step("movement: walk, seen by the other player", async () =>
{
    var floor = Board.Floor(repository, "map_walkable_cells.json", ana.Map);
    var path = floor.Select(c => Board.Path(ana.Cell, c, floor)).Where(p => p.Count is >= 4 and <= 6).First();
    int mark = bea.Mark;
    await ana.WalkAsync(path);
    Failure.Unless(ana.Cell == path[^1], $"stands on {ana.Cell}, not {path[^1]}");
    await bea.ExpectAsync<GameMapMovementEvent>(m => m.CharacterId == anaId && (m.Cells[^1] & 0xFFF) == path[^1], mark);
    return $"{path[0]} to {path[^1]}, {path.Count - 1} cells";
});
await Step("movement: cross to the next map", async () =>
{
    long left = ana.Map;
    var (target, path) = WayOut(ana);
    if (path.Count > 1) await ana.WalkAsync(path);
    await ana.SendAsync(new MapChangeRequest(checked((int)target), false));
    // The server settles which map lies on that side; the request only names the side.
    await Player.UntilAsync(() => ana.Map != left && ana.Actors.ContainsKey(anaId), $"a map beyond {left}");
    await Player.UntilAsync(() => !bea.Actors.ContainsKey(anaId), "the other player to see it leave");
    return $"{left} to {ana.Map}, arriving on cell {ana.Cell}";
});
var adventurerSet = new SortedDictionary<int, int> { [2473] = 7, [2474] = 6, [2475] = 2, [2476] = 5, [2477] = 3, [2478] = 0 };
await Step("inventory: the Adventurer's Set worn, and no kamas", async () =>
{
    await Player.UntilAsync(() => adventurerSet.All(piece => ana.Bag.Values.Count(o => o == (piece.Key, piece.Value)) == 1), "the six pieces in the client's slots");
    foreach (long id in new[] { anaId, beaId })
    {
        var pieces = host.Query("world.db", "SELECT Gid, Effects, Position FROM CharacterItems WHERE CharacterId = $i AND Quantity = 1 AND Gid BETWEEN 2473 AND 2478 ORDER BY Gid", ("$i", id));
        Failure.Unless(pieces.Select(r => KeyValuePair.Create((int)(long)r[0]!, (int)(long)r[2]!)).SequenceEqual(adventurerSet), $"{id} has {pieces.Count} pieces, or one out of place");
        Failure.Unless(pieces.All(r => ((string)r[1]!).Length > 2), $"{id} has a piece without characteristics");
    }
    Failure.Unless(ana.Kamas == 0, $"a new character has {ana.Kamas} kamas");
    return $"{ana.Bag.Count} objects in the bag, {ana.Kamas:N0} kamas";
});
int wornUid = 0;
await Step("equipment: a piece above the character's level is refused", async () =>
{
    // Test setup: the starting set asks for level 1, so staff rights hand out an amulet that does not.
    await ana.SayAsync($".item {LevelledAmulet}");
    await Player.UntilAsync(() => Uid("Gid = " + LevelledAmulet) is not null, "the amulet in the database");
    int amulet = checked((int)(long)Uid("Gid = " + LevelledAmulet)!);
    ana.Bag.TryAdd(amulet, (LevelledAmulet, Bag));
    await ana.SendAsync(new ObjectSetPositionRequest(1, amulet, 0));
    await Task.Delay(1500);
    Failure.Unless(ana.Bag[amulet].Position == Bag && Stored(amulet) == Bag, "a level 1 character wears the level 20 amulet");
    return "the level 20 amulet stays in the bag of a level 1 character";
});
await Step("equipment: the starting set comes off and goes on again at level 1", async () =>
{
    foreach (var (piece, slot) in adventurerSet)
    {
        int uid = ana.Bag.First(o => o.Value.Gid == piece).Key;
        foreach (int position in new[] { Bag, slot })
        {
            await ana.SendAsync(new ObjectSetPositionRequest(1, uid, position));
            await Player.UntilAsync(() => ana.Bag[uid].Position == position && Stored(uid) == position, $"{piece} at position {position}");
        }
    }
    return "all six, each time told to the client and stored";
});
await Step("equipment: put a level 1 piece on, off and on", async () =>
{
    // Test setup: staff rights hand out a ring, which takes the place of the set's.
    await ana.SayAsync($".item {LevelOneRing}");
    await Player.UntilAsync(() => Uid("Gid = " + LevelOneRing) is not null, "the ring in the database");
    wornUid = checked((int)(long)Uid("Gid = " + LevelOneRing)!);
    ana.Bag.TryAdd(wornUid, (LevelOneRing, Bag));
    foreach (int position in new[] { RingSlot, Bag, RingSlot })
    {
        await ana.SendAsync(new ObjectSetPositionRequest(1, wornUid, position));
        await Player.UntilAsync(() => ana.Bag[wornUid].Position == position && Stored(wornUid) == position, $"position {position}");
    }
    return $"ring {LevelOneRing} worn, taken off and worn again, each time told to the client and stored";
});
await Step("combat: a level 1 fight, won with spells", async () =>
{
    var tally = await FightUntilAsync(won: 1);
    return $"won on map {ana.Map}, {tally.Casts} casts, {tally.Damaging} of them reported damage";
}, vital: true);
await Step("experience: the win is paid and stored", async () =>
{
    long stored = 0;
    await Player.UntilAsync(() => (stored = (long)Row("Experience")) > 0, "experience in the database");
    return $"{stored} experience after the first win";
});
await Step("leveling: fights raise the level", async () =>
{
    if ((long)Row("Level") < 2) await FightUntilAsync(untilLevel: 2);
    long level = (long)Row("Level");
    Failure.Unless(level >= 2, "still level 1 after every hunting map");
    Failure.Unless(ana.Saw<CharacterLevelUpEvent>(0), "the client was never told");
    return $"level {level}, {Row("Experience")} experience, {Row("RemainingPoints")} points to spend";
});
await Step("difficulty: chosen with a command, told to the player", async () =>
{
    int mark = ana.Mark;
    await ana.SayAsync(".difficulty exalted");
    var answer = await ana.ExpectAsync<TextInformationEvent>(m => m.Parameters.Any(p => p.Contains("Exalted")), mark);
    return answer.Parameters.First(p => p.Contains("Exalted"));
});
await Step("buttons: the client mod reads the difficulty and the Ascension, and chooses one", async () =>
{
    var (_, seen) = await Host.PostAsync("ascendia/hud", new { token = anaToken });
    Failure.Unless(seen.GetProperty("difficulty").GetString() == "exalted" && seen.GetProperty("difficulties").GetArrayLength() == 6, $"answered {seen}");
    var ascension = seen.GetProperty("ascension");
    Failure.Unless(ascension.GetProperty("level").GetInt32() == -1 && ascension.GetProperty("text").GetString() == "Ascension begins at level 200.", $"answered {ascension}");
    foreach (string id in new[] { "mythic", "exalted" })
    {
        var (_, chosen) = await Host.PostAsync("ascendia/difficulty", new { token = anaToken, difficulty = id });
        Failure.Unless(chosen.GetProperty("difficulty").GetString() == id && AscendiaRow("Difficulty") == id, $"answered {chosen}");
    }
    var (unknown, _) = await Host.PostAsync("ascendia/difficulty", new { token = anaToken, difficulty = "easy" });
    var (refused, _) = await Host.PostAsync("ascendia/difficulty", new { token = "not-a-token", difficulty = "normal" });
    Failure.Unless(unknown == HttpStatusCode.BadRequest && refused == HttpStatusCode.Unauthorized && AscendiaRow("Difficulty") == "exalted", $"answered {unknown} and {refused}");
    return "Mythic and back to Exalted, stored each time; an unknown one and a false token are refused";
});
await Step("difficulty: monsters have twice the life in an Exalted fight", async () =>
{
    int mark = ana.Mark;
    long had = (long)Row("Experience");
    var tally = await FightUntilAsync(won: 1, paying: true);
    await ana.ExpectAsync<TextInformationEvent>(m => m.Parameters.Any(p => p.Contains("World difficulty of this fight: Exalted")), mark);
    Failure.Unless(!ana.Monsters.IsEmpty, "no monster's life was seen");
    foreach (var (gid, grade, life) in ana.Monsters.Values)
    {
        long own = LifeOf(gid, grade);
        Failure.Unless(life == 2 * own, $"monster {gid} of grade {grade} has {life} life, and {own} of its own");
    }
    await Player.UntilAsync(() => (long)Row("Experience") > had, "its experience");
    return $"{string.Join(", ", ana.Monsters.Values.Select(m => $"monster {m.Gid} with {m.Life} life"))}; won in {tally.Casts} casts for {(long)Row("Experience") - had} experience";
});
await Step("ascension: a level 200 character earns nothing on Normal and Ascension experience above it", async () =>
{
    // Test setup: staff rights raise the character to 200.
    await ana.SayAsync(".level 200");
    await Player.UntilAsync(() => (long)Row("Level") == 200, "level 200");
    long start = (long)Row("Experience");
    int mark = ana.Mark;
    await ana.SayAsync(".difficulty normal");
    await ana.ExpectAsync<TextInformationEvent>(m => m.Parameters.Any(p => p.Contains("is now Normal")), mark);
    await FightUntilAsync(won: 1, paying: true, monsterLevel: 20);
    await Task.Delay(1000);
    long onNormal = (long)Row("Experience");
    Failure.Unless(onNormal == start, $"Normal paid {onNormal - start} experience");
    mark = ana.Mark;
    await ana.SayAsync(".difficulty exalted");
    await ana.ExpectAsync<TextInformationEvent>(m => m.Parameters.Any(p => p.Contains("is now Exalted")), mark);
    await FightUntilAsync(won: 1, paying: true, monsterLevel: 20);
    await Player.UntilAsync(() => (long)Row("Experience") > start, "Ascension experience");
    mark = ana.Mark;
    await ana.SayAsync(".ascension");
    var told = await ana.ExpectAsync<TextInformationEvent>(m => m.Parameters.Any(p => p.StartsWith("Ascension level 0")), mark);
    return $"0 on Normal, {(long)Row("Experience") - start} on Exalted; {told.Parameters.First(p => p.StartsWith("Ascension"))}";
});
await Step("ascended: monsters from level 21 are all Legendary here, and say so before the fight", async () =>
{
    // The smoke test's own chances (Host): none below level 21, always Legendary from there.
    keptMap = Maps(paying: false, level: 40, from: 21).Last();
    keptAscended = await AscendedOnAsync(keptMap);
    foreach (var actor in ana.Actors.Values.Where(a => Easy(a, 40, null, 21)))
    {
        long leader = ((RolePlayActorCaseMonsterGroupActor)((ActorInformationCaseRolePlayActor)actor.ActorInformation!.ActorCase!).Value.ActorCase!).Value.Identification.MainCreature.Gid;
        string[] look = ((string)host.Query("world.db", "SELECT Look FROM Monsters WHERE Id = $m", ("$m", leader))[0][0]!).Trim('{', '}').Split('|');
        int own = look.Length > 3 && int.TryParse(look[3].Split(',')[0], out int scale) ? scale : 100;
        Failure.Unless(actor.ActorInformation.Look?.Scales is [var drawn, ..] && drawn == own * 130 / 100, $"monster {leader} is drawn at its usual size, {own} %");
    }
    return $"map {keptMap}: {keptAscended.Split('\n').Length} lines, the first is \"{keptAscended.Split('\n')[1]}\"";
});
await Step("ascended: the client mod's tooltip is answered with them", async () =>
{
    var identity = ana.Actors.Values.Where(a => Easy(a, 40, null, 21)).Select(a => ((RolePlayActorCaseMonsterGroupActor)
        ((ActorInformationCaseRolePlayActor)a.ActorInformation!.ActorCase!).Value.ActorCase!).Value.Identification).First();
    var asked = identity.Underlings.Prepend(identity.MainCreature).Select(m => new[] { m.Gid, m.Grade }).ToArray();
    var (status, body) = await Host.PostAsync("monsters/tooltip", new { token = anaToken, monsters = asked });
    Failure.Unless(status == HttpStatusCode.OK, $"answered {status}");
    var group = body.GetProperty("ascended")[0];
    Failure.Unless(group.GetArrayLength() == asked.Length && group.EnumerateArray().All(m =>
        m.GetProperty("rarity").GetString() == "Legendary" && m.GetProperty("modifiers").GetArrayLength() == 3), $"answered {body.GetProperty("ascended")}");
    return group[0].ToString();
});
await Step("ascended: the client mod is told where to draw the auras", async () =>
{
    var groups = ana.Actors.Values.Where(a => Easy(a, 40, null, 21)).ToList();
    var (status, body) = await Host.PostAsync("monsters/auras", new { token = anaToken });
    Failure.Unless(status == HttpStatusCode.OK && body.GetProperty("on").GetBoolean(), $"answered {status}");
    var auras = body.GetProperty("auras").EnumerateArray().Select(a => (Actor: a.GetProperty("actor").GetInt64(), Place: a.GetProperty("place").GetInt32(), Colour: a.GetProperty("colour").GetString(), Rank: a.GetProperty("rank").GetInt32(), Rarity: a.GetProperty("rarity").GetString())).ToList();
    foreach (var group in groups)
    {
        int size = 1 + ((RolePlayActorCaseMonsterGroupActor)((ActorInformationCaseRolePlayActor)group.ActorInformation!.ActorCase!).Value.ActorCase!).Value.Identification.Underlings.Count;
        var its = auras.Where(a => a.Actor == group.ActorId).ToList();
        Failure.Unless(its.Select(a => a.Place).SequenceEqual(Enumerable.Range(0, size)) && its.All(a => a.Colour == "#FFB81C" && a.Rank == 4 && a.Rarity == "legendary"), $"group {group.ActorId} of {size} has {string.Join(", ", its)}");
    }
    var (refused, _) = await Host.PostAsync("monsters/auras", new { token = "not-a-token" });
    Failure.Unless(refused == HttpStatusCode.Unauthorized, $"a false token is answered {refused}");
    return $"{auras.Count} auras for {groups.Count} groups; refused without a session";
});
await Step("ascended: a Legendary fight at Exalted has 2 x 4 times the life, and is won", async () =>
{
    // It has only its starting equipment: on its points alone, the modifiers drawn could have it lose on every map.
    await ana.SendAsync(new CharacterCharacteristicUpgradeRequest(0, 0, 795, 0, 0, 200));
    foreach (string stat in new[] { "vit 6000", "str 1500", "int 1500", "cha 1500", "agi 1500" })
    {
        int said = ana.Mark;
        await ana.SayAsync($".stats {stat}");
        await ana.ExpectAsync<TextInformationEvent>(from: said);
    }
    await Player.UntilAsync(() => (long)Row("RemainingPoints") == 0, "its points spent");
    int mark = ana.Mark;
    ana.Monsters.Clear();
    var tally = await FightUntilAsync(won: 1, monsterLevel: 30, from: 21);
    var told = await ana.ExpectAsync<TextInformationEvent>(m => m.Parameters.Any(p => p.StartsWith("Ascended Monsters in this fight")), mark);
    Failure.Unless(!ana.Monsters.IsEmpty, "no monster's life was seen");
    foreach (var (gid, grade, life) in ana.Monsters.Values)
        Failure.Unless(life == 8 * LifeOf(gid, grade), $"monster {gid} of grade {grade} has {life} life, and {LifeOf(gid, grade)} of its own");
    return $"{string.Join(", ", ana.Monsters.Values.Select(m => $"monster {m.Gid} with {m.Life} life"))}; {tally.Casts} casts; {told.Parameters[0].Split('\n')[1]}";
});
await Step("shards: every Legendary monster of that fight gave its shard, shown at the end and stored once", async () =>
{
    var results = ana.Last<FightEndEvent>(0)!.Results;
    int monsters = results.Count(r => r.Fighter.FighterId < 0);
    long stored = Shards(21833);
    // Exalted gives each a 50 % chance of one more.
    Failure.Unless(stored >= monsters && stored <= 2 * monsters, $"{monsters} Legendary monsters left {stored} shards");
    int shown = results.Single(r => r.Fighter.FighterId == anaId).Rewards.LootGroups.SelectMany(g => g.Objects.Concat(g.InventoryObjects)).Where(o => o.Id == 21833).Sum(o => o.Quantity);
    Failure.Unless(shown == stored, $"the end screen shows {shown} and the bag has {stored}");
    await ana.ExpectAsync<ObjectAddedEvent>(o => o.Object.Item.Gid == 21833);
    return $"{monsters} monster(s), {stored} Legendary shard(s)";
});
await Step("shards: traded with an NPC in the game's own window, a hundred for one", async () =>
{
    const int each = 100;
    await ana.SayAsync($".item 21829 {3 * each + 5}");
    await Player.UntilAsync(() => Shards(21829) == 3 * each + 5, "the Common shards of the test");
    using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(host.Root, "content", "ascendia", "characters.json")));
    var rows = file.RootElement.GetProperty("characters").EnumerateArray().ToList();
    int place = rows.FindIndex(r => r.TryGetProperty("trades", out _));
    int map = rows[place].GetProperty("map").GetInt32(), trader = -960001 - place;
    if (ana.Map != map)
    {
        await ana.SayAsync($".teleport {map}");
        await Player.UntilAsync(() => ana.Map == map && ana.Actors.ContainsKey(trader), "the trader's map");
    }
    long uid = (long)host.Query("world.db", "SELECT Uid FROM CharacterItems WHERE CharacterId = $c AND Gid = 21829", ("$c", anaId))[0][0]!;
    int mark = ana.Mark;
    await ana.SendAsync(new NpcGenericActionRequest(2, map, trader));
    await ana.ExpectAsync<ExchangeNpcTradeStartedEvent>(m => m.NpcId == trader, mark);
    await ana.SendAsync(new ExchangeObjectMoveRequest(3 * each + 5, (int)uid));
    var offer = await ana.ExpectAsync<ExchangeObjectsAddedEvent>(m => m.Remote, mark);
    Failure.Unless(offer.Objects.Count == 1 && offer.Objects[0].Item.Gid == 21830 && offer.Objects[0].Item.Quantity == 3, "the trader does not offer 3 Uncommon shards");
    await ana.SendAsync(new ExchangeReadyRequest(true));
    var left = await ana.ExpectAsync<ExchangeLeaveEvent>(from: mark);
    Failure.Unless(left.Success && Shards(21829) == 5 && Shards(21830) == 3, $"{Shards(21829)} Common and {Shards(21830)} Uncommon after it");
    return $"{3 * each + 5} Common became 5 and 3 Uncommon, {each} for each";
});
await Step("spells: a slot and -1 AP are bought for one spell, worn, and paid by its casts", async () =>
{
    var have = new[] { 21829, 21830, 21833 }.ToDictionary(g => g, Shards);
    foreach (var (gid, count) in new[] { (21829, 500), (21830, 1000), (21833, 30) }) await ana.SayAsync($".item {gid} {count}");
    await Player.UntilAsync(() => Shards(21829) == have[21829] + 500 && Shards(21830) == have[21830] + 1000 && Shards(21833) == have[21833] + 30, "the shards of the test");
    long cost = (long)host.Query("world.db", "SELECT APCost FROM SpellLevels WHERE SpellId = $s ORDER BY Grade DESC LIMIT 1", ("$s", IopSpell))[0][0]!;
    foreach (var (words, answer) in new[] { ("equip ap", "is not unlocked"), ("slot", "Slot 1 of"), ("unlock ap", "-1 AP is unlocked"), ("unlock cooldown", "no cooldown"), ("equip ap", "in slot 1"), ("slot", "You have") })
        await SpellAsync(words, answer);
    Failure.Unless(have.All(h => Shards(h.Key) == h.Value), "the costs were not taken as they were");

    int mark = ana.Mark;
    await FightUntilAsync(won: 1, monsterLevel: 20, onTurn: () => SpellAsync("remove 1", "Not during a fight"));
    var told = await ana.ExpectAsync<ApplySpellModifierEvent>(m => m.ActorId == anaId && m.Modifier!.SpellId == IopSpell, mark);
    Failure.Unless(told.Modifier is { ModifierType: (SpellModifierType)5, Context: 1 }, $"the client was told {told.Modifier}");
    var paid = ana.Spent(mark);
    Failure.Unless(paid.Count > 0 && paid.All(p => p == cost - 1), $"casts of a {cost} AP spell cost {string.Join(", ", paid)}");
    return $"1000 Uncommon, 500 Common and 30 Legendary taken; {paid.Count} cast(s) cost {cost - 1} AP instead of {cost}; no change in a fight";
});
await Step("spells: the window shows the slot and the figures, and does what the command does", async () =>
{
    var (_, seen) = await WindowAsync();
    var spell = seen.GetProperty("spell");
    var ap = spell.GetProperty("figures").EnumerateArray().Single(f => f.GetProperty("name").GetString() == "AP cost");
    int plain = int.Parse(ap.GetProperty("plain").GetString()!), now = int.Parse(ap.GetProperty("now").GetString()!);
    Failure.Unless(spell.GetProperty("slots")[0].GetProperty("worn").GetProperty("id").GetString() == "ap" && now == plain - 1, $"it shows {spell}");
    int count = seen.GetProperty("spells").GetArrayLength();

    Failure.Unless(Said(await WindowAsync("remove", slot: 1)).Contains("is empty") && Said(await WindowAsync("equip", "ap", 1)).Contains("in slot 1"), "the enhancement did not come out and go back in");
    Failure.Unless(Said(await WindowAsync("unlock", "flame")).Contains("You have"), "an enhancement was given without the shards");
    var epic = Shards(21832);
    await ana.SayAsync(".item 21832 100");
    await Player.UntilAsync(() => Shards(21832) == epic + 100, "the shards of the test");
    Failure.Unless(Said(await WindowAsync("unlock", "flame")).Contains("is unlocked") && Shards(21832) == epic, "Flame Strike was not sold for 100 Epic");
    Failure.Unless((await WindowAsync("unlock", "gold")).Code == HttpStatusCode.BadRequest && (await WindowAsync("burn")).Code == HttpStatusCode.BadRequest
        && (await Host.PostAsync("ascendia/spells", new { token = "not-a-token", spell = IopSpell })).Status == HttpStatusCode.Unauthorized, "a request that makes no sense was taken");
    return $"{count} spells; {plain} AP and {now} with -1 AP; Flame Strike sold for 100 Epic";

    static string Said((HttpStatusCode Code, System.Text.Json.JsonElement Body) answer) => answer.Body.GetProperty("said").GetString()!;
    Task<(HttpStatusCode Code, System.Text.Json.JsonElement Body)> WindowAsync(string what = "", string enhancement = "", int slot = 0)
        => Host.PostAsync("ascendia/spells", new Dictionary<string, object> { ["token"] = anaToken, ["spell"] = IopSpell, ["do"] = what, ["enhancement"] = enhancement, ["slot"] = slot });
});
await Step("gear: Aguria opens the trade, and refuses a piece that is not Ascended", async () =>
{
    using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(host.Root, "content", "ascendia", "characters.json")));
    var rows = file.RootElement.GetProperty("characters").EnumerateArray().ToList();
    int place = rows.FindIndex(r => r.TryGetProperty("trades", out var what) && what.GetString() == "gear");
    int map = rows[place].GetProperty("map").GetInt32(), buyer = -960001 - place;
    if (ana.Map != map)
    {
        await ana.SayAsync($".teleport {map}");
        await Player.UntilAsync(() => ana.Map == map && ana.Actors.ContainsKey(buyer), "Aguria's map");
    }
    int mark = ana.Mark;
    await ana.SendAsync(new NpcGenericActionRequest(2, map, buyer));
    await ana.ExpectAsync<ExchangeNpcTradeStartedEvent>(m => m.NpcId == buyer, mark);
    long ring = (long)Uid($"Position = {Bag} AND Gid <> 21829")!;
    await ana.SendAsync(new ExchangeObjectMoveRequest(1, (int)ring));
    await ana.ExpectAsync<TextInformationEvent>(m => m.Parameters.Any(p => p.Contains("Only Ascended gear")), mark);
    await ana.SendAsync(new DialogLeaveRequest());
    await ana.ExpectAsync<ExchangeLeaveEvent>(from: mark);
    return "the window opened on Aguria, who took nothing plain";
});
await Step("soul stones: Revoke sells one for kamas in the Royal Gobball's room", async () =>
{
    const int BossRoom = 121374211, Stone = 9686, Price = 5000;
    using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(host.Root, "content", "ascendia", "characters.json")));
    int revoke = -960001 - file.RootElement.GetProperty("characters").EnumerateArray().ToList().FindIndex(r => r.TryGetProperty("rooms", out _));
    long from = ana.Map;
    await ana.SayAsync($".teleport {BossRoom}");
    await Player.UntilAsync(() => ana.Map == BossRoom && ana.Actors.ContainsKey(revoke), "Revoke in the boss's room");
    int mark = ana.Mark;
    await ana.SayAsync($".kamas {Price}");
    // What the fights paid came with their results, so the whole figure is read from the server's word on it.
    long kamas = (await ana.ExpectAsync<KamasUpdateEvent>(from: mark)).Quantity - Price;
    mark = ana.Mark;
    await ana.SendAsync(new NpcGenericActionRequest(1, BossRoom, revoke));
    var shop = await ana.ExpectAsync<ExchangeNpcShopStartedEvent>(from: mark);
    Failure.Unless(shop.SellerId == revoke && shop.Objects.Select(o => o.ObjectGid).SequenceEqual([9686, 9687, 9688, 9689, 9690]), "his shop does not have the five stones");
    await ana.SendAsync(new ExchangeBuyRequest(Stone, 1));
    await ana.ExpectAsync<ExchangeBoughtEvent>(from: mark);
    await Player.UntilAsync(() => ana.Kamas == kamas && Uid("Gid = " + Stone) is not null, "the stone, paid for");
    await ana.SendAsync(new DialogLeaveRequest());
    await ana.ExpectAsync<ExchangeLeaveEvent>(from: mark);
    await ana.SayAsync($".teleport {from}");
    await Player.UntilAsync(() => ana.Map == from, "the map before");
    return $"a click opened his shop, and a small stone cost {Price} kamas";
});
await Step("forge: a Spark Dofus is raised with shards and worn", async () =>
{
    const int Spark = 21834, DofusSlot = 9;
    // One of a command has no figures yet; its first rank is free and the next is paid.
    await ana.SayAsync($".item {Spark}");
    await Player.UntilAsync(() => Uid("Gid = " + Spark) is not null, "the Spark Dofus");
    int uid = checked((int)(long)Uid("Gid = " + Spark)!);
    long common = Shards(21829);
    await ana.SayAsync(".item 21829 200");
    await Player.UntilAsync(() => Shards(21829) == common + 200, "the shards of the test");
    foreach (int rank in new[] { 1, 2 })
    {
        int mark = ana.Mark;
        await ana.SayAsync(".dofus upgrade");
        await ana.ExpectAsync<TextInformationEvent>(m => m.Parameters.Any(p => p.Contains($"now rank {rank}")), mark);
        await ana.ExpectAsync<ObjectModifiedEvent>(m => m.Object?.Item?.Gid == Spark, mark);
    }
    Failure.Unless(Shards(21829) == common, $"{common + 200 - Shards(21829)} Common shards were taken");
    ana.Bag.TryAdd(uid, (Spark, Bag));
    await ana.SendAsync(new ObjectSetPositionRequest(1, uid, DofusSlot));
    await Player.UntilAsync(() => ana.Bag[uid].Position == DofusSlot && Stored(uid) == DofusSlot, "the Dofus slot");
    return "rank 2 for 200 Common, told to the client, and worn in a Dofus slot";
});
await Step("spells: Flame Strike falls once on whoever the spell hits", async () =>
{
    // Test setup: only the added line in the slot, so that every blow of fire is its own.
    var (_, put) = await Host.PostAsync("ascendia/spells", new { token = anaToken, spell = IopSpell, @do = "equip", enhancement = "flame", slot = 1 });
    Failure.Unless(put.GetProperty("spell").GetProperty("slots")[0].GetProperty("worn").GetProperty("id").GetString() == "flame", $"answered {put.GetProperty("said")}");
    int mark = ana.Mark;
    // One that outlives the spell's own line.
    await FightUntilAsync(won: 1, monsterLevel: 30, from: 21);
    await SpellAsync("equip ap 1", "in slot 1");
    // The spell has one line of its own, of Air, in an area. Whoever that one kills takes no other.
    int fire = ana.Blows(mark, 99), own = ana.Blows(mark, 98), casts = ana.Spent(mark).Count;
    Failure.Unless(fire > 0 && fire <= own, $"{casts} cast(s) dealt {own} blow(s) of Air and {fire} of Fire");
    return $"{casts} cast(s), {own} blow(s) of Air and {fire} of Fire";
});
await Step("quick actions: with auto ready and auto skip a fight starts and its turns pass with nothing pressed", async () =>
{
    var on = await QuickAsync();
    Failure.Unless(on.SequenceEqual(["summons"]), $"a new character has {string.Join(", ", on)} on");
    await QuickAsync("ready", true);
    on = await QuickAsync("skip", true);
    Failure.Unless(on.Order().SequenceEqual(["ready", "skip", "summons"]), $"on are {string.Join(", ", on)}");
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var tally = await FightUntilAsync(won: 1, passing: 3);
    // As they are left, they have to come back after the restart.
    await QuickAsync("ready", false);
    await QuickAsync("loot", true);
    on = await QuickAsync("summons", false);
    Failure.Unless(on.SequenceEqual(["loot"]), $"on are {string.Join(", ", on)}");
    var (unknown, _) = await Host.PostAsync("ascendia/quick", new { token = anaToken, @do = "fly" });
    var (refused, _) = await Host.PostAsync("ascendia/quick", new { token = "not-a-token" });
    Failure.Unless(unknown == HttpStatusCode.BadRequest && refused == HttpStatusCode.Unauthorized, $"answered {unknown} and {refused}");
    return $"three turns passed by themselves, and with it off the fight was won in {tally.Casts} casts";
});
string passSeen = "";
await Step("ascension pass: tiers pay once each, the premium track only once it is granted, and only administrators give any of it", async () =>
{
    var (_, hud) = await Host.PostAsync("ascendia/hud", new { token = anaToken, pass = 1 });
    Failure.Unless(hud.GetProperty("pass").GetProperty("on").GetBoolean(), $"answered {hud.GetProperty("pass")}");
    var (_, before) = await Host.PostAsync("ascendia/pass", new { token = anaToken, @do = "" });
    string season = before.GetProperty("season").GetProperty("id").GetString()!;
    Failure.Unless(before.GetProperty("tiers").GetArrayLength() == 50 && before.GetProperty("daily").GetProperty("tasks").GetArrayLength() == 5
        && before.GetProperty("weekly").GetProperty("weeks")[0].GetProperty("tasks").GetArrayLength() == 3 && before.GetProperty("featured").ValueKind == JsonValueKind.Object, $"answered {before}");
    string name = (string)Row("Name");
    var (refused, _) = await Host.PostAsync("ascendia/pass/admin", new { token = beaToken, command = $".pass xp {name} 10000" });
    Failure.Unless(refused is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized, $"a player giving Pass XP was answered {refused}");
    await Host.PostAsync("ascendia/pass/admin", new { token = anaToken, command = $".pass xp {name} 10000" });
    long kamas = (long)Row("Kamas");
    var (_, all) = await Host.PostAsync("ascendia/pass", new { token = anaToken, @do = "claimall", season });
    var (_, again) = await Host.PostAsync("ascendia/pass", new { token = anaToken, @do = "claim", season, tier = 1, track = "free" });
    var (_, paid) = await Host.PostAsync("ascendia/pass", new { token = anaToken, @do = "claim", season, tier = 1, track = "premium" });
    string State(JsonElement window, string track) => window.GetProperty("tiers")[0].GetProperty(track).GetString()!;
    Failure.Unless(all.GetProperty("tier").GetInt32() >= 10 && all.GetProperty("waiting").GetInt32() == 0 && State(again, "freeState") == "claimed" && State(paid, "premiumState") == "premium", $"answered {all.GetProperty("said")}, {again.GetProperty("said")}, {paid.GetProperty("said")}");
    Failure.Unless((long)Row("Kamas") == kamas + 30000, $"{kamas} kamas became {Row("Kamas")}");
    Failure.Unless((long)host.Query("world.db", "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId = $i AND Gid = 21167", ("$i", anaId))[0][0]! == 1, "the double experience potion is not in the bag once");
    await Host.PostAsync("ascendia/pass/admin", new { token = anaToken, command = $".pass premium grant {name}" });
    var (_, premium) = await Host.PostAsync("ascendia/pass", new { token = anaToken, @do = "claimall", season });
    Failure.Unless(State(premium, "premiumState") == "claimed" && premium.GetProperty("waiting").GetInt32() == 0 && (long)Row("Kamas") == kamas + 30000, $"answered {premium.GetProperty("said")}");
    passSeen = PassText(premium);
    int counted = premium.GetProperty("daily").GetProperty("tasks").EnumerateArray().Concat(premium.GetProperty("weekly").GetProperty("weeks")[0].GetProperty("tasks").EnumerateArray()).Count(t => t.GetProperty("progress").GetInt64() > 0);
    return $"{all.GetProperty("said").GetString()} Of 8 challenges, {counted} had moved with the fights before this";
});
await Step("double experience potion: used from the bag, it is gone and its clock runs", async () =>
{
    int mark = ana.Mark;
    await ana.SendAsync(new ObjectUseRequest(Convert.ToInt32(Uid("Gid = 21167"))));
    await Player.UntilAsync(() => (long)host.Query("world.db", "SELECT COUNT(*) FROM CharacterBoosts WHERE CharacterId = $i AND Kind = 'experience'", ("$i", anaId))[0][0]! == 1, "the potion to work");
    Failure.Unless(Uid("Gid = 21167") == null, "the potion is still in the bag");
    var (_, seen) = await Host.PostAsync("ascendia/pass", new { token = anaToken, @do = "" });
    return $"{seen.GetProperty("boosts")[0].GetProperty("name").GetString()}, {seen.GetProperty("boosts")[0].GetProperty("left").GetInt64() / 60} minutes left";
});
await Step("persistence: both leave, note the state", async () =>
{
    ana.Dispose();
    bea.Dispose();
    await Task.Delay(3000);
    before = Sheet(); bagBefore = Items(); barBefore = Bar();
    return $"map {before[0][1]}, cell {before[0][2]}, level {before[0][0]}, {bagBefore.Count} objects, {barBefore.Count} spells on the bar";
}, vital: true);
await Step("server stops when asked", async () => $"exit code 0 and every port closed in {(await host.StopAsync(anaToken)).TotalSeconds:0.0} s", vital: true);
// Test setup: the first character still has Snaggleflame, the second becomes one from before any starter pet.
// Only the pet that is worn: a fight before this can have dropped an ordinary one.
host.Query("world.db", "UPDATE CharacterItems SET Gid = $s WHERE CharacterId = $i AND Gid = $g AND Position = $p", ("$i", anaId), ("$g", StarterPet), ("$s", Snaggleflame), ("$p", PetSlot));
host.Query("world.db", "DELETE FROM CharacterItems WHERE CharacterId = $i AND Gid = $g AND Position = $p", ("$i", beaId), ("$g", StarterPet), ("$p", PetSlot));
host.Query("world.db", "DELETE FROM CharacterAscendiaMarks WHERE CharacterId = $i AND Mark = 'gift:starter-pet'", ("$i", beaId));
await Step("server starts again on the same data", async () => $"ready in {(await host.StartAsync()).TotalSeconds:0} s", vital: true);
await Step("pet: at the start Snaggleflame becomes it, a character from before is given one, and nobody a second", () =>
{
    foreach (long id in new[] { anaId, beaId })
    {
        long held = (long)host.Query("world.db", "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId = $i AND Gid = $g AND Position = $p", ("$i", id), ("$g", StarterPet), ("$p", PetSlot))[0][0]!;
        Failure.Unless(held == 1, $"{id} wears {held}");
    }
    return Task.FromResult("one each, worn");
});
await Step("persistence: same character after the restart", async () =>
{
    Same("character", before, Sheet());
    Same("inventory", bagBefore, Items());
    Same("spell bar", barBefore, Bar());
    anaToken = await Host.LoginAsync("smokeana", "Smoke-pass-1");
    ana = new Player();
    var list = await ana.ConnectAsync("smokeana", await Host.GameTokenAsync(anaToken));
    Failure.Unless(list.Any(c => c.Id == anaId), "the character is gone from the list");
    await ana.EnterAsync(anaId);
    Failure.Unless(ana.Map == (long)before[0][1]!, $"it came back on map {ana.Map}");
    await Player.UntilAsync(() => ana.Bag.Count == bagBefore.Count, "the whole inventory");
    Failure.Unless(ana.Bag[wornUid].Position == RingSlot, "the ring is no longer worn");
    int mark = ana.Mark;
    await ana.SayAsync(".difficulty");
    await ana.ExpectAsync<TextInformationEvent>(m => m.Parameters.Any(p => p.StartsWith("Your world difficulty: Exalted")), mark);
    await SpellAsync("", "slot 1 -1 AP");
    return $"level, experience, kamas, position, difficulty, the spell's slot, {bagBefore.Count} objects and {barBefore.Count} bar slots identical, and it plays";
});
await Step("ascension pass: the account is where it was after the restart", async () =>
{
    var (_, now) = await Host.PostAsync("ascendia/pass", new { token = anaToken, @do = "" });
    Failure.Unless(passSeen.Length > 0 && PassText(now) == passSeen, $"{passSeen}\nbecame\n{PassText(now)}");
    return $"tier {now.GetProperty("tier").GetInt32()}, {now.GetProperty("xp").GetInt64()} Pass XP";
});
await Step("quick actions: the switches are as they were left after the restart", async () =>
{
    var on = await QuickAsync();
    Failure.Unless(on.SequenceEqual(["loot"]), $"on are {string.Join(", ", on)}");
    return "loot mode on, summon control off";
});
await Step("ascended: the same monsters are the same Ascended ones after the restart", async () =>
{
    string now = await AscendedOnAsync(keptMap);
    Failure.Unless(now == keptAscended, $"map {keptMap} had:\n{keptAscended}\nand now has:\n{now}");
    return "every rarity and modifier of that map is unchanged";
});
await Step("rates: an additional character earns 5x experience", async () =>
{
    // Test setup: the account's first character is offline, and is given a level to catch up with.
    host.Query("world.db", "UPDATE Characters SET Level = 5 WHERE Id = $i", ("$i", beaId));
    beaToken = await Host.LoginAsync("smokebea", "Smoke-pass-1");
    bea = new Player(Host.OtherHome);
    await bea.ConnectAsync("smokebea", await Host.GameTokenAsync(beaToken, Host.OtherHome));
    long second = (await bea.CreateAsync("Smokesecond", Iop, IopHead)).Single(c => c.Id != beaId).Id;
    await bea.EnterAsync(second);
    Failure.Unless(bea.Map == TutorialIsland, $"a new character entered on map {bea.Map}, not on the tutorial island");
    int shown = (await bea.ExpectAsync<ServerExperienceModifierEvent>()).ExperiencePercentage;
    Failure.Unless(shown == 525, $"the client was told {shown} %");
    return $"the client is told {shown} % (105 %, five times) while the first character is higher";
});
await Step("tutorial: Vaelor's words reach the client, line after line, and lead to Brannik", async () =>
{
    using var cast = JsonDocument.Parse(File.ReadAllText(Path.Combine(host.Root, "content", "ascendia", "characters.json")));
    int vaelor = -960001 - cast.RootElement.GetProperty("characters").EnumerateArray().ToList().FindIndex(r => r.TryGetProperty("role", out var role) && role.GetString() == "vaelor");
    int mark = bea.Mark, lines = 0;
    await bea.SendAsync(new NpcGenericActionRequest(3, TutorialIsland, vaelor));
    var question = await bea.ExpectAsync<NpcDialogQuestionEvent>(from: mark);
    Failure.Unless(question.DialogParams[0].StartsWith("Ah, another adventurer!"), $"he begins with \"{question.DialogParams[0]}\"");
    foreach (string answer in new[] { "Continue", "Continue", "What is Ascension?", "Continue", "Where do I begin?", "Continue", "Continue" })
    {
        lines++;
        var reply = question.VisibleReplies.FirstOrDefault(r => question.DialogParams.Contains($"{r.ReplyId}={answer}"));
        Failure.Unless(reply != null, $"\"{answer}\" cannot be answered to \"{question.DialogParams[0]}\"");
        mark = bea.Mark;
        await bea.SendAsync(new NpcDialogReplyRequest(reply!.ReplyId));
        if (lines < 7) question = await bea.ExpectAsync<NpcDialogQuestionEvent>(from: mark);
    }
    await bea.ExpectAsync<DialogLeaveEvent>(from: mark);
    long step = (long)host.Query("world.db", "SELECT t.Step FROM CharacterTutorial t JOIN Characters c ON c.Id = t.CharacterId WHERE c.Name = 'Smokesecond'")[0][0]!;
    Failure.Unless(step == 1, $"the tutorial is at step {step}");
    return $"{lines} lines, and the next is Brannik";
});
await Step("dungeons: the window lists them all, and a click leads to the door of one, but not out of the tutorial", async () =>
{
    var (status, seen) = await Host.PostAsync("ascendia/dungeons", new { token = anaToken });
    Failure.Unless(status == HttpStatusCode.OK && !seen.GetProperty("gone").GetBoolean(), $"the list was answered {status}");
    var listed = seen.GetProperty("dungeons").EnumerateArray().ToList();
    Failure.Unless(listed.Count > 100, $"only {listed.Count} dungeons");
    Failure.Unless(seen.GetProperty("groups").GetArrayLength() == 3 && seen.GetProperty("together").GetInt32() >= 1, "solo, duo and team are missing");
    var to = listed.First(d => d.GetProperty("level").GetInt32() >= 50);
    int id = to.GetProperty("id").GetInt32();
    long left = ana.Map;
    (status, seen) = await Host.PostAsync("ascendia/dungeons", new { token = anaToken, go = id });
    Failure.Unless(status == HttpStatusCode.OK && seen.GetProperty("gone").GetBoolean(), $"the trip was answered {status}: {seen.GetProperty("said").GetString()}");
    await Player.UntilAsync(() => ana.Map != left, "the map of the dungeon's door");
    long door = ana.Map;
    (_, seen) = await Host.PostAsync("ascendia/dungeons", new { token = anaToken, go = id });
    Failure.Unless(seen.GetProperty("said").GetString()!.Contains("You are already"), "it left again from the door it is at");
    (_, seen) = await Host.PostAsync("ascendia/dungeons", new { token = beaToken, go = id });
    Failure.Unless(!seen.GetProperty("gone").GetBoolean() && seen.GetProperty("said").GetString()!.Length > 0 && bea.Map == TutorialIsland, "a character in the tutorial was let go");
    return $"{listed.Count} dungeons; from map {left} to {door}, the door of {to.GetProperty("name").GetString()}";
});
await Step("quick actions: to the saved zaap, and the bank opened there and closed", async () =>
{
    long left = ana.Map;
    await QuickAsync("zaap");
    await Player.UntilAsync(() => ana.Map != left && ana.Actors.ContainsKey(anaId), "the map of the saved zaap");
    int mark = ana.Mark;
    await QuickAsync("bank");
    await ana.ExpectAsync<ExchangeStartedWithStorageEvent>(e => e.ExchangeType == ExchangeType.Bank, mark);
    await QuickAsync("bank");
    await ana.ExpectAsync<ExchangeLeaveEvent>(from: mark);
    return $"from map {left} to {ana.Map}";
});
await Step("home button: it leads to the island, where Dorrin is", async () =>
{
    long left = ana.Map;
    Failure.Unless(left != TutorialIsland, "the first player is on the island already");
    var (status, _) = await Host.PostAsync("ascendia/home", new { token = anaToken });
    Failure.Unless(status == HttpStatusCode.OK, $"the button was answered {status}");
    using var cast = JsonDocument.Parse(File.ReadAllText(Path.Combine(host.Root, "content", "ascendia", "characters.json")));
    int dorrin = -960001 - cast.RootElement.GetProperty("characters").EnumerateArray().ToList().FindIndex(r => r.GetProperty("name").GetString() == "Dorrin");
    await Player.UntilAsync(() => ana.Map == TutorialIsland && ana.Actors.ContainsKey(dorrin), "the island with Dorrin");
    return $"from map {left}";
});
await Step("forge: its window tells the recipes and the gear, and takes nothing for what it can't do", async () =>
{
    var (_, hud) = await Host.PostAsync("ascendia/hud", new { token = anaToken, forge = 1 });
    Failure.Unless(hud.GetProperty("forge").GetProperty("on").GetBoolean(), $"answered {hud.GetProperty("forge")}");
    Failure.Unless(hud.GetProperty("forge").GetProperty("makes").EnumerateArray().Any(m => m.GetProperty("item").GetInt32() == 21840 && m.GetProperty("recipe").GetString() == "infernal"), $"answered {hud.GetProperty("forge")}");
    var (_, open) = await Host.PostAsync("ascendia/forge", new { token = anaToken, @do = "open" });
    int recipes = open.GetProperty("recipes").GetArrayLength(), tiers = open.GetProperty("gear").GetProperty("tiers").GetArrayLength();
    Failure.Unless(recipes == 2 && tiers == 5 && open.GetProperty("chosen").GetString() != "", $"answered {open}");
    var (_, craft) = await Host.PostAsync("ascendia/forge", new { token = anaToken, @do = "craft", recipe = "infernal" });
    Failure.Unless(!craft.GetProperty("done").GetBoolean() && craft.GetProperty("said").GetString()!.Contains("still need"), $"answered {craft.GetProperty("said")}");
    var (_, ascend) = await Host.PostAsync("ascendia/forge", new { token = anaToken, @do = "ascend", piece = 1, rarity = "common" });
    Failure.Unless(!ascend.GetProperty("done").GetBoolean(), $"answered {ascend.GetProperty("said")}");
    var (left, _) = await Host.PostAsync("ascendia/forge", new { token = anaToken, @do = "leave" });
    var (wrong, _) = await Host.PostAsync("ascendia/forge", new { token = anaToken, @do = "melt" });
    Failure.Unless(left == HttpStatusCode.OK && wrong == HttpStatusCode.BadRequest, $"leaving was answered {left}, nonsense {wrong}");
    return $"{recipes} recipes and {open.GetProperty("gear").GetProperty("pieces").GetArrayLength()} worn pieces of gear";
});
await Step("one account per address: the place is free once the first player leaves", async () =>
{
    ana.Dispose();
    await Host.GameClosedAsync(anaToken);
    carlToken = await Host.LoginAsync("smokecarl", "Smoke-pass-1");
    using var carl = new Player();
    // The first player's session is taken out once its character is saved, a moment after the socket closes.
    await Task.Delay(3000);
    int count = (await carl.ConnectAsync("smokecarl", await Host.GameTokenAsync(carlToken))).Count;
    return $"the other account reached its character list ({count} characters) from the same address";
});
await Step("server stops a second time, with a player online", async () => $"exit code 0 in {(await host.StopAsync(anaToken)).TotalSeconds:0.0} s");

ana.Dispose();
Console.WriteLine($"\n{passed} passed, {failed} failed, {skipped} not run.");
if (keepLog || failed > 0) { string log = Path.Combine(Path.GetTempPath(), "ascendia-smoke-server.log"); File.WriteAllText(log, host.Log); Console.WriteLine($"Server log: {log}"); }
return failed + skipped == 0 ? 0 : 1;

async Task Step(string name, Func<Task<string>> run, bool vital = false)
{
    if (broken) { skipped++; Console.WriteLine($"SKIP  {name}: an earlier step it needs failed"); return; }
    try { string seen = await run(); passed++; Console.WriteLine($"PASS  {name}: {seen}"); }
    catch (Exception ex) { failed++; broken = vital; Console.WriteLine($"FAIL  {name}: {(ex is Failure ? ex.Message : ex)}"); }
}

// What the pass keeps of an account, without its clocks.
static string PassText(JsonElement w) => string.Join('|', w.GetProperty("xp"), w.GetProperty("premium"), w.GetProperty("tiers").GetRawText(), w.GetProperty("daily").GetProperty("tasks").GetRawText(), w.GetProperty("weekly").GetProperty("weeks").GetRawText());
object? Uid(string where) => host.Query("world.db", $"SELECT Uid FROM CharacterItems WHERE CharacterId = $i AND {where}", ("$i", anaId)).FirstOrDefault()?[0];
long Shards(int gid) => (long)host.Query("world.db", "SELECT COALESCE(SUM(Quantity), 0) FROM CharacterItems WHERE CharacterId = $i AND Gid = $g", ("$i", anaId), ("$g", gid))[0][0]!;
long Stored(int uid) => (long)host.Query("world.db", "SELECT Position FROM CharacterItems WHERE Uid = $u", ("$u", uid))[0][0]!;
object Row(string column) => host.Query("world.db", $"SELECT {column} FROM Characters WHERE Id = $i", ("$i", anaId))[0][0]!;
async Task SpellAsync(string words, string answer)
{
    int mark = ana.Mark;
    await ana.SayAsync($".spell {IopSpell} {words}");
    await ana.ExpectAsync<TextInformationEvent>(m => m.Parameters.Any(p => p.Contains(answer)), mark);
}
string AscendiaRow(string column) => (string)host.Query("world.db", $"SELECT {column} FROM CharacterAscendia WHERE CharacterId = $i", ("$i", anaId))[0][0]!;
List<object?[]> Sheet() => host.Query("world.db", "SELECT Level, MapId, CellId, Experience, Kamas, RemainingPoints, Breed, Sex, HeadId, Name FROM Characters WHERE Id = $i", ("$i", anaId));
List<object?[]> Items() => host.Query("world.db", "SELECT Uid, Gid, Quantity, Position, Effects FROM CharacterItems WHERE CharacterId = $i ORDER BY Uid", ("$i", anaId));
List<object?[]> Bar() => host.Query("world.db", "SELECT Slot, SpellId FROM CharacterSpellBar WHERE CharacterId = $i ORDER BY Slot", ("$i", anaId));

static void Same(string what, List<object?[]> was, List<object?[]> now)
{
    static string Text(List<object?[]> rows) => string.Join('\n', rows.Select(r => string.Join('|', r)));
    Failure.Unless(Text(was) == Text(now), $"the {what} changed:\n{Text(was)}\nbecame\n{Text(now)}");
}

(long Target, List<int> Path) WayOut(Player player)
{
    using var ways = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(repository, "datos", "map_neighbours.json")));
    var here = ways.RootElement.GetProperty(player.Map.ToString());
    var edges = Board.Floor(repository, "map_edge_cells.json", player.Map);
    var floor = Board.Floor(repository, "map_walkable_cells.json", player.Map);
    floor.UnionWith(edges);
    var sides = new (string Name, Func<int, bool> On)[]
    {
        ("right", c => c % 14 == 13), ("left", c => c % 14 == 0), ("top", c => c < 28), ("bottom", c => c >= 532),
    };
    foreach (var (name, on) in sides)
    {
        long to = here.GetProperty(name).GetInt64();
        if (to <= 0) continue;
        foreach (int cell in edges.Where(on))
            if (Board.Path(player.Cell, cell, floor) is { Count: > 0 } path) return (to, path);
    }
    throw new Failure($"no way out of map {player.Map}");
}

// One or two monsters, up to a level and of the given kinds.
static bool Easy(ActorPositionInformation actor, int level, HashSet<long>? kinds, int from = 0)
{
    if (actor.ActorInformation?.ActorCase is not ActorInformationCaseRolePlayActor { Value.ActorCase: RolePlayActorCaseMonsterGroupActor { Value.Identification: var group } }) return false;
    return group.Underlings.Count <= 1 && group.Underlings.Append(group.MainCreature).All(m => m.Level >= from && m.Level <= level && kinds?.Contains(m.Gid) != false);
}

// Hunts easy groups until enough fights are won or the level is reached. Most level 1
// monsters are worth 0 experience in the game's own data; "paying" keeps to those that are not.
async Task<(int Casts, int Damaging)> FightUntilAsync(int won = int.MaxValue, long untilLevel = long.MaxValue, bool paying = false, int monsterLevel = 1, int from = 0, Func<Task>? onTurn = null, int passing = 0)
{
    int wins = 0, casts = 0, damaging = 0;
    var paid = paying ? host.Query("world.db", "SELECT Id FROM Monsters WHERE json_extract(Grades, '$.Array[0].gradeXp') > 0").Select(r => (long)r[0]!).ToHashSet() : null;
    var maps = Maps(paying, monsterLevel, from);
    for (int round = 0; round < 2; round++)
        foreach (long map in maps)
        {
            await GoAsync(map);
            await Task.Delay(500);
            var group = ana.Actors.Values.FirstOrDefault(a => Easy(a, monsterLevel, paid, from));
            if (group == null) continue;
            var (victory, c, d) = await FightAsync(group.ActorId, onTurn, passing);
            casts += c; damaging += d;
            if (victory) wins++;
            await Task.Delay(1000);
            if (wins >= won || (long)Row("Level") >= untilLevel) return (casts, damaging);
        }
    return wins >= won ? (casts, damaging) : untilLevel < long.MaxValue ? (casts, damaging) : throw new Failure($"no fight won in {casts} casts");
}

// Maps of small groups, all of them between two levels.
List<long> Maps(bool paying, int level, int from) => host.Query("world.db", """
    SELECT DISTINCT MapId FROM MapMobs WHERE json_array_length(MembersJson) <= 2
    AND NOT EXISTS (SELECT 1 FROM json_each(MembersJson) WHERE json_extract(value, '$.level') NOT BETWEEN $from AND $level OR $paying AND json_extract(value, '$.id') NOT IN
    (SELECT Id FROM Monsters WHERE json_extract(Grades, '$.Array[0].gradeXp') > 0)) ORDER BY MapId NOT BETWEEN 153800000 AND 154700000, MapId LIMIT 60
    """, ("$paying", paying), ("$level", level), ("$from", from)).Select(r => (long)r[0]!).ToList();

async Task GoAsync(long map)
{
    if (ana.Map == map) return;
    await ana.SayAsync($".teleport {map}");
    await Player.UntilAsync(() => ana.Map == map && ana.Actors.ContainsKey(anaId), $"map {map}");
}

async Task<string> AscendedOnAsync(long map)
{
    await GoAsync(map);
    await Task.Delay(500);
    int mark = ana.Mark;
    await ana.SayAsync(".ascended");
    return (await ana.ExpectAsync<TextInformationEvent>(m => m.Parameters.Any(p => p.StartsWith("Ascended Monsters on this map")), mark)).Parameters[0];
}

long LifeOf(long monster, int grade) => (long)host.Query("world.db", """
    SELECT json_extract(g.value, '$.lifePoints') FROM Monsters m, json_each(m.Grades, '$.Array') g
    WHERE m.Id = $m AND json_extract(g.value, '$.grade') = $g
    """, ("$m", monster), ("$g", grade))[0][0]!;

async Task<(bool Won, int Casts, int Damaging)> FightAsync(long group, Func<Task>? onTurn = null, int passing = 0)
{
    int start = ana.Mark, casts = 0, damaging = 0;
    await ana.SendAsync(new AttackMonsterRequest(group));
    await ana.ExpectAsync<FightJoinEvent>(from: start);
    await Task.Delay(1500);
    // The fight can be on another map than the group stood on.
    var floor = Board.Floor(repository, "map_fight_cells.json", ana.Map, "f");
    if (passing == 0) await ana.SendAsync(new FightReadyRequest(true));
    int turnFrom = start;
    // Nothing is sent: the server is ready for it and passes its turns, until that is switched off.
    for (int turn = 0; turn < passing; turn++)
    {
        int mine = 0;
        await Player.UntilAsync(() => (mine = ana.TurnAfter(turnFrom)) > 0, $"turn {turn + 1} to come by itself");
        turnFrom = mine;
    }
    if (passing > 0) await QuickAsync("skip", false);
    for (int turn = 0; turn < 40; turn++)
    {
        FightEndEvent? end = null;
        int mine = 0;
        await Player.UntilAsync(() => (end = Ended()) != null || (mine = ana.TurnAfter(turnFrom)) > 0, "the next turn or the end", 90);
        if (end != null) break;
        turnFrom = mine;
        await Task.Delay(400);
        if (turn == 0 && onTurn != null) await onTurn();
        bool walked = false;
        for (int cast = 0; cast < 2 && Ended() == null && Target() is int target; cast++)
        {
            if (Board.Distance(ana.Fighters[anaId], target) > 3)
            {
                var others = ana.Fighters.Where(f => f.Key != anaId && !ana.Dead.ContainsKey(f.Key)).Select(f => f.Value).ToHashSet();
                var path = Board.Path(ana.Fighters[anaId], target, floor.Except(others).ToHashSet());
                // Three movement points a turn, and fewer when a monster took some: then the server refuses the walk and a shorter one is tried.
                for (int steps = Math.Min(3, path.Count - 2); !walked && steps > 0; steps--)
                    try { await ana.WalkAsync(path.Take(steps + 1).ToList()); break; }
                    catch (Failure) when (Ended() == null) { }
                walked = true;
                if (Board.Distance(ana.Fighters[anaId], target) > 3) break;
            }
            int mark = ana.Mark;
            await ana.SendAsync(new GameActionFightCastRequest(target, IopSpell));
            await Task.Delay(900);
            if (ana.Acted(mark)) casts++;
            if (ana.SawDamage(mark)) damaging++;
        }
        if (Ended() == null) await ana.SendAsync(new FightTurnFinishRequest(false));
    }
    var result = Ended() ?? throw new Failure("the fight did not end in 40 turns");
    await Player.UntilAsync(() => ana.Actors.ContainsKey(anaId) && ana.Map > 0, "the map after the fight");
    return (result.Results.Any(r => r.Outcome == FightOutcome.ResultVictory && r.Fighter.FighterId == anaId), casts, damaging);

    FightEndEvent? Ended() => ana.Last<FightEndEvent>(start);
    int? Target() => ana.Fighters.Where(f => f.Key < 0 && !ana.Dead.ContainsKey(f.Key))
        .Select(f => (int?)f.Value).OrderBy(c => Board.Distance(ana.Fighters[anaId], c!.Value)).FirstOrDefault();
}

// JondoFix's quick-action bar: a press, or none, and what is on after it.
async Task<List<string>> QuickAsync(string press = "", bool on = false)
{
    var (status, seen) = await Host.PostAsync("ascendia/quick", new { token = anaToken, @do = press, on = on ? 1 : 0 });
    Failure.Unless(status == HttpStatusCode.OK, $"\"{press}\" was answered {status}: {seen}");
    return seen.GetProperty("on").EnumerateArray().Select(s => s.GetString()!).ToList();
}

string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;

static string FindRepository()
{
    for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
        if (File.Exists(Path.Combine(folder.FullName, ".jondo-root")) && Directory.Exists(Path.Combine(folder.FullName, "datos"))) return folder.FullName;
    throw new Failure("run it from the repository, or pass --root <path>");
}
