using System.IO;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DiscusDesktop.App;

/// <summary>One stretch of a recording as 24 bit FLAC, with the encoder Windows has.</summary>
internal static class FlacCut
{
    private static readonly Guid Flac = new("0000F1AC-0000-0010-8000-00AA00389B71");

    /// <summary>A file that appears at <paramref name="path"/> is whole and tagged. Never overwrites.</summary>
    public static void Write(string source, string path, TimeSpan from, TimeSpan to, Action<string>? finish = null)
    {
        MediaFoundationApi.Startup();
        using var reader = new MediaFoundationReader(source);
        var pcm = new SampleToWaveProvider24(new OffsetSampleProvider(reader.ToSampleProvider()) { SkipOver = from, Take = to - from });
        var type = MediaFoundationEncoder.GetOutputMediaTypes(Flac).FirstOrDefault(m => m.SampleRate == pcm.WaveFormat.SampleRate
            && m.ChannelCount == pcm.WaveFormat.Channels && m.BitsPerSample == pcm.WaveFormat.BitsPerSample)
            ?? throw new NotSupportedException("Windows on this PC cannot write FLAC from this input");
        // made and tagged outside the music folder, so the library never sees half a song
        var part = Path.Combine(Path.GetTempPath(), $"disc-{Guid.NewGuid():N}.flac");
        try
        {
            using (var encoder = new MediaFoundationEncoder(type))
                encoder.Encode(part, pcm);
            finish?.Invoke(part);
            File.Move(part, path);
        }
        finally
        {
            File.Delete(part); // nothing to delete when it was moved
        }
    }
}