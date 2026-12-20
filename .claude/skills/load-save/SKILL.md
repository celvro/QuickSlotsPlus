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
3. Press the sequence with a virtual controller:

   ```
   python tools/Press-Pad.py --settle 3 X X down X
   ```

   It plugs in a virtual DualShock 4 through the ViGEm Bus Driver (installed on this PC) and needs
   the `vgamepad` Python package (installed). `--settle 3` gives the game time to see the new pad
   before the first press. The loading screen should appear within a few seconds; if the menu is
   unchanged, the window wasn't in front. Without vgamepad, ask the user to press X, X, Down, X on
   their controller.
4. Wait about 60 seconds for the world to load, then check with a screenshot that the HUD is up.
   Loading ends with the player in the water or in the base, with the PDA closed.
5. From here the keyboard works: Shift+Enter opens the dev console (for `qsp_selftest`).

## Below Zero: ask the user

On 2026-12-20 the virtual pad loaded a Subnautica save, but not a Below Zero one. Below Zero's menu
switched to controller prompts ("A Select") yet ignored every press. That held for a DS4 and an Xbox
360 pad (`--pad x360`), with `--settle 6 --delay 0.5`, and with the window clicked to the front.
Xbox Game Bar also popped up each time the virtual pad connected. Until that is solved, ask the
user to load the Below Zero save (X, X, Down, X on their controller), then run the rest yourself.

Don't click or keyboard-navigate the main menu (see CLAUDE.md, "Debugging in game").
