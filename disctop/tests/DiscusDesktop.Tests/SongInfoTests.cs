using System.Net;
using System.Text;
using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public sealed class SongInfoTests : IDisposable
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhWpMIQAAAABJRU5ErkJggg==");
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-songinfo").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Wav()
    {
        var path = Path.Combine(_dir, "tone.wav");
        using var w = new BinaryWriter(File.Create(path));
        const int bytes = 16000;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(8000); w.Write(16000); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(bytes); w.Write(new byte[bytes]);
        return path;
    }

    private static readonly SongChanges Everything = new(
        "[00:01.00]hello", "2005-05-23",
        [new("composer", "A"), new("producer", "B"), new("producer", "C"), new("performer", "D", "guitar")], Png);

    private void RoundTrip(string song)
    {
        var before = File.ReadAllBytes(song);
        var lrc = Path.ChangeExtension(song, ".lrc");
        var oldLyrics = File.Exists(lrc) ? File.ReadAllText(lrc) : null;

        var record = SongInfoWriter.Save(song, Everything, Path.Combine(_dir, "backups"));

        var tags = SongInfoWriter.Read(song);
        Assert.Equal("2005-05-23", tags.FirstReleased);
        Assert.Equal(["A"], tags.Credits.Where(c => c.Role == "composer").Select(c => c.Name));
        Assert.Equal(["B", "C"], tags.Credits.Where(c => c.Role == "producer").Select(c => c.Name));
        Assert.Equal(["D (guitar)"], tags.Credits.Where(c => c.Role == "performer").Select(c => c.Name));
        Assert.Equal(Png, LocalCover.Read(song));
        Assert.Equal("[00:01.00]hello", File.ReadAllText(lrc));

        SongInfoWriter.Undo(record);
        Assert.Equal(before, File.ReadAllBytes(song));
        Assert.Equal(oldLyrics, File.Exists(lrc) ? File.ReadAllText(lrc) : null);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(song)!, "*.discus-tmp"));
    }

    [Fact]
    public void WavSaveAndUndo() => RoundTrip(Wav());

    [Fact]
    public void Mp3DateFramesKeepTheirBytes()
    {
        // an ID3 2.3 tag holding a full date in TYER, as some stores write it, then one silent MPEG frame
        static byte[] Frame(string id, string value) =>
            [.. Encoding.ASCII.GetBytes(id), 0, 0, 0, (byte)(value.Length + 1), 0, 0, 0, .. Encoding.ASCII.GetBytes(value)];
        byte[] frames = [.. Frame("TIT2", "Song"), .. Frame("TYER", "2019-05-01")];
        var audio = new byte[417 * 4];
        for (var i = 0; i < audio.Length; i += 417)
            (audio[i], audio[i + 1], audio[i + 2]) = (0xFF, 0xFB, 0x90);
        var song = Path.Combine(_dir, "tone.mp3");
        File.WriteAllBytes(song, [(byte)'I', (byte)'D', (byte)'3', 3, 0, 0, 0, 0, 0, (byte)frames.Length, .. frames, .. audio]);

        SongInfoWriter.Save(song, new SongChanges(FirstReleased: "2001-02-03"), Path.Combine(_dir, "backups"));

        var text = Encoding.Latin1.GetString(File.ReadAllBytes(song));
        Assert.Contains("TYER\0\0\0\u000b\0\0\02019-05-01", text);
        Assert.DoesNotContain("TDAT", text);
        Assert.Equal("2001-02-03", SongInfoWriter.Read(song).FirstReleased);
    }

    [Fact]
    public void OpusSaveAndUndo()
    {
        var song = Path.Combine(_dir, "tone.opus");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "tone.opus"), song);
        RoundTrip(song);
    }

    /// <summary>Point DISCUS_SONGINFO_COPIES at a folder of copied songs (never the library itself) to check real files.</summary>
    [Fact]
    public void RealCopiesSaveAndUndo()
    {
        if (Environment.GetEnvironmentVariable("DISCUS_SONGINFO_COPIES") is not { Length: > 0 } folder)
            return;
        foreach (var song in Directory.GetFiles(folder).Where(f => !f.EndsWith(".lrc", StringComparison.OrdinalIgnoreCase)))
        {
            RoundTrip(song);
            // leave a tagged copy behind for a check with another tool
            SongInfoWriter.Save(song, Everything, Path.Combine(_dir, "backups"));
        }
    }

    [Fact]
    public void LyricsOnlyLeavesTheAudioFileAlone()
    {
        var song = Wav();
        var time = File.GetLastWriteTimeUtc(song);
        var record = SongInfoWriter.Save(song, new SongChanges(Lyrics: "la"), Path.Combine(_dir, "backups"));
        Assert.Null(record.AudioBackup);
        Assert.Equal(time, File.GetLastWriteTimeUtc(song));
    }

    [Fact]
    public void ServerTrackFindsItsFileOnThisPc()
    {
        var service = new DiscusDesktop.Core.LibraryService();
        var local = new DiscusDesktop.Core.Track { Id = "f", Title = "Song", Artist = "Band", Album = "LP", PlaybackUri = "f", Source = DiscusDesktop.Core.TrackSource.Local };
        var server = new DiscusDesktop.Core.Track { Id = "1", Title = "song!", Artist = "BAND", Album = "LP", PlaybackUri = "u", Source = DiscusDesktop.Core.TrackSource.Server };
        Assert.Null(service.LocalCopy(server));
        service.SetLocal([local]);
        Assert.Same(local, service.LocalCopy(server));
    }

    [Fact]
    public void CorrectedNamesSaveAndUndo()
    {
        var song = Wav();
        var before = File.ReadAllBytes(song);
        var record = SongInfoWriter.Save(song, new SongChanges(Title: "New title", Artist: "A; B", Album: "LP"), Path.Combine(_dir, "backups"));
        var track = LocalLibraryScanner.ReadTrack(song)!;
        Assert.Equal(("New title", "A; B", "LP"), (track.Title, track.Artist, track.Album));
        SongInfoWriter.Undo(record);
        Assert.Equal(before, File.ReadAllBytes(song));
    }

    [Fact]
    public void AlbumSaveIsAllOrNothing()
    {
        var song = Wav();
        var before = File.ReadAllBytes(song);
        var missing = Path.Combine(_dir, "gone.wav");
        var changes = new SongChanges(Album: "LP");
        var error = Assert.Throws<IOException>(() => SongInfoWriter.SaveAll([(song, changes), (missing, changes)], Path.Combine(_dir, "backups")));
        Assert.StartsWith("gone.wav", error.Message);
        Assert.Equal(before, File.ReadAllBytes(song));
    }

    [Fact]
    public void MissingLyricsAreAddedOnceAndRemovedByUndo()
    {
        var path = Wav();
        var song = new DiscusDesktop.Core.Track
        {
            Id = path, Title = "T", Artist = "A", Duration = TimeSpan.FromSeconds(1), PlaybackUri = path, Source = DiscusDesktop.Core.TrackSource.Local,
        };
        Assert.Single(LibraryInfo.MissingLyrics([song]));
        var added = LibraryInfo.AddLyrics(song, "[00:00.00]x")!.Value;
        Assert.Empty(LibraryInfo.MissingLyrics([song]));
        Assert.Null(LibraryInfo.AddLyrics(song, "other"));
        File.WriteAllText(added.Path, "edited by hand");
        LibraryInfo.RemoveLyrics([added]);
        Assert.True(File.Exists(added.Path));
        File.WriteAllText(added.Path, added.Text);
        LibraryInfo.RemoveLyrics([added]);
        Assert.False(File.Exists(added.Path));
    }

    private sealed class Stub(Func<string, string?> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(reply(request.RequestUri!.ToString()) is { } json
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static SongInfoClient Client(Func<string, string?> reply) => new(new HttpClient(new Stub(reply))) { MusicBrainzGap = TimeSpan.Zero };

    private sealed class BusyStub(int busyAnswers) : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(++Calls <= busyAnswers
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"recordings":[]}""") });
    }

    [Fact]
    public async Task BusyAnswersAreRetried()
    {
        var stub = new BusyStub(2);
        var tries = new List<int>();
        var client = new SongInfoClient(new HttpClient(stub)) { MusicBrainzGap = TimeSpan.Zero, Busy = (n, _) => tries.Add(n) };
        Assert.Empty(await client.MatchesAsync("Song", "Band", TimeSpan.Zero));
        Assert.Equal([2, 3], tries);
    }

    [Fact]
    public async Task StayingBusyGivesUpWithItsOwnError()
    {
        var stub = new BusyStub(99);
        var client = new SongInfoClient(new HttpClient(stub)) { MusicBrainzGap = TimeSpan.Zero };
        var ex = await Assert.ThrowsAsync<MusicBrainzBusyException>(() => client.MatchesAsync("Song", "Band", TimeSpan.Zero));
        Assert.Equal(8, stub.Calls);
        Assert.Equal("MusicBrainz's servers are overloaded right now.", SongInfoClient.Explain(ex));
    }

    [Fact]
    public async Task LyricsSkipsAnotherLength()
    {
        var client = Client(url => url.Contains("/api/search")
            ? """[{"duration":300,"syncedLyrics":"[00:01.00]long edit"},{"duration":181,"plainLyrics":"right one"}]"""
            : null);
        var found = await client.LyricsAsync("Song (Official Video)", "Band", null, TimeSpan.FromSeconds(180));
        Assert.Equal("right one", found!.Text);
        Assert.False(found.Synced);
    }

    [Fact]
    public async Task DetailsReadsDateCreditsAndCovers()
    {
        var client = Client(url =>
            url.Contains("coverartarchive")
                ? """{"images":[{"front":true,"image":"http://x/full.jpg","thumbnails":{"250":"http://x/250.jpg","1200":"http://x/1200.jpg"}}]}"""
                : """
                  {"first-release-date":"2005-05-23",
                   "releases":[{"date":"2005-05-23","release-group":{"id":"g1","title":"Album","first-release-date":"2005-05-23"}},
                               {"date":"2006","release-group":{"id":"g1","title":"Album"}}],
                   "relations":[{"type":"producer","artist":{"name":"P"},"attributes":[]},
                                {"type":"instrument","artist":{"name":"G"},"attributes":["guitar"]},
                                {"type":"performance","work":{"relations":[{"type":"composer","artist":{"name":"W"}}]}}]}
                  """);
        var details = await client.DetailsAsync("id");
        Assert.Equal("2005-05-23", details.FirstReleased);
        Assert.Equal([new Credit("producer", "P"), new Credit("performer", "G", "guitar"), new Credit("composer", "W")], details.Credits);
        var cover = Assert.Single(details.Covers);
        Assert.Equal(("Album, 2005", "https://x/1200.jpg"), (cover.Caption, cover.ImageUrl));
    }
}
