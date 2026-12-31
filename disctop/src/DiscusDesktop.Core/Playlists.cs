namespace DiscusDesktop.Core;

/// <summary>A playlist: a server one (Id is the server id) or a local M3U file (Id and <see cref="Path"/> are the file).</summary>
public sealed record PlaylistInfo(string Id, string Name, int Count, TrackSource Source, string? Path = null, bool ReadOnly = false, string? CoverArtId = null, string? Owner = null);

/// <summary>Reads M3U and M3U8 playlist files: one path per line, # lines are comments.</summary>
public static class M3u
{
    /// <summary>Absolute file paths listed in the text; relative paths resolve against <paramref name="baseDir"/>, web addresses are skipped.</summary>
    public static IReadOnlyList<string> Parse(string text, string baseDir) =>
        text.Replace("\r", "").Split('\n')
            .Select(l => l.Trim().TrimStart('﻿'))
            .Where(l => l.Length > 0 && l[0] != '#' && !l.Contains("://", StringComparison.Ordinal))
            .Select(l => System.IO.Path.GetFullPath(System.IO.Path.IsPathRooted(l) ? l : System.IO.Path.Combine(baseDir, l)))
            .ToList();

    public static IReadOnlyList<string> Read(string file)
    {
        try
        {
            return Parse(File.ReadAllText(file), System.IO.Path.GetDirectoryName(file)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return [];
        }
    }
}
