using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core.Metadata;

/// <summary>One planned file rename, with its optional matching sidecar .lrc path.</summary>
public sealed record RenameOp(string From, string To, string? LrcFrom = null, string? LrcTo = null)
{
    public bool IsNoOp => string.Equals(From, To, StringComparison.Ordinal);

    public bool IsCaseOnly => !IsNoOp && string.Equals(From, To, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One row of a bulk rename preview.</summary>
public sealed record RenamePreview(
    SongRow Song,
    string From,
    string To,
    string OldName,
    string NewName,
    bool HasCollision,
    bool Adjusted,
    string? Error)
{
    public bool IsNoOp => string.Equals(From, To, StringComparison.Ordinal);

    public RenameOp ToOp() => FileRename.CreateOp(From, To);
}

/// <summary>Result of executing or undoing one rename.</summary>
public sealed record RenameResult(string From, string To, string? Error, bool LrcMoved = false);

/// <summary>A completed rename batch that can be undone.</summary>
public sealed record RenameBatch(IReadOnlyList<RenameOp> Moves, DateTime When);

/// <summary>Pattern-based and manual audio file renaming with safe Windows sanitization, collision handling, .lrc sidecar moves, and undo.</summary>
public static partial class FileRename
{
    /// <summary>Common filename patterns shown in the Rename tool.</summary>
    public static IReadOnlyList<string> DefaultPatterns { get; } =
    [
        "{track} - {title}",
        "{artist} - {title}",
        "{disc}-{track} - {title}",
        "{albumartist}/{album}/{track} - {title}",
        "{year} - {title}",
        "{track} - {artist} - {title}",
        "{artist} - {album} - {track} - {title}",
    ];

    private static readonly HashSet<char> InvalidChars = [.. Path.GetInvalidFileNameChars(), '<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Replaces characters illegal on Windows, collapses repeated whitespace, trims trailing dots/spaces, and avoids reserved device names.</summary>
    public static string SanitizeBaseName(string name, char replacement = '_')
    {
        if (string.IsNullOrEmpty(name))
            return "";
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (InvalidChars.Contains(ch) || ch < ' ')
                sb.Append(replacement);
            else
                sb.Append(ch);
        }
        var cleaned = Spaces().Replace(sb.ToString(), " ").Trim().TrimEnd('.', ' ');
        if (cleaned.Length == 0)
            return "";
        var stem = cleaned;
        var dot = cleaned.IndexOf('.');
        if (dot > 0)
            stem = cleaned[..dot];
        if (ReservedNames.Contains(stem))
            cleaned = $"{cleaned}_";
        return cleaned;
    }

    private static string RenderTokens(string pattern, Func<string, string> getValue) =>
        TokenPattern().Replace(pattern, m =>
        {
            var tokenName = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToLowerInvariant();
            if (!BulkEdit.Tokens.TryGetValue($"%{tokenName}%", out var fieldKey) || fieldKey.Length == 0)
                return "";
            var value = (getValue(fieldKey) ?? "").Trim();
            if (fieldKey == "track" && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var trk) && trk > 0)
                return trk < 100 ? trk.ToString("D2", CultureInfo.InvariantCulture) : trk.ToString(CultureInfo.InvariantCulture);
            if (fieldKey == "disc" && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var disc) && disc > 0)
                return disc.ToString(CultureInfo.InvariantCulture);
            if (fieldKey == "date")
                return ExtractYear(value);
            return value;
        });

    /// <summary>Renders a filename from a pattern and tag values, preserving the original file extension.</summary>
    public static string FormatFileName(string currentPath, string pattern, Func<string, string> getValue)
    {
        var ext = Path.GetExtension(currentPath);
        var baseName = SanitizeBaseName(RenderTokens(pattern, getValue));
        if (baseName.Length == 0)
            return Path.GetFileName(currentPath);
        return baseName + ext;
    }

    /// <summary>Renders a relative path (with optional sanitized subfolders) from a pattern and tag values, preserving the original extension.</summary>
    public static string FormatRelativePath(string currentPath, string pattern, Func<string, string> getValue)
    {
        if (!pattern.Contains('/') && !pattern.Contains('\\'))
            return FormatFileName(currentPath, pattern, getValue);

        var segments = pattern.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            return Path.GetFileName(currentPath);

        var parts = new List<string>(segments.Length);
        for (var i = 0; i < segments.Length - 1; i++)
        {
            var folder = SanitizeBaseName(RenderTokens(segments[i], getValue));
            if (folder.Length > 0)
                parts.Add(folder);
        }

        var ext = Path.GetExtension(currentPath);
        var fileBase = SanitizeBaseName(RenderTokens(segments[^1], getValue));
        if (fileBase.Length == 0)
            fileBase = Path.GetFileNameWithoutExtension(currentPath);
        parts.Add(fileBase + ext);
        return Path.Combine([.. parts]);
    }

