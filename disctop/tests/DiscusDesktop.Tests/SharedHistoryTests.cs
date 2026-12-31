using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

public sealed class SharedHistoryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-history-").FullName;

    public void Dispose()
    {
        for (var tries = 1; ; tries++)
            try
            {
                Directory.Delete(_dir, recursive: true);
                return;
            }
            catch (IOException) when (tries < 50) // the shared file is still being written, or is being scanned
            {
                Thread.Sleep(100);
            }
    }

    private string Root => Directory.CreateDirectory(Path.Combine(_dir, "sync")).FullName;
    private string Folder => Directory.CreateDirectory(Path.Combine(Root, "DiscusEdits", "history")).FullName;

    private PlayHistory Open(out HistoryFiles files)
    {
        var history = new PlayHistory(Path.Combine(_dir, "plays.jsonl"));
        files = new HistoryFiles(Root, Path.Combine(_dir, "device-id.txt"));
        history.Share(files);
        return history;
    }

    private static Track Song(string id, string title, TrackSource source = TrackSource.Server) => new()
    {
        Id = id, Title = title, Artist = "A", Album = "B", Duration = TimeSpan.FromSeconds(200), Source = source,
        PlaybackUri = "http://user:secret@host/x",
    };

    private const string Head = """{"type":"discus-history","version":1,"device":"phone-1","name":"Phone","extra":1}""";

    private static string Line(long at, string title, string extra = "") =>
        $$"""{"startedAt":{{at}},"playedMs":120000,"title":"{{title}}","artist":"a ","album":"b","durationSec":202{{extra}}}""";

    private void Phone(params string[] lines) => File.WriteAllLines(Path.Combine(Folder, "history-phone-1.jsonl"), lines);

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [Fact]
    public void OwnFile_HasTheAgreedShape_AndNothingPrivate()
    {
        var history = Open(out var files);
        var start = history.Add(Song("sg-1", "One"), "http://private.example", DateTimeOffset.UtcNow, TimeSpan.FromSeconds(100));
        history.Add(Song(@"C:\Users\me\two.mp3", "Two", TrackSource.Local), null, DateTimeOffset.UtcNow.AddSeconds(1), TimeSpan.FromSeconds(100));
        history.Update(start, TimeSpan.FromSeconds(180));
        history.Flush();

        var lines = File.ReadAllLines(files.OwnFile);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("""{"type":"discus-history","version":1,"device":""", lines[0]);
        Assert.Contains($"\"startedAt\":{start},\"playedMs\":180000", lines[1]);
        Assert.Contains("\"trackId\":\"sg-1\"", lines[1]);
        Assert.DoesNotContain("trackId", lines[2]);
        var all = string.Join('\n', lines);
        Assert.DoesNotContain("private.example", all);
        Assert.DoesNotContain("secret", all);
        Assert.DoesNotContain("Users", all);
        // the same id on the next start, and its own file is not counted twice
        history = Open(out var again);
        Assert.Equal(files.OwnFile, again.OwnFile);
        Assert.Equal((2, 280.0), (history.Summarize(DateTime.MinValue).Plays, history.Summarize(DateTime.MinValue).Time.TotalSeconds));
    }

    [Fact]
    public void PhonePlays_AreCounted_AsTheFormatSays()
    {
        var history = Open(out _);
        history.Add(Song("sg-1", "One"), "http://s", DateTimeOffset.UtcNow, TimeSpan.FromSeconds(100));
        var now = Now;
        Phone(Head, Line(now, "Old title"), "not json", "{\"startedAt\":5,\"playedMs\":null,\"durationSec\":null,\"title\":\"No length\"}", Line(now, "ONE"), Line(now + 1, "Other"));
        File.WriteAllLines(Path.Combine(Folder, "history-phone-1.sync-conflict-2026.jsonl"), [Head, Line(now + 2, "One")]);
        File.WriteAllLines(Path.Combine(Folder, "history-new.jsonl"),
            ["""{"type":"discus-history","version":2,"device":"new"}""", Line(now + 3, "One")]);
        history.Refresh();

        var all = history.Summarize(DateTime.MinValue);
        Assert.Equal(4, all.Plays); // the repeated start counts once, the last line wins
        Assert.Equal(2, all.Songs[0].Plays); // "One" here and "ONE" there, 2 s apart in length
        Assert.True(history.HeardSince(DateTime.MinValue)(Song("zz", "other ")));

        Phone("garbage");
        history.Refresh();
        Assert.Equal(4, history.Summarize(DateTime.MinValue).Plays); // unreadable header: kept

        Phone(Head, Line(now, "One"));
        history.Refresh();
        Assert.Equal(2, history.Summarize(DateTime.MinValue).Plays); // shortened: the rest are dropped

        File.Delete(Path.Combine(Folder, "history-phone-1.jsonl"));
        history.Refresh();
        Assert.Equal(1, history.Summarize(DateTime.MinValue).Plays);
    }

    [Fact]
    public async Task MostPlayed_FindsAPhoneSong_OnlyWhenItsIdStillNamesIt()
    {
        var history = Open(out _);
        var now = Now;
        Phone(Head, Line(now, "One", ",\"trackId\":\"sg-1\""), Line(now + 1, "Gone", ",\"trackId\":\"sg-2\""));
        history.Refresh();
        var songs = await history.MostPlayedAsync(DateTime.MinValue, "http://s", [],
            id => Task.FromResult<Track?>(Song(id, id == "sg-1" ? "one" : "Renamed")));
        Assert.Equal(["sg-1"], songs.Select(t => t.Id));
    }

    [Fact]
    public void ADifferentSongUnderAReusedId_IsNotTheSame()
    {
        var history = Open(out _);
        history.Add(Song("sg-1", "One"), "http://s", DateTimeOffset.UtcNow, TimeSpan.FromSeconds(100));
        Assert.False(history.HeardSince(DateTime.MinValue)(Song("sg-1", "Something Else")));
    }

    [Fact]
    public void OldHistoryLines_GetAStartTimeOnce()
    {
        var path = Path.Combine(_dir, "plays.jsonl");
        File.WriteAllText(path, """{"At":"2026-12-20T12:00:00+01:00","Server":"http://s","Song":{"Id":"1","Title":"T","Seconds":200,"Local":false}}""" + "\n");
        var first = new PlayHistory(path).Summarize(DateTime.MinValue);
        var saved = File.ReadAllText(path);
        Assert.Equal(100, first.Time.TotalSeconds);
        Assert.Contains("\"StartedAt\":1", saved);
        _ = new PlayHistory(path);
        Assert.Equal(saved, File.ReadAllText(path));
    }

    [Theory] // the phone app picks the folder by the same rule
    [InlineData("sync", "DiscusEdits/history")]
    [InlineData("DiscusEdits", "history")]
    [InlineData("History", "")]
    public void TheFolderPicked_DecidesWhereTheFilesGo(string picked, string below)
    {
        var root = Directory.CreateDirectory(Path.Combine(_dir, picked)).FullName;
        var files = new HistoryFiles(root, Path.Combine(_dir, "device-id.txt"));
        Assert.Equal(Path.GetFullPath(Path.Combine(root, below)).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetDirectoryName(files.OwnFile));
    }

    [Fact] // docs/history-sample.jsonl is what the phone app is compared against
    public void TheSampleInDocs_IsWhatThisAppWrites()
    {
        var device = Path.Combine(_dir, "device-id.txt");
        File.WriteAllText(device, "00000000-0000-4000-8000-000000000001");
        var history = new PlayHistory(Path.Combine(_dir, "plays.jsonl"));
        var files = new HistoryFiles(Root, device);
        history.Share(files);
        var at = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
        history.Add(new Track
        {
            Id = "sample-song-1", Title = "Paper Lanterns", Artist = "The Made Up Band", Album = "Nowhere in Particular",
            Duration = TimeSpan.FromSeconds(214), Mbid = "11111111-2222-4333-8444-555555555555", Source = TrackSource.Server, PlaybackUri = "",
        }, "http://s", at, TimeSpan.FromSeconds(214));
        history.Add(new Track
        {
            Id = @"C:\Music\kite.mp3", Title = "Kite Weather (Ünplugged)", Artist = "Zoë Example", Album = null,
            Duration = TimeSpan.FromSeconds(187.6), Source = TrackSource.Local, PlaybackUri = "",
        }, null, at.AddMinutes(4), TimeSpan.FromMilliseconds(95_250));
        history.Flush();

        var docs = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(docs.FullName, "DiscusDesktop.slnx")))
            docs = docs.Parent!;
        var sample = Path.Combine(docs.FullName, "docs", "history-sample.jsonl");
        if (Environment.GetEnvironmentVariable("DISCUS_WRITE_SAMPLE") == "1")
            File.Copy(files.OwnFile, sample, overwrite: true);
        Assert.Equal(File.ReadAllLines(files.OwnFile), File.ReadAllLines(sample));
    }

    [Fact]
    public void TheSyncedFolderItself_IsNeverCreated()
    {
        var gone = Path.Combine(_dir, "not-there");
        var history = new PlayHistory(Path.Combine(_dir, "plays.jsonl"));
        history.Share(new HistoryFiles(gone, Path.Combine(_dir, "device-id.txt")));
        history.Add(Song("1", "One"), "http://s", DateTime.Now);
        history.Flush();
        Assert.False(Directory.Exists(gone));
    }

    [Fact]
    public void ATracker_KeepsCountingTimeAfterThePlayCounted()
    {
        var tracker = new ScrobbleTracker(Song("1", "One"), DateTimeOffset.UtcNow);
        Assert.True(tracker.AddPlayed(TimeSpan.FromSeconds(100)));
        Assert.False(tracker.AddPlayed(TimeSpan.FromSeconds(50)));
        Assert.Equal(150, tracker.Played.TotalSeconds);
    }

    [Fact]
    public async Task AQueuedPlay_GoesOnlyToTheServerItWasPlayedFrom()
    {
        var sent = new List<string?>();
        var down = true;
        var scrobbler = new Scrobbler(new ScrobbleQueue(Path.Combine(_dir, "q.json")))
        {
            Server = "http://a",
            SendOverride = e => down ? throw new HttpRequestException() : Task.Run(() => sent.Add(e.Server)),
        };
        await scrobbler.SubmitAsync(Song("1", "One"), DateTimeOffset.UtcNow);
        down = false;
        scrobbler.Server = "http://b";
        await scrobbler.FlushAsync();
        Assert.Empty(sent);
        Assert.Equal(1, scrobbler.Pending);
        scrobbler.Server = "http://a";
        await scrobbler.FlushAsync();
        Assert.Equal(["http://a"], sent);
    }

    [Fact] // needs the Navidrome test server (tools\navidrome-test.ps1)
    public async Task Navidrome_CountsOnePlayOnce_AndHandsTheSongOutById()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var client = new SubsonicClient(http, new SubsonicCredentials { ServerUrl = "http://127.0.0.1:45331", Username = "admin", Password = "discus-test" });
        Track song;
        try
        {
            song = (await client.SearchSongsAsync("", 0, 500)).OrderBy(_ => Random.Shared.Next()).First();
        }
        catch (HttpRequestException)
        {
            return; // not running
        }
        Assert.Equal(song.Title, (await client.GetSongAsync(song.Id))!.Title);
        var salt = "abc123";
        var token = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes("discus-test" + salt))).ToLowerInvariant();
        async Task<int> Plays()
        {
            var json = await http.GetStringAsync($"http://127.0.0.1:45331/rest/getSong.view?u=admin&t={token}&s={salt}&v=1.16.1&c=test&f=json&id={song.Id}");
            var s = System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("subsonic-response").GetProperty("song");
            return s.TryGetProperty("playCount", out var n) ? n.GetInt32() : 0;
        }
        var before = await Plays();
        var scrobbler = new Scrobbler(new ScrobbleQueue(Path.Combine(_dir, "nd.json"))) { Client = client };
        await scrobbler.NowPlayingAsync(song);
        await scrobbler.SubmitAsync(song, DateTimeOffset.UtcNow);
        Assert.Equal(before + 1, await Plays());
        Assert.Equal(0, scrobbler.Pending);

        // the server counts it, but the answer never arrives: it must not be sent again
        scrobbler.SendOverride = async e =>
        {
            await client.ScrobbleAsync(e.Id, submission: true, e.UnixMs);
            throw new TaskCanceledException();
        };
        await scrobbler.SubmitAsync(song, DateTimeOffset.UtcNow);
        Assert.Equal(1, scrobbler.Pending);
        scrobbler.SendOverride = null;
        await scrobbler.FlushAsync();
        Assert.Equal(0, scrobbler.Pending);
        Assert.Equal(before + 2, await Plays());
    }
}
