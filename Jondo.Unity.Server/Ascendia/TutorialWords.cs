using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Ascendia
{
    /// <param name="To">The talk it goes to: null goes on with this one, and an empty one ends it with nothing done.</param>
    internal sealed record TutorialAnswer(string Text, string? To = null);

    /// <summary>One thing a character says, shown alone, and what can be answered.</summary>
    internal sealed record TutorialPage(string Says, IReadOnlyList<TutorialAnswer> Answers);

    /// <summary>Where a player is in a talk. It is kept when the window is closed, so that the talk goes on from there.</summary>
    /// <param name="Message">Which of the character's messages it was said with.</param>
    internal sealed record TutorialPlace(string Role, string Talk, int Page, int Message);

    /// <summary>What the tutorial's characters say (content/ascendia/tutorial.json), by their parts and the names of the talks.</summary>
    internal static class TutorialWords
    {
        private const string File = "ascendia/tutorial.json";

        /// <summary>The answer to what asks nothing.</summary>
        internal const string Continue = "Continue";

        private static readonly object Gate = new();
        private static IReadOnlyDictionary<(string Role, string Talk), IReadOnlyList<TutorialPage>> _talks = new Dictionary<(string, string), IReadOnlyList<TutorialPage>>();
        private static DateTime _readAt;

        /// <summary>A talk, page by page; none when the file has no such talk.</summary>
        internal static IReadOnlyList<TutorialPage> Of(string role, string talk) => All.GetValueOrDefault((role, talk)) ?? [];

        /// <summary>The file as it is now, and the last good one while it cannot be read.</summary>
        internal static IReadOnlyDictionary<(string Role, string Talk), IReadOnlyList<TutorialPage>> All
        {
            get
            {
                string path = Paths.ContentFile(File);
                var written = System.IO.File.GetLastWriteTimeUtc(path);
                lock (Gate)
                {
                    if (written == _readAt) return _talks;
                    _readAt = written;
                    try { _talks = Parse(System.IO.File.ReadAllText(path)); }
                    catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException)
                    {
                        Console.WriteLine($"[Ascendia] {File} could not be read: {ex.Message}");
                    }
                    return _talks;
                }
            }
        }

        internal static IReadOnlyDictionary<(string Role, string Talk), IReadOnlyList<TutorialPage>> Parse(string text)
        {
            using var document = JsonDocument.Parse(text);
            var talks = new Dictionary<(string Role, string Talk), IReadOnlyList<TutorialPage>>();
            var borrowed = new List<((string Role, string Talk) Talk, string From)>();
            foreach (var role in document.RootElement.GetProperty("talks").EnumerateObject())
                foreach (var talk in role.Value.EnumerateObject())
                {
                    var pages = new List<(string Says, List<TutorialAnswer> Answers)>();
                    foreach (var entry in talk.Value.EnumerateArray())
                    {
                        if (entry.ValueKind == JsonValueKind.String) pages.Add((entry.GetString()!, []));
                        else if (pages.Count == 0) throw new JsonException($"{role.Name}'s {talk.Name} begins with an answer.");
                        else if (entry.TryGetProperty("answersOf", out var from)) borrowed.Add(((role.Name, talk.Name), from.GetString()!));
                        else pages[^1].Answers.Add(new(entry.GetProperty("player").GetString()!, entry.TryGetProperty("to", out var to) ? to.GetString() : null));
                    }
                    if (pages.Count == 0) throw new JsonException($"{role.Name}'s {talk.Name} is empty.");
                    talks[(role.Name, talk.Name)] = pages.Select(p => new TutorialPage(p.Says, p.Answers.Count > 0 ? p.Answers : [new(Continue)])).ToList();
                }
            foreach (var (talk, from) in borrowed)
                talks[talk] = [.. talks[talk].SkipLast(1), talks[talk][^1] with { Answers = talks[(talk.Role, from)][^1].Answers }];
            foreach (var ((role, talk), pages) in talks)
                foreach (string to in pages.SelectMany(p => p.Answers).Select(a => a.To).OfType<string>().Where(to => to.Length > 0))
                    if (!talks.ContainsKey((role, to))) throw new JsonException($"{role}'s {talk} goes to {to}, which is not there.");
            return talks;
        }
    }
}
