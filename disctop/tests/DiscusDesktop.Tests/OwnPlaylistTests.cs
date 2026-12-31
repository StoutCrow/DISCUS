using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class OwnPlaylistTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("own-lists-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task MovingRemovingAndUndo_WorkWithoutAServer_AlsoWithAFileAway()
    {
        var path = Path.Combine(_dir, "here.mp3");
        File.WriteAllText(path, "x");
        var here = new Track { Id = path, Title = "here", Source = TrackSource.Local, PlaybackUri = path };
        var server = new Track { Id = "7", Title = "server", Source = TrackSource.Server, PlaybackUri = "" };
        var away = new Track { Id = Path.Combine(_dir, "away.mp3"), Title = "away", Source = TrackSource.Local, PlaybackUri = "" };
        var s = new LibraryService { Own = new OwnPlaylists(_dir) };
        s.SetLocal([here]);
        Assert.True(s.Own.Put(new OwnPlaylist("p", "Road", 0, new[] { here, server, away }.Select(QueueStore.Entry.From).ToList())));
        var list = Assert.Single((await s.PlaylistsAsync()).Groups);
        var editor = new PlaylistEditor(s);
        async Task<IReadOnlyList<Track>> Shown() => (await s.PlaylistTracksAsync(list)).Tracks;
        async Task<string> Titles() => string.Join(" ", (await Shown()).Select(t => t.Title));

        Assert.Null(await editor.MoveAsync(list, await Shown(), 2, -1));
        Assert.Equal("here away server", await Titles());
        Assert.Null(await editor.RemoveAsync(list, await Shown(), 2));
        Assert.Equal("here away", await Titles());
        Assert.Null(await editor.UndoAsync(list));
        Assert.Equal("here away server", await Titles());
    }

    [Fact]
    public void ABackupBringsBackPlaylistsAndRecordSides()
    {
        var from = Directory.CreateDirectory(Path.Combine(_dir, "from")).FullName;
        var to = Directory.CreateDirectory(Path.Combine(_dir, "to")).FullName;
        var list = new OwnPlaylist("p1", "Road", 1, [QueueStore.Entry.From(new Track { Id = "7", Title = "Seven", Source = TrackSource.Server, PlaybackUri = "" })]);
        Assert.True(new OwnPlaylists(from).Put(list));
        File.WriteAllText(Path.Combine(from, "disc-songs.json"), """{"a":{"Pressing":null,"Asked":"2026-01-01T00:00:00","SideStarts":[0,5],"Songs":9}}""");
        var file = Backup.Make(from, new AppSettings(), [], null, null, DateTimeOffset.UtcNow).Save(_dir);

        var rows = BackupRestore.Preview(Backup.Open(file), to, []);
        Assert.Equal(1, rows.Single(r => r.Kind == "own").New);
        Assert.Equal(1, rows.Single(r => r.Kind == "sides").New);
        var same = BackupRestore.Preview(Backup.Open(file), from, []);
        Assert.All(same.Where(r => r.Kind is "own" or "sides"), r => Assert.Equal((0, 0), (r.New, r.Different)));
    }

    [Fact]
    public async Task WithoutAServer_APlaylistIsMadeChangedAndKept()
    {
        var songs = new[] { "a", "b" }.Select(n =>
        {
            var path = Path.Combine(_dir, n + ".mp3");
            File.WriteAllText(path, "x");
            return new Track { Id = path, Title = n, Source = TrackSource.Local, PlaybackUri = path };
        }).ToList();
        var s = new LibraryService { Own = new OwnPlaylists(_dir) };
        s.SetLocal(songs);
        Assert.Contains("New playlist", (await s.PlaylistsAsync()).Message);

        Assert.Null(await s.CreatePlaylistAsync(" Road ", [songs[0]]));
        var list = Assert.Single((await s.PlaylistsAsync()).Groups);
        Assert.Equal(("Road", true, false), (list.Name, list.IsOwn, list.ReadOnly));
        Assert.Null(await s.AddToPlaylistAsync(list, songs[1]));
        Assert.Null(await s.ReplacePlaylistAsync(list, [songs[1].Id, songs[0].Id]));
        Assert.Null(await s.RenamePlaylistAsync(list, "Trip"));

        var again = new LibraryService { Own = new OwnPlaylists(_dir) }; // as after a restart, before the music is scanned
        var kept = Assert.Single((await again.PlaylistsAsync()).Groups);
        Assert.Equal("Trip", kept.Name);
        Assert.Equal(["b", "a"], (await again.PlaylistTracksAsync(kept)).Tracks.Select(t => t.Title));

        Assert.Null(await again.DeletePlaylistAsync(kept));
        Assert.Empty((await again.PlaylistsAsync()).Groups);
    }

    [Fact]
    public void Load_SkipsInvalidEntries_AndLockedFileLeavesMemoryUnchanged()
    {
        var path = Path.Combine(_dir, "playlists.json");
        File.WriteAllText(path, """
            [
              {"Id":"","Name":"NoId","ChangedAt":0,"Songs":[]},
              {"Id":"p1","Name":"Valid","ChangedAt":1,"Songs":[null,{"Id":"s1","Title":"S1","Artist":"A","Album":"Al","Seconds":10,"Local":false,"Uri":"s1"}]}
            ]
            """);
        var store = new OwnPlaylists(_dir);
        var loaded = Assert.Single(store.All);
        Assert.Equal("p1", loaded.Id);
        Assert.Single(loaded.Songs);

        OwnPlaylists busy;
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            busy = new OwnPlaylists(_dir);
        Assert.False(busy.Readable);
        Assert.False(busy.Put(new OwnPlaylist("p2", "New", 0, [])));
        Assert.False(busy.Remove("p1"));
    }
}