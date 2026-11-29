# Generates the installer dialog bitmaps (WiX UI sizes): banner.bmp 493x58, dialog.bmp 493x312.
param([string]$OutDir = $PSScriptRoot, [string]$Icon = (Join-Path $PSScriptRoot "..\DicomFlow\Assets\DicomFlow.ico"))

Add-Type -AssemblyName System.Drawing
$blue1 = [System.Drawing.Color]::FromArgb(0, 120, 215); $blue2 = [System.Drawing.Color]::FromArgb(0, 60, 130)
$ico = New-Object System.Drawing.Icon ((Resolve-Path $Icon).Path), 48, 48
$icoBig = New-Object System.Drawing.Icon ((Resolve-Path $Icon).Path), 128, 128

# Banner (top of inner dialogs): white, icon on the right
$b = New-Object System.Drawing.Bitmap 493, 58
$g = [System.Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::White)
$g.DrawIcon($ico, (New-Object System.Drawing.Rectangle 432, 5, 48, 48))
$b.Save((Join-Path $OutDir "banner.bmp"), [System.Drawing.Imaging.ImageFormat]::Bmp); $g.Dispose(); $b.Dispose()

# Dialog (welcome / finish): blue panel on the left 164 px, white on the right
$d = New-Object System.Drawing.Bitmap 493, 312
$g = [System.Drawing.Graphics]::FromImage($d); $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
$g.Clear([System.Drawing.Color]::White)
$panel = New-Object System.Drawing.Rectangle 0, 0, 164, 312
$g.FillRectangle((New-Object System.Drawing.Drawing2D.LinearGradientBrush $panel, $blue1, $blue2, 90), $panel)
$g.DrawIcon($icoBig, (New-Object System.Drawing.Rectangle 18, 40, 128, 128))
$fmt = New-Object System.Drawing.StringFormat; $fmt.Alignment = 'Center'
$g.DrawString("Dicom Flow", (New-Object System.Drawing.Font 'Segoe UI Semibold', 15), [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF 0, 190, 164, 30), $fmt)
$g.DrawString("Developed by SP", (New-Object System.Drawing.Font 'Segoe UI', 9), [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF 0, 222, 164, 20), $fmt)
$d.Save((Join-Path $OutDir "dialog.bmp"), [System.Drawing.Imaging.ImageFormat]::Bmp); $g.Dispose(); $d.Dispose()
"Installer art written to $OutDir"
