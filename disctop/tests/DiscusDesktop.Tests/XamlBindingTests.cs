using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace DiscusDesktop.Tests;

public class XamlBindingTests
{
    // ProgressBar.Value binds two ways unless told otherwise, and a read-only source then closes the app.
    [Fact]
    public void ProgressBarsBindOneWay()
    {
        var app = Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", "DiscusDesktop.App");
        var bad = Directory.EnumerateFiles(app, "*.xaml", SearchOption.AllDirectories)
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"<ProgressBar\b[^>]*?\bValue=""\{Binding[^}]*\}""", RegexOptions.Singleline)
                .Where(m => !m.Value.Contains("Mode=OneWay"))
                .Select(m => $"{Path.GetFileName(f)}: {m.Value}"))
            .ToList();
        Assert.Empty(bad);
    }

    private static string Here([CallerFilePath] string path = "") => path;
}
