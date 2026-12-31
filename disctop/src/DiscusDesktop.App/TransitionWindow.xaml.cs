using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;
using DiscusDesktop.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Cue = DiscusDesktop.Core.Cue;
using Track = DiscusDesktop.Core.Track;

namespace DiscusDesktop.App;

/// <summary>Makes or changes the transition between two songs: where the first is left, where the second starts, how long
/// they overlap, and how often shuffle puts them together. Preview plays it on an output of its own.</summary>
public partial class TransitionWindow : Window
{
    private const double LeadIn = 6, Tail = 6, DefaultLength = 8, Latency = 0.15;

    private readonly TransitionStore _store;
    private readonly Track _from, _to;
    private readonly string _fromUri, _toUri;
    private readonly float _volume;
    private readonly Transition? _made;
    private readonly TransitionTimeline _timeline = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private SplicePreview? _mix; // once both songs are decoded
    private IWavePlayer? _output;
    private NAudioPlayer? _streamed; // used until then

    /// <summary>True once the transition was saved or removed.</summary>
    public bool Saved { get; private set; }

    public TransitionWindow(Window owner, TransitionStore store, Track from, Track to, string fromUri, string toUri, float volume)
    {
        InitializeComponent();
        Owner = owner;
        (_store, _from, _to, _fromUri, _toUri, _volume) = (store, from, to, fromUri, toUri, volume);
        _made = store.Find(from, to);
        TimelineHost.Content = _timeline;
        AutomationProperties.SetName(_timeline, "Both songs on a time line. Left and Right move where the second comes in.");
        _timeline.SetSongs(Label(from), from.Duration.TotalSeconds, Label(to), to.Duration.TotalSeconds);
        OutSlider.Maximum = from.Duration.TotalSeconds;
        InSlider.Maximum = to.Duration.TotalSeconds;
        OutSlider.Value = Math.Clamp(_made?.OutAt ?? Math.Max(0, from.Duration.TotalSeconds - DefaultLength), 0, from.Duration.TotalSeconds);
        InSlider.Value = Math.Clamp(_made?.InAt ?? 0, 0, to.Duration.TotalSeconds);
        LengthSlider.Value = Math.Clamp(_made?.Length ?? DefaultLength, 0, MaxOverlap(OutSlider.Value, InSlider.Value));
        if (_made is { Always: false })
            SometimesChoice.IsChecked = true;
        switch (_made?.Curve ?? FadeCurve.Smooth)
        {
            case FadeCurve.Linear: LinearCurveChoice.IsChecked = true; break;
            case FadeCurve.Sharp: SharpCurveChoice.IsChecked = true; break;
            default: SmoothCurveChoice.IsChecked = true; break;
        }
        RemoveButton.Visibility = _made is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateModeBanner(owner);
        Refresh();
        _timeline.Changed += Show;
        _timeline.Released += () => // hear the new join from just before it
        {
            if (_output is not null)
                _mix!.Position = Math.Max(0, OutSlider.Value - LeadIn);
        };
        _tick.Tick += (_, _) =>
        {
            if (_mix is not null && _output is not null)
                _timeline.Head = Math.Max(0, _mix.Position - Latency);
        };
        PreviewKeyDown += OnKey;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Loaded += async (_, _) =>
        {
            _timeline.Focus();
            await LoadAsync();
        };
        Closed += (_, _) => StopPreview();
    }

    /// <summary>Decodes both songs, once: after that the preview starts at once and the waveforms are sharp.</summary>
    private async Task LoadAsync()
    {
        try
        {
            var first = Task.Run(() => SongAudio.Load(_fromUri));
            var second = Task.Run(() => SongAudio.Load(_toUri));
            await Task.WhenAll(first, second);
            _mix = new SplicePreview(first.Result, second.Result);
            _timeline.SetAudio(first.Result, second.Result);
            Refresh();
        }
        catch (Exception ex) // any decoder can fail on a damaged or missing file
        {
            Status.Text = $"Could not read the songs: {ex.Message}";
        }
    }

    private static string Label(Track t) => string.IsNullOrWhiteSpace(t.Artist) ? t.Title : $"{t.Title} by {t.Artist}";

    private static string At(double seconds) => Core.Clip.Time(seconds);

    private Splice Splice => new(OutSlider.Value, InSlider.Value, LengthSlider.Value);

    private void Show(Splice splice) => (OutSlider.Value, InSlider.Value, LengthSlider.Value) = (splice.OutAt, splice.InAt, splice.Length);

    private FadeCurve SelectedCurve => LinearCurveChoice.IsChecked == true ? FadeCurve.Linear
        : SharpCurveChoice.IsChecked == true ? FadeCurve.Sharp : FadeCurve.Smooth;

    private void UpdateModeBanner(Window owner)
    {
        if (owner is MainWindow main && main.Player.Plain)
        {
            ModeBanner.Text = "Transitions bypassed — Plain playback mode is on. Turn off Plain mode to hear custom transitions during playback.";
            ModeBanner.SetResourceReference(ForegroundProperty, "TextFg");
        }
        else if (owner is MainWindow mainRepeat && mainRepeat.Player.Repeat == RepeatMode.One)
        {
            ModeBanner.Text = "Transitions bypassed — Repeat One is on. Switch Repeat off to hear custom transitions during playback.";
            ModeBanner.SetResourceReference(ForegroundProperty, "TextFg");
        }
        else
        {
            ModeBanner.Text = "Transitions active — this transition will play when these songs meet in the queue.";
            ModeBanner.SetResourceReference(ForegroundProperty, "SubtleFg");
        }
    }

