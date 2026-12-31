using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

/// <summary>Radio, podcasts and audiobooks (MainWindow.Books.cs): the two Library tabs and what is on air. They play on their own player, never through the
/// music queue, so they stay out of history, scrobbles, likes, shuffles and the queue sent to other devices.
/// Starting one pauses the music; starting music takes it off air.</summary>
public partial class MainWindow
{
    private Airwaves? _airwaves;
    private AirStore? _airStore;
    private AirPlayer? _air;
    private RadioPage? _radioPage;
    private PodcastPage? _podcastPage;

    private Station? _onStation;
    private (Show Show, Episode Episode)? _onEpisode;
    private string? _airSong, _airNote;
    private int _songMisses;
    private double _airSpeed = 1, _airSavedAt, _airLeftAt;
    private CancellationTokenSource? _songCancel;
    private readonly DispatcherTimer _airTick = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _songTick = new() { Interval = TimeSpan.FromSeconds(20) };
    private bool _airSeeking, _airDrawing;

    internal Airwaves Airwaves => _airwaves ??= AirArt.Client = new Airwaves();

    internal AirStore AirSaved => _airStore ??= new AirStore(App.SettingsDir);

    private bool AirActive => _onStation is not null || AirSeekable;

    private bool AirPlaying => AirActive && _air?.Playing == true;

    /// <summary>What a server, a feed or a typed address can throw.</summary>
    internal static bool IsAirTrouble(Exception ex) => ex is HttpRequestException or IOException or TimeoutException
        or FormatException or UriFormatException or System.Text.Json.JsonException or InvalidOperationException;

    /// <summary>Two quick presses on a row's button are not a double-click on the row.</summary>
    internal static bool OnButton(object source)
    {
        for (var d = source as DependencyObject; d is not null and not System.Windows.Controls.ListBoxItem;
             d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ButtonBase)
                return true;
        return false;
    }

