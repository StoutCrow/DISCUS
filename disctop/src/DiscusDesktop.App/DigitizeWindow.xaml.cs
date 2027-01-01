using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DiscusDesktop.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DiscusDesktop.App;

/// <summary>Records a side of a record or tape from an input, finds the songs by the quiet between them, and saves each as a
/// tagged FLAC in the music folder. The recording is written to disk as it goes and is kept; nothing is overwritten.</summary>
public partial class DigitizeWindow : Window
{
    private sealed class SongRow
    {
        public int Number { get; init; }
        public string Title { get; set; } = "";
        public string Start { get; set; } = "";
        public string End { get; set; } = "";
    }

    private sealed record ShelfDisc(OwnedDisc? Disc)
    {
        public override string ToString() => Disc is null ? "Not from my shelf" : $"{Disc.Artist} - {Disc.Album} ({Disc.Format})";
    }

    private static readonly TimeSpan LevelWindow = TimeSpan.FromMilliseconds(100);

    private readonly string _music;
    private readonly DiscDetails _details;
    private WasapiCapture? _capture;
    private WaveFileWriter? _writer;
    private string? _recording;
    private DateTime _flushed;
    private bool _clipped;
    private IReadOnlyList<string> _titles = [];

    internal DigitizeWindow(Window owner, string music, IReadOnlyList<OwnedDisc> discs, DiscDetails details)
    {
        InitializeComponent();
        Owner = owner;
        _music = music;
        _details = details;
        using (var devices = new MMDeviceEnumerator())
            Inputs.ItemsSource = devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).ToList();
        Inputs.SelectedIndex = Inputs.Items.Count > 0 ? 0 : -1;
        if (Inputs.Items.Count == 0)
        {
            RecordButton.IsEnabled = false;
            Status.Text = "This PC has no input to record from. Connect one, then open this window again.";
        }
        Discs.ItemsSource = discs.Where(d => d.Format != "cd").Select(d => new ShelfDisc(d)).Prepend(new ShelfDisc(null)).ToList();
        Discs.SelectedIndex = 0;
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Closing += (_, e) =>
        {
            if (_capture is null)
                return;
            e.Cancel = true;
            Status.Text = "Press Stop first, so the recording is finished.";
        };
    }

    private void Disc_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Discs.SelectedItem is not ShelfDisc { Disc: { } disc })
        {
            _titles = [];
            return;
        }
        (ArtistBox.Text, AlbumBox.Text) = (disc.Artist, disc.Album);
        _titles = _details.Of(disc)?.Tracks?.Select(SideSplitter.Title).ToList() ?? [];
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_capture is not null)
        {
            _capture.StopRecording(); // RecordingStopped finishes the file
            RecordButton.IsEnabled = false;
            return;
        }
        if (Inputs.SelectedItem is not MMDevice device)
            return;
        try
        {
            // not in the music folder: the library would list the whole side as a song
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Discus recordings");
            Directory.CreateDirectory(folder);
            _recording = Path.Combine(folder, $"side {DateTime.Now:yyyy-MM-dd HHmmss}.wav");
            _capture = new WasapiCapture(device);
            _writer = new WaveFileWriter(_recording, _capture.WaveFormat);
            _clipped = false;
            _capture.DataAvailable += Captured;
            _capture.RecordingStopped += Stopped;
            _capture.StartRecording();
        }
        catch (Exception ex) // a device can refuse in many ways
        {
            Finish();
            Status.Text = $"Could not record: {ex.Message}";
            return;
        }
        RecordButton.Content = "Stop";
        OpenButton.IsEnabled = Inputs.IsEnabled = FindButton.IsEnabled = SaveButton.IsEnabled = false;
    }

    private void Captured(object? sender, WaveInEventArgs e)
    {
        if (_writer is not { } writer || _capture is not { } capture)
            return;
        writer.Write(e.Buffer, 0, e.BytesRecorded);
        if (DateTime.UtcNow - _flushed > TimeSpan.FromSeconds(5))
        {
            writer.Flush(); // keeps the header true, so a crash does not lose the side
            _flushed = DateTime.UtcNow;
        }
        var samples = new BufferedWaveProvider(capture.WaveFormat) { BufferLength = e.BytesRecorded + 4096, ReadFully = false };
        samples.AddSamples(e.Buffer, 0, e.BytesRecorded);
        var block = new float[e.BytesRecorded / (capture.WaveFormat.BitsPerSample / 8)];
        var read = samples.ToSampleProvider().Read(block, 0, block.Length);
        var peak = 0f;
        for (var i = 0; i < read; i++)
            peak = Math.Max(peak, Math.Abs(block[i]));
        _clipped |= peak >= 0.999f;
        var time = TimeSpan.FromSeconds((double)writer.Length / capture.WaveFormat.AverageBytesPerSecond);
        Dispatcher.BeginInvoke(() =>
        {
            Level.Value = peak;
            Status.Text = $"Recording {Clock(time)}" + (_clipped ? ". Too loud: it clipped. Turn the input down and record again." : "");
        });
    }

    private void Stopped(object? sender, StoppedEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        Finish();
        RecordButton.Content = "Record";
        RecordButton.IsEnabled = OpenButton.IsEnabled = Inputs.IsEnabled = FindButton.IsEnabled = true;
        Level.Value = 0;
        Status.Text = (e.Exception is { } error ? $"Recording stopped: {error.Message}. " : "Recorded. ")
            + (_clipped ? "It clipped in places. " : "") + $"Kept as {_recording}";
        if (e.Exception is null)
            Find_Click(this, new RoutedEventArgs());
    });

    private void Finish()
    {
        _capture?.Dispose();
        _writer?.Dispose();
        (_capture, _writer) = (null, null);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Open a recording of one side", Filter = "Sound files|*.wav;*.flac;*.mp3;*.m4a|All files|*.*" };
        if (dialog.ShowDialog(this.Shown()) != true)
            return;
        _recording = dialog.FileName;
        _clipped = false;
        FindButton.IsEnabled = true;
        Find_Click(this, e);
    }

    private async void Find_Click(object sender, RoutedEventArgs e)
    {
        if (_recording is not { } path)
            return;
        var count = int.TryParse(CountBox.Text, out var n) && n > 0 ? n : 0;
        var first = int.TryParse(FirstBox.Text, out var f) && f > 0 ? f : 1;
        FindButton.IsEnabled = SaveButton.IsEnabled = false;
        Status.Text = "Listening for the gaps...";
        try
        {
            var songs = await Task.Run(() => SideSplitter.Split(Levels(path), LevelWindow, count));
            SongList.ItemsSource = songs.Select((s, i) => new SongRow
            {
                Number = first + i,
                Title = first + i <= _titles.Count ? _titles[first + i - 1] : $"Track {first + i}",
                Start = Clock(s.Start),
                End = Clock(s.End),
            }).ToList();
            Status.Text = songs.Count == 0 ? "Only silence was found. Check the input and record again."
                : $"{songs.Count} {(songs.Count == 1 ? "song" : "songs")} found. Check the names and times, then save.";
            SaveButton.IsEnabled = songs.Count > 0;
        }
        catch (Exception ex) // decoders fail in many ways
        {
            Status.Text = $"Could not read the recording: {ex.Message}";
        }
        FindButton.IsEnabled = true;
    }

    private static List<float> Levels(string path)
    {
        using var reader = new MediaFoundationReader(path);
        var samples = reader.ToSampleProvider();
        var block = new float[(int)(samples.WaveFormat.SampleRate * LevelWindow.TotalSeconds) * samples.WaveFormat.Channels];
        var levels = new List<float>();
        for (int read; (read = samples.Read(block, 0, block.Length)) > 0;)
        {
            double sum = 0;
            for (var i = 0; i < read; i++)
                sum += block[i] * block[i];
            levels.Add((float)Math.Sqrt(sum / read));
        }
        return levels;
    }

    private static string Clock(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}.{t.Milliseconds / 100}";

    private static TimeSpan? Time(string text)
    {
        var parts = text.Split(':');
        return parts.Length == 2 && int.TryParse(parts[0], out var m)
            && double.TryParse(parts[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var s)
            ? TimeSpan.FromSeconds(m * 60 + s) : null;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_recording is not { } source || SongList.ItemsSource is not List<SongRow> rows)
            return;
        var (artist, album) = (ArtistBox.Text.Trim(), AlbumBox.Text.Trim());
        var cuts = rows.Select(r => (Row: r, From: Time(r.Start), To: Time(r.End))).ToList();
        if (artist.Length == 0 || album.Length == 0)
        {
            Status.Text = "Give the artist and the album first.";
            return;
        }
        if (cuts.FirstOrDefault(c => c.From is null || c.To is null || c.To <= c.From).Row is { } bad)
        {
            Status.Text = $"Song {bad.Number} has a time that does not work. Write it as minutes:seconds.";
            return;
        }
        SaveButton.IsEnabled = FindButton.IsEnabled = false;
        var folder = Path.Combine(_music, SideSplitter.FileName(artist), SideSplitter.FileName(album));
        try
        {
            var (saved, kept) = await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                int saved = 0, kept = 0;
                foreach (var (row, from, to) in cuts)
                {
                    var path = Path.Combine(folder, $"{row.Number:00} {SideSplitter.FileName(row.Title)}.flac");
                    if (File.Exists(path))
                    {
                        kept++;
                        continue;
                    }
                    FlacCut.Write(source, path, from!.Value, to!.Value, part =>
                    {
                        using var file = TagLib.File.Create(part);
                    file.Tag.Title = row.Title;
                    file.Tag.Performers = [artist];
                    file.Tag.AlbumArtists = [artist];
                    file.Tag.Album = album;
                    file.Tag.Track = (uint)row.Number;
                    file.Save();
                    });
                    saved++;
                }
                return (saved, kept);
            });
            Status.Text = $"Saved {saved} {(saved == 1 ? "song" : "songs")} to {folder}."
                + (kept > 0 ? $" {kept} already there were left as they are." : "");
        }
        catch (Exception ex) // the encoder and the tags can fail in many ways
        {
            Status.Text = $"Could not save: {ex.Message}. The recording is still at {source}";
        }
        SaveButton.IsEnabled = FindButton.IsEnabled = true;
    }
}
