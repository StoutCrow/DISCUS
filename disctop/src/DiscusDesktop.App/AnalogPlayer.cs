using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>What the display of a machine is lit in.</summary>
internal sealed record DisplayColours(Color Bright, Color Soft)
{
    public static DisplayColours Of(AnalogLook look) => look switch
    {
        AnalogLook.Cd => new(Color.FromRgb(0x8F, 0xF3, 0xFF), Color.FromRgb(0x4F, 0xB9, 0xCC)),
        AnalogLook.Cassette => new(Color.FromRgb(0xB8, 0xFF, 0x9E), Color.FromRgb(0x6F, 0xC0, 0x5A)),
        AnalogLook.Vinyl => new(Color.FromRgb(0xFF, 0xC8, 0x77), Color.FromRgb(0xD9, 0x9A, 0x4A)),
        _ => new(Color.FromRgb(0xF4, 0xF4, 0xF6), Color.FromRgb(0xB9, 0xB9, 0xC2)),
    };
}

/// <summary>Which lines the display shows; what is off leaves its room to the lyrics.</summary>
internal sealed record DisplayLines(bool Clock = true, bool Details = true, bool Lyrics = true, bool Quality = true, bool Next = true);

/// <summary>The big player. With Analog mode on it is a machine: the turning deck, keys, volume, and a display with the song and the
/// lyrics. Off, the same things lie flat beside the cover. It knows nothing of playback: the window sets what it shows and listens to what is pressed. The lyrics view is the window's own, put in <see cref="LyricsPlace"/>.</summary>
internal sealed class AnalogPlayer : Grid
{
    // sizes of the display's words, in units of the machine (4 pixels each on a full HD screen)
    private const double TitleSize = 12, ArtistSize = 7.5, AlbumSize = 6, ClockSize = 7, SmallSize = 5.2, LyricSize = 7.4;

    private readonly MachinePanel _panel = new();
    private readonly MachineKeyButton[] _looks = [new(), new(), new()];
    private readonly MachineKeyButton _previous = new(), _play = new(), _next = new(), _exit = new();
    private readonly AnalogSwitch _power = new();
    private readonly Border _cover = new() { CornerRadius = new CornerRadius(10) };
    private readonly MachineSlider _volume = new() { Kind = MachineSliderKind.Volume, Maximum = 1, SmallChange = 0.05, LargeChange = 0.1 };
    private readonly MachineSlider _line = new() { Kind = MachineSliderKind.Line, Maximum = 1, SmallChange = 0.01, LargeChange = 0.1 };
    private readonly TextBlock _powerWord = Word("ANALOG MODE"), _volumeWord = Word("VOLUME");
    private readonly TextBlock _clock = Text(), _quality = Text(), _title = Text(), _artist = Text(), _album = Text(), _played = Text(), _left = Text(),
        _upNext = Text(), _place = Text();
    private readonly DockPanel _display = new() { LastChildFill = true, ClipToBounds = true };
    private readonly Grid _top, _times, _bottom;
    private readonly DropShadowEffect _glow = new() { ShadowDepth = 0, BlurRadius = 10, Opacity = 0.55 };

    private AnalogLook _look = AnalogLook.Vinyl;
    private DisplayLines _lines = new();
    private bool _playing;

    public AnalogPlayer()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        _title.FontWeight = FontWeights.SemiBold;
        _artist.FontWeight = _clock.FontWeight = _played.FontWeight = _left.FontWeight = FontWeights.Medium;
        _top = Ends(_clock, _quality);
        _times = Ends(_played, _left);
        _bottom = Ends(_upNext, _place);
        DockPanel.SetDock(_bottom, Dock.Bottom);
        _display.Children.Add(_bottom);
        foreach (var line in new UIElement[] { _top, _title, _artist, _album, _line, _times })
        {
            DockPanel.SetDock(line, Dock.Top);
            _display.Children.Add(line);
        }
        _display.Children.Add(LyricsPlace);

        UIElement[] parts = [_cover, _display, _power, _powerWord, .. _looks, _previous, _play, _next, _volumeWord, _volume, _exit];
        foreach (var part in parts)
            _panel.Children.Add(part);
        Children.Add(Deck);
        Children.Add(_panel);
        Deck.HorizontalAlignment = HorizontalAlignment.Left;
        Deck.VerticalAlignment = VerticalAlignment.Top;

