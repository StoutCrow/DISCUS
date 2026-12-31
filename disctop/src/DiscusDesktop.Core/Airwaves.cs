using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace DiscusDesktop.Core;

// Radio and podcasts. None of this is a Track: it never reaches the queue, the play history, scrobbles, likes or shuffles.

public sealed record Station(string Name, string Url, string? Art = null, string? About = null);

public sealed record Episode(string Id, string Title, string Url, DateTimeOffset? Published, double Seconds, string? Art = null);

public sealed record Show(string Feed, string Title, string? Author, string? Art, List<Episode> Episodes, double Speed = 1);

public sealed record EpisodeProgress(double Seconds, bool Played);

/// <summary>The free station directory, podcast search, feeds and song titles. Nothing here needs an account, and only the
/// app's name is sent with a request.</summary>
public sealed class Airwaves
{
    private const int FeedBytes = 20 * 1024 * 1024;
    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;

    public Airwaves(HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = Timeout.InfiniteTimeSpan; // each request has its own limit
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Disctop/1.0");
        _timeout = timeout ?? TimeSpan.FromSeconds(15);
    }

    /// <summary>Only web addresses are followed: a feed or directory entry must not point the player at a file or a share.</summary>
    public static bool IsWeb(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    // ---- search ----

    public async Task<List<Station>> FindStationsAsync(string query, CancellationToken cancel = default)
    {
        var term = Uri.EscapeDataString(query.Trim());
        const string rest = "&limit=60&hidebroken=true&order=clickcount&reverse=true";
        const string api = "https://all.api.radio-browser.info/json/stations/search?";
        var found = ParseStations(await TextAsync($"{api}name={term}{rest}", cancel));
        if (found.Count < 10) // a word like "jazz" is a kind of station as much as a name
            found.AddRange(ParseStations(await TextAsync($"{api}tag={term.ToLowerInvariant()}{rest}", cancel)));
        return [.. found.DistinctBy(s => s.Url)];
    }

    public static List<Station> ParseStations(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<Station>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var url = Str(e, "url_resolved") ?? Str(e, "url");
            var name = Str(e, "name")?.Trim();
            if (!IsWeb(url) || string.IsNullOrEmpty(name))
                continue;
            var bitrate = e.TryGetProperty("bitrate", out var b) && b.TryGetInt32(out var kbps) && kbps > 0 ? $"{kbps} kbps" : null;
            var codec = Str(e, "codec") is { } c && c != "UNKNOWN" ? c : null;
            var about = string.Join(" \u00B7 ", new[] { Str(e, "country"), codec, bitrate }.Where(p => !string.IsNullOrWhiteSpace(p)));
            var art = Str(e, "favicon");
            list.Add(new Station(name, url!, IsWeb(art) ? art : null, about));
        }
        return list;
    }

    /// <summary>Shows from Apple's open podcast search; their episodes come from the feed, once opened.</summary>
    public async Task<List<Show>> FindShowsAsync(string query, CancellationToken cancel = default) =>
        ParseShows(await TextAsync(
            $"https://itunes.apple.com/search?media=podcast&limit=40&term={Uri.EscapeDataString(query.Trim())}", cancel));

