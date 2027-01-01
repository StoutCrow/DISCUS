using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class ConverterTests
{
    [Fact]
    public void A_taken_name_gets_a_number_and_the_source_is_never_the_target()
    {
        var taken = new HashSet<string> { @"C:\m\Song.flac", @"C:\m\Song (2).flac" };
        Assert.Equal(@"C:\m\Song (3).flac", Converter.OutputPath(@"C:\m\Song.flac", @"C:\m", ".flac", taken.Contains));
    }

    [Fact]
    public void It_never_overwrites_and_reads_only_local_files()
    {
        var args = Converter.Arguments("in.mkv", "out.mp4", Converter.Targets[5]);
        Assert.Contains("-n", args);
        Assert.DoesNotContain("-y", args);
        Assert.Contains("file,pipe", args);
        Assert.Equal("out.mp4", args[^1]);
    }

    [Fact]
    public void Progress_is_the_share_of_the_length_ffmpeg_reports()
    {
        var length = Converter.Duration("  Duration: 00:01:40.00, start: 0.000000, bitrate: 900 kb/s")!.Value;
        Assert.Equal(100, length);
        Assert.Equal(0.25, Converter.Progress("out_time_us=25000000", length));
        Assert.Null(Converter.Progress("out_time_us=N/A", length));
        Assert.Null(Converter.Duration("  Stream #0:0: Audio: flac"));
    }
}
