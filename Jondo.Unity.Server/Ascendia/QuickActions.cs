using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The quick-action bar (owner, 2026-12-28; JondoFix's AscendiaQuickBar.cs): to the saved zaap, the bank from anywhere, and five
    /// switches each character has for itself. What the switches do in a fight is in FightQuickActions.cs.
    /// </summary>
    internal static class QuickActions
    {
        /// <summary>Loot mode, playing one's summons by hand, automatic soul capture, skipping one's turns, and being ready by itself.</summary>
        internal const string Loot = "loot", Summons = "summons", Souls = "souls", Skip = "skip", Ready = "ready";

        internal static readonly string[] Switches = [Loot, Summons, Souls, Skip, Ready];

        private static readonly ConcurrentDictionary<long, Dictionary<string, bool>> Kept = new();

        // ─── The switches ───────────────────────────────────────────────────────────────

        /// <summary>Off until switched on, but for the summons: they are their player's, as in the original game.</summary>
        internal static bool IsOn(long character, string which)
            => Kept.GetOrAdd(character, Read).TryGetValue(which, out bool on) ? on : which == Summons;

        /// <summary>Kept among the character's marks, which go with it: 1 for on and 0 for off.</summary>
        private static Dictionary<string, bool> Read(long character)
        {
            using var db = AscendiaStore.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT Mark, Remaining FROM CharacterAscendiaMarks WHERE CharacterId = $c AND Mark LIKE 'quick:%';";
            command.Parameters.AddWithValue("$c", character);
            using var reader = command.ExecuteReader();
            var kept = new Dictionary<string, bool>();
            while (reader.Read()) kept[reader.GetString(0)["quick:".Length..]] = reader.GetInt64(1) != 0;
            return kept;
        }

        internal static void Set(long character, string which, bool on)
        {
            using (var db = AscendiaStore.Open())
            using (var command = db.CreateCommand())
            {
                command.CommandText = "INSERT INTO CharacterAscendiaMarks (CharacterId, Mark, Remaining) VALUES ($c, $m, $on) " +
                                      "ON CONFLICT (CharacterId, Mark) DO UPDATE SET Remaining = excluded.Remaining;";
                command.Parameters.AddWithValue("$c", character);
                command.Parameters.AddWithValue("$m", "quick:" + which);
                command.Parameters.AddWithValue("$on", on ? 1 : 0);
                command.ExecuteNonQuery();
            }
            // A new one each time: fights read it from other threads.
            Kept.AddOrUpdate(character, Read, (_, had) => new Dictionary<string, bool>(had) { [which] = on });
        }

        /// <summary>For the tests: reads the database again, as a restart does.</summary>
        internal static void Forget() => Kept.Clear();

        internal static async Task SwitchAsync(GameSession me, string which, bool on)
        {
            Set(me.CharacterId, which, on);
            using (SessionContext.Push(me)) await Counter.SayAsync(me, Words(me, which, on));
            FightHandler.QuickActionChanged(me, which, on);
        }

        private static string Words(GameSession me, string which, bool on) => (which, on) switch
        {
            (Loot, true) => "Loot mode is on: the gear your fights drop has its lowest stats, and identical pieces stack.",
            (Loot, false) => "Loot mode is off: the gear your fights drop has random stats again.",
            (Summons, true) => "Summon control is on: you play your summons' turns.",
            (Summons, false) => "Summon control is off: your summons play by themselves.",
            (Souls, true) => "Automatic soul capture is on: souls are captured when you win, without casting the spell." + Missing(me),
            (Souls, false) => "Automatic soul capture is off.",
            (Skip, true) => "Auto skip is on: your turns end as soon as they start.",
            (Skip, false) => "Auto skip is off.",
            (Ready, true) => "Auto ready is on: you are ready by yourself when a fight is being set up.",
            (Ready, false) => "Auto ready is off.",
            _ => throw new ArgumentOutOfRangeException(nameof(which)),
        };

        /// <summary>What the character still lacks to capture anything.</summary>
        private static string Missing(GameSession me)
            => !ItemCriteria.KnowsSpell(SoulCapture.Spell) ? " You still have to learn Soul Capture for it to work."
             : Equipment.InSlot(me, SoulCapture.Slot) == null ? " Equip an empty soul stone for it to work." : "";

        /// <summary>Whether a fighter's summons are left to play by themselves. Those of whoever is played along with another go by that one's switch.</summary>
        internal static bool LeavesSummons(Fighter summoner)
            => !summoner.IsMonster && !summoner.IsBot && summoner.Id > 0
               && !IsOn(summoner.IsPlayedAlly && summoner.DrivenBy != 0 ? summoner.DrivenBy : summoner.Id, Summons);

        /// <summary>Whether the character in session captures without the cast. The spell must be known all the same.</summary>
        internal static bool CapturesSouls(long character) => IsOn(character, Souls) && ItemCriteria.KnowsSpell(SoulCapture.Spell);

        // ─── Loot mode ──────────────────────────────────────────────────────────────────

        /// <summary>
        /// A dropped piece at its lowest, onto the bag's stack of those exactly like it or as a new one, which is added to
        /// <paramref name="pieces"/>. True when it joined one that was there already.
        /// </summary>
        internal static bool GiveLowest(GameSession me, Forgemagic.Template template, List<PlayerItem> pieces)
        {
            string effects = Forgemagic.Serialize(Forgemagic.Lowest(template));
            var fresh = pieces.FirstOrDefault(p => p.ItemId == template.Gid && p.RawEffects == effects);
            if (fresh != null)
            {
                if (!DatabaseManager.UpdateCharacterItem(me.CharacterId, fresh.Uid, fresh.Quantity + 1, effects)) return false;
                fresh.Quantity++;
                return true;
            }
            var stack = Equipment.All(me).FirstOrDefault(i => i.Position == Equipment.Bag && i.Template == template.Gid && Forgemagic.Serialize(i.Effects) == effects);
            if (stack != null && DatabaseManager.UpdateCharacterItem(me.CharacterId, stack.Uid, stack.Quantity + 1, effects))
                pieces.Add(new PlayerItem { Uid = stack.Uid, ItemId = template.Gid, Quantity = stack.Quantity + 1, Position = Equipment.Bag, RawEffects = effects });
            else if (DatabaseManager.AddPieceToInventory(me.CharacterId, template.Gid, effects) is { } piece) pieces.Add(piece);
            return false;
        }

        // ─── The two buttons ────────────────────────────────────────────────────────────

        /// <summary>To the zaap the character saved, or the one it started beside while it has saved none; free, as the zaaps are.</summary>
        internal static async Task ToSavedZaapAsync(GameSession me)
        {
            using var scope = SessionContext.Push(me);
            var (map, cell) = FightHandler.SavePointOf(me.CharacterId);
            string? why = Busy(me, "You cannot travel during a fight.") ?? Jail.HoldNotice(me)
                ?? (me.MapId == map ? "You are already at your saved zaap." : null);
            if (why != null)
            {
                await Counter.SayAsync(me, why);
                return;
            }
            if (await ConquestHandler.HoldsInAsync(me, ConquestHandler.NoTeleportInAWar)) return;
            await CloseWindowsAsync(me);
            if (await TeleportHandler.ToMapAsync(me, map, cell) < 0) await Counter.SayAsync(me, "Your saved zaap cannot be reached.");
        }

        /// <summary>The bank, wherever the character is, at the banker's own terms; pressed again, it closes.</summary>
        internal static async Task BankAsync(GameSession me)
        {
            using var scope = SessionContext.Push(me);
            if (BankHandler.IsOpenFor(me))
            {
                await BankHandler.CloseAsync(me);
                return;
            }
            string? why = Busy(me, "You cannot open your bank during a fight.")
                ?? (me.State.Storage != null || me.State.IsChestOpen || me.State.Marketplace != null ? "Close the other window first." : null)
                ?? (!Bankers.MayOpen(me.State.CharacterLevel) ? $"The bank opens at level {Bankers.MinimumLevel}." : null);
            if (why != null)
            {
                await Counter.SayAsync(me, why);
                return;
            }
            await CloseWindowsAsync(me);
            await BankHandler.OpenAsync(me, atTheCounter: false);
        }

        private static string? Busy(GameSession me, string fighting)
            => me.State.IsInFight || me.State.FightId != 0 || me.State.SpectatingFightId != 0 ? fighting : AscensionShards.Hindrance(me);

        /// <summary>What is open belongs to the place the character is at, or would cover the bank.</summary>
        private static async Task CloseWindowsAsync(GameSession me)
        {
            if (me.State.OpenActorDialogue != 0 || me.State.LastNpcReplies.Count > 0)
            {
                me.State.OpenActorDialogue = 0;
                me.State.LastNpcReplies = [];
                await NpcHandler.CloseAsync(me);
            }
            if (me.State.TravelWindow != null) await ZaapTravelHandler.CloseAsync(me);
            if (BankHandler.IsOpenFor(me)) await BankHandler.CloseAsync(me);
        }
    }
}
