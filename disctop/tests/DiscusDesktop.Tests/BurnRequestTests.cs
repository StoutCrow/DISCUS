using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class BurnRequestTests
{
    [Theory]
    [InlineData("Discus burn: Voltage Garden", "Voltage Garden")]
    [InlineData("Discus burn: ", null)]
    [InlineData("Burn: Voltage Garden", null)]
    [InlineData("discus burn: x", null)]
    public void TheNameSaysWhatToBurn_AndTheListStaysOutOfThePlaylists(string playlist, string? name)
    {
        Assert.Equal(name, BurnRequest.NameIn(playlist));
        Assert.Equal(name is not null, LibraryService.IsMarkList(playlist));
    }
}
