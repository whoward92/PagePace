using LastPageBy.Core.Models;
using LastPageBy.Core.Statistics;

namespace LastPageBy.Tests;

public class ReadingStatsTests
{
    private static readonly DateOnly June1 = new(2026, 6, 1); // a Monday

    [Fact]
    public async Task Streak_counts_days_in_a_row_and_today_only_once_read()
    {
        await using var app = new TestApp();
        var id = (await app.AddReadingAsync()).Current.ReadThrough.Id;
        Assert.Equal(new Streak(0, 0, false), await StreakAsync(app));

        await app.Tracker.LogProgressAsync(id, 10);
        Assert.Equal(new Streak(1, 1, true), await StreakAsync(app));

        app.AdvanceDays(1);
        Assert.Equal(new Streak(1, 1, false), await StreakAsync(app));
        await app.Tracker.LogProgressAsync(id, 20);
        Assert.Equal(new Streak(2, 2, true), await StreakAsync(app));

        // A whole day missed ends it, but the longest stays.
        app.AdvanceDays(2);
        Assert.Equal(new Streak(0, 2, false), await StreakAsync(app));
        await app.Tracker.LogProgressAsync(id, 30);
        Assert.Equal(new Streak(1, 2, true), await StreakAsync(app));
    }

    [Fact]
    public async Task Late_night_reading_and_filled_in_days_keep_a_streak()
    {
        await using var app = new TestApp("2026-06-02 01:00");
        var id = (await app.AddReadingAsync()).Current.ReadThrough.Id;
        await app.Tracker.LogProgressAsync(id, 10); // still 1 June

        app.AdvanceDays(2); // 01:00 on the 4th, so still the 3rd
        await app.Tracker.LogProgressAsync(id, 30);
        Assert.Equal(1, (await StreakAsync(app)).Current);

        await app.Tracker.SaveSessionAsync(id, null, new DateTime(2026, 6, 2, 20, 0, 0), 20, null);
        Assert.Equal(new Streak(3, 3, true), await StreakAsync(app));
    }

    [Fact]
    public async Task Going_back_or_starting_part_way_is_not_reading()
    {
        await using var app = new TestApp();
        var id = (await app.AddReadingAsync(startAt: 100)).Current.ReadThrough.Id;
        await app.Tracker.MoveBackAsync(id, 50);

        Assert.Equal(new Streak(0, 0, false), await StreakAsync(app));
    }

    [Fact]
    public async Task Recent_days_include_unread_ones_and_end_today()
    {
        await using var app = new TestApp();
        var id = (await app.AddReadingAsync()).Current.ReadThrough.Id;
        await app.Tracker.LogProgressAsync(id, 10);
        app.AdvanceDays(2);
        await app.Tracker.LogProgressAsync(id, 45);

        Assert.Equal(
            [new(June1.AddDays(-1), 0), new(June1, 10), new(June1.AddDays(1), 0), new(June1.AddDays(2), 35)],
            (await StatsAsync(app)).RecentDays(4));
    }

    [Fact]
    public async Task Weekly_speed_uses_timed_reading_only()
    {
        await using var app = new TestApp();
        var id = (await app.AddReadingAsync()).Current.ReadThrough.Id;
        await app.Tracker.LogProgressAsync(id, 20, 1800); // 20 pages in half an hour
        await app.Tracker.LogProgressAsync(id, 30, 1800); // 10 in half an hour: 30 an hour together
        await app.Tracker.LogProgressAsync(id, 200); // untimed, ignored
        app.AdvanceDays(14);
        await app.Tracker.LogProgressAsync(id, 260, 3600);

        var stats = await StatsAsync(app);
        Assert.Equal([new(June1, 30), new(June1.AddDays(7), null), new(June1.AddDays(14), 60)], stats.WeeklySpeed(3));
        Assert.Equal(45, stats.PagesPerHour); // 90 pages in 2 hours
        Assert.Equal(2, stats.HoursTimed);
    }

    [Fact]
    public async Task Without_timed_reading_there_is_no_speed()
    {
        await using var app = new TestApp();
        await app.Tracker.LogProgressAsync((await app.AddReadingAsync()).Current.ReadThrough.Id, 20);

        var stats = await StatsAsync(app);
        Assert.Null(stats.PagesPerHour);
        Assert.Equal(0, stats.HoursTimed);
    }

