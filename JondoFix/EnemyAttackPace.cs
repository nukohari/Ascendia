using System;
using MelonLoader;
using UnityEngine;

namespace JondoFix
{
    /// <summary>In a fight, an enemy monster's attack is drawn at twice the pace: the cast, what flies, the hits and the waits between them.</summary>
    /// <remarks>
    /// The client plays a fight as sequences, one after the other, and all of it by the game's own clock. That clock goes twice as
    /// fast while an enemy's cast is the sequence played, and as before for anything else: players' and their summons' spells, and
    /// everybody's steps. What the attack does is the server's, and does not change.
    /// </remarks>
    internal static class EnemyAttackPace
    {
        internal const float Times = 2f;

        /// <summary>No attack takes this long, in real seconds: the fight went away in the middle of one.</summary>
        private const float Longest = 20f;

        private static bool _fast;
        private static float _before, _since;
        private static int _errors;

        internal static void Install(HarmonyLib.Harmony harmony)
        {
            if (ClientNames.HookEnemyAttacks(harmony, Begins, Normal))
                MelonLogger.Msg(FormattableString.Invariant($"[JondoFix] Enemies attack at {Times} times the usual pace."));
        }

        /// <summary>A sequence of the fight begins.</summary>
        private static void Begins(Func<bool> enemyAttack)
        {
            try
            {
                Normal();
                if (!enemyAttack()) return;
                _before = Time.timeScale;
                _since = Time.realtimeSinceStartup;
                _fast = true;
                Time.timeScale = _before * Times;
            }
            catch (Exception ex)
            {
                if (_errors++ < 5) MelonLogger.Warning($"[JondoFix] Enemy attacks: {ex.Message}");
            }
        }

        private static void Normal()
        {
            if (!_fast) return;
            _fast = false;
            Time.timeScale = _before;
        }

        /// <summary>From the mod's OnUpdate.</summary>
        internal static void Tick()
        {
            if (_fast && Time.realtimeSinceStartup - _since > Longest) Normal();
        }
    }
}
