using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Client;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// What a line of an item is called and what its figure looks like: "#1{{~1~2 to }}#2% Critical" of 5 is "Critical" and
    /// "5%". In English from the client's own texts; without those, as in <see cref="AscendedMonsters.NameOf"/>, in the
    /// server's own Spanish.
    /// </summary>
    internal static class EffectWords
    {
        /// <param name="Before">A minus for what an item takes away.</param>
        /// <param name="After">The percent sign, or nothing.</param>
        internal sealed record Words(string Name, string Before, string Between, string After);

        // Only what is a figure and a name. A title, a spell or a date has another form.
        private static readonly Regex Figure = new(@"^\s*(-?)#1\{\{~1~2(.*?)\}\}#2\s*(%?)\s*(\S.*)$");

        private static readonly Lazy<Dictionary<int, Words>> All = new(Read);

        /// <summary>The words of an effect; null for one that is no plain figure.</summary>
        internal static Words? Of(int effect) => All.Value.GetValueOrDefault(effect);

        /// <summary>An effect's words out of the client's text for it.</summary>
        internal static Words? From(string text)
        {
            if (Figure.Match(text) is not { Success: true } found) return null;
            // Named by themselves, so many of them: "Damage{{~ps}}" is Damages and what is for none is left out.
            string name = Regex.Replace(Regex.Replace(found.Groups[4].Value, @"\{\{~p(.*?)\}\}", "$1"), @"\{\{.*?\}\}", "").Trim();
            if (name.Length == 0 || name.Contains('#')) return null;
            string between = found.Groups[2].Value.TrimEnd('-').Trim();
            return new(char.ToUpperInvariant(name[0]) + name[1..], found.Groups[1].Value, between.Length > 0 ? $" {between} " : " ", found.Groups[3].Value);
        }

        /// <summary>The figure of a line: the one it was rolled at, or from the least to the most of a weapon's blow.</summary>
        internal static string FigureOf(Words words, Equipment.ItemEffect line)
        {
            var (low, high) = line.Value != 0 ? (line.Value, 0) : (line.DiceNum, line.DiceSide);
            string range = high > low ? $"{low}{words.Between}{words.Before}{high}" : low.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return words.Before + range + words.After;
        }

        private static Dictionary<int, Words> Read()
        {
            var texts = ClientText.Open(Paths.ClientTextFile(ClientText.TagOf(GameLanguage.English)), GameLanguage.English,
                why => Console.WriteLine($"[Ascendia] What gear gives stays in Spanish at the forge: {why}"));
            var words = new Dictionary<int, Words>();
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT Id, COALESCE(DescriptionId, 0), COALESCE(Description, '') FROM Effects;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                if (From(texts?.Of(reader.GetInt64(1)) is { Length: > 0 } english ? english : reader.GetString(2)) is { } of) words[reader.GetInt32(0)] = of;
            return words;
        }
    }
}
