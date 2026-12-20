---
name: readme-shots
description: Take, pick and publish the in-game screenshots for QuickSlotsPlus's README and Nexus page (the main item wheel picture, the overlay, custom labels, the HUD popup), and clean up the ones that won't be used. Use when asked for new README, Nexus or mod page screenshots, or to redo the main picture.
---

# README and Nexus screenshots

Pictures go on GitHub and Nexus at **1920 wide, JPEG, quality 85-88** (a few hundred KB each). Never
commit the game's 4K PNGs: `Run-SelfTest.ps1` converts every shot to a 1920-wide JPEG as it moves
it out of the game folder.

## 1. Capture (Subnautica)

Build and install the self-test DLL, then run the two capture tests. Both teleport, make the
player invincible, write their own `customLabels.json` and put everything back afterwards.

```powershell
.\tools\Game.ps1 Stop
& "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe" QuickSlotsPlus.csproj -p:Configuration=Subnautica -p:SelfTest=true -nologo -v:q
.\tools\Run-SelfTest.ps1 -Only "HeroShot,ReadmeShots" -TimeoutSeconds 400
```

Run it in the background (it takes several minutes). The self-test build loads the newest save
itself. Neither test is in the full run: they are only run by name.

Everything lands in `docs\screenshots\candidates\` (git-ignored):

- `sn-hero-blur-grassy.jpg` (left half: red grass, blur backdrop, 壱-伍) and
  `sn-hero-dark-skeleton.jpg` (right half: the Lost River skull, dark backdrop, the game's key
  glyphs 1-5). Ten tools, turned half a slot so five sit each side, the knife equipped and pointed
  at, keyboard prompts (left click Select, middle click Close). The views come from
  `tools\hero-views.txt` (position and camera direction). A half with no line there teleports to
  its biome and waits: the log says `HERO: line up ...`. Ask the user to line it up (they can swim
  and look about; tell them not to leave the overlay open), then create
  `<GameDir>\BepInEx\QuickSlotsPlus-hero-go`. The view is saved, so later runs need no one.

  The test puts the equipped item's HUD icon at **bottom centre**, under the wheel, whatever the
  player's own HUD Position is, and puts it back afterwards. It also takes each half at every
  angle in `HeroTilts` (degrees further down than the saved view, the same in both halves so the
  horizons still meet at the join), and the grass half at every time of day in `HeroTimes`
  (`SelfTestRunner.Shots.cs`). Those shots are named `sn-hero-<half>-t<time>-a<degrees>.jpg`; the
  plain names are the first time and angle.

  What the 2026-12-20 retakes showed:
  - **Time of day** changes the grass a lot. Morning (0.25-0.3 of the day; sunrise 0.125, noon
    0.5) gives the deepest, most saturated red. Noon is bluer and washed out, evening (0.75) green.
    The Lost River, 740 m down, looks the same at any time.
  - **More red:** tilt the camera down rather than moving the player lower. About 12 degrees
    below the saved views puts the red a little past halfway up the left half.
  - The time is set on `DayNightCycle` directly and its clock stopped: the `daynight` console
    command prints a message across the screen.
  - Check every candidate for the game's "Press F8 to report bugs" hint, breathing bubbles, empty
    hands (the knife not drawn yet) and the pointer on the wrong slot. Any of them rules a shot out.
- `sn-{classic-custom-labels,item-wheel,overlay,hud-popup}-{here,blood-kelp,lost-river}-N.jpg`
  from ReadmeShots (kanji labels 壱-拾).

## 2. Pick (look at them)

Read the candidates and choose:

- **Main picture** (`docs\screenshots\sn-item-wheel.jpg`, top of the README and the Nexus page):
  the two halves, joined down the middle:

  ```powershell
  .\tools\Compose-Hero.ps1
  ```

  To join two of the angle or time shots, name them:
  `.\tools\Compose-Hero.ps1 -Left sn-hero-blur-grassy-t30-a12.jpg -Right sn-hero-dark-skeleton-t30-a12.jpg`
  (same angle both sides). A contact sheet of the candidates is quicker to compare than opening
  each one.

  Check that the wheel's two halves meet with no step, and that the labels read 1-5 and 壱-伍
  downwards.
- `sn-overlay.jpg`, `sn-custom-labels.jpg` and `sn-hud-popup.jpg`: copy the best candidate up a
  folder under that name.

Show **English first**: the main picture and the overlay lead. Japanese and German (custom labels,
`docs\languages\`) come further down, in Custom Labels and Translations.

## 3. Clean up

- Delete `docs\screenshots\candidates\` once the pictures are chosen.
- `git status docs` should show only the files the README uses
  (`grep -o "docs/[^)]*" README.md nexus-description.bbcode`); delete any other picture in
  `docs\screenshots\` that nothing references.
- The `docs\languages\` and `docs\resolutions\` JPEGs come from the Languages and Resolutions
  tests and stay.

## 4. Publish

The README picks them up on push. `nexus-description.bbcode` has no pictures: the Nexus page
shows its image gallery, which is uploaded by hand. Tell the user which files to upload (the
same 1920-wide JPEGs, main picture first) and which old gallery images they replace. Confirm
before pushing or uploading.
