using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Metadata;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>Follows a record, CD or tape on the user's own player: its songs and sides, the lyrics and the liner notes, and what was
/// heard goes into the listening history (docs/real-discs.md). Shown as a page of the main window; it keeps counting when the
/// page is left, until it is closed.</summary>
public partial class RealDiscWindow : Window
{
    private sealed class SongRow(Track track, string? heading) : INotifyPropertyChanged
    {
        private bool _current;

        public Track Track => track;
        public string? Heading => heading;

        public bool IsCurrent
        {
            get => _current;
            set
            {
                if (_current == value)
                    return;
                _current = value;
                PropertyChanged?.Invoke(this, new(nameof(IsCurrent)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public override string ToString() => string.Join(", ", new[] { heading, track.Title, track.DurationText }.Where(s => !string.IsNullOrEmpty(s)));
    }

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private const double Anchor = 0.35;

    private readonly MainWindow _main;
    private readonly LibraryGroup _album;
    private readonly LibraryService? _service; // null: the album is not in the library
    private readonly DiscStore _store = new(App.SettingsDir);
    private readonly CancellationTokenSource _closing = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly LyricStage _stage;
    private readonly Dictionary<string, Task<Lyrics?>> _found = [];

    private DiscSession? _session;
    private IReadOnlyList<Track> _library = [];
    private List<SongRow> _rows = [];
    private LinerNotesView? _notes;
    private bool _marked; // the sides are the user's own
    private bool _sidesKnown;
    private long _ticked;
    private string _note = ""; // why the disc was paused, or what went wrong

    private Track? _wordsFor;
    private Lyrics? _words;
    private List<LyricRow> _lines = [];
    private int _line = -1;
    private bool _drawing;
    private TimeSpan _drawn;
    private long _drawUntil;

    internal OwnedDisc Disc { get; }

    internal bool Following => _session is { Running: true };

    internal RealDiscWindow(MainWindow main, OwnedDisc disc, LibraryGroup album, LibraryService? service)
    {
        InitializeComponent();
        (_main, Disc, _album, _service) = (main, disc, album, service);
        Owner = main;
        Title = disc.Album;
        DiscText.Text = string.Join(" \u00b7 ", new[] { disc.Artist, $"your {Word}" }.Where(s => s.Length > 0));
        Cover.Subject = album.Cover;
        _stage = new LyricStage(Words) { Anchor = Anchor };
        _timer.Tick += (_, _) => Follow();
        Root.PreviewKeyDown += Root_KeyDown;
        Root.IsVisibleChanged += (_, _) => Draw();
        Closed += (_, _) =>
        {
            StopFollowing();
            _closing.Cancel();
            _timer.Stop();
            _notes?.Stop();
            Draw(off: true);
        };
        Show(null);
        _ = LoadAsync();
    }

    private string Word => Disc.Format switch { "cd" => "CD", "tape" => "tape", _ => "record" };

    // ---- the songs ----

    private async Task LoadAsync()
    {
        try
        {
            if (_service is not null)
                _library = (await _service.GroupTracksAsync(_album, _closing.Token)).Tracks;
        }
        catch (Exception)
        {
            // the server is away, or the files are: the disc's own song list may still be found
        }
        if (_closing.IsCancellationRequested)
            return;
        Fill();
        if (!App.Settings.LinerNotes || !_store.ShouldAsk(Disc, DateTime.UtcNow))
            return;
        _note = "Looking up what is on the disc...";
        Show(_session);
        var trouble = "";
        try
        {
            var client = new SongInfoClient(Http);
            _store.Keep(Disc, await client.PressingAsync(Disc, _library.Count, _closing.Token), DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            trouble = SongInfoClient.Explain(ex) + " The disc could not be looked up.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            trouble = $"Could not keep the song list: {ex.Message}";
        }
        if (_closing.IsCancellationRequested)
            return;
        _note = trouble;
        if (_session is null or { Waiting: true, Index: 0, Finished: false })
            Fill(); // a disc already going keeps the list it was started with
        else
            Show(_session);
    }

    private void Fill()
    {
        var pressing = _store.Find(Disc);
        var songs = DiscSongs.Of(Disc.Artist, Disc.Album, _library, pressing);
        // a CD is one side unless its release says there are more discs
        _sidesKnown = Disc.Format == "cd" || songs.Any(s => s.Side > 0) || pressing is { SidesKnown: true };
        var marks = _sidesKnown ? null : _store.SideStarts(Disc, songs.Count);
        _marked = marks is { Count: > 0 };
        if (_marked)
            songs = DiscSongs.Of(Disc.Artist, Disc.Album, _library, pressing, marks);
        if (_session is { } old)
        {
            old.Counted -= _main.DiscCounted;
            old.Rested -= _main.DiscRested;
        }
        _session = songs.Count == 0 ? null : new DiscSession(songs);
        if (_session is { } session)
        {
            session.Counted += _main.DiscCounted;
            session.Rested += _main.DiscRested;
        }
        Rows();
        Show(_session);
    }

    private void Rows()
    {
        var songs = _session?.Songs ?? [];
        _rows = songs.Select((s, i) => new SongRow(s.Track,
            _session!.Sides > 1 && (i == 0 || songs[i - 1].Side != s.Side) ? SideName(s.Side) : null)).ToList();
        SongList.ItemsSource = _rows;
    }

    private string SideName(int side) => Disc.Format == "cd" ? $"Disc {side + 1}" : $"Side {(char)('A' + side)}";

    // ---- following ----

    /// <summary>Hands the time since the last look to the session. Called every second, also while the page is out of view, and
    /// on every frame while the lyrics move.</summary>
    private void Follow()
    {
        if (_session is not { } session)
            return;
        var passed = Stopwatch.GetElapsedTime(_ticked);
        _ticked = Stopwatch.GetTimestamp();
        var (song, waiting) = (session.Index, session.Waiting);
        if (!session.Tick(passed, DateTimeOffset.UtcNow))
            _note = "Paused, because this PC was asleep. Double-click the song you hear to go on.";
        else if ((song, waiting) != (session.Index, session.Waiting))
            _note = ""; // it was about the song before
        if (!session.Running || (song, waiting) != (session.Index, session.Waiting))
            Show(session);
        else
            ShowClock(session);
        Draw();
    }

    /// <summary>Does something to the session at this moment, then shows it.</summary>
    private void Do(Action<DiscSession> act)
    {
        if (_session is not { } session)
            return;
        if (session.Running)
            Follow();
        _note = "";
        act(session);
        _ticked = Stopwatch.GetTimestamp();
        Show(session);
        Draw(moved: true);
    }

    private void Start(int song) => Do(session =>
    {
        _main.HushForDisc();
        session.Start(song, DateTimeOffset.UtcNow);
    });

    private void Main_Click(object sender, RoutedEventArgs e) => Go();

    private void Go()
    {
        if (_session is { Waiting: true } waiting)
            Start(waiting.Index);
        else if (_session is { Running: true })
            Do(session => session.Hold());
        else
            Do(session =>
            {
                _main.HushForDisc();
                session.Resume();
            });
    }

    private void Next_Click(object sender, RoutedEventArgs e) => Do(session =>
    {
        _main.HushForDisc();
        session.Next(DateTimeOffset.UtcNow);
    });

    private void Nudge_Click(object sender, RoutedEventArgs e) =>
        Nudge(double.Parse((string)((Button)sender).Tag, System.Globalization.CultureInfo.InvariantCulture));

    private void Nudge(double seconds) => Do(session => session.Shift(TimeSpan.FromSeconds(seconds), DateTimeOffset.UtcNow));

    private void End_Click(object sender, RoutedEventArgs e) => Do(session =>
    {
        if (!session.EndSide())
            return;
        KeepSides(session.Songs);
        _marked = true;
        Rows();
    });

    private void Sides_Click(object sender, RoutedEventArgs e)
    {
        KeepSides(null);
        _session?.Hold(); // what was heard is written down before the list is made again
        _note = "";
        Fill();
        Draw();
    }

    private void KeepSides(IReadOnlyList<DiscSong>? songs)
    {
        try
        {
            _store.KeepSides(Disc, songs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _note = $"Could not keep the sides: {ex.Message}";
        }
    }

    /// <summary>Disctop plays something itself now.</summary>
    internal void MusicStarted()
    {
        if (!Following)
            return;
        Do(session => session.Hold());
        _note = "Paused, because Disctop started playing.";
        Show(_session);
    }

    /// <summary>Writes down what was heard, when the page or the app closes.</summary>
    internal void StopFollowing()
    {
        if (!Following)
            return;
        _session!.Tick(Stopwatch.GetElapsedTime(_ticked), DateTimeOffset.UtcNow);
        _session.Hold();
        _timer.Stop();
        _main.KeepAwakeForDisc();
    }

    private void SongList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(SongList, d) is ListBoxItem item)
            Start(SongList.ItemContainerGenerator.IndexFromContainer(item));
    }

    private void SongList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || SongList.SelectedIndex < 0)
            return;
        e.Handled = true;
        Start(SongList.SelectedIndex);
    }

    private void Root_KeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None)
            return;
        if (e.Key == Key.Space && Keyboard.FocusedElement is not ButtonBase && MainButton.IsEnabled)
            Go();
        else if (e.Key == Key.OemPeriod)
            Nudge(0.5);
        else if (e.Key == Key.OemComma)
            Nudge(-0.5);
        else
            return;
        e.Handled = true;
    }