    public static List<Show> ParseShows(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<Show>();
        if (!doc.RootElement.TryGetProperty("results", out var results))
            return list;
        foreach (var e in results.EnumerateArray())
        {
            var feed = Str(e, "feedUrl");
            var title = Str(e, "collectionName");
            if (!IsWeb(feed) || string.IsNullOrWhiteSpace(title))
                continue;
            var art = Str(e, "artworkUrl600") ?? Str(e, "artworkUrl100");
            list.Add(new Show(feed!, title, Str(e, "artistName"), IsWeb(art) ? art : null, []));
        }
        return list;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    // ---- feeds ----

    public async Task<Show> FeedAsync(string url, CancellationToken cancel = default)
    {
        using var bytes = new MemoryStream(await BytesAsync(url, FeedBytes, cancel));
        return ParseFeed(bytes, url);
    }

    /// <summary>Newest first. Throws <see cref="FormatException"/> when this is not a podcast feed.</summary>
    public static Show ParseFeed(Stream xml, string url)
    {
        XDocument doc;
        try
        {
            using var reader = XmlReader.Create(xml, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = FeedBytes,
            });
            doc = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new FormatException("That address did not give a podcast feed.", ex);
        }
        var channel = doc.Root?.Element("channel") ?? throw new FormatException("That address did not give a podcast feed.");
        XNamespace itunes = "http://www.itunes.com/dtds/podcast-1.0.dtd";

        var episodes = new List<Episode>();
        foreach (var item in channel.Elements("item"))
        {
            var audio = ((string?)item.Element("enclosure")?.Attribute("url"))?.Trim();
            if (!IsWeb(audio))
                continue; // a blog post in the same feed
            var art = (string?)item.Element(itunes + "image")?.Attribute("href");
            episodes.Add(new Episode(
                (string?)item.Element("guid") is { Length: > 0 } guid ? guid.Trim() : audio!,
                ((string?)item.Element("title"))?.Trim() is { Length: > 0 } t ? t : "Untitled episode",
                audio!, Date((string?)item.Element("pubDate")), Seconds((string?)item.Element(itunes + "duration")),
                IsWeb(art) ? art : null));
        }
        var cover = (string?)channel.Element(itunes + "image")?.Attribute("href") ?? (string?)channel.Element("image")?.Element("url");
        return new Show(url, ((string?)channel.Element("title"))?.Trim() is { Length: > 0 } name ? name : url,
            ((string?)channel.Element(itunes + "author"))?.Trim(), IsWeb(cover) ? cover : null,
            [.. episodes.OrderByDescending(e => e.Published ?? DateTimeOffset.MinValue).Take(500)]);
    }

    private static DateTimeOffset? Date(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        // feeds get the weekday wrong, and then .NET refuses the whole date
        if (text.IndexOf(',') is var comma && comma is > 0 and < 12)
            text = text[(comma + 1)..];
        // the old US zone names that .NET does not read
        foreach (var (name, offset) in new[] { ("EST", "-0500"), ("EDT", "-0400"), ("CST", "-0600"), ("CDT", "-0500"),
                     ("MST", "-0700"), ("MDT", "-0600"), ("PST", "-0800"), ("PDT", "-0700") })
            text = text.Replace(" " + name, " " + offset);
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;
    }

