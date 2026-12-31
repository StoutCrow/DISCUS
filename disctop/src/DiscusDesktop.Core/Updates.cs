using System.Security.Cryptography;
using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>What package.ps1 writes into build.json: the commit a build came from and the SHA-256 of each of its files.</summary>
public sealed record BuildInfo(string Commit, DateTimeOffset CommitTime, Dictionary<string, string> Files)
{
    public string Label => $"{Commit[..Math.Min(7, Commit.Length)]} from {CommitTime.LocalDateTime:d MMMM yyyy}";
}

/// <summary>Finds a newer build in the update folder. Installing it is apply-update.ps1's job.</summary>
public static class Updates
{
    public const string Manifest = "build.json";

    /// <summary>The build in a folder, or null when it has no readable manifest.</summary>
    public static BuildInfo? Read(string appFolder)
    {
        try
        {
            var b = JsonSerializer.Deserialize<BuildInfo>(File.ReadAllText(Path.Combine(appFolder, Manifest)));
            return b is { Commit.Length: > 0, Files.Count: > 0 } ? b : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Every listed file is there and unchanged, the app and its installer among them.</summary>
    public static bool IsComplete(string appFolder, BuildInfo build)
    {
        if (!build.Files.ContainsKey("DiscusDesktop.App.exe") || !build.Files.ContainsKey("install.ps1"))
            return false;
        try
        {
            return build.Files.All(f =>
            {
                using var stream = File.OpenRead(Path.Combine(appFolder, f.Key));
                return Convert.ToHexString(SHA256.HashData(stream)).Equals(f.Value, StringComparison.OrdinalIgnoreCase);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The build in the update folder when it is newer than the installed one and was not backed out of.
    /// Its files are not checked here: see <see cref="IsComplete"/>.</summary>
    public static BuildInfo? Newer(string updateApp, BuildInfo installed, string? skippedCommit) =>
        Read(updateApp) is { } b && b.Commit != installed.Commit && b.CommitTime > installed.CommitTime && b.Commit != skippedCommit ? b : null;
}