    // ---- what is shown ----

    private void Show(DiscSession? session)
    {
        MainButton.IsEnabled = session is not null;
        var going = session is { Waiting: false };
        _timer.IsEnabled = Following;
        _main.KeepAwakeForDisc();
        var parts = session is { Sides: > 1 };
        var side = session is null || !parts ? null : SideName(session.Songs[session.Index].Side);
        var named = side is null ? null : char.ToLowerInvariant(side[0]) + side[1..];
        MainButton.Content = session is null or { Waiting: true } ? named is null ? "Start" : $"Start {named}" : session.Running ? "Pause" : "Resume";
        NextButton.IsEnabled = session is { HasNext: true };
        EndButton.Visibility = going && !_sidesKnown && !_marked ? Visibility.Visible : Visibility.Collapsed;
        SidesButton.Visibility = _marked ? Visibility.Visible : Visibility.Collapsed;
        Nudges.IsEnabled = going;
        for (var i = 0; i < _rows.Count; i++)
            _rows[i].IsCurrent = going && i == session!.Index;
        if (going)
            SongList.ScrollIntoView(_rows[session!.Index]);

        SongText.Text = session is null ? "" : session.Waiting ? side ?? "" : session.Song.Title;
        StatusText.Text = _note.Length > 0 ? _note
            : session is null ? NoSongs()
            : session.Finished ? $"That was the end of the {Word}."
            : session.Waiting && session.Index > 0 ? $"{(Disc.Format == "cd" ? $"Put {named} in" : $"Turn it over: {named} is next")}. Press Start at its first note."
            : session.Waiting ? $"Play the {Word} on your own player. Press Start at the first note, or double-click the song you hear."
            : !session.Running ? "Paused. Press Resume when the music goes on, or double-click the song you hear."
            : session.Song.Duration <= TimeSpan.Zero ? "Nobody wrote down how long this song is. Press \"Next song starts now\" when it ends."
            : !_sidesKnown && !_marked ? "Press \"The side ends here\" when the side is over: Disctop does not know where that is."
            : _words is { Synced: true } ? "Out of step? Click the line you hear."
            : "Out of step? Double-click a song at its first note.";
        ShowClock(session);
        ShowWords(session);
    }

