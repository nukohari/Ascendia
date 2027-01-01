using System;
using MelonLoader;

namespace JondoFix
{
    /// <summary>
    /// The client's own error reporter (Sentry), closed while the game plays on this emulator. With every connection to
    /// port 443 sent to the game server, its reports never reached anybody, and the game waits for the last of them when
    /// it is closed: when that one needed a new connection, Dofus stayed frozen until Windows ended it.
    /// </summary>
    internal static class ErrorReports
    {
        /// <summary>Where its connections are sent instead: a port of this computer that nobody answers.</summary>
        internal const int Nowhere = 9;

        private static int _frames;
        private static bool _said, _failed;

        internal static bool IsTheirs(string host) => host != null && host.Contains("sentry", StringComparison.OrdinalIgnoreCase);

        /// <summary>From the mod's OnUpdate: closed as soon as it is open, and again should the game open it again.</summary>
        internal static void Tick()
        {
            if (_failed || !JondoFixMod.UseLocalRedirect || _frames++ % 30 != 0) return;
            try
            {
                if (!Il2CppSentry.SentrySdk.IsEnabled) return;
                // Closing it waits for what it still has to send: here nothing is worth waiting for.
                var options = Il2CppSentry.SentrySdk.CurrentOptions;
                if (options != null) options.ShutdownTimeout = Il2CppSystem.TimeSpan.Zero;
                Il2CppSentry.SentrySdk.Close();
                if (_said) return;
                _said = true;
                MelonLogger.Msg("[JondoFix] The game's error reporter is closed: nothing to wait for when the game closes.");
            }
            catch (Exception ex)
            {
                _failed = true;
                MelonLogger.Warning($"[JondoFix] The game's error reporter stays open: {ex.Message}");
            }
        }
    }
}
