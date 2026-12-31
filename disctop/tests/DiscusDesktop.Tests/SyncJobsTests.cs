using DiscusDesktop.Core;

namespace DiscusDesktop.Tests;

public class SyncJobsTests
{
    [Fact]
    public void AReplacedJobCanNoLongerSpeak()
    {
        var jobs = new SyncJobs();
        var old = jobs.Start("offline", "first");
        var next = jobs.Start("offline", "second");
        old.Finish("first done");
        old.Drop();
        Assert.Same(next, jobs.Shown);
        Assert.Equal(SyncState.Running, next.State);
    }

    [Fact]
    public void RunningComesFirstThenAFailureThatStays()
    {
        var jobs = new SyncJobs();
        var scan = jobs.Start("scan", "reading");
        var copy = jobs.Start("offline", "copying");
        copy.Fail("no answer");
        Assert.Same(scan, jobs.Shown);
        scan.Finish("read");
        Assert.Same(copy, jobs.Shown);
        copy.Drop();
        Assert.Same(scan, jobs.Shown);
        scan.Drop();
        Assert.Null(jobs.Shown);
    }
}
