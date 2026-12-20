using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Nautilus.Utility;
using QuickSlotsPlus.Core;
using QuickSlotsPlus.Utility;
using UnityEngine;

namespace QuickSlotsPlus.Patches
{

    /***
     * Prevent adding new items to the QuickSlot bar.
     */
    [HarmonyPatch(typeof(QuickSlots), nameof(QuickSlots.BindToEmpty))]
    class QuickSlots_BindToEmpty_Patch
    {
        static bool Prefix(InventoryItem item, ref int __result, QuickSlots __instance)
        {
            __result = PickSlot(item, __instance);
            if (__result >= 0)
            {
                __instance.Bind(__result, item);
            }
            return false;
        }

        // Kept apart from the patch so the in-game self-test can time and check it.
        internal static int PickSlot(InventoryItem item, QuickSlots quickSlots)
        {
#if SUBNAUTICA
            bool disabled = QuickSlotsPlus.Options.disableBindToEmpty && !IntroLifepodDirector.IsActive;
#else
            bool disabled = QuickSlotsPlus.Options.disableBindToEmpty;
#endif
            string techType = item.techType.ToString();
            InventoryItem[] binding = quickSlots.binding;
            var occupied = new bool[binding.Length];
            for (int i = 0; i < binding.Length; i++)
            {
                occupied[i] = binding[i] != null;
            }

            int slot = SlotPicker.PickSlot(techType, disabled, ItemHelper.Allowed, occupied);
            // Debug level: off by default. README tells players to read the TechType from here for allowItems.json.
            QuickSlotsPlus.logger.LogDebug($"Picked up item, TechType: {techType}, slot: {(slot >= 0 ? (slot + 1).ToString() : "none")}");
            return slot;
        }
    }

    static class ItemHelper
    {
        public const string FileName = "allowItems.json";

        private static readonly CachedJsonFile<Dictionary<string, int>> file = new(
            Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), FileName),
            AllowItems.Parse,
            () => new Dictionary<string, int>(),
            ex =>
            {
                string message = Translations.ErrorReadingFile(FileName, ex.Message);
                QuickSlotsPlus.logger.LogError(message);
                BasicText error = new(0, 100, 20, Color.red);
                error.ShowMessage($"[QuickSlotsPlus] {message}", 15);
            });

        // Override Options.disableBindToEmpty for individual items, read from allowItems.json
        public static IReadOnlyDictionary<string, int> Allowed => file.Get();

        public static string FilePath => file.Path;

        internal static void Invalidate() => file.Invalidate();
    }
}
