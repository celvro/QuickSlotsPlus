using HarmonyLib;
using QuickSlotsPlus.Utility;

namespace QuickSlotsPlus.Patches
{
    /*
     * Item wheel mode (Utility/ItemWheel.cs): Cycle next / Cycle previous step through the filled slots
     * with a popup instead of the game's own stepping, which stops at "nothing equipped" at the end of
     * the bar. In classic mode and for a vehicle's bar the game's own code runs.
     */
    [HarmonyPatch(typeof(QuickSlots), nameof(QuickSlots.SlotNext))]
    public static class QuickSlots_SlotNext_Patch
    {
        public static bool Prefix(QuickSlots __instance)
        {
            return !Allowed(__instance) || !ItemWheel.InterceptCycle(__instance, 1);
        }

        // The same checks the game's SlotNext / SlotPrevious start with.
        internal static bool Allowed(QuickSlots slots)
        {
            return AvatarInputHandler.main != null && AvatarInputHandler.main.IsEnabled()
                && Player.main != null && Player.main.GetMode() == Player.Mode.Normal
                && !slots.ignoreHotkeyInput && !slots.ignoreScrollInput;
        }
    }

    [HarmonyPatch(typeof(QuickSlots), nameof(QuickSlots.SlotPrevious))]
    public static class QuickSlots_SlotPrevious_Patch
    {
        public static bool Prefix(QuickSlots __instance)
        {
            return !QuickSlots_SlotNext_Patch.Allowed(__instance) || !ItemWheel.InterceptCycle(__instance, -1);
        }
    }

    // The overlay and the PDA are never open together: opening the PDA closes the overlay first.
    [HarmonyPatch(typeof(PDA), nameof(PDA.Open))]
    public static class PDA_Open_Patch
    {
        public static void Prefix()
        {
            ItemWheel wheel = ItemWheel.Instance;
            if (wheel == null)
            {
                return;
            }
            wheel.CloseWheel(false);
            if (wheel.Overlay != null && wheel.Overlay.IsOpen)
            {
                wheel.Overlay.Close();
            }
        }
    }

    // Esc while the wheel or the overlay is open closes that, and does not open the pause menu as well.
    [HarmonyPatch(typeof(IngameMenu), nameof(IngameMenu.Open))]
    public static class IngameMenu_Open_Patch
    {
        public static bool Prefix()
        {
            ItemWheel wheel = ItemWheel.Instance;
            if (wheel == null)
            {
                return true;
            }
            if (wheel.WheelOpen)
            {
                wheel.CloseWheel(false);
                return false;
            }
            if (wheel.Overlay != null && wheel.Overlay.IsOpen)
            {
                wheel.Overlay.Close();
                return false;
            }
            return true;
        }
    }
}
