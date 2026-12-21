using System;

namespace QuickSlotsPlus.Core
{
    /*
     * Smooths what a controller stick points at on the wheel. A direction counts only while the stick
     * is held out: once it falls below HoldFraction of the furthest it went this push, it is being let
     * go, and the last direction stays. After it drops into the dead zone, the spring-back that briefly
     * shows on the opposite side is ignored for ReboundSeconds unless the stick is pushed well out.
     */
    public sealed class StickFilter
    {
        public const float HoldFraction = 0.8f;
        public const float ReboundSeconds = 0.15f;
        public const float FirmPush = 0.8f;

        private float peak;
        private bool inside = true;
        private float releasedAt = float.NegativeInfinity;

        /// <summary>The last direction taken (unit length), or (0, 0) before any.</summary>
        public (float x, float y) Direction { get; private set; }

        public bool HasDirection => Direction.x != 0f || Direction.y != 0f;

        public void Reset()
        {
            peak = 0f;
            inside = true;
            releasedAt = float.NegativeInfinity;
            Direction = (0f, 0f);
        }

        /// <summary>Feeds one reading at time seconds; true when it changed Direction.</summary>
        public bool Update(float x, float y, float deadZone, float time)
        {
            float magnitude = (float)Math.Sqrt(x * x + y * y);
            if (magnitude <= deadZone)
            {
                if (!inside)
                {
                    inside = true;
                    releasedAt = time;
                }
                peak = 0f;
                return false;
            }
            if (inside)
            {
                inside = false;
                // Back out right after letting go: the stick springing past the middle, unless pushed firmly.
                if (time - releasedAt < ReboundSeconds && magnitude < FirmPush)
                {
                    inside = true;
                    return false;
                }
            }
            peak = Math.Max(peak, magnitude);
            if (magnitude < peak * HoldFraction)
            {
                return false;
            }
            Direction = (x / magnitude, y / magnitude);
            return true;
        }
    }

    /*
     * Keeps the stick that aimed the wheel from also moving the player or the camera once the wheel
     * closes with it still held out: it is held back until it goes back through its dead zone or
     * turns more than TurnDegrees from where it was when the wheel closed.
     */
    public sealed class StickLatch
    {
        public const float TurnDegrees = 45f;
        /*
         * A stick let go springs back through the middle and a little past it. Given back the moment it
         * crossed the dead zone, the rest of that travel turned the camera on, then back the other way
         * (a snapback). So it is held until it has rested this close to the middle for RestSeconds, and
         * turning away only counts as a real push, past TurnAwayPush (or the dead zone, if larger).
         */
        public const float RestRadius = 0.2f;
        public const float RestSeconds = 0.15f;
        public const float TurnAwayPush = 0.5f;

        private float angle;
        private float restSince = -1f;

        public bool Latched { get; private set; }
        /// <summary>Which stick is held back: the left (moving) or the right (looking).</summary>
        public bool LeftStick { get; private set; }

        /// <summary>The wheel closed with this stick at (x, y): hold it back if it is out past deadZone.</summary>
        public void Latch(bool leftStick, float x, float y, float deadZone)
        {
            Latched = x * x + y * y > deadZone * deadZone;
            LeftStick = leftStick;
            angle = WheelRules.ArrowAngle(x, y);
            restSince = -1f;
        }

        /*
         * Feeds the held-back stick's reading at time now (seconds); lets it go back to the player once
         * it has rested in the middle, or is pushed well out in another direction.
         */
        public void Update(float x, float y, float deadZone, float now)
        {
            if (!Latched)
            {
                return;
            }
            float squared = x * x + y * y;
            if (squared <= RestRadius * RestRadius)
            {
                if (restSince < 0f)
                {
                    restSince = now;
                }
                if (now - restSince >= RestSeconds)
                {
                    Latched = false;
                }
                return;
            }
            restSince = -1f;
            float push = Math.Max(deadZone, TurnAwayPush);
            if (squared <= push * push)
            {
                return; // on its way back, or overshooting the middle
            }
            float turned = Math.Abs(WheelGeometry.Normalize(WheelRules.ArrowAngle(x, y) - angle + 180f) - 180f);
            if (turned > TurnDegrees)
            {
                Latched = false;
            }
        }

        public void Clear() => Latched = false;

        public bool Blocks(bool leftStick) => Latched && LeftStick == leftStick;
    }

    /*
     * A stick used like a d-pad, for a grid such as the item picker: pushed past the dead zone it
     * steps once towards its stronger axis, then again after RepeatDelay and every RepeatInterval
     * while held; back inside the dead zone it is ready to step at once again. Up is +y on the
     * stick and a row up (dy -1) on the grid.
     */
    public sealed class StickStepper
    {
        public const float RepeatDelay = 0.4f;
        public const float RepeatInterval = 0.15f;

        private int heldX, heldY;
        private float nextAt;
        private bool waiting;

        public void Reset()
        {
            heldX = heldY = 0;
            waiting = false;
        }

        /// <summary>Steps nothing until the stick is next inside the dead zone (one held from before).</summary>
        public void WaitForRelease()
        {
            Reset();
            waiting = true;
        }

        /// <summary>Feeds the stick at (x, y) at time seconds; the step to take this frame, or (0, 0).</summary>
        public (int dx, int dy) Update(float x, float y, float deadZone, float time)
        {
            if (x * x + y * y <= deadZone * deadZone)
            {
                Reset();
                return (0, 0);
            }
            if (waiting)
            {
                return (0, 0);
            }
            int dx = 0, dy = 0;
            if (Math.Abs(x) >= Math.Abs(y))
            {
                dx = Math.Sign(x);
            }
            else
            {
                dy = -Math.Sign(y);
            }
            if (dx != heldX || dy != heldY)
            {
                heldX = dx;
                heldY = dy;
                nextAt = time + RepeatDelay;
                return (dx, dy);
            }
            if (time >= nextAt)
            {
                nextAt = time + RepeatInterval;
                return (dx, dy);
            }
            return (0, 0);
        }
    }
}
