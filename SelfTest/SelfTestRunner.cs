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
    public class SelfTestRunner : MonoBehaviour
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
        private const double BudgetDrawLabelsMs = 10;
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
            yield return ("Do Not Add New Items to Empty Slots on/off", BindToEmptyToggle);
            yield return ("allowItems.json: reserved, first-empty, comments, empty, malformed, deleted", AllowItemsFile);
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
            yield return ("Item wheel: open wheel takes the input, hides the crosshair, arrow and prompt", WheelOpenState);
            yield return ("Item wheel: controller quick select, letting the stick go, and the stick after closing", WheelPadRelease);
            yield return ("Item wheel: Esc closes the wheel and overlay, not into the pause menu", WheelEscape);
            yield return ("Item wheel: backdrops, sorting, crowding and the glow on the overlay", WheelRingLooks);
            yield return ("Item wheel: popup next side, button prompts and hotkey labels per position", WheelPopupPrompts);
            yield return ("Item wheel: selection mode option", WheelSelectOption);
            yield return ("Item wheel: previous/next slide briefly, hotkeys do not", WheelSwipe);
            yield return ("Item wheel: bottom-centre HUD moves the game's tool prompt under the compass", WheelUseText);
            yield return ("Item wheel: a hotkey on an empty slot does not flash its label", WheelEmptyHotkey);
            yield return ("Item wheel: the overlay's clear button empties the hovered slot", WheelClear);
            yield return ("Item wheel: controller tap steps, hold opens the wheel or overlay", WheelPadHold);
            yield return ("Item wheel: PDA hides the bar and binds through the wheel", WheelPdaAssign);
            yield return ("Item wheel: edge cases: no slots, nothing bound, one item, slots removed while open", WheelEdgeCases);
            yield return ("Item wheel: vehicles: in and out of a Seamoth, a Prawn Suit and the Snowfox", WheelVehicles);
            yield return ("Item wheel: teleporting (Below Zero's Seatruck teleportation tool) and the hotkeys the game turns off", WheelTeleport);
            yield return ("Languages: German (long words), Japanese, then English: every string, the wheel, overlay and options fit", Languages);
            yield return ("Resolutions: 1280x720, 1920x1080 and 3840x2160 keep the wheel, overlay, HUD, popup and options the same size on screen", Resolutions);
            yield return ("Item wheel: classic style gives the bar back", WheelOff);
            yield return ("Classic bar: each hotkey label is centred on its icon, at a readable size, with custom labels in kanji", LabelsCentred);
            yield return ("Screenshots for the README and Nexus (run with -Only ReadmeShots)", ReadmeShots);
            yield return ("Screenshots: the README's main picture, in two halves (run with -Only HeroShot)", HeroShot);
            yield return ("Item wheel: performance", WheelPerformance);
            yield return ("Slot names: every read of QuickSlots.slotNames goes to the 20-long array", SlotNamesPatched);
            yield return ("Item wheel: no objects, textures or allocations pile up over redraws", WheelMemory);
            yield return ("Run by name: no objects pile up after quitting to the menu and loading again (-Only WheelReload)", WheelReload);
        }

        // ---------------------------------------------------------------- item wheel

        private const double BudgetWheelUpdateMs = 0.2;
        // The glow's mesh is refilled every frame it shows, for the ripple: a few hundred vertices.
        private const double BudgetGlowMeshMs = 0.25;

        private static ItemWheel Wheel => ItemWheel.Instance;

        // Puts tools on slots 1, 3, 5 and 8 of a 10-slot bar, leaving the rest empty. Returns false (and
        // skips) when the inventory has fewer than 4 tools.
        private bool SetUpWheelBar(out int[] filled)
        {
            filled = new[] { 0, 2, 4, 7 };
            Options.slotCount = 10;
            Options.quickbarStyle = (int)Core.QuickbarStyle.ItemWheel;
            // Tests that need the other mode set it; the player's own choice must not change the results.
            Options.wheelSelect = (int)Core.WheelSelectMode.QuickRelease;
            Options.wheelBackdrop = (int)Core.WheelBackdrop.Dark;
            QuickSlotsPlus.RedrawQuickSlots();
            List<InventoryItem> tools = Inventory.main.container.Where(item => item.item != null && IsEquippable(item)).Take(4).ToList();
            if (tools.Count < 4)
            {
                Skip("Fewer than 4 tools in the inventory (knife, scanner, flashlight...). Carry 4 to test the item wheel.");
                return false;
            }
            QuickSlots.DeselectImmediate();
            for (int i = 0; i < 10; i++)
            {
                QuickSlots.Unbind(i);
            }
            for (int i = 0; i < 4; i++)
            {
                QuickSlots.Bind(filled[i], tools[i]);
            }
            return true;
        }

        private IEnumerator WheelHud()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(3);
            if (!Check(Wheel != null, "ItemWheel is on the quickbar HUD"))
            {
                yield break;
            }
            CanvasGroup group = Hud.GetComponent<CanvasGroup>();
            Check(Wheel.BarHidden && group != null && group.alpha == 0f, $"classic bar hidden (alpha {group?.alpha})");
            Check(Wheel.HudSlot == -1, $"nothing equipped: HUD shows no slot (got {Wheel.HudSlot + 1})");
            Check(!Wheel.HudIcon.Active, "nothing equipped: no HUD icon at all");

            QuickSlots.Select(filled[1]);
            yield return Frames(3);
            Check(Wheel.HudSlot == filled[1], $"HUD shows slot {filled[1] + 1} once it is equipped (got {Wheel.HudSlot + 1})");
            Check(Wheel.HudIcon.Active, "the HUD icon shows once something is equipped");
            QuickSlots.DeselectImmediate();
        }

        private IEnumerator WheelHudLayouts()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            QuickSlots.Select(filled[0]);
            foreach (Core.HudPosition position in Enum.GetValues(typeof(Core.HudPosition)))
            {
                foreach (float size in new[] { 40f, 88f, 160f })
                {
                    Options.hudPosition = (int)position;
                    Options.hudIconSize = size;
                    yield return Redraw();
                    Wheel.Step(1);
                    yield return SwipeDone();
                    // In the full-screen root's own space, so it holds whatever the canvas scaling is.
                    RectTransform root = Wheel.Root;
                    var corners = new Vector3[4];
                    var off = new List<string>();
                    int icons = 0;
                    foreach (RectTransform rect in root.GetComponentsInChildren<RectTransform>())
                    {
                        if (!(rect.name.StartsWith("Popup") && rect.name != "Popup" || rect.name == "Equipped"))
                        {
                            continue;
                        }
                        icons++;
                        rect.GetWorldCorners(corners);
                        Vector3 centre = root.InverseTransformPoint((corners[0] + corners[2]) / 2f);
                        if (!root.rect.Contains(centre))
                        {
                            off.Add($"{rect.name} at {centre}");
                        }
                    }
                    Check(off.Count == 0 && icons >= 2, $"{position}, size {size}: HUD icon and {icons - 1} popup icons on screen" +
                        (off.Count > 0 ? $"; off screen {string.Join(", ", off)} (root {root.rect})" : ""));
                }
            }
            QuickSlots.DeselectImmediate();
        }

        private IEnumerator WheelPopup()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            Options.hudPopupSeconds = 0.5f;
            yield return Redraw();
            // Start on the first slot (with nothing out, a step brings back the last item: WheelResume).
            QuickSlots.Select(filled[0]);
            yield return Frames(3);

            int[] expected = { filled[1], filled[2], filled[3], filled[0] }; // wraps past the end
            foreach (int slot in expected)
            {
                Wheel.Step(1);
                yield return Frames(2);
                Check(ItemWheel.CurrentSlot(QuickSlots) == slot, $"next goes to slot {slot + 1} (got {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            }
            Wheel.Step(-1);
            yield return Frames(2);
            Check(ItemWheel.CurrentSlot(QuickSlots) == filled[3], $"previous wraps back to slot {filled[3] + 1} (got {ItemWheel.CurrentSlot(QuickSlots) + 1})");

            Check(Wheel.PopupAlpha == 1f, $"popup shown after previous/next (alpha {Wheel.PopupAlpha})");
            Check(Wheel.PopupSlots.Count == 4 && Wheel.PopupSlots.All(slot => Array.IndexOf(filled, slot) >= 0),
                $"popup holds the 4 filled slots (got {string.Join(",", Wheel.PopupSlots.Select(s => s + 1))})");
            float start = UnityEngine.Time.unscaledTime;
            while (UnityEngine.Time.unscaledTime - start < 0.75f)
            {
                yield return null;
            }
            Check(Wheel.PopupAlpha > 0f && Wheel.PopupAlpha < 1f, $"popup fading 0.25 s after its time (alpha {Wheel.PopupAlpha})");
            while (UnityEngine.Time.unscaledTime - start < 1.2f)
            {
                yield return null;
            }
            Check(Wheel.PopupAlpha == 0f, $"popup gone after time + fade (alpha {Wheel.PopupAlpha})");
            QuickSlots.DeselectImmediate();
        }

        private IEnumerator WheelPick()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(2);
            if (!Check(Wheel.OpenWheel(), "wheel opens"))
            {
                yield break;
            }
            Check(Wheel.WheelSlots.SequenceEqual(filled), $"wheel holds slots {string.Join(",", filled.Select(s => s + 1))} (got {string.Join(",", Wheel.WheelSlots.Select(s => s + 1))})");
            Check(!MainCameraControl.main.mouseLookEnabled, "camera look is off while the wheel is open");

            for (int i = 0; i < filled.Length; i++)
            {
                var (x, y) = Wheel.WheelPosition(i);
                Wheel.SetPointer(x, y);
                Check(Wheel.HoveredSlot == filled[i], $"pointing at wheel item {i} hovers slot {filled[i] + 1} (got {Wheel.HoveredSlot + 1})");
            }
            Wheel.SetPointer(0f, 0f);
            Check(Wheel.HoveredSlot == -1, "centre of the wheel hovers nothing");

            var (px, py) = Wheel.WheelPosition(2);
            Wheel.SetPointer(px, py);
            Wheel.CloseWheel(true);
            yield return Frames(30);
            Check(ItemWheel.CurrentSlot(QuickSlots) == filled[2], $"closing on slot {filled[2] + 1} equips it (got {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            Check(MainCameraControl.main.mouseLookEnabled, "camera look is back after closing");

            Wheel.OpenWheel();
            Wheel.SetPointer(0f, 0f);
            Wheel.CloseWheel(true);
            yield return Frames(5);
            Check(ItemWheel.CurrentSlot(QuickSlots) == filled[2], "closing on the centre keeps the equipped item");

            QuickSlots.DeselectImmediate();
            for (int i = 0; i < 10; i++)
            {
                QuickSlots.Unbind(i);
            }
            Check(!Wheel.OpenWheel() && !Wheel.WheelOpen, "with nothing on the bar the wheel does not open");
        }

        private IEnumerator WheelOverlay()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(2);
            bool pdaPause = MiscSettings.pdaPause;
            try
            {
                foreach (var (setting, pda, paused) in new[] {
                    (Core.OverlayPause.SameAsPda, false, false), (Core.OverlayPause.SameAsPda, true, true),
                    (Core.OverlayPause.Always, false, true), (Core.OverlayPause.Never, true, false) })
                {
                    Options.overlayPause = (int)setting;
                    MiscSettings.pdaPause = pda;
                    if (!Check(Wheel.OpenOverlay(), $"overlay opens ({setting}, PDA pause {pda})"))
                    {
                        continue;
                    }
                    yield return null;
                    Check(Wheel.Overlay.Paused == paused && UWE.FreezeTime.Contains(QuickSlotOverlay.PauseId) == paused,
                        $"{setting} with PDA pause {pda}: paused {paused} (got {Wheel.Overlay.Paused})");
                    Check(FPSInputModule.current.lastGroup == Wheel.Overlay, "overlay has the input");
                    Wheel.Overlay.Close();
                    yield return null;
                    Check(!UWE.FreezeTime.Contains(QuickSlotOverlay.PauseId), "closing unpauses");
                }
            }
            finally
            {
                MiscSettings.pdaPause = pdaPause;
            }

            // Opening the PDA closes the overlay; the overlay won't open over the PDA.
            Wheel.OpenOverlay();
            yield return null;
            PDA pdaObject = Player.main.GetPDA();
            pdaObject.Open();
            yield return Frames(5);
            Check(!Wheel.Overlay.IsOpen, "opening the PDA closes the overlay");
            Check(!Wheel.OpenOverlay(), "the overlay does not open while the PDA is open");
            pdaObject.Close();
            yield return Frames(40);

            // Choosing a filled slot equips it and closes the overlay.
            Wheel.OpenOverlay();
            yield return null;
            Wheel.Overlay.Choose(filled[3]);
            yield return Frames(30);
            Check(!Wheel.Overlay.IsOpen && ItemWheel.CurrentSlot(QuickSlots) == filled[3],
                $"choosing slot {filled[3] + 1} equips it and closes (open {Wheel.Overlay.IsOpen}, equipped {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            QuickSlots.DeselectImmediate();
        }

        private IEnumerator WheelOverlayPicker()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            QuickSlots.Unbind(filled[3]); // frees one tool to pick
            yield return Frames(2);
            Wheel.OpenOverlay();
            yield return null;
            Wheel.Overlay.Choose(1); // slot 2 is empty
            if (!Check(Wheel.Overlay.PickingFor == 1 && Wheel.Overlay.PickerItems.Count > 0,
                $"choosing empty slot 2 lists bindable items (picking for {Wheel.Overlay.PickingFor + 1}, {Wheel.Overlay.PickerItems.Count} items)"))
            {
                Wheel.Overlay.Close();
                yield break;
            }
            Check(Wheel.Overlay.PickerItems.All(item => QuickSlots.GetSlotByItem(item) < 0), "the picker lists only items not on the bar");
            yield return null;
            CheckTextsApart(Wheel.Overlay, "the picker");
            // Drawn over the backdrop, with both backdrops: the blur one once hid the items.
            foreach (Core.WheelBackdrop look in new[] { Core.WheelBackdrop.Dark, Core.WheelBackdrop.Blur })
            {
                Transform backdrop = Wheel.Overlay.Ring.Root.Find(look == Core.WheelBackdrop.Blur ? "BlurMask" : "Backdrop");
                Transform firstPick = Wheel.Overlay.Ring.Root.Find("Pick0");
                Check(backdrop != null && firstPick != null && firstPick.gameObject.activeInHierarchy && firstPick.GetSiblingIndex() > backdrop.GetSiblingIndex(),
                    $"the picker's items are drawn over the {look} backdrop");
            }
            Check(Wheel.Overlay.Ring.BackdropIsBox, $"the picker sits in a rounded box, not the ring's disc ({Wheel.Overlay.Ring.BackdropDrawnBox.x:0}x{Wheel.Overlay.Ring.BackdropDrawnBox.y:0} px)");

            // With keyboard and mouse the cursor shows and is free to move, the item under it is hovered,
            // and a click picks it; a click between items does nothing.
            int picks = Wheel.Overlay.PickerItems.Count;
            InventoryItem picked = Wheel.Overlay.PickerItems[picks > 1 ? 1 : 0];
            GameInput.Device device = SetDevice(GameInput.Device.Keyboard);
            try
            {
                var target = (RectTransform)Wheel.Overlay.Ring.Root.Find(picks > 1 ? "Pick1" : "Pick0");
                WheelRing.MouseForTest = target.anchoredPosition + new Vector2(10f, -8f);
                yield return Frames(2);
                Check(!Wheel.Overlay.Ring.CursorHidden && !UWE.Utils.lockCursor, "the cursor shows in the item picker, unlocked");
                Check(Wheel.Overlay.Hovered == (picks > 1 ? 1 : 0),
                    $"the mouse over an item hovers it (hovered {Wheel.Overlay.Hovered})");
                WheelRing.MouseForTest = new Vector2(5000f, 5000f);
                yield return Frames(2);
                Check(Wheel.Overlay.Hovered == (picks > 1 ? 1 : 0), "off the items, the last item hovered stays");
                WheelInput.SubmitForTest = true;
                yield return Frames(2);
                Check(Wheel.Overlay.PickingFor == 1 && QuickSlots.binding[1] == null, "a click between items picks nothing");
#if SUBNAUTICA
                // The real mouse, moved onto the item: the screen-to-ring maths, which the test position skips.
                WheelRing.MouseForTest = null;
                Vector2 screen = Wheel.Overlay.Ring.ScreenPointOf(target);
                UnityEngine.InputSystem.Mouse.current?.WarpCursorPosition(screen);
                yield return Frames(4);
                Log($"    mouse at {Input.mousePosition.x:0},{Input.mousePosition.y:0} (sent {screen.x:0},{screen.y:0}): ring {Wheel.Overlay.Ring.MouseInRing()}, item at {target.anchoredPosition}");
#else
                WheelRing.MouseForTest = target.anchoredPosition;
                yield return Frames(2);
#endif
                Check(Wheel.Overlay.PickerItems.IndexOf(picked) == Wheel.Overlay.Hovered, $"the mouse (the real one in Subnautica) over the item hovers it (hovered {Wheel.Overlay.Hovered})");
                WheelInput.SubmitForTest = true;
                yield return Frames(2);
            }
            finally
            {
                WheelRing.MouseForTest = null;
                WheelInput.SubmitForTest = false;
                SetDevice(device);
            }
            Check(QuickSlots.binding[1] == picked && Wheel.Overlay.IsOpen && Wheel.Overlay.PickingFor == -1,
                $"clicking binds {Describe(picked)} to slot 2 and goes back to the slots (got {Describe(QuickSlots.binding[1])})");
            yield return null;
            Check(!Wheel.Overlay.Ring.BackdropIsBox, "back on the slots, the disc again");
            yield return Frames(2);
            Check(Wheel.Overlay.Ring.CursorHidden, "back on the slots, the cursor is hidden again");
            CheckTextsApart(Wheel.Overlay, "the overlay's slots");
            Wheel.Overlay.Close();
            yield return Frames(2);
            Check(UWE.Utils.lockCursor, "closed, the cursor is locked to the world again");
        }

        // Makes the game take device as the one last used (keyboard and mouse, or a pad); returns the one before.
        private static GameInput.Device SetDevice(GameInput.Device device)
        {
#if SUBNAUTICA
            if (!(GameInput.input is GameInputSystem system))
            {
                return device;
            }
            GameInput.Device was = system.lastDevice;
            system.lastDevice = device;
#else
            GameInput.Device was = GameInput.lastDevice;
            GameInput.lastDevice = device;
#endif
            return was;
        }

        // The hovered icon's ring, background and item share one centre.
        private void CheckRingCentred(WheelIcon icon, string where)
        {
            var parts = icon.PartCentres().ToList();
            foreach (var part in parts)
            {
                Log($"    {where} part {part.name}: off {part.offset.x:0.0},{part.offset.y:0.0} size {part.size.x:0}x{part.size.y:0}");
            }
            float worst = parts.Count == 0 ? 0f : parts.Max(p => p.offset.magnitude);
            Check(icon.RingOn && worst < 1f, $"{where}: the ring and the icon share a centre (worst part {worst:0.0} px off)");
        }

        /*
         * Points at each corner of the hovered item's cone in turn, a few px in from its sides and its
         * inner or outer end, and samples the glow there: the light comes from that corner, so it is
         * the brightest of the four and clearly lit, and a few px outside the cone next to it there is
         * nothing.
         */
        private IEnumerator CheckGlow(WheelRing ring, string where)
        {
            const float px = 4f;
            WheelCone cone = ring.PointerView.Cone;
            int hovered = ring.Hovered;
            float inner = cone.Inner + px, outer = cone.Outer - px;
            // A cone distance back to the pointer distance that lights it (ConeGlow.Reach the other way).
            float PointerAt(float reach) => ring.DeadZoneRadius + (reach - cone.Inner) / (cone.Outer - cone.Inner) * (ring.Radius - ring.DeadZoneRadius);
            float SideAngle(float distance, int sign, float extra) => cone.Centre + sign * (cone.HalfWidth - (px - extra) / distance * Mathf.Rad2Deg);
            var corners = new (float angle, float distance, string name)[]
            {
                (SideAngle(inner, -1, 0f), inner, "inner clockwise"), (SideAngle(inner, 1, 0f), inner, "inner anticlockwise"),
                (SideAngle(outer, -1, 0f), outer, "outer clockwise"), (SideAngle(outer, 1, 0f), outer, "outer anticlockwise"),
            };
            for (int k = 0; k < corners.Length; k++)
            {
                var (angle, distance, name) = corners[k];
                float d = PointerAt(distance), radians = angle * Mathf.Deg2Rad;
                ring.SetPointer(new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * d);
                yield return null;
                float[] alphas = corners.Select(c => cone.AlphaAt(c.angle, c.distance)).ToArray();
                int sign = k % 2 == 0 ? -1 : 1;
                float endOutside = k < 2 ? cone.AlphaAt(angle, cone.Inner - px) : cone.AlphaAt(angle, cone.Outer + px);
                float sideOutside = cone.AlphaAt(SideAngle(distance, sign, 2f * px), distance);
                string values = string.Join("/", alphas.Select(a => a.ToString("0.00", CultureInfo.InvariantCulture)));
                bool brightest = alphas[k] > 0.5f * cone.color.a && alphas.Where((a, i) => i != k).All(a => a < alphas[k] - 0.05f);
                Check(ring.Hovered == hovered && brightest,
                    $"{where}: pointing at the cone's {name} corner lights it most (corners {values})");
                Check(endOutside == 0f && sideOutside == 0f,
                    $"{where}: and {px} px past that corner's end and side there is no glow ({endOutside:0.00}, {sideOutside:0.00})");
            }
        }

        /*
         * Inside the dead zone: nothing hovered, no cone, and the same glow in the centre disc instead,
         * lit from where the pointer is (towards the item along, then the very middle) and gone a few px
         * past the disc's edge.
         */
        private IEnumerator CheckCentreGlow(WheelRing ring, Vector2 along, string where)
        {
            const float px = 4f;
            WheelCone disc = ring.PointerView.CentreGlow;
            float deadZone = ring.DeadZoneRadius;
            float towards = Core.WheelRules.ArrowAngle(along.x, along.y);
            ring.SetPointer(along * deadZone * 0.6f);
            yield return null;
            float near = disc.AlphaAt(towards, deadZone * 0.6f), far = disc.AlphaAt(towards + 180f, deadZone * 0.6f);
            Check(ring.Hovered < 0 && !ring.PointerView.ConeShown && ring.PointerView.CentreShown && Mathf.Abs(disc.Outer - deadZone) < 0.5f,
                $"{where}: inside the dead zone nothing is hovered, and the glow moves into a centre circle of radius {disc.Outer:0} px instead of a cone");
            float nameBottom = ring.NameRect.anchoredPosition.y - ring.NameRect.rect.height * ring.NameRect.pivot.y;
            if (ring.NameAboveRing)
            {
                Check(nameBottom >= ring.BackdropRadius, $"{where}: the item name sits above the whole ring (its bottom {nameBottom:0} px up, backdrop {ring.BackdropRadius:0} px)");
            }
            else
            {
                Check(nameBottom > deadZone, $"{where}: the item name sits above the centre circle (its bottom {nameBottom:0} px up, circle {deadZone:0} px)");
            }
            WheelCircleLine line = ring.PointerView.CentreLine;
            Check(line.gameObject.activeInHierarchy && Mathf.Abs(line.Radius - deadZone) < 0.5f && line.color.a < 0.5f,
                $"{where}: a faint circle marks the centre circle's edge ({line.Radius:0} px, alpha {line.color.a:0.00})");
            WheelCone cone = ring.PointerView.Cone;
            Check(near > 0.5f * disc.color.a && near > far + 0.1f && Mathf.Abs(disc.LightLength - (cone.Outer - cone.Inner)) < 0.5f,
                $"{where}: the centre circle is lit where the pointer is in it ({near:0.00} there, {far:0.00} opposite), by a light as big as the cone's");
            ring.SetPointer(Vector2.zero);
            yield return null;
            float middle = disc.AlphaAt(90f, 0f), outside = disc.AlphaAt(towards, deadZone + px);
            Check(middle > 0.9f * disc.color.a && disc.EmitterDistance < 0.5f && disc.AlphaAt(towards, deadZone - px) < middle && outside == 0f,
                $"{where}: centred, it is lit in the very middle ({middle:0.00}), dimmer towards its edge and dark {px} px past it");
        }

        /*
         * The ripple: with the pointer half way out, the glow at one spot of the cone rises and falls
         * over a couple of seconds, never above the still glow there; refilling the cone's mesh each
         * frame stays cheap.
         */
        private IEnumerator CheckRipple(WheelRing ring, Vector2 along)
        {
            WheelCone glow = ring.PointerView.Cone;
            float half = (ring.DeadZoneRadius + ring.Radius) / 2f;
            ring.SetPointer(along * half);
            yield return null;
            float angle = Core.WheelRules.ArrowAngle(along.x, along.y), at = glow.EmitterDistance;
            float still = glow.AlphaAt(angle, at);
            WheelCone.Rippling = true;
            float low = 1f, high = 0f, firstTime = -1f;
            var stepWatch = System.Diagnostics.Stopwatch.StartNew();
            while (stepWatch.Elapsed.TotalSeconds < 2.5)
            {
                yield return null;
                ring.SetPointer(along * half);
                float a = glow.AlphaAt(angle, at);
                low = Mathf.Min(low, a);
                high = Mathf.Max(high, a);
                firstTime = firstTime < 0f ? glow.RippleTime : firstTime;
            }
            Check(glow.RippleTime > firstTime && high - low > 0.05f && high <= still + 1e-4f && low >= still * (1f - Core.GlowRipple.Depth) - 1e-4f,
                $"the glow ripples slowly: {low:0.00}-{high:0.00} at one spot over 2.5 s (still {still:0.00})");
            var vh = new UnityEngine.UI.VertexHelper();
            Time("refilling the rippling cone's mesh", 500, BudgetGlowMeshMs, () => glow.FillForTest(vh));
            ring.SetPointer(Vector2.zero);
            yield return null;
            Time("refilling the rippling centre circle's mesh", 500, BudgetGlowMeshMs, () => ring.PointerView.CentreGlow.FillForTest(vh));
            vh.Dispose();
        }

        // Where text is drawn, in the overlay's own space: its glyphs, not its box.
        private static Rect DrawnRect(TMPro.TextMeshProUGUI text, Transform space)
        {
            text.ForceMeshUpdate();
            Bounds b = text.textBounds;
            Vector3 min = space.InverseTransformPoint(text.rectTransform.TransformPoint(b.min));
            Vector3 max = space.InverseTransformPoint(text.rectTransform.TransformPoint(b.max));
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        // The title, the item name and the button prompt never overlap, and the name stays inside the backdrop.
        private void CheckTextsApart(QuickSlotOverlay overlay, string where)
        {
            Transform space = overlay.Ring.Root;
            var texts = new[] { ("title", overlay.TitleText), ("name", overlay.Ring.NameText), ("prompt", overlay.Ring.PromptLabel) }
                .Where(t => t.Item2 != null && t.Item2.gameObject.activeInHierarchy && !string.IsNullOrEmpty(t.Item2.text))
                .Select(t => (t.Item1, DrawnRect(t.Item2, space))).ToList();
            var clashes = new List<string>();
            for (int i = 0; i < texts.Count; i++)
            {
                for (int j = i + 1; j < texts.Count; j++)
                {
                    if (texts[i].Item2.Overlaps(texts[j].Item2))
                    {
                        clashes.Add($"{texts[i].Item1}/{texts[j].Item1}");
                    }
                }
            }
            string layout = string.Join(", ", texts.Select(t => $"{t.Item1} {t.Item2.yMin:0}..{t.Item2.yMax:0}"));
            Check(clashes.Count == 0, $"{where}: no text overlaps another ({layout}{(clashes.Count > 0 ? "; overlapping " + string.Join(", ", clashes) : "")})");
            var name = texts.FirstOrDefault(t => t.Item1 == "name");
            if (name.Item1 != null)
            {
                float edge = overlay.Ring.BackdropRadius;
                if (overlay.Ring.BackdropIsBox)
                {
                    Check(name.Item2.yMin > -edge && name.Item2.yMax < edge, $"{where}: the name is inside the picker's box ({name.Item2.yMin:0}..{name.Item2.yMax:0}, edge {edge:0})");
                }
                else
                {
                    Check(name.Item2.yMin >= edge, $"{where}: the name is above the ring, as on the wheels ({name.Item2.yMin:0}..{name.Item2.yMax:0}, backdrop {edge:0})");
                    Check(overlay.TitleText == null || string.IsNullOrEmpty(overlay.TitleText.text), $"{where}: no title over the slot ring (\"{overlay.TitleText?.text}\")");
                }
            }
        }

        // The backdrop is drawn the size the ring says, round its icons' labels with the padding to spare.
        private void CheckBackdrop(WheelRing ring, string where)
        {
            float expected = Core.RingLayout.BackdropRadius(ring.Radius);
            Check(Mathf.Abs(ring.BackdropRadius - expected) < 0.5f && Mathf.Abs(ring.BackdropDrawnSize / 2f - expected - 4f) < 0.5f,
                $"{where}: the backdrop is drawn {Core.RingLayout.BackdropPadding} px past the labels ({ring.BackdropDrawnSize / 2f:0} px incl. its fade, expected {expected:0})");
        }

        // The cursor stays hidden and locked every frame for a while, not just the first (it used to flicker).
        private IEnumerator CheckCursorHidden(WheelRing ring, string where)
        {
            bool hidden = true;
            for (int i = 0; i < 15; i++)
            {
                yield return null;
                hidden &= !Cursor.visible && Cursor.lockState == CursorLockMode.Locked;
            }
            Check(ring.CursorHidden && hidden, $"{where}: the cursor stays hidden and still for 15 frames");
        }

        private IEnumerator WheelOpenState()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(2);
            Wheel.HoldForTest = true; // as if the wheel button were held down
            if (!Check(Wheel.OpenWheel(), "wheel opens"))
            {
                Wheel.HoldForTest = false;
                yield break;
            }
            yield return null;
            Check(Wheel.WheelOpen, "the wheel stays open while its button is held");
            Check(Wheel.InputBlocked && !AvatarInputHandler.main.IsEnabled(), "the open wheel holds the input stack: the player neither moves nor uses the tool");
            Check(Wheel.CrosshairHidden, "the crosshair is hidden while the wheel is open");
            Check(Wheel.Ring.PromptText.Contains(Language.main.Get("Close")), $"the wheel shows a close prompt (\"{Wheel.Ring.PromptText}\")");

            // Off to one side of the item, still in its sector: the glow fills the item's whole cone,
            // centred on the item, not a spot following the pointer.
            int count = Wheel.WheelSlots.Count;
            WheelRing quickRing = Wheel.Ring;
            WheelCone glow = quickRing.PointerView.Cone;
            float itemDegrees = Core.WheelGeometry.AngleOf(1, count);
            float off = itemDegrees + 120f / count;
            Wheel.SetPointer(Mathf.Cos(off * Mathf.Deg2Rad) * 200f, Mathf.Sin(off * Mathf.Deg2Rad) * 200f);
            yield return null;
            Check(Wheel.HoveredSlot == Wheel.WheelSlots[1] && Mathf.Abs(Mathf.DeltaAngle(glow.Centre, itemDegrees)) < 0.5f
                && Mathf.Approximately(glow.HalfWidth, Core.ConeGlow.HalfWidth(count)),
                $"pointing off to one side of item 2, the glow fills its cone ({glow.Centre:0} +-{glow.HalfWidth:0} degrees, item at {itemDegrees:0})");
            Check(!float.IsNaN(quickRing.PointerView.EdgeAngles.first) && quickRing.PointerView.CentreLine.gameObject.activeInHierarchy
                && Mathf.Abs(quickRing.PointerView.CentreLine.Radius - quickRing.DeadZoneRadius) < 0.5f,
                "faint lines mark the hovered item's sector, and a faint circle the dead zone's edge");
            CheckRingCentred(quickRing.Icons[1], "quick select");
            WheelCone.Rippling = false; // the glow's shape first, then the ripple through it

            // The cone always spans the dead zone's edge to the backdrop's; its light sits where the
            // pointer is: half way out along it at half way to the ring, at its outer end at the ring.
            float glowEnd = quickRing.BackdropRadius - Core.ConeGlow.EdgeGap;
            float itemAngle = itemDegrees * Mathf.Deg2Rad;
            Vector2 along = new(Mathf.Cos(itemAngle), Mathf.Sin(itemAngle));
            Wheel.SetPointer(along.x * (quickRing.DeadZoneRadius + quickRing.Radius) / 2f, along.y * (quickRing.DeadZoneRadius + quickRing.Radius) / 2f);
            yield return null;
            float halfGlow = (quickRing.DeadZoneRadius + glowEnd) / 2f;
            Check(Mathf.Abs(glow.Inner - quickRing.DeadZoneRadius) < 0.5f && Mathf.Abs(glow.Outer - glowEnd) < 0.5f && Mathf.Abs(glow.EmitterDistance - halfGlow) < 0.5f,
                $"half way out, the cone spans {glow.Inner:0}-{glow.Outer:0} px and is lit from half way along it ({glow.EmitterDistance:0} vs {halfGlow:0} px)");
            Check(glow.AlphaAt(itemDegrees, halfGlow) > glow.AlphaAt(itemDegrees, glow.Inner + 4f) && glow.AlphaAt(itemDegrees, halfGlow) > glow.AlphaAt(itemDegrees, glow.Outer - 4f),
                "and is brighter there than at either end of its centre line");
            Wheel.SetPointer(along.x * quickRing.Radius, along.y * quickRing.Radius);
            yield return null;
            Check(Mathf.Abs(glow.EmitterDistance - glowEnd) < 0.5f, $"at the ring, it is lit from the backdrop's edge ({glow.EmitterDistance:0} vs {glowEnd:0} px)");
            yield return CheckGlow(quickRing, "quick select");

            yield return CheckCentreGlow(quickRing, along, "quick select");
            yield return CheckRipple(quickRing, along);

            Options.wheelDeadZone = 200;
            float most = WheelInput.StickDeadZone;
            Options.wheelDeadZone = 0;
            float least = WheelInput.StickDeadZone;
            Options.wheelDeadZone = 40;
            Check(Mathf.Approximately(most, 0.9f) && Mathf.Approximately(least, 0.05f), $"the Stick Dead Zone option is held to 5-90% ({least:0.00}-{most:0.00})");

            Wheel.HoldForTest = false;
            yield return null;
            Check(!Wheel.WheelOpen, "letting go of the wheel button closes it (quick select)");
            Wheel.CloseWheel(false);
            yield return Frames(3);
            Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), "closing gives the input back to the player");
            Check(!Wheel.CrosshairHidden, "closing shows the crosshair again");
            QuickSlots.DeselectImmediate();
        }

        /*
         * Quick select with a controller (the sticks fed in by the test): letting the stick go puts
         * the pointer back in the middle, so letting go of the wheel button then selects nothing;
         * holding a direction and letting go of the button equips that item. The stick still held
         * out after that moves neither the player nor the camera until it is let go or turned 45°.
         */
        private IEnumerator WheelPadRelease()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            Options.wheelSelect = (int)Core.WheelSelectMode.QuickRelease;
            QuickSlots.Select(filled[0]);
            yield return Frames(2);
            try
            {
                Wheel.HoldForTest = true;
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                Check(Wheel.OpenWheel(), "the wheel opens for the controller");
                yield return Frames(2);
                int count = Wheel.WheelSlots.Count;
                float item = Core.WheelGeometry.AngleOf(1, count) * Mathf.Deg2Rad;
                Vector2 towards = new(Mathf.Cos(item), Mathf.Sin(item));
                WheelInput.SticksForTest = (Vector2.zero, towards * 0.95f);
                yield return Frames(2);
                Check(Wheel.HoveredSlot == Wheel.WheelSlots[1], $"the right stick towards item 2 hovers it (hovered slot {Wheel.HoveredSlot + 1})");
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                yield return Frames(3);
                Check(Wheel.HoveredSlot < 0 && Wheel.Ring.Pointer == Vector2.zero && Wheel.Ring.PointerView.CentreShown,
                    $"letting the stick go puts the pointer back in the middle, on nothing (hovered slot {Wheel.HoveredSlot + 1})");
                Wheel.HoldForTest = false;
                yield return Frames(2);
                Check(!Wheel.WheelOpen && ItemWheel.CurrentSlot(QuickSlots) == filled[0] && !ItemWheel.StickLatch.Latched,
                    $"then letting go of the wheel button selects nothing (still slot {ItemWheel.CurrentSlot(QuickSlots) + 1}), and no stick is held back");

                // Holding a direction and letting go of the button selects it.
                Wheel.HoldForTest = true;
                Wheel.OpenWheel();
                yield return Frames(2);
                WheelInput.SticksForTest = (Vector2.zero, towards * 0.95f);
                yield return Frames(2);
                Wheel.HoldForTest = false;
                yield return Frames(2);
                Check(!Wheel.WheelOpen && ItemWheel.CurrentSlot(QuickSlots) == Wheel.WheelSlots[1],
                    $"letting go of the button with the stick held towards item 2 equips it (slot {ItemWheel.CurrentSlot(QuickSlots) + 1})");
                Check(ItemWheel.StickLatch.Blocks(false) && GameInput.GetLookDelta() == Vector2.zero,
                    "and the right stick, still held, does not turn the camera");
                // A little further round, still under 45 degrees: still held back.
                float nearly = item + 30f * Mathf.Deg2Rad;
                WheelInput.SticksForTest = (Vector2.zero, new Vector2(Mathf.Cos(nearly), Mathf.Sin(nearly)) * 0.95f);
                yield return Frames(2);
                Check(ItemWheel.StickLatch.Blocks(false), "turned 30 degrees it is still held back");
                float away = item + 60f * Mathf.Deg2Rad;
                WheelInput.SticksForTest = (Vector2.zero, new Vector2(Mathf.Cos(away), Mathf.Sin(away)) * 0.95f);
                yield return Frames(2);
                Check(!ItemWheel.StickLatch.Latched, "turned 60 degrees the camera has it back");

                // The left stick likewise for walking, given back once it is let go.
                QuickSlots.Select(filled[0]);
                Wheel.HoldForTest = true;
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                Wheel.OpenWheel();
                yield return Frames(2);
                WheelInput.SticksForTest = (towards * 0.95f, Vector2.zero);
                yield return Frames(2);
                Wheel.HoldForTest = false;
                yield return Frames(2);
                Check(ItemWheel.StickLatch.Blocks(true) && GameInput.GetMoveDirection() == Vector3.zero, "aimed with the left stick, it does not walk the player once the wheel closes");
                // Let go, it springs back past the middle: still held through that, given back once it rests.
                WheelInput.SticksForTest = (-towards * 0.3f, Vector2.zero);
                yield return Frames(2);
                Check(ItemWheel.StickLatch.Blocks(true), "springing back past the middle it is still held back (no snapback)");
                WheelInput.SticksForTest = (Vector2.zero, Vector2.zero);
                yield return new WaitForSecondsRealtime(Core.StickLatch.RestSeconds + 0.1f);
                Check(!ItemWheel.StickLatch.Latched, "resting in the middle, the player has it back");
            }
            finally
            {
                Wheel.HoldForTest = false;
                WheelInput.SticksForTest = null;
                ItemWheel.StickLatch.Clear();
                Wheel.CloseWheel(false);
            }
        }

        /*
         * Spawns each vehicle next to the player (the game's own "spawn" command), gets in, checks the
         * vehicle's own bar is back and the wheel is off, gets out, checks the wheel is back on the
         * player's bar with the same item, and removes the vehicle again.
         */
        private IEnumerator WheelVehicles()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            // Spawning and the enter and exit animations take real time: up to about 15 s a vehicle.
            AllowMore(40);
            yield return ToOpenWater();
            QuickSlots.Select(filled[1]);
            yield return Frames(3);
