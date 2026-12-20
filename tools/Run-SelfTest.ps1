<#
.SYNOPSIS
    Starts the game with the installed self-test build, loads the newest save and reports the
    in-game self-test, which a self-test build starts by itself a second after the save has loaded.

.DESCRIPTION
    Runs tools\Game.ps1 Start, brings the game to the front, parks the mouse at the top of the screen,
    presses X, X, Down, X on a virtual pad (tools\Press-Pad.py) and waits for the load with
    tools\Wait-World.ps1. Then it waits for the "QuickSlots+ self-test:" summary line in Player.log and
    prints it with every [FAIL] / [SKIP] line and the slowest tests. Exit code 0 when nothing failed.

    It loads the save with the virtual pad. If the world hasn't loaded 90 s after the presses, it asks
    you to load the save by hand and waits 180 s more. Below Zero's menu ignored the virtual pad again on
    2026-12-20 (a real controller works), so expect to be asked there.

    -Tour: afterwards the self-test build shows the HUD popup in every position, with keyboard and
    then controller prompts, and all three wheels at 4 to 20 slots, and saves a screenshot of each to
    docs\item-wheel\tour\. It spawns tools only until the inventory holds 20 bindable items.

    -Only <names>: run just these tests, comma separated. Each name is a test's method name or
    the start of one (or of its description): -Only WheelVehicles runs the vehicle test,
    -Only "WheelPadRelease,WheelOverlayPicker" those two, -Only Wheel every item wheel test. The
    log lists every test's name at the start of a run. Use it while working on something; the full
    run (no -Only) and -Tour are release checks (TESTING.md).

.EXAMPLE
    .\tools\Run-SelfTest.ps1
    .\tools\Run-SelfTest.ps1 -Tour
    .\tools\Run-SelfTest.ps1 -Only WheelVehicles
    .\tools\Run-SelfTest.ps1 -Only "WheelPadRelease,WheelOverlayPicker"
    .\tools\Run-SelfTest.ps1 -Game BelowZero
#>
param(
    [ValidateSet('Subnautica', 'BelowZero')]
    [string]$Game = 'Subnautica',
    [int]$TimeoutSeconds = 60,
    [switch]$Tour,
    [string]$Only
)

$tools = $PSScriptRoot
$folder = if ($Game -eq 'BelowZero') { 'Subnautica Below Zero' } else { 'Subnautica' }
$log = Join-Path $env:USERPROFILE "AppData\LocalLow\Unknown Worlds\$folder\Player.log"
$process = if ($Game -eq 'BelowZero') { 'SubnauticaZero' } else { 'Subnautica' }

$gameDir = if ($Game -eq 'BelowZero') { 'C:\Program Files (x86)\Steam\steamapps\common\SubnauticaZero' } else { 'C:\Program Files (x86)\Steam\steamapps\common\Subnautica' }
$tourFolder = Join-Path (Split-Path $tools) 'docs\item-wheel\tour'
if ($Tour) { Set-Content -Path (Join-Path $gameDir 'BepInEx\QuickSlotsPlus-tour') -Value $tourFolder }
if ($Only) { Set-Content -Path (Join-Path $gameDir 'BepInEx\QuickSlotsPlus-selftest-only') -Value $Only }

# HeroShot's lined-up views live in the repo; the game reads and writes its own copy.
$heroViews = Join-Path $tools 'hero-views.txt'
$gameViews = Join-Path $gameDir 'BepInEx\QuickSlotsPlus-hero-views.txt'
if (Test-Path $heroViews) { Copy-Item $heroViews $gameViews -Force }
& "$tools\Game.ps1" Start -Game $Game | Select-Object -Last 1
Start-Sleep -Seconds 5

# The game ignores pad input while it is in the background.
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class QspWindow {
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
}
'@
$window = (Get-Process $process -ErrorAction SilentlyContinue | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1).MainWindowHandle
if ($window) {
    [QspWindow]::ShowWindow($window, 9) | Out-Null
    [QspWindow]::SetForegroundWindow($window) | Out-Null
}
# A cursor resting on a menu button would take the highlight from the pad.
Add-Type -AssemblyName System.Windows.Forms
$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
[System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point(($screen.X + $screen.Width / 2), ($screen.Y + 5))

$start = if (Test-Path $log) { (Get-Item $log).Length } else { 0 }
python "$tools\Press-Pad.py" --settle 3 X X down X | Out-Null
& "$tools\Wait-World.ps1" -Game $Game -TimeoutSeconds 90
if ($LASTEXITCODE -ne 0) {
    Write-Host 'The save did not load from the virtual pad. Load the newest save now (X, X, Down, X on your controller).'
    & "$tools\Wait-World.ps1" -Game $Game -TimeoutSeconds 180
    if ($LASTEXITCODE -ne 0) { exit 1 }
}

function Read-NewLog {
    $stream = [System.IO.File]::Open($log, 'Open', 'Read', 'ReadWrite')
    try {
        $stream.Seek($start, 'Begin') | Out-Null
        (New-Object System.IO.StreamReader($stream)).ReadToEnd()
    } finally {
        $stream.Dispose()
    }
}

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$text = ''
while ((Get-Date) -lt $deadline) {
    $text = Read-NewLog
    if ($text -match 'QuickSlots\+ self-test: \d+ passed') { break }
    Start-Sleep -Milliseconds 500
}
$lines = $text -split "`r?`n"
$summary = $lines | Where-Object { $_ -match 'QuickSlots\+ self-test: \d+ passed' } | Select-Object -Last 1
if (-not $summary) {
    Write-Error "No self-test summary within $TimeoutSeconds s of the load. Is the self-test build installed?"
    exit 1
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
$ok = $summary -match ' 0 failed'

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
if ($ok) { exit 0 } else { exit 1 }
