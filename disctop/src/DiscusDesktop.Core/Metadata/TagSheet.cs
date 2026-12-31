using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TagLib;
using File = System.IO.File;

namespace DiscusDesktop.Core.Metadata;

public enum TagKind { Text, Number, Date, List, Flag }

/// <summary>One field of the editor. <see cref="Group"/> is the tab it is on.</summary>
public sealed record TagField(string Key, string Label, string Group, TagKind Kind = TagKind.Text);

/// <summary>Every field the editor knows, in the order it shows them.</summary>
public static class TagFields
{
    public const string Main = "Main", Credits = "Credits", More = "More";

    /// <summary>In front of the name of a tag the editor has no field for.</summary>
    public const string OtherPrefix = "x:";

    public static IReadOnlyList<TagField> All { get; } =
    [
        new("title", "Title", Main), new("artist", "Artist", Main), new("album", "Album", Main), new("albumartist", "Album artist", Main),
        new("track", "Track", Main, TagKind.Number), new("tracktotal", "of", Main, TagKind.Number),
        new("disc", "Disc", Main, TagKind.Number), new("disctotal", "of", Main, TagKind.Number),
        new("date", "Year or date", Main, TagKind.Date), new("genre", "Genre", Main, TagKind.List), new("comment", "Comment", Main),

        new("composer", "Composer", Credits, TagKind.List), new("lyricist", "Lyricist", Credits, TagKind.List),
        new("producer", "Producer", Credits, TagKind.List), new("performer", "Performers", Credits, TagKind.List),
        new("engineer", "Engineer", Credits, TagKind.List), new("mixer", "Mixer", Credits, TagKind.List),
        new("remixer", "Remixer", Credits), new("conductor", "Conductor", Credits),
        new("label", "Label", Credits), new("copyright", "Copyright", Credits),

        new("originaldate", "First released", More, TagKind.Date), new("compilation", "Compilation", More, TagKind.Flag),
        new("discsubtitle", "Disc title", More), new("grouping", "Grouping", More), new("work", "Work", More),
        new("bpm", "Tempo (BPM)", More, TagKind.Number), new("key", "Key", More), new("mood", "Mood", More, TagKind.List), new("language", "Language", More),
        new("isrc", "ISRC", More), new("catalognumber", "Catalog number", More), new("barcode", "Barcode", More),
        new("titlesort", "Sort title as", More), new("artistsort", "Sort artist as", More), new("albumsort", "Sort album as", More),
        new("albumartistsort", "Sort album artist as", More), new("composersort", "Sort composer as", More),
    ];

    /// <summary>The favorite and the rating belong to the app and the server, not to the file.</summary>
    public const string Favorite = "app:favorite", Rating = "app:rating";

    public static bool IsMark(string key) => key is Favorite or Rating;

    private static readonly Dictionary<string, TagField> ByKey = All.ToDictionary(f => f.Key);

    public static TagField? Find(string key) => ByKey.GetValueOrDefault(key);

    public static string LabelOf(string key) => key switch
    {
        "tracktotal" => "Tracks on the disc",
        "disctotal" => "Discs in the album",
        Favorite => "Favorite",
        Rating => "Rating",
        _ => ByKey.GetValueOrDefault(key)?.Label ?? (key.StartsWith(OtherPrefix, StringComparison.Ordinal) ? key[OtherPrefix.Length..] : key),
    };

    /// <summary>Ids and measurements: the server builds album and song ids from the first kind, and the second is not the user's to type.</summary>
    public static bool IsLocked(string key) => key.StartsWith(OtherPrefix, StringComparison.Ordinal)
        && Regex.IsMatch(key[OtherPrefix.Length..], @"^(musicbrainz|acoustid|replaygain|r128_|encod|itunnorm|itunsmpb|itunes_cddb|metadata_block)", RegexOptions.IgnoreCase);

    /// <summary>What is wrong with a typed value, or null.</summary>
    public static string? Problem(string key, string value) => value.Length == 0 ? null : ByKey.GetValueOrDefault(key)?.Kind switch
    {
        TagKind.Number => uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and < 100000 ? null : "Type a whole number.",
        TagKind.Date => IsDate(value) ? null : "Type a year (1997) or a date (1997-05-23).",
        _ => null,
    };

