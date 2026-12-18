using LastPageBy.Core.Models;

namespace LastPageBy.Core.Progress;

/// <summary>Converts between a read-through's own unit and pages, and from pages to words.</summary>
public static class BookMath
{
    public static double ToPages(Book book, TrackingMode mode, double position) =>
        mode == TrackingMode.Percent ? position / 100 * book.TotalPages : position;

    public static double FromPages(Book book, TrackingMode mode, double pages) =>
        mode == TrackingMode.Percent ? pages / book.TotalPages * 100 : pages;

    /// <summary>The position that means finished.</summary>
    public static double EndPosition(Book book, TrackingMode mode) =>
        mode == TrackingMode.Percent ? 100 : book.EndPage;

    /// <summary>The highest position that can be entered. Index pages past the end are allowed.</summary>
    public static double MaxPosition(Book book, TrackingMode mode) =>
        mode == TrackingMode.Percent ? 100 : book.TotalPages;

    public static double WordsPerPage(Book book, TrackingMode mode, AppSettings settings)
    {
        // A known total is spread over exactly the pages that count as reading the whole book.
        if (book.TotalWords is { } total)
            return total / ToPages(book, mode, EndPosition(book, mode));

        return book.WordsPerPage ?? settings.WordsPerPage;
    }
}
