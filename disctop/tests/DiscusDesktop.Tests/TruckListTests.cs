using System.Text.Json;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;
using Xunit;

namespace DiscusDesktop.Tests;

public sealed class TruckListTests : IDisposable
{
    private const string Phone = "22222222-2222-2222-2222-222222222222", OtherPc = "11111111-1111-1111-1111-111111111111";
    private readonly string _dir = Directory.CreateTempSubdirectory("truck-").FullName;
    private readonly string _shared;

    public TruckListTests() => _shared = Directory.CreateDirectory(Path.Combine(_dir, "synced")).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Folder => Directory.CreateDirectory(Path.Combine(_shared, "DiscusEdits", "truck")).FullName;

    private TruckList Pc(string name = "pc") => new(Path.Combine(_dir, name), _shared);

    private string PicksOf(string name) => Path.Combine(Folder, $"picks-{File.ReadAllText(Path.Combine(_dir, name, "device-id.txt")).Trim()}.jsonl");

    private static string Doc(string name)
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "docs", name)))
            dir = Path.GetDirectoryName(dir) ?? throw new FileNotFoundException(name);
        return File.ReadAllText(Path.Combine(dir, "docs", name)).ReplaceLineEndings("\n");
    }

    private void Report(string state, params object[] items) => Report(state, DateTimeOffset.UtcNow, items);

    private void Report(string state, DateTimeOffset at, params object[] items) => File.WriteAllText(Path.Combine(Folder, $"status-{Phone}.json"), JsonSerializer.Serialize(new
    {
        type = "discus-truck-status", version = 1, device = Phone, name = "Pixel", checkedAt = at.ToUnixTimeMilliseconds(), state, totalBytes = 5_000_000, freeBytes = 2_000_000_000, items,
    }));

    [Fact]
    public void TheSamplesAreWhatDisctopWritesAndReads()
    {
        var picks = Doc("truck-picks-sample.jsonl");
        File.WriteAllText(Path.Combine(Folder, $"picks-{OtherPc}.jsonl"), picks);
        File.WriteAllText(Path.Combine(Folder, $"status-{Phone}.json"), Doc("truck-status-sample.json"));
        var truck = Pc();
        Assert.Equal(["Mock Mix", "First Light", "Road + rain"], truck.All().Select(p => p.Name));
        var now = DateTimeOffset.FromUnixTimeMilliseconds(1798100000000).AddMinutes(5);
        var phone = Assert.Single(truck.Phones(now));
        Assert.Equal("Checked in 5 minutes ago", TruckSays.Seen(phone, now));
        Assert.StartsWith("The phone is full. The rest needs about 380 MB more.", TruckSays.State(phone));
        Assert.Equal("412 MB for the truck list, 1.1 GB free", TruckSays.Space(phone));
        Assert.Equal(
        [
            "Ready: 22 songs, 2 left out on the phone, 260 MB", "9 of 12 songs ready, 110 MB. 1 failed and will be tried again", "The phone has not seen this yet. Open Discus on the phone",
        ], truck.All().Select(p => TruckSays.Pick(p, phone)));
        Assert.Equal(("Second Wind", true), Assert.Single(truck.Remains(now)) is var r ? (r.Pick.Name, r.Leaving) : default);

        // the same lines written by Disctop itself
        Directory.CreateDirectory(Path.Combine(_dir, "sample"));
        File.WriteAllText(Path.Combine(_dir, "sample", "device-id.txt"), OtherPc);
        File.WriteAllText(Path.Combine(_dir, "sample", "truck.jsonl"), picks);
        File.Delete(Path.Combine(Folder, $"picks-{OtherPc}.jsonl"));
        Pc("sample");
        Assert.Equal(picks, File.ReadAllText(Path.Combine(Folder, $"picks-{OtherPc}.jsonl")));
        Assert.Empty(Directory.GetFiles(Folder, "*.tmp"));
    }

    [Fact]
    public void TwoPcsShareOneList_AndTakingOffBeatsAnOlderPickAndAFastClock()
    {
        var pc = Pc();
        pc.Add("playlist", "pl-1", "Mix");
        File.WriteAllText(Path.Combine(Folder, $"picks-{OtherPc}.jsonl"), $$"""
            {"type":"discus-truck","version":1,"device":"{{OtherPc}}","name":"PC","count":1}
            {"kind":"album","id":"al-1","name":"One","addedAt":1,"changedAt":99999999999999}
            """);
        pc.Read();
        Assert.Equal(["One", "Mix"], pc.All().Select(p => p.Name));
        pc.Remove(pc.All()[0]);
        Assert.False(pc.Has("album", "al-1"));
        Assert.Contains("\"removed\":true", File.ReadAllText(PicksOf("pc")));
        var other = Pc("other");
        Assert.Equal("Mix", Assert.Single(other.All()).Name);
        other.Remove(other.All()[0]);
        pc.Read();
        Assert.Empty(pc.All());
        pc.Add("playlist", "pl-1", "Mix");
        Assert.True(Pc("other").Has("playlist", "pl-1"));
    }

    [Fact]
    public void ACutOffOrStrangeFileChangesNothing()
    {
        Pc("other").Add("playlist", "pl-1", "Mix");
        var pc = Pc();
        var file = PicksOf("other");
        var whole = File.ReadAllText(file);
        File.WriteAllText(file, whole[..whole.IndexOf('\n')]);
        pc.Read();
        Assert.Single(pc.All());
        File.WriteAllText(file, whole[..^9]); // in the middle of the last line
        pc.Read();
        Assert.Single(pc.All());
        File.WriteAllText(file, whole.Replace("\"version\":1", "\"version\":2"));
        pc.Read();
        Assert.Single(pc.All());
        File.WriteAllText(Path.Combine(Folder, "picks-x.sync-conflict-1.jsonl"), whole.Replace("pl-1", "pl-7"));
        pc.Read();
        Assert.Single(pc.All());

        Report("idle", new { kind = "playlist", id = "pl-1", songs = -4, ready = 9, bytes = -1, changedAt = long.MaxValue }, new { kind = "film", id = "x" });
        pc.Read();
        var item = Assert.Single(Assert.Single(pc.Phones(DateTimeOffset.UtcNow)).Items);
        Assert.Equal((0, 0, 0L), (item.Songs, item.Ready, item.Bytes));
        File.WriteAllText(Path.Combine(Folder, $"status-{Phone}.json"), "{ half");
        pc.Read();
        Assert.Single(pc.Phones(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void ADamagedOwnFileIsKeptBeside_AndNothingIsPublishedWithoutAPick()
    {
        Pc();
        Assert.Empty(Directory.GetFiles(Folder));
        var own = Path.Combine(_dir, "pc", "truck.jsonl");
        File.WriteAllText(own, "{\"type\":\"discus-truck\",\"version\":1}\n{\"kind\":\"album\",\"id\":\"al-1\",\"name\":\"One\",\"addedAt\":1,\"changedAt\":1}\n{ half");
        Assert.Single(Pc().All());
        Assert.True(File.Exists(own + ".bad"));
        using (File.Open(own, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            File.Delete(PicksOf("pc"));
            var locked = Pc();
            Assert.Throws<IOException>(() => locked.Add("album", "al-2", "Two"));
            Assert.False(File.Exists(PicksOf("pc")));
        }
    }

    [Fact]
    public void WhatThePhoneSaysIsShownAsItIs()
    {
        var pc = Pc();
        pc.Add("playlist", "pl-1", "Mix");
        var pick = pc.All()[0];
        var now = DateTimeOffset.UtcNow;
        Assert.Equal("Waiting for your phone", TruckSays.Pick(pick, null));
        string Now(string state, object item, int? server = null)
        {
            Report(state, item);
            pc.Read();
            return TruckSays.Pick(pick, pc.Phones(now)[0], server);
        }
        var at = pick.ChangedAt;
        Assert.Equal("Ready: 3 songs, 5 MB", Now("idle", new { kind = "playlist", id = "pl-1", changedAt = at, songs = 3, ready = 3, bytes = 5_000_000, readAt = 1 }));
        Assert.Equal("Ready: 3 songs. It has 5 songs now: the phone follows at its next check", Now("idle", new { kind = "playlist", id = "pl-1", changedAt = at, songs = 3, ready = 3, readAt = 1 }, 5));
        Assert.Equal("The phone has not seen this yet. Open Discus on the phone", Now("idle", new { kind = "playlist", id = "pl-1", changedAt = at - 1, songs = 3, ready = 3, readAt = 1 }));
        Assert.Equal("Not downloaded yet", Now("waitingForWifi", new { kind = "playlist", id = "pl-1", changedAt = at }));
        Assert.Equal("It has no songs", Now("idle", new { kind = "playlist", id = "pl-1", changedAt = at, readAt = 1 }));
        Assert.Equal("The phone did not find it on your music server. It keeps the 1 song it has", Now("idle", new { kind = "playlist", id = "pl-1", changedAt = at, songs = 1, ready = 1, notFound = true }));
        Assert.True(TruckSays.OtherServer(pc.Phones(now)[0], pc.All()));
        Assert.False(TruckSays.OtherServer(pc.Phones(now)[0], [])); // the PC does not find it either
        Assert.Equal("It cannot go on right now", TruckSays.State(pc.Phones(now)[0] with { State = "something new" }));
        Assert.Equal("5 MB for the truck list", TruckSays.Space(pc.Phones(now)[0] with { FreeBytes = null }));
    }

    [Fact]
    public void ASilentPhoneIsNamed_AWrongClockIsNot_AndALongGonePhoneMakesRoom()
    {
        var pc = Pc();
        var now = DateTimeOffset.UtcNow;
        TruckPhone Read(DateTimeOffset at)
        {
            Report("idle", at);
            pc.Read();
            return pc.Phones(now)[0];
        }
        Assert.Equal("Checked in 2 days ago", TruckSays.Seen(Read(now.AddDays(-2.5)), now));
        Assert.StartsWith("Has not checked in for 5 days.", TruckSays.Seen(Read(now.AddDays(-5.2)), now));
        Assert.Equal("Checked in just now", TruckSays.Seen(Read(now.AddDays(40)), now));
        Read(now.AddDays(-100)); // the only one there is still shows
        File.WriteAllText(Path.Combine(Folder, "status-new.json"), File.ReadAllText(Path.Combine(Folder, $"status-{Phone}.json"))
            .Replace(Phone, "new").Replace(now.AddDays(-100).ToUnixTimeMilliseconds().ToString(), now.ToUnixTimeMilliseconds().ToString()));
        pc.Read();
        Assert.Equal("new", Assert.Single(pc.Phones(now)).Device);
    }

    [Fact]
    public void WhatNoListMentionsCanBeTakenOff()
    {
        var pc = Pc();
        var ahead = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds();
        Report("idle", new { kind = "album", id = "al-9", name = "Left", changedAt = ahead, songs = 1, ready = 1, readAt = 1 });
        pc.Read();
        var (pick, leaving) = Assert.Single(pc.Remains(DateTimeOffset.UtcNow));
        Assert.Equal(("Left", false), (pick.Name, leaving));
        pc.Remove(pick);
        (pick, leaving) = Assert.Single(pc.Remains(DateTimeOffset.UtcNow));
        Assert.True(leaving && pick.ChangedAt > ahead);
        Report("idle");
        pc.Read();
        Assert.Empty(pc.Remains(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void OnlyWhatTheServerHasCanBePicked()
    {
        Assert.Null(TruckSays.WhyNot(new LibraryGroup(GroupKind.Album, "k", "A", 1, "al-1")));
        Assert.Null(TruckSays.WhyNot(new LibraryGroup(GroupKind.Playlist, "k", "P", 1, "pl-1")));
        Assert.Contains("only on this PC", TruckSays.WhyNot(new LibraryGroup(GroupKind.Album, "k", "A", 1)));
        Assert.Contains("only on this PC", TruckSays.WhyNot(new LibraryGroup(GroupKind.Playlist, "k", "P", 1, OwnPlaylists.Prefix + "1")));
        Assert.Contains("smart playlist", TruckSays.WhyNot(new LibraryGroup(GroupKind.Smart, "k", "S", 1)));
    }

    /// <summary>Needs the mock server on :5216, like the other server tests.</summary>
    [Fact]
    public async Task TheServerSaysWhatIsGone_AndAWrongLoginIsNotThat()
    {
        SubsonicClient Client(string user) => new(new HttpClient(), new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = user, Password = "test" });
        Assert.NotEmpty(await Client("test").GetTruckTracksAsync("album", "al-1"));
        Assert.True((await Assert.ThrowsAsync<SubsonicException>(() => Client("test").GetTruckTracksAsync("album", "gone"))).NotFound);
        Assert.True((await Assert.ThrowsAsync<SubsonicException>(() => Client("test").GetTruckTracksAsync("playlist", "gone"))).NotFound);
        Assert.False((await Assert.ThrowsAsync<SubsonicException>(() => Client("baduser").GetTruckTracksAsync("playlist", "pl-1"))).NotFound);
    }
}