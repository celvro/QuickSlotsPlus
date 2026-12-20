<#
.SYNOPSIS
    Waits until the game has finished loading a save, then returns.

.DESCRIPTION
    Watches Unity's Player.log for the "Loading stage durations:" line the game writes when the world
    is up, so a test can go on as soon as the save is loaded instead of sleeping a fixed time.
    Only lines written after this script starts count, so run it right after the load is started
    (after the X, X, Down, X presses).

.EXAMPLE
    .\tools\Wait-World.ps1
    .\tools\Wait-World.ps1 -Game BelowZero -TimeoutSeconds 180
#>
param(
    [ValidateSet('Subnautica', 'BelowZero')]
    [string]$Game = 'Subnautica',
    [int]$TimeoutSeconds = 120
)

$folder = if ($Game -eq 'BelowZero') { 'Subnautica Below Zero' } else { 'Subnautica' }
$log = Join-Path $env:USERPROFILE "AppData\LocalLow\Unknown Worlds\$folder\Player.log"
$marker = 'Loading stage durations:'

$start = if (Test-Path $log) { (Get-Item $log).Length } else { 0 }
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$began = Get-Date
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 500
    if (-not (Test-Path $log)) { continue }
    $length = (Get-Item $log).Length
    if ($length -lt $start) { $start = 0 } # a new run replaced the log
    if ($length -eq $start) { continue }
    $stream = [System.IO.File]::Open($log, 'Open', 'Read', 'ReadWrite')
    try {
        $stream.Seek($start, 'Begin') | Out-Null
        $text = (New-Object System.IO.StreamReader($stream)).ReadToEnd()
    } finally {
        $stream.Dispose()
    }
    if ($text.Contains($marker)) {
        # The HUD fades in just after the line; give it a moment.
        Start-Sleep -Seconds 2
        "World loaded after {0:0} s." -f ((Get-Date) - $began).TotalSeconds
        exit 0
    }
}
# A warning, not Write-Error: callers running with ErrorActionPreference Stop (Test-Release) would end
# there instead of reading the exit code and falling back to a load by hand.
Write-Warning "No '$marker' in $log within $TimeoutSeconds s: the save didn't load (was the game window in front?)."
exit 1
