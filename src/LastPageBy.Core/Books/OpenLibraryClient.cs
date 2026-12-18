using System.Net;
using System.Text.Json;

namespace LastPageBy.Core.Books;

/// <summary>
/// Looks books up on openlibrary.org. Sends only what was searched for and the app's name.
/// Without contact details Open Library allows one request a second, so requests are spaced out.
/// </summary>
public sealed class OpenLibraryClient(HttpClient http, TimeProvider clock)
{
    public const int MaxResults = 20;

    private const string Site = "https://openlibrary.org";
    private const string CoverSite = "https://covers.openlibrary.org";
    private const string SearchFields = "key,title,author_name,first_publish_year,number_of_pages_median,cover_i";

    /// <summary>Covers are well under 1 MB. More than this is not a cover.</summary>
    private const int MaxCoverBytes = 5 * 1024 * 1024;

    private static readonly TimeSpan RequestGap = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly SemaphoreSlim _turn = new(1, 1);
    private DateTimeOffset _nextRequest = DateTimeOffset.MinValue;

    /// <summary>Searches by title, author or ISBN. An ISBN finds the exact edition.</summary>
    public async Task<IReadOnlyList<FoundBook>> SearchAsync(string text, CancellationToken cancel = default)
    {
        text = text.Trim();
        if (text.Length < 3)
            throw new TrackerException("Type at least 3 letters to search.");

        if (Isbn.ToIsbn13(text) is { } isbn)
            return await FindByIsbnAsync(isbn, cancel).ConfigureAwait(false) is { } book ? [book] : [];
        if (Isbn.LooksLikeIsbn(text))
            throw new TrackerException("That ISBN doesn't add up. Check the digits and try again.");

        return (await SearchWorksAsync(text, MaxResults, cancel).ConfigureAwait(false)).ToList();
    }

    /// <summary>Finds one edition, or null if the catalogue does not have it.</summary>
    public async Task<FoundBook?> FindByIsbnAsync(string isbn13, CancellationToken cancel = default)
    {
        // The edition has the right page count but only codes for its authors. The search has their names.
        using var edition = await GetJsonAsync($"{Site}/isbn/{isbn13}.json", cancel).ConfigureAwait(false);
        var works = (await SearchWorksAsync($"isbn:{isbn13}", 5, cancel).ConfigureAwait(false)).ToList();

        var workKey = edition is null ? null : FirstKey(edition.RootElement, "works");
        var work = works.FirstOrDefault(w => w.WorkKey == workKey) ?? works.FirstOrDefault();
        var title = (edition is null ? null : Text(edition.RootElement, "title")) ?? work?.Title;
        if (title is null)
            return null;

        var pages = edition is null ? null : Positive(edition.RootElement, "number_of_pages");
        return new FoundBook
        {
            Title = title,
            Authors = work?.Authors ?? string.Empty,
            Isbn = isbn13,
            Pages = pages ?? work?.Pages,
            IsPageCountEstimated = pages is null && work?.Pages is not null,
            FirstPublished = work?.FirstPublished,
            CoverId = (edition is null ? null : FirstPositive(edition.RootElement, "covers")) ?? work?.CoverId,
            WorkKey = workKey ?? work?.WorkKey,
        };
    }

    /// <summary>Downloads a cover, or returns null if there is none worth showing.</summary>
    public async Task<byte[]?> GetCoverAsync(int coverId, bool large, CancellationToken cancel = default)
    {
        // Covers asked for by their own number are not rate limited, so these skip the queue.
        var url = $"{CoverSite}/b/id/{coverId}-{(large ? "L" : "M")}.jpg?default=false";
        return await SendAsync(url, async response =>
        {
            if (response.Content.Headers.ContentLength > MaxCoverBytes)
                return null;

            var data = await ReadUpToAsync(response, MaxCoverBytes, cancel).ConfigureAwait(false);
            return data is not null && ImageExtension(data) is not null ? data : null;
        }, cancel).ConfigureAwait(false);
    }

    /// <summary>File extension matching the picture's real contents, or null if it is not a picture we use.</summary>
    public static string? ImageExtension(ReadOnlySpan<byte> data) => data switch
    {
        [0xFF, 0xD8, 0xFF, ..] => ".jpg",
        [0x89, 0x50, 0x4E, 0x47, ..] => ".png",
        _ => null,
    };

