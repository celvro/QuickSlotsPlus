#if BELOWZERO
using System.Reflection;
using UnityEngine;

namespace QuickSlotsPlus.Utility
{
    /*
     * Below Zero's extra slot hotkeys are the HotKey6..HotKey20 options in StandardConfig.
     *
     * InputHandler reads them every frame, so look the fields up once instead of calling
     * Type.GetField 15 times a frame.
     */
    internal static class HotKeys
    {
        public const int FirstSlot = 6;
        public const int LastSlot = 20;

        private static readonly FieldInfo[] fields = LookUpFields();

        private static FieldInfo[] LookUpFields()
        {
            var result = new FieldInfo[LastSlot + 1];
            for (int slot = FirstSlot; slot <= LastSlot; slot++)
            {
                result[slot] = typeof(StandardConfig).GetField("HotKey" + slot);
            }
            return result;
        }

        /// <summary>The configured key for a 1-based slot number from 6 to 20, or KeyCode.None.</summary>
        public static KeyCode Get(int slot)
        {
            if (slot < FirstSlot || slot > LastSlot || fields[slot] == null)
            {
                return KeyCode.None;
            }
            return (KeyCode)fields[slot].GetValue(QuickSlotsPlus.Options);
        }
    }
}
#endif
