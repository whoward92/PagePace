using LastPageBy.Core.Data;
using LastPageBy.Core.Models;
using LastPageBy.Core.Predictions;
using LastPageBy.Core.Progress;

namespace LastPageBy.Core.Tracking;

/// <summary>One read-through with everything worked out from its history.</summary>
public sealed record ReadThroughView(
    ReadThrough ReadThrough,
    Timeline Timeline,
    Prediction? Prediction,
    double WordsPerPage)
{
    /// <summary>Null unless a book in progress has a finish-by date and pages left.</summary>
    public FinishByPlan? FinishBy { get; init; }

    public double WordsRead => Timeline.PagesRead * WordsPerPage;

    public bool IsPlaceUnknown => ReadThrough.IsPlaceUnknown(Timeline.Entries.Count);
}

/// <summary>A book with its read-throughs, newest first. There is always at least one.</summary>
public sealed record BookView(Book Book, IReadOnlyList<ReadThroughView> ReadThroughs)
{
    public ReadThroughView Current => ReadThroughs[0];

    public ReadingStatus Status => Current.ReadThrough.Status;

    /// <summary>Last time anything was logged, or when tracking began.</summary>
    public DateTime LastActive =>
        Current.Timeline.Entries.Select(e => e.Session.LoggedLocal).Append(Current.ReadThrough.TrackedFromLocal).Max();

    /// <summary>In alphabetical order.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>In the order they fall in the book, then those with no place given.</summary>
    public IReadOnlyList<Note> Notes { get; init; } = [];
}

/// <param name="Slot">Null when it is too far off, or there is no pace to go on.</param>
public sealed record QueuedBook(BookView View, QueueSlot? Slot);

public sealed record PeriodTotals(double Pages, double Words);

/// <summary>An unchanging picture of everything, calculated once from stored sessions.</summary>
public sealed class Library
{
    private const int UsualPaceDays = 30;

    private Library(IReadOnlyList<BookView> books, AppSettings settings, DateOnly today, ActiveTimer? timer, double? historicPace)
    {
        Books = books;
        Settings = settings;
        Today = today;
        Timer = timer;
        TimedEntries = AllTimelines.SelectMany(t => t.Entries).Where(IsTimed).ToList();
        PagesByDay = PagesEachDay(AllTimelines);
        IsPaceFromGoal = historicPace is not > 0;
        UsualPagesPerDay = PaceOrGoal(historicPace, settings);
    }

    public IReadOnlyList<BookView> Books { get; }

    public AppSettings Settings { get; }

    public DateOnly Today { get; }

    /// <summary>The reading timer, if one is on the go.</summary>
    public ActiveTimer? Timer { get; }

    public BookView? TimedBook =>
        Timer is { } timer ? Books.FirstOrDefault(b => b.Current.ReadThrough.Id == timer.ReadThroughId) : null;

    public IReadOnlyDictionary<DateOnly, double> PagesByDay { get; }

    /// <summary>Entries with a known duration. Only these say anything about speed.</summary>
    public IReadOnlyList<TimelineEntry> TimedEntries { get; }

    /// <summary>Pages a day across all books. Falls back to the daily goal, and is null without either.</summary>
    public double? UsualPagesPerDay { get; }

    /// <summary>There is no recent reading to go on, so <see cref="UsualPagesPerDay"/> is what the reader hopes for.</summary>
    public bool IsPaceFromGoal { get; }

    /// <summary>Books waiting to be read, in the reader's order, with a rough idea of when.</summary>
    public IReadOnlyList<QueuedBook> Queue()
    {
        var waiting = Books.Where(b => b.Status == ReadingStatus.WantToRead)
            .OrderBy(b => b.Current.ReadThrough.QueueOrder)
            .ThenBy(b => b.Current.ReadThrough.Id)
            .ToList();
        var slots = QueuePredictor.Predict(
            Books.Where(b => b.Status == ReadingStatus.Reading).Sum(b => b.Current.Timeline.RemainingPages),
            waiting.Select(b => b.Current.Timeline.RemainingPages).ToList(),
            UsualPagesPerDay,
            Today);
        return waiting.Zip(slots, (view, slot) => new QueuedBook(view, slot)).ToList();
    }

