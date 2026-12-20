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
        public const float CentreDeadZone = 0.3f;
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
     * The glow in the hovered item's cone. The cone always reaches from the dead zone's edge to the
     * backdrop's edge; the light comes from one spot in it, the emitter: the cone's closest point to
     * the pointer, its distance scaled so the dead zone's edge is the cone's inner end and the ring
     * its outer end. It is brightest there and fades out within Falloff of the cone's length, so it
     * lights only the part of the cone round the pointer. The cone's sides and ends are soft.
     *
     * Inside the dead zone the same light shows in a disc the dead zone's size instead, from where the
     * pointer is in it: centred, it sits in the middle.
     */
    public static class ConeGlow
    {
        /// <summary>A cone is never wider than this either side of its centre line, so a few items still get a cone, not half the disc.</summary>
        public const float MaxHalfWidth = 40f;
        /// <summary>The cone stops this far short of the backdrop's edge.</summary>
        public const float EdgeGap = 6f;
        /// <summary>How far the light reaches, as a share of the cone's length: there it is gone. The centre disc's light reaches as far.</summary>
        public const float Falloff = 0.55f;
        /// <summary>The cone's sides and ends fade over this many px, the same however wide it is there.</summary>
        public const float SoftEdge = 5f;

        public static float HalfWidth(int count) => Math.Min(count > 0 ? 180f / count : 180f, MaxHalfWidth);

        /// <summary>How much small stick pushes are eased: the push past the dead zone is raised to this power.</summary>
        public const float StickCurve = 1.7f;

        /*
         * How far out a stick pushed push (0-1) puts the glow: its own dead zone at the ring's dead
         * zone, all the way at the ring. Eased (StickCurve), so a small push moves it a little, not a lot.
         */
        public static float StickDistance(float push, float stickDeadZone, float radius)
        {
            float share = stickDeadZone < 1f ? Clamp01((push - stickDeadZone) / (1f - stickDeadZone)) : 1f;
            share = (float)Math.Pow(share, StickCurve);
            return RingLayout.DeadZone(radius) + share * (radius - RingLayout.DeadZone(radius));
        }

        /// <summary>The cone's outer end, at the backdrop's edge.</summary>
        public static float OuterEnd(float backdropRadius) => backdropRadius - EdgeGap;

        /// <summary>Where the emitter sits for a pointer distance out: the dead zone's edge inside it, the cone's outer end at the ring.</summary>
        public static float Reach(float distance, float radius, float backdropRadius)
        {
            float deadZone = RingLayout.DeadZone(radius);
            float outer = OuterEnd(backdropRadius);
            float share = radius > deadZone ? Clamp01((distance - deadZone) / (radius - deadZone)) : 1f;
            return deadZone + share * (outer - deadZone);
        }

        /// <summary>The emitter's angle for a pointer at pointerAngle: held inside the cone round centre (degrees).</summary>
        public static float EmitterAngle(float pointerAngle, float centre, float halfWidth)
        {
            float delta = DeltaAngle(centre, pointerAngle);
            return centre + Math.Max(-halfWidth, Math.Min(halfWidth, delta));
        }

        /// <summary>How the cone fades at its edges: fromSide and fromEnd px in from its nearest side and end; 0 outside.</summary>
        public static float Mask(float fromSide, float fromEnd)
        {
            if (fromSide < 0f || fromEnd < 0f)
            {
                return 0f;
            }
            // A few px of fade only, so a corner can be lit as brightly as the middle.
            return SmoothStep(Clamp01(fromSide / SoftEdge)) * SmoothStep(Clamp01(fromEnd / SoftEdge));
        }

        /// <summary>The light at fromEmitter px from the emitter, in a cone length px long: 1 there, gone at Falloff of the length.</summary>
        public static float Light(float fromEmitter, float length)
        {
            float r = Clamp01(fromEmitter / Math.Max(1f, length * Falloff));
            float left = 1f - r * r;
            return left * left;
        }

        /// <summary>Where the light sits in the centre disc for a pointer at (x, y): there, kept a little inside the disc's edge.</summary>
        public static (float x, float y) CentreEmitter(float x, float y, float deadZone)
        {
            float most = Math.Max(0f, deadZone - 2f * SoftEdge);
            float length = (float)Math.Sqrt(x * x + y * y);
            return length <= most || length <= 0f ? (x, y) : (x * most / length, y * most / length);
        }

        /// <summary>The glow at a point of the cone: its mask times the light from the emitter.</summary>
        public static float Alpha(float fromSide, float fromEnd, float fromEmitter, float length) => Mask(fromSide, fromEnd) * Light(fromEmitter, length);

        /// <summary>How far in from the cone's nearer side a point offAngle degrees off its centre line, distance out, is (px).</summary>
        public static float FromSide(float offAngle, float halfWidth, float distance) => distance * (halfWidth - Math.Abs(offAngle)) * (float)(Math.PI / 180.0);

        private static float DeltaAngle(float from, float to)
        {
            float delta = (to - from) % 360f;
            if (delta > 180f)
            {
                delta -= 360f;
            }
            else if (delta < -180f)
            {
                delta += 360f;
            }
            return delta;
        }

        private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

        private static float SmoothStep(float t) => t * t * (3f - 2f * t);
    }

    /*
     * Smooths how far out the stick puts the glow: it follows the stick out quickly and back slowly,
     * so the stick springing back to the middle as it is let go barely pulls it in, and once let go
     * (no more Follow calls) it stays where it was.
     */
    public sealed class StickGlow
    {
        /// <summary>Time constants (s): how quickly the glow follows the stick out, and back in.</summary>
        public const float OutSeconds = 0.08f;
        public const float InSeconds = 0.4f;

        public float Distance { get; private set; }

        public void Reset(float distance) => Distance = distance;

        /// <summary>Moves Distance towards target over dt seconds; returns it.</summary>
        public float Follow(float target, float dt)
        {
            float seconds = target > Distance ? OutSeconds : InSeconds;
            Distance += (target - Distance) * (1f - (float)Math.Exp(-Math.Max(0f, dt) / seconds));
            return Distance;
        }
    }

    /*
     * A slow ripple through the glow, like the light shafts through the water: two waves of light
     * rolling in towards the middle, each bent a little by the angle so the bands wobble and cross.
     * It only dims the glow (to 1 - Depth at most), never brightens it.
     */
    public static class GlowRipple
    {
        /// <summary>How much the ripple dims the glow at its darkest.</summary>
        public const float Depth = 0.35f;
        /// <summary>Px from one band to the next.</summary>
        public const float Wavelength = 70f;
        /// <summary>Bands per second rolling past a point.</summary>
        public const float Speed = 0.35f;

        /// <summary>How fast the bands move in towards the middle, px per second.</summary>
        public static float InwardSpeed => Wavelength * Speed;

        /// <summary>One wave at distance px out, time s, bent by wobble radians: its bands move in at InwardSpeed.</summary>
        public static float Wave(float distance, float time, float wobble, float wavelength, float speed)
            => (float)Math.Sin(2.0 * Math.PI * (distance / wavelength + speed * time) + wobble);

        /// <summary>What the ripple multiplies the glow by at (x, y) px from the middle, time s: 1 - Depth to 1.</summary>
        public static float At(float x, float y, float time)
        {
            var (first, second) = Wobbles((float)Math.Atan2(y, x), time);
            return At((float)Math.Sqrt(x * x + y * y), time, first, second);
        }

        /// <summary>How much each wave is bent at angle (radians), time s. The same along a whole line out from the middle, so worked out once per line.</summary>
        public static (float first, float second) Wobbles(float angle, float time)
            => (1.5f * (float)Math.Sin(3f * angle + 0.7f * time), -1.2f * (float)Math.Sin(5f * angle - 0.5f * time));

        /// <summary>The ripple distance px out on a line with those wobbles.</summary>
        public static float At(float distance, float time, float firstWobble, float secondWobble)
        {
            float first = Wave(distance, time, firstWobble, Wavelength, Speed);
            float second = Wave(distance, time, secondWobble, Wavelength * 1.6f, Speed * 1.3f);
            float light = 0.5f + 0.25f * (first + second);
            return 1f - Depth * (1f - light);
        }
    }
}
