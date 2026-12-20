using System.Collections.Generic;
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
         */
        public static int PickSlot(string techType, bool bindToEmptyDisabled, IReadOnlyDictionary<string, int> allowed, IReadOnlyList<bool> occupied)
        {
            bool listed = allowed.TryGetValue(techType, out int reservedSlot);
            if (bindToEmptyDisabled && !listed)
            {
                return -1;
            }

            if (listed && reservedSlot > 0 && reservedSlot <= occupied.Count)
            {
                return reservedSlot - 1;
            }

            return FirstEmpty(allowed, occupied);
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
