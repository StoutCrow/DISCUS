using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DiscusDesktop.Core;
using NAudio.Wave;

namespace DiscusDesktop.App;

/// <summary>An album drawn as the grooves of a record: loud passages show bright, quiet ones dark, and the gaps between songs
/// show as on a real side. Click a band, or its name, to play from that song.</summary>
internal sealed class RecordSurfaceWindow : Window
{
    private const int Steps = 400; // loudness readings a song is drawn from, at most

    public RecordSurfaceWindow(Window owner, string album, IReadOnlyList<Track> songs, Action<int> play)
    {
        (Title, Owner, Width, Height, MinWidth, MinHeight) = ($"{album}: record surface", owner, 900, 640, 640, 420);
        (ShowInTaskbar, WindowStartupLocation) = (false, WindowStartupLocation.CenterOwner);
        SetResourceReference(BackgroundProperty, "BackdropBrush");
        SetResourceReference(ForegroundProperty, "TextFg");
        SetResourceReference(FontFamilyProperty, "UiFont");

        void Pick(int song)
        {
            play(song);
            Close();
        }

        var disc = new Disc(songs, Pick) { Margin = new Thickness(20) };
        AutomationProperties.SetName(disc, "The record. The same songs are listed beside it.");
        var list = new StackPanel { Margin = new Thickness(0, 20, 16, 20) };
        for (var i = 0; i < songs.Count; i++)
        {
            var index = i;
            var row = new Button
            {
                Content = new TextBlock { Text = $"{i + 1}. {songs[i].Title}", TextTrimming = TextTrimming.CharacterEllipsis },
                HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4),
            };
            row.SetResourceReference(StyleProperty, "Btn");
            row.Click += (_, _) => Pick(index);
            row.MouseEnter += (_, _) => disc.Point(index);
            row.GotKeyboardFocus += (_, _) => disc.Point(index);
            list.Children.Add(row);
        }
        var side = new ScrollViewer { Content = list, Width = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var root = new DockPanel();
        DockPanel.SetDock(side, Dock.Right);
        root.Children.Add(side);
        root.Children.Add(disc);
        Content = root;

        var stop = new CancellationTokenSource();
        Closed += (_, _) => stop.Cancel();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
        Loaded += async (_, _) =>
        {
            for (var i = 0; i < songs.Count && !stop.IsCancellationRequested; i++)
            {
                var path = File.Exists(songs[i].Id) ? songs[i].Id : songs[i].Copy?.Id;
                if (path is null || !File.Exists(path))
                    continue; // a song only on the server keeps its plain grooves
                var index = i;
                var levels = await Task.Run(() => Levels(path, stop.Token));
                disc.Heard(index, levels);
            }
        };
    }

    /// <summary>Loudness through the song, 0 to 1; null when the file cannot be read.</summary>
    private static float[]? Levels(string path, CancellationToken stop)
    {
        try
        {
            using var reader = new MediaFoundationReader(path);
            var samples = reader.ToSampleProvider();
            var per = Math.Max(1, (int)(reader.TotalTime.TotalSeconds * samples.WaveFormat.SampleRate / Steps)) * samples.WaveFormat.Channels;
            var block = new float[per];
            var levels = new List<float>(Steps);
            for (int read; !stop.IsCancellationRequested && levels.Count < Steps && (read = samples.Read(block, 0, block.Length)) > 0;)
            {
                double sum = 0;
                for (var i = 0; i < read; i++)
                    sum += block[i] * block[i];
                levels.Add((float)Math.Min(1, Math.Sqrt(sum / read) * 3));
            }
            return levels.Count > 0 ? levels.ToArray() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    private sealed class Disc : FrameworkElement
    {
        private readonly IReadOnlyList<(double Outer, double Inner)> _bands;
        private readonly float[]?[] _levels;
        private readonly Action<int> _play;
        private int _pointed = -1;

        public Disc(IReadOnlyList<Track> songs, Action<int> play)
        {
            _bands = RecordSurface.Bands(songs.Select(s => s.Duration).ToList());
            _levels = new float[]?[songs.Count];
            _play = play;
            Cursor = Cursors.Hand;
        }

        public void Heard(int song, float[]? levels)
        {
            _levels[song] = levels;
            InvalidateVisual();
        }

        public void Point(int song)
        {
            if (song == _pointed)
                return;
            _pointed = song;
            InvalidateVisual();
        }

        private Point Centre => new(ActualWidth / 2, ActualHeight / 2);
        private double Radius => Math.Max(1, Math.Min(ActualWidth, ActualHeight) / 2);

        private int Under(MouseEventArgs e) => RecordSurface.At(_bands, (e.GetPosition(this) - Centre).Length / Radius);

        protected override void OnMouseMove(MouseEventArgs e) => Point(Under(e));

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (Under(e) is var song and >= 0)
                _play(song);
        }

        protected override void OnRender(DrawingContext dc)
        {
            var (centre, radius) = (Centre, Radius);
            dc.DrawEllipse(Grey(12), null, centre, radius, radius);
            for (var s = 0; s < _bands.Count; s++)
            {
                var (outer, inner) = (_bands[s].Outer * radius, _bands[s].Inner * radius);
                var grooves = Math.Max(1, (int)((outer - inner) / 2.2));
                for (var g = 0; g < grooves; g++)
                {
                    // the needle starts at the outer edge, so the song's start is there
                    var level = _levels[s] is { } heard ? heard[(int)((long)g * heard.Length / grooves)] : 0.25f;
                    var shade = (byte)(28 + level * (s == _pointed ? 227 : 150));
                    var at = outer - (g + 0.5) * (outer - inner) / grooves;
                    dc.DrawEllipse(null, new Pen(Grey(shade), 1.3), centre, at, at);
                }
            }
            var label = RecordSurface.Label * 0.94 * radius;
            dc.DrawEllipse((Brush?)TryFindResource("AccentBrush") ?? Brushes.Firebrick, null, centre, label, label);
            dc.DrawEllipse(Grey(12), null, centre, radius * 0.022, radius * 0.022);
        }

        private static SolidColorBrush Grey(byte shade) => new(Color.FromRgb(shade, shade, shade));
    }
}