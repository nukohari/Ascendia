using System;

namespace JondoFix
{
    /// <summary>
    /// How a pet of Ascendia's own flies beside its owner, in the map's units: abreast of it at whatever pace it goes, over
    /// to its other side when it turns round, and hovering there when it stands.
    /// </summary>
    /// <remarks>Without anything of the client's, so that the tests fly it too.</remarks>
    internal sealed class PetSteps
    {
        /// <summary>How far to its owner's side it keeps: about half a cell, and closer by the second while they go straight across.</summary>
        internal const float Aside = 60f, Closer = 16f;
        /// <summary>Farther than this its owner did not walk there: it is put beside it.</summary>
        internal const float Lost = 420f;
        /// <summary>Its beats of the wings to one loop of hovering, and the poses between hovering and full speed.</summary>
        internal const int Beats = 3, Leans = 3;
        /// <summary>The map's cells are twice as wide as high, so across its owner's way is this much up or down.</summary>
        private const float Across = 22f;
        /// <summary>It flies nearer the viewer than its owner by this, and behind its owner's back when it changes sides.</summary>
        private const float Nearer = 8f, Round = 34f;
        private const float Pull = 9f, Swing = 5f, Moving = 20f, FullSpeed = 240f, Slice = 1 / 90f;

        internal float X { get; private set; }
        internal float Y { get; private set; }
        internal bool FacesLeft { get; private set; }
        /// <summary>From 0, hovering, to 1, flying at full speed.</summary>
        internal float Lean { get; private set; }
        /// <summary>How far it is into its loop of hovering, from 0 to 1; the beats go on through it whatever it does.</summary>
        internal float Phase { get; private set; }

        private bool _placed;
        private float _ownerX, _ownerY, _paceX, _paceY, _speedX, _speedY, _sideX, _sideY, _toX, _toY;

        /// <summary>Beside its owner at once, on its left.</summary>
        internal void Place(float ownerX, float ownerY)
        {
            _sideX = _toX = -Aside;
            _sideY = _toY = -Nearer;
            X = ownerX + _sideX;
            Y = ownerY + _sideY;
            _ownerX = ownerX;
            _ownerY = ownerY;
            _paceX = _paceY = _speedX = _speedY = Lean = 0f;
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
            float beat = hoverSeconds / Beats + (flySeconds - hoverSeconds / Beats) * Lean;
            Phase = (Phase + seconds / (beat * Beats)) % 1f;
        }

        private void Fly(float paceX, float paceY, float seconds)
        {
            // Its owner's pace, without the unevenness of single frames.
            float ease = Ease(12f, seconds);
            _paceX += (paceX - _paceX) * ease;
            _paceY += (paceY - _paceY) * ease;
            float pace = (float)Math.Sqrt(_paceX * _paceX + _paceY * _paceY);
            if (pace > Moving)
            {
                float alongX = _paceX / pace, alongY = _paceY / pace;
                // Straight up or down it keeps the side it is on and looks where it looked.
                if (Math.Abs(alongX) > 0.25f)
                {
                    FacesLeft = alongX < 0f;
                    float aside = Aside - Closer * Math.Clamp((Math.Abs(alongX) - 0.9f) * 10f, 0f, 1f);
                    _toX = FacesLeft ? aside : -aside;
                }
                _toY = Across * Math.Clamp(alongX * alongX * alongY / 0.36f, -1f, 1f) - Nearer;
            }
            else
            {
                _toX = _toX < 0f ? -Aside : Aside;
                _toY = -Nearer;
            }
            ease = Ease(Swing, seconds);
            float beforeX = _sideX, beforeY = Height();
            _sideX += (_toX - _sideX) * ease;
            _sideY += (_toY - _sideY) * ease;
            // Drawn to its place, and going as its place goes, so that it does not fall behind.
            float wantX = _paceX + (_sideX - beforeX) / seconds, wantY = _paceY + (Height() - beforeY) / seconds;
            _speedX += (Pull * Pull * (_ownerX + _sideX - X) + 2 * Pull * (wantX - _speedX)) * seconds;
            _speedY += (Pull * Pull * (_ownerY + Height() - Y) + 2 * Pull * (wantY - _speedY)) * seconds;
            X += _speedX * seconds;
            Y += _speedY * seconds;
            Lean += (Math.Min(1f, Distance(_speedX, _speedY) / FullSpeed) - Lean) * Ease(7f, seconds);
        }

        private float Height() => _sideY + Round * Math.Max(0f, 1f - _sideX * _sideX / (Aside * Aside));

        /// <summary>Which frame to show: of hovering, or of flying, whose frames are one beat for each of the leans in turn.</summary>
        internal (bool Flies, int Frame) Shows(int hoverFrames, int flyFrames)
        {
            int lean = (int)Math.Round(Lean * Leans);
            if (lean == 0) return (false, Math.Min((int)(Phase * hoverFrames), hoverFrames - 1));
            int beat = flyFrames / Leans;
            return (true, (lean - 1) * beat + Math.Min((int)(Phase * Beats % 1f * beat), beat - 1));
        }

        private static float Ease(float rate, float seconds) => 1f - (float)Math.Exp(-rate * seconds);

        private static float Distance(float x, float y) => (float)Math.Sqrt(x * x + 4f * y * y);
    }
}
