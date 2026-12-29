using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>How far a character is in the tutorial.</summary>
    /// <param name="Required">Whether it may not leave the island before the end: a new character that did not skip it.</param>
    public sealed record TutorialProgress(int Step, bool Required);

    /// <summary>
    /// The tutorial on the Sanctuary of the First Spark, The First Ascension: Vaelor, Brannik, Lysera and Dorrin lead a new
    /// character through its first fights, its first spell enhancement and the Spark Dofus.
    /// </summary>
    /// <remarks>
    /// The step is kept with the character and only goes up, so each reward is given once: a lost fight, a lost connection or a
    /// later visit never brings one back. What is said is in tutorial.json (TutorialWords); the client's windows for it are
    /// JondoFix's (AscendiaGuide.cs), which asks for <see cref="Hud"/>.
    /// A character from before the tutorial has no step and is free to come and go; it can take the lessons if it likes.
    /// </remarks>
    public static class AscendiaTutorial
    {
        public const string Vaelor = "vaelor", Brannik = "brannik", Lysera = "lysera", Dorrin = "dorrin", Zaap = "zaap";

        /// <summary>What a character is to do next. They are kept with it: a new one goes where no character can be yet.</summary>
        internal const int Welcome = 0, FirstFight = 1, AscendedFight = 2, AfterAscended = 3, Shards = 4, Unlock = 5, Equip = 6, Back = 7, AwakenedFight = 8,
            AfterAwakened = 9, Materials = 10, Craft = 11, Crafted = 12, Wear = 13, Final = 14, Staying = 15,
            /// <summary>All done, and the last screen still to be left.</summary>
            Finished = 16,
            Over = 17;

        internal const string Quest = "The First Ascension";

        private static readonly string[] Chapters =
            ["Welcome to Ascendia", "A Lesson in Survival", "Beyond Ordinary Magic", "Awakening the Challenge", "A Spark of Power", "Your Story Begins"];

        /// <summary>One step in the quest's box: its chapter, from 1, the objective and who to go to.</summary>
        /// <param name="First">What has to be done before going there; null for nothing.</param>
        internal sealed record Objective(int Chapter, string Goal, string Who, string? First = null);

        internal static readonly IReadOnlyList<Objective> Objectives =
        [
            new(1, "Speak to Vaelor.", Vaelor),
            new(2, "Speak to Brannik.", Brannik),
            new(2, "Speak to Brannik.", Brannik),
            new(2, "Speak to Brannik.", Brannik),
            new(3, "Speak to Lysera.", Lysera),
            new(3, "Speak to Lysera.", Lysera, "Unlock your first enhancement."),
            new(3, "Speak to Lysera.", Lysera, "Equip your enhancement."),
            new(4, "Return to Brannik.", Brannik),
            new(4, "Speak to Brannik.", Brannik, "Switch your difficulty to Awakened."),
            new(4, "Speak to Brannik.", Brannik),
            new(5, "Speak to Dorrin.", Dorrin),
            new(5, "Speak to Dorrin.", Dorrin, "Craft the Spark Dofus."),
            new(5, "Speak to Dorrin.", Dorrin),
            new(5, "Speak to Dorrin.", Dorrin, "Equip the Spark Dofus."),
            new(6, "Return to Vaelor.", Vaelor),
            new(6, "Speak to Vaelor whenever you are ready to depart.", Vaelor),
            new(6, "Begin your adventure whenever you are ready.", Vaelor),
        ];

        /// <summary>The three fights: the monsters with their grade, whether they are Ascended, and what falls besides.</summary>
        private sealed record Training(IReadOnlyList<(int Monster, int Grade)> Monsters, bool Ascended, IReadOnlyList<int> Gear);

        private static readonly IReadOnlyDictionary<int, Training> Fights = new Dictionary<int, Training>
        {
            // Incarnam's gobballs, and the game's own set for its first level, two or three pieces at a time.
            [FirstFight] = new([(972, 0)], false, [10784, 10785, 10797]),
            [AscendedFight] = new([(973, 1)], true, [10794, 10799]),
            [AwakenedFight] = new([(972, 1), (973, 1)], false, [10798, 10800, 10801]),
        };

        /// <summary>
        /// The game's fight board that fits the island: its cells are on the ground, and its one obstacle is where the fountain
        /// stands. The client fights on that board and JondoFix draws the island over it.
        /// </summary>
        internal const long FoughtLike = 153885958;

        private static readonly ConcurrentDictionary<long, TutorialProgress> _progress = new();

        private static AscendiaGround? Island => AscendiaGrounds.WithZaap.FirstOrDefault();

        // ─── How far ────────────────────────────────────────────────────────────────────

        public static TutorialProgress Of(long characterId) => _progress.GetOrAdd(characterId, id =>
        {
            using var db = AscendiaStore.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT Step, Required FROM CharacterTutorial WHERE CharacterId = $id;";
            command.Parameters.AddWithValue("$id", id);
            using var reader = command.ExecuteReader();
            return reader.Read() ? new TutorialProgress(reader.GetInt32(0), reader.GetInt32(1) != 0) : new TutorialProgress(0, false);
        });

        private static int Write(string sql, long characterId, int from = 0)
        {
            using var db = AscendiaStore.Open();
            using var command = db.CreateCommand();
            command.CommandText = "INSERT OR IGNORE INTO CharacterTutorial (CharacterId) VALUES ($id);";
            command.Parameters.AddWithValue("$id", characterId);
            command.ExecuteNonQuery();
            command.CommandText = sql;
            command.Parameters.AddWithValue("$from", from);
            int rows = command.ExecuteNonQuery();
            _progress.TryRemove(characterId, out _);
            return rows;
        }

        /// <summary>A character just made: it wakes up on the island and stays until the end, or until it skips.</summary>
        public static void Begin(long characterId)
        {
            if (Island is not { } island) return;
            DatabaseManager.SetPlaceOffline(characterId, island.Map, island.Arrive);
            Write("UPDATE CharacterTutorial SET Required = 1 WHERE CharacterId = $id AND Step = $from;", characterId);
        }

        /// <summary>It may leave when it likes: the lessons are skipped.</summary>
        internal static void Release(long characterId) => Write("UPDATE CharacterTutorial SET Required = 0 WHERE CharacterId = $id;", characterId);

        /// <summary>From one step to the next, or to a later one; false when the character was not at it, or no longer is.</summary>
        internal static bool Advance(long characterId, int from, int? to = null)
            => Write($"UPDATE CharacterTutorial SET Step = {to ?? from + 1} WHERE CharacterId = $id AND Step = $from;", characterId, from) == 1;

        /// <summary>For the tests: reads the database again, as a restart does.</summary>
        internal static void ForgetCache() => _progress.Clear();

        /// <summary>Why a character may not leave the island yet; null when it may.</summary>
        internal static string? HoldNotice(GameSession session)
            => session.CharacterId > 0 && Of(session.CharacterId) is { Required: true, Step: < Finished }
                ? $"The zaap opens once {Quest} is complete. Follow the green exclamation point." : null;

        /// <summary>Whether another character of the account has the tutorial behind it, or was there before it.</summary>
        internal static bool MaySkip(GameSession session)
        {
            if (!Of(session.CharacterId).Required) return false;
            using var db = AscendiaStore.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT 1 FROM Characters other JOIN Characters me ON me.AccountId = other.AccountId AND me.Id <> other.Id " +
                                  "LEFT JOIN CharacterTutorial t ON t.CharacterId = other.Id " +
                                  "WHERE me.Id = $id AND (t.CharacterId IS NULL OR t.Required = 0 OR t.Step >= $done) LIMIT 1;";
            command.Parameters.AddWithValue("$id", session.CharacterId);
            command.Parameters.AddWithValue("$done", Finished);
            return command.ExecuteScalar() != null;
        }

        // ─── What they say ──────────────────────────────────────────────────────────────

        /// <summary>A click on one of them, or on the zaap.</summary>
        internal static async Task TalkAsync(GameSession session, AscendiaCharacter who)
        {
            using var scope = SessionContext.Push(session);
            if (session.State.IsInFight) return;
            if (who.Role == Zaap)
            {
                if (Jail.HoldNotice(session) is { } hold) await session.SendAsync(InfoMessages.Notice(hold));
                else await ZaapTravelHandler.OpenDrawnAsync(session);
                return;
            }
            string talk = TalkOf(session, who.Role!);
            // Closed in the middle, it goes on from there.
            await SayAsync(session, who, talk, session.State.Tutorial is { } was && was.Role == who.Role && was.Talk == talk ? was.Page : 0, opens: true);
        }

        /// <summary>What a character has to say to a player now.</summary>
        private static string TalkOf(GameSession session, string role)
        {
            long me = session.CharacterId;
            int step = Of(me).Step;
            return role switch
            {
                Vaelor => step switch { Welcome => "welcome", FirstFight => "begin", < Final => "wait", Final => "final", Staying => "stayed", Finished => "depart", _ => "guide" },
                Brannik => step switch
                {
                    Welcome => "before",
                    FirstFight => "recruit",
                    AscendedFight => "standing",
                    AfterAscended => "ha",
                    < Back => "lysera",
                    Back => "back",
                    AwakenedFight => AwakenedChosen(session) ? "awakened" : "choose",
                    AfterAwakened => "damned",
                    Materials => "dorrin",
                    _ => "after",
                },
                Lysera => step switch
                {
                    < Shards => "before",
                    Shards => "shards",
                    Unlock => SpellAscension.UnlockedAny(me) ? "unlocked" : CanEnhance(session) ? "unlock" : "later",
                    Equip => SpellAscension.WearsAny(me) ? "equipped" : "equip",
                    Back => "brannik",
                    _ => "after",
                },
                _ => step switch
                {
                    // Whoever is not in the middle of the lessons finds his forge open.
                    < Materials => Of(me).Required ? "before" : "open",
                    Materials => "materials",
                    Craft => AscendedForge.HasMade(me, Recipe) ? "crafted" : "craft",
                    Crafted => "crafted",
                    Wear => WearsSpark(session) ? "worn" : "wear",
                    _ => "after",
                },
            };
        }

        /// <summary>The talks that follow at once when what they wait for is done already.</summary>
        private static readonly string[] FollowOn = ["later", "unlocked", "equipped", "awakened", "crafted", "worn"];

        private const string Recipe = "spark";

        private static bool WearsSpark(GameSession session)
            => AscendiaBalance.Current.Forge.Recipe(Recipe) is { } spark && Equipment.WornTemplates(session).Contains(spark.Makes);

        /// <summary>A page of a talk. The template's messages and replies take turns: each page is a new question to the client, and a second click on an answer does not answer the next page too.</summary>
        private static async Task SayAsync(GameSession session, AscendiaCharacter who, string talk, int page, bool opens = false)
        {
            var pages = TutorialWords.Of(who.Role!, talk);
            if (pages.Count == 0) return;
            page = Math.Clamp(page, 0, pages.Count - 1);
            var (says, answers) = pages[page];
            var last = session.State.LastNpcReplies;
            int half = who.Replies!.Count / 2;
            int from = answers.Count <= half && !opens && last.Contains(who.Replies[0]) ? half : 0;
            var replies = answers.Take(who.Replies.Count).Select((a, i) => (Id: who.Replies[from + i], a.Text)).ToList();
            int message = ((session.State.Tutorial?.Message ?? -1) + 1) % who.Messages!.Count;
            session.State.Tutorial = new(who.Role!, talk, page, message);
            session.State.LastNpcReplies = replies.Select(r => (long)r.Id).ToArray();
            if (opens)
            {
                session.State.OpenActorDialogue = who.ContextId;
                await session.SendAsync(new NpcDialogCreationEvent(who.Map, checked((int)who.ContextId)));
            }
            await session.SendAsync(AscendiaCharacters.Question(who.Messages[message], says, replies));
        }

        /// <summary>An answer to one of them. Only what was offered counts, and the step is looked at again.</summary>
        internal static async Task<bool> ReplyAsync(GameSession session, AscendiaCharacter who, long reply)
        {
            using var scope = SessionContext.Push(session);
            int nth = session.State.LastNpcReplies.ToList().IndexOf(reply);
            if (nth < 0 || session.State.Tutorial is not { } at || at.Role != who.Role) return false;
            var pages = TutorialWords.Of(at.Role, at.Talk);
            // The file may have changed since.
            if (at.Page >= pages.Count || nth >= pages[at.Page].Answers.Count) return false;

            string? to = pages[at.Page].Answers[nth].To;
            if (to is { Length: > 0 }) { await SayAsync(session, who, to, 0); return true; }
            if (to == null && at.Page + 1 < pages.Count) { await SayAsync(session, who, at.Talk, at.Page + 1); return true; }

            // The end of it. A lost fight is asked for again from the last question on, not from the beginning.
            int again = Fights.ContainsKey(Of(session.CharacterId).Step) ? pages.ToList().FindLastIndex(p => p.Answers[0].Text != TutorialWords.Continue) : 0;
            session.State.Tutorial = at with { Page = Math.Max(0, again) };
            var then = to == null ? await EndAsync(session, who, at.Talk) : null;
            string next = TalkOf(session, who.Role!);
            if (then == null && to == null && next != at.Talk && FollowOn.Contains(next)) { await SayAsync(session, who, next, 0); return true; }
            session.State.OpenActorDialogue = 0;
            session.State.LastNpcReplies = [];
            await NpcHandler.CloseAsync(session);
            if (then != null) await then();
            return true;
        }

        /// <summary>What a talk heard to its end does. What takes the player away is given back, to be done once the window is closed.</summary>
        private static async Task<Func<Task>?> EndAsync(GameSession session, AscendiaCharacter who, string talk)
        {
            long me = session.CharacterId;
            int step = Of(me).Step;
            switch (talk, step)
            {
                case ("begin", Welcome):
                case ("ha", AfterAscended):
                case ("back", Back):
                case ("damned", AfterAwakened):
                case ("unlocked", Unlock) when SpellAscension.UnlockedAny(me):
                case ("equipped", Equip) when SpellAscension.WearsAny(me):
                case ("crafted", Crafted):
                case ("worn", Wear) when WearsSpark(session):
                case ("stay", Final):
                    await NextAsync(session, step);
                    break;
                case ("recruit", FirstFight):
                case ("standing", AscendedFight):
                case ("awakened", AwakenedFight) when AwakenedChosen(session):
                    return () => FightAsync(session, step);
                case ("shards", Shards):
                    if (await DoneAsync(session, AscendedForge.GiveAsync(session, "tutorial-spell"))) await NextAsync(session, step);
                    break;
                case ("later", Unlock) when !CanEnhance(session):
                    await NextAsync(session, step, Back);
                    break;
                case ("materials", Materials):
                    if (!await GiveWonAsync(session)) break;
                    await NextAsync(session, step);
                    break;
                case ("craft", Craft):
                    if (await GiveWonAsync(session)) return () => LayOutAsync(session, who);
                    break;
                // Made, and the step lost with the connection.
                case ("crafted", Craft) when AscendedForge.HasMade(me, Recipe):
                    await NextAsync(session, step, Wear);
                    break;
                case ("leave", Final or Staying):
                    await NextAsync(session, step, Finished);
                    break;
                case ("gear", _) when Counter.Of("forge") is { } counter:
                    return () => ForgeWindow.Call(session, ForgeWindow.Gear) ? Task.CompletedTask : counter.OpenAsync(session, who);
                case ("depart", Finished):
                    return () => EnterAsync(session);
            }
            return null;
        }

        /// <summary>Whether a spell of the character can take the gift. A Rogue has only bombs at first, which can't: it keeps the gift for later and goes on.</summary>
        private static bool CanEnhance(GameSession session)
        {
            var common = AscendiaBalance.Current.SpellAscension.Enhancements.Where(e => e.Rarity == "common").ToList();
            return SpellAscension.SpellsOf(session).Any(spell => common.Any(e => SpellAscension.Refusal(e, spell, session.State.CharacterLevel) == null));
        }

        /// <summary>Whether the forge did it; if not, the player is told why and can ask again.</summary>
        private static async Task<bool> DoneAsync(GameSession session, Task<ForgeResult> asked)
        {
            var result = await asked;
            if (result.Said.Length > 0) await session.SendAsync(InfoMessages.Notice(result.Said));
            return result.Done;
        }

        private const string UnlockGift = "tutorial-unlock";

        /// <summary>What the fights leave besides gear, and the step after each: the shards of the first unlock and of the Spark Dofus, then its materials.</summary>
        private static readonly (string Gift, int From)[] Gifts = [(UnlockGift, AfterAscended), ("tutorial-shard", AfterAscended), ("tutorial-materials", AfterAwakened)];

        /// <summary>
        /// What the end screen shows a winner of one of the fights, as any other loot. It is given once the fight is over: the
        /// gear by <see cref="FightEndedAsync"/> and the rest, which is bound, by <see cref="GiveWonAsync"/>.
        /// </summary>
        internal static IEnumerable<(int Item, int Count)> Shown(FightInstance fight, GameSession session)
        {
            if (!Fights.TryGetValue(fight.TutorialStep, out var training) || Of(session.CharacterId).Step != fight.TutorialStep) return [];
            var figures = AscendiaBalance.Current.Forge;
            return training.Gear.Where(g => Equipment.HowMany(session, g) == 0).Select(g => (g, 1))
                .Concat(!AscendedForge.Enabled ? [] : Gifts.Where(g => g.From == fight.TutorialStep + 1 && !AscendedForge.HasHad(session.CharacterId, g.Gift))
                    .SelectMany(g => figures.Gift(g.Gift)?.Items ?? []).GroupBy(p => p.Item).Select(p => (p.Key, p.Sum(i => i.Count))));
        }

        /// <summary>The shard and the materials of the fights won, for whoever does not have them yet. Never twice: the forge keeps count, and gives back what was lost before the craft.</summary>
        private static async Task<bool> GiveWonAsync(GameSession session)
        {
            long me = session.CharacterId;
            int step = Of(me).Step;
            if (step is < AfterAscended or >= Finished || AscendedForge.HasMade(me, Recipe)) return true;
            foreach (var (gift, from) in Gifts)
            {
                if (step < from || gift == UnlockGift && step > Unlock && !AscendedForge.AwaitsUnlock(me)) continue;
                // Asked for again as well: what was lost before the craft is given back.
                bool had = AscendedForge.HasHad(me, gift);
                var result = await AscendedForge.GiveAsync(session, gift);
                if (!had || !result.Done) await session.SendAsync(InfoMessages.Notice(result.Said));
                if (!result.Done) return false;
            }
            return true;
        }

        /// <summary>Back on the island, from a fight or into the game: what the last fight left goes into the bag now that it is over.</summary>
        internal static async Task OnMapLoadedAsync(GameSession session)
        {
            using var scope = SessionContext.Push(session);
            if (session.CharacterId > 0 && !session.State.IsInFight && session.MapId == Island?.Map) await GiveWonAsync(session);
        }

        private static async Task NextAsync(GameSession session, int from, int? to = null)
        {
            if (!Advance(session.CharacterId, from, to)) return;
            var next = Objectives[to ?? from + 1];
            await session.SendAsync(InfoMessages.Notice($"<b>{Quest}</b>: {next.First ?? next.Goal}"));
        }

        // ─── The forge ──────────────────────────────────────────────────────────────────

        /// <summary>Why the forge does nothing for a player yet; null once Dorrin has shown it, and for whoever only visits.</summary>
        internal static string? ForgeNotice(GameSession session)
            => session.CharacterId > 0 && Of(session.CharacterId) is { Required: true, Step: < Craft } ? "Dorrin will show you the forge when it is time. Follow the green exclamation point." : null;

        /// <summary>Something came off the forge.</summary>
        internal static async Task MadeAsync(GameSession session, string recipe)
        {
            if (recipe == Recipe && Of(session.CharacterId).Step == Craft) await NextAsync(session, Craft);
        }

        /// <summary>How long the client's window takes to be there for what is laid in it.</summary>
        private const int WindowOpens = 600;

        /// <summary>The forge's window, or Dorrin's own table, with the materials laid out on it: for whoever does not know how, or cannot move them there.</summary>
        private static async Task LayOutAsync(GameSession session, AscendiaCharacter who)
        {
            if (AscendiaBalance.Current.Forge.Recipe(Recipe) is not { } recipe || ForgeWindow.Call(session, Recipe) || Counter.Of(who.Trades) is not { } counter) return;
            await counter.OpenAsync(session, who);
            if (session.State.Barter?.Counter != counter) return;
            await Task.Delay(WindowOpens);
            foreach (var need in recipe.Needs)
            {
                int left = need.Count;
                // Those bound to the character first, as the forge takes them.
                foreach (var item in Equipment.All(session).Where(i => i.Template == need.Item && AscendedForge.IsIngredient(i)).OrderByDescending(i => i.Effects.Count).ToList())
                {
                    int now = Math.Min(left, item.Quantity);
                    if (now == 0) break;
                    await NpcBarterHandler.MoveAsync(session, now, item.Uid);
                    left -= now;
                }
            }
        }

        /// <summary>The craft step by step, as far as it is.</summary>
        private static (string Text, bool Done)[] CraftSteps(GameSession session)
        {
            if (AscendiaBalance.Current.Forge.Recipe(Recipe) is not { } recipe) return [];
            bool made = AscendedForge.HasMade(session.CharacterId, Recipe);
            if (session.State.HasForgeWindow)
                return
                [
                    ("Speak to Dorrin, or open the Forge from your menu.", made || ForgeWindow.IsOpen(session)),
                    ($"Choose the {AscendedForge.NameOf(recipe.Makes)} and press Craft.", made),
                ];
            var table = session.State.Barter is { Counter.Key: "forge" } open ? open : null;
            return
            [
                ("Speak to Dorrin, who lays the materials out for you.", made || table != null),
                ($"Lay down {AscendedForge.Describe(recipe)}.", made || table?.Offer.Any(o => o.Item == recipe.Makes) == true),
                ("Confirm to make the Spark Dofus.", made),
            ];
        }

        // ─── The fights ─────────────────────────────────────────────────────────────────

        /// <summary>Its own choice counts, so that nobody waits for a party's leader.</summary>
        private static bool AwakenedChosen(GameSession session) => WorldDifficulty.ChosenBy(session.CharacterId) == WorldDifficulty.Find("awakened");

        private static async Task FightAsync(GameSession session, int step)
        {
            var training = Fights[step];
            var group = MobSpawnManager.ComposeOffMap(training.Monsters.Select(m => (m.Monster, m.Grade)));
            if (group == null || Island is not { } island || session.MapId != island.Map) return;
            foreach (var member in group.Members)
            {
                // Only the lesson on Ascended Monsters has one, and always.
                if (training.Ascended && AscendedMonsters.Enabled) member.Ascended = new Ascended(AscendiaBalance.Current.AscendedMonsters.Rarities[0], []);
                member.AscendedDrawn = true;
            }
            long before = session.State.FightId;
            // Alone, and losing costs nothing: the character is back beside Brannik and can try again.
            await FightHandler.InitiateFightFromMobCollision(session.Stream, group, island.Map,
                arenaMapId: MapManager.ResolveArenaMapId(FoughtLike), defeatFree: true, solo: true, questFight: true);
            if (session.State.FightId != before && FightHandler.FightOf(session.CharacterId) is { } fight) fight.TutorialStep = step;
        }

        /// <summary>One of the three fights is over: the next lesson, and what the monsters leave.</summary>
        internal static async Task FightEndedAsync(GameSession session, FightInstance fight, bool won)
        {
            if (!won || fight.TutorialStep == 0 || !Fights.TryGetValue(fight.TutorialStep, out var training)) return;
            if (Of(session.CharacterId).Step != fight.TutorialStep) return;
            // What falls first and the step after, so that a crash in between only means fighting again.
            foreach (int item in training.Gear)
                if (Equipment.HowMany(session, item) == 0 && await Equipment.GiveAsync(session, item, 1))
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, 1, item));
            await NextAsync(session, fight.TutorialStep);
        }

        // ─── The end ────────────────────────────────────────────────────────────────────

        /// <summary>"Begin Your Adventure": out of the last screen and to Astrub. False when the character is not there yet.</summary>
        internal static async Task<bool> EnterAsync(GameSession session)
        {
            using var scope = SessionContext.Push(session);
            if (session.State.IsInFight || session.MapId != Island?.Map || !Advance(session.CharacterId, Finished)) return false;
            await LeaveAsync(session);
            return true;
        }

        private static async Task LeaveAsync(GameSession session)
        {
            await Quests.CloseTutorialAsync(session);
            ZaapDiscoveries.Discover(session.CharacterId, CharacterCreationHandler.StartingMap);
            await TeleportHandler.ToMapAsync(session, CharacterCreationHandler.StartingMap, FightHandler.ZaapArrivalCell(CharacterCreationHandler.StartingMap));
        }

        /// <summary>"Skip tutorial", for who may: straight to Astrub, without the rest of it. False for anybody else.</summary>
        internal static async Task<bool> SkipAsync(GameSession session)
        {
            using var scope = SessionContext.Push(session);
            if (session.State.IsInFight || session.MapId != Island?.Map || Of(session.CharacterId).Step >= Finished || !MaySkip(session)) return false;
            if (session.State.OpenActorDialogue != 0)
            {
                session.State.OpenActorDialogue = 0;
                session.State.LastNpcReplies = [];
                await NpcHandler.CloseAsync(session);
            }
            Release(session.CharacterId);
            await LeaveAsync(session);
            return true;
        }

        private static readonly string[] Tips =
        [
            "Before it starts, click a lit cell to choose your place. Then press Ready.",
            "Moving costs MP: click a cell near you to walk there.",
            "Casting costs AP: click a spell, then click your target.",
            "Out of points? End your turn. Your AP and MP come back for the next one.",
        ];

        /// <summary>
        /// What JondoFix shows of it: the quest's box, whom the marker is over, the menu button to light up and the
        /// last screen; in the first fight, how to fight. Null off the island and for whoever is only visiting.
        /// </summary>
        internal static object? Hud(GameSession session)
        {
            long me = session.CharacterId;
            if (session.State.IsInFight)
                return FightHandler.FightOf(me)?.TutorialStep == FirstFight
                    ? Box(2, "Defeat the creature.", tips: Tips) : null;
            var (step, required) = Of(me);
            if (session.MapId != Island?.Map || step >= Over || step == Welcome && !required) return null;
            var now = Objectives[step];
            // Those that can't be done yet are passed over: see CanEnhance.
            bool can = step != Unlock || CanEnhance(session);
            var steps = step switch
            {
                Unlock when can =>
                [
                    ("Open Spell Ascension and pick a bright spell.", SpellAscension.OpenedAny(me)),
                    ("Open its first slot. It is free.", SpellAscension.OpenedAny(me)),
                    ($"Unlock an enhancement for {SpellAscension.Describe(AscendiaBalance.Current.SpellAscension.FirstUnlock)} shards.", SpellAscension.UnlockedAny(me)),
                ],
                Equip => [("In Spell Ascension, equip the enhancement you unlocked.", SpellAscension.WearsAny(me))],
                AwakenedFight => [("Open World Difficulty and choose Awakened.", AwakenedChosen(session))],
                Craft => CraftSteps(session),
                Wear => [("Open your inventory and put on the Spark Dofus.", WearsSpark(session))],
                _ => Array.Empty<(string Text, bool Done)>(),
            };
            bool ready = steps.All(s => s.Done);
            return Box(now.Chapter, ready ? now.Goal : now.First!,
                steps: steps,
                // Nobody has anything to say before it is done, but Dorrin, who opens the forge.
                target: AscendiaCharacters.OnMap(session.MapId).FirstOrDefault(c => (ready || step == Craft) && c.Role == now.Who)?.ContextId ?? 0,
                highlight: ready ? "" : step switch { Unlock or Equip => "spells", AwakenedFight => "difficulty", Craft when session.State.HasForgeWindow => "forge", _ => "" },
                skip: step < Finished && MaySkip(session),
                finished: step >= Finished,
                done: step < Finished ? null :
                [
                    "Defeated your first monster.",
                    "Defeated your first Ascended Monster.",
                    .. SpellAscension.UnlockedAny(me) ? new[] { "Unlocked and equipped a Spell Enhancement." } : [],
                    "Completed an Awakened difficulty battle.",
                    "Crafted and equipped the Spark Dofus.",
                ]);
        }

        private static object Box(int chapter, string goal, (string Text, bool Done)[]? steps = null, string[]? tips = null, long target = 0, string highlight = "",
            bool skip = false, bool finished = false, string[]? done = null) => new
            {
                quest = Quest,
                chapter,
                title = Chapters[chapter - 1],
                goal,
                steps = (steps ?? []).Select(s => new { text = s.Text, done = s.Done }),
                tips = tips ?? [],
                target,
                highlight,
                skip,
                finished,
                done = done ?? [],
            };
    }
}
