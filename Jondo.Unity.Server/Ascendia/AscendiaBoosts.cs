using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// The potions that double the experience or the drops of a character's fights for a while (owner, 2027-01-01):
    /// content/ascendia/boosts.json says which item does what, and for how long.
    /// </summary>
    /// <remarks>
    /// The time is that of the clock, in a fight or out of it, connected or not. Another potion of the same kind adds its time
    /// to what is left and does not double twice. As everything that raises the loot here, "double drops" doubles the chance of
    /// each. The kamas, the Ascension Shards, the anomaly fragments and the Pass XP stay as they are.
    /// </remarks>
    internal static class AscendiaBoosts
    {
        internal const string File = "ascendia/boosts.json";
        internal const string Experience = "experience", Drops = "drops";

        internal sealed record Potion(int Item, string Kind, int Minutes);

        /// <param name="Experience">What a fight pays more while the experience potion lasts, in percent: 100 is double.</param>
        /// <param name="Drops">The same for the chance of each drop.</param>
        internal sealed record Figures(int Experience, int Drops, List<Potion> Potions);

        private static readonly Lazy<Figures> Read = new(() => Parse(System.IO.File.ReadAllText(Paths.ContentFile(File))));

        internal static Figures Parse(string text)
        {
            var figures = JsonSerializer.Deserialize<Figures>(text, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            if (figures.Experience is < 0 or > 1000 || figures.Drops is < 0 or > 1000 || figures.Potions.Any(p => p.Kind is not (Experience or Drops) || p.Minutes is < 1 or > 1440))
                throw new InvalidDataException($"{File}: a figure is out of range.");
            return figures;
        }

        /// <summary>The clock, for the tests to move.</summary>
        internal static Func<DateTimeOffset> Clock = static () => DateTimeOffset.UtcNow;

        internal static Potion? Of(int item) => Read.Value.Potions.FirstOrDefault(p => p.Item == item);

        /// <summary>What lasts on a character, with the seconds left of each.</summary>
        internal static List<(string Kind, long Left)> On(long character)
        {
            long now = Clock().ToUnixTimeSeconds();
            using var db = AscendiaStore.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT Kind, EndsAt - $now FROM CharacterBoosts WHERE CharacterId = $c AND EndsAt > $now ORDER BY Kind DESC;";
            command.Parameters.AddWithValue("$c", character);
            command.Parameters.AddWithValue("$now", now);
            using var reader = command.ExecuteReader();
            var on = new List<(string, long)>();
            while (reader.Read()) on.Add((reader.GetString(0), reader.GetInt64(1)));
            return on;
        }

        /// <summary>What a character's fights pay more of that kind now, in percent.</summary>
        internal static int PercentOf(long character, string kind)
            => !On(character).Any(b => b.Kind == kind) ? 0 : kind == Experience ? Read.Value.Experience : Read.Value.Drops;

        /// <summary>Adds a potion's time to what the character has left of it. The seconds it lasts now.</summary>
        internal static long Add(long character, string kind, int minutes)
        {
            long now = Clock().ToUnixTimeSeconds();
            return PassStore.Within(t =>
            {
                long ends = Math.Max(now, t.One<long>("SELECT EndsAt FROM CharacterBoosts WHERE CharacterId = $c AND Kind = $k;", ("$c", character), ("$k", kind))) + minutes * 60L;
                t.Do("INSERT INTO CharacterBoosts (CharacterId, Kind, EndsAt) VALUES ($c, $k, $e) ON CONFLICT (CharacterId, Kind) DO UPDATE SET EndsAt = excluded.EndsAt;",
                    ("$c", character), ("$k", kind), ("$e", ends));
                return ends - now;
            });
        }

        /// <summary>Whether the item is one of these potions: then it has been drunk, unless it could not be taken from the bag.</summary>
        internal static async Task<bool> TryUseAsync(GameSession session, Equipment.Item item)
        {
            if (Of(item.Template) is not { } potion) return false;
            if (!await ItemUseHandler.SpendOneAsync(session, item.Uid)) return true;
            long left = Add(session.CharacterId, potion.Kind, potion.Minutes);
            await session.SendAsync(InfoMessages.Notice($"{NameOf(potion.Kind)} for {Said(left)}."));
            Console.WriteLine($"[Ascendia] {session.State.CharacterName} drinks {item.Template}: {potion.Kind} for {left} s.");
            return true;
        }

        internal static string NameOf(string kind)
            => kind == Experience ? Read.Value.Experience == 100 ? "Double experience from fights" : $"+{Read.Value.Experience}% experience from fights"
                                  : Read.Value.Drops == 100 ? "Double chance of drops" : $"+{Read.Value.Drops}% chance of drops";

        private static string Said(long seconds)
        {
            long minutes = (seconds + 59) / 60;
            string hours = minutes >= 120 ? $"{minutes / 60} hours" : minutes >= 60 ? "1 hour" : "", rest = minutes % 60 == 0 ? "" : minutes % 60 == 1 ? "1 minute" : $"{minutes % 60} minutes";
            return hours.Length > 0 && rest.Length > 0 ? $"{hours} and {rest}" : hours + rest;
        }
    }
}
