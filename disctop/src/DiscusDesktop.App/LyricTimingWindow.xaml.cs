using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>Tap along while the song plays to time its words or lines, move single words, hear them, and save. Shown as a page of
/// the main window, so it is never shown as a window of its own.</summary>
public partial class LyricTimingWindow : Window
{
    private readonly MainWindow _main;
    private LyricTiming _timing = null!;
    private TimingWord[] _kept = []; // the words as opened or last saved
    private readonly List<Run> _runs = [];
    private readonly List<(TextBlock Time, FrameworkElement Row)> _rows = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private int _cursor, _held = -1, _sung = -1;
    private float _speed = 1;
    private bool _active, _wasStopAfter, _closeAsked, _deleteAsked;
    private float _wasSpeed = 1;

    internal Track Song { get; }
    internal bool Unsaved { get; private set; }

    internal LyricTimingWindow(MainWindow main, Track track, Lyrics lyrics)
    {
        InitializeComponent();
        _main = main;
        Song = track;
        Owner = main;
        SongText.Text = string.IsNullOrWhiteSpace(track.Artist) ? track.Title : $"{track.Title} \u00b7 {track.Artist}";
        Start(lyrics);
        Root.PreviewKeyDown += Root_KeyDown;
        Root.PreviewKeyUp += Root_KeyUp;
        Root.IsVisibleChanged += (_, _) => Activate(Root.IsVisible);
        Root.Loaded += (_, _) => Root.Focus();
        _timer.Tick += (_, _) => Follow();
        Closing += OnClosing;
        Closed += (_, _) => Activate(false);
    }

    private void Start(Lyrics lyrics)
    {
        _timing = new LyricTiming(lyrics);
        _kept = _timing.Snapshot();
        _cursor = Math.Max(0, _timing.Words.ToList().FindIndex(w => !w.Timed));
        Unsaved = false;
        Build();
        Say(_timing.Complete ? "Play, then tap from the highlighted word. To redo a part, click a word, press Enter to hear it, then tap."
            : $"{_timing.Words.Count(w => !w.Timed)} words have no time yet. Press Space to play, then tap each one as it is sung.");
    }

    // while the page is in view the chosen speed holds and the queue does not move on under the taps
    private void Activate(bool on)
    {
        if (on == _active)
            return;
        _active = on;
        (_closeAsked, _deleteAsked) = (false, false); // a warning counts only while it is in view
        if (on)
        {
            _main.ClosePractice();
            (_wasSpeed, _wasStopAfter) = (_main.Speed, _main.Player.StopAfterCurrent);
            _main.SetSpeed(_speed);
            _main.ReloadShownLyrics(); // a preview is over
            if (Ours)
                _main.Player.StopAfterCurrent = true;
            _timer.Start();
        }
        else
        {
            _timer.Stop();
            _held = -1;
            _main.SetSpeed(_wasSpeed);
            _main.Player.StopAfterCurrent = _wasStopAfter;
        }
    }

    private bool Ours => _main.Player.Current is { } current && PlaybackController.Same(current, Song);
    private bool Playing => Ours && _main.Player.State == PlaybackState.Playing;
    private bool ByLine => LineMode.IsChecked == true;

    private async Task PlayFromAsync(double? ms = null)
    {
        try
        {
            if (!Ours || _main.Player.State != PlaybackState.Playing)
                await _main.Player.PlayAsync(Song);
            _main.Player.StopAfterCurrent = true;
            if (ms is { } at)
                _main.Player.Seek(TimeSpan.FromMilliseconds(Math.Max(0, at)));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or System.Net.Http.HttpRequestException)
        {
            Say($"Could not play it: {ex.Message}");
        }
    }

    // ---- the list ----