    private async Task<IEnumerable<FoundBook>> SearchWorksAsync(string query, int limit, CancellationToken cancel)
    {
        var url = $"{Site}/search.json?q={Uri.EscapeDataString(query)}&limit={limit}&fields={SearchFields}";
        using var json = await GetJsonAsync(url, cancel).ConfigureAwait(false);

        // Only a real, empty list means "no such book". Anything else is the site's fault, and must say so.
        if (json?.RootElement is not { ValueKind: JsonValueKind.Object } root ||
            !root.TryGetProperty("docs", out var docs) || docs.ValueKind != JsonValueKind.Array)
        {
            throw Unexpected();
        }

        // Read everything before the document is disposed.
        return docs.EnumerateArray().Select(ReadWork).OfType<FoundBook>().ToList();
    }

    private static FoundBook? ReadWork(JsonElement doc)
    {
        if (Text(doc, "title") is not { } title)
            return null;

        var pages = Positive(doc, "number_of_pages_median");
        return new FoundBook
        {
            Title = title,
            Authors = Names(doc, "author_name"),
            Pages = pages,
            IsPageCountEstimated = pages is not null,
            FirstPublished = Positive(doc, "first_publish_year"),
            CoverId = Positive(doc, "cover_i"),
            WorkKey = Text(doc, "key"),
        };
    }

    private async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken cancel)
    {
        await WaitForTurnAsync(cancel).ConfigureAwait(false);
        try
        {
            return await SendAsync(url, async response =>
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
                return await JsonDocument.ParseAsync(stream, cancellationToken: cancel).ConfigureAwait(false);
            }, cancel).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            throw Unexpected();
        }
    }

    private static TrackerException Unexpected() =>
        new("Open Library sent something unexpected. Try again later, or add the book yourself.");

    /// <summary>Null means "not found". Anything else that goes wrong becomes a message for the reader.</summary>
    private async Task<T?> SendAsync<T>(
        string url, Func<HttpResponseMessage, Task<T?>> read, CancellationToken cancel) where T : class
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Timeout);
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;
            if (!response.IsSuccessStatusCode)
                throw new TrackerException("Open Library is busy right now. Try again in a minute, or add the book yourself.");

            return await read(response).WaitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (
            ex is HttpRequestException or IOException || (ex is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            throw new TrackerException("Can't reach Open Library. Check your connection, or add the book yourself.");
        }
    }

    private async Task WaitForTurnAsync(CancellationToken cancel)
    {
        await _turn.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            var wait = _nextRequest - clock.GetUtcNow();

            // Never longer than the gap, in case the device's clock was turned back.
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait < RequestGap ? wait : RequestGap, clock, cancel).ConfigureAwait(false);
            _nextRequest = clock.GetUtcNow() + RequestGap;
        }
        finally
        {
            _turn.Release();
        }
    }

    private static async Task<byte[]?> ReadUpToAsync(HttpResponseMessage response, int limit, CancellationToken cancel)
    {
        await using var source = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        using var data = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
        {
            if (data.Length + read > limit)
                return null;
            data.Write(buffer, 0, read);
        }

        return data.ToArray();
    }

    // Open Library does not promise its fields stay the same, so a missing or odd one is skipped, not fatal.

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String && value.GetString()?.Trim() is { Length: > 0 } text
            ? text
            : null;

    private static int? Positive(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? Positive(value) : null;

    private static int? Positive(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number > 0 ? number : null;

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
            : [];

    // Covers that were removed are listed as -1.
    private static int? FirstPositive(JsonElement element, string name) =>
        Items(element, name).Select(Positive).FirstOrDefault(n => n is not null);

    private static string? FirstKey(JsonElement element, string name) =>
        Items(element, name).Select(item => Text(item, "key")).FirstOrDefault(key => key is not null);

    private static string Names(JsonElement element, string name) =>
        string.Join(", ", Items(element, name)
            .Where(n => n.ValueKind == JsonValueKind.String)
            .Select(n => n.GetString()!.Trim())
            .Where(n => n.Length > 0)
            .Distinct()
            .Take(3));
}
