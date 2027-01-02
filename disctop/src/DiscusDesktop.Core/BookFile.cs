using System.IO.Compression;
using System.Xml.Linq;

namespace DiscusDesktop.Core;

/// <summary>Books and comics as files: PDF, EPUB and CBZ (pictures in a zip).</summary>
public static class BookFile
{
    private const long Largest = 1024L * 1024 * 1024; // unpacked; a bigger one is a mistake or a trap

    public static bool Reads(string path) => Path.GetExtension(path).ToLowerInvariant() is ".pdf" or ".epub" or ".cbz";

    public static bool IsPicture(string name) => Path.GetExtension(name).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp";

    /// <summary>The pages of a comic, in reading order: "page2" before "page10".</summary>
    public static IReadOnlyList<string> ComicPages(ZipArchive comic) =>
        [.. comic.Entries.Where(e => e.Length > 0 && IsPicture(e.FullName)).Select(e => e.FullName).Order(new NaturalOrder())];

    /// <summary>Unpacks an EPUB into <paramref name="into"/> and gives its chapters, in order, as paths under it.</summary>
    public static IReadOnlyList<string> Unpack(string epub, string into)
    {
        using var zip = ZipFile.OpenRead(epub);
        if (zip.Entries.Sum(e => e.Length) > Largest)
            throw new InvalidDataException("This book unpacks to more than 1 GB.");
        if (Directory.Exists(into))
            Directory.Delete(into, recursive: true);
        zip.ExtractToDirectory(into); // refuses names that would leave the folder

        var root = Path.GetFullPath(into) + Path.DirectorySeparatorChar;
        var container = XDocument.Load(Path.Combine(into, "META-INF", "container.xml"));
        var package = container.Descendants().First(e => e.Name.LocalName == "rootfile").Attribute("full-path")!.Value;
        var packagePath = Path.GetFullPath(Path.Combine(into, package));
        var document = XDocument.Load(Within(packagePath));
        var items = document.Descendants().Where(e => e.Name.LocalName == "item")
            .ToDictionary(e => (string)e.Attribute("id")!, e => (string)e.Attribute("href")!);
        var chapters = document.Descendants().Where(e => e.Name.LocalName == "itemref")
            .Select(e => items.GetValueOrDefault((string?)e.Attribute("idref") ?? ""))
            .OfType<string>()
            .Select(href => Within(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(packagePath)!, Uri.UnescapeDataString(href)))))
            .Where(File.Exists)
            .Select(path => path[root.Length..].Replace('\\', '/'))
            .ToList();
        return chapters.Count > 0 ? chapters : throw new InvalidDataException("This book has no chapters to show.");

        string Within(string path) =>
            path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path : throw new InvalidDataException("This book points outside itself.");
    }

    private sealed class NaturalOrder : IComparer<string>
    {
        public int Compare(string? x, string? y)
        {
            static string Pad(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\d+", m => m.Value.PadLeft(12, '0'));
            return StringComparer.OrdinalIgnoreCase.Compare(Pad(x!), Pad(y!));
        }
    }
}