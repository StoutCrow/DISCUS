using System.Text.Json;
using DiscusDesktop.App;
using DiscusDesktop.Core;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DiscusDesktop.Tests;

/// <summary>Embedded synced lyrics (a generated tagged file), the equaliser at sample level, and the mock server's reply envelope.</summary>
public class EmbeddedAudioTests : IDisposable
{
    private static readonly HttpClient Http = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discus-tests-" + Guid.NewGuid().ToString("N"));

    public EmbeddedAudioTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private string MakeWav(string name)
    {
        var path = Path.Combine(_dir, name);
        using (var w = new WaveFileWriter(path, new WaveFormat(44100, 16, 1)))
            w.Write(new byte[44100 * 2], 0, 44100 * 2);
        return path;
    }

    [Fact]
    public void LocalLyrics_ReadsEmbeddedSyltFrame_InMilliseconds()
    {
        var path = MakeWav("sylt.wav");
        using (var f = TagLib.File.Create(path))
        {
            var id3 = (TagLib.Id3v2.Tag)f.GetTag(TagLib.TagTypes.Id3v2, true);
            var frame = new TagLib.Id3v2.SynchronisedLyricsFrame("lyrics", "eng", TagLib.Id3v2.SynchedTextType.Lyrics, TagLib.StringType.UTF8)
            {
                Format = TagLib.Id3v2.TimestampFormat.AbsoluteMilliseconds,
                Text = [new TagLib.Id3v2.SynchedText(5000, "Second line"), new TagLib.Id3v2.SynchedText(1500, "First line")],
            };
            id3.AddFrame(frame);
            f.Save();
        }
        var lyrics = LocalLyrics.Read(path);
        Assert.NotNull(lyrics);
        Assert.True(lyrics.Synced);
        Assert.Equal("First line|Second line", string.Join("|", lyrics.Lines.Select(l => l.Text)));
        Assert.Equal(TimeSpan.FromMilliseconds(1500), lyrics.Lines[0].Time);
        Assert.Equal(0, LyricLookup.IndexAt(lyrics.Lines, TimeSpan.FromSeconds(2)));
        Assert.Equal(1, LyricLookup.IndexAt(lyrics.Lines, TimeSpan.FromSeconds(6)));
    }

    [Fact]
    public void LocalLyrics_ReadsEmbeddedPlainLyrics_AndPrefersSiblingLrc()
    {
        var path = MakeWav("plain.wav");
        using (var f = TagLib.File.Create(path))
        {
            f.GetTag(TagLib.TagTypes.Id3v2, true);
            f.Tag.Lyrics = "[00:01.00]Tagged LRC line";
            f.Save();
        }
        Assert.Equal("Tagged LRC line", LocalLyrics.Read(path)!.Lines[0].Text);
        File.WriteAllText(Path.ChangeExtension(path, ".lrc"), "[00:02.00]Sibling line");
        Assert.Equal("Sibling line", LocalLyrics.Read(path)!.Lines[0].Text);
    }

    private static double Rms(float[] s) => Math.Sqrt(s.Select(x => (double)x * x).Average());

    private static float[] Render(bool enabled, double[]? gains, double hz)
    {
        var tone = new SignalGeneratorSampleProvider(hz);
        var eq = new Equalizer(tone);
        eq.Set(enabled, gains);
        var buf = new float[44100 * 2];
        eq.Read(buf, 0, buf.Length); // let the filters settle
        eq.Read(buf, 0, buf.Length);
        return buf;
    }

    private sealed class SignalGeneratorSampleProvider(double hz) : ISampleProvider
    {
        private readonly SignalGenerator _g = new(44100, 2) { Frequency = hz, Gain = 0.1, Type = SignalGeneratorType.Sin };
        public WaveFormat WaveFormat => _g.WaveFormat;
        public int Read(float[] buffer, int offset, int count) => _g.Read(buffer, offset, count);
    }

