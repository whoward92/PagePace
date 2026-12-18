using System.Net;
using Microsoft.Extensions.Time.Testing;
using LastPageBy.Core;
using LastPageBy.Core.Books;

namespace LastPageBy.Tests;

/// <summary>Responses are cut-down copies of real ones from openlibrary.org.</summary>
public class OpenLibraryClientTests
{
    private const string DuneIsbn = "9780441013593";

    private const string DuneEdition = """
        {"title":"Dune","authors":[{"key":"/authors/OL79034A"}],"works":[{"key":"/works/OL893414W"}],
         "covers":[-1,15202648],"number_of_pages":528,"isbn_13":["9780441013593"]}
        """;

    // The same ISBN is filed under two works. The second has no business winning.
    private const string DuneWorks = """
        {"numFound":2,"docs":[
          {"author_name":["Someone Else"],"cover_i":15265842,"key":"/works/OL46110345W","number_of_pages_median":896,"title":"Dune"},
          {"author_name":["Frank Herbert"],"cover_i":11481354,"first_publish_year":1965,"key":"/works/OL893414W","number_of_pages_median":605,"title":"Dune"}]}
        """;

    [Fact]
    public async Task Isbn_lookup_takes_pages_from_the_edition_and_names_from_the_matching_work()
    {
        var site = new FakeSite { ["/isbn/"] = DuneEdition, ["/search.json"] = DuneWorks };

        var book = Assert.Single(await site.RunAsync(c => c.SearchAsync("0-441-01359-7")));

        Assert.Equal("Dune", book.Title);
        Assert.Equal("Frank Herbert", book.Authors);
        Assert.Equal(DuneIsbn, book.Isbn);
        Assert.Equal(528, book.Pages);
        Assert.False(book.IsPageCountEstimated);
        Assert.Equal(15202648, book.CoverId);
        Assert.Equal("/works/OL893414W", book.WorkKey);
    }

    [Fact]
    public async Task Edition_without_a_page_count_falls_back_to_the_typical_one_marked_as_a_guess()
    {
        var site = new FakeSite
        {
            ["/isbn/"] = """{"title":"Dune","works":[{"key":"/works/OL893414W"}]}""",
            ["/search.json"] = DuneWorks,
        };

        var book = await site.RunAsync(c => c.FindByIsbnAsync(DuneIsbn));

        Assert.Equal(605, book!.Pages);
        Assert.True(book.IsPageCountEstimated);
        Assert.Equal(11481354, book.CoverId);
    }

    [Fact]
    public async Task Unknown_isbn_finds_nothing()
    {
        var site = new FakeSite { ["/search.json"] = """{"numFound":0,"docs":[]}""" };
        Assert.Empty(await site.RunAsync(c => c.SearchAsync(DuneIsbn)));
    }

    [Fact]
    public async Task Title_search_marks_page_counts_as_guesses_and_skips_unusable_entries()
    {
        var site = new FakeSite
        {
            ["/search.json"] = """
                {"docs":[
                  {"title":"Dune","author_name":["Frank Herbert","Frank Herbert","A","B","C"],"number_of_pages_median":605,"key":"/works/OL893414W"},
                  {"author_name":["No title"]},
                  {"title":"Odd","author_name":"not a list","number_of_pages_median":"many","cover_i":-1}]}
                """,
        };

        var books = await site.RunAsync(c => c.SearchAsync("dune & co?"));

        Assert.Equal(2, books.Count);
        Assert.Equal("Frank Herbert, A, B", books[0].Authors);
        Assert.True(books[0].IsPageCountEstimated);
        Assert.Equal(("Odd", "", null, null), (books[1].Title, books[1].Authors, books[1].Pages, books[1].CoverId));
        Assert.Contains("q=dune%20%26%20co%3F&", Assert.Single(site.Requests).Url);
    }

    [Theory]
    [InlineData("ab", "at least 3")]
    [InlineData("9780441013594", "doesn't add up")]
    public async Task Hopeless_searches_are_refused_without_asking_the_site(string text, string message)
    {
        var site = new FakeSite();
        var error = await Assert.ThrowsAsync<TrackerException>(() => site.RunAsync(c => c.SearchAsync(text)));
        Assert.Contains(message, error.Message);
        Assert.Empty(site.Requests);
    }

