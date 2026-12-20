<#
.SYNOPSIS
    Build a local Nautilus checkout for Subnautica or Below Zero, and optionally install it into the game.

.DESCRIPTION
    Nautilus uses C# 14, which VS 2022's MSBuild can't compile (CS1617: Invalid option '14' for
    /langversion), so this builds with the .NET 10 SDK: dotnet build Nautilus\Nautilus.csproj -c SN.STABLE
    (or BZ.STABLE). Don't use dotnet for QuickSlotsPlus itself; that is the other way round.

    -Install copies the built Nautilus.dll (and .xml) into <GameDir>\BepInEx\plugins\Nautilus\. The first
    time, it backs up the installed DLL to BepInEx\plugins\Nautilus\Nautilus.dll.stock, which -Restore puts
    back. The game must not be running (tools\Game.ps1 Stop): it memory-maps the DLL.

    Keep this file ASCII-only: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.

.EXAMPLE
    .\tools\Build-Nautilus.ps1                          # build for Subnautica, install nothing
    .\tools\Build-Nautilus.ps1 -Install                 # build and install into Subnautica
    .\tools\Build-Nautilus.ps1 -Game BelowZero -Install
    .\tools\Build-Nautilus.ps1 -Restore                 # put the stock Nautilus back
#>
param(
    [ValidateSet('Subnautica', 'BelowZero')]
    [string]$Game = 'Subnautica',
    # The Nautilus checkout. Default: a Nautilus folder next to this repo.
    [string]$Source = (Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'Nautilus'),
    [switch]$Install,
    [switch]$Restore
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\GamePaths.ps1"
$info = Get-Game $Game
$target = Join-Path $info.BepInEx 'plugins\Nautilus'
$installed = Join-Path $target 'Nautilus.dll'
$stock = Join-Path $target 'Nautilus.dll.stock'

function Assert-GameStopped {
    if (Get-Process -Name $info.Exe -ErrorAction SilentlyContinue) {
        throw "$Game is running; stop it first with .\tools\Game.ps1 Stop$(if ($Game -ne 'Subnautica') { " -Game $Game" })."
    }
}

if ($Restore) {
    if (-not (Test-Path $stock)) { throw "No backup at ${stock}: the installed Nautilus was never replaced." }
    Assert-GameStopped
    Copy-Item $stock $installed -Force
    if (Test-Path "$stock.xml") { Copy-Item "$stock.xml" (Join-Path $target 'Nautilus.xml') -Force }
    Write-Host "Restored the stock Nautilus ($((Get-Item $installed).VersionInfo.ProductVersion))."
    return
}

$project = Join-Path $Source 'Nautilus\Nautilus.csproj'
if (-not (Test-Path $project)) { throw "No Nautilus project at $project (pass -Source <checkout>)." }
$config = if ($Game -eq 'Subnautica') { 'SN.STABLE' } else { 'BZ.STABLE' }

& dotnet build $project -c $config -nologo -v:m
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)." }
$built = Join-Path $Source "Nautilus\bin\$config\Nautilus.dll"
if (-not (Test-Path $built)) { throw "The build wrote no $built." }
Write-Host "Built $built ($((Get-Item $built).VersionInfo.ProductVersion))."

if ($Install) {
    Assert-GameStopped
    New-Item -ItemType Directory -Force $target | Out-Null
    if ((Test-Path $installed) -and -not (Test-Path $stock)) {
        Copy-Item $installed $stock
        $xml = Join-Path $target 'Nautilus.xml'
        if (Test-Path $xml) { Copy-Item $xml "$stock.xml" }
        Write-Host "Backed up the stock Nautilus to $stock."
    }
    Copy-Item $built $installed -Force
    $builtXml = [IO.Path]::ChangeExtension($built, 'xml')
    if (Test-Path $builtXml) { Copy-Item $builtXml (Join-Path $target 'Nautilus.xml') -Force }
    Write-Host "Installed into $target. Undo with .\tools\Build-Nautilus.ps1 -Restore$(if ($Game -ne 'Subnautica') { " -Game $Game" })."
}
