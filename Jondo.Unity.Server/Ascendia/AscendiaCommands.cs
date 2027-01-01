using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>The chat commands every player has for Ascendia's systems, until they have windows of their own.</summary>
    public static class AscendiaCommands
    {
        public static void Register()
        {
            CommandHandler.RegisterModCommand(".difficulty", Roles.Jugador, Difficulty);
            CommandHandler.RegisterModCommand(".ascension", Roles.Jugador, Ascension);
            CommandHandler.RegisterModCommand(".ascended", Roles.Jugador, Ascended);
            CommandHandler.RegisterModCommand(".shards", Roles.Jugador, Shards);
            CommandHandler.RegisterModCommand(".spell", Roles.Jugador, Spell);
            CommandHandler.RegisterModCommand(".dofus", Roles.Jugador, Dofus);
            CommandHandler.RegisterModCommand(".island", Roles.Jugador, AscendiaGrounds.Island);
            CommandHandler.RegisterModCommand(".season", Roles.Administrador, request => PassAdmin.Run(request.AccountId, request.CharacterId, ".season " + request.Arguments));
            CommandHandler.RegisterModCommand(".pass", Roles.Administrador, request => PassAdmin.Run(request.AccountId, request.CharacterId, ".pass " + request.Arguments));
        }

        /// <summary>
        /// Spell Ascension: without words the spells worked on, with a spell what it has and can take, and after the spell
        /// "slot", "unlock" and an enhancement, "equip" and an enhancement and maybe a slot, or "remove" and a slot.
        /// </summary>
        internal static string Spell(ModCommandRequest request)
        {
            if (!SpellAscension.Enabled) return "Spell Ascension is off on this server.";
            if (SessionRegistry.FindByCharacter(request.CharacterId) is not { } me) return "";
            var figures = AscendiaBalance.Current.SpellAscension;
            var words = request.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
            {
                var made = SpellAscension.Load(request.CharacterId).Select(s => $"{SpellAscension.NameOf(s.Key)}: {Worn(s.Value)}").ToList();
                return (made.Count == 0 ? "None of your spells has a slot yet." : string.Join("\n", made))
                     + "\nWrite .spell and a spell's name to see what it can take.";
            }

            string[] verbs = ["slot", "unlock", "equip", "remove"];
            int at = Array.FindIndex(words, 1, w => verbs.Contains(w.ToLowerInvariant()));
            string wanted = string.Join(' ', at < 0 ? words : words[..at]);
            int spell = SpellAscension.SpellsOf(me).FirstOrDefault(s => s.ToString() == wanted || SpellAscension.NameOf(s).Equals(wanted, StringComparison.OrdinalIgnoreCase));
            if (spell == 0) return $"You have no spell called \"{wanted}\".";
            if (at < 0) return About(me, spell);

            string what = at + 1 < words.Length ? words[at + 1] : "";
            // A command runs in its character's own turn.
            switch (words[at].ToLowerInvariant())
            {
                case "slot": return SpellAscension.OpenSlotAsync(me, spell).GetAwaiter().GetResult();
                case "remove": return int.TryParse(what, out int from) ? SpellAscension.Remove(me, spell, from) : "Say which slot to empty: 1, 2 or 3.";
            }
            if (figures.Enhancement(what) is not { } enhancement) return $"Choose one of: {string.Join(", ", figures.Enhancements.Select(e => e.Id))}";
            if (words[at].Equals("unlock", StringComparison.OrdinalIgnoreCase)) return SpellAscension.UnlockAsync(me, spell, enhancement).GetAwaiter().GetResult();
            int slot = 0;
            if (at + 2 < words.Length && (!int.TryParse(words[at + 2], out slot) || slot < 1)) return "The slot must be 1, 2 or 3.";
            return SpellAscension.Equip(me, spell, enhancement, slot);
        }

        private static string Worn(AscendedSpell made)
        {
            var figures = AscendiaBalance.Current.SpellAscension;
            return made.Slots == 0 ? "no slot" : string.Join(", ", Enumerable.Range(1, made.Slots).Select(n => $"slot {n} {figures.Enhancement(made.In(n))?.Name ?? "empty"}"));
        }

        private static string About(GameSession me, int spell)
        {
            var figures = AscendiaBalance.Current.SpellAscension;
            var made = SpellAscension.Of(me.CharacterId, spell);
            var lines = new List<string> { $"{SpellAscension.NameOf(spell)}: {Worn(made)}." };
            if (made.Slots < figures.Slots.Count) lines.Add($"slot: opens slot {made.Slots + 1} for {SpellAscension.Describe(figures.Slots[made.Slots])} shards");
            foreach (var e in figures.Enhancements)
                if (made.Unlocked.TryGetValue(e.Id, out int slot)) lines.Add($"equip {e.Id}: {e.Name}, " + (slot > 0 ? $"in slot {slot}" : "unlocked"));
                else if (SpellAscension.Refusal(e, spell, me.State.CharacterLevel) == null) lines.Add($"unlock {e.Id}: {e.Name} for {SpellAscension.Describe(figures.Unlocks[e.Rarity])} shards");
            return string.Join("\n", lines);
        }

        /// <summary>The character's Ascended Dofus with their ranks; with "upgrade" and its place in that list, raises one.</summary>
        internal static string Dofus(ModCommandRequest request)
        {
            if (!AscendedForge.Enabled) return "The Ascended Forge is off on this server.";
            if (SessionRegistry.FindByCharacter(request.CharacterId) is not { } me) return "";
            var carried = AscendedForge.Carried(me);
            if (carried.Count == 0) return "You have no Ascended Dofus.";
            var words = request.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 0 && words[0].Equals("upgrade", StringComparison.OrdinalIgnoreCase))
            {
                int place = 1;
                if (words.Length > 1 && !int.TryParse(words[1], out place) || place < 1 || place > carried.Count) return $"Say which one: 1 to {carried.Count}.";
                return AscendedForge.UpgradeAsync(me, carried[place - 1].Uid).GetAwaiter().GetResult().Said;
            }
            return string.Join("\n", carried.Select((item, i) => $"{i + 1}. {AscendiaBalance.Current.Forge.DofusOf(item.Template)!.Name}, rank {AscendedForge.RankOf(item)}: "
                + (AscendedForge.NextCost(item) is { } cost ? $".dofus upgrade {i + 1} costs {SpellAscension.Describe(cost)} shards" : "the highest")));
        }

        /// <summary>The character's shards, and who trades them for the next ones.</summary>
        internal static string Shards(ModCommandRequest request)
        {
            if (!AscensionShards.Enabled) return "Ascension Shards are off on this server.";
            if (SessionRegistry.FindByCharacter(request.CharacterId) is not { } me) return "";
            var figures = AscendiaBalance.Current.AscendedMonsters;
            string held = "Your Ascension Shards: " + string.Join(", ", figures.Rarities.Select(r => $"{AscensionShards.Held(me, r.Shard)} {r.Name}")) + ".";
            return AscendiaCharacters.ShardTrader is { } trader ? $"{held}\n{trader.Name} trades {figures.ShardsForNext} of one for 1 of the next." : held;
        }

        /// <summary>The Ascended Monsters of the fight the character is in, or of the map it stands on, with what their modifiers do.</summary>
        internal static string Ascended(ModCommandRequest request)
        {
            if (!AscendedMonsters.Enabled) return "Ascended Monsters are off on this server.";
            if (SessionRegistry.FindByCharacter(request.CharacterId) is not { } me) return "";
            if (FightHandler.FightOf(request.CharacterId) is { } fight)
                return AscendedMonsters.Describe(fight, explained: true) is { Length: > 0 } here ? here : "There are no Ascended Monsters in this fight.";
            using (SessionContext.Push(me))
            {
                var groups = MobSpawnManager.GetMobsForMap(me.State.MapId)
                    .Select(group => AscendedMonsters.Describe(group, explained: true)).Where(text => text.Length > 0).ToList();
                return groups.Count == 0 ? "There are no Ascended Monsters on this map." : "Ascended Monsters on this map:\n" + string.Join("\n", groups);
            }
        }

        internal static string Ascension(ModCommandRequest request)
        {
            if (!AscensionLevels.Enabled) return "Ascension levels are off on this server.";
            var state = SessionRegistry.FindByCharacter(request.CharacterId)?.State;
            return state == null ? "" : AscensionLevels.Describe(state.CharacterLevel, state.Experience);
        }

        internal static string Difficulty(ModCommandRequest request)
        {
            var me = SessionRegistry.FindByCharacter(request.CharacterId);
            string wanted = request.Arguments.Trim();
            var party = Parties.Of(request.CharacterId);
            bool led = party != null && party.LeaderId != request.CharacterId;

            if (wanted.Length == 0)
            {
                var lines = new List<string> { $"Your world difficulty: {WorldDifficulty.Describe(WorldDifficulty.ChosenBy(request.CharacterId))}" };
                if (led) lines.Add($"Your party fights at its leader's: {WorldDifficulty.Describe(WorldDifficulty.For(request.CharacterId))}");
                lines.Add("Change it with .difficulty and one of: " + Names());
                return string.Join("\n", lines);
            }

            var difficulty = WorldDifficulty.Find(wanted);
            if (difficulty == null) return $"There is no difficulty called \"{wanted}\". Choose one of: {Names()}";
            if (me?.State.IsInFight == true) return "The world difficulty cannot be changed during a fight.";

            AscendiaStore.SaveDifficulty(request.CharacterId, difficulty.Id);
            string now = WorldDifficulty.Describe(difficulty);
            if (led) return $"Your world difficulty is now {now}. While you are in this party, its leader's choice counts.";
            if (party != null)
                _ = TellPartyAsync(Parties.MembersOf(party).Where(id => id != request.CharacterId).ToList(), $"Your party leader set the world difficulty to {now}");
            return $"Your world difficulty is now {now}";
        }

        private static string Names() => string.Join(", ", AscendiaBalance.Current.Difficulties.Select(d => d.Name));

        private static async Task TellPartyAsync(IReadOnlyList<long> members, string text)
        {
            foreach (long id in members)
            {
                try { if (SessionRegistry.FindByCharacter(id) is { } session) await session.SendAsync(InfoMessages.Notice(text)); }
                catch (Exception ex) { Program.LogDebug($"[Ascendia] Could not tell {id}: {ex.Message}"); }
            }
        }
    }
}
