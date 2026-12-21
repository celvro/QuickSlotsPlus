#if SELFTEST
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json;
using QuickSlotsPlus.Utility;
using UnityEngine;

namespace QuickSlotsPlus.SelfTest
{
    /*
     * Saving and restarting: the items in slots 1-20 come back from the save, and the slots' keys from the
     * settings, after the game is closed and started again. Each run shuffles which items go in which slots
     * and which key goes with which slot, from a new seed, so a layout that only happens to match (the
     * defaults, or the last run's) can't pass. The first half saves and quits; tools\Run-SelfTest.ps1
     * starts the game again, the newest save loads, and the second half checks and puts everything back.
     */
    public partial class SelfTestRunner
    {
        private static string SaveReloadFile => Path.Combine(BepInEx.Paths.BepInExRootPath, "QuickSlotsPlus-selftest-savereload.json");

        private sealed class Layout
        {
            public int slotCount;
            public string[] ids;   // the item's UniqueIdentifier per slot, "" for empty
            public string[] items; // its TechType, for the log
            public string[] keys;  // slot 1-20's key
        }

        private sealed class SaveReloadState
        {
            public int seed;
            public Layout original, expected;
        }

        private IEnumerator SaveReload()
        {
            if (!File.Exists(SaveReloadFile))
            {
                yield return SaveReloadFirstHalf();
            }
            else
            {
                yield return SaveReloadSecondHalf();
            }
        }

        private IEnumerator SaveReloadFirstHalf()
        {
            List<InventoryItem> bindable = Inventory.main.container
                .Where(i => i.item != null && i.item.GetComponent<UniqueIdentifier>() != null && Inventory.main.GetCanBindItem(i))
                .ToList();
            if (bindable.Count < 2)
            {
                Skip("Carry at least two items that can go on the quickbar.");
                yield break;
            }
            int seed = Environment.TickCount;
            var random = new System.Random(seed);
            Log($"    seed {seed}");
            QuickSlots.DeselectImmediate();
            var original = CurrentLayout();

            // Slot count 20 is read when the bar is built at load, so it has to be in config.json before the restart.
            Options.slotCount = 20;
            QuickSlotsPlus.RedrawQuickSlots();
            yield return Frames(2);
            for (int slot = 0; slot < 20; slot++)
            {
                QuickSlots.Unbind(slot);
            }
            int most = Math.Min(20, bindable.Count);
            int count = random.Next(Math.Max(2, most / 2), most + 1);
            var slots = Enumerable.Range(0, 20).OrderBy(_ => random.Next()).Take(count).ToList();
            var items = bindable.OrderBy(_ => random.Next()).Take(count).ToList();
            for (int i = 0; i < count; i++)
            {
                QuickSlots.Bind(slots[i], items[i]);
            }
            Check(slots.Any(s => s >= 5) || count < 2, $"{count} items in random slots ({string.Join(", ", slots.Select((s, i) => $"{s + 1}: {items[i].techType}"))})");

            // Each group's keys change places: 1-5 are the game's, and 6-20 are Subnautica's Mod Input or Below Zero's config.
            string[] keys = original.keys.ToArray();
            foreach (var (from, to) in new[] { (0, 5), (5, 20) })
            {
                var group = keys.Skip(from).Take(to - from).ToArray();
                if (group.Distinct().Count() < 2)
                {
                    continue;
                }
                string[] shuffled;
                do
                {
                    shuffled = group.OrderBy(_ => random.Next()).ToArray();
                }
                while (shuffled.SequenceEqual(group));
                Array.Copy(shuffled, 0, keys, from, shuffled.Length);
            }
            SetKeys(keys);
            Check(!keys.SequenceEqual(original.keys), "the slots' keys are shuffled: " + string.Join(" ", keys.Select((k, i) => $"{i + 1}={KeyName(k)}")));
            yield return SaveSettings();
            QuickSlotsPlus.RedrawQuickSlots();
            yield return Frames(2);
            var expected = CurrentLayout();

            File.WriteAllText(SaveReloadFile, JsonConvert.SerializeObject(new SaveReloadState { seed = seed, original = original, expected = expected }, Formatting.Indented));
            yield return SaveGame();
            SelfTestCommands.RunAfterNextLoad("SaveReload");
            Check(true, "saved; the game closes and tools\\Run-SelfTest.ps1 starts it again");
            // After this run's report and its put-back (which leaves config.json and the save alone).
            UWE.CoroutineHost.StartCoroutine(QuitGameSoon());
            Log("RESTART: closing the game; Run-SelfTest starts it again and loads the save for the second half");
        }

        private static IEnumerator QuitGameSoon()
        {
            yield return new WaitForSecondsRealtime(3f);
            Application.Quit();
        }