    /// <summary>Every tag in use, in alphabetical order.</summary>
    public IReadOnlyList<string> Tags => Books.SelectMany(b => b.Tags).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Every series in use, in alphabetical order.</summary>
    public IReadOnlyList<string> SeriesNames =>
        Books.Select(b => b.Book.SeriesName).OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>The books of a series in reading order, with unnumbered ones last.</summary>
    public IReadOnlyList<BookView> Series(string? name) =>
        name is null
            ? []
            : Books.Where(b => string.Equals(b.Book.SeriesName, name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(b => b.Book.SeriesNumber ?? double.MaxValue)
                .ThenBy(b => b.Book.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

    public BookView? Find(int bookId) => Books.FirstOrDefault(b => b.Book.Id == bookId);

    /// <summary>Pages and words read between two reading days, inclusive.</summary>
    public PeriodTotals Totals(DateOnly from, DateOnly to) =>
        Sum(r => r.Timeline.Entries.Where(e => e.Day >= from && e.Day <= to).Sum(e => e.Pages));

    /// <summary>Everything ever read, including pages read before a book was added.</summary>
    public PeriodTotals AllTime() => Sum(r => r.Timeline.StartPages + r.Timeline.PagesRead);

    private IEnumerable<Timeline> AllTimelines => Books.SelectMany(b => b.ReadThroughs).Select(r => r.Timeline);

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
        var historicPace = UsualPace(data.ReadThroughs, timelines, settings, today);
        var usualPace = PaceOrGoal(historicPace, settings) / Math.Max(1, readingCount);
        var usualSpeed = PagesPerHour(timelines.Values.SelectMany(t => t.Entries));

        var tagNames = data.Tags.ToDictionary(t => t.Id, t => t.Name);
        var tags = data.BookTags.ToLookup(t => t.BookId, t => tagNames[t.TagId]);
        var notes = data.Notes.ToLookup(n => n.BookId);

        var books = data.Books
            .Where(b => readThroughs[b.Id].Any())
            .Select(book => new BookView(
                book,
                readThroughs[book.Id]
                    .OrderByDescending(r => r.Id)
                    .Select(r => ViewOf(book, r))
                    .ToList())
            {
                Tags = tags[book.Id].Order(StringComparer.CurrentCultureIgnoreCase).ToList(),
                Notes = notes[book.Id]
                    .OrderBy(n => n.Position is { } position ? BookMath.ToPages(book, n.PositionUnit, position) : double.MaxValue)
                    .ThenBy(n => n.Id)
                    .ToList(),
            })
            .ToList();

        return new Library(books, settings, today, data.Timer, historicPace);

        ReadThroughView ViewOf(Book book, ReadThrough readThrough)
        {
            var timeline = timelines[readThrough.Id];
            var prediction = PredictionFor(readThrough, timeline);
            return new ReadThroughView(
                readThrough, timeline, prediction, BookMath.WordsPerPage(book, readThrough.TrackingMode, settings))
            {
                FinishBy = readThrough is { Status: ReadingStatus.Reading, FinishBy: { } date }
                    ? FinishByPlan.For(timeline, prediction, DateOnly.FromDateTime(date), today)
                    : null,
            };
        }

        Prediction? PredictionFor(ReadThrough readThrough, Timeline timeline)
        {
            if (readThrough.Status != ReadingStatus.Reading)
                return null;

            return FinishPredictor.Predict(new PredictionInput
            {
                RemainingPages = timeline.RemainingPages,
                PagesByDay = PagesEachDay([timeline]),
                TrackedFrom = ReadingDay.Of(readThrough.TrackedFromLocal, settings.DayEndHour),
                Today = today,
                UsualPagesPerDay = usualPace,
                PagesPerHour = PagesPerHour(timeline.Entries) ?? usualSpeed,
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
        var byDay = PagesEachDay(timelines.Values);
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

    /// <summary>A goal is better than nothing to plan with, but real reading always wins.</summary>
    private static double? PaceOrGoal(double? historicPace, AppSettings settings) =>
        historicPace > 0 ? historicPace : settings.DailyPageGoal > 0 ? settings.DailyPageGoal : null;

    private static Dictionary<DateOnly, double> PagesEachDay(IEnumerable<Timeline> timelines) =>
        timelines.SelectMany(t => t.Entries)
            .GroupBy(e => e.Day)
            .ToDictionary(g => g.Key, g => g.Sum(e => e.Pages));

    private static bool IsTimed(TimelineEntry entry) => entry.Session.DurationSeconds > 0 && entry.Pages > 0;

    /// <summary>Null when none of the entries were timed.</summary>
    public static double? PagesPerHour(IEnumerable<TimelineEntry> entries)
    {
        double pages = 0, seconds = 0;
        foreach (var entry in entries.Where(IsTimed))
        {
            pages += entry.Pages;
            seconds += entry.Session.DurationSeconds!.Value;
        }

        return seconds > 0 ? pages / (seconds / 3600) : null;
    }
}
