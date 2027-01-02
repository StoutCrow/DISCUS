using System.IO.Compression;
using System.Text;
using System.Text.Json;
using DiscusDesktop.Core;
using DiscusDesktop.Core.Subsonic;
using DiscusDesktop.Core.Sync;

namespace DiscusDesktop.Tests;

public sealed class BackupTests : IDisposable
{
    private const string Secret = "SENTINEL";
    private static readonly string[] AllKinds = ["likes", "transitions", "smart", "tapes", "remixes", "lyrics", "discs", "discDetails", "titles", "titleNotes", "watch", "belongings", "wishes", "truck", "mediaLinks", "diary", "plays", "air", "followed", "settings"];
    private readonly string _dir = Directory.CreateTempSubdirectory("backup-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string At(params string[] parts) => Path.Combine([_dir, .. parts]);

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static void Json<T>(string path, T value) => Write(path, JsonSerializer.Serialize(value));

    private static Track Song(string music, string file, string title, double seconds = 200) => new()
    {
        Id = Path.Combine(music, file), Title = title, Artist = "Band", Album = "Album", Duration = TimeSpan.FromSeconds(seconds),
        Source = TrackSource.Local, PlaybackUri = "x",
    };

    private static QueueStore.Entry Server(string id, string title) => new(id, title, "Band", "Album", null, 100, false, null, null, null, null, null);

    private static List<Track> Library(string music) => [Song(music, @"Band\One.flac", "One"), Song(music, @"Band\Two.flac", "Two"), Song(music, "Three.mp3", "Three")];

    /// <summary>A settings folder with something of every kind, and a secret in every place that has one.</summary>
    private (string Folder, AppSettings Settings, List<Track> Library) Full(string name = "old")
    {
        var (folder, music) = (At(name), At(name + "-music"));
        var songs = Library(music);
        var settings = new AppSettings
        {
            ServerUrl = $"https://{Secret}.example", Username = Secret, SyncServerUrl = Secret, SyncUsername = Secret, SpotifyClientId = Secret, OutputDevice = Secret,
            HandoffSeen = Secret, MusicFolder = music, Other = { ["DownloaderFolder"] = JsonSerializer.SerializeToElement(Secret) }, BackupFolder = Secret, RecentSearches = [Secret],
            Speakers = { [Secret] = new SpeakerSound(0.5, false, null) }, RoomTrims = { [Secret] = 5 },
            DeckFinish = "black", CrossfadeSeconds = 7, EqSaved = { ["Mine"] = new double[10] }, HiddenTabs = ["Radio"],
        };
        settings.Save(Path.Combine(folder, "settings.json"));
        foreach (var file in new[] { "flick.json", "control.json", "scrobbles.json", "queue.json", "sounds.json", "loudness.json", "youtube-downloaded.txt", @"covers\a.jpg" })
            Write(Path.Combine(folder, file), Secret);
        Json(Path.Combine(folder, "local-stars.json"), new[] { songs[0].Id });
        Json(Path.Combine(folder, "taste.json"), new Dictionary<string, string> { [songs[1].Id] = "like", [songs[2].Id] = "dislike" });
        Json(Path.Combine(folder, "local-ratings.json"), new Dictionary<string, int> { [songs[1].Id] = 4 });
        var one = QueueStore.Entry.From(songs[0]);
        Json(Path.Combine(folder, "transitions.json"), new[] { new Transition(one, Server("sv-1", "Far"), 190, 2, 8, true) });
        Json(Path.Combine(folder, "smart-playlists.json"), new[] { new SmartPlaylist { Id = "s1", Name = "Best", MinRating = 4, Order = SmartOrder.MostPlayed } });
        Json(Path.Combine(folder, "mixtapes.json"), new[]
        {
            new Mixtape { Id = "t1", Name = "Drive", Look = TapeCover.Picture, Cover = "tape-t1-c.jpg", Picture = "tape-t1-own.jpg", ChangedAt = 5, SideA = [one], SideB = [Server("sv-1", "Far")] },
        });
        Write(Path.Combine(folder, "tapes", "tape-t1-c.jpg"), "cover");
        Write(Path.Combine(folder, "tapes", "tape-t1-own.jpg"), "own");
        Assert.Null(RemixFile.Save(Path.Combine(folder, "remixes", "Mash.discusmix"), [new Clip(one, 1, 0, 5, 20)]));
        Write(Path.Combine(folder, "lyrics-timed", "abc.lrc"), HandLyrics.Mark + "\n[00:01.00]Hi");
        var discs = new OwnedDiscs(folder);
        discs.Add(new OwnedDisc("cd", "Band", "Album", 1999, "123"));
        discs.Wish(new OwnedDisc("record", "Band", "Other"));
        new OwnedTitles(folder).Add(new OwnedTitle(OwnedTitle.Movie, "vhs", "Heat", 1995));
        var notes = new TitleNotes(folder);
        notes.Set(new TitleBook(new OwnedTitles(folder).All(), [], notes).Of(new OwnedTitles(folder).All()[0]), [TitleNote.Rating(9)]);
        var disc = new OwnedDisc("cd", "A", "Detailed");
        new DiscDetails(folder).Set(disc, disc, new("", "", "", Label: "L", Photo: new ShelfPhotos(folder, null).Keep([1, 2])));
        new Belongings(folder).Set(new Belonging("movie", "vhs", "Heat", Year: 1995), "Person A", new DateOnly(2000, 1, 2), null, 1m, "USD", null);
        new SteamList(folder, null, share: true).Keep([new SteamGame(620, Secret)], share: true);
        new TruckList(folder).Add("album", "al-1", "Album", "Band");
        new MediaLinks(folder).Add(new MediaLink("immich:p1", false, "photo.jpg", MediaLink.Concert, "e1", "Gig"));
        new Diary(folder).Put(new DiaryLine(DiaryLine.EventLine, "e1", Artist: "Band", Date: "2026-05-17"));
        new Diary(folder).AddPicture("e1", [1, 2, 3], DiaryLine.Photo);
        var watched = new WatchList(folder);
        watched.Mark(new WatchBook(new OwnedTitles(folder).All(), watched).Of(new OwnedTitles(folder).All()[0]), "s1e1", true);
        new PlayHistory(Path.Combine(folder, "plays.jsonl")).Add(songs[0], null, DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000), TimeSpan.FromSeconds(150));
        File.AppendAllText(Path.Combine(folder, "plays.jsonl"), JsonSerializer.Serialize(new PlayHistory.Play(DateTime.Now, $"https://{Secret}.example", Server("sv-1", "Far"), 1_700_000_500_000, 90_000)) + "\n");
        Json(Path.Combine(folder, "radio.json"), new[] { new Station("Good", "https://radio.example/live"), new Station("Paid", $"https://u:{Secret}@radio.example/live") });
        Json(Path.Combine(folder, "podcasts.json"), new[]
        {
            new Show("https://pod.example/feed", "Pod", null, $"https://pod.example/a.jpg?token={Secret}", [new Episode("e1", "Ep", $"https://pod.example/{Secret}.mp3", null, 60)], 1.5),
            new Show($"https://pod.example/feed?auth={Secret}", "Members", null, null, []),
            new Show($"https://pod.example/rss/{Secret}ab12cd34ef56gh78", "Coded", null, null, []),
        });
        Json(Path.Combine(folder, "podcast-progress.json"), new Dictionary<string, EpisodeProgress>
        {
            ["https://pod.example/feed\ne1"] = new(33, false), [$"https://pod.example/feed?auth={Secret}\ne9"] = new(3, false),
        });
        // as the Get music add-on writes it
        File.WriteAllText(Path.Combine(folder, "watchlist.json"),
            """[{"Id":"PL1","Title":"New music","LastResult":"SECRET","Songs":{"v1":{"Title":"A","State":"Failed","Reason":"SECRET"}}}]""".Replace("SECRET", Secret));
        return (folder, settings, songs);
    }

