using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class RecordSurfaceTests
{
    [Fact]
    public void Longer_songs_get_wider_bands_from_the_edge_to_the_label()
    {
        var bands = RecordSurface.Bands([TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(6), TimeSpan.Zero]);

        Assert.Equal(RecordSurface.Edge, bands[0].Outer);
        Assert.Equal(RecordSurface.Label, bands[^1].Inner, 9);
        Assert.Equal(3, (bands[1].Outer - bands[1].Inner) / (bands[0].Outer - bands[0].Inner), 9);
        Assert.Equal(1, RecordSurface.At(bands, (bands[1].Outer + bands[1].Inner) / 2));
        Assert.Equal(-1, RecordSurface.At(bands, bands[0].Inner - RecordSurface.Gap / 2));
        Assert.Equal(-1, RecordSurface.At(bands, 0.1));
    }
}