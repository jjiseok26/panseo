$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent
$frames = @()
foreach ($size in 16,20,24,32,48,64,128,256) {
    $bitmap = [Drawing.Bitmap]::new($size,$size)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.TextRenderingHint = [Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $graphics.Clear([Drawing.Color]::Transparent)
    $radius = [single]($size * 0.43)
    $edge = [single]($size - 1)
    $path = [Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc(0,0,$radius,$radius,180,90)
    $path.AddArc($edge-$radius,0,$radius,$radius,270,90)
    $path.AddArc($edge-$radius,$edge-$radius,$radius,$radius,0,90)
    $path.AddArc(0,$edge-$radius,$radius,$radius,90,90)
    $path.CloseFigure()
    $brush = [Drawing.Drawing2D.LinearGradientBrush]::new(
        [Drawing.Point]::new(0,0),[Drawing.Point]::new($size,$size),
        [Drawing.Color]::FromArgb(105,68,205),[Drawing.Color]::FromArgb(58,35,133))
    $wordmark = [Drawing.Drawing2D.GraphicsPath]::new()
    $stream = [IO.MemoryStream]::new()
    try {
        $graphics.FillPath($brush,$path)
        $family = [Drawing.FontFamily]::new('Malgun Gothic')
        $transform = [Drawing.Drawing2D.Matrix]::new()
        $stroke = [Drawing.Pen]::new([Drawing.Color]::White,[single]($size * 0.018))
        $stroke.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
        try {
            $wordmark.AddString(([char]0xD310).ToString()+[char]0xC11C,$family,[int][Drawing.FontStyle]::Bold,100,[Drawing.PointF]::Empty,[Drawing.StringFormat]::GenericTypographic)
            $bounds = $wordmark.GetBounds()
            $letterScale = [single][Math]::Min($size * 0.80 / $bounds.Width,$size * 0.60 / $bounds.Height)
            $transform.Scale($letterScale,$letterScale)
            $transform.Translate([single](($size / $letterScale - $bounds.Width) / 2 - $bounds.X),[single](($size / $letterScale - $bounds.Height) / 2 - $bounds.Y))
            $wordmark.Transform($transform)
            $graphics.FillPath([Drawing.Brushes]::White,$wordmark)
            # Keep narrow Hangul strokes from fading at 16–24 pixels.
            if ($size -le 24) { $graphics.DrawPath($stroke,$wordmark) }
        } finally { $stroke.Dispose(); $transform.Dispose(); $family.Dispose() }
        if ($size -eq 256) { $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png) }
        else {
            # Small frames use classic DIB data for .NET Framework NotifyIcon compatibility.
            $dib = [IO.BinaryWriter]::new($stream,[Text.Encoding]::UTF8,$true)
            try {
                $maskStride = [int]([Math]::Ceiling($size / 32.0) * 4)
                $dib.Write([uint32]40); $dib.Write([int32]$size); $dib.Write([int32]($size*2))
                $dib.Write([uint16]1); $dib.Write([uint16]32); $dib.Write([uint32]0)
                $dib.Write([uint32]($size*$size*4+$maskStride*$size))
                foreach ($unused in 1..4) { $dib.Write([int32]0) }
                for ($y=$size-1; $y -ge 0; $y--) {
                    for ($x=0; $x -lt $size; $x++) {
                        $pixel = $bitmap.GetPixel($x,$y)
                        $dib.Write([byte]$pixel.B); $dib.Write([byte]$pixel.G); $dib.Write([byte]$pixel.R); $dib.Write([byte]$pixel.A)
                    }
                }
                for ($y=$size-1; $y -ge 0; $y--) {
                    $mask = [byte[]]::new($maskStride)
                    for ($x=0; $x -lt $size; $x++) {
                        if ($bitmap.GetPixel($x,$y).A -eq 0) {
                            $index = [int][Math]::Floor($x/8.0)
                            $mask[$index] = $mask[$index] -bor (128 -shr ($x % 8))
                        }
                    }
                    $dib.Write($mask)
                }
            } finally { $dib.Dispose() }
        }
        $frames += ,@{ size=$size; bytes=$stream.ToArray() }
        if ($size -eq 256) { $bitmap.Save((Join-Path $root 'app_logo.png'),[Drawing.Imaging.ImageFormat]::Png) }
    } finally { $stream.Dispose(); $wordmark.Dispose(); $brush.Dispose(); $path.Dispose(); $graphics.Dispose(); $bitmap.Dispose() }
}
$file = [IO.File]::Create((Join-Path $root 'panseo.ico'))
$writer = [IO.BinaryWriter]::new($file)
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($frame in $frames) {
        $dimension = if ($frame.size -eq 256) { 0 } else { $frame.size }
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$frame.bytes.Length); $writer.Write([uint32]$offset)
        $offset += $frame.bytes.Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame.bytes) }
} finally { $writer.Dispose() }
