using LastPageBy.Core;
using LastPageBy.Core.Data;
using LastPageBy.Core.Models;
using LastPageBy.Core.Predictions;
using LastPageBy.Core.Tracking;
using SQLite;

namespace LastPageBy.Tests;

public class QueueAndGoalTests
{
    private static readonly DateOnly June1 = new(2026, 6, 1);

    [Fact]
    public async Task Waiting_books_queue_in_the_order_added_until_reordered()
    {
        await using var app = new TestApp();
        await WantAsync(app, "A");
        await WantAsync(app, "B");
        await WantAsync(app, "C");
        Assert.Equal(["A", "B", "C"], await TitlesAsync(app));

        var ids = (await app.Tracker.GetLibraryAsync()).Queue().Select(q => q.View.Current.ReadThrough.Id).ToList();
        await app.Tracker.SetQueueOrderAsync([ids[2], ids[0], ids[1]]);
        Assert.Equal(["C", "A", "B"], await TitlesAsync(app));

        // A new book joins the end, and one missing from a later order is not lost.
        await WantAsync(app, "D");
        Assert.Equal(["C", "A", "B", "D"], await TitlesAsync(app));
        await app.Tracker.SetQueueOrderAsync([ids[1]]);
        Assert.Equal(["B", "C", "A", "D"], await TitlesAsync(app));
    }

    [Fact]
    public async Task Started_books_leave_the_queue()
    {
        await using var app = new TestApp();
        await WantAsync(app, "A");
        await WantAsync(app, "B");
        var first = (await app.Tracker.GetLibraryAsync()).Queue()[0].View.Current.ReadThrough.Id;

        await app.Tracker.StartAsync(first);

        Assert.Equal(["B"], await TitlesAsync(app));
    }

    [Fact]
    public async Task Books_waiting_before_the_upgrade_keep_their_order()
    {
        SQLitePCL.Batteries_V2.Init();
        await using var app = new TestApp();
        var day = June1.ToDateTime(TimeOnly.MinValue).Ticks;
        using (var old = new SQLiteConnection(app.Paths.DatabasePath))
        {
            Migrations.Apply(old, 2);
            foreach (var title in new[] { "First", "Second" })
            {
                old.Execute("INSERT INTO Book (Title, Authors, TotalPages, IsPageCountEstimated, CreatedUtc) VALUES (?, '', 100, 0, ?)", title, day);
                old.Execute("INSERT INTO ReadThrough (BookId, Status, TrackingMode, StartPosition, TrackedFromLocal, CreatedUtc) VALUES (last_insert_rowid(), 0, 0, 0, ?, ?)", day, day);
            }
        }

        await WantAsync(app, "Third");

        Assert.Equal(["First", "Second", "Third"], await TitlesAsync(app));
    }

    [Fact]
    public void Queue_starts_after_current_books_and_runs_one_after_another()
    {
        // 100 pages left now, then 200 and 50, at 10 a day: days 0-9, 10-29, 30-34.
        var slots = QueuePredictor.Predict(100, [200, 50], 10, June1);

        Assert.Equal(new QueueSlot(June1.AddDays(10), June1.AddDays(29)), slots[0]);
        Assert.Equal(new QueueSlot(June1.AddDays(30), June1.AddDays(34)), slots[1]);
    }

    [Fact]
    public void Queue_gives_no_date_without_a_pace_or_years_ahead()
    {
        Assert.Equal([null, null], QueuePredictor.Predict(0, [100, 100], null, June1));

        var slots = QueuePredictor.Predict(0, [100, 5000, 10], 1, June1);
        Assert.NotNull(slots[0]);
        Assert.Null(slots[1]);
        Assert.Null(slots[2]);
    }

    [Fact]
    public async Task Daily_goal_stands_in_until_there_is_real_reading()
    {
        await using var app = new TestApp();
        await app.Database.SaveSettingsAsync(new AppSettings { DailyPageGoal = 20 });
        var book = await app.AddReadingAsync(pages: 400);
        await WantAsync(app, "Next");

        var library = await app.Tracker.GetLibraryAsync();
        Assert.True(library.IsPaceFromGoal);
        Assert.Equal(20, library.UsualPagesPerDay);

        // 400 pages at 20 a day is 20 days, today included as it is still unread.
        Assert.Equal(June1.AddDays(19), library.Find(book.Book.Id)!.Current.Prediction!.Likely);
        Assert.Equal(June1.AddDays(20), library.Queue()[0].Slot!.Start);

        for (var day = 1; day <= 3; day++)
        {
            await app.Tracker.LogProgressAsync(book.Current.ReadThrough.Id, day * 40);
            app.AdvanceDays(1);
        }

        library = await app.Tracker.GetLibraryAsync();
        Assert.False(library.IsPaceFromGoal);
        Assert.Equal(40, library.UsualPagesPerDay!.Value, 6);
    }

