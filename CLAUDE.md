# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Overview

QuickSlotsPlus is a BepInEx/Harmony C# mod for the games Subnautica and Subnautica: Below Zero. It expands the vanilla 5-slot quickbar to up to 20 slots, adds hotkey labels, controller icon support, and configurable item auto-binding. It depends on the Nautilus modding framework (formerly SMLHelper).

## Build

This is a legacy-style (non-SDK) MSBuild `.csproj`, built via Visual Studio or `msbuild`, not `dotnet build`. There are two build configurations selected via the `Configuration` property, each targeting a different game and defining a different preprocessor constant:

- `Subnautica` configuration → defines `SUBNAUTICA`, outputs to `build\Subnautica\`
- `BelowZero` configuration → defines `BELOWZERO`, outputs to `build\BelowZero\`

MSBuild is not on `PATH`. It is VS 2022 Community's, at
`C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe`; use that
path directly instead of `which`/`vswhere`. `-restore` restores and builds in one call:

```bash
MSBUILD="/c/Program Files/Microsoft Visual Studio/2022/Community/MSBuild/Current/Bin/MSBuild.exe"
"$MSBUILD" QuickSlotsPlus.csproj -restore -p:Configuration=Subnautica -nologo -v:m   # or BelowZero
```

Add `-p:PostBuildEvent=` to compile without copying anything into `release\` or the game folder,
e.g. to check that a scratch worktree builds.

Use `-p:` / `-t:` / `-v:` switches, never `/p:` / `/t:`, from Git Bash: MSYS rewrites a leading
`/` as a path, and MSBuild fails with `MSB1008: Only one project can be specified`. (PowerShell
accepts either.) Don't use `dotnet restore`/`dotnet build`: it can't build this project, and the
restore assets it leaves make the VS MSBuild fail with "doesn't list 'win' as a RuntimeIdentifier".
If that error appears, delete `obj\` and restore again with the VS MSBuild.

**Nautilus** (a local checkout at `..\Nautilus`, for testing fixes to it with QuickSlotsPlus) is built
with [tools/Build-Nautilus.ps1](tools/Build-Nautilus.ps1) `[-Game BelowZero] [-Install] [-Restore]`.
Nautilus uses C# 14, so it needs `dotnet build` (the .NET 10 SDK); VS MSBuild fails on it with `CS1617`.
`-Install` puts it into the game (stop the game first) and backs up the stock DLL as
`Nautilus.dll.stock`, which `-Restore` puts back. Restore it when done: players run stock Nautilus.

The user's own `!build` / `!build-bz` shortcuts are PowerShell functions in
`Documents\WindowsPowerShell\profile.ps1` (the app's `!` prompt runs PowerShell, not bash).

Each configuration pulls a different `GameLibs` package, but NuGet writes one set of restore assets
per project. The csproj therefore points `MSBuildProjectExtensionsPath` at `obj\<Configuration>\`,
set before the `Microsoft.Common.props` import because that is where the property is read. Without
it, building one game straight after restoring the other compiles against the wrong game's
`Assembly-CSharp` and fails in [LabelUtil.cs](Utility/LabelUtil.cs) with `CS0117` on
`GameInput.GetBindingName` / `GetInputName` / `GetKeyCodeAsInputName` / `uGUI.GetDisplayTextForBinding`.
Those errors mean a stale restore, not a missing API.

After a successful build, the `PostBuildEvent` in [QuickSlotsPlus.csproj](QuickSlotsPlus.csproj) automatically xcopies the built DLL into `release\<Configuration>\BepInEx\plugins\QuickSlotsPlus\` and into `$(GameDir)\BepInEx\plugins\QuickSlotsPlus\` (or `QuickSlotsPlus_BZ` for BelowZero). `$(GameDir)` defaults to the Steam install path; a game installed elsewhere is set in the environment variable `QSP_SUBNAUTICA_DIR` / `QSP_BELOWZERO_DIR`, which [tools/GamePaths.ps1](tools/GamePaths.ps1) reads too, so the scripts find it as well. The same event also copies the `Localization\` folder. The install copy is skipped when the game is running (the game memory-maps the DLL, and `xcopy` deletes the installed file before failing to replace it), so stop the game with `tools\Game.ps1 Stop` and rebuild to install.

No publicized assemblies or game install are needed to compile: game/BepInEx/Nautilus assemblies are pulled via NuGet (see `RestoreAdditionalProjectSources` in the csproj, pointing at nuget.org and nuget.bepinex.dev) rather than committed to the repo.

**Locating restored NuGet packages/DLLs (e.g. `Nautilus.dll`, game libs):** they land in the default NuGet global-packages folder, `C:\Users\lustick\.nuget\packages\` (`/c/Users/lustick/.nuget/packages/` in Git Bash) — do NOT search the whole drive (`find / -iname ...`) for them. Each package is a subfolder named after its (lowercased) package ID, e.g. `subnautica.nautilus\<version>\lib\net472\Nautilus.dll` or `subnauticazero.nautilus\<version>\lib\net472\Nautilus.dll`. Use `find "/c/Users/lustick/.nuget/packages/<package-name>" -iname "*.dll"` scoped to the specific package folder instead.

**Feature map** — [docs/FEATURES.md](docs/FEATURES.md) lists every feature with its files, expected
behaviour, status and tests. Update its row when a feature, test or file changes (Test-Release fails
if a self-test, unit test class or source file isn't on it), and use it for the Nexus description.

**Testing** — see [TESTING.md](TESTING.md), which is run for both games before every release:
- `.\tools\Test-Release.ps1 [-Build]` runs the unit and performance tests and the static release checks
  (version sync, localization completeness and consistency, code rules, release folder and zip contents).
  Exit code 1 means a check failed. `tools\Package-Release.ps1` runs it on each zip and deletes a zip
  that fails, so a failing check blocks deploy-nexus. Its code rules are worth knowing before you edit:
  no hard-coded player-facing English, no `LabelLanguageId`, no commented-out logging, no
  `ErrorMessage.AddDebug`, no logging or reflection in `InputHandler`, no `TEMPORARY` markers.
- `dotnet test Tests\QuickSlotsPlus.Tests` runs the xUnit project (net8.0). It compiles [Core/](Core/)
  directly, so it needs neither the game nor its assemblies. Put logic that can be tested without the
  game in `Core/`, which must not reference Unity or game types. Leave Harmony and Unity glue in
  `Patches/` and `Utility/`.
- `/p:SelfTest=true` adds the `qsp_selftest` console command ([SelfTest/](SelfTest/), `#if SELFTEST`).
  It runs in a loaded save and exercises every option, slot counts 0-20, labels, hotkeys 6-20 and the
  JSON files, with timing budgets. These builds go to `build\<Configuration>-SelfTest\` and are never
  copied into `release\`; Test-Release fails if a release DLL contains the self-test.
- What the self-test can't do (real key presses, vehicles, live language switching, Nitrox, a fresh
  `BepInEx\config`) is a manual checklist in TESTING.md. `tools\Reset-GameConfig.ps1` moves the
  config aside and restores it.

## Editing source files

- The `.cs` and `.csproj` files start with a UTF-8 BOM. Git stores every text file with LF, and the
  user's global `core.autocrlf=input` checks them out with LF too, so write LF: a CRLF line makes
  the file mixed and git warns about it. Edit them with the Edit tool, not
  `sed`/`perl` one-liners: past sessions repeatedly broke on `\r`, backslashes in
  `<Compile Include>` paths and quoting, then fell back to Edit anyway.
- The csproj is legacy-style, so a new `.cs` file compiles only once it has a
  `<Compile Include="Folder\File.cs" />` entry. Start new files with a BOM like their neighbours.
- For a script longer than a few lines, write it to a file in the scratchpad with the Write tool
  and run that, rather than a heredoc: long heredocs with quotes failed with "unexpected EOF".

## Debugging in game

- BepInEx log: `<GameDir>\BepInEx\LogOutput.log`. It can stop flushing mid-session; Unity's
  `%USERPROFILE%\AppData\LocalLow\Unknown Worlds\Subnautica\Player.log` (or `Subnautica Below Zero`)
  is always live and has full exception stack traces. `Player-prev.log` is the previous run.
- To read game, Nautilus or Nitrox code, decompile with `ilspycmd -t <Type> <dll>` (a dotnet global
  tool, already installed). Don't use PowerShell `Assembly.ReflectionOnlyLoadFrom`: it fails on
  the Unity dependencies. Nautilus's XML docs sit next to its DLL in the NuGet package
  (`lib\net472\Nautilus.xml`) and are quicker to grep for an API's signature.
- Start and close the games yourself with [tools/Game.ps1](tools/Game.ps1) (PowerShell tool); don't
  ask the user to. `Start` deletes `BepInEx\cache` first, so every run starts fresh, and returns once BepInEx has loaded its plugins (about 6 s) and prints the
  QuickSlotsPlus and error lines of that run; `-WaitFor <regex>` waits for a later log line too.
  `Stop` closes the game (killing it after 20 s) and returns once it has exited. Add
  `-Game BelowZero` for Below Zero.
- To test a change: `Game.ps1 Stop`, build (which installs the DLL), `Game.ps1 Start`. Unsaved
  progress is lost on `Stop`, which is fine for test saves. The script starts plain BepInEx, not
  Nitrox; Nitrox runs go through its own launcher, so ask the user for those.
- Save screenshots you take for the user (PR pictures, before and after, comparisons) in
  `screenshots\` at the repo root, which git ignores. `docs\` is only for pictures the README or
  Nexus page uses; an untracked file there blocks the release script.
- `tools\Run-SelfTest.ps1` closes the game if it is open and installs `build\<Game>-SelfTest\`'s DLL
  itself, so build the self-test with `-p:PostBuildEvent=` and run it; no Stop/Start around it. (A
  game left open used to make the next run wait 5 minutes for a save load and test the old DLL.)
  It closes the user's own game too, so ask first when the user may be playing. It also refuses to
  run unless Steam Input is disabled for the game, and in Below Zero the Controller Layout is PS5
  (the user's pad is a PS5 one; Automatic breaks with Steam Input disabled, reading the triggers as
  the right stick, which holds the wheels' pointer and fails the pointing tests).
- **Self-test builds load the newest save by themselves** when `BepInEx\QuickSlotsPlus-selftest-load`
  exists (`tools\Run-SelfTest.ps1` writes it), in both games and with the window in the background.
  With a normal build, use the [load-save skill](.claude/skills/load-save/SKILL.md): X, X, Down, X
  from a virtual pad (`python tools/Press-Pad.py --settle 3 X X down X`) with the game window in
  front. That works in Subnautica only; Below Zero's legacy input can't read the virtual pad, so ask
  the user there. Never click or keyboard-navigate the main
  menu: background clicks don't reach it, full-screen clicks on a save often don't load it, and
  Enter/Space don't press its buttons. Once in the world the keyboard works (Shift+Enter opens the
  dev console).
- Known noise, not ours: `Error loading [File Tree 2.0.2]` in Subnautica, and "Failed to load
  patcher [Tobey...]: An item with the same key" and one `MissingMethodException: bool
  uGUI.get_isLoading()` per load (another mod's coroutine) in Below Zero.
- `FieldAccessException` / `MethodAccessException` from QuickSlotsPlus in game means the csproj lost
  `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`, which lets Mono allow the private members the
  publicized GameLibs expose. Test-Release checks it.

## Architecture

**Dual-game support via preprocessor constants.** Nearly every file has `#if SUBNAUTICA` / `#else` (BelowZero) branches, because the two games' `GameInput`/keybinding APIs differ:
- Subnautica registers extra quickbar slots as new bindable `GameInput.Button` enum entries at runtime via Nautilus's `EnumHandler`/`GameInputHandler` (see the `Slot6`...`Slot20` fields in [QuickSlotsPlus.cs](QuickSlotsPlus.cs)).
- Below Zero instead exposes each extra slot as its own `[Keybind]` config option (`HotKey6`...`HotKey20` in [StandardConfig.cs](StandardConfig.cs)), read through [HotKeys.cs](Utility/HotKeys.cs), which looks the fields up once because `InputHandler` reads them every frame.

