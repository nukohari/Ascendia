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
    /// The tutorial on the Sanctuary of the First Spark: Vaelor, Brannik, Lysera and Dorrin lead a new character through its
    /// first fights, its first spell enhancement and the Spark Dofus.
    /// </summary>
    /// <remarks>
    /// The step is kept with the character and only goes up, one at a time, so each reward is given once: a lost fight, a lost
    /// connection or a later visit never brings one back. What is said is in characters.json, by the names used here; the
    /// client's windows for it are JondoFix's (AscendiaGuide.cs), which asks for <see cref="Hud"/>.
    /// A character from before the tutorial has no step and is free to come and go; it can take the lessons if it likes.
    /// </remarks>
    public static class AscendiaTutorial
    {
        public const string Vaelor = "vaelor", Brannik = "brannik", Lysera = "lysera", Dorrin = "dorrin", Zaap = "zaap";

        internal const int Awakening = 0, FirstHunt = 1, Greater = 2, PowerWithin = 3, Enhance = 4, Challenge = 5, Forge = 6, World = 7,
            /// <summary>All done, and the last screen still to be left.</summary>
            Finished = 8,
            Over = 9;

        /// <summary>One lesson: its title, who to go to and what for.</summary>
        internal sealed record Lesson(string Title, string Goal, string Who);

        internal static readonly IReadOnlyList<Lesson> Lessons =
        [
            new("The Awakening", "Talk to Vaelor, beside the altar.", Vaelor),
            new("The First Hunt", "Talk to Brannik, between the training dummies, and win your first fight.", Brannik),
            new("Something Greater", "Talk to Brannik again and defeat an Ascended Monster.", Brannik),
            new("The Power Within", "Bring your shard's light to Lysera, near the zaap.", Lysera),
            new("The Power Within", "Open Spell Ascension from the menu. Open a slot, unlock an enhancement and equip it, then talk to Lysera.", Lysera),
            new("A Greater Challenge", "Open World Difficulty from the menu, choose Awakened, then fight with Brannik.", Brannik),
            new("The Ascended Forge", "Take what you won to Dorrin, at the anvil, and craft the Spark Dofus.", Dorrin),
            new("The World Awaits", "Return to Vaelor.", Vaelor),
        ];

        /// <summary>The three fights: the monsters with their grade, whether they are Ascended, and what falls besides.</summary>
        private sealed record Training(IReadOnlyList<(int Monster, int Grade)> Monsters, bool Ascended, IReadOnlyList<int> Gear);

        private static readonly IReadOnlyDictionary<int, Training> Fights = new Dictionary<int, Training>
        {
            // Incarnam's gobballs, and the game's own set for its first level, two or three pieces at a time.
            [FirstHunt] = new([(972, 0)], false, [10784, 10785, 10797]),
            [Greater] = new([(973, 1)], true, [10794, 10799]),
            [Challenge] = new([(972, 1), (973, 1)], false, [10798, 10800, 10801]),
        };

        /// <summary>The board of Incarnam's zaap: a floating island as well.</summary>
        private const long FoughtLike = 154010371;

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

        /// <summary>From one step to the next; false when the character was not at it, or no longer is.</summary>
        internal static bool Advance(long characterId, int from)
            => Write("UPDATE CharacterTutorial SET Step = Step + 1 WHERE CharacterId = $id AND Step = $from;", characterId, from) == 1;

        /// <summary>For the tests: reads the database again, as a restart does.</summary>
        internal static void ForgetCache() => _progress.Clear();

        /// <summary>Why a character may not leave the island yet; null when it may.</summary>
        internal static string? HoldNotice(GameSession session)
            => session.CharacterId > 0 && Of(session.CharacterId) is { Required: true, Step: < Finished }
                ? "The zaap opens once your first lessons are over. Follow the golden marker" + (MaySkip(session) ? ", or ask Vaelor to skip them." : ".") : null;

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
            int step = Of(session.CharacterId).Step;
            var (line, answers) = who.Role switch
            {
                Vaelor => step switch
                {
                    Awakening => ("welcome", new[] { "about", "begin" }),
                    < World => ("wait", ["bye"]),
                    World => ("final", ["finish"]),
                    Finished => ("farewell", ["enter", "bye"]),
                    _ => ("guide", Topics),
                },
                Brannik => step switch
                {
                    Awakening => ("before", ["bye"]),
                    FirstHunt => ("hunt", ["fight", "bye"]),
                    Greater => ("greater", ["fight", "bye"]),
                    PowerWithin or Enhance => ("lysera", ["bye"]),
                    Challenge => HarderChosen(session) ? ("challenge", ["fight", "bye"]) : ("choose", ["bye"]),
                    _ => ("after", ["bye"]),
                },
                Lysera => step switch
                {
                    < PowerWithin => ("before", ["bye"]),
                    PowerWithin => ("gift", ["accept"]),
                    Enhance => SpellAscension.WearsAny(session.CharacterId) ? ("worn", ["next"]) : CanEnhance(session) ? ("how", ["bye"]) : ("later", ["next"]),
                    _ => ("after", ["bye"]),
                },
                _ => step switch
                {
                    < Forge => ("before", ["bye"]),
                    Forge => ("craft", ["craft", "bye"]),
                    _ => ("after", ["bye"]),
                },
            };
            if (who.Role == Vaelor && step < Finished && MaySkip(session)) answers = [.. answers, "skip"];
            session.State.OpenActorDialogue = who.ContextId;
            await session.SendAsync(new NpcDialogCreationEvent(who.Map, checked((int)who.ContextId)));
            await SayAsync(session, who, line, answers);
        }

        /// <summary>What Vaelor tells again to whoever has finished.</summary>
        private static readonly string[] Topics = ["difficulty", "monsters", "spells", "forge", "ascension", "bye"];

        private static async Task SayAsync(GameSession session, AscendiaCharacter who, string line, string[] answers)
        {
            var replies = answers.Select(a => (long)who.Answers![a].Id).ToArray();
            session.State.LastNpcReplies = replies;
            await session.SendAsync(new NpcDialogQuestionEvent(who.Lines![line].Id, replies.Select(r => new VisibleReply(checked((int)r), [])).ToArray(), []));
        }

        /// <summary>An answer to one of them. Only what was offered counts, and the step is looked at again.</summary>
        internal static async Task<bool> ReplyAsync(GameSession session, AscendiaCharacter who, long reply)
        {
            using var scope = SessionContext.Push(session);
            string? answer = session.State.LastNpcReplies.Contains(reply) ? who.Answers?.FirstOrDefault(a => a.Value.Id == reply).Key : null;
            if (answer == null) return false;
            long me = session.CharacterId;
            int step = Of(me).Step;

            // Those that go on with the talk.
            if (who.Role == Vaelor && answer == "about") { await SayAsync(session, who, "about", MaySkip(session) ? ["begin", "skip"] : ["begin"]); return true; }
            if (who.Role == Vaelor && step < Finished && answer == "skip" && MaySkip(session)) { await SayAsync(session, who, "skip", ["bye", "leave"]); return true; }
            if (who.Role == Vaelor && step >= Finished && Topics.Contains(answer) && answer != "bye") { await SayAsync(session, who, answer, Topics); return true; }

            session.State.OpenActorDialogue = 0;
            session.State.LastNpcReplies = [];
            await NpcHandler.CloseAsync(session);
            switch (who.Role, answer, step)
            {
                case (Vaelor, "leave", < Finished) when MaySkip(session):
                    Release(me);
                    await LeaveAsync(session);
                    break;
                case (Vaelor, "begin", Awakening):
                    await NextAsync(session, step);
                    break;
                case (Vaelor, "finish", World):
                    await NextAsync(session, step);
                    break;
                case (Vaelor, "enter", Finished):
                    await EnterAsync(session);
                    break;
                case (Brannik, "fight", FirstHunt or Greater):
                case (Brannik, "fight", Challenge) when HarderChosen(session):
                    await FightAsync(session, step);
                    break;
                case (Lysera, "accept", PowerWithin):
                    if (await DoneAsync(session, AscendedForge.GiveAsync(session, "tutorial-spell"))) await NextAsync(session, step);
                    break;
                case (Lysera, "next", Enhance) when SpellAscension.WearsAny(session.CharacterId) || !CanEnhance(session):
                    await NextAsync(session, step);
                    break;
                case (Dorrin, "craft", Forge):
                    if (await GiveWonAsync(session) && await DoneAsync(session, AscendedForge.CraftAsync(session, "spark"))) await NextAsync(session, step);
                    break;
            }
            return true;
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

        /// <summary>The shard and the materials of the fights won, for whoever does not have them yet. Never twice: the forge keeps count, and gives back what was lost before the craft.</summary>
        private static async Task<bool> GiveWonAsync(GameSession session)
        {
            long me = session.CharacterId;
            int step = Of(me).Step;
            if (step is <= Greater or > Forge) return true;
            foreach (var (gift, from) in new[] { ("tutorial-shard", PowerWithin), ("tutorial-materials", Forge) })
            {
                if (step < from) continue;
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

        private static async Task NextAsync(GameSession session, int from)
        {
            if (!Advance(session.CharacterId, from)) return;
            if (from + 1 < Lessons.Count) await session.SendAsync(InfoMessages.Notice($"<b>{Lessons[from + 1].Title}</b>: {Lessons[from + 1].Goal}"));
        }

        // ─── The fights ─────────────────────────────────────────────────────────────────

        private static bool HarderChosen(GameSession session) => WorldDifficulty.For(session.CharacterId) != WorldDifficulty.Default;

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

        /// <summary>"Enter Ascendia": out of the last screen and to Astrub. False when the character is not there yet.</summary>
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

        /// <summary>What JondoFix shows of it: the lesson, whom the marker is over, and the last screen. Null off the island and for whoever is only visiting.</summary>
        internal static object? Hud(GameSession session)
        {
            var (step, required) = Of(session.CharacterId);
            if (session.State.IsInFight || session.MapId != Island?.Map || step >= Over || step == 0 && !required) return null;
            bool finished = step >= Finished;
            var lesson = finished ? null : Lessons[step];
            var titles = Lessons.Select(l => l.Title).Distinct().ToList();
            return new
            {
                title = lesson?.Title ?? "Your Ascension Begins",
                goal = (step == Enhance && !CanEnhance(session) ? "Talk to Lysera again." : lesson?.Goal) ?? "Enter Ascendia whenever you are ready.",
                part = lesson == null ? titles.Count : titles.IndexOf(lesson.Title) + 1,
                parts = titles.Count,
                target = AscendiaCharacters.OnMap(session.MapId).FirstOrDefault(c => c.Role == (lesson?.Who ?? Vaelor))?.ContextId ?? 0,
                finished,
                lessons = titles,
                rewards = finished ? new[] { "The Intrepid set", "A spell slot with its first enhancement", "The Spark Dofus" } : [],
            };
        }
    }
}
