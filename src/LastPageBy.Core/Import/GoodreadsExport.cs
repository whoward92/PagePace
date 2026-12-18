using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using LastPageBy.Core.Books;
using LastPageBy.Core.Models;

namespace LastPageBy.Core.Import;

/// <summary>One book from another app, ready to be added.</summary>
/// <param name="FinishedOn">Null when the export does not say, or the book is not finished.</param>
/// <param name="QueuePosition">Place among the books to read, lowest first.</param>
public sealed record ImportedBook(
    Book Book,
    ReadingStatus Status,
    IReadOnlyList<string> Tags,
    DateOnly? FinishedOn,
    DateOnly? AddedOn,
    int? QueuePosition,
    int? Rating,
    string? Review,
    string? PrivateNote);

/// <param name="Unreadable">Rows left out because they have no title.</param>
public sealed record GoodreadsFile(IReadOnlyList<ImportedBook> Books, int Unreadable);

/// <summary>Reads the CSV file Goodreads makes, as downloaded or after a spreadsheet has saved over it.</summary>
public static partial class GoodreadsExport
{
    /// <summary>Stands in when Goodreads has no page count. Marked as a guess on the book.</summary>
    public const int PlaceholderPages = 300;

    private const int MostPages = 50_000;

    private static readonly string[] GoodreadsShelves = ["read", "currently-reading", "to-read"];
    private static readonly string[] AbandonedShelves = ["dnf", "did-not-finish", "didnt-finish", "abandoned", "gave-up", "unfinished"];
    private static readonly string[] PausedShelves = ["on-hold", "paused", "on-pause", "hiatus"];

    /// <summary>Goodreads writes UTF-8. Older spreadsheets save in a Western European encoding instead.</summary>
    public static GoodreadsFile Parse(byte[] file)
    {
        try
        {
            return Parse(new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(file));
        }
        catch (DecoderFallbackException)
        {
            return Parse(Encoding.Latin1.GetString(file));
        }
    }

    public static GoodreadsFile Parse(string text)
    {
        var rows = Csv.Read(text.TrimStart('﻿'));
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (rows.Count > 0)
        {
            for (var i = 0; i < rows[0].Length; i++)
                columns.TryAdd(rows[0][i].Trim(), i);
        }

        if (!columns.ContainsKey("Title") || !columns.ContainsKey("Author") || !columns.ContainsKey("Exclusive Shelf"))
            throw new TrackerException("That isn't a Goodreads export. Choose the file called goodreads_library_export.csv.");

        var entries = rows.Skip(1).Select(row => new Row(row, columns)).ToList();
        var isDayFirst = IsDayFirst(entries);
        var books = entries.Where(e => e["Title"].Length > 0).Select(e => ToBook(e, isDayFirst)).ToList();
        return new GoodreadsFile(books, entries.Count - books.Count);
    }

    private static ImportedBook ToBook(Row row, bool isDayFirst)
    {
        var (title, series, number) = SplitSeries(row["Title"]);
        var pages = int.TryParse(row["Number of Pages"], NumberStyles.None, CultureInfo.InvariantCulture, out var count) &&
            count is > 0 and <= MostPages
                ? count
                : (int?)null;
        var finishedOn = ReadDate(row["Date Read"], isDayFirst);
        var shelf = row["Exclusive Shelf"];
        var status = StatusOf(shelf, finishedOn is not null);

        return new ImportedBook(
            new Book
            {
                Title = title,
                Authors = row["Author"],
                Isbn = ReadIsbn(row),
                TotalPages = pages ?? PlaceholderPages,
                IsPageCountEstimated = pages is null,
                SeriesName = series,
                SeriesNumber = number,
            },
            status,
            row["Bookshelves"].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Append(shelf)
                .Where(name => name.Length is > 0 and <= Tag.MaxLength)
                .Except(GoodreadsShelves, StringComparer.OrdinalIgnoreCase)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            status == ReadingStatus.Finished ? finishedOn : null,
            ReadDate(row["Date Added"], isDayFirst),
            ToReadPosition(row["Bookshelves with positions"]),
            int.TryParse(row["My Rating"], NumberStyles.None, CultureInfo.InvariantCulture, out var stars) && stars is >= 1 and <= 5
                ? stars
                : null,
            PlainText(row.Raw("My Review")),
            PlainText(row.Raw("Private Notes")));
    }

