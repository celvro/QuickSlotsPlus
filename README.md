# QuickSlots+

A Subnautica and Subnautica: Below Zero mod that gives you up to 20 quick slots, with hotkeys,
hotkey labels, slots reserved for chosen items and, new in the Wheel Update, an optional item wheel.

![The item wheel](docs/screenshots/sn-item-wheel.jpg)

## The Wheel Update

The quickbar can now be an **item wheel**: one icon of the equipped item in a corner of the screen,
a radial wheel to pick another, and an overlay of every slot to rearrange them.

**It is off by default.** Nothing changes until you turn it on, and your slots, hotkeys and
`allowItems.json` work the same in both styles.

To turn it on: **Options > Mods > QuickSlots+ > Quickbar Style > Item Wheel**.

| | Keyboard and mouse | Controller |
|---|---|---|
| Pick an item | Hold **middle mouse button**, point at an item, let go | Hold **Cycle next**, point with a stick, let go |
| Previous / next item (also steps round an open wheel) | Mouse wheel | Tap **Cycle previous** / **Cycle next** (D-pad left / right) |
| See and edit every slot | **G** | Hold **Cycle previous** |
| Close the wheel or the overlay | Middle mouse button (in the overlay right click clears a slot) | **Cancel** |
| Pin the item to its slot (overlay or PDA inventory) | **R** (Reload) | **Reload** (X / square) |
| Bind an item from the PDA | Hover it, press the middle mouse button, pick the slot | Hover it, hold **Cycle next**, pick the slot |

