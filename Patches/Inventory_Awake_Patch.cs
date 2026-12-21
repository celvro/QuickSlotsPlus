using HarmonyLib;
using QuickSlotsPlus.Utility;

namespace QuickSlotsPlus.Patches
{
    [HarmonyPatch(typeof(Inventory), nameof(Inventory.Awake))]
    internal static class Inventory_Awake_Patch
    {
        // https://github.com/DanielLavrushin/SaubNauticaBZ_QuickSlotsMod/blob/fc02a3c73d76aad3aa03aa08eb1a18bb467d00ac/QuickSlots/Patches/Inventory_Awake_Patch.cs#L16
        public static void Postfix(Inventory __instance)
        {
            // The slider stops at 0-20, but config.json can be edited by hand. The slot names and the
            // extra hotkeys only go up to slot 20.
            int slotCount = UnityEngine.Mathf.Clamp(QuickSlotsPlus.Options.slotCount, 0, QuickSlots_SlotNames_Patch.SlotNames.Length);
            Player player = __instance.GetComponent<Player>();

            // The bar being replaced (the game's own, or ours from before an option changed) still listens to the
            // inventory, as its constructor subscribed it: every pickup would also bind on it, and its binds reach the
            // HUD, which throws for a slot past its own count. Unsubscribed, it is done with.
            QuickSlots old = __instance.quickSlots;
            if (old != null && old.container != null)
            {
                old.container.onAddItem -= old.OnAddItem;
                old.container.onRemoveItem -= old.OnRemoveItem;
            }

            __instance.quickSlots = new QuickSlots(__instance.gameObject, __instance.toolSocket, __instance.cameraSocket, __instance, player.rightHandSlot, slotCount);

            // Both games poll the extra slot hotkeys from here, because the BepInEx plugin component is
            // destroyed during the first scene load and anything updating on it stops running.
            if (__instance.gameObject.GetComponent<InputHandler>() == null)
            {
                __instance.gameObject.AddComponent<InputHandler>();
            }
        }
    }
}
