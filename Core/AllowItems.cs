using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace QuickSlotsPlus.Core
{
    /*
     * allowItems.json: TechType name -> reserved slot number (1-based), or -1 for "first empty slot".
     * See README.md for the format. This class uses no Unity or game types, so the unit tests can run it.
     */
    public static class AllowItems
    {
        private static readonly Regex LineComment = new(@"^\s*//.*$", RegexOptions.Multiline | RegexOptions.Compiled);
        private static readonly Regex BlockComment = new(@"^\s*/\*(\s|\S)*?\*/\s*$", RegexOptions.Multiline | RegexOptions.Compiled);

        // Remove commented out techtypes before parsing json
        // https://stackoverflow.com/a/31681009
        public static string StripComments(string input)
        {
            input = LineComment.Replace(input, "");  // removes comments like this
            input = BlockComment.Replace(input, ""); /* comments like this */
            return input;
        }

        /// <summary>Parses the file's text. Throws JsonException when it is malformed; never returns null.</summary>
        public static Dictionary<string, int> Parse(string json)
        {
            return JsonConvert.DeserializeObject<Dictionary<string, int>>(StripComments(json)) ?? new Dictionary<string, int>();
        }
    }

    /*
     * Reserving slots without editing the file: the overlay's Pin button pins the hovered slot's item to
     * that slot, or unpins it, and the table is written back to allowItems.json. A slot holds one pinned
     * item; pinning another one there unpins the first, and pinning an item somewhere else moves it.
     * Entries of -1 ("first empty slot") are left alone.
     */
    public static class Reservations
    {
        private static readonly Regex Comment = new(@"^[ \t]*(//[^\n]*|/\*(\s|\S)*?\*/)[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.Compiled);

        /// <summary>The item reserved for slotNumber (1-based), or null.</summary>
        public static string ReservedFor(IReadOnlyDictionary<string, int> allowed, int slotNumber)
        {
            if (slotNumber < 1)
            {
                return null; // -1 is "first empty slot", not a slot
            }
            foreach (var pair in allowed)
            {
                if (pair.Value == slotNumber)
                {
                    return pair.Key;
                }
            }
            return null;
        }

        /// <summary>For each of count slots, the item reserved for it, or null.</summary>
        public static string[] PerSlot(IReadOnlyDictionary<string, int> allowed, int count)
        {
            var slots = new string[count < 0 ? 0 : count];
            foreach (var pair in allowed)
            {
                if (pair.Value >= 1 && pair.Value <= slots.Length && slots[pair.Value - 1] == null)
                {
                    slots[pair.Value - 1] = pair.Key;
                }
            }
            return slots;
        }

        /// <summary>Pins techType to slotNumber, or unpins it if it already is. Returns the new table.</summary>
        public static Dictionary<string, int> TogglePin(IReadOnlyDictionary<string, int> allowed, string techType, int slotNumber, out bool pinned)
        {
            pinned = !(allowed.TryGetValue(techType, out int at) && at == slotNumber);
            var result = new Dictionary<string, int>();
            foreach (var pair in allowed)
            {
                // The item itself is added again at the end when pinned; whatever held the slot is unpinned.
                if (pair.Key != techType && pair.Value != slotNumber)
                {
                    result[pair.Key] = pair.Value;
                }
            }
            if (pinned)
            {
                result[techType] = slotNumber;
            }
            return result;
        }

        /// <summary>
        /// The file's new text: table's entries, with the comments the old text had (notes and
        /// commented-out entries) kept at the top.
        /// </summary>
        public static string Write(string oldText, IReadOnlyDictionary<string, int> table)
        {
            var text = new StringBuilder("{\n");
            if (!string.IsNullOrEmpty(oldText))
            {
                foreach (Match comment in Comment.Matches(oldText))
                {
                    text.Append("    ").Append(comment.Groups[1].Value.Trim()).Append('\n');
                }
            }
            int written = 0;
            foreach (var pair in table)
            {
                text.Append("    ").Append(JsonConvert.ToString(pair.Key)).Append(": ").Append(pair.Value)
                    .Append(++written < table.Count ? ",\n" : "\n");
            }
            return text.Append("}\n").ToString();
        }

        /// <summary>A reserved slot shows its item faint and grey while it is empty and none is carried.</summary>
        public static bool ShowFaint(string reserved, bool slotEmpty, int carried) => ShowFaint(reserved != null, slotEmpty, carried);

        public static bool ShowFaint(bool reserved, bool slotEmpty, int carried) => reserved && slotEmpty && carried <= 0;
    }

    public static class SlotPicker
    {
        /*
         * Which quick slot (0-based) a newly picked up item goes to, or -1 to leave it off the bar.
         * Mirrors what the game's QuickSlots.BindToEmpty does, plus the disableBindToEmpty option and
         * allowItems.json:
         *
         * - With bind-to-empty disabled, only items listed in allowItems.json are bound.
         * - A listed item with a slot number inside the bar goes to that slot, even if it is occupied.
         * - Anything else goes to the first empty slot that is not reserved by allowItems.json.
         * - mustBind (Subnautica's intro, where the fire extinguisher has to come out to go on) ignores both
         *   the option and the reservations: the item goes to the first empty slot, reserved or not.
         */
        public static int PickSlot(string techType, bool bindToEmptyDisabled, IReadOnlyDictionary<string, int> allowed, IReadOnlyList<bool> occupied, bool mustBind = false)
        {
            bool listed = allowed.TryGetValue(techType, out int reservedSlot);
            if (listed && reservedSlot > 0 && reservedSlot <= occupied.Count)
            {
                return reservedSlot - 1;
            }
            if (bindToEmptyDisabled && !listed && !mustBind)
            {
                return -1;
            }

            int slot = FirstEmpty(allowed, occupied);
            if (slot < 0 && mustBind)
            {
                for (int i = 0; i < occupied.Count; i++)
                {
                    if (!occupied[i])
                    {
                        return i;
                    }
                }
            }
            return slot;
        }

        public static int FirstEmpty(IReadOnlyDictionary<string, int> allowed, IReadOnlyList<bool> occupied)
        {
            for (int i = 0; i < occupied.Count; i++)
            {
                if (!occupied[i] && !IsReserved(allowed, i + 1))
                {
                    return i;
                }
            }
            return -1;
        }

        private static bool IsReserved(IReadOnlyDictionary<string, int> allowed, int slotNumber)
        {
            foreach (int reserved in allowed.Values)
            {
                if (reserved == slotNumber)
                {
                    return true;
                }
            }
            return false;
        }
    }

    public static class Bindings
    {
        /// <summary>Copies as much of the old binding array as fits into a new one of newCount slots.</summary>
        public static T[] Resize<T>(T[] old, int newCount) where T : class
        {
            var resized = new T[newCount < 0 ? 0 : newCount];
            if (old != null)
            {
                for (int i = 0; i < old.Length && i < resized.Length; i++)
                {
                    resized[i] = old[i];
                }
            }
            return resized;
        }
    }
}
