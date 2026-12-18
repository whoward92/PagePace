using LastPageBy.Core.Models;
using LastPageBy.Core.Progress;
using LastPageBy.Core.Statistics;
using LastPageBy.Core.Tracking;

namespace LastPageBy.Core.Reminders;

public sealed record Reminder(DateTime Local, string Text);

/// <summary>
/// Works out the coming reminders, one a day. They are handed to the phone ahead of time, so they are planned
/// again whenever reading is logged, which is how a day already read on drops its reminder.
/// </summary>
public static class ReminderPlanner
{
    /// <summary>With the app unopened for this long, reminders stop rather than nag for ever.</summary>
    public const int DaysAhead = 14;

    public static IReadOnlyList<Reminder> Plan(Library library, TimeOnly at, DateTime nowLocal)
    {
        var stats = new ReadingStats(library);
        var streak = stats.Streak();
        var book = BookLine(library);
        var lastDayToSaveStreak = streak.HasReadToday ? library.Today.AddDays(1) : library.Today;

        return Enumerable.Range(0, DaysAhead + 1)
            .Select(days => nowLocal.Date.AddDays(days) + at.ToTimeSpan())
            .Where(when => when > nowLocal && stats.PagesOn(DayOf(when)) == 0)
            .Take(DaysAhead)
            .Select(when => new Reminder(when, streak.Current > 0 && DayOf(when) <= lastDayToSaveStreak
                ? $"{book} Read today to keep your {streak.Current:N0}-day streak."
                : book))
            .ToList();

        // A reminder at 1am still belongs to the evening before.
        DateOnly DayOf(DateTime when) => ReadingDay.Of(when, library.Settings.DayEndHour);
    }

    private static string BookLine(Library library)
    {
        var current = library.Books.Where(b => b.Status == ReadingStatus.Reading).MaxBy(b => b.LastActive);
        if (current is not null)
        {
            var timeline = current.Current.Timeline;
            return timeline.CurrentPosition > 0
                ? $"You're at {Timeline.Describe(timeline.CurrentPosition, current.Current.ReadThrough.TrackingMode)} of {current.Book.Title}."
                : $"{current.Book.Title} is waiting to be started.";
        }

        return library.Queue() is [var next, ..]
            ? $"Next on your list: {next.View.Book.Title}."
            : "A few pages is all it takes.";
    }
}
