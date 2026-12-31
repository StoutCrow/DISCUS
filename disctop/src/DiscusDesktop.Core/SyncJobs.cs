namespace DiscusDesktop.Core;

/// <summary>One thing being copied or checked. A later job with the same key takes its place, and what the old one still says
/// (a cancelled download ending, say) is ignored.</summary>
public sealed class SyncJob
{
    private readonly SyncJobs _jobs;

    internal SyncJob(SyncJobs jobs, string key, string text) => (_jobs, Key, Text) = (jobs, key, text);

    public string Key { get; }
    public string Text { get; private set; }
    /// <summary>0 of 0 while it is not known how much there is.</summary>
    public int Done { get; private set; }
    public int Total { get; private set; }
    public SyncState State { get; private set; }

    public void Report(string text, int done = 0, int total = 0) => Set(SyncState.Running, text, done, total);
    public void Finish(string text) => Set(SyncState.Finished, text, Total, Total);
    public void Fail(string text) => Set(SyncState.Failed, text, Done, Total);
    public void Drop() => _jobs.Remove(this);

    private void Set(SyncState state, string text, int done, int total)
    {
        if (!_jobs.Holds(this))
            return;
        (State, Text, Done, Total) = (state, text, done, total);
        _jobs.Tell();
    }
}

public enum SyncState { Running, Finished, Failed }

/// <summary>What the sync bar shows. Used from the window's thread only.</summary>
public sealed class SyncJobs
{
    private readonly List<SyncJob> _jobs = [];

    public event Action? Changed;

    public SyncJob Start(string key, string text)
    {
        _jobs.RemoveAll(j => j.Key == key);
        var job = new SyncJob(this, key, text);
        _jobs.Add(job);
        Tell();
        return job;
    }

    /// <summary>The newest job still running; else a failure nobody has dismissed; else the newest that finished.</summary>
    public SyncJob? Shown => _jobs.LastOrDefault(j => j.State == SyncState.Running)
        ?? _jobs.LastOrDefault(j => j.State == SyncState.Failed)
        ?? _jobs.LastOrDefault();

    public void Remove(SyncJob job)
    {
        if (_jobs.Remove(job))
            Tell();
    }

    internal bool Holds(SyncJob job) => _jobs.Contains(job);

    internal void Tell() => Changed?.Invoke();
}
