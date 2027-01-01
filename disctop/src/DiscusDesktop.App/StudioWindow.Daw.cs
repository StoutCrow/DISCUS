using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DiscusDesktop.Core;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

// The studio as a small workstation: tracks with their own strip, loop, metronome, copy and paste, files from disk.
public partial class StudioWindow
{
    private sealed record State(List<Clip> Clips, TrackSettings[] Tracks);

    private static TrackSettings[] PlainTracks() => Enumerable.Range(0, Core.Clip.Lanes).Select(_ => new TrackSettings()).ToArray();

    private State Now() => new([.. _clips], [.. _tracks]);

    private int _track;
    private Clip? _copied;
    private (int, double, double, string) _headersShown;
    private readonly List<(Slider Slider, TextBlock Value, Func<TrackSettings, double> Get, Func<double, string> Words)> _strip = [];

    private void BuildDaw()
    {
        for (var semitones = -12; semitones <= 12; semitones++)
            PitchBox.Items.Add(new ComboBoxItem { Content = semitones.ToString("+0;-0;0") });
        string Percent(double v) => $"{v * 100:0}%";
        string Decibels(double v) => $"{v:+0;-0;0} dB";
        Strip("Volume", 0, 1.5, t => t.Volume, (t, v) => t with { Volume = v }, Percent);
        Strip("Pan", -1, 1, t => t.Pan, (t, v) => t with { Pan = v }, v => v == 0 ? "C" : $"{(v < 0 ? "L" : "R")}{Math.Abs(v) * 100:0}");
        Strip("Bass", -12, 12, t => t.Bass, (t, v) => t with { Bass = v }, Decibels);
        Strip("Mid", -12, 12, t => t.Mid, (t, v) => t with { Mid = v }, Decibels);
        Strip("Treble", -12, 12, t => t.Treble, (t, v) => t with { Treble = v }, Decibels);
        Strip("Compress", 0, 1, t => t.Compress, (t, v) => t with { Compress = v }, Percent);
        Strip("Echo", 0, 1, t => t.Echo, (t, v) => t with { Echo = v }, Percent);
        Strip("Reverb", 0, 1, t => t.Reverb, (t, v) => t with { Reverb = v }, Percent);
        Scroller.ScrollChanged += (_, _) => ShowTracks();
        Scroller.SizeChanged += (_, _) => ShowTracks();
        PickTrack(0);
    }