    /// <summary>Computes a sanitized full target path for a manually typed filename, always preserving the original extension.</summary>
    public static string? ManualTarget(string currentPath, string desiredFileName)
    {
        var dir = Path.GetDirectoryName(currentPath) ?? "";
        var ext = Path.GetExtension(currentPath);
        var typed = (desiredFileName ?? "").Trim();
        if (typed.Length == 0)
            return null;

        // If the user included the original extension, strip it so we don't double it.
        if (ext.Length > 0 && typed.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            typed = typed[..^ext.Length];

        var safeBase = SanitizeBaseName(typed);
        if (safeBase.Length == 0)
            return null;

        return Path.Combine(dir, safeBase + ext);
    }

    private static string ResolveBaseDirectory(string currentPath, string? rootFolder)
    {
        var parent = Path.GetDirectoryName(currentPath) ?? "";
        if (string.IsNullOrWhiteSpace(rootFolder))
            return parent;
        var fullRoot = Path.GetFullPath(rootFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var fullPath = Path.GetFullPath(currentPath);
        return fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? fullRoot
            : parent;
    }

    /// <summary>Builds a rename preview for a list of rows using a pattern, handling duplicate targets either by appending " (2)" or flagging an error.</summary>
    public static IReadOnlyList<RenamePreview> Plan(IReadOnlyList<SongRow> rows, string pattern, bool disambiguateCollisions = true, string? rootFolder = null)
    {
        var editable = rows.Where(r => r.Editable && r.Path is not null).ToList();
        var sources = editable.Select(r => r.Path!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<RenamePreview>(editable.Count);
        var hasSubfolders = pattern.Contains('/') || pattern.Contains('\\');

        foreach (var row in editable)
        {
            var from = row.Path!;
            var oldName = Path.GetFileName(from);
            var dir = hasSubfolders ? ResolveBaseDirectory(from, rootFolder) : (Path.GetDirectoryName(from) ?? "");
            var ext = Path.GetExtension(from);

            var renderedName = FormatRelativePath(from, pattern, key => row[key]);
            var candidate = Path.Combine(dir, renderedName);
            var subDir = Path.GetDirectoryName(renderedName) ?? "";
            var stem = Path.GetFileNameWithoutExtension(renderedName);

            bool collides = reserved.Contains(candidate) || (!sources.Contains(candidate) && File.Exists(candidate));
            if (!collides)
            {
                reserved.Add(candidate);
                results.Add(new RenamePreview(row, from, candidate, oldName, renderedName, false, false, null));
                continue;
            }

            if (!disambiguateCollisions)
            {
                reserved.Add(candidate);
                results.Add(new RenamePreview(row, from, candidate, oldName, renderedName, true, false,
                    "Another file already has this name."));
                continue;
            }

            var n = 2;
            string uniqueName;
            string uniquePath;
            do
            {
                var fileName = $"{stem} ({n}){ext}";
                uniqueName = subDir.Length > 0 ? Path.Combine(subDir, fileName) : fileName;
                uniquePath = Path.Combine(dir, uniqueName);
                n++;
            }
            while (reserved.Contains(uniquePath) || (!sources.Contains(uniquePath) && File.Exists(uniquePath)));

            reserved.Add(uniquePath);
            results.Add(new RenamePreview(row, from, uniquePath, oldName, uniqueName, true, true, null));
        }

        return results;
    }

    /// <summary>Creates a <see cref="RenameOp"/>, including the matching sidecar .lrc file if it exists next to <paramref name="from"/>.</summary>
    public static RenameOp CreateOp(string from, string to)
    {
        var lrcFrom = Path.ChangeExtension(from, ".lrc");
        if (!File.Exists(lrcFrom))
            return new RenameOp(from, to);
        var lrcTo = Path.ChangeExtension(to, ".lrc");
        return new RenameOp(from, to, lrcFrom, lrcTo);
    }

    /// <summary>Executes a batch of renames safely (supporting case-only renames, swaps, and sidecar .lrc moves) and returns an undo batch for the moves that succeeded.</summary>
    public static (IReadOnlyList<RenameResult> Results, RenameBatch? UndoBatch) Execute(IReadOnlyList<RenameOp> ops)
    {
        var active = ops.Where(o => !o.IsNoOp).ToList();
        if (active.Count == 0)
            return ([], null);

        var sourceSet = active.Select(o => o.From).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var targetSet = active.Select(o => o.To).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var results = new List<RenameResult>(active.Count);
        var succeeded = new List<RenameOp>();

        // Phase 1: move files that are case-only OR whose current path is another op's target (swaps/chains) to a temporary name.
        var staged = new Dictionary<int, (string TempAudio, string? TempLrc)>();
        var skipped = new HashSet<int>();
        for (var i = 0; i < active.Count; i++)
        {
            var op = active[i];
            if (!File.Exists(op.From))
            {
                results.Add(new RenameResult(op.From, op.To, "The file is no longer there."));
                skipped.Add(i);
                continue;
            }
            if (!op.IsCaseOnly && !sourceSet.Contains(op.To) && File.Exists(op.To))
            {
                results.Add(new RenameResult(op.From, op.To, "A file with that name already exists."));
                skipped.Add(i);
                continue;
            }

            if (!op.IsCaseOnly && !targetSet.Contains(op.From))
                continue;

            try
            {
                var tempAudio = TempPath(op.From);
                File.Move(op.From, tempAudio);
                string? tempLrc = null;
                if (op.LrcFrom is not null && op.LrcTo is not null && File.Exists(op.LrcFrom))
                {
                    tempLrc = TempPath(op.LrcFrom);
                    try
                    {
                        File.Move(op.LrcFrom, tempLrc);
                    }
                    catch
                    {
                        TryMove(tempAudio, op.From);
                        throw;
                    }
                }
                staged[i] = (tempAudio, tempLrc);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                results.Add(new RenameResult(op.From, op.To, Explain(ex)));
                skipped.Add(i);
            }
        }

        // Phase 2: move every ready op into its final destination.
        for (var i = 0; i < active.Count; i++)
        {
            if (skipped.Contains(i))
                continue;
            var op = active[i];
            var lrcMoved = false;
            var isStaged = staged.TryGetValue(i, out var temp);
            var currentAudio = isStaged ? temp.TempAudio : op.From;
            var currentLrc = isStaged ? temp.TempLrc : op.LrcFrom;
            try
            {
                var targetDir = Path.GetDirectoryName(op.To);
                if (!string.IsNullOrEmpty(targetDir))
                    Directory.CreateDirectory(targetDir);
                File.Move(currentAudio, op.To);
                if (op.LrcTo is not null && currentLrc is not null && File.Exists(currentLrc))
                {
                    var lrcSameFile = op.LrcFrom is not null && string.Equals(op.LrcFrom, op.LrcTo, StringComparison.OrdinalIgnoreCase);
                    if (isStaged || lrcSameFile || !File.Exists(op.LrcTo))
                    {
                        try
                        {
                            File.Move(currentLrc, op.LrcTo);
                            lrcMoved = true;
                        }
                        catch
                        {
                            TryMove(op.To, op.From);
                            throw;
                        }
                    }
                }
                succeeded.Add(lrcMoved ? op : op with { LrcFrom = null, LrcTo = null });
                results.Add(new RenameResult(op.From, op.To, null, lrcMoved));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (isStaged)
                {
                    TryMove(temp.TempAudio, op.From);
                    if (temp.TempLrc is not null && op.LrcFrom is not null)
                        TryMove(temp.TempLrc, op.LrcFrom);
                }
                results.Add(new RenameResult(op.From, op.To, Explain(ex)));
            }
        }

        var undo = succeeded.Count > 0 ? new RenameBatch(succeeded, DateTime.Now) : null;
        return (results, undo);
    }

    /// <summary>Undoes a completed rename batch in reverse order, restoring sidecar .lrc files that were moved with it.</summary>
    public static IReadOnlyList<RenameResult> Undo(RenameBatch batch)
    {
        var reversed = batch.Moves
            .Reverse()
            .Select(m => new RenameOp(m.To, m.From, m.LrcTo, m.LrcFrom))
            .ToList();
        var results = Execute(reversed).Results;
        for (var i = 0; i < results.Count; i++)
        {
            if (results[i].Error is null)
                CleanupEmptyParents(Path.GetDirectoryName(reversed[i].From), Path.GetDirectoryName(reversed[i].To));
        }
        return results;
    }

    private static void CleanupEmptyParents(string? dir, string? stopAt)
    {
        while (!string.IsNullOrEmpty(dir) && !string.Equals(dir, stopAt, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (!Directory.Exists(dir) || Directory.EnumerateFileSystemEntries(dir).Any())
                    break;
                Directory.Delete(dir);
                dir = Path.GetDirectoryName(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                break;
            }
        }
    }

    private static string ExtractYear(string date) =>
        YearPattern().Match(date) is { Success: true } m ? m.Groups[1].Value : "";

    private static string TempPath(string originalPath)
    {
        var dir = Path.GetDirectoryName(originalPath) ?? "";
        return Path.Combine(dir, $".discus-rename-{Guid.NewGuid():N}.tmp");
    }

    private static void TryMove(string from, string to)
    {
        try
        {
            if (File.Exists(from) && !File.Exists(to))
                File.Move(from, to);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // best-effort rollback
        }
    }

    private const int SharingViolation = unchecked((int)0x80070020);

    private static string Explain(Exception ex) => ex switch
    {
        FileNotFoundException or DirectoryNotFoundException => "The file is no longer there.",
        { HResult: SharingViolation } => "The file is in use. If this song is playing, press Stop and try again.",
        UnauthorizedAccessException => "The file is in use or read-only. If this song is playing, press Stop and try again.",
        _ => ex.Message,
    };

    [GeneratedRegex(@"\{([a-zA-Z]+)\}|%([a-zA-Z]+)%")]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\b(\d{4})\b")]
    private static partial Regex YearPattern();
}
