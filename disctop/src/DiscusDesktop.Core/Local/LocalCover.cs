namespace DiscusDesktop.Core.Local;

/// <summary>Cover art for a local file: embedded tag picture, else folder.jpg/cover.jpg (or .jpeg/.png) beside it, except in the library's top folder, where such a picture belongs to no one song.</summary>
public static class LocalCover
{
    private static readonly string[] FolderNames =
        ["folder.jpg", "cover.jpg", "folder.jpeg", "cover.jpeg", "folder.png", "cover.png"];

    public static byte[]? Read(string filePath, string? libraryRoot = null)
    {
        try
        {
            using var file = TagLib.File.Create(filePath);
            var pic = file.Tag.Pictures.FirstOrDefault();
            if (pic is not null && pic.Data.Count > 0)
                return pic.Data.Data;
        }
        catch (Exception)
        {
            // fall through to folder art
        }

        var dir = Path.GetDirectoryName(filePath);
        if (dir is null || !Directory.Exists(dir)
            || libraryRoot is { Length: > 0 } && string.Equals(Path.GetFullPath(dir).TrimEnd('\\', '/'), Path.GetFullPath(libraryRoot).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            return null;
        foreach (var name in FolderNames)
        {
            var path = Directory.EnumerateFiles(dir).FirstOrDefault(
                f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
            if (path is not null)
                return File.ReadAllBytes(path);
        }
        return null;
    }
}
