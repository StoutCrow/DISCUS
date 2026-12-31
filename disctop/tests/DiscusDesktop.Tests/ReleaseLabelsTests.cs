using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class ReleaseLabelsTests
{
    private static string Album(string name, string? type = null, int total = 0, int minutes = 0) =>
        ReleaseLabels.Text(ReleaseLabels.Release(name, type, total, TimeSpan.FromMinutes(minutes)).Labels);

    private static string Song(string title, string album = "Some Album", int total = 0) =>
        ReleaseLabels.Text(ReleaseLabels.Song(title, ReleaseLabels.Release(album, null, total)));

    [Theory]
    [InlineData("Album", "Album")]
    [InlineData("single", "Single")]
    [InlineData("EP", "EP")]
    [InlineData("Album, Live", "Live")]
    [InlineData("album; compilation", "Compilation")]
    [InlineData("Album, Soundtrack", "Soundtrack")]
    [InlineData("EP, Remix", "EP · Remix")]
    [InlineData("Single; Live", "Single · Live")]
    [InlineData("Album, Mixtape/Street", "Mixtape")]
    public void TheTagComesFirst(string type, string labels) => Assert.Equal(labels, Album("Double Life EP Sessions", type, 12));

    [Theory]
    [InlineData("Hunky Dory (2015 Remaster)", "Remaster")]
    [InlineData("Violator (Deluxe)", "Deluxe")]
    [InlineData("Straight Up (Remastered 2010 / Deluxe Edition)", "Remaster · Deluxe")]
    [InlineData("Up From Below - 10th Anniversary Edition", "Anniversary")]
    [InlineData("Alright, Still (Bonus Track Version)", "Bonus tracks")]
    [InlineData("Locked Away EP", "EP")]
    [InlineData("Night Drive - Single", "Single")]
    [InlineData("Interstellar (Original Motion Picture Soundtrack) [Expanded Edition]", "Soundtrack · Expanded")]
    [InlineData("Red Dead Redemption Original Soundtrack", "Soundtrack")]
    [InlineData("The Very Best of Bonnie Tyler", "Compilation")]
    [InlineData("Greatest Hits", "Compilation")]
    [InlineData("Dancin (feat. Luvli) [Krono Remix]", "Remix")]
    [InlineData("Don't Forget About Me, Demos", "Demo")]
    [InlineData("MTV Unplugged in New York", "Live")]
    [InlineData("Live at Leeds", "Live")]
    [InlineData("Demon Days", "")] // the word must be there by itself
    [InlineData("Live and Let Die", "")]
    [InlineData("Alive", "")]
    [InlineData("Deep", "")]
    public void AlbumNames_SayWhatTheyAre(string name, string labels) => Assert.Equal(labels, Album(name));

    [Theory]
    [InlineData(1, 4, "Single")]
    [InlineData(2, 9, "Single")]
    [InlineData(4, 15, "EP")]
    [InlineData(6, 34, "Album")]
    [InlineData(1, 48, "Album")] // one long piece
    [InlineData(12, 4, "Album")] // one song here of twelve
    [InlineData(0, 4, "")] // not known: no guess
    public void TheReleasesOwnLength_TellsTheRest(int total, int minutes, string label) => Assert.Equal(label, Album("Homework", null, total, minutes));

    [Theory]
    [InlineData("Hotel California - 2013 Remaster", "Remaster")]
    [InlineData("Paranoid - 2012 - Remaster", "Remaster")]
    [InlineData("Don't Stop Me Now - Remastered 2011", "Remaster")]
    [InlineData("Blinding Lights - Live", "Live")]
    [InlineData("Rapp Snitch Knishes - Live Instrumental", "Live · Instrumental")]
    [InlineData("Hush - Still Woozy Remix", "Remix")]
    [InlineData("Gypsy Woman (She's Homeless) (La Da Dee La Da Da) - Basement Boy Strip To The Bone Mix", "Remix")]
    [InlineData("O Tannenbaum - Original Stereo Mix", "Original")]
    [InlineData("Get Lucky (Radio Edit) [feat. Pharrell Williams and Nile Rodgers]", "Radio edit")]
    [InlineData("Smooth Operator - Single Version", "Single version")]
    [InlineData("Messages from the Stars - Sped Up", "Sped up")]
    [InlineData("The Less I Know, The Better [Tame Impala Cover]", "Cover")]
    [InlineData("Dragonborn - lofi version", "Lo-fi")]
    [InlineData("Cupid - Twin Version", "Alternate version")]
    [InlineData("Layla (Acoustic)", "Acoustic")]
    [InlineData("Song 2 (Demo)", "Demo")]
    [InlineData("Live in the Moment", "")]
    [InlineData("Stayin Alive", "")]
    [InlineData("The Chocolate Conquistadors (Instrumental) [From Grand Theft Auto Online: The Cayo Perico Heist]", "Instrumental")]
    [InlineData("Copacabana (At the Copa)", "")]
    [InlineData("Time", "")] // nobody says it is the original, so neither does the app
    public void SongTitles_SayWhichVersion(string title, string labels) => Assert.Equal(labels, Song(title));

    [Fact]
    public void ASong_TakesTheReleaseItIsOn_AndItsRemaster_ButNotTheAlbumsExtras()
    {
        Assert.Equal("Album · Remaster", Song("Changes", "Hunky Dory (2015 Remaster)", 11));
        Assert.Equal("Album · Remaster", Song("Changes - 2015 Remaster", "Hunky Dory (2015 Remaster)", 11));
        Assert.Equal("Album", Song("Enjoy the Silence", "Violator (Deluxe)", 9));
        Assert.Equal("Single · Alternate version", Song("Cupid - Twin Version", "Cupid", 1));
        Assert.Equal("Soundtrack", Song("Cornfield Chase", "Interstellar (Original Motion Picture Soundtrack)", 24));
    }

    [Fact]
    public void AServerSong_LearnsTheReleasesLength_FromItsFileHere()
    {
        var file = new Track { Source = TrackSource.Local, Id = "a", Title = "Aerodynamic", Album = "Discovery", PlaybackUri = "a", AlbumTotal = 14 };
        var song = new Track { Source = TrackSource.Server, Id = "1", Title = "Aerodynamic", Album = "Discovery", PlaybackUri = "" };
        Assert.Equal("", song.LabelText);
        var told = new List<string?>();
        song.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        song.Copy = file;
        Assert.Equal("Album", song.LabelText);
        Assert.Contains(nameof(Track.LabelText), told);
    }

    [Fact]
    public async Task AnAlbumWithOneSongHere_IsNotCalledASingle()
    {
        Track On(string album, string title, int total) => new() { Source = TrackSource.Local, Id = title, Title = title, Artist = "Band", Album = album, PlaybackUri = title, AlbumTotal = total, Duration = TimeSpan.FromMinutes(4) };
        var service = new LibraryService();
        service.SetLocal([On("Whole", "One", 12), On("Short", "Two", 1), On("Middle", "Three", 5), On("Nobody knows", "Four", 0)]);
        var albums = (await service.AlbumsAsync()).Groups.ToDictionary(g => g.Name);
        Assert.Equal(("Album", "Single", "EP", ""), (albums["Whole"].ReleaseBadge, albums["Short"].ReleaseBadge, albums["Middle"].ReleaseBadge, albums["Nobody knows"].ReleaseBadge));
        Assert.False(albums["Nobody knows"].HasReleaseBadge);
        Assert.Equal(["Whole", "Nobody knows"], albums.Values.Where(g => ReleaseClassifier.MatchesFilter(g.ReleaseKind, "albums")).Select(g => g.Name).OrderByDescending(n => n));
    }
}
