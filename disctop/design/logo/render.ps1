# Draws the logo SVGs with WPF into PNGs (16, 32, 256) and one comparison sheet, options.png.
# Reads only what these files use: rect, circle, ellipse, path, and a rotate() on a group.
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$ErrorActionPreference = 'Stop'
$inv = [Globalization.CultureInfo]::InvariantCulture

function Get-Brush([string]$color, $opacity) {
    $b = [Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString($color))
    if ($opacity) { $b.Opacity = [double]::Parse($opacity, $inv) }
    $b
}
function Add-Node($dc, $node) {
    foreach ($e in $node.ChildNodes) {
        if ($e.NodeType -ne 'Element') { continue }
        $a = @{}; foreach ($x in $e.Attributes) { $a[$x.Name] = $x.Value }
        $fill = if ($a.fill -and $a.fill -ne 'none') { Get-Brush $a.fill $a.opacity }
        $pen = if ($a.stroke) { [Windows.Media.Pen]::new((Get-Brush $a.stroke $a.opacity), [double]$a.'stroke-width') }
        switch ($e.LocalName) {
            'rect' { $dc.DrawRoundedRectangle($fill, $pen, [Windows.Rect]::new(0, 0, [double]$a.width, [double]$a.height), [double]$a.rx, [double]$a.rx) }
            'circle' { $dc.DrawEllipse($fill, $pen, [Windows.Point]::new([double]$a.cx, [double]$a.cy), [double]$a.r, [double]$a.r) }
            'ellipse' { $dc.DrawEllipse($fill, $pen, [Windows.Point]::new([double]$a.cx, [double]$a.cy), [double]$a.rx, [double]$a.ry) }
            'path' { $dc.DrawGeometry($fill, $pen, [Windows.Media.Geometry]::Parse($a.d)) }
            'g' {
                $n = [regex]::Matches($a.transform, '-?\d+(\.\d+)?') | ForEach-Object { [double]::Parse($_.Value, $inv) }
                $dc.PushTransform([Windows.Media.RotateTransform]::new($n[0], $n[1], $n[2]))
                Add-Node $dc $e
                $dc.Pop()
            }
        }
    }
}
function Get-Bitmap([string]$svg, [int]$size) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $dc = $visual.RenderOpen()
    $dc.PushTransform([Windows.Media.ScaleTransform]::new($size / 64, $size / 64))
    Add-Node $dc ([xml](Get-Content $svg -Raw)).DocumentElement
    $dc.Pop(); $dc.Close()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size, $size, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $bitmap
}
function Save-Png($bitmap, [string]$path) {
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.File]::Create($path)
    try { $png.Save($stream) } finally { $stream.Dispose() }
}
function Get-Text([string]$text, [double]$size, [string]$color) {
    [Windows.Media.FormattedText]::new($text, $inv, 'LeftToRight', [Windows.Media.Typeface]::new('Segoe UI'), $size, (Get-Brush $color), 1.0)
}

$names = [ordered]@{ 'a-thrown-disc' = 'A. Thrown disc'; 'b-d-record' = 'B. D record'; 'c-the-throw' = 'C. The throw' }
$sheet = [Windows.Media.DrawingVisual]::new()
[Windows.Media.RenderOptions]::SetBitmapScalingMode($sheet, 'NearestNeighbor')
$dc = $sheet.RenderOpen()
$dc.DrawRectangle((Get-Brush '#D9D9D9'), $null, [Windows.Rect]::new(0, 0, 900, 872))
$y = 24
foreach ($n in $names.Keys) {
    $bitmaps = @{}
    foreach ($size in 16, 32, 256) {
        $bitmaps[$size] = Get-Bitmap (Join-Path $PSScriptRoot "$n.svg") $size
        Save-Png $bitmaps[$size] (Join-Path $PSScriptRoot "$n-$size.png")
    }
    $dc.DrawText((Get-Text $names[$n] 16 '#111111'), [Windows.Point]::new(24, $y + 118))
    $dc.DrawImage($bitmaps[256], [Windows.Rect]::new(180, $y, 256, 256))
    $dc.DrawImage($bitmaps[32], [Windows.Rect]::new(472, $y + 112, 32, 32))
    $dc.DrawImage($bitmaps[16], [Windows.Rect]::new(532, $y + 120, 16, 16))
    $dc.DrawImage($bitmaps[16], [Windows.Rect]::new(580, $y + 64, 128, 128))
    $dc.DrawRectangle((Get-Brush '#1F1F1F'), $null, [Windows.Rect]::new(744, $y + 100, 108, 56))
    $dc.DrawImage($bitmaps[32], [Windows.Rect]::new(760, $y + 112, 32, 32))
    $dc.DrawImage($bitmaps[16], [Windows.Rect]::new(820, $y + 120, 16, 16))
    foreach ($label in @(@('32 px', 470), @('16 px', 524), @('16 px, enlarged', 596), @('dark taskbar', 760))) {
        $dc.DrawText((Get-Text $label[0] 12 '#333333'), [Windows.Point]::new($label[1], $y + 208))
    }
    $y += 280
}
$dc.Close()
$out = [Windows.Media.Imaging.RenderTargetBitmap]::new(900, 872, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
$out.Render($sheet)
Save-Png $out (Join-Path $PSScriptRoot 'options.png')
"Wrote $(Join-Path $PSScriptRoot 'options.png')"