    private string NoSongs() => _service is not null && _library.Count == 0 && _album.Count > 0 ? "The songs of this album could not be read."
        : !App.Settings.LinerNotes ? "Disctop does not know what is on this disc. Turn on liner notes in Settings to look it up online."
        : _store.ShouldAsk(Disc, DateTime.UtcNow) ? "Looking up what is on the disc..."
        : "MusicBrainz does not know what is on this disc, so it cannot be followed.";

    private void ShowClock(DiscSession? session)
    {
        ClockText.Text = session is null or { Waiting: true } ? ""
            : session.Song.DurationText is { Length: > 0 } length ? $"{Clock(session.Position)} of {length}" : Clock(session.Position);

        static string Clock(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }

    // ---- lyrics ----

    private Task<Lyrics?> Find(Track track) =>
        _found.TryGetValue(track.Id, out var known) ? known : _found[track.Id] = FindAsync(track);

    private async Task<Lyrics?> FindAsync(Track track) => (await _main.DiscLyricsAsync(track))?.WithBreaks();

    private async void ShowWords(DiscSession? session)
    {
        var song = session?.Song;
        if (song == _wordsFor)
            return;
        _wordsFor = song;
        SetWords(null, song is null ? "" : "Looking for lyrics...");
        if (song is null)
            return;
        Lyrics? words = null;
        var trouble = "";
        try
        {
            words = await Find(song);
        }
        catch (Exception ex)
        {
            _found.Remove(song.Id); // asked again the next time
            trouble = $"The lyrics could not be loaded: {ex.Message}";
        }
        if (_wordsFor != song || _closing.IsCancellationRequested)
            return;
        SetWords(words, trouble.Length > 0 ? trouble
            : words is null ? "No lyrics for this song."
            : !words.Synced ? "These lyrics have no times, so they do not follow the music."
            : words.Credit is { } from ? $"Lyrics: {from}" : "");
        Show(_session); // what helps when out of step depends on the lyrics
        if (session!.Index + 1 < session.Songs.Count)
            _ = Find(session.Songs[session.Index + 1].Track); // there when it starts
    }

    private void SetWords(Lyrics? words, string note)
    {
        _stage.Reset();
        _words = words;
        _line = -1;
        _lines = words?.Lines.Select(l => new LyricRow(l)).ToList() ?? [];
        Words.ItemsSource = _lines;
        WordsNote.Text = note;
        Pad();
        Draw(moved: true);
    }

    private void Words_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Pad();
        _stage.Invalidate();
        Draw(moved: true);
    }

