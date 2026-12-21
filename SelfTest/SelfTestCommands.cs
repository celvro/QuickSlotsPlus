#if SELFTEST
using System.Collections;
using System.IO;
using System.Linq;
using Nautilus.Commands;
using Nautilus.Handlers;
using UnityEngine;

namespace QuickSlotsPlus.SelfTest
{
    /*
     * Console commands for the in-game self-test. Only compiled into builds made with /p:SelfTest=true;
     * see TESTING.md. Open the dev console (Shift+Enter, or F3 then the console toggle) in a loaded save.
     */
    public static class SelfTestCommands
    {
        public static void Register()
        {
            ConsoleCommandsHandler.RegisterConsoleCommands(typeof(SelfTestCommands));
            QuickSlotsPlus.logger.LogInfo("SELF-TEST BUILD: qsp_selftest runs by itself once a save has loaded (or type it in the dev console). Do not ship this DLL.");
            // Made again on each scene load: in Subnautica one made at plugin load is gone before the menu.
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += (_, _) => EnsureLoader();
            EnsureLoader();
        }

        private static SaveLoader loader;

        private static void EnsureLoader()
        {
            if (loader != null)
            {
                return;
            }
            var holder = new GameObject("QuickSlotsPlus SaveLoader");
            Object.DontDestroyOnLoad(holder);
            loader = holder.AddComponent<SaveLoader>();
        }

        // tools\Run-SelfTest.ps1 (and WheelReload, before it quits) writes this file: at the main menu, the
        // self-test build loads the newest save by itself.
        private static string LoadFlag => Path.Combine(BepInEx.Paths.BepInExRootPath, "QuickSlotsPlus-selftest-load");

        // tools\Run-SelfTest.ps1 -NewGame writes this instead: a new Survival game is started, its opening cutscene
        // plays out, and the run starts in the lifepod's intro, without saving (the intro can't be saved).
        private static string NewGameFlag => Path.Combine(BepInEx.Paths.BepInExRootPath, "QuickSlotsPlus-selftest-newgame");

        private static bool newGame;

        /*
         * Loads the newest save from the main menu when LoadFlag exists, as its save button would. A virtual
         * pad (tools\Press-Pad.py) worked in Subnautica only: Below Zero reads controllers through Unity's
         * legacy input, whose raw input can't open the virtual HID device ("<RI.Hid> Failed to get
         * preparsed data" in Player.log), so its presses never arrived. This needs no window in front either.
         */
        private sealed class SaveLoader : MonoBehaviour
        {
            private float nextTry;
            private bool panelOpened;

            private void Update()
            {
                if (Time.unscaledTime < nextTry || uGUI_MainMenu.main == null || !(File.Exists(LoadFlag) || File.Exists(NewGameFlag)))
                {
                    panelOpened = false;
                    return;
                }
                nextTry = Time.unscaledTime + 1f;
#if SUBNAUTICA
                if (File.Exists(NewGameFlag))
                {
                    File.Delete(NewGameFlag);
                    newGame = true;
                    QuickSlotsPlus.logger.LogInfo("Self-test: starting a new Survival game; the run starts once its intro cutscene is over.");
                    var presser = new GameObject("QuickSlotsPlus Intro Presser");
                    Object.DontDestroyOnLoad(presser);
                    presser.AddComponent<IntroPresser>();
                    uGUI_MainMenu.main.OnButtonSurvival();
                    return;
                }
#endif
                // The buttons are named "Saved<date ticks>": the largest is the newest.
                MainMenuLoadButton newest = Resources.FindObjectsOfTypeAll<MainMenuLoadButton>()
                    .Where(b => b.gameObject.scene.IsValid() && !b.IsEmpty() && b.gameObject.name.StartsWith("Saved"))
                    .OrderByDescending(b => long.TryParse(b.gameObject.name.Substring(5), out long ticks) ? ticks : 0L)
                    .FirstOrDefault();
                if (newest == null)
                {
                    if (!panelOpened)
                    {
                        panelOpened = true;
                        uGUI_MainMenu.main.OnButtonLoad(); // the saved games list, which makes the buttons
                    }
                    return;
                }
                File.Delete(LoadFlag);
                QuickSlotsPlus.logger.LogInfo($"Self-test: loading the newest save ({newest.saveGame}).");
                newest.Load();
            }
        }

        private static bool autoStarted;

#if SUBNAUTICA
        /*
         * A new game stops on a black "Press any button to continue" screen before its cutscene: one key press, once
         * that text is up, as a player gives it. The cutscene then plays out untouched.
         */
        private sealed class IntroPresser : MonoBehaviour
        {
            private float startedAt;