    /// <summary>"3723", "62:03" or "1:02:03"; 0 when unknown.</summary>
    public static double Seconds(string? text)
    {
        double total = 0;
        foreach (var part in (text ?? "").Trim().Split(':'))
        {
            if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n))
                return 0;
            total = total * 60 + n;
        }
        return total;
    }

    // ---- a station by its address ----

    /// <summary>The stream behind an address, which may be a .pls or .m3u list. The name is the station's own, when it says one.</summary>
    public async Task<Station> StationAtAsync(string address, CancellationToken cancel = default)
    {
        address = address.Trim();
        if (!address.Contains("://"))
            address = "http://" + address;
        if (!IsWeb(address))
            throw new FormatException("A station address starts with http or https.");
        var uri = new Uri(address);
        var list = uri.AbsolutePath.EndsWith(".pls", StringComparison.OrdinalIgnoreCase)
            || uri.AbsolutePath.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase);
        using var limit = Limit(cancel);
        try
        {
            using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            response.EnsureSuccessStatusCode();
            var type = response.Content.Headers.ContentType?.MediaType ?? "";
            if (list || type is "audio/x-scpls" or "audio/x-mpegurl" or "audio/mpegurl")
            {
                var text = Encoding.UTF8.GetString(await ReadAsync(response, 64 * 1024, false, limit.Token));
                if (!text.Contains("#EXT-X-")) // an HLS list is the stream itself
                    return new Station(uri.Host, FirstInList(text) ?? throw new FormatException("That list holds no station."));
            }
            else if (type.StartsWith("text/", StringComparison.Ordinal))
                throw new FormatException("That is a web page, not a station's stream.");
            var name = response.Headers.TryGetValues("icy-name", out var names) ? names.First().Trim() : "";
            return new Station(name.Length > 0 ? name : uri.Host, address);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.InvalidResponse)
        {
            return new Station(uri.Host, address); // an old server that answers "ICY 200 OK", which the player still reads
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new TimeoutException("The station did not answer.");
        }
    }

    public static string? FirstInList(string text) => text.Split('\n')
        .Select(line => line.Trim())
        .Select(line => line.StartsWith("File", StringComparison.OrdinalIgnoreCase) && line.IndexOf('=') is var at && at > 0
            ? line[(at + 1)..] : line)
        .FirstOrDefault(IsWeb);

    // ---- the song a station says it is playing ----

    /// <summary>One look at the stream's own title, then the connection is closed. Null when it sends none.</summary>
    public async Task<string?> SongAsync(string url, CancellationToken cancel = default)
    {
        using var limit = Limit(cancel);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("Icy-MetaData", "1");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!response.IsSuccessStatusCode || !response.Headers.TryGetValues("icy-metaint", out var values)
                || !int.TryParse(values.First(), out var every) || every is <= 0 or > 256 * 1024)
                return null;
            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token);
            var audio = new byte[every];
            var length = new byte[1];
            for (var block = 0; block < 3; block++) // an empty block means "no change", which is no help to a newcomer
            {
                await stream.ReadExactlyAsync(audio, limit.Token);
                await stream.ReadExactlyAsync(length, limit.Token);
                if (length[0] == 0)
                    continue;
                var data = new byte[length[0] * 16];
                await stream.ReadExactlyAsync(data, limit.Token);
                return StreamTitle(data);
            }
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or UriFormatException)
        {
            return null; // the title is a nicety; the player reports a dead station
        }
    }

    public static string? StreamTitle(byte[] data)
    {
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(data);
        }
        catch (DecoderFallbackException)
        {
            text = Encoding.Latin1.GetString(data);
        }
        const string start = "StreamTitle='";
        var from = text.IndexOf(start, StringComparison.Ordinal);
        if (from < 0)
            return null;
        from += start.Length;
        var to = text.IndexOf("';", from, StringComparison.Ordinal); // a title may hold an apostrophe
        if (to < 0)
            to = text.TrimEnd('\0').TrimEnd('\'').Length;
        var title = text[from..Math.Max(from, to)].Trim();
        return title.Length > 0 && title != "-" ? title : null;
    }

    // ---- plain requests, with a time and size limit ----

    private CancellationTokenSource Limit(CancellationToken cancel)
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(_timeout);
        return limit;
    }

    private async Task<string> TextAsync(string url, CancellationToken cancel) =>
        Encoding.UTF8.GetString(await BytesAsync(url, 4 * 1024 * 1024, cancel));

    /// <summary>Also used for pictures. Throws HttpRequestException, IOException, TimeoutException or FormatException.</summary>
    public async Task<byte[]> BytesAsync(string url, int most, CancellationToken cancel = default)
    {
        if (!IsWeb(url))
            throw new FormatException("That is not a web address.");
        using var limit = Limit(cancel);
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            response.EnsureSuccessStatusCode();
            return await ReadAsync(response, most, true, limit.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new TimeoutException("The server did not answer in time.");
        }
    }

    private static async Task<byte[]> ReadAsync(HttpResponseMessage response, int most, bool mustFit, CancellationToken cancel)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancel);
        using var all = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while (all.Length <= most && (read = await stream.ReadAsync(buffer, cancel)) > 0)
            all.Write(buffer, 0, read);
        if (mustFit && all.Length > most)
            throw new FormatException("That is too large to read.");
        return all.ToArray();
    }
}

