using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;
using DiscusDesktop.Core.Sync;

namespace DiscusDesktop.Tests;

[Collection("MockStars")] // one at a time with the others that change the mock server's playlists and likes
public class PlaylistSyncTests
{
    private static SyncSong T(string id, string title, string artist = "Test Artist", int seconds = 200, string album = "A", string? isrc = null) =>
        new(id, title, artist, album, TimeSpan.FromSeconds(seconds), isrc);

    private static SyncSong S(string title, string artist = "Test Artist", int seconds = 200, string album = "A", string? isrc = null) =>
        new("src", title, artist, album, TimeSpan.FromSeconds(seconds), isrc);

    [Theory]
    [InlineData("Halo", "Beyonce", "Halo (feat. Somebody)", "Beyoncé")]
    [InlineData("Don't Stop", "A feat. B", "Dont stop", "A; B")]
    public void Choose_SeesThroughSpelling(string title, string artist, string theirTitle, string theirArtist) =>
        Assert.Equal(SyncMatch.Add, PlaylistSync.Choose(S(title, artist), [T("x", theirTitle, theirArtist)]).Match);

    [Fact]
    public void Choose_IsCarefulAboutDifferentRecordings()
    {
        Assert.Equal(SyncMatch.Missing, PlaylistSync.Choose(S("Song"), [T("x", "Song (Live)")]).Match);
        Assert.Equal(SyncMatch.Unsure, PlaylistSync.Choose(S("Song"), [T("x", "Song", seconds: 320)]).Match);
        // two copies, neither from the album asked for
        Assert.Equal(SyncMatch.Unsure, PlaylistSync.Choose(S("Song", album: "Z"), [T("x", "Song"), T("y", "Song", album: "B")]).Match);
        Assert.Equal("y", PlaylistSync.Choose(S("Song", album: "B"), [T("x", "Song"), T("y", "Song", album: "B")]).Found!.Id);
        Assert.Equal("i", PlaylistSync.Choose(S("Song", isrc: "US1"), [T("x", "Song"), T("i", "Other name", isrc: "us1")]).Found!.Id);
    }

    [Fact]
    public void Choose_OffersARemaster_ButDoesNotAddItUnasked() =>
        Assert.Equal(SyncMatch.Unsure, PlaylistSync.Choose(S("Song - Remastered 2011"), [T("x", "Song")]).Match);

    [Theory]
    [InlineData("Song - 2011 Remaster", "Song (Remastered 2011)")]
    [InlineData("Song (2011 Remaster)", "Song")]
    public void Choose_TreatsBothRemasterSpellingsAlike(string mine, string theirs) =>
        Assert.Equal(SyncMatch.Unsure, PlaylistSync.Choose(S(mine), [T("x", theirs)]).Match);

    // ---- against the local mock server on :5216 ----

    private static readonly HttpClient Http = new();

    private static SubsonicClient Client() => new(Http,
        new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = "test", Password = "test" });

    private static SubsonicPlaylists To(SubsonicClient c) => new(c);

    private static SyncSong One => new("far-1", "Mock Song One", "Test Artist", "Test Album", TimeSpan.FromSeconds(4));
    private static SyncSong Two => new("far-2", "Mock Song Two", "Test Artist", "Test Album", TimeSpan.FromSeconds(6));
    private static SyncSong Nowhere => new("far-9", "Not On This Server", "Nobody", null, TimeSpan.FromSeconds(100));

    private static async Task<List<string>> Ids(SubsonicClient c, string name)
    {
        var id = (await c.GetPlaylistsAsync()).Single(p => p.Name == name).Id;
        return (await c.GetPlaylistTracksAsync(id)).Select(t => t.Id).ToList();
    }

    [Fact]
    public async Task Sync_CreatesThenAddsThenRemovesOnlyWhenAsked()
    {
        var c = Client();
        var name = "sync-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            var plan = await PlaylistSync.PlanAsync([One, Nowhere], To(c), name);
            Assert.Null(plan.TargetId);
            Assert.Equal([SyncMatch.Add, SyncMatch.Missing], plan.Rows.Select(r => r.Match));
            Assert.Equal((1, 0), await PlaylistSync.ApplyAsync(plan, To(c), plan.Rows.ToList(), []));
            Assert.Equal(["sg-1"], await Ids(c, name));

            // the source drops song one and gains song two: nothing goes unless asked
            plan = await PlaylistSync.PlanAsync([Two], To(c), name);
            Assert.Equal("sg-1", Assert.Single(plan.Extras).Song.Id);
            await PlaylistSync.ApplyAsync(plan, To(c), plan.Rows.ToList(), []);
            Assert.Equal(["sg-1", "sg-2"], await Ids(c, name));

            plan = await PlaylistSync.PlanAsync([Two], To(c), name);
            Assert.Equal(SyncMatch.Present, Assert.Single(plan.Rows).Match);
            Assert.Equal((0, 1), await PlaylistSync.ApplyAsync(plan, To(c), plan.Rows.ToList(), [.. plan.Extras.Select(e => e.Index)]));
            Assert.Equal(["sg-2"], await Ids(c, name));
        }
        finally
        {
            await Delete(c, name);
        }
    }

    [Fact]
    public async Task Sync_KeepsDuplicatesAndLongLists_AndStopsIfTheTargetChanged()
    {
        var c = Client();
        var name = "sync-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            var many = Enumerable.Repeat(One, 120).ToList();
            var plan = await PlaylistSync.PlanAsync(many, To(c), name);
            await PlaylistSync.ApplyAsync(plan, To(c), plan.Rows.ToList(), []);
            Assert.Equal(120, (await Ids(c, name)).Count);

            plan = await PlaylistSync.PlanAsync([Two], To(c), name);
            Assert.Equal(120, plan.Extras.Count);
            await c.AddToPlaylistAsync(plan.TargetId!, "sg-3");
            var error = await Assert.ThrowsAsync<SyncException>(() => PlaylistSync.ApplyAsync(plan, To(c), plan.Rows.ToList(), [.. plan.Extras.Select(e => e.Index)]));
            Assert.Equal(PlaylistSync.Changed, error.Message);
            Assert.Equal(121, (await Ids(c, name)).Count);

            plan = await PlaylistSync.PlanAsync([Two], To(c), name);
            Assert.Equal((1, 121), await PlaylistSync.ApplyAsync(plan, To(c), plan.Rows.ToList(), [.. plan.Extras.Select(e => e.Index)]));
            Assert.Equal(["sg-2"], await Ids(c, name));
        }
        finally
        {
            await Delete(c, name);
        }
    }

    [Fact]
    public async Task Sync_AnUnsureSongTickedOnce_IsNotAddedAgain()
    {
        var c = Client();
        var name = "sync-" + Guid.NewGuid().ToString("N")[..8];
        try
        {
            var longer = One with { Duration = TimeSpan.FromSeconds(90) };
            var plan = await PlaylistSync.PlanAsync([longer], To(c), name);
            Assert.Equal(SyncMatch.Unsure, Assert.Single(plan.Rows).Match);
            await PlaylistSync.ApplyAsync(plan, To(c), plan.Rows.ToList(), []);
            plan = await PlaylistSync.PlanAsync([longer], To(c), name);
            Assert.Equal(SyncMatch.Present, Assert.Single(plan.Rows).Match);
            Assert.Empty(plan.Extras);
        }
        finally
        {
            await Delete(c, name);
        }
    }

    private static async Task Delete(SubsonicClient c, string name)
    {
        foreach (var p in (await c.GetPlaylistsAsync()).Where(p => p.Name == name))
            await c.DeletePlaylistAsync(p.Id);
    }
}
