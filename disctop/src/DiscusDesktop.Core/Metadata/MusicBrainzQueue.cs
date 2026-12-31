using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DiscusDesktop.Core.Metadata;

/// <summary>Why MusicBrainz gave no answer.</summary>
public enum MusicBrainzTrouble
{
    /// <summary>Its own servers are overloaded and turn away part of everybody's requests. Nothing this PC did.</summary>
    Overloaded,
    /// <summary>This connection asked too often.</summary>
    TooFast,
    /// <summary>No answer came at all.</summary>
    Silent,
}

/// <summary>MusicBrainz still turned the request away after every try.</summary>
public sealed class MusicBrainzBusyException(HttpRequestException inner, MusicBrainzTrouble trouble = MusicBrainzTrouble.Overloaded)
    : HttpRequestException("MusicBrainz is busy.", inner, inner.StatusCode)
{
    public MusicBrainzTrouble Trouble { get; } = trouble;
}

/// <summary>The one line in which every page of the app waits for MusicBrainz, which allows a connection one request a
/// second. What the user is looking at goes ahead of work in the background. A request that was turned away goes back in
/// the line, so it never holds up the others.</summary>
public sealed class MusicBrainzQueue(TimeSpan gap)
{
    public static readonly MusicBrainzQueue Shared = new(TimeSpan.FromMilliseconds(1100));

    private readonly object _lock = new();
    private readonly Queue<TaskCompletionSource> _front = new(), _back = new();
    private DateTime _next = DateTime.MinValue;
    private bool _running;

    public async Task TurnAsync(bool background, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var given = ct.Register(() => mine.TrySetCanceled(ct));
        lock (_lock)
        {
            (background ? _back : _front).Enqueue(mine);
            if (!_running)
            {
                _running = true;
                _ = Task.Run(RunAsync, CancellationToken.None);
            }
        }
        await mine.Task;
    }

    /// <summary>Nobody asks for this long: MusicBrainz told this connection to slow down.</summary>
    public void Pause(TimeSpan wait)
    {
        lock (_lock)
            if (DateTime.UtcNow + wait is var until && until > _next)
                _next = until;
    }

    private async Task RunAsync()
    {
        while (true)
        {
            TimeSpan wait;
            lock (_lock)
            {
                while (_front.TryPeek(out var f) && f.Task.IsCompleted) _front.Dequeue(); // gave up waiting
                while (_back.TryPeek(out var b) && b.Task.IsCompleted) _back.Dequeue();
                if (_front.Count + _back.Count == 0)
                {
                    _running = false;
                    return;
                }
                wait = _next - DateTime.UtcNow;
                if (wait <= TimeSpan.Zero)
                {
                    // chosen only now, so someone who came during the wait can still go first
                    if ((_front.Count > 0 ? _front : _back).Dequeue().TrySetResult())
                        _next = DateTime.UtcNow + gap;
                    continue;
                }
            }
            await Task.Delay(wait);
        }
    }
}

/// <summary>What MusicBrainz said before, one file per question, so the same page never asks twice in a week.</summary>
public sealed class MusicBrainzAnswers
{
    private static readonly TimeSpan Search = TimeSpan.FromDays(7), Details = TimeSpan.FromDays(30);
    private readonly string _folder;

    public MusicBrainzAnswers(string folder)
    {
        _folder = folder;
        _ = Task.Run(Tidy);
    }

    private string FileOf(string path) =>
        Path.Combine(_folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..32] + ".json");

    public JsonElement? Read(string path)
    {
        try
        {
            var file = new FileInfo(FileOf(path));
            if (!file.Exists || DateTime.UtcNow - file.LastWriteTimeUtc > (path.Contains("?query=", StringComparison.Ordinal) ? Search : Details))
                return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file.FullName));
            return doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null; // asked again instead
        }
    }

    public void Keep(string path, JsonElement answer)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            var file = FileOf(path);
            var part = file + "." + Guid.NewGuid().ToString("N")[..8] + ".part";
            File.WriteAllText(part, answer.GetRawText());
            File.Move(part, file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // not kept: asked again next time
        }
    }

    private void Tidy()
    {
        try
        {
            if (Directory.Exists(_folder))
                foreach (var file in new DirectoryInfo(_folder).EnumerateFiles())
                    if (DateTime.UtcNow - file.LastWriteTimeUtc > Details)
                        file.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // tried again at the next start
        }
    }
}

