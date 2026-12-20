---
name: load-save
description: Load a save in Subnautica or Below Zero from the main menu, using controller input. Use whenever a test needs the player in the world (qsp_selftest, checking labels or hotkeys in game) after tools/Game.ps1 Start, instead of clicking or keyboard-navigating the menu.
---

# Load a save from the main menu

The main menu only takes controller input reliably. Background clicks don't reach it, full-screen
clicks on a save often don't load it, and the keyboard can move the highlight but Enter and Space
don't press anything. So load with the controller sequence the user uses:

**X, X, Down, X**, with 200 ms between presses (PlayStation X = cross = confirm).

The two X presses get the menu into Play (the first one most likely just wakes up controller
navigation). Down then moves from "Start a new game" to the newest save, the top one in the list,
and the last X loads it.

This loads the **most recent** save. To load an older one, press Down once more for each
save further down the list, before the last X.

## Steps

1. `.\tools\Game.ps1 Start` (add `-Game BelowZero` for Below Zero). It returns once BepInEx has
   loaded. Give the main menu about 5 more seconds to appear.
2. **Bring the game window to the front first.** The game ignores controller input while it is in
   the background, and the presses then do nothing. With computer use: request full-screen control
   and left-click empty sky in the game window (top right, away from the menu buttons).
3. **Park the mouse at the top of the screen.** The menu highlights whatever button the cursor
   rests on, so a cursor left over a menu option can steal the highlight from the controller and
   load the wrong thing. Move it to the top centre of the main display, away from every button:

   ```powershell
   Add-Type -AssemblyName System.Windows.Forms
   $s = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
   [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point(($s.X + $s.Width / 2), ($s.Y + 5))
   ```

   (With computer use, a `mouse_move` to the top centre of the screenshot does the same.)
4. Press the sequence with a virtual controller:

   ```
   python tools/Press-Pad.py --settle 3 X X down X
   ```

   It plugs in a virtual DualShock 4 through the ViGEm Bus Driver (installed on this PC) and needs
   the `vgamepad` Python package (installed). `--settle 3` gives the game time to see the new pad
   before the first press. The loading screen should appear within a few seconds; if the menu is
   unchanged, the window wasn't in front. Without vgamepad, ask the user to press X, X, Down, X on
   their controller.
5. Wait for the world to load: `.\tools\Wait-World.ps1` (add `-Game BelowZero`) returns as soon as
   Player.log reports the load finished (usually 20-40 s), instead of a fixed sleep. Start it
   straight after the presses. Then check with a screenshot that the HUD is up.
   Loading ends with the player in the water or in the base, with the PDA closed.
6. From here the keyboard works: Shift+Enter opens the dev console (for `qsp_selftest`).

## Self-test builds load by themselves

A self-test build (`-p:SelfTest=true`) presses the newest save's button itself at the main menu
while `BepInEx\QuickSlotsPlus-selftest-load` exists, in both games, window in front or not.
`tools\Run-SelfTest.ps1` writes that file, so for self-test runs none of the steps above are needed.

## Below Zero: ask the user

The virtual pad doesn't work in Below Zero. Its menu reads controllers through Unity's legacy input,
which fails to open the virtual HID device ("<RI.Hid> Failed to get preparsed data" in Player.log):
the prompts switch to controller glyphs, but no press arrives. With a normal build, ask the user to
press X, X, Down, X on their controller, or install the self-test build to load the save.

Don't click or keyboard-navigate the main menu (see CLAUDE.md, "Debugging in game").
