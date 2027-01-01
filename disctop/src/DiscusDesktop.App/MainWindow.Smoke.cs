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

            var picture = Path.Combine(dir, "picture.png");
            Shot((FrameworkElement)Content, picture);
            var editor = new PhotoEditWindow(picture) { Width = 760, Height = 520 };
            editor.Show();
            var made = await editor.SmokeAsync();
            await Task.Delay(500);
            if (shots is not null)
                Shot((FrameworkElement)editor.Content, Path.Combine(shots, "editor.png"));
            editor.Close();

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
