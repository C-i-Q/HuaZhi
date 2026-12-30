param([Parameter(Mandatory=$true)][string]$Path)
# Multi-resolution PNG-in-ICO. Uses only the system drawing library at build time.
Add-Type -AssemblyName System.Drawing
$dimensions = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$images = @()
foreach ($n in $dimensions) {
    $bmp = [Drawing.Bitmap]::new($n, $n)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.ScaleTransform(($n / 28.0), ($n / 28.0))
    $brush = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(8,107,96))
    $box = [Drawing.Drawing2D.GraphicsPath]::new()
    $box.AddEllipse(0, 0, 28, 28)
    $box.CloseFigure()
    $g.FillPath($brush, $box)
    $pen = [Drawing.Pen]::new([Drawing.Color]::White, 2.5)
    $pen.StartCap = $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
    $g.DrawArc($pen, 6, 6, 14, 14, 180, 90)
    $g.DrawArc($pen, 8, 8, 14, 14, 0, 90)
    $pen.Color = [Drawing.Color]::FromArgb(159,241,217)
    $g.DrawLine($pen, 10, 18, 18, 10)
    $stream = [IO.MemoryStream]::new()
    $bmp.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
    $images += ,$stream.ToArray()
    foreach ($item in $stream, $pen, $box, $brush, $g, $bmp) { $item.Dispose() }
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create($Path))
try {
    foreach ($v in 0, 1, $dimensions.Length) { $writer.Write([uint16]$v) }
    $offset = 6 + 16 * $dimensions.Length
    for ($i = 0; $i -lt $dimensions.Length; $i++) {
        $size = $dimensions[$i] % 256
        foreach ($v in $size, $size, 0, 0) { $writer.Write([byte]$v) }
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([int]$images[$i].Length)
        $writer.Write([int]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $writer.Write([byte[]]$image) }
} finally { $writer.Dispose() }
