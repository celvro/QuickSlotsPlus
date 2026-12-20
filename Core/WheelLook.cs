using System;

namespace QuickSlotsPlus.Core
{
    /*
     * The sizes all three wheels share (quick select, the PDA's assign wheel and the overlay), so
     * Utility.WheelRing only applies them: how big the ring is for a number of slots, how far its
     * labels, backdrop and prompt reach, and where its dead zone ends.
     */
    public static class RingLayout
    {
        public const float IconSize = 72f;
        public const float HoveredSize = IconSize * 1.2f;
        /// <summary>The backdrop reaches this far past the hovered icons' labels.</summary>
        public const float BackdropPadding = 5f;
        /// <summary>The hotkey label sits this far below an icon's centre line.</summary>
        public const float LabelBelowIcon = 24f;
        /// <summary>Icons sit this many icon widths apart (plus the quarter Radius adds), so a full ring has room.</summary>
        public const float Spread = 1.45f;
        /// <summary>Inside this share of the radius nothing is hovered, for the mouse and the stick alike.</summary>
        public const float CentreDeadZone = 0.45f;
        public const float MinRadius = 150f;
        /// <summary>The PDA's ring is wider, so it sits clear of the middle of the item grid.</summary>
        public const float WideMinRadius = 230f;
        /// <summary>From the backdrop's edge to the middle of the prompt line under it.</summary>
        public const float PromptGap = 34f;
        /// <summary>Room left under the prompt: the helmet's frame covers the bottom of the screen.</summary>
        public const float BottomMargin = 145f;

        /// <summary>From the middle to the outer edge of the hovered icons' labels.</summary>
        public static float OuterEdge(float radius) => radius + HoveredSize / 2f + LabelBelowIcon;

        public static float BackdropRadius(float radius) => OuterEdge(radius) + BackdropPadding;

        /// <summary>The largest radius whose backdrop and prompt fit in halfHeight from the middle.</summary>
        public static float MaxRadius(float halfHeight) => halfHeight - (HoveredSize / 2f + LabelBelowIcon + BackdropPadding + PromptGap + BottomMargin);

        /*
         * The ring's radius for count slots: Spread apart, at least MinRadius (WideMinRadius in the
         * PDA), but never more than fits in halfHeight; and even then never so tight that hovered
         * icons, which are drawn bigger, touch their neighbours.
         */
        public static float FitRadius(int count, bool wide, float halfHeight)
        {
            float wanted = WheelGeometry.Radius(count, IconSize * Spread, wide ? WideMinRadius : MinRadius);
            // Neighbouring centres 2 r sin(pi / count) apart: one hovered icon, no gap to spare.
            float tightest = count > 1 ? HoveredSize / (2f * (float)Math.Sin(Math.PI / count)) : 0f;
            return Math.Max(tightest, Math.Min(wanted, MaxRadius(halfHeight)));
        }

        public static float DeadZone(float radius) => radius * CentreDeadZone;
    }

    /*
     * The glow in the hovered item's cone. It fills the sector from the dead zone's edge outwards as
     * far as the pointer is out along the sector's centre line, up to the backdrop's edge when the
     * pointer is as far out as it goes (the ring). It is brightest on the centre line and at its
     * front, and fades towards the cone's sides and its inner end.
     */
    public static class ConeGlow
    {
        /// <summary>A cone is never wider than this either side of its centre line, so a few items still get a cone, not half the disc.</summary>
        public const float MaxHalfWidth = 40f;
        /// <summary>The glow stops this far short of the backdrop's edge.</summary>
        public const float EdgeGap = 6f;
        // The front share of the lit length that glows brightest.
        private const float FrontShare = 0.25f;

        public static float HalfWidth(int count) => Math.Min(count > 0 ? 180f / count : 180f, MaxHalfWidth);

        /// <summary>How far out along the centre line (at angle, in degrees) the point (x, y) is; 0 behind the middle.</summary>
        public static float AlongCentre(float x, float y, float angle)
        {
            double radians = angle * Math.PI / 180.0;
            return Math.Max(0f, (float)(x * Math.Cos(radians) + y * Math.Sin(radians)));
        }

        /// <summary>How far out a stick pushed push (0-1) puts the pointer: its own dead zone at the ring's dead zone, all the way at the ring.</summary>
        public static float StickDistance(float push, float stickDeadZone, float radius)
        {
            float share = stickDeadZone < 1f ? Clamp01((push - stickDeadZone) / (1f - stickDeadZone)) : 1f;
            return RingLayout.DeadZone(radius) + share * (radius - RingLayout.DeadZone(radius));
        }

        /// <summary>Where the lit part ends for a pointer distance out: the dead zone's edge inside it, the backdrop's edge at the ring.</summary>
        public static float Reach(float distance, float radius, float backdropRadius)
        {
            float deadZone = RingLayout.DeadZone(radius);
            float outer = backdropRadius - EdgeGap;
            float share = radius > deadZone ? Clamp01((distance - deadZone) / (radius - deadZone)) : 1f;
            return deadZone + share * (outer - deadZone);
        }

        /*
         * How bright the glow is at a point of the cone: across from 0 (one side) through 0.5 (the
         * centre line) to 1 (the other side); along from 0 (the dead zone's edge) to 1 (the lit
         * part's front). 0 outside the cone. Its colour's alpha is multiplied by this.
         */
        public static float Alpha(float across, float along)
        {
            if (across < 0f || across > 1f || along < 0f || along > 1f)
            {
                return 0f;
            }
            float front = Clamp01((along - (1f - FrontShare)) / FrontShare);
            float radial = 0.3f + 0.45f * along + 0.45f * front;
            float fromCentre = Math.Abs(across - 0.5f) * 2f;
            float centre = 1f - 0.7f * fromCentre * fromCentre;
            // Only the last few percent of each side fade out: the cone is filled, with soft sides.
            float side = SmoothStep(Clamp01(Math.Min(across, 1f - across) * 12f));
            return Clamp01(radial * centre * side);
        }

        private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

        private static float SmoothStep(float t) => t * t * (3f - 2f * t);
    }
}