**Harmony patches ([Patches/](Patches/)) are the core mechanism** — the mod has no game loop of its own beyond a mostly-dead `Update()` in Subnautica; all behavior is Harmony prefixes/postfixes/transpilers applied at `Awake()`:
- [Inventory_Awake_Patch.cs](Patches/Inventory_Awake_Patch.cs) — postfix on `Inventory.Awake`; replaces `Inventory.main.quickSlots` with a `QuickSlots` instance sized to the configured `slotCount` instead of the vanilla hardcoded 5.
- [QuickSlots_SlotNames_Patch.cs](Patches/QuickSlots_SlotNames_Patch.cs) — one transpiler on `QuickSlots.Update`/`SelectInternal`/`DeselectInternal` that points every read of the game's `private static readonly string[6] slotNames` (the slot names its equip events carry) at its own 20-long `SlotNames`, matched by the field itself. Replacing the game's array by reflection doesn't hold, because Mono treats a static readonly field as a constant once its class is initialised; that is what MoreQuickSlots' old bug, slot names that seemed to reset at random, came from. The `SlotNamesPatched` self-test fails if a game update moves those reads.
- [QuickSlots_BindToEmpty_Patch.cs](Patches/QuickSlots_BindToEmpty_Patch.cs) — prefix (fully replaces, returns `false`) on `QuickSlots.BindToEmpty`; implements the `disableBindToEmpty` option and the `allowItems.json`-driven reserved-slot/auto-equip logic. The slot choice itself is `SlotPicker` in [Core/AllowItems.cs](Core/AllowItems.cs); `ItemHelper` in the patch file holds the cached file.
- [uGUI_QuickSlots_Init_Patch.cs](Patches/uGUI_QuickSlots_Init_Patch.cs) — postfix on `uGUI_QuickSlots.Init`; triggers `LabelUtil.DrawLabels` to (re)draw hotkey label text over the slot icons.
- [GameInput_Patch.cs](Patches/GameInput_Patch.cs) — postfix on `GameInput.TryBind`; redraws quickslots whenever the user rebinds a key, so labels stay in sync.
- [GameInputSystem_Initialize_Patch.cs](Patches/GameInputSystem_Initialize_Patch.cs) — Subnautica only; transpiler on `GameInputSystem.Initialize` that adds Nitrox's buttons (values 1000+) to the list it builds actions from, because Nitrox otherwise hangs on the epilepsy warning screen with Nautilus pre.45+.

