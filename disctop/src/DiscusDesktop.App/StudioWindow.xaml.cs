using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;
using DiscusDesktop.Core;
using Microsoft.Win32;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>The remix studio: songs as clips on four lanes. A project only points to the songs; their files are read,
/// never written.</summary>
public partial class StudioWindow : Window
{
    private const double Latency = 0.15;
    private const int UndoKept = 100;

    private readonly Func<string, Task<IReadOnlyList<Track>>> _songs;
    private readonly Func<Track, string> _uri;
    private readonly Action _pauseMain;
    private readonly Func<float> _volume;
    private readonly string _folder;
    private readonly string? _music;
    private readonly Func<MadeFile?> _phone;

    private readonly StudioTimeline _timeline = new();
    private readonly StudioMixer _renderer = new() { MasterGain = RemixRenderer.DefaultMasterGain };
    private readonly Dictionary<string, SongAudio?> _audio = []; // null while loading or when it could not be read
    private readonly Stack<State> _undo = new(), _redo = new();
    private TrackSettings[] _tracks = PlainTracks();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private List<Clip> _clips = [];
    private IWavePlayer? _output;
    private string? _file;
    private bool _dirty, _showing;

    /// <param name="songs">The songs that fit what was typed, best first; with nothing typed, those likely wanted.</param>
    public StudioWindow(Func<string, Task<IReadOnlyList<Track>>> songs, Func<Track, string> uri, Action pauseMain, Func<float> volume, string folder, string? music,
        Func<MadeFile?> phone)
    {
        InitializeComponent();
        (_songs, _uri, _pauseMain, _volume, _folder, _music, _phone) = (songs, uri, pauseMain, volume, folder, music, phone);
        AutomationProperties.SetName(_timeline, "Timeline");
        TimelineHost.Content = _timeline;
        _timeline.Audio = AudioOf;
        _timeline.Missing = c => _audio.ContainsKey(AudioKey(c)) ? "reading..." : "could not be read";
        _timeline.Selected += index =>
        {
            ShowClip();
            if (index >= 0)
                PickTrack(_clips[index].Lane);
        };
        _timeline.HeadMoved += Seek;
        _timeline.Changing += Keep;
        _timeline.Changed += Join;
        _timeline.PlayFrom += time =>
        {
            Stop();
            Seek(time);
            Play_Click(this, new RoutedEventArgs());
        };
        _tick.Tick += (_, _) => Follow();
        PreviewKeyDown += OnKey;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Closing += OnClosing;
        Closed += (_, _) => Stop();
        BuildDaw();
        Apply();
    }

    private void Say(string text) => Status.Text = text;

    // ---- the songs' audio ----

    private static string AudioKey(Clip c) => AudioKey(c.Song);

    private static string AudioKey(QueueStore.Entry song) => (song.Local ? "l:" : "s:") + song.Id;

    /// <summary>The clip's song at the clip's speed; null while it is read or made.</summary>
    private SongAudio? AudioOf(Clip c)
    {
        if (_audio.GetValueOrDefault(AudioKey(c)) is not { } audio)
            return null;
        if (audio.Made(c) is { } made)
            return made;
        _ = MakeAsync(audio, c);
        return null;
    }

    private readonly HashSet<(SongAudio, double, int, bool)> _making = [];

    // remaking a whole song takes long enough to be felt, so never on the window's thread
    private async Task MakeAsync(SongAudio audio, Clip clip)
    {
        var key = (audio, clip.Speed, clip.Pitch, clip.KeepPitch);
        if (!_making.Add(key))
            return;
        try
        {
            await Task.Run(() => audio.For(clip));
            _making.Remove(key);
            Apply();
        }
        catch (OutOfMemoryException)
        {
            Say("There is not enough memory to change that song."); // not tried again
        }
    }
    private async void Load(Clip clip)
    {
        await ReadAsync(clip.Song);
        Apply();
    }