        AutomationProperties.SetName(_volume, "Volume");
        AutomationProperties.SetName(_line, "Position in the song");
        _exit.Visibility = Visibility.Collapsed;
        for (var i = 0; i < 3; i++)
        {
            var look = (AnalogLook)(i + 1);
            _looks[i].Click += (_, _) => LookPicked?.Invoke(look);
        }
        // Checked, not Click: a screen reader sets it without clicking. Apply() setting it changes nothing.
        _power.Checked += (_, _) =>
        {
            if (_look == AnalogLook.Cover)
                Switched?.Invoke(true);
        };
        _power.Unchecked += (_, _) =>
        {
            if (_look != AnalogLook.Cover)
                Switched?.Invoke(false);
        };
        _previous.Click += (_, _) => Previous?.Invoke();
        _play.Click += (_, _) => PlayPause?.Invoke();
        _next.Click += (_, _) => Next?.Invoke();
        _exit.Click += (_, _) => ExitFullScreen?.Invoke();
        _volume.Chosen += v => VolumePicked?.Invoke(v);
        _line.Chosen += v => Seek?.Invoke(v);
        SizeChanged += (_, _) => FitText();
        Apply();
    }

    /// <summary>One of the three machines was picked.</summary>
    public event Action<AnalogLook>? LookPicked;
    /// <summary>Analog mode was switched on or off.</summary>
    public event Action<bool>? Switched;
    public event Action? Previous, PlayPause, Next, ExitFullScreen;
    public event Action<double>? VolumePicked;
    /// <summary>A place in the song was chosen, 0 to 1.</summary>
    public event Action<double>? Seek;

    /// <summary>The machine and what turns; the window calls its At on every screen refresh.</summary>
    public AnalogDeck Deck { get; } = new();

    /// <summary>Where the window puts its lyrics view. Its size follows the lines that are shown.</summary>
    public Decorator LyricsPlace { get; } = new Border { ClipToBounds = true };

    /// <summary>Something is being dragged, so full screen must not hide its pointer.</summary>
    public bool Held => _volume.Held || _line.Held;

    public DisplayColours Colours => DisplayColours.Of(_look);

    public AnalogLook Look
    {
        get => _look;
        set
        {
            if (_look == value)
                return;
            _look = value;
            Apply();
        }
    }

    public DisplayLines Lines
    {
        set
        {
            _lines = value;
            Apply();
        }
    }

    public bool FullScreen
    {
        set => _exit.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The light around the words costs a little drawing; off with Reduced effects.</summary>
    public bool Glow
    {
        set
        {
            foreach (var word in new[] { _clock, _title, _artist })
                word.Effect = value ? _glow : null;
        }
    }

    /// <summary>The mixtape in the cassette deck: its shell and label stand in for the song's.</summary>
    public (Color Shell, string Name, string Side)? Tape { get; set; }

    public void SetSong(Track? track, ImageSource? cover, Color accent, string? badge, Track? next, int index, int count)
    {
        Deck.SetSong(cover, Tape?.Shell ?? accent, Tape?.Name ?? track?.Title ?? "", Tape?.Side ?? track?.Artist ?? "");
        Brush picture = cover is null ? new SolidColorBrush(accent) : new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        _cover.Background = picture;
        _title.Text = track?.Title ?? "Nothing playing";
        _artist.Text = track?.Artist ?? "";
        _album.Text = track is null ? "" : SongFacts.Album(track);
        _quality.Text = track is null ? "" : SongFacts.Quality(track, badge);
        _upNext.Text = next is null ? "" : "Up next: " + string.Join(", ", new[] { next.Title, next.Artist }.Where(s => !string.IsNullOrWhiteSpace(s)));
        _place.Text = SongFacts.Place(index, count);
        Apply();
    }

    public void SetPlaying(bool playing)
    {
        _playing = playing;
        ApplyKeys();
    }

    public void SetVolume(double volume)
    {
        if (!_volume.Held)
            _volume.Value = volume;
    }

    /// <summary>A few times a second is enough: the words change once a second and the needle hardly moves.</summary>
    public void SetPosition(TimeSpan position, TimeSpan duration)
    {
        var progress = AnalogDecks.Progress(position, duration);
        Deck.Progress = progress;
        if (!_line.Held)
            _line.Value = progress;
        (_played.Text, _left.Text) = SongFacts.Times(_line.Held ? _line.Value * duration : position, duration);
        _clock.Text = DateTime.Now.ToShortTimeString();
    }

    // ---- inside ----

    private void Apply()
    {
        var plain = _look == AnalogLook.Cover;
        Deck.Look = _look;
        Deck.Visibility = plain ? Visibility.Collapsed : Visibility.Visible;
        _cover.Visibility = plain ? Visibility.Visible : Visibility.Collapsed;
        MachinePanel.SetPlace(_cover, new(34, 35, 200, 200));
        _power.IsChecked = !plain;
        foreach (var key in _looks)
            key.Visibility = plain ? Visibility.Collapsed : Visibility.Visible;
        _volumeWord.Visibility = plain ? Visibility.Collapsed : Visibility.Visible;
        _volume.Look = _look;
        var at = AnalogMachine.LayoutOf(_look);
        MachinePanel.SetPlace(_display, new(at.Display.X + 7, at.Display.Y + 5, at.Display.Width - 14, at.Display.Height - 8));
        MachinePanel.SetPlace(_power, at.Power.Grown(3));
        MachinePanel.SetPlace(_powerWord, new(at.Power.X - 8, at.Power.Y + at.Power.Height + 1.5, at.Power.Width + 16, 8));
        MachinePanel.SetPlace(_volume, at.Volume);
        MachinePanel.SetPlace(_volumeWord, _look == AnalogLook.Cassette
            ? new(at.Volume.X, at.Volume.Y + at.Volume.Height + 0.5, 40, 8)
            : new(at.Volume.X - 6, at.Volume.Y - 9, at.Volume.Width + 12, 8));
        _volumeWord.HorizontalAlignment = _look == AnalogLook.Cassette ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        _powerWord.Foreground = _volumeWord.Foreground = new SolidColorBrush(_look is AnalogLook.Cd or AnalogLook.Cover ? Color.FromRgb(0xDF, 0xE3, 0xEA) : Color.FromRgb(0x2B, 0x2B, 0x2E));

        var (bright, soft) = (new SolidColorBrush(Colours.Bright), new SolidColorBrush(Colours.Soft));
        _title.Foreground = _artist.Foreground = _line.Foreground = _volume.Foreground = bright;
        LyricsPlace.Resources["TextFg"] = LyricsPlace.Resources["AccentBrush"] = bright; // the lyrics view takes its colours from these
        LyricsPlace.Resources["SubtleFg"] = soft;
        LyricsPlace.Resources["LyricDisplay"] = true;
        foreach (var word in new[] { _clock, _quality, _album, _played, _left, _upNext, _place })
            word.Foreground = soft;
        _glow.Color = Colours.Bright;

        static Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        _clock.Visibility = If(_lines.Clock);
        _quality.Visibility = If(_lines.Quality);
        _top.Visibility = If(_lines.Clock || _lines.Quality);
        _album.Visibility = If(_lines.Details && _album.Text.Length > 0);
        _artist.Visibility = If(_artist.Text.Length > 0);
        _bottom.Visibility = If(_lines.Next && (_upNext.Text.Length > 0 || _place.Text.Length > 0));
        LyricsPlace.Visibility = If(_lines.Lyrics);
        ApplyKeys();
    }

    private void ApplyKeys()
    {
        string[] names = ["VINYL", "CD", "CASSETTE"], spoken = ["Vinyl", "CD", "Cassette"];
        for (var i = 0; i < 3; i++)
            Show(_looks[i], (MachineKey)i, (int)_look == i + 1, names[i], (int)_look == i + 1 ? spoken[i] + ", chosen" : spoken[i]);
        Show(_previous, MachineKey.Previous, false, "", "Previous song");
        Show(_play, _playing ? MachineKey.Pause : MachineKey.Play, _playing && _look != AnalogLook.Cover, "", _playing ? "Pause" : "Play");
        Show(_next, MachineKey.Next, false, "", "Next song");
        Show(_exit, MachineKey.Exit, false, "EXIT FULL SCREEN", "Exit full screen");

        void Show(MachineKeyButton key, MachineKey what, bool down, string words, string name)
        {
            key.Show(_look, what, down, words);
            AutomationProperties.SetName(key, name);
            key.ToolTip = what == MachineKey.Exit ? "Exit full screen (Esc)" : words.Length > 0 ? null : name;
        }
    }

    /// <summary>The words are set at their real size rather than stretched, so that they stay sharp.</summary>
    private void FitText()
    {
        var scale = MachinePanel.ScaleFor(new Size(ActualWidth, ActualHeight));
        if (scale <= 0)
            return;
        void Size(TextBlock word, double units, double above = 0)
        {
            word.FontSize = Math.Max(1, units * scale);
            word.Margin = new Thickness(0, above * scale, 0, 0);
        }
        Size(_clock, ClockSize);
        Size(_quality, SmallSize);
        Size(_title, TitleSize, 0.5);
        Size(_artist, ArtistSize);
        Size(_album, AlbumSize, 0.5);
        Size(_played, SmallSize);
        Size(_left, SmallSize);
        Size(_upNext, SmallSize);
        Size(_place, SmallSize);
        Size(_powerWord, 4.6);
        Size(_volumeWord, 4.6);
        _line.Height = 7 * scale;
        _place.Margin = new Thickness(4 * scale, 0, 0, 0);
        LyricsPlace.Margin = new Thickness(0, 3 * scale, 0, 2 * scale);
        LyricsPlace.Resources["LyricSize"] = LyricSize * scale;
        _glow.BlurRadius = 2.6 * scale;
    }

    private static TextBlock Text() => new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom };

    private static TextBlock Word(string word) => new() { Text = word, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };

    /// <summary>One text at each end of a line; the left one gives way.</summary>
    private static Grid Ends(TextBlock left, TextBlock right)
    {
        var line = new Grid { ColumnDefinitions = { new() { Width = new(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } } };
        SetColumn(right, 1);
        line.Children.Add(left);
        line.Children.Add(right);
        return line;
    }
}
