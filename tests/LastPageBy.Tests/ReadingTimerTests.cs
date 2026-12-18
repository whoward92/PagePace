using LastPageBy.Core;
using LastPageBy.Core.Data;
using LastPageBy.Core.Models;
using LastPageBy.Core.Tracking;

namespace LastPageBy.Tests;

public class ReadingTimerTests
{
    private static readonly DateOnly June1 = new(2026, 6, 1);

    [Fact]
    public async Task Stopping_logs_pages_time_and_reading_speed()
    {
        await using var app = new TestApp();
        var book = await StartTimedAsync(app, startAt: 100);

        app.Clock.Advance(TimeSpan.FromMinutes(30));
        await app.Tracker.StopTimerAsync(120);

        var library = await app.Tracker.GetLibraryAsync();
        var entry = Assert.Single(library.Find(book)!.Current.Timeline.Entries);
        Assert.Equal((20, 1800), (entry.Pages, entry.Session.DurationSeconds));
        Assert.Equal(new DateTime(2026, 6, 1, 20, 30, 0), entry.Session.LoggedLocal);
        Assert.Null(library.Timer);

        // 20 pages in half an hour is 40 an hour, with 280 to go.
        Assert.Equal(7, library.Find(book)!.Current.Prediction!.HoursLeft!.Value, 6);
    }

    [Fact]
    public async Task Pauses_are_not_counted()
    {
        await using var app = new TestApp();
        await StartTimedAsync(app);

        app.Clock.Advance(TimeSpan.FromMinutes(10));
        await app.Tracker.PauseTimerAsync();
        app.Clock.Advance(TimeSpan.FromHours(1));
        await app.Tracker.ResumeTimerAsync();
        app.Clock.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(TimeSpan.FromMinutes(15), await ElapsedAsync(app));
    }

    [Fact]
    public async Task Keeps_time_while_the_app_is_closed()
    {
        await using var app = new TestApp();
        await StartTimedAsync(app);
        app.Clock.Advance(TimeSpan.FromMinutes(42));

        // Nothing carried over in memory: only what was saved.
        await using var reopened = new LastPageByDatabase(app.Paths);
        var library = await new TrackerService(reopened, app.Clock).GetLibraryAsync();

        Assert.Equal(TimeSpan.FromMinutes(42), library.Timer!.Elapsed(app.Clock.GetUtcNow().UtcDateTime));
        Assert.Equal("Book", library.TimedBook!.Book.Title);
    }

    [Fact]
    public async Task Forgotten_overnight_it_asks_for_the_real_time_and_credits_the_evening()
    {
        await using var app = new TestApp("2026-06-01 22:00");
        var book = await StartTimedAsync(app);
        app.Clock.Advance(TimeSpan.FromHours(10));

        var error = await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.StopTimerAsync(30));
        Assert.Contains("how long you really read", error.Message);

        await app.Tracker.StopTimerAsync(30, TimeSpan.FromMinutes(45));