    [Fact]
    public async Task Problems_reaching_the_site_are_explained()
    {
        var offline = new FakeSite { Failure = new HttpRequestException("no network") };
        Assert.Contains("Can't reach", (await Fails(offline)).Message);

        var busy = new FakeSite { Status = HttpStatusCode.TooManyRequests, ["/search.json"] = "slow down" };
        Assert.Contains("busy", (await Fails(busy)).Message);

        var garbled = new FakeSite { ["/search.json"] = "<html>Sorry</html>" };
        Assert.Contains("unexpected", (await Fails(garbled)).Message);

        var halfAnswer = new FakeSite { ["/search.json"] = """{"error":"overloaded"}""" };
        Assert.Contains("unexpected", (await Fails(halfAnswer)).Message);

        var noAnswer = new FakeSite();
        Assert.Contains("unexpected", (await Fails(noAnswer)).Message);

        static Task<TrackerException> Fails(FakeSite site) =>
            Assert.ThrowsAsync<TrackerException>(() => site.RunAsync(c => c.SearchAsync("dune")));
    }

    [Fact]
    public async Task Requests_are_at_least_a_second_apart_and_name_only_the_app()
    {
        var site = new FakeSite { ["/isbn/"] = DuneEdition, ["/search.json"] = DuneWorks };

        await site.RunAsync(async c =>
        {
            await c.FindByIsbnAsync(DuneIsbn);
            await c.SearchAsync("dune");
            return true;
        });

        Assert.Equal(3, site.Requests.Count);
        Assert.All(site.Requests.Zip(site.Requests.Skip(1)),
            pair => Assert.True(pair.Second.At - pair.First.At >= TimeSpan.FromSeconds(1)));
        Assert.All(site.Requests, r => Assert.Equal("LastPageBy/1.0", r.UserAgent));
    }

    [Fact]
    public async Task Covers_must_be_real_pictures()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];
        var site = new FakeSite { CoverBytes = jpeg };
        Assert.Equal(jpeg, await site.RunAsync(c => c.GetCoverAsync(5, large: true)));
        Assert.EndsWith("/b/id/5-L.jpg?default=false", Assert.Single(site.Requests).Url);

        site.CoverBytes = "<html>not a picture</html>"u8.ToArray();
        Assert.Null(await site.RunAsync(c => c.GetCoverAsync(5, large: true)));

        site.CoverBytes = new byte[6 * 1024 * 1024];
        jpeg.CopyTo(site.CoverBytes, 0);
        Assert.Null(await site.RunAsync(c => c.GetCoverAsync(5, large: true)));

        site.CoverBytes = null;
        Assert.Null(await site.RunAsync(c => c.GetCoverAsync(5, large: true)));
    }

    /// <summary>Stands in for openlibrary.org. Paths with no response set answer "not found".</summary>
    private sealed class FakeSite : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _responses = [];
        private readonly FakeTimeProvider _clock = new();

        public List<(string Url, string UserAgent, DateTimeOffset At)> Requests { get; } = [];

        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

        public Exception? Failure { get; init; }

        public byte[]? CoverBytes { get; set; }

        public string this[string path]
        {
            set => _responses[path] = value;
        }

        public async Task<T> RunAsync<T>(Func<OpenLibraryClient, Task<T>> action)
        {
            using var http = new HttpClient(this, disposeHandler: false);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LastPageBy/1.0");

            // Only the gap between requests waits on this clock, so keep nudging it until the work is done.
            var work = action(new OpenLibraryClient(http, _clock));
            while (!work.IsCompleted)
            {
                _clock.Advance(TimeSpan.FromMilliseconds(100));
                await Task.Delay(1);
            }

            return await work;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var uri = request.RequestUri!;
            Requests.Add((uri.AbsoluteUri, request.Headers.UserAgent.ToString(), _clock.GetUtcNow()));
            if (Failure is not null)
                throw Failure;

            HttpContent? content = uri.AbsolutePath.StartsWith("/b/id/", StringComparison.Ordinal)
                ? CoverBytes is null ? null : new ByteArrayContent(CoverBytes)
                : _responses.Where(r => uri.AbsolutePath.StartsWith(r.Key, StringComparison.Ordinal))
                    .Select(r => new StringContent(r.Value)).FirstOrDefault();
            return Task.FromResult(content is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(Status) { Content = content });
        }
    }
}
