using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

public sealed class BelongingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("belongings-").FullName;

    public BelongingsTests() => Directory.CreateDirectory(Path.Combine(_dir, "synced"));

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private Belongings Device(string name) => new(Path.Combine(_dir, name), Path.Combine(_dir, "synced"));

    private static readonly Belonging Dvd = new("movie", "dvd", "Example Movie", Year: 1999);
    private static readonly Belonging BluRay = Dvd with { Format = "bluray" };

    private static void Set(Belongings b, Belonging thing, string? who = null, decimal? amount = null, string currency = "USD") =>
        b.Set(thing, who, who is null ? null : new DateOnly(2000, 1, 2), null, amount, currency, null);

    [Fact]
    public void Each_copy_has_its_own_loan_and_price()
    {
        var pc = Device("pc");
        Set(pc, Dvd, "Person A", 1m);
        Set(pc, BluRay, amount: 2m);
        Assert.Equal("Person A", pc.Find(Dvd, BelongingNote.Loan)!.Who);
        Assert.Null(pc.Find(BluRay, BelongingNote.Loan));
        Assert.Equal(2m, pc.Find(BluRay, BelongingNote.Paid)!.Money);
    }

    [Fact]
    public void A_return_on_one_device_ends_the_loan_and_names_no_one()
    {
        var phone = Device("phone");
        Set(phone, Dvd, "Person A", 1m);
        var pc = Device("pc");
        Set(pc, Dvd, null, 1m);
        phone.Read();
        Assert.Empty(phone.Loans());
        Assert.Equal(1m, phone.Find(Dvd, BelongingNote.Paid)!.Money);
        var mine = File.ReadAllText(Path.Combine(_dir, "pc", "belongings.jsonl"));
        Assert.Contains("\"removed\":true", mine);
        Assert.DoesNotContain("Person A", mine);
        Assert.DoesNotContain("\"what\":\"paid\"", mine); // unchanged, so not written again
    }

    [Theory]
    [InlineData("disc")]
    [InlineData("movie")]
    [InlineData("item")]
    public void Facts_follow_a_new_name(string kind)
    {
        var was = new Belonging(kind, kind == "disc" ? "cd" : "Old", "Example", kind == "disc" ? "Band" : null);
        var now = kind == "item" ? was with { Format = "New" } : was with { Title = "Example, corrected" };
        var pc = Device("pc");
        Set(pc, was, "Person A", 3m);
        pc.Move(was, now);
        Assert.Null(pc.Find(was, BelongingNote.Loan));
        Assert.Equal("Person A", pc.Find(now, BelongingNote.Loan)!.Who);
        Assert.Equal(3m, pc.Find(now, BelongingNote.Paid)!.Money);
        Assert.Single(pc.Loans());
    }

    [Fact]
    public void The_list_totals_each_currency_alone_escapes_text_and_names_no_borrower()
    {
        var pc = Device("pc");
        Set(pc, Dvd, "Person A", 10m);
        Set(pc, BluRay, amount: 5m);
        var record = new OwnedDisc("record", "A & B", "<script>");
        Set(pc, Belonging.Of(record), amount: 7m, currency: "eur");
        var html = InsuranceList.Html([record], [new("movie", "dvd", "Example Movie", 1999), new("movie", "bluray", "Example Movie", 1999)], pc, new DateTime(2000, 1, 2));
        Assert.Contains($"Paid in all: {InsuranceList.Money(7, "EUR")}, {InsuranceList.Money(15, "USD")}", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("A &amp; B", html);
        Assert.DoesNotContain("Person A", html);
    }

    [Fact]
    public void The_list_says_what_had_been_paid_by_each_month()
    {
        var pc = Device("pc");
        pc.Set(Dvd, null, null, null, 10m, "USD", new DateOnly(2025, 3, 5));
        pc.Set(BluRay, null, null, null, 5m, "USD", new DateOnly(2026, 1, 20));
        var html = InsuranceList.Html([], [new("movie", "dvd", "Example Movie", 1999), new("movie", "bluray", "Example Movie", 1999)], pc, new DateTime(2026, 2, 1));

        Assert.Contains($"<tr><td>2025-03</td><td class=\"n\">{10m.ToString("N2")}</td></tr>", html);
        Assert.Contains($"<tr><td>2026-01</td><td class=\"n\">{15m.ToString("N2")}</td></tr>", html);
    }

    [Fact]
    public void Returning_leaves_a_price_written_another_way_alone()    {
        var folder = HistoryFiles.FolderIn(Path.Combine(_dir, "synced"), "discs");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "belongings-phone.jsonl"), """
            {"type":"discus-belongings","version":1,"device":"phone","name":"Phone"}
            {"what":"loan","kind":"movie","format":"dvd","title":"Example Movie","year":1999,"who":"Person A","changedAt":1}
            {"what":"paid","kind":"movie","format":"dvd","title":"Example Movie","year":1999,"amount":"12.5","currency":"USD","changedAt":1}

            """);
        var pc = Device("pc");
        pc.Set(Dvd, "Person A", null, null, 12.50m, "USD", null);
        Assert.False(File.Exists(Path.Combine(_dir, "pc", "belongings.jsonl"))); // nothing changed
        pc.Returned(Dvd);
        Assert.Empty(pc.Loans());
        Assert.DoesNotContain("\"paid\"", File.ReadAllText(Path.Combine(_dir, "pc", "belongings.jsonl")));
    }
}