    /// <summary>Room for the first and the last line to reach the place where the current one is held.</summary>
    private void Pad() => Words.Padding = _words is { Synced: true }
        ? new Thickness(4, Words.ActualHeight * Anchor, 4, Words.ActualHeight * (1 - Anchor)) : new Thickness(4, 0, 4, 16);

    private void Words_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(Words, d) is ListBoxItem { DataContext: LyricRow row })
            Hear(row);
    }

    private void Words_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Words.SelectedItem is not LyricRow row)
            return;
        e.Handled = true;
        Hear(row);
    }

    /// <summary>This line is being sung now.</summary>
    private void Hear(LyricRow row)
    {
        if (row.Time is not { } at || _session is not { Waiting: false })
            return;
        _stage.Follow();
        Do(session => session.Shift(at - session.Position, DateTimeOffset.UtcNow));
    }

    /// <summary>Frames are drawn only while there is something moving to see.</summary>
    private void Draw(bool moved = false, bool off = false)
    {
        if (moved)
            _drawUntil = Stopwatch.GetTimestamp() + 2 * Stopwatch.Frequency; // time to glide there while paused
        var on = !off && Root.IsVisible && LyricsPart.IsVisible && _main.WindowState != WindowState.Minimized && _words is { Synced: true }
            && (Following || Stopwatch.GetTimestamp() < _drawUntil);
        if (on == _drawing)
            return;
        _drawing = on;
        _drawn = default;
        if (on)
            CompositionTarget.Rendering += OnFrame;
        else
            CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        var dt = _drawn == default ? 1.0 / 60 : Math.Clamp((at - _drawn).TotalSeconds, 0, 0.1);
        if (dt <= 0)
            return; // the same frame, reported twice
        _drawn = at;
        if (Following)
            Follow();
        else
            Draw();
        if (!_drawing || _words is not { } words || _session is not { } session)
            return;
        // without the offset, which corrects this PC's own sound
        _stage.Look = LyricSettingsPage.LookIn(LyricsPart) with { Offset = TimeSpan.Zero };
        var heard = session.Waiting ? TimeSpan.Zero : session.Position;
        _stage.Frame(dt, words, heard);
        var line = session.Waiting ? -1 : LyricLookup.IndexAt(words.Lines, heard);
        if (line == _line)
            return;
        for (var i = 0; i < _lines.Count; i++)
            _lines[i].IsCurrent = i == line; // Simple's text style shows the current line by itself
        _line = line;
    }

    // ---- liner notes ----

    private void View_Checked(object sender, RoutedEventArgs e)
    {
        if (NotesPart is null)
            return; // still being made
        var notes = NotesView.IsChecked == true;
        LyricsPart.Visibility = Nudges.Visibility = notes ? Visibility.Collapsed : Visibility.Visible;
        NotesPart.Visibility = notes ? Visibility.Visible : Visibility.Collapsed;
        if (notes && _notes is null)
        {
            NotesPart.Content = _notes = new LinerNotesView();
            _ = _notes.ShowAsync(Disc.Artist, Disc.Album, Disc.Year ?? _album.Year, _library.Count > 0 ? _library : _session?.Songs.Select(s => s.Track).ToList() ?? []);
        }
        Draw(moved: true);
    }
}
