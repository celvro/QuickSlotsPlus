<#
.SYNOPSIS
    Automated pre-release checks for QuickSlotsPlus. Exits 1 if any check fails.

.DESCRIPTION
    Runs everything that does not need the game running:

      - unit and performance tests (Tests\QuickSlotsPlus.Tests, via dotnet test)
      - version in QuickSlotsPlus.cs matches release\manifest.json
      - localization: every game language present, valid JSON, the same keys in every file and in
        both games, no empty values, every key the code uses exists and every key exists for a reason,
        no clash with the game's own keys, {0} kept in format strings, the right plugin folder named
        in each game's tooltip
      - code: no hard-coded English shown to players, no LabelLanguageId (see CLAUDE.md), no
        commented-out logging, no on-screen debug messages, no logging in per-frame code, no
        TEMPORARY / "remove before release" markers
      - release\<game>\: only the DLL and Localization\ will be shipped (no allowItems.json,
        customLabels.json or self-test build), and the DLL is newer than the sources
      - the release zip, when given or present for the current version: forward-slash paths and
        exactly the files in release\<game>\

    -InGame adds the in-game release checks for each game: it builds the self-test, runs the full
    qsp_selftest regression and the screenshot tour (tools\Run-SelfTest.ps1 -Tour, which closes and
    starts the game, and the self-test build loads the newest save itself), then installs the normal build again.
    While working on something, run single tests with Run-SelfTest.ps1 -Only <name> instead.

    tools\Package-Release.ps1 runs this (without -InGame) for each game before it keeps a zip. The
    rest of the in-game release checklist is in TESTING.md.

    Keep this file ASCII-only: Windows PowerShell 5.1 reads BOM-less scripts as ANSI.

.EXAMPLE
    .\tools\Test-Release.ps1
    .\tools\Test-Release.ps1 -Configuration BelowZero -Build
    .\tools\Test-Release.ps1 -SkipUnitTests
    .\tools\Test-Release.ps1 -Build -InGame