The number keys and the hotkeys for slots 6-20 still equip their slots. In vehicles the game's own
bar is used, as before. The defaults of the new options are in [Settings](#settings), and the
details in [Item Wheel](#item-wheel).

**Controllers and Steam Input.** With Steam Input enabled, Steam passes the game an emulated Xbox
pad: in Below Zero leave **Options > Controller > Layout** on **Automatic**. To get your real
controller's button prompts, disable Steam Input for the game (in Steam: the game > Properties >
Controller > Disable Steam Input) and set Below Zero's **Layout** to your controller, such as
**PS5** for a DualSense. Don't leave it on Automatic then: it can read a PlayStation pad's triggers
as the right stick held over, which turns the camera and holds the wheel on one item. Subnautica
has no Layout option: with Steam Input disabled it reads your controller and shows its prompts by
itself.

## Features

* Up to 20 quick slots, each with its own hotkey
* Optional item wheel, with keyboard, mouse and controller support
* Stop new items being added to the quick slots, except the ones you reserve slots for
* Hotkey labels on the slots, which you can replace with your own text or symbols
* Translated into all 39 languages the game supports
* Works with Nitrox

> [!Warning]
> Uninstall **MoreQuickSlots** if you have it. The two mods do the same job and break each other:
> typically only slots 1-5 work. See [Mod compatibility](#mod-compatibility).

## Requirements

* [BepInEx](https://www.nexusmods.com/subnautica/mods/1108) (Tobey's BepInEx Pack)
* [Nautilus](https://www.nexusmods.com/subnautica/mods/1262) **1.0.0-pre.46 or newer**. With an
  older Nautilus the mod fails to load with a `TypeInitializationException`.

QuickSlots+ no longer uses SMLHelper or QModManager.

## Installation

**With Vortex:** click **Mod Manager Download** on the
[Files tab](https://www.nexusmods.com/subnautica/mods/984?tab=files). Vortex installs BepInEx and
Nautilus too if they are missing.

**By hand:**

1. Install BepInEx and Nautilus, and start the game once so BepInEx creates its folders.
2. Download the zip from the [Files tab](https://www.nexusmods.com/subnautica/mods/984?tab=files) or
   the [GitHub releases](https://github.com/celvro/QuickSlotsPlus/releases).
3. Copy the zip's `BepInEx` folder into your game folder, so that you end up with:

   ```
   Subnautica\BepInEx\plugins\QuickSlotsPlus\QuickSlotsPlus.dll
   Subnautica\BepInEx\plugins\QuickSlotsPlus\Localization\English.json (and 38 more)
   ```

   For Below Zero the folder is `SubnauticaZero\BepInEx\plugins\QuickSlotsPlus_BZ\`.

**Check it worked:** QuickSlots+ is listed in Options > Mods. If it isn't, see the [FAQ](#faq).

> [!Note]
> Thunderstore mod managers (r2modman, Gale, Thunderstore Mod Manager) can't install Nautilus,
> because it isn't published there. If you installed QuickSlots+ from Thunderstore, install
> Nautilus by hand from the link above.

**Updating:** replace the folder. Your settings are kept in `BepInEx\config\QuickSlotsPlus\`,
and `allowItems.json` and `customLabels.json` are kept as long as you don't delete them.

## Settings

All in **Options > Mods > QuickSlots+**, in this order. Most take effect at once.

| Setting | Default | |
|---|---|---|
| Quickbar Style | Classic Bar | Classic Bar or Item Wheel |
| Slot Count | 10 | 0 to 20. Restart the game after going below 5 |
| Do Not Add New Items to Empty Slots | On | Picked-up items stay off the bar, unless `allowItems.json` reserves a slot for them |
| **Item wheel** | | Used with Quickbar Style = Item Wheel |
| Item Wheel (Quick), Item Wheel | Middle mouse button, G | Below Zero only: in Subnautica these are in Options > Mod Input |
| Equipped Item Position | Bottom Right | Also Bottom Center, Bottom Left, Top Left, Top Right |
| Equipped Item Size | 88 | The previous / next popup's items scale with it |
| Popup Time (seconds) | 2.0 | |
| Wheel Background | Blur | Or Dark |
| Stick Dead Zone | 40% | Raise it if the selection jumps when you let go of the stick |
| Pause Game in Item Wheel | Same as PDA | Or Always, Never. The overlay only: the quick wheel never pauses |
| Show HotKey labels in the Item Wheel | On | |
| **Hotkey labels** | | Labels on the classic bar's slots |
| Show HotKey labels | On | |
| Show labels while piloting Vehicles | Off | |
| Label Color | White | Below Zero only |
| Label Size, Horizontal Position, Vertical Position | 20, 0, 0 | |
| **Slot 6 - Slot 20** | 6, 7, 8, 9, 0, -, = | Below Zero only. Subnautica has them in Options > Mod Input |

## Item Wheel

![The overlay of every slot](docs/screenshots/sn-overlay.jpg)

* **The equipped item** sits in a corner of the screen, with its hotkey and its battery or
  durability bar. With nothing equipped, previous or next brings back the last item, or else the
  first filled slot.
* **The wheel** lists the filled slots only. Point at one and let go to equip it. Pointing at the
  middle and letting go changes nothing. It never pauses the game.
* **The overlay** shows every slot, empty ones included. Pick a filled slot to equip it, or an
  empty one to fill it from your inventory's tools. Its Clear button empties the slot you point at.
  It never opens together with the PDA, and it pauses the game when the PDA does.
* **Previous / next** slide the neighbouring items in briefly, at the size and for the time set
  in the options. Holding the key down steps without the popup.
* **Bottom Center** moves the game's own tool prompt (for example "Use Scanner") up under the
  compass, so the two don't overlap.
* **While the PDA is open** the wheel only shows to bind the item you hovered; the PDA's own
  assign wheel works as before.
* Rebind the keys in Options > Mod Input (Subnautica) or in Options > Mods > QuickSlots+
  (Below Zero). On a controller the wheel and overlay use **Cycle next** and **Cycle previous**,
  held, so they need no buttons of their own.

## Reserve Item Slots

With **Do Not Add New Items to Empty Slots** on, you can still let chosen items go straight to the
bar. Create `BepInEx\plugins\QuickSlotsPlus\allowItems.json` (`QuickSlotsPlus_BZ` on Below Zero)
with each item's TechType and the slot to put it in, or `-1` for the first empty slot that isn't
reserved for something else.

For example, slot 5 for the knife and the first empty slot for flares:

```json
{
    "Knife": 5,
    "Flare": -1
}
```

**Or pin it**, with no file to edit: open the PDA inventory (or, with the Item Wheel style, the
overlay), point at a quick slot holding the item and press **Reload** (R, or X / square on a
controller). That writes the entry to `allowItems.json` for you, comments kept. Press it again to
unpin; clearing the slot in the overlay unpins it too. One item per slot: pinning another item there
unpins the first.

Pins show only where you set them: in the PDA inventory and in the overlay, a pinned slot has a
green pin in its top right corner, and the slot you point at shows a grey one if pinning would pin
its item. The inventory's own items of a pinned kind carry the green pin too. During play the bar shows no pins, but a pinned slot that is empty while you carry none of
its item shows the item faint and grey, so you can see what goes there.

To find an item's TechType, go to Options > Mods > Nautilus and set **Extra item info** to
**Mod name and item ID**. Every item's tooltip then shows its TechType, modded items included.
`//` and `/* */` comments are allowed. If the file has a mistake, the game shows an error the
first time it reads it; [jsonlint.com](https://jsonlint.com/) shows where.

## Custom Labels

Replace a hotkey's label with your own text or symbol, for example to show `1` instead of the key
icon, or a word in your language. Create `BepInEx\plugins\QuickSlotsPlus\customLabels.json`:

```json
{
    "<Keyboard>/1": "壱",
    "<Keyboard>/rightArrow": "→",
    "<Mouse>/forwardButton": "M5"
}
```

![Custom labels](docs/screenshots/sn-custom-labels.jpg)

* **Subnautica** names keys by their input path: `<Keyboard>/1`, `<Keyboard>/f1`,
  `<Keyboard>/leftArrow`, `<Mouse>/middleButton`, `<Gamepad>/dpad/up`.
* **Below Zero** names them like Unity's KeyCodes: `Alpha1`, `F1`, `LeftArrow`, `Mouse2`.
* The labels use the game's own font, which has Latin, Cyrillic, Greek, Chinese, Japanese, Korean
  and many symbols; a character it doesn't have shows as a box.
* Some keys already have short built-in labels ([the list](Core/LabelText.cs)); your file
  overrides them.

## Nitrox

Tested with Nitrox 1.8.1.0 and Nautilus 1.0.0-pre.56. No extra setup is needed, and the old
`"NitroxCompat"` setting from SMLHelper no longer exists.

Nitrox 1.8.1.0 hangs on the epilepsy warning screen with Nautilus 1.0.0-pre.45 or newer, even without
other mods. QuickSlots+ includes a workaround for this, so if you remove it you will also need to roll
Nautilus back to 1.0.0-pre.44 to keep playing Nitrox. Nitrox's chat and Discord keys keep their defaults
but can't be changed in the options menu.

> [!Warning]
> Nitrox saves your quick slot bindings per world at whatever length your client used, and
> restores them without checking the slot count in effect. Lowering **Slot Count**, or joining a
> world with the mod removed, after playing with more slots can raise an `IndexOutOfRangeException`
> while the world loads. Keep the slot count the same for a given Nitrox save.

## Mod compatibility

Most reports of "QuickSlots+ doesn't work" turn out to be another mod. These are the ones players
and I have run into. If yours isn't listed, try without your other mods first, then
[report it](#reporting-a-bug).

**Don't use together:**

| Mod | What happens |
|---|---|
| MoreQuickSlots | Does the same job. Only slots 1-5 work, or items blink and re-equip over and over. Remove it, and check that no copy is left in `BepInEx\plugins` |
| Seaglide Upgrades, SeaglideEnhanced | Tools get stuck in your hand and can't be changed, with or without QuickSlots+. Reported broken on their own pages |
| Slot Extender (old, and reported in the newer one) | The extra vehicle slots disappear after a while |
| Decorations Mod (legacy) | Ignores **Do Not Add New Items to Empty Slots**, and puts placeable items in the slots |

**Reported working:** Subnautica Map, More Chip Slots (latest version), Mades Inventory Stacking,
AdvancedInventory, Ramune's Customized Storage, VanillaExpanded, Cyclops Docking Mod (newer
version), Nitrox, SubmersedVR (see the [FAQ](#faq)).

## FAQ

**Only slots 1-5 work.**
Almost always MoreQuickSlots, or a copy of it left in `BepInEx\plugins`. If you never had it,
close the game, delete `BepInEx\cache`, and start again. Empty slots don't light up when you
press their key, so test with an item in the slot.

**I don't see any extra slots.**
Check that QuickSlots+ is in Options > Mods; if not, it didn't load: check the
[installation](#installation) and that Nautilus is 1.0.0-pre.46 or newer. If it is there, check
**Slot Count** and that **Quickbar Style** is Classic Bar. In vehicles the extra slots show only
when the vehicle has the modules for them.

**Where do I change the hotkeys?**
Subnautica: Options > Mod Input. Below Zero: Options > Mods > QuickSlots+. Since 3.0, Subnautica
keeps them in the Mod Input tab, so keys set before 3.0 have to be set again.

**How do I clear a hotkey?**
In the binding row, right-click the key (Subnautica), or bind it to a key you don't use.

**Can I have fewer than 5 slots?**
Yes, down to 0. Restart the game after lowering it below 5.

**Picked-up items no longer go to the quick slots.**
That's **Do Not Add New Items to Empty Slots**, on by default. Turn it off, or reserve slots for
the items you want in `allowItems.json`.

**I can't put out the fire in the lifepod at the start.**
Fixed long ago. Update to the latest version.

**Does it work in VR (SubmersedVR)?**
Yes. Keep to 10 slots or fewer: with more, the PDA's close button covers some of them while you
assign items. The PDA's assign wheel shows the labels mirrored, so turn the labels off there if
they bother you.

**Does it change my save?**
No. Your quick slot bindings are saved by the game, as always. You can remove the mod at any time;
items in slots 6-20 just go back to the inventory.

**Thunderstore / Vortex installed it in the wrong place.**
The DLL must end up in `BepInEx\plugins\QuickSlotsPlus\`, not in a `QMods` folder. See
[installation](#installation).

## Reporting a bug

Please include a log, or I can rarely tell what went wrong:

1. In Options > Mods > Nautilus, turn on **Enable debug logs**, and restart the game.
2. Make the bug happen, then quit.
3. Upload `<game folder>\BepInEx\LogOutput.log` to [pastebin.com](https://pastebin.com) or
   [gist.github.com](https://gist.github.com), and post the link on the
   [Bugs tab](https://www.nexusmods.com/subnautica/mods/984?tab=bugs) or in the
   [modding Discord](https://discord.gg/UpWuWwq), which is the fastest way to get help.

## Known issues

* Hotkeys can't use Ctrl or Alt as modifiers.
* With Nitrox, the equipped tool's icon has disappeared once or twice in testing. Let me know if you
  can make it happen.

## Translations

The options are translated into every language the game ships with. The files live in `Localization\`
next to the DLL, one JSON file per language, named exactly like the game's own language files
(`German.json`, `Spanish (Latin America).json`, ...). They use the game's own words for quick slots
and its buttons, so slots 6-20 read like slots 1-5 in the key bindings menu.

To fix or improve a translation, edit the matching file and keep every key; a language that is missing
a key falls back to English. Option labels switch as soon as you change the language in the options
menu. Tooltips switch the next time the options panel is opened.

![German and Japanese options](docs/languages/sn-german-options.jpg)

## Build from source

1. Install Visual Studio or use msbuild. Game assemblies are pulled automatically via NuGet (`Subnautica.GameLibs` / `Subnautica.BelowZero.GameLibs`).
1. The build installs into the Steam folder on C:. If the game is elsewhere, set the environment variable `QSP_SUBNAUTICA_DIR` (or `QSP_BELOWZERO_DIR`) to its folder, or pass `-p:GameDir=...`.
1. In VS select Build -> Build Solution (or `msbuild QuickSlotsPlus.csproj /p:Configuration=Subnautica` / `BelowZero`), it will copy the files into your BepInEx folder. The copy into the game folder is skipped while the game is running, because it keeps the DLL locked; close the game and build again.
1. Launch Subnautica.

Before a release, run `.\tools\Test-Release.ps1 -Build` and the in-game checklist in [TESTING.md](TESTING.md).
The unit tests alone: `dotnet test Tests\QuickSlotsPlus.Tests`.

## Changes

### Unreleased

- The PDA inventory shows a green pin on items that are pinned to a quick slot, and on those in a storage opened beside it.
- With the Item Wheel, equipping a different item by a hotkey or the wheel now shows the previous/next popup too, not only the previous/next keys. Putting an item away still shows nothing.
- Subnautica: at the start of a new game, the lifepod's fire extinguisher always goes on the bar and into your hand, even when every slot is pinned to other items.
- Fixed an error, and an item left off the bar, when picking something up after lowering the slot count in the same session: the bar from before the change still tried to place it.
- Slot keys 6-20 no longer draw a tool during cutscenes (doors, terminals, the incubator, being grabbed), the intro or the ending, where the game's own 1-5 already did nothing.

### 4.0.2

* Controller: the stick that aims the item wheel or the overlay no longer walks or swims the player while it is open, and in Below Zero letting go of the quick wheel with the stick still held no longer turns the camera or walks the player, so you no longer glide on after picking an item
* Controller, in the overlay's item picker: the sticks step left and right through the items in order, like the d-pad, and wrap from the last item to the first and back, instead of pointing at the wheel's sections
* Options: long option names (German, Russian...) wrap onto a second line instead of shrinking, and tooltips switch language without reopening the menu
* Unbound slot keys show blank instead of "None": in Below Zero's options, and in Subnautica's Mod Input for players who kept their settings from before 4.0. Below Zero's options also show mouse and controller buttons as the game's button icons

### 4.0.1

* Clearer item wheel option names: **Item Wheel (Quick)** is the wheel you hold to pick an item, and **Item Wheel** shows and changes every slot. Both have short tooltips, as does Popup Time
* The Wheel Selection option is gone: the quick wheel always equips when you let go, and the full wheel and the PDA's assign wheel always confirm with a button press
* The quick wheel never pauses the game; Pause Game in Item Wheel applies to the full wheel only, and leaves the PDA's own pause alone
* In an open wheel, Cycle previous / next (D-pad left / right by default) step through the slots in order; the stick still points at a slot
* Subnautica: the Mod Input tab shows the mouse glyph for the item wheel key instead of the word "middleButton", and slots 13-20 show blank instead of "None"

### 4.0.0 (The Wheel Update)

* **The Wheel Update:** a new, optional **Item Wheel** quickbar style, with keyboard, mouse and controller support. Off by default (see [The Wheel Update](#the-wheel-update))
* With the wheel on, bind an item from the PDA through the wheel: point at a slot and click to confirm, or press the slot's hotkey. A slot's hotkey with the wheel open on foot equips that slot
* **Pin items to slots** in the PDA inventory or the overlay (Reload: R, or X / square), instead of editing `allowItems.json`. Pinned slots show a green pin there, and in play an empty one shows its item faint and grey while you carry none
* The options are grouped: Quickbar Style first, then the item wheel's options, then the hotkey labels
* One size option for the item wheel's HUD: the previous / next popup's items scale with Equipped Item Size, so Popup Item Size is gone
* README: install steps, settings and their defaults, a FAQ and a list of mods known to conflict
* Below Zero: redrawing the quickbar (changing the slot count or labels, or rebinding a key) during a teleport with the Seatruck teleportation tool or while dying no longer turns the quick slot hotkeys back on mid-sequence
* Fixed picking up items and drawing labels breaking when `allowItems.json` or `customLabels.json` was empty or entirely commented out
* A malformed `allowItems.json` now shows its error once instead of on every pickup, and deleting the file while playing clears its reservations
* `allowItems.json` and `customLabels.json` are only re-read when they change, instead of on every pickup and redraw
* Error messages are translated
* Show labels while piloting Vehicles takes effect straight away, also while piloting
* Below Zero: the Slot 6-20 key binding rows and Label Color are translated, and the tooltip names the right folder (`QuickSlotsPlus_BZ`)
* Below Zero: slots 6-20 match the game's own wording in Chinese (Simplified), Hungarian, Norwegian, Serbian and Thai
* Below Zero: less work per frame for the slot 6-20 hotkeys
* The slot names tools receive when equipped match the game's own ("QuickSlot0" for slot 1), and the fix for slots 7-20 no longer depends on where the game's code reads them, so a game update can't silently break it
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
