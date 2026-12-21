using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Nautilus.Options;
using Nautilus.Options.Attributes;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus.Patches
{
    /*
     * Fixes to QuickSlots+'s own rows in the options menu, which Nautilus builds. Nautilus declined them upstream,
     * so they are applied here, to these rows only:
     *  - a long caption (German, Russian...) wraps onto more lines and its row grows to fit, instead of shrinking
     *    to unreadable or spilling over the control;
     *  - tooltips follow a language change: Nautilus stores the tooltip already translated;
     *  - Below Zero's keybind rows show an unbound key blank instead of the word "None", and a mouse or controller
     *    button as the game's glyph, and clearing one no longer logs a KeyCode parse warning.
     *
     * Nautilus adds its mod tab in its own postfix on AddTabs, so this one runs last and finds the rows by the
     * TranslationLiveUpdate key each row carries: QuickSlots+ passes its language ids as labels (see StandardConfig).
     */
    [HarmonyPatch(typeof(uGUI_OptionsPanel), nameof(uGUI_OptionsPanel.AddTabs))]
    internal static class OptionRows_Patch
    {
        // Label id -> tooltip id (null when the row has none). Not Below Zero's colour picker: Nautilus builds it
        // as the game's own colour row, which has a short caption and resizes itself as it opens.
        private static Dictionary<string, string> rows;

        internal static Dictionary<string, string> Rows => rows ??= typeof(StandardConfig).GetFields()
            .Select(f => f.GetCustomAttributes(typeof(ModOptionAttribute), true).OfType<ModOptionAttribute>().FirstOrDefault())
            .Where(a => a != null && !string.IsNullOrEmpty(a.Label) && !(a is ColorPickerAttribute))
            .GroupBy(a => a.Label)
            .ToDictionary(g => g.Key, g => g.First().TooltipLanguageId);

        [HarmonyPriority(Priority.Last)]
        static void Postfix(uGUI_OptionsPanel __instance)
        {
            foreach (TranslationLiveUpdate live in __instance.GetComponentsInChildren<TranslationLiveUpdate>(true))
            {
                if (live.translationKey == null || !Rows.TryGetValue(live.translationKey, out string tooltip))
                {
                    continue;
                }
                var caption = live.GetComponent<TextMeshProUGUI>();
                // By hand: GetComponentInParent skips inactive objects, and the Mods tab is hidden as it is built.
                OptionItem.ModOptionAdjust row = null;
                for (Transform t = live.transform; t != null && row == null; t = t.parent)
                {
                    row = t.GetComponent<OptionItem.ModOptionAdjust>();
                }
                if (caption != null && row != null && row.GetComponent<OptionRow>() == null)
                {
                    row.gameObject.AddComponent<OptionRow>().Init(caption, tooltip);
                }
            }
        }
    }

    internal class OptionRow : MonoBehaviour
    {
        private const float CaptionWidthMainMenu = 480f, CaptionWidthGameMenu = 360f; // Nautilus's defaults
        private const int LayoutDelayFrames = 2; // ContentSizeFitter needs a frame or two

        private TextMeshProUGUI caption;
        private string tooltip;
        private RectTransform rowRect;
        private LayoutElement rowLayout;
        private float baseHeight = -1f, baseMinHeight;
        private string lastText;
        private int framesUntilFit;

        internal TextMeshProUGUI Caption => caption;

        public void Init(TextMeshProUGUI caption, string tooltip)
        {
            this.caption = caption;
            this.tooltip = tooltip;
        }

        // Start, after Nautilus has set the caption up (its LayoutElement, fitter and tooltip) in Awake.
        private void Start()
        {
            if (caption == null)
            {
                return;
            }
            WrapCaption();
            if (tooltip != null)
            {
                foreach (MonoBehaviour old in caption.GetComponents<MonoBehaviour>().Where(c => c is ITooltip && c.GetType().Namespace == "Nautilus.Options"))
                {
                    DestroyImmediate(old);
                }
                caption.gameObject.AddComponent<LiveTooltip>().Key = tooltip;
            }
#if BELOWZERO
            foreach (uGUI_Binding binding in GetComponentsInChildren<uGUI_Binding>(true))
            {
                OptionBinding.Fix(binding);
            }
#endif
        }

        // Fixed width, so a long caption wraps instead of widening; at full size, since auto-sizing shrinks instead.
        private void WrapCaption()
        {
            LayoutElement layout = caption.GetComponent<LayoutElement>() ?? caption.gameObject.AddComponent<LayoutElement>();
            float width = layout.minWidth > 0f ? layout.minWidth : (GetComponentInParent<uGUI_MainMenu>() != null ? CaptionWidthMainMenu : CaptionWidthGameMenu);
            layout.minWidth = width;
            layout.preferredWidth = width;
            ContentSizeFitter fitter = caption.GetComponent<ContentSizeFitter>() ?? caption.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            if (caption.enableAutoSizing)
            {
                caption.enableAutoSizing = false;
                caption.fontSize = caption.fontSizeMax;
            }
            caption.enableWordWrapping = true;
            caption.overflowMode = TextOverflowModes.Overflow;
            rowRect = (RectTransform)transform;
            rowLayout = GetComponent<LayoutElement>() ?? gameObject.AddComponent<LayoutElement>();
        }

        // Grows the row to the caption's height whenever its text changes (a language change re-translates it).
        private void LateUpdate()
        {
            if (caption == null || rowRect == null)
            {
                return;
            }
            if (caption.text != lastText)
            {
                lastText = caption.text;
                framesUntilFit = LayoutDelayFrames;
            }
            if (framesUntilFit > 0 && --framesUntilFit == 0)
            {
                if (baseHeight < 0f)
                {
                    baseHeight = rowRect.rect.height;
                    baseMinHeight = rowLayout.minHeight;
                }
                float height = Mathf.Max(baseHeight, LayoutUtility.GetPreferredHeight(caption.rectTransform));
                rowLayout.minHeight = height > baseHeight ? height : baseMinHeight;
                rowRect.sizeDelta = new Vector2(rowRect.sizeDelta.x, height);
            }
        }
    }

    // A tooltip kept as its language id and translated when shown, so it follows a language change.
    internal class LiveTooltip : MonoBehaviour, ITooltip
    {
        public string Key;

        public bool showTooltipOnDrag => true;

        public void GetTooltip(TooltipData data)
        {
            data.prefix.Append(Language.main.Get(Key));
        }
    }

#if BELOWZERO
    /*
     * Below Zero's keybind rows. Nautilus shows the binding's raw input name ("None" when unbound, "MouseButtonMiddle")
     * and passes the null a cleared binding gives to Enum.Parse, which logs a warning. Blank when unbound and the
     * game's own text or glyph otherwise, as its own bindings rows show them.
     */
    internal class OptionBinding : MonoBehaviour
    {
        private static readonly string NoneName = GameInput.GetKeyCodeAsInputName(KeyCode.None);

        internal static void Fix(uGUI_Binding binding)
        {
            if (binding.GetComponent<OptionBinding>() != null)
            {
                return;
            }
            binding.gameObject.AddComponent<OptionBinding>();
            if (binding.value == NoneName)
            {
                binding.value = null;
            }
            var nautilus = binding.bindCallback;
            if (nautilus != null)
            {
                binding.bindCallback = (device, button, set, input) =>
                {
                    bool cleared = string.IsNullOrEmpty(input);
                    // Nautilus's callback looks the old value up and throws on null; it saves the option and calls its OnChange.
                    binding.value = cleared ? NoneName : input;
                    nautilus(device, button, set, cleared ? NoneName : input);
                    binding.value = cleared ? null : input;
                    binding.RefreshValue();
                };
            }
            binding.RefreshValue();
        }

        internal static string DisplayText(string value) =>
            string.IsNullOrEmpty(value) || value == NoneName ? "" : uGUI.GetDisplayTextForBinding(GameInput.GetInputName(value));
    }

    // Nautilus's own prefix replaces RefreshValue for its rows; this postfix runs after it, for these rows only.
    [HarmonyPatch(typeof(uGUI_Binding), nameof(uGUI_Binding.RefreshValue))]
    internal static class uGUI_Binding_RefreshValue_Patch
    {
        static void Postfix(uGUI_Binding __instance)
        {
            if (__instance.currentText != null && __instance.GetComponent<OptionBinding>() != null)
            {
                __instance.currentText.text = __instance.active ? "" : OptionBinding.DisplayText(__instance.value);
            }
        }
    }
#endif
}
