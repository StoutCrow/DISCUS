using System.Globalization;
using System.Text.Json;

namespace DiscusDesktop.Core;

/// <summary>What Wikidata says about a thing, for the fields still empty. <paramref name="Image"/>: a file name on Wikimedia Commons.</summary>
public sealed record TitleFacts(string? By = null, int? Year = null, string? Genre = null, string? Players = null, string? Length = null, string? Image = null);

public static partial class TitleLookup
{
    private const string Minutes = "Q7727";

    /// <summary>Asks about one item that was picked. Only its Wikidata number is sent, then those of its maker and genres for their names.</summary>
    public static async Task<TitleFacts> FactsAsync(HttpClient http, string item, string kind, CancellationToken ct = default)
    {
        if (!ItemShape().IsMatch(item))
            return new();
        using var doc = JsonDocument.Parse(await AskAsync(http, $"https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&props=claims&ids={item}", ct));
        if (Path(doc.RootElement, "entities", item, "claims") is not { ValueKind: JsonValueKind.Object } claims)
            return new();

        List<string> Items(params string[] properties) => properties.Select(p => Values(claims, p).Select(v => Text(v, "id")).OfType<string>().ToList()).FirstOrDefault(l => l.Count > 0) ?? [];
        var makers = (kind == OwnedTitle.Game ? Items("P178", "P123") : kind == OwnedTitle.BoardGame ? Items("P123", "P178", "P176") : Items("P176", "P1716", "P178")).Take(2).ToList();
        var genres = ShelfKind.IsDevice(kind) ? [] : Items("P136").Take(3).ToList();
        var names = makers.Concat(genres).Distinct().ToList() is { Count: > 0 } ids ? await NamesAsync(http, ids, ct) : [];
        string? Named(List<string> list) => string.Join(", ", list.Select(i => names.GetValueOrDefault(i)).OfType<string>()) is { Length: > 0 } all ? all : null;

        int? Year(string property) => Values(claims, property).Select(v => Text(v, "time")).OfType<string>()
            .Select(t => t.Length > 5 && int.TryParse(t.AsSpan(1, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : 0).Where(y => y > 1800).DefaultIfEmpty().Min() is > 0 and var first ? first : null;
        int? Amount(string property, string? unit = null) => Values(claims, property)
            .Where(v => unit is null || Text(v, "unit")?.EndsWith("/" + unit, StringComparison.Ordinal) == true)
            .Select(v => double.TryParse(Text(v, "amount"), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? (int)n : 0).FirstOrDefault(n => n > 0) is > 0 and var amount ? amount : null;

        var (least, most) = (Amount("P1872"), Amount("P1873"));
        return new TitleFacts(Named(makers), Year("P577") ?? Year("P571"), Named(genres) is { } g ? char.ToUpper(g[0], CultureInfo.CurrentCulture) + g[1..] : null,
            (least, most) switch { (null, null) => null, ({ } a, { } b) when a != b => $"{a} to {b}", var (a, b) => $"{a ?? b}" },
            Amount("P2047", Minutes) is { } length && kind == OwnedTitle.BoardGame ? $"{length} min" : null,
            Values(claims, "P18").Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()).FirstOrDefault());
    }

    private static async Task<Dictionary<string, string>> NamesAsync(HttpClient http, List<string> items, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await AskAsync(http,
            $"https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&props=labels&languages=en&ids={string.Join("%7C", items)}", ct));
        return items.Select(i => (Item: i, Name: Path(doc.RootElement, "entities", i, "labels", "en", "value"))).Where(n => n.Name is { ValueKind: JsonValueKind.String })
            .ToDictionary(n => n.Item, n => n.Name!.Value.GetString()!);
    }

    internal static async Task<string> AskAsync(HttpClient http, string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", "Disctop/1.0 (desktop music player)"); // one without a name is refused
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    internal static JsonElement? Path(JsonElement from, params string[] names)
    {
        foreach (var name in names)
            if (from.ValueKind != JsonValueKind.Object || !from.TryGetProperty(name, out from))
                return null;
        return from;
    }

    private static string? Text(JsonElement e, string name) => Path(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;

    /// <summary>The values of one property, the preferred first and none that is marked wrong.</summary>
    private static IEnumerable<JsonElement> Values(JsonElement claims, string property) => Path(claims, property) is { ValueKind: JsonValueKind.Array } list
        ? list.EnumerateArray().Where(c => Text(c, "rank") != "deprecated").OrderByDescending(c => Text(c, "rank") == "preferred")
            .Select(c => Path(c, "mainsnak", "datavalue", "value")).OfType<JsonElement>() : [];
}
