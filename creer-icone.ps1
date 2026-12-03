# Dessine l'icône de Share Everything et l'écrit dans icone.ico, en plusieurs tailles.
# Même famille que Download, Compress, Convert, Clean, Record et Transcribe Everything : carré graphite, filet d'un
# pixel, signe blanc à angles vifs, un seul ambre. Le signe, choisi par Dorian le 03/12/2026 : un avion en papier,
# l'aile blanche et le pli ambre. La page du téléphone dessine le même signe (Page.cs).
# À relancer seulement si on veut changer le dessin.  pwsh -File creer-icone.ps1 [-Apercu fichier.png]
param([string]$Apercu)
Add-Type -AssemblyName System.Drawing

$graphite = [System.Drawing.Color]::FromArgb(255, 20, 20, 20)
$ambre = [System.Drawing.Color]::FromArgb(255, 255, 176, 0)

# Le dessin en 16 pixels, posé pixel par pixel (sans lissage, un trait réduit bave à cette taille).
function New-ImagePng16 {
    $image = [System.Drawing.Bitmap]::new(16, 16)
    $g = [System.Drawing.Graphics]::FromImage($image)
    $g.SmoothingMode = 'None'
    $g.Clear($graphite)
    $blanc = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)
    $or = [System.Drawing.SolidBrush]::new($ambre)
    # L'aile, puis le pli, rangée par rangée : [rangée, première colonne, largeur].
    $aile = @(@(2,12,2), @(3,10,4), @(4,8,5), @(5,6,6), @(6,4,7), @(7,2,8), @(8,4,5), @(9,6,2))
    $pli  = @(@(4,13,1), @(5,12,1), @(6,11,1), @(7,10,1), @(8,9,2), @(9,8,2), @(10,8,2), @(11,8,1), @(12,8,1))
    foreach ($r in $aile) { $g.FillRectangle($blanc, $r[1], $r[0], $r[2], 1) }
    foreach ($r in $pli) { $g.FillRectangle($or, $r[1], $r[0], $r[2], 1) }
    $g.Dispose()
    $flux = [System.IO.MemoryStream]::new()
    $image.Save($flux, [System.Drawing.Imaging.ImageFormat]::Png)
    $image.Dispose()
    return , $flux.ToArray()
}

function New-ImagePng([int]$taille) {
    if ($taille -eq 16) { return , (New-ImagePng16) }
    $image = [System.Drawing.Bitmap]::new($taille, $taille)
    $g = [System.Drawing.Graphics]::FromImage($image)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $u = $taille / 64.0   # grille de 64

    # Fond graphite aux angles presque nets, et le filet des fenêtres
    $rayon = 3 * $u
    $bord = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $c = $taille - 2 * $rayon
    $bord.AddArc(0, 0, 2 * $rayon, 2 * $rayon, 180, 90)
    $bord.AddArc($c, 0, 2 * $rayon, 2 * $rayon, 270, 90)
    $bord.AddArc($c, $c, 2 * $rayon, 2 * $rayon, 0, 90)
    $bord.AddArc(0, $c, 2 * $rayon, 2 * $rayon, 90, 90)
    $bord.CloseFigure()
    $g.FillPath([System.Drawing.SolidBrush]::new($graphite), $bord)
    $g.DrawPath([System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(255, 58, 58, 58), 1), $bord)

    # L'avion file vers le haut à droite : l'aile (blanche) et le pli qui descend sous elle (ambre).
    function Face($pinceau, [double[]]$xy) {
        $points = for ($i = 0; $i -lt $xy.Count; $i += 2) { [System.Drawing.PointF]::new($xy[$i] * $u, $xy[$i + 1] * $u) }
        $g.FillPolygon($pinceau, [System.Drawing.PointF[]]$points)
    }
    Face ([System.Drawing.SolidBrush]::new([System.Drawing.Color]::White)) @(56,8, 8,30, 25,37)
    Face ([System.Drawing.SolidBrush]::new($ambre)) @(56,8, 25,37, 32,56)


    $g.Dispose()
    $flux = [System.IO.MemoryStream]::new()
    $image.Save($flux, [System.Drawing.Imaging.ImageFormat]::Png)
    $image.Dispose()
    return , $flux.ToArray()
}

if ($Apercu) {
    $planche = [System.Drawing.Bitmap]::new(520, 280)
    $g = [System.Drawing.Graphics]::FromImage($planche)
    $g.Clear([System.Drawing.Color]::FromArgb(255, 60, 60, 60))
    $x = 12
    foreach ($t in 256, 64, 48, 32, 24, 16) {
        $img = [System.Drawing.Image]::FromStream([System.IO.MemoryStream]::new((New-ImagePng $t)))
        $g.DrawImage($img, $x, 12, $t, $t); $x += $t + 12; $img.Dispose()
    }
    $g.Dispose(); $planche.Save($Apercu, [System.Drawing.Imaging.ImageFormat]::Png); $planche.Dispose()
    "Aperçu écrit : $Apercu"
    return
}

$tailles = 16, 24, 32, 48, 64, 256
$images = foreach ($t in $tailles) { , (New-ImagePng $t) }
$sortie = [System.IO.MemoryStream]::new()
$w = [System.IO.BinaryWriter]::new($sortie)
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$tailles.Count)
$position = 6 + 16 * $tailles.Count
for ($i = 0; $i -lt $tailles.Count; $i++) {
    $octet = if ($tailles[$i] -ge 256) { 0 } else { $tailles[$i] }
    $w.Write([byte]$octet); $w.Write([byte]$octet); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$position)
    $position += $images[$i].Length
}
foreach ($image in $images) { $w.Write($image) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'icone.ico'), $sortie.ToArray())
"icone.ico écrit, $($sortie.Length) octets"
