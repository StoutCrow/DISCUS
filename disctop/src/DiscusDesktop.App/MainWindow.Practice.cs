using System.IO;
using System.Windows;
using System.Windows.Threading;
using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Sing and practice: vocals down, another key, slower, and a part played over and over. Nothing of it is saved: it lasts until the
// bar is closed, and then songs play as they did before.
public partial class MainWindow
{
    private const string VocalsNote = "This turns down whatever sits in the middle of the sound. Some of the voice stays, and other sounds in the middle go with it.";

    private readonly DispatcherTimer _practiceTick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _partWait = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private float _speedBeforePractice = 1;
    private TimeSpan? _partStart; // "Start here" was pressed, the end is still to come
    private (TimeSpan From, TimeSpan To)? _part; // asked for: the sound follows once it has been read
    private bool _partOpening;
    private string? _practiceUri; // the song the bar is about
    private bool? _sides; // whether it has stereo to take the middle out of; null while that is not known
    private CancellationTokenSource? _sidesCheck;
    private string? _practiceSays;

    private bool Practising => _player.Practice;

    private void InitPractice()
    {
        var bar = PracticePanel;
        bar.CloseButton.Click += (_, _) => ClosePractice();
        bar.Vocals.ValueChanged += (_, _) =>
        {
            _practiceSays = null; // what is said about vocals matters more now
            VocalsMoved();
        };
        bar.KeyLower.Click += (_, _) => MoveKey(-1);
        bar.KeyHigher.Click += (_, _) => MoveKey(1);
        bar.Slower.Click += (_, _) => MoveSpeed(-0.05f);
        bar.Faster.Click += (_, _) => MoveSpeed(0.05f);
        bar.StartHere.Click += (_, _) =>
        {
            _partStart = _playback.Position;
            SayInPractice($"The part starts at {PartClock(_partStart.Value)}. Press End here where it should end.");
        };
        bar.EndHere.Click += (_, _) =>
        {
            if (_partStart is not { } start)
                return;
            if (Practice.Fit(start, _playback.Position, _playback.Duration) is { } part)
                AskPart(part, now: true);
            else
                SayInPractice("The end has to come after the start.");
        };
        bar.ThisLine.Click += (_, _) =>
        {
            if (LineFrom(_playback.Position) is { } line)
                AskPart(line, now: true);
            else
                SayInPractice("There is no line from here on.");
        };
        bar.AddLine.Click += (_, _) =>
        {
            if (_part is { } part && LineFrom(part.To) is { } line)
                AskPart(Practice.Fit(part.From, line.To, _playback.Duration), now: true);
            else
                SayInPractice("There is no line after this part.");
        };
        bar.StartEarlier.Click += (_, _) => MovePart(-0.1, 0);
        bar.StartLater.Click += (_, _) => MovePart(0.1, 0);
        bar.EndEarlier.Click += (_, _) => MovePart(0, -0.1);
        bar.EndLater.Click += (_, _) => MovePart(0, 0.1);
        bar.StopPart.Click += (_, _) => DropPart();
        _practiceTick.Tick += (_, _) => ShowPractice();
        _partWait.Tick += (_, _) => RunAsync(OpenPartAsync);
        _playback.Changed += PracticeSongChanged;
        MiniPlayer.IsVisibleChanged += (_, _) => PlacePractice();
    }

    private void OpenPractice()
    {
        if (Practising)
            return;
        if (_rooms.Count > 0)
        {
            SayInList("Sing and practice works on this PC only. Stop playing in other rooms first.");
            return;
        }
        if (!_full && !_machineOpen)
            HidePage(); // the lyrics are behind it, and the page for timing them holds a speed of its own
        _speedBeforePractice = _player.Speed;
        _playback.Plain = true; // an overlap with the next song would start in the middle of a practised ending
        _player.VocalsDown = 0;
        _player.Practice = true;
        PracticePanel.Vocals.Value = 100;
        LyricsTab.IsChecked = true;
        _practiceTick.Start();
        PracticeSongChanged();
        ShowPractice();
        PlacePractice();
        KeepAwakeForDisc(); // the words have to stay readable with no hand on the keys
    }

    /// <summary>Back to how songs played before; also when something else needs the sound to itself.</summary>
    internal void ClosePractice()
    {
        if (!Practising)
            return;
        _practiceTick.Stop();
        DropPart();
        _sidesCheck?.Cancel();
        _practiceUri = null;
        _player.Practice = false;
        _player.VocalsDown = 0;
        _player.Key = 0;
        SetSpeed(_speedBeforePractice);
        _playback.Plain = _rooms.Count > 0;
        PlacePractice();
        KeepAwakeForDisc();
    }

    private void PlacePractice() => PracticePanel.Visibility = Practising && MiniPlayer.IsVisible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The part belongs to its song; vocals, key and speed go on to the next one.</summary>
    private void PracticeSongChanged()
    {
        if (!Practising || _playback.PlayingUri == _practiceUri)
            return;
        _practiceUri = _playback.PlayingUri;
        DropPart();
        _sidesCheck?.Cancel();
        _sides = null;
        VocalsMoved();
    }

    // ---- vocals, key, speed ----

    private void VocalsMoved()
    {
        if (!Practising)
            return;
        var down = 1 - (float)PracticePanel.Vocals.Value / 100;
        // in a mono song everything is in the middle, and all of it would go
        _player.VocalsDown = _sides == true ? down : 0;
        if (down > 0 && _sides is null && _practiceUri is { } uri && _sidesCheck is not { IsCancellationRequested: false })
            _ = CheckSidesAsync(uri, _sidesCheck = new CancellationTokenSource());
        ShowPractice();
    }