/// <summary>Saved stations, subscriptions and where each episode got to, in the settings folder. Each change is written at once;
/// a write throws IOException or UnauthorizedAccessException, or IOException for a file that could not be read at the start.</summary>
public sealed class AirStore
{
    private readonly string _stationsPath, _showsPath, _progressPath;
    private readonly bool _stationsUnread, _showsUnread, _progressUnread;
    private readonly List<Station> _stations;
    private readonly List<Show> _shows;
    private readonly Dictionary<string, EpisodeProgress> _progress;

    public AirStore(string folder)
    {
        _stationsPath = Path.Combine(folder, "radio.json");
        _showsPath = Path.Combine(folder, "podcasts.json");
        _progressPath = Path.Combine(folder, "podcast-progress.json");
        _stations = KeptJson.Read<List<Station>>(_stationsPath, out _stationsUnread) ?? [];
        _shows = KeptJson.Read<List<Show>>(_showsPath, out _showsUnread) ?? [];
        _progress = KeptJson.Read<Dictionary<string, EpisodeProgress>>(_progressPath, out _progressUnread) ?? [];
    }

    public IReadOnlyList<Station> Stations => _stations;

    public IReadOnlyList<Show> Shows => _shows;

    public bool IsSaved(Station station) => _stations.Any(s => s.Url == station.Url);

    public void Keep(Station station, bool keep)
    {
        _stations.RemoveAll(s => s.Url == station.Url);
        if (keep)
            _stations.Add(station);
        _stations.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        Write(_stationsPath, _stationsUnread, _stations);
    }

    public Show? Subscribed(string feed) => _shows.FirstOrDefault(s => s.Feed == feed);

    /// <summary>Adds or refreshes a subscription; the chosen speed stays.</summary>
    public Show Subscribe(Show show)
    {
        if (Subscribed(show.Feed) is { } old)
        {
            show = show with { Speed = old.Speed };
            _shows[_shows.IndexOf(old)] = show;
        }
        else
            _shows.Add(show);
        Write(_showsPath, _showsUnread, _shows);
        return show;
    }

    public void Unsubscribe(string feed)
    {
        if (_shows.RemoveAll(s => s.Feed == feed) > 0)
            Write(_showsPath, _showsUnread, _shows);
    }

    public void SetSpeed(string feed, double speed)
    {
        if (Subscribed(feed) is { } show)
        {
            _shows[_shows.IndexOf(show)] = show with { Speed = speed };
            Write(_showsPath, _showsUnread, _shows);
        }
    }

    private static string Key(string feed, Episode e) => feed + "\n" + e.Id;

    public EpisodeProgress? Progress(string feed, Episode episode) => _progress.GetValueOrDefault(Key(feed, episode));

    /// <summary>Within the last half minute (less for a short one) counts as heard, and starts over next time.</summary>
    public void Remember(string feed, Episode episode, double seconds, double length)
    {
        var done = length > 0 && length - seconds < Math.Min(30, length / 20);
        var was = Progress(feed, episode);
        if (seconds < 5 && !done)
            return;
        Set(feed, episode, new EpisodeProgress(done ? 0 : Math.Floor(seconds), done || was?.Played == true));
    }

    public void SetPlayed(string feed, Episode episode, bool played) => Set(feed, episode, new EpisodeProgress(0, played));

    private void Set(string feed, Episode episode, EpisodeProgress progress)
    {
        if (Progress(feed, episode) == progress)
            return;
        _progress[Key(feed, episode)] = progress;
        Write(_progressPath, _progressUnread, _progress);
    }

    private static void Write<T>(string path, bool unread, T value)
    {
        if (unread)
            throw new IOException($"{Path.GetFileName(path)} could not be read, so it was left as it is. Restart Disctop and try again.");
        KeptJson.Write(path, value);
    }
}
