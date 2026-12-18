using System.Globalization;
using System.Text;
using LastPageBy.Core.Books;
using LastPageBy.Core.Models;

namespace LastPageBy.Core.Import;

/// <summary>Spots a book that is already there, by ISBN and then by title and author.</summary>
public sealed class BookMatcher
{
    private readonly bool _ignoresMissingSubtitles;
    private readonly HashSet<string> _isbns = [];
    private readonly Dictionary<string, List<(string Full, string Main)>> _titlesByAuthor = [];

    /// <param name="ignoresMissingSubtitles">
    /// Takes "Sapiens" for "Sapiens: A Brief History". Right between two sources that name books differently,
    /// wrong within one, where listing both means there are two.
    /// </param>
    public BookMatcher(IEnumerable<Book> books, bool ignoresMissingSubtitles = true)
    {
        _ignoresMissingSubtitles = ignoresMissingSubtitles;
        foreach (var book in books)
            Add(book);
    }

    public void Add(Book book)
    {
        if (Isbn.ToIsbn13(book.Isbn) is { } isbn)
            _isbns.Add(isbn);

        foreach (var author in AuthorsOf(book))
        {
            if (!_titlesByAuthor.TryGetValue(author, out var titles))
                _titlesByAuthor[author] = titles = [];
            titles.Add(TitleOf(book));
        }
    }

    public bool Contains(Book book)
    {
        if (Isbn.ToIsbn13(book.Isbn) is { } isbn && _isbns.Contains(isbn))
            return true;

        var title = TitleOf(book);
        return AuthorsOf(book).Any(author =>
            _titlesByAuthor.TryGetValue(author, out var titles) && titles.Any(known => IsSameTitle(known, title)));
    }

    /// <summary>One subtitle can be missing, but two different ones are two different books.</summary>
    private bool IsSameTitle((string Full, string Main) a, (string Full, string Main) b) =>
        a.Full == b.Full ||
        (_ignoresMissingSubtitles && a.Main == b.Main && (a.Full == a.Main || b.Full == b.Main));

    private static (string Full, string Main) TitleOf(Book book)
    {
        var full = Simplify(book.Title);
        var main = Simplify(book.Title.Split(':')[0]);
        return (full, main.Length > 0 ? main : full);
    }

    private static IEnumerable<string> AuthorsOf(Book book) =>
        book.Authors.Split([',', '&', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(Simplify)
            .Where(a => a.Length > 0)
            .DefaultIfEmpty(string.Empty)
            .Distinct();

    /// <summary>Letters and digits only, so "J. K. Rowling" is "J.K. Rowling" and "Brontë" is "Bronte".</summary>
    private static string Simplify(string text)
    {
        var simple = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                simple.Append(char.ToLowerInvariant(c));
        }

        return simple.ToString();
    }
}
