# Draws the home screen PNGs from the same shapes as public\icon.svg (iOS wants an opaque PNG).
Add-Type -AssemblyName System.Drawing
$public = Join-Path (Split-Path $PSScriptRoot) "public"
function Hex($h) { [Drawing.ColorTranslator]::FromHtml($h) }
foreach ($size in 180, 512) {
    $bmp = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = "AntiAlias"
    $g.Clear((Hex "#f6f4f0"))
    $g.ScaleTransform($size / 128.0, $size / 128.0)
    $g.TranslateTransform(20, 14) # margin around the 100x100 mark
    $ink = New-Object Drawing.SolidBrush (Hex "#1b1a18")
    $gap = New-Object Drawing.SolidBrush (Hex "#f6f4f0")
    $disc = New-Object Drawing.SolidBrush (Hex "#9a4e1f")
    $d = New-Object Drawing.Drawing2D.GraphicsPath
    $d.AddLine(8, 12, 46, 12); $d.AddArc(8, 12, 76, 76, 270, 180); $d.AddLine(46, 88, 8, 88); $d.CloseFigure()
    $g.FillPath($ink, $d)
    $g.FillEllipse($gap, 15, 19, 62, 62)
    $g.FillEllipse($disc, 18, 22, 56, 56)
    foreach ($r in @(@(22, 2.5), @(15, 2))) {
        $pen = New-Object Drawing.Pen (Hex "#f6f4f0"), $r[1]
        $pen.StartCap = "Round"; $pen.EndCap = "Round"
        $box = (46 - $r[0]), (50 - $r[0]), (2 * $r[0]), (2 * $r[0])
        $g.DrawArc($pen, $box[0], $box[1], $box[2], $box[3], 200, 120)
        $g.DrawArc($pen, $box[0], $box[1], $box[2], $box[3], 20, 120)
    }
    $g.FillEllipse($gap, 41, 45, 10, 10)
    $g.Dispose()
    $bmp.Save((Join-Path $public "icon-$size.png"), [Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}
