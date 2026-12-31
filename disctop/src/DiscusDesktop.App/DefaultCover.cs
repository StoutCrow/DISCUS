using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

internal enum PhysicalMediaKind
{
    Vinyl,
    Cd,
    Cassette,
}

/// <summary>Theme-aware vector fallback artwork (vinyl record, CD, or cassette) when a track has no album cover.
/// The media kind and accent palette are chosen deterministically from album/artist/title so albums stay distinct
/// and consistent across sessions.</summary>
internal static class DefaultCover
{
    private static readonly (Color Primary, Color Secondary)[] Palettes =
    [
        (Color.FromRgb(0xC9, 0x5A, 0x47), Color.FromRgb(0xF0, 0xB8, 0x8F)), // terracotta / peach
        (Color.FromRgb(0x3E, 0x7A, 0x99), Color.FromRgb(0x8D, 0xC8, 0xDF)), // slate blue / sky
        (Color.FromRgb(0x52, 0x8A, 0x62), Color.FromRgb(0xA6, 0xD1, 0xA8)), // sage / mint
        (Color.FromRgb(0x9E, 0x61, 0x8A), Color.FromRgb(0xDF, 0xAE, 0xCC)), // plum / blush
        (Color.FromRgb(0xC2, 0x8D, 0x3A), Color.FromRgb(0xF2, 0xD2, 0x8E)), // amber / gold
        (Color.FromRgb(0x4E, 0x61, 0x9E), Color.FromRgb(0x9A, 0xAC, 0xE2)), // indigo / periwinkle
        (Color.FromRgb(0x3B, 0x8A, 0x84), Color.FromRgb(0x8C, 0xD1, 0xCB)), // teal / seafoam
        (Color.FromRgb(0x9C, 0x4F, 0x5F), Color.FromRgb(0xE0, 0xA3, 0xAE)), // rosewood / rose
    ];

    private static readonly Dictionary<(PhysicalMediaKind Kind, int Palette, bool Dark, int Size), BitmapSource> Cache = [];
    private static readonly Lock Gate = new();

    public static readonly DependencyProperty SubjectProperty = DependencyProperty.RegisterAttached(
        "Subject", typeof(object), typeof(DefaultCover), new PropertyMetadata(null, OnAttachmentChanged));

    public static readonly DependencyProperty PixelsProperty = DependencyProperty.RegisterAttached(
        "Pixels", typeof(int), typeof(DefaultCover), new PropertyMetadata(0, OnAttachmentChanged));

    public static object? GetSubject(DependencyObject target) => target.GetValue(SubjectProperty);
    public static void SetSubject(DependencyObject target, object? value) => target.SetValue(SubjectProperty, value);

    public static int GetPixels(DependencyObject target) => (int)target.GetValue(PixelsProperty);
    public static void SetPixels(DependencyObject target, int value) => target.SetValue(PixelsProperty, value);

