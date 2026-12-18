using SQLite;

namespace LastPageBy.Core.Models;

public sealed class Book
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Authors { get; set; } = string.Empty;

    public string? Isbn { get; set; }

    public int TotalPages { get; set; }

    /// <summary>Where the reading matter ends, when an index or notes follow it. Page tracking only.</summary>
    public int? LastReadingPage { get; set; }

    public bool IsPageCountEstimated { get; set; }

    public int? WordsPerPage { get; set; }

    public int? TotalWords { get; set; }

    /// <summary>File name inside the covers folder, never a full path.</summary>
    public string? CoverFile { get; set; }

    /// <summary>Which work this is on openlibrary.org, shared by all its editions.</summary>
    public string? OpenLibraryKey { get; set; }

    public string? SeriesName { get; set; }

    /// <summary>Place in the series. Can fall between two books, as 1.5 often does.</summary>
    public double? SeriesNumber { get; set; }

    public DateTime CreatedUtc { get; set; }

    [Ignore]
    public int EndPage => LastReadingPage ?? TotalPages;
}