    private void Refresh()
    {
        OutText.Text = At(OutSlider.Value);
        InText.Text = At(InSlider.Value);
        LengthText.Text = LengthSlider.Value <= 0 ? "Cut" : $"{LengthSlider.Value:0.#} s";
        CurveText.Text = SelectedCurve switch
        {
            FadeCurve.Linear => "Steady straight-line crossfade.",
            FadeCurve.Sharp => "Fast changeover that holds each song longer.",
            _ => "Equal-power S-curve for a seamless blend.",
        };
        OftenText.Text = AlwaysChoice.IsChecked == true
            ? "Shuffle always plays the second song after the first."
            : "Shuffle plays the second song after the first about one time in three.";
        _timeline.Splice = Splice;
        _mix?.Set(Splice, Tail);
        // an edit behind or far ahead of the playhead: hear the new join from just before it
        if (_output is not null && _mix is not null
            && (_mix.Position > OutSlider.Value || _mix.Position < OutSlider.Value - LeadIn - 0.5))
            _mix.Position = Math.Max(0, OutSlider.Value - LeadIn);
        AutomationProperties.SetHelpText(_timeline,
            $"The first song is left at {OutText.Text}, the second starts at {InText.Text}, overlap {LengthText.Text}.");
    }

    private void Cue_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OftenText is not null && CurveText is not null) // still loading otherwise
            Refresh();
    }

    private void Often_Checked(object sender, RoutedEventArgs e)
    {
        if (OftenText is not null && CurveText is not null)
            Refresh();
    }

    private void Curve_Checked(object sender, RoutedEventArgs e)
    {
        if (OftenText is not null && CurveText is not null)
            Refresh();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!_timeline.IsKeyboardFocused)
            return; // the sliders and buttons keep their own keys
        if (e.Key == Key.Space)
            Preview_Click(this, new RoutedEventArgs());
        else if (e.Key is Key.Left or Key.Right)
        {
            var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 1 : 0.1;
            Show(Splice.Dragged(SplicePart.Second, e.Key == Key.Right ? step : -step, _from.Duration.TotalSeconds, _to.Duration.TotalSeconds));
        }
        else
            return;
        e.Handled = true;
    }

    private void Playing(bool on)
    {
        PreviewButton.Content = on ? "\uE71A" : "\uE768";
        AutomationProperties.SetName(PreviewButton, on ? "Stop preview" : "Preview");
    }

    private async void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (_output is not null || _streamed is not null)
        {
            StopPreview();
            return;
        }
        var start = Math.Max(0, OutSlider.Value - LeadIn);
        NAudioPlayer? player = null;
        try
        {
            if (_mix is not null && _mix.Covers(Splice))
            {
                _mix.Set(Splice, Tail);
                _mix.Position = start;
                var (output, setVolume) = SoundOutput.Open(NAudioPlayer.DefaultDevice, (int)(Latency * 1000));
                _output = output;
                setVolume(_volume);
                output.Init(new SampleToWaveProvider(_mix));
                output.PlaybackStopped += (_, _) => Dispatcher.BeginInvoke(() =>
                {
                    if (_output == output)
                        StopPreview();
                });
                output.Play();
                Playing(true);
                _tick.Start();
                return;
            }
            // not decoded yet: stream it
            player = _streamed = new NAudioPlayer { Volume = _volume };
            Playing(true);
            Status.Text = "Opening both songs...";
            await player.PreviewAsync(_fromUri, TimeSpan.FromSeconds(start), _toUri, TimeSpan.FromSeconds(LengthSlider.Value),
                new Cue(TimeSpan.FromSeconds(OutSlider.Value), TimeSpan.FromSeconds(InSlider.Value)));
            if (_streamed != player)
                return;
            Status.Text = "";
            await Task.Delay(TimeSpan.FromSeconds(OutSlider.Value - start + LengthSlider.Value + Tail));
            if (_streamed == player)
                StopPreview();
        }
        catch (Exception ex) // any decoder or the sound device can fail
        {
            if (player is not null && _streamed != player)
                return; // already stopped
            StopPreview();
            Status.Text = $"Could not play it: {ex.Message}";
        }
    }

    internal void StopPreview()
    {
        _tick.Stop();
        var output = _output;
        _output = null;
        output?.Dispose();
        _streamed?.Dispose();
        _streamed = null;
        _timeline.Head = null;
        Playing(false);
        Status.Text = "";
    }

    private double MaxOverlap(double outAt, double inAt) =>
        Math.Max(0, Math.Min(Splice.Longest, Math.Min(_from.Duration.TotalSeconds - outAt, _to.Duration.TotalSeconds - inAt)));

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var outAt = Math.Round(Math.Clamp(OutSlider.Value, 0, _from.Duration.TotalSeconds), 2);
        var inAt = Math.Round(Math.Clamp(InSlider.Value, 0, _to.Duration.TotalSeconds), 2);
        var length = Math.Round(Math.Clamp(LengthSlider.Value, 0, MaxOverlap(outAt, inAt)), 2);
        Done(_store.Put(new Transition(
            QueueStore.Entry.From(_from), QueueStore.Entry.From(_to), outAt, inAt,
            length, AlwaysChoice.IsChecked == true, SelectedCurve)));
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => Done(_made is null ? null : _store.Remove(_made));

    private void Done(string? error)
    {
        if (error is null)
        {
            Saved = true;
            Close();
        }
        else
            Status.Text = error;
    }
}
