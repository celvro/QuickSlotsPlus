<#
.SYNOPSIS
    Fetches the newest Nautilus (and optionally Nitrox) from their GitHub releases, so a regression
    runs against what players will have.

.DESCRIPTION
    Without -Install it only shows what it would do: the installed Nautilus version in each game, the
    newest release on github.com/SubnauticaModding/Nautilus, and its zip's name and size.

    -Install downloads the release zip for each game into deps\ (git-ignored), unpacks it there, backs
    up the game's BepInEx\plugins\Nautilus\ files into deps\backup\<game>\, and copies the new ones in.
    Vortex manages that folder (hard links, __folder_managed_by_vortex): run -Restore afterwards to put
    the backed-up files back, so Vortex sees what it deployed.

    -Nitrox also checks github.com/SubnauticaNitrox/Nitrox and unpacks the newest win_x64 zip into
    deps\Nitrox\<version>\. Nitrox starts the game through its own launcher (Nitrox.Launcher.exe), so
    the Nitrox checks in TESTING.md stay manual; this only gets the build.

    The game must be closed (tools\Game.ps1 Stop). The GitHub API is used without a token, which
    allows 60 requests an hour.

.EXAMPLE
    .\tools\Update-Deps.ps1                  # what is installed and what is newest
    .\tools\Update-Deps.ps1 -Install         # newest Nautilus into both games
    .\tools\Update-Deps.ps1 -Restore         # the backed-up Nautilus back
    .\tools\Update-Deps.ps1 -Nitrox -Install
#>
param(
    [ValidateSet('Subnautica', 'BelowZero')]
    [string[]]$Game = @('Subnautica', 'BelowZero'),
    [string]$Tag,          # a Nautilus release tag such as 1.0.0-pre.57; default the newest
    [switch]$Install,
    [switch]$Restore,
    [switch]$Nitrox
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot
$deps = Join-Path $repoRoot 'deps'
$headers = @{ 'User-Agent' = 'QuickSlotsPlus-tools'; 'Accept' = 'application/vnd.github+json' }

. "$PSScriptRoot\GamePaths.ps1"

function Get-Release([string]$repo, [string]$wanted) {
    $url = if ($wanted) { "https://api.github.com/repos/$repo/releases/tags/$wanted" } else { "https://api.github.com/repos/$repo/releases?per_page=1" }
    $result = Invoke-RestMethod -Uri $url -Headers $headers
    if ($result -is [array]) { $result[0] } else { $result }
}

function Get-InstalledVersion([string]$dll) {
    # ProductVersion holds the release (1.0.0-pre.56+<commit>); FileVersion is always 1.0.0.0.
    if (Test-Path $dll) { ((Get-Item $dll).VersionInfo.ProductVersion -split '\+')[0] } else { 'none' }
}

function Expand-Release($asset, [string]$into) {
    $zip = Join-Path $into $asset.name
    if (-not (Test-Path $zip)) {
        New-Item -ItemType Directory -Force $into | Out-Null
        Write-Host "  downloading $($asset.browser_download_url) ($([Math]::Round($asset.size / 1KB)) KB)"
        Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $zip -Headers $headers -UseBasicParsing
        if ((Get-Item $zip).Length -ne $asset.size) { Remove-Item $zip; throw "$($asset.name): size differs from the release's, deleted" }
    }
    $unpacked = Join-Path $into ([IO.Path]::GetFileNameWithoutExtension($asset.name))
    if (-not (Test-Path $unpacked)) { Expand-Archive -Path $zip -DestinationPath $unpacked }
    $unpacked
}

foreach ($name in $Game) {
    $info = Get-Game $name
    $plugin = Join-Path $info.BepInEx 'plugins\Nautilus'
    $backup = Join-Path $deps "backup\$name"
    $process = $info.Exe
    Write-Host "== ${name}: Nautilus $(Get-InstalledVersion (Join-Path $plugin 'Nautilus.dll')) installed"

    if ($Restore) {
        if (-not (Test-Path $backup)) { Write-Host '  no backup to restore'; continue }
        if (Get-Process $process -ErrorAction SilentlyContinue) { throw "$name is running: tools\Game.ps1 Stop -Game $name first" }
        Get-ChildItem $backup -File | ForEach-Object { Copy-Item $_.FullName (Join-Path $plugin $_.Name) -Force }
        Remove-Item -Recurse -Force $backup
        Write-Host "  restored Nautilus $(Get-InstalledVersion (Join-Path $plugin 'Nautilus.dll'))"
        continue
    }

    $release = Get-Release 'SubnauticaModding/Nautilus' $Tag
    $suffix = if ($name -eq 'BelowZero') { '_BZ.' } else { '_SN.' }
    $asset = $release.assets | Where-Object { $_.name -like "Nautilus$suffix*.zip" } | Select-Object -First 1
    if (-not $asset) { throw "release $($release.tag_name) has no Nautilus$suffix zip" }
    Write-Host "  newest: $($release.tag_name) ($($release.published_at)), $($asset.name), $([Math]::Round($asset.size / 1KB)) KB"
    if (-not $Install) { continue }

    if (Get-Process $process -ErrorAction SilentlyContinue) { throw "$name is running: tools\Game.ps1 Stop -Game $name first" }
    $unpacked = Expand-Release $asset (Join-Path $deps "Nautilus\$($release.tag_name)")
    $newPlugin = Get-ChildItem $unpacked -Recurse -Directory -Filter 'Nautilus' | Where-Object { Test-Path (Join-Path $_.FullName 'Nautilus.dll') } | Select-Object -First 1
    if (-not $newPlugin) { throw "no Nautilus\Nautilus.dll in $($asset.name)" }
    if (-not (Test-Path $backup)) {
        # Only the first install backs up, so -Restore always goes back to what Vortex deployed.
        New-Item -ItemType Directory -Force $backup | Out-Null
        Get-ChildItem $plugin -File | Where-Object Name -notlike '__*' | ForEach-Object { Copy-Item $_.FullName $backup }
    }
    Get-ChildItem $newPlugin.FullName -File | ForEach-Object {
        $target = Join-Path $plugin $_.Name
        # Removed first: a Vortex hard link would otherwise change Vortex's own copy too.
        if (Test-Path $target) { Remove-Item $target -Force }
        Copy-Item $_.FullName $target
    }
    Write-Host "  installed Nautilus $(Get-InstalledVersion (Join-Path $plugin 'Nautilus.dll')); .\tools\Update-Deps.ps1 -Restore puts $(Get-ChildItem $backup -Filter Nautilus.dll | ForEach-Object { Get-InstalledVersion $_.FullName }) back"
}

if ($Nitrox) {
    $release = Get-Release 'SubnauticaNitrox/Nitrox' $null
    $asset = $release.assets | Where-Object { $_.name -like '*win_x64.zip' } | Select-Object -First 1
    Write-Host "== Nitrox: newest $($release.tag_name) ($($release.published_at)), $($asset.name), $([Math]::Round($asset.size / 1MB, 1)) MB"
    if ($Install) {
        $unpacked = Expand-Release $asset (Join-Path $deps "Nitrox\$($release.tag_name)")
        Write-Host "  unpacked to $unpacked; start Nitrox.Launcher.exe there for the Nitrox checks in TESTING.md"
    }
}
