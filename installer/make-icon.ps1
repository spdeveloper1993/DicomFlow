# Dicom Flow application icon.
#   Blue gradient tile, a stack of three image slices (DICOM series) with a stylised CT cross-section on the
#   front slice, and a green "send" badge with an upload arrow (images flowing to the PACS).
# Every size is drawn natively from the same vector geometry (256-unit design grid), so small sizes stay sharp.
#
# Outputs:
#   DicomFlow\Assets\DicomFlow.ico        16, 20, 24, 32, 40, 48, 64, 128, 256 px (DIB < 256, PNG at 256)
#   DicomFlow\Assets\DicomFlow-256.png
#   DicomFlow\Assets\DicomFlow-1024.png   (documents, website, presentations)
param(
    [string]$AssetsDir = (Join-Path $PSScriptRoot "..\DicomFlow\Assets"),
    [string]$PreviewPath
)

Add-Type -AssemblyName System.Drawing
$C = [System.Drawing.Color]

function RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); return $p
}

function Draw-Icon([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.CompositingQuality = 'HighQuality'
    $g.Clear($C::Transparent)
    $k = $size / 256.0
    $g.ScaleTransform($k, $k)
    $small = $size -le 24     # simplified artwork for tiny sizes
    $tiny = $size -le 16

    # --- tile: rounded square, sky-blue -> deep-blue diagonal gradient
    $m = if ($small) { 4 } else { 8 }
    $tile = RoundRect $m $m (256 - 2 * $m) (256 - 2 * $m) 52
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 256, 256), ($C::FromArgb(14, 165, 233)), ($C::FromArgb(30, 64, 175))
    $g.FillPath($grad, $tile)
    if (-not $small) {
        # soft top highlight
        $hl = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 8), (New-Object System.Drawing.PointF 0, 130), ($C::FromArgb(50, 255, 255, 255)), ($C::FromArgb(0, 255, 255, 255))
        $g.FillPath($hl, (RoundRect $m $m (256 - 2 * $m) 120 52))
    }

    # --- stack of slices (back -> front)
    if ($tiny) {
        $slices = @(@{ X = 36; Y = 36; A = 120 }, @{ X = 62; Y = 62; A = 255 })
        $sz = 124
    } else {
        $slices = @(@{ X = 30; Y = 30; A = 75 }, @{ X = 50; Y = 50; A = 145 }, @{ X = 70; Y = 70; A = 255 })
        $sz = 114
    }
    foreach ($s in $slices) {
        $path = RoundRect $s.X $s.Y $sz $sz 18
        $g.FillPath((New-Object System.Drawing.SolidBrush ($C::FromArgb($s.A, 255, 255, 255))), $path)
    }

    # --- CT cross-section on the front slice (body outline, organ, spine)
    $f = $slices[-1]; $cx = $f.X + $sz / 2; $cy = $f.Y + $sz / 2
    # Axial chest CT look: grey body, dark lungs, white spine (as on a real CT image)
    $body = $C::FromArgb(100, 116, 139); $lung = $C::FromArgb(15, 23, 42); $bone = $C::FromArgb(248, 250, 252)
    if ($tiny) {
        # 16-20 px: no anatomy, just the slice
    } elseif ($small) {
        $g.FillEllipse((New-Object System.Drawing.SolidBrush $body), $cx - 40, $cy - 30, 80, 60)
        $g.FillEllipse((New-Object System.Drawing.SolidBrush $lung), $cx - 30, $cy - 20, 24, 36)
        $g.FillEllipse((New-Object System.Drawing.SolidBrush $lung), $cx + 6, $cy - 20, 24, 36)
    } else {
        $g.FillEllipse((New-Object System.Drawing.SolidBrush $body), $cx - 46, $cy - 31, 92, 62)          # body
        foreach ($side in -1, 1) {                                                                         # lungs, tilted outward
            $lp = New-Object System.Drawing.Drawing2D.GraphicsPath
            $lx = $cx + $side * 20
            $lp.AddEllipse($lx - 14, $cy - 22, 28, 42)
            $mx = New-Object System.Drawing.Drawing2D.Matrix
            $mx.RotateAt(-14 * $side, (New-Object System.Drawing.PointF $lx, ($cy - 1)))
            $lp.Transform($mx)
            $g.FillPath((New-Object System.Drawing.SolidBrush $lung), $lp)
        }
        $g.FillEllipse((New-Object System.Drawing.SolidBrush ($C::FromArgb(148, 163, 184))), $cx - 9, $cy - 12, 16, 22) # heart / mediastinum
        $g.FillEllipse((New-Object System.Drawing.SolidBrush $bone), $cx - 7, $cy + 15, 14, 11)            # vertebra
    }

    # --- green "send" badge with upload arrow (bottom-right), ringed with tile colour for separation
    $bx = if ($small) { 186 } else { 192 }; $by = $bx; $br = if ($small) { 56 } else { 46 }
    $ring = if ($small) { 8 } else { 8 }
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ($C::FromArgb(30, 64, 175))), $bx - $br - $ring, $by - $br - $ring, 2 * ($br + $ring), 2 * ($br + $ring))
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, ($by - $br)), (New-Object System.Drawing.PointF 0, ($by + $br)), ($C::FromArgb(74, 222, 128)), ($C::FromArgb(22, 163, 74))
    $g.FillEllipse($bg, $bx - $br, $by - $br, 2 * $br, 2 * $br)
    $a = $br / 54.0
    $arrow = New-Object System.Drawing.Drawing2D.GraphicsPath
    $pts = @(
        (New-Object System.Drawing.PointF $bx, ($by - 32 * $a)),
        (New-Object System.Drawing.PointF ($bx + 28 * $a), ($by - 2 * $a)),
        (New-Object System.Drawing.PointF ($bx + 11 * $a), ($by - 2 * $a)),
        (New-Object System.Drawing.PointF ($bx + 11 * $a), ($by + 30 * $a)),
        (New-Object System.Drawing.PointF ($bx - 11 * $a), ($by + 30 * $a)),
        (New-Object System.Drawing.PointF ($bx - 11 * $a), ($by - 2 * $a)),
        (New-Object System.Drawing.PointF ($bx - 28 * $a), ($by - 2 * $a)))
    $arrow.AddPolygon([System.Drawing.PointF[]]$pts)
    $g.FillPath([System.Drawing.Brushes]::White, $arrow)

    $g.Dispose()
    return $bmp
}

