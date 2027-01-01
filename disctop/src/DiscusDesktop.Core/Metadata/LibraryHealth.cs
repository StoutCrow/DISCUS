using System.Security.Cryptography;
using System.Text.Json;

namespace DiscusDesktop.Core.Metadata;

/// <summary>Finds files that went bad on disk. The first look remembers each file's fingerprint. Later, content that changed
/// while its size and date did not was changed by nothing that edits files, so it is reported. An edit (another size or date)
/// is taken as the new baseline. Music files are only read.</summary>
public sealed class LibraryHealth(string store)
{
    public sealed record Problem(string Path, string What);

    private sealed record Seen(long Size, long Changed, string Hash, bool Bad = false);

    public const string CannotPlay = "Cannot be played";
    public const string Damaged = "Contents changed, though nothing edited it. Restore it from a backup";
    public const string Unread = "Could not be read";

    /// <param name="plays">Whether the whole file decodes. Asked only for files not seen in this state before.</param>
    public IReadOnlyList<Problem> Check(IReadOnlyList<string> files, Func<string, bool> plays,
        IProgress<int>? done = null, CancellationToken ct = default)
    {
        var known = Load();
        var now = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);
        var problems = new List<Problem>();
        var count = 0;
        try
        {
            foreach (var path in files)
            {
                ct.ThrowIfCancellationRequested();
                var before = known.GetValueOrDefault(path);
                try
                {
                    var info = new FileInfo(path);
                    var (size, changed) = (info.Length, info.LastWriteTimeUtc.Ticks);
                    string hash;
                    using (var stream = info.OpenRead())
                        hash = Convert.ToHexString(SHA256.HashData(stream));
                    var untouched = before is not null && before.Size == size && before.Changed == changed;
                    if (untouched && before!.Hash != hash)
                    {
                        now[path] = before; // the good fingerprint stays, so it is reported until restored
                        problems.Add(new(path, Damaged));
                    }
                    else
                    {
                        var seen = untouched ? before! : new Seen(size, changed, hash, !plays(path));
                        now[path] = seen;
                        if (seen.Bad)
                            problems.Add(new(path, CannotPlay));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (before is not null)
                        now[path] = before;
                    problems.Add(new(path, Unread));
                }
                done?.Report(++count);
            }
        }
        catch (OperationCanceledException)
        {
            foreach (var (path, seen) in known) // what was not reached stays as it was
                now.TryAdd(path, seen);
            Save(now);
            throw;
        }
        Save(now);
        return problems;
    }

    private Dictionary<string, Seen> Load()
    {
        var read = KeptJson.Read<Dictionary<string, Seen>>(store, out _);
        return read is null ? new(StringComparer.OrdinalIgnoreCase) : new(read, StringComparer.OrdinalIgnoreCase);
    }

    private void Save(Dictionary<string, Seen> seen)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(store)!);
        File.WriteAllText(store + ".tmp", JsonSerializer.Serialize(seen));
        File.Move(store + ".tmp", store, overwrite: true);
    }
}