using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DiscusDesktop.Core;
using NAudio.Wave;

namespace DiscusDesktop.App;

/// <summary>Records the screen to MP4 with the FFmpeg on this computer, with what the speakers play if asked. Never the
/// microphone.</summary>
internal sealed class RecordWindow : MediaPage
{
    private readonly Button _start, _stop;
    private readonly CheckBox _sound = new() { Content = "Include the computer's sound", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch _time = new();
    private Process? _video;
    private WasapiLoopbackCapture? _capture;
    private WaveFileWriter? _wave;
    private WasapiOut? _silence;
    private string _ffmpeg = "", _out = "", _picture = "", _audio = "";

    public RecordWindow() : base("Record the screen")
    {
        _start = Add("Start recording", Start);
        _stop = Add("Stop", () => _ = Stop());
        Bar.Children.Add(_sound);
        _stop.IsEnabled = false;
        Said.Text = "Records everything on your screens. Saved in Videos, in \"Disctop recordings\".";
        _tick.Tick += (_, _) =>
        {
            if (_video is { HasExited: true })
                _ = Stop();
            else
                Said.Text = $"\u25CF Recording {_time.Elapsed:hh\\:mm\\:ss}";
        };
        Closing += (_, e) =>
        {
            if (_video is null)
                return;
            e.Cancel = true;
            Said.Text = "Stop the recording first.";
        };
        Application.Current.Exit += (_, _) => Quit();
    }

    private void Start()
    {
        if (_video is not null)
            return;
        if (Converter.Find("ffmpeg.exe", Environment.GetEnvironmentVariable("PATH"), File.Exists) is not { } ffmpeg)
        {
            Said.Text = "FFmpeg is not installed. Install it (winget install ffmpeg), restart Discus, and try again.";
            return;
        }
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Disctop recordings");
            Directory.CreateDirectory(folder);
            var name = Path.Combine(folder, $"Screen {DateTime.Now:yyyy-MM-dd HH-mm-ss}");
            (_ffmpeg, _out, _picture, _audio) = (ffmpeg, name + ".mp4", name + ".picture.mp4", name + ".sound.wav");

            if (_sound.IsChecked == true)
            {
                _capture = new WasapiLoopbackCapture();
                _wave = new WaveFileWriter(_audio, _capture.WaveFormat);
                _capture.DataAvailable += (_, e) => _wave?.Write(e.Buffer, 0, e.BytesRecorded);
                // nothing arrives while nothing plays, and the sound would run ahead of the picture
                _silence = new WasapiOut();
                _silence.Init(new SilenceProvider(_capture.WaveFormat));
                _silence.Play();
                _capture.StartRecording();
            }

            var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true };
            foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-n", "-f", "gdigrab", "-framerate", "30", "-i", "desktop",
                         "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2", "-c:v", "libx264", "-preset", "veryfast", "-pix_fmt", "yuv420p", _picture })
                start.ArgumentList.Add(argument);
            _video = Process.Start(start);
            _time.Restart();
            _tick.Start();
            (_start.IsEnabled, _stop.IsEnabled, _sound.IsEnabled) = (false, true, false);
            Said.Text = "\u25CF Recording";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                                       or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            Quit();
            Said.Text = $"Could not start: {ex.Message}";
        }
    }

    private void Quit()
    {
        if (_video is { HasExited: false } video)
        {
            try
            {
                video.StandardInput.Write('q'); // so that FFmpeg finishes the file
                video.StandardInput.Flush();
                if (!video.WaitForExit(10000))
                    video.Kill();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        _capture?.StopRecording();
        _capture?.Dispose();
        _silence?.Dispose();
        _wave?.Dispose();
        (_video, _capture, _silence, _wave) = (null, null, null, null);
        _tick.Stop();
        (_start.IsEnabled, _stop.IsEnabled, _sound.IsEnabled) = (true, false, true);
    }

    private async Task Stop()
    {
        if (_video is null)
            return;
        _stop.IsEnabled = false;
        var withSound = _capture is not null;
        Quit();
        _start.IsEnabled = false;
        Said.Text = "Saving";
        try
        {
            if (!File.Exists(_picture))
                throw new IOException("FFmpeg made no picture.");
            if (withSound && new FileInfo(_audio).Length > 100)
            {
                var join = new ProcessStartInfo(_ffmpeg) { UseShellExecute = false, CreateNoWindow = true };
                foreach (var argument in new[] { "-hide_banner", "-loglevel", "error", "-n", "-i", _picture, "-i", _audio, "-c:v", "copy", "-c:a", "aac", "-b:a", "192k", "-shortest", _out })
                    join.ArgumentList.Add(argument);
                using var process = Process.Start(join)!;
                await process.WaitForExitAsync();
                if (process.ExitCode != 0)
                    throw new IOException($"The sound could not be added. The picture is in {_picture}");
                File.Delete(_picture);
            }
            else
                File.Move(_picture, _out);
            File.Delete(_audio);
            Said.Text = $"Saved: {_out}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Said.Text = $"Could not save: {ex.Message}";
        }
        _start.IsEnabled = true;
    }
}
