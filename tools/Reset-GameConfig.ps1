<#
.SYNOPSIS
    Moves a game's BepInEx\config folder aside so every mod starts from its defaults, then puts it back.

.DESCRIPTION
    For the "fresh install" part of TESTING.md. Nothing is deleted: the folder is renamed to
    BepInEx\config.qsp-backup-<time>, and -Restore swaps the newest backup back in (keeping the
    fresh config the test made as BepInEx\config.qsp-fresh-<time>, for a bug report).

    -IncludePluginFiles also moves QuickSlotsPlus's allowItems.json and customLabels.json aside, to
    test the first launch without them.

    Close the game first. Keep this file ASCII-only: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.

.EXAMPLE
    .\tools\Reset-GameConfig.ps1 -Configuration Subnautica
    .\tools\Reset-GameConfig.ps1 -Configuration Subnautica -Restore
#>
param(
    [Parameter(Mandatory)]
    [ValidateSet('Subnautica', 'BelowZero')]
    [string]$Configuration,

    [switch]$Restore,

    [switch]$IncludePluginFiles,

    # Defaults to the Steam install, like GameDir in QuickSlotsPlus.csproj.
    [string]$GameDir
)

$ErrorActionPreference = 'Stop'

if (-not $GameDir) {
    $GameDir = @{
        Subnautica = 'C:\Program Files (x86)\Steam\steamapps\common\Subnautica'
        BelowZero  = 'C:\Program Files (x86)\Steam\steamapps\common\SubnauticaZero'
    }[$Configuration]
}
$exe = @{ Subnautica = 'Subnautica'; BelowZero = 'SubnauticaZero' }[$Configuration]
$pluginDir = Join-Path $GameDir ("BepInEx\plugins\" + @{ Subnautica = 'QuickSlotsPlus'; BelowZero = 'QuickSlotsPlus_BZ' }[$Configuration])
$bepinex = Join-Path $GameDir 'BepInEx'
$config = Join-Path $bepinex 'config'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'

if (Get-Process -Name $exe -ErrorAction SilentlyContinue) { throw "$exe is running. Close it first." }
if (-not (Test-Path $bepinex)) { throw "No BepInEx folder in $GameDir. Pass -GameDir." }

$pluginFiles = @('allowItems.json', 'customLabels.json')

if ($Restore) {
    $backup = Get-ChildItem $bepinex -Directory -Filter 'config.qsp-backup-*' | Sort-Object Name -Descending | Select-Object -First 1
    if (-not $backup) { throw "No config.qsp-backup-* folder in $bepinex." }
    if (Test-Path $config) { Rename-Item $config "config.qsp-fresh-$stamp" }
    Rename-Item $backup.FullName 'config'
    Write-Host "Restored $($backup.Name) as BepInEx\config."

    foreach ($name in $pluginFiles) {
        $saved = Get-ChildItem $pluginDir -File -Filter "$name.qsp-backup-*" -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1
        if ($saved) {
            $target = Join-Path $pluginDir $name
            if (Test-Path $target) { Rename-Item $target "$name.qsp-fresh-$stamp" }
            Rename-Item $saved.FullName $name
            Write-Host "Restored $name."
        }
    }
    return
}

if (Test-Path $config) {
    Rename-Item $config "config.qsp-backup-$stamp"
    Write-Host "Moved BepInEx\config to BepInEx\config.qsp-backup-$stamp. Every mod starts from its defaults."
} else {
    Write-Host 'There was no BepInEx\config folder; the game already starts fresh.'
}

if ($IncludePluginFiles) {
    foreach ($name in $pluginFiles) {
        $path = Join-Path $pluginDir $name
        if (Test-Path $path) {
            Rename-Item $path "$name.qsp-backup-$stamp"
            Write-Host "Moved $name aside."
        }
    }
}

Write-Host "When done:  .\tools\Reset-GameConfig.ps1 -Configuration $Configuration -Restore"