#>
param(
    [ValidateSet('Subnautica', 'BelowZero')]
    [string[]]$Configuration = @('Subnautica', 'BelowZero'),

    # Rebuild each configuration first (this also installs it into the game, as every build does).
    [switch]$Build,

    # Check this zip instead of release\<game>\<zip for the current version>. Needs one -Configuration.
    [string]$ZipPath,

    [switch]$SkipUnitTests,

    # Also run the full in-game self-test and the screenshot tour in each game (several minutes).
    [switch]$InGame
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$script:Failures = New-Object System.Collections.Generic.List[string]
$script:Warnings = New-Object System.Collections.Generic.List[string]

function Add-Failure([string]$Message) { $script:Failures.Add($Message); Write-Host "  FAIL $Message" -ForegroundColor Red }
function Add-Warning([string]$Message) { $script:Warnings.Add($Message); Write-Host "  WARN $Message" -ForegroundColor Yellow }
function Write-Pass([string]$Message) { Write-Host "  ok   $Message" -ForegroundColor DarkGray }
function Write-Section([string]$Title) { Write-Host ''; Write-Host "== $Title" -ForegroundColor Cyan }

function Read-Utf8([string]$Path) { return [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) }

function Read-JsonObject([string]$Path) {
    # Returns an ordered key -> value table, or $null (with a failure) when the file is not valid JSON.
    try {
        $object = Read-Utf8 $Path | ConvertFrom-Json
    } catch {
        Add-Failure "$Path is not valid JSON: $($_.Exception.Message)"
        return $null
    }
    $table = [ordered]@{}
    foreach ($property in $object.PSObject.Properties) { $table[$property.Name] = [string]$property.Value }
    return $table
}

$script:GameStrings = @{}
function Get-GameString([string]$Config, [string]$Language, [string]$Key) {
    # A string from the game's own LanguageFiles, or $null when the game is not installed here.
    $cacheKey = "$Config|$Language"
    if (-not $script:GameStrings.ContainsKey($cacheKey)) {
        $path = Join-Path $GameData[$Config] "StreamingAssets\SNUnmanagedData\LanguageFiles\$Language.json"
        $table = $null
        if (Test-Path $path) {
            $text = Read-Utf8 $path
            $table = @{}
            foreach ($match in [regex]::Matches($text, '"(OptionSlot\d+)"\s*:\s*"((?:[^"\\]|\\.)*)"')) { $table[$match.Groups[1].Value] = [regex]::Unescape($match.Groups[2].Value) }
        }
        $script:GameStrings[$cacheKey] = $table
    }
    $strings = $script:GameStrings[$cacheKey]
    if ($null -eq $strings) { return $null }
    return $strings[$Key]
}

. "$PSScriptRoot\GamePaths.ps1"
$PluginFolder = @{ Subnautica = (Get-Game Subnautica).Plugin; BelowZero = (Get-Game BelowZero).Plugin }
$ZipFormat = @{ Subnautica = 'QuickSlotsPlus-{0}.zip'; BelowZero = 'QuickSlotsPlus-BelowZero-{0}.zip' }
$GameData = @{ Subnautica = (Get-Game Subnautica).DataDir; BelowZero = (Get-Game BelowZero).DataDir }
# The game's LanguageFiles, for when the game is not installed here.
$KnownLanguages = @(
    'Afrikaans', 'Bulgarian', 'Catalan', 'Chinese (Simplified)', 'Chinese (Traditional)', 'Croatian', 'Czech',
    'Danish', 'Dutch', 'English', 'Estonian', 'Finnish', 'French', 'German', 'Greek', 'Hungarian', 'Irish',
    'Italian', 'Japanese', 'Korean', 'Latvian', 'Lithuanian', 'Norwegian', 'Polish', 'Portuguese (Brazil)',
    'Portuguese', 'Romanian', 'Russian', 'Serbian (Cyrillic)', 'Serbian', 'Slovak', 'Slovenian',
    'Spanish (Latin America)', 'Spanish', 'Swedish', 'Thai', 'Turkish', 'Ukrainian', 'Vietnamese')

# Shipped sources, i.e. everything but the tests and the self-test.
$SourceFiles = Get-ChildItem $RepoRoot -Recurse -Include *.cs -File |
    Where-Object { $_.FullName -notmatch '\\(Tests|SelfTest|obj|bin|build|release)\\' }

$source = Read-Utf8 (Join-Path $RepoRoot 'QuickSlotsPlus.cs')
if ($source -notmatch 'versionString\s*=\s*"([^"]+)"') { throw 'versionString not found in QuickSlotsPlus.cs' }
$Version = $Matches[1]

# ---------------------------------------------------------------------------------------- build

if ($Build) {
    Write-Section 'Build'
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    foreach ($config in $Configuration) {
        # The post-build xcopy lists every file; show only errors and warnings.
        & $msbuild (Join-Path $RepoRoot 'QuickSlotsPlus.csproj') /restore /t:Rebuild "/p:Configuration=$config" /v:minimal /nologo |
            Where-Object { $_ -match ': (error|warning) ' } | Out-Host
        if ($LASTEXITCODE -ne 0) { Add-Failure "$config build failed" } else { Write-Pass "$config builds" }
    }
}

# ----------------------------------------------------------------------------------- unit tests

Write-Section 'Unit and performance tests'
if ($SkipUnitTests) {
    Add-Warning 'unit tests skipped (-SkipUnitTests)'
} else {
    & dotnet test (Join-Path $RepoRoot 'Tests\QuickSlotsPlus.Tests') --nologo -v quiet | Out-Host
    if ($LASTEXITCODE -ne 0) { Add-Failure 'dotnet test failed' } else { Write-Pass 'dotnet test passed' }
}

# -------------------------------------------------------------------------------------- version

Write-Section "Version $Version"
$manifest = Read-Utf8 (Join-Path $RepoRoot 'release\manifest.json') | ConvertFrom-Json
if ($manifest.version_number -ne $Version) {
    Add-Failure "release\manifest.json version_number is $($manifest.version_number), QuickSlotsPlus.cs says $Version"
} else { Write-Pass 'manifest.json matches QuickSlotsPlus.cs' }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { Add-Failure "version $Version is not MAJOR.MINOR.PATCH" }

# ------------------------------------------------------------------------------------------ code

Write-Section 'Code'
$allCode = ($SourceFiles | ForEach-Object { Read-Utf8 $_.FullName }) -join "`n"

# Without it Mono refuses the private game members the publicized GameLibs let the mod use
# (FieldAccessException in game), though everything compiles. It was once removed as "unused".
if ((Read-Utf8 (Join-Path $RepoRoot 'QuickSlotsPlus.csproj')) -match '<AllowUnsafeBlocks>true</AllowUnsafeBlocks>') {
    Write-Pass 'AllowUnsafeBlocks is on (needed for the publicized game members)'
} else {
    Add-Failure 'QuickSlotsPlus.csproj must keep <AllowUnsafeBlocks>true</AllowUnsafeBlocks>: without it the game throws FieldAccessException'
}

# docs\FEATURES.md maps every feature to its files and tests; it must name each of them.
$featureMap = Join-Path $RepoRoot 'docs\FEATURES.md'
if (-not (Test-Path $featureMap)) {
    Add-Failure 'docs\FEATURES.md is missing'
} else {
    $mapText = Read-Utf8 $featureMap
    $runner = Read-Utf8 (Join-Path $RepoRoot 'SelfTest\SelfTestRunner.cs')
    $wanted = @()
    $wanted += [regex]::Matches($runner, 'yield return \("[^"]*", (\w+)\)') | ForEach-Object { "self-test $($_.Groups[1].Value)" }
    $wanted += Get-ChildItem (Join-Path $RepoRoot 'Tests\QuickSlotsPlus.Tests') -Filter *.cs |
        ForEach-Object { [regex]::Matches((Read-Utf8 $_.FullName), 'class (\w+Tests)\b') } | ForEach-Object { "unit test class $($_.Groups[1].Value)" }
    $wanted += $SourceFiles | ForEach-Object { "source file $($_.FullName.Substring($RepoRoot.Length + 1).Replace('\', '/'))" }
    $wanted += Get-ChildItem (Join-Path $RepoRoot 'tools') -File | Where-Object Extension -in '.ps1', '.py' | ForEach-Object { "source file tools/$($_.Name)" }
    $missing = @($wanted | Where-Object { $mapText -notmatch ('\b' + [regex]::Escape(($_ -split ' ')[-1]) + '\b') })
    if ($missing.Count -eq 0) {
        Write-Pass "docs\FEATURES.md names all $($wanted.Count) self-tests, unit test classes and source files"
    } else {
        foreach ($m in $missing) { Add-Failure "docs\FEATURES.md doesn't mention the ${m}: add it to its feature's row" }
    }
}

foreach ($file in $SourceFiles) {
    $relative = $file.FullName.Substring($RepoRoot.Length + 1)
    $lines = (Read-Utf8 $file.FullName) -split "`r?`n"
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        $at = "${relative}:$($i + 1)"

        if ($line -match '\b(TEMPORARY|remove before release|DO NOT (SHIP|COMMIT))\b') {
            Add-Failure "$at is marked as not for release: $($line.Trim())"
        }
        if ($line -match '^\s*//.*\.(logger|Logger)\.Log') {
            Add-Failure "$at commented-out logging; delete it, or make it a LogDebug that helps bug reports"
        }
        if ($line -match 'ErrorMessage\.AddDebug\(') {
            Add-Failure "$at ErrorMessage.AddDebug shows on players' screens; use logger.LogDebug or LogWarning"
        }
        if ($line -match 'LabelLanguageId\s*=') {
            Add-Failure "$at uses LabelLanguageId; use Label = ""<id>"" so the label follows a language change (CLAUDE.md)"
        }
        # Text shown to players must come from Localization\ (Translations.cs or a Label id).
        if ($line -match '(ErrorMessage\.Add(Error|Message|Warning)|\.ShowMessage)\(\s*\$?"((?:[^"\\]|\\.)*)"') {
            $literal = $Matches[3] -replace '\{[^}]*\}', '' -replace '\[QuickSlotsPlus\]', '' -replace '\\n', ' '
            if ($literal -match '[A-Za-z]{3,}') { Add-Failure "$at shows untranslated text to players: $($line.Trim())" }
        }
        if ($line -match '\[(Keybind|ColorPicker|Toggle|Slider|Choice|Button)\(\s*"') {
            Add-Failure "$at option label is hard-coded English; use Label = ""<id>"" from Localization\"
        }
    }
}

