#if SELFTEST
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using System.Reflection;
using Newtonsoft.Json;
using QuickSlotsPlus.Patches;
using QuickSlotsPlus.Utility;
using TMPro;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace QuickSlotsPlus.SelfTest
{
    // The classic quickbar tests: slot counts, labels, hotkeys 6-20, the JSON files and the timings.
    public partial class SelfTestRunner
    {
        // ---------------------------------------------------------------- tests

        private IEnumerator SlotCounts()
        {
            for (int count = 0; count <= 20; count++)
            {
                Options.slotCount = count;
                yield return Redraw();
                CheckBar(count, $"slotCount={count}");
            }
            // Every rebuild replaces the bar; only the current one may still listen to the inventory, or a pickup binds
            // on the old ones too, and the HUD throws for a slot past its own count.
            foreach (string name in new[] { "onAddItem", "onRemoveItem" })
            {
                var handlers = (AccessTools.Field(typeof(ItemsContainer), name)?.GetValue(Inventory.main.container) as Delegate)?.GetInvocationList() ?? new Delegate[0];
                var bars = handlers.Select(h => h.Target).OfType<QuickSlots>().ToList();
                Check(bars.Count == 1 && ReferenceEquals(bars[0], QuickSlots), $"after 21 rebuilds, only the current bar listens to the inventory's {name} ({bars.Count} bars)");
            }
        }

        private IEnumerator SlotCountClamped()
        {
            foreach (var (value, expected) in new[] { (25, 20), (-3, 0) })
            {
                Options.slotCount = value;
                yield return Redraw();
                Check(QuickSlots.slotCount == expected, $"slotCount={value} gives {expected} slots (got {QuickSlots.slotCount})");
            }
        }

        private IEnumerator BindingsKept()
        {
            Options.slotCount = 20;
            yield return Redraw();
            InventoryItem[] before = (InventoryItem[])QuickSlots.binding.Clone();
            int bound = before.Count(item => item != null);
            if (bound == 0)
            {
                Skip("No items on the quickbar; bind a few items to slots 1-5 to test this properly.");
            }

            Options.slotCount = 3;
            yield return Redraw();
            Options.slotCount = 20;
            yield return Redraw();

            InventoryItem[] after = QuickSlots.binding;
            for (int i = 0; i < 20; i++)
            {
                InventoryItem expected = i < 3 ? before[i] : null;
                Check(after[i] == expected, $"slot {i + 1} after 20 -> 3 -> 20 is {Describe(expected)} (got {Describe(after[i])})");
            }
        }

        private IEnumerator ShowLabelsToggle()
        {
            Options.slotCount = 10;
            Options.showLabels = false;
            yield return Redraw();
            Check(Labels().Count == 0, $"labels off: no labels (got {Labels().Count})");

            Options.showLabels = true;
            yield return Redraw();
            Check(Labels().Count == 10, $"labels on: 10 labels (got {Labels().Count})");
        }

        private IEnumerator ShowLabelsWhilePilotingToggle()
        {
            Options.slotCount = 10;
            Options.showLabels = true;
            foreach (bool value in new[] { false, true })
            {
                Options.showLabelsWhilePiloting = value;
                yield return Redraw();
                Check(Labels().Count == 10, $"showLabelsWhilePiloting={value}: on foot still 10 labels (got {Labels().Count})");
            }
        }

        private IEnumerator LabelSliders()
        {
            Options.slotCount = 5;
            Options.showLabels = true;
            var cases = new (float size, float x, float y)[] { (10, -30, -20), (80, 30, 100), (20, 0, 0) };
            foreach (var (size, x, y) in cases)
            {
                Options.labelSize = size;
                Options.labelXpos = x;
                Options.labelYpos = y;
                yield return Redraw();

                List<TextMeshProUGUI> labels = Labels();
                if (!Check(labels.Count == 5, $"size={size} x={x} y={y}: 5 labels (got {labels.Count})"))
                {
                    continue;
                }

                TextMeshProUGUI label = labels[0];
                Vector2 position = label.rectTransform.anchoredPosition;
                Check(Mathf.Approximately(label.fontSize, (int)size), $"font size {size} (got {label.fontSize})");
                Check(Mathf.Approximately(position.x, x) && Mathf.Approximately(position.y, y - 36f),
                    $"position ({x}, {y - 36f}) (got {position})");
            }
        }

#if BELOWZERO
        private IEnumerator LabelColor()
        {
            Options.slotCount = 5;
            Options.showLabels = true;
            Options.color = Color.red;
            yield return Redraw();
            List<TextMeshProUGUI> labels = Labels();
            Check(labels.Count > 0 && labels.All(label => label.color == Color.red), "every label is red");
        }
#endif

        private IEnumerator ExtraSlotLabels()
        {
            Options.slotCount = 20;
            Options.showLabels = true;
            yield return Redraw();

            List<TextMeshProUGUI> labels = Labels();
            if (!Check(labels.Count == 20, $"20 labels (got {labels.Count})"))
            {
                yield break;
            }

            for (int slot = 6; slot <= 20; slot++)
            {
                string expected = LabelUtil.GetSlotKeyText(slot - 1);
                string actual = labels[slot - 1].text;
                Check(actual == expected, $"slot {slot} label '{actual}' matches its binding '{expected}'");
            }

            // Defaults are 6-9, 0, -, = for slots 6-12. Only a warning: players can rebind them.
            for (int slot = 6; slot <= 12; slot++)
            {
                if (string.IsNullOrEmpty(LabelUtil.GetSlotKeyText(slot - 1)))
                {
                    Warn($"slot {slot} has no key bound; its default is bound unless you changed it");
                }
            }
        }

        /*
         * Rebinding a slot's key the way the options menu does (Subnautica's GameInput.TryBind, Below Zero's
         * SafeSetBinding; GameInput_Patch redraws after it) changes its label at once. Below Zero's slots 6-20
         * are the mod's own options and are checked in OptionRows. Keys that would clash with another
         * binding are skipped, so nothing else is unbound, and the old key is put back after.
         */
        private IEnumerator RebindLabels()
        {
            Options.slotCount = 10;
            Options.showLabels = true;
            yield return Redraw();
            var device = GameInput.Device.Keyboard;
            var set = GameInput.BindingSet.Primary;
#if SUBNAUTICA
            var slots = new[] { (1, GameInput.Button.Slot1), (6, QuickSlotsPlus.Slot6) };
            string[] candidates = { "<Keyboard>/f10", "<Keyboard>/f11", "<Keyboard>/f12", "<Keyboard>/numpad7", "<Keyboard>/numpad8", "<Keyboard>/insert", "<Keyboard>/home" };
#else
            var slots = new[] { (1, GameInput.Button.Slot1), (2, GameInput.Button.Slot2) };
            // Below Zero labels slots 1-5 with the last used device's binding: keyboard, as after a key press.
            var deviceWas = GameInput.lastDevice;
            GameInput.lastDevice = GameInput.Device.Keyboard;
            string[] candidates = new[] { KeyCode.F10, KeyCode.F11, KeyCode.F12, KeyCode.Keypad7, KeyCode.Keypad8, KeyCode.Insert, KeyCode.Home }
                .Select(GameInput.GetKeyCodeAsInputName).ToArray();
#endif
            yield return Redraw();
            var used = new HashSet<string>();
            foreach (var (slot, button) in slots)
            {
                string before = GameInput.GetBinding(device, button, set);
                string key = candidates.FirstOrDefault(k => !used.Contains(k) && k != before && NoConflicts(device, k, button));
                if (key == null)
                {
                    Skip($"slot {slot}: every spare key is bound to something else");
                    continue;
                }
                used.Add(key);
                string labelBefore = Labels()[slot - 1].text;
                try
                {
#if SUBNAUTICA
                    // TryBind needs the options menu's dialog, as when the player binds a key there.
                    IngameMenu.main.Open();
                    yield return Frames(2);
                    IngameMenu.main.ChangeSubscreen("Options");
                    yield return Frames(3);
                    GameInput.TryBind(device, button, set, key);
                    yield return null;
                    IngameMenu.main.Close();
#else
                    GameInput.SafeSetBinding(device, button, set, key);
#endif
                    yield return Frames(3);
                    string label = Labels().Count >= slot ? Labels()[slot - 1].text : null;
                    Check(GameInput.GetBinding(device, button, set) == key && label == LabelUtil.GetSlotKeyText(slot - 1) && label != labelBefore,
                        $"rebinding slot {slot} to {key} redraws its label (\"{labelBefore}\" -> \"{label}\", expected \"{LabelUtil.GetSlotKeyText(slot - 1)}\")");
                }
                finally
                {
                    GameInput.SetBinding(device, button, set, before);
                }
                yield return Redraw();
                Check(Labels()[slot - 1].text == labelBefore, $"slot {slot}'s old key and label are back (\"{Labels()[slot - 1].text}\")");
            }
#if BELOWZERO
            GameInput.lastDevice = deviceWas;
            yield return Redraw();
#endif
        }

        private static bool NoConflicts(GameInput.Device device, string key, GameInput.Button button)
        {
#if SUBNAUTICA
            var conflicts = new List<BindConflict>();
#else
            var conflicts = new List<KeyValuePair<GameInput.Button, GameInput.BindingSet>>();
#endif
            BindConflicts.GetConflicts(device, key, button, conflicts);
            return conflicts.Count == 0;
        }

        private IEnumerator ExtraSlotHotkeys()
        {
            Options.slotCount = 20;
            yield return Redraw();

            // Bind one item to each of slots 6-20 that are empty, so pressing the hotkey has something to select.
            List<InventoryItem> spare = Inventory.main.container
                .Where(item => QuickSlots.GetSlotByItem(item) < 0 && item.item != null && IsEquippable(item))
                .Take(15).ToList();
            if (spare.Count == 0)
            {
                Skip("No unbound tools in the inventory (knife, scanner, flashlight...). Carry a few to test hotkeys 6-20.");
                yield break;
            }

            int tested = 0;
            for (int slot = 6; slot <= 20 && tested < spare.Count; slot++)
            {
                if (QuickSlots.binding[slot - 1] != null)
                {
                    continue;
                }

                QuickSlots.Bind(slot - 1, spare[tested++]);
                QuickSlots.SlotKeyDown(slot - 1);
                yield return Frames(30);
                Check(QuickSlots.desiredSlot == slot - 1 || QuickSlots.activeSlot == slot - 1,
                    $"SlotKeyDown({slot}) selects slot {slot} (active {QuickSlots.activeSlot + 1}, desired {QuickSlots.desiredSlot + 1})");

                QuickSlots.DeselectImmediate();
                yield return null;
            }
            // Bindings are put back by Finish().
        }

        // Keys 6-20 stay off where the game turns its own 1-5 off: in a cutscene (a door, a terminal, the incubator,
        // a creature's grab), the player's cinematic mode. They used to draw a tool there.
        private IEnumerator CutsceneKeys()
        {
            Options.slotCount = 20;
            Options.quickbarStyle = (int)Core.QuickbarStyle.Classic;
            yield return Redraw();
            QuickSlots.DeselectImmediate();
            int slot = Array.FindIndex(QuickSlots.binding, 5, b => b != null && b.item != null && IsEquippable(b));
            if (slot < 0)
            {
                InventoryItem spare = Inventory.main.container.FirstOrDefault(i => QuickSlots.GetSlotByItem(i) < 0 && i.item != null && IsEquippable(i));
                slot = Array.FindIndex(QuickSlots.binding, 5, b => b == null);
                if (spare == null || slot < 0)
                {
                    Skip("No tool to put in slots 6-20.");
                    yield break;
                }
                QuickSlots.Bind(slot, spare);
            }
            Player player = Player.main;
            bool was = player.cinematicModeActive;
            try
            {
                player.cinematicModeActive = true;
                Check(!Utility.InputHandler.CanUseSlotKeys(), "in a cutscene, the keys of slots 6-20 are off, as the game's 1-5 are");
#if SUBNAUTICA
                yield return Tap(QuickSlotsPlus.ExtraSlotButtons[slot - 5]);
                yield return Frames(10);
                Check(QuickSlots.activeSlot == -1 && QuickSlots.desiredSlot == -1, $"in a cutscene, slot {slot + 1}'s key draws nothing (active {QuickSlots.activeSlot + 1})");
#endif
                player.cinematicModeActive = false;
                Check(Utility.InputHandler.CanUseSlotKeys(), "after the cutscene, they are on again");
#if SUBNAUTICA
                yield return Tap(QuickSlotsPlus.ExtraSlotButtons[slot - 5]);
                yield return Frames(30);
                Check(QuickSlots.activeSlot == slot || QuickSlots.desiredSlot == slot, $"after the cutscene, slot {slot + 1}'s key draws its tool (active {QuickSlots.activeSlot + 1})");
#endif
            }
            finally
            {
                player.cinematicModeActive = was;
                QuickSlots.DeselectImmediate();
            }
            // Bindings are put back by Finish().
        }

        private IEnumerator BindToEmptyToggle()
        {
            InventoryItem item = AnyInventoryItem();
            if (item == null)
            {
                Skip("Inventory is empty; carry any item to test this.");
                yield break;
            }

            yield return WithFile(ItemHelper.FilePath, "{}", () =>
            {
#if SUBNAUTICA
                if (IntroLifepodDirector.IsActive)
                {
                    Skip("The intro lifepod sequence is active, which always allows binding. Leave the lifepod first.");
                    return;
                }
#endif
                Options.slotCount = 20;
                QuickSlotsPlus.RedrawQuickSlots();
                int firstEmpty = Array.FindIndex(QuickSlots.binding, slot => slot == null);

                Options.disableBindToEmpty = true;
                Check(QuickSlots_BindToEmpty_Patch.PickSlot(item, QuickSlots) == -1, "disabled: picked up item stays off the bar");

                Options.disableBindToEmpty = false;
                int picked = QuickSlots_BindToEmpty_Patch.PickSlot(item, QuickSlots);
                Check(picked == firstEmpty, $"enabled: goes to the first empty slot {firstEmpty + 1} (got {picked + 1})");
            });
        }

        private IEnumerator AllowItemsFile()
        {
            InventoryItem item = AnyInventoryItem();
            if (item == null)
            {
                Skip("Inventory is empty; carry any item to test this.");
                yield break;
            }

            string techType = item.techType.ToString();
            Options.slotCount = 20;
            yield return Redraw();
            Options.disableBindToEmpty = true;

            int Pick() => QuickSlots_BindToEmpty_Patch.PickSlot(item, QuickSlots);

            yield return WithFile(ItemHelper.FilePath, $"{{\n  // a comment\n  \"{techType}\": 15\n}}", () =>
                Check(Pick() == 14, $"\"{techType}\": 15 reserves slot 15, with a // comment in the file (got {Pick() + 1})"));

            yield return WithFile(ItemHelper.FilePath, $"{{\n  /*\n  \"{techType}\": 15,\n  */\n  \"{techType}\": -1\n}}", () =>
            {
                int firstFree = Array.FindIndex(QuickSlots.binding, slot => slot == null);
                Check(Pick() == firstFree, $"-1 with a /* */ comment goes to the first empty slot {firstFree + 1} (got {Pick() + 1})");
            });

            yield return WithFile(ItemHelper.FilePath, $"{{ \"{techType}\": 25 }}", () =>
                Check(Pick() != 24 && Pick() < 20, $"a slot past the bar falls back to the first empty slot (got {Pick() + 1})"));

            yield return WithFile(ItemHelper.FilePath, "// everything commented out\n", () =>
                Check(Pick() == -1, "an all-comment file allows nothing and doesn't throw"));

            yield return WithFile(ItemHelper.FilePath, "", () =>
                Check(Pick() == -1, "an empty file allows nothing and doesn't throw"));

            yield return WithFile(ItemHelper.FilePath, "{ \"" + techType + "\": ", () =>
                Check(Pick() == -1, "a malformed file shows an error, allows nothing and doesn't throw"));
            yield return Frames(5); // let the on-screen error show; it is expected

            yield return WithFile(ItemHelper.FilePath, null, () =>
                Check(Pick() == -1, "with no file, nothing is allowed"));
        }

        private IEnumerator CustomLabelsFile()
        {
            Options.slotCount = 6;
            Options.showLabels = true;
            yield return Redraw();

            string key = CustomLabelKeyForSlot6();
            if (string.IsNullOrEmpty(key))
            {
                Skip("Slot 6 has no key bound, so there is nothing to relabel.");
                yield break;
            }

            // Labels are only redrawn between frames, so this can't use WithFile, whose action runs in one frame.
            string backup = ReadOrNull(LabelUtil.CustomLabelsPath);
            try
            {
                WriteOrDelete(LabelUtil.CustomLabelsPath, JsonConvert.SerializeObject(new Dictionary<string, string> { [key] = "QX" }));
                LabelUtil.InvalidateCustomLabels();
                yield return Redraw();
                string text = Labels().ElementAtOrDefault(5)?.text ?? "";
                Check(text.Contains("QX"), $"custom label for '{key}' shows on slot 6 (got '{text}')");

                WriteOrDelete(LabelUtil.CustomLabelsPath, "{ \"" + key + "\": ");
                LabelUtil.InvalidateCustomLabels();
                yield return Redraw();
                Check(Labels().Count == 6, $"malformed customLabels.json still draws 6 labels (got {Labels().Count})");
            }
            finally
            {
                WriteOrDelete(LabelUtil.CustomLabelsPath, backup);
                LabelUtil.InvalidateCustomLabels();
            }
        }

        private IEnumerator Performance()
        {
            Options.slotCount = 20;
            Options.showLabels = true;
            yield return Redraw();

            InputHandler input = Inventory.main.GetComponent<InputHandler>();
            if (Check(input != null, "InputHandler is on the Inventory"))
            {
                Time("InputHandler.Update, 20 slots", 5000, BudgetInputUpdateMs, input.Update);
            }

            InventoryItem item = AnyInventoryItem();
            if (item != null)
            {
                Time("BindToEmpty slot choice", 2000, BudgetPickSlotMs, () => QuickSlots_BindToEmpty_Patch.PickSlot(item, QuickSlots));
            }

            Time("DrawLabels, 20 slots", 50, BudgetDrawLabelsMs, () => LabelUtil.DrawLabels(Hud));
            yield return null; // let Destroy() of the replaced labels happen

            var watch = new Stopwatch();
            const int redraws = 20;
            for (int i = 0; i < redraws; i++)
            {
                watch.Start();
                QuickSlotsPlus.RedrawQuickSlots();
                watch.Stop();
                yield return null; // uGUI_QuickSlots rebuilds its icons on its next Update
            }
            Record("RedrawQuickSlots, 20 slots", watch.Elapsed.TotalMilliseconds / redraws, BudgetRedrawMs);
        }

        private IEnumerator SingleInputHandler()
        {
            int handlers = Inventory.main.GetComponents<InputHandler>().Length;
            Check(handlers == 1, $"exactly one InputHandler after all the redraws (got {handlers})");
            yield break;
        }
    }
}
#endif
