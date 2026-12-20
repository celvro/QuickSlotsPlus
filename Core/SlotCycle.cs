using System;
using System.Collections.Generic;

namespace QuickSlotsPlus.Core
{
    /*
     * The game-independent part of the item wheel mode, split by topic: which slots take part and
     * stepping between them (here), the wheel's geometry, the HUD layout, the popup's timings, the
     * sticks, the overlay and the options' enums. These files use no Unity or game types, so the unit
     * tests can run them.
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
}