$inputHandler = Read-Utf8 (Join-Path $RepoRoot 'Utility\InputHandler.cs')
if ($inputHandler -match 'logger\.Log|GetType\(\)\.GetField') {
    Add-Failure 'Utility\InputHandler.cs runs every frame: no logging or reflection lookups there'
} else { Write-Pass 'InputHandler.Update has no logging or reflection' }

# ----------------------------------------------------------------------------------- localization

Write-Section 'Localization'

# Keys the code asks the game to translate.
$usedKeys = New-Object System.Collections.Generic.HashSet[string]
foreach ($match in [regex]::Matches($allCode, '\b(Label|TooltipLanguageId|LabelLanguageId)\s*=\s*"(\w+)"')) { [void]$usedKeys.Add($match.Groups[2].Value) }
foreach ($match in [regex]::Matches($allCode, 'Key\s*=\s*"(\w+)"')) { [void]$usedKeys.Add($match.Groups[1].Value) }
# Subnautica's extra slots are GameInput.Button entries named Slot6..Slot20; the key bindings menu shows "Option" + name.
foreach ($match in [regex]::Matches($allCode, 'AddEntry<GameInput\.Button>\("(\w+)"\)')) { [void]$usedKeys.Add('Option' + $match.Groups[1].Value) }
# Keys read through Translations.Get are the mod's own; WheelInput.Word borrows the game's own
# words ("Select", "Close"), which then have to be in every language file of the game itself.
foreach ($match in [regex]::Matches($allCode, 'Translations\.Get\(\s*"(\w+)"')) { [void]$usedKeys.Add($match.Groups[1].Value) }
$gameKeys = New-Object System.Collections.Generic.HashSet[string]
foreach ($match in [regex]::Matches($allCode, '\bWord\(\s*"(\w+)"')) { [void]$gameKeys.Add($match.Groups[1].Value) }
foreach ($slot in 1..5) { [void]$gameKeys.Add("OptionSlot$slot") } # the picker's "Slot N" title for slots 1-5

