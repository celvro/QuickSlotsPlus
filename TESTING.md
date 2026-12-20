# Release testing

Run all of this for **both games** before every release. Steps 1 and 2 are automated. Steps 3 and 4
need the game, because they cover what only a person can do: press real keys, get into vehicles,
change the language, and run Nitrox.

| # | What | How long |
| --- | --- | --- |
| 1 | Automated checks | 1 min |
| 2 | In-game self-test and screenshot tour (`Test-Release.ps1 -InGame`) | 5 min per game |
| 3 | In-game checklist | about 30 min per game |
| 4 | Install the release zip | 5 min |

Close the game before building: the build installs into the game folder and skips that while the game runs.

## 1. Automated checks

```powershell
.\tools\Test-Release.ps1 -Build
```

This builds both games and runs:

- **Unit and performance tests** ([Tests/QuickSlotsPlus.Tests](Tests/QuickSlotsPlus.Tests)) for the code
  in [Core/](Core/), which needs no game. They cover allowItems.json parsing and comments, picking the
  reserved or first empty slot at every slot count from 0 to 20, labels and custom labels, keeping
  bindings when the slot count changes, and the file cache. The performance tests set budgets for the
  pickup and redraw paths.
- **Version**: `versionString` matches `release/manifest.json`.
- **Localization**: every game language is present and valid JSON, every file has the same keys,
  nothing is empty, every key the code uses exists, no key is unused, `{0}` survives, slots 6-20 match
  the game's own wording for slots 1-5 in that language, and each game's tooltip names its own plugin folder.
- **Code rules**: no hard-coded English shown to players, no `LabelLanguageId`, no commented-out
  logging, no `ErrorMessage.AddDebug`, nothing logged per frame, no `TEMPORARY` markers.
- **Release folder and zip**: only `QuickSlotsPlus.dll` and `Localization/*.json` ship. The DLL is not
  a self-test build, it carries the version and it is newer than the sources. Zip paths use forward
  slashes.

`tools\Package-Release.ps1`, which deploy-nexus runs for each game, runs the same checks on the zip.
It deletes the zip if any check fails.

## 2. In-game self-test

The full regression and the screenshot tour are release checks. One command runs both, in each game:

```powershell
.\tools\Test-Release.ps1 -Build -InGame
```

