using DiscusDesktop.App;
using NAudio.Wave;

namespace DiscusDesktop.Tests;

public class TempoStretchTests
{
    private sealed class Tone : ISampleProvider
    {
        public long Frames;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

        public int Read(float[] buffer, int offset, int count)
        {
            for (var i = 0; i < count; i += 2, Frames++)
                buffer[offset + i] = buffer[offset + i + 1] = (float)Math.Sin(2 * Math.PI * 440 * Frames / 44100);
            return count;
        }
    }

    [Fact]
    public void PlaysIntoTheOutputsByteBuffer()
    {
        var wave = new NAudio.Wave.SampleProviders.SampleToWaveProvider(new TempoStretch(new Tone()) { Speed = 1.5f });
        var bytes = new byte[52920];

        Assert.Equal(bytes.Length, wave.Read(bytes, 0, bytes.Length));
        Assert.Contains(bytes, b => b != 0);
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(1.25f)]
    [InlineData(2f)]
    public void ChangesHowFastTheSongIsRead_NotItsPitch(float speed)
    {
        var tone = new Tone();
        var stretch = new TempoStretch(tone) { Speed = speed };
        var second = new float[44100 * 2];
        stretch.Read(new float[4410 * 2], 0, 4410 * 2); // past the fade-in
        var from = tone.Frames;

        for (var at = 0; at < second.Length; at += 882)
            Assert.Equal(882, stretch.Read(second, at, 882));

        Assert.InRange((tone.Frames - from) / 44100.0, speed * 0.95, speed * 1.05);
        var rises = Enumerable.Range(1, 44099).Count(i => second[(i - 1) * 2] < 0 && second[i * 2] >= 0);
        Assert.InRange(rises, 434, 446);
        Assert.InRange(second.Max(), 0.9f, 1.05f);
    }
}
