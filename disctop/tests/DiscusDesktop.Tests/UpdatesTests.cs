using System.Security.Cryptography;
using System.Text.Json;
using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public sealed class UpdatesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("discus-update-test").FullName;
    private static readonly DateTimeOffset Time = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly BuildInfo Installed = new("aaaaaaaaaa", Time, new() { ["x"] = "y" });

    public void Dispose() => Directory.Delete(_dir, true);

    private BuildInfo Make(string commit = "bbbbbbbbbb", int hours = 1)
    {
        var files = new Dictionary<string, string>();
        foreach (var name in new[] { "DiscusDesktop.App.exe", "install.ps1" })
        {
            File.WriteAllText(Path.Combine(_dir, name), name);
            files[name] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(_dir, name))));
        }
        var build = new BuildInfo(commit, Time.AddHours(hours), files);
        File.WriteAllText(Path.Combine(_dir, Updates.Manifest), JsonSerializer.Serialize(build));
        return build;
    }

    [Fact]
    public void ANewerWholeBuildIsOffered()
    {
        Make();
        var found = Updates.Newer(_dir, Installed, null);
        Assert.Equal("bbbbbbbbbb", found?.Commit);
        Assert.True(Updates.IsComplete(_dir, found!));
    }

    [Theory]
    [InlineData("bbbbbbbbbb", -1, null)] // older
    [InlineData("aaaaaaaaaa", 1, null)] // the same commit
    [InlineData("bbbbbbbbbb", 1, "bbbbbbbbbb")] // backed out of
    public void NotOffered(string commit, int hours, string? skipped)
    {
        Make(commit, hours);
        Assert.Null(Updates.Newer(_dir, Installed, skipped));
    }

    [Fact]
    public void AChangedOrMissingFileIsNotComplete()
    {
        var build = Make();
        File.WriteAllText(Path.Combine(_dir, "install.ps1"), "cut off");
        Assert.False(Updates.IsComplete(_dir, build));
        File.Delete(Path.Combine(_dir, "install.ps1"));
        Assert.False(Updates.IsComplete(_dir, build));
    }

    [Fact]
    public void NoOrBrokenManifestIsNoBuild()
    {
        Assert.Null(Updates.Read(_dir));
        File.WriteAllText(Path.Combine(_dir, Updates.Manifest), "{ half");
        Assert.Null(Updates.Read(_dir));
    }
}
