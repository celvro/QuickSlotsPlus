using System;

namespace QuickSlotsPlus.Core
{
    /*
     * Angles are in degrees, counter-clockwise from the positive x axis (0 = right, 90 = up), and
     * y points up, like Unity's UI coordinates. These files use no Unity or game types, so the unit
     * tests can run them.
     */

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
}
