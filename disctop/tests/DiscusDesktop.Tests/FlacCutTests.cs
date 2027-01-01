using DiscusDesktop.App;
using NAudio.Wave;

namespace DiscusDesktop.Tests;

public sealed class FlacCutTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("flac").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    public void Cuts_a_stretch_of_a_float_recording_to_flac(int rate)
    {
        var wav = Path.Combine(_dir, "side.wav");
        using (var writer = new WaveFileWriter(wav, WaveFormat.CreateIeeeFloatWaveFormat(rate, 2)))
            for (var i = 0; i < rate * 3 * 2; i++)
                writer.WriteSample(0.25f * MathF.Sin(i / 20f));
        var flac = Path.Combine(_dir, "song.flac");

        FlacCut.Write(wav, flac, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2.5), part =>
        {
            using var file = TagLib.File.Create(part);
            file.Tag.Title = "A song";
            file.Save();
        });

        using (var tagged = TagLib.File.Create(flac))
        {
            Assert.Equal("A song", tagged.Tag.Title);
            Assert.Equal(1.5, tagged.Properties.Duration.TotalSeconds, 1);
        }

        using var read = new MediaFoundationReader(flac);
        var buffer = new byte[read.WaveFormat.AverageBytesPerSecond];
        long bytes = 0;
        for (int n; (n = read.Read(buffer, 0, buffer.Length)) > 0;)
            bytes += n;
        Assert.Equal(1.5, (double)bytes / read.WaveFormat.AverageBytesPerSecond, 1);
    }
}