using System;
using System.Collections.Generic;

namespace QuickSlotsPlus.Core
{
    /*
     * The game-independent part of the item wheel mode: which slots take part, stepping to the
     * previous/next item, where things sit on the wheel and on the HUD popup, and the timings.
     * This file uses no Unity or game types, so the unit tests can run it.
     *
     * Angles are in degrees, counter-clockwise from the positive x axis (0 = right, 90 = up), and
     * y points up, like Unity's UI coordinates.
     */

    /// <summary>Which bound quick slots the wheel, the HUD popup and previous/next use.</summary>
    public static class SlotCycle
    {
        /// <summary>The 0-based slots that hold something the player can equip, in slot order.</summary>
        public static List<int> Filled(IReadOnlyList<bool> selectable)
        {
            var result = new List<int>();
            for (int i = 0; i < selectable.Count; i++)
            {
                if (selectable[i])
                {
                    result.Add(i);
                }
            }
            return result;
        }

        /*
         * The slot previous/next moves to: the nearest filled slot in that direction, wrapping around
         * the end of the bar and skipping empty slots. With nothing equipped (active -1), next starts
         * at the first filled slot and previous at the last. Returns -1 when no slot is filled, and the
         * active slot itself when it is the only one.
         */
        public static int Step(int active, IReadOnlyList<bool> selectable, int direction)
        {
            int count = selectable.Count;
            if (count == 0 || direction == 0)
            {
                return direction == 0 && active >= 0 && active < count && selectable[active] ? active : -1;
            }

            int step = direction > 0 ? 1 : -1;
            int slot = active >= 0 && active < count ? active : (step > 0 ? -1 : count);
            for (int i = 0; i < count; i++)
            {
                slot = ((slot + step) % count + count) % count;
                if (selectable[slot])
                {
                    return slot;
                }
            }
            return -1;
        }

        /*
         * The slot previous/next brings back when nothing is equipped, whichever the direction: the
         * slot of the item last equipped (lastSlot, -1 if it is no longer on the bar), or else the
         * first filled slot. -1 when no slot is filled.
         */
        public static int Resume(int lastSlot, IReadOnlyList<bool> selectable)
        {
            if (lastSlot >= 0 && lastSlot < selectable.Count && selectable[lastSlot])
            {
                return lastSlot;
            }
            for (int i = 0; i < selectable.Count; i++)
            {
                if (selectable[i])
                {
                    return i;
                }
            }
            return -1;
        }

        /*
         * The slots the HUD popup shows around the equipped one, in arc order: perSide previous items,
         * then the centre, then perSide next items. The centre is the equipped slot, or the slot
         * next would pick when nothing is equipped. A slot appears only once, so with few items the
         * list is shorter than 2 * perSide + 1 and the sides are as even as they can be.
         */
        public static List<int> Neighbours(int active, IReadOnlyList<bool> selectable, int perSide)
        {
            var result = new List<int>();
            List<int> filled = Filled(selectable);
            if (filled.Count == 0)
            {
                return result;
            }

            int centre = active >= 0 && active < selectable.Count && selectable[active] ? active : Step(active, selectable, 1);
            int centreIndex = filled.IndexOf(centre);
            int others = Math.Min(filled.Count - 1, 2 * Math.Max(0, perSide));
            int after = (others + 1) / 2;
            int before = others - after;

            for (int i = before; i >= 1; i--)
            {
                result.Add(filled[((centreIndex - i) % filled.Count + filled.Count) % filled.Count]);
            }
            result.Add(centre);
            for (int i = 1; i <= after; i++)
            {
                result.Add(filled[(centreIndex + i) % filled.Count]);
            }
            return result;
        }
    }

    /// <summary>Where the wheel's items sit and which one the pointer is on.</summary>
    public static class WheelGeometry
    {
        /*
         * How many sectors to turn every item clockwise: 0 in play. The self-test's HeroShot sets it to
         * one half, so an even number of items sits evenly either side of the middle, with none on the
         * line where its two pictures are joined.
         */
        internal static float TurnSectors = 0f; // set only by the HeroShot self-test

