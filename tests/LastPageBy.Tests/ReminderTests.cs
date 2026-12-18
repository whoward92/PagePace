using LastPageBy.Core.Models;
using LastPageBy.Core.Reminders;
using LastPageBy.Core.Tracking;

namespace LastPageBy.Tests;

public class ReminderTests
{
    private static readonly DateTime June1 = new(2026, 6, 1);
    private static readonly TimeOnly NinePm = new(21, 0);

    private static async Task<IReadOnlyList<Reminder>> PlanAsync(TestApp app, TimeOnly at) =>
        ReminderPlanner.Plan(await app.Tracker.GetLibraryAsync(), at, app.Tracker.NowLocal);

    [Fact]
    public async Task Reminds_once_a_day_for_two_weeks_starting_today()
    {
        await using var app = new TestApp("2026-06-01 20:00");

        var plan = await PlanAsync(app, NinePm);

        Assert.Equal(Enumerable.Range(0, 14).Select(d => June1.AddDays(d).AddHours(21)), plan.Select(r => r.Local));
    }

    [Fact]
    public async Task Starts_tomorrow_when_todays_time_has_passed()
    {
        await using var app = new TestApp("2026-06-01 21:00");

        var plan = await PlanAsync(app, NinePm);

        Assert.Equal(June1.AddDays(1).AddHours(21), plan[0].Local);
        Assert.Equal(14, plan.Count);
    }

    [Fact]
    public async Task A_day_already_read_on_is_skipped_until_the_reading_is_deleted()
    {
        await using var app = new TestApp("2026-06-01 20:00");
        var book = await app.AddReadingAsync();
        await app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 20);
        Assert.Equal(June1.AddDays(1).AddHours(21), (await PlanAsync(app, NinePm))[0].Local);

        await app.Tracker.DeleteSessionAsync((await app.BookAsync(book.Book.Id)).Current.Timeline.Entries[0].Session.Id);
        Assert.Equal(June1.AddHours(21), (await PlanAsync(app, NinePm))[0].Local);
    }

    [Fact]
    public async Task Going_back_is_not_reading()
    {
        await using var app = new TestApp("2026-06-01 20:00");
        var book = await app.AddReadingAsync(startAt: 50);
        await app.Tracker.MoveBackAsync(book.Current.ReadThrough.Id, 20);

        Assert.Equal(June1.AddHours(21), (await PlanAsync(app, NinePm))[0].Local);
    }

    [Fact]
    public async Task A_reminder_after_midnight_belongs_to_the_evening_before()
    {
        await using var app = new TestApp("2026-06-01 20:00");
        var book = await app.AddReadingAsync();
        await app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 20);

        // 1am on the 2nd is still the 1st, which has been read on.
        Assert.Equal(June1.AddDays(2).AddHours(1), (await PlanAsync(app, new TimeOnly(1, 0)))[0].Local);
    }

    [Fact]
    public async Task Mentions_the_book_and_only_a_streak_that_can_still_be_saved()
    {
        await using var app = new TestApp("2026-06-01 20:00");
        var book = await app.AddReadingAsync(title: "Dune");
        await app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 20);

        var plan = await PlanAsync(app, NinePm);

        Assert.Equal("You're at page 20 of Dune. Read today to keep your 1-day streak.", plan[0].Text);
        Assert.Equal("You're at page 20 of Dune.", plan[1].Text);
    }

    [Fact]
    public async Task Falls_back_to_the_next_book_and_then_to_plain_encouragement()
    {
        await using var app = new TestApp();
        Assert.Equal("A few pages is all it takes.", (await PlanAsync(app, NinePm))[0].Text);

        await app.Tracker.AddBookAsync(
            new Book { Title = "Emma", TotalPages = 10 }, new NewReadThrough(ReadingStatus.WantToRead, TrackingMode.Page));
        Assert.Equal("Next on your list: Emma.", (await PlanAsync(app, NinePm))[0].Text);
    }

    [Fact]
    public async Task Saving_anything_is_announced_so_reminders_can_be_planned_again()
    {
        await using var app = new TestApp();
        var changes = 0;
        app.Tracker.Changed += () => changes++;

        var book = await app.AddReadingAsync();
        await app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, 20);

        Assert.Equal(2, changes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("00:00")]
    [InlineData("21:45")]
    public async Task The_time_is_remembered(string? time)
    {
        await using var app = new TestApp();
        var settings = new AppSettings { ReminderAt = time is null ? null : TimeOnly.Parse(time) };

        await app.Database.SaveSettingsAsync(settings);

        Assert.Equal(settings, await app.Database.GetSettingsAsync());
    }
}
