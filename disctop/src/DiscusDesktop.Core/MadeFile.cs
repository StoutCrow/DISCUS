using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

/// <summary>What was made on this PC, for the phone app to use: transitions, smart playlists and mixtapes in one file per
/// PC in DiscusEdits/made, the covers of the tapes in DiscusEdits/tapes (docs/mixtapes.md), finished remixes as songs in DiscusEdits/remixes. The phone only reads them. Songs are named the way
/// the shared history names them: no path, server address or login goes in.</summary>
public sealed class MadeFile
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private sealed record Song(string Title, string? Artist, string? Album, double DurationSec, string? TrackId, string? Mbid)
    {
        public static Song Of(QueueStore.Entry e) =>
            new(e.Title, e.Artist, e.Album, Math.Round(e.Seconds), e.Local ? null : e.Id, e.Mbid);
    }

    private sealed record Pair(Song From, Song To, double OutAt, double InAt, double Length, bool Always);

    private sealed record Tape(string Id, string Name, string Note, int Minutes, string Color, string? Cover, long ChangedAt,
        IEnumerable<Song> SideA, IEnumerable<Song> SideB);

    private sealed record Contents(string Type, int Version, string Device, string Name, IEnumerable<Pair> Transitions,
        IEnumerable<SmartPlaylist> SmartPlaylists, IEnumerable<Tape>? Mixtapes, IEnumerable<Playlist>? Playlists = null);

    private sealed record Playlist(string Id, string Name, long ChangedAt, IEnumerable<Song> Songs);

    private readonly string _root;
    private readonly string _device;

    /// <param name="root">The synced folder, chosen by the user. It is never created here.</param>
    /// <param name="deviceFile">Where this install's id is kept; the shared history uses the same.</param>
    public MadeFile(string root, string deviceFile)
    {
        _root = root;
        _device = HistoryFiles.DeviceId(deviceFile);
        OwnFile = Path.Combine(HistoryFiles.FolderIn(root, "made"), $"made-{_device}.json");
        Remixes = HistoryFiles.FolderIn(root, "remixes");
        Tapes = HistoryFiles.FolderIn(root, "tapes");
    }

    public string OwnFile { get; }

    public string Remixes { get; }

    /// <summary>The covers of the mixtapes.</summary>
    public string Tapes { get; }

    /// <summary>Writes this PC's file if it changed. False when it could not be written: the next change tries again.</summary>
    /// <param name="pictures">Where the covers of <paramref name="tapes"/> are on this PC.</param>
    public bool Write(IReadOnlyList<Transition> transitions, IReadOnlyList<SmartPlaylist> lists, IReadOnlyList<Mixtape> tapes, string pictures, IReadOnlyList<OwnPlaylist>? playlists = null)
    {
        try
        {
            if (!Directory.Exists(_root))
                return false;
            var known = File.Exists(OwnFile) ? File.ReadAllText(OwnFile) : null;
            if (known is null && transitions.Count + lists.Count + tapes.Count + (playlists?.Count ?? 0) == 0)
                return true; // nothing to tell the phone, and nothing to take back
            // the covers first, so that the file never names one that was not sent
            foreach (var cover in tapes.Select(t => t.Cover).OfType<string>())
                if (Path.Combine(pictures, cover) is var from && File.Exists(from) && !File.Exists(Path.Combine(Tapes, cover)))
                    Place(Path.Combine(Tapes, cover), temp => File.Copy(from, temp, overwrite: true));
            var text = JsonSerializer.Serialize(new Contents("discus-made", 1, _device, "PC",
                transitions.Select(t => new Pair(Song.Of(t.From), Song.Of(t.To), t.OutAt, t.InAt, t.Length, t.Always)), lists,
                tapes.Select(t => new Tape(t.Id, t.Name, t.Note, t.Minutes, t.Color, t.Cover, t.ChangedAt, t.SideA.Select(Song.Of), t.SideB.Select(Song.Of))),
                playlists?.Select(l => new Playlist(l.Id, l.Name, l.ChangedAt, l.Songs.Select(Song.Of)))), Json);
            if (text == known)
                return true;
            Place(OwnFile, temp => File.WriteAllText(temp, text));
            foreach (var old in CoversIn(known).Except(tapes.Select(t => t.Cover)))
                File.Delete(Path.Combine(Tapes, old!));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The covers this PC's file named before: only these are its own to delete.</summary>
    private static IEnumerable<string?> CoversIn(string? file)
    {
        try
        {
            return (file is null ? null : JsonSerializer.Deserialize<Contents>(file, Json)?.Mixtapes)?.Select(t => t.Cover)
                .Where(c => c is not null && c == Path.GetFileName(c)).ToList() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Where a remix of this name goes.</summary>
    public string RemixPath(string name) =>
        Path.Combine(Remixes, string.Join("_", name.Split(Path.GetInvalidFileNameChars())).Trim(' ', '.') + ".m4a");

    /// <summary>Names a finished remix and puts it where the phone finds it. <paramref name="song"/> stays where it is.
    /// Throws an IOException when that fails.</summary>
    public void AddRemix(string name, string song)
    {
        if (!Directory.Exists(_root))
            throw new IOException("the shared folder is not there right now.");
        using (var file = TagLib.File.Create(song))
        {
            file.Tag.Title = name;
            file.Tag.Performers = ["Disctop"];
            file.Tag.Album = "Remixes";
            file.Save();
        }
        Place(RemixPath(name), temp => File.Copy(song, temp, overwrite: true));
    }

    /// <summary>Whole or not at all, under a name Syncthing leaves alone until it is finished.</summary>
    private static void Place(string path, Action<string> write)
    {
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $"~syncthing~{Path.GetFileNameWithoutExtension(path)}.tmp");
        write(temp);
        File.Move(temp, path, overwrite: true);
    }
}