For each game it builds the self-test, runs `tools\Run-SelfTest.ps1 -Tour` (closes and starts the
game, loads the newest save, runs every test, then saves the tour's screenshots to
`docs\item-wheel\tour\`), and installs the normal build again. Below Zero's menu ignores the virtual
pad, so load its save yourself when asked. Look through the tour's screenshots for anything out of place.

**While working on something, run only the tests it touches.** Each test has a name, its method name
in [SelfTestRunner.cs](SelfTest/SelfTestRunner.cs), which every run lists at the top of the log:

```powershell
.\tools\Run-SelfTest.ps1 -Only WheelVehicles
.\tools\Run-SelfTest.ps1 -Only "WheelPadRelease,WheelOverlayPicker"
.\tools\Run-SelfTest.ps1 -Only Wheel
```

A name also picks the tests that start with it (`Wheel` is every item wheel test). Build the
self-test first (`-p:SelfTest=true`, below).

To run it by hand instead:

```powershell
msbuild QuickSlotsPlus.csproj /restore /p:Configuration=Subnautica /p:SelfTest=true
msbuild QuickSlotsPlus.csproj /restore /p:Configuration=BelowZero /p:SelfTest=true
```

A self-test build goes to `build\<game>-SelfTest\` and is installed into the game, but never into
`release\`. Load a save with a few tools in the inventory (knife, scanner, flashlight) and some items on
the quickbar. Stand on foot with the PDA closed. Open the dev console (`Shift+Enter`, or F3 and then the
console toggle) and type `qsp_selftest`. Don't touch anything for about 10 seconds.

It reports `N passed, N failed, N skipped` on screen. Each check is a `[PASS]`/`[FAIL]`/`[SKIP]`
line in `BepInEx\LogOutput.log`. It covers:

- every slot count from 0 to 20, plus out-of-range values from a hand-edited config.json, checking
  the quickbar, the HUD icons and the labels
- items kept when the count drops and comes back (20 -> 3 -> 20)
- every toggle on and off, and the label size and position sliders at min and max (plus label color on Below Zero)
- labels for slots 6-20 matching their bindings, and selecting slots 6-20 through the hotkey handler
- "Do Not Add New Items to Empty Slots" on and off
- allowItems.json reserved, `-1`, `//` and `/* */` comments, a slot past the bar, empty,
  all-comment, malformed and missing
- customLabels.json override and malformed
- every mod string translated in the current language
- no errors or exceptions logged during any of it
- **performance**: `InputHandler.Update` (every frame), the slot choice on pickup, `DrawLabels` and
  `RedrawQuickSlots`, each against a budget. The timings are also appended to
  `BepInEx\QuickSlotsPlus-perf.csv`; compare them with the previous release.

Everything is restored at the end: the options (config.json is never written), the quickbar, and
your allowItems.json and customLabels.json. **Rebuild without `/p:SelfTest=true` afterwards**, so the
game goes back to a normal build.

## 3. In-game checklist

### Fresh start, all mods' config deleted

```powershell
.\tools\Reset-GameConfig.ps1 -Configuration Subnautica -IncludePluginFiles
```

This moves `BepInEx\config` aside for every mod. Nothing is deleted.

- [ ] The game reaches the main menu, and LogOutput.log has no errors from QuickSlots+.
- [ ] Options > Mods > QuickSlots+ shows translated labels (not field names) and the defaults: 10 slots,
      bind-to-empty disabled, labels on, piloting labels off, size 20, position 0/0.
- [ ] `BepInEx\config\QuickSlotsPlus\config.json` is created once an option is changed.
- [ ] New game (Subnautica: the intro lifepod still binds items you pick up during the intro) and
      loading an existing save both show 10 slots with labels.
- [ ] Afterwards: `.\tools\Reset-GameConfig.ps1 -Configuration Subnautica -Restore`

### Options menu, live

Change each one in the Mods tab with a save loaded, and watch the quickbar update without a restart.

- [ ] Slot count 0 (no bar and no errors), 1, 5, 6, 12, 20. Going from 20 to 3 and back keeps slots 1-3.
- [ ] Do Not Add New Items to Empty Slots: on, pick up a tool and it stays off the bar; off, it goes to
      the first empty slot.
- [ ] Show HotKey labels: off removes them, on draws them, with no duplicates after toggling a few times.
- [ ] Label size 10 and 80, horizontal -30 and 30, vertical -20 and 100: the labels move and resize.
- [ ] Below Zero: label color changes the labels.
- [ ] Restart the game: every changed value is kept.

### Hotkeys 6-20, real key presses

- [ ] Subnautica: the defaults 6, 7, 8, 9, 0, -, = select slots 6-12. Bind 13-20 in Options > Controls
      (the rows show as "Slot 13".."Slot 20" in your language). Each key selects its slot, and the label
      changes the moment you rebind it.
- [ ] Below Zero: bind slots 6-20 in Options > Mods > QuickSlots+. Each key selects its slot and the
      label updates.
- [ ] Pressing a slot's key again holsters the item. Pressing the key of an empty slot does nothing.
      Keys past the slot count do nothing.
- [ ] Mouse wheel cycling goes through all 20 slots.
- [ ] Controller: the labels show controller icons and the quickbar cycles. With keyboard and controller
      both in use, items don't flicker or unequip.

### Vehicles

Do each with "Show labels while piloting" off, then on. Enter and exit at least three times, and check
that the labels never stack up or stay behind.

- [ ] Subnautica: Seamoth, Prawn suit (the first two labels read as the mouse buttons), Cyclops helm.
- [ ] Below Zero: Seatruck, Prawn suit, Snowfox.
- [ ] After exiting, the quickbar and the held item are as before.

### Languages

- [ ] Switch the game language with the Mods tab open. The option labels change straight away. Tooltips
      change after the panel is reopened.
- [ ] Check English, one Latin script language (German), Cyrillic (Russian), CJK (Japanese or Chinese) and
      Thai. The text fits, there are no empty boxes, and slots 6-20 in Controls read like slots 1-5.
- [ ] Put a typo in allowItems.json and pick something up. The red error is in the game language and
      shows once, not on every pickup.

### allowItems.json and customLabels.json

Use the README examples.

- [ ] `"Knife": 5` puts the knife in slot 5 even with bind-to-empty disabled. `"Flare": -1` puts flares
      in the first empty slot that isn't reserved.
- [ ] A reserved slot above the slot count falls back to the first empty slot.
- [ ] Edits made while the game runs take effect on the next pickup. Deleting the file stops the reservations.
- [ ] A custom label (e.g. `"Alpha6": "Six"`) shows on the next redraw (toggle labels). A malformed
      file shows a translated error and the default labels.

### Nitrox (Subnautica)

- [ ] With Nitrox installed, the game gets past the epilepsy warning. The log has `Transpiled
      GameInputSystem.Initialize for Nitrox keybinds.`
- [ ] Host or join a session: slots 6-20 work, Nitrox's own keys (chat, etc.) work, and there are no
      exceptions in the log.

### Save, load, other mods

- [ ] Items in slots 6-20 are still there after save and reload, and after quitting to the menu and loading again.
- [ ] With the other installed mods (e.g. EasyCraft_BZ, SubnauticaMap_BZ) the log is clean.
- [ ] Play for 10 minutes with 20 slots and labels on. There is no stutter on pickup or when opening
      the PDA, and the FPS matches labels off.

### Logs, for bug reports

- [ ] LogOutput.log at the default level has no QuickSlots+ errors. It does have the `Transpiled
      QuickSlots.Update/SelectInternal/DeselectInternal` lines; a `Could not find ...` warning means a
      game update broke a patch.
- [ ] Options > Mods > Nautilus > Extra item info = "Mod name and item ID" shows the TechType in item
      tooltips, which is where the README sends players for allowItems.json names.

## 4. Install the release zip

- [ ] `tools\Package-Release.ps1` made both zips and its checks passed.
- [ ] Extract each zip into a clean game folder that has BepInEx and Nautilus, and install it once
      through Vortex as well. The mod loads, the Localization folder is next to the DLL, and there is no
      self-test console command (`qsp_selftest` is unknown).
