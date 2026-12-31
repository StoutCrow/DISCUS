using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.App;

/// <summary>Cover images for rows and the now-playing view. Everything slow (disk, network, tag reading, decoding) runs on pool threads,
/// at most four at a time; decoded images are frozen, downscaled to the size asked for and kept in a size-bounded memory cache;
/// server covers are also kept on disk. One load serves every row that wants the same cover, and a load nobody waits for any more
/// (rows scrolled away) is skipped before it starts.</summary>
internal static class CoverCache
{
    private sealed class Pending
    {
        public Task<BitmapImage?> Task = null!;
        public int Waiters = 1;
    }

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly SizedLru<BitmapImage> Memory = new(64L * 1024 * 1024);
    private static readonly HashSet<string> Missing = [];
    private static readonly Dictionary<string, Pending> InFlight = [];
    private static readonly SemaphoreSlim Gate = new(4);
    private static DiskCoverCache? _disk;

    public static SubsonicClient? Client { get; set; }

    /// <summary>Keeps server covers in this folder (up to 100 MB); trims it once in the background.</summary>
    public static void UseDiskCache(string dir)
    {
        _disk = new DiskCoverCache(dir, 100L * 1024 * 1024);
        _ = Task.Run(_disk.Prune);
    }

    /// <summary>Sizes are rounded up to a few steps so rows and views share cached pictures.</summary>
    public static int Bucket(int px) => px switch { <= 64 => 64, <= 96 => 96, <= 128 => 128, <= 192 => 192, <= 300 => 300, <= 360 => 360, _ => 600 };

    private static string KeyFor(Track t, int px)
    {
        if (t.Source == TrackSource.Server)
            return $"s:{t.CoverArtId}@{px}";
        // one entry per file: songs of one album can each carry their own picture
        return $"l:{t.PlaybackUri}@{px}";
    }

    private static bool HasCover(Track t) => t.CoverKey.Length > 0;

    /// <summary>Drops a local song's cached pictures, after its file changed.</summary>
    public static void Forget(Track t)
    {
        lock (InFlight)
            foreach (var px in new[] { 64, 96, 128, 192, 300, 360, 600 })
            {
                Memory.Remove(KeyFor(t, px));
                Missing.Remove(KeyFor(t, px));
            }
    }

    /// <summary>The picture if it is already in memory (no waiting, no I/O).</summary>
    public static bool TryGetCached(Track t, int px, out BitmapImage? image)
    {
        image = null;
        return px > 0 && HasCover(t) && Memory.TryGet(KeyFor(t, Bucket(px)), out image);
    }

    public static Task<BitmapImage?> LargeAsync(Track t, int px, CancellationToken ct = default) => GetAsync(t, px, ct);

    /// <summary>The cover at about <paramref name="px"/> pixels, or null (none, or the wait was cancelled).</summary>
    public static async Task<BitmapImage?> GetAsync(Track t, int px, CancellationToken ct)
    {
        if (px <= 0 || !HasCover(t))
            return null;
        px = Bucket(px);
        var key = KeyFor(t, px);
        if (Memory.TryGet(key, out var hit))
            return hit;
        Pending p;
        lock (InFlight)
        {
            if (Missing.Contains(key))
                return null;
            if (InFlight.TryGetValue(key, out var existing))
            {
                existing.Waiters++;
                p = existing;
            }
            else
            {
                p = new Pending();
                InFlight[key] = p;
                var client = Client;
                p.Task = Task.Run(() => FetchAsync(t, px, key, client, p));
            }
        }
        try
        {
            return await p.Task.WaitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            lock (InFlight)
                p.Waiters--;
        }
    }

