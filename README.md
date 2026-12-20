
# QuickSlots+

A C# mod for Subnautica to add more slots.

## Features

* Up to 20 slots with hotkeys
* Optional Item Wheel style: one icon for the equipped item, a radial wheel to pick another, and an overlay of every slot
* Disable adding new items to the quick slots
* Custom hotkey labels
* Translated into all 39 languages the game supports
* Works with Nitrox

> [!Warning]
> Switched from SMLHelper to Nautilus, make sure to update.

## Requirements

* [BepInEx](https://www.nexusmods.com/subnautica/mods/1108)
* [Nautilus](https://www.nexusmods.com/subnautica/mods/1262) (formerly SMLHelper) — **1.0.0-pre.46 or newer**. Earlier builds have no `CreateInput` API, so the extra slots cannot register and the mod fails to load with a `TypeInitializationException`.

> [!Note]
> Vortex resolves Nautilus from Nexus normally. Thunderstore mod managers (r2modman, Gale,
> Thunderstore Mod Manager) cannot, because Nautilus is not published on Thunderstore — if you
> installed QuickSlots+ from Thunderstore, install Nautilus from the Nexus link above by hand.

## Installation

Automatic:
Use the Vortex mod manager to install from [NexusMods](https://www.nexusmods.com/subnautica/mods/984?tab=files).

Manual:
1. Install BepInEx and the Nautilus plugin.
2. Download zipfile from the [releases page](https://github.com/celvro/QuickSlotsPlus/releases) and extract.
3. Copy the `BepInEx\` folder to your game directory. The path should end up like `Subnautica\BepInEx\plugins\QuickSlotsPlus`.

## Build from source

1. Install Visual Studio or use msbuild. Game assemblies are pulled automatically via NuGet (`Subnautica.GameLibs` / `Subnautica.BelowZero.GameLibs`).
1. Change the $(GameDir) property in the .csproj file if needed, it defaults to Steam directory on C: drive.
1. In VS select Build -> Build Solution (or `msbuild QuickSlotsPlus.csproj /p:Configuration=Subnautica` / `BelowZero`), it will copy the files into your BepInEx folder. The copy into the game folder is skipped while the game is running, because it keeps the DLL locked; close the game and build again.
1. Launch Subnautica.

Before a release, run `.\tools\Test-Release.ps1 -Build` and the in-game checklist in [TESTING.md](TESTING.md).
The unit tests alone: `dotnet test Tests\QuickSlotsPlus.Tests`.

## Controller Support

Now supports Controller icons on hotbar!

## Item Wheel

Set **Quickbar Style** to **Item Wheel** in Options > Mods > QuickSlots+ to swap the bar for a
single icon of the equipped item. Classic Bar stays the default.

![The item wheel](docs/item-wheel/sn-wheel-and-pda-assign.jpg)

| | Keyboard and mouse | Controller |
|---|---|---|
| Pick an item | Hold **Item Wheel** (middle mouse button), point at an item, let go | Hold **Cycle next**, point with a stick, let go |
| Previous / next item | Mouse wheel (shows a short popup of the items around it) | Tap **Cycle previous** / **Cycle next** |
| See and edit every slot | **Quick Slot Overlay** (G) | Hold **Cycle previous** |
| Bind an item from the PDA | Hover it and press **Item Wheel**, then pick the slot | Hover it, hold **Cycle next**, pick the slot |

* The number keys and hotkeys 6-20 still select their slots.
* With nothing equipped, previous or next brings back the last item, or the first filled slot.
* The overlay shows every slot, empty ones too. Pick a slot to equip it, or to fill it with an item
  from a box of your inventory's tools. It never opens together with the PDA, and pauses the game
  like the PDA does (see **Pause Game in Quick Slot Overlay**).
* **Wheel Selection**: equip on letting go (default), or keep the wheel open until you press Select.
* **Equipped Item Position**, **Equipped Item Size**, **Popup Item Size** and **Popup Time** place
  the icon and its popup. Bottom Center moves the game's tool prompt up under the compass.
* **Wheel Background** (blur or dark), **Stick Dead Zone** and **Show HotKey labels in the Item Wheel**.
* In vehicles the game's own bar is used as before. While the PDA is open the wheel is never shown
  over it, apart from the PDA's assign wheel.
* Rebind the two keys in Options > Controls (Subnautica) or in the mod's options (Below Zero).

## Nitrox

Tested with Nitrox 1.8.1.0 and Nautilus 1.0.0-pre.56. No extra setup is needed, and the old
`"NitroxCompat"` setting from SMLHelper no longer exists.

Nitrox 1.8.1.0 hangs on the epilepsy warning screen with Nautilus 1.0.0-pre.45 or newer, even without
other mods. QuickSlots+ includes a workaround for this, so if you remove it you will also need to roll
Nautilus back to 1.0.0-pre.44 to keep playing Nitrox. Nitrox's chat and Discord keys keep their defaults
but can't be changed in the options menu.

> [!Warning]
> Nitrox saves your quick slot bindings per world at whatever length your client used, and
> restores them without checking the slot count in effect. Lowering **Slot count**, or joining a
> world with the mod removed, after playing with more slots can raise an `IndexOutOfRangeException`
> while the world loads. Keep the slot count consistent for a given Nitrox save.

### Reserve Item Slots

You can add a file named `BepInEx\plugins\QuickSlotsPlus\allowItems.json` (`QuickSlotsPlus_BZ` on Below Zero) to allow/reserve items to auto equip to specific slots.
The first value is the TechType, and the second is the slot number to reserve. Use -1 to equip to the first empty non-reserved slot.

For example to reserve slot 5 for Knife and choose the first empty slot for Flares:
```json
{
    "Knife": 5,
    "Flare": -1
}
```
To find an item's TechType, go to Options > Mods > Nautilus and set **Extra item info** to **Mod name and item ID**. Every item's tooltip then shows its TechType, modded items included.

### Add custom labels

1. Set hotkey in game, look at name.
2. Create a file named `BepInEx\plugins\QuickSlotsPlus\customLabels.json`. Limited support for unicode.
```json
{
    "LeftArrow": "⬅️",
    "RightArrow": "Right"
}
```
3. I've already added some [default custom labels](https://github.com/celvro/QuickSlotsPlus/blob/fe41a7685674630b3e1b4fba457562b3d6f3bd66/Utility/LabelUtil.cs#L112). 
You can override them with the KeyCode name.

## Known issues

* Can't use CTRL or ALT modifiers for hotkeys
* Sometimes while testing Nitrox my equipped tool icon disappeared

## Translations

The options menu is translated into every language the game ships with. The files live in `Localization\`
next to the DLL, one JSON file per language, named exactly like the game's own language files
(`German.json`, `Spanish (Latin America).json`, ...). Slot names follow each language's own wording for
the vanilla slots, so slots 6-20 read like slots 1-5 in the key bindings menu.

To fix or improve a translation, edit the matching file and keep every key; a language that is missing
a key falls back to English. Option labels switch as soon as you change the language in the options
menu. Tooltips switch the next time the options panel is opened.

## Changes

### Unreleased

* New optional **Item Wheel** quickbar style, with keyboard, mouse and controller support (see [Item Wheel](#item-wheel))
* Below Zero: redrawing the quickbar (changing the slot count or labels, or rebinding a key) during a teleport with the Seatruck teleportation tool or while dying no longer turns the quick slot hotkeys back on mid-sequence
* Fixed picking up items and drawing labels breaking when `allowItems.json` or `customLabels.json` was empty or entirely commented out
* A malformed `allowItems.json` now shows its error once instead of on every pickup, and deleting the file while playing clears its reservations
* `allowItems.json` and `customLabels.json` are only re-read when they change, instead of on every pickup and redraw
* Error messages are translated
* Below Zero: the Slot 6-20 key binding rows and Label Color are translated, and the tooltip names the right folder (`QuickSlotsPlus_BZ`)
* Below Zero: slots 6-20 match the game's own wording in Chinese (Simplified), Hungarian, Norwegian, Serbian and Thai
* Below Zero: less work per frame for the slot 6-20 hotkeys
* Subnautica: fixed a typo in the Chinese (Simplified) slot names
* A slot count above 20 in a hand-edited config is capped at 20
* To find an item's TechType for `allowItems.json`, use Nautilus's **Extra item info** option (item tooltips) instead of the debug log

### 3.2.0 (Translations)

* Added translations for all 39 languages the game supports, for both Subnautica and Below Zero
* Reviewed and corrected the Spanish wording, and added Spanish (Latin America)
* Fixed the options menu showing the raw setting names (such as `slotCount`) instead of labels, in every language including English
* Option labels now update immediately when the language is changed
* Fixed the quickbar dropping back to 5 slots and items flickering between equipped and unequipped. The patches were being removed when Unity destroyed the plugin component during the first scene load, which undoes the 3.1 change below
* Fixed the hotkeys for slots 6 and up on Subnautica, which stopped working along with the plugin component. They are now read from the inventory, as Below Zero already did

### 3.1 (Nitrox fix)

* Fixed the game hanging on the epilepsy warning screen when using Nitrox with Nautilus 1.0.0-pre.45 or newer
* Tested quick slots 7-10 and saved slot positions with Nitrox 1.8.1.0 and Nautilus 1.0.0-pre.56
* Requires Nautilus 1.0.0-pre.46 or newer
* Harmony patches are now removed when the plugin is unloaded

### 2.0 (Nautilus update)

* Updated from SMLHelper to Nautilus
* Fixed display of controller icons for slot labels

[Noticed a bug?](https://github.com/celvro/QuickSlotsPlus/issues)
