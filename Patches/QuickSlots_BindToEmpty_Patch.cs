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
    internal static class QuickSlots_BindToEmpty_Patch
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
            bool disabled = QuickSlotsPlus.Options.disableBindToEmpty;
#if SUBNAUTICA
            // The intro's fire needs the extinguisher in hand, so it is bound whatever the options and pins say.
            bool mustBind = IntroLifepodDirector.IsActive;
#else
            bool mustBind = false;
#endif
            string techType = item.techType.ToString();
            InventoryItem[] binding = quickSlots.binding;
            var occupied = new bool[binding.Length];
            for (int i = 0; i < binding.Length; i++)
            {
                occupied[i] = binding[i] != null;
            }

            return SlotPicker.PickSlot(techType, disabled, ItemHelper.Allowed, occupied, mustBind);
        }
    }

    internal static class ItemHelper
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

        /// <summary>Goes up on each pin, so the bar and the overlay show it at once.</summary>
        internal static int Version { get; private set; }

        /*
         * Pins techType to slot (0-based), or unpins it if it already is, and writes allowItems.json back,
         * keeping its comments. A file that doesn't parse is left alone (the error says why), so a typo
         * can't cost the player their reservations. Returns false when nothing was changed.
         */
        internal static bool TogglePin(TechType techType, int slot, out bool pinned)
        {
            pinned = false;
            string path = file.Path;
            try
            {
                string old = File.Exists(path) ? File.ReadAllText(path) : null;
                Dictionary<string, int> table = string.IsNullOrWhiteSpace(old) ? new Dictionary<string, int>() : AllowItems.Parse(old);
                File.WriteAllText(path, Reservations.Write(old, Reservations.TogglePin(table, techType.ToString(), slot + 1, out pinned)));
            }
            catch (System.Exception ex) when (ex is Newtonsoft.Json.JsonException || ex is IOException || ex is System.UnauthorizedAccessException)
            {
                string message = Translations.ErrorReadingFile(FileName, ex.Message);
                QuickSlotsPlus.logger.LogError(message);
                new BasicText(0, 100, 20, Color.red).ShowMessage($"[QuickSlotsPlus] {message}", 15);
                return false;
            }
            file.Invalidate();
            Version++;
            QuickSlotsPlus.logger.LogInfo($"{(pinned ? "Pinned" : "Unpinned")} {techType} {(pinned ? "to" : "from")} slot {slot + 1} in {FileName}.");
            return true;
        }
    }
}
