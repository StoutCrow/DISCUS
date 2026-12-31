using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>A picture from its web address, or a file on this PC (its whole path). A missing or broken one leaves the note behind it showing.</summary>
public sealed class AirArt : Image
{
    public static readonly DependencyProperty UrlProperty = DependencyProperty.Register(
        nameof(Url), typeof(string), typeof(AirArt), new PropertyMetadata(null, (d, _) => ((AirArt)d).Load()));

    private static readonly Dictionary<string, ImageSource> Kept = [];
    private static readonly SemaphoreSlim AFew = new(6);
    internal static Airwaves? Client;

    // as a default, not in the constructor: a value set there wins over the one a template binds
    static AirArt() => StretchProperty.OverrideMetadata(typeof(AirArt), new FrameworkPropertyMetadata(Stretch.UniformToFill,
        FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public string? Url
    {
        get => (string?)GetValue(UrlProperty);
        set => SetValue(UrlProperty, value);
    }

    private async void Load()
    {
        var url = Url;
        Source = url is not null && Kept.TryGetValue(url, out var kept) ? kept : null;
        var file = url is not null && Path.IsPathFullyQualified(url);
        if (Source is not null || !file && (!Airwaves.IsWeb(url) || Client is null))
            return;
        await AFew.WaitAsync();
        try
        {
            if (Url != url)
                return; // the row was reused while waiting
            var bytes = file ? await File.ReadAllBytesAsync(url!) : await Client!.BytesAsync(url!, 6 * 1024 * 1024);
            var image = await Task.Run(() =>
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 300;
                bitmap.StreamSource = new MemoryStream(bytes);
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            });
            if (Kept.Count > 300)
                Kept.Clear();
            Kept[url!] = image;
            if (Url == url)
                Source = image;
        }
        catch (Exception)
        {
            // only a picture: any server or format can fail here, and the note stays
        }
        finally
        {
            AFew.Release();
        }
    }
}
