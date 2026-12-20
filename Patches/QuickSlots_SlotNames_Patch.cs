using HarmonyLib;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace QuickSlotsPlus.Patches
{
    /*
     * QuickSlots names each slot for the equip events it sends (Equipment.SendEquipmentEvent, read by a
     * tool's OnEquip / OnUnequip / UpdateEquipped) from a private static readonly string[6]
     * ("QuickSlot0" to "QuickSlot5"), the same in Subnautica and Below Zero. Slots 7 and up ran past it:
     * IndexOutOfRangeException, flickering, tools that wouldn't work. Replacing the array by reflection
     * (MoreQuickSlots did) doesn't hold, because Mono treats a static readonly field as a constant once
     * its class is initialised: some methods kept the 6-long array, which looked like a random reset.
     *
     * So every read of that field in the three methods that use it is pointed at SlotNames instead, found
     * by the field itself rather than by position, and counted: the self-test fails if a game update
     * leaves any of them unpatched.
     */
    [HarmonyPatch]
    internal static class QuickSlots_SlotNames_Patch
    {
        /// <summary>The names vanilla gives slots 1-6, and on in the same pattern to 20.</summary>
        public static readonly string[] SlotNames = Enumerable.Range(0, 20).Select(n => "QuickSlot" + n).ToArray();

        /// <summary>Reads of QuickSlots.slotNames redirected, per patched method's name (for the self-test).</summary>
        internal static readonly Dictionary<string, int> Redirected = new Dictionary<string, int>();

        internal static readonly FieldInfo VanillaField = AccessTools.Field(typeof(QuickSlots), "slotNames");
        private static readonly FieldInfo OurField = AccessTools.Field(typeof(QuickSlots_SlotNames_Patch), nameof(SlotNames));

        internal static readonly string[] Methods = { nameof(QuickSlots.Update), "SelectInternal", "DeselectInternal" };

        private static IEnumerable<MethodBase> TargetMethods() => Methods.Select(name => (MethodBase)AccessTools.Method(typeof(QuickSlots), name));

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            int count = 0;
            foreach (CodeInstruction code in instructions)
            {
                if (VanillaField != null && code.LoadsField(VanillaField))
                {
                    code.operand = OurField;
                    count++;
                }
                yield return code;
            }
            Redirected[original.Name] = count;
            if (count == 0)
            {
                // The game changed: selecting slots past the sixth may throw IndexOutOfRangeException.
                QuickSlotsPlus.logger.LogWarning($"QuickSlots.{original.Name} no longer reads slotNames; it was not patched.");
            }
        }
    }
}
