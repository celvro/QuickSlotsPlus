using System;

namespace QuickSlotsPlus.Core
{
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

        /*
         * The slot a d-pad left or right press steps to: the next one clockwise (direction > 0) or the
         * previous, wrapping round. With no selection, right starts at the first and left at the last.
         */
        public static int Step(int index, int direction, int count)
        {
            if (count <= 0)
            {
                return -1;
            }
            if (index < 0 || index >= count)
            {
                return direction > 0 ? 0 : count - 1;
            }
            return ((index + Math.Sign(direction)) % count + count) % count;
        }
    }

    public static class OverlayRules
    {
        public static bool ShouldPause(OverlayPause setting, bool pdaPauses)
        {
            return setting == OverlayPause.Always || (setting == OverlayPause.SameAsPda && pdaPauses);
        }
    }

    /*
     * The overlay's item picker: up to Max items in rows of Columns, a Step apart, each row centred,
     * the grid centred on (0, yOffset) with the first row at the top.
     */
    public static class PickerGrid
    {
        public const int Columns = 8;
        public const int Max = 32;
        public const float Step = 96f;

        public static int Rows(int count) => count <= 0 ? 0 : (count + Columns - 1) / Columns;

        /// <summary>Where item index sits, out of count.</summary>
        public static (float x, float y) Position(int index, int count, float yOffset)
        {
            int columns = Math.Min(Columns, count), rows = Rows(count);
            int column = index % Columns, row = index / Columns;
            int inRow = Math.Min(columns, count - row * Columns);
            return ((column - (inRow - 1) / 2f) * Step, ((rows - 1) / 2f - row) * Step + yOffset);
        }

        /// <summary>The item whose square (a step across) holds the point, or -1.</summary>
        public static int ItemAt(float x, float y, int count, float yOffset)
        {
            for (int i = 0; i < count; i++)
            {
                var (ix, iy) = Position(i, count, yOffset);
                if (Math.Abs(x - ix) <= Step / 2f && Math.Abs(y - iy) <= Step / 2f)
                {
                    return i;
                }
            }
            return -1;
        }

        /*
         * The item a d-pad, arrow or stick step moves to: left and right go along the items in order,
         * wrapping from the last to the first and back; up and down go a row, staying put on the top row.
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
            if (dx != 0)
            {
                return ((index + Math.Sign(dx)) % count + count) % count;
            }
            int next = index + dy * Columns;
            return next < 0 ? index : Math.Min(next, count - 1); // down into a short last row: its last item
        }
    }
}