**Redraw flow.** Any time slot count, labels, or bindings change (options menu `OnChange` callbacks in [StandardConfig.cs](StandardConfig.cs), or a keybind change), `QuickSlotsPlus.RedrawQuickSlots()` in [QuickSlotsPlus.cs](QuickSlotsPlus.cs) runs: it saves the current `binding` array, deselects the active slot, re-invokes `Inventory_Awake_Patch.Postfix` to rebuild the `QuickSlots` object and labels, then restores as much of the old binding array as fits the new slot count.

**Config** ([StandardConfig.cs](StandardConfig.cs)) is a Nautilus `ConfigFile` rendered as an in-game options menu (`[Menu("QuickSlots+")]`), registered once as `QuickSlotsPlus.Options`. Most options carry `[OnChange(nameof(RedrawQuickSlots))]` so the UI updates live without a restart.

**User-facing JSON files** (read from the mod's own plugin folder at runtime, not shipped/committed — see [README.md](README.md) for schema):
- `allowItems.json` — TechType → reserved slot number, parsed by `AllowItems.Parse` in [Core/AllowItems.cs](Core/AllowItems.cs) after stripping `//` and `/* */` comments, and held by `ItemHelper` in [QuickSlots_BindToEmpty_Patch.cs](Patches/QuickSlots_BindToEmpty_Patch.cs).
- `customLabels.json` — KeyCode/binding name → custom label string override, held by [LabelUtil.cs](Utility/LabelUtil.cs) (`CustomLabels`). `LabelText.DefaultLabels` in [Core/LabelText.cs](Core/LabelText.cs) provides built-in symbol labels (e.g. `Alpha1` → `'1'`) that custom labels can override.
- Both are a `CachedJsonFile<T>` ([Core/CachedJsonFile.cs](Core/CachedJsonFile.cs)), re-read only when the file's timestamp or size changes. A missing, empty or all-comment file gives an empty table, never null. A malformed one gives an empty table and reports the error (`ErrorMessage`/`BasicText`, translated through [Translations.cs](Utility/Translations.cs)) once per version of the file.

**Localization**: one JSON file per game language (39, named exactly like the game's `LanguageFiles`), kept in `release\<Configuration>\BepInEx\plugins\QuickSlotsPlus*\Localization\` and loaded by `QuickSlotsPlus.RegisterLocalization()` in `Awake()`. It resolves the folder from its own assembly and calls `LanguageHandler.RegisterLocalization` per file, because Nautilus's `RegisterLocalizationFolder()` resolved the game's `Managed` folder instead and silently registered nothing. In [StandardConfig.cs](StandardConfig.cs), option labels use `Label = "<id>"`, **not** `LabelLanguageId`: the game's `TranslationLiveUpdate` re-translates each row's stored key on a language change, and `LabelLanguageId` stores already-translated text, which leaves the Mods tab stuck in the old language. Tooltips use `TooltipLanguageId` (no live update; they refresh when the panel is reopened). Text shown outside the options menu (error messages) goes through [Translations.cs](Utility/Translations.cs), which falls back to English. The `OptionSlot6`-`OptionSlot20` keys are what the game's own key bindings menu shows for the extra slots, so keep their wording consistent with each language's vanilla `OptionSlot1`-`OptionSlot5`. Every file must carry the same key set.

**Versioning**: the plugin version lives in `versionString` in [QuickSlotsPlus.cs](QuickSlotsPlus.cs) and must be kept in sync with `release/manifest.json`'s `version_number` when cutting a release.