    /// <summary>The song decoded, from memory when it was read before. Null when it can't be, which is then said.</summary>
    private async Task<SongAudio?> ReadAsync(QueueStore.Entry song)
    {
        var key = AudioKey(song);
        if (_audio.TryGetValue(key, out var known))
            return known;
        _audio[key] = null;
        Say($"Reading {song.Title}...");
        try
        {
            var uri = _uri(song.ToTrack());
            if (uri.Length == 0)
                throw new InvalidOperationException("connect to the server first.");
            var audio = await Task.Run(() => SongAudio.Load(uri));
            _audio[key] = audio;
            Say(_audio.Values.Any(a => a is null) ? "Reading the other songs..." : "");
            return audio;
        }
        catch (Exception ex) // any decoder can fail on a damaged or missing file
        {
            _audio.Remove(key); // so it can be tried again
            Say($"Could not read {song.Title}: {ex.Message}");
            return null;
        }
    }

    // ---- editing ----

    /// <summary>Called before a change, for Undo.</summary>
    private void Keep()
    {
        _undo.Push(Now());
        if (_undo.Count > UndoKept)
        {
            var newest = _undo.Take(UndoKept).Reverse().ToList();
            _undo.Clear();
            newest.ForEach(_undo.Push);
        }
        _redo.Clear();
        _dirty = true;
    }

    private void Apply()
    {
        foreach (var (key, audio) in _audio)
            audio?.Keep(_clips.Where(c => AudioKey(c) == key));
        _timeline.Clips = _clips.ToList();
        _renderer.Set(_clips, AudioOf, _tracks, _timeline.Bpm);
        EmptyBlock.Visibility = _clips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        (UndoButton.IsEnabled, RedoButton.IsEnabled) = (_undo.Count > 0, _redo.Count > 0);
        ShowClip();
        ShowTime();
    }

    private void Replace(int index, Clip clip)
    {
        _clips[index] = clip;
        Apply();
    }

    /// <summary>A clip was moved or trimmed: neighbours it now crosses on its lane fade into it. The clips as they were
    /// before this change are on the undo stack.</summary>
    private void Join(int index, Clip clip)
    {
        _clips = Core.Clip.Joined(_undo.Peek().Clips, index, clip);
        Apply();
    }

    private Clip? Current => _timeline.SelectedIndex >= 0 && _timeline.SelectedIndex < _clips.Count ? _clips[_timeline.SelectedIndex] : null;

    private void ShowClip()
    {
        _showing = true;
        ClipPanel.IsEnabled = Current is not null;
        VolumeSlider.Value = Current?.Volume ?? 1;
        FadeInSlider.Value = Current?.FadeIn ?? 0;
        FadeOutSlider.Value = Current?.FadeOut ?? 0;
        FadeCurveBox.SelectedIndex = (int)(Current?.FadeCurve ?? FadeCurve.Smooth);
        SpeedBox.SelectedIndex = Array.IndexOf(ClipSpeeds, Current?.Speed ?? 1);
        PitchBox.SelectedIndex = (Current?.Pitch ?? 0) + 12;
        KeepPitchBox.IsChecked = Current?.KeepPitch == true;
        _showing = false;
        VolumeText.Text = $"{(Current?.Volume ?? 1) * 100:0}%";
        FadeInText.Text = $"{Current?.FadeIn ?? 0:0.#} s";
        FadeOutText.Text = $"{Current?.FadeOut ?? 0:0.#} s";
        AutomationProperties.SetHelpText(_timeline, Current is { } c
            ? $"{c.Song.Title}, lane {c.Lane + 1}, from {Time(c.Start)} to {Time(c.End)}" : "No clip selected");
    }

    private SliderChange _lastSlider;

    private readonly record struct SliderChange(int Clip, object? Slider, long At);

