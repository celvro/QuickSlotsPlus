using System.Collections.Generic;
using System.Linq;

namespace QuickSlotsPlus.Core
{
    /// <summary>Nitrox's keybinds: GameInput.Button values from BaseId up (see GameInputSystem_Initialize_Patch).</summary>
    public static class NitroxButtons
    {
        public const int BaseId = 1000;

        /// <summary>The Nitrox buttons among all that the list is missing, in order.</summary>
        public static int[] Missing(IEnumerable<int> all, IEnumerable<int> list)
        {
            var present = new HashSet<int>(list);
            return all.Where(button => button >= BaseId && !present.Contains(button)).Distinct().ToArray();
        }
    }
}
