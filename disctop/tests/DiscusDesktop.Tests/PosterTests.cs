using System.Net;
using DiscusDesktop.Core;
using Xunit;

namespace DiscusDesktop.Tests;

public sealed class PosterTests : IDisposable
{
    private const string Token = "eyJhbGciOiJI.eyJhdWQiOiIwMTIzNDU2Nzg5YWJjZGVm.c2lnbmF0dXJlLXNpZ25hdHVyZQ";

    private readonly string _dir = Directory.CreateTempSubdirectory("posters-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class Answers(Func<string, string> body, HttpStatusCode code = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<(string Address, string? Auth)> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString()));
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body(request.RequestUri.PathAndQuery)) });
        }
    }

    private static (PosterClient Client, Answers Asked) Tmdb(string body, HttpStatusCode code = HttpStatusCode.OK) => Tmdb(_ => body, code);

    private static (PosterClient Client, Answers Asked) Tmdb(Func<string, string> body, HttpStatusCode code = HttpStatusCode.OK)
    {
        var answers = new Answers(body, code);
        return (new PosterClient(new HttpClient(answers), Token), answers);
    }

    private static OwnedTitle Movie(string title, int? year = null) => new(OwnedTitle.Movie, "dvd", title, year);

    private const string Dunes = """
        {"results":[
          {"title":"Dune: Part Two","release_date":"2024-02-27","poster_path":"/two.jpg"},
          {"title":"Dune","release_date":"2021-09-15","poster_path":"/new.jpg"},
          {"title":"Dune","release_date":"1984-12-14","poster_path":"/old.jpg"}]}
        """;

    [Theory]
    [InlineData(1984, "/old.jpg")]
    [InlineData(1985, "/old.jpg")] // another country's year
    [InlineData(2021, "/new.jpg")]
    [InlineData(1999, null)]       // rather none than a wrong one
    [InlineData(null, "/new.jpg")]
    public async Task ThePosterIsOfTheSameNameAndYear(int? year, string? path)
    {
        var (tmdb, asked) = Tmdb(Dunes);
        Assert.Equal(path, await tmdb.FindAsync(Movie("DUNE", year)));
        Assert.All(asked.Asked, a =>
        {
            Assert.Equal($"Bearer {Token}", a.Auth);
            Assert.DoesNotContain(Token, a.Address);
            Assert.StartsWith("https://api.themoviedb.org/3/search/movie?", a.Address);
        });
    }

    [Theory]
    [InlineData("Fargo, season 1", "Fargo")]
    [InlineData("Fargo: The Complete First Season", "Fargo")]
    [InlineData("Fargo - Seasons 1-3", "Fargo")]
    [InlineData("Fargo (Season 2)", "Fargo")]
    [InlineData("Fargo: The Complete Seventh Season", "Fargo")]
    [InlineData("Fargo: Season One", "Fargo")]
    [InlineData("Fargo: The Complete Series", "Fargo")]
    [InlineData("Fargo", "Fargo")]
    public async Task ASeasonShowsThePosterOfItsShow(string title, string asks)
    {
        var (tmdb, asked) = Tmdb("""{"results":[{"name":"Fargo","first_air_date":"2014-04-15","poster_path":"/fargo.jpg"},{"name":"Fargo","first_air_date":"2030-01-01","poster_path":"/later.jpg"}]}""");
        Assert.Equal("/fargo.jpg", await tmdb.FindAsync(Movie(title, 2015) with { Tv = true }));
        Assert.EndsWith($"3/search/tv?include_adult=false&query={asks}", Assert.Single(asked.Asked).Address);
    }

    [Fact]
    public async Task OddAnswersAreRefusedWithoutTheToken()
    {
        Assert.Null(await Tmdb("""{"results":[{"title":"Dune","release_date":"","poster_path":null},{"title":"Dune","poster_path":"//evil.example/x.jpg"},5]}""").Client.FindAsync(Movie("Dune")));
        foreach (var odd in new[] { "", "[]", "{}", """{"results":{}}""" })
            await Assert.ThrowsAsync<PosterException>(() => Tmdb(odd).Client.FindAsync(Movie("Dune")));
        var error = await Assert.ThrowsAsync<PosterException>(() => Tmdb("{}", HttpStatusCode.Unauthorized).Client.CheckAsync());
        Assert.True(error.Refused);
        Assert.DoesNotContain(Token, error.ToString());
        Assert.False((await Assert.ThrowsAsync<PosterException>(() => Tmdb("{}", HttpStatusCode.TooManyRequests).Client.CheckAsync())).Refused);
        Assert.True(PosterClient.IsToken(Token));
        Assert.False(PosterClient.IsToken("0123456789abcdef0123456789abcdef")); // the short key
    }

    [Fact]
    public void NothingIsKeptForSixMonths()
    {
        var now = new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc);
        PosterList Open() => new(_dir, () => now);
        var list = Open();
        list.Set(Movie("Dune", 1984), "/old.jpg");
        list.Set(Movie("Nobody Knows It"), null);
        list.Save();

        now = now.AddDays(20);
        list = Open();
        Assert.Equal("/old.jpg", list.Of(Movie("dune", 1984)));
        Assert.False(list.Needs(Movie("Dune", 1984)));
        Assert.False(list.Needs(Movie("Nobody Knows It")));
        Assert.True(list.Needs(Movie("Dune", 2021)));

        now = now.AddDays(20); // had none 40 days ago
        Assert.True(list.Needs(Movie("Nobody Knows It")));

        now = now.AddDays(111); // 151 days
        Assert.Null(Open().Of(Movie("Dune", 1984)));
        Assert.DoesNotContain("old.jpg", File.ReadAllText(Path.Combine(_dir, "posters.json"))); // gone from the disk too

        list = Open();
        list.Set(Movie("Dune", 1984), "/old.jpg");
        list.Save();
        list.Forget();
        Assert.Empty(Directory.GetFiles(_dir));
        Assert.Null(Open().Of(Movie("Dune", 1984)));
    }
}
