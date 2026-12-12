using PagePace.Core.Data;
using PagePace.Core.Models;
using PagePace.Core.Predictions;
using PagePace.Core.Progress;

namespace PagePace.Core.Tracking;

/// <summary>One read-through with everything worked out from its history.</summary>
public sealed record ReadThroughView(
    ReadThrough ReadThrough,
    Timeline Timeline,
    Prediction? Prediction,
    double WordsPerPage)
{
    public double WordsRead => Timeline.PagesRead * WordsPerPage;
}

/// <summary>A book with its read-throughs, newest first. There is always at least one.</summary>
public sealed record BookView(Book Book, IReadOnlyList<ReadThroughView> ReadThroughs)
{
    public ReadThroughView Current => ReadThroughs[0];

    public ReadingStatus Status => Current.ReadThrough.Status;
}

public sealed record PeriodTotals(double Pages, double Words);

/// <summary>An unchanging picture of everything, calculated once from stored sessions.</summary>
public sealed class Library
{
    private const int UsualPaceDays = 30;

    private Library(IReadOnlyList<BookView> books, AppSettings settings, DateOnly today, ActiveTimer? timer)
    {
        Books = books;
        Settings = settings;
        Today = today;
        Timer = timer;
    }

    public IReadOnlyList<BookView> Books { get; }

    public AppSettings Settings { get; }

    public DateOnly Today { get; }

    /// <summary>The reading timer, if one is on the go.</summary>
    public ActiveTimer? Timer { get; }

    public BookView? TimedBook =>
        Timer is { } timer ? Books.FirstOrDefault(b => b.Current.ReadThrough.Id == timer.ReadThroughId) : null;

    public BookView? Find(int bookId) => Books.FirstOrDefault(b => b.Book.Id == bookId);

    /// <summary>Pages and words read between two reading days, inclusive.</summary>
    public PeriodTotals Totals(DateOnly from, DateOnly to) =>
        Sum(r => r.Timeline.Entries.Where(e => e.Day >= from && e.Day <= to).Sum(e => e.Pages));

    /// <summary>Everything ever read, including pages read before a book was added.</summary>
    public PeriodTotals AllTime() => Sum(r => r.Timeline.StartPages + r.Timeline.PagesRead);

    private PeriodTotals Sum(Func<ReadThroughView, double> pagesOf)
    {
        double pages = 0, words = 0;
        foreach (var readThrough in Books.SelectMany(b => b.ReadThroughs))
        {
            var read = pagesOf(readThrough);
            pages += read;
            words += read * readThrough.WordsPerPage;
        }

        return new PeriodTotals(pages, words);
    }

    public static Library Build(LibraryData data, AppSettings settings, DateTime nowLocal)
    {
        var today = ReadingDay.Of(nowLocal, settings.DayEndHour);
        var sessions = data.Sessions.ToLookup(s => s.ReadThroughId);
        var readThroughs = data.ReadThroughs.ToLookup(r => r.BookId);

        var timelines = data.Books
            .SelectMany(b => readThroughs[b.Id].Select(r =>
                (r.Id, Timeline: Timeline.Build(b, r, sessions[r.Id], settings.DayEndHour))))
            .ToDictionary(t => t.Id, t => t.Timeline);

        var readingCount = data.ReadThroughs.Count(r => r.Status == ReadingStatus.Reading);
        var usualPace = UsualPace(data.ReadThroughs, timelines, settings, today) / Math.Max(1, readingCount);
        var usualSpeed = PagesPerHour(timelines.Values);

        var books = data.Books
            .Where(b => readThroughs[b.Id].Any())
            .Select(book => new BookView(
                book,
                readThroughs[book.Id]
                    .OrderByDescending(r => r.Id)
                    .Select(r => new ReadThroughView(
                        r,
                        timelines[r.Id],
                        PredictionFor(r, timelines[r.Id]),
                        BookMath.WordsPerPage(book, r.TrackingMode, settings)))
                    .ToList()))
            .ToList();

        return new Library(books, settings, today, data.Timer);

        Prediction? PredictionFor(ReadThrough readThrough, Timeline timeline)
        {
            if (readThrough.Status != ReadingStatus.Reading)
                return null;

            return FinishPredictor.Predict(new PredictionInput
            {
                RemainingPages = timeline.RemainingPages,
                PagesByDay = PagesByDay([timeline]),
                TrackedFrom = ReadingDay.Of(readThrough.TrackedFromLocal, settings.DayEndHour),
                Today = today,
                UsualPagesPerDay = usualPace,
                PagesPerHour = PagesPerHour([timeline]) ?? usualSpeed,
            });
        }
    }

    /// <summary>Average pages a day across all books over the last month, or null without two days of history.</summary>
    private static double? UsualPace(
        IReadOnlyList<ReadThrough> readThroughs,
        Dictionary<int, Timeline> timelines,
        AppSettings settings,
        DateOnly today)
    {
        var byDay = PagesByDay(timelines.Values);
        if (byDay.Count == 0)
            return null;

        var first = readThroughs
            .Where(r => timelines.TryGetValue(r.Id, out var t) && t.Entries.Count > 0)
            .Select(r => ReadingDay.Of(r.TrackedFromLocal, settings.DayEndHour))
            .Concat(byDay.Keys)
            .Min();

        var last = byDay.GetValueOrDefault(today) > 0 ? today : today.AddDays(-1);
        var start = last.AddDays(1 - UsualPaceDays);
        if (first > start)
            start = first;

        var days = last.DayNumber - start.DayNumber + 1;
        if (days < 2)
            return null;

        return byDay.Where(d => d.Key >= start && d.Key <= last).Sum(d => d.Value) / days;
    }

    private static Dictionary<DateOnly, double> PagesByDay(IEnumerable<Timeline> timelines) =>
        timelines.SelectMany(t => t.Entries)
            .GroupBy(e => e.Day)
            .ToDictionary(g => g.Key, g => g.Sum(e => e.Pages));

    private static double? PagesPerHour(IEnumerable<Timeline> timelines)
    {
        double pages = 0, seconds = 0;
        foreach (var entry in timelines.SelectMany(t => t.Entries))
        {
            if (entry.Session.DurationSeconds is not > 0 || entry.Pages <= 0)
                continue;

            pages += entry.Pages;
            seconds += entry.Session.DurationSeconds.Value;
        }

        return seconds > 0 ? pages / (seconds / 3600) : null;
    }
}
