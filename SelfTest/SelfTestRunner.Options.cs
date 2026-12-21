#if SELFTEST
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using QuickSlotsPlus.Patches;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace QuickSlotsPlus.SelfTest
{
    // QuickSlots+'s own fixes to its options rows (OptionRows_Patch), with the panel left open across a language change.
    public partial class SelfTestRunner
    {
        private IEnumerator OptionRows()
        {
            AllowMore(15);
#if SUBNAUTICA
            SavedNoneCleared();
#endif
            if (IngameMenu.main == null)
            {
                Skip("No in-game menu to open the options from.");
                yield break;
            }
            string original = Language.main.GetCurrentLanguage();
            IngameMenu.main.Open();
            yield return Frames(2);
            IngameMenu.main.ChangeSubscreen("Options");
            yield return Frames(5);
            try
            {
                uGUI_OptionsPanel panel = Object.FindObjectOfType<uGUI_OptionsPanel>();
                if (!Check(panel != null, "the options panel opens"))
                {
                    yield break;
                }
                List<OptionRow> rows = panel.GetComponentsInChildren<OptionRow>(true).ToList();
                var missing = OptionRows_Patch.Rows.Keys.Except(rows.Select(r => r.GetComponentInChildren<TranslationLiveUpdate>(true)?.translationKey)).ToList();
                Check(missing.Count == 0, $"every QuickSlots+ options row gets the fixes ({rows.Count} of {OptionRows_Patch.Rows.Count}" + (missing.Count > 0 ? "; not: " + string.Join(", ", missing) : "") + ")");
                if (rows.Count == 0)
                {
                    yield break;
                }
                Transform pane = rows[0].transform;
                while (pane != null && pane.parent != panel.panesContainer)
                {
                    pane = pane.parent;
                }
                if (pane != null)
                {
                    HarmonyLib.AccessTools.Method(typeof(uGUI_TabbedControlsPanel), "SetVisibleTab").Invoke(panel, new object[] { pane.GetSiblingIndex() });
                }
                yield return Frames(5);

                var tooltips = rows.Select(r => r.Caption.GetComponent<LiveTooltip>()).Where(t => t != null).ToList();
                int expected = OptionRows_Patch.Rows.Values.Count(t => t != null);
                int nautilusLeft = rows.Sum(r => r.Caption.GetComponents<MonoBehaviour>().Count(c => c is ITooltip && c.GetType().Namespace == "Nautilus.Options"));
                Check(tooltips.Count == expected && nautilusLeft == 0, $"every row with a tooltip has the live one ({tooltips.Count} of {expected}, {nautilusLeft} of Nautilus's left)");

                foreach (string language in new[] { "German", "English" })
                {
                    Language.main.SetCurrentLanguage(language);
                    yield return Frames(6);
                    var stale = rows.Where(r => r.Caption.text != Language.main.Get(r.GetComponentInChildren<TranslationLiveUpdate>(true).translationKey)).Select(r => r.Caption.text).ToList();
                    Check(stale.Count == 0, $"{language}, panel left open: every caption follows the language" + (stale.Count > 0 ? ": " + string.Join(", ", stale) : ""));
                    var wrongTips = tooltips.Where(t => TooltipText(t) != Language.main.Get(t.Key)).Select(t => t.Key).ToList();
                    Check(wrongTips.Count == 0, $"{language}, panel left open: every tooltip follows the language" + (wrongTips.Count > 0 ? ": " + string.Join(", ", wrongTips) : ""));
                    Canvas.ForceUpdateCanvases();
                    int wrapped = 0;
                    var cut = new List<string>();
                    foreach (OptionRow row in rows.Where(r => r.gameObject.activeInHierarchy))
                    {
                        row.Caption.ForceMeshUpdate();
                        if (row.Caption.textInfo.lineCount > 1)
                        {
                            wrapped++;
                        }
                        float need = row.Caption.preferredHeight;
                        float have = ((RectTransform)row.transform).rect.height;
                        if (have + 1f < need || row.Caption.isTextOverflowing)
                        {
                            cut.Add($"\"{row.Caption.text}\" {have:0}/{need:0} px");
                        }
                    }
                    Check(cut.Count == 0, $"{language}: every row is tall enough for its caption, {wrapped} wrapped" + (cut.Count > 0 ? "; cut off: " + string.Join(", ", cut) : ""));
                }
#if BELOWZERO
                yield return BindingRows(rows);
#endif
            }
            finally
            {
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

        private static string TooltipText(ITooltip tooltip)
        {
            var data = new TooltipData();
            tooltip.GetTooltip(data);
            return data.prefix.ToString();
        }

#if SUBNAUTICA
        // A "None" saved by an older version is cleared when the settings are read.
        private void SavedNoneCleared()
        {
            var device = GameInput.Device.Keyboard;
            var set = GameInput.BindingSet.Primary;
            string before = GameInput.GetBinding(device, QuickSlotsPlus.Slot20, set);
            try
            {
                GameInput.SetBinding(device, QuickSlotsPlus.Slot20, set, "None");
                GameInputSystem_SerializeSettings_Patch.ClearSavedNone();
                string after = GameInput.GetBinding(device, QuickSlotsPlus.Slot20, set);
                Check(string.IsNullOrEmpty(after), $"a saved \"None\" on Slot 20 is cleared when the settings load (now \"{after}\")");
            }
            finally
            {
                GameInput.SetBinding(device, QuickSlotsPlus.Slot20, set, before ?? "");
            }
        }
#else
        private IEnumerator BindingRows(List<OptionRow> rows)
        {
            uGUI_Binding Binding(string label) => rows.FirstOrDefault(r => r.GetComponentInChildren<TranslationLiveUpdate>(true).translationKey == label)?.GetComponentInChildren<uGUI_Binding>(true);
            uGUI_Binding wheel = Binding("OptionQSPItemWheel");
            uGUI_Binding slot20 = Binding("OptionSlot20");
            if (!Check(wheel != null && slot20 != null, "the item wheel key and Slot 20 rows have a binding"))
            {
                yield break;
            }
            string wheelName = GameInput.GetKeyCodeAsInputName(QuickSlotsPlus.Options.wheelKey);
            string wheelText = wheel.currentText.text;
            Check(!string.IsNullOrEmpty(wheelText) && wheelText != wheelName && wheelText == uGUI.GetDisplayTextForBinding(GameInput.GetInputName(wheelName)),
                $"the item wheel key shows the game's text for {wheelName}, not the raw name (\"{wheelText}\")");

            KeyCode before = QuickSlotsPlus.Options.HotKey20;
            var warnings = new ParseWarnings();
            BepInEx.Logging.Logger.Listeners.Add(warnings);
            Options.slotCount = 20;
            Options.showLabels = true;
            QuickSlotsPlus.RedrawQuickSlots();
            yield return Frames(2);
            string labelBefore = Labels().Count == 20 ? Labels()[19].text : null;
            try
            {
                slot20.bindCallback(slot20.device, slot20.action, slot20.bindingSet, "F9");
                yield return Frames(3);
                Check(QuickSlotsPlus.Options.HotKey20 == KeyCode.F9 && slot20.currentText.text == uGUI.GetDisplayTextForBinding("F9"),
                    $"binding Slot 20 to F9 saves it and shows it ({QuickSlotsPlus.Options.HotKey20}, \"{slot20.currentText.text}\")");
                string label = Labels().Count == 20 ? Labels()[19].text : null;
                Check(label != null && label == Utility.LabelUtil.GetSlotKeyText(19) && (before == KeyCode.F9 || label != labelBefore),
                    $"and slot 20's label follows it (\"{labelBefore}\" -> \"{label}\")");
                slot20.bindCallback(slot20.device, slot20.action, slot20.bindingSet, null);
                yield return null;
                Check(QuickSlotsPlus.Options.HotKey20 == KeyCode.None && slot20.currentText.text == "",
                    $"clearing Slot 20 saves None and shows it blank ({QuickSlotsPlus.Options.HotKey20}, \"{slot20.currentText.text}\")");
                Check(warnings.Count == 0, $"clearing a key logs no KeyCode parse warning ({warnings.Count})");
            }
            finally
            {
                BepInEx.Logging.Logger.Listeners.Remove(warnings);
                slot20.bindCallback(slot20.device, slot20.action, slot20.bindingSet, before == KeyCode.None ? null : GameInput.GetKeyCodeAsInputName(before));
            }
        }

        private class ParseWarnings : ILogListener
        {
            public int Count;
            public void LogEvent(object sender, LogEventArgs e)
            {
                if (e.Data?.ToString().Contains("as a valid KeyCode") == true)
                {
                    Count++;
                }
            }
            public void Dispose() { }
        }
#endif
    }
}
#endif
