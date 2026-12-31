using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>A song played at an event (docs/diary.md).</summary>
public sealed record DiarySong(string Title, string? Artist = null, string? Album = null, string? Mbid = null,
    double? DurationSec = null, string? TrackId = null, bool? Encore = null)
{
    /// <summary>What a newer version wrote and this one does not know; it is kept.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? More { get; init; }
}

/// <summary>One line of the diary: an event, its songs or one of its pictures, told apart by <paramref name="What"/>.</summary>
public sealed record DiaryLine(string What, string Event, string? Kind = null, string? Title = null, string? Artist = null,
    string? Date = null, string? EndDate = null, string? Venue = null, string? City = null, string? Seat = null, string? Price = null,
    string? With = null, int? Rating = null, string? Notes = null, IReadOnlyList<DiarySong>? Songs = null, string? Picture = null,
    string? Role = null, string? Caption = null, string? From = null, long? AddedAt = null, long ChangedAt = 0, bool? Removed = null) : ISharedLine
{
    public const string EventLine = "event", SongsLine = "songs", PictureLine = "picture", Ticket = "ticket", Photo = "photo";

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? More { get; init; }

    [JsonIgnore]
    public string Key => What == PictureLine ? $"{What}|{Event}|{Picture}" : $"{What}|{Event}";
}

/// <summary>An event with its songs and pictures, all devices put together.</summary>
public sealed record DiaryEvent(DiaryLine Info, IReadOnlyList<DiarySong> Songs, IReadOnlyList<DiaryLine> Pictures)
{
    public string Id => Info.Event;
    public string Name => !string.IsNullOrWhiteSpace(Info.Title) ? Info.Title : Info.Artist ?? "";
}

