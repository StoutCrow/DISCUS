using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>A song as a backup names it (docs/backup.md): never by a full path, and never with a server address.</summary>
public sealed record BackupSong(string Title, string? Artist = null, string? Album = null, double DurationSec = 0,
    string? TrackId = null, string? Mbid = null, string? File = null)
{
    public static BackupSong Of(QueueStore.Entry e, string? musicFolder) => new(e.Title, e.Artist, e.Album, Math.Round(e.Seconds),
        e.Local || e.Id.Length == 0 ? null : e.Id, e.Mbid, e.Local ? Under(musicFolder, e.Id) : null);

    /// <summary>A path as it lies under the music folder, with "/"; null for one outside it.</summary>
    internal static string? Under(string? folder, string path)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(path))
            return null;
        var relative = Path.GetRelativePath(folder, path);
        return Path.IsPathRooted(relative) || relative.Split('\\', '/')[0] == ".." ? null : relative.Replace('\\', '/');
    }
}

public sealed record BackupRating(BackupSong Song, int Rating);

public sealed record BackupMarks(List<BackupSong>? Hearted, List<BackupSong>? Liked, List<BackupSong>? Disliked,
    List<BackupRating>? Ratings = null, List<BackupAlbum>? Albums = null, List<string>? Artists = null);

public sealed record BackupAlbum(string? Artist, string Album);

public sealed record BackupLikes(BackupMarks? Device, BackupMarks? Server);

public sealed record BackupPlaylist(string Name, List<BackupSong> Songs);

public sealed record BackupPlaylists(List<BackupPlaylist> Playlists);

public sealed record BackupTransition(BackupSong From, BackupSong To, double OutAt, double InAt, double Length, bool Always);

public sealed record BackupTape(string Id, string Name, string? Note, int Minutes, string? Color, string? Cover, long ChangedAt,
    List<BackupSong> SideA, List<BackupSong> SideB, TapeCover Look = default, string? Picture = null);

public sealed record BackupMade(string Type, int Version, string Device, string Name, List<BackupTransition>? Transitions,
    List<SmartPlaylist>? SmartPlaylists, List<BackupTape>? Mixtapes, List<BackupOwnPlaylist>? Playlists = null);

/// <summary>A playlist made on this PC without a server (<see cref="OwnPlaylists"/>).</summary>
public sealed record BackupOwnPlaylist(string Id, string Name, long ChangedAt, List<BackupSong> Songs);

public sealed record BackupClip(BackupSong Song, int Lane, double Start, double In, double Length, double Volume = 1, double FadeIn = 0, double FadeOut = 0,
    double Speed = 1, int Pitch = 0, bool KeepPitch = false);

public sealed record BackupRemix(string Name, List<BackupClip> Clips, List<TrackSettings>? Tracks = null);

public sealed record BackupRemixes(List<BackupRemix> Remixes);

public sealed record BackupShow(string Feed, string Title, string? Author = null, string? Art = null, double Speed = 1);

public sealed record BackupProgress(string Feed, string Episode, double Seconds, bool Played);

public sealed record BackupAir(List<Station>? Stations, List<BackupShow>? Shows, List<BackupProgress>? Progress);

public sealed record BackupPlay(long StartedAt, long PlayedMs, string Title, string? Artist = null, string? Album = null, double DurationSec = 0,
    string? TrackId = null, string? Mbid = null, string? File = null);

public sealed record BackupInfo(string Type, int Version, string App, string Device, string Name, long CreatedAt,
    List<string>? NotSaved = null, List<string>? LeftOut = null);