    [Fact]
    public async Task Finish_by_date_says_how_many_pages_a_day()
    {
        await using var app = new TestApp();
        var id = (await app.AddReadingAsync(pages: 300)).Book.Id;
        var readThroughId = (await app.BookAsync(id)).Current.ReadThrough.Id;
        await app.Tracker.SetFinishByAsync(readThroughId, June1.AddDays(9));

        Assert.Equal(30, (await app.BookAsync(id)).Current.FinishBy!.PagesPerDay);

        // Reading part of today's share does not move today's target.
        await app.Tracker.LogProgressAsync(readThroughId, 20);
        Assert.Equal(30, (await app.BookAsync(id)).Current.FinishBy!.PagesPerDay);

        // Tomorrow it does: 280 over 9 days is 31.1, which rounds up.
        app.AdvanceDays(1);
        var plan = (await app.BookAsync(id)).Current.FinishBy!;
        Assert.Equal(32, plan.PagesPerDay);
        Assert.Equal("32 pages a day to finish by 10 Jun", PredictionText.FinishBy(plan, June1.AddDays(1)));
    }

    [Fact]
    public async Task Finish_by_date_handles_the_last_day_and_a_missed_one()
    {
        await using var app = new TestApp();
        var id = (await app.AddReadingAsync(pages: 100)).Book.Id;
        var readThroughId = (await app.BookAsync(id)).Current.ReadThrough.Id;
        await app.Tracker.SetFinishByAsync(readThroughId, June1);
        await app.Tracker.LogProgressAsync(readThroughId, 60);

        Assert.Equal("40 pages left to finish today, as planned",
            PredictionText.FinishBy((await app.BookAsync(id)).Current.FinishBy!, June1));

        app.AdvanceDays(1);
        var missed = (await app.BookAsync(id)).Current.FinishBy!;
        Assert.Null(missed.PagesPerDay);
        Assert.Equal("Your finish-by date, 1 Jun, has passed", PredictionText.FinishBy(missed, June1.AddDays(1)));

        await app.Tracker.LogProgressAsync(readThroughId, 100);
        Assert.Null((await app.BookAsync(id)).Current.FinishBy);
    }

    [Fact]
    public async Task Finish_by_is_on_track_when_the_prediction_makes_it()
    {
        await using var app = new TestApp();
        var id = (await app.AddReadingAsync(pages: 400)).Book.Id;
        var readThroughId = (await app.BookAsync(id)).Current.ReadThrough.Id;
        for (var day = 1; day <= 4; day++)
        {
            await app.Tracker.LogProgressAsync(readThroughId, day * 40);
            app.AdvanceDays(1);
        }

        // 240 left at 40 a day is 6 days from 5 June, so 10 June.
        await app.Tracker.SetFinishByAsync(readThroughId, new DateOnly(2026, 6, 10));
        Assert.True((await app.BookAsync(id)).Current.FinishBy!.IsOnTrack);

        await app.Tracker.SetFinishByAsync(readThroughId, new DateOnly(2026, 6, 9));
        Assert.False((await app.BookAsync(id)).Current.FinishBy!.IsOnTrack);

        await app.Tracker.SetFinishByAsync(readThroughId, null);
        Assert.Null((await app.BookAsync(id)).Current.FinishBy);
    }

    [Fact]
    public async Task Finish_by_date_must_make_sense()
    {
        await using var app = new TestApp();
        var reading = (await app.AddReadingAsync()).Current.ReadThrough.Id;
        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.SetFinishByAsync(reading, June1.AddDays(-1)));

        await WantAsync(app, "Later");
        var waiting = (await app.Tracker.GetLibraryAsync()).Queue()[0].View.Current.ReadThrough.Id;
        await Assert.ThrowsAsync<TrackerException>(() => app.Tracker.SetFinishByAsync(waiting, June1.AddDays(5)));
    }

    [Fact]
    public async Task Goals_are_saved_and_checked()
    {
        await using var app = new TestApp();
        Assert.Equal((0, 0), Goals(await app.Database.GetSettingsAsync()));

        await app.Database.SaveSettingsAsync(new AppSettings { DailyPageGoal = 25, YearlyBookGoal = 30 });
        Assert.Equal((25, 30), Goals(await app.Database.GetSettingsAsync()));

        await Assert.ThrowsAsync<TrackerException>(
            () => app.Database.SaveSettingsAsync(new AppSettings { DailyPageGoal = -1 }));

        static (int, int) Goals(AppSettings s) => (s.DailyPageGoal, s.YearlyBookGoal);
    }

    [Theory]
    [InlineData(0, 10, "This month")]
    [InlineData(20, 45, "This month to July")]
    [InlineData(40, 50, "Around July")]
    [InlineData(200, 260, "December to February 2027")]
    [InlineData(230, 260, "January to February 2027")]
    [InlineData(230, 235, "Around January 2027")]
    [InlineData(230, 600, "January 2027 to January 2028")]
    public void Queue_dates_are_worded_as_months(int start, int finish, string expected) =>
        Assert.Equal(expected, PredictionText.Slot(new QueueSlot(June1.AddDays(start), June1.AddDays(finish)), June1));

    private static Task<int> WantAsync(TestApp app, string title) => app.Tracker.AddBookAsync(
        new Book { Title = title, TotalPages = 100 }, new NewReadThrough(ReadingStatus.WantToRead, TrackingMode.Page));

    private static async Task<IEnumerable<string>> TitlesAsync(TestApp app) =>
        (await app.Tracker.GetLibraryAsync()).Queue().Select(q => q.View.Book.Title);
}