    private async Task CheckSidesAsync(string uri, CancellationTokenSource check)
    {
        bool? sides;
        try
        {
            sides = await Task.Run(() => StereoCheck.HasSides(uri, check.Token));
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException or NotSupportedException
                                       or System.Runtime.InteropServices.COMException)
        {
            sides = null;
        }
        if (check.IsCancellationRequested || !Practising)
            return;
        if (sides is null)
        {
            _sidesCheck = null; // moving the slider tries again
            SayInPractice("This song could not be read, so its vocals stay as they are.");
            return;
        }
        _sides = sides;
        VocalsMoved();
    }

    private void MoveKey(int by)
    {
        _player.Key += by;
        ShowPractice();
    }

    private void MoveSpeed(float by)
    {
        SetSpeed(Math.Clamp(MathF.Round(_player.Speed + by, 2), 0.5f, 2f));
        ShowPractice();
    }

    // ---- the part ----

    /// <summary>The sung line at a moment of the song, where the Lyrics page's offset shows it.</summary>
    private (TimeSpan From, TimeSpan To)? LineFrom(TimeSpan at)
    {
        var offset = TimeSpan.FromMilliseconds(App.Settings.Lyrics.OffsetMs);
        return SungLyrics is { } lyrics && Practice.LineAt(lyrics, at - offset, _playback.Duration - offset) is { } line
            ? Practice.Fit(line.From + offset, line.To + offset, _playback.Duration) : null;
    }

    private Lyrics? SungLyrics => _lyrics is { Synced: true } lyrics && _playback.Current is { } song && _lyricsFor is { } of
        && PlaybackController.Same(of, song) ? lyrics : null;

    private void MovePart(double start, double end)
    {
        if (_part is not { } part)
            return;
        var (from, to) = (part.From + TimeSpan.FromSeconds(start), part.To + TimeSpan.FromSeconds(end));
        if (to - from < Practice.Shortest)
            SayInPractice("A part is at least one second long.");
        else
            AskPart(Practice.Fit(from, to, _playback.Duration), now: false);
    }

    /// <summary>Steps come several at a time, and each part has to be read from the song: the last one counts.</summary>
    private void AskPart((TimeSpan From, TimeSpan To)? part, bool now)
    {
        if (part is null)
            return;
        (_part, _partStart, _practiceSays, _partOpening) = (part, null, null, true);
        _partWait.Stop();
        if (now)
            RunAsync(OpenPartAsync);
        else
            _partWait.Start();
        ShowPractice();
    }

    private async Task OpenPartAsync()
    {
        _partWait.Stop();
        if (_part is not { } part)
            return;
        var done = false;
        string? failed = "This part could not be read.";
        try
        {
            done = await _player.RepeatAsync(part.From, part.To);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException or TaskCanceledException
                                       or System.Net.Http.HttpRequestException or System.Runtime.InteropServices.COMException)
        {
            failed = $"This part could not be read ({ex.Message.TrimEnd('.')}).";
        }
        if (_part != part)
            return; // moved, dropped or another song meanwhile
        _partOpening = false;
        if (!done)
        {
            DropPart();
            SayInPractice(failed);
        }
        else
            ShowPractice();
    }

    private void DropPart()
    {
        _partWait.Stop();
        _player.StopRepeating();
        (_part, _partStart, _practiceSays, _partOpening) = (null, null, null, false);
        ShowPractice();
    }

    // ---- what the bar shows ----

    private void SayInPractice(string text)
    {
        _practiceSays = text;
        ShowPractice();
    }

    private void ShowPractice()
    {
        if (!Practising)
            return;
        if (_part is not null && !_partOpening && _player.Loop is null)
            _part = null; // moved to a place outside it
        var bar = PracticePanel;
        var vocals = (int)Math.Round(bar.Vocals.Value);
        bar.VocalsText.Text = $"{vocals}%";
        bar.KeyText.Text = _player.Key switch { 0 => "0", > 0 and var up => $"+{up}", var down => $"\u2212{-down}" };
        bar.KeyLower.IsEnabled = _player.Key > -KeyShift.Most;
        bar.KeyHigher.IsEnabled = _player.Key < KeyShift.Most;
        bar.SpeedText.Text = $"{_player.Speed:0.##}\u00D7";
        bar.Slower.IsEnabled = _player.Speed > 0.5f;
        bar.Faster.IsEnabled = _player.Speed < 2f;

        var lines = SungLyrics is null ? Visibility.Collapsed : Visibility.Visible;
        bar.PickPart.Visibility = _part is null ? Visibility.Visible : Visibility.Collapsed;
        bar.PartOn.Visibility = _part is null ? Visibility.Collapsed : Visibility.Visible;
        bar.EndHere.IsEnabled = _partStart is not null;
        bar.ThisLine.Visibility = bar.AddLine.Visibility = lines;
        if (_part is { } part)
            (bar.StartText.Text, bar.EndText.Text) = (PartClock(part.From), PartClock(part.To));

        var note = _practiceSays ?? (_partOpening ? "Getting this part ready..."
            : vocals == 100 ? ""
            : _sides switch
            {
                true => VocalsNote,
                false => "This song is mono, so its vocals can't be turned down.",
                null => "Checking whether this song is in stereo...",
            });
        if (bar.NoteText.Text != note)
            bar.NoteText.Text = note; // only when it changes: a screen reader says it
        bar.NoteText.Visibility = note.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string PartClock(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}.{t.Milliseconds / 100}";
}
