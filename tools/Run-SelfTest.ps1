<#
.SYNOPSIS
    Starts the game with the installed self-test build, loads the newest save and reports the
    in-game self-test, which a self-test build starts by itself a second after the save has loaded.

.DESCRIPTION
    Closes the game if it is open (a running game can't take a new DLL or load the save again),
    installs build\<Game>-SelfTest\QuickSlotsPlus.dll if the game has another one, then
    runs tools\Game.ps1 Start with a flag file that has the self-test build load the newest save from
    the main menu by itself, and waits for the load with tools\Wait-World.ps1. Then it waits for the "QuickSlots+ self-test:" summary line in Player.log and
    prints it with every [FAIL] / [SKIP] line and the slowest tests. Exit code 0 when nothing failed.

    The self-test build presses the newest save's button itself (SelfTestCommands.SaveLoader), in
    both games and with the window in the background. A virtual pad worked only in Subnautica: Below
    Zero's legacy input can't read it. If the world hasn't loaded within 120 s, it asks you to load
    the save by hand and waits 180 s more.

    -Tour: afterwards the self-test build shows the HUD popup in every position, with keyboard and
    then controller prompts, and all three wheels at 4 to 20 slots, and saves a screenshot of each to
    docs\item-wheel\tour\. It spawns tools only until the inventory holds 20 bindable items.

    -Only <names>: run just these tests, comma separated. Each name is a test's method name or
    the start of one (or of its description): -Only WheelVehicles runs the vehicle test,
    -Only "WheelPadRelease,WheelOverlayPicker" those two, -Only Wheel every item wheel test. The
    log lists every test's name at the start of a run. Use it while working on something; the full
    run (no -Only) and -Tour are release checks (TESTING.md).

    -NewGame (Subnautica): starts a new Survival game instead of loading a save, lets its opening cutscene
    play (a few minutes; nobody needs to watch), and runs the intro test in the lifepod (IntroExtinguisher)
    unless -Only names others. Nothing is saved: the game can't save during the intro.

    A test with a second half ends its run with a "RELOAD:" line (WheelReload: it quits to the menu and
    the newest save loads again) or "RESTART:" (SaveReload: it closes the game, and this script starts it
    again); the script then waits for the next summary too, and the run passes only if both did.

    The game is closed when the run ends, passed or failed, so nothing is left running. -KeepOpen
    leaves it open, in the world, to look at what a test left behind.

.EXAMPLE
    .\tools\Run-SelfTest.ps1
    .\tools\Run-SelfTest.ps1 -Tour
    .\tools\Run-SelfTest.ps1 -Only WheelVehicles
    .\tools\Run-SelfTest.ps1 -Only "WheelPadRelease,WheelOverlayPicker"
    .\tools\Run-SelfTest.ps1 -Game BelowZero
    .\tools\Run-SelfTest.ps1 -Only VehicleModules -KeepOpen
#>
param(
    [ValidateSet('Subnautica', 'BelowZero')]
    [string]$Game = 'Subnautica',
    [int]$TimeoutSeconds = 300,
    [switch]$Tour,
    [string]$Only,
    [switch]$KeepOpen,
    [switch]$NewGame
)
if ($NewGame) {
    if ($Game -ne 'Subnautica') { Write-Error '-NewGame is for Subnautica, whose intro has the fire extinguisher.'; exit 1 }
    if (-not $Only) { $Only = 'IntroExtinguisher' }
    # The cutscene plays out in full before the test can start.
    $TimeoutSeconds = [Math]::Max($TimeoutSeconds, 600)
}

$tools = $PSScriptRoot
. "$tools\GamePaths.ps1"
$info = Get-Game $Game
$log = $info.PlayerLog

$gameDir = $info.Dir

# Controller setup, checked before anything starts. Through Steam Input the game gets an emulated
# XInput pad (the PS5 layout doesn't work, and its sticks can drive the wheels' pointer under the
# tests), so Steam Input must be disabled for the game (Steam > the game > Properties > Controller >
# Disable Steam Input), and Below Zero's own Controller Layout set to PS5: Automatic breaks with
# Steam Input disabled.
$problems = @()
$steamConfig = Get-ChildItem (Join-Path ${env:ProgramFiles(x86)} 'Steam\userdata\*\config\localconfig.vdf') -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($steamConfig) {
    $vdf = [System.IO.File]::ReadAllText($steamConfig.FullName)
    # The app's id heads several blocks in the file; the setting sits in one of them.
    $steamInput = $null
    foreach ($app in [regex]::Matches($vdf, '"' + $info.AppId + '"\s*\{')) {
        $depth = 0; $end = $app.Index + $app.Length - 1
        for ($i = $end; $i -lt $vdf.Length; $i++) {
            if ($vdf[$i] -eq '{') { $depth++ } elseif ($vdf[$i] -eq '}') { $depth--; if ($depth -eq 0) { $end = $i; break } }
        }
        $setting = [regex]::Match($vdf.Substring($app.Index, $end - $app.Index), '"UseSteamControllerConfig"\s*"(\d+)"')
        if ($setting.Success) { $steamInput = $setting.Groups[1].Value; break }
    }
    if ($steamInput -ne '0') {
        $now = if ($steamInput) { "UseSteamControllerConfig $steamInput" } else { "Steam's default" }
        $steamName = if ($Game -eq 'BelowZero') { 'Subnautica: Below Zero' } else { 'Subnautica' }
        $problems += "Steam Input is not disabled for $steamName ($now). In Steam: $steamName > Properties > Controller > Disable Steam Input."
    }
}
if ($Game -eq 'BelowZero') {
    $options = Join-Path $gameDir 'SNAppData\SavedGames\options\options.bin'
    if (Test-Path $options) {
        $text = [System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($options))
        $layout = [regex]::Match($text, 'Input/ControllerLayout\x12.(\w+)')
        # With Steam Input disabled, Automatic takes the PS5 pad for an Xbox one and reads its
        # triggers as the right stick (it rests at (-0.7, 0.7)), which holds the wheels' pointer.
        if ($layout.Success -and $layout.Groups[1].Value -notin 'PS4', 'PS5') {
            $problems += "Below Zero's Controller Layout is $($layout.Groups[1].Value). With Steam Input disabled it needs the PS5 layout (Options > Controller > Controller Layout)."
        }
    }
}
if ($problems) {
    $problems | ForEach-Object { Write-Host $_ }
    Write-Error 'Fix the controller setup above before running the self-test.'
    exit 1
}

# A game still open from an earlier run can't take a new DLL (the build skips installing while it
# runs) and won't load the save again, so the run would wait 5 minutes for a load that never comes
# and then test the old code. Close it first; unsaved progress is lost, which is fine for test saves.
if (Get-Process -Name $info.Exe -ErrorAction SilentlyContinue) {
    Write-Host "$Game is open: closing it, so the run starts fresh with the newest self-test build."
    & "$tools\Game.ps1" Stop -Game $Game | Out-Null
}
# Install the newest self-test build, which the build skipped if the game was open.
$built = Join-Path (Split-Path $tools) "build\$Game-SelfTest\QuickSlotsPlus.dll"
$installed = Join-Path $info.PluginDir 'QuickSlotsPlus.dll'
if (-not (Test-Path $built)) {
    Write-Error "No self-test build at $built. Build it first: MSBuild QuickSlotsPlus.csproj -p:Configuration=$Game -p:SelfTest=true"
    exit 1
}
if (-not (Test-Path $installed) -or (Get-FileHash $built).Hash -ne (Get-FileHash $installed).Hash) {
    Copy-Item $built $installed -Force
    Write-Host "Installed the self-test build from $((Get-Item $built).LastWriteTime)."
}

$tourFolder = Join-Path (Split-Path $tools) 'docs\item-wheel\tour'
$tourFile = Join-Path $gameDir 'BepInEx\QuickSlotsPlus-tour'
if ($Tour) { Set-Content -Path $tourFile -Value $tourFolder }
elseif (Test-Path $tourFile) { Remove-Item $tourFile }
# A run that never reached the world leaves its -Only file behind: without -Only, remove it, or the
# full run silently runs only those tests.
$onlyFile = Join-Path $gameDir 'BepInEx\QuickSlotsPlus-selftest-only'
if ($Only) { Set-Content -Path $onlyFile -Value $Only }
elseif (Test-Path $onlyFile) { Remove-Item $onlyFile }

# HeroShot's lined-up views live in the repo; the game reads and writes its own copy.
$heroViews = Join-Path $tools 'hero-views.txt'
$gameViews = Join-Path $gameDir 'BepInEx\QuickSlotsPlus-hero-views.txt'
if (Test-Path $heroViews) { Copy-Item $heroViews $gameViews -Force }
# The self-test build loads the newest save at the main menu while this file exists.
$startFlag = if ($NewGame) { 'QuickSlotsPlus-selftest-newgame' } else { 'QuickSlotsPlus-selftest-load' }
Set-Content -Path (Join-Path $gameDir "BepInEx\$startFlag") -Value ''
& "$tools\Game.ps1" Start -Game $Game | Select-Object -Last 1

# Every way out from here closes the game, unless -KeepOpen.
function Exit-Run([int]$code) {
    if (-not $KeepOpen) {
        & "$tools\Game.ps1" Stop -Game $Game | Out-Null
        Write-Host "$Game closed (-KeepOpen leaves it open)."
    }
    exit $code
}
$start = if (Test-Path $log) { (Get-Item $log).Length } else { 0 }
& "$tools\Wait-World.ps1" -Game $Game -TimeoutSeconds 120
if ($LASTEXITCODE -ne 0) {
    Write-Host 'The save did not load by itself. Load the newest save now (X, X, Down, X on your controller).'
    & "$tools\Wait-World.ps1" -Game $Game -TimeoutSeconds 180
    if ($LASTEXITCODE -ne 0) { Exit-Run 1 }
}

function Read-NewLog { Read-LogText $log $start }

# Waits for the next "self-test:" summary after $from in the log; returns the log text from $from.
function Wait-Summary([long]$from) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $part = ''
    while ((Get-Date) -lt $deadline) {
        $part = Read-LogText $log $from
        if ($part -match 'QuickSlots\+ self-test: \d+ passed') { break }
        Start-Sleep -Milliseconds 500
    }
    return $part
}
$text = Wait-Summary $start
$allText = $text
# A test that needs a second half after quitting (WheelReload: to the menu, the newest save loads again;
# SaveReload: the game closes, "RESTART:", and is started here again) ends its run with that line.
while ($text -match '\[SelfTest\] (RESTART|RELOAD):') {
    if ($text -match '\[SelfTest\] RESTART:') {
        Write-Host 'The test closed the game for its second half: starting it again.'
        & "$tools\Game.ps1" Stop -Game $Game | Out-Null
        & "$tools\Game.ps1" Start -Game $Game | Select-Object -Last 1
        $next = 0 # the new game process writes a new Player.log
        & "$tools\Wait-World.ps1" -Game $Game -TimeoutSeconds 180
        if ($LASTEXITCODE -ne 0) { Exit-Run 1 }
    }
    else {
        $next = (Get-Item $log).Length
    }
    $text = Wait-Summary $next
    $allText += "`n" + $text
}
$lines = $allText -split "`r?`n"
$summaries = @($lines | Where-Object { $_ -match 'QuickSlots\+ self-test: \d+ passed' })
$summary = $summaries | Select-Object -Last 1
if (-not $summary) {
    Write-Error "No self-test summary within $TimeoutSeconds s of the load. Is the self-test build installed?"
    Exit-Run 1
}
$lines | Where-Object { $_ -match 'Self-test: world loaded' } | Select-Object -Last 1
$lines | Where-Object { $_ -match '\[(FAIL|SKIP)\]' }