    [Fact]
    public async Task Finished_books_are_counted_by_month_with_re_reads_but_not_abandoned_ones()
    {
        await using var app = new TestApp("2026-04-30 20:00");
        var book = await app.AddReadingAsync(title: "Twice");
        await app.Tracker.FinishAsync(book.Current.ReadThrough.Id, new DateOnly(2026, 4, 30), null, null);
        await app.Tracker.AbandonAsync((await app.AddReadingAsync(title: "Dull")).Current.ReadThrough.Id);

        app.AdvanceDays(32); // 1 June
        await app.Tracker.ReadAgainAsync(book.Book.Id);
        await app.Tracker.FinishAsync((await app.BookAsync(book.Book.Id)).Current.ReadThrough.Id, June1, null, null);

        var stats = await StatsAsync(app);
        Assert.Equal([1, 0, 1], stats.MonthlyBooks(3).Select(m => m.Books));
        Assert.Equal(June1, stats.MonthlyBooks(3)[^1].FirstDay);
        Assert.Equal(2, stats.BooksFinished);
    }

    [Fact]
    public async Task Yearly_goal_compares_with_an_even_spread()
    {
        await using var app = new TestApp("2025-12-31 20:00");
        var last = await app.AddReadingAsync(title: "Last year");
        await app.Tracker.FinishAsync(last.Current.ReadThrough.Id, new DateOnly(2025, 12, 31), null, null);
        Assert.Null((await StatsAsync(app)).YearGoal());

        await app.Database.SaveSettingsAsync(new AppSettings { YearlyBookGoal = 12 });
        app.AdvanceDays(152); // 1 June 2026, day 152 of 365: 4.99 books due
        Assert.Equal(new YearGoal(0, 12, -4), (await StatsAsync(app)).YearGoal());

        for (var i = 0; i < 7; i++)
        {
            var book = await app.AddReadingAsync(title: $"Book {i}");
            await app.Tracker.FinishAsync(book.Current.ReadThrough.Id, new DateOnly(2026, 6, 1), null, null);
        }

        Assert.Equal(new YearGoal(7, 12, 2), (await StatsAsync(app)).YearGoal());
    }

    [Fact]
    public async Task Heatmap_starts_on_a_monday_and_one_huge_day_does_not_wash_out_the_rest()
    {
        await using var app = new TestApp();
        var id = (await app.AddReadingAsync(pages: 2000)).Current.ReadThrough.Id;
        var page = 0;
        foreach (var pages in new[] { 5, 10, 15, 20, 20, 20, 20, 20, 20, 1000 })
        {
            await app.Tracker.LogProgressAsync(id, page += pages);
            app.AdvanceDays(1);
        }

        // 11 June is a Thursday, so two weeks run from Monday 1 June and stop at today.
        var days = (await StatsAsync(app)).Heatmap(2);
        Assert.Equal(June1, days[0].Day);
        Assert.Equal([1, 2, 3, 4, 4, 4, 4, 4, 4, 4, 0], days.Select(d => d.Level));
        Assert.Equal(1000, days[9].Pages);
    }

    [Theory]
    [InlineData(0, 0, false, "No streak yet", "Read today to start one")]
    [InlineData(0, 9, false, "No streak yet", "Your longest is 9 days")]
    [InlineData(3, 9, false, "3-day streak", "Read today to keep it going")]
    [InlineData(3, 9, true, "3-day streak", "Your longest is 9 days")]
    [InlineData(9, 9, true, "9-day streak", "Your longest so far")]
    public void Streaks_are_worded_plainly(int current, int longest, bool readToday, string text, string hint)
    {
        var streak = new Streak(current, longest, readToday);
        Assert.Equal((text, hint), (GoalText.Streak(streak), GoalText.StreakHint(streak)));
    }

    [Theory]
    [InlineData(3, 0, "On schedule")]
    [InlineData(5, 2, "2 books ahead")]
    [InlineData(1, -1, "1 book behind")]
    [InlineData(12, 4, "Goal reached")]
    public void Yearly_goal_is_worded_plainly(int finished, int ahead, string expected) =>
        Assert.Equal(expected, GoalText.YearHint(new YearGoal(finished, 12, ahead)));

    [Theory]
    [InlineData("2026-06-01", "2026-06-01")]
    [InlineData("2026-06-07", "2026-06-01")]
    [InlineData("2026-01-01", "2025-12-29")]
    public void Weeks_start_on_monday(string day, string monday) =>
        Assert.Equal(DateOnly.Parse(monday), ReadingStats.MondayOf(DateOnly.Parse(day)));

    private static async Task<ReadingStats> StatsAsync(TestApp app) => new(await app.Tracker.GetLibraryAsync());

    private static async Task<Streak> StreakAsync(TestApp app) => (await StatsAsync(app)).Streak();
}
