using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using QuickSlotsPlus.Core;
using TMPro;
using UnityEngine;

namespace QuickSlotsPlus.Utility
{
    public static class LabelUtil
    {
        public static string[] slotNames = Enumerable.Range(1, 20).Select(n => "QuickSlot" + n).ToArray();

#if SUBNAUTICA
        private static readonly Dictionary<int, GameInput.Button> buttonMap = new()
        {
            { -4, GameInput.Button.LeftHand },
            { -3, GameInput.Button.RightHand },
            { 0, GameInput.Button.Slot1 },
            { 1, GameInput.Button.Slot2 },
            { 2, GameInput.Button.Slot3 },
            { 3, GameInput.Button.Slot4 },
            { 4, GameInput.Button.Slot5 },
            { 5, QuickSlotsPlus.Slot6 },
            { 6, QuickSlotsPlus.Slot7 },
            { 7, QuickSlotsPlus.Slot8 },
            { 8, QuickSlotsPlus.Slot9 },
            { 9, QuickSlotsPlus.Slot10 },
            { 10, QuickSlotsPlus.Slot11 },
            { 11, QuickSlotsPlus.Slot12 },
            { 12, QuickSlotsPlus.Slot13 },
            { 13, QuickSlotsPlus.Slot14 },
            { 14, QuickSlotsPlus.Slot15 },
            { 15, QuickSlotsPlus.Slot16 },
            { 16, QuickSlotsPlus.Slot17 },
            { 17, QuickSlotsPlus.Slot18 },
            { 18, QuickSlotsPlus.Slot19 },
            { 19, QuickSlotsPlus.Slot20 }
        };
#endif

        public static string GetSlotKeyText(int slotId)
        {
#if SUBNAUTICA
            bool exists = buttonMap.TryGetValue(slotId, out GameInput.Button button);
            if (!exists)
            {
                QuickSlotsPlus.logger.LogWarning($"Missing button for slot id: {slotId}");
                return "";
            }

            string binding = GameInput.GetBinding(GameInput.PrimaryDevice, button, GameInput.BindingSet.Primary);

            if (binding == "None")
            {
                return "";
            }
            else if (CustomLabels.TryGetValue(binding, out string custom))
            {
                return string.Format("<color=#ADF8FFFF>{0}</color>", custom);
            }
            else
            {
                return GameInput.FormatButton(button);
            }
#else
            string bindingName;
            // Hotkeys 1-5
            if (slotId < 5)
            {
                bindingName = GameInput.GetBindingName(GameInput.Button.Slot1 + slotId, GameInput.BindingSet.Primary);
                if (bindingName == null)
                {
                    // A HotKey 1-5 is not set
                    return "";
                }
            }
            else
            {
                KeyCode keyCode = HotKeys.Get(slotId + 1);
                bindingName = GameInput.GetInputName(GameInput.GetKeyCodeAsInputName(keyCode));
            }

            string input = uGUI.GetDisplayTextForBinding(bindingName);
            return KeyCodeToString(input);
#endif
        }

        public const string CustomLabelsFileName = "customLabels.json";