        private IEnumerator SaveReloadSecondHalf()
        {
            var state = JsonConvert.DeserializeObject<SaveReloadState>(File.ReadAllText(SaveReloadFile));
            File.Delete(SaveReloadFile);
            Log($"    seed {state.seed}");
            var now = CurrentLayout();
            try
            {
                Check(now.slotCount == 20, $"slot count 20 came back from config.json (got {now.slotCount})");
                var wrongItems = Enumerable.Range(0, 20).Where(s => (now.ids.ElementAtOrDefault(s) ?? "") != state.expected.ids[s])
                    .Select(s => $"slot {s + 1}: {Show(state.expected.items[s])} expected, {Show(now.items.ElementAtOrDefault(s))} loaded").ToList();
                Check(wrongItems.Count == 0, $"every slot holds the same item after the restart ({state.expected.ids.Count(id => id != "")} items)" + (wrongItems.Count > 0 ? ": " + string.Join("; ", wrongItems) : ""));
                var wrongKeys = Enumerable.Range(0, 20).Where(s => now.keys[s] != state.expected.keys[s])
                    .Select(s => $"slot {s + 1}: {KeyName(state.expected.keys[s])} expected, {KeyName(now.keys[s])} loaded").ToList();
                Check(wrongKeys.Count == 0, "every slot's key came back" + (wrongKeys.Count > 0 ? ": " + string.Join("; ", wrongKeys) : ""));
                Options.showLabels = true;
                yield return Redraw();
                var labels = Labels();
                var wrongLabels = Enumerable.Range(0, Math.Min(20, labels.Count)).Where(s => labels[s].text != LabelUtil.GetSlotKeyText(s)).Select(s => (s + 1).ToString()).ToList();
                Check(labels.Count == 20 && wrongLabels.Count == 0, $"and each label shows its slot's key ({labels.Count} labels" + (wrongLabels.Count > 0 ? "; wrong on " + string.Join(", ", wrongLabels) : "") + ")");
            }
            finally
            {
                // The player's own layout, keys and slot count, saved again.
                SetKeys(state.original.keys);
                Options.slotCount = state.original.slotCount;
                QuickSlotsPlus.RedrawQuickSlots();
                QuickSlots.DeselectImmediate();
                for (int slot = 0; slot < QuickSlots.binding.Length; slot++)
                {
                    QuickSlots.Unbind(slot);
                }
                foreach (InventoryItem item in Inventory.main.container)
                {
                    string id = item.item?.GetComponent<UniqueIdentifier>()?.Id;
                    int slot = id == null ? -1 : Array.IndexOf(state.original.ids, id);
                    if (slot >= 0 && slot < QuickSlots.binding.Length)
                    {
                        QuickSlots.Bind(slot, item);
                    }
                }
            }
            yield return SaveSettings();
            yield return SaveGame();
            // The runner puts back what it found at the start, which was this test's layout.
            snapshot = Snapshot.Take();
            Check(CurrentLayout().keys.SequenceEqual(state.original.keys) && Options.slotCount == state.original.slotCount, "the player's own keys, slot count and quickbar are back and saved");
        }

        private static string Show(string item) => string.IsNullOrEmpty(item) ? "empty" : item;

        private static Layout CurrentLayout()
        {
            InventoryItem[] binding = Inventory.main.quickSlots.binding;
            return new Layout
            {
                slotCount = Options.slotCount,
                ids = Enumerable.Range(0, 20).Select(s => s < binding.Length ? binding[s]?.item?.GetComponent<UniqueIdentifier>()?.Id ?? "" : "").ToArray(),
                items = Enumerable.Range(0, 20).Select(s => s < binding.Length && binding[s] != null ? binding[s].techType.ToString() : "").ToArray(),
                keys = Enumerable.Range(1, 20).Select(GetKey).ToArray(),
            };
        }

        private static string KeyName(string key) => string.IsNullOrEmpty(key) ? "none" : key;

        private static GameInput.Button SlotButton(int slot)
        {
#if SUBNAUTICA
            return slot <= 5 ? GameInput.Button.Slot1 + (slot - 1) : (GameInput.Button)AccessTools.Field(typeof(QuickSlotsPlus), "Slot" + slot).GetValue(null);
#else
            return GameInput.Button.Slot1 + (slot - 1);
#endif
        }

        private static string GetKey(int slot)
        {
#if BELOWZERO
            if (slot > 5)
            {
                return HotKeys.Get(slot).ToString();
            }
#endif
            return GameInput.GetBinding(GameInput.Device.Keyboard, SlotButton(slot), GameInput.BindingSet.Primary) ?? "";
        }

        private static void SetKeys(string[] keys)
        {
            for (int slot = 1; slot <= 20; slot++)
            {
                string key = keys[slot - 1];
#if BELOWZERO
                if (slot > 5)
                {
                    AccessTools.Field(typeof(StandardConfig), "HotKey" + slot).SetValue(Options, Enum.TryParse(key, out KeyCode code) ? code : KeyCode.None);
                    continue;
                }
#endif
                GameInput.SetBinding(GameInput.Device.Keyboard, SlotButton(slot), GameInput.BindingSet.Primary,
#if SUBNAUTICA
                    key ?? "");
#else
                    string.IsNullOrEmpty(key) ? null : key);
#endif
            }
        }

        // config.json (slot count, Below Zero's keys 6-20) and the game's settings (the other keys).
        private static IEnumerator SaveSettings()
        {
            Options.Save();
            yield return GameSettings.SaveAsync();
        }
    }
}
#endif
