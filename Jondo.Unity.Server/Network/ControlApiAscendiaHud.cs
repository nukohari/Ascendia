using System;
using System.Linq;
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
        private static Respuesta AscendiaHud(long account)
            => InTheWorld(account) is { } me ? Bien(HudOf(me, "")) : Mal(409, "world");

        private static Respuesta ChooseDifficulty(string cuerpo, long account)
        {
            if (InTheWorld(account) is not { } me) return Mal(409, "world");
            if (WorldDifficulty.Find(Texto(cuerpo, "difficulty")) is not { } wanted) return Mal(400, "difficulty");
            string said = AscendiaCommands.Difficulty(new ModCommandRequest(account, me.State.CharacterId,
                DatabaseManager.GetAccountRole(account), wanted.Id, me.State.Language ?? ""));
            return Bien(HudOf(me, said));
        }

        /// <summary>{ rarity, times }: ten shards of a rarity into one of the next, as many times as asked.</summary>
        private static Respuesta CombineShards(string cuerpo, long account)
        {
            if (InTheWorld(account) is not { } me) return Mal(409, "world");
            if (AscendiaBalance.Current.AscendedMonsters.Rarity(Texto(cuerpo, "rarity")) is not { } rarity) return Mal(400, "rarity");
            int times = (int)Math.Clamp(Numero(cuerpo, "times"), 1, int.MaxValue);
            if (!me.UnoCadaVez.Wait(PlazoDelTurno)) return Mal(409, "personaje-ocupado");
            try
            {
                using (SessionContext.Push(me))
                    return Bien(HudOf(me, AscensionShards.ConvertAsync(me, rarity, times).GetAwaiter().GetResult()));
            }
            finally { me.UnoCadaVez.Release(); }
        }

        private static object ShardsOf(GameSession me)
        {
            var figures = AscendiaBalance.Current.AscendedMonsters;
            return new
            {
                on = AscensionShards.Enabled,
                each = figures.ShardsForNext,
                list = !AscensionShards.Enabled ? [] : figures.Rarities.Select(r => new
                {
                    id = r.Id, name = r.Name, colour = r.Colour, item = r.Shard, held = AscensionShards.Held(me, r.Shard),
                    next = AscensionShards.Next(r)?.Name ?? "",
                }).ToArray(),
            };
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
                shards = ShardsOf(me),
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
