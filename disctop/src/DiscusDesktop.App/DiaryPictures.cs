using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DiscusDesktop.App;

/// <summary>The small copy the diary keeps of a ticket or photo (docs/diary.md, "Pictures").</summary>
public static class DiaryPictures
{
    private const int Longest = 2048;

    /// <summary>An upright JPEG with no metadata at all; null when the file is not a picture this PC can read.</summary>
    public static byte[]? Shrink(string path, int longest = Longest, bool quarterTurn = false)
    {
        try
        {
            BitmapSource picture;
            ushort turn = 1;
            using (var file = File.OpenRead(path))
            {
                var frame = BitmapFrame.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (frame.Metadata is BitmapMetadata { Format: "jpg" } data && data.GetQuery("/app1/ifd/{ushort=274}") is ushort o)
                    turn = o;
                picture = frame;
            }
            var scale = Math.Min(1.0, (double)longest / Math.Max(picture.PixelWidth, picture.PixelHeight));
            // EXIF orientation: the mirroring first, then the turn
            var flip = turn is 2 or 4 or 5 or 7 ? -1 : 1;
            var angle = turn switch { 3 or 4 => 180, 6 or 7 => 90, 5 or 8 => 270, _ => 0 };
            if (quarterTurn)
                angle += 90;
            var change = new TransformGroup();
            change.Children.Add(new ScaleTransform(scale * flip, scale));
            change.Children.Add(new RotateTransform(angle));
            if (!change.Value.IsIdentity)
                picture = new TransformedBitmap(picture, new MatrixTransform(change.Value));

            var (width, height) = (picture.PixelWidth, picture.PixelHeight);
            var drawn = new DrawingVisual();
            using (var context = drawn.RenderOpen())
            {
                context.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height)); // see-through parts lie on white
                context.DrawImage(picture, new Rect(0, 0, width, height));
            }
            var flat = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            flat.Render(drawn);
            var jpeg = new JpegBitmapEncoder { QualityLevel = 85 };
            jpeg.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(flat, PixelFormats.Bgr24, null, 0)));
            using var made = new MemoryStream();
            jpeg.Save(made);
            return made.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException
            or ArgumentException or InvalidOperationException or OverflowException or OutOfMemoryException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
