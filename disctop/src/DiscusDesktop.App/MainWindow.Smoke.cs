#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// The automated check's second half (ShelfSmokeTests): the studio, the photo editor and a video window are opened and
// used once. Anything that throws lands in crash.log. DISCUS_SMOKE_SHOTS=<folder> keeps pictures of the first two.
public partial class MainWindow
{
    private async Task<bool> SmokeToolsAsync()
    {
        var dir = Directory.CreateTempSubdirectory("disctop-smoke").FullName;
        var shots = Environment.GetEnvironmentVariable("DISCUS_SMOKE_SHOTS");
        try
        {
            var wav = Path.Combine(dir, "Tone.wav");
            using (var writer = new NAudio.Wave.WaveFileWriter(wav, new NAudio.Wave.WaveFormat(44100, 16, 2)))
                for (var i = 0; i < 44100 * 4; i++)
                {
                    var v = (float)Math.Sin(i * 0.05) * 0.5f;
                    writer.WriteSample(v);
                    writer.WriteSample(v);
                }
            var song = new Track { Id = wav, Title = "Tone", Duration = TimeSpan.FromSeconds(4), Source = TrackSource.Local, PlaybackUri = wav };
            (Width, Height) = (900, 600);
            ShowStudio(song, song);
            await Task.Delay(1500);
            var exported = Path.Combine(dir, "mix.m4a");
            await _studio!.SmokeAsync(exported);
            if (shots is not null)
                Shot(_studio.SmokeRoot(), Path.Combine(shots, "studio.png"));

            // a drawn picture with colours in it
            var scene = new DrawingVisual();
            using (var dc = scene.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(40, 110, 200), Color.FromRgb(250, 200, 120), 90), null, new Rect(0, 0, 900, 675));
                dc.DrawEllipse(Brushes.Gold, null, new Point(720, 140), 90, 90);
                dc.DrawRectangle(Brushes.ForestGreen, null, new Rect(0, 500, 900, 175));
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(224, 172, 140)), null, new Point(370, 330), 155, 195);
            }
            var picture = Path.Combine(dir, "picture.png");
            var drawn = new RenderTargetBitmap(900, 675, 96, 96, PixelFormats.Pbgra32);
            drawn.Render(scene);
            var encoded = new PngBitmapEncoder();
            encoded.Frames.Add(BitmapFrame.Create(drawn));
            using (var file = File.Create(picture))
                encoded.Save(file);
            var editor = new PhotoEditWindow(picture) { Width = 800, Height = 560 };
            editor.Show();
            var made = await editor.SmokeAsync(shots is null ? null : tab => Shot((FrameworkElement)editor.Content, Path.Combine(shots, $"editor-{tab}.png")));
            editor.Close();
            if (shots is not null)
                EffectSheet(Path.Combine(shots, "effects.png"));

            var video = new MusicVideoWindow(this, song, new MusicVideosStore(App.SettingsDir));
            video.Show();
            await Task.Delay(500);
            video.Close();
            return made && new FileInfo(exported) is { Exists: true, Length: > 0 };
        }
        finally
        {
            try { Directory.Delete(dir, true); }
            catch (IOException) { } // a decoder may still hold the tone
        }
    }

    // every effect on one drawn picture, to be looked at; also times the largest size that can be saved
    private static void EffectSheet(string path)
    {
        const int w = 360, h = 270, across = 4;
        var scene = new DrawingVisual();
        using (var dc = scene.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(40, 110, 200), Color.FromRgb(250, 200, 120), 90), null, new Rect(0, 0, w, h));
            dc.DrawEllipse(Brushes.Gold, null, new Point(285, 55), 35, 35);
            dc.DrawRectangle(Brushes.ForestGreen, null, new Rect(0, 200, w, 70));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(224, 172, 140)), null, new Point(150, 130), 62, 78);
            dc.DrawEllipse(Brushes.Black, null, new Point(128, 115), 8, 8);
            dc.DrawEllipse(Brushes.Black, null, new Point(172, 115), 8, 8);
            dc.DrawRoundedRectangle(Brushes.Firebrick, null, new Rect(125, 160, 50, 14), 7, 7);
        }
        // worked at the editor's preview size, then the middle is shown dot for dot
        const int fullW = 900, fullH = 675;
        var source = new RenderTargetBitmap(fullW, fullH, 240, 240, PixelFormats.Pbgra32);
        source.Render(scene);
        var pixels = new byte[fullW * fullH * 4];
        source.CopyPixels(pixels, fullW * 4, 0);
        var rows = (PhotoEffect.All.Count + across - 1) / across;
        var sheet = new DrawingVisual();
        using (var dc = sheet.RenderOpen())
            for (var i = 0; i < PhotoEffect.All.Count; i++)
            {
                var name = PhotoEffect.All[i].Name;
                var done = new PhotoEffect(name).Apply(pixels, fullW, fullH);
                var at = new Rect(i % across * w, i / across * h, w, h);
                var whole = BitmapSource.Create(fullW, fullH, 96, 96, PixelFormats.Bgra32, null, done, fullW * 4);
                dc.DrawImage(new CroppedBitmap(whole, new Int32Rect(195, 190, w, h)), at);
                var words = new FormattedText(name, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 18, Brushes.White, 1);
                dc.DrawRectangle(Brushes.Black, null, new Rect(at.X, at.Y, words.Width + 12, 26));
                dc.DrawText(words, new Point(at.X + 6, at.Y + 1));
            }
        var picture = new RenderTargetBitmap(w * across, h * rows, 96, 96, PixelFormats.Pbgra32);
        picture.Render(sheet);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using (var file = File.Create(path))
            png.Save(file);

        var big = new byte[4000 * 3000 * 4];
        new Random(1).NextBytes(big);
        var times = PhotoEffect.All.Skip(1).Select(e =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            new PhotoEffect(e.Name).Apply(big, 4000, 3000);
            return $"{e.Name}: {clock.ElapsedMilliseconds} ms";
        });
        File.WriteAllLines(Path.ChangeExtension(path, ".txt"), times.ToList());
    }

    private static void Shot(FrameworkElement element, string path)
    {
        var size = new Size(element.ActualWidth, element.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(size));
            dc.DrawRectangle(new VisualBrush(element), null, new Rect(size));
        }
        var picture = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(path);
        png.Save(file);
    }
}

public partial class StudioWindow
{
    internal async Task SmokeAsync(string export)
    {
        _timeline.SelectedIndex = 0;
        Apply();
        Replace(0, _clips[0].WithSpeed(0.8) with { KeepPitch = true, Pitch = 2 });
        _clips[1] = _clips[1].MovedTo(1, 1);
        _tracks[1] = new TrackSettings(Pan: -0.5, Bass: 6, Compress: 0.5, Echo: 0.4, Reverb: 0.4);
        Apply();
        PickTrack(1);
        TrackPick.IsChecked = true;
        await Task.Delay(1500);
        var mix = Mix(_clips.ToList(), new Dictionary<string, SongAudio?>(_audio));
        await Task.Run(() => RemixRenderer.Export(export, mix()));
        ClipPick.IsChecked = true;
        ShowClip();
        await Task.Delay(300);
        _dirty = false;
    }

    internal FrameworkElement SmokeRoot()
    {
        FrameworkElement root = PitchBox;
        while (!PlayButton.IsDescendantOf(root) && root.Parent is FrameworkElement up)
            root = up;
        return root;
    }
}
#endif
