using System;
using MelonLoader;
using UnityEngine;

namespace JondoFix
{
    /// <summary>In a fight, an enemy's whole turn is drawn at twice the pace: its steps, its casts, the hits and the waits between them.</summary>
    /// <remarks>
    /// The game's own clock goes twice as fast from the start of an enemy's turn until the next turn starts, which is only once
    /// the client has drawn all of it. Players' turns and their summons' go as before. What an enemy does is the server's, and does not change.
    /// The client looks at its clock about once a second and puts it back to 1, so the pace is set again on every frame.
    /// </remarks>
    internal static class EnemyAttackPace
    {
        internal const float Times = 2f;

        /// <summary>No enemy's turn takes this long, in real seconds: the fight went away in the middle of one.</summary>
        private const float Longest = 30f;

        /// <summary>How many turns the log tells of in one run of the game.</summary>
        private const int TurnsLogged = 40;

        private static bool _fast;
        private static long _whose;
        private static float _since;
        private static int _putBack, _logged, _errors;

        internal static void Install(HarmonyLib.Harmony harmony)
        {
            if (ClientNames.HookFightTurns(harmony, TurnStarts, Normal))
                MelonLogger.Msg(FormattableString.Invariant($"[JondoFix] Enemies' turns go at {Times} times the usual pace."));
        }

        /// <param name="turn">Whose turn it is, and whether it is an enemy of the player's.</param>
        private static void TurnStarts(Func<(long Fighter, bool Enemy)> turn)
        {
            try
            {
                Normal();
                (_whose, bool enemy) = turn();
                if (!enemy) return;
                _since = Time.realtimeSinceStartup;
                _putBack = 0;
                _fast = true;
                Time.timeScale = Times;
            }
            catch (Exception ex)
            {
                if (_errors++ < 5) MelonLogger.Warning($"[JondoFix] Enemies' turns: {ex.Message}");
            }
        }

        private static void Normal()
        {
            if (!_fast) return;
            _fast = false;
            Time.timeScale = 1f;
            if (_logged++ < TurnsLogged)
                MelonLogger.Msg(FormattableString.Invariant(
                    $"[JondoFix] Enemy {_whose}'s turn: {Time.realtimeSinceStartup - _since:0.0} s at {Times} times the pace; the client put its clock back {_putBack} time(s)."));
        }

        /// <summary>From the mod's OnUpdate.</summary>
        internal static void Tick()
        {
            if (!_fast) return;
            if (Time.realtimeSinceStartup - _since > Longest) { Normal(); return; }
            if (Time.timeScale == Times) return;
            _putBack++;
            Time.timeScale = Times;
        }
    }
}
