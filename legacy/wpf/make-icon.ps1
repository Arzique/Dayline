# Draws the app icon: a day timeline with two events. Run by build.ps1 when the .ico is missing.
param([Parameter(Mandatory)][string]$Out)

Add-Type -AssemblyName System.Drawing

function New-Frame([int]$s) {
    $bmp = New-Object Drawing.Bitmap $s, $s, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([Drawing.Color]::Transparent)

    $r = [Math]::Max(2, $s * 0.22)
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $d = $r * 2; $e = $s - 0.5
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($e - $d, 0, $d, $d, 270, 90)
    $path.AddArc($e - $d, $e - $d, $d, $d, 0, 90)
    $path.AddArc(0, $e - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(37, 99, 201))), $path)

    $white = New-Object Drawing.SolidBrush ([Drawing.Color]::White)
    $soft = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(190, 255, 255, 255))
    $bar = [Math]::Max(2, [Math]::Round($s * 0.13))
    $g.FillRectangle($white, [float]($s * 0.24), [float]($s * 0.20), [float]$bar, [float]($s * 0.60))
    $g.FillRectangle($white, [float]($s * 0.24 + $bar + $s * 0.08), [float]($s * 0.28), [float]($s * 0.40), [float]$bar)
    $g.FillRectangle($soft, [float]($s * 0.24 + $bar + $s * 0.08), [float]($s * 0.72 - $bar), [float]($s * 0.28), [float]$bar)
    $g.Dispose()
    return ,$bmp
}

function Get-DibBytes([Drawing.Bitmap]$bmp) {
    $s = $bmp.Width
    $rect = New-Object Drawing.Rectangle 0, 0, $s, $s
    $data = $bmp.LockBits($rect, 'ReadOnly', [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $pixels = New-Object byte[] ($s * $s * 4)
    [Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($data)

    $ms = New-Object IO.MemoryStream
    $w = New-Object IO.BinaryWriter $ms
    $w.Write([int]40); $w.Write([int]$s); $w.Write([int]($s * 2)); $w.Write([int16]1); $w.Write([int16]32)
    $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
    for ($y = $s - 1; $y -ge 0; $y--) { $w.Write($pixels, $y * $s * 4, $s * 4) }
    $mask = New-Object byte[] ([int][Math]::Floor(($s + 31) / 32) * 4 * $s)
    $w.Write($mask)
    return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 256
$images = foreach ($s in $sizes) {
    $bmp = New-Frame $s
    if ($s -eq 256) {
        $ms = New-Object IO.MemoryStream
        $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
        , $ms.ToArray()
    } else {
        , (Get-DibBytes $bmp)
    }
}

$file = [IO.File]::Create($Out)
$w = New-Object IO.BinaryWriter $file
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $dim = if ($s -eq 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$images[$i].Length); $w.Write([int]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write([byte[]]$img) }
$w.Close()
