using System.Net;
using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

/// <summary>Edition, other title, genre, synopsis and place (docs/owned-discs.md), and posters found by TMDB's number.</summary>
public sealed class TitleDetailsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("details-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static OwnedTitle Love => new(OwnedTitle.Movie, "dvd", "Love Actually", 2003, Edition: "Full Screen", Genre: "Comedy/Drama, Romance",
        Synopsis: "Ten stories at Christmas.", Place: "5", Aka: "Love, Actually");

    [Fact]
    public void DetailsAreSavedAndReadBackAndAreNotPartOfTheKey()
    {
        var titles = new OwnedTitles(_dir);
        titles.Add(Love);
        var back = new OwnedTitles(_dir).All().Single();
        Assert.Equal(("Full Screen", "Comedy/Drama, Romance", "Ten stories at Christmas.", "5", "Love, Actually"),
            (back.Edition, back.Genre, back.Synopsis, back.Place, back.Aka));
        Assert.Equal(new OwnedTitle(OwnedTitle.Movie, "dvd", "Love Actually", 2003).Key, back.Key);
        Assert.Null(back.More); // known now, so not kept as unknown
        Assert.Equal(["Comedy", "Drama", "Romance"], back.Genres);
        var line = File.ReadAllLines(Path.Combine(_dir, "owned-titles.jsonl")).Last();
        Assert.Contains("\"place\":\"5\"", line);
        Assert.Contains("\"edition\":\"Full Screen\"", line);
    }

    [Fact]
    public void AddingItAgainWithoutDetailsKeepsThem()
    {
        var titles = new OwnedTitles(_dir);
        titles.Add(Love);
        titles.Add(new OwnedTitle(OwnedTitle.Movie, "dvd", "Love Actually", 2003));
        Assert.Equal("5", titles.All().Single().Place);
    }

    [Fact]
    public void CorrectingLeavesAClearedDetailEmpty()
    {
        var titles = new OwnedTitles(_dir);
        titles.Add(Love);
        var was = titles.All().Single();
        titles.Correct(was, was with { Place = "7", Edition = null });
        var now = titles.All().Single();
        Assert.Equal(("7", null), (now.Place, now.Edition));
    }

    [Theory]
    [InlineData("box 5", true)]
    [InlineData("christmas", true)]
    [InlineData("romance love", true)]
    [InlineData("horror", false)]
    public void SearchLooksInEveryDetail(string typed, bool found) =>
        Assert.Equal(found, (Love with { Place = "Box 5" }).Matches(typed));

    private sealed class Answers(Func<string, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!.PathAndQuery);
            var (code, body) = answer(request.RequestUri.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
        }
    }

    private const string Token = "eyJhbGciOiJI.eyJhdWQiOiIwMTIzNDU2Nzg5YWJjZGVm.c2lnbmF0dXJlLXNpZ25hdHVyZQ";

    [Fact]
    public async Task TmdbsNumberFindsThePosterWhateverTheName()
    {
        var answers = new Answers(path => path.StartsWith("/3/movie/4232") ? (HttpStatusCode.OK, """{"id":4232,"poster_path":"/scream.jpg"}""")
            : (HttpStatusCode.OK, """{"results":[]}"""));
        var client = new PosterClient(new HttpClient(answers), Token);
        Assert.Equal("/scream.jpg", await client.FindAsync(new OwnedTitle(OwnedTitle.Movie, "dvd", "Screem", 1996), default, 4232));
        Assert.Single(answers.Asked);
    }

    [Fact]
    public async Task AnUnknownNumberFallsBackToTheNameThenTheOtherTitle()
    {
        var answers = new Answers(path => path.StartsWith("/3/movie/") ? (HttpStatusCode.NotFound, "{}")
            : path.Contains("query=Leon") ? (HttpStatusCode.OK, """{"results":[{"title":"Leon","release_date":"1994-09-14","poster_path":"/leon.jpg"}]}""")
            : (HttpStatusCode.OK, """{"results":[]}"""));
        var client = new PosterClient(new HttpClient(answers), Token);
        var title = new OwnedTitle(OwnedTitle.Movie, "dvd", "The Professional", 1994, Aka: "Leon");
        Assert.Equal("/leon.jpg", await client.FindAsync(title, default, 999));
    }

    [Fact]
    public void TmdbsNumberIsReadFromWikidata()
    {
        const string json = """{"claims":{"P4947":[{"mainsnak":{"datavalue":{"value":"4232","type":"string"}}}]}}""";
        Assert.Equal(4232, TitleLookup.Tmdb(json, tv: false));
        Assert.Null(TitleLookup.Tmdb(json, tv: true));
        Assert.Null(TitleLookup.Tmdb("""{"claims":{}}""", tv: false));
    }
}
