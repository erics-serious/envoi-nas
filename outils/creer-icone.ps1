# Dessine l'icône de l'appli (dossier blanc avec flèche, sur fond bleu) et l'enregistre en .ico multi-tailles.
param([string]$Sortie = "$PSScriptRoot\..\src\EnvoiNAS\app.ico")
Add-Type -AssemblyName System.Drawing

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); $p
}

function New-IconPng([int]$s) {
    $bmp = [System.Drawing.Bitmap]::new($s, $s)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $k = $s / 256.0
    # Fond : carré arrondi dégradé bleu
    $bg = New-RoundRect (8*$k) (8*$k) (240*$k) (240*$k) (52*$k)
    $brush = [System.Drawing.Drawing2D.LinearGradientBrush]::new([System.Drawing.PointF]::new(0, 0), [System.Drawing.PointF]::new($s, $s),
        [System.Drawing.Color]::FromArgb(255, 59, 130, 246), [System.Drawing.Color]::FromArgb(255, 29, 78, 216))
    $g.FillPath($brush, $bg)
    # Dossier blanc
    $white = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
    $tab = New-RoundRect (44*$k) (62*$k) (80*$k) (40*$k) (12*$k)
    $g.FillPath([System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 219, 234, 254)), $tab)
    $body = New-RoundRect (44*$k) (82*$k) (168*$k) (120*$k) (16*$k)
    $g.FillPath($white, $body)
    # Flèche vers le haut (bleue) dans le dossier
    $blue = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 37, 99, 235))
    $pts = @(
        [System.Drawing.PointF]::new(128*$k, 100*$k), [System.Drawing.PointF]::new(172*$k, 146*$k),
        [System.Drawing.PointF]::new(146*$k, 146*$k), [System.Drawing.PointF]::new(146*$k, 184*$k),
        [System.Drawing.PointF]::new(110*$k, 184*$k), [System.Drawing.PointF]::new(110*$k, 146*$k),
        [System.Drawing.PointF]::new(84*$k, 146*$k))
    $g.FillPolygon($blue, $pts)
    $g.Dispose()
    $ms = [System.IO.MemoryStream]::new()
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}

$tailles = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($t in $tailles) { , (New-IconPng $t) }
$out = [System.IO.MemoryStream]::new()
$w = [System.IO.BinaryWriter]::new($out)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$tailles.Count)
$offset = 6 + 16 * $tailles.Count
for ($i = 0; $i -lt $tailles.Count; $i++) {
    $t = $tailles[$i]; $len = $images[$i].Length
    $w.Write([byte]($t % 256)); $w.Write([byte]($t % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$len); $w.Write([uint32]$offset)
    $offset += $len
}
foreach ($img in $images) { $w.Write($img) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Resolve-Path -LiteralPath (Split-Path $Sortie)).Path + "\" + (Split-Path $Sortie -Leaf), $out.ToArray())
[System.IO.File]::WriteAllBytes("$PSScriptRoot\icone-apercu.png", (New-IconPng 256))
"Icône écrite : $Sortie"
