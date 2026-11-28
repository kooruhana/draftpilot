param([Parameter(Mandatory)][string]$AssetDirectory)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# Input: Data Dragon champion.json, its named sprite sheets, and default splashes as <numeric id>.jpg.
$assets = (Resolve-Path -LiteralPath $AssetDirectory).Path
$heroes = (Get-Content -Raw -Encoding utf8 (Join-Path $assets 'champion.json') | ConvertFrom-Json).data.PSObject.Properties.Value
$target = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\ChampionArt.resources'
$temp = "$target.$([Guid]::NewGuid().ToString('N')).tmp"
$sheets = @{}

function Add-Picture($writer, $name, $image, $bounds, $width, $height) {
    $result = [Drawing.Bitmap]::new($width, $height)
    $graphics = [Drawing.Graphics]::FromImage($result)
    $stream = [IO.MemoryStream]::new()
    try {
        $graphics.InterpolationMode = 'HighQualityBicubic'
        $graphics.DrawImage($image, [Drawing.Rectangle]::new(0, 0, $width, $height), $bounds, [Drawing.GraphicsUnit]::Pixel)
        $result.Save($stream, [Drawing.Imaging.ImageFormat]::Jpeg)
        $writer.AddResource($name, [byte[]]$stream.ToArray())
    } finally {
        $stream.Dispose()
        $graphics.Dispose()
        $result.Dispose()
    }
}

try {
    $writer = [Resources.ResourceWriter]::new($temp)
    try {
        foreach ($hero in $heroes) {
            $sprite = $hero.image
            if (!$sheets.ContainsKey($sprite.sprite)) {
                $sheets[$sprite.sprite] = [Drawing.Image]::FromFile((Join-Path $assets $sprite.sprite))
            }
            $face = [Drawing.Rectangle]::new($sprite.x, $sprite.y, $sprite.w, $sprite.h)
            Add-Picture $writer ('face' + $hero.key) $sheets[$sprite.sprite] $face 48 48
            $splash = [Drawing.Image]::FromFile((Join-Path $assets ($hero.key + '.jpg')))
            try {
                $height = [int]($splash.Width * 94 / 640)
                $top = [int](($splash.Height - $height) * 0.15)
                $crop = [Drawing.Rectangle]::new(0, $top, $splash.Width, $height)
                Add-Picture $writer ('banner' + $hero.key) $splash $crop 640 94
            } finally { $splash.Dispose() }
        }
    } finally { $writer.Dispose() }
    Move-Item -LiteralPath $temp -Destination $target -Force
} finally {
    foreach ($sheet in $sheets.Values) { $sheet.Dispose() }
    if (Test-Path -LiteralPath $temp) { [IO.File]::Delete($temp) }
}
