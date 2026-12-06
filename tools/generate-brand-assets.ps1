$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$brandingDir = Join-Path $repoRoot "ServerPickerX\Assets\branding"
$linuxDir = Join-Path $brandingDir "linux"
$docsBrandDir = Join-Path $repoRoot "docs\branding"
$edgePath = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"

if (-not (Test-Path $edgePath)) {
    throw "Microsoft Edge headless renderer not found at $edgePath"
}

$tempWork = Join-Path ([System.IO.Path]::GetTempPath()) "spplus_assetgen_$([System.Diagnostics.Process]::GetCurrentProcess().Id)"
New-Item -ItemType Directory -Force $tempWork | Out-Null

function Render-SvgToPng {
    param(
        [string]$SvgPath,
        [string]$OutPngPath,
        [int]$Width,
        [int]$Height
    )

    $outDir = Split-Path -Parent $OutPngPath
    if (-not (Test-Path $outDir)) {
        New-Item -ItemType Directory -Force $outDir | Out-Null
    }

    $svgText = [System.IO.File]::ReadAllText((Resolve-Path $SvgPath).Path, [System.Text.Encoding]::UTF8)
    $rootMatch = [regex]::Match($svgText, '<svg\b[^>]*>')
    if (-not $rootMatch.Success) {
        throw "Invalid SVG root in $SvgPath"
    }
    $newRoot = $rootMatch.Value -replace '\swidth="[^"]*"', '' -replace '\sheight="[^"]*"', ''
    $newRoot = $newRoot -replace '^<svg', "<svg style=`"display:block;width:100vw;height:100vh;`""
    $svgInline = $svgText.Substring(0, $rootMatch.Index) + $newRoot + $svgText.Substring($rootMatch.Index + $rootMatch.Length)

    $html = "<!DOCTYPE html><html style='margin:0;padding:0;width:100%;height:100%;overflow:hidden;background:transparent;'><head><meta charset='utf-8'></head><body style='margin:0;padding:0;width:100%;height:100%;overflow:hidden;background:transparent;'>$svgInline</body></html>"

    $htmlPath = Join-Path $tempWork ("render_" + [guid]::NewGuid().ToString("N") + ".html")
    [System.IO.File]::WriteAllText($htmlPath, $html, [System.Text.UTF8Encoding]::new($false))
    $edgeProfile = Join-Path $tempWork "edge_profile"

    if ($Width -eq $Height -and $Width -le 256) {
        # Always rasterize at 512x512 (above Win32 minimum window width) and downsample cleanly
        $hiPath = Join-Path $tempWork ("hi_512_" + [guid]::NewGuid().ToString("N") + ".png")
        & $edgePath --headless=new --disable-gpu --hide-scrollbars --virtual-time-budget=250 --user-data-dir="$edgeProfile" --force-device-scale-factor=1 --default-background-color=00000000 --window-size="512,512" --screenshot="$hiPath" "$htmlPath" | Out-Null
        if (-not (Test-Path $hiPath)) {
            throw "Failed 512x512 rasterization for $SvgPath"
        }
        Add-Type -AssemblyName System.Drawing
        $srcBmp = [System.Drawing.Bitmap]::FromFile($hiPath)
        $dstBmp = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($dstBmp)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.DrawImage($srcBmp, 0, 0, $Width, $Height)
        $g.Dispose()
        $srcBmp.Dispose()
        $dstBmp.Save($OutPngPath, [System.Drawing.Imaging.ImageFormat]::Png)
        $dstBmp.Dispose()
    }
    else {
        & $edgePath --headless=new --disable-gpu --hide-scrollbars --virtual-time-budget=250 --user-data-dir="$edgeProfile" --force-device-scale-factor=1 --default-background-color=00000000 --window-size="$Width,$Height" --screenshot="$OutPngPath" "$htmlPath" | Out-Null
    }

    if (-not (Test-Path $OutPngPath)) {
        throw "Failed to render $OutPngPath from $SvgPath"
    }
}

function Build-MultiResIco {
    param(
        [string[]]$PngPaths,
        [int[]]$Sizes,
        [string]$OutIcoPath
    )

    $count = $PngPaths.Length
    $fs = [System.IO.File]::Create($OutIcoPath)
    $bw = New-Object System.IO.BinaryWriter($fs)

    try {
        # ICONDIR (6 bytes)
        $bw.Write([uint16]0)
        $bw.Write([uint16]1) # Type = 1 (ICO)
        $bw.Write([uint16]$count)

        $payloads = @()
        foreach ($p in $PngPaths) {
            $payloads += ,([System.IO.File]::ReadAllBytes($p))
        }

        $offset = 6 + (16 * $count)
        for ($i = 0; $i -lt $count; $i++) {
            $sz = $Sizes[$i]
            $bytes = $payloads[$i]
            [byte]$wByte = if ($sz -ge 256) { 0 } else { [byte]$sz }
            [byte]$hByte = if ($sz -ge 256) { 0 } else { [byte]$sz }

            $bw.Write($wByte)            # bWidth
            $bw.Write($hByte)            # bHeight
            $bw.Write([byte]0)           # bColorCount
            $bw.Write([byte]0)           # bReserved
            $bw.Write([uint16]1)         # wPlanes
            $bw.Write([uint16]32)        # wBitCount
            $bw.Write([uint32]$bytes.Length)
            $bw.Write([uint32]$offset)

            $offset += $bytes.Length
        }

        foreach ($bytes in $payloads) {
            $bw.Write($bytes)
        }
    }
    finally {
        $bw.Dispose()
        $fs.Dispose()
    }
}

try {
    Write-Output "Rendering primary logos and app icons..."
    Render-SvgToPng (Join-Path $brandingDir "logo.svg") (Join-Path $brandingDir "logo.png") 1024 1024
    Render-SvgToPng (Join-Path $brandingDir "app-icon.svg") (Join-Path $brandingDir "app-icon.png") 512 512
    Render-SvgToPng (Join-Path $brandingDir "app-icon.svg") (Join-Path $docsBrandDir "project-avatar.png") 512 512

    Write-Output "Rendering multi-resolution app-icon.ico frames..."
    $icoSizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
    $icoFrames = @()
    foreach ($sz in $icoSizes) {
        $srcSvg = if ($sz -le 32) { Join-Path $brandingDir "app-icon-small.svg" } else { Join-Path $brandingDir "app-icon.svg" }
        $framePng = Join-Path $tempWork "app_${sz}.png"
        Render-SvgToPng $srcSvg $framePng $sz $sz
        $icoFrames += $framePng
    }
    Build-MultiResIco -PngPaths $icoFrames -Sizes $icoSizes -OutIcoPath (Join-Path $brandingDir "app-icon.ico")

    Write-Output "Rendering tray icon variants..."
    foreach ($variant in @("tray-dark", "tray-light")) {
        $svg = Join-Path $brandingDir "$variant.svg"
        Render-SvgToPng $svg (Join-Path $brandingDir "$variant.png") 48 48
        $traySizes = @(16, 20, 24, 32, 48)
        $trayFrames = @()
        foreach ($sz in $traySizes) {
            $targetPng = if ($sz -eq 48) { Join-Path $brandingDir "$variant.png" } else { Join-Path $brandingDir "${variant}-${sz}.png" }
            Render-SvgToPng $svg $targetPng $sz $sz
            $trayFrames += $targetPng
        }
        Build-MultiResIco -PngPaths $trayFrames -Sizes $traySizes -OutIcoPath (Join-Path $brandingDir "$variant.ico")
    }

    Write-Output "Rendering Linux hicolor icons..."
    $linuxSizes = @(16, 24, 32, 48, 64, 128, 256, 512)
    foreach ($sz in $linuxSizes) {
        $srcSvg = if ($sz -le 32) { Join-Path $brandingDir "app-icon-small.svg" } else { Join-Path $linuxDir "serverpicker-plus.svg" }
        $outLinuxPng = Join-Path $linuxDir "hicolor\${sz}x${sz}\apps\serverpicker-plus.png"
        Render-SvgToPng $srcSvg $outLinuxPng $sz $sz
    }

    Write-Output "Rendering documentation & release banners..."
    Render-SvgToPng (Join-Path $docsBrandDir "README-banner.svg") (Join-Path $docsBrandDir "README-banner.png") 1600 600
    Render-SvgToPng (Join-Path $docsBrandDir "social-preview.svg") (Join-Path $docsBrandDir "social-preview.png") 1280 640
    Render-SvgToPng (Join-Path $docsBrandDir "release-banner.svg") (Join-Path $docsBrandDir "release-banner.png") 1920 1080

    Write-Output "ASSET_GENERATION_COMPLETE"
}
finally {
    if (Test-Path $tempWork) {
        Remove-Item -Recurse -Force $tempWork -ErrorAction SilentlyContinue
    }
}
