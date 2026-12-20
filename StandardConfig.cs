using Nautilus.Json;
using Nautilus.Options.Attributes;
using UnityEngine;

namespace QuickSlotsPlus
{
    /*
     * Labels are passed as Label = "<language id>", deliberately NOT as LabelLanguageId.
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
        /*
         * The menu runs from the general options to the item wheel's, then the hotkey labels and
         * (Below Zero) the slot hotkeys: Nautilus lists the rows in field order.
         *
         * Item wheel mode. The choices are indexes into Core.QuickbarStyle, Core.HudPosition and
         * Core.OverlayPause; the game translates each option string itself (uGUI_Choice), so they are
         * language ids, listed in OptionKeys.
         */
        [Choice(Label = "QuickbarStyle", TooltipLanguageId = "QuickbarStyle_Tooltip", Options = new[] { OptionKeys.StyleClassicKey, OptionKeys.StyleWheelKey }), OnChange(nameof(RedrawQuickSlots))]
        public int quickbarStyle = (int)Core.QuickbarStyle.Classic;

        [Slider(0, 20, DefaultValue = 10, Label = "SlotCount", TooltipLanguageId = "SlotCount_Tooltip"), OnChange(nameof(RedrawQuickSlots))]
        public int slotCount = 10;

        [Toggle(Label = "DisableBindToEmpty", TooltipLanguageId = "DisableBindToEmpty_Tooltip")]
        public bool disableBindToEmpty = true;

        // ---- Item wheel (Quickbar Style = Item Wheel)
#if BELOWZERO
        // Subnautica has these as key bindings in the game's own controls menu (QuickSlotsPlus.ItemWheel).
        [Keybind(Label = "OptionQSPItemWheel")]
        public KeyCode wheelKey = KeyCode.Mouse2;

        [Keybind(Label = "OptionQSPItemOverlay")]
        public KeyCode overlayKey = KeyCode.G;
#endif

        [Choice(Label = "HudPosition", Options = new[] {
            OptionKeys.BottomRightKey, OptionKeys.BottomCenterKey, OptionKeys.BottomLeftKey, OptionKeys.TopLeftKey, OptionKeys.TopRightKey }),
            OnChange(nameof(RedrawQuickSlots))]
        public int hudPosition = (int)Core.HudPosition.BottomRight;

        [Slider(40, 160, Label = "HudIconSize", DefaultValue = 88, Step = 4), OnChange(nameof(RedrawQuickSlots))]
        public float hudIconSize = 88;

        [Slider(24, 100, Label = "HudPopupIconSize", DefaultValue = 52, Step = 4), OnChange(nameof(RedrawQuickSlots))]
        public float hudPopupIconSize = 52;

        [Slider(0.5f, 10, Label = "HudPopupSeconds", DefaultValue = 2, Step = 0.5f, Format = "{0:0.0}")]
        public float hudPopupSeconds = 2;

        [Choice(Label = "WheelSelect", TooltipLanguageId = "WheelSelect_Tooltip", Options = new[] { OptionKeys.SelectReleaseKey, OptionKeys.SelectConfirmKey })]
        public int wheelSelect = (int)Core.WheelSelectMode.QuickRelease;

        [Choice(Label = "WheelBackdrop", Options = new[] { OptionKeys.BackdropDarkKey, OptionKeys.BackdropBlurKey })]
        public int wheelBackdrop = (int)Core.WheelBackdrop.Blur;

        [Slider(5, 90, Label = "WheelDeadZone", TooltipLanguageId = "WheelDeadZone_Tooltip", DefaultValue = 40, Step = 5, Format = "{0:0}%")]
        public float wheelDeadZone = 40;

        [Choice(Label = "OverlayPause", TooltipLanguageId = "OverlayPause_Tooltip", Options = new[] { OptionKeys.PauseSameAsPdaKey, OptionKeys.PauseAlwaysKey, OptionKeys.PauseNeverKey })]
        public int overlayPause = (int)Core.OverlayPause.SameAsPda;

        [Toggle(Label = "WheelShowLabels"), OnChange(nameof(RedrawQuickSlots))]
        public bool wheelShowLabels = true;

        // ---- Hotkey labels
        [Toggle(Label = "ShowHotkeyLabels"), OnChange(nameof(RedrawQuickSlots))]
        public bool showLabels = true;

        [Toggle(Label = "ShowLabelsWhilePiloting", TooltipLanguageId = "ShowLabelsWhilePiloting_Tooltip")]
        public bool showLabelsWhilePiloting = false;

#if BELOWZERO
        [ColorPicker(Label = "LabelColor", Advanced = true), OnChange(nameof(RedrawQuickSlots))]
        public Color color = Color.white;
#endif

        [Slider(10, 80, Label = "LabelSize", DefaultValue = 20), OnChange(nameof(RedrawQuickSlots))]
        public float labelSize = 20;

        [Slider(-30, 30, Label = "LabelHorizontal", DefaultValue = 0), OnChange(nameof(RedrawQuickSlots))]
        public float labelXpos = 0;

        [Slider(-20, 100, Label = "LabelVertical", DefaultValue = 0), OnChange(nameof(RedrawQuickSlots))]
        public float labelYpos = 0;

        [Newtonsoft.Json.JsonIgnore]
        public Core.QuickbarStyle Style => (Core.QuickbarStyle)quickbarStyle;
        [Newtonsoft.Json.JsonIgnore]
        public Core.HudPosition Position => (Core.HudPosition)Mathf.Clamp(hudPosition, 0, 4);
        [Newtonsoft.Json.JsonIgnore]
        public Core.WheelBackdrop Backdrop => (Core.WheelBackdrop)Mathf.Clamp(wheelBackdrop, 0, 1);

        [Newtonsoft.Json.JsonIgnore]
        public Core.WheelSelectMode SelectMode => (Core.WheelSelectMode)Mathf.Clamp(wheelSelect, 0, 1);
        [Newtonsoft.Json.JsonIgnore]
        public Core.OverlayPause Pause => (Core.OverlayPause)Mathf.Clamp(overlayPause, 0, 2);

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

    /// <summary>Language ids of the choice options; Test-Release finds them by their Key suffix.</summary>
    internal static class OptionKeys
    {
        public const string StyleClassicKey = "QuickbarStyleClassic";
        public const string StyleWheelKey = "QuickbarStyleWheel";
        public const string BottomRightKey = "HudBottomRight";
        public const string BottomCenterKey = "HudBottomCenter";
        public const string BottomLeftKey = "HudBottomLeft";
        public const string TopLeftKey = "HudTopLeft";
        public const string TopRightKey = "HudTopRight";
        public const string SelectReleaseKey = "WheelSelectRelease";
        public const string SelectConfirmKey = "WheelSelectConfirm";
        public const string BackdropDarkKey = "WheelBackdropDark";
        public const string BackdropBlurKey = "WheelBackdropBlur";
        public const string PauseSameAsPdaKey = "OverlayPauseSameAsPda";
        public const string PauseAlwaysKey = "OverlayPauseAlways";
        public const string PauseNeverKey = "OverlayPauseNever";
    }
}