    private static Backup Make((string Folder, AppSettings Settings, List<Track> Library) from, ServerState? server = null) =>
        Backup.Make(from.Folder, from.Settings, from.Library, server, server is null ? "not connected" : null, DateTimeOffset.UtcNow);

    /// <summary>An empty PC with the same songs in another music folder.</summary>
    private (string Folder, List<Track> Library) Fresh(string name = "new")
    {
        var (folder, music) = (At(name), At(name + "-music"));
        new AppSettings { MusicFolder = music, ServerUrl = "https://mine", Username = "me" }.Save(Path.Combine(folder, "settings.json"));
        return (folder, Library(music));
    }

    private static string? Restore(string folder, IReadOnlyList<Track> library, string file, bool useBackup = false, params string[] kinds)
    {
        BackupRestore.Stage(folder, file, new RestoreChoices([.. kinds.Length > 0 ? kinds : AllKinds], useBackup));
        return BackupRestore.RunPending(folder, library);
    }

    /// <summary>Every file outside the restore folder, as text.</summary>
    private static SortedDictionary<string, string> Files(string folder) => new(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(folder, f)).Where(f => !f.StartsWith("restore") && f != "device-id.txt")
        .ToDictionary(f => f, f => File.ReadAllText(Path.Combine(folder, f)).ReplaceLineEndings("\n")));

    [Fact]
    public void NoLoginLinkOrFolderOfThisPcIsInABackup()
    {
        var from = Full();
        var path = Make(from).Save(At("out"));
        Assert.Matches(@"Disctop \d{4}-\d\d-\d\d \d{4}\.discusbackup$", path);
        Assert.Single(Directory.GetFiles(At("out")));
        using var zip = ZipFile.OpenRead(path);
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            var text = reader.ReadToEnd();
            Assert.False(text.Contains(Secret, StringComparison.OrdinalIgnoreCase), $"{entry.FullName}: {text}");
            Assert.False(text.Contains(_dir.Replace("\\", "\\\\"), StringComparison.OrdinalIgnoreCase) || text.Contains(_dir, StringComparison.OrdinalIgnoreCase), $"{entry.FullName}: {text}");
        }
        var backup = Backup.Open(path);
        Assert.Equal(["Radio station: Paid", "Podcast: Members", "Podcast: Coded"], backup.Info.LeftOut);
        Assert.Equal(["Playlists and favorites on the server: not connected"], backup.Info.NotSaved);
        Assert.DoesNotContain("playlists.json", backup.Names); // not saved is not the same as none
    }

    [Fact]
    public void AnAddOnsSettings_StayInTheFile()
    {
        File.WriteAllText(At("settings.json"), """{"DownloaderFolder":"C:\\Engine","CrossfadeSeconds":3}""");
        AppSettings.Load(At("settings.json")).Save(At("settings.json"));
        using var saved = JsonDocument.Parse(File.ReadAllText(At("settings.json")));
        Assert.Equal("C:\\Engine", saved.RootElement.GetProperty("DownloaderFolder").GetString());
        Assert.Equal(3, saved.RootElement.GetProperty("CrossfadeSeconds").GetInt32());
    }

    [Fact]
    public void EverySettingIsEitherSavedOrLeftOut()
    {
        var all = typeof(AppSettings).GetProperties().Where(p => p.GetMethod is { IsStatic: false }).Select(p => p.Name).ToHashSet();
        Assert.Empty(Backup.SettingsSaved.Intersect(Backup.SettingsLeftOut));
        Assert.Empty(all.Except(Backup.SettingsSaved).Except(Backup.SettingsLeftOut)); // a new setting: decide, it stays out until then
        Assert.Empty(Backup.SettingsSaved.Concat(Backup.SettingsLeftOut).Except(all));
    }

    [Fact]
    public void ADamagedFileIsNamedAndNotSavedAsEmpty()
    {
        var from = Full();
        File.WriteAllText(Path.Combine(from.Folder, "smart-playlists.json"), "{ damaged");
        File.WriteAllText(Path.Combine(from.Folder, "watchlist.json"), "{ damaged");
        var backup = Backup.Open(Make(from).Save(At("out")));
        Assert.Contains("Smart playlists: the file could not be read", backup.Info.NotSaved!);
        Assert.Contains("Followed playlists: the file could not be read", backup.Info.NotSaved!);
        var (folder, library) = Fresh();
        var rows = BackupRestore.Preview(backup, folder, library);
        Assert.DoesNotContain(rows, r => r.Kind is "smart" or "followed");
        Assert.Equal(1, rows.Single(r => r.Kind == "tapes").New);
    }

    [Fact]
    public void EverythingComesBackOnAnEmptyPcWithAnotherMusicFolder()
    {
        var file = Make(Full()).Save(At("out"));
        var (folder, library) = Fresh();
        var before = Files(folder);

        var preview = BackupRestore.Preview(Backup.Open(file), folder, library);
        Assert.Equal(before, Files(folder)); // looking changes nothing
        Assert.Equal(AllKinds, preview.Select(r => r.Kind));
        Assert.All(preview, r => Assert.True(r is { New: > 0, Different: 0, NotFound: 0, Problem: null }, r.ToString()));

        var said = Restore(folder, library, file);
        Assert.Contains("Mixtapes: 1", said);
        var settings = AppSettings.Load(Path.Combine(folder, "settings.json"));
        Assert.Equal(("https://mine", "me", "black", 7), (settings.ServerUrl, settings.Username, settings.DeckFinish, settings.CrossfadeSeconds));
        Assert.Equal(["Radio"], settings.HiddenTabs);
        Assert.True(settings.EqSaved.ContainsKey("Mine"));
        Assert.True(new LocalStars(Path.Combine(folder, "local-stars.json")).Contains(library[0].Id));
        var marks = new LocalMarks(Path.Combine(folder, "taste.json"));
        Assert.Equal((Mark.Liked, Mark.Disliked), (marks.Of(library[1].Id), marks.Of(library[2].Id)));
        Assert.Equal(4, new LocalRatings(Path.Combine(folder, "local-ratings.json")).Of(library[1].Id));
        var transition = Assert.Single(new TransitionStore(Path.Combine(folder, "transitions.json")).Items);
        Assert.Equal((library[0].Id, "sv-1", 190, 2, 8, true), (transition.From.Id, transition.To.Id, transition.OutAt, transition.InAt, transition.Length, transition.Always));
        Assert.Equal(SmartOrder.MostPlayed, Assert.Single(new SmartPlaylists(Path.Combine(folder, "smart-playlists.json")).All).Order);
        var tape = Assert.Single(new Mixtapes(folder).All);
        Assert.Equal((library[0].Id, "sv-1", TapeCover.Picture), (tape.SideA[0].Id, tape.SideB[0].Id, tape.Look));
        Assert.Equal("own", File.ReadAllText(Path.Combine(folder, "tapes", tape.Picture!)));
        Assert.Equal(library[0].Id, Assert.Single(RemixFile.Load(Path.Combine(folder, "remixes", "Mash.discusmix"))!).Song.Id);
        Assert.StartsWith(HandLyrics.Mark, File.ReadAllText(Path.Combine(folder, "lyrics-timed", "abc.lrc")));
        var discs = new OwnedDiscs(folder);
        Assert.Equal((1999, "123"), (Assert.Single(discs.All()).Year, discs.All()[0].Barcode));
        Assert.Equal("Other", Assert.Single(discs.Wanted()).Album);
        Assert.Equal(9, new TitleBook(new OwnedTitles(folder).All(), [], new TitleNotes(folder)).Of(new OwnedTitles(folder).All()[0]).Rating);
        Assert.Equal("Person A", Assert.Single(new Belongings(folder).Loans()).Who);
        Assert.NotNull(new ShelfPhotos(folder, null).PathOf(Assert.Single(new DiscDetails(folder).All()).Photo));
        Assert.Equal(("Heat", 1995, "vhs"), (Assert.Single(new OwnedTitles(folder).All()).Title, new OwnedTitles(folder).All()[0].Year, new OwnedTitles(folder).All()[0].Format));
        Assert.Equal(("album", "al-1", "Album", "Band"), Assert.Single(new TruckList(folder).All()) is var pick ? (pick.Kind, pick.Id, pick.Name, pick.Artist) : default);
        var night = new Diary(folder);
        Assert.Equal("Band", Assert.Single(night.Events()).Name);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(night.PicturePath(Assert.Single(night.Events()[0].Pictures))!));
        var places = new WatchList(folder);
        Assert.True(new WatchBook(new OwnedTitles(folder).All(), places).Of(new OwnedTitles(folder).All()[0]).At("s1e1")!.Watched);
        Assert.Equal((1, 1), (new PlayHistory(Path.Combine(folder, "plays.jsonl")).Heard()(library[0]).Plays, new AirStore(folder).Stations.Count));
        Assert.Equal(1.5, Assert.Single(new AirStore(folder).Shows).Speed);
        Assert.Equal(33, new AirStore(folder).Progress("https://pod.example/feed", new Episode("e1", "Ep", "", null, 60))!.Seconds);
        using (var followed = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "watchlist.json"))))
            Assert.Equal("Failed", Assert.Single(followed.RootElement.EnumerateArray()).GetProperty("Songs").GetProperty("v1").GetProperty("State").GetString());

        // a second time there is nothing left to do, and it does not take the way back away
        var after = Files(folder);
        Assert.All(BackupRestore.Preview(Backup.Open(file), folder, library), r => Assert.True(r is { New: 0, Different: 0 }, r.ToString()));
        Assert.Equal("Nothing on this PC had to change.", Restore(folder, library, file));
        Assert.Equal(after, Files(folder));

        Assert.True(BackupRestore.CanUndo(folder));
        BackupRestore.StageUndo(folder);
        Assert.Equal("The restore was taken back on this PC.", BackupRestore.RunPending(folder, library));
        Assert.False(BackupRestore.CanUndo(folder));
        settings = AppSettings.Load(Path.Combine(folder, "settings.json"));
        Assert.Equal(before["settings.json"], JsonSerializer.Serialize(settings));
        Assert.Empty(new OwnedDiscs(folder).All());
        Assert.Empty(new OwnedDiscs(folder).Wanted());
        Assert.Empty(new TruckList(folder).All());
        Assert.Empty(new Mixtapes(folder).All);
        Assert.Empty(new AirStore(folder).Shows);
        Assert.Empty(Files(folder).Keys.Where(f => f.StartsWith("tapes") || f.StartsWith("remixes") || f.StartsWith("lyrics-timed")));
        Assert.Equal(0, new PlayHistory(Path.Combine(folder, "plays.jsonl")).Heard()(library[0]).Plays);
        Assert.Null(BackupRestore.RunPending(folder, library)); // done once
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatIsHereButDifferentIsReplacedOnlyWhenAsked(bool useBackup)
    {
        var from = Full();
        var file = Make(from).Save(At("out"));
        // the same PC later: other values for the same things, and things of its own
        var (folder, library) = (from.Folder, from.Library);
        var marks = new LocalMarks(Path.Combine(folder, "taste.json"));
        marks.Set(library[1].Id, Mark.Disliked);
        var smart = new SmartPlaylists(Path.Combine(folder, "smart-playlists.json"));
        smart.Put(smart.All[0] with { Name = "Renamed" });
        smart.Put(new SmartPlaylist { Id = "s2", Name = "Own" });
        var tapes = new Mixtapes(folder);
        Write(Path.Combine(folder, "tapes", "tape-t1-new.jpg"), "newer");
        tapes.Put(tapes.All[0] with { Name = "Drive 2", Picture = "tape-t1-new.jpg" }); // drops the old picture
        Assert.False(File.Exists(Path.Combine(folder, "tapes", "tape-t1-own.jpg")));
        File.WriteAllText(Path.Combine(folder, "lyrics-timed", "abc.lrc"), HandLyrics.Mark + "\n[00:02.00]Later");
        var before = Files(folder);

        var rows = BackupRestore.Preview(Backup.Open(file), folder, library);
        foreach (var kind in new[] { "likes", "smart", "tapes", "lyrics" })
            Assert.Equal((0, 1), rows.Where(r => r.Kind == kind).Select(r => (r.New, r.Different)).Single());
        Restore(folder, library, file, useBackup);
        Assert.Equal(useBackup ? Mark.Liked : Mark.Disliked, new LocalMarks(Path.Combine(folder, "taste.json")).Of(library[1].Id));
        Assert.Equal(useBackup ? ["Best", "Own"] : ["Renamed", "Own"], new SmartPlaylists(Path.Combine(folder, "smart-playlists.json")).All.Select(s => s.Name));
        Assert.Equal(useBackup ? "Drive" : "Drive 2", new Mixtapes(folder).All[0].Name);
        if (!useBackup)
        {
            Assert.Equal(before, Files(folder));
            return;
        }
        Assert.Equal("own", File.ReadAllText(Path.Combine(folder, "tapes", new Mixtapes(folder).All[0].Picture!)));
        // the app drops the picture no tape uses; undo still has it. A list changed since then is left as it is now
        File.Delete(Path.Combine(folder, "tapes", "tape-t1-new.jpg"));
        smart = new SmartPlaylists(Path.Combine(folder, "smart-playlists.json"));
        smart.Put(smart.All[0] with { MinPlays = 9 });
        BackupRestore.StageUndo(folder);
        Assert.Equal("The restore was taken back on this PC. 1 changed since then, so it stays as it is.", BackupRestore.RunPending(folder, library));
        Assert.Equal(9, new SmartPlaylists(Path.Combine(folder, "smart-playlists.json")).All[0].MinPlays);
        Assert.Equal("Drive 2", new Mixtapes(folder).All[0].Name);
        Assert.Equal("newer", File.ReadAllText(Path.Combine(folder, "tapes", "tape-t1-new.jpg")));
        Assert.Equal(Mark.Disliked, new LocalMarks(Path.Combine(folder, "taste.json")).Of(library[1].Id));
        Assert.EndsWith("Later", File.ReadAllText(Path.Combine(folder, "lyrics-timed", "abc.lrc")));
    }

    [Fact]
    public void ADiscTakenOffSinceComesBackAndAnUndoneRestoreTakesItOffAgain()
    {
        var from = Full();
        var file = Make(from).Save(At("out"));
        new OwnedDiscs(from.Folder).Remove(new OwnedDisc("cd", "Band", "Album"));
        Assert.Empty(new OwnedDiscs(from.Folder).All());
        Restore(from.Folder, from.Library, file);
        Assert.Single(new OwnedDiscs(from.Folder).All());
        BackupRestore.StageUndo(from.Folder);
        BackupRestore.RunPending(from.Folder, from.Library);
        Assert.Empty(new OwnedDiscs(from.Folder).All());
    }

    [Fact]
    public void ATruckPickTakenOffSinceComesBack_AndUndoTakesOnlyThatOffAgain()
    {
        var from = Full();
        var file = Make(from).Save(At("out"));
        var truck = new TruckList(from.Folder);
        truck.Remove(truck.All()[0]);
        Restore(from.Folder, from.Library, file);
        Assert.Equal("al-1", Assert.Single(new TruckList(from.Folder).All()).Id);
        new TruckList(from.Folder).Add("playlist", "pl-2", "Later");
        BackupRestore.StageUndo(from.Folder);
        Assert.Equal("The restore was taken back on this PC.", BackupRestore.RunPending(from.Folder, from.Library));
        Assert.Equal("pl-2", Assert.Single(new TruckList(from.Folder).All()).Id);

        // on an empty PC the restored file goes away line by line, and what was picked later stays
        var (folder, library) = Fresh();
        Restore(folder, library, file);
        new TruckList(folder).Add("playlist", "pl-2", "Later");
        BackupRestore.StageUndo(folder);
        BackupRestore.RunPending(folder, library);
        Assert.Equal("pl-2", Assert.Single(new TruckList(folder).All()).Id);
    }

    [Fact]
    public void SongsThatAreNotHereAreCountedAndFoundOnceTheyAre()
    {
        var file = Make(Full()).Save(At("out"));
        var (folder, library) = Fresh();
        var row = BackupRestore.Preview(Backup.Open(file), folder, []).Single(r => r.Kind == "likes");
        Assert.Equal((0, 4), (row.New, row.NotFound));
        Restore(folder, [], file);
        Assert.False(new LocalStars(Path.Combine(folder, "local-stars.json")).Contains(library[0].Id));
        Assert.Equal(library[0].Id, new Mixtapes(folder).All[0].SideA[0].Id); // points at where the song will be
        Restore(folder, library, file);
        Assert.True(new LocalStars(Path.Combine(folder, "local-stars.json")).Contains(library[0].Id));
        Assert.Single(new Mixtapes(folder).All);
    }

    [Fact]
    public void RestoredPlaysCountOnceAndAreNotSharedTwice()
    {
        var synced = Directory.CreateDirectory(At("synced")).FullName;
        var from = Full();
        PlayHistory Open(string folder)
        {
            var history = new PlayHistory(Path.Combine(folder, "plays.jsonl"));
            history.Share(new HistoryFiles(synced, Path.Combine(folder, "device-id.txt")));
            history.Flush();
            return history;
        }
        Open(from.Folder); // the old PC's file is still in the synced folder
        var file = Make(from).Save(At("out"));
        var (folder, library) = Fresh();
        Restore(folder, library, file);
        Assert.Equal(1, Open(folder).Heard()(library[0]).Plays);
        string Own() => File.ReadAllText(new HistoryFiles(synced, Path.Combine(folder, "device-id.txt")).OwnFile);
        Assert.DoesNotContain("1700000000000", Own());
        File.Delete(new HistoryFiles(synced, Path.Combine(from.Folder, "device-id.txt")).OwnFile);
        Assert.Equal(1, Open(folder).Heard()(library[0]).Plays);
        Assert.Contains("1700000000000", Own()); // the old file is gone, so this PC shares them now
    }

    [Fact]
    public void ACutOffRestoreIsFinishedAtTheNextStartAndAFailedOneChangesNothing()
    {
        var file = Make(Full()).Save(At("out"));
        var (folder, library) = Fresh();
        Restore(folder, library, file);
        var done = Files(folder);

        // as if the power went after the first file: the rest is still to be put in place
        var (other, _) = Fresh("other");
        BackupRestore.Stage(other, file, new RestoreChoices([.. AllKinds], false));
        Directory.Move(Path.Combine(folder, "restore", "last"), Path.Combine(other, "restore", "work"));
        Assert.Contains("Mixtapes: 1", BackupRestore.RunPending(other, library));
        Assert.Equal(done.Keys, Files(other).Keys);
        Assert.True(BackupRestore.CanUndo(other));
        Assert.Null(BackupRestore.RunPending(other, library));

        var (third, _) = Fresh("third");
        var before = Files(third);
        BackupRestore.Stage(third, file, new RestoreChoices([.. AllKinds], false));
        Directory.CreateDirectory(Path.Combine(third, "watchlist.json")); // a file that cannot be put in place
        Assert.StartsWith("The restore did not work, and nothing on this PC was changed", BackupRestore.RunPending(third, library));
        Assert.Equal(before, Files(third));
        Assert.Null(BackupRestore.RunPending(third, library)); // and it is not tried at every start
    }

    [Fact]
    public void ARestoreThatStillWaitsCanBeDropped_AndNothingAtTheStartThrows()
    {
        var file = Make(Full()).Save(At("out"));
        var (folder, library) = Fresh();
        var before = Files(folder);
        BackupRestore.Stage(folder, file, new RestoreChoices([.. AllKinds], false));
        Assert.True(BackupRestore.CanUndo(folder));
        BackupRestore.StageUndo(folder);
        Assert.False(BackupRestore.HasPending(folder));
        Assert.Null(BackupRestore.RunPending(folder, library));
        Assert.Equal(before, Files(folder));

        // a file that turned into something else since: the undo says so, and does not wait to fail at every start
        Restore(folder, library, file);
        File.WriteAllText(Path.Combine(folder, "mixtapes.json"), "{}");
        BackupRestore.StageUndo(folder);
        Assert.StartsWith("The restore could not be taken back completely", BackupRestore.RunPending(folder, library));
        Assert.False(BackupRestore.HasPending(folder));
    }
    private string Zip(params (string Name, string Text)[] entries)
    {
        var path = At(Guid.NewGuid() + ".discusbackup");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
            using (var writer = new StreamWriter(zip.CreateEntry(name).Open()))
                writer.Write(text);
        return path;
    }

    private const string Head = """{"type":"discus-backup","version":1,"app":"discus","device":"x","name":"Phone","createdAt":1}""";

    [Fact]
    public void AHostileFileCannotReachOutsideItsPlaces()
    {
        var file = Zip(("backup.json", Head), ("tapes/../../evil.jpg", "x"), ("lyrics/..\\evil.lrc", HandLyrics.Mark), ("lyrics/C:evil.lrc", HandLyrics.Mark), ("settings.json", "x"), ("tapes/a.exe", "x"),
            ("likes.json", """{"device":{"hearted":[{"title":"X","file":"../../evil.mp3"},{"title":"Y","file":"C:/Windows/win.ini"},{"artist":"no title"},7]}}"""),
            ("made.json", """{"smartPlaylists":[{"id":"ok","name":"Fine"},{"name":"no id"}],"mixtapes":[{"id":"../x","name":"Bad","minutes":60,"sideA":[],"sideB":[]},{"id":"m","name":"Good","minutes":60,"color":"javascript","cover":"../../a.jpg","sideA":[{"title":"Z","file":"../z.mp3"}],"sideB":[]}],"transitions":[{"from":{"title":"A"},"to":{"title":"B"},"outAt":-4,"inAt":0,"length":3}]}"""),
            ("remixes.json", """{"remixes":[{"name":"../evil","clips":[]},{"name":"ok","clips":[{"song":{"title":"A"},"lane":99,"start":-1,"in":0,"length":2}]}]}"""),
            ("air.json", """{"stations":[{"name":"File","url":"file:///c:/x"},{"name":"Web","url":"http://ok.example/"}]}"""),
            ("disctop.json", """{"ServerUrl":"https://evil","MusicFolder":"C:\\","EqSaved":null,"CrossfadeSeconds":"seven","DeckFinish":"black","Mode":99}"""));
        Assert.Equal(["air.json", "backup.json", "disctop.json", "likes.json", "made.json", "remixes.json"], Backup.Open(file).Names.Order());
        var (folder, library) = Fresh();
        Restore(folder, library, file);
        Assert.Empty(Directory.GetFiles(_dir, "evil*", SearchOption.AllDirectories));
        Assert.False(File.Exists(Path.Combine(folder, "local-stars.json")));
        Assert.Equal("Fine", Assert.Single(new SmartPlaylists(Path.Combine(folder, "smart-playlists.json")).All).Name);
        var tape = Assert.Single(new Mixtapes(folder).All);
        Assert.Equal((null, "", Customise.Accents[1].Hex), (tape.Cover, tape.SideA[0].Id, tape.Color));
        Assert.False(File.Exists(Path.Combine(folder, "transitions.json")));
        Assert.Equal("ok.discusmix", Path.GetFileName(Assert.Single(Directory.GetFiles(Path.Combine(folder, "remixes")))));
        Assert.Equal("Web", Assert.Single(new AirStore(folder).Stations).Name);
        var settings = AppSettings.Load(Path.Combine(folder, "settings.json"));
        Assert.Equal(("https://mine", "black", 0), (settings.ServerUrl, settings.DeckFinish, settings.CrossfadeSeconds));
        Assert.EndsWith("new-music", settings.MusicFolder);
    }

    [Fact]
    public void OnlyABackupOfThisVersionAndAFairSizeIsOpened()
    {
        Assert.Equal("This backup was made by a newer version. Update Disctop first.", Assert.Throws<IOException>(() => Backup.Open(Zip(("backup.json", Head.Replace("\"version\":1", "\"version\":2"))))).Message);
        Assert.Throws<IOException>(() => Backup.Open(Zip(("likes.json", "{}"))));
        Write(At("text.discusbackup"), "not a zip");
        Assert.Throws<IOException>(() => Backup.Open(At("text.discusbackup")));
        var big = At("big.discusbackup");
        using (var zip = ZipFile.Open(big, ZipArchiveMode.Create))
        using (var to = zip.CreateEntry("likes.json", CompressionLevel.Fastest).Open())
            for (var i = 0; i < 65; i++)
                to.Write(new byte[1 << 20]);
        Assert.Equal("This file is too large to be a backup.", Assert.Throws<IOException>(() => Backup.Open(big)).Message);
    }

    [Theory]
    [InlineData("https://pod.example/feed.xml", false)]
    [InlineData("https://pod.example/show/550e8400-e29b-41d4-a716-446655440000", false)]
    [InlineData("https://pod.example/a-very-long-but-plain-name-of-a-show", false)]
    [InlineData("https://pod.example/feed?id=12", false)]
    [InlineData("https://name:pass@pod.example/feed", true)]
    [InlineData("https://pod.example/feed?KEY=1", true)]
    [InlineData("https://pod.example/feed?x=ab12cd34ef56gh78ij90", true)]
    [InlineData("https://pod.example/ab12cd34ef56gh78ij90/feed", true)]
    public void PrivateLinksAreKnown(string url, bool isPrivate)
    {
        var folder = At(Guid.NewGuid().ToString());
        Json(Path.Combine(folder, "radio.json"), new[] { new Station("S", url) });
        var backup = Backup.Make(folder, new AppSettings(), [], null, null, DateTimeOffset.UtcNow);
        Assert.Equal(isPrivate ? 1 : 0, backup.Info.LeftOut!.Count);
    }
}

