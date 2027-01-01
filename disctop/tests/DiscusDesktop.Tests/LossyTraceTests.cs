using DiscusDesktop.App;
using DiscusDesktop.Core.Metadata;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DiscusDesktop.Tests;

public sealed class LossyTraceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("lossy").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Noise(float smoothing = 0)
    {
        var wav = Path.Combine(_dir, $"noise{smoothing}.wav");
        var random = new Random(1);
        using var writer = new WaveFileWriter(wav, new WaveFormat(44100, 16, 2));
        float last = 0;
        for (var i = 0; i < 44100 * 8; i++)
        {
            last = smoothing * last + (1 - smoothing) * (random.NextSingle() - 0.5f) * 0.5f;
            writer.WriteSample(last);
            writer.WriteSample(last * 0.9f);
        }
        return wav;
    }

    private static int? Cutoff(string path)
    {
        using var reader = new MediaFoundationReader(path);
        var samples = reader.ToSampleProvider();
        return LossyTrace.Cutoff(b => { var two = new float[b.Length * 2]; var n = samples.Read(two, 0, two.Length) / 2; for (var i = 0; i < n; i++) b[i] = two[i * 2]; return n; }, samples.WaveFormat.SampleRate);
    }

    [Fact]
    public void A_flac_made_from_an_mp3_is_found()
    {
        MediaFoundationApi.Startup();
        var mp3 = Path.Combine(_dir, "song.mp3");
        using (var reader = new MediaFoundationReader(Noise()))
            MediaFoundationEncoder.EncodeToMp3(reader, mp3, 128_000);
        var flac = Path.Combine(_dir, "song.flac");
        FlacCut.Write(mp3, flac, TimeSpan.Zero, TimeSpan.FromSeconds(7));

        Assert.InRange(Cutoff(flac) ?? 0, 13_000, 19_800);
    }

    [Fact]
    public void Full_and_gently_rolled_off_sound_are_not()
    {
        Assert.Null(Cutoff(Noise()));
        Assert.Null(Cutoff(Noise(0.8f)));
    }

    [Fact]
    public void A_file_is_measured_once()
    {
        var file = Path.Combine(_dir, "a.flac");
        File.WriteAllText(file, "x");
        var store = Path.Combine(_dir, "lossy.json");
        var asked = 0;
        int? Measure(string _) { asked++; return 16_000; }

        LossyTrace.Check(store, [file], Measure);
        var found = LossyTrace.Check(store, [file], Measure);

        Assert.Equal((file, 16_000), Assert.Single(found));
        Assert.Equal(1, asked);
    }
}