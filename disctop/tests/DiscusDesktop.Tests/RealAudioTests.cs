using DiscusDesktop.App;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DiscusDesktop.Tests;

/// <summary>A test that makes sound on this PC. It runs only when DISCUS_SPEAKER_TESTS is 1.</summary>
public sealed class SpeakerFactAttribute : FactAttribute
{
    public SpeakerFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("DISCUS_SPEAKER_TESTS") != "1")
            Skip = "Plays through the speakers. Set DISCUS_SPEAKER_TESTS=1 to run it.";
    }
}

/// <summary>Plays a generated 440 Hz tone through the real player and records the system mix with WASAPI loopback
/// (what the speakers get), to prove signal really leaves the app. Audible, so it needs DISCUS_SPEAKER_TESTS=1.</summary>
[Collection("RealAudio")]
public class RealAudioTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-tests-" + Guid.NewGuid().ToString("N"));

    public RealAudioTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private string Tone(double hz, int seconds)
    {
        var path = Path.Combine(_dir, $"tone{hz}.wav");
        using var w = new WaveFileWriter(path, new WaveFormat(44100, 16, 1));
        var samples = new short[44100 * seconds];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (short)(Math.Sin(2 * Math.PI * hz * i / 44100) * 0.5 * short.MaxValue);
        w.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    /// <summary>Records the default output for <paramref name="ms"/> and returns (peak, level of the 440 Hz tone).</summary>
    private static async Task<(float Peak, double Tone440)> Capture(int ms)
    {
        using var cap = new WasapiLoopbackCapture();
        var fmt = cap.WaveFormat;
        var mono = new List<float>();
        cap.DataAvailable += (_, e) =>
        {
            var frame = fmt.Channels * 4; // loopback delivers 32-bit float
            for (var i = 0; i + frame <= e.BytesRecorded; i += frame)
                mono.Add(BitConverter.ToSingle(e.Buffer, i));
        };
        cap.StartRecording();
        await Task.Delay(ms);
        cap.StopRecording();
        await Task.Delay(100);
        var data = mono.ToArray();
        if (data.Length == 0)
            return (0, 0);
        // Goertzel at 440 Hz
        var w = 2 * Math.PI * 440 / fmt.SampleRate;
        double s1 = 0, s2 = 0, coeff = 2 * Math.Cos(w);
        foreach (var x in data)
        {
            var s = x + coeff * s1 - s2;
            s2 = s1;
            s1 = s;
        }
        var power = s1 * s1 + s2 * s2 - coeff * s1 * s2;
        return (data.Max(Math.Abs), Math.Sqrt(power) * 2 / data.Length);
    }

    /// <summary>The system mix can carry other sounds and the device may start late: look up to three times before judging.</summary>
    private static async Task<(float Peak, double Tone440)> CaptureUntil(Func<double, bool> good, int ms)
    {
        var last = (Peak: 0f, Tone440: 0d);
        for (var i = 0; i < 3; i++)
        {
            last = await Capture(ms);
            if (good(last.Tone440))
                break;
        }
        return last;
    }

    [SpeakerFact]
    public async Task RealPlayer_PutsTheToneOnTheOutputDevice_AndStopsWhenStopped()
    {
        try
        {
            using var probe = new MMDeviceEnumerator();
            if (!probe.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                return;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return;
        }

        using var player = new NAudioPlayer { Volume = 1f };
        try
        {
            await player.PlayAsync(Tone(440, 8));
        }
        catch (NAudio.MmException)
        {
            return;
        }

        await Task.Delay(300);
        var playing = await CaptureUntil(x => x > 0.1, 1500);
        Assert.True(playing.Tone440 > 0.1, $"expected a 440 Hz tone of about 0.5 in the output mix, got {playing.Tone440:0.000} (peak {playing.Peak:0.000})");

        player.SetEqualizer(true, new double[10]); // flat: no change
        player.SetCurrentGain(0.25f); // live ReplayGain: about a quarter of the level
        await Task.Delay(300);
        var quiet = await CaptureUntil(x => x / playing.Tone440 is > 0.15 and < 0.4, 1000);
        Assert.InRange(quiet.Tone440 / playing.Tone440, 0.15, 0.4);

        player.Stop();
        await Task.Delay(400);
        var stopped = await CaptureUntil(x => x < 0.02, 800);
        Assert.True(stopped.Tone440 < 0.02, $"tone still present after Stop: {stopped.Tone440:0.000}");
    }
}
