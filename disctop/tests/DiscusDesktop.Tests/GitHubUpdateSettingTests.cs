using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class GitHubUpdateSettingTests
{
    [Fact]
    public void AutomaticGitHubUpdates_AreOffByDefault_AndSurviveASave()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Assert.False(new AppSettings().AutoUpdateFromGitHub);
            Assert.False(AppSettings.Load(path).AutoUpdateFromGitHub); // no file: the defaults
            new AppSettings { AutoUpdateFromGitHub = true }.Save(path);
            Assert.True(AppSettings.Load(path).AutoUpdateFromGitHub);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
