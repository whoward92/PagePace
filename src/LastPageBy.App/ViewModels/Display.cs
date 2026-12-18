using LastPageBy.Core.Models;
using LastPageBy.Core.Predictions;
using LastPageBy.Core.Tracking;

namespace LastPageBy.App.ViewModels;

/// <summary>Shared wording for lists and details.</summary>
internal static class Display
{
    public static string Status(ReadingStatus status) => status switch
    {
        ReadingStatus.WantToRead => "Want to read",
        ReadingStatus.Reading => "Reading",
        ReadingStatus.Paused => "Paused",
        ReadingStatus.Finished => "Finished",
        ReadingStatus.Abandoned => "Abandoned",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    /// <summary>"Dune #1", or empty for a book in no series.</summary>
    public static string Series(Book book) =>
        book.SeriesNumber is { } number ? $"{book.SeriesName} #{number:0.##}" : book.SeriesName ?? string.Empty;

    public static string Position(BookView book)
    {
        var timeline = book.Current.Timeline;
        return book.Current.ReadThrough.TrackingMode == TrackingMode.Percent
            ? $"{timeline.CurrentPosition:0.#}% of {book.Book.TotalPages:N0} pages"
            : $"Page {timeline.CurrentPosition:N0} of {timeline.EndPosition:N0} · {timeline.Fraction:P0}";
    }

    /// <summary>Word counts are nearly always estimates, so they are marked as approximate.</summary>
    public static string Words(double words)
    {
        var rounded = words >= 1000 ? Math.Round(words / 100, MidpointRounding.AwayFromZero) * 100 : Math.Round(words, MidpointRounding.AwayFromZero);
        return $"≈ {PredictionText.Count(rounded, "word")}";
    }

    public static string Timer(ActiveTimer timer, DateTime nowUtc)
    {
        var time = PredictionText.Duration(timer.Elapsed(nowUtc).TotalHours);
        return timer.IsPaused ? $"Timer paused at {time}" : $"Reading for {time}";
    }

    public static string Stars(int? rating) =>
        rating is { } stars ? new string('★', stars) + new string('☆', 5 - stars) : string.Empty;
}