$englishByGame = @{}
foreach ($config in @('Subnautica', 'BelowZero')) {
    $folder = Join-Path $RepoRoot "release\$config\BepInEx\plugins\$($PluginFolder[$config])\Localization"
    Write-Host "  -- $config"
    if (-not (Test-Path $folder)) { Add-Failure "$folder is missing"; continue }

    $gameLanguageFolder = Join-Path $GameData[$config] 'StreamingAssets\SNUnmanagedData\LanguageFiles'
    if (Test-Path $gameLanguageFolder) {
        $languages = Get-ChildItem $gameLanguageFolder -Filter *.json | ForEach-Object { $_.BaseName }
    } else {
        Add-Warning "$config is not installed here; checking against the built-in list of 39 languages"
        $languages = $KnownLanguages
    }

    $files = Get-ChildItem $folder -Filter *.json
    $names = $files | ForEach-Object { $_.BaseName }
    foreach ($language in $languages) { if ($names -notcontains $language) { Add-Failure "$config is missing Localization\$language.json" } }
    foreach ($name in $names) { if ($languages -notcontains $name) { Add-Failure "$config Localization\$name.json is not one of the game's languages" } }

    $english = Read-JsonObject (Join-Path $folder 'English.json')
    if ($null -eq $english) { continue }
    $englishByGame[$config] = $english

    foreach ($key in $usedKeys) { if (-not $english.Contains($key)) { Add-Failure "$config English.json has no ""$key"", which the code uses" } }
    $optionalKeys = @()
    if ($config -eq 'Subnautica') { $optionalKeys = @('LabelColor') } # Below Zero only, kept so both games share one key set
    foreach ($key in $english.Keys) {
        if (-not $usedKeys.Contains($key) -and $optionalKeys -notcontains $key) { Add-Failure "$config ""$key"" is not used by any code; remove it from every language" }
    }

    $gameEnglish = Join-Path $gameLanguageFolder 'English.json'
    if (Test-Path $gameEnglish) {
        $gameText = Read-Utf8 $gameEnglish
        foreach ($key in $english.Keys) {
            if ($gameText -match ('"' + [regex]::Escape($key) + '"\s*:')) { Add-Failure "$config ""$key"" is also a key of the game's own English.json" }
        }
    }

    foreach ($file in $files) {
        $table = Read-JsonObject $file.FullName
        if ($null -eq $table) { continue }
        $language = $file.BaseName

        foreach ($key in $english.Keys) {
            if (-not $table.Contains($key)) { Add-Failure "$config $language.json is missing ""$key""" }
            elseif ([string]::IsNullOrWhiteSpace($table[$key])) { Add-Failure "$config $language.json has an empty ""$key""" }
            elseif ($english[$key] -match '\{0\}' -and $table[$key] -notmatch '\{0\}') { Add-Failure "$config $language.json ""$key"" lost its {0}" }
            elseif ($key -match '^OptionSlot(\d+)$') {
                # Must read like the game's own "Slot 1".."Slot 5" in this language, whatever that is.
                $slot = $Matches[1]
                $vanilla = Get-GameString $config $language 'OptionSlot1'
                if ($vanilla) {
                    $expected = ($vanilla -replace '(?<!\d)1(?!\d)', $slot).Trim()
                    # Compare without the number and any suffix glued to it (Hungarian 1-es, 6-os, 3-as).
                    $shape = { param($text) ($text -replace '\d+(-\w+)?', '#').Trim() }
                    if ((& $shape $table[$key]) -cne (& $shape $vanilla) -or $table[$key] -notmatch "(?<!\d)$slot(?!\d)") { Add-Failure "$config $language.json ""$key"" is ""$($table[$key])"", but the game's slot 1 is ""$vanilla"" (expected ""$expected"")" }
                }
            }
            elseif ($language -ne 'English' -and $table[$key] -ceq $english[$key] -and $english[$key] -match '[A-Za-z]{3,}') {
                Add-Warning "$config $language.json ""$key"" is still the English text"
            }
        }
        foreach ($key in $table.Keys) { if (-not $english.Contains($key)) { Add-Failure "$config $language.json has ""$key"", which English.json does not" } }

        $tooltip = $table['DisableBindToEmpty_Tooltip']
        $expectedPath = "plugins/$($PluginFolder[$config])/allowItems.json"
        if ($tooltip -and $tooltip -notlike "*$expectedPath*") { Add-Failure "$config $language.json DisableBindToEmpty_Tooltip does not name $expectedPath" }
    }
    if (Test-Path $gameLanguageFolder) {
        $missingGame = 0
        foreach ($gameFile in Get-ChildItem $gameLanguageFolder -Filter *.json) {
            $gameText = Read-Utf8 $gameFile.FullName
            foreach ($key in $gameKeys) {
                if ($gameText -notmatch ('"' + [regex]::Escape($key) + '"\s*:\s*"[^"]')) {
                    Add-Failure "$config the game's $($gameFile.BaseName).json has no ""$key"", which the item wheel borrows"
                    $missingGame++
                }
            }
        }
        if ($missingGame -eq 0) { Write-Pass "$config the game's own words the wheel uses ($($gameKeys -join ', ')) are in every game language" }
    }
    Write-Pass "$config $($files.Count) language files checked"
}