        /// <summary>The angle of item index of count: the first at the top, the rest clockwise.</summary>
        public static float AngleOf(int index, int count)
        {
            if (count <= 0)
            {
                return 90f;
            }
            return Normalize(90f - (index + TurnSectors) * 360f / count);
        }

        /// <summary>The angles of the two edges of item index's sector, as AngleOf gives angles.</summary>
        public static (float first, float second) SectorEdges(int index, int count)
        {
            float centre = AngleOf(index, count), half = count > 0 ? 180f / count : 180f;
            return (Normalize(centre - half), Normalize(centre + half));
        }

        public static (float x, float y) Position(int index, int count, float radius)
        {
            double radians = AngleOf(index, count) * Math.PI / 180.0;
            return ((float)(Math.Cos(radians) * radius), (float)(Math.Sin(radians) * radius));
        }

        /*
         * The item whose sector the pointer (x, y), relative to the wheel's centre, is in, or -1 while it
         * is inside the dead zone or there are no items. Each item owns the 360 / count degrees centred
         * on it.
         */
        public static int IndexAt(float x, float y, int count, float deadZone)
        {
            if (count <= 0 || x * x + y * y <= deadZone * deadZone)
            {
                return -1;
            }
            float angle = (float)(Math.Atan2(y, x) * 180.0 / Math.PI);
            // Clockwise distance from the top, shifted by half a sector so each item sits mid-sector.
            float sector = 360f / count;
            float fromTop = Normalize(90f - angle + sector / 2f - TurnSectors * sector);
            int index = (int)(fromTop / sector);
            return Math.Min(index, count - 1);
        }

        /*
         * IndexAt with some stickiness: while current is hovered it stays hovered until the pointer is
         * Hysteresis degrees past its sector's edge (at most a quarter of a sector), so a pointer resting
         * on an edge does not flicker between two items.
         */
        public const float Hysteresis = 8f;

        public static int StickyIndexAt(float x, float y, int count, float deadZone, int current)
        {
            int index = IndexAt(x, y, count, deadZone);
            if (index < 0 || current < 0 || current >= count || index == current)
            {
                return index;
            }
            float angle = (float)(Math.Atan2(y, x) * 180.0 / Math.PI);
            float fromCentre = Math.Abs(Normalize(angle - AngleOf(current, count) + 180f) - 180f);
            float sector = 360f / count;
            return fromCentre <= sector / 2f + Math.Min(Hysteresis, sector / 4f) ? current : index;
        }

        /// <summary>A radius that keeps count icons of iconSize from overlapping, but never below minRadius.</summary>
        public static float Radius(int count, float iconSize, float minRadius)
        {
            if (count <= 1)
            {
                return minRadius;
            }
            // Neighbouring centres are 2 r sin(pi / count) apart; leave a quarter of an icon between them.
            float needed = (float)(iconSize * 1.25 / (2 * Math.Sin(Math.PI / count)));
            return Math.Max(minRadius, needed);
        }

        /// <summary>Moves a virtual pointer by a mouse delta and keeps it inside radius.</summary>
        public static (float x, float y) MovePointer(float x, float y, float dx, float dy, float radius)
        {
            x += dx;
            y += dy;
            float length = (float)Math.Sqrt(x * x + y * y);
            if (length > radius && length > 0f)
            {
                x = x / length * radius;
                y = y / length * radius;
            }
            return (x, y);
        }

        public static float Normalize(float degrees)
        {
            degrees %= 360f;
            return degrees < 0f ? degrees + 360f : degrees;
        }
    }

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

    /// <summary>The HUD popup: fully shown for hold seconds, then fading out over fade seconds.</summary>
    /*
     * The short slide of the popup when previous / next steps: each item starts one spot along the arc
     * (where it stood before the step) and eases into its new spot, so the arc visibly turns the way
     * the step went. A slot picked with its own hotkey jumps instead.
     */
    public static class PopupSwipe
    {
        public const float Seconds = 0.09f;