# The slowest tests, from the "--- name" / "took N s" pairs.
$tests = @()
$name = $null
foreach ($line in $lines) {
    if ($line -match '\[SelfTest\] --- (.+)$') { $name = $Matches[1] }
    elseif ($name -and $line -match '\[SelfTest\]\s+took ([\d.]+) s') { $tests += [pscustomobject]@{ Seconds = [double]$Matches[1]; Test = $name }; $name = $null }
}
$tests | Sort-Object Seconds -Descending | Select-Object -First 6 | Format-Table -AutoSize | Out-String | Write-Host
$summary
$summaries | Select-Object -SkipLast 1
$ok = -not ($summaries | Where-Object { $_ -notmatch ' 0 failed' })

if ($Tour) {
    # The game saves the screenshots itself (ScreenCapture), so the window need not stay in front.
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $deadline) {
        $text = Read-NewLog
        if ($text -match 'TOUR done') { break }
        Start-Sleep -Milliseconds 500
    }
    ([regex]::Matches($text, 'TOUR shot (.+?)\r?\n') | ForEach-Object { "shot " + $_.Groups[1].Value })
}
# The Languages and Resolutions tests' screenshots, kept in the repo to share.
if (Test-Path $gameViews) { Copy-Item $gameViews $heroViews -Force }
$shots = Join-Path $gameDir 'BepInEx\QuickSlotsPlus-shots'
# Saved as 1920-wide JPEGs: the game's 4K PNGs are several MB each.
# ReadmeShots' candidates go to docs\screenshots\candidates (not committed): copy the ones to use up a folder.
if (Test-Path $shots) {
    Add-Type -AssemblyName System.Drawing
    $jpeg = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
    $quality = New-Object System.Drawing.Imaging.EncoderParameters 1
    $quality.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), 88L
    Get-ChildItem $shots -Filter *.png | ForEach-Object {
        # res-*.png from Resolutions, readme-*.png from ReadmeShots, the rest from Languages.
        $folder = if ($_.Name -like 'res-*') { 'resolutions' } elseif ($_.Name -like 'readme-*') { 'screenshots\candidates' } else { 'languages' }
        $name = ($_.Name -replace '^(res|readme)-', '') -replace '\.png$', '.jpg'
        $keep = Join-Path (Split-Path $tools) "docs\$folder"
        New-Item -ItemType Directory -Force $keep | Out-Null
        $image = [System.Drawing.Image]::FromFile($_.FullName)
        $width = [Math]::Min(1920, $image.Width)
        $height = [int]($image.Height * $width / $image.Width)
        $small = New-Object System.Drawing.Bitmap $width, $height
        $graphics = [System.Drawing.Graphics]::FromImage($small)
        $graphics.InterpolationMode = 'HighQualityBicubic'
        $graphics.DrawImage($image, 0, 0, $width, $height)
        $small.Save((Join-Path $keep $name), $jpeg, $quality)
        $graphics.Dispose(); $small.Dispose(); $image.Dispose()
        Remove-Item $_.FullName
        "shot docs\$folder\$name"
    }
}
if ($ok) { Exit-Run 0 } else { Exit-Run 1 }
