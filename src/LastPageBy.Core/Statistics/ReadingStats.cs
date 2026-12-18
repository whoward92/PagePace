using LastPageBy.Core.Models;
using LastPageBy.Core.Tracking;

namespace LastPageBy.Core.Statistics;

/// <param name="Current">Days in a row up to today, or up to yesterday while today is still unread.</param>
public sealed record Streak(int Current, int Longest, bool HasReadToday);

public sealed record DayPages(DateOnly Day, double Pages);

/// <param name="PagesPerHour">Null for a week with no timed reading.</param>
public sealed record WeekSpeed(DateOnly Monday, double? PagesPerHour);

/// <param name="Level">0 for an unread day, then 1 to 4 for how much was read.</param>
public sealed record HeatmapDay(DateOnly Day, double Pages, int Level);

public sealed record MonthBooks(DateOnly FirstDay, int Books);

/// <param name="Ahead">Whole books ahead of an even spread over the year, or behind when negative.</param>
public sealed record YearGoal(int Finished, int Goal, int Ahead);

/// <summary>Everything the Stats screen shows, worked out from reading history.</summary>
public sealed class ReadingStats(Library library)
{
    private readonly IReadOnlyDictionary<DateOnly, double> _pagesByDay = library.PagesByDay;

    /// <summary>Any day with pages read counts, whatever the daily goal, so changing the goal never rewrites a streak.</summary>
    public Streak Streak()
    {
        var days = _pagesByDay.Where(d => d.Value > 0).Select(d => d.Key).Order().ToList();
        int longest = 0, run = 0;
        for (var i = 0; i < days.Count; i++)
        {
            run = i > 0 && days[i] == days[i - 1].AddDays(1) ? run + 1 : 1;
            longest = Math.Max(longest, run);
        }

        // Today can still be read on, so it does not break a streak until it is over.
        var hasReadToday = PagesOn(library.Today) > 0;
        var current = 0;
        for (var day = hasReadToday ? library.Today : library.Today.AddDays(-1); PagesOn(day) > 0; day = day.AddDays(-1))
            current++;

        return new Streak(current, longest, hasReadToday);
    }

    public double PagesOn(DateOnly day) => _pagesByDay.GetValueOrDefault(day);

    /// <summary>The last <paramref name="days"/> days including today, unread ones as zero.</summary>
    public IReadOnlyList<DayPages> RecentDays(int days) =>
        Enumerable.Range(1 - days, days)
            .Select(offset => library.Today.AddDays(offset))
            .Select(day => new DayPages(day, PagesOn(day)))
            .ToList();

    /// <summary>Every day from a Monday up to today, covering <paramref name="weeks"/> weeks including this one.</summary>
    public IReadOnlyList<HeatmapDay> Heatmap(int weeks)
    {
        var first = MondayOf(library.Today).AddDays(-7 * (weeks - 1));
        var days = RecentDays(library.Today.DayNumber - first.DayNumber + 1);
        var read = days.Where(d => d.Pages > 0).Select(d => d.Pages).Order().ToList();

        // Measured against a big day rather than the biggest, so one marathon does not wash out the rest.
        var bigDay = read.Count > 0 ? read[(int)((read.Count - 1) * 0.9)] : 0;
        return days
            .Select(d => new HeatmapDay(d.Day, d.Pages, d.Pages > 0 ? Math.Clamp((int)Math.Ceiling(4 * d.Pages / bigDay), 1, 4) : 0))
            .ToList();
    }

    /// <summary>Speed in each of the last <paramref name="weeks"/> weeks, from timed reading only.</summary>
    public IReadOnlyList<WeekSpeed> WeeklySpeed(int weeks)
    {
        var byWeek = library.TimedEntries.ToLookup(e => MondayOf(e.Day));
        var thisWeek = MondayOf(library.Today);
        return Enumerable.Range(1 - weeks, weeks)
            .Select(offset => thisWeek.AddDays(7 * offset))
            .Select(monday => new WeekSpeed(monday, Library.PagesPerHour(byWeek[monday])))
            .ToList();
    }

    public double? PagesPerHour => Library.PagesPerHour(library.TimedEntries);

    public double HoursTimed => library.TimedEntries.Sum(e => e.Session.DurationSeconds!.Value) / 3600.0;

    /// <summary>Books finished in each of the last <paramref name="months"/> months. Re-reads count.</summary>
    public IReadOnlyList<MonthBooks> MonthlyBooks(int months)
    {
        var byMonth = FinishDays().GroupBy(FirstOfMonth).ToDictionary(g => g.Key, g => g.Count());
        var thisMonth = FirstOfMonth(library.Today);
        return Enumerable.Range(1 - months, months)
            .Select(thisMonth.AddMonths)
            .Select(month => new MonthBooks(month, byMonth.GetValueOrDefault(month)))
            .ToList();
    }

    /// <summary>Includes imported books that have no finish date, which no month or year can claim.</summary>
    public int BooksFinished =>
        library.Books.SelectMany(b => b.ReadThroughs).Count(r => r.ReadThrough.Status == ReadingStatus.Finished);

    public int BooksFinishedThisYear => FinishDays().Count(d => d.Year == library.Today.Year);

    /// <summary>Null when no yearly goal is set.</summary>
    public YearGoal? YearGoal()
    {
        var goal = library.Settings.YearlyBookGoal;
        if (goal <= 0)
            return null;

        var today = library.Today;
        var daysInYear = DateTime.IsLeapYear(today.Year) ? 366 : 365;
        var finished = BooksFinishedThisYear;

        // Only whole books: being a third of a book behind is not worth telling anyone.
        var due = (double)goal * today.DayOfYear / daysInYear;
        return new YearGoal(finished, goal, (int)(finished - due));
    }

    public static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private IEnumerable<DateOnly> FinishDays() =>
        library.Books.SelectMany(b => b.ReadThroughs)
            .Where(r => r.ReadThrough.Status == ReadingStatus.Finished && r.ReadThrough.FinishedOn is not null)
            .Select(r => DateOnly.FromDateTime(r.ReadThrough.FinishedOn!.Value));

    private static DateOnly FirstOfMonth(DateOnly day) => new(day.Year, day.Month, 1);
}
