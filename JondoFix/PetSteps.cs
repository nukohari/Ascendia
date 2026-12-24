using System;

namespace JondoFix
{
    /// <summary>
    /// How a pet of Ascendia's own walks after its owner, in the map's units: it stays where it is until its owner is a
    /// lead away, then trots after it, no closer than the lead, and steps aside when its owner stops on top of it.
    /// </summary>
    /// <remarks>Without anything of the client's, so that the tests walk it too.</remarks>
    internal sealed class PetSteps
    {
        /// <summary>How far it lets its owner go: a bit over half a cell. Up and down count double, as the map's cells are twice as wide as high.</summary>
        internal const float Lead = 58f;
        /// <summary>Farther than this its owner did not walk there: it is put beside it.</summary>
        internal const float Lost = 420f;
        private const float Close = 34f, Start = 14f, Slowest = 70f, Fastest = 900f, Eager = 5f;
        /// <summary>How long it goes on walking on the spot between two small steps.</summary>
        private const float Settle = 0.12f;

        internal float X { get; private set; }
        internal float Y { get; private set; }
        internal bool Walking { get; private set; }
        internal bool FacesLeft { get; private set; }
        /// <summary>How far it is into its loop of standing or of walking, from 0 to 1.</summary>
        internal float Phase { get; private set; }

        private bool _placed;
        private float _ownerX, _ownerY, _still, _owed;

        /// <summary>Beside its owner at once, on its left and a little behind.</summary>
        internal void Place(float ownerX, float ownerY)
        {
            X = ownerX - Lead;
            Y = ownerY + 5f;
            _ownerX = ownerX;
            _ownerY = ownerY;
            _placed = true;
            Walking = FacesLeft = false;
            Phase = _still = _owed = 0f;
        }

        /// <param name="idleSeconds">How long its loop of standing lasts.</param>
        /// <param name="walkSeconds">And its loop of walking, at an easy pace.</param>
        internal void Step(float ownerX, float ownerY, float seconds, float idleSeconds, float walkSeconds)
        {
            float dx = ownerX - X, dy = ownerY - Y, away = Distance(dx, dy);
            if (!_placed || away > Lost) { Place(ownerX, ownerY); return; }
            if (seconds <= 0f) return;
            seconds = Math.Min(seconds, 0.1f);
            bool ownerStands = Distance(ownerX - _ownerX, ownerY - _ownerY) < 0.05f;
            _ownerX = ownerX;
            _ownerY = ownerY;

            // Where it would stand: a lead away on the side it is on, or aside when its owner stands on it.
            float toX = X, toY = Y;
            if (away > Lead)
            {
                toX = ownerX - dx / away * Lead;
                toY = ownerY - dy / away * Lead;
            }
            else if (ownerStands && away < Close)
            {
                toX = ownerX + (dx > 0f ? -Lead : Lead);
                toY = ownerY + 5f;
            }
            _owed = Distance(toX - X, toY - Y);

            bool goes = _owed > (Walking ? 0.5f : Start);
            float pace = 1f;
            if (goes)
            {
                float speed = Math.Clamp(_owed * Eager, Slowest, Fastest), part = Math.Min(1f, speed * seconds / _owed);
                float stepX = (toX - X) * part, stepY = (toY - Y) * part;
                X += stepX;
                Y += stepY;
                // Straight up or down it keeps the side it was looking to.
                if (Math.Abs(stepX) > 0.15f * Distance(stepX, stepY)) FacesLeft = stepX < 0f;
                pace = Math.Clamp(speed / 170f, 0.8f, 1.7f);
                _still = 0f;
            }
            else _still += seconds;

            bool walking = goes || Walking && _still < Settle;
            if (walking != Walking) Phase = 0f;
            Walking = walking;
            Phase = (Phase + seconds * pace / (walking ? walkSeconds : idleSeconds)) % 1f;
        }

        private static float Distance(float x, float y) => (float)Math.Sqrt(x * x + 4f * y * y);
    }
}