#if SUBNAUTICA
            string[] vehicles = { "seamoth", "exosuit" };
#else
            string[] vehicles = { "exosuit" }; // Below Zero has no Seamoth; its Seatruck is not a Vehicle
#endif
            foreach (string kind in vehicles)
            {
                var before = new HashSet<Vehicle>(Object.FindObjectsOfType<Vehicle>());
                DevConsole.SendConsoleCommand("spawn " + kind);
                Vehicle vehicle = null;
                for (float waited = 0f; waited < 10f && vehicle == null; waited += 0.25f)
                {
                    yield return new WaitForSecondsRealtime(0.25f);
                    vehicle = Object.FindObjectsOfType<Vehicle>().FirstOrDefault(v => !before.Contains(v));
                }
                if (!Check(vehicle != null, $"{kind}: spawned next to the player"))
                {
                    continue;
                }
                yield return new WaitForSecondsRealtime(1f);
                vehicle.OnHandClick(Player.main.guiHand);
                for (float waited = 0f; waited < 6f && Player.main.GetVehicle() != vehicle; waited += 0.25f)
                {
                    yield return new WaitForSecondsRealtime(0.25f);
                }
                yield return new WaitForSecondsRealtime(1.5f);
                bool inside = Player.main.GetVehicle() == vehicle;
                Check(inside, $"{kind}: the player gets in");
                if (inside)
                {
                    CanvasGroup group = Hud.GetComponent<CanvasGroup>();
                    Check(!Wheel.BarHidden && (group == null || group.alpha == 1f), $"{kind}: inside, the vehicle's own bar shows (alpha {group?.alpha})");
                    Wheel.HoldForTest = true;
                    Check(!Wheel.OpenWheel() && !Wheel.WheelOpen, $"{kind}: inside, the wheel does not open");
                    Wheel.HoldForTest = false;
                    Check(!Wheel.OpenOverlay() && !Wheel.Overlay.IsOpen, $"{kind}: nor the overlay");
                    Player.main.TryEject();
                    for (float waited = 0f; waited < 6f && Player.main.GetMode() != Player.Mode.Normal; waited += 0.25f)
                    {
                        yield return new WaitForSecondsRealtime(0.25f);
                    }
                    yield return new WaitForSecondsRealtime(1f);
                    Check(Player.main.GetMode() == Player.Mode.Normal && Player.main.GetVehicle() == null, $"{kind}: the player gets out");
                    Check(Wheel.BarHidden && Wheel.HudSlot == ItemWheel.CurrentSlot(QuickSlots),
                        $"{kind}: out again, the wheel's HUD is back on the player's bar (HUD slot {Wheel.HudSlot + 1}, equipped {ItemWheel.CurrentSlot(QuickSlots) + 1})");
                    Wheel.HoldForTest = true;
                    Check(Wheel.OpenWheel(), $"{kind}: and the wheel opens again");
                    Wheel.HoldForTest = false;
                    Wheel.CloseWheel(false);
                    yield return Frames(2);
                    Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), $"{kind}: with the input the player's");
                }
                Object.Destroy(vehicle.gameObject);
                yield return Frames(2);
            }
