using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Ascendia
{
    /// <summary>
    /// What Ascendia tells one player: in the chat's information channel, and kept for the client mod to show on
    /// the screen (JondoFix/AscendiaHud.cs), because a client whose chat has that channel off shows nothing of it.
    /// </summary>
    internal static class AscendiaNotices
    {
        /// <summary>A client without the mod never collects them: only the last ones are kept.</summary>
        private const int Kept = 5;

        internal static Task SendAsync(GameSession session, string text)
        {
            var waiting = session.State.AscendiaNotices;
            waiting.Enqueue(text);
            while (waiting.Count > Kept && waiting.TryDequeue(out _)) { }
            return session.SendAsync(InfoMessages.Notice(text));
        }

        /// <summary>Those not collected yet, oldest first; each is given once.</summary>
        internal static List<string> Collect(ConcurrentQueue<string> waiting)
        {
            var texts = new List<string>();
            while (texts.Count < Kept && waiting.TryDequeue(out string? text)) texts.Add(text);
            return texts;
        }
    }
}
