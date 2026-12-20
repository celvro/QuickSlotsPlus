using Nautilus.Json;
using Nautilus.Options.Attributes;
using UnityEngine;
using UnityEngine.UI;

namespace QuickSlotsPlus
{
    /*
     * TEMPORARY TEST (uncommitted): labels use LabelLanguageId to exercise the Nautilus fix; revert with git checkout StandardConfig.cs.
     *
     * The game never rebuilds the options panel when the language changes. Every row carries a
     * TranslationLiveUpdate component whose translationKey is the label string it was created with, and
     * on Language.OnLanguageChanged it re-runs Language.main.Get(translationKey). Nautilus resolves a
     * LabelLanguageId itself and hands the game the translated text, so the key becomes e.g. "Slot Count",
     * the re-lookup finds nothing, and the row stays in the old language until the game restarts. Handing
     * the game the id as the label makes it do the lookup, and the live update, itself.
     *
     * Tooltips have no such component. Nautilus resolves TooltipLanguageId each time the row is created,
     * so they follow the language once the options panel has been closed and reopened.
     */
    [Menu("QuickSlots+")]
    public class StandardConfig : ConfigFile
    {
        [Slider(0, 20, DefaultValue = 10, LabelLanguageId = "SlotCount", TooltipLanguageId = "SlotCount_Tooltip"), OnChange(nameof(RedrawQuickSlots))]
        public int slotCount = 10;

        [Toggle(LabelLanguageId = "DisableBindToEmpty", TooltipLanguageId = "DisableBindToEmpty_Tooltip")]
        public bool disableBindToEmpty = true;

        [Toggle(LabelLanguageId = "ShowHotkeyLabels"), OnChange(nameof(RedrawQuickSlots))]
        public bool showLabels = true;

        [Toggle(LabelLanguageId = "ShowLabelsWhilePiloting", TooltipLanguageId = "ShowLabelsWhilePiloting_Tooltip")]
        public bool showLabelsWhilePiloting = false;

#if BELOWZERO
        [ColorPicker(Label = "LabelColor", Advanced = true), OnChange(nameof(RedrawQuickSlots))]
        public Color color = Color.white;
#endif

        [Slider(10, 80, LabelLanguageId = "LabelSize", DefaultValue = 20), OnChange(nameof(RedrawQuickSlots))]
        public float labelSize = 20;

        [Slider(-30, 30, LabelLanguageId = "LabelHorizontal", DefaultValue = 0), OnChange(nameof(RedrawQuickSlots))]
        public float labelXpos = 0;

        [Slider(-20, 100, LabelLanguageId = "LabelVertical", DefaultValue = 0), OnChange(nameof(RedrawQuickSlots))]
        public float labelYpos = 0;

#if BELOWZERO
        [Keybind(Label = "OptionSlot6"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey6 = KeyCode.Alpha6;

        [Keybind(Label = "OptionSlot7"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey7 = KeyCode.Alpha7;

        [Keybind(Label = "OptionSlot8"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey8 = KeyCode.Alpha8;

        [Keybind(Label = "OptionSlot9"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey9 = KeyCode.Alpha9;

        [Keybind(Label = "OptionSlot10"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey10 = KeyCode.Alpha0;

        [Keybind(Label = "OptionSlot11"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey11 = KeyCode.Minus;

        [Keybind(Label = "OptionSlot12"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey12 = KeyCode.Equals;

        [Keybind(Label = "OptionSlot13"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey13;

        [Keybind(Label = "OptionSlot14"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey14;

        [Keybind(Label = "OptionSlot15"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey15;

        [Keybind(Label = "OptionSlot16"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey16;

        [Keybind(Label = "OptionSlot17"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey17;

        [Keybind(Label = "OptionSlot18"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey18;

        [Keybind(Label = "OptionSlot19"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey19;

        [Keybind(Label = "OptionSlot20"), OnChange(nameof(RedrawQuickSlots))]
        public KeyCode HotKey20;
#endif

        /* 
         * Redraw the QuickSlots after user changes preferences in settings menu.
         */
        public static void RedrawQuickSlots()
        {
            QuickSlotsPlus.RedrawQuickSlots();
        }
    }
}