    private void InitAir()
    {
        _airTick.Tick += (_, _) => AirProgress();
        _songTick.Tick += (_, _) => ReadSong();
        AirBar.PlayButton.Click += (_, _) => AirToggle();
        AirBar.StopButton.Click += (_, _) => AirStop();
        AirBar.BackButton.Click += (_, _) => AirSkip(-15);
        AirBar.AheadButton.Click += (_, _) => AirSkip(30);
        AirBar.SpeedButton.Click += (_, _) => NextSpeed();
        AirBar.ChaptersButton.Click += (_, _) => ShowChapters();
        AirBar.Volume.SetBinding(RangeBase.ValueProperty, new Binding("Value") { Source = VolumeSlider, Mode = BindingMode.TwoWay });
        VolumeSlider.ValueChanged += (_, e) => { if (_air is not null) _air.Volume = e.NewValue; };
        AirBar.Seek.ValueChanged += (_, e) =>
        {
            if (!_airDrawing && !_airSeeking)
                AirSeek(TimeSpan.FromSeconds(e.NewValue));
        };
        AirBar.Seek.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _airSeeking = true));
        AirBar.Seek.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) =>
        {
            _airSeeking = false;
            AirSeek(TimeSpan.FromSeconds(AirBar.Seek.Value));
        }));
        Closed += (_, _) =>
        {
            SaveEpisodePlace();
            SaveBookPlace(share: true);
            _airTick.Stop();
            _songTick.Stop();
            _songCancel?.Cancel();
            _air?.Dispose();
        };
    }

    private AirPlayer Air()
    {
        if (_air is not null)
            return _air;
        _air = new AirPlayer { Volume = VolumeSlider.Value };
        _air.UseDevice(_speaker);
        _air.Changed += AirChanged;
        _air.Ended += AirEnded;
        return _air;
    }

    /// <summary>The media keys while on air; true when it was one of ours to answer.</summary>
    private bool AirButton(Windows.Media.SystemMediaTransportControlsButton button)
    {
        if (!AirActive)
            return false;
        switch (button)
        {
            case Windows.Media.SystemMediaTransportControlsButton.Play when !AirPlaying:
                AirToggle();
                break;
            case Windows.Media.SystemMediaTransportControlsButton.Pause:
                AirHold();
                break;
            case Windows.Media.SystemMediaTransportControlsButton.Stop:
                AirStop();
                break;
            case Windows.Media.SystemMediaTransportControlsButton.Next:
                AirSkip(30);
                break;
            case Windows.Media.SystemMediaTransportControlsButton.Previous:
                AirSkip(-15);
                break;
        }
        return true;
    }

    /// <summary>Previous and next, from the bar, the mini player and the keys: a song, or a stretch of an episode.</summary>
    private void StepBack()
    {
        if (AirActive)
            AirSkip(-15);
        else
        {
            _switchHint = TrackSwitchDirection.Backward;
            RunAsync(PreviousAsync);
        }
    }

    private void StepAhead()
    {
        if (AirActive)
            AirSkip(30);
        else
        {
            _switchHint = TrackSwitchDirection.Forward;
            RunAsync(_playback.NextAsync);
        }
    }

    private void SeekTo(TimeSpan position)
    {
        if (AirActive)
        {
            AirSeek(position);
            AirProgress();
        }
        else
            _playback.Seek(position);
    }

    // ---- the tabs ----

    /// <summary>Esc on the Radio or Podcasts page; false when there is nothing to go back to.</summary>
    private bool AirBack() => _shownPage is null && AirHost.Visibility == Visibility.Visible && !TypingInField
        && (AirHost.Child == _radioPage ? _radioPage?.GoBack() : _podcastPage?.GoBack()) == true;

    /// <summary>Puts the Radio or Podcasts page where the song list is; false for every other part of the library.</summary>
    private bool ShowAir(Section section)
    {
        if (section is not (Section.Radio or Section.Podcasts))
        {
            if (AirHost.Child is not null)
            {
                AirHost.Visibility = Visibility.Collapsed;
                AirHost.Child = null;
                GroupPane.Visibility = ListPane.Visibility = Visibility.Visible;
                ShuffleButton.Visibility = Visibility.Visible;
            }
            return false;
        }
        _ = Airwaves; // the pictures need it
        ApplyAlbumView(picked: false); // puts the shelf and the album page away
        AirHost.Child = section == Section.Radio
            ? _radioPage ??= new RadioPage(this)
            : _podcastPage ??= new PodcastPage(this);
        AirHost.Visibility = Visibility.Visible;
        GroupPane.Visibility = ListPane.Visibility = Visibility.Hidden;
        GroupColumn.Width = new GridLength(0);
        _radioPage?.Refresh();
        foreach (var button in new[] { RerollButton, AlbumOrderButton, AlbumViewButton, ArtistPageButton, MenuButton, ShuffleButton })
            button.Visibility = Visibility.Collapsed;
        return true;
    }

    // ---- on air ----

    internal void PlayStation(Station station)
    {
        LeaveAir();
        HushMusic();
        _realDisc?.MusicStarted();
        _onStation = station;
        _songCancel = new CancellationTokenSource();
        Air().Speed = 1;
        Air().Open(station.Url);
        _songTick.Start();
        ShowOnAir();
        ReadSong();
    }

    internal void PlayEpisode(Show show, Episode episode)
    {
        if (_onEpisode is { } on && on.Show.Feed == show.Feed && on.Episode.Id == episode.Id && _air?.Error is null)
        {
            if (!AirPlaying)
                AirToggle();
            return;
        }
        LeaveAir();
        HushMusic();
        _realDisc?.MusicStarted();
        _onEpisode = (show, episode);
        _airSpeed = AirSaved.Subscribed(show.Feed)?.Speed ?? 1;
        _airSavedAt = _airLeftAt = AirSaved.Progress(show.Feed, episode)?.Seconds ?? 0;
        Air().Speed = _airSpeed;
        Air().Open(episode.Url, TimeSpan.FromSeconds(_airLeftAt));
        ShowOnAir();
    }

    private void HushMusic()
    {
        _video?.Hold();
        if (_playback.Opening)
            _playback.Stop(); // Pause does nothing yet, and the song would start on top
        else if (_playback.State == PlaybackState.Playing)
            _playback.Pause();
    }

    /// <summary>Saves the place and forgets what was on.</summary>
    private void LeaveAir()
    {
        SaveEpisodePlace();
        SaveBookPlace(share: true);
        _songCancel?.Cancel();
        _songTick.Stop();
        _air?.Close();
        _onStation = null;
        _onEpisode = null;
        _onBook = null;
        _airSong = _airNote = null;
        _songMisses = 0;
        _airSpeed = 1;
    }

    internal void AirStop()
    {
        if (!AirActive)
            return;
        LeaveAir();
        EndAir();
    }

    /// <summary>The music bar and the Windows overlay come back.</summary>
    private void EndAir()
    {
        _airTick.Stop();
        AirBar.Visibility = Visibility.Collapsed;
        if (_media is not null)
            _media.Speed = _player.Speed;
        OnPlaybackChanged();
    }

    /// <summary>Pauses, for the sleep timer, a lost speaker or another sound. A live station is closed, so it comes back live.</summary>
    internal void AirHold()
    {
        _video?.Hold();
        if (!AirPlaying)
            return;
        SaveEpisodePlace();
        SaveBookPlace(share: true);
        if (_onStation is not null)
        {
            _songTick.Stop();
            _air!.Close();
            AirChanged();
        }
        else
            _air!.Pause();
    }

    private void AirToggle()
    {
        if (!AirActive)
            return;
        if (AirPlaying)
        {
            AirHold();
            return;
        }
        HushMusic();
        _realDisc?.MusicStarted();
        _airNote = null;
        Air().Volume = VolumeSlider.Value; // the sleep timer may have faded it
        if (_onStation is { } station)
        {
            Air().Open(station.Url);
            _songTick.Start();
            ReadSong();
        }
        else if (_onEpisode is { } on && !Air().Resume())
            Air().Open(on.Episode.Url, TimeSpan.FromSeconds(_airLeftAt)); // it failed, or the sleep timer closed it
        else if (_onBook is not null && !Air().Resume())
            OpenBookAt(_airLeftAt);
    }

    private void AirSkip(double seconds)
    {
        if (AirSeekable)
            AirSeek(AirAt + TimeSpan.FromSeconds(seconds));
        AirProgress();
    }

    private void NextSpeed()
    {
        if (!AirSeekable)
            return;
        double[] speeds = [0.8, 1, 1.2, 1.5, 1.7, 2];
        _airSpeed = speeds[(Array.IndexOf(speeds, _airSpeed) + 1) % speeds.Length];
        Air().Speed = _airSpeed;
        try
        {
            if (_onEpisode is { } on)
                AirSaved.SetSpeed(on.Show.Feed, _airSpeed);
            else
                SaveBookPlace(share: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _airNote = $"Speed not saved: {ex.Message}";
        }
        ShowOnAir();
    }

    private void SaveEpisodePlace()
    {
        if (_onEpisode is not { } on || _air is null || _air.Opening || _air.Error is not null || _air.Duration == TimeSpan.Zero)
            return;
        _airLeftAt = _airSavedAt = _air.Position.TotalSeconds;
        try
        {
            AirSaved.Remember(on.Show.Feed, on.Episode, _airLeftAt, _air.Duration.TotalSeconds);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _airNote = $"Your place is not saved: {ex.Message}";
        }
        _podcastPage?.DrawPlaces();
    }

    private void AirEnded()
    {
        if (_onBook is not null)
        {
            BookPartEnded();
            return;
        }
        if (_onEpisode is { } on)
        {
            try
            {
                AirSaved.SetPlayed(on.Show.Feed, on.Episode, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // the episode just shows as not played
            }
            _onEpisode = null; // nothing left to remember
            _onStation = null;
            _air!.Close();
            _podcastPage?.DrawPlaces();
            EndAir();
        }
        else
        {
            _songTick.Stop();
            _air!.Close();
            _airNote = "The station stopped sending.";
            ShowOnAir();
        }
    }

    private async void ReadSong()
    {
        if (_onStation is not { } station || _songCancel is not { } cancel)
            return;
        var song = await Airwaves.SongAsync(station.Url, cancel.Token);
        if (_onStation != station || cancel.IsCancellationRequested || song == _airSong)
            return;
        if (song is null)
        {
            if (_airSong is null && ++_songMisses == 3)
                _songTick.Stop(); // this station sends no titles, so it is left alone
            return;
        }
        _airSong = song;
        ShowOnAir();
    }

    private void AirChanged()
    {
        if (!AirActive)
            return;
        if (_air!.Error is not null)
            _songTick.Stop();
        ShowOnAir();
    }

    private void ShowOnAir()
    {
        if (!AirActive)
            return;
        var episode = _onEpisode;
        var title = _onBook?.Title ?? episode?.Episode.Title ?? _onStation!.Name;
        var sub = _onBook is not null ? BookLine() : episode?.Show.Title ?? _airSong ?? "Live radio";
        var playing = AirPlaying;
        MiniPlayer.Visibility = Visibility.Collapsed;
        AirBar.Visibility = _controlsHidden ? Visibility.Collapsed : Visibility.Visible;
        AirBar.TitleText.Text = title;
        AirBar.SubText.Text = sub;
        AirBar.TitleText.ToolTip = title;
        AirBar.SubText.ToolTip = sub;
        AirBar.Art.Url = _onBook is { } book ? PictureOf(book) : episode is { } e ? e.Episode.Art ?? e.Show.Art : _onStation!.Art;
        AirBar.PlayButton.Content = playing ? "\uE769" : "\uE768";
        System.Windows.Automation.AutomationProperties.SetName(AirBar.PlayButton, playing ? "Pause" : "Play");
        AirBar.PlayButton.ToolTip = playing ? "Pause (Space)" : "Play (Space)";
        var onEpisode = !AirSeekable ? Visibility.Collapsed : Visibility.Visible;
        AirBar.BackButton.Visibility = AirBar.AheadButton.Visibility = AirBar.SpeedButton.Visibility = onEpisode;
        AirBar.Seek.Visibility = AirBar.ElapsedText.Visibility = AirBar.TotalText.Visibility = onEpisode;
        AirBar.ChaptersButton.Visibility = _onBook is { Chapters.Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        AirBar.SpeedButton.Content = $"{_airSpeed:0.#}\u00D7";
        System.Windows.Automation.AutomationProperties.SetName(AirBar.SpeedButton, $"Speed {_airSpeed:0.#} times");
        if (_media is not null)
        {
            _media.Speed = _airSpeed;
            _media.ShowText(title, sub, playing, live: !AirSeekable);
        }
        _airTick.Start();
        UpdateMini();
        AirProgress();
    }

    private void ShowAirInMini(MiniPlayerWindow mini)
    {
        mini.SongTitle.Text = AirBar.TitleText.Text;
        mini.SongTitle.ToolTip = AirBar.TitleText.Text;
        mini.Artist.Text = AirBar.SubText.Text;
        mini.PlayButton.Content = AirBar.PlayButton.Content;
        mini.PlayButton.ToolTip = AirBar.PlayButton.ToolTip;
        System.Windows.Automation.AutomationProperties.SetName(mini.PlayButton, AirPlaying ? "Pause" : "Play");
        mini.Seek.IsEnabled = AirSeekable;
        mini.Cover.ImageSource = AirBar.Art.Source;
        UpdateMiniProgress();
    }

    private void AirProgress()
    {
        if (!AirActive || _air is null)
            return;
        AirBar.NoteText.Text = _air.Error is { } error ? $"{error} Press play to try again."
            : _air.Opening ? "Connecting..." : _air.Waiting ? "Waiting for more..."
            : _airNote ?? (_sleep.Active && !_sleep.EndOfTrack ? SleepText.Text : "");
        AirBar.NoteText.Visibility = AirBar.NoteText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_mini is not null)
        {
            _mini.Cover.ImageSource = AirBar.Art.Source; // the picture arrives after the title
            UpdateMiniProgress();
        }
        if (!AirSeekable)
            return;
        if (_onBook is not null && BookLine() is var line && AirBar.SubText.Text != line)
        {
            AirBar.SubText.Text = line; // the next chapter
            AirBar.SubText.ToolTip = line;
        }
        var (length, at) = (AirLength, AirAt);
        _media?.KeepTimeline(at, length, AirPlaying && !_air.Opening);
        AirBar.Seek.IsEnabled = length > TimeSpan.Zero;
        if (!_airSeeking && length > TimeSpan.Zero)
        {
            _airDrawing = true;
            AirBar.Seek.Maximum = length.TotalSeconds;
            AirBar.Seek.Value = at.TotalSeconds;
            _airDrawing = false;
        }
        AirBar.ElapsedText.Text = Clock(at);
        AirBar.TotalText.Text = length > TimeSpan.Zero ? Clock(length) : "";
        if (AirPlaying && Math.Abs(at.TotalSeconds - _airSavedAt) >= 10)
        {
            SaveEpisodePlace();
            SaveBookPlace(share: false);
        }

        static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }
}