/// <summary>Concerts and other events, shared with the phone app (docs/diary.md). Not for use from several threads.</summary>
public sealed partial class Diary(string settingsDir, string? sharedRoot = null)
    : SharedLines<DiaryLine>(settingsDir, sharedRoot, "diary.jsonl", "discus-diary", "diary-", "Your concerts and events")
{
    public static readonly IReadOnlyList<(string Word, string Name)> Kinds =
        [("concert", "Concert"), ("festival", "Festival"), ("show", "Show"), ("sport", "Sport"), ("other", "Other")];

    private readonly string _pictures = Path.Combine(settingsDir, "diary-pictures");
    private string? SharedPictures => SharedFolder is { } folder ? Path.Combine(folder, "pictures") : null;

    protected override string FolderName => "diary";

    // the name comes from another device and becomes part of a path
    [GeneratedRegex(@"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\.jpg\z")]
    private static partial Regex PictureName();

    protected override bool Good(DiaryLine l) => !string.IsNullOrWhiteSpace(l.Event) && l.What switch
    {
        DiaryLine.EventLine => l.Removed == true || !string.IsNullOrWhiteSpace(l.Title) || !string.IsNullOrWhiteSpace(l.Artist),
        DiaryLine.SongsLine => l.Songs?.All(s => !string.IsNullOrWhiteSpace(s?.Title)) ?? l.Removed == true,
        DiaryLine.PictureLine => l.Picture is { } name && PictureName().IsMatch(name),
        _ => false,
    };

    protected override IEnumerable<DiaryLine> Ordered(IEnumerable<DiaryLine> lines) =>
        lines.OrderBy(l => l.AddedAt ?? l.ChangedAt).ThenBy(l => l.Key, StringComparer.Ordinal);

    /// <summary>Newest first; those without a date last.</summary>
    public IReadOnlyList<DiaryEvent> Events()
    {
        var lines = Winners().Values.Where(l => l.Removed != true).ToList();
        var songs = lines.Where(l => l.What == DiaryLine.SongsLine).ToDictionary(l => l.Event, l => l.Songs ?? []);
        var pictures = lines.Where(l => l.What == DiaryLine.PictureLine).ToLookup(l => l.Event);
        return lines.Where(l => l.What == DiaryLine.EventLine)
            .OrderByDescending(l => l.Date ?? "", StringComparer.Ordinal).ThenByDescending(l => l.AddedAt ?? 0)
            .Select(l => new DiaryEvent(l, songs.GetValueOrDefault(l.Event) ?? [],
                pictures[l.Event].OrderBy(p => p.AddedAt ?? 0).ThenBy(p => p.Picture, StringComparer.Ordinal).ToList()))
            .ToList();
    }

    public DiaryEvent? Find(string id) => Events().FirstOrDefault(e => e.Id == id);

    /// <summary>Events whose saved setlist contains a song matching <paramref name="title"/> (and <paramref name="artist"/>
    /// when both the query and the event/song carry one), newest first.</summary>
    public IReadOnlyList<DiaryEvent> FindConcertsForSong(string? title, string? artist = null)
    {
        if (string.IsNullOrWhiteSpace(title))
            return [];
        var wantTitle = title.Trim();
        var wantArtist = string.IsNullOrWhiteSpace(artist) ? null : artist.Trim();
        return Events().Where(e => e.Songs.Any(s =>
        {
            if (!string.Equals(s.Title.Trim(), wantTitle, StringComparison.OrdinalIgnoreCase))
                return false;
            if (wantArtist is null)
                return true;
            var songArtist = !string.IsNullOrWhiteSpace(s.Artist) ? s.Artist : e.Info.Artist;
            return string.IsNullOrWhiteSpace(songArtist)
                || string.Equals(songArtist.Trim(), wantArtist, StringComparison.OrdinalIgnoreCase);
        })).ToList();
    }

    /// <summary>Saves what was typed about an event, new or not, when it differs from what is there. Throws an IOException when
    /// this PC's file cannot be read or written, like the other changes here.</summary>
    public void Put(DiaryLine info)
    {
        if (string.IsNullOrWhiteSpace(info.Event) || (info.Removed != true && string.IsNullOrWhiteSpace(info.Title) && string.IsNullOrWhiteSpace(info.Artist)))
            throw new ArgumentException("An event needs an id and a title or artist.", nameof(info));
        var before = Winners().GetValueOrDefault(info.Key);
        var now = info with
        {
            AddedAt = before?.AddedAt ?? info.AddedAt ?? Now(), ChangedAt = before?.ChangedAt ?? 0,
            More = before?.More, Removed = null,
        };
        if (before is not null && Same(before, now))
            return;
        Save([now with { ChangedAt = Later(before) }]);
    }

    public void SetSongs(string id, IReadOnlyList<DiarySong> songs)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("An event id is required.", nameof(id));
        songs = songs.Where(s => !string.IsNullOrWhiteSpace(s?.Title)).ToList();
        var before = Winners().GetValueOrDefault($"{DiaryLine.SongsLine}|{id}");
        var now = new DiaryLine(DiaryLine.SongsLine, id, Songs: songs, ChangedAt: before?.ChangedAt ?? 0) { More = before?.More };
        if (before is null ? songs.Count == 0 : Same(before, now))
            return;
        Save([now with { ChangedAt = Later(before) }]);
    }

    /// <param name="jpeg">The small copy to keep: already shrunk and without metadata.</param>
    public DiaryLine AddPicture(string id, byte[] jpeg, string role)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("An event id is required.", nameof(id));
        if (jpeg is not { Length: > 0 })
            throw new ArgumentException("Picture data cannot be empty.", nameof(jpeg));
        var name = $"{Guid.NewGuid():D}.jpg";
        Directory.CreateDirectory(_pictures);
        var path = Path.Combine(_pictures, name);
        File.WriteAllBytes(path, jpeg);
        var line = new DiaryLine(DiaryLine.PictureLine, id, Picture: name, Role: role, From: Device, AddedAt: Now(), ChangedAt: Now());
        try
        {
            Save([line]);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        Tidy();
        return line;
    }

    public void SetCaption(DiaryLine picture, string? caption)
    {
        var before = Winners().GetValueOrDefault(picture.Key);
        if (before is null || before.Removed == true || before.Caption == caption)
            return;
        Save([before with { Caption = caption, ChangedAt = Later(before) }]);
    }

    public void RemovePicture(DiaryLine picture)
    {
        if (Winners().GetValueOrDefault(picture.Key) is { } before)
            Save([before with { Removed = true, ChangedAt = Later(before) }]);
        Tidy();
    }

    /// <summary>The event and its pictures; the song list stays.</summary>
    public void Remove(string id)
    {
        var lines = Winners().Values.Where(l => l.Event == id && l.What != DiaryLine.SongsLine && l.Removed != true)
            .Select(l => l with { Removed = true, ChangedAt = Later(l) }).ToList();
        if (lines.Count > 0)
            Save(lines);
        Tidy();
    }

    /// <summary>The file of a picture, this PC's copy or the synced one; null while it has not arrived.</summary>
    public string? PicturePath(DiaryLine picture) => picture.Picture is { } name && PictureName().IsMatch(name)
        ? new[] { _pictures, SharedPictures }.OfType<string>().Select(f => Path.Combine(f, name)).FirstOrDefault(File.Exists)
        : null;

    /// <summary>Publishes this PC's pictures that the synced folder lacks, and deletes the files of those it made that were
    /// taken away. No other device's file is ever touched.</summary>
    public void Tidy()
    {
        var lines = Winners();
        foreach (var picture in lines.Values.Where(l => l.What == DiaryLine.PictureLine && l.From == Device))
        {
            var dead = picture.Removed == true || lines.GetValueOrDefault($"{DiaryLine.EventLine}|{picture.Event}")?.Removed == true;
            var name = picture.Picture!;
            var mine = Path.Combine(_pictures, name);
            var shared = SharedThere && SharedPictures is { } folder ? Path.Combine(folder, name) : null;
            try
            {
                if (dead)
                {
                    File.Delete(shared is not null && File.Exists(shared) ? shared : mine);
                    File.Delete(mine);
                }
                else if (shared is not null && !File.Exists(shared) && File.Exists(mine))
                {
                    Directory.CreateDirectory(SharedPictures!);
                    var temp = Path.Combine(SharedPictures!, $"~syncthing~{Path.GetFileNameWithoutExtension(name)}.tmp");
                    File.Copy(mine, temp, overwrite: true);
                    File.Move(temp, shared);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // the folder is away or the file open: done at the next change or look
            }
        }
    }

    internal int PutBack(IEnumerable<DiaryLine> lines, string? into) =>
        PutBack(lines, into, (here, l) => l with { Removed = null, ChangedAt = Later(here.GetValueOrDefault(l.Key)) });

    private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    private static long Later(DiaryLine? than) => Math.Max(Now(), (than?.ChangedAt ?? 0) + 1);

    private static bool Same(DiaryLine a, DiaryLine b) => JsonSerializer.Serialize(a, OwnedTitles.Json) == JsonSerializer.Serialize(b, OwnedTitles.Json);

    /// <summary>A typed date as it is saved: a year, a month or a day; also the day as this PC writes it. Null when it is none.</summary>
    public static string? ReadDate(string text)
    {
        text = text.Trim();
        var invariant = CultureInfo.InvariantCulture;
        foreach (var form in new[] { "yyyy-MM-dd", "yyyy-MM", "yyyy" })
            if (DateTime.TryParseExact(text, form, invariant, DateTimeStyles.None, out var d))
                return d.ToString(form, invariant);
        return DateTime.TryParseExact(text, CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern, CultureInfo.CurrentCulture,
            DateTimeStyles.None, out var day) ? day.ToString("yyyy-MM-dd", invariant) : null;
    }

    /// <summary>A saved date in words; one in another form is shown as written.</summary>
    public static string DateText(string? date) =>
        DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("d MMM yyyy", CultureInfo.CurrentCulture)
        : DateTime.TryParseExact(date, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m) ? m.ToString("MMM yyyy", CultureInfo.CurrentCulture)
        : date ?? "";

    /// <summary>The song of the library that was played, or null (docs/diary.md, "Matching songs to the library").</summary>
    public static Track? Match(DiarySong song, string? eventArtist, IEnumerable<Track> library)
    {
        var songs = library as IReadOnlyList<Track> ?? library.ToList();
        var title = OwnedTitle.Plain(song.Title);
        if (song.TrackId is { Length: > 0 } id && songs.FirstOrDefault(t => t.Id == id
                && t.Title.Trim().Equals(song.Title.Trim(), StringComparison.OrdinalIgnoreCase)) is { } picked)
            return picked;
        var by = string.IsNullOrWhiteSpace(song.Artist) ? eventArtist : song.Artist;
        if (string.IsNullOrWhiteSpace(by))
            return null;
        var artist = OwnedTitle.Plain(by);
        var same = songs.Where(t => OwnedTitle.Plain(t.Title) == title && OwnedTitle.Plain(t.Artist ?? "") == artist).ToList();
        return same.FirstOrDefault(t => !string.IsNullOrWhiteSpace(song.Album) && OwnedTitle.Plain(t.Album ?? "") == OwnedTitle.Plain(song.Album))
            ?? same.FirstOrDefault();
    }
}
