using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Pure-dark ambient wall showing the spinning vinyl/CD/cassette cover, song info, and current lyric line.</summary>
public partial class TurntableWallWindow : Window
{
    private readonly MainWindow _main;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private Track? _track;
    private ImageSource? _cover;
    private bool _hasDrawn;

    internal TurntableWallWindow(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        _timer.Tick += (_, _) => Refresh();
        Activated += (_, _) => UpdateTimerState();
        Deactivated += (_, _) => UpdateTimerState();
        StateChanged += (_, _) => UpdateTimerState();
        IsVisibleChanged += (_, _) => UpdateTimerState();
        Loaded += (_, _) =>
        {
            Refresh();
            UpdateTimerState();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            Deck.Release();
        };
    }

    private bool CanAnimate => IsActive && IsVisible && WindowState != WindowState.Minimized;

    private void UpdateTimerState()
    {
        if (CanAnimate)
        {
            Refresh();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void Refresh()
    {
        var (track, state, position, duration, cover, lyric) = _main.TurntableWallState();
        Deck.Look = MainWindow.LastLook;

        var trackChanged = !_hasDrawn || (track is null ? _track is not null : _track is null || !PlaybackController.Same(_track, track));
        if (trackChanged || !ReferenceEquals(_cover, cover))
        {
            _hasDrawn = true;
            _track = track;
            _cover = cover;
            var art = cover ?? (track is null ? null : DefaultCover.For(track, 300));
            var accent = cover is System.Windows.Media.Imaging.BitmapSource bmp && CoverCache.AccentOf(bmp) is { } rgb
                ? Color.FromRgb(rgb.R, rgb.G, rgb.B)
                : Color.FromRgb(0x5F, 0x5E, 0x5A);
            Deck.SetSong(art, accent, track?.Title ?? "", track?.Artist ?? "");
            TitleText.Text = track?.Title ?? "Nothing playing";
            ArtistText.Text = track?.Artist ?? "";
            ArtistText.Visibility = string.IsNullOrWhiteSpace(ArtistText.Text) ? Visibility.Collapsed : Visibility.Visible;
        }

        Deck.Progress = AnalogDecks.Progress(position, duration);
        if (state == PlaybackState.Playing)
            Deck.At(position.TotalSeconds);

        LyricText.Text = lyric ?? "";
        LyricText.Visibility = string.IsNullOrWhiteSpace(lyric) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;
        e.Handled = true;
        Close();
    }

    private void Window_MouseDoubleClick(object sender, MouseButtonEventArgs e) => Close();
}