public sealed partial class SongInfoClient
{
    /// <summary>Who asks, as MusicBrainz wants to know. Only the app, never the person.</summary>
    public const string Agent = "Disctop/1.0 ( https://github.com/StoutCrow/DISCUS )";
    public static string MusicBrainzBaseUrl { get; set; } = "https://musicbrainz.org/ws/2/";
    private const int AllTries = 8, TriesWithAnotherSource = 4;
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);

    private MusicBrainzQueue _line = MusicBrainzQueue.Shared;
    private int _tries = AllTries;

    /// <summary>Kept answers, set once when the app starts. Null keeps none.</summary>
    public static MusicBrainzAnswers? Answers { get; set; }

    /// <summary>Called before each new try, with the number of that try and the number of tries. <see cref="Waiting"/> has the words.</summary>
    public Action<int, int>? Busy { get; set; }

    /// <summary>Not what the user is looking at: goes behind everything that is.</summary>
    public bool Background { get; init; }

    /// <summary>Asks MusicBrainz again even where its answer is kept.</summary>
    public bool Fresh { get; set; }

    public MusicBrainzTrouble Trouble { get; private set; }

    /// <summary>For tests: a line of its own with this time between requests.</summary>
    public TimeSpan MusicBrainzGap { init => _line = new MusicBrainzQueue(value); }

    /// <summary>What to show while it is asked again.</summary>
    public string Waiting(int attempt, int of) => Trouble switch
    {
        MusicBrainzTrouble.TooFast => $"MusicBrainz asked Disctop to slow down. Waiting, then try {attempt} of {of}...",
        MusicBrainzTrouble.Silent => $"No answer from MusicBrainz. Try {attempt} of {of}...",
        _ => $"MusicBrainz's servers are overloaded. Try {attempt} of {of}...",
    };

    /// <summary>One plain sentence for a lookup that failed.</summary>
    public static string Explain(Exception ex) => ex switch
    {
        MusicBrainzBusyException { Trouble: MusicBrainzTrouble.TooFast } => "MusicBrainz asked Disctop to slow down.",
        MusicBrainzBusyException => "MusicBrainz's servers are overloaded right now.",
        HttpRequestException { StatusCode: null } => "MusicBrainz could not be reached. Check your internet connection.",
        HttpRequestException { StatusCode: { } code } => $"MusicBrainz answered with an error ({(int)code}).",
        JsonException => "MusicBrainz sent an answer that could not be read.",
        _ => "MusicBrainz took too long to answer.",
    };

    private async Task<JsonElement?> MbAsync(string path, CancellationToken ct)
    {
        if (!Fresh && Answers?.Read(path) is { } kept)
            return kept;
        for (var attempt = 1; ; attempt++)
        {
            await _line.TurnAsync(Background, ct);
            HttpRequestException failed;
            var wait = TimeSpan.Zero;
            try
            {
                var baseUrl = string.IsNullOrWhiteSpace(MusicBrainzBaseUrl) ? "https://musicbrainz.org/ws/2/" : MusicBrainzBaseUrl.TrimEnd('/') + "/";
                using var response = await SendAsync(baseUrl + path, ct);
                if (response.StatusCode == HttpStatusCode.NotFound)
                    return null;
                if (response.StatusCode is not (HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests
                    or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout))
                {
                    response.EnsureSuccessStatusCode();
                    using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                    var answer = doc.RootElement.Clone();
                    Answers?.Keep(path, answer);
                    return answer;
                }
                // the headers say whose limit it was: "global" and "search" are the servers' own, anything else is ours
                var zone = response.Headers.TryGetValues("X-RateLimit-Zone", out var zones) ? zones.FirstOrDefault() : null;
                Trouble = response.StatusCode == HttpStatusCode.TooManyRequests || zone is not (null or "" or "global" or "search")
                    ? MusicBrainzTrouble.TooFast : MusicBrainzTrouble.Overloaded;
                wait = response.Headers.RetryAfter is { } after
                    ? after.Delta ?? (after.Date - DateTimeOffset.UtcNow) ?? TimeSpan.Zero : TimeSpan.Zero;
                wait = wait < TimeSpan.Zero ? TimeSpan.Zero : wait > LongestWait ? LongestWait : wait;
                if (_line == MusicBrainzQueue.Shared)
                {
                    if (wait == TimeSpan.Zero)
                        wait = TimeSpan.FromSeconds(Math.Min(16, Math.Pow(2, attempt - 1)));
                    wait += TimeSpan.FromMilliseconds(Random.Shared.Next(150, 650));
                    if (wait > LongestWait)
                        wait = LongestWait;
                }
                if (Trouble == MusicBrainzTrouble.TooFast)
                    _line.Pause(wait); // for the whole app, since the limit is on the connection
                failed = new HttpRequestException("MusicBrainz turned the request away.", null, response.StatusCode);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is null)
            {
                (Trouble, failed) = (MusicBrainzTrouble.Silent, ex);
                if (attempt >= 3)
                    throw; // no connection, which is not the same as overloaded
                wait = _line == MusicBrainzQueue.Shared ? TimeSpan.FromSeconds(1) : TimeSpan.Zero;
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                (Trouble, failed) = (MusicBrainzTrouble.Silent, new HttpRequestException("MusicBrainz took too long to answer.", ex));
                if (attempt >= 3)
                    throw;
                wait = _line == MusicBrainzQueue.Shared ? TimeSpan.FromSeconds(1) : TimeSpan.Zero;
            }
            if (attempt >= _tries)
                throw new MusicBrainzBusyException(failed, Trouble);
            Busy?.Invoke(attempt + 1, Trouble == MusicBrainzTrouble.Silent ? 3 : _tries);
            await Task.Delay(wait, ct);
        }
    }
}