            private void Start() => startedAt = Time.unscaledTime;

            private void Update()
            {
                uGUI_SceneIntro intro = Object.FindObjectOfType<uGUI_SceneIntro>();
                string waiting = Language.main != null ? Language.main.Get("PressAnyButton") : null;
                if (intro != null && intro.mainText != null && intro.mainText.text != null && intro.mainText.text.text == waiting)
                {
                    QuickSlotsPlus.logger.LogInfo("Self-test: pressing a key at \"Press any button to continue\".");
                    Patches.FakeButtons.AnyKey();
                    Destroy(gameObject);
                }
                else if (Time.unscaledTime - startedAt > 600f)
                {
                    Destroy(gameObject);
                }
            }
        }
#endif

        /// <summary>For WheelReload: run only these tests once the next save has loaded (the autostart is armed again).</summary>
        internal static void RunAfterNextLoad(string only)
        {
            File.WriteAllText(OnlyFlag, only);
            File.WriteAllText(LoadFlag, "");
            autoStarted = false;
        }

        /*
         * Called from uGUI_QuickSlots.Init, i.e. once the HUD of a loaded world exists. The starter lives
         * on the quickbar's own object: one made at plugin load was gone by the time a save had loaded,
         * so the run never started.
         */
        internal static void ArmAutoStart(Component hud)
        {
            if (!autoStarted && hud.GetComponent<AutoStart>() == null)
            {
                hud.gameObject.AddComponent<AutoStart>();
            }
        }

        /*
         * Runs the self-test once per game launch, a second after the save has finished loading (the
         * loading screen is gone and the player is in the world), so a test run needs no typing in the
         * console. Logs how long the load took to settle, to keep the wait honest.
         */
        private sealed class AutoStart : MonoBehaviour
        {
            private const float SettleSeconds = 1f;
            private float armedAt = -1f;
            private float readyAt = -1f;

            private void Start()
            {
                armedAt = Time.unscaledTime;
            }

            private void Update()
            {
                if (autoStarted)
                {
                    Destroy(this);
                    return;
                }
                Player player = Player.main;
                bool loaded = player != null && Inventory.main != null && !WaitScreen.IsWaiting
                    && player.GetMode() == Player.Mode.Normal && !player.cinematicModeActive;
#if SUBNAUTICA
                // A new game: in the lifepod, once the opening cutscene has handed over to the intro.
                loaded &= !newGame || (IntroLifepodDirector.IsActive && !uGUI.isIntro);
#endif
                if (!loaded)
                {
                    readyAt = -1f;
                    return;
                }
                if (readyAt < 0f)
                {
                    readyAt = Time.unscaledTime + SettleSeconds;
                    QuickSlotsPlus.logger.LogInfo($"Self-test: world loaded {Time.unscaledTime - armedAt:0.0} s after the HUD was built; starting in {SettleSeconds} s.");
                    return;
                }
                if (Time.unscaledTime >= readyAt)
                {
                    autoStarted = true;
                    string only = null;
                    if (File.Exists(OnlyFlag))
                    {
                        only = File.ReadAllText(OnlyFlag).Trim();
                        File.Delete(OnlyFlag);
                    }
                    // Started by itself (tools\Run-SelfTest.ps1): save first, so the next run loads the same.
                    QuickSlotsPlus.logger.LogInfo(StartSelfTest(only, saveFirst: !newGame));
                    if (File.Exists(TourFlag))
                    {
                        string folder = File.ReadAllText(TourFlag).Trim();
                        File.Delete(TourFlag);
                        var host = new GameObject("QuickSlotsPlus Layout Tour");
                        Object.DontDestroyOnLoad(host);
                        host.AddComponent<LayoutTour>().folder = folder;
                    }
                    Destroy(this);
                }
            }
        }

        // tools\Run-SelfTest.ps1 -Tour writes this file, holding the folder for the screenshots; the next
        // run then shows every HUD layout after the self-test.
        private static string TourFlag => Path.Combine(BepInEx.Paths.BepInExRootPath, "QuickSlotsPlus-tour");

        // tools\Run-SelfTest.ps1 -Only "<names>" writes this file: the next run does only those tests (SelfTestRunner.Picked).
        private static string OnlyFlag => Path.Combine(BepInEx.Paths.BepInExRootPath, "QuickSlotsPlus-selftest-only");

        /*
         * After the self-test: shows the HUD popup in every position, with keyboard and then controller
         * prompts, and saves a screenshot of each from the game itself, so the window needs no focus.
         * The prompts' device is set directly, as a key press or a stick nudge would set it.
         */
        private sealed class LayoutTour : MonoBehaviour
        {
            internal string folder;

#if SUBNAUTICA
            private const string GameTag = "sn";
#else
            private const string GameTag = "bz";
#endif

