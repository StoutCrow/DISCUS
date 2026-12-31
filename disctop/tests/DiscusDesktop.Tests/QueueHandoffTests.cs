using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Tests;

/// <summary>The queue passed between devices, against the mock server on :5216. The "phone" is a plain web request with
/// its own client name, sent the way another app would send it.</summary>
public class QueueHandoffTests
{
    private static readonly HttpClient Http = new();
    private readonly string _user = "queue-" + Guid.NewGuid().ToString("N"); // the server keeps one queue per user

    private SubsonicClient Client() => new(Http,
        new SubsonicCredentials { ServerUrl = "http://localhost:5216", Username = _user, Password = "test" });

    private async Task PhoneSavesAsync(string query) => (await Http.GetAsync(
        $"http://localhost:5216/rest/savePlayQueue.view?u={_user}&t=x&s=y&v=1.16.1&c=Discus&f=json&{query}")).EnsureSuccessStatusCode();

    private static Track Local(string title, string artist, string album) => new()
    {
        Id = $@"C:\music\{title}.flac", Title = title, Artist = artist, Album = album,
        Source = TrackSource.Local, PlaybackUri = $@"C:\music\{title}.flac",
    };

    [Fact]
    public async Task NothingSaved_IsNoQueue() => Assert.Null(await Client().GetPlayQueueAsync());

    [Fact]
    public async Task WhatThePcSaves_ComesBack_WithLocalCopiesAsServerSongs_AndTheRestLeftOut()
    {
        var client = Client();
        var queue = new[] { Local("Mock Song Two", "Test Artist", "Test Album"), Local("Only Here", "Nobody", "None"), Local("Third Song", "Second Artist", "Second Album") };

        var left = await new QueueHandoff(client).SaveAsync(queue, 2, TimeSpan.FromSeconds(1.5));

        Assert.Equal(1, left);
        var saved = (await client.GetPlayQueueAsync())!;
        Assert.Equal(["sg-2", "sg-3"], saved.Tracks.Select(t => t.Id));
        Assert.Equal((1, TimeSpan.FromSeconds(1.5), SubsonicClient.ClientName), (saved.Index, saved.Position, saved.ChangedBy));
        Assert.False(QueueHandoff.ShouldOffer(saved, null, null, TimeSpan.Zero)); // our own save
    }

    [Fact]
    public async Task ALocalOnlyCurrentSong_SendsTheNextOneFromItsStart()
    {
        var client = Client();
        var two = (await client.GetAlbumTracksAsync("al-1"))[1];

        await new QueueHandoff(client).SaveAsync([Local("Only Here", "Nobody", "None"), two], 0, TimeSpan.FromSeconds(3));

        var saved = (await client.GetPlayQueueAsync())!;
        Assert.Equal((0, TimeSpan.Zero), (saved.Index, saved.Position));
    }

    [Fact]
    public async Task AQueueWithNothingTheServerHas_LeavesTheSavedOneAlone()
    {
        await PhoneSavesAsync("id=sg-1&id=sg-3&current=sg-3&position=2000");

        Assert.Equal(1, await new QueueHandoff(Client()).SaveAsync([Local("Only Here", "Nobody", "None")], 0, TimeSpan.Zero));

        Assert.Equal("Discus", (await Client().GetPlayQueueAsync())!.ChangedBy);
    }

    [Fact]
    public async Task ASongQueuedTwice_ResumesAtTheRightCopy()
    {
        var songs = await Client().GetAlbumTracksAsync("al-1");

        await new QueueHandoff(Client()).SaveAsync([songs[0], songs[1], songs[0]], 2, TimeSpan.Zero);

        Assert.Equal(2, (await Client().GetPlayQueueAsync())!.Index);
    }

    [Fact]
    public async Task ThePhonesQueue_IsOffered_UntilAnsweredOrAlreadyLoaded()
    {
        await PhoneSavesAsync("id=sg-1&id=sg-3&current=sg-3&position=2000");

        var saved = (await Client().GetPlayQueueAsync())!;

        Assert.Equal((1, TimeSpan.FromSeconds(2), "Discus"), (saved.Index, saved.Position, saved.ChangedBy));
        Assert.True(QueueHandoff.ShouldOffer(saved, null, null, TimeSpan.Zero));
        Assert.False(QueueHandoff.ShouldOffer(saved, saved.Changed, null, TimeSpan.Zero));
        Assert.False(QueueHandoff.ShouldOffer(saved, null, saved.Tracks[1], TimeSpan.FromSeconds(3)));
        Assert.True(QueueHandoff.ShouldOffer(saved, null, saved.Tracks[1], TimeSpan.FromSeconds(60)));
    }

    [Fact]
    public async Task ALongQueue_GoesAsAForm_AndArrivesWhole()
    {
        var one = (await Client().GetAlbumTracksAsync("al-1"))[0];

        await new QueueHandoff(Client()).SaveAsync(Enumerable.Repeat(one, 2000).ToList(), 0, TimeSpan.Zero);

        Assert.Equal(2000, (await Client().GetPlayQueueAsync())!.Tracks.Count);
    }
}
