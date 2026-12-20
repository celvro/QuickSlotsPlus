using HarmonyLib;
using QuickSlotsPlus.Utility;

namespace QuickSlotsPlus.Patches
{
    /*
     * The bar's slot under the mouse, for the grey pin hint and the Pin button while the PDA inventory is
     * open. Both games leave these empty; a controller's selection is read from UISelection instead.
     */
    [HarmonyPatch(typeof(uGUI_QuickSlots))]
    internal static class uGUI_QuickSlots_Hover_Patch
    {
        [HarmonyPostfix]
        [HarmonyPatch(nameof(uGUI_QuickSlots.OnPointerEnter))]
        public static void Enter(uGUI_ItemIcon icon) => ReservedSlots.PointerIcon = icon;

        [HarmonyPostfix]
        [HarmonyPatch(nameof(uGUI_QuickSlots.OnPointerExit))]
        public static void Exit(uGUI_ItemIcon icon)
        {
            if (ReferenceEquals(ReservedSlots.PointerIcon, icon))
            {
                ReservedSlots.PointerIcon = null;
            }
        }
    }
}
