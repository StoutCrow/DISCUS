using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Draws the card in a mixtape's case: the name and note on paper above stripes, the songs' covers or a picture.</summary>
internal static class TapeArt
{
    private const int Width = 640, Height = 1000, ArtTop = 360, Edge = 40;

    private static (string Path, BitmapSource Image)? _lastPicture;

    /// <returns>The card, and whether everything on it could be loaded. A server that is away leaves gaps, which must not
    /// replace a good card.</returns>
    public static async Task<(BitmapSource Card, bool Whole)> DrawAsync(Mixtape tape, string pictures, CancellationToken stop)
    {
        var (images, whole) = (new List<BitmapSource>(), true);
        if (tape.Look == TapeCover.Picture && tape.Picture is { } name)
        {
            if (Picture(Path.Combine(pictures, name)) is { } picture)
                images.Add(picture);
            else
                whole = false;
        }
        else if (tape.Look == TapeCover.Songs)
        {
            foreach (var song in tape.SideA.Concat(tape.SideB).Select(e => e.ToTrack()).Where(t => t.CoverKey.Length > 0)
                .DistinctBy(t => string.IsNullOrWhiteSpace(t.Album) ? t.Id : UnifiedLibrary.Normalize(t.AlbumBy) + "|" + UnifiedLibrary.Normalize(t.Album)))
            {
                if (await CoverCache.GetAsync(song, 600, stop) is { } cover)
                    images.Add(cover);
                else if (song.Source == TrackSource.Server)
                    whole = false;
                stop.ThrowIfCancellationRequested();
                if (images.Count == 4)
                    break;
            }
        }
        return (Draw(tape, images), whole);
    }

    /// <summary>Keeps the card in the pictures folder. Its name follows from what is on it, so the phone can cache it by name.</summary>
    public static string Save(BitmapSource card, string id, string pictures)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
        encoder.Frames.Add(BitmapFrame.Create(card));
        using var bytes = new MemoryStream();
        encoder.Save(bytes);
        var file = $"tape-{id}-{Convert.ToHexString(SHA256.HashData(bytes.ToArray()))[..8].ToLowerInvariant()}.jpg";
        Directory.CreateDirectory(pictures);
        if (!File.Exists(Path.Combine(pictures, file)))
            File.WriteAllBytes(Path.Combine(pictures, file), bytes.ToArray());
        return file;
    }

    /// <summary>Copies a picture of the person's own into the pictures folder, upright and no larger than the card needs.
    /// Throws when it is not a picture Windows can read.</summary>
    public static string Import(string path, string id, string pictures)
    {
        var frame = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var turn = 0;
        try
        {
            turn = (frame.Metadata as BitmapMetadata)?.GetQuery("/app1/ifd/{ushort=274}") is ushort way ? way switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 } : 0;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or ArgumentException or InvalidOperationException)
        {
            // a format with no such note
        }
        var scale = Math.Min(1.0, 1280.0 / Math.Min(frame.PixelWidth, frame.PixelHeight));
        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(BitmapFrame.Create(new TransformedBitmap(frame, new TransformGroup { Children = [new ScaleTransform(scale, scale), new RotateTransform(turn)] })));
        var file = $"tape-{id}-own-{Guid.NewGuid():N}.jpg";
        Directory.CreateDirectory(pictures);
        using var to = File.Create(Path.Combine(pictures, file));
        encoder.Save(to);
        return file;
    }

    /// <summary>A picture from disk, read whole so that the file stays free; null when it is not there.</summary>
    public static BitmapSource? Load(string path, int height)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = new MemoryStream(File.ReadAllBytes(path));
            image.CacheOption = BitmapCacheOption.OnLoad;
            if (height > 0)
                image.DecodePixelHeight = height;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or FileFormatException)
        {
            return null;
        }
    }

    private static BitmapSource? Picture(string path)
    {
        if (_lastPicture is { } last && last.Path == path)
            return last.Image;
        if (Load(path, 0) is not { } image)
            return null;
        _lastPicture = (path, image);
        return image;
    }

    public static Color ColourOf(string? hex) => Customise.ParseColour(hex) is var (r, g, b) ? Color.FromRgb(r, g, b) : Color.FromRgb(0xC7, 0x7F, 0x0A);

    private static BitmapSource Draw(Mixtape tape, List<BitmapSource> images)
    {
        var colour = ColourOf(tape.Color);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF3, 0xEE, 0xE2)), null, new Rect(0, 0, Width, Height));
            Color ink = Color.FromRgb(0x24, 0x22, 0x20), quiet = Color.FromRgb(0x5E, 0x5A, 0x53);
            dc.DrawText(Text($"C{tape.Minutes}", 26, FontWeights.SemiBold, quiet, 1), new Point(Edge, 32));
            // as large as three lines allow
            FormattedText? name = null;
            foreach (var size in new[] { 76, 64, 54, 46 })
            {
                name = Text(tape.Name, size, FontWeights.SemiBold, ink, 9);
                if (name.Height <= 206)
                    break;
            }
            name!.MaxTextHeight = 206;
            dc.DrawText(name, new Point(Edge, 70));
            if (tape.Note.Length > 0)
                dc.DrawText(Text(tape.Note, 28, FontWeights.Normal, quiet, 1), new Point(Edge, 296));

            var art = new Rect(0, ArtTop, Width, Height - ArtTop);
            if (images.Count == 0)
                Stripes(dc, colour, art);
            else if (images.Count < 4)
                Fill(dc, images[0], art);
            else
                for (var i = 0; i < 4; i++)
                    Fill(dc, images[i], new Rect(i % 2 * 320, ArtTop + i / 2 * 320, 320, 320));
            dc.DrawRectangle(new SolidColorBrush(colour), null, new Rect(0, ArtTop - 12, Width, 12));
        }
        var card = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        card.Render(visual);
        card.Freeze();
        return card;
    }

    /// <summary>Bands of the tape's colour, each deeper and broader than the one above.</summary>
    private static void Stripes(DrawingContext dc, Color colour, Rect art)
    {
        double[] heights = [48, 80, 120, 168, 224];
        double[] shades = [0.45, 0.2, 0, -0.25, -0.5]; // towards white, then towards black
        var top = art.Top;
        for (var i = 0; i < heights.Length; i++)
        {
            byte Mix(byte c) => (byte)(shades[i] >= 0 ? c + (255 - c) * shades[i] : c * (1 + shades[i]));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(Mix(colour.R), Mix(colour.G), Mix(colour.B))), null, new Rect(art.Left, top, art.Width, heights[i]));
            top += heights[i];
        }
    }

    private static void Fill(DrawingContext dc, ImageSource image, Rect place) =>
        dc.DrawRectangle(new ImageBrush(image) { Stretch = Stretch.UniformToFill }, null, place);

    private static FormattedText Text(string what, double size, FontWeight weight, Color colour, int lines) =>
        new(what, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal),
            size, new SolidColorBrush(colour), 1)
        {
            MaxTextWidth = Width - Edge * 2, MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis,
        };
}
