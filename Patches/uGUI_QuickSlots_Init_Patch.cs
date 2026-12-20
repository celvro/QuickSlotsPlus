using HarmonyLib;
using QuickSlotsPlus.Utility;

namespace QuickSlotsPlus.Patches
{
    /*
     * Draws hotkey labels. 
     */
    [HarmonyPatch(typeof(uGUI_QuickSlots), nameof(uGUI_QuickSlots.Init))]
    internal static class uGUI_QuickSlots_Init_Patch
    {
        public static void Postfix(uGUI_QuickSlots __instance)
        {
            LabelUtil.DrawLabels(__instance);
            ItemWheel.Attach(__instance);
            ReservedSlots.Attach(__instance);
#if SELFTEST
            SelfTest.SelfTestCommands.ArmAutoStart(__instance);
#endif
        }
    }
}