    private void Strip(string name, double least, double most, Func<TrackSettings, double> get, Func<TrackSettings, double, TrackSettings> set, Func<double, string> words)
    {
        var slider = new Slider { Style = (Style)FindResource("Bar"), Width = 72, Minimum = least, Maximum = most, SmallChange = (most - least) / 40, LargeChange = (most - least) / 10 };
        System.Windows.Automation.AutomationProperties.SetName(slider, "Track " + name.ToLowerInvariant());
        var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Width = 44, TextAlignment = TextAlignment.Right };
        value.SetResourceReference(TextBlock.ForegroundProperty, "SubtleFg");
        slider.ValueChanged += (_, e) =>
        {
            if (_showing)
                return;
            var now = Environment.TickCount64;
            if (!ReferenceEquals(_lastSlider.Slider, slider) || _lastSlider.Clip != _track || now - _lastSlider.At > 800)
                Keep(); // one undo step for a whole drag of a slider
            _lastSlider = new(_track, slider, now);
            _dirty = true;
            var v = Math.Abs(e.NewValue) < (most - least) / 80 ? 0 : e.NewValue; // the middle is easy to find again
            _tracks[_track] = set(_tracks[_track], v);
            Apply();
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 4) };
        row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        row.Children.Add(slider);
        row.Children.Add(value);
        TrackPanel.Children.Add(row);
        _strip.Add((slider, value, get, words));
    }

    private void PickTrack(int track)
    {
        _track = track;
        ShowTracks();
    }

    private void PanelPick_Checked(object sender, RoutedEventArgs e)
    {
        if (TrackPanel is null || ClipPanel is null)
            return;
        var track = TrackPick.IsChecked == true;
        TrackPanel.Visibility = track ? Visibility.Visible : Visibility.Collapsed;
        ClipPanel.Visibility = track ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowTracks()
    {
        TrackPick.Content = $"Track {_track + 1}";
        var was = _showing;
        _showing = true;
        foreach (var (slider, value, get, words) in _strip)
        {
            slider.Value = get(_tracks[_track]);
            value.Text = words(get(_tracks[_track]));
        }
        _showing = was;

        // the headers stand level with the lanes; built again only when that changes
        var shown = (_timeline.LaneCount, _timeline.LaneHeight, Scroller.VerticalOffset,
            _track + string.Concat(_tracks.Select(t => $"{(t.Mute ? 1 : 0)}{(t.Solo ? 1 : 0)}")));
        if (shown == _headersShown)
            return;
        _headersShown = shown;
        Headers.Children.Clear();
        for (var i = 0; i < _timeline.LaneCount; i++)
        {
            var lane = i;
            var name = new Button { Content = $"Track {i + 1}", Style = (Style)FindResource("Quiet"), Margin = new Thickness(0), Padding = new Thickness(2), FontWeight = i == _track ? FontWeights.SemiBold : FontWeights.Normal };
            name.Click += (_, _) => { PickTrack(lane); TrackPick.IsChecked = true; };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            buttons.Children.Add(Toggle("M", "Mute", _tracks[i].Mute, lane, t => t with { Mute = !t.Mute }));
            buttons.Children.Add(Toggle("S", "Solo", _tracks[i].Solo, lane, t => t with { Solo = !t.Solo }));
            var head = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(name);
            head.Children.Add(buttons);
            var box = new Border { Height = _timeline.LaneHeight, Width = 76, Child = head, BorderThickness = new Thickness(0, 0, 0, 1) };
            box.SetResourceReference(Border.BorderBrushProperty, "DividerBrush");
            Canvas.SetTop(box, StudioTimeline.RulerHeight + i * _timeline.LaneHeight - Scroller.VerticalOffset);
            Headers.Children.Add(box);
        }
    }

    private ToggleButton Toggle(string letter, string name, bool on, int lane, Func<TrackSettings, TrackSettings> flip)
    {
        var button = new ToggleButton { Style = (Style)FindResource("Switch"), Content = letter, IsChecked = on, Width = 28, Height = 22, Margin = new Thickness(2, 0, 2, 0), ToolTip = name };
        System.Windows.Automation.AutomationProperties.SetName(button, $"{name} track {lane + 1}");
        button.Click += (_, _) =>
        {
            Keep();
            _tracks[lane] = flip(_tracks[lane]);
            Apply();
        };
        return button;
    }

    private void Pitch_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_showing || Current is not { } clip || PitchBox.SelectedIndex < 0 || clip.Pitch == PitchBox.SelectedIndex - 12)
            return;
        Keep();
        Replace(_timeline.SelectedIndex, clip with { Pitch = PitchBox.SelectedIndex - 12 });
    }

    private void KeepPitch_Click(object sender, RoutedEventArgs e)
    {
        if (Current is not { } clip)
            return;
        Keep();
        Replace(_timeline.SelectedIndex, clip with { KeepPitch = KeepPitchBox.IsChecked == true });
    }

    private void Loop_Click(object sender, RoutedEventArgs e)
    {
        if (LoopButton.IsChecked != true)
            _renderer.Loop = null;
        else if (Current is { } clip)
        {
            _renderer.Loop = (clip.Start, clip.End);
            Say($"Looping {Time(clip.Start)} to {Time(clip.End)}.");
        }
        else
        {
            LoopButton.IsChecked = false;
            Say("Pick a clip first: the loop plays its stretch, on every track.");
        }
    }

    private void Metronome_Click(object sender, RoutedEventArgs e) => _renderer.Metronome = MetronomeButton.IsChecked == true;

    private void Copy() => _copied = Current ?? _copied;

    // at the playhead, on the track in hand
    private void Paste()
    {
        if (_copied is not { } clip)
            return;
        Keep();
        _clips.Add(clip.MovedTo(_track, _timeline.Head) with { FadeIn = 0, FadeOut = 0 });
        _timeline.SelectedIndex = _clips.Count - 1;
        Apply();
        Load(_clips[^1]);
    }

    private void AddFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Add sound files",
            Filter = "Sound|*.mp3;*.flac;*.wav;*.m4a;*.aac;*.ogg;*.opus;*.wma;*.aif;*.aiff|All files|*.*",
            Multiselect = true,
        };
        if (dialog.ShowDialog() == true)
            Add(dialog.FileNames.Select(f => new Track { Id = f, Title = Path.GetFileNameWithoutExtension(f), Source = TrackSource.Local, PlaybackUri = f }).ToList());
    }

    /// <summary>The desk as it is now, to be read on another thread for an export.</summary>
    private Func<StudioMixer> Mix(List<Clip> clips, Dictionary<string, SongAudio?> audio)
    {
        var (tracks, bpm) = (_tracks.ToArray(), _timeline.Bpm);
        return () =>
        {
            var mixer = new StudioMixer { MasterGain = RemixRenderer.DefaultMasterGain };
            mixer.Set(clips, c => audio.GetValueOrDefault(AudioKey(c))?.For(c), tracks, bpm);
            return mixer;
        };
    }
}