    private static ReadingStatus StatusOf(string shelf, bool hasFinishDate) => shelf.ToLowerInvariant() switch
    {
        "read" => ReadingStatus.Finished,
        "currently-reading" => ReadingStatus.Reading,
        "to-read" => ReadingStatus.WantToRead,
        var name when AbandonedShelves.Contains(name) => ReadingStatus.Abandoned,
        var name when PausedShelves.Contains(name) => ReadingStatus.Paused,

        // A shelf of the reader's own. It stays on the book as a tag.
        _ => hasFinishDate ? ReadingStatus.Finished : ReadingStatus.WantToRead,
    };

    /// <summary>Goodreads puts the series in the title: "Solitaire (Solitaire, #1)".</summary>
    private static (string Title, string? Series, double? Number) SplitSeries(string title)
    {
        if (SeriesInTitle().Match(title) is not { Success: true } match)
            return (title, null, null);

        // Box sets say "#1-3". They belong to the series without having one number in it.
        var number = !match.Groups["last"].Success &&
            double.TryParse(match.Groups["number"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) &&
            value <= 10_000
                ? value
                : (double?)null;
        return (match.Groups["title"].Value, match.Groups["series"].Value, number);
    }

    private static string? ReadIsbn(Row row)
    {
        // Goodreads writes ="0306406152" so that spreadsheets leave it alone. They often do not: they drop
        // leading zeros, and turn 13 digits into 9.78031E+12, which cannot be undone.
        var isbn13 = row["ISBN13"].Trim('=', '"');
        var isbn10 = row["ISBN"].Trim('=', '"');
        return Isbn.ToIsbn13(isbn13) ?? Isbn.ToIsbn13(isbn10.Length is >= 6 and < 10 ? isbn10.PadLeft(10, '0') : isbn10);
    }

    private static int? ToReadPosition(string positions) =>
        ToReadPlace().Match(positions) is { Success: true } match && int.TryParse(match.Groups[1].Value, out var place) ? place : null;

    private static DateOnly? ReadDate(string text, bool isDayFirst)
    {
        // As Goodreads writes it, then as a spreadsheet does.
        string[] formats = ["yyyy/M/d", "yyyy-M-d", isDayFirst ? "d/M/yyyy" : "M/d/yyyy", isDayFirst ? "d/M/yy" : "M/d/yy", "d.M.yyyy"];
        return DateOnly.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }

    /// <summary>
    /// Whether 05/12/2021 is in December. One date past the 12th anywhere in the file settles it,
    /// and otherwise this device's own way of writing dates is the best guess.
    /// </summary>
    private static bool IsDayFirst(IEnumerable<Row> rows)
    {
        foreach (var parts in rows.SelectMany(r => new[] { r["Date Read"], r["Date Added"] }).Select(d => d.Split('/')))
        {
            if (parts.Length != 3 || parts[0].Length > 2 || !int.TryParse(parts[0], out var first) || !int.TryParse(parts[1], out var second))
                continue;
            if (first > 12)
                return true;
            if (second > 12)
                return false;
        }

        var pattern = CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern;
        return pattern.IndexOf('d') < pattern.IndexOf('M');
    }

    /// <summary>Reviews come as simple HTML.</summary>
    private static string? PlainText(string html)
    {
        var text = WebUtility.HtmlDecode(AnyTag().Replace(LineBreak().Replace(html, "\n"), string.Empty)).Trim();
        return text.Length == 0 ? null : text.Length <= Note.MaxLength ? text : text[..Note.MaxLength];
    }

    [GeneratedRegex(@"^(?<title>.*\S)\s*\((?<series>[^()]*?[^(),\s]),?\s+#\s*(?<number>\d+(?:\.\d+)?)(?<last>\s*[-–]\s*\d+(?:\.\d+)?)?(?:\s*;[^()]*)?\)$")]
    private static partial Regex SeriesInTitle();

    [GeneratedRegex(@"(?:^|,\s*)to-read \(#(\d+)\)")]
    private static partial Regex ToReadPlace();

    [GeneratedRegex(@"<br\s*/?>|</p>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"</?[a-z][^<>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex AnyTag();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private sealed class Row(string[] fields, Dictionary<string, int> columns)
    {
        /// <summary>A field on one line with single spaces, or empty when the column is missing.</summary>
        public string this[string column] => Spaces().Replace(Raw(column), " ").Trim();

        public string Raw(string column) =>
            columns.TryGetValue(column, out var index) && index < fields.Length ? fields[index] : string.Empty;
    }
}
