#if SELFTEST
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using BepInEx;
using Newtonsoft.Json;
using QuickSlotsPlus.Patches;
using QuickSlotsPlus.Utility;
using TMPro;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace QuickSlotsPlus.SelfTest
{
    /*
     * In-game regression and performance self-test, started by the qsp_selftest console command.
     *
     * It drives the mod the way the options menu does (set the option, then redraw), checks the quickbar,
     * the uGUI icons and the labels, and times the code that runs per frame, per pickup and per redraw.
     * Everything it changes is put back at the end: the options (in memory only, config.json is never
     * written), the quickbar bindings, and allowItems.json / customLabels.json.
     *
     * Results go to BepInEx\LogOutput.log as [PASS] / [FAIL] / [SKIP] lines, with a summary on screen.
     * The timings are also appended to BepInEx\QuickSlotsPlus-perf.csv so releases can be compared.
     *
     * What it cannot do, such as pressing real keys or getting into vehicles, is in TESTING.md.
     */
    public class SelfTestRunner : MonoBehaviour
    {
        public static bool Running { get; private set; }

        // Generous per-call budgets in milliseconds; they catch regressions, not slow PCs.
        private const double BudgetInputUpdateMs = 0.05;
        private const double BudgetPickSlotMs = 0.2;
        private const double BudgetDrawLabelsMs = 10;
        private const double BudgetRedrawMs = 10;

        private const string Tag = "[SelfTest]";

        private int passed, failed, skipped;
        private readonly List<string> unityErrors = new();
        private readonly Dictionary<string, double> timings = new();

        private Snapshot snapshot;

        private static StandardConfig Options => QuickSlotsPlus.Options;

        private void Start()
        {
            Running = true;
            StartCoroutine(RunAll());
        }

        private IEnumerator RunAll()
        {
            Application.logMessageReceived += OnUnityLog;
            try
            {
                if (!Preconditions())
                {
                    yield break;
                }

                snapshot = Snapshot.Take();
                Log($"Starting on {Game} {QuickSlotsPlus.Version}, language {Language.main?.GetCurrentLanguage()}");

                foreach (var (name, test) in Tests())
                {
                    yield return Guard(name, test());
                    // Each test starts from the user's own settings and quickbar (the 0-slot step empties it).
                    snapshot.RestoreOptions();
                    yield return Redraw();
                    snapshot.RestoreBinding();
                }
            }
            finally
            {
                Application.logMessageReceived -= OnUnityLog;
                Finish();
            }
        }

        private IEnumerable<(string, Func<IEnumerator>)> Tests()
        {
            yield return ("Every slot count 0-20", SlotCounts);
            yield return ("Slot count out of range is clamped", SlotCountClamped);
            yield return ("Bindings kept when slot count changes", BindingsKept);
            yield return ("Show HotKey labels on/off", ShowLabelsToggle);
            yield return ("Show labels while piloting on/off (on foot)", ShowLabelsWhilePilotingToggle);
            yield return ("Label size, horizontal and vertical at min and max", LabelSliders);
#if BELOWZERO
            yield return ("Label color", LabelColor);
#endif
            yield return ("Labels for slots 6-20", ExtraSlotLabels);
            yield return ("Hotkeys 6-20 select their slot", ExtraSlotHotkeys);
            yield return ("Do Not Add New Items to Empty Slots on/off", BindToEmptyToggle);
            yield return ("allowItems.json: reserved, first-empty, comments, empty, malformed, deleted", AllowItemsFile);
            yield return ("customLabels.json: override, malformed", CustomLabelsFile);
            yield return ("Translations for the current language", CurrentLanguage);
            yield return ("Performance", Performance);
            yield return ("No duplicate InputHandler after redraws", SingleInputHandler);
        }

        // ---------------------------------------------------------------- tests

        private IEnumerator SlotCounts()
        {
            for (int count = 0; count <= 20; count++)
            {
                Options.slotCount = count;
                yield return Redraw();
                CheckBar(count, $"slotCount={count}");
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

        private IEnumerator CurrentLanguage()
        {
            string english = Path.Combine(PluginFolder, "Localization", "English.json");
            if (!Check(File.Exists(english), $"{english} exists"))
            {
                yield break;
            }

            string current = Language.main.GetCurrentLanguage();
            Check(File.Exists(Path.Combine(PluginFolder, "Localization", current + ".json")), $"Localization/{current}.json exists");

            var keys = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(english)).Keys;
            var missing = keys.Where(key => !Language.main.TryGet(key, out string text) || string.IsNullOrEmpty(text)).ToList();
            Check(missing.Count == 0, $"all {keys.Count} keys translated in {current}" + (missing.Count > 0 ? ": missing " + string.Join(", ", missing) : ""));
            yield break;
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

        // ---------------------------------------------------------------- helpers

        private bool Preconditions()
        {
            if (Player.main == null || Inventory.main == null || Hud == null)
            {
                Error("Load a save first.");
                return false;
            }
            if (Player.main.GetMode() != Player.Mode.Normal)
            {
                Error("Get out of the vehicle first; the vehicle checks are manual, see TESTING.md.");
                return false;
            }
            if (Player.main.pda != null && Player.main.pda.isOpen)
            {
                Error("Close the PDA first.");
                return false;
            }
            return true;
        }

        private static QuickSlots QuickSlots => Inventory.main.quickSlots;

        private static uGUI_QuickSlots Hud => Object.FindObjectOfType<uGUI_QuickSlots>();

        private static string PluginFolder => Path.GetDirectoryName(typeof(QuickSlotsPlus).Assembly.Location);

#if SUBNAUTICA
        private const string Game = "Subnautica";
#else
        private const string Game = "Below Zero";
#endif

        private static IEnumerator Redraw()
        {
            QuickSlotsPlus.RedrawQuickSlots();
            // uGUI_QuickSlots notices the new QuickSlots on its next Update and calls Init, which draws the
            // labels. Destroyed labels disappear at the end of that frame.
            yield return null;
            yield return null;
        }

        private static IEnumerator Frames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                yield return null;
            }
        }

        private void CheckBar(int count, string what)
        {
            uGUI_ItemIcon[] icons = Hud.icons ?? new uGUI_ItemIcon[0];
            int expectedLabels = Options.showLabels ? count : 0;
            Check(QuickSlots.slotCount == count && QuickSlots.binding.Length == count && icons.Length == count && Labels().Count == expectedLabels,
                $"{what}: {count} slots, {count} icons, {expectedLabels} labels (got {QuickSlots.slotCount} slots, binding {QuickSlots.binding.Length}, {icons.Length} icons, {Labels().Count} labels)");
        }

        private static List<TextMeshProUGUI> Labels()
        {
            var labels = new List<TextMeshProUGUI>();
            uGUI_ItemIcon[] icons = Hud?.icons;
            if (icons == null)
            {
                return labels;
            }
            foreach (uGUI_ItemIcon icon in icons)
            {
                if (icon == null)
                {
                    continue;
                }
                foreach (Transform child in icon.transform)
                {
                    // Object.Destroy only takes effect at the end of the frame; skip what is on its way out.
                    if (child.name.StartsWith("QuickSlotText") && child.gameObject.activeSelf)
                    {
                        var text = child.GetComponent<TextMeshProUGUI>();
                        if (text != null)
                        {
                            labels.Add(text);
                        }
                    }
                }
            }
            return labels;
        }

        private static InventoryItem AnyInventoryItem() => Inventory.main.container.FirstOrDefault();

        private static bool IsEquippable(InventoryItem item)
        {
            TechType techType = item.techType;
#if SUBNAUTICA
            return TechData.GetEquipmentType(techType) == EquipmentType.Hand;
#else
            return CraftData.GetEquipmentType(techType) == EquipmentType.Hand;
#endif
        }

        private static string CustomLabelKeyForSlot6()
        {
#if SUBNAUTICA
            string binding = GameInput.GetBinding(GameInput.PrimaryDevice, QuickSlotsPlus.Slot6, GameInput.BindingSet.Primary);
            return binding == "None" ? null : binding;
#else
            KeyCode key = HotKeys.Get(6);
            return key == KeyCode.None ? null : uGUI.GetDisplayTextForBinding(GameInput.GetInputName(GameInput.GetKeyCodeAsInputName(key)));
#endif
        }

        private static string Describe(InventoryItem item) => item == null ? "empty" : item.techType.ToString();

        // Runs action with the file holding content (null: no file), then puts the user's file back.
        private IEnumerator WithFile(string path, string content, Action action)
        {
            string backup = ReadOrNull(path);
            try
            {
                WriteOrDelete(path, content);
                ItemHelper.Invalidate();
                LabelUtil.InvalidateCustomLabels();
                action?.Invoke();
            }
            catch (Exception ex)
            {
                Fail($"threw {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                WriteOrDelete(path, backup);
                ItemHelper.Invalidate();
                LabelUtil.InvalidateCustomLabels();
            }
            yield return null;
        }

        private static string ReadOrNull(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

        private static void WriteOrDelete(string path, string content)
        {
            if (content == null)
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            else
            {
                File.WriteAllText(path, content);
            }
        }

        // Steps through a test, turning an exception into a failure instead of stopping the run.
        private IEnumerator Guard(string name, IEnumerator test)
        {
            Log($"--- {name}");
            int errorsBefore = unityErrors.Count;
            while (true)
            {
                object current;
                try
                {
                    if (!test.MoveNext())
                    {
                        break;
                    }
                    current = test.Current;
                }
                catch (Exception ex)
                {
                    Fail($"{name} threw {ex}");
                    break;
                }
                yield return current;
            }

            var newErrors = unityErrors.Skip(errorsBefore).ToList();
            Check(newErrors.Count == 0, $"{name}: no errors or exceptions logged" +
                (newErrors.Count > 0 ? ":\n    " + string.Join("\n    ", newErrors.Take(5)) : ""));
        }

        private void OnUnityLog(string condition, string stackTrace, LogType type)
        {
            if ((type == LogType.Exception || type == LogType.Error) && !condition.Contains(Tag)
                && !condition.Contains("allowItems.json") && !condition.Contains("customLabels.json"))
            {
                unityErrors.Add($"{type}: {condition}");
            }
        }

        private void Time(string name, int calls, double budgetMs, Action action)
        {
            for (int i = 0; i < Math.Min(calls, 20); i++)
            {
                action();
            }
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < calls; i++)
            {
                action();
            }
            watch.Stop();
            Record(name, watch.Elapsed.TotalMilliseconds / calls, budgetMs);
        }

        private void Record(string name, double msPerCall, double budgetMs)
        {
            timings[name] = msPerCall;
            Check(msPerCall <= budgetMs, $"{name}: {msPerCall.ToString("0.0000", CultureInfo.InvariantCulture)} ms/call (budget {budgetMs} ms)");
        }

        private bool Check(bool ok, string what)
        {
            if (ok)
            {
                passed++;
                Log($"[PASS] {what}");
            }
            else
            {
                Fail(what);
            }
            return ok;
        }

        private void Fail(string what)
        {
            failed++;
            QuickSlotsPlus.logger.LogError($"{Tag} [FAIL] {what}");
        }

        private void Skip(string why)
        {
            skipped++;
            QuickSlotsPlus.logger.LogWarning($"{Tag} [SKIP] {why}");
        }

        private static void Warn(string what) => QuickSlotsPlus.logger.LogWarning($"{Tag} [WARN] {what}");

        private static void Log(string what) => QuickSlotsPlus.logger.LogInfo($"{Tag} {what}");

        private void Error(string what)
        {
            failed++;
            QuickSlotsPlus.logger.LogError($"{Tag} {what}");
            ErrorMessage.AddError($"QuickSlots+ self-test: {what}");
        }

        private void Finish()
        {
            try
            {
                snapshot?.RestoreAll();
                WritePerfCsv();
            }
            catch (Exception ex)
            {
                Fail($"restoring your settings threw {ex}. Restart the game before playing on.");
            }

            string summary = $"QuickSlots+ self-test: {passed} passed, {failed} failed, {skipped} skipped. Details in BepInEx/LogOutput.log";
            QuickSlotsPlus.logger.Log(failed > 0 ? BepInEx.Logging.LogLevel.Error : BepInEx.Logging.LogLevel.Message, $"{Tag} {summary}");
            ErrorMessage.AddMessage(summary);
            Running = false;
            Destroy(gameObject);
        }

        private void WritePerfCsv()
        {
            if (timings.Count == 0)
            {
                return;
            }

            string path = Path.Combine(Paths.BepInExRootPath, "QuickSlotsPlus-perf.csv");
            bool header = !File.Exists(path);
            using var writer = new StreamWriter(path, append: true);
            if (header)
            {
                writer.WriteLine("date,game,version,measurement,ms_per_call");
            }
            string date = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            foreach (var timing in timings)
            {
                writer.WriteLine($"{date},{Game},{QuickSlotsPlus.Version},\"{timing.Key}\",{timing.Value.ToString("0.000000", CultureInfo.InvariantCulture)}");
            }
            Log($"Timings appended to {path}");
        }

        private void OnDestroy()
        {
            Running = false;
        }

        /*
         * The user's settings, quickbar and files from before the run.
         */
        private sealed class Snapshot
        {
            private int slotCount;
            private bool disableBindToEmpty, showLabels, showLabelsWhilePiloting;
            private float labelSize, labelXpos, labelYpos;
#if BELOWZERO
            private Color color;
#endif
            private InventoryItem[] binding;
            private string allowItems, customLabels;

            public static Snapshot Take()
            {
                var options = Options;
                return new Snapshot
                {
                    slotCount = options.slotCount,
                    disableBindToEmpty = options.disableBindToEmpty,
                    showLabels = options.showLabels,
                    showLabelsWhilePiloting = options.showLabelsWhilePiloting,
                    labelSize = options.labelSize,
                    labelXpos = options.labelXpos,
                    labelYpos = options.labelYpos,
#if BELOWZERO
                    color = options.color,
#endif
                    binding = (InventoryItem[])Inventory.main.quickSlots.binding.Clone(),
                    allowItems = ReadOrNull(ItemHelper.FilePath),
                    customLabels = ReadOrNull(LabelUtil.CustomLabelsPath),
                };
            }

            public void RestoreBinding()
            {
                Inventory.main.quickSlots.binding = Core.Bindings.Resize(binding, Inventory.main.quickSlots.slotCount);
            }

            public void RestoreOptions()
            {
                var options = Options;
                options.slotCount = slotCount;
                options.disableBindToEmpty = disableBindToEmpty;
                options.showLabels = showLabels;
                options.showLabelsWhilePiloting = showLabelsWhilePiloting;
                options.labelSize = labelSize;
                options.labelXpos = labelXpos;
                options.labelYpos = labelYpos;
#if BELOWZERO
                options.color = color;
#endif
            }

            public void RestoreAll()
            {
                RestoreOptions();
                WriteOrDelete(ItemHelper.FilePath, allowItems);
                WriteOrDelete(LabelUtil.CustomLabelsPath, customLabels);
                ItemHelper.Invalidate();
                LabelUtil.InvalidateCustomLabels();

                Inventory.main.quickSlots.DeselectImmediate();
                QuickSlotsPlus.RedrawQuickSlots();
                Inventory.main.quickSlots.binding = Core.Bindings.Resize(binding, Inventory.main.quickSlots.slotCount);
            }
        }
    }
}
#endif
