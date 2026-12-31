using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Core;

/// <summary>The person's own photos of what they own (docs/owned-discs.md, "Photos"). A line names the file; the files are in this PC's
/// settings folder and, for the other devices, in the synced one.</summary>
public sealed partial class ShelfPhotos(string settingsDir, string? sharedRoot)
{
    private readonly string _own = Path.Combine(settingsDir, "shelf-photos");
    private readonly string? _shared = string.IsNullOrWhiteSpace(sharedRoot) ? null : Path.Combine(HistoryFiles.FolderIn(sharedRoot, "discs"), "photos");

    [GeneratedRegex("^[0-9a-f]{32}\\.jpg$")]
    private static partial Regex Name();

    /// <summary>A name from a shared file is only used when it cannot lead anywhere else.</summary>
    public static bool IsName(string? name) => name is not null && Name().IsMatch(name);

    /// <param name="jpeg">Already made small and without metadata, such as where it was taken.</param>
    /// <returns>What to write in the line.</returns>
    public string Keep(byte[] jpeg)
    {
        var name = Convert.ToHexStringLower(SHA256.HashData(jpeg))[..32] + ".jpg"; // the same photo twice is one file
        Directory.CreateDirectory(_own);
        File.WriteAllBytes(Path.Combine(_own, name), jpeg);
        Publish([name]);
        return name;
    }

    /// <summary>This PC's copy or the synced one; null while it has not arrived.</summary>
    public string? PathOf(string? name) => IsName(name)
        ? new[] { _own, _shared }.OfType<string>().Select(f => Path.Combine(f, name!)).FirstOrDefault(File.Exists) : null;

    /// <summary>Puts those of this PC that the synced folder lacks there. A folder that is away gets them the next time.</summary>
    public void Publish(IEnumerable<string?> names)
    {
        if (_shared is null || !Directory.Exists(sharedRoot))
            return;
        foreach (var name in names.Where(IsName))
        {
            var (mine, to) = (Path.Combine(_own, name!), Path.Combine(_shared, name!));
            try
            {
                if (!File.Exists(mine) || File.Exists(to))
                    continue;
                Directory.CreateDirectory(_shared);
                var temp = Path.Combine(_shared, $"~syncthing~{name}.tmp"); // a name Syncthing leaves alone
                File.Copy(mine, temp, overwrite: true);
                File.Move(temp, to);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }
        }
    }
}
