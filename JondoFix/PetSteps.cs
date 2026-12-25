using System;

namespace JondoFix
{
    /// <summary>
    /// How a pet of Ascendia's own flies beside its owner, in the map's units: at its side, setting off and slowing down
    /// softly, and hovering there when it stands. When its owner turns back it lets them pass and comes after them.
    /// </summary>
    /// <remarks>
    /// Without anything of the client's, so that the tests fly it too. Most walks last about a second, turn once or twice
    /// and start and stop at once: what it does must be calm for those, not for a long straight run.
    /// </remarks>
    internal sealed class PetSteps
    {
        /// <summary>How far to its owner's side it keeps: about three quarters of a cell, so that its nose is clear of them.</summary>
        internal const float Aside = 70f;
        /// <summary>Farther than this its owner did not walk there: it is put beside it.</summary>
        internal const float Lost = 420f;
        /// <summary>Its beats of the wings to one loop of hovering, and the poses between hovering and full speed.</summary>
        internal const int Beats = 3, Leans = 4;
        /// <summary>It changes sides once its owner has gone back this far: more than one step of a zigzag, which is 43.</summary>
        private const float Back = 50f;
        /// <summary>It flies lower on the map than its owner by this, and higher while they pass each other.</summary>
        private const float Nearer = 8f, Over = 26f;
        /// <summary>How firmly it is drawn to its place, and how much of its owner's pace it takes on: less than all, so that it slows down into its place and not past it.</summary>
        private const float Pull = 8f, Along = 0.55f;
        private const float FullSpeed = 260f, Turning = 0.24f, Slice = 1 / 90f;

        internal float X { get; private set; }
        internal float Y { get; private set; }
        /// <summary>How wide it is drawn: 1 facing right, -1 facing left, and in between while it turns round.</summary>
        internal float Turn { get; private set; }
        internal bool FacesLeft { get; private set; }
        /// <summary>From 0, hovering, to 1, flying at full speed.</summary>
        internal float Lean { get; private set; }
        /// <summary>How far it is into its loop of hovering, from 0 to 1; the beats go on through it whatever it does.</summary>
        internal float Phase { get; private set; }

        private bool _placed;
        private int _pose;
        private float _ownerX, _ownerY, _paceX, _paceY, _speedX, _speedY, _farthest;

        /// <summary>Beside its owner at once, on its left.</summary>
        internal void Place(float ownerX, float ownerY)
        {
            X = ownerX - Aside;
            Y = ownerY - Nearer;
            _ownerX = _farthest = ownerX;
            _ownerY = ownerY;
            _paceX = _paceY = _speedX = _speedY = Lean = 0f;
            _pose = 0;
            Turn = 1f;
            FacesLeft = false;
            _placed = true;
        }

        /// <param name="hoverSeconds">How long its loop of hovering lasts.</param>
        /// <param name="flySeconds">And one beat of its wings at full speed.</param>
        internal void Step(float ownerX, float ownerY, float seconds, float hoverSeconds, float flySeconds)
        {
            if (!_placed || Distance(ownerX - _ownerX, ownerY - _ownerY) > Lost || Distance(ownerX - X, ownerY - Y) > Lost) { Place(ownerX, ownerY); return; }
            if (seconds <= 0f) return;
            // After a long frame it catches up in small slices, as its owner went evenly through it.
            float whole = Math.Min(seconds, 1f);
            int slices = Math.Max(1, (int)Math.Ceiling(whole / Slice));
            float slice = whole / slices, goneX = (ownerX - _ownerX) / slices, goneY = (ownerY - _ownerY) / slices;
            for (int i = 0; i < slices; i++)
            {
                _ownerX += goneX;
                _ownerY += goneY;
                Fly(goneX / slice, goneY / slice, slice);
            }
            _ownerX = ownerX;
            _ownerY = ownerY;
            // A pose is left only when well into the next one, so that it does not flicker between two.
            if (Math.Abs(Lean * Leans - _pose) > 0.65f) _pose = (int)Math.Round(Lean * Leans);
            float beat = hoverSeconds / Beats + (flySeconds - hoverSeconds / Beats) * Lean;
            Phase = (Phase + seconds / (beat * Beats)) % 1f;
        }

        private void Fly(float paceX, float paceY, float seconds)
        {
            float ease = Ease(20f, seconds);
            _paceX += (paceX - _paceX) * ease;
            _paceY += (paceY - _paceY) * ease;

            // The side away from where its owner goes. How far they went decides it, so the steps of a zigzag do not.
            _farthest = FacesLeft ? Math.Min(_farthest, _ownerX) : Math.Max(_farthest, _ownerX);
            if (Math.Abs(_ownerX - _farthest) > Back)
            {
                FacesLeft = !FacesLeft;
                _farthest = _ownerX;
            }
            Turn = FacesLeft ? Math.Max(-1f, Turn - 2f * seconds / Turning) : Math.Min(1f, Turn + 2f * seconds / Turning);

            float aside = (X - _ownerX) / Aside, toX = _ownerX + (FacesLeft ? Aside : -Aside);
            float toY = _ownerY - Nearer + (Nearer + Over) * Math.Max(0f, 1f - aside * aside * 1.6f);
            _speedX += (Pull * Pull * (toX - X) + 2 * Pull * (Along * _paceX - _speedX)) * seconds;
            _speedY += (Pull * Pull * (toY - Y) + 2 * Pull * (Along * _paceY - _speedY)) * seconds;
            X += _speedX * seconds;
            Y += _speedY * seconds;
            Lean += (Math.Min(1f, Distance(_speedX, _speedY) / FullSpeed) - Lean) * Ease(5f, seconds);
        }

        /// <summary>Which frame to show: of hovering, or of flying, whose frames are one beat for each of the poses in turn.</summary>
        internal (bool Flies, int Frame) Shows(int hoverFrames, int flyFrames)
        {
            if (_pose == 0) return (false, Math.Min((int)(Phase * hoverFrames), hoverFrames - 1));
            int beat = flyFrames / Leans;
            return (true, (_pose - 1) * beat + Math.Min((int)(Phase * Beats % 1f * beat), beat - 1));
        }

        private static float Ease(float rate, float seconds) => 1f - (float)Math.Exp(-rate * seconds);

        private static float Distance(float x, float y) => (float)Math.Sqrt(x * x + 4f * y * y);
    }
}