    private static bool IsDate(string value) =>
        Regex.Match(value, @"^(\d{4})(?:-(\d\d)(?:-(\d\d))?)?$") is { Success: true } m && m.Groups[1].Value != "0000"
        && DateTime.TryParseExact($"{m.Groups[1].Value}-{(m.Groups[2].Success ? m.Groups[2].Value : "01")}-{(m.Groups[3].Success ? m.Groups[3].Value : "01")}",
            "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}

/// <summary>A new cover, or null to take the cover out.</summary>
public sealed record CoverEdit(byte[]? Image);

/// <summary>Reads and writes every field of a song's file. A write is checked by reading it back: each changed field must hold what was
/// typed and every other field what it held before, or the file is refused.</summary>
public static class TagSheet
{
    private const string Itunes = "com.apple.iTunes";

    // fields TagLib# has no property for, with the ID3 frames other taggers keep them in
    private static readonly Dictionary<string, string[]> Custom = new()
    {
        ["lyricist"] = ["TEXT"], ["producer"] = [], ["performer"] = [], ["engineer"] = [], ["mixer"] = [],
        ["originaldate"] = ["TDOR", "TORY"], ["compilation"] = ["TCMP"], ["discsubtitle"] = ["TSST"], ["work"] = [], ["mood"] = ["TMOO"],
        ["language"] = ["TLAN"], ["catalognumber"] = [], ["barcode"] = [],
    };

    // FLAC, Ogg and Opus: the names each field goes by, the usual one first. TagLib# knows only some of them, and Opus fewer still
    private static readonly Dictionary<string, string[]> XiphNames = new()
    {
        ["remixer"] = ["REMIXER", "REMIXEDBY"], ["conductor"] = ["CONDUCTOR"], ["label"] = ["LABEL", "PUBLISHER", "ORGANIZATION"], ["copyright"] = ["COPYRIGHT"],
        ["grouping"] = ["GROUPING"], ["bpm"] = ["BPM", "TEMPO"], ["key"] = ["KEY", "INITIALKEY"], ["isrc"] = ["ISRC"], ["titlesort"] = ["TITLESORT"],
        ["artistsort"] = ["ARTISTSORT"], ["albumsort"] = ["ALBUMSORT"], ["albumartistsort"] = ["ALBUMARTISTSORT"], ["composersort"] = ["COMPOSERSORT"],
    };

    // Vorbis names that a field above already shows
    private static readonly HashSet<string> XiphKnown = new(StringComparer.OrdinalIgnoreCase)
    {
        "TITLE", "ARTIST", "ALBUM", "ALBUMARTIST", "ALBUM ARTIST", "ENSEMBLE", "TRACKNUMBER", "TRACKTOTAL", "TOTALTRACKS", "DISCNUMBER", "DISCTOTAL",
        "TOTALDISCS", "DATE", "YEAR", "GENRE", "COMMENT", "DESCRIPTION", "COMPOSER", "REMIXEDBY", "REMIXER", "CONDUCTOR", "ORGANIZATION", "LABEL", "PUBLISHER", "COPYRIGHT",
        "GROUPING", "TEMPO", "BPM", "INITIALKEY", "KEY", "ISRC", "TITLESORT", "ARTISTSORT", "ALBUMSORT", "ALBUMARTISTSORT", "COMPOSERSORT", "LYRICS", "UNSYNCEDLYRICS",
        "METADATA_BLOCK_PICTURE", "COVERART", "COVERARTMIME", "ENCODER",
    };

    /// <summary>Field key to value; a field the file lacks is left out. Tags with no field of their own come under "x:NAME".</summary>
    public static Dictionary<string, string> Read(string path)
    {
        using var file = TagLib.File.Create(path);
        return Read(file, path);
    }

    private static bool OldId3(TagLib.File file) => file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag { Version: < 4 };

    /// <summary>TagLib# splits an ID3 2.3 value at every slash, so there the parts are put back as they were.</summary>
    private static string Join(TagLib.File file, string[]? values) =>
        string.Join(OldId3(file) ? "/" : "; ", (values ?? []).Where(v => !string.IsNullOrEmpty(v)));

    private static string? OldFrame(TagLib.File file, string id) => file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag { Version: < 4 } id3
        && TagLib.Id3v2.TextInformationFrame.Get(id3, id, false)?.Text is { Length: > 0 } parts ? string.Join("/", parts) : null;

    private static Dictionary<string, string> Read(TagLib.File file, string path)
    {
        var tag = file.Tag;
        var all = new Dictionary<string, string>();
        void Add(string key, string? value)
        {
            if (value?.Trim('\0', ' ') is { Length: > 0 } text)
                all[key] = text;
        }
        static string? Number(uint n) => n == 0 ? null : n.ToString(CultureInfo.InvariantCulture);
        Add("title", tag.Title);
        Add("artist", Join(file, tag.Performers));
        Add("album", tag.Album);
        Add("albumartist", Join(file, tag.AlbumArtists));
        Add("track", Number(tag.Track));
        Add("tracktotal", Number(tag.TrackCount));
        Add("disc", Number(tag.Disc));
        Add("disctotal", Number(tag.DiscCount));
        Add("date", ReadDate(file, path));
        Add("genre", string.Join("; ", tag.Genres.Select(g => g?.Trim()).Where(g => !string.IsNullOrEmpty(g)))); // TagLib# splits these at ";" too
        Add("comment", tag.Comment);
        Add("composer", Join(file, tag.Composers));
        // two more that TagLib# cuts at a slash in ID3 2.3
        Add("remixer", OldFrame(file, "TPE4") ?? tag.RemixedBy);
        Add("conductor", OldFrame(file, "TPE3") ?? tag.Conductor);
        Add("label", tag.Publisher);
        Add("copyright", tag.Copyright);
        Add("grouping", tag.Grouping);
        Add("bpm", Number(tag.BeatsPerMinute));
        Add("key", tag.InitialKey);
        Add("isrc", tag.ISRC);
        Add("titlesort", tag.TitleSort);
        Add("artistsort", Join(file, tag.PerformersSort));
        Add("albumsort", tag.AlbumSort);
        Add("albumartistsort", Join(file, tag.AlbumArtistsSort));
        Add("composersort", Join(file, tag.ComposersSort));
        if (file.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment vorbis)
            foreach (var (key, names) in XiphNames)
                Add(key, names.Select(n => string.Join("; ", vorbis.GetField(n))).FirstOrDefault(v => v.Length > 0));
        foreach (var name in Custom.Keys)
            Add(name, string.Join("; ", GetCustom(file, name)));
        if (all.GetValueOrDefault("compilation") is { } flag)
        {
            if (flag is "0")
                all.Remove("compilation");
            else
                all["compilation"] = "1";
        }
        foreach (var (name, value) in Others(file))
            Add(TagFields.OtherPrefix + name, value);
        return all;
    }

    private static IEnumerable<(string Name, string Value)> Others(TagLib.File file)
    {
        if (file.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
            return xiph.Where(n => !XiphKnown.Contains(n) && !Custom.ContainsKey(n.ToLowerInvariant())).ToList()
                .Select(n => (n, string.Join("; ", xiph.GetField(n))));
        if (file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
            return id3.GetFrames<TagLib.Id3v2.UserTextInformationFrame>()
                .Where(f => !string.IsNullOrEmpty(f.Description) && !Custom.ContainsKey(f.Description.ToLowerInvariant()))
                .Select(f => (f.Description, string.Join("; ", f.Text))).DistinctBy(f => f.Description, StringComparer.OrdinalIgnoreCase).ToList();
        return [];
    }

    // ---- dates: kept to the letter, since TagLib# only knows the year ----

    private static string? ReadDate(TagLib.File file, string path)
    {
        if (file is TagLib.Mpeg4.File)
            return (file.GetTag(TagTypes.Apple) as TagLib.Mpeg4.AppleTag)?.GetText(Day).FirstOrDefault() ?? YearOf(file);
        if (file.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
            return xiph.GetFirstField("DATE") ?? xiph.GetFirstField("YEAR");
        if (file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag { Version: 3 } && file is TagLib.Mpeg.AudioFile)
        {
            var frames = SongInfoWriter.RawFrames(path, "TYER", "TDAT").ToDictionary(f => f.Id, f => Text(f.Data), StringComparer.Ordinal);
            if (!frames.TryGetValue("TYER", out var year) || year.Length == 0)
                return YearOf(file);
            // TDAT is day then month
            return year.Length == 4 && frames.GetValueOrDefault("TDAT") is { Length: 4 } d && TagFields.Problem("date", $"{year}-{d[2..]}-{d[..2]}") is null
                ? $"{year}-{d[2..]}-{d[..2]}" : year;
        }
        if (file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag { Version: > 3 } id3)
            return TagLib.Id3v2.TextInformationFrame.Get(id3, "TDRC", false)?.Text.FirstOrDefault() ?? YearOf(file);
        return YearOf(file);
    }

    private static string? YearOf(TagLib.File file) => file.Tag.Year > 0 ? file.Tag.Year.ToString(CultureInfo.InvariantCulture) : null;

    private static readonly ReadOnlyByteVector Day = new(0xA9, (byte)'d', (byte)'a', (byte)'y');

    private static string Text(byte[] frame) => frame.Length < 2 ? "" : (frame[0] switch
    {
        1 => Encoding.Unicode.GetString(frame, 1, frame.Length - 1),
        3 => Encoding.UTF8.GetString(frame, 1, frame.Length - 1),
        _ => Encoding.Latin1.GetString(frame, 1, frame.Length - 1),
    }).Trim('\0', '\uFEFF', ' ');

    private static void WriteDate(TagLib.File file, string value)
    {
        if (file is TagLib.Mpeg4.File)
        {
            var apple = (TagLib.Mpeg4.AppleTag)file.GetTag(TagTypes.Apple, true);
            apple.SetText(Day, value.Length == 0 ? null : value);
            return;
        }
        if (file.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
        {
            xiph.RemoveField("YEAR");
            xiph.RemoveField("DATE");
            if (value.Length > 0)
                xiph.SetField("DATE", value);
            return;
        }
        file.Tag.Year = value.Length == 0 ? 0 : uint.Parse(value[..4], CultureInfo.InvariantCulture);
        if (file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag { Version: > 3 } id3)
        {
            id3.RemoveFrames("TDRC");
            if (value.Length > 0)
                id3.AddFrame(new TagLib.Id3v2.TextInformationFrame("TDRC", StringType.Latin1) { Text = [value] });
        }
    }

    /// <summary>TagLib# rewrites ID3 2.3 dates and cuts its contributor list short when it saves, so an MP3 gets those frames back as they
    /// were, or the date as it was typed.</summary>
    private static void KeepFrames(TagLib.File file, string path, string? newDate)
    {
        if (file is not TagLib.Mpeg.AudioFile || file.GetTag(TagTypes.Id3v2) is not TagLib.Id3v2.Tag { Version: 3 } id3)
            return;
        var frames = SongInfoWriter.RawFrames(path, "TYER", "TDAT", "TIME", "IPLS");
        if (frames.Any(f => f.Id == "IPLS"))
            id3.RemoveFrames("IPLS");
        if (newDate is not null)
        {
            frames.RemoveAll(f => f.Id != "IPLS");
            if (newDate.Length > 0)
                frames.Add(("TYER", [0, .. Encoding.ASCII.GetBytes(newDate)]));
        }
        if (newDate is not null || frames.Any(f => f.Id != "IPLS"))
            id3.RemoveFrames("TDRC");
        foreach (var (id, data) in frames)
            id3.AddFrame(new TagLib.Id3v2.UnknownFrame(new ByteVector(Encoding.ASCII.GetBytes(id)), new ByteVector(data)));
    }

    // ---- fields kept as named text ----

    private static IEnumerable<string> GetCustom(TagLib.File file, string name)
    {
        string[] values = [];
        if (file is TagLib.Mpeg4.File)
            values = Dash(file, name) is { } text ? [text] : [];
        else if (file.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
            values = xiph.GetField(name.ToUpperInvariant());
        else if (file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
        {
            values = Txxx(id3, name).FirstOrDefault()?.Text ?? [];
            foreach (var frame in Custom.GetValueOrDefault(name, []))
                if (values.All(string.IsNullOrEmpty))
                    values = OldFrame(file, frame) is { } whole ? [whole] : TagLib.Id3v2.TextInformationFrame.Get(id3, frame, false)?.Text ?? [];
        }
        return values.Where(v => !string.IsNullOrEmpty(v));
    }

    internal static List<TagLib.Id3v2.UserTextInformationFrame> Txxx(TagLib.Id3v2.Tag id3, string name) =>
        id3.GetFrames<TagLib.Id3v2.UserTextInformationFrame>().Where(f => string.Equals(f.Description, name, StringComparison.OrdinalIgnoreCase)).ToList();

    private static string? Dash(TagLib.File file, string name) => file.GetTag(TagTypes.Apple) is TagLib.Mpeg4.AppleTag apple
        ? apple.GetDashBox(Itunes, name) ?? apple.GetDashBox(Itunes, name.ToUpperInvariant()) : null;

    /// <summary>TagLib# fails when it takes a named field out of an M4A it has read, so the field is left there with nothing in it.</summary>
    private static bool BlankDash(TagLib.File file, string[] names)
    {
        var found = false;
        if (file.GetTag(TagTypes.Apple) is TagLib.Mpeg4.AppleTag apple)
            foreach (var box in apple.OfType<TagLib.Mpeg4.AppleAnnotationBox>().Where(b => b.Children is not null))
                if (box.Children.OfType<TagLib.Mpeg4.AppleAdditionalInfoBox>().Any(i => names.Contains(i.Text, StringComparer.OrdinalIgnoreCase)))
                    foreach (var data in box.Children.OfType<TagLib.Mpeg4.AppleDataBox>())
                    {
                        data.Text = "";
                        found = true;
                    }
        return found;
    }

    private static void SetCustom(TagLib.File file, string name, string value)
    {
        if (value.Length == 0 && file is TagLib.Mpeg4.File)
            return; // nothing there to take out
        if (file is TagLib.Mpeg4.File)
        {
            var apple = (TagLib.Mpeg4.AppleTag)file.GetTag(TagTypes.Apple, true);
            var upper = apple.GetDashBox(Itunes, name.ToUpperInvariant()) is not null;
            apple.SetDashBox(Itunes, upper ? name.ToUpperInvariant() : name, value);
        }
        else if (file.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
        {
            if (value.Length == 0)
                xiph.RemoveField(name.ToUpperInvariant());
            else
                xiph.SetField(name.ToUpperInvariant(), IsList(name) ? Split(value) : [value]);
        }
        else if (file.GetTag(TagTypes.Id3v2, true) is TagLib.Id3v2.Tag id3)
        {
            // the name keeps the spelling the file has; the credits are spelled as SongInfoWriter always wrote them
            var old = Txxx(id3, name);
            var spelled = old.FirstOrDefault()?.Description ?? (IsList(name) || name == "originaldate" ? name : name.ToUpperInvariant());
            foreach (var frame in old)
                id3.RemoveFrame(frame);
            foreach (var frame in Custom.GetValueOrDefault(name, []))
                id3.RemoveFrames(frame);
            if (value.Length > 0 && name is "compilation" or "language")
                id3.AddFrame(new TagLib.Id3v2.TextInformationFrame(Custom[name][0], TagLib.Id3v2.Tag.DefaultEncoding) { Text = [value] });
            else if (value.Length > 0)
                id3.AddFrame(new TagLib.Id3v2.UserTextInformationFrame(spelled, TagLib.Id3v2.Tag.DefaultEncoding) { Text = [value] });
        }
        else
            throw new IOException($"This kind of file cannot hold {TagFields.LabelOf(name)}.");
    }

    private static bool IsList(string name) => TagFields.Find(name)?.Kind == TagKind.List;

    private static string[] Split(string value) => value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // ---- writing ----

    /// <summary>Changes the file itself: call it on a copy. An empty value takes the field out.</summary>
    /// <param name="noLyrics">Also takes out lyrics kept inside the file.</param>
    internal static void Write(string path, IReadOnlyDictionary<string, string> values, CoverEdit? cover, bool noLyrics)
    {
        var before = Read(path);
        TimeSpan length;
        int pictures;
        using (var file = TagLib.File.Create(path))
        {
            length = file.Properties?.Duration ?? TimeSpan.Zero;
            // a WAV starts with no tag that other apps read
            if (file is TagLib.Riff.File && file.GetTag(TagTypes.Id3v2) is null && file.GetTag(TagTypes.Id3v2, true) is TagLib.Id3v2.Tag made)
            {
                made.Version = 4;
                foreach (var (key, value) in before) // what its own tag held is seen through the new one
                    if (!values.ContainsKey(key))
                        Set(file, key, value);
            }
            foreach (var (key, value) in values)
                Set(file, key, value);
            if (cover is not null)
                SetCover(file, cover.Image);
            if (noLyrics)
            {
                file.Tag.Lyrics = null;
                if (file.GetTag(TagTypes.Id3v2) is TagLib.Id3v2.Tag id3)
                    id3.RemoveFrames("SYLT");
            }
            pictures = file.Tag.Pictures.Length;
            KeepFrames(file, path, values.TryGetValue("date", out var date) ? date : null);
            file.Save();
        }
        using var saved = TagLib.File.Create(path);
        var after = Read(saved, path);
        foreach (var key in before.Keys.Union(after.Keys).Union(values.Keys))
        {
            var expected = values.TryGetValue(key, out var typed) ? typed : before.GetValueOrDefault(key, "");
            if (!Same(key, expected, after.GetValueOrDefault(key, "")))
                throw new IOException(values.ContainsKey(key)
                    ? $"This kind of file cannot hold that {TagFields.LabelOf(key)}. Nothing was changed."
                    : $"Saving would have changed its {TagFields.LabelOf(key)} too. Nothing was changed.");
        }
        if (saved.Tag.Pictures.Length != pictures || Math.Abs(((saved.Properties?.Duration ?? TimeSpan.Zero) - length).TotalSeconds) > 0.5)
            throw new IOException("The saved copy did not match the song. Nothing was changed.");
    }

    private static bool Same(string key, string a, string b)
    {
        static string Plain(string s) => s.Replace("\r\n", "\n").Trim();
        if (key == "genre")
            return a.Split(['/', ';'], StringSplitOptions.TrimEntries).SequenceEqual(b.Split(['/', ';'], StringSplitOptions.TrimEntries));
        if (IsList(key))
            return Split(a).SequenceEqual(Split(b));
        return Plain(a) == Plain(b);
    }

    private static void Set(TagLib.File file, string key, string value)
    {
        var tag = file.Tag;
        var text = value.Length > 0 ? value : file is TagLib.Mpeg4.File ? "" : null; // null breaks its named fields
        if (XiphNames.TryGetValue(key, out var spelled) && file.GetTag(TagTypes.Xiph) is TagLib.Ogg.XiphComment xiph)
        {
            var name = spelled.FirstOrDefault(n => xiph.GetField(n).Length > 0) ?? spelled[0]; // as the file already spells it
            foreach (var other in spelled)
                xiph.RemoveField(other);
            if (value.Length > 0)
                xiph.SetField(name, [value]);
            return;
        }
        string[] one = value.Length == 0 ? [] : [value];
        // an ID3 2.3 list would be joined with "/", which the server reads as one name: as typed, it splits at ";"
        var many = OldId3(file) ? one : Split(value);
        if (value.Length == 0 && file is TagLib.Mpeg4.File && BlankDash(file, [key, .. XiphNames.GetValueOrDefault(key, [])]))
            return;
        uint Number() => value.Length == 0 ? 0 : uint.Parse(value, CultureInfo.InvariantCulture);
        switch (key)
        {
            case "title": tag.Title = text; break;
            case "artist": tag.Performers = one; break;
            case "album": tag.Album = text; break;
            case "albumartist": tag.AlbumArtists = one; break;
            case "track": tag.Track = Number(); break;
            case "tracktotal": tag.TrackCount = Number(); break;
            case "disc": tag.Disc = Number(); break;
            case "disctotal": tag.DiscCount = Number(); break;
            case "date": WriteDate(file, value); break;
            case "genre": tag.Genres = many; break;
            case "comment": tag.Comment = text; break;
            case "composer": tag.Composers = many; break;
            case "remixer": tag.RemixedBy = text; break;
            case "conductor": tag.Conductor = text; break;
            case "label": tag.Publisher = text; break;
            case "copyright": tag.Copyright = text; break;
            case "grouping": tag.Grouping = text; break;
            case "bpm": tag.BeatsPerMinute = Number(); break;
            case "key": tag.InitialKey = text; break;
            case "isrc": tag.ISRC = text; break;
            case "titlesort": tag.TitleSort = text; break;
            case "artistsort": tag.PerformersSort = one; break;
            case "albumsort": tag.AlbumSort = text; break;
            case "albumartistsort": tag.AlbumArtistsSort = one; break;
            case "composersort": tag.ComposersSort = one; break;
            default:
                if (TagFields.IsLocked(key))
                    throw new IOException($"{TagFields.LabelOf(key)} cannot be edited.");
                SetCustom(file, key.StartsWith(TagFields.OtherPrefix, StringComparison.Ordinal) ? key[TagFields.OtherPrefix.Length..] : key, value);
                break;
        }
    }

    private static void SetCover(TagLib.File file, byte[]? image)
    {
        // the first picture is the one shown; pictures of other kinds stay
        var others = file.Tag.Pictures.Skip(1).Where(p => p.Type != PictureType.FrontCover);
        file.Tag.Pictures = image is null ? [.. others] :
        [
            new Picture(new ByteVector(image)) { Type = PictureType.FrontCover, MimeType = image is [0x89, 0x50, ..] ? "image/png" : "image/jpeg" },
            .. others,
        ];
    }
}