    private void Build()
    {
        LineList.Children.Clear();
        _runs.Clear();
        _rows.Clear();
        _sung = -1;
        var i = 0;
        for (var l = 0; l < _timing.Lines.Count; l++)
        {
            if (i >= _timing.Words.Count || _timing.Words[i].Line != l)
                continue;
            var time = new TextBlock { Width = 56, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            time.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
            Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
            var text = new TextBlock { FontSize = 18, TextWrapping = TextWrapping.Wrap, LineHeight = 30 };
            for (; i < _timing.Words.Count && _timing.Words[i].Line == l; i++)
            {
                var index = i;
                var run = new Run(_timing.TextOf(i)) { Cursor = Cursors.Hand };
                run.MouseLeftButtonDown += (_, e) =>
                {
                    Select(index);
                    Root.Focus();
                    e.Handled = true;
                };
                _runs.Add(run);
                text.Inlines.Add(run);
                text.Inlines.Add(new Run(" "));
            }
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            DockPanel.SetDock(time, Dock.Left);
            row.Children.Add(time);
            row.Children.Add(text);
            _rows.Add((time, row));
            LineList.Children.Add(row);
        }
        Paint();
    }

    private void Paint()
    {
        var words = _timing.Words;
        var row = -1;
        var line = -1;
        for (var i = 0; i < words.Count; i++)
        {
            if (words[i].Line != line)
            {
                line = words[i].Line;
                _rows[++row].Time.Text = words[i].Timed ? Clock(words[i].From) : "\u2013";
            }
            var run = _runs[i];
            var at = i == _cursor || ByLine && _cursor < words.Count && words[_cursor].Line == words[i].Line;
            if (at)
                run.SetResourceReference(TextElement.BackgroundProperty, "AccentBrush");
            else
                run.ClearValue(TextElement.BackgroundProperty);
            run.SetResourceReference(TextElement.ForegroundProperty,
                at ? "OnAccentFg" : words[i].Timed ? "TextFg" : "SubtleFg");
            run.TextDecorations = i == _sung ? System.Windows.TextDecorations.Underline : null;
        }
        UndoButton.IsEnabled = _timing.CanUndo;
        SaveButton.IsEnabled = Unsaved && _timing.Complete;
        OriginalButton.IsEnabled = Unsaved || _main.Hand.Load(Song) is not null;
        HintText.Text = $"Space: tap the next {(ByLine ? "line" : "word (hold it for a long note)")}.  Left and Right: choose a word.  "
            + ", and .: move it 50 ms (with Shift 10 ms).  Enter: hear it.  Ctrl+Z: undo.";
    }

    private static string Clock(double ms) => TimeSpan.FromMilliseconds(ms).ToString(@"m\:ss\.f");

    private void Say(string text) => StatusText.Text = text;

    internal void Warn(string text) => Say(text);

    private void Select(int word)
    {
        if (_timing.Words.Count == 0)
            return;
        _cursor = Math.Clamp(word, 0, _timing.Words.Count - 1);
        Paint();
        BringIntoView(_cursor);
        var w = _timing.Words[_cursor];
        Say(w.Timed ? $"\u201c{_timing.TextOf(_cursor)}\u201d starts at {TimeSpan.FromMilliseconds(w.From):m\\:ss\\.ff}."
            : $"\u201c{_timing.TextOf(_cursor)}\u201d has no time yet.");
    }

    private void BringIntoView(int word)
    {
        if (word >= _timing.Words.Count)
            return;
        var line = _timing.Words[word].Line;
        var row = _timing.Words.Select(w => w.Line).Distinct().ToList().IndexOf(line);
        var element = _rows[row].Row;
        if (element.IsDescendantOf(Scroller))
        {
            var top = element.TransformToAncestor(LineList).Transform(default).Y;
            Scroller.ScrollToVerticalOffset(top - Scroller.ViewportHeight * 0.4);
        }
    }

    /// <summary>Underlines the word being sung, so a timing can be checked by watching.</summary>
    private void Follow()
    {
        PlayButton.Content = Playing ? "Pause" : "Play";
        var sung = -1;
        if (Playing)
        {
            var now = _main.HeardMs;
            for (var i = 0; i < _timing.Words.Count; i++)
                if (_timing.Words[i] is { Timed: true } w && w.From <= now && now < Math.Max(w.To, w.From + 150))
                    sung = i;
        }
        if (sung == _sung)
            return;
        _sung = sung;
        Paint();
    }

    // ---- tapping and keys ----

    private void Tap()
    {
        if (!Playing)
        {
            _ = PlayFromAsync();
            return;
        }
        if (_cursor >= _timing.Words.Count)
        {
            Say("Every word is tapped. Save it, or click a word to tap again from there.");
            return;
        }
        if (ByLine)
        {
            var line = _timing.Words[_cursor].Line;
            _timing.TapLine(line, _main.HeardMs);
            while (_cursor < _timing.Words.Count && _timing.Words[_cursor].Line == line)
                _cursor++;
        }
        else
        {
            _held = _cursor;
            _timing.Tap(_cursor++, _main.HeardMs);
        }
        Edited();
        BringIntoView(Math.Min(_cursor, _timing.Words.Count - 1));
        if (_cursor >= _timing.Words.Count)
            Say("That was the last one. Preview it, then Save.");
    }

    private void Edited()
    {
        Unsaved = true;
        _closeAsked = _deleteAsked = false;
        Paint();
    }

    private void Nudge(double delta, bool all)
    {
        if (_timing.Words.Count == 0)
            return;
        var word = Math.Min(_cursor, _timing.Words.Count - 1);
        if (!all && !_timing.Words[word].Timed)
        {
            Say("Tap this word first, then move it.");
            return;
        }
        _timing.Nudge(word, delta, all);
        _cursor = word;
        Edited();
        Say(all ? $"Every word moved {Math.Abs(delta)} ms {(delta < 0 ? "earlier" : "later")}."
            : $"\u201c{_timing.TextOf(word)}\u201d now starts at {TimeSpan.FromMilliseconds(_timing.Words[word].From):m\\:ss\\.ff}.");
    }

    private void Hear()
    {
        if (_timing.Words.Count == 0)
            return;
        var word = _timing.Words[Math.Min(_cursor, _timing.Words.Count - 1)];
        if (word.Timed)
            _ = PlayFromAsync(word.From - 1500);
    }

    private void Undo()
    {
        var before = _timing.Words;
        _timing.Undo();
        // the cursor goes back to what the undone step changed
        for (var i = 0; i < before.Count; i++)
            if (before[i] != _timing.Words[i])
            {
                _cursor = i;
                break;
            }
        Unsaved = !_timing.Words.SequenceEqual(_kept);
        _closeAsked = _deleteAsked = false;
        Paint();
        BringIntoView(Math.Min(_cursor, _timing.Words.Count - 1));
    }

    private void Root_KeyDown(object sender, KeyEventArgs e)
    {
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (e.Key == Key.Space)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                Tap();
        }
        else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Undo();
        }
        else if (e.Key is Key.OemComma or Key.OemPeriod)
        {
            e.Handled = true;
            Nudge((shift ? 10 : 50) * (e.Key == Key.OemComma ? -1 : 1), all: false);
        }
        else if (Keyboard.FocusedElement is not ButtonBase && e.Key is Key.Left or Key.Right or Key.Enter)
        {
            e.Handled = true;
            if (e.Key == Key.Enter)
                Hear();
            else
                Select(_cursor + (e.Key == Key.Left ? -1 : 1));
        }
    }

    private void Root_KeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space)
            return;
        e.Handled = true;
        if (_held >= 0 && Playing)
            _timing.Release(_held, _main.HeardMs);
        _held = -1;
    }

    // ---- buttons ----

    private void PlayButton_Click(object sender, RoutedEventArgs e)
    {
        if (Playing)
            _main.Player.Pause();
        else
            _ = PlayFromAsync();
        Root.Focus();
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (Ours)
            _main.Player.Seek(_main.Player.Position - TimeSpan.FromSeconds(5));
        Root.Focus();
    }

    private void Speed_Checked(object sender, RoutedEventArgs e)
    {
        _speed = float.Parse((string)((FrameworkElement)sender).Tag, System.Globalization.CultureInfo.InvariantCulture);
        if (_active)
            _main.SetSpeed(_speed);
    }

    private void Unit_Checked(object sender, RoutedEventArgs e)
    {
        if (_timing is null)
            return;
        // lines are tapped from their start
        if (ByLine && _cursor < _timing.Words.Count)
            while (_cursor > 0 && _timing.Words[_cursor - 1].Line == _timing.Words[_cursor].Line)
                _cursor--;
        Paint();
        Root.Focus();
    }

    private void UndoButton_Click(object sender, RoutedEventArgs e)
    {
        Undo();
        Root.Focus();
    }

    private void Nudge_Click(object sender, RoutedEventArgs e) => Nudge(double.Parse((string)((FrameworkElement)sender).Tag), all: false);

    private void NudgeAll_Click(object sender, RoutedEventArgs e) => Nudge(double.Parse((string)((FrameworkElement)sender).Tag), all: true);

    private async void PreviewButton_Click(object sender, RoutedEventArgs e)
    {
        var draft = _timing.Build();
        if (draft.Lines.Count == 0)
        {
            Say("Tap at least one whole line first.");
            return;
        }
        // from just before the word the cursor is on, or the start of the song
        var from = _cursor < _timing.Words.Count && _timing.Words[_cursor].Timed ? _timing.Words[_cursor].From - 3000 : 0;
        await PlayFromAsync(from);
        _main.PreviewLyrics(Song, draft);
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _main.Hand.Save(Song, _timing.Build());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say($"Not saved: {ex.Message}");
            return;
        }
        Unsaved = false;
        _kept = _timing.Snapshot();
        _main.ReloadShownLyrics();
        Paint();
        Say(_main.Hand.ShareFolder is null ? "Saved. No shared folder is set, so it stays on this PC."
            : "Saved, and copied to the shared folder for your phone.");
        Root.Focus();
    }

    private async void OriginalButton_Click(object sender, RoutedEventArgs e)
    {
        var saved = _main.Hand.Load(Song) is not null;
        // saved timing is deleted only on a second press
        if ((saved || Unsaved) && !_deleteAsked)
        {
            _deleteAsked = true;
            Say($"This throws away {(saved ? "your saved timing for this song" : "your unsaved taps")}. Press Back to original again to do it.");
            return;
        }
        try
        {
            var original = await _main.OriginalLyricsAsync(Song);
            if (original is null)
            {
                Say("The original could not be read just now, so nothing was changed.");
                return;
            }
            _main.RemoveHandTiming(Song);
            _deleteAsked = false;
            Start(original);
            _main.ReloadShownLyrics();
            Say("Back to the original.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say($"Could not remove it: {ex.Message}");
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!Unsaved || _closeAsked)
            return;
        e.Cancel = true;
        _closeAsked = true;
        Say("Not saved yet. Press Close again to throw the changes away.");
    }
}
