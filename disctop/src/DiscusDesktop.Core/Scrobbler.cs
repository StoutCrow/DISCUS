using DiscusDesktop.Core.Subsonic;

namespace DiscusDesktop.Core;

/// <summary>Sends "now playing" and finished plays to the server. A play that cannot be sent goes to a file-backed queue and is
/// retried on the next send, on connect and on every new track. Local tracks are never sent.</summary>
public sealed class Scrobbler
{
    private readonly ScrobbleQueue _queue;
    private bool _flushing;

    public Scrobbler(ScrobbleQueue queue) => _queue = queue;

    /// <summary>Overrides how a play is sent (tests); by default it calls the client's scrobble.</summary>
    public Func<ScrobbleEntry, Task>? SendOverride { get; set; }

    public SubsonicClient? Client { get; set; }

    /// <summary>Which server the client is for. A queued play is only ever sent to the server it was played from.</summary>
    public string? Server { get; set; }

    public bool Enabled { get; set; } = true;

    public int Pending => _queue.Count;

    /// <summary>Best effort: a failed now-playing is dropped.</summary>
    public async Task NowPlayingAsync(Track track, CancellationToken ct = default)
    {
        if (!Enabled || Client is null || !ScrobbleRules.Eligible(track))
            return;
        try
        {
            await Client.ScrobbleAsync(track.Id, submission: false, ct: ct);
        }
        catch (Exception ex) when (IsTransient(ex))
        {
        }
    }

    /// <summary>Sends the play, or queues it when the server cannot be reached; then retries the older queue.</summary>
    public async Task SubmitAsync(Track track, DateTimeOffset startedAt)
    {
        if (!Enabled || !ScrobbleRules.Eligible(track))
            return;
        _queue.Add(new ScrobbleEntry(track.Id, startedAt.ToUnixTimeMilliseconds(), Server));
        await FlushAsync();
    }

    /// <summary>Sends queued plays oldest first; stops at the first failure (still queued, tried again later).</summary>
    public async Task FlushAsync()
    {
        if (_flushing || (Client is null && SendOverride is null))
            return;
        _flushing = true;
        try
        {
            while (_queue.Items.FirstOrDefault(e => e.Server is null || e.Server == Server) is { } entry)
            {
                try
                {
                    // an earlier try may have reached the server: ask before counting the play a second time
                    if (entry.MaybeSent && Client is not null && await Client.GetLastPlayedAsync(entry.Id) is { } last
                        && last.ToUnixTimeMilliseconds() >= entry.UnixMs)
                    {
                        _queue.Remove(entry);
                        continue;
                    }
                    if (SendOverride is { } send)
                        await send(entry);
                    else
                        await Client!.ScrobbleAsync(entry.Id, submission: true, entry.UnixMs);
                }
                catch (SubsonicException s) when (s.Message != SubsonicClient.NoApiMessage)
                {
                    // the server refused this play (unknown song): retrying cannot help
                }
                catch (Exception ex) when (IsTransient(ex))
                {
                    if (!entry.MaybeSent && !NeverSent(ex))
                        _queue.Replace(entry, entry with { MaybeSent = true });
                    return;
                }
                _queue.Remove(entry);
            }
        }
        finally
        {
            _flushing = false;
        }
    }

    private static bool NeverSent(Exception ex) => ex is HttpRequestException
    {
        HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError,
    };

    private static bool IsTransient(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException or SubsonicException or System.Text.Json.JsonException;
}