            private static void UseDevice(GameInput.Device device)
            {
#if SUBNAUTICA
                if (GameInput.input is GameInputSystem system)
                {
                    system.lastDevice = device;
                }
#else
                GameInput.lastDevice = device;
#endif
            }

            private IEnumerator Shot(string name)
            {
                string file = Path.Combine(folder, name + ".png");
                ScreenCapture.CaptureScreenshot(file);
                yield return new WaitForSecondsRealtime(0.3f);
                QuickSlotsPlus.logger.LogInfo($"TOUR shot {file}");
            }

            /*
             * All three wheels (quick select, the overlay and the PDA's assign wheel) with 4 to 20
             * slots, filled with as many different bindable items as the inventory has, to see where
             * they get crowded; and at 10 slots with the blur backdrop too.
             */
            private IEnumerator SlotCounts()
            {
                var options = QuickSlotsPlus.Options;
                QuickSlots slots = Inventory.main.quickSlots;
                int countWas = options.slotCount;
                int backdropWas = options.wheelBackdrop;
                var bound = (InventoryItem[])slots.binding.Clone();
                // The test save may not carry 20 things to bind: spawn tools (the game's own "item" command) until it does.
                string[] tools = { "Knife", "Flashlight", "Builder", "Scanner", "Seaglide", "AirBladder", "Welder", "LaserCutter",
                    "StasisRifle", "PropulsionCannon", "RepulsionCannon", "Beacon", "Flare", "DiveReel", "Gravsphere", "Constructor",
                    "HeatBlade", "SpyPenguinRemote", "MetalDetector", "Thumper", "TeleportationTool", "FirstAidKit", "FilteredWater", "NutrientBlock", "Pipe", "PipeSurfaceFloater" };
                // Room for them first: the test save's other things (materials, food) go, as they would fill the inventory.
                if (Inventory.main.container.Count(i => i.item != null && Inventory.main.GetCanBindItem(i)) < 20)
                {
                    foreach (InventoryItem other in Inventory.main.container.ToList())
                    {
                        if (other.item != null && !Inventory.main.GetCanBindItem(other))
                        {
                            Inventory.main.container.RemoveItem(other.item, true);
                            Object.Destroy(other.item.gameObject);
                        }
                    }
                    yield return null;
                }
                foreach (string tool in tools)
                {
                    int bindable = Inventory.main.container.Count(i => i.item != null && Inventory.main.GetCanBindItem(i));
                    if (bindable >= 20)
                    {
                        break;
                    }
                    if (System.Enum.TryParse(tool, out TechType type) && Inventory.main.container.All(i => i.techType != type))
                    {
                        DevConsole.SendConsoleCommand("item " + tool);
                        yield return new WaitForSecondsRealtime(0.3f);
                    }
                }
                var items = new System.Collections.Generic.List<InventoryItem>();
                foreach (InventoryItem candidate in Inventory.main.container)
                {
                    if (candidate.item != null && Inventory.main.GetCanBindItem(candidate) && items.All(i => i.techType != candidate.techType))
                    {
                        items.Add(candidate);
                    }
                }
                // Then second copies, so quick select (filled slots only) gets past the item kinds the save has.
                foreach (InventoryItem candidate in Inventory.main.container)
                {
                    if (candidate.item != null && Inventory.main.GetCanBindItem(candidate) && !items.Contains(candidate))
                    {
                        items.Add(candidate);
                    }
                }
                UseDevice(GameInput.Device.Keyboard);
                try
                {
                    foreach (var (count, backdrop) in new[] { (4, 1), (8, 1), (12, 1), (16, 1), (20, 1), (10, 0) })
                    {
                        options.wheelBackdrop = backdrop;
                        options.slotCount = count;
                        QuickSlotsPlus.RedrawQuickSlots();
                        yield return null;
                        slots = Inventory.main.quickSlots;
                        slots.DeselectImmediate();
                        for (int i = 0; i < slots.slotCount; i++)
                        {
                            slots.Unbind(i);
                        }
                        for (int i = 0; i < count && i < items.Count; i++)
                        {
                            slots.Bind(i, items[i]);
                        }
                        yield return null;
                        string tag = $"{GameTag}-{(backdrop == 1 ? "blur" : "dark")}-{count:00}";
                        var wheel = Utility.ItemWheel.Instance;

                        wheel.HoldForTest = true;
                        if (wheel.OpenWheel(false))
                        {
                            var (x, y) = wheel.WheelPosition(1);
                            wheel.SetPointer(x, y);
                            yield return new WaitForSecondsRealtime(0.3f);
                            yield return Shot($"{tag}-wheel");
                            if (count == 8)
                            {
                                // Part way out and off to one side: the light comes from that spot in the cone.
                                float side = (Core.WheelGeometry.AngleOf(1, count) + 15f) * Mathf.Deg2Rad;
                                float part = Mathf.Sqrt(x * x + y * y) * 0.62f;
                                wheel.SetPointer(Mathf.Cos(side) * part, Mathf.Sin(side) * part);
                                yield return new WaitForSecondsRealtime(0.2f);
                                yield return Shot($"{tag}-wheel-half");
                                // Centred: the same glow in the middle circle.
                                wheel.SetPointer(0f, 0f);
                                yield return new WaitForSecondsRealtime(0.2f);
                                yield return Shot($"{tag}-wheel-centre");
                            }
                        }
                        wheel.HoldForTest = false;
                        wheel.CloseWheel(false);
                        yield return new WaitForSecondsRealtime(0.2f);

                        if (wheel.OpenOverlay(false))
                        {
                            wheel.Overlay.HoverForTest(1);
                            yield return new WaitForSecondsRealtime(0.3f);
                            yield return Shot($"{tag}-overlay");
                            if (count == 8)
                            {
                                // The item picker for an emptied slot, in its box.
                                InventoryItem was = slots.binding[1];
                                slots.Unbind(1);
                                wheel.Overlay.Choose(1);
                                yield return new WaitForSecondsRealtime(0.3f);
                                yield return Shot($"{tag}-picker");
                                wheel.Overlay.Close();
                                if (was != null)
                                {
                                    slots.Bind(1, was);
                                }
                                yield return new WaitForSecondsRealtime(0.2f);
                                wheel.OpenOverlay(false);
                                yield return new WaitForSecondsRealtime(0.2f);
                            }
                            wheel.Overlay.Close();
                        }
                        yield return new WaitForSecondsRealtime(0.2f);

                        PDA pda = Player.main.GetPDA();
                        if (items.Count > 0 && pda != null)
                        {
                            pda.Open(PDATab.Inventory);
                            yield return new WaitForSecondsRealtime(1.2f);
                            if (wheel.OpenAssignWheel(items[0], false))
                            {
                                var (x, y) = wheel.WheelPosition(count - 1);
                                wheel.SetPointer(x, y);
                                yield return new WaitForSecondsRealtime(0.3f);
                                yield return Shot($"{tag}-pda");
                                wheel.CloseWheel(false);
                            }
                            pda.Close();
                            yield return new WaitForSecondsRealtime(1.2f);
                        }
                    }
                }
                finally
                {
                    options.wheelBackdrop = backdropWas;
                    options.slotCount = countWas;
                    QuickSlotsPlus.RedrawQuickSlots();
                    slots = Inventory.main.quickSlots;
                    for (int i = 0; i < slots.slotCount; i++)
                    {
                        slots.Unbind(i);
                    }
                    for (int i = 0; i < bound.Length && i < slots.slotCount; i++)
                    {
                        if (bound[i] != null)
                        {
                            slots.Bind(i, bound[i]);
                        }
                    }
                }
            }

