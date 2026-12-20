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
    // Every language: the options rows and the wheel texts fit and have every glyph, with screenshots.
    public partial class SelfTestRunner
    {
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
    }
}
#endif
