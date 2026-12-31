using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

/// <summary>One line of a file each device writes for the others (docs/owned-discs.md).</summary>
public interface ISharedLine
{
    /// <summary>Lines with the same key are about the same thing; the last changed one counts.</summary>
    string Key { get; }
    long ChangedAt { get; }
    bool? Removed { get; }
}

/// <summary>Lines this PC keeps beside its settings and publishes in the synced folder, put together with those of the other
/// devices. A device writes only its own file. Not for use from several threads.</summary>
public abstract class SharedLines<T> where T : class, ISharedLine
{
    internal sealed record Header(string? Type, int Version, string? Device, string? Name);

    private readonly string _own, _device, _type, _prefix, _what;
    private readonly string? _root;
    private readonly Dictionary<string, T> _mine = [];
    private readonly List<string> _kept = []; // own lines this version cannot use, written back as they were
    private readonly Dictionary<string, List<T>> _others = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _unreadable;

    /// <param name="settingsDir">Disctop's settings folder.</param>
    /// <param name="sharedRoot">The synced folder the user chose, or null. It is never created here.</param>
    protected SharedLines(string settingsDir, string? sharedRoot, string file, string type, string prefix, string what)
    {
        (_type, _prefix, _what) = (type, prefix, what);
        _own = Path.Combine(settingsDir, file);
        _root = string.IsNullOrWhiteSpace(sharedRoot) ? null : sharedRoot;
        _device = HistoryFiles.DeviceId(Path.Combine(settingsDir, "device-id.txt"));
        try
        {
            if (File.Exists(_own))
            {
                var lines = File.ReadAllLines(_own, Encoding.UTF8);
                var header = lines.Length > 0 ? Parse<Header>(lines[0]) : null;
                if (header is null)
                    File.Copy(_own, _own + ".bad", overwrite: true);
                // a newer version's file is not understood well enough to be written over
                _unreadable = header is { Version: > 1 };
                foreach (var line in lines.Skip(header is null ? 0 : 1).Where(l => !string.IsNullOrWhiteSpace(l)))
                    if (Usable(line) is { } known)
                        _mine[known.Key] = known;
                    else
                        _kept.Add(line);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _unreadable = true;
        }
        Read();
    }

    /// <summary>The folder of DiscusEdits the files are in.</summary>
    protected virtual string FolderName => "discs";

    /// <summary>Where they are in the synced folder; null when none is chosen.</summary>
    protected string? SharedFolder => _root is null ? null : HistoryFiles.FolderIn(_root, FolderName);

    /// <summary>The synced folder is there: it may be written to.</summary>
    protected bool SharedThere => Directory.Exists(_root);

    protected string Device => _device;

    /// <summary>Reads the other devices' files again. One that cannot be read keeps what was read before.</summary>
    public void Read()
    {
        if (SharedFolder is not { } folder)
            return;
        try
        {
            if (Directory.Exists(folder))
            {
                var theirs = Directory.GetFiles(folder, _prefix + "*.jsonl").Where(f => f.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFileName(f).Contains("sync-conflict", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFileName(f).Equals($"{_prefix}{_device}.jsonl", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var gone in _others.Keys.Except(theirs, StringComparer.OrdinalIgnoreCase).ToList())
                    _others.Remove(gone);
                foreach (var file in theirs)
                    ReadOther(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }
        Publish();
    }

    private void ReadOther(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            if (Parse<Header>(reader.ReadLine()) is not { Version: 1 } head || head.Type != _type)
                return;
            _others[file] = reader.ReadToEnd().Split('\n').Select(Usable).OfType<T>().ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // open elsewhere: what was read before still holds
        }
    }

    private T? Usable(string? line) => Parse<T>(line) is { } t && Good(t) ? t : null;

    /// <summary>Whether this version can use the line. One it cannot is kept as it is.</summary>
    protected abstract bool Good(T line);

    /// <summary>The order in the file.</summary>
    protected abstract IEnumerable<T> Ordered(IEnumerable<T> lines);

    private static TLine? Parse<TLine>(string? line) where TLine : class
    {
        try
        {
            return string.IsNullOrWhiteSpace(line) ? null : JsonSerializer.Deserialize<TLine>(line, OwnedTitles.Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The line that counts for each title: the last changed one; on a tie one that keeps it, then the larger device id.</summary>
    protected Dictionary<string, T> Winners() =>
        _others.SelectMany(f => f.Value.Select(t => (Line: t, File: Path.GetFileName(f.Key))))
            .Concat(_mine.Values.Select(t => (Line: t, File: $"{_prefix}{_device}.jsonl")))
            .GroupBy(x => x.Line.Key).ToDictionary(g => g.Key, g => g
                .OrderByDescending(x => x.Line.ChangedAt).ThenBy(x => x.Line.Removed == true)
                .ThenByDescending(x => x.File, StringComparer.OrdinalIgnoreCase).First().Line);

    protected void Save(IReadOnlyList<T> lines)
    {
        if (_unreadable)
            throw new IOException(_what + " could not be read, so they were left as they are. Restart Disctop and try again.");
        var after = new Dictionary<string, T>(_mine);
        foreach (var line in lines)
            after[line.Key] = line;
        OwnedTitles.Write(_own, _own + ".tmp", Text(after.Values, _kept));
        foreach (var line in lines)
            _mine[line.Key] = line;
        Publish();
    }

    private string Text(IEnumerable<T> lines, IEnumerable<string> kept) => string.Concat(
        new[] { JsonSerializer.Serialize(new Header(_type, 1, _device, "PC"), OwnedTitles.Json) }
            .Concat(Ordered(lines).Select(t => JsonSerializer.Serialize(t, OwnedTitles.Json)))
            .Concat(kept).Select(l => l + "\n"));

    /// <summary>This PC's lines into the synced folder, when they differ from what is there.</summary>
    private void Publish()
    {
        if (SharedFolder is not { } folder || _unreadable || _mine.Count + _kept.Count == 0 || !Directory.Exists(_root))
            return;
        try
        {
            var path = Path.Combine(folder, $"{_prefix}{_device}.jsonl");
            var text = Text(_mine.Values, _kept);
            if (!File.Exists(path) || File.ReadAllText(path) != text)
                OwnedTitles.Write(path, Path.Combine(folder, $"~syncthing~{_prefix}{_device}.tmp"), text); // a name Syncthing leaves alone
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the folder is away or the file open: written at the next change or read
        }
    }

    // ---- backups (docs/backup.md) ----

    /// <summary>What counts, all devices put together. Throws when this PC's own file could not be read.</summary>
    internal string Export() => _unreadable ? throw new IOException(_what + " could not be read.") : Text(Winners().Values.Where(t => t.Removed != true), []);

    /// <summary>Counts the lines that are not here. With <paramref name="into"/> the changed file is written there, not to the real one.</summary>
    protected int PutBack(IEnumerable<T> lines, string? into, Func<Dictionary<string, T>, T, T> changed)
    {
        if (_unreadable)
            throw new IOException(_what + " could not be read.");
        var here = Winners();
        var add = lines.Where(Good).DistinctBy(t => t.Key).Where(t => !here.TryGetValue(t.Key, out var is_) || is_.Removed == true)
            .Select(t => changed(here, t)).ToList();
        if (into is not null && add.Count > 0)
        {
            var keys = add.Select(t => t.Key).ToHashSet();
            var file = Path.Combine(into, Path.GetFileName(_own));
            OwnedTitles.Write(file, file + ".tmp", Text(_mine.Values.Where(t => !keys.Contains(t.Key)).Concat(add), _kept));
        }
        return add.Count;
    }
}
