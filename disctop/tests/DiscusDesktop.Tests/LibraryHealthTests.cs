using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public sealed class LibraryHealthTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("health").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private IReadOnlyList<LibraryHealth.Problem> Check(params string[] files) =>
        new LibraryHealth(Path.Combine(_dir, "health.json")).Check(files, f => File.ReadAllText(f) != "broken");

    [Fact]
    public void Tells_damage_from_an_edit()
    {
        var song = Path.Combine(_dir, "song");
        File.WriteAllText(song, "abcdef");
        var made = File.GetLastWriteTimeUtc(song);
        Assert.Empty(Check(song));

        File.WriteAllText(song, "abcdeX"); // same size and date: rot
        File.SetLastWriteTimeUtc(song, made);
        Assert.Equal(LibraryHealth.Damaged, Assert.Single(Check(song)).What);
        Assert.Single(Check(song)); // and again until restored

        File.WriteAllText(song, "abcdef");
        File.SetLastWriteTimeUtc(song, made);
        Assert.Empty(Check(song));

        File.WriteAllText(song, "edited tags");
        Assert.Empty(Check(song));
    }

    [Fact]
    public void Reports_what_does_not_decode()
    {
        var song = Path.Combine(_dir, "song");
        File.WriteAllText(song, "broken");

        Assert.Equal(LibraryHealth.CannotPlay, Assert.Single(Check(song)).What);
        Assert.Equal(LibraryHealth.CannotPlay, Assert.Single(Check(song)).What);
    }
}