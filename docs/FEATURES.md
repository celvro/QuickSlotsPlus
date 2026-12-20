# Feature map

Every feature, the files that make it, what it should do, and what tests it. Scan the **Status**
and **Gaps** columns for what is still missing; use the Done rows when writing the Nexus description
or the README.

`tools\Test-Release.ps1` fails if a self-test, a unit test class or a source file is missing from
this page, so add the row when you add the test or file.

**Status:** **Shipped** is in a release. **Unreleased** is done on the branch and listed in the
README's Unreleased changes. **In progress** works but has a known hole. **Idea** isn't started.

**Tests:** *Unit* means the xUnit classes in `Tests\QuickSlotsPlus.Tests` (no game needed).
*Self-test* means the `qsp_selftest` tests, run by name with `tools\Run-SelfTest.ps1 -Only <Name>`.
*Manual* means a section of TESTING.md's in-game checklist.

## Classic quickbar

| Feature | Status | Files | Expected behaviour | Unit | Self-test | Manual | Gaps |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Up to 20 slots | Shipped | `Patches/Inventory_Awake_Patch.cs`, `QuickSlotsPlus.cs` (RedrawQuickSlots) | Slot Count 0-20 resizes the bar live; out-of-range values clamp; bound items survive a resize as far as they fit. | BindingsTests | SlotCounts, SlotCountClamped, BindingsKept, SingleInputHandler | Options menu, live | |
| Slot names for slots 6-20 | Shipped, rewritten (Unreleased) | `Patches/QuickSlots_SlotNames_Patch.cs` | Every read of `QuickSlots.slotNames` in Update / SelectInternal / DeselectInternal goes to a 20-long array, so equipping from slot 6-20 never throws. | | SlotNamesPatched | | |
| Hotkeys 6-20 | Shipped | `QuickSlotsPlus.cs` (Slot6-Slot20, SN), `StandardConfig.cs` HotKey6-20 + `Utility/HotKeys.cs` (BZ), `Utility/InputHandler.cs` | Each hotkey selects its slot; Subnautica binds them in Options > Mod Input, Below Zero in the mod's menu. | | ExtraSlotHotkeys | Hotkeys 6-20, real key presses | Ctrl / Alt modifiers can't be used (known issue). |
| Hotkey labels | Shipped | `Utility/LabelUtil.cs`, `Core/LabelText.cs`, `Patches/uGUI_QuickSlots_Init_Patch.cs`, `Patches/GameInput_Patch.cs` | A label over each slot shows its binding, with symbols for number keys; it is redrawn on Init and on a rebind only, never per frame or on a device switch. | LabelTextTests, ExosuitLabelTests | ShowLabelsToggle, LabelSliders, LabelColor, ExtraSlotLabels, LabelsCentred, MixedInput | Hotkeys 6-20, real key presses | Label Color is Below Zero only; custom labels are tinted differently in the two games. |
| Labels while piloting | Unreleased (live) | `StandardConfig.cs`, `Utility/LabelUtil.cs`, `QuickSlotsPlus.cs` | Off: no labels in vehicles. On: vehicle labels show, the Prawn Suit's first two as the mouse buttons. The option applies without leaving the vehicle. | ExosuitLabelTests | ShowLabelsWhilePilotingToggle (on foot) | Vehicles | The in-vehicle side is manual only. |
| Mixed input | Shipped (3.0.0 removed the redraw on device switch) | `Utility/LabelUtil.cs`, `QuickSlotsPlus.cs` (DrawCount / RedrawCount) | Moving with a controller stick while using the mouse redraws nothing and allocates nothing, in both styles and with the wheel open. | | MixedInput | Item Wheel, real input | Below Zero can't take fake devices, so its pass flips the device and raises the game's events directly. |
| Don't add new items to empty slots | Shipped | `Patches/QuickSlots_BindToEmpty_Patch.cs` | On (default): pickups don't fill empty slots, except those reserved in allowItems.json. | SlotPickerTests | BindToEmptyToggle | allowItems.json and customLabels.json | |
| allowItems.json | Shipped | `Core/AllowItems.cs`, `Core/CachedJsonFile.cs`, `Patches/QuickSlots_BindToEmpty_Patch.cs` (ItemHelper) | TechType → slot (or -1 for the first empty); comments allowed; re-read when the file changes; a malformed file shows one translated error and reserves nothing. | AllowItemsTests, SlotPickerTests, CachedJsonFileTests | AllowItemsFile | allowItems.json and customLabels.json | |
| Pin items to slots | Unreleased (4.0) | `Utility/QuickSlotOverlay.cs` (PinSlot, ClearSlot), `Utility/ReservedSlots.cs` (the PDA), `Patches/uGUI_QuickSlots_Hover_Patch.cs`, `Utility/WheelInput.cs` (PinDown), `Patches/QuickSlots_BindToEmpty_Patch.cs` (ItemHelper.TogglePin), `Core/AllowItems.cs` (Reservations) | In the overlay, or on the bar while the PDA inventory is open, Reload (R / X / square) on a slot pins its item there (or unpins it) and writes allowItems.json, keeping its comments; one item per slot; clearing a slot in the overlay unpins it; a malformed file is left alone. | ReservationsTests | PinnedSlots | allowItems.json and customLabels.json | The PDA's hover and Pin press are faked in the self-test (PdaForTest, HoverForTest); a real PDA press is manual. Unbinding a slot in the PDA (dragging the item off) keeps the pin. |
| Reserved slot marks | Unreleased (4.0) | `Utility/ReservedSlots.cs`, `Utility/PinSprite.cs`, `Utility/WheelIcon.cs`, `Utility/WheelRing.cs` | Pins show only where they are set: in the overlay and on the bar with the PDA inventory open, green (top right) on a slot pinned to its item, grey on the hovered filled slot that isn't; none on empty slots or in play. While a pinned slot is empty and none of its item is carried, the item shows faint and grey (greyscale, 28 % alpha), on the bar and in the overlay. The pin is a loaded game sprite named pin if there is one, else drawn. | ReservationsTests | PinnedSlots, WheelMemory | allowItems.json and customLabels.json | |
| customLabels.json | Shipped | `Utility/LabelUtil.cs` (CustomLabels), `Core/LabelText.cs`, `Core/CachedJsonFile.cs` | Binding name → label text, overriding the built-in symbols; malformed → one error, default labels. | LabelTextTests, CachedJsonFileTests | CustomLabelsFile | allowItems.json and customLabels.json | |
| Nitrox keybinds | Shipped | `Patches/GameInputSystem_Initialize_Patch.cs`, `Core/NitroxButtons.cs` | Subnautica: Nitrox's buttons (1000+) get input actions, so Nitrox gets past the epilepsy warning with Nautilus pre.45+. | NitroxButtonsTests | | Nitrox (Subnautica) | Nitrox runs through its own launcher: manual only. `tools\Update-Deps.ps1 -Nitrox -Install` fetches the newest build. |
| Translations (39 languages) | Shipped | `release\<game>\...\Localization\*.json`, `QuickSlotsPlus.cs` (RegisterLocalization), `Utility/Translations.cs`, `StandardConfig.cs` | Every option, tooltip and error in the game's language, switching live in the Mods tab; text outside the menu falls back to English. | | CurrentLanguage, Languages | Languages | Test-Release checks every file has the same keys. |
| Classic performance | Shipped | `Utility/InputHandler.cs`, `Utility/LabelUtil.cs` | No per-frame allocation; redraws and pickups within their timing budgets. | PerformanceTests, RunTimeoutTests | Performance | Save, load, other mods | |

