<#
.SYNOPSIS
    Puts the layout tour's screenshots (tools\Run-SelfTest.ps1 -Tour) side by side: one row per
    device (keyboard, controller), one column per HUD position, each cropped to its corner.
    Needs ffmpeg. Writes docs\item-wheel\<game>-hud-positions.jpg.
#>
param(
    [ValidateSet('sn', 'bz')]
    [string]$Game = 'sn'
)
$root = Split-Path $PSScriptRoot
$tour = Join-Path $root 'docs\item-wheel\tour'
$temp = Join-Path $env:TEMP 'qsp-tour-sheet'
New-Item -ItemType Directory -Force $temp | Out-Null
# 480x380 crops from a 1920x1080 shot: right, centre, left at the bottom, then left and right at the top.
$crops = [ordered]@{ BottomRight = '1440:700'; BottomCenter = '720:700'; BottomLeft = '0:700'; TopLeft = '0:0'; TopRight = '1440:0' }
$rows = @()
foreach ($device in 'keyboard', 'pad') {
    $inputs = @(); $filters = @(); $labels = ''
    $i = 0
    foreach ($position in $crops.Keys) {
        $inputs += '-i', (Join-Path $tour "$Game-$device-$position.png")
        $filters += "[$i]scale=1920:1080,crop=480:380:$($crops[$position])[c$i]"
        $labels += "[c$i]"
        $i++
    }
    $row = Join-Path $temp "$device.png"
    ffmpeg -loglevel error -y @inputs -filter_complex (($filters -join ';') + ";$($labels)hstack=5") $row
    $rows += $row
}
$out = Join-Path $root "docs\item-wheel\$Game-hud-positions.jpg"
ffmpeg -loglevel error -y -i $rows[0] -i $rows[1] -filter_complex vstack -q:v 3 $out
$out
