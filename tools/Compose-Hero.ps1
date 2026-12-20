<#
.SYNOPSIS
    Joins the two halves of the README's main picture down the middle of the wheel.

.DESCRIPTION
    The left half comes from the red-grass shot with the blur backdrop and 壱-伍, the right half from
    the Lost River shot with the dark backdrop and 1-5 (both from `Run-SelfTest.ps1 -Only HeroShot`,
    in docs\screenshots\candidates\). Both have the wheel in the middle of the screen. Writes a web-sized JPEG (1920 wide, quality 85).

.EXAMPLE
    .\tools\Compose-Hero.ps1
#>
param(
    [string]$Left = 'sn-hero-blur-grassy.jpg',
    [string]$Right = 'sn-hero-dark-skeleton.jpg',
    [string]$Out = 'sn-item-wheel.jpg',
    [int]$Width = 1920,
    [long]$Quality = 85
)
$ErrorActionPreference = 'Stop'
$docs = Join-Path (Split-Path $PSScriptRoot) 'docs\screenshots'
function Resolve-Shot([string]$name) {
    foreach ($path in @($name, (Join-Path $docs $name), (Join-Path $docs "candidates\$name"))) {
        if (Test-Path $path) { return (Resolve-Path $path).Path }
    }
    throw "No such shot: $name"
}
Add-Type -AssemblyName System.Drawing
$a = [System.Drawing.Image]::FromFile((Resolve-Shot $Left))
$b = [System.Drawing.Image]::FromFile((Resolve-Shot $Right))
try {
    $height = [int]($a.Height * $Width / $a.Width)
    $bitmap = New-Object System.Drawing.Bitmap $Width, $height
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.InterpolationMode = 'HighQualityBicubic'
    $half = [int]($Width / 2)
    # Left half of $Left, right half of $Right, each scaled to the output size.
    $g.DrawImage($a, (New-Object System.Drawing.Rectangle 0, 0, $half, $height), (New-Object System.Drawing.Rectangle 0, 0, ([int]($a.Width / 2)), $a.Height), 'Pixel')
    $g.DrawImage($b, (New-Object System.Drawing.Rectangle $half, 0, ($Width - $half), $height), (New-Object System.Drawing.Rectangle ([int]($b.Width / 2)), 0, ($b.Width - [int]($b.Width / 2)), $b.Height), 'Pixel')
    $jpeg = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
    $params = New-Object System.Drawing.Imaging.EncoderParameters 1
    $params.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), $Quality
    $target = if ([IO.Path]::IsPathRooted($Out)) { $Out } else { Join-Path $docs $Out }
    $bitmap.Save($target, $jpeg, $params)
    $g.Dispose(); $bitmap.Dispose()
    "wrote $target ($([math]::Round((Get-Item $target).Length / 1KB)) KB)"
} finally {
    $a.Dispose(); $b.Dispose()
}