    private static void OnAttachmentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image)
            return;
        var pixels = GetPixels(image);
        if (pixels <= 0)
            return;
        image.Source = For(GetSubject(image) as Track, pixels);
    }

    public static PhysicalMediaKind KindFor(Track? track)
    {
        var hash = StableHash(KeyFor(track));
        return (PhysicalMediaKind)(hash % 3);
    }

    public static BitmapSource For(Track? track, int pixels = 300)
    {
        var size = pixels <= 128 ? 128 : pixels <= 300 ? 300 : 512;
        var hash = StableHash(KeyFor(track));
        var kind = (PhysicalMediaKind)(hash % 3);
        var palette = (int)((hash >> 4) % (uint)Palettes.Length);
        var dark = ThemeManager.Dark;
        var key = (kind, palette, dark, size);

        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached))
                return cached;
        }

        var rendered = RenderBitmap(kind, Palettes[palette], dark, size);
        lock (Gate)
        {
            if (Cache.Count > 96)
                Cache.Clear();
            Cache[key] = rendered;
        }
        return rendered;
    }

    private static string KeyFor(Track? track)
    {
        if (track is null)
            return "disctop:empty";
        var album = track.Album?.Trim();
        var artist = track.Artist?.Trim();
        if (!string.IsNullOrEmpty(album))
            return $"{album.ToLowerInvariant()}|{artist?.ToLowerInvariant() ?? ""}";
        return $"{track.Title?.Trim().ToLowerInvariant() ?? ""}|{artist?.ToLowerInvariant() ?? ""}";
    }

    // FNV-1a 32-bit hash: deterministic across process runs.
    private static uint StableHash(string value)
    {
        uint hash = 2166136261;
        foreach (var ch in value)
        {
            hash ^= ch;
            hash *= 16777619;
        }
        return hash;
    }

    private static BitmapSource RenderBitmap(PhysicalMediaKind kind, (Color Primary, Color Secondary) palette, bool dark, int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            DrawBackdrop(dc, palette, dark, size);
            switch (kind)
            {
                case PhysicalMediaKind.Vinyl:
                    DrawVinyl(dc, palette, dark, size);
                    break;
                case PhysicalMediaKind.Cd:
                    DrawCd(dc, palette, dark, size);
                    break;
                case PhysicalMediaKind.Cassette:
                    DrawCassette(dc, palette, dark, size);
                    break;
            }
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void DrawBackdrop(DrawingContext dc, (Color Primary, Color Secondary) palette, bool dark, double s)
    {
        var top = dark
            ? Blend(Color.FromRgb(0x1E, 0x20, 0x26), palette.Primary, 0.24)
            : Blend(Color.FromRgb(0xF1, 0xEE, 0xE8), palette.Secondary, 0.30);
        var bottom = dark
            ? Blend(Color.FromRgb(0x13, 0x15, 0x19), palette.Primary, 0.12)
            : Blend(Color.FromRgb(0xE2, 0xDF, 0xD8), palette.Primary, 0.16);
        var brush = new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        dc.DrawRectangle(brush, null, new Rect(0, 0, s, s));
    }

    private static void DrawVinyl(DrawingContext dc, (Color Primary, Color Secondary) palette, bool dark, double s)
    {
        var center = new Point(s * 0.5, s * 0.5);
        var outerR = s * 0.43;

        // Soft drop shadow
        dc.DrawEllipse(FrozenBrush(Color.FromArgb(dark ? (byte)95 : (byte)55, 0, 0, 0)), null,
            new Point(center.X, center.Y + s * 0.018), outerR * 1.01, outerR * 1.01);

        // Record body
        var vinylFill = new RadialGradientBrush(Color.FromRgb(0x23, 0x24, 0x28), Color.FromRgb(0x0E, 0x0F, 0x12));
        vinylFill.Freeze();
        var rimPen = FrozenPen(Color.FromArgb(90, 255, 255, 255), Math.Max(1, s * 0.005));
        dc.DrawEllipse(vinylFill, rimPen, center, outerR, outerR);

        // Specular sheen wedges (top-left and bottom-right)
        var sheen = FrozenBrush(Color.FromArgb(30, 255, 255, 255));
        dc.DrawGeometry(sheen, null, WedgeGeometry(center, outerR * 0.96, s * 0.175, -52, -24));
        dc.DrawGeometry(sheen, null, WedgeGeometry(center, outerR * 0.96, s * 0.175, 128, 156));
        var softSheen = FrozenBrush(Color.FromArgb(14, 255, 255, 255));
        dc.DrawGeometry(softSheen, null, WedgeGeometry(center, outerR * 0.96, s * 0.175, -24, -10));
        dc.DrawGeometry(softSheen, null, WedgeGeometry(center, outerR * 0.96, s * 0.175, 156, 170));

        // Concentric grooves
        var groovePen = FrozenPen(Color.FromArgb(42, 255, 255, 255), Math.Max(0.7, s * 0.003));
        for (var i = 0; i < 8; i++)
        {
            var t = 0.22 + i * 0.026;
            dc.DrawEllipse(null, groovePen, center, s * t, s * t);
        }

        // Center label
        var labelR = s * 0.165;
        var labelBrush = new LinearGradientBrush(palette.Primary, Blend(palette.Primary, Colors.Black, 0.22), 45);
        labelBrush.Freeze();
        dc.DrawEllipse(labelBrush, FrozenPen(Color.FromArgb(110, 255, 255, 255), Math.Max(0.8, s * 0.004)), center, labelR, labelR);

        // Inner cream accent ring & decorative track lines on label
        var accentRing = FrozenPen(Color.FromArgb(180, palette.Secondary.R, palette.Secondary.G, palette.Secondary.B), Math.Max(0.9, s * 0.008));
        dc.DrawEllipse(null, accentRing, center, labelR * 0.72, labelR * 0.72);
        var linePen = FrozenPen(Color.FromArgb(150, 255, 255, 255), Math.Max(0.8, s * 0.006));
        dc.DrawLine(linePen, new Point(center.X - labelR * 0.42, center.Y - labelR * 0.34), new Point(center.X + labelR * 0.42, center.Y - labelR * 0.34));
        dc.DrawLine(linePen, new Point(center.X - labelR * 0.32, center.Y + labelR * 0.36), new Point(center.X + labelR * 0.32, center.Y + labelR * 0.36));

        // Spindle hole
        var holeBg = dark ? Color.FromRgb(0x16, 0x18, 0x1D) : Color.FromRgb(0xE8, 0xE5, 0xDE);
        dc.DrawEllipse(FrozenBrush(holeBg), FrozenPen(Color.FromArgb(140, 0, 0, 0), Math.Max(0.8, s * 0.004)), center, s * 0.036, s * 0.036);
    }

    private static void DrawCd(DrawingContext dc, (Color Primary, Color Secondary) palette, bool dark, double s)
    {
        var center = new Point(s * 0.5, s * 0.5);
        var outerR = s * 0.42;

        // Soft drop shadow
        dc.DrawEllipse(FrozenBrush(Color.FromArgb(dark ? (byte)85 : (byte)50, 0, 0, 0)), null,
            new Point(center.X, center.Y + s * 0.016), outerR * 1.01, outerR * 1.01);

        // Metallic silver disc surface
        var silver = new RadialGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromRgb(0xE9, 0xEC, 0xF0), 0.0),
                new(Color.FromRgb(0xC9, 0xCF, 0xD8), 0.55),
                new(Color.FromRgb(0xDF, 0xE4, 0xEA), 0.82),
                new(Color.FromRgb(0xB4, 0xBC, 0xC8), 1.0),
            });
        silver.Freeze();
        dc.DrawEllipse(silver, FrozenPen(Color.FromArgb(130, 255, 255, 255), Math.Max(1, s * 0.006)), center, outerR, outerR);

        // Iridescent prism wedges
        var innerPrismR = s * 0.145;
        dc.DrawGeometry(FrozenBrush(Color.FromArgb(95, 0x5E, 0xD7, 0xE8)), null, WedgeGeometry(center, outerR * 0.96, innerPrismR, -68, -28));
        dc.DrawGeometry(FrozenBrush(Color.FromArgb(85, 0xA8, 0x7A, 0xF5)), null, WedgeGeometry(center, outerR * 0.96, innerPrismR, -38, -8));
        dc.DrawGeometry(FrozenBrush(Color.FromArgb(78, 0xF2, 0x7E, 0xA8)), null, WedgeGeometry(center, outerR * 0.96, innerPrismR, 112, 146));
        dc.DrawGeometry(FrozenBrush(Color.FromArgb(82, 0xF6, 0xCE, 0x6E)), null, WedgeGeometry(center, outerR * 0.96, innerPrismR, 140, 174));

        // Album-tinted subtle arc so each CD is uniquely recognizable
        dc.DrawGeometry(FrozenBrush(Color.FromArgb(65, palette.Primary.R, palette.Primary.G, palette.Primary.B)), null,
            WedgeGeometry(center, outerR * 0.95, innerPrismR, 28, 72));
        dc.DrawGeometry(FrozenBrush(Color.FromArgb(55, palette.Secondary.R, palette.Secondary.G, palette.Secondary.B)), null,
            WedgeGeometry(center, outerR * 0.95, innerPrismR, -152, -112));

        // Crisp concentric data rings
        var ringPen = FrozenPen(Color.FromArgb(45, 255, 255, 255), Math.Max(0.7, s * 0.003));
        dc.DrawEllipse(null, ringPen, center, s * 0.25, s * 0.25);
        dc.DrawEllipse(null, ringPen, center, s * 0.34, s * 0.34);

        // Clear inner clamp ring
        dc.DrawEllipse(FrozenBrush(Color.FromArgb(145, 255, 255, 255)),
            FrozenPen(Color.FromArgb(90, 0x60, 0x68, 0x75), Math.Max(0.8, s * 0.004)), center, s * 0.145, s * 0.145);
        dc.DrawEllipse(FrozenBrush(Color.FromArgb(90, 0x92, 0x9A, 0xA8)), null, center, s * 0.105, s * 0.105);

        // Center spindle hole
        var holeBg = dark ? Color.FromRgb(0x16, 0x18, 0x1D) : Color.FromRgb(0xE8, 0xE5, 0xDE);
        dc.DrawEllipse(FrozenBrush(holeBg), FrozenPen(Color.FromArgb(110, 0, 0, 0), Math.Max(0.8, s * 0.004)), center, s * 0.068, s * 0.068);
    }

    private static void DrawCassette(DrawingContext dc, (Color Primary, Color Secondary) palette, bool dark, double s)
    {
        var w = s * 0.78;
        var h = s * 0.50;
        var x = (s - w) * 0.5;
        var y = (s - h) * 0.5;
        var shellRect = new Rect(x, y, w, h);
        var radius = s * 0.04;

        // Shadow
        dc.DrawRoundedRectangle(FrozenBrush(Color.FromArgb(dark ? (byte)95 : (byte)55, 0, 0, 0)), null,
            new Rect(x, y + s * 0.02, w, h), radius, radius);

        // Shell body
        var shellTop = Blend(palette.Primary, Colors.White, 0.08);
        var shellBot = Blend(palette.Primary, Colors.Black, 0.25);
        var shellBrush = new LinearGradientBrush(shellTop, shellBot, 90);
        shellBrush.Freeze();
        dc.DrawRoundedRectangle(shellBrush, FrozenPen(Color.FromArgb(95, 255, 255, 255), Math.Max(0.9, s * 0.005)),
            shellRect, radius, radius);

        // Cream label sticker
        var labelRect = new Rect(x + w * 0.08, y + h * 0.12, w * 0.84, h * 0.54);
        var cream = Color.FromRgb(0xF5, 0xF0, 0xE6);
        dc.DrawRoundedRectangle(FrozenBrush(cream), null, labelRect, s * 0.015, s * 0.015);

        // Colored accent stripe across top of label
        var stripeRect = new Rect(labelRect.X, labelRect.Y, labelRect.Width, labelRect.Height * 0.26);
        dc.DrawRoundedRectangle(FrozenBrush(palette.Secondary), null, stripeRect, s * 0.012, s * 0.012);

        // Ruled lines on label
        var rulePen = FrozenPen(Color.FromArgb(100, 0x55, 0x52, 0x4C), Math.Max(0.7, s * 0.003));
        dc.DrawLine(rulePen, new Point(labelRect.X + w * 0.05, labelRect.Y + labelRect.Height * 0.44),
            new Point(labelRect.Right - w * 0.05, labelRect.Y + labelRect.Height * 0.44));

        // Central tape window
        var winRect = new Rect(x + w * 0.22, y + h * 0.36, w * 0.56, h * 0.24);
        dc.DrawRoundedRectangle(FrozenBrush(Color.FromRgb(0x1E, 0x1F, 0x22)),
            FrozenPen(Color.FromArgb(120, 0, 0, 0), Math.Max(0.7, s * 0.003)), winRect, s * 0.02, s * 0.02);

        // Wound magnetic tape spools behind reels
        var leftReel = new Point(winRect.X + winRect.Width * 0.24, winRect.Y + winRect.Height * 0.5);
        var rightReel = new Point(winRect.X + winRect.Width * 0.76, winRect.Y + winRect.Height * 0.5);
        var spoolBrush = FrozenBrush(Color.FromRgb(0x46, 0x2F, 0x23));
        dc.DrawEllipse(spoolBrush, null, leftReel, h * 0.145, h * 0.145);
        dc.DrawEllipse(spoolBrush, null, rightReel, h * 0.115, h * 0.115);

        // Reel hubs
        var hubR = h * 0.08;
        var hubBrush = FrozenBrush(Colors.WhiteSmoke);
        var holeBrush = FrozenBrush(Color.FromRgb(0x1D, 0x1E, 0x22));
        foreach (var center in (Point[])[leftReel, rightReel])
        {
            dc.DrawEllipse(hubBrush, null, center, hubR, hubR);
            dc.DrawEllipse(holeBrush, null, center, hubR * 0.48, hubR * 0.48);
        }

        // Bottom trapezoid capstan bridge
        var trap = new StreamGeometry();
        using (var ctx = trap.Open())
        {
            ctx.BeginFigure(new Point(x + w * 0.22, y + h), true, true);
            ctx.LineTo(new Point(x + w * 0.28, y + h * 0.76), true, false);
            ctx.LineTo(new Point(x + w * 0.72, y + h * 0.76), true, false);
            ctx.LineTo(new Point(x + w * 0.78, y + h), true, false);
        }
        trap.Freeze();
        dc.DrawGeometry(FrozenBrush(Color.FromArgb(85, 0, 0, 0)), null, trap);

        // Capstan & screw dots
        var dotBrush = FrozenBrush(Color.FromRgb(0x1A, 0x1B, 0x1E));
        var dotR = h * 0.036;
        dc.DrawEllipse(dotBrush, null, new Point(x + w * 0.34, y + h * 0.89), dotR, dotR);
        dc.DrawEllipse(dotBrush, null, new Point(x + w * 0.66, y + h * 0.89), dotR, dotR);
        dc.DrawEllipse(dotBrush, null, new Point(x + w * 0.44, y + h * 0.86), dotR * 0.65, dotR * 0.65);
        dc.DrawEllipse(dotBrush, null, new Point(x + w * 0.56, y + h * 0.86), dotR * 0.65, dotR * 0.65);

        // Four corner screws
        var screwBrush = FrozenBrush(Color.FromArgb(145, 255, 255, 255));
        var screwR = h * 0.024;
        dc.DrawEllipse(screwBrush, null, new Point(x + w * 0.06, y + h * 0.09), screwR, screwR);
        dc.DrawEllipse(screwBrush, null, new Point(x + w * 0.94, y + h * 0.09), screwR, screwR);
        dc.DrawEllipse(screwBrush, null, new Point(x + w * 0.06, y + h * 0.91), screwR, screwR);
        dc.DrawEllipse(screwBrush, null, new Point(x + w * 0.94, y + h * 0.91), screwR, screwR);
    }

    private static Geometry WedgeGeometry(Point center, double outerR, double innerR, double startDeg, double endDeg)
    {
        var startRad = startDeg * Math.PI / 180.0;
        var endRad = endDeg * Math.PI / 180.0;
        var largeArc = Math.Abs(endDeg - startDeg) > 180.0;

        var p1 = new Point(center.X + Math.Cos(startRad) * outerR, center.Y + Math.Sin(startRad) * outerR);
        var p2 = new Point(center.X + Math.Cos(endRad) * outerR, center.Y + Math.Sin(endRad) * outerR);
        var p3 = new Point(center.X + Math.Cos(endRad) * innerR, center.Y + Math.Sin(endRad) * innerR);
        var p4 = new Point(center.X + Math.Cos(startRad) * innerR, center.Y + Math.Sin(startRad) * innerR);

        var geom = new StreamGeometry();
        using (var ctx = geom.Open())
        {
            ctx.BeginFigure(p1, true, true);
            ctx.ArcTo(p2, new Size(outerR, outerR), 0, largeArc, SweepDirection.Clockwise, true, false);
            ctx.LineTo(p3, true, false);
            ctx.ArcTo(p4, new Size(innerR, innerR), 0, largeArc, SweepDirection.Counterclockwise, true, false);
        }
        geom.Freeze();
        return geom;
    }

    private static Color Blend(Color a, Color b, double amount)
    {
        var t = Math.Clamp(amount, 0, 1);
        return Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));
    }

    private static SolidColorBrush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Color color, double thickness)
    {
        var pen = new Pen(FrozenBrush(color), thickness);
        pen.Freeze();
        return pen;
    }
}
