using System;

namespace QuickSlotsPlus.Core
{
    /*
     * Angles are in degrees, counter-clockwise from the positive x axis (0 = right, 90 = up), and
     * y points up, like Unity's UI coordinates. These files use no Unity or game types, so the unit
     * tests can run them.
     */

    /*
     * Screen positions for the single-icon HUD, in the order the options menu lists them: the four
     * corners and the bottom centre. Not the top centre, where it would cover the compass.
     */
    public enum HudPosition
    {
        BottomRight,
        BottomCenter,
        BottomLeft,
        TopLeft,
        TopRight,
    }

    /// <summary>Where the HUD icon sits and how the popup of neighbouring items fans out from it.</summary>
    public static class HudLayout
    {
        /// <summary>The popup's items, in proportion to the equipped icon: 52 px at its default 88.</summary>
        public static float PopupIconSize(float hudIconSize) => (float)Math.Round(hudIconSize * 52f / 88f);

        /// <summary>The anchor, 0-1 across and up the screen.</summary>
        public static (float x, float y) Anchor(HudPosition position)
        {
            return position switch
            {
                HudPosition.BottomRight => (1f, 0f),
                HudPosition.BottomCenter => (0.5f, 0f),
                HudPosition.BottomLeft => (0f, 0f),
                HudPosition.TopLeft => (0f, 1f),
                HudPosition.TopRight => (1f, 1f),
                _ => (1f, 0f),
            };
        }

        /// <summary>The direction from the anchor towards the middle of the screen.</summary>
        public static float Facing(HudPosition position)
        {
            var (x, y) = Anchor(position);
            return WheelGeometry.Normalize((float)(Math.Atan2(0.5f - y, 0.5f - x) * 180.0 / Math.PI));
        }

        /*
         * How wide the popup's arc is. Along an edge it is a half circle; in a corner a half circle
         * would run off the screen at both ends, so it narrows to the quarter that faces inwards plus a
         * little either side.
         */
        /*
         * The popup arc's radius around the HUD icon: clear of it with room for the step prompts in
         * between, and wide enough that arcCount icons along span degrees do not crowd. Bottom centre,
         * whose arc runs flat out to both sides, gets more room again: it sits low on the busy part of
         * the screen, with the game's own text near it.
         */
        public static float PopupRadius(HudPosition position, float hudIconSize, float popupIconSize, int arcCount)
        {
            bool centre = position == HudPosition.BottomCenter;
            float clear = hudIconSize / 2f + popupIconSize * (centre ? 1.25f : 0.75f) + (centre ? 14f : 8f);
            if (arcCount <= 1)
            {
                return clear;
            }
            float spanRadians = ArcSpan(position) * (float)Math.PI / 180f;
            float spacing = popupIconSize * (centre ? 1.6f : 1.15f);
            return Math.Max(clear, spacing * (arcCount - 1) / spanRadians);
        }

        /// <summary>Bottom centre's arc: its ends rise this far above level, clear of the diving mask's rim in the bottom corners of the view.</summary>
        public const float CentreArcLift = 25f;

        public static float ArcSpan(HudPosition position)
        {
            var (x, y) = Anchor(position);
            bool corner = x != 0.5f && y != 0.5f;
            return corner ? 120f : position == HudPosition.BottomCenter ? 180f - 2f * CentreArcLift : 180f;
        }

        /*
         * Whether the next items go on the clockwise end of the arc. Next is always the end further to
         * the right on screen, so it matches Cycle next being the right-hand button (D-pad right) and
         * the order the bar's slots have: bottom right fans up for next and left for previous, top
         * left right for next and down for previous.
         */
        public static bool NextIsClockwise(HudPosition position)
        {
            float facing = Facing(position);
            float half = ArcSpan(position) / 2f;
            return Math.Cos((facing - half) * Math.PI / 180.0) >= Math.Cos((facing + half) * Math.PI / 180.0) - 1e-4;
        }

        /*
         * Where item index of count sits on the arc: index 0 is the furthest previous item, count - 1
         * the furthest next one. An index of -1 or count gives the spot one step past either end,
         * where the popup shows the Cycle previous / next button.
         */
        public static float ArcAngle(int index, int count, HudPosition position)
        {
            float facing = Facing(position);
            if (count <= 1)
            {
                return facing;
            }
            float span = ArcSpan(position);
            float step = span / (count - 1);
            return NextIsClockwise(position)
                ? WheelGeometry.Normalize(facing + span / 2f - index * step)
                : WheelGeometry.Normalize(facing - span / 2f + index * step);
        }

        public static (float x, float y) ArcPosition(int index, int count, HudPosition position, float radius)
        {
            double radians = ArcAngle(index, count, position) * Math.PI / 180.0;
            return ((float)(Math.Cos(radians) * radius), (float)(Math.Sin(radians) * radius));
        }

        /*
         * The offset of the HUD icon's centre from its anchor, inwards by margin + half the icon. A
         * label of labelBelow under the icon needs that much more room at the bottom of the screen,
         * where it was cut off by the screen edge; at the top it hangs inwards anyway. A corner also
         * moves cornerX further towards the middle, out from under the diving mask's curved rim.
         */
        public static (float x, float y) IconOffset(HudPosition position, float iconSize, float margin, float labelBelow = 0f, float cornerX = 0f)
        {
            var (x, y) = Anchor(position);
            float inset = margin + iconSize / 2f;
            float insetY = y < 0.5f ? inset + Math.Max(0f, labelBelow) : inset;
            float insetX = inset + Math.Max(0f, cornerX);
            return (Inward(x) * insetX, Inward(y) * insetY);
        }

        /*
         * Where the Cycle previous / next button sits: on the straight line from the HUD icon's centre
         * to the item it steps to (at (x, y) from the centre), halfway across the gap between the two
         * icons' edges.
         */
        public static (float x, float y) PromptPosition(float x, float y, float hudIconSize, float popupIconSize)
        {
            float distance = (float)Math.Sqrt(x * x + y * y);
            if (distance < 1e-4f)
            {
                return (0f, 0f);
            }
            float inner = hudIconSize / 2f, outer = distance - popupIconSize / 2f;
            float along = outer > inner ? (inner + outer) / 2f : distance / 2f;
            return (x / distance * along, y / distance * along);
        }

        private static float Inward(float anchor) => anchor < 0.5f ? 1f : anchor > 0.5f ? -1f : 0f;
    }
}
