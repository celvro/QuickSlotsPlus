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
    internal static class QuickSlots_SlotNext_Patch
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
    internal static class QuickSlots_SlotPrevious_Patch
    {
        public static bool Prefix(QuickSlots __instance)
        {
            return !QuickSlots_SlotNext_Patch.Allowed(__instance) || !ItemWheel.InterceptCycle(__instance, -1);
        }
    }

    /*
     * In item wheel mode the PDA has no quickbar to assign on: the game's Assign (a controller's
     * triangle / Y on an item) opens the wheel with every slot instead, and the slot picked gets the item.
     */
    [HarmonyPatch(typeof(QuickSlots), nameof(QuickSlots.BeginAssign))]
    internal static class QuickSlots_BeginAssign_Patch
    {
        public static bool Prefix(QuickSlots __instance, InventoryItem item)
        {
            ItemWheel wheel = ItemWheel.Instance;
            if (!ItemWheel.Enabled || wheel == null || item == null || Inventory.main == null || !ReferenceEquals(__instance, Inventory.main.quickSlots))
            {
                return true;
            }
            // Where the wheel can't open (a vehicle's bar in the PDA), the game's own assign runs.
            return !wheel.OpenAssignWheel(item, true);
        }
    }

    // No item tooltip over the PDA's assign wheel: it would cover the wheel's slots.
    [HarmonyPatch(typeof(uGUI_Tooltip), nameof(uGUI_Tooltip.Set))]
    internal static class uGUI_Tooltip_Set_Patch
    {
        public static bool Prefix()
        {
            ItemWheel wheel = ItemWheel.Instance;
            if (wheel == null || !wheel.Assigning)
            {
                return true;
            }
            uGUI_Tooltip.Clear();
            return false;
        }
    }

    /*
     * While the PDA's assign wheel is open, the controller points the wheel only: the PDA must not
     * also move its own selection with the stick or D-pad, or act on its buttons.
     */
    [HarmonyPatch(typeof(GamepadInputModule), nameof(GamepadInputModule.ProcessInput))]
    internal static class GamepadInputModule_ProcessInput_Patch
    {
        public static bool Prefix()
        {
            ItemWheel wheel = ItemWheel.Instance;
            return wheel == null || !wheel.Assigning;
        }
    }

    /*
     * The PDA tooltip's "1-5 - bind quick slot": in item wheel mode it names the wheel button, which
     * opens the wheel over the item to pick its slot. The number keys still bind as before.
     */
    [HarmonyPatch(typeof(TooltipFactory), nameof(TooltipFactory.ItemActions))]
    internal static class TooltipFactory_ItemActions_Patch
    {
        private static string original;

        public static void Prefix()
        {
            original = TooltipFactory.stringKeyRange15; // the game's, in the current language
            string wheelKey = ItemWheel.Enabled && !WheelInput.Gamepad ? WheelInput.WheelButtonText() : null;
            TooltipFactory.stringKeyRange15 = string.IsNullOrEmpty(wheelKey) ? original : wheelKey;
        }

        // A finalizer, so the game's text comes back even if ItemActions throws.
        public static void Finalizer()
        {
            if (original != null)
            {
                TooltipFactory.stringKeyRange15 = original;
                original = null;
            }
        }
    }

    // The overlay and the PDA are never open together: opening the PDA closes the overlay first.
    [HarmonyPatch(typeof(PDA), nameof(PDA.Open))]
    internal static class PDA_Open_Patch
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
    internal static class IngameMenu_Open_Patch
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

    /*
     * While the wheel or the overlay is open, the player doesn't walk or swim (the stick aiming it is
     * the move stick too). After the wheel closes with a stick still held out, that stick does not
     * walk the player or turn the camera until it is let go or turned away (StickLatch).
     */
    [HarmonyPatch(typeof(GameInput), nameof(GameInput.GetMoveDirection))]
    internal static class GameInput_GetMoveDirection_Patch
    {
#if SELFTEST
        // What the game reads as the move input, as if a stick were held (both games: no real pad).
        internal static UnityEngine.Vector3? MoveForTest = null;
#endif

        public static void Postfix(ref UnityEngine.Vector3 __result)
        {
#if SELFTEST
            if (MoveForTest.HasValue)
            {
                __result = MoveForTest.Value;
            }
#endif
            if (ItemWheel.HoldsMovement || ItemWheel.StickLatch.Blocks(true))
            {
                __result = UnityEngine.Vector3.zero;
            }
        }
    }

    [HarmonyPatch(typeof(GameInput), nameof(GameInput.GetLookDelta))]
    internal static class GameInput_GetLookDelta_Patch
    {
#if SELFTEST
        // What the game reads as the look input, as if a stick were held or the mouse moved.
        internal static UnityEngine.Vector2? LookForTest = null;
#endif

        public static void Postfix(ref UnityEngine.Vector2 __result)
        {
#if SELFTEST
            if (LookForTest.HasValue)
            {
                __result = LookForTest.Value;
            }
#endif
            if (ItemWheel.StickLatch.Blocks(false))
            {
                __result = UnityEngine.Vector2.zero;
            }
        }
    }
}
