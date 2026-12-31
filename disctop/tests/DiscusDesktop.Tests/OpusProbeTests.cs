using DiscusDesktop.Core.Local;

namespace DiscusDesktop.Tests;

/// <summary>Ogg Opus files (what YouTube audio is saved as without re-encoding) must show up in the local library with their tags and length.
/// Media Foundation on Windows cannot open .opus (0xC00D36C4), so playback needs its own decoder; see Open work.</summary>
public class OpusScannerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-opus-" + Guid.NewGuid().ToString("N"));

    public OpusScannerTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Scan_ListsOpus_WithTagsAndDuration()
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "tone.opus"), Path.Combine(_dir, "tone.opus"));
        var tracks = new LocalLibraryScanner().Scan(_dir);
        var t = Assert.Single(tracks);
        Assert.Equal("Opus Tone", t.Title);
        Assert.Equal("Test Artist", t.Artist);
        Assert.Equal("Fixtures", t.Album);
        Assert.InRange(t.Duration.TotalSeconds, 3.8, 4.2);
        Assert.EndsWith("tone.opus", t.PlaybackUri);
    }
}
