<#
.SYNOPSIS
    Builds one game's configuration and zips it into release\<Configuration>\.

.DESCRIPTION
    Rebuilds QuickSlotsPlus for the given game, then zips release\<Configuration>\BepInEx\ into
    release\<Configuration>\<zip name for the version in QuickSlotsPlus.cs>. The deploy-nexus skill
    runs this through .claude\nexus.json.

    Keep this file ASCII-only: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.

.EXAMPLE
    .\tools\Package-Release.ps1 -Configuration Subnautica
    .\tools\Package-Release.ps1 -Configuration BelowZero -SkipBuild

    After zipping it runs tools\Test-Release.ps1 for that game and deletes the zip if a check fails.
#>
param(
    [Parameter(Mandatory)]
    [ValidateSet('Subnautica', 'BelowZero')]
    [string]$Configuration,

    # Zip whatever is already in release\<Configuration>\ instead of rebuilding.
    [switch]$SkipBuild,

    # Keep the zip even if tools\Test-Release.ps1 fails. Only for a deliberate emergency release.
    [switch]$SkipChecks
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot

$pluginFolder = @{ Subnautica = 'QuickSlotsPlus'; BelowZero = 'QuickSlotsPlus_BZ' }[$Configuration]
$zipFormat = @{ Subnautica = 'QuickSlotsPlus-{0}.zip'; BelowZero = 'QuickSlotsPlus-BelowZero-{0}.zip' }[$Configuration]

$source = Get-Content (Join-Path $RepoRoot 'QuickSlotsPlus.cs') -Raw
if ($source -notmatch 'versionString\s*=\s*"([^"]+)"') { throw 'versionString not found in QuickSlotsPlus.cs' }
$version = $Matches[1]

function Get-MSBuild {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path $vswhere) {
        $found = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
        if ($found) { return $found }
    }
    $onPath = Get-Command msbuild -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    throw 'MSBuild not found. Install Visual Studio or the Build Tools.'
}

$root = Join-Path $RepoRoot "release\$Configuration"
$pluginDir = Join-Path $root "BepInEx\plugins\$pluginFolder"
$dll = Join-Path $pluginDir 'QuickSlotsPlus.dll'

if (-not $SkipBuild) {
    $started = Get-Date
    # The post-build event copies the DLL into release\ (and into the game, unless it is running).
    & (Get-MSBuild) (Join-Path $RepoRoot 'QuickSlotsPlus.csproj') /restore /t:Rebuild "/p:Configuration=$Configuration" /v:minimal /nologo
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $Configuration (exit code $LASTEXITCODE)." }
    if (-not (Test-Path $dll) -or (Get-Item $dll).LastWriteTime -lt $started.AddSeconds(-2)) {
        throw "Build succeeded but $dll was not refreshed, so the package would ship a stale DLL."
    }
}
if (-not (Test-Path $dll)) { throw "No built DLL in $pluginDir." }

# Compress-Archive on Windows PowerShell writes backslash entry names, which other platforms
# and some mod managers do not treat as folders. Write the entries by hand instead.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$zipPath = Join-Path $root ($zipFormat -f $version)
if (Test-Path $zipPath) { Remove-Item $zipPath }
$files = Get-ChildItem $pluginDir -Recurse -File
$zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in $files) {
        $entryName = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entryName, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally {
    $zip.Dispose()
}
Write-Host "Wrote $zipPath ($($files.Count) files)"

# The automated release checks (unit tests, localization, code rules, zip layout). A zip that fails
# them is deleted, so deploy-nexus cannot upload it.
if ($SkipChecks) {
    Write-Warning 'Skipped tools\Test-Release.ps1 (-SkipChecks).'
} else {
    & (Join-Path $PSScriptRoot 'Test-Release.ps1') -Configuration $Configuration -ZipPath $zipPath
    if ($LASTEXITCODE -ne 0) {
        Remove-Item $zipPath
        throw "Release checks failed for $Configuration; deleted $zipPath. Fix them, or pass -SkipChecks."
    }
}
