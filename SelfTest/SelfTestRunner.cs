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
    public partial class SelfTestRunner : MonoBehaviour
    {
        public static bool Running { get; private set; }
        /*
         * Which tests to run, comma separated; null runs them all. Each part picks the tests whose
         * method (WheelVehicles, WheelOverlayPicker...) or description starts with it, so "Wheel"
         * picks every item wheel test and "WheelVehicles,WheelPadRelease" just those two.
         */
        internal string Only;

        /*
         * Save the game before the first test (tools\Run-SelfTest.ps1 does, by default): the save it
         * loaded is then the newest, at the top of the list, for the next run's X, X, Down, X, and it
         * is saved as it was loaded, before the tests move the player, spawn vehicles or teleport.
         */
        internal bool SaveFirst;

        private IEnumerator SaveGame()
        {
            if (IngameMenu.main == null || SaveLoadManager.main == null)
            {
                Log("Could not save first: no in-game menu yet.");
                yield break;
            }
            IngameMenu.main.SaveGame();
            var watch = Stopwatch.StartNew();
            // isSaving only comes on once the save has collected garbage and taken its screenshot.
            while (!SaveLoadManager.main.isSaving && watch.Elapsed.TotalSeconds < 15)
            {
                yield return null;
            }
            bool started = SaveLoadManager.main.isSaving;
            while (SaveLoadManager.main.isSaving && watch.Elapsed.TotalSeconds < 60)
            {
                yield return null;
            }
            yield return new WaitForSecondsRealtime(0.5f); // the menu closing after it
            Log(started
                ? $"Saved the game first ({watch.Elapsed.TotalSeconds:0.0} s), so it is the newest save to load next time."
                : "Could not save first: the save never started.");
        }

        private bool Picked(string description, Func<IEnumerator> test)
        {
            if (Only == null)
            {
                // Screenshot runs change the view and customLabels.json, and the reload test quits to the
                // menu, so they run only when asked for.
                return !description.StartsWith("Screenshots", StringComparison.Ordinal) && !description.StartsWith("Run by name", StringComparison.Ordinal);
            }
            foreach (string part in Only.Split(','))
            {
                string key = part.Trim();
                if (key.Length > 0 && (test.Method.Name.StartsWith(key, StringComparison.OrdinalIgnoreCase)
                    || description.StartsWith(key, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
            return false;
        }

        // Generous per-call budgets in milliseconds; they catch regressions, not slow PCs.
        private const double BudgetInputUpdateMs = 0.05;
        private const double BudgetPickSlotMs = 0.2;
#if BELOWZERO
        // Below Zero makes the same 20 labels in 10.9 ms (Subnautica 7.6 ms), on Nautilus pre.56 and pre.57
        // alike: its text objects are slower to create. A real slowdown still shows against 12.
        private const double BudgetDrawLabelsMs = 12;
#else
        private const double BudgetDrawLabelsMs = 10;
#endif
        private const double BudgetRedrawMs = 10;

        private const string Tag = "[SelfTest]";

        private int passed, failed, skipped;
        private readonly List<string> unityErrors = new();
        private readonly Dictionary<string, double> timings = new();

        private Snapshot snapshot;

        // Past this the run stops and says which test hung. It grows with the runs that passed (Core.RunTimeout).
        private double timeoutSeconds = Core.RunTimeout.Minimum;

        // A test that waits on the game (spawning, animations) allows itself this much more before the run times out.
        private void AllowMore(double seconds)
        {
            timeoutSeconds += seconds;
            Log($"    (allowing {seconds:0} s more for this test: timeout now {timeoutSeconds:0.0} s)");
        }
        private static string HistoryPath => Path.Combine(Paths.BepInExRootPath, "QuickSlotsPlus-selftest-runs.txt");
        private Stopwatch runWatch;
        private string currentTest = "(starting)";
        private bool finished;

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

                if (SaveFirst)
                {
                    yield return SaveGame();
                }
                snapshot = Snapshot.Take();
                timeoutSeconds = Core.RunTimeout.For(ReadHistory());
                runWatch = Stopwatch.StartNew();
                Log($"Starting on {Game} {QuickSlotsPlus.Version}, language {Language.main?.GetCurrentLanguage()}");
                // A stick that reads off-centre at rest (Below Zero's Automatic layout reads a PS5 pad's
                // triggers as the right stick; drift) moves the wheels' pointer under the tests.
                var (restLeft, restRight) = WheelInput.RawSticks();
                Log($"Input: {(GameInput.IsPrimaryDeviceGamepad() ? "controller" : "keyboard and mouse")}, sticks at rest {restLeft} {restRight}");
#if BELOWZERO
                Log($"Controllers: {string.Join(", ", Input.GetJoystickNames().Where(n => !string.IsNullOrEmpty(n)))}; layout {GameInput.GetChosenControllerLayout()}, in use {GameInput.GetControllerLayout()}");
#endif
                if (restLeft.magnitude > 0.1f || restRight.magnitude > 0.1f)
                {
                    Warn("a controller stick reads off-centre at rest: wheel pointer tests will fail. In Below Zero set Controller Layout to your pad's (PS5), or unplug it.");
                }

                var chosen = Tests().Where(t => Picked(t.Item1, t.Item2)).ToList();
                Log($"Tests (run one or more with tools\\Run-SelfTest.ps1 -Only <name>,<name>): {string.Join(", ", Tests().Select(t => t.Item2.Method.Name))}");
                if (Only != null && chosen.Count == 0)
                {
                    Fail($"no test matches -Only \"{Only}\"");
                }
                foreach (var (name, test) in chosen)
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
            yield return ("Rebinding a slot's key redraws its label", RebindLabels);
            yield return ("Keys 6-20 are off in a cutscene, as 1-5 are", CutsceneKeys);
            yield return ("Do Not Add New Items to Empty Slots on/off", BindToEmptyToggle);
            yield return ("allowItems.json: reserved, first-empty, comments, empty, malformed, deleted", AllowItemsFile);
#if SUBNAUTICA
            yield return ("Run by name (tools\\Run-SelfTest.ps1 -NewGame): the intro's fire extinguisher goes on the bar and in hand whatever the options and pins", IntroExtinguisher);
#endif
            yield return ("customLabels.json: override, malformed", CustomLabelsFile);
            yield return ("Translations for the current language", CurrentLanguage);
            yield return ("Performance", Performance);
            yield return ("No duplicate InputHandler after redraws", SingleInputHandler);
            yield return ("Item wheel: classic bar hidden, HUD shows the equipped item", WheelHud);
            yield return ("Item wheel: every HUD position and size", WheelHudLayouts);
            yield return ("Item wheel: previous/next skip empty slots, popup shows and fades", WheelPopup);
            yield return ("Item wheel: with nothing equipped, previous/next bring back the last item, else the first slot", WheelResume);
            yield return ("Item wheel: wheel lists filled slots only and equips the pointed one", WheelPick);
            yield return ("Item wheel: overlay opens, pauses per setting, never with the PDA", WheelOverlay);
            yield return ("Item wheel: overlay empty slot picks an inventory item", WheelOverlayPicker);
            yield return ("Item wheel: the sticks step through the item picker in order and wrap", WheelPickerStick);
            yield return ("Item wheel: open wheel takes the input, hides the crosshair, arrow and prompt", WheelOpenState);
            yield return ("Item wheel: controller quick select, letting the stick go, and the stick after closing", WheelPadRelease);
            yield return ("Item wheel: letting go of the quick wheel leaves the camera and the player still", WheelReleaseStill);
            yield return ("Item wheel: Esc closes the wheel and overlay, not into the pause menu", WheelEscape);
            yield return ("Item wheel: backdrops, sorting, crowding and the glow on the overlay", WheelRingLooks);
            yield return ("Item wheel: popup next side, button prompts and hotkey labels per position", WheelPopupPrompts);
            yield return ("Item wheel: previous/next slide briefly, hotkeys do not", WheelSwipe);
            yield return ("Item wheel: bottom-centre HUD moves the game's tool prompt under the compass", WheelUseText);
            yield return ("Item wheel: a hotkey on an empty slot does not flash its label", WheelEmptyHotkey);
            yield return ("Item wheel: equipping a different item shows the popup; putting it away does not", WheelEquipPopup);
            yield return ("Item wheel: the overlay's clear button empties the hovered slot", WheelClear);
            yield return ("Item wheel: controller tap steps, hold opens the wheel or overlay", WheelPadHold);
            yield return ("Item wheel: PDA hides the bar and binds through the wheel", WheelPdaAssign);
            yield return ("Item wheel: edge cases: no slots, nothing bound, one item, slots removed while open", WheelEdgeCases);
            yield return ("Item wheel: vehicles: in and out of a Seamoth, a Prawn Suit and the Snowfox", WheelVehicles);
            yield return ("Vehicles: the Slot 1 key selects a Seamoth's sonar and a click fires it, with the classic bar and the wheel", VehicleUpgrades);
            yield return ("Vehicles: every usable module's key and every Prawn arm's mouse button work in each vehicle, with the classic bar and the wheel", VehicleModules);
            yield return ("Item wheel: teleporting (Below Zero's Seatruck teleportation tool) and the hotkeys the game turns off", WheelTeleport);
            yield return ("Languages: German (long words), Japanese, then English: every string, the wheel, overlay and options fit", Languages);
            yield return ("Options rows: long captions wrap, tooltips follow the language, Below Zero keys show blank or the game's glyph", OptionRows);
            yield return ("Resolutions: 1280x720, 1920x1080 and 3840x2160 keep the wheel, overlay, HUD, popup and options the same size on screen", Resolutions);
            yield return ("Item wheel: classic style gives the bar back", WheelOff);
            yield return ("Classic bar: each hotkey label is centred on its icon, at a readable size, with custom labels in kanji", LabelsCentred);
            yield return ("Screenshots for the README and Nexus (run with -Only ReadmeShots)", ReadmeShots);
            yield return ("Screenshots: the README's main picture, in two halves (run with -Only HeroShot)", HeroShot);
            yield return ("Item wheel: performance", WheelPerformance);
            yield return ("Slot names: every read of QuickSlots.slotNames goes to the 20-long array", SlotNamesPatched);
            yield return ("Item wheel: no objects, textures or allocations pile up over redraws", WheelMemory);
            yield return ("Mixed input: a controller stick and the mouse at once redraw nothing, in both styles and with the wheel open", MixedInput);
            yield return ("Items: a held fish let go with the right mouse button empties its slot; the real Pin button pins it (classic bar in the PDA, overlay); caught again it goes back to its pinned slot", ItemDrop);
            yield return ("Reserved slots: the overlay's Pin writes allowItems.json, pins show, and an empty slot with none carried shows its item faint", PinnedSlots);
            yield return ("Run by name (-Only SaveReload; it restarts the game): items in random slots 1-20 and shuffled keys come back after saving and restarting", SaveReload);
            yield return ("Run by name (-Only Deaths; Survival, not saved after): suffocating and burning to death, then the bar holds only what is still carried and its keys work", Deaths);
            yield return ("Run by name: no objects pile up after quitting to the menu and loading again (-Only WheelReload)", WheelReload);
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

        /// <summary>Waits for the popup's short slide after a step, so positions are the final ones.</summary>
        private IEnumerator SwipeDone()
        {
            float until = UnityEngine.Time.unscaledTime + 1f;
            while (Wheel.Swiping && UnityEngine.Time.unscaledTime < until)
            {
                yield return null;
            }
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
            return TechData.GetEquipmentType(item.techType) == EquipmentType.Hand;
        }

        private static string CustomLabelKeyForSlot6()
        {
#if SUBNAUTICA
            string binding = GameInput.GetBinding(GameInput.PrimaryDevice, QuickSlotsPlus.Slot6, GameInput.BindingSet.Primary);
            return binding == "None" ? null : binding;
#else
            KeyCode key = HotKeys.Get(6);
            return key == KeyCode.None ? null : LabelUtil.KeyText(key);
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
            currentTest = name;
            double startedAt = runWatch?.Elapsed.TotalSeconds ?? 0;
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

            double took = (runWatch?.Elapsed.TotalSeconds ?? 0) - startedAt;
            Log($"    took {took.ToString("0.00", CultureInfo.InvariantCulture)} s");
            var newErrors = unityErrors.Skip(errorsBefore).ToList();
            // Not a check of its own when clean (it would only pad the pass count), a failure when not.
            if (newErrors.Count > 0)
            {
                Fail($"{name}: {newErrors.Count} errors or exceptions logged:\n    " + string.Join("\n    ", newErrors.Take(5)));
            }
        }

        private void OnUnityLog(string condition, string stackTrace, LogType type)
        {
            if ((type == LogType.Exception || type == LogType.Error) && !condition.Contains(Tag)
                && !condition.Contains("allowItems.json") && !condition.Contains("customLabels.json"))
            {
                // The game's own error reporting failing to reach its server (no network, or a gateway timeout).
                if (condition.StartsWith("HTTP/1.1 ") || condition.Contains("sending request to sentry"))
                {
                    Log($"    (not ours, ignored: {condition}, the game's error reporting)");
                    return;
                }
                if (KnownNoise(stackTrace))
                {
                    Log($"    (not ours, ignored: {condition} in {KnownNoiseIn(stackTrace)})");
                    return;
                }
                unityErrors.Add($"{type}: {condition}");
            }
        }

        // Other mods' errors the tests set off, which are not QuickSlots+'s to fix.
        private static readonly string[] Noise =
        {
            // Below Zero: Nautilus (1.0.0.56 here) throws while it adds its module support to a spawned Snowfox.
            "Nautilus.MonoBehaviours.HoverbikeModulesSupport.LazyInitialize",
            // Both games: on a language change Nautilus re-lays out the Choice rows of an options panel
            // that has closed (they are destroyed), and throws once per row (Languages sets this off).
            "Nautilus.Patchers.MainMenuPatcher.UpdateButtonPositions",
        };

        private static bool KnownNoise(string stackTrace) => KnownNoiseIn(stackTrace) != null;

        private static string KnownNoiseIn(string stackTrace) => stackTrace == null ? null : Noise.FirstOrDefault(stackTrace.Contains);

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

        /*
         * The timeout: a test waiting on something that never happens (a menu that does not open, a
         * frame count that never comes) would otherwise leave the run, and the user's settings, stuck.
         */
        private void Update()
        {
            if (finished || runWatch == null || runWatch.Elapsed.TotalSeconds <= timeoutSeconds)
            {
                return;
            }
            StopAllCoroutines();
            Application.logMessageReceived -= OnUnityLog;
            Fail($"timed out after {timeoutSeconds:0.0} s, in \"{currentTest}\"");
            Finish();
        }

        private void Finish()
        {
            if (finished)
            {
                return;
            }
            finished = true;
            try
            {
                snapshot?.RestoreAll();
                WritePerfCsv();
            }
            catch (Exception ex)
            {
                Fail($"restoring your settings threw {ex}. Restart the game before playing on.");
            }

            string took = runWatch != null ? $" in {runWatch.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s" : "";
            // Only full runs count towards the remembered run times the timeout grows with.
            if (runWatch != null && failed == 0 && Only == null)
            {
                try
                {
                    File.WriteAllText(HistoryPath, Core.RunTimeout.Add(ReadHistory(), runWatch.Elapsed.TotalSeconds));
                }
                catch (Exception ex)
                {
                    Log($"could not save the run time: {ex.Message}");
                }
            }
            if (runWatch != null)
            {
                took += $" (timeout {timeoutSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s)";
            }
            string part = Only != null ? $" (only \"{Only}\" tests)" : "";
            string summary = $"QuickSlots+ self-test: {passed} passed, {failed} failed, {skipped} skipped{took}{part}. Details in BepInEx/LogOutput.log";
            QuickSlotsPlus.logger.Log(failed > 0 ? BepInEx.Logging.LogLevel.Error : BepInEx.Logging.LogLevel.Message, $"{Tag} {summary}");
            ErrorMessage.AddMessage(summary);
            WheelCone.Rippling = true; // in case a wheel test stopped part way
            WheelInput.SticksForTest = null;
            WheelInput.PadForTest = null;
            Patches.FakeButtons.Clear();
            Patches.GameInput_GetLookDelta_Patch.LookForTest = null;
            Patches.GameInput_GetMoveDirection_Patch.MoveForTest = null;
            ItemWheel.StickLatch.Clear();
            Running = false;
            Destroy(gameObject);
        }

        private static List<double> ReadHistory()
        {
            try
            {
                return File.Exists(HistoryPath) ? Core.RunTimeout.Parse(File.ReadAllText(HistoryPath)) : new List<double>();
            }
            catch (Exception)
            {
                return new List<double>();
            }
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
            WheelCone.Rippling = true; // in case a wheel test stopped part way
            WheelInput.SticksForTest = null;
            WheelInput.PadForTest = null;
            Patches.GameInput_GetLookDelta_Patch.LookForTest = null;
            Patches.GameInput_GetMoveDirection_Patch.MoveForTest = null;
            ItemWheel.StickLatch.Clear();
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
            private int quickbarStyle, hudPosition, overlayPause;
            private bool wheelShowLabels;
            private float hudIconSize, hudPopupSeconds, wheelDeadZone;
            private int wheelBackdrop;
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
                    quickbarStyle = options.quickbarStyle,
                    hudPosition = options.hudPosition,
                    overlayPause = options.overlayPause,
                    wheelShowLabels = options.wheelShowLabels,
                    hudIconSize = options.hudIconSize,
                    hudPopupSeconds = options.hudPopupSeconds,
                    wheelDeadZone = options.wheelDeadZone,
                    wheelBackdrop = options.wheelBackdrop,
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
                options.quickbarStyle = quickbarStyle;
                options.hudPosition = hudPosition;
                options.overlayPause = overlayPause;
                options.wheelShowLabels = wheelShowLabels;
                options.hudIconSize = hudIconSize;
                options.hudPopupSeconds = hudPopupSeconds;
                options.wheelDeadZone = wheelDeadZone;
                options.wheelBackdrop = wheelBackdrop;
                if (ItemWheel.Instance != null)
                {
                    ItemWheel.Instance.HoldForTest = false;
                }
                ItemWheel.Instance?.CloseWheel(false);
                ItemWheel.Instance?.Overlay?.Close();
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