    [Fact]
    public void Equalizer_ChangesTheSignal_AtTheChosenBandOnly()
    {
        var flat = Rms(Render(false, null, 1000));
        var boost = new double[10];
        boost[5] = 12; // the 1 kHz band
        var atBand = Rms(Render(true, boost, 1000));
        var farAway = Rms(Render(true, boost, 100));
        var off = Rms(Render(false, boost, 1000));

        Assert.InRange(atBand / flat, 3.4, 4.5); // +12 dB is about x4
        Assert.InRange(farAway / Rms(Render(false, null, 100)), 0.95, 1.1);
        Assert.Equal(flat, off, 6); // switched off: untouched
        var cut = new double[10];
        cut[5] = -12;
        Assert.InRange(Rms(Render(true, cut, 1000)) / flat, 0.2, 0.3);
    }

    [Fact]
    public void Equalizer_SettingItAgainWhilePlaying_DoesNotClick()
    {
        static float[] Play(bool again)
        {
            var eq = new Equalizer(new SignalGeneratorSampleProvider(100));
            var gains = new double[10];
            gains[1] = 12;
            eq.Set(true, gains);
            var buf = new float[44100];
            eq.Read(buf, 0, buf.Length);
            if (again)
                eq.Set(true, gains); // any other setting that changes does this too
            eq.Read(buf, 0, buf.Length);
            return buf;
        }
        Assert.Equal(Play(false), Play(true));
    }

    [Fact]
    public void PresetBass_BoostsLowTone_MoreThanHighTone()
    {
        var bass = EqPresets.All["Bass boost"].ToArray();
        var low = Rms(Render(true, bass, 62)) / Rms(Render(false, null, 62));
        var high = Rms(Render(true, bass, 8000)) / Rms(Render(false, null, 8000));
        Assert.True(low > 1.5, $"low x{low:0.00}");
        Assert.InRange(high, 0.9, 1.15);
    }

    [Fact]
    public async Task MockServer_EveryJsonReply_CarriesTheOpenSubsonicEnvelope()
    {
        string[] calls =
        [
            "ping", "getArtists", "getArtist?id=ar-1", "getAlbum?id=al-1", "getAlbum?id=nope", "getAlbumList2?type=newest&size=5",
            "getRandomSongs?size=2", "search3?query=song", "getSongsByGenre?genre=Rock", "getStarred2", "getGenres",
            "getLyricsBySongId?id=sg-1", "getLyricsBySongId?id=sg-3", "getLyrics?artist=a&title=b", "getPlaylists", "getPlaylist?id=pl-1",
            "getPlaylist?id=missing", "createPlaylist?name=Envelope+test", "updatePlaylist?playlistId=missing", "deletePlaylist?id=missing",
            "scrobble?id=sg-1&submission=false", "getSimilarSongs2?id=sg-1", "setRating?id=sg-1&rating=0", "getOpenSubsonicExtensions", "getTopSongs?artist=Test+Artist",
            "getAlbumList2?type=newest&u=bulk", "getAlbumList2?type=newest&u=baduser", "ping?u=baduser",
        ];
        foreach (var call in calls)
        {
            var name = call.Split('?')[0];
            var url = $"http://localhost:5216/rest/{name}.view{(call.Contains('?') ? call[call.IndexOf('?')..] + "&" : "?")}f=json";
            if (!call.Contains("u="))
                url += "&u=test";
            var resp = await Http.GetAsync(url);
            Assert.True(resp.IsSuccessStatusCode, $"{call}: HTTP {(int)resp.StatusCode}");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var r = doc.RootElement.GetProperty("subsonic-response");
            foreach (var field in new[] { "status", "version", "type", "serverVersion", "openSubsonic" })
                Assert.True(r.TryGetProperty(field, out _), $"{call} has no \"{field}\"");
            Assert.Contains(r.GetProperty("status").GetString(), new[] { "ok", "failed" });
            Assert.True(r.GetProperty("openSubsonic").GetBoolean());
            if (call.StartsWith("createPlaylist") && r.TryGetProperty("playlist", out var made)) // leave the mock as it was
                await Http.GetStringAsync($"http://localhost:5216/rest/deletePlaylist.view?u=test&f=json&id={made.GetProperty("id").GetString()}");
            if (r.GetProperty("status").GetString() == "failed")
                Assert.True(r.TryGetProperty("error", out var err) && err.TryGetProperty("code", out _), $"{call}: failed without error.code");
        }
    }
}