    private static async Task<BitmapImage?> FetchAsync(Track t, int px, string key, SubsonicClient? client, Pending p)
    {
        await Gate.WaitAsync();
        try
        {
            lock (InFlight)
            {
                if (p.Waiters <= 0)
                {
                    InFlight.Remove(key); // everyone who wanted it has scrolled away
                    return null;
                }
            }
            byte[]? bytes = null;
            var failed = false;
            if (t.Source == TrackSource.Local)
                bytes = LocalCover.Read(t.PlaybackUri, App.Settings.MusicFolder);
            else if (client is not null && t.CoverArtId is not null)
            {
                bytes = _disk?.Read(key);
                if (bytes is null)
                {
                    try
                    {
                        bytes = await Http.GetByteArrayAsync(client.BuildCoverArtUrl(t.CoverArtId, px));
                        _disk?.Write(key, bytes);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
                    {
                        failed = true; // try again next time
                    }
                }
            }
            else
                failed = true; // not connected: the cover may come once it is

            var image = Decode(bytes, px);
            lock (InFlight)
            {
                if (image is not null)
                    Memory.Put(key, image, (long)px * px * 4);
                else if (!failed)
                {
                    if (Missing.Count > 5000)
                        Missing.Clear();
                    Missing.Add(key);
                }
                InFlight.Remove(key);
            }
            return image;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>Average colour of a cover, scaled to stay readable under white text.</summary>
    public static (byte R, byte G, byte B)? AccentOf(BitmapSource image)
    {
        if (image.PixelWidth <= 0 || image.PixelHeight <= 0)
            return null;
        var small = new TransformedBitmap(image, new ScaleTransform(16.0 / image.PixelWidth, 16.0 / image.PixelHeight));
        var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
        return CoverColour.Accent(pixels);
    }

    /// <summary>The cover's four dominant colours, for the Complex mode's live backdrop.</summary>
    public static (byte R, byte G, byte B)[] PaletteOf(BitmapSource image)
    {
        if (image.PixelWidth <= 0 || image.PixelHeight <= 0)
            return [];
        var small = new TransformedBitmap(image, new ScaleTransform(24.0 / image.PixelWidth, 24.0 / image.PixelHeight));
        var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
        return CoverPalette.Extract(pixels, 4);
    }

    private static BitmapImage? Decode(byte[]? bytes, int px)
    {
        if (bytes is not { Length: > 0 })
            return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = new MemoryStream(bytes);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = px;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or FileFormatException)
        {
            return null;
        }
    }
}

/// <summary>An image that shows a track's cover: from memory at once, else after a background load. The load is cancelled when the row
/// is reused for another song or leaves the screen. The placeholder behind it shows until (and unless) a cover arrives.</summary>
internal sealed class CoverImage : Image
{
    public static readonly DependencyProperty SubjectProperty = DependencyProperty.Register(
        nameof(Subject), typeof(object), typeof(CoverImage), new PropertyMetadata(null, (d, _) => ((CoverImage)d).Reload()));

    public static readonly DependencyProperty PixelsProperty = DependencyProperty.Register(
        nameof(Pixels), typeof(int), typeof(CoverImage), new PropertyMetadata(96, (d, _) => ((CoverImage)d).Reload()));

    private CancellationTokenSource? _cts;

    public CoverImage()
    {
        Unloaded += (_, _) => Cancel();
        Loaded += (_, _) =>
        {
            if (Source is null)
                Reload();
        };
    }

    /// <summary>The track whose cover to show (bind it to the row's data).</summary>
    public object? Subject
    {
        get => GetValue(SubjectProperty);
        set => SetValue(SubjectProperty, value);
    }

    /// <summary>Size to decode at; follows the mode's thumbnail size.</summary>
    public int Pixels
    {
        get => (int)GetValue(PixelsProperty);
        set => SetValue(PixelsProperty, value);
    }

    private void Cancel()
    {
        _cts?.Cancel();
        _cts = null;
    }

    private void Reload()
    {
        Cancel();
        if (Subject is not Track t || Pixels <= 0)
        {
            Source = null;
            return;
        }
        if (CoverCache.TryGetCached(t, Pixels, out var image))
        {
            Source = image;
            return;
        }
        Source = null;
        if (!IsLoaded)
            return; // Loaded starts the load, so rows built but never shown cost nothing
        var cts = _cts = new CancellationTokenSource();
        _ = LoadAsync(t, cts);
    }

    private async Task LoadAsync(Track t, CancellationTokenSource cts)
    {
        var image = await CoverCache.GetAsync(t, Pixels, cts.Token);
        if (!cts.IsCancellationRequested)
            Source = image;
    }
}
