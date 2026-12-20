using System;

namespace QuickSlotsPlus.Core
{
    /*
     * A controller's Cycle next / previous open the wheel / overlay the moment they are pressed, like
     * the keyboard keys. Letting go quickly without aiming is still a plain step, so tapping goes on
     * working as it does on the classic bar.
     */
    public static class WheelRules
    {
        public static bool IsTap(float heldSeconds, bool aimed, float tapSeconds) => !aimed && heldSeconds < tapSeconds;

        /// <summary>What letting go of the button that opened the wheel does. tappable: a controller button that also steps.</summary>
        public static WheelRelease OnRelease(WheelSelectMode mode, bool tappable, float heldSeconds, bool aimed, float tapSeconds)
        {
            if (tappable && IsTap(heldSeconds, aimed, tapSeconds))
            {
                return WheelRelease.Step;
            }
            return mode == WheelSelectMode.QuickRelease ? WheelRelease.Apply : WheelRelease.StayOpen;
        }

        /*
         * The stick that aims: whichever of the left (lx, ly) and right (rx, ry) is pushed further,
         * once past deadZone; (0, 0) while neither is. Up is +y, whatever the game's invert-look
         * setting, so up on the stick is up on the wheel.
         */
        public static (float x, float y) Aim(float lx, float ly, float rx, float ry, float deadZone)
        {
            float left = lx * lx + ly * ly, right = rx * rx + ry * ry;
            float dead = deadZone * deadZone;
            if (left <= dead && right <= dead)
            {
                return (0f, 0f);
            }
            return right >= left ? (rx, ry) : (lx, ly);
        }

        /// <summary>The angle (degrees, 0 = right, counterclockwise) an arrow from the centre to (x, y) points at.</summary>
        public static float ArrowAngle(float x, float y) => WheelGeometry.Normalize((float)(Math.Atan2(y, x) * 180.0 / Math.PI));
    }
}