/// <summary>A backup file: what the person made and chose, without music and without logins (docs/backup.md).</summary>
public sealed partial class Backup
{
    public const string Extension = ".discusbackup";
    private const long MostOfOne = 64L << 20, MostOfAll = 512L << 20, MostOfPictures = 256L << 20;
    private const int MostEntries = 20_000;

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>The settings a backup holds. Everything else in <see cref="AppSettings"/> is in <see cref="SettingsLeftOut"/>; a
    /// test fails for a setting that is in neither, so a new one never gets in unseen.</summary>
    public static readonly IReadOnlySet<string> SettingsSaved = new HashSet<string>
    {
        nameof(AppSettings.Mode), nameof(AppSettings.CrossfadeSeconds), nameof(AppSettings.EvenVolume), nameof(AppSettings.EqEnabled),
        nameof(AppSettings.EqGains), nameof(AppSettings.EqSaved),
        nameof(AppSettings.Scrobble), nameof(AppSettings.Repeat), nameof(AppSettings.Shuffle), nameof(AppSettings.PlayLocalFirst),
        nameof(AppSettings.AlbumOrder), nameof(AppSettings.SongOrder), nameof(AppSettings.VersionChoices), nameof(AppSettings.SplitSongs), nameof(AppSettings.VisualizerOn), nameof(AppSettings.Visualizer), nameof(AppSettings.Reactivity), nameof(AppSettings.CoverStyle),
        nameof(AppSettings.VisualizerAutoCycle), nameof(AppSettings.ScreenVisual), nameof(AppSettings.IconColor), nameof(AppSettings.AccentColor),
        nameof(AppSettings.DeckFinish), nameof(AppSettings.RecordColour), nameof(AppSettings.HiddenSidebar), nameof(AppSettings.HiddenTabs),
        nameof(AppSettings.OpenGroups), nameof(AppSettings.QueuePaneOpen), nameof(AppSettings.AlbumsAsList), nameof(AppSettings.AlbumsAsDiscs), nameof(AppSettings.ReducedEffects),
        nameof(AppSettings.Lyrics), nameof(AppSettings.ArtistLookup), nameof(AppSettings.LinerNotes), nameof(AppSettings.OfflineLimitMb),
        nameof(AppSettings.OnlineLyrics), nameof(AppSettings.LyricsRunPaused), nameof(AppSettings.KeepPlaying), nameof(AppSettings.AnalogMode),
        nameof(AppSettings.StandbyMinutes), nameof(AppSettings.StandbyLook), nameof(AppSettings.StandbyClock), nameof(AppSettings.ScreenDetails),
        nameof(AppSettings.ScreenLyrics), nameof(AppSettings.ScreenQuality), nameof(AppSettings.ScreenNext), nameof(AppSettings.ScrollSpeed),
        nameof(AppSettings.HoverHints), nameof(AppSettings.EraDependentAnalog), nameof(AppSettings.ArtistIntentMode), nameof(AppSettings.AutoUpdateFromGitHub),
        nameof(AppSettings.ShelfStickers), nameof(AppSettings.WornSleeves), nameof(AppSettings.CaseSounds), nameof(AppSettings.TapeStatic),
        nameof(AppSettings.EveningShelves),
    };

    /// <summary>Logins, pairing, networks, and what only means something on this PC.</summary>
    public static readonly IReadOnlySet<string> SettingsLeftOut = new HashSet<string>
    {
        nameof(AppSettings.ServerUrl), nameof(AppSettings.Username), nameof(AppSettings.SyncServerUrl), nameof(AppSettings.SyncUsername),
        nameof(AppSettings.SpotifyClientId), nameof(AppSettings.ShareSteamGames), nameof(AppSettings.FlickEnabled), nameof(AppSettings.RemoteEnabled), nameof(AppSettings.FlickSharedNetworks), nameof(AppSettings.HandoffSeen),
        nameof(AppSettings.OutputDevice), nameof(AppSettings.Speakers), nameof(AppSettings.RoomTrims), nameof(AppSettings.RecentSearches), nameof(AppSettings.MusicFolder), nameof(AppSettings.Other),
        nameof(AppSettings.HistoryFolder), nameof(AppSettings.AudiobookFolder), nameof(AppSettings.BackupFolder), nameof(AppSettings.MiniLeft), nameof(AppSettings.MiniTop), nameof(AppSettings.TourSeen),
    };

    private readonly Dictionary<string, byte[]> _entries = new(StringComparer.Ordinal);

    private Backup()
    {
    }

    public BackupInfo Info { get; private set; } = null!;

    public IEnumerable<string> Names => _entries.Keys;

    public bool Has(string name) => _entries.ContainsKey(name);

