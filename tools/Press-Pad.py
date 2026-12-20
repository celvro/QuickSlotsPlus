"""Press buttons on a virtual DualShock 4 controller, for driving the game's menus.

The games' menus ignore Enter and Space from the keyboard, and background clicks don't reach them,
but they take controller input. This creates a virtual DS4 pad through the ViGEm Bus Driver (already
installed on this PC) and presses the given buttons in order.

    python tools/Press-Pad.py X X down X          # load the most recent save, see .claude/skills/load-save
    python tools/Press-Pad.py --delay 0.2 circle  # back out of a menu
    python tools/Press-Pad.py --pad x360 X X down X  # virtual Xbox 360 pad instead of a DS4

Buttons: X (cross), circle, square, triangle, options, up, down, left, right,
         look (nudges the right stick, which turns the camera a little: switches the game's
         button prompts to the controller without pressing anything).
Needs:   pip install vgamepad   (ViGEmClient bindings; the driver itself is already installed)

Keep this file ASCII-only.
"""
import argparse
import sys
import time

try:
    import vgamepad as vg
except ImportError:
    sys.exit("vgamepad is not installed: pip install vgamepad")

BUTTONS = {
    "x": vg.DS4_BUTTONS.DS4_BUTTON_CROSS,
    "cross": vg.DS4_BUTTONS.DS4_BUTTON_CROSS,
    "circle": vg.DS4_BUTTONS.DS4_BUTTON_CIRCLE,
    "square": vg.DS4_BUTTONS.DS4_BUTTON_SQUARE,
    "triangle": vg.DS4_BUTTONS.DS4_BUTTON_TRIANGLE,
    "options": vg.DS4_BUTTONS.DS4_BUTTON_OPTIONS,
}
# Xbox 360 equivalents, for --pad x360: X/cross is A, circle is B, square is X, triangle is Y.
X360 = {
    "x": vg.XUSB_BUTTON.XUSB_GAMEPAD_A,
    "cross": vg.XUSB_BUTTON.XUSB_GAMEPAD_A,
    "circle": vg.XUSB_BUTTON.XUSB_GAMEPAD_B,
    "square": vg.XUSB_BUTTON.XUSB_GAMEPAD_X,
    "triangle": vg.XUSB_BUTTON.XUSB_GAMEPAD_Y,
    "options": vg.XUSB_BUTTON.XUSB_GAMEPAD_START,
    "up": vg.XUSB_BUTTON.XUSB_GAMEPAD_DPAD_UP,
    "down": vg.XUSB_BUTTON.XUSB_GAMEPAD_DPAD_DOWN,
    "left": vg.XUSB_BUTTON.XUSB_GAMEPAD_DPAD_LEFT,
    "right": vg.XUSB_BUTTON.XUSB_GAMEPAD_DPAD_RIGHT,
}
DPAD = {
    "up": vg.DS4_DPAD_DIRECTIONS.DS4_BUTTON_DPAD_NORTH,
    "down": vg.DS4_DPAD_DIRECTIONS.DS4_BUTTON_DPAD_SOUTH,
    "left": vg.DS4_DPAD_DIRECTIONS.DS4_BUTTON_DPAD_WEST,
    "right": vg.DS4_DPAD_DIRECTIONS.DS4_BUTTON_DPAD_EAST,
}


def main():
    parser = argparse.ArgumentParser(description="Press buttons on a virtual DS4 controller.")
    parser.add_argument("buttons", nargs="+", help="buttons in order, e.g. X X down X")
    parser.add_argument("--delay", type=float, default=0.2, help="seconds between presses (default 0.2)")
    parser.add_argument("--hold", type=float, default=0.08, help="seconds each button is held")
    parser.add_argument("--settle", type=float, default=1.0,
                        help="seconds to wait after plugging in the pad, so the game sees it first")
    parser.add_argument("--stay", type=float, default=0.0,
                        help="seconds to keep the pad plugged in afterwards (unplugging can switch prompts back)")
    parser.add_argument("--pad", choices=["ds4", "x360"], default="ds4",
                        help="virtual controller type: ds4 (Subnautica) or x360 (Below Zero, which reads XInput)")
    args = parser.parse_args()

    names = [name.lower() for name in args.buttons]
    unknown = [name for name in names if name not in BUTTONS and name not in DPAD and name != "look"]
    if unknown:
        sys.exit("unknown button(s): " + ", ".join(unknown))

    pad = vg.VX360Gamepad() if args.pad == "x360" else vg.VDS4Gamepad()
    time.sleep(args.settle)
    for i, name in enumerate(names):
        if i:
            time.sleep(args.delay)
        if name == "look":
            pad.right_joystick_float(x_value_float=0.45, y_value_float=0.0)
        elif args.pad == "x360":
            pad.press_button(button=X360[name])
        elif name in DPAD:
            pad.directional_pad(direction=DPAD[name])
        else:
            pad.press_button(button=BUTTONS[name])
        pad.update()
        time.sleep(args.hold)
        pad.reset()
        pad.update()
        print("pressed", name)
    time.sleep(0.2 + max(0.0, args.stay))


if __name__ == "__main__":
    main()
