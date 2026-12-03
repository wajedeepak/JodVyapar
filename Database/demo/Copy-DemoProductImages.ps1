<#
    DEV / DEMO ONLY. Draws the 8 placeholder product images (one per industry, 800 x 600 PNG, "DEMO IMAGE") at the
    storage paths DEMO_SeedBrowse.sql gives its products (products/demo/<industry>.png), so the cards show a picture.

    -RootPath: the API's FileStorage:RootPath. Default: %LOCALAPPDATA%\JodVyapar\uploads (the API's default).
    Uses the .NET drawing library that ships with Windows; nothing to install. Safe to run again (files are redrawn).
    DEMO_RemoveData.sql lists these paths among the image files to delete.
#>
param(
    [string]$RootPath = (Join-Path $env:LOCALAPPDATA 'JodVyapar\uploads')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$folder = Join-Path $RootPath 'products\demo'
New-Item -ItemType Directory -Force -Path $folder | Out-Null

# Industry slug, label, background colour (light tints that keep the dark text readable).
$industries = @(
    @('textiles', 'Textiles', '#DCE8FB'),
    @('agriculture', 'Agriculture', '#DFF1E3'),
    @('electronics', 'Electronics', '#E4E2F8'),
    @('machinery', 'Machinery', '#E3E8EE'),
    @('chemicals', 'Chemicals', '#FBE9DA'),
    @('packaging', 'Packaging', '#F4E7D3'),
    @('food-beverage', 'Food & Beverage', '#FCE3E3'),
    @('construction-materials', 'Construction Materials', '#E9E4DC')
)

foreach ($industry in $industries) {
    $slug, $label, $hex = $industry
    $bitmap = New-Object System.Drawing.Bitmap 800, 600
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.SmoothingMode = 'AntiAlias'
        $graphics.TextRenderingHint = 'AntiAliasGridFit'
        $graphics.Clear([System.Drawing.ColorTranslator]::FromHtml($hex))

        $ink = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#1F3A68'))
        $muted = New-Object System.Drawing.SolidBrush ([System.Drawing.ColorTranslator]::FromHtml('#55657E'))
        $ring = New-Object System.Drawing.Pen ([System.Drawing.ColorTranslator]::FromHtml('#1F3A68')), 6
        $center = New-Object System.Drawing.StringFormat
        $center.Alignment = 'Center'
        $center.LineAlignment = 'Center'

        # A simple emblem: a ring with the industry's initial.
        $graphics.DrawEllipse($ring, 340, 150, 120, 120)
        $initialFont = New-Object System.Drawing.Font 'Segoe UI', 54, ([System.Drawing.FontStyle]::Bold)
        $graphics.DrawString($label.Substring(0, 1), $initialFont, $ink, (New-Object System.Drawing.RectangleF 340, 150, 120, 120), $center)

        $titleFont = New-Object System.Drawing.Font 'Segoe UI', 40, ([System.Drawing.FontStyle]::Bold)
        $graphics.DrawString($label, $titleFont, $ink, (New-Object System.Drawing.RectangleF 0, 300, 800, 90), $center)

        $captionFont = New-Object System.Drawing.Font 'Segoe UI', 20
        $graphics.DrawString('DEMO IMAGE', $captionFont, $muted, (New-Object System.Drawing.RectangleF 0, 400, 800, 50), $center)

        $path = Join-Path $folder "$slug.png"
        $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

Write-Host "Drew $($industries.Count) demo product images in $folder"
