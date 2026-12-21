using QuickSlotsPlus.Core;
using UnityEngine;

namespace QuickSlotsPlus.Utility
{
    /*
     * The item wheel mode's buttons and sticks. Subnautica has the buttons as key bindings in the game's
     * controls menu (QuickSlotsPlus.ItemWheel / ItemOverlay); Below Zero as keybind options in the
     * QuickSlots+ menu. Controllers in both games use Cycle next / Cycle previous instead (see ItemWheel).
     */
    internal static class WheelInput
    {
        // How far a stick must be pushed before it aims, 0-1.
        /// <summary>How far a stick must be pushed to aim the wheel or the overlay (the Stick Dead Zone option).</summary>
        internal static float StickDeadZone => Mathf.Clamp(QuickSlotsPlus.Options.wheelDeadZone, 5f, 90f) / 100f;

#if SUBNAUTICA
        public static bool WheelDown => GameInput.IsInitialized && GameInput.GetButtonDown(QuickSlotsPlus.ItemWheel);
        public static bool WheelHeld => GameInput.IsInitialized && GameInput.GetButtonHeld(QuickSlotsPlus.ItemWheel);
        public static bool OverlayDown => GameInput.IsInitialized && GameInput.GetButtonDown(QuickSlotsPlus.ItemOverlay);

        /*
         * The sticks as the pad reports them. GameInput.GetFloat is always 0 in Subnautica's input
         * system, and its Look vector already has sensitivity and invert-look applied, which turned the
         * wheel upside down for inverted players.
         */
        private static (Vector2 left, Vector2 right) Sticks()
        {
#if SELFTEST
            if (PadForTest.HasValue)
            {
                return PadForTest.Value;
            }
#endif
            var pad = UnityEngine.InputSystem.Gamepad.current;
            return pad == null ? (Vector2.zero, Vector2.zero) : (pad.leftStick.ReadValue(), pad.rightStick.ReadValue());
        }

        private static bool InvertMouse => GameInput.input is GameInputSystem system && system.InvertMouse;

        public static string Format(GameInput.Button button) => Glyphs(GameInput.FormatButton(button));
#else
        public static bool WheelDown => Key(QuickSlotsPlus.Options.wheelKey) && Input.GetKeyDown(QuickSlotsPlus.Options.wheelKey);
        public static bool WheelHeld => Key(QuickSlotsPlus.Options.wheelKey) && Input.GetKey(QuickSlotsPlus.Options.wheelKey);
        public static bool OverlayDown => Key(QuickSlotsPlus.Options.overlayKey) && Input.GetKeyDown(QuickSlotsPlus.Options.overlayKey);

        private static bool Key(KeyCode key) => key != KeyCode.None;

        // The analog values are the raw axes; Below Zero applies invert-look later, in GetLookDelta.
        private static (Vector2 left, Vector2 right) Sticks()
        {
#if SELFTEST
            if (PadForTest.HasValue)
            {
                // As GetAnalogValueForButton: nothing after GameInput.ClearInput, until its next update.
                return GameInput.clearInput ? (Vector2.zero, Vector2.zero) : PadForTest.Value;
            }
#endif
            return (
                new Vector2(Analog(GameInput.Button.MoveRight) - Analog(GameInput.Button.MoveLeft),
                    Analog(GameInput.Button.MoveForward) - Analog(GameInput.Button.MoveBackward)),
                new Vector2(Analog(GameInput.Button.LookRight) - Analog(GameInput.Button.LookLeft),
                    Analog(GameInput.Button.LookUp) - Analog(GameInput.Button.LookDown)));
        }

        private static float Analog(GameInput.Button button) => GameInput.GetAnalogValueForButton(button);

        private static bool InvertMouse => GameInput.GetInvertMouse();

        public static string Format(GameInput.Button button) => Glyphs(uGUI.FormatButton(button));
#endif

        public static bool Gamepad => SticksForTest != null
#if SELFTEST
            || PadForTest != null
#endif
            || GameInput.IsPrimaryDeviceGamepad();

        /// <summary>For the self-test: stick readings to use instead of the pad's, as if a controller were in use.</summary>
        internal static (Vector2 left, Vector2 right)? SticksForTest = null;

#if SELFTEST
        /*
         * For the self-test: the pad's sticks, given where the mod reads the pad, so the game's own rules
         * for that read still apply (in Below Zero, nothing after GameInput.ClearInput). SticksForTest
         * skips that read.
         */
        internal static (Vector2 left, Vector2 right)? PadForTest = null;
#endif

        /// <summary>The left (moving) and right (looking) sticks, raw, up as +y.</summary>
        public static (Vector2 left, Vector2 right) RawSticks() => SticksForTest ?? Sticks();

        /// <summary>The middle mouse button's word as its glyph (Core.InputGlyphs).</summary>
        public static string Glyphs(string text) => Core.InputGlyphs.Glyphs(text);