#if BELOWZERO
            yield return Snowfox();
#endif
        }

        /*
         * Somewhere a vehicle can be spawned and driven: a player in a base or a sub (the test saves'
         * usual spot) is moved out into open water first. Below Zero: beside the Seatruck, which is in
         * water; else above the drop pod. Subnautica: under the lifepod. The save was made before the
         * tests, so the next load is back where the player was.
         */
        private IEnumerator ToOpenWater()
        {
            Player player = Player.main;
            if (!player.IsInside() && player.IsUnderwater())
            {
                yield break;
            }
            Vector3? to = null;
#if BELOWZERO
            SeaTruckMotor truck = SeaTruckCab();
            if (truck != null)
            {
                to = truck.transform.position + truck.transform.right * 15f;
            }
            else if (Object.FindObjectOfType<LifepodDrop>() is LifepodDrop pod)
            {
                to = pod.transform.position + Vector3.up * 3f + pod.transform.forward * 10f;
            }
            player.ExitCurrentInterior();
#else
            if (EscapePod.main != null)
            {
                to = EscapePod.main.transform.position + Vector3.down * 8f;
            }
            player.SetCurrentSub(null);
#endif
            if (to == null)
            {
                Log("    no Seatruck, drop pod or lifepod to move out to: vehicles spawn where the player is");
                yield break;
            }
            player.SetPosition(to.Value);
            Log($"    moved the player out to open water at {to.Value}");
            yield return new WaitForSecondsRealtime(2f);
        }

#if BELOWZERO
        // The Seatruck's front cab, or null.
        private static SeaTruckMotor SeaTruckCab() =>
            Object.FindObjectsOfType<SeaTruckMotor>().FirstOrDefault(m => m.truckSegment != null && m.truckSegment.isMainCab);

        // The Snowfox has no quick slots of its own: riding it, the wheel stays off; off it, it is back.
        private IEnumerator Snowfox()
        {
            var before = new HashSet<Hoverbike>(Object.FindObjectsOfType<Hoverbike>());
            DevConsole.SendConsoleCommand("spawn hoverbike");
            Hoverbike bike = null;
            for (float waited = 0f; waited < 10f && bike == null; waited += 0.25f)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                bike = Object.FindObjectsOfType<Hoverbike>().FirstOrDefault(b => !before.Contains(b));
            }
            if (!Check(bike != null, "Snowfox: spawned next to the player"))
            {
                yield break;
            }
            yield return new WaitForSecondsRealtime(1f);
            bike.EnterVehicle();
            yield return new WaitForSecondsRealtime(1.5f);
            Check(Player.main.inHovercraft, $"Snowfox: the player gets on (mode {Player.main.GetMode()})");
            Wheel.HoldForTest = true;
            Check(!Wheel.OpenWheel() && !Wheel.WheelOpen && !Wheel.OpenOverlay(), "Snowfox: riding it, neither the wheel nor the overlay opens");
            Wheel.HoldForTest = false;
            Check(!Wheel.BarHidden, "Snowfox: and the wheel HUD gives the bar back, as the game shows it");
            bike.ExitVehicle();
            yield return new WaitForSecondsRealtime(1.5f);
            Check(!Player.main.inHovercraft && Player.main.GetMode() == Player.Mode.Normal, "Snowfox: the player gets off");
            Check(Wheel.BarHidden, "Snowfox: off it, the wheel HUD is back");
            Wheel.HoldForTest = true;
            Check(Wheel.OpenWheel(), "Snowfox: and the wheel opens again");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(2);
            Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), "Snowfox: with the input the player's");
            Object.Destroy(bike.gameObject);
            yield return Frames(2);
        }
#endif

        /*
         * What TeleportationTool does to the player and the quickbar, step by step (OnToolActionStart,
         * MovePlayer, then Player.CompleteTeleportation), without the Seatruck and its teleporter
         * module it needs to really go. The game turns the hotkeys off on Inventory.main.quickSlots at
         * the start and on again on whatever object is there at the end; death does the same.
         */
        private IEnumerator WheelTeleport()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            InventoryItem tool = null;
#if BELOWZERO
            tool = Inventory.main.container.FirstOrDefault(i => i.techType == TechType.TeleportationTool);
            if (tool == null)
            {
                DevConsole.SendConsoleCommand("item TeleportationTool");
                yield return new WaitForSecondsRealtime(0.5f);
                tool = Inventory.main.container.FirstOrDefault(i => i.techType == TechType.TeleportationTool);
            }
            Check(tool != null, "the Seatruck teleportation tool is in the inventory");
#endif
            if (tool == null)
            {
                tool = QuickSlots.binding[filled[1]];
            }
            QuickSlots.Bind(1, tool);
            QuickSlots.Select(1);
            yield return Frames(3);
            Wheel.HoldForTest = true;
            Check(Wheel.OpenWheel(), "the wheel is open when the teleport starts");

            // OnToolActionStart.
            Player player = Player.main;
            player.forceCinematicMode = true;
            player.playerController.SetEnabled(false);
            Inventory.main.quickSlots.SetIgnoreHotkeyInput(true);
            player.GetPDA().SetIgnorePDAInput(true);
            try
            {
                yield return Frames(2);
                Check(!Wheel.WheelOpen, "the teleport closes the open wheel");
                Check(!Wheel.OpenWheel() && !Wheel.OpenOverlay() && !Wheel.Overlay.IsOpen, "and neither the wheel nor the overlay opens while teleporting");
                int equipped = ItemWheel.CurrentSlot(QuickSlots);
                QuickSlots.SlotNext();
                QuickSlots.SlotKeyDown(0);
                yield return null;
                Check(ItemWheel.CurrentSlot(QuickSlots) == equipped, $"previous/next and the hotkeys do nothing while teleporting (slot {ItemWheel.CurrentSlot(QuickSlots) + 1}, was {equipped + 1})");

                // A redraw in the middle (an option changed, a key rebound) must keep the hotkeys off.
                yield return Redraw();
                Check(Inventory.main.quickSlots.ignoreHotkeyInput, "a redraw while teleporting keeps the game's hotkeys off");
                QuickSlots.SlotKeyDown(0);
                yield return null;
                Check(ItemWheel.CurrentSlot(QuickSlots) != 0, "so a hotkey after the redraw still does nothing");

                // MovePlayer: the tool goes back in the inventory.
#if BELOWZERO
                Inventory.main.ReturnHeld();
#else
                QuickSlots.DeselectImmediate();
#endif
                yield return Frames(2);
                Check(ItemWheel.CurrentSlot(QuickSlots) == -1, $"the tool put away (slot {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            }
            finally
            {
                Wheel.HoldForTest = false;
                // Player.CompleteTeleportation, without the teleport effects.
                Inventory.main.quickSlots.SetIgnoreHotkeyInput(false);
                player.GetPDA().SetIgnorePDAInput(false);
                player.playerController.inputEnabled = true;
                player.cinematicModeActive = false;
                player.playerController.SetEnabled(true);
            }
            yield return Frames(2);
            // The HUD is hidden while the player is in cinematic mode, and shows the bar again after.
            Check(Wheel.HudSlot == -1, $"after the teleport the HUD shows nothing equipped (HUD slot {Wheel.HudSlot + 1})");
            Check(QuickSlots.binding[1] == tool, "the tool keeps its slot");
            Wheel.HoldForTest = true;
            Check(Wheel.OpenWheel(), "after the teleport the wheel opens again");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(3);
            QuickSlots.SlotKeyDown(1);
            yield return Frames(3);
            Check(ItemWheel.CurrentSlot(QuickSlots) == 1 && Wheel.HudSlot == 1,
                $"and the hotkeys work again (slot {ItemWheel.CurrentSlot(QuickSlots) + 1}, HUD {Wheel.HudSlot + 1}; input {AvatarInputHandler.main.IsEnabled()}, mode {Player.main.GetMode()}, hotkeys off {QuickSlots.ignoreHotkeyInput}, cinematic {Player.main.cinematicModeActive})");
            Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), "with the input the player's");
#if BELOWZERO
            yield return RealTeleport(tool);
#endif
        }

#if BELOWZERO
        /*
         * The real thing, when the save has a Seatruck with a built, powered teleportation module:
         * the tool's own action, the warp into the Seatruck, then the Seatruck's pilot seat (its own
         * quick slots on the bar, the wheel off) and back up again.
         */
        private IEnumerator RealTeleport(InventoryItem tool)
        {
            SeaTruckTeleporter teleporter = SeaTruckTeleporter.teleporters.FirstOrDefault(t => t != null && t.isPowered && t.isConstructed);
            if (teleporter == null)
            {
                Skip("No Seatruck with a powered teleportation module in this save: the real teleport is not tested (the steps above are).");
                yield break;
            }
            AllowMore(45);
            // Select toggles: only when the tool is not out already.
            if (ItemWheel.CurrentSlot(QuickSlots) != QuickSlots.GetSlotByItem(tool))
            {
                QuickSlots.Select(QuickSlots.GetSlotByItem(tool));
            }
            yield return new WaitForSecondsRealtime(1.5f); // drawn, so the tool is ready to use
            var held = Inventory.main.GetHeldTool() as TeleportationTool;
            if (!Check(held != null, $"the teleportation tool is in hand ({Inventory.main.GetHeldTool()?.GetType().Name ?? "nothing"})"))
            {
                yield break;
            }
            held.OnToolActionStart();
            yield return new WaitForSecondsRealtime(0.5f);
            Check(QuickSlots.ignoreHotkeyInput && !Wheel.OpenWheel() && !Wheel.OpenOverlay(), "real teleport: the game has the hotkeys off, and the wheel and overlay do not open");
            var watch = Stopwatch.StartNew();
            while ((Player.main.cinematicModeActive || QuickSlots.ignoreHotkeyInput) && watch.Elapsed.TotalSeconds < 30)
            {
                yield return new WaitForSecondsRealtime(0.25f);
            }
            yield return new WaitForSecondsRealtime(1f);
            Check(!Player.main.cinematicModeActive && !QuickSlots.ignoreHotkeyInput,
                $"real teleport: finished after {watch.Elapsed.TotalSeconds:0.0} s, hotkeys back on");
            Check(Player.main.IsInside() && Player.main.GetMode() == Player.Mode.Normal, "real teleport: the player is in the Seatruck, on foot");
            Check(Wheel.BarHidden && Wheel.HudSlot == ItemWheel.CurrentSlot(QuickSlots),
                $"real teleport: the wheel HUD is on (HUD slot {Wheel.HudSlot + 1}, equipped {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            Wheel.HoldForTest = true;
            Check(Wheel.OpenWheel(), "real teleport: the wheel opens in the Seatruck");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(3);
            QuickSlots.SlotKeyDown(QuickSlots.GetSlotByItem(tool));
            yield return Frames(3);
            Check(ItemWheel.CurrentSlot(QuickSlots) == QuickSlots.GetSlotByItem(tool), "real teleport: a hotkey equips again");

            SeaTruckMotor motor = SeaTruckCab();
            if (!Check(motor != null, "the Seatruck's cab is found"))
            {
                yield break;
            }
            motor.StartPiloting();
            yield return new WaitForSecondsRealtime(1.5f);
            Check(!ReferenceEquals(Hud.target, QuickSlots) && !Wheel.BarHidden, "Seatruck: piloting, the bar shows the Seatruck's own modules, not the wheel");
            Wheel.HoldForTest = true;
            Check(!Wheel.OpenWheel() && !Wheel.OpenOverlay(), "Seatruck: piloting, neither the wheel nor the overlay opens");
            Wheel.HoldForTest = false;
            motor.SetPiloting(false);
            yield return new WaitForSecondsRealtime(1.5f);
            Check(Player.main.GetMode() == Player.Mode.Normal && Wheel.BarHidden, $"Seatruck: out of the seat, the wheel HUD is back (mode {Player.main.GetMode()})");
            // Sitting down puts the tool away, and with nothing equipped the HUD draws no icon (by design).
            int equipped = ItemWheel.CurrentSlot(QuickSlots);
            Check(Wheel.HudIcon.Active == (equipped >= 0), $"Seatruck: the HUD icon is drawn exactly when something is equipped (equipped {equipped + 1}, icon {(Wheel.HudIcon.Active ? "drawn" : "hidden")})");
            int toolSlot = QuickSlots.GetSlotByItem(tool);
            if (equipped != toolSlot)
            {
                QuickSlots.SlotKeyDown(toolSlot);
            }
            yield return Frames(3);
            Check(Wheel.HudIcon.Active && Wheel.HudSlot == toolSlot, $"Seatruck: equipping after standing up draws the HUD icon again (HUD slot {Wheel.HudSlot + 1}, icon {(Wheel.HudIcon.Active ? "drawn" : "hidden")})");
            Wheel.HoldForTest = true;
            Check(Wheel.OpenWheel(), "Seatruck: and the wheel opens again");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(2);
            Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), "Seatruck: with the input the player's");
        }
