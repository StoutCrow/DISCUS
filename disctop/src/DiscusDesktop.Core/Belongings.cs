using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiscusDesktop.Core;

/// <summary>One thing on a shelf, of any kind, as a loan or a price names it.</summary>
public sealed record Belonging(string Kind, string Format, string Title, string? Artist = null, int? Year = null)
{
    public const string Disc = "disc";

    public static Belonging Of(OwnedDisc disc) => new(Disc, disc.Format, disc.Album, disc.Artist);

    public static Belonging Of(OwnedTitle title) => new(title.Kind, title.Format, title.Title, Year: title.Year);
}

/// <summary>A loan or a price paid: a line of the format in docs/owned-discs.md, "Lending and prices". Private: never logged or sent.</summary>
public sealed record BelongingNote(string What, string Kind, string Format, string Title, string? Artist = null, int? Year = null,
    string? Who = null, string? Date = null, string? Due = null, string? Amount = null, string? Currency = null,
    long ChangedAt = 0, bool? Removed = null) : ISharedLine
{
    public const string Loan = "loan", Paid = "paid";

    /// <summary>What a newer version wrote and this one does not know; it is kept.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? More { get; init; }

    [JsonIgnore]
    public string Key => KeyOf(Thing, What);

    [JsonIgnore]
    public Belonging Thing => new(Kind, Format, Title, Artist, Year);

    /// <summary>The amount as a number, or null when there is none that can be read.</summary>
    [JsonIgnore]
    public decimal? Money => decimal.TryParse(Amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : null;

    public static string KeyOf(Belonging thing, string what) => $"{thing.Kind}|{OwnedTitle.Plain(thing.Format)}|"
        + (thing.Kind == Belonging.Disc ? OwnedDisc.KeyOf(thing.Artist, thing.Title) + "|" : $"{OwnedTitle.Plain(thing.Title)}|{thing.Year}")
        + $"|{what}";
}

/// <summary>Who has borrowed what and what was paid, shared between the person's own devices like <see cref="OwnedTitles"/>.
/// Not for use from several threads.</summary>
public sealed class Belongings(string settingsDir, string? sharedRoot = null)
    : SharedLines<BelongingNote>(settingsDir, sharedRoot, "belongings.jsonl", "discus-belongings", "belongings-", "Your loans and prices")
{
    protected override bool Good(BelongingNote n) =>
        !string.IsNullOrWhiteSpace(n.What) && !string.IsNullOrWhiteSpace(n.Kind) && !string.IsNullOrWhiteSpace(n.Format)
        && !string.IsNullOrWhiteSpace(n.Title)
        && (n.Removed == true || n.What switch
        {
            BelongingNote.Loan => !string.IsNullOrWhiteSpace(n.Who),
            BelongingNote.Paid => n.Money is not null && !string.IsNullOrWhiteSpace(n.Currency),
            _ => true,
        });

    protected override IEnumerable<BelongingNote> Ordered(IEnumerable<BelongingNote> lines) =>
        lines.OrderBy(n => n.ChangedAt).ThenBy(n => n.Key, StringComparer.Ordinal);

    private IEnumerable<BelongingNote> Open() => Winners().Values.Where(n => n.Removed != true);

    /// <summary>The loan or the price of this thing as it is now, or null.</summary>
    public BelongingNote? Find(Belonging thing, string what) =>
        Winners().TryGetValue(BelongingNote.KeyOf(thing, what), out var n) && n.Removed != true ? n : null;

    /// <summary>Everything lent out, the longest first. Taken from the loans, so one of a thing no longer on the shelf shows too.</summary>
    public IReadOnlyList<BelongingNote> Loans() => Open().Where(n => n.What == BelongingNote.Loan)
        .OrderBy(n => n.Date ?? "9999").ThenBy(n => n.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Notes the loan and the price of one thing. An empty <paramref name="who"/> means it is back; a null
    /// <paramref name="amount"/> takes the price away. Only what changed is written.</summary>
    public void Set(Belonging thing, string? who, DateOnly? lent, DateOnly? due, decimal? amount, string currency, DateOnly? bought)
    {
        var winners = Winners();
        var changes = new List<BelongingNote>();
        var loan = Line(thing, BelongingNote.Loan);
        Put(string.IsNullOrWhiteSpace(who) ? null : loan with { Who = who.Trim(), Date = Day(lent), Due = Day(due) }, loan);
        var paid = Line(thing, BelongingNote.Paid);
        Put(amount is not { } n ? null : paid with
        {
            Amount = n.ToString("0.00##", CultureInfo.InvariantCulture),
            Currency = currency.Trim().ToUpperInvariant(),
            Date = Day(bought),
        }, paid);
        if (changes.Count > 0)
            Save(changes);

        void Put(BelongingNote? now, BelongingNote empty)
        {
            var before = winners.GetValueOrDefault(empty.Key);
            var there = before is { Removed: not true } ? before : null;
            if (now is null)
            {
                if (there is not null)
                    changes.Add(Stamp(Gone(there), before));
            }
            else if (there is null || (now.Who, now.Date, now.Due, now.Money, now.Currency) != (there.Who, there.Date, there.Due, there.Money, there.Currency))
                changes.Add(Stamp(now with { More = there?.More }, before));
        }
    }

    /// <summary>Ends the loan of this thing; its price is not touched.</summary>
    public void Returned(Belonging thing)
    {
        if (Find(thing, BelongingNote.Loan) is { } loan)
            Save([Stamp(Gone(loan), loan)]);
    }

    /// <summary>A thing was corrected or renamed: its loan and price go with it. What the new names already have stays.</summary>
    public void Move(Belonging from, Belonging to)
    {
        if (from == to)
            return;
        var winners = Winners();
        var changes = new List<BelongingNote>();
        foreach (var note in winners.Values.Where(n => n.Removed != true && n.Key == BelongingNote.KeyOf(from, n.What)).ToList())
        {
            var now = note with { Kind = to.Kind, Format = to.Format, Title = to.Title, Artist = to.Artist, Year = to.Year };
            var before = winners.GetValueOrDefault(now.Key);
            if (now.Key == note.Key)
                changes.Add(Stamp(now, note)); // only the spelling: shown under the new one
            else
            {
                if (before is null or { Removed: true })
                    changes.Add(Stamp(now, before));
                changes.Add(Stamp(Gone(note), note));
            }
        }
        if (changes.Count > 0)
            Save(changes);
    }

    /// <summary>Counts the lines that are not here. With <paramref name="into"/> the changed file is written there, not to the real one.
    /// What was taken away after the backup was made stays away, or a returned loan would be lent out again.</summary>
    internal int PutBack(IEnumerable<BelongingNote> notes, string? into)
    {
        var now = Winners();
        return PutBack(notes.Where(n => !(now.TryGetValue(n.Key, out var w) && w.Removed == true && w.ChangedAt > n.ChangedAt)), into,
            (here, n) => Stamp(n, here.GetValueOrDefault(n.Key)));
    }

    private static BelongingNote Line(Belonging t, string what) =>
        new(what, t.Kind, t.Format, t.Title, t.Kind == Belonging.Disc ? t.Artist ?? "" : null, t.Kind == Belonging.Disc ? null : t.Year);

    /// <summary>A removed line says which fact is gone, and no name or figure.</summary>
    private static BelongingNote Gone(BelongingNote n) =>
        n with { Who = null, Date = null, Due = null, Amount = null, Currency = null, Removed = true };

    private static BelongingNote Stamp(BelongingNote n, BelongingNote? before) =>
        n with { ChangedAt = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), (before?.ChangedAt ?? 0) + 1) };

    private static string? Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>The list of what is owned and what was paid, as one page a browser can open and print, for insurance. It names no
/// borrower and loads nothing from anywhere.</summary>
public static class InsuranceList
{
    private sealed record Item(string Shelf, int Order, string Title, string By, string Format, int? Year, string Barcode, int Count, BelongingNote? Paid);

    public static string Html(IEnumerable<OwnedDisc> discs, IEnumerable<OwnedTitle> titles, Belongings notes, DateTime now)
    {
        string[] formats = ["record", "cd", "tape"];
        var items = discs.Select(d => new Item(d.Format switch { "cd" => "CDs", "tape" => "Tapes", _ => "Records" }, Array.IndexOf(formats, d.Format),
                d.Album, d.Artist, d.Format switch { "cd" => "CD", "tape" => "Tape", _ => "Record" }, d.Year, d.Barcode ?? "", 1,
                notes.Find(Belonging.Of(d), BelongingNote.Paid)))
            .Concat(titles.Select(t => new Item(t.Kind == OwnedTitle.Item ? t.Format : ShelfKind.Of(t.Kind).Shelf,
                formats.Length + ShelfKind.All.ToList().FindIndex(k => k.Word == ShelfKind.ShelfOf(t.Kind)), t.Title, t.By ?? "",
                t.Kind == OwnedTitle.Item ? "" : t.FormatName, t.Year, t.Barcode ?? "", t.Count ?? 1,
                notes.Find(Belonging.Of(t), BelongingNote.Paid))))
            .ToList();

        var page = new StringBuilder("""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><title>Insurance list</title>
            <style>
            body{font:13px "Segoe UI",sans-serif;margin:24px;color:#111;background:#fff}
            h1{font-size:22px;margin:0 0 4px}h2{font-size:15px;margin:24px 0 6px}
            table{border-collapse:collapse;width:100%}th,td{border-bottom:1px solid #ccc;padding:3px 8px 3px 0;text-align:left;vertical-align:top}
            td.n,th.n{text-align:right;white-space:nowrap}thead{display:table-header-group}tr{break-inside:avoid}
            </style></head><body>
            <h1>Insurance list</h1>

            """);
        var unpriced = items.Where(i => i.Paid is null).Sum(i => i.Count);
        page.Append($"<p>Made {E(now.ToString("D", CultureInfo.CurrentCulture))}. {items.Sum(i => i.Count)} things");
        if (unpriced > 0)
            page.Append($", {unpriced} without a price");
        page.Append($".</p>\n<p><strong>Paid in all: {E(Totals(items))}</strong></p>\n");
        AppendMonths(page, items);
        foreach (var shelf in items.GroupBy(i => (i.Order, Name: i.Shelf.ToUpperInvariant())).OrderBy(g => g.Key.Order).ThenBy(g => g.Key.Name, StringComparer.CurrentCulture))
        {
            page.Append($"<h2>{E(shelf.First().Shelf)}: {E(Totals(shelf))}</h2>\n<table><thead><tr><th>Title</th><th>By</th><th>Format</th>"
                + "<th>Year</th><th>Barcode</th><th class=\"n\">How many</th><th>Bought</th><th class=\"n\">Paid</th></tr></thead><tbody>\n");
            foreach (var i in shelf.OrderBy(i => i.By, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase))
                page.Append($"<tr><td>{E(i.Title)}</td><td>{E(i.By)}</td><td>{E(i.Format)}</td><td>{i.Year}</td><td>{E(i.Barcode)}</td>"
                    + $"<td class=\"n\">{i.Count}</td><td>{E(i.Paid?.Date ?? "")}</td>"
                    + $"<td class=\"n\">{(i.Paid is { Money: { } m } p ? E(Money(m, p.Currency!)) : "")}</td></tr>\n");
            page.Append("</tbody></table>\n");
        }
        return page.Append("</body></html>\n").ToString();

        static string E(string s) => WebUtility.HtmlEncode(s);
    }

    /// <summary>What had been paid by the end of each month in which something was bought, one column of figures for each
    /// currency. Prices without a date cannot be placed in a month; they are counted from the start.</summary>
    private static void AppendMonths(StringBuilder page, IReadOnlyList<Item> items)
    {
        var priced = items.Where(i => i.Paid?.Money is not null).Select(i => i.Paid!).ToList();
        var months = priced.Where(p => p.Date is { Length: >= 7 }).Select(p => p.Date![..7]).Distinct().Order(StringComparer.Ordinal).ToList();
        if (months.Count < 2)
            return;
        var currencies = priced.Select(p => p.Currency!).Distinct().Order(StringComparer.Ordinal).ToList();
        page.Append("<h2>Paid, month by month</h2>\n<p>What you had paid in all by the end of each month, not what it would sell or cost today.");
        if (priced.Any(p => p.Date is not { Length: >= 7 }))
            page.Append(" Prices with no date are counted from the first month.");
        page.Append("</p>\n<table><thead><tr><th>Month</th>");
        foreach (var currency in currencies)
            page.Append($"<th class=\"n\">{WebUtility.HtmlEncode(currency)}</th>");
        page.Append("</tr></thead><tbody>\n");
        foreach (var month in months)
        {
            page.Append($"<tr><td>{WebUtility.HtmlEncode(month)}</td>");
            foreach (var currency in currencies)
            {
                var total = priced.Where(p => p.Currency == currency && (p.Date is not { Length: >= 7 } d || string.CompareOrdinal(d[..7], month) <= 0))
                    .Sum(p => p.Money!.Value);
                page.Append($"<td class=\"n\">{total.ToString("N2", CultureInfo.CurrentCulture)}</td>");
            }
            page.Append("</tr>\n");
        }
        page.Append("</tbody></table>\n");
    }

    public static string Money(decimal amount, string currency) => $"{amount.ToString("N2", CultureInfo.CurrentCulture)} {currency}";

    /// <summary>One total for each currency: two are never added together.</summary>
    private static string Totals(IEnumerable<Item> items)
    {
        var totals = items.Where(i => i.Paid?.Money is not null).GroupBy(i => i.Paid!.Currency!).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => Money(g.Sum(i => i.Paid!.Money!.Value), g.Key)).ToList();
        return totals.Count > 0 ? string.Join(", ", totals) : "no prices yet";
    }
}
