using LastPageBy.Core.Models;

namespace LastPageBy.Core.Progress;

public sealed record TimelineEntry(
    ReadingSession Session,
    double FromPosition,
    double ToPosition,
    double Pages,
    DateOnly Day);

/// <summary>A read-through's sessions in order, with the pages each one covered.</summary>
public sealed class Timeline
{
    private Timeline(Book book, ReadThrough readThrough, IReadOnlyList<TimelineEntry> entries)
    {
        var mode = readThrough.TrackingMode;
        Entries = entries;
        StartPages = BookMath.ToPages(book, mode, readThrough.StartPosition);
        CurrentPosition = entries.Count > 0 ? entries[^1].ToPosition : readThrough.StartPosition;
        CurrentPages = BookMath.ToPages(book, mode, CurrentPosition);
        EndPosition = BookMath.EndPosition(book, mode);
        EndPages = BookMath.ToPages(book, mode, EndPosition);
        PagesRead = entries.Sum(e => e.Pages);
    }

    public IReadOnlyList<TimelineEntry> Entries { get; }

    /// <summary>In the read-through's own unit.</summary>
    public double CurrentPosition { get; }

    /// <summary>In the read-through's own unit.</summary>
    public double EndPosition { get; }

    public double StartPages { get; }

    public double CurrentPages { get; }

    public double EndPages { get; }

    /// <summary>Pages logged as reading. Excludes the starting position.</summary>
    public double PagesRead { get; }

    public double RemainingPages => Math.Max(0, EndPages - CurrentPages);

    public double Fraction => Math.Clamp(CurrentPages / EndPages, 0, 1);

    public bool IsAtEnd => CurrentPosition >= EndPosition;

    public static Timeline Build(
        Book book, ReadThrough readThrough, IEnumerable<ReadingSession> sessions, int dayEndHour)
    {
        var entries = new List<TimelineEntry>();
        var from = readThrough.StartPosition;

        foreach (var session in InOrder(sessions))
        {
            var moved = session.Kind == SessionKind.MovedBack ? 0 : Math.Max(0, session.EndPosition - from);
            entries.Add(new TimelineEntry(
                session,
                from,
                session.EndPosition,
                BookMath.ToPages(book, readThrough.TrackingMode, moved),
                ReadingDay.Of(session.LoggedLocal, dayEndHour)));
            from = session.EndPosition;
        }

        return new Timeline(book, readThrough, entries);
    }

    /// <summary>Throws a readable error when a history could not have happened.</summary>
    public static void Validate(Book book, ReadThrough readThrough, IEnumerable<ReadingSession> sessions)
    {
        var mode = readThrough.TrackingMode;
        var max = BookMath.MaxPosition(book, mode);
        if (!IsWithin(readThrough.StartPosition, max))
            throw new TrackerException($"The starting point must be between 0 and {Describe(max, mode)}.");

        var from = readThrough.StartPosition;
        foreach (var session in InOrder(sessions))
        {
            var to = session.EndPosition;
            if (!IsWithin(to, max))
                throw new TrackerException($"Enter a position between 0 and {Describe(max, mode)}.");

            if (session.Kind == SessionKind.Reading && to < from)
            {
                throw new TrackerException(
                    $"That doesn't fit your history: {session.LoggedLocal:d MMM} would go from " +
                    $"{Describe(from, mode)} back to {Describe(to, mode)}. Change the neighbouring entries first.");
            }

            if (session.Kind == SessionKind.MovedBack && to > from)
            {
                throw new TrackerException(
                    $"That doesn't fit your history: on {session.LoggedLocal:d MMM} you went back to " +
                    $"{Describe(to, mode)}, which is now further on than {Describe(from, mode)}.");
            }

            from = to;
        }
    }

    /// <summary>Oldest first. Unsaved sessions go after saved ones logged at the same instant.</summary>
    public static IEnumerable<ReadingSession> InOrder(IEnumerable<ReadingSession> sessions) =>
        sessions.OrderBy(s => s.LoggedUtc).ThenBy(s => s.Id == 0 ? int.MaxValue : s.Id);

    public static string Describe(double position, TrackingMode mode) =>
        mode == TrackingMode.Percent ? $"{position:0.#}%" : $"page {position:0}";

    private static bool IsWithin(double position, double max) =>
        double.IsFinite(position) && position >= 0 && position <= max;
}
