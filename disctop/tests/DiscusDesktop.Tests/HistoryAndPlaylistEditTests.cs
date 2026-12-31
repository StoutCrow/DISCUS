using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

public class HistoryAndPlaylistEditTests
{
    private static Track Song(string id, string title, string artist = "A") =>
        new() { Id = id, Title = title, Artist = artist, Duration = TimeSpan.FromSeconds(60), Source = TrackSource.Server, PlaybackUri = "http://x/?secret" };

    [Fact]
    public async Task History_CountsPlays_AndNeverWritesAServerAddress()
    {
        var path = Path.Combine(Path.GetTempPath(), $"plays-{Guid.NewGuid():N}.json");
        try
        {
            var history = new PlayHistory(path);
            var now = DateTime.Now;
            history.Add(Song("1", "One"), "http://s", now.AddDays(-40));
            history.Add(Song("2", "Two", "B"), "http://s", now.AddDays(-1));
            history.Add(Song("1", "One"), "http://s", now);
            history.Add(Song("1", "One"), "http://s", now);

            File.AppendAllText(path, "{\"At\":\"cut");
            history = new PlayHistory(path);
            var month = history.Summarize(now.AddDays(-30));
            Assert.Equal((3, 180.0), (month.Plays, month.Time.TotalSeconds));
            Assert.Equal(["One", "Two"], month.Songs.Select(c => c.Last.Song.Title));
            Assert.Equal(("A", 2), month.Artists[0]);
            Task<IReadOnlyList<Track>> Most(string server) => history.MostPlayedAsync(now.AddDays(-30), server, [], _ => Task.FromResult<Track?>(null));
            Assert.Equal(["1", "2"], (await Most("http://s")).Select(t => t.Id));
            Assert.Empty(await Most("http://other"));
            Assert.DoesNotContain("secret", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact] // needs the mock server
    public async Task Playlist_MoveAndRemove_CanBeUndone_AndAStaleListChangesNothing()
    {
        var client = new SubsonicClient(new HttpClient(), new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "test", Password = "test" });
        var service = new LibraryService { Client = client };
        var name = $"edit-{Guid.NewGuid():N}";
        var id = await client.CreatePlaylistAsync(name, ["sg-1", "sg-2", "sg-3"]);
        var list = new LibraryGroup(GroupKind.Playlist, "server|" + id, name, 3, id);
        try
        {
            var editor = new PlaylistEditor(service);
            async Task<IReadOnlyList<Track>> Now() => (await service.PlaylistTracksAsync(list)).Tracks;
            async Task<string> Ids() => string.Join(",", (await Now()).Select(t => t.Id));

            var shown = await Now();
            Assert.Null(await editor.MoveAsync(list, shown, 0, 1));
            Assert.Equal("sg-2,sg-1,sg-3", await Ids());
            Assert.Equal(PlaylistEditor.Changed, await editor.MoveAsync(list, shown, 0, 1)); // acting on the old view
            Assert.Null(await editor.UndoAsync(list));
            Assert.Equal("sg-1,sg-2,sg-3", await Ids());
            Assert.False(editor.CanUndo(list));

            Assert.Null(await editor.RemoveAsync(list, await Now(), 1));
            Assert.Equal("sg-1,sg-3", await Ids());
            Assert.Null(await editor.UndoAsync(list));
            Assert.Equal("sg-1,sg-2,sg-3", await Ids());

            Assert.Null(await editor.RemoveAsync(list, await Now(), new[] { 2, 0, 7 })); // several rows, in any order, are one change
            Assert.Equal("sg-2", await Ids());
            Assert.Null(await editor.UndoAsync(list));
            Assert.Equal("sg-1,sg-2,sg-3", await Ids());

            // something added after the edit (the phone, say) must survive an undo
            Assert.Null(await editor.RemoveAsync(list, await Now(), 0));
            await client.AddToPlaylistAsync(id!, "sg-1");
            Assert.Equal(PlaylistEditor.Changed, await editor.UndoAsync(list));
            Assert.Equal("sg-2,sg-3,sg-1", await Ids());
        }
        finally
        {
            await client.DeletePlaylistAsync(id!);
        }
    }

    private sealed class FailSecondPiece() : DelegatingHandler(new HttpClientHandler())
    {
        public bool Armed;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Armed && request.RequestUri!.AbsolutePath.EndsWith("updatePlaylist.view"))
            {
                Armed = false;
                throw new HttpRequestException("cut off");
            }
            return base.SendAsync(request, ct);
        }
    }

    [Fact] // needs the mock server
    public async Task LongPlaylist_CutOffPartway_UndoPutsEverySongBack()
    {
        var cut = new FailSecondPiece();
        var client = new SubsonicClient(new HttpClient(cut), new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "test", Password = "test" });
        var service = new LibraryService { Client = client };
        var songs = Enumerable.Range(0, 250).Select(i => $"sg-{i % 3 + 1}").ToList();
        var id = await client.CreatePlaylistAsync($"long-{Guid.NewGuid():N}", songs);
        var list = new LibraryGroup(GroupKind.Playlist, "server|" + id, "long", 250, id);
        try
        {
            var editor = new PlaylistEditor(service);
            var shown = (await service.PlaylistTracksAsync(list)).Tracks;
            Assert.Equal(250, shown.Count);
            cut.Armed = true;
            Assert.Contains("Ctrl+Z", await editor.MoveAsync(list, shown, 0, 1));
            Assert.Equal(100, (await service.PlaylistIdsAsync(list)).Ids.Count);
            Assert.Null(await editor.UndoAsync(list));
            Assert.Equal(songs, (await service.PlaylistIdsAsync(list)).Ids);
        }
        finally
        {
            await client.DeletePlaylistAsync(id!);
        }
    }
}