        private static readonly CachedJsonFile<Dictionary<string, string>> customLabelsFile = new(
            Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), CustomLabelsFileName),
            LabelText.ParseCustomLabels,
            () => new Dictionary<string, string>(),
            ex =>
            {
                string message = Translations.ErrorReadingFile(CustomLabelsFileName, ex.Message);
                ErrorMessage.AddError(message);
                QuickSlotsPlus.logger.LogError(message);
            });

        // customLabels.json, re-read only when the file changes.
        public static IReadOnlyDictionary<string, string> CustomLabels => customLabelsFile.Get();

        public static string CustomLabelsPath => customLabelsFile.Path;

        internal static void InvalidateCustomLabels() => customLabelsFile.Invalidate();

        public static string KeyCodeToString(string keyCode)
        {
            return LabelText.KeyCodeToString(keyCode, CustomLabels);
        }

        public static void DrawLabels(uGUI_QuickSlots quickSlots)
        {
            uGUI_ItemIcon[] icons = quickSlots.icons;
            if (icons == null)
            {
                return;
            }

            // Init() can be called again for the same icons (e.g. entering/exiting a vehicle),
            // so clear out any labels from a previous draw before adding new ones.
            RemoveLabels(icons);

            if (!ShouldShowLabels(quickSlots))
            {
                return;
            }

            TextMeshProUGUI textPrefab = GetTextPrefab();
            if (textPrefab == null)
            {
                QuickSlotsPlus.logger.LogWarning("Could not find the HandReticle text to copy, so no hotkey labels were drawn.");
                return;
            }

            for (var i = 0; i < icons.Length; i++)
            {
                uGUI_ItemIcon itemIcon = icons[i];
                var index = i;
                // Fix for slot labels since first 2 Prawn slots are right and left click
                if (Player.main.inExosuit && PDAClosed())
                {
                    /*
                     * LeftHand  = -4,
                     * RightHand = -3,
                     * CycleNext = -2,
                     * CyclePrev = -1,
                     * Slot1     = 0
                     */
                    if (index < 2)
                    {
                        index -= 4;
                    }
                    else
                    {
                        index -= 2;
                    }
                }
                CreateNewText(textPrefab, itemIcon.transform, index);
            }
        }

        // Removes labels created by CreateNewText so repeated Init() calls (e.g. entering/exiting a vehicle)
        // don't stack duplicates, and so labels actually disappear when toggled off.
        private static void RemoveLabels(uGUI_ItemIcon[] icons)
        {
            if (icons == null)
            {
                return;
            }

            foreach (uGUI_ItemIcon icon in icons)
            {
                if (icon == null)
                {
                    continue;
                }

                Transform iconTransform = icon.transform;
                for (int i = iconTransform.childCount - 1; i >= 0; i--)
                {
                    Transform child = iconTransform.GetChild(i);
                    if (child.name.StartsWith("QuickSlotText"))
                    {
                        Object.Destroy(child.gameObject);
                    }
                }
            }
        }

        private static bool PDAClosed()
        {
            PDA.State state = Player.main.pda.state;
            return state == PDA.State.Closed || state == PDA.State.Closing;
        }

        /// <summary>A text in the game's HUD font for the item wheel mode, or null before the HUD exists.</summary>
        internal static TextMeshProUGUI NewText(Transform parent, string name, float fontSize)
        {
            TextMeshProUGUI prefab = GetTextPrefab();
            if (prefab == null)
            {
                return null;
            }
            TextMeshProUGUI text = Object.Instantiate(prefab);
            text.gameObject.name = name;
            text.gameObject.layer = parent.gameObject.layer;
            text.transform.SetParent(parent, false);
            text.transform.localScale = Vector3.one;
            text.gameObject.SetActive(true);
            text.enabled = true;
            text.text = "";
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = false;
            text.raycastTarget = false;
            text.fontSize = fontSize;
            RectTransformExtensions.SetParams(text.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), parent);
            text.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 300f);
            text.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 60f);
#if BELOWZERO
            text.color = QuickSlotsPlus.Options.color;
#endif
            return text;
        }

        private static TextMeshProUGUI GetTextPrefab()
        {
            // HandReticle.main first: FindObjectOfType scans every object in the scene, which made a
            // 20-slot redraw take about 10 ms. Keep it as the fallback for before main is set.
            HandReticle reticle = HandReticle.main != null ? HandReticle.main : Object.FindObjectOfType<HandReticle>();
            return reticle != null ? reticle.compTextHand : null;
        }

        private static bool ShouldShowLabels(uGUI_QuickSlots quickSlots)
        {
            if (quickSlots == null || !QuickSlotsPlus.Options.showLabels)
            {
                return false;
            }

            Player player = Player.main;
            return player != null && (player.GetMode() == Player.Mode.Normal || QuickSlotsPlus.Options.showLabelsWhilePiloting);
        }

        // Used dnspy to rip the bones from RandyKnapp's version: https://www.nexusmods.com/subnautica/mods/14
        private static TextMeshProUGUI CreateNewText(TextMeshProUGUI prefab, Transform parent, int index = -1)
        {
            TextMeshProUGUI text = Object.Instantiate(prefab);
            text.gameObject.layer = parent.gameObject.layer;
            text.gameObject.name = "QuickSlotText" + ((index >= 0) ? index.ToString() : "");
            text.transform.SetParent(parent, false);
            text.transform.localScale = new Vector3(1f, 1f, 1f);
            text.gameObject.SetActive(true);
            text.enabled = true;
            text.text = GetSlotKeyText(index);
            text.alignment = TextAlignmentOptions.Center;
            RectTransformExtensions.SetParams(text.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), parent);
            text.rectTransform.SetSizeWithCurrentAnchors(0, 100f);
            text.rectTransform.SetSizeWithCurrentAnchors((RectTransform.Axis)1, 100f);
            text.raycastTarget = false;

            // **** Set config options ****
            text.fontSize = (int)QuickSlotsPlus.Options.labelSize;
#if BELOWZERO
            text.color = QuickSlotsPlus.Options.color;
#endif
            float xPos = QuickSlotsPlus.Options.labelXpos;
            float yPos = QuickSlotsPlus.Options.labelYpos - 36f; // Subtract 36 to make default position be below the icons
            text.rectTransform.anchoredPosition = new Vector3(xPos, yPos);

            return text;
        }
    }
}
