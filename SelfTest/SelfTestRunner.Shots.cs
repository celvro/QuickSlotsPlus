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
    // Screenshots and layout checks at several resolutions, and the README pictures (run by name).
    public partial class SelfTestRunner
    {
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

        // Times of day for the main picture (DayNightCycle's day scalar: sunrise 0.125, noon 0.5, sunset 0.875).
        // 0.3 (morning) gave the deepest red on the grass on 2026-12-20; noon is bluer, evening greener. The Lost
        // River is too deep for the light to change, so it is shot at the first time only.
        private static readonly float[] HeroTimes = { 0.3f, 0.25f };

        // Degrees each half is tilted further down than its saved view (the same for both, so the halves stay level
        // at the join): more of the grass comes up the picture. About 12 puts the red a little past halfway up.
        private static readonly float[] HeroTilts = { 10f, 12f, 14f, 16f };

        // Sets the time of day without the "daynight" command's on-screen message, and stops the clock there.
        private static void SetTimeOfDay(float scalar)
        {
            DayNightCycle cycle = DayNightCycle.main;
            if (cycle == null)
            {
                return;
            }
            cycle.timePassedAsDouble += 1200.0 - cycle.timePassedAsDouble % 1200.0 + scalar * 1200.0;
            cycle._dayNightSpeed = 0f;
            cycle.skipTimeMode = false;
            cycle.UpdateAtmosphere();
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
            int selectWas = Options.wheelSelect, hudWas = Options.hudPosition;
            double timeWas = DayNightCycle.main != null ? DayNightCycle.main.timePassedAsDouble : 0.0;
            try
            {
                if (GameInput.input is GameInputSystem system)
                {
                    system.lastDevice = GameInput.Device.Keyboard;
                }
                Options.quickbarStyle = (int)Core.QuickbarStyle.ItemWheel;
                Options.slotCount = 10;
                Options.wheelShowLabels = true;
                Options.hudPosition = (int)Core.HudPosition.BottomCenter; // the equipped item's icon under the wheel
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
                    // Each half tilted further down by each of HeroTilts, and the grass half at each of HeroTimes (the
                    // light changes the water's colour). The plain name is the first time, untilted; the others are
                    // named -t<time>-a<degrees down>.
                    Vector3 at = Player.main.transform.position;
                    float level = cam.rotationY;
                    float[] times = half == "blur-grassy" ? HeroTimes : new[] { HeroTimes[0] };
                    foreach (float time in times)
                    {
                        SetTimeOfDay(time);
                        foreach (float tilt in HeroTilts)
                        {
                            Player.main.SetPosition(at); // the player drifts while the light settles
                            cam.rotationY = level - tilt;
                            yield return new WaitForSecondsRealtime(1f); // the light settles
                            // The knife in hand, not only selected: the draw animation takes a moment.
                            if (QuickSlots.activeSlot != knife)
                            {
                                QuickSlots.Select(knife);
                            }
                            for (float waited = 0f; waited < 3f && Inventory.main.GetHeld()?.GetTechType() != TechType.Knife; waited += 0.1f)
                            {
                                yield return new WaitForSecondsRealtime(0.1f);
                            }
                            yield return new WaitForSecondsRealtime(0.8f);
                            Wheel.HoldForTest = true;
                            try
                            {
                                if (Check(Wheel.OpenWheel(), $"the wheel opened for {half} at {time:0.00}, {tilt} degrees down"))
                                {
                                    var (x, y) = Wheel.WheelPosition(Mathf.Min(knife, Wheel.WheelSlots.Count - 1));
                                    Wheel.SetPointer(x, y);
                                    yield return new WaitForSecondsRealtime(0.5f);
                                    yield return Shot("readme-", time == HeroTimes[0] && tilt == 0f ? $"hero-{half}" : $"hero-{half}-t{time * 100:00}-a{tilt:00}");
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
                    Player.main.SetPosition(at);
                    cam.rotationY = level;
                }
            }
            finally
            {
                Options.wheelSelect = selectWas;
                Options.hudPosition = hudWas;
                if (DayNightCycle.main != null)
                {
                    DayNightCycle.main.timePassedAsDouble = timeWas;
                    DayNightCycle.main._dayNightSpeed = 1f;
                    DayNightCycle.main.UpdateAtmosphere();
                }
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
    }
}
#endif
