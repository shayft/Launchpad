# Draws Launchpad's icons into this folder: a 3 x 3 grid of white rounded squares on a purple rounded square
# (AppIcon.ico, for the app, its shortcuts and the taskbar), and the same grid alone for the tray, dark for a
# light taskbar (TrayDark.ico) and white for a dark one (TrayLight.ico). Each size is drawn on whole pixels,
# so the small ones stay sharp. Run it once; the .ico files are kept in git. Also writes icons-preview.png
# in the scratch folder given, for looking at every size on light and dark.
#     pwsh Assets\make-icons.ps1 [-Preview <folder>]
param([string]$Preview)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$out = $PSScriptRoot
# The design system's purple, as on the light theme: an app icon keeps one look on every background.
$purple = [System.Drawing.Color]::FromArgb(255, 0x8A, 0x3F, 0xC2)

function RoundRect([System.Drawing.Graphics]$g, $brush, [double]$x, [double]$y, [double]$w, [double]$h, [double]$r) {
  if ($r -le 0.01) { $g.FillRectangle($brush, [single]$x, [single]$y, [single]$w, [single]$h); return }
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath
  $d = [single]($r * 2)
  $p.AddArc([single]$x, [single]$y, $d, $d, 180, 90)
  $p.AddArc([single]($x + $w - 2 * $r), [single]$y, $d, $d, 270, 90)
  $p.AddArc([single]($x + $w - 2 * $r), [single]($y + $h - 2 * $r), $d, $d, 0, 90)
  $p.AddArc([single]$x, [single]($y + $h - 2 * $r), $d, $d, 90, 90)
  $p.CloseFigure()
  $g.FillPath($brush, $p)
}

# Square side and gap for a grid about $fraction of $size wide. Up to 48 px both are whole pixels and the grid
# sits on whole pixels; above that they keep their proportions exactly.
function GridFor([int]$size, [double]$fraction) {
  if ($size -gt 48) { $side = $size * $fraction; $s = $side / (3 + 2 * 0.3); return @{ S = $s; G = 0.3 * $s; At = ($size - $side) / 2 } }
  $best = $null; $score = 1e9
  for ($s = 2; $s -le $size / 3; $s++) {
    # Gaps of one pixel look cramped from 24 px up.
    for ($gap = $(if ($size -ge 24) { 2 } else { 1 }); $gap -le [Math]::Max(2, [int]($s * 0.6)); $gap++) {
      $total = 3 * $s + 2 * $gap
      if ((($size - $total) % 2) -ne 0) { continue }
      $ratio = $gap / $s
      $cost = [Math]::Abs($total - $fraction * $size) + 8 * [Math]::Abs($ratio - 0.3)
      if ($cost -lt $score) { $score = $cost; $best = @{ S = $s; G = $gap; At = ($size - $total) / 2 } }
    }
  }
  return $best
}

function DrawGrid([System.Drawing.Graphics]$g, [int]$size, [double]$fraction, $brush) {
  $grid = GridFor $size $fraction
  $r = if ($grid.S -ge 4) { $grid.S * 0.28 } else { 0 }
  for ($row = 0; $row -lt 3; $row++) {
    for ($col = 0; $col -lt 3; $col++) {
      RoundRect $g $brush ($grid.At + $col * ($grid.S + $grid.G)) ($grid.At + $row * ($grid.S + $grid.G)) $grid.S $grid.S $r
    }
  }
}

function NewBitmap([int]$size) {
  $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'
  $g.PixelOffsetMode = 'Half'
  $g.Clear([System.Drawing.Color]::Transparent)
  return @($bmp, $g)
}

function AppIcon([int]$size) {
  $bmp, $g = NewBitmap $size
  # The tile: a rounded square nearly the whole size, its corners 22% of its side.
  $inset = if ($size -le 24) { 0 } else { $size / 32 }
  $side = $size - 2 * $inset
  RoundRect $g (New-Object System.Drawing.SolidBrush $purple) $inset $inset $side $side ($side * 0.22)
  DrawGrid $g $size 0.56 ([System.Drawing.Brushes]::White)
  $g.Dispose()
  return $bmp
}

function TrayIcon([int]$size, [System.Drawing.Color]$ink) {
  $bmp, $g = NewBitmap $size
  DrawGrid $g $size 0.88 (New-Object System.Drawing.SolidBrush $ink)
  $g.Dispose()
  return $bmp
}

# An .ico file: a short header, one 16-byte entry per size, then each picture as a PNG.
function WriteIco([string]$file, [System.Drawing.Bitmap[]]$images) {
  $pngs = foreach ($b in $images) { $m = New-Object System.IO.MemoryStream; $b.Save($m, [System.Drawing.Imaging.ImageFormat]::Png); , $m.ToArray() }
  $f = New-Object System.IO.MemoryStream
  $w = New-Object System.IO.BinaryWriter $f
  $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$images.Count)
  $offset = 6 + 16 * $images.Count
  for ($i = 0; $i -lt $images.Count; $i++) {
    $n = $images[$i].Width
    $w.Write([byte]($(if ($n -ge 256) { 0 } else { $n }))); $w.Write([byte]($(if ($n -ge 256) { 0 } else { $n })))
    $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
  }
  foreach ($p in $pngs) { $w.Write($p) }
  $w.Flush()
  [System.IO.File]::WriteAllBytes($file, $f.ToArray())
}

$appSizes = 16, 20, 24, 32, 40, 48, 64, 256
$traySizes = 16, 20, 24, 32, 40, 48
$app = foreach ($n in $appSizes) { AppIcon $n }
WriteIco (Join-Path $out 'AppIcon.ico') $app
$dark = [System.Drawing.Color]::FromArgb(255, 26, 26, 26)
WriteIco (Join-Path $out 'TrayDark.ico') @(foreach ($n in $traySizes) { TrayIcon $n $dark })
WriteIco (Join-Path $out 'TrayLight.ico') @(foreach ($n in $traySizes) { TrayIcon $n ([System.Drawing.Color]::White) })

if ($Preview) {
  # Every size at its real pixels on light and dark, the small ones again at 4x, and the tray icons.
  $sheet = New-Object System.Drawing.Bitmap 1120, 640
  $g = [System.Drawing.Graphics]::FromImage($sheet)
  $g.InterpolationMode = 'NearestNeighbor'
  $g.PixelOffsetMode = 'Half'
  $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 243, 243, 243))), 0, 0, 1120, 320)
  $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 32, 32, 32))), 0, 320, 1120, 320)
  foreach ($band in 0, 320) {
    $x = 16
    foreach ($b in $app) { if ($b.Width -lt 256) { $g.DrawImage($b, $x, $band + 16, $b.Width, $b.Height); $x += $b.Width + 14 } }
    $g.DrawImage($app[-1], 840, $band + 32, 256, 256)
    $x = 16
    foreach ($n in 16, 20, 24, 32) { $b = AppIcon $n; $g.DrawImage($b, $x, $band + 110, $n * 4, $n * 4); $x += $n * 4 + 16 }
    $x = 440
    $ink = if ($band -eq 0) { $dark } else { [System.Drawing.Color]::White }
    foreach ($n in $traySizes) { $t = TrayIcon $n $ink; $g.DrawImage($t, $x, $band + 16, $n, $n); $x += $n + 12 }
  }
  $g.Dispose()
  $sheet.Save((Join-Path $Preview 'icons-preview.png'))
}
"wrote AppIcon.ico, TrayDark.ico, TrayLight.ico"