if ($englishByGame.Count -eq 2) {
    $sn = @($englishByGame['Subnautica'].Keys) -join ','
    $bz = @($englishByGame['BelowZero'].Keys) -join ','
    if ($sn -ne $bz) { Add-Failure 'Subnautica and Below Zero English.json have different keys (or key order)' } else { Write-Pass 'both games share one key set' }
}

# ------------------------------------------------------------------------------- release folders

foreach ($config in $Configuration) {
    Write-Section "release\$config"
    $root = Join-Path $RepoRoot "release\$config"
    $pluginDir = Join-Path $root "BepInEx\plugins\$($PluginFolder[$config])"
    $dll = Join-Path $pluginDir 'QuickSlotsPlus.dll'

    if (-not (Test-Path $dll)) { Add-Failure "$dll is missing; build $config first"; continue }

    foreach ($file in Get-ChildItem $pluginDir -Recurse -File) {
        $relative = $file.FullName.Substring($pluginDir.Length + 1)
        if ($relative -ne 'QuickSlotsPlus.dll' -and $relative -notmatch '^Localization\\[^\\]+\.json$') {
            Add-Failure "release\$config would ship $relative; only QuickSlotsPlus.dll and Localization\*.json belong there"
        }
    }

    $bytes = [IO.File]::ReadAllBytes($dll)
    $ascii = [Text.Encoding]::ASCII.GetString($bytes)
    $utf16 = [Text.Encoding]::Unicode.GetString($bytes)
    if ($ascii.Contains('SelfTestRunner')) { Add-Failure "$dll is a self-test build (/p:SelfTest=true); rebuild without it" } else { Write-Pass 'not a self-test build' }
    if (-not ($ascii.Contains($Version) -or $utf16.Contains($Version))) { Add-Failure "$dll does not contain version $Version; rebuild" } else { Write-Pass "DLL carries version $Version" }

    $dllTime = (Get-Item $dll).LastWriteTimeUtc
    $newer = $SourceFiles + (Get-Item (Join-Path $RepoRoot 'QuickSlotsPlus.csproj')) | Where-Object { $_.LastWriteTimeUtc -gt $dllTime }
    if ($newer) { Add-Failure "$dll is older than $(@($newer | ForEach-Object { $_.Name }) -join ', '); rebuild" } else { Write-Pass 'DLL is newer than the sources' }

    $zip = $ZipPath
    if (-not $zip) { $zip = Join-Path $root ($ZipFormat[$config] -f $Version) }
    if (Test-Path $zip) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $archive = [IO.Compression.ZipFile]::OpenRead($zip)
        try {
            $entries = @($archive.Entries | Where-Object { $_.Name } | ForEach-Object { $_.FullName })
        } finally { $archive.Dispose() }
        $prefix = "BepInEx/plugins/$($PluginFolder[$config])/"
        foreach ($entry in $entries) {
            if ($entry.Contains('\')) { Add-Failure "$zip entry $entry uses backslashes" }
            if (-not $entry.StartsWith($prefix)) { Add-Failure "$zip entry $entry is outside $prefix" }
        }
        $expected = @(Get-ChildItem $pluginDir -Recurse -File | ForEach-Object { $_.FullName.Substring($root.Length + 1).Replace('\', '/') })
        $diff = Compare-Object ($expected | Sort-Object) ($entries | Sort-Object)
        if ($diff) { Add-Failure "$zip does not match release\$config ($(@($diff | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join '; '))" }
        else { Write-Pass "$(Split-Path -Leaf $zip): $($entries.Count) files, layout ok" }
    } elseif ($ZipPath) {
        Add-Failure "$ZipPath does not exist"
    } else {
        Write-Pass "no $(Split-Path -Leaf $zip) yet (Package-Release.ps1 checks it once made)"
    }
}

# --------------------------------------------------------------------------------------- in game

if ($InGame) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    $project = Join-Path $RepoRoot 'QuickSlotsPlus.csproj'
    foreach ($config in $Configuration) {
        Write-Section "In game: $config self-test and tour"
        & (Join-Path $PSScriptRoot 'Game.ps1') Stop -Game $config | Out-Null
        & $msbuild $project -restore "-p:Configuration=$config" -p:SelfTest=true -nologo -v:m | Out-Null
        if ($LASTEXITCODE -ne 0) { Add-Failure "$config self-test build failed"; continue }
        & (Join-Path $PSScriptRoot 'Run-SelfTest.ps1') -Game $config -Tour
        if ($LASTEXITCODE -ne 0) { Add-Failure "$config in-game self-test failed (see its [FAIL] lines above)" }
        else { Write-Pass "$config in-game self-test and tour passed (screenshots in docs\item-wheel\tour\)" }
        & (Join-Path $PSScriptRoot 'Game.ps1') Stop -Game $config | Out-Null
        # Back to the normal build in the game folder.
        & $msbuild $project -restore "-p:Configuration=$config" -nologo -v:m | Out-Null
        if ($LASTEXITCODE -ne 0) { Add-Failure "$config normal build failed after the self-test" }
    }
}

# --------------------------------------------------------------------------------------- summary

Write-Host ''
if ($script:Failures.Count -gt 0) {
    Write-Host "$($script:Failures.Count) check(s) failed, $($script:Warnings.Count) warning(s)." -ForegroundColor Red
    Write-Host 'Then run the in-game checklist in TESTING.md.'
    exit 1
}
Write-Host "All automated checks passed ($($script:Warnings.Count) warning(s)). Now run the in-game checklist in TESTING.md." -ForegroundColor Green
exit 0
