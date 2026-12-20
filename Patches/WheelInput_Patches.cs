using HarmonyLib;
using QuickSlotsPlus.Utility;

namespace QuickSlotsPlus.Patches
{
    /*
     * The PDA inventory ignores clicks and drags while the assign wheel is open and until the button
     * that closed it is let go of (ItemWheel.BlocksInventoryClicks): the wheel sits over the inventory.
     */
    [HarmonyPatch(typeof(uGUI_ItemsContainer))]
    internal static class uGUI_ItemsContainer_Click_Patch
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(uGUI_ItemsContainer.OnPointerClick))]
        public static bool Click(ref bool __result) => Pass(ref __result);

        [HarmonyPrefix]
        [HarmonyPatch(nameof(uGUI_ItemsContainer.OnBeginDrag))]
        public static bool BeginDrag(ref bool __result) => Pass(ref __result);

        private static bool Pass(ref bool __result)
        {
            if (!ItemWheel.BlocksInventoryClicks)
            {
                return true;
            }
            __result = true; // handled: nothing else takes the click
            return false;
        }
    }

    /*
     * A slot's hotkey (1-5 from the game, 6-20 from InputHandler) with the item wheel open uses that
     * slot and closes the wheel (ItemWheel.UseSlot), instead of the game binding whatever the cursor is
     * over in the PDA, or doing nothing on foot.
     */
    [HarmonyPatch(typeof(QuickSlots), nameof(QuickSlots.SlotKeyDown))]
    internal static class QuickSlots_SlotKeyDown_Patch
    {
        public static bool Prefix(QuickSlots __instance, int slotID)
        {
            ItemWheel wheel = ItemWheel.Instance;
            if (wheel == null || !wheel.WheelOpen || Inventory.main == null || !ReferenceEquals(__instance, Inventory.main.quickSlots))
            {
                return true;
            }
            return !wheel.UseSlot(slotID);
        }
    }
}
