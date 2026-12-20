<#
    Where each game and its logs are, for the other scripts: dot-source it (. "$PSScriptRoot\GamePaths.ps1")
    and call Get-Game Subnautica / Get-Game BelowZero.

    The install folder defaults to Steam's. A game installed elsewhere is set once in the environment
    variable QSP_SUBNAUTICA_DIR or QSP_BELOWZERO_DIR, which QuickSlotsPlus.csproj reads too (as
    $(QSP_SUBNAUTICA_DIR)), so builds install there as well.

    Keep this file ASCII-only: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.
#>

function Get-Game([ValidateSet('Subnautica', 'BelowZero')][string]$Name) {
    $known = @{
        Subnautica = @{ AppId = 264710; Folder = 'Subnautica';     Exe = 'Subnautica';     UnityName = 'Subnautica';            Plugin = 'QuickSlotsPlus';    Override = $env:QSP_SUBNAUTICA_DIR }
        BelowZero  = @{ AppId = 848450; Folder = 'SubnauticaZero'; Exe = 'SubnauticaZero'; UnityName = 'Subnautica Below Zero'; Plugin = 'QuickSlotsPlus_BZ'; Override = $env:QSP_BELOWZERO_DIR }
    }[$Name]
    $dir = if ($known.Override) { $known.Override } else { Join-Path ${env:ProgramFiles(x86)} "Steam\steamapps\common\$($known.Folder)" }
    $unityLogs = Join-Path $env:USERPROFILE "AppData\LocalLow\Unknown Worlds\$($known.UnityName)"
    [pscustomobject]@{
        Name      = $Name
        AppId     = $known.AppId
        Dir       = $dir
        Exe       = $known.Exe                                        # process name, without .exe
        ExePath   = Join-Path $dir "$($known.Exe).exe"
        DataDir   = Join-Path $dir "$($known.Exe)_Data"
        BepInEx   = Join-Path $dir 'BepInEx'
        BepLog    = Join-Path $dir 'BepInEx\LogOutput.log'
        Plugin    = $known.Plugin                                     # our folder under BepInEx\plugins
        PluginDir = Join-Path $dir "BepInEx\plugins\$($known.Plugin)"
        PlayerLog = Join-Path $unityLogs 'Player.log'
    }
}

# Reads a log the game still has open for writing, from byte $From on.
function Read-LogText([string]$Path, [long]$From = 0) {
    if (-not (Test-Path $Path)) { return '' }
    $stream = [System.IO.File]::Open($Path, 'Open', 'Read', 'ReadWrite')
    try {
        if ($From -gt 0 -and $From -le $stream.Length) { $stream.Seek($From, 'Begin') | Out-Null }
        (New-Object System.IO.StreamReader($stream)).ReadToEnd()
    } finally {
        $stream.Dispose()
    }
}