        /// <summary>0 at the start of the slide, 1 when it is done; eased out so it settles softly.</summary>
        public static float Progress(float elapsed, float seconds = Seconds)
        {
            if (seconds <= 0f || elapsed >= seconds)
            {
                return 1f;
            }
            if (elapsed <= 0f)
            {
                return 0f;
            }
            float t = elapsed / seconds;
            return 1f - (1f - t) * (1f - t);
        }

        /// <summary>The arc spot an item starts its slide from, after a step in direction (+1 next, -1 previous).</summary>
        public static int FromIndex(int index, int direction) => index + Math.Sign(direction);
    }

    public static class PopupFade
    {
        public static float Alpha(float elapsed, float hold, float fade)
        {
            if (elapsed < 0f)
            {
                return 0f;
            }
            if (elapsed <= hold)
            {
                return 1f;
            }
            if (fade <= 0f)
            {
                return 0f;
            }
            float alpha = 1f - (elapsed - hold) / fade;
            return alpha < 0f ? 0f : alpha;
        }
    }

    /// <summary>What is behind the wheels: a near-black disc, or the screen behind them blurred.</summary>
    public enum WheelBackdrop
    {
        Dark,
        Blur,
    }

    /// <summary>How the item wheel picks the hovered item.</summary>
    public enum WheelSelectMode
    {
        /// <summary>Letting go of the wheel button equips the hovered item.</summary>
        QuickRelease,
        /// <summary>The wheel stays open until Submit / a click equips, or Cancel / the wheel button closes it.</summary>
        Confirm,
    }

    public enum WheelRelease
    {
        /// <summary>A quick tap that never aimed: close and step to the next / previous item instead.</summary>
        Step,
        /// <summary>Close and equip the hovered item.</summary>
        Apply,
        /// <summary>Leave it open for a confirm or cancel press.</summary>
        StayOpen,
    }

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

    /// <summary>The full overlay's ring of every quick slot, and moving around it with a controller.</summary>
    public static class OverlayRing
    {
        /*
         * The slot a controller press moves to: the nearest one in the pressed direction (dx > 0 is
         * right, dy > 0 is down). Along the ring that is the neighbour; across it, the slot opposite.
         * Distance counts more the further a slot is off the pressed direction, and slots more than
         * about 70 degrees off never count. -1 (no selection yet) starts at index 0; with nothing in
         * that direction the selection stays.
         */
        public static int Move(int index, int dx, int dy, int count)
        {
            if (count <= 0)
            {
                return -1;
            }
            if (index < 0 || index >= count)
            {
                return 0;
            }
            float px = Math.Sign(dx), py = -Math.Sign(dy);
            float length = (float)Math.Sqrt(px * px + py * py);
            if (length == 0f)
            {
                return index;
            }
            px /= length;
            py /= length;

            var (fromX, fromY) = WheelGeometry.Position(index, count, 1f);
            int best = index;
            float bestScore = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (i == index)
                {
                    continue;
                }
                var (x, y) = WheelGeometry.Position(i, count, 1f);
                float vx = x - fromX, vy = y - fromY;
                float distance = (float)Math.Sqrt(vx * vx + vy * vy);
                if (distance < 1e-4f)
                {
                    continue;
                }
                float cos = (vx * px + vy * py) / distance;
                if (cos < 0.34f)
                {
                    continue;
                }
                float score = distance * (2f - cos) * (2f - cos);
                if (score < bestScore - 1e-4f)
                {
                    bestScore = score;
                    best = i;
                }
            }
            return best;
        }
    }

    public enum OverlayPause
    {
        /// <summary>Pause exactly when the game's own "Pause while PDA is open" setting would.</summary>
        SameAsPda,
        Always,
        Never,
    }

    public enum QuickbarStyle
    {
        Classic,
        ItemWheel,
    }

    public static class OverlayRules
    {
        public static bool ShouldPause(OverlayPause setting, bool pdaPauses)
        {
            return setting == OverlayPause.Always || (setting == OverlayPause.SameAsPda && pdaPauses);
        }
    }
}