    private void Clip_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_showing || Current is not { } clip)
            return;
        var now = Environment.TickCount64;
        if (_lastSlider.Clip != _timeline.SelectedIndex || _lastSlider.Slider != sender || now - _lastSlider.At > 800)
            Keep(); // one undo step for a whole drag of a slider
        _lastSlider = new(_timeline.SelectedIndex, sender, now);
        _dirty = true;
        Replace(_timeline.SelectedIndex, sender == VolumeSlider ? clip with { Volume = e.NewValue }
            : sender == FadeInSlider ? clip with { FadeIn = e.NewValue } : clip with { FadeOut = e.NewValue });
    }

    private static readonly double[] ClipSpeeds = [0.8, 0.85, 0.9, 0.95, 1, 1.05, 1.1, 1.15, 1.2, 1.25];

    private void Speed_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_showing || Current is not { } clip || SpeedBox.SelectedIndex < 0)
            return;
        var speed = ClipSpeeds[SpeedBox.SelectedIndex];
        if (clip.Speed == speed)
            return;
        Keep();
        Join(_timeline.SelectedIndex, clip.WithSpeed(speed)); // its length changed, as by a trim
    }

    private void FadeCurve_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_showing || Current is not { } clip || FadeCurveBox.SelectedIndex < 0)
            return;
        var curve = (FadeCurve)FadeCurveBox.SelectedIndex;
        if (clip.FadeCurve == curve)
            return;
        Keep();
        Replace(_timeline.SelectedIndex, clip with { FadeCurve = curve });
    }

    private void Bpm_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_timeline is null)
            return;
        if (double.TryParse(BpmBox.Text, System.Globalization.CultureInfo.InvariantCulture, out var bpm) && bpm >= 0 && bpm <= 300)
            _timeline.Bpm = bpm;
        else if (BpmBox.Text.Trim().Length == 0)
            _timeline.Bpm = 0;
        _renderer.Set(_clips, AudioOf, _tracks, _timeline.Bpm); // the metronome and echo follow
    }

    private void BeatSnap_Changed(object sender, RoutedEventArgs e)
    {
        if (_timeline is not null)
            _timeline.BeatSnap = BeatSnapCheck.IsChecked == true;
    }

    private void DetectBpm_Click(object sender, RoutedEventArgs e)
    {
        var target = Current ?? _clips.FirstOrDefault();
        if (target is null)
        {
            Say("Add a song first to detect its BPM.");
            return;
        }
        if (AudioOf(target) is not { } audio)
        {
            Say("Wait for the song to finish loading.");
            return;
        }
        var bpm = Core.Clip.EstimateBpm(audio.ToFloatSamples(), TrackSlot.Rate);
        if (bpm <= 0)
        {
            Say($"Could not detect a steady beat in {target.Song.Title}.");
            return;
        }
        BpmBox.Text = bpm.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        Say($"Detected {bpm:0.#} BPM from {target.Song.Title}.");
    }

    private void Align_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } clip)
            return;
        if (_timeline.Bpm <= 0)
        {
            Say("Set a BPM above 0 first.");
            return;
        }
        var snappedStart = Core.Clip.SnapToBeat(clip.Start, _timeline.Bpm);
        if (Math.Abs(snappedStart - clip.Start) < 1e-6)
            return;
        Keep();
        Join(_timeline.SelectedIndex, clip.MovedTo(clip.Lane, snappedStart));
        _timeline.Focus();
    }

    // ---- adding songs ----

    private int _asked;

    private void AddBox_Focused(object sender, KeyboardFocusChangedEventArgs e) => ShowSongs();

    private void AddBox_Pressed(object sender, MouseButtonEventArgs e) => ShowSongs(); // it can have the focus while its list is closed

    private void AddBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        AddHint.Visibility = AddBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (AddBox.IsKeyboardFocused)
            ShowSongs();
    }

    /// <summary>More of the library came in: what is typed may find more now.</summary>
    internal void SongsCameIn()
    {
        if (AddPopup.IsOpen)
            ShowSongs();
    }

    private async void ShowSongs()
    {
        var asked = ++_asked;
        var typed = AddBox.Text.Trim();
        var was = AddList.SelectedItem as Track;
        var found = await _songs(typed);
        if (asked != _asked)
            return;
        AddList.ItemsSource = found;
        AddList.SelectedItem = found.FirstOrDefault(t => t.Id == was?.Id) ?? (typed.Length > 0 ? found.FirstOrDefault() : null);
        AddNote.Text = typed.Length == 0 ? found.Count > 0 ? "Playing, queued and played lately. Type to search all your songs." : "Type to search your songs."
            : found.Count == 0 ? "No song of yours matches." : "Enter adds the song at the playhead.";
        AddPopup.IsOpen = AddBox.IsKeyboardFocused;
    }

    private void AddBox_Key(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.Up && AddList.Items.Count > 0)
        {
            var at = AddList.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
            AddList.SelectedIndex = Math.Clamp(at, 0, AddList.Items.Count - 1);
            AddList.ScrollIntoView(AddList.SelectedItem);
            if (AddList.ItemContainerGenerator.ContainerFromIndex(AddList.SelectedIndex) is System.Windows.Controls.ListBoxItem item) // the box keeps the focus
                System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(item)?
                    .RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.SelectionItemPatternOnElementSelected);
        }
        else if (e.Key == Key.Enter && AddList.SelectedItem is Track track)
            Pick(track);
        else if (e.Key == Key.Escape && AddPopup.IsOpen)
            AddPopup.IsOpen = false;
        else
            return;
        e.Handled = true;
    }

    private void AddList_Pressed(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && System.Windows.Controls.ItemsControl.ContainerFromElement(AddList, d) is System.Windows.Controls.ListBoxItem { DataContext: Track track })
            Pick(track);
    }

    private void Pick(Track track)
    {
        AddPopup.IsOpen = false;
        AddBox.Clear();
        _asked++; // what was being looked for is not wanted any more
        Add([track]);
    }

    /// <summary>Puts whole songs at the playhead, one after another, each on the first lane that is free there.</summary>
    public async void Add(IReadOnlyList<Track> tracks)
    {
        var added = new List<Clip>();
        var at = _timeline.Head;
        foreach (var track in tracks)
        {
            var song = QueueStore.Entry.From(track);
            // some files and servers do not say how long a song is: the audio does
            var length = track.Duration > TimeSpan.Zero ? track.Duration.TotalSeconds : (await ReadAsync(song))?.Seconds ?? 0;
            if (length <= 0)
                continue; // ReadAsync said why
            if (added.Count == 0)
                Keep();
            var start = _timeline.BeatSnap && _timeline.Bpm > 0 ? Core.Clip.SnapToBeat(at, _timeline.Bpm) : at;
            var lane = Enumerable.Range(0, Core.Clip.Lanes)
                .FirstOrDefault(l => !_clips.Any(c => c.Lane == l && c.Start < start + length && c.End > start), -1);
            if (lane < 0) // every lane is taken there: after the last clip
                (lane, start) = (0, _clips.Max(c => c.End));
            var clip = new Clip(song, lane, start, 0, length);
            _clips.Add(clip);
            added.Add(clip);
            at = clip.End;
        }
        if (added.Count == 0)
            return;
        _timeline.SelectedIndex = _clips.IndexOf(added[^1]);
        Apply();
        _timeline.Focus(); // so Space plays
        added.ForEach(Load);
    }

    private void Split_Click(object sender, RoutedEventArgs e)
    {
        // the clip under the playhead is the one meant when the selected one is elsewhere
        if (Current?.SplitAt(_timeline.Head) is null && _clips.FindIndex(c => c.SplitAt(_timeline.Head) is not null) is >= 0 and var under)
            _timeline.SelectedIndex = under;
        if (Current?.SplitAt(_timeline.Head) is not { } halves)
        {
            Say("Put the playhead inside a clip, then split.");
            return;
        }
        Keep();
        _clips[_timeline.SelectedIndex] = halves.Left;
        _clips.Add(halves.Right);
        _timeline.SelectedIndex = _clips.Count - 1;
        Apply();
        _timeline.Focus();
    }

    private void Repeat_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } clip)
            return;
        Keep();
        _clips.Add(clip.Repeated());
        _timeline.SelectedIndex = _clips.Count - 1;
        Apply();
        _timeline.Focus();
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null)
            return;
        Keep();
        _clips.RemoveAt(_timeline.SelectedIndex);
        _timeline.SelectedIndex = -1;
        Apply();
        _timeline.Focus();
    }

    private void Undo() => Swap(_undo, _redo);

    private void Redo() => Swap(_redo, _undo);

    private void Swap(Stack<State> from, Stack<State> to)
    {
        if (from.Count == 0)
            return;
        to.Push(Now());
        var back = from.Pop();
        (_clips, _tracks) = (back.Clips, back.Tracks);
        if (_timeline.SelectedIndex >= _clips.Count)
            _timeline.SelectedIndex = -1;
        _lastSlider = default;
        _dirty = true;
        Apply();
        foreach (var clip in _clips.Where(c => AudioOf(c) is null))
            Load(clip); // one that could not be read before is tried again
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();

    private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    private void OnKey(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var focus = Keyboard.FocusedElement;
        if (ctrl && e.Key == Key.S)
        {
            SaveProject();
            e.Handled = true;
            return;
        }
        if (focus is System.Windows.Controls.TextBox)
            return; // typing
        if (ctrl && e.Key == Key.C)
            Copy();
        else if (ctrl && e.Key == Key.V)
            Paste();
        else if (ctrl && e.Key == Key.F)
            AddBox.Focus();
        else if (ctrl && e.Key == Key.Z)
            Undo();
        else if (ctrl && e.Key == Key.Y)
            Redo();
        else if (e.Key == Key.Space && focus is System.Windows.Controls.Primitives.ButtonBase)
            return; // it presses the button
        else if (focus is System.Windows.Controls.Slider && e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home)
            return; // they move the slider
        else if (e.Key == Key.Space)
            Play_Click(this, new RoutedEventArgs());
        else if (e.Key == Key.Delete)
            Remove_Click(this, new RoutedEventArgs());
        else if (!ctrl && e.Key == Key.S)
            Split_Click(this, new RoutedEventArgs());
        else if (!ctrl && e.Key == Key.D)
            Repeat_Click(this, new RoutedEventArgs());
        else if (ctrl && (e.Key is Key.Left or Key.Right) && _clips.Count > 0) // pick another clip
        {
            var byTime = Enumerable.Range(0, _clips.Count).OrderBy(i => _clips[i].Start).ThenBy(i => _clips[i].Lane).ToList();
            var at = byTime.IndexOf(_timeline.SelectedIndex) + (e.Key == Key.Right ? 1 : -1);
            _timeline.SelectedIndex = byTime[Math.Clamp(at, 0, byTime.Count - 1)];
            ShowClip();
            Reveal();
        }
        else if (Current is { } clip && (e.Key is Key.Left or Key.Right or Key.Up or Key.Down))
        {
            var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 1 : 0.1;
            Keep();
            Join(_timeline.SelectedIndex, clip.MovedTo(
                clip.Lane + (e.Key == Key.Down ? 1 : e.Key == Key.Up ? -1 : 0),
                clip.Start + (e.Key == Key.Right ? step : e.Key == Key.Left ? -step : 0)));
            Reveal();
        }
        else if (e.Key == Key.Home)
            Seek(0);
        else
            return;
        e.Handled = true;
    }

    // ---- playing ----

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_output?.PlaybackState == NAudio.Wave.PlaybackState.Playing)
        {
            Stop();
            return;
        }
        if (_clips.Count == 0)
            return;
        if (_timeline.Head >= _clips.Max(c => c.End) - Latency - 0.1) // where a finished play leaves it
            _timeline.Head = 0;
        _pauseMain();
        _renderer.Restart(_timeline.Head);
        try
        {
            var (output, setVolume) = SoundOutput.Open(NAudioPlayer.DefaultDevice, (int)(Latency * 1000));
            _output = output;
            setVolume(_volume());
            output.Init(new SampleToWaveProvider(_renderer));
            output.PlaybackStopped += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (_output == output)
                    Stop();
            });
            output.Play();
        }
        catch (Exception ex) // no sound device
        {
            Stop();
            Say($"Could not play: {ex.Message}");
            return;
        }
        Playing(true);
        _tick.Start();
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        Stop();
        Seek(0);
    }

    private void Stop()
    {
        _tick.Stop();
        var output = _output;
        _output = null;
        output?.Dispose();
        Playing(false);
    }

    /// <summary>The page was left, or the player started: the two are never heard at once.</summary>
    internal void Rest()
    {
        AddPopup.IsOpen = false;
        if (_output is not null)
            Stop();
    }

    private void Playing(bool on)
    {
        PlayButton.Content = on ? "\uE769" : "\uE768";
        AutomationProperties.SetName(PlayButton, on ? "Pause" : "Play");
    }

    private void Seek(double time)
    {
        _timeline.Head = time;
        _renderer.Position = time;
        ShowTime();
    }

    private void Follow()
    {
        _timeline.Head = Math.Max(0, _renderer.Position - Latency);
        var x = _timeline.Head * _timeline.Zoom;
        if (x > Scroller.HorizontalOffset + Scroller.ViewportWidth - 40 || x < Scroller.HorizontalOffset)
            Scroller.ScrollToHorizontalOffset(Math.Max(0, x - 40));
        ShowTime();
    }

    private static string Time(double s) => Core.Clip.Time(s);

    private void ShowTime() => TimeText.Text = $"{Time(_timeline.Head)} of {Time(_clips.Count == 0 ? 0 : _clips.Max(c => c.End))}";

    private void Timeline_Scrolled(object sender, System.Windows.Controls.ScrollChangedEventArgs e) =>
        _timeline.SetView(Scroller.HorizontalOffset, Scroller.ViewportWidth, Scroller.ViewportHeight);

    private void Zoom_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_timeline is not null)
            _timeline.Zoom = e.NewValue;
    }

    private void Timeline_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            ZoomSlider.Value *= e.Delta > 0 ? 1.25 : 0.8;
        else
            Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    /// <summary>After a clip was picked or nudged with the keys.</summary>
    private void Reveal()
    {
        if (Current is not { } clip)
            return;
        var x = clip.Start * _timeline.Zoom;
        if (x < Scroller.HorizontalOffset || x > Scroller.HorizontalOffset + Scroller.ViewportWidth - 40)
            Scroller.ScrollToHorizontalOffset(Math.Max(0, x - 40));
    }

    // ---- files ----

    private string Filter => $"Disctop remix (*{RemixFile.Extension})|*{RemixFile.Extension}";

    private void Save_Click(object sender, RoutedEventArgs e) => SaveProject();

    /// <summary>False when it was cancelled or failed.</summary>
    private bool SaveProject()
    {
        var path = _file;
        if (path is null)
        {
            Directory.CreateDirectory(_folder);
            var dialog = new SaveFileDialog { Filter = Filter, InitialDirectory = _folder, FileName = "My remix" };
            if (dialog.ShowDialog() != true)
                return false;
            path = dialog.FileName;
        }
        if (RemixFile.Save(path, _clips, _tracks) is { } error)
        {
            Say(error);
            return false;
        }
        _file = path;
        _dirty = false;
        Title = $"Remix studio: {Path.GetFileNameWithoutExtension(path)}";
        Say("Saved.");
        return true;
    }

    private bool MayDiscard()
    {
        if (!_dirty)
            return true;
        BringForward(); // closing Discus asks this too, and a question over a minimised window could not be seen
        return PromptWindow.ConfirmRemoval(this, "Unsaved remix", "Discard the changes to this remix?", "Discard");
    }

    public void BringForward() => ((MainWindow)Application.Current.MainWindow).ShowPage(this);

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!MayDiscard())
            return;
        Directory.CreateDirectory(_folder);
        var dialog = new OpenFileDialog { Filter = Filter, InitialDirectory = _folder };
        if (dialog.ShowDialog() == true)
            OpenProject(dialog.FileName);
    }

    public void OpenProject(string path)
    {
        if (RemixFile.Load(path) is not { } clips)
        {
            Say("That file could not be read as a remix.");
            return;
        }
        Stop();
        _tracks = RemixFile.Tracks(path);
        (_clips, _file, _dirty) = (clips, path, false);
        _undo.Clear();
        _redo.Clear();
        _timeline.SelectedIndex = -1;
        Title = $"Remix studio: {Path.GetFileNameWithoutExtension(path)}";
        Apply();
        Seek(0);
        foreach (var clip in clips)
            Load(clip);
    }

    private bool CanExport()
    {
        if (_clips.Count == 0)
            Say("There is nothing to export yet.");
        else if (_clips.Any(c => AudioOf(c) is null))
            Say("Some songs are not loaded, so the export would have silent gaps. Wait, or remove those clips.");
        else
            return true;
        return false;
    }

    /// <summary>The finished remix as a song in the shared folder.</summary>
    private async void Phone_Click(object sender, RoutedEventArgs e)
    {
        if (!CanExport())
            return;
        if (_phone() is not { } made)
        {
            Say("Choose the folder you share with your phone first: Settings, Shared with your phone.");
            return;
        }
        if (PromptWindow.AskName(this, "Send to phone", "What should this remix be called on your phone?",
            _file is null ? "My remix" : Path.GetFileNameWithoutExtension(_file), "Send") is not { } name)
            return;
        if (File.Exists(made.RemixPath(name))
            && !PromptWindow.Confirm(this, "Send to phone", $"You already sent a remix called {name}. Replace it?", "Replace"))
            return;
        var (clips, audio) = (_clips.ToList(), new Dictionary<string, SongAudio?>(_audio));
        PhoneButton.IsEnabled = false;
        Say("Making the song for your phone...");
        try
        {
            var mix = Mix(clips, audio);
            await Task.Run(() => RemixRenderer.Send(made, name, mix()));
            Say($"{name} is in the shared folder. It shows in Discus under Remixes once your phone has synced.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
            or System.Runtime.InteropServices.COMException or TagLib.CorruptFileException)
        {
            Say($"Could not send it: {ex.Message}");
        }
        PhoneButton.IsEnabled = true;
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (!CanExport())
            return;
        var dialog = new SaveFileDialog
        {
            Filter = "WAV audio (*.wav)|*.wav|MP3 audio (*.mp3)|*.mp3|AAC audio (*.m4a)|*.m4a",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            FileName = _file is null ? "My remix" : Path.GetFileNameWithoutExtension(_file),
        };
        if (dialog.ShowDialog() != true)
            return;
        var path = Path.GetFullPath(dialog.FileName);
        // the dialog only asks "replace?": a song that is in the remix is never written over
        if (_clips.Any(c => c.Song.Local && string.Equals(Path.GetFullPath(c.Song.Id), path, StringComparison.OrdinalIgnoreCase)))
        {
            Say("That is one of the songs in this remix. Choose another name.");
            return;
        }
        if (File.Exists(path) && _music is { Length: > 0 }
            && path.StartsWith(Path.GetFullPath(_music).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            Say("A file in your music folder has that name. Export never replaces your music, so choose another name.");
            return;
        }
        var (clips, audio) = (_clips.ToList(), new Dictionary<string, SongAudio?>(_audio));
        ExportButton.IsEnabled = false;
        Say("Exporting...");
        try
        {
            var mix = Mix(clips, audio);
            await Task.Run(() => RemixRenderer.Export(path, mix()));
            Say($"Exported to {path}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or InvalidOperationException or System.Runtime.InteropServices.COMException) // the last two: no encoder
        {
            Say($"Could not export: {ex.Message}");
        }
        finally
        {
            ExportButton.IsEnabled = true;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e) => e.Cancel = !MayDiscard();
}
