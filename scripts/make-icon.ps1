# Draws NetDeck's icon (a blue rounded square with three linked devices, one warm) as icon-256.png + a multi-size icon.ico.
param([string]$Out = (Join-Path $PSScriptRoot '..\NetDeck\Assets'))
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

function New-Frame([int]$s) {
  $bmp = New-Object System.Drawing.Bitmap $s, $s
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent)
  $f = $s / 256.0
  function RoundRect($x, $y, $w, $h, $r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc([float]$x, [float]$y, [float]($r * 2), [float]($r * 2), 180, 90)
    $p.AddArc([float]($x + $w - $r * 2), [float]$y, [float]($r * 2), [float]($r * 2), 270, 90)
    $p.AddArc([float]($x + $w - $r * 2), [float]($y + $h - $r * 2), [float]($r * 2), [float]($r * 2), 0, 90)
    $p.AddArc([float]$x, [float]($y + $h - $r * 2), [float]($r * 2), [float]($r * 2), 90, 90)
    $p.CloseFigure(); $p
  }
  $back = RoundRect (10 * $f) (10 * $f) (236 * $f) (236 * $f) (48 * $f)
  $p0 = New-Object System.Drawing.PointF 0, 0
  $p1 = New-Object System.Drawing.PointF 0, ([float](256 * $f))
  $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $p0, $p1, ([System.Drawing.Color]::FromArgb(255, 0x4C, 0xA6, 0xFF)), ([System.Drawing.Color]::FromArgb(255, 0x2B, 0x5C, 0xE8))
  $g.FillPath($grad, $back)
  # three devices: top centre, bottom left, bottom right, linked
  $pts = @(@(128, 74), @(70, 178), @(186, 178))
  $lw = if ($s -ge 32) { [float](16 * $f) } else { [float](22 * $f) }
  $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(230, 0xF2, 0xF2, 0xF7)), $lw
  $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
  $g.DrawLine($pen, [float](128 * $f), [float](74 * $f), [float](70 * $f), [float](178 * $f))
  $g.DrawLine($pen, [float](128 * $f), [float](74 * $f), [float](186 * $f), [float](178 * $f))
  $g.DrawLine($pen, [float](70 * $f), [float](178 * $f), [float](186 * $f), [float](178 * $f))
  $r = if ($s -ge 32) { 30 } else { 36 }
  $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0xF2, 0xF2, 0xF7))
  $warm = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0xFF, 0xD3, 0x6E))
  for ($i = 0; $i -lt 3; $i++) {
    $b = if ($i -eq 0) { $warm } else { $white }
    $g.FillEllipse($b, [float](($pts[$i][0] - $r) * $f), [float](($pts[$i][1] - $r) * $f), [float](2 * $r * $f), [float](2 * $r * $f))
  }
  $g.Dispose(); $bmp
}

$big = New-Frame 256; $big.Save((Join-Path $Out 'icon-256.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) { $ms = New-Object IO.MemoryStream; (New-Frame $s).Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); ,$ms.ToArray() }
$fs = [IO.File]::Create((Join-Path $Out 'icon.ico')); $w = New-Object IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $d = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
  $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32)
  $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset); $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
"icon written to $Out"