/// <summary>Needs the mock server, like the other server tests: on port 5216, or where DISCUS_MOCK_URL says.</summary>
[Collection("MockStars")]
public sealed class BackupServerTests : IDisposable
{
    private static readonly string Url = Environment.GetEnvironmentVariable("DISCUS_MOCK_URL") ?? "http://localhost:5216";
    private static readonly string[] Both = [ServerRestore.MarksKind, ServerRestore.PlaylistsKind];
    private readonly string _dir = Directory.CreateTempSubdirectory("backup-server-").FullName;
    private readonly SubsonicClient _client = new(new HttpClient(), new SubsonicCredentials { ServerUrl = Url, Username = "test", Password = "test" });

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private Backup Saved(ServerState state) => Backup.Open(Backup.Make(_dir, new AppSettings(), [], state, null, DateTimeOffset.UtcNow).Save(Path.Combine(_dir, "out")));

    private static BackupSong Song(string title, string artist, string? id = null, double seconds = 0) => new(title, artist, DurationSec: seconds, TrackId: id);

    private async Task<List<string>> SongsOf(string name) =>
        (await _client.GetPlaylistTracksAsync((await _client.GetPlaylistsAsync()).Single(p => p.Name == name).Id)).Select(t => t.Id).ToList();

    private async Task DropAsync(params string[] names)
    {
        foreach (var p in (await _client.GetPlaylistsAsync()).Where(p => names.Contains(p.Name)))
            await _client.DeletePlaylistAsync(p.Id);
    }