#endif

        private IEnumerator WheelResume()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            foreach (int direction in new[] { 1, -1 })
            {
                QuickSlots.Select(filled[2]);
                yield return Frames(3);
                QuickSlots.DeselectImmediate();
                yield return Frames(3);
                Wheel.Step(direction);
                yield return Frames(3);
                Check(ItemWheel.CurrentSlot(QuickSlots) == filled[2],
                    $"{(direction > 0 ? "next" : "previous")} after putting it away brings back slot {filled[2] + 1} (on {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            }

            // The last item moved to another slot: it is found there.
            InventoryItem last = QuickSlots.binding[filled[2]];
            QuickSlots.DeselectImmediate();
            QuickSlots.Bind(1, last);
            yield return Frames(2);
            Wheel.Step(1);
            yield return Frames(3);
            Check(ItemWheel.CurrentSlot(QuickSlots) == 1, $"moved to slot 2, the last item is brought back from there (on {ItemWheel.CurrentSlot(QuickSlots) + 1})");

            // Taken off the bar: the first filled slot.
            QuickSlots.DeselectImmediate();
            QuickSlots.Unbind(1);
            yield return Frames(2);
            Wheel.Step(-1);
            yield return Frames(3);
            Check(ItemWheel.CurrentSlot(QuickSlots) == filled[0], $"taken off the bar, previous equips the first filled slot {filled[0] + 1} (on {ItemWheel.CurrentSlot(QuickSlots) + 1})");
        }

        private IEnumerator WheelEdgeCases()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            InventoryItem tool = QuickSlots.binding[filled[1]];

            // No slots at all.
            Options.slotCount = 0;
            yield return Redraw();
            yield return Frames(2);
            Check(!Wheel.OpenWheel() && !Wheel.WheelOpen, "0 slots: the wheel does not open");
            Wheel.Step(1);
            yield return null;
            Check(Wheel.HudSlot == -1 && Wheel.PopupAlpha == 0f, $"0 slots: previous/next do nothing, no HUD icon and no popup (HUD slot {Wheel.HudSlot + 1}, popup {Wheel.PopupAlpha:0.00})");
            Wheel.OpenOverlay();
            yield return null;
            Check(!Wheel.Overlay.IsOpen && !Wheel.InputBlocked, "0 slots: the overlay does not open either, and the input stays the player's");
            Wheel.Overlay.Close();

            // Slots, but nothing bound to them.
            Options.slotCount = 10;
            yield return Redraw();
            QuickSlots.DeselectImmediate();
            for (int i = 0; i < 10; i++)
            {
                QuickSlots.Unbind(i);
            }
            yield return Frames(2);
            Check(!Wheel.OpenWheel(), "nothing bound: the wheel (filled slots only) does not open");
            Wheel.Step(1);
            Wheel.Step(-1);
            yield return null;
            Check(Wheel.HudSlot == -1 && ItemWheel.CurrentSlot(QuickSlots) < 0, "nothing bound: previous/next equip nothing");
            Check(Wheel.OpenOverlay() && Wheel.Overlay.IsOpen && Wheel.Overlay.Ring.Count == 10,
                $"nothing bound: the overlay still opens with every empty slot, to fill them ({Wheel.Overlay.Ring.Count} slots)");
            Wheel.Overlay.Close();
            yield return null;

            // A single item.
            QuickSlots.Bind(4, tool);
            QuickSlots.Select(4);
            yield return Frames(3);
            Wheel.HoldForTest = true;
            Check(Wheel.OpenWheel() && Wheel.WheelSlots.Count == 1 && Wheel.WheelSlots[0] == 4, $"one item: the wheel opens with just it ({Wheel.WheelSlots.Count} items)");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return null;
            Wheel.Step(1);
            yield return null;
            Check(ItemWheel.CurrentSlot(QuickSlots) == 4 && Wheel.HudSlot == 4, $"one item: next stays on it (slot {ItemWheel.CurrentSlot(QuickSlots) + 1})");

            // Slots taken away while the wheel, then the overlay, is open.
            if (!SetUpWheelBar(out filled))
            {
                yield break;
            }
            yield return Frames(2);
            Wheel.HoldForTest = true;
            Wheel.OpenWheel();
            yield return null;
            Options.slotCount = 3;
            yield return Redraw();
            yield return Frames(2);
            Check(Wheel.WheelSlots.All(s => s < 3) || !Wheel.WheelOpen, $"down to 3 slots with the wheel open: it shows none of the removed ones (wheel {(Wheel.WheelOpen ? "open" : "closed")})");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(2);
            Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), "and closing it gives the input back");
            Options.slotCount = 10;
            yield return Redraw();
            Wheel.OpenOverlay();
            yield return null;
            Options.slotCount = 2;
            yield return Redraw();
            yield return Frames(2);
            Check(!Wheel.Overlay.IsOpen || Wheel.Overlay.Ring.Count == 2, $"down to 2 slots with the overlay open: it shows only those ({(Wheel.Overlay.IsOpen ? Wheel.Overlay.Ring.Count + " slots" : "closed")})");
            Wheel.Overlay.Close();
            yield return Frames(2);
            Check(!Wheel.InputBlocked && AvatarInputHandler.main.IsEnabled(), "and closing it gives the input back");
        }

        private IEnumerator WheelEscape()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(2);
            Wheel.OpenWheel();
            IngameMenu.main.Open();
            yield return Frames(2);
            Check(!Wheel.WheelOpen && !IngameMenu.main.selected, "Esc with the wheel open closes the wheel and no pause menu opens");

            Wheel.OpenOverlay();
            yield return null;
            IngameMenu.main.Open();
            yield return Frames(2);
            Check(!Wheel.Overlay.IsOpen && !IngameMenu.main.selected, "Esc with the overlay open closes the overlay and no pause menu opens");
            if (IngameMenu.main.selected)
            {
                IngameMenu.main.Close();
            }
        }

        private IEnumerator WheelRingLooks()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(2);
            Wheel.OpenWheel();
            yield return null;
            CheckBackdrop(Wheel.Ring, "quick select");
            Canvas wheelCanvas = Wheel.Ring.Canvas;
            uGUI_Pings pings = UnityEngine.Object.FindObjectOfType<uGUI_Pings>();
            Canvas pingsCanvas = pings != null ? pings.GetComponentInParent<Canvas>() : null;
            Check(wheelCanvas != null && wheelCanvas.overrideSorting && pingsCanvas != null && WheelRing.SortsAbove(wheelCanvas, pingsCanvas),
                $"quick select sorts above the compass markers ({wheelCanvas?.sortingLayerName} {wheelCanvas?.sortingOrder} vs {pingsCanvas?.name} {pingsCanvas?.sortingLayerName} {pingsCanvas?.sortingOrder})");

            // The blur backdrop: the screen behind, captured the frame the wheel opens.
            Wheel.CloseWheel(false);
            Options.wheelBackdrop = (int)Core.WheelBackdrop.Blur;
            Wheel.OpenWheel();
            yield return Frames(3);
            var blurImage = Wheel.Ring.Root.GetComponentsInChildren<UnityEngine.UI.RawImage>(true).FirstOrDefault();
            Check(Wheel.Ring.Blurred && blurImage != null && blurImage.texture != null && Wheel.Ring.Root.GetComponent<CanvasGroup>().alpha == 1f,
                "the blur backdrop shows the screen behind, blurred, once captured");
            Wheel.CloseWheel(false);
            Options.wheelBackdrop = (int)Core.WheelBackdrop.Dark;
            Wheel.OpenWheel();
            yield return null;
            Check(!Wheel.Ring.Blurred && Wheel.Ring.DarkShown, "and the dark disc is back with the option");
            Wheel.CloseWheel(false);

            Wheel.OpenOverlay();
            yield return null;
            QuickSlotOverlay overlay = Wheel.Overlay;
            CheckBackdrop(overlay.Ring, "overlay");
            Check(overlay.GetComponent<UnityEngine.UI.Image>().color.a == 0f, "the overlay does not dim the screen: its click catcher is clear");
            // No crowding: even with every slot, hovered icons do not touch and the prompt stays on screen.
            int count = QuickSlots.slotCount;
            WheelRing overlayRing = overlay.Ring;
            float apart = 2f * overlayRing.Radius * Mathf.Sin(Mathf.PI / count);
            Canvas root = overlayRing.Root.GetComponentInParent<Canvas>().rootCanvas;
            float half = ((RectTransform)root.transform).rect.height / 2f;
            Check(apart >= WheelRing.HoveredSize && overlayRing.BackdropRadius + Core.RingLayout.PromptGap <= half,
                $"{count} slots: neighbours {apart:0} px apart (hovered icons {WheelRing.HoveredSize:0} px), backdrop {overlayRing.BackdropRadius:0} of {half:0} px");
            bool oneText = true;
            for (int i = 0; i < count; i++)
            {
                oneText &= overlay.CellTextCount(i) == 1;
            }
            Check(oneText, "each overlay slot has its hotkey label only, no separate slot number");
            overlay.HoverForTest(1);
            yield return Frames(2);
            CheckRingCentred(overlayRing.Icons[1], "overlay");
            WheelCone overlayGlow = overlayRing.PointerView.Cone;
            float overlayEnd = overlayRing.BackdropRadius - Core.ConeGlow.EdgeGap;
            Check(overlayRing.PointerView.Visible && Mathf.Abs(overlayGlow.Inner - overlayRing.DeadZoneRadius) < 0.5f && Mathf.Abs(overlayGlow.Outer - overlayEnd) < 0.5f,
                $"overlay: the same cone, from the dead zone to the backdrop's edge ({overlayGlow.Inner:0}-{overlayGlow.Outer:0} px)");
            WheelCone.Rippling = false;
            yield return CheckGlow(overlayRing, "overlay");
            WheelCone.Rippling = true;
            Check(overlayRing.PromptText.Contains(Language.main.Get("Close")), $"the overlay shows a close prompt (\"{overlayRing.PromptText}\")");
            yield return CheckCursorHidden(overlayRing, "overlay");
            overlay.Close();
        }

        private IEnumerator WheelPopupPrompts()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            Options.wheelShowLabels = true;
            QuickSlots.Select(filled[1]);
            foreach (Core.HudPosition position in Enum.GetValues(typeof(Core.HudPosition)))
            {
                Options.hudPosition = (int)position;
                yield return Redraw();
                Wheel.Step(1); // now on filled[2]: one item each side at least
                yield return SwipeDone();
                var previous = Wheel.PopupPreviousText;
                var next = Wheel.PopupNextText;
                bool shown = previous.gameObject.activeSelf && next.gameObject.activeSelf;
                Check(shown && previous.text == WheelInput.Format(GameInput.Button.CyclePrev) && next.text == WheelInput.Format(GameInput.Button.CycleNext),
                    $"{position}: Cycle previous / next buttons shown at the popup's ends (\"{previous.text}\" / \"{next.text}\")");
                Check(next.rectTransform.anchoredPosition.x > previous.rectTransform.anchoredPosition.x,
                    $"{position}: the next end is further right ({next.rectTransform.anchoredPosition} vs {previous.rectTransform.anchoredPosition})");

                // The item after the equipped one in the popup is the one Cycle next goes to, on the next side.
                int centre = Wheel.PopupSlots.IndexOf(ItemWheel.CurrentSlot(QuickSlots));
                if (Check(centre > 0 && centre + 1 < Wheel.PopupSlots.Count,
                    $"{position}: the equipped item has a previous and a next one in the popup (at {centre} of {Wheel.PopupSlots.Count})"))
                {
                    float nextX = Wheel.PopupIcons[centre + 1].root.anchoredPosition.x;
                    float prevX = Wheel.PopupIcons[centre - 1].root.anchoredPosition.x;
                    Check(nextX > prevX, $"{position}: the next item sits right of the previous one ({nextX:0} vs {prevX:0})");
                    // Each button sits on the line from the equipped icon to the item it steps to, in the gap.
                    foreach (var (prompt, item, which) in new[] { (previous, Wheel.PopupIcons[centre - 1], "previous"), (next, Wheel.PopupIcons[centre + 1], "next") })
                    {
                        Vector2 p = prompt.rectTransform.anchoredPosition, q = item.root.anchoredPosition;
                        float along = Vector2.Dot(p, q.normalized), off = Mathf.Abs(p.x * q.normalized.y - p.y * q.normalized.x);
                        Check(off < 2f && along > Options.hudIconSize / 2f - 1f && along < q.magnitude - Core.HudLayout.PopupIconSize(Options.hudIconSize) / 2f + 1f,
                            $"{position}: the {which} button sits between the equipped icon and its item ({p} toward {q})");
                    }
                }
                bool labels = true;
                for (int i = 0; i < Wheel.PopupSlots.Count; i++)
                {
                    WheelIcon icon = Wheel.PopupIcons[i];
                    if (icon.Active)
                    {
                        labels &= icon.label != null && icon.label.gameObject.activeSelf && icon.label.text == LabelUtil.GetSlotKeyText(Wheel.PopupSlots[i]);
                    }
                }
                Check(labels, $"{position}: every popup item shows its own hotkey");
                Check(Wheel.HudIcon.label == null || !Wheel.HudIcon.label.gameObject.activeInHierarchy,
                    $"{position}: the equipped item shows no hotkey label");
            }
            QuickSlots.DeselectImmediate();
        }

        private IEnumerator WheelSwipe()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Redraw();
            // After the redraw, which puts the tool away: with nothing out, a step brings it back in place.
            QuickSlots.Select(filled[1]);
            yield return Frames(3);
            Wheel.Step(1);
            Check(Wheel.Swiping, "a step slides the popup");
            float started = UnityEngine.Time.unscaledTime;
            while (Wheel.Swiping && UnityEngine.Time.unscaledTime - started < 1f)
            {
                yield return null;
            }
            float took = UnityEngine.Time.unscaledTime - started;
            Check(!Wheel.Swiping && took <= Core.PopupSwipe.Seconds + 0.05f, $"the slide is over within {Core.PopupSwipe.Seconds} s (took {took:0.000} s, one frame of slack)");

            // Ends exactly where the popup lays the items out without a slide.
            var after = Wheel.PopupIcons.Select(i => i.root.anchoredPosition).ToList();
            Wheel.Step(-1);
            Wheel.Step(1);
            yield return Frames(15);
            bool same = Wheel.PopupIcons.Select(i => i.root.anchoredPosition).Zip(after, (a, b) => (a - b).sqrMagnitude < 0.5f).All(x => x);
            Check(same, "the slide ends at the same spots as an unanimated popup");

            // A slot picked with its own hotkey (QuickSlots.Select, as the hotkey does) does not slide.
            QuickSlots.Select(filled[0]);
            yield return null;
            Check(!Wheel.Swiping, "picking a slot directly does not slide");
            QuickSlots.DeselectImmediate();
        }

        private IEnumerator WheelUseText()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            Options.hudPosition = (int)Core.HudPosition.BottomRight;
            yield return Redraw();
            yield return Frames(3);
            float home = Wheel.UseTextFromTop;
            Check(home > 400f, $"a corner HUD leaves the tool prompt where the game puts it ({home:0} px from the top)");

            Options.hudPosition = (int)Core.HudPosition.BottomCenter;
            yield return Redraw();
            yield return Frames(3);
            float moved = Wheel.UseTextFromTop;
            Check(Mathf.Abs(moved - 190f) < 20f, $"bottom centre: the tool prompt moves up under the compass ({moved:0} px from the top)");

            Options.hudPosition = (int)Core.HudPosition.TopLeft;
            yield return Redraw();
            yield return Frames(3);
            float back = Wheel.UseTextFromTop;
            Check(Mathf.Abs(back - home) < 1f, $"leaving bottom centre puts the tool prompt back ({back:0} vs {home:0} px)");

            Options.hudPosition = (int)Core.HudPosition.BottomCenter;
            yield return Redraw();
            yield return Frames(3);
            // With a Seaglide in hand the game writes its power on the subscript line and lays the lines out again.
            InventoryItem glide = Inventory.main.container.FirstOrDefault(i => i.item != null && i.item.GetTechType() == TechType.Seaglide);
            if (glide == null)
            {
                Skip("No Seaglide in the inventory: carry one to test its power line under the compass.");
            }
            else
            {
                QuickSlots.Bind(9, glide);
                QuickSlots.Select(9);
                // Every frame as drawn (end of frame), from the moment it is drawn: the power line is on
                // its mark whenever it shows, never a frame elsewhere first (it used to jump into place).
                float worst = 0f, worstAt = 0f;
                float drawStart = UnityEngine.Time.unscaledTime;
                while (UnityEngine.Time.unscaledTime - drawStart < 1.5f)
                {
                    yield return new WaitForEndOfFrame();
                    TMPro.TextMeshProUGUI sub = HandReticle.main.compTextUseSubscript;
                    if (sub.gameObject.activeInHierarchy && !string.IsNullOrEmpty(sub.text) && sub.alpha > 0f)
                    {
                        float off = Mathf.Abs(Wheel.UseSubscriptFromTop - 190f);
                        if (off > worst)
                        {
                            worst = off;
                            worstAt = Wheel.UseSubscriptFromTop;
                        }
                    }
                }
                Check(worst < 20f, $"the power line is drawn on its mark from its first frame (furthest off: {worstAt:0} px from the top)");
                HandReticle reticle = HandReticle.main;
                for (Transform tr = reticle.compTextUseSubscript.transform; tr != null && tr != reticle.transform.parent; tr = tr.parent)
                {
                    Log($"    prompt line parent {tr.name}: layout {tr.GetComponent<UnityEngine.UI.LayoutGroup>()?.GetType().Name ?? "none"}, fitter {tr.GetComponent<UnityEngine.UI.ContentSizeFitter>() != null}");
                }
                float useAt = Wheel.UseTextFromTop, subAt = Wheel.UseSubscriptFromTop;
                bool useShown = reticle.compTextUse.gameObject.activeInHierarchy;
                Check(Mathf.Abs(subAt - 190f) < 20f && (!useShown || useAt > subAt + 10f && useAt < 300f),
                    $"with the Seaglide out, its power sits first under the compass and the other line below it ({subAt:0} and {useAt:0} px from the top; \"{reticle.compTextUseSubscript.text}\")");
                // Cycling to the knife and back: the power line comes back to the same place.
                QuickSlots.SlotNext();
                yield return Frames(3);
                QuickSlots.Select(9);
                yield return Frames(3);
                float again = Wheel.UseSubscriptFromTop;
                Check(Mathf.Abs(again - subAt) < 1f, $"cycling away and back leaves the power line where it was ({again:0} vs {subAt:0} px)");
                QuickSlots.DeselectImmediate();
                QuickSlots.Unbind(9);
                yield return Frames(3);
            }

        }

        private IEnumerator WheelEmptyHotkey()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            Options.wheelShowLabels = true;
            QuickSlots.Select(filled[1]);
            yield return Frames(5);
            Wheel.Step(1);
            Wheel.Step(-1);
            yield return null;
            Check(Wheel.PopupAlpha > 0f, $"the popup is showing before the empty-slot hotkey (alpha {Wheel.PopupAlpha:0.00})");
            // Slot 2 (index 1) is empty in the test bar: picking it with its hotkey puts the tool away.
            QuickSlots.Select(1);
            bool flashed = false;
            for (int i = 0; i < 15; i++)
            {
                yield return null;
                flashed |= Wheel.HudSlot == 1 || (Wheel.HudIcon.label != null && Wheel.HudIcon.label.text == LabelUtil.GetSlotKeyText(1) && Wheel.HudIcon.label.text != "");
            }
            Check(!flashed, "a hotkey on an empty slot never shows that slot's label on the HUD");
            Check(Wheel.HudSlot == -1, $"and leaves nothing equipped (HUD on slot {Wheel.HudSlot + 1})");
            Check(Wheel.PopupAlpha == 0f, $"the popup goes with the HUD icon at once, not after its fade (alpha {Wheel.PopupAlpha:0.00})");
        }

        private IEnumerator WheelClear()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(3); // the rebuilt bar reaches the HUD a frame later

            // Quick select only picks: no clear button there.
            Wheel.HoldForTest = true;
            if (Check(Wheel.OpenWheel(), "wheel opens"))
            {
                yield return null;
                // By the word: the clear button's glyph (right click) is also Close's.
                Check(!Wheel.Ring.PromptText.Contains(Language.main.Get("QuickslotClear")), $"quick select has no clear prompt (\"{Wheel.Ring.PromptText}\")");
            }
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(2);

            // The overlay clears the hovered slot.
            QuickSlotOverlay overlay = Wheel.Overlay;
            if (!Check(Wheel.OpenOverlay(), "overlay opens"))
            {
                yield break;
            }
            yield return null;
            Check(overlay.Ring.PromptText.Contains(WheelInput.ClearText(false)) || overlay.Ring.PromptText.Contains(WheelInput.ClearText(true)),
                $"the overlay's prompt names the clear button (\"{overlay.Ring.PromptText}\")");
            // With keyboard and mouse right click clears here, so the close it shows is the wheel button
            // (middle click), not the game's cancel (right click).
            {
#if SUBNAUTICA
                var system = GameInput.input as GameInputSystem;
                GameInput.Device device = system != null ? system.lastDevice : GameInput.Device.Keyboard;
                if (system != null) system.lastDevice = GameInput.Device.Keyboard;
#else
                GameInput.Device device = GameInput.lastDevice;
                GameInput.lastDevice = GameInput.Device.Keyboard;
#endif
                overlay.Close();
                yield return null;
                Wheel.OpenOverlay();
                yield return null;
                string prompt = overlay.Ring.PromptText, clear = WheelInput.ClearText(false);
                int at = prompt.LastIndexOf(clear, StringComparison.Ordinal);
                string close = at < 0 ? prompt : prompt.Substring(at + clear.Length);
                Check(!WheelInput.Gamepad && close.Contains(WheelInput.WheelButtonText()) && !close.Contains(WheelInput.Format(GameInput.Button.UICancel)),
                    $"the overlay's close is the wheel button with keyboard and mouse (\"{prompt}\")");
#if SUBNAUTICA
                if (system != null) system.lastDevice = device;
#else
                GameInput.lastDevice = device;
#endif
            }
            overlay.ClearSlot(filled[2]);
            yield return null;
            Check(QuickSlots.binding[filled[2]] == null, $"clear empties slot {filled[2] + 1}");
            Check(overlay.IsOpen && overlay.Hovered == filled[2], "the overlay stays open on the now empty slot");
            overlay.Close();
            yield return Frames(30);
        }

        private IEnumerator WheelPadHold()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(3);
            QuickSlots.Select(filled[1]);
            yield return Frames(3);

            // Nothing showing to start with: the popup from Select above fades first.
            float popupGone = Options.hudPopupSeconds + 0.6f;
            AllowMore(2 * popupGone + 3); // it waits for the popup to fade twice
            yield return new WaitForSecondsRealtime(popupGone);

            // A tap: nothing on the press; the step and its popup come on letting go.
            Wheel.HoldForTest = true;
            Wheel.BeginHold(QuickSlots, 1);
            yield return null;
            Check(Wheel.HoldPending && !Wheel.WheelOpen && Wheel.PopupAlpha == 0f, $"pressing next shows no popup yet and does not open the wheel (popup {Wheel.PopupAlpha:0.00})");
            Check(ItemWheel.CurrentSlot(QuickSlots) == filled[1], "and does not step yet");
            Wheel.HoldForTest = false;
            yield return Frames(2);
            Check(!Wheel.WheelOpen && ItemWheel.CurrentSlot(QuickSlots) == filled[2], $"letting go quickly steps to slot {filled[2] + 1} (on {ItemWheel.CurrentSlot(QuickSlots) + 1})");
            Check(Wheel.PopupAlpha > 0f, "and the tap shows the popup");
            yield return new WaitForSecondsRealtime(popupGone);

            // A hold: the wheel opens after TapTime, not before, and no popup shows on the way.
            Wheel.HoldForTest = true;
            Wheel.BeginHold(QuickSlots, 1);
            yield return new WaitForSecondsRealtime(ItemWheel.TapTime * 0.5f);
            Check(!Wheel.WheelOpen && Wheel.PopupAlpha == 0f, $"half of {ItemWheel.TapTime} s in, the wheel is still closed and no popup shows (popup {Wheel.PopupAlpha:0.00})");
            yield return new WaitForSecondsRealtime(ItemWheel.TapTime * 0.7f);
            Check(Wheel.WheelOpen && Wheel.PopupAlpha == 0f, $"after {ItemWheel.TapTime} s held, the wheel is open, with no popup");
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
            yield return Frames(2);
            Check(Wheel.PopupAlpha == 0f, "nor after it closes without a change");

            // Previous held opens the overlay, also without a popup, even one still fading from a tap.
            Wheel.Step(1);
            yield return null;
            Wheel.HoldForTest = true;
            Wheel.BeginHold(QuickSlots, -1);
            yield return new WaitForSecondsRealtime(ItemWheel.TapTime * 1.2f);
            Check(Wheel.Overlay.IsOpen, "holding previous opens the overlay");
            Check(Wheel.PopupAlpha == 0f, $"with the tap's popup gone (popup {Wheel.PopupAlpha:0.00})");
            Wheel.HoldForTest = false;
            Wheel.Overlay.Close();
            yield return Frames(30);
        }

        private IEnumerator WheelPdaAssign()
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            InventoryItem item = Inventory.main.container.FirstOrDefault(i => i.item != null && IsEquippable(i) && QuickSlots.GetSlotByItem(i) < 0);
            if (item == null)
            {
                Skip("No fifth tool in the inventory to bind from the PDA.");
                yield break;
            }
            PDA pda = Player.main.GetPDA();
            pda.Open(PDATab.Inventory);
            yield return Frames(20);
            CanvasGroup group = Hud.GetComponent<CanvasGroup>();
            Check(group != null && group.alpha == 0f && !group.blocksRaycasts, $"the PDA shows no quickbar in wheel mode (alpha {group?.alpha})");

            // The game's Assign (a controller's triangle / Y) opens the wheel with every slot.
            QuickSlots.BeginAssign(item);
            yield return null;
            Check(Wheel.Assigning && Wheel.WheelSlots.Count == QuickSlots.slotCount, $"Assign opens the wheel with all {QuickSlots.slotCount} slots ({Wheel.WheelSlots.Count})");
            Check(QuickSlots.assignSlot < 0, "and not the game's own assign on the hidden bar");
            uGUI_Tooltip.Set(null);
            yield return null;
            bool tooltip = uGUI_Tooltip.visible;
            Check(!tooltip, "no item tooltip over the assign wheel");
            Canvas wheelCanvas = Wheel.Ring.Canvas;
            Canvas below = null;
            foreach (Canvas c in uGUI_PDA.main.GetComponentsInChildren<Canvas>(true).Concat(uGUI_PDA.main.GetComponentsInParent<Canvas>(true)))
            {
                if (wheelCanvas == null || !WheelRing.SortsAbove(wheelCanvas, c))
                {
                    below = c;
                }
            }
            Check(wheelCanvas != null && wheelCanvas.overrideSorting && below == null,
                $"the assign wheel sorts over every PDA canvas (layer {wheelCanvas?.sortingLayerName} {wheelCanvas?.sortingOrder}; not over {below?.name} {below?.sortingLayerName} {below?.sortingOrder})");
            Transform backdrop = Wheel.Ring.Root.Find("Backdrop");
            Check(Wheel.Ring.CentreShown && backdrop != null && Wheel.Ring.CentreIcon.GetSiblingIndex() > backdrop.GetSiblingIndex()
                && Wheel.Ring.CentreIcon.GetComponent<CanvasGroup>()?.alpha != 0f,
                "the item being bound shows in the middle of the assign wheel, in front of the backdrop");
            yield return CheckCursorHidden(Wheel.Ring, "the PDA's assign wheel");
            CheckBackdrop(Wheel.Ring, "the PDA's assign wheel");
            int target = 5; // empty in the test bar
            var (x, y) = Wheel.WheelPosition(Wheel.WheelSlots.IndexOf(target));
            Wheel.SetPointer(x, y);
            Check(Wheel.HoveredSlot == target, $"pointing at empty slot {target + 1} hovers it");
            Wheel.CloseWheel(true);
            yield return null;
            Check(QuickSlots.binding[target] == item, $"picking it binds the item to slot {target + 1}");

            // The tooltip names the wheel button instead of 1-5.
            if (!WheelInput.Gamepad)
            {
                string before = TooltipFactory.stringKeyRange15;
                Patches.TooltipFactory_ItemActions_Patch.Prefix();
                string during = TooltipFactory.stringKeyRange15;
                Patches.TooltipFactory_ItemActions_Patch.Finalizer();
                Check(during == WheelInput.WheelButtonText() && TooltipFactory.stringKeyRange15 == before,
                    $"the PDA tooltip binds with the wheel button (\"{during}\" instead of \"{before}\")");
            }
            // Closing the PDA with the assign wheel still open (its own button, not Cancel): the wheel
            // goes, and the camera turns again (it once put back the PDA's "off" as it closed).
            QuickSlots.BeginAssign(item);
            yield return null;
            Check(Wheel.Assigning, "Assign opens the wheel again");
            pda.Close();
            yield return Frames(40);
            Check(!Wheel.WheelOpen, "closing the PDA leaves no wheel open");
            Check(MainCameraControl.main == null || MainCameraControl.main.mouseLookEnabled, "and mouse look works again after the PDA closed under the assign wheel");

            // Out of the PDA, the game's Assign is the game's own: the wheel only opens in the PDA.
            QuickSlots.BeginAssign(item);
            yield return null;
            Check(!Wheel.WheelOpen, "Assign outside the PDA opens no wheel");
            QuickSlots.EndAssign();
        }

        private IEnumerator WheelSelectOption()
        {
            yield return null;
            Options.wheelSelect = (int)Core.WheelSelectMode.Confirm;
            Check(Options.SelectMode == Core.WheelSelectMode.Confirm, "confirm mode can be chosen");
            Options.wheelSelect = 7;
            Check(Options.SelectMode == Core.WheelSelectMode.Confirm, "an out-of-range value is clamped");
            Options.wheelSelect = (int)Core.WheelSelectMode.QuickRelease;
        }

        private IEnumerator WheelOff()
        {
            Options.quickbarStyle = (int)Core.QuickbarStyle.Classic;
            yield return Redraw();
            CanvasGroup group = Hud.GetComponent<CanvasGroup>();
            Check((group == null || group.alpha == 1f) && (Wheel == null || !Wheel.BarHidden), "classic style: bar visible, nothing taken over");
            Options.slotCount = 10;
            yield return Redraw();
            CheckBar(10, "classic style after the wheel");
        }

        /*
         * One round of what redraws the bar and the wheel: slot count, style, labels and backdrop changed,
         * then the wheel, the overlay and its item picker opened and closed.
         */
        private IEnumerator MemoryRound(int round)
        {
            Options.slotCount = round % 2 == 0 ? 20 : 5;
            Options.quickbarStyle = (int)(round % 3 == 2 ? Core.QuickbarStyle.Classic : Core.QuickbarStyle.ItemWheel);
            Options.showLabels = round % 2 == 0;
            Options.wheelBackdrop = round % 2;
            yield return Redraw();
            if (Wheel == null || !ItemWheel.Enabled)
            {
                yield break;
            }
            Wheel.HoldForTest = true;
            try
            {
                if (Wheel.OpenWheel())
                {
                    yield return Frames(2);
                }
            }
            finally
            {
                Wheel.HoldForTest = false;
                Wheel.CloseWheel(false);
            }
            if (Wheel.OpenOverlay())
            {
                yield return Frames(2);
                for (int slot = 0; slot < QuickSlots.slotCount; slot++)
                {
                    if (QuickSlots.binding[slot] == null)
                    {
                        Wheel.Overlay.Choose(slot); // the item picker, if anything can go there
                        yield return Frames(2);
                        break;
                    }
                }
                Wheel.Overlay.Close();
                yield return Frames(2);
            }
        }

        // Collected and unloaded, so only what is still referenced is counted.
        private static IEnumerator Settle()
        {
            GC.Collect();
            yield return Resources.UnloadUnusedAssets();
            yield return Frames(2);
        }

        /*
         * What this mod makes, counted: the HUD's objects and texts (the bar, its labels, the wheel and
         * the overlay all live there), the textures, sprites and materials loaded, and the wheel's own
         * objects, of which there must be exactly one each.
         */
        private static Dictionary<string, int> CountObjects()
        {
            var bar = Object.FindObjectOfType<uGUI_QuickSlots>();
            Transform hud = bar != null ? bar.transform.root : null;
            bool InScene(Component c) => c != null && c.gameObject.scene.IsValid();
            return new Dictionary<string, int>
            {
                ["HUD objects"] = hud != null ? hud.GetComponentsInChildren<Transform>(true).Length : 0,
                ["HUD texts"] = hud != null ? hud.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true).Length : 0,
                ["textures"] = Resources.FindObjectsOfTypeAll<Texture2D>().Length,
                ["render textures"] = Resources.FindObjectsOfTypeAll<RenderTexture>().Length,
                ["sprites"] = Resources.FindObjectsOfTypeAll<Sprite>().Length,
                ["materials"] = Resources.FindObjectsOfTypeAll<Material>().Length,
                ["ItemWheel"] = Resources.FindObjectsOfTypeAll<ItemWheel>().Count(InScene),
                ["QuickSlotOverlay"] = Resources.FindObjectsOfTypeAll<QuickSlotOverlay>().Count(InScene),
                ["WheelInput blocker"] = Resources.FindObjectsOfTypeAll<GameObject>().Count(g => g.name == "QuickSlotsPlus WheelInput" && g.scene.IsValid()),
            };
        }

        // Each count at most slack more than before; the wheel's own objects one each.
        private void CheckCounts(Dictionary<string, int> before, Dictionary<string, int> after, string when, params string[] only)
        {
            foreach (var pair in after)
            {
                if (only.Length > 0 && Array.IndexOf(only, pair.Key) < 0)
                {
                    continue;
                }
                bool single = pair.Key == "ItemWheel" || pair.Key == "QuickSlotOverlay" || pair.Key == "WheelInput blocker";
                int was = before.TryGetValue(pair.Key, out int b) ? b : 0;
                if (single)
                {
                    Check(pair.Value == 1, $"{when}: one {pair.Key} (found {pair.Value})");
                }
                else
                {
                    int slack = pair.Key.StartsWith("HUD", StringComparison.Ordinal) ? 6 : 3;
                    Check(pair.Value <= was + slack, $"{when}: {pair.Key} {was} -> {pair.Value} (at most {slack} more)");
                }
            }
        }

        // Bytes the managed heap grew by per call, over calls calls. A collection in the middle spoils the
        // difference, so a try that saw one is done again (up to five times).
        private static long BytesPerCall(int calls, Action action)
        {
            action();
            long result = 0;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                int collections = GC.CollectionCount(0);
                long before = GC.GetTotalMemory(false);
                for (int i = 0; i < calls; i++)
                {
                    action();
                }
                result = Math.Max(0L, GC.GetTotalMemory(false) - before) / calls;
                if (GC.CollectionCount(0) == collections)
                {
                    break;
                }
            }
            return result;
        }

        private IEnumerator WheelMemory()
        {
            int countWas = Options.slotCount, styleWas = Options.quickbarStyle, backdropWas = Options.wheelBackdrop;
            bool labelsWere = Options.showLabels;
            try
            {
                if (!SetUpWheelBar(out _))
                {
                    yield break;
                }
                yield return MemoryRound(0); // the first round makes what is only made once (sprites, blur texture)
                yield return MemoryRound(1);
                yield return Settle();
                var before = CountObjects();
                for (int round = 0; round < 20; round++)
                {
                    yield return MemoryRound(round);
                }
                yield return Settle();
                var after = CountObjects();
                Log("    counts: " + string.Join(", ", after.Select(p => $"{p.Key} {before[p.Key]} -> {p.Value}")));
                CheckCounts(before, after, "after 20 rounds of redraws");

                // Garbage per frame with the wheel, then the overlay and its picker, open.
                long control = BytesPerCall(100, () => allocSink = new byte[256]);
                // Below Zero's older Mono doesn't count small allocations in GC.GetTotalMemory (it reads 0 for
                // this too), so there the garbage checks would prove nothing.
                bool canMeasure = control >= 256;
                if (!canMeasure)
                {
                    Skip($"This game's runtime doesn't report small allocations (a 256-byte array a call read as {control} bytes), so garbage per frame isn't measured.");
                }
                Options.quickbarStyle = (int)Core.QuickbarStyle.ItemWheel;
                Options.slotCount = 10;
                yield return Redraw();
                if (!SetUpWheelBar(out int[] filled))
                {
                    yield break;
                }
                Wheel.HoldForTest = true;
                try
                {
                    if (Check(Wheel.OpenWheel(), "the wheel opens to measure"))
                    {
                        yield return Frames(2);
                        long perCall = BytesPerCall(500, Wheel.Update);
                        Log($"    wheel open: {perCall} bytes a frame");
                        if (canMeasure) Check(perCall <= BudgetBytesPerFrame, $"the open wheel allocates at most {BudgetBytesPerFrame} bytes a frame ({perCall})");
                    }
                }
                finally
                {
                    Wheel.HoldForTest = false;
                    Wheel.CloseWheel(false);
                }
                yield return Frames(2);
                if (Check(Wheel.OpenOverlay(), "the overlay opens to measure"))
                {
                    yield return Frames(2);
                    long perCall = BytesPerCall(500, Wheel.Overlay.Update);
                    Log($"    overlay open: {perCall} bytes a frame");
                    if (canMeasure) Check(perCall <= BudgetBytesPerFrame, $"the open overlay allocates at most {BudgetBytesPerFrame} bytes a frame ({perCall})");
                    QuickSlots.Unbind(filled[0]);
                    Wheel.Overlay.Choose(filled[0]);
                    yield return Frames(2);
                    if (Wheel.Overlay.PickingFor >= 0)
                    {
                        perCall = BytesPerCall(500, Wheel.Overlay.Update);
                        Log($"    item picker open: {perCall} bytes a frame");
                        if (canMeasure) Check(perCall <= BudgetBytesPerFrame, $"the item picker allocates at most {BudgetBytesPerFrame} bytes a frame ({perCall})");
                    }
                    Wheel.Overlay.Close();
                }
            }
            finally
            {
                Options.slotCount = countWas;
                Options.quickbarStyle = styleWas;
                Options.wheelBackdrop = backdropWas;
                Options.showLabels = labelsWere;
                QuickSlotsPlus.RedrawQuickSlots();
            }
        }

        private static object allocSink;

        // Garbage a frame the open wheel or overlay may make: a few small strings at most.
        private const long BudgetBytesPerFrame = 512;

        private static string ReloadFile => Path.Combine(PluginFolder, "..", "..", "QuickSlotsPlus-reload-counts.txt");

        /*
         * Run by name, twice: the first run counts what WheelMemory counts, saves it, and quits to the main
         * menu; once the save is loaded again (Run-SelfTest -Only WheelReload, then load it), the second run
         * counts again. The HUD is made anew, so its objects and the wheel's must come back the same, not
         * stacked on the old ones.
         */
        private IEnumerator WheelReload()
        {
            if (!File.Exists(ReloadFile))
            {
                yield return MemoryRound(0);
                yield return MemoryRound(1);
                yield return Settle();
                var counts = CountObjects();
                File.WriteAllLines(ReloadFile, counts.Select(p => p.Key + "=" + p.Value));
                Log("    counts: " + string.Join(", ", counts.Select(p => $"{p.Key} {p.Value}")));
                SelfTestCommands.RunAfterNextLoad("WheelReload");
                UWE.CoroutineHost.StartCoroutine(QuitToMenuSoon());
                Check(true, "counts saved");
                Log("RELOAD: quitting to the main menu in 3 s; load the save again for the second half");
                yield break;
            }
            var before = File.ReadAllLines(ReloadFile).Select(l => l.Split('=')).Where(f => f.Length == 2)
                .ToDictionary(f => f[0], f => int.Parse(f[1]));
            File.Delete(ReloadFile);
            yield return MemoryRound(0);
            yield return MemoryRound(1);
            yield return Settle();
            var after = CountObjects();
            Log("    counts: " + string.Join(", ", after.Select(p => $"{p.Key} {(before.TryGetValue(p.Key, out int b) ? b : 0)} -> {p.Value}")));
            // The world's own textures and materials differ from load to load; this mod's objects must not.
            CheckCounts(before, after, "after quitting and loading again", "HUD objects", "HUD texts", "render textures", "ItemWheel", "QuickSlotOverlay", "WheelInput blocker");
        }

        private static IEnumerator QuitToMenuSoon()
        {
            yield return new WaitForSecondsRealtime(3f); // after the report
            yield return IngameMenu.QuitToMainMenuAsync();
        }

        /*
         * The equip events of slots 7-20 need names past vanilla's six, so QuickSlots_SlotNames_Patch points
         * every read of QuickSlots.slotNames at its own array. A game update that moves those reads must
         * fail here, not show up as flickering tools in game: each method has the field redirected, and
         * its code as Harmony now runs it reads ours and never vanilla's.
         */
        private IEnumerator SlotNamesPatched()
        {
            FieldInfo vanilla = Patches.QuickSlots_SlotNames_Patch.VanillaField;
            FieldInfo ours = AccessTools.Field(typeof(Patches.QuickSlots_SlotNames_Patch), nameof(Patches.QuickSlots_SlotNames_Patch.SlotNames));
            if (!Check(vanilla != null, "QuickSlots.slotNames still exists"))
            {
                yield break;
            }
            Check(Patches.QuickSlots_SlotNames_Patch.SlotNames.Length == 20, "our slot names cover 20 slots");
            var vanillaNames = (string[])vanilla.GetValue(null);
            for (int i = 0; i < vanillaNames.Length; i++)
            {
                Check(Patches.QuickSlots_SlotNames_Patch.SlotNames[i] == vanillaNames[i], $"slot {i + 1} keeps vanilla's name {vanillaNames[i]}");
            }
            foreach (string name in Patches.QuickSlots_SlotNames_Patch.Methods)
            {
                MethodBase method = AccessTools.Method(typeof(QuickSlots), name);
                Patches.QuickSlots_SlotNames_Patch.Redirected.TryGetValue(name, out int count);
                List<CodeInstruction> code = PatchProcessor.GetCurrentInstructions(method);
                int readsOurs = code.Count(c => c.LoadsField(ours)), readsVanilla = code.Count(c => c.LoadsField(vanilla));
                Check(count > 0 && readsOurs == count && readsVanilla == 0,
                    $"QuickSlots.{name} reads our slot names {readsOurs} times, vanilla's {readsVanilla} (redirected {count})");
            }
            // And in use: select and deselect slot 20 with a tool on it, which threw before.
            Options.slotCount = 20;
            yield return Redraw();
            InventoryItem tool = Inventory.main.container.FirstOrDefault(item => item?.item != null && QuickSlots.GetSlotByItem(item) < 0
                && Inventory.main.GetCanBindItem(item));
            if (tool == null)
            {
                Skip("No bindable item off the bar to put on slot 20.");
                yield break;
            }
            QuickSlots.Bind(19, tool);
            int errors = unityErrors.Count;
            QuickSlots.Select(19);
            yield return Frames(3);
            QuickSlots.Deselect();
            yield return Frames(3);
            Check(unityErrors.Count == errors, $"selecting and putting away slot 20 logs no exception ({string.Join("; ", unityErrors.Skip(errors))})");
            QuickSlots.Unbind(19);
        }

        private IEnumerator WheelPerformance()
        {
            Options.slotCount = 20;
            Options.quickbarStyle = (int)Core.QuickbarStyle.ItemWheel;
            yield return Redraw();
            if (Wheel == null)
            {
                Fail("no ItemWheel");
                yield break;
            }
            Time("ItemWheel.Update, 20 slots", 2000, BudgetWheelUpdateMs, Wheel.Update);
            if (!SetUpWheelBar(out _))
            {
                yield break;
            }
            yield return Frames(2);
            // Held open for the whole timing, or Update closes it on the first call and times the closed path.
            Wheel.HoldForTest = true;
            if (Check(Wheel.OpenWheel(), "the wheel opens for its timing"))
            {
                Time("ItemWheel.Update, wheel open", 2000, BudgetWheelUpdateMs * 2, Wheel.Update);
                Check(Wheel.WheelOpen, "and stays open through it");
            }
            Wheel.HoldForTest = false;
            Wheel.CloseWheel(false);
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

        /*
         * Switches the game to German (long compound words, which must wrap or fit rather than spill),
         * Japanese (glyphs from the fonts' fallbacks), and English last, which it leaves the game in.
         * In each: every mod string resolves, and the wheel, the overlay, its picker and the Mods tab
         * of the options show their text with every glyph and inside their space.
         */
        private IEnumerator Languages()
        {
            AllowMore(30);
            string original = Language.main.GetCurrentLanguage();
            string english = Path.Combine(PluginFolder, "Localization", "English.json");
            var keys = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(english));
            try
            {
                foreach (string language in new[] { "German", "Japanese", "English" })
                {
                    Language.main.SetCurrentLanguage(language);
                    yield return Frames(3);
                    if (!Check(Language.main.GetCurrentLanguage() == language, $"switched the game to {language} (now {Language.main.GetCurrentLanguage()})"))
                    {
                        continue;
                    }
                    var missing = keys.Keys.Where(key => !Language.main.TryGet(key, out string text) || string.IsNullOrEmpty(text)).ToList();
                    Check(missing.Count == 0, $"{language}: all {keys.Count} mod strings resolve" + (missing.Count > 0 ? ": missing " + string.Join(", ", missing) : ""));
                    if (language != "English")
                    {
                        int same = keys.Count(kv => Language.main.Get(kv.Key) == kv.Value && System.Text.RegularExpressions.Regex.IsMatch(kv.Value, "[A-Za-z]{4,}"));
                        Check(same <= keys.Count / 4, $"{language}: the mod's strings are {language}, not English ({same} of {keys.Count} read the same as English)");
                    }
                    yield return LanguageWheelTexts(language);
                    yield return LanguageOptionTexts(language, keys);
                }
            }
            finally
            {
                // English last, as asked; then whatever the player had, if that was something else.
                if (Language.main.GetCurrentLanguage() != original)
                {
                    Language.main.SetCurrentLanguage(original);
                }
                if (IngameMenu.main != null && IngameMenu.main.gameObject.activeInHierarchy)
                {
                    IngameMenu.main.Close();
                }
            }
        }

        /*
         * The language test's screenshots, for sharing (the Nautilus line wrap fix): saved to
         * BepInEx\QuickSlotsPlus-shots\, which tools\Run-SelfTest.ps1 copies to docs\languages\.
         */
        internal static string ShotFolder => Path.Combine(Paths.BepInExRootPath, "QuickSlotsPlus-shots");

        private IEnumerator LanguageShot(string language, string what) => Shot(char.IsDigit(language[0]) ? "res-" : "", $"{language.ToLowerInvariant()}-{what}");

        private IEnumerator Shot(string kind, string name)
        {
#if SUBNAUTICA
            const string game = "sn";
#else
            const string game = "bz";
#endif
            Directory.CreateDirectory(ShotFolder);
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(ShotFolder, $"{kind}{game}-{name}.png");
            ScreenCapture.CaptureScreenshot(file);
            yield return new WaitForSecondsRealtime(0.4f);
            Log($"    screenshot {file}");
        }

        /*
         * The same layout at 720p, 1080p and 4K: each part's size and place as a share of the screen
         * must match across them (the canvases scale with the screen), so nothing turns tiny or huge
         * or drifts out of line. Ends at the resolution the game started in. Screenshots of each go to
         * docs\resolutions.
         */
        private IEnumerator Resolutions()
        {
            AllowMore(60);
            int startWidth = Screen.width, startHeight = Screen.height;
            FullScreenMode mode = Screen.fullScreenMode;
            var sizes = new[] { (1280, 720), (1920, 1080), (3840, 2160) };
            var measured = new Dictionary<string, Dictionary<string, Rect>>();
            try
            {
                foreach (var (w, h) in sizes)
                {
                    Screen.SetResolution(w, h, mode);
                    float until = UnityEngine.Time.realtimeSinceStartup + 3f;
                    while ((Screen.width != w || Screen.height != h) && UnityEngine.Time.realtimeSinceStartup < until)
                    {
                        yield return null;
                    }
                    yield return new WaitForSecondsRealtime(0.5f);
                    string at = $"{w}x{h}";
                    if (!Check(Screen.width == w && Screen.height == h, $"switched to {at} (now {Screen.width}x{Screen.height})"))
                    {
                        continue;
                    }
                    var parts = new Dictionary<string, Rect>();
                    measured[at] = parts;
                    yield return MeasureLayouts(at, parts);
                }
            }
            finally
            {
                Screen.SetResolution(startWidth, startHeight, mode);
                if (IngameMenu.main != null && IngameMenu.main.gameObject.activeInHierarchy)
                {
                    IngameMenu.main.Close();
                }
            }
            float back = UnityEngine.Time.realtimeSinceStartup + 3f;
            while ((Screen.width != startWidth || Screen.height != startHeight) && UnityEngine.Time.realtimeSinceStartup < back)
            {
                yield return null;
            }
            Check(Screen.width == startWidth && Screen.height == startHeight, $"back at {startWidth}x{startHeight}");

            // Compare each part against 1080p, as shares of the screen: within 1.5% of the screen in
            // place, and within 6% of its own size.
            if (!measured.TryGetValue("1920x1080", out var reference))
            {
                yield break;
            }
            foreach (var entry in measured.Where(m => m.Key != "1920x1080"))
            {
                foreach (var part in reference)
                {
                    if (!entry.Value.TryGetValue(part.Key, out Rect other))
                    {
                        Check(false, $"{entry.Key}: {part.Key} measured at 1080p but not here");
                        continue;
                    }
                    Rect a = part.Value;
                    bool placed = Mathf.Abs(a.center.x - other.center.x) < 0.015f && Mathf.Abs(a.center.y - other.center.y) < 0.015f;
                    bool sized = Mathf.Abs(other.width - a.width) <= Mathf.Max(0.004f, a.width * 0.06f) && Mathf.Abs(other.height - a.height) <= Mathf.Max(0.004f, a.height * 0.06f);
                    Check(placed && sized, $"{entry.Key}: {part.Key} is the same share of the screen as at 1080p " +
                        $"({other.width * 100:0.0}x{other.height * 100:0.0}% at {other.center.x * 100:0.0},{other.center.y * 100:0.0}; 1080p {a.width * 100:0.0}x{a.height * 100:0.0}% at {a.center.x * 100:0.0},{a.center.y * 100:0.0})");
                }
            }
        }

        /*
         * With the default label position (0, 0) each label's drawn text is centred across its icon and
         * sits just past it, and a custom label in kanji is drawn as big as a key's own label.
         */
        private static Rect VisibleBox(uGUI_ItemIcon icon, RectTransform space)
        {
            var corners = new Vector3[4];
            float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
            var parts = new List<string>();
            foreach (UnityEngine.UI.Graphic g in icon.GetComponentsInChildren<UnityEngine.UI.Graphic>(false))
            {
                if (g is TextMeshProUGUI || !g.enabled || g.color.a <= 0.01f)
                {
                    continue;
                }
                g.rectTransform.GetWorldCorners(corners);
                Vector3 a = space.InverseTransformPoint(corners[0]), b = space.InverseTransformPoint(corners[2]);
                xMin = Mathf.Min(xMin, a.x, b.x); xMax = Mathf.Max(xMax, a.x, b.x);
                yMin = Mathf.Min(yMin, a.y, b.y); yMax = Mathf.Max(yMax, a.y, b.y);
                parts.Add($"{g.name} {a.x:0},{a.y:0}..{b.x:0},{b.y:0}");
            }
            if (xMin == float.MaxValue)
            {
                return space.rect;
            }
            if (icon == Hud.icons[0])
            {
                QuickSlotsPlus.logger.LogInfo("    icon 1 graphics: " + string.Join("; ", parts));
            }
            return Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }

        private IEnumerator LabelsCentred()
        {
            string labels = Path.Combine(PluginFolder, LabelUtil.CustomLabelsFileName);
            string saved = File.Exists(labels) ? File.ReadAllText(labels) : null;
            try
            {
#if SUBNAUTICA
                File.WriteAllText(labels, "{ \"<Keyboard>/1\": \"一\", \"<Keyboard>/2\": \"二\", \"<Keyboard>/3\": \"三\" }");
#else
                File.WriteAllText(labels, "{ \"1\": \"一\", \"2\": \"二\", \"3\": \"三\" }");
#endif
#if SUBNAUTICA
                if (GameInput.input is GameInputSystem system)
                {
                    system.lastDevice = GameInput.Device.Keyboard;
                }
#else
                GameInput.lastDevice = GameInput.Device.Keyboard;
#endif
                Options.quickbarStyle = (int)Core.QuickbarStyle.Classic;
                Options.slotCount = 10;
                Options.showLabels = true;
                Options.labelXpos = 0;
                Options.labelYpos = 0;
                Options.labelSize = 20;
                yield return Redraw();
                yield return Frames(2);
                var off = new List<string>();
                var heights = new List<float>();
                int seen = 0;
                for (int i = 0; i < Hud.icons.Length; i++)
                {
                    uGUI_ItemIcon icon = Hud.icons[i];
                    TextMeshProUGUI label = icon != null ? icon.GetComponentsInChildren<TextMeshProUGUI>(true).FirstOrDefault(t => t.name.StartsWith("QuickSlotText")) : null;
                    if (label == null || string.IsNullOrEmpty(label.text))
                    {
                        continue;
                    }
                    seen++;
                    RectTransform iconRect = (RectTransform)icon.transform;
                    Rect drawn = DrawnRect(label, iconRect);
                    // What the player sees: the icon's own images, not its rect, which they need not fill.
                    Rect box = VisibleBox(icon, iconRect);
                    if (i == 0)
                    {
                        Log($"    label 1 \"{label.text}\": drawn {drawn}, icon rect {box}, pivot {iconRect.pivot}, label pivot {label.rectTransform.pivot}, anchored {label.rectTransform.anchoredPosition}, " +
                            $"alignment {label.alignment}, margin {label.margin}, wrap {label.enableWordWrapping}, font {label.font?.name}, size {label.fontSize}, auto {label.enableAutoSizing}");
                    }
                    float dx = drawn.center.x - box.center.x;
                    if (Mathf.Abs(dx) > 3f)
                    {
                        off.Add($"slot {i + 1} \"{label.text}\" {dx:+0;-0} px");
                    }
                    if (i < 3)
                    {
                        heights.Add(drawn.height);
                    }
                }
                yield return Shot("readme-", "labels-check");
                Check(seen >= 3 && off.Count == 0, $"{seen} labels drawn, each centred across its icon" + (off.Count > 0 ? ": off by " + string.Join(", ", off) : ""));
                // The kanji are full-width glyphs: as tall as a digit or taller, not shrunk to a fallback's small size.
                TextMeshProUGUI plain = Hud.icons.Skip(3).Select(ic => ic?.GetComponentsInChildren<TextMeshProUGUI>(true).FirstOrDefault(t => t.name.StartsWith("QuickSlotText"))).FirstOrDefault(t => t != null && !string.IsNullOrEmpty(t.text));
                if (plain != null && heights.Count > 0)
                {
                    float digit = DrawnRect(plain, plain.transform.parent).height;
                    Check(heights.Min() >= digit * 0.8f, $"the kanji labels are drawn about as tall as \"{plain.text}\" ({heights.Min():0} px, {digit:0} px)");
                }
            }
            finally
            {
                if (saved != null)
                {
                    File.WriteAllText(labels, saved);
                }
                else
                {
                    File.Delete(labels);
                }
            }
        }

        /*
         * The two halves of the README's main picture, framed like the old one (red grass across the
         * bottom, blue water above), with the wheel open in the middle:
         *   hero-dark-skeleton  the Lost River facing the big skull, dark backdrop, 1-5 (the right half)
         *   hero-blur-grassy  the Grassy Plateaus' red grass, blur backdrop, 壱-伍 (the left half)
         * Each view is lined up by hand the first time (the test waits for HeroGoFile) and saved in
         * HeroViewsFile, so later runs go straight to it.
 * Ten items, turned half a sector (WheelGeometry.TurnSectors), so five sit either side.
         * The grass half uses the lined-up view's pitch, so their horizons line up; tools\Compose-Hero.ps1 joins a pair down
         * the wheel's middle. Position, view and health are put back after.
         */
        private const float HeroPitch = 15f; // a little up: red grass in the lower part, blue water above

        // The tools added when the save has fewer than ten different ones (and taken away after).
        private static readonly string[] HeroTools =
        {
            "Builder", "StasisRifle", "RepulsionCannon", "Knife", "Flashlight", "LaserCutter", "Seaglide",
            "Scanner", "AirBladder", "Welder", "PropulsionCannon", "DiveReel",
        };

        // tools\Run-SelfTest.ps1 creates this file once the view is lined up by hand.
        private static string HeroGoFile => Path.Combine(PluginFolder, "..", "..", "QuickSlotsPlus-hero-go");

        // The lined-up views, one "half x y z fx fy fz" (position, then the camera's world forward) a line:
        // the camera's own yaw is relative to the body or vehicle, so it can't be put back by itself. Run-SelfTest copies it to and from tools\hero-views.txt;
        // delete a line there to line that half up again.
        private static string HeroViewsFile => Path.Combine(PluginFolder, "..", "..", "QuickSlotsPlus-hero-views.txt");

        private static Dictionary<string, (Vector3 position, Vector3 forward)> ReadHeroViews()
        {
            var views = new Dictionary<string, (Vector3, Vector3)>();
            if (!File.Exists(HeroViewsFile))
            {
                return views;
            }
            var c = System.Globalization.CultureInfo.InvariantCulture;
            foreach (string line in File.ReadAllLines(HeroViewsFile))
            {
                string[] f = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (f.Length == 7)
                {
                    views[f[0]] = (new Vector3(float.Parse(f[1], c), float.Parse(f[2], c), float.Parse(f[3], c)),
                        new Vector3(float.Parse(f[4], c), float.Parse(f[5], c), float.Parse(f[6], c)));
                }
            }
            return views;
        }

        private static void WriteHeroViews(Dictionary<string, (Vector3 position, Vector3 forward)> views)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            File.WriteAllLines(HeroViewsFile, views.Select(v => string.Format(c, "{0} {1:0.00} {2:0.00} {3:0.00} {4:0.0000} {5:0.0000} {6:0.0000}",
                v.Key, v.Value.position.x, v.Value.position.y, v.Value.position.z, v.Value.forward.x, v.Value.forward.y, v.Value.forward.z)));
        }

        private IEnumerator HeroShot()
        {
#if SUBNAUTICA
            AllowMore(1200); // waits for the view to be lined up by hand
            MainCameraControl cam = MainCameraControl.main;
            if (cam == null || BiomeConsoleCommand.main == null)
            {
                Skip("No camera or biome spots.");
                yield break;
            }
            float startX = cam.rotationX, startY = cam.rotationY;
            Vector3 startPosition = Player.main.transform.position;
            LiveMixin life = Player.main.liveMixin;
            bool wasInvincible = life != null && life.invincible;
            if (life != null)
            {
                life.invincible = true;
            }
            string labels = Path.Combine(PluginFolder, LabelUtil.CustomLabelsFileName);
            string saved = File.Exists(labels) ? File.ReadAllText(labels) : null;
            // The PDA's voice-log subtitles pop up after each teleport, right across the wheel.
            GameObject subtitles = Subtitles.main != null && Subtitles.main.queue != null ? Subtitles.main.queue.gameObject : null;
            bool subtitlesWere = subtitles != null && subtitles.activeSelf;
            // And the "Databank entry unlocked" popups the teleports set off.
            GameObject popups = uGUI_PopupNotification.main != null ? uGUI_PopupNotification.main.gameObject : null;
            bool popupsWere = popups != null && popups.activeSelf;
            var added = new List<TechType>();
            int selectWas = Options.wheelSelect;
            try
            {
                if (GameInput.input is GameInputSystem system)
                {
                    system.lastDevice = GameInput.Device.Keyboard;
                }
                Options.quickbarStyle = (int)Core.QuickbarStyle.ItemWheel;
                Options.slotCount = 10;
                Options.wheelShowLabels = true;
                // Confirm: the prompt shows left click to select and the wheel button to close, as once the
                // wheel button is let go (the test holds it).
                Options.wheelSelect = (int)Core.WheelSelectMode.Confirm;
                QuickSlotsPlus.RedrawQuickSlots();
                QuickSlots.DeselectImmediate();
                List<InventoryItem> Distinct() => Inventory.main.container.Where(item => item.item != null && IsEquippable(item))
                    .GroupBy(item => item.techType).Select(g => g.First()).Take(10).ToList();
                var items = Distinct();
                foreach (string tool in HeroTools)
                {
                    if (items.Count >= 10)
                    {
                        break;
                    }
                    if (!TechTypeExtensions.FromString(tool, out TechType type, true) || items.Any(i => i.techType == type))
                    {
                        continue;
                    }
                    DevConsole.SendConsoleCommand("item " + tool);
                    yield return new WaitForSecondsRealtime(0.3f);
                    added.Add(type);
                    items = Distinct();
                }
                // The knife equipped and pointed at in both halves, so the HUD icon and highlight match.
                if (!items.Any(i => i.techType == TechType.Knife))
                {
                    DevConsole.SendConsoleCommand("item Knife");
                    yield return new WaitForSecondsRealtime(0.3f);
                    added.Add(TechType.Knife);
                    InventoryItem knifeItem = Inventory.main.container.FirstOrDefault(i => i.techType == TechType.Knife);
                    if (knifeItem != null)
                    {
                        items[Mathf.Min(items.Count, 10) - 1] = knifeItem;
                    }
                }
                int knife = Mathf.Max(0, items.FindIndex(i => i.techType == TechType.Knife));
                Check(items.Count == 10, $"ten different tools for the wheel ({items.Count}, {added.Count} added)");
                for (int i = 0; i < 10; i++)
                {
                    QuickSlots.Unbind(i);
                }
                for (int i = 0; i < items.Count; i++)
                {
                    QuickSlots.Bind(i, items[i]);
                }
                QuickSlots.Select(knife);
                Core.WheelGeometry.TurnSectors = 0.5f; // five a side, none on the join
                if (subtitles != null)
                {
                    subtitles.SetActive(false);
                }
                if (popups != null)
                {
                    popups.SetActive(false);
                }
                yield return Frames(3);
                var spots = BiomeConsoleCommand.main.data.locations;
                var views = ReadHeroViews();
                float? pitch = null;
                // Right half first: the Lost River facing the big skull, dark backdrop, 1-5. Then the left half:
                // the red grass, blur backdrop, 壱-伍. Each is lined up by hand once and saved in HeroViewsFile.
                foreach (var (half, spotName, look) in new[] { ("dark-skeleton", "lostriver", Core.WheelBackdrop.Dark), ("blur-grassy", "grassy", Core.WheelBackdrop.Blur) })
                {
                    if (views.TryGetValue(half, out var view))
                    {
                        Player.main.SetPosition(view.position);
                        yield return new WaitForSecondsRealtime(8f);
                        cam.LookAt(cam.transform.position + view.forward * 20f);
                        Log($"    {half}: the saved view");
                    }
                    else
                    {
                        if (half == "dark-skeleton")
                        {
                            // The view picked on 2026-12-20 (F1 panel: camera at (-762.3, -740.2, -217.1), forward
                            // (1.0, -0.2, -0.1), in LostRiver_BonesField), to fine-tune.
                            Player.main.SetPosition(new Vector3(-762.3f, -740.2f, -217.1f));
                            yield return new WaitForSecondsRealtime(8f);
                            cam.LookAt(cam.transform.position + new Vector3(1.0f, -0.2f, -0.1f) * 20f);
                        }
                        else
                        {
                            var spot = spots.FirstOrDefault(l => l.name == spotName) ?? spots.FirstOrDefault(l => l.name.Contains(spotName));
                            if (spot == null)
                            {
                                Skip($"No \"{spotName}\" biome spot in " + string.Join(", ", spots.Select(l => l.name)));
                                continue;
                            }
                            Player.main.SetPosition(spot.position);
                            yield return new WaitForSecondsRealtime(8f);
                        }
                        if (half == "blur-grassy")
                        {
                            cam.rotationY = pitch ?? HeroPitch; // start level with the other half's horizon
                        }
                        // Wait while the view is lined up by hand (the player can swim and look about).
                        if (File.Exists(HeroGoFile))
                        {
                            File.Delete(HeroGoFile);
                        }
                        Log($"HERO: line up the {half} view, then say so (waiting for {HeroGoFile})");
                        float until = UnityEngine.Time.realtimeSinceStartup + 900f;
                        while (!File.Exists(HeroGoFile) && UnityEngine.Time.realtimeSinceStartup < until)
                        {
                            yield return new WaitForSecondsRealtime(0.5f);
                        }
                        if (!Check(File.Exists(HeroGoFile), $"the {half} view was lined up within 15 minutes"))
                        {
                            yield break;
                        }
                        File.Delete(HeroGoFile);
                        views[half] = (Player.main.transform.position, cam.transform.forward);
                        WriteHeroViews(views);
                        Log($"    {half}: saved the view in {HeroViewsFile}");
                    }
                    pitch = cam.rotationY;
                    File.WriteAllText(labels, half == "dark-skeleton"
                        // The game's own key glyphs (1-5) down the right half: no custom labels.
                        ? "{}"
                        // 壱-伍 down the left half: slots 10 to 6 (keys 0 to 6).
                        : "{ \"<Keyboard>/0\": \"壱\", \"<Keyboard>/9\": \"弐\", \"<Keyboard>/8\": \"参\", \"<Keyboard>/7\": \"肆\", \"<Keyboard>/6\": \"伍\" }");
                    Options.wheelBackdrop = (int)look;
                    QuickSlotsPlus.RedrawQuickSlots();
                    QuickSlots.Select(knife);
                    yield return new WaitForSecondsRealtime(0.6f);
                    if (Wheel.Overlay != null && Wheel.Overlay.IsOpen)
                    {
                        Wheel.Overlay.Close(); // opened while lining up: the wheel won't open over it
                        yield return Frames(2);
                    }
                    Wheel.HoldForTest = true;
                    try
                    {
                        if (Check(Wheel.OpenWheel(), $"the wheel opened for {half}"))
                        {
                            var (x, y) = Wheel.WheelPosition(Mathf.Min(knife, Wheel.WheelSlots.Count - 1));
                            Wheel.SetPointer(x, y);
                            yield return new WaitForSecondsRealtime(0.5f);
                            yield return Shot("readme-", $"hero-{half}");
                        }
                    }
                    finally
                    {
                        Wheel.HoldForTest = false;
                        Wheel.CloseWheel(false);
                    }
                    yield return Frames(2);
                }
            }
            finally
            {
                Options.wheelSelect = selectWas;
                Core.WheelGeometry.TurnSectors = 0f;
                if (subtitles != null)
                {
                    subtitles.SetActive(subtitlesWere);
                }
                if (popups != null)
                {
                    popups.SetActive(popupsWere);
                }
                foreach (TechType type in added)
                {
                    Pickupable extra = Inventory.main.container.RemoveItem(type);
                    if (extra != null)
                    {
                        Object.Destroy(extra.gameObject);
                    }
                }
                if (saved != null)
                {
                    File.WriteAllText(labels, saved);
                }
                else
                {
                    File.Delete(labels);
                }
                cam.rotationX = startX;
                cam.rotationY = startY;
                Player.main.SetPosition(startPosition);
                if (life != null)
                {
                    life.invincible = wasInvincible;
                }
            }
            Check(true, "main picture halves saved");
#else
            Skip("The main picture is taken in Subnautica.");
            yield break;
#endif
        }

        /*
         * The README's pictures: the classic bar with custom labels in formal kanji numerals (壱弐参...), the
         * item wheel, and the overlay, each looking three ways around from where the save stands (pick
         * the best background), slightly up towards the light. customLabels.json is put back after.
         */
        private IEnumerator ReadmeShots()
        {
            AllowMore(150);
            string labels = Path.Combine(PluginFolder, LabelUtil.CustomLabelsFileName);
            string saved = File.Exists(labels) ? File.ReadAllText(labels) : null;
            MainCameraControl cam = MainCameraControl.main;
            float startX = cam != null ? cam.rotationX : 0f, startY = cam != null ? cam.rotationY : 0f;
            float originalX = startX;
            Vector3 startPosition = Player.main.transform.position;
            LiveMixin life = Player.main.liveMixin;
            bool wasInvincible = life != null && life.invincible;
            if (life != null)
            {
                life.invincible = true; // the Lost River's leviathans and its air
            }
            try
            {
                // Kanji numerals on the classic bar only; the wheel, overlay and popup show the game's own labels.
                string kanji;
#if SUBNAUTICA
                kanji = "{\n  \"<Keyboard>/1\": \"壱\", \"<Keyboard>/2\": \"弐\", \"<Keyboard>/3\": \"参\", \"<Keyboard>/4\": \"肆\", \"<Keyboard>/5\": \"伍\",\n  \"<Keyboard>/6\": \"陸\", \"<Keyboard>/7\": \"漆\", \"<Keyboard>/8\": \"捌\", \"<Keyboard>/9\": \"玖\", \"<Keyboard>/0\": \"拾\"\n}\n";
#else
                kanji = "{\n  \"1\": \"壱\", \"2\": \"弐\", \"3\": \"参\", \"4\": \"肆\", \"5\": \"伍\",\n  \"6\": \"陸\", \"7\": \"漆\", \"8\": \"捌\", \"9\": \"玖\", \"0\": \"拾\"\n}\n";
#endif
                // Keyboard prompts and labels: the virtual pad that loaded the save leaves the game on the
                // controller, which has no bindings for slots 1-10, so the labels would be empty.
#if SUBNAUTICA
                if (GameInput.input is GameInputSystem system)
                {
                    system.lastDevice = GameInput.Device.Keyboard;
                }
#else
                GameInput.lastDevice = GameInput.Device.Keyboard;
#endif
                // The classic bar: 10 slots, filled with as many different tools and items as there are.
                Options.quickbarStyle = (int)Core.QuickbarStyle.Classic;
                Options.slotCount = 10;
                Options.showLabels = true;
                Options.labelSize = 32; // bigger than the default 20, to show in a screenshot
                Options.labelXpos = 0; // centred, whatever the player has; above the icons, where a big label still fits on screen
                Options.labelYpos = 78;
                QuickSlotsPlus.RedrawQuickSlots();
                QuickSlots.DeselectImmediate();
                var items = Inventory.main.container.Where(item => item.item != null && IsEquippable(item))
                    .GroupBy(item => item.techType).Select(g => g.First()).Take(10).ToList();
                for (int i = 0; i < 10; i++)
                {
                    QuickSlots.Unbind(i);
                }
                for (int i = 0; i < items.Count; i++)
                {
                    QuickSlots.Bind(i, items[i]);
                }
                QuickSlots.Select(0);
                yield return Frames(5);

                // Here first, then (Subnautica) the blood kelp and the Lost River's ghost tree, by the game's own goto names.
                var places = new List<(string tag, Vector3? at)> { ("here", null) };
#if SUBNAUTICA
                // The biome command's spots first (one per biome), then goto's (bases and wrecks).
                var spots = new[] { BiomeConsoleCommand.main != null ? BiomeConsoleCommand.main.data : null, GotoConsoleCommand.main != null ? GotoConsoleCommand.main.data : null }
                    .Where(d => d != null && d.locations != null).SelectMany(d => d.locations).ToList();
                if (spots.Count > 0)
                {
                    Log("    teleport spots: " + string.Join(", ", spots.Select(l => l.name)));
                    foreach (var (tag, names) in new[] { ("blood-kelp", new[] { "bloodkelp" }), ("lost-river", new[] { "ghosttree", "lostriver" }) })
                    {
                        var spot = names.SelectMany(n => spots.Where(l => l.name.ToLowerInvariant().Replace(" ", "").Replace("_", "").Contains(n))).FirstOrDefault();
                        if (spot != null)
                        {
                            places.Add((tag, spot.position));
                        }
                    }
                }
#endif
                foreach (var (place, at) in places)
                {
                float? aimedY = null;
                if (at.HasValue)
                {
                    Player.main.SetPosition(at.Value);
                    // Let the world stream in around the new spot.
                    yield return new WaitForSecondsRealtime(8f);
                    if (cam != null && place == "lost-river")
                    {
                        // Face the ghost tree or a leviathan skeleton: the closest big one loaded.
                        var big = Object.FindObjectsOfType<Renderer>()
                            .Where(r => System.Text.RegularExpressions.Regex.IsMatch(r.name, "(?i)tree|skeleton|bones|ghost") && r.bounds.size.magnitude > 25f)
                            .OrderBy(r => (r.bounds.center - Player.main.transform.position).sqrMagnitude).Take(12).ToList();
                        Log("    lost river landmarks: " + string.Join(", ", big.Select(r => $"{r.name} {r.bounds.size.magnitude:0} m at {Vector3.Distance(r.bounds.center, Player.main.transform.position):0} m")));
                        if (big.Count > 0)
                        {
                            cam.LookAt(big[0].bounds.center);
                            yield return Frames(2);
                            startX = cam.rotationX - 0f;
                            aimedY = cam.rotationY;
                        }
                    }
                }
                for (int view = 0; view < 3; view++)
                {
                    if (cam != null)
                    {
                        cam.rotationX = startX + view * (aimedY.HasValue ? 35f : 120f);
                        cam.rotationY = aimedY ?? 12f;
                    }
                    File.WriteAllText(labels, kanji);
                    QuickSlotsPlus.RedrawQuickSlots();
                    yield return new WaitForSecondsRealtime(0.6f);
                    yield return Shot("readme-", $"classic-custom-labels-{place}-{view + 1}");

                    File.WriteAllText(labels, "{}");
                    Options.quickbarStyle = (int)Core.QuickbarStyle.ItemWheel;
                    QuickSlotsPlus.RedrawQuickSlots();
                    yield return Frames(3);
                    Wheel.HoldForTest = true;
                    try
                    {
                        if (Wheel.OpenWheel())
                        {
                            var (x, y) = Wheel.WheelPosition(Mathf.Min(2, Wheel.WheelSlots.Count - 1));
                            Wheel.SetPointer(x, y);
                            yield return new WaitForSecondsRealtime(0.5f);
                            yield return Shot("readme-", $"item-wheel-{place}-{view + 1}");
                            Wheel.CloseWheel(false);
                        }
                    }
                    finally
                    {
                        Wheel.HoldForTest = false;
                        Wheel.CloseWheel(false);
                    }
                    yield return Frames(2);
                    if (Wheel.OpenOverlay())
                    {
                        Wheel.Overlay.HoverForTest(1);
                        yield return new WaitForSecondsRealtime(0.5f);
                        yield return Shot("readme-", $"overlay-{place}-{view + 1}");
                        Wheel.Overlay.Close();
                    }
                    Wheel.Step(1);
                    yield return new WaitForSecondsRealtime(0.25f);
                    yield return Shot("readme-", $"hud-popup-{place}-{view + 1}");
                    yield return SwipeDone();
                    Options.quickbarStyle = (int)Core.QuickbarStyle.Classic;
                    QuickSlotsPlus.RedrawQuickSlots();
                    yield return Frames(3);
                }
                }
            }
            finally
            {
                if (saved != null)
                {
                    File.WriteAllText(labels, saved);
                }
                else
                {
                    File.Delete(labels);
                }
                if (cam != null)
                {
                    cam.rotationX = originalX;
                    cam.rotationY = startY;
                }
                if ((Player.main.transform.position - startPosition).sqrMagnitude > 1f)
                {
                    Player.main.SetPosition(startPosition);
                }
                if (life != null)
                {
                    life.invincible = wasInvincible;
                }
            }
            yield return Frames(2);
            Check(true, "README screenshots saved");
        }

        // The ring's drawn disc (dark or blur), not its root, which is only an anchor.
        private static RectTransform DrawnBackdrop(WheelRing ring)
        {
            Transform shown = new[] { "Backdrop", "BlurMask" }.Select(n => ring.Root.Find(n)).FirstOrDefault(b => b != null && b.gameObject.activeInHierarchy);
            return (RectTransform)(shown ?? ring.Root);
        }

        // A rect as a share of its root canvas: 0..1 across and up.
        private static Rect ShareOfScreen(RectTransform rect)
        {
            Canvas canvas = rect.GetComponentInParent<Canvas>();
            RectTransform root = (RectTransform)(canvas != null ? canvas.rootCanvas.transform : rect.root);
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector3 min = root.InverseTransformPoint(corners[0]);
            Vector3 max = root.InverseTransformPoint(corners[2]);
            Rect r = root.rect;
            return Rect.MinMaxRect((min.x - r.xMin) / r.width, (min.y - r.yMin) / r.height, (max.x - r.xMin) / r.width, (max.y - r.yMin) / r.height);
        }

        private static Rect ShareOfScreen(TextMeshProUGUI text)
        {
            RectTransform root = (RectTransform)text.canvas.rootCanvas.transform;
            Rect drawn = DrawnRect(text, root);
            Rect r = root.rect;
            return Rect.MinMaxRect((drawn.xMin - r.xMin) / r.width, (drawn.yMin - r.yMin) / r.height, (drawn.xMax - r.xMin) / r.width, (drawn.yMax - r.yMin) / r.height);
        }

        private IEnumerator MeasureLayouts(string at, Dictionary<string, Rect> parts)
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(2);
            QuickSlots.Select(filled[0]);
            foreach (Core.HudPosition position in new[] { Core.HudPosition.BottomRight, Core.HudPosition.BottomCenter, Core.HudPosition.TopLeft })
            {
                Options.hudPosition = (int)position;
                QuickSlotsPlus.RedrawQuickSlots();
                yield return Frames(3);
                Wheel.Step(1);
                yield return new WaitForSecondsRealtime(0.4f);
                if (Wheel.HudIcon != null)
                {
                    parts[$"{position} HUD icon"] = ShareOfScreen(Wheel.HudIcon.root);
                }
                if (Wheel.PopupIcons.Count > 0 && Wheel.PopupIcons[0].root.gameObject.activeInHierarchy)
                {
                    parts[$"{position} popup icon"] = ShareOfScreen(Wheel.PopupIcons[0].root);
                }
                if (position == Core.HudPosition.BottomRight)
                {
                    yield return LanguageShot(at, "hud-popup");
                }
                yield return SwipeDone();
            }
            Options.hudPosition = (int)Core.HudPosition.BottomRight;
            QuickSlotsPlus.RedrawQuickSlots();
            yield return Frames(3);

            Wheel.HoldForTest = true;
            try
            {
                if (Check(Wheel.OpenWheel(), $"{at}: the wheel opens"))
                {
                    var (x, y) = Wheel.WheelPosition(0);
                    Wheel.SetPointer(x, y);
                    yield return Frames(3);
                    parts["wheel backdrop"] = ShareOfScreen(DrawnBackdrop(Wheel.Ring));
                    parts["wheel centre icon"] = ShareOfScreen(Wheel.Ring.CentreIcon);
                    parts["wheel item name"] = ShareOfScreen(Wheel.Ring.NameText);
                    parts["wheel prompt"] = ShareOfScreen(Wheel.Ring.PromptLabel);
                    yield return LanguageShot(at, "wheel");
                    Wheel.CloseWheel(false);
                }
            }
            finally
            {
                Wheel.HoldForTest = false;
                Wheel.CloseWheel(false);
            }
            yield return Frames(2);
            if (Check(Wheel.OpenOverlay(), $"{at}: the overlay opens"))
            {
                Wheel.Overlay.HoverForTest(filled[1]);
                yield return Frames(3);
                parts["overlay backdrop"] = ShareOfScreen(DrawnBackdrop(Wheel.Overlay.Ring));
                parts["overlay item name"] = ShareOfScreen(Wheel.Overlay.Ring.NameText);
                yield return LanguageShot(at, "overlay");
                Wheel.Overlay.Close();
            }
            yield return Frames(2);

            if (IngameMenu.main != null)
            {
                IngameMenu.main.Open();
                yield return Frames(2);
                IngameMenu.main.ChangeSubscreen("Options");
                yield return Frames(5);
                uGUI_OptionsPanel panel = Object.FindObjectOfType<uGUI_OptionsPanel>();
                if (panel != null)
                {
                    string style = Language.main.Get("QuickbarStyle");
                    TextMeshProUGUI row = panel.GetComponentsInChildren<TextMeshProUGUI>(true).FirstOrDefault(t => t.text == style);
                    Transform pane = row != null ? row.transform : null;
                    while (pane != null && pane.parent != panel.panesContainer)
                    {
                        pane = pane.parent;
                    }
                    if (pane != null)
                    {
                        HarmonyLib.AccessTools.Method(typeof(uGUI_TabbedControlsPanel), "SetVisibleTab").Invoke(panel, new object[] { pane.GetSiblingIndex() });
                        UIUtils.ScrollToShowItemInCenter(row.transform);
                    }
                    yield return Frames(5);
                    Canvas.ForceUpdateCanvases();
                    parts["options panel"] = ShareOfScreen((RectTransform)panel.transform);
                    if (row != null)
                    {
                        // Its height only: the scroll position may differ a little.
                        Rect label = ShareOfScreen(row);
                        parts["options row label height"] = new Rect(0.5f - label.width / 2f, 0.5f, label.width, label.height);
                    }
                    yield return LanguageShot(at, "options");
                }
                IngameMenu.main.Close();
                yield return Frames(3);
            }
            QuickSlots.DeselectImmediate();
        }

        // Every character of text has a glyph in its font, its fallbacks or TMP's global fallbacks (rich text tags and sprites aside).
        private static List<char> MissingGlyphs(TextMeshProUGUI text)
        {
            string plain = System.Text.RegularExpressions.Regex.Replace(text.text ?? "", "<[^>]*>", "");
            var missing = new List<char>();
            foreach (char c in plain.Distinct())
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c) || char.IsSurrogate(c) || text.font == null)
                {
                    continue;
                }
                bool found = text.font.HasCharacter(c, true)
                    || (TMP_Settings.fallbackFontAssets != null && TMP_Settings.fallbackFontAssets.Any(f => f != null && f.HasCharacter(c, true)));
                if (!found)
                {
                    missing.Add(c);
                }
            }
            return missing;
        }

        // A shown text: every glyph there, and drawn inside the root canvas's width (not off the screen).
        private void CheckShownText(TextMeshProUGUI text, string where)
        {
            if (text == null || !text.gameObject.activeInHierarchy || string.IsNullOrEmpty(text.text))
            {
                return;
            }
            var missing = MissingGlyphs(text);
            Check(missing.Count == 0, $"{where}: \"{text.text}\" has every glyph" + (missing.Count > 0 ? $" (missing {string.Join(" ", missing.Select(c => $"U+{(int)c:X4}"))})" : ""));
            Canvas root = text.canvas != null ? text.canvas.rootCanvas : null;
            if (root != null)
            {
                Rect drawn = DrawnRect(text, root.transform);
                Rect screen = ((RectTransform)root.transform).rect;
                Check(drawn.xMin >= screen.xMin - 1f && drawn.xMax <= screen.xMax + 1f && drawn.yMin >= screen.yMin - 1f && drawn.yMax <= screen.yMax + 1f,
                    $"{where}: drawn on the screen ({drawn.xMin:0}..{drawn.xMax:0} x {drawn.yMin:0}..{drawn.yMax:0}, screen {screen.xMin:0}..{screen.xMax:0} x {screen.yMin:0}..{screen.yMax:0})");
            }
        }

        private IEnumerator LanguageWheelTexts(string language)
        {
            if (!SetUpWheelBar(out int[] filled))
            {
                yield break;
            }
            yield return Frames(2);
            Wheel.HoldForTest = true;
            try
            {
                if (Check(Wheel.OpenWheel(), $"{language}: the wheel opens"))
                {
                    // Each item's name, longest last: it sits above the ring, one line or wrapped, never spilling.
                    for (int i = 0; i < Wheel.WheelSlots.Count; i++)
                    {
                        var (x, y) = Wheel.WheelPosition(i);
                        Wheel.SetPointer(x, y);
                        yield return null;
                        CheckShownText(Wheel.Ring.NameText, $"{language} wheel, item {i + 1}'s name");
                    }
                    CheckShownText(Wheel.Ring.PromptLabel, $"{language} wheel prompt");
                    // The longest name shown, for the screenshot.
                    int longest = Enumerable.Range(0, Wheel.WheelSlots.Count)
                        .OrderByDescending(i => Language.main.Get(QuickSlots.binding[Wheel.WheelSlots[i]].techType.AsString()).Length).First();
                    var (lx, ly) = Wheel.WheelPosition(longest);
                    Wheel.SetPointer(lx, ly);
                    yield return Frames(3);
                    yield return LanguageShot(language, "wheel");
                    Wheel.CloseWheel(false);
                }
            }
            finally
            {
                Wheel.HoldForTest = false;
                Wheel.CloseWheel(false);
            }
            yield return Frames(2);
            if (Check(Wheel.OpenOverlay(), $"{language}: the overlay opens"))
            {
                Wheel.Overlay.HoverForTest(filled[1]);
                yield return null;
                CheckShownText(Wheel.Overlay.Ring.NameText, $"{language} overlay name");
                CheckShownText(Wheel.Overlay.Ring.PromptLabel, $"{language} overlay prompt");
                CheckTextsApart(Wheel.Overlay, $"{language} overlay");
                yield return LanguageShot(language, "overlay");
                QuickSlots.Unbind(filled[3]); // a tool for the picker
                yield return null;
                Wheel.Overlay.Choose(1);
                yield return null;
                if (Wheel.Overlay.PickingFor == 1)
                {
                    CheckShownText(Wheel.Overlay.TitleText, $"{language} picker title");
                    CheckShownText(Wheel.Overlay.Ring.NameText, $"{language} picker name");
                    CheckShownText(Wheel.Overlay.Ring.PromptLabel, $"{language} picker prompt");
                    CheckTextsApart(Wheel.Overlay, $"{language} picker");
                    yield return LanguageShot(language, "picker");
                }
                Wheel.Overlay.Close();
            }
            yield return Frames(2);
        }

        /*
         * The Mods tab of the options: each QuickSlots+ row's label in this language, with every glyph,
         * inside its row: long ones wrap onto more lines rather than running past the row or under the control.
         */
        private IEnumerator LanguageOptionTexts(string language, Dictionary<string, string> keys)
        {
            var labelKeys = typeof(StandardConfig).GetFields()
                .SelectMany(f => f.GetCustomAttributes(true))
                .Select(a => a.GetType().GetProperty("Label")?.GetValue(a) as string)
                .Where(k => !string.IsNullOrEmpty(k) && keys.ContainsKey(k))
                .Distinct().ToList();
            if (IngameMenu.main == null)
            {
                Skip("No in-game menu to open the options from.");
                yield break;
            }
            IngameMenu.main.Open();
            yield return Frames(2);
            IngameMenu.main.ChangeSubscreen("Options");
            yield return Frames(5);
            uGUI_OptionsPanel panel = Object.FindObjectOfType<uGUI_OptionsPanel>();
            if (!Check(panel != null, $"{language}: the options panel opens"))
            {
                IngameMenu.main.Close();
                yield break;
            }
            var wanted = labelKeys.ToDictionary(k => Language.main.Get(k), k => k);
            var rows = panel.GetComponentsInChildren<TextMeshProUGUI>(true).Where(t => t.text != null && wanted.ContainsKey(t.text)).ToList();
            // Show the pane our rows are on (the Mods tab), so they are laid out.
            Transform pane = rows.Count > 0 ? rows[0].transform : null;
            while (pane != null && pane.parent != panel.panesContainer)
            {
                pane = pane.parent;
            }
            if (pane != null)
            {
                HarmonyLib.AccessTools.Method(typeof(uGUI_TabbedControlsPanel), "SetVisibleTab").Invoke(panel, new object[] { pane.GetSiblingIndex() });
            }
            yield return Frames(3);
            Canvas.ForceUpdateCanvases();
            var found = new HashSet<string>(rows.Select(t => wanted[t.text]));
            var notFound = labelKeys.Where(k => !found.Contains(k)).ToList();
            Check(notFound.Count == 0, $"{language} options: every QuickSlots+ row is on the Mods tab ({found.Count} of {labelKeys.Count}" + (notFound.Count > 0 ? "; not found: " + string.Join(", ", notFound) : "") + ")");
            int wrapped = 0;
            var spilled = new List<string>();
            var noGlyph = new List<string>();
            foreach (TextMeshProUGUI label in rows.Where(t => t.gameObject.activeInHierarchy))
            {
                label.ForceMeshUpdate();
                float width = label.rectTransform.rect.width;
                float drawn = label.textBounds.size.x;
                if (label.textInfo.lineCount > 1)
                {
                    wrapped++;
                }
                if (drawn > width + 2f || label.isTextOverflowing)
                {
                    spilled.Add($"\"{label.text}\" {drawn:0}/{width:0} px");
                }
                var missing = MissingGlyphs(label);
                if (missing.Count > 0)
                {
                    noGlyph.Add($"\"{label.text}\" (U+{(int)missing[0]:X4})");
                }
            }
            Check(spilled.Count == 0, $"{language} options: every label fits its row, {wrapped} wrapped onto more lines" + (spilled.Count > 0 ? "; spilling: " + string.Join(", ", spilled) : ""));
            Check(noGlyph.Count == 0, $"{language} options: every label has all its glyphs" + (noGlyph.Count > 0 ? "; missing in " + string.Join(", ", noGlyph) : ""));
            // The QuickSlots+ rows on screen, the wheel ones (the longest labels) in the middle.
            TextMeshProUGUI middle = rows.FirstOrDefault(r => wanted[r.text] == "WheelShowLabels") ?? rows.FirstOrDefault();
            if (middle != null)
            {
                UIUtils.ScrollToShowItemInCenter(middle.transform);
                yield return Frames(5);
                yield return LanguageShot(language, "options");
            }
            IngameMenu.main.Close();
            yield return Frames(3);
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
            private int quickbarStyle, hudPosition, overlayPause, wheelSelect;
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
                    wheelSelect = options.wheelSelect,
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
                options.wheelSelect = wheelSelect;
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
