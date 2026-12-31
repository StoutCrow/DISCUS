using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

/// <summary>The listening history shared with the phone app through a synced folder (format version 1): one file per device in
/// DiscusEdits/history, a header line and then one JSON object per play. This PC writes only its own file. No server
/// address, user name or password ever goes in it.</summary>
public sealed class HistoryFiles
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record Header(string? Type, int Version, string? Device, string? Name);

    private sealed record Line(long StartedAt, long? PlayedMs, string? Title, string? Artist, string? Album, double? DurationSec,
        string? TrackId, string? Mbid);

    private readonly string _root;
    private readonly string _folder;
    private readonly string _device;
    private readonly Dictionary<string, List<PlayHistory.Play>> _others = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private Task _writing = Task.CompletedTask;
    private string? _written;

    /// <param name="root">The synced folder, chosen by the user. It is never created here.</param>
    /// <param name="deviceFile">Where this install's id is kept, beside the private history.</param>
    public HistoryFiles(string root, string deviceFile)
    {
        _root = root;
        _folder = FolderIn(root, "history");
        _device = DeviceId(deviceFile);
    }

    /// <summary>The folder <paramref name="name"/> of DiscusEdits, by the same rule as the phone app: the user may have picked
    /// the synced folder, DiscusEdits or the history folder in it.</summary>
    public static string FolderIn(string root, string name)
    {
        root = Path.TrimEndingDirectorySeparator(root);
        var picked = Path.GetFileName(root);
        return picked.Equals("history", StringComparison.OrdinalIgnoreCase)
            ? name == "history" ? root : Path.Combine(Path.GetDirectoryName(root) ?? root, name)
            : picked.Equals("DiscusEdits", StringComparison.OrdinalIgnoreCase) ? Path.Combine(root, name)
            : Path.Combine(root, "DiscusEdits", name);
    }

    internal static string DeviceId(string file)
    {
        try
        {
            if (File.Exists(file) && Guid.TryParse(File.ReadAllText(file).Trim(), out var known))
                return known.ToString();
            var made = Guid.NewGuid().ToString();
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, made);
            return made;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Guid.NewGuid().ToString();
        }
    }

    public string OwnFile => Path.Combine(_folder, $"history-{_device}.jsonl");

    /// <summary>The other devices' plays, as last read.</summary>
    public IEnumerable<PlayHistory.Play> Others => _others.Values.SelectMany(p => p);

    /// <summary>Writes this PC's file again, off the calling thread, one write at a time.</summary>
    public void Write(IReadOnlyList<PlayHistory.Play> plays)
    {
        var copy = plays.ToArray(); // the text is built off the calling thread too
        lock (_gate)
            _writing = _writing.ContinueWith(_ => Save(Text(copy)), TaskScheduler.Default);
    }

    private string Text(PlayHistory.Play[] plays)
    {
        var text = new StringBuilder(JsonSerializer.Serialize(new Header("discus-history", 1, _device, "PC"), Json)).Append('\n');
        foreach (var p in plays)
            text.Append(JsonSerializer.Serialize(new Line(p.StartedAt, p.PlayedMs, p.Song.Title, p.Song.Artist, p.Song.Album,
                Math.Round(p.Song.Seconds), p.Song.Local ? null : p.Song.Id, p.Song.Mbid), Json)).Append('\n');
        return text.ToString();
    }

    public void Flush()
    {
        lock (_gate)
            _writing.Wait(TimeSpan.FromSeconds(2));
    }

    private void Save(string content)
    {
        try
        {
            if (!Directory.Exists(_root) || (content == _written && File.Exists(OwnFile)))
                return;
            Directory.CreateDirectory(_folder);
            var temp = Path.Combine(_folder, $"~syncthing~history-{_device}.tmp"); // a name Syncthing leaves alone
            File.WriteAllText(temp, content);
            File.Move(temp, OwnFile, overwrite: true);
            _written = content;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the file is open elsewhere or the folder is away: the next play writes it all again
        }
    }

    /// <summary>Reads the other devices' files. A file that cannot be understood keeps what was read from it before; a file
    /// that is gone takes its plays with it.</summary>
    public void Read()
    {
        string[] files;
        try
        {
            if (!Directory.Exists(_folder))
                return;
            files = Directory.GetFiles(_folder, "history-*.jsonl");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }
        var theirs = files.Where(f => f.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(f).Contains("sync-conflict", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(f).Equals(Path.GetFileName(OwnFile), StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var gone in _others.Keys.Except(theirs, StringComparer.OrdinalIgnoreCase).ToList())
            _others.Remove(gone);
        foreach (var file in theirs)
            if (ReadOne(file) is { } plays)
                _others[file] = plays;
    }

    private List<PlayHistory.Play>? ReadOne(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            if (Parse<Header>(reader.ReadLine()) is not { Type: "discus-history", Version: 1 } header || header.Device == _device)
                return null;
            var plays = new Dictionary<long, PlayHistory.Play>();
            while (reader.ReadLine() is { } text)
            {
                if (Parse<Line>(text) is not { StartedAt: > 0, Title.Length: > 0 } l
                    || l.StartedAt > 253_000_000_000_000) // not a date
                    continue;
                var song = new QueueStore.Entry(l.TrackId ?? "", l.Title, l.Artist, l.Album, null, l.DurationSec ?? 0,
                    false, null, null, null, null, null, Mbid: l.Mbid);
                // start time 0 in memory marks a play of another device: it has no server here and nothing of it is sent
                plays[l.StartedAt] = new PlayHistory.Play(DateTimeOffset.FromUnixTimeMilliseconds(l.StartedAt).LocalDateTime, null, song,
                    0, Math.Max(0, l.PlayedMs ?? 0));
            }
            return plays.Values.ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static T? Parse<T>(string? line) where T : class
    {
        try
        {
            return line is null ? null : JsonSerializer.Deserialize<T>(line, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