function To-Dib([System.Drawing.Bitmap]$bmp) {
    $s = $bmp.Width; $ms = New-Object System.IO.MemoryStream; $bw = New-Object System.IO.BinaryWriter $ms
    $bw.Write([UInt32]40); $bw.Write([Int32]$s); $bw.Write([Int32]($s * 2)); $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]0); $bw.Write([UInt32]0); $bw.Write([Int32]0); $bw.Write([Int32]0); $bw.Write([UInt32]0); $bw.Write([UInt32]0)
    $rect = New-Object System.Drawing.Rectangle 0, 0, $s, $s
    $data = $bmp.LockBits($rect, 'ReadOnly', [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $bytes = New-Object byte[] ($data.Stride * $s)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length); $bmp.UnlockBits($data)
    for ($y = $s - 1; $y -ge 0; $y--) { $bw.Write($bytes, $y * $data.Stride, $s * 4) }   # bottom-up BGRA
    $bw.Write((New-Object byte[] ([int]([Math]::Ceiling($s / 32.0) * 4) * $s)))         # AND mask
    $bw.Flush(); return $ms.ToArray()
}

function To-Png([System.Drawing.Bitmap]$bmp) { $ms = New-Object System.IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); return $ms.ToArray() }

New-Item -ItemType Directory -Force $AssetsDir | Out-Null
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($s in $sizes) { $b = Draw-Icon $s; if ($s -ge 256) { , (To-Png $b) } else { , (To-Dib $b) }; $b.Dispose() }

$icoPath = Join-Path $AssetsDir "DicomFlow.ico"
$fs = [System.IO.File]::Create($icoPath); $w = New-Object System.IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$images[$i].Length); $w.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write([byte[]]$img) }
$w.Close()

foreach ($s in 64, 256, 1024) { $b = Draw-Icon $s; $b.Save((Join-Path $AssetsDir "DicomFlow-$s.png"), [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose() }

if ($PreviewPath) {
    # Preview sheet: every icon size on light and dark backgrounds + the 256 px artwork
    $sheet = New-Object System.Drawing.Bitmap 760, 330
    $g = [System.Drawing.Graphics]::FromImage($sheet); $g.Clear($C::White)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ($C::FromArgb(32, 32, 32))), 0, 165, 480, 165)
    $x = 12
    foreach ($s in 16, 20, 24, 32, 48, 64, 128) {
        $ico = New-Object System.Drawing.Icon $icoPath, $s, $s
        $g.DrawIcon($ico, (New-Object System.Drawing.Rectangle $x, (150 - $s), $s, $s))
        $g.DrawIcon($ico, (New-Object System.Drawing.Rectangle $x, (315 - $s), $s, $s))
        $x += $s + 14
    }
    $big = Draw-Icon 256; $g.DrawImage($big, 490, 37, 256, 256); $big.Dispose()
    $sheet.Save($PreviewPath, [System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose()
}
"Icon written: $icoPath"