    [Fact]
    public async Task ARestoreAddsWhatIsMissingAndUndoTakesBackOnlyThat()
    {
        var (kept, made) = ("Backup kept " + Guid.NewGuid(), "Backup made " + Guid.NewGuid());
        var stars = (await _client.GetStarredSongsAsync()).Select(t => t.Id).ToHashSet();
        try
        {
            // sg-1 has a heart already, sg-2 has none; the ids of another server lead nowhere, so those are found by their names
            var state = new ServerState(new BackupMarks([Song("Mock Song One", "Test Artist", "sg-1"), Song("Mock Song Two", "Test Artist", "elsewhere-9", 6)],
                [Song("Mock Song One", "Test Artist", "sg-1"), Song("Third Song", "Second Artist", "sg-1", 3)], [Song("Not There", "Nobody", "nope")], null,
                [new BackupAlbum("Second Artist", "Second Album")], ["Second Artist", "Nobody"]),
                [
                    new BackupPlaylist(kept, [Song("Mock Song One", "Test Artist", "sg-1"), Song("Mock Song Two", "Test Artist", "sg-2"), Song("Mock Song One", "Test Artist", "sg-1")]),
                    new BackupPlaylist(made, [Song("Third Song", "Second Artist", "sg-3"), Song("Mock Song One", "Test Artist", "sg-1"), Song("Gone", "Nobody", "nope")]),
                ]);
            await _client.CreatePlaylistAsync(kept, ["sg-3", "sg-1"]);
            var backup = Saved(state);

            var plan = await ServerRestore.PlanAsync(backup, _client);
            Assert.Equal(["sg-2"], plan.Hearts);
            Assert.Equal(["sg-3"], plan.Likes); // sg-1 has a heart, which stands in for a like
            Assert.Equal((0, 1, 1), (plan.Dislikes.Count, plan.Albums.Count, plan.Artists.Count));
            Assert.Equal((2, 1), (plan.MarksNotFound, plan.PlaylistSongsNotFound));
            Assert.Equal(["sg-2", "sg-1"], plan.Playlists.Single(p => p.Name == kept).Add);
            Assert.Null(plan.Playlists.Single(p => p.Name == made).Id);
            Assert.Equal(["sg-3", "sg-1"], await SongsOf(kept)); // looking changes nothing
            Assert.False(ServerRestore.CanUndo(_dir));

            Assert.Contains("Playlists: 1 made, 1 filled up", await ServerRestore.ApplyAsync(plan, Both, _client, Url, _dir));
            Assert.Equal(["sg-3", "sg-1", "sg-2", "sg-1"], await SongsOf(kept));
            Assert.Equal(["sg-3", "sg-1"], await SongsOf(made));
            Assert.Equal(["sg-3"], await SongsOf(LibraryService.LikesList));
            Assert.Contains(await _client.GetStarredSongsAsync(), t => t.Id == "sg-2");

            // again: nothing to do
            var again = await ServerRestore.PlanAsync(backup, _client);
            Assert.Equal((0, 0), (again.Marks, again.Playlists.Count));

            Assert.True(ServerRestore.CanUndo(_dir));
            await Assert.ThrowsAsync<SyncException>(() => ServerRestore.UndoAsync(_client, "http://another", _dir));
            await ServerRestore.UndoAsync(_client, Url, _dir);
            Assert.Equal(["sg-3", "sg-1"], await SongsOf(kept));
            Assert.DoesNotContain(await _client.GetPlaylistsAsync(), p => p.Name == made);
            Assert.True(stars.SetEquals((await _client.GetStarredSongsAsync()).Select(t => t.Id)));
            Assert.DoesNotContain(await _client.GetArtistsAsync(), a => a.Starred && a.Name == "Second Artist");
            Assert.False(ServerRestore.CanUndo(_dir));
        }
        finally
        {
            await DropAsync(kept, made, LibraryService.LikesList);
            foreach (var t in (await _client.GetStarredSongsAsync()).Where(t => !stars.Contains(t.Id)))
                await _client.UnstarAsync(t.Id);
        }
    }

