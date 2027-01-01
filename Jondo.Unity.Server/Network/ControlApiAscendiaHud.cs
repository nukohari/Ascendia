using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Ascendia;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Network
{
    /// <summary>
    /// JondoFix's buttons (AscendiaHud.cs): the world difficulty and the Ascension of the account's character,
    /// and choosing the first. The rules, and the words of an answer, are the chat commands' own.
    /// </summary>
    public static partial class ControlApi
    {
        /// <summary>{ forge, pass }: 1 from a JondoFix that has the forge's window, and the Challenge Center's.</summary>
        private static Respuesta AscendiaHud(string cuerpo, long account)
        {
            if (InTheWorld(account) is not { } me) return Mal(409, "world");
            me.State.HasForgeWindow = Numero(cuerpo, "forge") == 1;
            me.State.HasPassWindow = Numero(cuerpo, "pass") == 1;
            return Bien(HudOf(me, ""));
        }

        /// <summary>
        /// { do, recipe, piece, rarity }: the Ascended Forge, after doing what is asked: "open" as its window opens, "craft" a
        /// recipe, "ascend" a worn piece of gear with the shards of a rarity, and "leave". Without "do" it only tells; "piece" is
        /// the one whose figures to tell.
        /// </summary>
        private static Respuesta Forge(string cuerpo, long account)
        {
            if (InTheWorld(account) is not { } me) return Mal(409, "world");
            if (!ForgeWindow.Enabled) return Mal(404, "forge");
            string what = Texto(cuerpo, "do") ?? "", recipe = Texto(cuerpo, "recipe") ?? "", rarity = Texto(cuerpo, "rarity") ?? "";
            long piece = Numero(cuerpo, "piece");
            if (what is not ("" or "open" or "craft" or "ascend" or "leave")) return Mal(400, "do");
            if (what == "craft" && AscendiaBalance.Current.Forge.Recipe(recipe) == null) return Mal(400, "recipe");
            if (!me.UnoCadaVez.Wait(PlazoDelTurno)) return Mal(409, "personaje-ocupado");
            try
            {
                using (SessionContext.Push(me))
                {
                    if (what == "leave")
                    {
                        me.State.ForgeSeenAt = null;
                        return Bien(new { });
                    }
                    var done = what switch
                    {
                        "craft" => ForgeWindow.CraftAsync(me, recipe).GetAwaiter().GetResult(),
                        "ascend" => ForgeWindow.AscendAsync(me, piece, rarity).GetAwaiter().GetResult(),
                        _ => new ForgeResult(true, ""),
                    };
                    return Bien(ForgeWindow.Of(me, done, piece, what == "open" ? ForgeWindow.FirstOf(me) : ""));
                }
            }
            finally { me.UnoCadaVez.Release(); }
        }

        private static Respuesta ChooseDifficulty(string cuerpo, long account)
        {
            if (InTheWorld(account) is not { } me) return Mal(409, "world");
            if (WorldDifficulty.Find(Texto(cuerpo, "difficulty")) is not { } wanted) return Mal(400, "difficulty");
            string said = AscendiaCommands.Difficulty(new ModCommandRequest(account, me.State.CharacterId,
                DatabaseManager.GetAccountRole(account), wanted.Id, me.State.Language ?? ""));
            return Bien(HudOf(me, said));
        }

        /// <summary>
        /// { spell, do, enhancement, slot }: a spell's slots and enhancements, after doing what is asked: "slot" opens the
        /// next one, "unlock" and "equip" an enhancement, "remove" what a slot holds. Without "do" it only tells.
        /// </summary>
        private static Respuesta AscendSpells(string cuerpo, long account)
        {
            if (InTheWorld(account) is not { } me) return Mal(409, "world");
            if (!SpellAscension.Enabled) return Mal(404, "spells");
            int spell = (int)Math.Clamp(Numero(cuerpo, "spell"), 0, int.MaxValue), slot = (int)Math.Clamp(Numero(cuerpo, "slot"), 0, SpellAscensionFigures.MostSlots);
            string what = Texto(cuerpo, "do") ?? "";
            var enhancement = AscendiaBalance.Current.SpellAscension.Enhancement(Texto(cuerpo, "enhancement"));
            if (what is "unlock" or "equip" && enhancement == null) return Mal(400, "enhancement");
            if (what is not ("" or "slot" or "unlock" or "equip" or "remove")) return Mal(400, "do");
            if (!me.UnoCadaVez.Wait(PlazoDelTurno)) return Mal(409, "personaje-ocupado");
            try
            {
                using (SessionContext.Push(me))
                    return Bien(SpellAscensionWindow.Of(me, spell, what switch
                    {
                        "slot" => SpellAscension.OpenSlotAsync(me, spell).GetAwaiter().GetResult(),
                        "unlock" => SpellAscension.UnlockAsync(me, spell, enhancement!).GetAwaiter().GetResult(),
                        "equip" => SpellAscension.Equip(me, spell, enhancement!, slot),
                        "remove" => SpellAscension.Remove(me, spell, slot),
                        _ => "",
                    }));
            }
            finally { me.UnoCadaVez.Release(); }
        }

        /// <summary>The "Begin Your Adventure" of the tutorial's last screen (JondoFix's AscendiaGuide.cs).</summary>
        private static Respuesta EnterAscendia(long account) => InItsTurn(account, async me => await AscendiaTutorial.EnterAsync(me) ? "" : null);

        /// <summary>The "Skip tutorial" of its box, already confirmed there.</summary>
        private static Respuesta SkipTutorial(long account) => InItsTurn(account, async me => await AscendiaTutorial.SkipAsync(me) ? "" : null);

        /// <summary>The home button. Why it did not is told in the chat, as the button has no window.</summary>
        private static Respuesta GoHome(long account) => InItsTurn(account, async me => await AscendiaGrounds.HomeAsync(me));

        /// <summary>Where the character is and the zaaps it can take, for JondoFix to choose the way. Why it cannot leave is told in the chat.</summary>
        private static Respuesta PlanTravel(long account)
        {
            if (InTheWorld(account) is not { } me) return Mal(409, "world");
            if (!me.UnoCadaVez.Wait(PlazoDelTurno)) return Mal(409, "personaje-ocupado");
            try
            {
                return AutoTravel.PlanAsync(me).GetAwaiter().GetResult() is { } plan
                    ? Bien(new { map = plan.Map, cell = plan.Cell, from = plan.From, to = plan.To, fares = plan.Fares }) : Mal(409, "held");
            }
            finally { me.UnoCadaVez.Release(); }
        }

        /// <summary>{ from, to }: the trip from the zaap of the map the character has run to.</summary>
        private static Respuesta TravelByZaap(string cuerpo, long account)
        {
            if (InTheWorld(account) is not { } me) return Mal(409, "world");
            if (!me.UnoCadaVez.Wait(PlazoDelTurno)) return Mal(409, "personaje-ocupado");
            try
            {
                return AutoTravel.TakeZaapAsync(me, Numero(cuerpo, "from"), Numero(cuerpo, "to")).GetAwaiter().GetResult()
                    ? Bien(new { map = me.State.MapId }) : Mal(409, "zaap");
            }
            finally { me.UnoCadaVez.Release(); }
        }

        /// <summary>{ go } or { mechanics, off }: the dungeon window's list, after the trip to the door of the one asked for, or the choice about that one's mechanics.</summary>
        private static Respuesta Dungeons(string cuerpo, long account)
        {
            if (InTheWorld(account) is not { } me) return Mal(409, "world");
            int go = (int)Math.Clamp(Numero(cuerpo, "go"), 0, int.MaxValue);
            if (!me.UnoCadaVez.Wait(PlazoDelTurno)) return Mal(409, "personaje-ocupado");
            try
            {
                int choice = (int)Math.Clamp(Numero(cuerpo, "mechanics"), 0, int.MaxValue);
                var (said, gone) = choice != 0 ? (DungeonMechanics.Choose(me, choice, Numero(cuerpo, "off") == 1), false)
                    : go == 0 ? ("", false) : DungeonTravel.GoAsync(me, go).GetAwaiter().GetResult();
                return Bien(DungeonTravel.Window(me, said, gone));
            }
            finally { me.UnoCadaVez.Release(); }
        }

        /// <summary>
        /// { do, season, tier, track }: the Challenge Center, after doing what is asked: "claim" a tier's reward of a track, "claimall"
        /// a season's, or "travel" to the door of the featured dungeon. Without "do" it only tells.
        /// </summary>
        private static Respuesta ChallengeCenter(string cuerpo, long account)
        {
            if (InTheWorld(account) is not { } me) return Mal(409, "world");
            if (!PassSeasons.Figures.Enabled) return Mal(404, "pass");
            string what = Texto(cuerpo, "do") ?? "", track = Texto(cuerpo, "track") ?? "";
            if (what is not ("" or "claim" or "claimall" or "travel")) return Mal(400, "do");
            if (what == "claim" && track is not (PassStore.Free or PassStore.Premium)) return Mal(400, "track");
            if (!me.UnoCadaVez.Wait(PlazoDelTurno)) return Mal(409, "personaje-ocupado");
            try { return Bien(PassWindow.AnswerAsync(me, what, Texto(cuerpo, "season") ?? "", (int)Math.Clamp(Numero(cuerpo, "tier"), 0, PassSeason.MostTiers), track).GetAwaiter().GetResult()); }
            finally { me.UnoCadaVez.Release(); }
        }

        /// <summary>{ command }: one line of the .season or .pass commands, for a tool instead of the chat. Administrators only.</summary>
        private static Respuesta AdministerPass(string cuerpo, long account)
        {
            string line = (Texto(cuerpo, "command") ?? "").Trim();
            if (PassAdmin.Run(account, InTheWorld(account)?.CharacterId ?? 0, line) is not { } said) return Mal(400, "command");
            return Bien(new { said });
        }

        /// <param name="act">What to tell the player once done; null when it is not the moment for it.</param>
        private static Respuesta InItsTurn(long account, Func<GameSession, Task<string?>> act)
        {
            if (InTheWorld(account) is not { } me) return Mal(409, "world");
            if (!me.UnoCadaVez.Wait(PlazoDelTurno)) return Mal(409, "personaje-ocupado");
            try { return act(me).GetAwaiter().GetResult() is { } said ? Bien(HudOf(me, said)) : Mal(409, "tutorial"); }
            finally { me.UnoCadaVez.Release(); }
        }

        internal static object HudOf(GameSession me, string said)
        {
            long id = me.State.CharacterId;
            var chosen = WorldDifficulty.ChosenBy(id);
            var counts = WorldDifficulty.For(id);
            int level = me.State.CharacterLevel;
            bool on = AscensionLevels.Enabled;
            var (gained, needed) = on ? AscensionLevels.Towards(level, me.State.Experience) : (0, 0);
            return new
            {
                said,
                fighting = me.State.IsInFight,
                difficulty = chosen.Id,
                // The party leader's, when it is another one: it is what the fights are at.
                leaders = counts == chosen ? "" : counts.Name,
                difficulties = AscendiaBalance.Current.Difficulties.Select(d => new { id = d.Id, name = d.Name, life = d.Life, damage = d.Damage, experience = d.Experience }),
                spells = SpellAscension.Enabled,
                dungeons = true,
                forge = new { on = ForgeWindow.Enabled, called = me.State.ForgeCalled.Times, @for = me.State.ForgeCalled.For, makes = ForgeWindow.Makes },
                tutorial = AscendiaTutorial.Hud(me),
                pass = PassWindow.Hud(me),
                ascension = new
                {
                    on,
                    level = on && level >= AscensionLevels.LastRegular ? AscensionLevels.Of(level) : -1,
                    progress = on ? AscensionLevels.Progress(level, me.State.Experience) : 0,
                    gained,
                    needed,
                    text = on ? AscensionLevels.Describe(level, me.State.Experience) : "",
                },
            };
        }
    }
}