        /// <summary>The wheel's own button as the game shows it (a pad glyph or a key name).</summary>
        public static string WheelButtonText()
        {
            if (Gamepad)
            {
                return Format(GameInput.Button.CycleNext);
            }
#if SUBNAUTICA
            return Format(QuickSlotsPlus.ItemWheel);
#else
            KeyCode key = QuickSlotsPlus.Options.wheelKey;
            return key == KeyCode.None ? "" : Glyphs(LabelUtil.KeyText(key));
#endif
        }

        /*
         * "<select> Select   <close> Close" under the wheel and the overlay, in the game's own words
         * (ItemSelectorSelect / Close, which every game language has) and button glyphs. select is the
         * button that picks: the wheel button itself while quick select waits for its release. With keyboard
         * and mouse the close shown is the wheel button (middle click by default), which closes the wheel
         * and the overlay alike; right click is Clear in the overlay and the assign wheel.
         */
        public static string Prompt(string select, string clear = null, string pin = null)
        {
            string close = !Gamepad && WheelButtonText() != ""
                ? WheelButtonText()
                : Format(GameInput.Button.UICancel);
            string clearPart = string.IsNullOrEmpty(clear) ? "" : $"      {clear} {Word("QuickslotClear", "Clear")}";
            string pinPart = string.IsNullOrEmpty(pin) ? "" : $"      {pin} {Translations.Get("SlotPin", "Pin")}";
            return $"{select} {Word("ItemSelectorSelect", "Select")}{clearPart}{pinPart}      {close} {Word("Close", "Close")}";
        }

        /*
         * The wheel's clear button: right click with keyboard and mouse, the controller's Assign
         * button (triangle / Y) on a pad, the same one the game's own quickslot assign uses next to it.
         */
        public static bool ClearDown(bool fromPad) => fromPad || Gamepad
            ? GameInput.GetButtonDown(GameInput.Button.UIAssign)
            : Input.GetMouseButtonDown(1);

        public static string ClearText(bool fromPad) => Format(fromPad || Gamepad ? GameInput.Button.UIAssign : GameInput.Button.RightHand);

        /*
         * The overlay's pin button, which reserves the hovered slot for its item (or frees it): the game's
         * Reload button on every device (R, or X / square on a pad), which nothing else in the overlay uses.
         */
        public static bool PinDown
        {
            get
            {
                if (PinForTest)
                {
                    PinForTest = false;
                    return true;
                }
                return GameInput.GetButtonDown(GameInput.Button.Reload);
            }
        }

        /// <summary>For the self-test: the next PinDown reads as a press, once.</summary>
        internal static bool PinForTest;

        public static string PinText() => Format(GameInput.Button.Reload);

        /// <summary>The confirm button pressed this frame: Submit on a pad, the left mouse button otherwise.</summary>
        public static bool SubmitDown(bool fromPad)
        {
            if (SubmitForTest)
            {
                SubmitForTest = false;
                return true;
            }
            return fromPad || Gamepad
                ? GameInput.GetButtonDown(GameInput.Button.UISubmit)
                : Input.GetMouseButtonDown(0);
        }

        /// <summary>For the self-test: the next SubmitDown reads as a click (or Submit), once.</summary>
        internal static bool SubmitForTest;

        /// <summary>The confirm button: Submit on a pad, the left mouse button otherwise.</summary>
        public static string SubmitText() => Format(Gamepad ? GameInput.Button.UISubmit : GameInput.Button.LeftHand);

        private static string Word(string key, string english) => Translations.Get(key, english);

        /// <summary>Whichever stick is pushed further, unfiltered (no dead zone), up as up; zero without a controller.</summary>
        public static Vector2 AimRaw()
        {
            if (!Gamepad)
            {
                return Vector2.zero;
            }
            var (left, right) = RawSticks();
            var (x, y) = WheelRules.Aim(left.x, left.y, right.x, right.y, 0f);
            return new Vector2(x, y);
        }

        /*
         * How far the mouse moved the wheels' pointer this frame. The game's look delta (with its
         * sensitivity and invert-look) where it gives one; in the PDA and the overlay, where the game
         * reads no look, the raw mouse axes at about the same scale.
         */
        public static Vector2 PointerDelta()
        {
            if (Gamepad)
            {
                return Vector2.zero;
            }
            Vector2 delta = MouseDelta();
            if (delta == Vector2.zero)
            {
                delta = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 0.5f;
            }
            return delta;
        }

        /// <summary>This frame's mouse movement, up as up whatever the invert-look setting.</summary>
        public static Vector2 MouseDelta()
        {
            if (Gamepad)
            {
                return Vector2.zero;
            }
            Vector2 delta = GameInput.GetLookDelta();
            if (InvertMouse)
            {
                delta.y = -delta.y;
            }
            return delta;
        }
    }
}