            private IEnumerator Start()
            {
                while (SelfTestRunner.Running)
                {
                    yield return null;
                }
                // After the self-test's own summary, so the wheels it opens are not taken for tests still running.
                ErrorMessage.AddMessage("QuickSlots+ tour: taking screenshots of the wheels, about a minute...");
                var options = QuickSlotsPlus.Options;
                int style = options.quickbarStyle, position = options.hudPosition;
                float seconds = options.hudPopupSeconds;
                bool labels = options.wheelShowLabels;
                Directory.CreateDirectory(folder);
                try
                {
                    options.quickbarStyle = (int)Core.QuickbarStyle.ItemWheel;
                    options.wheelShowLabels = true;
                    options.hudPopupSeconds = 10;
                    foreach (var (name, device) in new[] { ("keyboard", GameInput.Device.Keyboard), ("pad", GameInput.Device.Controller) })
                    {
                        foreach (Core.HudPosition at in System.Enum.GetValues(typeof(Core.HudPosition)))
                        {
                            UseDevice(device);
                            options.hudPosition = (int)at;
                            QuickSlotsPlus.RedrawQuickSlots();
                            yield return null;
                            Utility.ItemWheel.Instance?.Step(1);
                            yield return new WaitForSecondsRealtime(0.3f);
                            string file = Path.Combine(folder, $"{GameTag}-{name}-{at}.png");
                            ScreenCapture.CaptureScreenshot(file);
                            yield return new WaitForSecondsRealtime(0.3f);
                            QuickSlotsPlus.logger.LogInfo($"TOUR shot {file}");
                        }

                        // The wheel itself, with its Select / Clear / Close prompt.
                        var wheel = Utility.ItemWheel.Instance;
                        if (wheel != null)
                        {
                            UseDevice(device);
                            wheel.HoldForTest = true;
                            if (wheel.OpenWheel(device == GameInput.Device.Controller))
                            {
                                var (x, y) = wheel.WheelPosition(1);
                                wheel.SetPointer(x, y);
                                yield return new WaitForSecondsRealtime(0.3f);
                                yield return Shot($"{GameTag}-{name}-wheel");
                            }
                            wheel.HoldForTest = false;
                            wheel.CloseWheel(false);
                            yield return new WaitForSecondsRealtime(0.3f);

                            // The PDA's assign wheel, over an item in the inventory.
                            InventoryItem item = null;
                            foreach (InventoryItem candidate in Inventory.main.container)
                            {
                                if (candidate.item != null && Inventory.main.GetCanBindItem(candidate))
                                {
                                    item = candidate;
                                    break;
                                }
                            }
                            PDA pda = Player.main.GetPDA();
                            if (item != null && pda != null)
                            {
                                pda.Open(PDATab.Inventory);
                                yield return new WaitForSecondsRealtime(1.2f);
                                UseDevice(device);
                                if (wheel.OpenAssignWheel(item, device == GameInput.Device.Controller))
                                {
                                    var (x, y) = wheel.WheelPosition(wheel.WheelSlots.Count - 1);
                                    wheel.SetPointer(x, y);
                                    yield return new WaitForSecondsRealtime(0.3f);
                                    yield return Shot($"{GameTag}-{name}-pda-assign");
                                    wheel.CloseWheel(false);
                                }
                                pda.Close();
                                yield return new WaitForSecondsRealtime(1.2f);
                            }
                        }
                    }
                    yield return SlotCounts();
                }
                finally
                {
                    options.quickbarStyle = style;
                    options.hudPosition = position;
                    options.hudPopupSeconds = seconds;
                    options.wheelShowLabels = labels;
                    QuickSlotsPlus.RedrawQuickSlots();
                    QuickSlotsPlus.logger.LogInfo("TOUR done");
                    ErrorMessage.AddMessage("QuickSlots+ tour: done");
                    Destroy(gameObject);
                }
            }
        }