    [Fact]
    public async Task PlaylistsThatChangedOrShareANameAreLeftAlone()
    {
        var (twice, changed, made) = ("Twice " + Guid.NewGuid(), "Changed " + Guid.NewGuid(), "Made " + Guid.NewGuid());
        BackupPlaylist List(string name) => new(name, [Song("Mock Song Two", "Test Artist", "sg-2")]);
        try
        {
            await _client.CreatePlaylistAsync(twice, ["sg-1"]);
            await _client.CreatePlaylistAsync(twice, ["sg-1"]);
            var id = await _client.CreatePlaylistAsync(changed, ["sg-1"]);
            var plan = await ServerRestore.PlanAsync(Saved(new ServerState(new BackupMarks([], [], []), [List(twice), List(changed), List(made)])), _client);
            Assert.Contains("2 playlists with this name", Assert.Single(plan.Skipped));
            await _client.AddToPlaylistAsync(id!, "sg-3");
            var said = await ServerRestore.ApplyAsync(plan, Both, _client, Url, _dir);
            Assert.Contains($"{changed}: changed on the server since you looked", said);
            Assert.Equal(["sg-1", "sg-3"], await SongsOf(changed));

            // a playlist that was made and then used stays
            await _client.AddToPlaylistAsync((await _client.GetPlaylistsAsync()).Single(p => p.Name == made).Id, "sg-1");
            Assert.Contains("changed since then, so it stays", await ServerRestore.UndoAsync(_client, Url, _dir));
            Assert.Equal(["sg-2", "sg-1"], await SongsOf(made));
        }
        finally
        {
            await DropAsync(twice, changed, made);
        }
    }

    [Fact]
    public async Task WhatIsReadFromTheServerIsWhatIsThere()
    {
        var name = "Read " + Guid.NewGuid();
        await _client.CreatePlaylistAsync(name, ["sg-3", "sg-1", "sg-3"]);
        try
        {
            var state = await ServerState.ReadAsync(_client);
            Assert.Equal(["sg-3", "sg-1", "sg-3"], state.Playlists.Single(p => p.Name == name).Songs.Select(s => s.TrackId));
            Assert.Contains(state.Marks.Hearted!, s => s.TrackId == "sg-1");
            Assert.DoesNotContain(Url, JsonSerializer.Serialize(state));
        }
        finally
        {
            await DropAsync(name);
        }
        var away = new SubsonicClient(new HttpClient(), new SubsonicCredentials { ServerUrl = "http://localhost:1", Username = "test", Password = "test" });
        await Assert.ThrowsAnyAsync<Exception>(() => ServerState.ReadAsync(away)); // never an empty answer
    }
}
