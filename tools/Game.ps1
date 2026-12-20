<#
.SYNOPSIS
    Start, stop or check Subnautica / Below Zero for testing QuickSlotsPlus.

.DESCRIPTION
    Start   launches the game (directly from its exe, or through Steam when Steam is not running),
            then waits until BepInEx has finished loading plugins and prints the QuickSlotsPlus
            load lines and any errors. With -WaitFor it also waits for a regex in the logs.
    Stop    asks the game to close, and kills it if it has not exited after -GraceSec seconds,
            then waits until the process is gone, so a build can install the DLL.
    Restart Stop then Start.
    Status  prints whether the game is running and the QuickSlotsPlus / error lines of this run.

    Keep this file ASCII-only: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.

.EXAMPLE
    .\tools\Game.ps1 Start
    .\tools\Game.ps1 Restart -Game BelowZero
    .\tools\Game.ps1 Start -WaitFor 'QuickSlots\+.*registered'
    .\tools\Game.ps1 Stop
#>
param(
    [Parameter(Position = 0)]
    [ValidateSet('Start', 'Stop', 'Restart', 'Status')]
    [string]$Action = 'Status',
    [ValidateSet('Subnautica', 'BelowZero')]
    [string]$Game = 'Subnautica',
    [int]$TimeoutSec = 240,
    [int]$GraceSec = 20,
    [string]$WaitFor
)

$ErrorActionPreference = 'Stop'

$steamRoot = 'C:\Program Files (x86)\Steam'
$games = @{
    Subnautica = @{ AppId = 264710; Folder = 'Subnautica';     Exe = 'Subnautica';     UnityName = 'Subnautica' }
    BelowZero  = @{ AppId = 848450; Folder = 'SubnauticaZero'; Exe = 'SubnauticaZero'; UnityName = 'Subnautica Below Zero' }
}
$info = $games[$Game]
$gameDir = Join-Path $steamRoot "steamapps\common\$($info.Folder)"
$exePath = Join-Path $gameDir "$($info.Exe).exe"
$bepLog = Join-Path $gameDir 'BepInEx\LogOutput.log'
$playerLog = Join-Path $env:USERPROFILE "AppData\LocalLow\Unknown Worlds\$($info.UnityName)\Player.log"

function Get-GameProcess { Get-Process -Name $info.Exe -ErrorAction SilentlyContinue | Select-Object -First 1 }

function Read-LogText([string]$Path) {
    if (-not (Test-Path $Path)) { return '' }
    # The game keeps the logs open for writing, so open them with shared access.
    $stream = [System.IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite')
    try { (New-Object System.IO.StreamReader($stream)).ReadToEnd() } finally { $stream.Dispose() }
}

function Show-RunSummary {
    $lines = (Read-LogText $bepLog) -split "`r?`n"
    $hits = $lines | Where-Object { $_ -match 'QuickSlots|Quick Slots|\[(Error|Fatal)' }
    Write-Host "--- $bepLog (QuickSlotsPlus and error lines) ---"
    if ($hits) { $hits | Select-Object -Last 40 | ForEach-Object { Write-Host $_ } } else { Write-Host '(none)' }
    $exceptions = ((Read-LogText $playerLog) -split "`r?`n") | Where-Object { $_ -match 'Exception' }
    if ($exceptions) {
        Write-Host "--- $playerLog : $(@($exceptions).Count) exception line(s), last 5 ---"
        $exceptions | Select-Object -Last 5 | ForEach-Object { Write-Host $_ }
    }
}

function Wait-LogMatch([string]$Pattern, [datetime]$Deadline, [string]$What) {
    while ((Get-Date) -lt $Deadline) {
        if (-not (Get-GameProcess)) { throw "$Game exited while waiting for $What." }
        foreach ($path in @($bepLog, $playerLog)) {
            # The game renames Player.log to Player-prev.log as it starts, so the file can vanish
            # between a Test-Path and the Get-Item after it.
            $item = Get-Item $path -ErrorAction SilentlyContinue
            if ($item -and $item.LastWriteTime -ge $script:startedAt -and
                (Read-LogText $path) -match $Pattern) { return }
        }
        Start-Sleep -Seconds 2
    }
    throw "Timed out after $TimeoutSec s waiting for $What."
}

function Start-Game {
    $running = Get-GameProcess
    if ($running) { Write-Host "$Game is already running (PID $($running.Id))."; return }
    $script:startedAt = (Get-Date).AddSeconds(-2)
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    if (Get-Process -Name steam -ErrorAction SilentlyContinue) {
        # steam_appid.txt sits next to the exe, so a direct start skips Steam's relaunch.
        Start-Process -FilePath $exePath -WorkingDirectory $gameDir | Out-Null
    } else {
        Start-Process "steam://rungameid/$($info.AppId)" | Out-Null
    }
    while (-not (Get-GameProcess)) {
        if ((Get-Date) -gt $deadline) { throw "$Game did not start within $TimeoutSec s." }
        Start-Sleep -Seconds 1
    }
    Write-Host "$Game started (PID $((Get-GameProcess).Id)). Waiting for BepInEx..."
    Wait-LogMatch 'Chainloader startup complete' $deadline 'BepInEx to load plugins'
    if ($WaitFor) { Wait-LogMatch $WaitFor $deadline "/$WaitFor/" }
    Write-Host "$Game is up: BepInEx has loaded its plugins$(if ($WaitFor) { " and /$WaitFor/ matched" })."
    Show-RunSummary
}

function Stop-Game {
    $proc = Get-GameProcess
    if (-not $proc) { Write-Host "$Game is not running."; return }
    Write-Host "Closing $Game (PID $($proc.Id))..."
    [void]$proc.CloseMainWindow()
    if (-not $proc.WaitForExit($GraceSec * 1000)) {
        Write-Host "Still running after $GraceSec s; killing it."
        Stop-Process -Id $proc.Id -Force
        [void]$proc.WaitForExit(15000)
    }
    if (Get-GameProcess) { throw "$Game is still running." }
    Write-Host "$Game has exited."
}

switch ($Action) {
    'Start'   { Start-Game }
    'Stop'    { Stop-Game }
    'Restart' { Stop-Game; Start-Game }
    'Status'  {
        $proc = Get-GameProcess
        if ($proc) { Write-Host "$Game is running (PID $($proc.Id), started $($proc.StartTime))." }
        else { Write-Host "$Game is not running." }
        Show-RunSummary
    }
}
