using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using DiscusDesktop.Core;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace DiscusDesktop.App;

/// <summary>Plays one movie, or the episodes of one show, from the person's own files (docs/own-video.md). Leaving the page saves the
/// place and stops it. MainWindow.Video.cs keeps it and the music from playing at once.</summary>
public partial class VideoWindow : Window
{
    // what was chosen last, by name, so the next episode starts with the same; kept while Disctop runs. No subtitles is null.
    private static string? _sound, _words;

    private readonly MainWindow _main;
    private readonly IReadOnlyList<VideoFile> _files;
    private readonly AirPlayer _player = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(3) };
    private int _index;
    private MediaPlayer? _source;
    private MediaPlaybackItem? _item;
    private VideoSurface? _surface;
    private Window? _screen;
    private Action? _noteDoes;
    private Point _pointer;
    private int _drawing, _lost;
    private double _keptAt;
    private bool _started, _ended, _seeking, _showing, _moving;

    internal VideoWindow(MainWindow main, OwnedTitle title, IReadOnlyList<VideoFile> files, int index, bool again, bool fromDetails)
    {
        InitializeComponent();
        (_main, Owned, _files, _index, FromDetails) = (main, title, files, index, fromDetails);
        Title = title.Title;
        Volume.SetBinding(RangeBase.ValueProperty, new Binding("Value") { Source = main.VolumeSlider, Mode = BindingMode.TwoWay });
        Volume.ValueChanged += (_, e) => _player.Volume = e.NewValue;
        _player.Volume = main.VolumeSlider.Value;
        _player.Changed += ShowState;
        _player.Ended += Ended;
        _tick.Tick += (_, _) => Tick();
        _idle.Tick += (_, _) => HideBar();
        Seek.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _seeking = true));
        Seek.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
        {
            _seeking = false;
            SeekTo(TimeSpan.FromSeconds(Seek.Value));
        }));
        // after a click the keys are the video's again; with the keyboard the focus stays where it is
        Bar.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler((_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!TracksMenu.IsOpen)
                Stage.Focus();
        })), handledEventsToo: true);
        // the big player lies over the page: nobody sees the picture
        Stage.IsVisibleChanged += (_, _) =>
        {
            if (!Stage.IsVisible && !_moving)
                Hold();
        };
        Closed += (_, _) => Leave();
        ShowFull();
        Loaded += (_, _) =>
        {
            Stage.Focus();
            Open(again);
        };
    }

    internal OwnedTitle Owned { get; }

    /// <summary>It was started on the page of the title, so the way back leads there.</summary>
    internal bool FromDetails { get; }

    internal bool Playing => _player.Playing;

    internal TimeSpan Position => _player.Position;

    internal TimeSpan Duration => _player.Duration;

    internal string Line => Current.Episode is null ? "Video" : Current.Label;

    private VideoFile Current => _files[_index];

    private VideoFile? Next => _index + 1 < _files.Count ? _files[_index + 1] : null;

    // ---- opening ----

    private void Open(bool again)
    {
        Say(null);
        (_source, _item, _keptAt, _started, _ended) = (null, null, 0, false, false);
        NameText.Text = Current.Episode is null ? "" : Current.Label;
        NameText.ToolTip = Current.Name;
        NextButton.Visibility = Next is null ? Visibility.Collapsed : Visibility.Visible;
        if (Next is { } next)
        {
            NextButton.ToolTip = $"Next episode: {next.Label}";
            AutomationProperties.SetName(NextButton, $"Next episode: {next.Label}");
        }
        TracksButton.IsEnabled = false;
        var line = again ? null : _main.VideoOf(Owned).At(Current.Episode);
        _main.VideoStarts();
        _player.UseDevice(_main.SpeakerId);
        _player.Open(new Uri(Current.Path).AbsoluteUri, TimeSpan.FromSeconds(line?.Seconds ?? 0),
            length => OwnVideo.SameCut(line?.Of ?? 0, length.TotalSeconds), Prepare);
        _tick.Start();
    }

    private IMediaPlaybackSource Prepare(MediaPlayer player, MediaSource source)
    {
        foreach (var file in SubtitlesBeside(Current.Path))
        {
            var words = TimedTextSource.CreateFromStream(AsUtf8(file).AsRandomAccessStream());
            // "Alien.en.srt" beside "Alien.mkv" is named "en"
            var name = Path.GetFileNameWithoutExtension(file)[Current.Name.Length..].Trim('.', ' ', '-', '_');
            words.Resolved += (_, e) =>
            {
                foreach (var track in e.Tracks)
                    track.Label = name.Length > 0 ? name : "Subtitles";
            };
            source.ExternalTimedTextSources.Add(words);
        }
        var item = new MediaPlaybackItem(source);
        item.TimedMetadataTracksChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_item == item)
                PickWords();
        });
        player.IsVideoFrameServerEnabled = true;
        player.VideoFrameAvailable += (p, _) =>
        {
            if (Interlocked.Exchange(ref _drawing, 1) == 0) // one at a time: a busy screen skips pictures instead of falling behind
                Dispatcher.BeginInvoke(() => Draw(p), DispatcherPriority.Render);
        };
        player.MediaOpened += (p, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_source == p)
                Opened();
        });
        (_source, _item) = (player, item);
        return item;
    }

    private static IReadOnlyList<string> SubtitlesBeside(string video)
    {
        try
        {
            var name = Path.GetFileNameWithoutExtension(video);
            return Directory.EnumerateFiles(Path.GetDirectoryName(video)!, "*.srt")
                .Where(f => Path.GetFileNameWithoutExtension(f) is var n
                    && (n.Equals(name, StringComparison.OrdinalIgnoreCase) || n.StartsWith(name + ".", StringComparison.OrdinalIgnoreCase)))
                .Where(f => new FileInfo(f).Length < 10_000_000).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Windows takes every subtitle file for UTF-8; many older ones are not.</summary>
    private static MemoryStream AsUtf8(string file)
    {
        var bytes = Array.Empty<byte>();
        try
        {
            bytes = File.ReadAllBytes(file);
            using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, throwOnInvalidBytes: true));
            return new MemoryStream(Encoding.UTF8.GetBytes(reader.ReadToEnd()));
        }
        catch (DecoderFallbackException)
        {
            return new MemoryStream(Encoding.UTF8.GetBytes(Encoding.Latin1.GetString(bytes)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new MemoryStream();
        }
    }

    private static bool Plays(MediaDecoderStatus status) => status is MediaDecoderStatus.FullySupported or MediaDecoderStatus.Degraded;

    private void Opened()
    {
        var sounds = _item!.AudioTracks;
        var able = Enumerable.Range(0, sounds.Count).Where(i => Plays(sounds[i].SupportInfo.DecoderStatus)).ToList();
        if (able.Count > 0)
        {
            var pick = able.FirstOrDefault(i => _sound is not null && Named(sounds[i], i) == _sound, able.Contains(sounds.SelectedIndex) ? sounds.SelectedIndex : able[0]);
            if (pick != sounds.SelectedIndex)
                sounds.SelectedIndex = pick;
        }
        PickWords();
        TracksButton.IsEnabled = true;
        if (_source!.PlaybackSession.NaturalVideoWidth == 0 || _item.VideoTracks.Count > 0 && !_item.VideoTracks.Any(t => Plays(t.SupportInfo.DecoderStatus)))
            Say("Windows cannot show the picture of this file.", "Open in another player", OpenElsewhere);
        else if (sounds.Count > 0 && able.Count == 0)
            Say("Windows cannot play the sound of this file, which is often Dolby or DTS. The picture plays without it.", "Open in another player", OpenElsewhere);
    }

    // ---- the picture ----

    private void Draw(MediaPlayer from)
    {
        _drawing = 0;
        if (from != _source || !_player.Has(from))
            return;
        var (width, height) = ((int)from.PlaybackSession.NaturalVideoWidth, (int)from.PlaybackSession.NaturalVideoHeight);
        if (width == 0 || height == 0)
            return;
        try
        {
            if (_surface is null || _surface.Image.PixelWidth != width || _surface.Image.PixelHeight != height)
            {
                _surface?.Dispose();
                _surface = null;
                _surface = new VideoSurface(width, height);
            }
            Picture.Source = _surface.Image;
            _surface.Draw(target =>
            {
                from.CopyFrameToVideoSurface(target);
                if (_words is not null)
                    from.RenderSubtitlesToSurface(target);
            });
            _lost = 0;
        }
        catch (COMException)
        {
            // the graphics card was reset: made again with the next picture
            _surface?.Dispose();
            _surface = null;
            if (++_lost == 5)
                Say("The picture cannot be shown on this PC's graphics.", "Open in another player", OpenElsewhere);
        }
    }

    // ---- playing ----

    internal void Toggle()
    {
        if (_player.Playing)
        {
            Hold();
            return;
        }
        if (_player.Error is not null)
        {
            Open(again: false);
            return;
        }
        _main.VideoStarts();
        if (_ended)
        {
            _ended = _started = false;
            Say(null);
            _player.Seek(TimeSpan.Zero);
        }
        _player.Resume();
    }

    /// <summary>Pauses and saves the place; nothing when it is not playing.</summary>
    internal void Hold()
    {
        if (!_player.Playing)
            return;
        _player.Pause();
        SavePlace();
    }

    internal void Skip(double seconds) => SeekTo(_player.Position + TimeSpan.FromSeconds(seconds));

    internal void SeekTo(TimeSpan position)
    {
        if (_player.Opening || _player.Error is not null)
            return;
        if (_ended && position < _player.Duration)
        {
            _ended = false;
            Say(null);
        }
        _player.Seek(position);
        ShowTime();
    }

    private void Tick()
    {
        ShowTime();
        if (_player.Opening || !_player.Playing || _player.Duration == TimeSpan.Zero)
            return;
        var (at, length) = (_player.Position.TotalSeconds, _player.Duration.TotalSeconds);
        _main.VideoTime(this);
        if (!_started && at >= OwnVideo.Enough)
        {
            _started = true;
            _main.VideoStatus(this, finished: false);
        }
        if (OwnVideo.AtEnd(at, length) != OwnVideo.AtEnd(_keptAt, length))
            SavePlace(); // the credits began, or it was taken back from there
        else if (Math.Abs(at - _keptAt) >= 10)
            Try(() => _main.Watch.Keep(_main.VideoOf(Owned), Current.Episode, at, length));
        else
            return;
        _keptAt = at;
    }

    private void SavePlace()
    {
        if (_player.Opening || _player.Error is not null || _player.Duration == TimeSpan.Zero)
            return;
        var length = _player.Duration.TotalSeconds;
        var at = _ended ? length : _player.Position.TotalSeconds;
        Try(() => _main.Watch.Leave(_main.VideoOf(Owned), Current.Episode, at, length));
        if (OwnVideo.AtEnd(at, length) && _main.VideoOf(Owned) is var work && _files.All(f => f.Episode is null || work.At(f.Episode)?.Watched == true))
            _main.VideoStatus(this, finished: true);
    }

    private void Try(Action save)
    {
        try
        {
            save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say($"Your place is not saved: {ex.Message}");
        }
    }

    private void Ended()
    {
        _ended = true;
        SavePlace();
        if (Next is { } next)
            Say($"That was {Current.Label}.", $"Play {next.Label}", PlayNext);
    }

    private void PlayNext()
    {
        if (Next is null)
            return;
        SavePlace();
        _player.Close(); // before the next one is the current one, or its place would be saved as that one's
        _index++;
        Open(again: false);
        Stage.Focus();
    }

    private void Leave()
    {
        SavePlace();
        _tick.Stop();
        _idle.Stop();
        _screen?.Close();
        (_source, _item) = (null, null);
        _player.Dispose();
        Picture.Source = null;
        _surface?.Dispose();
        _surface = null;
        _main.VideoLeft(this);
    }

    private void OpenElsewhere()
    {
        Hold();
        _screen?.Close();
        if (!OpenOutside(Current.Path))
            Say("Windows has no other player for this file.");
    }

    /// <summary>In the program Windows opens such files with; false when there is none.</summary>
    internal static bool OpenOutside(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            return false;
        }
    }

    // ---- what is shown ----

    private void ShowState()
    {
        if (_player.Error is not null)
        {
            Picture.Source = null;
            if (File.Exists(Current.Path))
                Say("Windows cannot play this file.", "Open in another player", OpenElsewhere);
            else
                Say("The file is not there any more. Is its drive connected?", "Try again", () => Open(again: false));
        }
        Busy.Visibility = _player.Opening || _player.Waiting ? Visibility.Visible : Visibility.Collapsed;
        PlayButton.Content = _player.Playing ? "\uE769" : "\uE768";
        PlayButton.ToolTip = _player.Playing ? "Pause (Space)" : "Play (Space)";
        AutomationProperties.SetName(PlayButton, _player.Playing ? "Pause" : "Play");
        ShowTime();
        if (_player.Playing)
            WatchIdle();
        else
            ShowBar();
        _main.VideoChanged(this);
    }

    private void ShowTime()
    {
        var length = _player.Duration;
        Seek.IsEnabled = length > TimeSpan.Zero && !_player.Opening;
        ElapsedText.Text = OwnVideo.Clock(_seeking ? Seek.Value : _player.Position.TotalSeconds);
        TotalText.Text = length > TimeSpan.Zero ? OwnVideo.Clock(length.TotalSeconds) : "";
        if (_seeking || length == TimeSpan.Zero)
            return;
        _showing = true;
        Seek.Maximum = length.TotalSeconds;
        Seek.Value = _player.Position.TotalSeconds;
        _showing = false;
    }

    private void Seek_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_showing && !_seeking)
            SeekTo(TimeSpan.FromSeconds(e.NewValue));
    }

    private void Say(string? text, string? button = null, Action? does = null)
    {
        NotePart.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        NoteText.Text = text ?? "";
        NoteButton.Visibility = button is null ? Visibility.Collapsed : Visibility.Visible;
        NoteButton.Content = button;
        _noteDoes = does;
        if (text is not null)
            ShowBar();
    }

    private void Note_Click(object sender, RoutedEventArgs e) => _noteDoes?.Invoke();

    private void Play_Click(object sender, RoutedEventArgs e) => Toggle();

    private void Back_Click(object sender, RoutedEventArgs e) => Skip(-10);

    private void Ahead_Click(object sender, RoutedEventArgs e) => Skip(30);

    private void Next_Click(object sender, RoutedEventArgs e) => PlayNext();

    private void Full_Click(object sender, RoutedEventArgs e) => ToggleFull();

    private void Picture_Click(object sender, MouseButtonEventArgs e)
    {
        Stage.Focus();
        if (e.ClickCount == 2)
            ToggleFull();
    }

    private void Stage_Key(object sender, KeyEventArgs e)
    {
        if (TracksMenu.IsOpen || Keyboard.Modifiers != ModifierKeys.None)
            return;
        ShowBar();
        WatchIdle();
        switch (e.Key)
        {
            case Key.Space when Keyboard.FocusedElement is not ButtonBase:
                Toggle();
                break;
            case Key.Left when Keyboard.FocusedElement is not Slider:
                Skip(-10);
                break;
            case Key.Right when Keyboard.FocusedElement is not Slider:
                Skip(30);
                break;
            case Key.F11:
            case Key.Escape when _screen is not null:
                ToggleFull();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    // ---- full screen ----

    internal void ToggleFull()
    {
        if (_screen is { } open)
        {
            open.Close();
            return;
        }
        var screen = new Window
        {
            Owner = _main, Title = Title, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Background = System.Windows.Media.Brushes.Black, WindowStartupLocation = WindowStartupLocation.CenterOwner, Width = 640, Height = 360, FontSize = FontSize,
        };
        screen.SetResourceReference(ForegroundProperty, "TextFg");
        screen.SetResourceReference(FontFamilyProperty, "UiFont");
        screen.Loaded += (_, _) => screen.WindowState = WindowState.Maximized; // only now it is on the screen Disctop is on
        screen.Closing += (_, _) => _moving = true; // its picture goes out of sight for a moment, which is no reason to pause
        screen.Closed += (_, _) =>
        {
            _screen = null;
            MoveStage(screen, Place);
            ShowBar();
        };
        _screen = screen;
        MoveStage(Place, screen);
        screen.Show();
        Stage.Focus();
        WatchIdle();
    }

    private void MoveStage(FrameworkElement from, FrameworkElement to)
    {
        _moving = true;
        Put(from, null);
        Put(to, Stage);
        _moving = false;
        // behind the bar when it has the whole screen, above it on the page
        Grid.SetRowSpan(PictureBox, _screen is null ? 1 : 2);
        ShowFull();
        Dispatcher.BeginInvoke(() => Stage.Focus());

        static void Put(FrameworkElement place, UIElement? child)
        {
            if (place is Window window)
                window.Content = child;
            else
                ((Border)place).Child = child;
        }
    }

    private void ShowFull()
    {
        FullButton.Content = _screen is null ? "\uE740" : "\uE73F";
        FullButton.ToolTip = _screen is null ? "Full screen (F11)" : "Leave full screen (Esc)";
        AutomationProperties.SetName(FullButton, _screen is null ? "Full screen" : "Leave full screen");
    }

    private void Stage_MouseMove(object sender, MouseEventArgs e)
    {
        var at = e.GetPosition(Stage);
        if (at == _pointer)
            return; // Windows says so too when something changes under a still pointer
        _pointer = at;
        ShowBar();
        WatchIdle();
    }

    private void WatchIdle()
    {
        _idle.Stop();
        if (_screen is not null && _player.Playing)
            _idle.Start();
    }

    private void HideBar()
    {
        _idle.Stop();
        if (_screen is null || !_player.Playing || TracksMenu.IsOpen || _seeking)
            return;
        if (Bar.IsKeyboardFocusWithin)
            Stage.Focus();
        Bar.Visibility = Visibility.Collapsed;
        Stage.Cursor = Cursors.None;
    }

    private void ShowBar()
    {
        Bar.Visibility = Visibility.Visible;
        Stage.Cursor = null;
    }

    // ---- sound and subtitles ----

    private static string Named(IMediaTrack track, int index)
    {
        var language = track.Language is "und" ? "" : track.Language;
        try
        {
            if (!string.IsNullOrEmpty(language))
                language = System.Globalization.CultureInfo.GetCultureInfo(language).DisplayName;
        }
        catch (System.Globalization.CultureNotFoundException)
        {
            // shown as it is written
        }
        var parts = new[] { language, track.Label }.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList();
        return parts.Count > 0 ? string.Join(", ", parts) : $"Track {index + 1}";
    }

    private static bool Shown(TimedMetadataTrack track) => track.TimedMetadataKind is TimedMetadataKind.Subtitle or TimedMetadataKind.Caption or TimedMetadataKind.ImageSubtitle;

    private void PickWords()
    {
        var tracks = _item!.TimedMetadataTracks;
        var done = false;
        for (var i = 0; i < tracks.Count; i++)
            if (Shown(tracks[i]))
            {
                var on = !done && _words is not null && Named(tracks[i], i) == _words;
                done |= on;
                tracks.SetPresentationMode((uint)i, on ? TimedMetadataTrackPresentationMode.PlatformPresented : TimedMetadataTrackPresentationMode.Disabled);
            }
    }

    private void Tracks_Click(object sender, RoutedEventArgs e)
    {
        if (_item is not { } item)
            return;
        Tracks.Children.Clear();
        void Head(string text) => Tracks.Children.Add(new TextBlock { Text = text, Margin = new Thickness(12, 8, 12, 4), FontWeight = FontWeights.SemiBold });
        void Choice(string text, bool on, Action pick, bool able = true)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock { Text = on ? "\u2713" : "", Width = 22 });
            line.Children.Add(new TextBlock { Text = text });
            var button = new Button { Content = line, Style = (Style)FindResource("MenuBtn"), IsEnabled = able };
            AutomationProperties.SetName(button, on ? $"{text}, chosen" : text);
            button.Click += (_, _) =>
            {
                TracksMenu.IsOpen = false;
                pick();
                Stage.Focus();
            };
            Tracks.Children.Add(button);
        }

        Head("Sound");
        var sounds = item.AudioTracks;
        if (sounds.Count == 0)
            Choice("No sound in this file", false, () => { }, able: false);
        for (var i = 0; i < sounds.Count; i++)
        {
            var (at, name, able) = (i, Named(sounds[i], i), Plays(sounds[i].SupportInfo.DecoderStatus));
            Choice(able ? name : $"{name} (Windows cannot play it)", able && sounds.SelectedIndex == i, () => (sounds.SelectedIndex, _sound) = (at, name), able);
        }
        Head("Subtitles");
        var words = item.TimedMetadataTracks.Select((t, i) => (Track: t, Name: Named(t, i))).Where(t => Shown(t.Track)).Select(t => t.Name).Distinct().ToList();
        void Pick(string? name)
        {
            _words = name;
            PickWords();
            if (!_player.Playing)
                _player.Seek(_player.Position); // draws the picture again, with them or without
        }
        Choice(words.Count == 0 ? "None in this file or beside it" : "Off", words.Count > 0 && !words.Contains(_words!), () => Pick(null), able: words.Count > 0);
        foreach (var name in words)
            Choice(name, name == _words, () => Pick(name));
        TracksMenu.IsOpen = true;
        Dispatcher.BeginInvoke(() => Tracks.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled)?.Focus(), DispatcherPriority.Input);
    }

    private void Tracks_Key(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            TracksMenu.IsOpen = false;
            TracksButton.Focus();
        }
        else if (e.Key is Key.Down or Key.Up)
            (Keyboard.FocusedElement as UIElement)?.MoveFocus(new TraversalRequest(e.Key == Key.Down ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous));
        else
            return;
        e.Handled = true;
    }
}