    internal byte[]? Bytes(string? name) => name is not null && _entries.TryGetValue(name, out var bytes) ? bytes : null;

    private string? Text(string name) => Bytes(name) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    private readonly Dictionary<string, object?> _parsed = [];

    /// <summary>An entry of JSON; null when the backup does not have it or it is damaged.</summary>
    internal T? Get<T>(string name) where T : class
    {
        if (_parsed.TryGetValue(name, out var known))
            return known as T;
        T? value = null;
        try
        {
            if (Text(name) is { } text)
                value = JsonSerializer.Deserialize<T>(text, Json);
        }
        catch (JsonException)
        {
        }
        _parsed[name] = value;
        return value;
    }

    /// <summary>The usable items of a list in an entry of JSON: one that lacks what it needs is skipped, not the whole list. Null when
    /// the backup does not have the list.</summary>
    internal List<T>? Items<T>(string name, params string[] path) where T : class
    {
        try
        {
            var node = Text(name) is { } text ? JsonNode.Parse(text) : null;
            foreach (var step in path)
                node = (node as JsonObject)?[step];
            return (node as JsonArray)?.Select(item =>
            {
                try
                {
                    return item.Deserialize<T>(Json);
                }
                catch (JsonException)
                {
                    return null;
                }
            }).OfType<T>().ToList();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal JsonObject? Object(string name)
    {
        try
        {
            return Text(name) is { } text ? JsonNode.Parse(text) as JsonObject : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The lines after the header of a .jsonl entry; null when it is not there or is another kind of file.</summary>
    internal List<T>? Lines<T>(string name, string type) where T : class
    {
        if (Text(name)?.Split('\n') is not { } lines || Line<BackupInfo>(lines[0]) is not { Version: 1 } head || head.Type != type)
            return null;
        return lines.Skip(1).Select(Line<T>).OfType<T>().ToList();
    }

    private static T? Line<T>(string line) where T : class
    {
        try
        {
            return string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<T>(line, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ---- making one ----

    /// <summary>Collects everything in a settings folder. Reads only. What cannot be read is named in the backup, and never
    /// saved as if there were none.</summary>
    /// <param name="server">What the server holds, or null with <paramref name="serverMissing"/> saying why.</param>
    public static Backup Make(string folder, AppSettings settings, IReadOnlyList<Track> library, ServerState? server, string? serverMissing,
        DateTimeOffset now)
    {
        var backup = new Backup();
        List<string> notSaved = [], leftOut = [];
        var device = HistoryFiles.DeviceId(Path.Combine(folder, "device-id.txt"));
        var music = settings.MusicFolder;
        BackupSong Song(QueueStore.Entry e) => BackupSong.Of(e, music);
        T? Read<T>(string file, string what) where T : class, new()
        {
            if (ReadFile<T>(Path.Combine(folder, file), out var value))
                return value;
            notSaved.Add($"{what}: the file could not be read");
            return null;
        }

        // likes on this PC are kept by path: the library says which song that is
        var byPath = library.GroupBy(t => t.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        BackupSong At(string path) => byPath.TryGetValue(path, out var t) ? Song(QueueStore.Entry.From(t))
            : new BackupSong(Path.GetFileNameWithoutExtension(path), File: BackupSong.Under(music, path));
        var stars = Read<List<string>>("local-stars.json", "Favorites on this PC");
        var marks = Read<Dictionary<string, string>>("taste.json", "Likes on this PC");
        var ratings = Read<Dictionary<string, int>>("local-ratings.json", "Ratings on this PC");
        backup.Put("likes.json", new BackupLikes(
            stars is null && marks is null && ratings is null ? null : new BackupMarks(stars?.Select(At).ToList(),
                marks?.Where(m => m.Value == "like").Select(m => At(m.Key)).ToList(), marks?.Where(m => m.Value == "dislike").Select(m => At(m.Key)).ToList(),
                ratings?.Select(r => new BackupRating(At(r.Key), r.Value)).ToList()),
            server?.Marks));
        if (server is not null)
            backup.Put("playlists.json", new BackupPlaylists(server.Playlists));
        else if (serverMissing is not null)
            notSaved.Add($"Playlists and favorites on the server: {serverMissing}");

        var transitions = Read<List<Transition>>("transitions.json", "Transitions");
        var smart = Read<List<SmartPlaylist>>("smart-playlists.json", "Smart playlists");
        var tapes = Read<List<Mixtape>>("mixtapes.json", "Mixtapes");
        var own = Read<List<OwnPlaylist>>("playlists.json", "Playlists on this PC");
        backup.Put("made.json", new BackupMade("discus-made", 1, device, "PC",
            transitions?.Where(t => t is { From: not null, To: not null })
                .Select(t => new BackupTransition(Song(t.From), Song(t.To), t.OutAt, t.InAt, t.Length, t.Always)).ToList(),
            smart, tapes?.Where(t => t is { SideA: not null, SideB: not null }).Select(t => Tape(t, music)).ToList(),
            own is { Count: > 0 } ? own.Where(l => l is { Songs: not null }).Select(l => Own(l, music)).ToList() : null));
        foreach (var name in (tapes ?? []).SelectMany(t => new[] { t.Cover, t.Picture }).OfType<string>().Distinct())
            if (Plain(name, ".jpg", ".png"))
                backup.PutFile($"tapes/{name}", Path.Combine(folder, "tapes", name), "A mixtape picture", notSaved);

        // which side of a record each song is on, as the person marked it
        if (Read<Dictionary<string, DiscStore.Kept>>("disc-songs.json", "Record sides") is { Count: > 0 } sides)
            backup.Put("disc-songs.json", sides);

        if (Read<Dictionary<string, PhotoEdit>>("photo-filters.json", "Photo filters") is { Count: > 0 } filters)
            backup.Put("photo-filters.json", filters);

        var remixes = new List<BackupRemix>();
        foreach (var file in Files(Path.Combine(folder, "remixes"), "*" + RemixFile.Extension))
            if (RemixFile.Load(file) is { } clips)
                remixes.Add(Remix(Path.GetFileNameWithoutExtension(file), clips, music, RemixFile.Tracks(file)));
            else
                notSaved.Add($"Remix {Path.GetFileNameWithoutExtension(file)}: the file could not be read");
        backup.Put("remixes.json", new BackupRemixes(remixes));

        foreach (var file in Files(Path.Combine(folder, "lyrics-timed"), "*.lrc"))
            backup.PutFile($"lyrics/{Path.GetFileName(file)}", file, "Timed lyrics", notSaved);

        try
        {
            var (discs, wishes, codes, waiting) = new OwnedDiscs(folder, settings.HistoryFolder).Export();
            backup.PutText("discs.jsonl", discs);
            backup.PutText("wishes.jsonl", wishes);
            backup.PutText("barcodes.jsonl", codes);
            if (waiting > 0)
                notSaved.Add($"{waiting} older owned marks: open Disc collection once, then back up again");
        }
        catch (IOException)
        {
            notSaved.Add("Owned discs and wish list: the file could not be read");
        }

        try
        {
            backup.PutText("titles.jsonl", new OwnedTitles(folder, settings.HistoryFolder).Export());
        }
        catch (IOException)
        {
            notSaved.Add("Movies and games: the file could not be read");
        }

        try
        {
            var titles = new OwnedTitles(folder, settings.HistoryFolder).All().Select(t => t.Photo);
            var details = new DiscDetails(folder, settings.HistoryFolder);
            backup.PutText("disc-details.jsonl", details.Export());
            var photos = new ShelfPhotos(folder, settings.HistoryFolder);
            foreach (var photo in titles.Concat(details.All().SelectMany(d => new[] { d.Photo, d.RunoutPhoto }.Concat(d.BookletPages ?? []))).OfType<string>().Distinct())
                if (photos.PathOf(photo) is { } path)
                    backup.PutFile($"shelf-photos/{photo}", path, "A photo of something on a shelf", notSaved);
        }
        catch (IOException)
        {
            notSaved.Add("Details of your discs and your own photos: a file could not be read");
        }

        try
        {
            backup.PutText("title-notes.jsonl", new TitleNotes(folder, settings.HistoryFolder).Export());
        }
        catch (IOException)
        {
            notSaved.Add("Ratings and play times of movies and games: the file could not be read");
        }

        try
        {
            backup.PutText("watch.jsonl", new WatchList(folder, settings.HistoryFolder, recover: false).Export());
        }
        catch (IOException)
        {
            notSaved.Add("Places in movies and shows: the file could not be read");
        }

        try
        {
            backup.PutText("belongings.jsonl", new Belongings(folder, settings.HistoryFolder).Export());
        }
        catch (IOException)
        {
            notSaved.Add("Loans and prices paid: the file could not be read");
        }

        try
        {
            var diary = new Diary(folder, settings.HistoryFolder);
            backup.PutText("diary.jsonl", diary.Export());
            var left = MostOfPictures; // or the backup would be too large to open again
            var tooMany = 0;
            foreach (var picture in diary.Events().SelectMany(e => e.Pictures))
                if (diary.PicturePath(picture) is not { } path)
                    notSaved.Add("A picture of a concert or event: it has not arrived on this PC");
                else if (new FileInfo(path).Length is var size && size <= left)
                {
                    left -= size;
                    backup.PutFile($"diary-pictures/{picture.Picture}", path, "A picture of a concert or event", notSaved);
                }
                else
                    tooMany++;
            if (tooMany > 0)
                notSaved.Add($"Pictures of concerts and events: {tooMany} did not fit");
        }
        catch (IOException)
        {
            notSaved.Add("Concerts and events: the file could not be read");
        }

        try
        {
            var links = new MediaLinks(folder).All;
            if (links.Count > 0)
                backup.PutText("media-links.json", JsonSerializer.Serialize(links));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            notSaved.Add("Linked photos, videos and books: the file could not be read");
        }

        try
        {
            backup.PutText("truck.jsonl", new TruckList(folder, settings.HistoryFolder).Export());
        }
        catch (IOException)
        {
            notSaved.Add("Truck list: the file could not be read");
        }

        if (ReadPlays(Path.Combine(folder, "plays.jsonl")) is { } plays)
        {
            var text = new StringBuilder(JsonSerializer.Serialize(new { type = "discus-history", version = 1, device, name = "PC" }, Json)).Append('\n');
            foreach (var p in plays.Values)
            {
                var s = Song(p.Song);
                text.Append(JsonSerializer.Serialize(new BackupPlay(p.StartedAt, p.PlayedMs, s.Title, s.Artist, s.Album, s.DurationSec, s.TrackId, s.Mbid, s.File), Json)).Append('\n');
            }
            backup.PutText("history.jsonl", text.ToString());
        }
        else
            notSaved.Add("Listening history: the file could not be read");

        var stations = Read<List<Station>>("radio.json", "Radio stations");
        var shows = Read<List<Show>>("podcasts.json", "Podcasts");
        var progress = Read<Dictionary<string, EpisodeProgress>>("podcast-progress.json", "Podcast places");
        string? Public(string? url) => url is null || IsPrivate(url) ? null : url;
        leftOut.AddRange((stations ?? []).Where(s => IsPrivate(s.Url)).Select(s => $"Radio station: {s.Name}"));
        leftOut.AddRange((shows ?? []).Where(s => IsPrivate(s.Feed)).Select(s => $"Podcast: {s.Title}"));
        backup.Put("air.json", new BackupAir(
            stations?.Where(s => !IsPrivate(s.Url)).Select(s => s with { Art = Public(s.Art) }).ToList(),
            shows?.Where(s => !IsPrivate(s.Feed)).Select(s => new BackupShow(s.Feed, s.Title, s.Author, Public(s.Art), s.Speed)).ToList(),
            progress?.Select(p => (Key: p.Key.Split('\n', 2), p.Value)).Where(p => p.Key.Length == 2 && !IsPrivate(p.Key[0]) && !IsPrivate(p.Key[1]))
                .Select(p => new BackupProgress(p.Key[0], p.Key[1], p.Value.Seconds, p.Value.Played)).ToList()));

        try
        {
            var file = Path.Combine(folder, "watchlist.json");
            var followed = File.Exists(file) ? Followed(File.ReadAllText(file)) : [];
            foreach (var p in followed)
            {
                p["LastResult"] = ""; // what went wrong here can name folders of this PC
                foreach (var song in p["Songs"]!.AsObject().Select(s => s.Value).OfType<JsonObject>())
                    song["Reason"] = null;
            }
            backup.Put("followed.json", followed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            notSaved.Add("Followed playlists: the file could not be read");
        }

        var all = JsonSerializer.SerializeToNode(settings)!.AsObject();
        backup.PutText("disctop.json", new JsonObject(all.Where(p => SettingsSaved.Contains(p.Key)).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))).ToJsonString());

        backup.Info = new BackupInfo("discus-backup", 1, "disctop", device, "PC", now.ToUnixTimeMilliseconds(), notSaved, leftOut);
        backup.Put("backup.json", backup.Info);
        return backup;
    }

    internal static BackupTape Tape(Mixtape t, string? music) => new(t.Id, t.Name, t.Note, t.Minutes, t.Color, t.Cover, t.ChangedAt,
        t.SideA.Select(e => BackupSong.Of(e, music)).ToList(), t.SideB.Select(e => BackupSong.Of(e, music)).ToList(), t.Look, t.Picture);

    internal static BackupOwnPlaylist Own(OwnPlaylist l, string? music) =>
        new(l.Id, l.Name, l.ChangedAt, l.Songs.Select(e => BackupSong.Of(e, music)).ToList());

    public static BackupRemix Remix(string name, IEnumerable<Clip> clips, string? music, TrackSettings[]? tracks = null) => new(name,
        clips.Select(c => new BackupClip(BackupSong.Of(c.Song, music), c.Lane, c.Start, c.In, c.Length, c.Volume, c.FadeIn, c.FadeOut, c.Speed, c.Pitch, c.KeepPitch)).ToList(),
        tracks is not null && tracks.Any(t => t != new TrackSettings()) ? [.. tracks] : null);

    /// <summary>False when the file is there but cannot be read or is damaged; a file that is not there is an empty one.</summary>
    internal static bool ReadFile<T>(string path, out T? value) where T : class, new()
    {
        value = null;
        try
        {
            value = File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) ?? new T() : new T();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    /// <summary>This PC's plays by start time; null when the file is there but cannot be read.</summary>
    internal static SortedDictionary<long, PlayHistory.Play>? ReadPlays(string path)
    {
        var plays = new SortedDictionary<long, PlayHistory.Play>();
        try
        {
            if (File.Exists(path))
                foreach (var line in File.ReadLines(path))
                    try
                    {
                        if (JsonSerializer.Deserialize<PlayHistory.Play>(line) is { Song.Title: not null, StartedAt: > 0 } play)
                            plays[play.StartedAt] = play; // written twice: the last one counts
                    }
                    catch (JsonException) // a line cut short by a crash
                    {
                    }
            return plays;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static IEnumerable<string> Files(string folder, string pattern) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, pattern).Order(StringComparer.OrdinalIgnoreCase) : [];

    /// <summary>The Get music add-on's followed playlists. The app does not know their insides, so a backup keeps them with or without it.</summary>
    internal static List<JsonObject> Followed(string text) =>
        [.. (JsonSerializer.Deserialize<List<JsonObject?>>(text) ?? []).OfType<JsonObject>().Where(p => FollowedId(p).Length > 0 && p["Songs"] is JsonObject)];

    internal static string FollowedId(JsonObject p) => p["Id"] is JsonValue id && id.TryGetValue(out string? text) ? text : "";

    private void Put<T>(string name, T value, JsonSerializerOptions? json = null) => PutText(name, JsonSerializer.Serialize(value, json ?? Json));

    private void PutText(string name, string text) => _entries[name] = Encoding.UTF8.GetBytes(text);

    private void PutFile(string name, string path, string what, List<string> notSaved)
    {
        try
        {
            _entries[name] = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            notSaved.Add($"{what}: the file could not be read");
        }
    }

    private static readonly HashSet<string> SecretFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "auth", "token", "key", "apikey", "api_key", "access_token", "sig", "signature", "secret", "password", "pass", "uuid",
    };

    /// <summary>An address that looks as if it lets only this person in (a paid podcast's feed).</summary>
    internal static bool IsPrivate(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var url))
            return false;
        if (url.UserInfo.Length > 0)
            return true;
        static bool Coded(string s) => CodedWord().Matches(s).Any(m => m.Value.Any(char.IsAsciiDigit) && m.Value.Any(char.IsAsciiLetter));
        foreach (var field in url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            if (field.Split('=', 2) is var pair && (SecretFields.Contains(pair[0]) || pair.Length == 2 && Coded(Uri.UnescapeDataString(pair[1]))))
                return true;
        return url.AbsolutePath.Split('/').Any(part => !Guid.TryParse(part, out _) && Coded(part));
    }

    [GeneratedRegex("[A-Za-z0-9_=-]{20,}")]
    private static partial Regex CodedWord();

    /// <summary>Writes the backup to a folder and returns the file. Whole or not at all.</summary>
    public string Save(string folder)
    {
        Directory.CreateDirectory(folder);
        var name = $"Disctop {DateTimeOffset.FromUnixTimeMilliseconds(Info.CreatedAt).LocalDateTime.ToString("yyyy-MM-dd HHmm", System.Globalization.CultureInfo.InvariantCulture)}";
        var path = Path.Combine(folder, name + Extension);
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(folder, $"{name} ({n}){Extension}");
        var temp = Path.Combine(folder, "~syncthing~backup.tmp"); // a name Syncthing leaves alone
        using (var zip = new ZipArchive(File.Create(temp), ZipArchiveMode.Create))
            foreach (var (entry, bytes) in _entries)
                using (var to = zip.CreateEntry(entry).Open())
                    to.Write(bytes);
        File.Move(temp, path);
        return path;
    }

    // ---- reading one ----

    internal static bool Plain(string name, params string[] endings) =>
        name.Length > 0 && name.IndexOfAny(['/', '\\', ':']) < 0 && !name.Contains("..") && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && endings.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    private static bool Known(string name) => name is "backup.json" or "likes.json" or "playlists.json" or "made.json" or "remixes.json" or "discs.jsonl" or "disc-details.jsonl" or "titles.jsonl" or "title-notes.jsonl" or "watch.jsonl" or "belongings.jsonl" or "diary.jsonl"
        or "media-links.json" or "wishes.jsonl" or "truck.jsonl" or "barcodes.jsonl" or "disc-songs.json" or "photo-filters.json" or "history.jsonl" or "air.json" or "followed.json" or "disctop.json"
        || name.StartsWith("tapes/", StringComparison.Ordinal) && Plain(name[6..], ".jpg", ".png")
        || name.StartsWith("lyrics/", StringComparison.Ordinal) && Plain(name[7..], ".lrc")
        || name.StartsWith("shelf-photos/", StringComparison.Ordinal) && Plain(name[13..], ".jpg")
        || name.StartsWith("diary-pictures/", StringComparison.Ordinal) && Plain(name[15..], ".jpg");

    /// <summary>Throws an IOException whose message is for the person when it is not a backup this version can read.</summary>
    public static Backup Open(string path)
    {
        var backup = new Backup();
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.Entries.Count > MostEntries)
                throw new IOException("This file is too large to be a backup.");
            var left = MostOfAll;
            foreach (var entry in zip.Entries.Where(e => Known(e.FullName)))
            {
                using var from = entry.Open();
                using var to = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = from.Read(buffer)) > 0) // counted here: the sizes in a zip can lie
                {
                    if (to.Length + read > MostOfOne || (left -= read) < 0)
                        throw new IOException("This file is too large to be a backup.");
                    to.Write(buffer, 0, read);
                }
                backup._entries[entry.FullName] = to.ToArray();
            }
        }
        catch (InvalidDataException)
        {
            throw new IOException("This file is damaged or is not a backup.");
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new IOException(ex.Message);
        }
        if (backup.Get<BackupInfo>("backup.json") is not { Type: "discus-backup" } info)
            throw new IOException("This file is damaged or is not a backup.");
        if (info.Version != 1)
            throw new IOException("This backup was made by a newer version. Update Disctop first.");
        backup.Info = info;
        return backup;
    }
}