        [ConsoleCommand("qsp_selftest")]
        public static string RunSelfTest() => StartSelfTest(null, saveFirst: false);

        // only: run just the tests whose names start with it (null or empty: all of them).
        private static string StartSelfTest(string only, bool saveFirst)
        {
            if (SelfTestRunner.Running)
            {
                return "QuickSlots+ self-test is already running.";
            }

            var host = new GameObject("QuickSlotsPlus SelfTest");
            Object.DontDestroyOnLoad(host);
            var runner = host.AddComponent<SelfTestRunner>();
            runner.Only = string.IsNullOrEmpty(only) ? null : only;
            runner.SaveFirst = saveFirst;
            return "QuickSlots+ self-test started" + (string.IsNullOrEmpty(only) ? "" : $" (only \"{only}\" tests)") + ". Don't touch the keyboard until it reports back (about 10 seconds).";
        }

        /*
         * qsp_layout <position 0-4> <icon size>: switches to the item wheel with that
         * HUD layout (in memory only) and steps to the next item so the popup shows, for comparing
         * layouts in screenshots. qsp_layout off goes back to the saved settings.
         */
        [ConsoleCommand("qsp_layout")]
        public static string Layout(string position, float iconSize = 88)
        {
            var options = QuickSlotsPlus.Options;
            if (position == "off")
            {
                options.Load();
                QuickSlotsPlus.RedrawQuickSlots();
                return "Layout back to the saved settings.";
            }
            options.quickbarStyle = (int)Core.QuickbarStyle.ItemWheel;
            options.hudPosition = Mathf.Clamp(int.TryParse(position, out int p) ? p : 0, 0, 4);
            options.hudIconSize = iconSize;
            options.hudPopupSeconds = 10;
            QuickSlotsPlus.RedrawQuickSlots();
            Utility.ItemWheel.Instance?.Step(1);
            return $"Layout {options.Position}, icon {iconSize}, popup {Core.HudLayout.PopupIconSize(iconSize)}.";
        }
    }
}
#endif