        var session = (await app.BookAsync(book)).Current.Timeline.Entries[0].Session;
        Assert.Equal(new DateTime(2026, 6, 1, 22, 45, 0), session.LoggedLocal);
        Assert.Equal(30, await app.PagesOnAsync(June1));
    }

    [Fact]
    public async Task Paused_at_bedtime_and_logged_next_morning_counts_for_the_evening()
    {
        await using var app = new TestApp("2026-06-01 22:00");
        await StartTimedAsync(app);
        app.Clock.Advance(TimeSpan.FromMinutes(40));
        await app.Tracker.PauseTimerAsync();
        app.Clock.Advance(TimeSpan.FromHours(10));

        await app.Tracker.StopTimerAsync(30);

        Assert.Equal(30, await app.PagesOnAsync(June1));
        Assert.Equal(0, await app.PagesOnAsync(June1.AddDays(1)));
    }

    [Fact]
    public async Task Entry_added_by_hand_meanwhile_does_not_block_stopping()
    {
        await using var app = new TestApp("2026-06-01 20:00");
        var book = await StartTimedAsync(app);
        app.Clock.Advance(TimeSpan.FromMinutes(5));
        await app.Tracker.PauseTimerAsync();
        app.Clock.Advance(TimeSpan.FromHours(2));
        var readThroughId = (await app.BookAsync(book)).Current.ReadThrough.Id;
        await app.Tracker.SaveSessionAsync(readThroughId, null, new DateTime(2026, 6, 1, 21, 0, 0), 10, null);

        await app.Tracker.StopTimerAsync(25);

        Assert.Equal([10, 15], (await app.BookAsync(book)).Current.Timeline.Entries.Select(e => e.Pages));
    }

    [Fact]
    public async Task A_few_seconds_do_not_distort_reading_speed()
    {
        await using var app = new TestApp();
        var book = await StartTimedAsync(app);
        app.Clock.Advance(TimeSpan.FromSeconds(20));
        await app.Tracker.StopTimerAsync(30);

        var current = (await app.BookAsync(book)).Current;
        Assert.Null(current.Timeline.Entries[0].Session.DurationSeconds);
        Assert.Null(current.Prediction!.HoursLeft);
    }

    [Fact]
    public async Task No_progress_is_refused_and_the_timer_carries_on()
    {
        await using var app = new TestApp();
        await StartTimedAsync(app, startAt: 100);
        app.Clock.Advance(TimeSpan.FromMinutes(10));

        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.StopTimerAsync(100));
        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.StopTimerAsync(500));

        Assert.Equal(TimeSpan.FromMinutes(10), await ElapsedAsync(app));
    }

    [Fact]
    public async Task Ending_up_further_back_moves_the_bookmark_without_the_time()
    {
        await using var app = new TestApp();
        var book = await StartTimedAsync(app, startAt: 100);
        app.Clock.Advance(TimeSpan.FromMinutes(10));

        await app.Tracker.StopTimerMovingBackAsync(80);

        var timeline = (await app.BookAsync(book)).Current.Timeline;
        Assert.Equal((80, 0), (timeline.CurrentPosition, timeline.PagesRead));
        Assert.Null((await app.Tracker.GetLibraryAsync()).Timer);
    }

    [Fact]
    public async Task Only_one_book_is_timed_at_once()
    {
        await using var app = new TestApp();
        await StartTimedAsync(app);
        var other = await app.AddReadingAsync(title: "Other");

        var error = await Assert.ThrowsAsync<TrackerException>(
            () => app.Tracker.StartTimerAsync(other.Current.ReadThrough.Id));
        Assert.Contains("already timing Book", error.Message);
    }

    [Fact]
    public async Task Timed_book_cannot_be_paused_finished_or_abandoned_but_can_be_deleted()
    {
        await using var app = new TestApp();
        var book = await StartTimedAsync(app);
        var id = (await app.BookAsync(book)).Current.ReadThrough.Id;

        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.PauseAsync(id));
        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.AbandonAsync(id));
        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.FinishAsync(id, June1, null, null));

        await app.Tracker.DeleteBookAsync(book);
        Assert.Null((await app.Tracker.GetLibraryAsync()).Timer);
    }

    [Fact]
    public void Device_clock_turned_back_never_gives_negative_time()
    {
        var timer = new ActiveTimer { EarlierSeconds = 60, RunningSinceUtc = new DateTime(2026, 6, 1, 12, 0, 0) };
        Assert.Equal(TimeSpan.FromSeconds(60), timer.Elapsed(new DateTime(2026, 6, 1, 11, 0, 0)));
    }

    [Fact]
    public async Task Restoring_a_backup_does_not_bring_back_its_running_timer()
    {
        await using var app = new TestApp();
        await StartTimedAsync(app);
        var backup = await app.Backup.CreateAsync(app.Root);
        app.AdvanceDays(30);

        await using (var file = File.OpenRead(backup))
            await app.Backup.RestoreAsync(file);

        var library = await app.Tracker.GetLibraryAsync();
        Assert.Single(library.Books);
        Assert.Null(library.Timer);
    }

    private static async Task<int> StartTimedAsync(TestApp app, double startAt = 0)
    {
        var book = await app.AddReadingAsync(pages: 400, startAt: startAt);
        await app.Tracker.StartTimerAsync(book.Current.ReadThrough.Id);
        return book.Book.Id;
    }

    private static async Task<TimeSpan> ElapsedAsync(TestApp app) =>
        (await app.Tracker.GetLibraryAsync()).Timer!.Elapsed(app.Clock.GetUtcNow().UtcDateTime);
}
