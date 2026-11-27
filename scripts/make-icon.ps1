# 从 1024×1024 源图生成多尺寸 .ico（PNG 压缩帧）与预览图
# 用法：pwsh -File scripts\make-icon.ps1
param(
    [string]$Source = "E:\soft\idm\src\SwiftDL.App\Assets\icon-source.png",
    [string]$IcoPath = "E:\soft\idm\src\SwiftDL.App\Assets\swiftdl.ico",
    [string]$PngPath = "E:\soft\idm\src\SwiftDL.App\Assets\swiftdl-256.png"
)

Add-Type -AssemblyName System.Drawing

function New-ScaledBitmap([System.Drawing.Image]$src, [int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.DrawImage($src, 0, 0, $size, $size)
    $g.Dispose()
    return $bmp
}

# 1) 裁掉源图四周的白色留白，让底板满幅
$src = [System.Drawing.Image]::FromFile($Source)
$b0 = New-Object System.Drawing.Bitmap $src.Width, $src.Height
$g0 = [System.Drawing.Graphics]::FromImage($b0)
$g0.DrawImage($src, 0, 0)
$g0.Dispose()

$minX = $src.Width; $minY = $src.Height; $maxX = 0; $maxY = 0
$step = [Math]::Max(1, [int]($src.Width / 512))
for ($y = 0; $y -lt $src.Height; $y += $step) {
    for ($x = 0; $x -lt $src.Width; $x += $step) {
        $c = $b0.GetPixel($x, $y)
        if ($c.R -lt 242 -or $c.G -lt 242 -or $c.B -lt 242) {
            if ($x -lt $minX) { $minX = $x }
            if ($x -gt $maxX) { $maxX = $x }
            if ($y -lt $minY) { $minY = $y }
            if ($y -gt $maxY) { $maxY = $y }
        }
    }
}
$b0.Dispose()

$w = $maxX - $minX; $h = $maxY - $minY
$side = [Math]::Min($w, $h)
$cx = $minX + $w / 2; $cy = $minY + $h / 2
$cropRect = New-Object System.Drawing.Rectangle ([int]($cx - $side / 2)), ([int]($cy - $side / 2)), ([int]$side), ([int]$side)

$square = New-Object System.Drawing.Bitmap 1024, 1024, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$gs = [System.Drawing.Graphics]::FromImage($square)
$gs.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$gs.DrawImage($src, (New-Object System.Drawing.Rectangle 0, 0, 1024, 1024), $cropRect, [System.Drawing.GraphicsUnit]::Pixel)
$gs.Dispose()
$src.Dispose()

Write-Output ("cropped: {0},{1} {2}x{3}" -f $cropRect.X, $cropRect.Y, $cropRect.Width, $cropRect.Height)

# 2) 各尺寸 PNG 帧 + 输出 256 PNG 预览
$sizes = @(16, 20, 24, 32, 40, 48, 64, 96, 128, 256)
$frames = @{}
foreach ($s in $sizes) {
    $bmp = New-ScaledBitmap $square $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $frames[$s] = $ms.ToArray()
    $ms.Dispose()
    $bmp.Dispose()
}
$setupBmp = New-ScaledBitmap $square 256
$setupBmp.Save($PngPath, [System.Drawing.Imaging.ImageFormat]::Png)
$setupBmp.Dispose()

# 3) 写 ICO 容器
$fs = [System.IO.File]::Create($IcoPath)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0)             # reserved
$bw.Write([UInt16]1)             # type = icon
$bw.Write([UInt16]$sizes.Count)  # count
$offset = 6 + 16 * $sizes.Count
foreach ($s in $sizes) {
    $data = $frames[$s]
    $bw.Write([Byte]($s -eq 256 ? 0 : $s))
    $bw.Write([Byte]($s -eq 256 ? 0 : $s))
    $bw.Write([Byte]0)    # color count
    $bw.Write([Byte]0)    # reserved
    $bw.Write([UInt16]1)  # planes
    $bw.Write([UInt16]32) # bpp
    $bw.Write([UInt32]$data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($s in $sizes) { $bw.Write($frames[$s]) }
$bw.Flush(); $bw.Close(); $fs.Close()
$square.Dispose()

Write-Output ("ico: {0} ({1} bytes)" -f $IcoPath, (Get-Item $IcoPath).Length)