## Item wheel (Quickbar Style: Item Wheel)

| Feature | Status | Files | Expected behaviour | Unit | Self-test | Manual | Gaps |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Style option | Unreleased | `StandardConfig.cs`, `Core/Options.cs`, `Utility/ItemWheel.cs` | Classic is the default. Item Wheel hides the bar on foot with the PDA closed; switching back gives the bar and its labels back with nothing left on screen. | | WheelHud, WheelOff | Item Wheel, real input | |
| Equipped item HUD | Unreleased | `Utility/ItemWheel.cs`, `Utility/WheelIcon.cs`, `Core/HudLayout.cs` | One icon for the equipped item, with its hotkey and battery/durability bar, at one of five positions and a size of 40-160; nothing shows when nothing is equipped. | HudLayoutTests, PopupIconSizeTests | WheelHud, WheelHudLayouts, WheelEmptyHotkey | Item Wheel, real input | |
| Previous / next popup | Unreleased | `Utility/ItemWheel.cs`, `Core/Popup.cs`, `Core/SlotCycle.cs` | Skips empty slots; the neighbours slide in briefly and fade after the set time; holding the key steps without the popup; with nothing equipped it brings back the last item, or else the first filled slot. | SlotCycleTests, PopupAndGestureTests | WheelPopup, WheelResume, WheelSwipe, WheelPopupPrompts | Item Wheel, real input | |
| Radial wheel | Unreleased | `Utility/ItemWheel.cs`, `Utility/WheelRing.cs`, `Utility/WheelCone.cs`, `Utility/WheelPointer.cs`, `Utility/WheelCircleLine.cs`, `Core/WheelGeometry.cs`, `Core/WheelLook.cs`, `Core/WheelRules.cs` | Hold the wheel key (middle mouse / Cycle next): the filled slots in a circle; point and let go (or click, per Wheel Selection) to equip; the middle changes nothing; it takes the look input and hides the crosshair while open. | WheelGeometryTests, RingLayoutTests, ConeGlowTests, GlowRippleTests | WheelPick, WheelOpenState, WheelSelectOption, WheelRingLooks, WheelEscape | Item Wheel, real input | |
| Controller | Unreleased | `Utility/WheelInput.cs`, `Core/Stick.cs`, `Patches/ItemWheel_Patches.cs` (GameInput_GetMoveDirection / GetLookDelta, GamepadInputModule) | Tap Cycle next / previous to step, hold to open the wheel / overlay; aim with either stick past the dead zone; letting the stick go keeps the choice; the stick doesn't move the player while open. | StickTests, StickLatchTests, StickGlowTests | WheelPadRelease, WheelPadHold | Item Wheel, real input | The virtual pad can't drive Below Zero (legacy input), so its controller tests use stick fakes. |
| Full overlay | Unreleased | `Utility/QuickSlotOverlay.cs`, `Core/Overlay.cs`, `Patches/ItemWheel_Patches.cs` (PDA_Open, IngameMenu_Open) | Every slot including empty ones; pick to equip; Clear empties the hovered slot; never open with the PDA; Pause option (same as PDA / always / never); Esc closes it, not into the pause menu. | OverlayRingTests | WheelOverlay, WheelClear, WheelEscape | Item Wheel, real input | |
| Overlay item picker | Unreleased | `Utility/QuickSlotOverlay.cs`, `Core/Overlay.cs` (PickerGrid), `Utility/WheelRing.cs` | An empty slot opens a grid of the inventory's tools; the mouse cursor shows and is unlocked, hover highlights, a click binds, a click between items does nothing, and the cursor locks again on close. | PickerGridTests | WheelOverlayPicker | Item Wheel, real input | More than 32 tools: the rest aren't shown and there's no "+N". |
| PDA assign | Unreleased | `Utility/ItemWheel.cs`, `Patches/ItemWheel_Patches.cs` (QuickSlots_BeginAssign, uGUI_Tooltip_Set, TooltipFactory_ItemActions), `Patches/WheelInput_Patches.cs` (uGUI_ItemsContainer_Click) | In the PDA the bar is hidden; the wheel key over a tool opens the assign wheel to bind it; the PDA's own assign still works. Assigning always selects then confirms, whatever Quick Select says. The inventory under the wheel takes no click or drag while it is open, nor until the button that closed it is up (no item picked up onto the cursor). | | WheelPdaAssign | Item Wheel, real input | The click blocking is checked by calling the patch; a real click is manual. |
| Slot hotkeys with a wheel open | Unreleased | `Patches/WheelInput_Patches.cs` (QuickSlots_SlotKeyDown), `Utility/ItemWheel.cs` (UseSlot) | A slot's hotkey (1-0, 6-20) with the wheel open uses that slot, whatever is hovered, and closes the wheel: binds the item being assigned in the PDA, equips on foot. | | WheelPick, WheelPdaAssign | Item Wheel, real input | Real key presses are manual. |
| Tool prompt under the compass | Unreleased | `Utility/UseTextMover.cs` | With the HUD at the bottom centre, the game's tool / vehicle prompt moves up under the compass and comes back when the HUD moves. | | WheelUseText | Item Wheel, real input | |
| Vehicles and teleporting | Unreleased | `Utility/ItemWheel.cs`, `QuickSlotsPlus.cs` | Vehicles get the game's own bar and no wheel; after exiting, the wheel is back. Below Zero's Seatruck teleportation tool works and the hotkeys come back after. Subnautica: the Slot 1 key fires a Seamoth's sonar module, with the classic bar and the wheel. | | WheelVehicles, VehicleUpgrades, WheelTeleport, WheelEdgeCases | Vehicles | |
| Button glyphs | Unreleased | `Core/InputGlyphs.cs`, `Utility/WheelInput.cs` | Prompts show the bound buttons, with the middle mouse button as its glyph. | InputGlyphsTests | WheelPopupPrompts | | Idea: custom glyphs for other buttons. |
| Fits every language and resolution | Unreleased | `Utility/ItemWheel.cs`, `Utility/WheelRing.cs`, `Utility/QuickSlotOverlay.cs` | German, Japanese and English texts fit, with every glyph; 720p to 4K keep the same size on screen. | | Languages, Resolutions | Languages | |
| Memory and garbage | Unreleased | all of the above | 20 rounds of redraws, style and backdrop changes leave no extra objects, textures or materials; the open wheel, overlay and picker allocate nothing per frame; quitting to the menu and loading again leaves one of each wheel object. | | WheelMemory, WheelReload, WheelPerformance, MixedInput | Save, load, other mods | WheelReload saw +4 HUD objects after a reload (within the slack, not traced). Below Zero's runtime can't measure allocations. |

