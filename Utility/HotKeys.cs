#if BELOWZERO
using UnityEngine;

namespace QuickSlotsPlus.Utility
{
    /*
     * Below Zero's extra slot hotkeys are the HotKey6..HotKey20 options in StandardConfig.
     *
     * InputHandler reads them every frame: a switch, not reflection, which boxed a KeyCode per slot
     * per frame.
     */
    internal static class HotKeys
    {
        public const int FirstSlot = 6;
        public const int LastSlot = 20;

        /// <summary>The configured key for a 1-based slot number from 6 to 20, or KeyCode.None.</summary>
        public static KeyCode Get(int slot)
        {
            StandardConfig o = QuickSlotsPlus.Options;
            switch (slot)
            {
                case 6: return o.HotKey6;
                case 7: return o.HotKey7;
                case 8: return o.HotKey8;
                case 9: return o.HotKey9;
                case 10: return o.HotKey10;
                case 11: return o.HotKey11;
                case 12: return o.HotKey12;
                case 13: return o.HotKey13;
                case 14: return o.HotKey14;
                case 15: return o.HotKey15;
                case 16: return o.HotKey16;
                case 17: return o.HotKey17;
                case 18: return o.HotKey18;
                case 19: return o.HotKey19;
                case 20: return o.HotKey20;
                default: return KeyCode.None;
            }
        }
    }
}
#endif