## Settings players may want that don't exist

| Idea | Why | Status |
| --- | --- | --- |
| Wheel mouse sensitivity | Aiming the wheel with the mouse uses a fixed scale. | Idea |
| Controller tap time | Tap vs hold on Cycle next / previous is fixed at 0.3 s (`ItemWheel.TapTime`). | Idea |
| Label Color in Subnautica | Only Below Zero has it. | Idea |

## Tooling (not shipped to players)

| Tool | Files | What it does | Tests |
| --- | --- | --- | --- |
| In-game self-test | `SelfTest/SelfTestRunner.cs`, `SelfTest/SelfTestRunner.Wheel.cs`, `SelfTest/SelfTestRunner.Classic.cs`, `SelfTest/SelfTestRunner.Languages.cs`, `SelfTest/SelfTestRunner.Shots.cs`, `SelfTest/SelfTestCommands.cs` | `qsp_selftest`, only in `-p:SelfTest=true` builds; loads the newest save by itself; README pictures (ReadmeShots, HeroShot). | Test-Release fails if a release DLL contains it. |
| Release checks | `tools/Test-Release.ps1`, `tools/Package-Release.ps1` | Unit tests, version sync, localization, code rules, release folder and zip; `-InGame` runs the self-test and the tour in both games. | |
| Game control | `tools/Game.ps1`, `tools/GamePaths.ps1`, `tools/Wait-World.ps1`, `tools/Run-SelfTest.ps1`, `tools/Reset-GameConfig.ps1`, `tools/Press-Pad.py` | Start / stop the game, find its folders (QSP_SUBNAUTICA_DIR / QSP_BELOWZERO_DIR), wait for the world, run tests, set the config aside. | |
| Dependencies | `tools/Update-Deps.ps1` | Shows and installs the newest Nautilus from GitHub into both games (and restores Vortex's copy); fetches the newest Nitrox. | |
| Nautilus | `tools/Build-Nautilus.ps1` | Builds a local Nautilus checkout with dotnet (C# 14) and installs it into the game, or restores the stock DLL. | |
| Pictures | `tools/Compose-Hero.ps1`, `tools/Make-TourSheet.ps1` | Builds the README's main picture and the tour contact sheet. | |

Other source files: `Properties/AssemblyInfo.cs` (version from `versionString`), `Core/RunTimeout.cs`
(the self-test's time limit, RunTimeoutTests).
